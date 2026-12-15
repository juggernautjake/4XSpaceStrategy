using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// THE GENESIS EFFECTS — dust, light and fire for the new-game film (2026-12-14)
//
// "Make sure the generation looks cool and that it feels good every time a new galaxy is generated."
//
// GenesisSequence films the REAL home system with the REAL camera, and that part stays exactly as it
// was: the star that forms is the star you play, the worlds are your worlds. What the film lacked was
// everything BETWEEN the bodies — a star simply grew on black, and planets popped out of nothing. This
// adds the matter they are made of, as one story:
//
//   1  NEBULA      A cloud of dust and gas fills the frame and spirals in on the star as it grows,
//                  flattening and spinning up the way a collapsing cloud does.
//   2  IGNITION    The star lights: a bloom-bright flash over the swap to the real star, a shock ring
//                  racing outward, and the dust blown out into a hot ring.
//   3  DISC        The real system exists: the dust spreads into a protoplanetary disc across the whole
//                  system, thickest along the lanes where the worlds will form, turning faster inside.
//   4  ACCRETION   Each world as it starts to grow: its lane's dust drains into it as a glowing clump,
//                  and the lit, textured planet emerges from the glow.
//   5  GATHERING   Moons and belt rocks glint as they gather; the loose dust clears.
//   6  REVEAL      Everything fades as the title card comes up.
//
// IT IS DIFFERENT EVERY TIME. Palette, spin direction, cloud layout and every particle's orbit come
// from a seed of the film's own (never UnityEngine.Random — generation is drawing from that stream on
// the same frames, and one extra draw would change the galaxy).
//
// HOW IT DRAWS. Meshes of camera-facing quads rebuilt in place each frame (no allocation after
// Begin): one for the dust at ordinary brightness, one for the glows with an HDR colour so they cross
// bloom's threshold. FX/Additive, ZWrite off, so the dust is hidden behind a world and never hides one.
// Nothing here is saved, owned by the galaxy, or seen by any other system; the sequence destroys it.
//
// READABLE AT 720p (2026-12-14, second pass). The first cut was sized only in world units and lit at
// "tasteful" alphas, and in the captured film (v2-genesis-01..08) almost none of it showed: a faint wash
// round a flat white star, then — once the camera pulled back to frame the whole system — grains a few
// pixels wide at a fifth of full brightness, i.e. nothing. So now:
//   * every size has a SCREEN floor as well as its world size. `u` is the world size of one pixel of a
//     720-line screen at the system's distance, recomputed each frame from the camera, so a grain is
//     never smaller than a few pixels and a clump never smaller than a coin, however far out the shot is;
//   * the alphas are roughly tripled and the dust material sits just over the bloom threshold;
//   * the nebula is 30 puffs laid along two spiral arms (it reads as a cloud winding in, not a haze);
//   * in the disc phase the same puffs become a glowing disc haze across the system, so the disc is a
//     shape and not only a scatter of points;
//   * the star has a CORONA: a limb-brightened halo texture of its own plus slow streamer rays, sized
//     to the star as it grows and floored on screen once the camera is out (GenesisSequence also holds
//     the forming star's emission down, so it is coloured, not clipped white, with the halo round it).
// ============================================================================================
public class GenesisFx : MonoBehaviour
{
    // ---- Budget ----------------------------------------------------------------------------------
    const int CloudCount = 30;    // nebula puffs (phase 1), then the disc's haze (phase 3)
    const int DustCount = 900;    // the matter itself
    const int RingCount = 96;     // the ignition shock ring
    const int MaxGlows = 80;      // flash, flare, beacon, corona rays, planet clumps, glints
    const int RayCount = 8;       // the corona's streamers
    const float CoronaScale = 2.4f;   // corona quad half-size / star radius (the texture's limb sits at 1/2.4)
    const int DustQuads = CloudCount + DustCount + RingCount;

    const float DiscSpreadSeconds = 2.4f;   // ignition ring -> full protoplanetary disc
    const float FadeSeconds = 1.4f;

    static readonly PerfSection PerfTick = PerfProbe.Section("GenesisFx.Tick");

