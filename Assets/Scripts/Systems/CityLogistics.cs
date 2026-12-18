using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// CITIES, STORAGE AND ROADS (2026-12-08 outline §1, §2, §7)
//
// CITIES. A world's cities are its seat of government (capitol / colony ship base) and its grown
// Settlements, Towns and Cities. Every other building belongs to its NEAREST city (Chebyshev, ties to the
// seat) — that city's district.
//
// STORAGE PER CITY. "Each city tracks its own storage capacity." A full Planet Capitol holds a BASE of
// DesignBalance.capitalMinStorage (5,000) — or its own building storage if that is more — and every
// Storage Facility (+1,000 each) and depot in its district adds ON TOP of that base (2026-12-09 review:
// it used to be max(5k, everything), which swallowed the first ~4k of facilities). A Colony Ship Base
// does not get the base; it earns it when it is upgraded to a capitol. A grown settlement holds its own
// storage plus its district's. The empire's stockpile ceiling
// (PlayerEconomy.Capacity) is the SUM of every city's — so storage really is somewhere, and the readout
// can say where. 2026-12-14: the stockpile itself is now per city too — CityStock holds each city's own
// metal / energy / water / food, and CityFreight's vehicles carry goods between them (transport plan,
// dev-requests/planning/2026-12-14-transport-plan.md).
//
// ROADS. Two cities are CONNECTED when an unbroken chain of Road tiles (4-neighbour) runs between cells
// touching their footprints, or their footprints touch. A network is a connected component of cities.
// Connected cities:
//   - STOCK: every city on a world already draws on the whole world's storage (WorldStorage), so roads
//     add no capacity — the 2026-12-09 review removed the old "+share% of each other's storage", which
//     conjured capacity out of a road. Roads' logistics value is HAULING: vehicles move four times
//     faster on them (MaterialDelivery). The share% (10%, +5% per Logistics Networks tech) is what a
//     world can draw on from its TRADE-ROUTE partners' stock (ReachableShare).
//   - BUILD FASTER: a world with any connected network builds DesignBalance.roadBuildSpeed (25%) faster.
//   - SPECIALISE: a city's specialisation is the category (Industry / Agriculture / Science / Electrical)
//     holding most of its district's tiles. Every building in a district gets +specialisationPerCity (5%)
//     for each OTHER city on its network specialised in something ELSE (cap 25%) — trade between
//     specialists, which is the outline's reward for specialising.
//
// Derived, never stored, recomputed when a world's buildings change (a cheap structural signature).
// ============================================================================================
public static class CityLogistics
{
    public class City
    {
        public PlacedBuilding building;
        public List<Vector2Int> cells;
        public bool isCapital;
        public int network = -1;
        public SurfaceBuildingCategory? specialisation;
        public float ownStorage;       // its own building + district storage (a capitol's base is 5k)
        public float sharedStorage;    // what it can draw on from its road network (access, not capacity)
        public float Storage => ownStorage;
        public string Name => building?.Info != null ? building.Info.name : "City";
    }

    class WorldState
    {
        public int signature;
        public int checkedFrame = -1;
        public List<City> cities = new List<City>();
        public Dictionary<PlacedBuilding, City> districtOf = new Dictionary<PlacedBuilding, City>();
        public int networks;
        public bool anyConnected;
    }

    static readonly Dictionary<CelestialBody, WorldState> states = new Dictionary<CelestialBody, WorldState>();

    public static void Reset() => states.Clear();

    // A City Center (2026-12-09) is a city in its own right; a founded Town already is one (a settlement).
    public static bool IsCity(SurfaceBuildingType t)
        => CapitalRange.IsSeat(t) || t == SurfaceBuildingType.CityCenter || CityGrowth.IsSettlement(t);

    static int Signature(CelestialBody b)
    {
        unchecked
        {
            int h = 17;
            foreach (var p in SurfaceBuildManager.On(b))
                if (p != null) h = h * 31 + (p.type * 7919 + p.x * 131 + p.y * 17 + p.level + p.TileCount * 3);
            var bal = DesignBalance.Current;
            h = h * 31 + TechEffects.CapitalRangeBonus + Mathf.RoundToInt(SharePercent * 1000f);
            // Balance values the result depends on, so a Sandbox slider takes effect at once.
            h = h * 31 + Mathf.RoundToInt(bal.capitalMinStorage) + Mathf.RoundToInt(bal.storageFacilityStorage) * 7;
            return h;
        }
    }

