using UnityEngine;
using UnityEngine.Rendering;

// ============================================================================================
// RING VISUAL (2026-12-17) — a ring (or a star belt's dust band) from afar
//
// The FAR half of a ring's level of detail; DebrisRenderer draws the near half as 3D rocks. A flat
// annulus mesh in the ring's own frame (RockField's zone: centre, tilt, spin), textured with a strip
// baked from the SAME density function the rocks use (RingRules.DensityAt: banding, gaps, moon gaps),
// drawn by Resources/Shaders/PlanetRing.shader (lit by the star, the planet's shadow across it, no shadow
// of its own). Near the camera the shader fades the sheet out over DebrisRenderer's window, so the rocks
// take over without a pop.
//
// One GameObject per ringed planet and per belt, NOT a child of the planet (the planet spins and is
// scaled; the ring must do neither), following its zone every LateUpdate and hidden whenever the thing
// it belongs to is hidden (concealed, fogged out, another view).
// ============================================================================================
public class RingVisual : MonoBehaviour
{
    /// A star belt's far dust band is faint: the belt's rocks and its orbit line already mark it.
    public const float BeltOpacity = 0.28f;
    public const float RingOpacity = 0.92f;
    const int Segments = 160;

    CelestialBody planet;
    StarSystemData sys;
    int beltId;
    DebrisZone zone;
    MeshFilter mf;
    MeshRenderer mr;
    Material mat;
    Texture2D tex;
    float builtInner, builtOuter;
    int builtMoons = -1;

    static Shader shader;
    static bool warned;

    // ---- ring shadow on the planet (2026-12-19, GlobeSurface.SetRingShadow / PlanetSurface.shader) ----
    static readonly System.Collections.Generic.Dictionary<CelestialBody, RingVisual> byPlanet = new System.Collections.Generic.Dictionary<CelestialBody, RingVisual>();
    /// How dark the densest band's shadow is (1 = black).
    public const float ShadowStrength = 0.85f;

    /// The ring round `planet` as a shadow caster: its plane normal (world), inner and outer edge (world
    /// units from the planet's centre) and the density strip (alpha = optical depth, inner -> outer).
    public static bool ShadowFor(CelestialBody planet, out Vector3 normal, out float inner, out float outer, out Texture profile)
    {
        normal = Vector3.up; inner = outer = 0f; profile = null;
        if (planet == null || planet.ring == null || !byPlanet.TryGetValue(planet, out var rv) || rv == null) return false;
        if (rv.zone == null || rv.tex == null || rv.mf == null || rv.mf.sharedMesh == null) return false;
        normal = rv.zone.rot * Vector3.up;
        inner = rv.builtInner; outer = rv.builtOuter;
        profile = rv.tex;
        return outer > inner;
    }
    static readonly int SunPosId = Shader.PropertyToID("_SunPos");
    static readonly int PlanetPosId = Shader.PropertyToID("_PlanetPos");
    static readonly int NearFadeId = Shader.PropertyToID("_NearFade");
    static readonly int DockRId = Shader.PropertyToID("_DockR");

    /// A ring for every ringed planet, and a dust band for every belt, of this system. Call once the
    /// system's bodies have their visualObjects (SystemVisualizer.RenderSystem).
    public static void AttachAll(StarSystemData sys, Transform parent)
    {
        if (sys?.bodies == null) return;
        RockField.MarkDirty();
        var belts = new System.Collections.Generic.List<int>();
        foreach (var b in sys.bodies)
        {
            if (b == null) continue;
            if (b.ring != null && RingRules.CanHaveRing(b)) Make(parent, sys, b, 0);
            else if (b.beltId != 0 && !belts.Contains(b.beltId)) { belts.Add(b.beltId); Make(parent, sys, null, b.beltId); }
        }
    }

    static void Make(Transform parent, StarSystemData sys, CelestialBody planet, int beltId)
    {
        var go = new GameObject(planet != null ? planet.name + " Ring" : sys.name + " Belt " + beltId);
        go.transform.SetParent(parent, false);
        var rv = go.AddComponent<RingVisual>();
        rv.planet = planet; rv.sys = sys; rv.beltId = beltId;
        if (planet != null) byPlanet[planet] = rv;
        if (planet == null) rv.speck = BeltSpeckle.Attach(go.transform);   // Q9: rocks through the whole belt
    }

    BeltSpeckle speck;

    void Awake()
    {
        mf = gameObject.AddComponent<MeshFilter>();
        mr = gameObject.AddComponent<MeshRenderer>();
        mr.shadowCastingMode = ShadowCastingMode.Off;
        mr.receiveShadows = false;
        mr.lightProbeUsage = LightProbeUsage.Off;
        mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
        mr.enabled = false;
    }

    void OnDestroy()
    {
        if (planet != null && byPlanet.TryGetValue(planet, out var rv) && rv == this) byPlanet.Remove(planet);
        if (mat != null) Destroy(mat);
        if (tex != null) Destroy(tex);
        if (mf != null && mf.sharedMesh != null) Destroy(mf.sharedMesh);
    }

    void LateUpdate()
    {
        bool on = Draw();
        if (speck != null) speck.Tick(on ? zone : null, sys);
    }

