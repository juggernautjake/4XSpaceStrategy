using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// CIV (SPECIES) TECHS (2026-12-10, docs/tech-tree-v2.md §2.4, phase A4)
//
// Eight techs per species, 40 in all (the Sylvans' eighth, SY_CHLORO, added 2026-12-14), added to TechDatabase from TechContent.AddTo (one call). Each
// sets Tech.species EXPLICITLY (SpeciesDatabase order: 0 Terrans, 1 Aquarii, 2 Pyrothians, 3 Cryithn,
// 4 Sylvans) — the id prefix (TR_ / AQ_ / PY_ / CR_ / SY_) is only a naming convention; the gates and the icon
// badge (TechIcons.SpeciesGlyph) read the field. The gates:
//   - TechManager.IsVisible / SpeciesMet / OtherGatesMet: another species' tech is invisible and unqueueable
//     for the player (Dev Mode shows and allows everything);
//   - FactionResearch.Choose: a rival only studies its own species' (FactionAI profile speciesIndex) techs.
// They are drawn in the "Species" constellation (TechDatabase.DefaultConstellation: species >= 0).
//
// Prerequisites are general techs (reachable by every species) or the SAME species' techs, never another
// species'. Each species has a ship-block line in which later civ techs bring bigger blocks, e.g. Pyrothian
// Slag Plating (mark 1) -> Thermal Carapace (mark 3); Cryithn Crystal Lenses -> Cryo-Focused Lasers;
// Aquarii Brood Currents -> Leviathan Broods; Sylvan Canopy -> Grown Hulls / Seed-Pods. The blocks themselves
// (species-exclusive ComponentDefs, ComponentDef.species) are in Data/ShipComponents.cs and name these ids.
//
// EVERY tech does something real, through hooks that already exist (one place each):
//   blocks           ShipComponents.UnlockedFor (the designer; a rival's research via FactionResearch);
//                    catalogue ships (every rival's fleet) get a small stand-in in combat: TechHooks civ steps;
//   buildingBoost    TechEffects.BuildingTechMult -> PlacedBuilding.OutputMult / SurfaceOutput.Storage;
//   affinity         TechEffects.AffinityBonus -> Habitability.Rate + Colony.TerraformCeiling (cap +0.2/type);
//   popGrowth        TechEffects.PopGrowthMult -> Population.BirthRate;
//   waterNeedCut     TechEffects.WaterNeedCut -> WaterSupply.Demand;
//   researchRate, surveySpeed, terraSpeed, terraCeiling, oreYield, researchCap, fleetLogistics, capitalRange,
//   shareBonus       the usual TechEffects fields (capitalRange / shareBonus count as one Power Transmission /
//                    Logistics Networks tech each);
//   ruinSchematicChance  TechEffects.RuinSchematicChance -> ResearchTaskManager.Complete (Elder Lore).
// Rivals: FactionResearch turns researched civ techs into growth / extra worlds / city limits the same way it
// does for the general tree (GrowthMult, ExtraWorlds, CivicPlanning).
//
// Icons: the TechIcons keyword rules give each a fitting glyph and the species emblem as its badge; the few
// whose name hits a named badge rule, or whose glyph IS the emblem, say so explicitly (.WithIcon), so every
// civ tech wears its species' badge.
//
// Ids are permanent (saves, ShipComponents). Do not use Tech.With here: it rewrites every effect field.
// tools/tech-icons-preview.mjs and the scratchpad audit parse this file: keep the N("ID", "Name",
// TechBranch.X, tier, cost, prereqs, ...) call shape and the literal `species: N`.
// ============================================================================================
public static class TechContentSpecies
{
    // SpeciesDatabase indices (Data/Species.cs order). The node data below writes the literal digit.
    public const int Terrans = 0, Aquarii = 1, Pyrothians = 2, Cryithn = 3, Sylvans = 4;

    static Tech N(string id, string name, TechBranch br, int tier, int cost, string[] pre, string desc, string unlock)
    {
        var t = new Tech(id, name, br, tier, cost, Mathf.Max(1, tier), pre, desc);
        t.unlockNote = unlock;
        return t;
    }

    static Tech Civ(this Tech t, int species) { t.species = species; return t; }
    static Tech InPool(this Tech t, ResearchPool p) { t.poolOverride = (int)p; return t; }
    static Tech Boost(this Tech t, SurfaceBuildingType type, float mult) { t.buildingBoost = (type, mult); return t; }
    static Tech Affinity(this Tech t, params (CelestialBodyType type, float add)[] a) { t.affinity = a; return t; }

