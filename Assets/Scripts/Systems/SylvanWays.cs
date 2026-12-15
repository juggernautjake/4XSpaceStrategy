using UnityEngine;

// ============================================================================================
// THE SYLVAN ECONOMY (2026-12-10) — the first race profile for SpeciesEconomy
//
// "The people are plants and so is their infrastructure." Everything Sylvan is DATA in the profile built
// here; the systems only ask SpeciesEconomy. What it says:
//
//   SEATS     the Planet Capitol IS the Mother Tree: it carries the old placeable Mother Tree's housing and
//             growth on top of a capitol's (that building is retired for new builds). Town -> Great
//             Seedling, City / City Center -> Great Tree (a lesser Mother Tree: extra housing, growth, food),
//             Settlement -> Sprout Grove. CityGrowth's Settlement -> Town -> City ladder is untouched.
//   NAMES     every building in Sylvan words (Farmland -> Grove Garden, Mine -> Root Tap, Factory -> Growth
//             Vat, Habitat -> Bough Hollows ...), with a line of flavour in front of each description.
//   POWER     sun, wind and water: Leaf Array (Solar) x sylvanSolarMult, Whisper Reeds (Wind) and Root Weir
//             (Hydro) x sylvanWind/HydroMult; no Combustion Plant (they don't burn their own kind).
//   FOOD      every building feeds a few people; farms feed sylvanFarmMult x; mines dig sylvanMineMult x.
//   COSTS     food + energy with a little metal (more metal for large buildings and ships).
//   LOOKS     ".sylvan" art variants (BuildingArtScript.cs) and the Sylvan building style; ConstructionFx
//             grows their sites with vines; SurfaceTraffic flies seed pods.
// Every number is in DesignBalance ("The Food stockpile and the Sylvan way").
// ============================================================================================
public static class SylvanWays
{
    /// SpeciesDatabase index of the Sylvans (TechContentSpecies.Sylvans).
    public const int SpeciesIndex = 4;

