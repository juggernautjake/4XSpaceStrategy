using System.Collections.Generic;
using UnityEngine;

// The research branches. Foundations is the prerequisite spine; the next five are the core paths.
// Doctrine holds the strategic doctrine paths (War/Science/Exploration/Expansion/Prosperity). Ancients
// is the secret branch, gated by ancient schematics recovered from precursor ruins.
//
// 2026-12-08: the branches after Ancients are the core-systems outline's tree (TechContent.cs). APPEND
// ONLY is not required here (techs are saved by id, never by branch) but the order is the display order.
public enum TechBranch { Foundations, Warfare, Science, Expansion, Exploration, Industry, Doctrine, Ancients,
    Logistics, Hulls, Weapons, Defense, Propulsion, Power, Sensors, Hidden }

// A single node in the tech tree. Researching it spends Research Points and applies its persistent,
// stacking effects to the empire. Nodes require their prerequisite node(s), a minimum empire Tech
// Level, and optionally that a particular ore has been discovered in the field.
public class Tech
{
    public string id;
    public string name;
    public string desc;
    public TechBranch branch;
    public int tier;             // 1-3 (roughly tracks the empire level you research it at)
    public int cost;             // research points
    public int minEmpireLevel;   // empire Tech Level required
    public string[] prereqs;     // ids that must be researched first
    public OreType reqOre = OreType.None;   // an ore that must be discovered first (None = no requirement)
    public int reqSchematics = 0;   // ancient schematics that must be recovered first (Ancients branch)

    // Persistent empire effects (all optional; summed across every researched node).
    public float researchRate;   // +fractional research rate (0.15 = +15%)
    public float buildCostCut;   // fractional reduction to build costs (0.10 = -10%)
    public float buildTimeCut;   // fractional reduction to build times
    public float terraCeiling;   // +points added to every world's terraform ceiling
    public float terraSpeed;     // +fractional terraforming speed
    public float rangeMult;      // +fractional travel range (multiplies with the empire level bonus)
    public float oreYield;       // +fractional ore/metal yield
    public int shipyardPower;    // +build power on EVERY shipyard you own
    public int researchCap;      // +research capacity on EVERY research centre you own
    public float surveySpeed;    // +fractional survey speed, both levels (0.35 = surveys 35% faster)
    public string unlockNote;    // human-readable "this also enables …" (hulls/stations land later)

    // ---- 2026-12-08 core-systems outline -------------------------------------------------------
    /// Which research pool pays for it. -1 = decided by branch (TechDatabase.PoolOf).
    public int poolOverride = -1;
    public ResearchPool Pool => poolOverride >= 0 ? (ResearchPool)poolOverride : TechDatabase.PoolOf(this);
    /// A hidden rare technology: invisible (not listed, not queueable) until `revealWhen` first holds,
    /// or debris/anomaly insight touches it. Once revealed it stays revealed (TechManager saves that).
    public bool hidden;
    public System.Func<bool> revealWhen;
    public string revealHint;    // shown in the reveal notification: what found it
    /// Granted free at the start of every game (the outline's "early game" list), or by an empire choice.
    public bool starting;
    public int capitalRange;     // +tiles on every seat's city limits, and less transmission loss (Power Transmission)
    public float shareBonus;     // +fraction connected cities share (Logistics Networks)
    public float sensorRange;    // +fractional sensor range
    public int sensorTier;       // sensors level this reaches (re-surveys need DesignBalance.resurveySensorTier)
    public int fleetLogistics;   // +1 Fleet Logistics level: support capacity and designer interior space

    // Research capacity this project occupies while it is being studied — the research-side twin of a
    // hull's build power. Derived from its point cost, so a cheap node is something a single small lab
    // can take on while a 480 RP precursor project needs most of your laboratories at once.
    public int CapacityCost => Mathf.Clamp(Mathf.CeilToInt(cost / 90f), 1, 6);

    public Tech(string id, string name, TechBranch branch, int tier, int cost, int minEmpireLevel, string[] prereqs, string desc)
    { this.id = id; this.name = name; this.branch = branch; this.tier = tier; this.cost = cost; this.minEmpireLevel = minEmpireLevel; this.prereqs = prereqs ?? new string[0]; this.desc = desc; }
}

// Aggregated, live empire modifiers derived from everything researched. Systems read these each frame.
public static class TechEffects
{
    public static float ResearchRateMult = 1f;
    public static float BuildCostMult = 1f;      // multiply a base cost by this
    public static float BuildTimeMult = 1f;
    public static float TerraformCeilingBonus = 0f;
    public static float TerraformSpeedMult = 1f;
    public static float OreYieldMult = 1f;
    /// Survey speed from the survey technologies, on top of the Empire Tech level's (Survey.TechSpeedMultiplier).
    public static float SurveySpeedMult = 1f;

    // Per-facility parallelism bonuses: added to EVERY shipyard / research centre the player owns.
    public static int ShipyardPowerBonus = 0;
    public static int ResearchCapacityBonus = 0;

    // 2026-12-08 core-systems outline.
    // Counted techs, multiplied by DesignBalance per-tech values when READ — so the Sandbox's balance
    // sliders change a running game at once instead of waiting for a restart (2026-12-09 review).
    public static int CivicTechs = 0;             // Power Transmission techs researched (ids SO_CIVIC1..4, once Civic Planning)
    public static int ShareTechs = 0;             // Logistics Networks techs researched
    public static int SensorTechs = 0;            // Sensors techs researched
    public static int CapitalRangeBonus => CivicTechs * DesignBalance.Current.capitalRangePerTech;   // tiles, PLAYER capitals only
    public static float ShareBonus => ShareTechs * DesignBalance.Current.sharePerTech;               // added to shareBase
    public static float SensorRangeMult => 1f + SensorTechs * DesignBalance.Current.sensorRangePerTech;
    public static int SensorTier = 0;             // highest Sensors tech researched (0 = none)
    public static int FleetLogisticsLevel = 0;

    public static void Reset()
    {
        ResearchRateMult = 1f; BuildCostMult = 1f; BuildTimeMult = 1f;
        TerraformCeilingBonus = 0f; TerraformSpeedMult = 1f; OreYieldMult = 1f; SurveySpeedMult = 1f;
        ShipyardPowerBonus = 0; ResearchCapacityBonus = 0;
        CivicTechs = 0; ShareTechs = 0; SensorTechs = 0; SensorTier = 0; FleetLogisticsLevel = 0;
    }
}

public static class TechDatabase
{
    static List<Tech> _all;
    static Dictionary<string, Tech> _byId;

    public static List<Tech> All { get { if (_all == null) Build(); return _all; } }
    public static Tech Get(string id) { if (_byId == null) Build(); return id != null && _byId.TryGetValue(id, out var t) ? t : null; }

    public static IEnumerable<Tech> InBranch(TechBranch b)
    { foreach (var t in All) if (t.branch == b) yield return t; }

    /// The research pool a tech is paid from when it doesn't name one. The outline's split: Physics =
    /// FTL, energy weapons, shields, sensors, thrusters, science; Society = civic, logistics, terraforming,
    /// economy; Engineering = hulls, components, stations, kinetics, armour, industry.
    public static ResearchPool PoolOf(Tech t)
    {
        switch (t.branch)
        {
            case TechBranch.Foundations:
                return t.id == "F2" || t.id == "F3" ? ResearchPool.Physics : ResearchPool.Engineering;
            case TechBranch.Science:
            case TechBranch.Exploration:
            case TechBranch.Ancients:
            case TechBranch.Propulsion:
            case TechBranch.Power:
            case TechBranch.Sensors:
                return ResearchPool.Physics;
            case TechBranch.Expansion:
            case TechBranch.Doctrine:
            case TechBranch.Logistics:
                return ResearchPool.Society;
            default:
                return ResearchPool.Engineering;
        }
    }

    static Tech T(string id, string name, TechBranch br, int tier, int cost, int lvl, string[] pre, string desc)
        => new Tech(id, name, br, tier, cost, lvl, pre, desc);

