using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// BATTLE PROMPT — "Take command / Auto-resolve?", and when to ask it (2026-12-18)
//
// "Take command / Auto-resolve. Ask every time at first. Give the player an option to be offered a battle
//  only above a ship size, set in Settings or with a fleet behaviour button shown when an owned fleet is
//  selected." [Raptok, docs/decisions-2026-12-18.md item 6; docs/combat-instance-design.md step 2, "Choose"]
//
// 2026-12-18: StrategicBattle.OnEngage (called by CombatManager when a ship is about to open fire) asks
// ShouldAsk for every space battle a player fleet starts; "Auto-resolve" is the fight in the 4X world by
// CombatManager, as before; "Take command" opens the battle instance (docs/combat-instance-design.md). This file
// is the rule it consults and the settings behind it (saved with the game):
//
//   ALWAYS ASK   (the default)  every battle offers Take command / Auto-resolve.
//   AT SIZE      only ask when the ENEMY side has at least one ship of size class X or larger
//                (ShipOutlines.SizeClass: Squadron < Light < Medium < Destroyer < Cruiser < Battleship <
//                Dreadnought < Titan). Smaller fights auto-resolve.
//   NEVER        always auto-resolve.
//
// Where the rule comes from, per ship, most specific first: the ship's own (Unit.battlePrompt), its fleet's
// (Fleets.PromptOf), then the global default in Settings > Gameplay > Battles (PlayerPrefs — it is the
// player's taste, not part of a save, like AutoRoads.DefaultOn). A side made of ships with different rules
// is ASKED if ANY of them would ask: asking about a battle the player did not care about costs one click,
// auto-resolving one they wanted to fight costs the battle.
// ============================================================================================

/// How a ship / fleet / the game decides whether to offer a battle. SERIALIZED (UnitDTO, FleetDTO, PlayerPrefs)
/// — append only.
public enum BattlePromptMode
{
    Inherit = 0,    // not set at this level (ship -> fleet -> Settings default). The global default is never Inherit.
    AlwaysAsk = 1,
    AtSize = 2,
    Never = 3,
}

public static class BattlePrompt
{
    const string ModePref = "BattlePrompt.Mode", SizePref = "BattlePrompt.Size";
    const int DefaultSize = (int)ShipOutlines.SizeClass.Cruiser;
    const int MaxSize = (int)ShipOutlines.SizeClass.Titan;

    static int globalMode = -1, globalSize = -1;   // read lazily: PlayerPrefs must not be touched from a static initializer

    // ============================================================================================
    // THE QUESTION THE BATTLE INSTANCE WILL ASK
    // ============================================================================================

    /// Should the player be offered "Take command / Auto-resolve" for a battle between `mine` (the player's
    /// ships in it) and `enemy` (the hostile ships in it)? False = auto-resolve without asking.
    ///
    /// Called by StrategicBattle.OnEngage (see the header).
    public static bool ShouldAsk(IReadOnlyList<Unit> mine, IReadOnlyList<Unit> enemy)
    {
        int largestEnemy = LargestClass(enemy);

        bool anyShip = false;
        if (mine != null)
            for (int i = 0; i < mine.Count; i++)
            {
                var u = mine[i];
                if (u == null || u.IsDestroyed) continue;
                anyShip = true;
                Resolve(u, out var mode, out int size);
                if (Asks(mode, size, largestEnemy)) return true;   // ANY ship that would ask makes the side ask
            }

        // No ships of ours listed (a world's defences, say): the Settings default decides.
        if (!anyShip) return Asks(GlobalMode, GlobalSize, largestEnemy);
        return false;
    }

    static bool Asks(BattlePromptMode mode, int size, int largestEnemy) => mode switch
    {
        BattlePromptMode.Never => false,
        BattlePromptMode.AtSize => largestEnemy >= size,
        _ => true,   // AlwaysAsk (and anything unexpected: asking is the safe answer)
    };

    /// The rule this ship actually follows: its own, else its fleet's, else the Settings default.
    public static void Resolve(Unit u, out BattlePromptMode mode, out int size)
    {
        if (u != null && u.battlePrompt != BattlePromptMode.Inherit)
        { mode = u.battlePrompt; size = u.battlePromptSize; return; }

        int g = u != null ? ControlGroups.GroupOf(u) : 0;
        int f = g >= 1 ? Fleets.FleetOf(g) : 0;
        if (f >= 1 && Fleets.PromptOf(f) != BattlePromptMode.Inherit)
        { mode = Fleets.PromptOf(f); size = Fleets.PromptSizeOf(f); return; }

        mode = GlobalMode; size = GlobalSize;
    }

    /// The largest size class among these ships, or -1 for none.
    public static int LargestClass(IReadOnlyList<Unit> ships)
    {
        int best = -1;
        if (ships == null) return best;
        for (int i = 0; i < ships.Count; i++)
        {
            var u = ships[i];
            if (u == null || u.IsDestroyed) continue;
            best = Mathf.Max(best, (int)SizeClassOf(u));
        }
        return best;
    }

