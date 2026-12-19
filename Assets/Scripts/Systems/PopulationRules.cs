using UnityEngine;

// ============================================================================================
// POPULATION RULES — every population number in one place (2026-12-18b, docs/population.md)
//
// "Higher habitability gives higher resource output. Population mechanics need work."
//
// Population already existed (Population, Carrying, Satisfaction, CityGrowth). What this pass adds, and
// what these constants tune:
//
//   WORKFORCE   a share of a world's people work. Buildings that make something have JOBS (people per
//               tile). Workers fill the farms first, then everything else. A building with no workers
//               does not stop: it runs AUTOMATED at AutomatedOutput. A staffed building runs at the world's
//               habitability yield (HabitabilityYield: x0.80 at 55% .. x1.00 at 85% .. x1.15 at 100%),
//               never below automated. Housing, seats, storage, roads, relays and support buildings have no
//               jobs: they always run at x1.
//   GROWTH      births = housing growth x satisfaction x habitability x food surplus x room x fertility
//               (Population.BirthRate). Losses = starvation + thirst + bombardment + a hostile world +
//               overcrowding (Population.DeclineRate). Migration moves people slowly between your worlds.
//   COLONIES    a colony ship lands a small beachhead (ColonyStart); a homeworld starts near a million.
//   RIVALS      FactionAI grows its worlds with AiGrowthPerDay: the same habitability curve, bombardment and
//               hostile-world rules, an abstract food/housing model (rival worlds have no farms to read).
//
// Time: one game second is one day (GameCalendar.SecondsPerDay), so every "per day" here is also per
// second of the colony tick. One population unit is 100,000 people (Population.PerUnit).
//
// PopulationAudit.Report() simulates a test world at several habitability levels with these numbers.
// ============================================================================================
public static class PopulationRules
{
    // ---- Workforce ------------------------------------------------------------------------------------
    /// Share of a world's population that works (the rest are children, elders, carers, the retired).
    public const float WorkforceShare = 0.7f;
    /// What a building with no workers produces, as a share of a fully staffed one on a Normal world.
    /// The machines still run; nobody is tuning them. Also what every job building on a world with
    /// nobody living on it runs at.
    public const float AutomatedOutput = 0.6f;

    // Jobs per TILE, in population units (0.4 = 40,000 people a tile). Multiplied by the building's tiles.
    // Sized so a homeworld's opening (farm, water, power, mine — ~5 jobs) is fully staffed by its ~7.7
    // workers, and adding a lab and a factory early runs it close to the line (PopulationAudit).
    public const float JobsFarm = 0.35f;        // fields are big and the work is seasonal
    public const float JobsMine = 0.4f;         // mines, deep core mines, refineries
    public const float JobsFactory = 0.7f;      // factories, the Magma Forge
    public const float JobsResearch = 0.7f;     // labs, research centres, the specialised science buildings
    public const float JobsReactor = 0.7f;      // fission and fusion: crews, shifts, safety
    public const float JobsThermal = 0.4f;      // combustion, steam, geothermal
    public const float JobsPassive = 0.15f;     // solar, wind, hydro, tidal, sun groves: mostly maintenance
    public const float JobsWater = 0.2f;        // desalination, pumps
    public const float JobsDefault = 0.4f;      // anything else that makes metal, energy, water or research

    // ---- Growth ---------------------------------------------------------------------------------------
    /// Tuning knob for the whole birth curve (Population.BirthRate). At 0.02 a content, habitable colony
    /// with a capitol and a couple of farms (housing growth ~3) adds roughly 0.05 units (5,000 people) a day.
    public const float GrowthScale = 0.02f;
    /// Habitability's effect on births, from the founding threshold (45%) to paradise.
    public const float HabGrowthMin = 0.2f, HabGrowthMax = 1.4f;
    /// Births fall off as the food surplus thins: full speed at this ratio of food to need, zero at 1.
    public const float FoodRatioForFullGrowth = 1.35f;
    /// Crowding: births x (1 - pop/cap)^this. Below 1 keeps growth healthy until genuinely near the top.
    public const float CrowdingExponent = 0.65f;

    // ---- Decline (shares of the population per day) ---------------------------------------------------
    /// Starvation at a total famine (Carrying.StarvationRate scales it by how short the food is).
    public const float StarvationPerDay = 0.004f;
    /// Days after the last bombardment strike during which nobody is born and some people flee.
    public const float BombardShockDays = 3f;
    public const float BombardFlightPerDay = 0.003f;
    /// A world whose habitability fell below the founding threshold (terraforming undone, a conquered
    /// world built for another race): people die or leave at this rate.
    public const float HostilePerDay = 0.01f;
    /// More people than the world can hold (housing burned, land shrank): this share of the EXCESS leaves.
    public const float OvercrowdPerDay = 0.02f;

    // ---- Migration (Migration.cs) ---------------------------------------------------------------------
    /// Share of a world's people who move per day, per point of appeal gap (appeal is 0..1).
    public const float MigrationPerDay = 0.004f;
    /// Appeal gap below which nobody bothers to move.
    public const float MigrationMinGap = 0.2f;
    /// A world never empties below this many units through migration.
    public const int MigrationMinStay = 3;

