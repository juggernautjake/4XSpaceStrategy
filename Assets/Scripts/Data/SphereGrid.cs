using System.Collections.Generic;
using UnityEngine;

/// THE SPHERICAL GRID (2026-12-17 lat/long; 2026-12-18 cube-sphere, docs/cube-sphere-plan.md).
///
/// A world's surface grid (PlanetSurface.tiles[x, y], W x H) is laid on the globe in one of two
/// LAYOUTS, and this file is the one place that says how. Every neighbour, offset, distance and
/// cell<->direction question goes through here, so gameplay never assumes a shape.
///
/// LAT/LONG (the original, W = 2H). Column x spans longitude [x/W, (x+1)/W) of a turn; row y spans
/// latitude from the south pole (y = 0) to the north (y = H-1). Longitude wraps; latitude does not.
/// Cells shrink toward the poles, so the rows nearest each pole are an unbuildable POLAR CAP.
///
/// CUBE-SPHERE (Jacob, Q1 b, 2026-12-17; W = 3N, H = 2N). Six square N x N faces, projected onto
/// the ball equi-angularly so cells are close to the same size everywhere and there are no poles.
/// The faces sit in a 3 x 2 ATLAS in the one tile array:
///
///     row 1 (y N..2N-1):   [3: -Z]  [4: +Y top]  [5: -Y bottom]
///     row 0 (y 0..N-1):    [0: +X]  [1: +Z]      [2: -X]
///
/// Faces 0 -> 1 -> 2 -> 3 run east around the equator with local y pointing north, so the three on
/// row 0 really are side by side. Every other atlas edge is a SEAM: stepping across it lands on
/// another face, possibly turned. Step/Offset handle that; never do `x + 1` on the tile array.
///
/// The layout follows from the dimensions (W:H is 2:1 or 3:2), so any code holding only a width and
/// height can still ask the right question.
public static class SphereGrid
{
    // ============================================================================================
    // LAYOUT
    // ============================================================================================

    /// New worlds are built as cube-spheres. Off = the old lat/long grid (kept for comparison).
    public static bool CubeWorlds = true;    // on 2026-12-18 after play-tests (seams, placement, seam-crossing painting, old-save conversion, long sim)

    /// True when a W x H grid is a cube-sphere atlas (3N x 2N).
    public static bool IsCube(int w, int h) => w > 0 && h > 0 && w * 2 == h * 3 && w % 3 == 0;
    public static bool IsCube(PlanetSurface s) => s != null && IsCube(s.width, s.height);

    /// Face size N of a cube atlas.
    public static int FaceN(int w) => w / 3;

    /// Cube face size for a world whose lat/long grid would be W x W/2: the same number of cells
    /// (6N^2 = W^2/2).
    public static int FaceForLatLongWidth(int w) => Mathf.Max(8, Mathf.RoundToInt(w / Mathf.Sqrt(12f)));

    // ============================================================================================
    // POLAR CAP (lat/long only; a cube-sphere has no poles)
    // ============================================================================================

    /// Rows of polar cap at EACH pole for a lat/long grid H rows tall. About 6% of the rows.
    public static int CapRows(int h) => h <= 0 ? 0 : Mathf.Max(1, Mathf.RoundToInt(h * 0.06f));
    public static int CapRows(PlanetSurface s) => s == null || IsCube(s) ? 0 : CapRows(s.height);

    public static bool InPolarCap(PlanetSurface s, int y)
    {
        if (s == null || IsCube(s)) return false;
        int cap = CapRows(s.height);
        return y < cap || y >= s.height - cap;
    }

    // ============================================================================================
    // CUBE FACES
    // ============================================================================================

