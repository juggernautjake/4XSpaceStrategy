using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// FREIGHT BETWEEN CITIES (2026-12-14, outline §3 / §10; plan: dev-requests/planning/2026-12-14-transport-plan.md)
//
// "If a city is trying to build something and doesn't have the resources, but other cities around it do
// have the combined resources to do that thing, then those resources will be transported in some manner
// to that location on the planet."
//
// A surface build job pays with a LOCATED spend (PlayerEconomy.SpendAt at the site): its own city first,
// then the world's other cities nearest-first, then other worlds (CityStock.DrawOrder). Dispatch turns
// that receipt into freight:
//   - what came out of the SITE'S OWN city is on hand (MaterialDelivery's short local haul still applies);
//   - what came out of ANOTHER CITY ON THIS WORLD leaves now as a SHIPMENT, one per source city, and
//     physically travels to the site;
//   - what came from OTHER WORLDS is an import (job.importShare; MaterialDelivery adds importDays x share,
//     as before — interplanetary freight stays abstract for now).
// The job's materials are not delivered (deliveryLeft stays above zero) until every one of its shipments
// has arrived, so the build starts only when the goods are there.
//
// ROUTES. Worked out once, at departure: cheapest-time path over the world grid (8 neighbours, the map's x
// wraps), per tile at DesignBalance.freightRoadSpeed x
//     freightOffRoadMult (0.5)   rough terrain — anything that is not road, water included (barges)
//     1.0                        road      (an orthogonal step between two road tiles)
//     freightInterstateMult (1.5) interstate (an orthogonal step between two interstate tiles)
// times the freight techs (SpeedMult). Plus LOADING: cargo / (freightLoadRate x CapacityMult) days. A road
// cut after departure does not reroute a truck already out; the next shipment sees the new roads. Cities
// joined only overland still ship, slowly.
//
// CANCELLING a job: its trucks already out keep driving and unload into the site's city when they arrive;
// the refund is what was paid MINUS that cargo, so nothing is created or lost (RefundJob). A shipment whose
// job is gone for any reason (cancelled, failed, a loaded save) unloads into its destination city.
//
// Shipments on a world the player no longer owns are dropped into the empire reserve (CityStock).
// Saved and loaded with the game (Export / Import; the route is re-derived on load).
// ============================================================================================
public static class CityFreight
{
    public class Shipment
    {
        public CelestialBody body;
        public Vector2Int fromCity;          // the source city's origin cell (its CityStock ledger)
        public Vector2Int to;                // where it is going (a site cell, or a city's)
        public Vector2Int toCity;            // the city it unloads into if its job is gone
        public string fromName, toName;
        public readonly float[] cargo = new float[CityStock.Kinds];
        public SurfaceBuildJob job;          // null = deliver into toCity
        public bool surplus;                 // a city's overflow trucked to one with room (unloads capped)
        public float elapsed, duration, loadDays;
        public float roadShare;              // fraction of the route's TILES on road / interstate
        public List<Vector2> path = new List<Vector2>();   // tile centres, x unwrapped (continuous)
        public List<float> at = new List<float>();         // travel days to reach path[i]
        // CUBE-SPHERE only (2026-12-18): path is atlas cell centres (no unwrapping; a step across a face
        // seam jumps in the atlas), segLen[i] the true length of the step into path[i] (segLen[0] = 0).
        public List<float> segLen = new List<float>();

        public float DaysLeft => Mathf.Max(0f, duration - elapsed);
        public float Progress => duration > 0f ? Mathf.Clamp01(elapsed / duration) : 1f;
        public bool Loading => elapsed < loadDays;
        public float CargoSum { get { float s = 0f; foreach (var c in cargo) s += c; return s; } }

