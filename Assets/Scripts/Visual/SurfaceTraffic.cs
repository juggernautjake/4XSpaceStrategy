using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// ============================================================================================
// SURFACE TRAFFIC — the hustle and bustle of an inhabited world (2026-12-10)
//
// Little haulers, lifters, shuttles and construction crawlers moving about the world shown in the Planet
// View. Every trip has a reason taken from the game state (Systems/SurfaceTrafficRoutes.cs: ore from the
// mines to the refinery, harvests to the cities, commuters, shuttles to orbit, repair crews to quake
// damage, and a CONSTRUCTION CONVOY for every queued build). Hover a craft and it says what it is doing:
// "Ore: Mine → Refinery", "Construction crew → Fusion Reactor (building 45%)".
//
// HOW IT FLIES
//   VTOL craft (lifters, shuttles) take off straight up and land straight down: dust and thruster puffs
//   blown out across the pad, a ring of downwash, landing lights on the nose and a light spot on the
//   ground. They cruise at a height per craft (the shadow separates down-right and the craft grows with
//   altitude), bank into turns (the hull narrows, the shadow with it) and leave their race's trail.
//   Ground craft follow the roads (keeping right), kick up dust off-road, and run headlights at night.
//   Orbital shuttles climb out of view (growing, fading, with a contrail) or drop in from orbit.
//   CONSTRUCTION: when a build is queued, a convoy rolls / flies out from the storage point the materials
//   come from (MaterialDelivery's rule), timed to arrive when the haul is done (job.deliveryLeft), parks
//   round the site with amber beacons and sparks while the job runs, a lifter hovering over it lowering
//   a truss on a cable; when the job finishes or is cancelled, the convoy drives home. Per-tile
//   construction drawing is ConstructionFx's / BuildingAnimator's; this only brings the crew.
//   REAL FREIGHT (2026-12-14, CityFreight): every shipment between this world's cities gets a hauler that
//   sits on the shipment's REAL route at its REAL progress (loading at the source, then driving; it fades
//   out when the cargo is delivered). Hover: "Freight: 120 metal, 40 energy · Town → Fusion Reactor, by
//   road, 2 days left". Up to 2 x MaxConvoys at once; everything else stays cosmetic.
//   Night: lights come up where the world's night side is (a terminator from the spin and the calendar;
//   tidally locked worlds have a fixed night side; a day shorter than 2.5 days reads as constant dusk,
//   because a terminator sweeping the map every second would only strobe).
//
// RACE LOOKS (SurfaceTrafficArt): Terran boxy haulers and VTOL shuttles with aviation lamps; Aquarii
// hover-skimmers leaving water wakes; Pyrothian armoured crawlers with ember exhaust; Cryithn crystal
// gliders shedding frost glints; Sylvan seed-pods and leaf-wings shedding leaves. A rival's world shows
// its owner's race (BuildingArt.SpeciesOf).
//
// PERFORMANCE
//   Only the world in the Planet View is simulated. ONE MaskableGraphic draws everything (one mesh, one
//   atlas texture = one batch): no GameObject per craft or particle. Fixed pools (vehicles, particles,
//   per-vehicle path buffers), no per-frame allocation. The route table is rebuilt only when the world's
//   buildings / jobs / roads change. Budgets come from the "Surface traffic: High / Medium / Low / Off"
//   setting (Settings → SHIPS, beside Combat effects):  craft 140 / 80 / 36 / 0, particles 420 / 240 / 100,
//   construction convoys 10 / 6 / 3 (in queue order; road jobs get none — ConstructionFx paves them).
//   Below 5 px per tile nothing is drawn; below 9 px no particles.
//   CLOCK: the traffic clock is unscaled time × √(game speed): it stops dead when the game pauses, and at
//   5× runs 2.2× so take-offs stay readable. Construction convoys read the real haul (game days) and
//   convert, so they still arrive exactly when the materials do.
// ============================================================================================
public enum SurfaceTrafficLevel { Off = 0, Low = 1, Medium = 2, High = 3 }

public static class SurfaceTrafficSettings
{
    const string Key = "Graphics.SurfaceTraffic";
    static int q = -1;

    public static SurfaceTrafficLevel Level
    {
        get
        {
            if (q < 0)
            {
                try { q = Mathf.Clamp(PlayerPrefs.GetInt(Key, (int)SurfaceTrafficLevel.High), 0, 3); }
                catch { q = (int)SurfaceTrafficLevel.High; }
            }
            return (SurfaceTrafficLevel)q;
        }
    }

    public static void Set(SurfaceTrafficLevel v)
    {
        q = Mathf.Clamp((int)v, 0, 3);
        try { PlayerPrefs.SetInt(Key, q); PlayerPrefs.Save(); } catch { }
    }

    /// High → Medium → Low → Off → High (the Settings button).
    public static void Cycle() => Set(Level == SurfaceTrafficLevel.High ? SurfaceTrafficLevel.Medium
                                   : Level == SurfaceTrafficLevel.Medium ? SurfaceTrafficLevel.Low
                                   : Level == SurfaceTrafficLevel.Low ? SurfaceTrafficLevel.Off : SurfaceTrafficLevel.High);

    public static string Label => "Surface traffic: " + Level;

    static int Pick(int off, int low, int mid, int high) { int k = (int)Level; return k == 3 ? high : k == 2 ? mid : k == 1 ? low : off; }
    public static int MaxVehicles => Pick(0, 36, 80, 140);
    public static int MaxParticles => Pick(0, 100, 240, 420);
    /// Construction convoys out at once (the jobs nearest the top of the queue get them).
    public static int MaxConvoys => Pick(0, 3, 6, 10);
}

/// The one mesh the traffic is drawn into.
public class SurfaceTrafficGraphic : MaskableGraphic
{
    public SurfaceTraffic owner;
    public override Texture mainTexture => SurfaceTrafficArt.Atlas;

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        if (owner != null) owner.Emit(vh);
    }
}

public class SurfaceTraffic : MonoBehaviour
{
    SurfaceFx host;
    RectTransform root, layer;
    SurfaceTrafficGraphic gfx;
    RectTransform tipRT; TMP_Text tipText;
    Canvas canvas;

    public static SurfaceTraffic Attach(SurfaceFx fx)
    {
        var t = fx.gameObject.AddComponent<SurfaceTraffic>();
        t.host = fx;
        t.root = fx.GetComponent<RectTransform>();
        var go = UIFactory.NewUI(t.root, "SurfaceTraffic");
        t.layer = go.GetComponent<RectTransform>();
        UIFactory.Stretch(t.layer);
        if (go.GetComponent<CanvasRenderer>() == null) go.AddComponent<CanvasRenderer>();   // every Graphic needs one
        t.gfx = go.AddComponent<SurfaceTrafficGraphic>();
        t.gfx.owner = t;
        t.gfx.raycastTarget = false;
        t.gfx.color = Color.white;

        // The hover line: a dark tag with one line of text, above the craft it describes.
        var tip = UIFactory.NewUI(t.layer, "TrafficTip");
        t.tipRT = tip.GetComponent<RectTransform>();
        t.tipRT.anchorMin = t.tipRT.anchorMax = new Vector2(0.5f, 0.5f);
        t.tipRT.pivot = new Vector2(0.5f, 0f);
        var bg = tip.AddComponent<Image>();
        bg.color = new Color(0.03f, 0.05f, 0.08f, 0.86f); bg.raycastTarget = false;
        t.tipText = UIFactory.Text(tip.transform, "", 12, new Color(0.92f, 0.95f, 1f), TextAlignmentOptions.Center);
        UIFactory.Stretch(t.tipText.rectTransform, 6, 6, 2, 2);
        t.tipText.textWrappingMode = TextWrappingModes.NoWrap;
        tip.SetActive(false);
        return t;
    }

    // ---- Geometry -----------------------------------------------------------------------------------

    CelestialBody cur;
    int W = 1, H = 1;
    float mapW, mapH, tilePx;

    // Every part of one craft (body, shadow, lights, cargo) is shifted by the SAME whole number of map
    // widths, so a craft on the seam never has its lights wrap to the far side without it.
    float shift;
    Vector2 Local(float gx, float gy)
        => new Vector2(((gx + shift) / W - 0.5f) * mapW, (gy / H - 0.5f) * mapH);
    void ShiftFor(float gx) { shift = cube ? 0f : Mathf.Repeat(gx, W) - gx; }

    // ---- Cube-sphere worlds (2026-12-18, docs/cube-sphere-plan.md) --------------------------------
    // The Planet View shows a cube world's grid as its 3 x 2 face atlas, unwrapped: no east-west wrap,
    // and a route that crosses a face SEAM jumps from one atlas square to another. A path segment that
    // does that is a SEAM JUMP: it is measured by its real length on the ball (so the trip takes as long
    // as it should) and a craft on it is drawn at one end or the other, never slid across the map.
    bool cube;

    /// Map x difference: the short way round on lat/long, plain on a cube (the atlas does not wrap).
    float Dx(float dx) => cube ? dx : SurfaceTrafficRoutes.WrapDx(dx, W);

    int FaceAt(Vector2 g)
    {
        int x = Mathf.Clamp(Mathf.FloorToInt(g.x), 0, W - 1), y = Mathf.Clamp(Mathf.FloorToInt(g.y), 0, H - 1);
        return SphereGrid.FaceOf(W, x, y, out _, out _);
    }

    /// Does the straight map segment a -> b leave the ball (cross between atlas squares that do not
    /// touch there)? Faces 0|1 and 1|2 sit side by side in the atlas as they do on the ball.
    bool SeamJump(Vector2 a, Vector2 b)
    {
        if (!cube) return false;
        int fa = FaceAt(a), fb = FaceAt(b);
        if (fa == fb) return false;
        return !(fa < 3 && fb < 3 && Mathf.Abs(fa - fb) == 1);
    }

    /// Body-local direction of a map point, taken in its own face's frame.
    Vector3 MapDir(Vector2 g)
    {
        int x = Mathf.Clamp(Mathf.FloorToInt(g.x), 0, W - 1), y = Mathf.Clamp(Mathf.FloorToInt(g.y), 0, H - 1);
        return SphereGrid.PointDir(W, H, g.x, g.y, x, y);
    }

