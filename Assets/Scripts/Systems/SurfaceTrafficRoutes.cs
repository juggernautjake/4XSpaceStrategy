using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// SURFACE TRAFFIC ROUTES — why every little craft on a world is going where it is going (2026-12-10)
//
// The planner half of the surface traffic (the drawing is Visual/SurfaceTraffic.cs). It reads what
// actually stands on a world and turns it into LANES: a source building, a destination, a purpose, the
// craft that flies or drives it, and how much of the world's traffic it carries. Nothing is invented:
//
//   ORE       Mine / Deep Core Mine  → the nearest Refinery (its support building) within 10 tiles, else
//             the nearest storage point (MaterialDelivery.IsStoragePoint). Volume = SurfaceOutput.Metal.
//   METAL     Refinery → the nearest Factory, else storage. Magma Forge → storage.
//   GOODS     Factory → the nearest Spaceport / Shipyard / Orbital Foundry, else storage. Volume = its
//             Industry points (Industry.PointsOf). While the world builds, factories ALSO send prefab
//             parts to each construction site (see the convoys).
//   FOOD      Farmland → the nearest housing / city. Volume = tiles x output multiplier.
//   WATER     Desalination Plant / Hydro Pump → the nearest housing / city. Volume = SurfaceOutput.Water.
//   FUEL      Combustion Plant ← the nearest Mine (else storage); Fission / Fusion ← storage (fuel cells).
//   DATA      every research building → the nearest Research Center, else the seat. Volume = research.
//   COMMUTE   each housing block / grown city ↔ its two nearest workplaces, scaled by its share of the
//             world's population.
//   CIVIC     the seat ↔ every City Center, Town, City, Settlement and the Planetary Administration.
//   ORBITAL   Spaceport (and Shipyard / Orbital Foundry; the seat when there is no port) ↔ orbit. Busier
//             with population, trade routes (TradeRoutes.CountFor) and orbital building sites over this
//             world (OrbitalStructures.Sites).
//   SERVICE   repair crews from the nearest storage point to every building whose condition is below 97%
//             (quake damage — EarthquakeManager lowers PlacedBuilding.health).
//   CONSTRUCTION  one convoy per SurfaceBuildQueue job, from the storage point MaterialDelivery hauls from
//             (Chebyshev-nearest), timed to arrive when the job's haul is done (deliveryLeft).
//
// GROUND craft follow ROADS when both ends sit within 2.6 tiles of the same road network (BFS over the Road
// cells), and otherwise drive straight; a ground route that would cross water is flown instead (Aquarii
// and Cryithn skim over it). Air lanes are gentle curves.
//
// DENSITY — how many craft are in the air at once:
//     D = 1.4·√population + 1.1·√(goods per day) + 0.45·structures + 0.05·road tiles
//   structures = Σ max(1, tiles/4) over every non-road building. 0 when nothing stands. A fresh colony
//   (pop 3, four buildings) gets ~6; a starting homeworld (pop 10, ~8 structures) ~11; a developed capital
//   (pop 300, 22 structures, 70 road tiles) ~43; a sprawling one (60 structures, 200 road tiles) ~70. The renderer caps it by the "Surface traffic" setting. Each lane carries a share of
//   D proportional to its weight (Little's law: spawn rate = share / trip time).
//
// A CUBE-SPHERE WORLD (2026-12-18, docs/cube-sphere-plan.md): paths are still grid points (cell units),
// but on the atlas as it is — nothing is unwrapped — and distances are measured along the ball. Road routes
// and flood fills step with SphereGrid.Step, so they cross face seams; a straight drive or an air lane that
// leaves its face is sampled along the great circle (at most every couple of tiles), so wherever two
// consecutive points sit on different faces they are close neighbours on the ball. The renderer should
// interpolate such a pair in direction space (SphereGrid.PointDir of each), not across the atlas.
//
// REBUILT only when the world's buildings, jobs or roads change (Signature, a no-alloc hash, checked
// twice a second, plus SurfaceBuildQueue.OnChanged), never per frame. Nothing here is saved.
// ============================================================================================
public enum TripKind : byte { Ore, Metal, Goods, Food, Water, Fuel, Data, Commute, Civic, Orbital, Service, Construction }

/// Index into SurfaceTrafficArt's cells: race*4 + craft.
public enum TrafficCraft : byte { Hauler = 0, Lifter = 1, Shuttle = 2, Crawler = 3 }

public sealed class TrafficNode
{
    public PlacedBuilding p;
    public SurfaceBuildingType type;
    public string name;
    public Vector2 centre, min, max;      // grid units (cell centre = x + 0.5)
    public int tiles;
}

public sealed class TrafficLane
{
    public TripKind kind;
    public int from, to;                  // node indices; to = -1 is orbit
    public TrafficCraft craft;
    public bool ground, onRoad;
    public float weight;                  // its share of the world's traffic
    public float goodsPerDay;
    public int pathStart, pathCount;      // into TrafficPlan.path
    public float length;
    public string label, labelBack, cargoName;   // labelBack: the same trip the other way (commuters, arrivals)
    public Color cargo;
    public bool roundTrip;
    public Vector2 padMin, padMax;        // orbit lanes: where on the port's footprint a shuttle may set down
    // Owned by the renderer.
    public float acc;
}

public sealed class TrafficPlan
{
    public CelestialBody body;
    public int race, W, H, population, structures, roadTiles;
    public float goods, density;
    public readonly List<TrafficNode> nodes = new List<TrafficNode>();
    public readonly List<TrafficLane> lanes = new List<TrafficLane>();
    public readonly List<int> storage = new List<int>();   // node indices of storage points
    public float totalWeight;
    public Vector2[] path = new Vector2[512];
    public int pathUsed;
    public bool[] road;                    // W*H
    public int[] roadComp;                 // W*H, -1 off road
    public bool cube;                      // a cube-sphere grid (see the header)