    // ---- Palettes (outer gas, inner hot dust, accent) ---------------------------------------------
    static readonly Color[] PalOuter =
    {
        new Color(0.22f, 0.42f, 0.95f), new Color(0.72f, 0.18f, 0.22f), new Color(0.42f, 0.26f, 0.95f),
        new Color(0.12f, 0.58f, 0.52f), new Color(0.28f, 0.58f, 1.00f), new Color(0.88f, 0.30f, 0.48f),
    };
    static readonly Color[] PalInner =
    {
        new Color(0.98f, 0.48f, 0.78f), new Color(1.00f, 0.72f, 0.36f), new Color(0.86f, 0.62f, 1.00f),
        new Color(0.92f, 0.96f, 0.52f), new Color(0.86f, 0.95f, 1.00f), new Color(1.00f, 0.84f, 0.60f),
    };
    static readonly Color[] PalAccent =
    {
        new Color(0.40f, 1.00f, 0.92f), new Color(1.00f, 0.42f, 0.18f), new Color(0.52f, 0.82f, 1.00f),
        new Color(0.40f, 1.00f, 0.62f), new Color(0.62f, 0.90f, 1.00f), new Color(1.00f, 0.62f, 0.50f),
    };

    // ---- Rendering --------------------------------------------------------------------------------
    Mesh dustMesh, glowMesh, coronaMesh;
    Material dustMat, glowMat, coronaMat;
    Vector3[] dustV, glowV, coronaV;
    Color32[] dustC, glowC, coronaC;
    static Texture2D coronaTex;
    float[] rayAng, rayPhase;

    // ---- Per-particle constants (rolled once in Begin) --------------------------------------------
    float[] pU, pH, pH2, pSize, pTw, pMix;
    float[] pAng;           // integrated orbit angle (state)
    float[] pRStart;        // radius when the disc began to spread
    sbyte[] pLane;          // which forming world's lane this grain belongs to (-1 = loose dust)
    float[] cloudAng, cloudR, cloudS, cloudMix;

    // ---- Story state ------------------------------------------------------------------------------
    uint rng;
    float clock;
    Vector3 center;
    float rStar = 1f, rNeb = 6f;
    Color starColor = Color.white;
    int palette;
    float spinSign = 1f;
    float starK;
    float ignitedAt = -1f;
    bool hasSystem;
    float systemAt, sysR = 50f, sysIn = 4f;
    float smallsAt = -1f;
    float fadeAt = -1f;

    struct Forming
    {
        public Transform t;
        public float orbitR, startAt, grow, radius;
        public bool started;
    }
    readonly List<Forming> worlds = new List<Forming>(32);
    readonly List<Transform> glints = new List<Transform>(MaxGlows);
    readonly List<float> glintPhase = new List<float>(MaxGlows);

    public bool Faded => fadeAt >= 0f && clock - fadeAt >= FadeSeconds;

    // ============================================================================================
    // DRIVING IT (GenesisSequence)
    // ============================================================================================

    /// Start the film's effects around a forming star at `pos`. `starRadius` is the radius the star WILL
    /// reach; `nebulaRadius` is roughly the half-height of the shot, so the cloud fills the frame.
    public static GenesisFx Begin(Vector3 pos, Color star, float starRadius, float nebulaRadius, int seed)
    {
        var go = new GameObject("GenesisFx");
        go.hideFlags = HideFlags.DontSave;
        var fx = go.AddComponent<GenesisFx>();
        fx.Init(pos, star, starRadius, nebulaRadius, seed);
        return fx;
    }

    /// How far the star has grown, 0..1.
    public void SetStarProgress(float k) => starK = Mathf.Clamp01(k);

    /// The star lights. Idempotent.
    public void Ignite()
    {
        if (ignitedAt >= 0f) return;
        ignitedAt = clock;
        starK = 1f;
    }

    /// The real home system exists. `planets` in the order they will form; `systemRadius` is the
    /// distance from the centre to the outermost world's edge.
    public void SetSystem(Vector3 systemCenter, float systemRadius, IList<CelestialBody> planets)
    {
        if (ignitedAt < 0f) Ignite();
        // Where each grain is NOW is where its spread starts, so the hand-over has no jump.
        for (int i = 0; i < DustCount; i++) pRStart[i] = RadiusPhaseA(i);
        center = systemCenter;
        hasSystem = true;
        systemAt = clock;
        sysR = Mathf.Max(rStar * 4f, systemRadius);
        sysIn = Mathf.Max(rStar * 1.6f, sysR * 0.04f);

        worlds.Clear();
        if (planets != null)
            for (int i = 0; i < planets.Count && worlds.Count < 32; i++)
            {
                var b = planets[i];
                if (b?.visualObject == null) continue;
                var t = b.visualObject.transform;
                Vector3 d = t.position - center; d.y = 0f;
                worlds.Add(new Forming
                {
                    t = t,
                    orbitR = Mathf.Max(sysIn, d.magnitude),
                    radius = Mathf.Max(0.05f, t.lossyScale.x * 0.5f),
                });
            }

        // Two grains in three ride a world's lane; the rest are the loose dust between them.
        for (int i = 0; i < DustCount; i++)
            pLane[i] = (sbyte)(worlds.Count > 0 && Next01() < 0.66f ? (int)(Next01() * worlds.Count) % worlds.Count : -1);
    }

