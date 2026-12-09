using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// RIVAL FLEETS (2026-12-09, outline §9: "AI builds … expands … exploits its worlds"; personality "toward
// certain ship roles")
//
// Every rival civilisation keeps a GARRISON of warships at its worlds, built from what it has researched:
//   size     — 2 + one per world it holds, capped at MaxPerFaction (8);
//   classes  — Fighter always; Frigate with Destroyer Hulls, Cruiser with Cruiser Hulls, Carrier with
//              Battleship Hulls, Dreadnought with Dreadnought Hulls (FactionResearch's own tree), the
//              PREFERRED ROLE leaning the pick (a Carrier/Firepower empire builds the big hulls; a
//              Scout/Raider or Hunter one builds many small ones);
//   pace     — one ship per BuildDays per faction, at its most populous world (a slow build-up, never a
//              sudden fleet);
//   posture  — docked at its worlds, spread across them. Combat is the existing CombatManager: a
//              rival at war with the player (FactionRelation.Enemy) engages player ships that come into
//              range, and vice versa. Allies and neutrals garrison but don't shoot.
// Ships are ordinary Units owned by the faction, saved with the fleet (UnitDTO.ownerId) and hidden by the
// fog like any foreign ship (VisibilityService.FoggedForPlayer / FogGhosts).
// ============================================================================================
public static class RivalFleets
{
    public const int MaxPerFaction = 8;
    const float BuildDays = 25f;

    static readonly Dictionary<int, float> clock = new Dictionary<int, float>();
    static readonly HashSet<int> warned = new HashSet<int>();

    public static void Reset() { clock.Clear(); warned.Clear(); }

    public static int Target(int worlds) => Mathf.Clamp(2 + worlds, 2, MaxPerFaction);

    public static void Tick(float dtDays)
    {
        var um = UnitManager.Instance;
        if (um == null || SystemContext.Galaxy == null || dtDays <= 0f) return;

        foreach (var f in FactionManager.All)
        {
            if (f == null || f.relation == FactionRelation.Player || FactionAI.ProfileFor(f) == null) continue;
            clock.TryGetValue(f.id, out float t);
            t += dtDays;
            if (t < BuildDays) { clock[f.id] = t; continue; }
            clock[f.id] = 0f;

            // Its worlds, most populous first.
            var worlds = new List<CelestialBody>();
            foreach (var b in SystemContext.AllBodies()) if (b != null && b.owner == f && b.settled) worlds.Add(b);
            if (worlds.Count == 0) continue;
            worlds.Sort((a, c) => c.population.CompareTo(a.population));

            int have = 0;
            foreach (var u in um.Units) if (u != null && u.owner == f && !u.IsDestroyed) have++;
            if (have >= Target(worlds.Count)) continue;

            var type = Pick(f);
            var at = worlds[have % worlds.Count];   // spread the garrison across its worlds
            um.CreateUnit(type, f, at);
            // A rival AT WAR with the player arming for the first time is news: its garrisons will fire on
            // any of your ships — survey ships included — that come within range of its worlds.
            if (f.relation == FactionRelation.Enemy && warned.Add(f.id))
                NotificationManager.Instance?.Push($"{f.name} are arming",
                    $"Warships now guard {f.name} worlds. Keep unarmed ships clear of them, or escort them in.",
                    null, NotifKind.Danger);
        }
    }

    static UnitType Pick(Faction f)
    {
        var options = new List<UnitType> { UnitType.Fighter };
        if (FactionResearch.Has(f, "EN_HULL3")) options.Add(UnitType.Frigate);
        if (FactionResearch.Has(f, "EN_HULL4")) options.Add(UnitType.Cruiser);
        if (FactionResearch.Has(f, "EN_HULL5")) options.Add(UnitType.Carrier);
        if (FactionResearch.Has(f, "EN_HULL6")) options.Add(UnitType.Dreadnought);

        string role = FactionResearch.PreferredRole(f);
        bool bigShips = role == "Carrier" || role == "Firepower" || role == "LineCombatant" || role == "Saturation";
        // Big-ship empires take the biggest hull they have most of the time; small-ship ones the smallest
        // two; everyone else a fair pick.
        if (bigShips && Random.value < 0.6f) return options[options.Count - 1];
        if (!bigShips && (role == "ScoutRaider" || role == "Hunter") && Random.value < 0.6f)
            return options[options.Count > 1 && Random.value < 0.5f ? 1 : 0];
        return options[Random.Range(0, options.Count)];
    }
}
