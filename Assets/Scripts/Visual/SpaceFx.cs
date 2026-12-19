using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

// ============================================================================================
// SPACE FX — the space battle effects of stage A5 (2026-12-18)
//
// Jacob: "Please keep working on the assets and stuff for the space game. Think through the space battles..."
// and, earlier, "Ideally I would like to have as many ships as possible on screen at a time". This is
// docs/battle-theatres.md §1 "Assets needed" / §6 A5. Most of a fight was already drawn — ProjectileRenderer
// (rounds), ExplosionRenderer (impacts, deaths, the shield shatter), ShipCombatFx (breaches, fires, torn-off
// parts, scorch), ShipWrecks (capital hulls breaking into pieces), ShieldBubble (the shell) — and this file
// adds what was missing, on the same rules (pooled quads, pixel floors, no per-frame allocation, the
// CombatFx quality budgets and the GraphicsQuality particles dial):
//
//   WEAPONS (families: SpaceFxFamilies)
//     HeatShimmer  a beam laser's muzzle wavers: warm, low, wobbling haze along the first stretch of the beam.
//     LockOn       a guided round's lock: four red brackets close on the target and blink (the round's own
//                  seeker lamp strobes red while it holds the lock — ProjectileRenderer).
//     FlakBurst    a flak battery's catch: an orange flash inside a black puff, fragments thrown out.
//     IonArc       jagged crackling arcs (re-rolled ~25x a second) crawling over what an ion cannon hits;
//                  an Ionized hull crackles between its damage points (ShipCombatFx).
//   HULL DAMAGE THAT STAYS
//     Scar         a molten mark at the hit point that rides the hull and COOLS — white -> orange -> dull red
//                  over ~10-25 s (energy hits hottest and longest) — leaving a dark char mark that stays until
//                  the hull is repaired. Hot scars spit sparks. Hits close to a scar reheat it instead of
//                  stacking (max ScarsPerHull per hull, MaxScars in all, the oldest recycled).
//     Frost        a breach venting atmosphere: pale icy puffs and twinkling ice crystals (ShipCombatFx.Vent,
//                  air-breathing races).
//     BreachFire   a small fire in a fresh breach that gutters and BURNS OUT in a few seconds (vacuum).
//   DEATHS (ShipDied, from CombatManager.Destroy, on top of ExplosionRenderer.Death and ShipWrecks)
//     small ship   the pop gets hull-plate shards.
//     capital      a REACTOR FLASH (blue-white, in the race's drive colour) as the main blast goes off, an
//                  expanding shock-sphere ring, a second thin ring in the hull's own plane and a reactor
//                  ember that glows on for several seconds.
//     pods         ESCAPE PODS fly out of a dying crewed ship: small instanced capsules tumbling away with
//                  blinking amber beacons, drifting for ~45 s. HOOK: PodLaunched / PodCount / TryGetPod /
//                  RemovePod, for rescue or capture later (docs/battle-theatres.md §7 Q3).
//   JUMPS (Jump, from FtlTravel and UnitManager.StopActivity, beside FtlVisuals' map-scale rings)
//     Jump drive   space pulls IN (a ring closing and streaks converging), then a bright violet-white flash
//                  and a ring out.
//     Hyperlane    a streak along the lane: the ship stretches out down it, or streaks in from it.
//     Warp         a cyan bubble ring across the line of flight and a stretched flash.
//     Wormhole     a golden IRIS: eight blades spiral open round the ship and close again.
//     Fling        an orange shock ring kicked out behind the throw and a streak along it.
//
// BUDGETS: live quads MaxLive (CombatFx High/Medium/Low 460/300/160, low-priority puffs refused past 75%),
// scars MaxScars (128/72/32), ion arcs MaxArcs (20/12/6), pods MaxPods (96/40/16), lights 4. Counts go
// through GraphicsQuality.Particles. Nothing is drawn at galaxy zoom (FxKit.SystemView) or for a ship the
// player is not shown. Pooled pieces are retired by disabling their RENDERER (MapTierVisibility, see
// ProjectileRenderer's note). PerfProbe-free: a few hundred quads in one loop.
// Dev tool: SpaceFxShowcase.
// ============================================================================================
public class SpaceFx : MonoBehaviour
{
    static SpaceFx instance;

    /// Made on first use (the first hit or jump of a session), lives for the session.
    public static SpaceFx Instance
    {
        get
        {
            if (instance != null) return instance;
            var go = new GameObject("SpaceFx");
            instance = go.AddComponent<SpaceFx>();
            go.AddComponent<MapTierVisibility>();
            return instance;
        }
    }

    // ---- budgets (CombatFx quality) ----
    static int Pick(int low, int mid, int high) { var q = CombatFx.Quality; return q == CombatFxQuality.High ? high : q == CombatFxQuality.Medium ? mid : low; }
    public static int MaxLive => Pick(160, 300, 460);
    public static int MaxScars => Pick(32, 72, 128);
    public static int MaxArcs => Pick(6, 12, 20);
    public static int MaxPods => Pick(16, 40, 96);
    public const int ScarsPerHull = 10;
    const int ScarCap = 128, ArcCap = 20, PodCap = 96, LightCap = 4, ArcPoints = 7;

    static bool Allowed => FxKit.SystemView && FxKit.Cam != null;
    static bool Shown(Unit u) => u == null || VisibilityService.ShownToPlayer(u);

    // ============================================================================================
    // THE QUAD POOL
    // ============================================================================================
    enum Look { Glow, Streak, Ring, Shard, Puff }
    enum Orient { Billboard, Streak, Flat, Orbit }

    class Fx
    {
        public Look look;
        public Renderer r;
        public Transform tr;
        public Orient orient;
        public Vector3 pos, vel, dir;
        public float drag;
        public float age, life;
        public float s0, s1, minPx;
        public bool easeOut, bump;            // size curve: ease-out, or 0 -> s1 -> 0
        public Color c0, c1;
        public float alpha, fadeIn;
        public float stretch0, stretch1, anchor;   // streak length (x width); anchor -1 tail at pos .. 1 head at pos
        public Transform follow; public bool hasFollow; public Vector3 followLocal;
        public float wobble, flicker, blinkHz, seed;
        public float orbitAngle, orbitSpin, orbitR0, orbitR1, orbitMinPx;
        public bool orbitBump;                // the radius opens and closes (the wormhole iris)
        public float emberEvery, emberT; public Color emberColour;
        public float angle;
    }

    readonly List<Fx> live = new List<Fx>(512);
    readonly Stack<Fx> fxPool = new Stack<Fx>();
    readonly Stack<Renderer>[] rendPool = { new Stack<Renderer>(), new Stack<Renderer>(), new Stack<Renderer>(), new Stack<Renderer>(), new Stack<Renderer>() };

    static Material MatFor(Look l)
    {
        switch (l)
        {
            case Look.Streak: return FxKit.SharedAdditive(FxKit.StreakTex());
            case Look.Ring: return FxKit.SharedAdditive(FxKit.RingTex());
            case Look.Shard: return FxKit.SharedAdditive(FxKit.ShardTex());
            case Look.Puff: return FxKit.SharedBlend(FxKit.SmokeTex());
            default: return FxKit.SharedAdditive(FxKit.Dot());
        }
    }

    Renderer RentRenderer(Look l)
    {
        var st = rendPool[(int)l];
        Renderer r = null;
        while (st.Count > 0 && r == null) r = st.Pop();
        if (r == null) r = FxKit.MakeQuad(transform, "SpaceFx" + l, MatFor(l));
        r.enabled = false;
        return r;
    }

