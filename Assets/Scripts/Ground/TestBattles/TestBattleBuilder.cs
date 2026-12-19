using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// TEST BATTLE BUILDER — turns a TbSetup into a field and a fight (2026-12-18)
//
// Jacob: "I want it so that we can do little test battles and stuff in the different settings and
// contexts... underwater battles and land battles... fully drivable controllable mechs and tanks and
// flying vehicles and boats and underwater ships... turrets".
//
// FIELD: Land = the world's capital; Urban = the densest cluster of the world's buildings; Coast = the land
// cell nearest the capital with open sea within three cells (a beach); Sea and Underwater = the deepest,
// most open sea near the capital (BattlefieldViewer.OpenSea; a world without sea falls back to the wettest
// world). Time of day and sea state are applied once the field is up.
//
// ANCHORS: each side gets a LAND anchor (soldiers, ground vehicles, turrets) and a WATER anchor (boats,
// subs), either of which may be missing (no dry land at sea, no water inland). Land / urban: the standard
// battle axis (GroundCombatSandbox.FindAxis). Coast: blue comes from the sea, its first wave already on
// the beach; red holds the ground 250 m inland with its turrets on the beach line. Sea / underwater: two
// deep-water points far apart.
//
// FIGHT: the player (and a fireteam) spawn at blue's land anchor; each side's squads use its class mix;
// vehicles of every kind asked for are put where their medium allows (VehicleSandbox.FindSpot), crewed by
// VehicleAI (which now also fights soldiers) and sent toward the enemy; turrets (MG nest, AA gun, and an
// artillery piece for red) are manned by a gun crew. The MODE decides the capture points (conquest: A-D
// along the axis; assault: red's gate and base) and the bars (off for deathmatch, survival and sandbox).
// ============================================================================================
public static class TestBattleBuilder
{
    public static readonly string[] BlueNames = { "Vance", "Okafor", "Lindqvist", "Tamura", "Reyes", "Brandt", "Achebe", "Novak", "Sato", "Quill", "Harrow", "Imre", "Duarte", "Kestrel", "Moreau", "Ilsa", "Bram", "Corin", "Dace", "Eben" };
    public static readonly string[] RedNames = { "Krell", "Vosk", "Iramo", "Tesk", "Ghal", "Murrow", "Zane", "Oskar", "Thane", "Rusk", "Kade", "Valen", "Strom", "Hekla", "Brask", "Orin", "Corvo", "Jex", "Lazar", "Pike" };

    /// What the last build found (anchors per side; NaN-free: `hasLand` / `hasWater` say which are real).
    public sealed class Layout
    {
        public readonly Vector3[] land = new Vector3[2], water = new Vector3[2];
        public readonly bool[] hasLand = new bool[2], hasWater = new bool[2];
        public string note = "";
        public Vector3 Anchor(int team, bool naval) => naval ? (hasWater[team] ? water[team] : land[team]) : (hasLand[team] ? land[team] : water[team]);
    }

    public static Layout Last { get; private set; }

    /// Squads on an opening push: marching straight at the middle of the field (Attack order) until they
    /// meet the enemy or OpeningPush seconds pass, then back to their mode's order (TestBattleRun does it).
    /// Third Editor run: conquest squads spent 30 s choosing and capturing their own near points and never
    /// met; this guarantees contact in the first ~15 s.
    public static readonly List<GcSquad> Pushing = new List<GcSquad>();
    public const float OpeningPush = 35f;

    /// Metres between the two sides' land anchors on land and urban fields.
    public static float SidesApart = 260f;

    // ---- which world ------------------------------------------------------------------------------

    static bool HasSurface(CelestialBody b) => b != null && b.surface != null && b.surface.tiles != null;

    public static List<CelestialBody> Worlds()
    {
        var list = new List<CelestialBody>();
        foreach (var b in SystemContext.AllBodies()) if (HasSurface(b)) list.Add(b);
        return list;
    }

    static readonly Dictionary<CelestialBody, bool> seaCache = new Dictionary<CelestialBody, bool>();
    /// Whether a world has open sea to fight on (cached: the window asks every frame).
    public static bool HasSea(CelestialBody b)
    {
        if (!HasSurface(b)) return false;
        if (!seaCache.TryGetValue(b, out bool v)) seaCache[b] = v = BattlefieldViewer.BestSeaCell(b, out _);
        return v;
    }