    // Per face: outward normal, local +x ("east" on the face), local +y ("north" on the face).
    // All six have Cross(U, V) = -normal, the same handedness, so a face's cells read the same way
    // round from outside.
    static readonly Vector3[] FaceN3 =
    {
        new Vector3( 1, 0, 0), new Vector3(0, 0, 1), new Vector3(-1, 0, 0),
        new Vector3( 0, 0,-1), new Vector3(0, 1, 0), new Vector3( 0,-1, 0),
    };
    static readonly Vector3[] FaceU =
    {
        new Vector3( 0, 0, 1), new Vector3(-1, 0, 0), new Vector3( 0, 0,-1),
        new Vector3( 1, 0, 0), new Vector3( 1, 0, 0), new Vector3( 0, 0, 1),
    };
    static readonly Vector3[] FaceV =
    {
        new Vector3(0, 1, 0), new Vector3(0, 1, 0), new Vector3(0, 1, 0),
        new Vector3(0, 1, 0), new Vector3(0, 0, 1), new Vector3(1, 0, 0),
    };

    /// Which face an atlas cell is on, and its face-local (i, j).
    public static int FaceOf(int w, int x, int y, out int i, out int j)
    {
        int n = w / 3;
        int col = x / n, row = y / n;
        i = x - col * n; j = y - row * n;
        return row * 3 + col;
    }

    static int AtlasX(int n, int face, int i) => (face % 3) * n + i;
    static int AtlasY(int n, int face, int j) => (face / 3) * n + j;

    /// Direction of a point on face `f` at face coordinates (a, b), each -1..1 across the face
    /// (equi-angular: equal steps in a and b are equal angles on the ball). Values past +/-1 run
    /// on past the face's edge along the same great circle, which is how a neighbour across a seam
    /// is found.
    static Vector3 FaceDir(int f, float a, float b)
    {
        float ta = Mathf.Tan(a * Mathf.PI * 0.25f), tb = Mathf.Tan(b * Mathf.PI * 0.25f);
        return (FaceN3[f] + FaceU[f] * ta + FaceV[f] * tb).normalized;
    }

    /// The face a direction falls on, and its continuous face coordinates (a, b) in -1..1.
    static int DirFace(Vector3 d, out float a, out float b)
    {
        float ax = Mathf.Abs(d.x), ay = Mathf.Abs(d.y), az = Mathf.Abs(d.z);
        int f;
        if (ax >= ay && ax >= az) f = d.x >= 0 ? 0 : 2;
        else if (az >= ay) f = d.z >= 0 ? 1 : 3;
        else f = d.y >= 0 ? 4 : 5;
        float dn = Vector3.Dot(d, FaceN3[f]);
        a = Mathf.Atan(Vector3.Dot(d, FaceU[f]) / dn) * 4f / Mathf.PI;
        b = Mathf.Atan(Vector3.Dot(d, FaceV[f]) / dn) * 4f / Mathf.PI;
        return f;
    }

    /// Continuous grid coordinate (cell + fraction) of a direction: lat/long (u*W, v*H), or the
    /// cube atlas position. The integer part is the cell, the fraction where inside it.
    public static Vector2 GridPos(int w, int h, Vector3 dir)
    {
        if (IsCube(w, h))
        {
            int n = w / 3;
            int f = DirFace(dir.normalized, out float a, out float b);
            float gi = Mathf.Clamp((a + 1f) * 0.5f * n, 0f, n - 1e-3f);
            float gj = Mathf.Clamp((b + 1f) * 0.5f * n, 0f, n - 1e-3f);
            return new Vector2((f % 3) * n + gi, (f / 3) * n + gj);
        }
        var uv = SphereNoise.UV(dir);
        return new Vector2(uv.x * w, uv.y * h);
    }

    // ============================================================================================
    // CELLS <-> DIRECTIONS
    // ============================================================================================

    /// Unit direction (body-local) of a cell's centre.
    public static Vector3 CellDir(int w, int h, int x, int y) => PointDir(w, h, x + 0.5f, y + 0.5f, x, y);
    public static Vector3 CellDir(PlanetSurface s, int x, int y) => CellDir(s.width, s.height, x, y);