    /// One quad. Null when over budget (low priority work is refused at 75% of MaxLive).
    Fx Spawn(Look look, Vector3 pos, Vector3 vel, float life, float s0, float s1, float minPx, Color c0, Color c1, float alpha, bool lowPriority = false)
    {
        int cap = MaxLive;
        if (live.Count >= cap || (lowPriority && live.Count >= cap * 3 / 4)) return null;
        var f = fxPool.Count > 0 ? fxPool.Pop() : new Fx();
        f.look = look; f.r = RentRenderer(look); f.tr = f.r.transform;
        f.orient = look == Look.Streak ? Orient.Streak : Orient.Billboard;
        f.pos = pos; f.vel = vel; f.dir = vel.sqrMagnitude > 1e-8f ? vel.normalized : Vector3.up;
        f.drag = 0f; f.age = 0f; f.life = Mathf.Max(0.02f, life);
        f.s0 = s0; f.s1 = s1; f.minPx = minPx; f.easeOut = false; f.bump = false;
        f.c0 = c0; f.c1 = c1; f.alpha = alpha; f.fadeIn = 0f;
        f.stretch0 = 3f; f.stretch1 = 3f; f.anchor = 0f;
        f.follow = null; f.hasFollow = false; f.followLocal = Vector3.zero;
        f.wobble = 0f; f.flicker = 0f; f.blinkHz = 0f; f.seed = Random.value * 100f;
        f.orbitAngle = 0f; f.orbitSpin = 0f; f.orbitR0 = 0f; f.orbitR1 = 0f; f.orbitMinPx = 0f; f.orbitBump = false;
        f.emberEvery = 0f; f.emberT = 0f; f.emberColour = Color.white;
        f.angle = Random.Range(0f, 360f);
        live.Add(f);
        return f;
    }

    void Retire(Fx f)
    {
        if (f.r != null) { f.r.enabled = false; rendPool[(int)f.look].Push(f.r); }
        f.r = null; f.tr = null; f.follow = null;
        fxPool.Push(f);
    }

    static void Follow(Fx f, Transform hull, Vector3 world)
    {
        if (f == null || hull == null) return;
        f.follow = hull; f.hasFollow = true; f.followLocal = hull.InverseTransformPoint(world);
    }

    // ============================================================================================
    // WEAPONS
    // ============================================================================================

    /// A beam laser's muzzle: a warm wavering haze along the first stretch of the beam for `life` seconds.
    public static void HeatShimmer(Vector3 muzzle, Vector3 dir, Color beamColour, float life, float width)
    {
        if (!Allowed) return;
        var fx = Instance;
        Vector3 d = dir.sqrMagnitude > 1e-8f ? dir.normalized : Vector3.forward;
        float w = Mathf.Max(0.02f, width);
        Color warm = Color.Lerp(beamColour, new Color(1f, 0.62f, 0.3f), 0.6f) * 0.9f;
        int n = GraphicsQuality.Particles(3, 1);
        for (int i = 0; i < n; i++)
        {
            var f = fx.Spawn(Look.Glow, muzzle + d * w * (1.5f + i * 3f), Vector3.zero, life * Random.Range(0.85f, 1.15f),
                             w * (4f + i), w * (6f + i * 1.5f), 4f + i, warm, warm * 0.4f, 0.32f - i * 0.06f, true);
            if (f == null) return;
            f.wobble = 0.22f; f.flicker = 0.45f; f.fadeIn = 0.15f;
        }
        // The haze itself: a faint pale puff that bends what is behind it a little lighter, wobbling.
        var h = fx.Spawn(Look.Puff, muzzle + d * w * 3f, d * w * 0.5f, life, w * 5f, w * 8f, 6f,
                         new Color(0.95f, 0.88f, 0.8f), new Color(0.9f, 0.85f, 0.8f), 0.09f, true);
        if (h != null) { h.wobble = 0.3f; h.flicker = 0.5f; h.fadeIn = 0.2f; }
    }

    // A small ring of recent lock-ons, so a salvo of twelve missiles shows ONE bracket on its target.
    readonly Unit[] lockUnit = new Unit[16];
    readonly float[] lockTime = new float[16];
    int lockNext;

    /// A guided round has its target: four red brackets close on it and blink.
    public static void LockOn(Unit target, bool heavy)
    {
        if (!Allowed || target == null || !Shown(target)) return;
        var umr = UnitModelRenderer.Instance;
        var rig = umr != null ? umr.LightsOf(target) : null;
        if (rig == null) return;
        var fx = Instance;
        float now = Time.time;
        for (int i = 0; i < fx.lockUnit.Length; i++)
            if (fx.lockUnit[i] == target && now - fx.lockTime[i] < 0.9f) return;
        fx.lockUnit[fx.lockNext] = target; fx.lockTime[fx.lockNext] = now;
        fx.lockNext = (fx.lockNext + 1) % fx.lockUnit.Length;

        float len = Mathf.Max(0.05f, rig.WorldLength);
        Color c = heavy ? new Color(2.4f, 0.35f, 0.2f) : new Color(2.2f, 0.55f, 0.3f);
        Vector3 centre = rig.CentreWorld;
        for (int k = 0; k < 4; k++)
        {
            var f = fx.Spawn(Look.Shard, centre, Vector3.zero, 0.75f, len * 0.14f, len * 0.11f, 7f, c, c * 0.6f, 1f);
            if (f == null) return;
            f.orient = Orient.Orbit;
            f.orbitAngle = 45f + 90f * k; f.orbitSpin = heavy ? 0f : 40f;
            f.orbitR0 = len * 1.2f; f.orbitR1 = len * 0.7f; f.orbitMinPx = 14f;
            f.blinkHz = 5.5f;
            Follow(f, rig.transform, centre);
        }
    }

    /// A flak battery's catch: an orange flash inside a black puff, fragments thrown out.
    public static void FlakBurst(Vector3 at, float scale = 0.5f)
    {
        if (!Allowed) return;
        var fx = Instance;
        fx.Spawn(Look.Glow, at, Vector3.zero, 0.12f, scale * 0.3f, scale * 1.3f, 9f, new Color(2.6f, 1.5f, 0.5f), new Color(1f, 0.3f, 0.05f), 1f);
        var p = fx.Spawn(Look.Puff, at, Random.insideUnitSphere * scale * 0.2f, Random.Range(1.2f, 1.6f), scale * 0.45f, scale * 1.7f, 7f,
                         new Color(0.1f, 0.09f, 0.085f), new Color(0.2f, 0.19f, 0.18f), 0.8f);
        if (p != null) { p.easeOut = true; p.drag = 2f; }
        // A second, smaller puff a hair off-centre, so it does not read as a perfect disc.
        var p2 = fx.Spawn(Look.Puff, at + Random.insideUnitSphere * scale * 0.25f, Random.insideUnitSphere * scale * 0.3f, 1.1f,
                          scale * 0.3f, scale * 1.1f, 5f, new Color(0.14f, 0.13f, 0.12f), new Color(0.24f, 0.22f, 0.2f), 0.6f, true);
        if (p2 != null) { p2.easeOut = true; p2.drag = 2f; }
        var er = ExplosionRenderer.Instance;
        if (er == null) return;
        int n = GraphicsQuality.Particles(8, 3);
        for (int i = 0; i < n; i++)
            er.Spark(at, Random.onUnitSphere * Random.Range(3f, 7f) * Mathf.Max(0.5f, scale * 2f), new Color(1f, 0.6f, 0.2f), Random.Range(0.12f, 0.22f), scale * 0.06f);
    }

    // ---- ion arcs (LineRenderers, a jagged polyline re-rolled ~25x a second) ----
    class Arc
    {
        public LineRenderer lr;
        public Vector3 a, b, la, lb;
        public Transform follow; public bool hasFollow;
        public float age, life, reroll, width;
        public Color colour;
        public bool on;
    }
    readonly Arc[] arcs = new Arc[ArcCap];

    /// One crackling arc from `a` to `b` (world). With `hull`, both ends ride on it.
    public static void IonArc(Vector3 a, Vector3 b, Color colour, float life, Transform hull = null, float width = 0.02f)
    {
        if (!Allowed) return;
        var fx = Instance;
        int cap = Mathf.Min(MaxArcs, ArcCap), slot = -1;
        for (int i = 0; i < cap; i++)
        {
            if (fx.arcs[i] == null) fx.arcs[i] = new Arc();
            if (!fx.arcs[i].on) { slot = i; break; }
        }
        if (slot < 0) return;
        var arc = fx.arcs[slot];
        if (arc.lr == null)
        {
            arc.lr = FxKit.MakeLine(fx.transform, "IonArc", FxKit.BeamTex());
            arc.lr.positionCount = ArcPoints;
            arc.lr.numCapVertices = 0;
        }
        arc.a = a; arc.b = b; arc.follow = hull; arc.hasFollow = hull != null;
        if (hull != null) { arc.la = hull.InverseTransformPoint(a); arc.lb = hull.InverseTransformPoint(b); }
        arc.age = 0f; arc.life = Mathf.Max(0.05f, life); arc.reroll = 0f; arc.width = width;
        arc.colour = colour; arc.on = true;
    }

