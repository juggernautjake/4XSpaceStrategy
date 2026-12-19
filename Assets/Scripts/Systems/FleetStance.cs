using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// FLEET STANCE (2026-12-18, docs/decisions-2026-12-18.md item 6, docs/combat-instance-design.md)
//
// "Give the player an option to be offered a battle only above a ship size, set in Settings or with a
//  fleet behaviour button shown when an owned fleet is selected." [Raptok, decisions item 6]
//
// The Behaviour button (FleetCommandBar -> FleetBehaviourPopup) carries two things: the battle prompt rule
// (BattlePrompt.cs) and, because a "how should this fleet behave" button that cannot say "do not fight" would
// be a strange button, a COMBAT STANCE. The battle instance is not built yet, so a stance acts on the 4X-world
// combat that exists today (CombatManager shoots, CombatFlight flies the fight, SquadronAI / StanceAI move):
//
//   AGGRESSIVE  pursue and engage: the ship (with its squadron-mates of the same stance) is sent to close on
//               the nearest hostile its group can see (SquadronAI.SensorRange), as the Aggressive protocol does.
//               StanceAI issues the move.
//   DEFENSIVE   engage what comes into weapon range and fly back to station afterwards. This IS today's
//               behaviour for a ship with no squadron orders: CombatManager fires at anything in reach, and
//               CombatFlight's pilot is tethered to the ship's station and returns to it when the fight ends.
//               An explicit Defensive therefore changes nothing for a loose ship; on a ship in an Aggressive or
//               Evade-and-Report squadron it keeps that ship out of the squadron's intercept / run orders.
//   EVASIVE     avoid combat: does not fly to meet contacts (CombatFlight's contact scan skips it), flies the
//               Evade manoeuvre in a fight, and StanceAI moves it AWAY from the nearest hostile it can see (to
//               its squadron's rally point if one is set). It still RETURNS FIRE — a gun that is already
//               bearing costs nothing to use — but only at a hostile that is itself shooting at our side.
//   HOLD FIRE   passive: never fires (point defence still swats incoming rounds, as the Hold Fire protocol
//               always has), never flies to meet a contact, flies Evade if caught. For scouts and cargo.
//
// ---- WHERE A STANCE COMES FROM — most specific first ------------------------------------------
//
//   1. the ship's own stance (Unit.stance), set with only some of a fleet's ships selected;
//   2. its fleet's stance (Fleets.StanceOf), set with the whole fleet selected;
//   3. otherwise NOTHING is set, and the ship behaves exactly as it did before this file existed: its
//      squadron's protocol (Squadrons / SquadronAI) if it is in one, CombatManager's proximity rule if not.
//
// An explicit stance (1 or 2) REPLACES the squadron protocol's combat behaviour for that ship (hold fire,
// intercept, evade-and-report run). That is why a Behaviour choice always does what its button says. The
// protocol's other jobs — escort station-keeping, patrol routes, withdraw-if-hurt — still run.
//
// DEFAULT = Inherit (0) everywhere, on every ship and fleet, in every older save: today's behaviour, exactly.
// ============================================================================================

/// A ship's or fleet's combat stance. Ordinals are SERIALIZED (UnitDTO.stance, FleetDTO.stance) — append only.
public enum CombatStance
{
    Inherit = 0,      // not set at this level: fall through (ship -> fleet -> squadron protocol / proximity rule)
    Aggressive = 1,
    Defensive = 2,
    Evasive = 3,
    HoldFire = 4,
}

public static class FleetStance
{
    /// Raised when any ship's or fleet's stance or battle-prompt rule changes (the command bar re-tints).
    public static event System.Action OnChanged;
    internal static void Changed() => OnChanged?.Invoke();

    // ============================================================================================
    // ASKING
    // ============================================================================================

    /// The stance explicitly set for this ship (its own, else its fleet's), or Inherit when neither is set.
    public static CombatStance Explicit(Unit u)
    {
        if (u == null) return CombatStance.Inherit;
        if (u.stance != CombatStance.Inherit) return u.stance;
        if (!Fleets.AnyStance) return CombatStance.Inherit;   // the common case: no lookups at all
        int f = FleetOfShip(u);
        return f >= 1 ? Fleets.StanceOf(f) : CombatStance.Inherit;
    }

    /// Has this ship (or its fleet) been given a stance? False = it runs on its squadron protocol, as before.
    public static bool HasExplicit(Unit u) => Explicit(u) != CombatStance.Inherit;

    /// The stance this ship is ACTUALLY following, for display: the explicit one, else what its squadron
    /// protocol amounts to (Aggressive / Hold Fire / Evade-and-Report -> Evasive; everything else, and no
    /// squadron at all, is Defensive — CombatManager's proximity rule, today's default).
    public static CombatStance Effective(Unit u)
    {
        var s = Explicit(u);
        if (s != CombatStance.Inherit) return s;
        var o = Squadrons.OrdersFor(u);
        if (o == null) return CombatStance.Defensive;
        switch (o.protocol)
        {
            case SquadronProtocol.Aggressive: return CombatStance.Aggressive;
            case SquadronProtocol.HoldFire: return CombatStance.HoldFire;
            case SquadronProtocol.EvadeAndReport: return CombatStance.Evasive;
            default: return CombatStance.Defensive;
        }
    }

