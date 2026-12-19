using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// WORKFORCE — who staffs a world's buildings (2026-12-18b, docs/population.md)
//
// Not to be confused with SurfaceLabor, which is CONSTRUCTION crews (the "Labor" a build ties up while it
// goes up). This is the people who run a building once it stands.
//
//   workforce   = population x WorkforceShare (0.7)
//   jobs        = per building, PopulationRules.JobsPerTile x tiles (0 for housing, storage, relays...)
//   farms first = workers fill farm jobs before anything else, so a short-handed world goes hungry last
//                 (a famine that shrinks the workforce that grows the food would be a death spiral)
//   staffed     = workers / jobs, 0..1, per tier (farms; everything else) — the same for every building of
//                 that tier on the world, so it is one number to read, not a puzzle
//   output      = Lerp(AutomatedOutput, staffedYield, staffed), where staffedYield is the world's
//                 HabitabilityYield (never below AutomatedOutput). Farms use 1 instead: habitability
//                 already shapes food through subsistence and the Fertile index.
//
// Derived, never stored; memoized per (world, frame, population, building count) because SurfaceOutput
// asks once per building per tick and the audit changes population inside one frame.
// ============================================================================================
public static class Workforce
{
    public struct Staff
    {
        public float workers;      // population units who work
        public float foodJobs;     // farm jobs
        public float otherJobs;    // every other job
        public float foodStaffed;  // 0..1
        public float otherStaffed; // 0..1
        public float Jobs => foodJobs + otherJobs;
        /// Workers with no job: 0 when the world is short-handed.
        public float Idle => Mathf.Max(0f, workers - Jobs);
        /// Share of all jobs filled.
        public float Overall => Jobs <= 0.0001f ? 1f : Mathf.Clamp01(workers / Jobs);
    }

    struct Memo { public int frame, pop, count; public Staff staff; }
    static readonly Dictionary<CelestialBody, Memo> memo = new Dictionary<CelestialBody, Memo>();

    public static void Reset() => memo.Clear();

    public static bool IsFoodJob(PlacedBuilding p) => p != null && p.Type == SurfaceBuildingType.Farm;

    public static Staff Of(CelestialBody b)
    {
        if (b == null) return default;
        int count = b.placedBuildings != null ? b.placedBuildings.Count : 0;
        if (memo.TryGetValue(b, out var m) && m.frame == Time.frameCount && m.pop == b.population && m.count == count)
            return m.staff;

        var s = new Staff { workers = Mathf.Max(0, b.population) * PopulationRules.WorkforceShare };
        if (b.placedBuildings != null)
            foreach (var p in b.placedBuildings)
            {
                if (p == null) continue;
                float j = PopulationRules.Jobs(p);
                if (j <= 0f) continue;
                if (IsFoodJob(p)) s.foodJobs += j; else s.otherJobs += j;
            }
        s.foodStaffed = s.foodJobs <= 0.0001f ? 1f : Mathf.Clamp01(s.workers / s.foodJobs);
        float left = Mathf.Max(0f, s.workers - s.foodJobs);
        s.otherStaffed = s.otherJobs <= 0.0001f ? 1f : Mathf.Clamp01(left / s.otherJobs);

        memo[b] = new Memo { frame = Time.frameCount, pop = b.population, count = count, staff = s };
        return s;
    }

    /// 0..1: how staffed this building is (1 for an automated class).
    public static float StaffedOf(CelestialBody b, PlacedBuilding p)
    {
        if (p == null || PopulationRules.Jobs(p) <= 0f) return 1f;
        var s = Of(b);
        return IsFoodJob(p) ? s.foodStaffed : s.otherStaffed;
    }

    /// What a fully staffed building yields on this world: its habitability yield, never below automated.
    public static float StaffedYield(CelestialBody b)
        => Mathf.Max(PopulationRules.AutomatedOutput, HabitabilityYield.Mult(b));

    /// The production multiplier for one building: staffing x habitability. 1 for an automated class.
    /// Replaces the bare HabitabilityYield.Mult in SurfaceOutput.Run / Energy.
    public static float OutputMult(CelestialBody b, PlacedBuilding p)
    {
        if (p == null || PopulationRules.Jobs(p) <= 0f) return 1f;
        float full = IsFoodJob(p) ? 1f : StaffedYield(b);
        return Mathf.Lerp(PopulationRules.AutomatedOutput, full, StaffedOf(b, p));
    }

    /// "Workers 6.1M of 7.0M jobs · farms 100%, other 74%" for the world's info.
    public static string Line(CelestialBody b)
    {
        var s = Of(b);
        if (s.Jobs <= 0.0001f) return $"{Population.ShortF(s.workers)} workers, no jobs yet";
        string hex(float v) => v >= 0.999f ? "#5AD88C" : v >= 0.6f ? "#FFBF4D" : "#FF6659";
        string text = $"{Population.ShortF(s.workers)} workers for {Population.ShortF(s.Jobs)} jobs";
        if (s.foodJobs > 0f) text += $" · farms <color={hex(s.foodStaffed)}>{s.foodStaffed * 100f:0}%</color>";
        if (s.otherJobs > 0f) text += $" · other <color={hex(s.otherStaffed)}>{s.otherStaffed * 100f:0}%</color>";
        if (s.Idle > 0.05f) text += $" · <color=#9FB4C8>{Population.ShortF(s.Idle)} idle</color>";
        return text;
    }

    /// One sentence on what staffing does, for tooltips.
    public static string Explain()
        => $"Buildings that make things need workers ({PopulationRules.WorkforceShare * 100f:0}% of people work). " +
           $"Farms are staffed first. An unstaffed building runs automated at x{PopulationRules.AutomatedOutput:0.0}; " +
           "a staffed one at the world's habitability yield. Housing, storage, roads and relays need no staff.";
}
