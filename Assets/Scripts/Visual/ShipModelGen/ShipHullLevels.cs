using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// SHIP HULL LEVELS — stage 1 of the v3 hard-surface hull (docs/ship-design-v3.md §1, §3.1). Pure C#.
//
// Every hull cell (a painted cell, or an enclosed pocket) gets an exact deck height `top` and keel
// height `bot` — no sampled field, no blur, no swell:
//  · the family sets the slab: frame / radiator 0.26 / −0.20, armour belt 0.36 / −0.30 (monolith,
//    neutronium 0.41 / −0.34), reactor 0.34 / −0.30, bay 0.32 / −0.28, hangar / special 0.32 / −0.30,
//    engine block 0.46 / −0.40, spinal 0.34 / −0.28, sensor 0.30 / −0.22, the rest 0.30 / −0.24, a
//    pocket 0.08 / −0.08 (a recessed well);
//  · the superstructure steps up toward the middle: + civ.step × min(4, depth − 1), depth = cells from
//    the outline, 8-connected (so terraces are rectangles, not diamonds). Engine blocks never step;
//  · a module system (anything but frame / armour) is ONE flat slab: edge families (guns, point
//    defence, engines, hangars, spinals) take the shallowest depth of their cells, the rest the median;
//  · the keel is not a mirror: a spine (−0.12 within 0.6 of the centre line) and −0.07 per depth step
//    (max 3) below; engines excluded.
// Then the bevel widths (per cell side, deck `tw` and keel `bw`): an exterior side gets the finish's
// outer width × a family factor (engines 0.3, hangars / torpedo tubes 0.5), shrunk so a straight wall of
// at least 0.05 stays between the deck bevel and the keel bevel; an inner side (a step) gets
// min(inner, Δh / rise) toward a lower neighbour. A corner whose two sides are both unbevelled but
// whose diagonal cell is lower / outside gets a valley (`tv` / `bv`). An exterior frame / armour corner
// with both sides bevelled is cut in plan by 0.14 (`clip`, angular / plated / faceted finishes).
//
// DETAIL: 0 = full (the finish's segments, plan clips); 1 = one segment, no clips; 2 = no bevels (a
// stepped block hull: mid / budget fallback); 3 = one flat slab per cell, no steps (the lo LOD).
//
// P3 EXTENSION POINT: cells are squares here (4 sides, 4 corners). Triangle cells add a cell shape with
// 3 sides; the per-side bevel / per-corner valley arrays and ShipHullMesher's per-side walls are
// written against "side s of cell k", so only the cell patch needs a new case.
// ============================================================================================

/// A bevel profile: how wide the deck / keel edges are cut and how (§3.1 finishes).
public sealed class HullFinish
{
    public const int Angular = 1, Smooth = 2, Plated = 3, Faceted = 4, Organic = 5;

    public int id;
    public float outer, inner, outerKeel, innerKeel, rise;
    public int seg;
    public bool smooth, clip;
    /// Profile, seg + 1 entries: distance in (fraction of the width), drop (fraction of width × rise),
    /// and the normal's horizontal / vertical parts (smooth finishes; hard finishes use face normals).
    public float[] xf, df, nh, nv;