    /// A ship's size class. A designed ship's comes from its hull's base size (ShipOutlines.ClassOf, the same
    /// bands its map marker uses); a catalogue ship's from its class, mapped onto the same ladder.
    public static ShipOutlines.SizeClass SizeClassOf(Unit u)
    {
        if (u == null) return ShipOutlines.SizeClass.Light;
        if (u.FromDesign)
        {
            ShipDesign d = null;
            try { d = u.BuiltDesign; } catch { d = null; }
            if (d != null && !string.IsNullOrEmpty(d.hull)) return ShipOutlines.ClassOf(d.hull);
        }
        switch (u.type)
        {
            case UnitType.Fighter: case UnitType.FighterII: case UnitType.FighterIII: case UnitType.Bomber:
                return ShipOutlines.SizeClass.Squadron;
            case UnitType.Miner: case UnitType.Transport: case UnitType.Terraformer: case UnitType.ScienceVessel:
            case UnitType.Explorer: case UnitType.ConstructionShip: case UnitType.ColonyShip:
                return ShipOutlines.SizeClass.Medium;
            case UnitType.Frigate: return ShipOutlines.SizeClass.Destroyer;
            case UnitType.Cruiser: return ShipOutlines.SizeClass.Cruiser;
            case UnitType.Carrier: case UnitType.BattleStation: return ShipOutlines.SizeClass.Battleship;
            case UnitType.Dreadnought: return ShipOutlines.SizeClass.Dreadnought;
            case UnitType.MegaStation: return ShipOutlines.SizeClass.Titan;
            default:
                // The other stations are big but harmless; scouts, probes and research hulls are light.
                return u.Info != null && u.Info.isStation ? ShipOutlines.SizeClass.Cruiser : ShipOutlines.SizeClass.Light;
        }
    }

    // ============================================================================================
    // THE SETTINGS DEFAULT (PlayerPrefs)
    // ============================================================================================

    public static BattlePromptMode GlobalMode
    {
        get
        {
            if (globalMode < 0)
            {
                try { globalMode = PlayerPrefs.GetInt(ModePref, (int)BattlePromptMode.AlwaysAsk); } catch { globalMode = 1; }
                if (globalMode < 1 || globalMode > (int)BattlePromptMode.Never) globalMode = (int)BattlePromptMode.AlwaysAsk;
            }
            return (BattlePromptMode)globalMode;
        }
    }

    public static int GlobalSize
    {
        get
        {
            if (globalSize < 0) { try { globalSize = ClampSize(PlayerPrefs.GetInt(SizePref, DefaultSize)); } catch { globalSize = DefaultSize; } }
            return globalSize;
        }
    }

    /// Set the Settings default. Inherit is not a global value and is read as Always ask.
    public static void SetGlobal(BattlePromptMode mode, int size)
    {
        if (mode == BattlePromptMode.Inherit) mode = BattlePromptMode.AlwaysAsk;
        globalMode = (int)mode;
        globalSize = ClampSize(size);
        try { PlayerPrefs.SetInt(ModePref, globalMode); PlayerPrefs.SetInt(SizePref, globalSize); PlayerPrefs.Save(); } catch { }
        FleetStance.Changed();
    }

    // ============================================================================================
    // PER SHIP / PER FLEET — for scripts and the Behaviour popup
    // ============================================================================================

    public static void SetShips(IReadOnlyList<Unit> ships, BattlePromptMode mode, int size)
    {
        if (ships == null) return;
        size = ClampSize(size);
        for (int i = 0; i < ships.Count; i++)
        {
            var u = ships[i];
            if (u == null) continue;
            u.battlePrompt = mode; u.battlePromptSize = size;
        }
        FleetStance.Changed();
    }

    /// Set a fleet's rule, clearing its ships' own (see FleetStance.SetFleet for why).
    public static void SetFleet(int fleet, BattlePromptMode mode, int size)
    {
        CommandBus.NoteDirect("BattlePrompt.SetFleet");   // co-op: player actions go through PlayerCommands
        if (!Fleets.Valid(fleet)) return;
        Fleets.SetPrompt(fleet, mode, size);
        foreach (var u in Fleets.Ships(fleet)) { u.battlePrompt = BattlePromptMode.Inherit; u.battlePromptSize = DefaultSize; }
        FleetStance.Changed();
    }

    public static int ClampSize(int size) => Mathf.Clamp(size, 0, MaxSize);

    /// A loaded size: an older save stored 0 under "not set"; only AtSize reads the size, so any other mode
    /// gets the default back (the popup then starts the size picker at Cruiser rather than Squadron).
    public static int LoadedSize(BattlePromptMode mode, int size)
        => mode == BattlePromptMode.AtSize ? ClampSize(size) : DefaultSize;

    // ============================================================================================
    // WORDS (no ≥ sign: it is not in the UI font — tools/check-ui-glyphs.mjs)
    // ============================================================================================

    public static string ClassName(int size) => ((ShipOutlines.SizeClass)ClampSize(size)).ToString();

    public static string Describe(BattlePromptMode mode, int size) => mode switch
    {
        BattlePromptMode.AlwaysAsk => "Always ask",
        BattlePromptMode.AtSize => $"Ask if enemy has {ClassName(size)} or larger",
        BattlePromptMode.Never => "Never ask (auto-resolve)",
        _ => $"Game default ({Describe(GlobalMode, GlobalSize)})",
    };

    /// The Settings button's cycle: Always ask, then AtSize Light .. Titan, then Never, then round again.
    public static void CycleGlobal()
    {
        var m = GlobalMode; int s = GlobalSize;
        if (m == BattlePromptMode.AlwaysAsk) SetGlobal(BattlePromptMode.AtSize, (int)ShipOutlines.SizeClass.Light);
        else if (m == BattlePromptMode.AtSize && s < MaxSize) SetGlobal(BattlePromptMode.AtSize, Mathf.Max(s + 1, (int)ShipOutlines.SizeClass.Light));
        else if (m == BattlePromptMode.AtSize) SetGlobal(BattlePromptMode.Never, s);
        else SetGlobal(BattlePromptMode.AlwaysAsk, s);
    }
}
