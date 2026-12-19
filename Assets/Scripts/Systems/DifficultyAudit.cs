using System.Collections.Generic;
using System.Text;
using UnityEngine;

// ============================================================================================
// DIFFICULTY SELF-CHECK (2026-12-18b, docs/difficulty.md)
//
//   DifficultyAudit.Report(seed)   -> a text report, also logged; "FAIL" lines mark a broken rule.
//
// 1. THE EMPIRE MIX (pure, runs anywhere): for several slider settings and every empire count, over 25
//    seeds, AIDifficulty.Mix gives exactly MatchCount(n) empires the chosen pair (60% rounded up), every
//    other empire sits within one step of Normal on both axes and is not the chosen pair, and the deal is
//    deterministic for a seed. PickEmpires returns n distinct rivals with one at war with the player.
//    Also: one high + one low slider reads Normal, and the old Easy / Hard / Brutal map onto nodes with
//    the old multipliers.
//
// 2. START SYSTEMS (needs the scene's GameManager): builds `startTrials` home systems at each start level
//    with the second option forced on, and counts second options that are the cradle's own moon (must be
//    0), moons that fail the sizable-gas-giant-moon rule (must be 0), options rated above the cradle (must
//    be 0) and cradles not rated exactly the dial (must be 0).
//    It runs the real generator, so it resets the name registry and overwrites the shared Random state
//    while it works (restored after): run it from the main menu or a scratch scene, not mid-game.
//
// Run: unity command script run with an entry that calls DifficultyAudit.Report(12345), or from a Dev
// console. Nothing here is called by the game.
// ============================================================================================
public static class DifficultyAudit
{
    static readonly Vector2Int[] Settings =
    {
        new Vector2Int(0, 0), new Vector2Int(2, 2), new Vector2Int(-2, -2), new Vector2Int(2, -2),
        new Vector2Int(1, 0), new Vector2Int(-1, 2), new Vector2Int(0, 1),
    };

    public static string Report(int seed, int startTrials = 6)
    {
        var sb = new StringBuilder();
        int fails = 0;
        sb.AppendLine($"=== DifficultyAudit seed {seed} ===");

        // ---- 1. the empire mix ----------------------------------------------------------------------
        sb.AppendLine("-- Empire profile mix (25 seeds per row) --");
        for (int si = 0; si < Settings.Length; si++)
        {
            var set = Settings[si];
            for (int n = 1; n <= 5; n++)
            {
                int want = AIDifficulty.MatchCount(n), totalMatch = 0, badOthers = 0, badCount = 0, nondet = 0, calm = 0, others = 0;
                for (int k = 0; k < 25; k++)
                {
                    int sd = seed + k * 104729;
                    var mix = AIDifficulty.Mix(n, set.x, set.y, sd);
                    var again = AIDifficulty.Mix(n, set.x, set.y, sd);
                    int match = 0;
                    for (int i = 0; i < mix.Length; i++)
                    {
                        if (mix[i] != again[i]) nondet++;
                        if (mix[i] == set) { match++; continue; }
                        others++;
                        if (Mathf.Abs(mix[i].x) > 1 || Mathf.Abs(mix[i].y) > 1) badOthers++;
                        if (mix[i].y < set.y) calm++;
                    }
                    if (match != want) badCount++;
                    totalMatch += match;
                }
                bool ok = badCount == 0 && badOthers == 0 && nondet == 0;
                if (!ok) fails++;
                sb.AppendLine($"{(ok ? "ok  " : "FAIL")} economy {AIDifficulty.LevelName(set.x),-9} aggression {AIDifficulty.LevelName(set.y),-9} " +
                              $"n={n}: chosen pair {want}/{n} ({100f * want / n:0}%), avg {totalMatch / 25f:0.0}; " +
                              $"others {others} ({calm} calmer than chosen); wrong-count {badCount}, out-of-range {badOthers}, non-deterministic {nondet}");
            }
        }

        // PickEmpires: n distinct rivals, one at war with the player.
        int pickFails = 0;
        for (int n = 1; n <= AIDifficulty.MaxEmpires; n++)
            for (int k = 0; k < 10; k++)
            {
                var ids = AIDifficulty.PickEmpires(n, seed + k);
                var set = new HashSet<int>(ids);
                bool enemy = false;
                foreach (int id in ids) { var f = FactionManager.Get(id); if (f != null && f.relation == FactionRelation.Enemy) enemy = true; }
                bool anyEnemy = false;
                foreach (var f in FactionManager.All) if (f != null && f.relation == FactionRelation.Enemy) anyEnemy = true;
                if (ids.Count != n || set.Count != n || set.Contains(0) || (anyEnemy && !enemy)) pickFails++;
            }
        if (pickFails > 0) fails++;
        sb.AppendLine($"{(pickFails == 0 ? "ok  " : "FAIL")} PickEmpires: {pickFails} bad picks (count, duplicates, the player, or no enemy)");

        // The resulting label and the legacy mapping.
        bool resOk = AIDifficulty.ResultingName(2, -2) == "Normal" && AIDifficulty.ResultingName(0, 0) == "Normal"
                     && AIDifficulty.ResultingName(2, 2) == "Very Hard" && AIDifficulty.ResultingName(-1, -1) == "Easy";
        if (!resOk) fails++;
        sb.AppendLine($"{(resOk ? "ok  " : "FAIL")} Resulting: High+Low and Normal+Normal read Normal ({AIDifficulty.ResultingName(1, 0)} for High+Normal)");
        bool legacyOk = Mathf.Approximately(AIDifficulty.EconomyMultAt(AIDifficulty.FromLegacy(-1)), 0.75f)
                        && Mathf.Approximately(AIDifficulty.EconomyMultAt(AIDifficulty.FromLegacy(0)), 1f)
                        && Mathf.Approximately(AIDifficulty.EconomyMultAt(AIDifficulty.FromLegacy(1)), 1.25f)
                        && Mathf.Approximately(AIDifficulty.EconomyMultAt(AIDifficulty.FromLegacy(2)), 1.5f);
        if (!legacyOk) fails++;
        sb.AppendLine($"{(legacyOk ? "ok  " : "FAIL")} Legacy Easy/Normal/Hard/Brutal -> economy x0.75/x1/x1.25/x1.5");

        // ---- 2. start systems -----------------------------------------------------------------------
        var gen = GameManager.Instance != null ? GameManager.Instance.solarSystemGenerator : null;
        if (gen == null || (GameManager.Instance != null && GameManager.Instance.IsGenerating))
            sb.AppendLine("-- Start systems: SKIPPED (no GameManager / SolarSystemGenerator in the scene, or a galaxy is generating) --");
        else
            fails += StartSystems(sb, gen, seed, Mathf.Max(1, startTrials));

        sb.AppendLine(fails == 0 ? "=== ALL OK ===" : $"=== {fails} FAILED ===");
        string text = sb.ToString();
        Debug.Log(text);
        return text;
    }

