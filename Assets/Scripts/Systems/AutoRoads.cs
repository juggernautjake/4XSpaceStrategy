using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// AUTO-ROADS (2026-12-14) — "Please make sure that roads and interstates and stuff get built automatically."
//
// Every settled world with a city lays its own roads, through the same build queue the toolbox paints into
// (SurfaceBuildQueue.EnqueueFixed: cost, Labor, build time, construction ghosts, freight for the materials),
// so an auto-built road is indistinguishable from a hand-painted one once it stands.
//
// WHAT IT PLANS (Plan, rarely — see WHEN below):
//   1. CITY LINKS. The world's cities (CityLogistics.CitiesOf) fall into road networks. Starting from the
//      capital's network, Prim's algorithm grows a tree: each step runs one multi-source Dijkstra (A* with a
//      zero heuristic: several targets, and road tiles cost almost nothing, so no useful admissible
//      heuristic exists) from everything already in the tree — its roads, its city footprints and every tile
//      planned so far — and stops at the FIRST tile of any unconnected network. That is the cheapest link
//      from the tree to anything, so the links come out cheapest-first and no parallel road is ever planned
//      (planned tiles are sources for the next step, at zero cost, so later links branch off earlier ones).
//      Costs per tile entered: an existing road 0.05, a queued road 0.1, a planned tile 0; open ground by
//      terrain (TerrainCost: plains 1, forest/hills 1.6, swamp 2.5, highlands/canyon 4, mountains 6, lava
//      and volcanic ground 8). Water and molten rock are impassable (a road can't stand there,
//      SurfaceBuildManager.CellBuildable), and so is every building, every non-road construction site and
//      every tile the player told us not to rebuild: auto-roads never bulldoze anything. The map's x wraps
//      (as CityFreight's routes do), so a link may cross the seam. On a CUBE-SPHERE (2026-12-18) every
//      neighbour is SphereGrid.Step, so links cross face seams, and distances are measured along the ball.
//   2. SPURS. A production building (Industry, Agriculture, or a power plant) standing OUTSIDE the city
//      limits (CapitalRange.TilesBeyond > 0 — the "build outside limits" penalty) gets a short spur to the
//      nearest network tile, when one of at most autoRoadSpurMaxLen new tiles reaches it. A rival builds only
//      inside its limits, so for a rival the test is distance instead: autoRoadRivalSpurMin tiles or more
//      from every city.
//   3. INTERSTATES. Once Interstate Highways is researched (SO_INTERSTATE; a rival's own FactionResearch),
//      the trunk routes are upgraded tile by tile: the city pairs that have carried the most freight
//      (CityFreight shipments, tallied as they leave and decaying ~0.5% a day), else the capital-to-city
//      spines, nearest city first — up to autoRoadTrunks of them, along the existing roads. The player's
//      upgrade is demolish-and-rebuild through the queue (Demolish refunds the road as a bulldozer would;
//      EnqueueFixed charges the Interstate), so for the few days a tile is under construction that link is
//      broken; autoRoadMaxPending keeps that to a couple of tiles at once. Hand-painted roads on a trunk ARE
//      upgraded (an upgrade, not a removal); a player who cancels an upgrade gets the road back through the
//      normal planner and that tile is never offered an interstate again.
//
// PACING AND MONEY. Each world earns autoRoadTilesPerDay tiles of budget (capped at 3), and holds at most
// autoRoadMaxPending auto jobs in its queue at a time — queued at the END, so the player's own jobs keep
// first call on Labor. A tile is queued only if, after paying for it, the empire still holds the reserve
// (autoRoadReserveMetal / Energy / Food, after SpeciesCosts' conversion), so auto-roads never starve the
// player's builds. A rival's economy is abstract (RivalFleets.Develop places for free), so its roads are
// ForcePlaced at the same pace.
//
// PLAYER CONTROL. Per world, the "AR" button in the Planet View toolbox (default from the Settings window's
// "Auto-build roads" switch, PlayerPrefs AutoRoads.DefaultOn, default ON). Turning a world off cancels its
// auto jobs still in the queue (refunded in full) and drops the plan. Hand-painted roads always count — they
// are simply road tiles to the planner — and are never removed. "NO ROAD HERE": a road tile (or road site)
// the player bulldozes (BuildDemolition, NotePlayerCleared), or an auto job they cancel from the queue, is
// remembered per world and never rebuilt (noRebuild, saved).
//
// WHEN. Plan runs when the world's non-road buildings change (a city founded, a building finished outside
// the limits), when a road the planner did not lay appears or goes, when Interstate research lands, when
// a "no road" tile is added, and otherwise every autoRoadReplanDays days — at most ONE world per step, and
// steps are every StepDays game days. Never per frame. The ghost line (PlanetViewAutoRoads.cs) only reads.
//
// SAVED (CoreSystemsDTO.autoRoads, optional: an older save has none and every world takes the default):
// the per-world toggle the player set and the "no road" / "no interstate" tiles. Plans, budgets and the
// freight tally are runtime and rebuild themselves.
// ============================================================================================
public static class AutoRoads
{
    // ---- state ----------------------------------------------------------------------------------------

    class Tracked
    {
        public SurfaceBuildJob job;
        public Vector2Int cell;
        public bool upgrade;
    }

    class WorldRoads
    {
        public bool? enabled;                                   // the player's choice; null = the default
        public readonly HashSet<Vector2Int> noRebuild = new HashSet<Vector2Int>();
        public readonly HashSet<Vector2Int> noUpgrade = new HashSet<Vector2Int>();
        public readonly List<Tracked> jobs = new List<Tracked>();
        public readonly HashSet<Vector2Int> autoBuilt = new HashSet<Vector2Int>();   // runtime only
        public readonly List<Vector2Int> build = new List<Vector2Int>();
        public int buildAt;
        public readonly List<Vector2Int> upgrade = new List<Vector2Int>();
        public int upgradeAt;
        public int links, spurs;
        public int sig;
        public bool dirty = true;
        public float sinceReplan;
        public float budget;
        public int version;
        public int networks = -1;
        public bool upgradeLanded;   // an interstate upgrade finished: its link re-joining is not news
        public readonly Dictionary<long, float> flow = new Dictionary<long, float>();
        public readonly HashSet<CityFreight.Shipment> seen = new HashSet<CityFreight.Shipment>();
    }

    static readonly Dictionary<CelestialBody, WorldRoads> worlds = new Dictionary<CelestialBody, WorldRoads>();
    static float acc;

