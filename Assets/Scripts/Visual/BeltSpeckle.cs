using UnityEngine;
using UnityEngine.Rendering;

// ============================================================================================
// BELT SPECKLE (2026-12-18, Q9: "the belt visual should show asteroids throughout the whole belt")
//
// The far half of a star belt. RockField/DebrisRenderer draw real 3D rocks only inside a window round
// the camera, and RingVisual's dust band is deliberately faint, so from the system view a belt was an
// empty orbit with a few labelled asteroids on it. This lays a few thousand small rock SPECKS through the
// whole belt, placed by the zone's own density profile (RingRules.BeltDensity, so gaps and dense lanes
// match the rocks), each a camera-facing quad that never shrinks under ~1.5 px and is lit by the star.
// They fade out near the camera exactly where DebrisRenderer's rocks fade in (its FadeStart..FadeEnd),
// so flying in, the specks become rocks.
//
// One mesh and one draw per belt; built once per zone shape; child of the belt's RingVisual, whose
// transform already follows the belt's centre and spin. Shader: Resources/Shaders/BeltSpeckle.
// ============================================================================================
[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
public class BeltSpeckle : MonoBehaviour
{
    const int SpecksBase = 5000;

    static Shader shader;
    static bool looked;
    static readonly int SunPosId = Shader.PropertyToID("_SunPos");
    static readonly int NearFadeId = Shader.PropertyToID("_NearFade");
    static readonly int ColorId = Shader.PropertyToID("_Color");

    DebrisZone zone;
    MeshFilter mf; MeshRenderer mr; Material mat;
    float builtInner = -1f, builtOuter = -1f;

    public static BeltSpeckle Attach(Transform beltVisual)
    {
        var go = new GameObject("BeltSpeckle");
        go.transform.SetParent(beltVisual, false);
        return go.AddComponent<BeltSpeckle>();
    }

    void Awake()
    {
        mf = GetComponent<MeshFilter>();
        mr = GetComponent<MeshRenderer>();
        mr.shadowCastingMode = ShadowCastingMode.Off;
        mr.receiveShadows = false;
        mr.lightProbeUsage = LightProbeUsage.Off;
        mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
        mr.enabled = false;
    }

    void OnDestroy()
    {
        if (mat != null) Destroy(mat);
        if (mf != null && mf.sharedMesh != null) Destroy(mf.sharedMesh);
    }

    /// Called by the owning RingVisual each frame with its zone (null or hidden = off).
    public void Tick(DebrisZone z, StarSystemData sys)
    {
        if (z == null || z.IsRing || GraphicsQuality.D.shaderComplexity <= 0) { mr.enabled = false; return; }
        if (!EnsureMaterial()) { mr.enabled = false; return; }
        if (zone != z || mf.sharedMesh == null || Mathf.Abs(builtInner - z.inner) > 1e-3f || Mathf.Abs(builtOuter - z.outer) > 1e-3f)
        {
            zone = z;
            Rebuild();
        }
        Vector4 sun = Vector4.zero;
        if (sys?.pivot != null) { Vector3 p = sys.pivot.position; sun = new Vector4(p.x, p.y, p.z, 1f); }
        mat.SetVector(SunPosId, sun);
        mat.SetVector(NearFadeId, DebrisRenderer.Enabled && DebrisRenderer.Instance != null
            ? new Vector4(DebrisRenderer.FadeStart, DebrisRenderer.FadeEnd, 0f, 0f)
            : new Vector4(-2f, -1f, 0f, 0f));
        mat.SetColor(ColorId, z.color);
        mr.enabled = true;
    }

    bool EnsureMaterial()
    {
        if (mat != null) return true;
        if (!looked)
        {
            looked = true;
            shader = Resources.Load<Shader>("Shaders/BeltSpeckle");
            if (shader == null) Debug.LogWarning("BeltSpeckle: Resources/Shaders/BeltSpeckle missing - belts show no far specks.");
        }
        if (shader == null || !shader.isSupported) return false;
        mat = new Material(shader) { name = "BeltSpeckle" };
        mr.sharedMaterial = mat;
        return true;
    }

    void Rebuild()
    {
        builtInner = zone.inner; builtOuter = zone.outer;
        if (mf.sharedMesh != null) Destroy(mf.sharedMesh);

        float density = Mathf.Clamp(GraphicsQuality.D.beltDensity, 0.25f, 2f);
        int want = Mathf.RoundToInt(SpecksBase * density);
        var rng = new System.Random((int)(zone.seed ^ 0x5bd1e995u));
        var pos = new Vector3[want * 4];
        var uv0 = new Vector2[want * 4];
        var uv1 = new Vector4[want * 4];
        var idx = new int[want * 6];
        int n = 0, tries = 0;
        float inner = zone.inner, outer = zone.outer, thick = Mathf.Max(0.05f, zone.halfThick);
        while (n < want && tries < want * 8)
        {
            tries++;
            float r = Mathf.Lerp(inner, outer, (float)rng.NextDouble());
            if ((float)rng.NextDouble() > zone.Density(r)) continue;     // the belt's own lanes and gaps
            float a = (float)(rng.NextDouble() * Mathf.PI * 2.0);
            // Thicker in the middle of the belt's height: sum of two uniforms.
            float y = ((float)rng.NextDouble() + (float)rng.NextDouble() - 1f) * thick;
            var c = new Vector3(Mathf.Cos(a) * r, y, Mathf.Sin(a) * r);
            // Real size, world units: mostly small, a few big (power law).
            float u = (float)rng.NextDouble();
            float size = Mathf.Lerp(0.05f, 0.45f, u * u * u);
            float shade = 0.55f + 0.45f * (float)rng.NextDouble();
            float tint = (float)rng.NextDouble();
            for (int k = 0; k < 4; k++)
            {
                pos[n * 4 + k] = c;
                uv0[n * 4 + k] = new Vector2((k & 1) == 0 ? -1f : 1f, (k & 2) == 0 ? -1f : 1f);
                uv1[n * 4 + k] = new Vector4(size, shade, tint, (float)rng.NextDouble());
            }
            int v = n * 4, i6 = n * 6;
            idx[i6] = v; idx[i6 + 1] = v + 2; idx[i6 + 2] = v + 1;
            idx[i6 + 3] = v + 1; idx[i6 + 4] = v + 2; idx[i6 + 5] = v + 3;
            n++;
        }
        System.Array.Resize(ref pos, n * 4); System.Array.Resize(ref uv0, n * 4);
        System.Array.Resize(ref uv1, n * 4); System.Array.Resize(ref idx, n * 6);
        var m = new Mesh { name = "BeltSpecks", indexFormat = n * 4 > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
        m.vertices = pos; m.uv = uv0; m.SetUVs(1, uv1); m.triangles = idx;
        // Quads grow in the vertex shader: pad the bounds so they are never culled at the belt's edge.
        float R = outer + 2f;
        m.bounds = new Bounds(Vector3.zero, new Vector3(R * 2f, thick * 2f + 4f, R * 2f));
        mf.sharedMesh = m;
    }
}