    // ---- Colonisation (Population.HomeStart / ColonyStart) --------------------------------------------
    /// Homeworld start: 10 units (a million people) for an average species, scaled by fertility and longevity.
    public const int HomeBaseline = 10;
    /// Colony ship complement: this many units x fertility, plus a little for a big world.
    public const float ColonyShipPeople = 2f;
    public const float ColonySizeBonus = 0.1f;

    // ---- Old saves ------------------------------------------------------------------------------------
    /// A settled world loaded with no population gets this share of its housing (at least a colony).
    public const float OldSaveHousingFill = 0.5f;

    // ---- Rivals (FactionAI) ---------------------------------------------------------------------------
    /// Logistic growth rate and the constant crawl that gets a tiny colony going (units per day).
    public const float AiLogistic = 0.02f, AiCrawl = 0.15f;
    /// The habitability at which a rival world stops growing at all (hardy races settle down to ~25%).
    public const float AiHabFloor = 20f;

    // ================================================================================================

    /// Housing and seats: people live here; they are not jobs. Also used by Population.OfCity.
    public static bool IsHousing(SurfaceBuildingType t)
    {
        switch (t)
        {
            case SurfaceBuildingType.Settlement:
            case SurfaceBuildingType.Town:
            case SurfaceBuildingType.City:
            case SurfaceBuildingType.PlanetCapitol:
            case SurfaceBuildingType.ColonyShipBase:
            case SurfaceBuildingType.Habitat:
            case SurfaceBuildingType.CityBlock:
            case SurfaceBuildingType.CityCenter:
            case SurfaceBuildingType.Arcology:
            case SurfaceBuildingType.SpawningReef:
            case SurfaceBuildingType.MotherTree:
                return true;
            default: return false;
        }
    }

    /// Population units one tile of this class employs. 0 = automated: it never needs staff.
    public static float JobsPerTile(SurfaceBuildingInfo info)
    {
        if (info == null || IsHousing(info.type)) return 0f;
        switch (info.type)
        {
            case SurfaceBuildingType.Farm: return JobsFarm;
            case SurfaceBuildingType.Factory:
            case SurfaceBuildingType.MagmaForge: return JobsFactory;
            case SurfaceBuildingType.Mine:
            case SurfaceBuildingType.DeepCoreMine:
            case SurfaceBuildingType.Refinery: return JobsMine;
            case SurfaceBuildingType.FissionReactor:
            case SurfaceBuildingType.FusionReactor: return JobsReactor;
            case SurfaceBuildingType.CombustionPlant:
            case SurfaceBuildingType.SteamTurbine:
            case SurfaceBuildingType.GeothermalPlant: return JobsThermal;
            case SurfaceBuildingType.SolarArray:
            case SurfaceBuildingType.WindFarm:
            case SurfaceBuildingType.HydroPlant:
            case SurfaceBuildingType.TidalGenerator:
            case SurfaceBuildingType.SunGrove: return JobsPassive;
            case SurfaceBuildingType.DesalinationPlant:
            case SurfaceBuildingType.HydroPump: return JobsWater;
        }
        if (info.researchPerSec > 0f) return JobsResearch;
        if (info.metalPerSec > 0f || info.energyPerSec > 0f || info.waterPerSec > 0f) return JobsDefault;
        return 0f;   // storage, relays, roads, defences, support buildings: they run themselves
    }

    /// Population units this building employs when fully staffed.
    public static float Jobs(PlacedBuilding p) => p == null ? 0f : JobsPerTile(p.Info) * Mathf.Max(1, p.TileCount);

    /// Jobs for a card: the smallest legal building of the class.
    public static float JobsFor(SurfaceBuildingInfo info, int tiles) => JobsPerTile(info) * Mathf.Max(1, tiles);

    /// A rival world's population growth in units per day (FactionAI.GrowWorlds). Logistic toward `cap`
    /// plus a crawl, scaled by habitability, then by the shared shocks: no births under bombardment, and
    /// the hostile/overcrowding losses (negative results shrink the world).
    public static float AiGrowthPerDay(CelestialBody b, int cap, float hab, float drive)
    {
        if (b == null) return 0f;
        int pop = b.population;
        float decline = 0f;
        if (Population.UnderBombardment(b)) decline += pop * BombardFlightPerDay;
        if (hab < AiHabFloor) decline += pop * HostilePerDay;
        if (pop > cap) decline += (pop - cap) * OvercrowdPerDay;
        if (pop >= cap || hab < AiHabFloor || Population.UnderBombardment(b)) return -decline;

        float habF = Mathf.InverseLerp(AiHabFloor, 100f, hab);
        float room = 1f - (float)pop / Mathf.Max(1, cap);
        return (Mathf.Max(1f, pop) * room * AiLogistic + AiCrawl) * drive * habF - decline;
    }
}
