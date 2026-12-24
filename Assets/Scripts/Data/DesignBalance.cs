using System;
using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// DESIGN BALANCE — every number the 2026-12-08 core-systems outline calls "tunable", in one place
//
// The outline says sizes, capacities and bonuses must stay data-driven "for easy balancing", and that
// the sandbox must be able to change them. So nothing in the new systems (capital range, storage, roads,
// research pools, hulls, roles, fleet logistics, planet HP) hard-codes its numbers: it reads them from
// DesignBalance.Current.
//
// Three layers, last wins:
//   1. the compiled defaults below (Defaults()),
//   2. Resources/design-balance.json, if a designer ships one (laid OVER the defaults with
//      FromJsonOverwrite, the RaceVfx pattern — a file that names one field changes one field),
//   3. the sandbox's live edits, which can be saved to persistentDataPath/design-balance.json and are
//      read back on the next start (SandboxWindow).
//
// Identifiers are STRINGS (hull "Cruiser", role "Carrier"), not enum ordinals: JsonUtility writes
// enums as ints, and a balance file whose meaning shifts when somebody inserts a hull is worse than none.
// ============================================================================================
[Serializable]
public class HullBalance
{
    public string id;               // HullClass name, e.g. "Cruiser"
    public string name;             // shown to the player
    public int size = 1;            // the outline's size number; drives grid, cost, HP and capacity
    public int minSize = 1, maxSize = 1;   // the designer's "editable size" range
    public bool flagship;           // may carry fleet-command components and lead a fleet
    public bool support = true;     // may join a fleet as a support ship from the start
    public string supportTech = ""; // tech that unlocks the support role on a flagship hull ("" = none)
    public string unlockTech = "";  // tech that makes the hull available ("" = available from the start)
    // 2026-12-09: research of which ANY ONE is ALSO needed (on top of unlockTech). Empty = none. The Bomber
    // squadron: Hangar Bays plus Torpedoes or Ion Cannons. A balance file from before reads as empty
    // (UpgradeOldFile v3 copies the defaults back in).
    public List<string> unlockAnyOf = new List<string>();
    // 2026-12-09: a strike-craft squadron (Fighter, Bomber): flown by its pilots, so it needs no Control Room
    // and has no control capacity rule. Every other hull must carry one (ShipDesign.HullNeedsControl).
    public bool squadron;
    // 2026-12-09 rebalance: tuned so a generated default design lands near the catalogue ship its hull
    // replaces (cost, hull, attack) — see ShipDesignStats.ToUnit. A flat base keeps the smallest hulls
    // from being paper.
    // 2026-12-14 Master Outline hull sizes: the hulls that grew (Destroyer .. Titan) carry these four per-size
    // rates scaled by sizeWeight, so a ship's HP, armour and hull price stay where they were (DesignBalance.Defaults).
    public float baseHp = 60f;
    public float hpPerSize = 70f;
    public float armorPerSize = 2.5f;
    public float baseSpeed = 6f;    // map units per day before thrusters
    public float baseEvasion = 0.10f;
    // 2026-12-14: float (was int) so a grown hull's scaled price per size point (Titan 7.5) is exact. A balance
    // file written with whole numbers reads the same.
    public float metalPerSize = 15, energyPerSize = 7;
    // 2026-12-14 Master Outline hull sizes (Destroyer 6 -> 8, Cruiser 10 -> 18, Battleship 16 -> 30, Dreadnought
    // 24 -> 42, Titan 30 -> 60): how much ONE size point of this hull counts in the formulas every hull shares —
    // hull mass (so speed and evasion), the base sensor, spinal mount damage, the FTL drive rating needed, build
    // time and build power, and "vs smaller / larger" size. 1 = one point. A grown hull carries old size / new
    // size (Titan 0.5), so the bigger number did not make it stronger, faster to need drives or slower to build.
    // DesignBalance.WeightedSize applies it. A balance file from before reads 1 here; UpgradeOldFile v8 writes the
    // defaults back.
    public float sizeWeight = 1f;
    public int baseComponents = 3;  // UNUSED since the freeform designer (2026-12-09): kept so old balance files still read. See interior.
    // Interior space (2026-12-09, freeform designer): the tiles of non-armour components a design of this
    // hull may hold. A fixed budget per hull CLASS — the size slider no longer changes it. Armour and the
    // hull frame use none. 0 = the built-in table (DesignBalance.InteriorOf), which is what a balance
    // file saved before this field existed reads as.
    public int interior;
    public bool hangarAllowed;      // hangar bays: capital and carrier hulls only
    // 2026-12-10 FTL progression (Systems/FtlRules.cs): the empire FTL level (1-5) from which this hull may jump
    // between stars, and whether it must carry FTL Drive parts to do so below ftlIntegratedLevel. ftlLevel 0 =
    // the built-in table (FtlRules.DefaultHullLevel / DefaultHullDrive), which is what an older file reads as.
    public int ftlLevel;
    public bool ftlDrive;
    public string modelType = "Scout";   // existing UnitType whose model draws this hull
    // 2026-12-15 CLASS LIMITS (Jacob: "how to parameterize each ship class so that when we are building a specific
    // ship type we have limitations on what exactly we can build"). On top of the gates the hull already has
    // (interior, hangarAllowed, flagship, squadron, SpinalMinSize), a per-class sheet the designer enforces
    // (ShipDesign.NewSystemAllowed / CanPlace / Problems, Data/ShipDesignLimits.cs) and shows as "Class limits":
    //   maxWeaponSystems  gun / missile / beam SYSTEMS (painted batteries; hangars and point defence not counted)
    //   maxHangarSystems  hangar systems (only where hangarAllowed)
    //   forbiddenKinds    ComponentKind names this class may not mount at all ("Shield", "Weapon", ...)
    // Same convention as `interior`: 0 = the built-in table (DesignBalance.DefaultWeaponSystems / ...), which
    // is what a balance file saved before these fields reads as; -1 = no limit. Systems, not tiles: tiles are
    // already capped by the interior budget, and a battery is one gun position however many tiles it has.
    public int maxWeaponSystems;
    public int maxHangarSystems;
    public List<string> forbiddenKinds = new List<string>();
}

[Serializable]
public class RoleBalance
{
    public string id;               // e.g. "Interceptor"
    public string name;
    public string hull;             // HullBalance.id this role belongs to
    public string blurb;
    public string unlockTech = "";  // tech that makes the role available in the designer ("" = with its hull; 2026-12-09: Carrier = Hangar Bays)
    // Modest bonuses, as fractions (0.10 = +10%). The outline: "typically 5–15%".
    public float damage, accuracy, evasion, speed, sensors, hp, armor, shields, shieldRegen;
    public float pointDefense, range, fireRate, tracking, hangar, command;
    public float damageVsSmall, damageVsLarge, accuracyVsSmall;
    public float fleetAura;         // titans: a small bonus to every ship in the fleet
}

[Serializable]
public class DesignBalanceData
{
    // ---- Version of these defaults -----------------------------------------------------------------
    // Bumped when a compiled default changes in a way a sandbox file SAVED BEFORE the change must not keep
    // overriding (SaveUser writes every field, so an old file pins every old default). Reload resets the
    // fields named in UpgradeOldFile when a file is older than this. 0 = a file written before versions.
    //   1 (2026-12-09): capital range 6 + 2 soft band -> 6 total (softBand 0), capitalRangeCap 10.
    //   2 (2026-12-09): every hull / role unlockTech reset to the defaults (hull gates).
    //   3 (2026-12-09): Fighter / Bomber squadron split — hull squadron + unlockAnyOf, Fighter name, Strike role's hull.
    //   4 (2026-12-10): Science / Construction interior 20 / 24 -> 10; new Scout hull + Explorer role (RestoreMissing).
    //   5 (2026-12-10): FTL progression — every hull's ftlLevel / ftlDrive from the defaults.
    //   6 (2026-12-10): FTL methods — ftlDrivePerSize, ftlJumpRange, ftlSpeedMult from the defaults.
    //   7 (2026-12-14): building OUTSIDE the city limits allowed at a penalty (outsideFirstTilePenalty,
    //      outsidePenaltyGrowth, outsideZeroTiles); the soft band (softBand / softOutputMult / softCostMult) retired.
    //   8 (2026-12-14): Master Outline hull sizes — Destroyer .. Titan get the new size, range, sizeWeight and
    //                   per-size HP / armour / price from the defaults.
    public int balanceVersion = DesignBalance.Version;

