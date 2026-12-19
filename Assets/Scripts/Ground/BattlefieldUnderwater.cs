using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// GOING UNDER: THE BATTLEFIELD VIEWER BELOW THE WATER (2026-12-18, docs/battle-theatres.md §5, stage A3).
///
/// Jacob: "...and maybe even under water battles", and "Please really work on how water is rendered at
/// every level of play". Design §5: "depth fog (colour by the world's sea colour, darkening with depth);
/// god rays from the surface; drifting particles (marine snow); bubbles from units and vents; the surface
/// ceiling from below ... fish schools that scatter from explosions, and big creatures far off (a
/// leviathan in the murk). Ambient, not units."
///
/// Sits on the BattlefieldViewer's object when the field has open sea, and runs after the viewer has
/// placed the camera. Every frame it asks whether the camera is under the water surface. While it is:
///   FOG      linear fog and the camera's clear colour turn to the world's sea colour (BattlefieldSeabed
///            .SeaColour), darkening as the camera goes deeper; how far one sees comes from the sea's clarity.
///   LIGHT    the sun and ambient dim and take the water's hue with the camera's depth; the terrain and
///            sea-life shaders add the rest of the path down to each pixel (_BattlefieldCamDepth), and draw
///            caustics on the floor fading with depth (_BattlefieldWaterY, _BattlefieldSea).
///   RAYS     light shafts hanging from the surface, slanted along the refracted sun (cheap additive
///            crossed quads on a 160 m tiling that follows the camera; Battlefield/UnderwaterFx).
///   SNOW     marine snow drifting round the camera; bubbles rising past it and from the nearest vents.
///   LIFE     fish schools (boids, instanced, cheap) that wander, circle fish pens and scatter from the
///            camera, and now and then one huge creature's silhouette passing far off in the murk.
///   CEILING  the surface seen from below is the water shader's underside pass (Snell's window).
/// Coming back up hands sky, fog, sun and ambient back to BattlefieldAtmosphere (restoreAbove); closing
/// the viewer restores everything it saved.
[DefaultExecutionOrder(10001)]
public class BattlefieldUnderwater : MonoBehaviour
{
    public bool Under { get; private set; }
    /// Metres of water over the camera (0 above).
    public float CameraDepth { get; private set; }

    BattlefieldData d;
    BattlefieldSeabed.Layer layer;
    Camera cam;
    Light sun;
    System.Action restoreAbove;
    Bounds bounds;

    // The light as the atmosphere set it (captured on going under, and again whenever it changes, e.g. [ ]).
    float baseIntensity = -1f, setIntensity = -1f;
    Color baseColour;
    SphericalHarmonicsL2 baseProbe;
    float fogEnd = 100f;
    Color fogColour;

    GameObject fxRoot;
    ParticleSystem snow, bubbles;
    readonly List<ParticleSystem> ventBubbles = new List<ParticleSystem>();
    float ventTimer;
    Mesh rayMesh;
    Material rayMat, snowMat, bubbleMat;
    readonly List<Material> ownMats = new List<Material>();

    static readonly int IdCamDepth = Shader.PropertyToID("_BattlefieldCamDepth");
    static readonly int IdAbsorb = Shader.PropertyToID("_BattlefieldAbsorb");

    public void Init(BattlefieldBuilder.Result res, Camera camera, Light sunLight, Bounds fieldBounds, System.Action onSurface)
    {
        d = res.data; layer = res.seabed; cam = camera; sun = sunLight; bounds = fieldBounds; restoreAbove = onSurface;
        Shader.SetGlobalFloat(IdCamDepth, 0f);
        Shader.SetGlobalFloat(IdAbsorb, 40f * d.seaClarity + 10f);
        BuildFx();
        BuildFish();
        creatureTimer = 18f;
    }

    // ---- per frame ----------------------------------------------------------------------------

