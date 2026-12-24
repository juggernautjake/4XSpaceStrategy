using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// THE RESOURCE HIERARCHY (2026-12-23, docs/cities-resource-tree.md)
//
// A Star-Ruler-2-style export tree, but rooted at the EMPIRE TOTAL and drilling down:
//
//   Empire  (all income + stored)
//     System      (every owned body in the system, grouped)
//       Planet    (CelestialBody)
//         City    (CityLogistics.City — seat, City Center or grown settlement)
//
// Every node carries per-resource income (net, per day) and stored amounts, and a single storage
// ceiling. The numbers ROLL UP: a city's output feeds its planet's total, which feeds its system's,
// which feeds the empire's — so a mining city on a rich planet visibly feeds every total above it.
//
// Exact roll-up: each node's income is the sum of its children plus any node-local amount.
//   - A city's income = the net output of the buildings in its district (production, less on-grid power
//     draw), read straight off SurfaceOutput — the same formulas SurfaceBuildManager.TickOutput pays from.
//   - A planet's income = WorldEconomy.Of(b) net (authoritative). The part of that NOT attributable to a
//     single city's buildings — industry metal demand, terraforming upkeep, the people's drinking water,
//     and food (made vs eaten, a world-wide figure) — sits as the planet's own remainder, so the cities
//     under it always sum, with the remainder, to exactly what the planet earns.
//
// Snapshot, memoised ~1 s (like WorldEconomy.Empire). Rebuilt on demand; call Invalidate() to force it.
//
// Resource slots are a fixed array [Metal, Energy, Water, Food, Research]: the first four are the
// ResourceType ordinals, Research (slot 4) is the three pools summed. Research has income but no stock.
// ============================================================================================
public static class EconomyTree
{
    public enum Kind { Empire, System, Planet, City }

    public const int Res = 4;      // the Research slot (after the four ResourceType ordinals)
    public const int Count = 5;    // Metal, Energy, Water, Food, Research

    public static readonly string[] SlotNames = { "Metal", "Energy", "Water", "Food", "Research" };

    public class Node
    {
        public Kind kind;
        public string label;
        public bool isCapital;

        // Navigation handles (set for the kinds that can be jumped to).
        public StarSystemData system;     // System and Planet
        public CelestialBody body;         // Planet and City
        public CityLogistics.City city;    // City

        public readonly float[] income = new float[Count];   // net PER DAY (metal/energy/water/food/research)
        public readonly float[] stored = new float[Count];   // current amount held (research always 0)
        public float storageCap;                             // total storage ceiling at this node

        // People (2026-12-23): population and its net change roll up like income — a city's slice sums to its
        // planet (set directly), which sums to its system and the empire. upkeep is the gross running cost per
        // day by resource that income already nets out, surfaced so the chain shows cost as well as take-home.
        public float population;                             // people here, in Population units
        public float popGrowth;                              // net change per day, in Population units
        public float popCap;                                 // how many units this scope can hold
        public readonly float[] upkeep = new float[Count];   // gross upkeep PER DAY by resource

        public readonly List<Node> children = new List<Node>();
    }

    static Node cached;
    static float at = -1f;

    /// The current tree for the local player, memoised for about a second.
    public static Node Get()
    {
        if (cached != null && at >= 0f && Time.unscaledTime < at) return cached;
        cached = Build();
        at = Time.unscaledTime + 1f;
        return cached;
    }

    public static void Invalidate() => at = -1f;

    static Node Build()
    {
        float perDay = GameCalendar.SecondsPerDay;   // income formulas are per game-second; show it per day
        var root = new Node { kind = Kind.Empire, label = "Empire" };

        var galaxy = SystemContext.Galaxy;
        var player = FactionManager.Player;
        if (galaxy != null && galaxy.systems != null && player != null)
        {
            foreach (var sys in galaxy.systems)
            {
                if (sys == null) continue;
                Node sysNode = null;
                foreach (var b in sys.AllBodies())
                {
                    if (b == null || b.owner != player || b.placedBuildings == null) continue;
                    var planet = BuildPlanet(sys, b, perDay);
                    if (planet == null) continue;
                    if (sysNode == null)
                        sysNode = new Node { kind = Kind.System, label = sys.name, system = sys };
                    sysNode.children.Add(planet);
                }
                if (sysNode != null)
                {
                    Accumulate(sysNode);
                    root.children.Add(sysNode);
                }
            }
        }

        Accumulate(root);
        // The empire's true stockpile (CityStock totals, incl. the pre-capitol reserve) and ceiling, in case
        // orphaned stock sits outside any city ledger — authoritative over the summed children.
        for (int t = 0; t < 4; t++) root.stored[t] = CityStock.Total((ResourceType)t);
        return root;
    }