        /// Where the vehicle is now (grid units, x unwrapped) and which way it faces (radians, atan2(dx, dy)).
        public Vector2 Position(out float heading)
        {
            heading = 0f;
            if (path.Count == 0) return new Vector2(to.x + 0.5f, to.y + 0.5f);
            if (path.Count == 1) return path[0];
            float t = Mathf.Max(0f, elapsed - loadDays);
            int i = 0;
            while (i < at.Count - 2 && at[i + 1] < t) i++;
            float a = at[i], bb = at[i + 1];
            float k = bb > a ? Mathf.Clamp01((t - a) / (bb - a)) : 1f;
            var d = path[i + 1] - path[i];
            var surf = body?.surface;
            if (surf != null && SphereGrid.IsCube(surf) && !SameFace(surf, path[i], path[i + 1]))
            {
                // A step across a cube face seam: travel along the ball, not across the atlas. The heading
                // keeps the previous step's (each face has its own frame).
                if (i > 0 && SameFace(surf, path[i - 1], path[i])) { var pd = path[i] - path[i - 1]; if (pd.sqrMagnitude > 1e-6f) heading = Mathf.Atan2(pd.x, pd.y); }
                var da = SurfGrid.PointDir(surf, path[i].x, path[i].y);
                var db = SurfGrid.PointDir(surf, path[i + 1].x, path[i + 1].y);
                return SphereGrid.GridPos(surf.width, surf.height, Vector3.Slerp(da, db, k));
            }
            if (d.sqrMagnitude > 1e-6f) heading = Mathf.Atan2(d.x, d.y);
            return Vector2.Lerp(path[i], path[i + 1], k);
        }

        /// Are two grid points (cell centres) on one cube face, where the atlas is continuous?
        internal static bool SameFace(PlanetSurface s, Vector2 a, Vector2 c)
            => SphereGrid.FaceOf(s.width, Mathf.Clamp((int)a.x, 0, s.width - 1), Mathf.Clamp((int)a.y, 0, s.height - 1), out _, out _)
            == SphereGrid.FaceOf(s.width, Mathf.Clamp((int)c.x, 0, s.width - 1), Mathf.Clamp((int)c.y, 0, s.height - 1), out _, out _);

        /// How far along its route the vehicle is, by DISTANCE (0..1) — for the traffic layer's route dots.
        public float DistanceFraction()
        {
            if (path.Count < 2 || at.Count < 2) return 1f;
            float t = Mathf.Max(0f, elapsed - loadDays);
            float total = 0f, done = 0f;
            for (int i = 1; i < path.Count && i < at.Count; i++)
            {
                float seg = i < segLen.Count ? segLen[i] : (path[i] - path[i - 1]).magnitude;
                float a = at[i - 1], bb = at[i];
                if (t >= bb) done += seg;
                else if (t > a && bb > a) done += seg * (t - a) / (bb - a);
                total += seg;
            }
            return total > 0f ? Mathf.Clamp01(done / total) : 1f;
        }

        public string CargoWords()
        {
            var sb = new System.Text.StringBuilder();
            for (int k = 0; k < cargo.Length; k++)
            {
                if (cargo[k] < 0.5f) continue;
                if (sb.Length > 0) sb.Append(", ");
                sb.Append(Mathf.RoundToInt(cargo[k])).Append(' ').Append(((ResourceType)k).ToString().ToLowerInvariant());
            }
            return sb.Length > 0 ? sb.ToString() : "empty";
        }
    }

    static readonly List<Shipment> all = new List<Shipment>();
    public static IReadOnlyList<Shipment> All => all;
    public static event System.Action OnChanged;

    public static void Clear() { all.Clear(); OnChanged?.Invoke(); }

    public static List<Shipment> On(CelestialBody b)
    {
        var list = new List<Shipment>();
        foreach (var s in all) if (s.body == b) list.Add(s);
        return list;
    }

    // ---- techs (P4) -----------------------------------------------------------------------------------
    public static float SpeedMult => TechEffects.FreightSpeedMult;
    public static float CapacityMult => TechEffects.FreightCapacityMult;

    // ---- roads ------------------------------------------------------------------------------------------

    /// Road-like tiles: a Road or an Interstate (2026-12-14).
    public static bool IsRoad(SurfaceBuildingType t) => t == SurfaceBuildingType.Road || IsInterstate(t);
    public static bool IsInterstate(SurfaceBuildingType t) => t == SurfaceBuildingType.Interstate;

    static void RoadSets(CelestialBody b, HashSet<Vector2Int> road, HashSet<Vector2Int> fast)
    {
        foreach (var p in SurfaceBuildManager.On(b))
        {
            if (p == null || !IsRoad(p.Type)) continue;
            bool inter = IsInterstate(p.Type);
            foreach (var c in SurfaceBuildingDatabase.Footprint(p))
            {
                road.Add(c);
                if (inter) fast.Add(c);
            }
        }
    }

