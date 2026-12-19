using UnityEngine;

// Gives a 3D body the look of its own surface: wraps the generated surface texture around the
// sphere (so the globe matches the map view exactly) and adds a sensible atmosphere shell for
// bodies that should have one. Airless worlds (moons, asteroids, barren rock) get no atmosphere.
public static class PlanetAppearance
{
    // Updates ONLY the surface texture (no atmosphere churn) — used for live terrain editing and, now,
    // for every terraforming morph tick (so the orbiting 3D model reflects terraforming exactly as the
    // 2D map does — both go through SurfaceTextureRenderer/SampleNormalized on body.terrainParams).
    public static void RefreshTexture(CelestialBody body, GameObject go)
    {
        if (go == null) return;
        var rend = go.GetComponent<Renderer>();
        if (rend == null) return;
        // Read the GRID tiles (BuildGrid) rather than re-sampling the noise (Build): the grid carries the
        // neighbour-aware clean-up — connected oceans, inland lakes, coastal beaches — that per-pixel
        // sampling can't reproduce, so the 3D globe now shows exactly the map the Planet View does. Falls
        // back to the noise render only if the surface grid somehow isn't built yet.
        Texture2D tex = SurfaceTextureRenderer.BuildGrid(body) ?? SurfaceTextureRenderer.Build(body);
        if (tex == null) return;
        tex.wrapMode = TextureWrapMode.Repeat;
        tex.filterMode = FilterMode.Bilinear;   // smooth the globe so it isn't blocky up close (the flat map keeps its own crisp texture)
        var m = rend.material;
        // Build() allocates a fresh Texture2D every call, and terraforming refreshes the globe ~once a
        // second for minutes — so the previous surface texture has to be released or it leaks steadily
        // (the 2D map path already destroys its old texture; this one didn't). The old texture is always
        // one we made here on a prior call (or null on first apply), never a shared asset.
        var old = m.mainTexture as Texture2D;
        m.mainTexture = tex;
        if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
        if (old != null && old != tex) Object.Destroy(old);
        m = GlobeSurface.Install(body, go, m);   // re-derive the sloped corners for the new grid
        FallbackToLatLong(body, m, ref tex);
    }

    /// Is this material drawn by the globe surface shader (which reads the grid in its own layout)?
    public static bool OnGlobeShader(Material m)
        => m != null && m.shader != null && m.shader.name == GlobeSurface.ShaderName;

    /// A plain UV-mapped sphere (URP/Lit, when the surface shader is missing or unsupported) needs a
    /// lat/long picture. On a lat/long grid the grid texture is one; a cube-sphere's atlas is not, so it
    /// is swapped for the equirectangular render (SurfaceTextureRenderer.BuildLatLong).
    static void FallbackToLatLong(CelestialBody body, Material m, ref Texture2D tex)
    {
        if (m == null || body?.surface == null || OnGlobeShader(m) || !SphereGrid.IsCube(body.surface)) return;
        var ll = SurfaceTextureRenderer.BuildLatLong(body);
        if (ll == null) return;
        ll.wrapMode = TextureWrapMode.Repeat;
        ll.filterMode = FilterMode.Bilinear;
        if (tex != null && tex != ll) Object.Destroy(tex);
        tex = ll;
        m.mainTexture = tex;
        if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
    }

    // Where a world's face goes (2026-12-18, docs/performance-2026-12-18.md): inclusive timings, shown by
    // the perf overlay and the Unity Profiler under these names.
    static readonly PerfSection PerfApply = PerfProbe.Section("Face.Apply");
    static readonly PerfSection PerfGrid = PerfProbe.Section("Face.Apply.GridTexture");
    static readonly PerfSection PerfGlobe = PerfProbe.Section("Face.Apply.Globe");
    static readonly PerfSection PerfLava = PerfProbe.Section("Face.Apply.Lava");
    static readonly PerfSection PerfAir = PerfProbe.Section("Face.Apply.Atmosphere");
    static readonly PerfSection PerfClouds = PerfProbe.Section("Face.Apply.Clouds");

