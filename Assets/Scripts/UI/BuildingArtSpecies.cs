using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// BUILDING ART, PER SPECIES — architecture styles, full-tile footprints, and painted buildings that
// merge with their neighbours (2026-12-09)
//
// Every structure is drawn per (type, species): the SAME sprite (so a mine is recognisably a mine on
// every world) put through the species' architecture:
//
//   MATERIALS  the art's palette is remapped per species (RemapFor): the hull whites, steel, glass, pad,
//              roof and brick ramps become concrete & glass (Terrans), pearl & coral with bio-luminescent
//              glass (Aquarii), basalt & obsidian with amber crystal (Pyrothians), ice & frosted violet
//              with aurora light (Cryithn), bark & vine with leaf-glow (Sylvans). Crops, ore, heat,
//              water, plasma and the livery accents are KEPT — they are what says what a building does.
//   PLINTH     every footprint is filled to its edges: the sprite is fitted to the tile (Fit) and stands
//              on a species plinth (paving, reef, basalt with lava seams, ice, moss) with the black ink
//              outline drawn at the OUTER edge of the footprint (FinishEdges). Organic species (Aquarii,
//              Cryithn, Sylvans) round their outer corners.
//   MOTIF      small species marks on open plinth corners (lamps, pearls, crystal shards, ice shards,
//              leaf tufts) and the species CONNECTOR that bridges joined tiles (skywalk, coral tube,
//              lava causeway, ice tunnel, root).
//
// PAINTED CLASSES MERGE (Free / NodeChain / Road, plus the Storage Facility's own quarters): each cell is
// composed from an 8-neighbour mask (L R D U + the four diagonals, for inner corners) of cells holding the
// SAME TYPE — across separate pieces too, not just within one placed building (PlanetViewWindow passes a
// `joins` test over every standing building of the type, wrapped east-west). A joined side has no outline,
// the plinth runs on, the sprite's own edge ink is replaced by its interior (JoinEdges), and the connector
// crosses it; an inner corner gets the one ink texel that closes the outline.
//
// Everything is cached: base art per (type, kind); styled sprite per (type, kind, species); finished
// texture per (type, kind, species, mask, livery). Nothing is drawn per frame.
//
// The code-drawn / new / species-unique sprites are written in a tiny drawing script (BuildingArtScript.cs)
// so tools/building-preview.py can render the identical pixels offline.
// ============================================================================================
public static partial class BuildingArt
{
    // ---- Who builds here --------------------------------------------------------------------------

    /// The species whose architecture a world's buildings are drawn in: its owner's — the player's chosen
    /// species, or a rival's race (FactionAI profile). An unclaimed world (a ghost before founding) is drawn
    /// in the player's own style.
    public static int SpeciesOf(CelestialBody b)
    {
        if (b == null || b.owner == null || b.owner == FactionManager.Player) return ClampSpecies(SpeciesManager.CurrentIndex);
        var prof = FactionAI.ProfileFor(b.owner);
        return ClampSpecies(prof != null ? prof.speciesIndex : SpeciesManager.CurrentIndex);
    }

    static int ClampSpecies(int sp) => Mathf.Clamp(sp, 0, Styles.Length - 1);

    /// The species' lamp colour (window lights, beacons) — read by BuildingAnimator.
    public static Color LampColor(int sp) => Styles[ClampSpecies(sp)].lamp;
    /// The species' glow colour (cores, crystal, bio-luminescence) — read by BuildingAnimator.
    public static Color GlowColor(int sp) => Styles[ClampSpecies(sp)].glow;
    /// The style's name, for the guide and tooltips.
    public static string StyleName(int sp) => Styles[ClampSpecies(sp)].name;

    // ---- The styles --------------------------------------------------------------------------------

    sealed class Style
    {
        public string name;
        public Color32[] w, s, g, p, r, b, l;     // ramps light -> dark (r, l: 2; b: 3; others: 4)
        public Color32 ink;
        public Color32 base0, base1, base2, acc0, acc1;   // plinth: light, mid, dark, two accents
        public Color32 road0, road1, roadMark;
        public bool rounded;
        public Color lamp, glow;
    }

    static Color32 K(int r, int g, int b) => new Color32((byte)r, (byte)g, (byte)b, 255);

    // The source palette: tools/make-building-art.mjs PAL, and the code-drawn colours at the top of BuildingArt.
    static readonly Color32[] PalW = { K(246, 248, 250), K(218, 224, 232), K(172, 182, 198), K(118, 128, 148) };
    static readonly Color32[] PalS = { K(176, 192, 212), K(126, 144, 170), K(86, 100, 126), K(58, 68, 90) };
    static readonly Color32[] PalG = { K(214, 248, 255), K(128, 212, 244), K(64, 148, 206), K(38, 90, 150) };
    static readonly Color32[] PalP = { K(196, 194, 184), K(164, 162, 154), K(128, 126, 120), K(96, 94, 92) };
    static readonly Color32[] PalR = { K(232, 76, 60), K(156, 40, 40) };
    static readonly Color32[] PalB = { K(176, 104, 76), K(134, 76, 56), K(96, 54, 42) };
    static readonly Color32[] PalL = { K(255, 226, 124), K(255, 170, 64) };
    static readonly Color32 PalInk = K(22, 26, 36);

