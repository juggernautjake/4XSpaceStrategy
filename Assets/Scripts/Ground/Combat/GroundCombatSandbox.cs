using System.Collections.Generic;
using System.Text;
using UnityEngine;

// ============================================================================================
// GROUND COMBAT SANDBOX — play a ground battle in direct control (2026-12-18, G6)
//
// Jacob: "Please work on the models for the ground units. Like, work on the weapons and controls and all
// of that. Should feel like helldivers or halo or call of duty or battle field or battlefront." and "we
// need different kinds of units that are good at different kinds of things and have different weapons.
// we need to be able to customize our character and have a loadout ... We need turrets and different
// types of guns and grenades and medkits and ordinance".
//
// GroundCombatSandbox.Start(body) builds the selected world's battlefield (BattlefieldViewer at its
// capital, radius 9 = 19 x 19 cells), hands the camera to the player soldier (BattlefieldViewer.
// CameraOwner = the GcPlayer; the vehicle camera takes it while you drive), and sets up a fight:
//   capture points A (near blue), B (centre), C (red's depot) and, on big enough fields, D off-axis;
//   BLUE: your fireteam (you + medic, assault, heavy, engineer) following you, two more squads advancing;
//   RED: three squads advancing / holding, a garrison holding the depot with a manned MG nest and a
//   manned artillery emplacement behind it, an AA gun; a spare MG nest by the blue spawn for you to try.
// The loadout screen opens first (pick class, edit loadout, Deploy). Esc pauses (Esc in the pause menu
// or "Leave the battle" ends it). Stop() removes everything and gives the camera, cursor, hotkeys and the
// galaxy view back. The galaxy keeps running at its speed (vehicles and physics need a time scale).
//
// TEST HOOKS (static, usable from an Editor eval or the console):
//   Status()                    one-paragraph state of the battle
//   SelfTest()                  runs a scripted check of weapons, grenades, classes, loadouts, call-ins,
//                               turrets, revive, and returns a report (fails are marked FAIL)
//   FireAt(Vector3) / FireAt(i) aim the player's current weapon at a point / combatant i and fire once
//   CallIn(kind[, at])          place a call-in beacon (free) at a point (default 25 m ahead)
//   SimulateSeconds(n)          step the battle n seconds (50 Hz) without rendering
//   SetClass(cls) / Respawn(l)  redeploy the player as a class / with a loadout
//   Equip(slot), ThrowGrenade(kind), UseGadget(i), EnterNearest(), ExitVehicle()
//   SpawnEnemy(at, cls), DamagePlayer(n), DownPlayer(), RevivePlayer(), KillPlayer()
//   LoadoutJson(), SaveLoadout(), Pause(bool), SetFirstPerson(bool), OpenLoadout(), Restart(), Stop()
//
// 2026-12-18 (test battles): Start takes an optional field opener and battle setup, so the Test Battle
// launcher (Ground/TestBattles) builds land, coast, sea, underwater and urban fights with squads, vehicles
// with AI crews on both sides and turrets in one battle. EnterNearest walks to the nearest turret / vehicle
// before pressing E (it used to ask "can I enter from here?" from across the map, so nothing qualified);
// DownPlayer deals armour-piercing damage (armour used to soften it below lethal); Status() reports
// every side's shots, hits and rounds stopped by cover.
// ============================================================================================
public static class GroundCombatSandbox
{
    public static GcWorld World { get; private set; }
    public static GcPlayer Player { get; private set; }
    public static GcHud Hud { get; private set; }
    public static bool Active => World != null;
    public static bool SwallowsEscape => Active;
    public static float RespawnDelay = 5f;
    public static int BattleRadius = 9;

    static CelestialBody body;
    static System.Func<CelestialBody, bool> opener;
    static System.Action<GcWorld> setup;
    static System.Action afterStart;
    static GameObject host;
    /// The battle's own vehicles (spawned by a custom setup): removed with the battle.
    public static readonly List<VehicleBase> Vehicles = new List<VehicleBase>();
    static float savedFar, savedNear, savedFov;
    static Camera cam;
    static bool savedKeyboard;

    static readonly string[] BlueNames = { "Vance", "Okafor", "Lindqvist", "Tamura", "Reyes", "Brandt", "Achebe", "Novak", "Sato", "Quill", "Harrow", "Imre", "Duarte", "Kestrel", "Moreau" };
    static readonly string[] RedNames = { "Krell", "Vosk", "Iramo", "Tesk", "Ghal", "Murrow", "Zane", "Oskar", "Thane", "Rusk", "Kade", "Valen", "Strom", "Hekla", "Brask", "Orin", "Corvo", "Jex", "Lazar", "Pike" };

    // =========================================================================================
    // start / stop
    // =========================================================================================

    /// Build the battlefield for `body` and start a battle. `showLoadout` opens the loadout screen first.
    public static string Start(CelestialBody b, bool showLoadout = true) => Start(b, showLoadout, null, null, null);

