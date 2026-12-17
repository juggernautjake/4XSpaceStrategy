using UnityEngine;

/// 3D GRADIENT NOISE ON THE SPHERE (2026-12-17, docs/sphere-surface-spec.md §5, stage 2).
///
/// Every terrain noise field used to be 2D Perlin laid on the flat map and stitched at the date line
/// (the old WrapU blend). The globe now IS the map, so a flat field has two faults: the poles pinch
/// a whole row of noise into one point, and the blend flattens contrast down the middle meridian.
/// Sampling real 3D noise at each cell's position on the unit sphere has neither. It is seamless
/// everywhere by construction: the date line and the poles are ordinary points on the ball.
///
/// Ken Perlin's improved noise (2002), with a fixed permutation, so it is deterministic on every
/// machine and identical between runs. The output is remapped to Unity's Mathf.PerlinNoise
/// distribution (mean ~0.5, matched spread, see Gain), so every threshold tuned against the old
/// fields (sea level, ridge > 0.82, the biome classifiers) still means the same thing.
public static class SphereNoise
{
    /// Distribution match against Mathf.PerlinNoise, measured in the Editor over 200k samples
    /// (AgentScripts/NoiseCalib.cs, 2026-12-17): Unity's 2D Perlin has mean 0.4656 and sd 0.1724; raw
    /// improved-Perlin 3D in 0..1 form has mean 0.4996 and sd 0.1354. Matching both keeps every tuned
    /// threshold meaning what it meant (Unity's field sits a little LOW, and the old tuning knows it).
    public const float Mean = 0.4656f;
    public static float Gain = 1.273f;

    static readonly int[] perm = BuildPerm();

    static int[] BuildPerm()
    {
        int[] p =
        {
            151,160,137,91,90,15,131,13,201,95,96,53,194,233,7,225,140,36,103,30,69,142,8,99,37,240,21,10,23,
            190,6,148,247,120,234,75,0,26,197,62,94,252,219,203,117,35,11,32,57,177,33,88,237,149,56,87,174,20,
            125,136,171,168,68,175,74,165,71,134,139,48,27,166,77,146,158,231,83,111,229,122,60,211,133,230,220,
            105,92,41,55,46,245,40,244,102,143,54,65,25,63,161,1,216,80,73,209,76,132,187,208,89,18,169,200,196,
            135,130,116,188,159,86,164,100,109,198,173,186,3,64,52,217,226,250,124,123,5,202,38,147,118,126,255,
            82,85,212,207,206,59,227,47,16,58,17,182,189,28,42,223,183,170,213,119,248,152,2,44,154,163,70,221,
            153,101,155,167,43,172,9,129,22,39,253,19,98,108,110,79,113,224,232,178,185,112,104,218,246,97,228,
            251,34,242,193,238,210,144,12,191,179,162,241,81,51,145,235,249,14,239,107,49,192,214,31,181,199,
            106,157,184,84,204,176,115,121,50,45,127,4,150,254,138,236,205,93,222,114,67,29,24,72,243,141,128,
            195,78,66,215,61,156,180
        };
        var r = new int[512];
        for (int i = 0; i < 512; i++) r[i] = p[i & 255];
        return r;
    }

    static float Fade(float t) => t * t * t * (t * (t * 6f - 15f) + 10f);

    static float Grad(int hash, float x, float y, float z)
    {
        int h = hash & 15;
        float u = h < 8 ? x : y;
        float v = h < 4 ? y : (h == 12 || h == 14 ? x : z);
        return ((h & 1) == 0 ? u : -u) + ((h & 2) == 0 ? v : -v);
    }

