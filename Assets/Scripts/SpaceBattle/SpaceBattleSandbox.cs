using System.Collections.Generic;
using System.Text;
using UnityEngine;

// ============================================================================================
// SPACE BATTLE SANDBOX — fly a starfighter, bomber, interceptor or gunboat, or command a capital ship, in a
// self-contained space arena (2026-12-18)
//
// Jacob: "I want it so that we can do little test battles and stuff in the different settings and
// contexts. I want to be able to have space battles and space station takeovers and underwater battles and
// land battles... fully drivable controllable ... flying vehicles..."
// Feel target: the starfighter dogfights and capital-ship assaults of the big sci-fi shooters, in our own
// designs (Kestrel, Needle, Anvil, Warden, the Vanguard-class Resolute...).
//
// ISOLATION. The arena is built far from the galaxy (Origin, y = -60000: no galaxy camera looks there) under
// its own root. Opening it pauses the galaxy (TimeControl; the sandbox runs on unscaled time), takes the main
// camera (CameraController stands down while OwnsCamera), hides the screen-fixed SpaceBackground (the arena
// has its own star sphere, gas giant and sun: SbSky) and swaps RenderSettings. Stop() puts the camera, sky,
// lighting, time scale, keyboard capture and cursor back exactly as they were. Nothing touches Units,
// CombatManager or the save: the fight is the sandbox's own data (SbWorld).
//
// MODES (SbModes): Dogfight, Fleet (destroy the enemy flagship), Escort (haulers to the jump point),
// Asteroids (the Deepcut mining rig in a dense field), Siege (station takeover phase 1; StationAssault).
// CRAFTS (SbSpecs / SbModels): Starfighter, Bomber, Interceptor, Gunboat, Capital (the bridge of the
// Resolute: broadside batteries, point defence, spinal lance, orders to the escorts), BoardingCraft.
//
// CONTROLS — flight: mouse = virtual stick (pitch / yaw), A/D roll, W/S throttle, Shift boost, Ctrl or
// Space drift, LMB guns, RMB seeker / torpedo (hold the target in the cone to lock), F flares, Tab next
// target, T target nearest the reticle, Y target my attacker, G next subsystem, V cockpit, 1-4 wing orders,
// C change craft, R respawn, B launch boarding craft (siege), H help, Esc pause, Backspace leave.
// Capital: W/S throttle, A/D turn, R/F pitch, mouse look (batteries aim where you look), LMB broadside,
// hold RMB to charge the lance, wheel zoom, 1-4 escort orders.
//
// TEST HOOKS (no human needed):
//   SpaceBattleSandbox.Start(SpaceBattleMode.Fleet, SpaceCraft.Bomber) / Start("fleet", "bomber") -> bool
//   SpaceBattleSandbox.Status()            multi-line report
//   SpaceBattleSandbox.Simulate(30f)       steps 30 s at 50 Hz synchronously (the player flies on autopilot);
//                                          returns kills / hits / losses / shots per side and the objective
//   SpaceBattleSandbox.FireAll()           points the player at the nearest enemy, forces a lock, fires every
//                                          weapon once, lets the rounds land (<= 8 s) and reports hits
//   SpaceBattleSandbox.Stop()
// Sandbox window row: "Space battle: <mode> <craft>" with Start / Stop.
//
// STRATEGIC BATTLES (2026-12-18, StrategicBattle). StartStrategic(setup) opens the same arena with no mode
// script: StrategicBattle builds both sides from real Units, drives input / camera / the HUD (SbHost hands
// it the frame while Strategic), and writes the result back. In that mode the sandbox's own spawning keys
// (C change craft, R respawn, B board, Enter replay) do nothing: every craft stands for a real ship.
// ============================================================================================
public static class SpaceBattleSandbox
{
    public static readonly Vector3 Origin = new Vector3(0f, -60000f, 0f);
    public static SbWorld World { get; private set; }
    public static bool Running => World != null;
    /// CameraController stands down while this is true (the arena or a station interior owns the camera).
    public static bool OwnsCamera => Running || StationAssault.OwnsCamera;
    public static SpaceBattleMode Mode { get; private set; }
    public static SpaceCraft Craft { get; private set; }
    public static SpaceBattleMode SelectedMode = SpaceBattleMode.Dogfight;
    public static SpaceCraft SelectedCraft = SpaceCraft.Starfighter;
    public static Vector2 Stick;
    public static SbOrder CurrentOrder = SbOrder.Free;
    public static Vector3 SunPos => Origin + SbSky.SunDirection * 200000f;
    public static bool Paused;
    public static int Deaths { get; private set; }

    static GameObject host;
    static SbSky sky;
    static Camera cam;
    static readonly ArenaIsolation iso = new ArenaIsolation();
    static bool stopping;
    static bool boardingStart;

