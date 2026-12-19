using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// VEHICLE TEST RANGE — drive any vehicle on a real battlefield against targets and enemies (2026-12-18)
//
// Jacob: "we need fully drivable controlable mechs and tanks and flying vehicles and boats and underwater
// ships and stuff like that."
//
// VehicleSandbox.Start(body, kind) opens the battlefield (BattlefieldViewer.OpenSea for boats, subs, the
// hovercraft and the seabed crawler; OpenAtCapital otherwise), puts the player straight into the chosen
// vehicle's driver seat, and lays out a range for its medium: three parked TARGETS (team 1, no crew) a
// little way ahead, and two or three ENEMY vehicles with VehicleAI further off (land: a tank and a buggy
// plus a drone; air: a gunship and a drone, a jet for jets; sea: a patrol boat and an attack sub; under
// water: an attack sub and a patrol boat with depth charges). R respawns your vehicle; Backspace (the
// battlefield's own key) or Stop() closes everything.
//
// Script hooks, so the main session can check behaviour without a human at the keys:
//   VehicleSandbox.Start(null, VehicleKind.Tank)          -> bool
//   VehicleSandbox.Status()                               -> a multi-line report of the player vehicle and the range
//   VehicleSandbox.SimulateDrive(kind, 5f, 1f, 0.3f)      -> steps the vehicle 5 s at throttle 1, steer 0.3 (50 Hz,
//                                                            synchronous) and reports distance, top speed, turn,
//                                                            height change, damage. Starts the range for `kind` if
//                                                            it is not already running. Optional vertical, boost.
//   VehicleSandbox.FireAll()                              -> aims every seat at the nearest enemy, lets turrets
//                                                            slew and locks build (3 s), fires every weapon once
//                                                            (the beam for 1 s), steps the rounds 8 s and reports
//                                                            shots, locks, hits and damage per weapon.
//   VehicleSandbox.Stop()
// Sandbox window row: "Vehicle test range: < kind >" and "Start / Stop".
//
// 2026-12-18 fix ("the player's patrol boat was destroyed within about 1 s of spawning, before FireAll"):
// Start() calls Stop() and builds the new range in the same frame, but Destroy() only takes the old range's
// vehicles away at the END of the frame — so every scripted Stop + Start (and SimulateDrive, which steps
// synchronously right after) met the old range's hulls still in VehicleBase.Live: invisible obstacles in
// the same water the new boat was rammed into (PushApart's crash damage counted a wave bob as closing
// speed too). Stop now retires the vehicles at once; the player's vehicle gets 4 s of grace; AI enemies
// start at least 300 m out and hold fire for 4 s.
// ============================================================================================
public static class VehicleSandbox
{
    public static VehicleKind Selected = VehicleKind.Tank;
    public static bool Running => root != null;
    internal static bool IsRoot(GameObject g) => g != null && g == root;
    public static VehicleBase PlayerVehicle => playerVehicle;
    public static VehicleKind Kind => kind;
    public static string ShortStatus { get; private set; } = "";

    static GameObject root;
    static VehicleBase playerVehicle;
    static VehicleKind kind;
    static Vector3 startAt;
    static float startYaw;
    static readonly List<VehicleBase> enemies = new List<VehicleBase>();
    static readonly List<VehicleBase> targets = new List<VehicleBase>();

    public static void Cycle(int d)
    {
        var all = VehicleCatalog.All;
        int i = System.Array.IndexOf(all, Selected);
        Selected = all[(i + d + all.Length * 4) % all.Length];
    }

    public static string Label(VehicleKind k) => $"{VehicleCatalog.Spec(k).name} ({k})";

    static CelestialBody PickBody(CelestialBody body, bool sea)
    {
        if (body != null && body.surface != null && body.surface.tiles != null) return body;
        body = PlanetUI.Selected;
        if (body != null && body.surface != null && body.surface.tiles != null) return body;
        if (sea) return null;   // OpenSea finds the wettest world itself
        foreach (var b in SystemContext.AllBodies())
            if (b != null && b.surface != null && b.surface.tiles != null && b.type != CelestialBodyType.OceanPlanet) return b;
        foreach (var b in SystemContext.AllBodies())
            if (b != null && b.surface != null && b.surface.tiles != null) return b;
        return null;
    }

