using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// DRINKING WATER (2026-12-09)
//
// "Water will be a resource that Terrans require as well as food. Any Terran Population can't survive
// without it." Three parts, all here so the rules live in one file:
//
//   UPKEEP     Every settled player world whose species drinks (Species.waterNeed > 0 — the Terrans)
//              draws population units x DesignBalance.waterPerPop x waterNeed water per day from the
//              empire's pooled stockpile (PlayerEconomy, ResourceType.Water — storable, with the same
//              ceiling as every other resource). Tick runs once a second from ColonyManager, AFTER every
//              world has paid its income, so a colony that makes what it drinks never touches the stock.
//
//   SHORTAGE   Mirrors the famine path. When the stock cannot cover a tick's drinking, `served` (the share
//              that was met) drops below 1 and every drinking world is thirsty by 1 - served: births stop
//              at once (Population.BirthRate / StallReason), satisfaction falls (Satisfaction), and after
//              waterDeclineDelayDays of dry taps people die at dehydrationScale x shortfall (ColonyManager's
//              starvation branch). Notifications: "<world> is running out of water" when the stock covers
//              fewer than waterWarnDays of the deficit, and "<world> has run out of water" when it is dry.
//              The stock is POOLED, so the shortage is empire-wide; the world named is the thirstiest.
//
//   SITING     Terran city seats — Planet Capitol, Colony Ship landing, City Center, founded Town — must
//              stand within waterSiteRange tiles of LIQUID water (sea, lake or river; not sea ice), and the
//              two collectors have their own rules: the Desalination Plant must touch the open sea, the
//              Hydro Pump must be within pumpLakeReach of a lake or river. All checked by SiteOk, called
//              from SurfaceBuildManager.CanPlace (and FindSpot, so every automatic site agrees).
//
// LAKE OR SEA comes from the terrain generator, which already decides it: PlanetTerrainGenerator.
// ApplyWaterAndShores flood-fills every connected water body and types one of at least 1/18 of the map as
// Ocean (its reefs stay Reef) and a smaller enclosed one as Lake; River is fresh water too. So "sea" here
// is Ocean/Reef and "lake" is Lake/River, read straight off the tile — and terraforming, which re-runs the
// same pass, keeps them right. The distance to liquid water is a chamfer field per world, built once and
// cached (dropped with the Hydro field whenever SurfaceIndex.InvalidateStats runs).
//
// WATERLESS WORLDS: a Terran city cannot be founded where no ground is within range of water. The world
// can still be CLAIMED (the colony ship's flight makes it yours) and held as an unsettled outpost; the
// landing refuses with the reason, and Escape puts the ship back in orbit. The one exception is the
// founding capitol on the species' own cradle, which must never be unplaceable.
//
// OLD SAVES (SaveGame.waterUpkeepVersion 0): on the first tick after the load the stock is topped up to
// waterGraceDays of the empire's drinking (within the storage ceiling), so an existing Terran empire has
// months to build its first plant instead of dying of thirst on load. Nothing here is saved otherwise —
// served/dryDays are re-derived within a tick.
// ============================================================================================
public static class WaterSupply
{
    /// Written into saves (SaveGame.waterUpkeepVersion). Below this, a load gets the grace stockpile.
    public const int SaveVersion = 1;

    // ---- Who drinks ------------------------------------------------------------------------------

    public static bool Needs(Species s) => s != null && s.waterNeed > 0f;
    public static bool PlayerNeeds => Needs(SpeciesManager.Current);

    /// Water per day this world's people drink. The player's settled worlds only: rival economies are
    /// abstract (RivalFleets), and the stockpile drunk from is the player's.
    public static float Demand(CelestialBody b)
    {
        if (b == null || !b.settled || b.population <= 0 || b.owner != FactionManager.Player) return 0f;
        var s = SpeciesManager.Current;
        if (!Needs(s)) return 0f;
        // x (1 - the player's water-need research: Water Reclamation etc., TechEffects.WaterNeedCut, at most 0.9).
        return b.population * DesignBalance.Current.waterPerPop * s.waterNeed * (1f - TechEffects.WaterNeedCut);
    }