    // The signature walk is O(buildings), and the output formulas ask once per building per frame, so the
    // check itself is memoised per frame: at most one walk per world per frame.
    static WorldState State(CelestialBody b)
    {
        int frame = Time.frameCount;
        if (states.TryGetValue(b, out var st) && st.checkedFrame == frame) return st;
        int sig = Signature(b);
        if (st == null || st.signature != sig)
        {
            st = Build(b);
            st.signature = sig;
            states[b] = st;
        }
        st.checkedFrame = frame;
        return st;
    }

    /// The share road-connected cities (and trade partners) can draw on: the base plus every Logistics
    /// Networks tech, each worth DesignBalance.sharePerTech (read live, so the Sandbox slider works).
    public static float SharePercent => DesignBalance.Current.shareBase + TechEffects.ShareBonus;

    static WorldState Build(CelestialBody b)
    {
        var st = new WorldState();
        var buildings = SurfaceBuildManager.On(b);
        foreach (var p in buildings)
            if (p != null && IsCity(p.Type))
                st.cities.Add(new City { building = p, cells = SurfaceBuildingDatabase.Footprint(p), isCapital = CapitalRange.IsSeat(p.Type) });
        if (st.cities.Count == 0) return st;
        // 2026-12-14 auto-roads: the world wraps east-west (freight drives across the seam), so a road running
        // off the right edge joins one at the left edge; 0 = no surface grid, no wrap.
        wrapW = b.surface != null ? b.surface.width : 0;
        // A cube-sphere (2026-12-18): no east-west wrap; neighbours and distances go over the ball.
        cubeSurf = SphereGrid.IsCube(b.surface) ? b.surface : null;

        // ---- districts: every building to its nearest city ----
        var catTiles = new Dictionary<City, Dictionary<SurfaceBuildingCategory, int>>();
        foreach (var p in buildings)
        {
            if (p == null || IsCity(p.Type)) continue;
            var cells = SurfaceBuildingDatabase.Footprint(p);
            if (cells == null || cells.Count == 0) continue;
            City best = null; int bestD = int.MaxValue;
            foreach (var c in st.cities)
            {
                int d = cubeSurf != null ? CubeDist(cubeSurf, c.cells, cells[0]) : Dist(c.cells, cells[0]);
                if (d < bestD || (d == bestD && c.isCapital)) { bestD = d; best = c; }
            }
            if (best == null) continue;
            st.districtOf[p] = best;
            var info = p.Info;
            if (info == null) continue;
            best.ownStorage += SurfaceOutput.Storage(p);
            if (info.category == SurfaceBuildingCategory.Civil || info.category == SurfaceBuildingCategory.Military) continue;
            if (!catTiles.TryGetValue(best, out var m)) catTiles[best] = m = new Dictionary<SurfaceBuildingCategory, int>();
            m.TryGetValue(info.category, out int n);
            m[info.category] = n + p.TileCount;
        }

        foreach (var c in st.cities)
        {
            float seatStorage = SurfaceOutput.Storage(c.building);
            if (c.building != null && c.building.Type == SurfaceBuildingType.PlanetCapitol)
                seatStorage = Mathf.Max(DesignBalance.Current.capitalMinStorage, seatStorage);
            // A City Center keeps most of a capitol's warehouse floor (2026-12-09: ~85-90% of a capitol).
            else if (c.building != null && c.building.Type == SurfaceBuildingType.CityCenter)
                seatStorage = Mathf.Max(DesignBalance.Current.capitalMinStorage * 0.85f, seatStorage);
            c.ownStorage += seatStorage;   // the district's facilities and depots are already in, on top
            if (catTiles.TryGetValue(c, out var m))
            {
                int top = 0;
                foreach (var kv in m) if (kv.Value > top) { top = kv.Value; c.specialisation = kv.Key; }
            }
        }

        // ---- road networks ----
        var road = new HashSet<Vector2Int>();
        foreach (var p in buildings)
            if (p != null && CityFreight.IsRoad(p.Type))   // 2026-12-14: an Interstate joins networks too
                foreach (var c in SurfaceBuildingDatabase.Footprint(p)) road.Add(c);

        var parent = new int[st.cities.Count];
        for (int i = 0; i < parent.Length; i++) parent[i] = i;
        int Find(int k) { while (parent[k] != k) { parent[k] = parent[parent[k]]; k = parent[k]; } return k; }
        void Union(int ua, int ub) { ua = Find(ua); ub = Find(ub); if (ua != ub) parent[ua] = ub; }

        // Which city owns each footprint cell, for the walk to recognise arrival.
        var cityAt = new Dictionary<Vector2Int, int>();
        for (int i = 0; i < st.cities.Count; i++)
            foreach (var c in st.cities[i].cells) cityAt[c] = i;

        for (int i = 0; i < st.cities.Count; i++)
        {
            var seen = new HashSet<Vector2Int>();
            var q = new Queue<Vector2Int>();
            foreach (var c in st.cities[i].cells)
                foreach (var n in Neighbours(c))
                {
                    if (cityAt.TryGetValue(n, out int other) && other != i) Union(i, other);   // footprints touch
                    if (road.Contains(n) && seen.Add(n)) q.Enqueue(n);
                }
            while (q.Count > 0)
            {
                var cur = q.Dequeue();
                foreach (var n in Neighbours(cur))
                {
                    if (cityAt.TryGetValue(n, out int other) && other != i) Union(i, other);
                    if (road.Contains(n) && seen.Add(n)) q.Enqueue(n);
                }
            }
        }

        var netIds = new Dictionary<int, int>();
        var netSize = new Dictionary<int, int>();
        for (int i = 0; i < st.cities.Count; i++)
        {
            int r = Find(i);
            if (!netIds.TryGetValue(r, out int id)) { id = netIds.Count; netIds[r] = id; }
            st.cities[i].network = id;
            netSize.TryGetValue(id, out int sz); netSize[id] = sz + 1;
        }
        st.networks = netIds.Count;

        // ---- sharing ----
        float share = SharePercent;
        foreach (var c in st.cities)
        {
            if (netSize[c.network] < 2) continue;
            st.anyConnected = true;
            foreach (var o in st.cities)
                if (o != c && o.network == c.network) c.sharedStorage += o.ownStorage * share;
        }
        return st;
    }