    /// Direction of grid point (gx, gy) taken in the frame of cell (cx, cy)'s face. On a cube the
    /// point may lie outside that face (corners, a little past an edge): it continues the face's
    /// projection rather than jumping into the atlas.
    public static Vector3 PointDir(int w, int h, float gx, float gy, int cx, int cy)
    {
        if (IsCube(w, h))
        {
            int n = w / 3;
            int f = FaceOf(w, cx, cy, out _, out _);
            float li = gx - (f % 3) * n, lj = gy - (f / 3) * n;
            return FaceDir(f, li / n * 2f - 1f, lj / n * 2f - 1f);
        }
        return SphereNoise.Dir(gx / w, gy / h);
    }

    /// Unit direction of a cell CORNER: (cx, cy) in 0..W, 0..H. Lat/long only (on a cube a corner
    /// belongs to several faces; use PointDir with the owning cell).
    public static Vector3 CornerDir(PlanetSurface s, int cx, int cy)
        => IsCube(s) ? PointDir(s.width, s.height, cx, cy, Mathf.Min(cx, s.width - 1), Mathf.Min(cy, s.height - 1))
                     : SphereNoise.Dir((float)cx / s.width, (float)cy / s.height);

    /// Map coordinate (u, v) of a cell's centre on the lat/long map (what the noise fields and every
    /// lat/long texture are sampled with). On a cube this is where the cell's centre falls in
    /// longitude/latitude, so per-cell generation can keep sampling the same fields.
    public static Vector2 CellUV(int w, int h, int x, int y)
        => IsCube(w, h) ? SphereNoise.UV(CellDir(w, h, x, y)) : new Vector2((x + 0.5f) / w, (y + 0.5f) / h);
    public static Vector2 CellUV(PlanetSurface s, int x, int y) => CellUV(s.width, s.height, x, y);

    /// Where a lat/long (u, v) — the form CellUV, POIs and the plate arrows store — lands on this world's
    /// map, as a 0..1 fraction of the map (the atlas on a cube, unchanged on lat/long).
    public static Vector2 MapFrac(PlanetSurface s, float u, float v)
    {
        if (s == null || !IsCube(s)) return new Vector2(u, v);
        var g = GridPos(s.width, s.height, SphereNoise.Dir(u, v));
        return new Vector2(g.x / s.width, g.y / s.height);
    }

    /// The cell under a lat/long (u, v).
    public static Vector2Int UVCell(PlanetSurface s, float u, float v)
    {
        if (s != null && IsCube(s)) return CellAt(s.width, s.height, SphereNoise.Dir(u, v));
        int w = s.width, h = s.height;
        return new Vector2Int(Mathf.Clamp(Mathf.FloorToInt(u * w), 0, w - 1), Mathf.Clamp(Mathf.FloorToInt(v * h), 0, h - 1));
    }

    /// Latitude of a cell's centre, -1 (south pole) .. 1 (north pole), as sin(latitude).
    public static float CellSinLat(int w, int h, int x, int y) => CellDir(w, h, x, y).y;

    /// The cell holding a body-local direction.
    public static Vector2Int CellAt(int w, int h, Vector3 localDir)
    {
        var g = GridPos(w, h, localDir);
        return new Vector2Int(Mathf.Clamp(Mathf.FloorToInt(g.x), 0, w - 1), Mathf.Clamp(Mathf.FloorToInt(g.y), 0, h - 1));
    }
    public static Vector2Int CellAt(PlanetSurface s, Vector3 localDir) => CellAt(s.width, s.height, localDir);

    /// Where inside its cell a direction falls, 0..1 on each axis (the cell's own x and y). Used to
    /// pick which half of a split cell the cursor is over.
    public static Vector2 InCell(PlanetSurface s, Vector3 localDir)
    {
        var g = GridPos(s.width, s.height, localDir);
        return new Vector2(g.x - Mathf.Floor(g.x), g.y - Mathf.Floor(g.y));
    }

