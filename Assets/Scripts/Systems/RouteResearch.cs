using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// ROUTE RESEARCH (2026-12-10) — charting hyperlanes is research, one route at a time
//
// "Hyperlanes should not appear immediately. They should only become possible once we have the tech to use
// them. And we should have to actually research them to discover the fast travel routes to use."
//
// With Hyperlane Navigation (PH_FTL_LANE) every lane out of a system the player knows shows UNCHARTED
// (Hyperlanes.PlayerState; drawn dashed with a "?"). An uncharted lane can't be travelled. To chart it:
//
//   ROUTE PROJECT  "Chart route: A – B". Started from a move order whose hyperlane route needs uncharted
//                  lanes (right-click menu / Send To window: "Research route", ships wait and set off by
//                  hyperlane when it is charted), or by clicking the lane's "?" (UI/HyperlaneRouteUI.cs).
//                  Cost = CostBase + CostPer1000 x lane length / 1000 RP (a 2,100-unit home lane ~ 82 RP).
//                  Projects form a QUEUE; the FRONT one is worked on. Each game day it gains
//                      FloorPerDay (free: the navigators' own work)
//                    + Share x the empire's research income (ResearchManager.IncomePerSecond, = per day),
//                  and that share is SPENT from the research bank (Physics first, then any pool) through
//                  ResearchManager.SpendFrom / SpendAny — the one place research points are spent — so the
//                  bank grows at (1 - Share) of income while a route is being charted. If the bank is empty
//                  the paid part waits (FloorPerDay still runs). Normal tech research is untouched (it is
//                  paid up front and progresses on its own clock in TechManager).
//                  Early game (~0.8 RP/day of income): ~0.5 RP/day -> the first lane takes ~160 days, about
//                  2.5 minutes at 1x.
//   SURVEY SCOPES  Hyperlanes' "Scan for Hyperlanes" (a science ship, laneScanDays 16 / scopes) is the
//                  faster way: it charts every lane out of its system, which COMPLETES any route project on
//                  those lanes at once (points already spent on it are not refunded).
// When a lane is charted any waiting order whose lanes are all charted resumes (UnitManager.IssueMoveVia,
// Hyperlane). Sublight between the stars is always offered beside it ("Go sublight (slow)").
//
// RIVALS (TickRivals, once a game day): a rival with Hyperlane Navigation works one route at a time — the
// shortest uncharted lane out of a system it owns or has reached by lane — at FloorPerDay + Share x its
// income (FactionResearch's own formula: 1 + population/50 per world), drawn from its Physics pool.
// Their charted sets live in Hyperlanes (ChartRival); FtlTravel routes their ships over them.
//
// SAVED in CoreSystemsDTO.routes (RouteResearchDTO): projects, waiting orders, rivals' lanes + projects.
// Older saves: absent -> no projects; lanes they had charted stay charted (CoreSystemsDTO.lanesFound).
// ============================================================================================

[System.Serializable]
public class RouteProjectDTO
{
    public int key = -1;
    public float progress, cost;
}

[System.Serializable]
public class RouteWaitDTO
{
    public List<int> unitIds = new List<int>();
    public List<int> lanes = new List<int>();
    public int fromSys = -1, toSys = -1, bodyId = -1;
    public bool isPoint, dock;
    public float px, py, pz;
}

[System.Serializable]
public class RivalRoutesDTO
{
    public int factionId = -1;
    public List<int> lanes = new List<int>();
    public int projectKey = -1;
    public float progress, cost;
}

[System.Serializable]
public class RouteResearchDTO
{
    public List<RouteProjectDTO> projects = new List<RouteProjectDTO>();
    public List<RouteWaitDTO> waits = new List<RouteWaitDTO>();
    public List<RivalRoutesDTO> rivals = new List<RivalRoutesDTO>();
}

public static class RouteResearch
{
    // ---- Tuning (documented in the header and CODEBASE_GUIDE) ----------------------------------
    /// RP every route costs, plus CostPer1000 per 1,000 units of lane length.
    public const float CostBase = 40f, CostPer1000 = 20f;
    /// Share of the empire's research income drawn into the front route project while one is queued.
    public const float Share = 0.30f;
    /// Free progress per game day on the front project (and a rival's), so a route always finishes.
    public const float FloorPerDay = 0.25f;
    /// An order may queue at most this many uncharted lanes at once.
    public const int MaxLanesPerOrder = 4;