    public static void Apply(CelestialBody body, GameObject go)
    {
        using var perf = PerfApply.Measure();
        // Rock shape first: GlobeSurface.Install records the mesh on the object as its original.
        AsteroidMesh.Apply(body, go);
        var rend = go.GetComponent<Renderer>();
        if (rend != null)
        {
            // Grid-based (BuildGrid) so the globe matches the Planet View map exactly — same connected
            // oceans, lakes and beaches — instead of a noise render that skips the grid clean-up.
            Texture2D tex;
            using (PerfGrid.Measure()) tex = SurfaceTextureRenderer.BuildGrid(body) ?? SurfaceTextureRenderer.Build(body);
            if (tex == null) return;
            tex.wrapMode = TextureWrapMode.Repeat; // wraps cleanly around longitude
            tex.filterMode = FilterMode.Bilinear;  // smooth on the sphere (the 2D map keeps its own crisp point-filtered texture)
            var m = rend.material;
            // THE GLOBE IS THE MAP (2026-12-17): the surface shader draws the grid, sloped corners, lens,
            // marks and grid lines on the sphere (GlobeSurface). Stays URP/Lit if the shader is missing.
            using (PerfGlobe.Measure()) m = GlobeSurface.Install(body, go, m);
            m.mainTexture = tex;
            if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
            FallbackToLatLong(body, m, ref tex);
            m.color = Color.white;
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", Color.white);
            if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", 0.1f);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", body.type == CelestialBodyType.OceanPlanet ? 0.5f : 0.15f);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0f);

            // MOLTEN GROUND GLOWS, AND ONLY MOLTEN GROUND (2026-12-14).
            //
            // Volcanic worlds used to get one uniform red emission over the whole sphere, so the basalt,
            // the ash and the lava all glowed the same — a dull red ball rather than a dark world with
            // fire in its cracks. The emission is now a MAP: magma fields, molten rock and volcanoes in
            // their own colours, black everywhere else. Bloom (PostFxController) picks up the hot texels.
            // Any world with lava gets it, whatever its type; a world with none gets no emission at all.
            using (PerfLava.Measure()) ApplyLavaGlow(body, go, m);

