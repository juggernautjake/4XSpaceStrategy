using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// DESIGN -> PERFORMANCE (2026-12-10)
//
// The designer always computed a lot more than the game used. This file holds the layout facts and the
// derived numbers that make a design's SHAPE and BLOCKS matter in play, and the run-time readers that
// apply them. ShipDesignStats.Of calls ShipLayout.Analyse once and folds the cheap synergies in; the rest
// is read off Unit.BuiltStats at run time.
//
// LAYOUT RULES (cheap, readable, each with a cap):
//   * THRUST LINE. Drives whose thrust-weighted centre sits off the centre of mass (in tiles, across the
//     keel) waste push into yaw: thrust x (1 - 0.06 per tile past half a tile), at most -30%.
//   * HANDLING. A compact hull turns more easily than a long thin one: sqrt(the moment of inertia of a
//     2.5:1 slab with the same tiles / this hull's), 0.8..1.2.
//   * AGILITY. sqrt(acceleration / the hull's reference), 0.6..1.5 (reference: 2.3 for size-1 craft, 1.3
//     for warships, 0.7 for size 50+, the Titan — was 28+ before the 2026-12-14 Master Outline sizes). Turn rate x agility x handling; spool-up time / agility.
//   * REACTOR FEED. A weapon system touching a reactor (another system's tile, edge to edge): energy guns
//     +3% fire rate per contact (cap +9%), kinetic guns +2% damage per contact (cap +6%).
//   * SHIELD TAP. A shield system touching a reactor: +15% regen per contact (cap +30%), per tile share.
//   * FIRE CONTROL. A weapon system with a tile within 3 tiles (through the hull) of a sensor tile: +0.12
//     tracking. A ship with no sensor at all: -0.10 tracking on every gun.
//   * FABRICATION LINE. A construction bay touching a mining bay: +25% labour (cap +50%).
//   * ARMOUR COVERAGE. Per face (bow, starboard, stern, port): the share of the hull's outline rows /
//     columns whose outermost tile is armour. Hits from that side meet armour x lerp(0.85, 1.15, share).
//
// Run time (all no-ops for catalogue ships unless said):
//   * ShipPhysics: turn rate x TurnMult, spool time x SpoolMult, both also x the drive share left (ShipDamage).
//   * Weaponry.For: a designed ship's mounts are cloned per design and tuned from its clusters — range x
//     design range / the template's reference, dispersion x (1-accuracy)/(1-ref), crossing error x
//     (1-tracking)/(1-ref), guided turn x tracking. Point defence by type (flak reach, PDC cadence).
//   * CombatManager.ResolveHit: GrazeMult (evasion vs the shooter's tracking, either side designed),
//     SizeMult (role damage / accuracy vs smaller and larger hulls), CoverMult (armour facing).
//   * ShipDamage: blocks knocked out as the hull is hurt (drives -> speed, guns -> mounts, shields, reactors).
// ============================================================================================

public partial class WeaponClusterStats
{
    /// Reactor tiles (of other systems) touching this weapon system edge to edge (REACTOR FEED).
    public int feed;
    /// The fire-rate (energy) or damage (kinetic) bonus the feed gave: 0.08 = +8%.
    public float feedBonus;
    /// A tile of it is within ShipLayout.FireControlReach of a sensor tile (FIRE CONTROL).
    public bool fireControl;
}

public partial class ShipDesignStats
{
    /// Thrust line: tiles the drives' centre sits off the centre of mass, and the share of thrust kept.
    public float thrustOffset, thrustAlign = 1f;
    /// Moment-of-inertia handling (0.8..1.2), agility (0.6..1.5), and what they do to turning / spool-up.
    public float handling = 1f, agility = 1f, turnMult = 1f, spoolMult = 1f, refAccel = 1.3f;
    /// Armour coverage per face: 0 bow, 1 starboard, 2 stern, 3 port.
    public float[] cover = new float[4];
    /// Shield regen bonus from reactor contact; labour bonus from a fabrication line.
    public float shieldTap, fabrication;
    public bool hasSensor;
    public int fedSystems, fireControlSystems;
    /// Labour, survey and mining as duty rates: deep-survey crew (research points a day on a survey),
    /// mining output a station / ship adds. See ShipPerformance readers.
    public float researchCrew, miningRate;
    /// Control capacity left unused: a flagship's spare control sharpens its fleet (FleetLogistics).
    public float spareControl;

