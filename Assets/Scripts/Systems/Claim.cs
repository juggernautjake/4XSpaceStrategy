using System.Collections.Generic;
using UnityEngine;

/// Where a world stands with you. Ordered: each stage implies the ones before it.
public enum WorldStage
{
    Unexplored,   // you know it's there and nothing else
    Surveyed,     // you've mapped it, but it's nobody's
    Claimed,      // legally yours. Nobody lives there.
    Settled,      // people live here
    Foreign       // somebody else's
}

// ============================================================================================
// CLAIMING AND SETTLING
//
// Two stages, deliberately separate, because they answer different questions and have different costs:
//
//   CLAIM   — "this world is mine." Survey it, have a ship there, plant a beacon, pay for it. Habitability
//             is IRRELEVANT: claiming a lifeless rock is the normal case, and the point. A claim is what
//             lets you spend the next hour terraforming a world without a rival taking it out from under
//             you.
//   SETTLE  — "people live here." Requires the world to actually be liveable, which for almost every
//             world means terraforming a claim you already hold. This is the real commitment.
//
// The order matters and it's the whole shape of the mid-game: claim the rock, terraform the rock, settle
// the rock. Anything that lets you skip to the end — a free city on a moon you happen to own — collapses
// that into nothing.
//
// WHY THIS EXISTS AS A FILE
// "Is this world settled?" used to be answered by asking about its side effects: cities > 0, or a City in
// `buildings`. Those are things that HAPPEN when you settle, not the fact of settling, and each caller
// picked a different one. ColonyManager.TickColony ran for every owner==Player body and opened with
// `if (b.cities < 1) b.cities = 1;` — so the home world's moons, which were Player-owned by birthright
// back then and meant to be bare rock, were handed a city on the first tick. (The moons are not owned at
// all any more — see CelestialBody.cradleMoon — but the same bug would now fire on the first world you
// actually claim, which is worse.) Free, instant, no ship, no habitability
// check, no cost. The other half of the system asked politely for a colony ship and 40% habitability
// while this handed the same thing out for nothing.
//
// 2026-12-13 — CLAIMING IS NO LONGER A PLAYER ACTION. "Remove 'Claim This World' system. I only want
// players to be able to send something to harvest its materials, stay in orbit over it, attack it, or a
// colony ship to settle it." The claim beacon, its conditions and cost, and the Settle button that
// followed it are gone from the Inspector, the Planet View and the right-click menu. A world becomes
// the player's when a colony ship lands (UnitManager.FoundColony) or as the starting world
// (HomeworldOnboarding). Owned-but-unsettled still exists — a landing walked away from, or a claim in an
// old save — so the stage below stays, and the colony ship order accepts such a world.
// Nothing here was saved: `owner` and `settled` live on CelestialBody, and old saves load unchanged.
// ============================================================================================
public static class Claim
{
    public static bool IsClaimed(CelestialBody b) => b != null && b.owner != null;
    public static bool IsMine(CelestialBody b) => b != null && b.owner == FactionManager.Player;
    public static bool IsSettled(CelestialBody b) => b != null && b.settled;

    /// Will the player's colony ship take this world? Any world not the player's, as before — and now
    /// that there is no Settle button, the player's own EMPTY worlds too (a landing walked away from, an
    /// old save's claim), or they would be stuck owned and unsettled for good. Not while a landing or the
    /// starting capitol is already pending there: that placement is the settling. `ship`, when given, must
    /// be the player's for the owned-world case — a rival's ship never gets the player's empty world.
    public static bool ColonyShipMayTarget(CelestialBody b, Unit ship = null)
        => b != null && (b.owner != FactionManager.Player
            || ((ship == null || ship.owner == FactionManager.Player)
                && !b.settled && !ColonyLanding.AwaitingOn(b) && !HomeworldOnboarding.AwaitingCapitol(b)));

    public static WorldStage StageOf(CelestialBody b)
    {
        if (b == null) return WorldStage.Unexplored;
        if (b.owner != null && b.owner != FactionManager.Player) return WorldStage.Foreign;
        if (b.settled) return WorldStage.Settled;
        if (b.owner == FactionManager.Player) return WorldStage.Claimed;
        if (b.explorationProgress >= 1f) return WorldStage.Surveyed;
        return WorldStage.Unexplored;
    }

    public static string StageLabel(WorldStage s)
    {
        switch (s)
        {
            case WorldStage.Foreign: return "Foreign";
            case WorldStage.Settled: return "Settled";
            case WorldStage.Claimed: return "Claimed";
            case WorldStage.Surveyed: return "Surveyed";
            default: return "Unexplored";
        }
    }

    public static Color StageColor(WorldStage s)
    {
        switch (s)
        {
            case WorldStage.Foreign: return UITheme.Bad;
            case WorldStage.Settled: return UITheme.Good;
            case WorldStage.Claimed: return UITheme.Accent;
            case WorldStage.Surveyed: return UITheme.SubText;
            default: return UITheme.SubText;
        }
    }
}