    /// Game days between steps. Fine enough that a tile a day still trickles out, coarse enough that a
    /// galaxy of worlds costs nothing per frame.
    const float StepDays = 0.25f;
    const float MaxBudget = 3f;

    static readonly PerfSection PerfTick = PerfProbe.Section("Core.AutoRoads");
    static readonly PerfSection PerfPlan = PerfProbe.Section("Core.AutoRoads.Plan");

    public static void Reset() { worlds.Clear(); acc = 0f; }

    static WorldRoads For(CelestialBody b)
    {
        if (!worlds.TryGetValue(b, out var w)) { w = new WorldRoads(); worlds[b] = w; }
        return w;
    }

    // ---- the player's switches ------------------------------------------------------------------------

    const string DefaultPref = "AutoRoads.DefaultOn";
    static int defaultOn = -1;   // read lazily: PlayerPrefs must not be touched from a static initializer

    /// The Settings window's default for every world the player has not set by hand.
    public static bool DefaultOn
    {
        get
        {
            if (defaultOn < 0) { try { defaultOn = PlayerPrefs.GetInt(DefaultPref, 1) != 0 ? 1 : 0; } catch { defaultOn = 1; } }
            return defaultOn == 1;
        }
    }

    public static void SetDefault(bool on)
    {
        defaultOn = on ? 1 : 0;
        try { PlayerPrefs.SetInt(DefaultPref, defaultOn); PlayerPrefs.Save(); } catch { }
    }

    /// Is auto-roads on for this world? Rivals always build theirs.
    public static bool Enabled(CelestialBody b)
    {
        if (b == null) return false;
        if (b.owner != FactionManager.Player) return true;
        return worlds.TryGetValue(b, out var w) && w.enabled.HasValue ? w.enabled.Value : DefaultOn;
    }

    /// The Planet View toggle. Off: this world's auto jobs still in the queue are cancelled (refunded in
    /// full by SurfaceBuildQueue.Cancel) and the plan is dropped; nothing standing is touched.
    public static void SetEnabled(CelestialBody b, bool on)
    {
        if (b == null) return;
        var w = For(b);
        w.enabled = on;
        if (!on)
        {
            // Untracked BEFORE cancelling, so Reconcile does not read our own cancel as the player's "no".
            var mine = new List<Tracked>(w.jobs);
            w.jobs.Clear();
            var q = SurfaceBuildQueue.Peek(b);
            foreach (var t in mine)
                if (q != null && q.Contains(t.job)) SurfaceBuildQueue.Cancel(b, t.job);
            ClearPlan(w);
        }
        else w.dirty = true;
    }

    /// The bulldozer's hook (BuildDemolition.ConfirmSplit): every road tile or road site in the cleared
    /// cells is a "no road here" the planner keeps. Called BEFORE the cells come down.
    public static void NotePlayerCleared(CelestialBody b, IEnumerable<Vector2Int> cells)
    {
        if (b == null || cells == null) return;
        WorldRoads w = null;
        foreach (var c in cells)
        {
            bool road = false;
            var p = SurfaceBuildManager.At(b, c.x, c.y);
            if (p != null && CityFreight.IsRoad(p.Type)) road = true;
            var job = SurfaceBuildQueue.JobAt(b, c.x, c.y);
            if (job != null && CityFreight.IsRoad(job.type)) road = true;
            if (!road) continue;
            if (w == null) w = For(b);
            w.noRebuild.Add(c);
            // Its job, if ours, is the player's to cancel now: stop tracking it so it isn't counted twice.
            for (int i = w.jobs.Count - 1; i >= 0; i--) if (w.jobs[i].cell == c) w.jobs.RemoveAt(i);
            w.dirty = true;
        }
    }

    // ---- what the Planet View draws -------------------------------------------------------------------

    /// Bumped whenever the planned tiles change, so the ghost line rebuilds only then.
    public static int PlanVersion(CelestialBody b)
        => b != null && worlds.TryGetValue(b, out var w) ? w.version * 2 + (Enabled(b) ? 1 : 0) : 0;

    /// The road tiles still to be built, in build order, into `into` (cleared first).
    public static void PlannedRoads(CelestialBody b, List<Vector2Int> into)
    {
        into.Clear();
        if (b == null || !worlds.TryGetValue(b, out var w) || !Enabled(b)) return;
        for (int i = w.buildAt; i < w.build.Count; i++) into.Add(w.build[i]);
    }

    /// The road tiles still to be upgraded to Interstate.
    public static void PlannedUpgrades(CelestialBody b, List<Vector2Int> into)
    {
        into.Clear();
        if (b == null || !worlds.TryGetValue(b, out var w) || !Enabled(b)) return;
        for (int i = w.upgradeAt; i < w.upgrade.Count; i++) into.Add(w.upgrade[i]);
    }

    /// One line for the toolbox button's tooltip.
    public static string Status(CelestialBody b)
    {
        if (b == null) return "";
        if (!Enabled(b)) return "Off on this world. Roads are only built where you paint them.";
        if (!worlds.TryGetValue(b, out var w)) return "On. Nothing planned yet.";
        int roads = w.build.Count - w.buildAt, ups = w.upgrade.Count - w.upgradeAt;
        string s = roads > 0
            ? $"On. {roads} road tile{(roads == 1 ? "" : "s")} planned ({w.links} link{(w.links == 1 ? "" : "s")} between cities, {w.spurs} spur{(w.spurs == 1 ? "" : "s")} to outlying buildings)"
            : "On. Every city is joined; nothing to build";
        if (ups > 0) s += $"; {ups} tile{(ups == 1 ? "" : "s")} to upgrade to Interstate";
        s += ".";
        if (w.jobs.Count > 0) s += $" {w.jobs.Count} under construction.";
        if (w.noRebuild.Count > 0) s += $" {w.noRebuild.Count} tile{(w.noRebuild.Count == 1 ? "" : "s")} you cleared will not be rebuilt.";
        return s;
    }

    /// Rival worlds count their roads apart from their development (RivalFleets.Develop's building cap):
    /// without this a rival's roads would use up the structure budget its farms and mines are counted against.
    public static int CountNonRoad(List<PlacedBuilding> built)
    {
        if (built == null) return 0;
        int n = 0;
        foreach (var p in built) if (p != null && !CityFreight.IsRoad(p.Type)) n++;
        return n;
    }

    // ---- the tick -------------------------------------------------------------------------------------

