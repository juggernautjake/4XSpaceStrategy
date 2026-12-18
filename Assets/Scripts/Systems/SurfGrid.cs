using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// SURFACE GRID HELPERS FOR THE GAMEPLAY SYSTEMS (cube-sphere migration, 2026-12-18)
//
// Thin, allocation-free wrappers over SphereGrid (docs/cube-sphere-plan.md) for the patterns the
// Systems code keeps needing: an edge neighbour, a "same face?" test, a circle of cells, a ring-ordered
// search, a chamfer distance field over the ball.
//
// THE RULE THESE KEEP: on a LAT/LONG grid every helper returns exactly what the old hand-written code
// did (raw x +/- 1 neighbours, no wrap where the old code had none), so a lat/long world behaves as it
// always has. On a CUBE-SPHERE grid they go through SphereGrid.Step / Offset, so they cross face seams
// with the right turn of frame. Callers that wrapped longitude by hand keep doing so on lat/long only.
//
// Main thread only: the scratch buffers are shared.
// ============================================================================================
static class SurfGrid
{
    /// The refusal a footprint gets when it would straddle two cube faces.
    public const string FaceEdgeWhy = "can't build across a face edge";

    public static bool Cube(PlanetSurface s) => SphereGrid.IsCube(s);
    public static bool Cube(CelestialBody b) => b != null && SphereGrid.IsCube(b.surface);

    public static bool Valid(PlanetSurface s, Vector2Int c) => SphereGrid.Valid(s, c.x, c.y);

    // ---------------------------------------------------------------------------------------------
    // NEIGHBOURS
    // ---------------------------------------------------------------------------------------------

    /// Edge neighbour k (0 = +x, 1 = +y, 2 = -x, 3 = -y) of cell c. LAT/LONG: the raw offset c + Dir4[k],
    /// unwrapped and unchecked, exactly what `c + Vector2Int.right` etc. always gave (callers bound-check
    /// as before). CUBE: SphereGrid.Step, which crosses seams.
    public static Vector2Int Nb(PlanetSurface s, Vector2Int c, int k)
    {
        if (s != null && SphereGrid.IsCube(s) && SphereGrid.Valid(s, c.x, c.y)
            && SphereGrid.Step(s.width, s.height, c.x, c.y, k, out int nx, out int ny))
            return new Vector2Int(nx, ny);
        return c + SphereGrid.Dir4[k & 3];
    }

    /// As Nb, but on a cube only within c's own face: a step across a seam gives (-1, -1), which every
    /// bounds check and cell lookup rejects. For footprints and merges, which may not straddle a seam.
    public static Vector2Int NbSameFace(PlanetSurface s, Vector2Int c, int k)
    {
        var n = c + SphereGrid.Dir4[k & 3];
        if (s == null || !SphereGrid.IsCube(s)) return n;
        if (!SphereGrid.Valid(s, n.x, n.y) || !SphereGrid.Valid(s, c.x, c.y)) return new Vector2Int(-1, -1);
        return FaceOf(s, n) == FaceOf(s, c) ? n : new Vector2Int(-1, -1);
    }

    /// Wrapped edge neighbour, valid on both layouts: lat/long wraps longitude and stops at the poles
    /// (false), a cube crosses seams. For code that already wrapped by hand on lat/long.
    public static bool Step(PlanetSurface s, int x, int y, int k, out int nx, out int ny)
        => SphereGrid.Step(s.width, s.height, x, y, k, out nx, out ny);

    /// The face a cell is on (0 on lat/long, which is one "face").
    public static int FaceOf(PlanetSurface s, Vector2Int c)
        => s != null && SphereGrid.IsCube(s) ? SphereGrid.FaceOf(s.width, c.x, c.y, out _, out _) : 0;

