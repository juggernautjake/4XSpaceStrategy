using UnityEngine;

/// THE SPHERICAL GRID (2026-12-17, docs/sphere-surface-spec.md §5, stage 1).
///
/// A world's surface grid (PlanetSurface.tiles[x, y], W x H with H = W/2) is a LATITUDE/LONGITUDE
/// grid on the globe, and this is the one place that says so. Column x spans longitude
/// [x/W, (x+1)/W) of a turn; row y spans latitude from the south pole (y = 0) to the north (y = H-1).
/// The convention is SphereNoise.Dir's, which is also TectonicsMap's and GeothermalMap's, and the
/// globe mesh (SphereSurfaceMesh) is built to the same mapping. So a cell, its terrain, its plates and
/// the texel on the ball are always the same place.
///
/// Why lat/long rather than a cube-sphere or geodesic grid (decision 1 in
/// docs/sphere-surface-questions.md): every gameplay system already speaks this grid (footprints,
/// roads, city limits, power hops, water, saves) and keeps working unchanged. The cost is that cells
/// shrink toward the poles, so the rows nearest each pole are an unbuildable POLAR CAP. They still
/// carry terrain, resources and survey data; only construction is refused there.
public static class SphereGrid
{
    /// Rows of polar cap at EACH pole for a grid H rows tall. About 6% of the rows, at least one.
    public static int CapRows(int h) => h <= 0 ? 0 : Mathf.Max(1, Mathf.RoundToInt(h * 0.06f));

    public static bool InPolarCap(PlanetSurface s, int y)
    {
        if (s == null) return false;
        int cap = CapRows(s.height);
        return y < cap || y >= s.height - cap;
    }

    /// Longitude wraps; latitude does not.
    public static int WrapX(PlanetSurface s, int x) => ((x % s.width) + s.width) % s.width;

    /// Map coordinate (u, v) of a cell's centre.
    public static Vector2 CellUV(PlanetSurface s, int x, int y)
        => new Vector2((x + 0.5f) / s.width, (y + 0.5f) / s.height);

    /// Unit direction (body-local) of a cell's centre.
    public static Vector3 CellDir(PlanetSurface s, int x, int y)
    {
        var uv = CellUV(s, x, y);
        return SphereNoise.Dir(uv.x, uv.y);
    }

    /// Unit direction of a cell CORNER: (cx, cy) in 0..W, 0..H.
    public static Vector3 CornerDir(PlanetSurface s, int cx, int cy)
        => SphereNoise.Dir((float)cx / s.width, (float)cy / s.height);

    /// The cell holding a body-local direction.
    public static Vector2Int CellAt(PlanetSurface s, Vector3 localDir)
    {
        var uv = SphereNoise.UV(localDir);
        int x = Mathf.Clamp(Mathf.FloorToInt(uv.x * s.width), 0, s.width - 1);
        int y = Mathf.Clamp(Mathf.FloorToInt(uv.y * s.height), 0, s.height - 1);
        return new Vector2Int(x, y);
    }

    /// Where inside its cell a direction falls, 0..1 on each axis (x east, y north). Used to pick
    /// which half of a split cell the cursor is over.
    public static Vector2 InCell(PlanetSurface s, Vector3 localDir)
    {
        var uv = SphereNoise.UV(localDir);
        float fx = uv.x * s.width, fy = uv.y * s.height;
        return new Vector2(fx - Mathf.Floor(fx), fy - Mathf.Floor(fy));
    }

    /// A cell's share of the globe's area (sums to 1). Cells near the poles are smaller.
    public static float CellArea(PlanetSurface s, int y)
    {
        float lat0 = ((float)y / s.height - 0.5f) * Mathf.PI;
        float lat1 = ((float)(y + 1) / s.height - 0.5f) * Mathf.PI;
        return (Mathf.Sin(lat1) - Mathf.Sin(lat0)) * 0.5f / s.width;
    }

