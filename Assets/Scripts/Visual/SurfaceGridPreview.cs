using UnityEngine;

/// GRID-TYPE PREVIEW (2026-12-18, Raptok: "a key (`) toggles between the planet surface grid types, to compare them").
///
/// The surface grid comes in two layouts (SphereGrid): the CUBE-SPHERE (six square faces, new worlds since
/// 2026-12-18) and the LAT/LONG grid (columns of longitude, polar caps). Pressing ` in the surface view
/// cycles the focused world's GLOBE through them: its own grid, then the other layout, then back.
///
/// VISUAL ONLY. Switching a live world's grid would mean moving every building, road, job and deposit
/// onto new cells (CubeSaveConvert does that one way, at load) and is lossy, so the world is never
/// touched. The other layout is GENERATED for this world (PlanetTerrainGenerator, same seed and climate,
/// so the same continents) into a separate PlanetSurface, and only the globe's textures are rebuilt from
/// it (PlanetAppearance.RefreshTexture, with body.surface pointed at the preview for that one synchronous
/// call and put straight back). Saves, building, the economy and every other reader only ever see the
/// real grid. While a preview is up, picking on the globe is off (SurfaceCamera.PickCell), so nothing can
/// be placed against cells the player is not really looking at. The 3D buildings keep standing where
/// they really are.
///
/// Terraforming or a terrain refresh on the world simply repaints the real grid (the preview ends by
/// itself); leaving the surface view or hopping to another world ends it too.
public static class SurfaceGridPreview
{
    static CelestialBody body;
    static bool showing;
    static bool showingCube;

    /// Is the globe of `b` showing a preview grid rather than its own?
    public static bool Showing(CelestialBody b)
    {
        if (!showing || b == null || body != b) return false;
        // Something repainted the real grid meanwhile (terraforming, a terrain edit): the preview is over.
        // The two layouts never share dimensions (3N x 2N against W x W/2), so the globe's grid size says.
        var r = b.visualObject != null ? b.visualObject.GetComponent<Renderer>() : null;
        var m = r != null ? r.sharedMaterial : null;
        if (m != null && m.HasProperty(GridSizeId) && b.surface != null)
        {
            Vector4 g = m.GetVector(GridSizeId);
            if (Mathf.RoundToInt(g.x) == b.surface.width && Mathf.RoundToInt(g.y) == b.surface.height) { showing = false; body = null; return false; }
        }
        return true;
    }

    static readonly int GridSizeId = Shader.PropertyToID("_GridSize");

    public static string LayoutName(bool cube) => cube ? "Cube-sphere" : "Lat/long";

    /// Next grid type for `b`. Returns the line to show the player.
    public static string Cycle(CelestialBody b)
    {
        if (b == null || b.surface == null || b.visualObject == null) return "This world has no surface grid";
        if (showing && !Showing(body)) { showing = false; body = null; }
        if (showing && body != b) End();
        bool realCube = SphereGrid.IsCube(b.surface);
        if (!showing)
        {
            var s = Build(b, !realCube);
            if (s == null) return "Could not build the " + LayoutName(!realCube) + " grid for this world";
            Apply(b, s);
            body = b; showing = true; showingCube = !realCube;
            return $"Grid: <b>{LayoutName(showingCube)}</b>  (PREVIEW: visual only, building is off; this world is built on {LayoutName(realCube)})   ` to switch";
        }
        End();
        return $"Grid: <b>{LayoutName(realCube)}</b>  (this world's own grid)   ` to switch";
    }

    /// Put the globe back on the world's own grid (no-op when nothing is previewed).
    public static void End()
    {
        if (!showing) return;
        showing = false;
        var b = body;
        body = null;
        if (b != null && b.visualObject != null && b.surface != null) PlanetAppearance.RefreshTexture(b, b.visualObject);
    }

    static PlanetSurface Build(CelestialBody b, bool cube)
    {
        // MapMetrics sizes a world's grid from this switch; flipped for this one call only.
        bool was = SphereGrid.CubeWorlds;
        try
        {
            SphereGrid.CubeWorlds = cube;
            return PlanetTerrainGenerator.GenerateSurface(b);
        }
        catch (System.Exception e)
        {
            Debug.LogWarning($"[SurfaceGridPreview] {b.name}: {e.Message}");
            return null;
        }
        finally { SphereGrid.CubeWorlds = was; }
    }

    static void Apply(CelestialBody b, PlanetSurface preview)
    {
        var real = b.surface;
        try
        {
            b.surface = preview;
            PlanetAppearance.RefreshTexture(b, b.visualObject);
        }
        finally { b.surface = real; }
    }
}
