using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// SHIP SYNERGY (2026-12-14) — how a design's blocks work TOGETHER, by where they sit
//
// Jacob: "really work on the mechanics and visuals of how different ship components work together and
// synergize ... think about how this would work from race to race."
//
// ShipLayout (ShipPerformance.cs, 2026-12-10) already reads a few placement facts: REACTOR FEED (a gun
// touching a reactor), SHIELD TAP, FIRE CONTROL (a gun within 3 tiles of a sensor), FABRICATION LINE,
// THRUST LINE and ARMOUR COVER. This file is the next layer: a rule book of modest, readable bonuses and
// drawbacks from how blocks are PLACED relative to each other in the lattice, plus each race's own way of
// building (its way of war, RaceDoctrine). Every rule has a name, a one-line player-facing description,
// an exact condition, a small effect (mostly 3-15%) and a cap, and lands on a REAL number the game reads.
//
// GENERIC RULES (every race)
//   ! Reactor exposed     a reactor tile touching open space: +3% chance per tile (cap 12%) that a hit on the
//                         hull strikes the core for x1.5 hull damage (CombatManager.ResolveHit -> CritMult).
//                         Half as much when two plates flank it.
//   ! Volatile ordnance   an explosive launcher tile touching a reactor tile: +2% core-strike chance per contact
//                         (cap 6%).
//   ! Bridge exposed      a Control Room / bridge tile touching open space: +2% per tile (cap 4%).
//                         All core-strike chances together cap at 20%.
//     Armour bracing      a gun, reactor, shield, drive, PD or bridge tile with 2+ armour plates against its
//                         faces is knocked out LAST when the hull is hurt (ShipDamage.Pick).
//     Reactor feed / Shield tap / Fire control — ShipLayout's, shown here with their links (no new effect).
//     Targeting cluster  a sensor tile touching a weapon system: +3% accuracy per sensor tile (cap +6%).
//     Clear view         a sensor system with a tile on open space: +10% of its sensor range;
//   ! Buried sensor      one with none: -15% of its range.
//     Shield lattice     2+ shield systems spread over half the hull or more: +4% capacity per extra system
//                         (cap +12%) — coverage. OR
//     Shield focus       one concentrated shield bank of 3+ tiles: +5% regen per tile past two (cap +15%) —
//                         strength. (Coverage vs strength: a design gets one or the other.)
//     Balanced drives    2+ main-drive systems either side of the keel with the thrust line centred (within
//                         a quarter tile): +5% evasion.
//     Manoeuvring jets   a sideways / vertical drive in the bow or stern quarter of the hull: +5% turn rate
//                         per system (cap +15%).
//     Ordnance store     a Cargo Bay / Container Hold touching a missile or torpedo launcher: +15% magazine per
//                         contact (cap +30%) (Magazines.MagazineScale).
//     Flight-deck support a hangar touching a Construction / Factory Bay: strike craft re-grown +25% faster
//                         per contact (cap +50%) (ShipDesignStats.squadronRegrow -> Magazines.Tick).
//     Keel-aligned spinal a spinal gun within 3/4 tile of the keel (the centre-of-mass line): +8% damage;
//   ! Spinal off the keel more than 2 tiles off it: -5% accuracy (the recoil yaws the hull).
//     Charged spinal     2+ reactor tiles within 3 tiles of a spinal mount: +6% fire rate.
//     Braced mount       a heavy fixed gun (railgun, bombardment battery) with 2+ plate / structure tiles
//                         against it: +5% accuracy.
//
// RACE RULES (the owner's race; each x the race's STRENGTH = 1 + 12% per researched civ tech of its own,
// at most x1.36 — the civ techs deepen the way it builds)
//   TERRANS — Combined Arms (modular, tidy, redundant). Techs: TR_MODULAR, TR_COILGUN, TR_COMMAND.
//     Standard pattern   the hull is 90%+ mirror-symmetric across the keel: +4% accuracy on every gun,
//                         +4% evasion.
//     Redundant power    two reactor systems at least 3 tiles apart: capacitor +10% (Magazines.CapacitorMax).
//   AQUARII — The Shoal (living swarms and broods). Techs: AQ_HYDRAULICS, AQ_FILM, AQ_BROOD, AQ_LEVIATHAN.
//     Brood cluster      hangars and bays joined into one cluster: strike craft re-grown +15% faster per extra
//                         system (cap +45%).
//     Living tissue      bio blocks (Aquarii blocks, Living Armour) of different systems touching: self-repair
//                         +0.2%/day per contact (cap +1%/day) (ShipRepair).
//     Shoal darting      a small hull (weighted size 6 or less) with 2+ drive systems: +6% evasion.
//   PYROTHIANS — The Forge-Host (armour and heat). Techs: PY_SLAG, PY_MAGMA, PY_CARAPACE, PY_FORGE.
//     Forge heart        a reactor tile against armour plate tempers it: +3% armour per such reactor tile
//                         (cap +12%), and that reactor counts as braced (half the core-strike chance).
//     Heat vents         an exposed energy gun touching a reactor dumps its heat through the barrel: +5% damage.
//   CRYITHN — The Long Watch (patient, cold, precise). Techs: CR_LENS, CR_ICELASER, CR_SUPERCOOL.
//     Long gun line      a long gun (base range 45+) in a straight, solid line of hull with a sensor tile within
//                         6 tiles: +8% range, +3% accuracy.
//     Cold reactors      exposed Cryithn reactors run cold: half the core-strike chance, none at all for a
//                         Superconducting Core.
//     Lens triangulation two sensor systems at least 60% of the hull apart: +10% sensor range.
//   SYLVANS — The Rooted Grove (grown hulls, root networks). Techs: SY_ROOTS, SY_BARK, SY_CHLORO.
//     Root network       shield systems joined through continuous armour / frame / structure (the roots):
//                         +5% capacity per extra linked system (cap +20%), +10% regen.
//     Heartwood          most (60%+) of the armour and frame is one connected growth of 6+ tiles: self-repair
//                         +0.4%/day (x1.5 with Grown Hull Plating aboard).
//
// SHIP-WIDE CAPS (after every rule): shield capacity x1.25, regen x1.30, evasion x1.12, turn x1.15, armour
// x1.12, magazines x1.30, strike-craft re-grow x1.6, capacitor x1.15, self-repair +1%/day, core strike 20%.
// PER WEAPON SYSTEM: damage +20%, fire rate +20%, accuracy +10% (and -10%), range +16%.
//
// WHERE IT APPLIES
//   * DESIGNS: ShipDesignStats.Of evaluates the report ONCE per call (the designer on each edit, a built ship
//     once per layout: Unit.BuiltStats caches it) and folds the stat effects in, so Damage/Day, shields,
//     evasion, armour, sensors, self-repair, re-grow and turning carry them into the designer, the shipyard
//     snapshot (ToUnit) and combat. The report rides on the stats (ShipDesignStats.synergy) for the run-time
//     effects: core strikes (CombatManager), bracing (ShipDamage), magazines and capacitor (Magazines).
//   * CATALOGUE SHIPS (every RivalFleets garrison ship, and any player catalogue hull) have no layout, so they
//     fly their RACE'S STANDARD DESIGN of their hull (RaceDesigns.Generate, the same race layouts a new
//     game seeds): generated once per (race, ship class), evaluated per (faction, class, research version),
//     and applied live as a stand-in — x attack (their weapon synergies, at most +12%), / defence (shield,
//     armour, evasion synergies, at most +10%), plus that design's core-strike chance, magazine and capacitor.
//     A designed ship never gets the stand-in (its synergies are in its own stats), so nothing counts twice.
//
// Main thread only (reads research through ShipComponents / TechContent, like TechHooks).
// ============================================================================================

public enum SynergyTone { Bonus, Race, Warning }

/// One active synergy (or warning) for the designer's list and hover readout.
public sealed class SynergyEntry
{
    public string id, name, value, detail;
    public SynergyTone tone;
    /// The design systems (ShipDesignPart.group) it involves, for the per-piece hover.
    public readonly List<int> groups = new List<int>();
}

/// A link between two lattice cells for the designer's build view (a == b: a marker on that cell).
public struct SynergyLink
{
    public int ax, ay, az, bx, by, bz;
    public SynergyTone tone;
    public bool Marker => ax == bx && ay == by && az == bz;
}

/// Fractions added to one weapon system (0.05 = +5%), before ShipSynergy's per-system caps.
public sealed class WeaponSynergy { public float damage, rate, accuracy, range; }

