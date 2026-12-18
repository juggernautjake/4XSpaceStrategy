using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// CONQUEST AND OCCUPATION — a world changes owner by force (2026-12-18, ground warfare stage G1)
//
// "Conquest: the world changes owner when the attacker holds the Capitol region and any remaining defenders
//  can no longer resist. The planet's garrison and militia strength drops below a threshold, and it can
//  surrender. Occupation: a conquered world gets occupation unrest for a time, scaled by how much was
//  destroyed and how many people died, before it produces normally." [docs/ground-warfare-design.md §2.3]
//
// THE RULE: the invader holds the CAPITAL region and the world's garrison + militia are below
// SurrenderFraction (60%) of their maximum. Checked after every battle and once a day.
//
// NOTHING IN THE GAME CHANGED OWNER BY FORCE BEFORE THIS. Ownership is `CelestialBody.owner` (a Faction
// reference) and almost every system reads it live, every tick (ColonyManager.TickColony, FactionAI.GrowWorlds,
// RivalFleets.Develop, Bombardment, CityStock.Maintain, nameplates comparing their shown owner). What DOES
// cache something keyed on the world or its owner, and is refreshed here:
//   PowerGrid.Invalidate            grid topology, and through it CapitalRange, SurfaceSynergy, Industry
//   SurfaceLabor / CoreBuildings    the player's workforce and "have I built X" counts
//   SystemPresence.Invalidate       "is the player present in this system" memo
//   SpeciesEconomy / RaceResources  the owner race's economy profile (the world's race changes)
//   SurfaceIndex.InvalidateStats    per-world index stats (the fertile index depends on the race)
//   WaterSupply.Invalidate          seat sites (whether the race drinks)
//   the owner ring                  UnitManager.RefreshOwnerRingOf + FogOwnerRings.ShowIfSensed
//   fog                             a world the player takes is revealed (BodyFog removed, appearance re-applied)
//   StarSystemData.owner            passes to the conqueror if the loser has no other world in the system
//   UI                              UnitManager.NotifyUnitsChanged, PlanetViewWindow.RefreshIfShowing
// NOT handled (G1 only lets the player take rival worlds; a rival taking a player world is not built):
//   the player's HomePlanet, SurfaceBuildQueue jobs, TerraformManager jobs and CityStock ledgers on a world
//   the PLAYER loses (CityStock.Maintain already re-homes ledgers of a lost world). RivalTactics guard posts
//   whose `home` was this world keep it until their next re-post.
//
// WHAT THE CONQUEROR GETS: the world as it stands — buildings kept but damaged (x0.8 health, at least 10%),
// 15% of the people lost in the fall, the old owner's divisions there captured (removed), the invader's
// divisions there become its garrison, every region now the conqueror's, a garrison at 25% and no militia
// (the people won't fight for you yet). OCCUPATION UNREST: output x0.5 rising back to x1 over 60 days plus
// a day per person lost (at most 180), applied in SurfaceOutput.Run / Energy through Occupation.OutputMult.
// ============================================================================================

public static class Conquest
{
    public const float SurrenderFraction = 0.6f;
    public const float PopulationLoss = 0.15f;
    public const float BuildingWear = 0.8f;

    /// Should this world surrender to whoever holds its capital?
    public static bool ShouldSurrender(WorldGround g, out Faction to)
    {
        to = null;
        var b = g?.body;
        if (b == null || b.owner == null || g.regions.Count == 0) return false;
        var cap = g.regions[0];
        if (cap.holder == null || cap.holder == b.owner || cap.contested) return false;
        float max = Garrison.MaxGarrison(b) + Garrison.MaxMilitia(b);
        float have = g.Total + GroundWar.OwnerDivisionStrength(b);
        if (have >= max * SurrenderFraction) return false;
        to = cap.holder;
        return true;
    }

