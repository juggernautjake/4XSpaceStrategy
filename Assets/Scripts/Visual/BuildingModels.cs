using System.Collections.Generic;
using UnityEngine;

/// THE PROCEDURAL BUILDING LIBRARY (2026-12-18).
///
/// Jacob: "We will need to work on the 3D representations of cities and utilities and stuff."
///
/// Until now buildings were placeholders in two places — coloured cubes on the globe (SurfaceBuildings3D)
/// and grey boxes on the battlefield (BattlefieldStructures; "the capitol is a white tower with grey
/// boxes"). This is ONE library both draw from, so a city, a farm or a reactor reads as the same thing
/// from orbit and from the trenches:
///
///   Model Get(type, level, variant, role, globe, ruin)
///       One combined mesh per (building type, level 1..3, seeded variant, role in its footprint, LOD,
///       damage stage). Built on first use, cached forever (a few ms each; BuildingModels logs it).
///   role        a building covers several surface cells; each cell is one model. The ANCHOR cell (the
///               one nearest the footprint's middle) carries the landmark (the capitol tower, the reactor
///               dome, the mine headframe); FILL cells carry the rest (cooling towers, fields, pads);
///               a one-cell building gets the SINGLE model (the essentials squeezed into one cell).
///   variant     0..Variants-1 from a hash of the cell, so a city never repeats block for block.
///   level       1..3: grows — more floors, bigger towers, more detail (a level-3 farm has greenhouses).
///   globe       the simplified LOD for the planet view (small parts dropped, fewer segments).
///   ruin        0 intact, 1 damaged, 2 wrecked: the same building broken off under a ragged collapse
///               line with rubble heaped round it (BuildingKit).
///   apron       (globe surface only) the CATEGORY GROUND the building stands on: a pad edged in the build
///               menu's category colour (power yellow, industry orange, science violet, military red, civil
///               = the owner's colour with street lights), so a cell says what it is from orbit before its
///               silhouette does. The battlefield paints its own ground and asks without it.
///
/// UNITS: metres; a cell is CellMetres (32 m) square, centred on the origin, ground at y = 0.
///
/// THE TABLE (BuildTable) maps every SurfaceBuildingType to one generator. To swap in an artist's model
/// later, point the type at a generator that returns that mesh — nothing else changes.
///
/// MATERIAL: one shared material, Buildings/Procedural (Assets/Resources/Shaders/BuildingLit.shader);
/// everything else is in the vertices. Night windows follow the global _BuildingNight (SetNight).
public static partial class BuildingModels
{
    public enum Role { Anchor = 0, FillA = 1, FillB = 2, Single = 3, Site = 4 }

    public const int Variants = 4;
    public const float CellMetres = 32f;

    public delegate void Generator(BuildingKit k);

    public sealed class Model
    {
        public Mesh mesh;
        public BuildingKit.Solid[] solids;
        public int parts, vertices;
        public float height;
    }

    // ============================================================================================
    // THE TABLE: building type -> generator. One line per type; anything missing falls back by category.
    // ============================================================================================

    static Dictionary<SurfaceBuildingType, Generator> table;