    static int StartSystems(StringBuilder sb, SolarSystemGenerator gen, int seed, int trials)
    {
        sb.AppendLine($"-- Start systems ({trials} per level, second option forced on) --");
        var species = SpeciesManager.Current;

        // Everything the generator writes that a running game reads, put back afterwards.
        var rnd = Random.state;
        var oldCradle = HomeworldOnboarding.Cradle;
        var oldOptions = new List<CelestialBody>(HomeworldOnboarding.Options);
        float oldStart = GameConfig.StartHabitability, oldChance = GameConfig.SecondOptionChance;

        int fails = 0;
        try
        {
            GameConfig.SecondOptionChance = 1f;
            for (int li = 0; li < GameConfig.StartLevels.Length; li++)
            {
                float level = GameConfig.StartLevels[li];
                GameConfig.StartHabitability = level;
                int seconds = 0, cradleMoon = 0, smallMoon = 0, planetOpt = 0, giantMoon = 0, better = 0, wrongRating = 0,
                    habitableCradleMoons = 0, errors = 0;
                for (int t = 0; t < trials; t++)
                {
                    try
                    {
                        Random.InitState(seed + li * 7919 + t * 104729);
                        var g = GalaxyGenerator.Begin(gen);
                        GalaxyGenerator.AddSystem(g, gen, 0, 1);
                        GalaxyGenerator.FinishHome(g, species, 1);
                        var cradle = HomeworldOnboarding.Cradle;
                        if (cradle == null) { errors++; continue; }
                        if (!Mathf.Approximately(cradle.habitability, level)) wrongRating++;
                        if (cradle.moons != null)
                            foreach (var m in cradle.moons)
                                if (m != null && m.habitability >= UnitManager.ColonizeMinHabitability) habitableCradleMoons++;
                        foreach (var o in HomeworldOnboarding.Options)
                        {
                            if (o == null || o == cradle) continue;
                            seconds++;
                            if (o.habitability > cradle.habitability) better++;
                            if (o.parentBody == null) { planetOpt++; continue; }
                            if (o.parentBody == cradle) cradleMoon++;
                            else if (!GalaxyGenerator.IsSizableStartMoon(o, cradle)) smallMoon++;
                            else giantMoon++;
                        }
                    }
                    catch (System.Exception e)
                    {
                        errors++;
                        Debug.LogWarning($"[DifficultyAudit] start trial {t} at {level:0}%: {e.Message}");
                    }
                }
                bool ok = cradleMoon == 0 && smallMoon == 0 && better == 0 && wrongRating == 0 && errors == 0;
                if (!ok) fails++;
                sb.AppendLine($"{(ok ? "ok  " : "FAIL")} start {level:0}%: second options {seconds}/{trials} " +
                              $"(planets {planetOpt}, gas-giant moons {giantMoon}); HOMEWORLD-MOON SECOND WORLDS {cradleMoon}, " +
                              $"undersized/non-giant moons {smallMoon}, rated above cradle {better}, cradle not at dial {wrongRating}, " +
                              $"errors {errors}; (info) cradle moons rating {UnitManager.ColonizeMinHabitability:0}%+: {habitableCradleMoons}");
            }
        }
        finally
        {
            GameConfig.StartHabitability = oldStart;
            GameConfig.SecondOptionChance = oldChance;
            HomeworldOnboarding.Cradle = oldCradle;
            HomeworldOnboarding.Options.Clear();
            foreach (var o in oldOptions) HomeworldOnboarding.Options.Add(o);
            Random.state = rnd;
        }
        return fails;
    }
}