    void LateUpdate()
    {
        if (d == null || cam == null) return;
        if (BattlefieldViewer.Current != d) return;   // closing: the viewer has already restored everything
        float dt = Mathf.Min(Time.deltaTime, 0.1f);
        Vector3 cp = cam.transform.position;
        float lx = cp.x - d.origin.x, lz = cp.z - d.origin.z;
        // The moving surface (2026-12-18, BattlefieldOcean): a trough can leave the camera in air.
        float wy = BattlefieldOcean.WaterYLocal(d, lx, lz);
        float depth = float.IsNaN(wy) ? 0f : d.origin.y + wy - cp.y;
        bool under = depth > 0.05f;
        if (under != Under)
        {
            Under = under;
            if (under) Enter(); else Leave();
        }
        if (!under) return;
        CameraDepth = depth;
        Shader.SetGlobalFloat(IdCamDepth, depth);
        UpdateLightAndFog(depth);
        UpdateParticles(cp, depth, dt);
        DrawRays(cp, depth);
        UpdateFish(cp, dt);
        UpdateCreature(cp, dt);
    }

    void Enter()
    {
        baseIntensity = -1f;
        if (fxRoot != null) fxRoot.SetActive(true);
        if (snow != null) snow.Play();
        if (bubbles != null) bubbles.Play();
        foreach (var s in schools) s.placed = false;   // re-seed the schools round the camera
    }

    void Leave()
    {
        CameraDepth = 0f;
        Shader.SetGlobalFloat(IdCamDepth, 0f);
        if (snow != null) snow.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        if (bubbles != null) bubbles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        foreach (var v in ventBubbles) v.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        if (fxRoot != null) fxRoot.SetActive(false);
        if (sun != null && baseIntensity >= 0f) { sun.intensity = baseIntensity; sun.color = baseColour; RenderSettings.ambientProbe = baseProbe; }
        baseIntensity = -1f;
        restoreAbove?.Invoke();
    }

    /// 0..1 how much light survives `metres` of this sea.
    float Absorb(float metres) => Mathf.Exp(-metres / (40f * d.seaClarity + 10f));

    void UpdateLightAndFog(float depth)
    {
        if (sun == null) return;
        // Re-capture what the atmosphere set if it changed under us (time of day keys).
        if (baseIntensity < 0f || Mathf.Abs(sun.intensity - setIntensity) > 1e-4f)
        {
            baseIntensity = sun.intensity; baseColour = sun.color; baseProbe = RenderSettings.ambientProbe;
        }
        var sea = d.seaColor;
        float m = Mathf.Max(0.001f, sea.maxColorComponent);
        var hue = new Color(sea.r / m, sea.g / m, sea.b / m);
        float a = Absorb(depth);
        sun.color = baseColour * Color.Lerp(hue, Color.white, 0.25f + 0.75f * a);
        sun.intensity = baseIntensity * Mathf.Max(0.015f, a);
        setIntensity = sun.intensity;
        RenderSettings.ambientProbe = baseProbe * (0.12f + 0.88f * a);

        float day = Mathf.Clamp01(baseIntensity / 1.4f);
        float bright = (0.10f + 0.90f * a) * Mathf.Lerp(0.08f, 1f, day);
        fogColour = sea * bright * 1.1f;
        fogColour.a = 1f;
        fogEnd = Mathf.Lerp(45f, 150f, Mathf.InverseLerp(0.3f, 1.2f, d.seaClarity)) * Mathf.Lerp(0.75f, 1f, a);
        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.Linear;
        RenderSettings.fogStartDistance = 0.5f;
        RenderSettings.fogEndDistance = fogEnd;
        RenderSettings.fogColor = fogColour;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = fogColour;
    }

    // ---- light shafts, marine snow, bubbles ---------------------------------------------------

    const float RayTile = 160f;