    /// Every player world's drinking, per day.
    public static float EmpireDemand()
    {
        if (SystemContext.Galaxy == null || !PlayerNeeds) return 0f;
        float d = 0f;
        foreach (var b in SystemContext.AllBodies()) d += Demand(b);
        return d;
    }

    // ---- The shortage ----------------------------------------------------------------------------

    static float served = 1f;       // share of the last tick's drinking the stock could cover
    static float dryDays;           // how long the taps have been dry, in game days
    static bool dryAnnounced;
    static float warnCooldown;      // game days until the next "running out" warning may fire
    static bool pendingGrace;

    /// Is the empire short of drinking water right now?
    public static bool Dry => served < 0.999f;

    /// 0 = drinking freely .. 1 = nothing to drink. The same on every drinking world (the stock is pooled);
    /// 0 on a world whose people do not drink.
    public static float Thirst(CelestialBody b) => Demand(b) > 0f ? Mathf.Clamp01(1f - served) : 0f;

    /// Population units lost per day to thirst — zero until the taps have been dry for
    /// waterDeclineDelayDays, so a shortage is a crisis you get a chance to fix.
    public static float DehydrationRate(CelestialBody b)
    {
        if (b == null || b.population <= 0) return 0f;
        float t = Thirst(b);
        var bal = DesignBalance.Current;
        if (t <= 0.05f || dryDays < bal.waterDeclineDelayDays) return 0f;
        return b.population * t * bal.dehydrationScale;
    }

    /// Days the stockpile lasts at the empire's current net water rate, or +infinity when it is not falling.
    public static float DaysLeft()
    {
        var e = WorldEconomy.Empire(out _);
        float net = e.water - e.waterUpkeep;
        if (net >= -0.005f) return float.PositiveInfinity;
        return PlayerEconomy.Get(ResourceType.Water) / -net;
    }

    /// A world's water situation in one line, for tooltips, satisfaction and the stall reason.
    public static string Line(CelestialBody b)
    {
        float d = Demand(b);
        if (d <= 0f) return "nobody here drinks from the stockpile";
        float delay = DesignBalance.Current.waterDeclineDelayDays;
        if (Dry)
            return $"the reservoirs are dry — {served * 100f:0}% of the {d:0.0}/day its people drink" +
                   (dryDays >= delay ? ", and people are dying of thirst" : $"; deaths begin in {Mathf.Max(0f, delay - dryDays):0} days");
        float left = DaysLeft();
        if (left < DesignBalance.Current.waterWarnDays) return $"rationing — about {left:0} days of water left at this rate";
        return $"drinks {d:0.0} water/day from the empire's stock";
    }

    /// Once a second, from ColonyManager, after every world's income has been paid.
    public static void Tick(float dt)
    {
        if (dt <= 0f) return;
        if (pendingGrace) ApplyGrace();

        float demand = EmpireDemand();
        if (demand <= 0f) { served = 1f; dryDays = 0f; dryAnnounced = false; return; }

        float want = demand * dt;
        float have = PlayerEconomy.Get(ResourceType.Water);
        // `served` is set BEFORE the stock moves: PlayerEconomy.Add fires OnChanged, and the HUD's DRY tag
        // repaints from that event, so it must already see this tick's answer.
        if (have >= want)
        {
            served = 1f;
            dryDays = 0f;
            PlayerEconomy.Add(ResourceType.Water, -want);
            // Hysteresis: only re-arm the "dry" notice once there is a real reserve again, so a stock
            // hovering at zero does not announce the same drought every few seconds.
            if (dryAnnounced && PlayerEconomy.Get(ResourceType.Water) > demand * 5f) dryAnnounced = false;
        }
        else
        {
            served = want > 0f ? Mathf.Clamp01(have / want) : 1f;
            dryDays += dt;
            if (have > 0f) PlayerEconomy.Add(ResourceType.Water, -have);
        }

        warnCooldown -= dt;
        Warn();
    }

