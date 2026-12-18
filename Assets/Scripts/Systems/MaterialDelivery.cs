using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// MATERIAL DELIVERY (2026-12-09, outline §1 and §7)
//
// "Every resource is an item that must be stored then moved." "Local labor/construction vehicles moving
// materials from storage to build sites." "Labor vehicles deliver materials to construction sites once a
// build order is placed."
//
// So a surface build job now has two phases:
//   1. HAULING — the materials travel from the nearest STORAGE POINT on the world (the capitol or colony
//      base, a Storage Depot / Facility, a Logistics Hub, or a grown settlement) to the site. Distance is
//      the Chebyshev tile distance to the site's nearest cell. Vehicles cover DesignBalance roadHaulSpeed
//      tiles a day when a road runs within a tile of the site AND of the source and those roads are one
//      connected network (2026-12-14: RoadConnects), otherwise offRoadHaulSpeed.
//      Short of Labor the haul is slower (BuildScaling.TimeFactorFor), never stopped.
//   2. BUILDING — exactly as before (Labor, Industry, roads' build-speed bonus).
// The job's ETA includes the haul, and the queue reads "materials arriving in ~3 days from the Capitol".
//
// Dev Mode skips it (the instant-build path sets the job's elapsed past its duration and completes it).
// Queue jobs are not saved (they are refunded on load), so nothing here is persisted.
//
// 2026-12-14 (transport plan, CityFreight): the stock is really in cities now. The job paid at its site
// (PlayerEconomy.SpendAt); what its own city held is hauled locally as above; what OTHER CITIES on this
// world held is on the road as CityFreight shipments, and the job is not delivered until the last one
// arrives (deliveryLeft = max(local haul, freight days)); what came from OTHER WORLDS (job.importShare) is
// an import, importDays x that share, as before. The old "share of the empire pool this world can reach"
// estimate (CityLogistics.ReachableShare) is no longer used for this.
// ============================================================================================
public static class MaterialDelivery
{
    public static bool IsStoragePoint(SurfaceBuildingType t)
        => CapitalRange.IsSeat(t) || CityGrowth.IsSettlement(t) || t == SurfaceBuildingType.CityCenter
        || t == SurfaceBuildingType.StorageDepot || t == SurfaceBuildingType.StorageFacility
        || t == SurfaceBuildingType.LogisticsHub;

    static bool RoadNear(CelestialBody b, List<Vector2Int> cells, HashSet<Vector2Int> roads)
    {
        foreach (var c in cells)
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                    if (roads.Contains(Near(c, dx, dy))) return true;
        return false;
    }

    // SAME NETWORK (2026-12-14). `byRoad` used to ask only "is there a road near the source" and "is there a
    // road near the site" — two unconnected stubs on opposite sides of the world counted as a road haul.
    // Now the roads touching the source are walked (4-neighbour, the same adjacency CityLogistics uses for
    // its networks) and the haul is by road only if that walk reaches a road touching the site. CityLogistics'
    // own walk is private and groups CITIES, not arbitrary sites, so this is a small local copy.
    static readonly Vector2Int[] RoadDirs = { new Vector2Int(1, 0), new Vector2Int(-1, 0), new Vector2Int(0, 1), new Vector2Int(0, -1) };

    // A CUBE-SPHERE world (2026-12-18): the walks and the "within one tile" rings go round face seams
    // (SphereGrid.Offset / Step) and the haul distance is measured along the ball. Set by Plan for the
    // world being planned; null on lat/long, where everything is exactly as before.
    static PlanetSurface gridSurf;
    static readonly int[] RoadK = { 0, 2, 1, 3 };   // RoadDirs as SphereGrid directions

    static Vector2Int Near(Vector2Int c, int dx, int dy)
    {
        if (gridSurf != null && SphereGrid.Valid(gridSurf, c.x, c.y)
            && SphereGrid.Offset(gridSurf, c.x, c.y, dx, dy, out int nx, out int ny)) return new Vector2Int(nx, ny);
        return new Vector2Int(c.x + dx, c.y + dy);
    }

    static bool RoadConnects(List<Vector2Int> from, List<Vector2Int> to, HashSet<Vector2Int> roads)
    {
        // Road tiles "near" a footprint: within one tile, diagonals included (as RoadNear).
        var goal = new HashSet<Vector2Int>();
        foreach (var c in to)
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    var n = Near(c, dx, dy);
                    if (roads.Contains(n)) goal.Add(n);
                }
        if (goal.Count == 0) return false;