    static readonly Style[] Styles =
    {
        new Style   // 0 Terrans — concrete & glass, sharp corners, warm window light
        {
            name = "Concrete & glass",
            w = PalW, s = PalS, g = PalG, p = PalP, r = PalR, b = PalB, l = PalL, ink = PalInk,
            base0 = K(176, 176, 170), base1 = K(150, 150, 146), base2 = K(122, 122, 120), acc0 = K(196, 194, 184), acc1 = K(255, 226, 124),
            road0 = K(84, 86, 92), road1 = K(64, 66, 72), roadMark = K(250, 208, 64),
            rounded = false, lamp = new Color(1f, 0.88f, 0.5f), glow = new Color(0.5f, 0.85f, 1f)
        },
        new Style   // 1 Aquarii — pearl & coral, bio-luminescent glass, rounded
        {
            name = "Pearl & coral",
            w = new[] { K(236, 244, 238), K(200, 230, 222), K(150, 196, 190), K(92, 140, 140) },
            s = new[] { K(244, 170, 186), K(214, 118, 150), K(160, 74, 116), K(104, 46, 86) },
            g = new[] { K(210, 255, 244), K(120, 240, 214), K(52, 184, 180), K(26, 110, 128) },
            p = new[] { K(214, 200, 160), K(186, 170, 130), K(150, 136, 104), K(110, 100, 80) },
            r = new[] { K(204, 110, 200), K(140, 62, 140) },
            b = new[] { K(230, 140, 170), K(180, 96, 132), K(120, 60, 96) },
            l = new[] { K(140, 255, 226), K(80, 220, 255) },
            ink = K(12, 30, 46),
            base0 = K(96, 170, 168), base1 = K(56, 128, 134), base2 = K(34, 90, 104), acc0 = K(240, 140, 170), acc1 = K(236, 240, 226),
            road0 = K(206, 192, 156), road1 = K(170, 152, 120), roadMark = K(236, 240, 226),
            rounded = true, lamp = new Color(0.55f, 1f, 0.9f), glow = new Color(0.4f, 0.95f, 0.85f)
        },
        new Style   // 2 Pyrothians — basalt & obsidian, amber crystal, magma light, angular
        {
            name = "Basalt & crystal",
            w = new[] { K(150, 138, 132), K(118, 106, 102), K(88, 78, 76), K(60, 52, 52) },
            s = new[] { K(92, 84, 96), K(68, 60, 74), K(48, 42, 56), K(32, 28, 40) },
            g = new[] { K(255, 236, 160), K(255, 184, 80), K(232, 116, 44), K(150, 60, 30) },
            p = new[] { K(110, 96, 88), K(88, 76, 70), K(66, 56, 52), K(46, 38, 36) },
            r = new[] { K(236, 100, 44), K(170, 52, 30) },
            b = new[] { K(200, 90, 50), K(150, 60, 36), K(100, 40, 28) },
            l = new[] { K(255, 160, 60), K(255, 96, 40) },
            ink = K(18, 10, 10),
            base0 = K(92, 78, 74), base1 = K(62, 52, 52), base2 = K(40, 32, 34), acc0 = K(255, 128, 40), acc1 = K(220, 70, 30),
            road0 = K(78, 66, 64), road1 = K(54, 44, 44), roadMark = K(255, 128, 40),
            rounded = false, lamp = new Color(1f, 0.6f, 0.2f), glow = new Color(1f, 0.45f, 0.15f)
        },
        new Style   // 3 Cryithn — ice & frosted violet, aurora light, rounded and low
        {
            name = "Ice & aurora",
            w = new[] { K(240, 248, 255), K(206, 228, 248), K(156, 190, 224), K(100, 134, 180) },
            s = new[] { K(196, 186, 236), K(150, 138, 206), K(104, 92, 160), K(66, 58, 112) },
            g = new[] { K(244, 222, 255), K(206, 160, 252), K(150, 100, 228), K(84, 54, 156) },
            p = new[] { K(220, 232, 244), K(190, 206, 226), K(150, 170, 198), K(110, 128, 160) },
            r = new[] { K(120, 140, 196), K(76, 92, 140) },
            b = new[] { K(140, 160, 210), K(100, 118, 170), K(70, 84, 128) },
            l = new[] { K(220, 170, 255), K(160, 230, 255) },
            ink = K(18, 22, 48),
            base0 = K(236, 246, 255), base1 = K(200, 222, 242), base2 = K(152, 182, 216), acc0 = K(130, 160, 206), acc1 = K(206, 160, 252),
            road0 = K(206, 224, 242), road1 = K(160, 188, 220), roadMark = K(120, 150, 200),
            rounded = true, lamp = new Color(0.85f, 0.65f, 1f), glow = new Color(0.7f, 0.85f, 1f)
        },
        new Style   // 4 Sylvans — bark & vine, leaf-canopy roofs, pollen light, rounded
        {
            name = "Bark & canopy",
            w = new[] { K(232, 214, 168), K(200, 170, 120), K(156, 122, 80), K(108, 80, 52) },
            s = new[] { K(140, 200, 96), K(96, 160, 70), K(62, 118, 52), K(40, 80, 38) },
            g = new[] { K(240, 255, 190), K(196, 236, 120), K(130, 190, 76), K(76, 130, 50) },
            p = new[] { K(150, 130, 96), K(122, 104, 76), K(96, 80, 58), K(70, 58, 42) },
            r = new[] { K(120, 196, 84), K(64, 140, 56) },
            b = new[] { K(176, 120, 80), K(134, 90, 58), K(96, 62, 40) },
            l = new[] { K(255, 236, 120), K(255, 200, 90) },
            ink = K(24, 30, 16),
            base0 = K(112, 160, 74), base1 = K(80, 124, 58), base2 = K(56, 92, 42), acc0 = K(250, 220, 110), acc1 = K(240, 150, 200),
            road0 = K(146, 112, 74), road1 = K(112, 84, 56), roadMark = K(112, 170, 74),
            rounded = true, lamp = new Color(1f, 0.92f, 0.45f), glow = new Color(0.6f, 1f, 0.45f)
        },
    };

    // ---- Palette remap -----------------------------------------------------------------------------

    static readonly Dictionary<int, Color32>[] remaps = new Dictionary<int, Color32>[8];
    static int Rgb(Color32 c) => (c.r << 16) | (c.g << 8) | c.b;

    static Dictionary<int, Color32> RemapFor(int sp)
    {
        if (remaps[sp] != null) return remaps[sp];
        var st = Styles[sp];
        var m = new Dictionary<int, Color32>();
        void Ramp(Color32[] from, Color32[] to) { for (int i = 0; i < from.Length && i < to.Length; i++) m[Rgb(from[i])] = to[i]; }
        Ramp(PalW, st.w); Ramp(PalS, st.s); Ramp(PalG, st.g); Ramp(PalP, st.p);
        Ramp(PalR, st.r); Ramp(PalB, st.b); Ramp(PalL, st.l);
        m[Rgb(PalInk)] = st.ink;
        // The code-drawn palette (BuildingArt's fallback drawings) onto the same ramps. Their ground fills
        // become transparent: the plinth is the ground now.
        m[Rgb(White)] = st.w[0]; m[Rgb(LightGrey)] = st.w[2]; m[Rgb(Grey)] = st.w[3]; m[Rgb(Cream)] = st.w[1];
        m[Rgb(Concrete)] = st.p[1]; m[Rgb(Steel)] = st.s[2]; m[Rgb(Brick)] = st.b[1]; m[Rgb(Red)] = st.r[0];
        m[Rgb(Glass)] = st.g[1]; m[Rgb(K(40, 60, 96))] = st.g[3]; m[Rgb(Dark)] = st.ink; m[Rgb(DarkBrown)] = st.b[2];
        m[Rgb(Ground)] = new Color32(0, 0, 0, 0); m[Rgb(GroundDark)] = new Color32(0, 0, 0, 0);
        remaps[sp] = m;
        return m;
    }