    /// Start with a custom field opener (null: the capital, radius BattleRadius) and battle setup (null: the
    /// standard capture-point fight). A custom setup must Spawn the player (isPlayer) and may add squads,
    /// turrets and vehicles (add them to Vehicles so Stop removes them).
    public static string Start(CelestialBody b, bool showLoadout, System.Func<CelestialBody, bool> openField, System.Action<GcWorld> battleSetup, System.Action after = null)
    {
        if (b == null) return "No world selected.";
        if (b.surface == null) return $"{b.name} has no surface map.";
        Stop();
        opener = openField; setup = battleSetup; afterStart = after;
        bool opened;
        try { opened = openField != null ? openField(b) : BattlefieldViewer.OpenAtCapital(b, BattleRadius); }
        catch (System.Exception e) { Debug.LogException(e); opened = false; }
        if (!opened || BattlefieldViewer.Current == null) { if (BattlefieldViewer.Active) BattlefieldViewer.Close(); return "Could not build a battlefield here (see console)."; }
        b = BattlefieldViewer.Current.body ?? b;
        var d = BattlefieldViewer.Current;
        if (d == null) { BattlefieldViewer.Close(); return "Battlefield has no data."; }
        body = b;
        savedKeyboard = UIFactory.KeyboardCaptured;
        UIFactory.KeyboardCaptured = true;
        cam = Camera.main;
        if (cam != null) { savedFar = cam.farClipPlane; savedNear = cam.nearClipPlane; savedFov = cam.fieldOfView; cam.farClipPlane = Mathf.Max(cam.farClipPlane, 4000f); }

        World = GcWorld.Create(d, BattlefieldViewer.Instance.transform);
        try { (battleSetup ?? SetupBattle)(World); }
        catch (System.Exception e) { Debug.LogException(e); }
        if (World.player == null)
        {
            // A setup that failed (or forgot) still needs a player to hand the camera to.
            var l0 = GcLoadoutStore.For(GcLoadoutStore.LastClass, 0);
            var sq = new GcSquad(World, "Fireteam Talon", 0) { playerSquad = true, order = SquadOrder.Follow };
            World.squads.Add(sq);
            World.Spawn(l0, 0, World.spawn[0] != Vector3.zero ? World.spawn[0] : World.Centre, true, sq, "You");
            sq.templates.Add(l0);
        }
        Player = GcPlayer.Create(World, World.player, cam);
        Player.SetFirstPerson(false);
        BattlefieldViewer.CameraOwner = Player;
        Hud = GcHud.Create(World, Player);
        host = new GameObject("GroundCombatSandbox");
        host.AddComponent<GcSandboxDriver>();
        World.Message($"Battle for {b.name}: take the capture points");
        if (after != null) { try { after(); } catch (System.Exception e) { Debug.LogException(e); } }
        if (showLoadout) OpenLoadout();
        return $"Ground battle on {b.name}: {World.all.Count} soldiers, {World.objectives.points.Count} capture points, {World.turrets.Count} turrets.";
    }

    /// End the battle and give everything back.
    public static void Stop()
    {
        GcLoadoutScreen.Close();
        if (host != null) Object.Destroy(host);
        host = null;
        if (Hud != null) Object.Destroy(Hud.gameObject);
        Hud = null;
        if (Player != null) Object.Destroy(Player.gameObject);
        Player = null;
        bool had = World != null;
        foreach (var v in Vehicles) if (v != null) { v.Retire(); Object.Destroy(v.gameObject); }
        Vehicles.Clear();
        if (had) { VehicleProjectiles.Clear(); VehicleFx.Clear(); }
        if (World != null)
        {
            foreach (var t in World.turrets) if (t != null) DrivableRegistry.Unregister(t);
            foreach (var dp in World.deployables) dp.Dispose();
            Object.DestroyImmediate(World.gameObject);
        }
        World = null;
        if (had)
        {
            UIFactory.KeyboardCaptured = savedKeyboard;
            if (cam != null) { cam.farClipPlane = savedFar; cam.nearClipPlane = savedNear; cam.fieldOfView = savedFov; cam.enabled = true; }
            VehicleCamera.Unbind();
            BattlefieldViewer.CameraOwner = null;
            if (BattlefieldViewer.Active) BattlefieldViewer.Close();
            Cursor.lockState = CursorLockMode.None; Cursor.visible = true;
            GcModels.ClearCache();
        }
    }

    public static void Restart()
    {
        var b = body;
        var l = Player != null ? Player.PendingLoadout : null;
        Start(b, false, opener, setup, afterStart);
        if (l != null && World != null) Respawn(l);
    }

    // =========================================================================================
    // battle setup
    // =========================================================================================

    /// The battle axis over dry ground: blue in the south-west, red in the north-east, unless that is sea —
    /// then the other diagonals. `spread` is the fraction of the field from the centre to each spawn.
    public static void FindAxis(GcWorld w, out Vector3 bestA, out Vector3 bestB, float spread = 0.36f)
    {
        float S = w.d.sizeMetres;
        bestA = Vector3.zero; bestB = Vector3.zero; float bestScore = float.MinValue;
        for (int k = 0; k < 4; k++)
        {
            float ang = 45f + k * 90f;
            Vector3 dir = Quaternion.Euler(0f, ang, 0f) * Vector3.forward;
            Vector3 c = w.Centre;
            Vector3 a = w.FindStand(c - dir * S * spread, 60f), bb = w.FindStand(c + dir * S * spread, 60f);
            float score = Vector3.Distance(a, bb) - (w.WaterDepth(a) > 0.3f ? 999f : 0f) - (w.WaterDepth(bb) > 0.3f ? 999f : 0f);
            if (score > bestScore) { bestScore = score; bestA = a; bestB = bb; }
        }
    }