    /// A strategic battle (StrategicBattle) owns the arena: real ships, its own input, camera and HUD.
    public static bool Strategic { get; private set; }
    /// Raised by Stop() after the arena is torn down (StrategicBattle writes its result back if it was not
    /// the one stopping it).
    public static event System.Action Stopped;
    public static SbSky Sky => sky;
    public static Camera Cam => cam;

    // =========================================================================================
    // start / stop
    // =========================================================================================

    public static bool Start(SpaceBattleMode mode, SpaceCraft craft) { StationAssault.Stop(); return StartInternal(mode, craft, false); }

    /// String overload for scripts and the test-battle launcher: Start("fleet", "bomber").
    public static bool Start(string mode, string craft)
    {
        if (!System.Enum.TryParse(mode?.Replace(" ", ""), true, out SpaceBattleMode m)) { Debug.LogWarning($"[SpaceBattle] unknown mode '{mode}' ({string.Join(", ", System.Enum.GetNames(typeof(SpaceBattleMode)))})."); return false; }
        if (!System.Enum.TryParse(craft?.Replace(" ", ""), true, out SpaceCraft c)) { Debug.LogWarning($"[SpaceBattle] unknown craft '{craft}' ({string.Join(", ", System.Enum.GetNames(typeof(SpaceCraft)))})."); return false; }
        return Start(m, c);
    }

    internal static bool StartInternal(SpaceBattleMode mode, SpaceCraft craft, bool boarding)
    {
        Stop();
        StationAssault.StopInterior();
        cam = Camera.main;
        if (cam == null) { Debug.LogWarning("[SpaceBattle] no main camera."); return false; }
        // Whoever else owns the camera lets go first.
        if (GroundCombatSandbox.Active) GroundCombatSandbox.Stop();
        if (VehicleSandbox.Running) VehicleSandbox.Stop();
        if (BattlefieldViewer.Active) BattlefieldViewer.Close();
        if (SurfaceCamera.Active) SurfaceCamera.Exit();
        if (FreeFlyCamera.Active) FreeFlyCamera.Land();
        if (GroundUnitGallery.Active) GroundUnitGallery.Close();

        iso.Save(cam);   // camera, RenderSettings, time scale, keyboard, space background, the scene's own directional lights

        Mode = mode; Craft = craft; SelectedMode = mode; SelectedCraft = craft == SpaceCraft.BoardingCraft ? SelectedCraft : craft;
        boardingStart = boarding;
        host = new GameObject("SpaceBattleSandbox");
        host.AddComponent<SbHost>();
        host.AddComponent<SbHud>();
        SbAudio.Attach(host);
        World = new SbWorld(host.transform, Origin);
        sky = new SbSky(host.transform, Origin, 4242 + (int)mode);

        cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = Color.black;
        cam.nearClipPlane = 0.4f; cam.farClipPlane = 60000f;
        sky.ApplyAmbient(1f);

        var m = new SbModes();
        m.Boarded = i => StationAssault.OnBoarded(i);
        m.BoardingOpened = () => StationAssault.OnBoardingOpened();
        try { m.Setup(World, mode, boarding); }
        catch (System.Exception e) { Debug.LogError($"[SpaceBattle] setup failed: {e}"); Stop(); return false; }
        CurrentOrder = SbOrder.Free;
        Deaths = 0;
        SpawnPlayer(boarding ? SpaceCraft.BoardingCraft : craft);
        if (boarding) m.boardingRun = true;
        Cursor.lockState = CursorLockMode.Locked; Cursor.visible = false;
        Paused = false;
        Debug.Log($"[SpaceBattle] {mode} as {craft}: {World.ships.Count} ships, {(World.rocks != null ? World.rocks.Count : 0)} rocks.");
        return true;
    }

