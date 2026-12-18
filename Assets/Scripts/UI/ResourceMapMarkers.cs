using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;
using UnityEngine.UI;

// ============================================================================================
// WHERE IS THE METAL? — resource symbols on the map (2026-12-09)
//
// While a survey index overlay is up (IndexToggles — the index buttons on the map), the best ground for
// it is marked with the symbol of the resource that index finds (ResourceIcons.ForIndex): a crystal cluster on
// the richest mineral seams, a droplet on the best water, wheat on the most fertile soil, a bolt on the
// best geothermal / wind / solar sites. The wash says "this region"; the symbols say "this is metal, and
// here is the best of it" at a glance.
//
// PICKING THE SPOTS: the world is cut into blocks sized so there are ~3 candidates per icon allowed; each
// block offers its best cell at or above the index's floor (a local maximum), candidates are taken best
// first, and a candidate is dropped if it is too close to one already taken (distance measured across
// the horizontal wrap). Marginal ground (the bottom quarter of the range between the floor and the
// world's best) is never marked. At most MaxIcons in total, shared between the active indexes.
//
// COST: the pick walks every cell once per active index — only when the KEY changes (world, active
// indexes, their survey completion, Dev Mode), checked four times a second. Markers are pooled Images
// in normalised map space (they follow pan/zoom for free); their pixel size follows the zoom within
// MinPx..MaxPx, rewritten only when the map's size actually changes. Nothing allocates per frame.
//
// An index whose level-2 survey is still running is not marked: its bands are not final, and a symbol
// would point at ground the survey has not resolved yet. The wrap mirror is NOT given markers (the
// copy across the seam shows the ground only); that is deliberate and harmless.
// ============================================================================================
public class ResourceMapMarkers : MonoBehaviour
{
    /// The world whose map this layer sits on.
    public System.Func<CelestialBody> Body;
    /// Whether the map is on screen at all.
    public System.Func<bool> Visible;

    public const int MaxIcons = 40;
    const float MinPx = 14f, MaxPx = 26f;
    const float CellsPerIcon = 1.5f;     // icon size in map cells before the clamp

    RectTransform holder, map;
    readonly List<Image> pool = new List<Image>();
    readonly List<SurfaceIndexKind> active = new List<SurfaceIndexKind>();
    readonly List<Cand> candidates = new List<Cand>();
    readonly List<Cand> chosen = new List<Cand>();
    int shown;
    int gridW = 1;
    long key = long.MinValue;
    float nextCheck;
    float lastPx = -1f;

    struct Cand
    {
        public int x, y;
        public float v;
        public SurfaceIndexKind kind;
    }

    static readonly System.Comparison<Cand> ByValueDesc = (a, b) => b.v.CompareTo(a.v);

    /// Add the layer under `mapRT`. Call it where it should sit in the map's draw order (above the
    /// overlays and pieces, below the hover frame and markers).
    public static ResourceMapMarkers Create(RectTransform mapRT)
    {
        var go = UIFactory.NewUI(mapRT, "ResourceMarkers");
        var rt = go.GetComponent<RectTransform>();
        UIFactory.Stretch(rt);
        var m = go.AddComponent<ResourceMapMarkers>();
        m.map = mapRT;
        m.holder = UIFactory.NewUI(rt, "Icons").GetComponent<RectTransform>();
        UIFactory.Stretch(m.holder);
        return m;
    }

    void Update()
    {
        bool vis = Visible == null || Visible();
        CelestialBody b = Body != null ? Body() : null;
        if (!vis || b == null || b.surface == null) { SetHolder(false); return; }
        SetHolder(true);

        if (Time.unscaledTime >= nextCheck)
        {
            nextCheck = Time.unscaledTime + 0.25f;
            long k = KeyFor(b);
            if (k != key)
            {
                key = k;
                Rebuild(b);
                lastPx = -1f;
            }
        }
        if (shown > 0) Resize();
    }

    void SetHolder(bool on)
    {
        if (holder != null && holder.gameObject.activeSelf != on) holder.gameObject.SetActive(on);
    }

    static long Mix(long k, int v) => unchecked((k ^ v) * 1099511628211L);

    long KeyFor(CelestialBody b)
    {
        long k = 1469598103934665603L;
        k = Mix(k, RuntimeHelpers.GetHashCode(b));
        k = Mix(k, RuntimeHelpers.GetHashCode(b.surface));
        k = Mix(k, b.surface.width);
        k = Mix(k, b.surface.height);
        // A terraform step patches the grid IN PLACE now (2026-12-10), so the surface object above no
        // longer changes when the climate does — the climate the indexes read does, so key on that.
        k = Mix(k, b.terrainParams.heat.GetHashCode());
        k = Mix(k, b.terrainParams.moisture.GetHashCode());
        k = Mix(k, b.terrainParams.SeaLevelOrNeutral.GetHashCode());
        k = Mix(k, b.atmospheres.GetHashCode());
        k = Mix(k, b.biosphereActive ? 1 : 0);
        k = Mix(k, GameMode.DevMode ? 1 : 0);
        IndexToggles.Active(b, active);
        // The active grids made current first, so a bake they need is already counted in DataVersion
        // (otherwise the next check would see it move and rebuild a second time for nothing).
        for (int i = 0; i < active.Count; i++) SurfaceIndex.Values(b, active[i]);
        k = Mix(k, SurfaceIndex.DataVersion);
        for (int i = 0; i < active.Count; i++)
        {
            var kind = active[i];
            k = Mix(k, (int)kind * 2 + (Survey.RevealOf(b, kind).complete ? 1 : 0));
        }
        return k;
    }