    /// From CoreSystemsTicker (game days). Cheap between plans: a queue check and a few lookups per world.
    public static void Tick(float dtDays)
    {
        if (SystemContext.Galaxy == null || dtDays <= 0f) return;
        acc += dtDays;
        if (acc < StepDays) return;
        float dt = acc;
        acc = 0f;
        using var perf = PerfTick.Measure();
        bool planned = false;   // at most one plan per step, across every world
        foreach (var b in SystemContext.AllBodies())
        {
            if (b == null || b.surface == null || !b.settled || b.owner == null) continue;
            bool player = b.owner == FactionManager.Player;
            if (!player && FactionAI.ProfileFor(b.owner) == null) continue;
            TickWorld(b, For(b), player, dt, ref planned);
        }
    }

    static void TickWorld(CelestialBody b, WorldRoads w, bool player, float dt, ref bool planned)
    {
        if (player) Reconcile(b, w);
        if (!Enabled(b)) { if (w.build.Count > 0 || w.upgrade.Count > 0) ClearPlan(w); return; }
        var cities = CityLogistics.CitiesOf(b);
        if (cities.Count == 0 || !RoadsUnlocked(b, player)) return;

        SampleFreight(b, w, dt);
        w.sinceReplan += dt;
        int sig = Signature(b, w, player);
        if (!planned && (w.dirty || sig != w.sig || w.sinceReplan >= DesignBalance.Current.autoRoadReplanDays))
        {
            using (PerfPlan.Measure()) Plan(b, w, player);
            w.sig = sig;
            w.dirty = false;
            w.sinceReplan = 0f;
            planned = true;
        }

        w.budget = Mathf.Min(MaxBudget, w.budget + Mathf.Max(0f, DesignBalance.Current.autoRoadTilesPerDay) * dt);
        int before = w.buildAt + w.upgradeAt;
        int maxPending = Mathf.Max(1, DesignBalance.Current.autoRoadMaxPending);
        int guard = 64;
        while (w.budget >= 1f && guard-- > 0)
        {
            if (player && w.jobs.Count >= maxPending) break;
            if (!BuildNext(b, w, player)) break;
            w.budget -= 1f;
        }
        if (w.buildAt + w.upgradeAt != before) w.version++;

        if (player) NoteJoined(b, w, cities);
    }

    /// Our jobs that have left the queue: built (a road stands there) or refused (cancelled from the queue,
    /// or failed) — a refusal is remembered.
    static void Reconcile(CelestialBody b, WorldRoads w)
    {
        if (w.jobs.Count == 0) return;
        var q = SurfaceBuildQueue.Peek(b);
        for (int i = w.jobs.Count - 1; i >= 0; i--)
        {
            var t = w.jobs[i];
            if (q != null && t.job != null && q.Contains(t.job)) continue;
            w.jobs.RemoveAt(i);
            var p = SurfaceBuildManager.At(b, t.cell.x, t.cell.y);
            if (p != null && CityFreight.IsRoad(p.Type)) { w.autoBuilt.Add(t.cell); if (t.upgrade) w.upgradeLanded = true; continue; }
            // A cancelled upgrade means "no interstate here", not "no road": the planner lays the road again.
            if (t.upgrade) w.noUpgrade.Add(t.cell);
            else w.noRebuild.Add(t.cell);
            w.dirty = true;
        }
    }

    static void ClearPlan(WorldRoads w)
    {
        w.build.Clear(); w.buildAt = 0;
        w.upgrade.Clear(); w.upgradeAt = 0;
        w.links = w.spurs = 0;
        w.dirty = true;
        w.version++;
    }

    static bool RoadsUnlocked(CelestialBody b, bool player)
    {
        if (GameMode.DevMode && player) return true;
        return Has(b, player, "SO_ROADS");
    }

    static bool InterstateUnlocked(CelestialBody b, bool player)
    {
        if (GameMode.DevMode && player) return true;
        return Has(b, player, "SO_INTERSTATE");
    }

    static bool Has(CelestialBody b, bool player, string tech)
    {
        if (player) return TechManager.IsResearched(tech);
        // A rival's research state is created lazily (FactionResearch): a starting tech counts before then.
        var t = TechDatabase.Get(tech);
        return (t != null && t.starting) || FactionResearch.Has(b.owner, tech);
    }

    /// What a plan depends on, apart from the clock: the non-road buildings, the roads somebody else laid,
    /// the queue's non-auto road sites, the "no road" tiles and the interstate research.
    static int Signature(CelestialBody b, WorldRoads w, bool player)
    {
        unchecked
        {
            int h = 17, foreignRoads = 0;
            foreach (var p in SurfaceBuildManager.On(b))
            {
                if (p == null) continue;
                if (CityFreight.IsRoad(p.Type))
                {
                    if (!w.autoBuilt.Contains(new Vector2Int(p.x, p.y))) foreignRoads++;
                    continue;
                }
                h = h * 31 + (p.type * 7919 + p.x * 131 + p.y * 17 + p.TileCount * 3);
            }
            h = h * 31 + foreignRoads;
            h = h * 31 + w.noRebuild.Count * 7 + w.noUpgrade.Count;
            h = h * 31 + (InterstateUnlocked(b, player) ? 1 : 0);
            return h;
        }
    }

    // ---- building ---------------------------------------------------------------------------------------

