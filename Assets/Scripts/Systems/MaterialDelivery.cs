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
//      tiles a day when a road runs within a tile of the site AND of the source (the road network carries
//      them), otherwise offRoadHaulSpeed. A job with no Labor granted hauls nothing (no crews, no trucks).
//   2. BUILDING — exactly as before (Labor, Industry, roads' build-speed bonus).
// The job's ETA includes the haul, and the queue reads "materials arriving in ~3 days from the Capitol".
//
// Dev Mode skips it (the instant-build path sets the job's elapsed past its duration and completes it).
// A world with no storage point at all (a fresh landing) hauls from the job's own site: nothing to wait for.
// Queue jobs are not saved (they are refunded on load), so nothing here is persisted.
// ============================================================================================
public static class MaterialDelivery
{
    public static bool IsStoragePoint(SurfaceBuildingType t)
        => CapitalRange.IsSeat(t) || CityGrowth.IsSettlement(t)
        || t == SurfaceBuildingType.StorageDepot || t == SurfaceBuildingType.StorageFacility
        || t == SurfaceBuildingType.LogisticsHub;

    static bool RoadNear(CelestialBody b, List<Vector2Int> cells, HashSet<Vector2Int> roads)
    {
        foreach (var c in cells)
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                    if (roads.Contains(new Vector2Int(c.x + dx, c.y + dy))) return true;
        return false;
    }

    /// Work out how long this job's haul takes (once, when it first ticks).
    static void Plan(CelestialBody b, SurfaceBuildJob job)
    {
        job.deliveryLeft = 0f;
        if (b == null || job.cells == null || job.cells.Count == 0 || GameMode.DevMode) return;

        var roads = new HashSet<Vector2Int>();
        PlacedBuilding best = null; int bestD = int.MaxValue; List<Vector2Int> bestCells = null;
        foreach (var p in SurfaceBuildManager.On(b))
        {
            if (p == null) continue;
            var cells = SurfaceBuildingDatabase.Footprint(p);
            if (p.Type == SurfaceBuildingType.Road) { foreach (var c in cells) roads.Add(c); continue; }
            if (!IsStoragePoint(p.Type)) continue;
            int d = int.MaxValue;
            foreach (var c in cells)
                foreach (var s in job.cells)
                {
                    int cd = Mathf.Max(Mathf.Abs(c.x - s.x), Mathf.Abs(c.y - s.y));
                    if (cd < d) d = cd;
                }
            if (d < bestD) { bestD = d; best = p; bestCells = cells; }
        }
        if (best == null || bestD <= 1) { job.deliveryFrom = best?.Info?.name; return; }   // next door: carried by hand

        var bal = DesignBalance.Current;
        bool byRoad = roads.Count > 0 && RoadNear(b, job.cells, roads) && RoadNear(b, bestCells, roads);
        float speed = byRoad ? bal.roadHaulSpeed : bal.offRoadHaulSpeed;
        job.deliveryLeft = Mathf.Min(bal.maxHaulDays, bestD / Mathf.Max(0.1f, speed));
        job.deliveryFrom = $"{best.Info?.name ?? "storage"}, {bestD} tiles{(byRoad ? " by road" : " overland")}";
    }

    public static void Advance(CelestialBody b, SurfaceBuildJob job, float dt)
    {
        if (job.deliveryLeft < 0f) Plan(b, job);
        if (job.deliveryLeft <= 0f) { job.deliveryLeft = 0f; return; }
        job.deliveryLeft = Mathf.Max(0f, job.deliveryLeft - dt);
    }

    public static float DaysLeft(CelestialBody b, SurfaceBuildJob job)
    {
        if (job == null) return 0f;
        if (job.deliveryLeft < 0f) Plan(b, job);
        return Mathf.Max(0f, job.deliveryLeft);
    }
}
