using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// SHIP MODULE KIT — stages 3 and 5 (§7.2): modules on the blocks, links between them, civ decoration.
// Pure C# (GenMesh + Vector3 math) — safe on a worker thread.
//
// A SYSTEM, not a tile, is the unit (the designer's "system" = same-component tiles touching edge to edge):
//  · Every system gets a housing ("plinth"): conformal plates over its row runs that follow the deck,
//    continuous inside the system and inset 0.07 against a different neighbour (or a step in its own
//    deck), 0.18 from the hull's own edge and never less than the bevel there + 0.03 — so a 3×2 laser
//    battery is ONE slab, two different systems side by side keep a clean seam, and nothing hangs over
//    a bevel. (v3: decks are flat per cell, so a run is also split where the deck height changes.)
//  · Heads sit on the tiles that matter: turrets on the primary and every exterior tile of a weapon
//    system (inner tiles get feed hatches), one engine bell per exposed tile of an engine block (v3:
//    GenPrim.Bell, centred on the block's wall, gunmetal with a glowing throat), one reactor
//    core on the primary with smaller cores + a glowing bus bar along the bank, ONE wide dome over a
//    compact shield system (per-tile domes when it is stringy), one long pod per row of a cargo bay,
//    one gantry per row of a construction bay. Survey Scopes: a receiver dish with a feed horn on the
//    primary, survey telescopes on the rest.
//  · Barrels stop inside their own tile when the next tile is filled (0.40), overhang over space (0.62).
//  · Power conduits: one short MARK-coloured pipe across the shared edge of a reactor bank and each
//    system it feeds.
//  · Islands (pieces not joined edge to edge) are joined to the main body by struts (greedy nearest
//    tile, biggest piece first; long booms get a twin) — scattered blocks read as pods on a frame.
//  · Decoration only on bare hull (frame tiles), the rim and the keel, never on a module; a 2×2 bare
//    interior block on one deck level gets one bigger civ structure (deck house / blister / slag stack /
//    crystal cluster / seed pod); single bare cells get ShipGreebleKit pieces inside their bevels, and
//    the kit's conduits / keel row (v3).
// LOD: lod 0 = hi (full, `detail` 0..3 drops decoration, then filler, then halves segments), lod 1 =
// mid (halved segments, no filler), lod 2 = the plainest mid (one block per system).
// ============================================================================================
public sealed class ShipGenOut
{
    public readonly List<Vector3> nozzleP = new List<Vector3>();
    public readonly List<float> nozzleR = new List<float>(), nozzleGlow = new List<float>();
    public readonly List<Vector3> gunP = new List<Vector3>(), gunD = new List<Vector3>();
    public readonly List<int> gunGroup = new List<int>();

    public void Nozzle(Vector3 p, float r, float glow) { nozzleP.Add(p); nozzleR.Add(r); nozzleGlow.Add(glow); }
    public void Gun(Vector3 p, Vector3 d, int group) => Gun(p, d, group, -1);

    // ---- moving parts (ShipParts.cs, 2026-12-10) -------------------------------------------------
    // Only the hi build asks for them (`wantParts`); everything else is merged as before.
    public bool wantParts;
    public readonly List<GenPartOut> parts = new List<GenPartOut>();
    /// Per gun: the part index its muzzle rides on, or -1 (fixed mount).
    public readonly List<int> gunPart = new List<int>();
    /// Effect anchors for ShipCombatFx: reactor cores, shield emitters, hangar doors (+ their facing).
    public readonly List<Vector3> reactorP = new List<Vector3>(), shieldP = new List<Vector3>();
    public readonly List<Vector3> hangarP = new List<Vector3>(), hangarD = new List<Vector3>();
    public readonly List<int> hangarGroup = new List<int>();

    const int MaxTurretParts = 10, MaxDishParts = 2, MaxDoorParts = 4;
    int turrets, dishes, doors;

    public void Gun(Vector3 p, Vector3 d, int group, int part)
    {
        gunP.Add(p); gunD.Add(d); gunGroup.Add(group); gunPart.Add(part);
        if (part >= 0 && part < parts.Count) { parts[part].gun = gunP.Count - 1; parts[part].muzzleLocal = p - parts[part].pivot; }
    }

    /// Start a moving part; returns its index, or -1 when parts are off or that kind's budget is spent
    /// (the caller then emits into the merged mesh as before). A TurretPitch must name its TurretYaw.
    public int BeginPart(ShipPartKind kind, int parent, Vector3 pivot, Vector3 rest, int group)
    {
        if (!wantParts) return -1;
        switch (kind)
        {
            case ShipPartKind.TurretYaw: if (turrets >= MaxTurretParts) return -1; turrets++; break;
            case ShipPartKind.Dish: if (dishes >= MaxDishParts) return -1; dishes++; break;
            case ShipPartKind.Door: if (doors >= MaxDoorParts) return -1; doors++; break;
            default: if (parent < 0) return -1; break;
        }
        parts.Add(new GenPartOut { kind = kind, parent = parent, pivot = pivot, rest = rest, group = group });
        return parts.Count - 1;
    }

    /// The mesh to emit a part's geometry into: its own, or the merged one when it is not a part.
    public GenMesh MeshOf(int part, GenMesh merged) => part >= 0 && part < parts.Count ? parts[part].mesh : merged;
}

public static class ShipModuleKit
{
    const float INSET = 0.07f, EDGE = 0.18f;
    const int HULL = GenMesh.Hull, ACCENT = GenMesh.Accent, EMIS = GenMesh.Emis, MARK = GenMesh.Mark, DARK = GenMesh.Dark, RACE = GenMesh.Race;

    sealed class Ctx
    {
        public ShipBlueprint bp;
        public ShipField F;
        public CivShipStyle st;
        public GenMesh m;
        public ShipGenOut o;
        public int lod, seg, small;
        public bool filler;
        public float[] th;     // housing thickness per system
    }

    static int P(int slot, int pal) => GenMesh.Paint(slot, pal);
    static Vector3 V(float x, float y, float z) => new Vector3(x, y, z);
    static Xf X0(float x, float y, float z) => new Xf(new Vector3(x, y, z));
    static Xf XR(float x, float y, float z, float ex, float ey, float ez) => new Xf(new Vector3(x, y, z), new Vector3(ex, ey, ez));

    public static Vector3 FacDir(float deg)
    {
        float r = deg * Mathf.Deg2Rad;
        return new Vector3(Mathf.Sin(r), 0f, Mathf.Cos(r));
    }

    static void TilePos(ShipBlueprint bp, int k, out int lx, out int ly, out float X, out float Z)
    {
        lx = k % bp.W; ly = k / bp.W;
        X = ly + 0.5f - bp.H * 0.5f; Z = lx + 0.5f - bp.W * 0.5f;
    }

    static float TopC(Ctx c, int lx, int ly) => c.F.TopAt(lx + 0.5f, ly + 0.5f);

    /// Open sides as yaw degrees, astern first (180, 90, 270, 0). Returns the count written to buf.
    static int OpenDirs(ShipBlueprint bp, int k, int[] buf)
    {
        int o = bp.open[k], n = 0;
        if ((o & 1) != 0) buf[n++] = 180;
        if ((o & 8) != 0) buf[n++] = 90;
        if ((o & 4) != 0) buf[n++] = 270;
        if ((o & 2) != 0) buf[n++] = 0;
        return n;
    }

    static bool CellFilled(ShipBlueprint bp, int lx, int ly) => lx >= 0 && lx < bp.W && ly >= 0 && ly < bp.H && bp.filled[ly * bp.W + lx];
    static int CellSys(ShipBlueprint bp, int lx, int ly) => lx >= 0 && lx < bp.W && ly >= 0 && ly < bp.H ? bp.system[ly * bp.W + lx] : -1;

    // ------------------------------------------------------------------ housings
    /// A plate on the deck over lx ∈ [x0, x1], ly ∈ [y0, y1]: a grid (≤ 0.5 tile per step) that follows the
    /// height field lifted by th, with skirts down into the deck. Vertices are pulled inside the outline.
    static void Plate(Ctx c, float x0, float x1, float y0, float y1, float th, int paint)
    {
        if (c.F.shell != null) { Pad(c, x0, x1, y0, y1, th, paint); return; }
        var m = c.m; var F = c.F; var bp = c.bp;
        int slot = m.Use(paint);
        int nx = Mathf.Max(1, Mathf.CeilToInt((x1 - x0) / 0.5f - 1e-4f)), ny = Mathf.Max(1, Mathf.CeilToInt((y1 - y0) / 0.5f - 1e-4f));
        int start = m.v.Count, stride = nx + 1;
        const float e = 0.05f;
        float cxp = (x0 + x1) * 0.5f, cyp = (y0 + y1) * 0.5f;
        for (int a = 0; a <= ny; a++)
            for (int b = 0; b <= nx; b++)
            {
                float ly = y0 + (y1 - y0) * a / ny, lx = x0 + (x1 - x0) * b / nx;
                for (int it = 0; it < 6; it++)
                {
                    if (F.FieldAt(lx, ly) > F.t + 0.25f && F.DistAt(lx, ly) >= 0.12f) break;
                    lx += (cxp - lx) * 0.18f; ly += (cyp - ly) * 0.18f;
                }
                float y = F.TopAt(lx, ly) + th;
                float gx = (F.TopAt(lx, ly + e) - F.TopAt(lx, ly - e)) / (2f * e);
                float gz = (F.TopAt(lx + e, ly) - F.TopAt(lx - e, ly)) / (2f * e);
                m.Vert(V(ly - bp.H * 0.5f, y, lx - bp.W * 0.5f), Xf.Norm(V(-gx, 1f, -gz)));
            }
        for (int a = 0; a < ny; a++)
            for (int b = 0; b < nx; b++)
            {
                int i00 = start + a * stride + b, i01 = i00 + 1, i10 = i00 + stride, i11 = i10 + 1;
                m.Tri(slot, i00, i10, i11); m.Tri(slot, i00, i11, i01);
            }
        // skirts on the four sides
        for (int side = 0; side < 4; side++)
        {
            int cnt = side < 2 ? nx + 1 : ny + 1;
            Vector3 nw = side == 0 ? V(-1f, 0f, 0f) : side == 1 ? V(1f, 0f, 0f) : side == 2 ? V(0f, 0f, -1f) : V(0f, 0f, 1f);
            for (int q = 0; q < cnt - 1; q++)
            {
                int ia, ib;
                if (side == 0) { ia = start + q; ib = ia + 1; }
                else if (side == 1) { ia = start + ny * stride + q; ib = ia + 1; }
                else if (side == 2) { ia = start + q * stride; ib = ia + stride; }
                else { ia = start + q * stride + nx; ib = ia + stride; }
                Vector3 p0 = m.v[ia], p1 = m.v[ib];
                int j0 = m.Vert(p0, nw), j1 = m.Vert(p1, nw);
                int j2 = m.Vert(V(p1.x, p1.y - th - 0.05f, p1.z), nw), j3 = m.Vert(V(p0.x, p0.y - th - 0.05f, p0.z), nw);
                m.Tri(slot, j0, j1, j2); m.Tri(slot, j0, j2, j3);
            }
        }
    }