    public class Project { public int key; public float progress, cost; }

    class Wait
    {
        public readonly List<int> unitIds = new List<int>();
        public readonly List<Unit> units = new List<Unit>();
        public readonly List<int> lanes = new List<int>();
        public int fromSys = -1, toSys = -1, bodyId = -1;
        public bool isPoint, dock;
        public Vector3 point;
    }

    class RivalProject { public int key = -1; public float progress, cost; }

    static readonly List<Project> projects = new List<Project>();
    static readonly List<Wait> waits = new List<Wait>();
    static readonly Dictionary<int, RivalProject> rivalProjects = new Dictionary<int, RivalProject>();
    static float owed, rivalClock;

    /// Bumps when the project list changes (the route panel rebuilds off it).
    public static int Version { get; private set; }

    public static IReadOnlyList<Project> Projects => projects;

    public static void Reset()
    {
        projects.Clear(); waits.Clear(); rivalProjects.Clear();
        owed = 0f; rivalClock = 0f;
        Version++;
    }

    // ---- Queries ---------------------------------------------------------------------------------

    public static float CostOfLength(float length) => Mathf.Round(CostBase + CostPer1000 * Mathf.Max(0f, length) / 1000f);

    public static float CostOf(int lane) => lane >= 0 && lane < Hyperlanes.Count ? CostOfLength(Hyperlanes.Get(lane).length) : CostBase;

    static Project Find(int key)
    {
        for (int i = 0; i < projects.Count; i++) if (projects[i].key == key) return projects[i];
        return null;
    }

    public static bool IsQueued(int key) => Find(key) != null;

    public static int QueueIndex(int key)
    {
        for (int i = 0; i < projects.Count; i++) if (projects[i].key == key) return i;
        return -1;
    }

    /// Route-research points per game day the front project gains now (floor + the share of income).
    public static float RatePerDay() => FloorPerDay + Share * Mathf.Max(0f, ResearchManager.IncomePerSecond());

    /// 0..1 progress of the project on this lane (key), or -1.
    public static float Progress01(int key)
    {
        var p = Find(key);
        return p == null ? -1f : p.cost > 0f ? Mathf.Clamp01(p.progress / p.cost) : 1f;
    }

    /// Days until the project on this lane (key) is done: everything ahead of it in the queue, then itself.
    public static float EtaDays(int key)
    {
        float left = 0f;
        for (int i = 0; i < projects.Count; i++)
        {
            left += Mathf.Max(0f, projects[i].cost - projects[i].progress);
            if (projects[i].key == key) return left / Mathf.Max(0.01f, RatePerDay());
        }
        return -1f;
    }

    /// Ships waiting on this lane (key).
    public static int WaitingShips(int key)
    {
        int n = 0;
        for (int i = 0; i < waits.Count; i++) if (waits[i].lanes.Contains(key)) n += waits[i].unitIds.Count;
        return n;
    }

    // ---- Starting / cancelling ------------------------------------------------------------------

    /// Queue a route project on lane `lane` (index). False when it is charted, queued, or Hyperlane
    /// Navigation is missing. Dev Mode charts it at once.
    public static bool Start(int lane, bool notify)
    {
        int key = Hyperlanes.KeyOf(lane);
        if (key < 0 || Hyperlanes.ChartedKey(key) || IsQueued(key) || !FtlRules.PlayerOwns(FtlMethod.Hyperlane)) return false;
        if (GameMode.DevMode)
        {
            Hyperlanes.Discover(lane, false);
            Push($"Route charted: {Hyperlanes.LaneName(lane)}", "Dev Mode: charted at once. Ships with a Hyper Drive can travel it.", NotifKind.Discovery);
            return true;
        }
        var p = new Project { key = key, cost = CostOf(lane) };
        projects.Add(p);
        Version++;
        Hyperlanes.NotifyChanged();
        if (notify)
            Push($"Route research: {Hyperlanes.LaneName(lane)}",
                $"Charting this hyperlane costs {p.cost:0} RP, paid from {Share * 100f:0}% of your research income (plus {FloorPerDay:0.##} RP/day of navigators' work): about {GameCalendar.Duration(EtaDays(key))}. A science ship scanning either system charts it at once.",
                NotifKind.Research);
        return true;
    }