    /// Open the range for `k` on `body` (null: the selected world, else any world with a surface).
    public static bool Start(CelestialBody body, VehicleKind k)
    {
        Stop();
        var spec = VehicleCatalog.Spec(k);
        bool sea = spec.Naval;
        body = PickBody(body, sea);
        bool ok;
        try
        {
            if (sea) ok = BattlefieldViewer.OpenSea(body);
            else ok = body != null && BattlefieldViewer.OpenAtCapital(body);
        }
        catch (System.Exception e) { Debug.LogError($"[Vehicles] range: battlefield failed: {e}"); ok = false; }
        if (!ok || BattlefieldViewer.Current == null || BattlefieldViewer.Instance == null)
        {
            Debug.LogWarning($"[Vehicles] range: no battlefield for {k} (needs a world with a surface{(sea ? " and open sea" : "")}).");
            return false;
        }
        kind = k; Selected = k;
        root = new GameObject("VehicleRange");
        root.transform.SetParent(BattlefieldViewer.Instance.transform, false);
        root.AddComponent<VehicleRangeHost>();

        if (!FindSpot(spec, VehicleWorld.Centre, 0f, VehicleWorld.Size * 0.45f, out startAt))
        {
            Debug.LogWarning($"[Vehicles] range: no place for a {spec.name} on this field; using the centre.");
            startAt = VehicleWorld.Centre;
        }
        startYaw = OpenYaw(startAt);
        SpawnPlayer();
        SpawnRange(spec);
        Debug.Log($"[Vehicles] range open: {spec.name} on {BattlefieldViewer.Current.body.name}; {targets.Count} targets, {enemies.Count} enemies.");
        return true;
    }

    static void SpawnPlayer()
    {
        var spec = VehicleCatalog.Spec(kind);
        playerVehicle = VehicleCatalog.Spawn(kind, VehicleWorld.SpawnHeight(spec, startAt), startYaw, 0, root.transform);
        playerVehicle.GraceFor(4f);
        var pl = VehiclePlayer.Create(root.transform);
        pl.Board(playerVehicle, 0);
        VehicleCamera.SetYawPitch(startYaw, spec.mover == VehicleMover.Jet ? 4f : 12f);
    }

    public static void Respawn()
    {
        if (!Running) return;
        if (playerVehicle != null && !playerVehicle.Dead && VehiclePlayer.Instance != null && VehiclePlayer.Instance.Vehicle == playerVehicle) return;
        SpawnPlayer();
    }

    /// The yaw (degrees) from a point toward the field's centre, or north when at the centre.
    static float OpenYaw(Vector3 at)
    {
        Vector3 to = VehicleWorld.Centre - at; to.y = 0f;
        if (to.magnitude < 80f) return 0f;
        return Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg;
    }

    static void SpawnRange(VehicleSpec spec)
    {
        enemies.Clear(); targets.Clear();
        bool air = spec.Air, sub = spec.Underwater && spec.kind != VehicleKind.Crawler, crawler = spec.kind == VehicleKind.Crawler;
        bool seaSurface = spec.Naval && !spec.Underwater;
        if (air)
        {
            Add(VehicleKind.Tank, 260f, -30f, false);
            Add(VehicleKind.Apc, 300f, 40f, false);
            Add(VehicleKind.Buggy, 240f, 70f, false);
            Add(VehicleKind.Gunship, 650f, 0f, true);
            Add(VehicleKind.Drone, 450f, 90f, true);
            if (spec.kind == VehicleKind.Jet) Add(VehicleKind.Jet, 1100f, -200f, true);
        }
        else if (sub || crawler)
        {
            Add(VehicleKind.AttackSub, 160f, 30f, false);
            Add(VehicleKind.MiniSub, 120f, -40f, false);
            Add(crawler ? VehicleKind.Crawler : VehicleKind.PatrolBoat, 140f, 60f, false);
            Add(VehicleKind.AttackSub, 420f, -60f, true);
            Add(VehicleKind.PatrolBoat, 320f, 80f, true);
        }
        else if (seaSurface)
        {
            Add(VehicleKind.PatrolBoat, 160f, 30f, false);
            Add(VehicleKind.LandingCraft, 200f, -40f, false);
            Add(VehicleKind.Hovercraft, 140f, -70f, false);
            Add(VehicleKind.PatrolBoat, 420f, -60f, true);
            Add(VehicleKind.AttackSub, 360f, 60f, true);
            Add(VehicleKind.Gunship, 600f, 0f, true);
        }
        else
        {
            float k = spec.kind == VehicleKind.Artillery ? 4f : 1f;
            Add(VehicleKind.Tank, 120f * k, -25f, false);
            Add(VehicleKind.Apc, 140f * k, 22f, false);
            Add(VehicleKind.Buggy, 100f * k, 50f, false);
            Add(VehicleKind.Tank, 380f * (spec.kind == VehicleKind.Artillery ? 2f : 1f), -60f, true);
            Add(VehicleKind.Buggy, 330f, 80f, true);
            Add(VehicleKind.Drone, 420f, 0f, true);
        }
    }

