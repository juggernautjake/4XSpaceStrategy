using UnityEngine;

// ============================================================================================
// CONSTRUCTION FX — what a building site looks like while it goes up (2026-12-10)
//
// The rules the construction animation (UI/ConstructionAnim*.cs) is drawn by, in one place:
//
//   CATEGORY   every SurfaceBuildingType is built by one recipe that fits what it is. A mine is dug and
//              drilled, a farm is tilled row by row, a plant gets a frame then a core that glows on, a
//              factory's girders go up level by level, housing stacks floors inside scaffolding, a lab's
//              dome closes segment by segment, a spaceport's pad is poured and a gantry rises, storage has
//              crates delivered, water work lays pipes then fills, a road is paved by a sweeping paver,
//              civic halls get a colonnade and a flag, defences a wall, a turret ring and a searchlight.
//              `CategoryOf` is an explicit switch over EVERY type; tools/construction-anim-check.mjs fails
//              the build check if a type is added to the enum without a case here.
//
//   STAGES     driven by the job's progress (SurfaceBuildJob.Progress, 0..1):
//                 survey      0.00 .. 0.06   stakes, a scan line, a surveyor (also while materials haul in)
//                 foundation  0.06 .. 0.22   ground dug, then poured, row by row
//                 frame       0.22 .. 0.48   the structure (FrameFraction runs 0.20 .. 0.56)
//                 cladding    0.48 .. 0.86   the REAL building art rises over the frame (CladFraction)
//                 finishing   0.86 .. 1.00   cranes come down, lights come on, tidy-up dust
//              then a completion flourish (glow pop, ring, dust puff, lights on).
//
//   CLADDING   PlanetViewWindow's construction fill (the finished art, revealed bottom-up) follows
//              `CladFraction(type, progress)`, so the overlay and the art agree on where the line is: every
//              structural piece of the overlay is clipped ABOVE that line, and the art consumes the frame
//              as it rises. SWEEP builds (farm, road, water, solar) lay their own surface cell by cell, so
//              their art waits until 0.88 and then comes up in the last stretch.
//
//   RACE       the same mechanics in each species' look and motion (`Race(sp)`): Terran steel and hazard
//              stripes and welding sparks; Aquarii hydraulic arms, water jets and bubbles, curved members;
//              Pyrothian molten pours, glowing seams and embers; Cryithn crystal lattices, glinting facets,
//              frost; Sylvan roots and vines weaving the frame, spores and leaves. The spark, molten and
//              smoke colours are RaceVfx's (the combat table), the lamp and glow BuildingArt's.
//
//   BUDGET     the "Combat effects: High / Medium / Low" setting (CombatFx.Quality) caps it, like every
//              other effect budget in the game:
//                                          High   Medium   Low
//                 animated sites at once     24      12      5   (visible ones; the rest draw a still stage)
//                 particles                 320     180     80
//                 completion/demolition     10       6      3   events at once
//
// Mirror for review without Unity: tools/construction-anim-preview.mjs (same numbers, same recipes).
// ============================================================================================

public enum ConstructionCategory { Mine, Farm, Power, Factory, Housing, Lab, Spaceport, Storage, Water, Road, Civic, Defence }

public sealed class ConstructionRace
{
    public Color steel, dark, seam, slab, dirt, accent, accent2, spark, dust, worker, lamp, glow, water, molten, smoke;
    /// How fast this race's sites move (Cryithn slow and deliberate, Terran brisk).
    public float pace = 1f;
}

public static class ConstructionFx
{
    // ---- Power variants (ConstructionCategory.Power's sub-recipes) ----
    public const int PwThermal = 0, PwGeo = 1, PwSolar = 2, PwWind = 3, PwGrid = 4;
    // ---- Mine variants ----
    public const int MineShaft = 0, MineDeepCore = 1;

