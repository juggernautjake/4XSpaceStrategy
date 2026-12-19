using UnityEngine;
using UnityEngine.Rendering;

// ============================================================================================
// SPACE BATTLE SKY — the arena's backdrop: a star sphere, a banded gas giant, its moon and the system's star,
// and the light they cast (2026-12-18)
//
// Jacob: "I want to be able to have space battles..." — near a planet, with the star behind it.
//
// The galaxy's SpaceBackground is screen-fixed (it is a backdrop for a camera that never rolls), which reads
// wrong in a 6-DOF dogfight, so the arena hides it and draws its own: one mesh of ~3,000 star quads on a
// sphere that follows the camera's POSITION (not its rotation: the stars wheel as you roll), a few soft
// nebula sheets, a lit gas giant and moon (GroundUnit shader, vertex-colour bands) far out on one side,
// and the star as an additive glow with the arena's one directional light pointing away from it.
// Built once per arena; RenderSettings are saved and restored by SpaceBattleSandbox.
//
// DRAWN LIKE A SKYBOX (2026-12-19, play-test: "the arena backdrop is pure black in the strategic battle"). The
// sky used to sit at its true distances (stars on a 30 km sphere, the sun's glow at 29 km, the gas giant
// ~31 km out) and be depth-sorted with the fight, so it hung on the far plane, on the sorting of large
// transparent quads against the opaque pass, on the scene lighting reaching the planet, and on Follow running
// after whatever moved the camera last. Now every piece is SCALED ABOUT THE CAMERA by SkyK into a ~1.5 km
// shell (a homothety about the eye: same direction, same angular size, same parallax as the camera moves),
// drawn first (Background queue, own material instances), writing no depth, so every hull, rock and effect
// lands on top of it at any distance. The worlds use FX/SkyBody (Resources/Shaders/SkyBody.shader: lit from
// the sun direction by hand, Cull Back, ZWrite Off); if that shader is missing they fall back to the old
// true-distance GroundUnit bodies. Placement runs in LateUpdate (Follow) AND again just before the arena
// camera renders (beginCameraRendering), so a late camera move cannot leave the sky behind. Probe() lists
// every sky renderer's state for the test API (SpaceBattleSandbox.SkyStatus).
// ============================================================================================
public sealed class SbSky
{
    public Light sun;
    public Vector3 sunDir;
    GameObject stars, planet, moon, glow, halo;
    Transform root;
    int starSeed;

    /// The sky's shell scale: everything is drawn at SkyK of its true distance from the camera (30 km -> 1.5 km),
    /// well inside any far plane and outside the near plane (the gas giant's near side ends up ~1.1 km away).
    public const float SkyK = 0.05f;
    // True (unscaled) places and sizes of the bodies; their GameObjects are the scaled proxies.
    Vector3 planetAt, moonAt;
    Vector3 skyOrigin;
    readonly System.Collections.Generic.List<Material> owned = new System.Collections.Generic.List<Material>();
    Material bodyMat;          // FX/SkyBody, shared by planet and moon (null = fallback to GroundUnit, true distance)
    Camera followCam;
    bool hooked;

    static Shader skyBodyShader;
    static Shader SkyBodyShader()
    {
        if (skyBodyShader != null) return skyBodyShader;
        skyBodyShader = Resources.Load<Shader>("Shaders/SkyBody");
        if (skyBodyShader == null) skyBodyShader = Shader.Find("FX/SkyBody");
        if (skyBodyShader != null && !skyBodyShader.isSupported) skyBodyShader = null;
        return skyBodyShader;
    }

    Material Own(Material m) { owned.Add(m); return m; }

    /// An additive sky material of our own, drawn in the Background queue (before every opaque).
    Material SkyAdditive(int queueOffset)
    {
        var m = new Material(FxKit.AdditiveShader()) { name = "SbSky Additive " + queueOffset };
        m.mainTexture = FxKit.Dot();
        if (m.HasProperty(FxKit.ColorId)) m.SetColor(FxKit.ColorId, Color.white);
        m.renderQueue = 1000 + queueOffset;
        return Own(m);
    }

    public static Vector3 SunDirection => new Vector3(-0.55f, 0.32f, 0.77f).normalized;