    /// The finish `id` at a detail level (see ShipHullLevels). Unknown ids are Angular.
    public static HullFinish For(int id, int detail)
    {
        var f = new HullFinish { id = id };
        switch (id)
        {
            // Inner (step) bevels are 0 for now: measured at ~40% of the hull's triangles for a barely
            // visible chamfer. The field stays so the finish brush can turn them on per design.
            // Smooth / Organic / Faceted are meshed by ShipHullShell; these widths match its edge
            // rounding so module insets (ShipModuleKit.SideInset) keep clear of it.
            case Smooth: f.outer = 0.45f; f.inner = 0f; f.outerKeel = 0.60f; f.innerKeel = 0f; f.rise = 1f; f.seg = 2; f.smooth = true; break;
            case Plated: f.outer = 0.22f; f.inner = 0f; f.outerKeel = 0.35f; f.innerKeel = 0f; f.rise = 1f; f.seg = 1; f.clip = true; break;
            case Faceted: f.outer = 0.26f; f.inner = 0f; f.outerKeel = 0.40f; f.innerKeel = 0f; f.rise = 1.5f; f.seg = 1; f.clip = true; break;
            case Organic: f.outer = 0.50f; f.inner = 0f; f.outerKeel = 0.60f; f.innerKeel = 0f; f.rise = 1f; f.seg = 2; f.smooth = true; break;
            default: f.id = Angular; f.outer = 0.30f; f.inner = 0f; f.outerKeel = 0.45f; f.innerKeel = 0f; f.rise = 1f; f.seg = 1; f.clip = true; break;
        }
        if (detail >= 1) { f.seg = 1; f.smooth = false; f.clip = false; }
        if (detail >= 2) { f.outer = f.inner = f.outerKeel = f.innerKeel = 0f; }
        int n = f.seg;
        f.xf = new float[n + 1]; f.df = new float[n + 1]; f.nh = new float[n + 1]; f.nv = new float[n + 1];
        for (int i = 0; i <= n; i++)
        {
            if (f.smooth)
            {
                float th = i / (float)n * Mathf.PI * 0.5f;
                f.xf[i] = 1f - Mathf.Cos(th); f.df[i] = 1f - Mathf.Sin(th); f.nh[i] = Mathf.Cos(th); f.nv[i] = Mathf.Sin(th);
            }
            else { f.xf[i] = i / (float)n; f.df[i] = 1f - i / (float)n; f.nh[i] = 0f; f.nv[i] = 1f; }
        }
        return f;
    }

    /// The drop of a band of width w at distance x in from its edge (0 beyond w).
    public float DropAt(float w, float x)
    {
        if (w <= 0f || x >= w) return 0f;
        if (x <= 0f) return w * rise * df[0];
        float u = x / w;
        for (int i = 0; i < seg; i++)
            if (u <= xf[i + 1])
            {
                float t = (u - xf[i]) / (xf[i + 1] - xf[i]);
                return w * rise * (df[i] + (df[i + 1] - df[i]) * t);
            }
        return 0f;
    }

    /// The distance in from the edge at which a band of width w has dropped by d (inverse of DropAt).
    public float DistAt(float w, float d)
    {
        if (w <= 0f) return 0f;
        float D = d / (w * rise);
        if (D >= df[0]) return 0f;
        for (int i = 0; i < seg; i++)
            if (D >= df[i + 1])
            {
                float t = (df[i] - D) / (df[i] - df[i + 1]);
                return w * (xf[i] + (xf[i + 1] - xf[i]) * t);
            }
        return w;
    }
}

public sealed class ShipHullLevels
{
    public const int MaxSteps = 4;
    public const float Clip = 0.14f, MinWall = 0.05f;
    public const float PocketTop = 0.08f, PocketBot = -0.08f;

    /// Side s of a cell: 0 −x (astern), 1 +x (ahead), 2 −y (port), 3 +y (starboard).
    public static readonly int[] DX = { -1, 1, 0, 0 };
    public static readonly int[] DY = { 0, 0, -1, 1 };
    /// Corner c: 0 (−x,−y), 1 (+x,−y), 2 (+x,+y), 3 (−x,+y); its x-side and y-side.
    public static readonly int[] CDX = { -1, 1, 1, -1 };
    public static readonly int[] CDY = { -1, -1, 1, 1 };
    public static readonly int[] CSA = { 0, 1, 1, 0 };
    public static readonly int[] CSB = { 2, 2, 3, 3 };
    /// Side s: the corner at t = 0 and at t = 1 (t runs along +y for sides 0/1, +x for sides 2/3).
    public static readonly int[] SC0 = { 0, 1, 0, 3 };
    public static readonly int[] SC1 = { 3, 2, 1, 2 };
    static readonly int[] NX8 = { -1, 1, 0, 0, -1, 1, 1, -1 }, NY8 = { 0, 0, -1, 1, -1, -1, 1, 1 };

    public int W, H, detail;
    public HullFinish fin;
    public bool[] hull;                     // a hull cell: painted or an enclosed pocket
    public float[] top, bot;
    public int[] depth, step;
    public float[] tw, bw, tv, bv, clip;    // per cell × 4 (sides for tw / bw, corners for tv / bv / clip)
    public bool[] ext;                      // per cell × 4: that side faces space