    /// Smooth / Organic / Faceted hulls (ShipHullShell): the housing as a pad in the hull's finish — plan
    /// corners rounded (Faceted: cut at 45°), a soft (Faceted: chamfered) top edge, a skirt into the deck.
    /// About the grid plate's cost: hi (detail 0–1) 5 triangles per perimeter vertex (12 rounded, 8 cut);
    /// mid / lo and the budget fallbacks: cut corners, no edge band (24 triangles).
    static void Pad(Ctx c, float x0, float x1, float y0, float y1, float th, int paint)
    {
        var m = c.m; var F = c.F; var bp = c.bp;
        float w = x1 - x0, h = y1 - y0;
        if (w <= 0.02f || h <= 0.02f) return;
        bool fac = F.shell.Faceted, fine = c.filler;
        int slot = m.Use(paint);
        float rc = Mathf.Min(fac ? 0.16f : 0.32f, 0.48f * Mathf.Min(w, h));
        float e = fine ? Mathf.Min(Mathf.Min(fac ? 0.06f : 0.09f, rc), th * 0.8f) : 0f;
        int cseg = fac || !fine ? 1 : 2, np = 4 * (cseg + 1);
        float cx = (x0 + x1) * 0.5f, cy = (y0 + y1) * 0.5f;
        float X(float ly) => ly - bp.H * 0.5f;
        float Z(float lx) => lx - bp.W * 0.5f;
        float deck = F.TopAt(cx, cy);
        int ctr = m.Vert(V(X(cy), deck + th, Z(cx)), V(0f, 1f, 0f));
        int first = m.v.Count;
        for (int k = 0; k < 4; k++)
        {
            float ccx = k == 0 || k == 3 ? x1 - rc : x0 + rc, ccy = k < 2 ? y1 - rc : y0 + rc;
            for (int q = 0; q <= cseg; q++)
            {
                float ang = (k + q / (float)cseg) * Mathf.PI * 0.5f;
                float dx = Mathf.Cos(ang), dy = Mathf.Sin(ang);
                float ox = ccx + dx * rc, oy = ccy + dy * rc, ix = ccx + dx * (rc - e), iy = ccy + dy * (rc - e);
                float T = F.TopAt(Mathf.Clamp(ox, x0 + 0.01f, x1 - 0.01f), Mathf.Clamp(oy, y0 + 0.01f, y1 - 0.01f));
                Vector3 o = V(dy, 0f, dx);
                // 4 vertices per perimeter point: inner top, outer top (edge), skirt top, skirt foot
                m.Vert(V(X(iy), T + th, Z(ix)), Xf.Norm(o * 0.25f + V(0f, 1f, 0f)));
                m.Vert(V(X(oy), T + th - e, Z(ox)), Xf.Norm(o * 0.9f + V(0f, 0.45f, 0f)));
                m.Vert(V(X(oy), T + th - e, Z(ox)), Xf.Norm(o + V(0f, 0.1f, 0f)));
                m.Vert(V(X(oy), T - 0.05f, Z(ox)), o);
            }
        }
        for (int i = 0; i < np; i++)
        {
            int a = first + i * 4, b = first + ((i + 1) % np) * 4;
            if (fac)
            {
                if (fine) FlatQuad(m, slot, a, b, b + 1, a + 1);
                FlatQuad(m, slot, a + 2, b + 2, b + 3, a + 3);
            }
            else
            {
                if (fine) { m.Tri(slot, a, b, b + 1); m.Tri(slot, a, b + 1, a + 1); }
                m.Tri(slot, a + 2, b + 2, b + 3); m.Tri(slot, a + 2, b + 3, a + 3);
            }
            m.Tri(slot, ctr, a, b);
        }
    }

    /// A quad of existing vertices re-emitted with its own face normal (faceted pads).
    static void FlatQuad(GenMesh m, int slot, int a, int b, int c2, int d)
    {
        Vector3 pa = m.v[a], pb = m.v[b], pc = m.v[c2], pd = m.v[d];
        Vector3 fn = Vector3.Cross(pc - pa, pb - pd);
        Vector3 hint = m.n[a] + m.n[b] + m.n[c2] + m.n[d];
        if (fn.sqrMagnitude < 1e-14f) fn = hint;
        if (Vector3.Dot(fn, hint) < 0f) fn = -fn;
        fn = Xf.Norm(fn);
        int i0 = m.Vert(pa, fn), i1 = m.Vert(pb, fn), i2 = m.Vert(pc, fn), i3 = m.Vert(pd, fn);
        m.Tri(slot, i0, i1, i2); m.Tri(slot, i0, i2, i3);
    }

    struct Run { public int ly, a, b; }

    static List<Run> RunsOf(ShipBlueprint bp, int[] cells)
    {
        var sorted = new List<int>(cells);
        sorted.Sort();                        // row-major: ly * W + lx
        var runs = new List<Run>();
        int q = 0;
        while (q < sorted.Count)
        {
            int ly = sorted[q] / bp.W, a = sorted[q] % bp.W, b = a;
            q++;
            while (q < sorted.Count && sorted[q] / bp.W == ly && sorted[q] % bp.W == b + 1) { b++; q++; }
            runs.Add(new Run { ly = ly, a = a, b = b });
        }
        return runs;
    }

    /// How far a housing stops short of side `side` of its cell k: 0 inside the system on the same deck,
    /// `inset` against another system or a deck step, EDGE at the hull's edge — and never less than the
    /// bevel cut on that side + 0.03 (v3), so no plate hangs over a sloped edge.
    static float SideInset(Ctx c, BlueprintSystem s, int k, int side, float inset)
    {
        var bp = c.bp; var L = c.F.L;
        int nx = k % bp.W + ShipHullLevels.DX[side], ny = k / bp.W + ShipHullLevels.DY[side];
        if (CellSys(bp, nx, ny) == s.index)
            return Mathf.Abs(L.top[ny * bp.W + nx] - L.top[k]) < 1e-4f ? 0f : inset;
        float baseIn = CellFilled(bp, nx, ny) ? inset : EDGE;
        float w = L.tw[k * 4 + side];
        return w > 0f ? Mathf.Max(baseIn, w + 0.03f) : baseIn;
    }

    static void Plinth(Ctx c, BlueprintSystem s, float th, int paint, float inset = INSET)
    {
        var bp = c.bp; var L = c.F.L;
        // Rounded pads (shell finishes) show every run's corners: a block taller than it is long (an
        // engine row across the stern) is laid in columns instead, so it stays one pad.
        if (c.F.shell != null && ColumnRuns(bp, s.cells) < RunsOf(bp, s.cells).Count) { PlinthCols(c, s, th, paint, inset); return; }
        foreach (var run in RunsOf(bp, s.cells))
        {
            int a0 = run.a;
            while (a0 <= run.b)            // split the run where the deck height changes
            {
                int b0 = a0;
                float h = L.top[run.ly * bp.W + a0];
                while (b0 < run.b && Mathf.Abs(L.top[run.ly * bp.W + b0 + 1] - h) < 1e-4f) b0++;
                int ka = run.ly * bp.W + a0, kb = run.ly * bp.W + b0;
                float inL = SideInset(c, s, ka, 0, inset), inR = SideInset(c, s, kb, 1, inset);
                float inU = 0f, inD = 0f;
                for (int x = a0; x <= b0; x++)
                {
                    inU = Mathf.Max(inU, SideInset(c, s, run.ly * bp.W + x, 2, inset));
                    inD = Mathf.Max(inD, SideInset(c, s, run.ly * bp.W + x, 3, inset));
                }
                Plate(c, a0 + inL, b0 + 1 - inR, run.ly + inU, run.ly + 1 - inD, th, paint);
                a0 = b0 + 1;
            }
        }
    }

    static int ColumnRuns(ShipBlueprint bp, int[] cells)
    {
        int n = 0;
        foreach (int k in cells)
        {
            int lx = k % bp.W, ly = k / bp.W;
            if (!(ly > 0 && System.Array.IndexOf(cells, (ly - 1) * bp.W + lx) >= 0)) n++;
        }
        return n;
    }

    /// Plinth by columns (constant lx, runs along ly), split where the deck height changes.
    static void PlinthCols(Ctx c, BlueprintSystem s, float th, int paint, float inset)
    {
        var bp = c.bp; var L = c.F.L;
        var has = new HashSet<int>(s.cells);
        foreach (int k0 in s.cells)
        {
            int lx = k0 % bp.W, ly0 = k0 / bp.W;
            if (ly0 > 0 && has.Contains((ly0 - 1) * bp.W + lx)) continue;      // not a column start
            int a0 = ly0;
            while (a0 < bp.H && has.Contains(a0 * bp.W + lx))
            {
                int b0 = a0;
                float h = L.top[a0 * bp.W + lx];
                while (b0 + 1 < bp.H && has.Contains((b0 + 1) * bp.W + lx) && Mathf.Abs(L.top[(b0 + 1) * bp.W + lx] - h) < 1e-4f) b0++;
                int ka = a0 * bp.W + lx, kb = b0 * bp.W + lx;
                float inU = SideInset(c, s, ka, 2, inset), inD = SideInset(c, s, kb, 3, inset);
                float inL = 0f, inR = 0f;
                for (int y = a0; y <= b0; y++)
                {
                    inL = Mathf.Max(inL, SideInset(c, s, y * bp.W + lx, 0, inset));
                    inR = Mathf.Max(inR, SideInset(c, s, y * bp.W + lx, 1, inset));
                }
                Plate(c, lx + inL, lx + 1 - inR, a0 + inU, b0 + 1 - inD, th, paint);
                a0 = b0 + 1;
            }
        }
    }

    static float DeckMin(ShipField F, float x0, float x1, float y0, float y1)
    {
        float best = float.MaxValue;
        for (int a = 0; a < 3; a++)
            for (int b = 0; b < 3; b++)
            {
                float x = a == 0 ? x0 : a == 1 ? (x0 + x1) * 0.5f : x1;
                float y = b == 0 ? y0 : b == 1 ? (y0 + y1) * 0.5f : y1;
                best = Mathf.Min(best, F.TopAt(x, y));
            }
        return best;
    }

    static float BarrelRoom(ShipBlueprint bp, int k, float fdeg)
    {
        int lx = k % bp.W, ly = k / bp.W;
        Vector3 dv = FacDir(fdeg);
        return CellFilled(bp, lx + Mathf.RoundToInt(dv.z), ly + Mathf.RoundToInt(dv.x)) ? 0.40f : 0.62f;
    }

