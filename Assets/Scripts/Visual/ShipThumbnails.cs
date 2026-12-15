using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

// ============================================================================================
// SHIP THUMBNAILS — a portrait of every hull, for every civilization, for the menus (2026-12-09)
//
// One 128x128 Texture2D per (UnitType, civilization): the ACTUAL in-game hull (the civ's own mesh,
// its _hi LOD when there is one, the same materials and livery the map draws), rendered once from a
// three-quarter view above the starboard quarter, bow toward the upper right, framed to fit, with a
// warm key light, a cool rim light and a dim fill — composited over a dark disc with a ring in the
// civilization's colour and a thin glow round the silhouette, so it reads at 18 px as well as at 96.
//
// HOW IT IS MADE. Lazily, and never more than two per frame (and only one if the first took 4 ms):
//   * Get() returns the finished texture, or queues the pair and returns a placeholder — a 32 px 2D
//     silhouette of the class (drawn procedurally, cached per class) — until it is ready;
//   * ShipThumbnailRunner (one hidden GameObject) pops the queue in LateUpdate: instantiates the hull
//     under a stage 20,000 units below the galaxy, fits and lights it, ACTIVATES the stage, calls
//     Camera.Render() on an orthographic camera (the PlanetGlobeWindow approach — URP renders a
//     disabled camera on demand), ReadPixels once into a scratch texture, DEACTIVATES the stage and
//     destroys the hull. The stage is only active inside that one call, so nothing on it can ever be
//     drawn by the game camera, picked, collided with or seen by any other system;
//   * captured at 256 and box-filtered to 128 (cheap supersampling), composited on the CPU into a new
//     non-readable texture; the RenderTexture is released once the queue has been empty ~1.5 s.
// Transparency: URP normally keeps the clear alpha in an LDR target. The first capture checks a corner
// pixel; if alpha did NOT survive, every capture renders twice (black and white backgrounds) and
// recovers alpha from the difference. Either way the output is correct.
//
// A class with no mesh at all (no civ art, no shared fallback) gets the 2D silhouette at full size —
// the same one the placeholder uses — so nothing is ever blank. Ships built from a player design use
// their hull's model class (Unit.type), exactly as the map draws them.
//
// DESIGNED SHIPS (2026-12-10): a ship built from a player design (and a design card in the shipyard) shows
// ITS OWN generated model (ShipModelGen) when Settings "Designed ship looks" is on — a second set of slots
// keyed by the ShipModelCache key (layout hash, civ, rules version), rendered by the same runner from the
// cached meshes. While it renders, the class thumbnail stands in. A refit (new layout) re-keys the view.
//
// The cache is invalidated (re-rendered on next request; the old picture stays up meanwhile) when the
// player's livery or species changes. Dev Mode: Sandbox → "Ship thumbnails" shows the whole set
// (ShipThumbnailGallery), with the 2D fallback silhouettes in the last column.
// ============================================================================================
public static class ShipThumbnails
{
    public const int Size = 128;
    const int PlaceholderSize = 32;

    /// The "civ" index of the 2D fallback silhouettes, for the Dev gallery.
    public const int SilhouetteCiv = 7;

    class Slot { public Texture2D tex; public bool stale; public bool queued; public long lastUse; }

    static readonly Dictionary<int, Slot> slots = new Dictionary<int, Slot>();
    static readonly Dictionary<UnitType, Texture2D> placeholders = new Dictionary<UnitType, Texture2D>();
    static readonly Queue<int> queue = new Queue<int>();

    // ---- designed ships: slots keyed by ShipModelCache.KeyFor(layout, civ) ----
    internal sealed class DesignReq { public ShipDesign design; public string layout; public int civ; public UnitType type; }
    static readonly Dictionary<string, Slot> designSlots = new Dictionary<string, Slot>();
    static readonly Dictionary<string, DesignReq> designReqs = new Dictionary<string, DesignReq>();
    static readonly Queue<string> designQueue = new Queue<string>();
    /// At most this many designed-ship pictures are kept; the least recently asked-for one is destroyed.
    const int MaxDesignSlots = 64;
    static long designClock;
    static readonly List<Texture2D> retired = new List<Texture2D>();
    static ShipThumbnailRunner runner;
    static bool hooked;

    /// Bumped by Invalidate, so views re-ask for their picture.
    public static int Generation { get; private set; }

    /// How many thumbnails are waiting to be rendered.
    public static int Pending => queue.Count + designQueue.Count;

    public static int CivCount => UnitModelLibrary.CivCount;
    public static int PlayerCiv => Mathf.Clamp(SpeciesManager.CurrentIndex, 0, Mathf.Max(0, CivCount - 1));
    public static int CivOf(Unit u) => u == null ? PlayerCiv : UnitModelLibrary.CivIndex(u);
    public static string CivName(int civ) => civ == SilhouetteCiv ? "2D fallback" : SpeciesDatabase.Get(civ).name;

    static int Key(UnitType t, int civ) => (int)t * 8 + (civ & 7);

    // ---------------------------------------------------------------------------------------------
    // Lookup
    // ---------------------------------------------------------------------------------------------

    public static Texture Get(UnitType t, int civ) => Get(t, civ, out _);

    /// The thumbnail for this class and civilization (-1 = the player's). While it is being made this
    /// returns the class's placeholder silhouette (or the previous picture, after an invalidation) and
    /// `ready` is false. Allocation-free once the slot exists.
    public static Texture Get(UnitType t, int civ, out bool ready)
    {
        EnsureRunner();
        if (civ < 0) civ = PlayerCiv;
        int k = Key(t, civ);
        if (!slots.TryGetValue(k, out Slot s)) { s = new Slot(); slots[k] = s; }
        if (s.tex != null && !s.stale) { ready = true; return s.tex; }
        if (!s.queued) { s.queued = true; queue.Enqueue(k); }
        ready = false;
        if (s.tex != null) return s.tex;
        return Placeholder(t);
    }

    /// Re-render everything on its next request (livery / species change, or the Dev gallery button).
    public static void Invalidate()
    {
        foreach (var kv in slots) kv.Value.stale = true;
        foreach (var kv in designSlots) kv.Value.stale = true;
        Generation++;
    }

    static void EnsureRunner()
    {
        if (!hooked)
        {
            hooked = true;
            CivLivery.OnChanged += Invalidate;
            SpeciesManager.OnSpeciesChanged += Invalidate;
        }
        if (runner != null) return;
        var go = new GameObject("ShipThumbnails");
        Object.DontDestroyOnLoad(go);
        runner = go.AddComponent<ShipThumbnailRunner>();
    }

    /// The next class thumbnail TryDequeue would hand out, without taking it (2026-12-14: so the runner can
    /// decide whether this frame can afford it before committing).
    internal static bool TryPeek(out int key)
    {
        if (queue.Count == 0) { key = -1; return false; }
        key = queue.Peek();
        return true;
    }

    internal static bool TryDequeue(out int key)
    {
        if (queue.Count == 0) { key = -1; return false; }
        key = queue.Dequeue();
        return true;
    }

    internal static void Store(int key, Texture2D tex)
    {
        if (!slots.TryGetValue(key, out Slot s)) { s = new Slot(); slots[key] = s; }
        // The picture it replaces may be on screen this frame: retire it, destroy it next frame.
        if (s.tex != null && s.tex != tex) retired.Add(s.tex);
        s.tex = tex; s.stale = false; s.queued = false;
    }

    internal static void FlushRetired()
    {
        if (retired.Count == 0) return;
        for (int i = 0; i < retired.Count; i++) if (retired[i] != null) Object.Destroy(retired[i]);
        retired.Clear();
    }

    // ---- designed ships ----