    public bool IsRoad(int x, int y)
    {
        if (road == null || y < 0 || y >= H) return false;
        if (cube) { if (x < 0 || x >= W) return false; }
        else x = ((x % W) + W) % W;
        return road[y * W + x];
    }
}

public static class SurfaceTrafficRoutes
{
    public const int MaxLanes = 120;
    public const int MaxPathPoints = 48;   // per lane/vehicle (longer road routes are thinned)

    // ---- Craft by race ---------------------------------------------------------------------------
    // Which craft are ground-bound, which skim, and how high each kind flies (in "altitude units" — the
    // renderer turns one unit into a 0.45-tile shadow offset and +30% size).
    public static bool GroundBound(int race, TrafficCraft c)
    {
        if (c == TrafficCraft.Lifter || c == TrafficCraft.Shuttle) return false;
        if (race == 4 && c == TrafficCraft.Hauler) return false;   // Sylvan seed-pods drift
        return true;
    }

    /// Ground craft that hover over water (Aquarii skimmers, Cryithn sledges).
    public static bool Skims(int race, TrafficCraft c) => GroundBound(race, c) && (race == 1 || (race == 3 && c == TrafficCraft.Hauler));

    public static float CruiseAlt(int race, TrafficCraft c)
    {
        switch (c)
        {
            case TrafficCraft.Hauler: return race == 4 ? 0.3f : Skims(race, c) ? 0.07f : 0f;
            case TrafficCraft.Crawler: return Skims(race, c) ? 0.07f : 0f;
            case TrafficCraft.Lifter: return race == 3 ? 0.75f : 0.6f;
            default: return race == 4 ? 0.85f : 1.0f;
        }
    }

    /// Tiles per traffic-second.
    public static float Speed(int race, TrafficCraft c, bool onRoad)
    {
        float s;
        switch (c)
        {
            case TrafficCraft.Hauler: s = race == 4 ? 1.2f : 1.35f; break;
            case TrafficCraft.Crawler: s = 1.1f; break;
            case TrafficCraft.Lifter: s = 2.0f; break;
            default: s = 2.7f; break;
        }
        if (race == 2 && GroundBound(race, c)) s *= 0.8f;           // Pyrothian armour is heavy
        if (race == 1 && Skims(race, c)) s *= 1.3f;                 // skimmers are quick
        if (onRoad) s *= 1.5f;
        return s;
    }

    // ---- What a building is ----------------------------------------------------------------------
    static bool IsHousing(SurfaceBuildingType t) => ColonyFacilities.IsHousing(t);
    static bool IsResearch(SurfaceBuildingType t)
        => t == SurfaceBuildingType.ResearchOutpost || t == SurfaceBuildingType.ResearchCenter
        || t == SurfaceBuildingType.ParticleAccelerator || t == SurfaceBuildingType.ProvingGrounds
        || t == SurfaceBuildingType.CulturalInstitute || t == SurfaceBuildingType.DeepSpaceArray
        || t == SurfaceBuildingType.DeepArchive || t == SurfaceBuildingType.ResonanceSpire;
    static bool IsPort(SurfaceBuildingType t)
        => t == SurfaceBuildingType.Spaceport || t == SurfaceBuildingType.SurfaceShipyard || t == SurfaceBuildingType.OrbitalFoundry;
    static bool IsWorkplace(SurfaceBuildingInfo info)
    {
        if (info == null) return false;
        var t = info.type;
        if (CityFreight.IsRoad(t) || t == SurfaceBuildingType.PowerNode || t == SurfaceBuildingType.Capacitor) return false;
        if (IsHousing(t) && !CapitalRange.IsSeat(t)) return false;
        return info.category == SurfaceBuildingCategory.Industry || info.category == SurfaceBuildingCategory.Science
            || info.category == SurfaceBuildingCategory.Military || IsPort(t) || CapitalRange.IsSeat(t)
            || t == SurfaceBuildingType.PlanetaryAdministration || t == SurfaceBuildingType.LogisticsHub;
    }

    // ---- Signature (no allocation) -----------------------------------------------------------------
    static long Mix(long k, long v) { unchecked { return (k ^ v) * 1099511628211L; } }

    public static long Signature(CelestialBody b)
    {
        long k = 1469598103934665603L;
        if (b == null) return k;
        k = Mix(k, b.GetHashCode()); k = Mix(k, BuildingArt.SpeciesOf(b)); k = Mix(k, b.population / 10);
        var list = b.placedBuildings;
        if (list != null)
        {
            k = Mix(k, list.Count);
            for (int i = 0; i < list.Count; i++)
            {
                var p = list[i];
                if (p == null) continue;
                k = Mix(k, p.type); k = Mix(k, p.x * 7919L + p.y); k = Mix(k, p.rotation); k = Mix(k, p.TileCount);
                k = Mix(k, p.level); k = Mix(k, p.health < 0.97f ? 1 : 0);
            }
        }
        var jobs = SurfaceBuildQueue.Peek(b);
        if (jobs != null)
        {
            k = Mix(k, jobs.Count + 1000);
            for (int i = 0; i < jobs.Count; i++)
            {
                var j = jobs[i];
                if (j == null || j.cells == null || j.cells.Count == 0) continue;
                k = Mix(k, (int)j.type); k = Mix(k, j.cells[0].x * 7919L + j.cells[0].y);
            }
        }
        k = Mix(k, TradeRoutes.Version); k = Mix(k, OrbitalStructures.Version);
        return k;
    }