    /// Open the arena for a strategic battle: no mode script; `setup` spawns both sides (StrategicBattle).
    public static bool StartStrategic(System.Action<SbWorld> setup, int skySeed)
    {
        Stop();
        StationAssault.Stop();
        cam = Camera.main;
        if (cam == null) { Debug.LogWarning("[SpaceBattle] no main camera."); return false; }
        if (GroundCombatSandbox.Active) GroundCombatSandbox.Stop();
        if (VehicleSandbox.Running) VehicleSandbox.Stop();
        if (BattlefieldViewer.Active) BattlefieldViewer.Close();
        if (SurfaceCamera.Active) SurfaceCamera.Exit();
        if (FreeFlyCamera.Active) FreeFlyCamera.Land();
        if (GroundUnitGallery.Active) GroundUnitGallery.Close();
        iso.Save(cam);
        Mode = SpaceBattleMode.Fleet; Craft = SpaceCraft.Capital;
        boardingStart = false;
        host = new GameObject("StrategicSpaceBattle");
        host.AddComponent<SbHost>();
        host.AddComponent<SbHud>();
        SbAudio.Attach(host);
        World = new SbWorld(host.transform, Origin);
        sky = new SbSky(host.transform, Origin, skySeed);
        cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = Color.black;
        cam.nearClipPlane = 0.4f; cam.farClipPlane = 60000f;
        sky.ApplyAmbient(1f);
        Strategic = true;
        CurrentOrder = SbOrder.Free;
        Deaths = 0;
        try { setup?.Invoke(World); }
        catch (System.Exception e) { Debug.LogError($"[SpaceBattle] strategic setup failed: {e}"); Stop(); return false; }
        Cursor.lockState = CursorLockMode.None; Cursor.visible = true;
        Paused = false;
        SbCamera.Reset();
        return true;
    }

    public static void Stop()
    {
        if (stopping) return;
        stopping = true;
        bool wasStrategic = Strategic;
        try
        {
            bool had = World != null;
            if (World != null) World.Clear();
            World = null;
            sky?.Dispose(); sky = null;
            if (host != null) Object.Destroy(host);
            host = null;
            if (had)
            {
                iso.Restore();
                SbAudio.LockState(0);
            }
        }
        finally { stopping = false; Strategic = false; }
        if (wasStrategic) Stopped?.Invoke();
    }

    // =========================================================================================
    // the player's craft
    // =========================================================================================

    public static SbShip SpawnPlayer(SpaceCraft craft)
    {
        var w = World;
        if (w == null) return null;
        var m = w.mode;
        var old = w.player;
        if (old != null && old.alive && !old.dying)
        {
            if (m != null && (old == m.flagBlue)) { old.isPlayer = false; old.brain = new SbBrain(old, SbBrain.Role.Capital); old.name = "Resolute"; }
            else { old.alive = false; w.fx.Flash(old.pos, 20f, new Color(1.4f, 1.6f, 2.4f), 0.3f); }
        }
        SbShip s;
        if (craft == SpaceCraft.Capital && m != null && m.flagBlue != null && m.flagBlue.alive && !m.flagBlue.dying) s = m.flagBlue;
        else
        {
            var hull = SbSpecs.HullOf(craft);
            Vector3 at; Quaternion rot;
            if (craft == SpaceCraft.BoardingCraft && m != null && m.station != null)
            {
                Vector3 toStation = (m.station.pos - w.origin) - (m.station.pos - w.origin).normalized * 1600f;
                at = toStation + Vector3.up * 120f;
                rot = Quaternion.LookRotation(m.station.pos - (w.origin + at));
            }
            else if (craft != SpaceCraft.Capital && m != null && m.flagBlue != null && m.flagBlue.alive && !m.flagBlue.dying)
            {
                // Launch from the flagship's hangar.
                var f = m.flagBlue;
                at = f.World(f.hangarMouth) - w.origin + f.Fwd * 30f - f.Up * 30f;
                rot = f.rot;
            }
            else if (craft == SpaceCraft.Capital) { at = m != null ? m.BlueSpawn - new Vector3(0f, 0f, 600f) : Vector3.zero; rot = Quaternion.identity; }
            else { at = (m != null ? m.BlueSpawn : Vector3.zero) + Random.insideUnitSphere * 30f; rot = m != null ? m.BlueFacing : Quaternion.identity; }
            s = w.Spawn(hull, 0, at, rot);
            s.speed = s.spec.maxSpeed * 0.7f; s.vel = s.Fwd * s.speed;
        }
        s.isPlayer = true; s.brain = null;
        s.ctl = default; s.ctl.throttle = s.Capital ? 0.3f : 0.7f;
        if (!s.Capital) s.name = "You";
        w.player = s;
        Craft = craft;
        foreach (var o in w.ships)
            if (o.alive && o.team == 0 && o.brain != null && o != s) { o.brain.leader = s; o.order = CurrentOrder; }
        SbCamera.Reset();
        SbCamera.OrbitYaw = Quaternion.LookRotation(s.Fwd).eulerAngles.y;
        if (s.Capital) SbCamera.OrbitDist = s.boundR * 2.4f;
        Stick = Vector2.zero;
        return s;
    }

    public static void Respawn() { if (Running) SpawnPlayer(Craft == SpaceCraft.BoardingCraft && (World.mode == null || !World.mode.boardingRun) ? SelectedCraft : Craft); }