    /// Called at the end of Of: everything derived from the layout facts that is not folded in already.
    public void FinishPerformance(ShipDesign d, HullBalance h, ShipLayout.Facts lay)
    {
        thrustOffset = lay.thrustOffset; thrustAlign = lay.thrustAlign;
        handling = lay.handling;
        refAccel = ShipLayout.RefAccel(h);
        agility = Mathf.Clamp(Mathf.Sqrt(Mathf.Max(0f, acceleration) / Mathf.Max(0.05f, refAccel)), 0.6f, 1.5f);
        turnMult = Mathf.Clamp(agility * handling, 0.5f, 1.6f);
        spoolMult = 1f / agility;
        for (int i = 0; i < 4; i++) cover[i] = lay.cover[i];
        shieldTap = lay.shieldTap; fabrication = lay.fabrication;
        hasSensor = lay.hasSensor;
        fedSystems = 0; fireControlSystems = 0;
        foreach (var w in weapons) { if (w.feed > 0) fedSystems++; if (w.fireControl) fireControlSystems++; }
        researchCrew = ShipLayout.CrewPerSurvey * survey;
        miningRate = ShipLayout.MinePerPoint * mining;
        spareControl = needsControl ? Mathf.Max(0f, controlCap - controlUsed) : 0f;
    }

    /// Armour multiplier against a hit arriving on face `f` (0 bow, 1 starboard, 2 stern, 3 port).
    public float CoverMult(int f) => Mathf.Lerp(ShipLayout.CoverLo, ShipLayout.CoverHi, cover != null && f >= 0 && f < 4 ? cover[f] : 0.5f);
}

public static class ShipLayout
{
    // ---- tunables (one place) ----
    public const float AlignPerTile = 0.06f, AlignCap = 0.30f;
    public const float FeedRatePerContact = 0.03f, FeedRateCap = 0.09f;      // energy guns
    public const float FeedDamagePerContact = 0.02f, FeedDamageCap = 0.06f;  // kinetic guns
    public const int FireControlReach = 3;
    public const float FireControlTracking = 0.12f, BlindTracking = 0.10f;
    public const float ShieldTapPerContact = 0.15f, ShieldTapCap = 0.30f;
    public const float FabricationPer = 0.25f, FabricationCap = 0.5f;
    public const float CoverLo = 0.85f, CoverHi = 1.15f;
    public const float CrewPerSurvey = 16f;   // a Science Lab (survey 0.25) = 4 crew; two = the old Science Ship's 8
    public const float MinePerPoint = 0.45f;  // a Mining Bay (1) adds 0.45 to a station's / ship's mining

    /// The acceleration an ordinary design of this hull class reaches (the standard designs' spread):
    /// what AGILITY is measured against.
    public static float RefAccel(HullBalance h)
    {
        if (h == null) return 1.3f;
        if (h.size <= 1) return 2.3f;
        if (h.size >= 50) return 0.7f;   // 2026-12-14 Master Outline sizes: the Titan (60) alone, as 28 was (Titan 30)
        return 1.3f;
    }

    public sealed class Facts
    {
        public readonly Dictionary<int, int> feedOf = new Dictionary<int, int>();   // system group -> reactor contacts
        public readonly HashSet<int> fireControl = new HashSet<int>();                // system groups within reach of a sensor
        public bool hasSensor;
        public float thrustOffset, thrustAlign = 1f, handling = 1f;
        public float shieldTap, fabrication;
        public readonly float[] cover = new float[4];
    }