    /// A segment's length in cells: straight on the map, or along the ball for a seam jump.
    float SegLen(Vector2 a, Vector2 b)
        => SeamJump(a, b) ? Vector3.Angle(MapDir(a), MapDir(b)) * Mathf.Deg2Rad * SphereGrid.CellsPerRadian(W, H) : (b - a).magnitude;

    /// Where a craft is drawn: its path position plus the keep-right offset on a road.
    Vector2 DrawPos(Veh v) => v.side == 0f ? v.pos : v.pos + new Vector2(Mathf.Cos(v.heading), -Mathf.Sin(v.heading)) * v.side;

    // ---- A tiny deterministic RNG (never touch UnityEngine.Random: generation shares it) ------------
    uint rng = 2463534242u;
    float Rand() { rng ^= rng << 13; rng ^= rng >> 17; rng ^= rng << 5; return (rng & 0xFFFFFF) / 16777216f; }
    float Rand(float a, float b) => a + (b - a) * Rand();

    // ---- Vehicles -----------------------------------------------------------------------------------

    enum Phase : byte { Wait, Emerge, Takeoff, Cruise, Land, Dwell, Submerge, Climb, Descend, Work, Hover }

    sealed class Veh
    {
        public int id;
        public bool alive;
        public TripKind kind;
        public TrafficCraft craft;
        public TrafficLane lane;
        public Convoy convoy;
        public string label;
        public Color cargo;
        public bool loaded, roundTrip, ground, onRoad, skims, back, small, orbitOut;
        public Phase phase;
        public float timer, dur;
        public float s, len, speed, baseSpeed;
        public int count, seg;
        public Vector2 pos, park, drift;
        public float heading, bank, alt, cruise, fade, size;
        public float puffT, trailT, blink;
        public float side;                // keep-right offset on a road, eased in and out
        public int legs;                  // legs flown (a round trip is two)
        public CityFreight.Shipment ship; // 2026-12-14: a real shipment this hauler stands for (StepShip)
        public bool shipDone;             // its shipment has arrived: fading out
    }

    sealed class Convoy
    {
        public SurfaceBuildJob job;
        public string name, fromName;
        public Vector2 site, min, max;
        public bool done, airdrop;
        public float haul0 = -1f;
        public readonly List<Veh> crew = new List<Veh>(4);
    }

    const int MaxV = 160, MaxPts = SurfaceTrafficRoutes.MaxPathPoints;
    readonly Veh[] veh = new Veh[MaxV];
    readonly Vector2[] vpath = new Vector2[MaxV * MaxPts];
    readonly float[] vcum = new float[MaxV * MaxPts];
    int alive, freightAlive;
    readonly List<Convoy> convoys = new List<Convoy>();

    struct Particle
    {
        public Vector2 pos, vel;
        public float age, life, s0, s1, rot, spin, a0;
        public Color col;
        public byte cell;
        public bool air;
    }
    const int MaxParts = 420;
    readonly Particle[] parts = new Particle[MaxParts];
    int partCount;

    TrafficPlan plan;
    long sig;
    float nextSig, nextConvoySync, nextTip;
    bool dirty = true;
    float clock;                  // traffic clock (seconds)
    int race;
    Color engine, lamp, glow;

    void Awake()
    {
        for (int i = 0; i < MaxV; i++) veh[i] = new Veh { id = i };
        SurfaceBuildQueue.OnChanged += MarkDirty;
    }

    void OnDestroy() { SurfaceBuildQueue.OnChanged -= MarkDirty; }
    void MarkDirty() { dirty = true; }

    // ---- The frame ----------------------------------------------------------------------------------

    static readonly PerfSection PerfLateUpdate = PerfProbe.Section("SurfaceTraffic.LateUpdate");   // PerfOverlay / Unity Profiler
    void LateUpdate()
    {
        using var perf = PerfLateUpdate.Measure();
        if (gfx == null) return;
        bool visible = host != null && (host.Visible == null || host.Visible());
        var b = host != null && host.Body != null ? host.Body() : null;
        bool on = visible && b != null && b.surface != null && SurfaceTrafficSettings.MaxVehicles > 0;
        if (!on)
        {
            if (gfx.enabled) { gfx.enabled = false; HideTip(); }
            if (b != cur) ClearAll();
            return;
        }

        // Stay on top of the other map layers (construction / building animators add theirs lazily).
        if (layer.GetSiblingIndex() != root.childCount - 1) layer.SetAsLastSibling();

        mapW = root.rect.width; mapH = root.rect.height;
        if (b != cur)
        {
            ClearAll();
            cur = b; W = b.surface.width; H = b.surface.height; cube = SphereGrid.IsCube(W, H);
            sig = 0; dirty = true; nextSig = 0f;
        }
        tilePx = mapW / Mathf.Max(1, W);

        float now = Time.unscaledTime;
        if (now >= nextSig || dirty)
        {
            nextSig = now + 0.5f;
            long s = SurfaceTrafficRoutes.Signature(cur);
            if (s != sig || plan == null)
            {
                bool first = plan == null;
                sig = s; dirty = false;
                Rebuild();
                if (first) Prewarm();
            }
            dirty = false;
        }

        float ts = Mathf.Max(0f, Time.timeScale);
        float tdt = Mathf.Min(0.05f, Time.unscaledDeltaTime) * Mathf.Sqrt(ts);
        clock += tdt;

        if (now >= nextConvoySync) { nextConvoySync = now + 0.25f; SyncConvoys(); SyncShipments(); }
        if (tdt > 0f)
        {
            Spawn(tdt);
            for (int i = 0; i < MaxV; i++) if (veh[i].alive) Step(veh[i], tdt, ts);
            StepParticles(tdt);
        }

        bool draw = tilePx >= 5f;
        if (gfx.enabled != draw) gfx.enabled = draw;
        if (draw) { TickHover(now); gfx.SetVerticesDirty(); }
        else HideTip();
    }

    void ClearAll()
    {
        for (int i = 0; i < MaxV; i++) veh[i].alive = false;
        alive = freightAlive = 0;
        partCount = 0;
        convoys.Clear();
        plan = null; cur = null; hovered = null;
    }

    void Rebuild()
    {
        plan = SurfaceTrafficRoutes.Build(cur);
        race = plan.race;
        engine = Hex(SurfaceTrafficArt.Palettes[race][6]);
        lamp = BuildingArt.LampColor(race); glow = BuildingArt.GlowColor(race);
        foreach (var l in plan.lanes) l.acc = Rand();
        nextConvoySync = 0f;
    }

    static Color Hex(string s) { Color c; return ColorUtility.TryParseHtmlString(s, out c) ? c : Color.white; }

    int Target => plan == null ? 0 : Mathf.Min(Mathf.RoundToInt(plan.density), SurfaceTrafficSettings.MaxVehicles - 8);

    // ---- Spawning (Little's law: rate = share of the target / trip time) ----------------------------

    float TripSeconds(TrafficLane l)
    {
        float sp = SurfaceTrafficRoutes.Speed(race, l.craft, l.onRoad);
        if (l.to < 0) return 5.5f;
        float legs = l.roundTrip ? 2f : 1f;
        float vertical = l.ground ? 0.9f : 2f;
        return legs * (l.length / sp + vertical) + 1f;
    }

    void Spawn(float tdt)
    {
        if (plan == null || plan.totalWeight <= 0f) return;
        int target = Target;
        if (target <= 0) return;
        for (int i = 0; i < plan.lanes.Count; i++)
        {
            var l = plan.lanes[i];
            l.acc += tdt * target * (l.weight / plan.totalWeight) / Mathf.Max(0.5f, TripSeconds(l));
            if (l.acc < 1f) continue;
            if (freightAlive >= target) { l.acc = 1f; continue; }
            l.acc -= 1f + Rand(-0.25f, 0.25f);
            Launch(l, false);
        }
    }

    void Prewarm()
    {
        if (plan == null || plan.totalWeight <= 0f) return;
        int target = Target;
        for (int n = 0; n < target; n++)
        {
            float pick = Rand() * plan.totalWeight;
            for (int i = 0; i < plan.lanes.Count; i++)
            {
                pick -= plan.lanes[i].weight;
                if (pick > 0f && i < plan.lanes.Count - 1) continue;
                Launch(plan.lanes[i], true);
                break;
            }
        }
    }

    Veh Alloc()
    {
        for (int i = 0; i < MaxV; i++)
            if (!veh[i].alive)
            {
                var v = veh[i];
                v.alive = true; v.convoy = null; v.lane = null; v.legs = 0; v.back = false; v.fade = 0f; v.bank = 0f;
                v.puffT = Rand() * 0.1f; v.trailT = Rand() * 0.1f; v.blink = Rand() * 10f; v.drift = Vector2.zero;
                v.small = false; v.orbitOut = false; v.alt = 0f; v.seg = 0; v.timer = 0f; v.side = 0f; v.label = null;
                v.ship = null; v.shipDone = false;
                alive++;
                return v;
            }
        return null;
    }

    void Free(Veh v)
    {
        if (!v.alive) return;
        v.alive = false; alive--;
        if (v.convoy == null) freightAlive--;
        if (hovered == v) hovered = null;
    }