    /// Queue (or, for a rival, place) the next planned tile. False when there is nothing to do right now —
    /// the plan is spent, or the money isn't there (the tile waits for it).
    static bool BuildNext(CelestialBody b, WorldRoads w, bool player)
    {
        var roadInfo = SurfaceBuildingDatabase.Get(SurfaceBuildingType.Road);
        while (w.buildAt < w.build.Count)
        {
            var c = w.build[w.buildAt];
            var standing = SurfaceBuildManager.At(b, c.x, c.y);
            if (standing != null)
            {
                w.buildAt++;
                if (!CityFreight.IsRoad(standing.Type)) w.dirty = true;   // something was built in the way
                continue;
            }
            var job = SurfaceBuildQueue.JobAt(b, c.x, c.y);
            if (job != null)
            {
                w.buildAt++;
                if (!CityFreight.IsRoad(job.type)) w.dirty = true;
                continue;
            }
            if (w.noRebuild.Contains(c)) { w.buildAt++; w.dirty = true; continue; }

            if (!player)
            {
                w.buildAt++;
                if (SurfaceBuildManager.ForcePlace(b, SurfaceBuildingType.Road, c.x, c.y, 0)) { w.autoBuilt.Add(c); return true; }
                w.dirty = true;
                continue;
            }

            if (!Affordable(roadInfo)) return false;
            var queued = SurfaceBuildQueue.EnqueueFixed(b, SurfaceBuildingType.Road, c.x, c.y, 0, out _);
            if (queued == null)
            {
                if (!GameMode.DevMode && !Affordable(roadInfo)) return false;
                w.buildAt++;
                w.dirty = true;   // the ground refused it: plan around it next time
                continue;
            }
            // Dev Mode finishes a job inside EnqueueFixed: it is already standing, and never in the queue.
            if (GameMode.DevMode) w.autoBuilt.Add(c);
            else w.jobs.Add(new Tracked { job = queued, cell = c });
            w.buildAt++;
            return true;
        }

        if (!InterstateUnlocked(b, player)) return false;
        var interInfo = SurfaceBuildingDatabase.Get(SurfaceBuildingType.Interstate);
        while (w.upgradeAt < w.upgrade.Count)
        {
            var c = w.upgrade[w.upgradeAt];
            var p = SurfaceBuildManager.At(b, c.x, c.y);
            if (p == null || p.Type != SurfaceBuildingType.Road || w.noUpgrade.Contains(c)) { w.upgradeAt++; continue; }

            if (!player)
            {
                // A rival's economy is abstract: its road becomes a highway in place.
                p.type = (int)SurfaceBuildingType.Interstate;
                w.autoBuilt.Add(c);
                w.upgradeAt++;
                return true;
            }

            if (!SurfaceBuildManager.CanPlaceType(b, SurfaceBuildingType.Interstate, out _)) return false;
            if (!SurfaceBuildManager.CellBuildable(b, interInfo, c.x, c.y, out _)) { w.upgradeAt++; continue; }
            if (SurfaceBuildQueue.JobAt(b, c.x, c.y) != null) { w.upgradeAt++; continue; }
            if (!Affordable(interInfo)) return false;

            // Demolish-and-rebuild through the queue: the road comes up (refunded as a bulldozer would) and the
            // Interstate goes down as an ordinary job. Ours from now on, so the signature does not see a
            // foreign road vanish.
            w.autoBuilt.Add(c);
            SurfaceBuildManager.Demolish(b, p, true);
            var queued = SurfaceBuildQueue.EnqueueFixed(b, SurfaceBuildingType.Interstate, c.x, c.y, 0, out _);
            w.upgradeAt++;
            if (queued == null)
            {
                // Every gate was asked above, so this should not happen; if it does, the road goes back.
                SurfaceBuildManager.ForcePlace(b, SurfaceBuildingType.Road, c.x, c.y, 0);
                w.noUpgrade.Add(c);
                return false;
            }
            if (!GameMode.DevMode) w.jobs.Add(new Tracked { job = queued, cell = c, upgrade = true });
            return true;
        }
        return false;
    }

    /// Can the empire pay for one of these and still keep the reserve? (Sylvans pay in food; SpeciesCosts.)
    static bool Affordable(SurfaceBuildingInfo info)
    {
        if (GameMode.DevMode) return true;
        if (info == null) return false;
        var bal = DesignBalance.Current;
        int cm = ColonyManager.DiscCost(info.costMetal), ce = ColonyManager.DiscCost(info.costEnergy);
        var c = SpeciesCosts.ForPlayer(cm, ce, SpeciesCosts.KindForTiles(info.Cells));
        if (PlayerEconomy.Get(ResourceType.Metal) - c.metal < bal.autoRoadReserveMetal) return false;
        if (PlayerEconomy.Get(ResourceType.Energy) - c.energy < bal.autoRoadReserveEnergy) return false;
        if (c.food > 0 && PlayerEconomy.Get(ResourceType.Food) - c.food < bal.autoRoadReserveFood) return false;
        return true;
    }

    /// "Roads now join ..." when the world's networks merge while auto-roads were building.
    static void NoteJoined(CelestialBody b, WorldRoads w, List<CityLogistics.City> cities)
    {
        int nets = 0;
        foreach (var c in cities) nets = Mathf.Max(nets, c.network + 1);
        // An interstate upgrade breaks its link while the tile is a site; the link coming back is not news.
        bool upgrading = w.upgradeLanded;
        foreach (var t in w.jobs) if (t.upgrade) upgrading = true;
        w.upgradeLanded = false;
        if (!upgrading && w.networks > 0 && nets < w.networks && w.autoBuilt.Count > 0)
            NotificationManager.Instance?.Push($"Roads joined on {b.name}",
                nets == 1 ? $"Every city on {b.name} is now on one road network." : $"{b.name} now has {nets} road networks.",
                null, NotifKind.Info);
        w.networks = nets;
    }

    // ---- freight tally (for the interstate trunks) ------------------------------------------------------

    static void SampleFreight(CelestialBody b, WorldRoads w, float dt)
    {
        float decay = Mathf.Pow(0.995f, dt);
        if (w.flow.Count > 0)
        {
            var keys = new List<long>(w.flow.Keys);
            foreach (var k in keys) w.flow[k] *= decay;
        }
        if (CityFreight.All.Count == 0) { w.seen.Clear(); return; }
        var list = CityFreight.On(b);
        foreach (var s in list)
        {
            if (s == null || !w.seen.Add(s)) continue;
            if (s.toCity.x == CityStock.NoCell) continue;
            long k = PairKey(s.fromCity, s.toCity);
            w.flow.TryGetValue(k, out float v);
            w.flow[k] = v + s.CargoSum;
        }
        if (w.seen.Count > 256) w.seen.IntersectWith(list);
    }

    static long PairKey(Vector2Int a, Vector2Int c)
    {
        int ka = a.x * 4096 + a.y, kc = c.x * 4096 + c.y;
        if (ka > kc) { int t = ka; ka = kc; kc = t; }
        return ((long)ka << 32) | (uint)kc;
    }

    // ============================================================================================
    // THE PLANNER
    // ============================================================================================

    const byte Free = 0, RoadCell = 1, RoadSite = 2, Blocked = 3, CityCell = 4;
    const float RoadCost = 0.05f, SiteCost = 0.1f;

    class RoadGrid
    {
        public int W, H, N;
        public PlanetSurface surf;   // the world's grid
        public bool cube;            // a cube-sphere: neighbours by SphereGrid.Step (see Neighbour)
        public byte[] kind;
        public float[] cost;      // a Free cell's terrain cost
        public int[] city;        // the city a CityCell belongs to
        public bool[] fast;       // an Interstate stands here
        public bool[] planned;
        public int[] roadComp;    // a RoadCell's cluster
        public int C;             // cities
        public int[] uf;          // union-find over cities [0, C) and road clusters [C, C + clusters)
        public float[] dist;
        public int[] prev;
    }