    // 2026-12-14 (3D lattice designer): cells are keyed and joined in 3D — six face neighbours, the last two
    // straight above / below. On a one-layer design (every z = 0) every number below is what it was.
    static int K(ShipDesignPart p) => ShipDesign.CellKey(p.x, p.y, p.z);
    static int K(ShipDesignPart p, int i) => ShipDesign.CellKey(p.x + DX[i], p.y + DY[i], p.z + DZ[i]);
    static readonly int[] DX = { 1, -1, 0, 0, 0, 0 }, DY = { 0, 0, 1, -1, 0, 0 }, DZ = { 0, 0, 0, 0, 1, -1 };

    public static Facts Analyse(ShipDesign d, List<List<ShipDesignPart>> systems)
    {
        var f = new Facts();
        if (d == null || d.parts.Count == 0) return f;
        var at = new Dictionary<int, ShipDesignPart>(d.parts.Count);
        foreach (var p in d.parts) at[K(p)] = p;

        // ---- fire control: tiles within FireControlReach of a sensor tile, through the hull ----
        var dist = new Dictionary<int, int>();
        var q = new Queue<ShipDesignPart>();
        foreach (var p in d.parts)
        {
            var c = ShipComponents.Get(p.id);
            if (c != null && c.kind == ComponentKind.Sensor && c.sensor > 0f) { dist[K(p)] = 0; q.Enqueue(p); f.hasSensor = true; }
        }
        while (q.Count > 0)
        {
            var p = q.Dequeue();
            int dd = dist[K(p)];
            if (dd >= FireControlReach) continue;
            for (int i = 0; i < DX.Length; i++)
            {
                int k = K(p, i);
                if (at.TryGetValue(k, out var n) && !dist.ContainsKey(k)) { dist[k] = dd + 1; q.Enqueue(n); }
            }
        }

        // ---- per system: reactor contacts, fire control, fabrication ----
        float tapTiles = 0f; int shieldTiles = 0;
        foreach (var sys in systems)
        {
            if (sys.Count == 0) continue;
            var c = ShipComponents.Get(sys[0].id);
            int feed = 0, fab = 0; bool fc = false;
            foreach (var p in sys)
            {
                if (dist.ContainsKey(K(p))) fc = true;
                for (int i = 0; i < DX.Length; i++)
                {
                    if (!at.TryGetValue(K(p, i), out var n) || n.group == p.group) continue;
                    var nc = ShipComponents.Get(n.id);
                    if (nc == null) continue;
                    if (nc.kind == ComponentKind.Power) feed++;
                    if (c != null && c.labor > 0f && nc.mining > 0f) fab++;
                }
            }
            int g = sys[0].group;
            f.feedOf[g] = feed;
            if (fc) f.fireControl.Add(g);
            if (c != null && c.kind == ComponentKind.Shield)
            {
                shieldTiles += sys.Count;
                if (feed > 0) tapTiles += Mathf.Min(ShieldTapCap, ShieldTapPerContact * feed) * sys.Count;
            }
            if (fab > 0) f.fabrication = Mathf.Min(FabricationCap, f.fabrication + FabricationPer);
        }
        f.shieldTap = shieldTiles > 0 ? tapTiles / shieldTiles : 0f;

        // ---- mass distribution: the hull's structure spread over its tiles, plus each tile's own mass ----
        int A = d.parts.Count;
        // 2026-12-14: the weighted size (ShipDesign.WeightedSize), as the hull mass in ShipDesignStats.Of.
        float structure = d.WeightedSize * DesignBalance.Current.hullMassPerSize / A;
        float M = 0f, cx = 0f, cy = 0f, cz = 0f;
        foreach (var p in d.parts)
        {
            float m = ShipDesign.TileMass(ShipComponents.Get(p.id)) + structure;
            M += m; cx += m * (p.x + 0.5f); cy += m * (p.y + 0.5f); cz += m * p.z;
        }
        cx /= Mathf.Max(0.001f, M); cy /= Mathf.Max(0.001f, M); cz /= Mathf.Max(0.001f, M);
        float I = 0f;
        foreach (var p in d.parts)
        {
            float m = ShipDesign.TileMass(ShipComponents.Get(p.id)) + structure;
            float ex = p.x + 0.5f - cx, ey = p.y + 0.5f - cy, ez = p.z - cz;   // ez = 0 on a flat design
            I += m * (ex * ex + ey * ey + ez * ez);
        }
        float iRef = M * A * 0.2417f;   // a solid 2.5:1 slab of the same tiles: M (w² + h²) / 12
        f.handling = I > 1e-4f ? Mathf.Clamp(Mathf.Sqrt(iRef / I), 0.8f, 1.2f) : 1.2f;

        // ---- thrust line: the drives' thrust-weighted centre across the keel vs the centre of mass ----
        float ty = 0f, tz = 0f, tw = 0f;
        foreach (var sys in systems)
        {
            var c = ShipComponents.Get(sys[0].id);
            if (c == null || c.kind != ComponentKind.Thruster || c.thrust <= 0f || !d.SystemExposed(sys)) continue;
            foreach (var p in sys)
            {
                float push = c.thrust * ShipPieces.AxialThrust(p.rot);   // 2026-12-14: a turned drive pushes nothing along the keel
                ty += push * (p.y + 0.5f); tz += push * p.z; tw += push;
            }
        }
        if (tw > 0f)
        {
            // Off the centre of mass across the keel AND (lattice) above / below it: Sqrt(dy² + 0) on a flat design.
            float oy = ty / tw - cy, oz = tz / tw - cz;
            f.thrustOffset = Mathf.Sqrt(oy * oy + oz * oz);
            f.thrustAlign = 1f - Mathf.Min(AlignCap, AlignPerTile * Mathf.Max(0f, f.thrustOffset - 0.5f));
        }

        // ---- armour coverage per face ----
        d.Bounds(out int x0, out int y0, out int x1, out int y1);
        d.LayerBounds(out int z0, out int z1);   // one layer (z0 = z1 = 0) on a flat design: the old 2D rays
        int rays, covered;
        // bow (+x): each row of each layer, the first tile from the right
        rays = covered = 0;
        for (int z = z0; z <= z1; z++) for (int y = y0; y <= y1; y++) for (int x = x1; x >= x0; x--) if (at.TryGetValue(ShipDesign.CellKey(x, y, z), out var p)) { rays++; if (IsPlate(p)) covered++; break; }
        f.cover[0] = rays > 0 ? (float)covered / rays : 0f;
        // starboard (+y, down): each column, the first tile from the bottom
        rays = covered = 0;
        for (int z = z0; z <= z1; z++) for (int x = x0; x <= x1; x++) for (int y = y1; y >= y0; y--) if (at.TryGetValue(ShipDesign.CellKey(x, y, z), out var p)) { rays++; if (IsPlate(p)) covered++; break; }
        f.cover[1] = rays > 0 ? (float)covered / rays : 0f;
        // stern (-x)
        rays = covered = 0;
        for (int z = z0; z <= z1; z++) for (int y = y0; y <= y1; y++) for (int x = x0; x <= x1; x++) if (at.TryGetValue(ShipDesign.CellKey(x, y, z), out var p)) { rays++; if (IsPlate(p)) covered++; break; }
        f.cover[2] = rays > 0 ? (float)covered / rays : 0f;
        // port (-y)
        rays = covered = 0;
        for (int z = z0; z <= z1; z++) for (int x = x0; x <= x1; x++) for (int y = y0; y <= y1; y++) if (at.TryGetValue(ShipDesign.CellKey(x, y, z), out var p)) { rays++; if (IsPlate(p)) covered++; break; }
        f.cover[3] = rays > 0 ? (float)covered / rays : 0f;
        return f;
    }