    /// The design-thumbnail key of a ship drawn from its own layout (Settings "Designed ship looks" on and
    /// built from a design), registering what the runner needs to render it; null = use the class thumbnail.
    /// Allocates (the key string): call it when the ship's look changes, not per frame (ShipThumbView does).
    public static string DesignKey(Unit u)
    {
        if (u == null || !ShipModelGen.Generated || !u.FromDesign) return null;
        var d = u.BuiltDesign;
        if (d == null || d.parts.Count == 0) return null;
        string layout = string.IsNullOrEmpty(u.designLayout) ? d.LayoutSnapshot() : u.designLayout;
        return Register(d, layout, CivOf(u), u.type);
    }

    /// The design-thumbnail key of a library design as the player would build it (its "Design as" race, else
    /// the player's); null when generated looks are off or the design is empty.
    public static string DesignKey(ShipDesign d, UnitType type)
    {
        if (d == null || !ShipModelGen.Generated || d.parts.Count == 0) return null;
        int civ = d.species >= 0 && d.species < CivCount ? d.species : PlayerCiv;
        return Register(d.Clone(), d.LayoutSnapshot(), civ, type);   // a copy: the library design may be edited later
    }

    static string Register(ShipDesign d, string layout, int civ, UnitType type)
    {
        string key = ShipModelCache.KeyFor(layout, civ);
        if (!designReqs.ContainsKey(key)) designReqs[key] = new DesignReq { design = d, layout = layout, civ = civ, type = type };
        return key;
    }

    /// The rendered design thumbnail for `key` (from DesignKey), or — while it renders — the class thumbnail.
    public static Texture GetDesign(string key, UnitType t, int civ, out bool ready)
    {
        EnsureRunner();
        if (string.IsNullOrEmpty(key) || !designReqs.ContainsKey(key)) return Get(t, civ, out ready);
        if (!designSlots.TryGetValue(key, out Slot s)) { s = new Slot(); designSlots[key] = s; }
        s.lastUse = ++designClock;
        if (s.tex != null && !s.stale) { ready = true; return s.tex; }
        if (!s.queued) { s.queued = true; designQueue.Enqueue(key); }
        ready = false;
        if (s.tex != null) return s.tex;
        return Get(t, civ, out _);
    }

    internal static bool TryDequeueDesign(out string key, out DesignReq req)
    {
        while (designQueue.Count > 0)
        {
            key = designQueue.Dequeue();
            if (designReqs.TryGetValue(key, out req) && req != null) return true;
        }
        key = null; req = null;
        return false;
    }

    internal static void StoreDesign(string key, Texture2D tex)
    {
        if (!designSlots.TryGetValue(key, out Slot s)) { s = new Slot(); designSlots[key] = s; }
        if (s.tex != null && s.tex != tex) retired.Add(s.tex);
        s.tex = tex; s.stale = false; s.queued = false; s.lastUse = ++designClock;
        TrimDesigns(key);
    }

    /// Keep designSlots within MaxDesignSlots: the least recently used picture (never one still queued, nor
    /// `keep`) is retired (destroyed next frame) with its request; Generation is bumped so a view still
    /// showing it re-asks (a ship's view re-registers and re-renders; a design card falls back to class art).
    static void TrimDesigns(string keep)
    {
        while (designSlots.Count > MaxDesignSlots)
        {
            string oldest = null; long best = long.MaxValue;
            foreach (var kv in designSlots)
                if (kv.Key != keep && !kv.Value.queued && kv.Value.lastUse < best) { best = kv.Value.lastUse; oldest = kv.Key; }
            if (oldest == null) return;
            var old = designSlots[oldest];
            if (old.tex != null) retired.Add(old.tex);
            designSlots.Remove(oldest);
            designReqs.Remove(oldest);
            Generation++;
        }
    }

    internal static UnitType TypeOf(int key) => (UnitType)(key / 8);
    internal static int CivOfKey(int key) => key % 8;

    // ---------------------------------------------------------------------------------------------
    // Tooltips and UI
    // ---------------------------------------------------------------------------------------------

    public static string TypeName(UnitType t)
    {
        var info = UnitDatabase.Get(t);
        return info != null ? info.name : t.ToString();
    }

    /// "Scout Mk II", plus the civilization when asked (rival hulls, the gallery).
    public static string Tip(UnitType t, int civ, bool showCiv)
    {
        string s = $"<b>{TypeName(t)}</b>";
        if (showCiv && civ >= 0 && civ < CivCount) s += $"\n<size=10><color=#9FB4C8>{CivName(civ)} hull</color></size>";
        return s;
    }

    /// A ship's tip: its class, its design (if built from one) and, for a rival, whose hull it is.
    public static string Tip(Unit u)
    {
        if (u == null) return "";
        string s = $"<b>{TypeName(u.type)}</b>";
        if (u.FromDesign && !string.IsNullOrEmpty(u.designName))
            s += $"\n<size=10><color=#9FB4C8>Design: {u.designName}</color></size>";
        if (u.owner != FactionManager.Player)
            s += $"\n<size=10><color=#9FB4C8>{CivName(CivOf(u))} hull</color></size>";
        string ftl = FtlRules.ShortLine(u);   // 2026-12-10: "FTL: yes" / "FTL: no (unlocks with FTL III)"
        if (ftl.Length > 0) s += $"\n<size=10>{ftl}</size>";
        return s;
    }

    /// A square thumbnail under `parent` (with a LayoutElement of `size`). `tip` null = no tooltip of
    /// its own (and it lets clicks and hovers through to the row it sits in).
    public static RawImage Icon(Transform parent, UnitType t, int civ, float size, string tip)
    {
        var go = UIFactory.NewUI(parent, "ShipThumb");
        go.GetComponent<RectTransform>().sizeDelta = new Vector2(size, size);
        var img = go.AddComponent<RawImage>();
        var le = go.AddComponent<LayoutElement>();
        le.preferredWidth = size; le.minWidth = size;
        le.preferredHeight = size; le.minHeight = size;
        le.flexibleWidth = 0f; le.flexibleHeight = 0f;
        Bind(img, t, civ, tip);
        return img;
    }

    /// A ship's thumbnail (its hull class, its civilization's art) with the ship-type tooltip.
    public static RawImage Icon(Transform parent, Unit u, float size, bool tip = true)
    {
        var img = Icon(parent, u != null ? u.type : UnitType.Scout, CivOf(u), size, tip ? Tip(u) : null);
        FollowDesign(img, u);
        return img;
    }

    /// A library design's thumbnail: its own generated model (class art while it renders, or when generated
    /// looks are off). The shipyard's design cards.
    public static RawImage Icon(Transform parent, ShipDesign d, UnitType t, float size, string tip)
    {
        int civ = d != null && d.species >= 0 && d.species < CivCount ? d.species : PlayerCiv;
        var img = Icon(parent, t, civ, size, tip);
        string key = DesignKey(d, t);
        if (key != null) UIFactory.Ensure<ShipThumbView>(img.gameObject).SetKey(img, key, t, civ);
        return img;
    }

    /// Make a bound thumbnail follow this ship's own design (re-keyed when it is refitted).
    public static void FollowDesign(RawImage img, Unit u)
    {
        if (img == null || u == null) return;
        UIFactory.Ensure<ShipThumbView>(img.gameObject).SetUnit(img, u);
    }

    /// Point an existing RawImage at a thumbnail (it swaps in the real picture when it is ready).
    public static void Bind(RawImage img, UnitType t, int civ, string tip)
    {
        if (img == null) return;
        var view = UIFactory.Ensure<ShipThumbView>(img.gameObject);
        view.Set(img, t, civ);
        var hover = UIFactory.Ensure<ShipThumbTip>(img.gameObject);
        hover.text = tip;
        img.raycastTarget = !string.IsNullOrEmpty(tip);
    }