    static readonly Vector2Int[] Dirs = { new Vector2Int(1, 0), new Vector2Int(-1, 0), new Vector2Int(0, 1), new Vector2Int(0, -1) };
    static int wrapW;   // width of the world being built (Build sets it); main thread only
    static PlanetSurface cubeSurf;   // the cube-sphere world being built, or null (lat/long); main thread only
    static IEnumerable<Vector2Int> Neighbours(Vector2Int c)
    {
        if (cubeSurf != null)
        {
            // The same four, in the same order (+x, -x, +y, -y), across face seams.
            if (!SphereGrid.Valid(cubeSurf, c.x, c.y)) yield break;
            for (int i = 0; i < 4; i++)
                if (SphereGrid.Step(cubeSurf, c.x, c.y, CubeDirs[i], out int nx, out int ny)) yield return new Vector2Int(nx, ny);
            yield break;
        }
        foreach (var d in Dirs)
        {
            var n = c + d;
            if (wrapW > 0) { if (n.x < 0) n.x += wrapW; else if (n.x >= wrapW) n.x -= wrapW; }
            yield return n;
        }
    }

    static readonly int[] CubeDirs = { 0, 2, 1, 3 };

    /// Tiles from the nearest of `cells` to `at` along the ball (cube-sphere), rounded.
    internal static int CubeDist(PlanetSurface s, List<Vector2Int> cells, Vector2Int at)
    {
        int best = int.MaxValue;
        if (cells == null || !SphereGrid.Valid(s, at.x, at.y)) return best;
        var a = SphereGrid.CellDir(s, at.x, at.y);
        float bestDot = -2f;
        foreach (var c in cells)
        {
            if (!SphereGrid.Valid(s, c.x, c.y)) continue;
            float dot = Vector3.Dot(a, SphereGrid.CellDir(s, c.x, c.y));
            if (dot > bestDot) bestDot = dot;
        }
        if (bestDot < -1.5f) return best;
        return Mathf.RoundToInt(Mathf.Acos(Mathf.Clamp(bestDot, -1f, 1f)) * SphereGrid.CellsPerRadian(s));
    }

    static int Dist(List<Vector2Int> cells, Vector2Int at)
    {
        int best = int.MaxValue;
        if (cells == null) return best;
        foreach (var c in cells) { int d = Mathf.Max(Mathf.Abs(c.x - at.x), Mathf.Abs(c.y - at.y)); if (d < best) best = d; }
        return best;
    }

