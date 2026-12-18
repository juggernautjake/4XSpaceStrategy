using UnityEngine;

/// GROUND TERRAIN RULES (2026-12-18, docs/ground-warfare-design.md §3.2, stage G3).
///
/// Jacob: "What does that look like on different planets and in different and mixed terrain types and
/// biomes?" The design answers with one table: every terrain type, what it becomes on the battlefield,
/// and what it costs each kind of unit to cross it. This file IS that table, as data, so the G4 battle
/// scene can path over it without re-deciding anything.
///
///   Cost      a movement-cost multiplier per mobility class (Infantry, Wheeled, Tracked, Walker, Hover,
///             Amphibious). 1 = open ground. Impassable = float.PositiveInfinity (the design's "no").
///             The numbers start from the AutoRoads costs (plains 1, forest 1.6, swamp 2.5, mountains 6,
///             water impassable) and are the design table's values verbatim.
///   Roads     multiply every class's cost by RoadMultiplier (0.5).
///   Cover     0..1, how much a unit standing in it is protected/concealed.
///   Sight     0..1, the share of sight range lost looking into or through it (heat haze, ash, canopy).
///   Hazard    what the terrain does on its own (lava heat, crevasses, thin ice, eruptions...). G4 acts on it.
///
/// Aquatic races (Species.aquatic) swim: their infantry crosses deep water at AquaticSwimCost.
/// Built structures (a city block, a plant) are handled by StructureCost: infantry can go in (and fight
/// from windows), vehicles go round through the streets.
///
/// Pure data + lookup. BattlefieldData.CostGrid() exports the per-tile grid the battle will path on.
public static class GroundTerrainRules
{
    public enum Mobility { Infantry, Wheeled, Tracked, Walker, Hover, Amphibious }
    public const int MobilityCount = 6;

    public enum Hazard { None, Heat, Lava, Crevasse, ThinIce, Eruption, Storm }

    public const float Impassable = float.PositiveInfinity;
    public const float RoadMultiplier = 0.5f;
    public const float AquaticSwimCost = 1.2f;

    public struct Rule
    {
        public float[] cost;      // by Mobility
        public float cover;       // 0..1
        public float sight;       // 0..1 share of sight lost
        public Hazard hazard;
        public string onField;    // what the design says it becomes
    }

    const float X = Impassable;
    static Rule[] table;

    static Rule R(string onField, float inf, float wheel, float track, float walker, float hover, float amph,
                  float cover, float sight, Hazard hz = Hazard.None)
        => new Rule { cost = new[] { inf, wheel, track, walker, hover, amph }, cover = cover, sight = sight, hazard = hz, onField = onField };

