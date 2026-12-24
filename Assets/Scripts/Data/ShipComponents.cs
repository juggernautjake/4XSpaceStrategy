using System.Collections.Generic;

// ============================================================================================
// SHIP COMPONENTS (2026-12-08 outline §6 + §8)
//
// What a design is built from. Each occupies ONE cell of the hull grid. Numbers are per component and
// are deliberately plain: the designer's stats panel (ShipDesignStats) is what turns them into a ship,
// with hull, role, clustering, power and research applied on top.
//
// Units: damage per shot; fireRate shots per DAY (one second of game time is a day); accuracy 0..1
// before evasion; tracking 0..1 (how much of a target's evasion it cancels); range in map units;
// power > 0 draws, power < 0 generates; supply is running upkeep per day; thrust adds speed.
//
// Families follow the outline. Energy: very high accuracy, never 100%. Kinetic: lower accuracy, cut by
// the target's full evasion. Explosive: middling, tracking cancels evasion. Hangar: carriers and capital
// hulls only. PlanetBuster: the only thing that meaningfully damages a world. Bombard: cities and
// buildings, barely a planet.
//
// `tech` is what must be researched before the designer OFFERS it (only unlocked items appear in
// menus). "" = always available.
// ============================================================================================
public enum ComponentKind { Weapon, PointDefense, Power, Thruster, Armor, Shield, Sensor, Bay, Command, Special }
public enum WeaponFamily { None, Kinetic, Energy, Explosive, Hangar, PlanetBuster, Bombard }
public enum PdType { None, Tracking, Flak, Pdc }
public enum DamageKind { Kinetic, Energy, Explosive }

public class ComponentDef
{
    public string id, name, tech = "", blurb = "";
    public ComponentKind kind;
    public WeaponFamily family;
    public PdType pd;
    public int metal, energy;
    public float power;          // + draws, - generates
    public float supply;         // upkeep per day
    // weapons
    public float damage, fireRate, accuracy, tracking, range;
    public bool spinal;          // one large weapon along the bow; scales with hull size; one per design
    public bool hangarOnly;      // Hangar: only on hulls with hangarAllowed
    public bool heavyMount;      // a big fixed gun that barely traverses: the narrow DesignBalance.arcHeavy firing arc
    // defence
    public float pdValue, hp, armor, shield, shieldRegen;
    public float vsKinetic = 1f, vsEnergy = 1f, vsExplosive = 1f;   // armour effectiveness by damage kind
    public float vsShields = 1f;    // weapon damage multiplier against shields (ion)
    // movement and systems
    public float thrust, evasion, sensor;
    public float labor, survey, anomaly, mining, hangar, command, stealth;
    public float cargo;          // cargo holds: a designed Cargo Ship's supply run scales with them (ShipBays.CargoFactor)
    /// 2026-12-18 ground warfare G1: Troop Bay slots per tile (Invasion.Capacity). Cargo / Construction hulls only.
    public float troops;
    public float supplyStore;    // 2026-12-23: extra operational endurance away from resupply (Fleet Supply Module)
    public bool flagshipOnly;    // fleet-command components
    /// 2026-12-09: how many Control Rooms one tile counts as (Control Room, Command Bridge: 1). Each gives
    /// DesignBalance.controlPerRoom control points; > 0 = it satisfies the "needs a Control Room" rule.
    /// See ShipDesign.ControlCost / ShipDesignStats.controlCap.
    public float control;
    /// 2026-12-09: hits leave the target Ionized (Systems/Ionization.cs) — the Ion Cannon.
    public bool ionizes;
    /// 2026-12-10: FTL Drive rating per tile (FtlRules): a hull that needs a drive may jump between stars once
    /// its design's total (ShipDesignStats.ftlDrive) reaches FtlRules.DriveNeeded(size). 0 = not a drive.
    public float ftlDrive;
    /// 2026-12-10 FTL methods: which method the drive serves (Hyperlane / Jump / Warp). Sublight on a drive =
    /// a LEGACY universal drive (ftl_drive / ftl_drive_compact) whose rating counts for every drive method.
    public FtlMethod ftlMethod;
    /// No longer offered in the designer palette (still loads, still works). The legacy FTL drives.
    public bool legacy;

    // ---- Tech tree v2 block data (2026-12-10, docs/tech-tree-v2.md §2.8, phase B1) ----
    /// The block's tier in its family, 1..4 (autocannon 1, railgun 2, gauss 3; composite 1 ... secret plates 4).
    /// Art only: ShipBlockStyle.ForOwner draws tier = mark + the owner's in-place upgrades, clamped 1..5.
    public int mark = 1;
    /// -1 = every species; else the SpeciesDatabase index (0 Terrans, 1 Aquarii, 2 Pyrothians, 3 Cryithn,
    /// 4 Sylvans) whose civ tech unlocks it. Other species never see it (ShipComponents.UnlockedFor).
    /// The civ techs (phase A4, Systems/TechContentSpecies.cs) carry the same species; a block's species must
    /// equal its tech's Tech.species. Later civ techs bring bigger blocks (Slag Plating mark 1 -> Thermal
    /// Carapace mark 3, Crystal Lenses -> Cryo-Focused Laser, Canopy -> Grown Hull / Seed-Pod ...).
    public int species = -1;
    /// In-place upgrade chain whose researched techs raise the drawn tier (ShipComponents.UpgradeTechs):
    /// "kinetic", "energy", "explosive", "plating", "reactor", "sensor", "ftl"; null = none.
    public string upgradeFamily;
    // Stat flags for the v2 blocks that ShipDesignStats / ShipRepair do NOT read yet (phase B5):
    /// Tile mass multiplier (Slag Plating 1.3) — for ShipDesign.TileMass.
    public float massMult = 1f;
    /// Repair speed multiplier for a ship carrying it (Modular Plating 1.5) — for ShipRepair.
    public float repairMult = 1f;
    /// Hull fraction healed per day out of combat (Bio-Hydraulic 0.01, Grown Hull 0.02) — for ShipRepair.
    public float selfRepair;
    /// Squadron re-grow speed multiplier (Leviathan Brood Bay 2) — for the hangar replenish step.
    public float squadronRegrow = 1f;
    /// Accuracy added to the ship's ENERGY weapons (Crystal Lens Array 0.02) — for ShipDesignStats.
    public float energyAccuracy;
    /// 2026-12-14 (designer pieces): a STRUCTURAL piece (struts, spines, bulkheads, wings, fins): armour-class
    /// (no interior space), no armour value, frame-light mass x massMult (ShipDesign.TileMass), and always
    /// directional (ShipDesign.IsDirectional: R turns it). Its look is ShipPieces.ArchOf.
    public bool structure;