    static void Build()
    {
        _all = new List<Tech>();

        // ---- Foundations (prerequisite spine) ----
        _all.Add(T("F1", "Applied Materials", TechBranch.Foundations, 1, 60, 1, null,
            "Stronger structural alloys. The root of the warfare and industry branches.")
            .With(oreYield: 0.15f));
        _all.Add(T("F2", "Fusion Power", TechBranch.Foundations, 1, 80, 1, new[] { "F1" },
            "Reliable fusion reactors power your colonies and drives.")
            .With(buildCostCut: 0.05f));
        _all.Add(T("F3", "Computing Cores", TechBranch.Foundations, 1, 90, 1, new[] { "F1" },
            "Faster laboratories and control systems.")
            .With(researchRate: 0.15f));
        _all.Add(T("F4", "Orbital Construction", TechBranch.Foundations, 2, 120, 2, new[] { "F1", "F2" },
            "Build in orbit — enables level-2 shipyards and medium hulls.")
            .With(buildTimeCut: 0.10f, unlock: "Enables medium hulls (Frigate, Miner, Hauler) once shipyards allow."));

        // ---- Warfare (unlock-focused; hulls arrive with the ship roster) ----
        _all.Add(T("W1", "Ballistics", TechBranch.Warfare, 1, 70, 1, new[] { "F1" },
            "Mass-driver weaponry.").With(unlock: "Same discovery as Autocannons (completes it, or discounts it). Warship classes come from the Hulls line."));
        _all.Add(T("W2", "Armour Plating", TechBranch.Warfare, 1, 90, 1, new[] { "W1" },
            "Ablative hull armour for your warships.").With(unlock: "Opens War Doctrine and the Warfare line."));
        _all.Add(T("W3", "Energy Shields", TechBranch.Warfare, 2, 140, 2, new[] { "W2", "F2" },
            "Deflector shields absorb incoming fire.").With(unlock: "Same discovery as Deflector Shields (completes it, or discounts it)."));
        _all.Add(T("W4", "Point-Defence Grids", TechBranch.Warfare, 2, 160, 2, new[] { "W3" },
            "Automated close-in batteries swat down strike craft and missiles before they land, and the fire-control computers make every hull cheaper to fit out.")
            .With(buildCostCut: 0.06f, unlock: "Hardens warships and stations against strike craft."));
        var w5 = T("W5", "Antimatter Warheads", TechBranch.Warfare, 3, 300, 4, new[] { "W3" },
            "Warheads that annihilate rather than explode. Fearsomely expensive, and nothing survives contact with them.");
        w5.reqOre = OreType.Helium3;
        _all.Add(w5.With(unlock: "Enables the Dreadnought's main battery."));
        _all.Add(T("W6", "Adaptive Damage Control", TechBranch.Warfare, 3, 260, 3, new[] { "W4", "I3" },
            "Self-sealing hulls and drone repair swarms — your fleet stops needing a drydock for every scratch.")
            .With(buildTimeCut: 0.08f, unlock: "Warships repair themselves in the field."));

        // ---- Science ----
        _all.Add(T("S1", "Deep Sensors", TechBranch.Science, 1, 70, 1, new[] { "F3" },
            "Sharper survey scanners; every survey reads its world faster.").With(researchRate: 0.05f, surveySpeed: 0.15f));
        _all.Add(T("S2", "Laboratory Networks", TechBranch.Science, 2, 110, 2, new[] { "F3" },
            "Linked research labs across your colonies.").With(researchRate: 0.25f));
        _all.Add(T("S3", "Xenoarchaeology", TechBranch.Science, 2, 150, 2, new[] { "S1" },
            "Study ancient ruins — the door to precursor secrets.").With(researchRate: 0.10f, unlock: "Opens the Ancients research path."));
        var s4 = T("S4", "Exotic Matter Studies", TechBranch.Science, 3, 220, 3, new[] { "S2" },
            "Harness exotic ores — enables level-3 research facilities."); s4.reqOre = OreType.Neutronium;
        _all.Add(s4.With(researchRate: 0.40f));

        // ---- Research capacity (parallel projects) ----
        // The research-side twin of the shipyard slipway line: each adds a wing to EVERY research centre,
        // letting you study more small technologies at once — or take on one genuinely enormous project.
        _all.Add(T("S5", "Parallel Research Wings", TechBranch.Science, 2, 170, 2, new[] { "S2" },
            "A second research wing in every laboratory — study another technology alongside the first.")
            .With(researchCap: 1, unlock: "+1 research capacity at every research centre you own."));
        _all.Add(T("S6", "Distributed Cognition", TechBranch.Science, 3, 280, 3, new[] { "S5" },
            "Your laboratories think as one mind across the empire, dividing a problem between every wing at once.")
            .With(researchCap: 1, researchRate: 0.10f, unlock: "+1 research capacity at every research centre you own."));
        var s7 = T("S7", "Quantum Think-Tanks", TechBranch.Science, 3, 400, 4, new[] { "S6", "S4" },
            "Laboratories that reason in superposition — enough capacity to attempt the largest projects your species can conceive of.");
        s7.reqOre = OreType.Neutronium;
        _all.Add(s7.With(researchCap: 1, researchRate: 0.15f, unlock: "+1 research capacity at every research centre you own."));

        // ---- Expansion & Terraforming ----
        _all.Add(T("X1", "Closed-Loop Life Support", TechBranch.Expansion, 1, 80, 1, new[] { "F2" },
            "Self-sustaining colonies; cheaper city founding.").With(terraCeiling: 5f));
        _all.Add(T("X2", "Atmospheric Processing", TechBranch.Expansion, 2, 130, 2, new[] { "X1" },
            "Generate breathable atmospheres on hostile worlds.").With(terraCeiling: 12f));
        var x3 = T("X3", "Hydrosphere Seeding", TechBranch.Expansion, 2, 150, 2, new[] { "X2" },
            "Import comets and ice to give arid worlds oceans."); x3.reqOre = OreType.Cryonite;
        _all.Add(x3.With(terraCeiling: 12f));
        _all.Add(T("X4", "Climate Engineering", TechBranch.Expansion, 2, 190, 2, new[] { "X2" },
            "Orbital mirrors and shades tune a world's temperature.").With(terraCeiling: 12f, terraSpeed: 0.25f));
        _all.Add(T("X5", "Xeno-Adaptation", TechBranch.Expansion, 3, 260, 3, new[] { "X3", "X4" },
            "Adapt your colonists to harsher worlds.").With(terraCeiling: 10f, terraSpeed: 0.35f, unlock: "Enables the Colony Ship Mk II."));

        // ---- Terraforming projects ----
        // Each node below unlocks specific PLANETARY ENGINEERING PROJECTS (see Terraforming.cs). A
        // project fixes one diagnosed fault on one world — its ice caps, its poisoned sky, its dead
        // core, its orbit — and permanently raises that world's habitability ceiling. This is the line
        // that turns "this planet can never be settled" into "this planet is expensive but possible".
        _all.Add(T("X6", "Orbital Solar Management", TechBranch.Expansion, 2, 150, 2, new[] { "X2" },
            "Gossamer mirrors and statite shades let you dial how much starlight a world receives.")
            .With(terraCeiling: 6f, unlock: "PROJECTS: Orbital Mirror Swarm (warm a frozen world) · Orbital Shade Array (cool a scorched one)."));

        _all.Add(T("X7", "Cometary Redirection", TechBranch.Expansion, 2, 180, 2, new[] { "X3" },
            "Tugs and mass drivers to steer ice bodies wherever you want them — including down.")
            .With(terraSpeed: 0.15f, unlock: "PROJECTS: Water Convoy · Cometary Bombardment (water and atmosphere in one blow)."));

        var x8 = T("X8", "Deep Crust Engineering", TechBranch.Expansion, 2, 210, 3, new[] { "X4" },
            "Drill through a planet's crust to reach what is trapped beneath it: fossil water, or the heat of the mantle itself.");
        x8.reqOre = OreType.Adamantine;
        _all.Add(x8.With(terraCeiling: 6f, unlock: "PROJECTS: Tap the Deep Aquifers · Core Heat Extraction (calm a volcanic world)."));

        _all.Add(T("X14", "Directed Ecopoiesis", TechBranch.Expansion, 2, 230, 3, new[] { "X2", "S1" },
            "Purpose-built life — bacteria that make soil out of rock, algae that flood a sky with oxygen, forests that hold a climate steady without any help from you.")
            .With(terraCeiling: 8f, terraSpeed: 0.20f, unlock: "PROJECTS: Microbial Seeding · Oxygen Cascade · Forest Seeding."));

        var x10 = T("X10", "Rotational Engineering", TechBranch.Expansion, 3, 300, 4, new[] { "X8" },
            "Equatorial mass drivers big enough to change how fast a planet turns — ending the tidally-locked world's baked face and frozen back.");
        x10.reqOre = OreType.Neutronium;
        _all.Add(x10.With(terraCeiling: 8f, unlock: "PROJECTS: Rotational Acceleration · Rotational Braking · Axial Correction."));

        var x11 = T("X11", "Magnetospheric Engineering", TechBranch.Expansion, 3, 340, 4, new[] { "X8", "F2" },
            "Give a dead world a magnetic field again — either by restarting its core or by hanging an artificial one in front of it. Without this, every atmosphere you build is eventually stripped away.");
        x11.reqOre = OreType.Neutronium;
        _all.Add(x11.With(terraCeiling: 10f, unlock: "PROJECTS: Core Ignition · Magnetospheric Shield."));

        var x13 = T("X13", "Moon Engineering", TechBranch.Expansion, 3, 380, 5, new[] { "X10" },
            "Moons are tools. Capture one to steady a wobbling world's axis and stir its oceans — or take a troublesome one apart entirely.");
        x13.reqSchematics = 1;
        _all.Add(x13.With(terraCeiling: 6f, unlock: "PROJECTS: Capture a Moon · Lunar Disassembly."));

        var x9 = T("X9", "Stellar Engineering", TechBranch.Expansion, 3, 520, 7, new[] { "X10", "E3" },
            "Move the planet. Centuries of asteroid slingshots walk a whole world along its orbit, into the light or out of the fire. There is no other answer for a world in the wrong place.");
        x9.reqOre = OreType.Neutronium; x9.reqSchematics = 2;
        _all.Add(x9.With(terraCeiling: 14f, terraSpeed: 0.25f, unlock: "PROJECTS: Orbital Migration, inward and outward."));

        // Terraforming is not only about ADDING. Half the galaxy's worlds are wrong for your species in
        // the opposite direction — drowned when you want arid, thick-skied when you need to stand up in
        // it. This node is the "take it away" counterpart to Hydrosphere Seeding.
        _all.Add(T("X15", "Planetary Desiccation", TechBranch.Expansion, 3, 280, 4, new[] { "X7", "X4" },
            "Crack an ocean into gas and let the solar wind take it, or drive it down into the crust as hydrates. To a species that needs dry ground, a water world is a problem to be solved — and the water you strip off it is worth having.")
            .With(terraCeiling: 8f, unlock: "PROJECTS: Hydrosphere Venting · Crustal Sequestration · Atmospheric Thinning."));

        // The answer to the deepest terraforming problem there is: the world is simply the wrong KIND
        // of place. No amount of shades or scrubbers changes a species' affinity for a world type —
        // only rebuilding the world does.
        var x16 = T("X16", "Planetary Remodelling", TechBranch.Expansion, 3, 560, 7, new[] { "X15", "X11", "X14" },
            "Stop adjusting worlds and start rebuilding them. Boil off a sea or fill a basin, ignite a dead world's volcanism or quench a furnace, thaw a glacier world or freeze a temperate one — until the planet is the kind of place your species was made for. The difference between a 24% world and an 88% one is no longer luck; it is budget.");
        x16.reqSchematics = 2;
        _all.Add(x16.With(terraCeiling: 16f, terraSpeed: 0.30f,
            unlock: "PROJECT: Planetary Remodelling — convert a world to your species' ideal type."));

        var x12 = T("X12", "Shellworld Architecture", TechBranch.Expansion, 3, 620, 9, new[] { "X9", "I4" },
            "Wrap a solid shell around a gas giant and live on the outside of it; sink degenerate-matter anchors into a pebble to give it real gravity. The point at which your species stops looking for worlds and starts making them.");
        x12.reqSchematics = 3;
        _all.Add(x12.With(terraCeiling: 15f, unlock: "PROJECTS: Shellworld Construction (settle a gas giant) · Gravity Anchors."));

        // ---- Exploration (drives that extend travel range, stacking with empire level) ----
        _all.Add(T("E1", "Ion Drives", TechBranch.Exploration, 1, 60, 1, new[] { "F2" },
            "Efficient ion propulsion — more range on every ship.").With(rangeMult: 0.12f, unlock: "Enables the Scout Mk II."));
        _all.Add(T("E2", "Long-Range Scanners", TechBranch.Exploration, 1, 90, 1, new[] { "E1" },
            "See farther; find more points of interest.").With(rangeMult: 0.05f));
        _all.Add(T("E3", "Warp Coils", TechBranch.Exploration, 2, 160, 2, new[] { "E1" },
            "Warp-assisted travel greatly extends fleet range.").With(rangeMult: 0.35f, unlock: "Enables the Explorer."));
        var e4 = T("E4", "Jump Drives", TechBranch.Exploration, 3, 280, 3, new[] { "E3" },
            "Near-instant jumps across vast distances."); e4.reqOre = OreType.Helium3;
        _all.Add(e4.With(rangeMult: 0.60f));
        _all.Add(T("E5", "Autonomous Survey Drones", TechBranch.Exploration, 2, 140, 2, new[] { "E2", "S1" },
            "Every scout carries a swarm of drones that fan out and map a world in a fraction of the time a crew would need.")
            .With(researchRate: 0.08f, surveySpeed: 0.35f, unlock: "Surveys finish markedly faster."));
        _all.Add(T("E6", "Self-Sufficient Hulls", TechBranch.Exploration, 2, 190, 3, new[] { "E3", "X1" },
            "Closed-loop life support and fuel scoops aboard every ship — your fleet stops needing to come home.")
            .With(rangeMult: 0.22f, unlock: "Ships endure far longer on hostile worlds."));
        var e7 = T("E7", "Wormhole Cartography", TechBranch.Exploration, 3, 420, 6, new[] { "E4" },
            "Chart the natural folds in space that were always there, and step between stars through them.");
        e7.reqOre = OreType.Neutronium;
        _all.Add(e7.With(rangeMult: 0.80f, unlock: "The galaxy stops being a place you cross and becomes a place you step through."));

        // ---- Industry ----
        _all.Add(T("I1", "Automated Mining", TechBranch.Industry, 1, 70, 1, new[] { "F1" },
            "Robotic miners boost every ore and metal yield.").With(oreYield: 0.25f, unlock: "Enables the Miner ship."));
        _all.Add(T("I2", "Refineries", TechBranch.Industry, 1, 110, 1, new[] { "I1" },
            "Efficient refining lowers build costs.").With(buildCostCut: 0.10f, unlock: "Enables the Hauler. Unlocks the Refinery: the mines' support building (+20% to Mines in its area)."));
        _all.Add(T("I3", "Modular Shipyards", TechBranch.Industry, 2, 150, 2, new[] { "I2", "F4" },
            "Prefabricated modules speed construction; enables level-3 shipyards.").With(buildTimeCut: 0.15f));
        var i4 = T("I4", "Nanofabrication", TechBranch.Industry, 3, 240, 3, new[] { "I3" },
            "Atom-precise fabrication makes even capital hulls cheap."); i4.reqOre = OreType.Adamantine;
        _all.Add(i4.With(buildCostCut: 0.15f, buildTimeCut: 0.10f, unlock: "Enables Mk III refits."));

        // ---- Shipyard build power (parallel construction) ----
        // These are the "extra power here and there" line: each adds a slipway to EVERY shipyard you own,
        // so a well-researched level-2 yard can out-build a neglected level-4 one.
        _all.Add(T("I5", "Parallel Slipways", TechBranch.Industry, 2, 160, 2, new[] { "I3" },
            "A second construction cradle on every shipyard — lay down another hull alongside the first.")
            .With(shipyardPower: 1, unlock: "+1 build power at every shipyard you own."));
        _all.Add(T("I6", "Robotic Assembly Swarms", TechBranch.Industry, 3, 260, 3, new[] { "I5" },
            "Self-directing construction swarms work several hulls at once without getting in each other's way.")
            .With(shipyardPower: 1, buildTimeCut: 0.05f, unlock: "+1 build power at every shipyard you own."));
        var i7 = T("I7", "Autonomous Drydocks", TechBranch.Industry, 3, 380, 4, new[] { "I6", "I4" },
            "Shipyards that run themselves — a yard becomes a fleet factory able to hold the largest hulls on the stocks.");
        i7.reqOre = OreType.Adamantine;
        _all.Add(i7.With(shipyardPower: 1, unlock: "+1 build power at every shipyard you own. Enough power for the biggest hulls."));

        // ---- Doctrines (strategic paths — commit resources toward a way of playing) ----
        // Each doctrine is a strong, focused investment. They are deliberately expensive; you can afford
        // to follow only one or two deeply, shaping your empire toward war, science, exploration,
        // expansion or prosperity.
        _all.Add(T("D_WAR", "War Doctrine", TechBranch.Doctrine, 2, 200, 2, new[] { "W2" },
            "Put the empire on a war footing: militarized shipyards turn out warships far faster.")
            .With(buildTimeCut: 0.15f, unlock: "War focus. Deepen with Total-War Mobilization."));
        _all.Add(T("D_WAR2", "Total-War Mobilization", TechBranch.Doctrine, 3, 340, 4, new[] { "D_WAR" },
            "A war economy: mass-produced fleets, cheaper and quicker to build.")
            .With(buildTimeCut: 0.15f, buildCostCut: 0.12f));

        _all.Add(T("D_SCI", "Science Doctrine", TechBranch.Doctrine, 2, 200, 2, new[] { "S2" },
            "Enshrine research above all: your laboratories work markedly faster.")
            .With(researchRate: 0.30f, unlock: "Science focus. Deepen with Grand Unified Theory."));
        _all.Add(T("D_SCI2", "Grand Unified Theory", TechBranch.Doctrine, 3, 340, 4, new[] { "D_SCI" },
            "A civilization organized around discovery — research pours in.")
            .With(researchRate: 0.45f));

        _all.Add(T("D_EXP", "Exploration Doctrine", TechBranch.Doctrine, 2, 200, 2, new[] { "E2" },
            "A culture of pathfinders: every ship reaches substantially farther.")
            .With(rangeMult: 0.30f, unlock: "Exploration focus. Deepen with Boundless Frontier."));
        _all.Add(T("D_EXP2", "Boundless Frontier", TechBranch.Doctrine, 3, 340, 4, new[] { "D_EXP" },
            "No horizon is out of reach — fleets range across the galaxy.")
            .With(rangeMult: 0.50f));

        _all.Add(T("D_TER", "Expansion Doctrine", TechBranch.Doctrine, 2, 200, 2, new[] { "X2" },
            "Bend every world to habitability: terraforming reaches higher and finishes sooner.")
            .With(terraCeiling: 12f, terraSpeed: 0.30f, unlock: "Expansion focus. Deepen with Worldshaping."));
        _all.Add(T("D_TER2", "Worldshaping", TechBranch.Doctrine, 3, 340, 4, new[] { "D_TER" },
            "Routine planetary engineering makes even dead worlds gardens.")
            .With(terraCeiling: 15f, terraSpeed: 0.40f));

        _all.Add(T("D_PROS", "Prosperity Doctrine", TechBranch.Doctrine, 2, 200, 2, new[] { "I2" },
            "A doctrine of peace and plenty: richer yields and cheaper construction.")
            .With(oreYield: 0.25f, buildCostCut: 0.10f, unlock: "Prosperity focus. Deepen with Post-Scarcity Economy."));
        _all.Add(T("D_PROS2", "Post-Scarcity Economy", TechBranch.Doctrine, 3, 340, 4, new[] { "D_PROS" },
            "Automation and abundance: everything you build costs a fraction.")
            .With(oreYield: 0.30f, buildCostCut: 0.18f));

        // ---- Ancients (secret branch — gated by schematics recovered from precursor ruins) ----
        // Unlocked in the field by surveying worlds with Ancient Ruins. Xenoarchaeology (S3) opens the
        // path; each node also demands recovered schematics.
        var a1 = T("A1", "Precursor Alloys", TechBranch.Ancients, 2, 220, 3, new[] { "S3" },
            "Reverse-engineered precursor metallurgy — impossibly strong, impossibly cheap.");
        a1.reqSchematics = 1;
        _all.Add(a1.With(oreYield: 0.30f, buildCostCut: 0.12f, unlock: "Opens the precursor technology tree."));

        var a2 = T("A2", "Precursor Drives", TechBranch.Ancients, 3, 300, 4, new[] { "A1", "E3" },
            "Fragments of a faster-than-thought drive — fleets leap across the void.");
        a2.reqSchematics = 2;
        _all.Add(a2.With(rangeMult: 0.55f));

        var a3 = T("A3", "Precursor Ecoforming", TechBranch.Ancients, 3, 300, 4, new[] { "A1", "X4" },
            "Living machines that reshape a whole biosphere in a heartbeat.");
        a3.reqSchematics = 2;
        _all.Add(a3.With(terraCeiling: 18f, terraSpeed: 0.50f));

        var a4 = T("A4", "Precursor Ascendancy", TechBranch.Ancients, 3, 480, 6, new[] { "A2", "A3" },
            "The precursors' final synthesis. Your civilization inherits their mantle — mastery of every art at once.");
        a4.reqSchematics = 3;
        _all.Add(a4.With(researchRate: 0.35f, rangeMult: 0.35f, oreYield: 0.20f, terraSpeed: 0.25f,
            unlock: "The pinnacle of the tech tree — the legacy of the ancients is yours."));

        // The 2026-12-08 core-systems tree: logistics, hulls, weapons, defenses, propulsion, power,
        // sensors and the hidden rare technologies (TechContent.cs).
        TechContent.AddTo(_all);

        _byId = new Dictionary<string, Tech>();
        foreach (var t in _all) _byId[t.id] = t;
    }
}