    /// A world starts to grow: its lane drains into it as a glowing clump over `seconds`.
    public void PlanetStarted(CelestialBody b, float seconds)
    {
        if (b?.visualObject == null) return;
        var t = b.visualObject.transform;
        for (int i = 0; i < worlds.Count; i++)
        {
            if (worlds[i].t != t) continue;
            var w = worlds[i];
            // The radius stays the one read in SetSystem, at full size: the sequence shrinks the world to
            // a speck the moment it starts growing, and the clump is sized for the world it will become.
            w.started = true; w.startAt = clock; w.grow = Mathf.Max(0.2f, seconds);
            worlds[i] = w;
            return;
        }
    }

    /// Moons and belt rocks gather: a glint on each (up to the glow budget), and the loose dust clears.
    public void SmallsStarted(IList<CelestialBody> smalls)
    {
        smallsAt = clock;
        glints.Clear(); glintPhase.Clear();
        if (smalls == null) return;
        int room = MaxGlows - (3 + RayCount) - Mathf.Min(worlds.Count, 32);   // flash, flare, beacon, rays, clumps
        int stride = Mathf.Max(1, Mathf.CeilToInt(smalls.Count / (float)Mathf.Max(1, room)));
        for (int i = 0; i < smalls.Count && glints.Count < room; i += stride)
        {
            var b = smalls[i];
            if (b?.visualObject == null) continue;
            glints.Add(b.visualObject.transform);
            glintPhase.Add(Next01());
        }
    }

    /// Fade everything out (the title card). Idempotent.
    public void FadeOut()
    {
        if (fadeAt < 0f) fadeAt = clock;
    }

    // ============================================================================================
    // SETUP
    // ============================================================================================

    void Init(Vector3 pos, Color star, float starRadius, float nebulaRadius, int seed)
    {
        rng = (uint)seed | 1u;
        for (int i = 0; i < 4; i++) NextU();
        center = pos;
        starColor = star;
        rStar = Mathf.Max(0.05f, starRadius);
        rNeb = Mathf.Max(rStar * 3f, nebulaRadius);
        palette = (int)(Next01() * PalOuter.Length) % PalOuter.Length;
        spinSign = Next01() < 0.5f ? -1f : 1f;

        pU = new float[DustCount]; pH = new float[DustCount]; pH2 = new float[DustCount];
        pSize = new float[DustCount]; pTw = new float[DustCount]; pMix = new float[DustCount];
        pAng = new float[DustCount]; pRStart = new float[DustCount]; pLane = new sbyte[DustCount];
        for (int i = 0; i < DustCount; i++)
        {
            // Denser toward the middle, the way a cloud is.
            float u = Next01();
            pU[i] = u * (0.4f + 0.6f * u);
            pH[i] = (Next01() + Next01() + Next01() - 1.5f) / 1.5f;
            pH2[i] = (Next01() + Next01() - 1f);
            pSize[i] = Mathf.Lerp(0.55f, 1.6f, Next01() * Next01());
            pTw[i] = Next01() * 6.283f;
            pMix[i] = Next01();
            pAng[i] = Next01() * 6.283f;
            pLane[i] = -1;
        }

        cloudAng = new float[CloudCount]; cloudR = new float[CloudCount];
        cloudS = new float[CloudCount]; cloudMix = new float[CloudCount];
        // Two arms of puffs winding in toward the star: angle follows radius, so the cloud reads as a
        // spiral collapsing rather than a round fog.
        float armTwist = Mathf.Lerp(2.2f, 3.4f, Next01());
        for (int i = 0; i < CloudCount; i++)
        {
            cloudR[i] = Mathf.Lerp(0.12f, 0.95f, Next01());
            cloudAng[i] = (i & 1) * Mathf.PI + cloudR[i] * armTwist * spinSign + (Next01() - 0.5f) * 0.7f;
            cloudS[i] = Mathf.Lerp(0.22f, 0.5f, Next01());
            cloudMix[i] = Next01();
        }
        rayAng = new float[RayCount]; rayPhase = new float[RayCount];
        for (int i = 0; i < RayCount; i++)
        {
            rayAng[i] = (i + (Next01() - 0.5f) * 0.6f) * (6.2831853f / RayCount);
            rayPhase[i] = Next01() * 6.283f;
        }

        var shader = FxKit.AdditiveShader();
        var tex = SpaceMaterials.SoftDot();
        dustMat = new Material(shader) { name = "GenesisDust", mainTexture = tex };
        // Just over bloom's threshold (1.05) at full alpha, so the dense parts glow a little.
        dustMat.SetColor(FxKit.ColorId, new Color(2.0f, 2.0f, 2.0f, 1f));
        glowMat = new Material(shader) { name = "GenesisGlow", mainTexture = tex };
        // HDR: above PostFxController's bloom threshold, so the flash and the clumps actually glow.
        glowMat.SetColor(FxKit.ColorId, new Color(4.2f, 4.2f, 4.2f, 1f));

        coronaMat = new Material(shader) { name = "GenesisCorona", mainTexture = CoronaTexture() };
        coronaMat.SetColor(FxKit.ColorId, new Color(2.4f, 2.4f, 2.4f, 1f));

        dustMesh = MakeMesh("GenesisDustMesh", DustQuads, out dustV, out dustC);
        glowMesh = MakeMesh("GenesisGlowMesh", MaxGlows, out glowV, out glowC);
        coronaMesh = MakeMesh("GenesisCoronaMesh", 1, out coronaV, out coronaC);
        MakeRenderer("Dust", dustMesh, dustMat);
        MakeRenderer("Corona", coronaMesh, coronaMat);
        MakeRenderer("Glow", glowMesh, glowMat);
    }