    // ---- Distances on a world that wraps east-west ---------------------------------------------------
    public static float WrapDx(float dx, int w) { float half = w * 0.5f; while (dx > half) dx -= w; while (dx < -half) dx += w; return dx; }

    static float Dist(TrafficPlan plan, Vector2 a, Vector2 b)
    {
        if (plan.cube) return SurfGrid.PointDistance(plan.body.surface, a, b);
        float dx = WrapDx(b.x - a.x, plan.W), dy = b.y - a.y;
        return Mathf.Sqrt(dx * dx + dy * dy);
    }

    /// Chebyshev distance between footprints' boxes (MaterialDelivery measures footprints the same way).
    static float BoxDist(TrafficPlan plan, TrafficNode a, TrafficNode b)
    {
        // A cube-sphere, the two on different faces: centre to centre along the ball, less the half-sizes.
        if (plan.cube && !OnFace(plan, a.centre, b.centre))
            return Mathf.Max(0f, Dist(plan, a.centre, b.centre) - HalfSize(a) - HalfSize(b));
        float dx = Mathf.Abs(WrapDx(b.centre.x - a.centre.x, plan.W)) - ((a.max.x - a.min.x) + (b.max.x - b.min.x)) * 0.5f;
        float dy = Mathf.Abs(b.centre.y - a.centre.y) - ((a.max.y - a.min.y) + (b.max.y - b.min.y)) * 0.5f;
        return Mathf.Max(0f, Mathf.Max(dx, dy));
    }

    // ---- Cube-sphere helpers ----

    static int FaceAt(TrafficPlan plan, Vector2 p)
        => SphereGrid.FaceOf(plan.W, Mathf.Clamp(Mathf.FloorToInt(p.x), 0, plan.W - 1), Mathf.Clamp(Mathf.FloorToInt(p.y), 0, plan.H - 1), out _, out _);

    /// Are two grid points on the same cube face (the atlas is straight between them)? True on lat/long.
    static bool OnFace(TrafficPlan plan, Vector2 a, Vector2 b) => !plan.cube || FaceAt(plan, a) == FaceAt(plan, b);

    static float HalfSize(TrafficNode n) => Mathf.Max(n.max.x - n.min.x, n.max.y - n.min.y) * 0.5f;

    /// Chebyshev distance from a point to a node's box on its own face; along the ball from another.
    static float PointToNode(TrafficPlan plan, Vector2 p, TrafficNode n)
    {
        if (plan.cube && !OnFace(plan, p, n.centre)) return Mathf.Max(0f, Dist(plan, p, n.centre) - HalfSize(n));
        float dx = Mathf.Abs(WrapDx(p.x - n.centre.x, plan.W)) - (n.max.x - n.min.x) * 0.5f;
        float dy = Mathf.Abs(p.y - n.centre.y) - (n.max.y - n.min.y) * 0.5f;
        return Mathf.Max(0f, Mathf.Max(dx, dy));
    }

    /// Cube-sphere: points along the great circle from a to b (a excluded, b included), no further apart
    /// than `step` tiles, as grid points on whichever face each falls.
    static void GreatCircle(TrafficPlan plan, Vector2 a, Vector2 b, float step, int maxPoints, List<Vector2> into)
    {
        into.Clear();
        var s = plan.body.surface;
        var da = SurfGrid.PointDir(s, a.x, a.y); var db = SurfGrid.PointDir(s, b.x, b.y);
        float len = Dist(plan, a, b);
        int n = Mathf.Clamp(Mathf.CeilToInt(len / Mathf.Max(0.25f, step)), 1, Mathf.Max(1, maxPoints));
        for (int i = 1; i < n; i++) into.Add(SphereGrid.GridPos(plan.W, plan.H, Vector3.Slerp(da, db, i / (float)n)));
        into.Add(b);
    }
    static readonly List<Vector2> gcScratch = new List<Vector2>();

    // ---- Build --------------------------------------------------------------------------------------

    public static TrafficPlan Build(CelestialBody b)
    {
        var plan = new TrafficPlan { body = b };
        if (b == null || b.surface == null) return plan;
        plan.W = b.surface.width; plan.H = b.surface.height;
        plan.cube = SphereGrid.IsCube(b.surface);
        plan.race = Mathf.Clamp(BuildingArt.SpeciesOf(b), 0, 4);
        plan.population = Mathf.Max(0, b.population);
        plan.road = new bool[plan.W * plan.H];

        var list = SurfaceBuildManager.On(b);
        foreach (var p in list)
        {
            if (p == null || p.Info == null) continue;
            var cells = SurfaceBuildingDatabase.Footprint(p);
            if (cells == null || cells.Count == 0) continue;
            if (CityFreight.IsRoad(p.Type))   // 2026-12-14: traffic drives interstates as roads
            {
                foreach (var c in cells)
                    if (c.y >= 0 && c.y < plan.H) { plan.road[c.y * plan.W + ((c.x % plan.W) + plan.W) % plan.W] = true; plan.roadTiles++; }
                continue;
            }
            var n = new TrafficNode { p = p, type = p.Type, name = p.Info.name, tiles = cells.Count };
            // Centre with the wrap respected: measure every cell against the first one.
            float sx = 0f, sy = 0f; var mn = new Vector2(float.MaxValue, float.MaxValue); var mx = new Vector2(float.MinValue, float.MinValue);
            float x0 = cells[0].x;
            foreach (var c in cells)
            {
                float cx = x0 + WrapDx(c.x - x0, plan.W);
                sx += cx + 0.5f; sy += c.y + 0.5f;
                mn = Vector2.Min(mn, new Vector2(cx, c.y)); mx = Vector2.Max(mx, new Vector2(cx + 1, c.y + 1));
            }
            n.centre = new Vector2(sx / cells.Count, sy / cells.Count); n.min = mn; n.max = mx;
            int idx = plan.nodes.Count;
            plan.nodes.Add(n);
            if (MaterialDelivery.IsStoragePoint(p.Type)) plan.storage.Add(idx);
            plan.structures += p.HasDrawnShape ? Mathf.Max(1, cells.Count / 4) : 1;
        }
        LabelRoads(plan);

        if (plan.nodes.Count > 0) AddLanes(plan, b);

        plan.density = plan.nodes.Count == 0 ? 0f
            : 1.4f * Mathf.Sqrt(plan.population) + 1.1f * Mathf.Sqrt(Mathf.Max(0f, plan.goods))
            + 0.45f * plan.structures + 0.05f * plan.roadTiles;
        plan.totalWeight = 0f;
        foreach (var l in plan.lanes) plan.totalWeight += l.weight;
        return plan;
    }

