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
// HOW IT DRAWS. Two meshes of camera-facing quads rebuilt in place each frame (no allocation after
// Begin): one for the dust at ordinary brightness, one for the glows with an HDR colour so they cross
// bloom's threshold. FX/Additive, ZWrite off, so the dust is hidden behind a world and never hides one.
// Nothing here is saved, owned by the galaxy, or seen by any other system; the sequence destroys it.
// ============================================================================================
public class GenesisFx : MonoBehaviour
{
    // ---- Budget ----------------------------------------------------------------------------------
    const int CloudCount = 12;    // big soft nebula puffs (phase 1 only)
    const int DustCount = 900;    // the matter itself
    const int RingCount = 96;     // the ignition shock ring
    const int MaxGlows = 64;      // flash, flare, planet clumps, glints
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
    Mesh dustMesh, glowMesh;
    Material dustMat, glowMat;
    Vector3[] dustV, glowV;
    Color32[] dustC, glowC;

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
        int room = MaxGlows - 2 - Mathf.Min(worlds.Count, 32);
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
        for (int i = 0; i < CloudCount; i++)
        {
            cloudAng[i] = Next01() * 6.283f;
            cloudR[i] = Mathf.Lerp(0.15f, 0.75f, Next01());
            cloudS[i] = Mathf.Lerp(0.45f, 0.95f, Next01());
            cloudMix[i] = Next01();
        }

        var shader = FxKit.AdditiveShader();
        var tex = SpaceMaterials.SoftDot();
        dustMat = new Material(shader) { name = "GenesisDust", mainTexture = tex };
        dustMat.SetColor(FxKit.ColorId, new Color(1.35f, 1.35f, 1.35f, 1f));
        glowMat = new Material(shader) { name = "GenesisGlow", mainTexture = tex };
        // HDR: above PostFxController's bloom threshold, so the flash and the clumps actually glow.
        glowMat.SetColor(FxKit.ColorId, new Color(4.2f, 4.2f, 4.2f, 1f));