/// Everything the synergy rules found on one design. Read-only once built; SynergyReport.Empty is shared.
public sealed class SynergyReport
{
    public int race = -1;
    public float raceStrength = 1f;
    public readonly List<SynergyEntry> entries = new List<SynergyEntry>();
    public readonly List<SynergyLink> links = new List<SynergyLink>();
    public readonly Dictionary<int, WeaponSynergy> weapons = new Dictionary<int, WeaponSynergy>();
    // ---- ship-wide multipliers / adds (capped in ShipSynergy.Finish) ----
    public float shieldMult = 1f, shieldRegenMult = 1f, evasionMult = 1f, turnMult = 1f, armourMult = 1f;
    public float regrowMult = 1f, magazineMult = 1f, capacitorMult = 1f;
    /// Sensor points added (or lost) before the role's sensor bonus.
    public float sensorAdd;
    /// Hull fraction a day of self-repair added (ShipDesignStats.selfRepair, still capped at 5% in total).
    public float selfRepairAdd;
    /// Chance a hit on the hull strikes the core / ordnance / bridge for ShipSynergy.CritDamage.
    public float critChance;
    /// Cells (ShipDesign.CellKey) of blocks knocked out last (armour bracing, forge hearts).
    public readonly HashSet<int> braced = new HashSet<int>();
    // ---- what the in-game model draws (ShipSynergyVisuals) ----
    public readonly HashSet<int> poweredGroups = new HashSet<int>();   // weapon systems wired to a reactor
    public bool shieldPowered, shieldNetwork, hangarNetwork;
    // ---- catalogue stand-in (CombatManager via ShipSynergy.HitMult) ----
    public float standInAttack = 1f, standInDefence = 1f;
    public int weaponSystems;

    public static readonly SynergyReport Empty = new SynergyReport();

    public bool Any => entries.Count > 0;

    public int Count(SynergyTone t)
    {
        int n = 0;
        foreach (var e in entries) if (e.tone == t) n++;
        return n;
    }

    public WeaponSynergy WeaponOf(int group) => weapons.TryGetValue(group, out var w) ? w : null;

    internal WeaponSynergy W(int group)
    {
        if (!weapons.TryGetValue(group, out var w)) { w = new WeaponSynergy(); weapons[group] = w; }
        return w;
    }

    /// Fold one weapon system's synergies into its stats (ShipDesignStats.Of), with the per-system caps.
    public void ApplyWeapon(WeaponClusterStats w)
    {
        if (w == null || !weapons.TryGetValue(w.group, out var ws)) return;
        w.damage *= 1f + Mathf.Clamp(ws.damage, -ShipSynergy.WeaponCapDamage, ShipSynergy.WeaponCapDamage);
        w.fireRate *= 1f + Mathf.Clamp(ws.rate, -ShipSynergy.WeaponCapRate, ShipSynergy.WeaponCapRate);
        w.accuracy = Mathf.Min(0.98f, w.accuracy * (1f + Mathf.Clamp(ws.accuracy, -ShipSynergy.WeaponCapAccuracy, ShipSynergy.WeaponCapAccuracy)));
        w.range *= 1f + Mathf.Clamp(ws.range, 0f, ShipSynergy.WeaponCapRange);
    }

    /// Lines for the designer's hover readout: the synergies this system takes part in ("" if none).
    public string HoverLines(int group, int cellKey)
    {
        if (entries.Count == 0 && braced.Count == 0) return "";
        var sb = new System.Text.StringBuilder();
        foreach (var e in entries)
        {
            if (!e.groups.Contains(group)) continue;
            string col = e.tone == SynergyTone.Warning ? "FFB070" : e.tone == SynergyTone.Race ? ShipSynergy.RaceHex(race) : "4DFF6E";
            sb.Append($"<color=#{col}>{(e.tone == SynergyTone.Warning ? "! " : "+ ")}{e.name}</color> <size=10><color=#9FB4C8>{e.value}</color></size>\n");
        }
        if (braced.Contains(cellKey)) sb.Append("<color=#4DFF6E>+ Braced</color> <size=10><color=#9FB4C8>this tile is knocked out last</color></size>\n");
        return sb.ToString();
    }
}

public static class ShipSynergy
{
    // ---- tunables (one place) ----
    public const float CritPerExposedReactor = 0.03f, CritReactorCap = 0.12f;
    public const float CritPerVolatile = 0.02f, CritVolatileCap = 0.06f;
    public const float CritPerBridge = 0.02f, CritBridgeCap = 0.04f;
    public const float CritCap = 0.20f, CritDamage = 1.5f;
    public const float TargetingPer = 0.03f, TargetingCap = 0.06f;
    public const float ClearView = 0.10f, BuriedSensor = 0.15f;
    public const float LatticePer = 0.04f, LatticeCap = 0.12f, FocusPer = 0.05f, FocusCap = 0.15f;
    public const float BalancedDrives = 0.05f;
    public const float ManoeuvrePer = 0.05f, ManoeuvreCap = 0.15f;
    public const float StorePer = 0.15f, StoreCap = 0.30f;
    public const float DeckPer = 0.25f, DeckCap = 0.50f;
    public const float SpinalKeel = 0.08f, SpinalOffKeel = 0.05f, SpinalCharge = 0.06f;
    public const float BracedMount = 0.05f;
    /// ShipDamage.Pick: a braced tile scores this many tiles further from the shooter, so it goes last.
    public const float BracePenalty = 6f;
    // race
    public const float RaceTechStep = 0.12f, RaceTechCap = 0.36f;
    public const float PatternAcc = 0.04f, PatternEvasion = 0.04f, RedundantCapacitor = 0.10f;
    public const float BroodPer = 0.15f, BroodCap = 0.45f, TissuePer = 0.002f, TissueCap = 0.01f, ShoalEvasion = 0.06f;
    public const float ForgePer = 0.03f, ForgeCap = 0.12f, VentDamage = 0.05f;
    public const float GunLineRange = 0.08f, GunLineAcc = 0.03f, LensSensor = 0.10f;
    public const float RootPer = 0.05f, RootCap = 0.20f, RootRegen = 0.10f, Heartwood = 0.004f;
    // per weapon system caps
    public const float WeaponCapDamage = 0.20f, WeaponCapRate = 0.20f, WeaponCapAccuracy = 0.10f, WeaponCapRange = 0.16f;
    // ship-wide caps
    public const float ShieldCap = 1.25f, RegenCap = 1.30f, EvasionCap = 1.12f, TurnCap = 1.15f, ArmourCap = 1.12f;
    public const float MagazineCap = 1.30f, RegrowCap = 1.6f, CapacitorCap = 1.15f, SelfRepairCap = 0.01f;
    public const float StandInAttackCap = 1.12f, StandInDefenceCap = 1.10f;

    const int Terrans = TechContentSpecies.Terrans, Aquarii = TechContentSpecies.Aquarii, Pyrothians = TechContentSpecies.Pyrothians,
              Cryithn = TechContentSpecies.Cryithn, Sylvans = TechContentSpecies.Sylvans;

    static readonly string[][] RaceTechs =
    {
        new[] { "TR_MODULAR", "TR_COILGUN", "TR_COMMAND" },
        new[] { "AQ_HYDRAULICS", "AQ_FILM", "AQ_BROOD", "AQ_LEVIATHAN" },
        new[] { "PY_SLAG", "PY_MAGMA", "PY_CARAPACE", "PY_FORGE" },
        new[] { "CR_LENS", "CR_ICELASER", "CR_SUPERCOOL" },
        new[] { "SY_ROOTS", "SY_BARK", "SY_CHLORO" },
    };
    static readonly string[] RaceTitles = { "Combined Arms", "The Shoal", "The Forge-Host", "The Long Watch", "The Rooted Grove" };

    static readonly string[] RaceSummaries =
    {
        "Terrans build by the book. Standard pattern: a hull 90% mirror-symmetric across the keel aims and dodges better. " +
        "Redundant power: two reactor groups 3+ tiles apart give a bigger capacitor. Deepened by Modular Plating, Coilgun Batteries, Integrated Command.",
        "The Aquarii grow their ships. Brood cluster: hangars and bays grown into one cluster re-grow strike craft faster. " +
        "Living tissue: touching living blocks heal each other. Shoal darting: small hulls with several drives dodge better. " +
        "Deepened by Bio-Hydraulic Armour, Water-Film Shields, Brood Currents, Leviathan Broods.",
        "Pyrothians forge their ships around the fire. Forge heart: reactors set against armour temper the plating and are braced. " +
        "Heat vents: an energy gun on the hull against a reactor hits harder. Deepened by Slag Plating, Magma Reactors, Thermal Carapace, Deep Forge Rites.",
        "The Cryithn build for the long watch. Long gun line: a long gun in a solid line of hull with a sensor reaches further and truer. " +
        "Cold reactors are safe to expose. Lens triangulation: two sensors far apart see further. Deepened by Crystal Lenses, Cryo-Focused Lasers, Superconducting Cores.",
        "Sylvans grow their hulls. Root network: shield emitters joined through unbroken armour and frame share one stronger screen. " +
        "Heartwood: a hull whose armour grows as one body heals itself. Deepened by Root Networks, Grown Hulls, Chloroplast Lattices.",
    };

    /// One paragraph on how this race builds (the designer's race line tooltip).
    public static string RaceSummary(int race) => race >= 0 && race < RaceSummaries.Length ? RaceSummaries[race] : "";

    public static string RaceTitle(int race) => race >= 0 && race < RaceTitles.Length ? RaceTitles[race] : "";
    public static string RaceHex(int race) => race >= 0 && race < RacePalette.Count ? RacePalette.UiHex(race) : "9FD0FF";