    // ---- Base art ----------------------------------------------------------------------------------

    sealed class BaseArtEntry { public Px px; public bool png; }
    static readonly Dictionary<long, BaseArtEntry> baseArt = new Dictionary<long, BaseArtEntry>();

    // kind codes: 0/1 tile variant, 2 site, 3 slice
    const int KindSite = 2, KindSlice = 3;

    static string KindName(int kind) => kind == 0 ? "tile0" : kind == 1 ? "tile1" : kind == KindSite ? "site" : "slice";

    /// The size of a fixed / square class's site: 16 texels per cell of its authored footprint's box.
    static int SiteSize(SurfaceBuildingType t)
    {
        var info = SurfaceBuildingDatabase.Get(t);
        if (info == null || info.shape == null || info.shape.Length == 0) return 32;
        int bw = 1, bh = 1;
        foreach (var v in info.shape) { if (v.x + 1 > bw) bw = v.x + 1; if (v.y + 1 > bh) bh = v.y + 1; }
        return 16 * Mathf.Clamp(Mathf.Max(bw, bh), 1, 4);
    }

    /// The unstyled art for one kind: a drawing-script entry if there is one, else the PNG, else the
    /// code-drawn fallback. `png` says whether it already carries its own ink outline and drop shadow.
    static BaseArtEntry BaseArt(SurfaceBuildingType t, int kind)
    {
        long key = ((long)(int)t << 8) | (long)kind;
        if (baseArt.TryGetValue(key, out var e)) return e;
        int n = kind == KindSite ? SiteSize(t) : kind == KindSlice ? 48 : 16;
        e = new BaseArtEntry { px = new Px(n, n) };
        string script = ScriptFor(t, KindName(kind));
        if (script != null) RunScript(e.px, script);
        else
        {
            var tex = Resources.Load<Texture2D>(Folder + "Building_" + t + "_" + KindName(kind));
            if (tex != null && tex.isReadable && tex.width == n && tex.height == n)
            {
                var src = tex.GetPixels32();
                for (int ty = 0; ty < n; ty++)
                    for (int x = 0; x < n; x++)
                        e.px.Set(x, n - 1 - ty, src[ty * n + x]);
                e.png = true;
            }
            else if (kind == KindSite) DrawSite(t, e.px);
            else if (kind == KindSlice) DrawSlice(t, e.px);
            else DrawTile(t, e.px, kind);
        }
        baseArt[key] = e;
        return e;
    }

    /// The unstyled art for one kind AS THIS SPECIES BUILDS IT (2026-12-10): a race with an art suffix
    /// (SpeciesEconomy profile; ".sylvan") draws its own drawing-script entry where one exists
    /// ("@PlanetCapitol site.sylvan" — the Mother Tree; the Great Seedling, Great Tree, Seed Ark, Sprout
    /// Groves, Bough Hollows, Canopy Homes, Root Taps and Growth Vats), so its seats are TREES rather than
    /// re-coloured civic buildings. Everything else is the shared art (the species remap still restyles it).
    static BaseArtEntry BaseArt(SurfaceBuildingType t, int kind, int sp)
    {
        string suffix = SpeciesEconomy.ArtSuffix(sp);
        if (suffix == null) return BaseArt(t, kind);
        long key = ((long)(int)t << 8) | (long)kind | ((long)(sp + 1) << 40);
        if (baseArt.TryGetValue(key, out var e)) return e;
        string script = ScriptFor(t, KindName(kind) + suffix);
        if (script == null) e = BaseArt(t, kind);
        else
        {
            int n = kind == KindSite ? SiteSize(t) : kind == KindSlice ? 48 : 16;
            e = new BaseArtEntry { px = new Px(n, n) };
            RunScript(e.px, script);
        }
        baseArt[key] = e;
        return e;
    }

    // ---- Styled sprite: shadow stripped, remapped, outlined, fitted ---------------------------------

    static readonly Dictionary<long, Px> styled = new Dictionary<long, Px>();

    static Px StyledSprite(SurfaceBuildingType t, int kind, int sp, bool fit)
    {
        long key = ((long)(int)t << 16) | ((long)kind << 8) | ((long)sp << 4) | (fit ? 1L : 0L);
        if (styled.TryGetValue(key, out var done)) return done;
        var e = BaseArt(t, kind, sp);
        var map = RemapFor(sp);
        int n = e.px.W, m = e.px.H;
        var c = new Px(n, m);
        var wall = new bool[n * m];
        for (int y = 0; y < m; y++)
            for (int x = 0; x < n; x++)
            {
                var p = e.px.Get(x, y);
                if (p.a == 0) continue;
                // The generator's drop shadow (ink at part alpha): the plinth carries the building now.
                if (p.a < 255 && p.r <= 12 && p.g <= 14 && p.b <= 20) continue;
                if (map.TryGetValue(Rgb(p), out var q)) { if (q.a == 0) continue; c.Set(x, y, new Color32(q.r, q.g, q.b, p.a)); }
                else c.Set(x, y, p);
                wall[y * n + x] = IsWallColour(p);
            }
        // Script and code drawings have no ink of their own: outline them like the PNGs.
        if (!e.png) AutoOutline(c, Styles[sp].ink);
        Texture(c, wall, sp);
        var result = fit ? Fit(c) : c;
        styled[key] = result;
        return result;
    }

    static bool IsWallColour(Color32 p)
    {
        int k = Rgb(p);
        for (int i = 0; i < PalW.Length; i++) if (k == Rgb(PalW[i])) return true;
        return k == Rgb(White) || k == Rgb(LightGrey) || k == Rgb(Grey) || k == Rgb(Cream);
    }