    // ---- routing ----------------------------------------------------------------------------------------

    // A small binary min-heap of (cost, cell index), reused between searches.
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

    static readonly int[] DX = { 1, -1, 0, 0, 1, 1, -1, -1 };
    static readonly int[] DY = { 0, 0, 1, -1, 1, -1, 1, -1 };

    /// Days per tile for one step (before the tech multiplier).
    static float StepDays(bool ortho, bool roadA, bool roadB, bool fastA, bool fastB)
    {
        var bal = DesignBalance.Current;
        float baseSpeed = Mathf.Max(0.1f, bal.freightRoadSpeed);
        float mult = bal.freightOffRoadMult;
        if (ortho && roadA && roadB) mult = fastA && fastB ? bal.freightInterstateMult : 1f;
        float len = ortho ? 1f : 1.41421f;
        return len / (baseSpeed * Mathf.Max(0.05f, mult));
    }

    /// Fill `s.path` / `s.at` / `s.roadShare` with the fastest route from any cell of `from` to any cell
    /// of `to`. Returns the travel days (before SpeedMult).
    // ONE SEARCH PER SOURCE CITY PER FRAME. A brushed road queues one job per cell, and each may ship from
    // the same city; the search below runs to completion (no early exit) so its tree answers every
    // destination, and is reused for the rest of the frame.
    class Tree
    {
        public CelestialBody body; public Vector2Int key; public int frame;
        public int W, H;
        public float[] dist; public int[] prev;
        public HashSet<Vector2Int> road, fast;
    }
    static Tree tree;

    static Tree Search(CelestialBody b, Vector2Int key, List<Vector2Int> from)
    {
        int frame = Time.frameCount;
        if (tree != null && tree.body == b && tree.key == key && tree.frame == frame) return tree;
        var surf = b.surface;
        int W = surf.width, H = surf.height, N = W * H;
        var t = new Tree { body = b, key = key, frame = frame, W = W, H = H, dist = new float[N], prev = new int[N],
                           road = new HashSet<Vector2Int>(), fast = new HashSet<Vector2Int>() };
        RoadSets(b, t.road, t.fast);
        var dist = t.dist; var prev = t.prev;
        bool cube = SphereGrid.IsCube(surf);
        for (int i = 0; i < N; i++) { dist[i] = float.PositiveInfinity; prev[i] = -1; }

        hn = 0;
        foreach (var c in from)
        {
            if (c.x < 0 || c.y < 0 || c.x >= W || c.y >= H) continue;
            int id = c.y * W + c.x;
            if (dist[id] == 0f) continue;
            dist[id] = 0f; Push(0f, id);
        }
        while (hn > 0)
        {
            int cur = Pop(out float d);
            if (d > dist[cur]) continue;
            int cx = cur % W, cy = cur / W;
            var cc = new Vector2Int(cx, cy);
            bool rA = t.road.Contains(cc), fA = rA && t.fast.Contains(cc);
            for (int k = 0; k < 8; k++)
            {
                int nx, ny;
                if (cube)
                {
                    // A cube-sphere: the 8 around the cell, turning with the frame across face seams. At a
                    // cube corner two diagonals land on the same cell (or back home): harmless here.
                    SphereGrid.Offset(W, H, cx, cy, DX[k], DY[k], out nx, out ny);
                    if (nx == cx && ny == cy) continue;
                }
                else
                {
                    ny = cy + DY[k];
                    if (ny < 0 || ny >= H) continue;
                    nx = cx + DX[k];
                    if (nx < 0) nx += W; else if (nx >= W) nx -= W;   // the world wraps east-west
                }
                var nc = new Vector2Int(nx, ny);
                bool rB = t.road.Contains(nc), fB = rB && t.fast.Contains(nc);
                float nd = d + StepDays(k < 4, rA, rB, fA, fB);
                int nid = ny * W + nx;
                if (nd < dist[nid]) { dist[nid] = nd; prev[nid] = cur; Push(nd, nid); }
            }
        }
        tree = t;
        return t;
    }

