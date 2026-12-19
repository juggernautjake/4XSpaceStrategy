using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// TERRAIN RELIEF ON THE LANDED GLOBE (2026-12-19, docs/surface-view.md "Terrain relief").
///
/// While the surface camera is on a world, its globe swaps the smooth sphere for a DISPLACED mesh: mountains,
/// hills and highlands stand up, valleys and coasts run down to the sea, and every sea, lake and river is
/// held perfectly flat at its water level. Away from the surface view the globe keeps its smooth LOD spheres.
///
/// THE HEIGHT FIELD (ReliefField.Height, in CELLS above the sea sphere, radius 0.5 in mesh space):
///   - Per cell a centre height from the tile's elevation above the world's sea level and its type
///     (Mountains / Volcano tall, Highlands / Hills raised, beaches / swamps / salt flats low, canyons and
///     craters sunk), and a roughness (noise amplitude).
///   - Per cell CORNER the mean of the cells meeting there (SphereGrid.CornerCells, so seams and cube
///     vertices agree), except that a corner touching water takes the lowest water level there: the shore
///     is exactly at the water's level and the water cell is flat.
///   - Inside a cell: bilinear between its four corners plus a bump toward its own centre value
///     (16 fx(1-fx) fy(1-fy), zero on every edge), so the surface is continuous across cells and seams.
///   - Ridged 3D noise (by direction, so seamless) times the roughness, faded out toward the shore.
///   - BUILDING PADS: every footprint cell (placed or queued) is flattened to its building's mean ground
///     height, blended back to the raw terrain only along the building's outer edges, so a building stands
///     level and SurfaceBuildings3D sets it exactly at CellRise.
///   - Capped at MaxRiseCells (0.65: under the cloud deck). SurfaceCamera climbs along its view line when
///     the ground under it comes within a quarter cell (GlobeSurface.GroundRise), so it never enters a hill.
///
/// THE MESH: a cube-sphere grid (same face table as SphereGrid, so on cube worlds the vertices fall on the
/// cell edges) with S vertices per cell (2 Low .. 4 High+, at most 320 per face side), normals from
/// central differences over a one-vertex border taken on the neighbouring faces, so no lighting seam. Built
/// on a worker thread from a snapshot of the tiles; the globe keeps its sphere until the mesh is ready.
/// The direction from the centre is unchanged by the displacement, so PlanetSurface.shader's cell lookup,
/// the grid lines, marks, hover and cut corners all sit on the relief without change.
public sealed class ReliefField
{
    public int w, h;
    public bool cube;
    /// Cells per radian of arc, and mesh units (sphere radius 0.5) per cell.
    public float cpr, unit;
    public float[] hc, rough;          // per cell
    public byte[] water;               // per cell: 1 = water (flat at its level hc)
    public float[] cH, cR;             // per cell corner (4 per cell: SW, SE, NW, NE)
    public float[] padH;               // per cell: building pad height, NaN = none
    public byte[] padOpen;             // bits 0-3: open side (E, N, W, S); bits 4-7: open corner (SW, SE, NW, NE)
    public Vector3 seedOff;
    public float maxCells;             // highest point (cells), for ray marching

    /// Highest any ground may stand, in cells (see the class comment on the camera floor).
    public const float MaxRiseCells = 0.65f;   // about the cloud deck on a 183-wide world (1.018 x radius); clouds fade out while landed
    /// Roughness below this gets no noise (plains, forests); full noise from 0.01 above it.
    public const float NoiseFrom = 0.012f;

    /// Ground height in CELLS above the sea sphere at a body-local direction.
    public float Height(Vector3 dir)
    {
        Vector2 g = SphereGrid.GridPos(w, h, dir);
        int x = Mathf.Clamp((int)Mathf.Floor(g.x), 0, w - 1), y = Mathf.Clamp((int)Mathf.Floor(g.y), 0, h - 1);
        float fx = Mathf.Clamp01(g.x - x), fy = Mathf.Clamp01(g.y - y);
        return HeightIn(x, y, fx, fy, dir);
    }