    // ---- WHERE THE STOCK IS (2026-12-09) -----------------------------------------------------------
    // The empire's stockpile is one number, but it is STORED somewhere: each city holds the share of it
    // that its storage is of the empire's. So a big capital with storage yards holds most of your metal,
    // and a fresh colony with one storage facility holds a sliver — which is what MaterialDelivery reads
    // when it decides whether a job's materials are on hand or must be imported.
    public static float StockShare(float storage)
    {
        float cap = PlayerEconomy.Capacity(ResourceType.Metal);
        return cap > 0f ? Mathf.Clamp01(storage / cap) : 0f;
    }

    /// The fraction of the empire's stock this world can draw on without importing: its own cities'
    /// share (every city on the world), plus share% of its trade partners'.
    public static float ReachableShare(CelestialBody b)
    {
        if (b == null) return 0f;
        float own = StockShare(WorldStorage(b));
        float viaRoutes = 0f;
        foreach (var r in TradeRoutes.All)
        {
            var o = r.Other(b);
            if (o != null) viaRoutes += StockShare(WorldStorage(o)) * SharePercent;
        }
        return Mathf.Clamp01(own + viaRoutes);
    }

    // ---- queries ----
    public static List<City> CitiesOf(CelestialBody b) => b == null ? new List<City>() : State(b).cities;

    /// Everything this world can store: its cities (with network sharing), plus anything standing on a
    /// world that has no city at all.
    public static float WorldStorage(CelestialBody b)
    {
        if (b == null) return 0f;
        var st = State(b);
        if (st.cities.Count == 0)
        {
            float loose = 0f;
            foreach (var p in SurfaceBuildManager.On(b)) if (p != null) loose += SurfaceOutput.Storage(p);
            return loose;
        }
        float sum = 0f;
        foreach (var c in st.cities) sum += c.Storage;
        return sum;
    }

    /// The road build-speed bonus for this world (0 without a connected network).
    public static float RoadSpeedBonus(CelestialBody b)
        => b != null && State(b).anyConnected ? DesignBalance.Current.roadBuildSpeed : 0f;

    /// The specialisation bonus for one building (see the header).
    public static float SpecialisationBonus(CelestialBody b, PlacedBuilding p)
    {
        if (b == null || p == null) return 0f;
        var st = State(b);
        if (!st.anyConnected || !st.districtOf.TryGetValue(p, out var home) || home.specialisation == null) return 0f;
        int partners = 0;
        foreach (var c in st.cities)
            if (c != home && c.network == home.network && c.specialisation != null && c.specialisation != home.specialisation) partners++;
        var bal = DesignBalance.Current;
        return Mathf.Min(bal.specialisationCap, partners * bal.specialisationPerCity);
    }

    public static City DistrictOf(CelestialBody b, PlacedBuilding p)
        => b != null && p != null && State(b).districtOf.TryGetValue(p, out var c) ? c : null;

    /// For the planet overview: one line per city.
    public static string Readout(CelestialBody b)
    {
        var st = State(b);
        if (st.cities.Count == 0) return "<color=#9FB4C8>No cities yet.</color>";
        var sb = new System.Text.StringBuilder();
        foreach (var c in st.cities)
        {
            sb.Append($"<b>{c.Name}</b>{(c.isCapital ? " (capital)" : "")}: storage {c.ownStorage:0}");
            // 2026-12-14: what this city REALLY holds (CityStock), no longer a share of one pool.
            sb.Append($" <color=#9FB4C8>(holds {CityStock.CityAmount(b, c, ResourceType.Metal):0} metal, " +
                      $"{CityStock.CityAmount(b, c, ResourceType.Energy):0} energy, " +
                      $"{CityStock.CityAmount(b, c, ResourceType.Water):0} water, " +
                      $"{CityStock.CityAmount(b, c, ResourceType.Food):0} food)</color>");
            if (c.specialisation != null) sb.Append($" · {c.specialisation}");
            sb.Append($" · network {c.network + 1}\n");
        }
        // 2026-12-14: freight between this world's cities (CityFreight).
        string freight = CityFreight.Readout(b);
        if (!string.IsNullOrEmpty(freight)) sb.Append("<b>Freight on the road</b>\n").Append(freight);
        sb.Append("<color=#9FB4C8>Each city keeps its own stock; a build pulls what its city lacks from the others, by truck " +
                  "(100% speed on roads, 50% overland, 150% on interstates)" +
                  (st.anyConnected ? $"; road-connected cities here build {DesignBalance.Current.roadBuildSpeed * 100f:0}% faster." : "; join cities with roads from the toolbox to build faster and earn specialisation bonuses.") + "</color>");
        return sb.ToString();
    }
}
