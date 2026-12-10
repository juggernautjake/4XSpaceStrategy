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
// DISCOVERY (route research, 2026-12-10 rev 2). Nothing is charted at the start — not even a Hyperlane
// start's home lanes. Without Hyperlane Navigation (PH_FTL_LANE) lanes are invisible and unusable. With it,
// every lane out of a system the player KNOWS (home, visited, or owned) shows as UNCHARTED (dashed, "?")
// and can't be travelled until it is charted, two ways:
//   RESEARCH  a route-research project (Systems/RouteResearch.cs) — ordered from a move order along an
//             uncharted lane, or by clicking the lane's "?". Paid with a share of research income.
//   SCAN      a ship with Survey Scopes (catalogue research ships count as one) inside a system: "Scan for
//             Hyperlanes" (UnitInfoPanel) takes laneScanDays / (1 + laneScanPerScope x (scopes - 1)) days
//             and charts every lane out of that system — finishing any route projects on those lanes.
//             Moving or leaving the system cancels it.
// (The old passive "lanes found over time" chance and the silent home-lane charting are gone.)
// RIVALS keep their own charted sets (rivalFound, per faction id) and research routes the same way, with
// their own research (RouteResearch.TickRivals).
// TRAVEL (FtlTravel): a Hyper Drive flies only lanes its OWNER has charted; Route() is a shortest-path
// search over them. Drawn by Visual/FtlVisuals.cs; "?" markers and the route panel: UI/HyperlaneRouteUI.cs.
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
    /// Rival factions' charted lanes, by Faction.id (RouteResearch charts them; saved there).
    static readonly Dictionary<int, HashSet<int>> rivalFound = new Dictionary<int, HashSet<int>>();
    /// Lane key -> lane index (rebuilt with the graph).
    static readonly Dictionary<int, int> byKey = new Dictionary<int, int>();

    /// How the player sees a lane (FtlVisuals, HyperlaneRouteUI).
    public enum LaneState { Hidden, Uncharted, Researching, Charted }

    /// Bumps whenever the graph is rebuilt or a lane is charted (the renderer rebuilds off it).
    public static int Version { get; private set; }
    /// Bumps only when the lane graph / curves are rebuilt (FtlVisuals rebuilds its meshes off it).
    public static int GraphVersion { get; private set; }

    public static int Key(int a, int b) => a < b ? a * 1000 + b : b * 1000 + a;

    public static void NotifyChanged() => Version++;

    public static void Reset()
    {
        found.Clear();
        rivalFound.Clear();
        scans.Clear();
        builtFor = null; builtCount = -1;
        lanes.Clear(); adj.Clear(); byKey.Clear(); ctrl.Clear();
        knownSig = -1;
        GraphVersion++;
        RouteResearch.Reset();
        Version++;
    }

    // ---- The graph ------------------------------------------------------------------------------

    static void Ensure()
    {
        var g = SystemContext.Galaxy;
        if (g == null || g.systems == null)
        {
            if (lanes.Count > 0 || builtFor != null) { lanes.Clear(); adj.Clear(); byKey.Clear(); ctrl.Clear(); builtFor = null; builtCount = -1; Version++; GraphVersion++; }
            return;
        }
        int n = g.systems.Count;
        if (ReferenceEquals(g, builtFor) && n == builtCount && g.visualSeed == builtSeed) return;
        Build(g);
        BuildGeometry(g);
        GraphVersion++;
        builtFor = g; builtCount = n; builtSeed = g.visualSeed;
        Version++;
    }

    static void Build(Galaxy g)
    {
        lanes.Clear(); adj.Clear(); byKey.Clear();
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
        byKey[Key(a, b)] = lanes.Count - 1;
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

    // ---- Geometry: anchors and curves (2026-12-10 look pass) --------------------------------------
    //
    // ANCHOR  each lane ends at its own anchor on a circle just OUTSIDE the system's outermost orbit ring
    //         (RingOuter x AnchorRingMult + AnchorPad, never past 97% of the detection radius, so a ship parked
    //         there is still inside the system). Its angle starts toward the other star; the lanes out of one
    //         system are then relaxed apart to at least MinSpreadDeg so no two anchors overlap.
    // CURVE   a cubic bezier leaving each anchor RADIALLY (so it never cuts back into its own rings), handles
    //         CurveHandle x the chord. Where it passes through a third system's ring disc (RingOuter x
    //         DiscMult + AnchorPad) the handles are pushed away from that disc, a few rounds. If that fails or
    //         the bend makes the lane over MaxDetour x the chord, the plain curve is kept and the drawing FADES
    //         it under the disc (DiscFade). Travel (FtlTravel.TravelPoint) flies the same curve; leg TIMES stay
    //         the straight anchor-to-anchor distance (no knock-on to ETAs or route costs).
    // Built once per graph build, from galaxyPosition (system pivots sit there). No allocation in queries.
    const float AnchorRingMult = 1.12f, AnchorPad = 6f, DiscMult = 1.1f, MinSpreadDeg = 24f, CurveHandle = 0.33f, MaxDetour = 1.4f;
    const int AvoidSamples = 20, AvoidRounds = 6;

    static float[] ringR = new float[0], anchorR = new float[0];
    static Vector3[] centre = new Vector3[0];
    static readonly List<Vector3> ctrl = new List<Vector3>();   // 4 per lane: P0 (at a), P1, P2, P3 (at b)
    static readonly List<float> angA = new List<float>(), angB = new List<float>();
    static readonly List<bool> fadeUnder = new List<bool>();
    static readonly List<int> spreadScratch = new List<int>();

    /// Radius of a system's outermost orbit ring (apoapsis; a moon adds its own orbit), 0 when it has no bodies.
    public static float RingOuter(StarSystemData s)
    {
        float far = 0f;
        if (s == null || s.bodies == null) return 0f;
        for (int i = 0; i < s.bodies.Count; i++)
        {
            var b = s.bodies[i];
            if (b == null) continue;
            float r = b.orbitRadius * (1f + Mathf.Clamp(b.eccentricity, 0f, 0.95f));
            if (b.parentBody != null) r = b.parentBody.orbitRadius * (1f + Mathf.Clamp(b.parentBody.eccentricity, 0f, 0.95f)) + b.orbitRadius;
            far = Mathf.Max(far, r);
        }
        return far;
    }

    /// The disc a lane should not cross for system index i (0 = none).
    public static float DiscRadius(int i) => i >= 0 && i < ringR.Length && ringR[i] > 0f ? ringR[i] * DiscMult + AnchorPad : 0f;

    static Vector3 Dir(float ang) => new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang));

    static void BuildGeometry(Galaxy g)
    {
        int n = g.systems.Count;
        ringR = new float[n]; anchorR = new float[n]; centre = new Vector3[n];
        for (int i = 0; i < n; i++)
        {
            var s = g.systems[i];
            if (s == null) continue;
            centre[i] = s.galaxyPosition;
            float outer = RingOuter(s), det = SystemPresence.DetectionRadius(s);
            ringR[i] = outer;
            anchorR[i] = outer > 0f ? Mathf.Min(outer * AnchorRingMult + AnchorPad, det * 0.97f) : det * 0.6f;
        }
        angA.Clear(); angB.Clear(); ctrl.Clear(); fadeUnder.Clear();
        for (int li = 0; li < lanes.Count; li++)
        {
            var l = lanes[li];
            Vector3 d = centre[l.b] - centre[l.a];
            float ang = Mathf.Atan2(d.z, d.x);
            angA.Add(ang); angB.Add(ang + Mathf.PI);
        }
        // Spread the anchors of each system apart.
        float minSep = MinSpreadDeg * Mathf.Deg2Rad;
        for (int i = 0; i < n; i++)
        {
            var list = adj[i];
            int m = list.Count;
            if (m < 2) continue;
            spreadScratch.Clear();
            spreadScratch.AddRange(list);
            // by angle (insertion sort: at most four)
            for (int x = 1; x < m; x++)
                for (int y = x; y > 0 && EndAngle(spreadScratch[y], i) < EndAngle(spreadScratch[y - 1], i); y--)
                { int t = spreadScratch[y]; spreadScratch[y] = spreadScratch[y - 1]; spreadScratch[y - 1] = t; }
            for (int pass = 0; pass < 12; pass++)
            {
                bool moved = false;
                for (int k = 0; k < m; k++)
                {
                    int la = spreadScratch[k], lb = spreadScratch[(k + 1) % m];
                    float a0 = EndAngle(la, i), a1 = EndAngle(lb, i);
                    float gap = Mathf.Repeat(a1 - a0, Mathf.PI * 2f);
                    if (gap >= minSep) continue;
                    float push = (minSep - gap) * 0.5f;
                    SetEndAngle(la, i, a0 - push);
                    SetEndAngle(lb, i, a1 + push);
                    moved = true;
                }
                if (!moved) break;
            }
        }
        for (int li = 0; li < lanes.Count; li++) BuildCurve(li);
    }

    static float EndAngle(int lane, int sys) => lanes[lane].a == sys ? angA[lane] : angB[lane];
    static void SetEndAngle(int lane, int sys, float v) { if (lanes[lane].a == sys) angA[lane] = v; else angB[lane] = v; }

    static void BuildCurve(int li)
    {
        var l = lanes[li];
        Vector3 da = Dir(angA[li]), db = Dir(angB[li]);
        Vector3 p0 = centre[l.a] + da * anchorR[l.a];
        Vector3 p3 = centre[l.b] + db * anchorR[l.b];
        float chord = Vector3.Distance(p0, p3);
        Vector3 p1 = p0 + da * chord * CurveHandle, p2 = p3 + db * chord * CurveHandle;
        Vector3 b1 = p1, b2 = p2;
        bool clear = true;
        for (int round = 0; round < AvoidRounds; round++)
        {
            clear = true;
            for (int j = 0; j < centre.Length; j++)
            {
                if (j == l.a || j == l.b) continue;
                float disc = DiscRadius(j);
                if (disc <= 0f) continue;
                // Cheap reject: the disc is nowhere near the control hull.
                float reach = chord + disc;
                if ((centre[j] - p0).sqrMagnitude > reach * reach && (centre[j] - p3).sqrMagnitude > reach * reach) continue;
                float best = float.MaxValue, bestT = 0.5f; Vector3 bestP = p0;
                for (int k = 1; k < AvoidSamples; k++)
                {
                    float t = k / (float)AvoidSamples;
                    Vector3 q = Bez(p0, p1, p2, p3, t);
                    float dd = Flat(q - centre[j]).magnitude;
                    if (dd < best) { best = dd; bestT = t; bestP = q; }
                }
                if (best >= disc) continue;
                clear = false;
                Vector3 away = Flat(bestP - centre[j]);
                if (away.sqrMagnitude < 1e-4f) { Vector3 c = Flat(p3 - p0); away = new Vector3(-c.z, 0f, c.x); }
                away.Normalize();
                float need = (disc - best + AnchorPad) * 1.6f;
                p1 += away * need * (1f - bestT) * 2f;
                p2 += away * need * bestT * 2f;
            }
            if (clear) break;
        }
        if (!clear || CurveLength(p0, p1, p2, p3) > MaxDetour * Mathf.Max(1f, chord))
        { p1 = b1; p2 = b2; fadeUnder.Add(true); }
        else fadeUnder.Add(false);
        ctrl.Add(p0); ctrl.Add(p1); ctrl.Add(p2); ctrl.Add(p3);
    }

    static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }

    static Vector3 Bez(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
    {
        float u = 1f - t;
        return u * u * u * p0 + 3f * u * u * t * p1 + 3f * u * t * t * p2 + t * t * t * p3;
    }

    static float CurveLength(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3)
    {
        float len = 0f; Vector3 prev = p0;
        for (int k = 1; k <= 24; k++) { Vector3 q = Bez(p0, p1, p2, p3, k / 24f); len += Vector3.Distance(prev, q); prev = q; }
        return len;
    }

    /// A point on lane i's drawn curve, t 0 at end a .. 1 at end b.
    public static Vector3 Curve(int lane, float t)
    {
        Ensure();
        if (lane < 0 || lane * 4 + 3 >= ctrl.Count) return Vector3.zero;
        int o = lane * 4;
        return Bez(ctrl[o], ctrl[o + 1], ctrl[o + 2], ctrl[o + 3], Mathf.Clamp01(t));
    }

    /// The same, flown from system index `fromSys` (either end).
    public static Vector3 LanePoint(int lane, int fromSys, float t)
        => lane >= 0 && lane < lanes.Count && lanes[lane].a == fromSys ? Curve(lane, t) : Curve(lane, 1f - t);

    /// Lane i's anchor at system index `sys` (one of its ends).
    public static Vector3 Anchor(int lane, int sys)
    {
        Ensure();
        if (lane < 0 || lane * 4 + 3 >= ctrl.Count) return Vector3.zero;
        return lanes[lane].a == sys ? ctrl[lane * 4] : ctrl[lane * 4 + 3];
    }

    /// The outward direction at lane i's anchor in system `sys` (the gate glyph faces it).
    public static Vector3 AnchorDir(int lane, int sys)
    {
        Ensure();
        if (lane < 0 || lane >= angA.Count) return Vector3.forward;
        return Dir(lanes[lane].a == sys ? angA[lane] : angB[lane]);
    }

    /// 1 where the lane is in the clear, down to 0.15 under a third system's ring disc (only for a lane that
    /// couldn't bend around it; the others never pass under one).
    public static float DiscFade(int lane, Vector3 p)
    {
        if (lane < 0 || lane >= fadeUnder.Count || !fadeUnder[lane]) return 1f;
        var l = lanes[lane];
        float f = 1f;
        for (int j = 0; j < centre.Length; j++)
        {
            if (j == l.a || j == l.b) continue;
            float disc = DiscRadius(j);
            if (disc <= 0f) continue;
            float d = Flat(p - centre[j]).magnitude;
            if (d < disc * 1.25f) f = Mathf.Min(f, Mathf.Lerp(0.15f, 1f, Mathf.InverseLerp(disc * 0.9f, disc * 1.25f, d)));
        }
        return f;
    }

    // ---- Queries ----------------------------------------------------------------------------------

    public static int Count { get { Ensure(); return lanes.Count; } }

    public static Lane Get(int i) { Ensure(); return lanes[i]; }

    public static bool Known(int i)
    {
        Ensure();
        return i >= 0 && i < lanes.Count && found.Contains(Key(lanes[i].a, lanes[i].b));
    }

    public static int KeyOf(int i) { Ensure(); return i >= 0 && i < lanes.Count ? Key(lanes[i].a, lanes[i].b) : -1; }

    /// The lane with this key, or -1.
    public static int IndexOfKey(int key) { Ensure(); return byKey.TryGetValue(key, out int i) ? i : -1; }

    /// The lane between two systems, or -1.
    public static int LaneBetween(int a, int b) => a < 0 || b < 0 || a == b ? -1 : IndexOfKey(Key(a, b));

    public static bool ChartedKey(int key) => found.Contains(key);

    /// Has this owner charted the lane (key)? Player: its own set. A rival: its own set. No owner: every lane.
    public static bool ChartedBy(Faction f, int key)
    {
        if (f == null) return true;
        if (f == FactionManager.Player) return found.Contains(key);
        return rivalFound.TryGetValue(f.id, out var set) && set.Contains(key);
    }

    /// "Sol – Vega" (allocates: menus, tooltips, notifications).
    public static string LaneName(int i)
    {
        if (i < 0 || i >= Count) return "?";
        var l = lanes[i];
        var sa = SystemAtIndex(l.a); var sb = SystemAtIndex(l.b);
        return (sa != null ? sa.name : "?") + " – " + (sb != null ? sb.name : "?");
    }

    /// A system the player knows: home, visited, or holding a world of theirs.
    public static bool SystemKnown(StarSystemData s)
        => s != null && (s.isHome || s.visited || OwnedByPlayer(s));

    /// How the player sees lane i: Hidden without Hyperlane Navigation (or when either end is a hidden system,
    /// or neither end is known), else Charted / Researching (a route project, RouteResearch) / Uncharted.
    public static LaneState PlayerState(int i)
    {
        Ensure();
        if (i < 0 || i >= lanes.Count || !FtlRules.PlayerOwns(FtlMethod.Hyperlane)) return LaneState.Hidden;
        var l = lanes[i];
        var sa = SystemAtIndex(l.a); var sb = SystemAtIndex(l.b);
        if (sa == null || sb == null || sa.hideReason != HideReason.None || sb.hideReason != HideReason.None) return LaneState.Hidden;
        int key = Key(l.a, l.b);
        if (found.Contains(key)) return LaneState.Charted;
        if (RouteResearch.IsQueued(key)) return LaneState.Researching;
        return SystemKnown(sa) || SystemKnown(sb) ? LaneState.Uncharted : LaneState.Hidden;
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

    /// Where a lane from `s` toward `toward` meets s: the lane's ANCHOR just outside s's outermost orbit ring
    /// (Anchor; the lanes out of one system spread apart). Two systems with no lane between them: on the line
    /// between the stars, laneGateFrac of the way out to s's detection edge (the old rule).
    public static Vector3 Gate(StarSystemData s, StarSystemData toward)
    {
        int si = IndexOf(s), lane = LaneBetween(si, IndexOf(toward));
        if (lane >= 0) return Anchor(lane, si);
        Vector3 c = Centre(s);
        Vector3 dir = Centre(toward) - c; dir.y = 0f;
        if (dir.sqrMagnitude < 1e-6f) dir = Vector3.forward;
        float frac = Mathf.Clamp(DesignBalance.Current.laneGateFrac, 0.1f, 1f);
        return c + dir.normalized * (SystemPresence.DetectionRadius(s) * frac);
    }

    /// Where a lane leaves `s` (drawing): its anchor, or with no lane the detection circle toward `toward`.
    public static Vector3 Edge(StarSystemData s, StarSystemData toward)
    {
        int si = IndexOf(s), lane = LaneBetween(si, IndexOf(toward));
        if (lane >= 0) return Anchor(lane, si);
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
        => RouteOver(a, b, all ? null : found, route);

    /// The same over the lanes `owner` has charted (FtlTravel): the player's, a rival's own; no owner = every lane.
    public static bool Route(int a, int b, Faction owner, List<int> route)
    {
        if (owner == null) return RouteOver(a, b, null, route);
        if (owner == FactionManager.Player) return RouteOver(a, b, found, route);
        if (!rivalFound.TryGetValue(owner.id, out var set)) { if (route != null) route.Clear(); return false; }
        return RouteOver(a, b, set, route);
    }

    /// Dijkstra over the lanes in `allowed` (null = every lane).
    static bool RouteOver(int a, int b, HashSet<int> allowed, List<int> route)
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
                if (allowed != null && !allowed.Contains(Key(l.a, l.b))) continue;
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
        RouteResearch.OnCharted(Key(l.a, l.b), false);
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
            RouteResearch.OnCharted(Key(l.a, l.b), true);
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

    /// A rival faction charts a lane (RouteResearch.TickRivals, or a save).
    public static void ChartRival(int factionId, int key)
    {
        if (!rivalFound.TryGetValue(factionId, out var set)) { set = new HashSet<int>(); rivalFound[factionId] = set; }
        set.Add(key);
    }

    /// A rival's charted lanes (null when none). Read-only use.
    public static HashSet<int> RivalSet(int factionId) => rivalFound.TryGetValue(factionId, out var set) ? set : null;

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
        RouteResearch.Tick(dtDays);
        CheckKnown();
    }

    // The set of systems the player knows (visited / owned) changes without a lane being charted; the lane
    // drawing keys off Version, so bump it when the count of known systems (or the tech) changes. Once a
    // second of real time; no allocation.
    static int knownSig = -1;
    static float knownAt;

    static void CheckKnown()
    {
        if (Time.unscaledTime < knownAt) return;
        knownAt = Time.unscaledTime + 1f;
        var g = SystemContext.Galaxy;
        if (g == null || g.systems == null) return;
        int sig = FtlRules.PlayerOwns(FtlMethod.Hyperlane) ? 1 : 0;
        for (int i = 0; i < g.systems.Count; i++) if (SystemKnown(g.systems[i])) sig += 2 + i;
        if (sig != knownSig) { knownSig = sig; Version++; }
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
    /// lanes are charted, and the graph is built from its galaxy on first use. An older save that charted
    /// lanes keeps them. Route projects and rivals' lanes come after this (RouteResearch.Import).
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