    public int At(int x, int y) => x >= 0 && y >= 0 && x < W && y < H ? y * W + x : -1;
    public bool IsHull(int x, int y) { int k = At(x, y); return k >= 0 && hull[k]; }

    static void FamilySlab(ModuleFamily f, ModuleVariant v, out float t, out float b)
    {
        switch (f)
        {
            case ModuleFamily.Frame: case ModuleFamily.Radiator: t = 0.26f; b = -0.20f; return;
            case ModuleFamily.Armour:
                if (v == ModuleVariant.Monolith || v == ModuleVariant.Neutronium) { t = 0.41f; b = -0.34f; }
                else { t = 0.36f; b = -0.30f; }
                return;
            case ModuleFamily.Reactor: t = 0.34f; b = -0.30f; return;
            case ModuleFamily.Bay: t = 0.32f; b = -0.28f; return;
            case ModuleFamily.Hangar: case ModuleFamily.Special: t = 0.32f; b = -0.30f; return;
            case ModuleFamily.Thruster: t = 0.46f; b = -0.40f; return;
            case ModuleFamily.Spinal: t = 0.34f; b = -0.28f; return;
            case ModuleFamily.Sensor: t = 0.30f; b = -0.22f; return;
            default: t = 0.30f; b = -0.24f; return;
        }
    }

    static bool EdgeFamily(ModuleFamily f) =>
        f == ModuleFamily.Gun || f == ModuleFamily.Pd || f == ModuleFamily.Thruster || f == ModuleFamily.Hangar || f == ModuleFamily.Spinal;