    static void Warn()
    {
        if (Dry)
        {
            if (dryAnnounced) return;
            dryAnnounced = true;
            var w = ThirstiestWorld();
            string who = w != null ? w.name : "Your empire";
            SimpleAudio.Instance?.PlayNotify(NotifKind.Danger);
            NotificationManager.Instance?.Push($"{who} has run out of water",
                $"The empire's water stockpile is empty. Births have stopped on every world whose people drink, and after " +
                $"{DesignBalance.Current.waterDeclineDelayDays:0} dry days they begin to die. Build a Desalination Plant on a coast " +
                "or a Hydro Pump beside a lake (Agriculture tab).",
                OpenAction(w), NotifKind.Danger);
            return;
        }

        if (warnCooldown > 0f) return;
        float left = DaysLeft();
        if (left >= DesignBalance.Current.waterWarnDays) return;
        warnCooldown = 60f;
        var world = ThirstiestWorld();
        string name = world != null ? world.name : "Your empire";
        NotificationManager.Instance?.Push($"{name} is running out of water",
            $"About {left:0} days of water left at this rate. Your people drink it every day — build a Desalination Plant " +
            "on a coast or a Hydro Pump beside a lake (Agriculture tab), or more storage to bank it.",
            OpenAction(world), NotifKind.Danger);
    }

    /// The drinking world furthest short of its own needs: what it drinks minus what it collects.
    static CelestialBody ThirstiestWorld()
    {
        CelestialBody worst = null;
        float worstGap = float.NegativeInfinity;
        if (SystemContext.Galaxy == null) return null;
        foreach (var b in SystemContext.AllBodies())
        {
            float d = Demand(b);
            if (d <= 0f) continue;
            float gap = d - WorldEconomy.Of(b).water;
            if (gap > worstGap) { worstGap = gap; worst = b; }
        }
        return worst;
    }

    static System.Action OpenAction(CelestialBody w)
    {
        if (w == null) return null;
        return () => PlanetViewWindow.Instance?.ShowFor(w, PlanetViewWindow.Tab.Build);
    }

    // ---- Save / load -----------------------------------------------------------------------------

    /// After a load: forget the last session's shortage, and give a save from before water upkeep its
    /// grace stockpile on the first tick (when every world is back and the demand can be measured).
    public static void OnLoaded(int savedVersion)
    {
        served = 1f; dryDays = 0f; dryAnnounced = false; warnCooldown = 0f;
        pendingGrace = savedVersion < SaveVersion;
    }

    static void ApplyGrace()
    {
        pendingGrace = false;
        float demand = EmpireDemand();
        if (demand <= 0f) return;
        float target = demand * DesignBalance.Current.waterGraceDays;
        float give = Mathf.Min(target, Mathf.Max(0f, PlayerEconomy.Capacity(ResourceType.Water)));
        if (PlayerEconomy.Get(ResourceType.Water) >= give) return;
        PlayerEconomy.SetStock(ResourceType.Water, give);
        NotificationManager.Instance?.Push($"{SpeciesManager.Current.name} need drinking water",
            $"Your people now drink water every day ({demand:0.0}/day across the empire). The reservoirs have been filled to " +
            $"{give:0} — about {give / demand:0} days. Build Desalination Plants on coasts or Hydro Pumps beside lakes (Agriculture tab) before it runs out.",
            null, NotifKind.Info);
    }

    // ---- Siting ------------------------------------------------------------------------------------

    /// The classes that found a city: these must stand near water for a drinking species.
    public static bool IsSeat(SurfaceBuildingType t)
        => t == SurfaceBuildingType.PlanetCapitol || t == SurfaceBuildingType.ColonyShipBase
        || t == SurfaceBuildingType.CityCenter || t == SurfaceBuildingType.Town;