    static int Find(int[] uf, int k) { while (uf[k] != k) { uf[k] = uf[uf[k]]; k = uf[k]; } return k; }
    static void Union(int[] uf, int a, int c) { a = Find(uf, a); c = Find(uf, c); if (a != c) uf[a] = c; }

    static readonly int[] DX4 = { 1, -1, 0, 0 };
    static readonly int[] DY4 = { 0, 0, 1, -1 };

    /// The i-th 4-neighbour of cell `id`, x wrapping east-west; -1 off the top or bottom.
    static int Neighbour(RoadGrid g, int id, int k)
    {
        if (g.cube)
        {
            // +x, -x, +y, -y as below, across face seams (SphereGrid.Step's 0 = +x, 1 = +y, 2 = -x, 3 = -y).
            int sk = k == 0 ? 0 : k == 1 ? 2 : k == 2 ? 1 : 3;
            return SphereGrid.Step(g.W, g.H, id % g.W, id / g.W, sk, out int sx, out int sy) ? sy * g.W + sx : -1;
        }
        int x = id % g.W + DX4[k], y = id / g.W + DY4[k];
        if (y < 0 || y >= g.H) return -1;
        if (x < 0) x += g.W; else if (x >= g.W) x -= g.W;
        return y * g.W + x;
    }

    static float Enter(RoadGrid g, int i)
    {
        if (g.planned[i]) return 0f;
        switch (g.kind[i])
        {
            case RoadCell: return RoadCost;
            case RoadSite: return SiteCost;
            case Free: return g.cost[i];
            default: return float.PositiveInfinity;
        }
    }

    static RoadGrid BuildGrid(CelestialBody b, WorldRoads w, List<CityLogistics.City> cities)
    {
        var surf = b.surface;
        var g = new RoadGrid { W = surf.width, H = surf.height, surf = surf, cube = SphereGrid.IsCube(surf) };
        g.N = g.W * g.H;
        g.kind = new byte[g.N]; g.cost = new float[g.N]; g.city = new int[g.N]; g.fast = new bool[g.N];
        g.planned = new bool[g.N]; g.roadComp = new int[g.N]; g.dist = new float[g.N]; g.prev = new int[g.N];
        var roadInfo = SurfaceBuildingDatabase.Get(SurfaceBuildingType.Road);
        bool waterOk = SurfaceBuildManager.WaterAllowed(b, roadInfo);
        bool sylvan = SpeciesEconomy.SpeciesOfWorld(b) == SylvanWays.SpeciesIndex;

        for (int y = 0; y < g.H; y++)
            for (int x = 0; x < g.W; x++)
            {
                int i = y * g.W + x;
                g.city[i] = -1; g.roadComp[i] = -1;
                var tile = surf.tiles[x, y];
                if (tile == null || tile.type == TerrainType.MoltenRock) { g.kind[i] = Blocked; continue; }
                if (PlanetTerrainGenerator.IsWater(tile.type))
                {
                    if (!waterOk) { g.kind[i] = Blocked; continue; }
                    g.cost[i] = 6f;
                    continue;
                }
                g.cost[i] = TerrainCost(tile.type, sylvan);
            }

        g.C = cities.Count;
        for (int ci = 0; ci < cities.Count; ci++)
        {
            var cells = cities[ci].cells;
            if (cells == null) continue;
            foreach (var c in cells)
            {
                if (c.x < 0 || c.y < 0 || c.x >= g.W || c.y >= g.H) continue;
                int i = c.y * g.W + c.x;
                g.kind[i] = CityCell; g.city[i] = ci;
            }
        }
        foreach (var p in SurfaceBuildManager.On(b))
        {
            if (p == null || CityLogistics.IsCity(p.Type)) continue;
            bool road = CityFreight.IsRoad(p.Type), inter = CityFreight.IsInterstate(p.Type);
            foreach (var c in SurfaceBuildingDatabase.Footprint(p))
            {
                if (c.x < 0 || c.y < 0 || c.x >= g.W || c.y >= g.H) continue;
                int i = c.y * g.W + c.x;
                if (g.kind[i] == CityCell) continue;
                g.kind[i] = road ? RoadCell : Blocked;
                g.fast[i] = inter;
            }
        }
        var q = SurfaceBuildQueue.Peek(b);
        if (q != null)
            foreach (var job in q)
            {
                if (job?.cells == null) continue;
                bool road = CityFreight.IsRoad(job.type);
                foreach (var c in job.cells)
                {
                    if (c.x < 0 || c.y < 0 || c.x >= g.W || c.y >= g.H) continue;
                    int i = c.y * g.W + c.x;
                    if (g.kind[i] == Free) g.kind[i] = road ? RoadSite : Blocked;
                }
            }
        foreach (var c in w.noRebuild)
        {
            if (c.x < 0 || c.y < 0 || c.x >= g.W || c.y >= g.H) continue;
            int i = c.y * g.W + c.x;
            if (g.kind[i] == Free) g.kind[i] = Blocked;
        }

        // Road clusters, then the networks: a city joins every cluster touching its footprint, and every
        // city whose footprint touches its own (CityLogistics' rule, here with the seam joined).
        int clusters = 0;
        var stack = new Stack<int>();
        for (int i = 0; i < g.N; i++)
        {
            if (g.kind[i] != RoadCell || g.roadComp[i] >= 0) continue;
            g.roadComp[i] = clusters; stack.Push(i);
            while (stack.Count > 0)
            {
                int cur = stack.Pop();
                for (int k = 0; k < 4; k++)
                {
                    int n = Neighbour(g, cur, k);
                    if (n >= 0 && g.kind[n] == RoadCell && g.roadComp[n] < 0) { g.roadComp[n] = clusters; stack.Push(n); }
                }
            }
            clusters++;
        }
        g.uf = new int[g.C + clusters];
        for (int i = 0; i < g.uf.Length; i++) g.uf[i] = i;
        for (int i = 0; i < g.N; i++)
        {
            if (g.kind[i] != CityCell) continue;
            int ci = g.city[i];
            for (int k = 0; k < 4; k++)
            {
                int n = Neighbour(g, i, k);
                if (n < 0) continue;
                if (g.kind[n] == RoadCell) Union(g.uf, ci, g.C + g.roadComp[n]);
                else if (g.kind[n] == CityCell && g.city[n] != ci) Union(g.uf, ci, g.city[n]);
            }
        }
        return g;
    }