    public float HeightIn(int x, int y, float fx, float fy, Vector3 dir)
    {
        int i = y * w + x, k = i * 4;
        float bump = 16f * fx * (1f - fx) * fy * (1f - fy);
        float c0 = cH[k], c1 = cH[k + 1], c2 = cH[k + 2], c3 = cH[k + 3];
        float H = Lerp(Lerp(c0, c1, fx), Lerp(c2, c3, fx), fy) + (hc[i] - (c0 + c1 + c2 + c3) * 0.25f) * bump;
        if (water[i] == 0)
        {
            float r0 = cR[k], r1 = cR[k + 1], r2 = cR[k + 2], r3 = cR[k + 3];
            float r = Lerp(Lerp(r0, r1, fx), Lerp(r2, r3, fx), fy) + (rough[i] - (r0 + r1 + r2 + r3) * 0.25f) * bump;
            // Noise only where the ground is rough (r ramps it in from NoiseFrom, so flat lands skip the cost
            // and nothing steps), faded out toward the shore.
            float rk = (r - NoiseFrom) * 100f;
            if (rk > 0f)
            {
                float shore = H / 0.05f; shore = shore < 0f ? 0f : shore > 1f ? 1f : shore;
                H += r * (rk > 1f ? 1f : rk) * (Ridged(dir * (cpr * 1.1f) + seedOff) - 0.33f) * shore;
            }
            if (H < 0f) H = 0f;
            if (padH != null)
            {
                float ph = padH[i];
                if (!float.IsNaN(ph))
                {
                    int o = padOpen[i];
                    float e = 1f;
                    if ((o & 1) != 0) e = Mathf.Min(e, 1f - fx);
                    if ((o & 2) != 0) e = Mathf.Min(e, 1f - fy);
                    if ((o & 4) != 0) e = Mathf.Min(e, fx);
                    if ((o & 8) != 0) e = Mathf.Min(e, fy);
                    for (int c = 0; c < 4; c++)
                        if ((o & (16 << c)) != 0)
                        {
                            float dx = fx - (c & 1), dy = fy - (c >> 1);
                            e = Mathf.Min(e, Mathf.Sqrt(dx * dx + dy * dy));
                        }
                    float m = Mathf.Clamp01((e - 0.04f) / 0.2f);
                    m = m * m * (3f - 2f * m);
                    H += (ph - H) * m;
                }
            }
        }
        return H > MaxRiseCells ? MaxRiseCells : H;
    }

    static float Lerp(float a, float b, float t) => a + (b - a) * t;

    // ---- noise: hashed 3D value noise, ridged, 3 octaves (thread-safe, no Unity calls) ----

    static float Hash(int x, int y, int z)
    {
        unchecked
        {
            uint hh = (uint)(x * 374761393 + y * 668265263 + z * 1274126177);
            hh = (hh ^ (hh >> 13)) * 1274126177u;
            hh ^= hh >> 16;
            return (hh & 0xFFFFFF) / 16777215f;
        }
    }

    static float VNoise(float px, float py, float pz)
    {
        float fx0 = Mathf.Floor(px), fy0 = Mathf.Floor(py), fz0 = Mathf.Floor(pz);
        int x = (int)fx0, y = (int)fy0, z = (int)fz0;
        float fx = px - fx0, fy = py - fy0, fz = pz - fz0;
        fx = fx * fx * (3f - 2f * fx); fy = fy * fy * (3f - 2f * fy); fz = fz * fz * (3f - 2f * fz);
        float a = Lerp(Hash(x, y, z), Hash(x + 1, y, z), fx), b = Lerp(Hash(x, y + 1, z), Hash(x + 1, y + 1, z), fx);
        float c = Lerp(Hash(x, y, z + 1), Hash(x + 1, y, z + 1), fx), d = Lerp(Hash(x, y + 1, z + 1), Hash(x + 1, y + 1, z + 1), fx);
        return Lerp(Lerp(a, b, fy), Lerp(c, d, fy), fz);
    }