    /// Fill `s.path` / `s.at` / `s.roadShare` with the fastest route from any cell of `from` (the city
    /// whose ledger cell is `key`) to the nearest-in-time cell of `to`. Returns the travel days (before
    /// SpeedMult).
    static float Route(CelestialBody b, Vector2Int key, List<Vector2Int> from, List<Vector2Int> to, Shipment s)
    {
        s.path.Clear(); s.at.Clear(); s.segLen.Clear(); s.roadShare = 0f;
        if (b?.surface == null || from == null || to == null || from.Count == 0 || to.Count == 0) return 0f;
        var t = Search(b, key, from);
        int W = t.W, H = t.H;
        int end = -1; float best = float.PositiveInfinity;
        foreach (var c in to)
        {
            if (c.x < 0 || c.y < 0 || c.x >= W || c.y >= H) continue;
            int id = c.y * W + c.x;
            if (t.dist[id] < best) { best = t.dist[id]; end = id; }
        }
        if (end < 0) return 0f;

        // Walk back, then lay the path out forwards with x unwrapped so a vehicle can lerp across the seam.
        var cells = new List<int>();
        for (int c = end; c >= 0; c = t.prev[c]) cells.Add(c);
        cells.Reverse();
        float ux = cells[0] % W;
        int onRoad = 0;
        bool cube = SphereGrid.IsCube(b.surface);
        for (int i = 0; i < cells.Count; i++)
        {
            int x = cells[i] % W, y = cells[i] / W;
            if (cube)
            {
                // Atlas cell centres as they are; the true step lengths beside them (see Shipment.segLen).
                var here = new Vector2(x + 0.5f, y + 0.5f);
                float len = 0f;
                if (i > 0)
                {
                    var d = here - s.path[i - 1];
                    len = Shipment.SameFace(b.surface, s.path[i - 1], here) ? d.magnitude : SurfGrid.PointDistance(b.surface, s.path[i - 1], here);
                }
                s.path.Add(here);
                s.segLen.Add(len);
                s.at.Add(t.dist[cells[i]]);
                if (t.road.Contains(new Vector2Int(x, y))) onRoad++;
                continue;
            }
            if (i > 0)
            {
                int px = cells[i - 1] % W;
                int dx = x - px;
                if (dx > W / 2) dx -= W; else if (dx < -W / 2) dx += W;
                ux += dx;
            }
            s.path.Add(new Vector2(ux + 0.5f, y + 0.5f));
            s.at.Add(t.dist[cells[i]]);
            if (t.road.Contains(new Vector2Int(x, y))) onRoad++;
        }
        s.roadShare = cells.Count > 0 ? onRoad / (float)cells.Count : 0f;
        return best;
    }

    // ---- dispatch ---------------------------------------------------------------------------------------

    /// Turn a job's located spend into shipments (see the header). Sets job.importShare.
    public static void Dispatch(CelestialBody b, SurfaceBuildJob job, List<CityStock.Draw> draws)
    {
        if (b == null || job == null || job.cells == null || job.cells.Count == 0 || draws == null) return;
        var site = job.cells[0];
        var destCity = CityStock.NearestCity(b, site);
        var dest = destCity != null ? CityStock.LedgerOf(b, destCity) : null;

        float total = 0f, imported = 0f;
        foreach (var d in draws)
        {
            float sum = d.Sum;
            if (sum <= 0f) continue;
            total += sum;
            var l = d.from;
            if (l == null || l.IsReserve || l == dest) continue;      // on hand
            if (l.body != b) { imported += sum; continue; }            // another world: an import
            var src = CityStock.CityOf(l);
            var s = new Shipment
            {
                body = b, job = job, to = site,
                fromCity = l.Cell,
                toCity = destCity?.building != null ? new Vector2Int(destCity.building.x, destCity.building.y) : new Vector2Int(CityStock.NoCell, CityStock.NoCell),
                fromName = src != null ? src.Name : "a city",
                toName = SurfaceBuildingDatabase.Get(job.type)?.name ?? "site"
            };
            for (int k = 0; k < CityStock.Kinds; k++) s.cargo[k] = d.amt[k];
            Launch(b, s, src != null ? src.cells : new List<Vector2Int> { l.Cell }, job.cells);
        }
        job.importShare = total > 0f ? Mathf.Clamp01(imported / total) : 0f;
        OnChanged?.Invoke();
    }