    /// The water collectors.
    public static bool IsCollector(SurfaceBuildingType t)
        => t == SurfaceBuildingType.DesalinationPlant || t == SurfaceBuildingType.HydroPump;

    /// Does the near-water rule bind city seats on this world? The builder's species drinks, and the
    /// world is the player's or nobody's (a rival builds by its own rules — RivalFleets).
    public static bool SeatRuleApplies(CelestialBody b)
        => b != null && Needs(SurfaceBuildManager.BuilderOf(b))
        && (b.owner == null || b.owner == FactionManager.Player);

    public static bool IsSea(TerrainType t) => t == TerrainType.Ocean || t == TerrainType.Reef;
    public static bool IsFresh(TerrainType t) => t == TerrainType.Lake || t == TerrainType.River;
    /// Liquid water a city can drink from. Frozen sea is not: nothing on this list can collect it.
    public static bool IsLiquid(TerrainType t) => IsSea(t) || IsFresh(t);

    /// May this class stand on these cells, as far as water is concerned? `founding` = the new game's
    /// capitol (SurfaceBuildManager.Founding). Refusals say what to do.
    public static bool SiteOk(CelestialBody b, SurfaceBuildingType t, List<Vector2Int> cells, bool founding, out string why)
    {
        why = null;
        if (b == null || b.surface == null || cells == null || cells.Count == 0) return true;

        // The Aquarii Tidal Generator (2026-12-09) stands in the tide race: the same coast rule.
        if (t == SurfaceBuildingType.TidalGenerator)
        {
            if (TouchesSea(b, cells)) return true;
            why = "a Tidal Generator must stand on the coast — put one of its tiles beside the open sea";
            return false;
        }

        if (t == SurfaceBuildingType.DesalinationPlant)
        {
            if (TouchesSea(b, cells)) return true;
            var s = SitesFor(b);
            why = s != null && !s.hasSea
                ? (s.hasFresh ? "there is no open sea on this world — draw lake water with a Hydro Pump instead"
                              : "there is no open sea on this world to draw from")
                : "a Desalination Plant must stand on the coast — put one of its tiles beside the open sea";
            return false;
        }

        if (t == SurfaceBuildingType.HydroPump)
        {
            int reach = Mathf.Max(1, DesignBalance.Current.pumpLakeReach);
            if (NearFresh(b, cells, reach)) return true;
            var s = SitesFor(b);
            why = s != null && !s.hasFresh
                ? (s.hasSea ? "there are no lakes or rivers on this world — on the coast, build a Desalination Plant instead"
                            : "there are no lakes or rivers on this world to pump from")
                : $"a Hydro Pump must stand within {reach} tiles of a lake or river";
            return false;
        }

        if (!IsSeat(t) || !SeatRuleApplies(b)) return true;
        if (SeatNearWater(b, cells)) return true;
        // The species' own cradle must always take its capitol, water or not (it practically always has
        // some — the Terran cradle is an Earth).
        if (founding && b == HomeworldOnboarding.Cradle && !AnySeatSite(b)) return true;
        why = SeatRefusal(b);
        return false;
    }

    /// "Terrans must found cities near water — within 6 tiles of a lake or coast" (waterSiteRange; 3 until 2026-12-10).
    public static string SeatRefusal(CelestialBody b)
    {
        string who = SurfaceBuildManager.BuilderName(b);
        int n = DesignBalance.Current.waterSiteRange;
        return AnySeatSite(b)
            ? $"{who} must found cities near water — within {n} tiles of a lake or coast"
            : $"{who} must found cities near water, and nowhere on this world is within {n} tiles of a lake or coast — " +
              "it can be held as an outpost, but no city can be founded here";
    }

