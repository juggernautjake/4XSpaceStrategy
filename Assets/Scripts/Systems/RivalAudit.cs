using System.Collections.Generic;
using System.Reflection;
using System.Text;
using UnityEngine;

// ============================================================================================
// RIVAL AUDIT (2026-12-19, docs/rival-ai.md) — dev report and headless fast-forward for the rival empires
//
//   RivalAudit.Report()          -> text (also logged): per empire its profile (economy / aggression levels,
//                                   race, temperament), worlds, population, ships by role, current goal and
//                                   plan numbers, and its last decisions (RivalStrategy's log).
//   RivalAudit.Simulate(days)    -> fast-forwards the RIVALS ONLY by `days` game days in one call, then
//                                   returns Report(). One-day steps of: the calendar, FactionResearch,
//                                   FactionAI (growth + expansion clock), RivalStrategy (budget, colony ships,
//                                   scouts, fleet, stations, posts), RivalTactics.TickDays (war-bands,
//                                   conquest), and rival ships' travel. NOT simulated: combat (CombatManager
//                                   runs per frame), the player's economy, rival surface development
//                                   (RivalFleets.Develop's building placement, the expensive part). So it
//                                   answers "how fast do they expand and arm", not "who wins the fights".
//                                   Run it on a fresh game in Dev Mode; the save you are in is changed.
//
// Real-time alternative: TimeControl.Set(TimeControl.Max) (5x = 5 game days a second; five years is about
// six minutes), then RivalAudit.Report(). The System Summary's civ line in Dev Mode also shows each
// empire's profile (FactionAI.Describe).
//
// Targets on Normal/Normal at five years (docs/rival-ai.md): 3-6 worlds, 10-25 warships, 1-2 survey
// ships, a colony ship now and then per rival; more on Hard.
// ============================================================================================
public static class RivalAudit
{
    public static string Report()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"=== RIVAL AUDIT · {GameCalendar.Stamp()} (day {GameCalendar.TotalDays:0}) ===");
        var um = UnitManager.Instance;
        int totalUnits = 0;
        if (um != null) foreach (var u in um.Units) if (u != null && !u.IsDestroyed) totalUnits++;
        foreach (var f in FactionManager.All)
        {
            if (f == null) continue;
            var prof = FactionAI.ProfileFor(f);
            int worlds = 0, pop = 0, cities = 0;
            foreach (var b in SystemContext.AllBodies())
                if (b != null && b.owner == f && b.settled) { worlds++; pop += b.population; cities += b.cities; }
            var roles = new Dictionary<RivalStrategy.Role, int>();
            var classes = new Dictionary<UnitType, int>();
            int supplyLow = 0, raiding = 0;
            if (um != null)
                foreach (var u in um.Units)
                {
                    if (u == null || u.owner != f || u.IsDestroyed) continue;
                    var r = RivalStrategy.RoleOf(u);
                    roles.TryGetValue(r, out int n); roles[r] = n + 1;
                    classes.TryGetValue(u.type, out int k); classes[u.type] = k + 1;
                    if (FleetSupply.NeedsResupply(u)) supplyLow++;
                    if (RivalTactics.RaidOf(u) != null) raiding++;
                }
            string Roles(RivalStrategy.Role r) => roles.TryGetValue(r, out int v) ? v.ToString() : "0";
            var cls = new List<string>();
            foreach (var kv in classes) cls.Add($"{UnitDatabase.Get(kv.Key).name} {kv.Value}");

            if (f == FactionManager.Player)
            {
                sb.AppendLine($"\n{f.name} (player): worlds {worlds}, pop {pop}, ships {Roles(RivalStrategy.Role.War)} war / " +
                              $"{Roles(RivalStrategy.Role.Colony)} colony / {Roles(RivalStrategy.Role.Scout)} survey / {Roles(RivalStrategy.Role.Station)} stations");
                continue;
            }
            if (prof == null) { sb.AppendLine($"\n{f.name}: not in this game"); continue; }
            var sp = SpeciesDatabase.Get(prof.speciesIndex);
            sb.AppendLine($"\n{f.name} ({f.relation}) · {sp.name}, {prof.temperament} · {AIDifficulty.ProfileLine(f)}");
            sb.AppendLine($"  worlds {worlds}/{FactionAI.MaxWorlds(f)}, pop {pop}, cities {cities} · expansionism {prof.expansionism:0.00}, " +
                          $"hardiness {prof.hardiness:0}%, next colony clock {prof.expandCooldown:0} days");
            sb.AppendLine($"  ships: {Roles(RivalStrategy.Role.War)} war, {Roles(RivalStrategy.Role.Colony)} colony, " +
                          $"{Roles(RivalStrategy.Role.Scout)} survey, {Roles(RivalStrategy.Role.Station)} stations · " +
                          $"{raiding} raiding, {supplyLow} need resupply");
            if (cls.Count > 0) sb.AppendLine("  classes: " + string.Join(", ", cls));
            sb.AppendLine("  " + RivalStrategy.Describe(f, out string decisions));
            sb.AppendLine("  last decisions:");
            sb.AppendLine(decisions);
        }
        sb.AppendLine($"\nTotal units in the galaxy: {totalUnits}");
        string text = sb.ToString();
        Debug.Log(text);
        return text;
    }

    // Reflection onto UnitManager's own travel step, so the fast-forward moves ships by exactly the rules
    // the game does (FTL, sublight, arrival docking). Dev-only; if the methods are renamed the sim warns and
    // ships simply stay where they are.
    static MethodInfo travelM, startNextM;

    public static string Simulate(float days)
    {
        var um = UnitManager.Instance;
        if (um == null || SystemContext.Galaxy == null) return "RivalAudit.Simulate: no game running.";
        const BindingFlags Flags = BindingFlags.NonPublic | BindingFlags.Instance;
        if (travelM == null) travelM = typeof(UnitManager).GetMethod("Travel", Flags);
        if (startNextM == null) startNextM = typeof(UnitManager).GetMethod("StartNext", Flags);
        if (travelM == null || startNextM == null) Debug.LogWarning("RivalAudit.Simulate: UnitManager travel methods not found; ships will not move.");

        float wasScale = TimeControl.Current;   // display units: round-trips through TimeControl.Set below
        TimeControl.Pause();   // nothing else advances while the clocks are driven by hand
        var sw = System.Diagnostics.Stopwatch.StartNew();
        const float Step = 1f;
        var args1 = new object[1];
        var args2 = new object[2];
        var moving = new List<Unit>();
        for (float t = 0f; t < days; t += Step)
        {
            GameCalendar.SetTotalDays(GameCalendar.TotalDays + Step);
            FactionResearch.Tick(Step);
            FactionAI.Step(Step);
            RivalStrategy.Tick(Step, 99);
            RivalTactics.TickDays(Step);

            if (travelM == null) continue;
            moving.Clear();
            foreach (var u in um.Units)
                if (u != null && !u.IsDestroyed && u.owner != null && u.owner != FactionManager.Player) moving.Add(u);
            foreach (var u in moving)
            {
                if (u.status == UnitStatus.Traveling) { args2[0] = u; args2[1] = Step; travelM.Invoke(um, args2); }
                else if (u.status == UnitStatus.Idle && u.orders.Count > 0) { args1[0] = u; startNextM.Invoke(um, args1); }
            }
        }
        CoreSystemsTicker.ResetClock();   // the calendar jumped; the daily systems must not pay it out again
        um.NotifyUnitsChanged();
        if (wasScale > 0.001f) TimeControl.Set(wasScale);
        Debug.Log($"RivalAudit.Simulate: {days:0} days in {sw.ElapsedMilliseconds} ms (rivals only; no combat).");
        return Report();
    }
}