    Mesh MakeMesh(string name, int quads, out Vector3[] v, out Color32[] c)
    {
        var m = new Mesh { name = name };
        m.MarkDynamic();
        v = new Vector3[quads * 4];
        c = new Color32[quads * 4];
        var uv = new Vector2[quads * 4];
        var tri = new int[quads * 6];
        for (int q = 0; q < quads; q++)
        {
            int b = q * 4;
            uv[b] = new Vector2(0, 0); uv[b + 1] = new Vector2(1, 0); uv[b + 2] = new Vector2(1, 1); uv[b + 3] = new Vector2(0, 1);
            int t = q * 6;
            tri[t] = b; tri[t + 1] = b + 2; tri[t + 2] = b + 1;
            tri[t + 3] = b; tri[t + 4] = b + 3; tri[t + 5] = b + 2;
        }
        m.vertices = v;
        m.uv = uv;
        m.colors32 = c;
        m.triangles = tri;
        // The quads are placed in world space every frame; a fixed, generous box keeps the mesh from
        // being culled by bounds that were computed when every quad sat at the origin. CENTRED ON THE
        // STAR, not the world origin (play-test 2026-12-14): transparent meshes are drawn far-to-near by
        // their bounds' centre, and a box centred 1400 units away put the whole film first in the queue,
        // so the sky's own transparent layers (StarsFar, Nebula, GasCloud) were painted straight over it
        // and not one mote of dust reached the screen. MakeRenderer also raises the sorting order.
        m.bounds = new Bounds(center, Vector3.one * 1e6f);
        return m;
    }

