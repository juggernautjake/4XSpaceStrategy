using UnityEngine;

// ============================================================================================
// SHIP SILHOUETTE + HEIGHT FIELD — stages 1 and 2 (§7.2). Pure C#: arrays only, no Unity objects.
//
// STAGE 1. The painted cells (frame and armour included; enclosed pockets too, as low wells) are
// sampled S times per tile (S = 2 for hi/mid: "2× supersampled"; S = 1 for the lo extrusion) into a
// ±1 occupancy field over the bounds plus a one-tile margin. Samples sit at (i+0.5)/S, so the iso line
// between an inside and an outside sample falls exactly on the cell edge, and ShipHullMesher's
// marching squares turn every convex corner into a 45° chamfer of 1/(2S) tile — diagonal pinches stay
// closed because crossings are keyed by grid edge, and a saddle is split or joined by its centre value.
// Per civ: `blur` passes round the outline (Aquarii, Sylvan), `jag` adds high-frequency noise near the
// edge (Pyrothian), `wobble` a slow organic wander (Sylvan). Every painted cell keeps its centre
// inside whatever the smoothing does, so no module ever floats off a shaved corner.
//
// STAGE 2. Distance to the outline d per sample (two-pass chamfer transform), then
//     top = base(role) × heightScale + bulk × shape(d)
// with the role base heights smoothed between cells, shape = swell / terraces / ridge (CivShipStyle).
// ============================================================================================
public sealed class ShipField
{
    public int S, NI, NJ, W, H;
    public float t;          // iso threshold
    public float[] f;        // NJ * NI, index j * NI + i  (i along lx, j along ly)
    public float[] top;      // deck height per sample (0 outside)
    public bool[] ins;
    public float[] dist;     // distance to the outline in tiles (0 outside)

    float Clamped(float[] arr, int i, int j)
    {
        if (i < 0) i = 0; else if (i > NI - 1) i = NI - 1;
        if (j < 0) j = 0; else if (j > NJ - 1) j = NJ - 1;
        return arr[j * NI + i];
    }

    /// Bilinear field value (the iso line is at t) at a point in local tile coords.
    public float FieldAt(float lx, float ly)
    {
        float fi = (lx + 1f) * S - 0.5f, fj = (ly + 1f) * S - 0.5f;
        int i0 = Mathf.FloorToInt(fi), j0 = Mathf.FloorToInt(fj);
        float ti = fi - i0, tj = fj - j0;
        float a = Clamped(f, i0, j0) + (Clamped(f, i0 + 1, j0) - Clamped(f, i0, j0)) * ti;
        float b = Clamped(f, i0, j0 + 1) + (Clamped(f, i0 + 1, j0 + 1) - Clamped(f, i0, j0 + 1)) * ti;
        return a + (b - a) * tj;
    }

    /// Nearest-sample distance to the outline (0 outside).
    public float DistAt(float lx, float ly)
    {
        int i = Mathf.RoundToInt((lx + 1f) * S - 0.5f), j = Mathf.RoundToInt((ly + 1f) * S - 0.5f);
        if (i < 0) i = 0; else if (i > NI - 1) i = NI - 1;
        if (j < 0) j = 0; else if (j > NJ - 1) j = NJ - 1;
        int s = j * NI + i;
        return ins[s] ? dist[s] : 0f;
    }

    /// Sample (i, j) → local 3D (X = starboard, Z = bow), before recentring.
    public float SampleX(int j) => (j + 0.5f) / S - 1f - H * 0.5f;
    public float SampleZ(int i) => (i + 0.5f) / S - 1f - W * 0.5f;

    float TopClamped(int i, int j)
    {
        if (i < 0) i = 0; else if (i > NI - 1) i = NI - 1;
        if (j < 0) j = 0; else if (j > NJ - 1) j = NJ - 1;
        return top[j * NI + i];
    }

