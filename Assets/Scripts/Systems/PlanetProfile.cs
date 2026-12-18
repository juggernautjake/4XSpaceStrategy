using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// PLANET TYPES, SIMPLIFIED (2026-12-08 outline §3, §4)
//
// "Planets are defined by average temperature and 2–3 dominant base tile types. Water/ice and biosphere
// are modifier layers applied on top."
//
// The surface already separates the two: TerrainTile.ground is the BASE biome, and tile.type differs from
// it only where a cover (water, sea ice, snow, glacier) lies on top (TerrainTile.HasCover). So:
//   Base     — the 2-3 most common GROUND types (each at least 10% of the surface; always at least one).
//   Layers   — water cover %, ice/snow cover %, and the biosphere (fertile living ground %), each shown as
//              a layer over the base, never as a different planet.
//   Climate  — the world's average temperature (PlanetTemperature.BodyAverageCelsius).
// Terraforming changes layers (water, ice, life) without rewriting the base — that is already how the
// surface regenerates, and this is the readout that says so.
//
// WATER BETWEEN WORLDS: the Water Convoy terraforming project now draws its water from a real source
// world (ConvoySource: the wettest other world in the system, preferring the player's own) via
// PlanetHealth.TransferWater, so the water leaving one world is the water arriving at the other.
// ============================================================================================
public static class PlanetProfile
{
    public const float ConvoyShare = 0.08f;     // a convoy moves 8% of the target's mass-worth of water

    public struct Profile
    {
        public float avgC;
        public List<(TerrainType type, float share)> baseTypes;
        public float waterCover, iceCover, lifeCover;
        public bool biosphere;
    }

    static readonly Dictionary<CelestialBody, (int frame, Profile p)> memo = new Dictionary<CelestialBody, (int, Profile)>();

    static bool IsIce(TerrainType t) => t == TerrainType.Ice || t == TerrainType.Snow || t == TerrainType.Glacier || t == TerrainType.FrozenSea;
    static bool IsLiving(TerrainType t)
        => t == TerrainType.Forest || t == TerrainType.Grassland || t == TerrainType.Jungle || t == TerrainType.Swamp
        || t == TerrainType.Savanna || t == TerrainType.Taiga || t == TerrainType.Reef;

    public static Profile Of(CelestialBody b)
    {
        // Cached for a few seconds' worth of frames: it walks the whole grid.
        if (b != null && memo.TryGetValue(b, out var m) && Time.frameCount - m.frame < 120) return m.p;
        var p = new Profile { baseTypes = new List<(TerrainType, float)>() };
        if (b == null) return p;
        p.avgC = PlanetTemperature.BodyAverageCelsius(b);
        p.biosphere = b.biosphereActive;
        if (b.surface?.tiles != null)
        {
            var counts = new Dictionary<TerrainType, int>();
            int all = 0, wet = 0, ice = 0, life = 0;
            for (int x = 0; x < b.surface.width; x++)
                for (int y = 0; y < b.surface.height; y++)
                {
                    var t = b.surface.tiles[x, y];
                    if (t == null) continue;
                    all++;
                    counts.TryGetValue(t.ground, out int n); counts[t.ground] = n + 1;
                    if (PlanetTerrainGenerator.IsWater(t.type) && !IsIce(t.type)) wet++;
                    if (IsIce(t.type)) ice++;
                    if (IsLiving(t.type)) life++;
                }
            if (all > 0)
            {
                p.waterCover = wet / (float)all; p.iceCover = ice / (float)all; p.lifeCover = life / (float)all;
                var sorted = new List<KeyValuePair<TerrainType, int>>(counts);
                sorted.Sort((a, c) => c.Value.CompareTo(a.Value));
                for (int i = 0; i < sorted.Count && p.baseTypes.Count < 3; i++)
                {
                    float share = sorted[i].Value / (float)all;
                    if (p.baseTypes.Count > 0 && share < 0.10f) break;
                    p.baseTypes.Add((sorted[i].Key, share));
                }
            }
        }
        if (b != null) memo[b] = (Time.frameCount, p);
        return p;
    }

    public static string Readout(CelestialBody b)
    {
        var p = Of(b);
        var sb = new System.Text.StringBuilder();
        sb.Append($"<color=#9FB4C8>Average temperature:</color> {p.avgC:0} °C\n<color=#9FB4C8>Base:</color> ");
        if (p.baseTypes.Count == 0) sb.Append("unknown");
        for (int i = 0; i < p.baseTypes.Count; i++)
            sb.Append($"{(i > 0 ? ", " : "")}{p.baseTypes[i].type} {p.baseTypes[i].share * 100f:0}%");
        sb.Append("\n<color=#9FB4C8>Layers:</color> ").Append(LayersLine(b));
        sb.Append("\n<color=#9FB4C8>Terraforming changes the layers; the base stays.</color>");
        return sb.ToString();
    }

    /// Just the layer coverage — "water 12% · ice/snow 3% · biosphere 40% living ground" (2026-12-14).
    ///
    /// Readout above was written for the outline's planet-type readout and never got a caller: the
    /// Inspector already shows its other two lines in its own way (the base types as the Surface grid,
    /// the temperature as its own row), so quoting all of Readout there would say both twice. This is
    /// the one part nothing showed — how much of the world the terraformable layers cover — for the
    /// Inspector's body card, beside the Surface grid and the temperature. Readout uses it too, so the
    /// two can never word the layers differently.
    public static string LayersLine(CelestialBody b)
    {
        var p = Of(b);
        return $"water {p.waterCover * 100f:0}% · ice/snow {p.iceCover * 100f:0}% · " +
               $"biosphere {(p.biosphere ? $"{p.lifeCover * 100f:0}% living ground" : "none")}";
    }

