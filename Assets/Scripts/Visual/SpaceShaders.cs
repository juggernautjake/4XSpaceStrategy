using System.Collections.Generic;
using UnityEngine;

// The stage-4/12 LOD shaders and the small procedural textures they share (2026-12-17).
//
// Every shader is looked up the way PlanetAppearance looks up the atmosphere: Resources/Shaders first
// (so it ships in a build with no "Always Included Shaders" entry), Shader.Find second, and NULL if it is
// missing or unsupported on this GPU — every caller then keeps the old look instead of drawing pink.
public static class SpaceShaders
{
    static readonly Dictionary<string, Shader> cache = new Dictionary<string, Shader>();

    /// `file` = the name under Resources/Shaders, `shaderName` = the name in its Shader "..." line.
    public static Shader Get(string file, string shaderName)
    {
        if (cache.TryGetValue(file, out var s)) return s;
        s = Resources.Load<Shader>("Shaders/" + file);
        if (s == null) s = Shader.Find(shaderName);
        if (s != null && !s.isSupported) s = null;
        if (s == null) Debug.LogWarning("[LOD] Shader " + shaderName + " not found or unsupported; keeping the simple look.");
        cache[file] = s;
        return s;
    }

    public static Shader StarSurface => Get("StarSurface", "Space/StarSurface");
    public static Shader Corona => Get("StarCorona", "Space/Corona");
    public static Shader Starfield => Get("Starfield", "Space/Starfield");

    public static readonly int FadeId = Shader.PropertyToID("_Fade");
    public static readonly int ColorId = Shader.PropertyToID("_Color");
    public static readonly int SpaceTimeId = Shader.PropertyToID("_SpaceTime");

    // ---- The atmosphere's far stand-in: the limb shader's profile baked into a texture ----
    //
    // Seen face-on, a point at screen radius rho (as a fraction of the shell's radius) has N.V =
    // sqrt(1 - rho^2). The limb shader's brightness is pow(1 - N.V, power) * smoothstep(0, edge, N.V) +
    // haze, so baking exactly that into a disc texture gives a quad that looks like the shell — minus the
    // day/night side, which nobody can see on a world a dozen pixels across. Cached per (power, haze).
    static readonly Dictionary<int, Texture2D> limbTex = new Dictionary<int, Texture2D>();

    public static Texture2D LimbProfile(float power, float haze, float edge = 0.16f)
    {
        int key = Mathf.RoundToInt(power * 10f) * 1000 + Mathf.RoundToInt(haze * 100f);
        if (limbTex.TryGetValue(key, out var t) && t != null) return t;
        const int N = 128;
        t = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "AtmoLimb" };
        var px = new Color32[N * N];
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float u = (x + 0.5f) / N * 2f - 1f, v = (y + 0.5f) / N * 2f - 1f;
                float rho = Mathf.Sqrt(u * u + v * v);
                float a = 0f;
                if (rho < 1f)
                {
                    float ndv = Mathf.Sqrt(1f - rho * rho);
                    float e = Mathf.Clamp01(ndv / edge);
                    e = e * e * (3f - 2f * e);
                    a = (Mathf.Pow(1f - ndv, power) * e + haze) * 0.72f;   // 0.72 = the average lit side
                }
                byte b = (byte)Mathf.RoundToInt(Mathf.Clamp01(a) * 255f);
                px[y * N + x] = new Color32(255, 255, 255, b);
            }
        t.SetPixels32(px);
        t.Apply(false, true);
        limbTex[key] = t;
        return t;
    }

    // ---- A black hole's far stand-in: a warm ring with a dark middle ----
    static Texture2D holeGlow;

    public static Texture2D HoleGlow()
    {
        if (holeGlow != null) return holeGlow;
        const int N = 96;
        var t = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "HoleGlow" };
        var cols = new Color[N * N];
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float u = (x + 0.5f) / N * 2f - 1f, v = (y + 0.5f) / N * 2f - 1f;
                float r = Mathf.Sqrt(u * u + v * v);
                // A bright band at r ~ 0.33 (the photon ring + inner disc), a skirt out to the edge,
                // hot white at the ring and orange in the skirt (the disc's temperature gradient).
                float band = Mathf.Exp(-Mathf.Pow((r - 0.33f) / 0.09f, 2f));
                float skirt = Mathf.Clamp01(1f - r);
                skirt = skirt * skirt * 0.45f;
                float hole = Mathf.Clamp01((r - 0.16f) / 0.1f);
                Color c = Color.Lerp(new Color(1f, 0.55f, 0.25f), new Color(1f, 0.95f, 0.88f), Mathf.Clamp01(band));
                c.a = Mathf.Clamp01((band + skirt) * hole);
                cols[y * N + x] = c;
            }
        t.SetPixels(cols);
        t.Apply(false, true);
        holeGlow = t;
        return t;
    }

    /// A camera-facing quad child with no collider and no shadows (SpaceMaterials.Primitive + FaceCamera).
    public static GameObject Billboard(Transform parent, string name, float localSize, Material m)
    {
        var go = SpaceMaterials.Primitive(PrimitiveType.Quad, parent, name);
        go.transform.localPosition = Vector3.zero;
        go.transform.localScale = Vector3.one * localSize;
        var r = go.GetComponent<Renderer>();
        if (r != null) r.sharedMaterial = m;
        go.AddComponent<FaceCamera>();
        return go;
    }
}