    static Node BuildPlanet(StarSystemData sys, CelestialBody b, float perDay)
    {
        var buildings = SurfaceBuildManager.On(b);
        if (buildings == null || buildings.Count == 0) return null;

        var planet = new Node { kind = Kind.Planet, label = b.name, system = sys, body = b };

        var cities = CityLogistics.CitiesOf(b);
        var cityNodes = new Dictionary<CityLogistics.City, Node>();
        foreach (var c in cities)
        {
            var cn = new Node { kind = Kind.City, label = c.Name, isCapital = c.isCapital, body = b, city = c };
            cn.storageCap = c.Storage;
            for (int t = 0; t < 4; t++) cn.stored[t] = CityStock.CityAmount(b, c, (ResourceType)t);
            cn.population = Population.OfCity(b, c);   // this city's slice of the world's people (display only; the planet holds the authoritative total)
            cityNodes[c] = cn;
        }

        // Per-building net output, bucketed into the building's city (its district, or itself if it IS a city).
        foreach (var p in buildings)
        {
            if (p == null || p.Info == null) continue;
            float energyUsed = (p.Info.powerDraw > 0f && PowerGrid.NetOf(b, p) != null) ? PowerGrid.DrawOf(b, p) : 0f;
            float m = SurfaceOutput.Metal(b, p);
            float e = SurfaceOutput.Energy(b, p) - energyUsed;
            float w = SurfaceOutput.Water(b, p);
            float r = SurfaceOutput.Research(b, p);

            CityLogistics.City home = CityLogistics.IsCity(p.Type) ? FindCity(cities, p) : CityLogistics.DistrictOf(b, p);
            if (home != null && cityNodes.TryGetValue(home, out var cn))
            {
                cn.income[0] += m; cn.income[1] += e; cn.income[2] += w; cn.income[4] += r;
            }
            // If no city owns it (a world with loose buildings and no city), it falls to the planet remainder below.
        }

        // The authoritative planet total (net, per second) from the same books the HUD reads.
        var k = WorldEconomy.Of(b);
        float planetMetal = k.metal - k.metalUpkeep;
        float planetEnergy = k.EnergyNet;
        float planetWater = k.water - k.waterUpkeep;
        float planetFood = k.FoodNet;
        float planetResearch = k.research;

        // Convert the city buckets to per-day and let the planet total ride on top; the difference (industry,
        // terraforming, drinking water, food) is the planet's own remainder so the children still sum exactly.
        foreach (var cn in cityNodes.Values)
            for (int t = 0; t < Count; t++) cn.income[t] *= perDay;

        planet.income[0] = planetMetal * perDay;
        planet.income[1] = planetEnergy * perDay;
        planet.income[2] = planetWater * perDay;
        planet.income[3] = planetFood * perDay;
        planet.income[4] = planetResearch * perDay;

        for (int t = 0; t < 4; t++) planet.stored[t] = CityStock.WorldTotal(b, (ResourceType)t);
        planet.storageCap = CityLogistics.WorldStorage(b);

        // People and running costs for this world (authoritative at the planet; the cities carry only a
        // display slice of population so they never double-count against this total).
        planet.population = b.population;
        planet.popGrowth = Population.NetPerDay(b);
        planet.popCap = Population.Capacity(b);
        planet.upkeep[0] = k.metalUpkeep * perDay;
        planet.upkeep[1] = k.energyUsed * perDay;
        planet.upkeep[2] = k.waterUpkeep * perDay;
        planet.upkeep[3] = k.foodEaten * perDay;

        foreach (var cn in cityNodes.Values) planet.children.Add(cn);
        return planet;
    }

    static CityLogistics.City FindCity(List<CityLogistics.City> cities, PlacedBuilding p)
    {
        foreach (var c in cities) if (c.building == p) return c;
        return null;
    }

    // Sum children's stored + storageCap into a parent (System / Empire). Income for System/Empire is the
    // straight sum of children; for a Planet the income is already the authoritative total (set in BuildPlanet).
    static void Accumulate(Node node)
    {
        if (node.children.Count == 0) return;
        if (node.kind != Kind.Planet)
            for (int t = 0; t < Count; t++) node.income[t] = 0f;
        for (int t = 0; t < 4; t++) node.stored[t] = 0f;
        node.storageCap = 0f;
        // Population / upkeep are set directly on Planet nodes (the authority); System and Empire sum them
        // from their children, exactly as they sum income.
        bool sumPeople = node.kind != Kind.Planet;
        if (sumPeople)
        {
            node.population = 0f; node.popGrowth = 0f; node.popCap = 0f;
            for (int t = 0; t < Count; t++) node.upkeep[t] = 0f;
        }
        foreach (var c in node.children)
        {
            if (node.kind != Kind.Planet)
                for (int t = 0; t < Count; t++) node.income[t] += c.income[t];
            for (int t = 0; t < 4; t++) node.stored[t] += c.stored[t];
            node.storageCap += c.storageCap;
            if (sumPeople)
            {
                node.population += c.population;
                node.popGrowth += c.popGrowth;
                node.popCap += c.popCap;
                for (int t = 0; t < Count; t++) node.upkeep[t] += c.upkeep[t];
            }
        }
    }
}