    void Launch(TrafficLane l, bool midway)
    {
        if (alive >= Mathf.Min(MaxV, SurfaceTrafficSettings.MaxVehicles)) return;
        var v = Alloc();
        if (v == null) return;
        freightAlive++;
        v.lane = l; v.kind = l.kind; v.craft = l.craft; v.label = l.label; v.cargo = l.cargo;
        v.roundTrip = l.roundTrip; v.ground = l.ground; v.onRoad = l.onRoad;
        v.skims = SurfaceTrafficRoutes.Skims(race, l.craft);
        v.loaded = l.cargo.a > 0f;
        v.small = l.craft == TrafficCraft.Shuttle && (l.kind == TripKind.Commute || l.kind == TripKind.Data
                  || l.kind == TripKind.Civic || l.kind == TripKind.Service);
        v.cruise = SurfaceTrafficRoutes.CruiseAlt(race, l.craft) * (v.small ? 0.7f : 1f);
        v.baseSpeed = SurfaceTrafficRoutes.Speed(race, l.craft, l.onRoad) * Rand(0.85f, 1.15f) * (v.small ? 1.15f : 1f);
        v.speed = v.baseSpeed;
        v.size = Size(l.craft) * (v.small ? 0.8f : 1f);

        // Copy the lane's path into the vehicle's own buffer, so a route rebuild never moves it.
        int n = Mathf.Min(l.pathCount, MaxPts), b0 = v.id * MaxPts;
        for (int i = 0; i < n; i++) vpath[b0 + i] = plan.path[l.pathStart + i];
        v.count = n;
        // Commuters ride either way.
        if (l.kind == TripKind.Commute && Rand() < 0.5f) { Reverse(v); v.label = l.labelBack; }
        Measure(v);

        if (l.to < 0)
        {
            // Orbit: half the shuttles leave from the pad, half come down to it.
            // Anywhere on the port's footprint, so a busy port has several pads in use, not one stack.
            v.pos = new Vector2(Rand(l.padMin.x, l.padMax.x), Rand(l.padMin.y, l.padMax.y));
            v.park = v.pos; vpath[b0] = v.pos;
            float ang = Rand() * Mathf.PI * 2f;
            v.drift = new Vector2(Mathf.Sin(ang), Mathf.Cos(ang));
            v.heading = ang; v.cruise = 1f; v.size = Size(TrafficCraft.Shuttle);
            v.orbitOut = Rand() < 0.5f;
            if (v.orbitOut) Enter(v, midway ? Phase.Climb : Phase.Emerge, midway ? Rand(0f, 1.5f) : 0f);
            else { v.alt = 4.5f; Enter(v, Phase.Descend, midway ? Rand(0f, 1.5f) : 0f); }
            return;
        }

        v.pos = vpath[b0];
        v.heading = HeadingAt(v, 0);
        if (midway && v.len > 0.5f)
        {
            if (v.roundTrip && Rand() < 0.45f) { v.loaded = false; v.back = true; v.legs = 1; }
            v.s = Rand(0.1f, 0.9f) * v.len;
            v.alt = v.cruise;
            v.fade = 1f;
            v.seg = 0; Locate(v);
            Enter(v, Phase.Cruise, 0f);
            return;
        }
        v.s = 0f;
        Enter(v, Phase.Emerge, 0f);
    }

    static float Size(TrafficCraft c)
    {
        switch (c)
        {
            case TrafficCraft.Hauler: return 0.5f;
            case TrafficCraft.Lifter: return 0.6f;
            case TrafficCraft.Crawler: return 0.55f;
            default: return 0.48f;
        }
    }

    void Reverse(Veh v)
    {
        int b0 = v.id * MaxPts;
        for (int i = 0, j = v.count - 1; i < j; i++, j--) { var t = vpath[b0 + i]; vpath[b0 + i] = vpath[b0 + j]; vpath[b0 + j] = t; }
    }

    void Measure(Veh v)
    {
        int b0 = v.id * MaxPts;
        float l = 0f; vcum[b0] = 0f;
        for (int i = 1; i < v.count; i++) { l += SegLen(vpath[b0 + i - 1], vpath[b0 + i]); vcum[b0 + i] = l; }
        v.len = l;
    }

    void Enter(Veh v, Phase p, float t0)
    {
        v.phase = p; v.timer = t0;
        switch (p)
        {
            case Phase.Emerge: case Phase.Submerge: v.dur = 0.45f; break;
            case Phase.Takeoff: case Phase.Land: v.dur = 0.95f; break;
            case Phase.Dwell: v.dur = Rand(0.7f, 1.4f); break;
            case Phase.Climb: case Phase.Descend: v.dur = 2.4f; break;
            case Phase.Hover: v.dur = Rand(2.2f, 3.2f); break;
            default: v.dur = 0f; break;
        }
    }

    // ---- Path following -------------------------------------------------------------------------------

    void Locate(Veh v)
    {
        int b0 = v.id * MaxPts;
        if (v.count < 2) { v.pos = vpath[b0]; return; }
        float s = Mathf.Clamp(v.s, 0f, v.len);
        while (v.seg < v.count - 2 && vcum[b0 + v.seg + 1] < s) v.seg++;
        while (v.seg > 0 && vcum[b0 + v.seg] > s) v.seg--;
        float a = vcum[b0 + v.seg], bb = vcum[b0 + v.seg + 1];
        float t = bb > a ? (s - a) / (bb - a) : 0f;
        var p0 = vpath[b0 + v.seg]; var p1 = vpath[b0 + v.seg + 1];
        // Over a seam: along the ball, off one face's edge and on at the other (SurfaceGridUI.PointAlong).
        v.pos = SeamJump(p0, p1) ? SurfaceGridUI.PointAlong(W, H, p0, p1, t) : Vector2.Lerp(p0, p1, t);
    }

    float HeadingAt(Veh v, int seg)
    {
        int b0 = v.id * MaxPts;
        if (v.count < 2) return v.heading;
        seg = Mathf.Clamp(seg, 0, v.count - 2);
        // A seam jump has no map heading: steer by the segment beyond it (or before it).
        if (SeamJump(vpath[b0 + seg], vpath[b0 + seg + 1]))
        {
            if (seg + 1 <= v.count - 2 && !SeamJump(vpath[b0 + seg + 1], vpath[b0 + seg + 2])) seg++;
            else if (seg > 0 && !SeamJump(vpath[b0 + seg - 1], vpath[b0 + seg])) seg--;
            else return v.heading;
        }
        var d = vpath[b0 + seg + 1] - vpath[b0 + seg];
        if (v.back) d = -d;
        return d.sqrMagnitude < 1e-6f ? v.heading : Mathf.Atan2(d.x, d.y);
    }

    Vector2 End(Veh v, bool far)
    {
        int b0 = v.id * MaxPts;
        return far != v.back ? vpath[b0 + v.count - 1] : vpath[b0];
    }

    void Turn(Veh v, float target, float dt, float rate)
    {
        float d = Mathf.DeltaAngle(v.heading * Mathf.Rad2Deg, target * Mathf.Rad2Deg) * Mathf.Deg2Rad;
        float step = Mathf.Clamp(d, -rate * dt, rate * dt);
        v.heading += step;
        float bankTo = v.ground ? 0f : Mathf.Clamp(d * 1.6f, -1f, 1f);
        v.bank = Mathf.Lerp(v.bank, bankTo, 1f - Mathf.Exp(-dt * 5f));
    }

    // ---- One vehicle, one step -------------------------------------------------------------------------

    void Step(Veh v, float dt, float timeScale)
    {
        v.timer += dt; v.blink += dt;
        if (v.ship != null) { StepShip(v, dt); return; }   // 2026-12-14: real freight
        if (v.convoy != null) { StepConvoy(v, dt, timeScale); return; }
        switch (v.phase)
        {
            case Phase.Wait:
                if (v.timer >= 0f) Enter(v, Phase.Emerge, 0f);
                break;
            case Phase.Emerge:
                v.fade = Mathf.Clamp01(v.timer / v.dur);
                v.pos = End(v, false);
                if (v.timer >= v.dur) Enter(v, v.ground ? Phase.Cruise : Phase.Takeoff, 0f);
                break;
            case Phase.Takeoff:
            {
                float k = Mathf.Clamp01(v.timer / v.dur);
                v.alt = Mathf.Max(v.alt, Smooth(k) * (v.lane != null && v.lane.to < 0 ? 1f : v.cruise));
                Turn(v, HeadingAt(v, v.back ? v.count - 2 : 0), dt, 2.5f);
                Downwash(v, dt);
                if (v.timer >= v.dur)
                {
                    if (v.lane != null && v.lane.to < 0) Enter(v, Phase.Climb, 0f);
                    else Enter(v, Phase.Cruise, 0f);
                }
                break;
            }
            case Phase.Cruise:
            {
                float sp = v.speed;
                if (!v.ground)
                {
                    // Ease in and out of the hover: slower for the first and last half tile.
                    float rem = v.back ? v.s : v.len - v.s, done = v.back ? v.len - v.s : v.s;
                    sp *= Mathf.Lerp(0.45f, 1f, Mathf.Clamp01(Mathf.Min(rem, done) / 0.6f));
                }
                v.s += (v.back ? -sp : sp) * dt;
                Locate(v);
                Turn(v, HeadingAt(v, v.seg), dt, v.ground ? 7f : 3.2f);
                if (v.ground) v.alt = v.cruise + (v.skims ? Mathf.Sin(v.blink * 6f) * 0.02f : 0f);
                if (v.ground && v.onRoad) v.side = Mathf.MoveTowards(v.side, 0.13f, dt * 0.5f);
                Trail(v, dt);
                bool arrived = v.back ? v.s <= 0f : v.s >= v.len;
                if (arrived)
                {
                    v.s = v.back ? 0f : v.len; Locate(v);
                    v.legs++;
                    Enter(v, v.ground ? Phase.Dwell : Phase.Land, 0f);
                }
                break;
            }
            case Phase.Land:
            {
                float k = Mathf.Clamp01(v.timer / v.dur);
                bool service = v.kind == TripKind.Service && v.legs == 1;
                float floor = service ? 0.35f : 0f;
                v.alt = Mathf.Lerp(v.cruise, floor, Smooth(k));
                if (!service) Downwash(v, dt);
                if (v.timer >= v.dur) Enter(v, service ? Phase.Hover : Phase.Dwell, 0f);
                break;
            }
            case Phase.Hover:   // a repair crew working over the damaged building
            {
                float a = v.timer * 1.6f;
                var c = End(v, !v.back) ;
                v.pos = c + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * 0.22f;
                v.heading = -a;
                if (Rand() < dt * 9f) Spark(v.pos + new Vector2(Rand(-0.2f, 0.2f), Rand(-0.25f, 0.05f)), false);
                if (v.timer >= v.dur) { v.pos = c; LegDone(v); }
                break;
            }
            case Phase.Dwell:
            {
                v.side = Mathf.MoveTowards(v.side, 0f, dt * 0.5f);
                // Unloading at the far end: the load comes off.
                if (v.loaded && v.legs == 1 && v.timer >= v.dur * 0.5f)
                {
                    v.loaded = false;
                    Puff(v.pos, Vector2.zero, 0.5f, 0.1f, 0.3f, new Color(v.cargo.r, v.cargo.g, v.cargo.b, 0.6f), SurfaceTrafficArt.CellDot, false);
                }
                if (v.timer >= v.dur) LegDone(v);
                break;
            }
            case Phase.Submerge:
                v.fade = 1f - Mathf.Clamp01(v.timer / v.dur);
                if (v.timer >= v.dur) Free(v);
                break;
            case Phase.Climb:
            {
                float k = Mathf.Clamp01(v.timer / v.dur);
                v.alt = 1f + k * k * 3.5f;
                v.pos += v.drift * (0.3f + k * 1.4f) * dt;
                v.fade = 1f - Mathf.Clamp01((v.alt - 2.6f) / 1.8f);
                Contrail(v, dt);
                if (v.timer >= v.dur) Free(v);
                break;
            }
            case Phase.Descend:
            {
                float k = Mathf.Clamp01(v.timer / v.dur), u = 1f - k;
                v.alt = 1f + u * u * 3.5f;
                v.pos = v.park - v.drift * (u * u * 1.6f);
                v.heading = Mathf.Atan2(v.drift.x, v.drift.y);
                v.fade = 1f - Mathf.Clamp01((v.alt - 2.6f) / 1.8f);
                Contrail(v, dt);
                if (v.timer >= v.dur) { v.pos = v.park; v.cruise = 1f; v.legs = 1; Enter(v, Phase.Land, 0f); }
                break;
            }
        }
    }