    public static void CycleCraft()
    {
        if (!Running) return;
        int n = (int)SpaceCraft.Capital + 1;
        var next = (SpaceCraft)(((int)(Craft == SpaceCraft.BoardingCraft ? SelectedCraft : Craft) + 1) % n);
        SelectedCraft = next;
        SpawnPlayer(next);
        World.Banner(next == SpaceCraft.Capital ? "COMMAND: " + World.player.name.ToUpperInvariant() : "NOW FLYING: " + World.player.spec.Name(0).ToUpperInvariant(), 2f);
    }

    /// Siege won: launch the Breacher pod (B).
    public static void LaunchBoarding()
    {
        var w = World;
        if (w == null || w.mode == null || !w.mode.boardingOpen || w.mode.station == null) return;
        w.mode.boardingRun = true;
        SpawnPlayer(SpaceCraft.BoardingCraft);
        // Two more pods fly in with you.
        for (int i = 0; i < 2; i++)
        {
            var p = w.Spawn(SbHull.BoardingCraft, 0, w.player.pos - w.origin + w.player.Right * (i == 0 ? -60f : 60f), w.player.rot);
            p.brain = new SbBrain(p, SbBrain.Role.Boarding) { hasWaypoint = true, waypoint = w.mode.station.World(w.mode.station.breachPoints[(i + 1) % w.mode.station.breachPoints.Length]) };
        }
        w.Banner("BOARDING RUN — REACH A BREACH POINT", 3f);
    }

    public static void SetOrder(SbOrder o)
    {
        var w = World;
        if (w == null) return;
        CurrentOrder = o;
        int n = 0;
        foreach (var s in w.ships)
            if (s.alive && s.team == 0 && s.brain != null && s.Small && s.brain.role != SbBrain.Role.Boarding)
            {
                if (o == SbOrder.Subsystems && s.brain.role != SbBrain.Role.Bomber && s.brain.role != SbBrain.Role.Gunboat) continue;
                s.order = o; s.brain.leader = w.player; n++;
            }
        w.AddFeed($"Order to {n} craft: {o}", new Color(0.7f, 0.85f, 1f));
    }

    // =========================================================================================
    // targeting helpers (player)
    // =========================================================================================

    static readonly List<SbShip> pick = new List<SbShip>(64);

    public static void CycleTarget(int dir)
    {
        var w = World; var p = w?.player;
        if (p == null) return;
        pick.Clear();
        foreach (var s in w.ships) if (s.alive && !s.dying && s.team != p.team && !s.jumped) pick.Add(s);
        if (pick.Count == 0) { p.target = null; return; }
        pick.Sort((a, b) => (a.pos - p.pos).sqrMagnitude.CompareTo((b.pos - p.pos).sqrMagnitude));
        int i = p.target != null ? pick.IndexOf(p.target) : -1;
        p.target = pick[((i + dir) % pick.Count + pick.Count) % pick.Count];
        p.targetSub = p.target.Capital ? SbWorld.PickSub(p.target, -1) : -1;
    }

    public static void TargetAhead()
    {
        var w = World; var p = w?.player;
        if (p == null) return;
        Vector3 fwd = p.Capital && cam != null ? cam.transform.forward : p.Fwd;
        Vector3 from = p.Capital && cam != null ? cam.transform.position : p.pos;
        SbShip best = null; float ba = 25f;
        foreach (var s in w.ships)
        {
            if (!s.alive || s.dying || s.team == p.team || s.jumped) continue;
            float a = Vector3.Angle(fwd, s.pos - from);
            if (a < ba) { ba = a; best = s; }
        }
        if (best != null) { p.target = best; p.targetSub = best.Capital ? SbWorld.PickSub(best, -1) : -1; }
        else CycleTarget(1);
    }

    public static void CycleSub()
    {
        var p = World?.player;
        if (p == null || p.target == null || !p.target.Capital) return;
        var t = p.target;
        for (int k = 1; k <= t.subs.Count; k++)
        {
            int i = (p.targetSub + k + t.subs.Count) % t.subs.Count;
            if (t.subs[i].alive) { p.targetSub = i; return; }
        }
        p.targetSub = -1;
    }

    // =========================================================================================
    // input (called by the host each frame)
    // =========================================================================================