    void BuildFx()
    {
        fxRoot = new GameObject("Underwater FX");
        fxRoot.transform.SetParent(transform, false);
        var tint = Color.Lerp(d.seaColor, Color.white, 0.6f);
        snowMat = BattlefieldSeabed.FxMaterial(1, new Color(tint.r, tint.g, tint.b, 0.35f));
        bubbleMat = BattlefieldSeabed.FxMaterial(2, new Color(0.8f, 0.9f, 1f, 0.8f));
        rayMat = BattlefieldSeabed.FxMaterial(0, new Color(1f, 1f, 1f, 1f));
        foreach (var m in new[] { snowMat, bubbleMat, rayMat }) if (m != null) ownMats.Add(m);

        if (snowMat != null)
        {
            snow = MakeParticles("Marine snow", snowMat, 2500, new Vector3(70f, 40f, 70f));
            var main = snow.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(8f, 14f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.02f, 0.12f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.04f, 0.13f);
            main.gravityModifier = 0.0006f;
            main.prewarm = true;
            var em = snow.emission; em.rateOverTime = 220f;
            var noise = snow.noise; noise.enabled = true; noise.strength = 0.12f; noise.frequency = 0.25f; noise.scrollSpeed = 0.1f;
        }
        if (bubbleMat != null)
        {
            bubbles = MakeParticles("Bubbles", bubbleMat, 200, new Vector3(36f, 1f, 36f));
            var main = bubbles.main;
            main.startLifetime = 8f;
            main.startSpeed = 0f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.06f, 0.28f);
            var em = bubbles.emission; em.rateOverTime = 3.5f;
            Rise(bubbles, 1.4f, 2.4f);
            for (int i = 0; i < 8 && i < layer.vents.Count; i++)
            {
                var v = MakeParticles("Vent bubbles", bubbleMat, 300, Vector3.one);
                var sh = v.shape; sh.shapeType = ParticleSystemShapeType.Circle; sh.radius = 0.5f; sh.rotation = new Vector3(90f, 0f, 0f);
                var vm = v.main; vm.startSpeed = 0f; vm.startSize = new ParticleSystem.MinMaxCurve(0.08f, 0.35f);
                var vem = v.emission; vem.rateOverTime = 9f;
                Rise(v, 1.6f, 2.8f);
                ventBubbles.Add(v);
            }
        }
        BuildRayMesh();
        fxRoot.SetActive(false);
    }

    ParticleSystem MakeParticles(string name, Material mat, int max, Vector3 box)
    {
        var go = new GameObject(name);
        go.transform.SetParent(fxRoot.transform, false);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.loop = true;
        main.playOnAwake = false;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = max;
        main.startColor = Color.white;
        var sh = ps.shape; sh.enabled = true; sh.shapeType = ParticleSystemShapeType.Box; sh.scale = box;
        var r = go.GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = mat;
        r.renderMode = ParticleSystemRenderMode.Billboard;
        r.shadowCastingMode = ShadowCastingMode.Off;
        r.receiveShadows = false;
        return ps;
    }

    static void Rise(ParticleSystem ps, float a, float b)
    {
        var vel = ps.velocityOverLifetime;
        vel.enabled = true;
        vel.space = ParticleSystemSimulationSpace.World;
        vel.x = new ParticleSystem.MinMaxCurve(-0.15f, 0.15f);
        vel.y = new ParticleSystem.MinMaxCurve(a, b);
        vel.z = new ParticleSystem.MinMaxCurve(-0.15f, 0.15f);
    }

    void UpdateParticles(Vector3 cp, float depth, float dt)
    {
        float light = Mathf.Clamp01(fogColour.maxColorComponent * 3f + 0.05f);
        if (snowMat != null)
        {
            var c = Color.Lerp(d.seaColor, Color.white, 0.6f) * (0.25f + 0.75f * light);
            c.a = 0.35f;
            snowMat.SetColor("_Color", c);
        }
        if (bubbleMat != null) bubbleMat.SetColor("_Color", new Color(0.8f, 0.9f, 1f, 0.8f) * (0.3f + 0.7f * light));
        if (snow != null) snow.transform.position = cp;
        if (bubbles != null)
        {
            float below = 14f;
            bubbles.transform.position = cp + Vector3.down * below;
            var main = bubbles.main;
            main.startLifetime = Mathf.Clamp((depth + below - 0.5f) / 2.4f, 1f, 12f);   // pop before the surface
        }
        // Vent bubble streams go to the vents nearest the camera.
        ventTimer -= dt;
        if (ventTimer <= 0f && ventBubbles.Count > 0)
        {
            ventTimer = 1f;
            var order = new List<int>();
            for (int i = 0; i < layer.vents.Count; i++) order.Add(i);
            order.Sort((a, b) => (layer.vents[a] - cp).sqrMagnitude.CompareTo((layer.vents[b] - cp).sqrMagnitude));
            for (int k = 0; k < ventBubbles.Count; k++)
            {
                var ps = ventBubbles[k];
                if (k >= order.Count) { ps.Stop(); continue; }
                int vi = order[k];
                if (ps.transform.position != layer.vents[vi]) { ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear); ps.transform.position = layer.vents[vi]; }
                var main = ps.main;
                main.startLifetime = Mathf.Clamp((layer.ventDepth[vi] - 1f) / 2.8f, 2f, 30f);
                if (!ps.isPlaying) ps.Play();
            }
        }
    }

    void BuildRayMesh()
    {
        var v = new List<Vector3>(); var uv = new List<Vector2>(); var n = new List<Vector3>(); var col = new List<Color>(); var tri = new List<int>();
        var rnd = new System.Random(d.body != null ? d.body.id * 31 + 7 : 7);
        float R() => (float)rnd.NextDouble();
        for (int i = 0; i < 30; i++)
        {
            float x = R() * RayTile, z = R() * RayTile, w = 2f + R() * 6f, len = 30f + R() * 60f, phase = R();
            float yaw = R() * 180f;
            for (int side = 0; side < 2; side++)
            {
                var q = Quaternion.Euler(0f, yaw + side * 90f, 0f);
                var across = q * new Vector3(w * 0.5f, 0f, 0f);
                var nn = q * Vector3.forward;
                var top = new Vector3(x, 0f, z);
                int b = v.Count;
                v.Add(top - across); v.Add(top + across); v.Add(top - across * 1.4f + Vector3.down * len); v.Add(top + across * 1.4f + Vector3.down * len);
                uv.Add(new Vector2(0f, 0f)); uv.Add(new Vector2(1f, 0f)); uv.Add(new Vector2(0f, 1f)); uv.Add(new Vector2(1f, 1f));
                for (int k = 0; k < 4; k++) { n.Add(nn); col.Add(new Color(1f, 1f, 1f, phase)); }
                tri.Add(b); tri.Add(b + 2); tri.Add(b + 1); tri.Add(b + 1); tri.Add(b + 2); tri.Add(b + 3);
            }
        }
        rayMesh = new Mesh { name = "UnderwaterRays" };
        rayMesh.SetVertices(v); rayMesh.SetUVs(0, uv); rayMesh.SetNormals(n); rayMesh.SetColors(col); rayMesh.SetTriangles(tri, 0);
        rayMesh.bounds = new Bounds(new Vector3(RayTile * 0.5f, -60f, RayTile * 0.5f), new Vector3(RayTile + 300f, 200f, RayTile + 300f));
    }

    void DrawRays(Vector3 cp, float depth)
    {
        if (rayMat == null || rayMesh == null || sun == null) return;
        float day = Mathf.Clamp01(baseIntensity / 1.4f);
        Vector3 L = -sun.transform.forward;
        if (L.y < 0.05f || day < 0.05f || depth > 140f) return;
        // Refracted into the water: shear per metre down, along the sun's travel.
        var lh = new Vector3(L.x, 0f, L.z);
        float sinI = Mathf.Clamp01(lh.magnitude);
        float sinT = sinI / 1.333f, tanT = sinT / Mathf.Sqrt(1f - sinT * sinT);
        Vector3 shear = lh.sqrMagnitude > 1e-6f ? -lh.normalized * tanT : Vector3.zero;
        rayMat.SetVector("_RayDir", new Vector4(shear.x, 0f, shear.z, 70f));
        var c = baseColour * day * 0.09f * Mathf.Lerp(1f, 0.3f, Mathf.Clamp01(depth / 120f));
        c.a = 1f;
        rayMat.SetColor("_Color", c);
        float seaY = d.origin.y;
        int tx = Mathf.FloorToInt(cp.x / RayTile), tz = Mathf.FloorToInt(cp.z / RayTile);
        var rp = new RenderParams(rayMat) { worldBounds = new Bounds(new Vector3(cp.x, seaY - 60f, cp.z), new Vector3(800f, 300f, 800f)), shadowCastingMode = ShadowCastingMode.Off };
        for (int dz = -1; dz <= 1; dz++)
            for (int dx = -1; dx <= 1; dx++)
                Graphics.RenderMesh(rp, rayMesh, 0, Matrix4x4.Translate(new Vector3((tx + dx) * RayTile, seaY, (tz + dz) * RayTile)));
    }

    // ---- fish schools (boids) -----------------------------------------------------------------

    sealed class School
    {
        public Vector3 centre, target, vel;
        public Vector3[] p, v;
        public Matrix4x4[] m;
        public Material mat;
        public float size, retarget;
        public int pen = -1;      // circling a fish pen
        public bool placed;
    }

    readonly List<School> schools = new List<School>();
    const int PerSchool = 30;

    void BuildFish()
    {
        float celsius = 15f;
        var c0 = d.CellAt(new Vector2Int(d.cx, d.cy));
        if (c0 != null) celsius = c0.celsius;
        Color[] normal = celsius > 20f
            ? new[] { new Color(0.95f, 0.78f, 0.25f), new Color(0.35f, 0.55f, 0.85f), new Color(0.85f, 0.85f, 0.88f), new Color(0.95f, 0.50f, 0.25f) }
            : new[] { new Color(0.72f, 0.76f, 0.80f), new Color(0.38f, 0.48f, 0.58f), new Color(0.60f, 0.64f, 0.60f) };
        Color[] alien = { new Color(0.3f, 1f, 0.9f), new Color(1f, 0.4f, 0.9f), new Color(0.7f, 1f, 0.3f) };
        int count = 6;
        for (int s = 0; s < count; s++)
        {
            var sc = new School
            {
                p = new Vector3[PerSchool], v = new Vector3[PerSchool], m = new Matrix4x4[PerSchool],
                size = 0.32f + 0.25f * ((s * 37) % 10) / 10f,
                pen = s < layer.pens.Count && s < 2 ? s : -1,
            };
            var col = d.alienSea ? alien[s % alien.Length] : normal[s % normal.Length];
            sc.mat = BattlefieldSeabed.SealifeMaterial(col, 0f, 1f, 9f, d.alienSea ? 1.4f : 0f, layer.current);
            if (sc.mat.HasProperty("_Smoothness")) sc.mat.SetFloat("_Smoothness", 0.6f);
            ownMats.Add(sc.mat);
            schools.Add(sc);
        }
        creatureMat = BattlefieldSeabed.SealifeMaterial(d.seaColor * 0.12f, 0f, 0.6f, 1.3f, 0f, layer.current);
        ownMats.Add(creatureMat);
    }

    /// The band fish can swim in at a world point: (floor + 1.5, surface - 1.5), world y.
    bool Band(Vector3 p, out float lo, out float hi)
    {
        float lx = p.x - d.origin.x, lz = p.z - d.origin.z;
        float wy = d.WaterYAt(lx, lz);
        if (float.IsNaN(wy)) { lo = hi = 0f; return false; }
        lo = d.origin.y + d.HeightAt(Mathf.Clamp(lx, 0f, d.sizeMetres), Mathf.Clamp(lz, 0f, d.sizeMetres)) + 1.5f;
        hi = d.origin.y + wy - 1.5f;
        return hi > lo + 1f;
    }

    Vector3 PickSpot(Vector3 cp, float near, float far)
    {
        for (int k = 0; k < 8; k++)
        {
            float a = Random.value * Mathf.PI * 2f, r = Random.Range(near, far);
            var q = cp + new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r);
            if (!Band(q, out float lo, out float hi)) continue;
            q.y = Mathf.Clamp(cp.y + Random.Range(-10f, 10f), lo, hi);
            return q;
        }
        return cp + cam.transform.forward * near;
    }

    void Seed(School s, Vector3 at)
    {
        s.centre = s.target = at;
        s.vel = Vector3.zero;
        for (int i = 0; i < PerSchool; i++)
        {
            s.p[i] = at + Random.insideUnitSphere * 3f;
            s.v[i] = Random.onUnitSphere * 1.5f;
        }
        s.placed = true;
    }

    void UpdateFish(Vector3 cp, float dt)
    {
        var mesh = BattlefieldSeabed.FishMesh();
        float t = Time.time;
        for (int si = 0; si < schools.Count; si++)
        {
            var s = schools[si];
            if (!s.placed)
            {
                if (s.pen >= 0) Seed(s, layer.pens[s.pen]);
                else Seed(s, PickSpot(cp, 18f, 60f));
            }
            // Where the school is going.
            if (s.pen >= 0)
            {
                float a = t * 0.25f + si;
                s.target = layer.pens[s.pen] + new Vector3(Mathf.Cos(a) * 3f, Mathf.Sin(a * 0.7f), Mathf.Sin(a) * 3f);
            }
            else
            {
                s.retarget -= dt;
                if ((s.target - s.centre).sqrMagnitude < 16f || s.retarget <= 0f) { s.target = PickSpot(cp, 15f, 70f); s.retarget = Random.Range(10f, 20f); }
                if ((s.centre - cp).sqrMagnitude > 150f * 150f) Seed(s, PickSpot(cp, 40f, 70f));
            }
            // Scatter from the camera.
            Vector3 away = s.centre - cp;
            bool fleeing = away.sqrMagnitude < 14f * 14f;
            if (fleeing && s.pen < 0) s.target = s.centre + away.normalized * 25f;
            Vector3 want = s.target - s.centre;
            float spd = fleeing ? 5f : 1.8f;
            s.vel = Vector3.Lerp(s.vel, want.sqrMagnitude > 1e-4f ? want.normalized * spd : Vector3.zero, dt * 1.5f);
            s.centre += s.vel * dt;
            if (Band(s.centre, out float clo, out float chi)) s.centre.y = Mathf.Clamp(s.centre.y, clo + 1f, chi - 1f);

            for (int i = 0; i < PerSchool; i++)
            {
                Vector3 p = s.p[i], v = s.v[i];
                Vector3 acc = (s.centre - p) * 0.8f + (s.vel - v) * 0.9f;
                for (int j = 0; j < PerSchool; j++)
                {
                    if (j == i) continue;
                    Vector3 dv = p - s.p[j];
                    float d2 = dv.sqrMagnitude;
                    if (d2 < 1.2f) acc += dv * (0.9f / (d2 + 0.05f));
                }
                Vector3 dc = p - cp;
                float dcl = dc.magnitude;
                bool scared = dcl < 9f;
                if (scared) acc += dc / Mathf.Max(0.3f, dcl) * (9f - dcl) * 6f;
                if (Band(p, out float lo, out float hi))
                {
                    if (p.y < lo) acc.y += (lo - p.y) * 5f;
                    if (p.y > hi) acc.y -= (p.y - hi) * 5f;
                }
                v += acc * dt;
                float sp = v.magnitude, max = scared ? 9f : (fleeing ? 6f : 3.2f);
                if (sp > max) v *= max / sp;
                else if (sp < 0.8f) v = (sp > 1e-4f ? v / sp : Vector3.forward) * 0.8f;
                p += v * dt;
                s.p[i] = p; s.v[i] = v;
                var look = new Vector3(v.x, v.y * 0.5f, v.z);
                s.m[i] = Matrix4x4.TRS(p, Quaternion.LookRotation(look.sqrMagnitude > 1e-6f ? look : Vector3.forward, Vector3.up), Vector3.one * s.size * (0.85f + 0.3f * ((i * 7) % 5) / 5f));
            }
            var rp = new RenderParams(s.mat) { worldBounds = new Bounds(s.centre, new Vector3(60f, 40f, 60f)), shadowCastingMode = ShadowCastingMode.Off, receiveShadows = true };
            Graphics.RenderMeshInstanced(rp, mesh, 0, s.m);
        }
    }

    // ---- the creature in the murk -------------------------------------------------------------

    Material creatureMat;
    float creatureTimer, creatureLife;
    Vector3 creaturePos, creatureDir;
    bool creatureOn;

    void UpdateCreature(Vector3 cp, float dt)
    {
        if (!creatureOn)
        {
            creatureTimer -= dt;
            if (creatureTimer > 0f) return;
            // Somewhere at the edge of sight, swimming across the view.
            float dist = fogEnd * 0.8f;
            Vector3 f = cam.transform.forward; f.y = 0f;
            if (f.sqrMagnitude < 1e-4f) f = Vector3.forward;
            f = Quaternion.Euler(0f, Random.Range(-50f, 50f), 0f) * f.normalized;
            creaturePos = cp + f * dist;
            float lo = cp.y - 12f, hi = cp.y + 12f;
            if (Band(creaturePos, out float blo, out float bhi)) { lo = Mathf.Max(lo, blo + 6f); hi = Mathf.Min(hi, bhi - 4f); }
            if (hi < lo) { creatureTimer = 5f; return; }
            creaturePos.y = Random.Range(lo, hi);
            creatureDir = Vector3.Cross(Vector3.up, f) * (Random.value < 0.5f ? 1f : -1f);
            creatureLife = 38f;
            creatureOn = true;
        }
        creatureLife -= dt;
        creaturePos += creatureDir * 4.5f * dt;
        if (creatureLife <= 0f) { creatureOn = false; creatureTimer = Random.Range(50f, 100f); return; }
        float sway = Mathf.Sin(Time.time * 0.4f) * 6f;
        var rot = Quaternion.LookRotation(creatureDir, Vector3.up) * Quaternion.Euler(0f, sway, 0f);
        var rp = new RenderParams(creatureMat) { worldBounds = new Bounds(creaturePos, new Vector3(120f, 60f, 120f)), shadowCastingMode = ShadowCastingMode.Off };
        Graphics.RenderMesh(rp, BattlefieldSeabed.FishMesh(), 0, Matrix4x4.TRS(creaturePos, rot, new Vector3(11f, 8f, 42f)));
        // A trailing fin pair, so it reads as a beast and not a big fish.
        Graphics.RenderMesh(rp, BattlefieldSeabed.FishMesh(), 0, Matrix4x4.TRS(creaturePos + rot * new Vector3(0f, -1.5f, 6f), rot * Quaternion.Euler(0f, 0f, 90f), new Vector3(4f, 22f, 10f)));
    }

    void OnDestroy()
    {
        Shader.SetGlobalFloat(IdCamDepth, 0f);
        foreach (var m in ownMats) if (m != null) Destroy(m);
        ownMats.Clear();
        if (rayMesh != null) Destroy(rayMesh);
        if (fxRoot != null) Destroy(fxRoot);
    }
}