    // ------------------------------------------------------------------ stage 3 entry
    public static void EmitModules(ShipBlueprint bp, ShipField F, CivShipStyle st, GenMesh m, ShipGenOut o, int lod, int detail, float[] sysTh)
    {
        int seg = detail < 3 && lod == 0 ? st.segments : Mathf.Max(5, st.segments / 2);
        var c = new Ctx
        {
            bp = bp, F = F, st = st, m = m, o = o, lod = lod, seg = seg, small = Mathf.Max(4, seg - 4),
            filler = detail < 2 && lod == 0, th = sysTh,
        };
        float maxThrust = 1f;
        foreach (var s in bp.systems) maxThrust = Mathf.Max(maxThrust, s.thrust);
        foreach (var s in bp.systems)
        {
            int pal = s.pal;
            if (lod == 2 && s.family != ModuleFamily.Thruster && s.family != ModuleFamily.Spinal && s.family != ModuleFamily.Frame) { Plain(c, s); continue; }
            switch (s.family)
            {
                case ModuleFamily.Thruster: Thrusters(c, s, maxThrust); break;
                case ModuleFamily.Gun:
                case ModuleFamily.Pd: Guns(c, s, pal); break;
                case ModuleFamily.Spinal: Spinal(c, s, pal); break;
                case ModuleFamily.Hangar: Hangars(c, s, pal); break;
                case ModuleFamily.Shield: Shields(c, s); break;
                case ModuleFamily.Armour: Armour(c, s); break;
                case ModuleFamily.Reactor: Reactors(c, s); break;
                case ModuleFamily.Sensor: Sensors(c, s); break;
                case ModuleFamily.Command: Command(c, s); break;
                case ModuleFamily.Bay: Bays(c, s); break;
                case ModuleFamily.Radiator: Radiators(c, s); break;
                case ModuleFamily.Special:
                    if (s.variant == ModuleVariant.WarpCore) WarpCores(c, s);
                    else Single(c, s, 0.06f, true);
                    break;
                case ModuleFamily.Generic: Single(c, s, 0.1f, false); break;
                default: break;     // Frame: bare hull, the deck itself
            }
        }
    }

    static void Plain(Ctx c, BlueprintSystem s)
    {
        bool acc = s.family == ModuleFamily.Gun || s.family == ModuleFamily.Pd || s.family == ModuleFamily.Hangar || s.family == ModuleFamily.Bay;
        Plinth(c, s, 0.1f, acc ? ACCENT : HULL);
        c.th[s.index] = 0.1f;
        if (s.family == ModuleFamily.Armour) return;
        TilePos(c.bp, s.primary, out int lx, out int ly, out float X, out float Z);
        float T = TopC(c, lx, ly) + 0.1f;
        float hgt = s.family == ModuleFamily.Command ? 0.5f : s.family == ModuleFamily.Shield ? 0.3f : s.family == ModuleFamily.Sensor ? 0.35f : 0.18f;
        GenPrim.Box(c.m, X0(X, T + hgt * 0.5f, Z), 0.6f, hgt, 0.6f, s.family != ModuleFamily.Shield ? HULL : P(MARK, s.pal));
        if (s.family == ModuleFamily.Gun || s.family == ModuleFamily.Pd)
        {
            Vector3 dv = FacDir(s.facing);
            GenPrim.Box(c.m, XR(X + dv.x * 0.3f, T + hgt * 0.7f, Z + dv.z * 0.3f, 0f, s.facing, 0f), 0.1f, 0.1f, 0.6f, HULL);
        }
    }

    // ------------------------------------------------------------------ families
    /// Engine blocks (v3): the block is the hull's tallest slab; each exposed tile gets a gunmetal bell
    /// centred on its wall (halfway between deck and keel) with a collar and a glowing throat, a marked
    /// ring at the lip (filler), and its exhaust anchor at the bell's exit. Mid: a plain cone + glow disc.
    static void Thrusters(Ctx c, BlueprintSystem s, float maxThrust)
    {
        var m = c.m; var bp = c.bp;
        const float th = 0.04f;
        c.th[s.index] = th;
        Plinth(c, s, th, ACCENT);
        var dirs = new int[4];
        foreach (int k in s.cells)
        {
            TilePos(bp, k, out int lx, out int ly, out float X, out float Z);
            float T = TopC(c, lx, ly), B = c.F.BotAt(lx + 0.5f, ly + 0.5f);
            int nd = OpenDirs(bp, k, dirs);
            if (nd == 0)
            {
                if (c.filler)
                    for (int q = -1; q <= 1; q++) GenPrim.Box(m, X0(X + q * 0.2f, T + th + 0.03f, Z), 0.07f, 0.06f, 0.6f, DARK);   // fuel lines
                continue;
            }
            float yaw = dirs[0];
            Vector3 dv = FacDir(yaw);
            float r = Mathf.Min(Mathf.Max(0.3f * Mathf.Sqrt(Mathf.Max(s.thrust, 0.5f) / 4f), 0.22f), 0.36f);
            r = Mathf.Max(0.08f, Mathf.Min(r, (T - B) * 0.5f - 0.05f));
            float yc = (T + B) * 0.5f, ln = r * 1.35f;
            Vector3 edge = V(X + dv.x * 0.5f, yc, Z + dv.z * 0.5f), rot = V(0f, yaw, 0f);
            Vector3 exit = edge + dv * (0.06f + ln);
            if (c.lod == 0)
            {
                GenPrim.Cyl(m, new Xf(edge, rot), r * 0.62f, r * 0.62f, 0.07f, c.seg, DARK, false, false);     // throat collar
                GenPrim.Bell(m, new Xf(edge + dv * 0.06f, rot), r * 0.55f, r, ln, c.seg, DARK, DARK, P(EMIS, RACE));
                if (c.filler) GenPrim.Torus(m, new Xf(exit, V(90f, yaw, 0f)), r, 0.025f, c.seg, 4, P(MARK, s.pal));
            }
            else
            {
                int sg = Mathf.Max(6, c.seg / 2);
                GenPrim.Cyl(m, new Xf(edge, rot), r * 0.6f, r, ln * 0.8f, sg, DARK, false, false);
                GenPrim.Disc(m, new Xf(edge + dv * 0.05f, rot), r * 0.62f, 0f, sg, P(EMIS, RACE), 1f);
            }
            if (dirs[0] == 180) c.o.Nozzle(exit, r, s.thrust / maxThrust);
        }
    }

    static void Guns(Ctx c, BlueprintSystem s, int pal)
    {
        var bp = c.bp;
        bool pd = s.family == ModuleFamily.Pd;
        float th;
        if (pd) th = 0.06f;
        else if (s.variant == ModuleVariant.Missile) th = 0.2f;
        else if (s.variant == ModuleVariant.Railgun || s.variant == ModuleVariant.Bombard) th = 0.15f;
        else if (s.variant == ModuleVariant.Torpedo) th = 0.1f;
        else th = 0.08f;
        c.th[s.index] = th;
        Plinth(c, s, th, ACCENT);
        int n = s.cells.Length;
        foreach (int k in s.cells)
        {
            TilePos(bp, k, out int lx, out int ly, out float X, out float Z);
            float T = TopC(c, lx, ly) + th;
            bool head = k == s.primary || bp.exterior[k];
            if (!head)
            {
                if (s.variant == ModuleVariant.Missile && !pd) MissileLids(c, X, T, Z, s.facing, pal);
                else if (c.filler) GenPrim.Box(c.m, X0(X, T + 0.02f, Z), 0.3f, 0.04f, 0.3f, P(MARK, pal));   // feed hatch
                continue;
            }
            Turret(c, s, pd, k, X, T, Z, s.facing, k == s.primary, n, pal);
        }
    }

    static void MissileLids(Ctx c, float X, float T, float Z, float fdeg, int pal)
    {
        if (c.lod != 0) return;
        Vector3 dv = FacDir(fdeg), side = FacDir(fdeg + 90f);
        for (int a = 0; a < 2; a++)
            for (int b = 0; b < 2; b++)
            {
                float sa = a == 0 ? -0.16f : 0.16f, sb = b == 0 ? -0.16f : 0.16f;
                GenPrim.Box(c.m, XR(X + side.x * sa + dv.x * sb, T + 0.012f, Z + side.z * sa + dv.z * sb, 0f, fdeg, 0f), 0.22f, 0.025f, 0.22f, HULL);
            }
        if (c.filler) GenPrim.Box(c.m, XR(X, T + 0.006f, Z, 0f, fdeg, 0f), 0.06f, 0.012f, 0.7f, P(MARK, pal));
    }

    /// Opens a turret's two moving parts (head = yaw about +Y at the plinth top, barrel = pitch at the
    /// trunnion height `yb`). Without parts (mid/lo, or the budget spent) both meshes are the merged one,
    /// so the code below emits exactly what it always did. See ShipParts.cs.
    static void TurretParts(Ctx c, BlueprintSystem s, float X, float T, float Z, float yb, Vector3 dv, bool kinetic, float slew,
                            out GenMesh head, out GenMesh barrel, out int barrelPart)
    {
        head = c.m; barrel = c.m; barrelPart = -1;
        if (c.lod != 0) return;
        int hp = c.o.BeginPart(ShipPartKind.TurretYaw, -1, V(X, T, Z), dv, s.group);
        if (hp < 0) return;
        int bpi = c.o.BeginPart(ShipPartKind.TurretPitch, hp, V(X, yb, Z), dv, s.group);
        c.o.parts[hp].slew = slew; c.o.parts[hp].kinetic = kinetic;
        head = c.o.MeshOf(hp, c.m);
        if (bpi >= 0) { c.o.parts[bpi].slew = slew; c.o.parts[bpi].kinetic = kinetic; barrel = c.o.MeshOf(bpi, c.m); barrelPart = bpi; }
        else barrel = head;
    }

