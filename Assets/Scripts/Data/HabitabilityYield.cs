using UnityEngine;

// ============================================================================================
// HABITABILITY -> PRODUCTION (2026-12-18b, docs/difficulty.md)
//
// "The starting world's habitability for your species IS the difficulty level. Higher habitability gives
//  higher resource output. (Population mechanics need work; this is the hook for it.)"
//
// ONE curve, ONE place to tune. Since the population pass (2026-12-18b, docs/population.md) it is the yield
// of a STAFFED building: Workforce.OutputMult blends from automated (PopulationRules.AutomatedOutput) to this
// by how staffed the world is, and SurfaceOutput.Run / Energy (Systems/Industry.cs) multiply every job
// building's metal, water, research, energy and Industry by that. The world's info (Inspector Overview, the
// planet panel) shows it as "output x1.15".
//
//   habitability   100%    85%    70%    55%      (the start's levels, GameConfig.StartLevels)
//   multiplier     x1.15   x1.00  x0.90  x0.80    piecewise-linear through these points, clamped
//
// WHICH WORLDS: every INHABITED world (settled, with people) plus the locked starting worlds. A world with
// nobody on it has no staff, so its buildings run automated and this never reaches them; buildings with no
// jobs (housing, storage, relays, roads) ignore it everywhere. That is what keeps an automated outpost on a
// barren moon from being crushed by its 0% rating.
//
// Nothing here is saved: it is derived from the world's rating and lock flag, which already are.
// ============================================================================================
public static class HabitabilityYield
{
    // ---- the tuning --------------------------------------------------------------------------------
    public const float BestHab = 100f, BestMult = 1.15f;
    public const float NormalHab = 85f;            // x1 here: the old Medium start
    public const float WorstHab = 55f, WorstMult = 0.80f;

    /// Does the multiplier apply to this world at all? See the header.
    public static bool AppliesTo(CelestialBody b)
        => b != null && (b.habitabilityLocked || (b.settled && b.population > 0));

    /// The multiplier for a rating, whatever the world.
    public static float ForRating(float hab)
    {
        if (hab >= NormalHab) return Mathf.Lerp(1f, BestMult, Mathf.InverseLerp(NormalHab, BestHab, hab));
        return Mathf.Lerp(WorstMult, 1f, Mathf.InverseLerp(WorstHab, NormalHab, hab));
    }

    /// This world's production multiplier (1 when it does not apply).
    public static float Mult(CelestialBody b) => AppliesTo(b) ? ForRating(b.habitability) : 1f;

    /// " · output x1.15" for the world's info, or "" when it does not apply. The figure is a staffed
    /// building's; Workforce.Line says how staffed the world is.
    public static string InfoSuffix(CelestialBody b)
    {
        if (!AppliesTo(b)) return "";
        float m = Mult(b);
        string hex = m > 1.001f ? "#5AD88C" : m < 0.999f ? "#FF9A5C" : "#9FB4C8";
        return $" <color={hex}>· output x{m:0.00}</color>";
    }
}
