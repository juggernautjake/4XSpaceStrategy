using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// REGIONS — a world is a campaign, not one battle (2026-12-18, ground warfare stage G1)
//
// "A world is too big for one fight. Each world is split into regions: one region around each seat —
//  the Capitol, City Center or founded Town ... — the countryside between seats is split into regions of
//  about 20 cells across. A battle is fought over one region." [docs/ground-warfare-design.md §2.3]
//
// HOW A WORLD IS CUT
//   1. Seeds. The world's seat (PlanetCapitol, else the landed ColonyShipBase) is the CAPITAL region's seed.
//      Every City Center and founded Town seeds a CITY region. A world with no seat building (a rival
//      world the AI has not developed, or one whose surface is not built) gets a capital seed on a land
//      cell picked deterministically. Then countryside seeds are dropped on land cells at least
//      RegionSpacing (20) cells (great-circle, SphereGrid.CellDistance) from every other seed.
//   2. Cells. A multi-source flood from the seeds over SphereGrid.Neighbours8 gives every cell to its
//      nearest seed in steps. Neighbours8 crosses cube faces with the right turn of frame (never x+1).
//   3. Read-outs per region: its dominant terrain (the battle's terrain modifier), how much of it is
//      water, and whether it is URBAN (a city building's origin cell lies in it).
//
// WHAT IS SAVED is the seed list and each region's control (WorldGroundDTO) — NOT the cell map, which is
// re-flooded from the seeds on demand. Seeds are saved, not re-derived, so a Town founded later cannot
// shift region numbers under a war in progress. A world fully held by its owner (no war on it) re-cuts
// itself when its seats change (Garrison.EnsureRegions).
// ============================================================================================

public enum RegionKind { Countryside = 0, City = 1, Capital = 2 }

public class GroundRegion
{
    public Vector2Int seed;
    public RegionKind kind;
    public string name;
    /// Who holds it. Starts as the world's owner. An invader that wins a battle here takes it.
    public Faction holder;
    /// Fought over and not settled: the defender lost badly but the attacker did not break through.
    public bool contested;

    // Derived from the cells (runtime, rebuilt with the cell map).
    [System.NonSerialized] public int cells;
    [System.NonSerialized] public TerrainType terrain = TerrainType.Plains;
    [System.NonSerialized] public float waterShare;
    [System.NonSerialized] public bool urban;
}

public static class GroundRegions
{
    /// Countryside regions are about this many cells across (design §2.3).
    public const float RegionSpacing = 20f;
    /// Candidate countryside seeds are tried on a lattice this coarse (cells), which is plenty at a 20 spacing.
    const int SeedLattice = 4;

    // The cell -> region map per world, re-flooded when its seeds change (runtime only).
    class CellMap { public int w, h; public int[] region; public long key; }
    static readonly Dictionary<CelestialBody, CellMap> maps = new Dictionary<CelestialBody, CellMap>();
    static readonly List<Vector2Int> nb = new List<Vector2Int>(8);

    public static void Reset() => maps.Clear();
    public static void Forget(CelestialBody b) { if (b != null) maps.Remove(b); }

    public static bool IsWater(TerrainType t)
        => t == TerrainType.Ocean || t == TerrainType.Lake || t == TerrainType.Reef || t == TerrainType.River
        || t == TerrainType.FrozenSea || t == TerrainType.MoltenRock;

    static bool IsCityBuilding(SurfaceBuildingType t)
        => t == SurfaceBuildingType.PlanetCapitol || t == SurfaceBuildingType.ColonyShipBase || t == SurfaceBuildingType.CityCenter
        || t == SurfaceBuildingType.City || t == SurfaceBuildingType.Town || t == SurfaceBuildingType.Settlement
        || t == SurfaceBuildingType.CityBlock || t == SurfaceBuildingType.PlanetaryAdministration || t == SurfaceBuildingType.Habitat;

    /// A signature of the world's seats: changes when a seat is built, moved or removed.
    public static long SeatKey(CelestialBody b)
    {
        long k = b != null && b.surface != null ? 17 + b.surface.width * 31 : 3;
        if (b?.placedBuildings == null) return k;
        foreach (var p in b.placedBuildings)
        {
            if (p == null) continue;
            if (CapitalRange.IsSeat(p.Type) || CapitalRange.IsCitySeat(p))
                k = k * 1000003 + ((int)p.Type * 7919 + p.x * 131 + p.y);
        }
        return k;
    }