            // Optionally layer in a dropped-in CC0 detail pack (no-op if none present).
            AssetIntegration.ApplyPlanetDetail(m, body.type);
        }

        // The unidentified-world rim BodyFog paints goes the moment the real face is on.
        var fogRim = go.transform.Find(BodyFog.RimName);
        if (fogRim != null) DestroyShell(fogRim.gameObject);

        using (PerfAir.Measure()) AddAtmosphere(body, go);
        using (PerfClouds.Measure()) AddClouds(body, go);

        // RE-ASSERT CONCEALMENT LAST.
        //
        // The two calls above DESTROY and REBUILD the atmosphere and cloud shells, and the new ones
        // arrive with their renderers enabled — so a world that is hidden, cloaked or undiscovered would
        // sprout a glowing haze and a cloud ball the next time anything re-applied its appearance. That
        // happens more often than it sounds: RefreshFog runs on every Dev Mode toggle, BodyFog runs when
        // a survey completes, and UnitManager runs it when a probe reveals a world. Cheap and idempotent
        // on a visible body — ConcealBinding.Set returns immediately when there is nothing to conceal.
        VisibilityService.Apply(body);
    }

    // A slowly-drifting cloud shell for worlds with real air, sat just above the surface and below the
    // atmosphere haze. Deterministic (seeded from the world's terrain seed) so it's stable across
    // re-renders and reloads, and it rotates a touch faster than the planet so the weather visibly moves.
    /// Public for the same reason as AddAtmosphere: the preview and the real world must agree.
    public static void AddClouds(CelestialBody body, GameObject go)
    {
        var existing = go.transform.Find("Clouds");
        if (existing != null)
        {
            // Free the cloud texture + material too (destroying the GameObject alone would orphan them).
            // ...except a cloud map CloudLod owns: it keeps it for the next shell (same world, same map).
            var oldMr = existing.GetComponent<MeshRenderer>();
            if (oldMr != null && oldMr.sharedMaterial != null)
            {
                var oldTex = oldMr.sharedMaterial.mainTexture;
                if (oldTex != null && !CloudLod.Owns(go, oldTex)) Object.Destroy(oldTex);
                Object.Destroy(oldMr.sharedMaterial);
            }
            Object.Destroy(existing.gameObject);
        }

        // Airless bodies get none; a gas giant's whole surface is already cloud; a world with almost no air
        // stays clear.
        if (body.type == CelestialBodyType.GasGiant) return;
        if (body.atmosphereThickness < 0.14f) return;

        // 2026-12-18: a smooth sphere (no facets on the limb) and a deck LIT by the star (Planet/Clouds),
        // so the night side is dark and the terminator warms. Sprites/Default stays as the fallback.
        var shell = new GameObject("Clouds");
        shell.AddComponent<MeshFilter>().sharedMesh = GlobeSurface.SphereMesh(GraphicsQuality.CloudSegments);   // 96 at Medium (2026-12-18 clouds dial)
        var mr = shell.AddComponent<MeshRenderer>();
        shell.transform.SetParent(go.transform, false);
        shell.transform.localScale = Vector3.one * 1.018f;   // hugs the surface, under the air

        if (!cloudLooked) { cloudLooked = true; cloudShader = Resources.Load<Shader>("Shaders/PlanetClouds"); }
        bool lit = cloudShader != null && cloudShader.isSupported;
        var mat = new Material(lit ? cloudShader : Shader.Find("Sprites/Default"));   // fallback: unlit transparent
        // Volcanic worlds get a dirty ash-grey haze; a runaway greenhouse a sulphur-cream overcast (see
        // AddAtmosphere); everything else, white water cloud.
        mat.color = AtmosphereRules.IsRunawayGreenhouse(body) ? GreenhouseCloud
            : body.type == CelestialBodyType.VolcanicPlanet ? new Color(0.55f, 0.5f, 0.48f, 1f)
            : Color.white;
        if (lit) SetRimSun(mat, body, shell.transform);
        mr.material = mat;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;

        shell.AddComponent<SelfSpin>().speed = 3.5f;   // gentle weather drift on top of the planet's own spin

        // LAZY ON THE MAP (2026-12-18, docs/performance-2026-12-18.md). The cloud map is the most expensive
        // part of a world's face (~2 million Perlin lookups). A world's REAL map visual gets it from CloudLod:
        // built on a worker thread the first time the world comes near being seen, kept across re-applies,
        // and the shell hidden below ~3 px. Previews (Inspector, loading screen, menu) build it here, now.
        if (CloudLod.Enabled && body.visualObject == go)
            CloudLod.Bind(body, go, shell, mat, CloudKey.Of(body));
        else
            mat.mainTexture = CloudTexture(body);
    }

    // A wrapping cloud texture: soft FBm noise as white with a varying alpha, thresholded so there are real
    // gaps of clear sky. Thicker air -> more coverage. Sized modestly (clouds are soft, so they don't need
    // the surface's resolution) and bilinear so they read as soft weather rather than pixels.
    static Shader cloudShader; static bool cloudLooked;

    /// The cloud map (2026-12-18 rewrite). Sampled on the 3D direction of each texel (three-plane noise),
    /// so it has no seam at the date line and no pinch at the poles, which the old 128 x 64 map had both
    /// of. Weather is banded the way real circulation bands it: a cloudy equator, clear subtropics,
    /// stormy mid-latitudes; and a domain warp curls the cloud into swirls and streaks.
    static Texture2D CloudTexture(CelestialBody body)
    {
        var key = CloudKey.Of(body);
        var tex = NewCloudTexture(key.Width);
        tex.SetPixels32(CloudPixels(key));
        tex.Apply(true);
        return tex;
    }

    public const int CloudW = 384, CloudH = 192;

    /// An empty cloud map texture with the cloud deck's sampling settings. `width` from the clouds dial
    /// (GraphicsQuality.CloudMapWidth via CloudKey.Width; CloudW at Medium); the height is half of it.
    public static Texture2D NewCloudTexture(int width = CloudW)
    {
        if (width <= 0) width = CloudW;
        var tex = new Texture2D(width, width / 2, TextureFormat.RGBA32, true)
        {
            name = "Clouds",
            wrapMode = TextureWrapMode.Repeat,
            filterMode = FilterMode.Trilinear,
            anisoLevel = 4,
        };
        tex.wrapModeV = TextureWrapMode.Clamp;
        return tex;
    }

    /// The cloud map's texels. PURE: reads only the key (no body, no Unity objects) and Mathf, whose
    /// PerlinNoise is native and marked thread-safe, so CloudLod runs it on a worker thread.
    public static Color32[] CloudPixels(CloudKey key)
    {
        int w = key.Width, h = w / 2;   // 384 x 192 at Medium (2026-12-18 clouds dial)
        float seed = (key.terrainSeed % 10007) * 0.0137f + 13f;
        float coverage = Mathf.Clamp01(key.atmosphere) * 0.5f + 0.15f;   // 0.15..0.65
        // A greenhouse world is overcast pole to pole — the surface is never seen through it. Banding in
        // the deck still shows, so it reads as weather rather than a painted ball.
        bool greenhouse = key.greenhouse;
        if (greenhouse) coverage = 0.97f;
        var px = new Color32[w * h];
        for (int y = 0; y < h; y++)
        {
            float vv = (y + 0.5f) / h;
            float lat = (vv - 0.5f) * 180f;
            float alat = Mathf.Abs(lat);
            // Circulation bands: +equatorial convergence, -subtropical highs, +storm tracks near 55.
            float band = greenhouse ? 0f
                : 0.16f * Mathf.Exp(-alat * alat / 120f) - 0.14f * Mathf.Exp(-(alat - 25f) * (alat - 25f) / 90f)
                  + 0.12f * Mathf.Exp(-(alat - 55f) * (alat - 55f) / 160f) - 0.06f * Mathf.Clamp01((alat - 75f) / 15f);
            for (int x = 0; x < w; x++)
            {
                Vector3 d = SphereNoise.Dir((x + 0.5f) / w, vv);
                // Domain warp: bend the sampling point by a low-frequency field for swirls; stretch east-west.
                Vector3 q = d * 2.2f;
                Vector3 warp = new Vector3(Tri(q + new Vector3(seed, 0, 0), 1) - 0.5f, Tri(q + new Vector3(0, seed, 0), 1) - 0.5f, Tri(q + new Vector3(0, 0, seed), 1) - 0.5f);
                Vector3 p = d * 3.4f + warp * 1.1f;
                p.y *= 1.8f;
                float n = Tri(p + new Vector3(seed, seed * 0.7f, seed * 0.3f), 4);
                float a = Mathf.Clamp01((n + band - (1f - coverage)) * 3.4f);
                a = a * a * (3f - 2f * a);
                // Fine wisps at the edges of decks.
                if (a > 0.02f && a < 0.9f) a *= 0.8f + 0.4f * Tri(d * 14f + new Vector3(seed, seed, seed), 2);
                px[y * w + x] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(a) * 215f));
            }
        }
        return px;
    }

    /// Three-plane Perlin fBm on a 3D point, 0..1: seamless on a sphere.
    static float Tri(Vector3 p, int octaves)
    {
        float sum = 0f, amp = 1f, norm = 0f, f = 1f;
        for (int o = 0; o < octaves; o++)
        {
            float a = Mathf.PerlinNoise(p.x * f + 11.3f * o, p.y * f + 3.1f);
            float b = Mathf.PerlinNoise(p.y * f + 7.7f, p.z * f + 5.9f * o);
            float c = Mathf.PerlinNoise(p.z * f + 2.3f * o, p.x * f + 9.4f);
            sum += (a + b + c) / 3f * amp; norm += amp;
            amp *= 0.5f; f *= 2.1f;
        }
        // Averaging three planes flattens contrast toward 0.5; stretch it back out.
        return Mathf.Clamp01((sum / norm - 0.5f) * 1.9f + 0.5f);
    }

    /// The colour of this kind of world's air, for anything that needs to match it — the survey veil,
    /// principally. Public so there is ONE table of atmosphere colours rather than a second one kept in
    /// step by hand, which is how a world ends up with a blue sky and an orange fog over its map.
    /// A runaway greenhouse's sky: Venus's sulphuric-acid cloud deck, cream-yellow and opaque.
    static readonly Color GreenhouseHaze = new Color(0.96f, 0.80f, 0.42f, 0.42f);
    static readonly Color GreenhouseCloud = new Color(0.94f, 0.84f, 0.58f, 1f);

    public static bool AtmosphereColorOf(CelestialBodyType t, out Color color)
        => HasAtmosphere(t, out color, out _);

    static bool HasAtmosphere(CelestialBodyType t, out Color color, out float thickness)
    {
        switch (t)
        {
            case CelestialBodyType.OceanPlanet:   color = new Color(0.40f, 0.62f, 1.00f, 0.28f); thickness = 1.10f; return true;
            case CelestialBodyType.RockyPlanet:   color = new Color(0.55f, 0.72f, 1.00f, 0.20f); thickness = 1.08f; return true;
            case CelestialBodyType.IcePlanet:     color = new Color(0.65f, 0.88f, 1.00f, 0.18f); thickness = 1.07f; return true;
            case CelestialBodyType.VolcanicPlanet:color = new Color(1.00f, 0.45f, 0.22f, 0.20f); thickness = 1.08f; return true;
            // A GAS GIANT'S SHELL HUGS THE SPHERE — 1.02, not 1.14.
            //
            // "Make the sphere representing Gas Giants atmospheres in solar system view much closer to
            // the actual size of the sphere representing the planet. My reasoning is that Gas Giants
            // surfaces that we can see IS the atmosphere."
            //
            // That reasoning is exactly right and it is why this was wrong. On a rocky world the shell
            // is a real object: there is a solid surface and then, above it, air — so drawing a
            // boundary 8% out says something true. A giant has no such boundary. The banded cloud deck
            // the terrain generator draws IS the atmosphere, so a second shell standing 14% off it was
            // drawing an edge that does not exist, and at a giant's size that edge was several units of
            // visible haze. What is left at 1.02 is a limb glow, which is the only part of the effect
            // that was ever describing anything.
            case CelestialBodyType.GasGiant:      color = new Color(0.92f, 0.78f, 0.52f, 0.34f); thickness = 1.02f; return true;
            default: color = Color.clear; thickness = 1f; return false; // Moon / Asteroid / Barren: airless
        }
    }

    // ============================================================================================
    // THE LIMB GLOW (2026-12-14)
    //
    // Shells are drawn with Resources/Shaders/PlanetAtmosphere: a fresnel rim, bright where the line of
    // sight grazes the air and clear over the middle of the disc, lit on the side facing the system's
    // star. The old flat Sprites/Default shell is the fallback if the shader is missing or unsupported.
    // ============================================================================================
    static Shader rimShader;
    static bool rimShaderLooked;

    /// A new rim material, or null if the shader cannot be had (the caller falls back).
    /// The scattering mesh is this much larger than the air it draws (Planet/AtmosphereScatter _MeshPad).
    public const float ScatterPad = 1.06f;
    static Shader scatterShader; static bool scatterLooked;

    /// The light-scattering atmosphere material (2026-12-18), or null if the shader isn't available.
    /// The table colour is the sky's colour; scattering strength per channel is that colour raised to 2.5
    /// (Earth's sky blue comes out near the real Rayleigh ratio), so the complement survives long paths
    /// and every sky gets its own sunset.
    public static Material NewScatterMaterial(CelestialBody body, Color sky, float thickness, float air, bool giant, bool greenhouse)
    {
        if (!scatterLooked)
        {
            scatterLooked = true;
            scatterShader = Resources.Load<Shader>("Shaders/PlanetAtmosphereScatter");
            if (scatterShader == null) Debug.LogWarning("[PlanetAppearance] Shaders/PlanetAtmosphereScatter not found; atmospheres use the limb rim.");
        }
        if (scatterShader == null || !scatterShader.isSupported) return null;
        var m = new Material(scatterShader) { name = "PlanetAir" };
        var beta = new Color(Mathf.Pow(Mathf.Max(0.02f, sky.r), 2.5f), Mathf.Pow(Mathf.Max(0.02f, sky.g), 2.5f), Mathf.Pow(Mathf.Max(0.02f, sky.b), 2.5f), 1f);
        m.SetColor("_Color", beta);
        m.SetFloat("_PlanetRatio", 1f / Mathf.Max(1.005f, thickness));
        m.SetFloat("_MeshPad", ScatterPad);
        if (giant)
        {
            // A giant's visible deck IS its air: a thin, bright limb in the giant's own colour.
            // Tuned 2026-12-18 by screenshot: thicker hid the bands under a grey veil.
            m.SetFloat("_Density", 0.5f); m.SetFloat("_ScaleHeight", 0.3f); m.SetFloat("_Intensity", 1.2f);
            m.SetFloat("_Mie", 0.05f);
        }
        else if (greenhouse)
        {
            m.SetFloat("_Density", 4.5f); m.SetFloat("_ScaleHeight", 0.5f); m.SetFloat("_Intensity", 1.6f);
            m.SetFloat("_Mie", 0.5f);
        }
        else
        {
            m.SetFloat("_Density", Mathf.Lerp(0.5f, 2.2f, air));
            m.SetFloat("_ScaleHeight", 0.3f);
            m.SetFloat("_Intensity", Mathf.Lerp(1.3f, 2.0f, air));
            m.SetFloat("_Mie", Mathf.Lerp(0.15f, 0.35f, air));
        }
        return m;
    }

    public static Material NewRimMaterial(Color color, float power, float intensity, float haze)
    {
        if (!rimShaderLooked)
        {
            rimShaderLooked = true;
            rimShader = Resources.Load<Shader>("Shaders/PlanetAtmosphere");
            if (rimShader == null) Debug.LogWarning("[PlanetAppearance] Shaders/PlanetAtmosphere not found; atmospheres fall back to flat shells.");
        }
        if (rimShader == null || !rimShader.isSupported) return null;
        var m = new Material(rimShader) { name = "PlanetRim" };
        m.SetColor("_Color", color);
        m.SetFloat("_Power", power);
        m.SetFloat("_Intensity", intensity);
        m.SetFloat("_Haze", haze);
        return m;
    }

    /// Point the rim's day side at the body's own star. The system pivot is the barycentre and never
    /// moves, so this is set once. Left off (an even rim) when there is no system, and on a preview
    /// stage parked far from the galaxy (the Inspector globe, the menu showcase) whose light is its own.
    public static void SetRimSun(Material m, CelestialBody body, Transform shell)
    {
        if (m == null || !m.HasProperty("_SunPos")) return;
        var sys = SystemPresence.SystemOf(body);
        Vector4 sun = Vector4.zero;
        if (sys != null && sys.pivot != null && shell != null)
        {
            Vector3 p = sys.pivot.position;
            if ((p - shell.position).sqrMagnitude < 50000f * 50000f) sun = new Vector4(p.x, p.y, p.z, 1f);
        }
        m.SetVector("_SunPos", sun);
    }

    /// Destroy a shell AND the material instance it owns (destroying the GameObject alone orphans it).
    public static void DestroyShell(GameObject shell)
    {
        if (shell == null) return;
        var r = shell.GetComponent<Renderer>();
        if (r != null && r.sharedMaterial != null) Object.Destroy(r.sharedMaterial);
        Object.Destroy(shell);
    }

    // ---- The lava map (2026-12-14) ----

    static bool IsLava(TerrainType t)
        => t == TerrainType.MagmaField || t == TerrainType.MoltenRock || t == TerrainType.Volcano;

    static void ApplyLavaGlow(CelestialBody body, GameObject go, Material m)
    {
        var holder = go.GetComponent<PlanetGlowMap>();
        var surf = body.surface;
        Texture2D map = null;
        if (surf != null && surf.tiles != null && body.type != CelestialBodyType.GasGiant
            && m.HasProperty("_EmissionMap") && m.HasProperty("_EmissionColor"))
        {
            int w = surf.width, h = surf.height;
            Color32[] px = null;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    var t = surf.tiles[x, y];
                    if (t == null || !IsLava(t.type)) continue;
                    if (px == null) px = new Color32[w * h];   // black until a lava tile is found
                    // Volcano cores white-hot, open magma orange, pooled melt a deeper amber.
                    px[y * w + x] = t.type == TerrainType.Volcano ? new Color32(255, 170, 70, 255)
                                  : t.type == TerrainType.MagmaField ? new Color32(255, 96, 18, 255)
                                  : new Color32(230, 120, 30, 255);
                }
            if (px != null)
            {
                // ONE TEXEL PER CELL in the grid's own layout: the globe shader samples it with the same
                // grid coordinate as the terrain (the cube atlas on a cube-sphere). Only a plain UV sphere
                // (the shader missing) on a cube needs it redrawn as lat/long.
                if (SphereGrid.IsCube(w, h) && !OnGlobeShader(m))
                {
                    map = SurfaceTextureRenderer.LatLongTexture(px, w, h);
                    map.name = "LavaGlow";
                    map.filterMode = FilterMode.Bilinear;
                    map.Apply(false, true);
                }
                else
                {
                    map = new Texture2D(w, h, TextureFormat.RGBA32, false)
                    {
                        name = "LavaGlow", wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear
                    };
                    map.SetPixels32(px);
                    map.Apply(false, true);   // never read back: drop the CPU copy
                }
            }
        }

        if (map == null)
        {
            if (m.IsKeywordEnabled("_EMISSION")) m.DisableKeyword("_EMISSION");
            if (m.HasProperty("_EmissionColor")) m.SetColor("_EmissionColor", Color.black);
            if (holder != null) holder.Set(null);
            return;
        }

        if (holder == null) holder = go.AddComponent<PlanetGlowMap>();
        holder.Set(map);
        m.SetTexture("_EmissionMap", map);
        m.EnableKeyword("_EMISSION");
        // Over bloom's threshold (1.05) on the hot texels only — the map is black elsewhere.
        m.SetColor("_EmissionColor", new Color(1.6f, 1.6f, 1.6f, 1f));
    }

    /// Public so the loading screen can give its preview sphere the SAME atmosphere the real body
    /// gets — the transition is only seamless if both are the same shell built by the same rule.
    public static void AddAtmosphere(CelestialBody body, GameObject go)
    {
        // Remove any previous atmosphere (e.g. when re-applying) — and its material with it.
        var existing = go.transform.Find("Atmosphere");
        if (existing != null) DestroyShell(existing.gameObject);

        // A RUNAWAY GREENHOUSE (2026-10-11) classifies as Barren — no plates — and Barren is airless in
        // the table below, so a 30-90 atmosphere world was drawn with no sky at all. Its own shell: a
        // dense yellow haze standing well off the surface, whatever the type underneath says.
        bool greenhouse = AtmosphereRules.IsRunawayGreenhouse(body);
        Color color; float thickness;
        if (greenhouse) { color = GreenhouseHaze; thickness = 1.10f; }
        else if (!HasAtmosphere(body.type, out color, out thickness)) return;

        // A gas giant's shell takes that particular giant's colour rather than the one tan-orange every
        // giant used to share. Everything else keeps its per-type colour, because a rocky world's sky is
        // a property of the kind of world it is.
        if (body.type == CelestialBodyType.GasGiant) color = GasGiantPalette.Atmosphere(body);

        // Honor the body's actual atmosphereThickness attribute, not just its type. A small moon can now
        // roll an ice/volcanic/rocky SURFACE (see RollMoonType) while its mass holds essentially no air
        // (its mass is too small to hold any) — such a moon should look airless, so skip the shell when the attribute
        // says there's nothing there. Planets always sit well above this floor, so they're unaffected.
        if (body.atmosphereThickness < 0.06f) return;

        float air = Mathf.Clamp01(body.atmosphereThickness);
        bool giant = body.type == CelestialBodyType.GasGiant;

        // LIGHT SCATTERING (2026-12-18, Jacob: "make the atmosphere of the planets look really good").
        // The shell is traced per pixel (Planet/AtmosphereScatter): blue limb on the day side, warm at the
        // terminator, dark at night, and it hazes the ground under a thick limb. The mesh is a smooth
        // sphere a little larger than the air (ScatterPad) so its facets never show at the soft edge.
        var mat = NewScatterMaterial(body, color, thickness, air, giant, greenhouse);
        GameObject shell;
        if (mat != null)
        {
            shell = new GameObject("Atmosphere");
            shell.AddComponent<MeshFilter>().sharedMesh = GlobeSurface.SphereMesh(96);
            shell.AddComponent<MeshRenderer>();
            shell.transform.SetParent(go.transform, false);
            shell.transform.localScale = Vector3.one * thickness * ScatterPad;
            SetRimSun(mat, body, shell.transform);
            shell.AddComponent<AirShellView>();
        }
        else
        {
            shell = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            shell.name = "Atmosphere";
            var col = shell.GetComponent<Collider>();
            if (col != null) Object.Destroy(col);
            shell.transform.SetParent(go.transform, false);
            shell.transform.localScale = Vector3.one * thickness;

            // The limb glow (2026-12-14), kept as the fallback when the scattering shader is missing.
            var rimColor = new Color(Mathf.Min(1f, color.r * 1.1f + 0.05f), Mathf.Min(1f, color.g * 1.1f + 0.05f),
                                     Mathf.Min(1f, color.b * 1.1f + 0.05f), 1f);
            mat = NewRimMaterial(rimColor,
                                 giant ? 2.2f : 3.0f,
                                 greenhouse ? 1.5f : Mathf.Lerp(0.75f, 1.45f, air),
                                 greenhouse ? 0.22f : giant ? 0.03f : Mathf.Lerp(0.02f, 0.07f, air));
            if (mat != null) SetRimSun(mat, body, shell.transform);
            else
            {
                mat = new Material(Shader.Find("Sprites/Default")); // the old flat shell, as a fallback
                mat.color = color;
            }
        }
        var mr = shell.GetComponent<MeshRenderer>();
        mr.material = mat;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;

        // LOD (2026-12-17, stage 4): a cheap glow ring when small, haze + terminator up close (AtmosphereLod).
        AtmosphereLod.Bind(body, go, shell, mr.sharedMaterial, thickness);
    }
}