    public static void Bind(RawImage img, Unit u)
    {
        if (u == null) return;
        Bind(img, u.type, CivOf(u), Tip(u));
        FollowDesign(img, u);
    }

    // ---------------------------------------------------------------------------------------------
    // The backplate — shared by the rendered thumbnails and the 2D silhouettes
    // ---------------------------------------------------------------------------------------------

    internal static Color RingColour(int civ)
    {
        if (civ < 0 || civ >= CivCount) return new Color(0.55f, 0.65f, 0.78f);
        var c = SpeciesDatabase.Get(civ).color;
        return new Color(c.r * 0.92f, c.g * 0.92f, c.b * 0.92f, 1f);
    }

    /// The dark disc with a civilization-coloured ring at (u, v) in -1..1. Straight colour + alpha.
    internal static void Backplate(float u, float v, int size, Color ring, out Color col, out float alpha)
    {
        float r = Mathf.Sqrt(u * u + v * v);
        float px = 2f / size;
        float disc = Mathf.Clamp01((0.97f - r) / px + 0.5f);
        if (disc <= 0f) { col = Color.clear; alpha = 0f; return; }
        Color c = Color.Lerp(new Color(0.105f, 0.14f, 0.195f), new Color(0.035f, 0.045f, 0.07f), Mathf.Clamp01(r / 0.97f));
        c += new Color(0.025f, 0.035f, 0.045f) * Mathf.Clamp01(v);          // a soft sky above
        float band = Mathf.Clamp01((r - 0.875f) / px + 0.5f);
        c = Color.Lerp(c, ring, band * 0.85f);
        // A faint inner bloom of the ring colour, so the plate belongs to its civilization at a glance.
        c = Color.Lerp(c, ring * 0.35f, Mathf.Clamp01((r - 0.55f) / 0.32f) * 0.25f * (1f - band));
        col = new Color(c.r, c.g, c.b, 1f);
        alpha = disc * 0.95f;
    }

    // ---------------------------------------------------------------------------------------------
    // The 2D silhouettes — placeholder and fallback
    // ---------------------------------------------------------------------------------------------

    static Texture2D Placeholder(UnitType t)
    {
        if (placeholders.TryGetValue(t, out var tex) && tex != null) return tex;
        tex = Silhouette(t, -1, PlaceholderSize, 1, 0.55f);
        placeholders[t] = tex;
        return tex;
    }

    /// A clean 2D silhouette of the class on the backplate. `civ` picks the ring (-1 = neutral);
    /// `ss` is the supersampling per axis; `brightness` dims it (placeholders read as "loading").
    internal static Texture2D Silhouette(UnitType t, int civ, int size, int ss, float brightness = 1f)
    {
        var shapes = ShipSilhouettes.For(t);
        var px = new Color32[size * size];
        Color ring = RingColour(civ);
        // Shapes are drawn bow-up; the picture has the bow toward the upper right, like the renders.
        float rot = 40f * Mathf.Deg2Rad, cs = Mathf.Cos(rot), sn = Mathf.Sin(rot);
        const float Fit = 0.74f;
        Color dark = new Color(0.42f, 0.49f, 0.58f), light = new Color(0.88f, 0.92f, 0.97f);
        float inv = 1f / (ss * ss);

        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float u = (x + 0.5f) / size * 2f - 1f, v = (y + 0.5f) / size * 2f - 1f;
                Backplate(u, v, size, ring, out Color bp, out float ba);

                int hits = 0;
                for (int sy = 0; sy < ss; sy++)
                    for (int sx = 0; sx < ss; sx++)
                    {
                        float du = ((x + (sx + 0.5f) / ss) / size * 2f - 1f) / Fit;
                        float dv = ((y + (sy + 0.5f) / ss) / size * 2f - 1f) / Fit;
                        float qx = du * cs - dv * sn, qy = du * sn + dv * cs;
                        if (ShipSilhouettes.Covered(shapes, qx, qy)) hits++;
                    }
                float sa = hits * inv;

                // Lit from the upper left, like the rendered key light.
                Color hull = Color.Lerp(dark, light, Mathf.Clamp01(0.55f + (v - u) * 0.35f)) * brightness;
                float outA = sa + ba * (1f - sa);
                Color outC = outA > 0.0001f
                    ? (hull * sa + bp * (ba * (1f - sa))) / outA
                    : Color.clear;
                px[y * size + x] = new Color32((byte)(Mathf.Clamp01(outC.r) * 255f), (byte)(Mathf.Clamp01(outC.g) * 255f),
                                               (byte)(Mathf.Clamp01(outC.b) * 255f), (byte)(Mathf.Clamp01(outA) * 255f));
            }

        return Finish(px, size, "ShipSilhouette_" + t);
    }

    internal static Texture2D Finish(Color32[] px, int size, string name)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            name = name, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.DontSave
        };
        tex.SetPixels32(px);
        tex.Apply(false, true);   // upload, then drop the CPU copy
        return tex;
    }
}

// ============================================================================================
// The procedural 2D silhouettes: a handful of polygons, discs and rings per class, bow +y, in -1..1.
// Meant to be read at 18-96 px, so each class keeps ONE idea: a scout is a dart, a fighter a delta,
// a research ship carries a ring, a colony ship its habitat pods, a carrier its flight deck, a
// station its wheel, the Hyper Relay its gate.
// ============================================================================================
public static class ShipSilhouettes
{
    public class Shape
    {
        public int kind;          // 0 polygon (x,y pairs), 1 disc (cx,cy,r), 2 ring (cx,cy,r0,r1)
        public float[] p;
        public bool cut;          // carves out of everything else
        public float x0, y0, x1, y1;
    }

    static readonly Dictionary<UnitType, Shape[]> cache = new Dictionary<UnitType, Shape[]>();

    public static Shape[] For(UnitType t)
    {
        if (cache.TryGetValue(t, out var hit)) return hit;
        var l = new List<Shape>();
        Build(t, l);
        var arr = l.ToArray();
        cache[t] = arr;
        return arr;
    }

    public static bool Covered(Shape[] shapes, float x, float y)
    {
        bool inside = false;
        for (int i = 0; i < shapes.Length; i++)
            if (!shapes[i].cut && Inside(shapes[i], x, y)) { inside = true; break; }
        if (!inside) return false;
        for (int i = 0; i < shapes.Length; i++)
            if (shapes[i].cut && Inside(shapes[i], x, y)) return false;
        return true;
    }

    static bool Inside(Shape s, float x, float y)
    {
        if (x < s.x0 || x > s.x1 || y < s.y0 || y > s.y1) return false;
        var p = s.p;
        if (s.kind == 1)
        {
            float ax = x - p[0], ay = y - p[1];
            return ax * ax + ay * ay <= p[2] * p[2];
        }
        if (s.kind == 2)
        {
            float bx = x - p[0], by = y - p[1];
            float d2 = bx * bx + by * by;
            return d2 >= p[2] * p[2] && d2 <= p[3] * p[3];
        }
        bool odd = false;
        int n = p.Length / 2;
        for (int i = 0, j = n - 1; i < n; j = i++)
        {
            float xi = p[i * 2], yi = p[i * 2 + 1], xj = p[j * 2], yj = p[j * 2 + 1];
            if ((yi > y) != (yj > y) && x < (xj - xi) * (y - yi) / (yj - yi) + xi) odd = !odd;
        }
        return odd;
    }

    // ---- builders ----

    static void Add(List<Shape> l, int kind, bool cut, float[] p)
    {
        var s = new Shape { kind = kind, p = p, cut = cut };
        if (kind == 0)
        {
            s.x0 = s.y0 = float.MaxValue; s.x1 = s.y1 = float.MinValue;
            for (int i = 0; i + 1 < p.Length; i += 2)
            {
                s.x0 = Mathf.Min(s.x0, p[i]); s.x1 = Mathf.Max(s.x1, p[i]);
                s.y0 = Mathf.Min(s.y0, p[i + 1]); s.y1 = Mathf.Max(s.y1, p[i + 1]);
            }
        }
        else
        {
            float r = kind == 1 ? p[2] : p[3];
            s.x0 = p[0] - r; s.x1 = p[0] + r; s.y0 = p[1] - r; s.y1 = p[1] + r;
        }
        l.Add(s);
    }