    /// Cut `b` into regions (seeds, kinds, names), all held by the world's owner. The cell map is built too.
    public static List<GroundRegion> Build(CelestialBody b)
    {
        var list = new List<GroundRegion>();
        var s = b?.surface;
        // A world with no surface grid yet (built lazily) is one abstract capital district until it has one.
        if (s == null || s.tiles == null || s.width <= 0 || s.height <= 0)
        {
            list.Add(new GroundRegion { seed = Vector2Int.zero, kind = RegionKind.Capital, name = "Capital district", holder = b?.owner });
            return list;
        }

        // 1. Seats.
        PlacedBuilding capitol = null, colonyBase = null;
        var citySeats = new List<PlacedBuilding>();
        if (b.placedBuildings != null)
            foreach (var p in b.placedBuildings)
            {
                if (p == null) continue;
                if (p.Type == SurfaceBuildingType.PlanetCapitol && capitol == null) capitol = p;
                else if (p.Type == SurfaceBuildingType.ColonyShipBase && colonyBase == null) colonyBase = p;
                else if (CapitalRange.IsCitySeat(p)) citySeats.Add(p);
            }
        var seat = capitol ?? colonyBase;
        Vector2Int capCell = seat != null ? Clamp(s, new Vector2Int(seat.x, seat.y)) : FallbackCapital(s);
        list.Add(new GroundRegion { seed = capCell, kind = RegionKind.Capital, name = "Capital district", holder = b.owner });
        int city = 0;
        foreach (var p in citySeats)
        {
            var c = Clamp(s, new Vector2Int(p.x, p.y));
            if (TooClose(s, list, c, 3f)) continue;
            city++;
            list.Add(new GroundRegion { seed = c, kind = RegionKind.City, name = $"City district {city}", holder = b.owner });
        }

        // 2. Countryside, on land, RegionSpacing apart — wider on big worlds (2026-12-18 play-test: a fixed 20
        // gave an Earth-sized world over 100 regions of one defender each; this keeps it to roughly 15-25).
        float spacing = Spacing(s);
        int country = 0;
        for (int y = SeedLattice / 2; y < s.height; y += SeedLattice)
            for (int x = SeedLattice / 2; x < s.width; x += SeedLattice)
            {
                var t = s.tiles[x, y];
                if (t == null || IsWater(t.type)) continue;
                var c = new Vector2Int(x, y);
                if (TooClose(s, list, c, spacing)) continue;
                country++;
                list.Add(new GroundRegion { seed = c, kind = RegionKind.Countryside, name = $"{t.type} {country}", holder = b.owner });
            }

        maps.Remove(b);
        Analyse(b, list);
        // Name countryside by what it mostly is, not by its seed cell ("Forest 3" that was mostly grassland).
        int k = 0;
        foreach (var r in list) if (r.kind == RegionKind.Countryside) r.name = $"{r.terrain} {++k}";
        return list;
    }

    /// Countryside seed spacing in cells: RegionSpacing at least, growing with the world's cell count.
    public static float Spacing(PlanetSurface s)
        => s == null ? RegionSpacing : Mathf.Max(RegionSpacing, Mathf.Sqrt(s.width * (float)s.height / 22f));

    static Vector2Int Clamp(PlanetSurface s, Vector2Int c)
        => new Vector2Int(Mathf.Clamp(c.x, 0, s.width - 1), Mathf.Clamp(c.y, 0, s.height - 1));

    static bool TooClose(PlanetSurface s, List<GroundRegion> list, Vector2Int c, float min)
    {
        foreach (var r in list) if (SphereGrid.CellDistance(s, r.seed, c) < min) return true;
        return false;
    }

    /// No seat building: the land cell nearest the middle of the atlas (the centre of cube face 1, or the
    /// equator on a lat/long grid). Deterministic, so the same world always has the same capital.
    static Vector2Int FallbackCapital(PlanetSurface s)
    {
        var target = new Vector2Int(SphereGrid.IsCube(s) ? s.width / 3 + s.width / 6 : s.width / 2,
                                    SphereGrid.IsCube(s) ? s.height / 4 : s.height / 2);
        target = Clamp(s, target);
        Vector2Int best = target; float bestD = float.MaxValue;
        for (int y = 0; y < s.height; y += 2)
            for (int x = 0; x < s.width; x += 2)
            {
                var t = s.tiles[x, y];
                if (t == null || IsWater(t.type)) continue;
                float d = SphereGrid.CellDistance(s, target, new Vector2Int(x, y));
                if (d < bestD) { bestD = d; best = new Vector2Int(x, y); }
            }
        return best;
    }

