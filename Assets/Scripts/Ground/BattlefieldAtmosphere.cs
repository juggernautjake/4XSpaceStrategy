using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// WORLD CONDITIONS ON THE BATTLEFIELD (2026-12-18, docs/ground-warfare-design.md §3.4, stage G3).
///
/// Design §3.4: "Different worlds play differently" — the sky and light of a battle come from the world
/// it is fought on. Kept simple, all from the 4X data:
///   Air        CelestialBody.atmosphereThickness: none -> a black sky, no fog, dim ambient, hard and
///              full-strength shadows; thick -> a bright sky, fog that closes in, soft shadows.
///   Sun        the host star's colour (StarData.color, normalised) for the sun light.
///   Day/night  an hour of the day (0..24) sets the sun's angle; at night a faint bluish moonlight.
///   Heat/cold  the centre cell's temperature: hot worlds get a warm heat-haze tint and shorter sight,
///              cold worlds a whiter, bluer haze (snow on the ground is done by the builder).
/// Everything changed here (RenderSettings, the camera's clear, URP's shadow distance) is saved and
/// put back by Restore.
public static class BattlefieldAtmosphere
{
    public sealed class Saved
    {
        public AmbientMode ambientMode;
        public Color ambientLight;
        public SphericalHarmonicsL2 ambientProbe;
        public bool fog;
        public Color fogColor;
        public FogMode fogMode;
        public float fogStart, fogEnd, fogDensity;
        public Light sun;
        public float shadowDistance = -1f;
    }

    public struct Conditions
    {
        public float air;          // 0..1 atmosphere thickness
        public float celsius;      // centre cell
        public Color star;         // normalised star colour
        public Color skyDay;       // the sky colour at noon
    }

    public static Conditions Read(BattlefieldData d)
    {
        var b = d.body;
        var c = new Conditions { air = Mathf.Clamp01(b.atmosphereThickness), celsius = 15f, star = Color.white };
        var centre = d.CellAt(new Vector2Int(d.cx, d.cy));
        if (centre != null) c.celsius = centre.celsius;
        if (b.hostStar != null)
        {
            var s = b.hostStar.color;
            float m = Mathf.Max(0.001f, Mathf.Max(s.r, Mathf.Max(s.g, s.b)));
            c.star = Color.Lerp(new Color(s.r / m, s.g / m, s.b / m), Color.white, 0.35f);
        }
        var sky = Color.Lerp(new Color(0.42f, 0.62f, 0.92f), c.star * new Color(0.7f, 0.8f, 0.95f), 0.25f);
        if (c.celsius > 60f) sky = Color.Lerp(sky, new Color(0.85f, 0.66f, 0.38f), Mathf.Clamp01((c.celsius - 60f) / 180f));
        if (c.celsius < -15f) sky = Color.Lerp(sky, new Color(0.78f, 0.84f, 0.93f), 0.3f);
        c.skyDay = sky;
        return c;
    }

    public static Saved Save()
    {
        var s = new Saved
        {
            ambientMode = RenderSettings.ambientMode, ambientLight = RenderSettings.ambientLight, ambientProbe = RenderSettings.ambientProbe,
            fog = RenderSettings.fog, fogColor = RenderSettings.fogColor, fogMode = RenderSettings.fogMode,
            fogStart = RenderSettings.fogStartDistance, fogEnd = RenderSettings.fogEndDistance, fogDensity = RenderSettings.fogDensity,
            sun = RenderSettings.sun,
        };
        if (GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp) s.shadowDistance = urp.shadowDistance;
        return s;
    }

    public static void Restore(Saved s)
    {
        if (s == null) return;
        RenderSettings.ambientMode = s.ambientMode;
        RenderSettings.ambientLight = s.ambientLight;
        RenderSettings.ambientProbe = s.ambientProbe;
        RenderSettings.fog = s.fog;
        RenderSettings.fogColor = s.fogColor;
        RenderSettings.fogMode = s.fogMode;
        RenderSettings.fogStartDistance = s.fogStart;
        RenderSettings.fogEndDistance = s.fogEnd;
        RenderSettings.fogDensity = s.fogDensity;
        RenderSettings.sun = s.sun;
        if (s.shadowDistance >= 0f && GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp) urp.shadowDistance = s.shadowDistance;
    }

    /// Make the sun light (parented under `parent`) and set sky, fog and ambient for `hour` (0..24).
    public static Light Apply(BattlefieldData d, Transform parent, Camera cam, float hour)
    {
        var go = new GameObject("BattlefieldSun");
        go.transform.SetParent(parent, false);
        var sun = go.AddComponent<Light>();
        sun.type = LightType.Directional;
        sun.shadows = LightShadows.Soft;
        RenderSettings.sun = sun;
        if (GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp) urp.shadowDistance = Mathf.Max(urp.shadowDistance, 700f);
        SetHour(d, sun, cam, hour);
        return sun;
    }

