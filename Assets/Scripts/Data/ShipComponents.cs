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

    /// Only what is researched (or Dev Mode) appears in the designer.
    public static bool Unlocked(ComponentDef c)
        => c != null && (string.IsNullOrEmpty(c.tech) || TechContent.Has(c.tech) || GameMode.DevMode);

    /// Can this component go on this hull at all (hangars, flagship-only)?
    public static bool AllowedOn(ComponentDef c, HullBalance h, out string why)
    {
        why = null;
        if (c == null || h == null) { why = "unknown"; return false; }
        if (c.hangarOnly && !h.hangarAllowed) { why = "hangar bays fit capital and carrier hulls only"; return false; }
        if (c.flagshipOnly && !h.flagship) { why = "fleet-command components fit flagship hulls only"; return false; }
        if (c.spinal && h.size < 6) { why = "a spinal mount needs a hull of size 6 or more"; return false; }
        if (c.ftlDrive > 0f && h.squadron) { why = "a squadron has no room for an FTL drive (squadrons cross between stars at sublight, or by gates and beacons)"; return false; }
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

        // ---- Explosive ----
        W("missile", "Missile Launcher", WeaponFamily.Explosive, "EN_MISSILE", 14f, 2f, 0.85f, 0.7f, 60f, 0.5f, 20, 6,
            "Guided; tracking cancels most evasion. Point defense can stop it.");
        W("torpedo", "Torpedo Tube", WeaponFamily.Explosive, "EN_TORPEDO", 60f, 0.5f, 0.80f, 0.4f, 45f, 1f, 35, 10,
            "Slow, devastating against large hulls.");

        // ---- Hangar ----
        var hangar = W("hangar", "Hangar Bay", WeaponFamily.Hangar, "EN_HANGAR", 10f, 3f, 0.85f, 0.8f, 80f, 2f, 45, 15,
            "Launches fighter and bomber squadrons. Capital and carrier hulls only.");
        hangar.hangarOnly = true; hangar.hangar = 1f;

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

        // ---- Power: cost-effectiveness against raw output ----
        var fis = C("pwr_fission", "Fission Reactor", ComponentKind.Power, "PH_PWR_FISSION", 15, 5, -6f, "Cheap, modest output."); fis.supply = 0.2f;
        var fus = C("pwr_fusion", "Fusion Reactor", ComponentKind.Power, "PH_PWR_FUSION", 30, 15, -12f, "Twice fission's output."); fus.supply = 0.2f;
        var am = C("pwr_antimatter", "Antimatter Reactor", ComponentKind.Power, "PH_PWR_AM", 60, 40, -22f, "Huge output; costly fuel."); am.supply = 0.6f;
        var zpe = C("pwr_zpe", "Z.P.E. Core", ComponentKind.Power, "PH_PWR_ZPE", 90, 70, -35f, "Power from the vacuum."); zpe.supply = 0.1f;
        var zpel = C("pwr_zpe_link", "Linked Z.P.E. Core", ComponentKind.Power, "HID_ZPELINK", 110, 90, -45f, "Shares one vacuum well across the fleet."); zpel.supply = 0.1f;

        // ---- Thrusters ----
        Thr("thr_chem", "Chemical Thruster", "PH_THR_CHEM", 10, 2, 0.5f, 3.0f, 0.04f, 0.6f, "Good speed and evasion; thirsty.");
        Thr("thr_rocket", "Improved Chemical Thruster", "PH_THR_ROCKET", 14, 3, 0.5f, 3.6f, 0.04f, 0.55f, "Better chemistry.");
        Thr("thr_ntr", "Nuclear Thermal Thruster", "PH_THR_NTR", 20, 6, 1.5f, 4.2f, 0.03f, 0.35f, "A reactor heats the propellant.");
        Thr("thr_elec", "Electrothermal Thruster", "PH_THR_ELEC", 18, 8, 2.0f, 3.8f, 0.03f, 0.3f, "Arc-heated propellant.");
        Thr("thr_ion", "Ion Thruster", "PH_THR_ION", 20, 12, 2.5f, 2.6f, 0.01f, 0.05f, "Nearly free to run; slow acceleration.");
        Thr("thr_plasma", "Plasma Thruster", "PH_THR_PLASMA", 30, 18, 3.0f, 4.6f, 0.03f, 0.2f, "Moderate supply, good efficiency.");
        Thr("thr_am", "Antimatter Drive", "PH_THR_AM", 50, 40, 4.0f, 6.0f, 0.04f, 0.4f, "Enormous thrust.");
        Thr("thr_grav", "Gravitic Drive", "PH_THR_GRAV", 60, 60, 5.0f, 6.0f, 0.08f, 0.1f, "Falls in any direction.");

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

        // ---- Shields ----
        var sh = C("shield_gen", "Shield Generator", ComponentKind.Shield, "PH_SHIELD1", 20, 15, 3f, "Absorbs incoming fire.");
        sh.shield = 40f; sh.shieldRegen = 2f;
        var shc = C("shield_cap", "Shield Capacitor", ComponentKind.Shield, "PH_SHIELD2", 22, 18, 2f, "Faster shield recovery.");
        shc.shield = 15f; shc.shieldRegen = 6f;
        var lumen = C("shield_lumen", "Lumen Emitter", ComponentKind.Shield, "HID_LUMEN", 40, 40, 4f, "Shield emitters built into the hull.");
        lumen.shield = 80f; lumen.shieldRegen = 5f;
        // ---- FTL drives (2026-12-10, Systems/FtlRules.cs) ----
        // One drive per drive method, offered once the method is researched, on every hull but the squadrons.
        // Rating 1 per tile; a hull needs max(1, ceil(size x ftlDrivePerSize)) for full efficiency (FtlRules).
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
        // Survey Scopes (2026-12-10; was the "Science Lab", a Bay): a receiver dish / telescope, so it sits on the
        // designer's Sensors tab. The id stays "science_lab" so saved layouts load. Still a science module:
        // ShipBays.IsScience reads its survey / anomaly, not its kind. No sensor range of its own.
        var lab = C("science_lab", "Survey Scopes", ComponentKind.Sensor, "PH_SCIENCE", 16, 14, 1.5f, "Receiver dishes and survey telescopes: faster surveys and a better chance of finding anomalies.");
        lab.survey = 0.25f; lab.anomaly = 0.05f;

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

        // ---- Control (2026-12-09) ----
        // Every hull but the Fighter / Bomber squadrons needs one: it is what runs the ship's systems. Always
        // available, one small interior tile and no power draw (so fitting one into an old standard design
        // can never leave it underpowered); each tile gives DesignBalance.controlPerRoom control points (read
        // live, so a sandbox change reaches every design: ShipDesignStats.controlCap).
        var ctrl = C("control_room", "Control Room", ComponentKind.Command, "", 8, 4, 0f,
            "The bridge: crew stations that run the ship's systems. Every ship but a fighter or bomber squadron needs one; each gives control capacity for its weapons, drives, shields, sensors and bays.");
        ctrl.control = 1f;

        // ---- Fleet command (flagships only) ----
        // The Command Bridge is a Control Room too (control capacity and the "needs a Control Room" rule).
        var cmd = C("command_bridge", "Command Bridge", ComponentKind.Command, "EN_HULL4", 30, 20, 1f, "Leads a fleet: +support capacity. Also serves as the ship's Control Room.");
        cmd.command = 2f; cmd.flagshipOnly = true; cmd.control = 1f;
        var cmd2 = C("command_net", "Fleet Coordination Net", ComponentKind.Command, "EN_FLEET2", 40, 30, 2f, "+accuracy for the whole fleet.");
        cmd2.command = 1f; cmd2.flagshipOnly = true; cmd2.tracking = 0.05f;

        _byId = new Dictionary<string, ComponentDef>();
        foreach (var c in _all) _byId[c.id] = c;
    }

    static ComponentDef Thr(string id, string name, string tech, int metal, int energy, float power, float thrust, float evasion, float supply, string blurb)
    {
        var c = C(id, name, ComponentKind.Thruster, tech, metal, energy, power, blurb);
        c.thrust = thrust; c.evasion = evasion; c.supply = supply;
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