    static void Poly(List<Shape> l, params float[] xy) => Add(l, 0, false, xy);

    /// A left-right symmetric hull from its right side, listed bow (x = 0) to stern (x = 0).
    static void Sym(List<Shape> l, params float[] right)
    {
        var pts = new List<float>(right);
        int n = right.Length / 2;
        for (int i = n - 1; i >= 0; i--)
        {
            float x = right[i * 2], y = right[i * 2 + 1];
            if (Mathf.Abs(x) < 1e-5f) continue;
            pts.Add(-x); pts.Add(y);
        }
        Add(l, 0, false, pts.ToArray());
    }

    static void Rect(List<Shape> l, float x0, float y0, float x1, float y1, bool cut = false)
        => Add(l, 0, cut, new[] { x0, y0, x1, y0, x1, y1, x0, y1 });

    /// A rectangle w × h centred on (cx, cy), turned `deg` clockwise.
    static void Bar(List<Shape> l, float cx, float cy, float w, float h, float deg, bool cut = false)
    {
        float a = -deg * Mathf.Deg2Rad, c = Mathf.Cos(a), s = Mathf.Sin(a);
        float hw = w * 0.5f, hh = h * 0.5f;
        var p = new float[8];
        float[] xs = { -hw, hw, hw, -hw };
        float[] ys = { -hh, -hh, hh, hh };
        for (int i = 0; i < 4; i++)
        {
            p[i * 2] = cx + xs[i] * c - ys[i] * s;
            p[i * 2 + 1] = cy + xs[i] * s + ys[i] * c;
        }
        Add(l, 0, cut, p);
    }

    static void Disc(List<Shape> l, float cx, float cy, float r, bool cut = false) => Add(l, 1, cut, new[] { cx, cy, r });
    static void Ring(List<Shape> l, float cx, float cy, float r0, float r1, bool cut = false) => Add(l, 2, cut, new[] { cx, cy, r0, r1 });

    static void Spokes(List<Shape> l, int n, float r, float w, float startDeg)
    {
        for (int i = 0; i < n; i++)
        {
            float deg = startDeg + i * 180f / n;
            Bar(l, 0f, 0f, w, r * 2f, deg);
        }
    }