    void LegDone(Veh v)
    {
        bool another = v.roundTrip && v.legs < 2;
        if (another)
        {
            v.back = !v.back;
            Enter(v, v.ground ? Phase.Cruise : Phase.Takeoff, 0f);
        }
        else Enter(v, Phase.Submerge, 0f);
    }

    static float Smooth(float k) => k * k * (3f - 2f * k);

    // ---- Construction convoys ----------------------------------------------------------------------------

    void SyncConvoys()
    {
        if (plan == null || cur == null) return;
        var jobs = SurfaceBuildQueue.Peek(cur);
        // Finished / cancelled jobs send their crew home.
        for (int i = convoys.Count - 1; i >= 0; i--)
        {
            var c = convoys[i];
            bool live = false;
            if (jobs != null) for (int j = 0; j < jobs.Count; j++) if (jobs[j] == c.job) { live = true; break; }
            if (!live && !c.done) SendHome(c);
            bool anyCrew = false;
            foreach (var v in c.crew) if (v.alive && v.convoy == c) { anyCrew = true; break; }
            if (c.done && !anyCrew) convoys.RemoveAt(i);
        }
        if (jobs == null) return;
        // In queue order, so the jobs Labor reaches first get their crews first; at most MaxConvoys out.
        int crews = 0;
        for (int i = 0; i < convoys.Count; i++) if (!convoys[i].done) crews++;
        for (int j = 0; j < jobs.Count && crews < SurfaceTrafficSettings.MaxConvoys; j++)
        {
            var job = jobs[j];
            if (job == null || job.cells == null || job.cells.Count == 0) continue;
            // Roads are paved by ConstructionFx's own paver, one job per cell — no convoy for each.
            if (CityFreight.IsRoad(job.type)) continue;
            bool known = false;
            for (int i = 0; i < convoys.Count; i++) if (convoys[i].job == job) { known = true; break; }
            if (!known) { NewConvoy(job); crews++; }
        }
    }

    // ---- REAL FREIGHT (2026-12-14, CityFreight) ---------------------------------------------------------
    // One hauler per shipment on this world (in CityFreight order, at most 2 x MaxConvoys). Its path buffer
    // holds the shipment's own route (thinned to MaxPts) so the hover draws where it is really going; its
    // position is the shipment's, eased, because the game clock moves shipments once a colony step.

    void SyncShipments()
    {
        if (plan == null || cur == null) return;
        var list = CityFreight.All;
        int have = 0;
        for (int i = 0; i < MaxV; i++)
        {
            var v = veh[i];
            if (!v.alive || v.ship == null) continue;
            bool live = false;
            for (int j = 0; j < list.Count; j++) if (list[j] == v.ship) { live = true; break; }
            if (!live) v.shipDone = true;
            else if (!v.shipDone) have++;
        }
        int budget = SurfaceTrafficSettings.MaxConvoys * 2;
        for (int j = 0; j < list.Count && have < budget; j++)
        {
            var s = list[j];
            if (s.body != cur) continue;
            bool known = false;
            for (int i = 0; i < MaxV; i++) if (veh[i].alive && veh[i].ship == s) { known = true; break; }
            if (known) continue;
            if (!NewShipVehicle(s)) break;
            have++;
        }
    }

    bool NewShipVehicle(CityFreight.Shipment s)
    {
        if (alive >= Mathf.Min(MaxV, SurfaceTrafficSettings.MaxVehicles)) return false;
        var v = Alloc();
        if (v == null) return false;
        freightAlive++;   // Free() counts every craft without a convoy as freight
        v.ship = s; v.kind = TripKind.Goods; v.craft = TrafficCraft.Hauler; v.label = null;
        v.cargo = new Color(0.86f, 0.62f, 0.32f); v.loaded = true; v.roundTrip = false;
        v.ground = true; v.onRoad = s.roadShare >= 0.5f;
        v.skims = SurfaceTrafficRoutes.Skims(race, v.craft);
        v.cruise = SurfaceTrafficRoutes.CruiseAlt(race, v.craft); v.alt = v.cruise;
        v.size = Size(TrafficCraft.Hauler) * 1.1f;
        int b0 = v.id * MaxPts, n = s.path.Count;
        if (n == 0) { vpath[b0] = new Vector2(s.to.x + 0.5f, s.to.y + 0.5f); v.count = 1; }
        else if (n <= MaxPts) { for (int i = 0; i < n; i++) vpath[b0 + i] = s.path[i]; v.count = n; }
        else
        {
            for (int i = 0; i < MaxPts; i++) vpath[b0 + i] = s.path[Mathf.RoundToInt(i * (n - 1) / (float)(MaxPts - 1))];
            v.count = MaxPts;
        }
        Measure(v);
        v.pos = s.Position(out float hd); v.heading = hd;
        v.s = s.DistanceFraction() * v.len;
        v.fade = 0f;
        Enter(v, Phase.Cruise, 0f);
        return true;
    }

    void StepShip(Veh v, float dt)
    {
        if (v.shipDone)
        {
            v.fade -= dt * 2f;
            if (v.fade <= 0f) Free(v);
            return;
        }
        var s = v.ship;
        v.fade = Mathf.Min(1f, v.fade + dt * 2.5f);
        var p = s.Position(out float hd);
        var was = v.pos;
        // Smoothed toward the shipment's position, except across a cube seam (it would slide over the map).
        v.pos = SeamJump(v.pos, p) ? p : Vector2.Lerp(v.pos, p, 1f - Mathf.Exp(-dt * 6f));
        if (!s.Loading && (v.pos - was).sqrMagnitude > 1e-7f) Turn(v, hd, dt, 7f);
        v.s = s.DistanceFraction() * v.len;
        v.alt = v.cruise + (v.skims ? Mathf.Sin(v.blink * 6f) * 0.02f : 0f);
        v.side = v.onRoad ? Mathf.MoveTowards(v.side, 0.13f, dt * 0.5f) : Mathf.MoveTowards(v.side, 0f, dt * 0.5f);
        if (!s.Loading) Trail(v, dt);
    }

    void NewConvoy(SurfaceBuildJob job)
    {
        var c = new Convoy { job = job, name = SurfaceBuildingDatabase.Get(job.type)?.name ?? "site" };
        float x0 = job.cells[0].x, sx = 0f, sy = 0f;
        var mn = new Vector2(float.MaxValue, float.MaxValue); var mx = new Vector2(float.MinValue, float.MinValue);
        foreach (var cell in job.cells)
        {
            float cx = x0 + Dx(cell.x - x0);
            sx += cx + 0.5f; sy += cell.y + 0.5f;
            mn = Vector2.Min(mn, new Vector2(cx, cell.y)); mx = Vector2.Max(mx, new Vector2(cx + 1, cell.y + 1));
        }
        c.site = new Vector2(sx / job.cells.Count, sy / job.cells.Count); c.min = mn; c.max = mx;
        convoys.Add(c);

        int src = SurfaceTrafficRoutes.SourceFor(plan, job.cells);
        TrafficNode from = src >= 0 ? plan.nodes[src] : null;
        c.airdrop = from == null;
        c.fromName = from != null ? from.name : "orbit";
        var fromPos = from != null ? from.centre : c.site;
        if (from != null)
        {
            // Adjacent to its storage: nothing to haul, but the crew still drives over.
            fromPos = from.centre;
        }

        int tiles = job.cells.Count;
        int crawlers = Mathf.Clamp(1 + tiles / 3, 1, 3);
        bool lifter = tiles >= 4 || c.airdrop || race == 3 || race == 4;
        int budget = Mathf.Min(MaxV, SurfaceTrafficSettings.MaxVehicles) - alive;
        if (budget <= 0) return;

        // Park slots: the footprint's corners (nearest the source first), just outside it.
        for (int k = 0; k < crawlers && k < budget; k++)
        {
            Vector2 slot = Corner(c, fromPos, k);
            var v = Alloc();
            if (v == null) return;
            v.convoy = c; c.crew.Add(v);
            v.kind = TripKind.Construction; v.craft = TrafficCraft.Crawler; v.label = null;
            v.cargo = new Color(0.85f, 0.75f, 0.5f); v.loaded = true; v.roundTrip = true;
            v.size = Size(TrafficCraft.Crawler);
            v.park = slot;
            int b0 = v.id * MaxPts;
            bool ground;
            if (c.airdrop)
            {
                v.count = 1; vpath[b0] = slot; ground = false;
                v.craft = TrafficCraft.Lifter; v.size = Size(TrafficCraft.Lifter) * 0.85f;
                v.pos = slot; v.alt = 4.5f; v.cruise = 0.5f;
                float ang = Rand() * 6.283f; v.drift = new Vector2(Mathf.Sin(ang), Mathf.Cos(ang));
                v.ground = false; v.len = 0f;
                Enter(v, Phase.Descend, -k * 0.6f);
                continue;
            }
            v.count = SurfaceTrafficRoutes.ConvoyPath(plan, fromPos, from, slot, true, vpath, b0, out ground);
            v.ground = ground;
            if (!ground) { v.craft = TrafficCraft.Lifter; v.size = Size(TrafficCraft.Lifter) * 0.85f; }
            v.skims = SurfaceTrafficRoutes.Skims(race, v.craft);
            v.cruise = ground ? SurfaceTrafficRoutes.CruiseAlt(race, v.craft) : 0.55f;
            v.onRoad = false;
            v.baseSpeed = SurfaceTrafficRoutes.Speed(race, v.craft, false);
            Measure(v);
            v.pos = vpath[b0]; v.heading = HeadingAt(v, 0); v.s = 0f;
            Enter(v, Phase.Wait, -k * 0.55f);
        }
        if (lifter && alive < Mathf.Min(MaxV, SurfaceTrafficSettings.MaxVehicles))
        {
            var v = Alloc();
            if (v == null) return;
            v.convoy = c; c.crew.Add(v);
            v.kind = TripKind.Construction; v.craft = TrafficCraft.Lifter; v.loaded = true; v.roundTrip = true;
            v.cargo = new Color(0.85f, 0.75f, 0.5f);
            v.size = Size(TrafficCraft.Lifter);
            v.park = c.site; v.ground = false; v.cruise = 0.6f;
            v.baseSpeed = SurfaceTrafficRoutes.Speed(race, TrafficCraft.Lifter, false);
            int b0 = v.id * MaxPts;
            if (c.airdrop)
            {
                v.count = 1; vpath[b0] = c.site; v.len = 0f; v.pos = c.site; v.alt = 4.5f;
                float ang = Rand() * 6.283f; v.drift = new Vector2(Mathf.Sin(ang), Mathf.Cos(ang));
                Enter(v, Phase.Descend, -0.3f);
            }
            else
            {
                bool g;
                v.count = SurfaceTrafficRoutes.ConvoyPath(plan, fromPos, null, c.site, false, vpath, b0, out g);
                Measure(v);
                v.pos = vpath[b0]; v.heading = HeadingAt(v, 0); v.s = 0f;
                Enter(v, Phase.Wait, -0.25f);
            }
        }
    }