    static void Launch(CelestialBody b, Shipment s, List<Vector2Int> from, List<Vector2Int> to)
    {
        float travel = Route(b, s.fromCity, from, to, s);
        var bal = DesignBalance.Current;
        float speed = Mathf.Max(0.05f, SpeedMult);
        for (int i = 0; i < s.at.Count; i++) s.at[i] /= speed;
        s.loadDays = s.CargoSum / Mathf.Max(1f, bal.freightLoadRate * CapacityMult);
        // Loading never takes more than half the capped trip, so a huge load still visibly drives.
        s.loadDays = Mathf.Min(s.loadDays, bal.freightMaxDays * 0.5f);
        s.duration = Mathf.Min(bal.freightMaxDays, s.loadDays + travel / speed);
        // A capped trip is squeezed rather than cut short, so the truck still reaches the end of its road.
        float tr = s.duration - s.loadDays, raw = travel / speed;
        if (raw > 0f && tr < raw) for (int i = 0; i < s.at.Count; i++) s.at[i] *= Mathf.Max(0f, tr) / raw;
        all.Add(s);
    }

    // ---- the clock --------------------------------------------------------------------------------------

    /// Advance this world's shipments by dt game days (ColonyManager's colony step, before the build queue).
    public static void Tick(CelestialBody b, float dt)
    {
        if (b == null || dt <= 0f) return;
        ShipSurplus(b);   // 2026-12-14: full cities truck their overflow to cities with room
        if (all.Count == 0) return;
        bool changed = false;
        for (int i = all.Count - 1; i >= 0; i--)
        {
            var s = all[i];
            if (s.body != b) continue;
            s.elapsed += dt;
            if (s.elapsed < s.duration) continue;
            all.RemoveAt(i);
            Arrive(s);
            changed = true;
        }
        if (changed) OnChanged?.Invoke();
    }

    static void Arrive(Shipment s)
    {
        // Its job still standing in the queue: the cargo IS the job's materials, already paid for.
        if (s.job != null)
        {
            var q = SurfaceBuildQueue.Peek(s.body);
            if (q != null && q.Contains(s.job)) return;
        }
        Unload(s);
    }

    /// Put a shipment's cargo into its destination city (uncapped: goods that arrived are not thrown away).
    static void Unload(Shipment s)
    {
        CityStock.Ledger l = null;
        if (s.toCity.x != CityStock.NoCell) l = CityStock.Find(s.body, s.toCity.x, s.toCity.y);
        if (l == null || CityStock.CityOf(l) == null) l = CityStock.IncomeLedger(s.body, s.to);
        for (int k = 0; k < CityStock.Kinds; k++)
            if (s.cargo[k] > 0f) CityStock.Deposit(l, (ResourceType)k, s.cargo[k], s.surplus);
        PlayerEconomy.NotifyChanged();
    }

    // ---- SURPLUS (2026-12-14) ---------------------------------------------------------------------------
    // A city whose storage (and road network's) is full keeps new income in its yard as OVERFLOW (CityStock).
    // Each colony step that overflow is trucked to the nearest city on the world with room for it — topping up
    // a truck still loading at the dock rather than sending a new one each step — and only what NO city on
    // the world has room for is thrown away, as income past the old empire ceiling was.
    const float SurplusMinLoad = 20f;