    static void Build()
    {
        int n = System.Enum.GetValues(typeof(TerrainType)).Length;
        table = new Rule[n];
        //                                                     Inf  Whl  Trk  Wlk  Hov  Amph  cover sight
        var open      = R("Open ground, scattered rocks",      1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.1f, 0.05f, 0.00f);
        var forest    = R("Trees with trunks and canopy",      1.2f, 3.0f, 1.8f, 1.4f, 2.0f, 3.0f, 0.60f, 0.50f);
        var jungle    = R("Dense jungle",                      1.2f, X,    1.8f, 1.4f, 2.0f, X,    0.75f, 0.65f);
        var hills     = R("Slopes and ridges",                 1.4f, 1.8f, 1.5f, 1.2f, 1.3f, 1.9f, 0.35f, 0.00f);
        var mountains = R("Cliffs and passes",                 2.5f, X,    X,    2.0f, 3.0f, X,    0.60f, 0.30f);
        var swamp     = R("Shallow water and reeds",           2.0f, X,    2.5f, 1.6f, 1.0f, 1.3f, 0.40f, 0.35f);
        var desert    = R("Sand, heat haze",                   1.3f, 1.5f, 1.2f, 1.3f, 1.0f, 1.6f, 0.10f, 0.15f);
        var dunes     = R("Sand ridges (hull-down cover)",     1.3f, 2.0f, 1.2f, 1.3f, 1.0f, 2.0f, 0.30f, 0.15f);
        var saltflat  = R("Glassy salt flat",                  1.3f, 1.5f, 1.2f, 1.3f, 1.0f, 1.6f, 0.02f, 0.10f);
        var snow      = R("Snowfields",                        1.6f, 2.0f, 1.3f, 1.5f, 1.0f, 2.0f, 0.10f, 0.10f);
        var glacier   = R("Glacier with crevasses",            1.6f, 2.0f, 1.3f, 1.5f, 1.0f, 2.0f, 0.10f, 0.10f, Hazard.Crevasse);
        var ice       = R("Ice sheet (cracks under weight)",   1.3f, 1.5f, 1.5f, 1.5f, 1.0f, 1.5f, 0.02f, 0.05f, Hazard.ThinIce);
        var deep      = R("Deep water",                        X,    X,    X,    X,    1.2f, 1.5f, 0.00f, 0.00f);
        var reef      = R("Reef shallows",                     X,    X,    X,    X,    1.2f, 2.0f, 0.10f, 0.00f);
        var river     = R("Shallow fords, deep channels",      2.0f, X,    2.0f, 1.5f, 1.0f, 1.0f, 0.10f, 0.00f);
        var beach     = R("Landing beach",                     1.2f, 1.3f, 1.2f, 1.2f, 1.0f, 1.1f, 0.05f, 0.00f);
        var volcanic  = R("Ash plains, black glass",           1.3f, 1.5f, 1.3f, 1.3f, 1.0f, 1.6f, 0.15f, 0.05f, Hazard.Heat);
        var ash       = R("Ash plains (ash clouds)",           1.3f, 1.5f, 1.3f, 1.3f, 1.0f, 1.6f, 0.15f, 0.30f, Hazard.Heat);
        var lava      = R("Lava channels",                     X,    X,    X,    X,    1.0f, X,    0.00f, 0.20f, Hazard.Lava);
        var vents     = R("Vents that erupt on a timer",       1.2f, 1.5f, 1.3f, 1.2f, 1.0f, 1.6f, 0.15f, 0.15f, Hazard.Eruption);
        var crystal   = R("Crystal spires (reflect energy)",   1.3f, 1.5f, 1.3f, 1.2f, 1.0f, 1.6f, 0.40f, 0.20f);
        var metal     = R("Metal plates (block sensors)",      1.3f, 1.5f, 1.3f, 1.2f, 1.0f, 1.6f, 0.20f, 0.10f);
        var crater    = R("Craters and rims",                  1.2f, 1.4f, 1.2f, 1.2f, 1.0f, 1.5f, 0.25f, 0.00f);
        var barren    = R("Bare rock and dust",                1.2f, 1.4f, 1.2f, 1.2f, 1.0f, 1.5f, 0.10f, 0.00f);
        var badlands  = R("Broken gullies",                    1.4f, 1.7f, 1.4f, 1.3f, 1.2f, 1.8f, 0.35f, 0.05f);
        var storm     = R("Moving weather front",              1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.1f, 0.05f, 0.60f, Hazard.Storm);

        for (int i = 0; i < n; i++) table[i] = open;
        void S(TerrainType t, Rule r) => table[(int)t] = r;
        S(TerrainType.Plains, open); S(TerrainType.Grassland, open); S(TerrainType.Steppe, open); S(TerrainType.Savanna, open);
        S(TerrainType.Forest, forest); S(TerrainType.Taiga, forest); S(TerrainType.Jungle, jungle);
        S(TerrainType.Hills, hills); S(TerrainType.Highlands, hills);
        S(TerrainType.Mountains, mountains); S(TerrainType.Canyon, mountains);
        S(TerrainType.Swamp, swamp);
        S(TerrainType.Desert, desert); S(TerrainType.Dunes, dunes); S(TerrainType.SaltFlat, saltflat);
        S(TerrainType.Tundra, snow); S(TerrainType.Snow, snow); S(TerrainType.Glacier, glacier);
        S(TerrainType.FrozenSea, ice); S(TerrainType.Ice, ice);
        S(TerrainType.Ocean, deep); S(TerrainType.Lake, deep); S(TerrainType.Reef, reef);
        S(TerrainType.River, river);
        S(TerrainType.Beach, beach); S(TerrainType.Island, beach);
        S(TerrainType.AshWaste, ash); S(TerrainType.LavaRock, volcanic); S(TerrainType.ObsidianFlat, volcanic); S(TerrainType.CrackedGround, volcanic);
        S(TerrainType.MagmaField, lava); S(TerrainType.MoltenRock, lava); S(TerrainType.Volcano, lava);
        S(TerrainType.GeyserField, vents); S(TerrainType.CryoVolcano, vents);
        S(TerrainType.CrystalField, crystal); S(TerrainType.MetallicCrust, metal);
        S(TerrainType.Crater, crater); S(TerrainType.Regolith, barren); S(TerrainType.Barren, barren);
        S(TerrainType.Badlands, badlands); S(TerrainType.Wasteland, barren);
        S(TerrainType.Storm, storm); S(TerrainType.GasClouds, storm);
    }