    /// The species' MATERIAL on its walls (the hull-white ramp, already remapped): Terran walls stay clean;
    /// Aquarii walls carry bio-luminescent spots; Pyrothian basalt has ember veins and crystal glints;
    /// Cryithn roofs wear a snow cap and aurora glints; Sylvan walls are climbed by vines with the odd flower.
    static void Texture(Px c, bool[] wall, int sp)
    {
        if (sp == 0) return;
        var st = Styles[sp];
        int n = c.W, m = c.H;
        for (int x = 0; x < n; x++)
        {
            bool capped = false;
            for (int y = 0; y < m; y++)
            {
                if (!wall[y * n + x]) continue;
                int h = Hash(x * 7 + 3, y * 5 + 11);
                switch (sp)
                {
                    case 1: if (h % 11 == 0) c.Set(x, y, st.g[1]); break;
                    case 2: if (h % 23 == 0) c.Set(x, y, st.g[0]); else if (h % 9 == 0) c.Set(x, y, st.g[2]); break;
                    case 3:
                        if (!capped) { c.Set(x, y, st.w[0]); capped = true; }
                        else if (h % 17 == 0) c.Set(x, y, st.g[1]);
                        break;
                    case 4:
                        if (h % 31 == 0) c.Set(x, y, st.acc1);
                        else if (y * 2 >= m && h % 4 == 0) c.Set(x, y, st.s[1]);
                        else if (h % 13 == 0) c.Set(x, y, st.s[2]);
                        break;
                }
            }
        }
    }

    /// Every transparent texel touching an opaque one (4-neighbour) becomes ink.
    static void AutoOutline(Px c, Color32 ink)
    {
        int n = c.W, m = c.H;
        var mark = new bool[n * m];
        for (int y = 0; y < m; y++)
            for (int x = 0; x < n; x++)
            {
                if (c.Get(x, y).a != 0) continue;
                if (c.Get(x - 1, y).a > 0 || c.Get(x + 1, y).a > 0 || c.Get(x, y - 1).a > 0 || c.Get(x, y + 1).a > 0)
                    mark[y * n + x] = true;
            }
        for (int y = 0; y < m; y++)
            for (int x = 0; x < n; x++)
                if (mark[y * n + x]) c.Set(x, y, ink);
    }

    /// Fit the sprite to its canvas: an axis whose content spans at least 7/8 of the canvas is stretched to
    /// the full width (duplicating interior rows/columns, never the outline); a smaller one is centred and
    /// the plinth fills round it. Either way the footprint is full to its edge.
    static Px Fit(Px src)
    {
        int n = src.W, m = src.H;
        int x0 = n, y0 = m, x1 = -1, y1 = -1;
        for (int y = 0; y < m; y++)
            for (int x = 0; x < n; x++)
                if (src.Get(x, y).a > 0) { if (x < x0) x0 = x; if (x > x1) x1 = x; if (y < y0) y0 = y; if (y > y1) y1 = y; }
        if (x1 < 0) return src;
        int bw = x1 - x0 + 1, bh = y1 - y0 + 1;
        bool sx = bw * 8 >= n * 7, sy = bh * 8 >= m * 7;
        var dst = new Px(n, m);
        for (int y = 0; y < m; y++)
        {
            int ry = FitAxis(y, y0, bh, m, sy);
            if (ry < 0) continue;
            for (int x = 0; x < n; x++)
            {
                int rx = FitAxis(x, x0, bw, n, sx);
                if (rx < 0) continue;
                var p = src.Get(rx, ry);
                if (p.a > 0) dst.Set(x, y, p);
            }
        }
        return dst;
    }

    static int FitAxis(int d, int b0, int size, int n, bool stretch)
    {
        if (stretch) return b0 + Mathf.Min(size - 1, (int)((d + 0.5f) * size / n));
        int s = d - (n - size) / 2;
        return s < 0 || s >= size ? -1 : b0 + s;
    }

    // ---- The plinth, connectors and motifs -----------------------------------------------------------

    static int Hash(int x, int y)
    {
        unchecked
        {
            uint h = (uint)(x * 374761393 + y * 668265263);
            h = (h ^ (h >> 13)) * 1274126177u;
            h ^= h >> 16;
            return (int)(h & 0x7fffffffu);
        }
    }

    static Color32 PlinthTexel(Style st, int sp, int x, int y)
    {
        int h = Hash(x, y);
        switch (sp)
        {
            case 1:
                if (h % 53 == 0) return st.acc0;
                if (h % 59 == 0) return st.acc1;
                if (h % 7 == 0) return st.base0;
                if (h % 5 == 0) return st.base2;
                return st.base1;
            case 2:
                if ((x + 2 * y) % 17 == 0 && h % 3 == 0) return h % 2 == 0 ? st.acc0 : st.acc1;
                if (h % 9 == 0) return st.base0;
                if (h % 4 == 0) return st.base2;
                return st.base1;
            case 3:
                if (h % 37 == 0) return st.acc1;
                if (h % 11 == 0) return st.base2;
                if ((x - y + 64) % 7 == 0) return st.base1;
                return st.base0;
            case 4:
                if (h % 41 == 0) return st.acc0;
                if (h % 43 == 0) return st.acc1;
                if (h % 7 == 0) return st.base2;
                if (h % 3 == 0) return st.base0;
                return st.base1;
            default:
                if ((x & 7) == 0 || (y & 7) == 0) return st.base2;
                if (h % 13 == 0) return st.base0;
                return st.base1;
        }
    }

    // Mask bits, in MAP directions (+y is up = the image's top row): left, right, down, up, then the
    // four diagonals (only meaningful when both of their sides are set — see NormaliseMask).
    const int ML = 1, MR = 2, MD = 4, MU = 8, MUL = 16, MUR = 32, MDL = 64, MDR = 128;

    static int NormaliseMask(int m)
    {
        if ((m & (ML | MU)) != (ML | MU)) m &= ~MUL;
        if ((m & (MR | MU)) != (MR | MU)) m &= ~MUR;
        if ((m & (ML | MD)) != (ML | MD)) m &= ~MDL;
        if ((m & (MR | MD)) != (MR | MD)) m &= ~MDR;
        return m;
    }

    static void DrawPlinth(Px c, int sp, int mask)
    {
        var st = Styles[sp];
        int n = c.W, m = c.H;
        for (int y = 0; y < m; y++)
            for (int x = 0; x < n; x++)
                c.Set(x, y, PlinthTexel(st, sp, x, y));
        // A bevel just inside every open side: light on the lit (top/left) sides, dark on the others.
        if ((mask & MU) == 0) c.HLine(1, n - 2, 1, st.base0);
        if ((mask & ML) == 0) c.VLine(1, 1, m - 2, st.base0);
        if ((mask & MD) == 0) c.HLine(1, n - 2, m - 2, st.base2);
        if ((mask & MR) == 0) c.VLine(n - 2, 1, m - 2, st.base2);

        // Connectors across every joined side, so a merged block reads as one structure: a low utility
        // run (pipe, root, lava channel) along the middle of each joined side, under the sprite.
        int mid = n / 2;
        if ((mask & ML) != 0) Connector(c, st, sp, 0, mid - 1, mid, mid);
        if ((mask & MR) != 0) Connector(c, st, sp, mid - 1, mid - 1, n - 1, mid);
        if ((mask & MU) != 0) Connector(c, st, sp, mid - 1, 0, mid, mid);
        if ((mask & MD) != 0) Connector(c, st, sp, mid - 1, mid - 1, mid, m - 1);

        // Species marks on the two outer corners that are fully open.
        if ((mask & (ML | MU)) == 0) Motif(c, st, sp, 2, 2);
        if ((mask & (MR | MD)) == 0) Motif(c, st, sp, n - 5, m - 5);
    }

