using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
using Debug = UnityEngine.Debug;

/// THE BATTLEFIELD BUILDER (2026-12-18, docs/ground-warfare-design.md §3, stage G3).
///
/// Jacob: "How would we zoom into battle and join the fray? What does that look like on different
/// planets and in different and mixed terrain types and biomes?" Design §3: the battle ground is cut
/// from the world's own cells, so the ground under the diving camera is the same ground the battle is
/// fought on. This turns a region of a planet's surface grid into a 3D battle ground:
///
///   1. GATHER   walk the grid outward from the centre cell (BFS over SphereGrid.Neighbours8, great-circle
///               CellDistance), and lay every cell out in one flat local frame: the gnomonic projection
///               onto the plane touching the globe at the centre. Cells across a cube-face seam come out
///               side by side, each with its own slightly turned axes.
///   2. HEIGHT   each cell's elevation (metres above sea level, ReliefMetres per unit) on a lattice,
///               Catmull-Rom interpolated so slopes are smooth, plus detail noise in the terrain's style:
///               hills roll, mountains crag, dunes ripple, ice and salt lie flat, lava sits low.
///   3. BLEND    (§3.3) every battle tile reads the cell under it, but through a noise-warped position, so
///               near an edge a noise field decides which neighbour it belongs to: ragged treelines and
///               outlying copses, not a checkerboard. Split cells keep their diagonal (TypeAtPoint).
///   4. BUILT    structures (BattlefieldStructures) paint roads, streets, plazas and crop rows, flatten the
///               ground they stand on and dig mine pits, then stand up on the finished heights.
///   5. PROPS    trees, rocks, reeds, crystals, ice (BattlefieldProps), never on roads, buildings or water.
///   6. MESHES   64 x 64-tile chunks (65 x 65 vertices), vertex-coloured (Battlefield/Terrain shader);
///               water chunks only where the ground dips under the water (Battlefield/Water).
///
/// THE SEABED (2026-12-18, docs/battle-theatres.md §5 / §6 A3). Jacob: "...and maybe even under water
/// battles", and "Please really work on how water is rendered at every level of play". Ocean cells used
/// to sit a flat 10 m under the surface. Now an ocean's depth comes from how far the cell's elevation is
/// below the world's sea level (SeaDepthMetres: a few metres at the waterline, tens on the shelf,
/// hundreds where the elevation is lowest), capped near land by a continental-shelf ramp (SeaDepthLattice:
/// distance from the nearest land point), so a beach still runs into shallows and only then drops away.
/// SeabedDetail gives it a floor: sand ripples in the shallows, rock outcrops and silt swells deeper,
/// canyon-like trenches in the deep, stepped reef shelves on Reef cells. Land is unchanged. Buildings
/// on ocean cells leave BattlefieldStructures' plan and become seabed structures, and the seabed gets
/// its own props and sway-animated plants (BattlefieldSeabed); going under is BattlefieldUnderwater.
///
/// Budget: under ~1 s for 24 x 24 cells (25 x 25 x 256 = 160k tiles). Timing is logged per stage.
public static class BattlefieldBuilder
{
    /// Everything one build made, so the viewer can draw it and throw it away.
    public sealed class Result
    {
        public BattlefieldData data;
        public GameObject root;
        public BattlefieldInstancer instancer;
        /// Seabed plants, vent plumes, vents and pens (null when the field has no open sea).
        public BattlefieldSeabed.Layer seabed;
        public readonly List<Mesh> meshes = new List<Mesh>();
        public readonly List<Material> materials = new List<Material>();

        public void Dispose()
        {
            if (root != null) Object.Destroy(root);
            foreach (var m in meshes) if (m != null) Object.Destroy(m);
            foreach (var m in materials) if (m != null) Object.Destroy(m);
            meshes.Clear(); materials.Clear();
            instancer?.Dispose();
            if (seabed != null) { seabed.Dispose(); seabed = null; BattlefieldSeabed.ClearGlobals(); }
        }
    }

    // ---- per-terrain ground style ---------------------------------------------------------------

    struct Look
    {
        public float roll, crag, ripple, flat, lava, water, depth;
    }

    static Look[] looks;

    static void BuildLooks()
    {
        int n = System.Enum.GetValues(typeof(TerrainType)).Length;
        looks = new Look[n];
        for (int i = 0; i < n; i++) looks[i] = new Look { roll = 1.2f };
        void L(TerrainType t, float roll = 0f, float crag = 0f, float ripple = 0f, float flat = 0f, float lava = 0f, float water = 0f, float depth = 0f)
            => looks[(int)t] = new Look { roll = roll, crag = crag, ripple = ripple, flat = flat, lava = lava, water = water, depth = depth };
        L(TerrainType.Plains, 1.2f); L(TerrainType.Grassland, 1.4f); L(TerrainType.Steppe, 1f); L(TerrainType.Savanna, 1.2f);
        L(TerrainType.Forest, 2f); L(TerrainType.Taiga, 2f, 0.5f); L(TerrainType.Jungle, 2.2f);
        L(TerrainType.Hills, 6f, 1.5f); L(TerrainType.Highlands, 5f, 3f); L(TerrainType.Badlands, 3f, 6f);
        L(TerrainType.Mountains, 6f, 18f); L(TerrainType.Canyon, 2f, 10f);
        L(TerrainType.Swamp, 0.9f, water: 0.5f, depth: 0.9f);   // half flooded: pools between hummocks
        L(TerrainType.Desert, 1.5f, ripple: 0.6f); L(TerrainType.Dunes, 2f, ripple: 3f); L(TerrainType.SaltFlat, flat: 1f);
        L(TerrainType.Tundra, 1.5f); L(TerrainType.Snow, 1.5f); L(TerrainType.Glacier, 1f, 2f);
        L(TerrainType.Ice, flat: 1f); L(TerrainType.FrozenSea, flat: 1f);
        L(TerrainType.Ocean, water: 1f, depth: 10f); L(TerrainType.Lake, water: 1f, depth: 5f);
        L(TerrainType.Reef, 0.5f, water: 1f, depth: 1.4f); L(TerrainType.River, water: 1f, depth: 2.2f);
        L(TerrainType.Beach, 0.4f); L(TerrainType.Island, 2f);
        L(TerrainType.AshWaste, 1.5f); L(TerrainType.LavaRock, 2f, 2f); L(TerrainType.ObsidianFlat, 0.6f, flat: 0.5f); L(TerrainType.CrackedGround, 1f, 1f);
        L(TerrainType.MagmaField, 1f, lava: 1f); L(TerrainType.MoltenRock, lava: 1f); L(TerrainType.Volcano, 4f, 8f, lava: 0.6f);
        L(TerrainType.GeyserField, 1.2f); L(TerrainType.CryoVolcano, 1.5f, 2f);
        L(TerrainType.CrystalField, 1.5f, 1f); L(TerrainType.MetallicCrust, 1f);
        L(TerrainType.Crater, 2f, 1f); L(TerrainType.Regolith, 1f); L(TerrainType.Barren, 1.5f, 1f); L(TerrainType.Wasteland, 1.2f);
        L(TerrainType.Storm, 1f); L(TerrainType.GasClouds, 1f);
    }

