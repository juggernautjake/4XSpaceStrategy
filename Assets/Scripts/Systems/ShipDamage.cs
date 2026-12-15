using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// BLOCK DAMAGE (2026-12-10, design performance)
//
// A designed ship loses the blocks that were hit, not an abstract hit-point share. As its hull falls, a
// share of its tiles is KNOCKED OUT — (1 - hull fraction) x KnockoutAtZero of them — chewing in from the
// side the fire comes from: each pick is a working tile that touches open space or an already-wrecked tile,
// the one furthest toward the shooter. So armour on the exposed face is what goes first, and a ship that
// keeps its drives and guns behind plating keeps them working longer.
//
// What a knocked-out tile costs:
//   * DRIVES  — DriveShare (working thrust / all thrust): speed x lerp(0.4, 1), turn x lerp(0.5, 1)
//               (ShipPerformance.SpeedMult / TurnMult; Unit.Speed, ShipPhysics).
//   * GUNS    — a weapon system's working share: its mount fires at lerp(0.25, 1) of its damage, and not at
//               all once every tile of it is gone (MountMult; CombatManager).
//   * SHIELDS — ShieldShare: capacity x lerp(0.3, 1) (Shields.MaxFor via ShipPerformance.ShieldMult).
//   * REACTORS— ReactorShare: capacitor x lerp(0.5, 1) (Magazines via ShipPerformance.CapacitorMax).
// Repairs give tiles back, last lost first. Nothing is saved: after a load the wrecked set is rebuilt from
// the hull fraction (from a side picked by the ship's id), which is what it was "near enough".
//
// The cue: each tile lost on a ship the player can see throws a plate off the hull (ShipWrecks.FlingPlate)
// with a spark, and the Inspector / unit panel list what is down (StatusLine).
// ============================================================================================
public static class ShipDamage
{
    /// Share of the tiles gone when the hull reaches zero.
    public const float KnockoutAtZero = 0.5f;

    sealed class State
    {
        public string layout, name;   // the built layout / name it was made for (same reference = unchanged)
        public ShipDesign design;
        public readonly List<int> lost = new List<int>();   // indices into design.parts, in the order lost
        public bool[] down;
        public float lastHealth = -2f;
        public Vector2 dir = new Vector2(1f, 0f);          // toward the shooter, design frame (+x bow, +y starboard)
        public float drive = 1f, shield = 1f, reactor = 1f;
        public readonly Dictionary<int, float> group = new Dictionary<int, float>();
        public string line = "";
        public bool counted;
        /// 2026-12-14 synergy: per tile, braced by armour (ShipSynergy.BracedMask) — knocked out last. Null = none.
        public bool[] braced;
    }

    static readonly Dictionary<Unit, State> states = new Dictionary<Unit, State>();

    public static void Reset() => states.Clear();
    public static void Forget(Unit u) { if (u != null) states.Remove(u); }

    static State Sync(Unit u, bool hit, out int gained)
    {
        gained = 0;
        if (u == null || !u.FromDesign) return null;
        if (u.IsDestroyed) { states.Remove(u); return null; }
        var d = u.BuiltDesign;
        if (d == null || d.parts.Count == 0) return null;
        if (!states.TryGetValue(u, out var st) || st.layout != u.designLayout || st.name != u.designName
            || st.design != d || st.down == null || st.down.Length != d.parts.Count)
        {
            st = new State { layout = u.designLayout, name = u.designName, design = d, down = new bool[d.parts.Count] };
            st.braced = ShipSynergy.BracedMask(u, d);   // 2026-12-14 synergy: armour-braced blocks go last
            float a = (u.id * 137) % 360 * Mathf.Deg2Rad;
            st.dir = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
            states[u] = st;
        }
        float hp = u.Health;
        if (!hit && Mathf.Approximately(hp, st.lastHealth)) return st;
        st.lastHealth = hp;

        int want = Mathf.Clamp(Mathf.FloorToInt((1f - u.HealthFraction) * KnockoutAtZero * d.parts.Count), 0, d.parts.Count);
        bool changed = false;
        while (st.lost.Count > want)
        {
            int i = st.lost[st.lost.Count - 1];
            st.lost.RemoveAt(st.lost.Count - 1);
            st.down[i] = false; changed = true;
        }
        while (st.lost.Count < want)
        {
            int pick = Pick(st, d);
            if (pick < 0) break;
            st.down[pick] = true; st.lost.Add(pick); gained++; changed = true;
        }
        if (changed || !st.counted) { Recount(st, d); st.counted = true; }
        return st;
    }

