using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

// ============================================================================================
// DEBRIS RENDERER (2026-12-17) — the 3D rocks of rings and belts, near the camera only
//
// The NEAR half of a ring's level of detail (RingVisual is the far half). Each frame, for every zone
// (RockField) whose rock slab comes within the WINDOW of the camera, the cells under the window are
// regenerated from their hash — cover rocks (the ones combat sees) and dust (drawn only, count scaled by
// GraphicsQuality.beltDensity) — and drawn with Graphics.RenderMeshInstanced: one draw per mesh variant
// per zone, no GameObjects, no colliders, nothing stored between frames.
//
// NO POPPING. A rock's scale eases from 0 at the window's edge to full at 70% of it, and the ring's flat
// texture fades out over the same distances in its shader (RingVisual sets _NearFade), so flying in, the
// sheet dissolves into rocks rather than swapping for them.
//
// WINDOW = WindowBase x GraphicsQuality.lodDistance world units. MaxInstances caps the total (scaled by
// beltDensity) so a camera parked in the densest part of a wide ring cannot run away with the frame.
// PerfProbe section "DebrisRenderer.LateUpdate".
//
// ROCK LOOK (2026-12-18). The meshes are AsteroidMesh's rock library (RockVariants shapes: chunky,
// elongated, flat shards, fractured blocks, cratered; 642 verts near, 162 verts for small/far rocks), and
// the material is Debris/AsteroidRock (Resources/Shaders/AsteroidRock): lit by the system's star
// (_SunPos) with a rim light, procedural object-space detail, and a per-rock palette hashed from the
// rock's place in its zone (_ZoneInv), icy past the frost line (_Ice). Falls back to URP/Lit with the
// zone colour if the shader is missing. Still one instanced draw per (variant, LOD) per zone.
// ============================================================================================
public class DebrisRenderer : MonoBehaviour
{
    public static DebrisRenderer Instance;
    public static bool Enabled = true;

    /// Radius of the rock window around the camera at lodDistance 1, world units.
    public const float WindowBase = 18f;
    /// Fraction of the window over which rocks grow in.
    const float FadeInner = 0.7f;
    const int MaxInstancesBase = 6000;
    const int Variants = AsteroidMesh.RockVariants;
    const int Lods = 2;
    /// A rock uses the near mesh while its radius over its distance is above this (~2.5 px-ish detail).
    const float NearMeshRatio = 0.035f;
    const int Chunk = 1023;

    static readonly PerfSection Perf = PerfProbe.Section("DebrisRenderer.LateUpdate");

    Mesh[] meshes;               // [lod * Variants + variant]
    Material mat;
    bool customShader;
    MaterialPropertyBlock mpb;
    readonly List<Matrix4x4>[] batches = new List<Matrix4x4>[Variants * Lods];
    readonly RockField.Rock[] cellBuf = new RockField.Rock[RockField.CoverTries + RockField.DustMaxTries + 4];
    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly int ColorId = Shader.PropertyToID("_Color");
    static readonly int ZoneInvId = Shader.PropertyToID("_ZoneInv");
    static readonly int SunPosId = Shader.PropertyToID("_SunPos");
    static readonly int IceId = Shader.PropertyToID("_Ice");

    /// Rocks drawn last frame (for the perf overlay and the doc's numbers).
    public static int LastDrawn { get; private set; }
    /// The current window radius (RingVisual fades the flat ring over the same distances).
    public static float Window => WindowBase * Mathf.Max(0.3f, GraphicsQuality.D.lodDistance);
    public static float FadeStart => Window * 0.35f;
    public static float FadeEnd => Window * 0.85f;

    public static void Create()
    {
        if (Instance != null) return;
        Instance = new GameObject("DebrisRenderer").AddComponent<DebrisRenderer>();
        DontDestroyOnLoad(Instance.gameObject);
    }

    void Awake()
    {
        Instance = this;
        for (int i = 0; i < batches.Length; i++) batches[i] = new List<Matrix4x4>(256);
        mpb = new MaterialPropertyBlock();
        GraphicsQuality.Changed += OnQualityChanged;
    }