    static void LabelRoads(TrafficPlan plan)
    {
        int W = plan.W, H = plan.H;
        plan.roadComp = new int[W * H];
        for (int i = 0; i < plan.roadComp.Length; i++) plan.roadComp[i] = -1;
        if (plan.roadTiles == 0) return;
        var stack = new Stack<int>();
        int comp = 0;
        for (int i = 0; i < W * H; i++)
        {
            if (!plan.road[i] || plan.roadComp[i] >= 0) continue;
            plan.roadComp[i] = comp; stack.Push(i);
            while (stack.Count > 0)
            {
                int c = stack.Pop(), x = c % W, y = c / W;
                for (int d = 0; d < 4; d++)
                {
                    if (!RoadStep(plan, x, y, d, out int nx, out int ny)) continue;
                    int ni = ny * W + nx;
                    if (!plan.road[ni] || plan.roadComp[ni] >= 0) continue;
                    plan.roadComp[ni] = comp; stack.Push(ni);
                }
            }
            comp++;
        }
    }

    /// The four road neighbours in the old order (+x, -x, +y, -y): wrapped on lat/long, across face seams
    /// on a cube-sphere. False past a lat/long pole.
    static bool RoadStep(TrafficPlan plan, int x, int y, int d, out int nx, out int ny)
    {
        if (plan.cube) return SphereGrid.Step(plan.W, plan.H, x, y, d == 0 ? 0 : d == 1 ? 2 : d == 2 ? 1 : 3, out nx, out ny);
        nx = x + (d == 0 ? 1 : d == 1 ? -1 : 0); ny = y + (d == 2 ? 1 : d == 3 ? -1 : 0);
        if (ny < 0 || ny >= plan.H) return false;
        nx = (nx + plan.W) % plan.W;
        return true;
    }

    // ---- Lanes -------------------------------------------------------------------------------------

    static readonly Color CargoOre = new Color(0.66f, 0.45f, 0.24f), CargoMetal = new Color(0.68f, 0.76f, 0.85f),
        CargoGoods = new Color(0.9f, 0.55f, 0.22f), CargoFood = new Color(0.79f, 0.84f, 0.29f),
        CargoWater = new Color(0.35f, 0.68f, 1f), CargoFuel = new Color(0.35f, 0.33f, 0.32f),
        CargoData = new Color(0.5f, 0.88f, 1f), CargoNone = new Color(1f, 1f, 1f, 0f);

    static int Nearest(TrafficPlan plan, int from, System.Func<TrafficNode, bool> ok, float maxDist = float.MaxValue)
    {
        int best = -1; float bd = maxDist;
        var a = plan.nodes[from];
        for (int i = 0; i < plan.nodes.Count; i++)
        {
            if (i == from) continue;
            var n = plan.nodes[i];
            if (!ok(n)) continue;
            float d = BoxDist(plan, a, n) + Dist(plan, a.centre, n.centre) * 0.01f;
            if (d < bd) { bd = d; best = i; }
        }
        return best;
    }

    static int NearestStorage(TrafficPlan plan, int from, int exclude = -1)
    {
        int best = -1; float bd = float.MaxValue;
        foreach (int i in plan.storage)
        {
            if (i == from || i == exclude) continue;
            float d = BoxDist(plan, plan.nodes[from], plan.nodes[i]);
            if (d < bd) { bd = d; best = i; }
        }
        return best;
    }