    // ---- City limits / power reach (outline §2; build range and power grid merged 2026-12-09) ---------
    // 2026-12-09: "shrink it to 6 grid lengths out from the sides ... hard cap 10 for range after tech
    // upgrades". 6 is now the WHOLE reach by default (no soft band); Power Transmission I-IV (ids SO_CIVIC1-4,
    // once "Civic Planning") add +1 each and the Planetary Administration +3, but a seat never reaches past
    // capitalRangeCap. Since the merge the reach is a CIRCLE (CapitalRange): radius = range + half the
    // seat's footprint, from the footprint's centre — and it is also where the city's grid lights the ground.
    public int capitalRange = 6;            // city limits in tiles past the seat's footprint (Euclidean circle)
    public int capitalRangePerTech = 1;     // each Power Transmission tech
    public int capitalRangeCap = 10;        // the most a seat's hard range can ever be, techs and Administration included
    // OUTSIDE THE CITY LIMITS (2026-12-14, Jacob — reverses the 12-09 "refused outside, soft band 0"):
    // "Allow at -20%/tile, and the penalty should increase the further away you get from what is needed,
    // to the point of non-function." A building d tiles past the nearest circle produces
    //     max(0, 1 - outsideFirstTilePenalty * d - outsidePenaltyGrowth * d * (d - 1))
    // = 80% at 1 tile, 50% at 2, 10% at 3, 0% (non-functional) at 4 — and never anything from
    // outsideZeroTiles out, whatever the curve says (0 = only where the curve itself reaches zero).
    // CapitalRange.OutsideMult. Replaces the soft band (softBand / softOutputMult / softCostMult, removed
    // the same day: JsonUtility ignores those keys in an older saved file).
    public float outsideFirstTilePenalty = 0.20f;   // output lost on the first tile past the limits
    public float outsidePenaltyGrowth = 0.05f;      // how much steeper each further tile is (the d*(d-1) term)
    public int outsideZeroTiles = 4;                // output is 0 from this many tiles out (0 = where the curve hits 0)
    public int extenderRange = 3;           // UNUSED since 2026-12-13 (the Logistics Hub no longer has a reach of its own); kept so override files still load
    // Power Nodes and Logistics Hubs (2026-12-13): "Capitol Build Range needs to BE the Power Grid." A Power Node
    // that is linked to power carries its own small circle of city limits; a Logistics Hub has none, and
    // instead widens the seat's and every linked node's circle.
    public int powerNodeRange = 4;          // a linked Power Node's circle (tiles past its own tile)
    public int nodeLinkReach = 6;           // a node links to power within this many tiles of a producer or a linked node
    public int logisticsRangePerHub = 1;    // +tiles on the seat's and every linked node's circle, per Logistics Hub
    public int logisticsMaxBonus = 5;       // ...but never more than this in total
    public int capitalPowerRange = 6;       // the capitol's power-supply disc (tiles)
    // New cities (2026-12-09): a player-founded Town is a weaker seat with its own small range; a City
    // Center (placed, or a Town upgraded) reaches the normal hard range. Population is in UNITS (100,000).
    public int townRange = 3;               // a founded Town's own hard build range
    public int townUpgradePop = 40;         // world population (units) before a Town may become a City Center
    // Transmission loss (2026-12-09): WHY the limits are where they are. A consumer's power draw is x1
    // within transmissionLossStart of its serving circle's radius, rising smoothly to x(1 + transmissionLossMax)
    // at the edge; each Power Transmission tech removes transmissionLossCutPerTech of what is left of it.
    public float transmissionLossStart = 0.5f;      // fraction of the radius before power gets dearer
    public float transmissionLossMax = 0.5f;        // extra draw at the very edge (+50%)
    public float transmissionLossCutPerTech = 0.2f; // each Power Transmission tech: -20% of the loss

    // ---- Storage and Labor (outline §2, §7) -----------------------------------------------------
    public float capitalMinStorage = 5000f;
    public float storageFacilityStorage = 1000f;
    public float storageFacilityLabor = 1f;
    public float unsettledStorage = 3000f;  // the empire ceiling before any capitol stands

    // ---- Roads and connected cities (outline §1) -------------------------------------------------
    public float shareBase = 0.10f;         // share of a trade partner's stock a world can draw on without importing
    public float sharePerTech = 0.05f;      // each Logistics Networks tech
    public float roadBuildSpeed = 0.25f;    // build-speed bonus on a road-connected world
    public float specialisationPerCity = 0.05f;   // output bonus per OTHER specialised city on the network
    public float specialisationCap = 0.25f;
    // Material delivery (MaterialDelivery): tiles per day the crews' vehicles haul.
    public float roadHaulSpeed = 8f;
    public float offRoadHaulSpeed = 2f;
    public float maxHaulDays = 12f;
    public float importDays = 10f;      // extra haul when a job's materials must come from other worlds
    // Freight between cities (2026-12-14, CityFreight; outline §3 "50% rough terrain, 100% roads, 150%
    // interstate highways"). Tiles per day on a road; the other two are multipliers of it.
    public float freightRoadSpeed = 6f;
    public float freightOffRoadMult = 0.5f;
    public float freightInterstateMult = 1.5f;
    public float freightLoadRate = 400f;   // units loaded + unloaded per day, x the capacity techs
    public float freightMaxDays = 30f;     // no shipment takes longer than this
    // Transport techs (P4): each Freight Logistics tech's speed and each Containerised Freight's capacity.
    public float freightSpeedPerTech = 0.25f;
    public float freightCapacityPerTech = 0.5f;
    // Auto-roads (2026-12-14, AutoRoads): every world lays its own roads and interstates through the build
    // queue. Pace, the reserve it never spends below, and how far it reaches. An older balance file has none
    // of these keys and keeps the defaults (FromJsonOverwrite).
    public float autoRoadTilesPerDay = 1.5f;     // tiles queued per world per day
    public int autoRoadMaxPending = 2;           // auto jobs in one world's queue at once
    public float autoRoadReserveMetal = 150f;    // never spend the empire below these
    public float autoRoadReserveEnergy = 80f;
    public float autoRoadReserveFood = 150f;     // Sylvans pay in food (SpeciesCosts)
    public float autoRoadReplanDays = 20f;       // re-plan at least this often
    public int autoRoadSpurMaxLen = 12;          // longest spur (new tiles) to an outlying building
    public int autoRoadMaxSpurs = 8;             // spurs per world per plan
    public int autoRoadRivalSpurMin = 4;         // a rival's building this far from its cities gets a spur
    public int autoRoadTrunks = 3;               // trunk routes upgraded to Interstate per world
    public float autoRoadTrunkMinFreight = 50f;  // freight (units, decaying) that makes a pair a trunk

    // ---- Research pools (outline §6) -------------------------------------------------------------
    public float focusPhysics = 1f / 3f, focusSociety = 1f / 3f, focusEngineering = 1f / 3f;

    // ---- Fleet logistics (outline §6, §8) --------------------------------------------------------
    public int supportCapacityBase = 6;     // support ships one flagship may lead (before Fleet Logistics)
    public int looseGroupCapacity = 5;      // ships a fleet with NO flagship coordinates at full strength
    public int supportCapacityPerTech = 2;
    public int componentLimitPerTech = 4;   // designer INTERIOR tiles added per Fleet Logistics tech (was component slots)
    // 2026-12-23 (Cities & Resource-Hierarchy spec, Phase 4): fleet command is generated by the ships, not a
    // flat empire limit. A fleet has a baseline command capacity; each ship occupies capacity by its SIZE
    // (FleetLogistics.SizeCost); Fleet Command components (the command-kind parts) raise the capacity.
    public int baseFleetCommand = 30;       // command capacity every fleet has before any Command components
                                            // (30 so a fleet of several small hulls is viable from the start;
                                            //  Command components and larger-class ships expand it from there)
    public float flagshipAura = 0.05f;      // +5% fleet-wide buff while a flagship (Cruiser+) holds the role

    // ---- Planet HP and world material (outline §5) ----------------------------------------------
    public float hpPerMass = 10000f;
    public float materialPerMass = 1000f;   // World Material units per Earth mass
    public float waterPerFraction = 800f;   // Water units per Earth mass at 100% surface water
    public float biomassPerMass = 250f;
    public float severeLossThreshold = 0.20f;    // HP fraction lost in one fight that counts as severe
    public float severeMaterialLoss = 0.02f;     // permanent World Material lost when it does
    public float hpRegenPerDay = 0.01f;          // fraction of max HP regained per day out of combat
    public float bombardHpFactor = 0.02f;        // bombardment's share of damage that reaches planet HP
    public float deepCoreMinePerDay = 0.6f;      // World Material a Deep Core Mine lifts per day (→ metal)

