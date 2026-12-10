using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// THE CORE-SYSTEMS TECH TREE (2026-12-08 design outline §6)
//
// Added to TechDatabase after the original 61 nodes. The outline's three pools decide who pays:
//   Society     — power transmission (city limits), roads, storage, logistics sharing, cargo, trade routes.
//   Engineering — hull line corvette → titan, kinetic and explosive weapons, hangars, armour, flak/PDC,
//                 construction/mining/factory bays, Fleet Logistics.
//   Physics     — sensors, FTL, energy weapons, shields, tracking PD, thrusters, ship power generators.
//
// Most of this is "progression padding" in the outline's own words: each node unlocks a component, a
// hull or a building rather than a big stat. The designer (ShipComponents) and the Build tab only
// OFFER what is unlocked, so researching a node visibly adds something to a menu.
//
// `starting` nodes are granted at the start of every game (EmpireStart.Apply): the outline's early-game
// list — basic corvette, roads, sensors, chemical thrusters, fission, composite armour. The empire-
// creation choices (starting weapon, starting FTL) grant one more of each.
//
// HIDDEN nodes are invisible until their condition holds (TechManager.CheckReveals) or debris study puts
// insight into them (DebrisManager). Conditions read live game state, so they are cheap lambdas.
// ============================================================================================
public static class TechContent
{
    static Tech N(string id, string name, TechBranch br, int tier, int cost, string[] pre, string desc, string unlock = null)
    {
        var t = new Tech(id, name, br, tier, cost, Mathf.Max(1, tier), pre, desc);
        t.unlockNote = unlock;
        return t;
    }

    static Tech InPool(this Tech t, ResearchPool p) { t.poolOverride = (int)p; return t; }
    static Tech Start(this Tech t) { t.starting = true; return t; }
    // Not Tech.With: With() rewrites every effect field and the unlock note, so it would wipe them.
    static Tech Range(this Tech t, float r) { t.rangeMult = r; return t; }