    static void Turret(Ctx c, BlueprintSystem s, bool pd, int k, float X, float T, float Z, float fdeg, bool prim, int n, int pal)
    {
        var m = c.m; var bp = c.bp;
        int seg = c.seg, small = c.small;
        Vector3 dv = FacDir(fdeg), side = FacDir(fdeg + 90f);
        float room = BarrelRoom(bp, k, fdeg);
        float big = prim && n > 1 ? 1.15f : 1f;
        var v = s.variant;
        if (pd)
        {
            GenPrim.Cyl(m, XR(X, T - 0.02f, Z, -90f, 0f, 0f), 0.17f, 0.15f, 0.08f, small, ACCENT, false, true);
            float yp = T + 0.17f, lnp = Mathf.Min(room - 0.06f, 0.3f);
            TurretParts(c, s, X, T, Z, yp, dv, true, 300f, out GenMesh hdP, out GenMesh brP, out int partP);
            GenPrim.Sphere(hdP, X0(X, T + 0.15f, Z), 0.16f, small + 2, 5, HULL);
            if (c.filler) GenPrim.Torus(hdP, X0(X, T + 0.07f, Z), 0.15f, 0.025f, small + 2, 4, P(MARK, pal));
            int nb = c.lod == 0 ? 2 : 1;
            for (int q = 0; q < nb; q++)
            {
                float off = nb == 1 ? 0f : (q == 0 ? -0.045f : 0.045f);
                GenPrim.Cyl(brP, XR(X + side.x * off + dv.x * 0.08f, yp, Z + side.z * off + dv.z * 0.08f, 0f, fdeg, 0f), 0.024f, 0.02f, lnp, 4, HULL, false, true);
            }
            c.o.Gun(V(X + dv.x * (lnp + 0.08f), yp, Z + dv.z * (lnp + 0.08f)), dv, s.group, partP);
            return;
        }
        if (v == ModuleVariant.Railgun || v == ModuleVariant.Bombard)
        {
            float yr = T + 0.2f, tipR;
            TurretParts(c, s, X, T, Z, yr, dv, true, 40f, out GenMesh hdR, out GenMesh brR, out int partR);
            GenPrim.Box(hdR, XR(X, T + 0.08f, Z, 0f, fdeg, 0f), 0.52f * big, 0.16f, 0.6f * big, HULL);
            if (v == ModuleVariant.Railgun)
            {
                float lnr = room + 0.35f;
                for (int q = 0; q < 2; q++)
                {
                    float off = q == 0 ? -0.075f : 0.075f;
                    GenPrim.Box(brR, XR(X + side.x * off + dv.x * (lnr * 0.5f - 0.1f), yr, Z + side.z * off + dv.z * (lnr * 0.5f - 0.1f), 0f, fdeg, 0f), 0.055f, 0.09f, lnr, HULL);
                }
                GenPrim.Box(brR, XR(X + dv.x * (lnr * 0.5f - 0.1f), yr - 0.015f, Z + dv.z * (lnr * 0.5f - 0.1f), 0f, fdeg, 0f), 0.05f, 0.03f, lnr - 0.1f, P(EMIS, pal));
                if (c.filler) GenPrim.Box(hdR, XR(X, T + 0.165f, Z, 0f, fdeg, 0f), 0.3f, 0.02f, 0.12f, P(MARK, pal));
                tipR = lnr - 0.1f;
            }
            else
            {
                float lnb = Mathf.Min(room, 0.55f);
                GenPrim.Cyl(brR, XR(X, yr, Z, 0f, fdeg, 0f), 0.12f, 0.11f, lnb, seg, HULL);
                if (c.filler) GenPrim.Torus(brR, XR(X + dv.x * lnb * 0.6f, yr, Z + dv.z * lnb * 0.6f, 90f, fdeg, 0f), 0.125f, 0.025f, seg, 4, P(MARK, pal));
                tipR = lnb;
            }
            c.o.Gun(V(X + dv.x * tipR, yr, Z + dv.z * tipR), dv, s.group, partR);
            return;
        }
        if (v == ModuleVariant.Missile)
        {
            MissileLids(c, X, T, Z, fdeg, pal);
            if (c.lod == 0) GenPrim.Box(m, XR(X, T + 0.03f, Z, 0f, fdeg, 0f), 0.18f, 0.02f, 0.18f, P(EMIS, pal));
            c.o.Gun(V(X, T + 0.1f, Z), Xf.Norm(V(dv.x * 0.5f, 0.8f, dv.z * 0.5f)), s.group);
            return;
        }
        if (v == ModuleVariant.Torpedo)
        {
            var dirs = new int[4];
            int nd = OpenDirs(bp, k, dirs);
            float tyaw = fdeg;
            if (nd > 0)
            {
                bool facingOpen = false;
                for (int q = 0; q < nd; q++) if (Mathf.Abs(Mathf.DeltaAngle(dirs[q], fdeg)) < 1f) facingOpen = true;
                if (!facingOpen) tyaw = dirs[0];
            }
            Vector3 tv = FacDir(tyaw);
            float yc = Mathf.Max((T - 0.1f) * 0.4f, 0.18f);
            GenPrim.Cyl(m, XR(X + tv.x * 0.05f, yc, Z + tv.z * 0.05f, 0f, tyaw, 0f), 0.17f, 0.17f, 0.42f, seg, ACCENT, false, false);
            GenPrim.Cyl(m, XR(X + tv.x * 0.47f, yc, Z + tv.z * 0.47f, 0f, tyaw + 180f, 0f), 0.13f, 0.13f, 0.3f, seg, HULL, false, true);
            GenPrim.Disc(m, XR(X + tv.x * 0.2f, yc, Z + tv.z * 0.2f, 0f, tyaw, 0f), 0.13f, 0f, seg, P(EMIS, pal), 1f);
            if (c.filler) GenPrim.Torus(m, XR(X + tv.x * 0.46f, yc, Z + tv.z * 0.46f, 90f, tyaw, 0f), 0.18f, 0.03f, seg, 4, P(MARK, pal));
            c.o.Gun(V(X + tv.x * 0.55f, yc, Z + tv.z * 0.55f), tv, s.group);
            return;
        }
        // turreted: twin kinetic, laser, ion, xeno
        float rb = 0.3f * big;
        GenPrim.Cyl(m, XR(X, T - 0.02f, Z, -90f, 0f, 0f), rb, rb * 0.92f, 0.1f, seg, HULL, false, true);
        if (c.filler) GenPrim.Torus(m, X0(X, T + 0.08f, Z), rb * 0.9f, 0.025f, seg, 4, P(MARK, pal));
        float y = T + 0.16f, tip;
        bool energy = v == ModuleVariant.Laser || v == ModuleVariant.Xeno || v == ModuleVariant.Ion;
        TurretParts(c, s, X, T, Z, y, dv, !energy, energy ? 120f : 85f, out GenMesh hd, out GenMesh br, out int partT);
        if (v == ModuleVariant.Laser || v == ModuleVariant.Xeno)
        {
            GenPrim.Sphere(hd, new Xf(V(X, T + 0.06f, Z), Vector3.zero, V(1f, 0.75f, 1f)), rb * 0.78f, seg, 6, ACCENT, true);
            float lnl = Mathf.Min(room - 0.08f, 0.42f);
            GenPrim.Cyl(br, XR(X + dv.x * 0.05f, y, Z + dv.z * 0.05f, 0f, fdeg, 0f), 0.05f, 0.04f, lnl, small, HULL);
            GenPrim.Sphere(br, X0(X + dv.x * (lnl + 0.06f), y, Z + dv.z * (lnl + 0.06f)), 0.06f, small, 4, P(EMIS, pal));
            if (v == ModuleVariant.Xeno) GenPrim.Prism(hd, X0(X, T + 0.2f, Z), 0.09f, 0.2f, 4, P(EMIS, pal));
            tip = lnl + 0.1f;
        }
        else if (v == ModuleVariant.Ion)
        {
            GenPrim.Box(hd, XR(X, T + 0.09f, Z, 0f, fdeg, 0f), rb * 1.25f, 0.13f, rb * 1.35f, ACCENT);
            float lni = Mathf.Min(room - 0.04f, 0.5f);
            GenPrim.Cyl(br, XR(X + dv.x * 0.05f, y, Z + dv.z * 0.05f, 0f, fdeg, 0f), 0.065f, 0.06f, lni, small, HULL);
            if (c.lod == 0)
                for (int q = 0; q < 2; q++)
                {
                    float f = q == 0 ? 0.45f : 0.8f;
                    GenPrim.Torus(br, XR(X + dv.x * lni * f, y, Z + dv.z * lni * f, 90f, fdeg, 0f), 0.085f, 0.025f, small + 2, 4, P(EMIS, pal));
                }
            tip = lni + 0.05f;
        }
        else
        {
            GenPrim.Box(hd, XR(X, T + 0.09f, Z, 0f, fdeg, 0f), rb * 1.3f, 0.13f, rb * 1.4f, ACCENT);
            float lnk = Mathf.Min(room - 0.05f, 0.45f);
            int nb = c.lod == 0 ? 2 : 1;
            for (int q = 0; q < nb; q++)
            {
                float off = nb == 1 ? 0f : (q == 0 ? -0.08f : 0.08f);
                GenPrim.Cyl(br, XR(X + side.x * off + dv.x * 0.1f, y, Z + side.z * off + dv.z * 0.1f, 0f, fdeg, 0f), 0.04f, 0.035f, lnk, small, HULL);
            }
            tip = lnk + 0.1f;
        }
        c.o.Gun(V(X + dv.x * tip, y, Z + dv.z * tip), dv, s.group, partT);
    }

    static void Spinal(Ctx c, BlueprintSystem s, int pal)
    {
        var m = c.m;
        TilePos(c.bp, s.primary, out int lx, out int ly, out float X, out float Z);
        float T = TopC(c, lx, ly);
        const float th = 0.1f;
        c.th[s.index] = th;
        Plinth(c, s, th, ACCENT);
        float y = Mathf.Max(T * 0.5f, 0.25f);
        float r = s.variant != ModuleVariant.Cracker ? 0.2f : 0.27f;
        GenPrim.Box(m, X0(X, y, Z), 0.8f, r * 2.4f, 0.86f, ACCENT);
        GenPrim.Cyl(m, X0(X, y, Z), r, r * 0.85f, 1.9f, c.seg, HULL);
        if (c.lod == 0)
        {
            GenPrim.Torus(m, XR(X, y, Z + 0.9f, 90f, 0f, 0f), r * 1.2f, r * 0.32f, c.seg, c.small, ACCENT);
            GenPrim.Torus(m, XR(X, y, Z + 1.7f, 90f, 0f, 0f), r * 1.1f, r * 0.3f, c.seg, c.small, P(MARK, pal));
        }
        if (s.variant == ModuleVariant.Lance || s.variant == ModuleVariant.Cracker)
            GenPrim.Cyl(m, X0(X, y, Z + 1.85f), r * 0.6f, r * 0.35f, 0.3f, c.small, P(EMIS, pal));
        else
            GenPrim.Disc(m, X0(X, y, Z + 1.91f), r * 0.6f, 0f, c.small, P(EMIS, pal), 1f);
        c.o.Gun(V(X, y, Z + 2f), Vector3.forward, s.group);
    }

    static void Hangars(Ctx c, BlueprintSystem s, int pal)
    {
        var m = c.m; var bp = c.bp;
        const float th = 0.05f;
        c.th[s.index] = th;
        Plinth(c, s, th, ACCENT);
        var dirs = new int[4];
        foreach (int k in s.cells)
        {
            TilePos(bp, k, out int lx, out int ly, out float X, out float Z);
            float T = TopC(c, lx, ly), B = c.F.BotAt(lx + 0.5f, ly + 0.5f);
            if (c.filler) GenPrim.Box(m, X0(X, T + th + 0.015f, Z), 0.62f, 0.03f, 0.62f, HULL);
            int nd = OpenDirs(bp, k, dirs);
            if (nd == 0) continue;
            int yaw = dirs[0];
            for (int q = 0; q < nd; q++) if (dirs[q] == 90 || dirs[q] == 270) { yaw = dirs[q]; break; }
            Vector3 dv = FacDir(yaw);
            float yc = (T + B) * 0.5f, hh = Mathf.Max((T - B) * 0.62f, 0.2f);      // v3: centred on the wall
            GenPrim.Box(m, XR(X + dv.x * 0.47f, yc, Z + dv.z * 0.47f, 0f, yaw, 0f), 0.84f, hh + 0.08f, 0.1f, ACCENT);
            // The door plate slides up when craft launch (ShipParts: Door), so it is its own part at hi.
            int door = c.lod == 0 ? c.o.BeginPart(ShipPartKind.Door, -1, V(X + dv.x * 0.525f, yc, Z + dv.z * 0.525f), dv, s.group) : -1;
            if (door >= 0) c.o.parts[door].travel = hh * 0.85f;
            GenPrim.Box(c.o.MeshOf(door, m), XR(X + dv.x * 0.525f, yc, Z + dv.z * 0.525f, 0f, yaw, 0f), 0.66f, hh, 0.02f, HULL);
            GenPrim.Box(m, XR(X + dv.x * 0.535f, yc - hh * 0.3f, Z + dv.z * 0.535f, 0f, yaw, 0f), 0.6f, 0.06f, 0.02f, P(EMIS, pal));
            c.o.Gun(V(X + dv.x * 0.6f, yc, Z + dv.z * 0.6f), dv, s.group);
            if (c.lod == 0) { c.o.hangarP.Add(V(X + dv.x * 0.6f, yc, Z + dv.z * 0.6f)); c.o.hangarD.Add(dv); c.o.hangarGroup.Add(s.group); }
        }
    }