    // ---- Drinking water (2026-12-09, WaterSupply) ------------------------------------------------
    // Species with Species.waterNeed > 0 (Terrans) drink from the empire's water stockpile: each world's
    // upkeep is population units x waterPerPop x waterNeed per day. A sandbox file saved before these
    // existed leaves them at these defaults (FromJsonOverwrite only sets fields it names).
    public float waterPerPop = 0.05f;            // water per population unit per day (10 units = 0.5/day)
    public int waterSiteRange = 6;               // a Terran city seat must stand within this many tiles of a lake or coast (2026-12-10: 3 -> 6)
    public int waterSiteRangeRev = 1;            // 2026-12-10: a sandbox file without this predates 3 -> 6 (DesignBalance.Reload; not tied to balanceVersion)
    public int pumpLakeReach = 2;                // a Hydro Pump must stand within this many tiles of a lake or river
    public float waterDeclineDelayDays = 10f;    // days the taps may run dry before people start to die (growth stops at once)
    public float dehydrationScale = 0.006f;      // population lost per day per unit, x the shortfall (famine is 0.004)
    public float waterWarnDays = 30f;            // warn when the stockpile covers fewer days than this of the deficit
    public float waterGraceDays = 150f;          // an old save is topped up to this many days of drinking water on load
    public float desalWaterPerDay = 2.5f;        // a Desalination Plant at 100% Hydro Index, fully powered
    public float pumpWaterPerDay = 1.0f;         // a Hydro Pump at 100% Hydro Index, fully powered

    // ---- The Food stockpile and the Sylvan way (2026-12-10, Systems/SpeciesCosts.cs, Systems/SylvanWays.cs) ----
    // FOOD: each owned world's food SURPLUS (Carrying.FoodSupply - FoodDemand, in population units, never
    // negative) banks foodStockPerSurplus food per unit per day into the empire stockpile (same ceiling as
    // metal / energy / water). SYLVANS pay for things in Food: a base (metal, energy) price keeps its energy,
    // keeps metalShare of its metal and turns the rest into food at sylvanFoodPerMetal. Buildings of
    // sylvanLargeTiles+ tiles, and ships / stations / yards, keep more of their metal.
    public float foodStockPerSurplus = 0.25f;    // food per day per population unit of surplus
    public float sylvanStartFood = 900f;         // a Sylvan empire's opening food stockpile
    public float sylvanFoodPerMetal = 1.0f;      // food per unit of metal a Sylvan price swaps out
    public float sylvanMetalShare = 0.25f;       // share of the metal an ordinary building still costs
    public float sylvanLargeMetalShare = 0.45f;  // ... a large building (sylvanLargeTiles or more)
    public float sylvanShipMetalShare = 0.55f;   // ... a ship, a station, a shipyard tier
    public int sylvanLargeTiles = 4;
    public float sylvanFarmMult = 1.5f;          // a Sylvan farm (Grove Garden) feeds this many times as many
    public float sylvanMineMult = 0.7f;          // a Sylvan mine (Root Tap, Deep Taproot) digs this share
    public float sylvanSolarMult = 1.4f;         // a Leaf Array (Sylvan Solar Array): their strongest power
    public float sylvanWindMult = 1.2f;          // Whisper Reeds (Sylvan Wind Farm)
    public float sylvanHydroMult = 1.2f;         // a Root Weir (Sylvan Hydro Plant)
    public float sylvanBuildingFood = 0.8f;      // people fed by every other Sylvan building (x its size)
    public float sylvanCapitolHousing = 45f;     // the Mother Tree (a Sylvan Planet Capitol) on top of a capitol's
    public float sylvanCapitolGrowth = 2.2f;
    public float sylvanCapitolFood = 6f;
    public float sylvanGreatTreeHousing = 12f;   // a Great Tree (a Sylvan City / City Center) on top
    public float sylvanGreatTreeGrowth = 0.8f;
    public float sylvanGreatTreeFood = 4f;
    public float sylvanSeedlingGrowth = 0.3f;    // a Great Seedling (a Sylvan Town) on top
    public float sylvanSeedlingFood = 1.5f;

    // ---- The other four races' ways (2026-12-14, Systems/RaceWays.cs) ----
    // Until today only the Sylvans had a SpeciesEconomy profile, so the other four built and produced exactly
    // alike. Each now leans its economy toward its vibe: a multiplier on what that building type MAKES (metal,
    // water, research, power, a farm's food — SpeciesEconomy.OutputMult; growth and storage are not touched).
    // A rival of the race gets the same (SpeciesEconomy.OfWorld reads the owner's species). An older sandbox
    // file has none of these names, so FromJsonOverwrite leaves these defaults; 1 = no change.
    public float terranResearchMult = 1.10f;     // Terrans: every Science-category building (tool-makers, iq 9)
    public float terranWaterMult = 1.25f;        // Terrans: Desalination Plants and Hydro Pumps (they are the race that drinks)
    public float aquariiFarmMult = 1.20f;        // Aquarii: farms are kelp beds
    public float aquariiHydroMult = 1.25f;       // Aquarii: Hydro Plants (and Tidal Generators keep their own number)
    public float aquariiMineMult = 0.85f;        // Aquarii: a dry-land trade for a people who desiccate
    public float pyroMineMult = 1.20f;           // Pyrothians: Mines and Deep-Core Mines (they walk into the vents)
    public float pyroGeothermalMult = 1.25f;     // Pyrothians: Geothermal Plants
    public float pyroCombustionMult = 1.15f;     // Pyrothians: Combustion Plants (fire is home)
    public float pyroHydroMult = 0.75f;          // Pyrothians: Hydro Plants (cold running water is not their craft)
    public float cryithnMineMult = 1.15f;        // Cryithn: Mines and Deep-Core Mines (burrowers)
    public float cryithnResearchMult = 1.05f;    // Cryithn: every Science-category building (centuries of memory)
    public float cryithnSolarMult = 0.75f;       // Cryithn: Solar Arrays (a people of the dark outer system)
    public float cryithnGeothermalMult = 0.85f;  // Cryithn: Geothermal Plants (they abhor heat)

    // ---- Race resources (2026-12-14, Systems/RaceResources.cs) ----
    // Which GROUND, ORES and WORLDS are worth more to which race. A producing building is scaled by the owner
    // race's multiplier for the terrain family under its footprint (averaged over its tiles, capped at
    // +-raceGroundCap); ores of a family study cheaper / dearer; FactionAI and the Inspector appraise worlds with
    // the same table. RaceWays' numbers are about MACHINES and are not repeated here. NEW fields, so no
    // balanceVersion bump: an older sandbox file has none of these keys and FromJsonOverwrite leaves these
    // defaults. 1 = neutral. Families: wet (sea, lake, river, reef, swamp, shore), icy (ice, snow, glacier, sea
    // ice, tundra, cryo-vents), volcanic (volcano, magma, lava, obsidian, ash, geysers, cracked, molten rock),
    // living soil (plains, forest, grassland, jungle, savanna, steppe, taiga), arid (desert, dunes, salt, badlands,
    // wasteland), bare rock (mountains, hills, highlands, crater, barren, regolith, canyon), metal crust, crystal
    // fields; rare elements is ores and High Quality Minerals worlds only.
    public float terranWaterGround = 1.10f;      // Terrans: river and sea-shore cities (the race that drinks)
    public float terranSoilGround = 1.05f;       // Terrans: farmland and open country, a little (the generalists: no ground penalty anywhere)
    public float terranRareElements = 1.25f;     // Terrans: rare elements for research (tool-makers) — ores / worlds only
    public float aquariiWaterGround = 1.15f;     // Aquarii: at home in and beside the water
    public float aquariiIceGround = 1.05f;       // Aquarii: ice is water waiting (Pelagic Colonisation)
    public float aquariiDryGround = 0.85f;       // Aquarii: deserts dry out a gilled people
    public float aquariiHeatGround = 0.90f;      // Aquarii: volcanic ground boils the shallows
    public float pyroHeatGround = 1.20f;         // Pyrothians: lava fields and vents are home
    public float pyroMetalGround = 1.20f;        // Pyrothians: metal crusts (furnace-world miners)
    public float pyroIceGround = 0.85f;          // Pyrothians: ice saps a silicate body's heat
    public float pyroWaterGround = 0.90f;        // Pyrothians: wet ground quenches their furnaces
    public float cryithnIceGround = 1.20f;       // Cryithn: the cold is where they think best
    public float cryithnCrystalGround = 1.20f;   // Cryithn: crystal fields (lens-growers, Crystal Lenses)
    public float cryithnRockGround = 1.10f;      // Cryithn: bare rock to burrow into
    public float cryithnHeatGround = 0.85f;      // Cryithn: they abhor heat
    public float sylvanSoilGround = 1.15f;       // Sylvans: deep living soil to root in
    public float sylvanRockGround = 0.90f;       // Sylvans: bare rock is hard rooting
    public float sylvanDryGround = 0.90f;        // Sylvans: arid ground starves roots
    public float sylvanHeatGround = 0.85f;       // Sylvans: fire is a forest's oldest enemy
    public float raceResourceTechGrowth = 0.5f;  // the race's resource civ tech grows its POSITIVE ground figures by this (+20% -> +30%)
    public float raceGroundCap = 0.35f;          // a building's ground multiplier stays within 1 +- this
    public float raceOreStudyWeight = 1f;        // ore study cost x (1 - (affinity - 1) x this), within 0.6..1.4; 0 = off
    public float raceAppraisalAIWeight = 60f;    // rival colonisation score points per 1.0 of a world's race appraisal