    static Look LookOf(TerrainType t)
    {
        if (looks == null) BuildLooks();
        int i = (int)t;
        return i >= 0 && i < looks.Length ? looks[i] : new Look { roll = 1f };
    }

    static bool IsSea(TerrainType t) => t == TerrainType.Ocean || t == TerrainType.Reef || t == TerrainType.FrozenSea;
    static bool IsOpenSea(TerrainType t) => t == TerrainType.Ocean || t == TerrainType.Reef;
    static bool IsLava(TerrainType t) => t == TerrainType.MagmaField || t == TerrainType.MoltenRock || t == TerrainType.Volcano;

    /// The colour of bare ground of a terrain on the battlefield: the map colour (TerrainColorMap), a
    /// little darker and less saturated, with the cover types (forests) shown as their floor because
    /// the trees themselves are props.
    static Color GroundColour(TerrainType t)
    {
        switch (t)
        {
            case TerrainType.Forest: return new Color(0.22f, 0.30f, 0.13f);
            case TerrainType.Taiga: return new Color(0.24f, 0.29f, 0.18f);
            case TerrainType.Jungle: return new Color(0.16f, 0.28f, 0.10f);
            case TerrainType.Swamp: return new Color(0.27f, 0.30f, 0.17f);
            case TerrainType.Snow: return new Color(0.90f, 0.92f, 0.95f);
            case TerrainType.Glacier: return new Color(0.80f, 0.88f, 0.94f);
            case TerrainType.Ice: case TerrainType.FrozenSea: return new Color(0.74f, 0.85f, 0.92f);
            case TerrainType.Beach: return new Color(0.80f, 0.74f, 0.55f);
            case TerrainType.MagmaField: case TerrainType.MoltenRock: case TerrainType.Volcano: return new Color(0.14f, 0.09f, 0.07f);
        }
        var c = TerrainColorMap.Get(t);
        float grey = c.grayscale;
        c = Color.Lerp(c, new Color(grey, grey, grey), 0.2f) * 0.82f;
        c.a = 1f;
        return c;
    }

    // ---- noise ---------------------------------------------------------------------------------

    static float P(float x, float z) => Mathf.PerlinNoise(x, z);
    static float Fbm(float x, float z) => (P(x, z) * 0.5f + P(x * 2.03f + 17.1f, z * 2.03f + 3.7f) * 0.25f + P(x * 4.1f + 7.3f, z * 4.1f + 29.9f) * 0.125f) / 0.875f;
    static float Ridge(float x, float z) { float r = 1f - Mathf.Abs(2f * P(x, z) - 1f); return r * r; }

    // ---- build ---------------------------------------------------------------------------------