    public static void ShipSurplus(CelestialBody b)
    {
        if (b == null) return;
        var ledgers = CityStock.All;
        for (int i = 0; i < ledgers.Count; i++)
        {
            var l = ledgers[i];
            if (l.body != b) continue;
            float sum = 0f;
            for (int k = 0; k < CityStock.Kinds; k++) sum += l.overflow[k];
            if (sum <= 0f) continue;
            var src = CityStock.CityOf(l);
            if (src == null) continue;

            for (int k = 0; k < CityStock.Kinds; k++)
            {
                float over = l.overflow[k];
                if (over <= 0f) continue;
                // The nearest other city with room for this resource.
                CityLogistics.City best = null; int bestD = int.MaxValue; float bestRoom = 0f;
                foreach (var c in CityLogistics.CitiesOf(b))
                {
                    if (c == src || c.building == null) continue;
                    float room = c.Storage - CityStock.CityAmount(b, c, (ResourceType)k) - Inbound(b, c, k);
                    if (room <= 1f) continue;
                    int d = CityStock.Distance(b, c, l.Cell);
                    if (d < bestD) { bestD = d; best = c; bestRoom = room; }
                }
                if (best == null)
                {
                    // Nowhere on this world to put it: lost at the ceiling.
                    float lose = Mathf.Min(over, l.amt[k]);
                    l.amt[k] -= lose; l.overflow[k] = 0f;
                    CityStock.Recount();
                    continue;
                }
                if (over < SurplusMinLoad && sum < SurplusMinLoad) continue;   // wait for a worthwhile load
                float send = Mathf.Min(over, bestRoom, Mathf.Max(0f, l.amt[k]));
                if (send <= 0f) continue;
                l.amt[k] -= send; l.overflow[k] -= send;
                CityStock.Recount();
                var toCell = new Vector2Int(best.building.x, best.building.y);
                Shipment truck = null;
                foreach (var s in all)
                    if (s.surplus && s.body == b && s.fromCity == l.Cell && s.toCity == toCell && s.Loading) { truck = s; break; }
                if (truck != null) { truck.cargo[k] += send; continue; }
                truck = new Shipment
                {
                    body = b, surplus = true, fromCity = l.Cell, to = toCell, toCity = toCell,
                    fromName = src.Name, toName = best.Name
                };
                truck.cargo[k] = send;
                Launch(b, truck, src.cells, best.cells);
            }
        }
    }

    /// Cargo already on its way to a city (so two yards do not both fill the same room).
    static float Inbound(CelestialBody b, CityLogistics.City c, int k)
    {
        if (c?.building == null) return 0f;
        float n = 0f;
        foreach (var s in all)
            if (s.body == b && s.job == null && s.toCity.x == c.building.x && s.toCity.y == c.building.y) n += s.cargo[k];
        return n;
    }

    /// Shipments on worlds the player no longer owns: their cargo goes to the reserve (CityStock spreads it).
    public static void Maintain()
    {
        for (int i = all.Count - 1; i >= 0; i--)
        {
            var s = all[i];
            if (s.body != null && s.body.owner == FactionManager.Player) continue;
            all.RemoveAt(i);
            for (int k = 0; k < CityStock.Kinds; k++)
                if (s.cargo[k] > 0f) CityStock.Deposit(CityStock.Reserve, (ResourceType)k, s.cargo[k], false);
        }
    }

    // ---- jobs -------------------------------------------------------------------------------------------

    /// Days until the LAST of this job's shipments arrives (0 = none on the road).
    public static float PendingDays(SurfaceBuildJob job)
    {
        if (job == null) return 0f;
        float d = 0f;
        foreach (var s in all) if (s.job == job) d = Mathf.Max(d, s.DaysLeft);
        return d;
    }

    /// The job is finished without waiting (Dev Mode's instant build): its trucks' cargo IS its materials,
    /// so they are taken off the road rather than left to unload into a city a second time.
    public static void ConsumeJob(SurfaceBuildJob job)
    {
        if (job == null) return;
        int n = all.RemoveAll(s => s.job == job);
        if (n > 0) OnChanged?.Invoke();
    }

    public static int PendingCount(SurfaceBuildJob job)
    {
        int n = 0;
        if (job != null) foreach (var s in all) if (s.job == job) n++;
        return n;
    }

    /// "Town (road), Settlement (overland)" — where this job's shipments are coming from.
    public static string SourcesOf(SurfaceBuildJob job)
    {
        if (job == null) return null;
        var sb = new System.Text.StringBuilder();
        foreach (var s in all)
        {
            if (s.job != job) continue;
            if (sb.Length > 0) sb.Append(", ");
            sb.Append(s.fromName).Append(s.roadShare >= 0.5f ? " by road" : " overland");
        }
        return sb.Length > 0 ? sb.ToString() : null;
    }

