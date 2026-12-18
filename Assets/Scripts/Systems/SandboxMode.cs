using System.Collections.Generic;

// ============================================================================================
// SANDBOX MODE (2026-12-18, docs/decisions-2026-12-18.md item 2 and "Sandbox Mode start")
//
// "In Sandbox Mode there will be no research tree, everything will be unlocked. In gameplay mode (dev
// mode) only allow what is unlocked." / "Sandbox mode should not generate a whole galaxy. Just load into a
// basic star system with no planets. Player may add planets or other solar systems as needed. Allow
// spawning of ships both friendly and hostile. (2 rival teams)"
//
// A flag on the GAME, not the session: saved in SaveGame.sandbox and restored on load. While it is on:
//   * every technology is researched and the empire is at its top level (UnlockEverything) — a real grant
//     through TechManager.Import, so every IsResearched check (buildings, hulls, parts) sees it;
//   * the Research button is hidden and the Research window refuses to open (ResearchWindow.Toggle);
//   * the dev ship spawns may use every hull (HullAllowed). Outside Sandbox they spawn only hulls the
//     player's research has unlocked, Dev Mode or not.
// The start itself is GameManager.GenerateSandbox: one star, no planets, no rival homeworlds, no opening
// tutorial. The two teams are the player and Hostile (the first faction at war with the player).
// ============================================================================================
public static class SandboxMode
{
    public static bool On { get; private set; }

    /// Switch the game's sandbox flag (a new sandbox, a load, or any other new game turning it off).
    public static void Set(bool on)
    {
        bool was = On;
        On = on;
        if (on) UnlockEverything();
        if (was != on) GameMode.NotifyChanged();   // the HUD hides / shows the Research button
    }

    /// Every technology researched, silently (Import: no per-tech notification), and the top empire level.
    public static void UnlockEverything()
    {
        var all = new List<string>();
        foreach (var t in TechDatabase.All) all.Add(t.id);
        TechManager.Import(all);
        EmpireTech.SetLevel(EmpireTech.MaxLevel);
    }

    /// The hostile team: the first faction at war with the player.
    public static Faction Hostile
    {
        get
        {
            foreach (var f in FactionManager.All)
                if (f != null && f.relation == FactionRelation.Enemy) return f;
            return null;
        }
    }

    /// May a dev tool spawn this hull? Sandbox: any. Otherwise only one the player's research has unlocked
    /// (HullNeed ignores Dev Mode, unlike HullUnlocked).
    public static bool HullAllowed(HullBalance h) => h != null && (On || ShipDesignLibrary.HullNeed(h) == null);
}
