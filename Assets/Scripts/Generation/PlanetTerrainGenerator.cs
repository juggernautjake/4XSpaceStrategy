using System.Collections;
using System.Collections.Generic;
using UnityEngine;

// Generates a planet's surface from a resolution-independent, deterministic noise field.
//
// The whole point: SampleNormalized(u,v) returns the same terrain for the same (u,v) no matter how
// many tiles/pixels you sample. So the low-res grid viewer and the high-res detailed map render the
// SAME continents and oceans — the detailed view just samples more densely (and with extra octaves)
// to reveal finer coastlines and features. Both are driven by body.terrainSeed + continentFrequency.
public static class PlanetTerrainGenerator
{
    public struct NoiseParams
    {
        public float scale;      // frequency multiplier (feature density)
        public float elevation, moisture, heat, ridge; // amplitude multipliers

        /// WHERE THE SEA SITS, 0 (bone dry) .. 1 (everything drowned). 0.5 is neutral.
        ///
        /// Separate from `elevation`, which is now purely how much RELIEF a world has. These used to be
        /// the same number: water level was implemented by scaling the elevation amplitude, so asking
        /// for more water squashed the whole terrain toward the mid-line and the mountains flattened
        /// out instead of being flooded. A world at maximum water had no relief left to drown.
        ///
        /// Now they are independent. Relief is the shape of the land; sea level slides up and down
        /// across that fixed shape, so raising it swallows the lowlands first, then the hills, and at
        /// maximum covers even the peaks — while the peaks themselves never change height.
        public float seaLevel;

        /// NEGATIVE means "never set" — a default-constructed struct or a save written before this
        /// existed. Zero is a legal, meaningful value (a bone-dry world) and must not be confused with
        /// absence: treating 0 as unset made the driest setting on the slider silently snap back to
        /// half-flooded, made draining a world past a point re-flood it, and persisted a dry world as
        /// a wet one.
        public float SeaLevelOrNeutral => seaLevel >= 0f ? Mathf.Clamp01(seaLevel) : 0.5f;

        public bool HasSeaLevel => seaLevel >= 0f;

        public static NoiseParams Default => new NoiseParams
        { scale = 1f, elevation = 1f, moisture = 1f, heat = 1f, ridge = 1f, seaLevel = 0.5f };
    }

    // "Water Level" bounds — the Terrain Sandbox's Elevation slider's old range, kept as the amplitude
    // window the Water Level slider maps onto (see WaterLevelFromElevation/ElevationFromWaterLevel).
    public const float ElevationMin = 0.3f, ElevationMax = 2f;

    // Water Level is now its OWN axis (NoiseParams.seaLevel), not a re-reading of elevation amplitude.
    // These two remain the shared translation between "how much water does this world have" (0..1, the
    // slider and the terraforming gates) and the parameter that expresses it, so every caller —
    // PlanetViewWindow's sandbox, BiosphereRules, the generators — still goes through one place.
    //
    // The mapping is now the identity, because seaLevel IS the water level. Kept as named functions
    // rather than deleted: they document the relationship, and the old names meant the change did not
    // have to ripple through every call site.
    public static float WaterLevelFromSeaLevel(float seaLevel) => Mathf.Clamp01(seaLevel);
    public static float SeaLevelFromWaterLevel(float waterLevel) => Mathf.Clamp01(waterLevel);

    // ---- Where the sea stands, in landHeight units --------------------------------------------------
    //
    // THE ONE RULE: water level moves the WATERLINE, never the land. Every classifier below gets the
    // ground's real height plus this offset, and adds the offset ONLY to its water tests. So filling a
    // world drowns its lowest ground first and leaves the shape of everything above the water untouched;
    // draining it uncovers exactly the terrain that was always there.
    //
    // 0.5 must map to 0. Every threshold in this file — Terran's 0.36 shoreline, Ice's 0.3, Barren's salt
    // flats — was tuned against a neutral sea, and a neutral sea has to keep meaning what it meant.
    //
    // THE MIDDLE IS THE OLD MAPPING, EXACTLY: `sea = waterLevel - 0.5`, slope 1. Every world already
    // generated or saved sits in here, and its coastline has to come back identical — a mapping that
    // merely "felt right" would silently reflood the whole galaxy on the next load.
    //
    // Only the last few percent at each END is stretched, and only because a slope-1 mapping cannot quite
    // reach: landHeight spans roughly -0.5..1.5 at maximum Elevation Range, so a linear −0.5 still leaves
    // water lying in the deepest basins of a world set to NO water, and a linear +0.5 still leaves summits
    // dry on one set to FULL. Inside the ramp zone the ends run out to clear both extremes, so 0 really is
    // a dry world and 1 really is a drowned one, at any relief setting.
    const float SeaShiftDry = -1.1f;      // below the deepest basin at max relief
    const float SeaShiftDrowned = 1.6f;   // above the highest summit at max relief
    const float SeaRamp = 0.08f;          // how much of each end is stretched

    public static float SeaShift(float waterLevel)
    {
        float w = Mathf.Clamp01(waterLevel);

        // The dry end: from the linear value at the top of the ramp, out to fully drained at 0.
        if (w < SeaRamp)
            return Mathf.Lerp(SeaShiftDry, SeaRamp - 0.5f, w / SeaRamp);

        // The drowned end: from the linear value at the bottom of the ramp, out to fully flooded at 1.
        if (w > 1f - SeaRamp)
            return Mathf.Lerp((1f - SeaRamp) - 0.5f, SeaShiftDrowned, (w - (1f - SeaRamp)) / SeaRamp);

        return w - 0.5f;
    }

    // ---- Where ZERO METRES is, which is not always where the water is ------------------------------
    //
    // "The terrain altitudes range from 11,000 to nearly 17,000 meters. There needs to be a baseline of
    // 0 Meters for there to be that much of a height increase. Worlds should always have a 'sea level'
    // or a level around or just above 0 M and then you can expand upwards or downwards. Most planets
    // follow this rule, but moons seem to be irregular."
    //
    // They were irregular because the readout's zero was the WATERLINE, and on a dry world the waterline
    // is deliberately pushed below the deepest basin (SeaShiftDry, so that "no water" really means none).
    // On a moon with a water level near zero that put the datum 0.74 units under the mid-line, and the
    // stored elevation is clamped to 0..1 on top of that — so every tile on the world read between 8,900
    // and 20,900 m. The number was measuring the distance to a sea that did not exist.
    //
    // THE DATUM IS THE WATERLINE WHEN THERE IS A SEA, AND A FIXED LEVEL WHEN THERE IS NOT. Above a water
    // level of 0.40 — everything the classifier calls a world with water, LandWater being 0.35 — zero is
    // the shoreline exactly, as before, so an ocean world's coasts are its 0 m contour. Below that the
    // datum stops following the water down and holds at the shoreline a 0.40 world would have had: a
    // dry world's typical ground then reads a couple of thousand metres, its basins a few hundred below
    // zero, and a small moon spans zero to a kilometre or so. Max(), so the two regimes meet without a
    // step, and the classifiers' own water tests still read SeaShift — this moves the ruler, not the sea.
    const float DryDatumWaterLevel = 0.40f;

    /// Where 0 m stands for a world at this water level, in the same units as SeaShift.
    public static float DatumShift(float waterLevel)
        => Mathf.Max(SeaShift(waterLevel), SeaShift(DryDatumWaterLevel));

    // Back-compat shims for callers that still speak in elevation. A world loaded from a save made
    // before seaLevel existed had its water baked into its elevation amplitude, so this recovers the
    // water level that amplitude used to mean.
    public static float WaterLevelFromElevation(float elevation) => Mathf.InverseLerp(ElevationMax, ElevationMin, elevation);
    public static float ElevationFromWaterLevel(float waterLevel) => Mathf.Lerp(ElevationMax, ElevationMin, waterLevel);

    public struct Sample
    {
        public TerrainType terrain;

        /// THE GROUND UNDERNEATH, when `terrain` is water, ice or snow.
        ///
        /// "Snow biomes and ice biomes are really just types of water biomes, only frozen, so biomes such
        /// as these should not be THE biome, but more like a modifier. Like when an ocean grows in grid
        /// size, the terrain that was enveloped still exists — if I wanted to remove the water, it will
        /// still be there."
        ///
        /// It genuinely still is there, because elevation is decided by geology alone and no terraforming
        /// touches it (see the elevation pipeline in SampleNormalized). This field just makes that
        /// legible: the tile readout says "Ocean over Steppe" rather than only "Ocean", so the player can
        /// see what draining a sea would uncover before spending a project on finding out.
        ///
        /// Equal to `terrain` on a tile that is neither flooded nor frozen. Never itself a water type.
        public TerrainType ground;

        /// What this tile would be WITHOUT the shoreline beach band (2026-12-10): equal to `terrain`
        /// except on a Beach, where it is the land biome the classifier would otherwise have returned.
        /// ApplyWaterAndShores reverts a beach to this when it stands more than one tile from the water.
        public TerrainType inland;

        public float shade;      // 0..1 per-pixel brightness jitter
        public float elevation;  // 0..1
        public bool water;

        // The rest of the field the biome was CLASSIFIED from. Exposed so gameplay (SurfaceIndex) can
        // read the same numbers the terrain was made of, instead of inventing a parallel noise field
        // that happens to disagree with what the map shows. This is what makes an ocean reliably cooler
        // than a desert on the same world: they aren't two guesses, they're one temperature value —
        // the ocean is an ocean BECAUSE of it.
        public float temperature;  // 0..1, scaled by the planet's own heat (distance from its star)
        public float moisture;     // 0..1
        public float ridge;        // 0..1 — broken, mountainous ground
        public float latitude;     // 0 equator .. 1 pole
    }

    // ---- THE ELEVATION BUDGET ---------------------------------------------------------------------
    //
    // Four terms, deliberately in descending order of authority, so that reading them tells you what
    // decides a world's shape: its plates first, then its faults and vents, then noise last and least.
    // Every one of them is measured in the same 0..1 landHeight units the classifiers threshold against,
    // so their sizes can be compared directly against each other and against those thresholds.

    /// How far a continental plate rides above — or an oceanic plate sits below — the mean surface.
    ///
    /// The single largest term, and it should be: on a world with plates, WHICH PLATE you are standing on
    /// is the first-order fact about how high you are. At 0.26 a continental plate lands around 0.76 and
    /// an ocean basin around 0.24, so a neutral sea (which stands at 0.36 in these units) drowns the
    /// basins and leaves the continents dry — a world with real coastlines, drawn by its own geology,
    /// before a single line of noise is involved.
    const float ContinentalRelief = 0.26f;

    // How much a convergent plate boundary lifts the ridge (mountain-building) field at the fault. A
    // strong head-on collision (belt≈1, convergence≈1) adds this much, enough to push raised ground
    // over the Mountains threshold; a divergent boundary subtracts it (a thinning rift).
    const float TectonicRidgeGain = 0.6f;

    /// How high a volcanic hotspot piles its dome. Applied to the SQUARE of the hotspot field, so the
    /// 97%+ vent gets nearly all of it and the surrounding 70% skirt gets about half — a cone, rather
    /// than a plateau with a mountain somewhere on it.
    const float HotspotUpliftGain = 0.30f;

    // ---- THE VARIATION PASS ------------------------------------------------------------------------
    //
    // "And then the terrain generation can apply some more variation to elevation across the grid map."
    // Its job is BASINS, not peaks: somewhere for water to collect that the plates did not already
    // provide. It cannot raise a mountain at any setting, because `ridge` is computed from the GEOLOGY
    // lift and never sees this term at all (see RidgeFromRelief).
    //
    // SIZED AGAINST THE MEASURED NOISE, not against its nominal range. The field has a standard
    // deviation of 0.124, not 0.5, so a "gain of 0.30" moves the ground by ±0.075 in practice — a
    // twentieth of what the waterline sweeps across. Measured (Node port, four worlds of 200x100, the
    // water level rolled across its full 0.10..1.00 generation range):
    //
    //                                  share of water rolls giving a 15-85% ocean world
    //     dead world, gain 0.30                   17%     <- almost every world bone dry or drowned
    //     dead world, gain 0.45                   26%
    //     dead world, gain 0.55                   32%
    //
    // A plate world does not have this problem — its continental and oceanic crust are half a unit apart
    // by construction, so it sits at 63% either way — which is exactly why the two gains differ. On a
    // world with no plates the noise is the ONLY thing drawing a coastline, so it has to do more of the
    // work. At 0.55 a dead world runs 18% ocean at water level 0.5, 40% at 0.6 and 71% at 0.7: a
    // gradient you can terraform along rather than a switch.
    const float VariationGain = 0.24f;
    const float DeadWorldVariationGain = 0.55f;

    // ---- HOW FINE THE VARIATION MAY BE, AND HOW MUCH OF IT A SMALL WORLD GETS --------------------
    //
    // "Some worlds have extremely varied altitudes between grids. This is far too inconsistent and
    // should be smoothed out quite a bit... especially for what are essentially tiny moons or asteroid
    // sized objects."
    //
    // Two causes, measured in tools/terrain-relief-check.mjs, and neither is the gain above.
    //
    // THE FIRST IS SAMPLING. The pass was six octaves at a fixed frequency whatever the grid. On a 15-cell
    // moon the base period is three cells wide, so octaves two to five have periods of a cell and a half,
    // three quarters, and under — which is not terrain, it is per-tile static, and every tile of it
    // crossed a 500 m contour against its neighbour (66% of cell edges carried a line). So the number of
    // octaves is now a property of the WORLD: the finest one kept is the finest whose period is still at
    // least this many cells wide on that world's own grid. A big world keeps all six; a moon keeps the
    // two that describe anything. Deterministic per body (grid size is a function of mass and id), so
    // the field is still the same field however densely it is sampled.
    //
    // THE SECOND IS SCALE. The same amplitude was applied to a 0.1-mass moon and a 4-mass super-earth,
    // so a rock a few hundred kilometres across carried six kilometres of relief — and with a 500 m
    // contour every fifth of a cell, a 50-cell moon with a 3 km spread drew a line on more than half of
    // its cell edges however smooth the field was (measured: 54%). A contour map is only legible when
    // there are a few cells BETWEEN the lines, so relief is scaled by how many cells a base feature
    // spans on this world's grid: a feature 32 cells across keeps everything, a ten-cell one keeps a
    // third, down to a floor so the smallest rock still has shape. That is a statement about mass,
    // because the grid is one (MapMetrics.WidthForMass), and it is the form of the statement the
    // contours actually care about.
    public const float MinVariationPeriodCells = 3f;
    /// The base noise period may never be narrower than this many cells — see the frequency cap in
    /// SampleNormalized. Six is two octaves' worth of room above the variation floor.
    public const float MinBasePeriodCells = 6f;
    public const float SmallBodyReliefFloor = 0.20f;
    public const float FullReliefPeriodCells = 32f;

    /// The octaves the variation pass may use on this world without dropping under the cell size.
    static int VariationOctaves(float cellsPerPeriod, int cap)
    {
        int n = 1;
        while (n < cap && cellsPerPeriod / (1 << n) >= MinVariationPeriodCells) n++;
        return n;
    }

    /// How much of its rolled relief a world keeps, from how many cells its base feature spans on its
    /// own grid: everything at 32 cells and up (an Earth-sized grid), a fifth on the smallest rock.
    public static float ReliefScale(float cellsPerPeriod)
        => Mathf.Clamp(cellsPerPeriod / FullReliefPeriodCells, SmallBodyReliefFloor, 1f);

    // How much a plate boundary moves the GROUND ITSELF, as a fraction of the world's relief.
    //
    // Ridge and elevation are two different statements and the terrain needs both. `ridge` says the ground
    // is BROKEN — it is what turns a tile into Mountains or Canyon once it is high enough — but it never
    // raised the land, so a fault crossing a plain produced rugged lowland and a fault crossing the sea
    // produced rugged seabed. The ranges followed the fault lines only in the sense that the roughness
    // did; the CONTOURS were still pure noise, which is why the mountains on a tectonic world looked
    // scattered rather than folded.
    //
    // Now a convergent margin lifts the land and a divergent one drops it, which is the actual mechanism:
    // two plates driving together have nowhere to put the crust but up, and two pulling apart leave a
    // trough between them that fills with sea. At 0.22 of the 0..1 relief band a head-on collision lifts
    // low ground into the highland range and highland into mountains, and a full rift drops a coastal
    // plain under the waterline — big enough to read as the dominant feature of a tectonic world's map,
    // small enough that the underlying continents are still the continents the elevation noise drew.
    const float TectonicUpliftGain = 0.22f;

    // Octaves of noise the SURFACE GRID is built from.
    //
    // Six, matching what SurfaceTextureRenderer has always used to draw the detail map. It was four,
    // which was the right call while the grid was six times coarser than the render — there is no point
    // resolving detail finer than a cell. Now that a cell IS a detail texel, those two extra octaves are
    // the coastlines and fine features the map exists to show.
    public const int Octaves = 6;

    // ---- The surface grid ----
    // The one grid: gameplay builds on it, and every map renders one texel per cell of it.
    // Uses the body's own terrainParams so live edits are reflected everywhere consistently.
    public static PlanetSurface GenerateSurface(CelestialBody body)
    {
        return Build(body, body.terrainParams, Octaves);
    }

    public static PlanetSurface GenerateSurfaceWithParams(
        CelestialBody body, float noiseScale, float elevationStrength,
        float moistureStrength, float heatStrength, float ridgeStrength)
    {
        body.terrainParams = new NoiseParams
        {
            scale = Mathf.Clamp(noiseScale <= 0f ? 1f : noiseScale, 0.3f, 4f),
            elevation = Mathf.Max(0.1f, elevationStrength),
            moisture = Mathf.Max(0.1f, moistureStrength),
            heat = Mathf.Max(0.1f, heatStrength),
            ridge = Mathf.Max(0.1f, ridgeStrength),
            // Carried over rather than left at the struct default: this rebuilds terrainParams wholesale
            // from five arguments, and omitting sea level silently reset every world it touched to a
            // half-flooded default.
            seaLevel = body.terrainParams.SeaLevelOrNeutral
        };
        return Build(body, body.terrainParams, Octaves);
    }

