using System.Collections.Generic;
using System.Text;
using UnityEngine;

// ============================================================================================
// POPULATION AUDIT (2026-12-18b, docs/population.md)
//
// PopulationAudit.Report(days) logs, so the balance of PopulationRules is visible without playing:
//
//   1. A MODEL WORLD (size 16, siting 85%, satisfaction 70, no power or synergy effects) settled two ways —
//      a colony ship's beachhead and a homeworld — at habitabilities 45 / 55 / 70 / 85 / 100%, simulated
//      day by day with the same rules ColonyManager runs: births, the three ceilings, food, starvation,
//      overcrowding, staffing (farms first) and the staffed output curve. It builds on a fixed plan:
//        day 0   seat, a 3-tile farm, a 4-tile mine, a 2-tile lab, a 4-tile geothermal plant, a 3-tile factory
//        day 60  2 tiles of housing        day 180  2 more tiles of housing
//        day 365 2 more tiles of housing, a second 3-tile farm and a second 4-tile mine
//      Rows at days 0, 30, 90, 180, 365 and the last day: people, ceiling (and which binds), food ratio,
//      workers / jobs, staffing, the output multiplier, metal and research per day, net growth per day.
//   2. YOUR WORLDS, if a game is running: the real figures from the live code for each settled world.
//
// The model mirrors the live formulas through their shared pieces (PopulationRules, Population.*For,
// Carrying.LandCapFor / CityCap constants, Satisfaction.GrowthMultiplierFor, HabitabilityYield.ForRating,
// BuildScaling.OutputMultiplier). If a formula in Population.BirthRate or Workforce changes, change Step.
// ============================================================================================
public static class PopulationAudit
{
    const int Size = 16;
    const float Siting = 0.85f;
    const float Sat = 70f;

    class Bld { public SurfaceBuildingType type; public int tiles; }

    class Model
    {
        public float hab;
        public float pop;
        public readonly List<Bld> b = new List<Bld>();
    }

    public static void Report(int days = 720)
    {
        days = Mathf.Max(30, days);
        var sb = new StringBuilder();
        sb.AppendLine($"=== POPULATION AUDIT — model world (size {Size}, siting {Siting * 100f:0}%, satisfaction {Sat:0}, tech level {EmpireTech.Level}), {days} days ===");
        sb.AppendLine($"Rules: workforce {PopulationRules.WorkforceShare * 100f:0}% · automated x{PopulationRules.AutomatedOutput:0.00} · growth scale {PopulationRules.GrowthScale} · " +
                      $"jobs/tile farm {PopulationRules.JobsFarm} mine {PopulationRules.JobsMine} lab {PopulationRules.JobsResearch} factory {PopulationRules.JobsFactory} thermal {PopulationRules.JobsThermal}");
        sb.AppendLine("pop/cap in units (1 = 100,000 people). food = supply / need. staff = filled share of non-farm jobs. out = their output multiplier.");

        foreach (bool home in new[] { false, true })
        {
            sb.AppendLine();
            sb.AppendLine(home ? "--- HOMEWORLD (starts at the species baseline, Planet Capitol) ---"
                               : "--- COLONY (colony ship beachhead, grounded hull as the seat) ---");
            sb.AppendLine(" hab  day |   pop   cap  bound |  food | workers/jobs | farms staff |  out  | metal/d  res/d | net/day");
            foreach (float hab in new[] { 45f, 55f, 70f, 85f, 100f })
            {
                var m = new Model { hab = hab, pop = home ? Population.HomeStart(SpeciesManager.Current)
                                                           : Population.ColonyStart(null, SpeciesManager.Current) + Size * PopulationRules.ColonySizeBonus };
                m.pop = Mathf.Round(m.pop);
                m.b.Add(new Bld { type = home ? SurfaceBuildingType.PlanetCapitol : SurfaceBuildingType.ColonyShipBase, tiles = 1 });
                Add(m, SurfaceBuildingType.Farm, 3);
                Add(m, SurfaceBuildingType.Mine, 4);
                Add(m, SurfaceBuildingType.ResearchOutpost, 2);
                Add(m, SurfaceBuildingType.GeothermalPlant, 4);
                Add(m, SurfaceBuildingType.Factory, 3);

                for (int d = 0; d <= days; d++)
                {
                    if (d == 60 || d == 180) Add(m, home ? SurfaceBuildingType.CityBlock : SurfaceBuildingType.Habitat, 2);
                    if (d == 365)
                    {
                        Add(m, home ? SurfaceBuildingType.CityBlock : SurfaceBuildingType.Habitat, 2);
                        Add(m, SurfaceBuildingType.Farm, 3);
                        Add(m, SurfaceBuildingType.Mine, 4);
                    }
                    var r = Step(m);
                    if (d == 0 || d == 30 || d == 90 || d == 180 || d == 365 || d == days)
                        sb.AppendLine($"{hab,4:0}% {d,4} | {m.pop,5:0} {r.cap,5} {r.bound,-6} | {r.food,5:0.00} | {r.workers,5:0.0}/{r.jobs,5:0.0}  | {r.farmStaff * 100f,4:0}% {r.staff * 100f,4:0}% | x{r.outMult:0.00} | {r.metal,6:0.0} {r.research,6:0.00} | {r.net,7:+0.000;-0.000}");
                    m.pop = Mathf.Max(0f, m.pop + r.net);
                }
            }
        }

        LiveWorlds(sb);
        Debug.Log(sb.ToString());
    }