    /// `stampSeabed`: a dev option: when no building stands on the field's sea, stamp a demo seabed
    /// colony (domes, tubes, kelp farm, fish pens, power hub, cables) so the look can be judged.
    public static Result Build(CelestialBody body, int cx, int cy, int radius, bool stampSeabed = false)
    {
        var sw = Stopwatch.StartNew();
        var s = body.surface;
        int W = s.width, H = s.height;
        cx = Mathf.Clamp(cx, 0, W - 1); cy = Mathf.Clamp(cy, 0, H - 1);
        radius = Mathf.Clamp(radius, 2, 40);
        int T = BattlefieldScale.TilesPerCell;
        float tm = BattlefieldScale.TileMetres;

        // Small worlds (asteroids, moons): keep the field within ~50° of the centre so the flat
        // projection stays honest.
        radius = Mathf.Min(radius, Mathf.Max(2, Mathf.FloorToInt(SphereGrid.CellsPerRadian(W, H) * 0.9f)));
        var d = new BattlefieldData
        {
            body = body, cx = cx, cy = cy, radius = radius, gridW = W, gridH = H,
            cellsAcross = radius * 2 + 1,
            cellsPerRadian = SphereGrid.CellsPerRadian(W, H),
        };
        d.tilesX = d.cellsAcross * T;
        d.vertsX = d.tilesX + 1;
        d.sizeMetres = d.tilesX * tm;
        d.origin = BattlefieldScale.WorldOrigin - new Vector3(d.sizeMetres * 0.5f, 0f, d.sizeMetres * 0.5f);

        // Tangent frame at the centre cell: E along the cell's own +x, N along its +y.
        d.C = SphereGrid.CellDir(W, H, cx, cy);
        Vector3 e = SphereGrid.PointDir(W, H, cx + 1f, cy + 0.5f, cx, cy) - SphereGrid.PointDir(W, H, cx, cy + 0.5f, cx, cy);
        d.E = (e - d.C * Vector3.Dot(e, d.C)).normalized;
        Vector3 nn = SphereGrid.PointDir(W, H, cx + 0.5f, cy + 1f, cx, cy) - SphereGrid.PointDir(W, H, cx + 0.5f, cy, cx, cy);
        nn -= d.C * Vector3.Dot(nn, d.C); nn -= d.E * Vector3.Dot(nn, d.E);
        d.N = nn.sqrMagnitude > 1e-12f ? nn.normalized : Vector3.Cross(d.C, d.E).normalized;

        float waterLevel = body.terrainParams.SeaLevelOrNeutral;
        float seaElev = 0.36f + PlanetTerrainGenerator.SeaShift(waterLevel);

        // ---- 1. gather: BFS over Neighbours8 out to the square's corners ----
        var start = new Vector2Int(cx, cy);
        float reach = radius * 1.415f + 1.5f;
        var seen = new HashSet<int> { d.Key(start) };
        var queue = new Queue<Vector2Int>();
        var nb = new List<Vector2Int>(8);
        queue.Enqueue(start);
        bool anySea = false, openSea = false;
        while (queue.Count > 0)
        {
            var c = queue.Dequeue();
            float dist = SphereGrid.CellDistance(W, H, start, c);
            var bc = MakeCell(d, s, c);
            if (dist <= radius + 0.01f) d.regionCells.Add(c);
            if (bc.tile != null && IsSea(bc.tile.type)) anySea = true;
            if (bc.tile != null && IsOpenSea(bc.tile.type) && bc.inRegion) openSea = true;
            SphereGrid.Neighbours8(W, H, c.x, c.y, nb);
            foreach (var n in nb)
            {
                if (!seen.Add(d.Key(n))) continue;
                if (SphereGrid.CellDistance(W, H, start, n) > reach) continue;
                queue.Enqueue(n);
            }
        }
        // Surface heights (metres): ground for land, the water surface for water.
        foreach (var bc in d.cells.Values) bc.surfaceHeight = SurfaceHeight(bc, seaElev, anySea);
        float tGather = (float)sw.Elapsed.TotalMilliseconds;

        // ---- 2. plan the structures (they shape the ground) ----
        var plan = BattlefieldStructures.MakePlan(d);
        // Buildings on open-sea cells come out of the land plan: they become seabed structures.
        var seaSites = BattlefieldSeabed.TakeSeaPlots(d, plan);
        if (openSea && seaSites.Count == 0 && stampSeabed) seaSites = BattlefieldSeabed.StampDemo(d);

        // ---- 3. lattice of cell heights (one point per cell, local frame), lightly smoothed ----
        int pad = 2, L = d.cellsAcross + pad * 2;
        float half = d.HalfCells;
        var lat = new float[L * L];
        var latCell = new BattlefieldCell[L * L];
        for (int j = 0; j < L; j++)
            for (int i = 0; i < L; i++)
            {
                var c = d.Locate(i - (radius + pad), j - (radius + pad), out _, out _);
                var bc = GetCell(d, s, c, seaElev, anySea);
                latCell[j * L + i] = bc;
                lat[j * L + i] = bc.surfaceHeight;
            }
        lat = Smooth3(lat, L);
        // Sea depth (metres below the surface) on the same lattice: 0 on land, real depth offshore.
        float[] seaLat = openSea ? SeaDepthLattice(latCell, L, seaElev) : null;

        // ---- 4. per-vertex sampling ----
        int V = d.vertsX, VV = V * V;
        var vType = new TerrainType[VV];
        var vCelsius = new float[VV];
        var vPaint = new Color[VV];
        var vBuilt = new float[VV];
        var vCarve = new float[VV];
        var chRoll = new float[VV]; var chCrag = new float[VV]; var chRipple = new float[VV]; var chFlat = new float[VV];
        var chLava = new float[VV]; var chWater = new float[VV]; var chDepth = new float[VV];
        var chSea = new float[VV]; var chReef = new float[VV];
        var vBase = new float[VV];
        float seed = body.terrainSeed;
        float ox = Mathf.Repeat(seed * 0.0137f, 1f) * 500f + 11.3f, oz = Mathf.Repeat(seed * 0.0291f, 1f) * 500f + 47.9f;
        const float WarpBig = 0.42f, WarpSmall = 0.16f;

        for (int vz = 0; vz < V; vz++)
            for (int vx = 0; vx < V; vx++)
            {
                int vi = vz * V + vx;
                float mx = vx * tm, mz = vz * tm;
                float u = mx / BattlefieldScale.CellMetres - half, v = mz / BattlefieldScale.CellMetres - half;
                vBase[vi] = CatmullRom(lat, L, u + radius + pad, v + radius + pad);

                // Blended terrain: through a warped position (§3.3).
                float wu = (P(mx / 23f + ox, mz / 23f + oz) - 0.5f) * WarpBig + (P(mx / 7.3f + oz, mz / 7.3f + ox) - 0.5f) * WarpSmall;
                float wv = (P(mx / 23f + oz + 91f, mz / 23f + ox + 13f) - 0.5f) * WarpBig + (P(mx / 7.3f + 51f, mz / 7.3f + 77f) - 0.5f) * WarpSmall;
                var cw = d.Locate(u + wu, v + wv, out float wfx, out float wfy);
                var bcw = GetCell(d, s, cw, seaElev, anySea);
                var type = bcw.tile != null ? SphereGrid.TypeAtPoint(bcw.tile, wfx, wfy) : TerrainType.Barren;
                vType[vi] = type;
                vCelsius[vi] = bcw.celsius;
                var lk = LookOf(type);
                chRoll[vi] = lk.roll; chCrag[vi] = lk.crag; chRipple[vi] = lk.ripple; chFlat[vi] = lk.flat;
                chLava[vi] = lk.lava; chWater[vi] = lk.water; chDepth[vi] = lk.water * lk.depth;
                if (seaLat != null && IsOpenSea(type))
                {
                    float sd = Mathf.Max(0f, CatmullRom(seaLat, L, u + radius + pad, v + radius + pad));
                    // Open sea: the real depth (never less than a few metres, so the coast still drops off);
                    // reefs stay shallow shelves.
                    chDepth[vi] = type == TerrainType.Reef ? Mathf.Clamp(sd * 0.3f, 1.4f, 6f) : Mathf.Max(4f, sd);
                    chSea[vi] = 1f;
                    if (type == TerrainType.Reef) chReef[vi] = 1f;
                }

                // Built things: crisp, unwarped, in the cell's own frame.
                var cu = d.Locate(u, v, out float fx, out float fy);
                BattlefieldStructures.PaintAt(d, plan, d.Key(cu), fx, fy, out var paint, out _, out float built, out float carve);
                vPaint[vi] = paint; vBuilt[vi] = built; vCarve[vi] = carve;
            }
        float tSample = (float)sw.Elapsed.TotalMilliseconds;

        // ---- 5. blend the style channels across edges ----
        var tmp = new float[VV];
        foreach (var ch in new[] { chRoll, chCrag, chRipple, chFlat, chLava, chWater, chDepth, chSea, chReef })
        {
            BoxBlur(ch, tmp, V, 3); BoxBlur(ch, tmp, V, 3);
        }
        BoxBlur(vBuilt, tmp, V, 2);

        // ---- 6. heights ----
        d.height = new float[VV];
        d.waterY = new float[VV];
        float dunesA = Mathf.Repeat(seed * 0.71f, 1f) * Mathf.PI, ca = Mathf.Cos(dunesA), sa = Mathf.Sin(dunesA);
        for (int vz = 0; vz < V; vz++)
            for (int vx = 0; vx < V; vx++)
            {
                int vi = vz * V + vx;
                float mx = vx * tm + ox * 3f, mz = vz * tm + oz * 3f;
                float roll = (Fbm(mx / 80f, mz / 80f) - 0.5f) * 2f * chRoll[vi];
                float crag = (Ridge(mx / 45f, mz / 45f) * 0.75f + Ridge(mx / 17f + 5f, mz / 17f + 9f) * 0.35f - 0.3f) * chCrag[vi];
                float ripple = 0f;
                if (chRipple[vi] > 0.01f)
                {
                    float w = Mathf.Sin((mx * ca + mz * sa) / 6f + P(mx / 40f, mz / 40f) * 6f) * 0.5f + 0.5f;
                    ripple = (w * w - 0.4f) * chRipple[vi];
                }
                float micro = (P(mx / 5f, mz / 5f) - 0.5f) * 0.5f;
                float keep = (1f - Mathf.Clamp01(chFlat[vi])) * (1f - Mathf.Clamp01(vBuilt[vi])) * (1f - Mathf.Clamp01(chLava[vi]));
                float b = vBase[vi];
                float land = b + (roll + crag + ripple + micro) * keep - chLava[vi] * 1.2f - vCarve[vi] + chFlat[vi] * 0.2f;
                float wf = Mathf.Clamp01(chWater[vi]);
                float depth = wf > 1e-3f ? chDepth[vi] / wf : 0f;
                float bed = b - depth;
                float sea = Mathf.Clamp01(chSea[vi]);
                if (sea > 0.01f)
                {
                    bed += SeabedDetail(mx, mz, depth, Mathf.Clamp01(chReef[vi]), ca, sa) * sea;
                    if (sea > 0.5f) bed = Mathf.Min(bed, b - 0.4f);   // reef tops and ridges stay under
                }
                d.height[vi] = Mathf.Lerp(land, bed, wf);
                d.waterY[vi] = wf > 0.01f ? b - (1f - wf) * 1f : float.NaN;
            }
        float tHeight = (float)sw.Elapsed.TotalMilliseconds;

        // ---- 7. tiles: blended type, owning cell, flags ----
        int TT = d.tilesX * d.tilesX;
        d.tileType = new TerrainType[TT];
        d.tileCell = new int[TT];
        d.tileFlags = new byte[TT];
        for (int tz = 0; tz < d.tilesX; tz++)
            for (int tx = 0; tx < d.tilesX; tx++)
            {
                int ti = tz * d.tilesX + tx;
                float mx = (tx + 0.5f) * tm, mz = (tz + 0.5f) * tm;
                float u = mx / BattlefieldScale.CellMetres - half, v = mz / BattlefieldScale.CellMetres - half;
                float wu = (P(mx / 23f + ox, mz / 23f + oz) - 0.5f) * WarpBig + (P(mx / 7.3f + oz, mz / 7.3f + ox) - 0.5f) * WarpSmall;
                float wv = (P(mx / 23f + oz + 91f, mz / 23f + ox + 13f) - 0.5f) * WarpBig + (P(mx / 7.3f + 51f, mz / 7.3f + 77f) - 0.5f) * WarpSmall;
                var cw = d.Locate(u + wu, v + wv, out float wfx, out float wfy);
                var bcw = GetCell(d, s, cw, seaElev, anySea);
                var type = bcw.tile != null ? SphereGrid.TypeAtPoint(bcw.tile, wfx, wfy) : TerrainType.Barren;
                d.tileType[ti] = type;
                d.tileCell[ti] = d.Key(cw);
                var cu = d.Locate(u, v, out float fx, out float fy);
                BattlefieldStructures.PaintAt(d, plan, d.Key(cu), fx, fy, out _, out byte flags, out _, out _);
                // Water: the ground under the surface (swamp pools too), or a water terrain.
                int v00 = tz * V + tx;
                float wy = d.waterY[v00];
                float gy = (d.height[v00] + d.height[v00 + 1] + d.height[v00 + V] + d.height[v00 + V + 1]) * 0.25f;
                if (GroundTerrainRules.IsWater(type) || (!float.IsNaN(wy) && wy > gy + 0.15f)) flags |= (byte)BattlefieldData.TileFlag.Water;
                if (IsLava(type)) flags |= (byte)BattlefieldData.TileFlag.Lava;
                d.tileFlags[ti] = flags;
            }
        float tTiles = (float)sw.Elapsed.TotalMilliseconds;

        // ---- 8. structures and props ----
        var res = new Result { data = d, instancer = new BattlefieldInstancer() };
        res.instancer.Begin();
        // Vegetation (2026-12-18): the world's palette and wind; trees, plants and rocks go here, grass streams.
        int vegSeed = Mathf.RoundToInt(Mathf.Repeat(seed, 1000f) * 1000f);
        res.instancer.vegetation = BattlefieldVegetation.ForField(d, vegSeed + 11);
        var vegPal = res.instancer.vegetation.Pal;
        BattlefieldGround.AlienGround = vegPal.alien ? new Color(vegPal.alienGrass.r, vegPal.alienGrass.g, vegPal.alienGrass.b, 0.55f) : new Color(0f, 0f, 0f, 0f);
        double libBefore = VegetationLibrary.BuildMs;
        d.structureCells = plan.plots.Count + plan.roadHalf.Count;
        d.structureCount = BattlefieldStructures.Generate(d, plan, res.instancer);
        d.propCount = BattlefieldProps.ScatterAll(d, res.instancer, Mathf.RoundToInt(Mathf.Repeat(seed, 1000f) * 1000f));
        if (openSea) res.seabed = BattlefieldSeabed.Generate(d, seaSites, res.instancer, Mathf.RoundToInt(Mathf.Repeat(seed, 1000f) * 1000f) + 5);
        res.instancer.Seal();
        float tProps = (float)sw.Elapsed.TotalMilliseconds;
        double libMs = VegetationLibrary.BuildMs - libBefore;

        // ---- 9. colours and meshes ----
        var colours = new Color[VV];
        var normals = new Vector3[VV];
        for (int vz = 0; vz < V; vz++)
            for (int vx = 0; vx < V; vx++)
            {
                int vi = vz * V + vx;
                float hl = d.height[vz * V + Mathf.Max(0, vx - 1)], hr = d.height[vz * V + Mathf.Min(V - 1, vx + 1)];
                float hd = d.height[Mathf.Max(0, vz - 1) * V + vx], hu = d.height[Mathf.Min(V - 1, vz + 1) * V + vx];
                var n = new Vector3(hl - hr, 2f * tm, hd - hu).normalized;
                normals[vi] = n;
                colours[vi] = VertexColour(d, vi, vx, vz, vType[vi], vCelsius[vi], vPaint[vi], chLava[vi], n.y, ox, oz, chSea[vi]);
            }
        res.root = new GameObject("Battlefield");
        res.root.transform.position = d.origin;
        BuildMeshes(res, colours, normals);
        // Surface detail weights for Battlefield/Terrain (grass, sand, cracks, snow, litter, mud, rock...).
        var paintA = new float[VV];
        for (int i = 0; i < VV; i++) paintA[i] = vPaint[i].a;
        BattlefieldGround.ApplyDetail(res, vType, vCelsius, normals, paintA, ox, oz);
        float tMesh = (float)sw.Elapsed.TotalMilliseconds;

        if (res.seabed != null) BattlefieldSeabed.ApplyGlobals(d);
        d.buildMs = tMesh;
        d.summary = d.Describe();
        d.timing = $"gather {tGather:F0} ms, sample {tSample - tGather:F0}, heights {tHeight - tSample:F0}, tiles {tTiles - tHeight:F0}, " +
                   $"structures+props {tProps - tTiles:F0} (new plant/rock meshes {libMs:F0}), meshes+surface {tMesh - tProps:F0}";
        Debug.Log($"[Battlefield] {body.name} at ({cx},{cy}) r={radius}: {d.regionCells.Count} region cells ({d.cells.Count} read), " +
                  $"{d.tilesX}x{d.tilesX} tiles, {d.structureCount} structure parts on {d.structureCells} cells, {d.propCount} props, " +
                  $"{res.instancer.Count} instances in {res.instancer.Batches} batches" +
                  $". Vegetation: {res.instancer.vegetation.Describe()}" + (d.hasSea ? $", sea to {d.maxSeaDepth:F0} m ({d.seabedParts} seabed parts, {res.seabed.SwayCount} plants, {res.seabed.vents.Count} vents)" : "") + $". Built in {tMesh:F0} ms ({d.timing}). Ground: {d.summary}");
        return res;
    }