    /// The world a Water Convoy for `target` draws from: the wettest OTHER major world in its system with
    /// water to spare, the player's own first. Null = none (the convoy then hauls from the empire's
    /// stockpile, as it did before).
    public static CelestialBody ConvoySource(CelestialBody target)
    {
        var sys = SystemPresence.SystemOf(target);
        if (sys == null) return null;
        CelestialBody best = null; float bestScore = 0f;
        foreach (var b in sys.AllBodies())
        {
            if (b == null || b == target || !PlanetHealth.IsMajor(b)) continue;
            float w = PlanetHealth.Water(b);
            if (w <= 1f) continue;
            float score = w * (b.owner == FactionManager.Player ? 2f : 1f);
            if (score > bestScore) { bestScore = score; best = b; }
        }
        return best;
    }

    /// A Water Convoy finished at `target`: move real water from its source. Returns a sentence for the log.
    public static string ConvoyArrived(CelestialBody target)
    {
        var src = ConvoySource(target);
        if (src == null) return null;
        float amount = Mathf.Max(0.01f, target.mass) * DesignBalance.Current.waterPerFraction * ConvoyShare;
        float moved = PlanetHealth.TransferWater(src, target, amount);
        return moved > 0f ? $"{moved:0} water shipped from {src.name}." : null;
    }
}

// ============================================================================================
// ANOMALY RE-SURVEYS (outline §4/§6: "higher-level sensor tech allows re-surveying planets for anomalies
// — yellow highlight on the surface grid + notification in the planet view")
//
// Once the empire reaches Sensors tier DesignBalance.resurveySensorTier (Sensors III), worlds it has
// already surveyed are re-read, one every few days, once per sensor tier: each re-read has a chance to
// turn up a NEW anomaly — a Mystery site with kind "Re-survey find", which the Planet View draws in bright
// yellow until explored (PlanetViewWindow.SiteColor), announced with a notification that opens the world.
// The worlds re-read at each tier are saved (CoreSystemsDTO.resurveyed) so a reload doesn't repeat them.
// ============================================================================================
public static class AnomalyResurvey
{
    public const string Kind = "Re-survey find";
    const float DaysBetween = 6f;
    const float FindChance = 0.35f;

    static readonly HashSet<string> done = new HashSet<string>();
    static float wait;

    public static void Reset() { done.Clear(); wait = 0f; }

    public static bool IsNewFind(PointOfInterest p) => p != null && p.kind == Kind && !p.explored;

    static string Key(int sys, CelestialBody b, int tier) => sys + ":" + b.id + ":" + tier;

    public static void Tick(float dtDays)
    {
        int tier = TechEffects.SensorTier;
        if (tier < DesignBalance.Current.resurveySensorTier) return;
        wait -= dtDays;
        if (wait > 0f) return;
        wait = DaysBetween;

        var g = SystemContext.Galaxy;
        if (g == null) return;
        for (int si = 0; si < g.systems.Count; si++)
        {
            var sys = g.systems[si];
            if (sys == null) continue;
            foreach (var b in sys.AllBodies())
            {
                if (b == null || b.surface == null || !PlanetHealth.IsMajor(b)) continue;
                if (b.explorationProgress < 1f && b.owner != FactionManager.Player) continue;   // never surveyed
                string key = Key(si, b, tier);
                if (!done.Add(key)) continue;
                if (Random.value < FindChance) AddFind(b);
                return;   // one world per interval
            }
        }
    }

    public static void AddFind(CelestialBody b)
    {
        if (b == null || b.surface == null || b.surface.tiles == null) return;
        // A land cell, so the site can actually be reached by a surface expedition.
        int w = b.surface.width, h = b.surface.height;
        for (int tries = 0; tries < 40; tries++)
        {
            int x = Random.Range(0, w), y = Random.Range(0, h);
            var t = b.surface.tiles[x, y];
            if (t == null || PlanetTerrainGenerator.IsWater(t.type)) continue;
            var poi = new PointOfInterest
            {
                type = POIType.Mystery,
                // The cell centre on the lat/long map: (x + 0.5) / w, (y + 0.5) / h on lat/long as before;
                // on a cube-sphere, where that cell's centre falls in longitude / latitude.
                u = SphereGrid.CellUV(w, h, x, y).x, v = SphereGrid.CellUV(w, h, x, y).y,
                title = "Sensor anomaly",
                description = "Improved sensors picked up something the first survey missed.",
                kind = Kind,
                revealTitle = "Buried structure",
                revealText = "A deep reading resolved into something built — old, and not by us.",
                researchPointCost = 30, researchReward = 60,
            };
            if (b.pointsOfInterest == null) b.pointsOfInterest = new List<PointOfInterest>();
            b.pointsOfInterest.Add(poi);
            var target = b;
            NotificationManager.Instance?.Push($"Re-survey: anomaly on {b.name}",
                "Better sensors found a new anomaly. It is highlighted in yellow on the surface map.",
                () => { var pv = PlanetViewWindow.Instance; if (pv != null) pv.ShowFor(target); }, NotifKind.Discovery);
            return;
        }
    }

    public static List<string> Export() => new List<string>(done);
    public static void Import(List<string> list) { Reset(); if (list != null) foreach (var s in list) done.Add(s); }
}
