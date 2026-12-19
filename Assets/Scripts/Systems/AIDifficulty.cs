using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// RIVAL (AI) DIFFICULTY — two sliders and a head-count (2026-12-18b, docs/difficulty.md)
//
// "AI difficulty is the game-creation difficulty: an economy bonus slider, an aggression slider and how
//  many AI empires spawn. The sliders don't make every AI behave that way; they guarantee a good portion
//  do (diplomacy needs some calmer empires even on hard). Middle of both sliders = Normal. One high and
//  one low averages out. Show the resulting difficulty. Each slider has nodes and snaps to them."
//
// This replaced the single Easy / Normal / Hard / Brutal rival dial (AIDifficultyLevel). Each axis has
// FIVE NODES, stored as an int level -2..+2:
//
//   level                  -2 Very Low  -1 Low   0 Normal  +1 High  +2 Very High
//   ECONOMY  EconomyMult      0.55        0.75     1         1.25     1.5    research income, population
//                                                                            growth, colonisation pace,
//                                                                            ship building, world development
//   AGGRESSION
//     RaidGraceMult           2.0         1.5      1         0.75     0.5    the 120-day no-raids opening
//     RaidIntervalMult        1.8         1.4      1         0.8      0.6    days between raid checks
//     RaidChanceMult          0.35        0.6      1         1.25     1.5    chance a due check sends a band
//     RaidStrengthMargin      1.8         1.5      1.3       1.15     1.0    how much stronger a cautious race
//                                                                            must be before it raids
//   both (average)  GarrisonMult  0.6     0.75     1         1.3      1.6    rival ground garrisons
//
// The old dial's numbers are nodes on these scales (Easy = Low/Low, Hard = High/High, Brutal = Very
// High/Very High), so an old save loads with exactly the multipliers it was playing with (FromLegacy).
//
// PER EMPIRE, NOT GLOBAL. The sliders are the player's CHOICE; each rival carries its own pair of levels
// (FactionAI.Profile.economyLevel / aggressionLevel), and every effect above is read per faction. Mix()
// deals them: a share of the empires (MatchShare, rounded up) take exactly the chosen pair, the rest vary
// one step around Normal on each axis (never the chosen pair itself, so the share is exact). Deterministic
// from the galaxy seed, with its own System.Random so the generation stream is untouched.
//
// A NORMAL LEVEL IS EXACTLY THE OLD GAME: on level 0 every multiplier is 1 (x * 1f is exact) and RaidChance
// returns raidDrive itself. (On default sliders only the matched share is Normal/Normal; the rest vary.)
//
// SAVED: the sliders and count in SaveGame (aiEconomy / aiAggression / aiEmpires, with aiSliders marking
// a save that has them), each empire's pair in its FactionAIDTO (difficultySet marks it).
// ============================================================================================
public static class AIDifficulty
{
    public const int MinLevel = -2, MaxLevel = 2;
    public const int NodeCount = MaxLevel - MinLevel + 1;

    /// Node names, index = level - MinLevel.
    public static readonly string[] LevelNames = { "Very Low", "Low", "Normal", "High", "Very High" };

    /// The resulting-difficulty words, same indexing as LevelNames.
    public static readonly string[] ResultNames = { "Very Easy", "Easy", "Normal", "Hard", "Very Hard" };

    /// How many rival empires can exist: the fixed roster in FactionManager, less the player.
    public static int MaxEmpires => Mathf.Max(0, FactionManager.All.Count - 1);

    // ---- galaxy room (2026-12-19 rival audit) -----------------------------------------------------
    // A rival never settles the player's home system, so every empire needs a system of its own beside it,
    // and a few spare ones to grow into. The first play-test's default (5 systems, 5 rivals) left two
    // empires with no home at all.
    /// Systems the New Game wizard asks for: one per rival, the player's, and two spare to expand into.
    public static int RecommendedSystems(int empires) => Mathf.Max(5, empires + 3);
    /// The hard floor generation enforces: the player's home plus one system per rival.
    public static int MinSystems(int empires) => Mathf.Max(1, empires + 1);
    /// The most rivals a galaxy of `systems` can home (each outside the player's system).
    public static int MaxEmpiresFor(int systems) => Mathf.Clamp(systems - 1, 1, MaxEmpires);

    /// The share of empires guaranteed to take the chosen pair (rounded up): 5 -> 3, 4 -> 3, 3 -> 2.
    public const float MatchShare = 0.6f;

    // ---- the game-creation choice ----------------------------------------------------------------
    public static int Economy;          // slider level, -2..2
    public static int Aggression;       // slider level, -2..2
    static int empireCount = -1;        // -1 = every rival in the roster