    static void BuildTable()
    {
        table = new Dictionary<SurfaceBuildingType, Generator>();
        void T(SurfaceBuildingType t, Generator g) => table[t] = g;
        // Civil
        T(SurfaceBuildingType.Settlement, Settlement);
        T(SurfaceBuildingType.Town, Town);
        T(SurfaceBuildingType.CityBlock, CityBlock);
        T(SurfaceBuildingType.City, City);
        T(SurfaceBuildingType.Arcology, Arcology);
        T(SurfaceBuildingType.Habitat, Habitat);
        T(SurfaceBuildingType.PlanetCapitol, Capitol);
        T(SurfaceBuildingType.CityCenter, CityCenter);
        T(SurfaceBuildingType.PlanetaryAdministration, Administration);
        T(SurfaceBuildingType.ColonyShipBase, ColonyBase);
        T(SurfaceBuildingType.StorageDepot, Storage);
        T(SurfaceBuildingType.StorageFacility, Storage);
        T(SurfaceBuildingType.LogisticsHub, Logistics);
        T(SurfaceBuildingType.Road, Road);
        T(SurfaceBuildingType.Interstate, Interstate);
        T(SurfaceBuildingType.SpawningReef, SpawningReef);
        T(SurfaceBuildingType.CryoVault, CryoVault);
        T(SurfaceBuildingType.MotherTree, MotherTree);
        // Agriculture
        T(SurfaceBuildingType.Farm, Farm);
        T(SurfaceBuildingType.IrrigationHub, IrrigationHub);
        T(SurfaceBuildingType.HydroPump, HydroPump);
        T(SurfaceBuildingType.DesalinationPlant, Desalination);
        // Electrical
        T(SurfaceBuildingType.FissionReactor, Fission);
        T(SurfaceBuildingType.SteamTurbine, SteamTurbine);
        T(SurfaceBuildingType.CombustionPlant, Combustion);
        T(SurfaceBuildingType.FusionReactor, Fusion);
        T(SurfaceBuildingType.GeothermalPlant, Geothermal);
        T(SurfaceBuildingType.HydroPlant, Hydro);
        T(SurfaceBuildingType.TidalGenerator, Tidal);
        T(SurfaceBuildingType.SolarArray, Solar);
        T(SurfaceBuildingType.WindFarm, Wind);
        T(SurfaceBuildingType.PowerNode, PowerNode);
        T(SurfaceBuildingType.PowerDistribution, Substation);
        T(SurfaceBuildingType.Capacitor, Capacitor);
        T(SurfaceBuildingType.SunGrove, SunGrove);
        // Industry
        T(SurfaceBuildingType.Mine, Mine);
        T(SurfaceBuildingType.DeepCoreMine, DeepCoreMine);
        T(SurfaceBuildingType.Factory, Factory);
        T(SurfaceBuildingType.Refinery, Refinery);
        T(SurfaceBuildingType.MagmaForge, MagmaForge);
        // Science
        T(SurfaceBuildingType.ResearchOutpost, ResearchLab);
        T(SurfaceBuildingType.ResearchCenter, ResearchCenter);
        T(SurfaceBuildingType.ParticleAccelerator, Accelerator);
        T(SurfaceBuildingType.DeepSpaceArray, DeepSpaceArray);
        T(SurfaceBuildingType.CulturalInstitute, Cultural);
        T(SurfaceBuildingType.ProvingGrounds, ProvingGrounds);
        T(SurfaceBuildingType.ResonanceSpire, ResonanceSpire);
        T(SurfaceBuildingType.DeepArchive, DeepArchive);
        // Military
        T(SurfaceBuildingType.Spaceport, Spaceport);
        T(SurfaceBuildingType.SurfaceShipyard, Shipyard);
        T(SurfaceBuildingType.OrbitalFoundry, OrbitalFoundry);
    }

    public static Generator GeneratorOf(SurfaceBuildingType t)
    {
        if (table == null) BuildTable();
        if (table.TryGetValue(t, out var g)) return g;
        var info = SurfaceBuildingDatabase.Get(t);
        switch (info != null ? info.category : SurfaceBuildingCategory.Industry)
        {
            case SurfaceBuildingCategory.Civil: return Storage;
            case SurfaceBuildingCategory.Electrical: return Substation;
            case SurfaceBuildingCategory.Agriculture: return IrrigationHub;
            case SurfaceBuildingCategory.Science: return ResearchLab;
            case SurfaceBuildingCategory.Military: return ProvingGrounds;
            default: return Factory;
        }
    }

    /// Types drawn as flat paint on the battlefield (no model there).
    public static bool IsRoad(SurfaceBuildingType t) => t == SurfaceBuildingType.Road || t == SurfaceBuildingType.Interstate;

    // ============================================================================================
    // CACHE
    // ============================================================================================

    static readonly Dictionary<long, Model> cache = new Dictionary<long, Model>();
    static int builtCount, builtVerts; static double builtMs;
    static int totalBuilt; static double totalMs;