    internal static void ReadInput(float dt)
    {
        var w = World; var p = w?.player;
        if (Input.GetKeyDown(KeyCode.H)) SbHud.ShowHelp = !SbHud.ShowHelp;
        if (Input.GetKeyDown(KeyCode.Escape)) { Paused = !Paused; Cursor.lockState = Paused ? CursorLockMode.None : CursorLockMode.Locked; Cursor.visible = Paused; }
        if (!Strategic && w.mode != null && w.mode.winner >= 0 && (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)))
        {
            if (StationAssault.Running) StationAssault.Restart(); else Start(Mode, SelectedCraft);
            return;
        }
        if (Paused) return;
        if (!Strategic && Input.GetKeyDown(KeyCode.C)) { CycleCraft(); return; }
        if (!Strategic && Input.GetKeyDown(KeyCode.B) && w.mode != null && w.mode.boardingOpen && !w.mode.boardingRun) { LaunchBoarding(); return; }
        if (p == null || !p.alive)
        {
            if (!Strategic && Input.GetKeyDown(KeyCode.R)) Respawn();
            Vector2 md = new Vector2(Input.GetAxisRaw("Mouse X"), Input.GetAxisRaw("Mouse Y"));
            SbCamera.Orbit(md, Input.mouseScrollDelta.y);
            return;
        }
        if (p.dying) { SbCamera.Orbit(new Vector2(Input.GetAxisRaw("Mouse X"), Input.GetAxisRaw("Mouse Y")), Input.mouseScrollDelta.y); return; }
        if (Input.GetKeyDown(KeyCode.Tab)) CycleTarget(Input.GetKey(KeyCode.LeftShift) ? -1 : 1);
        if (Input.GetKeyDown(KeyCode.T)) TargetAhead();
        if (Input.GetKeyDown(KeyCode.Y) && p.lastAttacker != null && p.lastAttacker.alive) { p.target = p.lastAttacker; p.targetSub = -1; }
        if (Input.GetKeyDown(KeyCode.G)) CycleSub();
        if (Input.GetKeyDown(KeyCode.V)) SbCamera.Cockpit = !SbCamera.Cockpit;
        if (Input.GetKeyDown(KeyCode.Alpha1)) SetOrder(SbOrder.AttackMyTarget);
        if (Input.GetKeyDown(KeyCode.Alpha2)) SetOrder(SbOrder.CoverMe);
        if (Input.GetKeyDown(KeyCode.Alpha3)) SetOrder(SbOrder.Free);
        if (Input.GetKeyDown(KeyCode.Alpha4)) SetOrder(p.Capital ? SbOrder.Subsystems : SbOrder.Regroup);