    public static int EmpireCount
    {
        get => empireCount < 0 ? MaxEmpires : Mathf.Clamp(empireCount, 0, MaxEmpires);
        set => empireCount = Mathf.Clamp(value, 0, MaxEmpires);
    }

    /// Back to Normal / Normal / every empire (the sandbox, which skips the wizard).
    public static void ResetToNormal() { Economy = 0; Aggression = 0; empireCount = -1; }

    public static void Set(int economy, int aggression, int empires)
    {
        Economy = Clamp(economy); Aggression = Clamp(aggression); EmpireCount = empires;
    }

    public static int Clamp(int level) => Mathf.Clamp(level, MinLevel, MaxLevel);
    public static string LevelName(int level) => LevelNames[Clamp(level) - MinLevel];

    /// The average of the two sliders, -2..2 (one high + one low = 0, Normal).
    public static float Resulting(int economy, int aggression) => (Clamp(economy) + Clamp(aggression)) * 0.5f;

    /// "Normal", "Hard", or "Between Normal and Hard" for a half-step.
    public static string ResultingName(int economy, int aggression)
    {
        float r = Resulting(economy, aggression);
        int lo = Mathf.FloorToInt(r), hi = Mathf.CeilToInt(r);
        if (lo == hi) return ResultNames[lo - MinLevel];
        return $"Between {ResultNames[lo - MinLevel]} and {ResultNames[hi - MinLevel]}";
    }

    // ---- old saves --------------------------------------------------------------------------------
    /// The old single dial (-1 Easy, 0 Normal, 1 Hard, 2 Brutal) as a level on both axes.
    public static int FromLegacy(int oldLevel)
        => oldLevel <= -1 ? -1 : oldLevel >= 2 ? 2 : oldLevel == 1 ? 1 : 0;

    // ---- per-empire levels --------------------------------------------------------------------------
    /// A faction's own levels; a faction with no profile (or the player) reads the sliders.
    public static int EconomyOf(Faction f)
    {
        var p = FactionAI.ProfileFor(f);
        return p != null ? Clamp(p.economyLevel) : Economy;
    }

    public static int AggressionOf(Faction f)
    {
        var p = FactionAI.ProfileFor(f);
        return p != null ? Clamp(p.aggressionLevel) : Aggression;
    }

    /// A node value, interpolated for a fractional level (GarrisonMult reads the average of two axes).
    static float Node(float level, float vLow2, float vLow1, float vHigh1, float vHigh2)
    {
        float x = Mathf.Clamp(level - MinLevel, 0f, NodeCount - 1);
        int i = Mathf.Min(Mathf.FloorToInt(x), NodeCount - 2);
        return Mathf.Lerp(At(i), At(i + 1), x - i);

        float At(int k) => k == 0 ? vLow2 : k == 1 ? vLow1 : k == 2 ? 1f : k == 3 ? vHigh1 : vHigh2;
    }

    /// Rival research income, population growth, colonisation pace, ship building and world development.
    public static float EconomyMultAt(int level) => level == 0 ? 1f : Node(level, 0.55f, 0.75f, 1.25f, 1.5f);
    public static float EconomyMult(Faction f) => EconomyMultAt(EconomyOf(f));

    /// Multiplies the 120-day opening in which no rival raids.
    public static float RaidGraceMult(Faction f) { int a = AggressionOf(f); return a == 0 ? 1f : Node(a, 2f, 1.5f, 0.75f, 0.5f); }

    /// Multiplies the days between a rival's raid checks (lower = more often).
    public static float RaidIntervalMult(Faction f) { int a = AggressionOf(f); return a == 0 ? 1f : Node(a, 1.8f, 1.4f, 0.8f, 0.6f); }

    /// The chance a due raid check actually sends a war-band, from the race's own raidDrive.
    public static float RaidChance(Faction f, float raidDrive)
    {
        int a = AggressionOf(f);
        return a == 0 ? raidDrive : Mathf.Clamp01(raidDrive * Node(a, 0.35f, 0.6f, 1.25f, 1.5f));
    }

    /// A cautious race (RaceDoctrine.raidsOnlyWhenStronger) raids only when its band outguns the defence by
    /// this factor. 1.3 on Normal (the old constant).
    public static float RaidStrengthMargin(Faction f)
    {
        int a = AggressionOf(f);
        return a == 0 ? 1.3f : Node(a, 1.8f, 1.5f, 1.15f, 1.0f);
    }