    /// 1 + 12% per civ tech of its own the owner has researched, at most x1.36. Null owner = the player.
    public static float RaceStrength(int race, Faction owner)
    {
        if (race < 0 || race >= RaceTechs.Length) return 1f;
        int n = 0;
        bool player = ShipComponents.IsPlayer(owner);
        foreach (var id in RaceTechs[race])
            if (player ? TechContent.Has(id) : ShipComponents.OwnerHas(owner, id)) n++;
        return 1f + Mathf.Min(RaceTechCap, RaceTechStep * n);
    }

    // ---- lattice helpers ----
    static readonly int[] DX = { 1, -1, 0, 0, 0, 0 }, DY = { 0, 0, 1, -1, 0, 0 }, DZ = { 0, 0, 0, 0, 1, -1 };
    static int K(ShipDesignPart p) => ShipDesign.CellKey(p.x, p.y, p.z);
    static int K(ShipDesignPart p, int i) => ShipDesign.CellKey(p.x + DX[i], p.y + DY[i], p.z + DZ[i]);
    static bool IsPlate(ComponentDef c) => c != null && c.kind == ComponentKind.Armor && c.armor > 0f;
    static bool IsStructureClass(ComponentDef c) => c != null && c.kind == ComponentKind.Armor;   // plates, frame, struts, wings
    static bool IsLauncher(ComponentDef c) => c != null && c.IsWeapon && c.family == WeaponFamily.Explosive;
    static bool IsHangar(ComponentDef c) => c != null && c.IsWeapon && c.family == WeaponFamily.Hangar;
    static bool IsBio(ComponentDef c) => c != null && (c.species == Aquarii || c.id == "arm_living");
    static bool IsKeyBlock(ComponentDef c) => c != null && (c.IsWeapon || c.kind == ComponentKind.Power || c.kind == ComponentKind.Shield
        || c.kind == ComponentKind.Thruster || c.kind == ComponentKind.PointDefense || c.control > 0f);

    static void Link(SynergyReport r, ShipDesignPart a, ShipDesignPart b, SynergyTone t)
    {
        if (a == null || b == null || r.links.Count >= 160) return;   // a readable picture, not a hairball
        r.links.Add(new SynergyLink { ax = a.x, ay = a.y, az = a.z, bx = b.x, by = b.y, bz = b.z, tone = t });
    }

    static void Mark(SynergyReport r, ShipDesignPart a, SynergyTone t) => Link(r, a, a, t);

    static SynergyEntry Add(SynergyReport r, string id, string name, SynergyTone tone, string value, string detail)
    {
        var e = new SynergyEntry { id = id, name = name, tone = tone, value = value, detail = detail };
        r.entries.Add(e);
        return e;
    }

    static string Pct(float f) => $"{(f >= 0f ? "+" : "")}{f * 100f:0.#}%";

    sealed class Sys
    {
        public List<ShipDesignPart> tiles;
        public ComponentDef c;
        public int group;
        public Vector3 centre;   // tile centres (x + .5, y + .5, z)
        public ShipDesignPart prim;
        public bool exposed;
    }

