using UnityEngine;

// ============================================================================================
// SHIP FIELD — what the module kit asks about the hull (stage 1 → stages 3 / 5). Pure C#.
//
// v3 (2026-12-10): built from ShipHullLevels' exact per-cell heights instead of the old supersampled,
// blurred, swelling height field. The silhouette is the painted cells themselves (no blur / jag /
// wobble), so a module never floats over a shaved corner and every deck is flat:
//   TopAt / BotAt  the deck / keel height at a plan point (on a cell edge: the higher deck / lower keel
//                  of the cells touching it), 0 off the hull;
//   FieldAt        +1 on a hull cell, −1 off it (t = 0: Plate's pull-inside test reads it as before);
//   DistAt         distance to the outline in tiles (capped at 3), 0 off the hull.
// Local plan coords: lx along the bow axis (0..W), ly across (0..H), as every stage uses them.
// Smooth / Organic / Faceted finishes also carry `shell` (ShipHullShell: the rounded outline); WallMid
// then reads the shell's wall. Heights stay the cells' flat decks (modules sit on those).
// ============================================================================================
public sealed class ShipField
{
    public int W, H;
    public float t;                 // FieldAt's inside threshold (0)
    public ShipHullLevels L;
    /// Smooth / Organic / Faceted hulls: the rounded shell (null for Angular / Plated).
    public ShipHullShell shell;

    float Height(float lx, float ly, bool keel)
    {
        const float e = 1e-3f;
        bool any = false;
        float best = 0f;
        for (int a = 0; a < 2; a++)
            for (int b = 0; b < 2; b++)
            {
                int x = Mathf.FloorToInt(lx + (a == 0 ? -e : e)), y = Mathf.FloorToInt(ly + (b == 0 ? -e : e));
                int k = L.At(x, y);
                if (k < 0 || !L.hull[k]) continue;
                float v = keel ? L.bot[k] : L.top[k];
                if (!any || (keel ? v < best : v > best)) best = v;
                any = true;
            }
        return any ? best : 0f;
    }

    /// Deck height at a plan point (exact: the cell's slab, the higher one on a shared edge).
    public float TopAt(float lx, float ly) => Height(lx, ly, false);

    /// Keel height at a plan point (negative; the lower one on a shared edge).
    public float BotAt(float lx, float ly) => Height(lx, ly, true);

    /// +1 on a hull cell, −1 off it.
    public float FieldAt(float lx, float ly) => L.IsHull(Mathf.FloorToInt(lx), Mathf.FloorToInt(ly)) ? 1f : -1f;

    /// Distance to the outline in tiles (≤ 3), 0 off the hull.
    public float DistAt(float lx, float ly)
    {
        int cx = Mathf.FloorToInt(lx), cy = Mathf.FloorToInt(ly);
        if (!L.IsHull(cx, cy)) return 0f;
        float best = 3f;
        for (int y = cy - 3; y <= cy + 3; y++)
            for (int x = cx - 3; x <= cx + 3; x++)
            {
                if (L.IsHull(x, y)) continue;
                float dx = Mathf.Max(0f, Mathf.Max(x - lx, lx - (x + 1)));
                float dy = Mathf.Max(0f, Mathf.Max(y - ly, ly - (y + 1)));
                float d = Mathf.Sqrt(dx * dx + dy * dy);
                if (d < best) best = d;
            }
        return best;
    }

    /// The bevel width on side s of cell k (deck), 0 on a straight edge.
    public float Bevel(int k, int s) => L.tw[k * 4 + s];

    /// Halfway up the straight part of side s's wall of cell k (between the deck and keel bevels).
    public float WallMid(int k, int s)
    {
        if (shell == null) return (L.WallTop(k, s) + L.WallBot(k, s)) * 0.5f;
        int x = k % W, y = k / W;
        float px = s == 0 ? x : s == 1 ? x + 1 : x + 0.5f, py = s == 2 ? y : s == 3 ? y + 1 : y + 0.5f;
        var p = shell.Snap(px, py, ShipHullLevels.DX[s], ShipHullLevels.DY[s]);
        return shell.WallMidAt(p.x, p.y);
    }
}

public static class ShipSilhouette
{
    /// The field at a hull detail level (ShipHullLevels: 0 full … 3 flat slab).
    public static ShipField Build(ShipBlueprint bp, CivShipStyle st, int detail)
    {
        var L = ShipHullLevels.Build(bp, st, detail);
        return new ShipField { W = bp.W, H = bp.H, t = 0f, L = L, shell = ShipHullShell.Build(bp, L) };
    }
}