    /// How large a war fleet an empire keeps for its economy, and how much of it goes on the attack
    /// (RivalStrategy, 2026-12-19): x0.7 .. x1.4 fleet, 0 .. 0.6 of it sent against weaker neighbours.
    public static float FleetSizeMult(Faction f) { int a = AggressionOf(f); return a == 0 ? 1f : Node(a, 0.7f, 0.85f, 1.2f, 1.4f); }
    static readonly float[] AttackShares = { 0f, 0.2f, 0.35f, 0.45f, 0.6f };
    public static float AttackShare(Faction f) => AttackShares[AggressionOf(f) - MinLevel];

    /// Rival ground garrisons: the average of the empire's two levels.
    public static float GarrisonMult(Faction f)
    {
        float lv = (EconomyOf(f) + AggressionOf(f)) * 0.5f;
        return lv == 0f ? 1f : Node(lv, 0.6f, 0.75f, 1.3f, 1.6f);
    }

    /// "Economy High · Aggression Low" — the Dev-mode readout of one rival's profile.
    public static string ProfileLine(Faction f)
        => $"Economy {LevelName(EconomyOf(f))} · Aggression {LevelName(AggressionOf(f))}";

    /// One line for the New Game wizard.
    public static string Describe(int economy, int aggression)
    {
        string eco = economy == 0 ? "grow, research and build as designed"
                   : $"grow, research and build at {EconomyMultAt(economy) * 100f:0}%";
        string agg = aggression == 0 ? "raid as designed"
                   : aggression > 0 ? (aggression >= 2 ? "raid early and often" : "raid sooner and more often")
                   : (aggression <= -2 ? "rarely raid" : "raid later and less often");
        return $"Most rivals {eco}, and {agg}. The rest vary around Normal.";
    }

    // ---- the deal ---------------------------------------------------------------------------------
    /// How many of `count` empires take the chosen pair exactly.
    public static int MatchCount(int count) => count <= 0 ? 0 : Mathf.Clamp(Mathf.CeilToInt(count * MatchShare - 1e-4f), 1, count);

    /// Deal `count` (economy, aggression) pairs: MatchCount of them the chosen pair, the rest one step
    /// either side of Normal on each axis (never the chosen pair). Positions are shuffled by `seed`.
    public static Vector2Int[] Mix(int count, int economy, int aggression, int seed)
    {
        economy = Clamp(economy); aggression = Clamp(aggression);
        var rng = new System.Random(seed ^ 0x5D1F_C0DE);
        var outp = new Vector2Int[Mathf.Max(0, count)];
        int match = MatchCount(count);
        for (int i = 0; i < outp.Length; i++)
        {
            if (i < match) { outp[i] = new Vector2Int(economy, aggression); continue; }
            Vector2Int v;
            int guard = 0;
            do v = new Vector2Int(rng.Next(-1, 2), rng.Next(-1, 2));
            while (v.x == economy && v.y == aggression && ++guard < 32);
            if (v.x == economy && v.y == aggression) v.y = aggression == 0 ? -1 : 0;   // can't happen in practice
            outp[i] = v;
        }
        // Fisher-Yates, so which empires match is not always the first in the roster.
        for (int i = outp.Length - 1; i > 0; i--)
        {
            int j = rng.Next(i + 1);
            (outp[i], outp[j]) = (outp[j], outp[i]);
        }
        return outp;
    }

    /// Which rival faction ids take part when only `count` of the roster spawn: one empire at war with the
    /// player first (so the aggression slider always has someone to drive), the rest shuffled by `seed`.
    public static List<int> PickEmpires(int count, int seed)
    {
        var enemies = new List<int>();
        var others = new List<int>();
        foreach (var f in FactionManager.All)
        {
            if (f == null || f.relation == FactionRelation.Player) continue;
            (f.relation == FactionRelation.Enemy ? enemies : others).Add(f.id);
        }
        var rng = new System.Random(seed ^ 0x0E3B_1A5E);
        Shuffle(enemies, rng);
        var order = new List<int>();
        if (enemies.Count > 0) { order.Add(enemies[0]); enemies.RemoveAt(0); }
        others.AddRange(enemies);
        Shuffle(others, rng);
        order.AddRange(others);
        if (count < order.Count) order.RemoveRange(count, order.Count - count);
        order.Sort();   // roster order, so the deal below is stable whatever the shuffle picked
        return order;
    }

    static void Shuffle(List<int> l, System.Random rng)
    {
        for (int i = l.Count - 1; i > 0; i--) { int j = rng.Next(i + 1); (l[i], l[j]) = (l[j], l[i]); }
    }
}