    static void Add(VehicleKind k, float ahead, float side, bool ai)
    {
        var spec = VehicleCatalog.Spec(k);
        if (ai) ahead = Mathf.Max(ahead, 300f);   // armed crews start well clear of the player
        Vector3 f = Quaternion.Euler(0f, startYaw, 0f) * Vector3.forward, r = Quaternion.Euler(0f, startYaw, 0f) * Vector3.right;
        Vector3 want = VehicleWorld.ClampToField(startAt + f * ahead + r * side, 60f);
        if (!FindSpot(spec, want, 0f, 260f, out Vector3 at)) { Debug.Log($"[Vehicles] range: no room for a {spec.name}."); return; }
        float min = ai ? 220f : 40f;
        if (Flat(at - startAt).magnitude < min && !spec.Air) return;
        var v = VehicleCatalog.Spawn(k, VehicleWorld.SpawnHeight(spec, at), startYaw + 180f, 1, root.transform);
        if (ai) { var crew = VehicleAI.Attach(v); crew.holdFire = 4f; enemies.Add(v); }
        else targets.Add(v);
    }

    static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }

    /// The nearest point to `near` (spiral search out to maxR) where a kind can sit.
    public static bool FindSpot(VehicleSpec s, Vector3 near, float minR, float maxR, out Vector3 at)
    {
        at = near;
        for (float r = minR; r <= maxR; r += 10f)
        {
            int n = r < 1f ? 1 : Mathf.Max(8, (int)(r * 0.3f));
            float off = r * 0.37f;
            for (int i = 0; i < n; i++)
            {
                float a = off + i * Mathf.PI * 2f / n;
                Vector3 p = near + new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r);
                if (Valid(s, p)) { at = p; return true; }
            }
        }
        return false;
    }

    static bool Valid(VehicleSpec s, Vector3 p)
    {
        if (!VehicleWorld.InField(p, 80f)) return false;
        float depth = VehicleWorld.WaterDepth(p.x, p.z);
        float half = Mathf.Max(s.size.x, s.size.z) * 0.6f + 2f;
        switch (s.mover)
        {
            case VehicleMover.Jet: case VehicleMover.Heli: return true;
            case VehicleMover.Boat:
                return Around(p, half, q => VehicleWorld.WaterDepth(q.x, q.z) > s.draft + 1.5f && !VehicleWorld.Structure(q.x, q.z));
            case VehicleMover.Sub:
                return Around(p, half, q => VehicleWorld.WaterDepth(q.x, q.z) > s.size.y + 16f);
            case VehicleMover.Hover:
                if (s.kind == VehicleKind.Hovercraft) return Around(p, half, q => VehicleWorld.WaterDepth(q.x, q.z) > 1f);
                return depth < 0.2f && Around(p, half, q => !VehicleWorld.Structure(q.x, q.z) && VehicleWorld.Slope(q.x, q.z) < 14f);
            default:
                if (s.amphibious) return depth > 8f && Around(p, half, q => VehicleWorld.Slope(q.x, q.z) < 18f && VehicleWorld.WaterDepth(q.x, q.z) > 6f);
                return depth < 0.2f && Around(p, half, q => VehicleWorld.WaterDepth(q.x, q.z) < 0.2f && !VehicleWorld.Structure(q.x, q.z) && VehicleWorld.Slope(q.x, q.z) < 14f);
        }
    }

    static bool Around(Vector3 p, float r, System.Func<Vector3, bool> ok)
    {
        if (!ok(p)) return false;
        for (int i = 0; i < 4; i++)
        {
            float a = i * Mathf.PI * 0.5f;
            if (!ok(p + new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r))) return false;
        }
        return true;
    }

    /// Close the range (and the battlefield it opened).
    public static void Stop()
    {
        VehicleCamera.Unbind();
        VehicleProjectiles.Clear();
        VehicleFx.Clear();
        enemies.Clear(); targets.Clear();
        playerVehicle = null;
        if (root != null)
        {
            var r = root; root = null;
            VehicleBase.RetireAll(r.transform);
            Object.Destroy(r);
            if (BattlefieldViewer.Active) BattlefieldViewer.Close();
        }
        Cursor.lockState = CursorLockMode.None; Cursor.visible = true;
        ShortStatus = "";
    }

    internal static void HostGone(GameObject host)
    {
        // Only the CURRENT range's host may close it: a stale host (left under an old battlefield that is
        // torn down when the next range opens it anew) used to kill the fresh range on its first frame.
        if (host == null || host != root) return;
        root = null; playerVehicle = null; VehicleCamera.Unbind(); VehicleProjectiles.Clear(); VehicleFx.Clear(); Cursor.lockState = CursorLockMode.None; Cursor.visible = true;
    }

    internal static void RefreshShort()
    {
        int ea = 0, ta = 0;
        foreach (var e in enemies) if (e != null && !e.Dead) ea++;
        foreach (var t in targets) if (t != null && !t.Dead) ta++;
        ShortStatus = $"<b>Vehicle test range</b>: {VehicleCatalog.Spec(kind).name}\nEnemies {ea}/{enemies.Count} · targets {ta}/{targets.Count} · R respawn · Backspace close";
    }

    static string F(Vector3 w) { var o = VehicleWorld.Origin; return $"({w.x - o.x:F1}, {w.y - o.y:F1}, {w.z - o.z:F1})"; }

    /// A report of the player vehicle and the range (field-local metres).
    public static string Status()
    {
        if (!Running) return "Vehicle range: not running.";
        var sb = new System.Text.StringBuilder();
        var d = BattlefieldViewer.Current;
        sb.AppendLine($"Vehicle range on {(d != null ? d.body.name : "?")} ({(d != null && d.hasSea ? $"sea to {d.maxSeaDepth:F0} m" : "land")}), kind {kind}");
        var v = playerVehicle;
        if (v == null) sb.AppendLine("Player vehicle: none");
        else
        {
            var pl = VehiclePlayer.Instance;
            sb.AppendLine($"Player: {v.DisplayName} at {F(v.transform.position)} yaw {v.transform.eulerAngles.y:F0} speed {v.Speed:F1} m/s hp {v.Hp:F0}/{v.Spec.hp:F0}" +
                          $"{(v.Dead ? " DESTROYED" : v.Disabled ? " DISABLED" : "")} grounded {v.Grounded} seat {(pl != null && pl.Vehicle == v ? (pl.SeatIndex + 1).ToString() : "-")}/{v.Seats}");
            sb.AppendLine($"  ground {VehicleWorld.GroundY(v.transform.position) - VehicleWorld.BaseY:F1} m, water depth {VehicleWorld.WaterDepth(v.transform.position.x, v.transform.position.z):F1} m, alt {v.AltitudeAboveSurface:F1} m, below surface {v.DepthBelowSurface:F1} m{(v.Deployed ? ", DEPLOYED" : "")}");
            for (int s = 0; s < v.SeatList.Length; s++)
                foreach (var w in v.SeatList[s].weapons)
                    sb.AppendLine($"  seat {s + 1} {w.spec.name}: ammo {w.ammo}/{w.spec.magazine}{(w.Reloading ? " reloading" : "")} fired {w.fired}{(w.spec.lockTime > 0f ? (w.Locked ? " LOCKED " + w.lockTarget.DisplayName : " no lock") : "")}{(w.spec.kind == WeaponKind.Beam ? $" heat {w.heat:F2}" : "")}");
            sb.AppendLine($"  dealt {v.DamageDealt:F0} damage, {v.Kills} kills");
        }
        foreach (var e in enemies) if (e != null) sb.AppendLine($"Enemy {e.DisplayName}: {(e.Dead ? "destroyed" : $"hp {e.Hp:F0}")} at {F(e.transform.position)} target {(e.GetComponent<VehicleAI>()?.Target != null ? e.GetComponent<VehicleAI>().Target.DisplayName : "-")}");
        foreach (var t in targets) if (t != null) sb.AppendLine($"Target {t.DisplayName}: {(t.Dead ? "destroyed" : $"hp {t.Hp:F0}")} at {F(t.transform.position)}");
        sb.AppendLine($"Rounds in flight {VehicleProjectiles.Active}; vehicles live {VehicleBase.Live.Count}; camera bound {(VehicleCamera.BoundVehicle != null ? VehicleCamera.BoundVehicle.DisplayName : VehicleCamera.BoundFoot != null ? "on foot" : "none")}");
        return sb.ToString();
    }

    /// Drive the player's vehicle for `seconds` (50 Hz, synchronously) at `throttle` and `steer` (-1..1);
    /// `vertical` climbs / dives flyers and subs. Starts the range for `k` first if needed.
    public static string SimulateDrive(VehicleKind k, float seconds, float throttle, float steer, float vertical = 0f, bool boost = false)
    {
        if (!Running || kind != k || playerVehicle == null || playerVehicle.Dead)
            if (!Start(null, k)) return $"SimulateDrive: could not open a range for {k}.";
        var v = playerVehicle;
        var pl = VehiclePlayer.Instance;
        bool inputWas = pl != null && pl.InputEnabled;
        if (pl != null) pl.InputEnabled = false;
        const float dt = 0.02f;
        int steps = Mathf.CeilToInt(Mathf.Max(0f, seconds) / dt);
        Vector3 p0 = v.transform.position; float yaw0 = v.transform.eulerAngles.y, hp0 = v.Hp;
        float path = 0f, top = 0f, minAlt = float.MaxValue;
        Vector3 prev = p0;
        var di = new DriveInput { move = new Vector2(Mathf.Clamp(steer, -1f, 1f), Mathf.Clamp(throttle, -1f, 1f)), vertical = vertical, boost = boost, seat = 0 };
        float yawTurned = 0f, lastYaw = yaw0;
        for (int i = 0; i < steps && !v.Dead; i++)
        {
            v.SetControl(di);
            v.Step(dt, di, true);
            Vector3 p = v.transform.position;
            path += (p - prev).magnitude; prev = p;
            top = Mathf.Max(top, v.Speed);
            minAlt = Mathf.Min(minAlt, v.AltitudeAboveSurface);
            float y = v.transform.eulerAngles.y;
            yawTurned += Mathf.DeltaAngle(lastYaw, y); lastYaw = y;
        }
        if (pl != null) pl.InputEnabled = inputWas;
        Vector3 p1 = v.transform.position;
        Vector3 flat = p1 - p0; flat.y = 0f;
        return $"SimulateDrive {k} {seconds:F1}s throttle {throttle:F2} steer {steer:F2}{(vertical != 0f ? $" vertical {vertical:F2}" : "")}: " +
               $"moved {flat.magnitude:F1} m (path {path:F1} m), top speed {top:F1} m/s, end speed {v.Speed:F1} m/s, turned {yawTurned:F0} deg, " +
               $"height {p1.y - p0.y:+0.0;-0.0} m, alt {v.AltitudeAboveSurface:F1} m (min {minAlt:F1}), below surface {v.DepthBelowSurface:F1} m, grounded {v.Grounded}, " +
               $"hp {hp0:F0}->{v.Hp:F0}{(v.Dead ? " DESTROYED" : "")}, from {F(p0)} to {F(p1)}";
    }

    /// Fire every weapon of every seat of the player's vehicle at the nearest enemy (see the header).
    public static string FireAll()
    {
        if (!Running || playerVehicle == null) return "FireAll: the range is not running.";
        var v = playerVehicle;
        if (v.Dead) return "FireAll: the player's vehicle is destroyed (R respawns).";
        VehicleBase target = null; float best = float.MaxValue;
        foreach (var o in VehicleBase.Live)
        {
            if (o == v || o.Dead || o.Team == v.Team) continue;
            float d = (o.Centre - v.Centre).sqrMagnitude;
            if (d < best) { best = d; target = o; }
        }
        Vector3 aim = target != null ? target.Centre : v.transform.position + v.transform.forward * 150f;
        if (v.Spec.special == VehicleSpecial.Deploy && !v.Deployed) v.ForceDeploy(true);
        var pl = VehiclePlayer.Instance;
        bool inputWas = pl != null && pl.InputEnabled;
        if (pl != null) pl.InputEnabled = false;
        var hpBefore = new Dictionary<VehicleBase, float>();
        foreach (var o in VehicleBase.Live) if (o != null && !o.Dead) hpBefore[o] = o.Hp;
        float dealt0 = v.DamageDealt;
        for (int s = 0; s < v.SeatList.Length; s++) v.SetAim(s, aim);
        bool[] taken = new bool[v.SeatList.Length];
        for (int s = 0; s < v.SeatList.Length; s++) { taken[s] = v.SeatList[s].ai; v.SeatList[s].ai = v.SeatList[s].ai || v.SeatList[s].occupant == null; }
        v.SimSettle(3f, aim);
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"FireAll from {v.DisplayName} at {(target != null ? $"{target.DisplayName} ({Mathf.Sqrt(best):F0} m)" : "a point 150 m ahead")}:");
        for (int s = 0; s < v.SeatList.Length; s++)
        {
            var seat = v.SeatList[s];
            foreach (var w in seat.weapons)
            {
                int before = w.fired;
                bool ok;
                if (w.spec.kind == WeaponKind.Beam)
                {
                    for (int i = 0; i < 20; i++) v.SimBeam(seat, w, 0.05f);
                    ok = true;
                    v.StopBeamsPublic(seat);
                }
                else ok = v.TryFire(seat, w, true);
                string why = ok ? "" : " (not fired: " + (v.Notice ?? "") + ")";
                sb.AppendLine($"  seat {s + 1} {w.spec.name}: {(w.spec.kind == WeaponKind.Beam ? "beamed 1 s" : $"fired {w.fired - before}")}{(w.spec.lockTime > 0f ? (w.Locked ? $", locked on {w.lockTarget.DisplayName}" : ", no lock") : "")}{why}");
            }
        }
        for (int s = 0; s < v.SeatList.Length; s++) v.SeatList[s].ai = taken[s];
        for (int i = 0; i < 400 && VehicleProjectiles.Active > 0; i++) VehicleProjectiles.Step(0.02f);
        if (pl != null) pl.InputEnabled = inputWas;
        sb.AppendLine($"  damage dealt {v.DamageDealt - dealt0:F0}; rounds still flying {VehicleProjectiles.Active}");
        foreach (var kv in hpBefore)
        {
            var o = kv.Key;
            if (o == null || o == v) continue;
            if (o.Hp < kv.Value - 0.01f || o.Dead) sb.AppendLine($"  hit {o.DisplayName}: hp {kv.Value:F0} -> {o.Hp:F0}{(o.Dead ? " DESTROYED" : "")}");
        }
        return sb.ToString();
    }
}

/// Watches the range: closes it when the battlefield goes, R respawns, the status line.
public class VehicleRangeHost : MonoBehaviour
{
    float tick;
    void Update()
    {
        if (BattlefieldViewer.Current == null || !VehicleSandbox.IsRoot(gameObject)) { Destroy(gameObject); return; }
        tick -= Time.unscaledDeltaTime;
        if (tick <= 0f) { tick = 0.5f; VehicleSandbox.RefreshShort(); }
        if (!UIFactory.IsTypingInField() && Input.GetKeyDown(KeyCode.R)) VehicleSandbox.Respawn();
    }
    void OnDestroy() { VehicleSandbox.HostGone(gameObject); }
}
