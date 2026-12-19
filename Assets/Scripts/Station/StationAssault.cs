using System.Collections.Generic;
using System.Text;
using UnityEngine;

// ============================================================================================
// STATION ASSAULT — take an enemy station: siege it from space, fly a boarding craft into a breach, then fight
// through its decks on foot to the bridge (2026-12-18)
//
// Jacob: "I want to be able to have space battles and space station takeovers and underwater battles and land
// battles..." — the takeover is three fights in a row, each a sandbox of its own:
//
//   (a) SIEGE      SpaceBattleSandbox, Siege mode: the station Bastion Kor (shield generators, batteries, flak,
//                  point defence, hangars launching fighters) and its escorts against the Resolute's battle
//                  group. Knock out the shield generators and enough of the guns and the boarding window opens.
//   (b) BOARDING   B launches the Breacher pod (two more fly with you): reach one of the four breach points —
//                  the two hangar mouths or the two ring airlocks — slowly enough to latch on (< 110 m/s).
//   (c) INTERIOR   the ground shooter (GcWorld / GcPlayer / GcHud, unchanged) on the station's decks
//                  (StationInterior: an ICombatSpace). You come in where you breached: the hangar, or an airlock.
//                  Stage 1: capture the two control nodes (cargo hold, crew quarters). That unlocks the reactor.
//                  Stage 2: take the reactor and hold it for 30 s. That unlocks the bridge's blast door.
//                  Stage 3: take the command bridge. The station is yours.
//                  The boarding party wears sealed suits (the breached corridor and the airlocks are in vacuum:
//                  unsealed defenders caught there take decompression damage); the cargo hold's gravity is off.
//                  20 reinforcements follow you in; the garrison gets waves from the north spine and the bridge.
//   (d) ASTEROID SURFACE (extra) a low-gravity skirmish on a mined rock (AsteroidSurface): two derricks and an ore
//                  depot, the ground shooter's own capture-and-strength rules.
//
// While a ground phase runs, the galaxy is paused and its camera, sky, lighting and keyboard capture are put
// back on Stop() (ArenaIsolation), as SpaceBattleSandbox does for the space phases.
//
// TEST HOOKS: StationAssault.Start(StationPhase.Interior) / Start("interior"), Status(), Simulate(seconds)
// (the player fights on an AI brain while it runs; from the siege it launches the boarding run as soon as the
// window opens and carries on inside after the breach), Stop(), and Soak(runs, seconds[, phase]): fixed-seed runs
// reporting the stage each reached and when. Sandbox window row "Station takeover: <phase>".
//
// PROGRESSION FIX (2026-12-18). Editor runs stalled at "1 of 2 control nodes, stage 0 -> 0": (1) the garrison's
// waves (3 every 32 s, endless) appeared at the north spine junction, one corridor from Node B's door and on the
// boarders' only road to it, so whoever pushed for B met fresh defenders spawning beside them; (2) the ground
// shooter's squads, under fire, all sat in cover in their own room until no enemy was in sight, which in a
// corridor never happened; (3) in stage 2 the waves appeared inside the bridge's capture ring. Now: the garrison
// has a finite reserve (GarrisonReserveStart), musters only in corridors near the bridge door with no boarder
// within 28 m (in the bridge itself in stage 2, until a boarder gets in), and musters slower for every control
// node lost; interior squads bound forward under fire (GcSquad.pushUnderFire) and take cover inside the ring of
// the point they are taking; points of a finished stage are ignored by both sides' objective choice
// (GcObjectives.Point.bias). Every capture, stage and wave is logged with its time (Events, Simulate, Status).
// ============================================================================================
public enum StationPhase { Siege, Boarding, Interior, AsteroidSurface }

public static class StationAssault
{
    public static readonly Vector3 InteriorOrigin = new Vector3(0f, -90000f, 0f);
    public static readonly Vector3 SurfaceOrigin = new Vector3(0f, -95000f, 0f);
    public const float ReactorHold = 30f, RespawnDelay = 5f;

    public static bool Running { get; private set; }
    public static StationPhase Phase { get; private set; }
    public static StationPhase SelectedPhase = StationPhase.Siege;
    public static bool Transitioning;
    public static bool OwnsCamera => World != null;
    public static GcWorld World { get; private set; }
    public static GcPlayer Player { get; private set; }
    public static StationInterior Interior { get; private set; }
    public static AsteroidSurface Surface { get; private set; }
    public static int Seed = 1701;
    public static int Stage { get; private set; }
    public static int Winner { get; private set; } = -1;
    public static string Objective = "", Detail = "", Result = "";
    public static int Tickets { get; private set; }
    public static float ReactorHeld { get; private set; }
    public static bool Paused;

    static GcHud hud;
    static GameObject host;
    static SbSky sky;
    static readonly ArenaIsolation iso = new ArenaIsolation();
    static int entry, pendingBoard = -1;
    static float redWaveT, blueWaveT;
    static Vector3 entryPos;
    static int pointA = -1, pointB = -1, pointReactor = -1, pointBridge = -1;
    static readonly string[] BlueNames = { "Okafor", "Brandt", "Ilves", "Tamsin", "Kade", "Moreau", "Haldane", "Sato", "Vey", "Corrin", "Duarte", "Nyx" };
    static readonly string[] RedNames = { "Ghor", "Vasht", "Krell", "Ossa", "Tzan", "Mordu", "Rhal", "Skarn", "Uvek", "Daal", "Brek", "Zhen" };

    /// The garrison's reinforcements beyond the starting 20 (waves of 3). Finite: a boarding party that keeps
    /// killing them wins; one that dawdles meets every one of them.
    public const int GarrisonReserveStart = 12;
    /// Boarders' reinforcement tickets at the breach, and the bonus for each stage taken (the fleet sends more
    /// once the station is visibly falling). Blue waves (3) come every BlueWaveEvery s while fewer than
    /// BlueWaveBelow AI boarders are alive.
    public const int TicketsStart = 24, TicketsPerStage = 8, BlueWaveBelow = 11, RedAliveCap = 12;
    public const float BlueWaveEvery = 20f;
    /// Defeat: no tickets left and this few boarders (or fewer) still standing.
    public const int SpentAt = 3;
    static readonly bool[] nodeTurret = new bool[2];
    public static int GarrisonReserve { get; private set; }
    /// Interior time (s) each stage was reached: [0] the breach (0), [1] both nodes, [2] reactor secured,
    /// [3] bridge taken (victory). -1 = not (yet).
    public static readonly float[] StageAt = { -1f, -1f, -1f, -1f };
    /// Seconds spent in the space phases (siege, boarding run) before the breach, when driven by Simulate.
    public static float SpaceSeconds { get; private set; }
    public struct Event { public float t; public bool space; public string what; public override string ToString() => $"{(space ? "space " : "")}t={t:0.0}s {what}"; }
    /// Captures, stage changes, waves and the breach, in order (cleared by Start).
    public static readonly List<Event> Events = new List<Event>();
    static readonly List<int> lastOwner = new List<int>();
    const float StageDoneBias = 400f;

    // =========================================================================================
    // start / stop
    // =========================================================================================

    public static bool Start(StationPhase phase)
    {
        Stop();
        Running = true; Phase = phase; SelectedPhase = phase; Winner = -1; Result = "";
        Events.Clear(); SpaceSeconds = 0f;
        for (int i = 0; i < StageAt.Length; i++) StageAt[i] = -1f;
        bool ok;
        switch (phase)
        {
            case StationPhase.Siege:
            case StationPhase.Boarding:
                Transitioning = true;
                try { ok = SpaceBattleSandbox.StartInternal(SpaceBattleMode.Siege, SpaceCraft.Starfighter, phase == StationPhase.Boarding); }
                finally { Transitioning = false; }
                break;
            case StationPhase.Interior: ok = StartInterior(0); break;
            default: ok = StartSurface(); break;
        }
        if (!ok) Running = false;
        return ok;
    }

    /// String overload for scripts and the test-battle launcher: Start("interior").
    public static bool Start(string phase)
    {
        string p = (phase ?? "").Replace(" ", "").Replace("-", "");
        if (p.Equals("asteroid", System.StringComparison.OrdinalIgnoreCase) || p.Equals("surface", System.StringComparison.OrdinalIgnoreCase)) p = "AsteroidSurface";
        if (!System.Enum.TryParse(p, true, out StationPhase ph)) { Debug.LogWarning($"[StationAssault] unknown phase '{phase}' ({string.Join(", ", System.Enum.GetNames(typeof(StationPhase)))})."); return false; }
        return Start(ph);
    }