    /// An ion cannon's hit: two to four arcs crawling out from where it struck over the hull, and a glint.
    public static void IonHit(ShipLights rig, Vector3 at, float severity)
    {
        if (!Allowed) return;
        float len = rig != null ? Mathf.Max(0.05f, rig.WorldLength) : 0.4f;
        Vector3 centre = rig != null ? rig.CentreWorld : at;
        Transform hull = rig != null ? rig.transform : null;
        Color c = Ionization.IonColour * 2.4f;
        int n = Mathf.Clamp(2 + Mathf.RoundToInt(severity * 10f), 2, 4);
        for (int i = 0; i < n; i++)
        {
            Vector3 to = centre + Random.onUnitSphere * len * Random.Range(0.25f, 0.45f);
            IonArc(at, to, c, Random.Range(0.22f, 0.4f), hull, len * 0.012f);
        }
        ExplosionRenderer.Instance?.Glint(at, Ionization.IonColour, len * 0.12f, 0.15f);
    }

    // ============================================================================================
    // HULL DAMAGE THAT STAYS
    // ============================================================================================
    class Scar
    {
        public bool used;
        public Unit unit;
        public Transform hull;
        public Vector3 local;
        public float heat, cool, size, born, charA, sparkT, hpAtBirth;
        public Renderer glow, chr;
    }
    readonly Scar[] scars = new Scar[ScarCap];

    /// A round got through to `target`'s hull at `at`. Leaves a cooling scar, maybe a small fire (a hurt hull),
    /// and ion arcs for an ion cannon. Called by CombatManager.ResolveHit for a hit the player can see.
    public static void HullHit(Unit target, ShipLights rig, Vector3 at, float severity, WeaponInfo w)
    {
        if (!Allowed || target == null || rig == null) return;
        var fam = SpaceFxFamilies.Of(w);
        Scar_(target, rig, at, severity, fam);
        if (fam == SpaceFxFamily.Ion) IonHit(rig, at, severity);
        // A hurt hull catches fire where a heavy round went in — briefly: vacuum starves it.
        if (target.HealthFraction < 0.5f && severity > 0.03f && Random.value < Mathf.Lerp(0.15f, 0.6f, severity * 5f))
            BreachFire(rig, at, RaceVfx.For(target));
    }

    /// A round the SHIELD took: ion cannons still crackle over the shell.
    public static void ShieldHit(Unit target, ShipLights rig, Vector3 at, WeaponInfo w)
    {
        if (!Allowed || w == null || !w.ionizes) return;
        float len = rig != null ? rig.WorldLength : 0.4f;
        for (int i = 0; i < 2; i++)
            IonArc(at, at + Random.onUnitSphere * len * 0.35f, Ionization.IonColour * 2f, 0.2f, rig != null ? rig.transform : null, len * 0.01f);
    }

    /// Public for the showcase: a scar at `at` on `rig`'s hull, as a round of `family` would leave it.
    public static void AddScar(Unit target, ShipLights rig, Vector3 at, float severity, SpaceFxFamily family)
    {
        if (!Allowed || rig == null) return;
        Scar_(target, rig, at, severity, family);
    }

    static void Scar_(Unit target, ShipLights rig, Vector3 at, float severity, SpaceFxFamily fam)
    {
        var fx = Instance;
        float len = Mathf.Max(0.05f, rig.WorldLength);
        bool energy = fam == SpaceFxFamily.Laser || fam == SpaceFxFamily.Pulse || fam == SpaceFxFamily.Plasma || fam == SpaceFxFamily.Ion;
        bool blast = fam == SpaceFxFamily.Missile || fam == SpaceFxFamily.Torpedo;
        float sev = Mathf.Sqrt(Mathf.Clamp01(severity));
        float size = len * Mathf.Lerp(0.035f, 0.11f, sev) * (blast ? 1.5f : energy ? 1f : 0.7f);
        float cool = (energy ? 22f : blast ? 14f : 8f) * Mathf.Lerp(0.6f, 1.2f, sev);
        Transform hull = rig.transform;
        Vector3 local = hull.InverseTransformPoint(at);
        float now = Time.time;

        // Reheat a scar already near here rather than stack another on it; count this hull's scars.
        int cap = Mathf.Min(MaxScars, ScarCap), onHull = 0, nearest = -1, free = -1, oldest = -1;
        float bestD = float.MaxValue, oldestBorn = float.MaxValue;
        float scale = Mathf.Max(1e-5f, Mathf.Abs(hull.lossyScale.x));
        for (int i = 0; i < cap; i++)
        {
            var s = fx.scars[i];
            if (s == null || !s.used) { if (free < 0) free = i; continue; }
            if (s.born < oldestBorn) { oldestBorn = s.born; oldest = i; }
            if (s.hull != hull) continue;
            onHull++;
            float d = (s.local - local).magnitude * scale;
            if (d < bestD) { bestD = d; nearest = i; }
        }
        if (nearest >= 0 && (bestD < fx.scars[nearest].size * 0.8f || onHull >= ScarsPerHull))
        {
            var s = fx.scars[nearest];
            s.heat = 1f; s.cool = Mathf.Max(s.cool, cool); s.size = Mathf.Min(s.size * 1.15f + size * 0.2f, len * 0.18f);
            if (target != null) s.hpAtBirth = Mathf.Min(s.hpAtBirth, target.HealthFraction);
            return;
        }
        int slot = free >= 0 ? free : oldest;
        if (slot < 0) return;
        var sc = fx.scars[slot] ?? (fx.scars[slot] = new Scar());
        if (sc.glow == null) sc.glow = FxKit.MakeQuad(fx.transform, "HullScarGlow", FxKit.SharedAdditive(FxKit.Dot()));
        if (sc.chr == null) sc.chr = FxKit.MakeQuad(fx.transform, "HullScarChar", FxKit.SharedBlend(FxKit.Dot()));
        sc.glow.enabled = false; sc.chr.enabled = false;
        sc.used = true; sc.unit = target; sc.hull = hull; sc.local = local;
        sc.heat = 1f; sc.cool = cool; sc.size = size; sc.born = now; sc.charA = 0f;
        sc.sparkT = Random.Range(0.2f, 0.8f);
        sc.hpAtBirth = target != null ? target.HealthFraction : 1f;
    }

    /// The heat ramp of a cooling scar: weld-white -> yellow -> orange -> dull red -> nothing.
    static Color ScarHeat(float h)
    {
        if (h > 0.75f) return Color.Lerp(new Color(2.2f, 1.3f, 0.45f), new Color(2.6f, 2.2f, 1.6f), (h - 0.75f) / 0.25f);
        if (h > 0.4f) return Color.Lerp(new Color(1.5f, 0.45f, 0.08f), new Color(2.2f, 1.3f, 0.45f), (h - 0.4f) / 0.35f);
        return Color.Lerp(new Color(0.35f, 0.04f, 0.01f), new Color(1.5f, 0.45f, 0.08f), h / 0.4f);
    }

    /// Ice and air blowing out of a breach (an air-breathing race's hull): icy puffs and twinkling crystals.
    public static void Frost(Vector3 at, Vector3 dir, float hullLen)
    {
        if (!Allowed) return;
        var fx = Instance;
        Vector3 d = dir.sqrMagnitude > 1e-8f ? dir.normalized : Vector3.up;
        float len = Mathf.Max(0.05f, hullLen);
        for (int i = 0; i < 2; i++)
        {
            var p = fx.Spawn(Look.Puff, at, (d + Random.insideUnitSphere * 0.25f).normalized * len * Random.Range(0.9f, 1.5f),
                             Random.Range(0.7f, 1.0f), len * 0.04f, len * 0.22f, 3f,
                             new Color(0.86f, 0.93f, 1f), new Color(0.75f, 0.82f, 0.9f), 0.45f, true);
            if (p == null) return;
            p.drag = 2.5f; p.easeOut = true;
        }
        int n = GraphicsQuality.Particles(4, 1);
        for (int i = 0; i < n; i++)
        {
            var g = fx.Spawn(Look.Glow, at, (d + Random.insideUnitSphere * 0.45f).normalized * len * Random.Range(0.5f, 1.3f),
                             Random.Range(1.0f, 1.8f), len * 0.012f, len * 0.008f, 1.5f,
                             new Color(1.1f, 1.3f, 1.7f), new Color(0.6f, 0.8f, 1.1f), 0.9f, true);
            if (g == null) return;
            g.drag = 0.8f; g.flicker = 0.85f;
        }
    }

