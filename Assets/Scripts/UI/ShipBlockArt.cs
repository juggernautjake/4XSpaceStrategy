using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// SHIP BLOCK ART — the designer grid's CONNECTED tile art (2026-12-10, docs/ship-building-v2.md §3.2)
//
// Every painted cell gets one 24x24 tile chosen by its neighbourhood, so blocks look right alone and
// together at every stage of a design:
//   * AUTOTILING. Each of the 4 edges of a tile is one of
//       Link   — the same system (same group; for skins the same component id): no line, the casing runs on;
//       Merge  — a different deck-level skin (Hull Frame next to conduit): one deck, a panel seam at most;
//       Space  — nothing painted there: the hull's 1 px INK outline, then a bevel (lit top/left, shaded
//                bottom/right; 2 px on armour, the thicker plating);
//       Other / Higher / Lower — another system: a bulkhead seam (dark on this tile's bottom/right, this
//                casing's highlight on its top/left, so two systems meet on one clean dark line), and a
//                raised neighbour (Higher) shades the deck beside it.
//     and each corner (the diagonal neighbour) is Same / Space / Other, which gives the inner corners
//     (a notch where the outline turns inward) and the outer ones (a 2 px chamfer on every hull corner).
//     So a 3-tile laser battery is ONE housing with three emitters, a reactor spanning tiles is one
//     housing joined by a glowing power bus, drives in a stern row share one manifold, frame and armour
//     form one hull skin traced by one outline.
//   * MOTIFS come from ShipBlockStyle (barrels, nozzle bell, ring core, dome, dish, scope, crate grid,
//     console strip, fins, plates ...). Every shape is drawn as a mask that shades itself (ink ring,
//     top/left highlight, bottom/right shade), so light is the same on every part. Orientation follows the
//     system: barrels point along ShipDesign's facing (8 directions; short when a gun of the same system
//     is in the way), nozzles open on the side the drive system's tiles face space (astern first).
//
// Bow is +x (right), +y (down) is starboard — the grid's own axes, and screen axes.
//
// Performance: a tile is painted once per KEY (style, edge and corner states, primary, facing, exhaust,
// deck parity, active) and its Texture2D cached (the key space actually used is small: a few hundred
// tiles; capped at CacheCap, past which the board tiles are dropped and re-painted); Board.Refresh only re-keys cells whose own state or a neighbour's changed, and
// allocates nothing once warm. Textures are point-filtered; below ~22 screen px a tile (zoomed out) they
// switch to bilinear so 1 px lines don't drop out (SetDisplaySize).
// ============================================================================================
public static class ShipBlockArt
{
    public const int Size = 24;
    const int N = Size;

    // Edge states (edge order: 0 right, 1 down, 2 left, 3 up).
    public const int ELink = 0, EMerge = 1, ESpace = 2, EOther = 3, EHigher = 4, ELower = 5;
    // Corner states (corner i lies between edge i and edge i+1: 0 down-right, 1 down-left, 2 up-left, 3 up-right).
    public const int CSame = 0, CSpace = 1, COther = 2;
    /// "No exhaust side" for a drive (and the value for every non-drive).
    public const int NoExhaust = 4;

    static readonly int[] EDX = { 1, 0, -1, 0 }, EDY = { 0, 1, 0, -1 };
    static readonly int[] FDX = { 1, 1, 0, -1, -1, -1, 0, 1 }, FDY = { 0, 1, 1, 1, 0, -1, -1, -1 };
    static readonly int[] CDX = { 1, -1, -1, 1 }, CDY = { 1, 1, -1, -1 };

    static readonly Color32 Ink = new Color32(12, 15, 21, 255);
    static readonly Color32 White = new Color32(255, 255, 255, 255);
    static readonly Color32 Screen = new Color32(9, 22, 30, 255);
    static readonly Color32 Hazard = new Color32(236, 192, 58, 255);
    static readonly Color32 HazardDark = new Color32(40, 36, 30, 255);
    static readonly Color32 LampGreen = new Color32(110, 240, 150, 255);
    static readonly Color32 LampRed = new Color32(245, 90, 80, 255);
    static readonly Color32 None = new Color32(0, 0, 0, 0);   // "no colour" for Paint's optional tones

    /// One tile's neighbourhood. Main thread only (a single scratch instance is reused).
    public sealed class TileKey
    {
        public readonly int[] e = new int[4];
        public readonly int[] c = new int[4];
        public bool primary, active;
        public int facing;              // 0..7, 45° steps clockwise from the bow
        public int exhaust = NoExhaust; // 0..3 edge the drive system opens on, NoExhaust = none
        public int px, py;              // canvas parity (skins only: 2x2 deck panels)

        public ulong Pack(int styleIndex)
        {
            ulong k = (ulong)(styleIndex & 0xFFF);
            for (int i = 0; i < 4; i++) k |= (ulong)(e[i] & 7) << (12 + 3 * i);
            for (int i = 0; i < 4; i++) k |= (ulong)(c[i] & 3) << (24 + 2 * i);
            if (primary) k |= 1UL << 32;
            k |= (ulong)(facing & 7) << 33;
            k |= (ulong)(exhaust & 7) << 36;
            k |= (ulong)(px & 1) << 39;
            k |= (ulong)(py & 1) << 40;
            if (active) k |= 1UL << 41;
            return k;
        }

        public void Isolated(bool isPrimary)
        {
            for (int i = 0; i < 4; i++) { e[i] = ESpace; c[i] = CSpace; }
            primary = isPrimary; active = false; facing = 0; exhaust = NoExhaust; px = 0; py = 0;
        }
    }

    // ---- cache -----------------------------------------------------------------------------------
    static readonly Dictionary<ulong, Texture2D> cache = new Dictionary<ulong, Texture2D>();
    static readonly TileKey scratch = new TileKey();
    static bool smooth;
    // Bound: a long session of painting can key thousands of distinct neighbourhoods (~2.3 KB GPU each).
    // Past CacheCap the board tiles are destroyed (icons, held by the palette, are pinned and kept) and
    // `generation` moves on, so every Board re-keys all its cells on its next Refresh.
    const int CacheCap = 4096;
    static readonly HashSet<ulong> pinned = new HashSet<ulong>();
    static readonly List<ulong> dropKeys = new List<ulong>();
    static int generation;

    static void TrimIfFull()
    {
        if (cache.Count < CacheCap) return;
        dropKeys.Clear();
        foreach (var kv in cache) if (!pinned.Contains(kv.Key)) dropKeys.Add(kv.Key);
        for (int i = 0; i < dropKeys.Count; i++)
        {
            var t = cache[dropKeys[i]];
            cache.Remove(dropKeys[i]);
            if (t != null) Object.Destroy(t);
        }
        dropKeys.Clear();
        generation++;
    }

    /// The cached tile for a key, painted on first use.
    public static Texture2D Tile(ShipBlockStyle st, TileKey k)
    {
        if (st == null || k == null) return null;
        ulong key = k.Pack(st.index);
        if (cache.TryGetValue(key, out var tex) && tex != null) return tex;
        Paint(st, k);
        tex = new Texture2D(N, N, TextureFormat.RGBA32, false)
        {
            filterMode = smooth ? FilterMode.Bilinear : FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp,
            name = "ShipBlock_" + st.id + "_" + key.ToString("X")
        };
        tex.SetPixels32(buf);
        tex.Apply(false, true);
        cache[key] = tex;
        return tex;
    }

    /// A component alone (the palette icon, and ShipComponentArt.Primary / Filler): every edge open,
    /// guns facing the bow, drives firing astern.
    public static Texture2D Icon(ComponentDef c, bool primary = true)
    {
        if (c == null) return null;
        var st = ShipBlockStyle.For(c);
        scratch.Isolated(primary);
        if (c.kind == ComponentKind.Thruster) scratch.exhaust = 2;
        pinned.Add(scratch.Pack(st.index));   // palette RawImages hold icons: never trimmed
        return Tile(st, scratch);
    }

    /// The tiles' on-screen size in pixels (cell size × zoom): point filtering when they are at least
    /// near their own size, bilinear when they are shrunk well below it. Cheap to call every frame — it
    /// only touches the textures when the choice flips.
    public static void SetDisplaySize(float px)
    {
        bool want = px < 22f;
        if (want == smooth) return;
        smooth = want;
        var mode = smooth ? FilterMode.Bilinear : FilterMode.Point;
        foreach (var t in cache.Values) if (t != null) t.filterMode = mode;
    }

