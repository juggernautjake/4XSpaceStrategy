using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// HYPERLANES (2026-12-10) — the fixed routes between nearby stars, and the fog of war over them
//
// THE GRAPH is derived, never stored: Build() makes it from the galaxy's seed (Galaxy.visualSeed, saved as
// SaveGame.galaxySeed) and the systems' positions, so a save reloads the same lanes and an older save
// simply gets them on load. It is a Euclidean minimum spanning tree (every star connected, no crossings)
// plus extra lanes to each star's nearest neighbours — at least 2 per star where a non-crossing one
// exists, at most 4, never longer than 2.2x the star's nearest neighbour, never crossing another lane.
// Lanes are identified by Key(a, b) over system indices (galaxy.systems order, which saves preserve).
//
// DISCOVERY (the player's, saved in CoreSystemsDTO.lanesFound). Lanes are invisible until charted, and
// nothing is charted without Hyperlane Navigation (PH_FTL_LANE):
//   SCAN    a ship with Survey Scopes (catalogue research ships count as one) inside a system: "Scan for
//           Hyperlanes" (UnitInfoPanel) takes laneScanDays / (1 + laneScanPerScope x (scopes - 1)) days
//           and charts every lane out of that system. Moving or leaving the system cancels it.
//   PASSIVE each day, every uncharted lane touching a system you own (laneOwnedChancePerDay) or have
//           visited (laneVisitedChancePerDay) may be charted.
// TRAVEL (FtlTravel): a Hyper Drive flies only charted lanes; Route() is a shortest-path search over them.
// Rivals don't fly between systems (RivalFleets garrisons), so their routes would use every lane.
// Drawn by Visual/FtlVisuals.cs.
// ============================================================================================

[System.Serializable]
public class LaneScanDTO
{
    public int unitId, sys;
    public float elapsed, total;
}

public static class Hyperlanes
{
    public struct Lane { public int a, b; public float length; }

    const int MaxDegree = 4, MinDegree = 2;

    static Galaxy builtFor;
    static int builtCount = -1, builtSeed;
    static readonly List<Lane> lanes = new List<Lane>();
    static readonly List<List<int>> adj = new List<List<int>>();
    static readonly HashSet<int> found = new HashSet<int>();
    /// Set by Reset / Import: on the first frame with a galaxy, chart the home system's lanes (ChartHomeIfBlind).
    static bool homePending;

    /// Bumps whenever the graph is rebuilt or a lane is charted (the renderer rebuilds off it).
    public static int Version { get; private set; }

    public static int Key(int a, int b) => a < b ? a * 1000 + b : b * 1000 + a;

    public static void NotifyChanged() => Version++;

    public static void Reset()
    {
        found.Clear();
        scans.Clear();
        builtFor = null; builtCount = -1;
        lanes.Clear(); adj.Clear();
        homePending = true;
        Version++;
    }

    /// A Hyperlane start isn't blind: at a new game, or on loading a save with nothing charted, an empire with
    /// Hyperlane Navigation knows the lanes out of its HOME system (silently). CoreSystemsTicker calls this every
    /// frame once generation is done; it acts once per Reset / Import, when the galaxy (and research) exist.
    public static void ChartHomeIfBlind()
    {
        if (!homePending) return;
        var g = SystemContext.Galaxy;
        if (g == null || g.systems == null || g.systems.Count == 0) return;
        homePending = false;
        if (found.Count > 0 || !FtlRules.PlayerOwns(FtlMethod.Hyperlane)) return;
        RevealSystem(IndexOf(g.Home), false);
    }

    // ---- The graph ------------------------------------------------------------------------------

    static void Ensure()
    {
        var g = SystemContext.Galaxy;
        if (g == null || g.systems == null)
        {
            if (lanes.Count > 0 || builtFor != null) { lanes.Clear(); adj.Clear(); builtFor = null; builtCount = -1; Version++; }
            return;
        }
        int n = g.systems.Count;
        if (ReferenceEquals(g, builtFor) && n == builtCount && g.visualSeed == builtSeed) return;
        Build(g);
        builtFor = g; builtCount = n; builtSeed = g.visualSeed;
        Version++;
    }