    // ---- Index 2.0 (2026-12-14, Data/Index2.cs) ----
    // Every survey index now reads as a multiplier x0.75 .. x1.25 in 0.05 steps (outline §7). x1.00 produces the
    // index's BASE: the middle of its old usable band (Mineral 0.85, Solar 0.60, every other index 0.70 of the
    // authored rate), so mid-band ground produces exactly what it did before and the economy's average holds.
    // NEW fields, so no balanceVersion bump: an older sandbox file has no such keys and keeps these defaults.
    public float index2YieldScale = 1f;          // x every index building's base output (1 = today's economy; 1.2 = 20% richer ground everywhere)
    public float index2BestSpot = 1.15f;         // placement highlights tiles at or above this multiplier as the best spots

    // ---- Sensors (outline §6) --------------------------------------------------------------------
    public float sensorRangePerTech = 0.20f;     // each Sensors tech: +20% sensor range
    public int resurveySensorTier = 3;           // Sensors tier that allows anomaly re-surveys
    // Band surveys (2026-12-10, Systems/Survey.cs): band height in grid rows by Sensors tier 0..4 (Phased
    // Sensor Arrays: at least surveyBandRowsArray). Scan rate of a designed ship = base + perTile x sensor
    // tiles + perSurvey x their survey stat (x role sensors bonus, capped); catalogue research hulls use
    // surveyScanScience, other hulls 1. A band never sweeps faster than surveyMinBandSeconds (game days).
    public int[] surveyBandRowsByTier = { 2, 2, 3, 4, 6 };
    public int surveyBandRowsArray = 6;
    public float surveyScanScience = 2.2f;
    public float surveyScanBase = 0.6f;
    public float surveyScanPerTile = 0.2f;
    public float surveyScanPerSurvey = 2f;
    public float surveyScanMax = 5f;
    public float surveyMinBandSeconds = 1f;

    // ---- Debris (outline §6) ---------------------------------------------------------------------
    public float debrisStudyRadius = 18f;
    public float debrisStudyDays = 40f;
    public int debrisResearchPoints = 60;
    public float debrisTechProgress = 0.25f;     // share of an unknown tech one field is worth

    // ---- Firing arcs (2026-12-09) ----------------------------------------------------------------
    // Full arc WIDTH in degrees of a designed weapon / point-defence system, centred on its facing
    // (ShipDesign.ArcOf). 360 = all-round. Turrets swing wide; a heavy fixed gun barely traverses; a
    // spinal mount fires along the keel; guided rounds turn after launch, so their launchers care least.
    public float arcTurret = 270f;               // autocannon, laser, ion, xeno mount
    public float arcHeavy = 120f;                // railgun, bombardment battery
    public float arcSpinal = 30f;                // spinal railgun / lance, planetcracker
    public float arcGuided = 300f;               // missile launcher, torpedo tube
    public float arcHangar = 360f;               // strike craft launch and fly round to their target
    public float arcPointDefence = 270f;         // every point-defence turret
    public float arcTurnDegPerDay = 25f;         // how fast an idle ship in open space swings a narrow battery onto its target (drawing)

    // ---- Ship mass (2026-12-09, freeform designer) -----------------------------------------------
    // A design's mass = hull size × hullMassPerSize + every tile's own mass. Speed and evasion are thrust
    // against MASS (ShipDesignStats), so armour, which uses no interior space, still slows the ship.
    // With no tiles the mass is the old size × 1.5, so the formula reads as it did for a bare hull.
    public float hullMassPerSize = 1.5f;
    public float componentTileMass = 0.06f;      // every non-armour tile
    public float armourTileMass = 0.18f;         // armour plating: heavy
    public float frameTileMass = 0.03f;          // the bare hull frame

    // ---- Control capacity (2026-12-09) ---------------------------------------------------------------
    // Every hull except the Fighter / Bomber squadrons needs at least one Control Room tile (a flagship's
    // Command Bridge counts as one); a design without one is a Problem that blocks saving and building.
    // Each Control Room / Command Bridge tile gives controlPerRoom points; each SYSTEM of weapons, point
    // defence, drives, shields, sensors, bays, special or fleet-command gear uses controlPerSystem, a spinal
    // mount or a hangar bay more. Reactors, armour, frame and control rooms use none. Over capacity is a
    // warning (it still saves and builds) with a soft penalty: every point over costs controlPenaltyPerPoint
    // of the weapons' accuracy AND fire rate, up to controlPenaltyCap.
    public int controlPerRoom = 4;               // control points one Control Room (or Command Bridge) tile gives
    public int controlPerSystem = 1;             // one system of anything that needs crew attention
    public int controlExtraSpinal = 1;           // a spinal mount: +1 on top (2 in all)
    public int controlExtraHangar = 1;           // a hangar bay system: +1 on top (2 in all)
    public float controlPenaltyPerPoint = 0.08f; // -8% accuracy and fire rate per point over capacity
    public float controlPenaltyCap = 0.40f;      // never worse than -40%

    // ---- Ion Cannon: the Ionized debuff (2026-12-09, Systems/Ionization.cs) ---------------------------
    // Every ion hit adds a stack (to ionMaxStacks) and refreshes the timer to ionDurationDays; when it runs
    // out one stack drops every ionDecayStepDays. While Ionized: power-fed (energy) mounts lose
    // ionFireRatePerStack of their fire rate per stack (to ionFireRateCap), the ship ionSpeedPerStack of its
    // speed per stack (to ionSpeedCap), and its drive cannot make an FTL trip out of the system it is in.
    // Both slows are scaled by the target's SUSCEPTIBILITY: ionBaseSusceptibility for a ship with no
    // power-hungry systems, rising to 1 with the share of its firepower that is energy-fed, plus
    // ionShieldDependence with shields. Runtime only: never saved (like Magazines' capacitors).
    public int ionMaxStacks = 5;
    public float ionDurationDays = 5f;
    public float ionDecayStepDays = 1f;
    public float ionFireRatePerStack = 0.10f;
    public float ionFireRateCap = 0.40f;
    public float ionSpeedPerStack = 0.08f;
    public float ionSpeedCap = 0.30f;
    public float ionBaseSusceptibility = 0.35f;
    public float ionShieldDependence = 0.15f;

