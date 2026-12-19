using System.Collections.Generic;
using UnityEngine;

/// CITIES, FARMS AND UTILITIES ON THE BATTLEFIELD (2026-12-18, docs/ground-warfare-design.md §4, G3).
///
/// Jacob: "What does that look like near and in cities or near farms? How do we represent the cities and
/// the farms and other utilities on the ground if a battle happens near something like that?"
/// Design §4: "Every building already on the planet stands on the battlefield, at its footprint cells,
/// scaled up." This file turns each PlacedBuilding's footprint cells into 3D placeholder structures:
///
///   City / CityBlock / Town / Settlement   a street grid of multi-storey blocks (City dense and tall,
///                                          Settlement a few low houses with roofs)
///   Capitol / CityCenter / Administration  a paved plaza with a landmark tower on the central cell
///   Farm                                   striped crop rows and a silo with a barn
///   Fission / Combustion / Steam plants    plant hall, cooling towers or stacks, switchyard
///   Fusion / Geothermal / Hydro / Tidal    domed reactor / steam pipes / dam wall
///   Solar / Wind                           tilted panel rows / turbines
///   Power node / distribution / capacitor  pylons / substation / capacitor banks
///   Road / Interstate                      paved strips joining neighbouring road cells (and towns)
///   Spaceport                              landing pads and a control tower
///   Mine / Deep core mine                  an open pit cut into the ground and a headframe
///   Factory, refinery, depots, labs ...    industrial halls, tank farms, warehouses, domed labs
///   Damaged buildings (health < 1)         some of their blocks are rubble, in proportion to the damage
///
/// DATA-DRIVEN: Table() is the one place that maps a building type to a structure Kind and its numbers
/// (floors, lots, colours, road width). Each Kind has one generator below; to swap in real models,
/// replace a generator's boxes with a model (the instancer takes any matrix). Everything is placed in
/// the CELL'S OWN FRAME (BattlefieldCell.axisX/axisY), so a town across a cube-face seam still lines up
/// with its own cells.
///
/// 2026-12-18 REAL MODELS (Jacob: "We will need to work on the 3D representations of cities and
/// utilities and stuff."): every plot now stands the full-detail BuildingModels model for its cell
/// (the shared procedural library the globe draws too) — towers with window bands and setbacks, the
/// capitol's colonnade and spire, crop rows, barns and silos, cooling towers, tokamaks, pylons, pads.
/// One instance per cell: on the lowest ground under the cell, in the cell's own frame, turned by the
/// building's rotation, owner-tinted; damaged buildings use the library's broken variants (health under
/// 0.8 damaged, under 0.4 wrecked) with rubble heaped round them. Solid parts of the model still mark
/// the Structure tiles. The plan and ground paint (streets, plaza, crop rows, the mine pit) are
/// unchanged and the models leave room for them. `UseModelLibrary = false` brings back the box
/// generators below for comparison.
public static class BattlefieldStructures
{
    /// Stand BuildingModels' models (true) or the original box generators (false).
    public static bool UseModelLibrary = true;

    public enum Kind
    {
        None, Road, Urban, Seat, Farm, Tanks, CoolingPlant, StackPlant, Fusion, Geothermal, Hydro, Solar, Wind,
        Pylon, Substation, Capacitor, Spaceport, Mine, Industrial, Refinery, Warehouse, Lab, Dish, Spire,
        Bunker, Shipyard, Landing, GiantTree, Grove, Domes
    }

    public struct Style
    {
        public Kind kind;
        public int minFloors, maxFloors;   // Urban: storeys (3.2 m); others: a size hint
        public int blocks, lots;           // Urban: street blocks per cell side, building lots per block side
        public float density;              // Urban: chance a lot is built (else a little park)
        public float roadHalfWidth;        // Road: half width in cells
        public Color main, accent;
        public bool streets;               // Urban: paved streets at the cell edges
    }

    static Dictionary<SurfaceBuildingType, Style> table;

    static Style S(Kind k, Color main, Color accent) => new Style { kind = k, main = main, accent = accent, minFloors = 1, maxFloors = 1, density = 1f };
    static Style U(int blocks, int lots, int minF, int maxF, float density, bool streets)
        => new Style { kind = Kind.Urban, blocks = blocks, lots = lots, minFloors = minF, maxFloors = maxF, density = density, streets = streets, main = Concrete, accent = Roof };

    static readonly Color Concrete = new Color(0.60f, 0.59f, 0.56f);
    static readonly Color Steel = new Color(0.55f, 0.58f, 0.62f);
    static readonly Color Roof = new Color(0.42f, 0.24f, 0.18f);
    static readonly Color White = new Color(0.86f, 0.86f, 0.84f);
    static readonly Color Glass = new Color(0.30f, 0.42f, 0.52f);
    static readonly Color Dark = new Color(0.26f, 0.27f, 0.28f);
    static readonly Color Rust = new Color(0.55f, 0.36f, 0.22f);
    static readonly Color Solar = new Color(0.10f, 0.16f, 0.32f);
    static readonly Color Rubble = new Color(0.36f, 0.34f, 0.31f);
    static readonly Color Asphalt = new Color(0.17f, 0.17f, 0.18f);
    static readonly Color Pavement = new Color(0.52f, 0.51f, 0.49f);
    static readonly Color Plaza = new Color(0.70f, 0.66f, 0.58f);
    static readonly Color Apron = new Color(0.47f, 0.47f, 0.46f);
    static readonly Color Dirt = new Color(0.40f, 0.33f, 0.25f);
    static readonly Color Soil = new Color(0.33f, 0.25f, 0.17f);