    // ---- cells ---------------------------------------------------------------------------------

    static BattlefieldCell MakeCell(BattlefieldData d, PlanetSurface s, Vector2Int c)
    {
        int key = d.Key(c);
        if (d.cells.TryGetValue(key, out var have)) return have;
        int W = d.gridW, H = d.gridH;
        var bc = new BattlefieldCell
        {
            cell = c,
            tile = s.tiles[c.x, c.y],
            centre = d.Project(SphereGrid.CellDir(W, H, c.x, c.y)),
        };
        bc.axisX = d.Project(SphereGrid.PointDir(W, H, c.x + 1f, c.y + 0.5f, c.x, c.y)) - d.Project(SphereGrid.PointDir(W, H, c.x, c.y + 0.5f, c.x, c.y));
        bc.axisY = d.Project(SphereGrid.PointDir(W, H, c.x + 0.5f, c.y + 1f, c.x, c.y)) - d.Project(SphereGrid.PointDir(W, H, c.x + 0.5f, c.y, c.x, c.y));
        float lim = d.HalfCells + 0.6f;
        bc.inRegion = Mathf.Abs(bc.centre.x) <= lim && Mathf.Abs(bc.centre.y) <= lim;
        try { bc.celsius = PlanetTemperature.CelsiusAt(d.body, c.x, c.y); } catch { bc.celsius = 15f; }
        d.cells[key] = bc;
        return bc;
    }

