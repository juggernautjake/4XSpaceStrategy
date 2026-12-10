using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// SHIP HULL SHELL — the v3 hull for the SMOOTH, ORGANIC and FACETED finishes (Aquarii, Sylvan,
// Cryithn; docs/ship-design-v3.md §3.1). Pure C#, any thread. Angular / Plated keep ShipHullMesher's
// crisp per-cell mesher; this one keeps the same flat deck levels (ShipHullLevels) but rounds them:
//
//  · OUTLINES: the hull and every deck / keel level are traced from the cells into loops, then
//    smoothed in plan: a staircase (alternating unit steps) is cut into a 45° line through the step
//    midpoints; the hull's corners get fillets (Smooth 0.85 convex / 0.35 concave, Organic 1.0 / 0.7,
//    capped at half of each edge, so a 1-wide spur ends in a semicircle); deck / keel levels use
//    ≤ 0.45 / 0.35. Faceted has no fillets: every convex corner is cut at 45° (0.35) as well — a
//    crystal outline. Organic adds a gentle sinuous wobble (lattice noise, ±0.12) to the hull
//    outline, mirrored with the design. Corners touching an engine block stay nearly square (≤ 0.2,
//    no cut): the bells sit on that face.
//  · HEIGHTS from exact signed distances to those outlines (segments bucketed per cell):
//      deck(p) = h0 + Σ Δj · ramp(sj(p))   keel(p) = b0 − Σ Δ'j · ramp(kj(p))
//    sj = signed distance to level j's STEP edges only (the parts of its outline that are not also
//    the hull's), so a step rises in a cove (smoothstep over [−0.4, +0.1]; Faceted: a straight chamfer
//    over [−0.12, +0.08]) and a block at the hull edge keeps its height. The hull edge is rounded by a
//    quarter ellipse (width rT / rB, height ≤ 42% of the local thickness, vertical at the outline;
//    Faceted: a straight chamfer), leaving a straight wall in between; × the family factor of
//    ShipHullLevels' bevels (engine blocks 0.3, hangars / torpedo tubes 0.5), blended per grid corner.
//  · MESH: a sub-grid (S = 2 samples per cell at detail 0, 1 below); marching squares
//    on the hull distance gives the outline (crossings refined on the true distance, saddles split by
//    the centre value); deck and keel shells share the crossings with a wall strip, so the hull is
//    closed by construction (no slits; T-junctions only where flat sub-cells merge into one quad).
//    Normals are analytic (smooth finishes: one smooth surface from deck over the edge to the wall);
//    Faceted uses face normals. Flat sub-cells of one height merge into rectangles.
//  · Detail 2 / 3 drop the edge rounding (walls straight down), detail 3 has no steps (the lo slab);
//    the outline stays smoothed at every detail, so the race reads the same at every LOD.
// ============================================================================================
public sealed class ShipHullShell
{
    const float Band = 0.75f, UV = 0.25f;

    // ------------------------------------------------------------------ outlines
    /// Segments of one region's smoothed outline (region on the left), bucketed for distance queries.
    sealed class Outline
    {
        public readonly List<Vector2> A = new List<Vector2>(), B = new List<Vector2>();
        /// Per segment end: 0 a convex vertex (closest there → outside), 1 reflex (inside), 2 open
        /// (a step chain ends on the hull edge: the caller decides from the cells).
        public readonly List<byte> endA = new List<byte>(), endB = new List<byte>();
        List<int>[] bucket;
        int bw, bh;