    static void SetupBattle(GcWorld w)
    {
        var d = w.d;
        FindAxis(w, out Vector3 bestA, out Vector3 bestB);
        w.spawn[0] = bestA; w.spawn[1] = bestB;
        Vector3 axis = bestB - bestA; axis.y = 0f;
        Vector3 side = Vector3.Cross(Vector3.up, axis.normalized);
        w.objectives.Add("A", w.FindStand(Vector3.Lerp(bestA, bestB, 0.27f), 40f), -1);
        w.objectives.Add("B", w.FindStand(Vector3.Lerp(bestA, bestB, 0.5f), 40f), -1);
        w.objectives.Add("C", w.FindStand(Vector3.Lerp(bestA, bestB, 0.76f), 40f), 1, true);
        if (axis.magnitude > 300f) w.objectives.Add("D", w.FindStand(Vector3.Lerp(bestA, bestB, 0.55f) + side * axis.magnitude * 0.28f, 50f), -1);
        float facingRed = Mathf.Atan2(axis.x, axis.z) * Mathf.Rad2Deg, facingBlue = facingRed + 180f;

        // BLUE.
        var stored = GcLoadoutStore.For(GcLoadoutStore.LastClass, 0);
        int species = stored.species;
        var team = new GcSquad(w, "Fireteam Talon", 0) { playerSquad = true, order = SquadOrder.Follow };
        w.squads.Add(team);
        var me = w.Spawn(stored, 0, bestA, true, team, "You");
        team.templates.Add(stored);
        int bn = 0;
        foreach (var cls in new[] { SoldierClass.Medic, SoldierClass.Assault, SoldierClass.Heavy, SoldierClass.Engineer })
            AddMember(w, team, cls, species, 0, bestA - side * 4f + side * (bn % 4) * 2.5f, BlueNames[bn++ % BlueNames.Length]);
        team.anchor = bestA;
        MakeSquad(w, "Spear", 0, species, bestA + side * 25f, new[] { SoldierClass.Rifleman, SoldierClass.Rifleman, SoldierClass.Assault, SoldierClass.Medic, SoldierClass.Recon }, BlueNames, ref bn, SquadOrder.Advance);
        MakeSquad(w, "Lance", 0, species, bestA - side * 25f, new[] { SoldierClass.Rifleman, SoldierClass.Heavy, SoldierClass.Engineer, SoldierClass.Assault, SoldierClass.Rifleman }, BlueNames, ref bn, SquadOrder.Advance);

        // RED (a different species where the database has one).
        int redSp = SpeciesDatabase.All.Count > 2 ? 2 : 0;
        int rn = 0;
        MakeSquad(w, "Red Claw", 1, redSp, bestB + side * 25f, new[] { SoldierClass.Rifleman, SoldierClass.Assault, SoldierClass.Assault, SoldierClass.Medic, SoldierClass.Heavy }, RedNames, ref rn, SquadOrder.Advance);
        MakeSquad(w, "Red Fang", 1, redSp, bestB - side * 25f, new[] { SoldierClass.Rifleman, SoldierClass.Rifleman, SoldierClass.Recon, SoldierClass.Engineer, SoldierClass.Medic }, RedNames, ref rn, SquadOrder.Advance);
        MakeSquad(w, "Red Talon", 1, redSp, bestB, new[] { SoldierClass.Assault, SoldierClass.Heavy, SoldierClass.Rifleman, SoldierClass.Rifleman }, RedNames, ref rn, SquadOrder.Advance);
        var depot = w.objectives.points[2].pos;
        var garrison = MakeSquad(w, "Depot Guard", 1, redSp, depot, new[] { SoldierClass.Heavy, SoldierClass.Pilot, SoldierClass.Rifleman, SoldierClass.Pilot }, RedNames, ref rn, SquadOrder.Hold);
        garrison.SetOrder(SquadOrder.Hold, depot);

        // Turrets.
        var mg = GcStaticTurret.Create(w, GcTurretKind.MgNest, depot - axis.normalized * 12f + side * 6f, facingBlue);
        var art = GcStaticTurret.Create(w, GcTurretKind.Artillery, Vector3.Lerp(depot, bestB, 0.6f) + side * 10f, facingBlue);
        GcStaticTurret.Create(w, GcTurretKind.Flak, bestB - side * 14f, facingBlue);
        GcStaticTurret.Create(w, GcTurretKind.MgNest, bestA + axis.normalized * 14f + side * 8f, facingRed);
        GcStaticTurret.Create(w, GcTurretKind.Flak, bestA - side * 16f, facingRed);
        if (garrison.members.Count > 1) mg.Man(garrison.members[1]);
        if (garrison.members.Count > 3) art.Man(garrison.members[3]);

        me.yaw = facingRed;
        Debug.Log($"[GroundCombat] battle set up: {w.all.Count} soldiers, {w.objectives.points.Count} points, {w.turrets.Count} turrets; field {d.sizeMetres:0} m.");
    }

    public static Combatant AddMember(GcWorld w, GcSquad sq, SoldierClass cls, int species, int team, Vector3 at, string name)
    {
        var l = GcClasses.Default(cls, species);
        if (team == 1) { l.primary = new Color(0.55f, 0.18f, 0.14f); l.secondary = new Color(0.25f, 0.22f, 0.2f); l.helmet = 4; l.emblem = 4; }
        else { l.helmet = Random.Range(0, GcClasses.Helmets.Length); }
        var c = w.Spawn(l, team, at, false, sq, name);
        sq.templates.Add(l);
        return c;
    }