        dustMesh = MakeMesh("GenesisDustMesh", DustQuads, out dustV, out dustC);
        glowMesh = MakeMesh("GenesisGlowMesh", MaxGlows, out glowV, out glowC);
        MakeRenderer("Dust", dustMesh, dustMat);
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
        // being culled by bounds that were computed when every quad sat at the origin.
        m.bounds = new Bounds(Vector3.zero, Vector3.one * 1e6f);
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
    }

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

        float fade = fadeAt < 0f ? 1f : 1f - Mathf.Clamp01((clock - fadeAt) / FadeSeconds);
        float tIgn = ignitedAt >= 0f ? clock - ignitedAt : -1f;

        int q = 0;

        // ---- 1. Nebula puffs ---------------------------------------------------------------------
        {
            float k = starK;
            // Fade with the collapse, and gone a beat after ignition.
            float a = Mathf.Lerp(0.16f, 0.05f, k) * (tIgn < 0f ? 1f : Mathf.Clamp01(1f - tIgn / 1.2f));
            if (hasSystem) a = 0f;
            for (int i = 0; i < CloudCount; i++, q++)
            {
                cloudAng[i] += dt * spinSign * (0.05f + 0.25f * k);
                float r = rNeb * cloudR[i] * (1f - 0.75f * k);
                Vector3 p = center + new Vector3(Mathf.Cos(cloudAng[i]) * r, r * 0.25f * Mathf.Sin(cloudAng[i] * 0.7f), Mathf.Sin(cloudAng[i]) * r);
                Color c = Color.Lerp(PalOuter[palette], PalAccent[palette], cloudMix[i]);
                Put(dustV, dustC, q, p, rNeb * cloudS[i] * (1f - 0.55f * k), c, a * fade, right, up);
            }
        }

        // ---- 2. Dust -----------------------------------------------------------------------------
        float spread = hasSystem ? EaseOut(Mathf.Clamp01((clock - systemAt) / DiscSpreadSeconds)) : 0f;
        float looseFade = smallsAt < 0f ? 1f : 1f - Mathf.Clamp01((clock - smallsAt) / 2.2f);
        Color outer = PalOuter[palette], inner = Color.Lerp(PalInner[palette], starColor, 0.35f), accent = PalAccent[palette];

        for (int i = 0; i < DustCount; i++, q++)
        {
            float r, y, alpha, size;
            Color col;
            Vector3 p;

            if (!hasSystem)
            {
                r = RadiusPhaseA(i);
                float k = starK;
                y = pH[i] * r * Mathf.Lerp(0.55f, 0.07f, k);
                float omega = (0.22f + 1.5f * k * (1.1f - pU[i])) * spinSign;
                pAng[i] += omega * dt;
                p = center + new Vector3(Mathf.Cos(pAng[i]) * r, y, Mathf.Sin(pAng[i]) * r);
                float hot = k * (1f - pU[i]);
                col = Color.Lerp(Color.Lerp(outer, accent, pMix[i] * 0.5f), inner, hot);
                alpha = 0.10f + 0.30f * k + 0.25f * hot;
                if (tIgn >= 0f) alpha += 0.5f * Mathf.Exp(-tIgn * 2.5f);   // lit by the flash
                size = Mathf.Lerp(rNeb * 0.045f, rStar * 0.35f, k) * pSize[i];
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
                alpha = Mathf.Lerp(0.42f, 0.20f, rf);
                size = Mathf.Lerp(sysR * 0.016f, sysR * 0.030f, rf) * pSize[i];

                if (lane >= 0 && lane < worlds.Count && worlds[lane].started && worlds[lane].t != null)
                {
                    // ACCRETION: the lane drains into its world, swirling in as it goes.
                    var w = worlds[lane];
                    float a = Mathf.Clamp01((clock - w.startAt) / (w.grow * 0.85f));
                    float swirlR = w.radius * 3.2f * (1f - a);
                    float sa = pAng[i] * 3f + a * 9f * spinSign;
                    Vector3 wp = w.t.position + new Vector3(Mathf.Cos(sa) * swirlR, 0f, Mathf.Sin(sa) * swirlR);
                    float e = a * a * (3f - 2f * a);
                    p = Vector3.Lerp(p, wp, e);
                    alpha = Mathf.Lerp(alpha, 0.9f, e) * (1f - SmoothStep(0.72f, 1f, a));
                    size *= 1f - 0.65f * e;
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
            float a = on ? 0.75f * Sq(1f - tIgn / 2.4f) : 0f;
            Color rc = Color.Lerp(Color.white, starColor, 0.45f);
            for (int i = 0; i < RingCount; i++, q++)
            {
                float ang = i * (6.2831853f / RingCount) + tIgn * 0.3f * spinSign;
                Vector3 p = center + new Vector3(Mathf.Cos(ang) * ringR, 0f, Mathf.Sin(ang) * ringR);
                Put(dustV, dustC, q, p, rNeb * 0.05f, rc, a * fade, right, up);
            }
        }

        // ---- 4. Glows: the flash, the flare, the clumps, the glints ------------------------------
        int g = 0;
        {
            // The flash covers the swap from the forming star to the real one.
            float fa = tIgn >= 0f ? Mathf.Exp(-tIgn * 1.7f) : 0f;
            float fs = tIgn >= 0f ? rStar * (2.4f + 16f * (1f - Mathf.Exp(-tIgn * 6f))) : 0f;
            Put(glowV, glowC, g++, center, fs, Color.Lerp(Color.white, starColor, 0.25f), fa * fade, right, up);

            // A slower corona flare under it; before ignition, a dim protostar glow that brightens.
            float pa = tIgn >= 0f ? 0.55f * Mathf.Exp(-tIgn * 0.7f) : 0.12f * starK * starK;
            Put(glowV, glowC, g++, center, rStar * (tIgn >= 0f ? 6f : 3f + 2f * starK), Color.Lerp(inner, starColor, 0.5f), pa * fade, right, up);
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
                s = w.radius * (1.7f + 7f * (1f - Mathf.Clamp01(k)));
                p = w.t.position;
            }
            Put(glowV, glowC, g++, p, s, new Color(1f, 0.74f, 0.46f), a * 0.85f * fade, right, up);
        }
        for (int i = 0; i < glints.Count && g < MaxGlows; i++)
        {
            var t = glints[i];
            float k = smallsAt >= 0f ? (clock - smallsAt) / 2.0f - glintPhase[i] * 0.5f : -1f;
            float a = k > 0f && k < 1f ? Mathf.Sin(k * Mathf.PI) : 0f;
            float s = t != null ? Mathf.Max(t.lossyScale.x * 2.5f, sysR * 0.012f) : 0f;
            Put(glowV, glowC, g++, t != null ? t.position : center, s, accent, a * 0.7f * fade, right, up);
        }
        for (; g < MaxGlows; g++) Put(glowV, glowC, g, center, 0f, Color.clear, 0f, right, up);

        dustMesh.SetVertices(dustV);
        dustMesh.SetColors(dustC);
        glowMesh.SetVertices(glowV);
        glowMesh.SetColors(glowC);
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
        if (dustMat != null) Destroy(dustMat);
        if (glowMat != null) Destroy(glowMat);
    }
}
