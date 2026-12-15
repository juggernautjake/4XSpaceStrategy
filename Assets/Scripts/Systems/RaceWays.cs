using UnityEngine;

// ============================================================================================
// THE OTHER FOUR RACES' WAYS (2026-12-14) — SpeciesEconomy profiles for Terrans, Aquarii, Pyrothians, Cryithn
//
// "Make sure all of the techs and mechanics for each race make sense and work with the vibe of the race."
// The audit (see CODEBASE_GUIDE "Race identity") found every race's civ techs, unique buildings and ship
// blocks wired and reading their effects — but only the Sylvans had a SpeciesEconomy profile (SylvanWays),
// so a Pyrothian mine, a Terran lab and a Cryithn solar array made exactly what anyone else's did. These are
// deliberately SMALL profiles on the existing machinery: no new rules, only
//
//   OUTPUT  a multiplier on what a building type makes (SpeciesEconomy.OutputMult: metal, water, research,
//           power and a farm's food), one strength or two and, where the race's codex names a weakness that
//           a building can show, one penalty;
//   NAMES   a few of the race's own words for its seats and its signature buildings (the player's race only,
//           like the Sylvans' — SurfaceBuildingInfo.name);
//   BLURBS  a line in front of the description of each building the race changes, so the tray SAYS it.
// Costs are untouched (metal share 1, no food), stations keep the plain hull (organicStations false; their
// colour is RacePalette's), and nothing here is saved: a profile is rebuilt from DesignBalance on demand, so
// an old save simply starts producing at its race's rates.
//
//   Terrans     tool-makers and the one race that drinks: Science x1.10, Desalination / Hydro Pump water x1.25.
//   Aquarii     a people of the water: farms (kelp beds) x1.20, Hydro Plants x1.25; mines x0.85.
//   Pyrothians  furnace-world miners: mines x1.20, Geothermal x1.25, Combustion x1.15; Hydro Plants x0.75.
//   Cryithn     burrowing elders of the cold dark: mines x1.15, Science x1.05; Solar x0.75, Geothermal x0.85.
// Numbers in DesignBalance ("The other four races' ways"), so the Sandbox can tune them.
// ============================================================================================
public static class RaceWays
{
    // Species indices: TechContentSpecies' constants (SpeciesDatabase order). Not redeclared here: a const named
    // Cryithn would collide with the Cryithn() builder below.
    static void Out(SpeciesEconomyProfile p, SurfaceBuildingType t, float mult) => p.typeOutput[t] = Mathf.Max(0f, mult);

    /// A one-line "+20%" / "-15%" for a multiplier, for the blurbs.
    static string Pct(float mult)
    {
        int pct = Mathf.RoundToInt((mult - 1f) * 100f);
        return (pct >= 0 ? "+" : "") + pct + "%";
    }

    public static SpeciesEconomyProfile Terran(DesignBalanceData bal)
    {
        var p = new SpeciesEconomyProfile { species = TechContentSpecies.Terrans };
        // Science: a category multiplier, so every lab, institute and accelerator (and the Arcology's research
        // wing is Civil, so it is NOT included — Vertical Cities is its tech).
        p.categoryOutput[SurfaceBuildingCategory.Science] = Mathf.Max(0f, bal.terranResearchMult);
        Out(p, SurfaceBuildingType.DesalinationPlant, bal.terranWaterMult);
        Out(p, SurfaceBuildingType.HydroPump, bal.terranWaterMult);
        string sci = $"TERRAN — hypothesis and experiment: Terran laboratories research {Pct(bal.terranResearchMult)}. ";
        foreach (var t in new[] { SurfaceBuildingType.ResearchOutpost, SurfaceBuildingType.ResearchCenter,
                                  SurfaceBuildingType.ParticleAccelerator, SurfaceBuildingType.ProvingGrounds,
                                  SurfaceBuildingType.CulturalInstitute })
            p.blurbs[t] = sci;
        string water = $"TERRAN — the one race that must drink: Terran water works pump {Pct(bal.terranWaterMult)}. ";
        p.blurbs[SurfaceBuildingType.DesalinationPlant] = water;
        p.blurbs[SurfaceBuildingType.HydroPump] = water;
        // Names: the shared names ARE Terran words; nothing to rename.
        return p;
    }

    public static SpeciesEconomyProfile Aquarius(DesignBalanceData bal)
    {
        var p = new SpeciesEconomyProfile { species = TechContentSpecies.Aquarii };
        Out(p, SurfaceBuildingType.Farm, bal.aquariiFarmMult);
        Out(p, SurfaceBuildingType.HydroPlant, bal.aquariiHydroMult);
        Out(p, SurfaceBuildingType.Mine, bal.aquariiMineMult);
        Out(p, SurfaceBuildingType.DeepCoreMine, bal.aquariiMineMult);

        p.names[SurfaceBuildingType.PlanetCapitol] = "Tide Throne";
        p.names[SurfaceBuildingType.Settlement] = "Shoal";
        p.names[SurfaceBuildingType.Town] = "Reef Town";
        p.names[SurfaceBuildingType.City] = "Reef City";
        p.names[SurfaceBuildingType.Habitat] = "Tide Warrens";
        p.names[SurfaceBuildingType.Farm] = "Kelp Beds";
        p.names[SurfaceBuildingType.HydroPlant] = "Current Turbines";
        p.names[SurfaceBuildingType.Spaceport] = "Splash Port";

        p.blurbs[SurfaceBuildingType.Farm] = $"AQUARII — the sea is their larder: kelp beds feed {Pct(bal.aquariiFarmMult)}. ";
        p.blurbs[SurfaceBuildingType.HydroPlant] = $"AQUARII — they read moving water like a map: {Pct(bal.aquariiHydroMult)} power. ";
        string mine = $"AQUARII — dry tunnels are hard on gilled miners: mines dig {Pct(bal.aquariiMineMult)}. ";
        p.blurbs[SurfaceBuildingType.Mine] = mine;
        p.blurbs[SurfaceBuildingType.DeepCoreMine] = mine;
        return p;
    }

