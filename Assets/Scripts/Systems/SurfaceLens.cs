using System.Collections.Generic;
using UnityEngine;

/// THE LENS (2026-12-17, docs/sphere-surface-spec.md §7, stage 8).
///
/// The 2D Planet View grew a shortcut bar of separate overlays (power, city limits, support areas,
/// hydro, contours, survey indexes...) that could stack into clutter. On the globe they are ONE
/// picker, one lens at a time (decision 19):
///
///   None                no tint; placement marks still show while building
///   Terrain & Height    elevation as a colour ramp, sea floor to peaks; water stays water
///   Resources           ore deposits in their codex colours, strength by richness
///   Power               cells your grids reach, coloured per network; built members brighter
///   City limits         inside / outside / non-functional, as the city-limits wash showed it
///
/// Each returns one Color32 per cell (index y * W + x) for GlobeSurface.SetLens. Alpha is the strength.
public static class SurfaceLens
{
    // Q19 (Jacob 12-17): power and city support range are ONE system, Power Infrastructure (CapitalRange has
    // treated city limits and power reach as one circle since 12-09), so they are one lens.
    public enum Kind { None, Terrain, Resources, PowerInfrastructure }

    public static string Name(Kind k) => k switch
    {
        Kind.Terrain => "Terrain & Height",
        Kind.Resources => "Resources",
        Kind.PowerInfrastructure => "Power Infrastructure",
        _ => "None",
    };

    public static string Blurb(Kind k) => k switch
    {
        Kind.Terrain => "Ground height from the sea floor (deep blue) to the peaks (white).",
        Kind.Resources => "Ore deposits in their codex colours; brighter = richer.",
        Kind.PowerInfrastructure => "Where your cities' power reaches: green is supported, amber is past the lines (reduced output), red is too far to work. Buildings on a grid are drawn in that grid's colour.",
        _ => "No lens. Building shows its own placement marks.",
    };

    public static Color32[] Build(CelestialBody b, Kind k)
    {
        if (b == null || b.surface == null || k == Kind.None) return null;
        var s = b.surface;
        int w = s.width, h = s.height;
        var px = new Color32[w * h];
        switch (k)
        {
            case Kind.Terrain: Terrain(b, s, px); break;
            case Kind.Resources: Resources(s, px); break;
            case Kind.PowerInfrastructure: City(b, s, px); Power(b, s, px, membersOnly: true); break;
        }
        return px;
    }

    static readonly Color[] HeightRamp =
    {
        new Color(0.05f, 0.12f, 0.35f), new Color(0.15f, 0.38f, 0.62f), new Color(0.22f, 0.55f, 0.30f),
        new Color(0.62f, 0.62f, 0.30f), new Color(0.55f, 0.38f, 0.22f), new Color(0.92f, 0.92f, 0.95f),
    };

    static void Terrain(CelestialBody b, PlanetSurface s, Color32[] px)
    {
        int w = s.width;
        for (int y = 0; y < s.height; y++)
            for (int x = 0; x < w; x++)
            {
                var t = s.tiles[x, y];
                if (t == null) continue;
                float e = Mathf.Clamp01(t.elevation);
                float f = e * (HeightRamp.Length - 1);
                int i = Mathf.Min(HeightRamp.Length - 2, Mathf.FloorToInt(f));
                Color c = Color.Lerp(HeightRamp[i], HeightRamp[i + 1], f - i);
                // Contour banding: a darker line every 500 m band, read straight off the generator's bands.
                int band = PlanetTerrainGenerator.ContourBand(b, t.elevation);
                if ((band & 1) == 0) c *= 0.88f;
                c.a = 0.78f;
                px[y * w + x] = c;
            }
    }

    static void Resources(PlanetSurface s, Color32[] px)
    {
        int w = s.width;
        for (int y = 0; y < s.height; y++)
            for (int x = 0; x < w; x++)
            {
                var t = s.tiles[x, y];
                if (t == null) continue;
                if (!t.HasOre) { px[y * w + x] = new Color(0.08f, 0.08f, 0.1f, 0.45f); continue; }
                var info = OreDatabase.Get(t.ore);
                Color c = info != null ? info.color : Color.yellow;
                c.a = Mathf.Lerp(0.55f, 0.95f, Mathf.Clamp01(t.oreRichness));
                px[y * w + x] = c;
            }
    }

    static readonly Color[] NetColours =
    {
        new Color(0.35f, 0.80f, 1.00f), new Color(1.00f, 0.80f, 0.30f), new Color(0.55f, 1.00f, 0.55f),
        new Color(1.00f, 0.50f, 0.85f), new Color(0.70f, 0.60f, 1.00f), new Color(1.00f, 0.55f, 0.40f),
    };

    static void Power(CelestialBody b, PlanetSurface s, Color32[] px, bool membersOnly = false)
    {
        int w = s.width;
        var nets = PowerGrid.Nets(b);
        if (nets == null) return;
        for (int n = 0; n < nets.Count; n++)
        {
            Color c = NetColours[n % NetColours.Length];
            Color reach = c; reach.a = 0.38f;
            Color member = c; member.a = 0.85f;
            if (!membersOnly) foreach (var p in nets[n].projectors)
            {
                var cov = PowerGrid.CoverageOf(b, p);
                if (cov == null) continue;
                foreach (var cell in cov) Put(px, w, s.height, cell, reach, false);
            }
            foreach (var p in nets[n].members)
                foreach (var cell in SurfaceBuildingDatabase.Footprint(p)) Put(px, w, s.height, cell, member, true);
        }
    }

    static void City(CelestialBody b, PlanetSurface s, Color32[] px)
    {
        int w = s.width;
        for (int y = 0; y < s.height; y++)
            for (int x = 0; x < w; x++)
            {
                Color c;
                switch (CapitalRange.ZoneAt(b, x, y))
                {
                    case RangeZone.Inside: c = new Color(0.35f, 0.95f, 0.50f, 0.42f); break;
                    case RangeZone.Outside: c = new Color(1.00f, 0.72f, 0.25f, 0.35f); break;
                    case RangeZone.NonFunctional: c = new Color(1.00f, 0.30f, 0.28f, 0.35f); break;
                    default: c = new Color(0f, 0f, 0f, 0f); break;
                }
                px[y * w + x] = c;
            }
    }

    static void Put(Color32[] px, int w, int h, Vector2Int c, Color col, bool over)
    {
        if (c.y < 0 || c.y >= h) return;
        int x = SphereGrid.WrapX(w, h, c.x);   // the longitude wrap on lat/long; a cube-sphere has none
        if (x < 0 || x >= w) return;
        int i = c.y * w + x;
        if (!over && px[i].a > 0) return;
        px[i] = col;
    }
}