    public static void Cancel(int key)
    {
        var p = Find(key);
        if (p == null) return;
        projects.Remove(p);
        DropWaitsOn(key);
        Version++;
        Hyperlanes.NotifyChanged();
    }

    /// Move a queued project to the front (it is the one worked on).
    public static void Prioritise(int key)
    {
        var p = Find(key);
        if (p == null || projects[0] == p) return;
        projects.Remove(p);
        projects.Insert(0, p);
        Version++;
    }

    static void DropWaitsOn(int key)
    {
        for (int i = waits.Count - 1; i >= 0; i--)
            if (waits[i].lanes.Contains(key))
            {
                var w = waits[i];
                waits.RemoveAt(i);
                Push("Route research cancelled", $"{w.unitIds.Count} ship{(w.unitIds.Count == 1 ? "" : "s")} waiting for it stay where they are.", NotifKind.Info);
            }
    }

    // ---- Orders between the stars ---------------------------------------------------------------

    /// What researching the route for this order would take (menus; allocates).
    public class Offer
    {
        public StarSystemData from, to;
        public readonly List<int> lanes = new List<int>();   // uncharted lanes on the route (indices), in order
        public int newLanes;                                  // not yet queued
        public float cost;                                    // RP of the new ones
        public float etaDays;                                 // until the last of them is charted
        public bool tooFar, anyDrive;
        public string Name => lanes.Count == 1 ? Hyperlanes.LaneName(lanes[0])
                            : $"{Hyperlanes.LaneName(lanes[0])} (+{lanes.Count - 1} more lane{(lanes.Count == 2 ? "" : "s")})";
    }

    static readonly List<int> scratch = new List<int>();

    /// An offer when the group (the player's, with Hyperlane Navigation) is in a star system and `to` is in
    /// another one that no CHARTED route reaches. Null otherwise.
    public static Offer OfferFor(List<Unit> group, Vector3 to)
    {
        if (group == null || group.Count == 0 || group[0] == null || group[0].owner != FactionManager.Player) return null;
        if (!FtlRules.PlayerOwns(FtlMethod.Hyperlane)) return null;
        var from = ShipRoster.SystemOf(group[0]);
        var toSys = ShipRoster.SystemAt(to);
        if (from == null || toSys == null || from == toSys) return null;
        int a = Hyperlanes.IndexOf(from), b = Hyperlanes.IndexOf(toSys);
        if (Hyperlanes.Route(a, b, FactionManager.Player, scratch)) return null;   // already charted all the way
        if (!Hyperlanes.Route(a, b, true, scratch)) return null;
        var o = new Offer { from = from, to = toSys };
        int prev = a;
        for (int i = 0; i < scratch.Count; i++)
        {
            int lane = Hyperlanes.LaneBetween(prev, scratch[i]);
            prev = scratch[i];
            if (lane < 0) continue;
            int key = Hyperlanes.KeyOf(lane);
            if (Hyperlanes.ChartedKey(key)) continue;
            o.lanes.Add(lane);
            if (!IsQueued(key)) { o.newLanes++; o.cost += CostOf(lane); }
        }
        if (o.lanes.Count == 0) return null;
        o.tooFar = o.lanes.Count > MaxLanesPerOrder;
        float left = o.cost;
        for (int i = 0; i < projects.Count; i++) left += Mathf.Max(0f, projects[i].cost - projects[i].progress);
        // Already-queued lanes on the route may sit anywhere in the queue: the whole queue is the safe bound.
        o.etaDays = left / Mathf.Max(0.01f, RatePerDay());
        for (int i = 0; i < group.Count; i++) if (group[i] != null && FtlRules.ShipCan(group[i], FtlMethod.Hyperlane)) { o.anyDrive = true; break; }
        return o;
    }