    /// The ring/band itself; false when it is off this frame (the belt's specks follow it).
    bool Draw()
    {
        if (planet != null && planet.ring == null) { mr.enabled = false; return false; }   // dropped by a refit
        if (zone == null || (planet != null ? zone.planet != planet : zone.beltId != beltId) || !Alive(zone))
            zone = planet != null ? RockField.ZoneFor(planet) : RockField.ZoneForBelt(sys, beltId);
        if (zone == null) { mr.enabled = false; return false; }
        RockField.EnsureFrame(late: true);
        if (!zone.live || !zone.Visible()) { mr.enabled = false; return false; }
        if (!EnsureMaterial()) { mr.enabled = false; return false; }

        int moons = planet?.moons != null ? planet.moons.Count : 0;
        if (mf.sharedMesh == null || Mathf.Abs(builtInner - zone.inner) > 1e-3f || Mathf.Abs(builtOuter - zone.outer) > 1e-3f || moons != builtMoons)
            Rebuild(moons);

        transform.SetPositionAndRotation(zone.center, zone.rot);
        transform.localScale = Vector3.one;

        Vector4 sun = Vector4.zero;
        if (sys?.pivot != null) { Vector3 p = sys.pivot.position; sun = new Vector4(p.x, p.y, p.z, 1f); }
        mat.SetVector(SunPosId, sun);
        mat.SetVector(PlanetPosId, planet != null ? new Vector4(zone.center.x, zone.center.y, zone.center.z, zone.planetRadius) : Vector4.zero);
        mat.SetVector(NearFadeId, DebrisRenderer.Enabled && DebrisRenderer.Instance != null
            ? new Vector4(DebrisRenderer.FadeStart, DebrisRenderer.FadeEnd, 0f, 0f)
            : new Vector4(-2f, -1f, 0f, 0f));
        mat.SetFloat(DockRId, planet != null ? zone.planetRadius + RingRules.DockLaneOuter : 0f);
        mr.enabled = true;
        return true;
    }

    static bool Alive(DebrisZone z)
    {
        var zs = RockField.Zones;
        for (int i = 0; i < zs.Count; i++) if (zs[i] == z) return true;
        return false;
    }

    bool EnsureMaterial()
    {
        if (mat != null) return true;
        if (shader == null) shader = Resources.Load<Shader>("Shaders/PlanetRing");
        if (shader == null)
        {
            if (!warned) { warned = true; Debug.LogWarning("RingVisual: Resources/Shaders/PlanetRing missing - rings are not drawn."); }
            return false;
        }
        mat = new Material(shader) { name = "PlanetRing" };
        mr.sharedMaterial = mat;
        return true;
    }

    void Rebuild(int moons)
    {
        builtInner = zone.inner; builtOuter = zone.outer; builtMoons = moons;

        // ---- the strip: the same density the rocks use ----
        const int W = PlanetRing.ProfileSize;
        if (tex == null)
        {
            tex = new Texture2D(W, 1, TextureFormat.RGBA32, false, false)
            {
                wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = "RingProfile",
            };
        }
        var px = new Color32[W];
        for (int i = 0; i < W; i++)
        {
            float u = (i + 0.5f) / W;
            float r = Mathf.Lerp(zone.inner, zone.outer, u);
            float a, k;
            if (planet != null)
            {
                a = planet.ring.density > 0f ? RingRules.DensityAt(planet, r) : 0f;
                // Opacity is not linear in material: a dense ring is near opaque, a faint one a veil.
                a = 1f - Mathf.Exp(-a * 2.6f);
                k = planet.ring.Tint(u);
            }
            else
            {
                a = RingRules.BeltDensity(zone.seed, u);
                k = 0.85f + 0.3f * DebrisHash.ValueNoise(u * 13f, zone.seed ^ 0x99u);
            }
            px[i] = new Color32((byte)(Mathf.Clamp01(k * 0.85f) * 255f), (byte)(Mathf.Clamp01(k * 0.85f) * 255f),
                                (byte)(Mathf.Clamp01(k * 0.85f) * 255f), (byte)(Mathf.Clamp01(a) * 255f));
        }
        tex.SetPixels32(px);
        tex.Apply(false, false);
        mat.mainTexture = tex;
        mat.SetTexture("_MainTex", tex);
        mat.SetColor("_Color", zone.color);
        mat.SetFloat("_Opacity", planet != null ? RingOpacity : BeltOpacity);

        // ---- the annulus ----
        var mesh = mf.sharedMesh;
        if (mesh == null) { mesh = new Mesh { name = "RingAnnulus" }; mf.sharedMesh = mesh; }
        mesh.Clear();
        var v = new Vector3[(Segments + 1) * 2];
        var n = new Vector3[v.Length];
        var uv = new Vector2[v.Length];
        var tri = new int[Segments * 6];
        for (int s = 0; s <= Segments; s++)
        {
            float ang = s * Mathf.PI * 2f / Segments;
            float c = Mathf.Cos(ang), sn = Mathf.Sin(ang);
            v[s * 2] = new Vector3(c * zone.inner, 0f, sn * zone.inner);
            v[s * 2 + 1] = new Vector3(c * zone.outer, 0f, sn * zone.outer);
            n[s * 2] = n[s * 2 + 1] = Vector3.up;
            uv[s * 2] = new Vector2(0f, zone.inner);
            uv[s * 2 + 1] = new Vector2(1f, zone.outer);
        }
        for (int s = 0; s < Segments; s++)
        {
            int a = s * 2, t = s * 6;
            tri[t] = a; tri[t + 1] = a + 1; tri[t + 2] = a + 2;
            tri[t + 3] = a + 1; tri[t + 4] = a + 3; tri[t + 5] = a + 2;
        }
        mesh.vertices = v; mesh.normals = n; mesh.uv = uv; mesh.triangles = tri;
        mesh.RecalculateBounds();
    }
}