/// Switches a scattering air shell between its outside and inside draw modes (2026-12-18): from outside,
/// front faces depth-tested, so the planet and anything nearer hide it correctly; from inside the air
/// (landed), the shell's far side, always drawn.
public class AirShellView : MonoBehaviour
{
    static readonly int CullId = Shader.PropertyToID("_Cull"), ZTestId = Shader.PropertyToID("_ZTest");
    static readonly int VeilId = Shader.PropertyToID("_GroundVeil");
    Renderer rend; int shown = -1; float veil = -1f;

    void LateUpdate()
    {
        if (rend == null) rend = GetComponent<Renderer>();
        var cam = Camera.main;
        if (rend == null || cam == null || !rend.enabled) return;
        float airR = transform.lossyScale.x * 0.5f / PlanetAppearance.ScatterPad;
        int inside = (cam.transform.position - transform.position).sqrMagnitude < airR * airR * 1.02f ? 1 : 0;
        // Landed on this world: the ground is the map, so the air over it is thinned (2026-12-18: the full
        // veil washed the landed view out). Eased so it doesn't pop on landing.
        bool landed = SurfaceCamera.Active && transform.parent != null && SurfaceCamera.Body != null
                      && SurfaceCamera.Body.visualObject == transform.parent.gameObject;
        float want = landed ? 0.3f : 1f;
        float v = veil < 0f ? want : Mathf.MoveTowards(veil, want, Time.unscaledDeltaTime * 1.5f);
        if (v != veil && rend.sharedMaterial != null) { veil = v; rend.sharedMaterial.SetFloat(VeilId, v); }
        if (inside == shown) return;
        shown = inside;
        var m = rend.sharedMaterial;
        if (m == null) return;
        m.SetFloat(CullId, inside == 1 ? (float)UnityEngine.Rendering.CullMode.Front : (float)UnityEngine.Rendering.CullMode.Back);
        m.SetFloat(ZTestId, inside == 1 ? (float)UnityEngine.Rendering.CompareFunction.Always : (float)UnityEngine.Rendering.CompareFunction.LessEqual);
    }
}

/// Owns a globe's lava emission map (2026-12-14), so it is freed on re-apply and with the globe —
/// whoever tears the globe down (system rebuild, Inspector stage, menu showcase) need not know it exists.
public class PlanetGlowMap : MonoBehaviour
{
    Texture2D tex;

    public void Set(Texture2D t)
    {
        if (tex != null && tex != t) Destroy(tex);
        tex = t;
    }

    void OnDestroy() { if (tex != null) Destroy(tex); tex = null; }
}