    public static void Stop()
    {
        pendingBoard = -1;
        bool wasRunning = Running;
        Running = false;
        StopInterior();
        if (wasRunning && SpaceBattleSandbox.Running) SpaceBattleSandbox.Stop();
        Winner = -1;
    }

    public static void Restart()
    {
        if (Phase == StationPhase.Interior && World != null && Interior != null) { int e = entry; Stop(); Events.Clear(); SpaceSeconds = 0f; Running = true; Phase = StationPhase.Interior; if (!StartInterior(e)) Running = false; }
        else Start(SelectedPhase);
    }

    /// The siege reached a breach point (called from inside the space step: handled after it, ProcessPending).
    internal static void OnBoarded(int breach) { pendingBoard = breach; }
    internal static void OnBoardingOpened() { }

    internal static void ProcessPending()
    {
        if (pendingBoard < 0) return;
        int i = pendingBoard;
        pendingBoard = -1;
        Transitioning = true;
        try
        {
            SpaceBattleSandbox.Stop();
            Running = true; Phase = StationPhase.Interior;
            if (!StartInterior(i)) Running = false;
        }
        finally { Transitioning = false; }
    }

    /// Tear down a ground phase (interior or asteroid surface) and give the camera back.
    internal static void StopInterior()
    {
        if (World == null && host == null) return;
        if (hud != null) Object.Destroy(hud.gameObject);
        hud = null;
        if (Player != null) Object.Destroy(Player.gameObject);
        Player = null;
        if (World != null)
        {
            foreach (var t in World.turrets) if (t != null) DrivableRegistry.Unregister(t);
            foreach (var dp in World.deployables) dp.Dispose();
            Object.DestroyImmediate(World.gameObject);
        }
        World = null;
        sky?.Dispose(); sky = null;
        if (host != null) Object.Destroy(host);
        host = null;
        Interior = null; Surface = null;
        VehicleCamera.Unbind();
        BattlefieldViewer.CameraOwner = null;
        iso.Restore();
        Paused = false;
    }

    static bool BeginGround(out Camera cam)
    {
        StopInterior();
        if (SpaceBattleSandbox.Running) { Transitioning = true; try { SpaceBattleSandbox.Stop(); } finally { Transitioning = false; } }
        cam = Camera.main;
        if (cam == null) { Debug.LogWarning("[StationAssault] no main camera."); return false; }
        if (GroundCombatSandbox.Active) GroundCombatSandbox.Stop();
        if (VehicleSandbox.Running) VehicleSandbox.Stop();
        if (BattlefieldViewer.Active) BattlefieldViewer.Close();
        if (SurfaceCamera.Active) SurfaceCamera.Exit();
        if (FreeFlyCamera.Active) FreeFlyCamera.Land();
        if (GroundUnitGallery.Active) GroundUnitGallery.Close();
        iso.Save(cam);
        host = new GameObject("StationAssault");
        host.AddComponent<StationAssaultHost>();
        Paused = false; Winner = -1; Result = ""; Stage = 0; ReactorHeld = 0f;
        return true;
    }

    static void FinishGround(Camera cam)
    {
        Player = GcPlayer.Create(World, World.player, cam);
        Player.SetFirstPerson(false);
        BattlefieldViewer.CameraOwner = Player;
        hud = GcHud.Create(World, Player);
    }

    // =========================================================================================
    // (c) the interior
    // =========================================================================================

    static bool StartInterior(int breach)
    {
        if (!BeginGround(out var cam)) return false;
        Phase = StationPhase.Interior;
        entry = breach;
        var L = StationLayout.Get(Seed);
        Interior = new StationInterior(L, InteriorOrigin);
        StationInteriorKit.Build(Interior, host.transform);
        World = GcWorld.Create(Interior.data, host.transform);
        World.space = Interior;
        World.barsOff = true;   // won room by room (StepArena), not by the strength bars
        Interior.w = World;

        // Light: a cool key from above; the panels do the rest (they glow).
        var lg = new GameObject("StationLight");
        lg.transform.SetParent(host.transform, false);
        var li = lg.AddComponent<Light>();
        li.type = LightType.Directional; li.intensity = 1.05f; li.color = new Color(0.9f, 0.94f, 1f); li.shadows = LightShadows.None; li.cullingMask = ~0;
        lg.transform.rotation = Quaternion.Euler(62f, 35f, 0f);
        RenderSettings.sun = li;
        RenderSettings.fog = false;
        // The ceiling panels' light, as ambient: strong from above, a wide fill all round, a little bounce up
        // off the deck (the GroundUnit shader's only light besides the main one is this probe).
        RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Custom;
        var sh = new UnityEngine.Rendering.SphericalHarmonicsL2();
        sh.AddAmbientLight(new Color(0.42f, 0.44f, 0.5f));
        sh.AddDirectionalLight(Vector3.up, new Color(0.5f, 0.52f, 0.56f), 1f);
        sh.AddDirectionalLight(Vector3.down, new Color(0.16f, 0.15f, 0.14f), 1f);
        RenderSettings.ambientProbe = sh;
        RenderSettings.ambientLight = new Color(0.45f, 0.47f, 0.52f);
        cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.01f, 0.012f, 0.02f);
        cam.nearClipPlane = 0.08f; cam.farClipPlane = 500f;