// Fluent helper so node definitions read cleanly.
public static class TechExtensions
{
    public static Tech With(this Tech t, float researchRate = 0f, float buildCostCut = 0f, float buildTimeCut = 0f,
        float terraCeiling = 0f, float terraSpeed = 0f, float rangeMult = 0f, float oreYield = 0f,
        int shipyardPower = 0, int researchCap = 0, string unlock = null, float surveySpeed = 0f)
    {
        t.researchRate = researchRate; t.buildCostCut = buildCostCut; t.buildTimeCut = buildTimeCut;
        t.terraCeiling = terraCeiling; t.terraSpeed = terraSpeed; t.rangeMult = rangeMult; t.oreYield = oreYield;
        t.shipyardPower = shipyardPower; t.researchCap = researchCap;
        t.surveySpeed = surveySpeed;
        t.unlockNote = unlock;
        return t;
    }
}

// Why a queued project isn't currently being studied — drives the label on its queue widget.
public enum ResearchState { Researching, Paused, WaitingForCapacity, WaitingForPrereq, Impossible }

// One technology in the research queue. Several can be Researching at once, each occupying its
// CapacityCost of the empire's pooled research capacity.
public class ResearchOrder
{
    public string id;
    public float progress;      // research points banked into this project so far
    public bool paused;
    public ResearchState state = ResearchState.WaitingForCapacity;