    public static void AddTo(List<Tech> all)
    {
        // ================= SOCIETY =================
        all.Add(N("SO_ROADS", "Surface Roads", TechBranch.Logistics, 1, 40, null,
            "Graded roads between settlements. Materials travel four times faster along them; cities joined by road build faster and reward specialising.",
            "Unlocks the Road tool in the surface toolbox.").Start());
        all.Add(N("SO_STORAGE", "Bulk Storage", TechBranch.Logistics, 1, 50, null,
            "Standardised containers and yards. A planetary capitol holds 5,000 of each material before any yards are added.",
            "Unlocks the 1×1 Storage Facility: +1,000 storage and +1 Labor each.").Start());
        // City limits (2026-12-09): 6 tiles from the seat to start, +1 per Power Transmission tech, never more
        // than DesignBalance.capitalRangeCap (10) with the Planetary Administration included; each also cuts
        // transmission loss (CapitalRange.LossScale). Was "Civic Planning" — the ids stay SO_CIVIC1..4 so
        // saved research (and FactionResearch's rivals) still apply; only the words changed.
        string prev = null;
        for (int i = 1; i <= 4; i++)
        {
            var t = N("SO_CIVIC" + i, "Power Transmission " + Roman(i), TechBranch.Logistics, Mathf.Min(3, 1 + i / 2),
                40 + 45 * i, prev == null ? new[] { "SO_ROADS" } : new[] { prev },
                "Better lines, transformers and switching carry a city's power further from its seat for less.",
                $"+1 tile city limits (power reach; from {DesignBalance.Current.capitalRange}, at most {DesignBalance.Current.capitalRangeCap}) " +
                $"and -{DesignBalance.Current.transmissionLossCutPerTech * 100f:0}% transmission loss.");
            t.capitalRange = 1;
            all.Add(t);
            prev = t.id;
        }
        all.Add(N("SO_HUB", "Logistics Hubs", TechBranch.Logistics, 2, 120, new[] { "SO_CIVIC1", "SO_STORAGE" },
            "Depots that run their own crews: building can reach out from them as it does from a capital.",
            "Unlocks the Logistics Hub: a substation that carries the city limits further."));
        prev = "SO_ROADS";
        for (int i = 1; i <= 3; i++)
        {
            var t = N("SO_LOGI" + i, "Logistics Networks " + Roman(i), TechBranch.Logistics, Mathf.Min(3, i), 70 + 60 * i, new[] { prev },
                "Scheduling and freight standards between connected cities.",
                "+5% of trade partners' stock a world can draw on without importing.");
            t.shareBonus = 0.05f;
            all.Add(t);
            prev = t.id;
        }
        all.Add(N("SO_CARGO", "Cargo Haulers", TechBranch.Logistics, 2, 130, new[] { "SO_LOGI1" },
            "Bulk freighters for moving materials between worlds.", "Imports between your worlds arrive 25% sooner; prerequisite for trade routes."));
        all.Add(N("SO_TRADE", "Interstellar Trade Routes", TechBranch.Logistics, 3, 240, new[] { "SO_CARGO", "SO_LOGI2" },
            "Standing freight lanes between your star systems.", "Open trade routes between worlds in different systems (Inspector): +5% output each per route, and they lend each other crews."));
        all.Add(N("SO_ADMIN", "Planetary Administration", TechBranch.Logistics, 3, 320, new[] { "SO_CIVIC3", "SO_LOGI2" },
            "A seat of government for a whole world. Limited: one per empire.",
            $"Unlocks the Planetary Administration (limited): +3 tiles of city limits on its world (at most {DesignBalance.Current.capitalRangeCap})."));
        // NEW CITIES (2026-12-09). Mid-tier, beside the Logistics Hub on the Power Transmission line: the
        // other way to build past the capital's reach. A Town (no tech) is the cheap start of a city that
        // has to grow into this; the tech lets a City Center be placed outright.
        all.Add(N("SO_CITYCENTER", "Urban Charters", TechBranch.Logistics, 2, 200, new[] { "SO_CIVIC2" },
            "Charters, planners and a civic hall: a second city founded properly rather than grown from a town.",
            "Unlocks the City Center: a new city's seat, nearly a Planet Capitol, with full city limits (power reach) around it."));

        // ================= ENGINEERING — hulls =================
        all.Add(N("EN_HULL1", "Corvette Hulls", TechBranch.Hulls, 1, 40, null,
            "The basic warship frame every navy starts from.", "Designer: Corvette and Scout hulls.").Start());
        all.Add(N("EN_HULL2", "Light Combat Hulls", TechBranch.Hulls, 1, 90, new[] { "EN_HULL1" },
            "Dedicated gun and launcher platforms.", "Designer: Missile/Torpedo Boat and Gunship hulls."));
        all.Add(N("EN_HULL3", "Destroyer Hulls", TechBranch.Hulls, 2, 140, new[] { "EN_HULL2" },
            "Long, armoured screening hulls.", "Designer: Destroyer hull."));
        all.Add(N("EN_HULL4", "Cruiser Hulls", TechBranch.Hulls, 2, 200, new[] { "EN_HULL3" },
            "The first hull big enough to command a fleet.", "Designer: Cruiser hull (flagship)."));
        all.Add(N("EN_HULL5", "Battleship Hulls", TechBranch.Hulls, 3, 300, new[] { "EN_HULL4" },
            "Capital ships built around their guns.", "Designer: Battleship hull (flagship)."));
        all.Add(N("EN_HULL6", "Dreadnought Hulls", TechBranch.Hulls, 3, 420, new[] { "EN_HULL5" },
            "Too big for most shipyards to hold.", "Designer: Dreadnought hull (flagship)."));
        all.Add(N("EN_HULL7", "Titan Hulls", TechBranch.Hulls, 3, 600, new[] { "EN_HULL6", "EN_FLEET2" },
            "A mobile fortress that commands by presence.", "Designer: Titan hull (flagship)."));
        for (int i = 1; i <= 3; i++)
        {
            var t = N("EN_FLEET" + i, "Fleet Logistics " + Roman(i), TechBranch.Hulls, i, 90 + 90 * i,
                i == 1 ? new[] { "EN_HULL2" } : new[] { "EN_FLEET" + (i - 1), i == 2 ? "EN_HULL4" : "EN_HULL5" },
                "Supply trains, command staff and spares for bigger fleets.",
                i == 2 ? "+support capacity and designer interior space; Cruisers may serve as support ships."
                : i == 3 ? "+support capacity and designer interior space; Battleships may serve as support ships (escorts for dreadnoughts and titans)."
                : "+support capacity per flagship and +interior space in the designer.");
            t.fleetLogistics = 1;
            all.Add(t);
        }
        all.Add(N("EN_FOUNDRY", "Orbital Foundry Complex", TechBranch.Hulls, 3, 360, new[] { "EN_HULL4", "I3" },
            "A shipyard district that feeds every slipway in the system. Limited: one per empire.",
            "Unlocks the Orbital Foundry (limited): +2 build power at every shipyard."));

        // ================= ENGINEERING — weapons, bays =================
        all.Add(N("EN_AUTOCANNON", "Autocannons", TechBranch.Weapons, 1, 60, null,
            "Rapid-fire kinetic guns. Ballistic starting weapon.", "Designer: Autocannon."));
        all.Add(N("EN_RAILGUN", "Railguns", TechBranch.Weapons, 2, 160, new[] { "EN_AUTOCANNON" },
            "Magnetically driven slugs: long range, hard hits, poor against fast targets.", "Designer: Railgun (and spinal railgun)."));
        all.Add(N("EN_KINETIC2", "Hardened Penetrators", TechBranch.Weapons, 2, 150, new[] { "EN_AUTOCANNON" },
            "Better rounds for the guns you already have.", "Kinetic weapons +15% damage (keeps the starting weapon viable)."));
        all.Add(N("EN_MISSILE", "Missiles", TechBranch.Weapons, 1, 60, null,
            "Guided launchers. Launcher starting weapon.", "Designer: Missile launcher."));
        all.Add(N("EN_TORPEDO", "Torpedoes", TechBranch.Weapons, 2, 170, new[] { "EN_MISSILE" },
            "Slow, heavy warheads that break capital ships.", "Designer: Torpedo tube; with Hangar Bays, the Bomber squadron hull."));
        all.Add(N("EN_WARHEAD2", "Shaped Warheads", TechBranch.Weapons, 2, 150, new[] { "EN_MISSILE" },
            "More of each blast goes where it should.", "Explosive weapons +15% damage."));
        // 2026-12-09: Hangar Bays unlock carriers and their craft TOGETHER — before it, the designer hides the
        // Fighter and Bomber Squadron hulls and the Carrier role, and the shipyard offers no Fighter. The
        // Bomber also needs Torpedoes or Ion Cannons (HullBalance.unlockAnyOf).
        all.Add(N("EN_HANGAR", "Hangar Bays", TechBranch.Weapons, 2, 190, new[] { "EN_HULL4" },
            "Launch and recover fighter and bomber squadrons.",
            "Carrier role (Cruiser hull), the Fighter Squadron hull and — with Torpedoes or Ion Cannons — the Bomber Squadron hull (designer), the Hangar Bay component (capital and carrier hulls), and the Fighter and Carrier in the shipyard (the Carrier also needs Battleship Hulls)."));
        all.Add(N("EN_PLANETBUSTER", "Planetcracker Ordnance", TechBranch.Weapons, 3, 520, new[] { "EN_TORPEDO", "EN_HULL5" },
            "Weapons that damage a world itself. Nothing else meaningfully dents a planet.", "Designer: Planetcracker (planet-busting weapon)."));
        all.Add(N("EN_BOMBARD", "Orbital Bombardment", TechBranch.Weapons, 2, 180, new[] { "EN_RAILGUN" },
            "Mass drivers aimed at the ground. Wrecks cities and buildings; barely scratches the planet.", "Designer: Bombardment Battery."));
        all.Add(N("EN_FLAK", "Flak Batteries", TechBranch.Defense, 1, 80, new[] { "EN_AUTOCANNON" },
            "Airburst screens against fighters and bombers.", "Designer: Flak Battery."));
        all.Add(N("EN_PDC", "Point Defense Cannons", TechBranch.Defense, 2, 120, new[] { "EN_FLAK" },
            "Close-in guns that shoot down missiles and torpedoes.", "Designer: Point Defense Cannon."));
        all.Add(N("EN_ARMOR1", "Composite Armor", TechBranch.Defense, 1, 40, null,
            "Layered hull plating.", "Designer: Composite Armor.").Start());
        all.Add(N("EN_ARMOR2", "Reactive Armor", TechBranch.Defense, 2, 140, new[] { "EN_ARMOR1" },
            "Plates that answer a kinetic hit with a blast of their own.", "Designer: Reactive Armor (strong vs kinetic)."));
        all.Add(N("EN_ARMOR3", "Ablative Armor", TechBranch.Defense, 2, 140, new[] { "EN_ARMOR1" },
            "Boils away under beam fire instead of melting through.", "Designer: Ablative Armor (strong vs energy)."));
        all.Add(N("EN_ARMOR4", "Spaced Armor", TechBranch.Defense, 2, 140, new[] { "EN_ARMOR1" },
            "Gaps that make warheads detonate early.", "Designer: Spaced Armor (strong vs explosives)."));
        // 2026-12-09: a starting tech — construction ships are basic. (An older campaign that never
        // researched it gets the hull and bay when it does.)
        all.Add(N("EN_CONBAY", "Construction Bays", TechBranch.Hulls, 1, 70, new[] { "EN_HULL1" },
            "Crews and fabricators that build where the ship is.",
            "Designer: Construction Ship hull and Construction Bay (lends Labor to the world it docks at).").Start());
        // CARGO (2026-12-09): early and cheap, in BOTH pools — twins (TwinOf), so whichever is researched
        // first completes the other. Either unlocks the Cargo Ship hull, the Cargo Bay and the Transport.
        all.Add(N("EN_CARGOBAY", "Cargo Bays", TechBranch.Hulls, 1, 50, new[] { "EN_HULL1" },
            "Holds, cranes and handling gear for hauling goods between worlds.",
            "Designer: Cargo Ship hull and Cargo Bay. Shipyard: Transport. (Same discovery as Freight Haulage.)"));
        all.Add(N("SO_CARGOBAY", "Freight Haulage", TechBranch.Logistics, 1, 50, new[] { "SO_STORAGE" },
            "Standard containers and loading crews that make a hold worth filling.",
            "Designer: Cargo Ship hull and Cargo Bay. Shipyard: Transport. (Same discovery as Cargo Bays.)"));
        all.Add(N("EN_MINEBAY", "Mining Bays", TechBranch.Hulls, 1, 70, new[] { "EN_HULL1" },
            "Asteroid cutters and ore holds.", "Designer: Mining Bay."));
        all.Add(N("EN_FACTBAY", "Factory Bays", TechBranch.Hulls, 2, 150, new[] { "EN_CONBAY" },
            "A small factory that travels.", "Designer: Factory Bay."));
        all.Add(N("EN_DEEPCORE", "Deep Core Mining", TechBranch.Hulls, 3, 300, new[] { "EN_MINEBAY", "X8" },
            "Mine the world itself, not its surface.", "Unlocks the Deep Core Mine: harvests World Material."));

        // ================= PHYSICS — sensors, FTL, energy, shields, thrusters, power =================
        prev = null;
        for (int i = 1; i <= 4; i++)
        {
            var t = N("PH_SENS" + i, "Sensors " + Roman(i), TechBranch.Sensors, Mathf.Min(3, i), i == 1 ? 40 : 60 + 70 * i,
                prev == null ? null : new[] { prev },
                "Wider sensor coverage pushes back the fog of war and speeds every survey.",
                i >= DesignBalance.Current.resurveySensorTier ? "+20% sensor range, +10% survey speed. Re-survey worlds for new anomalies."
                : "+20% sensor range, +10% survey speed.");
            t.sensorRange = DesignBalance.Current.sensorRangePerTech;
            t.surveySpeed = 0.10f;
            t.sensorTier = i;
            if (i == 1) { t.starting = true; t.unlockNote += " Designer: Science Ship hull."; }
            all.Add(t);
            prev = t.id;
        }
        all.Add(N("PH_DEEPARRAY", "Deep Space Array", TechBranch.Sensors, 3, 360, new[] { "PH_SENS3" },
            "A planet-sized ear. Limited: one per empire.", "Unlocks the Deep Space Array (limited): +50% sensor range empire-wide."));
        // FTL METHODS (2026-12-10, Systems/FtlRules.cs / FtlTravel.cs). The method picked at game setup is
        // granted (EmpireStart); the rest are mid- to late-game research. Without one, ships still cross
        // between the stars at sublight — slowly. Each keeps its old +15% travel range (in-system reach;
        // only your best method counts, TechManager.Recompute). Jump Drive and Wormhole Generators are twinned
        // with the Exploration line's Jump Drives / Wormhole Cartography. Ids are saved: never rename.
        all.Add(N("PH_FTL_LANE", "Hyperlane Navigation", TechBranch.Propulsion, 2, 240, new[] { "PH_SENS2" },
            "Chart the natural lanes between nearby stars and ride them. Starting FTL option.",
            "FTL: Hyper Drive in the designer — fast travel along charted hyperlanes. Science Ships with Survey Scopes can scan a system for its lanes; your systems reveal theirs over time.").Range(0.15f));
        all.Add(N("PH_FTL_JUMP", "Jump Drive", TechBranch.Propulsion, 2, 320, new[] { "PH_PWR_FUSION" },
            "Fold space around the hull and step across. Starting FTL option.",
            "FTL: Jump Drive in the designer — charge for days, then teleport to any point within jump range.").Range(0.15f));
        all.Add(N("PH_FTL_WORM", "Wormhole Generators", TechBranch.Propulsion, 3, 420, new[] { "PH_FTLD2" },
            "Hold a wormhole open between two gates. Starting FTL option.",
            "FTL: Construction Ships build Wormhole Gates — any ship steps from one of your gates to another, no drive needed.").Range(0.15f));
        all.Add(N("PH_FTL_FLING", "Fling Beacons", TechBranch.Propulsion, 3, 440, new[] { "PH_FTLD2" },
            "Throw ships across the dark from a beacon. Starting FTL option.",
            "FTL: Construction Ships build Fling Beacons — any ship in that system can be flung to any point, for Energy that grows with distance.").Range(0.15f));
        all.Add(N("PH_FTL_WARP", "Warp Drive", TechBranch.Propulsion, 3, 520, new[] { "PH_FTLD3", "PH_PWR_AM" },
            "Bend space ahead and behind: fast, straight, and no turning back until you drop out.",
            "FTL: Warp Coil in the designer — charge (bigger coil cores charge faster), then fly a very fast straight line; no course changes until it drops out.").Range(0.15f));
        // FTL TIERS (ids kept from the ac212df class ladder): FTL II..V improve EVERY method you own — drive
        // rating per tile, jump reach, charge time, lane / warp / fling speed (DesignBalance lists, FtlRules).
        // "Warp"/"Jump" in the names pick the icons.
        all.Add(N("PH_FTLD2", "FTL Field Efficiency (FTL II)", TechBranch.Propulsion, 2, 220, new[] { "PH_PWR_FUSION" },
            "Fusion-fed drive fields that waste less of themselves.",
            "FTL II: drive tiles count x1.25, jumps reach further, charges 10% shorter, lanes and warp 20% faster."));
        all.Add(N("PH_FTLD3", "Warp Miniaturisation (FTL III)", TechBranch.Propulsion, 2, 300, new[] { "PH_FTLD2", "PH_THR_ION" },
            "Smaller coils, the same field: small hulls get full use of a drive.",
            "FTL III: drive tiles count x1.5, longer jumps, charges 20% shorter, lanes and warp 40% faster."));
        all.Add(N("PH_FTLD4", "Integrated Warp Fields (FTL IV)", TechBranch.Propulsion, 3, 420, new[] { "PH_FTLD3", "PH_PWR_AM" },
            "The field is woven into the hull itself.",
            "FTL IV: longer jumps, charges 35% shorter, lanes and warp 70% faster."));
        all.Add(N("PH_FTLD5", "Deep Jump Coils (FTL V)", TechBranch.Propulsion, 3, 520, new[] { "PH_FTLD4" },
            "Antimatter-fed coils that throw the field across light-years.",
            "FTL V: drive tiles count x1.75, the longest jumps, charges halved, lanes and warp twice as fast."));
        all.Add(N("PH_LASER", "Lasers", TechBranch.Weapons, 1, 60, null,
            "Coherent light: very accurate, never perfect. Energy starting weapon.", "Designer: Laser.").InPool(ResearchPool.Physics));
        all.Add(N("PH_LASER2", "Focused Lasers", TechBranch.Weapons, 2, 150, new[] { "PH_LASER" },
            "Tighter beams for the guns you already have.", "Energy weapons +15% damage.").InPool(ResearchPool.Physics));
        all.Add(N("PH_ION", "Ion Cannons", TechBranch.Weapons, 2, 180, new[] { "PH_LASER" },
            "Particle streams that strip shields and overload power systems.",
            "Designer: Ion Cannon (strong vs shields; ionizes its target: slower energy weapons and drives, FTL offline for days); with Hangar Bays, the Bomber squadron hull.").InPool(ResearchPool.Physics));
        all.Add(N("PH_SHIELD1", "Deflector Shields", TechBranch.Defense, 1, 90, new[] { "PH_SENS1" },
            "Field projectors that absorb incoming fire.", "Designer: Shield Generator.").InPool(ResearchPool.Physics));
        all.Add(N("PH_SHIELD2", "Shield Harmonics", TechBranch.Defense, 2, 170, new[] { "PH_SHIELD1" },
            "Shields that recover between hits.", "Designer: Shield Capacitor (faster regeneration).").InPool(ResearchPool.Physics));
        all.Add(N("PH_PD", "Tracking Point Defense", TechBranch.Defense, 1, 90, new[] { "PH_SENS1" },
            "Fire-control that follows anything fast enough to matter.", "Designer: Tracking PD.").InPool(ResearchPool.Physics));

        all.Add(N("PH_THR_CHEM", "Chemical Thrusters", TechBranch.Propulsion, 1, 30, null,
            "Good speed and evasion; thirsty.", "Designer: Chemical Thruster.").Start());
        all.Add(N("PH_THR_ROCKET", "Improved Rocketry", TechBranch.Propulsion, 1, 70, new[] { "PH_THR_CHEM" },
            "Better chemistry, same idea.", "Designer: Improved Chemical Thruster."));
        all.Add(N("PH_THR_NTR", "Nuclear Thermal Rockets", TechBranch.Propulsion, 2, 130, new[] { "PH_THR_ROCKET", "PH_PWR_FISSION" },
            "A reactor heats the propellant.", "Designer: Nuclear Thermal Thruster."));
        all.Add(N("PH_THR_ELEC", "Electrothermal Thrusters", TechBranch.Propulsion, 2, 130, new[] { "PH_THR_ROCKET" },
            "Arc-heated propellant: an intermediate step to ion drives.", "Designer: Electrothermal Thruster."));
        all.Add(N("PH_THR_ION", "Ion Thrusters", TechBranch.Propulsion, 2, 160, new[] { "PH_THR_ELEC" },
            "Nearly free to run, slow to accelerate.", "Designer: Ion Thruster."));
        all.Add(N("PH_THR_PLASMA", "Plasma Thrusters", TechBranch.Propulsion, 3, 240, new[] { "PH_THR_ION", "PH_PWR_FUSION" },
            "Moderate supply, good efficiency.", "Designer: Plasma Thruster."));
        all.Add(N("PH_THR_AM", "Antimatter Drive", TechBranch.Propulsion, 3, 380, new[] { "PH_THR_PLASMA", "PH_PWR_AM" },
            "Enormous thrust from a pinch of fuel.", "Designer: Antimatter Drive."));
        all.Add(N("PH_THR_GRAV", "Gravitic Drive", TechBranch.Propulsion, 3, 480, new[] { "PH_THR_AM" },
            "Fall in any direction you like.", "Designer: Gravitic Drive."));

        all.Add(N("PH_PWR_FISSION", "Fission Reactors", TechBranch.Power, 1, 30, null,
            "Cheap, reliable, modest output.", "Designer: Fission Reactor.").Start());
        all.Add(N("PH_PWR_FUSION", "Fusion Reactors", TechBranch.Power, 2, 150, new[] { "PH_PWR_FISSION" },
            "More power per tonne.", "Designer: Fusion Reactor."));
        all.Add(N("PH_PWR_AM", "Antimatter Reactors", TechBranch.Power, 3, 300, new[] { "PH_PWR_FUSION" },
            "Huge output; expensive to fuel.", "Designer: Antimatter Reactor."));
        all.Add(N("PH_PWR_ZPE", "Zero Point Energy", TechBranch.Power, 3, 520, new[] { "PH_PWR_AM" },
            "Power from the vacuum itself.", "Designer: Z.P.E. Core."));
        all.Add(N("PH_SCIENCE", "Science Modules", TechBranch.Sensors, 1, 60, new[] { "PH_SENS1" },
            // 2026-12-10: a starting tech, so the standard Science Ship carries its Survey Scopes (an older
            // campaign is granted it on load, CoreSystems.Apply).
            "Receiver dishes and survey telescopes.", "Designer: Survey Scopes, on the Sensors tab (survey speed, anomaly discovery chance).").Start());

        // ================= SPECIALISED RESEARCH (2026-12-09) =================
        // One building per field. Labs and Research Centres still make GENERAL research, shared out by
        // the empire's focus; these make most of their output in ONE field, which is how a player leans
        // an empire toward a field with buildings rather than only with the focus sliders. Two of them
        // need a second field's groundwork, so they sit on the boundary between wedges in the tree.
        all.Add(N("PH_ACCEL", "Particle Accelerators", TechBranch.Science, 2, 160, new[] { "S2" },
            "Collider rings miles across, for the physics a bench lab cannot reach.",
            "Unlocks the Particle Accelerator: Physics research (with some Engineering).").InPool(ResearchPool.Physics));
        all.Add(N("EN_PROVING", "Proving Grounds", TechBranch.Industry, 2, 160, new[] { "F1", "S2" },
            "Test ranges, wind tunnels and crash halls where prototypes are broken on purpose.",
            "Unlocks the Proving Grounds: Engineering research (with some Physics).").InPool(ResearchPool.Engineering));
        all.Add(N("SO_INSTITUTE", "Cultural Institutes", TechBranch.Logistics, 2, 160, new[] { "SO_CIVIC1", "S2" },
            "Archives, universities and think-tanks that study how a civilisation runs itself.",
            "Unlocks the Cultural Institute: Society research.").InPool(ResearchPool.Society));

        // ================= SUPPORT BUILDINGS (2026-12-09, SupportBuildings.cs) =================
        // Each support class has its own unlock (the Refinery keeps "I2" Refineries from the original tree);
        // REACH and EFFICIENCY are shared by all three, one line each, so a player who invests in support
        // networks gets them for mines, plants and farms alike rather than buying the same idea three times.
        all.Add(N("PH_GRIDDIST", "Switchyards", TechBranch.Power, 1, 60, new[] { "PH_PWR_FISSION" },
            "Switching stations and busbars that let a cluster of plants run as one.",
            "Unlocks Power Distribution: the power plants' support building (+20% to plants in its area)."));
        all.Add(N("AG_IRRIGATION", "Irrigation Networks", TechBranch.Expansion, 1, 60, null,
            "Pumps, channels and scheduled watering for the colony's fields.",
            "Unlocks the Irrigation Hub: Farmland's support building (+20% to farms in its area)."));
        prev = "F1";
        for (int i = 1; i <= SupportBuildings.MaxTier; i++)
        {
            string area = i == 1 ? "a square 1 tile all round (the corners filled in)" : $"a square {i} tiles all round";
            var t = N(SupportBuildings.ReachTechs[i - 1], "Support Reach " + Roman(i), TechBranch.Industry,
                i == 1 ? 1 : i <= 3 ? 2 : 3, 60 + 60 * i, new[] { prev },
                "Longer runs of pipe, conveyor and cable carry a support building's service further from it.",
                $"Refineries, Power Distribution hubs and Irrigation Hubs reach {area}.");
            all.Add(t);
            prev = t.id;
        }
        prev = "F1";
        for (int i = 1; i <= SupportBuildings.StrengthTechs.Length; i++)
        {
            float pct = (SupportBuildings.BaseBonus + SupportBuildings.BonusPerStrengthTech * i) * 100f;
            var t = N(SupportBuildings.StrengthTechs[i - 1], "Support Efficiency " + Roman(i), TechBranch.Industry,
                i == 1 ? 1 : i == 2 ? 2 : 3, 70 + 70 * i, new[] { prev },
                "Better smelters, switchgear and pumps: each support building does more for what it serves.",
                $"Support buildings boost their targets +{pct:0}% (from +{SupportBuildings.BaseBonus * 100f:0}%).");
            all.Add(t);
            prev = t.id;
        }
        // Geothermal plants (2026-12-09): no longer free from turn one. Early and cheap, off Applied Materials.
        all.Add(N("EN_GEOTHERMAL", "Geothermal Tapping", TechBranch.Industry, 1, 50, new[] { "F1" },
            "Bore casings and heat exchangers that survive the crust's own heat.",
            "Unlocks the Geothermal Plant (only on worlds with geothermal activity).").InPool(ResearchPool.Engineering));

        // ================= HIDDEN RARE TECHNOLOGIES =================
        Hidden(all, "HID_CRYSTAL", "Crystalline Armor", ResearchPool.Engineering,
            "Lattice armour grown, not forged. Shrugs off energy weapons.",
            "Designer: Crystalline Armor.", "Found in Xenocryst samples.",
            () => ResearchManager.IsDiscovered(OreType.Xenocryst));
        Hidden(all, "HID_LIVING", "Living Armor", ResearchPool.Society,
            "A hull skin that heals itself.", "Designer: Living Armor (regenerates).",
            "Your ecologists and armourers compared notes.",
            () => TechManager.IsResearched("X14") && TechManager.IsResearched("EN_ARMOR3"));
        Hidden(all, "HID_LUMEN", "Lumen Hulls", ResearchPool.Physics,
            "Hulls built around their own shield emitters — the reward for heavy energy investment.",
            "Designer: Lumen hull bonus (+shields, +energy weapon damage) on any hull.",
            "Your heavy shield and energy research converged.",
            () => CountResearched("PH_SHIELD1", "PH_SHIELD2", "PH_LASER2", "PH_ION", "PH_PWR_FUSION") >= 4);
        Hidden(all, "HID_MONOLITH", "Monolith Armor Hull", ResearchPool.Engineering,
            "Dreadnought-style slab armour that any capital hull can carry.",
            "Designer: Monolith Plating.", "You built a dreadnought.",
            () => PlayerHas(UnitType.Dreadnought));
        Hidden(all, "HID_STEALTH", "Phase Cloaking", ResearchPool.Physics,
            "If your sensors can see that far, you can learn to not be seen.",
            "Designer: Phase Cloak.", "Your deep sensors noticed how they could be fooled.",
            () => TechManager.IsResearched("PH_SENS4"));
        Hidden(all, "HID_ZPELINK", "ZPE-Linked Reactors", ResearchPool.Physics,
            "Reactors that share one vacuum well across a fleet.",
            "Designer: Linked Z.P.E. Core.", "Zero point research suggested a link.",
            () => TechManager.IsResearched("PH_PWR_ZPE"));
        Hidden(all, "HID_ALIEN", "Xeno-Derived Components", ResearchPool.Engineering,
            "Parts reverse-engineered from another species' wreckage.",
            "Designer: Xeno Weapon Mount.", "Studied from alien debris.", null);
    }