    /// A cell's share of the globe's area (sums to about 1).
    public static float CellArea(PlanetSurface s, int y) => CellArea(s, 0, y);
    public static float CellArea(PlanetSurface s, int x, int y)
    {
        if (IsCube(s))
        {
            // Solid angle of the cell from its four corners (two spherical triangles), / 4 pi.
            var a = PointDir(s.width, s.height, x, y, x, y);
            var b = PointDir(s.width, s.height, x + 1, y, x, y);
            var c = PointDir(s.width, s.height, x + 1, y + 1, x, y);
            var d = PointDir(s.width, s.height, x, y + 1, x, y);
            return (TriSolid(a, b, c) + TriSolid(a, c, d)) / (4f * Mathf.PI);
        }
        float lat0 = ((float)y / s.height - 0.5f) * Mathf.PI;
        float lat1 = ((float)(y + 1) / s.height - 0.5f) * Mathf.PI;
        return (Mathf.Sin(lat1) - Mathf.Sin(lat0)) * 0.5f / s.width;
    }

    static float TriSolid(Vector3 a, Vector3 b, Vector3 c)
    {
        float num = Vector3.Dot(a, Vector3.Cross(b, c));
        float den = 1f + Vector3.Dot(a, b) + Vector3.Dot(b, c) + Vector3.Dot(c, a);
        return Mathf.Abs(2f * Mathf.Atan2(num, den));
    }

    /// Cells per radian of arc on the ball (equator for lat/long). Turns an angle into a cell count.
    public static float CellsPerRadian(int w, int h) => IsCube(w, h) ? (w / 3) / (Mathf.PI * 0.5f) : w / (2f * Mathf.PI);
    public static float CellsPerRadian(PlanetSurface s) => CellsPerRadian(s.width, s.height);

    /// Distance between two cells in cells, measured along the ball (great circle).
    public static float CellDistance(PlanetSurface s, Vector2Int a, Vector2Int b) => CellDistance(s.width, s.height, a, b);
    public static float CellDistance(int w, int h, Vector2Int a, Vector2Int b)
    {
        if (a == b) return 0f;
        float dot = Mathf.Clamp(Vector3.Dot(CellDir(w, h, a.x, a.y), CellDir(w, h, b.x, b.y)), -1f, 1f);
        return Mathf.Acos(dot) * CellsPerRadian(w, h);
    }

    // ============================================================================================
    // NEIGHBOURS AND OFFSETS (the topology)
    // ============================================================================================

    /// The four edge directions in a cell's OWN frame: 0 = +x (east), 1 = +y (north), 2 = -x, 3 = -y.
    public static readonly Vector2Int[] Dir4 = { new Vector2Int(1, 0), new Vector2Int(0, 1), new Vector2Int(-1, 0), new Vector2Int(0, -1) };

    public static bool Valid(PlanetSurface s, int x, int y) => s != null && x >= 0 && y >= 0 && x < s.width && y < s.height;

    /// Longitude wrap (lat/long). On a cube there is no wrap: the coordinate is returned unchanged.
    /// Prefer Step/Offset, which are right on both.
    public static int WrapX(PlanetSurface s, int x) => IsCube(s) ? x : ((x % s.width) + s.width) % s.width;
    public static int WrapX(int w, int h, int x) => IsCube(w, h) ? x : ((x % w) + w) % w;

    /// One step from cell (x, y) in direction k (0..3, the cell's own frame). False off the map (past
    /// a lat/long pole). On a cube, `turn` is how many quarter turns the frame rotated crossing a seam:
    /// moving on "the same way" from the new cell is direction (k + turn) & 3.
    public static bool Step(int w, int h, int x, int y, int k, out int nx, out int ny, out int turn)
    {
        turn = 0;
        var d = Dir4[k & 3];
        if (!IsCube(w, h))
        {
            ny = y + d.y;
            nx = ((x + d.x) % w + w) % w;
            return ny >= 0 && ny < h;
        }
        int n = w / 3;
        int f = FaceOf(w, x, y, out int i, out int j);
        int ti = i + d.x, tj = j + d.y;
        if (ti >= 0 && tj >= 0 && ti < n && tj < n) { nx = x + d.x; ny = y + d.y; return true; }
        // Across a seam: the cell on the neighbouring face that shares this cell's edge.
        Across(n, f, i, j, k, out nx, out ny);
        // Which way is "back" from the new cell? Going on straight is the opposite of that.
        int g = FaceOf(w, nx, ny, out int gi, out int gj);
        for (int back = 0; back < 4; back++)
        {
            var bd = Dir4[back];
            int bi = gi + bd.x, bj = gj + bd.y;
            if (bi >= 0 && bj >= 0 && bi < n && bj < n) continue;   // stays on the new face: not the seam
            Across(n, g, gi, gj, back, out int bx, out int by);
            if (bx == x && by == y) { turn = ((back + 2) - k + 8) & 3; break; }
        }
        return true;
    }
    public static bool Step(int w, int h, int x, int y, int k, out int nx, out int ny) => Step(w, h, x, y, k, out nx, out ny, out _);
    public static bool Step(PlanetSurface s, int x, int y, int k, out int nx, out int ny) => Step(s.width, s.height, x, y, k, out nx, out ny, out _);