    public bool IsWeapon => kind == ComponentKind.Weapon;
    public DamageKind Damage => family == WeaponFamily.Energy ? DamageKind.Energy
                              : family == WeaponFamily.Kinetic || family == WeaponFamily.Bombard ? DamageKind.Kinetic
                              : DamageKind.Explosive;
}

public static class ShipComponents
{
    static List<ComponentDef> _all;
    static Dictionary<string, ComponentDef> _byId;

    public static List<ComponentDef> All { get { if (_all == null) Build(); return _all; } }
    public static ComponentDef Get(string id) { if (_byId == null) Build(); return id != null && _byId.TryGetValue(id, out var c) ? c : null; }

    /// Only what is researched (or Dev Mode) appears in the designer. The PLAYER's view: their research and
    /// their species (SpeciesManager.CurrentIndex). Same as UnlockedFor(c, null).
    public static bool Unlocked(ComponentDef c) => UnlockedFor(c, null);

    /// Owner-aware gate (tech tree v2, 2026-12-10). owner null or the player = TechContent.Has (twins count) or
    /// Dev Mode, and the player's species; a rival = FactionResearch (twins count) and its FactionAI species.
    /// A tech id that is NOT in TechDatabase (a v2 block whose tech is not added yet) is locked outside
    /// Dev Mode, so blocks can name future techs safely. Dev Mode also lifts the species lock for the player.
    /// 2026-12-10 (designer "Design as"): Dev Mode lifts EVERY gate for the player, the not-yet-in-the-tree one
    /// included, so every block of every race can be placed and built while testing.
    /// 2026-12-18 (decisions-2026-12-18b answer 2): EXCEPT the species lock — only your own species' parts, in Dev
    /// Mode and Sandbox too. To test another race's blocks, switch species (Sandbox window "Species" row).
    /// Main thread (reads TechManager / FactionResearch).
    public static bool UnlockedFor(ComponentDef c, Faction owner)
    {
        if (c == null) return false;
        bool player = IsPlayer(owner);
        bool dev = player && GameMode.DevMode;
        if (!dev && !TechExists(c.tech)) return false;
        if (c.species >= 0 && c.species != SpeciesIndexOf(owner)) return false;
        if (string.IsNullOrEmpty(c.tech) || dev) return true;
        return OwnerHas(owner, c.tech);
    }

    /// Why UnlockedFor is false, for messages ("" when it is unlocked).
    public static string LockReason(ComponentDef c, Faction owner)
    {
        if (c == null) return "unknown component";
        if (UnlockedFor(c, owner)) return "";
        if (!TechExists(c.tech)) return $"{c.name} is not in the tech tree yet";
        if (c.species >= 0 && c.species != SpeciesIndexOf(owner))
        {
            var sp = SpeciesDatabase.Get(c.species);
            return $"{c.name} is a {(sp != null ? sp.name : "foreign")} design";
        }
        var t = TechDatabase.Get(c.tech);
        return $"research {(t != null ? t.name : c.tech)} for its {c.name}";
    }

    /// The first race-exclusive block in `d` that is NOT the owner's species (its species index), else -1.
    /// Dev Mode designs can hold any race's blocks; outside Dev Mode such a design can't be built.
    public static int ForeignSpecies(ShipDesign d, Faction owner)
    {
        if (d == null) return -1;
        int own = SpeciesIndexOf(owner);
        foreach (var p in d.parts)
        {
            var c = p != null ? Get(p.id) : null;
            if (c != null && c.species >= 0 && c.species != own) return c.species;
        }
        return -1;
    }

    /// "contains Pyrothian blocks" when `d` holds another race's exclusive blocks; null otherwise. Since 2026-12-18
    /// (only your own species' parts, Dev Mode and Sandbox too) Dev Mode no longer excuses it: switch species instead.
    public static string ForeignBlocksProblem(ShipDesign d, Faction owner)
    {
        int sp = ForeignSpecies(d, owner);
        if (sp < 0) return null;
        return $"contains {RaceAdjective(sp)} blocks (another species' parts)";
    }

    static readonly string[] RaceAdjectives = { "Terran", "Aquarii", "Pyrothian", "Cryithn", "Sylvan" };

    /// "Pyrothian" for species 2 (SpeciesDatabase order); "foreign" out of range.
    public static string RaceAdjective(int species)
        => species >= 0 && species < RaceAdjectives.Length ? RaceAdjectives[species] : "foreign";

    /// A tech id the database knows ("" / null = no tech needed = true).
    public static bool TechExists(string techId) => string.IsNullOrEmpty(techId) || TechDatabase.Get(techId) != null;

    /// null owner = the player (the designer's designs).
    public static bool IsPlayer(Faction owner) => owner == null || owner.relation == FactionRelation.Player;

    /// The owner's species index: the player's chosen species, a rival's FactionAI profile, else -1.
    public static int SpeciesIndexOf(Faction owner)
    {
        if (IsPlayer(owner)) return SpeciesManager.CurrentIndex;
        var prof = FactionAI.ProfileFor(owner);
        return prof != null ? prof.speciesIndex : -1;
    }

    /// Has this owner researched techId (a twin counts)? Unknown or empty ids = false. No Dev Mode shortcut:
    /// this is the research truth (upgrade counts use it). Main thread.
    public static bool OwnerHas(Faction owner, string techId)
    {
        if (string.IsNullOrEmpty(techId) || TechDatabase.Get(techId) == null) return false;
        if (IsPlayer(owner)) return TechContent.Has(techId);
        if (FactionResearch.Has(owner, techId)) return true;
        string twin = TechContent.TwinOf(techId);
        return twin != null && FactionResearch.Has(owner, twin);
    }