    /// The recipe a type is built by, and its variant. FALSE for a type with no case (the check tool
    /// fails on that; at runtime it is drawn as a factory).
    public static bool TryCategory(SurfaceBuildingType t, out ConstructionCategory cat, out int sub)
    {
        sub = 0;
        switch (t)
        {
            // ---- excavation ----
            case SurfaceBuildingType.Mine: cat = ConstructionCategory.Mine; return true;
            case SurfaceBuildingType.DeepCoreMine: cat = ConstructionCategory.Mine; sub = MineDeepCore; return true;

            // ---- fields ----
            case SurfaceBuildingType.Farm: cat = ConstructionCategory.Farm; return true;

            // ---- power ----
            case SurfaceBuildingType.CombustionPlant: cat = ConstructionCategory.Power; sub = PwThermal; return true;
            case SurfaceBuildingType.SteamTurbine: cat = ConstructionCategory.Power; sub = PwThermal; return true;
            case SurfaceBuildingType.FissionReactor: cat = ConstructionCategory.Power; sub = PwThermal; return true;
            case SurfaceBuildingType.FusionReactor: cat = ConstructionCategory.Power; sub = PwThermal; return true;
            case SurfaceBuildingType.GeothermalPlant: cat = ConstructionCategory.Power; sub = PwGeo; return true;
            case SurfaceBuildingType.SolarArray: cat = ConstructionCategory.Power; sub = PwSolar; return true;
            case SurfaceBuildingType.SunGrove: cat = ConstructionCategory.Power; sub = PwSolar; return true;
            case SurfaceBuildingType.WindFarm: cat = ConstructionCategory.Power; sub = PwWind; return true;
            case SurfaceBuildingType.PowerNode: cat = ConstructionCategory.Power; sub = PwGrid; return true;
            case SurfaceBuildingType.Capacitor: cat = ConstructionCategory.Power; sub = PwGrid; return true;
            case SurfaceBuildingType.PowerDistribution: cat = ConstructionCategory.Power; sub = PwGrid; return true;

            // ---- factories and foundries ----
            case SurfaceBuildingType.Factory: cat = ConstructionCategory.Factory; return true;
            case SurfaceBuildingType.Refinery: cat = ConstructionCategory.Factory; return true;
            case SurfaceBuildingType.MagmaForge: cat = ConstructionCategory.Factory; return true;
            case SurfaceBuildingType.OrbitalFoundry: cat = ConstructionCategory.Factory; return true;

            // ---- housing and cities ----
            case SurfaceBuildingType.Habitat: cat = ConstructionCategory.Housing; return true;
            case SurfaceBuildingType.CityBlock: cat = ConstructionCategory.Housing; return true;
            case SurfaceBuildingType.Settlement: cat = ConstructionCategory.Housing; return true;
            case SurfaceBuildingType.Town: cat = ConstructionCategory.Housing; return true;
            case SurfaceBuildingType.City: cat = ConstructionCategory.Housing; return true;
            case SurfaceBuildingType.Arcology: cat = ConstructionCategory.Housing; return true;
            case SurfaceBuildingType.SpawningReef: cat = ConstructionCategory.Housing; return true;
            case SurfaceBuildingType.MotherTree: cat = ConstructionCategory.Housing; return true;

            // ---- labs and institutes ----
            case SurfaceBuildingType.ResearchOutpost: cat = ConstructionCategory.Lab; return true;
            case SurfaceBuildingType.ResearchCenter: cat = ConstructionCategory.Lab; return true;
            case SurfaceBuildingType.ParticleAccelerator: cat = ConstructionCategory.Lab; return true;
            case SurfaceBuildingType.DeepSpaceArray: cat = ConstructionCategory.Lab; return true;
            case SurfaceBuildingType.CulturalInstitute: cat = ConstructionCategory.Lab; return true;
            case SurfaceBuildingType.ResonanceSpire: cat = ConstructionCategory.Lab; return true;
            case SurfaceBuildingType.DeepArchive: cat = ConstructionCategory.Lab; return true;

            // ---- spaceports, docks, launch pads ----
            case SurfaceBuildingType.Spaceport: cat = ConstructionCategory.Spaceport; return true;
            case SurfaceBuildingType.SurfaceShipyard: cat = ConstructionCategory.Spaceport; return true;

            // ---- storage ----
            case SurfaceBuildingType.StorageDepot: cat = ConstructionCategory.Storage; return true;
            case SurfaceBuildingType.StorageFacility: cat = ConstructionCategory.Storage; return true;
            case SurfaceBuildingType.CryoVault: cat = ConstructionCategory.Storage; return true;

            // ---- water and hydro ----
            case SurfaceBuildingType.HydroPlant: cat = ConstructionCategory.Water; return true;
            case SurfaceBuildingType.HydroPump: cat = ConstructionCategory.Water; return true;
            case SurfaceBuildingType.DesalinationPlant: cat = ConstructionCategory.Water; return true;
            case SurfaceBuildingType.IrrigationHub: cat = ConstructionCategory.Water; return true;
            case SurfaceBuildingType.TidalGenerator: cat = ConstructionCategory.Water; return true;

            // ---- roads and logistics ----
            case SurfaceBuildingType.Road: cat = ConstructionCategory.Road; return true;
            case SurfaceBuildingType.Interstate: cat = ConstructionCategory.Road; return true;   // 2026-12-14
            case SurfaceBuildingType.LogisticsHub: cat = ConstructionCategory.Road; return true;

            // ---- civic and administration ----
            case SurfaceBuildingType.PlanetCapitol: cat = ConstructionCategory.Civic; return true;
            case SurfaceBuildingType.ColonyShipBase: cat = ConstructionCategory.Civic; return true;
            case SurfaceBuildingType.CityCenter: cat = ConstructionCategory.Civic; return true;
            case SurfaceBuildingType.PlanetaryAdministration: cat = ConstructionCategory.Civic; return true;

            // ---- defence and military ----
            case SurfaceBuildingType.ProvingGrounds: cat = ConstructionCategory.Defence; return true;
        }
        cat = ConstructionCategory.Factory;
        return false;
    }