    static void Shields(Ctx c, BlueprintSystem s)
    {
        var m = c.m; var bp = c.bp;
        const float th = 0.06f;
        c.th[s.index] = th;
        Plinth(c, s, th, HULL);
        int bx0 = int.MaxValue, bx1 = int.MinValue, by0 = int.MaxValue, by1 = int.MinValue;
        foreach (int k in s.cells)
        {
            bx0 = Mathf.Min(bx0, k % bp.W); bx1 = Mathf.Max(bx1, k % bp.W + 1);
            by0 = Mathf.Min(by0, k / bp.W); by1 = Mathf.Max(by1, k / bp.W + 1);
        }
        int n = s.cells.Length;
        float fill = n / (float)((bx1 - bx0) * (by1 - by0));
        int sh = P(MARK, s.pal), shg = P(EMIS, s.pal);
        if (fill >= 0.6f)
        {
            float rz = (bx1 - bx0) * 0.44f, rx = (by1 - by0) * 0.44f;
            float hy = Mathf.Min(0.22f + 0.08f * Mathf.Sqrt(n), 0.75f);
            float cxl = (bx0 + bx1) * 0.5f, cyl = (by0 + by1) * 0.5f;
            float yb = DeckMin(c.F, bx0 + 0.1f, bx1 - 0.1f, by0 + 0.1f, by1 - 0.1f) + th - 0.02f;
            float X = cyl - bp.H * 0.5f, Z = cxl - bp.W * 0.5f;
            GenPrim.Sphere(m, new Xf(V(X, yb, Z), Vector3.zero, V(rx, hy, rz)), 1f, c.seg + 2, Mathf.Max(8, c.seg), sh, true);
            GenPrim.EllipseRing(m, V(X, yb + 0.02f, Z), rx * 1.03f, rz * 1.03f, 0.045f, c.seg + 6, 4, shg);
            if (c.lod == 0) GenPrim.Sphere(m, X0(X, yb + hy, Z), 0.06f, c.small, 4, shg);
            if (c.lod == 0) c.o.shieldP.Add(V(X, yb + hy, Z));
            return;
        }
        foreach (int k in s.cells)
        {
            TilePos(bp, k, out int lx, out int ly, out float X, out float Z);
            float T = TopC(c, lx, ly) + th;
            GenPrim.Sphere(m, new Xf(V(X, T - 0.03f, Z), Vector3.zero, V(1f, 0.7f, 1f)), 0.34f, c.seg, 6, sh, true);
            GenPrim.Torus(m, X0(X, T - 0.01f, Z), 0.35f, 0.04f, c.seg + 2, 4, shg);
            if (c.lod == 0 && c.o.shieldP.Count < 6) c.o.shieldP.Add(V(X, T + 0.2f, Z));
        }
    }

    static void Armour(Ctx c, BlueprintSystem s)
    {
        var m = c.m; var bp = c.bp;
        var v = s.variant;
        float th = 0.09f * c.st.armourLift;
        if (v == ModuleVariant.Monolith || v == ModuleVariant.Neutronium) th = 0.16f;
        c.th[s.index] = th;
        if (v == ModuleVariant.Spaced)
        {
            Plinth(c, s, 0.05f, HULL, 0.05f);
            Plinth(c, s, 0.15f, HULL, 0.1f);
            c.th[s.index] = 0.15f;
            return;
        }
        Plinth(c, s, th, HULL, 0.04f);
        if (!c.filler) return;
        foreach (int k in s.cells)
        {
            TilePos(bp, k, out int lx, out int ly, out float X, out float Z);
            float T = TopC(c, lx, ly) + th;
            if (v == ModuleVariant.Reactive)
            {
                for (int a = 0; a < 2; a++)
                    for (int b = 0; b < 2; b++)
                    {
                        float oa = a == 0 ? -0.22f : 0.22f, ob = b == 0 ? -0.22f : 0.22f;
                        GenPrim.Box(m, X0(X + oa, c.F.TopAt(lx + 0.5f + ob, ly + 0.5f + oa) + th + 0.03f, Z + ob), 0.16f, 0.06f, 0.16f, HULL);
                    }
            }
            else if (v == ModuleVariant.Crystal) GenPrim.Prism(m, X0(X, T - 0.05f, Z), 0.26f, 0.24f, 6, ACCENT);
            else if (v == ModuleVariant.Living) GenPrim.Sphere(m, new Xf(V(X, T - 0.04f, Z), Vector3.zero, V(1f, 0.4f, 1f)), 0.36f, 8, 6, HULL, true);
        }
    }

    static void Reactors(Ctx c, BlueprintSystem s)
    {
        var m = c.m; var bp = c.bp;
        const float th = 0.08f;
        c.th[s.index] = th;
        Plinth(c, s, th, HULL);
        int pw = s.pal;
        foreach (int k in s.cells)
        {
            TilePos(bp, k, out int lx, out int ly, out float X, out float Z);
            float T = TopC(c, lx, ly) + th;
            if (k == s.primary)
            {
                ReactorCore(c, X, T, Z, s.variant, pw);
                if (c.lod == 0 && c.o.reactorP.Count < 6) c.o.reactorP.Add(V(X, T + 0.14f, Z));
            }
            else
            {
                GenPrim.Cyl(m, XR(X, T - 0.02f, Z, -90f, 0f, 0f), 0.2f, 0.18f, 0.08f, c.seg, ACCENT, false, true);
                GenPrim.Cyl(m, XR(X, T + 0.05f, Z, -90f, 0f, 0f), 0.11f, 0.1f, 0.06f, c.small, P(EMIS, pw), false, true);
            }
        }
        if (c.lod != 0) return;
        foreach (var r in RunsOf(bp, s.cells))       // glowing bus bars between the cores of one bank
        {
            if (r.b <= r.a) continue;
            float X = r.ly + 0.5f - bp.H * 0.5f;
            float T = c.F.TopAt((r.a + r.b + 1) * 0.5f, r.ly + 0.5f) + th;
            GenPrim.Box(m, X0(X, T + 0.015f, (r.a + r.b + 1) * 0.5f - bp.W * 0.5f), 0.06f, 0.03f, r.b - r.a, P(EMIS, pw));
        }
    }

    static void ReactorCore(Ctx c, float X, float T, float Z, ModuleVariant v, int pw)
    {
        var m = c.m;
        int seg = c.seg, small = c.small;
        if (v == ModuleVariant.Fusion)
        {
            GenPrim.Cyl(m, XR(X, T - 0.02f, Z, -90f, 0f, 0f), 0.36f, 0.32f, 0.1f, seg, ACCENT, false, true);
            GenPrim.Torus(m, X0(X, T + 0.12f, Z), 0.25f, 0.075f, seg + 2, small, P(EMIS, pw));
            GenPrim.Sphere(m, X0(X, T + 0.1f, Z), 0.1f, small, 5, P(EMIS, pw));
        }
        else if (v == ModuleVariant.Antimatter)
        {
            GenPrim.Box(m, X0(X, T + 0.03f, Z), 0.72f, 0.1f, 0.42f, ACCENT);
            GenPrim.Sphere(m, X0(X - 0.18f, T + 0.19f, Z), 0.14f, seg, 6, P(EMIS, pw));
            GenPrim.Sphere(m, X0(X + 0.18f, T + 0.19f, Z), 0.14f, seg, 6, P(EMIS, pw));
            GenPrim.Box(m, X0(X, T + 0.19f, Z), 0.07f, 0.3f, 0.34f, P(MARK, pw));
        }
        else if (v == ModuleVariant.Zpe)
        {
            GenPrim.Sphere(m, X0(X, T + 0.22f, Z), 0.17f, seg, 6, P(EMIS, pw));
            GenPrim.Torus(m, XR(X, T + 0.22f, Z, 90f, 0f, 0f), 0.26f, 0.04f, seg + 2, small, ACCENT);
            GenPrim.Torus(m, XR(X, T + 0.22f, Z, 0f, 0f, 90f), 0.26f, 0.04f, seg + 2, small, ACCENT);
            GenPrim.Cyl(m, XR(X, T - 0.02f, Z, -90f, 0f, 0f), 0.24f, 0.2f, 0.08f, seg, P(MARK, pw), false, true);
        }
        else
        {
            GenPrim.Cyl(m, XR(X, T - 0.02f, Z, -90f, 0f, 0f), 0.32f, 0.29f, 0.14f, seg, ACCENT, false, true);
            GenPrim.Cyl(m, XR(X, T + 0.1f, Z, -90f, 0f, 0f), 0.18f, 0.16f, 0.1f, seg, P(EMIS, pw), false, true);
            if (c.lod == 0) GenPrim.Torus(m, X0(X, T + 0.12f, Z), 0.24f, 0.03f, seg, 4, P(MARK, pw));
        }
    }

    static void Sensors(Ctx c, BlueprintSystem s)
    {
        var m = c.m; var bp = c.bp;
        const float th = 0.05f;
        c.th[s.index] = th;
        Plinth(c, s, th, HULL);
        int se = s.pal;
        foreach (int k in s.cells)
        {
            TilePos(bp, k, out int lx, out int ly, out float X, out float Z);
            float T = TopC(c, lx, ly) + th;
            if (s.variant == ModuleVariant.Scope) { Scope(c, s, k, ly, X, T, Z); continue; }
            if (k == s.primary)
            {
                if (s.variant == ModuleVariant.DeepDish)
                {
                    GenPrim.Cyl(m, XR(X, T, Z, -90f, 0f, 0f), 0.1f, 0.07f, 0.3f, c.small, HULL, false, true);
                    // The dish turns slowly (ShipParts: Dish) — its own part at hi.
                    var dm = c.o.MeshOf(c.lod == 0 ? c.o.BeginPart(ShipPartKind.Dish, -1, V(X, T + 0.3f, Z), Vector3.forward, s.group) : -1, m);
                    GenPrim.Cyl(dm, XR(X, T + 0.3f, Z, -60f, 30f, 0f), 0.04f, 0.42f, 0.14f, c.seg, ACCENT, true, true);
                    GenPrim.Sphere(dm, X0(X, T + 0.36f, Z), 0.06f, c.small, 4, P(EMIS, se));
                }
                else if (s.variant == ModuleVariant.Targeting)
                {
                    GenPrim.Sphere(m, new Xf(V(X, T - 0.02f, Z), Vector3.zero, V(1f, 0.6f, 1f)), 0.3f, c.seg, 6, P(MARK, se), true);
                    GenPrim.Sphere(m, X0(X, T + 0.15f, Z + 0.12f), 0.05f, c.small, 4, P(EMIS, se));
                }
                else
                {
                    GenPrim.Cyl(m, XR(X, T, Z, -90f, 0f, 0f), 0.05f, 0.03f, 0.55f, c.small, HULL, false, true);
                    var mm = c.o.MeshOf(c.lod == 0 ? c.o.BeginPart(ShipPartKind.Dish, -1, V(X, T + 0.45f, Z), Vector3.forward, s.group) : -1, m);
                    GenPrim.Cyl(mm, XR(X, T + 0.45f, Z, -45f, 0f, 0f), 0.02f, 0.22f, 0.08f, c.seg, ACCENT, true, true);
                    GenPrim.Sphere(m, X0(X, T + 0.58f, Z), 0.04f, c.small, 4, P(EMIS, se));
                    GenPrim.Box(m, X0(X, T + 0.03f, Z), 0.34f, 0.06f, 0.34f, P(MARK, se));
                }
            }
            else if (c.filler)
            {
                GenPrim.Cyl(m, XR(X, T, Z, -90f, 0f, 0f), 0.03f, 0.02f, 0.35f, c.small, HULL, false, true);
                GenPrim.Sphere(m, X0(X, T + 0.36f, Z), 0.03f, 4, 4, P(MARK, se));
            }
        }
    }