        var seen = new HashSet<Vector2Int>();
        var q = new Queue<Vector2Int>();
        foreach (var c in from)
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    var n = Near(c, dx, dy);
                    if (roads.Contains(n) && seen.Add(n)) q.Enqueue(n);
                }
        while (q.Count > 0)
        {
            var cur = q.Dequeue();
            if (goal.Contains(cur)) return true;
            for (int k = 0; k < 4; k++)
            {
                var n = gridSurf != null ? SurfGrid.Nb(gridSurf, cur, RoadK[k]) : cur + RoadDirs[k];
                if (roads.Contains(n) && seen.Add(n)) q.Enqueue(n);
            }
        }
        return false;
    }

    /// Work out how long this job's haul takes (once, when it first ticks).
    static void Plan(CelestialBody b, SurfaceBuildJob job)
    {
        job.deliveryLeft = 0f;
        if (b == null || job.cells == null || job.cells.Count == 0 || GameMode.DevMode) return;

        gridSurf = SphereGrid.IsCube(b.surface) ? b.surface : null;
        var roads = new HashSet<Vector2Int>();
        PlacedBuilding best = null; int bestD = int.MaxValue; List<Vector2Int> bestCells = null;
        foreach (var p in SurfaceBuildManager.On(b))
        {
            if (p == null) continue;
            var cells = SurfaceBuildingDatabase.Footprint(p);
            if (CityFreight.IsRoad(p.Type)) { foreach (var c in cells) roads.Add(c); continue; }
            if (!IsStoragePoint(p.Type)) continue;
            int d = int.MaxValue;
            if (gridSurf != null)
                foreach (var s in job.cells) { int cd = CityLogistics.CubeDist(gridSurf, cells, s); if (cd < d) d = cd; }
            else
            foreach (var c in cells)
                foreach (var s in job.cells)
                {
                    int cd = Mathf.Max(Mathf.Abs(c.x - s.x), Mathf.Abs(c.y - s.y));
                    if (cd < d) d = cd;
                }
            if (d < bestD) { bestD = d; best = p; bestCells = cells; }
        }
        var bal = DesignBalance.Current;
        float days = 0f;
        string from = best?.Info?.name;
        if (best != null && bestD > 1)
        {
            // 2026-12-14: the two ends must be on the SAME road network, not merely each near some road.
            bool byRoad = roads.Count > 0 && RoadNear(b, job.cells, roads) && RoadNear(b, bestCells, roads)
                          && RoadConnects(bestCells, job.cells, roads);
            float speed = byRoad ? bal.roadHaulSpeed : bal.offRoadHaulSpeed;
            days = Mathf.Min(bal.maxHaulDays, bestD / Mathf.Max(0.1f, speed));
            from = $"{best.Info?.name ?? "storage"}, {bestD} tiles{(byRoad ? " by road" : " overland")}";
        }

        // IMPORTS (2026-12-14): the share of the job's materials that came out of OTHER WORLDS' cities
        // (CityFreight.Dispatch sets it from the spend's receipt) is shipped in — up to importDays more, in
        // proportion. Materials from this world's other cities are real shipments (CityFreight) instead.
        if (job.metalPaid + job.energyPaid > 0f)
        {
            float shortFrac = Mathf.Clamp01(job.importShare);
            if (shortFrac > 0.01f)
            {
                // Cargo Haulers: bulk freighters bring imports in a quarter sooner.
                float importMult = TechManager.IsResearched("SO_CARGO") ? 0.75f : 1f;
                days += bal.importDays * importMult * shortFrac;
                from = (from == null ? "" : from + "; ") + $"{shortFrac * 100f:0}% imported from other worlds";
            }
        }
        // Freight from this world's other cities (2026-12-14).
        string freight = CityFreight.SourcesOf(job);
        if (freight != null) from = (from == null ? "" : from + "; ") + "shipping from " + freight;
        job.localLeft = days;
        job.deliveryLeft = Mathf.Max(days, CityFreight.PendingDays(job));
        job.deliveryFrom = from;
    }

    public static void Advance(CelestialBody b, SurfaceBuildJob job, float dt)
    {
        if (job.deliveryLeft < 0f) Plan(b, job);
        // 2026-12-14: the local haul counts down on its own; the job stays undelivered while any of its
        // shipments from other cities is still on the road (CityFreight ticks those on the game clock).
        job.localLeft = Mathf.Max(0f, job.localLeft - dt);
        float freight = CityFreight.PendingDays(job);
        job.deliveryLeft = Mathf.Max(job.localLeft, freight);
        if (job.deliveryLeft <= 0f) job.deliveryLeft = 0f;
    }

    public static float DaysLeft(CelestialBody b, SurfaceBuildJob job)
    {
        if (job == null) return 0f;
        if (job.deliveryLeft < 0f) Plan(b, job);
        return Mathf.Max(0f, Mathf.Max(job.deliveryLeft, CityFreight.PendingDays(job)));
    }
}