        var c = p.ctl;
        float thr = c.throttle;
        if (Input.GetKey(KeyCode.W)) thr += dt * (p.Capital ? 0.4f : 0.9f);
        if (Input.GetKey(KeyCode.S)) thr -= dt * (p.Capital ? 0.4f : 0.9f);
        c = default;
        c.throttle = Mathf.Clamp01(thr);
        Vector2 mouse = new Vector2(Input.GetAxisRaw("Mouse X"), Input.GetAxisRaw("Mouse Y"));
        if (p.Capital)
        {
            SbCamera.Orbit(mouse, Input.mouseScrollDelta.y);
            c.yaw = (Input.GetKey(KeyCode.D) ? 1f : 0f) - (Input.GetKey(KeyCode.A) ? 1f : 0f);
            c.pitch = (Input.GetKey(KeyCode.R) ? 1f : 0f) - (Input.GetKey(KeyCode.F) ? 1f : 0f);
            c.roll = (Input.GetKey(KeyCode.E) ? 1f : 0f) - (Input.GetKey(KeyCode.Q) ? 1f : 0f);
            c.fire1 = Input.GetMouseButton(0);
            c.fire2 = Input.GetMouseButton(1);
            c.hasAim = true;
            c.aimPoint = AimFromCamera(p);
        }
        else
        {
            Stick += mouse * 0.06f;
            if (Stick.sqrMagnitude > 1f) Stick.Normalize();
            if (mouse.sqrMagnitude < 0.0004f) Stick = Vector2.MoveTowards(Stick, Vector2.zero, dt * 0.9f);
            c.pitch = Stick.y; c.yaw = Stick.x;
            c.roll = (Input.GetKey(KeyCode.D) ? 1f : 0f) - (Input.GetKey(KeyCode.A) ? 1f : 0f);
            c.boost = Input.GetKey(KeyCode.LeftShift);
            c.drift = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.Space);
            c.fire1 = Input.GetMouseButton(0);
            c.fire2Down = Input.GetMouseButtonDown(1);
            c.flare = Input.GetKeyDown(KeyCode.F);
        }
        p.ctl = c;
    }

    static Vector3 AimFromCamera(SbShip p)
    {
        if (cam == null) return p.pos + p.Fwd * 3000f;
        Vector3 o = cam.transform.position, d = cam.transform.forward;
        if (p.target != null && p.target.alive && Vector3.Angle(d, p.target.AimPoint(p.targetSub) - o) < 4f) return p.target.AimPoint(p.targetSub);
        float best = 6000f; Vector3 hit = o + d * 3000f;
        foreach (var s in World.ships)
        {
            if (!s.alive || s.dying || s.team == p.team) continue;
            if (s.Segment(o, o + d * 6000f, s.Small ? 20f : 0f, out float t, out Vector3 at) && t < best) { best = t; hit = at; }
        }
        return hit;
    }

    // =========================================================================================
    // the per-frame drive (host)
    // =========================================================================================

    static float acc;
    const float StepDt = 0.02f;

    internal static void Tick(float dt)
    {
        var w = World;
        if (w == null || Paused) return;
        acc += Mathf.Min(dt, 0.1f);
        int n = 0;
        while (acc >= StepDt && n++ < 6)
        {
            acc -= StepDt;
            w.Step(StepDt);
            // A one-shot press must not repeat across the sub-steps of one frame.
            if (w.player != null) { w.player.ctl.fire2Down = false; w.player.ctl.flare = false; }
        }
        if (w.player != null && !w.player.alive && w.player.isPlayer) { Deaths++; w.player.isPlayer = false; }
    }

    internal static void Draw(float dt)
    {
        var w = World;
        if (w == null || cam == null) return;
        var p = w.player;
        if (p != null) SbCamera.Follow(cam, p, dt, p.Capital);
        sky?.Follow(cam);
        w.rocks?.Draw(cam);
        w.fx.Render(w);
    }

    // =========================================================================================
    // test hooks
    // =========================================================================================

    /// The arena sky's renderers, one line each (SbSky.Probe): for "the backdrop is black" reports.
    public static string SkyStatus()
    {
        if (sky == null) return "Space battle sky: none (no arena running).";
        var s = sky.Probe(cam != null ? cam : Camera.main);
        Debug.Log("[SpaceBattle] " + s);
        return s;
    }

    public static string Status()
    {
        var w = World;
        if (w == null) return "Space battle: not running.";
        var sb = new StringBuilder(1024);
        var m = w.mode;
        sb.AppendLine($"Space battle {Mode}, craft {Craft}, t={w.time:0.0}s{(Paused ? " PAUSED" : "")}, arena r {w.arenaR:0} m");
        if (m != null) sb.AppendLine($"Objective: {m.objective} — {m.detail}{(m.winner >= 0 ? " | " + m.result : "")}{(m.boardingOpen ? " | boarding open" : "")}{(m.boardingRun ? " | boarding run" : "")}");
        var p = w.player;
        if (p == null) sb.AppendLine("Player: none");
        else
        {
            Vector3 lp = p.pos - w.origin;
            sb.AppendLine($"Player: {p.name} ({p.spec.Name(0)}) {(p.alive ? (p.dying ? "DYING" : "alive") : "DESTROYED")} hull {p.hp:0}/{p.spec.hp:0} shield {p.shield:0}/{p.maxShield:0} speed {p.speed:0} m/s at ({lp.x:0}, {lp.y:0}, {lp.z:0}) boost {p.boostFuel:0.00} heat {p.heat:0.00}{(p.overheatT > 0f ? " OVERHEATED" : "")} flares {p.flares}");
            foreach (var g in p.guns) sb.AppendLine($"  {g.spec.name}{(g.IsTurret ? " (turret)" : "")}: fired {g.fired}{(g.ammo >= 0 ? $", ammo {g.ammo}" : "")}{(g.sub >= 0 && !p.subs[g.sub].alive ? " SILENT" : "")}");
            sb.AppendLine($"  target {(p.target != null ? p.target.name + (p.targetSub >= 0 && p.targetSub < p.target.subs.Count ? " / " + p.target.subs[p.targetSub].name : "") + $" at {(p.target.pos - p.pos).magnitude:0} m" : "none")}, lock {(p.locked ? "LOCKED" : p.lockT.ToString("0.00"))}, kills {p.kills}, dealt {p.dealt:0}, deaths {Deaths}, order {CurrentOrder}");
        }
        for (int t = 0; t < 2; t++)
        {
            int small = 0, caps = 0;
            foreach (var s in w.ships) if (s.alive && !s.dying && s.team == t) { if (s.Small) small++; else caps++; }
            sb.AppendLine($"{(t == 0 ? "Blue" : "Red")}: {small} craft, {caps} capital/station · kills {w.kills[t]} losses {w.losses[t]} shots {w.shots[t]} hits {w.hits[t]} damage {w.damage[t]:0}");
        }
        foreach (var s in w.ships)
            if (s.alive && s.Capital)
            {
                sb.Append($"  {s.name} ({s.spec.Name(s.team)}): hull {s.Hull01 * 100f:0}% shield {s.Shield01 * 100f:0}%{(s.dying ? " BREAKING UP" : "")} state {(s.brain != null ? s.brain.state : "player")} | ");
                foreach (var k in new[] { SbSubKind.ShieldGen, SbSubKind.Turret, SbSubKind.Hangar, SbSubKind.Engine, SbSubKind.PointDefence, SbSubKind.Bridge, SbSubKind.Reactor })
                    if (s.CountAll(k) > 0) sb.Append($"{k} {s.CountLive(k)}/{s.CountAll(k)} ");
                sb.AppendLine();
            }
        sb.AppendLine($"Rounds {w.liveRounds}, seekers shot down {w.missilesShotDown}, pods {w.podsLaunched} (drifting {w.fx.Pods()}), fx glows {w.fx.LiveGlows}, rocks {(w.rocks != null ? $"{w.rocks.Count} (drawn {w.rocks.Drawn})" : "none")}");
        return sb.ToString();
    }

    /// Step the fight `seconds` at 50 Hz, synchronously, with the player on autopilot.
    public static string Simulate(float seconds)
    {
        var w = World;
        if (w == null) return "Simulate: the space battle is not running.";
        int[] k0 = { w.kills[0], w.kills[1] }, l0 = { w.losses[0], w.losses[1] }, h0 = { w.hits[0], w.hits[1] }, s0 = { w.shots[0], w.shots[1] };
        int deaths0 = Deaths;
        SbAudio.Mute = true;
        bool wasPaused = Paused; Paused = false;
        int steps = Mathf.CeilToInt(Mathf.Max(0f, seconds) / StepDt);
        try
        {
            for (int i = 0; i < steps; i++)
            {
                var p = w.player;
                if (p != null && p.alive && !p.dying && p.brain == null) { p.brain = new SbBrain(p, SbBrain.RoleFor(p.hull)); if (p.hull == SbHull.BoardingCraft && w.mode?.station != null) { p.brain.hasWaypoint = true; p.brain.waypoint = w.mode.station.World(w.mode.station.breachPoints[0]); } }
                w.Step(StepDt);
                StationAssault.ProcessPending();
                if (World == null) break;   // a boarding success handed over to the station interior
                if (w.player != null && !w.player.alive && w.player.isPlayer) { Deaths++; w.player.isPlayer = false; Respawn(); }   // a boarding success can hand over to the station interior
            }
        }
        finally
        {
            SbAudio.Mute = false; Paused = wasPaused;
            if (World != null && World.player != null) World.player.brain = null;
        }
        if (World == null) return $"Simulated until the boarding party breached ({StationAssault.Status()})";
        var m = w.mode;
        return $"Simulated {seconds:0.0}s: blue kills {w.kills[0] - k0[0]} hits {w.hits[0] - h0[0]}/{w.shots[0] - s0[0]} shots, losses {w.losses[0] - l0[0]} | red kills {w.kills[1] - k0[1]} hits {w.hits[1] - h0[1]}/{w.shots[1] - s0[1]} shots, losses {w.losses[1] - l0[1]} | player deaths {Deaths - deaths0} | blue {w.Alive(0)} red {w.Alive(1)} alive | {(m != null ? m.objective + " — " + m.detail + (m.winner >= 0 ? " | " + m.result : "") : "")}";
    }

    /// Fire every weapon of the player's craft once at the nearest enemy (see the header).
    public static string FireAll()
    {
        var w = World;
        if (w == null) return "FireAll: the space battle is not running.";
        var p = w.player;
        if (p == null || !p.alive || p.dying) return "FireAll: the player's craft is destroyed (R respawns).";
        SbShip t = null; float bd = float.MaxValue;
        foreach (var s in w.ships)
        {
            if (!s.alive || s.dying || s.team == p.team || s.jumped) continue;
            if (p.hull == SbHull.Bomber && !s.Capital) continue;
            float d = (s.pos - p.pos).sqrMagnitude;
            if (d < bd) { bd = d; t = s; }
        }
        if (t == null) foreach (var s in w.ships) if (s.alive && !s.dying && s.team != p.team) { t = s; break; }
        if (t == null) return "FireAll: no enemy in the arena.";
        p.target = t; p.targetSub = t.Capital ? SbWorld.PickSub(t, -1) : -1;
        float hp0 = t.hp, sh0 = t.shield, dealt0 = p.dealt; int hits0 = p.hits;
        var sb = new StringBuilder();
        sb.AppendLine($"FireAll from {p.name} ({p.spec.Name(0)}) at {t.name} ({(t.pos - p.pos).magnitude:0} m{(p.targetSub >= 0 ? ", subsystem " + t.subs[p.targetSub].name : "")}):");
        SbAudio.Mute = true;
        if (p.Capital)
        {
            p.ctl = default; p.ctl.hasAim = true; p.ctl.aimPoint = t.AimPoint(p.targetSub); p.ctl.fire1 = true;
            foreach (var g in p.guns)
            {
                if (!g.IsTurret || g.spec.kind == SbWeaponKind.PointDefence) continue;
                if (g.sub >= 0 && !p.subs[g.sub].alive) { sb.AppendLine($"  {g.spec.name} ({p.subs[g.sub].name}): destroyed"); continue; }
                Vector3 from = p.World(g.mounts[0]);
                Vector3 to = SbMath.Lead(from, p.vel, t, p.targetSub, g.spec.speed) - from;
                bool arc = Vector3.Angle(p.rot * g.side, to) <= g.spec.arc;
                if (!arc) { sb.AppendLine($"  {g.spec.name} ({(g.sub >= 0 ? p.subs[g.sub].name : "")}): target out of arc"); continue; }
                w.SpawnRound(g.spec, p, from, to.normalized * g.spec.speed, null, -1);
                g.fired++;
                sb.AppendLine($"  {g.spec.name} ({(g.sub >= 0 ? p.subs[g.sub].name : "")}): fired");
            }
            if (p.spec.spinal > 0f) { p.rot = Quaternion.LookRotation(t.pos - p.pos, p.Up); p.lanceCool = 0f; p.lanceCharge = 0.99f; p.ctl.fire2 = true; p.ctl.aimPoint = t.AimPoint(p.targetSub); sb.AppendLine("  Spinal lance: charged and fired (bow turned onto the target)"); }
            w.Step(StepDt);
            p.ctl = default;
        }
        else
        {
            Vector3 lead = SbMath.Lead(p.pos, p.vel, t, p.targetSub, SbSpecs.Laser.speed);
            p.rot = Quaternion.LookRotation(lead - p.pos, p.Up);
            p.overheatT = 0f; p.heat = 0f;
            var guided = p.Guided();
            if (guided != null && (guided.spec.kind != SbWeaponKind.Torpedo || t.Capital)) { p.lockTarget = t; p.lockT = guided.spec.lockTime; p.locked = true; }
            foreach (var g in p.guns)
            {
                if (g.IsTurret) continue;
                if (g.ammo == 0) { sb.AppendLine($"  {g.spec.name}: empty"); continue; }
                if (g.spec.Guided) { p.lockTarget = t; p.lockT = g.spec.lockTime; p.locked = g.spec.kind != SbWeaponKind.Torpedo || t.Capital; }
                g.cooldown = 0f;
                w.FireForward(p, g);
                sb.AppendLine($"  {g.spec.name}: fired{(g.spec.Guided ? (p.lockTarget == t ? " (locked)" : " (no lock: dumb-fired)") : "")}");
            }
        }
        // Let the rounds land.
        p.ctl = default; p.ctl.throttle = 0.3f;
        bool any = true;
        for (int i = 0; i < 400 && any; i++)
        {
            w.Step(StepDt);
            any = false;
            for (int r = 0; r < SbWorld.MaxRounds; r++) if (w.rounds[r].on && w.rounds[r].owner == p) { any = true; break; }
        }
        SbAudio.Mute = false;
        sb.AppendLine($"  hits {p.hits - hits0}, damage dealt {p.dealt - dealt0:0}; {t.name}: shield {sh0:0} -> {t.shield:0}, hull {hp0:0} -> {t.hp:0}{(!t.alive || t.dying ? " DESTROYED" : "")}");
        return sb.ToString();
    }
}