    // ---- FTL methods (2026-12-10, Systems/FtlRules.cs, FtlTravel.cs, Hyperlanes.cs) ---------------------
    // A design needs drive rating max(1, ceil(size x ftlDrivePerSize)) for 100% efficiency in a method; below
    // ftlMinEfficiency it can't use it. Lists are indexed by the empire's FTL level (0..5; 1 = owning a method,
    // 2..5 = FTL II..V): drive rating per tile x ftlRatingMult, charge x ftlChargeMult, jump reach in world
    // units (x efficiency x ShipUpgrades.RangeMult; 0 = unlimited; warp reach x warpRangeMult), lane / warp /
    // fling speed x ftlSpeedMult. Neighbouring stars are ~2,100-3,000 units apart; 1 game second = 1 day.
    // ftlIntegratedLevel is no longer read (kept so older sandbox files load the same).
    public int ftlIntegratedLevel = 4;
    public float ftlDrivePerSize = 0.25f;
    public float ftlMinEfficiency = 0.5f;
    public List<float> ftlJumpRange = new List<float> { 0f, 3200f, 4000f, 5000f, 6500f, 8500f };
    public List<float> ftlSpeedMult = new List<float> { 1f, 1f, 1.2f, 1.4f, 1.7f, 2f };
    public List<float> ftlRatingMult = new List<float> { 1f, 1f, 1.25f, 1.5f, 1.5f, 1.75f };
    public List<float> ftlChargeMult = new List<float> { 1f, 1f, 0.9f, 0.8f, 0.65f, 0.5f };
    // Sublight between the stars: outside detection circles at this fraction of a ship's speed (units/day
    // = speed x 6 x upgrades), never below the floor; a crossing never takes longer than sublightMaxDays.
    public float sublightInterstellarMult = 0.4f;
    public float sublightInterstellarFloor = 16f;
    public float sublightMaxDays = 3650f;
    // Hyperlanes: speed in a lane (units/day); the gates sit this fraction of the way out to the detection edge.
    public float laneSpeed = 260f;
    public float laneGateFrac = 0.8f;
    // Lane discovery: a Survey Scope scan takes laneScanDays / (1 + laneScanPerScope x (scopes - 1)); each day
    // an uncharted lane touching an owned / visited system is charted with this chance.
    public float laneScanDays = 16f;
    public float laneScanPerScope = 0.5f;
    public float laneOwnedChancePerDay = 0.03f;
    public float laneVisitedChancePerDay = 0.006f;
    // Jump: charge days (/ efficiency). Warp: charge days, shortened by a bigger coil core
    // (/ (1 + warpChargePerTile x (core tiles - 1))), speed in units/day.
    public float jumpChargeDays = 5f;
    public float warpChargeDays = 8f;
    public float warpChargePerTile = 0.35f;
    public float warpSpeed = 420f;
    public float warpRangeMult = 1.6f;
    // Fling Beacons: throw speed (units/day) and a multiplier on FtlStructures.FlingEnergyCost.
    public float flingSpeed = 320f;
    public float flingEnergyMult = 1f;

    // ---- Camera (2026-12-14) -----------------------------------------------------------------------------
    // Soft zoom resistance (CameraController.ZoomBoundaryAhead): wheel notches, inside a 0.35 s window, that
    // a level boundary (system <-> galaxy view, entering / leaving local gravity) absorbs before the zoom
    // crosses it. 0 = off; fractions count trackpad scrolls. A NEW field, so no balanceVersion bump: a file
    // saved before it simply has no entry, and FromJsonOverwrite leaves this default in place.
    public float zoomResistance = 2f;

    public List<HullBalance> hulls = new List<HullBalance>();
    public List<RoleBalance> roles = new List<RoleBalance>();
}

public static class DesignBalance
{
    public const string OverridePath = "design-balance";      // Resources/design-balance.json
    /// The current DesignBalanceData.balanceVersion. See UpgradeOldFile.
    public const int Version = 8;
    public const string UserFile = "design-balance.json";     // persistentDataPath, written by the sandbox

    // ---- Master Outline hull sizes (2026-12-14) ---------------------------------------------------------
    // Jacob switched the hull table to the Master Outline (dev-requests/planning/MASTER-OUTLINE.md §9):
    // Fighter / Bomber 1, Corvette 2, Missile / Torpedo Boat 4, Gunship 4, Destroyer 8, Cruiser 18,
    // Battleship 30, Dreadnought 42, Titan 60. Strength was kept where it was: the grown hulls' per-size rates
    // and HullBalance.sizeWeight are scaled by old / new, so the standard ships of each hull have the HP, armour,
    // price, mass, build time and drive need they had. These are the sizes BEFORE the switch, for the
    // per-size scaling (Defaults) and for moving a saved design onto the new scale (UpgradeDesignSize).
    public static readonly Dictionary<string, int> PreOutlineSize = new Dictionary<string, int>
    {
        { "Destroyer", 6 }, { "Cruiser", 10 }, { "Battleship", 16 }, { "Dreadnought", 24 }, { "Titan", 30 },
    };

    // Size gates on the new scale, each placed so exactly the hulls (and designs) that passed the old one pass:
    /// A spinal mount needs a design of at least this size: a Destroyer at its standard size and up (was 6 of
    /// the Destroyer's old 5–8; the new 8 of 7–11 is the same point on it).
    public const int SpinalMinSize = 8;
    /// The standard-design generators' "big hull" (two-deep drives, more shields and point defence): Cruiser
    /// and up (was size 10).
    public const int BigHullSize = 18;
    /// ... a second sensor suite: Battleship and up (was 16).
    public const int HeavyHullSize = 30;
    /// ... the biggest armour chunks, and spinal mounts on line ships: Dreadnought and up (was 24).
    public const int CapitalHullSize = 42;

    /// A size on the shared formulas' scale (HullBalance.sizeWeight): `size` points of this hull, each
    /// counting sizeWeight. Equal to size for every hull that did not grow on 2026-12-14.
    public static float WeightedSize(HullBalance h, float size)
    {
        float w = h != null && h.sizeWeight > 0f ? h.sizeWeight : 1f;
        return Mathf.Max(1f, size) * w;
    }

    /// A design size saved before the Master Outline sizes (2026-12-14), on the new scale: in proportion to
    /// the hull's standard size (a size-11 Cruiser of the old 8–12 becomes 20 of 14–22), inside its range.
    /// Hulls whose size did not change keep theirs. Used for saved designs (ShipDesignLibrary.FromDTO) and
    /// built ships' layouts in an older save (ShipDesign.UpgradeLayoutHullScale), the same way for both, so a
    /// ship and its design still compare equal.
    public static int UpgradeDesignSize(string hullId, int size)
    {
        if (string.IsNullOrEmpty(hullId) || !PreOutlineSize.TryGetValue(hullId, out int was) || was <= 0) return size;
        var h = Hull(hullId);
        int now = h != null ? h.size : was;
        int s = Mathf.Max(1, Mathf.RoundToInt(Mathf.Max(1, size) * now / (float)was));
        if (h != null && h.minSize <= h.maxSize) s = Mathf.Clamp(s, h.minSize, h.maxSize);
        return s;
    }

    static DesignBalanceData current;
    public static event Action OnChanged;

    public static DesignBalanceData Current { get { if (current == null) Reload(); return current; } }

    public static HullBalance Hull(string id)
    {
        foreach (var h in Current.hulls) if (h.id == id) return h;
        return null;
    }

    /// A hull's interior-space budget in tiles (HullBalance.interior, or the built-in table when the
    /// balance file predates the field). Independent of the design's size.
    public static int InteriorOf(HullBalance h)
    {
        if (h == null) return 0;
        return h.interior > 0 ? h.interior : DefaultInterior(h.id, h.size);
    }

    /// The built-in interior table (2026-12-09): squadrons 12, battleships 100, the classes between
    /// interpolated, capital hulls above. An unknown hull (a modded one) is placed by its nominal size.
    public static int DefaultInterior(string hullId, int nominalSize)
    {
        switch (hullId)
        {
            case "Fighter": return 12;
            case "Bomber": return 14;
            case "Corvette": return 20;
            // 2026-12-10: the small civilian hulls carry 10 (Control Room, their equipment, drives, a reactor).
            case "Scout": return 10;
            case "Science": return 10;
            case "Construction": return 10;
            case "Cargo": return 24;
            case "MissileBoat": return 30;
            case "Gunship": return 30;
            case "Destroyer": return 42;
            case "Cruiser": return 64;
            case "Battleship": return 100;
            case "Dreadnought": return 140;
            case "Titan": return 180;
            default: return Mathf.Clamp(10 + Mathf.RoundToInt(5.6f * Mathf.Max(1, nominalSize)), 10, 400);
        }
    }

