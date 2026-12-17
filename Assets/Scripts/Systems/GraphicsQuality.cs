using System;
using UnityEngine;

/// GRAPHICS QUALITY — the one place every level-of-detail system reads its budget from
/// (docs/sphere-surface-spec.md §3, 2026-12-17).
///
/// A preset (Low / Medium / High / Ultra) fills a set of separate dials; the Advanced section of
/// Settings can then move any dial on its own, which flips the preset to Custom. Every LOD system
/// asks for its dial here instead of keeping a private constant, so one setting really does trade
/// fidelity for frame rate across the whole game: the globe, the surface grid, atmospheres, rings
/// and belts, ships, the galaxy backdrop and particles.
///
/// Dials are multipliers or counts chosen so Medium reproduces the game as it looked before this
/// system existed (1.0 everywhere, or the old fixed value), so nothing changes for a player who
/// never opens the settings.
///
/// Saved in PlayerPrefs. `Changed` fires after any change, so a renderer can rebuild what it baked.
public static class GraphicsQuality
{
    public enum Preset { Low = 0, Medium = 1, High = 2, Ultra = 3, Custom = 4 }

    [Serializable]
    public struct Dials
    {
        /// Multiplies every LOD switch distance (bigger = detail kept further out).
        public float lodDistance;
        /// Texels per surface cell on a globe's terrain texture (2..12). Capped by MaxGlobeTexture.
        public int globeTexelsPerCell;
        /// Longest edge, in texels, a globe terrain texture may have.
        public int maxGlobeTexture;
        /// Sphere mesh segments around the equator at the closest LOD (24..256).
        public int sphereSegments;
        /// 0 = no surface grid lines, 1 = lines only up close, 2 = lines fade in from orbit too.
        public int surfaceGridDetail;
        /// 0 = flat glow ring, 1 = shader limb shell, 2 = shell + inner haze + cloud shadows.
        public int atmosphereQuality;
        /// Multiplies how many debris rocks a ring or belt spawns near the camera.
        public float beltDensity;
        /// Multiplies particle counts (explosions, engine trails, construction dust...).
        public float particles;
        /// 0 = simple shaders, 1 = standard, 2 = full (bloom, emission maps, nebula layers).
        public int shaderComplexity;
        /// Multiplies the background star and nebula counts.
        public float backgroundDetail;
    }

    public static readonly Dials Low = new Dials
    {
        lodDistance = 0.6f, globeTexelsPerCell = 2, maxGlobeTexture = 1024, sphereSegments = 32,
        surfaceGridDetail = 1, atmosphereQuality = 0, beltDensity = 0.4f, particles = 0.4f,
        shaderComplexity = 0, backgroundDetail = 0.5f,
    };
    public static readonly Dials Medium = new Dials
    {
        lodDistance = 1f, globeTexelsPerCell = 4, maxGlobeTexture = 2048, sphereSegments = 64,
        surfaceGridDetail = 1, atmosphereQuality = 1, beltDensity = 1f, particles = 1f,
        shaderComplexity = 1, backgroundDetail = 1f,
    };
    public static readonly Dials High = new Dials
    {
        lodDistance = 1.4f, globeTexelsPerCell = 6, maxGlobeTexture = 4096, sphereSegments = 128,
        surfaceGridDetail = 2, atmosphereQuality = 2, beltDensity = 1.5f, particles = 1.3f,
        shaderComplexity = 2, backgroundDetail = 1.4f,
    };
    public static readonly Dials Ultra = new Dials
    {
        lodDistance = 2f, globeTexelsPerCell = 8, maxGlobeTexture = 8192, sphereSegments = 192,
        surfaceGridDetail = 2, atmosphereQuality = 2, beltDensity = 2.2f, particles = 1.6f,
        shaderComplexity = 2, backgroundDetail = 2f,
    };

    const string PresetKey = "gfx.preset";
    const string DialsKey = "gfx.dials";

    static bool loaded;
    static Preset preset = Preset.Medium;
    static Dials dials = Medium;

    /// Fired after the preset or any dial changes.
    public static event Action Changed;

    public static Preset Current { get { Load(); return preset; } }
    public static Dials D { get { Load(); return dials; } }

    public static Dials For(Preset p) => p switch
    {
        Preset.Low => Low,
        Preset.High => High,
        Preset.Ultra => Ultra,
        _ => Medium,
    };

    public static void SetPreset(Preset p)
    {
        Load();
        if (p == Preset.Custom) { preset = Preset.Custom; Save(); return; }
        preset = p;
        dials = For(p);
        Save();
    }

    /// Move dials by hand (Advanced settings). The preset becomes Custom unless the dials still
    /// equal a named preset exactly.
    public static void SetDials(Dials d)
    {
        Load();
        dials = Clamp(d);
        preset = Preset.Custom;
        foreach (Preset p in new[] { Preset.Low, Preset.Medium, Preset.High, Preset.Ultra })
            if (Same(dials, For(p))) { preset = p; break; }
        Save();
    }

    static Dials Clamp(Dials d)
    {
        d.lodDistance = Mathf.Clamp(d.lodDistance, 0.3f, 3f);
        d.globeTexelsPerCell = Mathf.Clamp(d.globeTexelsPerCell, 1, 12);
        d.maxGlobeTexture = Mathf.Clamp(Mathf.ClosestPowerOfTwo(Mathf.Max(256, d.maxGlobeTexture)), 512, 8192);
        d.sphereSegments = Mathf.Clamp(d.sphereSegments, 16, 256);
        d.surfaceGridDetail = Mathf.Clamp(d.surfaceGridDetail, 0, 2);
        d.atmosphereQuality = Mathf.Clamp(d.atmosphereQuality, 0, 2);
        d.beltDensity = Mathf.Clamp(d.beltDensity, 0.1f, 3f);
        d.particles = Mathf.Clamp(d.particles, 0.1f, 2f);
        d.shaderComplexity = Mathf.Clamp(d.shaderComplexity, 0, 2);
        d.backgroundDetail = Mathf.Clamp(d.backgroundDetail, 0.25f, 2.5f);
        return d;
    }

    static bool Same(Dials a, Dials b) => JsonUtility.ToJson(a) == JsonUtility.ToJson(b);

    static void Load()
    {
        if (loaded) return;
        loaded = true;
        int p = PlayerPrefs.GetInt(PresetKey, (int)Preset.Medium);
        preset = (Preset)Mathf.Clamp(p, 0, 4);
        if (preset == Preset.Custom)
        {
            string json = PlayerPrefs.GetString(DialsKey, "");
            dials = Medium;
            if (!string.IsNullOrEmpty(json))
            {
                try { dials = Clamp(JsonUtility.FromJson<Dials>(json)); } catch { dials = Medium; }
            }
        }
        else dials = For(preset);
    }

    static void Save()
    {
        PlayerPrefs.SetInt(PresetKey, (int)preset);
        PlayerPrefs.SetString(DialsKey, JsonUtility.ToJson(dials));
        PlayerPrefs.Save();
        Changed?.Invoke();
    }
}