    static void Build(UnitType t, List<Shape> l)
    {
        switch (t)
        {
            // ---- fast, light: darts ----
            case UnitType.Scout:
                Sym(l, 0f, 1f, 0.16f, 0.2f, 0.5f, -0.7f, 0.14f, -0.5f, 0f, -0.62f); break;
            case UnitType.ScoutII:
                Sym(l, 0f, 1f, 0.18f, 0.25f, 0.22f, -0.1f, 0.58f, -0.75f, 0.16f, -0.55f, 0f, -0.68f); break;
            case UnitType.ScoutIII:
                Sym(l, 0f, 1f, 0.12f, 0.5f, 0.34f, 0.3f, 0.2f, 0.15f, 0.24f, -0.1f, 0.62f, -0.78f, 0.16f, -0.56f, 0f, -0.7f); break;
            case UnitType.Explorer:
                Sym(l, 0f, 1f, 0.14f, 0.6f, 0.18f, -0.6f, 0.42f, -0.92f, 0f, -0.8f);
                Ring(l, 0f, 0.05f, 0.4f, 0.5f); break;
            case UnitType.Probe:
                Disc(l, 0f, 0f, 0.3f);
                Rect(l, -0.04f, 0.25f, 0.04f, 0.95f);
                Rect(l, -0.9f, -0.17f, -0.36f, 0.17f);
                Rect(l, 0.36f, -0.17f, 0.9f, 0.17f);
                Rect(l, -0.4f, -0.03f, 0.4f, 0.03f); break;

            // ---- fighters: deltas ----
            case UnitType.Fighter:
                Sym(l, 0f, 1f, 0.15f, 0.2f, 0.7f, -0.55f, 0.65f, -0.75f, 0.2f, -0.55f, 0f, -0.7f); break;
            case UnitType.FighterII:
                Sym(l, 0f, 1f, 0.12f, 0.45f, 0.35f, 0.25f, 0.18f, 0.15f, 0.75f, -0.5f, 0.72f, -0.78f, 0.22f, -0.58f, 0f, -0.72f); break;
            case UnitType.FighterIII:
                Sym(l, 0f, 1f, 0.12f, 0.4f, 0.45f, 0.1f, 0.5f, 0.6f, 0.6f, 0.6f, 0.85f, -0.7f, 0.55f, -0.8f, 0.25f, -0.55f, 0f, -0.7f); break;
            case UnitType.Bomber:   // a broad, blunt delta with a torpedo slung under each wing (2026-12-09)
                Sym(l, 0f, 0.85f, 0.22f, 0.45f, 0.8f, -0.45f, 0.75f, -0.7f, 0.25f, -0.6f, 0f, -0.75f);
                Rect(l, -0.55f, -0.55f, -0.42f, 0.35f);
                Rect(l, 0.42f, -0.55f, 0.55f, 0.35f); break;

            // ---- science: a hull carrying a ring ----
            case UnitType.ResearchShip:
                Sym(l, 0f, 0.95f, 0.2f, 0.6f, 0.24f, -0.75f, 0f, -0.85f);
                Ring(l, 0f, -0.05f, 0.48f, 0.58f); break;
            case UnitType.ResearchShipII:
                Sym(l, 0f, 0.8f, 0.24f, 0.55f, 0.28f, -0.75f, 0f, -0.88f);
                Ring(l, 0f, -0.05f, 0.5f, 0.6f);
                Disc(l, 0f, 0.82f, 0.17f); break;
            case UnitType.ResearchShipIII:
                Sym(l, 0f, 0.8f, 0.24f, 0.55f, 0.28f, -0.8f, 0f, -0.92f);
                Ring(l, 0f, 0.15f, 0.48f, 0.57f);
                Ring(l, 0f, -0.45f, 0.36f, 0.44f);
                Disc(l, 0f, 0.84f, 0.15f); break;
            case UnitType.ScienceVessel:
                Sym(l, 0f, 1f, 0.16f, 0.7f, 0.22f, -0.85f, 0f, -0.95f);
                Ring(l, 0f, 0.2f, 0.5f, 0.6f);
                Ring(l, 0f, -0.42f, 0.34f, 0.42f);
                Bar(l, 0f, 0.2f, 1.1f, 0.06f, 0f); break;

            // ---- settlers and workers ----
            case UnitType.ColonyShip:
                Sym(l, 0f, 1f, 0.2f, 0.85f, 0.3f, 0.55f, 0.3f, -0.8f, 0.2f, -0.95f, 0f, -0.95f);
                Disc(l, 0.5f, 0.1f, 0.2f); Disc(l, -0.5f, 0.1f, 0.2f);
                Disc(l, 0.5f, -0.42f, 0.2f); Disc(l, -0.5f, -0.42f, 0.2f);
                Rect(l, -0.5f, 0.06f, 0.5f, 0.14f); Rect(l, -0.5f, -0.46f, 0.5f, -0.38f); break;
            case UnitType.Terraformer:
                Sym(l, 0f, 0.5f, 0.3f, 0.32f, 0.32f, -0.85f, 0f, -0.95f);
                Ring(l, 0f, 0.62f, 0.2f, 0.36f);
                Sym(l, 0f, -0.2f, 0.62f, -0.55f, 0.6f, -0.8f, 0f, -0.6f); break;
            case UnitType.Miner:
                Sym(l, 0f, 0.4f, 0.34f, 0.3f, 0.36f, -0.85f, 0f, -0.92f);
                Poly(l, 0.12f, 0.32f, 0.36f, 0.95f, 0.5f, 0.86f, 0.32f, 0.3f);
                Poly(l, -0.12f, 0.32f, -0.36f, 0.95f, -0.5f, 0.86f, -0.32f, 0.3f); break;
            case UnitType.ConstructionShip:   // a work barge with a gantry arm (2026-12-09)
                Sym(l, 0f, 0.35f, 0.34f, 0.3f, 0.36f, -0.85f, 0f, -0.92f);
                Rect(l, -0.05f, 0.3f, 0.05f, 0.95f);
                Rect(l, -0.45f, 0.8f, 0.45f, 0.92f); break;
            case UnitType.Transport:
                Rect(l, -0.15f, -0.95f, 0.15f, 0.7f);
                Sym(l, 0f, 1f, 0.2f, 0.75f, 0.2f, 0.6f, 0f, 0.6f);
                Rect(l, 0.2f, 0.05f, 0.52f, 0.5f); Rect(l, -0.52f, 0.05f, -0.2f, 0.5f);
                Rect(l, 0.2f, -0.55f, 0.52f, -0.1f); Rect(l, -0.52f, -0.55f, -0.2f, -0.1f); break;

            // ---- capital ships, escalating ----
            case UnitType.Frigate:
                Sym(l, 0f, 1f, 0.18f, 0.5f, 0.3f, -0.3f, 0.44f, -0.6f, 0.3f, -0.9f, 0f, -0.85f); break;
            case UnitType.Cruiser:
                Sym(l, 0f, 1f, 0.22f, 0.6f, 0.28f, 0.1f, 0.52f, -0.1f, 0.52f, -0.42f, 0.3f, -0.5f, 0.34f, -0.92f, 0f, -0.95f); break;
            case UnitType.Carrier:
                Sym(l, 0f, 1f, 0.34f, 0.75f, 0.4f, -0.95f, 0f, -0.95f);
                Rect(l, 0.4f, -0.35f, 0.58f, 0.2f);
                Rect(l, -0.035f, -0.85f, 0.035f, 0.62f, true); break;
            case UnitType.Dreadnought:
                Sym(l, 0f, 1f, 0.3f, 0.45f, 0.58f, -0.2f, 0.66f, -0.75f, 0.42f, -0.97f, 0f, -0.9f);
                Bar(l, 0.22f, -0.15f, 0.05f, 0.7f, 18f, true);
                Bar(l, -0.22f, -0.15f, 0.05f, 0.7f, -18f, true); break;

            // ---- stations: wheels, masts and gates ----
            case UnitType.BattleStation:
                Ring(l, 0f, 0f, 0.55f, 0.72f); Disc(l, 0f, 0f, 0.26f); Spokes(l, 2, 0.6f, 0.09f, 45f);
                Sym(l, 0f, 1f, 0.12f, 0.7f, 0f, 0.7f); Sym(l, 0f, -0.7f, 0.12f, -0.7f, 0f, -1f);
                Poly(l, 1f, 0f, 0.7f, 0.12f, 0.7f, -0.12f); Poly(l, -1f, 0f, -0.7f, -0.12f, -0.7f, 0.12f); break;
            case UnitType.ResearchStation:
                Ring(l, 0f, 0f, 0.5f, 0.64f); Disc(l, 0f, 0f, 0.22f); Spokes(l, 3, 0.55f, 0.07f, 0f);
                Disc(l, 0f, 0.84f, 0.15f); Rect(l, -0.03f, 0.6f, 0.03f, 0.75f); break;
            case UnitType.RelayStation:
                Rect(l, -0.06f, -0.9f, 0.06f, 0.6f);
                Disc(l, 0f, 0.55f, 0.36f); Disc(l, 0f, 0.7f, 0.3f, true);
                Rect(l, -0.5f, -0.35f, 0.5f, -0.25f); Disc(l, 0f, -0.9f, 0.12f); break;
            case UnitType.SupplyStation:
                Rect(l, -0.08f, -0.95f, 0.08f, 0.95f);
                Disc(l, 0.3f, 0.45f, 0.22f); Disc(l, -0.3f, 0.45f, 0.22f);
                Disc(l, 0.3f, -0.15f, 0.22f); Disc(l, -0.3f, -0.15f, 0.22f);
                Rect(l, -0.45f, -0.75f, 0.45f, -0.55f); break;
            case UnitType.MultiStation:
                Ring(l, 0f, 0.38f, 0.3f, 0.42f); Ring(l, 0f, -0.38f, 0.3f, 0.42f);
                Disc(l, 0f, 0f, 0.18f); Rect(l, -0.06f, -0.8f, 0.06f, 0.8f); Rect(l, -0.55f, -0.04f, 0.55f, 0.04f); break;
            case UnitType.TerraformStation:
                Ring(l, 0f, 0f, 0.7f, 0.88f); Disc(l, 0f, 0f, 0.3f); Disc(l, 0f, 0f, 0.14f, true);
                Spokes(l, 3, 0.75f, 0.08f, 30f); break;
            case UnitType.DeepSpaceStation:
                Poly(l, 0f, 0.5f, 0.43f, 0.25f, 0.43f, -0.25f, 0f, -0.5f, -0.43f, -0.25f, -0.43f, 0.25f);
                Rect(l, 0.5f, -0.3f, 0.95f, 0.3f); Rect(l, -0.95f, -0.3f, -0.5f, 0.3f);
                Rect(l, -0.5f, -0.04f, 0.5f, 0.04f); Disc(l, 0f, 0f, 0.16f, true); break;
            case UnitType.MegaStation:
                Disc(l, 0f, 0f, 0.62f); Ring(l, 0f, 0f, 0.74f, 0.84f);
                Rect(l, -0.62f, -0.035f, 0.62f, 0.035f, true); Disc(l, 0.22f, 0.25f, 0.12f, true); break;
            case UnitType.HyperRelay:
                Ring(l, 0f, 0f, 0.58f, 0.82f);
                Bar(l, 0f, 0.85f, 0.2f, 0.28f, 0f); Bar(l, 0f, -0.85f, 0.2f, 0.28f, 0f);
                Bar(l, 0.85f, 0f, 0.28f, 0.2f, 0f); Bar(l, -0.85f, 0f, 0.28f, 0.2f, 0f);
                Disc(l, 0f, 0f, 0.12f); break;

            default:
                Sym(l, 0f, 1f, 0.3f, 0.2f, 0.4f, -0.8f, 0f, -0.7f); break;
        }
    }
}

// ============================================================================================
// The renderer: one hidden GameObject, one stage, one camera, three lights. See ShipThumbnails.
// ============================================================================================
public class ShipThumbnailRunner : MonoBehaviour
{
    /// 20,000 units below the galactic plane. The stage is only ACTIVE inside a capture (one call in
    /// LateUpdate), so the game camera — which renders after LateUpdate — can never draw it whatever
    /// its far plane; the distance just keeps the stage's lights well away from anything in the game.
    static readonly Vector3 StageOrigin = new Vector3(0f, -20000f, 0f);

    /// The hull is fitted to this many units: big enough that float precision at 20,000 is nothing.
    const float StageScale = 10f;

    const int Capture = ShipThumbnails.Size * 2;
    const int MaxPerFrame = 2;
    const float BudgetSeconds = 0.004f;
    const int ReleaseAfterIdleFrames = 90;

    Transform stage;
    Camera cam;
    Light key, rim, fill;
    RenderTexture rt;
    Texture2D scratch;
    int idleFrames;
    bool warned;