    /// Are all these cells on one cube face (always true on lat/long)? Invalid cells fail on a cube.
    /// A drawn stroke's cells grouped by cube face, in the order the stroke first reaches each face.
    /// One group on lat/long or when the stroke stays on one face. (2026-12-18: roads and painted
    /// fields cross seams by becoming one piece per face; the pieces touch across the seam, and every
    /// network walk steps through SphereGrid.Step, so they still join up.)
    public static List<List<Vector2Int>> SplitByFace(PlanetSurface s, IEnumerable<Vector2Int> cells)
    {
        var groups = new List<List<Vector2Int>>();
        if (cells == null) return groups;
        if (s == null || !SphereGrid.IsCube(s)) { groups.Add(new List<Vector2Int>(cells)); return groups; }
        var byFace = new Dictionary<int, List<Vector2Int>>();
        foreach (var c in cells)
        {
            int f = SphereGrid.Valid(s, c.x, c.y) ? SphereGrid.FaceOf(s.width, c.x, c.y, out _, out _) : -1;
            if (!byFace.TryGetValue(f, out var g)) { g = new List<Vector2Int>(); byFace[f] = g; groups.Add(g); }
            g.Add(c);
        }
        return groups;
    }

    /// Every per-face piece of a stroke passes the building's shape rules (BuildShapeRules.Validate).
    public static bool PiecesValid(PlanetSurface s, SurfaceBuildingInfo info, List<Vector2Int> cells, out string why)
    {
        why = null;
        var groups = SplitByFace(s, cells);
        foreach (var g in groups)
        {
            if (g.Count > 0 && !SphereGrid.Valid(s, g[0].x, g[0].y)) { why = "off the map"; return false; }
            if (!BuildShapeRules.Validate(info, g, out why))
            {
                if (groups.Count > 1) why = "the part past the face edge: " + why;
                return false;
            }
        }
        return true;
    }

    public static bool OneFace(PlanetSurface s, IEnumerable<Vector2Int> cells)
    {
        if (s == null || !SphereGrid.IsCube(s) || cells == null) return true;
        int f = -1;
        foreach (var c in cells)
        {
            if (!SphereGrid.Valid(s, c.x, c.y)) return false;
            int g = SphereGrid.FaceOf(s.width, c.x, c.y, out _, out _);
            if (f < 0) f = g; else if (g != f) return false;
        }
        return true;
    }

    /// Does an authored (rotated, origin-normalised) shape anchored at (x, y) fit on the grid without
    /// crossing a cube seam? Always true on lat/long (the per-cell bounds checks decide there, as before).
    public static bool ShapeFits(PlanetSurface s, int x, int y, Vector2Int[] shape)
    {
        if (s == null || !SphereGrid.IsCube(s) || shape == null || shape.Length == 0) return true;
        int fw = 1, fh = 1;
        for (int i = 0; i < shape.Length; i++)
        {
            if (shape[i].x + 1 > fw) fw = shape[i].x + 1;
            if (shape[i].y + 1 > fh) fh = shape[i].y + 1;
        }
        return SphereGrid.FootprintFits(s.width, s.height, x, y, fw, fh);
    }

    // ---------------------------------------------------------------------------------------------
    // VISITED STAMPS (an int per cell, bumped per search: no clearing, no allocation)
    // ---------------------------------------------------------------------------------------------
    static int[] stamp = new int[0];
    static int stampGen;

    static int NewStamp(int cells)
    {
        if (stamp.Length < cells) { stamp = new int[cells]; stampGen = 0; }
        stampGen++;
        if (stampGen == int.MaxValue) { System.Array.Clear(stamp, 0, stamp.Length); stampGen = 1; }
        return stampGen;
    }

    static readonly Queue<Vector2Int> scratchQ = new Queue<Vector2Int>();
    static readonly List<Vector2Int> scratch8 = new List<Vector2Int>(8);

    // ---------------------------------------------------------------------------------------------
    // CIRCLES
    // ---------------------------------------------------------------------------------------------

    /// Direction of a continuous grid point (cell units: a cell's centre is x + 0.5) on either layout.
    public static Vector3 PointDir(PlanetSurface s, float gx, float gy)
    {
        int cx = Mathf.Clamp(Mathf.FloorToInt(gx), 0, s.width - 1), cy = Mathf.Clamp(Mathf.FloorToInt(gy), 0, s.height - 1);
        return SphereGrid.PointDir(s.width, s.height, gx, gy, cx, cy);
    }

    /// Great-circle distance in cells between two grid points (cell units).
    public static float PointDistance(PlanetSurface s, Vector2 a, Vector2 b)
    {
        float dot = Mathf.Clamp(Vector3.Dot(PointDir(s, a.x, a.y), PointDir(s, b.x, b.y)), -1f, 1f);
        return Mathf.Acos(dot) * SphereGrid.CellsPerRadian(s);
    }