    /// A small fire in a fresh breach: flickers, throws embers, shrinks and goes out in a few seconds.
    public static void BreachFire(ShipLights rig, Vector3 at, RaceVfxProfile vfx)
    {
        if (!Allowed || rig == null) return;
        var fx = Instance;
        float len = Mathf.Max(0.05f, rig.WorldLength);
        Color outer, inner;
        switch (vfx != null ? vfx.damageStyle : RaceDamage.Burn)
        {
            case RaceDamage.Vapour: outer = new Color(0.5f, 1.1f, 1.6f); inner = new Color(1.4f, 1.8f, 2.2f); break;
            case RaceDamage.Magma: outer = new Color(2.4f, 0.6f, 0.08f); inner = new Color(2.8f, 1.6f, 0.5f); break;
            case RaceDamage.Shatter: outer = vfx.damageColour * 1.4f; inner = vfx.damageColour * 2.2f; break;
            case RaceDamage.Sap: outer = new Color(1.3f, 0.7f, 0.15f); inner = new Color(1.9f, 1.4f, 0.5f); break;
            default: outer = new Color(1.9f, 0.6f, 0.12f); inner = new Color(2.6f, 1.8f, 0.8f); break;
        }
        float life = Random.Range(3.5f, 6.5f);
        var f = fx.Spawn(Look.Glow, at, Vector3.zero, life, len * 0.08f, len * 0.015f, 3f, outer, outer * 0.3f, 0.9f);
        if (f == null) return;
        f.flicker = 0.55f; f.fadeIn = 0.04f;
        f.emberEvery = 0.3f; f.emberColour = vfx != null ? vfx.damageColour : new Color(1f, 0.5f, 0.15f);
        Follow(f, rig.transform, at);
        var c = fx.Spawn(Look.Glow, at, Vector3.zero, life * 0.8f, len * 0.035f, len * 0.006f, 2f, inner, outer * 0.5f, 1f);
        if (c != null) { c.flicker = 0.7f; Follow(c, rig.transform, at); }
    }

    // ============================================================================================
    // DEATHS
    // ============================================================================================

    /// CombatManager.Destroy, for a ship the player can see, right after ExplosionRenderer.Death. `size` is
    /// CombatManager.HullScale; `broke` = ShipWrecks took it into pieces.
    public static void ShipDied(Unit victim, Vector3 at, float size, bool station, Vector3 vel, bool broke, ShipLights rig)
    {
        if (!Allowed || victim == null) return;
        var fx = Instance;
        float tier = Mathf.InverseLerp(0.5f, 1.4f, size);
        float len = rig != null ? Mathf.Max(0.05f, rig.WorldLength) : size * 0.3f;
        var race = RaceVfx.For(victim);

        // Crewed ships put out pods (probes do not; a fighter's pilot gets one).
        int pods = PodCountFor(victim, size, station);
        if (pods > 0) EscapePods(victim, at, vel, pods, len, rig);

        if (!station && tier < 0.35f)
        {
            // The pop: plates of hull thrown out with the flash.
            int n = GraphicsQuality.Particles(6, 2);
            Color hullGrey = new Color(0.55f, 0.55f, 0.58f);
            for (int i = 0; i < n; i++)
            {
                var s = fx.Spawn(Look.Shard, at, vel + Random.onUnitSphere * len * Random.Range(1.5f, 4f), Random.Range(0.6f, 1.1f),
                                 len * Random.Range(0.08f, 0.16f), len * 0.04f, 2.5f, hullGrey * 1.4f, hullGrey * 0.3f, 1f, true);
                if (s != null) s.drag = 0.4f;
            }
            return;
        }
        if (size < 1.3f && !station) return;

        // ---- a capital ship or a station: the reactor goes when the main blast does ----
        float delay = station ? Mathf.Lerp(1.4f, 2.6f, Mathf.InverseLerp(0.4f, 5f, size)) + 0.15f
                              : (broke ? Mathf.Lerp(0.6f, 1.4f, tier) : Mathf.Lerp(0.12f, 0.35f, tier)) + 0.05f;
        Color reactor = Color.Lerp(race.thrusterTail, Color.white, 0.45f);
        Color hot = reactor * 3f;
        float big = Mathf.Max(len, size * 0.4f);

        var flash = fx.Spawn(Look.Glow, at, vel, 0.22f, big * 0.6f, big * 3.2f, 60f, hot, Color.white, 1f);
        if (flash != null) { flash.age = -delay; flash.easeOut = true; }
        var core = fx.Spawn(Look.Glow, at, vel, 0.5f, big * 0.3f, big * 1.4f, 30f, new Color(3f, 3f, 3.2f), reactor, 1f);
        if (core != null) core.age = -delay;
        // The shock sphere: a camera-facing ring racing out.
        var sphere = fx.Spawn(Look.Ring, at, vel * 0.5f, 0.9f, big * 0.4f, big * 7f, 46f, reactor * 1.8f, reactor * 0.05f, 1f);
        if (sphere != null) { sphere.age = -delay; sphere.easeOut = true; }
        // A thin ring in the hull's own plane (the ecliptic one is ExplosionRenderer's).
        var plane = fx.Spawn(Look.Ring, at, vel * 0.5f, 1.3f, big * 0.8f, big * 10f, 50f, new Color(1.5f, 1.3f, 1.1f), new Color(0.3f, 0.2f, 0.15f), 0.7f);
        if (plane != null)
        {
            plane.age = -delay - 0.04f; plane.easeOut = true; plane.orient = Orient.Flat;
            plane.dir = rig != null ? rig.transform.up : Vector3.up;
            if (Vector3.Dot(plane.dir, Vector3.up) > 0.95f) plane.dir = Quaternion.AngleAxis(Random.Range(12f, 25f), Random.onUnitSphere) * plane.dir;
        }
        // The reactor ember: a blue-white heart that glows on and gutters out.
        var ember = fx.Spawn(Look.Glow, at, vel * 0.6f, Mathf.Lerp(5f, 8f, tier), big * 0.9f, big * 0.5f, 10f, reactor * 1.6f, new Color(0.35f, 0.1f, 0.04f), 0.75f);
        if (ember != null) { ember.age = -delay; ember.flicker = 0.25f; ember.fadeIn = 0.03f; }
        fx.AddLight(at + vel * delay, reactor, Mathf.Lerp(5f, 9f, tier), big * 14f, 0.6f, delay);
    }

    // ============================================================================================
    // ESCAPE PODS (instanced) — and the hook for later gameplay
    // ============================================================================================

    /// What a pod is, for whoever wants to rescue or capture it later.
    public struct EscapePod
    {
        public Vector3 position, velocity;
        public Faction owner;
        public string fromShip;
        public int crew;
        public float age;
    }

    /// Raised once per pod as it leaves the ship. Gameplay hook (rescue / capture / crew experience): nothing
    /// in the game listens yet. docs/battle-theatres.md §7 Q3.
    public static event System.Action<EscapePod> PodLaunched;

    class Pod
    {
        public bool used;
        public Vector3 pos, vel, spin;
        public Quaternion rot;
        public float age, life, delay, size, phase;
        public Faction owner;
        public string from;
        public int crew;
    }
    readonly Pod[] pods = new Pod[PodCap];
    readonly Matrix4x4[] podMats = new Matrix4x4[PodCap];
    readonly Matrix4x4[] beaconMats = new Matrix4x4[PodCap];
    readonly Vector4[] beaconCols = new Vector4[PodCap];
    Mesh podMesh, quadMesh;
    Material podMat, beaconMat;
    MaterialPropertyBlock beaconMpb;
    bool podAssetsTried;
    static readonly int InstColorId = Shader.PropertyToID("_InstColor");