    public static Rule Get(TerrainType t)
    {
        if (table == null) Build();
        int i = (int)t;
        return i >= 0 && i < table.Length ? table[i] : table[0];
    }

    /// Movement cost multiplier for a unit of class `m` on terrain `t`. Impassable = +Infinity.
    /// `road`: a road or street runs through the tile (×0.5, and wheels can use it whatever is around).
    /// `aquatic`: the unit's race swims (infantry cross deep water).
    public static float Cost(TerrainType t, Mobility m, bool road = false, bool aquatic = false)
    {
        var r = Get(t);
        float c = r.cost[(int)m];
        if (float.IsInfinity(c) && aquatic && m == Mobility.Infantry && IsWater(t)) c = AquaticSwimCost;
        if (road)
        {
            // A road through forest or over a ford is still a road: wheels and tracks can use it.
            if (float.IsInfinity(c) && !IsWater(t) && t != TerrainType.MagmaField && t != TerrainType.MoltenRock && t != TerrainType.Volcano) c = 1f;
            c *= RoadMultiplier;
        }
        return c;
    }

    public static bool Passable(TerrainType t, Mobility m, bool road = false, bool aquatic = false)
        => !float.IsInfinity(Cost(t, m, road, aquatic));

    public static float Cover(TerrainType t) => Get(t).cover;
    public static float SightPenalty(TerrainType t) => Get(t).sight;
    public static Hazard HazardOf(TerrainType t) => Get(t).hazard;

    /// Inside a built structure (a block of a city, a plant hall): infantry fight through it,
    /// vehicles must use the streets.
    public static float StructureCost(Mobility m) => m == Mobility.Infantry ? 1.5f : m == Mobility.Walker ? 3f : Impassable;
    public const float StructureCover = 0.8f;
    public const float StructureSight = 0.9f;

    /// Slope limit, degrees: steeper ground is impassable to wheels and tracks (cliffs block, §3.2).
    public static float MaxSlope(Mobility m)
    {
        switch (m)
        {
            case Mobility.Wheeled: return 28f;
            case Mobility.Tracked: return 35f;
            case Mobility.Amphibious: return 30f;
            case Mobility.Hover: return 30f;
            case Mobility.Walker: return 50f;
            default: return 60f;
        }
    }

    public static bool IsWater(TerrainType t)
        => t == TerrainType.Ocean || t == TerrainType.Lake || t == TerrainType.Reef || t == TerrainType.River;
}