    /// The species' connector over the box (x0,y0)-(x1,y1) inclusive: a two-texel utility run in the
    /// plinth's own dark tone, with the species' glow (lava, bio-light, aurora, sap) in it.
    static void Connector(Px c, Style st, int sp, int x0, int y0, int x1, int y1)
    {
        c.Rect(x0, y0, x1 - x0 + 1, y1 - y0 + 1, st.base2);
        Color32 glow = sp == 2 ? st.acc0 : sp == 1 ? st.g[2] : sp == 3 ? st.acc0 : sp == 4 ? K(120, 86, 52) : st.s[2];
        if (x1 - x0 >= y1 - y0) c.HLine(x0, x1, y0, glow); else c.VLine(x0, y0, y1, glow);
    }

    static void Motif(Px c, Style st, int sp, int x, int y)
    {
        switch (sp)
        {
            case 1: c.Disc(x + 1, y + 1, 1, st.acc1); c.Set(x, y, st.w[0]); c.Set(x + 2, y + 2, st.acc0); break;
            case 2: c.Set(x + 1, y, st.g[0]); c.VLine(x + 1, y + 1, y + 2, st.g[1]); c.Set(x, y + 2, st.g[2]); c.Set(x + 2, y + 2, st.g[2]); break;
            case 3: c.VLine(x + 1, y, y + 2, st.w[0]); c.Set(x, y + 2, st.w[2]); c.Set(x + 2, y + 2, st.g[1]); break;
            case 4: c.Set(x, y + 1, st.s[0]); c.Set(x + 1, y, st.s[0]); c.Set(x + 2, y + 1, st.s[2]); c.Set(x + 1, y + 1, st.acc0); break;
            default: c.Set(x + 1, y + 1, st.s[2]); c.Set(x + 1, y, st.l[0]); break;
        }
    }

    /// The joined sides lose the sprite's own edge ink: the two edge texels take the interior colour two in,
    /// so a box-shaped building runs straight on into its neighbour. A texel whose interior is ink too (a
    /// roof line running along the edge) keeps its ink, so outlines that run ALONG the join continue.
    static void JoinEdges(Px s, int mask, Color32 ink)
    {
        int n = s.W, m = s.H;
        for (int i = 0; i < m; i++)
        {
            if ((mask & ML) != 0) Extend(s, 0, i, 1, i, 2, i, ink);
            if ((mask & MR) != 0) Extend(s, n - 1, i, n - 2, i, n - 3, i, ink);
        }
        for (int i = 0; i < n; i++)
        {
            if ((mask & MU) != 0) Extend(s, i, 0, i, 1, i, 2, ink);
            if ((mask & MD) != 0) Extend(s, i, m - 1, i, m - 2, i, m - 3, ink);
        }
    }

    static void Extend(Px s, int ex, int ey, int bx, int by, int ix, int iy, Color32 ink)
    {
        var e = s.Get(ex, ey);
        var inner = s.Get(ix, iy);
        if (e.a == 0 || inner.a == 0) return;
        if (!SameRgb(e, ink) || SameRgb(inner, ink)) return;
        s.Set(ex, ey, inner);
        if (s.Get(bx, by).a > 0) s.Set(bx, by, inner);
    }

    static bool SameRgb(Color32 a, Color32 b) => a.r == b.r && a.g == b.g && a.b == b.b;

    /// Over: src onto dst (dst opaque), straight alpha.
    static void Over(Px dst, Px src)
    {
        for (int y = 0; y < dst.H; y++)
            for (int x = 0; x < dst.W; x++)
            {
                var p = src.Get(x, y);
                if (p.a == 0) continue;
                if (p.a == 255) { dst.Set(x, y, p); continue; }
                var q = dst.Get(x, y);
                float k = p.a / 255f;
                dst.Set(x, y, new Color32((byte)(q.r + (p.r - q.r) * k), (byte)(q.g + (p.g - q.g) * k), (byte)(q.b + (p.b - q.b) * k), 255));
            }
    }

    /// The black outline at the OUTER edge of the footprint, organic corners rounded, inner corners closed.
    static void FinishEdges(Px c, int sp, int mask)
    {
        var st = Styles[sp];
        int n = c.W, m = c.H;
        if ((mask & MU) == 0) c.HLine(0, n - 1, 0, st.ink);
        if ((mask & MD) == 0) c.HLine(0, n - 1, m - 1, st.ink);
        if ((mask & ML) == 0) c.VLine(0, 0, m - 1, st.ink);
        if ((mask & MR) == 0) c.VLine(n - 1, 0, m - 1, st.ink);
        if (st.rounded)
        {
            var clear = new Color32(0, 0, 0, 0);
            if ((mask & (ML | MU)) == 0) { c.Set(0, 0, clear); c.Set(1, 1, st.ink); }
            if ((mask & (MR | MU)) == 0) { c.Set(n - 1, 0, clear); c.Set(n - 2, 1, st.ink); }
            if ((mask & (ML | MD)) == 0) { c.Set(0, m - 1, clear); c.Set(1, m - 2, st.ink); }
            if ((mask & (MR | MD)) == 0) { c.Set(n - 1, m - 1, clear); c.Set(n - 2, m - 2, st.ink); }
        }
        // Inner corners: both sides joined, the diagonal not — the one texel where two outlines meet.
        if ((mask & (ML | MU)) == (ML | MU) && (mask & MUL) == 0) c.Set(0, 0, st.ink);
        if ((mask & (MR | MU)) == (MR | MU) && (mask & MUR) == 0) c.Set(n - 1, 0, st.ink);
        if ((mask & (ML | MD)) == (ML | MD) && (mask & MDL) == 0) c.Set(0, m - 1, st.ink);
        if ((mask & (MR | MD)) == (MR | MD) && (mask & MDR) == 0) c.Set(n - 1, m - 1, st.ink);
    }