    void MakeRenderer(string name, Mesh mesh, Material mat)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = mat;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;
        // Drawn after every backdrop layer whatever the distances: the sky is all order 0, and in the
        // transparent queue a higher sorting order wins before distance is considered.
        mr.sortingOrder = FilmSortingOrder;
    }

    /// Above the backdrop's sky layers (order 0), so the film is never painted over.
    const int FilmSortingOrder = 50;

    // ============================================================================================
    // THE FRAME
    // ============================================================================================

    void LateUpdate()
    {
        using var perf = PerfTick.Measure();
        // The load can hand a single very long frame; the film should not leap across it.
        float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
        clock += dt;

        var cam = Camera.main;
        if (cam == null) return;
        Vector3 right = cam.transform.right, up = cam.transform.up;

        // `u`: the world size of one pixel of a 720-line screen at the system's distance. Every size
        // below has a floor in these units, so nothing shrinks to invisibility when the shot widens.
        float dist = Mathf.Max(0.01f, Vector3.Dot(center - cam.transform.position, cam.transform.forward));
        float u = cam.orthographic ? cam.orthographicSize * 2f / 720f
                                   : 2f * dist * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) / 720f;

        float fade = fadeAt < 0f ? 1f : 1f - Mathf.Clamp01((clock - fadeAt) / FadeSeconds);
        float tIgn = ignitedAt >= 0f ? clock - ignitedAt : -1f;
        float spread = hasSystem ? EaseOut(Mathf.Clamp01((clock - systemAt) / DiscSpreadSeconds)) : 0f;
        float looseFade = smallsAt < 0f ? 1f : 1f - Mathf.Clamp01((clock - smallsAt) / 2.2f);
        Color outer = PalOuter[palette], inner = Color.Lerp(PalInner[palette], starColor, 0.35f), accent = PalAccent[palette];

        int q = 0;

        // ---- 1. Nebula puffs, then the disc's haze ---------------------------------------------------
        {
            float k = starK;
            // The collapse: bright and wide, winding in and dimming as the star takes the matter; gone a
            // beat after ignition.
            float aNeb = Mathf.Lerp(0.38f, 0.16f, k) * (tIgn < 0f ? 1f : Mathf.Clamp01(1f - tIgn / 1.2f)) * (1f - spread);
            // The disc: the same puffs re-laid across the system, turning with it, clearing with the dust.
            float aDisc = 0.20f * spread * (0.35f + 0.65f * looseFade);
            for (int i = 0; i < CloudCount; i++, q++)
            {
                float omega = hasSystem
                    ? Mathf.Clamp(0.25f / Mathf.Max(0.15f, cloudR[i]), 0.2f, 1.4f)
                    : 0.06f + 0.4f * k * (1.1f - cloudR[i]);
                cloudAng[i] += dt * spinSign * omega;
                Vector3 p; float size, a; Color c;
                if (!hasSystem)
                {
                    float r = rNeb * cloudR[i] * (1f - 0.75f * k);
                    p = center + new Vector3(Mathf.Cos(cloudAng[i]) * r, r * 0.18f * Mathf.Sin(cloudAng[i] * 0.7f), Mathf.Sin(cloudAng[i]) * r);
                    size = Mathf.Max(rNeb * cloudS[i] * (1f - 0.55f * k), 60f * u);
                    c = Color.Lerp(Color.Lerp(outer, accent, cloudMix[i] * 0.6f), inner, k * (1f - cloudR[i]));
                    a = aNeb;
                }
                else
                {
                    float r = sysIn + cloudR[i] * (sysR - sysIn);
                    p = center + new Vector3(Mathf.Cos(cloudAng[i]) * r, 0f, Mathf.Sin(cloudAng[i]) * r);
                    size = Mathf.Max(sysR * (0.16f + 0.2f * cloudS[i]), 50f * u);
                    c = Color.Lerp(inner, Color.Lerp(outer, accent, cloudMix[i] * 0.5f), Mathf.Sqrt(cloudR[i]));
                    a = aDisc;
                }
                Put(dustV, dustC, q, p, size, c, a * fade, right, up);
            }
        }

        // ---- 2. Dust -----------------------------------------------------------------------------
        for (int i = 0; i < DustCount; i++, q++)
        {
            float r, y, alpha, size;
            Color col;
            Vector3 p;

            if (!hasSystem)
            {
                r = RadiusPhaseA(i);
                float k = starK;
                y = pH[i] * r * Mathf.Lerp(0.45f, 0.07f, k);
                float omega = (0.22f + 1.5f * k * (1.1f - pU[i])) * spinSign;
                pAng[i] += omega * dt;
                p = center + new Vector3(Mathf.Cos(pAng[i]) * r, y, Mathf.Sin(pAng[i]) * r);
                float hot = k * (1f - pU[i]);
                col = Color.Lerp(Color.Lerp(outer, accent, pMix[i] * 0.5f), inner, hot);
                alpha = 0.40f + 0.30f * k + 0.30f * hot;
                if (tIgn >= 0f) alpha += 0.6f * Mathf.Exp(-tIgn * 2.5f);   // lit by the flash
                size = Mathf.Max(Mathf.Lerp(rNeb * 0.04f, rStar * 0.3f, k), 4f * u) * pSize[i];
            }
            else
            {
                int lane = pLane[i];
                float target = lane >= 0 && lane < worlds.Count
                    ? worlds[lane].orbitR * (1f + 0.07f * pH2[i])
                    : sysIn + pU[i] * (sysR - sysIn) * 1.05f;
                r = Mathf.Lerp(pRStart[i], target, spread);
                y = pH[i] * r * 0.045f;
                // Faster inside, the way a disc turns — clamped so the inner edge does not strobe.
                float omega = Mathf.Clamp(0.32f * sysR / Mathf.Max(r, 0.001f), 0.12f, 2.6f) * spinSign;
                pAng[i] += omega * dt;
                p = center + new Vector3(Mathf.Cos(pAng[i]) * r, y, Mathf.Sin(pAng[i]) * r);
                float rf = Mathf.Clamp01((r - sysIn) / Mathf.Max(0.001f, sysR - sysIn));
                col = Color.Lerp(inner, Color.Lerp(outer, accent, pMix[i] * 0.6f), Mathf.Sqrt(rf));
                alpha = Mathf.Lerp(0.95f, 0.6f, rf) * (lane >= 0 ? 1f : 0.75f);
                size = Mathf.Max(Mathf.Lerp(sysR * 0.016f, sysR * 0.03f, rf), 5f * u) * pSize[i];

                if (lane >= 0 && lane < worlds.Count && worlds[lane].started && worlds[lane].t != null)
                {
                    // ACCRETION: the lane drains into its world, swirling in as it goes.
                    var w = worlds[lane];
                    float a = Mathf.Clamp01((clock - w.startAt) / (w.grow * 0.85f));
                    float swirlR = Mathf.Max(w.radius * 3.2f, 30f * u) * (1f - a);
                    float sa = pAng[i] * 3f + a * 9f * spinSign;
                    Vector3 wp = w.t.position + new Vector3(Mathf.Cos(sa) * swirlR, 0f, Mathf.Sin(sa) * swirlR);
                    float e = a * a * (3f - 2f * a);
                    p = Vector3.Lerp(p, wp, e);
                    alpha = Mathf.Lerp(alpha, 1f, e) * (1f - SmoothStep(0.72f, 1f, a));
                    size *= 1f - 0.5f * e;
                    col = Color.Lerp(col, new Color(1f, 0.78f, 0.5f), e);
                }
                else if (lane < 0)
                {
                    alpha *= looseFade;
                    // A little sparkle while it clears.
                    if (smallsAt >= 0f) alpha *= 0.65f + 0.35f * Mathf.Sin(clock * 9f + pTw[i]);
                }
            }

            alpha *= 0.82f + 0.18f * Mathf.Sin(clock * 2.3f + pTw[i]);
            Put(dustV, dustC, q, p, size, col, alpha * fade, right, up);
        }

        // ---- 3. Ignition shock ring -------------------------------------------------------------
        {
            bool on = tIgn >= 0f && tIgn < 2.4f;
            float ringR = on ? rStar * 1.3f + rNeb * 1.15f * (1f - Mathf.Exp(-tIgn * 1.5f)) : 0f;
            float a = on ? 0.95f * Sq(1f - tIgn / 2.4f) : 0f;
            Color rc = Color.Lerp(Color.white, starColor, 0.45f);
            float rs = Mathf.Max(rNeb * 0.06f, 9f * u);
            for (int i = 0; i < RingCount; i++, q++)
            {
                float ang = i * (6.2831853f / RingCount) + tIgn * 0.3f * spinSign;
                Vector3 p = center + new Vector3(Mathf.Cos(ang) * ringR, 0f, Mathf.Sin(ang) * ringR);
                Put(dustV, dustC, q, p, rs, rc, a * fade, right, up);
            }
        }

        // ---- 4. The corona ----------------------------------------------------------------------
        // The star's radius on screen right now: the forming star grows on the curve GenesisSequence
        // uses (ApplyStar); the real one is full size. Floored on screen, so the tiny star of the wide
        // shot still wears a halo.
        float k2 = ignitedAt >= 0f ? 1f : starK;
        float rc0 = rStar * Mathf.Lerp(0.04f, 1f, 1f - (1f - k2) * (1f - k2));
        float rcS = Mathf.Max(rc0, 7f * u);
        float coronaA = (ignitedAt >= 0f ? 1f : 0.3f + 0.7f * k2 * k2) * fade;
        Color coronaCol = Color.Lerp(starColor, Color.white, 0.25f);
        // Drawn on a plane just in front of the star, not through its centre: through the centre, the
        // sphere's near half would hide the limb glow from the depth test.
        Vector3 coronaAt = center - cam.transform.forward * (rc0 * 1.05f);
        PutRot(coronaV, coronaC, 0, coronaAt, rcS * CoronaScale, rcS * CoronaScale, clock * 0.05f * spinSign,
               coronaCol, coronaA, right, up);

        // ---- 5. Glows: flash, flare, beacon, rays, clumps, glints --------------------------------
        int g = 0;
        {
            // The flash covers the swap from the forming star to the real one.
            float fa = tIgn >= 0f ? Mathf.Exp(-tIgn * 1.7f) : 0f;
            float fs = tIgn >= 0f ? rStar * (2.4f + 16f * (1f - Mathf.Exp(-tIgn * 6f))) : 0f;
            Put(glowV, glowC, g++, center, fs, Color.Lerp(Color.white, starColor, 0.25f), fa * fade, right, up);

            // A slower corona flare under it; before ignition, a protostar glow that brightens.
            float pa = tIgn >= 0f ? 0.6f * Mathf.Exp(-tIgn * 0.7f) : 0.08f + 0.3f * starK * starK;
            Put(glowV, glowC, g++, center, rStar * (tIgn >= 0f ? 6f : 3f + 2f * starK), Color.Lerp(inner, starColor, 0.5f), pa * fade, right, up);

            // Once the shot is wide: a beacon, so the star is the brightest thing in the disc.
            Put(glowV, glowC, g++, center, Mathf.Max(rStar * 2.2f, 26f * u), Color.Lerp(starColor, Color.white, 0.4f),
                0.55f * spread * fade, right, up);

            // Streamers: slow, breathing rays out of the limb.
            float rayA = 0.10f * coronaA;
            for (int i = 0; i < RayCount; i++)
            {
                float ang = rayAng[i] + clock * 0.04f * spinSign;
                float len = rcS * (1.3f + 0.8f * Mathf.Sin(clock * 0.7f + rayPhase[i]));
                Vector3 ax = right * Mathf.Cos(ang) + up * Mathf.Sin(ang);
                Vector3 p = coronaAt + ax * (rcS * 0.85f + len * 0.45f);
                PutRot(glowV, glowC, g++, p, len * 0.6f, rcS * 0.14f, ang, coronaCol, rayA, right, up);
            }
        }
        for (int i = 0; i < worlds.Count && g < MaxGlows; i++)
        {
            var w = worlds[i];
            float a = 0f, s = 0f;
            Vector3 p = center;
            if (w.started && w.t != null)
            {
                float k = (clock - w.startAt) / w.grow;
                // Up fast, hold while the world grows inside it, then gone as the world stands lit.
                a = Mathf.Clamp01(k / 0.18f) * (1f - SmoothStep(0.55f, 1.3f, k));
                float open = 1f - Mathf.Clamp01(k);
                s = Mathf.Max(w.radius * (1.7f + 7f * open), u * (12f + 34f * open));
                p = w.t.position;
            }
            Put(glowV, glowC, g++, p, s, new Color(1f, 0.74f, 0.46f), a * fade, right, up);
        }
        for (int i = 0; i < glints.Count && g < MaxGlows; i++)
        {
            var t = glints[i];
            float k = smallsAt >= 0f ? (clock - smallsAt) / 2.0f - glintPhase[i] * 0.5f : -1f;
            float a = k > 0f && k < 1f ? Mathf.Sin(k * Mathf.PI) : 0f;
            float s = t != null ? Mathf.Max(Mathf.Max(t.lossyScale.x * 2.5f, sysR * 0.012f), 8f * u) : 0f;
            Put(glowV, glowC, g++, t != null ? t.position : center, s, accent, a * 0.85f * fade, right, up);
        }
        for (; g < MaxGlows; g++) Put(glowV, glowC, g, center, 0f, Color.clear, 0f, right, up);

        dustMesh.SetVertices(dustV);
        dustMesh.SetColors(dustC);
        glowMesh.SetVertices(glowV);
        glowMesh.SetColors(glowC);
        coronaMesh.SetVertices(coronaV);
        coronaMesh.SetColors(coronaC);
    }

    /// The nebula-phase radius of grain i at the current star progress: a wide cloud collapsing onto a
    /// hot ring round the star, and pushed back out for a moment by the ignition.
    float RadiusPhaseA(int i)
    {
        float k = starK;
        float e = k * k * (3f - 2f * k);
        float r = Mathf.Lerp(rNeb * (0.22f + 0.85f * pU[i]), rStar * (1.35f + 2.6f * pU[i]), e);
        if (ignitedAt >= 0f)
        {
            float t = clock - ignitedAt;
            r *= 1f + 0.9f * (1f - Mathf.Exp(-t * 4f)) * Mathf.Exp(-t * 0.9f) + 0.35f * (1f - Mathf.Exp(-t * 1.2f));
        }
        return r;
    }

    static void Put(Vector3[] v, Color32[] c, int quad, Vector3 p, float size, Color col, float alpha,
                    Vector3 right, Vector3 up)
    {
        int b = quad * 4;
        if (alpha <= 0.002f || size <= 0f)
        {
            v[b] = v[b + 1] = v[b + 2] = v[b + 3] = p;
            c[b] = c[b + 1] = c[b + 2] = c[b + 3] = default;
            return;
        }
        Vector3 rx = right * size, uy = up * size;
        v[b] = p - rx - uy; v[b + 1] = p + rx - uy; v[b + 2] = p + rx + uy; v[b + 3] = p - rx + uy;
        var cc = new Color32((byte)(Mathf.Clamp01(col.r) * 255f), (byte)(Mathf.Clamp01(col.g) * 255f),
                             (byte)(Mathf.Clamp01(col.b) * 255f), (byte)(Mathf.Clamp01(alpha) * 255f));
        c[b] = c[b + 1] = c[b + 2] = c[b + 3] = cc;
    }

    /// A quad turned by `ang` in the screen plane, `halfA` along that direction and `halfB` across it.
    static void PutRot(Vector3[] v, Color32[] c, int quad, Vector3 p, float halfA, float halfB, float ang,
                       Color col, float alpha, Vector3 right, Vector3 up)
    {
        int b = quad * 4;
        if (alpha <= 0.002f || halfA <= 0f || halfB <= 0f)
        {
            v[b] = v[b + 1] = v[b + 2] = v[b + 3] = p;
            c[b] = c[b + 1] = c[b + 2] = c[b + 3] = default;
            return;
        }
        float cs = Mathf.Cos(ang), sn = Mathf.Sin(ang);
        Vector3 ax = (right * cs + up * sn) * halfA, ay = (up * cs - right * sn) * halfB;
        v[b] = p - ax - ay; v[b + 1] = p + ax - ay; v[b + 2] = p + ax + ay; v[b + 3] = p - ax + ay;
        var cc = new Color32((byte)(Mathf.Clamp01(col.r) * 255f), (byte)(Mathf.Clamp01(col.g) * 255f),
                             (byte)(Mathf.Clamp01(col.b) * 255f), (byte)(Mathf.Clamp01(alpha) * 255f));
        c[b] = c[b + 1] = c[b + 2] = c[b + 3] = cc;
    }

    /// The corona: transparent over the middle of the disc, brightening into the limb (at 1/CoronaScale of
    /// the half-size), then a hot inner halo and a long soft skirt, gently lumpy round the rim so its
    /// slow turn is visible. Built once, shared by every film.
    static Texture2D CoronaTexture()
    {
        if (coronaTex != null) return coronaTex;
        const int N = 128;
        coronaTex = new Texture2D(N, N, TextureFormat.RGBA32, false) { name = "GenesisCorona", wrapMode = TextureWrapMode.Clamp };
        var px = new Color32[N * N];
        float rl = 1f / CoronaScale;
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float dx = (x + 0.5f) / N * 2f - 1f, dy = (y + 0.5f) / N * 2f - 1f;
                float r = Mathf.Sqrt(dx * dx + dy * dy);
                float th = Mathf.Atan2(dy, dx);
                float a;
                if (r < rl)
                {
                    float t = Mathf.Clamp01((r - rl * 0.62f) / (rl * 0.38f));
                    a = 0.55f * t * t * t;                      // limb glow, just inside the edge
                }
                else
                {
                    float d = r - rl;
                    float lump = 0.82f + 0.18f * Mathf.Sin(th * 5f + 1.3f) * Mathf.Sin(th * 3f - 0.4f);
                    a = (0.9f * Mathf.Exp(-d * 11f) + 0.32f * Mathf.Exp(-d * 3.2f) * lump);
                }
                a *= 1f - SmoothStep(0.86f, 1f, r);
                px[y * N + x] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(a) * 255f));
            }
        coronaTex.SetPixels32(px);
        coronaTex.Apply(false, true);
        return coronaTex;
    }

    static float EaseOut(float k) => 1f - (1f - k) * (1f - k) * (1f - k);
    static float Sq(float x) => x * x;
    static float SmoothStep(float a, float b, float x)
    {
        float t = Mathf.Clamp01((x - a) / Mathf.Max(0.0001f, b - a));
        return t * t * (3f - 2f * t);
    }

    // xorshift32 — the film's own stream, so nothing here touches UnityEngine.Random.
    uint NextU() { rng ^= rng << 13; rng ^= rng >> 17; rng ^= rng << 5; return rng; }
    float Next01() => (NextU() & 0xFFFFFF) / 16777216f;

    void OnDestroy()
    {
        if (dustMesh != null) Destroy(dustMesh);
        if (glowMesh != null) Destroy(glowMesh);
        if (coronaMesh != null) Destroy(coronaMesh);
        if (dustMat != null) Destroy(dustMat);
        if (glowMat != null) Destroy(glowMat);
        if (coronaMat != null) Destroy(coronaMat);
    }
}