    /// Is any of these cells within waterSiteRange tiles of liquid water? Rounded like the Hydro Index's
    /// rings (SurfaceIndex.Water), so "6 tiles" is the same 6 the overlay's rings show — the default range
    /// equals SurfaceIndex.HydroReach (6), so every ring the Hydro overlay paints on land is valid seat ground.
    public static bool SeatNearWater(CelestialBody b, List<Vector2Int> cells)
    {
        var s = SitesFor(b);
        if (s == null || cells == null) return false;
        float lim = DesignBalance.Current.waterSiteRange + 0.5f;
        for (int i = 0; i < cells.Count; i++)
        {
            var c = cells[i];
            if (c.y < 0 || c.y >= s.h || c.x < 0 || c.x >= s.w) continue;
            if (s.dist[c.y * s.w + c.x] < lim) return true;
        }
        return false;
    }

    /// Is there anywhere on this world a city could stand near water (any dry tile within range)?
    public static bool AnySeatSite(CelestialBody b)
    {
        var s = SitesFor(b);
        if (s == null) return false;
        int range = DesignBalance.Current.waterSiteRange;
        if (s.anyRange != range)
        {
            s.anyRange = range;
            s.anySeat = false;
            float lim = range + 0.5f;
            for (int i = 0; i < s.dist.Length; i++)
                if (s.dist[i] > 0f && s.dist[i] < lim) { s.anySeat = true; break; }
        }
        return s.anySeat;
    }

    /// Does this world have open sea / a lake or river at all?
    public static bool HasSea(CelestialBody b) { var s = SitesFor(b); return s != null && s.hasSea; }
    public static bool HasFresh(CelestialBody b) { var s = SitesFor(b); return s != null && s.hasFresh; }