    /// Per tile of open ground. Water and molten rock never get here (impassable). The Sylvans grow their
    /// Root Paths (SylvanWays): living ground is easy going for roots, dead ground hard.
    static float TerrainCost(TerrainType t, bool sylvan)
    {
        float c;
        switch (t)
        {
            case TerrainType.Plains: case TerrainType.Grassland: case TerrainType.Savanna: case TerrainType.Steppe:
            case TerrainType.Beach: case TerrainType.SaltFlat: case TerrainType.Regolith: case TerrainType.Barren:
            case TerrainType.Desert: case TerrainType.Tundra: case TerrainType.Crater:
                c = 1f; break;
            case TerrainType.Forest: case TerrainType.Jungle: case TerrainType.Taiga: case TerrainType.Hills:
            case TerrainType.Snow: case TerrainType.Dunes: case TerrainType.Badlands: case TerrainType.Wasteland:
            case TerrainType.AshWaste: case TerrainType.ObsidianFlat: case TerrainType.CrackedGround:
            case TerrainType.Island: case TerrainType.Ice: case TerrainType.CrystalField: case TerrainType.MetallicCrust:
                c = 1.6f; break;
            case TerrainType.Swamp: c = 2.5f; break;
            case TerrainType.GasClouds: case TerrainType.Storm: c = 3f; break;
            case TerrainType.Highlands: case TerrainType.Canyon: case TerrainType.Glacier: c = 4f; break;
            case TerrainType.Mountains: c = 6f; break;
            case TerrainType.MagmaField: case TerrainType.LavaRock: case TerrainType.Volcano:
            case TerrainType.GeyserField: case TerrainType.CryoVolcano:
                c = 8f; break;
            default: c = 1.5f; break;
        }
        if (sylvan)
        {
            switch (t)
            {
                case TerrainType.Forest: case TerrainType.Jungle: case TerrainType.Taiga: case TerrainType.Grassland:
                case TerrainType.Savanna: case TerrainType.Swamp: case TerrainType.Steppe: case TerrainType.Plains:
                    c *= 0.6f; break;
                case TerrainType.Desert: case TerrainType.Dunes: case TerrainType.Barren: case TerrainType.Wasteland:
                case TerrainType.AshWaste: case TerrainType.SaltFlat: case TerrainType.Regolith: case TerrainType.Badlands:
                case TerrainType.CrackedGround: case TerrainType.ObsidianFlat: case TerrainType.Crater:
                    c *= 1.5f; break;
            }
        }
        return c;
    }

    // A binary min-heap of (cost, cell), reused between searches.
    static float[] hk = new float[256];
    static int[] hv = new int[256];
    static int hn;

    static void Push(float k, int v)
    {
        if (hn == hk.Length) { System.Array.Resize(ref hk, hn * 2); System.Array.Resize(ref hv, hn * 2); }
        int i = hn++;
        while (i > 0)
        {
            int up = (i - 1) >> 1;
            if (hk[up] <= k) break;
            hk[i] = hk[up]; hv[i] = hv[up]; i = up;
        }
        hk[i] = k; hv[i] = v;
    }

    static int Pop(out float k)
    {
        k = hk[0]; int top = hv[0];
        hn--;
        if (hn > 0)
        {
            float lk = hk[hn]; int lv = hv[hn];
            int i = 0;
            while (true)
            {
                int l = i * 2 + 1;
                if (l >= hn) break;
                int r = l + 1;
                int m = r < hn && hk[r] < hk[l] ? r : l;
                if (hk[m] >= lk) break;
                hk[i] = hk[m]; hv[i] = hv[m]; i = m;
            }
            hk[i] = lk; hv[i] = lv;
        }
        return top;
    }

    static void ResetSearch(RoadGrid g)
    {
        for (int i = 0; i < g.N; i++) { g.dist[i] = float.PositiveInfinity; g.prev[i] = -1; }
        hn = 0;
    }

    static void Seed(RoadGrid g, int i, float d)
    {
        if (i < 0 || d >= g.dist[i]) return;
        g.dist[i] = d; g.prev[i] = -1; Push(d, i);
    }

    /// Dijkstra from the seeded cells over passable ground (4-neighbour, x wrapping) until the first cell
    /// `isTarget` accepts; that cell, or -1. Visits each cell at most once: bounded by the grid.
    static int Run(RoadGrid g, System.Func<int, bool> isTarget, float maxCost)
    {
        while (hn > 0)
        {
            int cur = Pop(out float d);
            if (d > g.dist[cur]) continue;
            if (d > maxCost) return -1;
            if (isTarget(cur)) return cur;
            for (int k = 0; k < 4; k++)
            {
                int n = Neighbour(g, cur, k);
                if (n < 0) continue;
                float e = Enter(g, n);
                if (float.IsPositiveInfinity(e)) continue;
                float nd = d + e;
                if (nd < g.dist[n]) { g.dist[n] = nd; g.prev[n] = cur; Push(nd, n); }
            }
        }
        return -1;
    }

    static bool AdjacentToCityIn(RoadGrid g, int i, int root, bool inRoot)
    {
        for (int k = 0; k < 4; k++)
        {
            int n = Neighbour(g, i, k);
            if (n < 0 || g.kind[n] != CityCell) continue;
            bool same = Find(g.uf, g.city[n]) == root;
            if (same == inRoot) return true;
        }
        return false;
    }

    /// The cells from `end` back to its source, in that order (end first).
    static List<int> WalkBack(RoadGrid g, int end)
    {
        var path = new List<int>();
        for (int c = end; c >= 0; c = g.prev[c]) { path.Add(c); if (path.Count > g.N) break; }
        return path;
    }

