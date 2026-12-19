using System.Collections.Generic;
using UnityEngine;

/// THE BATTLEFIELD, AS DATA (2026-12-18, docs/ground-warfare-design.md §3, stage G3).
///
/// Jacob: "How would we zoom into battle and join the fray? What does that look like on different
/// planets and in different and mixed terrain types and biomes?" A battle is fought on a region of the
/// world's own surface grid, cut out and blown up: about 24 x 24 cells, each cell 16 x 16 battle tiles
/// of about 2 m. This class is what BattlefieldBuilder produces and what everything after it reads:
/// the 3D view (meshes, props, structures), and later the G4 battle (paths over CostGrid, line of sight
/// over the heights, damage written back to the cells' buildings).
///
/// FRAMES
///   cells    local (u, v), in cells: the centre cell's centre is (0, 0), u runs along its own +x (its
///            "east"), v along its +y ("north"). A gnomonic projection onto the plane touching the globe at
///            the centre, so cells across a cube-face seam still sit side by side (each keeps its own
///            slightly turned frame: BattlefieldCell.axisX / axisY).
///   metres   local (x, z) from the field's south-west corner, x east, z north; y = height above the
///            world's sea level. World position = origin + (x, y, z).
///   tiles    tx = floor(x / TileMetres), tz likewise; index tz * tilesX + tx. Vertices sit on tile
///            corners: index vz * vertsX + vx.
///
/// SCALE: TilesPerCell and TileMetres are the two numbers to tune (BattlefieldScale).
public static class BattlefieldScale
{
    /// Battle tiles along one side of a surface cell.
    public const int TilesPerCell = 16;
    /// Metres per battle tile.
    public const float TileMetres = 2f;
    public static float CellMetres => TilesPerCell * TileMetres;
    /// Height in metres per 1.0 of a cell's elevation (0..1 across the whole world). A 24-cell region
    /// typically spans 0.05..0.2 of elevation: tens of metres of relief.
    public const float ReliefMetres = 220f;
    /// Battle tiles per terrain mesh chunk side (65 x 65 vertices: well under 65k).
    public const int ChunkTiles = 64;
    /// Where battlefields are built: far below the galactic plane, out of every galaxy camera's reach.
    public static readonly Vector3 WorldOrigin = new Vector3(0f, -30000f, 0f);
    public const int DefaultRadius = 12;
}

/// One surface cell inside (or around) the battle region.
public sealed class BattlefieldCell
{
    public Vector2Int cell;          // atlas cell
    public TerrainTile tile;
    public Vector2 centre;           // local cell coords of its centre
    public Vector2 axisX, axisY;     // its own +x / +y edge-to-edge, in local cell units (≈ unit length)
    public float celsius;
    public float surfaceHeight;      // metres: its ground (or its water surface), before detail
    public bool inRegion;            // reached by the BFS within the radius
}

public sealed class BattlefieldData
{
    [System.Flags]
    public enum TileFlag : byte { None = 0, Road = 1, Structure = 2, Water = 4, Lava = 8, Paved = 16, Crops = 32 }

    public CelestialBody body;
    public int cx, cy, radius;
    public int cellsAcross;          // 2 * radius + 1
    public int tilesX;               // tiles per side (square field)
    public int vertsX;               // tilesX + 1
    public float sizeMetres;
    public Vector3 origin;           // world position of metres (0, 0, 0)

    // Tangent frame at the centre cell (body-local directions).
    public Vector3 C, E, N;
    public float cellsPerRadian;
    public int gridW, gridH;

    public readonly List<Vector2Int> regionCells = new List<Vector2Int>();
    public readonly Dictionary<int, BattlefieldCell> cells = new Dictionary<int, BattlefieldCell>();

    public float[] height;           // per vertex, metres
    public float[] waterY;           // per vertex, the water surface (NaN where none)
    public TerrainType[] tileType;   // per tile (after edge blending)
    public int[] tileCell;           // per tile: atlas key (y * gridW + x) of the cell it was read from
    public byte[] tileFlags;         // per tile, TileFlag
    /// Per tile: the roof height (metres above sea level) of the tallest solid structure on it, 0 where
    /// none or unknown (G6 direct control: walls block movement and bullets up to here). Set by
    /// BattlefieldStructures' Mark.
    public float[] structureTop;