    /// Sets only the effects named (named arguments); everything else keeps its default.
    static Tech Fx(this Tech t, float researchRate = 0f, float surveySpeed = 0f, float terraSpeed = 0f, float terraCeiling = 0f,
        float oreYield = 0f, float popGrowth = 0f, float waterNeedCut = 0f, float shareBonus = 0f, int capitalRange = 0,
        int researchCap = 0, int fleetLogistics = 0, float ruinSchematicChance = 0f)
    {
        if (researchRate != 0f) t.researchRate = researchRate;
        if (surveySpeed != 0f) t.surveySpeed = surveySpeed;
        if (terraSpeed != 0f) t.terraSpeed = terraSpeed;
        if (terraCeiling != 0f) t.terraCeiling = terraCeiling;
        if (oreYield != 0f) t.oreYield = oreYield;
        if (popGrowth != 0f) t.popGrowth = popGrowth;
        if (waterNeedCut != 0f) t.waterNeedCut = waterNeedCut;
        if (shareBonus != 0f) t.shareBonus = shareBonus;
        if (capitalRange != 0) t.capitalRange = capitalRange;
        if (researchCap != 0) t.researchCap = researchCap;
        if (fleetLogistics != 0) t.fleetLogistics = fleetLogistics;
        if (ruinSchematicChance != 0f) t.ruinSchematicChance = ruinSchematicChance;
        return t;
    }