    static void Plan(CelestialBody b, WorldRoads w, bool player)
    {
        w.build.Clear(); w.buildAt = 0;
        w.upgrade.Clear(); w.upgradeAt = 0;
        w.links = w.spurs = 0;
        w.version++;

        var cities = CityLogistics.CitiesOf(b);
        if (cities.Count == 0) return;
        var g = BuildGrid(b, w, cities);
        var bal = DesignBalance.Current;

        int capital = 0;
        for (int i = 0; i < cities.Count; i++) if (cities[i].isCapital) { capital = i; break; }
        int tree = Find(g.uf, capital);

        // ---- 1. link the networks: Prim, one Dijkstra per link ----
        for (int step = 0; step < cities.Count; step++)
        {
            var cityRoots = new HashSet<int>();
            for (int i = 0; i < g.C; i++) cityRoots.Add(Find(g.uf, i));
            if (cityRoots.Count <= 1) break;

            ResetSearch(g);
            for (int i = 0; i < g.N; i++)
            {
                if (g.planned[i] || (g.kind[i] == RoadCell && Find(g.uf, g.C + g.roadComp[i]) == tree)) Seed(g, i, 0f);
                else if (g.kind[i] == CityCell && Find(g.uf, g.city[i]) == tree)
                    for (int k = 0; k < 4; k++)
                    {
                        int n = Neighbour(g, i, k);
                        if (n >= 0) { float e = Enter(g, n); if (!float.IsPositiveInfinity(e)) Seed(g, n, e); }
                    }
            }
            int treeNow = tree;
            int end = Run(g, i =>
            {
                if (g.kind[i] == RoadCell)
                {
                    int r = Find(g.uf, g.C + g.roadComp[i]);
                    if (r != treeNow && cityRoots.Contains(r)) return true;
                }
                return AdjacentToCityIn(g, i, treeNow, false);
            }, float.PositiveInfinity);
            if (end < 0) break;   // the rest can't be reached by road (across a sea): leave them be

            // The network it reached joins the tree.
            int joined = -1;
            if (g.kind[end] == RoadCell) joined = g.C + g.roadComp[end];
            else
                for (int k = 0; k < 4 && joined < 0; k++)
                {
                    int n = Neighbour(g, end, k);
                    if (n >= 0 && g.kind[n] == CityCell && Find(g.uf, g.city[n]) != tree) joined = g.city[n];
                }
            if (joined < 0) break;

            var path = WalkBack(g, end);
            path.Reverse();   // from the tree outward, so a half-built link is still a road off the network
            int added = 0;
            foreach (int c in path)
                if (g.kind[c] == Free && !g.planned[c]) { g.planned[c] = true; w.build.Add(new Vector2Int(c % g.W, c / g.W)); added++; }
            Union(g.uf, tree, joined);
            tree = Find(g.uf, tree);
            if (added > 0) w.links++;
        }

        // ---- 2. spurs to outlying production ----
        var outliers = new List<PlacedBuilding>();
        foreach (var p in SurfaceBuildManager.On(b))
        {
            if (p == null || CityLogistics.IsCity(p.Type) || !IsProduction(p.Info)) continue;
            bool outlying = player ? CapitalRange.TilesBeyond(b, p) > 0 : FarFromCities(b.surface, p, cities, bal.autoRoadRivalSpurMin);
            if (outlying) outliers.Add(p);
        }
        int maxLen = Mathf.Max(1, bal.autoRoadSpurMaxLen);
        foreach (var p in outliers)
        {
            if (w.spurs >= bal.autoRoadMaxSpurs) break;
            ResetSearch(g);
            foreach (var c in SurfaceBuildingDatabase.Footprint(p))
            {
                if (c.x < 0 || c.y < 0 || c.x >= g.W || c.y >= g.H) continue;
                int i = c.y * g.W + c.x;
                for (int k = 0; k < 4; k++)
                {
                    int n = Neighbour(g, i, k);
                    if (n >= 0) { float e = Enter(g, n); if (!float.IsPositiveInfinity(e)) Seed(g, n, e); }
                }
            }
            int treeNow = tree;
            // A generous cost ceiling: no spur is longer than maxLen new tiles, and the worst tile costs 8.
            int end = Run(g, i =>
                g.planned[i]
                || (g.kind[i] == RoadCell && Find(g.uf, g.C + g.roadComp[i]) == treeNow)
                || AdjacentToCityIn(g, i, treeNow, true), maxLen * 8f + 1f);
            if (end < 0) continue;
            var path = WalkBack(g, end);   // network end first: built from the network outward
            var fresh = new List<int>();
            foreach (int c in path) if (g.kind[c] == Free && !g.planned[c]) fresh.Add(c);
            if (fresh.Count == 0 || fresh.Count > maxLen) continue;   // already on the network, or too far to help
            foreach (int c in fresh) { g.planned[c] = true; w.build.Add(new Vector2Int(c % g.W, c / g.W)); }
            w.spurs++;
        }

        // ---- 3. interstate trunks ----
        if (InterstateUnlocked(b, player)) PlanTrunks(b, w, g, cities, capital, bal);
    }

    static bool IsProduction(SurfaceBuildingInfo info)
    {
        if (info == null) return false;
        if (info.category == SurfaceBuildingCategory.Industry || info.category == SurfaceBuildingCategory.Agriculture) return true;
        return info.category == SurfaceBuildingCategory.Electrical && info.energyPerSec > 0f;
    }

    static bool FarFromCities(PlanetSurface s, PlacedBuilding p, List<CityLogistics.City> cities, int min)
    {
        var fp = SurfaceBuildingDatabase.Footprint(p);
        if (fp == null || fp.Count == 0) return false;
        var at = fp[0];
        // A cube-sphere: tiles along the ball (CityLogistics.CubeDist), not atlas Chebyshev.
        var surf = SphereGrid.IsCube(s) ? s : null;
        if (surf != null)
        {
            foreach (var c in cities)
                if (c.cells != null && CityLogistics.CubeDist(surf, c.cells, at) < min) return false;
            return true;
        }
        foreach (var c in cities)
        {
            if (c.cells == null) continue;
            foreach (var cc in c.cells)
                if (Mathf.Max(Mathf.Abs(cc.x - at.x), Mathf.Abs(cc.y - at.y)) < min) return false;
        }
        return true;
    }