    /// Survey Scopes: a receiver dish with a feed horn on the primary, survey telescopes (tube, cradle and
    /// lens glint) on the other tiles. Distinct from the mast (thin pole) and the deep array (big flat dish).
    static void Scope(Ctx c, BlueprintSystem s, int k, int ly, float X, float T, float Z)
    {
        var m = c.m;
        int se = s.pal;
        if (k == s.primary)
        {
            GenPrim.Cyl(m, XR(X, T, Z, -90f, 0f, 0f), 0.1f, 0.07f, 0.2f, c.small, HULL, false, true);
            var dx = XR(X, T + 0.22f, Z - 0.04f, -50f, 0f, 0f);
            var sm = c.o.MeshOf(c.lod == 0 ? c.o.BeginPart(ShipPartKind.Dish, -1, V(X, T + 0.22f, Z), Vector3.forward, s.group) : -1, m);
            GenPrim.Cyl(sm, dx, 0.05f, 0.36f, 0.15f, c.seg + 2, ACCENT, true, false);
            GenPrim.Torus(sm, new Xf(dx.P(V(0f, 0f, 0.15f)), V(40f, 0f, 0f)), 0.36f, 0.02f, c.seg + 2, 3, P(MARK, se));
            GenPrim.Cyl(sm, dx, 0.016f, 0.016f, 0.34f, 4, HULL, false, false);
            GenPrim.Sphere(sm, new Xf(dx.P(V(0f, 0f, 0.36f))), 0.045f, c.small, 4, P(EMIS, se));
            return;
        }
        float yaw = ly % 2 == 0 ? 0f : 20f;
        GenPrim.Box(m, X0(X, T + 0.07f, Z), 0.34f, 0.14f, 0.3f, ACCENT);
        var tx = XR(X, T + 0.18f, Z - 0.22f, -28f, yaw, 0f);
        GenPrim.Cyl(m, tx, 0.11f, 0.1f, 0.5f, c.seg, HULL, true, false);
        if (c.filler) GenPrim.Torus(m, new Xf(tx.P(V(0f, 0f, 0.2f)), V(62f, yaw, 0f)), 0.115f, 0.02f, c.seg, 3, P(MARK, se));
        GenPrim.Disc(m, new Xf(tx.P(V(0f, 0f, 0.47f)), V(-28f, yaw, 0f)), 0.085f, 0f, c.seg, P(EMIS, se), 1f);
    }

    static void Command(Ctx c, BlueprintSystem s)
    {
        var m = c.m;
        const float th = 0.16f;
        c.th[s.index] = th;
        Plinth(c, s, th, HULL);
        TilePos(c.bp, s.primary, out int lx, out int ly, out float X, out float Z);
        float T = TopC(c, lx, ly) + th;
        int cm = s.pal;
        if (s.variant == ModuleVariant.Net)
        {
            GenPrim.Box(m, X0(X, T + 0.08f, Z), 0.6f, 0.16f, 0.6f, ACCENT);
            for (int a = 0; a < 3; a++)
                GenPrim.Cyl(m, XR(X - 0.2f + a * 0.2f, T + 0.15f, Z, -90f, 0f, 0f), 0.025f, 0.015f, 0.45f + a * 0.1f, c.small, HULL, false, true);
            GenPrim.Sphere(m, X0(X, T + 0.2f, Z), 0.08f, c.small, 4, P(EMIS, cm));
            return;
        }
        GenPrim.Box(m, X0(X, T + 0.13f, Z - 0.05f), 0.8f, 0.26f, 0.82f, HULL);
        GenPrim.Box(m, X0(X, T + 0.36f, Z - 0.12f), 0.6f, 0.22f, 0.54f, ACCENT);
        GenPrim.Box(m, X0(X, T + 0.55f, Z - 0.16f), 0.4f, 0.16f, 0.34f, HULL);
        GenPrim.Box(m, X0(X, T + 0.37f, Z + 0.155f), 0.52f, 0.07f, 0.03f, P(EMIS, RACE));
        GenPrim.Box(m, X0(X, T + 0.56f, Z + 0.015f), 0.34f, 0.05f, 0.03f, P(EMIS, RACE));
        GenPrim.Box(m, X0(X, T + 0.255f, Z - 0.05f), 0.82f, 0.03f, 0.84f, P(MARK, cm));
        if (c.lod == 0) GenPrim.Cyl(m, XR(X + 0.1f, T + 0.63f, Z - 0.2f, -90f, 0f, 0f), 0.025f, 0.012f, 0.4f, 4, HULL, false, true);
    }

    static void Bays(Ctx c, BlueprintSystem s)
    {
        var m = c.m; var bp = c.bp;
        const float th = 0.05f;
        c.th[s.index] = th;
        Plinth(c, s, th, ACCENT);
        int by = s.pal;
        var v = s.variant;
        if (v == ModuleVariant.Cargo)
        {
            foreach (var r in RunsOf(bp, s.cells))
            {
                float X = r.ly + 0.5f - bp.H * 0.5f;
                float T = DeckMin(c.F, r.a + 0.1f, r.b + 0.9f, r.ly + 0.2f, r.ly + 0.8f) + th;
                float z0 = r.a - bp.W * 0.5f + 0.08f;
                GenPrim.Cyl(m, X0(X, T + 0.24f, z0), 0.27f, 0.27f, r.b - r.a + 1 - 0.16f, c.seg, ACCENT, true, true);
                if (!c.filler) continue;
                for (int x = r.a; x <= r.b + 1; x++)
                {
                    float zc = Mathf.Min(Mathf.Max(x - bp.W * 0.5f, z0 + 0.05f), r.b + 1 - bp.W * 0.5f - 0.13f);
                    GenPrim.Torus(m, XR(X, T + 0.24f, zc, 90f, 0f, 0f), 0.275f, 0.03f, c.seg, 4, P(MARK, by));
                }
            }
            return;
        }
        if (v == ModuleVariant.Construction)
        {
            const float h = 0.45f;
            foreach (var r in RunsOf(bp, s.cells))
            {
                float X = r.ly + 0.5f - bp.H * 0.5f;
                for (int e = 0; e < 2; e++)
                {
                    float x = e == 0 ? r.a + 0.15f : r.b + 0.85f;
                    for (int q = 0; q < 2; q++)
                    {
                        float off = q == 0 ? -0.32f : 0.32f;
                        float Tp = c.F.TopAt(x, r.ly + 0.5f + off) + th;
                        GenPrim.Box(m, X0(X + off, Tp + h * 0.5f, x - bp.W * 0.5f), 0.07f, h, 0.07f, ACCENT);
                    }
                }
                float T = c.F.TopAt((r.a + r.b + 1) * 0.5f, r.ly + 0.5f) + th;
                float zm = (r.a + r.b + 1) * 0.5f - bp.W * 0.5f;
                GenPrim.Box(m, X0(X - 0.32f, T + h, zm), 0.07f, 0.07f, r.b - r.a + 0.75f, ACCENT);
                GenPrim.Box(m, X0(X + 0.32f, T + h, zm), 0.07f, 0.07f, r.b - r.a + 0.75f, ACCENT);
                GenPrim.Box(m, X0(X, T + h - 0.06f, zm), 0.08f, 0.05f, r.b - r.a + 0.6f, P(EMIS, by));
            }
            return;
        }
        foreach (int k in s.cells)
        {
            TilePos(bp, k, out int lx, out int ly, out float X, out float Z);
            float T = TopC(c, lx, ly) + th;
            bool prim = k == s.primary;
            if (v == ModuleVariant.Mining)
            {
                GenPrim.Box(m, X0(X, T + 0.08f, Z), 0.7f, 0.16f, 0.7f, HULL);
                if (prim)
                {
                    GenPrim.Box(m, XR(X, T + 0.3f, Z + 0.12f, -35f, 0f, 0f), 0.12f, 0.12f, 0.6f, HULL);
                    GenPrim.Cyl(m, X0(X, T + 0.46f, Z + 0.38f), 0.1f, 0f, 0.2f, c.small, P(EMIS, by), true, false);
                }
                else if (c.filler) GenPrim.Box(m, X0(X, T + 0.17f, Z), 0.4f, 0.02f, 0.4f, P(MARK, by));
            }
            else if (v == ModuleVariant.Lab)
            {
                GenPrim.Sphere(m, X0(X, T - 0.02f, Z), 0.32f, c.seg, 6, HULL, true);
                if (c.filler) GenPrim.Torus(m, X0(X, T + 0.02f, Z), 0.32f, 0.025f, c.seg, 4, P(MARK, by));
                if (prim) GenPrim.Cyl(m, XR(X + 0.1f, T + 0.25f, Z, -90f, 0f, 0f), 0.02f, 0.01f, 0.35f, 4, HULL, false, true);
                GenPrim.Sphere(m, X0(X, T + 0.3f, Z), 0.05f, c.small, 4, P(EMIS, by));
            }
            else if (v == ModuleVariant.Factory)
            {
                GenPrim.Box(m, X0(X - 0.08f, T + 0.12f, Z), 0.6f, 0.24f, 0.75f, HULL);
                GenPrim.Cyl(m, XR(X + 0.26f, T, Z - 0.2f, -90f, 0f, 0f), 0.09f, 0.08f, 0.42f, c.small, HULL, false, true);
                GenPrim.Disc(m, XR(X + 0.26f, T + 0.425f, Z - 0.2f, -90f, 0f, 0f), 0.07f, 0f, c.small, P(EMIS, by), 1f);
            }
            else if (v == ModuleVariant.Magazine)
            {
                GenPrim.Box(m, X0(X, T + 0.03f, Z), 0.76f, 0.06f, 0.76f, HULL);
                GenPrim.Box(m, X0(X, T + 0.065f, Z), 0.7f, 0.012f, 0.1f, P(MARK, by));
            }
            else
            {
                GenPrim.Box(m, X0(X, T + 0.1f, Z), 0.72f, 0.2f, 0.72f, HULL);
                if (c.filler) GenPrim.Box(m, X0(X, T + 0.205f, Z), 0.5f, 0.012f, 0.08f, P(MARK, by));
            }
        }
    }