    static void Build(Galaxy g)
    {
        lanes.Clear(); adj.Clear();
        int n = g.systems.Count;
        for (int i = 0; i < n; i++) adj.Add(new List<int>());
        if (n < 2) return;
        var pos = new Vector2[n];
        for (int i = 0; i < n; i++)
        {
            var s = g.systems[i];
            pos[i] = s != null ? new Vector2(s.galaxyPosition.x, s.galaxyPosition.z) : Vector2.zero;
        }
        var rng = new System.Random(unchecked(g.visualSeed * 7919 + n * 104729 + 17));

        // 1. Minimum spanning tree (Prim): every star reachable, and Euclidean MST edges never cross.
        var inTree = new bool[n];
        var best = new float[n];
        var link = new int[n];
        for (int i = 0; i < n; i++) { best[i] = float.MaxValue; link[i] = -1; }
        best[0] = 0f;
        for (int k = 0; k < n; k++)
        {
            int pick = -1; float bd = float.MaxValue;
            for (int i = 0; i < n; i++) if (!inTree[i] && best[i] < bd) { bd = best[i]; pick = i; }
            if (pick < 0) break;
            inTree[pick] = true;
            if (link[pick] >= 0) AddLane(g, link[pick], pick);
            for (int i = 0; i < n; i++)
            {
                if (inTree[i]) continue;
                float dd = Vector2.Distance(pos[pick], pos[i]);
                if (dd < best[i]) { best[i] = dd; link[i] = pick; }
            }
        }

        // 2. Extra lanes to each star's nearest neighbours (2-4 per star, none crossing).
        var near = new List<int>(n);
        for (int i = 0; i < n; i++)
        {
            near.Clear();
            for (int jj = 0; jj < n; jj++) if (jj != i) near.Add(jj);
            int ci = i;
            near.Sort((x, y) => Vector2.Distance(pos[ci], pos[x]).CompareTo(Vector2.Distance(pos[ci], pos[y])));
            float nearest = near.Count > 0 ? Vector2.Distance(pos[i], pos[near[0]]) : 0f;
            int tries = Mathf.Min(4, near.Count);
            for (int r = 0; r < tries; r++)
            {
                int j = near[r];
                if (Linked(i, j) || adj[i].Count >= MaxDegree || adj[j].Count >= MaxDegree) continue;
                if (Vector2.Distance(pos[i], pos[j]) > nearest * 2.2f) continue;
                if (Crosses(i, j, pos)) continue;
                bool must = adj[i].Count < MinDegree;
                if (must || rng.NextDouble() < 0.5) AddLane(g, i, j);
            }
        }
    }

    static void AddLane(Galaxy g, int a, int b)
    {
        var sa = g.systems[a]; var sb = g.systems[b];
        float len = sa != null && sb != null ? Vector3.Distance(sa.galaxyPosition, sb.galaxyPosition) : 0f;
        lanes.Add(new Lane { a = Mathf.Min(a, b), b = Mathf.Max(a, b), length = len });
        adj[a].Add(lanes.Count - 1);
        adj[b].Add(lanes.Count - 1);
    }

    static bool Linked(int a, int b)
    {
        foreach (int li in adj[a]) { var l = lanes[li]; if ((l.a == a && l.b == b) || (l.a == b && l.b == a)) return true; }
        return false;
    }

    static bool Crosses(int a, int b, Vector2[] pos)
    {
        for (int i = 0; i < lanes.Count; i++)
        {
            var l = lanes[i];
            if (l.a == a || l.a == b || l.b == a || l.b == b) continue;
            if (SegmentsCross(pos[a], pos[b], pos[l.a], pos[l.b])) return true;
        }
        return false;
    }

    static float Orient(Vector2 p, Vector2 q, Vector2 r) => (q.x - p.x) * (r.y - p.y) - (q.y - p.y) * (r.x - p.x);

    static bool SegmentsCross(Vector2 p1, Vector2 p2, Vector2 q1, Vector2 q2)
    {
        float d1 = Orient(q1, q2, p1), d2 = Orient(q1, q2, p2), d3 = Orient(p1, p2, q1), d4 = Orient(p1, p2, q2);
        return ((d1 > 0f && d2 < 0f) || (d1 < 0f && d2 > 0f)) && ((d3 > 0f && d4 < 0f) || (d3 < 0f && d4 > 0f));
    }

    // ---- Queries ----------------------------------------------------------------------------------

    public static int Count { get { Ensure(); return lanes.Count; } }