    static void AddLanes(TrafficPlan plan, CelestialBody b)
    {
        var nodes = plan.nodes;
        int seat = -1;
        for (int i = 0; i < nodes.Count; i++) if (CapitalRange.IsSeat(nodes[i].type)) { seat = i; break; }
        int housingTiles = 0;
        foreach (var n in nodes) if (IsHousing(n.type)) housingTiles += n.tiles;

        for (int i = 0; i < nodes.Count && plan.lanes.Count < MaxLanes; i++)
        {
            var n = nodes[i]; var p = n.p; var t = n.type;
            switch (t)
            {
                case SurfaceBuildingType.Mine:
                case SurfaceBuildingType.DeepCoreMine:
                {
                    float metal = SurfaceOutput.Metal(b, p);
                    int to = Nearest(plan, i, x => x.type == SurfaceBuildingType.Refinery, 10f);
                    if (to < 0) to = NearestStorage(plan, i);
                    Freight(plan, i, to, TripKind.Ore, t == SurfaceBuildingType.DeepCoreMine ? "Core ore" : "Ore", CargoOre, metal);
                    break;
                }
                case SurfaceBuildingType.MagmaForge:
                    Freight(plan, i, NearestStorage(plan, i), TripKind.Metal, "Forged metal", CargoMetal, SurfaceOutput.Metal(b, p));
                    break;
                case SurfaceBuildingType.Refinery:
                {
                    int to = Nearest(plan, i, x => x.type == SurfaceBuildingType.Factory, 14f);
                    if (to < 0) to = NearestStorage(plan, i);
                    Freight(plan, i, to, TripKind.Metal, "Refined metal", CargoMetal, Mathf.Max(0.5f, SurfaceOutput.Metal(b, p)));
                    break;
                }
                case SurfaceBuildingType.Factory:
                {
                    int to = Nearest(plan, i, x => IsPort(x.type), 16f);
                    if (to < 0) to = NearestStorage(plan, i);
                    Freight(plan, i, to, TripKind.Goods, "Manufactured parts", CargoGoods, 1f + 2f * Industry.PointsOf(b, p));
                    break;
                }
                case SurfaceBuildingType.Farm:
                {
                    int to = Nearest(plan, i, x => IsHousing(x.type));
                    float food = n.tiles * p.OutputMult * 0.6f;
                    Freight(plan, i, to, TripKind.Food, "Harvest", CargoFood, food);
                    break;
                }
                case SurfaceBuildingType.DesalinationPlant:
                case SurfaceBuildingType.HydroPump:
                {
                    int to = Nearest(plan, i, x => IsHousing(x.type));
                    Freight(plan, i, to, TripKind.Water, "Fresh water", CargoWater, Mathf.Max(0.3f, SurfaceOutput.Water(b, p)));
                    break;
                }
                case SurfaceBuildingType.CombustionPlant:
                {
                    int from = Nearest(plan, i, x => x.type == SurfaceBuildingType.Mine, 14f);
                    if (from < 0) from = NearestStorage(plan, i);
                    Freight(plan, from, i, TripKind.Fuel, "Fuel", CargoFuel, 1.2f);
                    break;
                }
                case SurfaceBuildingType.FissionReactor:
                case SurfaceBuildingType.FusionReactor:
                    Freight(plan, NearestStorage(plan, i), i, TripKind.Fuel, "Fuel cells", CargoFuel, 0.5f, TrafficCraft.Lifter);
                    break;
            }

            if (IsResearch(t) && t != SurfaceBuildingType.ResearchCenter)
            {
                int to = Nearest(plan, i, x => x.type == SurfaceBuildingType.ResearchCenter);
                if (to < 0) to = seat;
                float r = SurfaceOutput.Research(b, p);
                if (to >= 0) AddLane(plan, TripKind.Data, i, to, TrafficCraft.Shuttle, 0.35f + Mathf.Min(1.5f, r * 0.4f), 0f,
                                     "Data courier", CargoData, false);
            }

            // Commuters: housing (but not the seat itself) to its two nearest workplaces.
            if (IsHousing(t) && !CapitalRange.IsSeat(t) && plan.population > 0)
            {
                float share = housingTiles > 0 ? plan.population * n.tiles / (float)housingTiles : 0f;
                float w = Mathf.Min(1.5f, 0.25f + Mathf.Sqrt(share) * 0.2f);
                int a = Nearest(plan, i, x => IsWorkplace(x.p.Info));
                if (a >= 0) AddLane(plan, TripKind.Commute, i, a, TrafficCraft.Shuttle, w, 0f, "Commuters", CargoNone, false);
                int c2 = Nearest(plan, i, x => x != nodes[a < 0 ? i : a] && IsWorkplace(x.p.Info));
                if (c2 >= 0 && c2 != a) AddLane(plan, TripKind.Commute, i, c2, TrafficCraft.Shuttle, w * 0.6f, 0f, "Commuters", CargoNone, false);
            }

            // The seat's officials to the other cities and the Administration.
            if (seat >= 0 && i != seat && (CityLogistics.IsCity(t) || t == SurfaceBuildingType.PlanetaryAdministration))
                AddLane(plan, TripKind.Civic, seat, i, TrafficCraft.Shuttle, 0.4f + Mathf.Min(1f, plan.population * 0.004f), 0f,
                        "Officials", CargoNone, true);

            // Repair crews to damaged buildings.
            if (p.health < 0.97f)
            {
                int from = NearestStorage(plan, i);
                if (from >= 0) AddLane(plan, TripKind.Service, from, i, TrafficCraft.Shuttle, 0.6f + (1f - p.health) * 4f, 0f,
                                       "Repair crew", CargoNone, true);
            }
        }

        // Orbital shuttles.
        int trades = TradeRoutes.CountFor(b), sites = 0;
        foreach (var s in OrbitalStructures.Sites) if (s != null && s.place != null && s.place.parent == b) sites++;
        bool anyPort = false;
        for (int i = 0; i < nodes.Count && plan.lanes.Count < MaxLanes; i++)
        {
            var t = nodes[i].type;
            if (!IsPort(t)) continue;
            anyPort = true;
            float w = t == SurfaceBuildingType.Spaceport
                ? 1.2f + Mathf.Sqrt(plan.population) * 0.25f + trades * 0.5f + sites * 0.8f
                : 0.7f + sites * 0.5f;
            string what = t == SurfaceBuildingType.Spaceport ? (sites > 0 ? "Parts to the orbital works" : trades > 0 ? "Trade shuttle" : "Orbital shuttle")
                        : t == SurfaceBuildingType.SurfaceShipyard ? "Hull sections to orbit" : "Foundry pour to orbit";
            AddLane(plan, TripKind.Orbital, i, -1, TrafficCraft.Shuttle, w, 0f, what, CargoGoods, false);
        }
        if (!anyPort && seat >= 0 && plan.population > 0)
            AddLane(plan, TripKind.Orbital, seat, -1, TrafficCraft.Shuttle, 0.35f + Mathf.Sqrt(plan.population) * 0.08f, 0f,
                    "Orbital shuttle", CargoNone, false);
    }