    static void Add(Model m, SurfaceBuildingType t, int tiles) => m.b.Add(new Bld { type = t, tiles = tiles });

    struct Result
    {
        public int cap; public string bound;
        public float food, workers, jobs, farmStaff, staff, outMult, metal, research, net;
    }

    /// One day on the model world. Mirrors Population.BirthRate / DeclineParts, Carrying and Workforce.
    static Result Step(Model m)
    {
        var r = new Result();
        var species = SpeciesManager.Current;
        float live = Population.LiveabilityOf(m.hab);
        int pop = Mathf.RoundToInt(m.pop);

        // ---- staffing (Workforce.Of) ----
        float foodJobs = 0f, otherJobs = 0f;
        foreach (var x in m.b)
        {
            float j = PopulationRules.JobsFor(SurfaceBuildingDatabase.Get(x.type), x.tiles);
            if (x.type == SurfaceBuildingType.Farm) foodJobs += j; else otherJobs += j;
        }
        r.workers = pop * PopulationRules.WorkforceShare;
        r.jobs = foodJobs + otherJobs;
        r.farmStaff = foodJobs <= 0f ? 1f : Mathf.Clamp01(r.workers / foodJobs);
        r.staff = otherJobs <= 0f ? 1f : Mathf.Clamp01(Mathf.Max(0f, r.workers - foodJobs) / otherJobs);
        float hy = pop > 0 ? HabitabilityYield.ForRating(m.hab) : 1f;
        float staffedYield = Mathf.Max(PopulationRules.AutomatedOutput, hy);
        r.outMult = Mathf.Lerp(PopulationRules.AutomatedOutput, staffedYield, r.staff);
        float farmMult = Mathf.Lerp(PopulationRules.AutomatedOutput, 1f, r.farmStaff);

        // ---- food, housing, land, infrastructure, output ----
        float supply = Mathf.Lerp(2f, 18f, live);
        int housing = Carrying.Landless;
        float infra = 0f;
        foreach (var x in m.b)
        {
            var info = SurfaceBuildingDatabase.Get(x.type);
            bool drawn = info.drawMode != BuildDrawMode.Fixed;
            float size = drawn ? BuildScaling.OutputMultiplier(x.tiles) : 1f;
            float sited = (info.index != SurfaceIndexKind.None ? Siting : 1f) * size;
            if (x.type == SurfaceBuildingType.Farm) supply += Carrying.FoodPerFarm * sited * farmMult;
            infra += info.popGrowthPerSec * sited;
            housing += Mathf.RoundToInt(HousingBase(x.type) * size * Carrying.DensityTolerance(species) * Carrying.DensityTechMult());
            if (PopulationRules.JobsPerTile(info) > 0f && x.type != SurfaceBuildingType.Farm)
            {
                r.metal += info.metalPerSec * sited * r.outMult * TechEffects.OreYieldMult;
                r.research += info.researchPerSec * sited * r.outMult * TechEffects.ResearchRateMult;
            }
        }
        supply *= Carrying.FarmTechMult();
        float appetite = Carrying.Appetite(species);
        int foodCap = Mathf.RoundToInt(supply / appetite);
        int land = Carrying.LandCapFor(Size, live);
        r.cap = land; r.bound = "land";
        if (housing < r.cap) { r.cap = housing; r.bound = "house"; }
        if (foodCap < r.cap) { r.cap = foodCap; r.bound = "food"; }
        r.cap = Mathf.Max(1, r.cap);
        r.food = pop > 0 ? supply / (pop * appetite) : 99f;

        // ---- births (Population.BirthRate) ----
        float births = 0f;
        if (pop < r.cap && live > 0f && r.food >= 1f)
        {
            float room = Mathf.Pow(Mathf.Clamp01(1f - (float)pop / r.cap), PopulationRules.CrowdingExponent);
            births = infra * Satisfaction.GrowthMultiplierFor(Sat) * Population.HabGrowthFactorFor(m.hab)
                   * Population.FoodGrowthFactor(r.food) * room * Population.FertilityFactor(species) * PopulationRules.GrowthScale;
        }
        // ---- losses (Population.DeclineParts; no bombardment or thirst in the model) ----
        float losses = 0f;
        if (r.food < 1f && 1f - r.food > 0.05f) losses += pop * (1f - r.food) * PopulationRules.StarvationPerDay;
        if (m.hab < Colony.FoundThreshold) losses += pop * PopulationRules.HostilePerDay;
        if (pop > r.cap) losses += (pop - r.cap) * PopulationRules.OvercrowdPerDay;
        r.net = births - losses;
        return r;
    }