    // ---- the board: per-cell keys for one design, re-keyed only where something changed ------------
    public sealed class Board
    {
        const int W = ShipDesign.CanvasW, H = ShipDesign.CanvasH;
        readonly ShipDesignPart[] cell = new ShipDesignPart[W * H];
        readonly ShipBlockStyle[] style = new ShipBlockStyle[W * H];
        readonly ComponentDef[] defs = new ComponentDef[W * H];
        readonly long[] sig = new long[W * H];
        readonly bool[] changed = new bool[W * H];
        readonly Texture2D[] tex = new Texture2D[W * H];
        readonly Dictionary<int, int> sysFacing = new Dictionary<int, int>();
        readonly Dictionary<int, int> openCount = new Dictionary<int, int>();
        readonly Dictionary<int, int> sysExhaust = new Dictionary<int, int>();
        readonly TileKey key = new TileKey();
        bool primed;
        int seenGeneration;

        /// The tile for canvas cell (x, y) after the last Refresh (null = empty).
        public Texture2D At(int x, int y) => x >= 0 && y >= 0 && x < W && y < H ? tex[y * W + x] : null;

        /// Forget everything (the next Refresh re-keys every cell).
        public void Reset() { primed = false; }

        public void Refresh(ShipDesign d) => Refresh(d, 0);

        /// 2026-12-14 (3D lattice designer): the board draws ONE LAYER of the design — the designer's Plan view of
        /// its active layer. Layer 0 is every design made before the lattice.
        public void Refresh(ShipDesign d, int z)
        {
            if (d == null) return;
            TrimIfFull();
            if (seenGeneration != generation) { seenGeneration = generation; primed = false; }   // our tiles were destroyed
            System.Array.Clear(cell, 0, cell.Length);
            foreach (var p in d.parts)
                if (p != null && p.z == z && ShipDesign.InCanvas(p.x, p.y)) cell[p.y * W + p.x] = p;
            var open = d.OutsideMap(z);

            // Per system: the facing of guns / point defence, the exhaust side of drives.
            sysFacing.Clear(); openCount.Clear(); sysExhaust.Clear();
            foreach (var p in d.parts)
            {
                if (p == null || p.z != z || !ShipDesign.InCanvas(p.x, p.y)) continue;
                var pc = ShipComponents.Get(p.id);
                if (pc == null) continue;
                if (p.primary && ShipDesign.HasArc(pc))
                    sysFacing[p.group] = pc.spinal ? 0 : p.facing >= 1 && p.facing <= 8 ? (p.facing - 1) * 45 : d.AutoFacing(p.x, p.y, p.z);
                if (pc.kind != ComponentKind.Thruster) continue;
                for (int i = 0; i < 4; i++)
                {
                    if (!Open(open, p.x + EDX[i], p.y + EDY[i])) continue;
                    int ck = p.group * 4 + i;
                    openCount.TryGetValue(ck, out int was);
                    openCount[ck] = was + 1;
                }
            }
            foreach (var p in d.parts)
            {
                if (p == null || p.z != z || sysExhaust.ContainsKey(p.group)) continue;
                var pc = ShipComponents.Get(p.id);
                if (pc == null || pc.kind != ComponentKind.Thruster) continue;
                sysExhaust[p.group] = ExhaustOf(p.group);
            }

            // Each cell's own state; a change re-keys it and its 8 neighbours.
            for (int i = 0; i < W * H; i++)
            {
                var p = cell[i];
                long s = 0;
                if (p != null)
                {
                    var pc = ShipComponents.Get(p.id);
                    var st = pc != null ? ShipBlockStyle.For(pc) : ShipBlockStyle.For(p.id);
                    style[i] = st; defs[i] = pc;
                    int fdir = 0, ex = NoExhaust;
                    if (pc != null && ShipDesign.HasArc(pc) && sysFacing.TryGetValue(p.group, out int deg)) fdir = (((deg + 22) / 45) % 8 + 8) % 8;
                    if (pc != null && pc.kind == ComponentKind.Thruster && sysExhaust.TryGetValue(p.group, out int exv)) ex = exv;
                    s = 1L | ((long)(st.index & 0xFFF) << 1) | ((long)(p.group & 0xFFFFFF) << 13) | ((p.primary ? 1L : 0L) << 37)
                      | ((long)fdir << 38) | ((long)ex << 41) | ((long)(p.facing & 15) << 44);
                }
                else { style[i] = null; defs[i] = null; }
                changed[i] = !primed || s != sig[i];
                sig[i] = s;
            }
            primed = true;

            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    if (!Dirty(x, y)) continue;
                    int i = y * W + x;
                    tex[i] = cell[i] == null ? null : KeyAndTile(x, y);
                }
        }

        static bool Open(bool[] open, int x, int y)
            => !ShipDesign.InCanvas(x, y) || (open != null && open[y * W + x]);

        /// A drive system fires astern if any of its tiles faces space astern; else out of the side most of
        /// its tiles face (port, starboard, then ahead). NoExhaust when buried.
        int ExhaustOf(int group)
        {
            openCount.TryGetValue(group * 4 + 2, out int astern);
            if (astern > 0) return 2;
            int best = NoExhaust, bestN = 0;
            for (int j = 0; j < 3; j++)
            {
                int side = j == 0 ? 3 : j == 1 ? 1 : 0;
                openCount.TryGetValue(group * 4 + side, out int n);
                if (n > bestN) { bestN = n; best = side; }
            }
            return best;
        }

