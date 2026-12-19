using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using Sp = VegetationLibrary.Species;

/// VEGETATION GALLERY (2026-12-18, dev tool for the stage G3 look pass).
///
/// Jacob: "really work on trees and stuff too, and grass and different terrains. Work on under water
/// plants…" and "Different kinds of rocks and plants and trees and grass and terrain." Every species and
/// variant VegetationLibrary makes, in labelled rows far below the galaxy (y = -90000, clear of the
/// battlefield at -30000 and the building gallery at -60000), with the wind blowing, so they can be judged
/// and screenshotted without hunting for the right world:
///
///   rows   broadleaf/birch/blossom/willow · conifers · tropical · dry lands · cold, heath and dead ·
///          forest floor and water · alien (with an alien palette) · autumn · grass kinds (patches) ·
///          rocks I · rocks II · landforms · sea life (Battlefield/Sealife, swaying) · terrain surfaces
///          (a swatch of each ground: meadow, forest litter, sand, cracked earth, snow, mud, scree and cliff
///          strata, regolith, salt, ice, crystal, volcanic embers).
///   keys   right-drag orbit, WASD pan, Q/E turn, wheel zoom, N night/day (glowing plants), [ ] hour,
///          - / = wind down / up, Backspace closes.
///
/// From code: VegetationGallery.Open(); VegetationGallery.Focus(row, yaw, pitch, dist); VegetationGallery.Shot(yaw,
/// pitch, dist); VegetationGallery.Close(). From the Sandbox window: "Vegetation gallery".
[DefaultExecutionOrder(10002)]
public class VegetationGallery : MonoBehaviour
{
    public static VegetationGallery Instance { get; private set; }
    public static bool Active => Instance != null;
    static readonly Vector3 Origin = new Vector3(0f, -90000f, 0f);
    const float RowStep = 46f;

    Camera cam;
    Light sun;
    Vector3 savedPos; Quaternion savedRot; float savedNear, savedFar, savedFov;
    CameraClearFlags savedClear; Color savedBg;
    BattlefieldAtmosphere.Saved savedAtmo;
    bool hidSpace;
    Vector3 focus; float yaw = 20f, pitch = 22f, dist = 70f, hour = 15f;
    Vector3 lastMouse; bool dragging;
    BattlefieldVegetation veg;
    BattlefieldSeabed.Layer sea;
    Bounds bounds;
    readonly List<Object> owned = new List<Object>();
    readonly List<(string name, float z, float width)> rows = new List<(string, float, float)>();
    float buildMs;

    public static string Toggle() => Active ? CloseMsg() : Open();
    static string CloseMsg() { Close(); return "Vegetation gallery closed."; }

    /// Open the gallery (closing any battlefield or building gallery). Returns a status line.
    public static string Open()
    {
        if (Instance != null) return "Vegetation gallery already open.";
        if (BattlefieldViewer.Active) BattlefieldViewer.Close();
        if (BuildingShowcase.Active) BuildingShowcase.Close();
        if (SurfaceCamera.Active) return "Leave the surface view first (scroll out to orbit).";
        if (FreeFlyCamera.Active) FreeFlyCamera.Land();
        var cam = Camera.main;
        if (cam == null) return "No main camera.";
        var go = new GameObject("VegetationGallery");
        go.transform.position = Origin;
        var g = go.AddComponent<VegetationGallery>();
        Instance = g;
        g.cam = cam;
        g.savedPos = cam.transform.position; g.savedRot = cam.transform.rotation;
        g.savedNear = cam.nearClipPlane; g.savedFar = cam.farClipPlane; g.savedFov = cam.fieldOfView;
        g.savedClear = cam.clearFlags; g.savedBg = cam.backgroundColor;
        g.savedAtmo = BattlefieldAtmosphere.Save();
        if (SpaceBackground.Instance != null && SpaceBackground.Instance.gameObject.activeSelf)
        { SpaceBackground.Instance.gameObject.SetActive(false); g.hidSpace = true; }
        BattlefieldSeabed.ClearGlobals();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        g.Build();
        g.buildMs = (float)sw.Elapsed.TotalMilliseconds;
        g.ApplyLight();
        g.focus = Origin + new Vector3(40f, 0f, 0f);
        g.ApplyCamera();
        string msg = $"Vegetation gallery: {g.rows.Count} rows, {g.veg.Count} plants and rocks, {VegetationLibrary.BuiltCount} meshes, built in {g.buildMs:F0} ms. N night, -/= wind, Backspace closes.";
        Debug.Log("[Vegetation] " + msg);
        return msg;
    }