    /// Queue the offer's lanes; with `wait`, the group holds and sets off by hyperlane once every lane is
    /// charted (`body` or the point `pt`, `dock` as ShipOrder.dock).
    public static void Request(Offer o, List<Unit> group, CelestialBody body, Vector3 pt, bool dock, bool wait)
    {
        if (o == null || o.tooFar) return;
        for (int i = 0; i < o.lanes.Count; i++) Start(o.lanes[i], false);
        string eta = GameCalendar.Duration(EtaDays(Hyperlanes.KeyOf(o.lanes[o.lanes.Count - 1])));
        bool any = false;
        for (int i = 0; i < o.lanes.Count; i++) if (!Hyperlanes.ChartedKey(Hyperlanes.KeyOf(o.lanes[i]))) { any = true; break; }
        if (wait && group != null)
        {
            var w = new Wait
            {
                fromSys = Hyperlanes.IndexOf(o.from), toSys = Hyperlanes.IndexOf(o.to),
                bodyId = body != null ? body.id : -1, isPoint = body == null, dock = dock, point = pt,
            };
            for (int i = 0; i < group.Count; i++)
                if (group[i] != null && !group[i].IsDestroyed) { w.units.Add(group[i]); w.unitIds.Add(group[i].id); }
            for (int i = 0; i < o.lanes.Count; i++) w.lanes.Add(Hyperlanes.KeyOf(o.lanes[i]));
            if (w.units.Count > 0) waits.Add(w);
        }
        if (!any) { CheckWaits(); return; }   // Dev Mode charted them already: the ships go now
        Push($"Route research: {o.Name}",
            $"Charting {o.lanes.Count} lane{(o.lanes.Count == 1 ? "" : "s")} to {o.to.name}" + (o.cost > 0f ? $" ({o.cost:0} RP)" : "") +
            $", paid from {Share * 100f:0}% of your research income: about {eta}." +
            (wait ? " The ships wait here and set off by hyperlane when it is charted." : "") +
            " A science ship scanning the system charts its lanes faster.", NotifKind.Research);
        Version++;
    }

    // ---- Daily -------------------------------------------------------------------------------------

    /// Hyperlanes.Tick (CoreSystemsTicker), with the game days that passed.
    public static void Tick(float dtDays)
    {
        if (dtDays <= 0f) return;
        TickPlayer(dtDays);
        rivalClock += dtDays;
        if (rivalClock >= 1f) { float d = rivalClock; rivalClock = 0f; TickRivals(d); }
    }

    static void TickPlayer(float dt)
    {
        if (projects.Count == 0) { owed = 0f; return; }
        if (!FtlRules.PlayerOwns(FtlMethod.Hyperlane)) return;
        var p = projects[0];
        float gain = FloorPerDay * dt;
        owed += Share * Mathf.Max(0f, ResearchManager.IncomePerSecond()) * dt;
        int whole = Mathf.FloorToInt(owed);
        if (whole > 0)
        {
            int paid = Pay(whole);
            owed -= whole;
            if (paid < whole) owed = Mathf.Min(owed + (whole - paid), 3f);   // a short bank waits, never runs a debt
            gain += paid;
        }
        p.progress += gain;
        if (p.progress >= p.cost) Complete(p);
    }

    /// Spend up to `n` RP from the bank: Physics first, then any pool. Returns what was paid.
    static int Pay(int n)
    {
        if (ResearchManager.SpendFrom(ResearchPool.Physics, n)) return n;
        if (ResearchManager.SpendAny(n)) return n;
        int have = Mathf.Min(n, ResearchManager.ResearchPoints);
        return have > 0 && ResearchManager.SpendAny(have) ? have : 0;
    }

    static void Complete(Project p)
    {
        projects.Remove(p);
        Version++;
        int lane = Hyperlanes.IndexOfKey(p.key);
        if (lane >= 0) Hyperlanes.Discover(lane, false);   // calls OnCharted -> CheckWaits
        Push($"Route charted: {Hyperlanes.LaneName(lane)}", "Your navigators have charted this hyperlane. Ships with a Hyper Drive can now travel it.", NotifKind.Discovery);
        CheckWaits();
    }

    /// Hyperlanes, whenever the player charts a lane by any means. A scan finishes the project on it.
    public static void OnCharted(int key, bool byScan)
    {
        var p = Find(key);
        if (p != null)
        {
            projects.Remove(p);
            Version++;
            if (byScan) Push($"Route research done by survey: {Hyperlanes.LaneName(Hyperlanes.IndexOfKey(key))}",
                "A science ship's scan charted the lane before the route project finished.", NotifKind.Discovery);
        }
        CheckWaits();
    }

    static readonly List<Unit> resumeScratch = new List<Unit>();

