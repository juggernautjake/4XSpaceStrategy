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
    const int Variants = 4;
    const int Chunk = 1023;

    static readonly PerfSection Perf = PerfProbe.Section("DebrisRenderer.LateUpdate");

    Mesh[] meshes;
    Material mat;
    MaterialPropertyBlock mpb;
    readonly List<Matrix4x4>[] batches = new List<Matrix4x4>[Variants];
    readonly RockField.Rock[] cellBuf = new RockField.Rock[RockField.CoverTries + RockField.DustMaxTries + 4];
    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly int ColorId = Shader.PropertyToID("_Color");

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
        for (int i = 0; i < Variants; i++) batches[i] = new List<Matrix4x4>(512);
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
            meshes = new Mesh[Variants];
            for (int i = 0; i < Variants; i++) meshes[i] = RockMesh.Build(0x5EEDu + (uint)i * 7919u);
        }
        if (mat == null)
        {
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

            for (int v = 0; v < Variants; v++) batches[v].Clear();
            Matrix4x4 l2w = Matrix4x4.TRS(z.center, z.rot, Vector3.one);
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
                        // A stable orientation from the hash, plus a slow tumble.
                        var q = Quaternion.Euler((h & 0x3FF) * 0.352f, ((h >> 10) & 0x3FF) * 0.352f, ((h >> 20) & 0x3FF) * 0.352f);
                        float tumble = (((h >> 3) & 0xFF) / 255f - 0.5f) * 24f;
                        q = Quaternion.AngleAxis(t * tumble, new Vector3(0.3f, 1f, 0.2f)) * q;
                        // Slightly elongated, per rock.
                        float e = 1f + ((h >> 12) & 0x7F) / 127f * 0.6f;
                        Vector3 s = new Vector3(rk.r * e, rk.r, rk.r * (2f - e * 0.5f)) * f;
                        batches[(int)(h % Variants)].Add(l2w * Matrix4x4.TRS(rk.p, q, s));
                        budget--;
                    }
                }

            // One colour per zone; draw every variant.
            Color col = z.color * (z.IsRing ? 0.78f : 0.7f); col.a = 1f;
            mpb.SetColor(BaseColorId, col);
            mpb.SetColor(ColorId, col);
            var rp = new RenderParams(mat)
            {
                shadowCastingMode = ShadowCastingMode.Off,
                receiveShadows = false,
                matProps = mpb,
                layer = gameObject.layer,
                worldBounds = new Bounds(z.ToWorld(new Vector3(c.x, 0f, c.z)), Vector3.one * (window * 2f + 8f)),
            };
            for (int v = 0; v < Variants; v++)
            {
                var list = batches[v];
                for (int start = 0; start < list.Count; start += Chunk)
                    Graphics.RenderMeshInstanced(rp, meshes[v], 0, list, Mathf.Min(Chunk, list.Count - start), start);
                LastDrawn += list.Count;
            }
        }
    }
}

/// Low-poly rocks: an icosphere (one subdivision, 80 faces) pushed in and out by hashed noise, with
/// flat-ish normals so the facets catch the light. Built once per variant.
public static class RockMesh
{
    public static Mesh Build(uint seed)
    {
        // Icosahedron.
        float t = (1f + Mathf.Sqrt(5f)) * 0.5f;
        var v = new List<Vector3>
        {
            new Vector3(-1, t, 0), new Vector3(1, t, 0), new Vector3(-1, -t, 0), new Vector3(1, -t, 0),
            new Vector3(0, -1, t), new Vector3(0, 1, t), new Vector3(0, -1, -t), new Vector3(0, 1, -t),
            new Vector3(t, 0, -1), new Vector3(t, 0, 1), new Vector3(-t, 0, -1), new Vector3(-t, 0, 1),
        };
        int[] f =
        {
            0,11,5, 0,5,1, 0,1,7, 0,7,10, 0,10,11, 1,5,9, 5,11,4, 11,10,2, 10,7,6, 7,1,8,
            3,9,4, 3,4,2, 3,2,6, 3,6,8, 3,8,9, 4,9,5, 2,4,11, 6,2,10, 8,6,7, 9,8,1,
        };
        for (int i = 0; i < v.Count; i++) v[i] = v[i].normalized;

        // One subdivision.
        var mid = new Dictionary<long, int>();
        var faces = new List<int>();
        int Mid(int a, int b)
        {
            long k = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
            if (mid.TryGetValue(k, out int idx)) return idx;
            v.Add(((v[a] + v[b]) * 0.5f).normalized);
            mid[k] = v.Count - 1;
            return v.Count - 1;
        }
        for (int i = 0; i < f.Length; i += 3)
        {
            int a = f[i], b = f[i + 1], c = f[i + 2];
            int ab = Mid(a, b), bc = Mid(b, c), ca = Mid(c, a);
            faces.AddRange(new[] { a, ab, ca, b, bc, ab, c, ca, bc, ab, bc, ca });
        }

        // Lumps: a few hashed bumps.
        uint s = seed;
        var bumps = new Vector3[5];
        var amp = new float[5];
        for (int i = 0; i < bumps.Length; i++)
        {
            bumps[i] = new Vector3(DebrisHash.U01(ref s) - 0.5f, DebrisHash.U01(ref s) - 0.5f, DebrisHash.U01(ref s) - 0.5f).normalized;
            amp[i] = (DebrisHash.U01(ref s) - 0.45f) * 0.5f;
        }
        for (int i = 0; i < v.Count; i++)
        {
            float k = 1f;
            for (int j = 0; j < bumps.Length; j++) k += amp[j] * Mathf.Max(0f, Vector3.Dot(v[i], bumps[j])) * Mathf.Max(0f, Vector3.Dot(v[i], bumps[j]));
            k += (DebrisHash.U01(ref s) - 0.5f) * 0.12f;
            v[i] *= Mathf.Max(0.55f, k);
        }

        // Faceted: unshared vertices per face.
        var pos = new Vector3[faces.Count];
        var tri = new int[faces.Count];
        for (int i = 0; i < faces.Count; i += 3)
        {
            Vector3 a = v[faces[i]], b = v[faces[i + 1]], c = v[faces[i + 2]];
            // Unity's front face is the one whose cross(b - a, c - a) points at the viewer: make every
            // face point outward whatever winding the table above used.
            if (Vector3.Dot(Vector3.Cross(b - a, c - a), a + b + c) < 0f) { var tmp = b; b = c; c = tmp; }
            pos[i] = a; pos[i + 1] = b; pos[i + 2] = c;
            tri[i] = i; tri[i + 1] = i + 1; tri[i + 2] = i + 2;
        }
        var m = new Mesh { name = "DebrisRock" };
        m.vertices = pos;
        m.triangles = tri;
        m.RecalculateNormals();
        m.RecalculateBounds();
        m.UploadMeshData(true);
        return m;
    }
}