    public SbSky(Transform parent, Vector3 origin, int seed)
    {
        root = new GameObject("SbSky").transform;
        root.SetParent(parent, false);
        sunDir = SunDirection;
        var rng = new System.Random(seed);
        starSeed = seed;

        // Light.
        var lg = new GameObject("SbSun");
        lg.transform.SetParent(root, false);
        sun = lg.AddComponent<Light>();
        sun.type = LightType.Directional;
        sun.color = new Color(1f, 0.95f, 0.88f);
        sun.intensity = 1.7f;
        sun.shadows = LightShadows.None;
        sun.cullingMask = ~0;
        lg.transform.rotation = Quaternion.LookRotation(-sunDir);
        RenderSettings.sun = sun;

        // Stars.
        stars = new GameObject("SbStars");
        stars.transform.SetParent(root, false);
        stars.AddComponent<MeshFilter>().sharedMesh = StarMesh(rng, 3200);
        var sr = stars.AddComponent<MeshRenderer>();
        sr.sharedMaterial = SkyAdditive(0);
        sr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; sr.receiveShadows = false;
        FxKit.SetColour(sr, Color.white);

        // The gas giant and a moon, far out (drawn after the stars and the star's glow, so they hide both).
        var sh = SkyBodyShader();
        if (sh != null)
        {
            bodyMat = Own(new Material(sh) { name = "SbSky Body", renderQueue = 1003 });
            bodyMat.SetVector("_SunDir", sunDir);
        }
        skyOrigin = origin;
        planetAt = origin + new Vector3(-16000f, -5200f, 21000f);
        moonAt = origin + new Vector3(9000f, 3000f, 26000f);
        planet = Body("SbPlanet", planetAt, 9000f, rng, true);
        moon = Body("SbMoon", moonAt, 1600f, rng, false);

        // The star: the halo first, the hot core over it.
        halo = FxKit.MakeQuad(root, "SbStarHalo", SkyAdditive(1)).gameObject;
        FxKit.SetColour(halo.GetComponent<Renderer>(), new Color(0.7f, 0.55f, 0.35f, 0.5f));
        glow = FxKit.MakeQuad(root, "SbStarGlow", SkyAdditive(2)).gameObject;
        FxKit.SetColour(glow.GetComponent<Renderer>(), new Color(3f, 2.7f, 2.2f, 1f));

        // Placed again just before the arena camera draws, whatever moved the camera after LateUpdate.
        RenderPipelineManager.beginCameraRendering += OnBeginCamera;
        hooked = true;
    }

    void OnBeginCamera(ScriptableRenderContext ctx, Camera c)
    {
        if (c != null && c == followCam) Place(c);
    }

    /// Fill light for everything lit by the GroundUnit shader (hulls, the planet, soldiers): its ambient is
    /// spherical harmonics, so the probe carries a warm key from the sun, a cool rim from the opposite side,
    /// a little bounce from the gas giant and a base level so the shadow side of a hull still reads.
    public void ApplyAmbient(float k)
    {
        RenderSettings.fog = false;
        RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Custom;
        var sh = new UnityEngine.Rendering.SphericalHarmonicsL2();
        sh.AddAmbientLight(new Color(0.17f, 0.18f, 0.22f) * k);
        sh.AddDirectionalLight(sunDir, new Color(0.55f, 0.5f, 0.42f) * k, 1f);
        sh.AddDirectionalLight(-sunDir, new Color(0.14f, 0.2f, 0.34f) * k, 1f);
        sh.AddDirectionalLight(new Vector3(-0.6f, -0.2f, 0.77f).normalized, new Color(0.12f, 0.08f, 0.05f) * k, 1f);
        RenderSettings.ambientProbe = sh;
        RenderSettings.ambientLight = new Color(0.2f, 0.21f, 0.25f) * k;
        RenderSettings.sun = sun;
    }

    GameObject Body(string name, Vector3 at, float r, System.Random rng, bool gas)
    {
        var go = new GameObject(name);
        go.transform.SetParent(root, false);
        go.transform.position = at;
        go.transform.rotation = Quaternion.Euler(18f, 30f, gas ? 12f : 0f);
        go.AddComponent<MeshFilter>().sharedMesh = BandedSphere(r, rng, gas);
        var mr = go.AddComponent<MeshRenderer>();
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;
        if (bodyMat != null)
        {
            mr.sharedMaterial = bodyMat;
            mr.lightProbeUsage = LightProbeUsage.Off;
            mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
        }
        else
        {
            mr.sharedMaterial = GroundUnitModels.Material;
            GroundUnitModels.SetTint(mr, Color.white);
        }
        return go;
    }