    public static SpeciesEconomyProfile Pyrothian(DesignBalanceData bal)
    {
        var p = new SpeciesEconomyProfile { species = TechContentSpecies.Pyrothians };
        Out(p, SurfaceBuildingType.Mine, bal.pyroMineMult);
        Out(p, SurfaceBuildingType.DeepCoreMine, bal.pyroMineMult);
        Out(p, SurfaceBuildingType.GeothermalPlant, bal.pyroGeothermalMult);
        Out(p, SurfaceBuildingType.CombustionPlant, bal.pyroCombustionMult);
        Out(p, SurfaceBuildingType.HydroPlant, bal.pyroHydroMult);

        p.names[SurfaceBuildingType.PlanetCapitol] = "Caldera Seat";
        p.names[SurfaceBuildingType.Settlement] = "Ember Camp";
        p.names[SurfaceBuildingType.Habitat] = "Kiln Halls";
        p.names[SurfaceBuildingType.Farm] = "Sulphur Gardens";
        p.names[SurfaceBuildingType.Mine] = "Vent Bore";
        p.names[SurfaceBuildingType.Refinery] = "Smeltery";
        p.names[SurfaceBuildingType.GeothermalPlant] = "Heart Vent";

        string mine = $"PYROTHIAN — they walk into the vents others drill: mines dig {Pct(bal.pyroMineMult)}. ";
        p.blurbs[SurfaceBuildingType.Mine] = mine;
        p.blurbs[SurfaceBuildingType.DeepCoreMine] = mine;
        p.blurbs[SurfaceBuildingType.GeothermalPlant] = $"PYROTHIAN — a world's heat is their native element: {Pct(bal.pyroGeothermalMult)} power. ";
        p.blurbs[SurfaceBuildingType.CombustionPlant] = $"PYROTHIAN — fire is home: {Pct(bal.pyroCombustionMult)} power. ";
        p.blurbs[SurfaceBuildingType.HydroPlant] = $"PYROTHIAN — cold running water is no Pyrothian craft: {Pct(bal.pyroHydroMult)} power. ";
        return p;
    }

    public static SpeciesEconomyProfile Cryithn(DesignBalanceData bal)
    {
        var p = new SpeciesEconomyProfile { species = TechContentSpecies.Cryithn };
        Out(p, SurfaceBuildingType.Mine, bal.cryithnMineMult);
        Out(p, SurfaceBuildingType.DeepCoreMine, bal.cryithnMineMult);
        Out(p, SurfaceBuildingType.SolarArray, bal.cryithnSolarMult);
        Out(p, SurfaceBuildingType.GeothermalPlant, bal.cryithnGeothermalMult);
        p.categoryOutput[SurfaceBuildingCategory.Science] = Mathf.Max(0f, bal.cryithnResearchMult);

        p.names[SurfaceBuildingType.PlanetCapitol] = "Elder Hall";
        p.names[SurfaceBuildingType.Settlement] = "Burrow";
        p.names[SurfaceBuildingType.Town] = "Warren";
        p.names[SurfaceBuildingType.City] = "Deep Warren";
        p.names[SurfaceBuildingType.Habitat] = "Frost Galleries";
        p.names[SurfaceBuildingType.Farm] = "Fungus Caverns";
        p.names[SurfaceBuildingType.ResearchCenter] = "Hall of Memory";

        string mine = $"CRYITHN — a burrowing people: their mines dig {Pct(bal.cryithnMineMult)}. ";
        p.blurbs[SurfaceBuildingType.Mine] = mine;
        p.blurbs[SurfaceBuildingType.DeepCoreMine] = mine;
        string sci = $"CRYITHN — elders who remember centuries: laboratories research {Pct(bal.cryithnResearchMult)}. ";
        foreach (var t in new[] { SurfaceBuildingType.ResearchOutpost, SurfaceBuildingType.ResearchCenter,
                                  SurfaceBuildingType.ParticleAccelerator, SurfaceBuildingType.ProvingGrounds,
                                  SurfaceBuildingType.CulturalInstitute })
            p.blurbs[t] = sci;
        p.blurbs[SurfaceBuildingType.SolarArray] = $"CRYITHN — a people of the dark, unused to harvesting light: {Pct(bal.cryithnSolarMult)} power. ";
        p.blurbs[SurfaceBuildingType.GeothermalPlant] = $"CRYITHN — they abhor heat and tap it warily: {Pct(bal.cryithnGeothermalMult)} power. ";
        return p;
    }
}