    static Vector2 Corner(Convoy c, Vector2 from, int k)
    {
        const float o = 0.32f;
        Vector2 a = new Vector2(c.min.x - o, c.min.y - o), b = new Vector2(c.max.x + o, c.min.y - o),
                cc = new Vector2(c.max.x + o, c.max.y + o), d = new Vector2(c.min.x - o, c.max.y + o);
        // Order the four corners by distance from where the crew comes from.
        Vector2 p0 = a, p1 = b, p2 = cc, p3 = d;
        float d0 = (a - from).sqrMagnitude, d1 = (b - from).sqrMagnitude, d2 = (cc - from).sqrMagnitude, d3 = (d - from).sqrMagnitude;
        for (int pass = 0; pass < 3; pass++)
        {
            if (d1 < d0) { var t = p0; p0 = p1; p1 = t; var td = d0; d0 = d1; d1 = td; }
            if (d2 < d1) { var t = p1; p1 = p2; p2 = t; var td = d1; d1 = d2; d2 = td; }
            if (d3 < d2) { var t = p2; p2 = p3; p3 = t; var td = d2; d2 = d3; d3 = td; }
        }
        return k == 0 ? p0 : k == 1 ? p1 : k == 2 ? p2 : p3;
    }

    void SendHome(Convoy c)
    {
        c.done = true;
        foreach (var v in c.crew)
        {
            if (!v.alive || v.convoy != c) continue;
            v.loaded = false;
            if (v.phase == Phase.Wait) { Free(v); continue; }
            if (c.airdrop || v.count < 2)
            {
                // Back up to orbit.
                if (v.alt < 0.9f) { v.cruise = 1f; v.lane = null; }
                Enter(v, Phase.Climb, 0f);
                v.alt = Mathf.Max(v.alt, 1f);
                continue;
            }
            // Drive / fly home along the same route.
            Locate(v);
            v.back = true;
            if (v.phase == Phase.Work || v.phase == Phase.Hover || v.phase == Phase.Land || v.phase == Phase.Dwell)
            {
                v.s = v.len; Locate(v);
                Enter(v, v.ground ? Phase.Cruise : Phase.Takeoff, 0f);
            }
            else if (v.phase != Phase.Cruise && v.phase != Phase.Takeoff) Enter(v, v.ground ? Phase.Cruise : Phase.Takeoff, 0f);
        }
    }

    void StepConvoy(Veh v, float dt, float timeScale)
    {
        var c = v.convoy;
        var job = c.job;
        bool building = !c.done && job != null && !job.paused && job.deliveryLeft <= 0f;
        if (!c.done && job != null && job.deliveryLeft > c.haul0) c.haul0 = job.deliveryLeft;
        switch (v.phase)
        {
            case Phase.Wait:
                if (v.timer >= 0f) { v.fade = 0f; Enter(v, Phase.Emerge, 0f); }
                break;
            case Phase.Emerge:
                v.fade = Mathf.Clamp01(v.timer / v.dur);
                if (v.timer >= v.dur) Enter(v, v.ground ? Phase.Cruise : Phase.Takeoff, 0f);
                break;
            case Phase.Takeoff:
            {
                float k = Mathf.Clamp01(v.timer / v.dur);
                v.alt = Mathf.Max(v.alt, Smooth(k) * v.cruise);
                Downwash(v, dt);
                if (v.timer >= v.dur) Enter(v, Phase.Cruise, 0f);
                break;
            }
            case Phase.Cruise:
            {
                float sp = v.baseSpeed;
                if (!v.back && !c.done && job != null && job.deliveryLeft > 0f)
                {
                    // Arrive when the materials do: deliveryLeft is in game days; the traffic clock runs
                    // √speed per real second, so that many days are deliveryLeft/√speed traffic-seconds.
                    float left = job.deliveryLeft / Mathf.Max(0.05f, Mathf.Sqrt(Mathf.Max(0.0001f, timeScale)));
                    float rem = v.len - v.s;
                    sp = Mathf.Clamp(rem / Mathf.Max(0.3f, left), v.baseSpeed * 0.3f, v.baseSpeed * 1.6f);
                }
                v.s += (v.back ? -sp : sp) * dt;
                Locate(v);
                Turn(v, HeadingAt(v, v.seg), dt, v.ground ? 7f : 3.2f);
                if (v.ground) v.alt = v.cruise;
                Trail(v, dt);
                if (!v.back && v.s >= v.len)
                {
                    v.s = v.len; Locate(v);
                    if (v.ground) Enter(v, Phase.Work, 0f); else Enter(v, Phase.Hover, 0f);
                }
                else if (v.back && v.s <= 0f) { v.s = 0f; Locate(v); Enter(v, v.ground ? Phase.Submerge : Phase.Land, 0f); }
                break;
            }
            case Phase.Land:
            {
                float k = Mathf.Clamp01(v.timer / v.dur);
                v.alt = Mathf.Lerp(v.cruise, 0f, Smooth(k));
                Downwash(v, dt);
                if (v.timer >= v.dur) Enter(v, Phase.Submerge, 0f);
                break;
            }
            case Phase.Descend:   // an airdropped crew coming down from orbit
            {
                float k = Mathf.Clamp01(v.timer / 2.4f), u = 1f - k;
                if (v.timer < 0f) { v.fade = 0f; break; }
                v.alt = v.cruise + u * u * 4f;
                v.pos = v.park - v.drift * (u * u * 1.6f);
                v.heading = Mathf.Atan2(v.drift.x, v.drift.y);
                v.fade = 1f - Mathf.Clamp01((v.alt - 2.6f) / 1.8f);
                Contrail(v, dt);
                if (k >= 1f) { v.pos = v.park; Enter(v, Phase.Hover, 0f); }
                break;
            }
            case Phase.Work:   // a crawler parked at its corner
            {
                v.fade = 1f;
                float face = Mathf.Atan2(Dx(c.site.x - v.park.x), c.site.y - v.park.y);
                Turn(v, face, dt, 3f);
                // Nudging in and out while it works; still while the job waits.
                float nudge = building ? Mathf.Max(0f, Mathf.Sin(v.blink * 1.7f + v.id)) * 0.12f : 0f;
                v.pos = v.park + new Vector2(Mathf.Sin(v.heading), Mathf.Cos(v.heading)) * nudge;
                if (building)
                {
                    v.loaded = false;
                    if (Rand() < dt * 6f)
                    {
                        var to = new Vector2(v.pos.x + Dx(c.site.x - v.pos.x), c.site.y);
                        Spark(Vector2.Lerp(v.pos, to, Rand(0.3f, 0.6f)), false);
                    }
                    if (nudge > 0.06f && Rand() < dt * 5f) DustPuff(v, 0.6f);
                }
                break;
            }
            case Phase.Hover:   // a lifter over the site, lowering a truss
            {
                v.fade = 1f;
                float a = v.blink * 0.7f + v.id;
                v.pos = (c.done ? v.pos : v.park) + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * 0.12f * dt;
                if (!c.done) v.pos = Vector2.Lerp(v.pos, v.park + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * 0.14f, 1f - Mathf.Exp(-dt * 2f));
                v.heading += dt * 0.25f;
                v.alt = Mathf.Lerp(v.alt, v.cruise + Mathf.Sin(v.blink * 1.3f) * 0.05f, 1f - Mathf.Exp(-dt * 3f));
                if (building && Rand() < dt * 3f) Spark(c.site + new Vector2(Rand(-0.3f, 0.3f), Rand(-0.3f, 0.3f)), false);
                break;
            }
            case Phase.Climb:
            {
                float k = Mathf.Clamp01(v.timer / 2.4f);
                v.alt = 1f + k * k * 3.5f;
                v.pos += v.drift * (0.3f + k * 1.4f) * dt;
                v.fade = 1f - Mathf.Clamp01((v.alt - 2.6f) / 1.8f);
                Contrail(v, dt);
                if (k >= 1f) Free(v);
                break;
            }
            case Phase.Submerge:
                v.fade = 1f - Mathf.Clamp01(v.timer / v.dur);
                if (v.timer >= v.dur) Free(v);
                break;
        }
    }

