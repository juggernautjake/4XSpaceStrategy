using System.Collections.Generic;
using UnityEngine;

/// UI-side helpers over SphereGrid (cube-sphere migration, 2026-12-18, docs/cube-sphere-plan.md).
///
/// The 2D Planet View draws the tile array as a picture: the lat/long map, or on a cube-sphere the
/// 3 x 2 atlas of six faces as it is. Inside one face the picture's left/right/up/down ARE the cell's
/// own -x/+x/-y/+y, so the topology calls below (SphereGrid.Step, k = 0 +x, 1 +y, 2 -x, 3 -y) give
/// the true neighbour on each side of a cell in the picture, across seams included. On lat/long they
/// reproduce the old `(x +/- 1 + w) % w` wrap and the pole as an edge exactly.
public static class SurfaceGridUI
{
    /// Flat index (y * w + x) of cell (x, y)'s neighbour in direction k, or -1 past a lat/long pole.
    public static int NeighbourIndex(int w, int h, int x, int y, int k)
    {
        // Lat/long fast path: the old arithmetic, unchanged.
        if (!SphereGrid.IsCube(w, h))
        {
            switch (k & 3)
            {
                case 0: return y * w + (x + 1) % w;
                case 2: return y * w + (x - 1 + w) % w;
                case 1: return y + 1 < h ? (y + 1) * w + x : -1;
                default: return y > 0 ? (y - 1) * w + x : -1;
            }
        }
        return SphereGrid.Step(w, h, x, y, k, out int nx, out int ny) ? ny * w + nx : -1;
    }

    /// Normalise an arbitrary cell coordinate onto the map: lat/long wraps x (the old `((x % w) + w) % w`)
    /// and rejects rows past a pole; a cube does not wrap, so anything off the atlas is rejected.
    public static bool Normalise(int w, int h, ref int x, int y)
    {
        if (y < 0 || y >= h) return false;
        if (SphereGrid.IsCube(w, h)) return x >= 0 && x < w;
        x = ((x % w) + w) % w;
        return true;
    }

    public static Vector2Int Normalise(int w, int h, Vector2Int c)
        => SphereGrid.IsCube(w, h) ? c : new Vector2Int(((c.x % w) + w) % w, c.y);

    /// Does a footprint whose cells are `cells` (absolute, as the placement code builds them) fit the
    /// grid's rules? On a cube no footprint may cross a face seam (SphereGrid.FootprintFits on its
    /// bounding box); on lat/long this always answers true (wrap and pole rules are the placement
    /// code's, unchanged). For PREVIEWS only: placement itself is BuildPlacement's.
    public static bool FootprintOnOneFace(PlanetSurface s, IReadOnlyList<Vector2Int> cells)
    {
        if (s == null || cells == null || cells.Count == 0 || !SphereGrid.IsCube(s)) return true;
        int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;
        for (int i = 0; i < cells.Count; i++)
        {
            var c = cells[i];
            if (c.x < minX) minX = c.x; if (c.x > maxX) maxX = c.x;
            if (c.y < minY) minY = c.y; if (c.y > maxY) maxY = c.y;
        }
        return SphereGrid.FootprintFits(s.width, s.height, minX, minY, maxX - minX + 1, maxY - minY + 1);
    }

    /// Can a straight line between two points (in cell units, as drawn on the 2D map) be drawn without
    /// lying? Lat/long: unless it spans more than half the map (it would cross the date line the long
    /// way). Cube-sphere: only when both ends sit on the same face, or on neighbouring faces of the
    /// atlas's bottom row (0|1, 1|2), where the picture is continuous; anything else crosses a seam
    /// that the picture tears apart, and a line across the atlas would join two far-off squares.
    /// To DRAW a line either way, use LinePieces (below): it returns this line whole when this says
    /// yes, and the pieces up to each edge when it says no.
    public static bool LineDrawable(int w, int h, Vector2 a, Vector2 b)
    {
        if (!SphereGrid.IsCube(w, h)) return Mathf.Abs(a.x - b.x) <= w * 0.5f;
        int n = w / 3;
        if (n <= 0) return false;
        int ca = Mathf.Clamp(Mathf.FloorToInt(a.x / n), 0, 2), ra = Mathf.Clamp(Mathf.FloorToInt(a.y / n), 0, 1);
        int cb = Mathf.Clamp(Mathf.FloorToInt(b.x / n), 0, 2), rb = Mathf.Clamp(Mathf.FloorToInt(b.y / n), 0, 1);
        if (ca == cb && ra == rb) return true;
        return ra == 0 && rb == 0 && Mathf.Abs(ca - cb) == 1;
    }