    /// How many pods a dying hull puts out: none from probes, one from a fighter, up to eight from a capital
    /// ship, twelve from a station.
    public static int PodCountFor(Unit u, float size, bool station)
    {
        if (u == null || u.Info == null || u.Info.isProbe) return 0;
        if (station) return Mathf.Clamp(Mathf.RoundToInt(size * 3f), 3, 12);
        return Mathf.Clamp(Mathf.RoundToInt((size - 0.35f) * 4f), 1, 8);
    }

    /// Launch `count` pods out of a dying ship (staggered over half a second, carrying its momentum).
    public static void EscapePods(Unit victim, Vector3 at, Vector3 vel, int count, float hullLen, ShipLights rig)
    {
        if (!Allowed || count <= 0) return;
        var fx = Instance;
        int cap = Mathf.Min(MaxPods, PodCap);
        count = GraphicsQuality.Particles(count, 1);
        float len = Mathf.Max(0.05f, hullLen);
        for (int k = 0; k < count; k++)
        {
            int slot = -1; float oldest = -1f;
            for (int i = 0; i < cap; i++)
            {
                var p = fx.pods[i];
                if (p == null || !p.used) { slot = i; break; }
                if (p.age > oldest) { oldest = p.age; slot = i; }   // full: the oldest pod makes room
            }
            if (slot < 0) return;
            var pod = fx.pods[slot] ?? (fx.pods[slot] = new Pod());
            Vector3 outward = Random.onUnitSphere; outward.y *= 0.5f; outward.Normalize();
            Vector3 from = (rig != null ? rig.CentreWorld : at) + outward * len * 0.3f;
            pod.used = true;
            pod.pos = from;
            pod.vel = vel + outward * (len * Random.Range(0.5f, 1.1f) + 0.15f);
            pod.spin = Random.onUnitSphere * Random.Range(40f, 140f);
            pod.rot = Random.rotation;
            pod.age = 0f; pod.delay = Random.Range(0f, 0.5f); pod.life = Random.Range(38f, 50f);
            pod.size = Mathf.Clamp(len * 0.05f, 0.012f, 0.08f);
            pod.phase = Random.value;
            pod.owner = victim != null ? victim.owner : null;
            pod.from = victim != null ? victim.name : null;
            pod.crew = Mathf.Max(1, Mathf.RoundToInt(len * 20f));
            if (PodLaunched != null)
                PodLaunched(new EscapePod { position = from, velocity = pod.vel, owner = pod.owner, fromShip = pod.from, crew = pod.crew, age = 0f });
        }
    }

    /// Pods drifting right now (the gameplay hook: iterate 0..PodSlots-1 with TryGetPod).
    public static int PodSlots => PodCap;
    public static int PodCount
    {
        get
        {
            if (instance == null) return 0;
            int n = 0;
            for (int i = 0; i < PodCap; i++) if (instance.pods[i] != null && instance.pods[i].used) n++;
            return n;
        }
    }

    public static bool TryGetPod(int slot, out EscapePod pod)
    {
        pod = default;
        if (instance == null || slot < 0 || slot >= PodCap) return false;
        var p = instance.pods[slot];
        if (p == null || !p.used || p.age < p.delay) return false;
        pod = new EscapePod { position = p.pos, velocity = p.vel, owner = p.owner, fromShip = p.from, crew = p.crew, age = p.age - p.delay };
        return true;
    }

    /// A pod picked up (rescued, captured): it leaves the field.
    public static void RemovePod(int slot)
    {
        if (instance == null || slot < 0 || slot >= PodCap || instance.pods[slot] == null) return;
        instance.pods[slot].used = false;
    }

    void EnsurePodAssets()
    {
        if (podAssetsTried) return;
        podAssetsTried = true;
        var cap = GameObject.CreatePrimitive(PrimitiveType.Capsule);
        podMesh = cap.GetComponent<MeshFilter>().sharedMesh;
        Destroy(cap);
        var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
        quadMesh = quad.GetComponent<MeshFilter>().sharedMesh;
        Destroy(quad);
        var lit = Shader.Find("Universal Render Pipeline/Lit");
        if (lit == null) lit = Shader.Find("Universal Render Pipeline/Simple Lit");
        if (lit != null)
        {
            podMat = new Material(lit) { name = "EscapePod", enableInstancing = true };
            var grey = new Color(0.72f, 0.71f, 0.68f);
            if (podMat.HasProperty("_BaseColor")) podMat.SetColor("_BaseColor", grey);
            if (podMat.HasProperty("_Smoothness")) podMat.SetFloat("_Smoothness", 0.35f);
            if (podMat.HasProperty("_Metallic")) podMat.SetFloat("_Metallic", 0.4f);
        }
        var glow = Resources.Load<Shader>("Shaders/SpaceFxInstancedGlow");
        if (glow == null) glow = Shader.Find("FX/SpaceFxInstancedGlow");
        if (glow != null && glow.isSupported)
        {
            beaconMat = new Material(glow) { name = "PodBeacon", enableInstancing = true, mainTexture = FxKit.Dot() };
            beaconMpb = new MaterialPropertyBlock();
        }
    }

    void TickPods(float dt, Quaternion camRot)
    {
        bool draw = FxKit.SystemView && FxKit.Cam != null;
        int nPods = 0, nBeacons = 0;
        for (int i = 0; i < PodCap; i++)
        {
            var p = pods[i];
            if (p == null || !p.used) continue;
            p.age += dt;
            if (p.age < p.delay) continue;
            if (p.age - p.delay > p.life) { p.used = false; continue; }
            p.vel *= Mathf.Exp(-0.12f * dt);
            p.pos += p.vel * dt;
            p.rot = Quaternion.Normalize(Quaternion.Euler(p.spin * dt) * p.rot);   // renormalise: accumulated drift made TRS reject it
            if (!draw) continue;
            float t = p.age - p.delay;
            float fade = Mathf.Clamp01((p.life - t) / 3f) * Mathf.Clamp01(t / 0.15f);
            float wpp = FxKit.WorldPerPixel(p.pos);
            float body = Mathf.Max(p.size, 2.2f * wpp) * fade;
            podMats[nPods++] = Matrix4x4.TRS(RenderOrigin.ToRender(p.pos), p.rot, new Vector3(body * 0.5f, body * 0.5f, body * 0.5f));
            // The beacon: amber, a short blink every 1.1 s, out of step pod to pod.
            float blink = Mathf.Repeat(Time.time / 1.1f + p.phase, 1f) < 0.18f ? 1f : 0f;
            // The launch burn: the first 0.6 s the pod's motor shows as a steady white-amber light.
            float burn = t < 0.6f ? 1f - t / 0.6f : 0f;
            float k = Mathf.Max(blink, burn) * fade;
            if (k <= 0.01f) continue;
            float bs = Mathf.Max(p.size * 1.6f, 5f * wpp) * (0.7f + 0.3f * k);
            beaconMats[nBeacons] = Matrix4x4.TRS(RenderOrigin.ToRender(p.pos + p.rot * Vector3.up * body * 0.5f), camRot, new Vector3(bs, bs, bs));
            Color c = burn > blink ? new Color(2.4f, 2f, 1.4f, k) : new Color(2.6f, 1.3f, 0.3f, k);
            beaconCols[nBeacons++] = c;
        }
        if (!draw || (nPods == 0 && nBeacons == 0)) return;
        EnsurePodAssets();
        var bounds = new Bounds(RenderOrigin.ToRender(FxKit.Cam.transform.position), Vector3.one * 100000f);
        if (podMat != null && podMesh != null && nPods > 0)
        {
            var rp = new RenderParams(podMat) { shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false, layer = gameObject.layer, worldBounds = bounds };
            Graphics.RenderMeshInstanced(rp, podMesh, 0, podMats, nPods);
        }
        if (beaconMat != null && quadMesh != null && nBeacons > 0)
        {
            beaconMpb.SetVectorArray(InstColorId, beaconCols);
            var rp = new RenderParams(beaconMat) { shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false, layer = gameObject.layer, worldBounds = bounds, matProps = beaconMpb };
            Graphics.RenderMeshInstanced(rp, quadMesh, 0, beaconMats, nBeacons);
        }
    }