    /// The whole rule book on one design. `systems` = d.Systems() (the caller has it), `lay` = its
    /// ShipLayout facts (reactor feed, fire control, thrust line). `owner` null = the player.
    public static SynergyReport Evaluate(ShipDesign d, List<List<ShipDesignPart>> systems, Faction owner, ShipLayout.Facts lay)
    {
        var r = new SynergyReport();
        if (d == null || systems == null || systems.Count == 0) return r;
        int race = d.species >= 0 ? d.species : ShipComponents.SpeciesIndexOf(owner);
        if (race < 0 || race >= RaceTechs.Length) race = -1;
        r.race = race;
        float k = RaceStrength(race, owner);
        r.raceStrength = k;

        // ---- index the lattice ----
        var at = new Dictionary<int, ShipDesignPart>();
        var compAt = new Dictionary<int, ComponentDef>();
        var sysList = new List<Sys>(systems.Count);
        int x0 = int.MaxValue, y0 = int.MaxValue, x1 = int.MinValue, y1 = int.MinValue;
        foreach (var tiles in systems)
        {
            if (tiles == null || tiles.Count == 0) continue;
            var c = ShipComponents.Get(tiles[0].id);
            var s = new Sys { tiles = tiles, c = c, group = tiles[0].group, prim = ShipDesign.PrimaryOf(tiles) };
            Vector3 sum = Vector3.zero;
            foreach (var p in tiles)
            {
                int key = K(p);
                at[key] = p; compAt[key] = c;
                sum += new Vector3(p.x + 0.5f, p.y + 0.5f, p.z);
                if (p.x < x0) x0 = p.x; if (p.x > x1) x1 = p.x;
                if (p.y < y0) y0 = p.y; if (p.y > y1) y1 = p.y;
            }
            s.centre = sum / tiles.Count;
            s.exposed = d.SystemExposed(tiles);
            sysList.Add(s);
        }
        if (at.Count == 0) return r;
        float length = x1 - x0 + 1, width = y1 - y0 + 1, span = Mathf.Max(length, width);

        // The keel: the centre of mass across the ship (ShipLayout's formula), in tile-centre units.
        float structure = d.WeightedSize * DesignBalance.Current.hullMassPerSize / at.Count;
        float M = 0f, cy = 0f, cz = 0f;
        foreach (var p in at.Values)
        {
            float m = ShipDesign.TileMass(ShipComponents.Get(p.id)) + structure;
            M += m; cy += m * (p.y + 0.5f); cz += m * p.z;
        }
        cy /= Mathf.Max(0.001f, M); cz /= Mathf.Max(0.001f, M);

        ComponentDef CAt(int key) => compAt.TryGetValue(key, out var cc) ? cc : null;
        int PlatesAround(ShipDesignPart p)
        {
            int n = 0;
            for (int i = 0; i < 6; i++)
            {
                int nk = K(p, i);
                if (at.TryGetValue(nk, out var q) && q.group != p.group && IsPlate(CAt(nk))) n++;
            }
            return n;
        }

        var reactorTiles = new List<ShipDesignPart>();
        var sensorTiles = new List<ShipDesignPart>();
        foreach (var s in sysList)
        {
            if (s.c == null) continue;
            if (s.c.kind == ComponentKind.Power) reactorTiles.AddRange(s.tiles);
            if (s.c.kind == ComponentKind.Sensor && s.c.sensor > 0f) sensorTiles.AddRange(s.tiles);
            if (s.c.IsWeapon) r.weaponSystems++;
        }

        // ================= PYROTHIAN FORGE HEART (before the reactor rules: it braces its reactors) =========
        var forged = new HashSet<int>();
        if (race == Pyrothians)
        {
            var groups = new HashSet<int>();
            foreach (var p in reactorTiles)
            {
                for (int i = 0; i < 6; i++)
                {
                    int nk = K(p, i);
                    if (!at.TryGetValue(nk, out var q) || !IsPlate(CAt(nk))) continue;
                    if (forged.Add(K(p))) { Link(r, p, q, SynergyTone.Race); groups.Add(p.group); }
                    break;
                }
            }
            if (forged.Count > 0)
            {
                float a = Mathf.Min(ForgeCap, ForgePer * k * forged.Count);
                r.armourMult *= 1f + a;
                foreach (var key in forged) r.braced.Add(key);
                var e = Add(r, "forge", "Forge heart", SynergyTone.Race, $"{Pct(a)} armour",
                    $"Pyrothian (The Forge-Host): {forged.Count} reactor tile{(forged.Count == 1 ? "" : "s")} set against armour plate temper the hull: " +
                    $"+{ForgePer * k * 100f:0.#}% armour each (cap +{ForgeCap * 100f:0}%), and those reactors are braced (knocked out last, half the core-strike risk).\n" +
                    $"Race strength x{k:0.##} from Pyrothian civ techs.");
                e.groups.AddRange(groups);
            }
        }

        // ================= ! REACTOR EXPOSED (and the Cryithn's cold reactors) =================
        {
            float crit = 0f; int exposed = 0, cold = 0; var groups = new HashSet<int>();
            foreach (var p in reactorTiles)
            {
                if (!d.Exterior(p.x, p.y, p.z)) continue;
                var c = ShipComponents.Get(p.id);
                float w = 1f;
                if (race == Cryithn) { w = c != null && c.id == "pwr_cr_supercool" ? 0f : 0.5f; cold++; }
                if (PlatesAround(p) >= 2 || forged.Contains(K(p))) w *= 0.5f;
                if (w <= 0f) continue;
                exposed++; crit += CritPerExposedReactor * w; groups.Add(p.group);
                Mark(r, p, SynergyTone.Warning);
            }
            crit = Mathf.Min(CritReactorCap, crit);
            if (exposed > 0)
            {
                r.critChance += crit;
                var e = Add(r, "reactor_exposed", "Reactor exposed on the hull", SynergyTone.Warning, $"{crit * 100f:0.#}% core strikes",
                    $"{exposed} reactor tile{(exposed == 1 ? "" : "s")} touch open space. Each hit on the hull has a {crit * 100f:0.#}% chance to strike the core " +
                    $"for x{CritDamage:0.#} hull damage (+{CritPerExposedReactor * 100f:0}% per tile, cap {CritReactorCap * 100f:0}%; half for a reactor with two plates against it).\n" +
                    "Bury reactors inside the hull, or plate around them.");
                e.groups.AddRange(groups);
            }
            if (race == Cryithn && cold > 0)
                Add(r, "cold", "Cold reactors", SynergyTone.Race, "exposure halved",
                    "Cryithn (The Long Watch): their reactors run cold, so an exposed one is half the core-strike risk, and a Superconducting Core none at all.");
        }

        // ================= ! VOLATILE ORDNANCE =================
        {
            int contacts = 0; var groups = new HashSet<int>();
            foreach (var s in sysList)
            {
                if (!IsLauncher(s.c)) continue;
                foreach (var p in s.tiles)
                    for (int i = 0; i < 6; i++)
                    {
                        int nk = K(p, i);
                        var nc = CAt(nk);
                        if (nc == null || nc.kind != ComponentKind.Power) continue;
                        contacts++; groups.Add(s.group); groups.Add(at[nk].group);
                        Link(r, p, at[nk], SynergyTone.Warning);
                    }
            }
            if (contacts > 0)
            {
                float crit = Mathf.Min(CritVolatileCap, CritPerVolatile * contacts);
                r.critChance += crit;
                var e = Add(r, "volatile", "Volatile ordnance", SynergyTone.Warning, $"{crit * 100f:0.#}% core strikes",
                    $"Warheads stored beside a reactor: {contacts} launcher-reactor contact{(contacts == 1 ? "" : "s")} add {crit * 100f:0.#}% to the chance a hit sets off a secondary blast " +
                    $"(+{CritPerVolatile * 100f:0}% each, cap {CritVolatileCap * 100f:0}%). Keep launchers and reactors apart.");
                e.groups.AddRange(groups);
            }
        }

        // ================= ! BRIDGE EXPOSED =================
        {
            int n = 0; var groups = new HashSet<int>();
            foreach (var s in sysList)
            {
                if (s.c == null || s.c.control <= 0f) continue;
                foreach (var p in s.tiles) if (d.Exterior(p.x, p.y, p.z)) { n++; groups.Add(s.group); Mark(r, p, SynergyTone.Warning); }
            }
            if (n > 0)
            {
                float crit = Mathf.Min(CritBridgeCap, CritPerBridge * n);
                r.critChance += crit;
                var e = Add(r, "bridge", "Bridge exposed", SynergyTone.Warning, $"{crit * 100f:0.#}% core strikes",
                    $"{n} bridge / Control Room tile{(n == 1 ? "" : "s")} on the hull surface: hits can strike the crew stations ({crit * 100f:0.#}%, cap {CritBridgeCap * 100f:0}%). Bury the bridge.");
                e.groups.AddRange(groups);
            }
        }
        r.critChance = Mathf.Min(CritCap, r.critChance);

        // ================= ARMOUR BRACING =================
        {
            int n = 0; var groups = new HashSet<int>();
            foreach (var s in sysList)
            {
                if (!IsKeyBlock(s.c)) continue;
                foreach (var p in s.tiles)
                {
                    if (PlatesAround(p) < 2) continue;
                    if (r.braced.Add(K(p))) { n++; if (n <= 24) Mark(r, p, SynergyTone.Bonus); }
                    groups.Add(s.group);
                }
            }
            if (n > 0)
            {
                var e = Add(r, "braced", "Armour-braced blocks", SynergyTone.Bonus, $"{n} knocked out last",
                    $"{n} gun, reactor, shield, drive or bridge tile{(n == 1 ? " has" : "s have")} two or more armour plates against {(n == 1 ? "it" : "them")}. " +
                    "When the hull is hurt in battle, blocks are knocked out from the side being hit; braced blocks go last, after the plating and the rest.");
                e.groups.AddRange(groups);
            }
        }

        // ================= REACTOR FEED / SHIELD TAP / FIRE CONTROL (ShipLayout's, shown with links) =========
        if (lay != null)
        {
            int fed = 0; var fedGroups = new List<int>();
            int tapped = 0; var tapGroups = new List<int>();
            foreach (var s in sysList)
            {
                if (s.c == null) continue;
                bool gun = s.c.IsWeapon, shield = s.c.kind == ComponentKind.Shield;
                if (!gun && !shield) continue;
                if (!lay.feedOf.TryGetValue(s.group, out int feed) || feed <= 0) continue;
                foreach (var p in s.tiles)
                    for (int i = 0; i < 6; i++)
                    {
                        int nk = K(p, i);
                        var nc = CAt(nk);
                        if (nc != null && nc.kind == ComponentKind.Power && at[nk].group != p.group) Link(r, p, at[nk], SynergyTone.Bonus);
                    }
                if (gun && (s.c.family == WeaponFamily.Energy || s.c.family == WeaponFamily.Kinetic)) { fed++; fedGroups.Add(s.group); r.poweredGroups.Add(s.group); }
                if (shield) { tapped++; tapGroups.Add(s.group); }
            }
            if (fed > 0)
            {
                var e = Add(r, "feed", "Reactor feed", SynergyTone.Bonus, $"{fed} gun system{(fed == 1 ? "" : "s")} powered",
                    $"Guns touching a reactor: energy guns fire +{ShipLayout.FeedRatePerContact * 100f:0}% faster per contact (cap +{ShipLayout.FeedRateCap * 100f:0}%), " +
                    $"kinetic guns hit +{ShipLayout.FeedDamagePerContact * 100f:0}% harder per contact (cap +{ShipLayout.FeedDamageCap * 100f:0}%). Already in Damage/Day.");
                e.groups.AddRange(fedGroups);
            }
            if (tapped > 0 && lay.shieldTap > 0f)
            {
                r.shieldPowered = true;
                var e = Add(r, "tap", "Shield tap", SynergyTone.Bonus, $"{Pct(lay.shieldTap)} regen",
                    $"Shield emitters touching a reactor draw straight from it: +{ShipLayout.ShieldTapPerContact * 100f:0}% regen per contact (cap +{ShipLayout.ShieldTapCap * 100f:0}%).");
                e.groups.AddRange(tapGroups);
            }
            int fc = 0; var fcGroups = new List<int>();
            foreach (var s in sysList)
            {
                if (s.c == null || !s.c.IsWeapon || !lay.fireControl.Contains(s.group) || sensorTiles.Count == 0) continue;
                fc++; fcGroups.Add(s.group);
                ShipDesignPart best = null; int bd = int.MaxValue;
                foreach (var q in sensorTiles)
                {
                    int dd = Mathf.Abs(q.x - s.prim.x) + Mathf.Abs(q.y - s.prim.y) + Mathf.Abs(q.z - s.prim.z);
                    if (dd < bd) { bd = dd; best = q; }
                }
                if (best != null && bd > 1) Link(r, s.prim, best, SynergyTone.Bonus);
            }
            if (fc > 0)
            {
                var e = Add(r, "firecontrol", "Fire control", SynergyTone.Bonus, $"{fc} system{(fc == 1 ? "" : "s")} +{ShipLayout.FireControlTracking:0.##} tracking",
                    $"Weapon systems within {ShipLayout.FireControlReach} tiles (through the hull) of a sensor tile track +{ShipLayout.FireControlTracking:0.##} better.");
                e.groups.AddRange(fcGroups);
            }
        }

        // ================= TARGETING CLUSTER =================
        {
            int systemsHit = 0; float total = 0f; var groups = new List<int>();
            foreach (var s in sysList)
            {
                if (s.c == null || !s.c.IsWeapon) continue;
                var touching = new HashSet<int>();
                foreach (var p in s.tiles)
                    for (int i = 0; i < 6; i++)
                    {
                        int nk = K(p, i);
                        var nc = CAt(nk);
                        if (nc == null || nc.kind != ComponentKind.Sensor || nc.sensor <= 0f) continue;
                        if (touching.Add(nk)) Link(r, p, at[nk], SynergyTone.Bonus);
                    }
                if (touching.Count == 0) continue;
                float a = Mathf.Min(TargetingCap, TargetingPer * touching.Count);
                r.W(s.group).accuracy += a;
                systemsHit++; total += a; groups.Add(s.group);
                foreach (var key in touching) if (at.TryGetValue(key, out var sp)) groups.Add(sp.group);
            }
            if (systemsHit > 0)
            {
                var e = Add(r, "targeting", "Targeting cluster", SynergyTone.Bonus, $"{Pct(total / systemsHit)} accuracy · {systemsHit} system{(systemsHit == 1 ? "" : "s")}",
                    $"A sensor tile touching a weapon system feeds it a firing solution: +{TargetingPer * 100f:0}% accuracy per sensor tile (cap +{TargetingCap * 100f:0}% per system).");
                e.groups.AddRange(groups);
            }
        }

        // ================= CLEAR VIEW / ! BURIED SENSOR =================
        {
            float clear = 0f, buried = 0f; var cg = new List<int>(); var bg = new List<int>();
            foreach (var s in sysList)
            {
                if (s.c == null || s.c.kind != ComponentKind.Sensor || s.c.sensor <= 0f) continue;
                float v = s.c.sensor * s.tiles.Count;
                bool open = false;
                foreach (var p in s.tiles) if (d.Exterior(p.x, p.y, p.z)) { open = true; break; }
                if (open) { clear += v; cg.Add(s.group); }
                else { buried += v; bg.Add(s.group); Mark(r, s.prim, SynergyTone.Warning); }
            }
            if (clear > 0f)
            {
                r.sensorAdd += ClearView * clear;
                var e = Add(r, "clearview", "Clear view", SynergyTone.Bonus, $"+{ClearView * clear:0} sensor",
                    $"Sensors with a tile on open space see unobstructed: +{ClearView * 100f:0}% of their range.");
                e.groups.AddRange(cg);
            }
            if (buried > 0f)
            {
                r.sensorAdd -= BuriedSensor * buried;
                var e = Add(r, "buried", "Buried sensor", SynergyTone.Warning, $"-{BuriedSensor * buried:0} sensor",
                    $"Sensors with no tile on open space look through the hull: -{BuriedSensor * 100f:0}% of their range. Move them to the surface.");
                e.groups.AddRange(bg);
            }
        }

        // ================= SHIELD LATTICE vs SHIELD FOCUS =================
        var shields = new List<Sys>();
        foreach (var s in sysList) if (s.c != null && s.c.kind == ComponentKind.Shield) shields.Add(s);
        if (shields.Count >= 2)
        {
            float far = 0f;
            for (int i = 0; i < shields.Count; i++)
                for (int j = i + 1; j < shields.Count; j++) far = Mathf.Max(far, Vector3.Distance(shields[i].centre, shields[j].centre));
            if (far >= 0.5f * span)
            {
                float b = Mathf.Min(LatticeCap, LatticePer * (shields.Count - 1));
                r.shieldMult *= 1f + b;
                r.shieldNetwork = true;
                var sorted = new List<Sys>(shields);
                sorted.Sort((a, c) => a.centre.x.CompareTo(c.centre.x));
                for (int i = 1; i < sorted.Count; i++) Link(r, sorted[i - 1].prim, sorted[i].prim, SynergyTone.Bonus);
                var e = Add(r, "lattice", "Shield lattice", SynergyTone.Bonus, $"{Pct(b)} shield capacity",
                    $"{shields.Count} shield systems spread across the hull cover it evenly: +{LatticePer * 100f:0}% capacity per system past the first (cap +{LatticeCap * 100f:0}%).\n" +
                    "Coverage vs strength: a single big shield bank instead recharges faster (Shield focus).");
                foreach (var s in shields) e.groups.Add(s.group);
            }
        }
        if (!r.shieldNetwork && shields.Count > 0)
        {
            Sys big = null;
            foreach (var s in shields) if (big == null || s.tiles.Count > big.tiles.Count) big = s;
            if (big != null && big.tiles.Count >= 3)
            {
                float b = Mathf.Min(FocusCap, FocusPer * (big.tiles.Count - 2));
                r.shieldRegenMult *= 1f + b;
                Mark(r, big.prim, SynergyTone.Bonus);
                var e = Add(r, "focus", "Shield focus", SynergyTone.Bonus, $"{Pct(b)} shield regen",
                    $"One concentrated {big.tiles.Count}-tile shield bank recharges faster: +{FocusPer * 100f:0}% regen per tile past two (cap +{FocusCap * 100f:0}%).\n" +
                    "Coverage vs strength: shield systems spread over half the hull instead give more capacity (Shield lattice).");
                e.groups.Add(big.group);
            }
        }

        // ================= BALANCED DRIVES / MANOEUVRING JETS =================
        var drives = new List<Sys>();
        foreach (var s in sysList) if (s.c != null && s.c.kind == ComponentKind.Thruster && s.exposed) drives.Add(s);
        {
            Sys port = null, stbd = null;
            int axial = 0;
            foreach (var s in drives)
            {
                bool pushes = false;
                foreach (var p in s.tiles) if (ShipPieces.AxialThrust(p.rot) > 0f) { pushes = true; break; }
                if (!pushes || s.c.thrust <= 0f) continue;
                axial++;
                float off = s.centre.y - cy, offZ = s.centre.z - cz;
                float side = Mathf.Abs(off) >= Mathf.Abs(offZ) ? off : offZ;
                if (side < -0.25f && (port == null || s.centre.y < port.centre.y)) port = s;
                if (side > 0.25f && (stbd == null || s.centre.y > stbd.centre.y)) stbd = s;
            }
            bool centred = lay == null || lay.thrustOffset <= 0.25f;
            if (axial >= 2 && port != null && stbd != null && centred)
            {
                r.evasionMult *= 1f + BalancedDrives;
                Link(r, port.prim, stbd.prim, SynergyTone.Bonus);
                var e = Add(r, "balanced", "Balanced drives", SynergyTone.Bonus, $"{Pct(BalancedDrives)} evasion",
                    $"{axial} main drives either side of the keel with the thrust line centred: the hull jinks cleanly either way. +{BalancedDrives * 100f:0}% evasion.");
                foreach (var s in drives) e.groups.Add(s.group);
            }

            int jets = 0; var jg = new List<int>();
            foreach (var s in drives)
            {
                bool lateral = false;
                foreach (var p in s.tiles) if (ShipPieces.LateralDrive(p.rot)) { lateral = true; break; }
                if (!lateral) continue;
                float xc = s.centre.x - 0.5f;
                if (length >= 4f && (xc <= x0 + 0.25f * length || xc >= x1 - 0.25f * length)) { jets++; jg.Add(s.group); Mark(r, s.prim, SynergyTone.Bonus); }
            }
            if (jets > 0)
            {
                float t = Mathf.Min(ManoeuvreCap, ManoeuvrePer * jets);
                r.turnMult *= 1f + t;
                var e = Add(r, "jets", "Manoeuvring jets", SynergyTone.Bonus, $"{Pct(t)} turn rate",
                    $"{jets} sideways or vertical drive{(jets == 1 ? "" : "s")} at the bow or stern quarter: the longest lever arm turns the hull fastest. " +
                    $"+{ManoeuvrePer * 100f:0}% turn rate each (cap +{ManoeuvreCap * 100f:0}%).");
                e.groups.AddRange(jg);
            }
        }

        // ================= ORDNANCE STORE / FLIGHT-DECK SUPPORT =================
        {
            int store = 0, deck = 0; var sg = new HashSet<int>(); var dg = new HashSet<int>();
            foreach (var s in sysList)
            {
                bool launcher = IsLauncher(s.c), hangar = IsHangar(s.c);
                if (!launcher && !hangar) continue;
                foreach (var p in s.tiles)
                    for (int i = 0; i < 6; i++)
                    {
                        int nk = K(p, i);
                        var nc = CAt(nk);
                        if (nc == null || at[nk].group == p.group) continue;
                        if (launcher && nc.cargo > 0f) { store++; sg.Add(s.group); sg.Add(at[nk].group); Link(r, p, at[nk], SynergyTone.Bonus); }
                        if (hangar && nc.labor > 0f) { deck++; dg.Add(s.group); dg.Add(at[nk].group); Link(r, p, at[nk], SynergyTone.Bonus); }
                    }
            }
            if (store > 0)
            {
                float m = Mathf.Min(StoreCap, StorePer * store);
                r.magazineMult *= 1f + m;
                var e = Add(r, "store", "Ordnance store", SynergyTone.Bonus, $"{Pct(m)} magazine",
                    $"Cargo holds against missile and torpedo launchers serve as their magazine: +{StorePer * 100f:0}% rounds carried per contact (cap +{StoreCap * 100f:0}%).");
                e.groups.AddRange(sg);
            }
            if (deck > 0)
            {
                float m = Mathf.Min(DeckCap, DeckPer * deck);
                r.regrowMult *= 1f + m;
                var e = Add(r, "deck", "Flight-deck support", SynergyTone.Bonus, $"{Pct(m)} strike-craft re-grow",
                    $"A Construction or Factory Bay beside a hangar rebuilds lost strike craft: +{DeckPer * 100f:0}% re-arm speed per contact (cap +{DeckCap * 100f:0}%).");
                e.groups.AddRange(dg);
            }
        }

        // ================= SPINAL MOUNTS =================
        foreach (var s in sysList)
        {
            if (s.c == null || !s.c.spinal || !s.c.IsWeapon || s.c.family == WeaponFamily.PlanetBuster) continue;
            var p = s.prim;
            float off = Mathf.Sqrt((p.y + 0.5f - cy) * (p.y + 0.5f - cy) + (p.z - cz) * (p.z - cz));
            if (off <= 0.75f)
            {
                r.W(s.group).damage += SpinalKeel;
                Mark(r, p, SynergyTone.Bonus);
                Add(r, "keel", "Keel-aligned spinal", SynergyTone.Bonus, $"{Pct(SpinalKeel)} damage",
                    $"The {s.c.name} runs down the centre of mass: the whole hull takes the recoil. +{SpinalKeel * 100f:0}% damage.").groups.Add(s.group);
            }
            else if (off > 2f)
            {
                r.W(s.group).accuracy -= SpinalOffKeel;
                Mark(r, p, SynergyTone.Warning);
                Add(r, "offkeel", "Spinal off the keel", SynergyTone.Warning, $"-{SpinalOffKeel * 100f:0}% accuracy",
                    $"The {s.c.name} sits {off:0.#} tiles off the centre of mass: every shot yaws the hull. -{SpinalOffKeel * 100f:0}% accuracy. Move it onto the keel line.").groups.Add(s.group);
            }
            var near = new List<ShipDesignPart>();
            foreach (var q in reactorTiles)
                if (Mathf.Abs(q.x - p.x) + Mathf.Abs(q.y - p.y) + Mathf.Abs(q.z - p.z) <= 3) near.Add(q);
            if (near.Count >= 2)
            {
                r.W(s.group).rate += SpinalCharge;
                r.poweredGroups.Add(s.group);
                for (int i = 0; i < near.Count && i < 3; i++) Link(r, p, near[i], SynergyTone.Bonus);
                Add(r, "charged", "Charged spinal", SynergyTone.Bonus, $"{Pct(SpinalCharge)} fire rate",
                    $"{near.Count} reactor tiles within 3 tiles of the {s.c.name} charge it directly: +{SpinalCharge * 100f:0}% fire rate.").groups.Add(s.group);
            }
        }

        // ================= BRACED MOUNT (heavy fixed guns) =================
        {
            int n = 0; var groups = new List<int>();
            foreach (var s in sysList)
            {
                if (s.c == null || !s.c.IsWeapon || !s.c.heavyMount) continue;
                int brace = 0; ShipDesignPart first = null, other = null;
                foreach (var p in s.tiles)
                    for (int i = 0; i < 6; i++)
                    {
                        int nk = K(p, i);
                        var nc = CAt(nk);
                        if (nc == null || at[nk].group == p.group) continue;
                        if (IsPlate(nc) || nc.structure) { brace++; if (first == null) { first = p; other = at[nk]; } }
                    }
                if (brace < 2) continue;
                r.W(s.group).accuracy += BracedMount;
                n++; groups.Add(s.group);
                Link(r, first, other, SynergyTone.Bonus);
            }
            if (n > 0)
            {
                var e = Add(r, "mount", "Braced mount", SynergyTone.Bonus, $"{Pct(BracedMount)} accuracy · {n} gun{(n == 1 ? "" : "s")}",
                    $"Heavy fixed guns (railguns, bombardment batteries) set into plating or structural spines shake less: +{BracedMount * 100f:0}% accuracy.");
                e.groups.AddRange(groups);
            }
        }

        // =================================== RACE RULES ===================================
        string rn = race >= 0 ? ShipComponents.RaceAdjective(race) : "";
        string rk = $"\nRace strength x{k:0.##} (+{RaceTechStep * 100f:0}% per {rn} civ tech researched, at most x{1f + RaceTechCap:0.##}).";
        if (race == Terrans)
        {
            // STANDARD PATTERN: mirror symmetry across the keel (the bounding box's centre line).
            int match = 0;
            foreach (var p in at.Values)
            {
                int my = y0 + y1 - p.y;
                if (at.TryGetValue(ShipDesign.CellKey(p.x, my, p.z), out var q) && q.id == p.id) match++;
            }
            float sym = (float)match / at.Count;
            if (at.Count >= 6 && sym >= 0.9f)
            {
                foreach (var s in sysList) if (s.c != null && s.c.IsWeapon) r.W(s.group).accuracy += PatternAcc * k;
                r.evasionMult *= 1f + PatternEvasion * k;
                Add(r, "pattern", "Standard pattern", SynergyTone.Race, $"{Pct(PatternAcc * k)} accuracy, {Pct(PatternEvasion * k)} evasion",
                    $"Terran (Combined Arms): the hull is {sym * 100f:0}% mirror-symmetric across the keel. A by-the-book layout trims cleanly and its crews drill on it: " +
                    $"+{PatternAcc * k * 100f:0.#}% accuracy on every gun, +{PatternEvasion * k * 100f:0.#}% evasion (needs 90% symmetry)." + rk);
            }
            // REDUNDANT POWER: two reactor systems 3+ tiles apart.
            Sys ra = null, rb = null; float far = 0f;
            for (int i = 0; i < sysList.Count; i++)
            {
                if (sysList[i].c == null || sysList[i].c.kind != ComponentKind.Power) continue;
                for (int j = i + 1; j < sysList.Count; j++)
                {
                    if (sysList[j].c == null || sysList[j].c.kind != ComponentKind.Power) continue;
                    float dd = Vector3.Distance(sysList[i].centre, sysList[j].centre);
                    if (dd > far) { far = dd; ra = sysList[i]; rb = sysList[j]; }
                }
            }
            if (ra != null && far >= 3f)
            {
                r.capacitorMult *= 1f + RedundantCapacitor * k;
                Link(r, ra.prim, rb.prim, SynergyTone.Race);
                var e = Add(r, "redundant", "Redundant power", SynergyTone.Race, $"{Pct(RedundantCapacitor * k)} capacitor",
                    $"Terran (Combined Arms): two reactor groups {far:0.#} tiles apart, cross-connected — one hit can't black out the ship. +{RedundantCapacitor * k * 100f:0.#}% capacitor (energy weapon charge)." + rk);
                e.groups.Add(ra.group); e.groups.Add(rb.group);
            }
        }
        else if (race == Aquarii)
        {
            // BROOD CLUSTER: hangars and bays joined (face contact between systems) into one cluster.
            var members = new List<Sys>();
            foreach (var s in sysList) if (s.c != null && (IsHangar(s.c) || s.c.kind == ComponentKind.Bay)) members.Add(s);
            if (members.Count >= 2)
            {
                var parent = new Dictionary<int, int>();
                foreach (var s in members) parent[s.group] = s.group;
                int Find(int g) { while (parent[g] != g) { parent[g] = parent[parent[g]]; g = parent[g]; } return g; }
                foreach (var s in members)
                    foreach (var p in s.tiles)
                        for (int i = 0; i < 6; i++)
                        {
                            int nk = K(p, i);
                            if (!at.TryGetValue(nk, out var q) || q.group == s.group || !parent.ContainsKey(q.group)) continue;
                            int a = Find(s.group), b = Find(q.group);
                            if (a != b) { parent[a] = b; Link(r, p, q, SynergyTone.Race); }
                        }
                var size = new Dictionary<int, int>(); var hasHangar = new HashSet<int>();
                foreach (var s in members)
                {
                    int root = Find(s.group);
                    size[root] = (size.TryGetValue(root, out int z) ? z : 0) + 1;
                    if (IsHangar(s.c)) hasHangar.Add(root);
                }
                int extra = 0;
                foreach (var kv in size) if (kv.Value >= 2 && hasHangar.Contains(kv.Key)) extra += kv.Value - 1;
                if (extra > 0)
                {
                    float m = Mathf.Min(BroodCap, BroodPer * k * extra);
                    r.regrowMult *= 1f + m;
                    r.hangarNetwork = true;
                    var e = Add(r, "brood", "Brood cluster", SynergyTone.Race, $"{Pct(m)} strike-craft re-grow",
                        $"Aquarii (The Shoal): hangars and bays grown together into one brood: strike craft re-grown +{BroodPer * k * 100f:0.#}% faster per extra joined system (cap +{BroodCap * 100f:0}%)." + rk);
                    foreach (var s in members) if (size.TryGetValue(Find(s.group), out int z2) && z2 >= 2) e.groups.Add(s.group);
                }
            }
            // LIVING TISSUE: bio blocks of different systems touching.
            int pairs = 0; var tg = new HashSet<int>();
            foreach (var s in sysList)
            {
                if (!IsBio(s.c)) continue;
                foreach (var p in s.tiles)
                    for (int i = 0; i < 6; i += 2)   // +x, +y, +z only: each pair counted once
                    {
                        int nk = K(p, i);
                        if (!at.TryGetValue(nk, out var q) || q.group == p.group || !IsBio(CAt(nk))) continue;
                        pairs++; tg.Add(p.group); tg.Add(q.group); Link(r, p, q, SynergyTone.Race);
                    }
            }
            if (pairs > 0)
            {
                float m = Mathf.Min(TissueCap, TissuePer * k * pairs);
                r.selfRepairAdd += m;
                var e = Add(r, "tissue", "Living tissue", SynergyTone.Race, $"+{m * 100f:0.##}%/day self-repair",
                    $"Aquarii (The Shoal): living blocks that touch knit into one tissue and heal each other: +{TissuePer * k * 100f:0.##}% hull a day per contact out of combat (cap +{TissueCap * 100f:0}%)." + rk);
                e.groups.AddRange(tg);
            }
            // SHOAL DARTING: a small hull with two or more drive systems.
            if (d.WeightedSize <= 6f && drives.Count >= 2)
            {
                r.evasionMult *= 1f + ShoalEvasion * k;
                var e = Add(r, "shoal", "Shoal darting", SynergyTone.Race, $"{Pct(ShoalEvasion * k)} evasion",
                    $"Aquarii (The Shoal): a small hull with {drives.Count} drive systems darts like a fish in a shoal: +{ShoalEvasion * k * 100f:0.#}% evasion." + rk);
                foreach (var s in drives) e.groups.Add(s.group);
            }
        }
        else if (race == Pyrothians)
        {
            // HEAT VENTS: an exposed energy gun touching a reactor.
            int n = 0; var groups = new List<int>();
            foreach (var s in sysList)
            {
                if (s.c == null || !s.c.IsWeapon || s.c.family != WeaponFamily.Energy || !s.exposed) continue;
                ShipDesignPart a = null, b = null;
                foreach (var p in s.tiles)
                {
                    for (int i = 0; i < 6 && a == null; i++)
                    {
                        int nk = K(p, i);
                        var nc = CAt(nk);
                        if (nc != null && nc.kind == ComponentKind.Power) { a = p; b = at[nk]; }
                    }
                    if (a != null) break;
                }
                if (a == null) continue;
                r.W(s.group).damage += VentDamage * k;
                r.poweredGroups.Add(s.group);
                Link(r, a, b, SynergyTone.Race);
                n++; groups.Add(s.group);
            }
            if (n > 0)
            {
                var e = Add(r, "vents", "Heat vents", SynergyTone.Race, $"{Pct(VentDamage * k)} damage · {n} gun{(n == 1 ? "" : "s")}",
                    $"Pyrothian (The Forge-Host): an energy gun on the hull and against a reactor vents the core's heat through its barrel: +{VentDamage * k * 100f:0.#}% damage." + rk);
                e.groups.AddRange(groups);
            }
            // (Forge heart ran first, above: it braces reactors before the exposure rule reads them.)
        }
        else if (race == Cryithn)
        {
            // LONG GUN LINE: a long gun with a sensor tile in a straight, solid line of hull (row or column).
            int n = 0; var groups = new List<int>();
            foreach (var s in sysList)
            {
                if (s.c == null || !s.c.IsWeapon || s.c.range < 45f || sensorTiles.Count == 0) continue;
                ShipDesignPart hitA = null, hitB = null;
                foreach (var p in s.tiles)
                {
                    foreach (var q in sensorTiles)
                    {
                        if (q.z != p.z || (q.x != p.x && q.y != p.y)) continue;
                        int dist = Mathf.Abs(q.x - p.x) + Mathf.Abs(q.y - p.y);
                        if (dist < 1 || dist > 6) continue;
                        bool solid = true;
                        int sx = System.Math.Sign(q.x - p.x), sy = System.Math.Sign(q.y - p.y);
                        for (int st = 1; st < dist && solid; st++)
                            if (!at.ContainsKey(ShipDesign.CellKey(p.x + sx * st, p.y + sy * st, p.z))) solid = false;
                        if (solid) { hitA = p; hitB = q; break; }
                    }
                    if (hitA != null) break;
                }
                if (hitA == null) continue;
                var w = r.W(s.group);
                w.range += GunLineRange * k; w.accuracy += GunLineAcc * k;
                Link(r, hitA, hitB, SynergyTone.Race);
                n++; groups.Add(s.group); groups.Add(hitB.group);
            }
            if (n > 0)
            {
                var e = Add(r, "gunline", "Long gun line", SynergyTone.Race, $"{Pct(GunLineRange * k)} range, {Pct(GunLineAcc * k)} accuracy · {n} gun{(n == 1 ? "" : "s")}",
                    $"Cryithn (The Long Watch): a long gun (base range 45+) laid in a straight, solid line of hull with a sensor within 6 tiles: " +
                    $"the sightline is the barrel. +{GunLineRange * k * 100f:0.#}% range, +{GunLineAcc * k * 100f:0.#}% accuracy." + rk);
                e.groups.AddRange(groups);
            }
            // LENS TRIANGULATION: two sensor systems far apart.
            Sys sa = null, sb = null; float far = 0f; float totalSensor = 0f;
            for (int i = 0; i < sysList.Count; i++)
            {
                var a = sysList[i];
                if (a.c == null || a.c.kind != ComponentKind.Sensor || a.c.sensor <= 0f) continue;
                totalSensor += a.c.sensor * a.tiles.Count;
                for (int j = i + 1; j < sysList.Count; j++)
                {
                    var b = sysList[j];
                    if (b.c == null || b.c.kind != ComponentKind.Sensor || b.c.sensor <= 0f) continue;
                    float dd = Vector3.Distance(a.prim != null ? new Vector3(a.prim.x, a.prim.y, a.prim.z) : a.centre, b.prim != null ? new Vector3(b.prim.x, b.prim.y, b.prim.z) : b.centre);
                    if (dd > far) { far = dd; sa = a; sb = b; }
                }
            }
            if (sa != null && far >= 0.6f * span)
            {
                r.sensorAdd += LensSensor * k * totalSensor;
                Link(r, sa.prim, sb.prim, SynergyTone.Race);
                var e = Add(r, "lens", "Lens triangulation", SynergyTone.Race, $"+{LensSensor * k * totalSensor:0} sensor",
                    $"Cryithn (The Long Watch): two sensor systems {far:0.#} tiles apart (60%+ of the hull) triangulate: +{LensSensor * k * 100f:0.#}% sensor range." + rk);
                e.groups.Add(sa.group); e.groups.Add(sb.group);
            }
        }
        else if (race == Sylvans)
        {
            // ROOT NETWORK: shield systems joined through continuous armour / frame / structure.
            if (shields.Count >= 2)
            {
                var comp = new Dictionary<int, int>();
                int next = 0;
                foreach (var s in shields)
                    foreach (var start in s.tiles)
                    {
                        int sk = K(start);
                        if (comp.ContainsKey(sk)) continue;
                        int id = next++;
                        var q = new Queue<ShipDesignPart>();
                        comp[sk] = id; q.Enqueue(start);
                        while (q.Count > 0)
                        {
                            var p = q.Dequeue();
                            for (int i = 0; i < 6; i++)
                            {
                                int nk = K(p, i);
                                if (comp.ContainsKey(nk) || !at.TryGetValue(nk, out var n2)) continue;
                                var nc = CAt(nk);
                                if (nc == null || (nc.kind != ComponentKind.Shield && !IsStructureClass(nc))) continue;
                                comp[nk] = id; q.Enqueue(n2);
                            }
                        }
                    }
                var byComp = new Dictionary<int, List<Sys>>();
                foreach (var s in shields)
                {
                    int id = comp[K(s.prim)];
                    if (!byComp.TryGetValue(id, out var l)) { l = new List<Sys>(); byComp[id] = l; }
                    l.Add(s);
                }
                int linked = 0; var lg = new List<int>();
                foreach (var l in byComp.Values)
                {
                    if (l.Count < 2) continue;
                    linked += l.Count - 1;
                    for (int i = 1; i < l.Count; i++) Link(r, l[i - 1].prim, l[i].prim, SynergyTone.Race);
                    foreach (var s in l) lg.Add(s.group);
                }
                if (linked > 0)
                {
                    float b = Mathf.Min(RootCap, RootPer * k * linked);
                    r.shieldMult *= 1f + b;
                    r.shieldRegenMult *= 1f + RootRegen * k;
                    r.shieldNetwork = true;
                    var e = Add(r, "roots", "Root network", SynergyTone.Race, $"{Pct(b)} capacity, {Pct(RootRegen * k)} regen",
                        $"Sylvan (The Rooted Grove): shield emitters joined through unbroken armour, frame and structure share one root system: " +
                        $"+{RootPer * k * 100f:0.#}% capacity per extra linked emitter (cap +{RootCap * 100f:0}%) and +{RootRegen * k * 100f:0.#}% regen." + rk);
                    e.groups.AddRange(lg);
                }
            }
            // HEARTWOOD: most of the armour-class tiles are one connected growth.
            var armour = new List<ShipDesignPart>();
            bool bark = false;
            foreach (var s in sysList)
                if (IsStructureClass(s.c)) { armour.AddRange(s.tiles); if (s.c.id == "arm_sy_bark") bark = true; }
            if (armour.Count >= 6)
            {
                var seen = new HashSet<int>(); int best = 0;
                foreach (var start in armour)
                {
                    if (seen.Contains(K(start))) continue;
                    int n = 0; var q = new Queue<ShipDesignPart>();
                    seen.Add(K(start)); q.Enqueue(start);
                    while (q.Count > 0)
                    {
                        var p = q.Dequeue(); n++;
                        for (int i = 0; i < 6; i++)
                        {
                            int nk = K(p, i);
                            if (seen.Contains(nk) || !at.TryGetValue(nk, out var n2) || !IsStructureClass(CAt(nk))) continue;
                            seen.Add(nk); q.Enqueue(n2);
                        }
                    }
                    best = Mathf.Max(best, n);
                }
                if (best >= 6 && best >= 0.6f * armour.Count)
                {
                    float m = Heartwood * k * (bark ? 1.5f : 1f);
                    r.selfRepairAdd += m;
                    Add(r, "heartwood", "Heartwood", SynergyTone.Race, $"+{m * 100f:0.##}%/day self-repair",
                        $"Sylvan (The Rooted Grove): {best} of {armour.Count} armour and frame tiles grow as one connected body, so the hull heals as a whole: " +
                        $"+{Heartwood * k * 100f:0.##}% hull a day out of combat{(bark ? ", x1.5 with Grown Hull Plating aboard" : " (x1.5 with Grown Hull Plating)")}." + rk);
                }
            }
        }

        Finish(r);
        return r;
    }