    /// 0..1, mean about 0.33: sharp ridges, broad valleys.
    static float Ridged(Vector3 p)
    {
        float s = 0f, amp = 1f, norm = 0f;
        for (int o = 0; o < 3; o++)
        {
            float n = 1f - Mathf.Abs(VNoise(p.x, p.y, p.z) * 2f - 1f);
            s += n * n * amp; norm += amp;
            p = p * 2.13f + new Vector3(17.3f, -9.1f, 5.7f);
            amp *= 0.5f;
        }
        return s / norm;
    }
}

public static class GlobeRelief
{
    // ---- what the worker thread needs, copied from the tiles on the main thread ----

    public sealed class Input
    {
        public int w, h, segPerCell, seed;
        public byte[] type;            // TerrainType per cell
        public float[] elev;           // tile elevation per cell
        public int[] group;            // building per cell, -1 none (pads)
        public bool[] wet;             // PlanetTerrainGenerator.IsWater per cell (read here, on the main thread)
    }

    public sealed class Result
    {
        public ReliefField field;
        public Vector3[] pos, nrm;
        public int faceVerts;          // (M+1)^2
        public int m;
        public string error;
    }

    /// Does this world get relief at all? Not giants (no ground), not asteroids (their own rock mesh).
    public static bool Wants(CelestialBody b)
        => b != null && b.surface != null && b.type != CelestialBodyType.GasGiant && !AsteroidMesh.IsAsteroid(b);

    /// Vertices per cell edge for the current graphics quality.
    public static int SegmentsPerCell() { int s = GraphicsQuality.D.sphereSegments; return s <= 40 ? 2 : s <= 80 ? 3 : 4; }

    /// A cheap hash of what the relief depends on: the terrain types and the building footprints.
    public static long Signature(CelestialBody b)
    {
        long sig = 1469598103934665603L;
        unchecked
        {
            var list = SurfaceBuildManager.On(b);
            if (list != null)
                foreach (var p in list) if (p != null) sig = sig * 1099511628211L + (p.type * 7919 + p.x * 131 + p.y * 3 + p.TileCount * 104729 + p.rotation * 17);
            var jobs = SurfaceBuildQueue.Peek(b);
            if (jobs != null)
                foreach (var j in jobs) if (j?.cells != null) foreach (var c in j.cells) sig = sig * 31 + c.x * 7 + c.y * 65537;
        }
        return sig;
    }