    // ============================================================================================
    // JUMPS
    // ============================================================================================

    /// An FTL arrival or departure at `pos`, travelling along `dir` (world). Drawn per method; nothing for
    /// sublight. Hidden for a ship the player is not shown.
    public static void Jump(FtlMethod method, Vector3 pos, Vector3 dir, bool arriving, Unit u)
    {
        if (!Allowed || method == FtlMethod.Sublight || !Shown(u)) return;
        var umr = UnitModelRenderer.Instance;
        var rig = umr != null && u != null ? umr.LightsOf(u) : null;
        float len = rig != null ? Mathf.Max(0.05f, rig.WorldLength) : (u != null ? CombatManager.HullScale(u) * 0.25f : 0.25f);
        Vector3 d = dir.sqrMagnitude > 1e-8f ? dir.normalized : (rig != null && rig.TryHeading(out Vector3 bow, out _) ? bow : Vector3.forward);
        var fx = Instance;
        switch (method)
        {
            case FtlMethod.Jump: fx.JumpDrive(pos, len, arriving); break;
            case FtlMethod.Hyperlane: fx.LaneStreak(pos, d, len, arriving, FtlVisuals.LaneColour, 34f); break;
            case FtlMethod.Warp: fx.WarpBubble(pos, d, len, arriving); break;
            case FtlMethod.Wormhole: fx.Iris(pos, len, arriving); break;
            case FtlMethod.Fling: fx.FlingKick(pos, d, len, arriving); break;
        }
    }

    /// Jump drive: space pulls in (a closing ring, streaks converging), then the flash and a ring out.
    void JumpDrive(Vector3 pos, float len, bool arriving)
    {
        Color c = FtlVisuals.JumpColour;
        Color hot = new Color(2.6f, 2.2f, 3.2f);
        float pull = arriving ? 0.22f : 0.35f;
        var ring = Spawn(Look.Ring, pos, Vector3.zero, pull, len * 4.5f, len * 0.3f, 50f, c * 0.6f, c * 2.6f, 1f);
        if (ring != null) ring.fadeIn = 0.3f;
        int n = GraphicsQuality.Particles(10, 3);
        for (int i = 0; i < n; i++)
        {
            Vector3 o = Random.onUnitSphere * len * Random.Range(2.5f, 4.5f);
            var s = Spawn(Look.Streak, pos + o, -o / pull, pull, len * 0.05f, len * 0.03f, 1.5f, c * 0.8f, hot, 1f, true);
            if (s == null) break;
            s.stretch0 = 6f; s.stretch1 = 14f; s.fadeIn = 0.4f;
        }
        var flash = Spawn(Look.Glow, pos, Vector3.zero, arriving ? 0.35f : 0.25f, len * 0.5f, len * 3.8f, 48f, hot, c, 1f);
        if (flash != null) { flash.age = -pull; flash.easeOut = true; }
        var outRing = Spawn(Look.Ring, pos, Vector3.zero, 0.55f, len * 0.6f, len * 6f, 60f, hot * 0.8f, c * 0.1f, 1f);
        if (outRing != null) { outRing.age = -pull; outRing.easeOut = true; }
        if (arriving)
        {
            var glow = Spawn(Look.Glow, pos, Vector3.zero, 1.4f, len * 1.6f, len * 2.4f, 18f, c * 1.2f, c * 0.1f, 0.5f);
            if (glow != null) glow.age = -pull;
        }
        AddLight(pos, c, 6f, len * 16f, 0.35f, pull);
    }

    /// Hyperlane / warp / fling streak: departing, the ship stretches out ahead along `d`; arriving, a streak
    /// from behind collapses into it.
    void LaneStreak(Vector3 pos, Vector3 d, float len, bool arriving, Color c, float stretch)
    {
        Color hot = Color.Lerp(c, Color.white, 0.5f) * 2.6f;
        var s = Spawn(Look.Streak, pos, Vector3.zero, arriving ? 0.32f : 0.42f, len * 0.35f, len * 0.08f, 5f, hot, c * 0.4f, 1f);
        if (s != null)
        {
            s.dir = arriving ? -d : d;
            s.stretch0 = arriving ? stretch : 1.5f; s.stretch1 = arriving ? 1.5f : stretch;
            s.anchor = -1f;   // the tail stays on the ship
        }
        // The head racing away (departing) / the flare as it lands (arriving).
        if (!arriving)
        {
            var head = Spawn(Look.Glow, pos, d * len * 70f, 0.3f, len * 0.6f, len * 0.3f, 10f, hot, c, 1f);
            if (head != null) head.drag = 3f;
        }
        var flare = Spawn(Look.Glow, pos, Vector3.zero, 0.3f, len * 0.4f, len * 2f, 26f, hot, c * 0.2f, 1f);
        if (flare != null) { flare.easeOut = true; if (arriving) flare.age = -0.25f; }
    }

    /// Warp: a cyan bubble ring across the line of flight, a stretched flash along it.
    void WarpBubble(Vector3 pos, Vector3 d, float len, bool arriving)
    {
        Color c = FtlVisuals.WarpColour;
        var ring = Spawn(Look.Ring, pos, Vector3.zero, 0.55f, len * 0.6f, len * 3.6f, 30f, c * 2.4f, c * 0.1f, 1f);
        if (ring != null) { ring.orient = Orient.Flat; ring.dir = d; ring.easeOut = true; }
        var ring2 = Spawn(Look.Ring, pos + d * len * (arriving ? -0.8f : 0.8f), Vector3.zero, 0.5f, len * 0.4f, len * 2.4f, 20f, c * 1.6f, c * 0.1f, 0.7f, true);
        if (ring2 != null) { ring2.orient = Orient.Flat; ring2.dir = d; ring2.easeOut = true; ring2.age = -0.06f; }
        LaneStreak(pos, d, len, arriving, c, 22f);
        AddLight(pos, c, 4f, len * 12f, 0.3f, 0f);
    }

    /// Wormhole: a golden iris of eight blades spiralling open round the ship and closing again.
    void Iris(Vector3 pos, float len, bool arriving)
    {
        Color c = FtlVisuals.WormholeColour;
        float r = len * 0.85f;   // just round the hull (2026-12-18 play-test: 2.2 dwarfed the ship)
        for (int k = 0; k < 8; k++)
        {
            var b = Spawn(Look.Shard, pos, Vector3.zero, 1.1f, len * 0.32f, len * 0.32f, 14f, c * 2.2f, c * 1.2f, 1f);
            if (b == null) break;
            b.orient = Orient.Orbit; b.orbitBump = true;
            b.orbitAngle = k * 45f; b.orbitSpin = arriving ? -200f : 200f;
            b.orbitR0 = r; b.orbitR1 = r; b.orbitMinPx = 22f;
            b.fadeIn = 0.15f;
        }
        var rim = Spawn(Look.Ring, pos, Vector3.zero, 1.1f, r * 2.3f, r * 2.3f, 50f, c * 1.8f, c * 0.6f, 1f);
        if (rim != null) { rim.bump = true; rim.angle = 0f; }
        var heart = Spawn(Look.Glow, pos, Vector3.zero, 1.1f, r * 1.3f, r * 1.3f, 36f, new Color(0.9f, 0.55f, 1.2f), c * 0.5f, 0.85f);
        if (heart != null) heart.bump = true;
        var flash = Spawn(Look.Glow, pos, Vector3.zero, 0.25f, len * 0.5f, len * 3f, 30f, c * 3f, c, 1f);
        if (flash != null) { flash.easeOut = true; flash.age = arriving ? -0.45f : -0.5f; }
        AddLight(pos, c, 4f, len * 12f, 0.9f, 0.1f);
    }