    /// One finished footprint image: plinth, connectors and motifs, the fitted sprite (its joined edges
    /// opened), then the edge ink.
    static Px Compose(SurfaceBuildingType t, int kind, int sp, int mask)
    {
        var sprite = StyledSprite(t, kind, sp, true);
        var c = new Px(sprite.W, sprite.H);
        DrawPlinth(c, sp, mask);
        Px top = sprite;
        if ((mask & (ML | MR | MU | MD)) != 0)
        {
            top = new Px(sprite.W, sprite.H);
            for (int y = 0; y < sprite.H; y++) for (int x = 0; x < sprite.W; x++) top.Set(x, y, sprite.Get(x, y));
            JoinEdges(top, mask, Styles[sp].ink);
        }
        Over(c, top);
        FinishEdges(c, sp, mask);
        return c;
    }

    // ---- Roads: an autotiled network ---------------------------------------------------------------

    static bool RoadAt(int x, int y, int mask)
    {
        bool core = x >= 5 && x <= 10 && y >= 5 && y <= 10;
        if ((mask & (ML | MR | MU | MD)) == 0)
            return (x * 2 - 15) * (x * 2 - 15) + (y * 2 - 15) * (y * 2 - 15) <= 120;   // a lone tile: a round plaza
        if (core) return true;
        if ((mask & ML) != 0 && x <= 10 && y >= 5 && y <= 10) return true;
        if ((mask & MR) != 0 && x >= 5 && y >= 5 && y <= 10) return true;
        if ((mask & MU) != 0 && y <= 10 && x >= 5 && x <= 10) return true;
        if ((mask & MD) != 0 && y >= 5 && x >= 5 && x <= 10) return true;
        return false;
    }

    static Px DrawRoad(int sp, int mask)
    {
        var st = Styles[sp];
        var c = new Px(16, 16);
        for (int y = 0; y < 16; y++)
            for (int x = 0; x < 16; x++)
            {
                if (!RoadAt(x, y, mask)) continue;
                // The band's own edge (not where it runs off a joined side) is inked.
                bool edge = false;
                for (int k = 0; k < 4 && !edge; k++)
                {
                    int nx = x + (k == 0 ? -1 : k == 1 ? 1 : 0), ny = y + (k == 2 ? -1 : k == 3 ? 1 : 0);
                    if (nx < 0 || ny < 0 || nx > 15 || ny > 15) continue;
                    if (!RoadAt(nx, ny, mask)) edge = true;
                }
                Color32 col = edge ? st.ink : (x == 5 || x == 10 || y == 5 || y == 10) ? st.road1 : st.road0;
                if (!edge && (Hash(x, y) % 17 == 0)) col = st.road1;
                c.Set(x, y, col);
            }
        // Centre markings along each joined run: dashes (Terran lane paint, shell, lava seam, ruts, grass).
        for (int i = 0; i < 16; i++)
        {
            bool dash = (i & 3) < 2;
            if (!dash) continue;
            if (((mask & ML) != 0 && i <= 7) || ((mask & MR) != 0 && i >= 8)) { if (c.Get(i, 7).a > 0 && !SameRgb(c.Get(i, 7), st.ink)) c.Set(i, 7, st.roadMark); }
            if (((mask & MU) != 0 && i <= 7) || ((mask & MD) != 0 && i >= 8)) { if (c.Get(7, i).a > 0 && !SameRgb(c.Get(7, i), st.ink)) c.Set(7, i, st.roadMark); }
        }
        return c;
    }

    // ---- The Interstate Highway (2026-12-14, transport plan) ---------------------------------------------
    // The road's art, wider: a 10-texel band (3..12) instead of 6, darker asphalt (the style's road1) with
    // road0 shoulders, a solid double centre line in the species' marking colour and dashed lane lines —
    // so a player can tell the fast road from the ordinary one at a glance. Joins like a road (4-neighbour).
    static bool InterstateAt(int x, int y, int mask)
    {
        bool core = x >= 3 && x <= 12 && y >= 3 && y <= 12;
        if ((mask & (ML | MR | MU | MD)) == 0)
            return (x * 2 - 15) * (x * 2 - 15) + (y * 2 - 15) * (y * 2 - 15) <= 180;   // a lone tile: a round interchange
        if (core) return true;
        if ((mask & ML) != 0 && x <= 12 && y >= 3 && y <= 12) return true;
        if ((mask & MR) != 0 && x >= 3 && y >= 3 && y <= 12) return true;
        if ((mask & MU) != 0 && y <= 12 && x >= 3 && x <= 12) return true;
        if ((mask & MD) != 0 && y >= 3 && x >= 3 && x <= 12) return true;
        return false;
    }

    static Px DrawInterstate(int sp, int mask)
    {
        var st = Styles[sp];
        var c = new Px(16, 16);
        for (int y = 0; y < 16; y++)
            for (int x = 0; x < 16; x++)
            {
                if (!InterstateAt(x, y, mask)) continue;
                bool edge = false;
                for (int k = 0; k < 4 && !edge; k++)
                {
                    int nx = x + (k == 0 ? -1 : k == 1 ? 1 : 0), ny = y + (k == 2 ? -1 : k == 3 ? 1 : 0);
                    if (nx < 0 || ny < 0 || nx > 15 || ny > 15) continue;
                    if (!InterstateAt(nx, ny, mask)) edge = true;
                }
                bool shoulder = x == 3 || x == 12 || y == 3 || y == 12;
                Color32 col = edge ? st.ink : shoulder ? st.road0 : st.road1;
                if (!edge && !shoulder && (Hash(x, y) % 23 == 0)) col = st.road0;
                c.Set(x, y, col);
            }
        bool horiz = (mask & (ML | MR)) != 0, vert = (mask & (MU | MD)) != 0;
        for (int i = 0; i < 16; i++)
        {
            bool dash = (i & 3) < 2;
            if (horiz && (((mask & ML) != 0 && i <= 8) || ((mask & MR) != 0 && i >= 7)))
            {
                // the solid double centre line, then a dashed lane line in each carriageway
                foreach (int row in new[] { 7, 8 }) if (Paintable(c, st, i, row)) c.Set(i, row, st.roadMark);
                if (dash) foreach (int row in new[] { 5, 10 }) if (Paintable(c, st, i, row)) c.Set(i, row, st.road0);
            }
            if (vert && (((mask & MU) != 0 && i <= 8) || ((mask & MD) != 0 && i >= 7)))
            {
                foreach (int col in new[] { 7, 8 }) if (Paintable(c, st, col, i)) c.Set(col, i, st.roadMark);
                if (dash) foreach (int col in new[] { 5, 10 }) if (Paintable(c, st, col, i)) c.Set(col, i, st.road0);
            }
        }
        return c;
    }