    /// A cell met only by a lookup (never by the BFS): made on demand with its height.
    static BattlefieldCell GetCell(BattlefieldData d, PlanetSurface s, Vector2Int c, float seaElev, bool anySea)
    {
        if (d.cells.TryGetValue(d.Key(c), out var bc)) return bc;
        bc = MakeCell(d, s, c);
        bc.surfaceHeight = SurfaceHeight(bc, seaElev, anySea);
        return bc;
    }

    static float SurfaceHeight(BattlefieldCell bc, float seaElev, bool anySea)
    {
        var t = bc.tile;
        if (t == null) return 0f;
        float h = (t.elevation - seaElev) * BattlefieldScale.ReliefMetres;
        if (IsSea(t.type)) return 0f;
        if (t.type == TerrainType.Lake || t.type == TerrainType.River) return anySea ? Mathf.Max(h, 0f) : h;
        return anySea ? Mathf.Max(h, 0.8f) : h;
    }

    // ---- the seabed -----------------------------------------------------------------------------

    /// Metres of water over an open-sea cell from how far its elevation sits below sea level (elevation
    /// units): a few metres at the waterline, ~40 m at 0.02 under, ~150 m at 0.1, ~210 m at 0.2, and the
    /// lowest basins fall away into trenches (to ~450 m). Shallower than the globe's 12 km/unit readout
    /// on purpose: a battle field is under a kilometre across, and a 1 km hole would just be black.
    public static float SeaDepthMetres(float below)
    {
        below = Mathf.Max(0f, below);
        float m = 4f + 260f * (1f - Mathf.Exp(-below / 0.12f));
        if (below > 0.2f) m += Mathf.Min((below - 0.2f) * 600f, 190f);
        return m;
    }