    /// Ship-wide caps, then the catalogue stand-in numbers.
    static void Finish(SynergyReport r)
    {
        r.shieldMult = Mathf.Clamp(r.shieldMult, 1f, ShieldCap);
        r.shieldRegenMult = Mathf.Clamp(r.shieldRegenMult, 1f, RegenCap);
        r.evasionMult = Mathf.Clamp(r.evasionMult, 1f, EvasionCap);
        r.turnMult = Mathf.Clamp(r.turnMult, 1f, TurnCap);
        r.armourMult = Mathf.Clamp(r.armourMult, 1f, ArmourCap);
        r.magazineMult = Mathf.Clamp(r.magazineMult, 1f, MagazineCap);
        r.regrowMult = Mathf.Clamp(r.regrowMult, 1f, RegrowCap);
        r.capacitorMult = Mathf.Clamp(r.capacitorMult, 1f, CapacitorCap);
        r.selfRepairAdd = Mathf.Clamp(r.selfRepairAdd, 0f, SelfRepairCap);
        r.critChance = Mathf.Clamp(r.critChance, 0f, CritCap);

        // Catalogue stand-in: the mean weapon synergy over every gun system (unsynergised ones count x1).
        if (r.weaponSystems > 0)
        {
            float sum = 0f;
            foreach (var w in r.weapons.Values)
                sum += (1f + Mathf.Clamp(w.damage, -WeaponCapDamage, WeaponCapDamage)) * (1f + Mathf.Clamp(w.rate, -WeaponCapRate, WeaponCapRate))
                     * (1f + Mathf.Clamp(w.accuracy, -WeaponCapAccuracy, WeaponCapAccuracy));
            sum += Mathf.Max(0, r.weaponSystems - r.weapons.Count);
            r.standInAttack = Mathf.Clamp(sum / r.weaponSystems, 0.9f, StandInAttackCap);
        }
        r.standInDefence = Mathf.Clamp(1f + 0.5f * (r.shieldMult - 1f) + (r.armourMult - 1f) + 0.5f * (r.evasionMult - 1f), 1f, StandInDefenceCap);
    }