    static long KeyOf(SurfaceBuildingType t, int level, int variant, Role role, bool globe, int ruin, bool apron)
        => ((long)(int)t << 16) | ((long)Mathf.Clamp(level, 1, 3) << 12) | ((long)(variant & 7) << 8) | ((long)role << 4) | (globe ? 8L : 0L) | (apron ? 4L : 0L) | (long)Mathf.Clamp(ruin, 0, 2);

    /// The model for one cell of a building (built on first use, then cached). `apron`: stand it on its
    /// category ground (the globe surface does; the battlefield paints its own).
    public static Model Get(SurfaceBuildingType t, int level, int variant, Role role, bool globe = false, int ruin = 0, bool apron = false)
    {
        variant = ((variant % Variants) + Variants) % Variants;
        long key = KeyOf(t, level, variant, role, globe, ruin, apron);
        if (cache.TryGetValue(key, out var m) && m.mesh != null) return m;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var k = new BuildingKit(t, level, variant, role, globe, ruin);
        try
        {
            if (apron && role != Role.Site) Apron(k);
            if (role == Role.Site) Site(k);
            else GeneratorOf(t)(k);
        }
        catch (System.Exception e) { Debug.LogWarning($"[BuildingModels] {t} L{level} v{variant} {role}: {e.Message}\n{e.StackTrace}"); }
        if (k.VertexCount == 0) k.Block(0f, 0f, 8f, 8f, 4f, Concrete, 0f, 0f, true, true);
        m = new Model
        {
            mesh = k.ToMesh($"Bld_{t}_L{level}_v{variant}_{role}{(globe ? "_g" : "")}{(apron ? "_a" : "")}{(ruin > 0 ? "_r" + ruin : "")}"),
            solids = k.solids.ToArray(), parts = k.parts, vertices = k.VertexCount, height = k.top,
        };
        cache[key] = m;
        sw.Stop();
        builtCount++; builtVerts += m.vertices; builtMs += sw.Elapsed.TotalMilliseconds;
        totalBuilt++; totalMs += sw.Elapsed.TotalMilliseconds;
        return m;
    }

    /// "n models (v verts) in t ms" since the last call, or null when nothing was built. Callers log it
    /// once per batch (a battlefield, a globe rebuild, the gallery), so the console isn't flooded.
    public static string TakeBuildReport()
    {
        if (builtCount == 0) return null;
        string s = $"[BuildingModels] built {builtCount} models ({builtVerts:N0} verts) in {builtMs:F1} ms; cache {cache.Count} models, {totalMs:F0} ms total";
        builtCount = 0; builtVerts = 0; builtMs = 0;
        return s;
    }

    public static void LogBuildReport(string context)
    {
        var s = TakeBuildReport();
        if (s != null) Debug.Log(s + (string.IsNullOrEmpty(context) ? "" : $" ({context})"));
    }

    public static void ClearCache()
    {
        foreach (var m in cache.Values) if (m.mesh != null) Object.Destroy(m.mesh);
        cache.Clear();
    }

    /// Role of footprint cell `index` (anchor = the cell nearest the middle) in a building of `cells` cells.
    public static Role RoleFor(bool anchor, int index, int cells)
    {
        if (cells <= 1) return Role.Single;
        if (anchor) return Role.Anchor;
        return (index & 1) == 1 ? Role.FillA : Role.FillB;
    }

    /// Damage stage from a building's health (1 = intact).
    public static int RuinOf(float health) => health >= 0.8f ? 0 : health >= 0.4f ? 1 : 2;

    /// Variant from a cell (stable, well mixed).
    public static int VariantOf(int x, int y, int salt = 0)
    {
        uint h = (uint)(x * 73856093) ^ (uint)(y * 19349663) ^ (uint)(salt * 83492791);
        h ^= h >> 13; h *= 0x5bd1e995; h ^= h >> 15;
        return (int)(h % Variants);
    }

    // ============================================================================================
    // MATERIAL AND NIGHT
    // ============================================================================================

    static Material material;
    static readonly int NightId = Shader.PropertyToID("_BuildingNight");
    public static readonly int TintId = Shader.PropertyToID("_Tint");
    public static readonly int GlobeCentreId = Shader.PropertyToID("_GlobeCentre");
    public static readonly int SunPosId = Shader.PropertyToID("_SunPos");