    /// Every cell whose CENTRE is within `radius` cells (great circle) of direction `centre`, flooding out
    /// from cell `start` (which should hold the centre). The same answer as SphereGrid.Disc when `centre`
    /// is a cell centre, without its per-call allocations. Adds to `into` (a list or set); does not clear.
    public static void DiscAround(PlanetSurface s, Vector3 centre, Vector2Int start, float radius, ICollection<Vector2Int> into)
    {
        if (s == null || radius < 0f || !SphereGrid.Valid(s, start.x, start.y)) return;
        int w = s.width, h = s.height;
        float maxAng = (radius + 0.01f) / SphereGrid.CellsPerRadian(w, h);
        float minDot = Mathf.Cos(Mathf.Min(maxAng, Mathf.PI));
        int g = NewStamp(w * h);
        var q = scratchQ;
        q.Clear();
        stamp[start.y * w + start.x] = g;
        q.Enqueue(start);
        bool first = true;
        while (q.Count > 0)
        {
            var p = q.Dequeue();
            bool inside = Vector3.Dot(SphereGrid.CellDir(w, h, p.x, p.y), centre) >= minDot;
            if (inside) into.Add(p);
            // The start cell always floods (the centre may sit off its middle); others only from inside.
            if (!inside && !first) continue;
            first = false;
            for (int k = 0; k < 4; k++)
            {
                if (!SphereGrid.Step(w, h, p.x, p.y, k, out int nx, out int ny)) continue;
                int key = ny * w + nx;
                if (stamp[key] == g) continue;
                stamp[key] = g;
                if (Vector3.Dot(SphereGrid.CellDir(w, h, nx, ny), centre) < minDot) continue;
                q.Enqueue(new Vector2Int(nx, ny));
            }
        }
    }

    /// Cells within `radius` of cell (x, y)'s centre (SphereGrid.Disc, allocation-free). Adds to `into`.
    public static void Disc(PlanetSurface s, int x, int y, float radius, ICollection<Vector2Int> into)
    {
        if (s == null || !SphereGrid.Valid(s, x, y)) return;
        DiscAround(s, SphereGrid.CellDir(s.width, s.height, x, y), new Vector2Int(x, y), radius, into);
    }

    /// Cells within `radius` of a continuous grid point (cell units). Adds to `into`.
    public static void DiscAtPoint(PlanetSurface s, Vector2 point, float radius, ICollection<Vector2Int> into)
    {
        if (s == null) return;
        var start = new Vector2Int(Mathf.Clamp(Mathf.FloorToInt(point.x), 0, s.width - 1),
                                   Mathf.Clamp(Mathf.FloorToInt(point.y), 0, s.height - 1));
        DiscAround(s, PointDir(s, point.x, point.y), start, radius, into);
    }

    // A small cache of discs around cells, for code that asks the same circle again and again.
    struct DiscKey : System.IEquatable<DiscKey>
    {
        public PlanetSurface s; public int x, y, r100;
        public bool Equals(DiscKey o) => ReferenceEquals(s, o.s) && x == o.x && y == o.y && r100 == o.r100;
        public override bool Equals(object o) => o is DiscKey k && Equals(k);
        public override int GetHashCode()
            => ((System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(s) * 397 ^ x) * 397 ^ y) * 397 ^ r100;
    }
    static readonly Dictionary<DiscKey, List<Vector2Int>> discCache = new Dictionary<DiscKey, List<Vector2Int>>();

    /// SphereGrid.Disc around cell (x, y), cached (keyed by surface, cell and radius). Read-only: do not
    /// modify or keep past a terrain rebuild. Up to a few thousand discs are kept, then the cache resets.
    public static List<Vector2Int> DiscCached(PlanetSurface s, int x, int y, float radius)
    {
        var key = new DiscKey { s = s, x = x, y = y, r100 = Mathf.RoundToInt(radius * 100f) };
        if (discCache.TryGetValue(key, out var list)) return list;
        if (discCache.Count > 4096) discCache.Clear();
        list = new List<Vector2Int>();
        Disc(s, x, y, radius, list);
        discCache[key] = list;
        return list;
    }