    /// Never shoots (point defence aside). Replaces CombatManager's / CombatFlight's old Squadrons.HoldingFire
    /// check: an explicit stance decides; with none set, the squadron's Hold Fire protocol decides, as before.
    public static bool HoldingFire(Unit u)
    {
        var s = Explicit(u);
        return s == CombatStance.Inherit ? Squadrons.HoldingFire(u) : s == CombatStance.HoldFire;
    }

    /// An explicit Evasive or Hold Fire stance: does not go looking for a fight, flies Evade when caught in one.
    /// (Squadron protocols are deliberately NOT included: Hold Fire / Evade-and-Report squadrons fly as before.)
    public static bool AvoidsCombat(Unit u)
    {
        var s = Explicit(u);
        return s == CombatStance.Evasive || s == CombatStance.HoldFire;
    }

    /// May an EVASIVE ship fire at `target`? Only if that hostile is shooting at our side right now ("returns
    /// fire"). Every other stance may fire at anything CombatManager picked (HoldFire is handled separately).
    public static bool MayFireAt(Unit u, Unit target)
    {
        if (target == null) return false;
        if (Explicit(u) != CombatStance.Evasive) return true;
        var theirs = CombatManager.TargetOf(target);
        return theirs != null && theirs.owner == u.owner;
    }

    /// Is this ship governed by an explicit stance rather than its squadron's contact reactions? SquadronAI
    /// leaves such ships out of its intercept / evade-and-report moves (StanceAI moves the Aggressive and Evasive
    /// ones; Defensive and Hold Fire ones stay put), so the two never fight over one ship.
    public static bool OverridesProtocol(Unit u) => HasExplicit(u);

    static int FleetOfShip(Unit u)
    {
        int g = ControlGroups.GroupOf(u);
        return g >= 1 ? Fleets.FleetOf(g) : 0;
    }

    // ============================================================================================
    // SETTING — for scripts and the Behaviour popup
    // ============================================================================================

    /// Set one ship's own stance (Inherit clears it, so it follows its fleet / squadron again).
    public static void SetShip(Unit u, CombatStance s)
    {
        if (u == null) return;
        u.stance = s;
        Changed();
    }

    /// Set every listed ship's own stance.
    public static void SetShips(IReadOnlyList<Unit> ships, CombatStance s)
    {
        if (ships == null) return;
        for (int i = 0; i < ships.Count; i++) if (ships[i] != null) ships[i].stance = s;
        Changed();
    }

    /// Set a fleet's stance (Fleets 1..6). Its ships' own stances are cleared, as CombatOrders.FocusFleet clears
    /// per-ship focus: "the whole fleet is Evasive" must not quietly mean "all of it except the two ships I set
    /// separately ten minutes ago".
    public static void SetFleet(int fleet, CombatStance s)
    {
        CommandBus.NoteDirect("FleetStance.SetFleet");   // co-op: player actions go through PlayerCommands
        if (!Fleets.Valid(fleet)) return;
        Fleets.SetStance(fleet, s);
        foreach (var u in Fleets.Ships(fleet)) u.stance = CombatStance.Inherit;
        Changed();
    }

    /// The stance a scope agrees on, or null when its ships differ. `fleet` >= 1 reads the fleet's own value.
    public static CombatStance? Common(IReadOnlyList<Unit> ships, int fleet)
    {
        if (fleet >= 1) return Fleets.StanceOf(fleet);
        if (ships == null || ships.Count == 0) return null;
        var first = ships[0] != null ? ships[0].stance : CombatStance.Inherit;
        for (int i = 1; i < ships.Count; i++)
            if (ships[i] != null && ships[i].stance != first) return null;
        return first;
    }

    /// The save loader: clamp whatever was stored into range (an unknown ordinal from a newer build = Inherit).
    public static void LoadInto(Unit u, int stance, int prompt, int size)
    {
        if (u == null) return;
        u.stance = stance >= 0 && stance <= (int)CombatStance.HoldFire ? (CombatStance)stance : CombatStance.Inherit;
        u.battlePrompt = prompt >= 0 && prompt <= (int)BattlePromptMode.Never ? (BattlePromptMode)prompt : BattlePromptMode.Inherit;
        u.battlePromptSize = BattlePrompt.LoadedSize(u.battlePrompt, size);
    }

    // ============================================================================================
    // WORDS
    // ============================================================================================

    public static string Name(CombatStance s) => s switch
    {
        CombatStance.Aggressive => "Aggressive",
        CombatStance.Defensive => "Defensive",
        CombatStance.Evasive => "Evasive",
        CombatStance.HoldFire => "Hold fire",
        _ => "Squadron orders",
    };

    public static string Tip(CombatStance s) => s switch
    {
        CombatStance.Aggressive =>
            "AGGRESSIVE — goes after any hostile its group can see and engages it, stopping just inside " +
            "weapons range.",
        CombatStance.Defensive =>
            "DEFENSIVE — engages whatever comes within weapons range, does not chase, and flies back to its " +
            "station when the fight is over. What every ship does by default.",
        CombatStance.Evasive =>
            "EVASIVE — avoids combat. Moves away from any hostile it sees (to its squadron's rally point if one " +
            "is set) and does not fly to meet contacts. Still returns fire at anything shooting at your ships.",
        CombatStance.HoldFire =>
            "HOLD FIRE — passive. Never shoots and never goes looking for a fight; point defence still swats " +
            "incoming missiles. For scouts, cargo and anything slipping past.",
        _ =>
            "SQUADRON ORDERS — no stance of its own: follows its squadron's protocol (Defensive if it has none), " +
            "as ships always have.",
    };
}
