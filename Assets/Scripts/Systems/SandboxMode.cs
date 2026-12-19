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
//   * every technology OF THE PLAYER'S SPECIES is researched (the general tree plus its own civ techs; since
//     2026-12-18 never another race's — decisions-2026-12-18b answer 2) and the empire is at its top level
//     (UnlockEverything) — a real grant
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

    /// Every technology of the player's species researched, silently (Import: no per-tech notification), and
    /// the top empire level. Another species' civ techs are left out (only your own species' tech).
    public static void UnlockEverything()
    {
        TechManager.Import(TechDatabase.AllIdsFor(SpeciesManager.CurrentIndex));
        EmpireTech.SetLevel(EmpireTech.MaxLevel);
    }

    /// THE SPECIES TOGGLE (2026-12-18, decisions-2026-12-18b answer 2; Sandbox window "Species" row, Dev Mode or
    /// Sandbox): play as another species. Swaps everything that is "your species'":
    ///   * the species itself (SpeciesManager.Select: habitability, indexes, names, art, economy profile, the
    ///     buildings it may build — requiredSpecies and SpeciesEconomy read it live);
    ///   * its tech: Sandbox re-grants the new species' whole tree (UnlockEverything), the Dev "all tech" grant is
    ///     re-done for it; otherwise the old race's civ techs simply stop applying (TechManager.Recompute and
    ///     IsVisible skip another species' techs) and the new race's are open to research;
    ///   * ship parts (ShipComponents.UnlockedFor reads the species) and the STANDARD designs, regenerated in the
    ///     new race's style with its own blocks (RaceDesigns.RestyleStandard). The player's own designs are kept;
    ///     one holding the old race's blocks reads "contains ... blocks" and won't build until edited.
    /// Returns a one-line summary for the window's status line.
    public static string SwitchSpecies(int index)
    {
        if (!GameMode.DevMode && !On) return "Switching species needs Dev Mode or Sandbox Mode.";
        int before = SpeciesManager.CurrentIndex;
        SpeciesManager.Select(index);
        int now = SpeciesManager.CurrentIndex;
        if (On) UnlockEverything();
        else if (DevCheats.AllTechGranted) { DevCheats.SetAllTech(false); DevCheats.SetAllTech(true); }
        else TechManager.Recompute();
        TechManager.NotifyChanged();
        TechHooks.MarkDirty();
        int restyled = RaceDesigns.RestyleStandard();
        GameMode.NotifyChanged();   // panels that list buildings / parts rebuild
        var sp = SpeciesManager.Current;
        string name = sp != null ? sp.name : "species " + now;
        return before == now ? $"Already playing as the {name}."
            : $"Now playing as the {name}: their tech, buildings and ship parts; {restyled} standard design(s) restyled.";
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