    static Mesh StarMesh(System.Random rng, int count, float sizeK = 1f)
    {
        var v = new Vector3[count * 4]; var uv = new Vector2[count * 4]; var c = new Color[count * 4]; var t = new int[count * 6];
        const float R = 30000f;
        for (int i = 0; i < count; i++)
        {
            // A galactic band: more stars near one great circle.
            Vector3 d = new Vector3((float)rng.NextDouble() * 2f - 1f, (float)rng.NextDouble() * 2f - 1f, (float)rng.NextDouble() * 2f - 1f);
            if (i % 3 == 0) d.y *= 0.18f;
            d = Quaternion.Euler(28f, 0f, 20f) * d;
            d.Normalize();
            float mag = Mathf.Pow((float)rng.NextDouble(), 5f);
            float size = Mathf.Lerp(26f, 110f, mag) * sizeK;
            Vector3 right = Vector3.Cross(d, Mathf.Abs(d.y) > 0.9f ? Vector3.forward : Vector3.up).normalized, up = Vector3.Cross(right, d);
            Vector3 p = d * R;
            v[i * 4] = p + (-right - up) * size; v[i * 4 + 1] = p + (-right + up) * size; v[i * 4 + 2] = p + (right + up) * size; v[i * 4 + 3] = p + (right - up) * size;
            uv[i * 4] = new Vector2(0, 0); uv[i * 4 + 1] = new Vector2(0, 1); uv[i * 4 + 2] = new Vector2(1, 1); uv[i * 4 + 3] = new Vector2(1, 0);
            float temp = (float)rng.NextDouble();
            Color col = temp < 0.2f ? new Color(1f, 0.75f, 0.6f) : temp > 0.8f ? new Color(0.7f, 0.8f, 1f) : new Color(1f, 0.97f, 0.92f);
            col *= Mathf.Lerp(0.35f, 1.6f, mag);
            for (int k = 0; k < 4; k++) c[i * 4 + k] = col;
            t[i * 6] = i * 4; t[i * 6 + 1] = i * 4 + 1; t[i * 6 + 2] = i * 4 + 2; t[i * 6 + 3] = i * 4; t[i * 6 + 4] = i * 4 + 2; t[i * 6 + 5] = i * 4 + 3;
        }
        var m = new Mesh { name = "SbStars", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
        m.vertices = v; m.uv = uv; m.colors = c; m.triangles = t;
        m.bounds = new Bounds(Vector3.zero, Vector3.one * R * 2.2f);
        return m;
    }

    static Mesh BandedSphere(float r, System.Random rng, bool gas)
    {
        const int lat = 48, lon = 72;
        var v = new Vector3[(lat + 1) * (lon + 1)]; var n = new Vector3[v.Length]; var c = new Color[v.Length];
        var t = new int[lat * lon * 6];
        float seed = (float)rng.NextDouble() * 50f;
        Color a = gas ? new Color(0.78f, 0.62f, 0.45f) : new Color(0.55f, 0.53f, 0.5f);
        Color b = gas ? new Color(0.55f, 0.38f, 0.28f) : new Color(0.38f, 0.37f, 0.36f);
        Color e = gas ? new Color(0.9f, 0.82f, 0.68f) : new Color(0.7f, 0.68f, 0.64f);
        int k = 0;
        for (int y = 0; y <= lat; y++)
        {
            float phi = Mathf.PI * y / lat;
            for (int x = 0; x <= lon; x++, k++)
            {
                float th = Mathf.PI * 2f * x / lon;
                Vector3 d = new Vector3(Mathf.Sin(phi) * Mathf.Cos(th), Mathf.Cos(phi), Mathf.Sin(phi) * Mathf.Sin(th));
                v[k] = d * r; n[k] = d;
                float band = gas ? Mathf.PerlinNoise(d.y * 9f + seed, Mathf.Sin(th) * 0.6f + seed) : Mathf.PerlinNoise(d.x * 4f + seed, d.z * 4f + d.y * 3f);
                Color col = Color.Lerp(a, b, band);
                if (gas && Mathf.Abs(Mathf.Sin(d.y * 14f + seed)) > 0.92f) col = Color.Lerp(col, e, 0.6f);
                c[k] = new Color(col.r, col.g, col.b, 0f);
            }
        }
        int ti = 0;
        for (int y = 0; y < lat; y++)
            for (int x = 0; x < lon; x++)
            {
                int i0 = y * (lon + 1) + x, i1 = i0 + 1, i2 = i0 + lon + 1, i3 = i2 + 1;
                t[ti++] = i0; t[ti++] = i1; t[ti++] = i2;
                t[ti++] = i1; t[ti++] = i3; t[ti++] = i2;
            }
        var m = new Mesh { name = gas ? "SbGasGiant" : "SbMoon" };
        m.vertices = v; m.normals = n; m.colors = c; m.triangles = t;
        m.RecalculateBounds();
        return m;
    }

    /// 2026-12-18 strategic battles: the real system as the backdrop — its star's colour on the glow, halo and
    /// sunlight, and the gas giant / moon only if the system has worlds to stand in for (StrategicBattle).
    public void Backdrop(Color star, bool planets, bool moons)
    {
        Color c = new Color(Mathf.Max(0.05f, star.r), Mathf.Max(0.05f, star.g), Mathf.Max(0.05f, star.b), 1f);
        float m = Mathf.Max(c.r, Mathf.Max(c.g, c.b));
        c = new Color(c.r / m, c.g / m, c.b / m, 1f);
        if (sun != null) sun.color = Color.Lerp(Color.white, c, 0.6f);
        if (glow != null) FxKit.SetColour(glow.GetComponent<Renderer>(), new Color(c.r * 3f, c.g * 3f, c.b * 3f, 1f));
        if (halo != null) FxKit.SetColour(halo.GetComponent<Renderer>(), new Color(c.r * 0.7f, c.g * 0.7f, c.b * 0.7f, 0.5f));
        if (planet != null) planet.SetActive(planets);
        if (moon != null)
        {
            moon.SetActive(moons || !planets);   // something on the horizon either way
            if (!planets) { moonAt += new Vector3(2600f, -7000f, 0f); moon.transform.position = moonAt; }   // down into the command camera's view
        }
        // A fuller, brighter starfield than the sandbox's (play-test: the strategic arena read as black).
        if (stars != null)
        {
            var mf = stars.GetComponent<MeshFilter>();
            var old = mf.sharedMesh;
            mf.sharedMesh = StarMesh(new System.Random(starSeed), 5200, 1.8f);
            if (old != null) Object.Destroy(old);
        }
    }

    /// 2026-12-18 strategic battles: put the star where the command camera (looking down-range, +z, from above)
    /// sees it — just below the horizon ahead and to the left — and light the hulls from there.
    public void AimSun(Vector3 dir)
    {
        sunDir = dir.normalized;
        if (sun != null) sun.transform.rotation = Quaternion.LookRotation(-sunDir);
        if (bodyMat != null) bodyMat.SetVector("_SunDir", sunDir);
    }

    /// 2026-12-19 strategic battles (play-test: the gas giant was mostly dark — the star sat almost straight behind
    /// it as the command camera sees them, so the camera looked at its night side). Puts the gas giant at
    /// `planetLocal` (true distance, from the arena origin) and lights the worlds from between the star and the
    /// viewer: FX/SkyBody's light direction = normalise(sunDir + toViewer x viewerBias). 0 = true sunlight; ~1.5
    /// = gibbous, the lit limb still on the star's side. (The GroundUnit fallback is lit by the scene sun: only
    /// the move applies.)
    public void FaceBodiesToViewer(Vector3 planetLocal, float viewerBias)
    {
        planetAt = skyOrigin + planetLocal;
        if (planet != null && bodyMat == null) planet.transform.position = planetAt;
        if (bodyMat == null) return;
        Vector3 toViewer = (skyOrigin - planetAt).normalized;
        Vector3 l = sunDir + toViewer * Mathf.Max(0f, viewerBias);
        if (l.sqrMagnitude < 1e-6f) l = toViewer;
        bodyMat.SetVector("_SunDir", l.normalized);
    }

    /// Keep the sky round the camera (LateUpdate; placed again just before that camera renders).
    public void Follow(Camera cam)
    {
        if (cam == null) return;
        followCam = cam;
        Place(cam);
    }

    /// Scale every piece of the sky about the camera into the SkyK shell (see the header).
    void Place(Camera cam)
    {
        if (stars == null) return;
        var ct = cam.transform;
        Vector3 cp = ct.position;
        stars.transform.position = cp;
        stars.transform.localScale = Vector3.one * SkyK;
        Vector3 sp = cp + sunDir * (29000f * SkyK);
        glow.transform.SetPositionAndRotation(sp, ct.rotation);
        glow.transform.localScale = Vector3.one * (2600f * SkyK);
        halo.transform.SetPositionAndRotation(sp, ct.rotation);
        halo.transform.localScale = Vector3.one * (9000f * SkyK);
        PlaceBody(planet, planetAt, cp);
        PlaceBody(moon, moonAt, cp);
    }

    void PlaceBody(GameObject go, Vector3 at, Vector3 cp)
    {
        if (go == null) return;
        if (bodyMat == null) { go.transform.position = at; go.transform.localScale = Vector3.one; return; }   // fallback: true distance
        go.transform.position = cp + (at - cp) * SkyK;
        go.transform.localScale = Vector3.one * SkyK;
    }

    /// Every sky renderer's state, for the test API (SpaceBattleSandbox.SkyStatus): active, enabled, layer,
    /// shader and queue, distance from the camera, inside its frustum, and whether Unity drew it last frame.
    public string Probe(Camera cam)
    {
        var sb = new System.Text.StringBuilder(512);
        var planes = cam != null ? GeometryUtility.CalculateFrustumPlanes(cam) : null;
        sb.AppendLine($"Sky: shell x{SkyK}, bodies {(bodyMat != null ? "FX/SkyBody (skybox pass)" : "GroundUnit fallback (true distance)")}, sun dir {sunDir}" +
                      (cam != null ? $", camera {cam.name} at {cam.transform.position} far {cam.farClipPlane:0} near {cam.nearClipPlane:0.##} mask {cam.cullingMask} clear {cam.clearFlags}" : ", no camera") +
                      $", RenderOrigin {(RenderOrigin.Active ? "ACTIVE" : "off")}");
        foreach (var go in new[] { stars, halo, glow, planet, moon })
        {
            if (go == null) continue;
            var r = go.GetComponent<Renderer>();
            if (r == null) { sb.AppendLine($"  {go.name}: no renderer"); continue; }
            var m = r.sharedMaterial;
            float d = cam != null ? Vector3.Distance(cam.transform.position, r.bounds.center) : -1f;
            bool inView = planes != null && GeometryUtility.TestPlanesAABB(planes, r.bounds);
            sb.AppendLine($"  {go.name}: active {go.activeInHierarchy}, enabled {r.enabled}, forceOff {r.forceRenderingOff}, layer {go.layer}, " +
                          $"shader {(m != null && m.shader != null ? m.shader.name + (m.shader.isSupported ? "" : " UNSUPPORTED") : "none")} q{(m != null ? m.renderQueue : -1)}, " +
                          $"dist {d:0} m, bounds r {r.bounds.extents.magnitude:0}, in frustum {inView}, drawn last frame {r.isVisible}");
        }
        return sb.ToString();
    }

    public void Dispose()
    {
        if (stars != null) { var m = stars.GetComponent<MeshFilter>().sharedMesh; if (m != null) Object.Destroy(m); }
        if (planet != null) { var m = planet.GetComponent<MeshFilter>().sharedMesh; if (m != null) Object.Destroy(m); }
        if (moon != null) { var m = moon.GetComponent<MeshFilter>().sharedMesh; if (m != null) Object.Destroy(m); }
        if (root != null) Object.Destroy(root.gameObject);
        foreach (var m in owned) if (m != null) Object.Destroy(m);
        owned.Clear();
        if (hooked) { RenderPipelineManager.beginCameraRendering -= OnBeginCamera; hooked = false; }
        followCam = null;
    }
}