    public static void Close()
    {
        if (Instance == null) return;
        var g = Instance; Instance = null;
        BattlefieldAtmosphere.Restore(g.savedAtmo);
        if (g.cam != null)
        {
            g.cam.transform.SetPositionAndRotation(g.savedPos, g.savedRot);
            g.cam.nearClipPlane = g.savedNear; g.cam.farClipPlane = g.savedFar; g.cam.fieldOfView = g.savedFov;
            g.cam.clearFlags = g.savedClear; g.cam.backgroundColor = g.savedBg;
        }
        if (g.hidSpace && SpaceBackground.Instance != null) SpaceBackground.Instance.gameObject.SetActive(true);
        g.veg?.Dispose();
        g.sea?.Dispose();
        foreach (var o in g.owned) if (o != null) Destroy(o);
        BuildingModels.SetNight(0f);
        Shader.SetGlobalFloat("_BattlefieldNight", 0f);
        Destroy(g.gameObject);
    }

    /// Put the camera on a row (0 = first) for screenshots.
    public static void Focus(int row, float yawDeg = 20f, float pitchDeg = 22f, float distance = 70f)
    {
        if (Instance == null || Instance.rows.Count == 0) return;
        var r = Instance.rows[Mathf.Clamp(row, 0, Instance.rows.Count - 1)];
        Instance.focus = Origin + new Vector3(Mathf.Min(r.width * 0.5f, 60f), 0f, r.z);
        Instance.yaw = yawDeg; Instance.pitch = pitchDeg; Instance.dist = distance;
        Instance.ApplyCamera();
    }

    /// Orbit the current focus: yaw, pitch (degrees down), distance.
    public static void Shot(float yawDeg, float pitchDeg, float distance)
    {
        if (Instance == null) return;
        Instance.yaw = yawDeg; Instance.pitch = Mathf.Clamp(pitchDeg, 2f, 89f); Instance.dist = Mathf.Clamp(distance, 3f, 3000f);
        Instance.ApplyCamera();
    }

    public static void SetHour(float h) { if (Instance == null) return; Instance.hour = Mathf.Repeat(h, 24f); Instance.ApplyLight(); }

    // ---- build ---------------------------------------------------------------------------------

    Font font;

    void Label(string text, Vector3 local, float size, Color col, TextAnchor anchor = TextAnchor.MiddleCenter)
    {
        var label = new GameObject("label " + text);
        label.transform.SetParent(transform, false);
        label.transform.localPosition = local;
        label.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        var tm = label.AddComponent<TextMesh>();
        tm.text = text; tm.font = font; tm.fontSize = 64; tm.characterSize = size;
        tm.anchor = anchor; tm.color = col;
        label.GetComponent<MeshRenderer>().sharedMaterial = font.material;
    }

