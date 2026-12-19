using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// MIGRATION — people drift toward better worlds (2026-12-18b, docs/population.md)
//
// Simple on purpose. Within one empire, every inhabited world has an APPEAL (0..1). Each day, a world's
// people move to the most appealing world of the same empire that has room, if that world is at least
// MigrationMinGap more appealing:
//
//   flow (units/day) = source population x MigrationPerDay x appeal gap
//
// limited by the room at the destination and never leaving the source below MigrationMinStay. Whole
// units move (a fractional carry per route), so people are never created or destroyed.
//
// APPEAL, the player's worlds: habitability 40% · satisfaction 30% · food 15% · room 15%; a world being
//   bombarded, starving or hostile is 0.
// APPEAL, rival worlds: habitability (for their race) 60% · room 40%; bombarded is 0.
//
// Nothing saved: the carries are under one unit each, and the rates are recomputed every tick.
// ============================================================================================
public static class Migration
{
    static readonly Dictionary<(CelestialBody, CelestialBody), float> carry = new Dictionary<(CelestialBody, CelestialBody), float>();
    static readonly Dictionary<CelestialBody, float> net = new Dictionary<CelestialBody, float>();
    static readonly Dictionary<Faction, List<CelestialBody>> byOwner = new Dictionary<Faction, List<CelestialBody>>();

    public static void Reset() { carry.Clear(); net.Clear(); byOwner.Clear(); }

    /// This world's net migration last tick, units per day (+ arriving, - leaving).
    public static float NetPerDay(CelestialBody b) => b != null && net.TryGetValue(b, out float v) ? v : 0f;

    static bool Player(CelestialBody b) => b.owner == FactionManager.Player;

    /// The most people this world can hold.
    public static int CapOf(CelestialBody b) => Player(b) ? Population.Capacity(b) : FactionAI.CapacityOf(b);

    /// 0..1: how much people want to live here. See the header.
    public static float Appeal(CelestialBody b)
    {
        if (b == null || !b.settled || Population.UnderBombardment(b)) return 0f;
        int cap = CapOf(b);
        float room = cap > 0 ? Mathf.Clamp01(1f - (float)b.population / cap) : 0f;
        if (!Player(b))
            return 0.6f * Mathf.InverseLerp(PopulationRules.AiHabFloor, 100f, FactionAI.HabitabilityOf(b)) + 0.4f * room;

        if (b.habitability < Colony.FoundThreshold || Carrying.Famine(b) > 0.05f) return 0f;
        float food = Mathf.Clamp01(Mathf.InverseLerp(1f, PopulationRules.FoodRatioForFullGrowth, Carrying.FoodRatio(b)));
        return 0.4f * Population.Liveability(b) + 0.3f * Satisfaction.For(b) / 100f + 0.15f * food + 0.15f * room;
    }

    /// Move people for `dtDays`. Called once per colony step (ColonyManager.Update).
    public static void Tick(float dtDays)
    {
        net.Clear();
        if (dtDays <= 0f || SystemContext.Galaxy == null) return;

        foreach (var list in byOwner.Values) list.Clear();
        foreach (var b in SystemContext.AllBodies())
        {
            if (b == null || b.owner == null || !b.settled || b.population <= 0) continue;
            if (!byOwner.TryGetValue(b.owner, out var list)) byOwner[b.owner] = list = new List<CelestialBody>();
            list.Add(b);
        }

        foreach (var kv in byOwner)
        {
            var worlds = kv.Value;
            if (worlds.Count < 2) continue;
            // A rival without a profile is skipped by every rival system (AIDifficulty.PickEmpires).
            if (kv.Key != FactionManager.Player && FactionAI.ProfileFor(kv.Key) == null) continue;

            int n = worlds.Count;
            var appeal = new float[n];
            var room = new int[n];
            for (int i = 0; i < n; i++)
            {
                appeal[i] = Appeal(worlds[i]);
                room[i] = Mathf.Max(0, CapOf(worlds[i]) - worlds[i].population);
            }

            for (int i = 0; i < n; i++)
            {
                var src = worlds[i];
                int spare = src.population - PopulationRules.MigrationMinStay;
                if (spare <= 0) continue;
                int best = -1; float bestGap = PopulationRules.MigrationMinGap;
                for (int j = 0; j < n; j++)
                {
                    if (j == i || room[j] < 1) continue;
                    float gap = appeal[j] - appeal[i];
                    if (gap > bestGap) { bestGap = gap; best = j; }
                }
                if (best < 0) continue;

                var dst = worlds[best];
                float flow = src.population * PopulationRules.MigrationPerDay * bestGap;
                net.TryGetValue(src, out float ns); net[src] = ns - flow;
                net.TryGetValue(dst, out float nd); net[dst] = nd + flow;

                var key = (src, dst);
                carry.TryGetValue(key, out float c);
                c += flow * dtDays;
                if (c >= 1f)
                {
                    int move = Mathf.Min(Mathf.FloorToInt(c), Mathf.Min(spare, room[best]));
                    if (move > 0)
                    {
                        src.population -= move;
                        dst.population += move;
                        room[best] -= move;
                        c -= move;
                    }
                    c = Mathf.Min(c, 1f);   // a blocked route does not bank a flood for later
                }
                carry[key] = c;
            }
        }
    }
}
