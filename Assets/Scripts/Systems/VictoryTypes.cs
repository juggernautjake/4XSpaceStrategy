using UnityEngine;

// ============================================================================================
// WIN CONDITIONS (2026-12-20, Jacob's request)
//
// The player picks any combination of victory conditions in the new-game wizard (checkboxes with
// hover blurbs). When one is met a popup offers to keep playing or leave. Picking NONE is a valid
// choice: an endless / sandbox game with no victory screen.
//
// Design calls (what Raptok would want, given the live data model):
//   - Every condition is measured from data that actually exists. Rivals have only worlds, population
//     and ships (no economy / research mirror — see FactionAI / PlayerEconomy), so the economy and
//     technology conditions are measured on the PLAYER, and the rest on territory / population, which
//     every empire has.
//   - Conquest / Diplomatic only arm when the galaxy actually has rivals (AIDifficulty.EmpireCount>0),
//     so a solo sandbox never pops "you are the last empire" on day one.
//   - Thresholds are fields so a later options pass (or Dev tools) can tune them without a code change.
//
// VictoryCondition is APPEND-ONLY: the enabled/announced flags are saved by index (see
// GameStateSerializer), so reordering or inserting would silently repoint an old save's choices.
// ============================================================================================
public enum VictoryCondition
{
    Conquest = 0,    // last empire standing
    Domination = 1,  // most of the galaxy's systems
    Technology = 2,  // reach the top tech level
    Economic = 3,    // amass a stored fortune
    Population = 4,   // most of the galaxy's people
    Diplomatic = 5,   // every survivor is your ally
}

public static class Victory
{
    public const int Count = 6;   // keep in step with VictoryCondition

    // ---- Tunable thresholds ---------------------------------------------------------------------
    /// Share of all star systems to own for a Domination win.
    public static float DominationSystemShare = 0.60f;
    /// Share of the galaxy's total population to hold for a Population win.
    public static float PopulationShare = 0.50f;
    /// Stored Energy to amass for an Economic win. (Energy is the empire's main stored resource.)
    public static float EconomicEnergy = 100000f;

    public static string Name(VictoryCondition c) => c switch
    {
        VictoryCondition.Conquest => "Conquest",
        VictoryCondition.Domination => "Domination",
        VictoryCondition.Technology => "Technology",
        VictoryCondition.Economic => "Economic",
        VictoryCondition.Population => "Population",
        VictoryCondition.Diplomatic => "Diplomatic",
        _ => c.ToString(),
    };

    /// The hover blurb in the wizard and the line in the victory popup.
    public static string Blurb(VictoryCondition c) => c switch
    {
        VictoryCondition.Conquest =>
            "Be the last empire standing — leave no rival empire with a colony anywhere in the galaxy.",
        VictoryCondition.Domination =>
            $"Control at least {Mathf.RoundToInt(DominationSystemShare * 100f)}% of all star systems in the galaxy.",
        VictoryCondition.Technology =>
            "Advance your empire to the maximum technology level.",
        VictoryCondition.Economic =>
            $"Amass a stored fortune of {EconomicEnergy:N0} Energy.",
        VictoryCondition.Population =>
            $"Hold at least {Mathf.RoundToInt(PopulationShare * 100f)}% of the galaxy's total population.",
        VictoryCondition.Diplomatic =>
            "Lead a galactic federation — every empire that still survives is your ally.",
        _ => "",
    };
}

// Global game setup for victory, mirroring GameConfig / AIDifficulty: static state set by the wizard
// (and a load), read by VictoryManager. Separate "enabled" (chosen at setup) from "announced"
// (runtime: has this condition already popped, so it must not pop again — persisted so a reload of an
// already-won game is quiet).
public static class VictoryConfig
{
    static readonly bool[] enabled = Default();
    static readonly bool[] announced = new bool[Victory.Count];

    static bool[] Default()
    {
        var a = new bool[Victory.Count];
        a[(int)VictoryCondition.Conquest] = true;
        a[(int)VictoryCondition.Domination] = true;
        return a;
    }

    public static bool IsEnabled(VictoryCondition c) => enabled[(int)c];
    public static void SetEnabled(VictoryCondition c, bool on) => enabled[(int)c] = on;

    public static bool IsAnnounced(VictoryCondition c) => announced[(int)c];
    public static void MarkAnnounced(VictoryCondition c) => announced[(int)c] = true;

    /// True if the player enabled at least one condition (false == endless game, no victory screen).
    public static bool AnyEnabled()
    {
        for (int i = 0; i < Victory.Count; i++) if (enabled[i]) return true;
        return false;
    }

    // ---- New game ------------------------------------------------------------------------------
    /// Clear the runtime "already popped" flags. The chosen set is left alone (the wizard owns it);
    /// a brand-new wizard start sets it, and the sandbox path resets it to the default set.
    public static void NewGame()
    {
        for (int i = 0; i < Victory.Count; i++) announced[i] = false;
    }

    /// Sandbox / no-wizard start: default set, nothing announced.
    public static void ResetToDefault()
    {
        var def = Default();
        for (int i = 0; i < Victory.Count; i++) { enabled[i] = def[i]; announced[i] = false; }
    }

    /// Sandbox is endless by design (everything unlocked, no goal) — no victory should pop there.
    public static void DisableAll()
    {
        for (int i = 0; i < Victory.Count; i++) { enabled[i] = false; announced[i] = false; }
    }

    // ---- Save / load ---------------------------------------------------------------------------
    public static bool[] ExportEnabled() => (bool[])enabled.Clone();
    public static bool[] ExportAnnounced() => (bool[])announced.Clone();

    public static void ImportEnabled(bool[] v) => CopyInto(enabled, v);
    public static void ImportAnnounced(bool[] v) => CopyInto(announced, v);

    static void CopyInto(bool[] dst, bool[] src)
    {
        // Absent in an old save -> null -> leave the defaults. Otherwise copy what fits, so a save
        // written before a new condition was appended still loads (the new slot stays its default).
        if (src == null) return;
        int n = Mathf.Min(dst.Length, src.Length);
        for (int i = 0; i < dst.Length; i++) dst[i] = i < n ? src[i] : dst[i];
    }
}