    static bool Paintable(Px c, Style st, int x, int y) => c.Get(x, y).a > 0 && !SameRgb(c.Get(x, y), st.ink);

    static Texture2D InterstateTile(int sp, int mask)
    {
        mask &= ML | MR | MU | MD;
        long key = TexKey(SurfaceBuildingType.Interstate, 4, sp, mask, null);
        if (styledTex.TryGetValue(key, out var tex) && tex != null) return tex;
        return Finish(key, DrawInterstate(sp, mask), null, "BuildingArt_Interstate_s" + sp + "_m" + mask);
    }

    // ---- Cached finished textures --------------------------------------------------------------------

    static readonly Dictionary<long, Texture2D> styledTex = new Dictionary<long, Texture2D>();

    // kind codes for the texture key: 0/1 painted variant, 2 site, 3 slice, 4 road, 5 storage join, 6 storage card
    static long TexKey(SurfaceBuildingType t, int kind, int sp, int mask, Color? livery)
    {
        long liv = 0x1000000L;   // "no livery"
        if (livery.HasValue) { Color32 lc = livery.Value; liv = Rgb(lc); }
        return ((long)(int)t << 48) | ((long)kind << 44) | ((long)sp << 40) | ((long)(mask & 0xff) << 32) | liv;
    }

    static Texture2D Finish(long key, Px c, Color? livery, string name)
    {
        if (livery.HasValue) ApplyLivery(c, livery.Value);
        var tex = c.Tex(name);
        styledTex[key] = tex;
        return tex;
    }

    static void ApplyLivery(Px c, Color livery)
    {
        Color32 lc = livery;
        var dark = new Color32((byte)(lc.r * 0.62f), (byte)(lc.g * 0.62f), (byte)(lc.b * 0.62f), 255);
        for (int y = 0; y < c.H; y++)
            for (int x = 0; x < c.W; x++)
            {
                var p = c.Get(x, y);
                if (p.a == 0) continue;
                if (SameRgb(p, AccentKey)) c.Set(x, y, new Color32(lc.r, lc.g, lc.b, p.a));
                else if (SameRgb(p, AccentKeyDark)) c.Set(x, y, new Color32(dark.r, dark.g, dark.b, p.a));
            }
    }

    static Texture2D PaintedTile(SurfaceBuildingType t, int variant, int sp, int mask, Color? livery)
    {
        mask = NormaliseMask(mask);
        long key = TexKey(t, variant & 1, sp, mask, livery);
        if (styledTex.TryGetValue(key, out var tex) && tex != null) return tex;
        return Finish(key, Compose(t, variant & 1, sp, mask), livery, "BuildingArt_" + t + "_s" + sp + "_m" + mask);
    }

    static Texture2D RoadTile(int sp, int mask, Color? livery)
    {
        mask &= ML | MR | MU | MD;
        long key = TexKey(SurfaceBuildingType.Road, 4, sp, mask, null);
        if (styledTex.TryGetValue(key, out var tex) && tex != null) return tex;
        return Finish(key, DrawRoad(sp, mask), null, "BuildingArt_Road_s" + sp + "_m" + mask);
    }

    static Texture2D StyledSite(SurfaceBuildingType t, int sp, Color? livery)
    {
        long key = TexKey(t, KindSite, sp, 0, livery);
        if (styledTex.TryGetValue(key, out var tex) && tex != null) return tex;
        return Finish(key, Compose(t, KindSite, sp, 0), livery, "BuildingArt_" + t + "_site_s" + sp);
    }

    /// The nine-slice (storage), remapped but not fitted — it is already a whole wall-to-wall building.
    static Texture2D StyledSlice(SurfaceBuildingType t, int sp, Color? livery)
    {
        long key = TexKey(t, KindSlice, sp, 0, livery);
        if (styledTex.TryGetValue(key, out var tex) && tex != null) return tex;
        var src = StyledSprite(t, KindSlice, sp, false);
        var c = new Px(src.W, src.H);
        DrawPlinth(c, sp, 0);
        Over(c, src);
        return Finish(key, c, livery, "BuildingArt_" + t + "_slice_s" + sp);
    }

    /// The Storage Facility's joined quarters (see JoinedTile), cut from the styled slice.
    static Texture2D StyledJoined(SurfaceBuildingType t, int sp, int mask4, Color? livery)
    {
        long key = TexKey(t, 5, sp, mask4, livery);
        if (styledTex.TryGetValue(key, out var tex) && tex != null) return tex;
        var src = StyledSprite(t, KindSlice, sp, false);
        var full = new Px(48, 48);
        DrawPlinth(full, sp, 0);
        Over(full, src);
        bool l = (mask4 & 1) != 0, r = (mask4 & 2) != 0, d = (mask4 & 4) != 0, u = (mask4 & 8) != 0;
        var dst = new Px(16, 16);
        for (int qy = 0; qy < 2; qy++)
            for (int qx = 0; qx < 2; qx++)
            {
                int col = qx == 0 ? (l ? 1 : 0) : (r ? 1 : 2);
                int row = qy == 0 ? (u ? 1 : 0) : (d ? 1 : 2);
                for (int y = 0; y < 8; y++)
                    for (int x = 0; x < 8; x++)
                        dst.Set(qx * 8 + x, qy * 8 + y, full.Get(col * 16 + qx * 8 + x, row * 16 + qy * 8 + y));
            }
        return Finish(key, dst, livery, "BuildingArt_" + t + "_join" + mask4 + "_s" + sp);
    }

    // ---- Public API ------------------------------------------------------------------------------------

    /// Is this class painted tile by tile (and so merges with its neighbours)?
    public static bool IsPainted(SurfaceBuildingType t)
    {
        if (t == SurfaceBuildingType.Road || t == SurfaceBuildingType.Interstate || t == SurfaceBuildingType.StorageFacility) return true;
        var info = SurfaceBuildingDatabase.Get(t);
        var mode = info != null ? info.drawMode : BuildDrawMode.Free;
        return mode != BuildDrawMode.Fixed && mode != BuildDrawMode.Square && mode != BuildDrawMode.Rectangle;
    }