    public static Lane Get(int i) { Ensure(); return lanes[i]; }

    public static bool Known(int i)
    {
        Ensure();
        return i >= 0 && i < lanes.Count && found.Contains(Key(lanes[i].a, lanes[i].b));
    }

    public static int IndexOf(StarSystemData s)
    {
        var g = SystemContext.Galaxy;
        return g != null && g.systems != null && s != null ? g.systems.IndexOf(s) : -1;
    }

    public static StarSystemData SystemAtIndex(int i)
    {
        var g = SystemContext.Galaxy;
        return g != null && g.systems != null && i >= 0 && i < g.systems.Count ? g.systems[i] : null;
    }

    public static Vector3 Centre(StarSystemData s)
        => s == null ? Vector3.zero : (s.pivot != null ? s.pivot.position : s.galaxyPosition);

    /// Where a lane from `s` toward `toward` meets s: on the line between the stars, laneGateFrac of the way
    /// out to s's detection edge.
    public static Vector3 Gate(StarSystemData s, StarSystemData toward)
    {
        Vector3 c = Centre(s);
        Vector3 dir = Centre(toward) - c; dir.y = 0f;
        if (dir.sqrMagnitude < 1e-6f) dir = Vector3.forward;
        float frac = Mathf.Clamp(DesignBalance.Current.laneGateFrac, 0.1f, 1f);
        return c + dir.normalized * (SystemPresence.DetectionRadius(s) * frac);
    }

    /// Where a lane leaves the edge of `s` (drawing): the detection circle, toward `toward`.
    public static Vector3 Edge(StarSystemData s, StarSystemData toward)
    {
        Vector3 c = Centre(s);
        Vector3 dir = Centre(toward) - c; dir.y = 0f;
        if (dir.sqrMagnitude < 1e-6f) dir = Vector3.forward;
        return c + dir.normalized * SystemPresence.DetectionRadius(s);
    }

    /// Lanes out of system `sys`, and how many of them the player has charted.
    public static int LanesOf(int sys, out int known)
    {
        Ensure();
        known = 0;
        if (sys < 0 || sys >= adj.Count) return 0;
        foreach (int li in adj[sys]) if (found.Contains(Key(lanes[li].a, lanes[li].b))) known++;
        return adj[sys].Count;
    }

    // ---- Routes (Dijkstra over charted lanes; no allocation once warm) ------------------------------

    static float[] dist = new float[0];
    static int[] prev = new int[0];
    static bool[] done = new bool[0];

    /// The shortest route from system `a` to `b` over lanes the player has charted (or every lane, `all`):
    /// the systems after `a`, ending with `b`, into `route` (cleared). False when there is none.
    public static bool Route(int a, int b, bool all, List<int> route)
    {
        if (route != null) route.Clear();
        Ensure();
        int n = adj.Count;
        if (route == null || a < 0 || b < 0 || a >= n || b >= n || a == b) return false;
        if (dist.Length < n) { dist = new float[n]; prev = new int[n]; done = new bool[n]; }
        for (int i = 0; i < n; i++) { dist[i] = float.MaxValue; prev[i] = -1; done[i] = false; }
        dist[a] = 0f;
        for (int k = 0; k < n; k++)
        {
            int cur = -1; float cd = float.MaxValue;
            for (int i = 0; i < n; i++) if (!done[i] && dist[i] < cd) { cd = dist[i]; cur = i; }
            if (cur < 0 || cur == b) break;
            done[cur] = true;
            var list = adj[cur];
            for (int e = 0; e < list.Count; e++)
            {
                var l = lanes[list[e]];
                if (!all && !found.Contains(Key(l.a, l.b))) continue;
                int other = l.a == cur ? l.b : l.a;
                float nd = cd + l.length;
                if (nd < dist[other]) { dist[other] = nd; prev[other] = cur; }
            }
        }
        if (dist[b] >= float.MaxValue) return false;
        for (int at = b; at != a && at >= 0; at = prev[at]) route.Add(at);
        route.Reverse();
        return route.Count > 0;
    }

    // ---- Discovery ----------------------------------------------------------------------------------