    /// Raw improved Perlin noise, roughly -1..1.
    public static float Noise(float x, float y, float z)
    {
        int X = Mathf.FloorToInt(x), Y = Mathf.FloorToInt(y), Z = Mathf.FloorToInt(z);
        x -= X; y -= Y; z -= Z;
        X &= 255; Y &= 255; Z &= 255;
        float u = Fade(x), v = Fade(y), w = Fade(z);
        int A = perm[X] + Y, AA = perm[A] + Z, AB = perm[A + 1] + Z;
        int B = perm[X + 1] + Y, BA = perm[B] + Z, BB = perm[B + 1] + Z;
        return Mathf.Lerp(
            Mathf.Lerp(Mathf.Lerp(Grad(perm[AA], x, y, z), Grad(perm[BA], x - 1, y, z), u),
                       Mathf.Lerp(Grad(perm[AB], x, y - 1, z), Grad(perm[BB], x - 1, y - 1, z), u), v),
            Mathf.Lerp(Mathf.Lerp(Grad(perm[AA + 1], x, y, z - 1), Grad(perm[BA + 1], x - 1, y, z - 1), u),
                       Mathf.Lerp(Grad(perm[AB + 1], x, y - 1, z - 1), Grad(perm[BB + 1], x - 1, y - 1, z - 1), u), v),
            w);
    }

    /// One octave in Mathf.PerlinNoise's 0..1 form.
    public static float Noise01(float x, float y, float z) => Mean + 0.5f * Gain * Noise(x, y, z);

    /// Fractal sum of `octaves` octaves, normalised like the old 2D FBm (sum / total amplitude).
    public static float FBm(Vector3 p, int octaves)
    {
        float amp = 1f, freq = 1f, sum = 0f, norm = 0f;
        for (int o = 0; o < octaves; o++)
        {
            // Each octave is rotated off the lattice a little, so the octaves' grid planes never line
            // up (an axis-aligned artefact the 2D version also avoided by luck of the offsets).
            sum += amp * Noise01(p.x * freq + o * 17.31f, p.y * freq + o * 5.77f, p.z * freq + o * 11.13f);
            norm += amp;
            amp *= 0.5f;
            freq *= 2f;
        }
        return norm > 0f ? sum / norm : 0f;
    }

    /// The unit-sphere direction of map coordinate (u, v): u = longitude 0..1 (wraps), v = latitude
    /// 0 (south pole) .. 1 (north pole). The SAME convention as TectonicsMap.Sample and GeothermalMap,
    /// and the one SphereGrid and the globe mesh use. Defined once here.
    public static Vector3 Dir(float u, float v)
    {
        float lon = u * Mathf.PI * 2f;
        float lat = (Mathf.Clamp01(v) - 0.5f) * Mathf.PI;
        float cl = Mathf.Cos(lat);
        return new Vector3(cl * Mathf.Cos(lon), Mathf.Sin(lat), cl * Mathf.Sin(lon));
    }

    /// Map coordinate of a unit direction (inverse of Dir).
    public static Vector2 UV(Vector3 d)
    {
        d.Normalize();
        float lon = Mathf.Atan2(d.z, d.x);
        if (lon < 0f) lon += Mathf.PI * 2f;
        float lat = Mathf.Asin(Mathf.Clamp(d.y, -1f, 1f));
        return new Vector2(lon / (Mathf.PI * 2f), lat / Mathf.PI + 0.5f);
    }

    /// A field sampled on a sphere whose circumference is `period` noise units, so a field that put
    /// `period` features around the equator on the old flat map puts the same number around the
    /// globe. (offX, offY) are the old per-field seeds; they move the sample point through noise space
    /// so each field (elevation, moisture, ridge...) is independent.
    public static float OnSphere(float u, float v, float period, float offX, float offY, int octaves)
    {
        float r = period / (Mathf.PI * 2f);
        Vector3 p = Dir(u, v) * r;
        // Offsets are big seeds (thousands). Fold them into a bounded range so float precision holds,
        // yet keep different seeds well apart in noise space.
        p.x += Fold(offX);
        p.y += Fold(offY);
        p.z += Fold(offX * 0.618f + offY * 0.382f);
        return FBm(p, octaves);
    }

    static float Fold(float s) => Mathf.Repeat(s * 0.7548777f, 4096f);
}