    /// The cell across face f's edge in direction k from face cell (i, j), which must be on that edge.
    /// The two faces' grid lines meet exactly along a shared edge (equi-angular), so the midpoint of
    /// the cell's edge lies on the seam at the same angle on both faces: exact, no rounding risk.
    static void Across(int n, int f, int i, int j, int k, out int nx, out int ny)
    {
        float a = k == 0 ? 1f : k == 2 ? -1f : (i + 0.5f) / n * 2f - 1f;
        float b = k == 1 ? 1f : k == 3 ? -1f : (j + 0.5f) / n * 2f - 1f;
        Vector3 axis = k == 0 ? FaceU[f] : k == 2 ? -FaceU[f] : k == 1 ? FaceV[f] : -FaceV[f];
        int g = 0;
        for (int q = 0; q < 6; q++) if (Vector3.Dot(FaceN3[q], axis) > 0.5f) { g = q; break; }
        Vector3 m = FaceN3[f] + FaceU[f] * Mathf.Tan(a * Mathf.PI * 0.25f) + FaceV[f] * Mathf.Tan(b * Mathf.PI * 0.25f);
        float dn = Vector3.Dot(m, FaceN3[g]);
        float a2 = Mathf.Atan(Vector3.Dot(m, FaceU[g]) / dn) * 4f / Mathf.PI;
        float b2 = Mathf.Atan(Vector3.Dot(m, FaceV[g]) / dn) * 4f / Mathf.PI;
        int i2 = Mathf.Clamp(Mathf.FloorToInt((a2 + 1f) * 0.5f * n), 0, n - 1);
        int j2 = Mathf.Clamp(Mathf.FloorToInt((b2 + 1f) * 0.5f * n), 0, n - 1);
        nx = AtlasX(n, g, i2); ny = AtlasY(n, g, j2);
    }

    /// The cell `dx` steps along x then `dy` steps along y from (x, y), in (x, y)'s frame, turning with
    /// the frame at every seam. False if a lat/long walk runs off a pole. For a whole area around a
    /// cell prefer Disc/Box, which avoid walking.
    public static bool Offset(int w, int h, int x, int y, int dx, int dy, out int nx, out int ny)
    {
        nx = x; ny = y;
        if (!IsCube(w, h))
        {
            ny = y + dy;
            nx = ((x + dx) % w + w) % w;
            return ny >= 0 && ny < h;
        }
        int n = w / 3;
        // Fast path: stays on the same face.
        int f = FaceOf(w, x, y, out int i, out int j);
        if (i + dx >= 0 && i + dx < n && j + dy >= 0 && j + dy < n) { nx = x + dx; ny = y + dy; return true; }
        int rot = 0;   // quarter turns the frame has made so far
        int kx = dx >= 0 ? 0 : 2, ky = dy >= 0 ? 1 : 3;
        int cx = x, cy = y;
        for (int s = 0; s < Mathf.Abs(dx); s++)
        {
            Step(w, h, cx, cy, (kx + rot) & 3, out cx, out cy, out int t);
            rot = (rot + t) & 3;
        }
        for (int s = 0; s < Mathf.Abs(dy); s++)
        {
            Step(w, h, cx, cy, (ky + rot) & 3, out cx, out cy, out int t);
            rot = (rot + t) & 3;
        }
        nx = cx; ny = cy;
        return true;
    }
    public static bool Offset(PlanetSurface s, int x, int y, int dx, int dy, out int nx, out int ny) => Offset(s.width, s.height, x, y, dx, dy, out nx, out ny);