    static void Hidden(List<Tech> all, string id, string name, ResearchPool pool, string desc, string unlock,
        string hint, System.Func<bool> when)
    {
        var t = N(id, name, TechBranch.Hidden, 3, 280, null, desc, unlock).InPool(pool);
        t.hidden = true;
        t.revealWhen = when;
        t.revealHint = hint;
        all.Add(t);
    }

    static int CountResearched(params string[] ids)
    {
        int n = 0;
        foreach (var id in ids) if (TechManager.IsResearched(id)) n++;
        return n;
    }

    static bool PlayerHas(UnitType type)
    {
        var um = UnitManager.Instance;
        if (um == null) return false;
        foreach (var u in um.Units)
            if (u != null && u.type == type && u.owner == FactionManager.Player) return true;
        return false;
    }

    // ---- TWINS: the original tree and the core-systems tree overlap in places ----------------------
    // The same discovery reached from either tree. Researching one COMPLETES the other when that one's
    // own requirements are met and it isn't much dearer; otherwise it gives the other insight (a discount)
    // instead — see TechManager.CompleteTwin. Either way there is never a full second bill for the same
    // idea, and never a free skip up a chain.
    static readonly string[][] Twins =
    {
        new[] { "W1", "EN_AUTOCANNON" },     // Ballistics / Autocannons (70 / 60)
        new[] { "W3", "PH_SHIELD1" },        // Energy Shields / Deflector Shields (140 / 90)
        new[] { "W4", "PH_PD" },             // Point-Defence Grids / Tracking Point Defense (160 / 90)
        new[] { "F2", "PH_PWR_FUSION" },     // Fusion Power / Fusion Reactors (80 / 150)
        new[] { "E1", "PH_THR_ION" },        // Ion Drives / Ion Thrusters (60 / 160)
        new[] { "S1", "PH_SENS2" },          // Deep Sensors / Sensors II (70 / 200)
        new[] { "E4", "PH_FTL_JUMP" },       // Jump Drives / Jump Drive (280 / 200)
        new[] { "E7", "PH_FTL_WORM" },       // Wormhole Cartography / Wormhole Generators (420 / 200)
        new[] { "EN_CARGOBAY", "SO_CARGOBAY" }, // Cargo Bays / Freight Haulage (50 / 50), 2026-12-09
    };

