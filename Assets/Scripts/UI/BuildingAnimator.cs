using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

// ============================================================================================
// BUILDING ANIMATOR — every building class's working animation, tied to what it is doing (2026-12-09)
//
// Lives beside SurfaceFx on the Planet View's map (SurfaceFx.Create attaches it; SurfaceFx skips its own
// emitters for every class this owns — everything except Farmland, whose harvesters are SurfaceFx's). One
// layer under SurfaceFx's (so power flow and areas draw over it), its own seam twins.
//
// WHAT MOVES (per class; see Rebuild):
//   Mines — drill heads bobbing, ore carts shuttling, dust.      Deep Core Mine — heat rings up the shaft.
//   Refinery — smelt glow pulses, smoke.   Factory — smoke, weld sparks, a conveyor packet.
//   Combustion — dark smoke, furnace glow.  Steam turbine — steam, a spinning rotor.
//   Geothermal — steam GEYSERS (bursts), vent glow.  Fission — cooling-tower steam, core pulse rings, beacon.
//   Fusion — twin pulse rings, an orbiting plasma knot, a breathing core.
//   Solar — a glint sweeping the panels.   Wind — blades spinning at the WIND INDEX of their tile.
//   Hydro — water streaks and foam.  Hydro Pump / Desalination — ripples, flow, steam.
//   Irrigation Hub — sprinkler heads turning and throwing droplets.
//   Labs — a scanning beam sweeping, blinking lights.  Particle Accelerator — a beam knot racing the ring.
//   Proving Grounds — a test vehicle on the track, the odd blast.  Deep Space Array — pulses off the dish.
//   Spaceport — landing lights chasing round the pad, a launch streak every so often.
//   Shipyard / Orbital Foundry — a crane jib swinging, welding sparks, launches / a glowing pour.
//   Capitol, City Center, Administration, colony base — window lights, a beacon pulse ring.
//   Housing — window lights, more of them the bigger the block.   Storage — crates sliding.
//   Logistics Hub — packets running out to the buildings round it and back.
//   Power Node — beacon, an arc now and then.   Capacitor — a glow as bright as its charge.
//   SUPPORT buildings (Refinery, Power Distribution, Irrigation Hub) — an aura ring that grows out to the
//   edge of their real area (SupportBuildings.ReachTier).   Roads — tiny vehicles wandering the network.
//   Species-unique: Arcology, Tidal Generator, Spawning Reef, Magma Forge, Resonance Spire, Deep Archive,
//   Cryo Vault, Sun Grove, Mother Tree each have their own.
//   SPECIES FLAVOUR: lamp and glow colours are the owner's (BuildingArt.LampColor / GlowColor); Aquarii
//   buildings shed bubbles, Pyrothian ones embers, Cryithn ones frost glints, Sylvan ones pollen; the
//   organic species breathe (smooth sine) where Terrans and Pyrothians blink, and Cryithn run slow.
//
// TIMING — every animation's clock runs at the building's TEMPO, refreshed four times a second:
//   powered consumer   0.2 .. 1.15 with the share of its draw it is served (PowerGrid.ServedOf)
//   unpowered          dimmed, slow, and STUTTERING (a freeze for ~0.5 s every ~3 s), plus the red warning
//   generator          its siting (efficiency), wind turbines their tile's Wind Index
//   condition          tempo x (0.5 + 0.5 x health); below 60% the building also smokes dark and sparks
//   idle factory       x 0.35 while nothing on the world is being built (Industry.Busy)
//   under construction a crane swings over the job and welding sparks ride its bottom-up fill line;
//                      a paused job's crane stands still
//   phases are hashed from the building's position, so identical buildings never move in lockstep.
//
// LOD and BUDGET: nothing below 6 px per tile; below 14 px only each building's primary effect, at half
// the particle rate; at most MaxFx persistent images and MaxParticles particles (a fixed pool — no
// allocation per frame). Effects are rebuilt only when the buildings / jobs change (a hash, twice a second).
// ============================================================================================
public class BuildingAnimator : MonoBehaviour
{
    SurfaceFx host;
    RectTransform root, layer, seamLayer;

    /// Which classes this animates (SurfaceFx leaves them alone). Farmland stays SurfaceFx's.
    public static bool Owns(SurfaceBuildingType t)
        => t != SurfaceBuildingType.Farm && t != SurfaceBuildingType.StorageDepot;

    public static BuildingAnimator Attach(SurfaceFx fx)
    {
        var a = fx.gameObject.AddComponent<BuildingAnimator>();
        a.host = fx;
        a.root = fx.GetComponent<RectTransform>();
        a.layer = UIFactory.NewUI(a.root, "BuildingAnim").GetComponent<RectTransform>();
        UIFactory.Stretch(a.layer);
        a.layer.SetAsFirstSibling();   // under SurfaceFx's content: power flow and areas draw over it
        ConstructionAnim.Attach(fx, a.root, a.layer);   // building sites (UI/ConstructionAnim.cs) — just above this layer
        return a;
    }

    // ---- Geometry ---------------------------------------------------------------------------------

    CelestialBody cur;
    int W => cur != null && cur.surface != null ? cur.surface.width : 1;
    int H => cur != null && cur.surface != null ? cur.surface.height : 1;
    float TilePx => root.rect.width / Mathf.Max(1, W);

    Vector2 Local(float gx, float gy)
    {
        var r = root.rect;
        return new Vector2((gx / W - 0.5f) * r.width, (gy / H - 0.5f) * r.height);
    }

    // ---- Textures (made once) ---------------------------------------------------------------------

    static Texture2D texDot, texSquare, texRing, texBlades;