    public static ShipHullLevels Build(ShipBlueprint bp, CivShipStyle st, int detail)
    {
        int W = bp.W, H = bp.H, n = W * H;
        var L = new ShipHullLevels
        {
            W = W, H = H, detail = detail, fin = HullFinish.For(st.finish, detail),
            hull = new bool[n], top = new float[n], bot = new float[n], depth = new int[n], step = new int[n],
            tw = new float[n * 4], bw = new float[n * 4], tv = new float[n * 4], bv = new float[n * 4], clip = new float[n * 4], ext = new bool[n * 4],
        };
        var fin = L.fin;
        for (int k = 0; k < n; k++) L.hull[k] = bp.filled[k] || bp.pocket[k];

        // ---- depth from the outline (8-connected; a pocket counts as open)
        var q = new List<int>(n);
        for (int k = 0; k < n; k++)
        {
            if (!bp.filled[k]) continue;
            int x = k % W, y = k / W;
            for (int s = 0; s < 8; s++)
            {
                int j = L.At(x + NX8[s], y + NY8[s]);
                if (j < 0 || !bp.filled[j]) { L.depth[k] = 1; q.Add(k); break; }
            }
        }
        for (int qi = 0; qi < q.Count; qi++)
        {
            int k = q[qi], x = k % W, y = k / W;
            for (int s = 0; s < 8; s++)
            {
                int j = L.At(x + NX8[s], y + NY8[s]);
                if (j >= 0 && bp.filled[j] && L.depth[j] == 0) { L.depth[j] = L.depth[k] + 1; q.Add(j); }
            }
        }
        bool flat = detail >= 3;
        for (int k = 0; k < n; k++)
            if (bp.filled[k]) L.step[k] = flat || bp.family[k] == ModuleFamily.Thruster ? 0 : StepOf(L.depth[k]);
        if (!flat)
        {
            var ds = new List<int>();
            foreach (var s in bp.systems)        // a module system is one flat slab
            {
                if (s.family == ModuleFamily.Frame || s.family == ModuleFamily.Armour || s.cells == null || s.cells.Length == 0) continue;
                ds.Clear();
                foreach (int k in s.cells) ds.Add(L.depth[k]);
                ds.Sort();
                int d = EdgeFamily(s.family) ? ds[0] : ds[ds.Count / 2];
                int v = s.family == ModuleFamily.Thruster ? 0 : StepOf(d);
                foreach (int k in s.cells) L.step[k] = v;
            }
        }

        // ---- heights
        float mid = (H - 1) * 0.5f;
        for (int k = 0; k < n; k++)
        {
            if (!L.hull[k]) continue;
            if (!bp.filled[k]) { L.top[k] = PocketTop; L.bot[k] = PocketBot; continue; }
            int y = k / W;
            bool thr = bp.family[k] == ModuleFamily.Thruster;
            float t, b;
            if (flat) { t = thr ? 0.46f : 0.34f; b = thr ? -0.40f : -0.30f; }
            else FamilySlab(bp.family[k], bp.variant[k], out t, out b);
            L.top[k] = t + st.step * L.step[k];
            if (!thr && !flat)
            {
                if (Mathf.Abs(y - mid) < 0.6f) b -= 0.12f;                 // keel spine
                b -= 0.07f * Mathf.Min(3, L.depth[k] - 1);
            }
            L.bot[k] = b;
        }

        // ---- exterior bevel widths, shrunk so a straight wall of MinWall stays
        var eT = new float[n]; var eB = new float[n];
        for (int k = 0; k < n; k++)
        {
            if (!bp.filled[k]) continue;
            var f = bp.family[k];
            float ff = f == ModuleFamily.Thruster ? 0.3f : f == ModuleFamily.Hangar || bp.variant[k] == ModuleVariant.Torpedo ? 0.5f : 1f;
            float a = fin.outer * ff, b = fin.outerKeel * ff;
            float avail = L.top[k] - L.bot[k] - MinWall, tot = (a + b) * fin.rise;
            if (tot > avail && tot > 0f) { float sc = Mathf.Max(0f, avail) / tot; a *= sc; b *= sc; }
            eT[k] = a; eB[k] = b;
        }
        for (int k = 0; k < n; k++)
        {
            if (!L.hull[k]) continue;
            int x = k % W, y = k / W;
            for (int s = 0; s < 4; s++)
            {
                int j = L.At(x + DX[s], y + DY[s]);
                L.tw[k * 4 + s] = DropTop(L, eT, k, j);
                L.bw[k * 4 + s] = DropBot(L, eB, k, j);
                L.ext[k * 4 + s] = j < 0 || !L.hull[j];
            }
            for (int c = 0; c < 4; c++)
            {
                int sa = CSA[c], sb = CSB[c], d = L.At(x + CDX[c], y + CDY[c]);
                if (L.tw[k * 4 + sa] == 0f && L.tw[k * 4 + sb] == 0f) L.tv[k * 4 + c] = DropTop(L, eT, k, d);
                if (L.bw[k * 4 + sa] == 0f && L.bw[k * 4 + sb] == 0f) L.bv[k * 4 + c] = DropBot(L, eB, k, d);
                var fam = bp.family[k];
                if (fin.clip && bp.filled[k] && (fam == ModuleFamily.Frame || fam == ModuleFamily.Armour)
                    && L.ext[k * 4 + sa] && L.ext[k * 4 + sb] && (d < 0 || !L.hull[d])
                    && L.tw[k * 4 + sa] > Clip + 0.01f && L.tw[k * 4 + sb] > Clip + 0.01f
                    && L.bw[k * 4 + sa] > Clip + 0.01f && L.bw[k * 4 + sb] > Clip + 0.01f)
                    L.clip[k * 4 + c] = Clip;
            }
        }
        return L;
    }

    static int StepOf(int d) => Mathf.Max(0, Mathf.Min(MaxSteps, d - 1));

    static float DropTop(ShipHullLevels L, float[] eT, int k, int j)
    {
        if (j < 0 || !L.hull[j]) return eT[k];
        float dh = L.top[k] - L.top[j];
        return dh > 1e-4f ? Mathf.Min(L.fin.inner, dh / L.fin.rise) : 0f;
    }

    static float DropBot(ShipHullLevels L, float[] eB, int k, int j)
    {
        if (j < 0 || !L.hull[j]) return eB[k];
        float dh = L.bot[j] - L.bot[k];
        return dh > 1e-4f ? Mathf.Min(L.fin.innerKeel, dh / L.fin.rise) : 0f;
    }

    /// The deck height where side s of cell k meets its wall (after the bevel), and the keel's.
    public float WallTop(int k, int s) => top[k] - fin.rise * tw[k * 4 + s] * fin.df[0];
    public float WallBot(int k, int s) => bot[k] + fin.rise * bw[k * 4 + s] * fin.df[0];
}