    static void Freight(TrafficPlan plan, int from, int to, TripKind kind, string what, Color cargo, float perDay,
                        TrafficCraft craft = TrafficCraft.Hauler)
    {
        if (from < 0 || to < 0 || from == to) return;
        perDay = Mathf.Max(0f, perDay);
        plan.goods += perDay;
        AddLane(plan, kind, from, to, craft, Mathf.Min(4f, 0.45f + perDay * 0.35f), perDay, what, cargo, true);
    }

    static void AddLane(TrafficPlan plan, TripKind kind, int from, int to, TrafficCraft craft, float weight, float goods,
                        string what, Color cargo, bool roundTrip)
    {
        if (plan.lanes.Count >= MaxLanes || from < 0 || from >= plan.nodes.Count) return;
        if (to >= 0 && (to == from || to >= plan.nodes.Count)) return;
        var a = plan.nodes[from];
        var lane = new TrafficLane
        {
            kind = kind, from = from, to = to, craft = craft, weight = weight, goodsPerDay = goods,
            cargo = cargo, cargoName = what, roundTrip = roundTrip
        };
        if (to < 0)
        {
            lane.ground = false;
            lane.padMin = Vector2.Min(a.centre, a.min + new Vector2(0.4f, 0.4f));
            lane.padMax = Vector2.Max(a.centre, a.max - new Vector2(0.4f, 0.4f));
            lane.pathStart = plan.pathUsed; lane.pathCount = 0;
            AddPoint(plan, a.centre); lane.pathCount = 1; lane.length = 0f;
            lane.label = $"{what}: {a.name} → orbit";
            lane.labelBack = $"{what}: orbit → {a.name}";
            plan.lanes.Add(lane);
            return;
        }
        var bNode = plan.nodes[to];
        lane.label = $"{what}: {a.name} → {bNode.name}";
        lane.labelBack = $"{what}: {bNode.name} → {a.name}";
        lane.ground = GroundBound(plan.race, craft);
        if (lane.ground && !RoutePath(plan, lane, a, bNode)) { lane.ground = false; lane.craft = TrafficCraft.Lifter; }
        if (!lane.ground) AirPath(plan, lane, a.centre, bNode.centre, from * 31 + to * 17);
        plan.lanes.Add(lane);
    }

    // ---- Paths --------------------------------------------------------------------------------------

    static void AddPoint(TrafficPlan plan, Vector2 v)
    {
        if (plan.pathUsed >= plan.path.Length) System.Array.Resize(ref plan.path, plan.path.Length * 2);
        plan.path[plan.pathUsed++] = v;
    }