    /// The setup's world by name, else the selected world, else any world with a surface; a sea theatre
    /// prefers one with open sea.
    public static CelestialBody PickWorld(TbSetup s)
    {
        var all = Worlds();
        CelestialBody b = null;
        if (!string.IsNullOrEmpty(s.world)) b = all.Find(x => x.name == s.world);
        if (b == null && HasSurface(PlanetUI.Selected)) b = PlanetUI.Selected;
        bool sea = TbSetup.NeedsSea(s.theatre);
        if (sea && (b == null || !HasSea(b)))
        {
            CelestialBody best = null;
            foreach (var x in all) if (HasSea(x)) { best = x; if (x.type == CelestialBodyType.OceanPlanet) break; }
            if (best != null) b = best;
        }
        if (b == null && all.Count > 0)
        {
            b = all.Find(x => x.type != CelestialBodyType.OceanPlanet) ?? all[0];
        }
        return b;
    }

    // ---- which field ------------------------------------------------------------------------------

    public static bool OpenField(CelestialBody b, TbSetup s)
    {
        int r = GroundCombatSandbox.BattleRadius;
        switch (s.theatre)
        {
            case TbTheatre.Sea: case TbTheatre.Underwater:
                return BattlefieldViewer.OpenSea(b, BattlefieldScale.DefaultRadius, s.theatre == TbTheatre.Underwater);
            case TbTheatre.Coast:
                if (CoastCell(b, out var c)) return BattlefieldViewer.Open(b, c.x, c.y, r);
                Debug.LogWarning($"[TestBattle] {b.name} has no coast; opening its sea instead.");
                return BattlefieldViewer.OpenSea(b, BattlefieldScale.DefaultRadius, false);
            case TbTheatre.Urban:
                if (UrbanCell(b, out var u)) return BattlefieldViewer.Open(b, u.x, u.y, r);
                return BattlefieldViewer.OpenAtCapital(b, r);
            default:
                return BattlefieldViewer.OpenAtCapital(b, r);
        }
    }