    public static ConstructionCategory CategoryOf(SurfaceBuildingType t)
    {
        TryCategory(t, out var c, out _);
        return c;
    }

    // ---- Stages ----------------------------------------------------------------------------------

    public const int Survey = 0, Foundation = 1, Frame = 2, Cladding = 3, Finishing = 4;
    static readonly float[] StageEnd = { 0.06f, 0.22f, 0.48f, 0.86f, 1f };
    public const float FrameStart = 0.20f, FrameEnd = 0.56f, CladStart = 0.40f, CladEnd = 0.90f, FinishStart = 0.86f;
    /// Where a SWEEP build's art starts rising (it has laid its own surface cell by cell until then).
    public const float SweepCladStart = 0.88f;

    public static float StageEndOf(int stage) => StageEnd[Mathf.Clamp(stage, 0, StageEnd.Length - 1)];

    public static int StageOf(float p)
    {
        for (int i = 0; i < StageEnd.Length; i++) if (p < StageEnd[i]) return i;
        return Finishing;
    }

    static float Smooth(float u) { u = Mathf.Clamp01(u); return u * u * (3f - 2f * u); }

    public static float FrameFraction(float p) => Smooth((p - FrameStart) / (FrameEnd - FrameStart));

    /// Builds that lay their own surface tile by tile (the art waits for the end).
    public static bool Sweeps(ConstructionCategory cat, int sub)
        => cat == ConstructionCategory.Farm || cat == ConstructionCategory.Road || cat == ConstructionCategory.Water
        || (cat == ConstructionCategory.Power && sub == PwSolar);

    public static float CladStartFor(ConstructionCategory cat, int sub) => Sweeps(cat, sub) ? SweepCladStart : CladStart;

    public static float CladFraction(ConstructionCategory cat, int sub, float p)
        => Sweeps(cat, sub) ? Smooth((p - SweepCladStart) / (1f - SweepCladStart))
                            : Smooth((p - CladStart) / (CladEnd - CladStart));

    /// How much of a job's finished art is showing: PlanetViewWindow's construction fill line, 0 = none,
    /// 1 = all. The construction overlay clips its frame to the same line.
    public static float CladFraction(SurfaceBuildingType t, float p)
    {
        TryCategory(t, out var cat, out int sub);
        return CladFraction(cat, sub, Mathf.Clamp01(p));
    }

    // ---- Budgets (the Combat effects quality setting) ------------------------------------------------

    static int Pick(int low, int mid, int high) { int k = (int)CombatFx.Quality; return k == 2 ? high : k == 1 ? mid : low; }
    public static int MaxAnimatedSites => Pick(5, 12, 24);
    public static int MaxParticles => Pick(80, 180, 320);
    public static int MaxEvents => Pick(3, 6, 10);
    /// The hard ceiling the pools are sized for.
    public const int ParticlePool = 320, EventPool = 10;

    // ---- Race palettes ------------------------------------------------------------------------------

    static readonly string[] CivNames = { "Terran", "Aquarii", "Pyrothian", "Cryithn", "Sylvan" };
    static ConstructionRace[] races;

    public static ConstructionRace Race(int sp)
    {
        if (races == null) BuildRaces();
        return races[Mathf.Clamp(sp, 0, races.Length - 1)];
    }

    /// Re-read RaceVfx (F10 reloads its JSON).
    public static void Invalidate() => races = null;

    static Color C(float r, float g, float b, float a = 1f) => new Color(r, g, b, a);