    /// A gentle curve, bowed to one side by a per-lane hash.
    public static void AirPath(TrafficPlan plan, TrafficLane lane, Vector2 a, Vector2 bPos, int seed)
    {
        if (plan.cube && !OnFace(plan, a, bPos)) { AirPathBall(plan, lane, a, bPos, seed); return; }
        var end = new Vector2(a.x + WrapDx(bPos.x - a.x, plan.W), bPos.y);
        var d = end - a; float len = d.magnitude;
        var perp = len > 0.001f ? new Vector2(-d.y, d.x) / len : Vector2.zero;
        float bow = ((seed * 2654435761u >> 16) % 1000 / 1000f - 0.5f) * 0.45f * len;
        var ctrl = (a + end) * 0.5f + perp * bow;
        lane.pathStart = plan.pathUsed; lane.pathCount = 0;
        const int n = 9;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)(n - 1), u = 1f - t;
            AddPoint(plan, u * u * a + 2f * u * t * ctrl + t * t * end);
            lane.pathCount++;
        }
        lane.length = PathLength(plan.path, lane.pathStart, lane.pathCount);
    }

    /// AirPath across cube faces: the same bowed curve, built on the ball (a quadratic Bezier between the
    /// two directions, bowed along their common perpendicular, each point projected back onto the sphere).
    static void AirPathBall(TrafficPlan plan, TrafficLane lane, Vector2 a, Vector2 bPos, int seed)
    {
        var s = plan.body.surface;
        Vector3 da = SurfGrid.PointDir(s, a.x, a.y), db = SurfGrid.PointDir(s, bPos.x, bPos.y);
        float len = Dist(plan, a, bPos);
        var perp = Vector3.Cross(da, db);
        perp = perp.sqrMagnitude > 1e-10f ? perp.normalized : Vector3.zero;
        float bow = ((seed * 2654435761u >> 16) % 1000 / 1000f - 0.5f) * 0.45f * len / SphereGrid.CellsPerRadian(s);
        var ctrl = (da + db).normalized + perp * bow;
        lane.pathStart = plan.pathUsed; lane.pathCount = 0;
        int n = Mathf.Clamp(Mathf.CeilToInt(len / 2f) + 1, 9, MaxPathPoints);
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)(n - 1), u = 1f - t;
            var d = (u * u * da + 2f * u * t * ctrl + t * t * db).normalized;
            AddPoint(plan, i == 0 ? a : i == n - 1 ? bPos : SphereGrid.GridPos(plan.W, plan.H, d));
            lane.pathCount++;
        }
        lane.length = PathLength(plan, plan.path, lane.pathStart, lane.pathCount);
    }

    static float PathLength(Vector2[] pts, int start, int count)
    {
        float l = 0f;
        for (int i = 1; i < count; i++) l += (pts[start + i] - pts[start + i - 1]).magnitude;
        return l;
    }

    /// PathLength that measures a step between two cube faces along the ball.
    static float PathLength(TrafficPlan plan, Vector2[] pts, int start, int count)
    {
        if (!plan.cube) return PathLength(pts, start, count);
        float l = 0f;
        for (int i = 1; i < count; i++)
        {
            Vector2 p = pts[start + i - 1], q = pts[start + i];
            l += OnFace(plan, p, q) ? (q - p).magnitude : Dist(plan, p, q);
        }
        return l;
    }

    // Scratch for the road search, reused across lanes.
    static int[] prev; static int[] queue;

    /// A ground route: along the roads when both ends touch the same network, else straight — refused
    /// (returns false) when the straight line would cross water a ground craft cannot.
    static bool RoutePath(TrafficPlan plan, TrafficLane lane, TrafficNode a, TrafficNode bNode)
    {
        var bd = plan.body;
        int ra = NearestRoad(plan, a), rb = NearestRoad(plan, bNode);
        if (ra >= 0 && rb >= 0 && plan.roadComp[ra] == plan.roadComp[rb] && RoadPath(plan, lane, a, bNode, ra, rb))
        {
            lane.onRoad = true;
            return true;
        }
        // A cube-sphere, ends on different faces: straight along the great circle, if the ground allows.
        if (plan.cube && !OnFace(plan, a.centre, bNode.centre))
        {
            GreatCircle(plan, a.centre, bNode.centre, 0.5f, 4096, gcScratch);
            if (!Skims(plan.race, lane.craft))
                for (int i = 0; i < gcScratch.Count - 1; i++)
                    if (SurfaceBuildManager.IsWaterCell(bd, Mathf.FloorToInt(gcScratch[i].x), Mathf.FloorToInt(gcScratch[i].y))) return false;
            // Thinned to a point every couple of tiles for the renderer (see the header).
            GreatCircle(plan, a.centre, bNode.centre, 2f, MaxPathPoints - 1, gcScratch);
            lane.pathStart = plan.pathUsed;
            AddPoint(plan, a.centre);
            foreach (var q in gcScratch) AddPoint(plan, q);
            lane.pathCount = plan.pathUsed - lane.pathStart;
            lane.length = PathLength(plan, plan.path, lane.pathStart, lane.pathCount);
            return true;
        }
        // Straight, if the ground allows.
        var end = new Vector2(a.centre.x + WrapDx(bNode.centre.x - a.centre.x, plan.W), bNode.centre.y);
        if (!Skims(plan.race, lane.craft))
        {
            float len = (end - a.centre).magnitude;
            int steps = Mathf.Max(2, Mathf.CeilToInt(len / 0.5f));
            for (int i = 1; i < steps; i++)
            {
                var q = Vector2.Lerp(a.centre, end, i / (float)steps);
                int x = ((Mathf.FloorToInt(q.x) % plan.W) + plan.W) % plan.W, y = Mathf.FloorToInt(q.y);
                if (SurfaceBuildManager.IsWaterCell(bd, x, y)) return false;
            }
        }
        lane.pathStart = plan.pathUsed;
        AddPoint(plan, a.centre); AddPoint(plan, end);
        lane.pathCount = 2;
        lane.length = (end - a.centre).magnitude;
        return true;
    }

    static int NearestRoad(TrafficPlan plan, TrafficNode n)
    {
        if (plan.roadTiles == 0) return -1;
        int best = -1; float bd = 2.6f;
        if (plan.cube)
        {
            // A cube-sphere: the cells round the node over the ball (so a road just past a face seam counts).
            nearScratch.Clear();
            SurfGrid.DiscAtPoint(plan.body.surface, n.centre, HalfSize(n) * 1.5f + 3f, nearScratch);
            foreach (var c in nearScratch)
            {
                if (!plan.road[c.y * plan.W + c.x]) continue;
                var cc = new Vector2(c.x + 0.5f, c.y + 0.5f);
                float d;
                if (OnFace(plan, cc, n.centre))
                {
                    float dx = Mathf.Max(0f, Mathf.Max(n.min.x - (c.x + 1), c.x - n.max.x));
                    float dy = Mathf.Max(0f, Mathf.Max(n.min.y - (c.y + 1), c.y - n.max.y));
                    d = Mathf.Max(dx, dy) + 0.01f * (Mathf.Abs(c.x + 0.5f - n.centre.x) + Mathf.Abs(c.y + 0.5f - n.centre.y));
                }
                else d = Mathf.Max(0f, Dist(plan, cc, n.centre) - HalfSize(n) - 0.5f) + 0.01f * Dist(plan, cc, n.centre);
                if (d < bd) { bd = d; best = c.y * plan.W + c.x; }
            }
            return best;
        }
        int x0 = Mathf.FloorToInt(n.min.x) - 2, x1 = Mathf.CeilToInt(n.max.x) + 2;
        int y0 = Mathf.Max(0, Mathf.FloorToInt(n.min.y) - 2), y1 = Mathf.Min(plan.H - 1, Mathf.CeilToInt(n.max.y) + 2);
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                if (!plan.IsRoad(x, y)) continue;
                float dx = Mathf.Max(0f, Mathf.Max(n.min.x - (x + 1), x - n.max.x));
                float dy = Mathf.Max(0f, Mathf.Max(n.min.y - (y + 1), y - n.max.y));
                float d = Mathf.Max(dx, dy) + 0.01f * (Mathf.Abs(x + 0.5f - n.centre.x) + Mathf.Abs(y + 0.5f - n.centre.y));
                if (d < bd) { bd = d; best = y * plan.W + ((x % plan.W) + plan.W) % plan.W; }
            }
        return best;
    }

    static readonly List<Vector2Int> nearScratch = new List<Vector2Int>();

    static bool RoadPath(TrafficPlan plan, TrafficLane lane, TrafficNode a, TrafficNode bNode, int ra, int rb)
    {
        int W = plan.W, N = W * plan.H;
        if (prev == null || prev.Length < N) { prev = new int[N]; queue = new int[N]; }
        for (int i = 0; i < N; i++) prev[i] = -2;
        int head = 0, tail = 0;
        queue[tail++] = ra; prev[ra] = -1;
        while (head < tail && prev[rb] == -2)
        {
            int c = queue[head++], x = c % W, y = c / W;
            for (int d = 0; d < 4; d++)
            {
                if (!RoadStep(plan, x, y, d, out int nx, out int ny)) continue;
                int ni = ny * W + nx;
                if (!plan.road[ni] || prev[ni] != -2) continue;
                prev[ni] = c; queue[tail++] = ni;
            }
        }
        if (prev[rb] == -2) return false;

        // Walk back (rb..ra), keep only the CORNERS (a straight run is its two ends), laid out unwrapped from
        // the source; a route with more corners than a vehicle's buffer is thinned evenly.
        int count = 0;
        for (int c = rb; c != -1; c = prev[c]) queue[count++] = c;   // queue reused
        if (corners == null || corners.Length < count + 2) corners = new Vector2[count + 2];
        int nc = 0;
        Vector2 last = a.centre;
        for (int k = count - 1; k >= 0; k--)
        {
            int c = queue[k];
            var cell = new Vector2(c % W + 0.5f, c / W + 0.5f);
            if (!plan.cube) cell.x = last.x + WrapDx(cell.x - last.x, W);
            bool corner = k == count - 1 || k == 0;
            // A cube-sphere: both cells either side of a face seam are kept, so the only step between
            // two faces is one tile long (and the atlas deltas below mean nothing across it).
            if (!corner && plan.cube)
            {
                var pcell = new Vector2(queue[k + 1] % W + 0.5f, queue[k + 1] / W + 0.5f);
                var ncell = new Vector2(queue[k - 1] % W + 0.5f, queue[k - 1] / W + 0.5f);
                if (!OnFace(plan, pcell, cell) || !OnFace(plan, cell, ncell)) corner = true;
            }
            if (!corner)
            {
                int pc = queue[k + 1], nx = queue[k - 1];
                int dx1 = (c % W) - (pc % W), dy1 = c / W - pc / W, dx2 = (nx % W) - (c % W), dy2 = nx / W - c / W;
                corner = dx1 != dx2 || dy1 != dy2;
            }
            if (corner) corners[nc++] = cell;
            last = cell;
        }
        lane.pathStart = plan.pathUsed;
        AddPoint(plan, a.centre);
        int room = MaxPathPoints - 2;
        if (nc <= room) for (int i = 0; i < nc; i++) AddPoint(plan, corners[i]);
        else for (int i = 0; i < room; i++) AddPoint(plan, corners[Mathf.RoundToInt(i * (nc - 1) / (float)(room - 1))]);
        var end = plan.cube ? bNode.centre : new Vector2(last.x + WrapDx(bNode.centre.x - last.x, W), bNode.centre.y);
        AddPoint(plan, end);
        lane.pathCount = plan.pathUsed - lane.pathStart;
        lane.length = PathLength(plan, plan.path, lane.pathStart, lane.pathCount);
        return true;
    }

    static Vector2[] corners;

    /// The storage point a job's materials come from — MaterialDelivery's rule (Chebyshev-nearest).
    public static int SourceFor(TrafficPlan plan, List<Vector2Int> cells)
    {
        if (cells == null || cells.Count == 0) return -1;
        int best = -1; float bd = float.MaxValue;
        foreach (int i in plan.storage)
        {
            var n = plan.nodes[i];
            float d = float.MaxValue;
            foreach (var c in cells)
            {
                float cd = PointToNode(plan, new Vector2(c.x + 0.5f, c.y + 0.5f), n);
                if (cd < d) d = cd;
            }
            if (d < bd) { bd = d; best = i; }
        }
        return best;
    }

    /// A one-off route for a convoy vehicle (into the caller's buffer). Ground if it can, else air.
    /// Returns the number of points written, and whether it is a ground route.
    public static int ConvoyPath(TrafficPlan plan, Vector2 from, TrafficNode fromNode, Vector2 to, bool wantGround,
                                 Vector2[] buf, int start, out bool ground)
    {
        ground = false;
        if (wantGround && fromNode != null)
        {
            // Borrow the lane machinery: a throwaway node at the site, routed like freight.
            var site = new TrafficNode { centre = to, min = to - Vector2.one * 0.5f, max = to + Vector2.one * 0.5f };
            var tmp = new TrafficLane { craft = TrafficCraft.Crawler };
            int mark = plan.pathUsed;
            if (RoutePath(plan, tmp, fromNode, site))
            {
                int n = Mathf.Min(tmp.pathCount, MaxPathPoints);
                for (int i = 0; i < n; i++) buf[start + i] = plan.path[tmp.pathStart + i];
                buf[start] = from;
                plan.pathUsed = mark;   // throw the scratch points away
                ground = true;
                return n;
            }
            plan.pathUsed = mark;
        }
        var lane = new TrafficLane();
        int m = plan.pathUsed;
        AirPath(plan, lane, from, to, Mathf.RoundToInt(to.x * 13 + to.y * 7));
        int c = Mathf.Min(lane.pathCount, MaxPathPoints);
        for (int i = 0; i < c; i++) buf[start + i] = plan.path[lane.pathStart + i];
        plan.pathUsed = m;
        return c;
    }
}