    static bool IsPlate(ShipDesignPart p)
    {
        var c = ShipComponents.Get(p.id);
        return c != null && c.kind == ComponentKind.Armor && c.armor > 0f;
    }

    public static string FaceName(int f) => f == 0 ? "bow" : f == 1 ? "starboard" : f == 2 ? "stern" : "port";
}

// ============================================================================================
// RUN-TIME READERS — every hook other systems call. Catalogue ships get the neutral value.
// ============================================================================================
public static class ShipPerformance
{
    static ShipDesignStats St(Unit u) => u != null && u.FromDesign ? u.BuiltStats : null;

    /// x on ShipPhysics.BaseTurnRate: agility x handling, x the drive share a damaged hull has left.
    public static float TurnMult(Unit u)
    {
        var s = St(u);
        float m = s != null ? s.turnMult : 1f;
        return m * Mathf.Lerp(0.5f, 1f, ShipDamage.DriveShare(u));
    }

    /// x on ShipPhysics.SpoolTime (lower = quicker off the mark).
    public static float SpoolMult(Unit u)
    {
        var s = St(u);
        float m = s != null ? s.spoolMult : 1f;
        return m / Mathf.Lerp(0.5f, 1f, ShipDamage.DriveShare(u));
    }

    /// x on a unit's speed: what its knocked-out drives leave it (1 = all drives working, catalogue ships).
    public static float SpeedMult(Unit u) => Mathf.Lerp(0.4f, 1f, ShipDamage.DriveShare(u));