    // ============================================================================================
    // RUN TIME — every reader other systems call. Designs read their own stats' report; catalogue ships
    // their race's standard design's (the stand-in). Cheap: a field read, or a dictionary lookup.
    // ============================================================================================

    sealed class Standard { public ShipDesign design; public List<List<ShipDesignPart>> systems; public ShipLayout.Facts lay; }
    sealed class StandIn { public int ver; public SynergyReport rep; }

    static readonly Dictionary<long, Standard> standards = new Dictionary<long, Standard>();   // (race, class) -> design
    static readonly Dictionary<long, StandIn> standIns = new Dictionary<long, StandIn>();     // (faction, class) -> report
    static readonly Dictionary<UnitType, HullBalance> hullOf = new Dictionary<UnitType, HullBalance>();

    /// Drop every cached stand-in (a new game; TechHooks.Reset).
    public static void ResetCaches() { standards.Clear(); standIns.Clear(); hullOf.Clear(); }

    /// The synergy report a ship fights with: its design's, or its race's standard design's (catalogue).
    public static SynergyReport For(Unit u)
    {
        if (u == null) return SynergyReport.Empty;
        if (u.FromDesign)
        {
            var st = u.BuiltStats;
            return st != null && st.synergy != null ? st.synergy : SynergyReport.Empty;
        }
        return StandInFor(u);
    }