    /// 0 not yet known, 1 the clear alpha survives URP, 2 recover alpha from a black + white pair.
    static int alphaMode;

    // Reused between captures.
    static Color32[] blackBuf;
    static Color32[] outBuf;
    static float[] shipR, shipG, shipB, shipA;

    // ---- PERF (2026-12-14) ----
    // Sections: the whole LateUpdate, and inside it the three things that can be slow — loading a hull
    // prefab from Resources (cold the first time a class/civ is drawn anywhere), the capture itself, and
    // generating a designed ship's model.
    static readonly PerfSection PerfLateUpdate = PerfProbe.Section("Thumb.LateUpdate");
    static readonly PerfSection PerfLoadPrefab = PerfProbe.Section("Thumb.LoadPrefab");
    static readonly PerfSection PerfRender = PerfProbe.Section("Thumb.Render");
    static readonly PerfSection PerfDesign = PerfProbe.Section("Thumb.DesignModel");

    // ONE COLD ITEM A FRAME (2026-12-14). The 4 ms budget is only checked AFTER an item, so the first item
    // of a frame always runs whatever it costs — and an item whose hull prefab has never been loaded pays
    // the Resources.Load inside that uncapped slot. Opening a menu full of never-seen classes then lined up
    // one cold load per frame at best, two at worst (MaxPerFrame). Now a cold item only runs if no other
    // cold item has run this frame; otherwise it waits at the head of the queue for the next frame.
    //
    // "Cold" is judged per slot key (class + civ): a key this runner has made once has had every prefab it
    // needs looked up, and UnitModelLibrary's prefab cache keeps those (hits and misses) for the session.
    // A key not yet made here counts as cold even if the map happened to load the same prefab already —
    // that errs towards waiting a frame, never towards a second uncapped load.
    static readonly HashSet<int> warmKeys = new HashSet<int>();

    static bool IsCold(int slotKey)
        => ShipThumbnails.CivOfKey(slotKey) != ShipThumbnails.SilhouetteCiv && !warmKeys.Contains(slotKey);

    void LateUpdate()
    {
        using var perf = PerfLateUpdate.Measure();
        ShipThumbnails.FlushRetired();
        if (ShipThumbnails.Pending == 0)
        {
            if (rt != null && ++idleFrames > ReleaseAfterIdleFrames) ReleaseTarget();
            return;
        }
        idleFrames = 0;
        EnsureRig();

        float start = Time.realtimeSinceStartup;
        int done = 0;
        bool coldDone = false;
        while (done < MaxPerFrame && ShipThumbnails.TryPeek(out int slotKey))
        {
            bool cold = IsCold(slotKey);
            if (cold && coldDone) break;   // the second cold one waits for the next frame
            ShipThumbnails.TryDequeue(out slotKey);
            ShipThumbnails.Store(slotKey, Make(slotKey));
            warmKeys.Add(slotKey);
            if (cold) coldDone = true;
            done++;
            if (Time.realtimeSinceStartup - start > BudgetSeconds) break;
        }
        while (done < MaxPerFrame && Time.realtimeSinceStartup - start <= BudgetSeconds
               && ShipThumbnails.TryDequeueDesign(out string designKey, out var req))
        {
            ShipThumbnails.StoreDesign(designKey, MakeDesign(req));
            done++;
        }
    }

    /// A designed ship's own generated model (ShipModelCache), rendered like a class hull. Falls back to the
    /// class's silhouette if the design can't be generated.
    Texture2D MakeDesign(ShipThumbnails.DesignReq req)
    {
        Texture2D result = null;
        GameObject model = null;
        try
        {
            GeneratedShip gen;
            using (PerfDesign.Measure()) gen = ShipModelCache.Acquire(req.design, req.layout, req.civ);
            if (gen != null)
            {
                model = ShipModelCache.Instantiate(gen, stage, "ThumbGenerated");   // under the inactive stage
                model.transform.localPosition = Vector3.zero;
                model.transform.localRotation = Quaternion.identity;               // generated hulls: bow +Z already
                foreach (var r in model.GetComponentsInChildren<Renderer>(true))
                {
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    r.receiveShadows = false;
                }
                HullMaterials.PrepareGenerated(model, Color.white, req.civ == ShipThumbnails.PlayerCiv ? req.civ : -1);
                result = Render(model, req.civ, false);
            }
        }
        catch (System.Exception ex)
        {
            if (!warned) { warned = true; Debug.LogWarning($"[ShipThumbnails] Could not render a designed ship ({req.civ}): {ex.Message} — using the 2D silhouette."); }
            result = null;
        }
        finally
        {
            if (stage != null && stage.gameObject.activeSelf) stage.gameObject.SetActive(false);
            if (model != null) { model.SetActive(false); Destroy(model); }
        }
        return result != null ? result : ShipThumbnails.Silhouette(req.type, req.civ, ShipThumbnails.Size, 2);
    }

    void OnDestroy()
    {
        ReleaseTarget();
        if (scratch != null) Destroy(scratch);
    }

    void ReleaseTarget()
    {
        if (cam != null) cam.targetTexture = null;
        if (rt != null) { rt.Release(); Destroy(rt); rt = null; }
    }

    Texture2D Make(int slotKey)
    {
        UnitType t = ShipThumbnails.TypeOf(slotKey);
        int civ = ShipThumbnails.CivOfKey(slotKey);
        if (civ == ShipThumbnails.SilhouetteCiv) return ShipThumbnails.Silhouette(t, -1, ShipThumbnails.Size, 2);

        Texture2D result = null;
        GameObject model = null;
        try
        {
            model = BuildModel(t, civ);
            if (model != null) result = Render(model, civ, UnitDatabase.Get(t) != null && UnitDatabase.Get(t).isStation);
        }
        catch (System.Exception ex)
        {
            if (!warned) { warned = true; Debug.LogWarning($"[ShipThumbnails] Could not render {t} ({civ}): {ex.Message} — using the 2D silhouette."); }
            result = null;
        }
        finally
        {
            if (stage != null && stage.gameObject.activeSelf) stage.gameObject.SetActive(false);
            if (model != null) { model.SetActive(false); Destroy(model); }
        }
        return result != null ? result : ShipThumbnails.Silhouette(t, civ, ShipThumbnails.Size, 2);
    }

    // ---- the stage ----

    void EnsureRig()
    {
        if (stage != null) return;
        stage = new GameObject("ShipThumbStage").transform;
        stage.SetParent(transform, false);
        stage.position = StageOrigin;

        var camGo = new GameObject("ShipThumbCam");
        camGo.transform.SetParent(stage, false);
        cam = camGo.AddComponent<Camera>();
        cam.enabled = false;                       // rendered on demand only
        cam.orthographic = true;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0f, 0f, 0f, 0f);
        cam.allowHDR = false;
        cam.allowMSAA = false;
        cam.useOcclusionCulling = false;
        cam.nearClipPlane = 0.1f;
        cam.farClipPlane = StageScale * 20f;
        var data = cam.GetUniversalAdditionalCameraData();
        if (data != null)
        {
            data.renderPostProcessing = false;
            data.antialiasing = UnityEngine.Rendering.Universal.AntialiasingMode.None;
            data.renderShadows = false;
        }

        key = MakeLight("Key", new Color(1f, 0.95f, 0.88f));
        rim = MakeLight("Rim", new Color(0.65f, 0.82f, 1f));
        fill = MakeLight("Fill", new Color(0.5f, 0.56f, 0.72f));