    // ---------------------------------------------------------------------------------------------
    // RING-ORDERED SEARCH (the cube's answer to "spiral outward in square rings from (cx, cy)")
    // ---------------------------------------------------------------------------------------------

    /// Every cell within `rMax` 8-neighbour steps of (x, y), nearest ring first: breadth-first over
    /// Neighbours8, which on a flat grid is exactly the square rings of a (dx, dy) spiral and on a cube
    /// carries on round the seams. `into` is cleared. One list's worth of allocation; none per cell.
    public static void Rings(PlanetSurface s, int x, int y, int rMax, List<Vector2Int> into)
    {
        into.Clear();
        if (s == null || !SphereGrid.Valid(s, x, y)) return;
        int w = s.width, h = s.height;
        int g = NewStamp(w * h);
        stamp[y * w + x] = g;
        into.Add(new Vector2Int(x, y));
        int ringStart = 0, ringEnd = 1;
        for (int r = 1; r <= rMax && ringStart < ringEnd; r++)
        {
            for (int i = ringStart; i < ringEnd; i++)
            {
                var p = into[i];
                SphereGrid.Neighbours8(w, h, p.x, p.y, scratch8);
                for (int k = 0; k < scratch8.Count; k++)
                {
                    var n = scratch8[k];
                    int key = n.y * w + n.x;
                    if (stamp[key] == g) continue;
                    stamp[key] = g;
                    into.Add(n);
                }
            }
            ringStart = ringEnd;
            ringEnd = into.Count;
        }
    }

    // ---------------------------------------------------------------------------------------------
    // DISTANCE FIELDS
    // ---------------------------------------------------------------------------------------------

    static float[] hk = new float[256];
    static int[] hv = new int[256];
    static int hn;

    static void HPush(float k, int v)
    {
        if (hn == hk.Length) { System.Array.Resize(ref hk, hn * 2); System.Array.Resize(ref hv, hn * 2); }
        int i = hn++;
        while (i > 0)
        {
            int up = (i - 1) >> 1;
            if (hk[up] <= k) break;
            hk[i] = hk[up]; hv[i] = hv[up]; i = up;
        }
        hk[i] = k; hv[i] = v;
    }

    static int HPop(out float k)
    {
        k = hk[0]; int top = hv[0];
        hn--;
        if (hn > 0)
        {
            float lk = hk[hn]; int lv = hv[hn];
            int i = 0;
            while (true)
            {
                int l = i * 2 + 1;
                if (l >= hn) break;
                int r = l + 1;
                int m = r < hn && hk[r] < hk[l] ? r : l;
                if (hk[m] >= lk) break;
                hk[i] = hk[m]; hv[i] = hv[m]; i = m;
            }
            hk[i] = lk; hv[i] = lv;
        }
        return top;
    }

    static readonly int[] D8x = { 1, -1, 0, 0, 1, 1, -1, -1 };
    static readonly int[] D8y = { 0, 0, 1, -1, 1, -1, 1, -1 };

    /// The chamfer distance transform (1 per edge step, sqrt 2 per diagonal) over the ball: `dist` holds
    /// W*H values indexed y * W + x, 0 at the sources and anything >= `far` elsewhere, and comes back with
    /// each cell's distance to the nearest source (cells no source reaches stay as they were). Dijkstra
    /// over the 8 neighbours from SphereGrid.Offset, so it crosses cube seams and wraps lat/long longitude.
    /// What a two-sweep chamfer gives on a flat grid, for any layout.
    public static void ChamferField(PlanetSurface s, float[] dist, float far)
    {
        int w = s.width, h = s.height, n = w * h;
        hn = 0;
        for (int i = 0; i < n; i++) if (dist[i] < far) HPush(dist[i], i);
        const float D2 = 1.41421356f;
        while (hn > 0)
        {
            int cur = HPop(out float d);
            if (d > dist[cur]) continue;
            int cx = cur % w, cy = cur / w;
            for (int k = 0; k < 8; k++)
            {
                if (!SphereGrid.Offset(w, h, cx, cy, D8x[k], D8y[k], out int nx, out int ny)) continue;
                int ni = ny * w + nx;
                if (ni == cur) continue;
                float nd = d + (k < 4 ? 1f : D2);
                if (nd < dist[ni]) { dist[ni] = nd; HPush(nd, ni); }
            }
        }
    }
}