    /// Research points already paid for this project, charged in full when it was queued.
    ///
    /// Research used to be billed CONTINUOUSLY — every project drained the shared bank a few points a
    /// second as its bar advanced. Two consequences, both bad: N parallel projects emptied the bank N
    /// times as fast, and the instant it hit zero every bar in the queue froze at once with no
    /// explanation. That is the "the first one finishes and everything else stops" bug.
    ///
    /// Paying up front, exactly as the shipyard does (UnitManager.QueueBuild), makes each bar
    /// independent: once a project is bought, nothing but pause, capacity or its own clock can slow it.
    public int pointsPaid;

    // Fractional research waiting to become a whole point. PER PROJECT, not shared: with one shared
    // accumulator whichever project happened to tick first would swallow the points meant for the
    // others, and parallel research would crawl on every project but one.
    [System.NonSerialized] public float carry;

    public bool Active => state == ResearchState.Researching;
    public Tech Def => TechDatabase.Get(id);
    public int Cost => Def != null ? Def.CapacityCost : 1;
    public float Progress01 { get { var t = Def; return t != null && t.cost > 0 ? Mathf.Clamp01(progress / t.cost) : 0f; } }
}

// Tracks researched technologies, gates what can be researched next, and pushes the aggregated effects
// into TechEffects / ShipUpgrades. Part of the save file.
public static class TechManager
{
    static readonly HashSet<string> researched = new HashSet<string>();
    public static event System.Action OnChanged;

    public static bool IsResearched(string id) => researched.Contains(id);

    // ---- Research queue (parallel, timed, pausable, editable — the twin of the shipyard queue) ----
    // Your research centres pool their RESEARCH CAPACITY (see ResearchCapacity); each project occupies
    // its CapacityCost while it is being studied and releases it on completion. So a big laboratory can
    // study several small technologies at once, or commit everything to one enormous project.
    static readonly List<ResearchOrder> queue = new List<ResearchOrder>();
    // Each ResearchOrder carries its own fractional research (see ResearchOrder.carry).
    public static bool Paused { get; private set; }   // global pause (the whole research effort)
    // Base RP/sec funnelled from the bank into EACH active project.
    //
    // This is a SPEED LIMIT, not the actual rate — a project can never absorb points faster than this,
    // but it's usually your income that binds, not this. It was 6, which let a 60 RP opening tech
    // resolve in ten seconds flat off the starting bank: the entire Foundations tier was gone before
    // the first scout had finished surveying anything. At 2.5 an opening tech is ~24s of dedicated
    // effort, a tier-2 node a minute or so, and the 480 RP precursor projects several minutes — long
    // enough that queue ORDER is a decision rather than a formality.
    //
    // Science technologies raise it (ResearchRateMult), so an empire that invests in laboratories
    // really does pull ahead rather than just banking points faster.
    const float DrainRate = 2.5f;

    /// Research points per second (= per day) each ACTIVE project advances by — what Tick uses. The
    /// research window's "N days to research" and queue ETAs read it.
    public static float ProjectRate => DrainRate * TechEffects.ResearchRateMult;

    public static IReadOnlyList<ResearchOrder> Queue => queue;
    public static bool IsQueued(string id) => Find(id) != null;
    public static int QueuePosition(string id) { for (int i = 0; i < queue.Count; i++) if (queue[i].id == id) return i; return -1; }

    public static ResearchOrder Find(string id)
    { foreach (var o in queue) if (o.id == id) return o; return null; }

    // The first project actually being studied (for compact readouts), or null.
    public static ResearchOrder ActiveOrder
    { get { foreach (var o in queue) if (o.Active) return o; return null; } }

    public static string Active => ActiveOrder?.id;

    // ---- Research capacity ----
    // Dev Mode has unlimited lab capacity — otherwise CanQueue would admit a tech that Schedule then
    // marks Impossible because your one starting laboratory can't hold it, which is the same
    // available-but-unfinishable trap PrereqsMet had.
    public static int TotalCapacity => GameMode.DevMode ? 9999 : ResearchCapacity.PlayerTotal();

    public static int UsedCapacity
    { get { int n = 0; foreach (var o in queue) if (o.Active) n += o.Cost; return n; } }

    public static int FreeCapacity => Mathf.Max(0, TotalCapacity - UsedCapacity);

    // Same allocation rule as the shipyard: walk the queue in order, hand out capacity, and let the
    // first project that doesn't fit hold its place rather than be leapfrogged. Paused projects and
    // ones that outsize the whole empire are skipped so the queue can't deadlock; a project whose
    // prerequisites haven't landed yet also waits without blocking the projects behind it.
    static void Schedule()
    {
        int total = TotalCapacity;
        int free = total;
        bool blocked = false;

        foreach (var o in queue)
        {
            var t = TechDatabase.Get(o.id);
            if (t == null) { o.state = ResearchState.Impossible; continue; }
            if (o.paused || Paused) { o.state = ResearchState.Paused; continue; }
            if (!PrereqsMet(t)) { o.state = ResearchState.WaitingForPrereq; continue; }
            if (t.CapacityCost > total) { o.state = ResearchState.Impossible; continue; }
            if (blocked) { o.state = ResearchState.WaitingForCapacity; continue; }
            if (t.CapacityCost <= free) { o.state = ResearchState.Researching; free -= t.CapacityCost; }
            else { o.state = ResearchState.WaitingForCapacity; blocked = true; }
        }
    }

    public static void Reschedule() => Schedule();

    public static float ActiveProgress01 => ActiveOrder != null ? ActiveOrder.Progress01 : 0f;
    public static float ActiveProgressRP => ActiveOrder != null ? ActiveOrder.progress : 0f;