    public static Input Capture(CelestialBody b, int segPerCell)
    {
        var s = b.surface;
        int w = s.width, h = s.height;
        var inp = new Input { w = w, h = h, segPerCell = segPerCell, seed = b.id, type = new byte[w * h], elev = new float[w * h], group = new int[w * h], wet = new bool[w * h] };
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                var t = s.tiles[x, y];
                int i = y * w + x;
                inp.type[i] = (byte)(t != null ? t.type : TerrainType.Barren);
                inp.elev[i] = t != null ? t.elevation : 0.5f;
                inp.group[i] = -1;
                inp.wet[i] = PlanetTerrainGenerator.IsWater((TerrainType)inp.type[i]);
            }
        int gid = 0;
        var list = SurfaceBuildManager.On(b);
        if (list != null)
            foreach (var p in list)
            {
                if (p == null) continue;
                List<Vector2Int> fp;
                try { fp = SurfaceBuildingDatabase.Footprint(p); } catch { continue; }
                foreach (var c in fp)
                {
                    int x = SphereGrid.WrapX(s, c.x);
                    if (SphereGrid.Valid(s, x, c.y)) inp.group[c.y * w + x] = gid;
                }
                gid++;
            }
        var jobs = SurfaceBuildQueue.Peek(b);
        if (jobs != null)
            foreach (var j in jobs)
            {
                if (j?.cells == null) continue;
                foreach (var c in j.cells)
                {
                    int x = SphereGrid.WrapX(s, c.x);
                    if (SphereGrid.Valid(s, x, c.y) && inp.group[c.y * w + x] < 0) inp.group[c.y * w + x] = gid;
                }
                gid++;
            }
        return inp;
    }

    // ---- per-cell heights (cells above the sea sphere) ----

    static bool IsSea(TerrainType t) => t == TerrainType.Ocean || t == TerrainType.Reef || t == TerrainType.FrozenSea;

    /// Centre height and roughness of a land cell from its type and its elevation above sea (rel 0..1).
    static void LandShape(TerrainType t, float rel, out float hgt, out float rough)
    {
        hgt = 0.03f + 0.15f * rel;
        rough = 0.01f;   // under ReliefField.NoiseFrom: plains, forests and the like stay smooth
        switch (t)
        {
            case TerrainType.Mountains: hgt += 0.36f; rough = 0.15f; break;
            case TerrainType.Volcano: hgt += 0.4f; rough = 0.06f; break;
            case TerrainType.CryoVolcano: hgt += 0.28f; rough = 0.06f; break;
            case TerrainType.Highlands: hgt += 0.17f; rough = 0.06f; break;
            case TerrainType.Hills: hgt += 0.11f; rough = 0.06f; break;
            case TerrainType.Glacier: hgt += 0.06f; rough = 0.025f; break;
            case TerrainType.Badlands: hgt += 0.04f; rough = 0.05f; break;
            case TerrainType.CrystalField: rough = 0.035f; break;
            case TerrainType.Dunes: rough = 0.03f; break;
            case TerrainType.LavaRock: case TerrainType.MagmaField: case TerrainType.ObsidianFlat: rough = 0.022f; break;
            case TerrainType.Canyon: hgt *= 0.3f; rough = 0.03f; break;
            case TerrainType.Crater: hgt *= 0.45f; rough = 0.02f; break;
            case TerrainType.Beach: case TerrainType.Swamp: case TerrainType.SaltFlat: hgt = 0.008f + 0.02f * rel; rough = 0.004f; break;
            case TerrainType.Island: hgt = 0.02f + 0.05f * rel; rough = 0.02f; break;
            case TerrainType.MoltenRock: hgt = 0.01f; rough = 0f; break;
        }
        if (hgt > ReliefField.MaxRiseCells - 0.1f) hgt = ReliefField.MaxRiseCells - 0.1f;
    }

    public static ReliefField MakeField(Input inp)
    {
        int w = inp.w, h = inp.h, n = w * h;
        var F = new ReliefField
        {
            w = w, h = h, cube = SphereGrid.IsCube(w, h), cpr = SphereGrid.CellsPerRadian(w, h),
            hc = new float[n], rough = new float[n], water = new byte[n], cH = new float[n * 4], cR = new float[n * 4],
        };
        F.unit = 0.5f / F.cpr;
        var rng = new System.Random(inp.seed * 7919 + 13);
        F.seedOff = new Vector3((float)rng.NextDouble() * 500f, (float)rng.NextDouble() * 500f, (float)rng.NextDouble() * 500f);

        // The world's sea level: the lowest dry ground (as GlobeSurface.RebuildRelief).
        float sea = 1f;
        for (int i = 0; i < n; i++) if (!inp.wet[i]) sea = Mathf.Min(sea, inp.elev[i]);
        if (sea >= 1f) sea = 0.5f;
        float span = Mathf.Max(0.05f, 1f - sea);
        for (int i = 0; i < n; i++)
        {
            var t = (TerrainType)inp.type[i];
            if (inp.wet[i]) { F.water[i] = 1; continue; }
            float rel = Mathf.Clamp01((inp.elev[i] - sea) / span);
            rel = Mathf.Pow(rel, 1.2f);
            LandShape(t, rel, out F.hc[i], out F.rough[i]);
        }
        // Lakes and rivers lie a little below the lowest dry ground beside them; seas at 0.
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = y * w + x;
                if (F.water[i] == 0 || IsSea((TerrainType)inp.type[i])) continue;
                float lo = float.MaxValue;
                for (int k = 0; k < 4; k++)
                    if (SphereGrid.Step(w, h, x, y, k, out int nx, out int ny))
                    {
                        int j = ny * w + nx;
                        if (F.water[j] == 0) lo = Mathf.Min(lo, F.hc[j]);
                    }
                F.hc[i] = lo < float.MaxValue ? lo * 0.8f : 0f;
            }

        // Corners: mean of the cells round it; a corner touching water takes the lowest water there.
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = y * w + x;
                for (int c = 0; c < 4; c++)
                {
                    float sumH = F.hc[i], sumR = F.water[i] != 0 ? 0f : F.rough[i];
                    int cnt = 1;
                    float wl = F.water[i] != 0 ? F.hc[i] : float.MaxValue;
                    if (SphereGrid.CornerCells(w, h, x, y, c, out var a, out var b, out var d, out bool hasD))
                    {
                        Add(F, a.y * w + a.x, ref sumH, ref sumR, ref cnt, ref wl);
                        Add(F, b.y * w + b.x, ref sumH, ref sumR, ref cnt, ref wl);
                        if (hasD) Add(F, d.y * w + d.x, ref sumH, ref sumR, ref cnt, ref wl);
                    }
                    bool wet = wl < float.MaxValue;
                    F.cH[i * 4 + c] = wet ? wl : sumH / cnt;
                    F.cR[i * 4 + c] = wet ? 0f : sumR / cnt;
                }
            }

        // Building pads: every footprint cell level at its building's mean ground height.
        var grp = inp.group;
        bool anyPad = false;
        for (int i = 0; i < n; i++) if (grp[i] >= 0 && F.water[i] == 0) { anyPad = true; break; }
        if (anyPad)
        {
            var sum = new Dictionary<int, Vector2>();
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = y * w + x;
                    if (grp[i] < 0 || F.water[i] != 0) continue;
                    float hh = F.HeightIn(x, y, 0.5f, 0.5f, SphereGrid.CellDir(w, h, x, y));
                    sum.TryGetValue(grp[i], out var s); sum[grp[i]] = new Vector2(s.x + hh, s.y + 1f);
                }
            F.padH = new float[n];
            F.padOpen = new byte[n];
            for (int i = 0; i < n; i++) F.padH[i] = float.NaN;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = y * w + x, g = grp[i];
                    if (g < 0 || F.water[i] != 0) continue;
                    var s = sum[g];
                    F.padH[i] = s.x / Mathf.Max(1f, s.y);
                    int open = 0;
                    for (int k = 0; k < 4; k++)
                        if (!SphereGrid.Step(w, h, x, y, k, out int nx, out int ny) || grp[ny * w + nx] != g) open |= 1 << k;
                    for (int c = 0; c < 4; c++)
                    {
                        int sideBit = (c & 1) != 0 ? 1 : 4, upBit = (c & 2) != 0 ? 2 : 8;
                        if ((open & sideBit) != 0 || (open & upBit) != 0) continue;   // the sides already blend it
                        if (!SphereGrid.CornerCells(w, h, x, y, c, out _, out _, out var d, out bool hasD) || !hasD || grp[d.y * w + d.x] != g)
                            open |= 16 << c;
                    }
                    F.padOpen[i] = (byte)open;
                }
        }

        float mx = 0f;
        for (int i = 0; i < n; i++) if (F.water[i] == 0) mx = Mathf.Max(mx, F.hc[i] + F.rough[i]);
        F.maxCells = Mathf.Min(ReliefField.MaxRiseCells, mx + 0.02f);
        return F;
    }

    static void Add(ReliefField F, int j, ref float sumH, ref float sumR, ref int cnt, ref float wl)
    {
        sumH += F.hc[j];
        sumR += F.water[j] != 0 ? 0f : F.rough[j];
        cnt++;
        if (F.water[j] != 0 && F.hc[j] < wl) wl = F.hc[j];
    }

    // ---- the mesh (worker thread) ----

    // SphereGrid's face table (FaceN3 / FaceU / FaceV): on cube worlds the vertices then fall on cell edges.
    static readonly Vector3[] FN =
    {
        new Vector3( 1, 0, 0), new Vector3(0, 0, 1), new Vector3(-1, 0, 0),
        new Vector3( 0, 0,-1), new Vector3(0, 1, 0), new Vector3( 0,-1, 0),
    };
    static readonly Vector3[] FU =
    {
        new Vector3( 0, 0, 1), new Vector3(-1, 0, 0), new Vector3( 0, 0,-1),
        new Vector3( 1, 0, 0), new Vector3( 1, 0, 0), new Vector3( 0, 0, 1),
    };
    static readonly Vector3[] FV =
    {
        new Vector3(0, 1, 0), new Vector3(0, 1, 0), new Vector3(0, 1, 0),
        new Vector3(0, 1, 0), new Vector3(0, 0, 1), new Vector3(1, 0, 0),
    };

    static Vector3 FaceDir(int f, float a, float b)
    {
        float ta = Mathf.Tan(a * Mathf.PI * 0.25f), tb = Mathf.Tan(b * Mathf.PI * 0.25f);
        return (FN[f] + FU[f] * ta + FV[f] * tb).normalized;
    }

    /// Mesh vertices per face side for a world: S per cell along a face (a cube face is N cells; a lat/long
    /// world uses the same number of cells per radian), at most 320.
    public static int FaceSegments(int w, int h, int segPerCell)
    {
        float cellsPerFace = SphereGrid.CellsPerRadian(w, h) * Mathf.PI * 0.5f;
        return Mathf.Clamp(Mathf.RoundToInt(cellsPerFace * segPerCell), 32, 320);
    }

    public static Result Build(Input inp)
    {
        var r = new Result();
        try
        {
            var F = MakeField(inp);
            r.field = F;
            int M = FaceSegments(inp.w, inp.h, inp.segPerCell);
            r.m = M;
            int V = M + 1, E = M + 3;
            r.faceVerts = V * V;
            r.pos = new Vector3[6 * V * V];
            r.nrm = new Vector3[r.pos.Length];
            var P = new Vector3[E * E];
            float u = F.unit;
            for (int f = 0; f < 6; f++)
            {
                for (int j = 0; j < E; j++)
                    for (int i = 0; i < E; i++)
                    {
                        Vector3 d = FaceDir(f, (i - 1) / (float)M * 2f - 1f, (j - 1) / (float)M * 2f - 1f);
                        P[j * E + i] = d * (0.5f + F.Height(d) * u);
                    }
                int vb = f * V * V;
                for (int j = 0; j < V; j++)
                    for (int i = 0; i < V; i++)
                    {
                        Vector3 c = P[(j + 1) * E + i + 1];
                        Vector3 du = P[(j + 1) * E + i + 2] - P[(j + 1) * E + i];
                        Vector3 dv = P[(j + 2) * E + i + 1] - P[j * E + i + 1];
                        Vector3 nn = Vector3.Cross(du, dv);
                        if (Vector3.Dot(nn, c) < 0f) nn = -nn;
                        float l = nn.magnitude;
                        r.pos[vb + j * V + i] = c;
                        r.nrm[vb + j * V + i] = l > 1e-12f ? nn / l : c.normalized;
                    }
            }
        }
        catch (System.Exception e) { r.error = e.ToString(); }
        return r;
    }

    // ---- shared index buffers (one per face resolution) ----

    static readonly Dictionary<int, int[]> indexCache = new Dictionary<int, int[]>();

    static int[] Indices(int M, Vector3[] pos)
    {
        if (indexCache.TryGetValue(M, out var cached)) return cached;
        int V = M + 1;
        var tris = new int[6 * M * M * 6];
        // Which winding faces out? Unity's front face is Cross(v1 - v0, v2 - v0); test one quad per mesh.
        Vector3 p00 = pos[0], p10 = pos[1], p01 = pos[V];
        bool flip = Vector3.Dot(Vector3.Cross(p01 - p00, p10 - p00), p00) < 0f;
        int t = 0;
        for (int f = 0; f < 6; f++)
        {
            int vb = f * V * V;
            for (int j = 0; j < M; j++)
                for (int i = 0; i < M; i++)
                {
                    int a = vb + j * V + i, b = a + 1, c = a + V, d = c + 1;
                    if (!flip) { tris[t++] = a; tris[t++] = c; tris[t++] = b; tris[t++] = b; tris[t++] = c; tris[t++] = d; }
                    else { tris[t++] = a; tris[t++] = b; tris[t++] = c; tris[t++] = b; tris[t++] = d; tris[t++] = c; }
                }
        }
        indexCache[M] = tris;
        return tris;
    }

    /// Main thread: the worker's arrays into a mesh (reusing `mesh` when given).
    public static Mesh ToMesh(Result r, Mesh mesh)
    {
        if (mesh == null) mesh = new Mesh { name = "GlobeRelief" };
        mesh.Clear();
        mesh.indexFormat = IndexFormat.UInt32;
        mesh.SetVertices(r.pos);
        mesh.SetNormals(r.nrm);
        mesh.SetIndices(Indices(r.m, r.pos), MeshTopology.Triangles, 0, false);
        float top = 0.5f + ReliefField.MaxRiseCells * r.field.unit + 0.01f;
        mesh.bounds = new Bounds(Vector3.zero, Vector3.one * top * 2f);
        return mesh;
    }

    // ---- ray against the relief (mesh space) ----

    /// The first hit of a mesh-space ray (globe radius 0.5 at the origin) on the ground; the plain sphere
    /// when there is no field.
    public static bool Ray(ReliefField F, Vector3 o, Vector3 d, out Vector3 hit)
    {
        hit = default;
        var ray = new UnityEngine.Ray(o, d);
        bool sea = GlobeSurface.RaySphere(ray, Vector3.zero, 0.5f, out float tSea);
        if (F == null) { if (sea) hit = o + d * tSea; return sea; }
        float top = 0.5f + F.maxCells * F.unit;
        float t0;
        if (o.sqrMagnitude <= top * top) t0 = 0f;
        else if (!GlobeSurface.RaySphere(ray, Vector3.zero, top, out t0)) return false;
        float t1;
        if (sea) t1 = tSea;
        else
        {
            // Misses the sea sphere: march to where it leaves the top shell.
            float b = Vector3.Dot(o, d), cc = o.sqrMagnitude - top * top, disc = b * b - cc;
            t1 = disc > 0f ? -b + Mathf.Sqrt(disc) : t0;
        }
        if (t1 <= t0) { if (sea) hit = o + d * tSea; return sea; }
        float step = F.unit * 0.2f;
        int steps = Mathf.Clamp(Mathf.CeilToInt((t1 - t0) / step), 1, 600);
        step = (t1 - t0) / steps;
        float prev = t0;
        for (int s = 1; s <= steps; s++)
        {
            float t = t0 + step * s;
            if (Below(F, o + d * t))
            {
                float lo = prev, hi = t;
                for (int k = 0; k < 10; k++) { float mid = (lo + hi) * 0.5f; if (Below(F, o + d * mid)) hi = mid; else lo = mid; }
                hit = o + d * hi;
                return true;
            }
            prev = t;
        }
        if (sea) { hit = o + d * tSea; return true; }
        return false;
    }

    static bool Below(ReliefField F, Vector3 p)
    {
        float r = p.magnitude;
        if (r < 1e-6f) return true;
        return r <= 0.5f + F.Height(p / r) * F.unit;
    }
}