    // ---- In-place upgrades (tech tree v2 §2.8): techs that improve a family's blocks without a new block ----
    public const string UpKinetic = "kinetic", UpEnergy = "energy", UpExplosive = "explosive", UpPlating = "plating",
        UpReactor = "reactor", UpSensor = "sensor", UpFtl = "ftl";
    public const int MaxTier = 5;
    static readonly string[] NoTechs = new string[0];
    static readonly string[] KineticUps = { "EN_KINETIC2", "EN_KINETIC3" };
    static readonly string[] EnergyUps = { "PH_LASER2", "PH_LASER3", "HID_LUMEN" };
    static readonly string[] ExplosiveUps = { "EN_WARHEAD2", "W5" };
    static readonly string[] PlatingUps = { "EN_ARMOR_HARD1", "EN_ARMOR_HARD2" };
    static readonly string[] ReactorUps = { "PH_PWR_CONTAIN" };
    // Sensors II and IV only: Sensors I and III are the gates of the Sensor Suite and the Deep Sensor Array
    // themselves, so counting them would draw every deep array at tier 4+.
    static readonly string[] SensorUps = { "PH_SENS2", "PH_SENS4" };
    static readonly string[] FtlUps = { "PH_FTLD2", "PH_FTLD3", "PH_FTLD4", "PH_FTLD5" };

    /// The in-place upgrade techs of a family, in order (empty for none / unknown). Do not modify the array.
    public static string[] UpgradeTechs(string family)
    {
        switch (family)
        {
            case UpKinetic: return KineticUps;
            case UpEnergy: return EnergyUps;
            case UpExplosive: return ExplosiveUps;
            case UpPlating: return PlatingUps;
            case UpReactor: return ReactorUps;
            case UpSensor: return SensorUps;
            case UpFtl: return FtlUps;
            default: return NoTechs;
        }
    }

    /// How many of the block's in-place upgrade techs this owner has researched (techs not in the database
    /// yet count 0). Main thread.
    public static int UpgradesFor(ComponentDef c, Faction owner)
    {
        if (c == null || string.IsNullOrEmpty(c.upgradeFamily)) return 0;
        int n = 0;
        // A block's own gating tech is already counted in its mark (Spinal Lance / PH_LASER2, Antimatter
        // Torpedo / W5), so it never counts again as an in-place upgrade.
        foreach (var t in UpgradeTechs(c.upgradeFamily)) if (t != c.tech && OwnerHas(owner, t)) n++;
        return n;
    }

    /// The tier the art draws: mark + upgrades, clamped 1..MaxTier.
    public static int DrawnTier(int mark, int upgrades) => System.Math.Max(1, System.Math.Min(MaxTier, mark + upgrades));

    /// Can this component go on this hull at all (hangars, flagship-only)?
    public static bool AllowedOn(ComponentDef c, HullBalance h, out string why)
    {
        why = null;
        if (c == null || h == null) { why = "unknown"; return false; }
        if (c.hangarOnly && !h.hangarAllowed) { why = "hangar bays fit capital and carrier hulls only"; return false; }
        if (c.flagshipOnly && !h.flagship) { why = "fleet-command components fit flagship hulls only"; return false; }
        // 2026-12-18 ground warfare G1: troop transports are Cargo / Construction hulls (design §2.1).
        if (c.troops > 0f && h.id != "Cargo" && h.id != "Construction") { why = "troop bays fit Cargo and Construction hulls only"; return false; }
        // 2026-12-14 Master Outline sizes: Destroyer (8) and up, as 6 was on the old table (DesignBalance.SpinalMinSize).
        if (c.spinal && h.size < DesignBalance.SpinalMinSize) { why = $"a spinal mount needs a hull of size {DesignBalance.SpinalMinSize} or more"; return false; }
        if (c.ftlDrive > 0f && h.squadron) { why = "a squadron has no room for an FTL drive (squadrons cross between stars at sublight, or by gates and beacons)"; return false; }
        // 2026-12-15 class limits: a kind of part the hull's limits sheet rules out (HullBalance.forbiddenKinds).
        if (DesignBalance.KindForbidden(h, c.kind)) { why = $"the {h.name} class limits forbid {c.kind.ToString().ToLowerInvariant()} parts"; return false; }
        return true;
    }

    static ComponentDef W(string id, string name, WeaponFamily fam, string tech, float dmg, float rate, float acc, float track, float range,
        float power, int metal, int energy, string blurb)
    {
        var c = new ComponentDef { id = id, name = name, kind = ComponentKind.Weapon, family = fam, tech = tech,
            damage = dmg, fireRate = rate, accuracy = acc, tracking = track, range = range, power = power,
            metal = metal, energy = energy, blurb = blurb };
        _all.Add(c);
        return c;
    }

    static ComponentDef C(string id, string name, ComponentKind kind, string tech, int metal, int energy, float power, string blurb)
    {
        var c = new ComponentDef { id = id, name = name, kind = kind, tech = tech, metal = metal, energy = energy, power = power, blurb = blurb };
        _all.Add(c);
        return c;
    }

