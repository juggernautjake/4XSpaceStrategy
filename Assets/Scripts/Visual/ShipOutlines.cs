using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

// ============================================================================================
// FAR-SHIP MARKERS FROM THE DESIGNER (2026-12-18, docs/sphere-surface-questions.md Q14)
//
// "Ship markers may become the ship's outline from the designer, plus a separate size-class symbol
//  (corvette ... battleship and beyond)." [Jacob]
//
// THE OUTLINE. A ship built to a design carries its layout (Unit.designLayout -> Unit.BuiltDesign). Every
// painted tile, on every layer of the lattice, is projected onto the plan (x, y) — the top-down
// silhouette. That mask is turned BOW-UP (the designer draws the bow to the right; the role glyphs it
// replaces all point up, and the markers do not rotate), fitted to at most FitCells texels along its long
// axis (an integer blow-up for a small hull, an OR-downsample for a big one, so a thin spar never vanishes),
// and drawn as:
//   - the RING — mask texels within RingOf texels of empty space — solid white (tinted to the owner's
//     colour by the RawImage, like the role glyphs);
//   - the interior — the rest of the mask — faint white (InteriorAlpha);
//   - a one-texel dark HALO around the outside, so it reads over a bright planet or star.
// One texture per distinct layout string, built once and cached; the per-ship lookup is a reference
// compare on a weak table, so a frame allocates nothing. Textures are at most (FitCells + 2)² = 18².
//
// THE SIZE-CLASS SYMBOL. One small insignia per hull SIZE class, drawn under the outline at the role
// glyphs' 2-units-per-texel. Rank-insignia logic, read left to right as "bigger":
//   Squadron (fighter / bomber)              a dot
//   Light   (hull size <= 2: scout, corvette, science)       one chevron
//   Medium  (<= 5: construction, cargo, missile boat, gunship) two chevrons
//   Destroyer (<= 11)                        three chevrons
//   Cruiser (<= 22)                          one bar
//   Battleship (<= 36)                       two bars
//   Dreadnought (<= 49)                      three bars
//   Titan (bigger)                           a diamond between two bars
// The class comes from the HULL's base size (DesignBalance HullBalance.size), so a balance-file hull of a
// new name still lands in the right band.
//
// A ship with no design (a catalogue ship, or a layout that will not read) gets null from For(): the
// caller keeps the old role glyph (ShipGlyphs).
// ============================================================================================
public static class ShipOutlines
{
    /// Long-axis texels of the outline's content (the texture adds a 1-texel halo each side): 16 + 2 = the
    /// role glyph's 18 units at one canvas unit per texel.
    public const int FitCells = 16;
    /// Canvas units per texel: the outline, and the size symbol (the role glyphs' TexelScale).
    public const float OutlineUnitsPerTexel = 1f, SymbolUnitsPerTexel = 2f;
    const byte InteriorAlpha = 64;

    public enum SizeClass { Squadron, Light, Medium, Destroyer, Cruiser, Battleship, Dreadnought, Titan }

    public sealed class Entry
    {
        public Texture2D outline;
        public Texture2D symbol;
        public SizeClass sizeClass;
        /// Display sizes in canvas units (texture size x units per texel).
        public Vector2 outlineUnits, symbolUnits;
    }

    // ---- the per-ship lookup: no allocation once a ship has its slot ----

    sealed class Slot
    {
        public string layoutRef, nameRef;
        public int libVersion = -1;
        public bool resolved;
        public Entry entry;
    }

    static readonly ConditionalWeakTable<Unit, Slot> slots = new ConditionalWeakTable<Unit, Slot>();
    static readonly ConditionalWeakTable<Unit, Slot>.CreateValueCallback NewSlot = _ => new Slot();
    static readonly Dictionary<string, Entry> byLayout = new Dictionary<string, Entry>();
    static readonly Dictionary<SizeClass, Texture2D> symbols = new Dictionary<SizeClass, Texture2D>();