    static void Radiators(Ctx c, BlueprintSystem s)
    {
        var m = c.m; var bp = c.bp;
        const float th = 0.05f;
        c.th[s.index] = th;
        Plinth(c, s, th, HULL);
        var dirs = new int[4];
        foreach (int k in s.cells)
        {
            TilePos(bp, k, out int lx, out int ly, out float X, out float Z);
            float T = TopC(c, lx, ly) + th;
            int nd = OpenDirs(bp, k, dirs);
            float yaw = nd > 0 ? dirs[0] : 90f;
            Vector3 side = FacDir(yaw + 90f), dv = FacDir(yaw);
            for (int q = -1; q <= 1; q++)
                GenPrim.Box(m, XR(X + side.x * q * 0.28f + dv.x * 0.2f, T + 0.18f, Z + side.z * q * 0.28f + dv.z * 0.2f, 0f, yaw, 0f), 0.05f, 0.36f, 0.7f, P(EMIS, s.pal));
        }
    }

    /// FTL Drive: a warp core — a glowing blue core column wound with coils and a bright field ring on the
    /// primary; the drive's other tiles carry coil stacks on a bus. Unlike a reactor (flat housing, round core,
    /// power-yellow) and the cloak (a crystal lens), it is tall, ringed and blue (ShipBlockPalette.Warp).
    static void WarpCores(Ctx c, BlueprintSystem s)
    {
        var m = c.m; var bp = c.bp;
        const float th = 0.07f;
        c.th[s.index] = th;
        Plinth(c, s, th, HULL);
        int glow = P(EMIS, ShipBlockPalette.Warp), mark = P(MARK, s.pal);
        foreach (int k in s.cells)
        {
            TilePos(bp, k, out int lx, out int ly, out float X, out float Z);
            float T = TopC(c, lx, ly) + th;
            if (k == s.primary)
            {
                GenPrim.Cyl(m, XR(X, T - 0.02f, Z, -90f, 0f, 0f), 0.3f, 0.26f, 0.1f, c.seg, ACCENT, false, true);
                GenPrim.Cyl(m, XR(X, T + 0.06f, Z, -90f, 0f, 0f), 0.1f, 0.1f, 0.62f, c.seg, glow, false, true);
                int coils = c.lod == 0 ? 3 : 2;
                for (int q = 0; q < coils; q++)
                    GenPrim.Torus(m, X0(X, T + 0.18f + q * 0.17f, Z), 0.17f, 0.045f, c.seg + 2, c.small, q == 1 ? mark : ACCENT);
                GenPrim.Torus(m, X0(X, T + 0.7f, Z), 0.26f, 0.03f, c.seg + 4, 4, glow);
                if (c.lod == 0)
                    for (int q = 0; q < 3; q++)
                    {
                        float a = q * 120f * Mathf.Deg2Rad;
                        GenPrim.Box(m, X0(X + Mathf.Sin(a) * 0.24f, T + 0.36f, Z + Mathf.Cos(a) * 0.24f), 0.035f, 0.68f, 0.035f, HULL);
                    }
            }
            else
            {
                GenPrim.Box(m, X0(X, T + 0.05f, Z), 0.5f, 0.1f, 0.5f, ACCENT);
                GenPrim.Cyl(m, X0(X, T + 0.1f, Z - 0.3f), 0.07f, 0.07f, 0.6f, c.small, glow, true, true);
                for (int q = 0; q < 3; q++)
                    GenPrim.Torus(m, XR(X, T + 0.1f, Z - 0.2f + q * 0.2f, 90f, 0f, 0f), 0.12f, 0.035f, c.seg, 4, q == 1 ? mark : ACCENT);
            }
        }
    }

    static void Single(Ctx c, BlueprintSystem s, float th, bool special)
    {
        var m = c.m;
        c.th[s.index] = th;
        Plinth(c, s, th, HULL);
        TilePos(c.bp, s.primary, out int lx, out int ly, out float X, out float Z);
        float T = TopC(c, lx, ly) + th;
        if (special)
        {
            GenPrim.Prism(m, X0(X, T, Z), 0.22f, 0.35f, 5, P(MARK, s.pal));
            GenPrim.Sphere(m, X0(X, T + 0.1f, Z), 0.08f, c.small, 4, P(EMIS, s.pal));
        }
        else GenPrim.Box(m, X0(X, T + 0.06f, Z), 0.5f, 0.12f, 0.5f, P(MARK, s.pal));
    }

    // ------------------------------------------------------------------ links between systems
    static bool Consumer(ModuleFamily f) =>
        f == ModuleFamily.Gun || f == ModuleFamily.Pd || f == ModuleFamily.Spinal || f == ModuleFamily.Hangar || f == ModuleFamily.Shield
        || f == ModuleFamily.Thruster || f == ModuleFamily.Sensor || f == ModuleFamily.Command || f == ModuleFamily.Bay || f == ModuleFamily.Special;

    /// Conduits where a reactor bank touches a system it feeds: one short pipe across the shared edge per pair.
    public static void PowerLinks(ShipBlueprint bp, ShipField F, GenMesh m, float[] sysTh, int lod)
    {
        var done = new HashSet<long>();
        int W = bp.W, H = bp.H;
        for (int k = 0; k < W * H; k++)
        {
            int si = bp.system[k];
            if (si < 0) continue;
            int lx = k % W, ly = k / W;
            for (int dir = 0; dir < 2; dir++)
            {
                int dx = dir == 0 ? 1 : 0, dy = 1 - dx;
                int sj = CellSys(bp, lx + dx, ly + dy);
                if (sj < 0 || sj == si) continue;
                var A = bp.systems[si]; var B = bp.systems[sj];
                bool link = (A.family == ModuleFamily.Reactor && Consumer(B.family)) || (B.family == ModuleFamily.Reactor && Consumer(A.family));
                if (!link) continue;
                int pw = A.family == ModuleFamily.Reactor ? A.pal : B.pal;
                long key = (long)Mathf.Min(si, sj) * 100000L + Mathf.Max(si, sj);
                if (!done.Add(key)) continue;
                float ex = lx + 0.5f + dx * 0.5f, ey = ly + 0.5f + dy * 0.5f;
                float y = F.TopAt(ex, ey) + Mathf.Max(sysTh[si], sysTh[sj]) + 0.01f;
                float X = ey - H * 0.5f, Z = ex - W * 0.5f;
                float yaw = dx != 0 ? 0f : 90f;
                GenPrim.Box(m, XR(X, y, Z, 0f, yaw, 0f), 0.14f, 0.07f, 0.34f, P(MARK, pw));
                if (lod == 0) GenPrim.Box(m, XR(X, y + 0.036f, Z, 0f, yaw, 0f), 0.05f, 0.01f, 0.3f, P(EMIS, pw));
            }
        }
    }

    /// 4-connected pieces of filled cells.
    public static List<List<int>> Pieces(ShipBlueprint bp)
    {
        int W = bp.W, H = bp.H;
        var seen = new bool[W * H];
        var outList = new List<List<int>>();
        var stack = new Stack<int>();
        for (int k0 = 0; k0 < W * H; k0++)
        {
            if (!bp.filled[k0] || seen[k0]) continue;
            var piece = new List<int>();
            seen[k0] = true; stack.Push(k0);
            while (stack.Count > 0)
            {
                int k = stack.Pop();
                piece.Add(k);
                int lx = k % W, ly = k / W;
                for (int d = 0; d < 4; d++)
                {
                    int nx = lx + (d == 0 ? 1 : d == 1 ? -1 : 0), ny = ly + (d == 2 ? 1 : d == 3 ? -1 : 0);
                    if (nx < 0 || nx >= W || ny < 0 || ny >= H) continue;
                    int kk = ny * W + nx;
                    if (bp.filled[kk] && !seen[kk]) { seen[kk] = true; stack.Push(kk); }
                }
            }
            outList.Add(piece);
        }
        return outList;
    }

    /// Islands are pods on struts: each joins the growing main body at its nearest tile, biggest piece first.
    public static void Struts(ShipBlueprint bp, ShipField F, GenMesh m, int lod)
    {
        var ps = Pieces(bp);
        if (ps.Count < 2) return;
        ps.Sort((p1, p2) => p2.Count.CompareTo(p1.Count));
        var joined = new List<int>(ps[0]);
        for (int pi = 1; pi < ps.Count; pi++)
        {
            int bestD = int.MaxValue, ba = -1, bb = -1;
            foreach (int a in ps[pi])
            {
                int ax = a % bp.W, ay = a / bp.W;
                foreach (int b in joined)
                {
                    int ddx = ax - b % bp.W, ddy = ay - b / bp.W;
                    int dd = ddx * ddx + ddy * ddy;
                    if (dd < bestD) { bestD = dd; ba = a; bb = b; }
                }
            }
            TilePos(bp, ba, out int lxa, out int lya, out float Xa, out float Za);
            TilePos(bp, bb, out int lxb, out int lyb, out float Xb, out float Zb);
            float ya = F.TopAt(lxa + 0.5f, lya + 0.5f) * 0.25f, yb = F.TopAt(lxb + 0.5f, lyb + 0.5f) * 0.25f;
            float dist = Mathf.Sqrt((Xa - Xb) * (Xa - Xb) + (Za - Zb) * (Za - Zb));
            float r = dist < 4f ? 0.11f : 0.15f;
            int segs = lod == 0 ? 6 : 4;
            GenPrim.Strut(m, V(Xa, ya, Za), V(Xb, yb, Zb), r, segs, HULL);
            if (dist > 2.5f)      // a long boom gets a twin, so it reads as a truss rather than a wire
            {
                float nxv = -(Za - Zb) / dist * 0.22f, nzv = (Xa - Xb) / dist * 0.22f;
                GenPrim.Strut(m, V(Xa + nxv, ya - 0.12f, Za + nzv), V(Xb + nxv, yb - 0.12f, Zb + nzv), r * 0.6f, segs, ACCENT);
            }
            joined.AddRange(ps[pi]);
        }
    }

    // ------------------------------------------------------------------ stage 5: civ decoration
    static bool Low(ShipBlueprint bp, int k) => bp.filled[k] && (bp.family[k] == ModuleFamily.Frame || bp.family[k] == ModuleFamily.Armour);