    public static GcSquad MakeSquad(GcWorld w, string name, int team, int species, Vector3 at, SoldierClass[] classes, string[] names, ref int n, SquadOrder order)
    {
        var sq = new GcSquad(w, name, team) { order = order, anchor = at, orderPos = at };
        w.squads.Add(sq);
        for (int i = 0; i < classes.Length; i++)
            AddMember(w, sq, classes[i], species, team, at + new Vector3((i % 3 - 1) * 3f, 0f, (i / 3) * 3f), names[n++ % names.Length]);
        return sq;
    }

    // =========================================================================================
    // player flow
    // =========================================================================================

    public static void Pause(bool on)
    {
        if (World == null) return;
        World.paused = on;
        World.fx.SetPaused(on);
        if (!on) GcLoadoutScreen.Close();
    }

    public static void OpenLoadout()
    {
        if (World == null) return;
        Pause(true);
        var start = Player != null ? Player.PendingLoadout : null;
        GcLoadoutScreen.Show(start, l =>
        {
            if (Player != null) Player.PendingLoadout = l;
            bool alive = World.player.life != GcLife.Dead;
            bool fresh = World.time < 1f;
            if (fresh || !alive || World.player.deathT >= RespawnDelay) Respawn(l, fresh ? World.player.pos : (Vector3?)null);
            else World.Message($"{l.cls} loadout ready: it applies when you next deploy");
            Pause(false);
        }, () => Pause(true));
    }

    /// Redeploy the player with a loadout (at `at`, else the forward-most blue point, else the spawn).
    public static string Respawn(GcLoadout l, Vector3? at = null)
    {
        if (World == null) return "No battle.";
        var w = World;
        var me = w.player;
        if (Player != null && Player.driving != null) ExitVehicle();
        if (l != null && Player != null) Player.PendingLoadout = l.Copy();
        Vector3 where = at ?? DeployPoint(w);
        w.Respawn(me, where, l ?? Player?.PendingLoadout);
        int i = me.squad != null ? me.squad.members.IndexOf(me) : -1;
        if (i >= 0 && i < me.squad.templates.Count) me.squad.templates[i] = me.loadout;
        Player?.OnRespawned();
        return $"Deployed as {me.cls.name} at {w.Local(where)}";
    }

    static Vector3 DeployPoint(GcWorld w)
    {
        Vector3 best = w.spawn[0]; float bd = float.MaxValue;
        foreach (var p in w.objectives.points)
        {
            if (p.owner != 0 || p.contested) continue;
            float d = Vector3.Distance(p.pos, w.spawn[1]);
            if (d < bd) { bd = d; best = p.pos - (w.spawn[1] - w.spawn[0]).normalized * 15f; }
        }
        return best;
    }

    public static string SetClass(SoldierClass cls)
    {
        var l = GcLoadoutStore.For(cls, World != null ? World.player.loadout.species : 0);
        return Respawn(l, World != null ? World.player.pos : (Vector3?)null);
    }

    public static void SetFirstPerson(bool fp) { if (Player != null) Player.SetFirstPerson(fp); }

    // =========================================================================================
    // test hooks
    // =========================================================================================

    public static string Status()
    {
        if (World == null) return "Ground combat: not running.";
        var w = World;
        var me = w.player;
        var sb = new StringBuilder(512);
        sb.Append($"t={w.time:0.0}s paused={w.paused} | You: {me.cls.name} {me.life} hp {me.hp:0}/{me.maxHp:0} shield {me.shield:0} at {w.Local(me.pos)} stance {me.stance}");
        var ws = me.Weapon;
        if (ws != null) sb.Append($" | {ws.def.name} {ws.mag}/{ws.reserve} heat {ws.heat:0.00}{(ws.reloading ? " reloading" : "")}");
        sb.Append($" | grenades {me.grenades} medkits {me.medkits} gadgets {me.gadgetCharges[0]}/{me.gadgetCharges[1]}");
        if (Player != null && Player.driving != null) sb.Append($" | in {Player.driving.DisplayName}");
        sb.Append($"\nBlue {w.Alive(0)} alive strength {w.strength[0]:0.0} supply {w.supply[0]:0.0} | Red {w.Alive(1)} alive strength {w.strength[1]:0.0} supply {w.supply[1]:0.0}");
        sb.Append(" | points ");
        foreach (var p in w.objectives.points) sb.Append($"{p.name}:{(p.owner < 0 ? "-" : p.owner == 0 ? "B" : "R")}{p.progress:+0.00;-0.00}{(p.contested ? "!" : "")} ");
        int allHits = w.hitsBy[0] + w.hitsBy[1], allShots = w.shotsBy[0] + w.shotsBy[1];
        sb.Append($"\nshots {w.shotsFired} | soldier accuracy (hand-held rounds at soldiers) {allHits}/{allShots} ({Pct(allHits, allShots)}) blue {w.hitsBy[0]}/{w.shotsBy[0]} ({Pct(w.hitsBy[0], w.shotsBy[0])}) red {w.hitsBy[1]}/{w.shotsBy[1]} ({Pct(w.hitsBy[1], w.shotsBy[1])}) blockedByCover {w.blockedShots}");
        sb.Append($"\nturrets blue {w.turretHits[0]}/{w.turretShots[0]} red {w.turretHits[1]}/{w.turretShots[1]} | soldiers at vehicles blue {w.vsVehicleHits[0]}/{w.vsVehicleShots[0]} red {w.vsVehicleHits[1]}/{w.vsVehicleShots[1]} | ordnance fired blue {w.ordnanceShots[0]} red {w.ordnanceShots[1]} | player shots {w.playerShots} hits {w.hitsLanded}");
        sb.Append($"\nexplosions {w.explosions} projectiles {w.ActiveProjectiles} deployables {w.deployables.Count} turrets {w.turrets.Count} drivables {DrivableRegistry.All.Count} callIns {w.callIns.executed} active {w.callIns.ActiveEffects} | kills {me.kills} deaths {me.deaths}");
        if (w.winner >= 0) sb.Append($"\n{w.result}");
        return sb.ToString();
    }