    // ---- Lines across seams (2026-12-18) ---------------------------------------------------------
    //
    // A line between two map points (wires, feed spans, a route's dots, a car's step) used to be drawn
    // straight across the picture, or left out when LineDrawable said no. Both are wrong where the two
    // points are neighbours on the ball but far apart on the picture: a cube face seam, or the lat/long
    // date line. LinePieces cuts such a line into the straight pieces the picture CAN show: on the first
    // face from the point to the edge where the line leaves it, and on the next from where it enters to
    // the other point (and so on, through any face in between). A line LineDrawable accepts comes back
    // as itself, one piece, so every line within one face (or one continuous strip) looks as before.

    /// Face of a map point (cell units), as FaceOf counts them.
    static int PointFace(int w, int h, Vector2 p)
        => SphereGrid.FaceOf(w, Mathf.Clamp(Mathf.FloorToInt(p.x), 0, w - 1), Mathf.Clamp(Mathf.FloorToInt(p.y), 0, h - 1), out _, out _);

    /// Body-local direction of a map point (cell units), in its own face's frame.
    static Vector3 PointDirOf(int w, int h, Vector2 p)
        => SphereGrid.PointDir(w, h, p.x, p.y, Mathf.Clamp(Mathf.FloorToInt(p.x), 0, w - 1), Mathf.Clamp(Mathf.FloorToInt(p.y), 0, h - 1));

    /// Faces the atlas shows touching as they touch on the ball (row 0: 0|1, 1|2): no break there.
    static bool FacesJoin(int fa, int fb) => fa == fb || (fa < 3 && fb < 3 && Mathf.Abs(fa - fb) == 1);

    /// The point a fraction t of the way from a to b (map points, cell units) as the map shows it: a
    /// plain lerp for a line LineDrawable accepts (unchanged); across a cube seam, the point that far
    /// along the great circle on the ball, mapped back onto the atlas; across the lat/long date line,
    /// the short way round, wrapped back onto the map.
    public static Vector2 PointAlong(int w, int h, Vector2 a, Vector2 b, float t)
    {
        if (LineDrawable(w, h, a, b)) return Vector2.Lerp(a, b, t);
        if (!SphereGrid.IsCube(w, h))
        {
            var bu = new Vector2(b.x - Mathf.Sign(b.x - a.x) * w, b.y);
            var p = Vector2.Lerp(a, bu, t);
            p.x = Mathf.Repeat(p.x, w);
            return p;
        }
        if (t <= 0f) return a;
        if (t >= 1f) return b;
        return SphereGrid.GridPos(w, h, Vector3.Slerp(PointDirOf(w, h, a), PointDirOf(w, h, b), t));
    }