    /// The 8 surrounding cells (edges and corners) of (x, y), each once. At a cube corner, where three
    /// faces meet, there are only 7 distinct cells.
    public static int Neighbours8(int w, int h, int x, int y, List<Vector2Int> into)
    {
        into.Clear();
        for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                if (dx == 0 && dy == 0) continue;
                if (!Offset(w, h, x, y, dx, dy, out int nx, out int ny)) continue;
                var c = new Vector2Int(nx, ny);
                if (c.x == x && c.y == y) continue;
                if (!into.Contains(c)) into.Add(c);
            }
        return into.Count;
    }

    /// Every cell within `radius` cells (great-circle) of (x, y), centre included. A flood outward from
    /// the centre, so it crosses seams and wraps on either layout.
    public static void Disc(int w, int h, int x, int y, float radius, List<Vector2Int> into)
    {
        into.Clear();
        Vector3 c = CellDir(w, h, x, y);
        float maxAng = (radius + 0.01f) / CellsPerRadian(w, h);
        float minDot = Mathf.Cos(Mathf.Min(maxAng, Mathf.PI));
        var seen = new HashSet<int>();
        var q = new Queue<Vector2Int>();
        var start = new Vector2Int(x, y);
        seen.Add(y * w + x); q.Enqueue(start); into.Add(start);
        while (q.Count > 0)
        {
            var p = q.Dequeue();
            for (int k = 0; k < 4; k++)
            {
                if (!Step(w, h, p.x, p.y, k, out int nx, out int ny)) continue;
                int key = ny * w + nx;
                if (!seen.Add(key)) continue;
                if (Vector3.Dot(CellDir(w, h, nx, ny), c) < minDot) continue;
                var nc = new Vector2Int(nx, ny);
                into.Add(nc); q.Enqueue(nc);
            }
        }
    }
    public static void Disc(PlanetSurface s, int x, int y, float radius, List<Vector2Int> into) => Disc(s.width, s.height, x, y, radius, into);

    /// Can a rectangular footprint (fw x fh cells, anchored at its lower-left (x, y)) sit here? On a
    /// cube a footprint may not cross a face seam (first version, per the plan); on lat/long it may
    /// wrap east-west but not run past a pole.
    public static bool FootprintFits(int w, int h, int x, int y, int fw, int fh)
    {
        if (fw <= 0 || fh <= 0) return false;
        if (IsCube(w, h))
        {
            if (x < 0 || y < 0 || x >= w || y >= h) return false;
            int n = w / 3;
            FaceOf(w, x, y, out int i, out int j);
            return i + fw <= n && j + fh <= n;
        }
        return y >= 0 && y + fh <= h;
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
    // "North" and "east" are the cell's own frame (on a cube, its face's).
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

        // The lat/long poles are one point; a split cell there would be a sliver, so caps stay whole.
        if (!IsCube(s) && (y == 0 || y == s.height - 1)) return;

        TerrainType a = t.type;
        TerrainType e = TypeAt(s, x, y, 0), n = TypeAt(s, x, y, 1);
        TerrainType w = TypeAt(s, x, y, 2), so = TypeAt(s, x, y, 3);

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
        if (!Valid(s, x, y)) { if (IsCube(s)) return; x = WrapX(s, x); if (!Valid(s, x, y)) return; }
        ComputeSplit(s, x, y);
        for (int k = 0; k < 4; k++)
            if (Step(s, x, y, k, out int nx, out int ny)) ComputeSplit(s, nx, ny);
    }

    static TerrainType TypeAt(PlanetSurface s, int x, int y, int k)
    {
        if (!Step(s, x, y, k, out int nx, out int ny)) return (TerrainType)(-1);
        var t = s.tiles[nx, ny];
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