    public static string Pct(int a, int b) => b > 0 ? $"{100f * a / b:0.#}%" : "-";

    /// Aim at a point and pull the trigger once (one shot / burst / pump).
    public static string FireAt(Vector3 target)
    {
        if (World == null) return "No battle.";
        var w = World; var me = w.player;
        if (me.life != GcLife.Alive) return "Player is not alive.";
        int before = w.shotsFired, hits = w.hitsLanded;
        Vector3 to = target - me.Eye;
        me.yaw = Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg;
        if (Player != null) { Player.camYaw = me.yaw; Player.camPitch = Mathf.Asin(Mathf.Clamp(to.normalized.y, -1f, 1f)) * Mathf.Rad2Deg; }
        me.swapT = 0f; me.sprinting = false; me.wantSprint = false;
        var ws = me.Weapon;
        if (ws != null) { ws.nextShot = 0f; ws.reloading = false; if (!ws.def.UsesHeat && ws.mag == 0) ws.mag = Mathf.Max(1, ws.def.mag); }
        // Aimed (sights up), and an automatic gets a short burst: one hip-fired round from a wide-cone gun
        // (Anvil LMG, Hornet machine pistol) missed a 22 m target about half the time, so the self-test
        // flickered between pass and fail.
        bool keepAds = me.ads;
        me.ads = true;
        bool auto = ws != null && ws.def.mode == GcFireMode.Auto;
        int steps = auto ? 20 : 4;
        for (int i = 0; i < steps; i++)
        {
            me.aimDir = (target - me.Muzzle).normalized;
            me.trigger = i == 0 || (ws != null && ws.def.mode == GcFireMode.Beam && i < 3) || (auto && w.hitsLanded == hits);
            w.Step(0.02f);
        }
        me.trigger = false;
        me.ads = keepAds;
        // Let travel-time projectiles land.
        for (int i = 0; i < 150 && w.ActiveProjectiles > 0; i++) w.Step(0.02f);
        return $"fired {w.shotsFired - before} ({ws?.def.name}), hits {w.hitsLanded - hits}; {Status()}";
    }

    public static string FireAt(int combatantIndex)
    {
        if (World == null) return "No battle.";
        if (combatantIndex < 0 || combatantIndex >= World.all.Count) return "No such combatant.";
        var t = World.all[combatantIndex];
        string r = FireAt(t.Chest);
        return $"target {t.name} ({t.team}) hp {t.hp:0} {t.life}; " + r;
    }

    /// Nearest living enemy to the player (for tests).
    public static Combatant NearestEnemy()
    {
        if (World == null) return null;
        Combatant best = null; float bd = float.MaxValue;
        foreach (var c in World.all)
        {
            if (c.team == World.player.team || c.life == GcLife.Dead) continue;
            float d = Vector3.Distance(c.pos, World.player.pos);
            if (d < bd) { bd = d; best = c; }
        }
        return best;
    }

    public static string CallIn(CallInKind kind, Vector3? at = null)
    {
        if (World == null) return "No battle.";
        var me = World.player;
        Vector3 p = at ?? World.OnGround(me.pos + me.Forward * 25f);
        World.callIns.PlaceBeacon(kind, p, me.pos, me.team, me, true);
        return $"{GcCallIns.Def(kind).name} beacon at {World.Local(p)}; fires in {GcCallIns.Def(kind).delay:0.#}s";
    }

    public static string SimulateSeconds(float seconds)
    {
        if (World == null) return "No battle.";
        int n = Mathf.Clamp(Mathf.CeilToInt(seconds / 0.02f), 1, 30000);
        for (int i = 0; i < n; i++) World.Step(0.02f);
        return Status();
    }

    public static string Equip(int slot) { if (Player == null) return "No battle."; Player.Equip(Mathf.Clamp(slot, 0, 1)); return World.player.Weapon.def.name; }

    public static string ThrowGrenade(WeaponId kind = WeaponId.FragGrenade, Vector3? at = null)
    {
        if (World == null) return "No battle.";
        var me = World.player;
        var g = GcWeapons.Get(kind);
        Vector3 target = at ?? me.pos + me.Forward * 15f;
        me.grenades = Mathf.Max(me.grenades, 1);
        bool ok = World.Throw(me, g, GcWorld.LobVelocity(me.Eye, target, g.speed, g.gravity), 0f);
        return ok ? $"{g.name} thrown at {World.Local(target)}" : "Could not throw";
    }

