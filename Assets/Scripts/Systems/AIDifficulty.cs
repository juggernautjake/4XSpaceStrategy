using UnityEngine;

// ============================================================================================
// RIVAL (AI) DIFFICULTY (2026-12-18). "There is no difficulty setting for rival empires. Add a
// difficulty choice to the New Game options: Easy / Normal / Hard / Brutal (Normal = exactly the current
// behaviour)."
//
// This is the RIVALS' dial. It is separate from GameConfig.CurrentDifficulty (Easy / Medium / Hard),
// which is the PLAYER's start: cradle habitability, starting resources and research speed. The two are
// chosen side by side in the New Game wizard (GenerationMenu) and saved side by side (SaveGame.difficulty
// and SaveGame.aiDifficulty).
//
// Every effect lives here, read by the rival systems at one call each:
//
//                              Easy    Normal   Hard    Brutal
//   EconomyMult                0.75    1        1.25    1.5    FactionResearch.Tick: research income
//                                                              FactionAI.GrowWorlds: population growth
//                                                              FactionAI.Update: colonisation pace
//                                                              RivalFleets.Tick: ship-building pace and
//                                                                world development pace
//   RaidGraceMult              1.5     1        0.75    0.5    RivalTactics: the no-raids opening
//                                                                (120 days on Normal -> 180 / 90 / 60)
//   RaidIntervalMult           1.4     1        0.8     0.6    RivalTactics: days between raid checks
//   RaidChanceMult             0.6     1        1.25    1.5    RivalTactics: the chance a check sends a
//                                                                war-band (race raidDrive x this, max 1)
//
// Relations (who is at war with the player) are fixed per faction (Faction.cs) and are not touched; the
// aggression knob is how soon, how often and how readily an enemy rival raids.
//
// NORMAL IS EXACTLY THE OLD GAME. Every multiplier is 1f on Normal (x * 1f is exact in IEEE floats) and
// RaidChance returns raidDrive itself, so no Random call moves and no number changes.
//
// SAVED with the game as an int (SaveGame.aiDifficulty). The enum is numbered so Normal is 0: an older
// save has no such field, JsonUtility leaves it 0, and it loads as Normal.
// ============================================================================================
public enum AIDifficultyLevel { Easy = -1, Normal = 0, Hard = 1, Brutal = 2 }

public static class AIDifficulty
{
    /// The rivals' difficulty for the game in progress. Set by the New Game wizard and by a load.
    public static AIDifficultyLevel Current = AIDifficultyLevel.Normal;

    /// The choices in display order (the wizard's buttons).
    public static readonly AIDifficultyLevel[] All =
        { AIDifficultyLevel.Easy, AIDifficultyLevel.Normal, AIDifficultyLevel.Hard, AIDifficultyLevel.Brutal };

    public static void Set(AIDifficultyLevel level) => Current = Sanitize((int)level);

    /// A saved int back to a level; anything out of range (a corrupt or future value) is Normal.
    public static AIDifficultyLevel Sanitize(int saved)
        => saved >= (int)AIDifficultyLevel.Easy && saved <= (int)AIDifficultyLevel.Brutal
            ? (AIDifficultyLevel)saved : AIDifficultyLevel.Normal;

    static float Pick(float easy, float hard, float brutal)
    {
        switch (Current)
        {
            case AIDifficultyLevel.Easy: return easy;
            case AIDifficultyLevel.Hard: return hard;
            case AIDifficultyLevel.Brutal: return brutal;
            default: return 1f;
        }
    }

    /// Rival research income, population growth, colonisation pace, ship building and world development.
    public static float EconomyMult => Pick(0.75f, 1.25f, 1.5f);

    /// Multiplies the 120-day opening in which no rival raids.
    public static float RaidGraceMult => Pick(1.5f, 0.75f, 0.5f);

    /// Multiplies the days between a rival's raid checks (lower = more often).
    public static float RaidIntervalMult => Pick(1.4f, 0.8f, 0.6f);

    /// The chance a due raid check actually sends a war-band, from the race's own raidDrive.
    public static float RaidChance(float raidDrive)
        => Current == AIDifficultyLevel.Normal ? raidDrive : Mathf.Clamp01(raidDrive * Pick(0.6f, 1.25f, 1.5f));

    /// One line for the New Game wizard.
    public static string Describe(AIDifficultyLevel level)
    {
        switch (level)
        {
            case AIDifficultyLevel.Easy: return "Rivals grow, research and build at 75%, and raid later and less often.";
            case AIDifficultyLevel.Hard: return "Rivals grow, research and build at 125%, and raid sooner and more often.";
            case AIDifficultyLevel.Brutal: return "Rivals grow, research and build at 150%, and raid early and often.";
            default: return "Rivals as designed.";
        }
    }
}