    void Build()
    {
        font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        veg = new BattlefieldVegetation(null, Origin + new Vector3(-40f, 0f, -40f), 900f, BattlefieldVegetation.Temperate(), 7);
        int alien = veg.AddPalette(BattlefieldVegetation.AlienPalette(0));
        int alien2 = veg.AddPalette(BattlefieldVegetation.AlienPalette(2));
        var autumnPal = BattlefieldVegetation.Temperate(0.85f);
        int autumn = veg.AddPalette(autumnPal);
        veg.windStrength = 1f;
        veg.windDir = new Vector2(0.8f, 0.6f).normalized;
        sea = new BattlefieldSeabed.Layer { current = new Vector2(1f, 0.3f).normalized };

        float z = 0f;
        void Row(string name, float step, params (Sp s, int v, float scale, int slot)[] items)
        {
            float x = 0f;
            foreach (var it in items)
            {
                var e = VegetationLibrary.Get(it.s, it.v);
                veg.Add(it.s, it.v, Origin + new Vector3(x, 0f, z), it.scale, 30f);
                Label($"{it.s} {it.v}", new Vector3(x, 0.05f, z - step * 0.42f - 1f), 0.09f + step * 0.004f, new Color(1f, 0.95f, 0.8f));
                x += step;
            }
            Label(name, new Vector3(-8f, 0.05f, z), 0.3f, new Color(1f, 0.85f, 0.5f), TextAnchor.MiddleRight);
            rows.Add((name, z, x));
            z += RowStep;
        }
        // slot-aware variant (the alien and autumn palettes)
        void RowSlot(string name, float step, int slot, params (Sp s, int v, float scale)[] items)
        {
            float x = 0f;
            foreach (var it in items)
            {
                veg.Add(it.s, it.v, Origin + new Vector3(x, 0f, z), it.scale, 30f, 0f, 1f, slot);
                Label($"{it.s} {it.v}", new Vector3(x, 0.05f, z - step * 0.42f - 1f), 0.09f + step * 0.004f, new Color(1f, 0.95f, 0.8f));
                x += step;
            }
            Label(name, new Vector3(-8f, 0.05f, z), 0.3f, new Color(1f, 0.85f, 0.5f), TextAnchor.MiddleRight);
            rows.Add((name, z, x));
            z += RowStep;
        }

        Row("Broadleaf, birch, blossom, willow", 16f,
            (Sp.Broadleaf, 0, 1f, 0), (Sp.Broadleaf, 1, 1f, 0), (Sp.Broadleaf, 2, 1f, 0), (Sp.Broadleaf, 3, 1f, 0),
            (Sp.Birch, 0, 1f, 0), (Sp.Birch, 1, 1f, 0), (Sp.Blossom, 0, 1f, 0), (Sp.Blossom, 1, 1f, 0), (Sp.Blossom, 2, 1f, 0), (Sp.Willow, 0, 1f, 0));
        Row("Conifers", 12f,
            (Sp.Pine, 0, 1f, 0), (Sp.Pine, 1, 1f, 0), (Sp.Spruce, 0, 1f, 0), (Sp.Spruce, 1, 1f, 0), (Sp.Fir, 0, 1f, 0), (Sp.Fir, 1, 1f, 0));
        Row("Tropical", 16f,
            (Sp.Palm, 0, 1f, 0), (Sp.Palm, 1, 1f, 0), (Sp.Palm, 2, 1f, 0), (Sp.JungleGiant, 0, 1f, 0), (Sp.JungleGiant, 1, 1f, 0),
            (Sp.Bamboo, 0, 1f, 0), (Sp.Bamboo, 1, 1f, 0), (Sp.TreeFern, 0, 1f, 0), (Sp.BigLeafPlant, 0, 1f, 0));
        Row("Dry lands", 9f,
            (Sp.Acacia, 0, 1f, 0), (Sp.Acacia, 1, 1f, 0), (Sp.Saguaro, 0, 1f, 0), (Sp.Saguaro, 1, 1f, 0), (Sp.BarrelCactus, 0, 1f, 0), (Sp.PricklyPear, 0, 1f, 0),
            (Sp.Agave, 0, 1f, 0), (Sp.Agave, 1, 1f, 0), (Sp.DryScrub, 0, 1f, 0), (Sp.DryScrub, 1, 1f, 0), (Sp.Tumbleweed, 0, 1f, 0));
        Row("Cold, heath, shrubs, dead", 7f,
            (Sp.TundraShrub, 0, 1f, 0), (Sp.TundraShrub, 1, 1f, 0), (Sp.Moss, 0, 1f, 0), (Sp.Moss, 1, 1f, 0), (Sp.Heather, 0, 1f, 0), (Sp.Gorse, 0, 1f, 0),
            (Sp.Bush, 0, 1f, 0), (Sp.Bush, 1, 1f, 0), (Sp.Bush, 2, 1f, 0), (Sp.DeadTree, 0, 1f, 0), (Sp.DeadTree, 1, 1f, 0), (Sp.BurntTree, 0, 1f, 0), (Sp.BurntTree, 1, 1f, 0));
        Row("Forest floor and water's edge", 4f,
            (Sp.Fern, 0, 1f, 0), (Sp.Fern, 1, 1f, 0), (Sp.Wildflowers, 0, 1f, 0), (Sp.Wildflowers, 1, 1f, 0), (Sp.Wildflowers, 2, 1f, 0), (Sp.Wildflowers, 3, 1f, 0),
            (Sp.Wildflowers, 4, 1f, 0), (Sp.Mushrooms, 0, 1.5f, 0), (Sp.Mushrooms, 1, 1.5f, 0), (Sp.Mushrooms, 2, 1.5f, 0), (Sp.Reeds, 0, 1f, 0), (Sp.Cattails, 0, 1f, 0), (Sp.LilyPads, 0, 1f, 0));
        RowSlot("Alien (violet palette)", 14f, alien,
            (Sp.FungusTree, 0, 1f), (Sp.FungusTree, 1, 1f), (Sp.TubePlant, 0, 1f), (Sp.TubePlant, 1, 1f), (Sp.CrystalSpire, 0, 1f), (Sp.CrystalSpire, 1, 1f),
            (Sp.BulbTree, 0, 1f), (Sp.Broadleaf, 0, 1f), (Sp.Spruce, 0, 1f), (Sp.Fern, 0, 1.5f));
        RowSlot("Alien (teal palette)", 14f, alien2,
            (Sp.Broadleaf, 1, 1f), (Sp.Broadleaf, 3, 1f), (Sp.Pine, 0, 1f), (Sp.Fir, 0, 1f), (Sp.JungleGiant, 0, 1f), (Sp.Palm, 0, 1f), (Sp.Bush, 0, 1.4f), (Sp.Willow, 0, 1f));
        RowSlot("Autumn (temperate, late in the year)", 14f, autumn,
            (Sp.Broadleaf, 0, 1f), (Sp.Broadleaf, 1, 1f), (Sp.Broadleaf, 3, 1f), (Sp.Birch, 0, 1f), (Sp.Broadleaf, 2, 1f), (Sp.Broadleaf, 0, 1.1f), (Sp.Birch, 1, 1f), (Sp.Bush, 0, 1.4f));

        // grass kinds: a patch of each, coloured as on its terrain
        {
            float x = 0f;
            (Sp s, Color tint, string label)[] kinds =
            {
                (Sp.GrassLawn, new Color(0.30f, 0.46f, 0.16f), "lawn"), (Sp.GrassMeadow, new Color(0.42f, 0.50f, 0.20f), "meadow"),
                (Sp.GrassSavanna, new Color(0.74f, 0.62f, 0.30f), "savanna"), (Sp.GrassTussock, new Color(0.56f, 0.54f, 0.30f), "tussock"),
                (Sp.GrassSedge, new Color(0.36f, 0.44f, 0.20f), "sedge"), (Sp.GrassAlpine, new Color(0.48f, 0.46f, 0.30f), "alpine"),
                (Sp.GrassAlien, new Color(0.30f, 0.32f, 0.70f), "alien"), (Sp.GrassAlien, new Color(0.62f, 0.16f, 0.16f), "alien red"),
            };
            var rng = new System.Random(5);
            foreach (var k in kinds)
            {
                for (int i = 0; i < 160; i++)
                {
                    var p = Origin + new Vector3(x + (float)rng.NextDouble() * 9f - 4.5f, 0f, z + (float)rng.NextDouble() * 9f - 4.5f);
                    veg.Add(k.s, i, p, 0.8f + 0.45f * (float)rng.NextDouble(), (float)rng.NextDouble() * 360f, 0f, 0.8f + 0.4f * (float)rng.NextDouble(), 0, k.tint);
                }
                Label(k.label, new Vector3(x, 0.05f, z - 6.5f), 0.13f, new Color(1f, 0.95f, 0.8f));
                x += 12f;
            }
            Label("Grass kinds", new Vector3(-8f, 0.05f, z), 0.3f, new Color(1f, 0.85f, 0.5f), TextAnchor.MiddleRight);
            rows.Add(("Grass kinds", z, x));
            z += RowStep;
        }

        Row("Rocks I", 7f,
            (Sp.Granite, 0, 1f, 0), (Sp.Granite, 1, 1f, 0), (Sp.Granite, 2, 1f, 0), (Sp.MossyRock, 0, 1f, 0), (Sp.MossyRock, 1, 1f, 0), (Sp.Sandstone, 0, 1f, 0), (Sp.Sandstone, 1, 1f, 0),
            (Sp.Limestone, 0, 1f, 0), (Sp.Limestone, 1, 1f, 0), (Sp.Slate, 0, 1f, 0), (Sp.Slate, 1, 1f, 0), (Sp.Scree, 0, 1f, 0), (Sp.Scree, 1, 1f, 0), (Sp.RiverStones, 0, 1f, 0));
        Row("Rocks II", 7f,
            (Sp.Basalt, 0, 1f, 0), (Sp.Basalt, 1, 1f, 0), (Sp.Obsidian, 0, 1f, 0), (Sp.Obsidian, 1, 1f, 0), (Sp.LavaRock, 0, 1f, 0), (Sp.LavaRock, 1, 1f, 0),
            (Sp.IceBoulder, 0, 1f, 0), (Sp.IceBoulder, 1, 1f, 0), (Sp.Serac, 0, 0.8f, 0), (Sp.CrystalCluster, 0, 1.5f, 0), (Sp.CrystalCluster, 1, 1.5f, 0),
            (Sp.DarkBoulder, 0, 1f, 0), (Sp.DarkBoulder, 1, 1f, 0), (Sp.MetalNodules, 0, 1f, 0));
        Row("Landforms", 34f, (Sp.Mesa, 0, 1f, 0), (Sp.Hoodoo, 0, 1f, 0), (Sp.Hoodoo, 1, 1f, 0), (Sp.AlienArch, 0, 1f, 0), (Sp.AlienSpire, 0, 1f, 0));
        z += 10f;

        // sea life (Battlefield/Sealife, vertex-coloured, swaying with the current)
        {
            float x = 0f;
            (Sp s, int v, Vector3 scale, float sway, Color c, bool glow)[] sl =
            {
                (Sp.SeaKelp, 0, new Vector3(1.5f, 12f, 1.5f), 1f, new Color(0.40f, 0.34f, 0.14f), false), (Sp.SeaKelp, 1, new Vector3(1.5f, 9f, 1.5f), 1f, new Color(0.30f, 0.33f, 0.12f), false),
                (Sp.SeaGrass, 0, new Vector3(1.3f, 0.9f, 1.3f), 0.5f, new Color(0.30f, 0.44f, 0.18f), false), (Sp.SeaGrass, 1, new Vector3(1.3f, 0.9f, 1.3f), 0.5f, new Color(0.22f, 0.40f, 0.16f), false),
                (Sp.CoralBranching, 0, Vector3.one * 2f, 0.04f, Color.white, false), (Sp.CoralBranching, 1, Vector3.one * 2f, 0.04f, Color.white, false),
                (Sp.CoralBrain, 0, Vector3.one * 2.2f, 0f, Color.white, false), (Sp.CoralBrain, 1, Vector3.one * 2.2f, 0f, Color.white, false),
                (Sp.CoralTable, 0, Vector3.one * 2f, 0.02f, Color.white, false), (Sp.SeaFan, 0, Vector3.one * 2f, 0.35f, Color.white, false), (Sp.SeaFan, 1, Vector3.one * 2f, 0.35f, Color.white, false),
                (Sp.Anemone, 0, Vector3.one * 1.4f, 0.6f, Color.white, false), (Sp.Anemone, 1, Vector3.one * 1.4f, 0.6f, Color.white, false),
                (Sp.Sponge, 0, Vector3.one * 1.6f, 0.03f, Color.white, false), (Sp.Sponge, 1, Vector3.one * 1.6f, 0.03f, Color.white, false), (Sp.Sponge, 2, Vector3.one * 1.6f, 0.03f, Color.white, false),
                (Sp.GlowFrond, 0, new Vector3(1.4f, 6f, 1.4f), 1f, new Color(0.20f, 0.95f, 0.85f), true), (Sp.GlowFrond, 1, new Vector3(1.4f, 6f, 1.4f), 1f, new Color(0.85f, 0.35f, 0.95f), true),
            };
            foreach (var it in sl)
            {
                var mesh = VegetationLibrary.Get(it.s, it.v).near;
                sea.AddSway(mesh, it.c, Matrix4x4.TRS(Origin + new Vector3(x, 0f, z), Quaternion.Euler(0f, 30f, 0f), it.scale), it.glow, it.sway, true);
                Label($"{it.s} {it.v}", new Vector3(x, 0.05f, z - 3.5f), 0.1f, new Color(0.8f, 0.95f, 1f));
                x += 5f;
            }
            sea.Seal();
            Label("Sea life", new Vector3(-8f, 0.05f, z), 0.3f, new Color(0.6f, 0.9f, 1f), TextAnchor.MiddleRight);
            rows.Add(("Sea life", z, x));
            z += RowStep;
        }

        // terrain surface swatches
        float swatchZ = z + 10f;
        rows.Add(("Terrain surfaces", swatchZ + 12f, 14 * 26f));
        Label("Terrain surfaces", new Vector3(-8f, 0.05f, swatchZ + 12f), 0.3f, new Color(1f, 0.85f, 0.5f), TextAnchor.MiddleRight);
        veg.Seal();
        BuildGround(z + 60f, swatchZ);

        // a sun of its own
        var sg = new GameObject("Gallery sun");
        sg.transform.SetParent(transform, false);
        sun = sg.AddComponent<Light>();
        sun.type = LightType.Directional; sun.shadows = LightShadows.Soft;
        RenderSettings.sun = sun;
        bounds = new Bounds(Origin + new Vector3(200f, 0f, z * 0.5f), new Vector3(1200f, 400f, z + 400f));
    }