    /// Build a catalogue ship's stand-in now (RivalFleets, when it lays a ship down), so the first shot of a
    /// battle never pays for generating the race's standard design.
    public static void Warm(Unit u) { if (u != null && !u.FromDesign) StandInFor(u); }

    static HullBalance HullFor(UnitType t)
    {
        if (hullOf.TryGetValue(t, out var h)) return h;
        h = null;
        string name = t.ToString();
        var all = DesignBalance.Current != null ? DesignBalance.Current.hulls : null;
        if (all != null) foreach (var hb in all) if (hb != null && hb.modelType == name) { h = hb; break; }
        hullOf[t] = h;
        return h;
    }

    static SynergyReport StandInFor(Unit u)
    {
        var info = u.Info;
        var f = u.owner;
        // Warships only: a catalogue scout, colony ship or freighter has no race battle layout worth generating.
        if (info == null || info.isStation || info.attack <= 0 || f == null) return SynergyReport.Empty;
        bool player = f.relation == FactionRelation.Player;
        if (!player && FactionAI.ProfileFor(f) == null) return SynergyReport.Empty;   // derelicts, monsters: nobody's layout
        long key = ((long)f.id << 20) ^ (long)(int)u.type;
        int ver = TechHooks.Version;
        if (standIns.TryGetValue(key, out var hit) && hit.ver == ver) return hit.rep;

        var rep = SynergyReport.Empty;
        int race = ShipComponents.SpeciesIndexOf(f);
        var std = StandardFor(race, u.type, f);
        if (std != null)
        {
            try { rep = Evaluate(std.design, std.systems, player ? null : f, std.lay); }
            catch (System.Exception e) { Debug.LogWarning($"[ShipSynergy] stand-in for {u.type}: {e.Message}"); rep = SynergyReport.Empty; }
        }
        standIns[key] = new StandIn { ver = ver, rep = rep };
        return rep;
    }