    /// The trunk roads to upgrade: the busiest freight pairs, else the capital's spines, along existing road.
    static void PlanTrunks(CelestialBody b, WorldRoads w, RoadGrid g, List<CityLogistics.City> cities, int capital, DesignBalanceData bal)
    {
        if (cities.Count < 2) return;
        var pairs = new List<Vector2Int>();
        var seenPair = new HashSet<long>();
        void AddPair(int pa, int pb)
        {
            if (pa < 0 || pb < 0 || pa == pb) return;
            long pk = pa < pb ? ((long)pa << 32) | (uint)pb : ((long)pb << 32) | (uint)pa;
            if (seenPair.Add(pk)) pairs.Add(new Vector2Int(pa, pb));
        }

        // Busiest first.
        var flows = new List<KeyValuePair<long, float>>(w.flow);
        flows.Sort((x, y) => y.Value.CompareTo(x.Value));
        foreach (var kv in flows)
        {
            if (kv.Value < bal.autoRoadTrunkMinFreight || pairs.Count >= bal.autoRoadTrunks) break;
            int ka = (int)(kv.Key >> 32), kc = (int)(kv.Key & 0xffffffffL);
            AddPair(CityAtKey(cities, ka), CityAtKey(cities, kc));
        }
        // Else (or to fill up) the capital's spines, nearest city first.
        if (pairs.Count < bal.autoRoadTrunks)
        {
            var order = new List<int>();
            for (int i = 0; i < cities.Count; i++) if (i != capital) order.Add(i);
            var cap = Origin(cities[capital]);
            order.Sort((x, y) => WrapDist(g, Origin(cities[x]), cap).CompareTo(WrapDist(g, Origin(cities[y]), cap)));
            foreach (int i in order) { if (pairs.Count >= bal.autoRoadTrunks) break; AddPair(capital, i); }
        }

        var queued = new HashSet<int>();
        foreach (var pr in pairs)
        {
            // Along standing road only: a trunk is a road that already exists.
            ResetSearch(g);
            int fromC = pr.x, toC = pr.y;
            for (int i = 0; i < g.N; i++)
                if (g.kind[i] == RoadCell && AdjacentToCity(g, i, fromC)) Seed(g, i, 0f);
            int end = RunRoads(g, i => AdjacentToCity(g, i, toC));
            if (end < 0) continue;
            foreach (int c in WalkBack(g, end))
            {
                var v = new Vector2Int(c % g.W, c / g.W);
                if (g.kind[c] == RoadCell && !g.fast[c] && !w.noUpgrade.Contains(v) && queued.Add(c)) w.upgrade.Add(v);
            }
        }
        // Built from the capital outward reads best, but the pairs already run that way; keep their order.
    }

    static int RunRoads(RoadGrid g, System.Func<int, bool> isTarget)
    {
        while (hn > 0)
        {
            int cur = Pop(out float d);
            if (d > g.dist[cur]) continue;
            if (isTarget(cur)) return cur;
            for (int k = 0; k < 4; k++)
            {
                int n = Neighbour(g, cur, k);
                if (n < 0 || g.kind[n] != RoadCell) continue;
                float nd = d + 1f;
                if (nd < g.dist[n]) { g.dist[n] = nd; g.prev[n] = cur; Push(nd, n); }
            }
        }
        return -1;
    }

    static bool AdjacentToCity(RoadGrid g, int i, int city)
    {
        for (int k = 0; k < 4; k++)
        {
            int n = Neighbour(g, i, k);
            if (n >= 0 && g.kind[n] == CityCell && g.city[n] == city) return true;
        }
        return false;
    }

    static Vector2Int Origin(CityLogistics.City c)
        => c.building != null ? new Vector2Int(c.building.x, c.building.y) : (c.cells != null && c.cells.Count > 0 ? c.cells[0] : Vector2Int.zero);

    static int CityAtKey(List<CityLogistics.City> cities, int key)
    {
        var cell = new Vector2Int(key / 4096, key % 4096);
        for (int i = 0; i < cities.Count; i++)
        {
            if (Origin(cities[i]) == cell) return i;
            if (cities[i].cells != null && cities[i].cells.Contains(cell)) return i;
        }
        return -1;
    }

    static int WrapDist(RoadGrid g, Vector2Int a, Vector2Int c)
    {
        if (g.cube) return Mathf.RoundToInt(SphereGrid.CellDistance(g.surf, a, c));
        int dx = Mathf.Abs(a.x - c.x);
        dx = Mathf.Min(dx, g.W - dx);
        return dx + Mathf.Abs(a.y - c.y);
    }

    // ---- save / load --------------------------------------------------------------------------------

    public static AutoRoadsDTO Export()
    {
        var d = new AutoRoadsDTO();
        var gal = SystemContext.Galaxy;
        if (gal == null) return d;
        for (int si = 0; si < gal.systems.Count; si++)
        {
            var sys = gal.systems[si];
            if (sys == null) continue;
            foreach (var b in sys.AllBodies())
            {
                if (b == null || !worlds.TryGetValue(b, out var w)) continue;
                if (!w.enabled.HasValue && w.noRebuild.Count == 0 && w.noUpgrade.Count == 0) continue;
                var e = new AutoRoadsWorldDTO { system = si, body = b.id, toggle = w.enabled.HasValue ? (w.enabled.Value ? 1 : 0) : -1 };
                foreach (var c in w.noRebuild) { e.noRoadX.Add(c.x); e.noRoadY.Add(c.y); }
                foreach (var c in w.noUpgrade) { e.noUpgradeX.Add(c.x); e.noUpgradeY.Add(c.y); }
                d.worlds.Add(e);
            }
        }
        return d;
    }

    /// After the galaxy is restored. Null or empty (an older save): every world takes the default.
    public static void Import(AutoRoadsDTO d)
    {
        Reset();
        var gal = SystemContext.Galaxy;
        if (d?.worlds == null || gal == null) return;
        foreach (var e in d.worlds)
        {
            if (e == null || e.system < 0 || e.system >= gal.systems.Count || gal.systems[e.system] == null) continue;
            foreach (var b in gal.systems[e.system].AllBodies())
            {
                if (b == null || b.id != e.body) continue;
                var w = For(b);
                if (e.toggle >= 0) w.enabled = e.toggle == 1;
                if (e.noRoadX != null && e.noRoadY != null)
                    for (int i = 0; i < Mathf.Min(e.noRoadX.Count, e.noRoadY.Count); i++) w.noRebuild.Add(new Vector2Int(e.noRoadX[i], e.noRoadY[i]));
                if (e.noUpgradeX != null && e.noUpgradeY != null)
                    for (int i = 0; i < Mathf.Min(e.noUpgradeX.Count, e.noUpgradeY.Count); i++) w.noUpgrade.Add(new Vector2Int(e.noUpgradeX[i], e.noUpgradeY[i]));
                break;
            }
        }
    }
}

/// 2026-12-14 auto-roads: the saved part of AutoRoads (CoreSystemsDTO.autoRoads). Empty in older saves.
[System.Serializable]
public class AutoRoadsDTO
{
    public List<AutoRoadsWorldDTO> worlds = new List<AutoRoadsWorldDTO>();
}

[System.Serializable]
public class AutoRoadsWorldDTO
{
    public int system, body;
    public int toggle = -1;   // -1 the default, 0 off, 1 on
    public List<int> noRoadX = new List<int>(), noRoadY = new List<int>();
    public List<int> noUpgradeX = new List<int>(), noUpgradeY = new List<int>();
}