    /// The land cell nearest the capital with open sea within ~3 cells (and land behind it).
    public static bool CoastCell(CelestialBody b, out Vector2Int best)
    {
        best = default;
        if (!HasSurface(b)) return false;
        var srf = b.surface; int W = srf.width, H = srf.height;
        var home = BattlefieldViewer.DefaultCentre(b);
        var disc = new List<Vector2Int>(64);
        float bestD = float.MaxValue;
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                var t = srf.tiles[x, y];
                if (t == null || BattlefieldSeabed.IsOpenSea(t.type) || t.type == TerrainType.Ocean) continue;
                float d = SphereGrid.CellDistance(W, H, home, new Vector2Int(x, y));
                if (d >= bestD) continue;
                SphereGrid.Disc(W, H, x, y, 3f, disc);
                int sea = 0;
                foreach (var q in disc) { var tq = srf.tiles[q.x, q.y]; if (tq != null && BattlefieldSeabed.IsOpenSea(tq.type)) sea++; }
                if (sea < disc.Count / 4 || sea > disc.Count * 3 / 4) continue;   // a shore: some sea, some land
                bestD = d; best = new Vector2Int(x, y);
            }
        return bestD < float.MaxValue;
    }

    /// The building with the most other buildings within 5 cells.
    public static bool UrbanCell(CelestialBody b, out Vector2Int best)
    {
        best = default;
        if (!HasSurface(b) || b.placedBuildings == null || b.placedBuildings.Count == 0) return false;
        var srf = b.surface;
        int bestN = -1;
        var pts = new List<Vector2Int>();
        foreach (var p in b.placedBuildings) if (p != null) pts.Add(new Vector2Int(Mathf.Clamp(p.x, 0, srf.width - 1), Mathf.Clamp(p.y, 0, srf.height - 1)));
        foreach (var a in pts)
        {
            int n = 0;
            foreach (var o in pts) if (SphereGrid.CellDistance(srf.width, srf.height, a, o) <= 5f) n++;
            if (n > bestN) { bestN = n; best = a; }
        }
        return bestN > 0;
    }

    // ---- anchors ----------------------------------------------------------------------------------

    static bool Dry(GcWorld w, Vector3 p) => w.InField(p, 4f) && !w.Blocked(p) && w.WaterDepth(p) <= 0.3f;

    /// Sample the field on a grid: dry points and water points (depth > minDepth).
    static void Sample(GcWorld w, float minDepth, List<Vector3> dry, List<Vector3> wet)
    {
        float S = w.d.sizeMetres;
        const int N = 28;
        for (int iz = 1; iz < N; iz++)
            for (int ix = 1; ix < N; ix++)
            {
                Vector3 p = w.d.origin + new Vector3(S * ix / N, 0f, S * iz / N);
                float depth = w.WaterDepth(p);
                if (depth > minDepth) wet.Add(w.OnGround(p));
                else if (Dry(w, p)) dry.Add(w.OnGround(p));
            }
    }

    static Vector3 Nearest(List<Vector3> pts, Vector3 to)
    {
        Vector3 best = to; float bd = float.MaxValue;
        foreach (var p in pts) { float d = (p - to).sqrMagnitude; if (d < bd) { bd = d; best = p; } }
        return best;
    }

    public static Layout Anchors(GcWorld w, TbTheatre t)
    {
        var L = new Layout();
        var dry = new List<Vector3>(); var wet = new List<Vector3>();
        Sample(w, t == TbTheatre.Underwater ? 30f : 6f, dry, wet);
        float S = w.d.sizeMetres;
        Vector3 C = w.Centre;
        if ((t == TbTheatre.Coast) && dry.Count > 8 && wet.Count > 8)
        {
            Vector3 sc = Vector3.zero, lc = Vector3.zero;
            foreach (var p in wet) sc += p; sc /= wet.Count;
            foreach (var p in dry) lc += p; lc /= dry.Count;
            Vector3 axis = lc - sc; axis.y = 0f;
            if (axis.sqrMagnitude < 1f) axis = Vector3.forward;
            axis.Normalize();
            // The beach: walk from the sea centroid toward the land until the first dry ground.
            Vector3 beach = Nearest(dry, sc);
            for (float k = 0f; k < S; k += 8f)
            {
                Vector3 p = sc + axis * k;
                if (!w.InField(p, 6f)) break;
                if (Dry(w, p)) { beach = w.OnGround(p); break; }
            }
            L.land[0] = w.FindStand(beach + axis * 10f, 30f); L.hasLand[0] = true;
            L.water[0] = Nearest(wet, beach - axis * 260f); L.hasWater[0] = true;
            L.land[1] = w.FindStand(beach + axis * 260f, 80f); L.hasLand[1] = Dry(w, L.land[1]);
            if (!L.hasLand[1]) { L.land[1] = Nearest(dry, beach + axis * 260f); L.hasLand[1] = true; }
            L.water[1] = Nearest(wet, beach - axis * 60f); L.hasWater[1] = true;
            L.note = $"beach at {w.Local(beach)}";
            return L;
        }
        if ((t == TbTheatre.Sea || t == TbTheatre.Underwater || t == TbTheatre.Coast) && wet.Count >= 2)
        {
            // Two deep points far apart: the best of the four diagonals.
            float bestScore = -1f;
            for (int k = 0; k < 4; k++)
            {
                Vector3 dir = Quaternion.Euler(0f, 45f + k * 90f, 0f) * Vector3.forward;
                Vector3 a = Nearest(wet, C - dir * S * 0.3f), b = Nearest(wet, C + dir * S * 0.3f);
                float sc = Vector3.Distance(a, b);
                if (sc > bestScore) { bestScore = sc; L.water[0] = a; L.water[1] = b; }
            }
            L.hasWater[0] = L.hasWater[1] = bestScore > 60f;
            for (int team = 0; team < 2; team++)
                if (dry.Count > 0)
                {
                    Vector3 n = Nearest(dry, L.water[team]);
                    if (Vector3.Distance(n, L.water[team]) < S * 0.3f) { L.land[team] = n; L.hasLand[team] = true; }
                }
            if (!L.hasWater[0]) { L.water[0] = wet[0]; L.water[1] = wet[wet.Count - 1]; L.hasWater[0] = L.hasWater[1] = true; }
            L.note = $"open water {Vector3.Distance(L.water[0], L.water[1]):0} m apart";
            return L;
        }
        // About 260 m apart (the standard battle's 0.36 of the field put them over a kilometre apart: infantry
        // walked for minutes before anyone saw anyone). Soldiers see ~150 m, so contact comes in ~10-15 s.
        GroundCombatSandbox.FindAxis(w, out L.land[0], out L.land[1], Mathf.Clamp(SidesApart * 0.5f / Mathf.Max(1f, S), 0.05f, 0.36f));
        L.hasLand[0] = Dry(w, L.land[0]) || dry.Count == 0; L.hasLand[1] = Dry(w, L.land[1]) || dry.Count == 0;
        if (wet.Count > 0)
            for (int team = 0; team < 2; team++)
            {
                Vector3 n = Nearest(wet, L.land[team]);
                if (Vector3.Distance(n, L.land[team]) < S * 0.35f) { L.water[team] = n; L.hasWater[team] = true; }
            }
        L.note = $"axis {Vector3.Distance(L.land[0], L.land[1]):0} m";
        return L;
    }

    // ---- the fight --------------------------------------------------------------------------------

    /// GroundCombatSandbox's battle setup for a TbSetup: anchors, objectives, squads, turrets, vehicles, the
    /// player. `playerVehicle` comes back with the vehicle the player should board (null on foot).
    public static void Build(GcWorld w, TbSetup s, out VehicleBase playerVehicle, List<TestBattleRun.VehicleSlot> slots)
    {
        playerVehicle = null;
        var L = Anchors(w, s.theatre);
        Last = L;
        int species = GcLoadoutStore.For(s.PlayerClass, 0).species;
        int redSp = SpeciesDatabase.All.Count > 2 ? 2 : 0;
        Vector3 A = L.Anchor(0, false), B = L.Anchor(1, false);
        w.spawn[0] = A; w.spawn[1] = B;
        Vector3 axis = B - A; axis.y = 0f;
        if (axis.sqrMagnitude < 1f) axis = Vector3.forward;
        Vector3 side = Vector3.Cross(Vector3.up, axis.normalized);
        float facingRed = Mathf.Atan2(axis.x, axis.z) * Mathf.Rad2Deg, facingBlue = facingRed + 180f;
        bool landBattle = L.hasLand[0] && L.hasLand[1];

        // Bars and objectives by mode (no land: no capture points, it is a fight to the kill limit).
        var mode = s.mode;
        if (!landBattle && (mode == TbMode.Conquest || mode == TbMode.Assault)) mode = TbMode.TeamDeathmatch;
        w.barsOff = mode == TbMode.TeamDeathmatch || mode == TbMode.Survival || mode == TbMode.Sandbox;
        if (mode == TbMode.Conquest)
        {
            w.objectives.Add("A", w.FindStand(Vector3.Lerp(A, B, 0.27f), 40f), -1);
            w.objectives.Add("B", w.FindStand(Vector3.Lerp(A, B, 0.5f), 40f), -1);
            w.objectives.Add("C", w.FindStand(Vector3.Lerp(A, B, 0.76f), 40f), 1, true);
            if (axis.magnitude > 300f) w.objectives.Add("D", w.FindStand(Vector3.Lerp(A, B, 0.55f) + side * axis.magnitude * 0.28f, 50f), -1);
        }
        else if (mode == TbMode.Assault)
        {
            w.objectives.Add("Gate", w.FindStand(Vector3.Lerp(A, B, 0.72f), 30f), 1);
            w.objectives.Add("Base", w.FindStand(Vector3.Lerp(A, B, 0.95f), 30f), 1, true);
        }

        // Skill.
        GcBrain.AimSkill[0] = TbSetup.AimSkill(s.blue.difficulty);
        GcBrain.AimSkill[1] = TbSetup.AimSkill(s.red.difficulty);

        // BLUE: the player and a fireteam (when blue fields infantry), then the squads.
        var loadout = GcLoadoutStore.For(s.PlayerClass, species);
        var team = new GcSquad(w, "Fireteam Talon", 0) { playerSquad = true, order = SquadOrder.Follow };
        w.squads.Add(team);
        var me = w.Spawn(loadout, 0, A, true, team, "You");
        team.templates.Add(loadout);
        me.yaw = facingRed;
        int bn = 0, rn = 0;
        if (L.hasLand[0] && s.blue.squads > 0)
            foreach (var cls in new[] { SoldierClass.Medic, SoldierClass.Assault, SoldierClass.Heavy })
                GroundCombatSandbox.AddMember(w, team, cls, species, 0, A - side * 4f + side * (bn % 3) * 2.5f - axis.normalized * 2f, BlueNames[bn++ % BlueNames.Length]);
        team.anchor = A;
        bool waves = mode == TbMode.Survival;
        Pushing.Clear();
        if (L.hasLand[0]) Squads(w, s.blue, 0, species, A, side, axis, B, mode, BlueNames, ref bn, waves);
        if (L.hasLand[1] && !waves) Squads(w, s.red, 1, redSp, B, side, -axis, A, mode, RedNames, ref rn, false);
        if (waves) foreach (var sq in w.squads) if (sq.team == 0) sq.noReinforce = true;

        // Turrets with gun crews.
        for (int t = 0; t < 2; t++)
        {
            var sd = s.Side(t);
            if (!sd.turrets || !L.hasLand[t]) continue;
            Vector3 home = t == 0 ? A : B, toward = (t == 0 ? axis : -axis).normalized, sideT = t == 0 ? side : -side;
            float face = t == 0 ? facingRed : facingBlue;
            if (s.theatre == TbTheatre.Coast && t == 1) { home = L.land[0] + axis.normalized * 70f; }   // the beach line
            var crew = new GcSquad(w, t == 0 ? "Blue gun crew" : "Red gun crew", t) { order = SquadOrder.Hold, anchor = home, orderPos = home };
            w.squads.Add(crew);
            var mg = GcStaticTurret.Create(w, GcTurretKind.MgNest, home + toward * 14f + sideT * 8f, face);
            var aa = GcStaticTurret.Create(w, GcTurretKind.Flak, home - sideT * 16f, face);
            GcStaticTurret art = t == 1 ? GcStaticTurret.Create(w, GcTurretKind.Artillery, home - toward * 30f + sideT * 12f, face) : null;
            int sp = t == 0 ? species : redSp;
            var g1 = GroundCombatSandbox.AddMember(w, crew, SoldierClass.Heavy, sp, t, mg.transform.position, t == 0 ? BlueNames[bn++ % BlueNames.Length] : RedNames[rn++ % RedNames.Length]);
            var g2 = GroundCombatSandbox.AddMember(w, crew, SoldierClass.Engineer, sp, t, aa.transform.position, t == 0 ? BlueNames[bn++ % BlueNames.Length] : RedNames[rn++ % RedNames.Length]);
            mg.Man(g1); aa.Man(g2);
            if (art != null) art.Man(GroundCombatSandbox.AddMember(w, crew, SoldierClass.Pilot, sp, t, art.transform.position, RedNames[rn++ % RedNames.Length]));
            crew.SetOrder(SquadOrder.Hold, home);
            if (t == 0 && s.mode != TbMode.Survival)
            {
                // A spare MG nest by the blue spawn for the player to try.
                GcStaticTurret.Create(w, GcTurretKind.MgNest, A + axis.normalized * 10f - side * 10f, facingRed);
            }
        }

        // Vehicles.
        for (int t = 0; t < 2; t++)
        {
            var sd = s.Side(t);
            int k = 0;
            foreach (var kind in TbSetup.KindsFor(s.theatre))
                for (int i = 0; i < sd.VehicleCount(kind); i++)
                {
                    bool deferred = waves && t == 1;   // survival: red's armour joins the later waves
                    var slot = new TestBattleRun.VehicleSlot { kind = kind, team = t, ai = true, index = k++ };
                    slots.Add(slot);
                    if (!deferred) SpawnSlot(w, slot, L, s);
                }
        }
        if (!s.playerOnFoot || (!L.hasLand[0]))
        {
            var kind = s.PlayerVehicle;
            var ok = new List<VehicleKind>(TbSetup.KindsFor(s.theatre));
            if (!ok.Contains(kind) && ok.Count > 0) kind = ok[0];
            var slot = new TestBattleRun.VehicleSlot { kind = kind, team = 0, ai = false, index = 99, player = true };
            slots.Add(slot);
            playerVehicle = SpawnSlot(w, slot, L, s);
            if (playerVehicle != null) me.pos = w.FindStand(playerVehicle.ExitPoint(), 4f);
        }
        Debug.Log($"[TestBattle] {s.name}: {s.theatre} {mode}, {L.note}; {w.all.Count} soldiers, {w.turrets.Count} turrets, {GroundCombatSandbox.Vehicles.Count} vehicles.");
    }

    static void Squads(GcWorld w, TbSide sd, int t, int species, Vector3 home, Vector3 side, Vector3 axis, Vector3 enemy, TbMode mode, string[] names, ref int n, bool defend)
    {
        for (int i = 0; i < sd.squads; i++)
        {
            float off = (i % 2 == 0 ? 1f : -1f) * (25f + 20f * (i / 2));
            Vector3 at = w.FindStand(home + side * off - axis.normalized * 6f * (i / 2), 40f);
            var order = defend || (mode == TbMode.Assault && t == 1) ? SquadOrder.Hold : SquadOrder.Advance;
            var sq = GroundCombatSandbox.MakeSquad(w, $"{(t == 0 ? "Blue" : "Red")} {SquadName(i)}", t, species, at, TbSetup.Classes(sd.mix, i), names, ref n, order);
            if (order == SquadOrder.Hold)
            {
                Vector3 hold = mode == TbMode.Assault && t == 1 && w.objectives.points.Count > 0 ? w.objectives.points[i % w.objectives.points.Count].pos : at;
                sq.SetOrder(SquadOrder.Hold, hold);
            }
            else if (w.objectives.points.Count == 0) sq.SetOrder(SquadOrder.Attack, enemy);
            else
            {
                // Opening push to the middle (spread across the front), then the capture points.
                Vector3 mid = Vector3.Lerp(home, enemy, 0.5f) + side * off * 0.6f;
                sq.SetOrder(SquadOrder.Attack, w.FindStand(mid, 30f));
                Pushing.Add(sq);
            }
        }
    }

    static readonly string[] SquadWords = { "Spear", "Lance", "Hammer", "Anvil", "Talon", "Fang", "Claw", "Ember" };
    static string SquadName(int i) => SquadWords[i % SquadWords.Length];

    /// Spawn one vehicle slot where its medium allows; null if there is no room.
    public static VehicleBase SpawnSlot(GcWorld w, TestBattleRun.VehicleSlot slot, Layout L, TbSetup s)
    {
        if (L == null) return null;
        var spec = VehicleCatalog.Spec(slot.kind);
        int t = slot.team;
        bool naval = spec.Naval;
        if (naval && !L.hasWater[t]) { Debug.Log($"[TestBattle] no water on {(t == 0 ? "blue" : "red")}'s side for a {spec.name}."); return null; }
        if (!naval && !spec.Air && !L.hasLand[t]) { Debug.Log($"[TestBattle] no land on {(t == 0 ? "blue" : "red")}'s side for a {spec.name}."); return null; }
        Vector3 home = L.Anchor(t, naval), enemy = L.Anchor(1 - t, naval);
        Vector3 axis = enemy - home; axis.y = 0f;
        if (axis.sqrMagnitude < 1f) axis = Vector3.forward;
        axis.Normalize();
        Vector3 side = Vector3.Cross(Vector3.up, axis);
        int i = slot.player ? 0 : slot.index + 1;
        float lateral = (i % 2 == 0 ? 1f : -1f) * (18f + 16f * (i / 2));
        float back = spec.Air ? 60f : spec.kind == VehicleKind.Artillery ? 90f : naval ? 20f : 30f;
        Vector3 want = VehicleWorld.ClampToField(home - axis * back + side * lateral, 70f);
        if (!VehicleSandbox.FindSpot(spec, want, 0f, 280f, out Vector3 at)) { Debug.Log($"[TestBattle] no room for a {spec.name}."); return null; }
        float yaw = Mathf.Atan2(axis.x, axis.z) * Mathf.Rad2Deg;
        var v = VehicleCatalog.Spawn(slot.kind, VehicleWorld.SpawnHeight(spec, at), yaw, t, w.Root);
        v.GraceFor(4f);
        if (slot.ai)
        {
            var ai = VehicleAI.Attach(v);
            ai.holdFire = 4f;
            ai.advanceTo = s.mode == TbMode.Assault && t == 1 ? home : Vector3.Lerp(home, enemy, 0.7f);
        }
        slot.vehicle = v; slot.spawnAt = at; slot.yaw = yaw; slot.deadT = 0f;
        GroundCombatSandbox.Vehicles.Add(v);
        return v;
    }
}