    /// The sea-depth lattice (one point per cell, the same lattice as the heights): each open-sea point's
    /// SeaDepthMetres, capped by a continental shelf that deepens with distance from the nearest land point
    /// (1 cell out ~22 m, 2 ~60 m, 3 ~115 m), then smoothed. Land (and ice) points are 0. The lattice is
    /// the local flat frame, so stepping i +/- 1 here is fine (it is not the cube-sphere atlas).
    static float[] SeaDepthLattice(BattlefieldCell[] cells, int L, float seaElev)
    {
        var raw = new float[L * L];
        var dist = new float[L * L];
        const float Far = 1e6f;
        for (int k = 0; k < raw.Length; k++)
        {
            var t = cells[k] != null ? cells[k].tile : null;
            bool sea = t != null && IsOpenSea(t.type);
            raw[k] = sea ? SeaDepthMetres(seaElev - t.elevation) : 0f;
            if (sea && t.type == TerrainType.Reef) raw[k] = Mathf.Min(raw[k], 6f);
            dist[k] = sea ? Far : 0f;
        }
        // Chamfer distance transform (two passes, 1 / 1.414) to the nearest land point.
        const float D1 = 1f, D2 = 1.4142f;
        for (int j = 0; j < L; j++)
            for (int i = 0; i < L; i++)
            {
                int k = j * L + i; float v = dist[k];
                if (i > 0) v = Mathf.Min(v, dist[k - 1] + D1);
                if (j > 0) v = Mathf.Min(v, dist[k - L] + D1);
                if (i > 0 && j > 0) v = Mathf.Min(v, dist[k - L - 1] + D2);
                if (i < L - 1 && j > 0) v = Mathf.Min(v, dist[k - L + 1] + D2);
                dist[k] = v;
            }
        for (int j = L - 1; j >= 0; j--)
            for (int i = L - 1; i >= 0; i--)
            {
                int k = j * L + i; float v = dist[k];
                if (i < L - 1) v = Mathf.Min(v, dist[k + 1] + D1);
                if (j < L - 1) v = Mathf.Min(v, dist[k + L] + D1);
                if (i < L - 1 && j < L - 1) v = Mathf.Min(v, dist[k + L + 1] + D2);
                if (i > 0 && j < L - 1) v = Mathf.Min(v, dist[k + L - 1] + D2);
                dist[k] = v;
            }
        for (int k = 0; k < raw.Length; k++)
        {
            if (raw[k] <= 0f) continue;
            float dd = dist[k];
            if (dd >= Far * 0.5f) continue;                       // no land anywhere near: open ocean
            float shelf = 3f + 10f * dd + 9f * dd * dd;
            raw[k] = Mathf.Min(raw[k], shelf);
        }
        return Smooth3(raw, L);
    }