    /// THE TABLE: building type -> structure kind and its numbers. Anything missing falls back by category.
    static void BuildTable()
    {
        table = new Dictionary<SurfaceBuildingType, Style>();
        void T(SurfaceBuildingType t, Style s) => table[t] = s;
        T(SurfaceBuildingType.City, U(2, 2, 5, 14, 0.92f, true));
        T(SurfaceBuildingType.CityBlock, U(2, 2, 4, 10, 0.88f, true));
        T(SurfaceBuildingType.Town, U(1, 2, 2, 4, 0.8f, true));
        T(SurfaceBuildingType.Settlement, U(1, 2, 1, 2, 0.5f, false));
        T(SurfaceBuildingType.Arcology, U(1, 1, 30, 45, 1f, true));
        T(SurfaceBuildingType.Habitat, S(Kind.Domes, White, Glass));
        T(SurfaceBuildingType.PlanetCapitol, S(Kind.Seat, White, new Color(0.78f, 0.68f, 0.38f)));
        T(SurfaceBuildingType.CityCenter, S(Kind.Seat, new Color(0.74f, 0.72f, 0.68f), Glass));
        T(SurfaceBuildingType.PlanetaryAdministration, S(Kind.Seat, White, new Color(0.45f, 0.55f, 0.75f)));
        T(SurfaceBuildingType.ColonyShipBase, S(Kind.Landing, Steel, White));
        T(SurfaceBuildingType.Farm, S(Kind.Farm, new Color(0.62f, 0.62f, 0.60f), new Color(0.55f, 0.18f, 0.14f)));
        T(SurfaceBuildingType.IrrigationHub, S(Kind.Tanks, Steel, new Color(0.35f, 0.55f, 0.75f)));
        T(SurfaceBuildingType.HydroPump, S(Kind.Tanks, Steel, new Color(0.35f, 0.55f, 0.75f)));
        T(SurfaceBuildingType.DesalinationPlant, S(Kind.Tanks, White, new Color(0.35f, 0.55f, 0.75f)));
        T(SurfaceBuildingType.SpawningReef, S(Kind.Domes, new Color(0.45f, 0.70f, 0.75f), new Color(0.3f, 0.5f, 0.6f)));
        T(SurfaceBuildingType.FissionReactor, S(Kind.CoolingPlant, Concrete, White));
        T(SurfaceBuildingType.SteamTurbine, S(Kind.CoolingPlant, Concrete, White));
        T(SurfaceBuildingType.CombustionPlant, S(Kind.StackPlant, Rust, new Color(0.7f, 0.25f, 0.2f)));
        T(SurfaceBuildingType.FusionReactor, S(Kind.Fusion, White, new Color(0.4f, 0.75f, 1f)));
        T(SurfaceBuildingType.GeothermalPlant, S(Kind.Geothermal, Steel, Rust));
        T(SurfaceBuildingType.HydroPlant, S(Kind.Hydro, Concrete, Steel));
        T(SurfaceBuildingType.TidalGenerator, S(Kind.Hydro, Concrete, new Color(0.3f, 0.5f, 0.6f)));
        T(SurfaceBuildingType.SolarArray, S(Kind.Solar, Solar, Steel));
        T(SurfaceBuildingType.WindFarm, S(Kind.Wind, White, White));
        T(SurfaceBuildingType.PowerNode, S(Kind.Pylon, Steel, Steel));
        T(SurfaceBuildingType.PowerDistribution, S(Kind.Substation, Steel, Dark));
        T(SurfaceBuildingType.Capacitor, S(Kind.Capacitor, new Color(0.40f, 0.50f, 0.62f), Steel));
        T(SurfaceBuildingType.Spaceport, S(Kind.Spaceport, new Color(0.66f, 0.66f, 0.64f), Glass));
        T(SurfaceBuildingType.Mine, S(Kind.Mine, Rust, Dark));
        T(SurfaceBuildingType.DeepCoreMine, S(Kind.Mine, Dark, Rust));
        T(SurfaceBuildingType.Factory, S(Kind.Industrial, new Color(0.55f, 0.55f, 0.52f), Rust));
        T(SurfaceBuildingType.OrbitalFoundry, S(Kind.Industrial, Steel, Dark));
        T(SurfaceBuildingType.MagmaForge, S(Kind.Industrial, Dark, new Color(0.9f, 0.4f, 0.1f)));
        T(SurfaceBuildingType.Refinery, S(Kind.Refinery, Steel, Rust));
        T(SurfaceBuildingType.SurfaceShipyard, S(Kind.Shipyard, Steel, new Color(0.85f, 0.7f, 0.2f)));
        T(SurfaceBuildingType.StorageDepot, S(Kind.Warehouse, new Color(0.58f, 0.52f, 0.42f), Steel));
        T(SurfaceBuildingType.StorageFacility, S(Kind.Warehouse, new Color(0.58f, 0.52f, 0.42f), Steel));
        T(SurfaceBuildingType.LogisticsHub, S(Kind.Warehouse, new Color(0.50f, 0.52f, 0.55f), new Color(0.85f, 0.6f, 0.2f)));
        T(SurfaceBuildingType.ResearchOutpost, S(Kind.Lab, White, Glass));
        T(SurfaceBuildingType.ResearchCenter, S(Kind.Lab, White, Glass));
        T(SurfaceBuildingType.CulturalInstitute, S(Kind.Lab, new Color(0.78f, 0.72f, 0.62f), new Color(0.6f, 0.35f, 0.3f)));
        T(SurfaceBuildingType.ProvingGrounds, S(Kind.Bunker, Concrete, Dark));
        T(SurfaceBuildingType.ParticleAccelerator, S(Kind.Lab, White, new Color(0.5f, 0.4f, 0.9f)));
        T(SurfaceBuildingType.DeepSpaceArray, S(Kind.Dish, White, Steel));
        T(SurfaceBuildingType.ResonanceSpire, S(Kind.Spire, new Color(0.35f, 0.18f, 0.12f), new Color(1f, 0.5f, 0.15f)));
        T(SurfaceBuildingType.DeepArchive, S(Kind.Domes, Dark, new Color(0.5f, 0.75f, 0.9f)));
        T(SurfaceBuildingType.CryoVault, S(Kind.Domes, new Color(0.75f, 0.85f, 0.92f), Steel));
        T(SurfaceBuildingType.MotherTree, S(Kind.GiantTree, new Color(0.32f, 0.24f, 0.16f), new Color(0.2f, 0.5f, 0.2f)));
        T(SurfaceBuildingType.SunGrove, S(Kind.Grove, new Color(0.32f, 0.24f, 0.16f), new Color(0.35f, 0.6f, 0.2f)));
        var road = S(Kind.Road, Asphalt, Asphalt); road.roadHalfWidth = 3f / 32f;
        T(SurfaceBuildingType.Road, road);
        var hw = S(Kind.Road, Asphalt, Asphalt); hw.roadHalfWidth = 6.5f / 32f;
        T(SurfaceBuildingType.Interstate, hw);
    }

    public static Style StyleOf(SurfaceBuildingType t)
    {
        if (table == null) BuildTable();
        if (table.TryGetValue(t, out var s)) return s;
        var info = SurfaceBuildingDatabase.Get(t);
        switch (info != null ? info.category : SurfaceBuildingCategory.Industry)
        {
            case SurfaceBuildingCategory.Civil: return S(Kind.Warehouse, Concrete, Steel);
            case SurfaceBuildingCategory.Electrical: return S(Kind.Substation, Steel, Dark);
            case SurfaceBuildingCategory.Agriculture: return S(Kind.Tanks, Steel, Steel);
            case SurfaceBuildingCategory.Science: return S(Kind.Lab, White, Glass);
            case SurfaceBuildingCategory.Military: return S(Kind.Bunker, Concrete, Dark);
            default: return S(Kind.Industrial, Concrete, Rust);
        }
    }