    static void Build()
    {
        _all = new List<ComponentDef>();

        // ---- Kinetic ----
        W("autocannon", "Autocannon", WeaponFamily.Kinetic, "EN_AUTOCANNON", 6f, 8f, 0.70f, 0.25f, 30f, 1f, 18, 4,
            "Rapid kinetic fire. Accuracy drops against evasive targets.");
        var rail = W("railgun", "Railgun", WeaponFamily.Kinetic, "EN_RAILGUN", 24f, 2f, 0.72f, 0.10f, 55f, 3f, 30, 10,
            "Long range, heavy slugs; poor against fast targets. A narrow firing arc.");
        rail.heavyMount = true;
        var spinalRail = W("spinal_rail", "Spinal Railgun", WeaponFamily.Kinetic, "EN_RAILGUN", 90f, 0.6f, 0.75f, 0.05f, 75f, 10f, 90, 40,
            "One enormous gun along the keel. Bow edge only; damage grows with hull size.");
        spinalRail.spinal = true;
        var bombard = W("bombard", "Bombardment Battery", WeaponFamily.Bombard, "EN_BOMBARD", 40f, 1f, 0.9f, 0f, 20f, 3f, 40, 10,
            "Hits cities and buildings from orbit; barely scratches the planet itself.");
        bombard.heavyMount = true;
        // Tech tree v2 (§2.5 / §2.8). Blocks may name techs that are not in TechDatabase yet: UnlockedFor keeps
        // them hidden until the tech exists. Ids are permanent once saved in a layout.
        var gauss = W("gauss", "Gauss Cannon", WeaponFamily.Kinetic, "EN_GAUSS", 20f, 3f, 0.80f, 0.20f, 50f, 4f, 40, 18,
            "Triple coil barrels: railgun punch at autocannon pace. Draws real power.");
        gauss.mark = 3;
        var coil = W("rail_tr_coil", "Coilgun Battery", WeaponFamily.Kinetic, "TR_COILGUN", 18f, 3f, 0.78f, 0.18f, 50f, 3f, 28, 10,
            "Terran magnetic coils: railgun range on a normal turret arc.");
        coil.mark = 2; coil.species = 0;

        // ---- Energy ----
        W("laser", "Laser", WeaponFamily.Energy, "PH_LASER", 8f, 4f, 0.95f, 0.6f, 35f, 3f, 14, 12,
            "Very accurate, never perfect. Draws power to fire.");
        // 2026-12-09: an energy weapon that IONIZES what it hits — slower energy weapons, slower drives and no
        // FTL for a few days (Systems/Ionization.cs, numbers in DesignBalance.ion*).
        var ion = W("ion", "Ion Cannon", WeaponFamily.Energy, "PH_ION", 14f, 2f, 0.92f, 0.5f, 40f, 5f, 22, 20,
            "Strips shields fast; weak against bare armour. Ionizes the target: its energy weapons fire slower, its drives lose speed and its FTL is offline for days.");
        ion.vsShields = 2f;
        ion.ionizes = true;
        var lance = W("spinal_lance", "Spinal Lance", WeaponFamily.Energy, "PH_LASER2", 70f, 0.8f, 0.96f, 0.5f, 70f, 16f, 80, 60,
            "A beam weapon the length of the hull. Bow edge only; grows with hull size.");
        lance.spinal = true;
        var plasma = W("plasma_cannon", "Plasma Cannon", WeaponFamily.Energy, "PH_PLASMA", 30f, 1.5f, 0.90f, 0.4f, 40f, 8f, 34, 34,
            "Hurls bolts of contained plasma. Heavy damage, hungry for power.");
        plasma.mark = 3;
        var resonance = W("py_resonance", "Resonance Cannon", WeaponFamily.Energy, "PY_RESONANCE", 22f, 1.5f, 0.90f, 0.5f, 45f, 5f, 34, 28,
            "Pyrothian harmonic crystals shake shields apart.");
        resonance.mark = 3; resonance.species = 2; resonance.vsShields = 1.5f;
        var iceLaser = W("laser_cr_ice", "Cryo-Focused Laser", WeaponFamily.Energy, "CR_ICELASER", 9f, 4f, 0.98f, 0.6f, 45f, 3f, 16, 14,
            "Cryithn supercooled optics: a laser that almost never misses, and reaches further.");
        iceLaser.mark = 2; iceLaser.species = 3;

        // ---- Explosive ----
        W("missile", "Missile Launcher", WeaponFamily.Explosive, "EN_MISSILE", 14f, 2f, 0.85f, 0.7f, 60f, 0.5f, 20, 6,
            "Guided; tracking cancels most evasion. Point defense can stop it.");
        W("torpedo", "Torpedo Tube", WeaponFamily.Explosive, "EN_TORPEDO", 60f, 0.5f, 0.80f, 0.4f, 45f, 1f, 35, 10,
            "Slow, devastating against large hulls.");
        var swarm = W("missile_swarm", "Swarm Missile Pod", WeaponFamily.Explosive, "EN_SWARM", 6f, 6f, 0.85f, 0.8f, 55f, 1f, 28, 10,
            "Clouds of small missiles: hard to dodge, and they swamp point defense.");
        swarm.mark = 3;
        var amTorp = W("torpedo_am", "Antimatter Torpedo", WeaponFamily.Explosive, "W5", 90f, 0.4f, 0.80f, 0.4f, 45f, 2f, 50, 30,
            "An antimatter warhead on a torpedo body. Rare launches, ruinous hits.");
        amTorp.mark = 3;
        var seedPod = W("sy_seedpod", "Seed-Pod Launcher", WeaponFamily.Explosive, "SY_SEEDPOD", 10f, 3f, 0.82f, 0.75f, 55f, 0f, 12, 2,
            "Sylvan grown seeker pods. Cheap, needs no power.");
        seedPod.mark = 2; seedPod.species = 4;

        // ---- Hangar ----
        var hangar = W("hangar", "Hangar Bay", WeaponFamily.Hangar, "EN_HANGAR", 10f, 3f, 0.85f, 0.8f, 80f, 2f, 45, 15,
            "Launches fighter and bomber squadrons. Capital and carrier hulls only.");
        hangar.hangarOnly = true; hangar.hangar = 1f;
        var heavyDeck = W("hangar_heavy", "Heavy Flight Deck", WeaponFamily.Hangar, "EN_HANGAR2", 12f, 3f, 0.85f, 0.8f, 80f, 3f, 70, 25,
            "Automated launch and recovery: more squadrons in the air. Capital and carrier hulls only.");
        heavyDeck.hangarOnly = true; heavyDeck.hangar = 1.6f; heavyDeck.mark = 2;
        var brood = W("hangar_aq_brood", "Leviathan Brood Bay", WeaponFamily.Hangar, "AQ_LEVIATHAN", 10f, 3f, 0.85f, 0.8f, 80f, 2f, 55, 18,
            "Aquarii living strike craft that re-grow their losses twice as fast. Capital and carrier hulls only.");
        brood.hangarOnly = true; brood.hangar = 1.3f; brood.mark = 2; brood.species = 1; brood.squadronRegrow = 2f;

        // ---- Planet weapons ----
        var cracker = W("planetcracker", "Planetcracker", WeaponFamily.PlanetBuster, "EN_PLANETBUSTER", 400f, 0.25f, 1f, 0f, 25f, 20f, 200, 120,
            "Damages a world's HP and World Material. Useless against ships.");
        cracker.spinal = true;

        // ---- Hidden-tech weapons ----
        W("xeno_mount", "Xeno Weapon Mount", WeaponFamily.Energy, "HID_ALIEN", 20f, 3f, 0.97f, 0.7f, 50f, 4f, 40, 30,
            "Reverse-engineered alien weapon. Better than anything you designed.");

        // ---- Point defense ----
        var pdt = C("pd_tracking", "Tracking PD", ComponentKind.PointDefense, "PH_PD", 15, 10, 1.5f, "Shoots down anything fast; balanced.");
        pdt.pd = PdType.Tracking; pdt.pdValue = 6f;
        var flak = C("pd_flak", "Flak Battery", ComponentKind.PointDefense, "EN_FLAK", 14, 4, 0.5f, "Shreds fighters and bombers.");
        flak.pd = PdType.Flak; flak.pdValue = 8f;
        var pdc = C("pd_pdc", "Point Defense Cannon", ComponentKind.PointDefense, "EN_PDC", 18, 4, 0.5f, "Stops missiles and torpedoes.");
        pdc.pd = PdType.Pdc; pdc.pdValue = 8f;
        var pdLaser = C("pd_laser", "Phased Laser PD", ComponentKind.PointDefense, "PH_PD2", 18, 14, 2f, "A lens turret that burns down anything fast; balanced.");
        pdLaser.pd = PdType.Tracking; pdLaser.pdValue = 10f; pdLaser.mark = 2;

        // ---- Power: cost-effectiveness against raw output ----
        var fis = C("pwr_fission", "Fission Reactor", ComponentKind.Power, "PH_PWR_FISSION", 15, 5, -6f, "Cheap, modest output."); fis.supply = 0.2f;
        var fus = C("pwr_fusion", "Fusion Reactor", ComponentKind.Power, "PH_PWR_FUSION", 30, 15, -12f, "Twice fission's output."); fus.supply = 0.2f;
        var am = C("pwr_antimatter", "Antimatter Reactor", ComponentKind.Power, "PH_PWR_AM", 60, 40, -22f, "Huge output; costly fuel."); am.supply = 0.6f;
        var zpe = C("pwr_zpe", "Z.P.E. Core", ComponentKind.Power, "PH_PWR_ZPE", 90, 70, -35f, "Power from the vacuum."); zpe.supply = 0.1f;
        var zpel = C("pwr_zpe_link", "Linked Z.P.E. Core", ComponentKind.Power, "HID_ZPELINK", 110, 90, -45f, "Shares one vacuum well across the fleet."); zpel.supply = 0.1f;
        var magma = C("pwr_py_magma", "Magma Reactor", ComponentKind.Power, "PY_MAGMA", 32, 14, -16f, "Pyrothian molten-core reactor: fusion-class output on cheap fuel.");
        magma.supply = 0.05f; magma.mark = 2; magma.species = 2;
        var supercool = C("pwr_cr_supercool", "Superconducting Core", ComponentKind.Power, "CR_SUPERCOOL", 45, 30, -20f, "Cryithn lossless core: near-antimatter output, almost no fuel.");
        supercool.supply = 0.05f; supercool.mark = 3; supercool.species = 3;

        // ---- Thrusters ----
        Thr("thr_chem", "Chemical Thruster", "PH_THR_CHEM", 10, 2, 0.5f, 3.0f, 0.04f, 0.6f, "Good speed and evasion; thirsty.");
        Thr("thr_rocket", "Improved Chemical Thruster", "PH_THR_ROCKET", 14, 3, 0.5f, 3.6f, 0.04f, 0.55f, "Better chemistry.");
        Thr("thr_ntr", "Nuclear Thermal Thruster", "PH_THR_NTR", 20, 6, 1.5f, 4.2f, 0.03f, 0.35f, "A reactor heats the propellant.");
        Thr("thr_elec", "Electrothermal Thruster", "PH_THR_ELEC", 18, 8, 2.0f, 3.8f, 0.03f, 0.3f, "Arc-heated propellant.");
        Thr("thr_ion", "Ion Thruster", "PH_THR_ION", 20, 12, 2.5f, 2.6f, 0.01f, 0.05f, "Nearly free to run; slow acceleration.");
        Thr("thr_plasma", "Plasma Thruster", "PH_THR_PLASMA", 30, 18, 3.0f, 4.6f, 0.03f, 0.2f, "Moderate supply, good efficiency.");
        Thr("thr_am", "Antimatter Drive", "PH_THR_AM", 50, 40, 4.0f, 6.0f, 0.04f, 0.4f, "Enormous thrust.");
        Thr("thr_grav", "Gravitic Drive", "PH_THR_GRAV", 60, 60, 5.0f, 6.0f, 0.08f, 0.1f, "Falls in any direction.");
        var sail = Thr("thr_sy_sail", "Photon Sail", "SY_SAIL", 14, 6, 0f, 2.8f, 0.05f, 0f, "Sylvan light-sails: modest thrust that costs nothing to run.");
        sail.mark = 1; sail.species = 4;

        // ---- Armour: variants better against specific weapons ----
        // Hull Frame (2026-12-09, freeform designer): bare structure to shape and join a hull. Armour-class,
        // so it uses no interior space; no protection; light. Old fixed-grid designs get it in the cells
        // they left empty (ShipDesign.ConvertLegacy). Always available.
        Arm(ShipDesign.FrameId, "Hull Frame", "", 1, 0, 0f, 0f, 1f, 1f, 1f,
            "Bare structure: joins and shapes the hull. No protection, no interior space, little mass.");
        Arm("arm_composite", "Composite Armor", "EN_ARMOR1", 12, 0, 8f, 20f, 1f, 1f, 1f, "Layered plating.");
        Arm("arm_reactive", "Reactive Armor", "EN_ARMOR2", 18, 2, 10f, 22f, 1.5f, 0.9f, 1f, "Strong against kinetic rounds.");
        Arm("arm_ablative", "Ablative Armor", "EN_ARMOR3", 18, 2, 10f, 22f, 0.9f, 1.5f, 1f, "Strong against energy weapons.");
        Arm("arm_spaced", "Spaced Armor", "EN_ARMOR4", 18, 2, 10f, 22f, 1f, 0.9f, 1.5f, "Strong against explosives.");
        Arm("arm_crystal", "Crystalline Armor", "HID_CRYSTAL", 30, 10, 14f, 26f, 1.1f, 2.0f, 1.1f, "Grown lattice; shrugs off energy weapons.");
        var living = Arm("arm_living", "Living Armor", "HID_LIVING", 26, 8, 12f, 30f, 1.2f, 1.2f, 1.2f, "Heals itself between fights.");
        living.shieldRegen = 0.5f;
        Arm("arm_monolith", "Monolith Plating", "HID_MONOLITH", 45, 5, 22f, 40f, 1.3f, 1.3f, 1.3f, "Dreadnought slab armour.");
        var adaptive = Arm("arm_adaptive", "Adaptive Composite", "EN_ARMOR5", 26, 4, 13f, 28f, 1.2f, 1.2f, 1.2f, "Hex-cell plating that hardens against whatever hits it.");
        adaptive.mark = 3;
        var modular = Arm("arm_tr_modular", "Modular Plating", "TR_MODULAR", 14, 1, 9f, 24f, 1.1f, 1.1f, 1.1f, "Terran standard panels: swapped out fast, so repairs go 50% quicker.");
        modular.mark = 1; modular.species = 0; modular.repairMult = 1.5f;
        var hydraulic = Arm("arm_aq_hydraulic", "Bio-Hydraulic Armour", "AQ_HYDRAULICS", 16, 2, 8f, 26f, 1.35f, 1f, 1.1f, "Aquarii fluid-filled plating: soaks kinetic rounds and seals its own breaches.");
        hydraulic.mark = 1; hydraulic.species = 1; hydraulic.selfRepair = 0.01f;
        var slag = Arm("arm_py_slag", "Slag Plating", "PY_SLAG", 14, 0, 12f, 26f, 1f, 1.3f, 1f, "Pyrothian furnace slag: thick, cheap and heavy; shrugs off heat.");
        slag.mark = 1; slag.species = 2; slag.massMult = 1.3f;
        var carapace = Arm("arm_py_carapace", "Thermal Carapace", "PY_CARAPACE", 34, 6, 16f, 36f, 1f, 1.8f, 1f, "Pyrothian fused-rock shell; energy weapons barely mark it.");
        carapace.mark = 3; carapace.species = 2;
        var bark = Arm("arm_sy_bark", "Grown Hull Plating", "SY_BARK", 16, 4, 9f, 30f, 1f, 1f, 1f, "Sylvan living bark: grows back between fights, slower than Living Armor.");
        bark.mark = 2; bark.species = 4; bark.selfRepair = 0.02f;

        // ---- Structure, wings and fins (2026-12-14, designer pieces) ----
        // Shapes the silhouette: no interior space, frame-light (massMult x the frame's mass), directional (R turns
        // them). Struts / spines / bulkheads add hull; wings and fins add a little evasion (ShipDesignStats.Of sums
        // c.evasion for every non-drive tile, divided by the root of the ship's mass like a drive's). The heavy
        // frames are what the hull techs bring to the palette (EN_HULL3 / 5 / 6 / 7).
        Str("hull_strut", "Truss Strut", "", 2, 0, 2f, 0f, 0.6f, "An open lattice girder: joins pods and booms to the hull for almost no mass.");
        Str("hull_spine", "Keel Spine", "EN_HULL3", 6, 0, 8f, 0f, 1.2f, "A solid structural beam: a long keel or boom that adds hull strength.");
        Str("hull_bulkhead", "Capital Bulkhead", "EN_HULL5", 14, 2, 18f, 0f, 2f, "Battleship-grade frame: heavy, and much stronger than bare frame.");
        Str("hull_keel_dread", "Dreadnought Keel", "EN_HULL6", 20, 4, 28f, 0f, 2.5f, "The spine of a dreadnought: a girder deck that takes a beating.");
        Str("hull_titan_frame", "Titan Superstructure", "EN_HULL7", 28, 6, 40f, 0f, 3f, "Fortress framing for titans: the strongest structure there is.");
        Str("wing_swept", "Swept Wing", "EN_HULL2", 6, 0, 3f, 0.010f, 0.8f, "A thin swept wing: carries sensors and hardpoints visually, and a little evasion (vanes and trim surfaces).");
        Str("wing_delta", "Delta Wing", "EN_HULL3", 8, 1, 5f, 0.012f, 1f, "A broad triangular wing: build arrowheads and deltas; a little evasion.");
        Str("wing_fin", "Stabiliser Fin", "", 3, 0, 1f, 0.006f, 0.6f, "A blade fin (dorsal, ventral or a tail fin when turned): a touch of evasion.");

        // ---- Shields ----
        var sh = C("shield_gen", "Shield Generator", ComponentKind.Shield, "PH_SHIELD1", 20, 15, 3f, "Absorbs incoming fire.");
        sh.shield = 40f; sh.shieldRegen = 2f;
        var shc = C("shield_cap", "Shield Capacitor", ComponentKind.Shield, "PH_SHIELD2", 22, 18, 2f, "Faster shield recovery.");
        shc.shield = 15f; shc.shieldRegen = 6f;
        var lumen = C("shield_lumen", "Lumen Emitter", ComponentKind.Shield, "HID_LUMEN", 40, 40, 4f, "Shield emitters built into the hull.");
        lumen.shield = 80f; lumen.shieldRegen = 5f;
        var phased = C("shield_phased", "Phased Barrier", ComponentKind.Shield, "PH_SHIELD3", 34, 30, 5f, "A lattice of phase-shifted fields: the strongest standard shield.");
        phased.shield = 90f; phased.shieldRegen = 4f; phased.mark = 3;
        var film = C("shield_aq_film", "Water-Film Shield", ComponentKind.Shield, "AQ_FILM", 22, 16, 3f, "Aquarii charged water skin: a little stronger and quicker to recover.");
        film.shield = 45f; film.shieldRegen = 5f; film.mark = 2; film.species = 1;
        // ---- FTL drives (2026-12-10, Systems/FtlRules.cs) ----
        // One drive per drive method, offered once the method is researched, on every hull but the squadrons.
        // Rating 1 per tile; a hull needs max(1, ceil(size x ftlDrivePerSize)) for full efficiency (FtlRules;
        // 2026-12-14: the design's weighted size, ShipDesign.WeightedSize).
        var hyper = C(FtlRules.HyperDriveId, "Hyper Drive", ComponentKind.Special, "PH_FTL_LANE", 26, 18, 2f,
            "Travels charted hyperlanes between nearby stars (rating 1 per tile).");
        hyper.ftlDrive = 1f; hyper.ftlMethod = FtlMethod.Hyperlane; hyper.supply = 0.1f;
        var jumpDrive = C(FtlRules.JumpDriveId, "Jump Drive", ComponentKind.Special, "PH_FTL_JUMP", 30, 24, 2f,
            "Charges, then teleports the ship to any point within jump range (rating 1 per tile).");
        jumpDrive.ftlDrive = 1f; jumpDrive.ftlMethod = FtlMethod.Jump; jumpDrive.supply = 0.1f;
        var warpCoil = C(FtlRules.WarpCoilId, "Warp Coil", ComponentKind.Special, "PH_FTL_WARP", 34, 28, 2f,
            "Charges, then flies a fast straight line. Coils joined into one bigger core charge faster (rating 1 per tile).");
        warpCoil.ftlDrive = 1f; warpCoil.ftlMethod = FtlMethod.Warp; warpCoil.supply = 0.1f;
        // LEGACY (ac212df): still load and still work — their rating counts for every drive method — but no
        // longer offered; standard designs swap them for the empire's drive (ShipDesignLibrary.Import).
        var ftlDrive = C(FtlRules.DriveId, "FTL Drive (legacy)", ComponentKind.Special, "", 30, 20, 2f,
            "An older universal interstellar drive: counts toward every drive method you own (rating 1 per tile). No longer built.");
        ftlDrive.ftlDrive = 1f; ftlDrive.supply = 0.1f; ftlDrive.legacy = true;
        var ftlCompact = C(FtlRules.CompactDriveId, "Compact FTL Drive (legacy)", ComponentKind.Special, "", 24, 18, 1.5f,
            "An older miniaturised universal drive: rating 2 per tile for every drive method you own. No longer built.");
        ftlCompact.ftlDrive = 2f; ftlCompact.supply = 0.1f; ftlCompact.legacy = true;
        var cloak = C("phase_cloak", "Phase Cloak", ComponentKind.Special, "HID_STEALTH", 50, 60, 6f, "Hard to see, harder to hit.");
        cloak.stealth = 1f; cloak.evasion = 0.10f;

        // ---- Sensors and science ----
        var sen = C("sensor", "Sensor Suite", ComponentKind.Sensor, "PH_SENS1", 10, 8, 1f, "Sees further; pushes back the fog.");
        sen.sensor = 30f;
        var sen2 = C("sensor_deep", "Deep Sensor Array", ComponentKind.Sensor, "PH_SENS3", 22, 18, 2f, "Long-range survey sensors.");
        sen2.sensor = 70f; sen2.survey = 0.15f;
        var array = C("sensor_array", "Phased Sensor Array", ComponentKind.Sensor, "PH_SENS_ARRAY", 30, 26, 3f, "Flat phased panels: the longest sight of any sensor.");
        array.sensor = 110f; array.survey = 0.15f; array.mark = 3;
        var sonar = C("sensor_aq_sonar", "Echo-Location Array", ComponentKind.Sensor, "AQ_SONAR", 12, 8, 1f, "Aquarii pulse sonar adapted to space: sees a little further and helps surveys.");
        sonar.sensor = 40f; sonar.survey = 0.10f; sonar.mark = 1; sonar.species = 1;
        var lens = C("sensor_cr_lens", "Crystal Lens Array", ComponentKind.Sensor, "CR_LENS", 14, 12, 1f, "Cryithn grown lenses: better sight, and the ship's energy weapons aim truer.");
        lens.sensor = 45f; lens.energyAccuracy = 0.02f; lens.mark = 1; lens.species = 3;
        // Survey Scopes (2026-12-10; was the "Science Lab", a Bay): a receiver dish / telescope, so it sits on the
        // designer's Sensors tab. The id stays "science_lab" so saved layouts load. Still a science module:
        // ShipBays.IsScience reads its survey / anomaly, not its kind. No sensor range of its own.
        var lab = C("science_lab", "Survey Scopes", ComponentKind.Sensor, "PH_SCIENCE", 16, 14, 1.5f, "Receiver dishes and survey telescopes: faster surveys and a better chance of finding anomalies.");
        lab.survey = 0.25f; lab.anomaly = 0.05f;
        var drones = C("scope_drone", "Survey Drone Bay", ComponentKind.Sensor, "E5", 26, 22, 2f, "Survey scopes with autonomous drones: much faster surveys and more anomalies found.");
        drones.survey = 0.45f; drones.anomaly = 0.08f; drones.mark = 2;

        // ---- Bays ----
        var con = C("bay_construction", "Construction Bay", ComponentKind.Bay, "EN_CONBAY", 25, 5, 1f, "Adds Labor where the ship is.");
        con.labor = 1f;
        var mine = C("bay_mining", "Mining Bay", ComponentKind.Bay, "EN_MINEBAY", 25, 5, 1f, "Cuts and carries ore.");
        mine.mining = 1f;
        var fac = C("bay_factory", "Factory Bay", ComponentKind.Bay, "EN_FACTBAY", 40, 10, 2f, "A small travelling factory.");
        fac.labor = 0.5f; fac.mining = 0.5f;
        // 2026-12-09: Cargo Bays (Engineering; twinned with Society's Freight Haulage). Two make a Cargo Ship
        // the equal of a catalogue Transport's supply run; up to three count.
        var cargo = C("bay_cargo", "Cargo Bay", ComponentKind.Bay, "EN_CARGOBAY", 20, 5, 0.5f, "Holds and handling gear: a Cargo Ship's supply run grows with them.");
        cargo.cargo = 1f;
        var coreDrill = C("bay_core_drill", "Core Drill Bay", ComponentKind.Bay, "EN_DEEPCORE", 45, 12, 2f, "A deep-core drill head: twice a Mining Bay's ore.");
        coreDrill.mining = 2f; coreDrill.mark = 2;
        var container = C("bay_container", "Container Hold", ComponentKind.Bay, "SO_TRADE", 28, 6, 0.5f, "Standard trade containers: half again a Cargo Bay's haul.");
        container.cargo = 1.5f; container.mark = 2;
        // 2026-12-18 ground warfare G1 (docs/ground-warfare-design.md §2.1): "Cargo and Construction hulls get a
        // Troop Bay component, which holds formations by size." 2 bay slots a tile (Militia 1, Infantry 2,
        // Armoured 3). No tech gate yet: invasion is part of the basic game loop (Invasion.cs).
        var troopBay = C("bay_troop", "Troop Bay", ComponentKind.Bay, "", 30, 8, 0.5f, "Bunks, drop racks and vehicle cradles: carries ground divisions for invasions (2 bay slots a tile). Cargo and Construction hulls only.");
        troopBay.troops = 2f;

        // ---- Control (2026-12-09) ----
        // Every hull but the Fighter / Bomber squadrons needs one: it is what runs the ship's systems. Always
        // available, one small interior tile and no power draw (so fitting one into an old standard design
        // can never leave it underpowered); each tile gives DesignBalance.controlPerRoom control points (read
        // live, so a sandbox change reaches every design: ShipDesignStats.controlCap).
        var ctrl = C("control_room", "Control Room", ComponentKind.Command, "", 8, 4, 0f,
            "The bridge: crew stations that run the ship's systems. Every ship but a fighter or bomber squadron needs one; each gives control capacity for its weapons, drives, shields, sensors and bays.");
        ctrl.control = 1f;

        // ---- Escort command (any hull, from Destroyer research) ----
        // 2026-12-23: fleet command should not be the sole preserve of cruiser-and-up flagships. A light
        // command deck that fits ANY hull (not flagshipOnly) lets a destroyer-era player field a real fleet
        // of small ships: a little command capacity each, and it doubles as the ship's Control Room. The big
        // flagship bridges below still give far more, so command scales up with ship class as intended.
        var cmdEscort = C("command_escort", "Escort Command Deck", ComponentKind.Command, "EN_HULL3", 14, 10, 1f,
            "A light fleet-command deck sized for escorts and destroyers: adds a little command capacity to the fleet and serves as the ship's Control Room. Fits any hull.");
        cmdEscort.command = 1f; cmdEscort.control = 1f; cmdEscort.mark = 2;

        // ---- Fleet command (flagships only) ----
        // The Command Bridge is a Control Room too (control capacity and the "needs a Control Room" rule).
        var cmd = C("command_bridge", "Command Bridge", ComponentKind.Command, "EN_HULL4", 30, 20, 1f, "A Fleet Command component: raises the fleet's command capacity. Also serves as the ship's Control Room. Each extra Command component on a design costs more than the last.");
        cmd.command = 2f; cmd.flagshipOnly = true; cmd.control = 1f;
        var cmd2 = C("command_net", "Fleet Coordination Net", ComponentKind.Command, "EN_FLEET2", 40, 30, 2f, "+accuracy for the whole fleet, and a little command capacity.");
        cmd2.command = 1f; cmd2.flagshipOnly = true; cmd2.tracking = 0.05f;
        var nexus = C("command_nexus", "Command Nexus", ComponentKind.Command, "EN_FLEET3", 60, 45, 3f, "The fleet's nerve centre: much more command capacity. Also serves as the ship's Control Room.");
        nexus.command = 3f; nexus.flagshipOnly = true; nexus.control = 1f; nexus.mark = 4;
        var cic = C("command_tr_cic", "Combat Information Centre", ComponentKind.Command, "TR_COMMAND", 45, 30, 2f, "Terran integrated command: leads the fleet, sharpens its aim and runs twice a Control Room's systems.");
        cic.command = 2f; cic.control = 2f; cic.tracking = 0.05f; cic.flagshipOnly = true; cic.mark = 3; cic.species = 0;

        // ---- Fleet supply (2026-12-23, Phase 4): longer missions without resupply (unlocked at Destroyer) ----
        // Not flagship-only — any warship can carry stores. Each module roughly doubles how long the ship lasts
        // away from a world, station or supply carrier (FleetSupply.Endurance).
        var fsup = C("fleet_supply", "Fleet Supply Module", ComponentKind.Special, "EN_HULL3", 20, 14, 0.2f, "Extra stores and tankage: the ship operates far longer away from resupply, so the fleet can run deeper missions.");
        fsup.supplyStore = 1f;

        // Marks of the blocks that predate tech tree v2 (§2.8 table); anything not named stays mark 1.
        Mark(2, "railgun", "spinal_rail", "ion", "spinal_lance", "torpedo", "arm_reactive", "arm_ablative", "arm_spaced",
            "shield_cap", "pwr_fusion", "thr_ntr", "thr_elec", "thr_ion", "sensor_deep", "command_bridge");
        Mark(3, "pwr_antimatter", "thr_plasma", "thr_am", "command_net");
        Mark(4, "xeno_mount", "arm_crystal", "arm_living", "arm_monolith", "shield_lumen", "pwr_zpe", "pwr_zpe_link", "thr_grav");

        _byId = new Dictionary<string, ComponentDef>();
        foreach (var c in _all)
        {
            _byId[c.id] = c;
            if (c.upgradeFamily == null) c.upgradeFamily = DefaultUpgradeFamily(c);
        }
    }