    /// A hull's size on the designer's scale, for "vs smaller / larger" rules: a design's own size, a
    /// catalogue ship's from its hull (inverting HP = (60 + 70 size) x 0.5).
    public static float SizeOf(Unit u)
    {
        if (u == null) return 1f;
        // 2026-12-14: the weighted size (ShipDesign.WeightedSize) — the scale the catalogue inversion below is on.
        if (u.FromDesign) { var d = u.BuiltDesign; if (d != null) return Mathf.Max(1f, d.WeightedSize); }
        var i = u.Info;
        if (i == null) return 1f;
        if (i.isStation) return 40f;
        return Mathf.Clamp((2f * i.health - 60f) / 70f, 1f, 40f);
    }

    /// Evasion of any hull: a design's own; a catalogue ship's estimated from its size (the hull table's spread).
    public static float EvasionOf(Unit u)
    {
        var s = St(u);
        if (s != null) return Mathf.Clamp(s.evasion, 0f, 0.75f);
        if (u == null || u.Info == null || u.Info.isStation) return 0f;
        return Mathf.Clamp(0.38f / (1f + 0.35f * SizeOf(u)), 0.02f, 0.35f);
    }

    /// How much of a round survives the target's dodging, when a design is on either side (catalogue
    /// against catalogue: 1, as before). Evasion x family weight (kinetic 0.5, explosive 0.3, energy 0.1)
    /// x how badly the mount tracks (1.3 - tracking, 0.5..1.3; a catalogue mount counts 0.3), less the
    /// shooter's role accuracy vs small craft against a smaller hull.
    public static float GrazeMult(Unit shooter, Unit target, WeaponInfo w)
    {
        if (target == null || w == null) return 1f;
        bool designs = (target.FromDesign) || (shooter != null && shooter.FromDesign);
        if (!designs) return 1f;
        float ev = EvasionOf(target);
        if (ev <= 0f) return 1f;
        var kind = CombatManager.KindOf(w.cls);
        float weight = kind == DamageKind.Kinetic ? 0.5f : kind == DamageKind.Explosive ? 0.3f : 0.1f;
        float tracking = w.designTracking >= 0f ? w.designTracking : 0.3f;
        float tf = Mathf.Clamp(1.3f - tracking, 0.5f, 1.3f);
        var role = shooter != null && shooter.FromDesign ? shooter.BuiltDesign?.Role : null;
        if (role != null && role.accuracyVsSmall > 0f && SizeOf(target) < SizeOf(shooter)) tf *= Mathf.Clamp01(1f - role.accuracyVsSmall);
        return 1f - Mathf.Clamp01(ev * weight * tf);
    }

    /// The shooter's role bonus against smaller / larger hulls (Hunter, Interceptor, Strike …): 1 otherwise.
    public static float SizeMult(Unit shooter, Unit target)
    {
        if (shooter == null || target == null || !shooter.FromDesign) return 1f;
        var role = shooter.BuiltDesign?.Role;
        if (role == null) return 1f;
        float a = SizeOf(shooter), b = SizeOf(target);
        if (b < a * 0.8f) return 1f + role.damageVsSmall;
        if (b > a * 1.25f) return 1f + role.damageVsLarge;
        return 1f;
    }