    /// The straight pieces to draw for a line from a to b (map points, cell units), appended to `into`
    /// as PAIRS (start, end). A line the map can show whole is one piece, a -> b exactly. One that
    /// crosses the lat/long date line is two, each run to the map's edge; one that crosses a cube face
    /// seam is followed along the ball and broken wherever it passes between faces the atlas does not
    /// show touching, each run ending on its face's edge. Returns the number of pieces added.
    public static int LinePieces(int w, int h, Vector2 a, Vector2 b, List<Vector2> into)
    {
        if (into == null || w <= 0 || h <= 0) return 0;
        if (LineDrawable(w, h, a, b)) { into.Add(a); into.Add(b); return 1; }

        if (!SphereGrid.IsCube(w, h))
        {
            // Lat/long: the short way round crosses x = 0 (going west) or x = w (going east).
            float bx = b.x - Mathf.Sign(b.x - a.x) * w;              // b, unwrapped beside a
            float edge = bx < a.x ? 0f : w;                           // where a's side meets the seam
            float dx = bx - a.x;
            float t = Mathf.Abs(dx) > 1e-6f ? Mathf.Clamp01((edge - a.x) / dx) : 0f;
            float y = Mathf.Lerp(a.y, b.y, t);
            int n = 0;
            var e0 = new Vector2(edge, y);
            var e1 = new Vector2(edge == 0f ? w : 0f, y);
            if ((e0 - a).sqrMagnitude > 1e-8f) { into.Add(a); into.Add(e0); n++; }
            if ((b - e1).sqrMagnitude > 1e-8f) { into.Add(e1); into.Add(b); n++; }
            return n;
        }

        // Cube-sphere: walk the great circle from a to b in steps of about two cells, mapping each step
        // onto the atlas with GridPos (the same projection the map is drawn in). Consecutive steps on
        // faces the atlas shows touching are joined; between any others the exact edge is found by
        // bisection and the line breaks there.
        var da = PointDirOf(w, h, a);
        var db = PointDirOf(w, h, b);
        float cells = Vector3.Angle(da, db) * Mathf.Deg2Rad * SphereGrid.CellsPerRadian(w, h);
        int steps = Mathf.Clamp(Mathf.CeilToInt(cells / 2f), 2, 128);

        int added = 0;
        Vector2 prev = a;
        int fPrev = PointFace(w, h, a);
        float tPrev = 0f;
        for (int k = 1; k <= steps; k++)
        {
            float t = (float)k / steps;
            Vector2 p = k == steps ? b : SphereGrid.GridPos(w, h, Vector3.Slerp(da, db, t));
            int f = PointFace(w, h, p);
            // Usually once round; again for each further face boundary between the two steps (a corner).
            for (int guard = 0; ; guard++)
            {
                if (FacesJoin(fPrev, f))
                {
                    if ((p - prev).sqrMagnitude > 1e-8f) { into.Add(prev); into.Add(p); added++; }
                    prev = p; fPrev = f; tPrev = t;
                    break;
                }
                if (guard >= 4) { prev = p; fPrev = f; tPrev = t; break; }   // never expected; skip the step
                float lo = tPrev, hi = t;
                for (int it = 0; it < 22; it++)
                {
                    float mid = (lo + hi) * 0.5f;
                    if (FacesJoin(fPrev, PointFace(w, h, SphereGrid.GridPos(w, h, Vector3.Slerp(da, db, mid))))) lo = mid; else hi = mid;
                }
                var pOut = lo <= 0f ? a : SphereGrid.GridPos(w, h, Vector3.Slerp(da, db, lo));
                var pIn = hi >= 1f ? b : SphereGrid.GridPos(w, h, Vector3.Slerp(da, db, hi));
                if ((pOut - prev).sqrMagnitude > 1e-8f) { into.Add(prev); into.Add(pOut); added++; }
                prev = pIn; fPrev = PointFace(w, h, pIn); tPrev = hi;
            }
        }
        return added;
    }

    // ---- Cached discs ---------------------------------------------------------------------------
    //
    // Disc floods and allocates; the UI asks for the same few circles over and over (range rings
    // under a held building, the hover ring). One small cache, keyed on grid, centre and radius.

    struct DiscKey
    {
        public int w, h, x, y; public float r;
        public bool Eq(DiscKey o) => w == o.w && h == o.h && x == o.x && y == o.y && Mathf.Approximately(r, o.r);
    }

    const int DiscSlots = 8;
    static readonly DiscKey[] discKeys = new DiscKey[DiscSlots];
    static readonly List<Vector2Int>[] discVals = new List<Vector2Int>[DiscSlots];
    static int discNext;

    /// Every cell within `radius` cells (great circle) of (x, y). Cached: do not modify the list.
    public static List<Vector2Int> Disc(int w, int h, int x, int y, float radius)
    {
        var k = new DiscKey { w = w, h = h, x = x, y = y, r = radius };
        for (int i = 0; i < DiscSlots; i++)
            if (discVals[i] != null && discKeys[i].Eq(k)) return discVals[i];
        int slot = discNext; discNext = (discNext + 1) % DiscSlots;
        var list = discVals[slot] ?? (discVals[slot] = new List<Vector2Int>(64));
        SphereGrid.Disc(w, h, x, y, radius, list);
        discKeys[slot] = k;
        return list;
    }
}