    // ---- class limits (2026-12-15) ------------------------------------------------------------------------
    /// The most weapon systems a design of this hull may carry (HullBalance.maxWeaponSystems; 0 there = this
    /// table), or -1 for no limit. The table is one battery per five interior tiles, at least two: about 2.5x
    /// what the standard-design generators lay out (guns are ~35% of the budget in 4-8 tile batteries), so the
    /// standard ships stay legal and the cap only bites on a ship that is all small turrets.
    public static int WeaponSystemsOf(HullBalance h)
    {
        if (h == null) return -1;
        if (h.maxWeaponSystems != 0) return h.maxWeaponSystems < 0 ? -1 : h.maxWeaponSystems;
        return DefaultWeaponSystems(h);
    }

    public static int DefaultWeaponSystems(HullBalance h) => h == null ? -1 : Mathf.Max(2, InteriorOf(h) / 5);

    /// The most hangar systems (HullBalance.maxHangarSystems; 0 = this table), -1 = no limit. A hull without
    /// hangarAllowed takes none whatever this says (ShipComponents.AllowedOn). Table: one per 16 interior tiles,
    /// at least two (Cruiser 4, Battleship 6, Dreadnought 8, Titan 11).
    public static int HangarSystemsOf(HullBalance h)
    {
        if (h == null) return -1;
        if (!h.hangarAllowed) return 0;
        if (h.maxHangarSystems != 0) return h.maxHangarSystems < 0 ? -1 : h.maxHangarSystems;
        return Mathf.Max(2, InteriorOf(h) / 16);
    }