    public float buildMs;
    public string timing = "";
    public string summary = "";   // Describe(), cached at build
    public int propCount, structureCount, structureCells;

    // The sea (2026-12-18, docs/battle-theatres.md §5, A3; set by BattlefieldSeabed.Generate). Sea level
    // is y = 0 in field metres (origin.y in the world).
    public bool hasSea;              // any open-sea (Ocean / Reef) cell in the region
    public bool alienSea;            // methane / ammonia / sulphur / under-ice seas: alien colours and life
    public Color seaColor = new Color(0.05f, 0.28f, 0.38f);   // the water's own colour (fog under water)
    public float seaClarity = 1f;    // 0.3 murky .. 1.2 clear tropical: how far one sees under water
    public float maxSeaDepth;        // metres
    public int seabedParts;          // seabed props + structures (instanced parts and plants)

    public float HalfCells => radius + 0.5f;

    // ---- frames -------------------------------------------------------------------------------

    public int Key(Vector2Int c) => c.y * gridW + c.x;
    public int Key(int x, int y) => y * gridW + x;

    /// Body-local direction of local cell coords (u, v): the inverse gnomonic projection.
    public Vector3 DirOf(float u, float v) => (C + E * (u / cellsPerRadian) + N * (v / cellsPerRadian)).normalized;

    /// Local cell coords of a body-local direction (the gnomonic projection onto the centre's tangent plane).
    public Vector2 Project(Vector3 d)
    {
        float k = Vector3.Dot(d, C);
        if (k < 1e-4f) k = 1e-4f;
        Vector3 p = d / k;
        return new Vector2(Vector3.Dot(p, E) * cellsPerRadian, Vector3.Dot(p, N) * cellsPerRadian);
    }

    /// The cell under local (u, v), and where inside it (fx, fy 0..1 in the cell's own frame).
    public Vector2Int Locate(float u, float v, out float fx, out float fy)
    {
        var g = SphereGrid.GridPos(gridW, gridH, DirOf(u, v));
        int x = Mathf.Clamp(Mathf.FloorToInt(g.x), 0, gridW - 1), y = Mathf.Clamp(Mathf.FloorToInt(g.y), 0, gridH - 1);
        fx = Mathf.Clamp01(g.x - x); fy = Mathf.Clamp01(g.y - y);
        return new Vector2Int(x, y);
    }

    public float UToMetres(float u) => (u + HalfCells) * BattlefieldScale.CellMetres;
    public float MetresToU(float m) => m / BattlefieldScale.CellMetres - HalfCells;

    /// Metres (x, z) of a point (fx, fy) inside a cell, in that cell's own frame.
    public Vector2 CellPointMetres(BattlefieldCell c, float fx, float fy)
    {
        Vector2 uv = c.centre + (fx - 0.5f) * c.axisX + (fy - 0.5f) * c.axisY;
        return new Vector2(UToMetres(uv.x), UToMetres(uv.y));
    }

    /// Unity yaw (degrees) that turns a box's local +X along the cell's +x (and +Z along its +y).
    public static float CellYaw(BattlefieldCell c) => Mathf.Atan2(-c.axisX.y, c.axisX.x) * Mathf.Rad2Deg;

    public BattlefieldCell CellAt(Vector2Int c) { cells.TryGetValue(Key(c), out var bc); return bc; }

    // ---- heights ------------------------------------------------------------------------------

    /// Ground height (metres above sea level) at local metres (x, z), bilinear over the vertex grid.
    public float HeightAt(float x, float z)
    {
        float t = BattlefieldScale.TileMetres;
        float fx = Mathf.Clamp(x / t, 0f, tilesX - 1e-3f), fz = Mathf.Clamp(z / t, 0f, tilesX - 1e-3f);
        int ix = (int)fx, iz = (int)fz;
        float ax = fx - ix, az = fz - iz;
        int i0 = iz * vertsX + ix;
        float h00 = height[i0], h10 = height[i0 + 1], h01 = height[i0 + vertsX], h11 = height[i0 + vertsX + 1];
        return Mathf.Lerp(Mathf.Lerp(h00, h10, ax), Mathf.Lerp(h01, h11, ax), az);
    }