    /// The outline + size symbol for this ship's design, or null (no design: use the role glyph).
    public static Entry For(Unit u)
    {
        if (u == null || !u.FromDesign) return null;
        var slot = slots.GetValue(u, NewSlot);
        bool hasLayout = !string.IsNullOrEmpty(u.designLayout);
        if (slot.resolved && ReferenceEquals(slot.layoutRef, u.designLayout)
            && (hasLayout || (ReferenceEquals(slot.nameRef, u.designName) && slot.libVersion == ShipDesignLibrary.Version)))
            return slot.entry;

        slot.resolved = true;
        slot.layoutRef = u.designLayout;
        slot.nameRef = u.designName;
        slot.libVersion = ShipDesignLibrary.Version;
        slot.entry = null;

        ShipDesign d;
        try { d = u.BuiltDesign; } catch { d = null; }
        if (d == null || d.parts == null || d.parts.Count == 0) return null;
        string key = hasLayout ? u.designLayout : d.LayoutSnapshot();
        if (!byLayout.TryGetValue(key, out var e))
        {
            e = Build(d);
            byLayout[key] = e;   // null too: a layout that will not draw is not retried every frame
        }
        slot.entry = e;
        return e;
    }

    /// The size class of a hull id (DesignBalance), by its base size.
    public static SizeClass ClassOf(string hullId)
    {
        var h = DesignBalance.Hull(hullId);
        if (h == null) return SizeClass.Light;
        if (h.squadron) return SizeClass.Squadron;
        int s = h.size;
        if (s <= 2) return SizeClass.Light;
        if (s <= 5) return SizeClass.Medium;
        if (s <= 11) return SizeClass.Destroyer;
        if (s <= 22) return SizeClass.Cruiser;
        if (s <= 36) return SizeClass.Battleship;
        if (s <= 49) return SizeClass.Dreadnought;
        return SizeClass.Titan;
    }

    // ---- building an outline ----

    static Entry Build(ShipDesign d)
    {
        // Plan-view mask: every tile of every layer.
        int x0 = int.MaxValue, y0 = int.MaxValue, x1 = int.MinValue, y1 = int.MinValue;
        foreach (var p in d.parts)
        {
            if (p == null || string.IsNullOrEmpty(p.id)) continue;
            if (p.x < x0) x0 = p.x; if (p.x > x1) x1 = p.x;
            if (p.y < y0) y0 = p.y; if (p.y > y1) y1 = p.y;
        }
        if (x0 > x1 || y0 > y1) return null;

        // Bow-up: texture column = starboard offset (y - y0, starboard to the right as seen from above with
        // the bow up), texture row (bottom-up) = distance from the stern (x - x0), so the bow is at the top.
        int sw = y1 - y0 + 1, sh = x1 - x0 + 1;
        if (sw > 256 || sh > 256) return null;   // not a canvas design; never expected
        var src = new bool[sw, sh];
        foreach (var p in d.parts)
        {
            if (p == null || string.IsNullOrEmpty(p.id)) continue;
            src[p.y - y0, p.x - x0] = true;
        }

        // Fit: an integer blow-up for a small hull (up to x4), an OR-downsample for one over FitCells.
        int longSide = Mathf.Max(sw, sh);
        double scale = longSide > FitCells ? (double)FitCells / longSide
                                          : Mathf.Clamp(FitCells / longSide, 1, 4);
        int dw = Mathf.Clamp((int)System.Math.Round(sw * scale), 1, FitCells);
        int dh = Mathf.Clamp((int)System.Math.Round(sh * scale), 1, FitCells);
        var mask = new bool[dw, dh];
        for (int j = 0; j < dh; j++)
        {
            int sy0 = Mathf.Clamp((int)System.Math.Floor(j / scale + 1e-6), 0, sh - 1);
            int sy1 = Mathf.Clamp((int)System.Math.Ceiling((j + 1) / scale - 1e-6) - 1, sy0, sh - 1);
            for (int i = 0; i < dw; i++)
            {
                int sx0 = Mathf.Clamp((int)System.Math.Floor(i / scale + 1e-6), 0, sw - 1);
                int sx1 = Mathf.Clamp((int)System.Math.Ceiling((i + 1) / scale - 1e-6) - 1, sx0, sw - 1);
                bool any = false;
                for (int b = sy0; b <= sy1 && !any; b++)
                    for (int a = sx0; a <= sx1; a++)
                        if (src[a, b]) { any = true; break; }
                mask[i, j] = any;
            }
        }

        // A two-texel ring once the shape is big enough to have an inside worth showing; one otherwise.
        int ring = Mathf.Min(dw, dh) >= 7 ? 2 : 1;
        int tw = dw + 2, th = dh + 2;
        var px = new Color32[tw * th];
        var white = new Color32(255, 255, 255, 255);
        var inner = new Color32(255, 255, 255, InteriorAlpha);
        var halo = new Color32(8, 12, 18, 225);
        var clear = new Color32(0, 0, 0, 0);
        for (int y = 0; y < th; y++)
            for (int x = 0; x < tw; x++)
            {
                int mx = x - 1, my = y - 1;
                Color32 c;
                if (In(mask, mx, my, dw, dh))
                    c = NearEmpty(mask, mx, my, dw, dh, ring) ? white : inner;
                else
                    c = NearFilled(mask, mx, my, dw, dh) ? halo : clear;
                px[y * tw + x] = c;
            }

        var tex = new Texture2D(tw, th, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp,
            name = "ShipOutline_" + d.hull
        };
        tex.SetPixels32(px);
        tex.Apply(false, true);

        var cls = ClassOf(d.hull);
        var sym = Symbol(cls);
        return new Entry
        {
            outline = tex,
            symbol = sym,
            sizeClass = cls,
            outlineUnits = new Vector2(tw, th) * OutlineUnitsPerTexel,
            symbolUnits = new Vector2(sym.width, sym.height) * SymbolUnitsPerTexel
        };
    }