    public static bool CanQueue(Tech t, out string reason)
    {
        reason = null;
        if (t == null) { reason = "unknown"; return false; }
        if (researched.Contains(t.id)) { reason = "researched"; return false; }
        if (IsQueued(t.id)) { reason = "queued"; return false; }
        if (!IsVisible(t)) { reason = "undiscovered"; return false; }

        // DEV MODE: everything is available. Only the two checks above survive, because they aren't
        // gates — "already researched" and "already queued" are statements about the queue itself, and
        // bypassing them would let you queue the same tech twice.
        //
        // The rest (empire level, lab capacity, prerequisites, ore discovery, ancient schematics) are the
        // progression, and Dev Mode exists to skip the progression. This had NO Dev Mode bypass at all,
        // which is why Dev Mode could afford any tech and still not research it.
        if (GameMode.DevMode) return true;

        if (EmpireTech.Level < t.minEmpireLevel) { reason = $"needs Empire Tech Level {t.minEmpireLevel}"; return false; }
        if (t.CapacityCost > TotalCapacity)
        { reason = $"needs {t.CapacityCost} research capacity (your labs total {TotalCapacity})"; return false; }
        foreach (var p in t.prereqs)                       // prereq must be researched OR queued ahead
            if (!researched.Contains(p) && !IsQueued(p)) { reason = "needs " + PrereqNames(t); return false; }
        if (t.reqOre != OreType.None && !ResearchManager.IsDiscovered(t.reqOre))
        { reason = $"discover {OreDatabase.Get(t.reqOre).displayName} first"; return false; }
        if (t.reqSchematics > 0 && AncientLore.SchematicsFound < t.reqSchematics)
        { reason = $"recover {t.reqSchematics} ancient schematic(s) — {AncientLore.SchematicsFound}/{t.reqSchematics}"; return false; }
        // AFFORDABILITY, checked here rather than discovered by Enqueue failing silently. A project is
        // bought in full the moment it is queued, so "can I queue this" and "can I pay for this" are now
        // the same question and the button must say so.
        if (ResearchManager.PoolPoints(t.Pool) < PriceOf(t))
        { reason = $"needs {PriceOf(t)} {t.Pool} points (have {ResearchManager.PoolPoints(t.Pool)})"; return false; }
        return true;
    }

    public static void NotifyChanged() => OnChanged?.Invoke();

    /// What queueing a tech costs: its price less any debris insight already put into it.
    public static int PriceOf(Tech t) => t == null ? 0 : Mathf.CeilToInt(t.cost * (1f - InsightOf(t.id)));

    static ResearchPool PoolOfId(string id) { var t = TechDatabase.Get(id); return t != null ? t.Pool : ResearchPool.Physics; }

    // ---- Hidden rare technologies (outline §6) ---------------------------------------------------
    //
    // A hidden tech is not listed and cannot be queued until it is REVEALED: its condition (revealWhen)
    // holds once, or debris / anomaly study puts insight into it. Revealing is sticky and saved, because
    // several conditions are transient — a debris field gets studied away, a dreadnought gets destroyed.
    static readonly HashSet<string> revealed = new HashSet<string>();
    /// Study already done toward a tech (0..1) — from debris fields. Reaching 1 researches it outright.
    static readonly Dictionary<string, float> insight = new Dictionary<string, float>();

    public static bool IsVisible(Tech t) => t != null && (!t.hidden || revealed.Contains(t.id) || researched.Contains(t.id) || GameMode.DevMode);
    public static bool IsRevealed(string id) => revealed.Contains(id);
    public static int RevealedCount => revealed.Count;
    public static float InsightOf(string id) => insight.TryGetValue(id, out var v) ? v : 0f;

    public static void Reveal(Tech t, string because)
    {
        if (t == null || !t.hidden || revealed.Contains(t.id)) return;
        revealed.Add(t.id);
        NotificationManager.Instance?.Push($"Hidden technology discovered: {t.name}",
            (string.IsNullOrEmpty(because) ? t.revealHint : because) + "  " + t.desc, null, NotifKind.Research);
        OnChanged?.Invoke();
    }

    /// Poll every hidden tech's condition (TechReveal calls this a few times a second).
    public static void CheckReveals()
    {
        foreach (var t in TechDatabase.All)
        {
            if (!t.hidden || revealed.Contains(t.id) || researched.Contains(t.id) || t.revealWhen == null) continue;
            bool hit;
            try { hit = t.revealWhen(); } catch { hit = false; }
            if (hit) Reveal(t, t.revealHint);
        }
    }

    /// Debris / anomaly study: put `amount` (0..1) of a tech's work in. Reveals a hidden tech; finishing
    /// it researches it outright — but only once its prerequisites, empire level and ore are in hand
    /// (2026-12-09 review: study used to finish Dreadnought Hulls at Empire Level 1). Until then the
    /// insight stops at InsightCapUnmet and the tech is that much cheaper when it can be queued.
    /// Returns true if it finished.
    public const float InsightCapUnmet = 0.9f;

    public static bool AddInsight(string id, float amount, string because)
    {
        var t = TechDatabase.Get(id);
        if (t == null || researched.Contains(id) || amount <= 0f) return false;
        if (t.hidden) Reveal(t, because);
        float v = Mathf.Clamp01(InsightOf(id) + amount);
        if (v >= 0.999f && !RequirementsMet(t)) v = Mathf.Max(InsightOf(id), InsightCapUnmet);
        insight[id] = v;
        if (v >= 0.999f)
        {
            // Already queued: the study finished it, so its full price comes back and its capacity frees.
            var o = Find(id);
            if (o != null)
            {
                if (o.pointsPaid > 0) ResearchManager.AddPoints(t.Pool, o.pointsPaid);
                queue.Remove(o);
                Schedule();
            }
            MarkResearched(t);
            return true;
        }
        OnChanged?.Invoke();
        return false;
    }

    /// Everything but the price: researched prerequisites, empire level, discovered ore, schematics.
    public static bool RequirementsMet(Tech t)
    {
        if (t == null) return false;
        if (GameMode.DevMode) return true;
        if (EmpireTech.Level < t.minEmpireLevel) return false;
        if (t.prereqs != null) foreach (var p in t.prereqs) if (!researched.Contains(p)) return false;
        if (t.reqOre != OreType.None && !ResearchManager.IsDiscovered(t.reqOre)) return false;
        if (t.reqSchematics > 0 && AncientLore.SchematicsFound < t.reqSchematics) return false;
        return true;
    }

    /// Grant a tech and, first, every prerequisite under it (an old save keeping a hull class it flies:
    /// the chain comes with it, so the empire isn't left with a dreadnought hull and no frigate).
    public static void GrantWithPrereqs(string id, int depth = 0)
    {
        var t = TechDatabase.Get(id);
        if (t == null || researched.Contains(id) || depth > 40) return;
        if (t.prereqs != null) foreach (var p in t.prereqs) GrantWithPrereqs(p, depth + 1);
        Grant(id);
    }

    /// Grant a tech outright (empire-creation choices, the starting list). No cost, no notification spam.
    public static void Grant(string id)
    {
        var t = TechDatabase.Get(id);
        if (t == null || researched.Contains(id)) return;
        // The twin too (pairs are the same discovery at the same tier), so a reload — which completes
        // twins for older saves — never hands over something the live game didn't.
        researched.Add(id);
        CompleteTwin(t, giveInsight: false);   // a free grant completes a twin, but hands out no head start
        Recompute();
        OnChanged?.Invoke();
    }

    /// The other tree's copy of the same discovery (TechContent.TwinOf). Reworked 2026-12-09, because a
    /// cheap tier-1 node completing a dear tier-2 one skipped its whole chain (90 Physics for Tracking PD
    /// handed over Point-Defence Grids and everything behind it):
    ///   - the twin is COMPLETED only if its own requirements are met and it costs no more than 1.5x what
    ///     was just finished — a queued copy is then refunded in full;
    ///   - otherwise it gets INSIGHT worth what was just finished (cost ratio, at most 75%), so it is that
    ///     much cheaper to research when its chain is in place. Never a free tier skip.
    const float TwinCostSlack = 1.5f, TwinInsightCap = 0.75f;

    static void CompleteTwin(Tech t, bool giveInsight = true)
    {
        string twin = TechContent.TwinOf(t.id);
        var tt0 = TechDatabase.Get(twin);
        if (twin == null || researched.Contains(twin) || tt0 == null) return;
        if (!RequirementsMet(tt0) || tt0.cost > t.cost * TwinCostSlack)
        {
            if (!giveInsight) return;
            float credit = Mathf.Min(TwinInsightCap, t.cost / (float)Mathf.Max(1, tt0.cost));
            if (credit > InsightOf(twin)) insight[twin] = credit;
            return;
        }
        var o = Find(twin);
        if (o != null)
        {
            // Refund only a copy that hasn't finished on its own this same tick.
            var tt = TechDatabase.Get(twin);
            if (o.pointsPaid > 0 && tt != null && o.progress < tt.cost) ResearchManager.AddPoints(PoolOfId(twin), o.pointsPaid);
            queue.Remove(o);
        }
        researched.Add(twin);
    }

    public static List<string> ExportRevealed() => new List<string>(revealed);
    public static void ExportInsight(List<string> ids, List<float> vals)
    { foreach (var kv in insight) { ids.Add(kv.Key); vals.Add(kv.Value); } }

    public static void ImportHidden(List<string> rev, List<string> ids, List<float> vals)
    {
        revealed.Clear(); insight.Clear();
        if (rev != null) foreach (var id in rev) revealed.Add(id);
        if (ids != null && vals != null)
            for (int i = 0; i < ids.Count && i < vals.Count; i++) insight[ids[i]] = vals[i];
        OnChanged?.Invoke();
    }

    public static bool Enqueue(string id)
    {
        var t = TechDatabase.Get(id);
        if (t == null || !CanQueue(t, out _)) return false;

        // Bought NOW, in full — see ResearchOrder.pointsPaid. Cancelling refunds the unspent share.
        int paid = 0;
        if (!GameMode.DevMode)
        {
            // Debris insight is work already done, so it is not billed again: the price is the rest.
            int price = PriceOf(t);
            if (!ResearchManager.SpendFrom(t.Pool, price)) return false;
            paid = price;
        }
        // Debris insight is work already done: the project starts that far along.
        queue.Add(new ResearchOrder { id = id, pointsPaid = paid, progress = InsightOf(id) * t.cost });
        // Queued by hand or promoted by AdvancePlan: either way it is no longer only a plan.
        int pi = plan.IndexOf(id);
        if (pi >= 0) RemovePlanAt(pi);
        Schedule();
        OnChanged?.Invoke();
        return true;
    }