    // ---- Particles ---------------------------------------------------------------------------------------

    void Puff(Vector2 at, Vector2 vel, float life, float s0, float s1, Color c, int cell, bool air, float rot = 0f, float spin = 0f)
    {
        int max = Mathf.Min(MaxParts, SurfaceTrafficSettings.MaxParticles);
        if (partCount >= max || tilePx < 9f) return;
        parts[partCount++] = new Particle
        {
            pos = at, vel = vel, life = life, s0 = s0, s1 = s1, col = c, a0 = c.a, cell = (byte)cell, air = air, rot = rot, spin = spin
        };
    }

    void StepParticles(float dt)
    {
        for (int i = partCount - 1; i >= 0; i--)
        {
            ref var p = ref parts[i];
            p.age += dt;
            if (p.age >= p.life) { parts[i] = parts[--partCount]; continue; }
            p.pos += p.vel * dt;
            p.vel *= 1f - Mathf.Min(1f, dt * 1.8f);
            p.rot += p.spin * dt;
        }
    }

    bool OverWater(Vector2 g)
    {
        int x = SphereGrid.WrapX(W, H, Mathf.FloorToInt(g.x)), y = Mathf.FloorToInt(g.y);
        if (x < 0 || x >= W || y < 0 || y >= H) return false;
        return SurfaceBuildManager.IsWaterCell(cur, x, y);
    }

    Vector2 Fwd(Veh v) => new Vector2(Mathf.Sin(v.heading), Mathf.Cos(v.heading));

    /// Take-off / landing: dust and thruster puffs blown out across the pad, and a downwash ring.
    void Downwash(Veh v, float dt)
    {
        v.puffT -= dt;
        float low = 1f - Mathf.Clamp01(v.alt / Mathf.Max(0.2f, v.cruise));
        if (v.puffT > 0f || low < 0.15f) return;
        v.puffT = 0.06f;
        bool water = OverWater(v.pos);
        Color dust = water ? new Color(0.85f, 0.95f, 1f, 0.6f) : SurfaceTrafficArt.Dust(race);
        for (int k = 0; k < 2; k++)
        {
            float a = Rand() * Mathf.PI * 2f;
            var dir = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
            Puff(v.pos + dir * 0.12f, dir * Rand(0.9f, 1.5f) * low, Rand(0.45f, 0.7f), 0.07f, 0.26f,
                 new Color(dust.r, dust.g, dust.b, dust.a * low), SurfaceTrafficArt.CellDot, false);
        }
        if (Rand() < 0.25f)
            Puff(v.pos, Vector2.zero, 0.55f, 0.15f, 0.8f, new Color(1f, 1f, 1f, 0.35f * low), SurfaceTrafficArt.CellRing, false);
        if (race == 2) Puff(v.pos, new Vector2(Rand(-0.2f, 0.2f), Rand(0.1f, 0.4f)), 0.5f, 0.05f, 0.02f, SurfaceTrafficArt.Trail(2), SurfaceTrafficArt.CellDot, true);
        if (race == 4 && Rand() < 0.4f) Leaf(v.pos);
    }

    void DustPuff(Veh v, float strength)
    {
        var back = v.pos - Fwd(v) * v.size * 0.45f;
        var side = new Vector2(Fwd(v).y, -Fwd(v).x) * Rand(-0.12f, 0.12f);
        var c = SurfaceTrafficArt.Dust(race);
        Puff(back + side, -Fwd(v) * 0.3f + side, Rand(0.5f, 0.8f), 0.06f, 0.24f * strength + 0.05f,
             new Color(c.r, c.g, c.b, c.a * strength), SurfaceTrafficArt.CellDot, false);
    }

    void Spark(Vector2 at, bool air)
    {
        float a = Rand() * Mathf.PI * 2f;
        Puff(at, new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * Rand(0.3f, 0.9f), Rand(0.18f, 0.35f), 0.09f, 0.02f,
             new Color(1f, Rand(0.75f, 0.95f), 0.45f, 1f), SurfaceTrafficArt.CellGlint, air);
    }

    void Leaf(Vector2 at)
        => Puff(at, new Vector2(Rand(-0.3f, 0.3f), Rand(-0.3f, 0.1f)), Rand(0.9f, 1.4f), 0.13f, 0.1f,
                Color.Lerp(new Color(0.55f, 0.8f, 0.3f, 0.95f), new Color(0.95f, 0.85f, 0.3f, 0.95f), Rand()),
                SurfaceTrafficArt.CellLeaf, true, Rand() * 6.28f, Rand(-3f, 3f));

    /// The race's trail while moving: dust and wakes on the ground, exhaust in the air.
    void Trail(Veh v, float dt)
    {
        v.trailT -= dt;
        if (v.trailT > 0f) return;
        var f = Fwd(v);
        var tail = v.pos - f * v.size * 0.5f;
        if (v.ground)
        {
            bool water = v.skims && OverWater(v.pos);
            if (water)
            {
                v.trailT = 0.07f;
                Puff(tail, -f * 0.15f, 0.9f, 0.14f, 0.42f, new Color(0.85f, 0.97f, 1f, 0.55f), SurfaceTrafficArt.CellStreak, false,
                     -v.heading + Mathf.PI * 0.5f, 0f);
            }
            else if (v.skims)
            {
                v.trailT = 0.12f;
                Puff(tail, -f * 0.2f, 0.5f, 0.06f, 0.16f, race == 3 ? new Color(0.9f, 0.95f, 1f, 0.5f) : new Color(0.8f, 0.95f, 1f, 0.35f),
                     SurfaceTrafficArt.CellDot, false);
            }
            else
            {
                v.trailT = v.onRoad ? 0.3f : 0.11f;
                DustPuff(v, v.onRoad ? 0.4f : 1f);
            }
            if (race == 2 && Rand() < 0.6f)
                Puff(tail, new Vector2(Rand(-0.15f, 0.15f), Rand(0.2f, 0.5f)), Rand(0.4f, 0.7f), 0.05f, 0.015f,
                     SurfaceTrafficArt.Trail(2), SurfaceTrafficArt.CellDot, true);
            return;
        }
        switch (race)
        {
            case 1:   // droplets, and a wake on the sea for low skimmers
                v.trailT = 0.09f;
                Puff(tail, -f * 0.2f, 0.5f, 0.05f, 0.12f, SurfaceTrafficArt.Trail(1), SurfaceTrafficArt.CellDot, true);
                break;
            case 2:   // embers
                v.trailT = 0.05f;
                Puff(tail, -f * 0.25f + new Vector2(Rand(-0.15f, 0.15f), Rand(-0.15f, 0.15f)), Rand(0.35f, 0.6f), 0.06f, 0.015f,
                     SurfaceTrafficArt.Trail(2), SurfaceTrafficArt.CellDot, true);
                break;
            case 3:   // frost glints
                v.trailT = 0.08f;
                Puff(tail + new Vector2(Rand(-0.1f, 0.1f), Rand(-0.1f, 0.1f)), -f * 0.1f, Rand(0.4f, 0.6f), 0.11f, 0.02f,
                     SurfaceTrafficArt.Trail(3), SurfaceTrafficArt.CellGlint, true);
                break;
            case 4:   // leaves and spores
                v.trailT = 0.11f;
                if (Rand() < 0.45f) Leaf(tail);
                else Puff(tail, -f * 0.15f, 0.8f, 0.04f, 0.08f, SurfaceTrafficArt.Trail(4), SurfaceTrafficArt.CellDot, true);
                break;
            default:  // a faint exhaust
                v.trailT = 0.08f;
                Puff(tail, -f * 0.2f, 0.45f, 0.05f, 0.13f, SurfaceTrafficArt.Trail(0), SurfaceTrafficArt.CellDot, true);
                break;
        }
    }

    void Contrail(Veh v, float dt)
    {
        v.trailT -= dt;
        if (v.trailT > 0f || v.fade < 0.05f) return;
        v.trailT = 0.05f;
        var c = race == 2 ? new Color(1f, 0.6f, 0.25f, 0.7f) : new Color(0.95f, 0.96f, 1f, 0.5f);
        Puff(v.pos, Vector2.zero, 0.9f, 0.07f + v.alt * 0.03f, 0.25f, new Color(c.r, c.g, c.b, c.a * v.fade), SurfaceTrafficArt.CellDot, true);
    }

    // ---- Night -------------------------------------------------------------------------------------------

    float sunLon; bool dayNight; float dusk = 0.35f;

    void UpdateSun()
    {
        dayNight = false;
        if (cur == null) return;
        if (cur.tidallyLocked) { dayNight = true; sunLon = 0f; return; }
        float spin = Mathf.Abs(cur.spinSpeed);
        if (spin <= 0.0001f) { dayNight = true; sunLon = 0f; return; }
        float day = RotationRules.RotationPeriodDays(spin);
        if (day < 2.5f) return;
        dayNight = true;
        float turn = (float)(GameCalendar.TotalDays / day % 1.0);
        sunLon = -turn * Mathf.PI * 2f * (cur.rotationDirection >= 0 ? 1f : -1f);
    }

    float NightAt(Vector2 g)
    {
        if (!dayNight) return dusk;
        float cosZ;
        if (cube)
        {
            // The point's real place on the ball. Same longitude origin as the lat/long map (u = 0.5 is
            // longitude 0 in the formula below), so the terminator sits where it does on lat/long.
            var uv = SphereNoise.UV(MapDir(g));
            float clon = (uv.x - 0.5f) * Mathf.PI * 2f, clat = (uv.y - 0.5f) * Mathf.PI;
            cosZ = Mathf.Cos(clat) * Mathf.Cos(clon - sunLon);
        }
        else
        {
            float lon = (Mathf.Repeat(g.x, W) / W - 0.5f) * Mathf.PI * 2f, lat = (g.y / H - 0.5f) * Mathf.PI;
            cosZ = Mathf.Cos(lat) * Mathf.Cos(lon - sunLon);
        }
        return Mathf.Clamp01(0.5f - cosZ * 3f);
    }