    /// Resume every waiting order whose lanes are all charted; drop one whose lanes are no longer charted or queued.
    static void CheckWaits()
    {
        var um = UnitManager.Instance;
        for (int i = waits.Count - 1; i >= 0; i--)
        {
            var w = waits[i];
            bool ready = true, dead = false;
            for (int k = 0; k < w.lanes.Count; k++)
            {
                if (Hyperlanes.ChartedKey(w.lanes[k])) continue;
                ready = false;
                if (!IsQueued(w.lanes[k])) dead = true;
            }
            if (dead) { waits.RemoveAt(i); continue; }
            if (!ready || um == null) continue;
            waits.RemoveAt(i);
            Resume(um, w);
        }
    }

    static void Resume(UnitManager um, Wait w)
    {
        ResolveUnits(um, w);
        resumeScratch.Clear();
        for (int i = 0; i < w.units.Count; i++)
        {
            var u = w.units[i];
            // Still here and still free: a ship given other orders meanwhile has moved on.
            if (u == null || u.IsDestroyed || u.status != UnitStatus.Idle || u.orders.Count > 0) continue;
            if (Hyperlanes.IndexOf(ShipRoster.SystemOf(u)) != w.fromSys) continue;
            resumeScratch.Add(u);
        }
        var toSys = Hyperlanes.SystemAtIndex(w.toSys);
        if (resumeScratch.Count == 0 || toSys == null) return;
        var group = new List<Unit>(resumeScratch);
        CelestialBody body = null;
        if (!w.isPoint && toSys.bodies != null)
            foreach (var b in toSys.AllBodies()) if (b != null && b.id == w.bodyId) { body = b; break; }
        if (body != null) um.IssueMoveVia(group, body, FtlMethod.Hyperlane);
        else um.IssueMovePointVia(group, w.point, w.dock, FtlMethod.Hyperlane);
        Push($"Route open: {group.Count} ship{(group.Count == 1 ? "" : "s")} set off for {toSys.name}",
            "The route is charted; the waiting ships are on their way by hyperlane.", NotifKind.Info);
    }

    static void ResolveUnits(UnitManager um, Wait w)
    {
        if (w.units.Count == w.unitIds.Count) return;
        w.units.Clear();
        var all = um.Units;
        for (int k = 0; k < w.unitIds.Count; k++)
            for (int i = 0; i < all.Count; i++)
                if (all[i] != null && all[i].id == w.unitIds[k]) { w.units.Add(all[i]); break; }
    }

    // ---- Rivals --------------------------------------------------------------------------------------

    static bool[] reach = new bool[0];

    static void TickRivals(float days)
    {
        var g = SystemContext.Galaxy;
        if (g == null || g.systems == null) return;
        int n = g.systems.Count;
        if (reach.Length < n) reach = new bool[n];
        foreach (var f in FactionManager.All)
        {
            if (f == null || f.relation == FactionRelation.Player || FactionAI.ProfileFor(f) == null) continue;
            if (!FtlRules.Owns(f, FtlMethod.Hyperlane)) continue;
            FactionResearchState st = null;
            foreach (var s in FactionResearch.All) if (s.factionId == f.id) { st = s; break; }
            if (st == null) continue;

            // Worlds and income, as FactionResearch counts them; the systems it owns are its reach.
            int worlds = 0; float income = 0f;
            for (int i = 0; i < n; i++)
            {
                reach[i] = false;
                var sys = g.systems[i];
                if (sys == null) continue;
                if (sys.owner == f) reach[i] = true;
                if (sys.bodies == null) continue;
                for (int k = 0; k < sys.bodies.Count; k++)
                {
                    var b = sys.bodies[k];
                    if (b == null || b.owner != f) continue;
                    reach[i] = true; worlds++; income += 1f + b.population / 50f;
                }
            }
            if (worlds == 0) continue;

            if (!rivalProjects.TryGetValue(f.id, out var rp)) { rp = new RivalProject(); rivalProjects[f.id] = rp; }
            if (rp.key < 0 || Hyperlanes.ChartedBy(f, rp.key)) { rp.key = PickRivalLane(f, n); rp.progress = 0f; rp.cost = rp.key >= 0 ? CostOf(Hyperlanes.IndexOfKey(rp.key)) : 0f; }
            if (rp.key < 0) continue;

            float draw = Mathf.Min(Share * income * days, Mathf.Max(0f, st.pools[(int)ResearchPool.Physics]));
            st.pools[(int)ResearchPool.Physics] -= draw;
            rp.progress += draw + FloorPerDay * days;
            if (rp.progress >= rp.cost)
            {
                Hyperlanes.ChartRival(f.id, rp.key);
                rp.key = -1; rp.progress = 0f; rp.cost = 0f;
            }
        }
    }