    public static string TwinOf(string id)
    {
        foreach (var p in Twins)
        {
            if (p[0] == id) return p[1];
            if (p[1] == id) return p[0];
        }
        return null;
    }

    /// Researched — or its twin is (TwinOf: the same discovery from the other pool). Gates read this.
    public static bool Has(string id)
    {
        if (string.IsNullOrEmpty(id)) return true;
        if (TechManager.IsResearched(id)) return true;
        string twin = TwinOf(id);
        return twin != null && TechManager.IsResearched(twin);
    }

    /// 2026-12-09: catalogue classes behind the designer's new gates — the Fighter and the Carrier with the
    /// squadrons (Hangar Bays), the Transport with the Cargo Ship (Cargo Bays). Deliberately NOT in HullTechFor:
    /// GrantFlownHulls would hand a pre-core-systems campaign the whole cruiser chain for flying Fighters.
    public static string CatalogueTechFor(UnitType t)
    {
        switch (t)
        {
            case UnitType.Fighter: return "EN_HANGAR";
            case UnitType.Carrier: return "EN_HANGAR";       // fields strike craft; still needs Battleship Hulls (HullTechFor) too
            case UnitType.Transport: return "EN_CARGOBAY";
            default: return null;
        }
    }

    /// Left out of the player's shipyard lists: design-only classes, and classes whose tech isn't in yet.
    public static bool CatalogueHidden(UnitType t)
    {
        var info = UnitDatabase.Get(t);
        if (info == null || info.designOnly) return true;
        if (GameMode.DevMode) return false;
        string tech = CatalogueTechFor(t);
        return tech != null && !Has(tech);
    }

    /// The hull tech a catalogue warship needs (one progression path for designs and the catalogue).
    public static string HullTechFor(UnitType t)
    {
        switch (t)
        {
            case UnitType.FighterII:
            case UnitType.FighterIII: return "EN_HULL2";   // the models the Missile Boat / Gunship hulls use
            case UnitType.Frigate: return "EN_HULL3";
            case UnitType.Cruiser: return "EN_HULL4";
            case UnitType.Carrier: return "EN_HULL5";
            case UnitType.Dreadnought: return "EN_HULL6";
            default: return null;
        }
    }

    public static string Roman(int i)
    {
        switch (i) { case 1: return "I"; case 2: return "II"; case 3: return "III"; case 4: return "IV"; case 5: return "V"; default: return i.ToString(); }
    }
}
