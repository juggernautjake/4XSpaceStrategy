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

    public static void Reset() { clock.Clear(); warned.Clear(); devClock.Clear(); fullAt.Clear(); }

    public static int Target(int worlds) => Mathf.Clamp(2 + worlds, 2, MaxPerFaction);

    // ============================================================================================
    // RIVAL WORLDS DEVELOP (outline §9: "AI builds necessary buildings … exploits its worlds")
    //
    // Each rival world grows a real surface, one structure per DevelopDays, in the order a colony needs
    // them: its capitol, then farm, power, mine, housing and storage, repeating until the world holds
    // 3 + population/15 structures (max 14). Placed with the player's rules (SurfaceBuildManager.FindSpot
    // + ForcePlace: dry ground, the right index ground, capital range, free cells) — except the survey
    // gate, which is about what the PLAYER has read: a rival knows its own world.
    // a structure that fits nowhere is skipped for the next. They produce nothing for anyone — rival
    // economies are abstract — but they stand on the map when the world is surveyed, and bombardment and
    // planetcrackers wreck them like any other building.
    // ============================================================================================
    const float DevelopDays = 18f;
    static readonly Dictionary<CelestialBody, float> devClock = new Dictionary<CelestialBody, float>();
    // Worlds where the last development pass found room for nothing, and their building count then.
    static readonly Dictionary<CelestialBody, long> fullAt = new Dictionary<CelestialBody, long>();
    static readonly SurfaceBuildingType[] DevOrder =
    {
        SurfaceBuildingType.Farm, SurfaceBuildingType.CombustionPlant, SurfaceBuildingType.Mine,
        // City blocks, not Habitats: a rival world is run from a Planet Capitol, and the housing follows
        // the seat (2026-12-09 — SurfaceBuildManager.OfferedOn).
        SurfaceBuildingType.CityBlock, SurfaceBuildingType.StorageFacility, SurfaceBuildingType.SolarArray,
        SurfaceBuildingType.ResearchOutpost, SurfaceBuildingType.Factory,
    };

    static readonly PerfSection PerfSeat = PerfProbe.Section("Rival.SeatSearch");
    static readonly PerfSection PerfBuild = PerfProbe.Section("Rival.BuildSearch");
    static readonly PerfSection PerfGarrison = PerfProbe.Section("Rival.Garrison");
    static readonly PerfSection PerfSynergy = PerfProbe.Section("Rival.SynergyWarm");   // 2026-12-14: its own line, so a first-time race layout shows up by name

    static void Develop(float dtDays)
    {
        foreach (var b in SystemContext.AllBodies())
        {
            if (b == null || b.surface == null || !b.settled || b.owner == null
                || b.owner == FactionManager.Player || FactionAI.ProfileFor(b.owner) == null) continue;
            // Staggered by world id, so every rival world doesn't develop in the same frame.
            if (!devClock.TryGetValue(b, out float t)) t = Mathf.Abs(b.id * 7919) % (int)DevelopDays;
            t += dtDays;
            if (t < DevelopDays) { devClock[b] = t; continue; }
            devClock[b] = 0f;

            var built = SurfaceBuildManager.On(b);
            if (!CapitalRange.HasSeat(b))
            {
                // A world with no ground for a capitol failed the same ~50 ms whole-map search every cycle
                // (2026-12-14 agent play-test: Helymir II, a steady 53 ms hitch). Like fullAt below: once it
                // fails, wait until the world's buildings change before searching again.
                long seatKey = -1 - built.Count;
                if (fullAt.TryGetValue(b, out long seatWas) && seatWas == seatKey) continue;
                using (PerfSeat.Measure())
                {
                    // Near a lake or coast when the world has one (2026-12-09) — cities are founded by water.
                    if (SurfaceBuildManager.FindSeatSpot(b, SurfaceBuildingType.PlanetCapitol, out int cx, out int cy)
                        && SurfaceBuildManager.ForcePlace(b, SurfaceBuildingType.PlanetCapitol, cx, cy, 0))
                        fullAt.Remove(b);
                    else fullAt[b] = seatKey;
                }
                continue;
            }
            int cap = Mathf.Min(14, 3 + b.population / 15);
            // 2026-12-14 auto-roads: its roads (AutoRoads) are not development, so they never use up the cap.
            int devCount = AutoRoads.CountNonRoad(built);
            if (devCount >= cap) continue;
            // The capitol isn't in DevOrder: count from the first building after it, so the farm comes first.
            // A world whose limits are full fails every search below, every cycle. Once a pass places
            // nothing, wait until its building count changes (a structure lost or replaced by another count)
            // or its city limits change before searching again (2026-12-13: these failing searches were the play-test's stall).
            long fullKey = devCount * 1000003L ^ CapitalRange.LimitsSignature(b);   // limits grow with research too
            if (fullAt.TryGetValue(b, out long was) && was == fullKey) continue;
            int start = Mathf.Max(0, devCount - 1) % DevOrder.Length;
            bool placed = false;
            using var perfBuild = PerfBuild.Measure();
            for (int k = 0; k < DevOrder.Length; k++)
            {
                var type = DevOrder[(start + k) % DevOrder.Length];
                // Don't spiral the whole map for ground this world doesn't have anywhere.
                var info = SurfaceBuildingDatabase.Get(type);
                if (info != null && info.index != SurfaceIndexKind.None
                    && SurfaceIndex.Best(b, info.index) < SurfaceIndex.Floor(info.index)) continue;
                if (SurfaceBuildManager.FindSpot(b, type, out int x, out int y)
                    && SurfaceBuildManager.ForcePlace(b, type, x, y, 0)) { placed = true; break; }
            }
            if (placed) fullAt.Remove(b);
            else fullAt[b] = fullKey;
        }
    }

    public static void Tick(float dtDays)
    {
        var um = UnitManager.Instance;
        if (um == null || SystemContext.Galaxy == null || dtDays <= 0f) return;
        Develop(dtDays);

        foreach (var f in FactionManager.All)
        {
            if (f == null || f.relation == FactionRelation.Player || FactionAI.ProfileFor(f) == null) continue;
            clock.TryGetValue(f.id, out float t);
            // 2026-12-15 race military: a fast-building race's yards turn ships out sooner (RaceMilitary.buildTime).
            var rm = RaceMilitary.Of(f);
            t += dtDays / Mathf.Max(0.1f, rm.buildTime);
            if (t < BuildDays) { clock[f.id] = t; continue; }
            clock[f.id] = 0f;

            // Its worlds, most populous first.
            var worlds = new List<CelestialBody>();
            foreach (var b in SystemContext.AllBodies()) if (b != null && b.owner == f && b.settled) worlds.Add(b);
            if (worlds.Count == 0) continue;
            worlds.Sort((a, c) => c.population.CompareTo(a.population));

            int have = 0;
            // Warships only: a rival's Wormhole Gate / Fling Beacon (OrbitalStructures) is not garrison.
            foreach (var u in um.Units) if (u != null && u.owner == f && !u.IsDestroyed && !u.Info.isStation) have++;
            // The race's doctrine scales the garrison (a shoal keeps more, the Long Watch fewer but heavier).
            var doc = RaceDoctrine.For(f);
            int want = Target(worlds.Count);
            if (doc != null) want = Mathf.Clamp(Mathf.RoundToInt(want * doc.GarrisonMult(f)), 2, Mathf.RoundToInt(MaxPerFaction * 1.5f));
            // 2026-12-15 race military: the same spending buys more cheap hulls and fewer dear ones (RaceMilitary.cost).
            want = Mathf.Max(2, Mathf.RoundToInt(want / Mathf.Max(0.1f, rm.cost)));
            if (have >= want) continue;

            var type = Pick(f);
            var at = worlds[have % worlds.Count];   // spread the garrison across its worlds
            Unit rivalShip;
            using (PerfGarrison.Measure()) rivalShip = um.CreateUnit(type, f, at);
            using (PerfSynergy.Measure()) ShipSynergy.Warm(rivalShip);   // 2026-12-14 synergy: its race's standard layout, built now (once per race and class), not on the first hit
            // Heard only if you are looking at that yard (SimpleAudio.PlayShipLaunched gates rivals on Audibility).
            { var rivalAudio = SimpleAudio.Instance; if (rivalAudio != null) rivalAudio.PlayShipLaunched(rivalShip); }
            // A rival AT WAR with the player arming for the first time is news: its garrisons will fire on
            // any of your ships — survey ships included — that come within range of its worlds.
            if (f.relation == FactionRelation.Enemy && have == 0 && warned.Add(f.id))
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

        // Its race's hull habit first (RaceDoctrine.hullBias): the Forge-Host and the Long Watch field the
        // heaviest hull they can build, the Shoal the smallest two.
        var doc = RaceDoctrine.For(f);
        if (doc != null && doc.hullBias > 0 && Random.value < 0.65f) return options[options.Count - 1];
        if (doc != null && doc.hullBias < 0 && Random.value < 0.75f)
            return options[options.Count > 1 && Random.value < 0.5f ? 1 : 0];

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