    // Pausing a project freezes its progress where it is and hands its capacity to the next project in
    // line; resuming picks it up exactly where it left off.
    public static void SetOrderPaused(ResearchOrder o, bool paused)
    {
        if (o == null || o.paused == paused) return;
        o.paused = paused;
        Schedule();
        OnChanged?.Invoke();
    }

    // Abandoning a project refunds the UNSPENT share of what it cost — the part of the work not yet
    // done. Mirrors scrapping a half-built hull, and it is the inverse of paying up front: a project
    // cancelled at 30% gives back 70% of its price.
    //
    // (It used to refund `progress`, which under the old pay-as-you-go model WAS the amount sunk in.
    // With the cost charged at queue time that same expression would refund the part already consumed
    // and keep the part that hadn't been — backwards, and profitable to cancel a nearly-finished
    // project.)
    static int UnspentRefund(ResearchOrder o)
    {
        if (o == null || o.pointsPaid <= 0) return 0;
        // pointsPaid covers only the part not already done by debris insight (PriceOf), so the refund is
        // the unfinished share OF THAT PART — not of the whole bar.
        float covered = Mathf.Max(0.001f, 1f - InsightOf(o.id));
        float unpaidDone = Mathf.Clamp01((o.Progress01 - (1f - covered)) / covered);
        return Mathf.Clamp(Mathf.RoundToInt(o.pointsPaid * (1f - unpaidDone)), 0, o.pointsPaid);
    }

    public static void RemoveFromQueue(int index)
    {
        if (index < 0 || index >= queue.Count) return;
        var o = queue[index];
        int refund = UnspentRefund(o);
        if (refund > 0) ResearchManager.AddPoints(PoolOfId(o.id), refund);
        queue.RemoveAt(index);
        PruneQueue();
        Schedule();
        planDirty = true;   // planned dependents of what was cancelled may be unreachable now
        OnChanged?.Invoke();
    }

    public static void RemoveOrder(ResearchOrder o) { int i = queue.IndexOf(o); if (i >= 0) RemoveFromQueue(i); }

    // Drag-to-reorder, so a project you suddenly need can be pulled to the front of the labs.
    public static void MoveOrder(int from, int to)
    {
        if (from < 0 || from >= queue.Count) return;
        to = Mathf.Clamp(to, 0, queue.Count - 1);
        if (from == to) return;
        var o = queue[from];
        queue.RemoveAt(from);
        queue.Insert(to, o);
        Schedule();
        OnChanged?.Invoke();
    }

    public static void SetPaused(bool p) { Paused = p; Schedule(); OnChanged?.Invoke(); }

    public static void ClearQueue()
    {
        for (int i = queue.Count - 1; i >= 0; i--) RemoveFromQueue(i);
        queue.Clear();
        OnChanged?.Invoke();
    }

    // Drop any queued tech whose prerequisites can no longer ever be satisfied from the queue (e.g.
    // after its prerequisite was removed), refunding what had been sunk into it.
    static void PruneQueue()
    {
        bool changed = true;
        while (changed)
        {
            changed = false;
            for (int i = 0; i < queue.Count; i++)
            {
                var t = TechDatabase.Get(queue[i].id); if (t == null) continue;
                bool ok = true;
                foreach (var p in t.prereqs)
                {
                    bool satisfied = researched.Contains(p);
                    if (!satisfied) for (int j = 0; j < queue.Count; j++) if (queue[j].id == p) { satisfied = true; break; }
                    if (!satisfied) { ok = false; break; }
                }
                if (!ok)
                {
                    int refund = UnspentRefund(queue[i]);
                    if (refund > 0) ResearchManager.AddPoints(PoolOfId(queue[i].id), refund);
                    queue.RemoveAt(i); changed = true; break;
                }
            }
        }
    }

    // ---- Research PLAN (2026-12-10) ------------------------------------------------------------------
    //
    // The owner: "make sure that it is possible to queue techs we want to research as well, so that we can
    // lay out an order to how we advance different techs." The queue above can't do that on its own: a
    // project is PAID IN FULL when it is queued, so it only takes what you can afford right now, fits in
    // your labs and has its prerequisites researched or queued.
    //
    // The plan is the layer on top: an ordered list of tech ids that anything visible can join regardless
    // of points, capacity or prerequisites. Planning a tech whose prerequisites aren't done brings the
    // missing chain with it ("plan path", topologically ordered, ahead of it). AdvancePlan walks the plan
    // in order twice a second and moves each entry into the real queue the moment CanQueue lets it (paid
    // as normal) — except that an entry never jumps an EARLIER entry of the same pool that is only waiting
    // for points, so the points pile up for the one you put first. Another pool's entry may go ahead.
    //
    // Never planned: undiscovered (hidden, unrevealed) techs, the Ancients branch before it opens, and
    // anything the species can never reach (minEmpireLevel above EmpireTech.MaxLevel) — directly or
    // through a prerequisite.
    //
    // Removing a planned tech also removes every planned tech that can no longer be reached without it
    // (a prerequisite neither researched, queued nor planned ahead of it): an orphan would otherwise sit
    // in the plan for ever saying "waiting on …". The same pruning runs when a queued project the plan was
    // counting on is cancelled, and reports what it dropped. Rivals (FactionResearch) don't plan.
    static readonly List<string> plan = new List<string>();
    static readonly List<string> planWhy = new List<string>();      // parallel to plan: why each one waits
    static readonly HashSet<string> planSeen = new HashSet<string>();
    static readonly HashSet<string> pathSeen = new HashSet<string>();
    static readonly List<string> planScratch = new List<string>();
    static readonly List<string> planDropped = new List<string>();
    static readonly string[] poolBlocker = new string[3];          // per pool: the entry saving points
    static bool planDirty, advancing;
    static float planCheckAt;
    const float PlanCheckInterval = 0.5f;

    public static IReadOnlyList<string> Plan => plan;
    /// Bumped whenever the plan's entries or order change — the research window's rebuild signature.
    public static int PlanVersion { get; private set; }
    public static bool IsPlanned(string id) => id != null && plan.Contains(id);
    public static int PlanPosition(string id) => id == null ? -1 : plan.IndexOf(id);
    /// Why plan entry `index` hasn't gone into the queue yet ("" = it is about to).
    public static string PlanWaitingReason(int index) => index >= 0 && index < planWhy.Count ? planWhy[index] : "";

    /// The Ancients branch is listed (and so plannable) once its path is open — the research window's rule.
    public static bool AncientsOpen => AncientLore.SchematicsFound > 0 || researched.Contains("S3");

    /// Could this tech EVER be researched by this empire as things stand: visible, not an unopened secret,
    /// within the species' Empire Tech ceiling — and the same for every unresearched prerequisite under it.
    public static bool PlannableEver(Tech t, out string reason) => PlannableEver(t, 0, out reason);

    static bool PlannableEver(Tech t, int depth, out string reason)
    {
        reason = null;
        if (t == null) { reason = "unknown technology"; return false; }
        if (researched.Contains(t.id)) return true;
        if (!IsVisible(t) || (t.branch == TechBranch.Ancients && !AncientsOpen))
        { reason = depth == 0 ? "undiscovered" : "needs an undiscovered technology"; return false; }
        if (!GameMode.DevMode && t.minEmpireLevel > EmpireTech.MaxLevel)
        {
            reason = depth == 0
                ? $"beyond your species (needs Empire Tech Level {t.minEmpireLevel}; yours peaks at {EmpireTech.MaxLevel})"
                : $"needs {t.name}, which is beyond your species";
            return false;
        }
        if (depth > 40 || t.prereqs == null) return true;
        foreach (var p in t.prereqs)
        {
            if (researched.Contains(p)) continue;
            var pt = TechDatabase.Get(p);
            if (pt == null) { reason = "needs an unknown technology"; return false; }
            if (!PlannableEver(pt, depth + 1, out reason)) return false;
        }
        return true;
    }

    /// Can `t` be added to the plan now (not researched, queued or already planned, and plannable ever)?
    public static bool CanPlan(Tech t, out string reason)
    {
        reason = null;
        if (t == null) { reason = "unknown"; return false; }
        if (researched.Contains(t.id)) { reason = "researched"; return false; }
        if (IsQueued(t.id)) { reason = "already queued"; return false; }
        if (plan.Contains(t.id)) { reason = "already planned"; return false; }
        return PlannableEver(t, 0, out reason);
    }

    /// What planning `t` would add, in plan order: its missing prerequisite chain (skipping what is
    /// researched, queued or already planned), then `t` itself. Fills `into`; returns the count.
    public static int PlanPathPreview(Tech t, List<string> into)
    {
        into.Clear();
        pathSeen.Clear();
        CollectPath(t, into, 0);
        return into.Count;
    }

    // Post-order: every prerequisite lands before what needs it, so the result is topologically sorted.
    static void CollectPath(Tech t, List<string> into, int depth)
    {
        if (t == null || depth > 40 || researched.Contains(t.id) || IsQueued(t.id) || plan.Contains(t.id)) return;
        if (!pathSeen.Add(t.id)) return;
        if (t.prereqs != null) foreach (var p in t.prereqs) CollectPath(TechDatabase.Get(p), into, depth + 1);
        into.Add(t.id);
    }