    static void DeckHouse(ShipField F, ShipBlueprint bp, GenMesh m, int civ, float cx, float cy, GenRng rng)
    {
        float X = cy - bp.H * 0.5f, Z = cx - bp.W * 0.5f;
        float T = DeckMin(F, cx - 0.8f, cx + 0.8f, cy - 0.8f, cy + 0.8f);
        if (civ == 0)
        {
            float w = rng.Range(1f, 1.5f), l = rng.Range(1f, 1.6f), h = rng.Range(0.22f, 0.4f);
            GenPrim.Box(m, X0(X, T + h * 0.5f, Z), w, h, l, HULL);
            GenPrim.Box(m, X0(X, T + h + 0.04f, Z - l * 0.15f), w * 0.6f, 0.08f, l * 0.45f, HULL);
            GenPrim.Box(m, X0(X, T + h * 0.7f, Z + l * 0.5f + 0.005f), w * 0.7f, 0.04f, 0.02f, P(EMIS, RACE));
        }
        else if (civ == 1)
        {
            GenPrim.Sphere(m, new Xf(V(X, T - 0.05f, Z), Vector3.zero, V(0.75f, 0.42f, 0.95f)), 1f, 12, 8, HULL, true);
            GenPrim.Sphere(m, X0(X, T + 0.34f, Z + 0.35f), 0.09f, 6, 4, P(EMIS, RACE));
        }
        else if (civ == 2)
        {
            GenPrim.Box(m, XR(X, T + 0.15f, Z, 0f, rng.Range(-10f, 10f), 0f), 1.3f, 0.3f, 1.3f, HULL);
            GenPrim.Box(m, XR(X + 0.1f, T + 0.4f, Z - 0.1f, 0f, rng.Range(-15f, 15f), 0f), 0.8f, 0.25f, 0.8f, HULL);
            GenPrim.Box(m, XR(X, T + 0.31f, Z, 0f, 45f, 0f), 0.05f, 0.03f, 1.5f, P(EMIS, RACE));
        }
        else if (civ == 3)
        {
            GenPrim.Prism(m, X0(X, T - 0.05f, Z), 0.3f, rng.Range(0.7f, 1.1f), 6, ACCENT);
            for (int a = 0; a < 3; a++)
            {
                float ang = (a * 120f + rng.Range(0f, 40f)) * Mathf.Deg2Rad;
                GenPrim.Prism(m, X0(X + Mathf.Sin(ang) * 0.4f, T - 0.05f, Z + Mathf.Cos(ang) * 0.4f), 0.16f, rng.Range(0.35f, 0.6f), 4, a != 0 ? HULL : P(EMIS, RACE));
            }
        }
        else
        {
            GenPrim.Sphere(m, new Xf(V(X, T - 0.05f, Z), Vector3.zero, V(0.6f, 0.5f, 0.8f)), 1f, 10, 8, ACCENT, true);
            for (int a = 0; a < 4; a++)
            {
                float angD = a * 90f + 45f, ang = angD * Mathf.Deg2Rad;
                GenPrim.Sphere(m, new Xf(V(X + Mathf.Sin(ang) * 0.55f, T - 0.04f, Z + Mathf.Cos(ang) * 0.55f), V(0f, angD, 0f), V(0.25f, 0.18f, 0.5f)), 1f, 8, 5, HULL, true);
            }
        }
    }

    public static void Decorate(ShipBlueprint bp, ShipField F, CivShipStyle st, GenMesh m)
    {
        int civ = st.decoration;
        float dens = st.greebleDensity;
        int W = bp.W, H = bp.H;
        var L = F.L;
        var used = new bool[W * H];
        // 2×2 bare interior blocks on one deck level: one bigger structure
        for (int ly = 0; ly < H - 1; ly++)
            for (int lx = 0; lx < W - 1; lx++)
            {
                int k00 = ly * W + lx, k01 = k00 + 1, k10 = k00 + W, k11 = k10 + 1;
                if (!Bare(bp, used, k00) || !Bare(bp, used, k01) || !Bare(bp, used, k10) || !Bare(bp, used, k11)) continue;
                if (bp.exterior[k00] || bp.exterior[k01] || bp.exterior[k10] || bp.exterior[k11]) continue;
                float h = L.top[k00];
                if (Mathf.Abs(L.top[k01] - h) > 1e-4f || Mathf.Abs(L.top[k10] - h) > 1e-4f || Mathf.Abs(L.top[k11] - h) > 1e-4f) continue;
                int ry = !bp.mirrored || ly + 1 <= (H - 1) * 0.5f ? ly : H - 2 - ly;
                var rng = bp.CellRng(lx, ry, 9);
                if (rng.F() > dens * 0.55f) continue;
                used[k00] = used[k01] = used[k10] = used[k11] = true;
                DeckHouse(F, bp, m, civ, lx + 1f, ly + 1f, rng);
            }
        var dirs = new int[4];
        for (int k = 0; k < W * H; k++)
        {
            if (!bp.filled[k] || used[k]) continue;
            TilePos(bp, k, out int lx, out int ly, out float X, out float Z);
            var fam = bp.family[k];
            bool rim = bp.exterior[k] && (fam == ModuleFamily.Frame || fam == ModuleFamily.Armour);
            if (rim && (civ == 2 || civ == 3))
            {
                // Pyrothian heat spikes / Cryithn shards, from the middle of the straight wall
                var rng = bp.CellRng(lx, ly, 3);
                int yaw = RimDir(bp, k, dirs);
                if (yaw >= 0 && rng.F() < dens)
                {
                    Vector3 dv = FacDir(yaw);
                    float y = F.WallMid(k, SideOfYaw(yaw));
                    if (civ == 2)
                    {
                        float pitch = -10f - rng.F() * 25f;
                        GenPrim.Cyl(m, XR(X + dv.x * 0.42f, y, Z + dv.z * 0.42f, pitch, yaw, 0f), 0.11f, 0f, rng.Range(0.35f, 0.65f), 5, HULL, true, false);
                    }
                    else
                    {
                        float lean = yaw == 90 ? -40f : yaw == 270 ? 40f : 0f;
                        float tilt = yaw == 0 ? 40f : 0f;
                        float pr = rng.Range(0.12f, 0.18f), ph = rng.Range(0.4f, 0.8f);
                        GenPrim.Prism(m, XR(X + dv.x * 0.38f, y, Z + dv.z * 0.38f, tilt, 0f, lean), pr, ph, 4, rng.F() < 0.35f ? ACCENT : HULL);
                    }
                }
            }
            if (fam == ModuleFamily.Frame) ShipGreebleKit.Cell(m, bp, F, civ, dens, k);
        }
        ShipGreebleKit.Conduits(m, bp, F, civ);
        ShipGreebleKit.KeelRow(m, bp, F, civ);
        ShipGreebleKit.Ribs(m, bp, F, civ);
        ShipScale(bp, F, st, m, civ);
    }

    /// Open-side yaw (0 ahead, 90 starboard, 180 astern, 270 port) → ShipHullLevels side index.
    static int SideOfYaw(int yaw) => yaw == 180 ? 0 : yaw == 0 ? 1 : yaw == 270 ? 2 : 3;

    static bool Bare(ShipBlueprint bp, bool[] used, int k) => bp.filled[k] && bp.family[k] == ModuleFamily.Frame && !used[k];

    /// The first open side that is not astern (decoration never sits in the engine wash); −1 when none.
    static int RimDir(ShipBlueprint bp, int k, int[] dirs)
    {
        int nd = OpenDirs(bp, k, dirs);
        for (int q = 0; q < nd; q++) if (dirs[q] != 180) return dirs[q];
        return -1;
    }

    /// Ship-scale features, only over bare hull / armour or on the keel.
    static void ShipScale(ShipBlueprint bp, ShipField F, CivShipStyle st, GenMesh m, int civ)
    {
        int W = bp.W, H = bp.H;
        int mid = H / 2;
        int rowA = H % 2 == 1 ? mid : mid - 1, rowB = mid;
        if (civ == 0)
        {
            for (int ly = rowA; ly <= rowB; ly++)
                for (int lx = 0; lx < W; lx++)
                {
                    int k = ly * W + lx;
                    if (!bp.filled[k] || bp.family[k] != ModuleFamily.Frame) continue;
                    float X = (rowA != rowB && ly == rowA ? ly + 1f : ly + 0.5f) - H * 0.5f;
                    GenPrim.Box(m, X0(X, F.TopAt(lx + 0.5f, ly + 0.5f) + 0.02f, lx + 0.5f - W * 0.5f), 0.14f, 0.025f, 1f, ACCENT);
                }
        }
        else if (civ == 1)
        {
            float Bk = F.BotAt(W * 0.35f, H * 0.5f);
            GenPrim.Fin(m, XR(0f, Bk + 0.05f, -W * 0.5f + 0.4f, 0f, 0f, 180f), Mathf.Min(W * 0.4f, 4.5f), Mathf.Min(0.3f + W * 0.04f, 0.9f), 0.08f, 0.22f, ACCENT);
            int bestLen = 0, bestA = 0;
            for (int ly = rowA; ly <= rowB; ly++)
            {
                int run = 0;
                for (int lx = 0; lx < W; lx++)
                {
                    run = Low(bp, ly * W + lx) ? run + 1 : 0;
                    if (run > bestLen && lx < W * 0.75f) { bestLen = run; bestA = lx - run + 1; }
                }
            }
            if (bestLen >= 2)
            {
                float T = DeckMin(F, bestA, bestA + bestLen, H * 0.5f - 0.3f, H * 0.5f + 0.3f);
                GenPrim.Fin(m, X0(0f, T + 0.05f, bestA - W * 0.5f + 0.1f), bestLen - 0.2f, Mathf.Min(0.35f + bestLen * 0.12f, 1.2f), 0.08f, 0.2f, HULL);
            }
        }
        else if (civ == 3)
        {
            float Bk = F.BotAt(W * 0.5f, H * 0.5f);
            GenPrim.Prism(m, XR(0f, Bk + 0.1f, 0f, 180f, 0f, 0f), 0.25f, Mathf.Min(0.5f + W * 0.05f, 1.6f), 6, P(EMIS, RACE));
        }
        else if (civ == 4)
        {
            for (int lx = 1; lx < W - 1; lx += 3)       // rib arches over columns of bare hull / armour only
            {
                int a = -1, b = -1, cnt = 0;
                bool ok = true;
                for (int ly = 0; ly < H; ly++)
                {
                    int k = ly * W + lx;
                    if (!bp.filled[k]) continue;
                    if (!Low(bp, k)) ok = false;
                    if (a < 0) a = ly;
                    b = ly; cnt++;
                }
                if (!ok || cnt < 2 || cnt > 7 || b - a + 1 != cnt) continue;
                float R = cnt * 0.5f * 0.9f;
                float midy = (a + b + 1) * 0.5f;
                float T = F.TopAt(lx + 0.5f, midy);
                float sy = Mathf.Max(0.35f, Mathf.Min(1f, (T + 0.25f) / R));
                GenPrim.Torus(m, new Xf(V(midy - H * 0.5f, T * 0.15f, lx + 0.5f - W * 0.5f), V(90f, 90f, 0f), V(1f, 1f, sy)), R, 0.06f, 10, 4, ACCENT, 0.5f);
            }
            float Bk = F.BotAt(1f, H * 0.5f);
            for (int q = 0; q < 2; q++)
            {
                float sgn = q == 0 ? -1f : 1f;
                GenPrim.Fin(m, XR(sgn * Mathf.Min(H * 0.25f, 1.5f), Bk * 0.8f, -W * 0.5f + 0.8f, 0f, 180f + sgn * 15f, 180f - sgn * 40f),
                    Mathf.Min(0.8f + W * 0.05f, 2.2f), Mathf.Min(0.3f + H * 0.06f, 0.9f), 0.06f, 0.8f, ACCENT);
            }
        }
    }
}