    /// The build-menu card in a species' style.
    public static Texture2D CardArt(SurfaceBuildingType t, Color? livery, int species)
    {
        int sp = ClampSpecies(species);
        if (t == SurfaceBuildingType.Road) return RoadTile(sp, ML | MR, null);
        if (t == SurfaceBuildingType.Interstate) return InterstateTile(sp, ML | MR);   // 2026-12-14
        if (t == SurfaceBuildingType.StorageFacility)
        {
            long key = TexKey(t, 6, sp, 0, livery);
            if (styledTex.TryGetValue(key, out var tex) && tex != null) return tex;
            var src = StyledSprite(t, KindSlice, sp, false);
            var full = new Px(48, 48);
            DrawPlinth(full, sp, 0);
            Over(full, src);
            var dst = new Px(32, 32);
            for (int y = 0; y < 16; y++)
                for (int x = 0; x < 16; x++)
                {
                    dst.Set(x, y, full.Get(x, y)); dst.Set(x + 16, y, full.Get(x + 32, y));
                    dst.Set(x, y + 16, full.Get(x, y + 32)); dst.Set(x + 16, y + 16, full.Get(x + 32, y + 32));
                }
            return Finish(key, dst, livery, "BuildingArt_StorageCard_s" + sp);
        }
        var info = SurfaceBuildingDatabase.Get(t);
        var mode = info != null ? info.drawMode : BuildDrawMode.Free;
        if (mode == BuildDrawMode.Fixed || mode == BuildDrawMode.Square) return StyledSite(t, sp, livery);
        if (mode == BuildDrawMode.Rectangle) return StyledSlice(t, sp, livery);
        return PaintedTile(t, 0, sp, 0, livery);
    }

    /// One cell of a footprint in the world's species style: the texture and its uv slice. Painted classes
    /// merge with every neighbouring cell that is in `cells` or that `joins` says holds the same type
    /// (east-west wrapped by `mapW`). With `mapH` given and the grid a cube-sphere atlas, each side's
    /// neighbour is the TRUE one (SphereGrid.Offset, across a face seam), so a road leaving a face joins
    /// the road on the next face and two cells merely side by side in the atlas picture do not join.
    public static Texture2D StyledCellArt(SurfaceBuildingType t, ICollection<Vector2Int> cells, Vector2Int cell, out Rect uv,
                                          Color? livery, int species, System.Func<Vector2Int, bool> joins, int mapW, int mapH = 0)
    {
        int sp = ClampSpecies(species);
        uv = new Rect(0, 0, 1, 1);
        if (IsPainted(t))
        {
            int mask = 0;
            if (Has(cells, joins, cell, -1, 0, mapW, mapH)) mask |= ML;
            if (Has(cells, joins, cell, 1, 0, mapW, mapH)) mask |= MR;
            if (Has(cells, joins, cell, 0, -1, mapW, mapH)) mask |= MD;
            if (Has(cells, joins, cell, 0, 1, mapW, mapH)) mask |= MU;
            if (t == SurfaceBuildingType.Road) return RoadTile(sp, mask, livery);
            if (t == SurfaceBuildingType.Interstate) return InterstateTile(sp, mask);   // 2026-12-14
            if (t == SurfaceBuildingType.StorageFacility) return StyledJoined(t, sp, mask, livery);
            if (Has(cells, joins, cell, -1, 1, mapW, mapH)) mask |= MUL;
            if (Has(cells, joins, cell, 1, 1, mapW, mapH)) mask |= MUR;
            if (Has(cells, joins, cell, -1, -1, mapW, mapH)) mask |= MDL;
            if (Has(cells, joins, cell, 1, -1, mapW, mapH)) mask |= MDR;
            return PaintedTile(t, Variant(cell), sp, mask, livery);
        }

        var info = SurfaceBuildingDatabase.Get(t);
        var mode = info != null ? info.drawMode : BuildDrawMode.Free;
        if (cells == null || cells.Count == 0) return PaintedTile(t, Variant(cell), sp, 0, livery);

        if (mode == BuildDrawMode.Rectangle)
        {
            bool l = cells.Contains(new Vector2Int(cell.x - 1, cell.y)), r = cells.Contains(new Vector2Int(cell.x + 1, cell.y));
            bool d = cells.Contains(new Vector2Int(cell.x, cell.y - 1)), u = cells.Contains(new Vector2Int(cell.x, cell.y + 1));
            int col = !l ? 0 : !r ? 2 : 1;
            int row = !d ? 0 : !u ? 2 : 1;
            uv = new Rect(col / 3f, row / 3f, 1f / 3f, 1f / 3f);
            return StyledSlice(t, sp, livery);
        }

        int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;
        foreach (var c in cells)
        {
            if (c.x < minX) minX = c.x; if (c.y < minY) minY = c.y;
            if (c.x > maxX) maxX = c.x; if (c.y > maxY) maxY = c.y;
        }
        var site = StyledSite(t, sp, livery);
        if (mode == BuildDrawMode.Square)
        {
            int qx = Mod(cell.x - minX, 2), qy = Mod(cell.y - minY, 2);
            uv = new Rect(qx * 0.5f, qy * 0.5f, 0.5f, 0.5f);
            return site;
        }
        // Fixed. A footprint wrapped across the date line has a huge box: fall back to a tile.
        int bw = maxX - minX + 1, bh = maxY - minY + 1;
        if (bw > 4 || bh > 4) return PaintedTile(t, Variant(cell), sp, 0, livery);
        int sw = Mathf.Max(1, site.width / 16), sh = Mathf.Max(1, site.height / 16);
        int cx = Mathf.Clamp(cell.x - minX, 0, sw - 1), cy = Mathf.Clamp(cell.y - minY, 0, sh - 1);
        uv = new Rect(cx / (float)sw, cy / (float)sh, 1f / sw, 1f / sh);
        return site;
    }

    static bool Has(ICollection<Vector2Int> cells, System.Func<Vector2Int, bool> joins, Vector2Int cell, int dx, int dy, int mapW, int mapH)
    {
        if (mapH > 0 && SphereGrid.IsCube(mapW, mapH))
        {
            // Cube-sphere: the true neighbour, across a face seam if need be; no east-west wrap.
            if (!SphereGrid.Offset(mapW, mapH, cell.x, cell.y, dx, dy, out int ox, out int oy)) return false;
            var on = new Vector2Int(ox, oy);
            return (cells != null && cells.Contains(on)) || (joins != null && joins(on));
        }
        int x = cell.x + dx, y = cell.y + dy;
        var n = new Vector2Int(x, y);
        if (cells != null && cells.Contains(n)) return true;
        if (mapW > 0)
        {
            var wn = new Vector2Int(Mod(x, mapW), y);
            if (wn.x != x && cells != null && cells.Contains(wn)) return true;
        }
        return joins != null && joins(n);
    }
}