    void Rebuild(CelestialBody b)
    {
        chosen.Clear();
        int w = b.surface.width, h = b.surface.height;
        gridW = Mathf.Max(1, w);

        // `active` was filled by KeyFor this tick. Only finished, resource-bearing indexes are marked.
        int kinds = 0;
        for (int i = 0; i < active.Count; i++)
            if (Markable(b, active[i])) kinds++;
        if (kinds == 0 || w <= 0 || h <= 0) { Show(0); return; }

        int perKind = Mathf.Max(4, MaxIcons / kinds);
        int block = Mathf.Max(2, Mathf.RoundToInt(Mathf.Sqrt(w * h / (float)(perKind * 3))));
        float minSep = block * 1.25f;

        for (int ki = 0; ki < active.Count && chosen.Count < MaxIcons; ki++)
        {
            var kind = active[ki];
            if (!Markable(b, kind)) continue;

            float floor = SurfaceIndex.Floor(kind);
            // The world's cached value grid (one lookup), not Get per tile.
            var vals = SurfaceIndex.Values(b, kind);
            if (vals == null || vals.Length != w * h) continue;
            float best = -1f;
            candidates.Clear();
            for (int by = 0; by < h; by += block)
                for (int bx = 0; bx < w; bx += block)
                {
                    float top = -1f;
                    int tx = 0, ty = 0;
                    int ymax = Mathf.Min(by + block, h), xmax = Mathf.Min(bx + block, w);
                    for (int y = by; y < ymax; y++)
                        for (int x = bx; x < xmax; x++)
                        {
                            float v = vals[y * w + x];
                            if (v >= floor && v > top) { top = v; tx = x; ty = y; }
                        }
                    if (top < 0f) continue;
                    candidates.Add(new Cand { x = tx, y = ty, v = top, kind = kind });
                    if (top > best) best = top;
                }
            if (candidates.Count == 0) continue;

            candidates.Sort(ByValueDesc);
            float cut = floor + (best - floor) * 0.25f;   // never mark the marginal fringe
            int taken = 0;
            for (int i = 0; i < candidates.Count; i++)
            {
                if (taken >= perKind || chosen.Count >= MaxIcons) break;
                var c = candidates[i];
                if (c.v < cut) break;   // sorted: everything after is lower still
                if (!FarEnough(c, minSep, w, h)) continue;
                chosen.Add(c);
                taken++;
            }
        }
        Show(chosen.Count);
    }

    static bool Markable(CelestialBody b, SurfaceIndexKind k)
        => ResourceIcons.ForIndex(k, out _) && Survey.RevealOf(b, k).complete;

    /// Spacing test, horizontal distance measured across the wrap. Markers of different indexes may sit
    /// a little closer than two of the same one. A cube-sphere atlas does not wrap: the spacing is in
    /// the picture (markers are drawn where their cells are drawn).
    bool FarEnough(Cand c, float minSep, int w, int h)
    {
        bool wraps = !SphereGrid.IsCube(w, h);
        for (int i = 0; i < chosen.Count; i++)
        {
            var o = chosen[i];
            float dx = Mathf.Abs(c.x - o.x);
            if (wraps) dx = Mathf.Min(dx, w - dx);
            float dy = c.y - o.y;
            float need = o.kind == c.kind ? minSep : minSep * 0.6f;
            if (dx * dx + dy * dy < need * need) return false;
        }
        return true;
    }

    void Show(int n)
    {
        var b = Body != null ? Body() : null;
        int w = b != null && b.surface != null ? b.surface.width : 1;
        int h = b != null && b.surface != null ? b.surface.height : 1;

        while (pool.Count < n)
        {
            var go = UIFactory.NewUI(holder, "Res");
            var img = go.AddComponent<Image>();
            img.raycastTarget = false;
            img.preserveAspect = true;
            var rt = img.rectTransform;
            rt.pivot = new Vector2(0.5f, 0.5f);
            pool.Add(img);
        }

        int used = 0;
        for (int i = 0; i < n; i++)
        {
            var c = chosen[i];
            if (!ResourceIcons.ForIndex(c.kind, out var res)) continue;
            var sprite = ResourceIcons.SpriteOf(res);
            if (sprite == null) continue;
            var img = pool[used++];
            img.sprite = sprite;
            img.color = new Color(1f, 1f, 1f, 0.95f);
            var rt = img.rectTransform;
            var at = new Vector2((c.x + 0.5f) / w, (c.y + 0.5f) / h);
            rt.anchorMin = at; rt.anchorMax = at;
            rt.anchoredPosition = Vector2.zero;
            if (!img.gameObject.activeSelf) img.gameObject.SetActive(true);
        }
        for (int i = used; i < pool.Count; i++)
            if (pool[i] != null && pool[i].gameObject.activeSelf) pool[i].gameObject.SetActive(false);
        shown = used;
    }

    /// Size follows the zoom: ~1.5 map cells, clamped so a symbol is always readable and never a blob.
    void Resize()
    {
        if (map == null) return;
        float cellPx = map.rect.width / gridW;
        float px = Mathf.Clamp(cellPx * CellsPerIcon, MinPx, MaxPx);
        if (Mathf.Abs(px - lastPx) < 0.25f) return;
        lastPx = px;
        var size = new Vector2(px, px);
        for (int i = 0; i < shown && i < pool.Count; i++)
            pool[i].rectTransform.sizeDelta = size;
    }
}