    static long MapKey(List<GroundRegion> regions)
    {
        long k = regions.Count;
        foreach (var r in regions) k = k * 1000003 + r.seed.x * 7919 + r.seed.y;
        return k;
    }

    /// The region index of every cell (flooded from the seeds), or null on a world with no grid.
    public static int[] CellRegions(CelestialBody b, List<GroundRegion> regions)
    {
        var s = b?.surface;
        if (s == null || s.tiles == null || regions == null || regions.Count == 0) return null;
        long key = MapKey(regions);
        if (maps.TryGetValue(b, out var m) && m.key == key && m.w == s.width && m.h == s.height) return m.region;

        int w = s.width, h = s.height;
        var region = new int[w * h];
        for (int i = 0; i < region.Length; i++) region[i] = -1;
        var queue = new Queue<Vector2Int>();
        for (int r = 0; r < regions.Count; r++)
        {
            var c = regions[r].seed;
            if (c.x < 0 || c.y < 0 || c.x >= w || c.y >= h) continue;
            if (region[c.y * w + c.x] >= 0) continue;
            region[c.y * w + c.x] = r;
            queue.Enqueue(c);
        }
        // Multi-source flood over the ball: SphereGrid.Neighbours8 crosses cube seams correctly.
        while (queue.Count > 0)
        {
            var c = queue.Dequeue();
            int r = region[c.y * w + c.x];
            SphereGrid.Neighbours8(w, h, c.x, c.y, nb);
            foreach (var n in nb)
            {
                int i = n.y * w + n.x;
                if (i < 0 || i >= region.Length || region[i] >= 0) continue;
                region[i] = r;
                queue.Enqueue(n);
            }
        }
        for (int i = 0; i < region.Length; i++) if (region[i] < 0) region[i] = 0;   // unreachable cells: capital
        maps[b] = new CellMap { w = w, h = h, region = region, key = key };
        return region;
    }

    /// Region of one cell (0 = the capital when unknown).
    public static int RegionOf(CelestialBody b, List<GroundRegion> regions, int x, int y)
    {
        var map = CellRegions(b, regions);
        var s = b?.surface;
        if (map == null || s == null || x < 0 || y < 0 || x >= s.width || y >= s.height) return 0;
        return map[y * s.width + x];
    }

    /// Fill each region's cell count, dominant terrain, water share and urban flag.
    public static void Analyse(CelestialBody b, List<GroundRegion> regions)
    {
        var s = b?.surface;
        var map = CellRegions(b, regions);
        if (map == null) return;
        int types = System.Enum.GetValues(typeof(TerrainType)).Length;
        var counts = new int[regions.Count, types];
        var water = new int[regions.Count];
        foreach (var r in regions) { r.cells = 0; r.urban = false; }
        for (int y = 0; y < s.height; y++)
            for (int x = 0; x < s.width; x++)
            {
                int r = map[y * s.width + x];
                var t = s.tiles[x, y];
                if (t == null) continue;
                regions[r].cells++;
                int ti = (int)t.type;
                if (ti >= 0 && ti < types) counts[r, ti]++;
                if (IsWater(t.type)) water[r]++;
            }
        for (int r = 0; r < regions.Count; r++)
        {
            int best = -1, bestN = -1;
            for (int t = 0; t < types; t++)
            {
                if (IsWater((TerrainType)t) && water[r] * 2 < regions[r].cells) continue;   // land rules unless it is mostly sea
                if (counts[r, t] > bestN) { bestN = counts[r, t]; best = t; }
            }
            regions[r].terrain = best >= 0 ? (TerrainType)best : TerrainType.Plains;
            regions[r].waterShare = regions[r].cells > 0 ? water[r] / (float)regions[r].cells : 0f;
        }
        if (b.placedBuildings != null)
            foreach (var p in b.placedBuildings)
                if (p != null && IsCityBuilding(p.Type) && p.x >= 0 && p.y >= 0 && p.x < s.width && p.y < s.height)
                    regions[map[p.y * s.width + p.x]].urban = true;
        regions[0].urban |= regions[0].kind == RegionKind.Capital && b.cities > 0;   // a rival capital with no grown buildings
    }

    /// Great-circle distance between two regions' seeds, in cells (0 on a world with no grid).
    public static float Distance(CelestialBody b, GroundRegion a, GroundRegion c)
        => b?.surface == null ? 0f : SphereGrid.CellDistance(b.surface, a.seed, c.seed);
}