        SetupInterior();
        FinishGround(cam);
        World.Message($"Breached {(breach < 2 ? "the hangar" : "a ring airlock")} — take the control nodes");
        Debug.Log($"[StationAssault] interior: {L.Describe()}; {World.all.Count} soldiers.");
        return true;
    }

    static GcLoadout Kit(GcLoadout l, int team)
    {
        if (team == 0) { l.kit = l.cls == SoldierClass.Heavy ? InfantryKit.Powered : InfantryKit.Sealed; }
        else { l.kit = l.cls == SoldierClass.Heavy ? InfantryKit.Heavy : InfantryKit.Medium; l.primary = new Color(0.5f, 0.16f, 0.13f); l.secondary = new Color(0.22f, 0.2f, 0.19f); l.helmet = 4; l.emblem = 4; }
        return l;
    }

    static int redSpecies => SpeciesDatabase.All.Count > 2 ? 2 : 0;

    static GcSquad Squad(GcWorld w, string name, int team, Vector3 at, SoldierClass[] classes, SquadOrder order, int species, ref int n)
    {
        var sq = new GcSquad(w, name, team) { order = order, anchor = at, orderPos = at };
        w.squads.Add(sq);
        var names = team == 0 ? BlueNames : RedNames;
        for (int i = 0; i < classes.Length; i++)
        {
            var l = Kit(GcClasses.Default(classes[i], species), team);
            w.Spawn(l, team, at + new Vector3((i % 3 - 1) * 2.5f, 0f, (i / 3) * 2.5f), false, sq, names[n++ % names.Length]);
            sq.templates.Add(l);
        }
        if (order == SquadOrder.Hold) sq.SetOrder(SquadOrder.Hold, at);
        sq.noReinforce = Phase == StationPhase.Interior;   // the interior's waves and tickets do that
        sq.pushUnderFire = Phase == StationPhase.Interior;   // close quarters: bound forward under fire, cover inside the ring
        return sq;
    }

    static float YawTo(Vector3 from, Vector3 to) { var d = to - from; return Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg; }

    static void SetupInterior()
    {
        var w = World; var L = Interior.L; Vector3 O = Interior.origin;
        Vector3 local = entry == 2 ? L.airlockWEntry : entry == 3 ? L.airlockEEntry : L.hangarEntry;
        entryPos = O + local;
        w.spawn[0] = entryPos; w.spawn[1] = O + L.redFallback;
        var a = w.objectives.Add("A", O + L.nodeA, 1); a.radius = 10f; pointA = 0;
        var b = w.objectives.Add("B", O + L.nodeB, 1); b.radius = 9f; pointB = 1;
        pointReactor = pointBridge = -1;

        // BLUE: your fireteam and a second breach team.
        var stored = GcLoadoutStore.For(GcLoadoutStore.LastClass, 0);
        int sp = stored.species;
        var team = new GcSquad(w, "Boarding Party Kestrel", 0) { playerSquad = true, order = SquadOrder.Follow, noReinforce = true, pushUnderFire = true };
        w.squads.Add(team);
        var me = w.Spawn(Kit(stored.Copy(), 0), 0, entryPos, true, team, "You");
        team.templates.Add(me.loadout);
        int bn = 0;
        foreach (var cls in new[] { SoldierClass.Medic, SoldierClass.Assault, SoldierClass.Heavy, SoldierClass.Engineer })
        {
            var l = Kit(GcClasses.Default(cls, sp), 0);
            w.Spawn(l, 0, entryPos + new Vector3((bn - 1.5f) * 2.5f, 0f, -2.5f), false, team, BlueNames[bn++ % BlueNames.Length]);
            team.templates.Add(l);
        }
        team.anchor = entryPos;
        Squad(w, "Breach Team Two", 0, entryPos + new Vector3(0f, 0f, 4f), new[] { SoldierClass.Rifleman, SoldierClass.Rifleman, SoldierClass.Assault, SoldierClass.Medic, SoldierClass.Heavy }, SquadOrder.Advance, sp, ref bn);

        // RED: a garrison room by room.
        int rn = 0, rs = redSpecies;
        Squad(w, "Cargo Watch", 1, O + L.nodeA + new Vector3(0f, 0f, -4f), new[] { SoldierClass.Rifleman, SoldierClass.Assault, SoldierClass.Medic }, SquadOrder.Hold, rs, ref rn);
        Squad(w, "Barracks Watch", 1, O + L.nodeB + new Vector3(0f, 0f, 3f), new[] { SoldierClass.Rifleman, SoldierClass.Heavy, SoldierClass.Recon }, SquadOrder.Hold, rs, ref rn);
        Vector3 spine = O + L.CellCentre(new Vector2Int(5, 6));   // the north junction, in front of the bridge
        Squad(w, "Spine Patrol", 1, spine, new[] { SoldierClass.Assault, SoldierClass.Rifleman, SoldierClass.Rifleman, SoldierClass.Engineer }, SquadOrder.Hold, rs, ref rn);
        Vector3 rp = O + L.reactorPoint, rc = O + L.RoomCentre(L.reactor);
        var reactorGuard = Squad(w, "Reactor Guard", 1, rp, new[] { SoldierClass.Heavy, SoldierClass.Rifleman, SoldierClass.Assault, SoldierClass.Medic }, SquadOrder.Hold, rs, ref rn);
        Vector3 bp = O + L.bridgePoint;
        var bridgeGuard = Squad(w, "Bridge Guard", 1, bp + Vector3.forward * 3f, new[] { SoldierClass.Heavy, SoldierClass.Rifleman, SoldierClass.Recon, SoldierClass.Assault, SoldierClass.Pilot }, SquadOrder.Hold, rs, ref rn);

        // Sentries and a gun nest (they don't expire: fixed defences).
        Vector3 rdoor = O + L.doors[L.reactorDoor].centre, bdoor = O + L.doors[L.bridgeDoor].centre;
        Vector3 side = Vector3.Cross(Vector3.up, (rdoor - rc).normalized);
        AddSentry(w, w.FindStand(rc + (rdoor - rc).normalized * 5f + side * 6f, 6f), YawTo(rc, rdoor), 0);
        AddSentry(w, w.FindStand(bp + new Vector3(-7f, 0f, 2f), 6f), YawTo(bp, bdoor), 0);
        AddSentry(w, w.FindStand(bp + new Vector3(7f, 0f, 2f), 6f), YawTo(bp, bdoor), 0);
        var nest = GcStaticTurret.Create(w, GcTurretKind.MgNest, w.FindStand(bp + Vector3.forward * 6f, 6f), YawTo(bp, bdoor));
        if (bridgeGuard.members.Count > 4) nest.Man(bridgeGuard.members[4]);

        me.yaw = YawTo(entryPos, O + L.CellCentre(new Vector2Int(5, 3)));
        Stage = 0; Tickets = TicketsStart; redWaveT = 40f; blueWaveT = BlueWaveEvery; ReactorHeld = 0f;
        nodeTurret[0] = nodeTurret[1] = false;
        GarrisonReserve = GarrisonReserveStart;
        lastOwner.Clear();
        for (int i = 0; i < StageAt.Length; i++) StageAt[i] = -1f;
        StageAt[0] = 0f;
        AddEvent($"breached at {(entry < 2 ? "the hangar" : entry == 2 ? "the west ring airlock" : "the east ring airlock")} ({L.Describe()})");
        UpdateObjectiveText();
    }

    /// Each stage taken: more tickets, and the next blue wave comes straight away.
    static void StageBonus()
    {
        Tickets += TicketsPerStage;
        blueWaveT = 0.5f;
        AddEvent($"+{TicketsPerStage} boarding tickets ({Tickets})");
    }

    static void AddEvent(string what) => Events.Add(new Event { t = World != null ? World.time : 0f, what = what });

    static void SetStage(int s, string why)
    {
        AddEvent($"stage {Stage} -> {s}: {why}");
        Stage = s;
        if (s >= 0 && s < StageAt.Length && World != null) StageAt[s] = World.time;
    }

    /// Log every change of hands at a point (and keep the list as long as the point list).
    static void TrackPoints(GcWorld w)
    {
        var pts = w.objectives.points;
        while (lastOwner.Count < pts.Count) lastOwner.Add(pts[lastOwner.Count].owner);
        for (int i = 0; i < pts.Count; i++)
        {
            if (pts[i].owner == lastOwner[i]) continue;
            lastOwner[i] = pts[i].owner;
            AddEvent(pts[i].owner < 0 ? $"{pts[i].name} neutralised" : $"{pts[i].name} captured by {(pts[i].owner == 0 ? "Blue" : "Red")}");
            // A control node taken for the first time: its console turns the room's security sentry over to us
            // (so a node isn't simply walked back into while the boarders push on to the next).
            int ni = i == pointA ? 0 : i == pointB ? 1 : -1;
            if (ni >= 0 && pts[i].owner == 0 && !nodeTurret[ni])
            {
                nodeTurret[ni] = true;
                Vector3 toCore = Interior.origin + Interior.L.CellCentre(new Vector2Int(5, 5)) - pts[i].pos;
                var s = new GcSentry(w, w.FindStand(pts[i].pos - new Vector3(2f, 0f, 2f), 5f), Mathf.Atan2(toCore.x, toCore.z) * Mathf.Rad2Deg, 0, null, 0) { until = float.MaxValue };
                w.deployables.Add(s);
                w.AddFeed($"Node {pts[i].name}: station security sentry now ours", w.teamColor[0]);
                AddEvent($"node {pts[i].name} sentry turned over to Blue");
            }
        }
    }

    static void AddSentry(GcWorld w, Vector3 at, float yaw, int variant)
    {
        var s = new GcSentry(w, at, yaw, 1, null, variant) { until = float.MaxValue };
        w.deployables.Add(s);
    }

    static void UpdateObjectiveText()
    {
        var w = World;
        if (Phase == StationPhase.AsteroidSurface)
        {
            Objective = "Take the derricks and the ore depot";
            Detail = w != null ? $"Hold every point for {GcObjectives.HoldAllToWin:0} s, or break their strength · low gravity, tethered at {AsteroidSurface.Tether:0} m" : "";
            return;
        }
        switch (Stage)
        {
            case 0: Objective = "Capture the control nodes"; Detail = "Node A in the cargo hold (gravity off) and Node B in the crew quarters — the reactor door is locked until both are yours"; break;
            case 1: Objective = "Take and hold the reactor"; Detail = $"Hold it for {ReactorHold:0} s ({ReactorHeld:0} s so far) — the bridge blast door opens when the reactor is secured"; break;
            case 2: Objective = "Take the command bridge"; Detail = "The blast door is open — the bridge is the last room"; break;
            default: Objective = Result; Detail = "Enter: play again · Backspace: leave"; break;
        }
    }

    // =========================================================================================
    // the per-step rules (both live and in Simulate)
    // =========================================================================================

    internal static void StepArena(float dt)
    {
        var w = World;
        if (w == null || dt <= 0f) return;
        if (Phase == StationPhase.AsteroidSurface) { StepSurface(w, dt); return; }
        Interior.Tick(dt);
        // This battle is won room by room: the ground shooter's strength and hold-all rules stand down.
        w.strength[0] = w.strength[1] = 100f;
        w.objectives.holdAllT = 0f;
        if (Winner < 0 && w.winner >= 0) { w.winner = -1; w.result = ""; }

        // Vacuum: unsealed kits decompress.
        for (int i = 0; i < w.all.Count; i++)
        {
            var c = w.all[i];
            if (c.life == GcLife.Dead || c.vehicle != null) continue;
            var kit = c.loadout.kit;
            if (kit == InfantryKit.Sealed || kit == InfantryKit.Powered) continue;
            if (!Interior.Vacuum(c.pos)) continue;
            w.Damage(c, CombatHit.Make(9f * dt, GcDamage.Crush, c.pos, Vector3.up, -1, null, WeaponId.None));
        }

        if (Winner < 0)
        {
            var pts = w.objectives.points;
            var L = Interior.L; Vector3 O = Interior.origin;
            TrackPoints(w);
            if (Stage == 0 && pts[pointA].owner == 0 && pts[pointB].owner == 0)
            {
                SetStage(1, "both control nodes held, reactor door unlocked");
                StageBonus();
                pts[pointA].bias = pts[pointB].bias = StageDoneBias;   // done: nobody needs to go back for them
                Interior.Unlock(L.reactorDoor);
                if (L.reactorHatch >= 0) Interior.Unlock(L.reactorHatch);
                var p = w.objectives.Add("R", O + L.reactorPoint, 1); p.radius = 9f;
                pointReactor = pts.Count - 1;
                w.Message("Control nodes taken: the reactor door is open");
                w.AddFeed("Reactor door unlocked", new Color(1f, 0.8f, 0.3f));
            }
            else if (Stage == 1)
            {
                var p = pts[pointReactor];
                if (p.owner == 0 && !p.contested) ReactorHeld += dt;
                else if (p.owner == 1) ReactorHeld = Mathf.Max(0f, ReactorHeld - dt * 0.5f);
                if (ReactorHeld >= ReactorHold)
                {
                    SetStage(2, $"reactor held {ReactorHold:0} s, bridge blast door unlocked");
                    StageBonus();
                    p.bias = StageDoneBias;
                    Interior.Unlock(L.bridgeDoor);
                    var bpnt = w.objectives.Add("BR", O + L.bridgePoint, 1); bpnt.radius = 9f;
                    pointBridge = pts.Count - 1;
                    w.Message("Reactor secured: the bridge blast door is open");
                    w.AddFeed("Bridge blast door unlocked", new Color(1f, 0.8f, 0.3f));
                }
            }
            else if (Stage == 2 && pts[pointBridge].owner == 0)
            {
                if (World != null) StageAt[3] = World.time;
                End(0, "VICTORY — the station is ours: the bridge has fallen.");
            }
            // Spent only while the garrison can still fight: a handful of boarders facing an empty, unreinforced deck walk on.
            if (Winner < 0 && Tickets <= 0 && CountAlive(w, 0) <= SpentAt && (CountAlive(w, 1) > 0 || GarrisonReserve > 0)) End(1, $"DEFEAT — the boarding party is spent (no reinforcements, {CountAlive(w, 0)} left standing).");
        }

        // Reinforcements.
        if (Winner < 0)
        {
            redWaveT -= dt;
            if (redWaveT <= 0f)
            {
                redWaveT = RedWaveInterval(w);
                // Nowhere safe to muster (boarders all over the core): try again shortly.
                if (CountAlive(w, 1) < RedAliveCap && GarrisonReserve > 0 && !RedWave(w)) redWaveT = 8f;
            }
            blueWaveT -= dt;
            if (blueWaveT <= 0f)
            {
                blueWaveT = BlueWaveEvery;
                int aiAlive = CountAlive(w, 0) - (w.player != null && w.player.life != GcLife.Dead ? 1 : 0);
                if (aiAlive < BlueWaveBelow && Tickets > 0) BlueWave(w);
            }
        }
        UpdateObjectiveText();
    }

    static int waveN;

    /// Seconds between garrison waves: 32, plus 10 for each control node the boarders hold (the nodes run the
    /// station's lifts and security doors).
    static float RedWaveInterval(GcWorld w)
    {
        var pts = w.objectives.points;
        int held = 0;
        if (pointA >= 0 && pointA < pts.Count && pts[pointA].owner == 0) held++;
        if (pointB >= 0 && pointB < pts.Count && pts[pointB].owner == 0) held++;
        return 32f + 10f * held;
    }

    /// A garrison wave from the reserve, if there is somewhere to muster it. False = none spawned.
    static bool RedWave(GcWorld w)
    {
        if (GarrisonReserve <= 0 || !RedMuster(w, out Vector3 at, out bool inBridge, out string where)) return false;
        var L = Interior.L; Vector3 O = Interior.origin;
        int k = Mathf.Min(3, GarrisonReserve);
        GarrisonReserve -= k;
        var classes = new SoldierClass[k];
        for (int i = 0; i < k; i++) classes[i] = i == 0 ? SoldierClass.Assault : SoldierClass.Rifleman;
        int n = waveN * 3;
        // While the garrison still holds a point of the current stage, a wave reinforces it (Hold there); only
        // when the stage's points are all lost does it counter-attack (Advance). Waves used to Advance always,
        // and walked straight back into the first node the boarders had taken.
        int hold = inBridge ? pointBridge : RedHeldStagePoint(w);
        var pts = w.objectives.points;
        Vector3 holdAt = hold >= 0 ? pts[hold].pos : at;
        var sq = Squad(w, $"Garrison Wave {++waveN}", 1, at, classes, hold >= 0 ? SquadOrder.Hold : SquadOrder.Advance, redSpecies, ref n);
        if (hold >= 0) sq.SetOrder(SquadOrder.Hold, holdAt);
        w.AddFeed("Station garrison reinforcements", w.teamColor[1]);
        AddEvent($"red wave {waveN} ({k}) at {where}, {(hold >= 0 ? "reinforcing " + pts[hold].name : "counter-attacking")}, reserve {GarrisonReserve} left");
        return true;
    }

    /// Where a garrison wave may appear: never in sight of the boarders' noses. In stage 2, in the bridge (the
    /// last redoubt) while no boarder is in it or within 25 m of the spot; otherwise a pressurised corridor
    /// within 40 m of the bridge door (the station's core) with no boarder within 28 m or in that module, and
    /// not by a point the boarders hold or stand in — the one nearest the bridge door.
    /// The current stage's point the garrison still owns (B in stage 0 once A has fallen, the reactor, the
    /// bridge), or -1. Stage 0 with both nodes red: the one the boarders are nearer to taking (or B).
    static int RedHeldStagePoint(GcWorld w)
    {
        var pts = w.objectives.points;
        int a = -1, b = -1;
        switch (Stage)
        {
            case 0: a = pointA; b = pointB; break;
            case 1: a = pointReactor; break;
            case 2: a = pointBridge; break;
        }
        bool A = a >= 0 && a < pts.Count && pts[a].owner == 1, B = b >= 0 && b < pts.Count && pts[b].owner == 1;
        if (A && B) return pts[a].progress > pts[b].progress ? a : b;
        return A ? a : B ? b : -1;
    }

    static bool RedMuster(GcWorld w, out Vector3 at, out bool inBridge, out string where)
    {
        var L = Interior.L; Vector3 O = Interior.origin;
        at = Vector3.zero; inBridge = false; where = "";
        if (Stage >= 2)
        {
            Vector3 fb = O + L.redFallback;
            if (!BlueNear(w, fb, 25f, L.bridge)) { at = fb; inBridge = true; where = "the command bridge"; return true; }
        }
        Vector3 bdoor = O + L.doors[L.bridgeDoor].centre;
        float best = 40.5f;
        bool found = false;
        for (int cz = 0; cz < L.GH; cz++)
            for (int cx = 0; cx < L.GW; cx++)
            {
                int r = L.CellRoom(cx, cz);
                if (r < 0) continue;
                var room = L.rooms[r];
                if (room.kind != StationRoomKind.Corridor || room.vacuum) continue;
                Vector3 p = O + L.CellCentre(new Vector2Int(cx, cz));
                float d = Flat(p - bdoor);
                if (d >= best || BlueNear(w, p, 28f, r) || ByBluePoint(w, p)) continue;
                best = d; at = p; found = true;
                where = $"{room.name} ({cx},{cz})";
            }
        return found;
    }

    static float Flat(Vector3 v) { v.y = 0f; return v.magnitude; }

    static bool BlueNear(GcWorld w, Vector3 p, float radius, int room)
    {
        Vector3 O = Interior.origin;
        for (int i = 0; i < w.all.Count; i++)
        {
            var c = w.all[i];
            if (c.team != 0 || c.life == GcLife.Dead) continue;
            if (Flat(c.pos - p) < radius) return true;
            if (room >= 0 && Interior.L.RoomAt(c.pos - O) == room) return true;
        }
        return false;
    }

    static bool ByBluePoint(GcWorld w, Vector3 p)
    {
        foreach (var pt in w.objectives.points)
            if ((pt.owner == 0 || pt.count[0] > 0) && Flat(pt.pos - p) < pt.radius + 6f) return true;
        return false;
    }

    static void BlueWave(GcWorld w)
    {
        int k = Mathf.Min(3, Tickets);
        Tickets -= k;
        var classes = new SoldierClass[k];
        for (int i = 0; i < k; i++) classes[i] = i == 0 ? SoldierClass.Assault : i == 1 ? SoldierClass.Medic : SoldierClass.Rifleman;
        int n = waveN * 3;
        Squad(w, $"Boarding Wave {++waveN}", 0, DeployPoint(w), classes, SquadOrder.Advance, w.player != null ? w.player.loadout.species : 0, ref n);
        w.AddFeed($"Boarders through the breach ({Tickets} left)", w.teamColor[0]);
    }

    /// Where blue comes in: the breach, or the forward-most room we hold.
    /// Where blue comes in. Forward first: beside the boarder (AI, standing, sealed ground) nearest the current
    /// stage's objective with no garrison soldier within 20 m — reinforcements join the push instead of walking
    /// 100 m from a node taken minutes ago (Editor soak: nobody reached the reactor in 50–130 s). Else the
    /// forward-most point we hold, else the breach.
    static Vector3 DeployPoint(GcWorld w)
    {
        int obj = StageObjective(w);
        if (obj >= 0)
        {
            Vector3 op = w.objectives.points[obj].pos;
            Combatant near = null; float nd = float.MaxValue;
            foreach (var c in w.all)
            {
                if (c.team != 0 || c.life != GcLife.Alive || c.isPlayer || Interior.Vacuum(c.pos)) continue;
                float d = Flat(c.pos - op);
                if (d >= nd || RedWithin(w, c.pos, 20f)) continue;
                nd = d; near = c;
            }
            if (near != null) { Vector3 back = near.pos - op; back.y = 0f; return w.FindStand(near.pos + (back.sqrMagnitude > 0.01f ? back.normalized * 4f : Vector3.zero), 6f); }
        }
        Vector3 best = entryPos; int bestI = -1;
        var pts = w.objectives.points;
        for (int i = 0; i < pts.Count; i++)
            if (pts[i].owner == 0 && !pts[i].contested && i > bestI) { bestI = i; best = pts[i].pos + Vector3.back * 3f; }
        return w.FindStand(best, 10f);
    }

    /// The point blue must take now: the node it is nearer taking (stage 0), the reactor, the bridge; -1 = none.
    static int StageObjective(GcWorld w)
    {
        var pts = w.objectives.points;
        bool Open(int i) => i >= 0 && i < pts.Count && pts[i].owner != 0;
        switch (Stage)
        {
            case 0:
                if (Open(pointA) && Open(pointB)) return pts[pointA].progress >= pts[pointB].progress ? pointA : pointB;
                return Open(pointA) ? pointA : Open(pointB) ? pointB : -1;
            case 1: return Open(pointReactor) ? pointReactor : -1;
            case 2: return Open(pointBridge) ? pointBridge : -1;
        }
        return -1;
    }

    static bool RedWithin(GcWorld w, Vector3 p, float r)
    {
        foreach (var c in w.all) if (c.team == 1 && c.life != GcLife.Dead && Flat(c.pos - p) < r) return true;
        return false;
    }

    static int CountAlive(GcWorld w, int team)
    {
        int n = 0;
        for (int i = 0; i < w.all.Count; i++) if (w.all[i].team == team && w.all[i].life != GcLife.Dead) n++;
        return n;
    }

    static void End(int winner, string why)
    {
        Winner = winner; Result = why; Stage = 3;
        var w = World;
        if (w != null) { w.winner = winner; w.result = why; w.AddFeed(why, w.teamColor[winner]); w.Message(why); }
        UpdateObjectiveText();
    }

    internal static void RespawnPlayer()
    {
        var w = World;
        if (w == null || w.player == null) return;
        if (Phase == StationPhase.Interior)
        {
            if (Tickets <= 0) { w.Message("No reinforcements left"); return; }
            Tickets--;
        }
        Vector3 at = Phase == StationPhase.Interior ? DeployPoint(w) : w.spawn[0];
        w.Respawn(w.player, at, Player != null ? Player.PendingLoadout : null);
        if (Phase == StationPhase.Interior || Phase == StationPhase.AsteroidSurface)
        {
            var k = w.player.loadout.kit;
            if (k != InfantryKit.Sealed && k != InfantryKit.Powered) { w.player.loadout.kit = InfantryKit.Sealed; w.player.ApplyKit(); }
        }
        Player?.OnRespawned();
    }

    // =========================================================================================
    // (d) the asteroid surface
    // =========================================================================================

    static bool StartSurface()
    {
        if (!BeginGround(out var cam)) return false;
        Phase = StationPhase.AsteroidSurface;
        Surface = new AsteroidSurface(SurfaceOrigin, Seed);
        Surface.BuildView(host.transform);
        sky = new SbSky(host.transform, SurfaceOrigin, Seed);
        sky.ApplyAmbient(1.35f);   // airless: a hard sun, but enough fill that the shadow side reads
        cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = Color.black;
        cam.nearClipPlane = 0.15f; cam.farClipPlane = 40000f;
        World = GcWorld.Create(Surface.data, host.transform);
        World.space = Surface;
        Surface.w = World;
        var w = World; var S = Surface;
        Vector3 blue = w.FindStand(S.World(S.blueStart), 20f), red = w.FindStand(S.World(S.redStart), 20f);
        w.spawn[0] = blue; w.spawn[1] = red;
        w.objectives.Add("N", w.FindStand(S.World(S.derricks[0]), 10f), -1);
        w.objectives.Add("S", w.FindStand(S.World(S.derricks[1]), 10f), -1);
        w.objectives.Add("D", w.FindStand(S.World(S.depot), 10f), 1, true);

        var stored = GcLoadoutStore.For(GcLoadoutStore.LastClass, 0);
        int sp = stored.species, bn = 0, rn = 0;
        var team = new GcSquad(w, "Prospector Team", 0) { playerSquad = true, order = SquadOrder.Follow };
        w.squads.Add(team);
        var me = w.Spawn(Kit(stored.Copy(), 0), 0, blue, true, team, "You");
        team.templates.Add(me.loadout);
        foreach (var cls in new[] { SoldierClass.Medic, SoldierClass.Assault, SoldierClass.Recon })
        {
            var l = Kit(GcClasses.Default(cls, sp), 0);
            w.Spawn(l, 0, blue + new Vector3(bn * 2.5f - 2.5f, 0f, -2.5f), false, team, BlueNames[bn++ % BlueNames.Length]);
            team.templates.Add(l);
        }
        Squad(w, "Drill Crew", 0, blue + new Vector3(12f, 0f, 0f), new[] { SoldierClass.Rifleman, SoldierClass.Heavy, SoldierClass.Assault, SoldierClass.Engineer }, SquadOrder.Advance, sp, ref bn);
        Squad(w, "Claim Jumpers", 1, red + new Vector3(-12f, 0f, 0f), new[] { SoldierClass.Rifleman, SoldierClass.Assault, SoldierClass.Assault, SoldierClass.Medic }, SquadOrder.Advance, redSpecies, ref rn);
        Squad(w, "Rock Rats", 1, red + new Vector3(0f, 0f, -12f), new[] { SoldierClass.Rifleman, SoldierClass.Recon, SoldierClass.Heavy, SoldierClass.Rifleman }, SquadOrder.Advance, redSpecies, ref rn);
        Squad(w, "Depot Guard", 1, w.objectives.points[2].pos, new[] { SoldierClass.Heavy, SoldierClass.Rifleman, SoldierClass.Engineer }, SquadOrder.Hold, redSpecies, ref rn);
        foreach (var c in w.all) if (c.team == 1 && c.loadout.kit != InfantryKit.Sealed) { c.loadout.kit = InfantryKit.Sealed; c.ApplyKit(); }
        me.yaw = YawTo(blue, red);
        Tickets = 0; redWaveT = 35f; blueWaveT = 35f;
        FinishGround(cam);
        World.Message("Asteroid surface: low gravity — jump, but stay tethered");
        UpdateObjectiveText();
        return true;
    }

    static void StepSurface(GcWorld w, float dt)
    {
        if (w.winner >= 0 && Winner < 0) { Winner = w.winner; Result = w.result; }
        if (Winner >= 0) { Objective = Result; Detail = "Enter: play again · Backspace: leave"; return; }
        redWaveT -= dt; blueWaveT -= dt;
        if (redWaveT <= 0f) { redWaveT = 35f; if (CountAlive(w, 1) < 12) { int n = 0; var sq = Squad(w, $"Claim Wave {++waveN}", 1, w.spawn[1], new[] { SoldierClass.Rifleman, SoldierClass.Assault, SoldierClass.Rifleman }, SquadOrder.Advance, redSpecies, ref n); foreach (var c in sq.members) { c.loadout.kit = InfantryKit.Sealed; c.ApplyKit(); } } }
        if (blueWaveT <= 0f) { blueWaveT = 35f; if (CountAlive(w, 0) < 9) { int n = 0; Squad(w, $"Survey Wave {++waveN}", 0, w.spawn[0], new[] { SoldierClass.Rifleman, SoldierClass.Assault, SoldierClass.Medic }, SquadOrder.Advance, w.player.loadout.species, ref n); } }
        UpdateObjectiveText();
    }

    internal static void FollowSky() { if (sky != null) sky.Follow(Camera.main); }

    // =========================================================================================
    // test hooks
    // =========================================================================================

    public static string Status()
    {
        if (!Running && World == null) return SpaceBattleSandbox.Running ? "Station takeover: not running (a plain space battle is)." : "Station takeover: not running.";
        if ((Phase == StationPhase.Siege || Phase == StationPhase.Boarding) && SpaceBattleSandbox.Running)
            return $"Station takeover, phase {Phase} (space):\n" + SpaceBattleSandbox.Status();
        var w = World;
        if (w == null) return $"Station takeover, phase {Phase}: no ground battle.";
        var sb = new StringBuilder(1024);
        sb.AppendLine($"Station takeover, phase {Phase}, t={w.time:0.0}s{(Paused ? " PAUSED" : "")}: {Objective}{(Winner >= 0 ? "" : " — " + Detail)}");
        if (Interior != null) sb.AppendLine($"Deck: {Interior.L.Describe()}; stage {Stage}; reinforcements {Tickets}; garrison reserve {GarrisonReserve}, next wave in {redWaveT:0} s; reactor held {ReactorHeld:0.0}/{ReactorHold:0} s");
        if (Surface != null) sb.AppendLine($"Surface: {Surface.data.summary}");
        var me = w.player;
        if (me != null)
        {
            string room = Interior != null ? Interior.RoomName(me.pos) : "surface";
            sb.AppendLine($"Player: {me.life} hp {me.hp:0}/{me.maxHp:0} kit {me.loadout.kit} in {room}{(w.space != null && w.space.Vacuum(me.pos) ? " (VACUUM)" : "")} gravity {(w.space != null ? w.space.GravityScale(me.pos) : 1f):0.00} at {w.Local(me.pos)}");
        }
        for (int t = 0; t < 2; t++) sb.AppendLine($"{(t == 0 ? "Blue" : "Red")}: {CountAlive(w, t)} alive of {CountAll(w, t)}");
        foreach (var p in w.objectives.points) sb.AppendLine($"  {p.name}: {(p.owner < 0 ? "neutral" : p.owner == 0 ? "BLUE" : "red")}{(p.contested ? " contested" : "")} progress {p.progress:0.00} (blue {p.count[0]}, red {p.count[1]})");
        if (Interior != null)
            foreach (var d in Interior.L.doors) if (!d.arch) sb.AppendLine($"  door {d.name}: {(d.locked ? "LOCKED" : d.open > 0.5f ? "open" : "closed")}");
        int sAll = w.shotsBy[0] + w.shotsBy[1], hAll = w.hitsBy[0] + w.hitsBy[1];
        sb.AppendLine($"Soldier accuracy {hAll}/{sAll} (blue {w.hitsBy[0]}/{w.shotsBy[0]}, red {w.hitsBy[1]}/{w.shotsBy[1]}), blockedByCover {w.blockedShots}");
        if (Interior != null) sb.AppendLine($"Deck traces {Interior.rays}: wall {Interior.hitWall}, door {Interior.hitDoor}, prop {Interior.hitProp}, floor {Interior.hitFloor}, ceiling {Interior.hitCeiling}, leaned over cover {Interior.leanedOver}");
        sb.AppendLine(AuditText(w.shotAudit, null));
        foreach (var sq in w.squads) if (sq.team == 0 && sq.AliveCount > 0) sb.AppendLine($"  {sq.name}: {sq.order} -> {(sq.objective >= 0 && sq.objective < w.objectives.points.Count ? w.objectives.points[sq.objective].name : "-")}{(sq.pushing ? " (pushing)" : "")}, in {(Interior != null ? Interior.RoomName(sq.Centroid()) : "field")}, {sq.AliveCount} alive");
        if (Interior != null) { int e0 = Mathf.Max(0, Events.Count - 8); sb.Append("Last events:"); for (int i = e0; i < Events.Count; i++) sb.Append("\n  ").Append(Events[i].ToString()); sb.AppendLine(); }
        sb.AppendLine($"Shots (all, incl. turrets/sentries) {w.shotsFired}, player hits {w.hitsLanded}, explosions {w.explosions}, sentries {w.deployables.Count}, turrets {w.turrets.Count}{(Winner >= 0 ? " | " + Result : "")}");
        return sb.ToString();
    }

    static int CountAll(GcWorld w, int team) { int n = 0; foreach (var c in w.all) if (c.team == team) n++; return n; }

    /// Step `seconds` synchronously at 50 Hz. From the siege or the boarding run: the space fight runs on
    /// autopilot (SpaceBattleSandbox.Simulate), the boarding run is launched as soon as the window opens, and after
    /// the breach the rest of the time is spent inside. In a ground phase the player fights on an AI brain
    /// meanwhile and the fireteam pushes for the objectives. The report ends with the timed events (captures,
    /// stage changes, waves) of this call.
    public static string Simulate(float seconds)
    {
        float left = Mathf.Max(0f, seconds);
        int ev0 = Events.Count;
        string space = null;
        if ((Phase == StationPhase.Siege || Phase == StationPhase.Boarding) && SpaceBattleSandbox.Running && World == null)
        {
            float before = left;
            space = SimulateSpace(ref left);
            if (World == null) return space + EventsText(ev0);
            space = $"Space phase {before - left:0.0}s, breached; then ";
        }
        var w = World;
        if (w == null) return "Simulate: no station takeover running.";
        int shots0 = w.shotsFired, stage0 = Stage, blocked0 = w.blockedShots;
        int sb0 = w.shotsBy[0] + w.shotsBy[1], hb0 = w.hitsBy[0] + w.hitsBy[1];
        var audit0 = (int[])w.shotAudit.Clone();
        int dead0b = Dead(w, 0), dead0r = Dead(w, 1), all0b = CountAll(w, 0), all0r = CountAll(w, 1);
        StepGround(left);
        int lossB = Dead(w, 0) - dead0b, lossR = Dead(w, 1) - dead0r;
        int pts0 = 0; foreach (var p in w.objectives.points) if (p.owner == 0) pts0++;
        var sb = new StringBuilder(1024);
        if (space != null) sb.Append(space);
        sb.Append($"Simulated {left:0.0}s in {Phase} (t={w.time:0.0}s): shots {w.shotsFired - shots0} (all), soldier hits {w.hitsBy[0] + w.hitsBy[1] - hb0}/{w.shotsBy[0] + w.shotsBy[1] - sb0}, blockedByCover {w.blockedShots - blocked0}; {AuditText(w.shotAudit, audit0)}; points held by blue {pts0}/{w.objectives.points.Count}; blue down {Mathf.Max(0, lossB)} (now {CountAlive(w, 0)} alive, {CountAll(w, 0) - all0b} reinforced, {Tickets} tickets left), red down {Mathf.Max(0, lossR)} (now {CountAlive(w, 1)} alive, {CountAll(w, 1) - all0r} reinforced, reserve {GarrisonReserve}); stage {stage0} -> {Stage}; {Objective}{(Winner >= 0 ? "" : " — " + Detail)}");
        if (Interior != null)
            foreach (var sq in w.squads)
                if (sq.AliveCount > 0)
                    sb.Append($"\n  {(sq.team == 0 ? "blue" : "red")} {sq.name}: {sq.order} -> {(sq.objective >= 0 && sq.objective < w.objectives.points.Count ? w.objectives.points[sq.objective].name : "-")}{(sq.pushing ? " (pushing)" : "")}{(sq.rushT > 0f ? " (rushing)" : "")}{(sq.stuckEvents > 0 ? $" (stuck x{sq.stuckEvents})" : "")}, in {Interior.RoomName(sq.Centroid())}, {sq.AliveCount} alive");
        sb.Append(EventsText(ev0));
        return sb.ToString();
    }

    static string EventsText(int from)
    {
        if (from >= Events.Count) return "\nEvents: none";
        var sb = new StringBuilder("\nEvents:");
        for (int i = from; i < Events.Count; i++) sb.Append("\n  ").Append(Events[i].ToString());
        return sb.ToString();
    }

    /// The space phases on autopilot, `left` seconds at most, until the breach hands over to the interior.
    static string SimulateSpace(ref float left)
    {
        string last = "Simulate: the space battle is not running.";
        while (left > 0.001f && SpaceBattleSandbox.Running && World == null)
        {
            var sw = SpaceBattleSandbox.World;
            var m = sw != null ? sw.mode : null;
            if (Phase == StationPhase.Siege && m != null && m.boardingOpen && !m.boardingRun && m.winner < 0)
            {
                SpaceBattleSandbox.LaunchBoarding();
                Phase = StationPhase.Boarding;
                Events.Add(new Event { t = SpaceSeconds, space = true, what = "boarding window open: boarding run launched" });
            }
            float chunk = Mathf.Min(2f, left);
            last = SpaceBattleSandbox.Simulate(chunk);
            left -= chunk; SpaceSeconds += chunk;
            if (World != null) Events.Add(new Event { t = SpaceSeconds, space = true, what = "boarding craft latched on: into the station" });
        }
        return last;
    }

    /// The ground phase's step loop (Simulate, Soak): the player on an AI brain, the fireteam on Advance.
    static void StepGround(float seconds)
    {
        var w = World;
        if (w == null) return;
        var me = w.player;
        bool hadBrain = me != null && me.brain != null;
        if (me != null && me.brain == null) me.brain = new GcBrain(w, me);
        // With nobody at the controls the player's fireteam pushes for the objectives too.
        var mySquad = me != null ? me.squad : null;
        var oldOrder = mySquad != null ? mySquad.order : SquadOrder.Follow;
        if (mySquad != null) mySquad.order = SquadOrder.Advance;
        const float dt = 0.02f;
        int steps = Mathf.CeilToInt(Mathf.Max(0f, seconds) / dt);
        try
        {
            for (int i = 0; i < steps && World == w; i++)
            {
                w.Step(dt);
                StepArena(dt);
                if (me != null && me.life == GcLife.Dead && me.deathT >= RespawnDelay && (Phase != StationPhase.Interior || Tickets > 0)) RespawnPlayer();
            }
        }
        finally
        {
            if (me != null && !hadBrain) me.brain = null;
            if (mySquad != null) mySquad.order = oldOrder;
        }
    }

    /// Headless soak: `runs` takeovers from `phase` ("interior", "boarding" or "siege"), each with a fixed
    /// UnityEngine.Random seed and its own deck layout (Seed = layoutSeed + run: mirrored / west or east loop /
    /// breach side vary), simulated up to `seconds` (or until won or lost). One line per run with the stage reached
    /// and the time of each stage, then a summary. Deterministic-ish: the same call gives the same runs unless a
    /// first-ever layout build draws on UnityEngine.Random. Leaves nothing running (Seed is restored).
    /// Expected after the 2026-12-18 fixes: most runs take both nodes in 1.5–3 min and win in 3–6 min, with the
    /// odd defeat or stall at the reactor or the bridge door. Per run: stage times and per-stage durations, the
    /// capture / stage events, and where every surviving squad is (rushing / stuck counts).
    public static string Soak(int runs = 6, float seconds = 420f, string phase = "interior", int layoutSeed = 1701)
    {
        string ps = (phase ?? "interior").Replace(" ", "").Replace("-", "");
        if (!System.Enum.TryParse(ps, true, out StationPhase ph) || ph == StationPhase.AsteroidSurface) return $"Soak: phase '{phase}' must be interior, boarding or siege.";
        int savedSeed = Seed;
        var sb = new StringBuilder(2048);
        int wins = 0, losses = 0, ok = 0;
        int[] reached = new int[4];
        float[] sum = new float[4]; int[] cnt = new int[4];
        try
        {
            for (int r = 0; r < Mathf.Max(1, runs); r++)
            {
                Seed = layoutSeed + r;
                int rs = 9001 + r * 7919;
                Random.InitState(rs);
                if (!Start(ph)) { sb.AppendLine($"run {r + 1}: could not start (see console)"); continue; }
                Random.InitState(rs);
                ok++;
                float left = seconds;
                while (left > 0.001f && Winner < 0 && Running)
                {
                    float chunk = Mathf.Min(5f, left);
                    if (World == null)
                    {
                        if (!SpaceBattleSandbox.Running) break;
                        float c2 = chunk;
                        SimulateSpace(ref c2);
                        left -= chunk - c2;
                        if (World == null && c2 > 0.001f) break;   // the space fight ended without a breach
                        continue;
                    }
                    StepGround(chunk);
                    left -= chunk;
                }
                int top = -1;
                for (int k = 0; k < 4; k++) if (StageAt[k] >= 0f) { top = k; sum[k] += StageAt[k]; cnt[k]++; }
                if (top >= 0) reached[top]++;
                if (Winner == 0) wins++; else if (Winner == 1) losses++;
                var w = World;
                string layout = Interior != null ? $"{(Interior.L.mirror ? "mirrored, " : "")}{(Interior.L.westLoop ? "west" : "east")} loop" : "no interior";
                string Ts(int k) => StageAt[k] >= 0f ? $"{StageAt[k]:0}s" : "-";
                string outcome = Winner == 0 ? "VICTORY" : Winner == 1 ? "DEFEAT" : w == null ? "no breach" : $"stage {Stage} at time-out{(Tickets <= 0 ? " (out of tickets)" : "")}";
                string Dur(int k) => StageAt[k] >= 0f && StageAt[k - 1] >= 0f ? $"{StageAt[k] - StageAt[k - 1]:0}s" : "-";
                sb.Append($"run {r + 1} (layout seed {Seed}, {layout}, random {rs}): {outcome} | nodes {Ts(1)}, reactor {Ts(2)}, bridge {Ts(3)} (stage durations: nodes {Dur(1)}, reactor {Dur(2)}, bridge {Dur(3)})");
                if (w != null)
                {
                    int ptsBlue = 0; foreach (var p in w.objectives.points) if (p.owner == 0) ptsBlue++;
                    sb.Append($" | t={w.time:0}s, points {ptsBlue}/{w.objectives.points.Count}, blue {CountAlive(w, 0)} alive of {CountAll(w, 0)} fielded, {Tickets} tickets; red {CountAlive(w, 1)} alive of {CountAll(w, 1)}, reserve {GarrisonReserve}; reactor held {ReactorHeld:0}s");
                }
                if (SpaceSeconds > 0f) sb.Append($" | space {SpaceSeconds:0}s");
                sb.AppendLine();
                foreach (var e in Events) if (e.space || e.what.StartsWith("stage") || e.what.Contains("captured") || e.what.Contains("neutralised")) sb.AppendLine("    " + e);
                if (Interior != null)
                {
                    var L = Interior.L;
                    string D(int i) => i >= 0 && i < L.doors.Count ? $"{L.doors[i].name} {(L.doors[i].locked ? "LOCKED" : L.doors[i].open > 0.5f ? "unlocked, open" : "unlocked, shut")}" : "";
                    sb.AppendLine($"    end doors: {D(L.reactorDoor)}; {(L.reactorHatch >= 0 ? D(L.reactorHatch) + "; " : "")}{D(L.bridgeDoor)}");
                }
                if (w != null && Interior != null)
                    foreach (var sq in w.squads)
                        if (sq.AliveCount > 0 && (sq.team == 0 || sq.order != SquadOrder.Hold))
                            sb.AppendLine($"    end: {(sq.team == 0 ? "blue" : "red")} {sq.name}: {sq.order} -> {(sq.objective >= 0 && sq.objective < w.objectives.points.Count ? w.objectives.points[sq.objective].name : "-")}, in {Interior.RoomName(sq.Centroid())}, {sq.AliveCount} alive{(sq.stuckEvents > 0 ? $", stuck x{sq.stuckEvents}" : "")}");
                Stop();
            }
        }
        finally { Seed = savedSeed; if (Running || World != null) Stop(); }
        string Avg(int k) => cnt[k] > 0 ? $"{sum[k] / cnt[k]:0}s (n={cnt[k]})" : "-";
        sb.AppendLine($"SOAK {ok}/{runs} runs, {seconds:0}s each from {ph}: furthest stage — breach only {reached[0]}, nodes taken {reached[1]}, reactor secured {reached[2]}, bridge taken {reached[3]}; victories {wins}, defeats {losses}; mean time to nodes {Avg(1)}, reactor {Avg(2)}, bridge {Avg(3)}");
        return sb.ToString();
    }

    /// The shot audit (GcWorld.shotAudit): where hand-held rounds ended, optionally since a snapshot.
    static string AuditText(int[] a, int[] since)
    {
        int V(int i) => a[i] - (since != null ? since[i] : 0);
        return $"rounds: enemy hit {V(0)}, cover (enemy behind) {V(1)}, wall/door/prop {V(2)}, floor {V(3)}, ceiling {V(4)}, open air {V(5)}, other {V(6)}; fired without sight of target {V(7)}";
    }

    static int Dead(GcWorld w, int team) { int n = 0; foreach (var c in w.all) if (c.team == team && c.life == GcLife.Dead) n++; return n; }
}