    /// Add a tech — and the missing prerequisite chain under it — to the end of the plan. The plan is
    /// walked straight away, so anything that can be bought now (and isn't behind an earlier entry of
    /// its pool) goes into the queue at once.
    public static bool PlanTech(string id, out string message)
    {
        var t = TechDatabase.Get(id);
        if (!CanPlan(t, out string why)) { message = t != null ? $"Can't plan {t.name}: {why}" : "Unknown technology"; return false; }
        PlanPathPreview(t, planScratch);
        foreach (var pid in planScratch) { plan.Add(pid); planWhy.Add(""); }
        int extra = planScratch.Count - 1;
        message = extra <= 0 ? $"Planned {t.name}."
                             : $"Planned {t.name} and {extra} prerequisite{(extra == 1 ? "" : "s")} ahead of it: {NamesOf(planScratch, planScratch.Count - 1)}.";
        PlanVersion++;
        AdvancePlan();
        return true;
    }

    /// Take a tech off the plan, with every planned tech that can no longer be reached without it.
    public static bool RemovePlanned(string id, out string message)
    {
        int i = PlanPosition(id);
        if (i < 0) { message = null; return false; }
        var t = TechDatabase.Get(id);
        string name = t != null ? t.name : id;
        RemovePlanAt(i);
        planDropped.Clear();
        PrunePlan(planDropped);
        message = planDropped.Count == 0 ? $"Removed {name} from the plan."
            : $"Removed {name} from the plan, and {planDropped.Count} planned tech{(planDropped.Count == 1 ? "" : "s")} that needed it: {string.Join(", ", planDropped)}.";
        AdvancePlan();
        return true;
    }

    /// Drag-to-reorder. Refused (and the reason returned) if it would put a tech ahead of a planned
    /// prerequisite, or a prerequisite behind something that needs it.
    public static bool MovePlanned(int from, int to, out string message)
    {
        message = null;
        if (from < 0 || from >= plan.Count) return false;
        to = Mathf.Clamp(to, 0, plan.Count - 1);
        if (from == to) return true;
        string id = plan[from];
        plan.RemoveAt(from); plan.Insert(to, id);
        if (!PlanOrderValid(out message))
        {
            plan.RemoveAt(to); plan.Insert(from, id);
            return false;
        }
        if (from < planWhy.Count && to < planWhy.Count)
        {
            string w = planWhy[from];
            planWhy.RemoveAt(from); planWhy.Insert(to, w);
        }
        PlanVersion++;
        planDirty = true;   // re-walked on the next tick, not mid-drag
        return true;
    }

    static bool PlanOrderValid(out string message)
    {
        message = null;
        for (int i = 0; i < plan.Count; i++)
        {
            var t = TechDatabase.Get(plan[i]);
            if (t == null || t.prereqs == null) continue;
            foreach (var p in t.prereqs)
            {
                if (plan.IndexOf(p) <= i) continue;
                var pt = TechDatabase.Get(p);
                message = $"{t.name} can't go ahead of {(pt != null ? pt.name : p)} — it is a prerequisite.";
                return false;
            }
        }
        return true;
    }

    public static void ClearPlan()
    {
        if (plan.Count == 0) return;
        plan.Clear(); planWhy.Clear();
        PlanVersion++;
    }

    static void RemovePlanAt(int i)
    {
        plan.RemoveAt(i);
        if (i < planWhy.Count) planWhy.RemoveAt(i);
        PlanVersion++;
    }

