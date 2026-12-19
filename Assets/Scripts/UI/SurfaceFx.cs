using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

// ============================================================================================
// THE LIVING SURFACE — building animations, areas of effect, and power flow (2026-10-10)
//
// One component on the Planet View's map, drawing on its own layers above the buildings. Three jobs:
//
//   ANIMATIONS    Small effects that say what each building is DOING: smoke from combustion stacks
//                 and factories, steam from turbines, reactors and geothermal vents, wind-turbine blades
//                 turning, sparks at the mine head and on the shipyard slips, farmers ploughing the
//                 fields (FARMERS below: one per three chained farm tiles), panels glinting, water running past the hydro dam, windows twinkling
//                 in the habitats and the city, and blinking beacons on masts, labs, the spaceport and
//                 the capitol. A building that wants power and is not getting it stands STILL and shows
//                 a slow red warning blink instead — the animation is a status readout, not decoration.
//
//   AREA OF EFFECT  Hover a utility, select it, or hold one while placing it, and its reach is drawn
//                 on the ground: a power plant's or pylon's lit area (PowerGrid.CoverageOf — the real
//                 rule, not a picture of it), and a support building's area (SupportBuildings: the
//                 Mines / plants / farms it boosts).
//
//   POWER FLOW    Click anything standing on a grid and the grid shows itself working: its
//                 transmission spans drawn between plants and pylons, a feed line to every building it
//                 powers (a thin, paler ADJACENCY LINK for a building fed through its neighbour rather than
//                 lit by a disc — PowerGrid's hop rule, drawn), and bright pulses running out from the generators along every one of them —
//                 quick and gold on a healthy grid, slow and amber when it is short, red when it has
//                 failed (PowerGrid.SupplyColor).
//
// Everything is drawn in the map's own normalised space, so it pans and zooms with the terrain; below a
// few pixels per tile the animations step aside, because at that zoom they would only be noise.
// ============================================================================================
public class SurfaceFx : MonoBehaviour
{
    // ---- Wiring from the Planet View -----------------------------------------------------------
    public System.Func<CelestialBody> Body;
    public System.Func<bool> Visible;                       // window open and the host map showing
    public System.Func<Vector2Int?> Hover;                  // the host-map cell under the cursor
    public System.Func<SurfaceBuildingType?> Held;          // a structure in hand, if any
    public System.Func<int> HeldRotation;

    RectTransform root, content, aoeLayer, flowLayer, animLayer;   // `content` is what hides — never root,
                                                                    // or LateUpdate would stop with it

    public static SurfaceFx Create(RectTransform mapRT)
    {
        var go = UIFactory.NewUI(mapRT, "SurfaceFx");
        var fx = go.AddComponent<SurfaceFx>();
        fx.root = go.GetComponent<RectTransform>();
        UIFactory.Stretch(fx.root);
        fx.content = UIFactory.NewUI(fx.root, "Content").GetComponent<RectTransform>();
        UIFactory.Stretch(fx.content);
        fx.aoeLayer = fx.Layer("AreaOfEffect");
        fx.flowLayer = fx.Layer("PowerFlow");
        fx.animLayer = fx.Layer("Animations");
        BuildingAnimator.Attach(fx);   // every class's working animation but the farms' (UI/BuildingAnimator.cs)
        SurfaceTraffic.Attach(fx);     // haulers, shuttles and construction convoys (Visual/SurfaceTraffic.cs)
        return fx;
    }

    RectTransform Layer(string name)
    {
        var rt = UIFactory.NewUI(content, name).GetComponent<RectTransform>();
        UIFactory.Stretch(rt);
        return rt;
    }

    // ---- Geometry --------------------------------------------------------------------------------

    int W => cur != null && cur.surface != null ? cur.surface.width : 1;
    int H => cur != null && cur.surface != null ? cur.surface.height : 1;
    float TilePx => root.rect.width / Mathf.Max(1, W);

    /// Grid coordinates (cell units, cell centre = x + 0.5) -> local pixels in the layer.
    Vector2 Local(float gx, float gy)
    {
        var r = root.rect;
        return new Vector2((gx / W - 0.5f) * r.width, (gy / H - 0.5f) * r.height);
    }

    static Vector2 Centre(List<Vector2Int> cells)
    {
        if (cells == null || cells.Count == 0) return Vector2.zero;
        float sx = 0f, sy = 0f;
        foreach (var c in cells) { sx += c.x + 0.5f; sy += c.y + 0.5f; }
        return new Vector2(sx / cells.Count, sy / cells.Count);
    }

    static void Bounds(List<Vector2Int> cells, out Vector2 min, out Vector2 max)
    {
        min = new Vector2(float.MaxValue, float.MaxValue); max = new Vector2(float.MinValue, float.MinValue);
        foreach (var c in cells)
        {
            min = Vector2.Min(min, new Vector2(c.x, c.y));
            max = Vector2.Max(max, new Vector2(c.x + 1, c.y + 1));
        }
    }

    // ---- Tiny procedural sprites -----------------------------------------------------------------

    static Texture2D softDot, bladeTex, squareTex;