    /// Hand `b` to `conqueror`. Returns the old owner.
    public static Faction Conquer(CelestialBody b, Faction conqueror, int peopleLostInWar)
    {
        if (b == null || conqueror == null || b.owner == conqueror) return b?.owner;
        var old = b.owner;

        // ---- the world itself ----
        b.owner = conqueror;
        b.claimingFaction = null;
        b.settled = true;
        int lost = Mathf.RoundToInt(b.population * PopulationLoss);
        b.population = Mathf.Max(1, b.population - lost);
        if (b.placedBuildings != null)
            foreach (var p in b.placedBuildings)
                if (p != null) p.health = Mathf.Max(GroundAutoResolve.MinBuildingHealth, p.health * BuildingWear);
        if (conqueror == FactionManager.Player)
        {
            b.visited = true;
            b.claimProgress = Colony.ClaimProgress(b);
        }

        // ---- the system's flag ----
        if (b.system != null && b.system.owner == old)
        {
            bool oldStill = false;
            if (b.system.bodies != null)
                foreach (var o in b.system.AllBodies()) if (o != null && o != b && o.owner == old) { oldStill = true; break; }
            if (!oldStill) b.system.owner = conqueror;
        }

        // ---- ground state: troops, regions, garrison ----
        GroundWar.OnConquered(b, old, conqueror);
        Occupation.Begin(b, 60f + lost + peopleLostInWar);

        // ---- caches keyed on the world or its owner (see the header) ----
        PowerGrid.Invalidate();
        SurfaceLabor.Invalidate();
        CoreBuildings.Invalidate();
        SystemPresence.Invalidate();
        SpeciesEconomy.Invalidate();
        RaceResources.Invalidate();
        SurfaceIndex.InvalidateStats(b);
        WaterSupply.Invalidate(b);

        // ---- visuals and UI ----
        if (conqueror == FactionManager.Player && b.visualObject != null)
        {
            var fog = b.visualObject.GetComponent<BodyFog>();
            if (fog != null) Object.Destroy(fog);
            PlanetAppearance.Apply(b, b.visualObject);
        }
        UnitManager.Instance?.RefreshOwnerRingOf(b);
        FogOwnerRings.ShowIfSensed(b);
        UnitManager.Instance?.NotifyUnitsChanged();
        PlanetViewWindow.Instance?.RefreshIfShowing(b);
        return old;
    }
}

/// A timed output penalty on a newly conquered world. Saved (OccupationDTO).
public static class Occupation
{
    public const float StartMult = 0.5f, MaxDays = 180f;

    public class Entry { public double start; public float days; }
    static readonly Dictionary<CelestialBody, Entry> entries = new Dictionary<CelestialBody, Entry>();

    public static void Reset() => entries.Clear();
    public static IEnumerable<KeyValuePair<CelestialBody, Entry>> All => entries;

    public static void Begin(CelestialBody b, float days)
    {
        if (b == null) return;
        entries[b] = new Entry { start = GameCalendar.TotalDays, days = Mathf.Clamp(days, 1f, MaxDays) };
    }

    public static void Restore(CelestialBody b, double start, float days)
    {
        if (b != null && days > 0f) entries[b] = new Entry { start = start, days = days };
    }

    /// 0..1 progress out of occupation (1 = none).
    public static float Progress(CelestialBody b)
    {
        if (entries.Count == 0 || b == null || !entries.TryGetValue(b, out var e)) return 1f;
        float t = (float)(GameCalendar.TotalDays - e.start) / Mathf.Max(1f, e.days);
        return Mathf.Clamp01(t);
    }

    /// Output multiplier for buildings on `b`: x0.5 the day it falls, back to x1 when the unrest ends.
    /// Cheap when nothing is occupied (read per building per frame by SurfaceOutput).
    public static float OutputMult(CelestialBody b)
    {
        if (entries.Count == 0 || b == null) return 1f;
        return Mathf.Lerp(StartMult, 1f, Progress(b));
    }

    /// Forget finished entries (once a day from GroundWar.Tick).
    public static void Prune()
    {
        if (entries.Count == 0) return;
        List<CelestialBody> done = null;
        foreach (var kv in entries) if (Progress(kv.Key) >= 1f) (done ??= new List<CelestialBody>()).Add(kv.Key);
        if (done != null) foreach (var b in done) entries.Remove(b);
    }
}
