using System;
using UnityEngine;

// ============================================================================================
// PLANETARY RINGS (2026-12-17, docs/sphere-surface-spec.md §2, docs/rings-and-scale.md)
//
// "Some planets must generate belts/rings of different sizes and densities. Example: a Saturn-like
// planet can have a very large, prominent belt, while others have smaller or no belts."
//
// The DATA of one planet's ring. Rolled once at generation (RingRules.Roll), fitted into the room its
// neighbours leave (RingRules.Fit), saved on the body (BodyDTO.ring*), and read by three things that
// must agree with each other exactly:
//
//   * the far view    RingVisual bakes Profile() into the annulus texture;
//   * the near view   DebrisRenderer scatters 3D rocks whose density follows the same Profile();
//   * combat          RockField places the SAME rocks (same per-cell hash) for cover and steering.
//
// Radii are in PLANET RADII (the rendered disc, OrbitSafety.DiscRadius), so a ring keeps its shape if a
// world's drawn size is retuned. RingRules converts to world units.
//
// Nothing here touches UnityEngine.Random: every roll comes from DebrisHash seeded by the body, so adding
// rings did not shift the shared random stream every other part of generation draws from.
// ============================================================================================
[Serializable]
public class PlanetRing
{
    public enum Style { Faint = 0, Saturn = 1, Wide = 2 }

    /// Inner and outer edge, in planet radii.
    public float inner = 1.4f;
    public float outer = 2.2f;
    /// Peak optical depth, 0..1. Scales the texture's opacity and the rock count together.
    public float density = 0.5f;
    /// Tilt from the planet's orbital plane, degrees, and the azimuth (degrees) of the axis it tilts about.
    public float tilt;
    public float node;
    public Color color = new Color(0.82f, 0.78f, 0.68f, 1f);
    public int seed;
    public int style;

    public const int ProfileSize = 256;
    [NonSerialized] float[] profile;
    [NonSerialized] float[] tint;

    /// Banding across the ring, 0..1, at `u` = 0 (inner edge) .. 1 (outer edge): bands, gaps and soft
    /// edges. NOT multiplied by `density` and knows nothing of moons; RingRules.DensityAt adds both.
    public float Profile(float u)
    {
        if (profile == null) Build();
        return Sample(profile, u);
    }

    /// Brightness variation across the ring (0.8..1.15), for the texture's colour bands.
    public float Tint(float u)
    {
        if (tint == null) Build();
        return Sample(tint, u);
    }

    /// Forget the cached profile (after a Dev edit of the seed or style).
    public void Invalidate() { profile = null; tint = null; }

    static float Sample(float[] a, float u)
    {
        if (u <= 0f || u >= 1f) return 0f;
        float x = u * (ProfileSize - 1);
        int i = (int)x;
        if (i >= ProfileSize - 1) return a[ProfileSize - 1];
        return Mathf.Lerp(a[i], a[i + 1], x - i);
    }

    void Build()
    {
        profile = new float[ProfileSize];
        tint = new float[ProfileSize];
        uint s = (uint)seed;
        var st = (Style)Mathf.Clamp(style, 0, 2);

        // How strongly the bands modulate the ring: a faint ring is a soft haze, Saturn is all structure.
        float contrast = st == Style.Saturn ? 0.85f : st == Style.Wide ? 0.65f : 0.45f;

        // The gaps: a Cassini-like division in a Saturn ring, a few small ones elsewhere. Rolled once.
        uint g = DebrisHash.Mix(s ^ 0x51ED27u);
        int bigGaps = st == Style.Saturn ? 1 : st == Style.Wide ? (DebrisHash.U01(ref g) < 0.5f ? 1 : 2) : 0;
        int smallGaps = st == Style.Faint ? (DebrisHash.U01(ref g) < 0.4f ? 1 : 0) : 2 + (int)(DebrisHash.U01(ref g) * 3f);
        int nGaps = bigGaps + smallGaps;
        var gc = new float[nGaps];
        var gw = new float[nGaps];
        for (int k = 0; k < nGaps; k++)
        {
            bool big = k < bigGaps;
            gc[k] = big ? Mathf.Lerp(0.42f, 0.68f, DebrisHash.U01(ref g)) : Mathf.Lerp(0.12f, 0.92f, DebrisHash.U01(ref g));
            gw[k] = big ? Mathf.Lerp(0.025f, 0.055f, DebrisHash.U01(ref g)) : Mathf.Lerp(0.004f, 0.016f, DebrisHash.U01(ref g));
        }

        for (int i = 0; i < ProfileSize; i++)
        {
            float u = (i + 0.5f) / ProfileSize;
            float n = 0.5f * DebrisHash.ValueNoise(u * 7f, s ^ 0x1001u)
                    + 0.3f * DebrisHash.ValueNoise(u * 19f, s ^ 0x2002u)
                    + 0.2f * DebrisHash.ValueNoise(u * 53f, s ^ 0x3003u);
            float v = (1f - contrast) + contrast * Mathf.SmoothStep(0.15f, 0.85f, n);

            // Soft edges. A wide ring thins out toward its outer edge, like a diffuse outer ring.
            v *= Mathf.SmoothStep(0f, 0.06f, u) * Mathf.SmoothStep(1f, 0.92f, u);
            if (st == Style.Wide) v *= Mathf.Lerp(1f, 0.5f, u * u);

            for (int k = 0; k < nGaps; k++)
            {
                float d = Mathf.Abs(u - gc[k]);
                if (d < gw[k] * 1.6f) v *= Mathf.Lerp(0.04f, 1f, Mathf.SmoothStep(gw[k], gw[k] * 1.6f, d));
            }
            profile[i] = Mathf.Clamp01(v);
            tint[i] = 0.8f + 0.35f * DebrisHash.ValueNoise(u * 11f, s ^ 0x7007u);
        }
    }
}

/// The one hash every ring and belt is built from: generation rolls, the profile, and the per-cell
/// rocks that RockField and DebrisRenderer place. Integer only, so it gives the same answer on every
/// machine (tools/ring-scale-check.mjs ports it with Math.imul).
public static class DebrisHash
{
    public static uint Mix(uint h)
    {
        unchecked
        {
            h ^= h >> 16; h *= 0x7FEB352Du;
            h ^= h >> 15; h *= 0x846CA68Bu;
            h ^= h >> 16;
            return h;
        }
    }

    public static uint Cell(uint seed, int x, int z, uint salt)
    {
        unchecked { return Mix(seed ^ Mix((uint)x * 0x9E3779B1u ^ Mix((uint)z * 0x85EBCA77u ^ salt))); }
    }

    /// Next value in [0, 1) from a running state (an LCG step, mixed, top 24 bits).
    public static float U01(ref uint s)
    {
        unchecked { s = s * 1664525u + 1013904223u; }
        return (Mix(s) >> 8) * (1f / 16777216f);
    }

    /// Smooth 1D value noise, 0..1.
    public static float ValueNoise(float x, uint salt)
    {
        int i = Mathf.FloorToInt(x);
        float f = x - i;
        float a, b;
        unchecked
        {
            a = (Mix((uint)i * 0x27D4EB2Du ^ salt) >> 8) * (1f / 16777216f);
            b = (Mix((uint)(i + 1) * 0x27D4EB2Du ^ salt) >> 8) * (1f / 16777216f);
        }
        return Mathf.Lerp(a, b, f * f * (3f - 2f * f));
    }
}