    /// Is this kind of part forbidden on the class (HullBalance.forbiddenKinds, ComponentKind names, any case)?
    public static bool KindForbidden(HullBalance h, ComponentKind k)
    {
        if (h == null || h.forbiddenKinds == null) return false;
        string n = k.ToString();
        foreach (var s in h.forbiddenKinds)
            if (!string.IsNullOrEmpty(s) && string.Equals(s.Trim(), n, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    public static RoleBalance Role(string id)
    {
        foreach (var r in Current.roles) if (r.id == id) return r;
        return null;
    }

    public static IEnumerable<RoleBalance> RolesFor(string hullId)
    {
        foreach (var r in Current.roles) if (r.hull == hullId) yield return r;
    }

    /// Rebuild from the compiled defaults, then the Resources file, then the sandbox's saved file.
    public static void Reload()
    {
        var d = Defaults();
        var asset = Resources.Load<TextAsset>(OverridePath);
        if (asset != null)
        {
            try { JsonUtility.FromJsonOverwrite(asset.text, d); }
            catch (Exception e) { Debug.LogWarning($"[DesignBalance] Resources/{OverridePath}.json unreadable ({e.Message}); using defaults."); d = Defaults(); }
            Resources.UnloadAsset(asset);
        }
        try
        {
            string path = System.IO.Path.Combine(Application.persistentDataPath, UserFile);
            if (System.IO.File.Exists(path))
            {
                string text = System.IO.File.ReadAllText(path);
                // Read the file's version on its own first: FromJsonOverwrite leaves a MISSING field at
                // whatever `d` already holds, so after the overwrite an old file would read as current.
                var probe = new VersionProbe();
                JsonUtility.FromJsonOverwrite(text, probe);
                JsonUtility.FromJsonOverwrite(text, d);
                if (probe.balanceVersion < Version) UpgradeOldFile(d, probe.balanceVersion);
                // City-seat water range 3 -> 6 (2026-12-10), migrated on its own marker rather than on
                // balanceVersion: a file written before it pinned the old default 3, so 3 there means
                // "the default" and becomes the new one. A deliberately different number is kept.
                var waterProbe = new WaterRangeProbe();
                JsonUtility.FromJsonOverwrite(text, waterProbe);
                if (waterProbe.waterSiteRangeRev < 1 && d.waterSiteRange == 3)
                    d.waterSiteRange = new DesignBalanceData().waterSiteRange;
                d.waterSiteRangeRev = 1;
            }
        }
        catch (Exception e) { Debug.LogWarning($"[DesignBalance] saved sandbox balance unreadable ({e.Message})."); }
        // A file that lists hulls replaces the whole list; one that drops a hull would leave designs
        // pointing at nothing, so any hull or role missing from the file comes back from the defaults.
        RestoreMissing(d, Defaults());
        current = d;
        OnChanged?.Invoke();
    }

    [Serializable] public class VersionProbe { public int balanceVersion = 0; }
    [Serializable] public class WaterRangeProbe { public int waterSiteRangeRev = 0; }

    /// A sandbox file saved under older defaults: put back the defaults that changed since, so a stale
    /// file cannot silently keep the old numbers (every field is written by SaveUser, tuned or not).
    static void UpgradeOldFile(DesignBalanceData d, int from)
    {
        var def = Defaults();
        if (from < 1)
        {
            // Capital range: 6 + a 2-tile soft band (8 in practice) became 6 in total, capped at 10.
            d.capitalRange = def.capitalRange;
            // (d.softBand was reset here too; the field is gone since 2026-12-14 — see v7.)
            d.capitalRangeCap = def.capitalRangeCap;
            // Same day: componentLimitPerTech changed MEANING (component slots -> interior tiles, 2 -> 4).
            d.componentLimitPerTech = def.componentLimitPerTech;
            Debug.Log("[DesignBalance] saved sandbox balance predates the 2026-12-09 capital range change; " +
                      "capital range and range cap reset to the new defaults (save balance again to keep them).");
        }
        if (from < 2)
        {
            // 2026-12-09 hull gates: every designer hull and some roles now need research (Fighter / Bomber
            // squadrons and the Carrier role: Hangar Bays; Corvette: Corvette Hulls). A file saved before
            // wrote every hull's unlockTech, most of them "", which would silently keep them ungated.
            foreach (var h in d.hulls)
                foreach (var dh in def.hulls) if (dh.id == h.id) { h.unlockTech = dh.unlockTech; break; }
            foreach (var r in d.roles)
                foreach (var dr in def.roles) if (dr.id == r.id) { r.unlockTech = dr.unlockTech; break; }
        }
        if (from < 3)
        {
            // 2026-12-09 squadron split + Control Rooms: the old "Fighter / Bomber Squadron" hull became the
            // Fighter Squadron, the Strike role moved to the new Bomber hull, and two hull fields were added
            // (squadron, unlockAnyOf) that an older file reads as false / empty — which would make the Fighter
            // need a Control Room. The Bomber hull itself comes back from the defaults (RestoreMissing).
            foreach (var hb3 in d.hulls)
                foreach (var db3 in def.hulls)
                    if (db3.id == hb3.id)
                    {
                        hb3.squadron = db3.squadron;
                        hb3.unlockAnyOf = new List<string>(db3.unlockAnyOf);
                        if (hb3.id == "Fighter") hb3.name = db3.name;
                        break;
                    }
            foreach (var rb3 in d.roles)
                if (rb3.id == "Strike")
                    foreach (var dr3 in def.roles) if (dr3.id == rb3.id) { rb3.hull = dr3.hull; rb3.blurb = dr3.blurb; break; }
        }
        if (from < 4)
        {
            // 2026-12-10: Science and Construction Ships carry 10 interior (a file saved before wrote 20 / 24).
            // The new Scout hull and its Explorer role are missing from such a file and come back from the
            // defaults (RestoreMissing, after this), interior 10 included.
            foreach (var hb4 in d.hulls)
                if (hb4.id == "Science" || hb4.id == "Construction" || hb4.id == "Scout")
                    foreach (var db4 in def.hulls) if (db4.id == hb4.id) { hb4.interior = db4.interior; break; }
        }
        if (from < 5)
        {
            // 2026-12-10 FTL progression: hull fields an older file reads as 0 / false (the built-in table
            // already applies to 0, this just writes the defaults back so the sandbox shows them).
            foreach (var hb5 in d.hulls)
                foreach (var db5 in def.hulls)
                    if (db5.id == hb5.id) { hb5.ftlLevel = db5.ftlLevel; hb5.ftlDrive = db5.ftlDrive; break; }
        }
        if (from < 6)
        {
            // 2026-12-10 FTL methods: the drive need per size and the per-level reach / speed lists changed
            // meaning (class ladder -> per-method drives and efficiency). New fields load their defaults.
            d.ftlDrivePerSize = def.ftlDrivePerSize;
            d.ftlJumpRange = new List<float>(def.ftlJumpRange);
            d.ftlSpeedMult = new List<float>(def.ftlSpeedMult);
        }
        if (from < 7)
        {
            // 2026-12-14 outside-the-limits penalty: three new fields. An older file has no keys for them,
            // so FromJsonOverwrite already left the defaults in place; written back explicitly so the rule
            // reads the same as the others and a hand-edited file with stray values starts clean. The
            // retired soft-band keys an old file still carries are simply ignored by JsonUtility.
            d.outsideFirstTilePenalty = def.outsideFirstTilePenalty;
            d.outsidePenaltyGrowth = def.outsidePenaltyGrowth;
            d.outsideZeroTiles = def.outsideZeroTiles;
        }
        if (from < 8)
        {
            // 2026-12-14 Master Outline hull sizes: a file saved before pins the old hull table (Destroyer 6,
            // Cruiser 10, Battleship 16, Dreadnought 24, Titan 30) and the unscaled per-size rates, and reads
            // sizeWeight as 1 — every capital ship would be about twice as strong. Those hulls' size, range,
            // sizeWeight and per-size HP / armour / price come back from the defaults; the other hulls are
            // untouched (their sizes did not change).
            foreach (var hb8 in d.hulls)
            {
                if (hb8 == null || !PreOutlineSize.ContainsKey(hb8.id ?? "")) continue;
                foreach (var db8 in def.hulls)
                    if (db8.id == hb8.id)
                    {
                        hb8.size = db8.size; hb8.minSize = db8.minSize; hb8.maxSize = db8.maxSize;
                        hb8.sizeWeight = db8.sizeWeight;
                        hb8.hpPerSize = db8.hpPerSize; hb8.armorPerSize = db8.armorPerSize;
                        hb8.metalPerSize = db8.metalPerSize; hb8.energyPerSize = db8.energyPerSize;
                        break;
                    }
            }
            Debug.Log("[DesignBalance] saved sandbox balance predates the 2026-12-14 Master Outline hull sizes; " +
                      "Destroyer to Titan sizes and per-size rates reset to the new defaults (save balance again to keep them).");
        }
        d.balanceVersion = Version;
    }

    /// The sandbox's "save balance" — written beside the saves, read back on the next start.
    public static bool SaveUser(out string where)
    {
        where = System.IO.Path.Combine(Application.persistentDataPath, UserFile);
        try { System.IO.File.WriteAllText(where, JsonUtility.ToJson(Current, true)); return true; }
        catch (Exception e) { Debug.LogWarning($"[DesignBalance] could not save: {e.Message}"); return false; }
    }

    /// The sandbox's "reset" — forget the saved file and go back to defaults (+ the Resources file).
    public static void ResetUser()
    {
        try
        {
            string path = System.IO.Path.Combine(Application.persistentDataPath, UserFile);
            if (System.IO.File.Exists(path)) System.IO.File.Delete(path);
        }
        catch (Exception e) { Debug.LogWarning($"[DesignBalance] could not remove the saved balance: {e.Message}"); }
        Reload();
    }

    /// Something was edited live (sandbox sliders): tell every reader.
    public static void NotifyChanged() => OnChanged?.Invoke();

    static void RestoreMissing(DesignBalanceData d, DesignBalanceData defaults)
    {
        if (d.hulls == null) d.hulls = new List<HullBalance>();
        if (d.roles == null) d.roles = new List<RoleBalance>();
        foreach (var h in defaults.hulls)
        {
            bool found = false;
            foreach (var x in d.hulls) if (x.id == h.id) { found = true; break; }
            if (!found) d.hulls.Add(h);
        }
        foreach (var r in defaults.roles)
        {
            bool found = false;
            foreach (var x in d.roles) if (x.id == r.id) { found = true; break; }
            if (!found) d.roles.Add(r);
        }
    }

    // ---------------------------------------------------------------------------------------------
    // The defaults: the hull table, sizes and roles. 2026-12-14: hull sizes are the Master Outline's
    // (dev-requests/planning/MASTER-OUTLINE.md §9) word for word — Fighter / Bomber 1, Corvette 2,
    // Missile / Torpedo Boat 4, Gunship 4, Destroyer 8, Cruiser 18, Battleship 30, Dreadnought 42, Titan 60.
    // The min–max ranges are the old ones carried over in proportion (UpgradeDesignSize maps every old
    // design size inside them). The hulls the Master Outline does not size (Scout, Science, Construction,
    // Cargo) keep the 2026-12-08 core-systems outline's numbers. Roles are that outline's, word for word.
    // ---------------------------------------------------------------------------------------------
    public static DesignBalanceData Defaults()
    {
        var d = new DesignBalanceData();

        // 2026-12-09: EVERY hull is gated by a tech, and the designer HIDES the ones not researched. The
        // starting set (granted techs) is Corvette (Corvette Hulls), Science Ship (Sensors I) and
        // Construction Ship (Construction Bays). Squadrons arrive with carriers (Hangar Bays); the Cargo
        // Ship with Cargo Bays (Engineering, twinned with Society's Freight Haulage).
        // 2026-12-09: the squadrons are two hulls. Both come with Hangar Bays; the Bomber also needs something
        // heavy enough to matter at its size: Torpedoes OR Ion Cannons (unlockAnyOf). Neither needs a Control
        // Room (squadron). The Fighter keeps its id (saves); a saved Fighter + Strike design loads as a Bomber
        // (ShipDesign.MigrateHull).
        var fighterHull = H("Fighter", "Fighter Squadron", 1, 1, 1, flagship: false, support: true,
            evasion: 0.35f, speed: 12f, components: 2, model: "Fighter", unlock: "EN_HANGAR");
        fighterHull.squadron = true;
        d.hulls.Add(fighterHull);
        var bomberHull = H("Bomber", "Bomber Squadron", 1, 1, 2, flagship: false, support: true,
            evasion: 0.28f, speed: 11f, components: 2, model: "Bomber", unlock: "EN_HANGAR");
        bomberHull.squadron = true;
        bomberHull.unlockAnyOf.Add("EN_TORPEDO");
        bomberHull.unlockAnyOf.Add("PH_ION");
        d.hulls.Add(bomberHull);
        d.hulls.Add(H("Corvette", "Corvette", 2, 2, 3, flagship: false, support: true,
            evasion: 0.25f, speed: 10f, components: 3, model: "Scout", unlock: "EN_HULL1"));
        // 2026-12-10: a dedicated Scout — smaller, faster and more evasive than the Corvette (which stays the
        // starting warship, roles unchanged), little hull, 10 interior. Flies as a catalogue Scout (surveys).
        var scoutHull = H("Scout", "Scout", 1, 1, 2, flagship: false, support: true,
            evasion: 0.32f, speed: 12f, components: 2, model: "Scout", unlock: "EN_HULL1");
        scoutHull.baseHp = 40f; scoutHull.hpPerSize = 50f;
        d.hulls.Add(scoutHull);
        // Civilian hulls (2026-12-09). They fly as the catalogue class that already has the ability:
        // a Science Ship surveys and deep-surveys as a Research Ship; a Construction Ship is its own
        // (design-only) class whose Construction Bays lend Labor where it docks (ShipBays.LaborAt); a
        // Cargo Ship runs supply routes as a Transport, scaled by its Cargo Bays (ShipBays.CargoFactor).
        d.hulls.Add(H("Science", "Science Ship", 2, 2, 4, flagship: false, support: true,
            evasion: 0.20f, speed: 9f, components: 3, model: "ResearchShip", unlock: "PH_SENS1"));
        d.hulls.Add(H("Construction", "Construction Ship", 3, 2, 4, flagship: false, support: true,
            evasion: 0.12f, speed: 7f, components: 3, model: "ConstructionShip", unlock: "EN_CONBAY"));
        d.hulls.Add(H("Cargo", "Cargo Ship", 3, 2, 5, flagship: false, support: true,
            evasion: 0.10f, speed: 7f, components: 3, model: "Transport", unlock: "EN_CARGOBAY"));
        d.hulls.Add(H("MissileBoat", "Missile / Torpedo Boat", 4, 3, 5, flagship: false, support: true,
            evasion: 0.18f, speed: 8f, components: 4, model: "FighterII", unlock: "EN_HULL2"));
        d.hulls.Add(H("Gunship", "Gunship", 4, 3, 5, flagship: false, support: true,
            evasion: 0.16f, speed: 8f, components: 4, model: "FighterIII", unlock: "EN_HULL2"));
        // 2026-12-14 Master Outline sizes (were Destroyer 6 (5–8), Cruiser 10 (8–12), Battleship 16 (13–19),
        // Dreadnought 24 (20–28), Titan 30 (26–36)); each range is the old one x new / old, rounded.
        d.hulls.Add(H("Destroyer", "Destroyer", 8, 7, 11, flagship: false, support: true,
            evasion: 0.12f, speed: 7f, components: 5, model: "Frigate", unlock: "EN_HULL3"));
        d.hulls.Add(H("Cruiser", "Cruiser", 18, 14, 22, flagship: true, support: false,
            evasion: 0.08f, speed: 6f, components: 7, model: "Cruiser", unlock: "EN_HULL4", supportTech: "EN_FLEET2"));
        d.hulls.Add(H("Battleship", "Battleship", 30, 24, 36, flagship: true, support: false,
            evasion: 0.05f, speed: 5f, components: 9, model: "Carrier", unlock: "EN_HULL5", supportTech: "EN_FLEET3"));
        d.hulls.Add(H("Dreadnought", "Dreadnought", 42, 35, 49, flagship: true, support: false,
            evasion: 0.03f, speed: 4f, components: 12, model: "Dreadnought", unlock: "EN_HULL6"));
        d.hulls.Add(H("Titan", "Titan", 60, 52, 72, flagship: true, support: false,
            evasion: 0.02f, speed: 3.5f, components: 15, model: "Dreadnought", unlock: "EN_HULL7"));
        // 2026-12-14: the grown hulls count each size point for old / new of one (sizeWeight), and their
        // per-size HP, armour and price shrink the same way, so a standard Titan (60) has the HP, armour,
        // price, mass, sensors, build time and drive need of the old standard Titan (30): 60 + 35 x 60 =
        // 60 + 70 x 30 = 2160 HP. Within a range each point is worth what an old point was x old / new.
        foreach (var h in d.hulls)
            if (PreOutlineSize.TryGetValue(h.id, out int was) && h.size > 0)
            {
                float w = was / (float)h.size;
                h.sizeWeight = w;
                h.hpPerSize *= w; h.armorPerSize *= w;
                h.metalPerSize *= w; h.energyPerSize *= w;
            }
        foreach (var h in d.hulls) h.hangarAllowed = h.id == "Cruiser" || h.id == "Battleship" || h.id == "Dreadnought" || h.id == "Titan";
        foreach (var h in d.hulls) h.interior = DefaultInterior(h.id, h.size);
        // 2026-12-10 FTL progression: who jumps from which level, and who needs a drive part (FtlRules).
        foreach (var h in d.hulls) { h.ftlLevel = FtlRules.DefaultHullLevel(h.id); h.ftlDrive = FtlRules.DefaultHullDrive(h.id); }

        // Fighter / Bomber squadrons (2026-12-09: the Strike role moved to the Bomber hull, same id)
        d.roles.Add(R("Interceptor", "Fighter", "Dogfighter: dodges and hits small craft.", evasion: 0.10f, accuracyVsSmall: 0.10f));
        d.roles.Add(R("Strike", "Bomber", "Heavy ordnance on a small frame: hits big hulls hard.", damageVsLarge: 0.15f));
        // Corvette
        d.roles.Add(R("ScoutRaider", "Corvette", "Fast and hard to pin down; sees far.", speed: 0.10f, evasion: 0.10f, sensors: 0.10f));
        d.roles.Add(R("LightEscort", "Corvette", "Screens the fleet from missiles and craft.", pointDefense: 0.12f, accuracy: 0.05f));
        // Missile / Torpedo boat
        d.roles.Add(R("Saturation", "MissileBoat", "More ordnance in the air.", damage: 0.10f, fireRate: 0.10f));
        d.roles.Add(R("Precision", "MissileBoat", "Every launch finds its mark.", tracking: 0.12f, accuracy: 0.10f));
        // Gunship
        d.roles.Add(R("Assault", "Gunship", "Closes in and hits hard.", damage: 0.10f, range: 0.08f));
        d.roles.Add(R("FireSupport", "Gunship", "Steady, accurate fire from the second line.", accuracy: 0.10f, tracking: 0.08f, fireRate: 0.08f));
        // Destroyer
        d.roles.Add(R("Screen", "Destroyer", "Soaks hits and shoots down what's incoming.", hp: 0.10f, armor: 0.10f, pointDefense: 0.10f));
        d.roles.Add(R("Hunter", "Destroyer", "Built to kill smaller ships.", damageVsSmall: 0.12f, accuracyVsSmall: 0.10f));
        // Cruiser
        d.roles.Add(R("LineCombatant", "Cruiser", "Balanced damage, armour and hull.", damage: 0.07f, armor: 0.07f, hp: 0.07f));
        var carrierRole = R("Carrier", "Cruiser", "Launches more craft; modest sensors and command.", hangar: 0.15f, sensors: 0.05f, command: 0.05f);
        carrierRole.unlockTech = "EN_HANGAR";
        d.roles.Add(carrierRole);
        d.roles.Add(R("CruiserEscort", "Cruiser", "Point defense and faster shield recovery.", pointDefense: 0.10f, shieldRegen: 0.12f));
        // Battleship
        d.roles.Add(R("Firepower", "Battleship", "The heaviest guns in the line.", damage: 0.12f, range: 0.08f));
        d.roles.Add(R("Bulwark", "Battleship", "A wall the enemy breaks itself on.", hp: 0.10f, armor: 0.10f, shields: 0.10f));
        // Dreadnought / Titan (one role each)
        d.roles.Add(R("HeavyAssault", "Dreadnought", "Overwhelming damage and staying power.", damage: 0.12f, hp: 0.12f, armor: 0.05f));
        d.roles.Add(R("SiegeCommand", "Titan", "Out-ranges everything; steadies the whole fleet.", range: 0.12f, damage: 0.10f, fleetAura: 0.05f, command: 0.15f));
        // Civilian hulls (one role each)
        d.roles.Add(R("Explorer", "Scout", "Runs ahead of the fleet: sees further, moves faster, slips away.", sensors: 0.15f, speed: 0.10f, evasion: 0.05f));
        d.roles.Add(R("Surveyor", "Science", "Surveys and deep-surveys worlds; sees further.", sensors: 0.15f, speed: 0.05f));
        d.roles.Add(R("Constructor", "Construction", "Crews and fabricators: lends Labor to the world it docks at.", hp: 0.10f, armor: 0.05f));
        d.roles.Add(R("Freighter", "Cargo", "Parked at a colony it runs supply routes.", hp: 0.10f, speed: 0.05f));
        return d;
    }

    static HullBalance H(string id, string name, int size, int min, int max, bool flagship, bool support,
        float evasion, float speed, int components, string model, string unlock = "", string supportTech = "")
        => new HullBalance
        {
            id = id, name = name, size = size, minSize = min, maxSize = max, flagship = flagship, support = support,
            baseEvasion = evasion, baseSpeed = speed, baseComponents = components, modelType = model,
            unlockTech = unlock, supportTech = supportTech
        };

    static RoleBalance R(string id, string hull, string blurb,
        float damage = 0, float accuracy = 0, float evasion = 0, float speed = 0, float sensors = 0,
        float hp = 0, float armor = 0, float shields = 0, float shieldRegen = 0, float pointDefense = 0,
        float range = 0, float fireRate = 0, float tracking = 0, float hangar = 0, float command = 0,
        float damageVsSmall = 0, float damageVsLarge = 0, float accuracyVsSmall = 0, float fleetAura = 0)
        => new RoleBalance
        {
            id = id, name = Pretty(id), hull = hull, blurb = blurb,
            damage = damage, accuracy = accuracy, evasion = evasion, speed = speed, sensors = sensors,
            hp = hp, armor = armor, shields = shields, shieldRegen = shieldRegen, pointDefense = pointDefense,
            range = range, fireRate = fireRate, tracking = tracking, hangar = hangar, command = command,
            damageVsSmall = damageVsSmall, damageVsLarge = damageVsLarge, accuracyVsSmall = accuracyVsSmall,
            fleetAura = fleetAura
        };

    /// "ScoutRaider" → "Scout / Raider", "LineCombatant" → "Line Combatant".
    static string Pretty(string id)
    {
        switch (id)
        {
            case "ScoutRaider": return "Scout / Raider";
            case "CruiserEscort": return "Escort";
            case "SiegeCommand": return "Siege / Command";
        }
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < id.Length; i++)
        {
            if (i > 0 && char.IsUpper(id[i])) sb.Append(' ');
            sb.Append(id[i]);
        }
        return sb.ToString();
    }
}