/// Saves and restores what an arena borrows from the galaxy view: the camera, the sky and lighting, the time
/// scale (paused while away), keyboard capture and the screen-fixed space background. It also switches off
/// the scene's own directional lights while away (2026-12-18 Editor pass: the arenas rendered near-black —
/// URP's main light, the only direct light the GroundUnit shader takes, could be a galaxy light rather than
/// the arena's sun), and puts exactly those back.
internal sealed class ArenaIsolation
{
    Camera cam;
    Vector3 pos; Quaternion rot;
    float near, far, fov, timeScale = 1f;
    CameraClearFlags clear; Color bg;
    BattlefieldAtmosphere.Saved atmo;
    bool keyboard, hidBg, saved;
    readonly System.Collections.Generic.List<Light> lightsOff = new System.Collections.Generic.List<Light>();

    public void Save(Camera c)
    {
        if (saved) Restore();
        cam = c;
        pos = c.transform.position; rot = c.transform.rotation;
        near = c.nearClipPlane; far = c.farClipPlane; fov = c.fieldOfView; clear = c.clearFlags; bg = c.backgroundColor;
        atmo = BattlefieldAtmosphere.Save();
        timeScale = TimeControl.Current;
        TimeControl.Pause();
        keyboard = UIFactory.KeyboardCaptured;
        UIFactory.KeyboardCaptured = true;
        hidBg = false;
        if (SpaceBackground.Instance != null && SpaceBackground.Instance.gameObject.activeSelf) { SpaceBackground.Instance.gameObject.SetActive(false); hidBg = true; }
        lightsOff.Clear();
        foreach (var l in Object.FindObjectsByType<Light>(FindObjectsSortMode.None))
            if (l != null && l.enabled && l.type == LightType.Directional) { l.enabled = false; lightsOff.Add(l); }
        saved = true;
    }