    static Texture2D Dot()
    {
        if (texDot != null) return texDot;
        const int n = 32;
        texDot = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        var px = new Color32[n * n];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(n / 2f, n / 2f)) / (n / 2f);
                float k = Mathf.Clamp01(1f - d);
                px[y * n + x] = new Color32(255, 255, 255, (byte)(k * k * 255f));
            }
        texDot.SetPixels32(px); texDot.Apply(false, true);
        return texDot;
    }

    static Texture2D Square()
    {
        if (texSquare != null) return texSquare;
        texSquare = new Texture2D(2, 2, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
        var w = new Color32(255, 255, 255, 255);
        texSquare.SetPixels32(new[] { w, w, w, w }); texSquare.Apply(false, true);
        return texSquare;
    }

    static Texture2D Ring()
    {
        if (texRing != null) return texRing;
        const int n = 64;
        texRing = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        var px = new Color32[n * n];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(n / 2f, n / 2f)) / (n / 2f);
                float k = Mathf.Clamp01(1f - Mathf.Abs(d - 0.86f) / 0.1f);
                px[y * n + x] = new Color32(255, 255, 255, (byte)(k * 255f));
            }
        texRing.SetPixels32(px); texRing.Apply(false, true);
        return texRing;
    }

    static Texture2D Blades()
    {
        if (texBlades != null) return texBlades;
        const int n = 32;
        texBlades = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Point };
        var px = new Color32[n * n];
        for (int k = 0; k < 3; k++)
        {
            float a = k * Mathf.PI * 2f / 3f + Mathf.PI / 2f;
            for (float t = 0; t < 14f; t += 0.25f)
            {
                int x = Mathf.Clamp(Mathf.RoundToInt(16 + Mathf.Cos(a) * t), 0, n - 1);
                int y = Mathf.Clamp(Mathf.RoundToInt(16 + Mathf.Sin(a) * t), 0, n - 1);
                px[y * n + x] = new Color32(245, 248, 252, 255);
                if (x > 0) px[y * n + x - 1] = new Color32(245, 248, 252, 255);
            }
        }
        for (int y = 14; y < 18; y++) for (int x = 14; x < 18; x++) px[y * n + x] = new Color32(200, 205, 212, 255);
        texBlades.SetPixels32(px); texBlades.Apply(false, true);
        return texBlades;
    }

    RawImage NewImage(Texture2D tex, bool line = false)
    {
        var img = UIFactory.NewUI(layer, "fx").AddComponent<RawImage>();
        img.texture = tex; img.raycastTarget = false; img.enabled = false;
        var rt = img.rectTransform;
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = line ? new Vector2(0f, 0.5f) : new Vector2(0.5f, 0.5f);
        return img;
    }

    // ---- State --------------------------------------------------------------------------------------

    enum Kind
    {
        Smoke, Steam, Dust, Spark, Ember, Bubble, Pollen, Frost, Twinkle, Flow, Geyser,   // particle emitters
        Glow, Ring, Blink, Spin, Sweep, Shuttle, Crane, Orbit, Bob, Glint, Streak, Warn, Car, Charge, Aura, Weld
    }

    sealed class Status
    {
        public PlacedBuilding p;
        public SurfaceBuildJob job;       // a construction site instead of a building
        public float tempo = 1f, dim = 1f;
        public bool unpowered, damaged;
        public float phase;
        public int species;
        public Vector2 top, centre, min, max;
        public float dmgTimer;
    }

    sealed class Fx
    {
        public Kind kind;
        public Status st;
        public Vector2 at, b;            // grid units; b = a second point (shuttle end, crane tip, orbit radius)
        public Color color;
        public float period, phase, size, timer, clock, extra;
        public bool primary;
        public RawImage img;
        public Vector2Int cell, next;    // roads
        public float prog;
    }

    struct Particle
    {
        public RawImage img;
        public Vector2 at, vel;
        public float age, life, size0, size1, grav;
        public Color color;
    }

    readonly List<Status> statuses = new List<Status>();
    readonly List<Fx> fx = new List<Fx>();
    const int MaxFx = 900;
    const int MaxParticles = 240;
    readonly Particle[] parts = new Particle[MaxParticles];
    int partCount;
    long sig;
    float nextSigCheck, nextStatus;
    readonly HashSet<Vector2Int> roadCells = new HashSet<Vector2Int>();
    readonly Vector2Int[] roadScratch = new Vector2Int[4];

    // ---- The frame ---------------------------------------------------------------------------------

    static readonly PerfSection PerfLateUpdate = PerfProbe.Section("BuildingAnimator.LateUpdate");   // PerfOverlay / Unity Profiler
    void LateUpdate()
    {
        using var perf = PerfLateUpdate.Measure();
        bool visible = host != null && (host.Visible == null || host.Visible());
        var b = host != null && host.Body != null ? host.Body() : null;
        if (!visible || b == null || b.surface == null)
        {
            if (layer.gameObject.activeSelf) layer.gameObject.SetActive(false);
            if (seamLayer != null && seamLayer.gameObject.activeSelf) seamLayer.gameObject.SetActive(false);
            return;
        }
        if (!layer.gameObject.activeSelf) layer.gameObject.SetActive(true);
        if (b != cur) { cur = b; sig = 0; nextSigCheck = 0f; }

        float now = Time.unscaledTime, dt = Mathf.Min(0.1f, Time.unscaledDeltaTime);
        if (now >= nextSigCheck)
        {
            nextSigCheck = now + 0.5f;
            long s = Signature(cur);
            if (s != sig) { sig = s; Rebuild(); nextStatus = 0f; }
        }
        if (now >= nextStatus) { nextStatus = now + 0.25f; RefreshStatus(); }

        float px = TilePx;
        bool show = px >= 6f;
        if (show != layer.gameObject.activeSelf) layer.gameObject.SetActive(show);
        if (show) Tick(dt, now, px, px < 14f);
        TickSeam(show);
    }

    // ---- What is standing (hash) -------------------------------------------------------------------

    static long Mix(long k, long v) { unchecked { return (k ^ v) * 1099511628211L; } }

    long Signature(CelestialBody b)
    {
        long k = 1469598103934665603L;
        k = Mix(k, b.GetHashCode()); k = Mix(k, BuildingArt.SpeciesOf(b));
        var list = SurfaceBuildManager.On(b);
        if (list != null)
        {
            k = Mix(k, list.Count);
            for (int i = 0; i < list.Count; i++)
            {
                var p = list[i];
                if (p == null) continue;
                k = Mix(k, p.type); k = Mix(k, p.x * 7919L + p.y); k = Mix(k, p.rotation); k = Mix(k, p.TileCount); k = Mix(k, p.level);
            }
        }
        var jobs = SurfaceBuildQueue.Peek(b);
        if (jobs != null)
        {
            k = Mix(k, jobs.Count + 1000);
            for (int i = 0; i < jobs.Count; i++)
            {
                var j = jobs[i];
                if (j == null || j.cells == null || j.cells.Count == 0) continue;
                k = Mix(k, (int)j.type); k = Mix(k, j.cells[0].x * 7919L + j.cells[0].y); k = Mix(k, j.cells.Count);
            }
        }
        return k;
    }

    // ---- Build the effects ---------------------------------------------------------------------------

    void Rebuild()
    {
        foreach (var e in fx) if (e.img != null) Destroy(e.img.gameObject);
        fx.Clear();
        statuses.Clear();
        for (int i = 0; i < partCount; i++) if (parts[i].img != null) parts[i].img.enabled = false;
        partCount = 0;
        roadCells.Clear();
        if (cur == null || cur.surface == null) return;

        int sp = BuildingArt.SpeciesOf(cur);
        var list = SurfaceBuildManager.On(cur);
        if (list != null)
        {
            foreach (var p in list)
                if (p != null && CityFreight.IsRoad(p.Type))
                    foreach (var c in SurfaceBuildingDatabase.Footprint(p)) roadCells.Add(c);

            foreach (var p in list)
            {
                if (p == null || !Owns(p.Type) || CityFreight.IsRoad(p.Type)) continue;
                var cells = SurfaceBuildingDatabase.Footprint(p);
                if (cells == null || cells.Count == 0) continue;
                var st = NewStatus(p, null, cells, sp);
                AddFor(st, p.Type, cells, sp, list);
            }
        }
        AddRoadCars(sp);

        var jobs = SurfaceBuildQueue.Peek(cur);
        if (jobs != null)
            foreach (var j in jobs)
            {
                if (j == null || j.cells == null || j.cells.Count == 0) continue;
                var st = NewStatus(null, j, j.cells, sp);
                AddConstruction(st);
            }
    }

    Status NewStatus(PlacedBuilding p, SurfaceBuildJob j, List<Vector2Int> cells, int sp)
    {
        var st = new Status { p = p, job = j, species = sp };
        var mn = new Vector2(float.MaxValue, float.MaxValue); var mx = new Vector2(float.MinValue, float.MinValue);
        float sx = 0f, sy = 0f;
        foreach (var c in cells)
        {
            mn = Vector2.Min(mn, new Vector2(c.x, c.y)); mx = Vector2.Max(mx, new Vector2(c.x + 1, c.y + 1));
            sx += c.x + 0.5f; sy += c.y + 0.5f;
        }
        st.min = mn; st.max = mx;
        st.centre = new Vector2(sx / cells.Count, sy / cells.Count);
        st.top = new Vector2(mx.x - 0.35f, mx.y - 0.25f);
        var o = cells[0];
        st.phase = Mathf.Repeat(o.x * 0.37f + o.y * 0.71f + (p != null ? p.type : 0) * 0.13f, 1f);
        statuses.Add(st);
        return st;
    }

    Fx Add(Kind k, Status st, Vector2 at, Color c, float period, float size, bool primary, float phaseOffset = 0f)
    {
        if (fx.Count >= MaxFx && !primary) return null;
        var e = new Fx
        {
            kind = k, st = st, at = at, color = c, period = Mathf.Max(0.05f, period), size = size, primary = primary,
            phase = Mathf.Repeat(st.phase + phaseOffset, 1f)
        };
        e.timer = e.phase * e.period;
        switch (k)
        {
            case Kind.Glow: case Kind.Blink: case Kind.Warn: case Kind.Orbit: case Kind.Glint: case Kind.Charge:
                e.img = NewImage(Dot()); break;
            case Kind.Ring: case Kind.Aura: e.img = NewImage(Ring()); break;
            case Kind.Spin: e.img = NewImage(Blades()); break;
            case Kind.Sweep: case Kind.Crane: e.img = NewImage(Square(), true); break;
            case Kind.Shuttle: case Kind.Bob: case Kind.Car: case Kind.Streak: e.img = NewImage(Square()); break;
        }
        if (e.img != null) e.img.color = c;
        fx.Add(e);
        return e;
    }

    static readonly Color Smoke = new Color(0.42f, 0.42f, 0.44f, 0.7f);
    static readonly Color DarkSmoke = new Color(0.2f, 0.19f, 0.2f, 0.75f);
    static readonly Color Steam = new Color(0.95f, 0.97f, 1f, 0.65f);
    static readonly Color Spark = new Color(1f, 0.82f, 0.35f, 1f);
    static readonly Color Heat = new Color(1f, 0.5f, 0.15f, 1f);
    static readonly Color Beacon = new Color(1f, 0.25f, 0.2f, 1f);
    static readonly Color Water = new Color(0.7f, 0.9f, 1f, 0.9f);
    static readonly Color Dust = new Color(0.62f, 0.5f, 0.36f, 0.6f);
    static readonly Color Ore = new Color(0.84f, 0.59f, 0.33f, 1f);

    /// A point in the footprint's box, by fractions (0,0 = bottom-left, 1,1 = top-right).
    static Vector2 In(Status st, float fx01, float fy01)
        => new Vector2(Mathf.Lerp(st.min.x, st.max.x, fx01), Mathf.Lerp(st.min.y, st.max.y, fy01));

    void AddFor(Status st, SurfaceBuildingType t, List<Vector2Int> cells, int sp, List<PlacedBuilding> all)
    {
        Color lamp = BuildingArt.LampColor(sp), glow = BuildingArt.GlowColor(sp);
        int n = cells.Count;
        switch (t)
        {
            case SurfaceBuildingType.Mine:
                for (int i = 0; i < n && i < 6; i++)
                {
                    var c = cells[i];
                    Add(Kind.Bob, st, new Vector2(c.x + 0.5f, c.y + 0.62f), new Color(0.55f, 0.6f, 0.68f), 0.7f, 0.16f, i == 0, i * 0.31f);
                    Add(Kind.Dust, st, new Vector2(c.x + 0.5f, c.y + 0.45f), Dust, 1.3f, 0.35f, false, i * 0.17f);
                }
                {
                    var e = Add(Kind.Shuttle, st, new Vector2(cells[0].x + 0.2f, cells[0].y + 0.2f), Ore, 4f, 0.13f, n > 1);
                    if (e != null) e.b = new Vector2(cells[n - 1].x + 0.8f, cells[n - 1].y + 0.2f);
                }
                break;

            case SurfaceBuildingType.DeepCoreMine:
                Add(Kind.Ring, st, In(st, 0.5f, 0.34f), Heat, 1.6f, 1.3f, true);
                Add(Kind.Glow, st, In(st, 0.5f, 0.34f), Heat, 1.1f, 0.5f, false);
                Add(Kind.Dust, st, In(st, 0.5f, 0.3f), Dust, 0.9f, 0.5f, false);
                Add(Kind.Spark, st, In(st, 0.5f, 0.6f), Spark, 0.8f, 0.14f, false);
                break;

            case SurfaceBuildingType.Refinery:
                for (int i = 0; i < n && i < 4; i++)
                    Add(Kind.Glow, st, new Vector2(cells[i].x + 0.6f, cells[i].y + 0.4f), Heat, 1.4f, 0.45f, i == 0, i * 0.27f);
                Add(Kind.Smoke, st, st.top, Smoke, 0.8f, 0.6f, false);
                AddAura(st, t);
                break;

            case SurfaceBuildingType.Factory:
                Add(Kind.Smoke, st, st.top, Smoke, 0.75f, 0.6f, true);
                Add(Kind.Spark, st, st.centre, Spark, 0.5f, 0.16f, false);
                {
                    var e = Add(Kind.Shuttle, st, new Vector2(st.min.x + 0.15f, st.min.y + 0.22f), lamp, 2.6f, 0.12f, false);
                    if (e != null) e.b = new Vector2(st.max.x - 0.15f, st.min.y + 0.22f);
                }
                break;

            case SurfaceBuildingType.CombustionPlant:
                for (int i = 0; i < n && i < 4; i++)
                    Add(Kind.Smoke, st, new Vector2(cells[i].x + 0.75f, cells[i].y + 0.9f), DarkSmoke, 0.5f, 0.7f, i == 0, i * 0.3f);
                Add(Kind.Glow, st, In(st, 0.35f, 0.25f), Heat, 0.9f, 0.4f, false);
                break;

            case SurfaceBuildingType.SteamTurbine:
                for (int i = 0; i < n && i < 4; i++)
                    Add(Kind.Steam, st, new Vector2(cells[i].x + 0.4f, cells[i].y + 0.85f), Steam, 0.45f, 0.75f, i == 0, i * 0.23f);
                Extra(Add(Kind.Spin, st, In(st, 0.5f, 0.35f), new Color(0.85f, 0.9f, 1f), 1f, 0.45f, false), 300f);
                break;

            case SurfaceBuildingType.GeothermalPlant:
                Add(Kind.Geyser, st, In(st, 0.22f, 0.3f), Steam, 3.6f, 0.9f, true);
                Add(Kind.Geyser, st, In(st, 0.72f, 0.2f), Steam, 4.4f, 0.8f, false, 0.5f);
                Add(Kind.Glow, st, In(st, 0.22f, 0.28f), Heat, 1.5f, 0.55f, false);
                Add(Kind.Steam, st, In(st, 0.7f, 0.85f), Steam, 0.6f, 0.7f, false);
                break;

            case SurfaceBuildingType.FissionReactor:
                for (int i = 0; i < n && i < 4; i++)
                    Add(Kind.Steam, st, new Vector2(cells[i].x + 0.5f, cells[i].y + 0.95f), Steam, 0.4f, 1f, i == 0, i * 0.21f);
                Add(Kind.Ring, st, st.centre, new Color(0.45f, 0.9f, 1f), 2.2f, 1.1f, false);
                Add(Kind.Blink, st, st.top, Beacon, 1.6f, 0.16f, false);
                break;

            case SurfaceBuildingType.FusionReactor:
                Add(Kind.Ring, st, st.centre, new Color(0.5f, 0.9f, 1f), 1.8f, 1.6f, true);
                Add(Kind.Ring, st, st.centre, new Color(0.7f, 0.95f, 1f), 1.8f, 1.6f, false, 0.5f);
                {
                    var e = Add(Kind.Orbit, st, st.centre, new Color(0.8f, 1f, 1f), 1.1f, 0.22f, false);
                    if (e != null) e.b = new Vector2((st.max.x - st.min.x) * 0.3f, (st.max.y - st.min.y) * 0.3f);
                }
                Add(Kind.Glow, st, st.centre, new Color(0.55f, 0.9f, 1f), 0.8f, 0.7f, false);
                break;

            case SurfaceBuildingType.SolarArray:
                Add(Kind.Glint, st, st.centre, new Color(1f, 1f, 1f, 0.85f), 4.5f, 0.5f, true);
                Add(Kind.Twinkle, st, st.centre, new Color(0.8f, 0.9f, 1f, 0.8f), 1.2f, 0.12f, false);
                break;

            case SurfaceBuildingType.WindFarm:
                for (int i = 0; i < n && i < 16; i++)
                {
                    var c = cells[i];
                    float wind = cur != null ? SurfaceIndex.Get(cur, SurfaceIndexKind.Wind, SphereGrid.WrapX(W, H, c.x), c.y) : 0.5f;
                    var e = Add(Kind.Spin, st, new Vector2(c.x + 0.5f, c.y + 0.62f), Color.white, 1f, 0.85f, i < 4, i * 0.37f);
                    if (e != null) e.extra = Mathf.Lerp(60f, 420f, Mathf.Clamp01(wind));
                }
                break;

            case SurfaceBuildingType.HydroPlant:
                Add(Kind.Flow, st, st.centre, Water, 0.22f, 0.14f, true);
                Add(Kind.Steam, st, In(st, 0.5f, 0.15f), new Color(0.9f, 0.96f, 1f, 0.5f), 0.5f, 0.4f, false);
                break;

            case SurfaceBuildingType.HydroPump:
                Add(Kind.Ring, st, In(st, 0.68f, 0.38f), Water, 1.8f, 0.55f, true);
                Add(Kind.Flow, st, In(st, 0.3f, 0.18f), Water, 0.6f, 0.1f, false);
                break;

            case SurfaceBuildingType.DesalinationPlant:
                Add(Kind.Flow, st, In(st, 0.5f, 0.1f), Water, 0.25f, 0.14f, true);
                Add(Kind.Ring, st, In(st, 0.22f, 0.75f), Water, 2.1f, 0.6f, false);
                Add(Kind.Steam, st, In(st, 0.7f, 0.9f), Steam, 0.7f, 0.6f, false);
                break;

            case SurfaceBuildingType.IrrigationHub:
                for (int i = 0; i < n && i < 6; i++)
                {
                    var e = Add(Kind.Orbit, st, new Vector2(cells[i].x + 0.5f, cells[i].y + 0.5f), Water, 1.6f, 0.12f, i == 0, i * 0.19f);
                    if (e != null) { e.b = new Vector2(0.3f, 0.3f); e.extra = 1f; }   // extra: throws droplets
                }
                AddAura(st, t);
                break;

            case SurfaceBuildingType.PowerDistribution:
                for (int i = 0; i < n && i < 3; i++)
                    Add(Kind.Spark, st, new Vector2(cells[i].x + 0.5f, cells[i].y + 0.8f), new Color(1f, 0.95f, 0.5f), 1.3f, 0.12f, i == 0, i * 0.4f);
                AddAura(st, t);
                break;

            case SurfaceBuildingType.ResearchOutpost:
            case SurfaceBuildingType.ResearchCenter:
                Add(Kind.Sweep, st, st.top, glow, 3.2f, 1.4f, true);
                Add(Kind.Blink, st, st.top, glow, 1.4f, 0.16f, false);
                if (t == SurfaceBuildingType.ResearchCenter) Add(Kind.Twinkle, st, st.centre, lamp, 0.5f, 0.1f, false);
                break;

            case SurfaceBuildingType.ParticleAccelerator:
            {
                var e = Add(Kind.Orbit, st, In(st, 0.5f, 0.47f), new Color(0.6f, 0.95f, 1f), 0.45f, 0.2f, true);
                if (e != null) e.b = new Vector2((st.max.x - st.min.x) * 0.38f, (st.max.y - st.min.y) * 0.38f);
                Add(Kind.Blink, st, In(st, 0.5f, 0.85f), new Color(0.7f, 0.95f, 1f), 0.9f, 0.25f, false);
                break;
            }

            case SurfaceBuildingType.ProvingGrounds:
            {
                var e = Add(Kind.Orbit, st, In(st, 0.5f, 0.44f), new Color(1f, 0.75f, 0.3f), 3.2f, 0.16f, true);
                if (e != null) e.b = new Vector2((st.max.x - st.min.x) * 0.36f, (st.max.y - st.min.y) * 0.36f);
                Add(Kind.Geyser, st, In(st, 0.62f, 0.4f), Smoke, 6.5f, 0.7f, false);
                break;
            }

            case SurfaceBuildingType.CulturalInstitute:
                Add(Kind.Twinkle, st, st.centre, lamp, 0.45f, 0.1f, true);
                Add(Kind.Blink, st, In(st, 0.5f, 0.95f), new Color(0.5f, 1f, 0.6f), 1.8f, 0.18f, false);
                break;

            case SurfaceBuildingType.DeepSpaceArray:
                Add(Kind.Ring, st, In(st, 0.47f, 0.9f), glow, 2.4f, 2.4f, true);
                Add(Kind.Sweep, st, In(st, 0.47f, 0.6f), glow, 5f, 1.6f, false);
                Add(Kind.Blink, st, In(st, 0.47f, 0.9f), glow, 1.2f, 0.2f, false);
                break;

            case SurfaceBuildingType.Spaceport:
                for (int i = 0; i < 4; i++)
                {
                    float a = i * Mathf.PI * 0.5f + Mathf.PI * 0.25f;
                    Add(Kind.Blink, st, In(st, 0.44f + Mathf.Cos(a) * 0.3f, 0.47f + Mathf.Sin(a) * 0.3f), lamp, 1.2f, 0.13f, i == 0, i * 0.25f);
                }
                Add(Kind.Streak, st, In(st, 0.44f, 0.47f), new Color(1f, 0.95f, 0.8f), 12f, 0.16f, false);
                Add(Kind.Blink, st, st.top, Beacon, 1.5f, 0.16f, false);
                break;

            case SurfaceBuildingType.SurfaceShipyard:
            case SurfaceBuildingType.OrbitalFoundry:
            {
                var e = Add(Kind.Crane, st, In(st, 0.12f, 0.9f), new Color(1f, 0.82f, 0.25f), 6f, 0.07f, true);
                if (e != null) e.b = new Vector2(Mathf.Min(1.8f, (st.max.x - st.min.x) * 0.55f), 0f);
                Add(Kind.Spark, st, In(st, 0.5f, 0.45f), new Color(0.7f, 0.9f, 1f), 0.22f, 0.16f, false);
                Add(Kind.Blink, st, st.top, Beacon, 1.3f, 0.16f, false);
                if (t == SurfaceBuildingType.SurfaceShipyard) Add(Kind.Streak, st, In(st, 0.5f, 0.5f), new Color(1f, 0.95f, 0.8f), 24f, 0.2f, false);
                else Add(Kind.Glow, st, In(st, 0.31f, 0.7f), Heat, 1.2f, 0.9f, false);
                break;
            }

            case SurfaceBuildingType.PlanetCapitol:
            case SurfaceBuildingType.CityCenter:
            case SurfaceBuildingType.ColonyShipBase:
            case SurfaceBuildingType.PlanetaryAdministration:
            case SurfaceBuildingType.Arcology:
                Add(Kind.Twinkle, st, st.centre, lamp, t == SurfaceBuildingType.Arcology ? 0.25f : 0.4f, 0.1f, true);
                Add(Kind.Ring, st, In(st, 0.5f, 0.85f), glow, 3.2f, 1.6f, false);
                Add(Kind.Blink, st, In(st, 0.5f, 0.97f), new Color(0.45f, 1f, 0.6f), 1.8f, 0.2f, false);
                break;

            case SurfaceBuildingType.Habitat:
            case SurfaceBuildingType.CityBlock:
            case SurfaceBuildingType.Settlement:
            case SurfaceBuildingType.Town:
            case SurfaceBuildingType.City:
                Add(Kind.Twinkle, st, st.centre, lamp, 0.55f / Mathf.Sqrt(Mathf.Max(1, n)), 0.1f, true);
                break;

            case SurfaceBuildingType.StorageFacility:
            {
                var c = cells[0];
                if (((c.x * 3 + c.y) & 1) == 0)
                {
                    var e = Add(Kind.Shuttle, st, new Vector2(c.x + 0.2f, c.y + 0.35f), new Color(0.85f, 0.6f, 0.3f), 3.2f, 0.16f, false);
                    if (e != null) e.b = new Vector2(c.x + 0.8f, c.y + 0.35f);
                }
                break;
            }

            case SurfaceBuildingType.LogisticsHub:
                AddPackets(st, all, lamp);
                Add(Kind.Blink, st, st.top, lamp, 1.1f, 0.16f, false);
                break;

            case SurfaceBuildingType.PowerNode:
                Add(Kind.Blink, st, new Vector2(st.min.x + 0.5f, st.max.y - 0.2f), Beacon, 1.2f, 0.18f, true);
                Add(Kind.Spark, st, new Vector2(st.min.x + 0.5f, st.max.y - 0.3f), new Color(0.7f, 0.9f, 1f), 4f, 0.1f, false);
                break;

            case SurfaceBuildingType.Capacitor:
                for (int i = 0; i < n && i < 4; i++)
                    Add(Kind.Charge, st, new Vector2(cells[i].x + 0.5f, cells[i].y + 0.5f), new Color(0.4f, 0.85f, 1f), 2.4f, 0.4f, i == 0, i * 0.2f);
                break;

            // ---- Species-unique ----
            case SurfaceBuildingType.TidalGenerator:
                Extra(Add(Kind.Spin, st, In(st, 0.31f, 0.5f), new Color(0.9f, 1f, 1f), 1f, 0.5f, true), 140f);
                Extra(Add(Kind.Spin, st, In(st, 0.69f, 0.5f), new Color(0.9f, 1f, 1f), 1f, 0.5f, false, 0.3f), 140f);
                Add(Kind.Flow, st, In(st, 0.5f, 0.5f), Water, 0.3f, 0.12f, false);
                Add(Kind.Bubble, st, In(st, 0.5f, 0.45f), new Color(0.8f, 1f, 1f, 0.8f), 0.7f, 0.12f, false);
                break;

            case SurfaceBuildingType.SpawningReef:
                for (int i = 0; i < n && i < 6; i++)
                {
                    var c = cells[i];
                    Add(Kind.Glow, st, new Vector2(c.x + 0.45f, c.y + 0.5f), glow, 2.6f, 0.5f, i == 0, i * 0.29f);
                    Add(Kind.Bubble, st, new Vector2(c.x + 0.5f, c.y + 0.5f), new Color(0.85f, 1f, 1f, 0.8f), 1.1f, 0.1f, false, i * 0.13f);
                }
                break;

            case SurfaceBuildingType.MagmaForge:
                Add(Kind.Glow, st, In(st, 0.44f, 0.4f), Heat, 1.2f, 0.9f, true);
                Add(Kind.Ember, st, In(st, 0.44f, 0.45f), new Color(1f, 0.6f, 0.2f), 0.25f, 0.1f, false);
                Add(Kind.Smoke, st, In(st, 0.22f, 0.95f), DarkSmoke, 0.6f, 0.6f, false);
                Add(Kind.Smoke, st, In(st, 0.66f, 0.97f), DarkSmoke, 0.6f, 0.6f, false, 0.5f);
                break;

            case SurfaceBuildingType.ResonanceSpire:
                Add(Kind.Ring, st, In(st, 0.5f, 0.6f), glow, 1.4f, 1.2f, true);
                Add(Kind.Twinkle, st, In(st, 0.5f, 0.6f), new Color(1f, 0.9f, 0.6f), 0.5f, 0.1f, false);
                break;

            case SurfaceBuildingType.DeepArchive:
                Add(Kind.Glow, st, In(st, 0.5f, 0.45f), glow, 4f, 1.2f, true);
                Add(Kind.Frost, st, st.centre, new Color(0.9f, 0.95f, 1f, 0.9f), 0.8f, 0.1f, false);
                Add(Kind.Blink, st, In(st, 0.12f, 0.85f), lamp, 2.2f, 0.15f, false);
                break;

            case SurfaceBuildingType.CryoVault:
                for (int i = 0; i < n && i < 6; i++)
                    Add(Kind.Glow, st, new Vector2(cells[i].x + 0.5f, cells[i].y + 0.4f), lamp, 3.5f, 0.35f, i == 0, i * 0.23f);
                Add(Kind.Frost, st, st.centre, new Color(0.9f, 0.95f, 1f, 0.9f), 0.9f / Mathf.Sqrt(Mathf.Max(1, n)), 0.1f, false);
                break;

            case SurfaceBuildingType.SunGrove:
                Add(Kind.Pollen, st, st.centre, new Color(1f, 0.92f, 0.5f, 0.9f), 0.9f / Mathf.Sqrt(Mathf.Max(1, n)), 0.09f, true);
                Add(Kind.Twinkle, st, st.centre, new Color(0.8f, 1f, 0.6f, 0.8f), 0.8f, 0.1f, false);
                break;

            case SurfaceBuildingType.MotherTree:
                Add(Kind.Glow, st, In(st, 0.5f, 0.6f), glow, 3.5f, 1.5f, true);
                Add(Kind.Pollen, st, In(st, 0.5f, 0.65f), new Color(1f, 0.92f, 0.5f, 0.9f), 0.35f, 0.1f, false);
                Add(Kind.Twinkle, st, In(st, 0.5f, 0.3f), lamp, 0.7f, 0.1f, false);
                break;
        }

        // The owner's species, in the air round its buildings.
        if (n >= 1 && sp != 0)
        {
            Kind amb = sp == 1 ? Kind.Bubble : sp == 2 ? Kind.Ember : sp == 3 ? Kind.Frost : Kind.Pollen;
            Color ac = sp == 1 ? new Color(0.8f, 1f, 1f, 0.7f) : sp == 2 ? new Color(1f, 0.55f, 0.2f, 1f)
                     : sp == 3 ? new Color(0.9f, 0.95f, 1f, 0.9f) : new Color(1f, 0.92f, 0.5f, 0.85f);
            Add(amb, st, st.centre, ac, 3.2f / Mathf.Sqrt(Mathf.Max(1, n)), 0.09f, false);
        }

        // A building that wants power and is not getting it says so.
        var info = SurfaceBuildingDatabase.Get(t);
        if (info != null && info.powerDraw > 0f) Add(Kind.Warn, st, new Vector2(st.min.x + 0.3f, st.max.y - 0.3f), new Color(1f, 0.2f, 0.15f), 1.1f, 0.3f, true);
    }

    static void Extra(Fx e, float v) { if (e != null) e.extra = v; }

    /// The support aura: a ring growing from the footprint out to the real edge of its area.
    void AddAura(Status st, SurfaceBuildingType t)
    {
        var fam = SupportBuildings.OfSupport(t);
        if (fam == null) return;
        int tier = SupportBuildings.ReachTier(cur);
        var e = Add(Kind.Aura, st, st.centre, Color.Lerp(SupportBuildings.Tint(fam), Color.white, 0.3f), 4.5f, 1f, false);
        if (e == null) return;
        float half = Mathf.Max(st.max.x - st.min.x, st.max.y - st.min.y) * 0.5f;
        e.b = new Vector2(half, half + SupportBuildings.Radius(tier) + 0.5f);   // from the footprint's edge to the area's
    }

    /// Packets from a Logistics Hub to the nearest buildings round it, out and back.
    void AddPackets(Status st, List<PlacedBuilding> all, Color c)
    {
        const int MaxLinks = 5;
        const float Reach = 6f;
        var best = new PlacedBuilding[MaxLinks];
        var bestD = new float[MaxLinks];
        var bestAt = new Vector2[MaxLinks];
        for (int i = 0; i < MaxLinks; i++) bestD[i] = float.MaxValue;
        foreach (var p in all)
        {
            if (p == null || p == st.p || CityFreight.IsRoad(p.Type)) continue;
            var cells = SurfaceBuildingDatabase.Footprint(p);
            if (cells == null || cells.Count == 0) continue;
            var at = new Vector2(cells[0].x + 0.5f, cells[0].y + 0.5f);
            float d = Vector2.Distance(at, st.centre);
            if (d > Reach) continue;
            for (int i = 0; i < MaxLinks; i++)
                if (d < bestD[i])
                {
                    for (int j = MaxLinks - 1; j > i; j--) { bestD[j] = bestD[j - 1]; best[j] = best[j - 1]; bestAt[j] = bestAt[j - 1]; }
                    bestD[i] = d; best[i] = p; bestAt[i] = at;
                    break;
                }
        }
        for (int i = 0; i < MaxLinks; i++)
        {
            if (best[i] == null) continue;
            var e = Add(Kind.Shuttle, st, st.centre, c, Mathf.Max(1.5f, bestD[i] * 0.7f), 0.13f, i == 0, i * 0.21f);
            if (e != null) e.b = bestAt[i];
        }
    }

    void AddRoadCars(int sp)
    {
        if (roadCells.Count < 3) return;
        int cars = Mathf.Min(16, roadCells.Count / 8 + 1);
        var st = new Status { species = sp, phase = 0.5f };
        statuses.Add(st);
        int k = 0, stride = Mathf.Max(1, roadCells.Count / cars);
        int idx = 0;
        foreach (var c in roadCells)
        {
            if (idx++ % stride != 0) continue;
            if (k++ >= cars) break;
            var e = Add(Kind.Car, st, new Vector2(c.x + 0.5f, c.y + 0.5f), k % 3 == 0 ? Beacon : BuildingArt.LampColor(sp), 1f, 0.12f, false, k * 0.17f);
            if (e == null) break;
            e.cell = c; e.next = c; e.prog = 1f;
        }
    }

    void AddConstruction(Status st)
    {
        if (ConstructionAnim.Handles) return;   // per-category, per-race sites are ConstructionAnim's now
        var e = Add(Kind.Crane, st, new Vector2(st.max.x - 0.2f, st.max.y + 0.1f), new Color(1f, 0.82f, 0.25f), 5f, 0.06f, true);
        if (e != null) e.b = new Vector2(-Mathf.Min(1.6f, (st.max.x - st.min.x) * 0.8f + 0.3f), 0f);
        Add(Kind.Weld, st, st.centre, Spark, 0.35f, 0.14f, false);
    }

    // ---- Status: tempo from what the building is doing -----------------------------------------------

    void RefreshStatus()
    {
        if (cur == null) return;
        bool busy = Industry.Busy(cur);
        foreach (var st in statuses)
        {
            float spMul = st.species == 3 ? 0.7f : st.species == 4 ? 0.8f : st.species == 1 ? 0.85f : 1f;
            if (st.job != null)
            {
                st.tempo = st.job.paused ? 0f : spMul;
                st.dim = st.job.paused ? 0.5f : 1f;
                st.unpowered = false; st.damaged = false;
                continue;
            }
            var p = st.p;
            if (p == null) { st.tempo = spMul; continue; }   // the road network
            var info = p.Info;
            float health = Mathf.Clamp01(p.health);
            float tempo;
            st.unpowered = false;
            if (info != null && info.energyPerSec > 0f)
                tempo = Mathf.Lerp(0.4f, 1.3f, Mathf.Clamp01(p.efficiency));
            else if (info != null && info.powerDraw > 0f)
            {
                float served = PowerGrid.ServedOf(cur, p);
                tempo = Mathf.Lerp(0.2f, 1.15f, Mathf.Clamp01(served));
                st.unpowered = served < 0.999f;
            }
            else tempo = 0.7f + 0.4f * Mathf.Clamp01(p.efficiency);
            if (p.Type == SurfaceBuildingType.Factory && !busy) tempo *= 0.35f;
            st.tempo = tempo * (0.5f + 0.5f * health) * spMul;
            st.dim = st.unpowered ? 0.45f : 1f;
            st.damaged = health < 0.6f;
        }
    }

    // ---- Per frame -------------------------------------------------------------------------------------

    void Tick(float dt, float now, float px, bool far)
    {
        float rate = far ? 0.5f : 1f;
        for (int i = 0; i < fx.Count; i++)
        {
            var e = fx[i];
            var st = e.st;
            if (far && !e.primary) { if (e.img != null && e.img.enabled) e.img.enabled = false; continue; }

            if (e.kind == Kind.Warn)
            {
                bool on = st.unpowered && Mathf.Repeat(now + e.phase, e.period) < e.period * 0.5f;
                Place(e.img, e.at, e.size * px, e.color, on ? 1f : 0f);
                continue;
            }

            // Stutter: an unpowered building freezes for a beat every few seconds.
            float tempo = st.tempo;
            if (st.unpowered && Mathf.Repeat(now * 0.33f + st.phase, 1f) < 0.16f) tempo = 0f;
            float sdt = dt * tempo;
            e.clock += sdt;
            float dim = st.dim;
            bool organic = st.species == 1 || st.species == 3 || st.species == 4;

            switch (e.kind)
            {
                // ---- particle emitters ----
                case Kind.Smoke: case Kind.Steam: case Kind.Dust:
                    if (Due(e, sdt * rate, 0.8f, 1.2f))
                        Emit(e.at + new Vector2(Random.Range(-0.08f, 0.08f), 0f),
                             new Vector2(Random.Range(0.04f, 0.16f), Random.Range(0.4f, 0.65f) * (e.kind == Kind.Dust ? 0.4f : 1f)),
                             2.1f, e.size * 0.35f, e.size, Fade(e.color, dim), 0f);
                    break;
                case Kind.Spark:
                    if (Due(e, sdt * rate, 0.5f, 1.5f))
                    {
                        var at = e.at + new Vector2(Random.Range(-0.25f, 0.25f), Random.Range(-0.15f, 0.15f));
                        for (int k = 0; k < 3; k++)
                            Emit(at, new Vector2(Random.Range(-0.6f, 0.6f), Random.Range(0.3f, 1f)), 0.4f, e.size, e.size * 0.4f, Fade(e.color, dim), -2.2f);
                    }
                    break;
                case Kind.Ember:
                    if (Due(e, sdt * rate, 0.6f, 1.4f))
                        Emit(InBox(st, e) , new Vector2(Random.Range(-0.1f, 0.1f), Random.Range(0.25f, 0.5f)), 1.4f, e.size, e.size * 0.3f, Fade(e.color, dim), 0f);
                    break;
                case Kind.Bubble:
                    if (Due(e, sdt * rate, 0.6f, 1.4f))
                        Emit(InBox(st, e), new Vector2(Random.Range(-0.05f, 0.05f), Random.Range(0.2f, 0.35f)), 1.8f, e.size * 0.6f, e.size * 1.3f, Fade(e.color, dim), 0f);
                    break;
                case Kind.Pollen:
                    if (Due(e, sdt * rate, 0.6f, 1.4f))
                        Emit(InBox(st, e), new Vector2(Random.Range(-0.15f, 0.15f), Random.Range(0.06f, 0.18f)), 2.6f, e.size, e.size * 0.8f, Fade(e.color, dim), 0f);
                    break;
                case Kind.Frost: case Kind.Twinkle:
                    if (Due(e, sdt * rate, 0.5f, 1.6f))
                        Emit(InBox(st, e), Vector2.zero, 0.9f, e.size, e.size, Fade(e.color, dim), 0f);
                    break;
                case Kind.Flow:
                    if (Due(e, sdt * rate, 0.6f, 1.4f))
                    {
                        var at = new Vector2(st.min.x + 0.1f, Random.Range(st.min.y + 0.2f, st.max.y - 0.2f));
                        Emit(at, new Vector2(Mathf.Max(0.6f, (st.max.x - st.min.x) / 1.6f), 0f), 1.6f, e.size, e.size, Fade(e.color, dim), 0f);
                    }
                    break;
                case Kind.Geyser:
                    // A burst: five quick puffs, then quiet until the next.
                    if (Due(e, sdt, 0.7f, 1.3f))
                        for (int k = 0; k < (far ? 2 : 5); k++)
                            Emit(e.at + new Vector2(Random.Range(-0.1f, 0.1f), k * 0.06f),
                                 new Vector2(Random.Range(-0.12f, 0.12f), Random.Range(0.9f, 1.5f)), 1.6f, e.size * 0.3f, e.size, Fade(e.color, dim), -0.5f);
                    break;
                case Kind.Weld:
                    if (st.job != null && !st.job.paused && Due(e, sdt * rate, 0.5f, 1.5f))
                    {
                        float line = Mathf.Lerp(st.min.y, st.max.y, st.job.Progress);
                        var at = new Vector2(Random.Range(st.min.x + 0.15f, st.max.x - 0.15f), line);
                        for (int k = 0; k < 3; k++)
                            Emit(at, new Vector2(Random.Range(-0.6f, 0.6f), Random.Range(0.3f, 0.9f)), 0.4f, e.size, e.size * 0.4f, e.color, -2.2f);
                    }
                    break;

                // ---- persistent images ----
                case Kind.Glow:
                {
                    float k = 0.5f + 0.5f * Mathf.Sin((e.clock / e.period + e.phase) * Mathf.PI * 2f);
                    Place(e.img, e.at, e.size * px * (0.8f + 0.35f * k), e.color, (0.25f + 0.6f * k) * dim);
                    break;
                }
                case Kind.Charge:
                {
                    float charge = st.p != null && st.p.Info != null && st.p.Info.powerStorage > 0f
                        ? Mathf.Clamp01(st.p.stored / (st.p.Info.powerStorage * st.p.LevelMult)) : 0.5f;
                    float k = 0.5f + 0.5f * Mathf.Sin((now / e.period + e.phase) * Mathf.PI * 2f);
                    Place(e.img, e.at, e.size * px, e.color, (0.15f + 0.75f * charge) * (0.7f + 0.3f * k));
                    break;
                }
                case Kind.Ring:
                {
                    float k = Mathf.Repeat(e.clock / e.period + e.phase, 1f);
                    Place(e.img, e.at, e.size * px * Mathf.Lerp(0.25f, 1f, k), e.color, (1f - k) * 0.85f * dim);
                    break;
                }
                case Kind.Aura:
                {
                    float k = Mathf.Repeat(e.clock / e.period + e.phase, 1f);
                    if (k > 0.55f) { Place(e.img, e.at, 0f, e.color, 0f); break; }
                    float u = k / 0.55f;
                    float r = Mathf.Lerp(e.b.x, e.b.y, u);
                    Place(e.img, e.at, r * 2f * px / 0.86f, e.color, Mathf.Sin(u * Mathf.PI) * 0.55f * dim);
                    break;
                }
                case Kind.Blink:
                {
                    float k = Mathf.Repeat(now / e.period + e.phase, 1f);
                    float a = organic ? 0.5f + 0.5f * Mathf.Sin(k * Mathf.PI * 2f)
                                      : (k < 0.18f ? 1f : Mathf.Max(0f, 0.25f - (k - 0.18f)));
                    if (st.unpowered) a *= 0.3f;
                    Place(e.img, e.at, e.size * px * (0.8f + 0.4f * a), e.color, a);
                    break;
                }
                case Kind.Spin:
                    Place(e.img, e.at, e.size * px, Fade(e.color, 1f), dim);
                    if (e.img != null) e.img.rectTransform.localRotation = Quaternion.Euler(0f, 0f, -(e.clock * e.extra + e.phase * 360f));
                    break;
                case Kind.Sweep:
                {
                    float ang = (e.clock / e.period + e.phase) * 360f;
                    var tip = e.at + (Vector2)(Quaternion.Euler(0f, 0f, ang) * Vector2.right) * e.size;
                    PlaceLine(e.img, e.at, tip, Mathf.Max(1f, px * 0.05f), e.color, 0.35f * dim);
                    break;
                }
                case Kind.Crane:
                {
                    // The jib swings ±35° round the mast; a construction crane holds still while paused.
                    float swing = Mathf.Sin((e.clock / e.period + e.phase) * Mathf.PI * 2f) * 35f;
                    float len = Mathf.Abs(e.b.x);
                    float baseAng = e.b.x < 0f ? 180f : 0f;
                    var tip = e.at + (Vector2)(Quaternion.Euler(0f, 0f, baseAng + swing) * Vector2.right) * len;
                    PlaceLine(e.img, e.at, tip, Mathf.Max(1.5f, px * e.size), e.color, 0.95f * dim);
                    break;
                }
                case Kind.Orbit:
                {
                    float ang = (e.clock / e.period + e.phase) * Mathf.PI * 2f;
                    var at = e.at + new Vector2(Mathf.Cos(ang) * e.b.x, Mathf.Sin(ang) * e.b.y);
                    Place(e.img, at, e.size * px, e.color, dim);
                    // A sprinkler head throws droplets outward as it turns.
                    if (e.extra > 0f && !far && Due(e, sdt, 0.15f, 0.25f))
                        Emit(at, new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)) * 0.7f, 0.5f, 0.08f, 0.05f, Fade(e.color, dim), -1.5f);
                    break;
                }
                case Kind.Bob:
                {
                    float k = Mathf.Abs(Mathf.Sin((e.clock / e.period + e.phase) * Mathf.PI));
                    Place(e.img, e.at + new Vector2(0f, -0.12f * k), e.size * px, e.color, dim);
                    break;
                }
                case Kind.Shuttle:
                {
                    // Out, pause, back, pause.
                    float k = Mathf.Repeat(e.clock / e.period + e.phase, 1f);
                    float u = k < 0.4f ? Smooth(k / 0.4f) : k < 0.5f ? 1f : k < 0.9f ? 1f - Smooth((k - 0.5f) / 0.4f) : 0f;
                    Place(e.img, Vector2.Lerp(e.at, e.b, u), e.size * px, e.color, dim);
                    break;
                }
                case Kind.Glint:
                {
                    float k = Mathf.Repeat(e.clock / e.period + e.phase, 1f);
                    bool on = k < 0.18f;
                    var at = Vector2.Lerp(st.min + new Vector2(0.2f, 0.2f), st.max - new Vector2(0.2f, 0.2f), k / 0.18f);
                    Place(e.img, at, e.size * px, e.color, on ? Mathf.Sin(k / 0.18f * Mathf.PI) * dim : 0f);
                    break;
                }
                case Kind.Streak:
                {
                    // A launch: a bright dot climbing off the pad with a smoke trail, then quiet.
                    float k = Mathf.Repeat(e.clock / e.period + e.phase, 1f);
                    if (k < 0.12f)
                    {
                        float u = k / 0.12f;
                        var at = e.at + new Vector2(u * 0.4f, u * u * 3.5f);
                        Place(e.img, at, e.size * px, e.color, 1f - u * 0.6f);
                        if (!far && Due(e, dt, 0.06f, 0.1f)) Emit(at, new Vector2(0f, -0.2f), 1.2f, 0.12f, 0.35f, Steam, 0f);
                    }
                    else Place(e.img, e.at, 0f, e.color, 0f);
                    break;
                }
                case Kind.Car:
                    TickCar(e, dt * st.tempo, px);
                    break;
            }
        }

        // Damaged buildings smoke dark and spark, whatever they are.
        for (int i = 0; i < statuses.Count; i++)
        {
            var st = statuses[i];
            if (!st.damaged || far) continue;
            st.dmgTimer -= dt;
            if (st.dmgTimer > 0f) continue;
            st.dmgTimer = Random.Range(0.4f, 0.9f);
            Emit(st.top, new Vector2(Random.Range(0.02f, 0.12f), Random.Range(0.3f, 0.5f)), 2f, 0.2f, 0.6f, DarkSmoke, 0f);
            if (Random.value < 0.3f) Emit(st.centre, new Vector2(Random.Range(-0.5f, 0.5f), 0.6f), 0.3f, 0.12f, 0.05f, Spark, -2f);
        }

        // Particles: drift, grow, fade.
        for (int i = partCount - 1; i >= 0; i--)
        {
            parts[i].age += dt;
            if (parts[i].age >= parts[i].life || parts[i].img == null) { Kill(i); continue; }
            float k = parts[i].age / parts[i].life;
            parts[i].vel.y += parts[i].grav * dt;
            parts[i].at += parts[i].vel * dt;
            Place(parts[i].img, parts[i].at, Mathf.Lerp(parts[i].size0, parts[i].size1, k) * px, parts[i].color, parts[i].color.a * (1f - k));
        }
    }

    static float Smooth(float u) => u * u * (3f - 2f * u);
    static Color Fade(Color c, float dim) => new Color(c.r, c.g, c.b, c.a * dim);

    static Vector2 InBox(Status st, Fx e)
        => new Vector2(Random.Range(st.min.x + 0.15f, st.max.x - 0.15f), Random.Range(st.min.y + 0.15f, st.max.y - 0.15f));

    /// Count an emitter's timer down by the scaled time; true when it fires (and re-arms, jittered).
    static bool Due(Fx e, float sdt, float lo, float hi)
    {
        e.timer -= sdt;
        if (e.timer > 0f) return false;
        e.timer = e.period * Random.Range(lo, hi);
        return true;
    }

    void TickCar(Fx e, float sdt, float px)
    {
        e.prog += sdt * 1.4f;
        if (e.prog >= 1f)
        {
            e.prog = 0f;
            var from = e.cell;
            e.cell = e.next;
            int n = 0;
            int w = W, h = H;
            bool cube = SphereGrid.IsCube(w, h);
            for (int k = 0; k < 4; k++)
            {
                Vector2Int wrapped;
                if (cube)
                {
                    // Cube-sphere: the true neighbour, across a face seam (the car jumps there below).
                    if (!SphereGrid.Step(w, h, e.cell.x, e.cell.y, k, out int sx, out int sy)) continue;
                    wrapped = new Vector2Int(sx, sy);
                }
                else
                {
                    var c = new Vector2Int(e.cell.x + (k == 0 ? 1 : k == 1 ? -1 : 0), e.cell.y + (k == 2 ? 1 : k == 3 ? -1 : 0));
                    wrapped = new Vector2Int(((c.x % w) + w) % w, c.y);
                }
                if (!roadCells.Contains(wrapped) || wrapped == from) continue;
                roadScratch[n++] = wrapped;
            }
            e.next = n > 0 ? roadScratch[Random.Range(0, n)] : from;   // a dead end turns round
        }
        var a = new Vector2(e.cell.x + 0.5f, e.cell.y + 0.5f);
        var b = new Vector2(e.next.x + 0.5f, e.next.y + 0.5f);
        // Across the date line or a cube face seam the step is followed on the ball and mapped back onto
        // the picture (SurfaceGridUI.PointAlong): the car drives off one edge and on at the other, rather
        // than streaking over the map. A step the map shows whole is the plain lerp, as before.
        Place(e.img, SurfaceGridUI.PointAlong(W, H, a, b, e.prog), e.size * px, e.color, 1f);
    }

    // ---- Particles (a fixed pool) -----------------------------------------------------------------------

    void Emit(Vector2 at, Vector2 vel, float life, float s0, float s1, Color c, float grav)
    {
        if (partCount >= MaxParticles) return;
        int i = partCount++;
        if (parts[i].img == null) parts[i].img = NewImage(Dot());
        parts[i].at = at; parts[i].vel = vel; parts[i].age = 0f; parts[i].life = life;
        parts[i].size0 = s0; parts[i].size1 = s1; parts[i].color = c; parts[i].grav = grav;
        parts[i].img.color = c;
    }

    void Kill(int i)
    {
        if (parts[i].img != null) parts[i].img.enabled = false;
        int last = partCount - 1;
        if (i != last) { var tmp = parts[i]; parts[i] = parts[last]; parts[last] = tmp; }
        partCount--;
    }

    void Place(RawImage img, Vector2 gridAt, float sizePx, Color c, float alpha)
    {
        if (img == null) return;
        bool on = alpha > 0.01f && sizePx > 0.1f;
        if (img.enabled != on) img.enabled = on;
        if (!on) return;
        var rt = img.rectTransform;
        rt.anchoredPosition = Local(gridAt.x, gridAt.y);
        rt.sizeDelta = new Vector2(sizePx, sizePx);
        rt.localRotation = img.texture == texBlades ? rt.localRotation : Quaternion.identity;
        img.color = new Color(c.r, c.g, c.b, alpha);
    }

    void PlaceLine(RawImage img, Vector2 a, Vector2 b, float thickPx, Color c, float alpha)
    {
        if (img == null) return;
        bool on = alpha > 0.01f;
        if (img.enabled != on) img.enabled = on;
        if (!on) return;
        var la = Local(a.x, a.y); var lb = Local(b.x, b.y);
        var d = lb - la;
        var rt = img.rectTransform;
        rt.anchoredPosition = la;
        rt.sizeDelta = new Vector2(d.magnitude, thickPx);
        rt.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg);
        img.color = new Color(c.r, c.g, c.b, alpha);
    }

    // ---- Across the seam: the same twin pass as SurfaceFx's, for this layer --------------------------

    readonly List<RawImage> twins = new List<RawImage>();

    void TickSeam(bool show)
    {
        bool on = show && host != null && host.Wraps != null && host.Wraps();
        if (seamLayer == null)
        {
            if (!on) return;
            seamLayer = UIFactory.NewUI(root, "BuildingAnimSeam").GetComponent<RectTransform>();
            UIFactory.Stretch(seamLayer);
            seamLayer.SetSiblingIndex(layer.GetSiblingIndex() + 1);
        }
        if (seamLayer.gameObject.activeSelf != on) seamLayer.gameObject.SetActive(on);
        int used = 0;
        if (on)
        {
            int side = host.WrapSide != null ? host.WrapSide() : 0;
            float mapW = root.rect.width;
            for (int i = 0; i < layer.childCount; i++)
            {
                var src = layer.GetChild(i).GetComponent<RawImage>();
                if (src == null || !src.enabled) continue;
                var srt = src.rectTransform;
                float dx = side != 0 ? side * mapW : (srt.anchoredPosition.x < 0f ? mapW : -mapW);
                while (twins.Count <= used)
                {
                    var t = UIFactory.NewUI(seamLayer, "twin").AddComponent<RawImage>();
                    t.raycastTarget = false;
                    t.rectTransform.anchorMin = t.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
                    twins.Add(t);
                }
                var tw = twins[used++];
                if (tw == null) continue;
                if (!tw.enabled) tw.enabled = true;
                var trt = tw.rectTransform;
                trt.pivot = srt.pivot;
                trt.sizeDelta = srt.sizeDelta;
                trt.localRotation = srt.localRotation;
                trt.anchoredPosition = srt.anchoredPosition + new Vector2(dx, 0f);
                tw.texture = src.texture;
                tw.color = src.color;
            }
        }
        for (int i = used; i < twins.Count; i++)
            if (twins[i] != null && twins[i].enabled) twins[i].enabled = false;
    }
}