    /// The shared building material (GPU instancing on). Falls back to URP Lit (no vertex colours) if the
    /// shader is missing from the build.
    public static Material Material
    {
        get
        {
            if (material != null) return material;
            var sh = Shader.Find("Buildings/Procedural");
            if (sh == null)
            {
                Debug.LogWarning("[BuildingModels] shader Buildings/Procedural not found; falling back to URP Lit.");
                sh = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            }
            material = new Material(sh) { name = "Buildings", enableInstancing = true };
            return material;
        }
    }

    /// Window light at night, 0 (day) .. 1 (night), for every building drawn outside the globe.
    public static void SetNight(float night) => Shader.SetGlobalFloat(NightId, Mathf.Clamp01(night));

    /// Night amount for a sun elevation in degrees (lights come on through dusk).
    public static float NightFromElevation(float elevDeg) => Mathf.Clamp01(Mathf.InverseLerp(6f, -6f, elevDeg));

    // ============================================================================================
    // PALETTE
    // ============================================================================================

    static BuildingKit.Mat Mk(float r, float g, float b, float gloss = 0.08f, float glow = 0f, float tint = 0f, float emit = 0f)
        => new BuildingKit.Mat(new Color(r, g, b), gloss, glow, tint, emit);

    static readonly BuildingKit.Mat Concrete = Mk(0.66f, 0.64f, 0.60f);
    static readonly BuildingKit.Mat ConcreteDark = Mk(0.47f, 0.46f, 0.44f);
    static readonly BuildingKit.Mat White = Mk(0.88f, 0.88f, 0.86f, 0.2f);
    static readonly BuildingKit.Mat Marble = Mk(0.92f, 0.90f, 0.85f, 0.3f);
    static readonly BuildingKit.Mat Plaster = Mk(0.84f, 0.77f, 0.64f);
    static readonly BuildingKit.Mat Brick = Mk(0.58f, 0.33f, 0.25f);
    static readonly BuildingKit.Mat Glass = Mk(0.16f, 0.25f, 0.33f, 0.85f, 1f);
    static readonly BuildingKit.Mat GlassPale = Mk(0.55f, 0.68f, 0.74f, 0.8f, 0.3f);
    static readonly BuildingKit.Mat Metal = Mk(0.60f, 0.62f, 0.66f, 0.45f);
    static readonly BuildingKit.Mat DarkMetal = Mk(0.25f, 0.26f, 0.29f, 0.35f);
    static readonly BuildingKit.Mat SteelBlue = Mk(0.36f, 0.45f, 0.58f, 0.4f);
    static readonly BuildingKit.Mat RoofRed = Mk(0.56f, 0.25f, 0.19f, 0.1f, 0f, 0.35f);
    static readonly BuildingKit.Mat RoofSlate = Mk(0.32f, 0.33f, 0.36f, 0.15f, 0f, 0.35f);
    static readonly BuildingKit.Mat RoofFlat = Mk(0.40f, 0.40f, 0.41f);
    static readonly BuildingKit.Mat Asphalt = Mk(0.16f, 0.16f, 0.17f, 0.05f);
    static readonly BuildingKit.Mat PaintYellow = Mk(0.92f, 0.76f, 0.18f, 0.2f);
    static readonly BuildingKit.Mat PaintWhite = Mk(0.92f, 0.92f, 0.90f, 0.2f);
    static readonly BuildingKit.Mat HazardRed = Mk(0.78f, 0.16f, 0.12f, 0.2f);
    static readonly BuildingKit.Mat Rust = Mk(0.55f, 0.33f, 0.20f, 0.15f);
    static readonly BuildingKit.Mat SolarPanel = Mk(0.07f, 0.12f, 0.30f, 0.9f);
    static readonly BuildingKit.Mat CropGreen = Mk(0.30f, 0.52f, 0.18f);
    static readonly BuildingKit.Mat CropGold = Mk(0.76f, 0.64f, 0.28f);
    static readonly BuildingKit.Mat Soil = Mk(0.33f, 0.25f, 0.17f);
    static readonly BuildingKit.Mat Leaf = Mk(0.20f, 0.40f, 0.16f);
    static readonly BuildingKit.Mat LeafDark = Mk(0.13f, 0.30f, 0.14f);
    static readonly BuildingKit.Mat Bark = Mk(0.32f, 0.23f, 0.15f);
    static readonly BuildingKit.Mat Water = Mk(0.14f, 0.28f, 0.38f, 0.92f);
    static readonly BuildingKit.Mat Gravel = Mk(0.47f, 0.44f, 0.40f);
    static readonly BuildingKit.Mat Dirt = Mk(0.42f, 0.34f, 0.25f);
    static readonly BuildingKit.Mat Paving = Mk(0.70f, 0.66f, 0.58f, 0.1f);
    static readonly BuildingKit.Mat Flag = Mk(0.85f, 0.85f, 0.85f, 0.1f, 0f, 1f);
    static readonly BuildingKit.Mat Trim = Mk(0.80f, 0.80f, 0.78f, 0.2f, 0f, 0.8f);
    static readonly BuildingKit.Mat Gold = Mk(0.80f, 0.66f, 0.30f, 0.6f);
    static readonly BuildingKit.Mat Beacon = new BuildingKit.Mat(new Color(1f, 0.12f, 0.06f), 0.3f, 0f, 0f, 1.6f, 1f);
    static readonly BuildingKit.Mat LampWarm = new BuildingKit.Mat(new Color(1f, 0.78f, 0.45f), 0.3f, 0f, 0f, 1.0f);
    static readonly BuildingKit.Mat GlowBlue = new BuildingKit.Mat(new Color(0.35f, 0.75f, 1f), 0.6f, 0f, 0f, 1.3f);
    static readonly BuildingKit.Mat GlowCyan = new BuildingKit.Mat(new Color(0.3f, 0.95f, 0.9f), 0.6f, 0f, 0f, 1.2f);
    static readonly BuildingKit.Mat GlowOrange = new BuildingKit.Mat(new Color(1f, 0.45f, 0.1f), 0.3f, 0f, 0f, 1.5f);
    static readonly BuildingKit.Mat GlowViolet = new BuildingKit.Mat(new Color(0.65f, 0.45f, 1f), 0.5f, 0f, 0f, 1.2f);
    static readonly BuildingKit.Mat Steam = Mk(0.86f, 0.87f, 0.88f, 0.05f);