    /// Daylight 0 (night) .. 1 (high sun) for an hour.
    public static float SunElevation(float hour) => Mathf.Sin((Mathf.Repeat(hour, 24f) - 6f) / 12f * Mathf.PI) * 62f;

    public static void SetHour(BattlefieldData d, Light sun, Camera cam, float hour)
    {
        var c = Read(d);
        float elev = SunElevation(hour);
        float day = Mathf.Clamp01(elev / 25f + 0.15f);           // twilight fades in below the horizon
        bool night = elev < -3f;
        // Window lights in the building library (BuildingModels) come on through dusk.
        BuildingModels.SetNight(BuildingModels.NightFromElevation(elev));
        // ...and glowing plants (alien grass tips, fungus gills, crystals) brighten (2026-12-18, Battlefield/Foliage).
        Shader.SetGlobalFloat("_BattlefieldNight", BuildingModels.NightFromElevation(elev));
        float az = Mathf.Repeat(hour, 24f) * 15f + 30f;
        float lightElev = night ? 35f : Mathf.Max(elev, 4f);       // the moon stands in at night
        sun.transform.rotation = Quaternion.Euler(lightElev, az, 0f);

        float air = c.air;
        float airS = Mathf.Sqrt(air);
        if (night)
        {
            sun.color = new Color(0.55f, 0.65f, 0.9f);
            sun.intensity = 0.12f;
        }
        else
        {
            // Low sun through thick air reddens.
            var tint = Color.Lerp(Color.white, new Color(1f, 0.62f, 0.38f), Mathf.Clamp01(1f - elev / 18f) * airS);
            sun.color = c.star * tint;
            sun.intensity = Mathf.Lerp(1.75f, 1.15f, air) * Mathf.Lerp(0.55f, 1f, day);
        }
        sun.shadowStrength = Mathf.Lerp(1f, 0.72f, air);

        // Sky: black without air; with air, the day sky, darkening toward night.
        var sky = Color.Lerp(Color.black, c.skyDay, airS) * Mathf.Lerp(0.04f, 1f, day);
        if (!night && elev < 12f && air > 0.05f) sky = Color.Lerp(sky, new Color(0.85f, 0.5f, 0.35f) * day, (1f - elev / 12f) * 0.5f * airS);
        if (cam != null) { cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = sky; }

        // Ambient: sky light from above, a little bounce from below. Without air it is nearly black (sharp shadows).
        var ambSky = Color.Lerp(new Color(0.05f, 0.05f, 0.06f), c.skyDay * 0.62f, airS) * Mathf.Lerp(0.25f, 1f, day);
        var sh = new SphericalHarmonicsL2();
        sh.AddAmbientLight(ambSky * 0.75f);
        sh.AddDirectionalLight(Vector3.up, ambSky * 0.6f, 1f);
        sh.AddDirectionalLight(Vector3.down, new Color(0.25f, 0.22f, 0.18f) * ambSky.grayscale * 0.5f, 1f);
        RenderSettings.ambientMode = AmbientMode.Custom;
        RenderSettings.ambientProbe = sh;
        RenderSettings.ambientLight = ambSky;

        // Fog: air scatters; heat hazes; cold whitens.
        if (air > 0.02f)
        {
            float start = Mathf.Lerp(1400f, 120f, air), end = Mathf.Lerp(9000f, 1100f, air);
            var fogC = Color.Lerp(sky, c.skyDay * Mathf.Lerp(0.3f, 1f, day), 0.4f);
            if (c.celsius > 40f)
            {
                float k = Mathf.Clamp01((c.celsius - 40f) / 80f);
                end *= Mathf.Lerp(1f, 0.6f, k); start *= Mathf.Lerp(1f, 0.5f, k);
                fogC = Color.Lerp(fogC, new Color(0.88f, 0.76f, 0.55f) * Mathf.Lerp(0.3f, 1f, day), k * 0.6f);
            }
            else if (c.celsius < -10f)
            {
                float k = Mathf.Clamp01((-10f - c.celsius) / 40f);
                end *= Mathf.Lerp(1f, 0.75f, k);
                fogC = Color.Lerp(fogC, new Color(0.85f, 0.88f, 0.94f) * Mathf.Lerp(0.3f, 1f, day), k * 0.5f);
            }
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogStartDistance = start;
            RenderSettings.fogEndDistance = end;
            RenderSettings.fogColor = fogC;
        }
        else RenderSettings.fog = false;
    }
}