    static void BuildRaces()
    {
        races = new ConstructionRace[5];
        // Terran: steel cranes, yellow-black hazard markings, welding sparks.
        races[0] = new ConstructionRace
        {
            steel = C(0.66f, 0.70f, 0.76f), dark = C(0.26f, 0.29f, 0.34f), seam = C(0.5f, 0.85f, 1f), slab = C(0.62f, 0.62f, 0.60f),
            dirt = C(0.50f, 0.40f, 0.28f), accent = C(1f, 0.80f, 0.10f), accent2 = C(0.10f, 0.10f, 0.10f), spark = C(1f, 0.86f, 0.40f),
            dust = C(0.62f, 0.52f, 0.40f, 0.7f), worker = C(1f, 0.50f, 0.10f), water = C(0.35f, 0.6f, 0.95f), molten = C(1f, 0.5f, 0.15f),
            pace = 1f,
        };
        // Aquarii: hydraulic arms, water jets, bubbles, smooth curves.
        races[1] = new ConstructionRace
        {
            steel = C(0.88f, 0.92f, 0.93f), dark = C(0.18f, 0.44f, 0.50f), seam = C(0.40f, 0.95f, 0.85f), slab = C(0.50f, 0.66f, 0.68f),
            dirt = C(0.34f, 0.44f, 0.45f), accent = C(1f, 0.56f, 0.50f), accent2 = C(0.10f, 0.75f, 0.70f), spark = C(0.55f, 1f, 0.90f),
            dust = C(0.72f, 0.92f, 0.96f, 0.6f), worker = C(0.40f, 0.95f, 0.85f), water = C(0.35f, 0.85f, 0.95f), molten = C(0.55f, 1f, 0.9f),
            pace = 0.85f,
        };
        // Pyrothian: molten pours, glowing seams, ember sparks, magma-cast frames.
        races[2] = new ConstructionRace
        {
            steel = C(0.30f, 0.24f, 0.22f), dark = C(0.12f, 0.09f, 0.09f), seam = C(1f, 0.45f, 0.08f), slab = C(0.30f, 0.25f, 0.24f),
            dirt = C(0.28f, 0.24f, 0.22f), accent = C(1f, 0.60f, 0.20f), accent2 = C(1f, 0.30f, 0.05f), spark = C(1f, 0.55f, 0.15f),
            dust = C(0.20f, 0.16f, 0.14f, 0.7f), worker = C(1f, 0.40f, 0.10f), water = C(0.35f, 0.6f, 0.85f), molten = C(1f, 0.38f, 0.06f),
            pace = 0.9f,
        };
        // Cryithn: crystal lattices growing, facets catching light, frost.
        races[3] = new ConstructionRace
        {
            steel = C(0.76f, 0.86f, 1f), dark = C(0.40f, 0.45f, 0.70f), seam = C(0.88f, 0.80f, 1f), slab = C(0.58f, 0.66f, 0.80f),
            dirt = C(0.52f, 0.57f, 0.66f), accent = C(0.85f, 0.65f, 1f), accent2 = C(0.55f, 0.50f, 1f), spark = C(0.90f, 0.95f, 1f),
            dust = C(0.88f, 0.92f, 1f, 0.55f), worker = C(0.70f, 0.85f, 1f), water = C(0.6f, 0.85f, 1f), molten = C(0.8f, 0.9f, 1f),
            pace = 0.65f,
        };
        // Sylvan: grown, not built — roots and vines weave the frame; spores and leaves.
        races[4] = new ConstructionRace
        {
            steel = C(0.48f, 0.34f, 0.20f), dark = C(0.26f, 0.18f, 0.10f), seam = C(0.40f, 0.82f, 0.30f), slab = C(0.34f, 0.50f, 0.24f),
            dirt = C(0.36f, 0.28f, 0.18f), accent = C(1f, 0.85f, 0.40f), accent2 = C(0.30f, 0.70f, 0.25f), spark = C(0.80f, 1f, 0.40f),
            dust = C(1f, 0.92f, 0.50f, 0.6f), worker = C(0.30f, 0.75f, 0.30f), water = C(0.35f, 0.7f, 0.85f), molten = C(0.8f, 1f, 0.4f),
            pace = 0.75f,
        };
        // The combat table's colours where they mean the same thing (one source of race colour):
        // the spark is the race's tracer, a Pyrothian pour its magma damage colour, smoke its damage smoke;
        // lamps and glows are the building art's.
        for (int i = 0; i < races.Length; i++)
        {
            var r = races[i];
            var vfx = RaceVfx.ForCiv(CivNames[i]);
            if (vfx != null)
            {
                r.spark = vfx.tracerColour;
                if (i == 2) r.molten = vfx.damageColour;
                r.smoke = new Color(vfx.damageSmoke.r, vfx.damageSmoke.g, vfx.damageSmoke.b, 0.7f);
            }
            else r.smoke = C(0.22f, 0.21f, 0.2f, 0.7f);
            r.lamp = BuildingArt.LampColor(i);
            r.glow = BuildingArt.GlowColor(i);
        }
    }
}