        bool Dirty(int x, int y)
        {
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int nx = x + dx, ny = y + dy;
                    if (nx >= 0 && ny >= 0 && nx < W && ny < H && changed[ny * W + nx]) return true;
                }
            return false;
        }

        Texture2D KeyAndTile(int x, int y)
        {
            int i = y * W + x;
            var p = cell[i];
            var st = style[i];
            for (int s = 0; s < 4; s++)
            {
                int ni = Index(x + EDX[s], y + EDY[s]);
                if (ni < 0 || cell[ni] == null) key.e[s] = ESpace;
                else if (Same(i, ni)) key.e[s] = ELink;
                else if (Merges(i, ni)) key.e[s] = EMerge;
                else
                {
                    int ln = style[ni].level;
                    key.e[s] = ln == st.level ? EOther : ln > st.level ? EHigher : ELower;
                }
            }
            for (int s = 0; s < 4; s++)
            {
                int ni = Index(x + CDX[s], y + CDY[s]);
                key.c[s] = ni < 0 || cell[ni] == null ? CSpace : Same(i, ni) || Merges(i, ni) ? CSame : COther;
            }
            var pc = defs[i];
            key.primary = p.primary;
            key.active = false;
            key.facing = 0;
            if (pc != null && ShipDesign.HasArc(pc))
                key.facing = (int)((sig[i] >> 38) & 7);
            key.exhaust = pc != null && pc.kind == ComponentKind.Thruster ? (int)((sig[i] >> 41) & 7) : NoExhaust;
            key.px = st.skin ? x & 1 : 0;
            key.py = st.skin ? y & 1 : 0;
            return Tile(st, key);
        }

        static int Index(int x, int y) => x >= 0 && y >= 0 && x < W && y < H ? y * W + x : -1;

        /// One machine: the same system; for skins the same component.
        bool Same(int a, int b)
            => style[a].skin ? cell[a].id == cell[b].id : cell[a].group == cell[b].group && cell[a].id == cell[b].id;

        /// One deck: two different deck-level skins (Hull Frame and conduit).
        bool Merges(int a, int b) => style[a].IsDeck && style[b] != null && style[b].IsDeck;
    }

    // ---- the painter -------------------------------------------------------------------------------
    // Rows run DOWN from the top (y = 0 is the top row), as everywhere in the art code; Set flips.
    static readonly Color32[] buf = new Color32[N * N];
    static readonly bool[] mask = new bool[N * N];
    static Color32 curBase;

    static void Set(int x, int y, Color32 c) { if (x >= 0 && y >= 0 && x < N && y < N) buf[(N - 1 - y) * N + x] = c; }
    static Color32 Get(int x, int y) => buf[(N - 1 - y) * N + x];
    static void Rect(int x0, int y0, int x1, int y1, Color32 c) { for (int y = y0; y <= y1; y++) for (int x = x0; x <= x1; x++) Set(x, y, c); }
    static Color32 K(Color32 c, float f) => ShipBlockStyle.Scale(c, f);
    static Color32 Mix(Color32 a, Color32 b, float t) => ShipBlockStyle.Mix(a, b, t);

    static void Paint(ShipBlockStyle st, TileKey k)
    {
        System.Array.Clear(buf, 0, buf.Length);
        curBase = st.baseCol;
        Casing(st, k);
        Motif(st, k);
        if (k.active) { Set(3, 3, LampGreen); Set(5, 3, LampGreen); }   // "this block is linked" (synergies, later)
    }

    // ---- shapes that shade themselves ----
    static void SClear() { System.Array.Clear(mask, 0, mask.Length); }
    static bool SHas(int x, int y) => x >= 0 && y >= 0 && x < N && y < N && mask[y * N + x];
    static void SPut(int x, int y) { if (x >= 0 && y >= 0 && x < N && y < N) mask[y * N + x] = true; }
    static void SRect(int x0, int y0, int x1, int y1) { for (int y = y0; y <= y1; y++) for (int x = x0; x <= x1; x++) SPut(x, y); }

    static void SDisc(float cx, float cy, float r)
    {
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float dx = x + 0.5f - cx, dy = y + 0.5f - cy;
                if (dx * dx + dy * dy <= r * r) SPut(x, y);
            }
    }

    /// A thick segment (square ends): every pixel whose centre is within hw of it.
    static void SSeg(float x0, float y0, float x1, float y1, float hw)
    {
        float vx = x1 - x0, vy = y1 - y0, l2 = vx * vx + vy * vy;
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float qx = x + 0.5f - x0, qy = y + 0.5f - y0;
                float t = l2 > 0f ? (qx * vx + qy * vy) / l2 : 0f;
                if (t < 0f || t > 1f) continue;
                float ex = qx - vx * t, ey = qy - vy * t;
                if (ex * ex + ey * ey <= hw * hw) SPut(x, y);
            }
    }

    /// Along axis (fx, fy) from the tile centre: a in [a0, a1], half-width growing w0 → w1 (boxes, bells).
    static void SBell(float fx, float fy, float a0, float a1, float w0, float w1)
    {
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float qx = x + 0.5f - 12f, qy = y + 0.5f - 12f;
                float a = qx * fx + qy * fy, b = -qx * fy + qy * fx;
                if (a < a0 || a > a1) continue;
                float w = w0 + (w1 - w0) * (a1 > a0 ? (a - a0) / (a1 - a0) : 0f);
                if (Mathf.Abs(b) <= w) SPut(x, y);
            }
    }

    /// Paint the mask: an ink ring outside it (ink.a 0 = none), highlight on its top/left rim, shade on its
    /// bottom/right rim (a = 0 = use base). The rim test stops at the tile edge, so a shape that runs off
    /// the tile carries on into the next one without a rim.
    static void SPaint(Color32 baseC, Color32 hl, Color32 sh, Color32 ink)
    {
        if (ink.a != 0)
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    if (SHas(x, y)) continue;
                    if (SHas(x - 1, y) || SHas(x + 1, y) || SHas(x, y - 1) || SHas(x, y + 1)) Set(x, y, ink);
                }
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                if (!SHas(x, y)) continue;
                bool offL = x > 0 && !SHas(x - 1, y), offU = y > 0 && !SHas(x, y - 1);
                bool offR = x < N - 1 && !SHas(x + 1, y), offD = y < N - 1 && !SHas(x, y + 1);
                Set(x, y, (offL || offU) && hl.a != 0 ? hl : (offR || offD) && sh.a != 0 ? sh : baseC);
            }
    }

    /// The 1 px outline of the mask's own pixels (a ring drawn inside the shape).
    static void SRim(Color32 c)
    {
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
                if (SHas(x, y) && !(SHas(x - 1, y) && SHas(x + 1, y) && SHas(x, y - 1) && SHas(x, y + 1))) Set(x, y, c);
    }

    // ---- the casing: outline, bevels, seams, shadows ----
    static int EdgeDist(int i, int x, int y) => i == 0 ? N - 1 - x : i == 1 ? N - 1 - y : i == 2 ? x : y;
    static bool SameCasing(int e) => e == ELink || e == EMerge;
    static int Prio(int t) => t == ESpace ? 3 : t == EHigher ? 2 : 1;

    static void Consider(ref int bd, ref int bt, ref int bs, int d, int t, int s)
    {
        if (d < bd || (d == bd && Prio(t) > Prio(bt))) { bd = d; bt = t; bs = s; }
    }

    static void Casing(ShipBlockStyle st, TileKey k)
    {
        int thick = st.motif == BlockMotif.Plates ? 2 : 1;
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                int bd = 99, bt = -1, bs = -1;
                bool cut = false;
                for (int i = 0; i < 4; i++) if (!SameCasing(k.e[i])) Consider(ref bd, ref bt, ref bs, EdgeDist(i, x, y), k.e[i], i);
                for (int i = 0; i < 4; i++)
                {
                    int ea = i, eb = (i + 1) & 3, da = EdgeDist(ea, x, y), db = EdgeDist(eb, x, y);
                    if (SameCasing(k.e[ea]) && SameCasing(k.e[eb]) && k.c[i] != CSame)
                        Consider(ref bd, ref bt, ref bs, Mathf.Max(da, db), k.c[i] == CSpace ? ESpace : EOther, i == 2 ? 2 : 0);
                    if (k.e[ea] == ESpace && k.e[eb] == ESpace)
                    {
                        int dd = da + db - 2;   // a 2 px chamfer on every outer hull corner
                        if (dd < 0) cut = true; else Consider(ref bd, ref bt, ref bs, dd, ESpace, da <= db ? ea : eb);
                    }
                }
                if (cut) continue;
                var col = st.baseCol;
                bool lit = bs == 2 || bs == 3;
                if (bt == ESpace)
                {
                    if (bd == 0) col = Ink;
                    else if (bd <= thick) col = lit ? st.highlight : st.shade;
                }
                else if (bt == EOther || bt == ELower)
                {
                    if (bd == 0) col = lit ? st.highlight : st.dark;
                    else if (bd == 1 && bt == ELower && !lit) col = st.shade;
                }
                else if (bt == EHigher)
                {
                    if (lit && bd <= 1) col = st.dark;
                    else if (!lit && bd == 0) col = st.dark;
                }
                Set(x, y, col);
            }
    }

    // ---- motif helpers ----
    /// A band from the tile centre to each edge joined to the same system, centred on the tile's middle
    /// line so it meets the neighbour's band exactly: a system's tiles read as one machine.
    static void LinkBus(TileKey k, int w, Color32 col)
    {
        int lo = 12 - w / 2, hi = 12 + w / 2 - 1;
        if (k.e[0] == ELink) Rect(12, lo, 23, hi, col);
        if (k.e[2] == ELink) Rect(0, lo, 11, hi, col);
        if (k.e[1] == ELink) Rect(lo, 12, hi, 23, col);
        if (k.e[3] == ELink) Rect(lo, 0, hi, 11, col);
    }

    /// What a barrel pointing `dir` runs into: 0 = the same system (keep it short), 1 = space, 2 = other.
    static int Front(TileKey k, int dir)
    {
        if ((dir & 1) == 0) { int e = k.e[dir >> 1]; return e == ELink ? 0 : e == ESpace ? 1 : 2; }
        int cs = k.c[dir >> 1];
        return cs == CSame ? 0 : cs == CSpace ? 1 : 2;
    }

    /// A casing pixel the casing pass left at base colour (seams and bevels are not touched by panel lines).
    static bool IsBase(int x, int y)
    {
        var b = Get(x, y);
        return b.a != 0 && b.r == curBase.r && b.g == curBase.g && b.b == curBase.b;
    }

    static void Motif(ShipBlockStyle st, TileKey k)
    {
        switch (st.motif)
        {
            case BlockMotif.Deck: Deck(st, k); break;
            case BlockMotif.Conduit: Deck(st, k); Conduit(st, k); break;
            case BlockMotif.Plates: Plates(st, k); break;
            case BlockMotif.Barrels: Gun(st, k); break;
            case BlockMotif.MissileCells: Missiles(st, k); break;
            case BlockMotif.Torpedo: Torpedo(st, k); break;
            case BlockMotif.HangarDoor: HangarDoor(st, k); break;
            case BlockMotif.Spinal: Spinal(st, k); break;
            case BlockMotif.BallTurret: BallTurret(st, k); break;
            case BlockMotif.NozzleBell: Drive(st, k); break;
            case BlockMotif.RingCore: Reactor(st, k); break;
            case BlockMotif.DomeArc: Shield(st, k); break;
            case BlockMotif.Dish: Sensor(st, k); break;
            case BlockMotif.Scope: Scope(st, k); break;
            case BlockMotif.WarpCore: WarpCore(st, k); break;
            case BlockMotif.Crosshair: Targeting(st, k); break;
            case BlockMotif.CrateGrid: Crates(st, k); break;
            case BlockMotif.Drill: Drill(st, k); break;
            case BlockMotif.Gear: Gear(st, k); break;
            case BlockMotif.Pods: Pods(st, k); break;
            case BlockMotif.Hatch: Hatch(st, k); break;
            case BlockMotif.Magazine: Magazine(st, k); break;
            case BlockMotif.ConsoleStrip: Consoles(st, k); break;
            case BlockMotif.Fins: Fins(st, k); break;
            case BlockMotif.Lens: Lens(st, k); break;
            default: Generic(st, k); break;
        }
    }

    // ---- skins ----
    static void Deck(ShipBlockStyle st, TileKey k)
    {
        // Deck plating: 2x2-tile panels (seams by canvas parity), a rivet at each panel corner, faint tread.
        var seam = K(st.baseCol, 0.80f);
        var lite = Mix(st.baseCol, White, 0.10f);
        if (SameCasing(k.e[0]) && k.px == 1) for (int y = 0; y < N; y++) if (IsBase(23, y)) Set(23, y, seam);
        if (SameCasing(k.e[1]) && k.py == 1) for (int x = 0; x < N; x++) if (IsBase(x, 23)) Set(x, 23, seam);
        if (SameCasing(k.e[2]) && k.px == 0) for (int y = 0; y < N; y++) if (IsBase(0, y)) Set(0, y, lite);
        if (SameCasing(k.e[3]) && k.py == 0) for (int x = 0; x < N; x++) if (IsBase(x, 0)) Set(x, 0, lite);
        var tread = K(st.baseCol, 0.88f);
        for (int y = 3; y < N - 2; y += 4)
            for (int x = 3; x < N - 2; x += 4)
                if (((x + y) >> 2) % 2 == 0) Set(x, y, tread);
        int rx = k.px == 0 ? 3 : 20, ry = k.py == 0 ? 3 : 20;
        Set(rx, ry, Mix(st.baseCol, White, 0.22f)); Set(rx + 1, ry + 1, K(st.baseCol, 0.70f));
    }

    static void Conduit(ShipBlockStyle st, TileKey k)
    {
        var tr = st.accent;
        var trD = K(tr, 0.55f);
        int n = 0;
        for (int i = 0; i < 4; i++) if (k.e[i] == ELink) n++;
        for (int i = 0; i < 4; i++)
        {
            bool on = k.e[i] == ELink || (n == 0 && (i == 0 || i == 2));
            if (!on) continue;
            if (i == 0) { Rect(12, 10, 23, 13, trD); Rect(12, 11, 23, 12, tr); }
            if (i == 2) { Rect(0, 10, 11, 13, trD); Rect(0, 11, 11, 12, tr); }
            if (i == 1) { Rect(10, 12, 13, 23, trD); Rect(11, 12, 12, 23, tr); }
            if (i == 3) { Rect(10, 0, 13, 11, trD); Rect(11, 0, 12, 11, tr); }
        }
        SClear(); SRect(9, 9, 14, 14); SPaint(K(tr, 0.8f), Mix(tr, White, 0.4f), K(tr, 0.5f), Ink);
        Rect(11, 11, 12, 12, st.emissive);
    }

    static void Plates(ShipBlockStyle st, TileKey k)
    {
        // One plate per tile: seams between plates of one run (lit top/left, dark bottom/right). Monolith
        // and neutronium slabs are 2x2 tiles (canvas parity).
        var seamD = st.dark;
        var seamL = Mix(st.baseCol, White, 0.16f);
        bool slab = st.variant == BlockVariant.Monolith || st.variant == BlockVariant.Neutronium;
        if (k.e[0] == ELink && (!slab || k.px == 1)) for (int y = 0; y < N; y++) if (IsBase(23, y)) Set(23, y, seamD);
        if (k.e[1] == ELink && (!slab || k.py == 1)) for (int x = 0; x < N; x++) if (IsBase(x, 23)) Set(x, 23, seamD);
        if (k.e[2] == ELink && (!slab || k.px == 0)) for (int y = 0; y < N; y++) if (IsBase(0, y)) Set(0, y, seamL);
        if (k.e[3] == ELink && (!slab || k.py == 0)) for (int x = 0; x < N; x++) if (IsBase(x, 0)) Set(x, 0, seamL);
        var b = st.baseCol;
        switch (st.variant)
        {
            case BlockVariant.Reactive:
                // ERA bricks, 2x2 a tile on a 12 px pitch: a run of tiles is one brick wall.
                for (int j = 0; j < 4; j++)
                {
                    int bx = j % 2 == 0 ? 3 : 14, by = j < 2 ? 3 : 14;
                    SClear(); SRect(bx, by, bx + 6, by + 6); SPaint(Mix(b, White, 0.06f), st.highlight, K(b, 0.68f), K(b, 0.42f));
                }
                break;
            case BlockVariant.Ablative:
                for (int y = 4; y < 20; y += 3) for (int x = 4; x < 20; x++) if ((x + y) % 6 == 0) Set(x, y, K(b, 0.9f));
                for (int x = 5; x < 19; x++) Set(x, 5, Mix(b, White, 0.15f));
                break;
            case BlockVariant.Spaced:
                SClear(); SRect(4, 4, 19, 19); SPaint(K(b, 0.82f), st.shade, st.highlight, None);   // a recessed inner plate
                Set(4, 4, st.highlight); Set(19, 4, st.highlight); Set(4, 19, st.highlight); Set(19, 19, st.highlight);
                Rect(7, 11, 16, 12, K(b, 0.70f));
                break;
            case BlockVariant.Crystal:
                SClear();
                for (int y = 0; y < N; y++) for (int x = 0; x < N; x++) if (Mathf.Abs(x + 0.5f - 12f) + Mathf.Abs(y + 0.5f - 12f) <= 8.5f) SPut(x, y);
                SPaint(Mix(b, White, 0.10f), Mix(b, White, 0.45f), K(b, 0.70f), K(b, 0.55f));
                Set(9, 9, st.emissiveCore); Set(10, 8, st.emissive); Set(14, 15, st.emissive);
                break;
            case BlockVariant.Living:
                LivingBump(b, 7f, 8f, 4.2f); LivingBump(b, 16f, 7f, 3.6f); LivingBump(b, 12f, 16f, 4.6f);
                LivingBump(b, 19f, 17f, 2.6f); LivingBump(b, 5f, 18f, 2.4f);
                Set(15, 15, st.emissive); Set(7, 7, st.emissive);
                break;
            case BlockVariant.Neutronium:
                Set(6, 17, st.emissive); Set(7, 16, st.emissive); Set(17, 6, st.emissive);
                break;
            case BlockVariant.Monolith:
                Set(5, 5, st.highlight); Set(18, 18, st.shade);
                break;
            default:
                // Composite: a layered plate, four rivets.
                Rect(3, 11, 20, 11, K(b, 0.84f)); Rect(3, 12, 20, 12, Mix(b, White, 0.12f));
                Rivet(st, 4, 4); Rivet(st, 19, 4); Rivet(st, 4, 19); Rivet(st, 19, 19);
                break;
        }
    }

    static void LivingBump(Color32 b, float x, float y, float r)
    {
        SClear(); SDisc(x, y, r); SPaint(Mix(b, White, 0.06f), Mix(b, White, 0.32f), K(b, 0.72f), K(b, 0.55f));
    }

    static void Rivet(ShipBlockStyle st, int x, int y) { Set(x, y, st.highlight); Set(x + 1, y + 1, K(st.baseCol, 0.62f)); }

    // ---- weapons ----
    static void Barrel(float ux, float uy, float off, float hw, float len, Color32 col, Color32 hl, Color32 sh)
    {
        float ox = -uy * off, oy = ux * off;
        SClear(); SSeg(12f + ox, 12f + oy, 12f + ox + ux * len, 12f + oy + uy * len, hw); SPaint(col, hl, sh, Ink);
    }

    static void Gun(ShipBlockStyle st, TileKey k)
    {
        int dir = k.facing & 7;
        bool diag = (dir & 1) == 1;
        float n = diag ? 0.70710678f : 1f, ux = FDX[dir] * n, uy = FDY[dir] * n;
        int front = Front(k, dir);
        float reach = front == 0 ? 7.5f : diag ? 15.5f : 12f;   // to the tile edge unless a gun of the system is there
        bool big = k.primary;
        // The feed housing under the guns joins the battery's tiles into one machine.
        LinkBus(k, 8, st.shade);
        LinkBus(k, 4, st.dark);
        var a = st.accent; var ah = st.accentHighlight; var ash = st.accentShade;
        switch (st.variant)
        {
            case BlockVariant.Rail:
                SClear(); SBell(ux, uy, -6f, 4f, 5f, 5f); SPaint(st.shade, st.highlight, st.dark, Ink);
                Barrel(ux, uy, -2.5f, 1.0f, reach, a, ah, ash); Barrel(ux, uy, 2.5f, 1.0f, reach, a, ah, ash);
                SClear(); SSeg(12f, 12f, 12f + ux * (reach - 1f), 12f + uy * (reach - 1f), 0.6f); SPaint(st.emissive, None, None, None);
                Set(12, 12, st.emissiveCore);
                break;
            case BlockVariant.Mortar:
                Barrel(ux, uy, 0f, 2.6f, Mathf.Min(reach, 10f), a, ah, ash);
                SClear(); SDisc(12f, 12f, big ? 7f : 6f); SPaint(st.shade, st.highlight, st.dark, Ink);
                SClear(); SDisc(12f, 12f, 3f); SPaint(a, ah, ash, Ink);
                break;
            case BlockVariant.Cracker:
                Barrel(ux, uy, 0f, 3.2f, reach, a, ah, ash);
                SClear(); SDisc(12f, 12f, 7.2f); SPaint(st.shade, st.highlight, st.dark, Ink);
                SClear(); SDisc(12f, 12f, 3.5f); SPaint(st.emissive, st.emissiveCore, K(st.emissive, 0.7f), Ink);
                break;
            case BlockVariant.Laser:
            case BlockVariant.Ion:
            case BlockVariant.Xeno:
            {
                float len = reach - (front == 0 ? 0f : 1f);
                Barrel(ux, uy, 0f, 1.6f, len, a, ah, ash);
                if (st.variant == BlockVariant.Ion)
                    for (int j = 0; j < 2; j++)
                    {
                        float t = j == 0 ? 6.5f : 9.5f;
                        SClear(); SSeg(12f + ux * t, 12f + uy * t, 12f + ux * (t + 1.2f), 12f + uy * (t + 1.2f), 2.8f); SPaint(st.shade, st.highlight, st.dark, Ink);
                    }
                // The lens at the muzzle.
                SClear(); SDisc(12f + ux * (len - 1.5f), 12f + uy * (len - 1.5f), 2.0f); SPaint(st.emissive, st.emissiveCore, K(st.emissive, 0.75f), None);
                SClear(); SDisc(12f, 12f, big ? 6f : 5f); SPaint(st.shade, st.highlight, st.dark, Ink);
                SClear();
                if (st.variant == BlockVariant.Xeno)
                {
                    for (int y = 0; y < N; y++) for (int x = 0; x < N; x++) if (Mathf.Abs(x + 0.5f - 12f) + Mathf.Abs(y + 0.5f - 12f) <= 3.2f) SPut(x, y);
                    SPaint(st.emissive, st.emissiveCore, K(st.emissive, 0.6f), Ink);
                }
                else { SDisc(12f, 12f, 2.5f); SPaint(a, ah, ash, Ink); }
                break;
            }
            default:
                // Twin autocannon.
                Barrel(ux, uy, -2.2f, 1.0f, reach, a, ah, ash); Barrel(ux, uy, 2.2f, 1.0f, reach, a, ah, ash);
                SClear(); SDisc(12f, 12f, big ? 6.4f : 5.4f); SPaint(st.shade, st.highlight, st.dark, Ink);
                SClear(); SDisc(11f, 11f, 2f); SPaint(a, ah, ash, None);
                break;
        }
    }

    static void Missiles(ShipBlockStyle st, TileKey k)
    {
        // Launch cells, 2x2 a tile on a 12 px pitch: a battery's tiles make one cell grid.
        for (int j = 0; j < 4; j++)
        {
            int cx = j % 2 == 0 ? 6 : 18, cy = j < 2 ? 6 : 18;
            SClear(); SRect(cx - 4, cy - 4, cx + 3, cy + 3); SPaint(st.shade, st.highlight, st.dark, Ink);
            SClear(); SDisc(cx, cy, 2.2f); SPaint(st.dark, None, None, None);
            Set(cx - 1, cy - 1, st.accent); Set(cx, cy - 1, st.accentHighlight);
        }
        if (k.primary) Rect(11, 11, 12, 12, st.emissive);
    }

    static void Torpedo(ShipBlockStyle st, TileKey k)
    {
        int dir = k.facing & 6;
        float fx = FDX[dir], fy = FDY[dir];
        int front = Front(k, dir);
        LinkBus(k, 8, st.shade);
        SClear(); SBell(fx, fy, -10f, front == 0 ? 11f : 12f, 4.5f, 4.5f); SPaint(st.accent, st.accentHighlight, st.accentShade, Ink);
        SClear(); SBell(fx, fy, -5f, -4f, 5f, 5f); SPaint(st.shade, st.highlight, st.dark, None);
        SClear(); SBell(fx, fy, 1f, 2f, 5f, 5f); SPaint(st.shade, st.highlight, st.dark, None);
        if (front != 0)
        {
            SClear(); SBell(fx, fy, 8f, 12f, 3f, 3f); SPaint(Ink, None, None, None);
            SClear(); SBell(fx, fy, 9f, 10f, 1.5f, 1.5f); SPaint(st.emissive, None, None, None);
        }
    }

    static void HangarDoor(ShipBlockStyle st, TileKey k)
    {
        int dir = k.facing & 6;
        float fx = FDX[dir], fy = FDY[dir];
        LinkBus(k, 10, st.shade);
        // The launch door: a dark well opening on the facing side, hazard-striped jambs, a lit landing strip.
        SClear(); SBell(fx, fy, -7f, 12f, 8f, 8f); SPaint(Ink, None, None, None);
        SClear(); SBell(fx, fy, -6f, 12f, 6f, 6f); SPaint(new Color32(20, 34, 40, 255), None, None, None);
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float qx = x + 0.5f - 12f, qy = y + 0.5f - 12f, a = qx * fx + qy * fy, b = -qx * fy + qy * fx;
                if (a >= -6f && a <= 12f && Mathf.Abs(b) > 6f && Mathf.Abs(b) <= 8f && Mathf.FloorToInt(a + 20f) % 4 < 2) Set(x, y, Hazard);
                if (a >= -4f && a <= 11f && Mathf.Abs(b) < 0.8f && Mathf.FloorToInt(a + 20f) % 3 == 0) Set(x, y, st.emissive);
            }
    }

    static void Spinal(ShipBlockStyle st, TileKey k)
    {
        // The keel gun: a breech block and a barrel to the bow edge. Always faces ahead.
        SClear(); SRect(1, 5, 10, 18); SPaint(st.shade, st.highlight, st.dark, Ink);
        int hw = st.variant == BlockVariant.Cracker ? 4 : 3;
        SClear(); SRect(8, 12 - hw, 23, 11 + hw); SPaint(st.accent, st.accentHighlight, st.accentShade, Ink);
        if (st.variant == BlockVariant.SpinalRail) Rect(8, 11, 23, 12, st.emissive);
        else Rect(9, 11, 23, 12, st.emissiveCore);
        SClear(); SRect(19, 12 - hw - 1, 21, 11 + hw + 1); SPaint(st.shade, st.highlight, st.dark, Ink);
        Rect(3, 8, 7, 9, st.dark); Rect(3, 14, 7, 15, st.dark);
    }

    static void BallTurret(ShipBlockStyle st, TileKey k)
    {
        int dir = k.facing & 7;
        float n = (dir & 1) == 1 ? 0.70710678f : 1f, ux = FDX[dir] * n, uy = FDY[dir] * n;
        int front = Front(k, dir);
        float reach = front == 0 ? 7f : (dir & 1) == 1 ? 13f : 10.5f;
        LinkBus(k, 6, st.shade);
        var a = st.accent;
        var bc = st.accentShade; var bh = st.accentHighlight; var bs = K(a, 0.45f);
        if (st.variant == BlockVariant.Flak)
        {
            Barrel(ux, uy, -3f, 0.8f, reach - 2f, bc, bh, bs); Barrel(ux, uy, -1f, 0.8f, reach, bc, bh, bs);
            Barrel(ux, uy, 1f, 0.8f, reach, bc, bh, bs); Barrel(ux, uy, 3f, 0.8f, reach - 2f, bc, bh, bs);
        }
        else if (st.variant == BlockVariant.Pdc)
        {
            Barrel(ux, uy, 0f, 1.3f, reach, bc, bh, bs);
            for (int j = 0; j < 2; j++)
            {
                float t = j == 0 ? 6f : 8f;
                SClear(); SSeg(12f + ux * t, 12f + uy * t, 12f + ux * (t + 0.8f), 12f + uy * (t + 0.8f), 2.0f); SPaint(st.dark, None, None, None);
            }
        }
        else { Barrel(ux, uy, -1.5f, 0.7f, reach, bc, bh, bs); Barrel(ux, uy, 1.5f, 0.7f, reach, bc, bh, bs); }
        SClear(); SDisc(12f, 12f, k.primary ? 5.2f : 4.6f); SPaint(a, st.accentHighlight, st.accentShade, Ink);
        Set(10, 10, Mix(a, White, 0.8f)); Set(11, 10, st.accentHighlight);
    }

    // ---- drives ----
    static void Drive(ShipBlockStyle st, TileKey k)
    {
        int ei = k.exhaust < 4 ? k.exhaust : 2;
        float fx = EDX[ei], fy = EDY[ei];
        bool open = k.exhaust < 4 && k.e[ei] == ESpace;
        bool back = k.e[(ei + 2) & 3] == ELink;   // a drive of this system behind: a feed line through
        // The manifold: a pipe across the tile behind the bells, joined to the next drive of the system along it.
        int pa = (ei + 1) & 3, pb = (ei + 3) & 3;
        float ma = k.e[pa] == ELink ? 12.5f : 7.5f, mb = k.e[pb] == ELink ? 12.5f : 7.5f;
        float sideSign = (-fy * EDX[pa] + fx * EDY[pa]) > 0f ? 1f : -1f;   // which sign of b points at edge pa
        SClear();
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float qx = x + 0.5f - 12f, qy = y + 0.5f - 12f, a = qx * fx + qy * fy, b = -qx * fy + qy * fx;
                float lim = b * sideSign > 0f ? ma : mb;
                if (a >= -8f && a <= -3f && Mathf.Abs(b) <= lim) SPut(x, y);
            }
        SPaint(st.accentShade, st.accent, K(st.accent, 0.45f), Ink);
        if (back) { SClear(); SBell(fx, fy, -12f, -8f, 2.5f, 2.5f); SPaint(st.shade, st.highlight, st.dark, Ink); }
        if (open)
        {
            // The chamber, then the bell flaring to the open edge, its mouth glowing.
            SClear(); SBell(fx, fy, -4f, 1f, 4.5f, 4.5f); SPaint(st.shade, st.highlight, st.dark, Ink);
            SClear(); SBell(fx, fy, 0f, 12f, 4.0f, 8.5f); SPaint(st.accent, st.accentHighlight, st.accentShade, Ink);
            SClear(); SBell(fx, fy, 5f, 12f, 2.0f, 6.5f); SPaint(K(st.accent, 0.30f), None, None, None);
            SClear(); SBell(fx, fy, 10f, 12f, 4.5f, 6.5f); SPaint(st.emissive, None, None, None);
            SClear(); SBell(fx, fy, 11f, 12f, 2.5f, 5.5f); SPaint(st.emissiveCore, None, None, None);
        }
        else
        {
            // A buried drive: the propellant tank, banded.
            SClear();
            SSeg(12f - fx, 12f - fy, 12f + fx * 6f, 12f + fy * 6f, 5.2f);
            SDisc(12f - fx, 12f - fy, 5.2f); SDisc(12f + fx * 6f, 12f + fy * 6f, 5.2f);
            SPaint(st.accent, st.accentHighlight, st.accentShade, Ink);
            SClear(); SBell(fx, fy, 2f, 3f, 5.0f, 5.0f); SPaint(st.accentShade, None, None, None);
            Set(12, 12, st.emissive);
        }
    }

    // ---- power ----
    static void Reactor(ShipBlockStyle st, TileKey k)
    {
        // A power bus (glowing core line) to every tile of the reactor: one housing, conduits inside.
        LinkBus(k, 6, st.shade);
        LinkBus(k, 2, st.emissive);
        var e1 = st.emissive; var e2 = st.emissiveCore;
        if (k.primary)
        {
            SClear(); SDisc(12f, 12f, 9.2f); SPaint(st.shade, st.highlight, st.dark, Ink);
            Set(11, 4, st.highlight); Set(11, 19, st.highlight); Set(4, 11, st.highlight); Set(19, 11, st.highlight);
            switch (st.variant)
            {
                case BlockVariant.Antimatter:
                    SClear(); SDisc(8.5f, 12f, 3.8f); SPaint(e1, e2, K(e1, 0.7f), Ink);
                    SClear(); SDisc(15.5f, 12f, 3.8f); SPaint(e1, e2, K(e1, 0.7f), Ink);
                    Set(8, 11, White); Set(15, 11, White);
                    break;
                case BlockVariant.Fusion:
                    SClear(); SDisc(12f, 12f, 6.2f); SPaint(e1, e2, K(e1, 0.7f), Ink);
                    SClear(); SDisc(12f, 12f, 3.2f); SPaint(st.dark, None, None, None);
                    Set(11, 11, e2);
                    break;
                case BlockVariant.Zpe:
                case BlockVariant.ZpeLink:
                    SClear(); SDisc(12f, 12f, 6f); SPaint(new Color32(30, 20, 50, 255), None, None, Ink);
                    SClear(); SSeg(7f, 12f, 17f, 12f, 0.7f); SSeg(12f, 7f, 12f, 17f, 0.7f); SPaint(e1, None, None, None);
                    SClear(); SDisc(12f, 12f, 2f); SPaint(e2, None, None, None);
                    if (st.variant == BlockVariant.ZpeLink) { Set(18, 6, e2); Set(19, 5, e1); Set(17, 7, e1); }
                    break;
                default:
                    SClear(); SDisc(12f, 12f, 6.2f); SPaint(st.accent, st.accentHighlight, st.accentShade, Ink);
                    SClear(); SDisc(12f, 12f, 3.6f); SPaint(e1, e2, K(e1, 0.7f), Ink);
                    Rect(11, 11, 12, 12, e2);
                    break;
            }
        }
        else
        {
            // A coolant cell on the bus.
            SClear(); SDisc(12f, 12f, 5.2f); SPaint(st.accent, st.accentHighlight, st.accentShade, Ink);
            SClear(); SDisc(12f, 12f, 2.2f); SPaint(e1, None, None, None);
            Set(11, 11, e2);
        }
    }

    // ---- shields ----
    static void Shield(ShipBlockStyle st, TileKey k)
    {
        // An emitter lattice on a 12 px pitch (joined across the system); the dome on the primary.
        var ln = K(st.accent, 0.62f);
        int x0 = k.e[2] == ELink ? 0 : 5, x1 = k.e[0] == ELink ? 23 : 18;
        int y0 = k.e[3] == ELink ? 0 : 5, y1 = k.e[1] == ELink ? 23 : 18;
        Rect(x0, 5, x1, 5, ln); Rect(x0, 18, x1, 18, ln);
        Rect(5, y0, 5, y1, ln); Rect(18, y0, 18, y1, ln);
        for (int j = 0; j < 4; j++)
        {
            float nx = (j % 2 == 0 ? 5 : 18) + 0.5f, ny = (j < 2 ? 5 : 18) + 0.5f;
            SClear(); SDisc(nx, ny, 1.6f); SPaint(st.emissive, st.emissiveCore, K(st.emissive, 0.7f), Ink);
        }
        if (k.primary)
        {
            SClear(); SDisc(12f, 12f, 7.5f); SPaint(st.accentShade, st.accent, K(st.accent, 0.45f), Ink);
            SClear(); SDisc(12f, 12f, 5.2f); SPaint(st.accent, st.accentHighlight, st.accentShade, None);
            SClear(); SDisc(11f, 11f, 2.6f); SPaint(st.emissive, st.emissiveCore, st.emissive, None);
            Set(10, 10, White);
        }
        else
        {
            SClear(); SDisc(12f, 12f, 3.2f); SPaint(st.accentShade, st.accent, K(st.accent, 0.45f), Ink);
            Set(11, 11, st.emissive);
        }
    }

    // ---- sensors ----
    static void Sensor(ShipBlockStyle st, TileKey k)
    {
        // Circuit traces to the system's other tiles; the dish on the primary.
        var tr = K(st.accent, 0.60f);
        if (k.e[0] == ELink) { Rect(12, 8, 23, 8, tr); Rect(12, 16, 23, 16, tr); }
        if (k.e[2] == ELink) { Rect(0, 8, 11, 8, tr); Rect(0, 16, 11, 16, tr); }
        if (k.e[1] == ELink) { Rect(8, 12, 8, 23, tr); Rect(16, 12, 16, 23, tr); }
        if (k.e[3] == ELink) { Rect(8, 0, 8, 11, tr); Rect(16, 0, 16, 11, tr); }
        if (k.primary)
        {
            bool deep = st.variant == BlockVariant.Deep;
            float r = deep ? 8.6f : 7.2f;
            SClear(); SDisc(11f, 13f, r); SPaint(st.accent, st.accentHighlight, st.accentShade, Ink);
            SClear(); SDisc(11.5f, 13.5f, r - 2.6f); SPaint(st.accentShade, K(st.accent, 0.45f), st.accent, None);   // the bowl, lit on its far side
            if (deep) { SClear(); SDisc(11.5f, 13.5f, r - 5f); SPaint(st.accent, None, None, None); }
            SClear(); SSeg(11.5f, 13.5f, 19.5f, 4.5f, 0.75f); SPaint(st.highlight, None, None, Ink);
            SClear(); SDisc(19.5f, 4.5f, 1.8f); SPaint(st.emissive, st.emissiveCore, st.emissive, Ink);
        }
        else
        {
            SClear(); SRect(7, 7, 16, 16); SPaint(st.shade, st.highlight, st.dark, Ink);
            Rect(9, 9, 14, 14, Screen); Rect(10, 12, 13, 12, st.emissive); Set(10, 10, st.emissiveCore);
        }
    }

    static int BowlX(int y) { float dy = y + 0.5f - 12f; return 4 + Mathf.FloorToInt(dy * dy / 12f + 0.5f); }

    static void Scope(ShipBlockStyle st, TileKey k)
    {
        // Survey Scopes: a receiver dish (side on, opening to the bow, feed horn at its focus, signal arcs)
        // on the primary; telescopes through the rest, one long tube where tiles join left-right.
        LinkBus(k, 4, st.shade);
        var a = st.accent;
        if (k.primary)
        {
            SClear(); SRect(1, 9, 4, 14); SPaint(st.shade, st.highlight, st.dark, Ink);   // pedestal
            SClear();
            for (int y = 2; y <= 21; y++) { int bx = BowlX(y); SPut(bx, y); SPut(bx + 1, y); SPut(bx + 2, y); }
            SPaint(a, st.accentHighlight, st.accentShade, Ink);
            var face = Mix(a, White, 0.65f);
            for (int y = 3; y <= 20; y++) Set(BowlX(y) + 2, y, face);
            SClear(); SSeg(11.5f, 4.5f, 16.5f, 11f, 0.55f); SSeg(11.5f, 19.5f, 16.5f, 13f, 0.55f); SPaint(st.highlight, None, None, None);   // struts
            SClear(); SRect(15, 10, 17, 13); SPaint(a, st.accentHighlight, st.accentShade, Ink);   // feed horn
            Rect(16, 11, 16, 12, st.emissiveCore);
            for (int y = 10; y <= 13; y++) Set(20, y, st.emissive);   // signal arcs
            var arc = K(st.emissive, 0.7f);
            Set(21, 9, arc); Set(21, 14, arc);
            var arc2 = K(st.emissive, 0.55f);
            for (int y = 8; y <= 15; y++) Set(22, y, arc2);
        }
        else
        {
            int x0 = k.e[2] == ELink ? 0 : 3, x1 = k.e[0] == ELink ? 23 : 18;
            SClear(); SRect(9, 15, 14, 19); SPaint(st.shade, st.highlight, st.dark, Ink);   // mount
            SClear(); SRect(x0, 7, x1, 14); SPaint(a, st.accentHighlight, st.accentShade, Ink);   // the tube
            for (int x = x0; x <= x1; x++) if (x % 12 == 6) for (int y = 7; y <= 14; y++) Set(x, y, st.accentShade);   // bands
            if (k.e[0] != ELink)
            {
                SClear(); SRect(x1 + 1, 6, x1 + 2, 15); SPaint(st.shade, st.highlight, st.dark, Ink);   // the objective, glinting
                Rect(x1 + 1, 9, x1 + 1, 12, st.emissive); Set(x1 + 2, 10, st.emissiveCore);
            }
            if (k.e[2] != ELink) Rect(x0, 9, x0, 12, st.dark);
        }
    }

    static void Targeting(ShipBlockStyle st, TileKey k)
    {
        LinkBus(k, 4, st.shade);
        SClear(); SRect(4, 4, 19, 19); SPaint(st.shade, st.highlight, st.dark, Ink);
        Rect(6, 6, 17, 17, Screen);
        var g = st.emissive; var gd = K(g, 0.55f);
        SClear(); SDisc(12f, 12f, 4.6f); SRim(gd);
        Rect(7, 11, 16, 12, gd); Rect(11, 7, 12, 16, gd);
        Rect(11, 11, 12, 12, g);
        if (k.primary) { Set(14, 8, LampRed); Set(15, 8, LampRed); }
    }

    // ---- bays ----
    static void Crates(ShipBlockStyle st, TileKey k)
    {
        for (int j = 0; j < 4; j++)
        {
            int x = j % 2 == 0 ? 2 : 13, y = j < 2 ? 2 : 13;
            SClear(); SRect(x, y, x + 8, y + 8); SPaint(st.accent, st.accentHighlight, st.accentShade, Ink);
            SClear(); SSeg(x + 1, y + 1, x + 8, y + 8, 0.55f); SSeg(x + 8, y + 1, x + 1, y + 8, 0.55f); SPaint(st.accentShade, None, None, None);
        }
        if (k.primary) { Rect(10, 10, 13, 13, st.dark); Rect(11, 11, 12, 12, st.emissive); }
    }

    static void Drill(ShipBlockStyle st, TileKey k)
    {
        // Ore hoppers; the drill head points out of the hull where it can (ahead, port, starboard, astern).
        int ei = -1;
        for (int j = 0; j < 4 && ei < 0; j++)
        {
            int side = j == 0 ? 0 : j == 1 ? 3 : j == 2 ? 1 : 2;
            if (k.e[side] == ESpace) ei = side;
        }
        LinkBus(k, 8, st.shade);
        if (k.primary && ei >= 0)
        {
            float fx = EDX[ei], fy = EDY[ei];
            SClear(); SBell(fx, fy, -9f, -1f, 6f, 6f); SPaint(st.shade, st.highlight, st.dark, Ink);
            SClear(); SBell(fx, fy, -1f, 12f, 7f, 0.6f); SPaint(st.accent, st.accentHighlight, st.accentShade, Ink);
            SClear(); SBell(fx, fy, 2f, 2.8f, 6f, 6f); SBell(fx, fy, 6f, 6.8f, 6f, 6f); SPaint(st.accentShade, None, None, None);
        }
        else
        {
            SClear(); SRect(4, 4, 19, 19); SPaint(st.shade, st.highlight, st.dark, Ink);
            SClear(); SRect(6, 6, 17, 17); SPaint(st.dark, None, None, None);
            var ore = new Color32(150, 130, 110, 255); var oreD = new Color32(110, 95, 80, 255);
            Ore(8, 9, ore, oreD); Ore(11, 8, ore, oreD); Ore(14, 10, ore, oreD); Ore(9, 13, ore, oreD);
            Ore(13, 14, ore, oreD); Ore(16, 15, ore, oreD); Ore(10, 16, ore, oreD);
        }
    }

    static void Ore(int x, int y, Color32 c, Color32 d) { Set(x, y, c); Set(x + 1, y, d); }

    static void Gear(ShipBlockStyle st, TileKey k)
    {
        LinkBus(k, 6, st.shade);
        // A conveyor across every tile; the gear on the primary.
        for (int x = 0; x < N; x++)
        {
            if (k.e[2] != ELink && x < 3) continue;
            if (k.e[0] != ELink && x > 20) continue;
            Set(x, 19, st.dark); Set(x, 20, x % 3 == 0 ? st.accent : st.shade);
        }
        float r = k.primary ? 7.5f : 5.2f;
        SClear(); SDisc(12f, 10f, r);
        for (int j = 0; j < 8; j++)
        {
            float ang = j * Mathf.PI / 4f;
            SSeg(12f, 10f, 12f + Mathf.Cos(ang) * (r + 2f), 10f + Mathf.Sin(ang) * (r + 2f), 1.1f);
        }
        SPaint(st.accent, st.accentHighlight, st.accentShade, Ink);
        SClear(); SDisc(12f, 10f, r * 0.4f); SPaint(st.dark, None, None, Ink);
    }

    static void Pods(ShipBlockStyle st, TileKey k)
    {
        // A science bay (any Bay with survey / anomaly): domes over glowing samples.
        LinkBus(k, 6, st.shade);
        if (k.primary)
        {
            SClear(); SDisc(12f, 12f, 7.5f); SPaint(st.accent, st.accentHighlight, st.accentShade, Ink);
            SClear(); SDisc(12f, 12f, 5f); SPaint(new Color32(30, 70, 60, 255), None, None, None);
            SClear(); SDisc(12f, 13.5f, 3.4f); SPaint(st.emissive, st.emissiveCore, K(st.emissive, 0.7f), None);
            Set(10, 9, White);
        }
        else
        {
            for (int j = 0; j < 3; j++)
            {
                int x = j == 0 ? 7 : j == 1 ? 17 : 12, y = j < 2 ? 8 : 16;
                SClear(); SDisc(x, y, 3.2f); SPaint(st.accent, st.accentHighlight, st.accentShade, Ink);
                Set(x - 1, y - 1, st.emissive);
            }
        }
    }

    static void Hatch(ShipBlockStyle st, TileKey k)
    {
        // Construction bay: a hazard-striped hatch with a crate on the primary, a gantry through the rest.
        LinkBus(k, 6, st.dark);
        if (k.primary)
        {
            SClear(); SRect(3, 3, 20, 20); SPaint(Ink, None, None, None);
            for (int y = 4; y <= 19; y++)
                for (int x = 4; x <= 19; x++)
                    if (x < 6 || x > 17 || y < 6 || y > 17) Set(x, y, ((x + y) >> 1) % 2 == 0 ? Hazard : HazardDark);
            SClear(); SRect(7, 7, 16, 16); SPaint(st.accent, st.accentHighlight, st.accentShade, Ink);
            SClear(); SSeg(8f, 8f, 16f, 16f, 0.6f); SSeg(16f, 8f, 8f, 16f, 0.6f); SPaint(st.accentShade, None, None, None);
        }
        else
        {
            SClear(); SRect(4, 8, 19, 15); SPaint(st.accent, st.accentHighlight, st.accentShade, Ink);
            SClear();
            for (int x = 5; x < 19; x += 4) SSeg(x, 9f, x + 3, 14f, 0.5f);
            SPaint(st.accentShade, None, None, None);
        }
    }

    static void Magazine(ShipBlockStyle st, TileKey k)
    {
        // Round armoured hatches over a hazard band: volatile.
        for (int x = 0; x < N; x++)
        {
            if (k.e[2] != ELink && x < 2) continue;
            if (k.e[0] != ELink && x > 21) continue;
            for (int y = 10; y <= 13; y++) Set(x, y, ((x + y) >> 1) % 2 == 0 ? Hazard : new Color32(46, 36, 30, 255));
        }
        for (int j = 0; j < 4; j++)
        {
            float x = j % 2 == 0 ? 7f : 17f, y = j < 2 ? 5.5f : 18.5f;
            SClear(); SDisc(x, y, 3.6f); SPaint(st.accent, st.accentHighlight, st.accentShade, Ink);
            Set(Mathf.FloorToInt(x) - 1, Mathf.FloorToInt(y) - 1, st.accentHighlight);
        }
        if (k.primary) { Set(11, 11, st.emissive); Set(12, 12, st.emissive); }
    }

    // ---- command ----
    static void Consoles(ShipBlockStyle st, TileKey k)
    {
        // A console strip of screens, joined across the room; the seat on the primary.
        var a = st.accent;
        int x0 = k.e[2] == ELink ? 0 : 3, x1 = k.e[0] == ELink ? 23 : 20;
        SClear(); SRect(x0, 3, x1, 10); SPaint(st.shade, st.highlight, st.dark, Ink);
        for (int sx = 4; sx < 20; sx += 6)
        {
            Rect(sx, 5, sx + 3, 8, Screen);
            Rect(sx + 1, 6, sx + 2, 6, st.emissive); Set(sx + 1, 7, K(st.emissive, 0.6f));
        }
        if (k.e[3] == ELink) Rect(9, 0, 14, 2, st.shade);
        if (k.e[1] == ELink) Rect(9, 14, 14, 23, st.shade);
        if (k.primary)
        {
            SClear(); SDisc(12f, 17f, 4.2f); SPaint(a, Mix(a, White, 0.4f), K(a, 0.65f), Ink);
            SClear(); SDisc(12f, 17f, 1.8f); SPaint(K(a, 0.5f), None, None, None);
            if (st.variant == BlockVariant.Bridge) Rect(3, 12, 20, 12, Mix(a, White, 0.2f));
            if (st.variant == BlockVariant.FleetNet) { SClear(); SSeg(18f, 19f, 21f, 14f, 0.6f); SPaint(st.highlight, None, None, Ink); Set(21, 13, st.emissive); }
            Set(6, 16, LampGreen); Set(18, 16, LampRed);
        }
        else
        {
            Rect(4, 15, 19, 18, st.dark);
            for (int x = 5; x < 19; x += 2) Set(x, 16, x % 4 == 1 ? LampGreen : st.highlight);
        }
    }

    // ---- FTL drives ----
    static void WarpCore(ShipBlockStyle st, TileKey k)
    {
        // Coil windings: a wide band to every joined tile, wound across its length (a stripe every 3 px), so
        // a multi-tile drive is one coiled housing; a coil ring round a blue core on the primary, end-on coil
        // stacks on the rest, a plasma line through them all.
        var a = st.accent; var e1 = st.emissive; var e2 = st.emissiveCore;
        for (int i = 0; i < 4; i++)
        {
            if (k.e[i] != ELink) continue;
            bool horiz = i == 0 || i == 2;
            int x0 = i == 0 ? 12 : i == 2 ? 0 : 5, x1 = i == 0 ? 23 : i == 2 ? 11 : 18;
            int y0 = i == 1 ? 12 : i == 3 ? 0 : 5, y1 = i == 1 ? 23 : i == 3 ? 11 : 18;
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    int along = horiz ? x : y, across = horiz ? y : x;
                    bool rim = across == 5 || across == 18;
                    Set(x, y, rim ? Ink : along % 3 == 0 ? st.accentShade : across == 6 ? st.accentHighlight : a);
                }
            if (horiz) Rect(x0, 11, x1, 12, e1); else Rect(11, y0, 12, y1, e1);
        }
        if (k.primary)
        {
            bool compact = st.variant == BlockVariant.WarpCompact;
            float r = compact ? 8.0f : 9.6f;
            SClear(); SDisc(12f, 12f, r); SPaint(st.shade, st.highlight, st.dark, Ink);
            SClear();
            for (int j = 0; j < 8; j++)
            {
                float ang = j * Mathf.PI / 4f + Mathf.PI / 8f, ca = Mathf.Cos(ang), sa = Mathf.Sin(ang);
                SSeg(12f + ca * (r - 3.4f), 12f + sa * (r - 3.4f), 12f + ca * (r - 0.6f), 12f + sa * (r - 0.6f), 1.05f);
            }
            SPaint(a, st.accentHighlight, st.accentShade, None);
            SClear(); SDisc(12f, 12f, r - 4.2f); SPaint(K(a, 0.45f), None, None, Ink);
            SClear(); SDisc(12f, 12f, compact ? 2.6f : 3.4f); SPaint(e1, e2, K(e1, 0.7f), None);
            Rect(11, 11, 12, 12, e2); Set(11, 11, White);
            if (compact) { Set(6, 6, e1); Set(17, 17, e1); }
        }
        else
        {
            SClear(); SDisc(12f, 12f, 6.2f); SPaint(a, st.accentHighlight, st.accentShade, Ink);
            SClear(); SDisc(12f, 12f, 4.4f); SPaint(st.dark, None, None, None);
            SClear(); SDisc(12f, 12f, 3.2f); SPaint(a, st.accentHighlight, st.accentShade, None);
            SClear(); SDisc(12f, 12f, 1.6f); SPaint(e1, None, None, None);
        }
    }

    // ---- radiators, cloak, unknown ----
    static void Fins(ShipBlockStyle st, TileKey k)
    {
        int ei = -1;
        for (int j = 0; j < 4 && ei < 0; j++)
        {
            int side = j == 0 ? 3 : j == 1 ? 1 : j == 2 ? 0 : 2;
            if (k.e[side] == ESpace) ei = side;
        }
        bool vertical = ei < 0 || ei == 1 || ei == 3;   // fins run out toward the open side
        // One fin bank across the whole radiator: 2 px fins on a 3 px pitch (24 divides by 3, so tiles join).
        int x0 = k.e[2] == ELink ? 0 : 3, x1 = k.e[0] == ELink ? 23 : 20, y0 = k.e[3] == ELink ? 0 : 3, y1 = k.e[1] == ELink ? 23 : 20;
        SClear();
        for (int y = y0; y <= y1; y++) for (int x = x0; x <= x1; x++) if ((vertical ? x : y) % 3 != 0) SPut(x, y);
        SPaint(st.accentHighlight, Mix(st.accentHighlight, White, 0.3f), st.accent, Ink);
        // The hot root, on the side away from space.
        var hot = st.emissive; var hot2 = K(hot, 0.8f);
        bool rootAtStart = ei == 1 || ei == 0;
        if (vertical)
        {
            int ry = rootAtStart ? y0 : y1 - 1;
            for (int x = x0; x <= x1; x++) if (x % 3 != 0) { Set(x, ry, hot); Set(x, ry + 1, hot2); }
        }
        else
        {
            int rx = rootAtStart ? x0 : x1 - 1;
            for (int y = y0; y <= y1; y++) if (y % 3 != 0) { Set(rx, y, hot); Set(rx + 1, y, hot2); }
        }
    }

    static void Lens(ShipBlockStyle st, TileKey k)
    {
        SClear(); SDisc(12f, 12f, 8.2f); SPaint(new Color32(26, 20, 44, 255), None, None, Ink);
        SClear(); SDisc(12f, 12f, 6f); SRim(st.accent);
        Set(9, 9, st.emissiveCore); Set(15, 14, st.emissive); Set(12, 12, st.emissiveCore); Set(13, 8, st.emissive);
    }

    static void Generic(ShipBlockStyle st, TileKey k)
    {
        LinkBus(k, 6, st.shade);
        SClear(); SRect(5, 5, 18, 18); SPaint(st.accentShade, st.accent, K(st.accent, 0.45f), Ink);
        Rect(8, 8, 15, 15, Screen); Set(9, 9, st.emissive); Set(12, 11, st.emissive); Set(14, 14, st.emissiveCore);
    }
}
