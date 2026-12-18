using UnityEngine;

/// NEIGHBOUR STEPS FOR THE GENERATION PASSES (2026-12-18, docs/cube-sphere-plan.md).
///
/// The flood fills, despeckle, shore, plate-map and index passes all walk a world's tile grid one
/// cell at a time, hundreds of thousands of times per world while it loads. This is a thin,
/// allocation-free layer over SphereGrid for them:
///
///   * LAT/LONG: every call reproduces the old hand-written rule exactly (x wraps east-west, y stops
///     at the poles), so a lat/long world generates bit-for-bit as it did.
///   * CUBE: a step inside a face is plain arithmetic; only a step across a seam goes to
///     SphereGrid.Step, which finds the cell on the neighbouring face (and turns the frame).
///
/// Indices are flat `y * w + x`, the layout every per-world array in these passes already uses.
/// For a walk of more than one step (a diagonal, a ring) use SphereGrid.Offset, which has the same
/// fast path inside a face.
static class GridWalk
{
    /// One edge step from (x, y) in direction k (SphereGrid.Dir4: 0 +x, 1 +y, 2 -x, 3 -y, the cell's
    /// own frame). Returns the neighbour's flat index, or -1 off the map (past a lat/long pole).
    public static int Step(int w, int h, bool cube, int x, int y, int k)
    {
        if (!cube)
        {
            switch (k & 3)
            {
                case 0: return y * w + (x + 1 >= w ? 0 : x + 1);
                case 1: return y + 1 < h ? (y + 1) * w + x : -1;
                case 2: return y * w + (x - 1 < 0 ? w - 1 : x - 1);
                default: return y - 1 >= 0 ? (y - 1) * w + x : -1;
            }
        }
        int n = w / 3;
        int i = x % n, j = y % n;
        switch (k & 3)
        {
            case 0: if (i + 1 < n) return y * w + x + 1; break;
            case 1: if (j + 1 < n) return (y + 1) * w + x; break;
            case 2: if (i > 0) return y * w + x - 1; break;
            default: if (j > 0) return (y - 1) * w + x; break;
        }
        // Across a seam: the cell on the neighbouring face sharing this edge.
        if (!SphereGrid.Step(w, h, x, y, k & 3, out int nx, out int ny)) return -1;
        return ny * w + nx;
    }

    /// Step from a flat index.
    public static int StepIndex(int w, int h, bool cube, int idx, int k) => Step(w, h, cube, idx % w, idx / w, k);

    /// The cell (dx, dy) from (x, y) as a flat index, or -1 off the map. Exactly the old
    /// `((x + dx) % w + w) % w` / y-bounds rule on lat/long; on a cube it walks across seams.
    public static int Offset(int w, int h, int x, int y, int dx, int dy)
        => SphereGrid.Offset(w, h, x, y, dx, dy, out int nx, out int ny) ? ny * w + nx : -1;

    /// How many cells make one trip round the equator: the width of a lat/long grid, four faces of a
    /// cube. Used wherever a size was given as "per column" (noise periods, blob counts).
    public static int EquatorCells(int w, int h) => SphereGrid.IsCube(w, h) ? 4 * (w / 3) : w;
}