    /// Refund a job that will not be built: its trucks still out keep going and unload at the site's city;
    /// everything else it paid goes back into the site's city now (uncapped). Paid amounts are in authored
    /// units (job.metalPaid / energyPaid), converted exactly as the spend was (SpeciesCosts).
    public static void RefundJob(CelestialBody b, SurfaceBuildJob job)
    {
        if (job == null) return;
        var onRoad = new float[CityStock.Kinds];
        foreach (var s in all)
        {
            if (s.job != job) continue;
            s.job = null;   // unloads into its city on arrival
            for (int k = 0; k < CityStock.Kinds; k++) onRoad[k] += s.cargo[k];
        }
        SpeciesCosts.SplitForPlayer(job.metalPaid, job.energyPaid, job.Kind, out float m, out float e, out float f);
        Vector2Int? site = job.cells != null && job.cells.Count > 0 ? job.cells[0] : (Vector2Int?)null;
        var l = CityStock.IncomeLedger(b, site);
        float rm = Mathf.Max(0f, m - onRoad[(int)ResourceType.Metal]);
        float re = Mathf.Max(0f, e - onRoad[(int)ResourceType.Energy]);
        float rf = Mathf.Max(0f, f - onRoad[(int)ResourceType.Food]);
        if (rm > 0f) CityStock.Deposit(l, ResourceType.Metal, rm, false);
        if (re > 0f) CityStock.Deposit(l, ResourceType.Energy, re, false);
        if (rf > 0f) CityStock.Deposit(l, ResourceType.Food, rf, false);
        PlayerEconomy.NotifyChanged();
        OnChanged?.Invoke();
    }

    // ---- readout ----------------------------------------------------------------------------------------

    /// One line per shipment on this world, for the planet view.
    public static string Readout(CelestialBody b)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var s in all)
        {
            if (s.body != b) continue;
            sb.Append("  ").Append(s.CargoWords()).Append(": ").Append(s.fromName).Append(" -> ").Append(s.toName)
              .Append(s.roadShare >= 0.5f ? " by road" : " overland")
              .Append(s.Loading ? ", loading" : "")
              .Append($", {GameCalendar.Days(s.DaysLeft)} left\n");
        }
        return sb.ToString();
    }

    // ---- save / load (P5) -------------------------------------------------------------------------------

    public static List<ShipmentDTO> Export()
    {
        var list = new List<ShipmentDTO>();
        foreach (var s in all)
        {
            if (s.body == null) continue;
            list.Add(new ShipmentDTO
            {
                bodyId = s.body.id,
                fromX = s.fromCity.x, fromY = s.fromCity.y,
                toX = s.to.x, toY = s.to.y,
                cityX = s.toCity.x, cityY = s.toCity.y,
                metal = s.cargo[(int)ResourceType.Metal], energy = s.cargo[(int)ResourceType.Energy],
                water = s.cargo[(int)ResourceType.Water], food = s.cargo[(int)ResourceType.Food],
                elapsed = s.elapsed, duration = s.duration, surplus = s.surplus
            });
        }
        return list;
    }

    /// Restore a save's shipments. Jobs are not saved (SurfaceBuildQueue), so every loaded shipment unloads
    /// into its destination city on arrival. The route is re-derived from the roads standing now and the
    /// truck resumes at the same FRACTION of its trip.
    public static void Import(List<ShipmentDTO> list, Dictionary<int, CelestialBody> byId)
    {
        all.Clear();
        if (list != null && byId != null)
            foreach (var d in list)
            {
                if (d == null || !byId.TryGetValue(d.bodyId, out var b) || b == null) continue;
                var s = new Shipment
                {
                    body = b, fromCity = new Vector2Int(d.fromX, d.fromY), to = new Vector2Int(d.toX, d.toY),
                    toCity = new Vector2Int(d.cityX, d.cityY), surplus = d.surplus
                };
                s.cargo[(int)ResourceType.Metal] = d.metal; s.cargo[(int)ResourceType.Energy] = d.energy;
                s.cargo[(int)ResourceType.Water] = d.water; s.cargo[(int)ResourceType.Food] = d.food;
                var src = CityStock.NearestCity(b, s.fromCity);
                var dst = s.toCity.x != CityStock.NoCell ? CityStock.NearestCity(b, s.toCity) : null;
                s.fromName = src != null ? src.Name : "a city";
                s.toName = dst != null ? dst.Name : "site";
                float frac = d.duration > 0f ? Mathf.Clamp01(d.elapsed / d.duration) : 1f;
                Launch(b, s, src != null ? src.cells : new List<Vector2Int> { s.fromCity }, new List<Vector2Int> { s.to });
                s.elapsed = frac * s.duration;
            }
        OnChanged?.Invoke();
    }
}