    static string NamesOf(List<string> ids, int count)
    {
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < count && i < ids.Count; i++)
        {
            var t = TechDatabase.Get(ids[i]);
            if (i > 0) sb.Append(" → ");
            sb.Append(t != null ? t.name : ids[i]);
        }
        return sb.ToString();
    }

    // Drop entries that are done (researched/queued — silently), unknown, duplicated, no longer ever
    // plannable, or unreachable: a prerequisite that is neither researched, queued nor planned AHEAD of it.
    // Names of the impossible/unreachable ones go into `dropped` (may be null). Held while the Dev Mode
    // grant-all is on, which researches everything only until it is switched back off.
    static void PrunePlan(List<string> dropped)
    {
        if (DevCheats.AllTechGranted) return;
        planSeen.Clear();
        for (int i = 0; i < plan.Count; i++)
        {
            string id = plan[i];
            var t = TechDatabase.Get(id);
            bool silent = t == null || researched.Contains(id) || IsQueued(id) || planSeen.Contains(id);
            bool drop = silent || !PlannableEver(t, 0, out _);
            if (!drop && !GameMode.DevMode && t.prereqs != null)
                foreach (var p in t.prereqs)
                    if (!researched.Contains(p) && !IsQueued(p) && !planSeen.Contains(p)) { drop = true; break; }
            if (drop)
            {
                if (!silent && dropped != null) dropped.Add(t.name);
                RemovePlanAt(i);
                i--;
                continue;
            }
            planSeen.Add(id);
        }
        while (planWhy.Count < plan.Count) planWhy.Add("");
        while (planWhy.Count > plan.Count) planWhy.RemoveAt(planWhy.Count - 1);
    }

    enum PlanWait { Ready, Points, Other }

    // CanQueue's checks, worded for the plan panel and split into "ready", "only points" and "anything else".
    static PlanWait PlanCheck(Tech t, out string why)
    {
        why = "";
        if (GameMode.DevMode) return PlanWait.Ready;
        if (t.prereqs != null)
            foreach (var p in t.prereqs)
                if (!researched.Contains(p) && !IsQueued(p))
                {
                    var pt = TechDatabase.Get(p);
                    why = "waiting on " + (pt != null ? pt.name : p);
                    return PlanWait.Other;
                }
        if (EmpireTech.Level < t.minEmpireLevel) { why = $"needs Empire Tech Level {t.minEmpireLevel}"; return PlanWait.Other; }
        if (t.CapacityCost > TotalCapacity)
        { why = $"needs research capacity: {t.CapacityCost} (your labs total {TotalCapacity})"; return PlanWait.Other; }
        if (t.reqOre != OreType.None && !ResearchManager.IsDiscovered(t.reqOre))
        { why = $"discover {OreDatabase.Get(t.reqOre).displayName} first"; return PlanWait.Other; }
        if (t.reqSchematics > 0 && AncientLore.SchematicsFound < t.reqSchematics)
        { why = $"recover {t.reqSchematics} ancient schematic(s) — {AncientLore.SchematicsFound}/{t.reqSchematics}"; return PlanWait.Other; }
        int shortBy = PriceOf(t) - ResearchManager.PoolPoints(t.Pool);
        if (shortBy > 0) { why = $"needs {shortBy} more {t.Pool} points"; return PlanWait.Points; }
        return PlanWait.Ready;
    }

    /// Walk the plan in order and move what can be bought into the queue. Called by Tick (twice a second,
    /// or at once when marked dirty) and straight after the player changes the plan.
    public static void AdvancePlan()
    {
        if (advancing) return;
        planDirty = false;
        planCheckAt = Time.unscaledTime + PlanCheckInterval;
        if (plan.Count == 0) { planWhy.Clear(); return; }
        if (DevCheats.AllTechGranted) return;
        advancing = true;
        try
        {
            planDropped.Clear();
            PrunePlan(planDropped);
            var nm = NotificationManager.Instance;
            if (planDropped.Count > 0 && nm != null)
                nm.Push("Research plan updated",
                    $"No longer reachable, so taken off the plan: {string.Join(", ", planDropped)}.", null, NotifKind.Research);

            poolBlocker[0] = poolBlocker[1] = poolBlocker[2] = null;
            int i = 0;
            while (i < plan.Count)
            {
                var t = TechDatabase.Get(plan[i]);
                if (t == null || researched.Contains(t.id) || IsQueued(t.id)) { RemovePlanAt(i); continue; }
                int pool = Mathf.Clamp((int)t.Pool, 0, 2);
                var wait = PlanCheck(t, out string why);
                string blocker = poolBlocker[pool];
                if (wait == PlanWait.Ready && blocker == null)
                {
                    // Enqueue takes it off the plan, so index i now holds the next entry.
                    if (Enqueue(t.id)) continue;
                    why = "can't be bought yet";
                }
                else if (blocker != null && wait != PlanWait.Other)
                    why = (wait == PlanWait.Points ? why + " — " : "") + $"saving {t.Pool} points for {blocker} first";
                if (wait == PlanWait.Points && blocker == null) poolBlocker[pool] = t.name;
                if (i < planWhy.Count) { if (planWhy[i] != why) planWhy[i] = why; }
                else planWhy.Add(why);
                i++;
            }
            while (planWhy.Count > plan.Count) planWhy.RemoveAt(planWhy.Count - 1);
        }
        finally { advancing = false; }
    }

    public static List<string> ExportPlan() => new List<string>(plan);

    /// Load the plan (null = an older save: empty). Entries researched, queued, unknown or impossible are
    /// dropped; the rest are walked on the next tick.
    public static void ImportPlan(List<string> ids)
    {
        plan.Clear(); planWhy.Clear();
        if (ids != null)
            foreach (var id in ids)
                if (!string.IsNullOrEmpty(id) && !plan.Contains(id)) { plan.Add(id); planWhy.Add(""); }
        PrunePlan(null);
        PlanVersion++;
        planDirty = true;
    }

    // Advance every project being studied (called each frame by ResearchTaskManager). Each active
    // project draws its own stream of research points from the bank, so running several at once really
    // does cost several times as much per second — capacity lets you do it, income decides if you can.
    public static void Tick(float dt)
    {
        // The plan is walked twice a second (unscaled, so it also answers while the game is paused) or at
        // once after anything that changes it — never every frame.
        // Held while a queue/plan row is being dragged: OnDrag reorders the plan live, and walking it then
        // would buy whatever the row passes ahead of on its way (planDirty stays set; walked on release).
        if ((plan.Count > 0 || planWhy.Count > 0) && !QueueDragHandle.Dragging
            && (planDirty || Time.unscaledTime >= planCheckAt)) AdvancePlan();
        if (queue.Count == 0 || dt <= 0f) return;
        Schedule();

        float rate = DrainRate * TechEffects.ResearchRateMult;

        // Walk FORWARD so that when the bank is too thin to feed everything, the front of the queue is
        // served first — that is what the player's ordering means. (Walking backwards quietly handed a
        // scarce bank to whatever was queued last.) Completions are collected and applied afterwards so
        // the list isn't mutated mid-walk.
        List<Tech> finished = null;

        foreach (var o in queue)
        {
            if (!o.Active) continue;
            var t = o.Def;
            if (t == null) continue;

            // Progress is now PURELY TIME. The project was paid for in full when it was queued, so
            // nothing here touches the shared bank — which is what makes parallel bars independent.
            // Each keeps its own progress toward its own cost, so two started together finish at their
            // own separate times and a cheap tech never rides in on an expensive one.
            //
            // Capacity is still the limit on how many may run at once (Schedule decides that); the
            // bank is now the limit on how many you can BUY, which is a decision the player makes at
            // the moment of queueing rather than a rug pulled out from under a bar already moving.
            o.progress += rate * dt;

            if (o.progress >= t.cost) (finished ??= new List<Tech>()).Add(t);
        }

        if (finished != null)
        {
            foreach (var t in finished)
            {
                if (researched.Contains(t.id)) continue;   // its twin finished it earlier this tick
                var done = Find(t.id);
                if (done != null) queue.Remove(done);
                MarkResearched(t);
            }
            PruneQueue();
            Schedule();
        }
    }

    public static bool PrereqsMet(Tech t)
    {
        // Dev Mode skips the tree. Without this, CanQueue would let a tech in and then Schedule would
        // park it on WaitingForPrereq forever — available to queue and impossible to finish, which is
        // worse than not offering it.
        if (GameMode.DevMode) return true;
        foreach (var p in t.prereqs) if (!researched.Contains(p)) return false;
        return true;
    }

    public static bool CanResearch(Tech t, out string reason)
    {
        reason = null;
        if (t == null) { reason = "unknown"; return false; }
        if (researched.Contains(t.id)) { reason = "researched"; return false; }
        if (EmpireTech.Level < t.minEmpireLevel) { reason = $"needs Empire Tech Level {t.minEmpireLevel}"; return false; }
        if (!IsVisible(t)) { reason = "undiscovered"; return false; }
        if (!PrereqsMet(t)) { reason = "needs " + PrereqNames(t); return false; }
        if (t.reqOre != OreType.None && !ResearchManager.IsDiscovered(t.reqOre))
        { reason = $"discover {OreDatabase.Get(t.reqOre).displayName} first"; return false; }
        if (t.reqSchematics > 0 && AncientLore.SchematicsFound < t.reqSchematics)
        { reason = $"recover {t.reqSchematics} ancient schematic(s) — {AncientLore.SchematicsFound}/{t.reqSchematics}"; return false; }
        if (ResearchManager.PoolPoints(t.Pool) < PriceOf(t)) { reason = $"need {PriceOf(t)} {t.Pool} RP"; return false; }
        return true;
    }

    static string PrereqNames(Tech t)
    {
        var missing = new List<string>();
        foreach (var p in t.prereqs) if (!researched.Contains(p)) { var pt = TechDatabase.Get(p); missing.Add(pt != null ? pt.name : p); }
        return string.Join(", ", missing);
    }

    public static bool Research(string id)   // instant-complete (dev / fallback; the UI queues instead)
    {
        var t = TechDatabase.Get(id);
        if (t == null || !CanResearch(t, out _)) return false;
        ResearchManager.SpendFrom(t.Pool, PriceOf(t));
        MarkResearched(t);
        return true;
    }

    static void MarkResearched(Tech t)
    {
        researched.Add(t.id);
        planDirty = true;   // drop it (and its twin) from the plan; its planned dependents may now go
        CompleteTwin(t);
        Recompute();
        SimpleAudio.Instance?.PlayNotify(NotifKind.Research);
        NotificationManager.Instance?.Push($"Researched: {t.name}",
            t.desc + (string.IsNullOrEmpty(t.unlockNote) ? "" : "  " + t.unlockNote), null, NotifKind.Research);
        FtlRules.OnResearched(t);   // 2026-12-10: an FTL tier fits drives to the standard designs it frees
        if (t.id == "PH_SCIENCE") ShipDesignLibrary.RefreshStandardScience();   // 2026-12-10: standard Science Ship gains Survey Scopes
        OnChanged?.Invoke();
    }

    // Sum every researched node's effects into the live modifier tables.
    public static void Recompute()
    {
        TechEffects.Reset();
        float rr = 0f, bc = 0f, bt = 0f, tc = 0f, ts = 0f, rm = 0f, oy = 0f, ss = 0f;
        int sp = 0, rc = 0;
        int cr = 0, st = 0, fl = 0; float sh = 0f, sr = 0f;
        float ftlBest = 0f;
        foreach (var id in researched)
        {
            var t = TechDatabase.Get(id); if (t == null) continue;
            rr += t.researchRate; bc += t.buildCostCut; bt += t.buildTimeCut;
            tc += t.terraCeiling; ts += t.terraSpeed; oy += t.oreYield;
            // FTL METHODS don't stack: a fleet travels by one of them, so only the best counts
            // (2026-12-09 review: all four were researchable and summed to +60% on their own).
            if (t.id.StartsWith("PH_FTL_")) { if (t.rangeMult > ftlBest) ftlBest = t.rangeMult; }
            else rm += t.rangeMult;
            sp += t.shipyardPower; rc += t.researchCap;
            ss += t.surveySpeed;
            if (t.capitalRange > 0) cr++;
            if (t.shareBonus > 0f) sh += 1f;
            if (t.sensorRange > 0f) sr += 1f;
            fl += t.fleetLogistics;
            if (t.sensorTier > st) st = t.sensorTier;
        }
        rm += ftlBest;
        // THE VAEL LEGACY — recovering all ten Vael fragments grants their whole making as a broad, permanent
        // surge, folded straight into the same effect tables every system already reads (AncientClues).
        if (AncientClues.AllFound)
        {
            rr += 0.6f; oy += 0.5f; rm += 0.6f; ts += 0.6f; tc += 15f; bc += 0.2f; bt += 0.2f;
        }
        TechEffects.ShipyardPowerBonus = sp;
        TechEffects.ResearchCapacityBonus = rc;
        TechEffects.ResearchRateMult = 1f + rr;
        TechEffects.BuildCostMult = Mathf.Clamp(1f - bc, 0.4f, 1f);
        TechEffects.BuildTimeMult = Mathf.Clamp(1f - bt, 0.4f, 1f);
        TechEffects.TerraformCeilingBonus = tc;
        TechEffects.TerraformSpeedMult = 1f + ts;
        TechEffects.OreYieldMult = 1f + oy;
        TechEffects.SurveySpeedMult = 1f + ss;
        TechEffects.CivicTechs = cr;
        TechEffects.ShareTechs = Mathf.RoundToInt(sh);
        TechEffects.SensorTechs = Mathf.RoundToInt(sr);
        TechEffects.SensorTier = st;
        TechEffects.FleetLogisticsLevel = fl;
        ShipUpgrades.TechRange = 1f + rm;   // multiplies the empire-level range bonus
    }

    public static void Reset()
    {
        researched.Clear();
        revealed.Clear(); insight.Clear();
        queue.Clear(); Paused = false;
        plan.Clear(); planWhy.Clear(); PlanVersion++;
        Recompute();
        OnChanged?.Invoke();
    }

    // ---- Save / load ----
    public static List<string> Export() => new List<string>(researched);
    public static void Import(List<string> ids)
    {
        researched.Clear();
        queue.Clear(); Paused = false;
        if (ids != null) foreach (var id in ids) researched.Add(id);
        // An older save researched one half of a twin pair before twins existed: complete the other.
        foreach (var id in new List<string>(researched)) { var t = TechDatabase.Get(id); if (t != null) CompleteTwin(t); }
        Recompute();
        OnChanged?.Invoke();
    }

    // The in-progress research queue is saved separately from the researched set, so a reload resumes
    // half-finished projects exactly where they were (progress, order and pause state intact).
    public static List<ResearchOrderDTO> ExportQueue()
    {
        var list = new List<ResearchOrderDTO>();
        foreach (var o in queue) list.Add(new ResearchOrderDTO { id = o.id, progress = o.progress, paused = o.paused, pointsPaid = o.pointsPaid });
        return list;
    }

    public static void ImportQueue(List<ResearchOrderDTO> dtos, bool paused)
    {
        queue.Clear();
        Paused = paused;
        if (dtos != null)
            foreach (var d in dtos)
                if (TechDatabase.Get(d.id) != null && !researched.Contains(d.id))
                    queue.Add(new ResearchOrder
                    {
                        id = d.id, progress = d.progress, paused = d.paused,
                        // Old saves predate paying up front, so their in-flight projects were never
                        // charged. Treat them as fully paid — the alternative is billing the player a
                        // second time for work they already have on the bar.
                        pointsPaid = d.pointsPaid > 0 ? d.pointsPaid : TechDatabase.Get(d.id).cost
                    });
        Schedule();
        OnChanged?.Invoke();
    }
}