    public static SpeciesEconomyProfile Profile(DesignBalanceData bal)
    {
        var p = new SpeciesEconomyProfile
        {
            species = SpeciesIndex,
            metalShare = Mathf.Clamp01(bal.sylvanMetalShare),
            largeMetalShare = Mathf.Clamp01(bal.sylvanLargeMetalShare),
            shipMetalShare = Mathf.Clamp01(bal.sylvanShipMetalShare),
            foodPerMetal = Mathf.Max(0f, bal.sylvanFoodPerMetal),
            largeTiles = Mathf.Max(1, bal.sylvanLargeTiles),
            startFood = bal.sylvanStartFood,
            artSuffix = ".sylvan",
            buildingFood = bal.sylvanBuildingFood,
            defaultBlurb = "SYLVAN — grown, not built: it feeds a few of your people too. ",
            // Their gates, beacons and station sites are grown too: bark hulls, leaf pods, a vine ring.
            organicStations = true,
            stationTint = new Color(0.40f, 0.30f, 0.20f),
            stationAccent = new Color(0.45f, 0.85f, 0.35f),
        };

        // ---- Output: agriculture is their strength, mining their weakness ----
        p.typeOutput[SurfaceBuildingType.Farm] = bal.sylvanFarmMult;
        p.typeOutput[SurfaceBuildingType.Mine] = bal.sylvanMineMult;
        p.typeOutput[SurfaceBuildingType.DeepCoreMine] = bal.sylvanMineMult;
        // Power: sun, wind and water. Leaf Arrays (light-harvesting leaves) are the strongest; Sun Groves,
        // steam, fission and fusion run as anyone's; they never burn their own kind.
        p.typeOutput[SurfaceBuildingType.SolarArray] = bal.sylvanSolarMult;
        p.typeOutput[SurfaceBuildingType.WindFarm] = bal.sylvanWindMult;
        p.typeOutput[SurfaceBuildingType.HydroPlant] = bal.sylvanHydroMult;
        p.unavailable[SurfaceBuildingType.CombustionPlant] =
            "Sylvans do not burn their own kind — grow Leaf Arrays, Whisper Reeds or a Root Weir instead";

        // ---- Seats: the Mother Tree, the Great Trees, the Great Seedlings ----
        p.housingBonus[SurfaceBuildingType.PlanetCapitol] = bal.sylvanCapitolHousing;
        p.growthBonus[SurfaceBuildingType.PlanetCapitol] = bal.sylvanCapitolGrowth;
        p.foodOf[SurfaceBuildingType.PlanetCapitol] = bal.sylvanCapitolFood;
        foreach (var t in new[] { SurfaceBuildingType.City, SurfaceBuildingType.CityCenter })
        {
            p.housingBonus[t] = bal.sylvanGreatTreeHousing;
            p.growthBonus[t] = bal.sylvanGreatTreeGrowth;
            p.foodOf[t] = bal.sylvanGreatTreeFood;
        }
        p.growthBonus[SurfaceBuildingType.Town] = bal.sylvanSeedlingGrowth;
        p.foodOf[SurfaceBuildingType.Town] = bal.sylvanSeedlingFood;
        p.noFood.Add(SurfaceBuildingType.Road);
        p.noFood.Add(SurfaceBuildingType.Interstate);

        // ---- Names ----
        void N(SurfaceBuildingType t, string n) => p.names[t] = n;
        N(SurfaceBuildingType.PlanetCapitol, "Mother Tree");
        N(SurfaceBuildingType.ColonyShipBase, "Seed Ark");
        N(SurfaceBuildingType.Settlement, "Sprout Grove");
        N(SurfaceBuildingType.Town, "Great Seedling");
        N(SurfaceBuildingType.City, "Great Tree");
        N(SurfaceBuildingType.CityCenter, "Great Tree");
        N(SurfaceBuildingType.Habitat, "Bough Hollows");
        N(SurfaceBuildingType.CityBlock, "Canopy Homes");
        N(SurfaceBuildingType.Farm, "Grove Garden");
        N(SurfaceBuildingType.IrrigationHub, "Rainroot Hub");
        N(SurfaceBuildingType.DesalinationPlant, "Salt-Drinker Mangroves");
        N(SurfaceBuildingType.HydroPump, "Taproot Pump");
        N(SurfaceBuildingType.Mine, "Root Tap");
        N(SurfaceBuildingType.DeepCoreMine, "Deep Taproot");
        N(SurfaceBuildingType.Refinery, "Sap Press");
        N(SurfaceBuildingType.Factory, "Growth Vat");
        N(SurfaceBuildingType.OrbitalFoundry, "Sky-Seed Foundry");
        N(SurfaceBuildingType.StorageDepot, "Seed Store");
        N(SurfaceBuildingType.StorageFacility, "Seed Store");
        N(SurfaceBuildingType.ResearchOutpost, "Mycelium Lab");
        N(SurfaceBuildingType.ResearchCenter, "Mycelial Mind");
        N(SurfaceBuildingType.ParticleAccelerator, "Spiral Root Accelerator");
        N(SurfaceBuildingType.ProvingGrounds, "Thornwood Proving Grounds");
        N(SurfaceBuildingType.CulturalInstitute, "Song Grove");
        N(SurfaceBuildingType.DeepSpaceArray, "Star-Listener Bloom");
        N(SurfaceBuildingType.Spaceport, "Pollen Port");
        N(SurfaceBuildingType.SurfaceShipyard, "Seedship Nursery");
        N(SurfaceBuildingType.SolarArray, "Leaf Array");
        N(SurfaceBuildingType.WindFarm, "Whisper Reeds");
        N(SurfaceBuildingType.GeothermalPlant, "Warmroot Vent");
        N(SurfaceBuildingType.HydroPlant, "Root Weir");
        N(SurfaceBuildingType.CombustionPlant, "Peat Burner");
        N(SurfaceBuildingType.SteamTurbine, "Mist Turbine");
        N(SurfaceBuildingType.FissionReactor, "Fission Bloom");
        N(SurfaceBuildingType.FusionReactor, "Fusion Bloom");
        N(SurfaceBuildingType.PowerNode, "Vine Node");
        N(SurfaceBuildingType.Capacitor, "Sap Cell");
        N(SurfaceBuildingType.PowerDistribution, "Root Switchyard");
        N(SurfaceBuildingType.Road, "Root Path");
        N(SurfaceBuildingType.Interstate, "Root Highway");   // 2026-12-14
        N(SurfaceBuildingType.LogisticsHub, "Waygrove");
        N(SurfaceBuildingType.PlanetaryAdministration, "Council Grove");

        // ---- Description lines ----
        p.blurbs[SurfaceBuildingType.PlanetCapitol] =
            "SYLVAN — the Mother Tree is this world's seat: the whole colony grows from her, and she houses, grows and feeds far more than any other capitol. ";
        p.blurbs[SurfaceBuildingType.Town] =
            "SYLVAN — a Great Seedling: a cutting of the Mother Tree planted to start a new grove. It grows into a Great Tree. ";
        p.blurbs[SurfaceBuildingType.City] = p.blurbs[SurfaceBuildingType.CityCenter] =
            "SYLVAN — a Great Tree: a lesser Mother Tree, with extra housing, growth and food of its own. ";
        p.blurbs[SurfaceBuildingType.Settlement] = "SYLVAN — a Sprout Grove: young trees the people grow into homes. ";
        p.blurbs[SurfaceBuildingType.Farm] =
            "SYLVAN — the Sylvans' great strength: a Grove Garden feeds far more than anyone else's farm. ";
        p.blurbs[SurfaceBuildingType.Mine] = p.blurbs[SurfaceBuildingType.DeepCoreMine] =
            "SYLVAN — roots draw ore slowly: a Sylvan mine digs less than other races'. ";
        p.noBlurb.Add(SurfaceBuildingType.Road);
        p.noBlurb.Add(SurfaceBuildingType.Interstate);
        p.noBlurb.Add(SurfaceBuildingType.SunGrove);     // already Sylvan, and say so themselves
        p.noBlurb.Add(SurfaceBuildingType.MotherTree);
        return p;
    }
}