    /// Fling: an orange shock ring kicked out behind the throw and a streak along it.
    void FlingKick(Vector3 pos, Vector3 d, float len, bool arriving)
    {
        Color c = FtlVisuals.FlingColour;
        var ring = Spawn(Look.Ring, pos - d * len * 0.4f, -d * len * (arriving ? 0f : 3f), 0.45f, len * 0.4f, len * 4.2f, 34f, c * 2.4f, c * 0.1f, 1f);
        if (ring != null) { ring.orient = Orient.Flat; ring.dir = d; ring.easeOut = true; }
        LaneStreak(pos, d, len, arriving, c, 18f);
    }

    // ============================================================================================
    // LIGHTS (a few pooled point lights for the big moments)
    // ============================================================================================
    class FxLight { public Light light; public float age, life, peak; public bool on; }
    readonly FxLight[] lights = new FxLight[LightCap];

    void AddLight(Vector3 pos, Color c, float intensity, float range, float life, float delay)
    {
        if (!ProjectileRenderer.DynamicLights) return;
        int slot = -1; float oldest = -1f;
        for (int i = 0; i < LightCap; i++)
        {
            if (lights[i] == null) { lights[i] = new FxLight(); slot = i; break; }
            if (!lights[i].on) { slot = i; break; }
            if (lights[i].age > oldest) { oldest = lights[i].age; slot = i; }
        }
        var l = lights[slot];
        if (l.light == null)
        {
            var go = new GameObject("SpaceFxLight");
            go.transform.SetParent(transform, false);
            l.light = go.AddComponent<Light>();
            l.light.type = LightType.Point;
            l.light.shadows = LightShadows.None;
            l.light.enabled = false;
        }
        l.light.transform.position = pos;
        l.light.color = c;
        l.light.range = Mathf.Clamp(range, 0.5f, 60f);
        l.light.intensity = 0f;
        l.age = -delay; l.life = Mathf.Max(0.05f, life); l.peak = intensity; l.on = true;
    }

    void TickLights(float dt)
    {
        for (int i = 0; i < LightCap; i++)
        {
            var l = lights[i];
            if (l == null || !l.on) continue;
            l.age += dt;
            if (l.age >= l.life) { l.on = false; l.light.enabled = false; continue; }
            if (l.age < 0f) { if (l.light.enabled) l.light.enabled = false; continue; }
            float t = l.age / l.life;
            l.light.intensity = l.peak * (1f - t) * (1f - t);
            if (!l.light.enabled) l.light.enabled = true;
        }
    }

    // ============================================================================================
    // DEV: run something a few seconds from now (SpaceFxShowcase.Tour). Not used by the game.
    // ============================================================================================
    struct Later { public float at; public System.Action act; }
    readonly List<Later> later = new List<Later>();

    public static void After(float seconds, System.Action act)
    {
        if (act == null) return;
        Instance.later.Add(new Later { at = Time.unscaledTime + seconds, act = act });
    }

    // ============================================================================================
    // THE FRAME
    // ============================================================================================
    void LateUpdate()
    {
        float dt = Time.deltaTime;
        var cam = FxKit.Cam;
        Quaternion camRot = cam != null ? cam.transform.rotation : Quaternion.identity;
        Vector3 camRight = camRot * Vector3.right, camUp = camRot * Vector3.up;
        float time = Time.time;

        for (int i = later.Count - 1; i >= 0; i--)
        {
            if (Time.unscaledTime < later[i].at) continue;
            var a = later[i].act;
            later.RemoveAt(i);
            try { a(); } catch (System.Exception e) { Debug.LogException(e); }
        }

        TickQuads(dt, camRot, camRight, camUp, time);
        TickScars(dt, camRot, cam);
        TickArcs(dt);
        TickPods(dt, camRot);
        TickLights(dt);
    }

    void TickQuads(float dt, Quaternion camRot, Vector3 camRight, Vector3 camUp, float time)
    {
        bool draw = FxKit.SystemView && FxKit.Cam != null;
        var er = ExplosionRenderer.Instance;
        for (int i = live.Count - 1; i >= 0; i--)
        {
            var f = live[i];
            f.age += dt;
            if (f.age >= f.life || (f.hasFollow && f.follow == null))
            {
                live.RemoveAt(i);
                Retire(f);
                continue;
            }
            if (f.drag > 0f) f.vel *= Mathf.Exp(-f.drag * dt);
            f.pos += f.vel * dt;
            if (f.age < 0f || !draw) { if (f.r.enabled) f.r.enabled = false; continue; }   // waiting for its moment
            if (f.hasFollow && !f.follow.gameObject.activeInHierarchy) { if (f.r.enabled) f.r.enabled = false; continue; }

            float t = f.age / f.life;
            Vector3 p = f.hasFollow ? f.follow.TransformPoint(f.followLocal) : f.pos;   // a rider ignores its own drift

            float k = f.bump ? Mathf.Sin(t * Mathf.PI) : f.easeOut ? 1f - (1f - t) * (1f - t) : t;
            float size = f.bump ? f.s1 * k : Mathf.Lerp(f.s0, f.s1, k);
            float wpp = FxKit.WorldPerPixel(p);
            float world = Mathf.Max(size, f.minPx * wpp * (f.bump ? k : 1f));
            if (world <= 1e-6f) { if (f.r.enabled) f.r.enabled = false; continue; }

            float env = f.fadeIn > 0f && t < f.fadeIn ? t / f.fadeIn : 1f - Mathf.Max(0f, (t - f.fadeIn) / Mathf.Max(1e-3f, 1f - f.fadeIn));
            if (!f.bump) env = Mathf.Clamp01(env); else env = Mathf.Clamp01(env * 0.4f + k * 0.8f);
            float a = f.alpha * env;
            if (f.flicker > 0f) a *= 1f - f.flicker + f.flicker * Mathf.PerlinNoise(time * 18f, f.seed);
            if (f.blinkHz > 0f) a *= Mathf.Repeat(f.age * f.blinkHz, 1f) < 0.55f ? 1f : 0.12f;

            if (f.wobble > 0f)
                p += (camRight * (Mathf.PerlinNoise(time * 7f, f.seed) - 0.5f) + camUp * (Mathf.PerlinNoise(f.seed, time * 6f) - 0.5f)) * f.wobble * world;

            var tr = f.tr;
            switch (f.orient)
            {
                case Orient.Billboard:
                    tr.position = p;
                    tr.rotation = camRot * Quaternion.Euler(0f, 0f, f.angle);
                    tr.localScale = new Vector3(world, world, 1f);
                    break;
                case Orient.Streak:
                {
                    float L = world * Mathf.Lerp(f.stretch0, f.stretch1, k);
                    Vector3 sd = f.vel.sqrMagnitude > 1e-8f && f.anchor == 0f ? f.vel.normalized : f.dir;
                    tr.position = p - sd * (L * 0.5f * f.anchor);
                    tr.rotation = FxKit.Streak(sd);
                    tr.localScale = new Vector3(world, L, 1f);
                    break;
                }
                case Orient.Flat:
                    tr.position = p;
                    tr.rotation = Quaternion.LookRotation(f.dir);
                    tr.localScale = new Vector3(world, world, 1f);
                    break;
                case Orient.Orbit:
                {
                    float rr = Mathf.Max(Mathf.Lerp(f.orbitR0, f.orbitR1, k), f.orbitMinPx * wpp);
                    if (f.orbitBump) rr *= Mathf.Sin(t * Mathf.PI);   // the iris opens and closes
                    float ang = f.orbitAngle + f.orbitSpin * f.age;
                    float rad = ang * Mathf.Deg2Rad;
                    tr.position = p + (camRight * Mathf.Cos(rad) + camUp * Mathf.Sin(rad)) * rr;
                    tr.rotation = camRot * Quaternion.Euler(0f, 0f, ang + 90f);
                    tr.localScale = new Vector3(world, world, 1f);
                    break;
                }
            }
            Color c = Color.Lerp(f.c0, f.c1, t);
            c.a = Mathf.Clamp01(a);
            FxKit.SetColour(f.r, c);
            if (!f.r.enabled) f.r.enabled = true;

            if (f.emberEvery > 0f && er != null && CombatFx.Extras > 0f)
            {
                f.emberT -= dt;
                if (f.emberT <= 0f)
                {
                    f.emberT = f.emberEvery / Mathf.Max(0.3f, CombatFx.Extras * GraphicsQuality.D.particles) * Random.Range(0.6f, 1.4f);
                    er.Ember(p, Random.onUnitSphere * size * 2f, f.emberColour, size * 0.25f, 0.6f);
                }
            }
        }
    }