    static bool IsTown(Kind k) => k == Kind.Urban || k == Kind.Seat;

    // ============================================================================================
    // PLAN: which cell holds what (before heights, so paint, flattening and pits shape the ground)
    // ============================================================================================

    public sealed class Plot
    {
        public PlacedBuilding building;
        public SurfaceBuildingType type;
        public Style style;
        public BattlefieldCell cell;
        public int index;        // this cell's place in the footprint
        public bool anchor;      // the footprint cell nearest its middle: landmarks, silos, towers
        public int cells;        // how many of the footprint's cells are on the field
    }

    public sealed class Plan
    {
        public readonly Dictionary<int, Plot> plots = new Dictionary<int, Plot>();
        public readonly Dictionary<int, float> roadHalf = new Dictionary<int, float>();
        public readonly Dictionary<int, byte> roadLinks = new Dictionary<int, byte>();
        public int buildings;
    }

    static readonly Vector2[] LinkDir =
    {
        new Vector2(1, 0), new Vector2(0, 1), new Vector2(-1, 0), new Vector2(0, -1),
        new Vector2(1, 1), new Vector2(-1, 1), new Vector2(-1, -1), new Vector2(1, -1),
    };

    public static Plan MakePlan(BattlefieldData d)
    {
        var plan = new Plan();
        var list = d.body.placedBuildings;
        if (list == null) return plan;
        foreach (var p in list)
        {
            if (p == null) continue;
            var type = p.Type;
            var style = StyleOf(type);
            List<Vector2Int> fp;
            try { fp = SurfaceBuildingDatabase.Footprint(p); } catch { continue; }
            var inField = new List<BattlefieldCell>();
            foreach (var c in fp)
            {
                if (c.x < 0 || c.y < 0 || c.x >= d.gridW || c.y >= d.gridH) continue;
                var bc = d.CellAt(c);
                if (bc != null && bc.inRegion) inField.Add(bc);
            }
            if (inField.Count == 0) continue;
            plan.buildings++;
            if (style.kind == Kind.Road)
            {
                foreach (var bc in inField)
                {
                    int k = d.Key(bc.cell);
                    plan.roadHalf.TryGetValue(k, out float w);
                    plan.roadHalf[k] = Mathf.Max(w, style.roadHalfWidth);
                }
                continue;
            }
            Vector2 mid = Vector2.zero;
            foreach (var bc in inField) mid += bc.centre;
            mid /= inField.Count;
            int anchor = 0; float best = float.MaxValue;
            for (int i = 0; i < inField.Count; i++)
            {
                float dd = (inField[i].centre - mid).sqrMagnitude;
                if (dd < best) { best = dd; anchor = i; }
            }
            for (int i = 0; i < inField.Count; i++)
            {
                int k = d.Key(inField[i].cell);
                if (plan.plots.ContainsKey(k)) continue;
                plan.plots[k] = new Plot { building = p, type = type, style = style, cell = inField[i], index = i, anchor = i == anchor, cells = inField.Count };
            }
        }

        // Road links: each road cell joins its road (or town) neighbours, edge-midpoint to edge-midpoint;
        // diagonals only where no orthogonal step already joins them.
        foreach (var kv in plan.roadHalf)
        {
            int x = kv.Key % d.gridW, y = kv.Key / d.gridW;
            byte links = 0;
            bool[] orth = new bool[4];
            for (int k = 0; k < 4; k++)
            {
                if (!SphereGrid.Step(d.gridW, d.gridH, x, y, k, out int nx, out int ny)) continue;
                int nk = d.Key(nx, ny);
                if (plan.roadHalf.ContainsKey(nk) || (plan.plots.TryGetValue(nk, out var pl) && IsTown(pl.style.kind))) { links |= (byte)(1 << k); orth[k] = true; }
            }
            for (int k = 4; k < 8; k++)
            {
                var dv = LinkDir[k];
                int a = dv.x > 0 ? 0 : 2, b = dv.y > 0 ? 1 : 3;
                if (orth[a] || orth[b]) continue;
                if (!SphereGrid.Offset(d.gridW, d.gridH, x, y, (int)dv.x, (int)dv.y, out int nx, out int ny)) continue;
                if (plan.roadHalf.ContainsKey(d.Key(nx, ny))) links |= (byte)(1 << k);
            }
            plan.roadLinks[kv.Key] = links;
        }
        return plan;
    }