    // ============================================================================================
    // SPLIT CELLS: sloped corners (spec §5, "angled / sloped grid cells")
    //
    // A tile can be cut corner to corner into two triangles, each with its own terrain. Where a
    // coastline or a forest edge steps diagonally across the grid, the step's inner corners are cut,
    // so from orbit the edge reads as a slope instead of a staircase.
    //
    // The rule, per cell C of type A, looking at its four edge neighbours: if the two neighbours
    // meeting at one corner (say north and east) are both the same other type B, and the two
    // neighbours on the far side (south and west) are not B, then C's north-east triangle becomes B.
    // That is exactly a staircase's inner corner. Ambiguous cells (two corners qualify) stay whole.
    //
    // DERIVED, NOT SAVED. Splits follow from the grid, so they are recomputed whenever the grid is
    // built or changes (generation, load, terraform step) and old saves get them for free.
    // GAMEPLAY reads the cell's main `type` (decision 4): the split is what the globe draws and
    // what highlights outline. Both halves are stored on the tile (TerrainTile.split / splitType).
    // ============================================================================================

    /// Recompute every tile's split. O(W x H), allocation-free.
    public static void ComputeSplits(PlanetSurface s)
    {
        if (s == null || s.tiles == null) return;
        for (int y = 0; y < s.height; y++)
            for (int x = 0; x < s.width; x++)
                ComputeSplit(s, x, y);
    }

    /// Recompute the split of one cell (and call it for its neighbours when the cell's type changed).
    public static void ComputeSplit(PlanetSurface s, int x, int y)
    {
        var t = s.tiles[x, y];
        if (t == null) return;
        t.split = CellSplit.None;
        t.splitType = t.type;

        // The poles are one point; a split cell there would be a sliver, so caps stay whole.
        if (y == 0 || y == s.height - 1) return;

        TerrainType a = t.type;
        TerrainType n = TypeAt(s, x, y + 1), so = TypeAt(s, x, y - 1);
        TerrainType e = TypeAt(s, x + 1, y), w = TypeAt(s, x - 1, y);

        CellSplit found = CellSplit.None;
        TerrainType other = a;
        int hits = 0;
        // North-east corner: N and E agree on B, S and W are not B.
        if (n == e && n != a && so != n && w != n) { found = CellSplit.NE; other = n; hits++; }
        if (n == w && n != a && so != n && e != n) { found = CellSplit.NW; other = n; hits++; }
        if (so == e && so != a && n != so && w != so) { found = CellSplit.SE; other = so; hits++; }
        if (so == w && so != a && n != so && e != so) { found = CellSplit.SW; other = so; hits++; }
        if (hits != 1) return;

        t.split = found;
        t.splitType = other;
    }

    /// After cell (x, y) changed type, refresh it and its four neighbours.
    public static void RefreshAround(PlanetSurface s, int x, int y)
    {
        ComputeSplit(s, WrapX(s, x), y);
        ComputeSplit(s, WrapX(s, x + 1), y);
        ComputeSplit(s, WrapX(s, x - 1), y);
        if (y + 1 < s.height) ComputeSplit(s, WrapX(s, x), y + 1);
        if (y - 1 >= 0) ComputeSplit(s, WrapX(s, x), y - 1);
    }

    static TerrainType TypeAt(PlanetSurface s, int x, int y)
    {
        if (y < 0 || y >= s.height) return (TerrainType)(-1);
        var t = s.tiles[WrapX(s, x), y];
        return t != null ? t.type : (TerrainType)(-1);
    }

    /// Is in-cell point (fx, fy) (0..1, x east, y north) inside the cut-off corner triangle?
    public static bool InSplitHalf(CellSplit split, float fx, float fy)
    {
        switch (split)
        {
            case CellSplit.NE: return fx + fy > 1f;
            case CellSplit.SW: return fx + fy < 1f;
            case CellSplit.NW: return fy > fx;
            case CellSplit.SE: return fy < fx;
            default: return false;
        }
    }

    /// The terrain under in-cell point (fx, fy): the split half's type inside the cut corner, the
    /// cell's own type elsewhere.
    public static TerrainType TypeAtPoint(TerrainTile t, float fx, float fy)
        => t != null && t.split != CellSplit.None && InSplitHalf(t.split, fx, fy) ? t.splitType : t.type;
}

/// Which corner of a cell is cut off as its second half. None = a whole cell.
public enum CellSplit : byte { None = 0, NE = 1, NW = 2, SE = 3, SW = 4 }