    static bool In(bool[,] m, int x, int y, int w, int h) => x >= 0 && y >= 0 && x < w && y < h && m[x, y];

    /// Is any texel within `r` (square neighbourhood) empty, or off the mask?
    static bool NearEmpty(bool[,] m, int x, int y, int w, int h, int r)
    {
        for (int dy = -r; dy <= r; dy++)
            for (int dx = -r; dx <= r; dx++)
                if (!In(m, x + dx, y + dy, w, h)) return true;
        return false;
    }

    static bool NearFilled(bool[,] m, int x, int y, int w, int h)
    {
        for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
                if (In(m, x + dx, y + dy, w, h)) return true;
        return false;
    }

    // ---- the size-class symbols ----

    public static Texture2D Symbol(SizeClass c)
    {
        if (symbols.TryGetValue(c, out var t) && t != null) return t;
        t = BuildSymbol(c.ToString(), SymbolRows(c));
        symbols[c] = t;
        return t;
    }

    static string[] SymbolRows(SizeClass c)
    {
        switch (c)
        {
            case SizeClass.Squadron: return new[] { "#" };
            case SizeClass.Light: return new[] { ".#.", "#.#" };
            case SizeClass.Medium: return new[] { ".#...#.", "#.#.#.#" };
            case SizeClass.Destroyer: return new[] { ".#...#...#.", "#.#.#.#.#.#" };
            case SizeClass.Cruiser: return new[] { "#", "#", "#" };
            case SizeClass.Battleship: return new[] { "#.#", "#.#", "#.#" };
            case SizeClass.Dreadnought: return new[] { "#.#.#", "#.#.#", "#.#.#" };
            default: return new[] { "#..#..#", "#.###.#", "#..#..#" };   // Titan
        }
    }

    /// White art with a one-texel dark outline (like ShipGlyphs), tinted by the RawImage.
    static Texture2D BuildSymbol(string key, string[] rows)
    {
        int cw = 0;
        foreach (var r in rows) cw = Mathf.Max(cw, r.Length);
        int ch = rows.Length;
        int w = cw + 2, h = ch + 2;
        var body = new bool[w, h];
        for (int y = 0; y < ch; y++)
            for (int x = 0; x < rows[y].Length; x++)
                body[x + 1, y + 1] = rows[y][x] == '#';

        var px = new Color32[w * h];
        var outline = new Color32(8, 12, 18, 235);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                Color32 c = new Color32(0, 0, 0, 0);
                if (body[x, y]) c = new Color32(255, 255, 255, 255);
                else
                {
                    for (int dy = -1; dy <= 1 && c.a == 0; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int nx = x + dx, ny = y + dy;
                            if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                            if (body[nx, ny]) { c = outline; break; }
                        }
                }
                px[(h - 1 - y) * w + x] = c;   // rows are written top-down; textures run bottom-up
            }

        var t = new Texture2D(w, h, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp,
            name = "ShipSizeSymbol_" + key
        };
        t.SetPixels32(px);
        t.Apply(false, true);
        return t;
    }
}