    static Texture2D SoftDot()
    {
        if (softDot != null) return softDot;
        const int n = 32;
        softDot = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        var px = new Color32[n * n];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(n / 2f, n / 2f)) / (n / 2f);
                byte a = (byte)(Mathf.Clamp01(1f - d) * Mathf.Clamp01(1f - d) * 255f);
                px[y * n + x] = new Color32(255, 255, 255, a);
            }
        softDot.SetPixels32(px); softDot.Apply(false, true);
        return softDot;
    }

    static Texture2D Blades()
    {
        if (bladeTex != null) return bladeTex;
        const int n = 32;
        bladeTex = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Point };
        var px = new Color32[n * n];
        for (int k = 0; k < 3; k++)
        {
            float a = k * Mathf.PI * 2f / 3f + Mathf.PI / 2f;
            for (float t = 0; t < 14f; t += 0.25f)
            {
                int x = Mathf.RoundToInt(16 + Mathf.Cos(a) * t), y = Mathf.RoundToInt(16 + Mathf.Sin(a) * t);
                for (int w = -1; w <= 0; w++)
                {
                    int xx = Mathf.Clamp(x + w, 0, n - 1), yy = Mathf.Clamp(y, 0, n - 1);
                    px[yy * n + xx] = new Color32(245, 248, 252, 255);
                }
            }
        }
        for (int y = 14; y < 18; y++) for (int x = 14; x < 18; x++) px[y * n + x] = new Color32(200, 205, 212, 255);
        bladeTex.SetPixels32(px); bladeTex.Apply(false, true);
        return bladeTex;
    }

    static Texture2D Square()
    {
        if (squareTex != null) return squareTex;
        squareTex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        squareTex.SetPixels32(new[] { new Color32(255, 255, 255, 255), new Color32(255, 255, 255, 255), new Color32(255, 255, 255, 255), new Color32(255, 255, 255, 255) });
        squareTex.Apply(false, true);
        return squareTex;
    }

    // Particles and pulses are short-lived and constant (a smoke puff every half second per stack, a
    // pulse per span several times a second), so their images are pooled rather than created and
    // destroyed each time: a GameObject per puff was steady garbage and a canvas rebuild per spawn.
    readonly Stack<RawImage> animPool = new Stack<RawImage>(), flowPool = new Stack<RawImage>();

    RawImage Dot(RectTransform layer, Stack<RawImage> pool, Color c)
    {
        while (pool.Count > 0)
        {
            var r = pool.Pop();
            if (r == null) continue;
            r.color = c; r.enabled = true;
            return r;
        }
        return Sprite(layer, SoftDot(), c);
    }

    static void Recycle(RawImage img, Stack<RawImage> pool)
    {
        if (img == null) return;
        img.enabled = false;
        pool.Push(img);
    }

    RawImage Sprite(RectTransform parent, Texture2D tex, Color c)
    {
        var img = UIFactory.NewUI(parent, "fx").AddComponent<RawImage>();
        img.texture = tex; img.color = c; img.raycastTarget = false;
        var rt = img.rectTransform;
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        return img;
    }

    // ==============================================================================================
    // ANIMATIONS
    // ==============================================================================================

    enum Kind { Puff, Spin, Blink, Spark, Glint, Flow, Twinkle, Warning }

    class Emitter
    {
        public Kind kind;
        public PlacedBuilding p;
        public Vector2 at;           // grid units
        public Vector2 min, max;     // footprint bounds, grid units
        public Color color;
        public float period, phase, size, timer;
        public RawImage img;         // for persistent effects (spin, blink, mover, glint, warning)
    }

    class Particle
    {
        public RawImage img;
        public Vector2 at, vel;      // grid units, grid units / s
        public float age, life, size0, size1;
        public Color color;
    }

    readonly List<Emitter> emitters = new List<Emitter>();
    readonly List<Particle> particles = new List<Particle>();
    readonly Stack<Particle> spareParticles = new Stack<Particle>();
    CelestialBody cur;
    string animSig;
    float nextSigCheck;
    const int MaxParticles = 260;
    const float MinAnimTilePx = 7f;

    static readonly Color Smoke = new Color(0.42f, 0.42f, 0.44f, 0.75f);
    static readonly Color Steam = new Color(0.95f, 0.97f, 1f, 0.7f);
    static readonly Color Spark = new Color(1f, 0.8f, 0.35f, 1f);
    static readonly Color Beacon = new Color(1f, 0.25f, 0.2f, 1f);
    static readonly Color Lamp = new Color(1f, 0.9f, 0.55f, 1f);

    string BuildSignature(CelestialBody b)
    {
        var sb = new System.Text.StringBuilder();
        sb.Append(b != null ? b.GetHashCode() : 0).Append('|');
        if (b != null)
            // TileCount too: a drawn building (a farm painted four tiles bigger) keeps its origin and
            // rotation, and without it the emitters would stay on the old footprint.
            foreach (var p in SurfaceBuildManager.On(b))
                sb.Append(p.type).Append(',').Append(p.x).Append(',').Append(p.y).Append(',').Append(p.rotation)
                  .Append(',').Append(p.TileCount).Append(';');
        // A repainted field can keep its origin and tile count; the farm hash sees its cells.
        sb.Append("F").Append(FarmHash(b));
        return sb.ToString();
    }

    void RebuildEmitters(CelestialBody b)
    {
        foreach (var e in emitters) if (e.img != null) Destroy(e.img.gameObject);
        emitters.Clear();
        foreach (var pt in particles) { Recycle(pt.img, animPool); spareParticles.Push(pt); }
        particles.Clear();
        SyncFarmers(b);
        if (b?.surface == null) return;

        foreach (var p in SurfaceBuildManager.On(b))
        {
            if (p == null || BuildingAnimator.Owns(p.Type)) continue;   // animated by BuildingAnimator instead
            var cells = SurfaceBuildingDatabase.Footprint(p);
            if (cells == null || cells.Count == 0) continue;
            Bounds(cells, out var mn, out var mx);
            var top = new Vector2(mx.x - 0.35f, mx.y - 0.25f);            // a stack / mast near the top right
            float ph = (p.x * 0.37f + p.y * 0.71f) % 1f;                     // so a row of masts doesn't blink in unison

            switch (p.Type)
            {
                case SurfaceBuildingType.CombustionPlant:
                    Add(Kind.Puff, p, top, mn, mx, Smoke, 0.55f, ph, 0.7f);
                    break;
                case SurfaceBuildingType.Factory:
                case SurfaceBuildingType.Refinery:
                    Add(Kind.Puff, p, top, mn, mx, Smoke, 0.8f, ph, 0.6f);
                    Add(Kind.Spark, p, Centre(cells), mn, mx, Spark, 0.5f, ph, 0.18f);
                    break;
                case SurfaceBuildingType.SteamTurbine:
                case SurfaceBuildingType.GeothermalPlant:
                    Add(Kind.Puff, p, top, mn, mx, Steam, 0.45f, ph, 0.8f);
                    break;
                case SurfaceBuildingType.FissionReactor:
                    Add(Kind.Puff, p, new Vector2((mn.x + mx.x) / 2f, mx.y - 0.2f), mn, mx, Steam, 0.35f, ph, 1f);
                    Add(Kind.Blink, p, top, mn, mx, Beacon, 1.6f, ph, 0.16f);
                    break;
                case SurfaceBuildingType.FusionReactor:
                    Add(Kind.Twinkle, p, Centre(cells), mn, mx, new Color(0.5f, 0.9f, 1f, 1f), 0.25f, ph, 0.22f);
                    break;
                case SurfaceBuildingType.WindFarm:
                    foreach (var c in cells) Add(Kind.Spin, p, new Vector2(c.x + 0.5f, c.y + 0.62f), mn, mx, Color.white, 1f, ph, 0.85f);
                    break;
                case SurfaceBuildingType.Mine:
                    foreach (var c in cells) Add(Kind.Spark, p, new Vector2(c.x + 0.5f, c.y + 0.25f), mn, mx, Spark, 0.7f, ph + c.x * 0.13f, 0.14f);
                    break;
                // Farm: no emitter — its farmers are laid out per PATCH of chained fields (FARMERS below).
                case SurfaceBuildingType.SolarArray:
                    Add(Kind.Glint, p, Centre(cells), mn, mx, new Color(1f, 1f, 1f, 0.85f), 4.5f, ph, 0.5f);
                    break;
                case SurfaceBuildingType.HydroPlant:
                    Add(Kind.Flow, p, Centre(cells), mn, mx, new Color(0.7f, 0.9f, 1f, 0.9f), 0.25f, ph, 0.14f);
                    break;
                case SurfaceBuildingType.Habitat:
                case SurfaceBuildingType.CityBlock:
                case SurfaceBuildingType.Settlement:
                case SurfaceBuildingType.Town:
                case SurfaceBuildingType.City:
                    Add(Kind.Twinkle, p, Centre(cells), mn, mx, Lamp, 0.35f, ph, 0.12f);
                    break;
                case SurfaceBuildingType.PowerNode:
                    Add(Kind.Blink, p, new Vector2(mn.x + 0.5f, mx.y - 0.2f), mn, mx, Beacon, 1.2f, ph, 0.18f);
                    break;
                case SurfaceBuildingType.ResearchOutpost:
                case SurfaceBuildingType.ResearchCenter:
                    Add(Kind.Blink, p, top, mn, mx, new Color(0.4f, 0.9f, 1f, 1f), 1.4f, ph, 0.16f);
                    break;
                case SurfaceBuildingType.Spaceport:
                    Add(Kind.Blink, p, new Vector2(mn.x + 0.3f, mn.y + 0.3f), mn, mx, Lamp, 0.9f, ph, 0.14f);
                    Add(Kind.Blink, p, new Vector2(mx.x - 0.3f, mn.y + 0.3f), mn, mx, Lamp, 0.9f, ph + 0.5f, 0.14f);
                    Add(Kind.Blink, p, top, mn, mx, Beacon, 1.5f, ph, 0.16f);
                    break;
                case SurfaceBuildingType.SurfaceShipyard:
                    Add(Kind.Spark, p, Centre(cells), mn, mx, new Color(0.7f, 0.9f, 1f, 1f), 0.25f, ph, 0.16f);
                    Add(Kind.Blink, p, top, mn, mx, Beacon, 1.3f, ph, 0.16f);
                    break;
                case SurfaceBuildingType.PlanetCapitol:
                case SurfaceBuildingType.ColonyShipBase:
                case SurfaceBuildingType.CityCenter:
                    Add(Kind.Blink, p, top, mn, mx, new Color(0.45f, 1f, 0.6f, 1f), 1.8f, ph, 0.2f);
                    Add(Kind.Twinkle, p, Centre(cells), mn, mx, Lamp, 0.5f, ph, 0.1f);
                    break;
                case SurfaceBuildingType.Capacitor:
                    Add(Kind.Blink, p, Centre(cells), mn, mx, new Color(0.4f, 0.85f, 1f, 1f), 2.4f, ph, 0.2f);
                    break;
            }

            // A building that WANTS power and isn't getting it gets a slow red warning instead of its
            // working animation (ApplyWorking below hides the rest).
            if (p.Info.powerDraw > 0f)
                Add(Kind.Warning, p, new Vector2(mn.x + 0.3f, mx.y - 0.3f), mn, mx, new Color(1f, 0.2f, 0.15f, 1f), 1.1f, 0f, 0.3f);
        }
    }

    void Add(Kind k, PlacedBuilding p, Vector2 at, Vector2 mn, Vector2 mx, Color c, float period, float phase, float size)
    {
        var e = new Emitter { kind = k, p = p, at = at, min = mn, max = mx, color = c, period = period, phase = phase, size = size, timer = phase * period };
        switch (k)
        {
            case Kind.Spin: e.img = Sprite(animLayer, Blades(), c); break;
            case Kind.Blink:
            case Kind.Warning: e.img = Sprite(animLayer, SoftDot(), c); break;
            case Kind.Glint: e.img = Sprite(animLayer, SoftDot(), c); break;
        }
        emitters.Add(e);
    }

    bool Working(PlacedBuilding p)
        => p.Info.powerDraw <= 0f || PowerGrid.PowerFactor(cur, p) >= 0.999f;

    void TickAnimations(float dt, float t)
    {
        bool show = TilePx >= MinAnimTilePx;
        animLayer.gameObject.SetActive(show);
        if (!show) return;
        float px = TilePx;
        // 2026-12-18: emission follows the graphics particles dial (x1 at Medium; Low puffs 40% as often).
        float rate = GraphicsQuality.ParticleInterval(1f);

        foreach (var e in emitters)
        {
            bool working = Working(e.p);
            if (e.kind == Kind.Warning)
            {
                bool on = !working && Mathf.Repeat(t + e.phase, e.period) < e.period * 0.5f;
                Place(e.img, e.at, e.size * px, e.color, on ? 1f : 0f);
                continue;
            }
            if (!working) { if (e.img != null) e.img.enabled = false; continue; }

            switch (e.kind)
            {
                case Kind.Puff:
                    e.timer -= dt;
                    if (e.timer <= 0f)
                    {
                        e.timer = e.period * rate * Random.Range(0.8f, 1.2f);
                        Emit(e.at + new Vector2(Random.Range(-0.08f, 0.08f), 0f), new Vector2(Random.Range(0.05f, 0.18f), Random.Range(0.45f, 0.65f)),
                             2.2f, e.size * 0.35f, e.size, e.color);
                    }
                    break;
                case Kind.Spark:
                    e.timer -= dt;
                    if (e.timer <= 0f)
                    {
                        e.timer = e.period * rate * Random.Range(0.5f, 1.5f);
                        var at = e.at + new Vector2(Random.Range(-0.25f, 0.25f), Random.Range(-0.15f, 0.15f));
                        for (int i = 0; i < 3; i++)
                            Emit(at, new Vector2(Random.Range(-0.6f, 0.6f), Random.Range(0.2f, 0.9f)), 0.35f, e.size, e.size * 0.4f, e.color);
                    }
                    break;
                case Kind.Twinkle:
                    e.timer -= dt;
                    if (e.timer <= 0f)
                    {
                        e.timer = e.period * rate * Random.Range(0.5f, 1.6f);
                        var at = new Vector2(Random.Range(e.min.x + 0.15f, e.max.x - 0.15f), Random.Range(e.min.y + 0.15f, e.max.y - 0.15f));
                        Emit(at, Vector2.zero, 0.9f, e.size, e.size, e.color);
                    }
                    break;
                case Kind.Flow:
                    e.timer -= dt;
                    if (e.timer <= 0f)
                    {
                        e.timer = e.period * rate * Random.Range(0.6f, 1.4f);
                        var at = new Vector2(e.min.x + 0.1f, Random.Range(e.min.y + 0.2f, e.max.y - 0.2f));
                        Emit(at, new Vector2(Mathf.Max(0.6f, (e.max.x - e.min.x) / 1.6f), 0f), 1.6f, e.size, e.size, e.color);
                    }
                    break;
                case Kind.Spin:
                    Place(e.img, e.at, e.size * px, e.color, 1f);
                    e.img.rectTransform.localRotation = Quaternion.Euler(0f, 0f, -(t * 160f + e.phase * 360f));
                    break;
                case Kind.Blink:
                {
                    float k = Mathf.Repeat(t / e.period + e.phase, 1f);
                    float a = k < 0.18f ? 1f : Mathf.Max(0f, 0.25f - (k - 0.18f));
                    Place(e.img, e.at, e.size * px * (0.8f + 0.4f * a), e.color, a);
                    break;
                }
                case Kind.Glint:
                {
                    float k = Mathf.Repeat(t / e.period + e.phase, 1f);
                    bool on = k < 0.18f;
                    var at = Vector2.Lerp(e.min + new Vector2(0.2f, 0.2f), e.max - new Vector2(0.2f, 0.2f), k / 0.18f);
                    Place(e.img, at, e.size * px, e.color, on ? Mathf.Sin(k / 0.18f * Mathf.PI) : 0f);
                    break;
                }
            }
        }

        TickFarmers(dt, t, px);

        // Particles: drift, grow, fade.
        for (int i = particles.Count - 1; i >= 0; i--)
        {
            var pt = particles[i];
            pt.age += dt;
            if (pt.age >= pt.life || pt.img == null)
            {
                Recycle(pt.img, animPool);
                spareParticles.Push(pt);
                particles.RemoveAt(i);
                continue;
            }
            float k = pt.age / pt.life;
            pt.at += pt.vel * dt;
            Place(pt.img, pt.at, Mathf.Lerp(pt.size0, pt.size1, k) * px, pt.color, pt.color.a * (1f - k));
        }
    }

    void Emit(Vector2 at, Vector2 vel, float life, float s0, float s1, Color c)
    {
        if (particles.Count >= GraphicsQuality.Particles(MaxParticles, 60)) return;   // 2026-12-18: x the particles dial
        // The Particle records are pooled too (spareParticles): the farmers' harvest chaff made this a
        // steady trickle of small objects on a big agricultural world.
        var pt = spareParticles.Count > 0 ? spareParticles.Pop() : new Particle();
        pt.img = Dot(animLayer, animPool, c);
        pt.at = at; pt.vel = vel; pt.age = 0f; pt.life = life; pt.size0 = s0; pt.size1 = s1; pt.color = c;
        particles.Add(pt);
    }

    void Place(RawImage img, Vector2 gridAt, float sizePx, Color c, float alpha)
    {
        if (img == null) return;
        img.enabled = alpha > 0.01f;
        if (!img.enabled) return;
        var rt = img.rectTransform;
        rt.anchoredPosition = Local(gridAt.x, gridAt.y);
        rt.sizeDelta = new Vector2(sizePx, sizePx);
        img.color = new Color(c.r, c.g, c.b, alpha);
    }

    // ==============================================================================================
    // FARMERS (2026-12-09)
    //
    // The little orange-yellow machines that work the fields. They used to be one per Farmland piece,
    // ping-ponging across its bounding box — which ran them off the field whenever it was not a
    // rectangle, and had nothing to do with what the field yielded. Now:
    //
    //   PATCHES    Every farm tile on the world (all Farmland pieces, every drawn cell) is split into
    //              4-connected components, east-west wrap included. A patch is a chain of fields;
    //              fields that do not touch never share a farmer, and no farmer ever leaves its patch.
    //   COUNT      ceil(tiles / 3) farmers per patch (1-3 -> 1, 4-6 -> 2, 7-9 -> 3, ...), capped at
    //              MaxFarmersPerPatch, and MaxFarmers across the world.
    //   REGIONS    Each farmer gets its own connected work area of ~3 tiles: the patch's tiles in a
    //              serpentine (boustrophedon) sweep — rows bottom to top, alternate rows reversed — cut
    //              into consecutive runs. If a run is not connected, the areas are BFS-grown in sweep
    //              order instead and the smallest merged into a neighbour until the count is right.
    //   ROUTES     A farmer ploughs each of its tiles in three furrows (a serpentine inside the tile),
    //              brings the crop in at the end of the last furrow, and moves on to its next tile
    //              through its own area (BFS path, tile centres). Every waypoint is at least FarmInset
    //              from its tile's edge and every leg joins two points of one tile or of two edge-
    //              adjacent tiles — whose union is a rectangle — so a farmer is always on farm ground.
    //   NO OVERLAP Areas are disjoint, and on top of that every tile has an occupant (farmOcc): a farmer
    //              claims a tile before it drives in and frees the one behind once it arrives, waits if
    //              the tile is held, and after a staggered timeout turns round and runs its route the
    //              other way (so two that meet head-on always come apart). With the inset, two farmers
    //              are never closer than 2 x FarmInset = 0.4 tile; a farmer is 0.27 tile long.
    //   HARVEST    The pace is the field's yield per tile (FarmPiece.quality = efficiency x level x
    //              condition x Irrigation Hub synergy x power, refreshed once a second): a rich, watered,
    //              upgraded field is worked briskly with short harvest beats and more chaff; a poor one
    //              slowly. An unpowered field's farmer crawls (no harvest); a dead one stands idle.
    //              Now and then a harvest floats a small Food icon up (throttled world-wide).
    //
    // Laid out only when the farm tiles change (FarmHash); the per-frame tick allocates nothing.
    // ==============================================================================================

    const int FarmTilesPerFarmer = 3;
    const int MaxFarmersPerPatch = 24;      // a huge belt still reads as busy; past that it is only cost
    const int MaxFarmers = 160;             // across the whole world
    const float FarmerSpeed = 0.85f;        // tiles per second at pace 1
    const float FarmInset = 0.2f;           // how near a tile's edge a farmer drives
    const float FoodPopLife = 1.4f;
    const int MaxFoodPops = 4;
    static readonly Color FarmerColor = new Color(0.95f, 0.75f, 0.2f, 1f);
    static readonly Color FarmerSlow = new Color(0.7f, 0.58f, 0.32f, 1f);   // unpowered / dead field
    static readonly Color Chaff = new Color(0.97f, 0.86f, 0.45f, 0.9f);

    const byte WpTravel = 0, WpFurrow = 1, WpHarvest = 2;

    struct FarmWp { public Vector2 at; public int tile; public byte kind; }

    class FarmPiece { public PlacedBuilding p; public float quality = 1f, pace = 1f; public bool working = true; }

    class Farmer
    {
        public RawImage img;
        public readonly List<FarmWp> route = new List<FarmWp>();   // cyclic
        public int next, dir = 1, tile = -1, claim = -1;
        public Vector2 pos;                                          // grid units, x kept in [0, W)
        public float heading, pause, wait, seed;
    }

    class FoodPop { public RawImage img; public Vector2 at; public float age = -1f; }

    // Per farm TILE (index into these lists), rebuilt with the layout.
    readonly List<Vector2Int> farmCell = new List<Vector2Int>();    // its cell, x wrapped into [0, W)
    readonly List<int> farmPieceOf = new List<int>();               // -> farmPieces
    readonly List<int> farmPatchOf = new List<int>();
    readonly List<int> farmRegion = new List<int>();                // whose work area (per patch)
    readonly List<int> farmOcc = new List<int>();                   // the farmer holding it, or -1
    readonly List<int> farmUx = new List<int>();                    // x unwrapped across its patch (sweep order)
    readonly List<int> farmMark = new List<int>();                  // BFS visit stamps
    readonly List<int> farmPrev = new List<int>();                  // BFS parents
    readonly Dictionary<int, int> farmAt = new Dictionary<int, int>();   // y * W + x -> tile

    readonly List<FarmPiece> farmPieces = new List<FarmPiece>();
    readonly List<Farmer> farmers = new List<Farmer>();
    readonly List<RawImage> farmerImgs = new List<RawImage>();      // pooled across layouts
    readonly List<FoodPop> foodPops = new List<FoodPop>();
    readonly List<int> farmPatch = new List<int>(), farmQueue = new List<int>(), farmWork = new List<int>(),
                       farmPath = new List<int>(), farmRegionSize = new List<int>();
    long farmHash;
    CelestialBody farmBody;   // the world the layout is for (cur can change up to 0.5 s before the rebuild)
    int farmStamp;
    float farmPaceTimer, foodPopCooldown;
    System.Comparison<int> serpCmp;

    /// Everything the farmer layout depends on: the farms, their cells, the map size.
    long FarmHash(CelestialBody b)
    {
        if (b == null || b.surface == null) return 0L;
        const long P = 1099511628211L;
        long h = 1469598103934665603L;
        h = (h ^ b.GetHashCode()) * P;
        h = (h ^ b.surface.width) * P;
        h = (h ^ b.surface.height) * P;
        foreach (var p in SurfaceBuildManager.On(b))
        {
            if (p.Type != SurfaceBuildingType.Farm) continue;
            h = (h ^ p.GetHashCode()) * P;
            h = (h ^ p.x) * P; h = (h ^ p.y) * P; h = (h ^ p.rotation) * P;
            if (p.HasDrawnShape)
                for (int i = 0; i < p.cellsX.Count && i < p.cellsY.Count; i++)
                {
                    h = (h ^ p.cellsX[i]) * P;
                    h = (h ^ (p.cellsY[i] + 7919)) * P;
                }
        }
        return h == 0L ? 1L : h;
    }

    void SyncFarmers(CelestialBody b)
    {
        long hash = FarmHash(b);
        if (hash == farmHash) return;
        farmHash = hash;
        RebuildFarmers(b);
    }

    /// The farm tile next to `ti` in direction k (0 east, 1 west, 2 north, 3 south), or -1.
    int FarmNeighbour(int ti, int k)
    {
        var c = farmCell[ti];
        int w = W, nx = c.x, ny = c.y;
        if (SphereGrid.IsCube(w, H))
        {
            // Cube-sphere atlas: a farmer walks the PICTURE, so only a neighbour that is both beside the
            // tile in the atlas and truly adjacent on the globe counts (inside a face, and across the
            // 0|1 and 1|2 joins). A patch running over any other seam is swept as two patches.
            int dx = k == 0 ? 1 : k == 1 ? -1 : 0, dy = k == 2 ? 1 : k == 3 ? -1 : 0;
            int sk = k == 0 ? 0 : k == 1 ? 2 : k == 2 ? 1 : 3;
            if (!SphereGrid.Step(w, H, c.x, c.y, sk, out int tx, out int ty) || tx != c.x + dx || ty != c.y + dy) return -1;
            return farmAt.TryGetValue(ty * w + tx, out int cn) && cn != ti ? cn : -1;
        }
        if (k == 0) nx = (c.x + 1) % w;
        else if (k == 1) nx = (c.x - 1 + w) % w;
        else if (k == 2) ny = c.y + 1;
        else ny = c.y - 1;
        if (ny < 0 || ny >= H) return -1;
        return farmAt.TryGetValue(ny * w + nx, out int n) && n != ti ? n : -1;
    }

    void RebuildFarmers(CelestialBody b)
    {
        for (int i = 0; i < farmerImgs.Count; i++) if (farmerImgs[i] != null) farmerImgs[i].enabled = false;
        for (int i = 0; i < foodPops.Count; i++) { foodPops[i].age = -1f; if (foodPops[i].img != null) foodPops[i].img.enabled = false; }
        farmers.Clear(); farmPieces.Clear(); farmAt.Clear();
        farmCell.Clear(); farmPieceOf.Clear(); farmPatchOf.Clear(); farmRegion.Clear();
        farmOcc.Clear(); farmUx.Clear(); farmMark.Clear(); farmPrev.Clear();
        farmStamp = 0; farmPaceTimer = 0f;
        farmBody = b;
        if (b == null || b.surface == null) return;
        int w = W, h = H;

        foreach (var p in SurfaceBuildManager.On(b))
        {
            if (p.Type != SurfaceBuildingType.Farm) continue;
            var cells = SurfaceBuildingDatabase.Footprint(p);
            if (cells == null || cells.Count == 0) continue;
            int piece = farmPieces.Count;
            farmPieces.Add(new FarmPiece { p = p });
            foreach (var c in cells)
            {
                int cx = c.x;
                if (!SurfaceGridUI.Normalise(w, h, ref cx, c.y)) continue;   // lat/long wraps; a cube does not
                int key = c.y * w + cx;
                if (farmAt.ContainsKey(key)) continue;
                farmAt[key] = farmCell.Count;
                farmCell.Add(new Vector2Int(cx, c.y));
                farmPieceOf.Add(piece);
                farmPatchOf.Add(-1); farmRegion.Add(-1); farmOcc.Add(-1);
                farmUx.Add(cx); farmMark.Add(0); farmPrev.Add(-1);
            }
        }

        // Patches: flood-fill over edge-adjacent farm tiles, recording an unwrapped x as it goes so a
        // patch straddling the seam still sweeps in one piece.
        int patches = 0;
        for (int s = 0; s < farmCell.Count; s++)
        {
            if (farmPatchOf[s] >= 0) continue;
            farmPatch.Clear();
            farmPatchOf[s] = patches; farmUx[s] = farmCell[s].x; farmPatch.Add(s);
            for (int qi = 0; qi < farmPatch.Count; qi++)
            {
                int cell0 = farmPatch[qi];
                for (int k = 0; k < 4; k++)
                {
                    int nb = FarmNeighbour(cell0, k);
                    if (nb < 0 || farmPatchOf[nb] >= 0) continue;
                    farmPatchOf[nb] = patches;
                    farmUx[nb] = farmUx[cell0] + (k == 0 ? 1 : k == 1 ? -1 : 0);
                    farmPatch.Add(nb);
                }
            }
            if (farmers.Count < MaxFarmers) BuildPatch(farmPatch);
            patches++;
        }
        RefreshFarmPace();
    }

    /// Serpentine sweep order: rows bottom to top, even rows west to east, odd rows east to west.
    int SerpCompare(int a, int b)
    {
        int ya = farmCell[a].y, yb = farmCell[b].y;
        if (ya != yb) return ya.CompareTo(yb);
        int xa = (ya & 1) == 0 ? farmUx[a] : -farmUx[a];
        int xb = (yb & 1) == 0 ? farmUx[b] : -farmUx[b];
        if (xa != xb) return xa.CompareTo(xb);
        return a.CompareTo(b);
    }

    /// One patch: how many farmers, whose tiles are whose, and each farmer's route.
    void BuildPatch(List<int> patch)
    {
        int n = patch.Count;
        if (n == 0) return;
        if (serpCmp == null) serpCmp = SerpCompare;
        patch.Sort(serpCmp);

        int want = Mathf.Min((n + FarmTilesPerFarmer - 1) / FarmTilesPerFarmer, MaxFarmersPerPatch);
        want = Mathf.Min(want, MaxFarmers - farmers.Count);
        if (want <= 0) return;
        int size = n / want, extra = n % want;

        // 1. Consecutive runs of the sweep.
        int regions = want;
        farmRegionSize.Clear();
        int cursor = 0;
        for (int r = 0; r < want; r++)
        {
            int len = size + (r < extra ? 1 : 0);
            farmRegionSize.Add(len);
            for (int j = 0; j < len; j++) farmRegion[patch[cursor++]] = r;
        }
        bool connected = true;
        for (int r = 0; r < want && connected; r++) connected = RegionConnected(patch, r, farmRegionSize[r]);

        if (!connected)
        {
            // 2. Grow areas by BFS from the first unassigned tile in sweep order (each one connected
            //    by construction)...
            for (int j = 0; j < n; j++) farmRegion[patch[j]] = -1;
            farmRegionSize.Clear();
            regions = 0;
            for (int j = 0; j < n; j++)
            {
                int seedTile = patch[j];
                if (farmRegion[seedTile] >= 0) continue;
                int target = Mathf.Max(1, size + (regions < extra ? 1 : 0));
                farmQueue.Clear(); farmQueue.Add(seedTile); farmRegion[seedTile] = regions;
                for (int qi = 0; qi < farmQueue.Count && farmQueue.Count < target; qi++)
                    for (int k = 0; k < 4 && farmQueue.Count < target; k++)
                    {
                        int nb = FarmNeighbour(farmQueue[qi], k);
                        if (nb < 0 || farmRegion[nb] >= 0) continue;
                        farmRegion[nb] = regions; farmQueue.Add(nb);
                    }
                farmRegionSize.Add(farmQueue.Count);
                regions++;
            }
            // 3. ...then merge the smallest into its smallest neighbour until the count is right. Two
            //    touching connected areas make a connected one, so every area stays drivable.
            while (regions > want)
            {
                int small = 0;
                for (int r = 1; r < regions; r++) if (farmRegionSize[r] < farmRegionSize[small]) small = r;
                int dest = -1;
                for (int j = 0; j < n; j++)
                {
                    int tj = patch[j];
                    if (farmRegion[tj] != small) continue;
                    for (int k = 0; k < 4; k++)
                    {
                        int nb = FarmNeighbour(tj, k);
                        if (nb < 0) continue;
                        int rr = farmRegion[nb];
                        if (rr != small && (dest < 0 || farmRegionSize[rr] < farmRegionSize[dest])) dest = rr;
                    }
                }
                if (dest < 0) break;
                int last = regions - 1;
                for (int j = 0; j < n; j++) if (farmRegion[patch[j]] == small) farmRegion[patch[j]] = dest;
                farmRegionSize[dest] += farmRegionSize[small];
                if (small != last)
                {
                    for (int j = 0; j < n; j++) if (farmRegion[patch[j]] == last) farmRegion[patch[j]] = small;
                    farmRegionSize[small] = farmRegionSize[last];
                }
                farmRegionSize.RemoveAt(last);
                regions--;
            }
        }

        // 4. A farmer per area, its tiles in sweep order.
        for (int r = 0; r < regions && farmers.Count < MaxFarmers; r++)
        {
            farmWork.Clear();
            for (int j = 0; j < n; j++) if (farmRegion[patch[j]] == r) farmWork.Add(patch[j]);
            if (farmWork.Count > 0) MakeFarmer(farmWork, r);
        }
    }

    bool RegionConnected(List<int> patch, int region, int size)
    {
        int start = -1;
        for (int j = 0; j < patch.Count; j++) if (farmRegion[patch[j]] == region) { start = patch[j]; break; }
        if (start < 0) return false;
        farmStamp++;
        farmQueue.Clear(); farmQueue.Add(start); farmMark[start] = farmStamp;
        for (int qi = 0; qi < farmQueue.Count; qi++)
            for (int k = 0; k < 4; k++)
            {
                int nb = FarmNeighbour(farmQueue[qi], k);
                if (nb < 0 || farmMark[nb] == farmStamp || farmRegion[nb] != region) continue;
                farmMark[nb] = farmStamp; farmQueue.Add(nb);
            }
        return farmQueue.Count == size;
    }

    void MakeFarmer(List<int> work, int region)
    {
        var f = new Farmer();
        int count = work.Count;
        for (int i = 0; i < count; i++)
        {
            AddTileWork(f, work[i]);
            if (count > 1) AddFarmPath(f, work[i], work[(i + 1) % count], region);
        }
        if (f.route.Count == 0) return;

        int idx = farmers.Count;
        while (farmerImgs.Count <= idx) farmerImgs.Add(Sprite(animLayer, Square(), FarmerColor));
        if (farmerImgs[idx] == null) farmerImgs[idx] = Sprite(animLayer, Square(), FarmerColor);
        f.img = farmerImgs[idx];
        f.pos = f.route[0].at;
        f.tile = f.route[0].tile;
        f.next = f.route.Count > 1 ? 1 : 0;
        f.seed = Random.value * 10f;
        f.pause = Random.Range(0f, 1.2f);   // so the farmers of a patch don't move in lockstep
        farmOcc[f.tile] = idx;
        farmers.Add(f);
    }

    /// Three furrows across the tile, a serpentine of its own (even rows plough west to east, odd rows
    /// back, matching the patch sweep), and the harvest at the end of the last one.
    void AddTileWork(Farmer f, int ti)
    {
        var c = farmCell[ti];
        float a = (c.y & 1) == 0 ? FarmInset : 1f - FarmInset, z = 1f - a;
        AddWp(f, c.x + a, c.y + 0.27f, ti, WpTravel);
        AddWp(f, c.x + z, c.y + 0.27f, ti, WpFurrow);
        AddWp(f, c.x + z, c.y + 0.5f, ti, WpFurrow);
        AddWp(f, c.x + a, c.y + 0.5f, ti, WpFurrow);
        AddWp(f, c.x + a, c.y + 0.73f, ti, WpFurrow);
        AddWp(f, c.x + z, c.y + 0.73f, ti, WpHarvest);
    }

    static void AddWp(Farmer f, float x, float y, int ti, byte kind)
        => f.route.Add(new FarmWp { at = new Vector2(x, y), tile = ti, kind = kind });

    /// The tile centres strictly between `from` and `to`, through the farmer's own area (BFS).
    void AddFarmPath(Farmer f, int origin, int to, int region)
    {
        if (origin == to) return;
        farmStamp++;
        farmQueue.Clear(); farmQueue.Add(origin); farmMark[origin] = farmStamp; farmPrev[origin] = -1;
        bool found = false;
        for (int qi = 0; qi < farmQueue.Count && !found; qi++)
        {
            int at = farmQueue[qi];
            for (int k = 0; k < 4; k++)
            {
                int nb = FarmNeighbour(at, k);
                if (nb < 0 || farmMark[nb] == farmStamp || farmRegion[nb] != region) continue;
                farmMark[nb] = farmStamp; farmPrev[nb] = at; farmQueue.Add(nb);
                if (nb == to) { found = true; break; }
            }
        }
        if (!found) return;   // an area is connected by construction
        farmPath.Clear();
        for (int step = farmPrev[to]; step >= 0 && step != origin; step = farmPrev[step]) farmPath.Add(step);
        for (int j = farmPath.Count - 1; j >= 0; j--)
        {
            var c = farmCell[farmPath[j]];
            AddWp(f, c.x + 0.5f, c.y + 0.5f, farmPath[j], WpTravel);
        }
    }

    /// Each field's yield per tile, and the pace its farmers work at. Once a second, not per frame.
    void RefreshFarmPace()
    {
        for (int i = 0; i < farmPieces.Count; i++)
        {
            var piece = farmPieces[i];
            var p = piece.p;
            if (p == null || p.Info == null || cur == null) { piece.working = false; piece.quality = 0f; piece.pace = 0f; continue; }
            float power = PowerGrid.PowerFactor(cur, p);
            piece.working = Working(p);
            piece.quality = Mathf.Clamp01(p.efficiency) * p.LevelMult * Mathf.Clamp01(p.health)
                          * (1f + SurfaceSynergy.Bonus(cur, p)) * power;
            piece.pace = piece.quality <= 0.02f ? 0f
                       : piece.working ? Mathf.Clamp(0.45f + 0.55f * piece.quality, 0.45f, 1.6f)
                       : 0.25f;   // unpowered: a crawl, and no harvest
        }
    }

    void TickFarmers(float dt, float t, float px)
    {
        if (farmers.Count == 0) return;
        if (farmBody != cur)
        {
            // Another world is showing and the layout has not caught up yet: hide the old farmers rather
            // than drive them over the new map's size.
            for (int i = 0; i < farmers.Count; i++) if (farmers[i].img != null) farmers[i].img.enabled = false;
            for (int i = 0; i < foodPops.Count; i++) if (foodPops[i].img != null) foodPops[i].img.enabled = false;
            return;
        }
        farmPaceTimer -= dt;
        if (farmPaceTimer <= 0f) { farmPaceTimer = 1f; RefreshFarmPace(); }
        foodPopCooldown -= dt;
        float w = W;

        for (int i = 0; i < farmers.Count; i++)
        {
            var f = farmers[i];
            int count = f.route.Count;
            var here = farmPieces[farmPieceOf[f.tile]];
            bool still = false;
            if (f.pause > 0f) { f.pause -= dt; still = true; }
            else if (here.pace <= 0f || count < 2) still = true;
            else
            {
                var wp = f.route[f.next];
                bool blocked = false;
                if (wp.tile != f.tile && f.claim != wp.tile)
                {
                    int holder = farmOcc[wp.tile];
                    if (holder >= 0 && holder != i)
                    {
                        // Held by another farmer: wait, working the ground where it stands; after a
                        // while (staggered by index, so two never give way at once) turn round.
                        blocked = true;
                        f.wait += dt;
                        if (f.wait > 1.5f + 0.5f * (i % 4))
                        {
                            f.wait = 0f;
                            f.dir = -f.dir;
                            f.next = ((f.next + f.dir) % count + count) % count;
                        }
                    }
                    else { farmOcc[wp.tile] = i; f.claim = wp.tile; f.wait = 0f; }
                }

                if (blocked) still = true;
                else
                {
                    float dx = wp.at.x - f.pos.x;
                    if (dx > w * 0.5f) dx -= w; else if (dx < -w * 0.5f) dx += w;
                    float dy = wp.at.y - f.pos.y;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    float travel = FarmerSpeed * here.pace * dt;
                    if (dist > 0.0001f)
                        f.heading = Mathf.MoveTowardsAngle(f.heading, Mathf.Atan2(dy, dx) * Mathf.Rad2Deg, 540f * dt);
                    if (dist <= travel)
                    {
                        f.pos = wp.at;
                        if (wp.tile != f.tile)
                        {
                            if (farmOcc[f.tile] == i) farmOcc[f.tile] = -1;
                            f.tile = wp.tile; f.claim = -1;
                        }
                        if (wp.kind == WpHarvest) FarmHarvest(f, farmPieces[farmPieceOf[wp.tile]]);
                        f.next = ((f.next + f.dir) % count + count) % count;
                    }
                    else
                    {
                        f.pos.x = Mathf.Repeat(f.pos.x + dx / dist * travel, w);
                        f.pos.y += dy / dist * travel;
                    }
                }
            }
            DrawFarmer(f, px, t, still, here.working && here.pace > 0f);
        }
        TickFoodPops(dt, px);
    }

    void DrawFarmer(Farmer f, float px, float t, bool still, bool working)
    {
        var img = f.img;
        if (img == null) return;
        if (!img.enabled) img.enabled = true;
        var rt = img.rectTransform;
        rt.anchoredPosition = Local(f.pos.x, f.pos.y);
        rt.sizeDelta = new Vector2(Mathf.Max(3f, 0.27f * px), Mathf.Max(2f, 0.17f * px));   // long along its heading
        float wobble = still && working ? Mathf.Sin(t * 18f + f.seed) * 6f : 0f;             // busy on the spot
        rt.localRotation = Quaternion.Euler(0f, 0f, f.heading + wobble);
        img.color = working ? FarmerColor : FarmerSlow;
    }

    /// The end of a tile's last furrow: a beat to bring it in, as long as the field is poor.
    void FarmHarvest(Farmer f, FarmPiece piece)
    {
        if (!piece.working || piece.quality <= 0.02f) { f.pause = 0.6f; return; }
        float q = piece.quality;
        f.pause = Mathf.Lerp(1.1f, 0.4f, Mathf.InverseLerp(0.25f, 2f, q));
        int puffs = 2 + Mathf.Clamp(Mathf.RoundToInt(q * 2f), 0, 4);
        for (int k = 0; k < puffs; k++)
            Emit(f.pos + new Vector2(Random.Range(-0.1f, 0.1f), Random.Range(-0.06f, 0.06f)),
                 new Vector2(Random.Range(-0.25f, 0.25f), Random.Range(0.15f, 0.45f)), 0.8f, 0.07f, 0.13f, Chaff);
        if (foodPopCooldown <= 0f && Random.value < 0.3f * Mathf.Clamp(q, 0.3f, 1.5f))
        {
            foodPopCooldown = 3f;
            ShowFoodPop(f.pos);
        }
    }

    void ShowFoodPop(Vector2 at)
    {
        FoodPop slot = null;
        for (int i = 0; i < foodPops.Count; i++) if (foodPops[i].age < 0f) { slot = foodPops[i]; break; }
        if (slot == null)
        {
            if (foodPops.Count >= MaxFoodPops) return;
            slot = new FoodPop { img = Sprite(animLayer, ResourceIcons.TextureOf(ResourceKind.Food), Color.white) };
            foodPops.Add(slot);
        }
        slot.at = at + new Vector2(0f, 0.2f);
        slot.age = 0f;
    }

    void TickFoodPops(float dt, float px)
    {
        for (int i = 0; i < foodPops.Count; i++)
        {
            var pop = foodPops[i];
            if (pop.age < 0f) continue;
            pop.age += dt;
            if (pop.age >= FoodPopLife) { pop.age = -1f; if (pop.img != null) pop.img.enabled = false; continue; }
            float k = pop.age / FoodPopLife;
            float alpha = (k < 0.2f ? k / 0.2f : 1f - (k - 0.2f) / 0.8f) * 0.85f;
            Place(pop.img, pop.at + new Vector2(0f, 0.35f * k), Mathf.Max(8f, 0.32f * px), Color.white, alpha);
        }
    }

    // ==============================================================================================
    // AREA OF EFFECT
    // ==============================================================================================

    // What the area was last built for. Compared field by field each frame, because resolving the
    // hovered building (SurfaceBuildManager.At walks every footprint) and formatting a key string every
    // frame were the two allocations this view made per frame while the cursor sat still.
    bool aoeDirty = true;
    int aoeHeld = -1, aoeRot;                                               // last frame's inputs...
    Vector2Int aoeHover = new Vector2Int(int.MinValue, int.MinValue);
    PlacedBuilding aoeSel, aoeTarget;
    int builtHeld = -1, builtRot, builtLevel;                               // ...and what the tiles show
    Vector2Int builtHover;
    PlacedBuilding builtTarget;
    readonly List<RawImage> aoeTiles = new List<RawImage>();
    readonly List<Vector2Int> aoeCells = new List<Vector2Int>();
    readonly HashSet<Vector2Int> aoeSet = new HashSet<Vector2Int>();      // scratch for AreaOf, reused
    readonly Stack<RawImage> aoePool = new Stack<RawImage>();             // parked area tiles (see TickArea)
    Color aoeColor;

    /// An area tile from the pool, or a new one when the pool is dry.
    RawImage PooledSquare(Color c)
    {
        while (aoePool.Count > 0)
        {
            var r = aoePool.Pop();
            if (r == null) continue;
            r.color = c; r.enabled = true;
            return r;
        }
        return Sprite(aoeLayer, Square(), c);
    }

    static readonly Color PowerReach = new Color(0.25f, 0.72f, 1f, 1f);     // the power overlay's electric blue

    /// The tiles this structure affects, and the colour to draw them in. False if it has no area.
    bool AreaOf(SurfaceBuildingType t, List<Vector2Int> footprint, PlacedBuilding placed, HashSet<Vector2Int> into, out Color col)
    {
        col = PowerReach;
        var info = SurfaceBuildingDatabase.Get(t);
        if (info == null || cur?.surface == null) return false;

        if (PowerGrid.Projects(info))
        {
            if (placed != null) { foreach (var c in PowerGrid.CoverageOf(cur, placed)) into.Add(c); }
            else
            {
                // Not built yet: the same disc CoverageOf would light, around every footprint cell.
                float r = t == SurfaceBuildingType.PowerNode ? CapitalRange.NodeRange(cur) + 0.5f : info.powerRange;
                int ri = Mathf.CeilToInt(r);
                if (SphereGrid.IsCube(W, H))
                {
                    // Cube-sphere: a great-circle disc, across face seams (cached per centre).
                    foreach (var f in footprint)
                    {
                        if (!SphereGrid.Valid(cur.surface, f.x, f.y)) continue;
                        foreach (var c in SurfaceGridUI.Disc(W, H, f.x, f.y, r)) into.Add(c);
                    }
                }
                else
                foreach (var f in footprint)
                    for (int dy = -ri; dy <= ri; dy++)
                        for (int dx = -ri; dx <= ri; dx++)
                        {
                            if (dx * dx + dy * dy > r * r) continue;
                            int x = ((f.x + dx) % W + W) % W, y = f.y + dy;
                            if (y >= 0 && y < H) into.Add(new Vector2Int(x, y));
                        }
            }
            return into.Count > 0;
        }

        var fam = SupportBuildings.OfSupport(t);
        if (fam != null)
        {
            // A support building (Refinery, Power Distribution, Irrigation Hub) boosts its targets in its
            // AREA (SupportBuildings: the touching tiles, then a square with research). Only for a STANDING
            // one — a support in hand has its area drawn by the Planet View's support overlay instead
            // (PlanetViewSupportOverlay), with the other supports of its kind beside it.
            if (placed == null) return false;
            col = Color.Lerp(SupportBuildings.Tint(fam), Color.white, 0.4f);
            SupportBuildings.AddArea(W, H, footprint, SupportBuildings.ReachTier(cur), true, into);
            foreach (var f in footprint) into.Remove(SurfaceGridUI.Normalise(W, H, f));
            return into.Count > 0;
        }
        return false;
    }

    void TickArea(float t)
    {
        // What to show: the structure in hand at the cursor, else the hovered building, else the selection.
        var held = Held != null ? Held() : null;
        var hover = Hover != null ? Hover() : null;
        int heldKey = held.HasValue && hover.HasValue ? (int)held.Value : -1;
        var hoverKey = hover ?? new Vector2Int(int.MinValue, int.MinValue);
        int rot = HeldRotation != null ? HeldRotation() : 0;
        var selNow = SurfaceSelection.Body == cur ? SurfaceSelection.Selected : null;

        bool inputsChanged = aoeDirty || heldKey != aoeHeld || hoverKey != aoeHover || selNow != aoeSel
                          || (heldKey >= 0 && rot != aoeRot);
        if (inputsChanged)
        {
            aoeHeld = heldKey; aoeHover = hoverKey; aoeSel = selNow; aoeRot = rot;
            aoeTarget = null;
            if (heldKey < 0)
            {
                if (hover.HasValue) aoeTarget = SurfaceBuildManager.At(cur, hover.Value.x, hover.Value.y);
                if (aoeTarget == null) aoeTarget = selNow;
            }
        }
        // An upgrade grows a projector's reach without moving anything else.
        int level = aoeTarget != null ? aoeTarget.level : 0;

        // Rebuilt only when what is SHOWN changes: the cursor crossing cells of the same building, or
        // bare ground with the same selection behind it, keeps the tiles it has.
        bool rebuild = aoeDirty || heldKey != builtHeld
                    || (heldKey >= 0 ? hoverKey != builtHover || rot != builtRot
                                     : aoeTarget != builtTarget || level != builtLevel);
        if (rebuild)
        {
            aoeDirty = false;
            builtHeld = heldKey; builtHover = hoverKey; builtRot = rot; builtTarget = aoeTarget; builtLevel = level;

            SurfaceBuildingType? type = null;
            List<Vector2Int> footprint = null;
            PlacedBuilding placed = null;
            if (heldKey >= 0)
            {
                type = held.Value;
                footprint = SurfaceBuildingDatabase.Footprint(held.Value, hover.Value.x, hover.Value.y, rot);
            }
            else if (aoeTarget != null)
            {
                placed = aoeTarget; type = aoeTarget.Type;
                footprint = SurfaceBuildingDatabase.Footprint(aoeTarget);
            }

            // Pooled like the particles. A held plant's reach is a disc of a couple of hundred tiles, and it
            // is rebuilt every time the cursor crosses a cell — destroying and recreating that many images
            // per cell crossed made sweeping a generator across the map visibly stutter.
            foreach (var q in aoeTiles) Recycle(q, aoePool);
            aoeTiles.Clear(); aoeCells.Clear();
            if (type.HasValue && footprint != null)
            {
                aoeSet.Clear();
                // Each tile at FULL alpha in the area's colour; the pulse is carried by the layer's
                // CanvasGroup below, which multiplies it in exactly as the per-tile alpha used to.
                if (AreaOf(type.Value, footprint, placed, aoeSet, out aoeColor))
                    foreach (var c in aoeSet)
                    {
                        aoeCells.Add(c);
                        aoeTiles.Add(PooledSquare(new Color(aoeColor.r, aoeColor.g, aoeColor.b, 1f)));
                    }
            }
            aoeLaidKey = 0;   // new tiles: lay them out below
        }

        if (aoeTiles.Count == 0) return;

        // A slow breathing pulse, so the area reads as an influence rather than a painted region.
        //
        // ONE ALPHA FOR THE WHOLE AREA. The pulse used to be a colour write on every tile every frame —
        // a couple of hundred graphics re-meshed sixty times a second for as long as a plant was hovered
        // or held, and the seam pass copied every one of those colours again. A CanvasGroup's alpha is
        // applied when the canvas batches, so the tiles' meshes stay as they are; the seam copies sit
        // under a group of their own that is given the same alpha (see TickSeam).
        float a = 0.13f + 0.07f * Mathf.Sin(t * 3f);
        EnsureAoeGroup();
        aoeGroup.alpha = a;

        // Laid out only when the map's scale or the tile set changed — not every frame. A pan moves the
        // whole layer and the tiles with it.
        var r = root.rect;
        long laid = ((long)Mathf.RoundToInt(r.width * 16f) * 73856093L) ^ ((long)Mathf.RoundToInt(r.height * 16f) * 19349663L)
                  ^ ((long)W * 83492791L) ^ ((long)H * 2654435761L);
        if (laid == 0) laid = 1;
        if (laid == aoeLaidKey) return;
        aoeLaidKey = laid;

        float px = TilePx;
        for (int i = 0; i < aoeTiles.Count; i++)
        {
            var q = aoeTiles[i]; if (q == null) continue;
            var c = aoeCells[i];
            q.rectTransform.anchoredPosition = Local(c.x + 0.5f, c.y + 0.5f);
            q.rectTransform.sizeDelta = new Vector2(px - 1f, px - 1f);
        }
    }

    CanvasGroup aoeGroup;
    long aoeLaidKey;

    void EnsureAoeGroup()
    {
        if (aoeGroup != null) return;
        aoeGroup = aoeLayer.gameObject.GetComponent<CanvasGroup>();
        if (aoeGroup == null) aoeGroup = aoeLayer.gameObject.AddComponent<CanvasGroup>();
        aoeGroup.interactable = false;
        aoeGroup.blocksRaycasts = false;   // the tiles were never raycast targets; nor is the group
    }

    // ==============================================================================================
    // POWER FLOW
    // ==============================================================================================

    // `hop`: a building-to-building adjacency link (power passed on by contact) rather than a span
    // from a plant or pylon. Drawn thinner and paler, so the chain reads as a different kind of wire.
    struct Span { public Vector2 a, b; public bool hop; }
    readonly List<Span> spans = new List<Span>();
    readonly List<Image> spanLines = new List<Image>();
    readonly List<Particle> pulses = new List<Particle>();
    const int MaxPulses = 400;
    bool flowDirty = true;
    int flowIndex = -1, flowProj, flowCons, flowCaps, flowBuildings;
    PowerNet flowNet;
    float pulseTimer;

    // OFF (2026-12-13): "There are far too many green lines ... We don't need those green lines." These
    // were the feed spans drawn from every plant and pylon to every member of the selected building's
    // grid, roads included. The power overlay's electric-blue wires (PowerGrid.NodeLinks) say where power
    // goes; this is kept switchable rather than deleted in case a lighter version is wanted later.
    static readonly bool ShowFeedLines = false;

    void TickFlow(float dt, float t)
    {
        if (!ShowFeedLines)
        {
            if (flowNet != null || flowDirty) { flowDirty = false; flowNet = null; BuildSpans(null); }
            return;
        }
        PlacedBuilding sel = SurfaceSelection.Body == cur ? SurfaceSelection.Selected : null;
        PowerNet net = sel != null ? PowerGrid.NetOf(cur, sel) : null;
        // What the wiring depends on, compared field by field: a formatted string here was garbage
        // every frame for as long as anything was selected.
        int idx = net != null ? net.index : -1;
        int np = net != null ? net.projectors.Count : 0, nc = net != null ? net.consumers.Count : 0;
        int ncap = net != null ? net.capacitors.Count : 0, nb = SurfaceBuildManager.On(cur).Count;
        // `net != flowNet`: PowerGrid now keeps its nets across frames and makes new ones only when the
        // topology changes, so a different object means the routes (hops, via, sources) may have moved
        // even when every count matches — a type change or a re-route, say.
        if (flowDirty || net != flowNet || idx != flowIndex || np != flowProj || nc != flowCons || ncap != flowCaps || nb != flowBuildings)
        {
            flowDirty = false;
            flowIndex = idx; flowProj = np; flowCons = nc; flowCaps = ncap; flowBuildings = nb;
            flowNet = net;
            BuildSpans(net);
        }
        if (flowNet == null) return;

        // Re-fetch: the net object is rebuilt every frame by PowerGrid's cache.
        var live = sel != null ? PowerGrid.NetOf(cur, sel) : null;
        Color col = live != null ? PowerGrid.SupplyColor(live) : PowerReach;
        float served = live != null ? live.SteadyServed : 0f;

        // The lines.
        for (int i = 0; i < spans.Count && i < spanLines.Count; i++)
        {
            var s = spans[i]; var img = spanLines[i];
            var a = Local(s.a.x, s.a.y); var b = Local(s.b.x, s.b.y);
            var d = b - a;
            var rt = img.rectTransform;
            rt.anchoredPosition = a;
            rt.sizeDelta = new Vector2(d.magnitude, s.hop ? Mathf.Max(1f, TilePx * 0.05f) : Mathf.Max(1.5f, TilePx * 0.08f));
            rt.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg);
            img.color = s.hop ? new Color(Mathf.Lerp(col.r, 1f, 0.45f), Mathf.Lerp(col.g, 1f, 0.45f), Mathf.Lerp(col.b, 1f, 0.45f), 0.5f)
                              : new Color(col.r, col.g, col.b, 0.55f);
        }

        // The pulses: out from the generators along every span, faster on a healthy grid.
        if (live != null && !live.Failed)
        {
            pulseTimer -= dt;
            // Capped at the spawn rather than by culling live pulses: a wave that would push past the
            // cap is skipped until the earlier ones have run their course.
            if (pulseTimer <= 0f && pulses.Count + spans.Count <= MaxPulses)
            {
                pulseTimer = Mathf.Lerp(0.9f, 0.35f, served);
                foreach (var s in spans)
                {
                    float len = Vector2.Distance(s.a, s.b);
                    float speed = Mathf.Lerp(2f, 6f, served);
                    pulses.Add(new Particle
                    {
                        img = Dot(flowLayer, flowPool, col), at = s.a,
                        vel = (s.b - s.a) / Mathf.Max(0.01f, len) * speed,
                        life = len / speed, size0 = 0.45f, size1 = 0.3f, color = Color.Lerp(col, Color.white, 0.4f)
                    });
                }
            }
        }
        float px = TilePx;
        for (int i = pulses.Count - 1; i >= 0; i--)
        {
            var pt = pulses[i];
            pt.age += dt;
            if (pt.age >= pt.life || pt.img == null)
            {
                Recycle(pt.img, flowPool);
                pulses.RemoveAt(i);
                continue;
            }
            pt.at += pt.vel * dt;
            Place(pt.img, pt.at, Mathf.Lerp(pt.size0, pt.size1, pt.age / pt.life) * px, pt.color, 1f);
        }
    }

    /// The grid's wiring: a spanning tree over its plants and pylons (each linked to its nearest
    /// in-reach neighbour, so a chain of pylons draws as the chain it is), oriented outward from the
    /// generators, plus a feed from the nearest projector to every building the grid powers.
    void BuildSpans(PowerNet net)
    {
        foreach (var l in spanLines) if (l != null) Destroy(l.gameObject);
        spanLines.Clear(); spans.Clear();
        foreach (var pt in pulses) Recycle(pt.img, flowPool);
        pulses.Clear();
        if (net == null || cur == null) return;

        var proj = new List<PlacedBuilding>(net.projectors);
        if (proj.Count == 0) return;
        var pos = new Dictionary<PlacedBuilding, Vector2>();
        foreach (var p in proj) pos[p] = Centre(SurfaceBuildingDatabase.Footprint(p));

        // Prim's tree from the generators outward: every step adds the closest projector to the tree,
        // which both connects it and gives its span a direction (parent -> child = the way power flows).
        var inTree = new HashSet<PlacedBuilding>();
        foreach (var g in net.generators) if (pos.ContainsKey(g)) inTree.Add(g);
        if (inTree.Count == 0) inTree.Add(proj[0]);
        while (inTree.Count < proj.Count)
        {
            PlacedBuilding bestA = null, bestB = null; float best = float.MaxValue;
            foreach (var a in inTree)
                foreach (var b in proj)
                {
                    if (inTree.Contains(b)) continue;
                    float d = (pos[a] - pos[b]).sqrMagnitude;
                    if (d < best) { best = d; bestA = a; bestB = b; }
                }
            if (bestB == null) break;
            inTree.Add(bestB);
            AddSpan(pos[bestA], pos[bestB]);
        }

        // Feeds to everything else on the grid, along the route the power actually takes (PowerGrid's
        // hops): a building lit by a disc gets a span from the plant or pylon whose disc it is; a building
        // powered BY CONTACT gets a thin adjacency link from the neighbour it takes its power from — so a
        // chain of three factories off a plant's edge draws as plant -> factory -> factory -> factory.
        foreach (var c in net.members)
        {
            if (pos.ContainsKey(c)) continue;
            var cp = Centre(SurfaceBuildingDatabase.Footprint(c));
            PowerGrid.LinkOf(cur, c, out var link);
            if (link.hop > 0 && link.via != null)
            {
                if (!pos.TryGetValue(link.via, out var vp)) vp = Centre(SurfaceBuildingDatabase.Footprint(link.via));
                AddSpan(vp, cp, true);
                continue;
            }
            PlacedBuilding near = link.source != null && pos.ContainsKey(link.source) ? link.source : null;
            if (near == null)
            {
                float best = float.MaxValue;
                foreach (var p in proj) { float d = (pos[p] - cp).sqrMagnitude; if (d < best) { best = d; near = p; } }
            }
            if (near != null) AddSpan(pos[near], cp);
        }
    }

    readonly List<Vector2> spanPieces = new List<Vector2>();   // scratch for SurfaceGridUI.LinePieces

    void AddSpan(Vector2 a, Vector2 b, bool hop = false)
    {
        // A span across the lat/long date line or a cube face seam is laid as pieces, each run to the
        // edge where it leaves the map / face (SurfaceGridUI.LinePieces), rather than drawn across the
        // whole picture; a span the map shows whole is one piece, as before.
        spanPieces.Clear();
        int n = SurfaceGridUI.LinePieces(W, H, a, b, spanPieces);
        for (int i = 0; i < n; i++)
        {
            spans.Add(new Span { a = spanPieces[i * 2], b = spanPieces[i * 2 + 1], hop = hop });
            var img = UIFactory.NewUI(flowLayer, "span").AddComponent<Image>();
            img.raycastTarget = false;
            var rt = img.rectTransform;
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0f, 0.5f);
            spanLines.Add(img);
        }
    }

    // ==============================================================================================

    void LateUpdate()
    {
        bool visible = Visible == null || Visible();
        var b = Body != null ? Body() : null;
        if (!visible || b?.surface == null)
        {
            if (content.gameObject.activeSelf) content.gameObject.SetActive(false);
            return;
        }
        if (!content.gameObject.activeSelf) content.gameObject.SetActive(true);

        if (b != cur) { cur = b; animSig = null; aoeDirty = true; flowDirty = true; }
        if (Time.unscaledTime >= nextSigCheck)
        {
            nextSigCheck = Time.unscaledTime + 0.5f;
            string sig = BuildSignature(cur);
            if (sig != animSig) { animSig = sig; RebuildEmitters(cur); aoeDirty = true; flowDirty = true; }
        }

        float dt = Time.unscaledDeltaTime, t = Time.unscaledTime;
        TickAnimations(dt, t);
        TickArea(t);
        TickFlow(dt, t);
        TickSeam();
    }

    // ==============================================================================================
    // ACROSS THE SEAM (2026-10-11)
    //
    // The map wraps in longitude: once it is wider than its pane, the Planet View shows a mirror of the
    // world one map-width to either side. The terrain, overlays and buildings are mirrored there — the
    // effects were not, so smoke, blades, reach and power pulses vanished at the seam and a building on the
    // far side of it stood dead. Rather than teach every effect to draw itself twice, this pass runs after
    // all of them: every effect drawn this frame gets a TWIN one map-width away on the side the mirror is,
    // a copy of its graphic, size, pivot, rotation and colour. Twins that land outside the pane are culled
    // by its RectMask2D, so the only real cost is the copy.
    //
    // Every effect is a direct child of one of the three layers, centre-anchored (Sprite, Dot, AddSpan),
    // which is what lets one generic pass cover them all. Twins live on their own layer so the passes
    // above never see them, and are pooled.
    // ==============================================================================================

    /// Is the map wrapping (wider than its pane, mirrors up)? Wired by the Planet View.
    public System.Func<bool> Wraps;

    /// Which side the Planet View's single wrap mirror is on (-1 west, +1 east). Every twin goes there.
    public System.Func<int> WrapSide;
    int seamSide;

    RectTransform seamLayer;
    readonly List<Graphic> seamTwins = new List<Graphic>();

    // The area-of-effect twins have a holder of their own, first under the seam layer (so below the
    // other twins, as the area layer is below the others on the map), carrying a CanvasGroup that is
    // given the area's pulse each frame — the twins copy the tiles' full-alpha colour, and the group
    // supplies the breath, exactly as it does for the originals (see TickArea).
    RectTransform seamAoeLayer;
    CanvasGroup seamAoeGroup;
    readonly List<Graphic> seamAoeTwins = new List<Graphic>();

    void TickSeam()
    {
        bool on = Wraps != null && Wraps();
        if (seamLayer == null)
        {
            if (!on) return;
            seamLayer = Layer("SeamTwins");
        }
        if (seamAoeLayer == null)
        {
            seamAoeLayer = UIFactory.NewUI(seamLayer, "AreaTwins").GetComponent<RectTransform>();
            UIFactory.Stretch(seamAoeLayer);
            seamAoeLayer.SetAsFirstSibling();
            seamAoeGroup = seamAoeLayer.gameObject.AddComponent<CanvasGroup>();
            seamAoeGroup.interactable = false;
            seamAoeGroup.blocksRaycasts = false;
        }
        if (aoeGroup != null && seamAoeGroup.alpha != aoeGroup.alpha) seamAoeGroup.alpha = aoeGroup.alpha;

        int used = 0, usedAoe = 0;
        if (on)
        {
            seamSide = WrapSide != null ? WrapSide() : 0;
            float w = root.rect.width;
            usedAoe = TwinLayer(aoeLayer, w, usedAoe, seamAoeTwins, seamAoeLayer);
            used = TwinLayer(flowLayer, w, used, seamTwins, seamLayer);
            used = TwinLayer(animLayer, w, used, seamTwins, seamLayer);
        }
        for (int i = used; i < seamTwins.Count; i++)
            if (seamTwins[i] != null && seamTwins[i].gameObject.activeSelf) seamTwins[i].gameObject.SetActive(false);
        for (int i = usedAoe; i < seamAoeTwins.Count; i++)
            if (seamAoeTwins[i] != null && seamAoeTwins[i].gameObject.activeSelf) seamAoeTwins[i].gameObject.SetActive(false);
    }

    int TwinLayer(RectTransform layer, float mapW, int used, List<Graphic> pool, RectTransform parent)
    {
        if (layer == null || !layer.gameObject.activeSelf) return used;   // a hidden layer has no twins
        for (int i = 0; i < layer.childCount; i++)
        {
            var src = layer.GetChild(i).GetComponent<Graphic>();
            if (src == null || !src.enabled || !src.gameObject.activeSelf) continue;
            var srt = src.rectTransform;
            // The twin goes on the side the nearer mirror is: an effect in the west half shows again past
            // the east edge, and vice versa. A pane is never wider than the map while it wraps, so one twin
            // per effect covers every seam that can be on screen.
            // With the Planet View's single, moving mirror (2026-12-09) every twin goes on its side; the old
            // nearer-mirror rule is kept for a host that does not say.
            float dx = seamSide != 0 ? seamSide * mapW : (srt.anchoredPosition.x < 0f ? mapW : -mapW);

            var twin = TwinAt(used, src, pool, parent);
            if (twin == null) continue;
            used++;
            var trt = twin.rectTransform;
            trt.pivot = srt.pivot;
            trt.sizeDelta = srt.sizeDelta;
            trt.localRotation = srt.localRotation;
            trt.anchoredPosition = srt.anchoredPosition + new Vector2(dx, 0f);
            twin.color = src.color;
            if (src is RawImage sr && twin is RawImage tr) { tr.texture = sr.texture; tr.uvRect = sr.uvRect; }
            else if (src is Image si && twin is Image ti) { ti.sprite = si.sprite; ti.type = si.type; }
        }
        return used;
    }

    /// The pooled twin in slot `i`, of the same graphic type as `src` (rebuilt if the slot holds the other).
    Graphic TwinAt(int i, Graphic src, List<Graphic> pool, RectTransform parent)
    {
        bool raw = src is RawImage;
        while (pool.Count <= i) pool.Add(null);
        var g = pool[i];
        if (g != null && (g is RawImage) != raw) { Destroy(g.gameObject); g = null; }
        if (g == null)
        {
            var go = UIFactory.NewUI(parent, "twin");
            g = raw ? (Graphic)go.AddComponent<RawImage>() : go.AddComponent<Image>();
            g.raycastTarget = false;
            var rt = g.rectTransform;
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            pool[i] = g;
        }
        if (!g.gameObject.activeSelf) g.gameObject.SetActive(true);
        return g;
    }
}