    public static string UseGadget(int i)
    {
        if (Player == null) return "No battle.";
        var me = World.player;
        var g = me.Gadget(i);
        bool ok = Player.UseGadget(i);
        return ok ? $"Used {g}; deployables {World.deployables.Count}" : $"Could not use {g}";
    }

    /// Walk to the nearest free turret or vehicle and press E. `kind`: null any, "turret", "mg" (an MG nest),
    /// "vehicle". The old version asked DrivableRegistry.Nearest(pos, 1e6) — but Nearest also asks each
    /// drivable CanEnter(pos), i.e. "within 4 m of the seat?", from where the player stood: nothing qualified.
    public static string EnterNearest(string kind = null)
    {
        if (Player == null) return "No battle.";
        var me = World.player;
        if (me.life != GcLife.Alive) Respawn(null, me.pos);
        if (Player.driving != null) ExitVehicle();
        DrivableRegistry.Prune();
        IDrivable best = null; float bd = float.MaxValue;
        foreach (var d in DrivableRegistry.All)
        {
            if (d == null || d.Root == null) continue;
            if (d is GcStaticTurret t)
            {
                if (kind == "vehicle" || t.destroyed || t.gunner != null) continue;
                if (kind == "mg" && t.kind != GcTurretKind.MgNest) continue;
            }
            else if (kind == "turret" || kind == "mg") continue;
            if (d is VehicleBase vb && (vb.Dead || vb.FreeSeat(0) < 0)) continue;
            float dd = (d.Root.position - me.pos).sqrMagnitude;
            if (dd < bd) { bd = dd; best = d; }
        }
        if (best == null) return $"No free {(kind ?? "drivable")} on the field ({DrivableRegistry.All.Count} registered).";
        // Walk there: beside a vehicle's hull, or behind a turret's seat.
        Vector3 stand;
        if (best is VehicleBase v) stand = v.ExitPoint();
        else if (best is GcStaticTurret tt) stand = tt.SeatAnchor(0).position - tt.transform.forward * 0.4f;
        else stand = best.SeatAnchor(0) != null ? best.SeatAnchor(0).position : best.Root.position;
        me.pos = stand; me.vel = Vector3.zero;
        bool can; try { can = best.CanEnter(me.pos); } catch { can = false; }
        bool ok = can && Player.EnterDrivable(best);
        return ok ? $"In {Player.driving.DisplayName}" : $"Could not enter {best.DisplayName} (CanEnter {can})";
    }

    /// Put a parked vehicle of `kind` on blue's side near the player (tests; added to Vehicles).
    public static VehicleBase SpawnVehicle(VehicleKind kind, int team = 0, Vector3? near = null, bool ai = false)
    {
        if (World == null) return null;
        var spec = VehicleCatalog.Spec(kind);
        Vector3 want = near ?? World.player.pos + World.player.Forward * 14f;
        if (!VehicleSandbox.FindSpot(spec, want, 0f, 200f, out Vector3 at)) at = want;
        var v = VehicleCatalog.Spawn(kind, VehicleWorld.SpawnHeight(spec, at), World.player.yaw, team, World.Root);
        v.GraceFor(3f);
        if (ai) VehicleAI.Attach(v);
        Vehicles.Add(v);
        return v;
    }