    // 2026-12-14 (3D lattice designer): cells keyed in 3D; layer 0 gives the old key.
    static int Key(int x, int y, int z) => ShipDesign.CellKey(x, y, z);

    /// The next tile to lose: a working tile on the surface (touching space or a wrecked tile), furthest
    /// toward the shooter; ties by a fixed hash so the order is stable.
    static int Pick(State st, ShipDesign d)
    {
        var idx = new Dictionary<int, int>(d.parts.Count);
        float cx = 0f, cy = 0f;
        for (int i = 0; i < d.parts.Count; i++) { idx[Key(d.parts[i].x, d.parts[i].y, d.parts[i].z)] = i; cx += d.parts[i].x; cy += d.parts[i].y; }
        cx /= d.parts.Count; cy /= d.parts.Count;
        int best = -1; float bestScore = float.NegativeInfinity;
        for (int i = 0; i < d.parts.Count; i++)
        {
            if (st.down[i]) continue;
            var p = d.parts[i];
            bool surface = false;
            // Six faces on a layered design (the lattice); a flat one keeps the old four (its deck plating is implied).
            int faces = d.IsLayered ? 6 : 4;
            for (int k = 0; k < faces && !surface; k++)
            {
                int nx = p.x + (k == 0 ? 1 : k == 1 ? -1 : 0), ny = p.y + (k == 2 ? 1 : k == 3 ? -1 : 0), nz = p.z + (k == 4 ? 1 : k == 5 ? -1 : 0);
                if (!idx.TryGetValue(Key(nx, ny, nz), out int j) || st.down[j]) surface = true;
            }
            if (!surface) continue;
            float score = (p.x - cx) * st.dir.x + (p.y - cy) * st.dir.y + ((p.x * 73856093 ^ p.y * 19349663 ^ p.z * 83492791) & 1023) / 4096f;
            if (st.braced != null && i < st.braced.Length && st.braced[i]) score -= ShipSynergy.BracePenalty;   // 2026-12-14 synergy
            if (score > bestScore) { bestScore = score; best = i; }
        }
        return best;
    }

    static void Recount(State st, ShipDesign d)
    {
        float thrust = 0f, thrustUp = 0f, sh = 0f, shUp = 0f, gen = 0f, genUp = 0f;
        var tiles = new Dictionary<int, int>(); var up = new Dictionary<int, int>();
        int drivesDown = 0, gunsDown = 0, shieldsDown = 0, reactorsDown = 0;
        for (int i = 0; i < d.parts.Count; i++)
        {
            var p = d.parts[i];
            var c = ShipComponents.Get(p.id);
            if (c == null) continue;
            bool ok = !st.down[i];
            if (c.thrust > 0f) { thrust += c.thrust; if (ok) thrustUp += c.thrust; else drivesDown++; }
            if (c.shield > 0f) { sh += c.shield; if (ok) shUp += c.shield; else shieldsDown++; }
            if (c.power < 0f) { gen -= c.power; if (ok) genUp -= c.power; else reactorsDown++; }
            if (c.IsWeapon)
            {
                tiles[p.group] = (tiles.TryGetValue(p.group, out int t) ? t : 0) + 1;
                if (ok) up[p.group] = (up.TryGetValue(p.group, out int w) ? w : 0) + 1; else gunsDown++;
            }
        }
        st.drive = thrust > 0f ? thrustUp / thrust : 1f;
        st.shield = sh > 0f ? shUp / sh : 1f;
        st.reactor = gen > 0f ? genUp / gen : 1f;
        st.group.Clear();
        foreach (var kv in tiles) st.group[kv.Key] = (up.TryGetValue(kv.Key, out int w) ? w : 0) / (float)kv.Value;
        var parts = new List<string>();
        if (drivesDown > 0) parts.Add($"drives {st.drive * 100f:0}%");
        if (gunsDown > 0) parts.Add($"{gunsDown} gun block{(gunsDown == 1 ? "" : "s")} out");
        if (shieldsDown > 0) parts.Add($"shields {st.shield * 100f:0}%");
        if (reactorsDown > 0) parts.Add($"reactors {st.reactor * 100f:0}%");
        st.line = parts.Count == 0 ? "" : string.Join(" · ", parts);
    }