    public static bool Discover(int lane, bool notify)
    {
        Ensure();
        if (lane < 0 || lane >= lanes.Count) return false;
        var l = lanes[lane];
        if (!found.Add(Key(l.a, l.b))) return false;
        Version++;
        if (notify)
        {
            var sa = SystemAtIndex(l.a); var sb = SystemAtIndex(l.b);
            var nm = NotificationManager.Instance;
            if (nm != null && sa != null && sb != null)
                nm.Push("Hyperlane charted", $"{sa.name} - {sb.name}: ships with a Hyper Drive can now travel it.", null, NotifKind.Discovery);
        }
        return true;
    }

    /// Chart every lane out of a system. Returns how many were new; tells the player.
    public static int RevealSystem(int sys, bool notify)
    {
        Ensure();
        if (sys < 0 || sys >= adj.Count) return 0;
        int added = 0;
        var names = new List<string>();
        foreach (int li in adj[sys])
        {
            var l = lanes[li];
            if (!found.Add(Key(l.a, l.b))) continue;
            added++;
            var other = SystemAtIndex(l.a == sys ? l.b : l.a);
            if (other != null) names.Add(other.name);
        }
        if (added > 0) Version++;
        var s = SystemAtIndex(sys);
        var nm = NotificationManager.Instance;
        if (notify && nm != null && s != null)
            nm.Push($"Hyperlanes charted — {s.name}",
                added > 0 ? $"{added} lane{(added == 1 ? "" : "s")} out of {s.name}: to {string.Join(", ", names)}."
                          : $"No new lanes: every hyperlane out of {s.name} was already charted.",
                null, NotifKind.Discovery);
        return added;
    }

    // ---- Scanning ------------------------------------------------------------------------------------

    class Scan { public Unit unit; public int unitId, sys; public float elapsed, total; }
    static readonly List<Scan> scans = new List<Scan>();

    /// Survey Scopes on the ship (design parts with id science_lab); a catalogue research ship counts one.
    public static int ScopeCount(Unit u)
    {
        if (u == null || u.Info == null) return 0;
        var d = u.FromDesign ? u.BuiltDesign : null;
        if (d == null) return u.Info.canResearch ? 1 : 0;
        int n = 0;
        for (int i = 0; i < d.parts.Count; i++) if (d.parts[i] != null && d.parts[i].id == "science_lab") n++;
        return n;
    }

    public static float ScanDays(Unit u)
    {
        var b = DesignBalance.Current;
        int n = Mathf.Max(1, ScopeCount(u));
        return Mathf.Max(1f, b.laneScanDays / (1f + Mathf.Max(0f, b.laneScanPerScope) * (n - 1)));
    }

    static Scan ScanOf(Unit u)
    {
        if (u == null) return null;
        for (int i = 0; i < scans.Count; i++)
            if (scans[i].unit == u || (scans[i].unit == null && scans[i].unitId == u.id)) return scans[i];
        return null;
    }

    public static bool IsScanning(Unit u, out float progress, out float daysLeft)
    {
        var s = ScanOf(u);
        progress = 0f; daysLeft = 0f;
        if (s == null) return false;
        progress = s.total > 0f ? Mathf.Clamp01(s.elapsed / s.total) : 1f;
        daysLeft = Mathf.Max(0f, s.total - s.elapsed);
        return true;
    }

    /// Could this ship start a lane scan where it is? `explain` false builds no string.
    public static bool CanScan(Unit u, bool explain, out string why)
    {
        why = null;
        if (u == null || u.owner != FactionManager.Player) { if (explain) why = "not your ship"; return false; }
        if (!FtlRules.PlayerOwns(FtlMethod.Hyperlane)) { if (explain) why = "research " + FtlRules.TechName(FtlMethod.Hyperlane) + " to chart hyperlanes"; return false; }
        if (ScopeCount(u) <= 0) { if (explain) why = "needs Survey Scopes (fit them in the Ship Designer)"; return false; }
        if (u.status == UnitStatus.Traveling) { if (explain) why = "can't scan while moving"; return false; }
        var sys = ShipRoster.SystemOf(u);
        if (sys == null) { if (explain) why = "must be inside a star system"; return false; }
        int total = LanesOf(IndexOf(sys), out int known);
        if (total > 0 && known >= total) { if (explain) why = $"every hyperlane out of {sys.name} is charted"; return false; }
        return true;
    }