    void OnDestroy()
    {
        GraphicsQuality.Changed -= OnQualityChanged;
        if (Instance == this) Instance = null;
    }

    // Nothing is baked against the dials (every frame reads them), so a change needs no rebuild; the
    // subscription is here so a future cache (or the ring textures) has one place to hook.
    void OnQualityChanged() { }

    void EnsureAssets()
    {
        if (meshes == null)
        {
            meshes = new Mesh[Variants * Lods];
            for (int l = 0; l < Lods; l++)
                for (int i = 0; i < Variants; i++) meshes[l * Variants + i] = AsteroidMesh.Rock(i, l);
        }
        if (mat == null)
        {
            var rock = Resources.Load<Shader>("Shaders/AsteroidRock");
            if (rock != null && rock.isSupported)
            {
                mat = new Material(rock) { name = "DebrisAsteroidRock", enableInstancing = true };
                customShader = true;
                return;
            }
            customShader = false;
            var sh = Shader.Find("Universal Render Pipeline/Lit");
            if (sh == null) sh = Shader.Find("Universal Render Pipeline/Simple Lit");
            if (sh == null) return;
            mat = new Material(sh) { name = "DebrisRock", enableInstancing = true };
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0.08f);
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 0f);
        }
    }

    void LateUpdate()
    {
        LastDrawn = 0;
        if (!Enabled) return;
        var cam = Camera.main;
        if (cam == null) return;
        using var perf = Perf.Measure();
        RockField.EnsureFrame(late: true);
        var zones = RockField.Zones;
        if (zones.Count == 0) return;
        EnsureAssets();
        if (mat == null) return;

        var dials = GraphicsQuality.D;
        float window = Window;
        float fadeIn = window * FadeInner;
        int dustTries = Mathf.Clamp(Mathf.RoundToInt(RockField.DustPerCell * dials.beltDensity), 0, RockField.DustMaxTries);
        int budget = Mathf.RoundToInt(MaxInstancesBase * Mathf.Clamp(dials.beltDensity, 0.3f, 2f));
        Vector3 camW = cam.transform.position;
        float t = Time.time;

        for (int zi = 0; zi < zones.Count && budget > 0; zi++)
        {
            var z = zones[zi];
            if (!z.live) continue;
            Vector3 c = z.ToLocal(camW);
            if (Mathf.Abs(c.y) - z.halfThick > window) continue;
            float cr = Mathf.Sqrt(c.x * c.x + c.z * c.z);
            if (cr + window < z.inner || cr - window > z.outer) continue;
            if (!z.Visible()) continue;

            for (int v = 0; v < batches.Length; v++) batches[v].Clear();
            // In the main camera's render frame (RenderOrigin; unchanged unless the surface view is up).
            Matrix4x4 l2w = Matrix4x4.TRS(RenderOrigin.ToRender(z.center), z.rot, Vector3.one);
            float reach = window + RockField.Cell;
            int x0 = Mathf.FloorToInt((c.x - window) / RockField.Cell), x1 = Mathf.FloorToInt((c.x + window) / RockField.Cell);
            int z0 = Mathf.FloorToInt((c.z - window) / RockField.Cell), z1 = Mathf.FloorToInt((c.z + window) / RockField.Cell);

            for (int ix = x0; ix <= x1 && budget > 0; ix++)
                for (int iz = z0; iz <= z1 && budget > 0; iz++)
                {
                    float ccx = (ix + 0.5f) * RockField.Cell - c.x, ccz = (iz + 0.5f) * RockField.Cell - c.z;
                    if (ccx * ccx + ccz * ccz > reach * reach) continue;
                    int n = RockField.CoverRocks(z, ix, iz, cellBuf, 0);
                    n = RockField.DustRocks(z, ix, iz, dustTries, cellBuf, n);
                    for (int i = 0; i < n && budget > 0; i++)
                    {
                        var rk = cellBuf[i];
                        float d = Vector3.Distance(rk.p, c);
                        if (d >= window) continue;
                        float f = d <= fadeIn ? 1f : 1f - Mathf.SmoothStep(0f, 1f, (d - fadeIn) / (window - fadeIn));
                        if (f <= 0.01f) continue;
                        uint h = rk.h;
                        // A stable orientation from the hash, plus a slow tumble about the rock's own
                        // hashed axis (small rocks turn a little faster).
                        var q = Quaternion.Euler((h & 0x3FF) * 0.352f, ((h >> 10) & 0x3FF) * 0.352f, ((h >> 20) & 0x3FF) * 0.352f);
                        float tumble = (((h >> 3) & 0xFF) / 255f - 0.5f) * 24f / Mathf.Sqrt(Mathf.Max(0.05f, rk.r * 2f));
                        var axis = new Vector3(((h >> 5) & 0x1F) - 15.5f, 12f, ((h >> 15) & 0x1F) - 15.5f);
                        q = Quaternion.AngleAxis(t * tumble, axis) * q;
                        // The library carries the shape; a light per-rock stretch keeps two rocks of one
                        // variant from looking like twins.
                        float e = 1f + (((h >> 12) & 0x7F) / 127f - 0.5f) * 0.3f;
                        Vector3 s = new Vector3(rk.r * e, rk.r, rk.r / e) * f;
                        int lod = rk.r > NearMeshRatio * d ? 0 : 1;
                        batches[lod * Variants + (int)(DebrisHash.Mix(h ^ 0x51u) % (uint)Variants)].Add(l2w * Matrix4x4.TRS(rk.p, q, s));
                        budget--;
                    }
                }

            // Per zone: colour, frame (for the shader's per-rock hash), star, ice; draw every variant.
            if (customShader)
            {
                Color tint = z.color; tint.a = 1f;
                mpb.SetColor(BaseColorId, tint);
                mpb.SetMatrix(ZoneInvId, l2w.inverse);
                Vector4 sun = Vector4.zero;
                if (z.sys?.pivot != null) { Vector3 sp = RenderOrigin.ToRender(z.sys.pivot.position); sun = new Vector4(sp.x, sp.y, sp.z, 1f); }
                mpb.SetVector(SunPosId, sun);
                mpb.SetFloat(IceId, IceOf(z));
            }
            else
            {
                Color col = z.color * (z.IsRing ? 0.78f : 0.7f); col.a = 1f;
                mpb.SetColor(BaseColorId, col);
                mpb.SetColor(ColorId, col);
            }
            var rp = new RenderParams(mat)
            {
                shadowCastingMode = ShadowCastingMode.Off,
                receiveShadows = false,
                matProps = mpb,
                layer = gameObject.layer,
                worldBounds = new Bounds(z.ToWorld(new Vector3(c.x, 0f, c.z)), Vector3.one * (window * 2f + 8f)),
            };
            for (int v = 0; v < batches.Length; v++)
            {
                var list = batches[v];
                for (int start = 0; start < list.Count; start += Chunk)
                    Graphics.RenderMeshInstanced(rp, meshes[v], 0, list, Mathf.Min(Chunk, list.Count - start), start);
                LastDrawn += list.Count;
            }
        }
    }

    /// How icy a zone's rocks are, 0..1: past the frost line (by the belt's or the ringed planet's
    /// distance), and for rings also by how pale the ring is (Saturn's are nearly pure water ice).
    static float IceOf(DebrisZone z)
    {
        var b = z.planet ?? z.beltLead;
        float frost = 0f;
        if (b != null)
        {
            float rel = WorldClassifier.RelOf(b) / WorldClassifier.FrostLineRel;
            frost = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.85f, 1.5f, rel)) * 0.85f;
        }
        if (z.IsRing)
        {
            float lum = z.color.grayscale;
            frost = Mathf.Max(frost, Mathf.Clamp01((lum - 0.6f) * 3f) * 0.6f);
        }
        return frost;
    }
}