    /// Which face of the target a round from `from` arrives on, given its bow and starboard: 0 bow,
    /// 1 starboard, 2 stern, 3 port.
    public static int FaceOf(Vector3 bow, Vector3 starboard, Vector3 targetPos, Vector3 from)
    {
        Vector3 d = from - targetPos; d.y = 0f;
        if (d.sqrMagnitude < 1e-6f) return 0;
        float fwd = Vector3.Dot(d, bow), side = Vector3.Dot(d, starboard);
        if (Mathf.Abs(fwd) >= Mathf.Abs(side)) return fwd >= 0f ? 0 : 2;
        return side >= 0f ? 1 : 3;
    }

    /// Armour x for a hit on that face (designed targets; 1 otherwise).
    public static float CoverMult(Unit target, int face)
    {
        var s = St(target);
        return s != null ? s.CoverMult(face) : 1f;
    }

    /// Deep-survey crew of a ship: a design's Science Labs (16 per survey point), else the class's research.
    public static float ResearchCrew(Unit u)
    {
        var s = St(u);
        if (s != null && s.survey > 0f) return s.researchCrew * (u.Info != null && u.Info.canResearch ? u.RankMultiplier : 1f);
        return u != null ? u.EffectiveResearch : 0f;
    }

    /// Mining a ship adds where mining is counted (Mining Bays x 0.45); 0 for catalogue ships.
    public static float MiningOf(Unit u)
    {
        var s = St(u);
        return s != null ? s.miningRate : 0f;
    }

    /// Capacitor size from a design's own guns and hull (the catalogue's formula on the built ship's stats),
    /// x the reactor headroom (generation over draw, +50% of the surplus, capped at x1.5).
    public static float CapacitorMax(Unit u, float catalogueMax)
    {
        var s = St(u);
        if (s == null) return catalogueMax;
        float baseMax = 40f + u.designAttack * 2.2f + u.designHealth * 0.05f;
        float head = s.powerUse > 0.01f ? Mathf.Clamp(1f + 0.5f * (s.powerGen / s.powerUse - 1f), 0.6f, 1.5f) : 1f;
        return baseMax * head * Mathf.Lerp(0.5f, 1f, ShipDamage.ReactorShare(u));
    }

    /// Magazine multiplier from a design's hull (its own HP, not its model class's).
    public static float MagazineScale(Unit u, float catalogueScale)
    {
        if (u == null || !u.FromDesign || u.designHealth <= 0) return catalogueScale;
        return Mathf.Clamp(0.5f + u.designHealth / 500f, 0.5f, 4f);
    }

    /// May this ship hand out ordnance? A design: when it carries Cargo Bays or a hangar (a tender or a
    /// carrier) — not every Battleship because it flies the Carrier model. Catalogue: unchanged.
    public static bool IsSupplier(Unit u, bool catalogue)
    {
        var s = St(u);
        if (s == null) return catalogue;
        return s.cargo > 0f || s.hangar > 0f || HasHangar(s);
    }

    static bool HasHangar(ShipDesignStats s)
    {
        foreach (var w in s.weapons) if (w.family == WeaponFamily.Hangar && w.exposed) return true;
        return false;
    }

    /// Shield capacity x what is left of the shield blocks.
    public static float ShieldMult(Unit u) => Mathf.Lerp(0.3f, 1f, ShipDamage.ShieldShare(u));

    /// Shield trickle IN combat, as a share of capacity per day: Shield Capacitors keep a screen alive under
    /// fire (regen / capacity x 0.03 a day; a third of the quiet rate at best). 0 for catalogue ships.
    public static float CombatRegen(Unit u)
    {
        var s = St(u);
        if (s == null || s.shield <= 0.5f) return 0f;
        return 0.03f * Mathf.Clamp01(s.shieldRegen / s.shield) * ShipDamage.ShieldShare(u);
    }

    /// A flagship's spare control capacity, as fleet aura (+1% attack per spare point, at most +5%).
    public static float CommandAura(Unit u)
    {
        var s = St(u);
        return s != null ? Mathf.Min(0.05f, 0.01f * s.spareControl) : 0f;
    }
}