    static readonly BuildingKit.Mat[] Facades =
    {
        Mk(0.66f, 0.64f, 0.60f), Mk(0.74f, 0.68f, 0.56f), Mk(0.56f, 0.58f, 0.60f), Mk(0.58f, 0.36f, 0.28f),
        Mk(0.82f, 0.81f, 0.78f), Mk(0.48f, 0.50f, 0.53f), Mk(0.70f, 0.60f, 0.48f), Mk(0.62f, 0.66f, 0.70f),
    };
    static readonly BuildingKit.Mat[] HouseWalls =
    {
        Mk(0.86f, 0.80f, 0.68f), Mk(0.78f, 0.74f, 0.66f), Mk(0.66f, 0.42f, 0.32f), Mk(0.88f, 0.88f, 0.84f), Mk(0.72f, 0.76f, 0.70f),
    };
    static readonly BuildingKit.Mat[] GlassTints =
    {
        Mk(0.16f, 0.25f, 0.33f, 0.85f, 1f), Mk(0.20f, 0.30f, 0.30f, 0.85f, 1f), Mk(0.26f, 0.24f, 0.22f, 0.85f, 1f), Mk(0.30f, 0.40f, 0.50f, 0.85f, 1f),
    };
    static readonly BuildingKit.Mat[] ContainerCols =
    {
        Mk(0.70f, 0.25f, 0.18f, 0.2f), Mk(0.20f, 0.38f, 0.62f, 0.2f), Mk(0.28f, 0.52f, 0.30f, 0.2f), Mk(0.85f, 0.62f, 0.18f, 0.2f), Mk(0.60f, 0.60f, 0.62f, 0.2f),
    };

    const float Floor = 3.2f;
}