    public static string ExitVehicle()
    {
        if (Player == null || Player.driving == null) return "Not in a vehicle.";
        var mi = typeof(GcPlayer).GetMethod("ExitVehicle", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        mi?.Invoke(Player, null);
        return "Out";
    }

    /// Drive the current vehicle / turret for `seconds` with the given input (tests).
    public static string Drive(DriveInput input, float seconds = 1f)
    {
        if (Player == null || Player.driving == null) return "Not in a vehicle.";
        int n = Mathf.CeilToInt(seconds / 0.02f);
        for (int i = 0; i < n; i++) { Player.driving.Drive(input, 0.02f); World.Step(0.02f); }
        return Status();
    }

    public static Combatant SpawnEnemy(Vector3? at = null, SoldierClass cls = SoldierClass.Rifleman)
    {
        if (World == null) return null;
        var me = World.player;
        var sq = World.squads.Find(s => s.team == 1);
        var l = GcClasses.Default(cls, 0);
        return World.Spawn(l, 1, at ?? me.pos + me.Forward * 30f, false, sq, RedNames[World.all.Count % RedNames.Length]);
    }

    public static string DamagePlayer(float dmg)
    {
        if (World == null) return "No battle.";
        var me = World.player;
        World.Damage(me, new CombatHit { damage = dmg, kind = GcDamage.Bullet, point = me.Chest, dir = me.Forward, team = 1, distance = 20f });
        return $"hp {me.hp:0} shield {me.shield:0} {me.life}";
    }

    /// Lethal (armour-piercing) damage: the player must go DOWN, not die.
    public static string DownPlayer()
    {
        if (World == null) return "No battle.";
        var me = World.player;
        if (me.life != GcLife.Alive) return $"Player is {me.life}.";
        // Point-blank (no cover reduction for crouched / prone targets past 8 m: after a revive the player is
        // crouched, and cover took the hit below lethal) and armour-piercing (armour softened it before).
        World.Damage(me, new CombatHit { damage = (me.hp + me.shield) * 1.5f + 10f, kind = GcDamage.Bullet, armourPen = 1f, point = me.Chest, dir = me.Forward, team = 1, distance = 1f });
        return $"hp {me.hp:0} shield {me.shield:0} {me.life} (bleeds out in {me.downT:0} s, sidearm {me.Weapon?.def.name})";
    }

    public static string RevivePlayer()
    {
        if (World == null) return "No battle.";
        var me = World.player;
        if (me.life != GcLife.Downed) return $"Player is {me.life}.";
        Combatant medic = null;
        foreach (var c in me.squad.members) if (c != me && c.life == GcLife.Alive) { medic = c; break; }
        return World.Revive(medic ?? me, me) ? $"Revived: hp {me.hp:0}" : "Revive failed";
    }

    public static string KillPlayer() { if (World == null) return "No battle."; var me = World.player; World.Die(me, null, WeaponId.Explosion, false, me.pos); return $"{me.life}"; }

    public static string LoadoutJson() => World != null ? GcLoadoutStore.Json(World.player.loadout) : "No battle.";
    public static string SaveLoadout() { if (World == null) return "No battle."; GcLoadoutStore.Put(World.player.loadout); return GcLoadoutStore.Path; }

    /// A scripted run through the systems; returns a line per check.
    public static string SelfTest()
    {
        if (World == null) return "Start a battle first (GroundCombatSandbox.Start(body, false)).";
        var w = World;
        var me = w.player;
        var sb = new StringBuilder();
        void Check(string what, bool ok, string info = "") => sb.Append(ok ? "ok   " : "FAIL ").Append(what).Append(info.Length > 0 ? " — " + info : "").Append('\n');
        Pause(false);
        // Deterministic: the live battle's AI (soldiers, turret gunners, vehicles) holds still and holds fire
        // until the last step, so no stray round kills the player mid-check (it did: the medkit and the last
        // five weapons failed with the player dead).
        w.aiFrozen = true;
        try { SelfTestSteps(w, me, Check); }
        catch (System.Exception e) { Check("self-test threw", false, e.Message); }
        finally { w.aiFrozen = false; }
        // Battle runs.
        string s = SimulateSeconds(20f);
        Check("20 s of battle", true, s.Replace('\n', ' '));
        Pause(false);
        return sb.ToString();
    }

    static void SelfTestSteps(GcWorld w, Combatant me, System.Action<string, bool, string> Check0)
    {
        void Check(string what, bool ok, string info = "") => Check0(what, ok, info);

        // Classes and loadouts.
        foreach (var cls in GcClasses.AllClasses)
        {
            string r = SetClass(cls);
            Check($"class {cls}", me.cls.cls == cls && me.life == GcLife.Alive && me.Weapon != null, $"{me.Weapon?.def.name}, hp {me.maxHp:0}, gadgets {me.loadout.gadget1}/{me.loadout.gadget2}");
        }
        string json = LoadoutJson();
        var back = GcLoadoutStore.FromJson(json);
        Check("loadout JSON round trip", back != null && back.cls == me.loadout.cls && back.primaryWeapon == me.loadout.primaryWeapon, $"{json.Length} chars");

        // Every hand weapon: a fresh dummy 15 m ahead (melee 1.5 m), the player alive and topped up.
        SetClass(SoldierClass.Rifleman);
        foreach (var id in new[] { WeaponId.AssaultRifle, WeaponId.BattleRifle, WeaponId.Smg, WeaponId.Shotgun, WeaponId.Dmr, WeaponId.Sniper, WeaponId.Lmg, WeaponId.RocketLauncher, WeaponId.GrenadeLauncher, WeaponId.PlasmaRifle, WeaponId.BeamLance, WeaponId.Sidearm, WeaponId.MachinePistol, WeaponId.Knife })
        {
            if (me.life != GcLife.Alive) Respawn(null, me.pos);
            me.hp = me.maxHp; me.stance = GcStance.Stand; me.wantStance = GcStance.Stand; me.vel = Vector3.zero;
            me.weapons[0] = new GcWeaponState(GcWeapons.Get(id));
            me.current = 0; me.swapT = 0f; me.RefreshWeaponMesh();
            var t = SpawnEnemy(w.FindStand(me.pos + me.Forward * (id == WeaponId.Knife ? 1.5f : 15f), 3f));
            t.brain = null;
            float hp0 = t.hp + t.shield;
            int hits = w.hitsLanded;
            if (id == WeaponId.Knife) { me.yaw = Mathf.Atan2(t.pos.x - me.pos.x, t.pos.z - me.pos.z) * Mathf.Rad2Deg; w.Melee(me); w.Step(0.02f); }
            else FireAt(t.Chest);
            Check($"weapon {GcWeapons.Get(id).name}", t.hp + t.shield < hp0 || t.life != GcLife.Alive || w.hitsLanded > hits, $"target {hp0:0} -> {t.hp + t.shield:0} {t.life}");
            w.Die(t, null, WeaponId.Explosion, false, t.pos);
        }

        // Grenades.
        foreach (var g in GcClasses.Grenades)
        {
            int ex = w.explosions, z = w.zones.Count;
            var t = SpawnEnemy(me.pos + me.Forward * 12f);
            t.brain = null;
            float hp0 = t.hp + t.shield;
            ThrowGrenade(g, t.pos);
            for (int i = 0; i < 250; i++) w.Step(0.02f);
            bool ok = w.explosions > ex || w.zones.Count > z || t.empT > 0f || t.hp + t.shield < hp0;
            Check($"grenade {GcWeapons.Get(g).name}", ok, $"explosions +{w.explosions - ex}, zones {w.zones.Count}");
            if (t.life != GcLife.Dead) w.Die(t, null, WeaponId.Explosion, false, t.pos);
        }

        // Gadgets.
        SetClass(SoldierClass.Engineer);
        int dep = w.deployables.Count;
        UseGadget(0); UseGadget(1);
        Check("engineer gadgets", w.deployables.Count > dep, $"{me.loadout.gadget1}/{me.loadout.gadget2}, deployables {dep} -> {w.deployables.Count}");
        SetClass(SoldierClass.Medic);
        DamagePlayer(60f);
        float h0 = me.hp;
        w.UseMedkit(me);
        SimulateSeconds(3f);
        Check("medkit heals", me.hp > h0, $"{h0:0} -> {me.hp:0}");
        DownPlayer();
        Check("downed state", me.life == GcLife.Downed, $"{me.life}");
        RevivePlayer();
        Check("revive", me.life == GcLife.Alive, $"{me.life} hp {me.hp:0}");

        // Call-ins.
        foreach (var k in GcCallIns.AllKinds)
        {
            int ex = w.explosions, n = w.callIns.executed;
            CallIn(k, w.OnGround(me.pos + me.Forward * 60f));
            SimulateSeconds(GcCallIns.Def(k).delay + 4f);
            Check($"call-in {GcCallIns.Def(k).name}", w.callIns.executed > n, $"explosions +{w.explosions - ex}");
            if (me.life != GcLife.Alive) Respawn(null, me.pos);
        }

        // Downed: crawl and use the sidearm, then bleed out.
        if (me.life != GcLife.Alive) Respawn(null, me.pos);
        DownPlayer();
        bool downedSidearm = me.life == GcLife.Downed && me.current == 1;
        int sh0 = w.shotsFired;
        if (me.life == GcLife.Downed) { me.aimDir = me.Forward; for (int i = 0; i < 60 && me.life == GcLife.Downed; i++) { me.trigger = i % 2 == 0; w.Step(0.02f); } me.trigger = false; }
        Check("downed: sidearm fires", downedSidearm && w.shotsFired > sh0, $"{me.life}, slot {me.current}, shots +{w.shotsFired - sh0}");
        if (me.life == GcLife.Downed) me.downT = Mathf.Min(me.downT, 0.5f);   // skip most of the bleed-out (a medic might revive)
        SimulateSeconds(1f);
        Check("downed: bleeds out", me.life == GcLife.Dead, $"{me.life} ({w.downedSeconds:0} s bleed-out)");
        Respawn(null, w.spawn[0]);

        // Turrets: an MG nest. The battle's nests are all crewed, so put an empty one beside the player.
        if (me.life != GcLife.Alive) Respawn(null, w.spawn[0]);
        GcStaticTurret.Create(w, GcTurretKind.MgNest, me.pos + me.Forward * 5f, me.yaw);
        string entered = EnterNearest("mg");
        bool inTurret = Player.driving is GcStaticTurret;
        Check("enter MG nest (E)", inTurret, entered);
        if (inTurret)
        {
            int shots = w.shotsFired;
            Drive(new DriveInput { fire1 = true }, 1f);
            Check("fire from turret", w.shotsFired > shots, $"shots +{w.shotsFired - shots}");
            ExitVehicle();
            Check("exit (E)", Player.driving == null && me.vehicle == null);
        }
        // A vehicle (one is parked beside you if the field has none).
        bool anyVehicle = false;
        foreach (var d in DrivableRegistry.All) if (d is VehicleBase vb && !vb.Dead && vb.FreeSeat(0) >= 0) anyVehicle = true;
        if (!anyVehicle) SpawnVehicle(VehicleKind.Buggy);
        entered = EnterNearest("vehicle");
        bool inVehicle = Player.driving is VehicleBase;
        Check("enter vehicle (E)", inVehicle, entered);
        if (inVehicle) { ExitVehicle(); Check("exit vehicle (E)", Player.driving == null && me.vehicle == null); }

    }
}

/// Per-frame glue: Esc pause, redeploy keys, stop when the battlefield goes away.
[DefaultExecutionOrder(10030)]
public class GcSandboxDriver : MonoBehaviour
{
    void Update()
    {
        var w = GroundCombatSandbox.World;
        if (w == null || !BattlefieldViewer.Active) { GroundCombatSandbox.Stop(); return; }
        if (Input.GetKeyDown(KeyCode.Escape))
        {
            if (GcLoadoutScreen.Open) { GcLoadoutScreen.Close(); if (w.player.life == GcLife.Alive && w.time > 0.5f) GroundCombatSandbox.Pause(true); }
            else GroundCombatSandbox.Pause(!w.paused);
        }
        var me = w.player;
        if (me.life == GcLife.Dead && !w.paused && !GcLoadoutScreen.Open)
        {
            if (Input.GetKeyDown(KeyCode.L)) GroundCombatSandbox.OpenLoadout();
            else if (me.deathT >= GroundCombatSandbox.RespawnDelay && (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)))
                GroundCombatSandbox.Respawn(GroundCombatSandbox.Player?.PendingLoadout);
        }
        else if (w.paused && Input.GetKeyDown(KeyCode.L) && !GcLoadoutScreen.Open) GroundCombatSandbox.OpenLoadout();
    }
}