    /// Relief of the sea floor (metres, added to the bed) at depth D: sand ripples in the shallows, rock
    /// outcrops from ~15 m, broad silt swells offshore, canyon-like trenches in the deep, and stepped reef
    /// shelves where `reef` (0..1). The vertex grid is 2 m, so ripples are ~8 m long (finer would alias).
    static float SeabedDetail(float mx, float mz, float D, float reef, float ca, float sa)
    {
        float sand = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(4f, 25f, D));
        float rock = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(15f, 70f, D));
        float deep = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(90f, 220f, D));
        float h = 0f;
        if (sand > 0.01f)
        {
            float w = Mathf.Sin((mx * ca + mz * sa) / 1.3f + P(mx / 30f, mz / 30f) * 5f) * 0.5f + 0.5f;
            h += (w * w - 0.35f) * 0.5f * sand;
        }
        if (rock > 0.01f)
            h += (Ridge(mx / 38f, mz / 38f) * 0.8f + Ridge(mx / 14f + 3f, mz / 14f + 7f) * 0.35f - 0.45f) * rock * Mathf.Min(D * 0.15f, 14f);
        h += (Fbm(mx / 140f + 3.1f, mz / 140f + 8.3f) - 0.5f) * 2f * Mathf.Min(D * 0.12f, 20f) * (1f - sand);
        if (deep > 0.01f)
        {
            float r = Ridge(mx / 160f + 11f, mz / 160f + 5f);
            h -= r * r * r * deep * Mathf.Min(D * 0.4f, 80f);
        }
        if (reef > 0.01f)
        {
            float q = Fbm(mx / 22f + 1.7f, mz / 22f + 4.2f) * 4f;
            float step = Mathf.Floor(q) + Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.75f, 1f, q - Mathf.Floor(q)));
            h += (step / 4f - 0.5f) * 3.2f * reef;
        }
        return h;
    }

    /// The colour of the open-sea floor: pale rippled sand in the shallows (with darker sea-grass meadows),
    /// grey-green silt offshore, dark ooze in the deep; reefs warm, patchy coral pinks.
    static Color SeabedColour(float depth, bool reef, float vary, float mx, float mz, float ripple)
    {
        var sand = new Color(0.72f, 0.65f, 0.48f) * (0.92f + 0.16f * ripple);
        var silt = new Color(0.38f, 0.39f, 0.34f);
        var ooze = new Color(0.25f, 0.26f, 0.26f);
        var c = Color.Lerp(sand, silt, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(10f, 70f, depth)));
        c = Color.Lerp(c, ooze, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(120f, 260f, depth)));
        float meadow = P(mx / 26f + 5.5f, mz / 26f + 2.5f);
        if (depth < 18f && meadow > 0.58f) c = Color.Lerp(c, new Color(0.30f, 0.36f, 0.20f), Mathf.Clamp01((meadow - 0.58f) * 6f) * 0.7f);
        if (reef)
        {
            var coral = Color.Lerp(new Color(0.70f, 0.55f, 0.44f), new Color(0.62f, 0.42f, 0.50f), P(mx / 9f + 1.3f, mz / 9f + 7.1f));
            c = Color.Lerp(c, coral, 0.75f);
        }
        c *= 0.9f + 0.2f * vary;
        c.a = 1f;
        return c;
    }

    // ---- interpolation and filters --------------------------------------------------------------

    static float[] Smooth3(float[] a, int n)
    {
        var o = new float[a.Length];
        for (int j = 0; j < n; j++)
            for (int i = 0; i < n; i++)
            {
                float sum = 0f, wsum = 0f;
                for (int dj = -1; dj <= 1; dj++)
                    for (int di = -1; di <= 1; di++)
                    {
                        int x = Mathf.Clamp(i + di, 0, n - 1), y = Mathf.Clamp(j + dj, 0, n - 1);
                        float w = (di == 0 ? 2f : 1f) * (dj == 0 ? 2f : 1f);
                        sum += a[y * n + x] * w; wsum += w;
                    }
                o[j * n + i] = sum / wsum;
            }
        return o;
    }

    static float CR(float p0, float p1, float p2, float p3, float t)
    {
        float t2 = t * t, t3 = t2 * t;
        return 0.5f * (2f * p1 + (-p0 + p2) * t + (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 + (-p0 + 3f * p1 - 3f * p2 + p3) * t3);
    }

    /// Catmull-Rom over an n x n lattice at fractional (x, y).
    static float CatmullRom(float[] a, int n, float x, float y)
    {
        int ix = Mathf.FloorToInt(x), iy = Mathf.FloorToInt(y);
        float fx = x - ix, fy = y - iy;
        float r0 = 0, r1 = 0, r2 = 0, r3 = 0;
        for (int k = -1; k <= 2; k++)
        {
            int yy = Mathf.Clamp(iy + k, 0, n - 1) * n;
            float row = CR(a[yy + Mathf.Clamp(ix - 1, 0, n - 1)], a[yy + Mathf.Clamp(ix, 0, n - 1)],
                           a[yy + Mathf.Clamp(ix + 1, 0, n - 1)], a[yy + Mathf.Clamp(ix + 2, 0, n - 1)], fx);
            if (k == -1) r0 = row; else if (k == 0) r1 = row; else if (k == 1) r2 = row; else r3 = row;
        }
        return CR(r0, r1, r2, r3, fy);
    }

    /// Separable box blur in place (n x n grid), radius r.
    static void BoxBlur(float[] a, float[] tmp, int n, int r)
    {
        float inv = 1f / (2 * r + 1);
        for (int y = 0; y < n; y++)
        {
            int row = y * n;
            float sum = 0f;
            for (int k = -r; k <= r; k++) sum += a[row + Mathf.Clamp(k, 0, n - 1)];
            for (int x = 0; x < n; x++)
            {
                tmp[row + x] = sum * inv;
                sum += a[row + Mathf.Min(n - 1, x + r + 1)] - a[row + Mathf.Max(0, x - r)];
            }
        }
        for (int x = 0; x < n; x++)
        {
            float sum = 0f;
            for (int k = -r; k <= r; k++) sum += tmp[Mathf.Clamp(k, 0, n - 1) * n + x];
            for (int y = 0; y < n; y++)
            {
                a[y * n + x] = sum * inv;
                sum += tmp[Mathf.Min(n - 1, y + r + 1) * n + x] - tmp[Mathf.Max(0, y - r) * n + x];
            }
        }
    }

    // ---- colour --------------------------------------------------------------------------------

    static Color VertexColour(BattlefieldData d, int vi, int vx, int vz, TerrainType type, float celsius, Color paint, float lava, float ny, float ox, float oz, float sea)
    {
        float tm = BattlefieldScale.TileMetres;
        float mx = vx * tm, mz = vz * tm;
        // 2026-12-18: each biome's own mixed ground colours, bedrock showing through on outcrops.
        Color c = BattlefieldGround.BaseColour(type, mx, mz, ox, oz, GroundColour(type));
        float vary = P(mx / 12f + oz, mz / 12f + ox);
        c *= 0.92f + 0.16f * vary;
        if (BattlefieldGround.OutcropTerrain(type))
        {
            float o = BattlefieldGround.Outcrop(mx, mz, ox, oz);
            if (o > 0f) c = Color.Lerp(c, new Color(0.47f, 0.45f, 0.42f) * (0.85f + 0.3f * vary), o * 0.85f);
        }

        // Under water: the bed, sandy at the shore and darkening with depth.
        float wy = d.waterY[vi];
        if (!float.IsNaN(wy))
        {
            float depth = wy - d.height[vi];
            if (depth > 0f)
            {
                var bed = Color.Lerp(new Color(0.62f, 0.56f, 0.40f), new Color(0.22f, 0.26f, 0.24f), Mathf.Clamp01(depth / 6f));
                if (sea > 0.01f)
                {
                    // The open sea floor (seen from under the water as well as through it).
                    float ripple = Mathf.Sin(mx * 0.77f + mz * 0.31f + P(mx / 30f, mz / 30f) * 5f) * 0.5f + 0.5f;
                    bed = Color.Lerp(bed, SeabedColour(depth, type == TerrainType.Reef, vary, mx + ox * 3f, mz + oz * 3f, ripple), Mathf.Clamp01(sea * 1.5f));
                }
                c = Color.Lerp(c, bed, Mathf.Clamp01(depth * 2f));
            }
        }

        // Steep ground shows rock.
        float slope = 1f - ny;   // 0 flat .. ~0.3 at 45°
        var rock = new Color(0.42f, 0.40f, 0.38f) * (0.85f + 0.3f * vary);
        if (!IsLava(type)) c = Color.Lerp(c, rock, Mathf.Clamp01((slope - 0.12f) * 5f));

        // Snow on cold ground (flat parts first).
        if (celsius < -3f && !GroundTerrainRules.IsWater(type) && !IsLava(type))
        {
            float snow = Mathf.Clamp01((-3f - celsius) / 10f) * Mathf.Clamp01(1.2f - slope * 4f);
            c = Color.Lerp(c, new Color(0.90f, 0.92f, 0.95f), snow * 0.85f);
        }

        // Roads, plazas, crop rows.
        if (paint.a > 0f) c = Color.Lerp(c, new Color(paint.r, paint.g, paint.b) * (0.94f + 0.12f * vary), paint.a);

        // Lava: glowing channels under a broken dark crust (alpha = emission).
        float emit = 0f;
        if (lava > 0.3f && paint.a < 0.5f)
        {
            float crack = Ridge(mx / 9f + ox, mz / 9f + oz);
            float glow = Mathf.Clamp01((lava - 0.3f) * 1.6f) * Mathf.Clamp01(crack * 1.6f - 0.2f);
            c = Color.Lerp(c, new Color(1f, 0.42f, 0.08f), glow);
            emit = glow;
        }
        c.a = emit;
        return c;
    }

    // ---- meshes --------------------------------------------------------------------------------

    static void BuildMeshes(Result res, Color[] colours, Vector3[] normals)
    {
        var d = res.data;
        int V = d.vertsX, CT = BattlefieldScale.ChunkTiles;
        float tm = BattlefieldScale.TileMetres;

        var terrainShader = Resources.Load<Shader>("Shaders/BattlefieldTerrain");
        var terrainMat = new Material(terrainShader != null ? terrainShader : Shader.Find("Universal Render Pipeline/Lit")) { name = "BattlefieldTerrain" };
        res.materials.Add(terrainMat);
        var waterShader = Resources.Load<Shader>("Shaders/BattlefieldWater");
        Material waterMat = null;
        if (waterShader != null)
        {
            waterMat = new Material(waterShader) { name = "BattlefieldWater" };
            res.materials.Add(waterMat);
            // Alien seas (methane, ammonia, sulphur...) take the world's sea colour; Earth-like seas keep the
            // tuned turquoise-to-navy look.
            if (d.hasSea && d.alienSea)
            {
                var sc = d.seaColor;
                waterMat.SetColor("_ShallowColor", new Color(Mathf.Min(1f, sc.r * 1.8f + 0.08f), Mathf.Min(1f, sc.g * 1.8f + 0.08f), Mathf.Min(1f, sc.b * 1.8f + 0.08f), 0.35f));
                waterMat.SetColor("_DeepColor", new Color(sc.r * 0.45f, sc.g * 0.45f, sc.b * 0.45f, 0.95f));
            }
        }

        var pos = new List<Vector3>(); var nor = new List<Vector3>(); var col = new List<Color>(); var tri = new List<int>();
        for (int cz = 0; cz < d.tilesX; cz += CT)
            for (int cxk = 0; cxk < d.tilesX; cxk += CT)
            {
                int nx = Mathf.Min(CT, d.tilesX - cxk), nz = Mathf.Min(CT, d.tilesX - cz);
                pos.Clear(); nor.Clear(); col.Clear(); tri.Clear();
                for (int z = 0; z <= nz; z++)
                    for (int x = 0; x <= nx; x++)
                    {
                        int vi = (cz + z) * V + (cxk + x);
                        pos.Add(new Vector3((cxk + x) * tm, d.height[vi], (cz + z) * tm));
                        nor.Add(normals[vi]); col.Add(colours[vi]);
                    }
                int row = nx + 1;
                for (int z = 0; z < nz; z++)
                    for (int x = 0; x < nx; x++)
                    {
                        int a = z * row + x, b = a + 1, c = a + row, e = c + 1;
                        tri.Add(a); tri.Add(c); tri.Add(e);
                        tri.Add(a); tri.Add(e); tri.Add(b);
                    }
                var mesh = new Mesh { name = $"BattlefieldChunk_{cxk}_{cz}" };
                mesh.SetVertices(pos); mesh.SetNormals(nor); mesh.SetColors(col); mesh.SetTriangles(tri, 0);
                mesh.RecalculateBounds();
                res.meshes.Add(mesh);
                var go = new GameObject(mesh.name);
                go.transform.SetParent(res.root.transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = terrainMat;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                mr.receiveShadows = true;

                if (waterMat == null) continue;
                // Water: only the quads where any corner has a water surface.
                pos.Clear(); nor.Clear(); col.Clear(); tri.Clear();
                var remap = new Dictionary<int, int>();
                for (int z = 0; z < nz; z++)
                    for (int x = 0; x < nx; x++)
                    {
                        int v00 = (cz + z) * V + (cxk + x);
                        int[] corners = { v00, v00 + V, v00 + V + 1, v00 + 1 };
                        bool any = false;
                        foreach (int k in corners) if (!float.IsNaN(d.waterY[k]) && d.waterY[k] > d.height[k] - 0.05f) { any = true; break; }
                        if (!any) continue;
                        int[] idx = new int[4];
                        for (int q = 0; q < 4; q++)
                        {
                            int k = corners[q];
                            if (!remap.TryGetValue(k, out int at))
                            {
                                at = pos.Count; remap[k] = at;
                                float wy = float.IsNaN(d.waterY[k]) ? d.height[k] - 0.3f : d.waterY[k];
                                int gx = k % V, gz = k / V;
                                pos.Add(new Vector3(gx * tm, wy, gz * tm));
                                nor.Add(Vector3.up);
                                col.Add(new Color(1f, 1f, 1f, Mathf.Clamp01((wy - d.height[k]) / 7f)));
                            }
                            idx[q] = at;
                        }
                        tri.Add(idx[0]); tri.Add(idx[1]); tri.Add(idx[2]);
                        tri.Add(idx[0]); tri.Add(idx[2]); tri.Add(idx[3]);
                    }
                if (tri.Count == 0) continue;
                var wm = new Mesh { name = $"BattlefieldWater_{cxk}_{cz}" };
                wm.SetVertices(pos); wm.SetNormals(nor); wm.SetColors(col); wm.SetTriangles(tri, 0);
                wm.RecalculateBounds();
                res.meshes.Add(wm);
                var wgo = new GameObject(wm.name);
                wgo.transform.SetParent(res.root.transform, false);
                wgo.AddComponent<MeshFilter>().sharedMesh = wm;
                var wmr = wgo.AddComponent<MeshRenderer>();
                wmr.sharedMaterial = waterMat;
                wmr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
    }
}