    /// A round landed on a designed ship (CombatManager.ResolveHit, after the hull took it): turn the
    /// shooter's direction into the design frame, knock out what the damage says, and show it.
    public static void OnHit(Unit target, Vector3 from, Vector3 at)
    {
        if (target == null || !target.FromDesign || target.IsDestroyed) return;
        if (!states.TryGetValue(target, out var pre) || pre == null) pre = Sync(target, false, out _);
        if (pre != null && FiringArcs.TryHeading(target, out Vector3 bow, out Vector3 starboard))
        {
            Vector3 d = from - CombatManager.PosOf(target); d.y = 0f;
            if (d.sqrMagnitude > 1e-6f)
            {
                var v = new Vector2(Vector3.Dot(d, bow), Vector3.Dot(d, starboard));
                if (v.sqrMagnitude > 1e-8f) pre.dir = v.normalized;
            }
        }
        var st = Sync(target, true, out int gained);
        if (st == null || gained <= 0 || !VisibilityService.ShownToPlayer(target)) return;
        ShowLoss(target, at, gained);
    }

    static void ShowLoss(Unit u, Vector3 at, int n)
    {
        var rig = UnitModelRenderer.Instance != null ? UnitModelRenderer.Instance.LightsOf(u) : null;
        if (rig == null || rig.HullRenderers == null || rig.HullRenderers.Length == 0) return;
        var vfx = RaceVfx.For(u);
        float size = Mathf.Clamp(rig.WorldLength * 0.06f, 0.05f, 0.6f);
        Vector3 c = rig.transform.position;
        Vector3 outDir = at - c; if (outDir.sqrMagnitude < 1e-6f) outDir = Random.onUnitSphere;
        outDir.Normalize();
        for (int i = 0; i < Mathf.Min(n, 2); i++)
        {
            var src = rig.HullRenderers[Random.Range(0, rig.HullRenderers.Length)];
            if (src == null) continue;
            Vector3 vel = (outDir + Random.insideUnitSphere * 0.5f) * Random.Range(0.6f, 1.4f) * Mathf.Max(0.5f, rig.WorldLength * 0.4f);
            ShipWrecks.FlingPlate(at, src, size, vel, vfx);
        }
    }

    // ---- readers (catalogue ships: everything working) ----
    public static float DriveShare(Unit u) { var s = Sync(u, false, out _); return s != null ? s.drive : 1f; }
    public static float ShieldShare(Unit u) { var s = Sync(u, false, out _); return s != null ? s.shield : 1f; }
    public static float ReactorShare(Unit u) { var s = Sync(u, false, out _); return s != null ? s.reactor : 1f; }

    /// Damage x for one mount: 1 while its gun system is whole, lerp(0.25, 1) of the share left, 0 when it is gone.
    public static float MountMult(Unit u, WeaponInfo w)
    {
        if (w == null || w.designGroup <= 0) return 1f;
        var s = Sync(u, false, out _);
        if (s == null || !s.group.TryGetValue(w.designGroup, out float share)) return 1f;
        if (share <= 0.001f) return 0f;
        return share >= 0.999f ? 1f : Mathf.Lerp(0.25f, 1f, share);
    }

    /// "drives 60% · 2 gun blocks out" — what is knocked out, or "" for a whole ship / catalogue ship.
    public static string StatusLine(Unit u)
    {
        var s = Sync(u, false, out _);
        return s != null && s.line.Length > 0 ? "<color=#FFB27A>Damaged: " + s.line + "</color>" : "";
    }

    /// Is this design tile knocked out? (For a future damage overlay.)
    public static bool IsDown(Unit u, int partIndex)
    {
        var s = Sync(u, false, out _);
        return s != null && partIndex >= 0 && partIndex < s.down.Length && s.down[partIndex];
    }
}