    /// Bilinear deck height at a point in local tile coords (lx along the bow axis, ly across).
    public float TopAt(float lx, float ly)
    {
        float fi = (lx + 1f) * S - 0.5f, fj = (ly + 1f) * S - 0.5f;
        int i0 = Mathf.FloorToInt(fi), j0 = Mathf.FloorToInt(fj);
        float ti = fi - i0, tj = fj - j0;
        float a = TopClamped(i0, j0) + (TopClamped(i0 + 1, j0) - TopClamped(i0, j0)) * ti;
        float b = TopClamped(i0, j0 + 1) + (TopClamped(i0 + 1, j0 + 1) - TopClamped(i0, j0 + 1)) * ti;
        return a + (b - a) * tj;
    }
}

public static class ShipSilhouette
{
    public static ShipField Build(ShipBlueprint bp, CivShipStyle st, int S)
    {
        int W = bp.W, H = bp.H;
        int NI = (W + 2) * S, NJ = (H + 2) * S, N = NI * NJ;
        var F = new ShipField { S = S, NI = NI, NJ = NJ, W = W, H = H, t = st.bias };
        var f = new float[N];
        var bas = new float[N];
        var raw = new bool[N];
        var pock = new bool[N];
        for (int j = 0; j < NJ; j++)
        {
            int ly = Mathf.FloorToInt((j + 0.5f) / S - 1f);
            for (int i = 0; i < NI; i++)
            {
                int lx = Mathf.FloorToInt((i + 0.5f) / S - 1f);
                bool occ = false; float bh = 0f;
                if (lx >= 0 && lx < W && ly >= 0 && ly < H)
                {
                    int k = ly * W + lx;
                    if (bp.filled[k]) { occ = true; bh = ShipBlueprint.BaseHeight(bp.family[k], bp.variant[k]); }
                    else if (bp.pocket[k]) { occ = true; bh = 0.12f; pock[j * NI + i] = true; }
                }
                int s = j * NI + i;
                f[s] = occ ? 1f : -1f;
                bas[s] = bh;
                raw[s] = occ;
            }
        }

        // ---- smoothing (round civs) ----
        int passes = S > 1 ? st.blur : 0;
        for (int pass = 0; pass < passes; pass++)
        {
            var g = (float[])f.Clone();
            for (int j = 1; j < NJ - 1; j++)
                for (int i = 1; i < NI - 1; i++)
                {
                    float acc = 0f;
                    for (int dj = -1; dj <= 1; dj++)
                        for (int di = -1; di <= 1; di++) acc += f[(j + dj) * NI + i + di];
                    g[j * NI + i] = (acc + f[j * NI + i] * 2f) / 11f;
                }
            f = g;
        }

        // ---- jag / wobble near the edge ----
        if (S > 1 && (st.jag > 0f || st.wobble > 0f))
            for (int j = 0; j < NJ; j++)
                for (int i = 0; i < NI; i++)
                {
                    int s = j * NI + i;
                    if (Mathf.Abs(f[s]) > 0.999f && !NearEdge(raw, i, j, NI, NJ)) continue;
                    float nz = 0f;
                    if (st.jag > 0f) nz += st.jag * ShipGenHash.ValueNoise(bp.seed ^ 0x1234u, i * 0.9f, j * 0.9f);
                    if (st.wobble > 0f) nz += st.wobble * ShipGenHash.ValueNoise(bp.seed ^ 0x777u, i * 0.22f, j * 0.22f);
                    f[s] += nz;
                }

        // ---- every painted cell keeps its centre ----
        for (int j = 0; j < NJ; j++)
            for (int i = 0; i < NI; i++)
            {
                int s = j * NI + i;
                if (!raw[s] || f[s] > st.bias + 0.05f) continue;
                float u = (i + 0.5f) / S - 1f, v = (j + 0.5f) / S - 1f;
                float cu = u - Mathf.Floor(u), cv = v - Mathf.Floor(v);
                if (Mathf.Abs(cu - 0.5f) < 0.3f && Mathf.Abs(cv - 0.5f) < 0.3f) f[s] = st.bias + 0.05f;
            }
        F.f = f;

        var ins = new bool[N];
        for (int s = 0; s < N; s++) ins[s] = f[s] > st.bias;
        F.ins = ins;

        // ---- role heights, smoothed between cells ----
        int bpasses = S > 1 ? 2 : 1;
        for (int pass = 0; pass < bpasses; pass++)
        {
            var g = (float[])bas.Clone();
            for (int j = 0; j < NJ; j++)
                for (int i = 0; i < NI; i++)
                {
                    int s = j * NI + i;
                    if (!ins[s]) continue;
                    float acc = 0f, wsum = 0f;
                    for (int dj = -1; dj <= 1; dj++)
                        for (int di = -1; di <= 1; di++)
                        {
                            int jj = j + dj, ii = i + di;
                            if (jj < 0 || jj >= NJ || ii < 0 || ii >= NI) continue;
                            int q = jj * NI + ii;
                            if (!ins[q] || !raw[q]) continue;
                            float ww = di == 0 && dj == 0 ? 2f : 1f;
                            acc += bas[q] * ww; wsum += ww;
                        }
                    if (wsum > 0f) g[s] = acc / wsum;
                }
            bas = g;
        }

        // ---- distance to the outline (tiles), two-pass chamfer ----
        var dist = new float[N];
        for (int s = 0; s < N; s++) dist[s] = ins[s] ? 1e9f : 0f;
        float a1 = 1f / S, dg = 1.4142f / S;
        for (int j = 0; j < NJ; j++)
            for (int i = 0; i < NI; i++)
            {
                int s = j * NI + i;
                if (dist[s] == 0f) continue;
                float best = dist[s];
                if (i > 0) best = Mathf.Min(best, dist[s - 1] + a1);
                if (j > 0) best = Mathf.Min(best, dist[s - NI] + a1);
                if (i > 0 && j > 0) best = Mathf.Min(best, dist[s - NI - 1] + dg);
                if (i < NI - 1 && j > 0) best = Mathf.Min(best, dist[s - NI + 1] + dg);
                dist[s] = best;
            }
        for (int j = NJ - 1; j >= 0; j--)
            for (int i = NI - 1; i >= 0; i--)
            {
                int s = j * NI + i;
                if (dist[s] == 0f) continue;
                float best = dist[s];
                if (i < NI - 1) best = Mathf.Min(best, dist[s + 1] + a1);
                if (j < NJ - 1) best = Mathf.Min(best, dist[s + NI] + a1);
                if (i < NI - 1 && j < NJ - 1) best = Mathf.Min(best, dist[s + NI + 1] + dg);
                if (i > 0 && j < NJ - 1) best = Mathf.Min(best, dist[s + NI - 1] + dg);
                dist[s] = best;
            }

        var top = new float[N];
        for (int s = 0; s < N; s++)
        {
            if (!ins[s]) continue;
            float d = Mathf.Max(dist[s] - 0.5f / S, 0f);
            float sh = st.profile == 2 ? Mathf.Min(d / Mathf.Max(0.01f, st.falloff), 1f)
                                       : 1f - Mathf.Exp(-d / Mathf.Max(0.01f, st.falloff));
            if (st.profile == 1) sh = Mathf.Floor(sh * Mathf.Max(1, st.steps) + 0.35f) / Mathf.Max(1, st.steps);
            top[s] = pock[s] ? st.rim * 0.6f : bas[s] * st.heightScale + st.bulk * sh;   // an enclosed pocket is a recessed well
            dist[s] = d;
        }
        F.top = top;
        F.dist = dist;
        return F;
    }

    static bool NearEdge(bool[] raw, int i, int j, int NI, int NJ)
    {
        bool v = raw[j * NI + i];
        for (int dj = -2; dj <= 2; dj++)
            for (int di = -2; di <= 2; di++)
            {
                int jj = j + dj, ii = i + di;
                if (jj >= 0 && jj < NJ && ii >= 0 && ii < NI && raw[jj * NI + ii] != v) return true;
            }
        return false;
    }
}