    void TickScars(float dt, Quaternion camRot, Camera cam)
    {
        bool draw = FxKit.SystemView && cam != null && ShipLights.DamageEffects;
        Vector3 camPos = cam != null ? cam.transform.position : Vector3.zero;
        var er = ExplosionRenderer.Instance;
        for (int i = 0; i < ScarCap; i++)
        {
            var s = scars[i];
            if (s == null || !s.used) continue;
            if (s.hull == null || (s.unit != null && s.unit.IsDestroyed)) { FreeScar(s); continue; }
            s.heat = Mathf.Max(0f, s.heat - dt / Mathf.Max(1f, s.cool));
            // Char builds as the metal cools; a hull repaired to (nearly) full wipes its scars.
            // "Repaired" = the hull has climbed well past where it was when the scar was made (or back to full).
            float hfNow = s.unit != null ? s.unit.HealthFraction : 0f;
            bool repaired = s.unit != null && s.heat < 0.3f && (hfNow >= Mathf.Min(1f, s.hpAtBirth + 0.15f) || (hfNow >= 0.999f && s.hpAtBirth < 0.999f));
            s.charA = repaired ? Mathf.MoveTowards(s.charA, 0f, dt * 0.25f) : Mathf.MoveTowards(s.charA, s.heat < 0.85f ? 0.6f : 0f, dt * 0.5f);
            if (repaired && s.charA <= 0.001f && s.heat <= 0f) { FreeScar(s); continue; }

            if (!draw || !s.hull.gameObject.activeInHierarchy) { Hide(s); continue; }
            Vector3 p = s.hull.TransformPoint(s.local);
            float wpp = FxKit.WorldPerPixel(p);
            Vector3 toCam = camPos - p;
            Vector3 lift = toCam.sqrMagnitude > 1e-8f ? toCam.normalized * s.size * 0.4f : Vector3.zero;

            // The char: only once it is big enough on screen to be a mark rather than a speck.
            if (s.charA > 0.01f && s.size > 1.2f * wpp)
            {
                var t = s.chr.transform;
                t.position = p + lift * 0.9f;
                t.rotation = camRot;
                float cs = s.size * 1.1f;
                t.localScale = new Vector3(cs, cs, 1f);
                FxKit.SetColour(s.chr, new Color(0.05f, 0.04f, 0.035f, s.charA));
                if (!s.chr.enabled) s.chr.enabled = true;
            }
            else if (s.chr.enabled) s.chr.enabled = false;

            if (s.heat > 0.02f)
            {
                var t = s.glow.transform;
                t.position = p + lift;
                t.rotation = camRot;
                float gs = Mathf.Max(s.size * (0.55f + 0.55f * s.heat), 1.5f * wpp);
                t.localScale = new Vector3(gs, gs, 1f);
                Color c = ScarHeat(s.heat);
                c.a = Mathf.Clamp01(0.3f + s.heat);
                FxKit.SetColour(s.glow, c);
                if (!s.glow.enabled) s.glow.enabled = true;
                // A hot scar spits the odd spark.
                if (s.heat > 0.5f && er != null)
                {
                    s.sparkT -= dt;
                    if (s.sparkT <= 0f)
                    {
                        s.sparkT = Random.Range(0.35f, 1.1f) / Mathf.Max(0.4f, CombatFx.BreachRate * GraphicsQuality.D.particles);
                        Vector3 outv = p - s.hull.position;
                        outv = outv.sqrMagnitude > 1e-10f ? outv.normalized : Vector3.up;
                        er.Spark(p, (Random.onUnitSphere + outv).normalized * s.size * Random.Range(6f, 14f), new Color(1f, 0.75f, 0.35f), Random.Range(0.15f, 0.3f), s.size * 0.12f);
                    }
                }
            }
            else if (s.glow.enabled) s.glow.enabled = false;
        }
    }

    static void Hide(Scar s)
    {
        if (s.glow != null && s.glow.enabled) s.glow.enabled = false;
        if (s.chr != null && s.chr.enabled) s.chr.enabled = false;
    }

    static void FreeScar(Scar s)
    {
        Hide(s);
        s.used = false; s.hull = null; s.unit = null;
    }

    void TickArcs(float dt)
    {
        bool draw = FxKit.SystemView && FxKit.Cam != null;
        for (int i = 0; i < ArcCap; i++)
        {
            var a = arcs[i];
            if (a == null || !a.on) continue;
            a.age += dt;
            if (a.age >= a.life || (a.hasFollow && a.follow == null)) { a.on = false; a.lr.enabled = false; continue; }
            if (!draw || (a.hasFollow && !a.follow.gameObject.activeInHierarchy)) { if (a.lr.enabled) a.lr.enabled = false; continue; }
            Vector3 p0 = a.hasFollow ? a.follow.TransformPoint(a.la) : a.a;
            Vector3 p1 = a.hasFollow ? a.follow.TransformPoint(a.lb) : a.b;
            float wpp = FxKit.WorldPerPixel(p0);
            a.reroll -= dt;
            if (a.reroll <= 0f || !a.lr.enabled)
            {
                a.reroll = 0.04f;
                Vector3 d = p1 - p0;
                float len = d.magnitude;
                Vector3 side = Vector3.Cross(d, Vector3.up);
                if (side.sqrMagnitude < 1e-10f) side = Vector3.right;
                side.Normalize();
                Vector3 up2 = Vector3.Cross(side, len > 1e-6f ? d / len : Vector3.forward);
                float amp = Mathf.Max(len * 0.18f, 2f * wpp);
                for (int k = 0; k < ArcPoints; k++)
                {
                    float u = k / (float)(ArcPoints - 1);
                    float env = Mathf.Sin(u * Mathf.PI);
                    a.lr.SetPosition(k, Vector3.Lerp(p0, p1, u) + (side * Random.Range(-1f, 1f) + up2 * Random.Range(-1f, 1f)) * amp * env);
                }
            }
            a.lr.widthMultiplier = Mathf.Max(a.width, 1.2f * wpp);
            Color c = a.colour;
            c.a = (1f - a.age / a.life) * (Random.value < 0.25f ? 0.35f : 1f);
            FxKit.SetColour(a.lr, c);
            if (!a.lr.enabled) a.lr.enabled = true;
        }
    }

    /// Live counts, for the showcase's status line and for checking that nothing runs away.
    public static string Stats()
    {
        if (instance == null) return "SpaceFx: not created yet";
        int sc = 0, ar = 0, li = 0;
        for (int i = 0; i < ScarCap; i++) if (instance.scars[i] != null && instance.scars[i].used) sc++;
        for (int i = 0; i < ArcCap; i++) if (instance.arcs[i] != null && instance.arcs[i].on) ar++;
        for (int i = 0; i < LightCap; i++) if (instance.lights[i] != null && instance.lights[i].on) li++;
        return $"SpaceFx: quads {instance.live.Count}/{MaxLive}, scars {sc}/{MaxScars}, arcs {ar}/{MaxArcs}, pods {PodCount}/{MaxPods}, lights {li}/{LightCap} (combat fx {CombatFx.Quality}, particles x{GraphicsQuality.D.particles:0.##})";
    }

    /// Forget everything (a galaxy replaced).
    public static void ClearAll()
    {
        if (instance == null) return;
        var fx = instance;
        for (int i = fx.live.Count - 1; i >= 0; i--) fx.Retire(fx.live[i]);
        fx.live.Clear();
        for (int i = 0; i < ScarCap; i++) if (fx.scars[i] != null) FreeScar(fx.scars[i]);
        for (int i = 0; i < ArcCap; i++) if (fx.arcs[i] != null && fx.arcs[i].on) { fx.arcs[i].on = false; fx.arcs[i].lr.enabled = false; }
        for (int i = 0; i < PodCap; i++) if (fx.pods[i] != null) fx.pods[i].used = false;
        for (int i = 0; i < LightCap; i++) if (fx.lights[i] != null && fx.lights[i].on) { fx.lights[i].on = false; fx.lights[i].light.enabled = false; }
        fx.later.Clear();
    }
}