    /// The shortest lane the rival hasn't charted that leaves a system it owns or has reached by lane.
    static int PickRivalLane(Faction f, int n)
    {
        var set = Hyperlanes.RivalSet(f.id);
        int count = Hyperlanes.Count;
        if (set != null)
            for (int i = 0; i < count; i++)
            {
                var l = Hyperlanes.Get(i);
                if (set.Contains(Hyperlanes.Key(l.a, l.b)) && l.a < n && l.b < n) { reach[l.a] = true; reach[l.b] = true; }
            }
        int best = -1; float bestLen = float.MaxValue;
        for (int i = 0; i < count; i++)
        {
            var l = Hyperlanes.Get(i);
            if (l.a >= n || l.b >= n || (!reach[l.a] && !reach[l.b])) continue;
            int key = Hyperlanes.Key(l.a, l.b);
            if (set != null && set.Contains(key)) continue;
            if (l.length < bestLen) { bestLen = l.length; best = key; }
        }
        return best;
    }

    // ---- Save ----------------------------------------------------------------------------------------

    public static RouteResearchDTO Export()
    {
        var d = new RouteResearchDTO();
        foreach (var p in projects) d.projects.Add(new RouteProjectDTO { key = p.key, progress = p.progress, cost = p.cost });
        foreach (var w in waits)
        {
            var wd = new RouteWaitDTO { fromSys = w.fromSys, toSys = w.toSys, bodyId = w.bodyId, isPoint = w.isPoint, dock = w.dock, px = w.point.x, py = w.point.y, pz = w.point.z };
            wd.unitIds.AddRange(w.unitIds);
            wd.lanes.AddRange(w.lanes);
            d.waits.Add(wd);
        }
        foreach (var f in FactionManager.All)
        {
            if (f == null || f.relation == FactionRelation.Player) continue;
            var set = Hyperlanes.RivalSet(f.id);
            rivalProjects.TryGetValue(f.id, out var rp);
            if ((set == null || set.Count == 0) && (rp == null || rp.key < 0)) continue;
            var rd = new RivalRoutesDTO { factionId = f.id, projectKey = rp != null ? rp.key : -1, progress = rp != null ? rp.progress : 0f, cost = rp != null ? rp.cost : 0f };
            if (set != null) rd.lanes.AddRange(set);
            d.rivals.Add(rd);
        }
        return d;
    }

    /// After Hyperlanes.Import (CoreSystems.Apply). Null / empty (an older save): nothing under way.
    public static void Import(RouteResearchDTO d)
    {
        Reset();
        if (d == null) return;
        if (d.projects != null)
            foreach (var p in d.projects)
                if (p != null && p.key >= 0 && !Hyperlanes.ChartedKey(p.key) && Find(p.key) == null)
                    projects.Add(new Project { key = p.key, progress = Mathf.Max(0f, p.progress), cost = p.cost > 0f ? p.cost : CostBase });
        if (d.waits != null)
            foreach (var wd in d.waits)
            {
                if (wd == null || wd.unitIds == null || wd.lanes == null || wd.unitIds.Count == 0 || wd.lanes.Count == 0) continue;
                var w = new Wait { fromSys = wd.fromSys, toSys = wd.toSys, bodyId = wd.bodyId, isPoint = wd.isPoint, dock = wd.dock, point = new Vector3(wd.px, wd.py, wd.pz) };
                w.unitIds.AddRange(wd.unitIds);
                w.lanes.AddRange(wd.lanes);
                waits.Add(w);
            }
        if (d.rivals != null)
            foreach (var rd in d.rivals)
            {
                if (rd == null || rd.factionId < 0) continue;
                if (rd.lanes != null) foreach (int k in rd.lanes) Hyperlanes.ChartRival(rd.factionId, k);
                if (rd.projectKey >= 0) rivalProjects[rd.factionId] = new RivalProject { key = rd.projectKey, progress = rd.progress, cost = rd.cost };
            }
        Version++;
        Hyperlanes.NotifyChanged();
    }

    static void Push(string title, string text, NotifKind kind)
    {
        var nm = NotificationManager.Instance;
        if (nm != null) nm.Push(title, text, null, kind);
    }
}
