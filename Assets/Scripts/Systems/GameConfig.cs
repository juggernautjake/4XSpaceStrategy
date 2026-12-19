using UnityEngine;

// Global game setup chosen in the new-game wizard: the start, faction identity, and the few fixed
// economy constants that used to vary with the old Easy / Medium / Hard start.
//
// ONE START (2026-12-18b, docs/difficulty.md): "remove the several start-difficulty options; one start
// only. The starting world's habitability for your species IS the difficulty level. Higher habitability
// gives higher resource output." The only dial is StartHabitability, snapped to StartLevels. The cradle
// is rated exactly that (GalaxyGenerator.ForceHomeWorld), and HabitabilityYield turns the rating into a
// production multiplier. Starting resources, research speed and deposits are the old Medium values for
// every level now.
public static class GameConfig
{
    /// The start's snap levels, best first: the starting world's habitability for the player's species.
    public static readonly float[] StartLevels = { 100f, 85f, 70f, 55f };
    public static readonly string[] StartLevelNames = { "Paradise", "Good", "Marginal", "Harsh" };
    public static readonly string[] StartLevelDifficulty = { "Easy", "Normal", "Hard", "Very Hard" };

    /// The dial. Set by the wizard (and a load); read by ForceHomeWorld.
    public static float StartHabitability = 85f;

    /// Index into StartLevels of the nearest level to `hab`.
    public static int StartLevelIndex(float hab)
    {
        int best = 0;
        for (int i = 1; i < StartLevels.Length; i++)
            if (Mathf.Abs(StartLevels[i] - hab) < Mathf.Abs(StartLevels[best] - hab)) best = i;
        return best;
    }

    public static float SnapStartHabitability(float hab) => StartLevels[StartLevelIndex(hab)];

    /// An older save's 0 Easy / 1 Medium / 2 Hard as a start level (its cradle kept its own rating).
    public static float FromLegacyDifficulty(int d) => d <= 0 ? 100f : d == 1 ? 85f : 70f;

    /// ...and back, for the legacy SaveGame.difficulty field.
    public static int LegacyDifficultyIndex => StartHabitability >= 95f ? 0 : StartHabitability >= 80f ? 1 : 2;

    /// "Good (85%) — Normal", for the wizard and the save summary.
    public static string StartLabel(float hab)
    {
        int i = StartLevelIndex(hab);
        return $"{StartLevelNames[i]} ({StartLevels[i]:0}%) — {StartLevelDifficulty[i]}";
    }

    public static string FactionName = "Your Empire";

    // Do colonies grow settlements of their own as their population rises (see CityGrowth)?
    //
    // A taste thing, so it's a switch rather than a decision baked into the world: with it on, a
    // habitable planet fills in with towns and cities on its own and they compete for the ground you
    // wanted to mine. With it off, a world only ever has exactly what you placed on it. Nothing else
    // depends on it — turning it off mid-game simply stops new settlements appearing; the ones already
    // grown stay, and can be demolished like anything else.
    public static bool OrganicCityGrowth = true;
    public static event System.Action OnOrganicCityGrowthChanged;

    public static void SetOrganicCityGrowth(bool on)
    {
        if (OrganicCityGrowth == on) return;
        OrganicCityGrowth = on;
        OnOrganicCityGrowthChanged?.Invoke();
    }

    // ---- Fixed since the one start (2026-12-18b): the old Medium values ---------------------------

    // Bulk resource multiplier for generated deposits (ResourceGenerator) and the starting stock.
    public const float ResourceMult = 1f;

    // Research time multiplier (ResearchTaskManager).
    public const float ResearchTimeMult = 1f;

    // Starting research points (ResearchManager).
    public const int StartingResearchPoints = 120;

    // Extra deposits on the cradle and extra starting stock (PlayerEconomy).
    public const float HomeResourceBonus = 1.5f;

    // A SECOND STARTING OPTION in the home system's zone — another planet, or a SIZABLE moon of a gas giant
    // there (never the cradle's own moon; GalaxyGenerator.AddSecondOption) — so the opening can be a real
    // choice. A field, not a const, so DifficultyAudit can force it while it checks the moon rule.
    public static float SecondOptionChance = 0.5f;

    // The second option never rates better than the start it sits beside (or it would be the real
    // start): the dial less 5-15 points, never below what a colony can be founded on.
    public const float SecondOptionBelowMin = 5f, SecondOptionBelowMax = 15f;
    public static float SecondOptionRating(float roll01)
        => Mathf.Max(UnitManager.ColonizeMinHabitability,
                     StartHabitability - Mathf.Lerp(SecondOptionBelowMin, SecondOptionBelowMax, roll01));
}