    static PlanetSurface Build(CelestialBody body, NoiseParams p, int octaves)
    {
        // The per-cell sampling on every core when it can (BuildParallel); same grid, cell for cell.
        var parallel = BuildParallel(body, p, octaves);
        if (parallel != null) return parallel;

        // Drain the stepped version. ONE implementation of the terrain build, two entry points — the same
        // pattern GalaxyGenerator and SolarSystemGenerator already use for their own stepped twins. A
        // second copy of this loop would be a second place for the two views of a world to drift apart.
        PlanetSurface result = null;
        var it = BuildStepped(body, p, octaves, s => result = s);
        while (it.MoveNext()) { }
        return result;
    }

    // ============================================================================================
    // THE SURFACE BUILD ON EVERY CORE (2026-12-18, "speed up loading")
    //
    // A load rebuilds every world's surface from its seed (FromDTO), and that was ~90% of the load: 45
    // worlds took 10.1-10.7 s of an 11.5-12.8 s Load.Apply, nearly all of it SampleNormalized run once per
    // cell on one core. Every cell's sample is independent of every other cell's, so the columns are
    // shared out across the thread pool; the neighbour passes after it (despeckle, water and shores,
    // foothill forests, corner splits) stay on the main thread, unchanged and in the same order.
    //
    // IDENTICAL GRID. Each cell runs exactly the code the serial loop runs, with the same inputs, and
    // writes only its own tile — so which thread ran it cannot change the result.
    //
    // WHY IT IS SAFE TO CALL THE SAMPLER FROM WORKERS. Read end to end (SampleGeo, SampleClimate and
    // everything they call: SphereNoise, TectonicsMap.Sample/CrustAtSmoothed, GeothermalMap, PlanetTemperature,
    // BiosphereRules, GasGiantStorms, SphereGrid, MapMetrics), the sampler is pure arithmetic over the
    // body's fields EXCEPT for five lazy per-world caches, each filled on first ask:
    //     TectonicsMap.Get (plate layout), GeothermalMap's intensity, plume and plate-motion tables, and
    //     GasGiantStorms' single-entry spot memo.
    // WarmForWorkers fills all five on the main thread first, so the workers only ever READ them (a
    // Dictionary read with no writer is safe). TectonicsMap.Get is also asked twice and must hand back the
    // same layout both times — a layout that missed its own cache check would be rebuilt (written) on every
    // cell — and if it does not, this falls back to the serial build. No Unity engine API is touched by the
    // sampler except Mathf.PerlinNoise on the LegacyFlatNoise probe path, which also stays serial.
    //
    // ANY FAILURE FALLS BACK. A worker exception, a platform without threads (WebGL), or the switch below
    // turned off: the serial build runs instead, exactly as before.
    // ============================================================================================

    /// Off = every surface builds on the main thread, as before. For A/B checks; nothing sets it in play.
    public static bool ParallelBuild = true;

    /// Below this many cells the thread hand-off costs more than it saves (a 10x5 moon).
    const int ParallelMinCells = 2048;

    static PlanetSurface BuildParallel(CelestialBody body, NoiseParams p, int octaves)
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        return null;
#else
        if (!ParallelBuild || LegacyFlatNoise || body == null) return null;
        if (System.Environment.ProcessorCount < 2) return null;
        int width = MapMetrics.SurfW(body);
        int height = MapMetrics.SurfH(body);
        if (width * height < ParallelMinCells) return null;
        if (!WarmForWorkers(body)) return null;

        var surface = new PlanetSurface(width, height);
        var inland = new TerrainType[width, height];
        try
        {
            // One column per work item: the same column order the serial loop walks, and every write is to
            // this column's own cells.
            System.Threading.Tasks.Parallel.For(0, width, x =>
            {
                for (int y = 0; y < height; y++)
                {
                    var uv = SphereGrid.CellUV(width, height, x, y);
                    Sample s = SampleNormalized(body, uv.x, uv.y, p, octaves);
                    surface.tiles[x, y] = new TerrainTile(s.terrain, s.ground, s.shade, s.elevation);
                    inland[x, y] = s.inland;
                }
            });
        }
        catch (System.Exception e)
        {
            Debug.LogWarning($"[PlanetTerrainGenerator] parallel surface build failed for {body.name}, building serially: {e.GetBaseException().Message}");
            return null;
        }

        // BuildStepped's tail, unsliced: the same passes in the same order.
        { var d = DespeckleStepped(surface); while (d.MoveNext()) { } }
        FinishSurface(body, surface, inland);
        return surface;
#endif
    }

    /// Would BuildParallel take this world? (The same tests, minus the cache warm-up.)
    static bool ParallelEligible(CelestialBody body, int width, int height)
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        return false;
#else
        return ParallelBuild && !LegacyFlatNoise && body != null && System.Environment.ProcessorCount >= 2
               && width * height >= ParallelMinCells;
#endif
    }

    /// Sample columns [x0, x1) on the thread pool, exactly as BuildStepped's serial loop would. False if a
    /// worker threw (the caller samples those columns again serially; every cell is overwritten).
    static bool SampleColumns(CelestialBody body, NoiseParams p, int octaves, PlanetSurface surface,
                              TerrainType[,] inland, int x0, int x1)
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        return false;
#else
        int width = surface.width, height = surface.height;
        try
        {
            System.Threading.Tasks.Parallel.For(x0, x1, x =>
            {
                for (int y = 0; y < height; y++)
                {
                    var uv = SphereGrid.CellUV(width, height, x, y);
                    Sample s = SampleNormalized(body, uv.x, uv.y, p, octaves);
                    surface.tiles[x, y] = new TerrainTile(s.terrain, s.ground, s.shade, s.elevation);
                    inland[x, y] = s.inland;
                }
            });
            return true;
        }
        catch (System.Exception e)
        {
            Debug.LogWarning($"[PlanetTerrainGenerator] parallel slice failed for {body.name}, sampling serially: {e.GetBaseException().Message}");
            return false;
        }