    // ---- Hover: what is this one doing? -----------------------------------------------------------------

    Veh hovered;
    string tipShown;
    readonly System.Text.StringBuilder sb = new System.Text.StringBuilder(96);

    void TickHover(float now)
    {
        var hc = host.Hover != null ? host.Hover() : null;
        if (hc == null || (host.Held != null && host.Held() != null)) { hovered = null; HideTip(); return; }
        if (canvas == null) canvas = root.GetComponentInParent<Canvas>();
        var cam = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(root, Input.mousePosition, cam, out Vector2 lp)) { HideTip(); return; }
        float gx = (lp.x / Mathf.Max(1f, mapW) + 0.5f) * W, gy = (lp.y / Mathf.Max(1f, mapH) + 0.5f) * H;

        Veh best = null; float bd = Mathf.Max(0.45f, 11f / Mathf.Max(1f, tilePx));
        for (int i = 0; i < MaxV; i++)
        {
            var v = veh[i];
            if (!v.alive || v.fade < 0.3f || v.phase == Phase.Wait) continue;
            float dx = Dx(v.pos.x - gx), dy = v.pos.y - gy;
            float d = Mathf.Sqrt(dx * dx + dy * dy);
            if (d < bd) { bd = d; best = v; }
        }
        hovered = best;
        if (best == null) { HideTip(); return; }