    static float SegDist(Vector2 p, Vector2 a, Vector2 b)
    {
        Vector2 ab = b - a;
        float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(1e-6f, ab.sqrMagnitude));
        return (a + ab * t - p).magnitude;
    }

    /// What the plan does to the ground at a point of cell `key` (unblended: built things have crisp
    /// edges): a paint colour (alpha = weight), tile flags, how much to flatten (0..1), and how deep to dig.
    public static void PaintAt(BattlefieldData d, Plan plan, int key, float fx, float fy, out Color paint, out byte flags, out float built, out float carve)
    {
        paint = default; flags = 0; built = 0f; carve = 0f;
        if (plan.roadHalf.TryGetValue(key, out float hw))
        {
            plan.roadLinks.TryGetValue(key, out byte links);
            var p = new Vector2(fx, fy); var c = new Vector2(0.5f, 0.5f);
            float dist = links == 0 ? (p - c).magnitude : float.MaxValue;
            for (int k = 0; k < 8; k++)
                if ((links & (1 << k)) != 0) dist = Mathf.Min(dist, SegDist(p, c, c + LinkDir[k] * 0.5f));
            built = Mathf.Clamp01(1.6f - dist / (hw * 2.5f));
            if (dist <= hw) { paint = Asphalt; flags = (byte)BattlefieldData.TileFlag.Road; }
            else if (dist <= hw + 0.04f) { paint = Color.Lerp(Asphalt, Dirt, 0.6f); paint.a = 0.6f; }
            return;
        }
        if (!plan.plots.TryGetValue(key, out var pl)) return;
        var st = pl.style;
        byte paved = (byte)BattlefieldData.TileFlag.Paved;
        switch (st.kind)
        {
            case Kind.Urban:
            {
                built = 1f;
                float e = 0.065f, m = 0.035f;
                bool street = st.streets && (fx < e || fx > 1f - e || fy < e || fy > 1f - e);
                if (st.blocks >= 2 && (Mathf.Abs(fx - 0.5f) < m || Mathf.Abs(fy - 0.5f) < m)) street = true;
                if (street) { paint = Asphalt; flags = (byte)BattlefieldData.TileFlag.Road; }
                else if (st.maxFloors >= 4) { paint = Pavement; flags = paved; }
                else { paint = Color.Lerp(Dirt, Pavement, 0.3f); paint.a = st.streets ? 0.45f : 0.25f; }
                return;
            }
            case Kind.Seat:
            {
                built = 1f;
                bool odd = ((Mathf.FloorToInt(fx * 8f) + Mathf.FloorToInt(fy * 8f)) & 1) == 1;
                paint = odd ? Plaza : Plaza * 0.92f; paint.a = 1f; flags = paved;
                float e = 0.05f;
                if (fx < e || fx > 1f - e || fy < e || fy > 1f - e) { paint = Asphalt; flags = (byte)BattlefieldData.TileFlag.Road; }
                return;
            }
            case Kind.Farm:
            {
                built = 0.85f;
                float rows = Mathf.Repeat(fy * 9f, 1f);
                var crop = CropColour(d, pl);
                paint = rows < 0.55f ? crop : Soil; paint.a = 0.95f;
                flags = (byte)BattlefieldData.TileFlag.Crops;
                return;
            }
            case Kind.Wind: case Kind.Pylon: case Kind.GiantTree: case Kind.Grove:
                built = 0.4f;
                return;
            case Kind.Solar:
                built = 1f; paint = new Color(0.55f, 0.53f, 0.50f, 0.7f); flags = paved;
                return;
            case Kind.Mine:
            {
                built = 0.8f;
                float r = (new Vector2(fx, fy) - new Vector2(0.5f, 0.5f)).magnitude;
                paint = Dirt; paint.a = Mathf.Clamp01(1.4f - r * 1.6f); flags = paved;
                if (pl.anchor)
                {
                    bool deep = pl.type == SurfaceBuildingType.DeepCoreMine;
                    float depth = deep ? 16f : 9f;
                    float t = Mathf.InverseLerp(0.36f, 0.12f, r);
                    carve = depth * t * t * (3f - 2f * t);
                }
                return;
            }
            case Kind.Spaceport:
                built = 1f; paint = Apron * 1.15f; paint.a = 1f; flags = paved;
                return;
            default:
            {
                built = 1f;
                bool inner = fx > 0.06f && fx < 0.94f && fy > 0.06f && fy < 0.94f;
                paint = inner ? Apron : Color.Lerp(Apron, Dirt, 0.5f); paint.a = inner ? 0.9f : 0.5f;
                flags = paved;
                return;
            }
        }
    }

    static Color CropColour(BattlefieldData d, Plot pl)
    {
        float c = pl.cell.celsius;
        uint h = (uint)(pl.building.x * 7919 + pl.building.y * 104729);
        var green = new Color(0.30f, 0.52f, 0.18f);
        var gold = new Color(0.72f, 0.62f, 0.28f);
        var dry = new Color(0.55f, 0.50f, 0.30f);
        if (c > 32f) return dry;
        return (h & 1) == 0 ? green : gold;
    }

    // ============================================================================================
    // GENERATE: boxes, cylinders and domes on the finished ground
    // ============================================================================================

    sealed class Gen
    {
        public BattlefieldData d;
        public BattlefieldInstancer inst;
        public BattlefieldCell c;
        public Plot pl;
        public System.Random rng;
        public float yaw;          // the cell's frame
        public float cellX, cellY; // the cell's size in metres along its own x / y
        public float damage;       // 0..1, 1 - health
        public int level;
        public int count;

        public float R() => (float)rng.NextDouble();
        public float R(float a, float b) => Mathf.Lerp(a, b, (float)rng.NextDouble());

        public Vector2 M(float fx, float fy) => d.CellPointMetres(c, fx, fy);

        /// Lowest ground under a rotated footprint (centre + corners), so nothing floats on a slope.
        public float GroundMin(Vector2 m, float w, float dpt, float yawDeg)
        {
            var q = Quaternion.Euler(0f, yawDeg, 0f);
            Vector3 ax = q * Vector3.right * (w * 0.5f), az = q * Vector3.forward * (dpt * 0.5f);
            float g = d.HeightAt(m.x, m.y);
            g = Mathf.Min(g, d.HeightAt(m.x + ax.x + az.x, m.y + ax.z + az.z));
            g = Mathf.Min(g, d.HeightAt(m.x + ax.x - az.x, m.y + ax.z - az.z));
            g = Mathf.Min(g, d.HeightAt(m.x - ax.x + az.x, m.y - ax.z + az.z));
            g = Mathf.Min(g, d.HeightAt(m.x - ax.x - az.x, m.y - ax.z - az.z));
            return g;
        }

        public void Mark(Vector2 m, float w, float dpt, float yawDeg, float top = 0f)
        {
            if (d.structureTop == null) d.structureTop = new float[d.tilesX * d.tilesX];
            float t = BattlefieldScale.TileMetres;
            float rad = 0.5f * Mathf.Sqrt(w * w + dpt * dpt);
            int x0 = Mathf.Max(0, Mathf.FloorToInt((m.x - rad) / t)), x1 = Mathf.Min(d.tilesX - 1, Mathf.FloorToInt((m.x + rad) / t));
            int z0 = Mathf.Max(0, Mathf.FloorToInt((m.y - rad) / t)), z1 = Mathf.Min(d.tilesX - 1, Mathf.FloorToInt((m.y + rad) / t));
            float yr = yawDeg * Mathf.Deg2Rad;
            Vector2 ax = new Vector2(Mathf.Cos(yr), -Mathf.Sin(yr)), az = new Vector2(Mathf.Sin(yr), Mathf.Cos(yr));
            for (int tz = z0; tz <= z1; tz++)
                for (int tx = x0; tx <= x1; tx++)
                {
                    Vector2 p = new Vector2((tx + 0.5f) * t, (tz + 0.5f) * t) - m;
                    if (Mathf.Abs(Vector2.Dot(p, ax)) <= w * 0.5f && Mathf.Abs(Vector2.Dot(p, az)) <= dpt * 0.5f)
                    {
                        d.tileFlags[tz * d.tilesX + tx] |= (byte)BattlefieldData.TileFlag.Structure;
                        if (top > d.structureTop[tz * d.tilesX + tx]) d.structureTop[tz * d.tilesX + tx] = top;
                    }
                }
        }

        /// A block at in-cell (fx, fy), w x dpt metres (along the cell's x / y), h tall. Damaged
        /// buildings lose some blocks to rubble. Returns the roof height (world y).
        public float Box(float fx, float fy, float w, float dpt, float h, Color col, float yawOff = 0f, bool solid = true, bool canRuin = true)
        {
            var m = M(fx, fy);
            float yw = yaw + yawOff;
            float g = GroundMin(m, w, dpt, yw);
            if (canRuin && damage > 0.01f && h > 2.5f && R() < damage * 1.2f)
            {
                // Rubble: a broken stump and fallen chunks. Still cover (§4).
                float stump = h * R(0.12f, 0.35f);
                inst.Box(d.World(m.x, g - 0.6f, m.y), new Vector3(w * 0.9f, stump + 0.6f, dpt * 0.9f), yw, Color.Lerp(col, Rubble, 0.7f), R(-6f, 6f), R(-6f, 6f));
                for (int i = 0; i < 3; i++)
                {
                    var off = Quaternion.Euler(0f, yw + R(0f, 360f), 0f) * new Vector3(R(0.3f, 0.7f) * w, 0f, 0f);
                    float s = R(1.2f, 3f);
                    inst.Box(d.World(m.x + off.x, d.HeightAt(m.x + off.x, m.y + off.z) - 0.4f, m.y + off.z), new Vector3(s, s * 0.6f, s * 1.3f), R(0f, 360f), Rubble, R(-25f, 25f), R(-25f, 25f));
                }
                if (solid) Mark(m, w, dpt, yw, g + stump);
                count++;
                return g + stump;
            }
            inst.Box(d.World(m.x, g - 0.6f, m.y), new Vector3(w, h + 0.6f, dpt), yw, col);
            if (solid) Mark(m, w, dpt, yw, g + h);
            count++;
            return g + h;
        }

        public float Cyl(float fx, float fy, float dia, float h, Color col, bool solid = true, bool emissive = false)
        {
            var m = M(fx, fy);
            float g = GroundMin(m, dia, dia, 0f);
            inst.Cylinder(d.World(m.x, g - 0.5f, m.y), dia, h + 0.5f, col, emissive);
            if (solid) Mark(m, dia * 0.8f, dia * 0.8f, 0f, g + h);
            count++;
            return g + h;
        }

        public void Dome(float fx, float fy, float dia, float hgt, Color col, bool emissive = false)
        {
            var m = M(fx, fy);
            float g = GroundMin(m, dia * 0.7f, dia * 0.7f, 0f);
            inst.Sphere(d.World(m.x, g, m.y), new Vector3(dia, hgt * 2f, dia), col, emissive);
            Mark(m, dia * 0.75f, dia * 0.75f, 0f);
            count++;
        }

        public Vector3 W(float fx, float fy, float y) { var m = M(fx, fy); return d.World(m.x, y, m.y); }
        public float Ground(float fx, float fy) { var m = M(fx, fy); return d.HeightAt(m.x, m.y); }
    }

    static readonly Color[] Facades =
    {
        new Color(0.62f, 0.60f, 0.57f), new Color(0.72f, 0.66f, 0.55f), new Color(0.30f, 0.38f, 0.46f),
        new Color(0.55f, 0.34f, 0.27f), new Color(0.80f, 0.80f, 0.78f), new Color(0.48f, 0.50f, 0.52f),
    };

    /// Build every planned structure. Returns the number of parts placed.
    public static int Generate(BattlefieldData d, Plan plan, BattlefieldInstancer inst)
    {
        var g = new Gen { d = d, inst = inst };
        foreach (var kv in plan.plots)
        {
            var pl = kv.Value;
            g.c = pl.cell; g.pl = pl;
            g.rng = new System.Random(kv.Key * 7919 + (int)pl.type * 104729 + 17);
            g.yaw = BattlefieldData.CellYaw(pl.cell);
            g.cellX = pl.cell.axisX.magnitude * BattlefieldScale.CellMetres;
            g.cellY = pl.cell.axisY.magnitude * BattlefieldScale.CellMetres;
            g.damage = 1f - Mathf.Clamp01(pl.building.health);
            g.level = Mathf.Clamp(pl.building.level, 1, PlacedBuilding.MaxLevel);
            try { if (UseModelLibrary) PlaceModel(g, pl); else Build(g, pl); }
            catch (System.Exception e) { Debug.LogWarning($"[Battlefield] structure {pl.type} at {pl.cell.cell}: {e.Message}"); }
        }
        BuildingModels.LogBuildReport("battlefield " + d.body.name);
        return g.count;
    }

    /// One library model on this plot's cell.
    static void PlaceModel(Gen g, Plot pl)
    {
        var role = BuildingModels.RoleFor(pl.anchor, pl.index, pl.cells);
        var cell = pl.cell.cell;
        int variant = BuildingModels.VariantOf(cell.x, cell.y, (int)pl.type);
        if (pl.type == SurfaceBuildingType.Farm)
        {
            // keep the crop colour of the painted rows (CropColour: green on even hashes, gold on odd)
            uint h = (uint)(pl.building.x * 7919 + pl.building.y * 104729);
            variant = (variant & ~1) | (int)(h & 1);
        }
        int ruin = BuildingModels.RuinOf(pl.building.health);
        var model = BuildingModels.Get(pl.type, g.level, variant, role, false, ruin);
        if (model == null || model.mesh == null) return;

        // Urban cells turn by variant too (their street grid is symmetric), so blocks never line up.
        float rot = ((pl.building.rotation % 4 + 4) % 4) * 90f;
        var k = pl.style.kind;
        if (k == Kind.Urban) rot += (variant >> 1) * 90f;

        // Ground: the lowest of the middle and four inner corners (a mine's anchor skips its own pit).
        bool pit = k == Kind.Mine && pl.anchor;
        float gr = float.MaxValue;
        if (!pit) gr = g.Ground(0.5f, 0.5f);
        gr = Mathf.Min(gr, g.Ground(0.12f, 0.12f)); gr = Mathf.Min(gr, g.Ground(0.88f, 0.12f));
        gr = Mathf.Min(gr, g.Ground(0.12f, 0.88f)); gr = Mathf.Min(gr, g.Ground(0.88f, 0.88f));

        float sx = g.cellX / BuildingModels.CellMetres, sz = g.cellY / BuildingModels.CellMetres;
        var mid = g.M(0.5f, 0.5f);
        var mtx = Matrix4x4.TRS(g.d.World(mid.x, gr, mid.y), Quaternion.Euler(0f, g.yaw, 0f), Vector3.one)
                * Matrix4x4.Scale(new Vector3(sx, 1f, sz))
                * Matrix4x4.Rotate(Quaternion.Euler(0f, rot, 0f));
        var owner = g.d.body.owner;
        var tint = owner != null ? owner.color : Color.white;
        tint.a = owner != null ? 0.85f : 0f;
        g.inst.AddModel(model.mesh, BuildingModels.Material, mtx, tint);
        g.count += model.parts;

        // Cover and blocking: the model's ground-standing solid parts mark their tiles.
        var rq = Quaternion.Euler(0f, rot, 0f);
        foreach (var so in model.solids)
        {
            var r = rq * new Vector3(so.centre.x, 0f, so.centre.y);
            var m = g.M(0.5f + r.x / BuildingModels.CellMetres, 0.5f + r.z / BuildingModels.CellMetres);
            g.Mark(m, so.w * sx, so.d * sz, g.yaw + rot + so.yaw);
        }
    }

    static void Build(Gen g, Plot pl)
    {
        var st = pl.style;
        float X = g.cellX, Y = g.cellY;
        switch (st.kind)
        {
            case Kind.Urban: Urban(g, st); break;
            case Kind.Seat: Seat(g, pl, st); break;
            case Kind.Farm:
            {
                var crop = CropColour(g.d, pl);
                for (int r = 0; r < 9; r++)
                {
                    float fy = (r + 0.28f) / 9f;
                    g.Box(0.5f, fy, X * 0.9f, 1.6f, g.R(0.5f, 1.1f), crop * 0.85f, 0f, false, false);
                }
                if (pl.anchor)
                {
                    float top = g.Cyl(0.78f, 0.78f, 5.5f, 13f, new Color(0.75f, 0.75f, 0.72f));
                    g.inst.Sphere(g.W(0.78f, 0.78f, top), new Vector3(5.5f, 4f, 5.5f), new Color(0.6f, 0.6f, 0.62f));
                    g.Cyl(0.9f, 0.72f, 4f, 10f, new Color(0.75f, 0.75f, 0.72f));
                    float roof = g.Box(0.62f, 0.86f, 11f, 7f, 5f, st.accent);
                    g.inst.Box(g.W(0.62f, 0.86f, roof - 0.2f), new Vector3(11.2f, 3.6f, 3.6f), g.yaw, Roof, 0f, 0f);
                }
                break;
            }
            case Kind.Tanks:
                for (int i = 0; i < 3; i++) g.Cyl(0.25f + i * 0.25f, 0.62f, 7f, g.R(5f, 8f), st.main);
                g.Box(0.5f, 0.25f, 14f, 8f, 5f, st.accent);
                break;
            case Kind.CoolingPlant:
                if (pl.anchor)
                {
                    g.Box(0.32f, 0.4f, 16f, 12f, 14f, st.main);
                    g.Box(0.32f, 0.4f, 7f, 7f, 20f, Concrete * 0.9f, 0f, true, false);
                    if (pl.cells == 1) g.Cyl(0.74f, 0.7f, 12f, 22f, st.accent);   // a one-cell plant still gets its tower
                    else g.Cyl(0.8f, 0.82f, 2.5f, 30f, White);
                }
                else if ((pl.index & 1) == 1)
                {
                    float top = g.Cyl(0.5f, 0.5f, 18f, 30f, st.accent);
                    g.inst.Cylinder(g.W(0.5f, 0.5f, top - 0.5f), 14f, 1.2f, Dark * 0.7f);
                }
                else Switchyard(g);
                break;
            case Kind.StackPlant:
                if (pl.anchor)
                {
                    g.Box(0.4f, 0.45f, 20f, 14f, 12f, st.main);
                    g.Cyl(0.8f, 0.25f, 3f, 42f, st.accent);
                    g.Cyl(0.8f, 0.7f, 3f, 36f, st.accent);
                }
                else { g.Box(0.5f, 0.5f, 16f, 10f, 8f, st.main * 0.9f); g.Cyl(0.2f, 0.8f, 8f, 9f, Dark); }
                break;
            case Kind.Fusion:
                if (pl.anchor) { g.Dome(0.5f, 0.5f, 24f, 14f, st.main); g.Cyl(0.5f, 0.5f, 6f, 18f, st.accent, true, true); }
                else { g.Box(0.5f, 0.5f, 20f, 12f, 9f, Concrete); g.Cyl(0.85f, 0.85f, 3f, 12f, Steel); }
                break;
            case Kind.Geothermal:
                g.Box(0.35f, 0.4f, 14f, 10f, 8f, st.main);
                for (int i = 0; i < 2; i++) g.Cyl(0.75f, 0.3f + i * 0.4f, 2.4f, 12f, White);
                g.Box(0.6f, 0.75f, 24f, 1.2f, 2.4f, st.accent, 0f, false, false);
                g.Box(0.75f, 0.5f, 1.2f, 22f, 2.4f, st.accent, 0f, false, false);
                break;
            case Kind.Hydro:
                g.Box(0.5f, 0.5f, X * 0.95f, 6f, 12f, st.main);
                g.Box(0.5f, 0.3f, 14f, 8f, 8f, st.accent);
                break;
            case Kind.Solar:
            {
                for (int r = 0; r < 6; r++)
                {
                    var m = g.M(0.5f, (r + 0.5f) / 6f);
                    float gr = g.d.HeightAt(m.x, m.y);
                    g.inst.Box(g.d.World(m.x, gr + 0.9f, m.y), new Vector3(X * 0.86f, 0.15f, 3.2f), g.yaw, st.main, -25f, 0f);
                    g.Mark(m, X * 0.86f, 3f, g.yaw);
                    g.count++;
                }
                break;
            }
            case Kind.Wind:
            {
                float top = g.Cyl(0.5f, 0.5f, 1.8f, 42f, st.main);
                var hub = g.W(0.5f, 0.5f, top + 1f);
                var yq = Quaternion.Euler(0f, g.yaw + 35f, 0f);
                g.inst.BoxAt(hub + yq * new Vector3(0f, 0f, -1.5f), yq, new Vector3(2f, 2.2f, 5.5f), st.main);
                for (int b = 0; b < 3; b++)
                {
                    var bq = yq * Quaternion.Euler(0f, 0f, b * 120f + g.R(0f, 120f));
                    g.inst.BoxAt(hub + yq * new Vector3(0f, 0f, 1.4f) + bq * new Vector3(0f, 9f, 0f), bq, new Vector3(0.9f, 18f, 0.3f), st.main);
                }
                g.Box(0.2f, 0.2f, 4f, 3f, 3f, Steel);
                break;
            }
            case Kind.Pylon: Pylon(g, 0.5f, 0.5f); break;
            case Kind.Substation: Switchyard(g); break;
            case Kind.Capacitor:
                for (int i = 0; i < 3; i++) g.Cyl(0.25f + i * 0.25f, 0.5f, 5f, 6f, st.main);
                g.Box(0.5f, 0.15f, 12f, 4f, 3f, Steel);
                break;
            case Kind.Spaceport:
            {
                var m = g.M(0.5f, 0.5f);
                float gr = g.d.HeightAt(m.x, m.y);
                g.inst.Cylinder(g.d.World(m.x, gr - 0.3f, m.y), Mathf.Min(X, Y) * 0.72f, 0.7f, new Color(0.70f, 0.70f, 0.68f));
                g.inst.Cylinder(g.d.World(m.x, gr - 0.3f, m.y), Mathf.Min(X, Y) * 0.36f, 0.75f, new Color(0.85f, 0.7f, 0.25f));
                g.count += 2;
                if (pl.anchor)
                {
                    float top = g.Box(0.88f, 0.88f, 6f, 6f, 28f, Concrete);
                    g.inst.Cylinder(g.W(0.88f, 0.88f, top), 10f, 4f, st.accent);
                    g.Box(0.12f, 0.85f, 14f, 8f, 9f, Steel);
                }
                break;
            }
            case Kind.Mine:
                if (pl.anchor)
                {
                    float rim = g.Ground(0.86f, 0.5f);
                    var bq = Quaternion.Euler(0f, g.yaw, 0f);
                    var basePt = g.W(0.86f, 0.5f, rim);
                    float h = pl.type == SurfaceBuildingType.DeepCoreMine ? 26f : 18f;
                    g.inst.BoxAt(basePt + bq * new Vector3(-2.5f, h * 0.5f, 0f), bq * Quaternion.Euler(0f, 0f, -8f), new Vector3(0.8f, h, 0.8f), st.accent);
                    g.inst.BoxAt(basePt + bq * new Vector3(2.5f, h * 0.5f, 0f), bq * Quaternion.Euler(0f, 0f, 8f), new Vector3(0.8f, h, 0.8f), st.accent);
                    g.inst.BoxAt(basePt + bq * new Vector3(0f, h, 0f), bq, new Vector3(4f, 1.6f, 3f), st.main);
                    g.inst.CylinderAt(basePt + bq * new Vector3(0f, h + 1.8f, 0f), bq * Quaternion.Euler(90f, 0f, 0f), 3.2f, 0.6f, Dark);
                    g.count += 4;
                    g.Box(0.88f, 0.15f, 9f, 6f, 4.5f, st.main);
                }
                else
                {
                    var m = g.M(0.5f, 0.5f);
                    g.inst.Sphere(g.d.World(m.x, g.d.HeightAt(m.x, m.y), m.y), new Vector3(X * 0.6f, 7f, Y * 0.5f), Dirt * 1.1f, false, g.yaw);
                    g.count++;
                    g.Box(0.15f, 0.15f, 7f, 5f, 4f, st.main);
                }
                break;
            case Kind.Industrial:
                g.Box(0.42f, 0.45f, 20f, 15f, g.R(8f, 12f), st.main);
                g.Box(0.78f, 0.78f, 10f, 8f, 6f, st.main * 0.9f);
                g.Cyl(0.82f, 0.2f, 2.2f, g.R(18f, 26f), st.accent, true, st.accent.r > 0.85f);
                break;
            case Kind.Refinery:
                for (int i = 0; i < 3; i++) g.Cyl(0.22f + i * 0.2f, 0.25f, 3f, g.R(18f, 26f), st.main);
                for (int i = 0; i < 2; i++) g.Cyl(0.3f + i * 0.35f, 0.72f, 9f, 7f, Color.Lerp(st.main, White, 0.4f));
                g.Box(0.5f, 0.5f, X * 0.8f, 1f, 2f, st.accent, 0f, false, false);
                break;
            case Kind.Warehouse:
                g.Box(0.5f, 0.3f, X * 0.78f, 9f, 7f, st.main);
                g.Box(0.5f, 0.72f, X * 0.78f, 9f, 7f, st.main * 0.92f);
                g.Box(0.12f, 0.5f, 3f, 3f, 2.5f, st.accent);
                break;
            case Kind.Lab:
            {
                float roof = g.Box(0.42f, 0.45f, 16f, 12f, 8f + g.level * 2f, st.main);
                g.inst.Sphere(g.W(0.42f, 0.45f, roof), new Vector3(9f, 7f, 9f), st.accent);
                g.Box(0.82f, 0.8f, 1f, 1f, 16f, Steel);
                g.Box(0.75f, 0.25f, 10f, 8f, 5f, st.main * 0.9f);
                break;
            }
            case Kind.Dish:
            {
                float top = g.Cyl(0.5f, 0.5f, 3f, 10f, st.accent);
                g.inst.Sphere(g.W(0.5f, 0.5f, top + 5f), new Vector3(20f, 3f, 20f), st.main, false, g.yaw);
                g.count++;
                break;
            }
            case Kind.Spire:
            {
                var m = g.M(0.5f, 0.5f);
                float gr = g.d.HeightAt(m.x, m.y);
                g.inst.Cone(g.d.World(m.x, gr - 1f, m.y), 12f, 55f, st.main);
                g.inst.Cone(g.d.World(m.x, gr + 30f, m.y), 3f, 30f, st.accent, true);
                g.Mark(m, 9f, 9f, 0f);
                g.count += 2;
                break;
            }
            case Kind.Bunker:
                g.Box(0.5f, 0.5f, 16f, 12f, 3.5f, st.main);
                g.Box(0.5f, 0.5f, 17f, 2f, 0.8f, st.accent, 0f, false, false);
                g.Box(0.2f, 0.8f, 6f, 6f, 2.5f, st.main);
                break;
            case Kind.Shipyard:
                g.Box(0.2f, 0.5f, 3f, Y * 0.8f, 30f, st.main);
                g.Box(0.8f, 0.5f, 3f, Y * 0.8f, 30f, st.main);
                g.inst.Box(g.W(0.5f, 0.5f, g.Ground(0.5f, 0.5f) + 30f), new Vector3(X * 0.7f, 2f, 3f), g.yaw, st.accent);
                g.inst.Capsule(g.W(0.5f, 0.5f, g.Ground(0.5f, 0.5f) + 8f), Quaternion.Euler(90f, g.yaw + 90f, 0f), 9f, Y * 0.7f, Steel);
                g.count += 2;
                break;
            case Kind.Landing:
                if (pl.anchor)
                {
                    g.inst.Capsule(g.W(0.5f, 0.5f, g.Ground(0.5f, 0.5f) + 5f), Quaternion.Euler(90f, g.yaw + 30f, 0f), 10f, X * 0.8f, st.main);
                    g.Mark(g.M(0.5f, 0.5f), X * 0.7f, 10f, g.yaw + 30f);
                    g.count++;
                }
                else { g.Dome(0.3f, 0.3f, 10f, 5f, st.accent); g.Dome(0.7f, 0.65f, 8f, 4f, st.accent); }
                break;
            case Kind.GiantTree:
            {
                float top = g.Cyl(0.5f, 0.5f, 7f, 38f, st.main);
                g.inst.Sphere(g.W(0.5f, 0.5f, top), new Vector3(X * 1.1f, 20f, Y * 1.1f), st.accent);
                g.count++;
                break;
            }
            case Kind.Grove:
                for (int i = 0; i < 6; i++)
                {
                    var m = g.M(g.R(0.15f, 0.85f), g.R(0.15f, 0.85f));
                    BattlefieldProps.Emit(g.inst, BattlefieldProps.Kind.BroadTree, g.d.World(m.x, m.y), g.R(1.2f, 1.6f), g.R(0f, 360f), g.R(), 0f);
                }
                g.count += 6;
                break;
            case Kind.Domes:
                g.Dome(0.32f, 0.35f, 13f, 7f, st.main);
                g.Dome(0.72f, 0.62f, 10f, 5.5f, st.main);
                g.Box(0.52f, 0.48f, 8f, 3f, 3f, st.accent);
                break;
        }
    }

    static void Switchyard(Gen g)
    {
        for (int i = 0; i < 3; i++) g.Box(0.25f + i * 0.25f, 0.35f, 4f, 3f, 4f, Dark);
        Pylon(g, 0.2f, 0.78f);
        Pylon(g, 0.8f, 0.78f);
    }

    static void Pylon(Gen g, float fx, float fy)
    {
        float top = g.Box(fx, fy, 1.4f, 1.4f, 22f, Steel);
        g.inst.Box(g.W(fx, fy, top - 3f), new Vector3(11f, 0.5f, 0.6f), g.yaw, Steel);
        g.inst.Box(g.W(fx, fy, top - 7f), new Vector3(8f, 0.5f, 0.6f), g.yaw, Steel);
        g.count += 2;
    }

    static void Urban(Gen g, Style st)
    {
        float e = st.streets ? 0.065f : 0.04f, m = st.blocks >= 2 ? 0.035f : 0f;
        int blocks = Mathf.Max(1, st.blocks);
        float blockSpan = (1f - 2f * e - (blocks - 1) * 2f * m) / blocks;
        int lots = Mathf.Max(1, st.lots);
        float lotSpan = blockSpan / lots;
        int bonus = (g.level - 1) * Mathf.Max(1, st.maxFloors / 4);
        for (int bx = 0; bx < blocks; bx++)
            for (int by = 0; by < blocks; by++)
            {
                float x0 = e + bx * (blockSpan + 2f * m), y0 = e + by * (blockSpan + 2f * m);
                for (int lx = 0; lx < lots; lx++)
                    for (int ly = 0; ly < lots; ly++)
                    {
                        float fx = x0 + (lx + 0.5f) * lotSpan, fy = y0 + (ly + 0.5f) * lotSpan;
                        if (g.R() > st.density)
                        {
                            // A little park in the gap.
                            var pm = g.M(fx, fy);
                            BattlefieldProps.Emit(g.inst, BattlefieldProps.Kind.BroadTree, g.d.World(pm.x, pm.y), g.R(0.6f, 0.9f), g.R(0f, 360f), g.R(), 0f);
                            continue;
                        }
                        float w = lotSpan * g.cellX * g.R(0.66f, 0.9f), dpt = lotSpan * g.cellY * g.R(0.66f, 0.9f);
                        int floors = Mathf.RoundToInt(g.R(st.minFloors, st.maxFloors + 0.99f)) + bonus;
                        // Taller toward the middle of a dense block.
                        if (st.maxFloors >= 8 && lx > 0 && ly > 0) floors += 2;
                        float h = floors * 3.2f;
                        var col = Facades[g.rng.Next(Facades.Length)];
                        float roof = g.Box(fx, fy, w, dpt, h, col);
                        if (roof < g.Ground(fx, fy) + h * 0.9f) continue;   // rubbled
                        if (st.maxFloors <= 4)
                        {
                            // A gable roof: a box turned 45° on its long axis, half sunk into the walls.
                            float span = Mathf.Min(w, dpt) * 0.71f;
                            bool alongX = w >= dpt;
                            g.inst.BoxAt(g.W(fx, fy, roof), Quaternion.Euler(0f, g.yaw, 0f) * Quaternion.Euler(alongX ? 45f : 0f, 0f, alongX ? 0f : 45f),
                                         alongX ? new Vector3(w * 1.02f, span, span) : new Vector3(span, span, dpt * 1.02f), st.accent);
                        }
                        else if (g.R() < 0.4f)
                            g.inst.Box(g.W(fx, fy, roof), new Vector3(w * 0.4f, 2.5f, dpt * 0.4f), g.yaw, Dark);
                    }
            }
    }

    static void Seat(Gen g, Plot pl, Style st)
    {
        if (!pl.anchor)
        {
            // Civic blocks along two edges, a fountain in the square.
            g.Box(0.5f, 0.15f, g.cellX * 0.7f, 6f, g.R(9f, 15f), Color.Lerp(st.main, Concrete, 0.4f));
            g.Box(0.15f, 0.58f, 6f, g.cellY * 0.5f, g.R(9f, 12f), Color.Lerp(st.main, Concrete, 0.5f));
            g.Cyl(0.6f, 0.6f, 5f, 0.8f, new Color(0.35f, 0.5f, 0.65f), false);
            return;
        }
        int lv = g.level;
        switch (pl.type)
        {
            case SurfaceBuildingType.PlanetaryAdministration:
            {
                float roof = g.Box(0.5f, 0.5f, 24f, 16f, 12f, st.main);
                g.inst.Sphere(g.W(0.5f, 0.5f, roof), new Vector3(16f, 12f, 16f), st.accent);
                break;
            }
            case SurfaceBuildingType.CityCenter:
            {
                float roof = g.Box(0.5f, 0.5f, 14f, 14f, 8f, st.main);
                float top = g.Box(0.5f, 0.5f, 8f, 8f, 20f + lv * 6f, st.accent, 0f, true, true);
                if (top > roof + 4f) g.inst.Cone(g.W(0.5f, 0.5f, top), 6f, 10f, st.main);
                break;
            }
            default:   // the Planet Capitol: the landmark
            {
                float roof = g.Box(0.5f, 0.5f, 20f, 20f, 10f, st.main);
                float top = g.Box(0.5f, 0.5f, 10f, 10f, 34f + lv * 8f, st.main, 0f, true, true);
                if (top > roof + 4f)
                {
                    g.inst.Sphere(g.W(0.5f, 0.5f, top), new Vector3(11f, 10f, 11f), st.accent);
                    g.inst.Cylinder(g.W(0.5f, 0.5f, top + 4f), 0.6f, 9f, st.accent);
                }
                for (int i = 0; i < 4; i++)
                {
                    float a = (i + 0.5f) * Mathf.PI * 0.5f;
                    g.Cyl(0.5f + Mathf.Cos(a) * 0.38f, 0.5f + Mathf.Sin(a) * 0.38f, 1.6f, 12f, White);
                }
                break;
            }
        }
    }
}