    static readonly (TerrainType t, string name)[] Swatches =
    {
        (TerrainType.Grassland, "meadow"), (TerrainType.Forest, "forest floor"), (TerrainType.Taiga, "taiga floor"), (TerrainType.Desert, "sand"),
        (TerrainType.CrackedGround, "cracked earth"), (TerrainType.Snow, "snow"), (TerrainType.Swamp, "mud"), (TerrainType.Mountains, "scree + strata"),
        (TerrainType.Regolith, "regolith"), (TerrainType.SaltFlat, "salt crust"), (TerrainType.Ice, "ice"), (TerrainType.CrystalField, "crystal"),
        (TerrainType.LavaRock, "volcanic embers"), (TerrainType.Canyon, "canyon"),
    };

    /// The ground: a flat meadow under the rows, then a strip of terrain swatches (with a bank each, so
    /// slopes show rock strata), all drawn with Battlefield/Terrain and BattlefieldGround's channels.
    void BuildGround(float rowsEnd, float swatchZ)
    {
        const float step = 2f, x0 = -60f, swW = 26f;
        float x1 = Swatches.Length * swW + 40f;
        float z0 = -40f, z1 = swatchZ + 40f;
        int nx = Mathf.CeilToInt((x1 - x0) / step) + 1, nz = Mathf.CeilToInt((z1 - z0) / step) + 1;
        var pos = new List<Vector3>(nx * nz); var nor = new List<Vector3>(nx * nz); var col = new List<Color>(nx * nz);
        var u0 = new List<Vector4>(nx * nz); var u1 = new List<Vector4>(nx * nz); var u2 = new List<Vector4>(nx * nz);
        var h = new float[nx * nz];
        int SwatchAt(float x) => Mathf.Clamp(Mathf.FloorToInt(x / swW), 0, Swatches.Length - 1);
        for (int j = 0; j < nz; j++)
            for (int i = 0; i < nx; i++)
            {
                float x = x0 + i * step, z = z0 + j * step;
                float y = 0f;
                if (z > swatchZ - 4f && x >= 0f)
                {
                    // each swatch: gentle swell plus a steep bank at its back
                    float lz = z - swatchZ;
                    y = Mathf.PerlinNoise(x * 0.06f, z * 0.06f) * 1.5f + Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(14f, 24f, lz)) * 9f;
                }
                h[j * nx + i] = y;
            }
        for (int j = 0; j < nz; j++)
            for (int i = 0; i < nx; i++)
            {
                float x = x0 + i * step, z = z0 + j * step;
                float hl = h[j * nx + Mathf.Max(0, i - 1)], hr = h[j * nx + Mathf.Min(nx - 1, i + 1)];
                float hd = h[Mathf.Max(0, j - 1) * nx + i], hu = h[Mathf.Min(nz - 1, j + 1) * nx + i];
                var n = new Vector3(hl - hr, 2f * step, hd - hu).normalized;
                pos.Add(new Vector3(x, h[j * nx + i], z)); nor.Add(n);
                TerrainType t = TerrainType.Grassland;
                bool swatch = z > swatchZ - 4f && x >= 0f && x < Swatches.Length * swW;
                if (swatch) t = Swatches[SwatchAt(x)].t;
                var c = BattlefieldGround.BaseColour(t, x, z, 3f, 7f, new Color(0.4f, 0.4f, 0.38f));
                if (1f - n.y > 0.12f) c = Color.Lerp(c, new Color(0.42f, 0.40f, 0.38f), Mathf.Clamp01((1f - n.y - 0.12f) * 5f));
                if (t == TerrainType.LavaRock) { float g = Mathf.Clamp01(Mathf.PerlinNoise(x * 0.2f, z * 0.2f) * 1.6f - 0.9f); c = Color.Lerp(c, new Color(1f, 0.42f, 0.08f), g); c.a = g; } else c.a = 0f;
                col.Add(c);
                BattlefieldGround.SwatchWeights(t, out var a, out var b, out var d);
                u0.Add(a); u1.Add(b); u2.Add(d);
            }
        var tri = new List<int>((nx - 1) * (nz - 1) * 6);
        for (int j = 0; j < nz - 1; j++)
            for (int i = 0; i < nx - 1; i++)
            {
                int a = j * nx + i, b = a + 1, c = a + nx, e = c + 1;
                tri.Add(a); tri.Add(c); tri.Add(e); tri.Add(a); tri.Add(e); tri.Add(b);
            }
        var mesh = new Mesh { name = "VegetationGalleryGround", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
        mesh.SetVertices(pos); mesh.SetNormals(nor); mesh.SetColors(col);
        mesh.SetUVs(0, u0); mesh.SetUVs(1, u1); mesh.SetUVs(2, u2);
        mesh.SetTriangles(tri, 0); mesh.RecalculateBounds();
        owned.Add(mesh);
        var sh = Resources.Load<Shader>("Shaders/BattlefieldTerrain");
        var mat = new Material(sh != null ? sh : Shader.Find("Universal Render Pipeline/Lit")) { name = "GalleryGround" };
        owned.Add(mat);
        var go = new GameObject("Gallery ground");
        go.transform.SetParent(transform, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = mat;
        for (int s = 0; s < Swatches.Length; s++)
            Label(Swatches[s].name, new Vector3(s * swW + swW * 0.5f, 0.6f, swatchZ - 6f), 0.14f, Color.white);
    }

    // ---- light, camera, input ------------------------------------------------------------------

    void ApplyLight()
    {
        float elev = BattlefieldAtmosphere.SunElevation(hour);
        bool night = elev < -3f;
        sun.transform.rotation = Quaternion.Euler(night ? 35f : Mathf.Max(elev, 4f), hour * 15f + 30f, 0f);
        sun.color = night ? new Color(0.55f, 0.65f, 0.9f) : new Color(1f, 0.96f, 0.9f);
        sun.intensity = night ? 0.12f : 1.5f;
        float day = Mathf.Clamp01(elev / 25f + 0.15f);
        var sky = new Color(0.52f, 0.66f, 0.84f) * Mathf.Lerp(0.04f, 1f, day);
        if (cam != null) { cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = sky; }
        var amb = new Color(0.45f, 0.5f, 0.58f) * Mathf.Lerp(0.15f, 0.9f, day);
        var sh = new UnityEngine.Rendering.SphericalHarmonicsL2();
        sh.AddAmbientLight(amb * 0.75f);
        sh.AddDirectionalLight(Vector3.up, amb * 0.6f, 1f);
        RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Custom;
        RenderSettings.ambientProbe = sh;
        RenderSettings.ambientLight = amb;
        RenderSettings.fog = false;
        float nightK = BuildingModels.NightFromElevation(elev);
        BuildingModels.SetNight(nightK);
        Shader.SetGlobalFloat("_BattlefieldNight", nightK);
    }

    void ApplyCamera()
    {
        if (cam == null) return;
        cam.nearClipPlane = 0.2f; cam.farClipPlane = 4000f; cam.fieldOfView = 45f;
        var rot = Quaternion.Euler(pitch, yaw, 0f);
        cam.transform.SetPositionAndRotation(focus + Vector3.up * 3f + rot * new Vector3(0f, 0f, -dist), rot);
    }

    void Update()
    {
        if (cam == null) { Close(); return; }
        if (UIFactory.IsTypingInField()) return;
        bool overUI = EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
        float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
        if (Input.GetKeyDown(KeyCode.Backspace)) { Close(); return; }
        if (Input.GetKeyDown(KeyCode.N)) { hour = BattlefieldAtmosphere.SunElevation(hour) < 0f ? 14f : 22f; ApplyLight(); }
        if (Input.GetKeyDown(KeyCode.LeftBracket)) { hour = Mathf.Repeat(hour - 1f, 24f); ApplyLight(); }
        if (Input.GetKeyDown(KeyCode.RightBracket)) { hour = Mathf.Repeat(hour + 1f, 24f); ApplyLight(); }
        if (Input.GetKeyDown(KeyCode.Minus)) BattlefieldVegetation.WindSetting = Mathf.Max(0f, BattlefieldVegetation.WindSetting - 0.25f);
        if (Input.GetKeyDown(KeyCode.Equals)) BattlefieldVegetation.WindSetting = Mathf.Min(3f, BattlefieldVegetation.WindSetting + 0.25f);
        float fast = Input.GetKey(KeyCode.LeftShift) ? 3f : 1f;
        Vector3 fwd = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward, right = Quaternion.Euler(0f, yaw, 0f) * Vector3.right;
        Vector3 move = Vector3.zero;
        if (Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow)) move += fwd;
        if (Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow)) move -= fwd;
        if (Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow)) move += right;
        if (Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow)) move -= right;
        if (Input.GetKey(KeyCode.Q)) yaw -= 60f * dt;
        if (Input.GetKey(KeyCode.E)) yaw += 60f * dt;
        focus += move * Mathf.Max(dist, 10f) * 0.9f * fast * dt;
        if (!overUI)
        {
            float wheel = Input.mouseScrollDelta.y;
            if (Mathf.Abs(wheel) > 0.01f) dist = Mathf.Clamp(dist * Mathf.Pow(0.88f, wheel), 3f, 3000f);
            if (Input.GetMouseButtonDown(1) || Input.GetMouseButtonDown(2)) { dragging = true; lastMouse = Input.mousePosition; }
        }
        if (!Input.GetMouseButton(1) && !Input.GetMouseButton(2)) dragging = false;
        if (dragging)
        {
            var d = Input.mousePosition - lastMouse; lastMouse = Input.mousePosition;
            yaw += d.x * 0.25f; pitch = Mathf.Clamp(pitch - d.y * 0.2f, 2f, 88f);
        }
    }

    void LateUpdate()
    {
        ApplyCamera();
        veg?.Draw(cam);
        sea?.Draw(bounds);
    }

    void OnGUI()
    {
        GUI.Label(new Rect(12, 70, 1100, 24), $"Vegetation gallery — right-drag orbit, WASD pan, Q/E turn, wheel zoom, N night/day, [ ] hour, -/= wind ({BattlefieldVegetation.WindSetting:F2}), Backspace close" +
                                               $"   ·   {veg?.DrawCalls} draws");
    }

    void OnDestroy() { if (Instance == this) Close(); }
}