    public static void StartScan(Unit u)
    {
        if (!CanScan(u, false, out _) || ScanOf(u) != null) return;
        var sys = ShipRoster.SystemOf(u);
        scans.Add(new Scan { unit = u, unitId = u.id, sys = IndexOf(sys), total = ScanDays(u) });
        var nm = NotificationManager.Instance;
        if (nm != null && sys != null)
            nm.Push($"{u.name} is scanning for hyperlanes",
                $"Charting the lanes out of {sys.name}: about {GameCalendar.Duration(ScanDays(u))}. Moving the ship cancels the scan.", null, NotifKind.Info);
    }

    public static void CancelScan(Unit u)
    {
        var s = ScanOf(u);
        if (s != null) scans.Remove(s);
    }

    static Unit Resolve(Scan s)
    {
        if (s.unit != null) return s.unit;
        var um = UnitManager.Instance;
        if (um == null) return null;
        foreach (var u in um.Units) if (u != null && u.id == s.unitId) { s.unit = u; return u; }
        return null;
    }

    // ---- Daily ----------------------------------------------------------------------------------------

    static float[] presence = new float[0];

    /// CoreSystemsTicker, every frame with the game days that passed.
    public static void Tick(float dtDays)
    {
        if (dtDays <= 0f || SystemContext.Galaxy == null) return;
        Ensure();
        for (int i = scans.Count - 1; i >= 0; i--)
        {
            var s = scans[i];
            var u = Resolve(s);
            if (u == null || u.IsDestroyed || u.status == UnitStatus.Traveling || IndexOf(ShipRoster.SystemOf(u)) != s.sys)
            {
                scans.RemoveAt(i);
                var nmc = NotificationManager.Instance;
                if (u != null && !u.IsDestroyed && nmc != null) nmc.Push($"{u.name}: hyperlane scan cancelled", "The ship moved before the scan was finished.", null, NotifKind.Info);
                continue;
            }
            s.elapsed += dtDays;
            if (s.elapsed >= s.total)
            {
                scans.RemoveAt(i);
                RevealSystem(s.sys, true);
            }
        }
        Passive(dtDays);
    }

    static void Passive(float dtDays)
    {
        if (lanes.Count == 0 || !FtlRules.PlayerOwns(FtlMethod.Hyperlane)) return;
        var g = SystemContext.Galaxy;
        int n = g.systems.Count;
        if (presence.Length < n) presence = new float[n];
        var b = DesignBalance.Current;
        for (int i = 0; i < n; i++)
        {
            var s = g.systems[i];
            presence[i] = s == null ? 0f : OwnedByPlayer(s) ? b.laneOwnedChancePerDay : s.visited ? b.laneVisitedChancePerDay : 0f;
        }
        for (int i = 0; i < lanes.Count; i++)
        {
            var l = lanes[i];
            if (l.a >= n || l.b >= n) continue;
            float c = Mathf.Max(presence[l.a], presence[l.b]);
            if (c <= 0f || found.Contains(Key(l.a, l.b))) continue;
            if (Random.value < c * dtDays) Discover(i, true);
        }
    }

    static bool OwnedByPlayer(StarSystemData s)
    {
        if (s.owner == FactionManager.Player) return true;
        if (s.bodies == null) return false;
        for (int i = 0; i < s.bodies.Count; i++) if (s.bodies[i] != null && s.bodies[i].owner == FactionManager.Player) return true;
        return false;
    }

    // ---- Save ---------------------------------------------------------------------------------------

    public static List<int> ExportFound() => new List<int>(found);

    public static List<LaneScanDTO> ExportScans()
    {
        var l = new List<LaneScanDTO>();
        foreach (var s in scans) l.Add(new LaneScanDTO { unitId = s.unit != null ? s.unit.id : s.unitId, sys = s.sys, elapsed = s.elapsed, total = s.total });
        return l;
    }

    /// After the galaxy and the units are restored (CoreSystems.Apply). An older save has neither list: no
    /// lanes are charted, and the graph is built from its galaxy on first use.
    public static void Import(List<int> keys, List<LaneScanDTO> scanList)
    {
        Reset();
        if (keys != null) foreach (int k in keys) found.Add(k);
        if (scanList != null)
            foreach (var d in scanList)
                if (d != null && d.total > 0f) scans.Add(new Scan { unitId = d.unitId, sys = d.sys, elapsed = d.elapsed, total = d.total });
        Version++;
    }
}