    /// Carrying.CityCap's base figures, before size and density.
    static float HousingBase(SurfaceBuildingType t)
    {
        switch (t)
        {
            case SurfaceBuildingType.PlanetCapitol: return 40f;
            case SurfaceBuildingType.ColonyShipBase: return 10f;
            case SurfaceBuildingType.Habitat: return 30f;
            case SurfaceBuildingType.CityBlock: return 42f;
            default: return 0f;
        }
    }

    static void LiveWorlds(StringBuilder sb)
    {
        if (SystemContext.Galaxy == null) return;
        sb.AppendLine();
        sb.AppendLine("--- YOUR WORLDS (live) ---");
        sb.AppendLine(" world                 hab |   pop   cap  bound   | food  | workforce                                  | yield | net/day | migration");
        foreach (var b in SystemContext.AllBodies())
        {
            if (b == null || b.owner != FactionManager.Player || !b.settled) continue;
            Carrying.Limit(b, out PopLimit bound);
            string name = b.name.Length > 20 ? b.name.Substring(0, 20) : b.name;
            string wf = StripTags(Workforce.Line(b));
            if (wf.Length > 42) wf = wf.Substring(0, 42);
            sb.AppendLine($" {name,-20} {b.habitability,4:0}% | {b.population,5} {Population.Capacity(b),5} {bound,-7} | {Mathf.Min(9.99f, Carrying.FoodRatio(b)),5:0.00} | {wf,-42} | x{Workforce.StaffedYield(b):0.00} | {Population.NetPerDay(b),7:0.000} | {Migration.NetPerDay(b),7:0.000}");
        }
    }

    static string StripTags(string s) => System.Text.RegularExpressions.Regex.Replace(s ?? "", "<[^>]+>", "");
}