    // 2026-12-14 (RaceResources.ResourceTech): TR_RECLAIM, AQ_PELAGIC, PY_VENT, CR_BURROW and SY_ROOTS each also grow
    // their race's POSITIVE ground figures by DesignBalance.raceResourceTechGrowth (0.5 = "half as much again"). Read
    // by RaceResources (TechManager / FactionResearch.Has), not by a Fx() field, so nothing new is wired here.
    public static void AddTo(List<Tech> all)
    {
        // ================= TERRANS (0): intelligence, Sol, water-drinkers, the Arcology =================
        all.Add(N("TR_MODULAR", "Modular Plating", TechBranch.Defense, 1, 70, new[] { "EN_ARMOR1" },
            "Standard Terran hull panels, made by the million to one pattern: a breach is unbolted and replaced, not patched.",
            "Designer: Modular Plating (armour 9, hull 24, good against everything; a ship carrying it repairs 50% faster).")
            .Civ(species: 0).InPool(ResearchPool.Engineering));
        all.Add(N("TR_RECLAIM", "Water Reclamation", TechBranch.Expansion, 1, 60, new[] { "SO_STORAGE" },
            "Every drop recycled: grey-water loops, vapour condensers and sealed cisterns in every Terran home.",
            "Terran worlds need 30% less drinking water. Terran ground bonuses (wet ground) and their prized rare elements count half as much again.")
            .Civ(species: 0).InPool(ResearchPool.Society).Fx(waterNeedCut: 0.30f));
        all.Add(N("TR_DOMES", "Pressure Domes", TechBranch.Expansion, 2, 160, new[] { "X1" },
            "Pressurised domes and buried habitats that make an airless rock somewhere a family can live.",
            "+10% habitability ceiling on Barren worlds and Moons (the worlds Terrans like least).")
            .Civ(species: 0).InPool(ResearchPool.Society)
            .Affinity((CelestialBodyType.BarrenPlanet, 0.10f), (CelestialBodyType.Moon, 0.10f)));
        all.Add(N("TR_COILGUN", "Coilgun Batteries", TechBranch.Weapons, 2, 200, new[] { "EN_RAILGUN" },
            "Railgun physics shrunk into a rotating turret: a ring of magnetic coils in place of the rails.",
            "Designer: Coilgun Battery (damage 18, 3 shots a day, range 50, on a normal turret arc instead of a railgun's narrow one).")
            .Civ(species: 0).InPool(ResearchPool.Engineering));
        all.Add(N("TR_METHOD", "Scientific Method", TechBranch.Science, 2, 220, new[] { "S2" },
            "Hypothesis, experiment, peer review, repeat: the habit that took a single species from fire to the stars.",
            "+8% research and surveys 10% faster.")
            .Civ(species: 0).InPool(ResearchPool.Physics).Fx(researchRate: 0.08f, surveySpeed: 0.10f));
        all.Add(N("TR_ARCO", "Vertical Cities", TechBranch.Logistics, 2, 220, new[] { "SO_CITYCENTER" },
            "Arcologies grown taller and denser: sky-farms, vertical transit and whole districts stacked inside one tower.",
            "Arcologies +35% output (growth, research and storage).")
            .Civ(species: 0).InPool(ResearchPool.Society).Boost(SurfaceBuildingType.Arcology, 1.35f));
        all.Add(N("TR_COMMAND", "Integrated Command", TechBranch.Hulls, 3, 320, new[] { "EN_FLEET2" },
            "One combat information centre that sees every sensor and every gun in the fleet: the Terran way of war.",
            "+1 Fleet Logistics (support capacity and designer interior space). Designer: Combat Information Centre (flagships: command 2, counts as two Control Rooms, +fleet accuracy).")
            .Civ(species: 0).InPool(ResearchPool.Engineering).Fx(fleetLogistics: 1));
        all.Add(N("TR_DIRECTORATE", "United Directorate", TechBranch.Logistics, 3, 340, new[] { "SO_ADMIN" },
            "A single government for every Terran world, with one budget, one grid code and one shipping schedule.",
            "+1 tile of Power Infrastructure and less transmission loss (as a Power Transmission tech); +5% of trade partners' stock shared (as a Logistics Networks tech).")
            .Civ(species: 0).InPool(ResearchPool.Society).Fx(capitalRange: 1, shareBonus: 0.05f));

        // ================= AQUARII (1): fertility, aquatic, Tidal Generator, Spawning Reef =================
        all.Add(N("AQ_KELP", "Kelp Cultivation", TechBranch.Expansion, 1, 60, new[] { "AG_IRRIGATION" },
            "Kelp forests farmed in rows like wheat: the Aquarii have always eaten from the sea, and now they sow it.",
            "Farms +15% output.")
            .Civ(species: 1).InPool(ResearchPool.Society).Boost(SurfaceBuildingType.Farm, 1.15f));
        all.Add(N("AQ_SONAR", "Echo-Location Arrays", TechBranch.Sensors, 1, 90, new[] { "PH_SENS1" },
            "The pulse-and-listen sense the Aquarii hunt with underwater, rebuilt as a radar for the void.",
            "Designer: Echo-Location Array (sensor 40, +10% survey speed). Surveys 5% faster.")
            .Civ(species: 1).InPool(ResearchPool.Physics).Fx(surveySpeed: 0.05f));
        all.Add(N("AQ_HYDRAULICS", "Bio-Hydraulic Armour", TechBranch.Defense, 1, 80, new[] { "EN_ARMOR1" },
            "Plating with a living fluid core that flows into a breach and sets hard, the way an Aquarii wound clots.",
            "Designer: Bio-Hydraulic Armour (armour 8, hull 26, strong against kinetic rounds; seals 1% of the hull a day).")
            .Civ(species: 1).InPool(ResearchPool.Engineering));
        all.Add(N("AQ_TIDES", "Tidal Harmonics", TechBranch.Power, 2, 160, new[] { "PH_GRIDDIST" },
            "Turbine vanes tuned to the resonance of each bay, so they catch the whole swell and not just the tide.",
            "Tidal Generators +30% output.")
            .Civ(species: 1).InPool(ResearchPool.Physics).Boost(SurfaceBuildingType.TidalGenerator, 1.30f)
            .WithIcon("Pylon", "Wave"));
        all.Add(N("AQ_BROOD", "Brood Currents", TechBranch.Expansion, 2, 180, new[] { "AQ_KELP" },
            "Warm, food-rich currents channelled through the reefs where the young are raised: more hatch, more thrive.",
            "Spawning Reefs +25% output; +5% population growth.")
            .Civ(species: 1).InPool(ResearchPool.Society).Boost(SurfaceBuildingType.SpawningReef, 1.25f).Fx(popGrowth: 0.05f));
        all.Add(N("AQ_FILM", "Water-Film Shields", TechBranch.Defense, 2, 200, new[] { "PH_SHIELD1", "AQ_HYDRAULICS" },
            "A charged skin of water held a hand's breadth off the hull: it boils away under fire and condenses back.",
            "Designer: Water-Film Shield (shield 45, recovers 5 a day: a little stronger and quicker than a Shield Generator).")
            .Civ(species: 1).InPool(ResearchPool.Physics));
        all.Add(N("AQ_PELAGIC", "Pelagic Colonisation", TechBranch.Expansion, 2, 220, new[] { "X1" },
            "Floating cities on open ocean and warm-water habitats under the ice: the deep is home, wherever it is.",
            "+10% habitability ceiling on Ice worlds, +5% on Ocean worlds; terraforming 10% faster. Aquarii ground bonuses (wet and icy ground) count half as much again.")
            .Civ(species: 1).InPool(ResearchPool.Society).Fx(terraSpeed: 0.10f)
            .Affinity((CelestialBodyType.IcePlanet, 0.10f), (CelestialBodyType.OceanPlanet, 0.05f)));
        all.Add(N("AQ_LEVIATHAN", "Leviathan Broods", TechBranch.Weapons, 3, 380, new[] { "EN_HANGAR", "AQ_BROOD" },
            "Strike craft that are bred, not built: living hunters raised in the hangar, which grow back their own losses.",
            "Designer: Leviathan Brood Bay (capital and carrier hulls: hangar 1.3, lost strike craft re-grow twice as fast).")
            .Civ(species: 1).InPool(ResearchPool.Engineering));

        // ================= PYROTHIANS (2): durability, furnace worlds, Magma Forge, Resonance Spire =================
        all.Add(N("PY_VENT", "Vent Mining", TechBranch.Industry, 1, 70, new[] { "EN_GEOTHERMAL" },
            "Pyrothians walk into the vents other species can only drill: hot ore taken straight from the source.",
            "Geothermal Plants +20% output; +5% ore and metal yield. Pyrothian ground bonuses (volcanic ground, metal crust) count half as much again.")
            .Civ(species: 2).InPool(ResearchPool.Engineering).Boost(SurfaceBuildingType.GeothermalPlant, 1.20f).Fx(oreYield: 0.05f));
        all.Add(N("PY_SLAG", "Slag Plating", TechBranch.Defense, 1, 70, new[] { "EN_ARMOR1" },
            "Furnace slag poured into hull moulds: thick, cheap and heavy, and it was born hotter than any laser.",
            "Designer: Slag Plating (armour 12, hull 26, strong against energy weapons; 30% heavier).")
            .Civ(species: 2).InPool(ResearchPool.Engineering));
        all.Add(N("PY_FORGE", "Deep Forge Rites", TechBranch.Industry, 2, 170, new[] { "I2" },
            "The old smelting chants, written down at last: when to tap, how deep to sink, how long to let the rock sing.",
            "Magma Forges +30% output.")
            .Civ(species: 2).InPool(ResearchPool.Engineering).Boost(SurfaceBuildingType.MagmaForge, 1.30f)
            .WithIcon("Ingot", "Magma"));
        all.Add(N("PY_HARMONICS", "Harmonic Lattices", TechBranch.Science, 2, 180, new[] { "S2" },
            "Crystal lattices cut to ring in sympathy with each other, so a whole forest of spires thinks as one.",
            "Resonance Spires +30% output.")
            .Civ(species: 2).InPool(ResearchPool.Physics).Boost(SurfaceBuildingType.ResonanceSpire, 1.30f));
        all.Add(N("PY_MAGMA", "Magma Reactors", TechBranch.Power, 2, 200, new[] { "PH_PWR_FISSION", "EN_GEOTHERMAL", "PY_VENT" },
            "A sealed core of molten rock kept liquid by its own decay heat: fusion-class power on almost no fuel.",
            "Designer: Magma Reactor (power 16, nearly free to run).")
            .Civ(species: 2).InPool(ResearchPool.Physics));
        all.Add(N("PY_PRESSURE", "Crushing-Air Habitats", TechBranch.Expansion, 2, 200, new[] { "X2" },
            "Pressure halls that keep a furnace-world atmosphere inside, so Pyrothians can settle cooler, thinner worlds.",
            "+10% habitability ceiling on Rocky and Barren worlds.")
            .Civ(species: 2).InPool(ResearchPool.Society)
            .Affinity((CelestialBodyType.RockyPlanet, 0.10f), (CelestialBodyType.BarrenPlanet, 0.10f)));
        all.Add(N("PY_RESONANCE", "Resonance Cannon", TechBranch.Weapons, 3, 320, new[] { "PH_ION", "PY_HARMONICS" },
            "A spire crystal driven past its breaking note: the shriek shakes a shield's field apart before it hits the hull.",
            "Designer: Resonance Cannon (energy; damage 22, range 45, x1.5 against shields).")
            .Civ(species: 2).InPool(ResearchPool.Physics).WithIcon(null, "Magma"));
        all.Add(N("PY_CARAPACE", "Thermal Carapace", TechBranch.Defense, 3, 340, new[] { "PY_SLAG", "EN_ARMOR3" },
            "Slag plating fused in place into a single rock shell, the way a Pyrothian's own skin hardened in the fire.",
            "Designer: Thermal Carapace (armour 16, hull 36; energy weapons barely mark it).")
            .Civ(species: 2).InPool(ResearchPool.Engineering));

        // ================= CRYITHN (3): longevity, cold, burrowers, Deep Archive, Cryo Vault =================
        all.Add(N("CR_VAULT", "Deep Cold Storage", TechBranch.Logistics, 1, 60, new[] { "SO_STORAGE" },
            "Galleries cut deeper into the permafrost, where anything put down stays exactly as it was left.",
            "Cryo Vaults +25% storage.")
            .Civ(species: 3).InPool(ResearchPool.Society).Boost(SurfaceBuildingType.CryoVault, 1.25f));
        all.Add(N("CR_LENS", "Crystal Lenses", TechBranch.Sensors, 1, 90, new[] { "PH_SENS1" },
            "Lenses grown over decades in still, frozen water: flawless optics that only a patient species would make.",
            "Designer: Crystal Lens Array (sensor 45; the ship's energy weapons +2% accuracy).")
            .Civ(species: 3).InPool(ResearchPool.Physics).WithIcon(null, "Snowflake"));
        all.Add(N("CR_BURROW", "Burrow Cities", TechBranch.Expansion, 2, 170, new[] { "SO_CIVIC1" },
            "Whole cities dug under the surface, out of the wind and the light: any cold rock with a crust will do.",
            "+10% habitability ceiling on Barren worlds, Moons and Asteroids. Cryithn ground bonuses (icy ground, crystal fields, bare rock) count half as much again.")
            .Civ(species: 3).InPool(ResearchPool.Society)
            .Affinity((CelestialBodyType.BarrenPlanet, 0.10f), (CelestialBodyType.Moon, 0.10f), (CelestialBodyType.Asteroid, 0.10f)));
        all.Add(N("CR_MEMORY", "Ancestral Memory", TechBranch.Logistics, 2, 200, new[] { "SO_INSTITUTE" },
            "Elders who remember three centuries teach in person: the archive is not read, it is recited by its authors.",
            "Deep Archives +30% output (research and storage).")
            .Civ(species: 3).InPool(ResearchPool.Society).Boost(SurfaceBuildingType.DeepArchive, 1.30f));
        all.Add(N("CR_ICELASER", "Cryo-Focused Lasers", TechBranch.Weapons, 2, 200, new[] { "PH_LASER", "CR_LENS" },
            "Supercooled crystal optics that never warp with heat: a beam that stays tight all the way to the target.",
            "Designer: Cryo-Focused Laser (damage 9, accuracy 0.98, range 45: further and truer than a Laser).")
            .Civ(species: 3).InPool(ResearchPool.Physics));
        all.Add(N("CR_ELDERS", "Elder Lore", TechBranch.Science, 2, 240, new[] { "S3" },
            "The eldest Cryithn remember the ruins when they were younger: where to dig, and what the glyphs once said.",
            "Excavating precursor ruins has a 20% chance of recovering an extra ancient schematic.")
            .Civ(species: 3).InPool(ResearchPool.Physics).Fx(ruinSchematicChance: 0.20f));
        all.Add(N("CR_LONGCOUNT", "The Long Count", TechBranch.Science, 3, 300, new[] { "S5" },
            "Research programmes planned across a lifetime longer than most species' histories, and seen through to the end.",
            "+1 research capacity at every research centre you own.")
            .Civ(species: 3).InPool(ResearchPool.Society).Fx(researchCap: 1));
        all.Add(N("CR_SUPERCOOL", "Superconducting Cores", TechBranch.Power, 3, 340, new[] { "PH_PWR_FUSION", "CR_LENS" },
            "Reactor windings kept at the cold of deep space, where current flows forever and nothing is lost to heat.",
            "Designer: Superconducting Core (power 20, nearly free to run).")
            .Civ(species: 3).InPool(ResearchPool.Physics));

        // ================= SYLVANS (4): adaptability, photosynthetic, Sun Grove, Mother Tree =================
        all.Add(N("SY_CANOPY", "Canopy Engineering", TechBranch.Expansion, 1, 70, new[] { "AG_IRRIGATION" },
            "Groves shaped bough by bough to catch every hour of light, with roots that share water and current.",
            "Sun Groves +25% output (power and growth).")
            .Civ(species: 4).InPool(ResearchPool.Society).Boost(SurfaceBuildingType.SunGrove, 1.25f)
            .WithIcon("Sun", "Tree"));
        all.Add(N("SY_SAIL", "Photon Sails", TechBranch.Propulsion, 1, 90, new[] { "PH_THR_CHEM" },
            "Leaf-thin sails that lean on starlight: slow to start, but they never run out of anything.",
            "Designer: Photon Sail (thrust 2.8, +evasion, no supply and no power).")
            .Civ(species: 4).InPool(ResearchPool.Physics).WithIcon(null, "Tree"));
        all.Add(N("SY_ROOTS", "Root Networks", TechBranch.Logistics, 2, 180, new[] { "SO_LOGI1" },
            "Root and fungus webs that join every settlement on a world, carrying water, sugar and news between them.",
            "+5% of trade partners' stock shared (as a Logistics Networks tech); Mother Trees +20% output. Sylvan ground bonuses (living soil) count half as much again.")
            .Civ(species: 4).InPool(ResearchPool.Society).Fx(shareBonus: 0.05f).Boost(SurfaceBuildingType.PlanetCapitol, 1.20f));   // 2026-12-10: the Mother Tree IS the Sylvan capitol now (SylvanWays)
        all.Add(N("SY_BARK", "Grown Hulls", TechBranch.Defense, 2, 200, new[] { "EN_HULL2", "SY_CANOPY" },
            "Hull plating grown from heartwood around a frame: it heals its own scars between fights, if slowly.",
            "Designer: Grown Hull Plating (armour 9, hull 30; re-grows 2% of the hull a day).")
            .Civ(species: 4).InPool(ResearchPool.Engineering).WithIcon("Armor", "Tree"));
        all.Add(N("SY_SEEDPOD", "Seed-Pod Launchers", TechBranch.Weapons, 2, 180, new[] { "EN_MISSILE", "SY_CANOPY" },
            "Hard seed pods packed with a volatile sap that follow a target's heat like a seedling follows the sun.",
            "Designer: Seed-Pod Launcher (explosive; damage 10, high tracking, range 55; cheap, needs no power).")
            .Civ(species: 4).InPool(ResearchPool.Engineering).WithIcon(null, "Tree"));
        all.Add(N("SY_SPORES", "Spore Colonies", TechBranch.Expansion, 2, 220, new[] { "X1" },
            "Hardy spore-mats seeded ahead of a colony, breaking down ice and rock into the first thin soil.",
            "+10% habitability ceiling on Ice worlds; terraforming 15% faster.")
            .Civ(species: 4).InPool(ResearchPool.Society).Fx(terraSpeed: 0.15f)
            .Affinity((CelestialBodyType.IcePlanet, 0.10f)));
        // 2026-12-14 (race identity audit): the Sylvans were the one race with seven civ techs, and nothing in their
        // line touched the Leaf Array — the photosynthetic people's strongest power plant (SylvanWays x1.4) and
        // the clearest expression of "dependent on adequate sunlight". An ordinary building boost through the
        // existing hook (Tech.buildingBoost -> TechEffects.BuildingTechMult -> PlacedBuilding.OutputMult, which
        // SurfaceOutput.Energy reads), so nothing new is wired. New id: no save holds it until it is researched.
        all.Add(N("SY_CHLORO", "Chloroplast Lattices", TechBranch.Power, 2, 170, new[] { "SY_CANOPY" },
            "Leaves bred thinner and darker, every cell packed with light-catchers: a Leaf Array that drinks the dimmest star.",
            "Leaf Arrays (Solar Arrays) +20% output.")
            .Civ(species: 4).InPool(ResearchPool.Physics).Boost(SurfaceBuildingType.SolarArray, 1.20f)
            .WithIcon("Sun", "Tree"));
        all.Add(N("SY_GAIA", "Gaian Accord", TechBranch.Expansion, 3, 400, new[] { "X14", "SY_SPORES" },
            "Every living thing on a world brought into one slow agreement: the planet itself starts helping.",
            "+10 terraform ceiling on every world, terraforming 20% faster, +5% population growth.")
            .Civ(species: 4).InPool(ResearchPool.Society).Fx(terraCeiling: 10f, terraSpeed: 0.20f, popGrowth: 0.05f));
    }
}