        if (now >= nextTip || tipShown == null)
        {
            nextTip = now + 0.25f;
            string text = Describe(best);
            if (text != tipShown)
            {
                tipShown = text;
                tipText.text = text;
                tipRT.sizeDelta = new Vector2(tipText.preferredWidth + 14f, tipText.preferredHeight + 6f);
            }
        }
        if (!tipRT.gameObject.activeSelf) tipRT.gameObject.SetActive(true);
        // Above the craft, on whichever copy (map or wrap twin) is under the cursor.
        float vx = gx + Dx(best.pos.x - gx);
        var at = new Vector2((vx / W - 0.5f) * mapW, (best.pos.y / H - 0.5f) * mapH);
        tipRT.anchoredPosition = at + new Vector2(0f, best.size * tilePx * (1f + best.alt * 0.3f) * 0.6f + best.alt * 0.45f * tilePx * 0.3f + 6f);
    }

    void HideTip()
    {
        if (tipRT != null && tipRT.gameObject.activeSelf) tipRT.gameObject.SetActive(false);
        tipShown = null;
    }

    string Describe(Veh v)
    {
        sb.Length = 0;
        if (v.ship != null)
        {
            var s = v.ship;
            sb.Append("Freight: ").Append(s.CargoWords()).Append(" · ").Append(s.fromName).Append(" → ").Append(s.toName);
            if (v.shipDone) { sb.Append(" (delivered)"); return sb.ToString(); }
            sb.Append(s.roadShare >= 0.5f ? ", by road" : ", overland");
            if (s.Loading) sb.Append(" (loading)");
            sb.Append(", ").Append(GameCalendar.Days(s.DaysLeft)).Append(" left");
            return sb.ToString();
        }
        if (v.convoy != null)
        {
            var c = v.convoy; var job = c.job;
            if (c.done) { sb.Append("Construction crew returning to ").Append(c.fromName); return sb.ToString(); }
            sb.Append(c.airdrop ? "Landing crew → " : "Construction crew → ").Append(c.name);
            if (job == null) return sb.ToString();
            if (job.paused) sb.Append(" (paused)");
            else if (job.deliveryLeft > 0f)
                sb.Append(" (hauling materials from ").Append(c.fromName).Append(", ~").Append(Mathf.CeilToInt(job.deliveryLeft)).Append(job.deliveryLeft <= 1f ? " day)" : " days)");
            else if (v.phase == Phase.Cruise || v.phase == Phase.Takeoff || v.phase == Phase.Wait || v.phase == Phase.Emerge)
                sb.Append(" (on the way)");
            else sb.Append(" (building ").Append(Mathf.RoundToInt(job.Progress * 100f)).Append("%)");
            return sb.ToString();
        }
        if (v.lane != null && v.lane.to < 0)
        {
            return v.orbitOut ? v.lane.label : v.lane.labelBack;
        }
        sb.Append(v.label ?? "Traffic");
        if (v.kind == TripKind.Service) sb.Append(v.legs >= 1 && v.phase != Phase.Hover ? " (heading back)" : v.phase == Phase.Hover ? " (repairing)" : "");
        else if (v.roundTrip && v.cargo.a > 0f && !v.loaded) sb.Append(v.legs >= 1 ? " (returning empty)" : " (unloading)");
        return sb.ToString();
    }

    // ---- Drawing: one mesh ------------------------------------------------------------------------------

    VertexHelper vh;
    float twinDx;
    int vcount;

    public void Emit(VertexHelper target)
    {
        if (cur == null || plan == null || tilePx < 5f) return;
        vh = target; vcount = 0;
        twinDx = host.Wraps != null && host.Wraps() ? (host.WrapSide != null && host.WrapSide() != 0 ? host.WrapSide() : 1) * mapW : 0f;
        UpdateSun();
        bool fx = tilePx >= 9f;

        // 1. Ground particles (dust, wakes).
        if (fx) for (int i = 0; i < partCount; i++) if (!parts[i].air) DrawParticle(ref parts[i]);
        // 2. Shadows.
        for (int i = 0; i < MaxV; i++) { var v = veh[i]; if (v.alive && v.fade > 0f && v.phase != Phase.Wait) DrawShadow(v); }
        // 3. Ground craft, then the cable of any lifter at a site.
        for (int i = 0; i < MaxV; i++) { var v = veh[i]; if (v.alive && v.fade > 0f && v.phase != Phase.Wait && v.alt < 0.2f) DrawBody(v); }
        for (int i = 0; i < MaxV; i++) { var v = veh[i]; if (v.alive && v.convoy != null && v.phase == Phase.Hover && !v.convoy.done) DrawCable(v); }
        // 4. Flyers, low then high.
        for (int i = 0; i < MaxV; i++) { var v = veh[i]; if (v.alive && v.fade > 0f && v.phase != Phase.Wait && v.alt >= 0.2f && v.alt < 0.8f) DrawBody(v); }
        for (int i = 0; i < MaxV; i++) { var v = veh[i]; if (v.alive && v.fade > 0f && v.phase != Phase.Wait && v.alt >= 0.8f) DrawBody(v); }
        // 5. Air particles (exhaust, embers, glints, leaves, sparks).
        if (fx) for (int i = 0; i < partCount; i++) if (parts[i].air) DrawParticle(ref parts[i]);
        // 6. Lights.
        for (int i = 0; i < MaxV; i++) { var v = veh[i]; if (v.alive && v.fade > 0.05f && v.phase != Phase.Wait) DrawLights(v); }
        // 7. The hovered craft: a ring, and its route ahead.
        if (hovered != null && hovered.alive) DrawHover(hovered);
        vh = null; shift = 0f;
    }

    void Quad(int cell, float gx, float gy, float wPx, float hPx, float ang, Color c)
    {
        if (c.a <= 0.004f || vcount > 60000) return;
        var r = SurfaceTrafficArt.Uv(cell);
        var ctr = Local(gx, gy);
        float cs = Mathf.Cos(ang), sn = Mathf.Sin(ang);
        var right = new Vector2(cs, -sn) * (wPx * 0.5f);
        var fwd = new Vector2(sn, cs) * (hPx * 0.5f);
        Color32 col = c;
        Put(ctr, right, fwd, col, r, 0f);
        if (twinDx != 0f) Put(ctr, right, fwd, col, r, twinDx);
    }

    void Put(Vector2 ctr, Vector2 right, Vector2 fwd, Color32 col, Rect r, float dx)
    {
        ctr.x += dx;
        int i = vh.currentVertCount;
        vh.AddVert(ctr - right - fwd, col, new Vector4(r.xMin, r.yMin, 0f, 0f));
        vh.AddVert(ctr - right + fwd, col, new Vector4(r.xMin, r.yMax, 0f, 0f));
        vh.AddVert(ctr + right + fwd, col, new Vector4(r.xMax, r.yMax, 0f, 0f));
        vh.AddVert(ctr + right - fwd, col, new Vector4(r.xMax, r.yMin, 0f, 0f));
        vh.AddTriangle(i, i + 1, i + 2);
        vh.AddTriangle(i + 2, i + 3, i);
        vcount += 4;
    }

    float Px(float tiles, float minPx) => Mathf.Max(minPx, tiles * tilePx);

    void DrawParticle(ref Particle p)
    {
        float k = p.age / p.life;
        ShiftFor(p.pos.x);
        float s = Px(Mathf.Lerp(p.s0, p.s1, k), 1.5f);
        float a = p.a0 * (1f - k) * (k < 0.15f ? k / 0.15f : 1f);
        if (p.cell == SurfaceTrafficArt.CellGlint) a *= 0.6f + 0.4f * Mathf.Sin(p.age * 40f);
        var c = new Color(p.col.r, p.col.g, p.col.b, a);
        float h = p.cell == SurfaceTrafficArt.CellStreak ? s * 0.5f : s;
        Quad(p.cell, p.pos.x, p.pos.y, s, h, p.rot, c);
    }

    int Cell(Veh v) => SurfaceTrafficArt.VehicleCell(race, (int)v.craft);

    void Dims(Veh v, out float w, out float h)
    {
        float scale = 1f + 0.3f * Mathf.Min(v.alt, 4.5f);
        float s = Px(v.size * (race == 2 && v.ground ? 1.1f : 1f), 5f) * scale;
        w = s * (1f - 0.38f * Mathf.Abs(v.bank)); h = s;
    }

    void DrawShadow(Veh v)
    {
        var pos = DrawPos(v); ShiftFor(pos.x);
        Dims(v, out float w, out float h);
        float alt = Mathf.Min(v.alt, 3f);
        float a = (v.ground ? 0.38f : Mathf.Lerp(0.34f, 0.1f, Mathf.Clamp01(alt / 2.5f))) * v.fade;
        float off = v.ground ? 0.05f : 0.06f + alt * 0.45f;
        float shrink = 1f / (1f + 0.3f * Mathf.Min(v.alt, 4.5f)) * (1f + alt * 0.08f);
        Quad(Cell(v), pos.x + off * 0.65f, pos.y - off, w * shrink, h * shrink, v.heading, new Color(0f, 0f, 0f, a));
    }

    void DrawBody(Veh v)
    {
        var pos = DrawPos(v); ShiftFor(pos.x);
        Dims(v, out float w, out float h);
        var c = new Color(1f, 1f, 1f, v.fade);
        Quad(Cell(v), pos.x, pos.y, w, h, v.heading, c);
        // The load on the bed.
        if (v.loaded && v.cargo.a > 0f && (v.craft == TrafficCraft.Hauler || v.craft == TrafficCraft.Lifter || v.craft == TrafficCraft.Crawler))
        {
            var f = Fwd(v);
            float back = v.craft == TrafficCraft.Hauler ? -0.12f : 0.02f;
            int cell = v.convoy != null && v.craft == TrafficCraft.Crawler ? SurfaceTrafficArt.CellGirder : SurfaceTrafficArt.CellCargo;
            float cs = cell == SurfaceTrafficArt.CellGirder ? 0.75f : 0.85f;
            Quad(cell, pos.x + f.x * back * v.size, pos.y + f.y * back * v.size, w * cs, h * cs, v.heading,
                 new Color(v.cargo.r, v.cargo.g, v.cargo.b, v.fade));
        }
    }

    void DrawCable(Veh v)
    {
        // A truss on a cable: hangs below the lifter, swinging, and goes up and down while the job runs.
        var c = v.convoy;
        ShiftFor(v.pos.x);
        bool building = c.job != null && !c.job.paused && c.job.deliveryLeft <= 0f;
        float drop = building ? 0.5f + 0.5f * Mathf.Sin(v.blink * 0.9f) : 0.15f;
        var top = v.pos;
        var load = new Vector2(top.x + 0.06f * Mathf.Sin(v.blink * 2.1f), top.y - (0.05f + drop * 0.35f));
        // The cable as a thin solid quad from the craft to the load (the load hangs "south": nearer the ground).
        var mid = (top + load) * 0.5f;
        float lenPx = Mathf.Max(1f, (load - top).magnitude * tilePx);
        float ang = Mathf.Atan2(load.x - top.x, load.y - top.y);
        Quad(SurfaceTrafficArt.CellSolid, mid.x, mid.y, Mathf.Max(1f, tilePx * 0.025f), lenPx, ang, new Color(0.1f, 0.1f, 0.12f, 0.8f));
        Quad(SurfaceTrafficArt.CellGirder, load.x, load.y, Px(0.42f, 6f), Px(0.42f, 6f), 0f, new Color(0.95f, 0.78f, 0.35f, 1f));
    }

    void Light(Vector2 at, float sizeTiles, float minPx, Color c, float a)
    {
        float s = Px(sizeTiles, minPx);
        Quad(SurfaceTrafficArt.CellDot, at.x, at.y, s, s, 0f, new Color(c.r, c.g, c.b, Mathf.Clamp01(a)));
    }

    void DrawLights(Veh v)
    {
        var pos = DrawPos(v); ShiftFor(pos.x);
        float n = NightAt(pos);
        float scale = 1f + 0.3f * Mathf.Min(v.alt, 4.5f);
        float sz = v.size * scale;
        var f = Fwd(v); var r = new Vector2(f.y, -f.x);
        float baseA = (0.45f + 0.55f * n) * v.fade;
        float glowMul = 1f + n * 1.0f;
        bool vertical = v.phase == Phase.Takeoff || v.phase == Phase.Land || v.phase == Phase.Descend;

        // At night every craft carries a faint pool of its own light, so the traffic still reads from afar.
        if (n > 0.2f) Light(pos, 0.8f * sz, 5f, v.ground ? new Color(1f, 0.9f, 0.7f) : lamp, 0.3f * n * v.fade);

        if (v.ground)
        {
            // Headlights (and a beam on the ground at night), tail lights.
            float hl = 0.25f + 0.75f * n;
            var nose = pos + f * sz * 0.48f;
            Light(nose + r * sz * 0.2f, 0.1f * glowMul, 2f, new Color(1f, 0.95f, 0.75f), hl * v.fade);
            Light(nose - r * sz * 0.2f, 0.1f * glowMul, 2f, new Color(1f, 0.95f, 0.75f), hl * v.fade);
            if (n > 0.3f && v.phase == Phase.Cruise)
            {
                var beam = pos + f * sz * 1.05f;
                Quad(SurfaceTrafficArt.CellDot, beam.x, beam.y, Px(0.4f, 4f), Px(0.75f, 6f), v.heading, new Color(1f, 0.93f, 0.7f, 0.4f * n * v.fade));
            }
            if (n > 0.25f)
            {
                var tail = pos - f * sz * 0.48f;
                Light(tail + r * sz * 0.22f, 0.06f, 1.5f, new Color(1f, 0.15f, 0.1f), n * v.fade);
                Light(tail - r * sz * 0.22f, 0.06f, 1.5f, new Color(1f, 0.15f, 0.1f), n * v.fade);
            }
        }
        else
        {
            // Nav lights at the tips: Terran / Pyrothian red-green aviation lamps that blink; the others breathe their lamp colour.
            var lt = pos - r * sz * 0.46f - f * sz * 0.05f; var rt = pos + r * sz * 0.46f - f * sz * 0.05f;
            if (race == 0 || race == 2)
            {
                float on = Mathf.Repeat(v.blink, 1.1f) < 0.16f ? 1f : 0.35f;
                Light(lt, 0.1f * glowMul, 2f, new Color(1f, 0.2f, 0.15f), baseA * on);
                Light(rt, 0.1f * glowMul, 2f, new Color(0.2f, 1f, 0.35f), baseA * on);
            }
            else
            {
                float br = 0.55f + 0.45f * Mathf.Sin(v.blink * 2.2f);
                Light(lt, 0.1f * glowMul, 2f, lamp, baseA * br);
                Light(rt, 0.1f * glowMul, 2f, lamp, baseA * br);
            }
            // Engine glow at the stern.
            Light(pos - f * sz * 0.5f, 0.12f * glowMul, 2.5f, engine, (0.5f + 0.4f * n) * v.fade);
        }

        if (vertical)
        {
            // Landing light on the nose, a light spot on the pad (where the shadow falls), and thruster glow below.
            float blink = 0.6f + 0.4f * Mathf.Sin(v.blink * 14f);
            Light(pos + f * sz * 0.35f, 0.14f * glowMul, 3f, new Color(1f, 1f, 0.92f), (0.7f + 0.3f * n) * v.fade * blink);
            float alt = Mathf.Min(v.alt, 3f), off = 0.06f + alt * 0.45f;
            var spot = new Vector2(pos.x + off * 0.65f, pos.y - off);
            Light(spot, 0.55f, 6f, new Color(1f, 0.97f, 0.85f), (0.12f + 0.25f * n) * v.fade * Mathf.Clamp01(1.2f - alt * 0.4f));
            Light(pos, 0.22f, 4f, engine, 0.55f * v.fade);
        }

        // Work beacons: amber on construction craft, red/white strobe on repair crews.
        if (v.kind == TripKind.Construction && (v.convoy == null || !v.convoy.done || v.phase == Phase.Cruise))
        {
            bool paused = v.convoy != null && v.convoy.job != null && v.convoy.job.paused;
            if (!paused)
            {
                float rot = Mathf.Repeat(v.blink * 1.4f, 1f);
                float beacon = rot < 0.5f ? 1f : 0.25f;
                Light(pos + f * sz * 0.05f, 0.13f * glowMul, 2.5f, new Color(1f, 0.68f, 0.12f), beacon * v.fade);
            }
        }
        else if (v.kind == TripKind.Service)
        {
            bool red = Mathf.Repeat(v.blink, 0.5f) < 0.25f;
            Light(pos, 0.12f * glowMul, 2.5f, red ? new Color(1f, 0.2f, 0.2f) : Color.white, 0.9f * v.fade);
        }
    }

    void DrawHover(Veh v)
    {
        float t = clock;
        var pos = DrawPos(v); ShiftFor(pos.x);
        Dims(v, out float w, out float h);
        float ring = Mathf.Max(w, h) * (1.35f + 0.08f * Mathf.Sin(t * 6f));
        Quad(SurfaceTrafficArt.CellRing, pos.x, pos.y, ring, ring, 0f, new Color(1f, 0.92f, 0.45f, 0.9f));

        // The route ahead: dots to wherever it is going, and a ring there.
        if (v.count < 2) return;
        int b0 = v.id * MaxPts;
        float step = 0.38f;
        float dir = v.back ? -1f : 1f;
        float s = v.s + dir * step * (1f + Mathf.Repeat(t * 2f, 1f));
        int seg = v.seg, dots = 0;
        while (dots < 80 && s > 0f && s < v.len)
        {
            while (seg < v.count - 2 && vcum[b0 + seg + 1] < s) seg++;
            while (seg > 0 && vcum[b0 + seg] > s) seg--;
            float a = vcum[b0 + seg], bb = vcum[b0 + seg + 1];
            // A seam-jump segment is dotted along the ball (each dot on its own face), not across the atlas.
            float u = bb > a ? (s - a) / (bb - a) : 0f;
            var q0 = vpath[b0 + seg]; var q1 = vpath[b0 + seg + 1];
            var p = SeamJump(q0, q1) ? SurfaceGridUI.PointAlong(W, H, q0, q1, u) : Vector2.Lerp(q0, q1, u);
            Quad(SurfaceTrafficArt.CellDot, p.x, p.y, Px(0.13f, 3f), Px(0.13f, 3f), 0f, new Color(1f, 0.92f, 0.45f, 0.75f));
            s += dir * step; dots++;
        }
        var end = v.back ? vpath[b0] : vpath[b0 + v.count - 1];
        float er = Px(0.8f, 10f) * (1f + 0.1f * Mathf.Sin(t * 4f));
        Quad(SurfaceTrafficArt.CellRing, end.x, end.y, er, er, 0f, new Color(1f, 0.92f, 0.45f, 0.6f));
    }
}
