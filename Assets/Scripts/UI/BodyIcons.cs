using System.Collections.Generic;
using UnityEngine;

/// Generic little body icons for buttons (Q17, Jacob 2026-12-17): "a generic white moon icon will do", and
/// a planet icon by type (ocean, continental, barren...) rather than the world's real surface. Drawn once
/// in code (a lit disc with a few features) and cached per type.
public static class BodyIcons
{
    const int Size = 32;
    static Sprite moon;
    static readonly Dictionary<CelestialBodyType, Sprite> planets = new Dictionary<CelestialBodyType, Sprite>();

    public static Sprite Moon()
    {
        if (moon == null)
            moon = Make(new Color(0.92f, 0.93f, 0.95f), new Color(0.70f, 0.72f, 0.76f), Feature.Craters);
        return moon;
    }

    public static Sprite Planet(CelestialBodyType t)
    {
        if (planets.TryGetValue(t, out var s) && s != null) return s;
        switch (t)
        {
            case CelestialBodyType.OceanPlanet:    s = Make(new Color(0.20f, 0.45f, 0.85f), new Color(0.85f, 0.92f, 1f), Feature.Islands); break;
            case CelestialBodyType.RockyPlanet:    s = Make(new Color(0.22f, 0.48f, 0.80f), new Color(0.35f, 0.68f, 0.30f), Feature.Continents); break;
            case CelestialBodyType.IcePlanet:      s = Make(new Color(0.82f, 0.90f, 0.98f), new Color(0.60f, 0.75f, 0.90f), Feature.Bands); break;
            case CelestialBodyType.VolcanicPlanet: s = Make(new Color(0.30f, 0.20f, 0.18f), new Color(1.00f, 0.45f, 0.12f), Feature.Cracks); break;
            case CelestialBodyType.GasGiant:       s = Make(new Color(0.86f, 0.72f, 0.52f), new Color(0.70f, 0.50f, 0.34f), Feature.Bands); break;
            case CelestialBodyType.BarrenPlanet:   s = Make(new Color(0.62f, 0.56f, 0.50f), new Color(0.45f, 0.41f, 0.37f), Feature.Craters); break;
            case CelestialBodyType.Moon:           s = Moon(); break;
            default:                               s = Make(new Color(0.60f, 0.60f, 0.62f), new Color(0.45f, 0.45f, 0.48f), Feature.Craters); break;
        }
        planets[t] = s;
        return s;
    }

    enum Feature { Craters, Continents, Islands, Bands, Cracks }

    static Sprite Make(Color baseCol, Color featureCol, Feature f)
    {
        var tex = new Texture2D(Size, Size, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
        var px = new Color[Size * Size];
        float c = (Size - 1) * 0.5f, r = Size * 0.5f - 1.5f;
        var light = new Vector3(-0.5f, 0.55f, 0.67f).normalized;
        for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                float dx = (x - c) / r, dy = (y - c) / r, d2 = dx * dx + dy * dy;
                if (d2 > 1.08f) { px[y * Size + x] = Color.clear; continue; }
                float edge = Mathf.Clamp01((1.08f - d2) / 0.08f);   // soft antialiased rim
                float z = Mathf.Sqrt(Mathf.Max(0f, 1f - Mathf.Min(d2, 1f)));
                var n = new Vector3(dx, dy, z);
                Color col = Mathf.Lerp(0f, 1f, FeatureMask(f, dx, dy)) > 0.5f ? featureCol : baseCol;
                float shade = 0.35f + 0.75f * Mathf.Max(0f, Vector3.Dot(n, light));
                col = new Color(col.r * shade, col.g * shade, col.b * shade, edge);
                px[y * Size + x] = col;
            }
        tex.SetPixels(px); tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, Size, Size), new Vector2(0.5f, 0.5f), 100f);
    }

    static float FeatureMask(Feature f, float x, float y)
    {
        switch (f)
        {
            case Feature.Craters:
                return Disc(x, y, -0.25f, 0.20f, 0.22f) + Disc(x, y, 0.35f, -0.20f, 0.16f) + Disc(x, y, 0.05f, -0.50f, 0.12f) + Disc(x, y, 0.40f, 0.40f, 0.10f);
            case Feature.Continents:
                return Disc(x, y, -0.30f, 0.15f, 0.38f) + Disc(x, y, 0.35f, -0.30f, 0.30f) + Disc(x, y, 0.15f, 0.50f, 0.18f);
            case Feature.Islands:
                return Disc(x, y, -0.35f, 0.30f, 0.12f) + Disc(x, y, 0.30f, -0.10f, 0.10f) + Disc(x, y, 0.0f, -0.55f, 0.08f);
            case Feature.Bands:
                return Mathf.Repeat(y * 2.6f + 0.15f * Mathf.Sin(x * 4f), 1f) < 0.38f ? 1f : 0f;
            case Feature.Cracks:
                return Mathf.Abs(Mathf.Sin(x * 6f + y * 3f)) < 0.16f || Mathf.Abs(Mathf.Sin(y * 7f - x * 2f)) < 0.12f ? 1f : 0f;
        }
        return 0f;
    }

    static float Disc(float x, float y, float cx, float cy, float rad)
        => (x - cx) * (x - cx) + (y - cy) * (y - cy) < rad * rad ? 1f : 0f;
}