        scratch = new Texture2D(Capture, Capture, TextureFormat.RGBA32, false) { hideFlags = HideFlags.DontSave };
        stage.gameObject.SetActive(false);
    }

    Light MakeLight(string name, Color c)
    {
        var go = new GameObject("ShipThumb" + name);
        go.transform.SetParent(stage, false);
        var l = go.AddComponent<Light>();
        l.type = UnityEngine.LightType.Point;   // qualified: URP's namespace is imported above
        l.color = c;
        l.shadows = LightShadows.None;
        return l;
    }

    /// The hull this civilization flies for this class (its _hi LOD when it has one), under the stage,
    /// oriented bow +Z, with nothing on it that could take part in the game. Null if there is no art.
    GameObject BuildModel(UnitType t, int civ)
    {
        var entry = UnitModelLibrary.For(t);
        if (entry == null) return null;
        GameObject prefab;
        string path;
        // Every Resources.Load this item can cause happens in here (CivPathFor loads to test existence).
        using (PerfLoadPrefab.Measure())
        {
            string civPath = UnitModelLibrary.CivPathFor(t, civ);
            path = civPath != null ? civPath : entry.path;
            if (civPath != null) entry = UnitModelLibrary.EntryForPath(entry, civPath);

            prefab = UnitModelLibrary.Prefab(path + ShipLOD.HiSuffix, true);
            if (prefab == null) prefab = UnitModelLibrary.Prefab(path, true);
        }
        if (prefab == null) return null;

        var go = Instantiate(prefab, stage);       // the stage is inactive: nothing wakes up
        go.name = "Thumb_" + t;
        go.transform.localPosition = Vector3.zero;
        go.transform.rotation = entry.modelRotation;

        foreach (var c in go.GetComponentsInChildren<Collider>(true)) c.enabled = false;
        foreach (var a in go.GetComponentsInChildren<Animator>(true)) a.enabled = false;
        foreach (var r in go.GetComponentsInChildren<Renderer>(true))
        {
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
        }

        // The materials the map uses (shared copies), with the player's livery on the player's own civ.
        HullMaterials.Prepare(go, Color.white, civ == ShipThumbnails.PlayerCiv ? civ : -1);
        return go;
    }

    // ---- the capture ----

    Texture2D Render(GameObject model, int civ, bool station)
    {
        using var perf = PerfRender.Measure();
        stage.gameObject.SetActive(true);

        var rends = model.GetComponentsInChildren<Renderer>();
        if (rends.Length == 0) return null;

        // Fit the hull to StageScale and centre it on the stage.
        Bounds b = rends[0].bounds;
        for (int i = 1; i < rends.Length; i++) b.Encapsulate(rends[i].bounds);
        float largest = Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z));
        if (largest <= 1e-5f) return null;
        model.transform.localScale *= StageScale / largest;
        b = rends[0].bounds;
        for (int i = 1; i < rends.Length; i++) b.Encapsulate(rends[i].bounds);
        model.transform.position += stage.position - b.center;

        // Three-quarter view from above the starboard quarter: the bow points to the upper right.
        // Stations are looked at more from above, so their wheel reads as a wheel.
        Vector3 viewDir = station ? new Vector3(0.55f, 1.05f, -0.6f) : new Vector3(0.9f, 0.8f, -0.55f);
        viewDir.Normalize();
        var ct = cam.transform;
        ct.rotation = Quaternion.LookRotation(-viewDir, Vector3.up);
        ct.position = stage.position + viewDir * (StageScale * 5f);

        // Frame it: the oriented bounds of every mesh, projected into the camera, fitted in a circle so
        // the hull sits inside the backplate.
        float minX = float.MaxValue, maxX = float.MinValue, minY = float.MaxValue, maxY = float.MinValue;
        for (int i = 0; i < rends.Length; i++) ProjectExtents(rends[i], ct, ref minX, ref maxX, ref minY, ref maxY);
        float cx = (minX + maxX) * 0.5f, cy = (minY + maxY) * 0.5f;
        float radius = 0f;
        for (int i = 0; i < rends.Length; i++) radius = Mathf.Max(radius, ProjectRadius(rends[i], ct, cx, cy));
        if (radius <= 1e-5f) return null;
        ct.position += ct.right * cx + ct.up * cy;
        cam.orthographicSize = radius / 0.86f;

        // Lights, placed off the camera so every hull gets the same studio: warm key over the left
        // shoulder, cool rim from behind, dim fill from below. URP point lights fall off as 1/d², so the
        // intensity is the wanted irradiance × d².
        Vector3 c = stage.position;
        float d = radius * 2.6f;
        Color ring = ShipThumbnails.RingColour(civ);
        PlaceLight(key, c + (ct.up * 0.85f - ct.right * 0.75f - ct.forward * 0.9f).normalized * d, d, 1.55f);
        PlaceLight(rim, c + (ct.forward * 1.0f + ct.up * 0.55f + ct.right * 0.5f).normalized * d, d, 2.0f);
        PlaceLight(fill, c + (-ct.up * 0.6f + ct.right * 0.6f - ct.forward * 0.7f).normalized * d, d, 0.45f);
        rim.color = Color.Lerp(new Color(0.65f, 0.82f, 1f), ring, 0.45f);

        if (rt == null)
        {
            rt = new RenderTexture(Capture, Capture, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
            { name = "ShipThumbRT", antiAliasing = 1, hideFlags = HideFlags.DontSave };
            rt.Create();
        }
        cam.targetTexture = rt;

        // ---- render, read back ----
        if (blackBuf == null) blackBuf = new Color32[Capture * Capture];
        RenderInto(new Color(0f, 0f, 0f, 0f));
        var pixels = scratch.GetPixelData<Color32>(0);
        if (alphaMode == 0) alphaMode = pixels[0].a < 128 ? 1 : 2;
        bool twoPass = alphaMode == 2;
        for (int i = 0; i < blackBuf.Length; i++) blackBuf[i] = pixels[i];
        if (twoPass)
        {
            RenderInto(new Color(1f, 1f, 1f, 0f));
            pixels = scratch.GetPixelData<Color32>(0);
        }
        stage.gameObject.SetActive(false);

        return Compose(pixels, twoPass, ring);
    }

    void RenderInto(Color clear)
    {
        cam.backgroundColor = clear;
        cam.Render();
        var prev = RenderTexture.active;
        RenderTexture.active = rt;
        scratch.ReadPixels(new Rect(0, 0, Capture, Capture), 0, 0, false);
        RenderTexture.active = prev;
    }

    static void PlaceLight(Light l, Vector3 at, float d, float irradiance)
    {
        l.transform.position = at;
        l.range = d * 3f;
        l.intensity = irradiance * d * d;
    }

    static readonly Vector3[] corners = new Vector3[8];

    static void Corners(Renderer r)
    {
        Bounds lb; Matrix4x4 m;
        var mf = r.GetComponent<MeshFilter>();
        if (mf != null && mf.sharedMesh != null) { lb = mf.sharedMesh.bounds; m = r.transform.localToWorldMatrix; }
        else { lb = r.bounds; m = Matrix4x4.identity; }
        Vector3 mn = lb.min, mx = lb.max;
        for (int i = 0; i < 8; i++)
        {
            var p = new Vector3((i & 1) == 0 ? mn.x : mx.x, (i & 2) == 0 ? mn.y : mx.y, (i & 4) == 0 ? mn.z : mx.z);
            corners[i] = m.MultiplyPoint3x4(p);
        }
    }

    static void ProjectExtents(Renderer r, Transform ct, ref float minX, ref float maxX, ref float minY, ref float maxY)
    {
        Corners(r);
        for (int i = 0; i < 8; i++)
        {
            Vector3 lp = ct.InverseTransformPoint(corners[i]);
            minX = Mathf.Min(minX, lp.x); maxX = Mathf.Max(maxX, lp.x);
            minY = Mathf.Min(minY, lp.y); maxY = Mathf.Max(maxY, lp.y);
        }
    }

    static float ProjectRadius(Renderer r, Transform ct, float cx, float cy)
    {
        Corners(r);
        float best = 0f;
        for (int i = 0; i < 8; i++)
        {
            Vector3 lp = ct.InverseTransformPoint(corners[i]);
            float dx = lp.x - cx, dy = lp.y - cy;
            best = Mathf.Max(best, Mathf.Sqrt(dx * dx + dy * dy));
        }
        return best;
    }

    /// Box-filter the 256² capture to 128², then lay it over the backplate with a thin glow round the
    /// silhouette in the civilization's colour. `pixels` is the white pass in two-pass mode (the black
    /// pass is in blackBuf), else the black pass itself.
    static Texture2D Compose(Unity.Collections.NativeArray<Color32> pixels, bool twoPass, Color ring)
    {
        const int S = ShipThumbnails.Size;
        int n = S * S;
        if (shipA == null) { shipR = new float[n]; shipG = new float[n]; shipB = new float[n]; shipA = new float[n]; }
        if (outBuf == null) outBuf = new Color32[n];

        for (int oy = 0; oy < S; oy++)
            for (int ox = 0; ox < S; ox++)
            {
                float r = 0f, g = 0f, bl = 0f, a = 0f;
                for (int dy = 0; dy < 2; dy++)
                    for (int dx = 0; dx < 2; dx++)
                    {
                        int i = (oy * 2 + dy) * Capture + (ox * 2 + dx);
                        Color32 k = blackBuf[i];
                        float al;
                        if (twoPass)
                        {
                            Color32 w = pixels[i];
                            al = 1f - ((w.r - k.r) + (w.g - k.g) + (w.b - k.b)) / (3f * 255f);
                        }
                        else al = k.a / 255f;
                        // On a black clear the colour is already premultiplied by coverage.
                        r += k.r / 255f; g += k.g / 255f; bl += k.b / 255f; a += Mathf.Clamp01(al);
                    }
                int o = oy * S + ox;
                shipR[o] = r * 0.25f; shipG[o] = g * 0.25f; shipB[o] = bl * 0.25f; shipA[o] = a * 0.25f;
            }

        Color glowCol = Color.Lerp(ring, Color.white, 0.35f);
        for (int y = 0; y < S; y++)
            for (int x = 0; x < S; x++)
            {
                int o = y * S + x;
                float u = (x + 0.5f) / S * 2f - 1f, v = (y + 0.5f) / S * 2f - 1f;
                ShipThumbnails.Backplate(u, v, S, ring, out Color bp, out float ba);

                // Premultiplied "over", back to front: plate, glow, hull.
                float pr = bp.r * ba, pg = bp.g * ba, pb = bp.b * ba, pa = ba;

                float near = 0f;
                for (int ny = -1; ny <= 1; ny++)
                    for (int nx = -1; nx <= 1; nx++)
                    {
                        int sx = x + nx, sy = y + ny;
                        if (sx < 0 || sy < 0 || sx >= S || sy >= S) continue;
                        near = Mathf.Max(near, shipA[sy * S + sx]);
                    }
                float ga = near * (1f - shipA[o]) * 0.7f;
                pr = glowCol.r * ga + pr * (1f - ga); pg = glowCol.g * ga + pg * (1f - ga);
                pb = glowCol.b * ga + pb * (1f - ga); pa = ga + pa * (1f - ga);

                float sa = Mathf.Clamp01(shipA[o]);
                pr = shipR[o] + pr * (1f - sa); pg = shipG[o] + pg * (1f - sa);
                pb = shipB[o] + pb * (1f - sa); pa = sa + pa * (1f - sa);

                float inv = pa > 0.0001f ? 1f / pa : 0f;
                outBuf[o] = new Color32((byte)(Mathf.Clamp01(pr * inv) * 255f), (byte)(Mathf.Clamp01(pg * inv) * 255f),
                                        (byte)(Mathf.Clamp01(pb * inv) * 255f), (byte)(Mathf.Clamp01(pa) * 255f));
            }

        return ShipThumbnails.Finish(outBuf, S, "ShipThumb");
    }
}