    static Standard StandardFor(int race, UnitType type, Faction f)
    {
        long key = ((long)(race + 1) << 20) ^ (long)(int)type;
        if (standards.TryGetValue(key, out var s)) return s;
        s = null;
        var h = HullFor(type);
        if (h != null)
        {
            ShipDesign d = null;
            try
            {
                d = RaceDesigns.Generate(h, null, f.relation == FactionRelation.Player ? null : f);
                if (d == null) d = ShipDesignLibrary.Generate(h, null);
            }
            catch (System.Exception e) { Debug.LogWarning($"[ShipSynergy] standard {h.id} for race {race}: {e.Message}"); d = null; }
            if (d != null && d.parts.Count > 0)
            {
                var systems = d.Systems();
                s = new Standard { design = d, systems = systems, lay = ShipLayout.Analyse(d, systems) };
            }
        }
        standards[key] = s;   // a miss is cached too: never retried every hit
        return s;
    }

    /// x on a hit's raw damage (CombatManager.ResolveHit): a CATALOGUE shooter's weapon synergies and a
    /// catalogue target's defence synergies (a design has both in its own stats already).
    public static float HitMult(Unit shooter, Unit target)
    {
        float m = 1f;
        if (shooter != null && !shooter.FromDesign) m *= StandInFor(shooter).standInAttack;
        if (target != null && !target.FromDesign) m /= Mathf.Max(0.5f, StandInFor(target).standInDefence);
        return m;
    }

    /// x on the hull damage a hit deals after armour: CritDamage when it strikes an exposed core, an
    /// ordnance store or the bridge (the report's critChance), else 1.
    public static float CritMult(Unit target)
    {
        if (target == null) return 1f;
        float p = For(target).critChance;
        if (p <= 0f) return 1f;
        return Random.value < p ? CritDamage : 1f;
    }

    /// x on a hull's magazine (Magazines.MagazineScale): Ordnance store.
    public static float MagazineMult(Unit u) => For(u).magazineMult;

    /// x on a hull's capacitor (Magazines.CapacitorMax): Redundant power.
    public static float CapacitorMult(Unit u) => For(u).capacitorMult;

    /// Per tile of `d` (the ship's BuiltDesign): is it braced (knocked out last)? Null when nothing is.
    public static bool[] BracedMask(Unit u, ShipDesign d)
    {
        if (u == null || d == null || !u.FromDesign) return null;
        var rep = For(u);
        if (rep.braced.Count == 0) return null;
        var m = new bool[d.parts.Count];
        bool any = false;
        for (int i = 0; i < d.parts.Count; i++)
        {
            var p = d.parts[i];
            if (rep.braced.Contains(ShipDesign.CellKey(p.x, p.y, p.z))) { m[i] = true; any = true; }
        }
        return any ? m : null;
    }
}

// 2026-12-14 synergy: the report rides on the stats (filled by ShipDesignStats.Of).
public partial class ShipDesignStats
{
    /// What ShipSynergy found on this design (never null; SynergyReport.Empty when there is nothing).
    public SynergyReport synergy = SynergyReport.Empty;
}
