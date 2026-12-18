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