/// Keeps a RawImage showing its thumbnail: swaps the placeholder for the real picture when it is ready
/// and re-asks after an invalidation. A field compare per frame once ready.
public class ShipThumbView : MonoBehaviour
{
    RawImage img;
    UnitType type;
    int civ;
    bool bound, ready;
    int seenGen = -1;
    // Following a ship's own design (2026-12-10): its key is recomputed only when the ship's look changes
    // (refit = new layout string, the looks setting, a layout-less ship's library design) — no per-frame work
    // beyond two reference compares.
    Unit unit;
    string designKey;
    string seenLayout;
    bool seenLooks;
    int seenLib;

    public void Set(RawImage image, UnitType t, int c)
    {
        img = image;
        type = t; civ = c;
        unit = null; designKey = null;
        bound = true; ready = false;
        Refresh();
    }

    public void SetUnit(RawImage image, Unit u)
    {
        img = image;
        unit = u;
        bound = true; ready = false;
        Rekey();
        Refresh();
    }

    /// A fixed design key (a library design's card).
    public void SetKey(RawImage image, string key, UnitType t, int c)
    {
        img = image;
        unit = null;
        type = t; civ = c; designKey = key;
        bound = true; ready = false;
        Refresh();
    }

    void Rekey()
    {
        if (unit == null) return;
        type = unit.type;
        civ = ShipThumbnails.CivOf(unit);
        seenLayout = unit.designLayout;
        seenLooks = ShipModelGen.Generated;
        seenLib = ShipDesignLibrary.Version;
        designKey = ShipThumbnails.DesignKey(unit);
    }

    bool UnitLookMoved()
    {
        if (unit == null) return false;
        if (!ReferenceEquals(unit.designLayout, seenLayout) || ShipModelGen.Generated != seenLooks) return true;
        return string.IsNullOrEmpty(seenLayout) && unit.FromDesign && ShipDesignLibrary.Version != seenLib;
    }

    void Refresh()
    {
        if (UnitLookMoved()) Rekey();
        var tex = designKey != null ? ShipThumbnails.GetDesign(designKey, type, civ, out ready) : ShipThumbnails.Get(type, civ, out ready);
        seenGen = ShipThumbnails.Generation;
        if (img != null && img.texture != tex) img.texture = tex;
    }

    // A view hidden while its picture was replaced still points at the retired (destroyed) texture;
    // re-ask on show so it never draws a frame of nothing before Update catches up.
    void OnEnable() { if (bound) Refresh(); }

    void Update()
    {
        if (!bound) return;
        if (ready && seenGen == ShipThumbnails.Generation && !UnitLookMoved()) return;
        if (unit != null && seenGen != ShipThumbnails.Generation) Rekey();   // species / livery change: civ may differ
        Refresh();
    }
}

/// The thumbnail's own hover tip (the ship type). Like HoverTip, but when the pointer leaves the
/// picture for the row it sits in, the row's own tip comes back instead of nothing.
public class ShipThumbTip : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    public string text;
    bool showing;

    public void OnPointerEnter(PointerEventData e)
    {
        if (string.IsNullOrEmpty(text)) return;
        TooltipManager.Instance.ShowAtCursorDelayed(text);
        showing = true;
    }

    public void OnPointerExit(PointerEventData e)
    {
        if (!showing) return;
        showing = false;
        HoverTip parentTip = transform.parent != null ? transform.parent.GetComponentInParent<HoverTip>() : null;
        Transform over = (e != null && e.pointerCurrentRaycast.gameObject != null) ? e.pointerCurrentRaycast.gameObject.transform : null;
        if (parentTip != null && !string.IsNullOrEmpty(parentTip.text) && over != null && over.IsChildOf(parentTip.transform))
            TooltipManager.Instance.ShowAtCursor(parentTip.text);
        else TooltipManager.Instance.Hide();
    }

    void OnDisable()
    {
        if (!showing) return;
        showing = false;
        TooltipManager.HideIfAlive();
    }
}