#endif
    }

    /// Check: build this world's surface both ways and count the cells that differ in any field the
    /// build sets (type, ground, shade, elevation, split, splitType). Should always be 0. Leaves
    /// body.surface alone. For the Editor (unity-pipeline eval) after a change to the sampler.
    public static int CompareParallelToSerial(CelestialBody body)
    {
        if (body == null) return 0;
        bool was = ParallelBuild;
        PlanetSurface serial, par;
        try
        {
            ParallelBuild = false; serial = GenerateSurface(body);
            ParallelBuild = true;  par = BuildParallel(body, body.terrainParams, Octaves) ?? GenerateSurface(body);
        }
        finally { ParallelBuild = was; }
        if (serial.width != par.width || serial.height != par.height) return serial.width * serial.height;
        int diff = 0;
        for (int x = 0; x < serial.width; x++)
            for (int y = 0; y < serial.height; y++)
            {
                var a = serial.tiles[x, y]; var b = par.tiles[x, y];
                if (a.type != b.type || a.ground != b.ground || a.shade != b.shade || a.elevation != b.elevation ||
                    a.split != b.split || a.splitType != b.splitType) diff++;
            }
        return diff;
    }

    /// Fill every lazy per-world cache the sampler reads, so workers only read them. False = a cache that
    /// would not hold (see the section comment): build serially.
    static bool WarmForWorkers(CelestialBody body)
    {
        if (TectonicsMap.Active(body))
        {
            var layout = TectonicsMap.Get(body);
            if (!ReferenceEquals(layout, TectonicsMap.Get(body))) return false;
        }
        GeothermalMap.HotspotAt(body, 0.5f, 0.5f);   // hotspot intensity + plume table
        GeothermalMap.WorldIntensity(body);           // plate-motion table (ClimateFigures, per cell)
        GasGiantStorms.Spots(body, out _);            // the spot memo (a no-op on anything but a giant)
        return true;
    }

    /// The neighbour passes after despeckling — shared by BuildStepped and BuildParallel so the two cannot
    /// drift apart.
    static void FinishSurface(CelestialBody body, PlanetSurface surface, TerrainType[,] inland)
    {
        ApplyWaterAndShores(surface, inland);
        ForestFoothills(body, surface);
        // Sloped corners for the globe (SphereGrid): derived from the finished grid, never saved.
        SphereGrid.ComputeSplits(surface);
    }

    // ============================================================================================
    // TERRAFORMING REGENERATES ONLY THE CLIMATE, IN PLACE (2026-12-10)
    //
    // "Terraforming causes a lot of lag." It did: every terraform step (about once a second per world,
    // twice when a project and the terraformer grind both fired) rebuilt the whole surface from scratch —
    // ~50 Perlin lookups plus a plate query per cell, 20,000 cells on an Earth, 80,000 on a super-earth,
    // 200,000 on the biggest grids — then threw away every TerrainTile and allocated a new grid. 60 ms to
    // over half a second, in one frame, every second.
    //
    // Terraforming moves heat, moisture and the waterline (Blend/Compose), never the GROUND, so everything
    // SampleGeo computes is the same every step. A TerraformField keeps it per world and each step re-runs
    // only SampleClimate, the same clean-up passes, and then COPIES the result onto the live grid,
    // recording which cells actually changed — the dirty list every downstream consumer (overlays, the
    // globe, the map texture) works from instead of the whole world.
    //
    // IDENTICAL RESULTS, BY CONSTRUCTION: SampleNormalized is literally SampleClimate(SampleGeo(...)), the
    // clean-up passes are the same functions in the same order, and the field is re-baked whenever
    // anything SampleGeo reads might have moved (the key below — seed, grid, shape params, type, plates).
    // ============================================================================================

    /// Which cells one terraform step changed, and how. Cell index = y * width + x.
    public sealed class TerrainDelta
    {
        public readonly List<int> cells = new List<int>();   // every cell whose tile changed at all
        public int water, biosphere, molten, other;          // the modifier each change belongs to
        public bool full;                                    // the grid was replaced (size changed / first build)
        public void Clear() { cells.Clear(); water = biosphere = molten = other = 0; full = false; }
    }

    sealed class TerraformField
    {
        // ---- the key: everything SampleGeo reads ----
        public float seed, scale, elevation, ridge, continentFrequency;
        public int w, h, surfaceSize, id;
        public CelestialBodyType type;
        public bool tectonics, remodelling;
        public TectonicsMap.Layout layout;

        public GeoSample[] geo;
        public GeoSample[] indexGeo;           // the same geology at the index sampler's octave count
        public int indexOctaves;
        public PlanetSurface scratch;          // reused grid the climate pass is built into
        public TerrainType[,] inland;          // reused Sample.inland buffer for the shore pass
        public readonly ClimateMemo memo = new ClimateMemo();
        public float lastUse;

        public bool Matches(CelestialBody b, NoiseParams p, int width, int height, TectonicsMap.Layout l)
            => geo != null && w == width && h == height && id == b.id && type == b.type &&
               seed == b.terrainSeed && scale == p.scale && elevation == p.elevation && ridge == p.ridge &&
               continentFrequency == b.continentFrequency && surfaceSize == b.surfaceSize &&
               tectonics == b.hasTectonics && remodelling == (b.remodelToType >= 0) &&
               ReferenceEquals(layout, l);
    }

    static readonly Dictionary<CelestialBody, TerraformField> terraformFields = new Dictionary<CelestialBody, TerraformField>();
    // A field is width*height GeoSamples (28 bytes each) plus a reusable grid — a few MB on the largest
    // worlds — so only the worlds actually being terraformed keep one.
    const int MaxTerraformFields = 6;

    /// Forget every cached geology field (new game, load). Cheap; the next step re-bakes.
    public static void DropTerraformFields() => terraformFields.Clear();
    public static void DropTerraformField(CelestialBody b) { if (b != null) terraformFields.Remove(b); }

    /// Re-run this world's climate over its cached geology and write the result onto the LIVE surface,
    /// changing only the tiles that differ. Fills `delta` with the cells that changed. Produces exactly
    /// the grid GenerateSurface(body) would — see the section comment.
    public static void RegenerateClimateInPlace(CelestialBody body, TerrainDelta delta)
    {
        delta.Clear();
        if (body == null) return;
        var p = body.terrainParams;
        int width = MapMetrics.SurfW(body), height = MapMetrics.SurfH(body);

        // A world whose grid is missing or the wrong size cannot be patched: build it whole, as before.
        var live = body.surface;
        if (live == null || live.tiles == null || live.width != width || live.height != height)
        {
            body.surface = GenerateSurface(body);
            delta.full = true;
            return;
        }

        // ---- the geology, baked once per world (or whenever anything it reads has moved) ----
        TectonicsMap.Layout layout = TectonicsMap.Active(body) ? TectonicsMap.Get(body) : null;
        GeothermalMap.HotspotIntensity(body);   // the same lazy bake BuildStepped pays up front
        terraformFields.TryGetValue(body, out var f);
        if (f == null || !f.Matches(body, p, width, height, layout))
        {
            if (f == null)
            {
                if (terraformFields.Count >= MaxTerraformFields) EvictOldestField();
                f = new TerraformField();
                terraformFields[body] = f;
            }
            BakeField(f, body, p, width, height, layout);
        }
        f.lastUse = Time.realtimeSinceStartup;

        // ---- the climate, into the reused scratch grid — BuildStepped's loop, minus the noise ----
        var scratch = f.scratch;
        var inland = f.inland;
        f.memo.Reset();
        int i = 0;
        for (int x = 0; x < width; x++)
            for (int y = 0; y < height; y++)
            {
                // Where the cell is on the ball: the lat/long map coordinate of its centre (on a cube
                // atlas the row is not a latitude). Exactly (x + 0.5) / w, (y + 0.5) / h on lat/long.
                var uv = SphereGrid.CellUV(width, height, x, y);
                i = y * width + x;
                Sample s = SampleClimate(body, uv.x, uv.y, p, in f.geo[i], f.memo);
                var t = scratch.tiles[x, y];
                // Exactly what `new TerrainTile(s.terrain, s.ground, s.shade, s.elevation)` holds.
                t.type = s.terrain; t.ground = s.ground; t.shade = s.shade; t.elevation = s.elevation;
                t.ore = OreType.None; t.oreRichness = 0f; t.occupied = false;
                inland[x, y] = s.inland;
            }

        // The same neighbour passes, in the same order, as BuildStepped.
        { var d = DespeckleStepped(scratch); while (d.MoveNext()) { } }
        ApplyWaterAndShores(scratch, inland);
        ForestFoothills(body, scratch);

        // ---- copy onto the live grid, cell by cell, recording what moved ----
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                var src = scratch.tiles[x, y];
                var dst = live.tiles[x, y];
                if (dst == null)
                {
                    dst = new TerrainTile(src.type, src.ground, src.shade, src.elevation);
                    live.tiles[x, y] = dst;
                    delta.cells.Add(y * width + x); delta.other++;
                    continue;
                }
                bool terrain = dst.type != src.type || dst.ground != src.ground;
                bool look = dst.shade != src.shade || dst.elevation != src.elevation;
                if (!terrain && !look && dst.ore == src.ore && dst.oreRichness == src.oreRichness) continue;

                if (terrain) CountChange(delta, dst.type, dst.ground, src.type, src.ground);
                else delta.other++;
                dst.type = src.type; dst.ground = src.ground; dst.shade = src.shade; dst.elevation = src.elevation;
                dst.ore = src.ore; dst.oreRichness = src.oreRichness;
                // `occupied` is left alone: it describes the structures standing here, not the ground, and
                // a step that leaves a tile's terrain as it was must not un-stamp a building on it.
                delta.cells.Add(y * width + x);
            }
        // Sloped corners follow the new grid. Whole-grid is a few ms at most, far below the climate pass.
        if (delta.cells.Count > 0) SphereGrid.ComputeSplits(live);
    }

    // Which modifier a changed tile belongs to — for the report and for consumers that only care about
    // one of them. Water: sea, lake, ice and snow cover appearing, leaving or changing. Molten: molten rock
    // forming or cooling. Biosphere: living ground (forest, grass, jungle, swamp...) appearing or dying.
    static void CountChange(TerrainDelta d, TerrainType oldT, TerrainType oldG, TerrainType newT, TerrainType newG)
    {
        if (oldT == TerrainType.MoltenRock || newT == TerrainType.MoltenRock) d.molten++;
        else if (IsCover(oldT) || IsCover(newT)) d.water++;
        else if (IsLiving(oldT) || IsLiving(newT)) d.biosphere++;
        else d.other++;
    }

    /// Ground that only exists because something is growing on it.
    public static bool IsLiving(TerrainType t)
    {
        switch (t)
        {
            case TerrainType.Forest: case TerrainType.Grassland: case TerrainType.Jungle:
            case TerrainType.Swamp: case TerrainType.Savanna: case TerrainType.Steppe:
            case TerrainType.Taiga: case TerrainType.Tundra: case TerrainType.Plains:
                return true;
            default:
                return false;
        }
    }

    static void BakeField(TerraformField f, CelestialBody body, NoiseParams p, int width, int height,
                          TectonicsMap.Layout layout)
    {
        f.seed = body.terrainSeed; f.scale = p.scale; f.elevation = p.elevation; f.ridge = p.ridge;
        f.continentFrequency = body.continentFrequency; f.surfaceSize = body.surfaceSize; f.id = body.id;
        f.w = width; f.h = height; f.type = body.type; f.tectonics = body.hasTectonics;
        f.remodelling = body.remodelToType >= 0; f.layout = layout;

        int n = width * height;
        if (f.geo == null || f.geo.Length != n) f.geo = new GeoSample[n];
        f.indexGeo = null;   // baked lazily by SampleForIndex against this key
        if (f.scratch == null || f.scratch.width != width || f.scratch.height != height)
        {
            f.scratch = new PlanetSurface(width, height);
            for (int x = 0; x < width; x++)
                for (int y = 0; y < height; y++)
                    f.scratch.tiles[x, y] = new TerrainTile(TerrainType.Barren);
            f.inland = new TerrainType[width, height];
        }

        for (int x = 0; x < width; x++)
            for (int y = 0; y < height; y++)
            {
                var uv = SphereGrid.CellUV(width, height, x, y);
                f.geo[y * width + x] = SampleGeo(body, uv.x, uv.y, p, Octaves);
            }
    }

    /// SurfaceIndex's per-cell sample. On a world with a live TerraformField this re-uses its geology
    /// (baked once at the index's own octave count) and runs only the climate half; anywhere else it is
    /// SampleNormalized. Same result either way — see the TERRAFORMING section above.
    public static Sample SampleForIndex(CelestialBody body, int x, int y, float u, float v, NoiseParams p, int octaves)
    {
        if (body != null && body.surface != null && terraformFields.TryGetValue(body, out var f) && f.geo != null &&
            body.surface.width == f.w && body.surface.height == f.h && x >= 0 && y >= 0 && x < f.w && y < f.h &&
            MapMetrics.SurfW(body) == f.w && MapMetrics.SurfH(body) == f.h)
        {
            TectonicsMap.Layout layout = TectonicsMap.Active(body) ? TectonicsMap.Get(body) : null;
            if (f.Matches(body, p, f.w, f.h, layout))
            {
                if (f.indexGeo == null || f.indexOctaves != octaves)
                {
                    GeothermalMap.HotspotIntensity(body);
                    if (f.indexGeo == null || f.indexGeo.Length != f.w * f.h) f.indexGeo = new GeoSample[f.w * f.h];
                    for (int ix = 0; ix < f.w; ix++)
                        for (int iy = 0; iy < f.h; iy++)
                        {
                            var uv = SphereGrid.CellUV(f.w, f.h, ix, iy);
                            f.indexGeo[iy * f.w + ix] = SampleGeo(body, uv.x, uv.y, p, octaves);
                        }
                    f.indexOctaves = octaves;
                }
                return SampleClimate(body, u, v, p, in f.indexGeo[y * f.w + x], null);
            }
        }
        return SampleNormalized(body, u, v, p, octaves);
    }

    static void EvictOldestField()
    {
        CelestialBody oldest = null; float t = float.MaxValue;
        foreach (var kv in terraformFields)
            if (kv.Value.lastUse < t) { t = kv.Value.lastUse; oldest = kv.Key; }
        if (oldest != null) terraformFields.Remove(oldest);
    }

    /// How long a single frame may spend building terrain before yielding, in milliseconds.
    ///
    /// A TIME budget rather than a row count, because grids run from 10x5 to 640x320 — any fixed number
    /// of rows gives a moon five frames and a gas giant three hundred. Six milliseconds leaves room for
    /// the loading screen's own work inside a 16ms frame.
    const double StepBudgetMs = 6.0;

    /// The terrain build, time-sliced.
    ///
    /// This is the fix for the loading screen's framerate. A world's whole surface used to be built
    /// between two yields, so one frame lasted as long as generating an entire planet — 100ms for a
    /// small one, several hundred for a gas giant. The dots, the bar and the star's pop-out all animate
    /// per frame, so at three to eight frames a second they crawled. Yielding inside the loop turns one
    /// enormous frame into dozens of ordinary ones; the same total work, spread where it can be seen.
    ///
    /// Hands the finished surface back through a callback because C# iterators cannot have out params.
    public static IEnumerator BuildStepped(CelestialBody body, NoiseParams p, int octaves,
                                           System.Action<PlanetSurface> done)
    {
        // Dimensions come from MapMetrics, which every map renderer also reads. They used to be computed
        // here as `surfaceSize * 2` while the detail renderer independently used `surfaceSize * 2 * 6`,
        // and the two silently disagreed by a factor of six on each axis — which is exactly why a 1x1
        // building was drawn six terrain pixels wide.
        int width = MapMetrics.SurfW(body);
        int height = MapMetrics.SurfH(body);

        PlanetSurface surface = new PlanetSurface(width, height);

        // ---- THE LAZY BAKES, PAID BEFORE THE SLICED LOOP AND NOT INSIDE IT --------------------------
        //
        // SampleNormalized asks TectonicsMap.Sample and GeothermalMap.HotspotAt per cell, and both build
        // their world-level data on FIRST ASK. The budget check below runs after a whole COLUMN, so
        // whatever those bakes cost was landing inside the first column's span — one unyielded frame
        // carrying an entire world's plate layout on top of 320 cells of noise, which is exactly the
        // shape of stall the loading screen reports and cannot attribute.
        //
        // Touching them here, with a yield of their own on either side, moves that cost somewhere the
        // screen can draw through. Both are cached, so the loop below now finds them ready.
        yield return null;
        // Gated exactly as SampleNormalized gates it, so a world with no plates does not build a layout
        // here that the sampler would never have asked for.
        if (TectonicsMap.Active(body)) TectonicsMap.Get(body);
        GeothermalMap.HotspotIntensity(body);   // seeds the intensity cache HotspotAt reads per cell
        yield return null;

        // What each cell would be without the beach band (Sample.inland), kept only for the shore pass
        // below — one array per world build, not per frame.
        var inland = new TerrainType[width, height];

        var clock = System.Diagnostics.Stopwatch.StartNew();

        // ON EVERY CORE, STILL IN SLICES (2026-12-18, docs/performance-2026-12-18.md). New-game generation
        // builds every world through here, and it sampled on one core inside a 6 ms slice per frame, so the
        // other cores sat idle for the whole galaxy. Each slice now samples a run of columns with
        // Parallel.For — the same per-cell code BuildParallel runs at load — and the main thread waits for
        // the slice inside its own budget, so nothing else runs while workers read the world's caches (the
        // caches are re-warmed before every slice, because the main thread may build another world between
        // two of this one's slices). Identical grid: every cell is sampled by the same code with the same
        // inputs, and writes only its own tile.
        int col = 0;
        if (ParallelEligible(body, width, height))
        {
            int run = Mathf.Max(1, System.Environment.ProcessorCount / 2);   // first slice: a guess, then measured
            while (col < width)
            {
                if (!WarmForWorkers(body)) break;                            // a cache would not hold: serial below
                int start = col, end = Mathf.Min(width, col + run);
                long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                if (!SampleColumns(body, p, octaves, surface, inland, start, end)) break;   // failed: serial below
                double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                col = end;
                // Size the next run to fill the budget (columns are near enough the same cost each).
                double perCol = ms / (end - start);
                run = Mathf.Clamp((int)(StepBudgetMs / System.Math.Max(0.001, perCol)), 1, width);
                if (col < width) { yield return null; clock.Restart(); }
            }
        }

        for (int x = col; x < width; x++)
        {
            for (int y = 0; y < height; y++)
            {
                // The lat/long map coordinate of the cell's centre on the ball (SphereGrid.CellUV): exactly
                // (x + 0.5) / w, (y + 0.5) / h on a lat/long grid; on a cube atlas, where the cell really is.
                var uv = SphereGrid.CellUV(width, height, x, y);
                Sample s = SampleNormalized(body, uv.x, uv.y, p, octaves);
                // The ground under any water/ice and the tile's elevation travel with it: the readout
                // wants both every frame the cursor moves, and re-deriving them means re-running the
                // whole noise field for one cell.
                surface.tiles[x, y] = new TerrainTile(s.terrain, s.ground, s.shade, s.elevation);
                inland[x, y] = s.inland;
            }

            // Checked per COLUMN, not per cell: Stopwatch.Elapsed is not free, and a single column is a
            // few hundred samples at most — fine grain enough to hold the budget without measuring it
            // into the ground.
            if (clock.Elapsed.TotalMilliseconds >= StepBudgetMs)
            {
                yield return null;
                clock.Restart();
            }
        }

        // Neighbour-aware clean-up the per-cell noise can't do on its own: connect water bodies (a small
        // pool touching the open sea IS the sea) and ring the oceans with beaches. Runs on the GRID — the
        // surface the Planet View map and gameplay read — so those agree; the distant 3D globe (a separate
        // per-pixel render) keeps the smooth noise view, which reads the same from orbit.
        // Remove speckle BEFORE the water/shore pass, so flood-fill and beaches run on the terrain the
        // player will actually see rather than on a noisier draft of it.
        //
        // A frame each was not enough. "Twenty times cheaper per cell than sampling" is true and still
        // leaves a 640x320 world doing two hundred thousand cells inside ONE frame, twice — which on the
        // largest worlds is the second-biggest unyielded span in the whole load after the sampling itself.
        // Both are sliced on the same 6 ms budget the sampler uses, so neither can produce a hitch that
        // scales with world size.
        yield return null;
        { var d = DespeckleStepped(surface); while (d.MoveNext()) yield return d.Current; }
        yield return null;
        // ApplyWaterAndShores is NOT sliced, and deliberately so: its first phase is a flood fill, and a
        // flood fill stopped half way is a half-connected ocean. Making it restartable would mean
        // carrying the frontier across frames, which is a lot of state for a pass that is a few
        // milliseconds even on the largest grid — it is the DESPECKLE above that was the expensive one,
        // because that one is genuinely per-cell work with a neighbourhood scan inside it.
        FinishSurface(body, surface, inland);   // water and shores, foothill forests, corner splits

        done?.Invoke(surface);
    }

    // ============================================================================================
    // FORESTED FOOTHILLS (2026-12-09) — "Give Forest tiles a higher chance to spawn at the foot of
    // mountains, just because I like that aesthetic."
    //
    // A post-pass on the finished grid: open temperate ground (Grassland, Plains) within two tiles of a
    // mountain tile — Chebyshev distance, walked with SphereGrid.Offset (longitude wrapping on lat/long,
    // across face seams on a cube) — has a chance to become Forest: ~60% of
    // the band right against the range, ~35% one tile further out. The mountains themselves are never
    // touched, and neither is anything wet, frozen, arid or already wooded.
    //
    // CLUMPED, NOT SPECKLED: the roll is a seamless low-frequency noise field (WorldNoise) rather than a
    // per-tile coin, so the woods come out as stands along the foot of a range instead of salt-and-pepper
    // — and the whole pass is a pure function of the grid and terrainSeed, so a world still regenerates
    // identically from its seed.
    //
    // Only on a world with a live biosphere: grass and plains are already life, but the gate keeps this
    // honest if a classifier ever hands bare ground one of those types.
    // ============================================================================================
    const float FoothillForestNear = 0.60f, FoothillForestFar = 0.35f;

    static void ForestFoothills(CelestialBody body, PlanetSurface surf)
    {
        if (body == null || surf?.tiles == null || !body.biosphereActive) return;
        int w = surf.width, h = surf.height;
        if (w < 3 || h < 3) return;
        var tiles = surf.tiles;

        // Snapshot the mountain mask first, so a tile turned to forest can never move the band. A snow-
        // capped peak is still a mountain: Snow is cover, and its ground says what is underneath.
        var mountain = new bool[w, h];
        bool any = false;
        for (int x = 0; x < w; x++)
            for (int y = 0; y < h; y++)
            {
                var t = tiles[x, y];
                if (t == null) continue;
                if (t.type == TerrainType.Mountains || t.ground == TerrainType.Mountains)
                { mountain[x, y] = true; any = true; }
            }
        if (!any) return;

        // Stands a few tiles across: about a quarter as many blobs round the equator as there are cells
        // round it (the width on lat/long, four faces on a cube).
        float blobs = Mathf.Max(4f, GridWalk.EquatorCells(w, h) / 4f);
        for (int x = 0; x < w; x++)
            for (int y = 0; y < h; y++)
            {
                var t = tiles[x, y];
                if (t == null || t.HasCover) continue;
                if (t.type != TerrainType.Grassland && t.type != TerrainType.Plains) continue;

                int d = 3;
                for (int dy = -2; dy <= 2 && d > 1; dy++)
                {
                    for (int dx = -2; dx <= 2; dx++)
                    {
                        // Exactly the old wrap and pole test on lat/long; across seams on a cube.
                        if (!SphereGrid.Offset(w, h, x, y, dx, dy, out int mx, out int my)) continue;
                        if (!mountain[mx, my]) continue;
                        int cd = Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dy));
                        if (cd < d) d = cd;
                        if (d == 1) break;
                    }
                }
                if (d > 2) continue;

                float chance = d == 1 ? FoothillForestNear : FoothillForestFar;
                var uv = SphereGrid.CellUV(w, h, x, y);
                float roll = WorldNoise(body, uv.x, uv.y, blobs, 401f, 2);
                // WorldNoise sits around 0.5 with most of its mass in ~0.3..0.7; spread it to 0..1 so the
                // chances above mean roughly what they say.
                roll = Mathf.Clamp01((roll - 0.5f) * 2.2f + 0.5f);
                if (roll >= chance) continue;

                t.type = TerrainType.Forest;
                t.ground = TerrainType.Forest;
            }
    }

    /// `DespeckleTerrain`, yielding on the same 6 ms budget the sampler uses.
    ///
    /// The snapshot is taken WHOLE before any cell is rewritten — that is the pass's defining property,
    /// that every cell is judged against the original neighbourhood rather than against a map already
    /// half-edited — so slicing must not interleave reading and writing. Two sliced loops, in order,
    /// preserve it exactly: nothing in the first loop writes, and nothing in the second reads `tiles`.
    static IEnumerator DespeckleStepped(PlanetSurface surf)
    {
        int w = surf.width, h = surf.height;
        if (w < 3 || h < 3) yield break;   // too small for "isolated" to mean anything

        var clock = System.Diagnostics.Stopwatch.StartNew();

        var src = new TerrainType[w, h];
        for (int x = 0; x < w; x++)
        {
            for (int y = 0; y < h; y++) src[x, y] = surf.tiles[x, y].type;
            if (clock.Elapsed.TotalMilliseconds >= StepBudgetMs) { yield return null; clock.Restart(); }
        }

        // A flat array indexed by the enum, not a Dictionary<TerrainType,int> — see the note on the
        // original pass: Mono has no default comparer for a user enum, so a dictionary boxes every key.
        int typeCount = System.Enum.GetValues(typeof(TerrainType)).Length;
        var counts = new int[typeCount];
        bool cube = SphereGrid.IsCube(w, h);

        for (int x = 0; x < w; x++)
        {
            for (int y = 0; y < h; y++)
            {
                var t = src[x, y];
                if (IsWater(t)) continue;
                if (IsRareFeature(t)) continue;

                System.Array.Clear(counts, 0, counts.Length);

                bool anySame = false;
                void Consider(TerrainType n)
                {
                    if (n == t) anySame = true;
                    if (IsWater(n)) return;              // never promote a land tile to water
                    counts[(int)n]++;
                }

                // The four edge neighbours (GridWalk): longitude wraps and latitude does not on lat/long —
                // the same asymmetry the flood fill uses — and a cube's face seams are crossed.
                for (int k = 0; k < 4; k++)
                {
                    int j = GridWalk.Step(w, h, cube, x, y, k);
                    if (j >= 0) Consider(src[j % w, j / w]);
                }

                if (anySame) continue;                   // not isolated — leave it alone

                TerrainType best = t; int bestCount = 0;
                for (int i = 0; i < counts.Length; i++)
                    if (counts[i] > bestCount) { bestCount = counts[i]; best = (TerrainType)i; }

                // Needs a real majority: two of the four neighbours agreeing.
                if (bestCount >= 2) surf.tiles[x, y].type = best;
            }

            if (clock.Elapsed.TotalMilliseconds >= StepBudgetMs) { yield return null; clock.Restart(); }
        }
    }

    // Neighbour coherence: a tile with no neighbour of its own kind becomes the local majority.
    //
    // The classifier decides each cell independently from continuous fields, so wherever a field sits on
    // a threshold it flickers cell to cell and the map speckles — one tundra pixel in a desert, a lone
    // jungle tile on a glacier. Individually each is a defensible reading of the noise; together they
    // read as static, and they make terrain look random rather than placed.
    //
    // Only ISOLATED cells are touched — zero orthogonal neighbours matching — so genuine two-cell
    // features, coastlines and thin ridges all survive. Water is left alone entirely: an isolated water
    // tile is a pond, which is a real thing, and ApplyWaterAndShores is the pass that judges water bodies
    // by size on purpose.
    //
    // Decided from a SNAPSHOT rather than in place, so the result does not depend on which corner the
    // loop started from — an in-place filter feeds its own output forward and smears features east.
    /// Tiles that are SUPPOSED to appear alone, and so must survive a filter that deletes lone tiles.
    ///
    /// A volcano is a single cell where a fault crosses high ground — that is what it is. Despeckling
    /// treats "no neighbour like me" as evidence of noise, which is right for a stray tundra pixel in a
    /// desert and exactly wrong for these: it would quietly delete the rarest and most interesting
    /// features on a world, and they are the ones the survey overlays and ore generation key off.
    static bool IsRareFeature(TerrainType t)
    {
        switch (t)
        {
            case TerrainType.Volcano:
            case TerrainType.CryoVolcano:
            case TerrainType.GeyserField:
            case TerrainType.CrystalField:
                return true;
            default:
                return false;
        }
    }

    // DespeckleTerrain (the unsliced version) lived here. Deleted rather than kept beside
    // DespeckleStepped: two implementations of one rule drift, and the one that drifts is the one
    // nobody is running.

    // Post-classification clean-up that needs to see a tile's NEIGHBOURS (the per-cell sampler can't).
    //   1. Water bodies are flood-filled: a large connected body is OCEAN, a small isolated one is a LAKE —
    //      so a lake that touches the ocean is part of the ocean (same body, classed by total size), and a
    //      pond cut off from the sea reads as its own lake. Frozen water stays frozen; open-ocean reefs are
    //      kept when their body is a sea.
    //   2. Shorelines: soft lowland immediately touching the open ocean becomes BEACH, so coasts read as
    //      beaches rather than jungle/desert running straight into the surf. Cold/rocky shores are left as
    //      the classifier set them (a snowy or cliff coast, not a sandy one).
    //   3. Beaches stay on the shore (2026-12-10, "make beaches smaller, max 1 grid from the water
    //      source"): a Beach with no liquid water (Ocean, Reef, Lake, River) among its 8 neighbours goes
    //      back to the land biome the classifier would have given it without the beach band (`inland`,
    //      from Sample.inland). The classifier's band is an ELEVATION band, so on a gentle coast it ran
    //      several tiles inland; this trims it to the one-tile strip that touches the water.
    // Neighbours are the grid's own (GridWalk): longitude wraps in x and latitude does not on a lat/long
    // map (the poles are edges); a cube-sphere's face seams are crossed. Deterministic — the same
    // grid in gives the same grid out — so save/load and terraform re-runs reproduce it exactly.
    static void ApplyWaterAndShores(PlanetSurface surf, TerrainType[,] inland)
    {
        int w = surf.width, h = surf.height;
        if (w <= 0 || h <= 0) return;
        var tiles = surf.tiles;

        // ---- 1) Water bodies -> Ocean (large) or Lake (small enclosed) ----
        var visited = new bool[w, h];
        // A water body at least this big is open sea rather than an enclosed lake.
        //
        // The floor used to be a flat 10 cells, which was fine when the smallest grid was 96x48 (4,608
        // cells) and is nonsense now that grid size tracks mass: a mass-0.1 moon gets 10x5, where a
        // 10-cell minimum means a fifth of the entire globe must be one connected body of water before
        // anything counts as an ocean — so tiny worlds came out with no oceans, and since beaches only
        // ring Ocean tiles, no coastlines either.
        //
        // ONLY the floor changed. The old expression was `Max(10, (w*h)/18)`, and it is worth being
        // precise about which half of it was doing the work: at the old 96x48 minimum, (w*h)/18 is 256,
        // so the divisor always won and the flat 10 never bound at all. 1/18 IS the rule, and it stays.
        // Lowering the floor from 10 to 3 changes behaviour only below ~180 cells — grids that could not
        // exist before and now can.
        int seaMin = Mathf.Max(3, (w * h) / 18);
        bool cube = SphereGrid.IsCube(w, h);
        var stack = new Stack<int>();
        var bodyCells = new List<int>();

        for (int x = 0; x < w; x++)
            for (int y = 0; y < h; y++)
            {
                if (visited[x, y] || !IsWater(tiles[x, y].type)) continue;

                bodyCells.Clear();
                stack.Clear();
                stack.Push(x * h + y);
                visited[x, y] = true;
                while (stack.Count > 0)
                {
                    int packed = stack.Pop();
                    int cx = packed / h, cy = packed % h;
                    bodyCells.Add(packed);
                    for (int k = 0; k < 4; k++)
                    {
                        int j = GridWalk.Step(w, h, cube, cx, cy, k);
                        if (j >= 0) PushWater(tiles, visited, stack, j % w, j / w, h);
                    }
                }

                bool sea = bodyCells.Count >= seaMin;
                foreach (int packed in bodyCells)
                {
                    int cx = packed / h, cy = packed % h;
                    var tt = tiles[cx, cy].type;
                    if (tt == TerrainType.FrozenSea) continue;             // ice stays ice, sea or lake
                    if (tt == TerrainType.Reef && sea) continue;          // reefs belong to open ocean
                    tiles[cx, cy].type = sea ? TerrainType.Ocean : TerrainType.Lake;
                }
            }

        // ---- 2) Beaches ring the open ocean ----
        // Snapshot the ocean mask first so a newly-made beach doesn't seed another beach one tile inland.
        var isOcean = new bool[w, h];
        for (int x = 0; x < w; x++)
            for (int y = 0; y < h; y++)
                isOcean[x, y] = tiles[x, y].type == TerrainType.Ocean;

        for (int x = 0; x < w; x++)
            for (int y = 0; y < h; y++)
            {
                if (!BeachEligible(tiles[x, y].type)) continue;
                bool coastal = false;
                for (int k = 0; k < 4 && !coastal; k++)
                {
                    int j = GridWalk.Step(w, h, cube, x, y, k);
                    coastal = j >= 0 && isOcean[j % w, j / w];
                }
                if (coastal) tiles[x, y].type = TerrainType.Beach;
            }

        // ---- 2b) ...and no beach further than one tile from the water ----
        // Water tiles are never rewritten here, so reading the live grid is safe (no snapshot needed).
        // A cell whose stored inland type is not usable land (should not happen: only a Beach sample
        // carries a different one, and it is always land) simply stays a beach.
        if (inland != null && inland.GetLength(0) == w && inland.GetLength(1) == h)
            for (int x = 0; x < w; x++)
                for (int y = 0; y < h; y++)
                {
                    if (tiles[x, y].type != TerrainType.Beach) continue;
                    if (BesideLiquid(tiles, w, h, x, y)) continue;
                    var back = inland[x, y];
                    if (back == TerrainType.Beach || IsCover(back)) continue;
                    tiles[x, y].type = back;
                }

        // ---- 3) Keep `ground` honest ----
        //
        // Both passes above rewrite `type` — a lake becomes an ocean, a jungle becomes a beach — without
        // touching `ground`, which is right for the water cases (the seabed did not change when we
        // decided the pool was part of the sea) and wrong for the land ones: a tile that is now a beach
        // is not a beach lying ON something, it IS a beach, and leaving `ground` pointing at the jungle
        // it used to be would have the readout announce "Beach over Jungle" forever.
        //
        // The rule is the invariant `ground` is defined by: a tile with no cover on it is its own ground.
        for (int x = 0; x < w; x++)
            for (int y = 0; y < h; y++)
                if (!IsCover(tiles[x, y].type)) tiles[x, y].ground = tiles[x, y].type;
    }

    /// Is any of the 8 neighbours (Chebyshev distance 1: longitude wrapping on lat/long, across face
    /// seams on a cube) LIQUID water — sea, reef, lake or river? The same set WaterSupply.IsLiquid calls
    /// drinkable; sea ice does not make a beach.
    static bool BesideLiquid(TerrainTile[,] tiles, int w, int h, int x, int y)
    {
        for (int dy = -1; dy <= 1; dy++)
        {
            for (int dx = -1; dx <= 1; dx++)
            {
                if (dx == 0 && dy == 0) continue;
                if (!SphereGrid.Offset(w, h, x, y, dx, dy, out int nx, out int ny)) continue;
                var n = tiles[nx, ny];
                if (n == null) continue;
                var nt = n.type;
                if (nt == TerrainType.Ocean || nt == TerrainType.Reef
                    || nt == TerrainType.Lake || nt == TerrainType.River) return true;
            }
        }
        return false;
    }

    static void PushWater(TerrainTile[,] tiles, bool[,] visited, Stack<int> stack, int nx, int ny, int h)
    {
        if (visited[nx, ny]) return;
        if (!IsWater(tiles[nx, ny].type)) return;
        visited[nx, ny] = true;
        stack.Push(nx * h + ny);
    }

    // The soft lowland biomes that read as a sandy/gentle coast when they meet the sea. Mountains, hills,
    // highlands, volcanoes, ice, rock and cold biomes are excluded — those make cliffs, snowy or rocky
    // shores, not beaches.
    static bool BeachEligible(TerrainType t)
    {
        switch (t)
        {
            case TerrainType.Plains:
            case TerrainType.Grassland:
            case TerrainType.Savanna:
            case TerrainType.Steppe:
            case TerrainType.Forest:
            case TerrainType.Jungle:
            case TerrainType.Swamp:
            case TerrainType.Desert:
            case TerrainType.Dunes:
            case TerrainType.Wasteland:
            case TerrainType.Badlands:
                return true;
            default:
                return false;
        }
    }

    // ---- The shared, resolution-independent sampler ----
    public static Sample SampleNormalized(CelestialBody body, float u, float v, NoiseParams p, int octaves)
    {
        // TWO HALVES, ONE SAMPLER (2026-12-10, terraforming lag). The GEOLOGY half — every noise field,
        // the plate hit, the hotspot — reads nothing terraforming moves; the CLIMATE half reads heat,
        // moisture, sea level, air and the biosphere, and is a few dozen float ops. Terraforming keeps
        // the geology half per world (TerraformField) and re-runs only the climate half, which is what
        // made a terraform step cost a fraction of a full regeneration. Every other caller runs both,
        // back to back, exactly as the single function did — the split moves no arithmetic.
        GeoSample g = SampleGeo(body, u, v, p, octaves);
        return SampleClimate(body, u, v, p, in g, null);
    }

    /// The climate-independent half of a sample: what the ground is shaped like and what the noise
    /// fields read there. Depends on the seed, the grid, the plates and hotspots, and on `p.scale`,
    /// `p.elevation` and `p.ridge` only — never on heat, moisture, sea level, air or life.
    public struct GeoSample
    {
        public float landHeight;    // finished ground height (Elevation slider and relief scale applied)
        public float moistNoise;    // the moisture field BEFORE p.moisture scales it
        public float ridge;         // RidgeFromRelief, p.ridge applied
        public float geothermal;    // GeothermalMap.Combine at this point
        public float heatNoise;     // the local-weather wobble
        public float fine;          // per-tile shade jitter
        public float remodelMask;   // NaN unless a remodel was running when this was sampled
    }

    /// Per-world climate figures the climate half would otherwise re-derive for every cell. Same
    /// functions, same inputs — so the same numbers — resolved once per (world, type) per pass.
    public sealed class ClimateMemo
    {
        struct Entry { public bool have; public float baseC, swingC, freezeC, boilC, internalC; }
        readonly Entry[] byType = new Entry[16];

        public void Reset() { System.Array.Clear(byType, 0, byType.Length); }

        internal void Get(CelestialBody body, NoiseParams p, CelestialBodyType classifyType,
                          out float baseC, out float swingC, out float freezeC, out float boilC, out float internalC)
        {
            int i = (int)classifyType;
            if (i < 0 || i >= byType.Length)
            {
                ClimateFigures(body, p, classifyType, out baseC, out swingC, out freezeC, out boilC, out internalC);
                return;
            }
            if (!byType[i].have)
            {
                ClimateFigures(body, p, classifyType, out byType[i].baseC, out byType[i].swingC,
                               out byType[i].freezeC, out byType[i].boilC, out byType[i].internalC);
                byType[i].have = true;
            }
            baseC = byType[i].baseC; swingC = byType[i].swingC; freezeC = byType[i].freezeC;
            boilC = byType[i].boilC; internalC = byType[i].internalC;
        }
    }

    // The five per-world figures, in one place so the memo and the unmemoised path cannot disagree.
    static void ClimateFigures(CelestialBody body, NoiseParams p, CelestialBodyType classifyType,
                               out float baseC, out float swingC, out float freezeC, out float boilC, out float internalC)
    {
        // The five-argument form, so a runaway-greenhouse world's deep sky (PlanetTemperature.
        // DeepGreenhouseC) bakes its map exactly as hard as the readout says it is.
        baseC = PlanetTemperature.BaseCelsius(p.heat, body.atmosphereThickness, classifyType,
                                              GeothermalMap.WorldIntensity(body), body.atmospheres);
        // The equator-to-pole swing is the world's own: wide under thin air, narrow under thick
        // (PlanetTemperature.LatitudeSwingC — the readout uses the same figure).
        swingC = PlanetTemperature.LatitudeSwingC(body.atmospheres);
        // THE LIQUID-WATER WINDOW IS THIS WORLD'S OWN, and it depends on its air: at one atmosphere water
        // runs 1°C to 100°C, at four it runs 0°C to 144°C (BiosphereRules).
        BiosphereRules.LiquidRange(body, out freezeC, out boilC);
        // Internal heat is a property of the WORLD, not of the tile, and InternalCelsius calls
        // GeothermalMap.WorldIntensity every time it is asked.
        internalC = PlanetTemperature.InternalCelsius(body);
    }

    // The base feature frequency and how many cells one feature spans — shared by both halves (the
    // remodel mask is re-derived in the climate half when the geology half was sampled before a
    // remodel began).
    static void BaseFrequency(CelestialBody body, NoiseParams p, out float freq, out float cellsPerPeriod)
    {
        freq = Mathf.Max(1f, body.continentFrequency) * p.scale;
        // Cells round the equator: the grid width on lat/long, four faces on a cube-sphere.
        int gridW = GridWalk.EquatorCells(MapMetrics.SurfW(body), MapMetrics.SurfH(body));
        freq = Mathf.Min(freq, gridW / (2f * MinBasePeriodCells));
        cellsPerPeriod = gridW / Mathf.Max(0.001f, freq * 2f);
    }

    static float RemodelMask(CelestialBody body, float u, float v, NoiseParams p)
    {
        float seed = body.terrainSeed;
        BaseFrequency(body, p, out float freq, out _);
        float fy = v * freq;
        return WrapU(u, freq * 2f, 0.6f, fy * 0.6f, seed + 211f, seed + 173f, 3);
    }

    public static GeoSample SampleGeo(CelestialBody body, float u, float v, NoiseParams p, int octaves)
    {
        float seed = body.terrainSeed;
        // NEVER FINER THAN THE GRID CAN DRAW. continentFrequency has a floor of 2.5, chosen for worlds
        // hundreds of cells across; on a fifteen-cell moon that is five base periods across the map,
        // three cells each, and every field built on it — elevation, moisture, the ridge texture — is
        // static rather than terrain: no two neighbouring tiles agree about anything, and the map is a
        // scatter of one-tile rock patches under a mesh of contour lines. Capping the frequency by the
        // world's own cell count keeps a base period at least MinBasePeriodCells wide, so a small moon
        // gets one or two real features instead of thirty imaginary ones. Bites only below ~0.5 mass;
        // an Earth-sized grid is already coarser than this cap at every scale roll.
        // How many cells one base feature spans here. The octave cap and the relief scale both read it.
        BaseFrequency(body, p, out float freq, out float cellsPerPeriod);

        // 2:1 map aspect -> stretch u so continents stay roughly square. The u term is folded into WrapU
        // (which needs the span, not the coordinate), so only the v term is precomputed here.
        float fy = v * freq;

        // Every longitude field goes through WrapU so the map JOINS: the value at u=1 is identical to the
        // value at u=0, by construction rather than by luck. Wrapped on a globe the two edges are the same
        // meridian, so anything sampled on a flat plane leaves a hard seam there — a continent chopped in
        // half, a coastline that stops dead, a climate band that jumps. See WrapU.
        // ============================================================================================
        // ELEVATION COMES FROM GEOLOGY. THE WORLD STARTS FLAT.
        //
        // This used to be one noise field: continents, mountains, basins and all, drawn straight out of
        // Perlin and then decorated with a tectonic uplift on top. That produced terrain that looked
        // plausible and meant nothing — mountains in the middle of plains, coastlines with no reason to
        // be where they were, and a world whose shape had no relationship to anything else about it.
        //
        // It is built in the order the request lays out, and each step only ever ADDS to a flat sheet:
        //
        //   1. FLAT. A world with no plates and no volcanism really is a featureless ball, and the only
        //      relief it gets is step 4's variation.
        //   2. CONTINENTS, FROM THE PLATES. A tectonic world's plates are its landmasses: each plate
        //      carries continental crust (which rides high) or oceanic crust (which sits low), so the
        //      shape of a continent IS the shape of a plate. This is the Voronoi/cell continent
        //      generation the request asks for, and it is the same partition the fault overlay draws.
        //   3. FAULTS FOLD IT. Two plates driving together have nowhere to put the crust but up; two
        //      pulling apart leave a trough between them. Volcanic hotspots pile a dome over their vent,
        //      the hottest cell being the highest — which is the whole of "if there are no continents,
        //      look to the geothermal hotspots".
        //   4. ...AND ONLY THEN, VARIATION. A gentle noise field so the ground is not glass. It is
        //      deliberately too small to make a mountain: mountains come from step 3 or they do not
        //      exist, which is the request's "I don't want mountains appearing from points that should
        //      be lower".
        //
        // WHY TERRAFORMING CANNOT MOVE ANY OF IT. Not one term here reads temperature, water level or
        // atmosphere. Those decide what the ground IS — sea, ice, magma, jungle — but the ground is
        // already the height it is by the time they are consulted. Heat a frozen world until its oceans
        // boil away and its mountains are still exactly where they were, standing over a dry basin.
        //
        // MEASURED (Node port of this pipeline; a neutral sea stands at 0.36 in these units, and the
        // Mountains threshold is ridge > 0.82):
        //
        //                                  land    lift   ridge
        //   dead world, noise floor       -0.050   0.000   0.62   submerged — an ocean basin
        //   dead world, noise ceiling      1.050   0.000   0.62   land, and NOT a mountain
        //   ...the same at Elevation 2     1.600   0.000   0.62   taller, and still not a mountain
        //   oceanic plate                  0.240  -0.260   0.62   submerged
        //   continental plate              0.760   0.260   0.67   dry land, and not a mountain
        //   continent + head-on fault      1.076   0.480   1.95   MOUNTAINS
        //   ...the same at Elevation 2     1.652   0.480   1.95   taller mountains, same classification
        //   oceanic plate + full rift     -0.076  -0.480   0.62   submerged — a trench
        //   volcanic vent, no plates       0.800   0.300   1.31   MOUNTAINS
        //
        // So water collects in ocean basins and rift valleys, continents stand clear of it, and the only
        // two things that produce a mountain are a collision and a vent. The highest ridge reachable
        // anywhere with NO geology at all, at any texture value and any Elevation setting, is 0.62 —
        // comfortably under every Mountains threshold in the file, by construction rather than by tuning.
        // ============================================================================================

        // ---- 2) THE PLATES, if this world has any ----
        // Sampled ONCE. This is the most expensive call in world generation and every later use of it
        // below reads this same hit.
        bool hasPlates = TectonicsMap.Active(body);
        TectonicsMap.Hit tec = default;
        if (hasPlates) tec = TectonicsMap.Sample(body, u, v);

        // HOW FAR GEOLOGY LIFTED THIS GROUND, kept apart from the finished height all the way through.
        //
        // This is the number `ridge` is computed from, and separating it is what makes "mountains come
        // from collisions and vents, never from noise" a structural guarantee rather than a matter of
        // keeping the noise small enough. See RidgeFromRelief.
        float geologyLift = 0f;

        if (hasPlates)
        {
            // CONTINENT OR OCEAN FLOOR. A per-plate property, so the boundary between a continent and an
            // ocean basin is a plate margin — which is exactly where a real continental shelf is.
            // Eased across the margin unless the plates collide there — see CrustAtSmoothed.
            geologyLift += TectonicsMap.CrustAtSmoothed(body, tec) * ContinentalRelief;

            // A convergent margin (convergence > 0) lifts the crust; a divergent one drops it. `belt`,
            // NOT `boundary`: the red line the Survey overlay draws is a one-to-three tile annotation,
            // while an orogenic belt is a wide ragged skirt either side of it, and reading the drawn
            // line here would confine every range to the width of its own map symbol.
            geologyLift += tec.belt * tec.convergence * TectonicUpliftGain;
        }

        // ---- 3) VOLCANIC HOTSPOTS pile a dome over their vent ----
        // Read from the HOTSPOT field specifically rather than from the finished Geothermal Index: on a
        // plate world the index is mostly the fault field, and the faults have already had their say two
        // lines up. Adding the index whole would count a convergent margin's uplift twice and, worse,
        // would raise the ground along a RIFT — where the same index is high and the land should be
        // dropping into a trough.
        //
        // Squared, so the highest ground is the 97%+ vent itself and the skirt falls away fast. That is
        // the request's "the highest geothermal index grids being the highest in elevation", and it is
        // what makes a hotspot world read as a scatter of individual cones rather than as a plateau.
        float hotspot = GeothermalMap.HotspotAt(body, u, v);
        if (hotspot > 0f) geologyLift += hotspot * hotspot * HotspotUpliftGain;

        // The ground, so far: everything geology did to it, and nothing else.
        float landHeight = 0.5f + geologyLift;

        // ---- 4) ...AND ONLY NOW, SOME VARIATION ----
        // A world with neither plates nor plumes gets a LARGER share of this, and that is not a fudge:
        // without it such a world is a perfect sphere, every tile at exactly the same height, and adding
        // any water at all floods the entire surface in one step rather than filling its low ground.
        // Basins have to come from somewhere, and on a dead world the only thing left to draw them with
        // is noise. It is still far too small to raise a mountain (see RidgeFromRelief).
        // CAPPED AT THE GRID'S OWN RESOLUTION — see MinVariationPeriodCells. An octave whose period is
        // under a cell cannot draw a hill; it can only make two neighbouring tiles disagree.
        float rawElev = WrapU(u, freq * 2f, 1f, fy, seed, seed * 1.3f, VariationOctaves(cellsPerPeriod, octaves));
        float variationGain = hasPlates ? VariationGain : DeadWorldVariationGain;
        landHeight += (rawElev - 0.5f) * 2f * variationGain;

        // ---- THE ELEVATION SLIDER: accentuate what is already there ----
        //
        // Scaling the DEVIATION from the mid-line is the whole trick, and it is what the request is
        // asking for when it says the slider should "just accentuate the already existing hills and low
        // points into higher and lower points". High ground goes higher, low ground goes lower, and
        // ground at the mid-line does not move at all — so turning it up cannot make a mountain appear
        // in the middle of a plain or in the middle of an ocean, because there was nothing there to
        // accentuate. Turning it down flattens the world toward the sheet it started as.
        //
        // NOT clamped. At high settings this spans roughly -0.5..1.5, and that headroom is the point:
        // clamping here would pin every peak to exactly 1 and every basin to exactly 0, turning both
        // ends of the world into flat plateaus at precisely the setting chosen to get dramatic terrain.
        //
        // ...AND SCALED DOWN ON A SMALL WORLD. A moon a few hundred kilometres across does not carry a
        // continent's worth of relief; see FullReliefPeriodCells. Applied here, with the slider, so it
        // scales the deviation from the mid-line exactly as the slider does and a flat sheet stays flat.
        landHeight = 0.5f + (landHeight - 0.5f) * p.elevation * ReliefScale(cellsPerPeriod);

        // WHERE THE SEA STANDS, in the same units as landHeight. The classifiers get the ground's REAL
        // height and this line separately, and only their WATER tests add it — so raising the Water Level
        // floods the lowest ground first and leaves every land threshold (hills, highlands, mountains,
        // badlands, salt flats) exactly where it was.
        //
        // This used to subtract the sea from the elevation field before classifying, which moved the
        // land thresholds too: filling a world's oceans quietly demoted its mountains to highlands and
        // its highlands to plains, and draining it promoted plains into mountains. The terrain appeared
        // to change shape as the water moved, when the only thing that should change is how much of it
        // is under water.
        // The moisture FIELD; p.moisture scales it in the climate half. The sea's height (SeaShift) is
        // climate and is resolved there too.
        float moistNoise = WrapU(u, freq * 2f,        1.3f, fy * 1.3f, seed + 31f, seed + 17f,  octaves);

        // ============================================================================================
        // RIDGE IS DERIVED FROM THE GROUND NOW, not rolled beside it
        //
        // `ridge` is the field every classifier tests to decide Mountains, Canyon, Badlands, Cracked
        // Ground — "is this ground BROKEN". It used to be its own independent noise field, which is
        // precisely why mountains turned up in places that made no sense: the field peaked wherever it
        // felt like, including over flat plains and over the sea floor, and the classifier dutifully put
        // a mountain range there.
        //
        // Broken ground is a CONSEQUENCE of the ground having been pushed up. So it is computed from the
        // height the geology just produced, plus the two things that do the pushing — a convergent
        // margin and a volcanic vent — plus a small noise term for texture, so a range has peaks and
        // saddles along its length instead of reading as an extruded wall.
        //
        // `p.ridge` survives as a multiplier because it is in the save format and in every world's
        // natural params, but nothing rolls it away from 1 any more and the Ruggedness slider that used
        // to drive it is gone: an axis that moves mountains around independently of the ground they
        // stand on is the exact thing this rework exists to remove.
        // `geologyLift`, NOT the finished height — see RidgeFromRelief. Neither the variation pass nor
        // the Elevation slider is in it, so neither can make a mountain.
        //
        // `tec` is already the zeroed default on a world with no plates, so it is passed as-is: a
        // conditional here would only restate that, and an `in` parameter fed by a ternary allocates a
        // temporary to do it.
        float ridgeTexture = WrapU(u, freq * 2f, 2.2f, fy * 2.2f, seed + 91f, seed + 53f, octaves);
        float ridge = RidgeFromRelief(geologyLift, tec, hotspot, ridgeTexture, p.ridge);

        // THE FINISHED GEOTHERMAL INDEX at this point — the same 0..1 the Survey overlay paints and the
        // earthquakes shake. Assembled from the two halves already in hand (the plate sample and the
        // hotspot field) rather than re-derived: this runs once per cell of every world in the galaxy,
        // and re-deriving the hotspot field would cost six more Perlin lookups on each of them.
        // Used below to decide where a volcano actually stands.
        float geothermal = GeothermalMap.Combine(body, tec, hotspot);

        float heatNoise = WrapU(u, freq * 2f,        0.9f, fy * 0.9f, seed + 11f, seed + 7f,   2);

        // Wrapped too. This is the highest-frequency field, so an unwrapped one shows as a thin line of
        // mismatched per-tile detail down the join even when the continents themselves line up.
        float fine = WrapU(u, freq * 2f, 6f, fy * 6f, seed, seed, 1);

        // The remodel mask is geology too (position + seed), but only worth sampling while a remodel is
        // under way; NaN tells the climate half to derive it itself.
        float remodelMask = body.remodelToType >= 0
            ? WrapU(u, freq * 2f, 0.6f, fy * 0.6f, seed + 211f, seed + 173f, 3)
            : float.NaN;

        return new GeoSample
        {
            landHeight = landHeight, moistNoise = moistNoise, ridge = ridge, geothermal = geothermal,
            heatNoise = heatNoise, fine = fine, remodelMask = remodelMask
        };
    }

    /// The climate half: everything heat, water, air and life decide, on top of a GeoSample. `memo` may
    /// be null (every figure re-derived per call, as SampleNormalized always did).
    public static Sample SampleClimate(CelestialBody body, float u, float v, NoiseParams p, in GeoSample g,
                                       ClimateMemo memo)
    {
        float landHeight = g.landHeight;
        float ridge = g.ridge;
        float geothermal = g.geothermal;
        float heatNoise = g.heatNoise;
        float seaShift = SeaShift(p.SeaLevelOrNeutral);
        float moisture = g.moistNoise * p.moisture;
        float lat = Mathf.Abs(v - 0.5f) * 2f;                 // 0 equator, 1 pole

        // ============================================================================================
        // ELEVATION MOVES THE TEMPERATURE, IN BOTH DIRECTIONS
        //
        // This used to be `max(0, landHeight - 0.6)` — cooling for high ground, and nothing at all for
        // low ground. Half of the effect was missing, and it is the half that makes a volcanic world
        // interesting: "higher elevation will have cooler temperatures, and lower elevations will have
        // higher temperatures", so a molten world's magma collects in its valleys and runs between its
        // highlands as rivers rather than covering its entire equator in a sheet.
        //
        // Measured from the MID-LINE, so it is symmetric by construction and a world at rest (every tile
        // at 0.5) gets no shift anywhere. Read off landHeight, not off the sea-relative figure: altitude
        // cooling is about how high the GROUND is, not how deep the water over it is, and using the
        // sea-relative value would make every world colder as it flooded.
        float altDelta = landHeight - 0.5f;                   // + high (cooler), - low (warmer)

        // THE FLAT LATITUDE BAND BUG.
        //
        // This used to be `Clamp01(((1-lat)*0.75 + heatNoise*0.45) * p.heat - altCool*0.55)`, and the
        // bracket peaks at 0.75 + 0.45 = 1.20 at the equator. Multiply by any p.heat >= 1 and the result
        // passes 1 well before the equator, so Clamp01 pinned an entire latitude band to exactly 1.0 —
        // noise, altitude and all. Inside that band every tile got an identical temperature, so the
        // classifier returned one terrain for the whole strip: a perfectly rectangular horizontal bar
        // across the map, with hard straight edges at the latitudes where the expression crossed 1.
        //
        // The fix is to make saturation impossible rather than to tune around it. The latitude+noise term
        // is normalised to 0..1 BY CONSTRUCTION, and heat is applied as a power curve instead of a
        // multiplier. A power curve is strictly monotonic on 0..1: it warms or cools the whole world and
        // maps the endpoints to themselves, but it can never map two different inputs to the same output,
        // so a flat band cannot form at any heat setting.
        const float LatWeight = 0.75f;
        const float NoiseWeight = 0.45f;
        float band = ((1f - lat) * LatWeight + heatNoise * NoiseWeight) / (LatWeight + NoiseWeight);
        // A tidally locked world's hot face and frozen face (PlanetTemperature.TidalOffsetC), applied to
        // the classifier's temperature here and to the °C figure below, so the biomes and the readout
        // agree. Zero on every world that turns.
        float tidalC = PlanetTemperature.TidalOffsetC(body, u, v);
        // THE NIGHT SIDE ONLY FREEZES IF IT GETS COLD. On a furnace world a 170 °C drop still leaves the
        // night at 130 °C, and pulling the classifier's temperature to zero there drew snow on ground the
        // readout calls boiling. So the cooling is scaled by how cold the night actually ends up (from the
        // world's own starlight temperature): full by -40 °C, nothing while it stays above 40 °C.
        if (tidalC < 0f)
        {
            float worldC = 288.15f * Mathf.Sqrt(Mathf.Max(0.01f, p.heat)) - 273.15f;
            tidalC *= Mathf.Clamp01((40f - (worldC + tidalC)) / 80f);
        }
        // Symmetric in altitude, matching the °C reading below — high ground colder, low ground warmer.
        band = Mathf.Clamp01(band - altDelta * 0.55f + tidalC * TidalBandPerC);
        // The °C figure takes the FULL offset: the scaling above is about which biome a warm night is,
        // not about how warm it is.
        float tidalFullC = PlanetTemperature.TidalOffsetC(body, u, v);

        // heat > 1 -> exponent < 1 -> curve bends up (warmer); heat < 1 -> exponent > 1 -> cooler.
        float heatExp = Mathf.Clamp(1f / Mathf.Max(0.05f, p.heat), 0.2f, 5f);
        float temperature = Mathf.Pow(band, heatExp);

        float fine = g.fine;

        // A directed Planetary Remodelling project spreads a NEW world type across the old one. Tiles
        // whose low-frequency mask value has been overtaken by the transition progress (body.remodelT,
        // 0..1) are classified as the target type, so the new world grows as smooth, contiguous regions —
        // lava creeping across a jungle — rather than the whole planet snapping over at completion. The
        // mask is a stable function of position + seed, so the transition is deterministic and identical
        // at any resolution (grid and globe agree), and survives save/load.
        CelestialBodyType classifyType = body.type;
        if (body.remodelToType >= 0 && body.remodelT > 0.001f && body.remodelToType != (int)body.type)
        {
            float mask = float.IsNaN(g.remodelMask) ? RemodelMask(body, u, v, p) : g.remodelMask;
            if (mask < body.remodelT) classifyType = (CelestialBodyType)body.remodelToType;
        }

        // A world with no active biosphere (CelestialBody.biosphereActive — see BiosphereRules) has no
        // plant cover regardless of how wet its moisture noise field rolled. Clamped HERE, before both the
        // classifier and the exposed Sample, so the rendered tile and the moisture value SurfaceIndex's
        // Fertile/Solar overlays read never disagree with each other. Only Terran-classified (RockyPlanet)
        // worlds care about this — GasGiant's cloud bands and Ice's crystal fields use moisture for
        // reasons that have nothing to do with plant life, so they're deliberately left untouched.
        if (classifyType == CelestialBodyType.RockyPlanet && !body.biosphereActive)
            moisture = Mathf.Min(moisture, 0.1f);

        // `body.biosphereActive` is threaded in because CORAL IS ALIVE. A reef on a sterile world is the
        // same category error as a forest on one — it was being drawn purely from "shallow and warm",
        // so a dead ocean world grew coral shallows with nothing in the galaxy to have built them.
        TerrainType t = Classify(classifyType, landHeight, seaShift, moisture, temperature, ridge, lat,
                                 body.biosphereActive, body, u, v);

        // ============================================================================================
        // A VOLCANO IS WHERE THE GEOTHERMAL INDEX SAYS IT IS
        //
        // The request draws the line precisely: "if there are Geothermal hotspots that would generate a
        // volcano". So the vent is not a separate roll on top of the terrain — it is the same field the
        // overlay paints, read at its own threshold. Whatever the map shows above GeothermalMap's
        // VolcanoIndex has a cone standing on it, on a fault margin and on a plate-less hotspot world
        // alike. The threshold itself lives there and has since moved 97% -> 95%; this reads it rather
        // than restating it, so the two cannot drift.
        //
        // Not on a gas giant (no surface) and not under water (a submarine vent is not a mountain the
        // player can see or build on). Everything else is fair game, including an ice world — Enceladus
        // is a real place, and a cryovolcano on a frozen world is exactly the kind of thing the
        // geothermal survey exists to find.
        if (geothermal >= GeothermalMap.VolcanoIndex &&
            classifyType != CelestialBodyType.GasGiant && !IsWater(t))
            t = TerrainType.Volcano;

        // CLIMATE COHERENCE. The classifier's `temperature` is latitude-dominated (equator warm, poles cold)
        // and only lightly scaled by the world's heat, so on its own a globally FRIGID world could still show
        // a liquid equatorial sea, and a globally SCORCHING one could still grow jungle. Re-judge the water
        // and vegetation tiles against the tile's ACTUAL temperature in °C — the very figure PlanetTemperature
        // shows the player — so the two always agree: a −70°C world's seas read as ice, and a 100°C world
        // grows no rainforest. Computed from the SAME heat/atmosphere/type/internal-heat the readout uses,
        // plus the standard ±15°C equator→pole swing and a small local-weather wobble from the heat noise.
        // The five-argument form, so a runaway-greenhouse world's deep sky (PlanetTemperature.
        // DeepGreenhouseC) bakes its map exactly as hard as the readout says it is.
        // baseC is the WORLD average before the equator/pole swing; swingC the world's own equator-to-pole
        // swing; freezeC/boilC its liquid-water window (pressure-dependent, BiosphereRules); internalC its
        // internal heat. All five are per-world figures — see ClimateFigures — so a memo resolves them once
        // per pass instead of once per cell. Same functions, same inputs, same numbers.
        float baseC, swingC, freezeC, boilC, internalC;
        if (memo != null) memo.Get(body, p, classifyType, out baseC, out swingC, out freezeC, out boilC, out internalC);
        else ClimateFigures(body, p, classifyType, out baseC, out swingC, out freezeC, out boilC, out internalC);
        float tileC = baseC + Mathf.Lerp(swingC, -swingC, lat) + (heatNoise - 0.5f) * 12f - altDelta * AltitudeLapseC
                    + tidalFullC;
        t = ClimateCoherence(t, tileC, freezeC, boilC, baseC, internalC);

        // ============================================================================================
        // CRYOVOLCANOES — a frozen world's vents (2026-10-09)
        //
        // The Geothermal Index is subsurface PRESSURE, and pressure under an ice shell vents water and
        // volatiles, not lava. So on a frozen world (an ice planet, or any world whose average sits under
        // its own freezing point) a plume reaching CryoVolcanoIndex is a cryovolcano instead of a
        // volcano. It reads the pressure field only — never temperature — which is the request's
        // "a new Volcano type that does not rely on heat". Applied AFTER climate coherence so nothing
        // there can turn it back into ice or magma.
        bool frozenWorld = classifyType == CelestialBodyType.IcePlanet || baseC < freezeC;
        if (frozenWorld && geothermal >= GeothermalMap.CryoVolcanoIndex &&
            classifyType != CelestialBodyType.GasGiant && !IsWater(t))
            t = TerrainType.CryoVolcano;

        // ============================================================================================
        // WHAT IS UNDERNEATH — water and ice as MODIFIERS rather than as the biome
        //
        // Asked by running the very same classifier a second time against a DRAINED, THAWED reading of
        // this tile: the sea pushed below the deepest basin and the temperature lifted just past
        // freezing. Everything else — the elevation, the ridge, the moisture, the latitude — is the tile's
        // own, so what comes back is literally "what this ground is, with the water and the ice taken
        // away". That is the request's point exactly: the terrain an ocean swallowed did not stop
        // existing, and draining the ocean would uncover it unchanged.
        //
        // A SECOND CLASSIFIER CALL, NOT A SECOND SAMPLE. Every expensive input — the noise fields, the
        // plate hit — is already in hand; this is a few dozen float comparisons. Re-deriving the fields
        // would have doubled the cost of the hottest function in world generation.
        //
        // Skipped entirely when the tile is neither flooded nor frozen, which is most of them.
        // ============================================================================================
        // MOLTEN ROCK — a furnace world's pooled lava, as a MODIFIER (2026-12-10)
        //
        // "Maybe add Molten Rock as a modifier for extreme hot worlds." The same kind of thing as a sea:
        // something lying ON the ground rather than being it, so the tile reads "Molten Rock over Lava
        // Rock" and cooling the world uncovers that rock again — tile by tile, the lowest and hottest
        // last. Only on a world whose average is past MoltenWorldMinC, only where the tile itself is past
        // MoltenTileMinC, and only on ground where melt would collect: a basin below the mid-line, or
        // ground over a strong geothermal field. MagmaField (the ground itself liquid, 800 °C+ with
        // internal heat) and the vents are left as they are; this is the stage before and around them.
        TerrainType groundUnder = t;
        if (MoltenHere(classifyType, t, baseC, tileC, altDelta, geothermal))
        {
            groundUnder = t;                      // the rock the melt is lying on
            t = TerrainType.MoltenRock;
        }
        else if (IsCover(t))
        {
            groundUnder = Classify(classifyType, landHeight, SeaShiftDry, moisture,
                                   Mathf.Max(temperature, ThawedTemperature), ridge, lat,
                                   body.biosphereActive, body, u, v);
            // A drained, thawed world should never classify back to water — but the Ice classifier can
            // still return a Lake from its moisture test, and a bare rock is a better answer than a
            // recursion. Guarded rather than trusted.
            if (IsCover(groundUnder)) groundUnder = TerrainType.Barren;
        }

        // WHAT A BEACH WOULD BE IF IT WERE NOT A BEACH (2026-12-10). The beach band is an elevation band
        // (Terran: 0.36..0.40 above the sea line; an ocean world's low island shore), so on gentle ground
        // it runs several tiles inland. ApplyWaterAndShores keeps only the strip touching the water and
        // turns the rest back into this — the climate biome the same tile would otherwise have read as,
        // through the same climate coherence. Only Terran and the ocean world ever return Beach.
        TerrainType inlandType = t;
        if (t == TerrainType.Beach)
            inlandType = classifyType == CelestialBodyType.OceanPlanet
                ? TerrainType.Island
                : ClimateCoherence(TerranGround(landHeight, seaShift, moisture, temperature, ridge),
                                   tileC, freezeC, boilC, baseC, internalC);

        return new Sample
        {
            ground = groundUnder,
            inland = inlandType,
            // landHeight, not the sea-relative figure: callers asking a tile's elevation want the
            // ground's real height, which does not change when the tide comes in.
            // Clamped only HERE, on the way out: Sample.elevation is documented 0..1 and SurfaceIndex
            // and the overlays rely on that, while the generator above needs the unclamped range.
            terrain = t, shade = fine, elevation = Mathf.Clamp01(landHeight), water = IsWater(t),
            temperature = temperature, moisture = Mathf.Clamp01(moisture),
            ridge = Mathf.Clamp01(ridge), latitude = lat
        };
    }

    // ============================================================================================
    // HOW BROKEN IS THIS GROUND — derived from how it got here
    //
    // `ridge` is what every classifier thresholds to decide Mountains / Canyon / Badlands / Cracked
    // Ground. It was an independent noise field, and that is the single line that produced the terrain
    // the rework exists to replace: the field peaked wherever it liked, including over flat plains and
    // over the sea floor, and the classifier put a mountain range there because that is what it was
    // told. Ranges "followed the fault lines" only in the sense that the roughness did — the contours
    // themselves were pure noise.
    //
    // Broken ground is a consequence of the ground having been PUSHED, so this reads the three things
    // that push it — and it reads the GEOLOGY LIFT, not the finished height:
    //
    //   LIFT        — how far plates and plumes raised this ground above the mean. Steepness is what
    //                 breaks rock, and this is the only part of a tile's height that came from a force.
    //                 Ground the geology did not raise contributes nothing, so a basin is never rugged.
    //   COLLISION   — a convergent margin does both things at once: it lifts the crust AND shatters it,
    //                 which is why a range comes out as high ground that is also rough. A RIFT is not
    //                 included: it drops the land and thins it, and what it makes is a valley.
    //   A VENT      — a volcano is broken ground by definition.
    //
    // WHY THE LIFT AND NOT THE HEIGHT. Reading total height couples ruggedness to two things that have
    // nothing to do with force: the variation noise and the Elevation slider. Measured (Node port), that
    // coupling put ridge at 1.17 on a plate-less, volcano-less world with the slider at 1.5 and 1.56 at
    // 2 — over the 0.82 Mountains threshold — so a geologically dead world grew a mountain range out of
    // pure noise, which is precisely the artefact this rework exists to remove.
    //
    // Reading the lift makes it structural instead of a matter of keeping the noise small: `geologyLift`
    // is zero on a dead world at every noise value and every slider setting, so no mountain is reachable
    // there by any route. That is what freed the variation pass to be big enough to carve real ocean
    // basins (see VariationGain) without the two trading off against each other.
    //
    // TEXTURE DOES TWO JOBS. It modulates the geological terms by ±18%, so a range has peaks and saddles
    // along its length instead of reading as an extruded wall — and it supplies a small floor of its own
    // so that a world with no geology still has canyons and badlands rather than being glass. That floor
    // is capped BELOW the Mountains threshold by construction, and combined with `Max` rather than added,
    // so it can never push geological ground over a line it would not have crossed anyway.
    static float RidgeFromRelief(float geologyLift, in TectonicsMap.Hit tec, float hotspot,
                                 float texture, float ridgeScale)
    {
        float t = Mathf.Clamp01(texture);

        float lift = Mathf.Max(0f, geologyLift) * 2.2f;
        float collision = Mathf.Max(0f, tec.belt * tec.convergence) * TectonicRidgeGain;
        float vent = hotspot * 0.45f;

        float shaped = (lift + collision + vent) * (0.82f + 0.36f * t);

        // The noise floor: broken, weathered ground anywhere, but never a range. 0.62 sits under every
        // classifier's Mountains test (0.82 on Terran/Barren, 0.85 on Airless) with room to spare, while
        // still clearing Barren's Badlands cut at 0.5 — so a dead world reads as varied rock rather than
        // as one flat biome, which is what it looked like when ridge was geology-only.
        //
        // ...AND THE CEILING IS APPLIED AFTER `ridgeScale`, WHICH IS THE WHOLE POINT.
        //
        // `Max(shaped, rough) * ridgeScale` scaled the noise floor along with the geology, so the
        // guarantee this function advertises — "no mountain is reachable on a dead world by any route" —
        // held only while ridgeScale stayed at or below 1.32. Nothing rolls it away from 1 any more, so
        // that reads safe, and for a newly generated world it is.
        //
        // It is not safe on a LOADED one. `ridge` is in the save format, TerrainVariance used to roll it
        // as a per-world "ruggedness" reaching about 1.5, and GameStateSerializer faithfully restores
        // whatever the file says. At 1.5 the floor comes back as 0.93, over every Mountains threshold in
        // the file — so every geologically dead world in every pre-rework save grew mountain ranges out
        // of pure noise the moment it was loaded. The exact artefact this rework exists to remove,
        // reintroduced silently, on precisely the worlds nobody would think to re-examine.
        //
        // Scaling first and capping second keeps both halves honest: a project that genuinely flattens a
        // world (ridgeScale below 1) still calms the background rock, and no value above 1 can push the
        // noise past a ceiling whose name says it is one.
        float rough = Mathf.Min(t * NoiseRoughnessMax * ridgeScale, NoiseRoughnessMax);

        return Mathf.Clamp(Mathf.Max(shaped * ridgeScale, rough), 0f, 2f);
    }

    /// The most `ridge` the texture noise may reach on its own. Deliberately below every Mountains
    /// threshold in this file: a world with no plates and no volcanism has canyons and badlands, and does
    /// not have mountain ranges, however the noise falls.
    const float NoiseRoughnessMax = 0.62f;

    /// The temperature the "what is underneath" pass thaws a tile to — just past the classifiers' shared
    /// 0.22 freezing line, and no further. Lifting it higher would not reveal more ground, it would
    /// reveal a WARMER world's ground: a tundra would come back as jungle, which is a different claim
    /// than the one being made.
    const float ThawedTemperature = 0.32f;

    /// Is this terrain a COVER over ground rather than ground itself? Water, sea ice, snow and glacier —
    /// the things the request calls modifiers. Everything under one of these has a real biome beneath it
    /// (Sample.ground), and removing the cover would uncover exactly that.
    ///
    /// Snow and Glacier are here and Ice is not, deliberately: `Ice` is used by the Ice-world classifier
    /// for the bulk ice SHEET, which is kilometres thick and is, for every purpose the game has, the
    /// ground. Snow lies on top of something.
    public static bool IsCover(TerrainType t)
    {
        switch (t)
        {
            case TerrainType.Snow:
            case TerrainType.Glacier:
            // Molten rock lies on the ground the same way a sea does (2026-12-10) — cool the world and
            // the rock under it is still there.
            case TerrainType.MoltenRock:
                return true;
            default:
                return IsWater(t);
        }
    }

    /// World average (°C) a world must pass before any of its ground can carry molten rock.
    public const float MoltenWorldMinC = 450f;
    /// Tile temperature (°C) at which melt stays liquid on the surface.
    public const float MoltenTileMinC = 520f;
    /// How far below the mid-line (landHeight units) ground has to sit to count as a basin melt pools in.
    public const float MoltenBasinDepth = 0.04f;
    /// Geothermal Index over which ground is hot enough from below to carry melt at any height.
    public const float MoltenVentIndex = 0.6f;

    /// Does molten rock lie on this tile? See the MOLTEN ROCK block in SampleClimate.
    static bool MoltenHere(CelestialBodyType classifyType, TerrainType t, float worldC, float tileC,
                           float altDelta, float geothermal)
    {
        if (worldC < MoltenWorldMinC || tileC < MoltenTileMinC) return false;
        if (classifyType == CelestialBodyType.GasGiant) return false;
        if (IsCover(t)) return false;
        switch (t)
        {
            case TerrainType.MagmaField:     // already liquid ground
            case TerrainType.Volcano:
            case TerrainType.CryoVolcano:
            case TerrainType.Mountains:      // melt runs off a range, it does not sit on it
            case TerrainType.GasClouds:
            case TerrainType.Storm:
                return false;
        }
        return altDelta <= -MoltenBasinDepth || geothermal >= MoltenVentIndex;
    }

    // ============================================================================================
    // ELEVATION AS A READABLE BAND
    //
    // "I don't want Highlands or Hills etc to be considered biomes, as these are more so elevation
    // levels. We can go a step further and really show elevation levels by putting an elevation number in
    // the mouse window information when hovering over a grid. So you could see information such as
    // 'Mountain, [elevation], [Temperature]'."
    //
    // So the words survive — a player still wants to be told they are looking at highlands — but as a
    // second, independent fact about a tile rather than as the tile's identity. A grassland at 0.79 is
    // grassland AND highland; under the old scheme it stopped being grassland at 0.74.
    //
    // The bands are read against the SEA, not against the raw field, so they mean what a person means by
    // them: "lowland" is ground barely above the water, not ground below some absolute number that has
    // nothing to do with where the water on this particular world happens to stand.
    // ============================================================================================
    public static string ElevationBand(float landHeight, float waterLevel)
    {
        // Under the water is submerged whatever the datum says — but on a dry world the datum sits ABOVE
        // the (notional) waterline (see DatumShift), and ground between the two is dry land below zero:
        // a basin, which is a real thing on a real dry world and not a sea.
        if (landHeight < 0.36f + SeaShift(waterLevel)) return "submerged";
        float above = landHeight - (0.36f + DatumShift(waterLevel));   // the zero the metres use
        if (above < 0f) return "basin";
        if (above < 0.06f) return waterLevel < DryDatumWaterLevel ? "lowland" : "coastal";
        if (above < 0.16f) return "lowland";
        if (above < 0.28f) return "plains";
        if (above < 0.40f) return "uplands";
        if (above < AlpineAbove) return "highland";
        return "alpine";
    }

    // ============================================================================================
    // PAST A CERTAIN HEIGHT, GROUND IS SIMPLY MOUNTAIN
    //
    // "Biomes must not denote elevation... Past a certain elevation it should simply be mountain
    // terrain. A biome says what ground IS; how high it is, is a separate fact."
    //
    // The screenshot behind that request is a geothermal vent ringed by concentric bands — Metallic
    // Crust, then Badlands, then Canyon — which is an altitude ramp wearing three biome names. Two
    // things produce it and both are fixed here:
    //
    //   1. The RAMP HAD NO TOP. Every classifier's highest ground fell through to whatever material
    //      band it happened to clear, so the ring kept climbing through types instead of arriving
    //      somewhere. It arrives at Mountains now, on every solid world.
    //   2. METALLIC CRUST WAS AN ALTITUDE BAND, in Barren and Airless alike — `elev > 0.55` and
    //      `elev > 0.7`, nothing else. Exposed metal-rich rock is a statement about what the ground is
    //      MADE OF, and what exposes it is the crust being broken open, so it reads `ridge` now like
    //      every other bare-rock type in this file.
    //
    // THE LINE IS THE ONE THE READOUT ALREADY PRINTS. `AlpineAbove` is both the top band in
    // ElevationBand and the mountain cut here, so a tile that reports "alpine" in the hover panel is
    // drawn as mountain on the map. One number, so the picture and the words cannot disagree — which is
    // the whole complaint the elevation-band work was opened to fix, restated one level up.
    //
    // Sea-relative, like every other threshold that has to move when the water does: drain a world and
    // its exposed seabed must not be promoted to alpine because the shoreline left.
    //
    // NOT a reintroduction of Highlands and Hills. Those were BANDS — every tile over 0.66 stopped
    // being forest or grassland and became one undifferentiated brown. This is a CEILING, ~6,200 m above
    // the waterline (MetresPerElevationUnit), and above it bare rock genuinely is the terrain whatever
    // the climate says. Everything below it still falls through to its own climate and material tests.
    // ============================================================================================

    /// How far above the waterline ground stops being any kind of ground and is simply mountain.
    public const float AlpineAbove = 0.52f;

    /// How far the classifier's 0..1 temperature moves per °C of tidal offset. The whole equator-to-pole
    /// swing is ±15 °C in the readout but most of the 0..1 range here, so this is deliberately gentler
    /// than that ratio: 160 °C of night cold is a full step from temperate to frozen, not past it.
    const float TidalBandPerC = 1f / 160f;

    /// That height in raw landHeight units, for a classifier holding this world's sea shift.
    ///
    /// MEASURED FROM THE DATUM, NOT THE WATERLINE. "Stop covering planets with Mountain grid types...
    /// some worlds are almost all mountain but have some salt flats." That was this line. It added the
    /// SEA shift, and on a dry world the sea is deliberately parked far below the deepest basin
    /// (SeaShiftDry, so "no water" really means none) — which dragged the alpine ceiling down with it, to
    /// UNDER the ground. At a water level near zero the ceiling sat at -0.22 against ground around 0.5,
    /// so every tile on an airless moon, an asteroid or a dry inner world was "alpine" and only the
    /// basins the earlier tests caught (salt flats, craters) survived. The elevation READOUT was moved
    /// onto DatumShift for exactly this reason long ago; the classifier never was, so the map drew
    /// mountains over ground the hover panel was calling plains.
    ///
    /// Max with the dry datum is DatumShift itself (SeaShift only rises with water), so a world with a
    /// real sea is unchanged and a dry one measures its peaks from where its zero metres actually is.
    /// It also fixes the ground UNDER water and ice, which is classified with SeaShiftDry and so came out
    /// as mountain on every world — the "Ocean over Mountains" readout.
    static float MountainHeight(float sea) => 0.36f + Mathf.Max(sea, SeaShift(DryDatumWaterLevel)) + AlpineAbove;

    /// The band for a body's tile, from its own water level. The form nearly every caller wants.
    public static string ElevationBand(CelestialBody b, float landHeight)
        => ElevationBand(landHeight, b == null ? 0.5f : b.terrainParams.SeaLevelOrNeutral);

    /// Elevation as a NUMBER for the readout: metres above (or below) this world's waterline.
    ///
    /// The internal field is a 0..1-ish abstraction and always was; multiplying it by a height gives the
    /// player something they can compare against a number they already have a feel for. 12,000 m of span
    /// puts a typical continental plateau around 2,000 m and a fully-accentuated peak near 10,000 —
    /// Earth's own range, near enough, which is the only calibration this needs.
    public const float MetresPerElevationUnit = 12000f;

    public static float ElevationMetres(float landHeight, float waterLevel)
        => (landHeight - (0.36f + DatumShift(waterLevel))) * MetresPerElevationUnit;

    public static float ElevationMetres(CelestialBody b, float landHeight)
        => ElevationMetres(landHeight, b == null ? 0.5f : b.terrainParams.SeaLevelOrNeutral);

    // ============================================================================================
    // CONTOURS — the topographic read that replaces biomes-as-elevation
    //
    // "Black contour lines every 500 m. A thin black border separating each elevation band — 0, +/-500,
    // +/-1000, +/-1500, ... in both directions, giving the planet map a topographic read. This is what
    // replaces biomes-as-elevation."
    //
    // The two halves of that request are one idea. Taking altitude OUT of the biome names (see
    // MountainHeight) removes the only way the old map showed relief at all — a forest at 200 m and a
    // forest at 4,000 m became the same green — so something has to put the relief back, and a contour
    // is the honest way to draw it: it says how high the ground is WITHOUT claiming anything about what
    // grows there. One tile, two independent facts, drawn as two independent things.
    //
    // BOTH DIRECTIONS, so the sea floor is contoured too. A drowned basin has shape, terraforming can
    // raise it out of the water, and a map that goes flat black below the waterline hides exactly the
    // ground the player is deciding whether to drain.
    //
    // The band index is what gets compared, not the metres: two tiles are on opposite sides of a contour
    // when their band indices differ. Floor rather than round, so the zero line falls ON the waterline
    // (band 0 is 0..500 m, band -1 is -500..0) rather than 250 m up it.
    // ============================================================================================

    /// Metres between contour lines on the planet map.
    public const float ContourInterval = 500f;

    /// Which 500 m band this height sits in. Adjacent tiles with different answers have a line between.
    public static int ContourBand(float landHeight, float waterLevel)
        => Mathf.FloorToInt(ElevationMetres(landHeight, waterLevel) / ContourInterval);

    public static int ContourBand(CelestialBody b, float landHeight)
        => ContourBand(landHeight, b == null ? 0.5f : b.terrainParams.SeaLevelOrNeutral);

    public static bool IsWater(TerrainType t)
    {
        switch (t)
        {
            case TerrainType.Ocean:
            case TerrainType.Lake:
            case TerrainType.River:
            case TerrainType.Reef:
            case TerrainType.FrozenSea:
                return true;
            default:
                return false;
        }
    }

    // ---- Climate coherence thresholds (°C, matching PlanetTemperature so the map agrees with the readout) ----
    // The game's °C runs a little warm (greenhouse + calibration), so an Earth-like world's tropics read
    // ~40-50°C and still deserve jungle — the vegetation ceilings sit above that, and only bite on genuinely
    // hostile worlds. Easy knobs if the balance wants nudging.
    const float DeepFreezeC = -25f;  // below this even hardy groundcover is buried — snow, not tundra
    const float LushMaxC = 55f;      // above this, rainforest & wetland thin to hardier tropical cover
    const float ScorchC = 75f;       // above this, no vegetation survives — bare, sun-baked ground
    const float BakedC = 100f;       // above this, that bare ground reads as wasteland, not just desert

    /// °C gained or lost per unit of elevation away from the mid-line — the atmospheric lapse rate, and
    /// its mirror image below the mid-line. Raised from 55 when it became symmetric: it now has to carry
    /// both ends, and it is what makes a molten world's magma pool in its valleys and leave its highlands
    /// as bare rock rather than covering the entire equator in a sheet of lava.
    public const float AltitudeLapseC = 70f;

    // ============================================================================================
    // CLIMATE COHERENCE — the pass that makes the map agree with the thermometer
    //
    // Re-judges one classified tile against its real temperature. Only water and vegetation are touched;
    // rock, mountains, sand and already-frozen tiles are left exactly as the per-type classifier decided.
    // Deterministic and resolution-independent (a pure function of the tile type and its numbers), so the
    // grid and the detailed globe stay identical.
    //
    // THE WINDOW IS PASSED IN, and that is the change. It used to be two constants — freezing at 0°C,
    // and no boiling test at all — and both were wrong for the same reason: how hot water can get before
    // it stops being water is a property of the PRESSURE above it, not of water. So the caller solves
    // this world's own window (BiosphereRules.FreezingC / BoilingC: 1-100°C at one atmosphere, 0-144°C
    // at four) and hands both ends in.
    //
    // Three regimes, and the ends of the range are new:
    //   BELOW FREEZING  — seas become ice, vegetation dies back. As before.
    //   ABOVE BOILING   — seas are GONE, not ice and not sea. What they leave is the bed they were
    //                     standing in: salt flats. This is the request's "water should not generate on
    //                     grids over the boiling point", and it is enforced per TILE rather than per
    //                     world, so a world can hold an ocean at its poles and none at its equator.
    //   ABOVE MAGMA     — the ground itself is liquid. See WorldClassifier.MagmaMinC.
    static TerrainType ClimateCoherence(TerrainType t, float tileC, float freezeC, float boilC, float worldC,
                                        float internalC)
    {
        // ---- A FROZEN WORLD GROWS NO LUSH GROUND, however warm one belt of it gets ----------------
        //
        // Every other test here asks about the TILE, which is right for almost everything: a mountain
        // is colder than the plain below it and should read that way. It is wrong for vegetation on a
        // world that is frozen overall.
        //
        // The equator carries +15°C over the world average and the poles -15°C. On a world averaging a
        // few degrees under freezing that spread puts the equatorial band above it — so the tile test
        // passed, and an ice moon grew a solid green belt of grassland from one edge of the map to the
        // other while everything north and south of it was ice.
        //
        // Tundra is the ceiling on such a world. Not bare ice, because the ground there genuinely does
        // thaw; just nothing that implies a growing season the planet as a whole cannot support.
        if (worldC < freezeC)
        {
            switch (t)
            {
                case TerrainType.Jungle:
                case TerrainType.Forest:
                case TerrainType.Swamp:
                case TerrainType.Grassland:
                case TerrainType.Savanna:
                case TerrainType.Plains:
                case TerrainType.Steppe:
                case TerrainType.Taiga:
                    return tileC < DeepFreezeC ? TerrainType.Snow : TerrainType.Tundra;
            }
        }

        // ============================================================================================
        // LIQUID ROCK. The hottest thing on the scale, and it outranks everything below.
        //
        // ROCK MELTS FROM BELOW. `tileC` is the tile's TOTAL temperature, and PlanetTemperature builds
        // that from starlight plus greenhouse plus internal heat — so gating molten ground on it alone
        // meant a world that happens to orbit close to its sun grew liquid rock across its whole
        // surface. That is the reported Geothermal bug at its source: the Geothermal index reads a
        // MagmaField tile as direct evidence of crustal heat (SurfaceIndex.CrustHeat = 0.95), so a
        // sun-baked rock reported 95% geothermal on every tile of the map, and the player was invited
        // to build a geothermal plant on ground with a cold core under it.
        //
        // A world baked from OUTSIDE is scorched, not molten. Its ground is LavaRock and AshWaste, and
        // the reverse gate a few lines down is what puts it there.
        // ============================================================================================
        if (tileC >= WorldClassifier.MagmaMinC && !IsWater(t)
            && internalC >= WorldClassifier.MagmaInternalMinC)
            return TerrainType.MagmaField;

        // ...AND THE SAME GATE IN REVERSE, which is the half that was missing.
        //
        // The per-type Volcanic classifier lays down magma from its own NORMALIZED heat field ("hot >
        // 0.78"), which is a latitude-and-noise number that knows nothing about °C. So a volcanic world
        // whose internal heat left it at, say, 540 °C — well short of molten — still grew a band of
        // liquid rock across its equator, while the readout under the cursor said the ground was three
        // hundred degrees too cold to melt. The promotion above was gated on MagmaMinC and the
        // classifier's own path was not, so the two disagreed on exactly the worlds the band is for.
        //
        // Cooled magma is LavaRock — the same word the Volcanic classifier already uses for solidified
        // flows one threshold down, so the demotion lands somewhere that world's vocabulary already has.
        if (t == TerrainType.MagmaField && tileC < WorldClassifier.MagmaMinC)
            return TerrainType.LavaRock;

        // --- Above boiling: the sea is not here any more, and what it left behind is its own bed ---
        if (tileC > boilC)
        {
            switch (t)
            {
                case TerrainType.Ocean:
                case TerrainType.Lake:
                case TerrainType.River:
                case TerrainType.Reef:
                case TerrainType.FrozenSea:
                    // Evaporites: what is left when a body of water boils off is everything that was
                    // dissolved in it. A dry seabed reads as salt, which is also what a dry seabed
                    // reads as everywhere else in this file (see Barren).
                    return TerrainType.SaltFlat;
            }
        }

        // --- Below freezing: liquid water turns to ice; warm vegetation dies back to frozen ground ---
        if (tileC < freezeC)
        {
            switch (t)
            {
                case TerrainType.Ocean:
                case TerrainType.Lake:
                case TerrainType.River:
                case TerrainType.Reef:
                    return TerrainType.FrozenSea;
                case TerrainType.Beach:
                    return TerrainType.Snow;
                case TerrainType.Jungle:
                case TerrainType.Forest:
                case TerrainType.Swamp:
                case TerrainType.Grassland:
                case TerrainType.Savanna:
                case TerrainType.Plains:
                case TerrainType.Steppe:
                    return tileC < DeepFreezeC ? TerrainType.Snow : TerrainType.Tundra;
            }
            return t;
        }

        // --- Too hot for lush growth: rainforest & wetland step down to hardy cover ---
        if (tileC > ScorchC)
        {
            switch (t)
            {
                case TerrainType.Jungle:
                case TerrainType.Forest:
                case TerrainType.Swamp:
                case TerrainType.Grassland:
                case TerrainType.Savanna:
                case TerrainType.Taiga:
                case TerrainType.Steppe:
                case TerrainType.Plains:
                    return tileC > BakedC ? TerrainType.Wasteland : TerrainType.Desert;
            }
            return t;
        }

        if (tileC > LushMaxC)
        {
            switch (t)
            {
                case TerrainType.Jungle: return TerrainType.Savanna;    // rainforest -> tropical grassland
                case TerrainType.Swamp:  return TerrainType.Grassland;  // wetland dries out
                case TerrainType.Forest: return TerrainType.Grassland;
            }
        }
        return t;
    }

    // FBm that TILES SEAMLESSLY along u — the map's east/west join.
    //
    // A planet map is a cylinder: u = 0 and u = 1 are the same meridian. Perlin noise sampled on a plane
    // has no idea about that, so the two edges carry unrelated values and wrapping the map onto a globe
    // leaves a visible seam — a continent sliced in half, a coastline that stops mid-ocean, a desert that
    // becomes tundra across one pixel.
    //
    // The fix is the standard tileable-noise construction: sample the field twice, one period apart, and
    // cross-fade between them using u itself as the blend. At u = 0 the result is exactly sample A; at
    // u = 1 the second sample has slid onto A's starting coordinate, so the result is exactly the same
    // value. Seamless by construction, not by tuning.
    //
    //     u = 0  ->  lerp(A(0),   B(-P),  0) = A(0)
    //     u = 1  ->  lerp(A(P),   B(0),   1) = B(0) = A(0)
    //
    // The cost is two Perlin lookups per octave instead of one, and slightly softer contrast near the
    // middle of the map where the two samples are blended most evenly. The alternative — writing a real
    // 3D noise and sampling the actual cylinder — has no contrast loss but means hand-rolling gradient
    // noise, since Unity only ships a 2D PerlinNoise.
    //
    // `mult` is the per-field frequency multiplier (elevation 1, ridge 2.2, fine detail 6 …). It has to be
    // folded into the PERIOD as well as the coordinate, or a field sampled at 2.2x the base frequency
    // would tile every 1/2.2 of the map and produce a repeating pattern rather than one seamless wrap.
    /// A seamless 0..1 noise field over a world's whole surface, for anything OUTSIDE this file that
    /// needs one — the survey indexes' hotspot fields, principally.
    ///
    /// `cells` is roughly how many blobs fit around the equator, which is the number a caller actually
    /// wants to reason about: 3 gives a handful of continent-sized patches, 20 gives a fine scatter. The
    /// 2:1 map aspect is applied here so a blob comes out round rather than stretched, and the wrap goes
    /// through the same WrapU every terrain field uses, so a patch crossing the date line is one patch.
    ///
    /// EXPOSED RATHER THAN COPIED. A second seamless-noise implementation living next door would drift
    /// from this one, and the two would then disagree about where the seam is — which is exactly the class
    /// of bug WrapU exists to make impossible.
    public static float WorldNoise(CelestialBody body, float u, float v, float cells, float salt, int octaves)
    {
        float seed = body != null ? body.terrainSeed : 0f;
        float span = Mathf.Max(0.5f, cells);
        return Mathf.Clamp01(WrapU(u, span, 1f, v * span * 0.5f, seed + salt, seed * 1.7f + salt, octaves));
    }

    static float WrapU(float u, float baseSpanX, float mult, float y, float offX, float offY, int octaves)
    {
        // ON THE SPHERE (2026-12-17, docs/sphere-surface-spec.md stage 2). The name and signature are kept
        // so every field above reads exactly as before, but this no longer blends two flat 2D samples
        // across the date line. It samples 3D noise at the cell's real position on the globe
        // (SphereNoise.OnSphere): seamless at the date line AND at the poles, with no contrast loss down
        // the middle meridian. `period` noise units fit around the equator, as before. `y` was always
        // v x (period / 2), the pole-to-pole half of that circumference, so v comes back out of it here.
        float period = baseSpanX * mult;
        if (LegacyFlatNoise) return LegacyWrapU(u, period, y, offX, offY, octaves);
        float v = period > 0f ? y / (period * 0.5f) : 0.5f;
        return SphereNoise.OnSphere(u, v, period, offX, offY, octaves);
    }

    /// Probe-only switch back to the pre-sphere flat noise, so the two can be compared world for world
    /// (AgentScripts/SphereTerrainProbe.cs). Never set in play.
    public static bool LegacyFlatNoise;

    static float LegacyWrapU(float u, float period, float y, float offX, float offY, int octaves)
    {
        float x = u * period;
        float a = FBm(x + offX, y + offY, octaves);
        float b = FBm(x - period + offX, y + offY, octaves);
        float w2 = u, w1 = 1f - u;
        float k = Mathf.Sqrt(w1 * w1 + w2 * w2);
        if (k < 0.0001f) return a;
        return 0.5f + ((a - 0.5f) * w1 + (b - 0.5f) * w2) / k;
    }

    static float FBm(float x, float y, int octaves)
    {
        float amp = 1f, freq = 1f, sum = 0f, norm = 0f;
        for (int o = 0; o < octaves; o++)
        {
            sum += amp * Mathf.PerlinNoise(x * freq, y * freq);
            norm += amp;
            amp *= 0.5f;
            freq *= 2f;
        }
        return norm > 0f ? sum / norm : 0f;
    }

    // ---- Biome classification (deterministic; identical logic at any resolution) ----
    /// `elev` is the ground's REAL height (landHeight) and never moves with the water. `sea` is where the
    /// waterline stands in those same units — see SeaShift. Classifiers add `sea` to their WATER tests
    /// and to the shoreline band that hugs them, and to nothing else: a mountain is a mountain at any
    /// tide, and is simply submerged once the water is over it.
    ///
    /// The body and the surface coordinates are threaded through for the GAS GIANT branch alone. A
    /// great spot is an
    /// OBJECT at a place on the surface (see GasGiantStorms), so unlike every other classifier this one
    /// cannot work from scalar fields — it has to know where on the world it is standing.
    static TerrainType Classify(CelestialBodyType planet, float elev, float sea, float moist, float temp,
                                float ridge, float lat, bool living,
                                CelestialBody body, float u, float v)
    {
        switch (planet)
        {
            case CelestialBodyType.GasGiant:       return GasGiant(body, u, v, moist);
            case CelestialBodyType.VolcanicPlanet: return Volcanic(elev, sea, temp, ridge, lat);
            case CelestialBodyType.IcePlanet:      return Ice(elev, sea, moist, temp, ridge, lat);
            // `moist` is the jitter field: independent of latitude, so it can actually break up a
            // latitude threshold. See PolarIceEdge.
            case CelestialBodyType.OceanPlanet:    return OceanWorld(elev, sea, temp, lat, moist, living);
            case CelestialBodyType.BarrenPlanet:   return Barren(elev, sea, temp, ridge);
            case CelestialBodyType.Moon:
            case CelestialBodyType.Asteroid:       return Airless(elev, sea, temp, ridge);
            case CelestialBodyType.RockyPlanet:
            default:                               return Terran(elev, sea, moist, temp, ridge);
        }
    }

    // ============================================================================================
    // A GAS GIANT IS BANDS, AND THE BANDS BEND ROUND THE SPOTS
    //
    // The old body of this method was two lines, and the second of them was:
    //
    //     if (elev > 0.78f) return TerrainType.Storm;      // great-spot style storm
    //
    // The comment says what was wanted and the code cannot deliver it. `elev` on a giant is fractal
    // noise, and a threshold on fractal noise is SPECKLE — a scatter of small ragged patches wherever
    // the field happens to peak. It has no size, no shape, and no relationship to the belt it lands in.
    // It read as static laid over the deck, which is why the request asks for the feature that was
    // supposedly already here.
    //
    // A great spot is an object with a position and a size, so it comes from GasGiantStorms, and the
    // one thing that makes it look like weather rather than a decal is that the cloud lanes around it
    // are DEFLECTED. That is the `bend` below: inside a spot's halo the latitude used to pick the band
    // is pushed away from the spot's centre, so the lanes crowd against it on the way past and close up
    // again behind it. Take that out and the bands run straight through the storm.
    // ============================================================================================
    static TerrainType GasGiant(CelestialBody body, float u, float v, float moist)
    {
        int n = GasGiantStorms.Spots(body, out var spots);

        // THE BELT SWELLS INTO EACH STORM. A storm is not drawn as a shape here: the latitude the band test
        // reads is bent so the belt itself widens into a rounded oval and the lanes around it bow out of
        // its way. See GasGiantStorms.Swell — and the old pointed-lens-in-a-pale-collar it replaced.
        float bend = 0f;
        for (int i = 0; i < n; i++) bend += GasGiantStorms.Swell(spots[i], u, v);

        // Latitude is derived HERE rather than taken as an argument, because `bend` has to move it and
        // the caller's `lat` was computed before any of this ran. Same formula as the caller's:
        // 0 at the equator, 1 at a pole.
        float lat = Mathf.Abs((v + bend) - 0.5f) * 2f;

        // The jitter that keeps band edges from being drawn with a ruler. HALVED from 0.3: at the old
        // value it did not waver the edges, it PINCHED them shut, and the contact sheet came back with
        // lens-shaped 'eyes' scattered across worlds that have no storms at all — phantom spots, which
        // is worse than no texture, because it made the real ones stop reading as special.
        float band = Mathf.Repeat((lat + moist * GasGiantStorms.MoistJitter) * GasGiantStorms.BandCycles, 1f);
        return band < 0.5f ? TerrainType.GasClouds : TerrainType.Storm;
    }

    static TerrainType Volcanic(float elev, float sea, float temp, float ridge, float lat)
    {
        float hot = temp + (1f - lat) * 0.2f;
        if (hot > 0.9f && ridge > 0.7f) return TerrainType.Volcano;
        // MOLTEN GROUND OUTRANKS ALTITUDE, so the mountain cut sits below these two rather than above
        // them. A magma field on a high shoulder is still a magma field — the ground being liquid is a
        // stronger statement about what it IS than how far above the datum it sits, and a volcanic
        // world whose peaks all read as bare mountain would lose the lava exactly where it is hottest.
        if (hot > 0.78f) return TerrainType.MagmaField;
        if (elev >= MountainHeight(sea)) return TerrainType.Mountains;   // the top of the ramp
        if (ridge > 0.72f) return TerrainType.Mountains;

        // ObsidianFlat keeps its elevation test for the same reason Barren's SaltFlat and Airless's
        // Crater do: it is a BASIN. Low ground on a volcanic world is where the flows pooled and cooled
        // flat, which is a statement about the shape of the ground rather than a name for its altitude.
        if (elev < 0.32f)  return TerrainType.ObsidianFlat;

        // WAS `elev > 0.62f`, and it was the last elevation band left in this file — caught by
        // tools/terrain-elevation-check.mjs sweeping elevation with roughness pinned, which is the one
        // probe that can tell an altitude band from a roughness one. A volcanic world's high ground
        // came out as a solid LavaRock cap whatever the ground was actually like up there.
        //
        // Solidified flow is BROKEN ground — ropy, fractured, cooled under tension — so it reads the
        // roughness field, one step above CrackedGround, which is the same material less shattered.
        // CrackedGround drops to 0.40 to keep a real slice of its own now that LavaRock sits above it
        // rather than off in the elevation axis where the two never competed.
        if (ridge > 0.58f) return TerrainType.LavaRock;
        if (temp > 0.6f)   return TerrainType.AshWaste;
        if (ridge > 0.40f) return TerrainType.CrackedGround;
        return TerrainType.GeyserField;
    }

    static TerrainType Ice(float elev, float sea, float moist, float temp, float ridge, float lat)
    {
        // Same liquid-water threshold Terran freezes its oceans at (elev<0.36 -> FrozenSea below 0.22),
        // so warming an Ice world through terraforming melts these tiles at the point Terran would
        // refreeze them — one shared threshold rather than two climates that quietly disagree. This is
        // what turns a maxed-out Water Level slider from an ice-covered world into an ocean world as the
        // Temperature slider (or terraforming) pushes it above freezing.
        bool frozen = temp < 0.22f;
        // Low ground is (frozen) sea BEFORE ridge is considered, matching Terran — otherwise a
        // mountain-building fault line (or a stray ridge-noise peak) crossing the low band would raise
        // Mountains straight out of the frozen sea. A drowned fault stays sea, as Earth's mid-ocean
        // ridges do; only faults over high ground fold up into ranges.
        if (elev < 0.3f + sea) return frozen ? TerrainType.FrozenSea : TerrainType.Ocean;
        if (ridge > 0.8f)  return TerrainType.Mountains;
        // Glacier is a real terrain — a permanent ice sheet is a thing you stand on. Its thawed twin is
        // NOT "Highlands", which is an altitude rather than a biome (see the note in Terran): melted, this
        // ground falls through to the climate tests below and reads as whatever its temperature and
        // moisture actually make it.
        if (elev > 0.72f && frozen) return TerrainType.Glacier;
        if (moist > 0.72f) return frozen ? TerrainType.CrystalField : TerrainType.Lake;
        // THE EQUATOR IS THE MELT ZONE. This used to be the other way round — high ground near the
        // equator took fresh Snow while the mid-latitudes stayed Tundra — which drew a white band across
        // the middle of every ice world and had the climate backwards: the equator is the warmest part of
        // any world, so on a frozen one it is where the ice gives way FIRST, not last.
        //
        // Flipped, the belt reads as what it is: a thawed band around the middle of a frozen world.
        // Grassland is only nominal here — ClimateCoherence re-judges it against the tile's actual °C
        // immediately after, so it survives only where the world genuinely is above freezing and reverts
        // to frozen ground otherwise. One rule decides what "warm enough for plants" means, not two.
        // TUNDRA EITHER WAY, and never grassland.
        //
        // This used to hand back Grassland once the band was above the normalized freeze, on the
        // reasoning that ClimateCoherence would re-judge it against real °C and revert anything that
        // did not deserve it. It does re-judge — but it judges the TILE, and a tile at the equator
        // carries a +15°C bonus over the world average. On a moon sitting a little under freezing that
        // arithmetic lands the equator above it, and the result was a solid green belt of grassland
        // wrapped around a world that is ice from the belt to both poles.
        //
        // A thawed band on a frozen world is tundra. Lush growth needs a world that is warm, not a
        // latitude that is briefly less cold than the rest of one — and the world-average gate in
        // ClimateCoherence now enforces that generally, so this is belt and braces on the one
        // classifier that produced the belt.
        if (lat < EquatorMeltEdge(moist))
            return TerrainType.Tundra;

        // ...and the deep snow belongs at the POLES, on ground high enough to hold it.
        if (lat > PolarSnowEdge(moist) && elev > 0.5f)
            return TerrainType.Snow;
        // The bulk mid-elevation band is genuine ice SHEET, not a frozen sea — only the low-elevation
        // band above is actually water once melted (elev<0.3, handled above). Melting the rest into
        // Tundra keeps "how much of the map is water" tied to elevation the same way every other
        // classifier in this file does, instead of quietly turning a third of the map into ocean.
        return frozen ? TerrainType.Ice : TerrainType.Tundra;
    }

    // Where a latitude belt ends, as a latitude — perturbed by an INDEPENDENT noise field.
    //
    // The independence is the whole point. Any value that carries a latitude term of its own (`temp`
    // does: it is mostly (1-lat)) produces a jitter that is itself smooth in latitude, so the boundary
    // it draws is still a smooth horizontal line — a ruled edge moved slightly, not a ragged one. The
    // caller must pass a field with no latitude component: moisture or ridge, not temperature.
    //
    // Both are centred on the old fixed thresholds, so belts are the same size on average as before and
    // only their EDGES changed. Shared so every classifier drawing a belt ripples the same way rather
    // than one being ragged and its neighbour ruled.
    const float EdgeJitter = 0.18f;

    static float Belt(float centre, float noise)
        => centre - EdgeJitter * 0.5f + Mathf.Clamp01(noise) * EdgeJitter;

    /// Where open water gives way to permanent sea ice, as a latitude.
    static float PolarIceEdge(float noise) => Belt(0.85f, noise);

    /// How far from the equator an ice world's thawed band reaches.
    static float EquatorMeltEdge(float noise) => Belt(0.25f, noise);

    /// Where an ice world's high ground starts holding deep snow. Well inside the ice cap, so the snow
    /// reads as the coldest part of an already-frozen world rather than as its own separate band.
    static float PolarSnowEdge(float noise) => Belt(0.62f, noise);

    static TerrainType OceanWorld(float elev, float sea, float temp, float lat, float noise, bool living)
    {
        // WHAT IS ABOVE THE WATER, and then what that ground is. The waterline is the only part that
        // moves: once a tile is out of the sea, its own height decides whether it reads as a mountain, an
        // island or a beach, at the same fixed heights every other world uses. Drain an ocean world and
        // its exposed seabed reads as the low ground it always was, rather than every tile being promoted
        // to a mountain because the sea left.
        if (elev >= 0.64f + sea)
        {
            // The mountain cut was a bare `elev > 0.80f` here — the one threshold in this block that did
            // NOT move with the water, while the two either side of it did. Drain an ocean world and its
            // shoreline dropped while its snowline stayed put, so the exposed seabed grew mountains from
            // the bottom up. It is MountainHeight(sea) now, the same line every other classifier uses.
            if (elev >= MountainHeight(sea)) return TerrainType.Mountains;
            // Sea-relative for the same reason, and by the same offset it always had: the island band
            // began 0.06 above the shoreline at neutral water. Left raw, a flooded ocean world put this
            // line BELOW its own waterline and every scrap of land above the surface was an island.
            if (elev > 0.64f + sea + 0.06f) return TerrainType.Island;
            return TerrainType.Beach;
        }

        // The polar ice edge, perturbed rather than flat.
        //
        // This was a bare `lat > 0.85f`, and lat is a pure function of the row — so the test flipped at
        // exactly the same latitude for every column and the ice cap ended in a dead-straight horizontal
        // line across the top and bottom of the map. Real ice edges are ragged: they follow water
        // temperature, which varies along the coast.
        //
        // `temp` already carries the heat-noise field, so using it to move the threshold makes the
        // boundary wander with local climate at no extra sampling cost. A colder patch freezes further
        // toward the equator, a warmer one holds open water closer to the pole.
        if (lat > PolarIceEdge(noise)) return TerrainType.FrozenSea;
        if (temp < 0.25f) return TerrainType.FrozenSea;   // a cooled ocean world freezes over, pole to pole
        // REEFS ARE A BIOSPHERE FEATURE, not a depth feature.
        //
        // Coral is a colony of animals and the algae living in it — a dead world's warm shallows are just
        // warm shallows. This used to draw from elevation and temperature alone, so a sterile ocean world
        // came out ringed with "coral shallows" that nothing had ever grown. Gated on the same
        // biosphereActive flag that decides whether the LAND grows anything, so the sea and the land now
        // tell the player the same story about whether the world is alive.
        //
        // Shallow AND warm, both: coral needs sunlight to reach it and will not survive cold water. That
        // is also why an ocean world is where they cluster — a drowned world is nearly all shallows near
        // its islands, which is the spec's "very high water levels ... can spawn algae in its oceans or
        // coral reefs".
        if (living && elev < 0.40f + sea && temp > 0.6f) return TerrainType.Reef;
        return TerrainType.Ocean;
    }

    static TerrainType Barren(float elev, float sea, float temp, float ridge)
    {
        // A BARREN WORLD CAN HOLD WATER. It is barren for want of life and air, not for want of a basin —
        // and until now this classifier had no water terrain in it at all, so the Water Level slider had
        // nowhere to put the sea. All it could do was push more ground under the old fixed `elev < 0.3`
        // line and widen the SALT FLATS: pouring an ocean onto a dead world made it drier-looking.
        //
        // Water first, before ridge, exactly as Terran and Ice do it — a drowned fault line stays sea
        // rather than folding into a mountain range that happens to be underwater.
        if (elev < 0.3f + sea) return temp < 0.22f ? TerrainType.FrozenSea : TerrainType.Ocean;

        // The top of the ramp. See MountainHeight — alpine ground is mountain, whatever it is made of.
        if (elev >= MountainHeight(sea)) return TerrainType.Mountains;

        if (ridge > 0.82f) return TerrainType.Mountains;
        if (ridge > 0.7f)  return TerrainType.Canyon;

        // SALT FLATS ARE WHAT A DRIED SEABED LEAVES BEHIND — so this threshold stays FIXED, and the water
        // test above does all the moving. The two together give exactly the right behaviour for free:
        //
        //   * Dry the world out and the sea retreats below this line, so the flats spread across the
        //     seabed it uncovered. The less water, the more evaporite — which is what a salt flat IS.
        //   * Flood it and the sea rises past this line, so there are no flats at all. Correct: you
        //     cannot have a dried lake bed under a lake.
        //
        // The old code had this line and no water test at all, so the only thing the Water Level slider
        // could do on a barren world was push more ground under a FIXED salt-flat threshold. Adding water
        // made the world look drier, which is exactly backwards.
        if (elev < 0.3f)   return TerrainType.SaltFlat;

        if (ridge > 0.5f)  return TerrainType.Badlands;
        // WAS `elev > 0.55f` — the middle rung of the altitude ramp. Metal is exposed where the crust is
        // broken, not where it is high, so this reads the same roughness field Badlands and Canyon do,
        // one step below Badlands. A dead world still gets metallic ground; it now gets it on the
        // shattered ground rather than as a contour band.
        if (ridge > 0.34f) return TerrainType.MetallicCrust;
        return TerrainType.Wasteland;
    }

    static TerrainType Airless(float elev, float sea, float temp, float ridge)
    {
        // An airless world has no weathering, so its broken ground stays broken: bare rock, not an
        // altitude band. Mountains rather than Highlands, for the same reason as everywhere else.
        if (elev >= MountainHeight(sea)) return TerrainType.Mountains;   // the top of the ramp
        if (ridge > 0.85f) return TerrainType.Mountains;
        if (elev < 0.28f)  return TerrainType.Crater;
        if (ridge > 0.72f) return TerrainType.CrystalField;
        // WAS `elev > 0.7f`, ABOVE the Crater and CrystalField tests. Same fix as Barren's: metal is
        // exposed by the crust breaking open, not by the ground being high. It sits BELOW CrystalField
        // now rather than above it — a ridge cut of 0.55 placed where the old elevation cut was would
        // have swallowed the 0.72 band whole and quietly deleted crystal fields from the game.
        // Crater keeps its elevation test: an impact basin genuinely IS low ground, which is a fact
        // about the shape of the ground rather than a name for its altitude.
        if (ridge > 0.55f) return TerrainType.MetallicCrust;
        // A moon's own orbital heat (SolarSystemGenerator.BiasHeat sets terrainParams.heat from its
        // distance from the star, same as its parent planet's band) used to be computed and stored but
        // never actually read here — every moon showed frost in its low ground regardless of how hot its
        // orbit ran. Same freeze threshold Terran/Ice already use, so a moon's look agrees with its own
        // °C reading (PlanetTemperature) the same way a planet's does.
        // An airless body holds no LIQUID water — nothing here becomes Ocean at any water level, which is
        // why this line reads Ice rather than sea. But ice on an airless world is real (Europa, Pluto:
        // AtmosphereRules.ApplyWaterLoss deliberately spares frozen water for exactly this reason), so the
        // frozen band still moves with the world's water: more water, more ice in the low ground.
        if (elev < 0.4f + sea) return temp < 0.22f ? TerrainType.Ice : TerrainType.CrackedGround;
        // REGOLITH on the smooth ground, bare rock where it is broken. With the mountain ceiling measured
        // from the datum, most of an airless body now reaches this line — and one flat grey from pole to
        // pole would be the mountain problem in a different colour. Airless ground that has not been
        // shattered is buried in its own pulverised dust (the Moon's maria, an asteroid's surface), and
        // the rock shows through where the crust is broken.
        if (ridge < RegolithRidge) return TerrainType.Regolith;
        return TerrainType.Barren;
    }

    /// Below this roughness an airless body's ground is dust rather than rock.
    const float RegolithRidge = 0.30f;

    static TerrainType Terran(float elev, float sea, float moist, float temp, float ridge)
    {
        // Open water freezes when the world runs cold — so cooling a world (orbital shades, core cooling,
        // moving it outward) visibly ices its seas over, and warming one thaws them back. Temperature is
        // the same value PlanetTemperature reads, so the map and the °C readout always agree.
        //
        // These two are the only lines here that move with the water: the sea itself, and the strip of
        // beach that hugs it. Everything below is ground, and ground does not care where the tide is.
        if (elev < 0.36f + sea) return temp < 0.22f ? TerrainType.FrozenSea : TerrainType.Ocean;
        if (elev < 0.40f + sea) return temp < 0.22f ? TerrainType.Snow : TerrainType.Beach;
        return TerranGround(elev, sea, moist, temp, ridge);
    }

    /// Terran ground above the shoreline band — split out of Terran (2026-12-10) so SampleNormalized can
    /// ask what a beach-band tile would be WITHOUT the band (Sample.inland), for the beaches that
    /// ApplyWaterAndShores trims back to one tile from the water.
    static TerrainType TerranGround(float elev, float sea, float moist, float temp, float ridge)
    {
        // THE CEILING. Alpine ground is mountain — see MountainHeight. This is not the Highlands band
        // coming back: that was a BAND at 0.66 that swallowed a third of every temperate world's map and
        // stripped the climate out of it. This is one cut ~6,200 m up, where bare rock genuinely is the
        // terrain whatever the temperature and moisture say, and everything under it still falls through
        // to the climate tests below exactly as it did.
        if (elev >= MountainHeight(sea)) return TerrainType.Mountains;

        if (ridge > 0.82f) return TerrainType.Mountains;

        // HIGHLANDS AND HILLS USED TO BE RETURNED HERE, at elev > 0.74 and > 0.66, and they are gone.
        //
        // They are not biomes. "Highland" says how high the ground is; it says nothing about whether it
        // is forest, grassland, desert or tundra, and returning it as a terrain TYPE meant that every
        // world's high ground was one undifferentiated brown band with no climate in it — the moment
        // ground crossed 0.66 its temperature and moisture stopped mattering at all.
        //
        // High ground now falls through to the same climate tests as everything else, so a wet warm
        // upland is forest and a dry cold one is steppe, and how high it is is reported SEPARATELY —
        // as an elevation band and a number in the tile readout (see ElevationBand). One tile, two
        // independent facts, which is what they always were.
        //
        // Mountains stay, because a mountain genuinely is a terrain rather than an altitude: bare rock,
        // too steep and too broken to be anything else. That is why the PRIMARY test for it is `ridge` —
        // how BROKEN the ground is — rather than elevation. The alpine cut above is a second, much
        // higher door into the same type, and the distinction matters: a rugged coastal headland is
        // mountain because it is shattered, and a smooth 6-kilometre shoulder is mountain because
        // nothing else grows up there. Neither of them is mountain merely for being above a band edge.

        // No-biosphere flooring (CelestialBody.biosphereActive) already happened in SampleNormalized
        // before moist reached here, so this function doesn't need to know about it at all — moist is
        // just moist, and the Sample exposed to SurfaceIndex's Fertile/Solar overlays used the same
        // floored value, so the map and the overlays can't disagree.

        if (temp < 0.28f)
        {
            if (moist > 0.55f) return TerrainType.Taiga;
            return (elev > 0.5f) ? TerrainType.Snow : TerrainType.Tundra;
        }

        if (temp < 0.62f)
        {
            if (elev < 0.44f && moist > 0.7f) return TerrainType.Swamp;
            if (moist > 0.62f) return TerrainType.Forest;
            if (moist > 0.4f)  return TerrainType.Grassland;
            if (moist > 0.25f) return TerrainType.Plains;
            return TerrainType.Steppe;
        }

        if (moist > 0.66f) return TerrainType.Jungle;
        if (moist > 0.42f) return TerrainType.Savanna;
        if (moist > 0.25f) return TerrainType.Plains;
        if (moist > 0.14f) return TerrainType.Dunes;
        return TerrainType.Desert;
    }
}