        public void Index(int W, int H)
        {
            bw = W + 4; bh = H + 4;
            bucket = new List<int>[bw * bh];
            for (int i = 0; i < A.Count; i++)
            {
                int x0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(A[i].x, B[i].x) - Band) + 2);
                int x1 = Mathf.Min(bw - 1, Mathf.FloorToInt(Mathf.Max(A[i].x, B[i].x) + Band) + 2);
                int y0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(A[i].y, B[i].y) - Band) + 2);
                int y1 = Mathf.Min(bh - 1, Mathf.FloorToInt(Mathf.Max(A[i].y, B[i].y) + Band) + 2);
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        int b = y * bw + x;
                        if (bucket[b] == null) bucket[b] = new List<int>(8);
                        bucket[b].Add(i);
                    }
            }
        }

        /// Distance to the outline (≤ Band) and its side: +1 inside, −1 outside, 0 unknown (far, or
        /// closest to an open chain end).
        public float Query(float px, float py, out int sign)
        {
            sign = 0;
            int bx = Mathf.FloorToInt(px) + 2, by = Mathf.FloorToInt(py) + 2;
            if (bx < 0 || by < 0 || bx >= bw || by >= bh) return Band;
            var list = bucket[by * bw + bx];
            if (list == null) return Band;
            float best = Band * Band;
            bool interior = false;
            for (int q = 0; q < list.Count; q++)
            {
                int i = list[q];
                Vector2 a = A[i], d = B[i] - a;
                float wx = px - a.x, wy = py - a.y;
                float dd = d.x * d.x + d.y * d.y;
                float t = dd > 1e-12f ? Mathf.Clamp01((wx * d.x + wy * d.y) / dd) : 0f;
                float ex = wx - d.x * t, ey = wy - d.y * t;
                float dist = ex * ex + ey * ey;
                bool inner = t > 1e-5f && t < 1f - 1e-5f;
                if (dist < best - 1e-9f || (dist <= best + 1e-9f && inner && !interior))
                {
                    best = dist; interior = inner;
                    if (inner) sign = d.x * wy - d.y * wx >= 0f ? 1 : -1;
                    else
                    {
                        byte e = t <= 0.5f ? endA[i] : endB[i];
                        sign = e == 0 ? -1 : e == 1 ? 1 : 0;
                    }
                }
            }
            return Mathf.Sqrt(best);
        }
    }

    // ------------------------------------------------------------------ state
    readonly ShipBlueprint bp;
    readonly ShipHullLevels L;
    readonly int W, H, fin, S, segs;
    readonly float rT, rB, rise, Rc, Rr, wo, wi, wobble, cutAll;
    readonly bool round, faceted;
    Outline hull;
    float h0, b0;
    readonly List<Outline> tO = new List<Outline>(), bO = new List<Outline>();
    readonly List<float> tH = new List<float>(), tD = new List<float>(), bH = new List<float>(), bD = new List<float>();
    float[] vfac;   // per grid corner: the edge-rounding factor (engine blocks 0.3, hangars / torpedo tubes 0.5)

    public bool Organic => fin == HullFinish.Organic;
    public bool Faceted => faceted;

    /// The shell for a Smooth / Organic / Faceted hull, or null (Angular / Plated use ShipHullMesher).
    public static ShipHullShell Build(ShipBlueprint bp, ShipHullLevels L)
    {
        int f = L.fin.id;
        if (f != HullFinish.Smooth && f != HullFinish.Organic && f != HullFinish.Faceted) return null;
        return new ShipHullShell(bp, L);
    }

    ShipHullShell(ShipBlueprint bp, ShipHullLevels L)
    {
        this.bp = bp; this.L = L;
        W = L.W; H = L.H; fin = L.fin.id;
        int det = L.detail;
        S = det == 0 ? 2 : 1;
        segs = det == 0 ? 3 : det == 1 ? 2 : 1;
        switch (fin)
        {
            case HullFinish.Organic: Rc = 1.0f; Rr = 0.7f; rT = 0.5f; rB = 0.6f; rise = 1f; round = true; wo = 0.45f; wi = 0.1f; wobble = 0.12f; break;
            case HullFinish.Faceted: Rc = 0f; Rr = 0f; rT = 0.26f; rB = 0.4f; rise = 1.5f; faceted = true; wo = 0.12f; wi = 0.08f; cutAll = 0.35f; break;
            default: Rc = 0.85f; Rr = 0.35f; rT = 0.45f; rB = 0.6f; rise = 1f; round = true; wo = 0.4f; wi = 0.1f; break;
        }
        if (det >= 2) { rT = 0f; rB = 0f; }

        int n = W * H;
        // the same family factors ShipHullLevels gives the bevels (so housings inset by L.tw stay on the
        // flat): min over the cells at each grid corner, bilinear inside a cell
        vfac = new float[(W + 1) * (H + 1)];
        for (int y = 0; y <= H; y++)
            for (int x = 0; x <= W; x++)
            {
                float f = 1f;
                for (int b = -1; b <= 0; b++)
                    for (int a = -1; a <= 0; a++)
                    {
                        int cx = x + a, cy = y + b;
                        if (cx < 0 || cy < 0 || cx >= W || cy >= H || !bp.filled[cy * W + cx]) continue;
                        var fam = bp.family[cy * W + cx];
                        f = Mathf.Min(f, fam == ModuleFamily.Thruster ? 0.3f : fam == ModuleFamily.Hangar || bp.variant[cy * W + cx] == ModuleVariant.Torpedo ? 0.5f : 1f);
                    }
                vfac[y * (W + 1) + x] = f;
            }
        var mask = new bool[n];
        for (int k = 0; k < n; k++) mask[k] = L.hull[k];
        hull = MakeOutline(mask, false, Rc, Rr);
        // deck / keel levels: tighter fillets (≤ the hull's, so a level never pokes past the hull's arc)
        float rct = Mathf.Min(Rc, 0.45f), rrt = Mathf.Min(Rr, 0.35f);

        // distinct deck heights (ascending) and keel depths (shallowest first)
        var tops = new List<float>();
        var bots = new List<float>();
        for (int k = 0; k < n; k++)
        {
            if (!L.hull[k]) continue;
            AddDistinct(tops, L.top[k]);
            AddDistinct(bots, L.bot[k]);
        }
        tops.Sort();
        bots.Sort((a, b) => b.CompareTo(a));
        h0 = tops.Count > 0 ? tops[0] : 0f;
        b0 = bots.Count > 0 ? bots[0] : 0f;
        for (int j = 1; j < tops.Count; j++)
        {
            float hj = tops[j];
            for (int k = 0; k < n; k++) mask[k] = L.hull[k] && L.top[k] >= hj - 1e-4f;
            tO.Add(MakeOutline(mask, true, rct, rrt)); tH.Add(hj); tD.Add(hj - tops[j - 1]);
        }
        for (int j = 1; j < bots.Count; j++)
        {
            float bj = bots[j];
            for (int k = 0; k < n; k++) mask[k] = L.hull[k] && L.bot[k] <= bj + 1e-4f;
            bO.Add(MakeOutline(mask, true, rct, rrt)); bH.Add(bj); bD.Add(bots[j - 1] - bj);
        }
    }

    static void AddDistinct(List<float> list, float v)
    {
        for (int i = 0; i < list.Count; i++) if (Mathf.Abs(list[i] - v) < 1e-4f) return;
        list.Add(v);
    }

    // ---- tracing: directed boundary edges with the region on the left (x = lx right, y = ly up)
    static readonly int[] EX = { 1, 0, -1, 0 }, EY = { 0, 1, 0, -1 };

    List<List<Vector2>> Trace(bool[] mask)
    {
        var sx = new List<int>(); var sy = new List<int>(); var sd = new List<int>();
        var outE = new Dictionary<int, List<int>>();
        bool M(int x, int y) => x >= 0 && y >= 0 && x < W && y < H && mask[y * W + x];
        void Edge(int x, int y, int d)
        {
            int id = sx.Count;
            sx.Add(x); sy.Add(y); sd.Add(d);
            int v = y * (W + 1) + x;
            if (!outE.TryGetValue(v, out var l)) outE[v] = l = new List<int>(2);
            l.Add(id);
        }
        for (int cy = 0; cy < H; cy++)
            for (int cx = 0; cx < W; cx++)
            {
                if (!mask[cy * W + cx]) continue;
                if (!M(cx, cy - 1)) Edge(cx, cy, 0);
                if (!M(cx + 1, cy)) Edge(cx + 1, cy, 1);
                if (!M(cx, cy + 1)) Edge(cx + 1, cy + 1, 2);
                if (!M(cx - 1, cy)) Edge(cx, cy + 1, 3);
            }
        var used = new bool[sx.Count];
        var loops = new List<List<Vector2>>();
        for (int e0 = 0; e0 < sx.Count; e0++)
        {
            if (used[e0]) continue;
            var pts = new List<Vector2>();
            int cur = e0, guard = 0;
            while (guard++ < 100000)
            {
                used[cur] = true;
                pts.Add(new Vector2(sx[cur], sy[cur]));
                int ex = sx[cur] + EX[sd[cur]], ey = sy[cur] + EY[sd[cur]];
                int next = -1, rank = 9;
                if (outE.TryGetValue(ey * (W + 1) + ex, out var cand))
                    for (int c = 0; c < cand.Count; c++)
                    {
                        int o = sd[cand[c]], d = sd[cur];
                        int r = o == (d + 1) % 4 ? 0 : o == d ? 1 : o == (d + 3) % 4 ? 2 : 3;
                        if (r < rank) { rank = r; next = cand[c]; }
                    }
                if (next < 0 || next == e0 || used[next]) break;
                cur = next;
            }
            Clean(pts);
            if (pts.Count >= 3) loops.Add(pts);
        }
        return loops;
    }

    /// Drops repeated points, straight-through points and back-tracking spikes (in place).
    static void Clean(List<Vector2> P)
    {
        bool changed = true;
        int guard = 0;
        while (changed && P.Count >= 3 && guard++ < 64)
        {
            changed = false;
            for (int i = 0; i < P.Count && P.Count >= 3; i++)
            {
                int n = P.Count;
                Vector2 a = P[(i - 1 + n) % n], b = P[i], c = P[(i + 1) % n];
                Vector2 d0 = b - a, d1 = c - b;
                if (d1.x * d1.x + d1.y * d1.y < 1e-10f) { P.RemoveAt((i + 1) % n); changed = true; i--; continue; }
                float cr = d0.x * d1.y - d0.y * d1.x;
                float l0 = Mathf.Sqrt(d0.x * d0.x + d0.y * d0.y), l1 = Mathf.Sqrt(d1.x * d1.x + d1.y * d1.y);
                if (Mathf.Abs(cr) <= 1e-6f * l0 * l1) { P.RemoveAt(i); changed = true; i--; }
            }
        }
    }

    List<Vector2> SmoothLoop(List<Vector2> P, float rc, float rr)
    {
        int n = P.Count;
        // 1) staircase → 45° cuts through the step midpoints
        var sg = new int[n];
        var lin = new float[n];
        for (int i = 0; i < n; i++)
        {
            Vector2 a = P[(i - 1 + n) % n], b = P[i], c = P[(i + 1) % n];
            Vector2 d0 = b - a, d1 = c - b;
            sg[i] = d0.x * d1.y - d0.y * d1.x > 0f ? 1 : -1;
            lin[i] = Mathf.Sqrt(d0.x * d0.x + d0.y * d0.y);
        }
        var Q = new List<Vector2>(n * 2);
        for (int i = 0; i < n; i++)
        {
            int ip = (i - 1 + n) % n, inx = (i + 1) % n;
            float lIn = lin[i], lOut = lin[inx];
            bool stair = (sg[ip] == -sg[i] && lIn < 1.001f) || (sg[inx] == -sg[i] && lOut < 1.001f);
            float cut = stair ? 0.5f : sg[i] > 0 && cutAll > 0f ? Mathf.Min(cutAll, Mathf.Min(0.5f * lIn, 0.5f * lOut)) : 0f;
            if (cut <= 0f || Engine(P[i])) { Q.Add(P[i]); continue; }
            Vector2 din = (P[i] - P[ip]) / lIn, dout = (P[inx] - P[i]) / lOut;
            Q.Add(P[i] - din * cut);
            Q.Add(P[i] + dout * cut);
        }
        Clean(Q);
        if ((rc <= 0f && rr <= 0f) || Q.Count < 3) return Q;
        // 2) fillets
        n = Q.Count;
        var R = new List<Vector2>(n * 4);
        for (int i = 0; i < n; i++)
        {
            Vector2 a = Q[(i - 1 + n) % n], c = Q[i], e = Q[(i + 1) % n];
            Vector2 v0 = c - a, v1 = e - c;
            float l0 = v0.magnitude, l1 = v1.magnitude;
            Vector2 din = v0 / l0, dout = v1 / l1;
            float th = Mathf.Atan2(din.x * dout.y - din.y * dout.x, din.x * dout.x + din.y * dout.y);
            float rad = th > 0f ? rc : rr;
            if (Engine(c)) rad = Mathf.Min(rad, 0.2f);
            if (rad <= 0f || Mathf.Abs(th) < 1e-3f) { R.Add(c); continue; }
            float tn = Mathf.Tan(Mathf.Abs(th) * 0.5f);
            float t = Mathf.Min(rad * tn, Mathf.Min(0.5f * l0, 0.5f * l1));
            float r = t / tn;
            Vector2 T1 = c - din * t;
            Vector2 nrm = th > 0f ? new Vector2(-din.y, din.x) : new Vector2(din.y, -din.x);
            Vector2 C = T1 + nrm * r, s0 = T1 - C;
            int ns = Mathf.Max(1, Mathf.CeilToInt(Mathf.Abs(th) / (Mathf.PI * 0.5f) * segs));
            for (int k = 0; k <= ns; k++)
            {
                float ang = th * k / ns, ca = Mathf.Cos(ang), sa = Mathf.Sin(ang);
                R.Add(C + new Vector2(s0.x * ca - s0.y * sa, s0.x * sa + s0.y * ca));
            }
        }
        Clean(R);
        return R;
    }

    Outline MakeOutline(bool[] mask, bool stepOnly, float rc, float rr)
    {
        var o = new Outline();
        foreach (var loop in Trace(mask))
        {
            var P = SmoothLoop(loop, rc, rr);
            if (stepOnly) P = Split(P, 0.5f);      // short pieces, so "lies on the hull outline" is exact per piece
            int n = P.Count;
            if (n < 3) continue;
            var keep = new bool[n];
            for (int i = 0; i < n; i++)
            {
                Vector2 a = P[i], b = P[(i + 1) % n];
                keep[i] = !stepOnly || !(OnHull(a) && OnHull(b) && OnHull((a + b) * 0.5f));
            }
            for (int i = 0; i < n; i++)
            {
                if (!keep[i]) continue;
                Vector2 a = P[i], b = P[(i + 1) % n];
                o.A.Add(a); o.B.Add(b);
                o.endA.Add(!keep[(i - 1 + n) % n] ? (byte)2 : Convex(P[(i - 1 + n) % n], a, b) ? (byte)0 : (byte)1);
                o.endB.Add(!keep[(i + 1) % n] ? (byte)2 : Convex(a, b, P[(i + 2) % n]) ? (byte)0 : (byte)1);
            }
        }
        o.Index(W, H);
        return o;
    }

    /// A grid corner touching an engine block: its outline stays nearly square (the bells sit on it).
    bool Engine(Vector2 p)
    {
        if (Mathf.Abs(p.x - Mathf.Round(p.x)) > 1e-4f || Mathf.Abs(p.y - Mathf.Round(p.y)) > 1e-4f) return false;
        int x = Mathf.RoundToInt(p.x), y = Mathf.RoundToInt(p.y);
        for (int b = -1; b <= 0; b++)
            for (int a = -1; a <= 0; a++)
            {
                int cx = x + a, cy = y + b;
                if (cx >= 0 && cy >= 0 && cx < W && cy < H && bp.filled[cy * W + cx] && bp.family[cy * W + cx] == ModuleFamily.Thruster) return true;
            }
        return false;
    }

    static List<Vector2> Split(List<Vector2> P, float max)
    {
        var R = new List<Vector2>(P.Count * 2);
        for (int i = 0; i < P.Count; i++)
        {
            Vector2 a = P[i], b = P[(i + 1) % P.Count];
            int k = Mathf.Max(1, Mathf.CeilToInt((b - a).magnitude / max - 1e-4f));
            for (int q = 0; q < k; q++) R.Add(a + (b - a) * (q / (float)k));
        }
        return R;
    }

    static bool Convex(Vector2 a, Vector2 b, Vector2 c)
    {
        Vector2 d0 = b - a, d1 = c - b;
        return d0.x * d1.y - d0.y * d1.x > 0f;
    }

    bool OnHull(Vector2 p) => hull.Query(p.x, p.y, out _) < 1e-3f;

    // ------------------------------------------------------------------ fields
    bool IsHull(int x, int y) => x >= 0 && y >= 0 && x < W && y < H && L.hull[y * W + x];

    /// The hull cell nearest a plan point (its own cell first), or −1.
    int NearCell(float x, float y)
    {
        int cx = Mathf.FloorToInt(x), cy = Mathf.FloorToInt(y);
        if (IsHull(cx, cy)) return cy * W + cx;
        int best = -1;
        float bd = 9f;
        for (int yy = cy - 1; yy <= cy + 1; yy++)
            for (int xx = cx - 1; xx <= cx + 1; xx++)
            {
                if (!IsHull(xx, yy)) continue;
                float dx = Mathf.Max(0f, Mathf.Max(xx - x, x - (xx + 1)));
                float dy = Mathf.Max(0f, Mathf.Max(yy - y, y - (yy + 1)));
                float d = dx * dx + dy * dy;
                if (d < bd) { bd = d; best = yy * W + xx; }
            }
        return best;
    }

    /// Signed distance to the hull outline without the Organic wobble (+ inside).
    public float RawDist(float x, float y)
    {
        float d = hull.Query(x, y, out int sg);
        if (sg == 0) sg = IsHull(Mathf.FloorToInt(x), Mathf.FloorToInt(y)) ? 1 : -1;
        return d * sg;
    }

    /// Signed distance to the hull outline (+ inside), with the Organic wobble.
    public float Dist(float x, float y)
    {
        float d = RawDist(x, y);
        if (wobble > 0f)
        {
            float ym = bp.mirrored ? Mathf.Min(y, H - y) : y;
            d += wobble * ShipGenHash.ValueNoise(bp.seed ^ 0x51a7u, x * 0.42f, ym * 0.42f);
        }
        return d;
    }

    float Ramp(float s)
    {
        float t = Mathf.Clamp01((s + wo) / (wo + wi));
        return faceted ? t : t * t * (3f - 2f * t);
    }

    /// The deck level at a plan point (steps as coves, no edge rounding).
    float Deck(float x, float y)
    {
        float h = h0;
        for (int j = 0; j < tO.Count; j++)
        {
            float d = tO[j].Query(x, y, out int sg);
            if (sg == 0) { int k = NearCell(x, y); sg = k >= 0 && L.top[k] >= tH[j] - 1e-4f ? 1 : -1; }
            h += tD[j] * Ramp(d * sg);
        }
        return h;
    }

    float Keel(float x, float y)
    {
        float h = b0;
        for (int j = 0; j < bO.Count; j++)
        {
            float d = bO[j].Query(x, y, out int sg);
            if (sg == 0) { int k = NearCell(x, y); sg = k >= 0 && L.bot[k] <= bH[j] + 1e-4f ? 1 : -1; }
            h -= bD[j] * Ramp(d * sg);
        }
        return h;
    }

    float Bt(float dk, float kl) => Mathf.Min(rT * rise, 0.42f * (dk - kl));
    float Bb(float dk, float kl) => Mathf.Min(rB * rise, 0.42f * (dk - kl));

    /// The edge-rounding factor at a plan point (1 on plain hull, 0.3 at engine blocks).
    float Fac(float x, float y)
    {
        x = Mathf.Clamp(x, 0f, W); y = Mathf.Clamp(y, 0f, H);
        int ix = Mathf.Min(W - 1, Mathf.FloorToInt(x)), iy = Mathf.Min(H - 1, Mathf.FloorToInt(y));
        float fx = x - ix, fy = y - iy;
        int r = W + 1, i0 = iy * r + ix;
        float a = vfac[i0] + (vfac[i0 + 1] - vfac[i0]) * fx, b = vfac[i0 + r] + (vfac[i0 + r + 1] - vfac[i0 + r]) * fx;
        return a + (b - a) * fy;
    }

    /// Height and normal of the deck (top) or keel surface at a plan point inside the hull.
    void Surf(float x, float y, bool top, out float h, out Vector3 nrm)
    {
        float s = Dist(x, y), dk = Deck(x, y), kl = Keel(x, y);
        const float e = 0.01f;
        float gLx, gLy;
        if (top) { gLx = (Deck(x + e, y) - Deck(x - e, y)) / (2f * e); gLy = (Deck(x, y + e) - Deck(x, y - e)) / (2f * e); }
        else { gLx = (Keel(x + e, y) - Keel(x - e, y)) / (2f * e); gLy = (Keel(x, y + e) - Keel(x, y - e)) / (2f * e); }
        float fc = Fac(x, y);
        float r = (top ? rT : rB) * fc;
        float b = (top ? Bt(dk, kl) : Bb(dk, kl)) * fc;
        float lv = top ? dk : kl, sgn = top ? 1f : -1f;
        if (r <= 0f || s >= r)
        {
            h = lv;
            nrm = Nz(new Vector3(-gLy * sgn, sgn, -gLx * sgn));
            return;
        }
        float gSx = (Dist(x + e, y) - Dist(x - e, y)) / (2f * e), gSy = (Dist(x, y + e) - Dist(x, y - e)) / (2f * e);
        float u = Mathf.Clamp01(1f - s / r);
        float px, py, pv;
        if (round)
        {
            float q = Mathf.Sqrt(Mathf.Max(0f, 1f - u * u));
            h = lv - sgn * b * (1f - q);
            float k = b * u / r;
            px = -q * gLx * sgn - k * gSx; py = -q * gLy * sgn - k * gSy; pv = q * sgn;
        }
        else
        {
            h = lv - sgn * b * u;
            float k = b / r;
            px = -gLx * sgn - k * gSx; py = -gLy * sgn - k * gSy; pv = sgn;
        }
        nrm = Nz(new Vector3(py, pv, px));
    }

    /// The deck / keel heights where they meet the wall, at a plan point on the outline.
    void EdgeSpan(float x, float y, out float zt, out float zb)
    {
        float dk = Deck(x, y), kl = Keel(x, y);
        float fc = Fac(x, y);
        zt = rT > 0f ? dk - Bt(dk, kl) * fc : dk;
        zb = rB > 0f ? kl + Bb(dk, kl) * fc : kl;
    }

    /// Outward horizontal normal of the outline at a plan point (3D).
    Vector3 OutN(float x, float y)
    {
        const float e = 0.01f;
        float gx = (Dist(x + e, y) - Dist(x - e, y)), gy = (Dist(x, y + e) - Dist(x, y - e));
        return Nz(new Vector3(-gy, 0f, -gx));
    }

    /// Halfway up the straight wall at a plan point (snapped onto the outline).
    public float WallMidAt(float x, float y)
    {
        EdgeSpan(x, y, out float zt, out float zb);
        return (zt + zb) * 0.5f;
    }

    /// A point on the cell grid moved along (ox, oy) onto the outline.
    public Vector2 Snap(float x, float y, float ox, float oy)
    {
        for (int i = 0; i < 3; i++)
        {
            float s = Dist(x, y);
            x += ox * s; y += oy * s;
        }
        return new Vector2(x, y);
    }

    static Vector3 Nz(Vector3 w) { float l = w.magnitude; return l > 1e-8f ? w / l : Vector3.up; }

    // ------------------------------------------------------------------ mesh
    Vector3 P3(float x, float y, float z) => new Vector3(y - H * 0.5f, z, x - W * 0.5f);
    static Vector2 UvT(float x, float y) => new Vector2(x * UV, y * UV);

    struct Cross { public float x, y; public int top, bot, wTop, wBot; }

    public void Mesh(GenMesh m)
    {
        int NX = (W + 2) * S + 1, NY = (H + 2) * S + 1;
        float inv = 1f / S;
        float X(int gi) => -1f + gi * inv;
        float Y(int gj) => -1f + gj * inv;
        var sv = new float[NX * NY];
        for (int j = 0; j < NY; j++)
            for (int i = 0; i < NX; i++)
            {
                float s = Dist(X(i), Y(j));
                sv[j * NX + i] = s < 1e-4f ? Mathf.Min(s, -1e-4f) : s;   // on the outline counts as outside: no slivers
            }
        var vT = new int[NX * NY];
        var vB = new int[NX * NY];
        var hT = new float[NX * NY];
        var hB = new float[NX * NY];
        for (int q = 0; q < vT.Length; q++) { vT[q] = -1; vB[q] = -1; }
        var cross = new Dictionary<int, int>();
        var cr = new List<Cross>();
        int NC = (NX - 1) * (NY - 1);
        var flatT = new float[NC];
        var flatB = new float[NC];
        for (int c = 0; c < NC; c++) { flatT[c] = float.NaN; flatB[c] = float.NaN; }
        int slot = m.Use(GenMesh.Hull);

        int SampleV(int si, bool deck)
        {
            var arr = deck ? vT : vB;
            if (arr[si] >= 0) return arr[si];
            float x = X(si % NX), y = Y(si / NX);
            Surf(x, y, deck, out float h, out Vector3 nr);
            (deck ? hT : hB)[si] = h;
            arr[si] = m.VertUv(P3(x, y, h), nr, UvT(x, y));
            return arr[si];
        }

        int CrossAt(int eid)
        {
            if (cross.TryGetValue(eid, out int ci)) return ci;
            int base0 = eid >> 1, i1 = base0 % NX, j1 = base0 / NX;
            int i2 = (eid & 1) == 0 ? i1 + 1 : i1, j2 = (eid & 1) == 0 ? j1 : j1 + 1;
            float ax = X(i1), ay = Y(j1), bx = X(i2), by = Y(j2);
            float sa = sv[j1 * NX + i1], sb = sv[j2 * NX + i2];
            // regula falsi on the true distance (the samples bracket the outline)
            float ta = 0f, tb = 1f, fa = sa, fb = sb;
            float t = fa / (fa - fb);
            for (int it = 0; it < 6; it++)
            {
                float ft = Dist(ax + (bx - ax) * t, ay + (by - ay) * t);
                if (Mathf.Abs(ft) < 1e-5f) break;
                if ((ft > 0f) == (fa > 0f)) { ta = t; fa = ft; } else { tb = t; fb = ft; }
                t = ta + (tb - ta) * fa / (fa - fb);
            }
            float x = ax + (bx - ax) * t, y = ay + (by - ay) * t;
            EdgeSpan(x, y, out float zt, out float zb);
            Vector3 on = OutN(x, y);
            Vector3 up = round && rT > 0f ? on : rT > 0f ? Nz(on + Vector3.up) : Vector3.up;
            Vector3 dn = round && rB > 0f ? on : rB > 0f ? Nz(on + Vector3.down) : Vector3.down;
            var c = new Cross { x = x, y = y };
            c.top = m.VertUv(P3(x, y, zt), up, UvT(x, y));
            c.bot = m.VertUv(P3(x, y, zb), dn, UvT(x, y));
            float along = (x + y) * UV;
            c.wTop = m.VertUv(P3(x, y, zt), on, new Vector2(along, zt * UV));
            c.wBot = m.VertUv(P3(x, y, zb), on, new Vector2(along, zb * UV));
            cr.Add(c);
            cross[eid] = cr.Count - 1;
            return cr.Count - 1;
        }

        int Vtx(int code, bool deck) => code >= 0 ? SampleV(code, deck) : (deck ? cr[-code - 1].top : cr[-code - 1].bot);

        var poly = new List<int>(8);
        var cs = new int[4];
        var ein = new bool[4];
        for (int j = 0; j < NY - 1; j++)
            for (int i = 0; i < NX - 1; i++)
            {
                cs[0] = j * NX + i; cs[1] = cs[0] + 1; cs[2] = cs[1] + NX; cs[3] = cs[0] + NX;
                int bits = 0;
                for (int q = 0; q < 4; q++) { ein[q] = sv[cs[q]] > 0f; if (ein[q]) bits |= 1 << q; }
                if (bits == 0) continue;
                int cell = j * (NX - 1) + i;
                if (bits == 15)
                {
                    for (int side = 0; side < 2; side++)
                    {
                        bool top = side == 0;
                        int a = SampleV(cs[0], top), b = SampleV(cs[1], top), c = SampleV(cs[2], top), d = SampleV(cs[3], top);
                        var hh = top ? hT : hB;
                        float h0v = hh[cs[0]], h1v = hh[cs[1]], h2v = hh[cs[2]], h3v = hh[cs[3]];
                        if (Mathf.Abs(h1v - h0v) < 1e-6f && Mathf.Abs(h2v - h0v) < 1e-6f && Mathf.Abs(h3v - h0v) < 1e-6f
                            && Flat(m, a) && Flat(m, b) && Flat(m, c) && Flat(m, d))
                        {
                            (top ? flatT : flatB)[cell] = h0v;
                            continue;
                        }
                        Vector3 wn = top ? Vector3.up : Vector3.down;
                        if (Mathf.Abs(h0v - h2v) <= Mathf.Abs(h1v - h3v)) { Emit(m, slot, a, b, c, wn); Emit(m, slot, a, c, d, wn); }
                        else { Emit(m, slot, a, b, d, wn); Emit(m, slot, b, c, d, wn); }
                    }
                    continue;
                }
                // marching squares: corners + crossings in walk order
                poly.Clear();
                for (int q = 0; q < 4; q++)
                {
                    if (ein[q]) poly.Add(cs[q]);
                    if (ein[q] != ein[(q + 1) % 4])
                    {
                        int edge = q == 0 ? (cs[0] << 1) : q == 1 ? ((cs[1] << 1) | 1) : q == 2 ? (cs[3] << 1) : ((cs[0] << 1) | 1);
                        poly.Add(-(CrossAt(edge) + 1));
                    }
                }
                bool saddle = bits == 5 || bits == 10;
                if (saddle && Dist(X(i) + inv * 0.5f, Y(j) + inv * 0.5f) <= 0f)
                {
                    // rotate so the polygon starts with a crossing followed by a corner
                    int r0 = 0;
                    for (int q = 0; q < poly.Count; q++) if (poly[q] < 0 && poly[(q + 1) % poly.Count] >= 0) { r0 = q; break; }
                    int p0 = poly[r0], p1 = poly[(r0 + 1) % 6], p2 = poly[(r0 + 2) % 6], p3 = poly[(r0 + 3) % 6], p4 = poly[(r0 + 4) % 6], p5 = poly[(r0 + 5) % 6];
                    Piece(m, slot, p0, p1, p2, Vtx, cr, X(p1 % NX), Y(p1 / NX));
                    Piece(m, slot, p3, p4, p5, Vtx, cr, X(p4 % NX), Y(p4 / NX));
                    continue;
                }
                for (int side = 0; side < 2; side++)
                {
                    bool top = side == 0;
                    Vector3 wn = top ? Vector3.up : Vector3.down;
                    int f0 = Vtx(poly[0], top);
                    for (int q = 1; q + 1 < poly.Count; q++) Emit(m, slot, f0, Vtx(poly[q], top), Vtx(poly[q + 1], top), wn);
                }
                float ix = 0f, iy = 0f; int ni = 0;
                for (int q = 0; q < poly.Count; q++) if (poly[q] >= 0) { ix += X(poly[q] % NX); iy += Y(poly[q] / NX); ni++; }
                ix /= ni; iy /= ni;
                for (int q = 0; q < poly.Count; q++)
                {
                    int a = poly[q], b = poly[(q + 1) % poly.Count];
                    if (a < 0 && b < 0) Wall(m, slot, cr[-a - 1], cr[-b - 1], ix, iy);
                }
            }

        MergeFlats(m, slot, flatT, NX - 1, NY - 1, inv, true);
        MergeFlats(m, slot, flatB, NX - 1, NY - 1, inv, false);
    }

    delegate int VtxFn(int code, bool top);

    void Piece(GenMesh m, int slot, int p0, int p1, int p2, VtxFn Vtx, List<Cross> cr, float ix, float iy)
    {
        for (int side = 0; side < 2; side++)
        {
            bool top = side == 0;
            Emit(m, slot, Vtx(p0, top), Vtx(p1, top), Vtx(p2, top), top ? Vector3.up : Vector3.down);
        }
        // the crossing pair of a corner-centred triangle: p0 and p2 (p1 is the inside corner)
        if (p0 < 0 && p2 < 0) Wall(m, slot, cr[-p0 - 1], cr[-p2 - 1], ix, iy);
    }

    static bool Flat(GenMesh m, int v)
    {
        var n = m.n[v];
        return Mathf.Abs(n.y) > 0.99999f;
    }

    /// The wall strip between two crossings, facing away from the inside point (ix, iy).
    void Wall(GenMesh m, int slot, Cross a, Cross b, float ix, float iy)
    {
        float mx = (a.x + b.x) * 0.5f - ix, my = (a.y + b.y) * 0.5f - iy;
        var wn = new Vector3(my, 0f, mx);
        Emit(m, slot, a.wTop, b.wTop, b.wBot, wn);
        Emit(m, slot, a.wTop, b.wBot, a.wBot, wn);
    }

    /// One triangle wound to face `want` (the shell is a height field: decks face up, keels down,
    /// walls out — geometry decides, not the vertex normals, so slivers at the outline never flip).
    /// Faceted gets its own vertices with the face normal.
    void Emit(GenMesh m, int slot, int a, int b, int c, Vector3 want)
    {
        if (a == b || b == c || a == c) return;
        Vector3 pa = m.v[a], pb = m.v[b], pc = m.v[c];
        Vector3 fn = Vector3.Cross(pb - pa, pc - pa);
        bool flip = Vector3.Dot(fn, want) < 0f;
        if (faceted)
        {
            Vector3 f = fn.sqrMagnitude > 1e-16f ? (flip ? -fn : fn).normalized : want.normalized;
            a = m.VertUv(pa, f, m.uv[a]); b = m.VertUv(pb, f, m.uv[b]); c = m.VertUv(pc, f, m.uv[c]);
        }
        var list = m.tris[slot];
        list.Add(a);
        if (flip) { list.Add(c); list.Add(b); } else { list.Add(b); list.Add(c); }
    }

    /// Flat sub-cells of one height → maximal rectangles (rows, then grown downward).
    void MergeFlats(GenMesh m, int slot, float[] flat, int CX, int CY, float inv, bool top)
    {
        var used = new bool[flat.Length];
        Vector3 up = top ? Vector3.up : Vector3.down;
        for (int j = 0; j < CY; j++)
            for (int i = 0; i < CX; i++)
            {
                int c = j * CX + i;
                if (used[c] || float.IsNaN(flat[c])) continue;
                float h = flat[c];
                int i1 = i;
                while (i1 + 1 < CX && !used[c + i1 + 1 - i] && Same(flat[c + i1 + 1 - i], h)) i1++;
                int j1 = j;
                while (j1 + 1 < CY)
                {
                    bool ok = true;
                    for (int x = i; x <= i1 && ok; x++) { int cc = (j1 + 1) * CX + x; ok = !used[cc] && Same(flat[cc], h); }
                    if (!ok) break;
                    j1++;
                }
                for (int y = j; y <= j1; y++) for (int x = i; x <= i1; x++) used[y * CX + x] = true;
                float x0 = -1f + i * inv, x1 = -1f + (i1 + 1) * inv, y0 = -1f + j * inv, y1 = -1f + (j1 + 1) * inv;
                int v0 = m.VertUv(P3(x0, y0, h), up, UvT(x0, y0)), v1 = m.VertUv(P3(x1, y0, h), up, UvT(x1, y0));
                int v2 = m.VertUv(P3(x1, y1, h), up, UvT(x1, y1)), v3 = m.VertUv(P3(x0, y1, h), up, UvT(x0, y1));
                m.Tri(slot, v0, v1, v2); m.Tri(slot, v0, v2, v3);
            }
    }

    static bool Same(float a, float b) => !float.IsNaN(a) && Mathf.Abs(a - b) < 1e-6f;

    // ------------------------------------------------------------------ hull detail
    /// Windows along tall straight side walls (Smooth / Faceted; Organic grows veins instead) and the
    /// running lights, snapped onto the smoothed outline.
    public void Detail(GenMesh m)
    {
        int glow = GenMesh.Paint(GenMesh.Emis, GenMesh.Race);
        if (!Organic)
            for (int k = 0; k < W * H; k++)
            {
                if (!bp.filled[k]) continue;
                var fam = bp.family[k];
                if (fam != ModuleFamily.Frame && fam != ModuleFamily.Command && fam != ModuleFamily.Bay && fam != ModuleFamily.Sensor) continue;
                int cx = k % W, cy = k / W;
                for (int s = 2; s < 4; s++)
                {
                    int dy = ShipHullLevels.DY[s];
                    if (IsHull(cx, cy + dy)) continue;
                    // a straight run: both neighbours along the side share this exterior side
                    if (!IsHull(cx - 1, cy) || !IsHull(cx + 1, cy) || IsHull(cx - 1, cy + dy) || IsHull(cx + 1, cy + dy)) continue;
                    float py = s == 2 ? cy : cy + 1;
                    EdgeSpan(cx + 0.5f, py, out float zt, out float zb);
                    float hgt = zt - zb;
                    if (hgt < 0.07f) continue;
                    float zc = (zt + zb) * 0.5f, hh = Mathf.Min(0.045f, hgt * 0.36f) * 0.5f;
                    Vector3 nn = new Vector3(dy, 0f, 0f), o = nn * 0.006f;
                    int sl = m.Use(glow);
                    for (int q = 0; q < 3; q++)
                    {
                        float x0 = cx + 0.15f + q * 0.28f, x1 = x0 + 0.14f;
                        int i0 = m.Vert(P3(x0, py, zc - hh) + o, nn), i1 = m.Vert(P3(x1, py, zc - hh) + o, nn);
                        int i2 = m.Vert(P3(x1, py, zc + hh) + o, nn), i3 = m.Vert(P3(x0, py, zc + hh) + o, nn);
                        m.Tri(sl, i0, i1, i2); m.Tri(sl, i0, i2, i3);
                    }
                }
            }
        int port = -1, star = -1, stern = -1;
        float midY = (H - 1) * 0.5f;
        for (int k = 0; k < W * H; k++)
        {
            if (!bp.filled[k]) continue;
            int x = k % W, y = k / W;
            if (port < 0 || y < port / W || (y == port / W && x > port % W)) port = k;
            if (star < 0 || y > star / W || (y == star / W && x > star % W)) star = k;
            if (stern < 0 || x < stern % W || (x == stern % W && Mathf.Abs(y - midY) < Mathf.Abs(stern / W - midY))) stern = k;
        }
        if (port >= 0) Lamp(m, port % W + 0.6f, port / W + 0.5f, 0f, -1f, ShipBlockPalette.NavRed);
        if (star >= 0) Lamp(m, star % W + 0.6f, star / W + 0.5f, 0f, 1f, ShipBlockPalette.NavGreen);
        if (stern >= 0 && bp.family[stern] != ModuleFamily.Thruster) Lamp(m, stern % W + 0.5f, stern / W + 0.5f, -1f, 0f, ShipBlockPalette.NavWhite);
    }

    void Lamp(GenMesh m, float x, float y, float ox, float oy, int pal)
    {
        var p = Snap(x, y, ox, oy);
        float z = WallMidAt(p.x, p.y);
        Vector3 w = P3(p.x, p.y, z) + new Vector3(oy, 0f, ox) * 0.02f;
        GenPrim.Box(m, new Xf(w), 0.07f, 0.05f, 0.1f, GenMesh.Paint(GenMesh.Emis, pal), true);
    }

    /// A rib for Organic hulls: a tube following the shell's cross-section over the edge at a plan
    /// point on the outline (outward direction ox, oy), from the deck in to the keel in.
    public void Rib(GenMesh m, float x, float y, float ox, float oy, float r, int paint)
    {
        var p = Snap(x, y, ox, oy);
        var pts = new List<Vector3>(10);
        float[] ins = { 0.55f, 0.32f, 0.14f };
        for (int i = 0; i < ins.Length; i++)
        {
            float qx = p.x - ox * ins[i], qy = p.y - oy * ins[i];
            Surf(qx, qy, true, out float h, out Vector3 n);
            pts.Add(P3(qx, qy, h) + n * r);
        }
        EdgeSpan(p.x, p.y, out float zt, out float zb);
        Vector3 o3 = new Vector3(oy, 0f, ox) * r;
        pts.Add(P3(p.x, p.y, zt) + o3);
        pts.Add(P3(p.x, p.y, zb) + o3);
        for (int i = ins.Length - 1; i >= 0; i--)
        {
            float qx = p.x - ox * ins[i], qy = p.y - oy * ins[i];
            Surf(qx, qy, false, out float h, out Vector3 n);
            pts.Add(P3(qx, qy, h) + n * r);
        }
        for (int i = 0; i + 1 < pts.Count; i++) GenPrim.Strut(m, pts[i], pts[i + 1], r, 4, paint);
    }
}