    public void Restore()
    {
        if (!saved) return;
        saved = false;
        if (cam != null)
        {
            cam.transform.SetPositionAndRotation(pos, rot);
            cam.nearClipPlane = near; cam.farClipPlane = far; cam.fieldOfView = fov; cam.clearFlags = clear; cam.backgroundColor = bg;
            cam.enabled = true;
        }
        BattlefieldAtmosphere.Restore(atmo);
        foreach (var l in lightsOff) if (l != null) l.enabled = true;
        lightsOff.Clear();
        if (hidBg && SpaceBackground.Instance != null) SpaceBackground.Instance.gameObject.SetActive(true);
        UIFactory.KeyboardCaptured = keyboard;
        TimeControl.Set(timeScale);
        Cursor.lockState = CursorLockMode.None; Cursor.visible = true;
    }
}

/// Per-frame glue for the ground phases: the stage rules, Esc pause, Enter redeploy / replay, Backspace leave,
/// and the objective read-out.
[DefaultExecutionOrder(10060)]
public class StationAssaultHost : MonoBehaviour
{
    GUIStyle big, small;

    void Update()
    {
        var w = StationAssault.World;
        if (w == null) return;
        if (Input.GetKeyDown(KeyCode.Backspace)) { StationAssault.Stop(); return; }
        if (Input.GetKeyDown(KeyCode.Escape))
        {
            StationAssault.Paused = !StationAssault.Paused;
            w.enabled = !StationAssault.Paused;
            if (StationAssault.Player != null) StationAssault.Player.inputEnabled = !StationAssault.Paused;
        }
        if (StationAssault.Paused) return;
        bool enter = Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter);
        if (enter && StationAssault.Winner >= 0) { StationAssault.Restart(); return; }
        var me = w.player;
        if (enter && me != null && me.life == GcLife.Dead && me.deathT >= StationAssault.RespawnDelay) StationAssault.RespawnPlayer();
    }

    void LateUpdate()
    {
        if (StationAssault.World == null || StationAssault.Paused) return;
        StationAssault.StepArena(Mathf.Min(Time.unscaledDeltaTime, 0.05f));
        StationAssault.FollowSky();
    }

    void OnGUI()
    {
        var w = StationAssault.World;
        if (w == null) return;
        if (big == null)
        {
            big = new GUIStyle(GUI.skin.label) { fontSize = 16, richText = true, fontStyle = FontStyle.Bold };
            small = new GUIStyle(GUI.skin.label) { fontSize = 12, richText = true, wordWrap = true };
        }
        float x = 16f, y = 150f;
        GUI.Label(new Rect(x, y, 520f, 24f), StationAssault.Objective, big);
        GUI.Label(new Rect(x, y + 22f, 520f, 40f), StationAssault.Detail, small);
        var me = w.player;
        if (me != null && w.space != null)
        {
            string where = StationAssault.Interior != null ? StationAssault.Interior.RoomName(me.pos) : "Asteroid surface";
            float g = w.space.GravityScale(me.pos);
            string line = $"{where}{(g < 0.99f ? $" · gravity {g:0.00} g" : "")}{(StationAssault.Phase == StationPhase.Interior ? $" · reinforcements {StationAssault.Tickets}" : "")}";
            GUI.Label(new Rect(x, y + 60f, 520f, 20f), line, small);
            if (w.space.Vacuum(me.pos) && Mathf.Repeat(Time.unscaledTime * 2f, 1f) < 0.7f)
            {
                var o = GUI.color; GUI.color = new Color(1f, 0.35f, 0.25f);
                GUI.Label(new Rect(x, y + 80f, 520f, 22f), "HULL BREACH — VACUUM (sealed suits only)", big);
                GUI.color = o;
            }
        }
        if (StationAssault.Stage == 1 && StationAssault.Phase == StationPhase.Interior)
        {
            float k = StationAssault.ReactorHeld / StationAssault.ReactorHold;
            GUI.DrawTexture(new Rect(x, y + 106f, 240f, 8f), Texture2D.whiteTexture, ScaleMode.StretchToFill, false, 0f, new Color(0f, 0f, 0f, 0.5f), 0f, 0f);
            GUI.DrawTexture(new Rect(x + 1f, y + 107f, 238f * k, 6f), Texture2D.whiteTexture, ScaleMode.StretchToFill, false, 0f, new Color(1f, 0.6f, 0.2f), 0f, 0f);
        }
        if (StationAssault.Paused) GUI.Label(new Rect(Screen.width * 0.5f - 200f, Screen.height * 0.4f, 400f, 60f), "PAUSED\nEsc resume · Enter replay (after the end) · Backspace leave", big);
        GUI.Label(new Rect(x, Screen.height - 40f, 900f, 22f), "Esc pause · Enter redeploy when down · Backspace leave the station" + (StationAssault.Winner >= 0 ? " · Enter play again" : ""), small);
    }
}