    static void Mark(int mark, params string[] ids)
    {
        foreach (var id in ids)
            foreach (var c in _all) if (c.id == id) { c.mark = mark; break; }
    }

    /// The in-place upgrade chain a block belongs to by what it is (weapon family, plating, reactor, sensor, FTL).
    static string DefaultUpgradeFamily(ComponentDef c)
    {
        if (c.ftlDrive > 0f) return UpFtl;
        switch (c.kind)
        {
            case ComponentKind.Weapon:
                return c.family == WeaponFamily.Kinetic ? UpKinetic : c.family == WeaponFamily.Energy ? UpEnergy
                     : c.family == WeaponFamily.Explosive ? UpExplosive : null;
            case ComponentKind.Armor: return c.armor > 0f ? UpPlating : null;
            case ComponentKind.Power: return UpReactor;
            case ComponentKind.Sensor: return c.sensor > 0f ? UpSensor : null;
            default: return null;
        }
    }

    static ComponentDef Thr(string id, string name, string tech, int metal, int energy, float power, float thrust, float evasion, float supply, string blurb)
    {
        var c = C(id, name, ComponentKind.Thruster, tech, metal, energy, power, blurb);
        c.thrust = thrust; c.evasion = evasion; c.supply = supply;
        return c;
    }

    /// A structural piece (2026-12-14): armour-class, no armour, frame-light mass x massMult.
    static ComponentDef Str(string id, string name, string tech, int metal, int energy, float hp, float evasion, float massMult, string blurb)
    {
        var c = C(id, name, ComponentKind.Armor, tech, metal, energy, 0f, blurb);
        c.structure = true; c.hp = hp; c.evasion = evasion; c.massMult = massMult;
        return c;
    }

    static ComponentDef Arm(string id, string name, string tech, int metal, int energy, float armor, float hp,
        float vsK, float vsE, float vsX, string blurb)
    {
        var c = C(id, name, ComponentKind.Armor, tech, metal, energy, 0f, blurb);
        c.armor = armor; c.hp = hp; c.vsKinetic = vsK; c.vsEnergy = vsE; c.vsExplosive = vsX;
        return c;
    }
}