    static bool TouchesSea(CelestialBody b, List<Vector2Int> cells)
    {
        int w = b.surface.width, h = b.surface.height;
        if (SphereGrid.IsCube(w, h))
        {
            // A cube-sphere: the 8 around each cell, across face seams.
            for (int i = 0; i < cells.Count; i++)
            {
                var c = cells[i];
                if (!SphereGrid.Valid(b.surface, c.x, c.y)) continue;
                SphereGrid.Neighbours8(w, h, c.x, c.y, scratch8);
                foreach (var n in scratch8)
                {
                    var t = b.surface.tiles[n.x, n.y];
                    if (t != null && IsSea(t.type)) return true;
                }
            }
            return false;
        }
        for (int i = 0; i < cells.Count; i++)
        {
            var c = cells[i];
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dy == 0) continue;
                    int ny = c.y + dy;
                    if (ny < 0 || ny >= h) continue;
                    int nx = ((c.x + dx) % w + w) % w;      // longitude wraps
                    var t = b.surface.tiles[nx, ny];
                    if (t != null && IsSea(t.type)) return true;
                }
        }
        return false;
    }

    static bool NearFresh(CelestialBody b, List<Vector2Int> cells, int reach)
    {
        int w = b.surface.width, h = b.surface.height;
        int r2 = reach * reach + reach;
        if (SphereGrid.IsCube(w, h))
        {
            // A cube-sphere: the same circle (radius sqrt(r^2 + r)) measured along the ball.
            float rad = Mathf.Sqrt(r2);
            for (int i = 0; i < cells.Count; i++)
            {
                var c = cells[i];
                if (!SphereGrid.Valid(b.surface, c.x, c.y)) continue;
                scratchDisc.Clear();
                SurfGrid.Disc(b.surface, c.x, c.y, rad, scratchDisc);
                foreach (var n in scratchDisc)
                {
                    var t = b.surface.tiles[n.x, n.y];
                    if (t != null && IsFresh(t.type)) return true;
                }
            }
            return false;
        }
        for (int i = 0; i < cells.Count; i++)
        {
            var c = cells[i];
            for (int dy = -reach; dy <= reach; dy++)
                for (int dx = -reach; dx <= reach; dx++)
                {
                    if (dx * dx + dy * dy > r2) continue;
                    int ny = c.y + dy;
                    if (ny < 0 || ny >= h) continue;
                    int nx = ((c.x + dx) % w + w) % w;
                    var t = b.surface.tiles[nx, ny];
                    if (t != null && IsFresh(t.type)) return true;
                }
        }
        return false;
    }

    // ---- The per-world distance-to-liquid-water field ------------------------------------------------

    sealed class Sites
    {
        public int w, h;
        public float[] dist;          // tiles to the nearest liquid water (0 on it), Far where there is none
        public bool hasSea, hasFresh;
        public bool anySeat;
        public int anyRange = -1;     // the waterSiteRange anySeat was measured for
    }

    const float Far = 1e9f;

    static readonly List<Vector2Int> scratch8 = new List<Vector2Int>(8);
    static readonly List<Vector2Int> scratchDisc = new List<Vector2Int>();

    // Keyed on the body object, like SurfaceIndex's water field (body ids are not unique across systems).
    static readonly Dictionary<CelestialBody, Sites> sites = new Dictionary<CelestialBody, Sites>();

    /// Drop a world's cached field — terraforming flooded or drained it. Called from
    /// SurfaceIndex.InvalidateStats, which every terrain change already goes through.
    public static void Invalidate(CelestialBody b) { if (b != null) sites.Remove(b); }
    public static void InvalidateAll() => sites.Clear();

    static Sites SitesFor(CelestialBody b)
    {
        if (b == null || b.surface == null || b.surface.tiles == null) return null;
        int w = b.surface.width, h = b.surface.height;
        if (w <= 0 || h <= 0) return null;
        if (sites.TryGetValue(b, out var have) && have.w == w && have.h == h) return have;
        var made = BuildSites(b, w, h);
        sites[b] = made;
        return made;
    }

    static Sites BuildSites(CelestialBody b, int w, int h)
    {
        var s = new Sites { w = w, h = h, dist = new float[w * h] };
        var tiles = b.surface.tiles;
        bool any = false;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                var t = tiles[x, y];
                bool wet = t != null && IsLiquid(t.type);
                if (wet)
                {
                    any = true;
                    if (IsSea(t.type)) s.hasSea = true; else s.hasFresh = true;
                }
                s.dist[y * w + x] = wet ? 0f : Far;
            }
        if (!any) return s;

        // A cube-sphere: the same chamfer distances, by a search that crosses face seams.
        if (SphereGrid.IsCube(w, h)) { SurfGrid.ChamferField(b.surface, s.dist, Far); return s; }

        // Chamfer distance transform, the same two-sweep shape as SurfaceIndex's Hydro field; run twice
        // because longitude wraps and one forward/back pair cannot carry a distance across the seam.
        const float D1 = 1f, D2 = 1.41421356f;
        for (int pass = 0; pass < 2; pass++)
        {
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    Relax(s, x, y, x - 1, y, D1);
                    Relax(s, x, y, x, y - 1, D1);
                    Relax(s, x, y, x - 1, y - 1, D2);
                    Relax(s, x, y, x + 1, y - 1, D2);
                }
            for (int y = h - 1; y >= 0; y--)
                for (int x = w - 1; x >= 0; x--)
                {
                    Relax(s, x, y, x + 1, y, D1);
                    Relax(s, x, y, x, y + 1, D1);
                    Relax(s, x, y, x + 1, y + 1, D2);
                    Relax(s, x, y, x - 1, y + 1, D2);
                }
        }
        return s;
    }

    static void Relax(Sites s, int x, int y, int nx, int ny, float cost)
    {
        if (ny < 0 || ny >= s.h) return;
        nx = ((nx % s.w) + s.w) % s.w;
        float from = s.dist[ny * s.w + nx];
        if (from >= Far) return;
        int to = y * s.w + x;
        float d = from + cost;
        if (d < s.dist[to]) s.dist[to] = d;
    }
}