    public Vector3 World(float x, float z) => origin + new Vector3(x, HeightAt(x, z), z);
    public Vector3 World(float x, float y, float z) => origin + new Vector3(x, y, z);

    /// The water surface (metres above sea level) at local (x, z): the nearest vertex's, NaN where none.
    /// Off the field, a sea world's water is at sea level.
    public float WaterYAt(float x, float z)
    {
        if (!InField(x, z)) return hasSea ? 0f : float.NaN;
        float t = BattlefieldScale.TileMetres;
        int ix = Mathf.Clamp(Mathf.RoundToInt(x / t), 0, vertsX - 1), iz = Mathf.Clamp(Mathf.RoundToInt(z / t), 0, vertsX - 1);
        return waterY[iz * vertsX + ix];
    }

    /// Metres of water over the ground at (x, z) (0 on dry land).
    public float WaterDepthAt(float x, float z)
    {
        float wy = WaterYAt(x, z);
        return float.IsNaN(wy) ? 0f : Mathf.Max(0f, wy - HeightAt(x, z));
    }

    public bool InField(float x, float z) => x >= 0f && z >= 0f && x <= sizeMetres && z <= sizeMetres;

    /// Steepest slope of a tile, degrees.
    public float TileSlope(int tx, int tz)
    {
        int i = tz * vertsX + tx;
        float a = height[i], b = height[i + 1], c = height[i + vertsX], d = height[i + vertsX + 1];
        float gx = ((b - a) + (d - c)) * 0.5f, gz = ((c - a) + (d - b)) * 0.5f;
        return Mathf.Atan(Mathf.Sqrt(gx * gx + gz * gz) / BattlefieldScale.TileMetres) * Mathf.Rad2Deg;
    }

    public bool Has(int tile, TileFlag f) => (tileFlags[tile] & (byte)f) != 0;

    // ---- the per-tile grid G4 paths on -------------------------------------------------------

    /// Movement cost of every tile for one mobility class (index tz * tilesX + tx). +Infinity = impassable.
    /// Terrain (GroundTerrainRules) x roads (0.5) ; structures block vehicles ; slopes past the class's
    /// limit are impassable (cliffs).
    public float[] CostGrid(GroundTerrainRules.Mobility m, bool aquatic = false)
    {
        var grid = new float[tilesX * tilesX];
        float maxSlope = GroundTerrainRules.MaxSlope(m);
        for (int tz = 0; tz < tilesX; tz++)
            for (int tx = 0; tx < tilesX; tx++)
            {
                int i = tz * tilesX + tx;
                bool road = Has(i, TileFlag.Road);
                float c = Has(i, TileFlag.Structure) ? GroundTerrainRules.StructureCost(m)
                        : GroundTerrainRules.Cost(tileType[i], m, road, aquatic);
                if (!road && !float.IsInfinity(c) && TileSlope(tx, tz) > maxSlope) c = GroundTerrainRules.Impassable;
                grid[i] = c;
            }
        return grid;
    }

    /// Cover of every tile (terrain or structure), 0..1.
    public float[] CoverGrid()
    {
        var grid = new float[tilesX * tilesX];
        for (int i = 0; i < grid.Length; i++)
            grid[i] = Has(i, TileFlag.Structure) ? GroundTerrainRules.StructureCover : GroundTerrainRules.Cover(tileType[i]);
        return grid;
    }

    /// Summary for logs and the viewer HUD.
    public string Describe()
    {
        var counts = new Dictionary<TerrainType, int>();
        foreach (var t in tileType) { counts.TryGetValue(t, out int n); counts[t] = n + 1; }
        var list = new List<KeyValuePair<TerrainType, int>>(counts);
        list.Sort((a, b) => b.Value.CompareTo(a.Value));
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < list.Count && i < 5; i++)
            sb.Append(i > 0 ? ", " : "").Append(list[i].Key).Append(' ').Append(Mathf.RoundToInt(100f * list[i].Value / tileType.Length)).Append('%');
        return sb.ToString();
    }
}