/// Drives the arena each frame (input, the fixed-step simulation, the camera and the drawing).
[DefaultExecutionOrder(10020)]
public class SbHost : MonoBehaviour
{
    void Update()
    {
        if (SpaceBattleSandbox.World == null) { Destroy(gameObject); return; }
        float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
        if (SpaceBattleSandbox.Strategic) { StrategicBattle.HostUpdate(dt); return; }   // real ships: its own input and end
        if (Input.GetKeyDown(KeyCode.Backspace)) { if (StationAssault.Running) StationAssault.Stop(); else SpaceBattleSandbox.Stop(); return; }
        SpaceBattleSandbox.ReadInput(dt);
        if (SpaceBattleSandbox.World == null) return;
        SpaceBattleSandbox.Tick(dt);
        StationAssault.ProcessPending();   // a boarding craft latched on: hand over to the interior
    }

    void LateUpdate()
    {
        if (SpaceBattleSandbox.World == null) return;
        if (SpaceBattleSandbox.Strategic) { StrategicBattle.HostLateUpdate(Mathf.Min(Time.unscaledDeltaTime, 0.1f)); return; }
        SpaceBattleSandbox.Draw(Mathf.Min(Time.unscaledDeltaTime, 0.1f));
    }

    void OnDestroy()
    {
        if (SpaceBattleSandbox.World != null && SpaceBattleSandbox.World.root == transform) SpaceBattleSandbox.Stop();
    }
}
