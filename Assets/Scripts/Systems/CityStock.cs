using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// PER-CITY STOCKPILES (2026-12-14, outline §3 / §10; plan: dev-requests/planning/2026-12-14-transport-plan.md)
//
// "We want it so that resources and stuff actually have to use roads and transportation methods to move
// the resources around." So the stock is no longer one empire number: EVERY CITY HOLDS ITS OWN.
//
// LEDGERS. One per city (a seat, a grown Settlement / Town / City, a City Center — CityLogistics.IsCity),
// keyed by (world, the city building's origin cell). The cell, not the PlacedBuilding reference, so a
// ledger survives a save and an in-place upgrade (CityGrowth and the Town -> City Center upgrade change
// `type`, never `x, y`). Plus one EMPIRE RESERVE: where stock waits before any city stands (a new game
// before the capitol is founded), where an old save's single pool lands on load, and where the stock of a
// lost world goes. Whenever the player has a city the reserve is split across every city by storage, the
// capital taking the remainder (Maintain).
//
// PlayerEconomy is now a facade over this: Get(t) is the SUM of every ledger, so the top bar, CanAfford and
// every "is there enough" check mean exactly what they meant. What changed is WHERE income lands and
// WHERE a spend is drawn from:
//   INCOME   — a building's output goes into its district's city (CityLogistics.DistrictOf). A full city
//              spills into the other cities on its ROAD NETWORK that have room ("road-connected cities
//              share"); past that it waits in the yard as OVERFLOW and CityFreight trucks it to the
//              nearest city on the world with room; only when no city on the world has room is it lost,
//              as income past the old empire ceiling was. Income with no
//              site (comets, anomalies, salvage, station effects, Dev grants) lands at the CAPITAL.
//   SPENDING — DrawOrder: the given world's cities nearest the given cell first, then the capital city,
//              the rest of the capital world, every other world, the reserve last. Off-planet purchases
//              (ships, stations, FTL...) are still paid instantly from that order — interplanetary freight
//              stays abstract. Surface build jobs ship what their own city lacks (CityFreight).
//
// Housekeeping (Maintain, at most once a frame): a ledger whose city is gone moves to the nearest city on
// its world; a world the player no longer owns sends its stock to the reserve (moved, not destroyed —
// a design choice noted in the plan); the reserve is distributed.
// ============================================================================================
public static class CityStock
{
    /// How many resource kinds there are (ResourceType's members, Metal..Food).
    public static readonly int Kinds = System.Enum.GetValues(typeof(ResourceType)).Length;
    public const int NoCell = int.MinValue;

    public class Ledger
    {
        public CelestialBody body;            // null = the empire reserve
        public int x = NoCell, y = NoCell;    // the city's origin cell
        public readonly float[] amt;
        /// Income that arrived with the city (and its road network) full, waiting in the yard for a truck to
        /// a city on this world with room (CityFreight.ShipSurplus). Part of `amt`; not saved (after a load it
        /// is ordinary stock over the ceiling, which is kept).
        public readonly float[] overflow;
        public Ledger() { amt = new float[Kinds]; overflow = new float[Kinds]; }
        public bool IsReserve => body == null;
        public float Get(ResourceType t) => amt[(int)t];
        public Vector2Int Cell => new Vector2Int(x, y);
    }

    /// One source of a located spend: how much of each resource came out of which ledger.
    public class Draw
    {
        public Ledger from;
        public readonly float[] amt = new float[Kinds];
        public float Sum { get { float s = 0f; foreach (var a in amt) s += a; return s; } }
    }

    static readonly List<Ledger> all = new List<Ledger>();
    static readonly Dictionary<(CelestialBody, int, int), Ledger> index = new Dictionary<(CelestialBody, int, int), Ledger>();
    static Ledger reserve;
    static readonly float[] totals = new float[Kinds];
    static int maintainedFrame = -1;

    public static IReadOnlyList<Ledger> All => all;
    public static Ledger Reserve
    {
        get
        {
            if (reserve == null) { reserve = new Ledger(); all.Add(reserve); }
            return reserve;
        }
    }

    public static float Total(ResourceType t) => totals[(int)t];

    public static void Clear()
    {
        all.Clear(); index.Clear(); reserve = null;
        for (int k = 0; k < Kinds; k++) totals[k] = 0f;
        maintainedFrame = -1;
        capitalFrame = -1; capitalWorld = null;   // never answer with the replaced galaxy's capital
    }

    static void Change(Ledger l, int k, float d)
    {
        l.amt[k] += d;
        totals[k] += d;
    }

    /// Re-add the totals from every ledger (after a ledger's amounts were written directly).
    public static void Recount()
    {
        for (int k = 0; k < Kinds; k++) totals[k] = 0f;
        foreach (var l in all)
            for (int k = 0; k < Kinds; k++) totals[k] += l.amt[k];
    }

    // ---- ledgers and cities -------------------------------------------------------------------------

    public static Ledger Find(CelestialBody b, int x, int y)
    {
        if (b == null) return reserve;
        return index.TryGetValue((b, x, y), out var l) ? l : null;
    }

    public static Ledger LedgerAt(CelestialBody b, int x, int y)
    {
        if (b == null) return Reserve;
        if (index.TryGetValue((b, x, y), out var l)) return l;
        l = new Ledger { body = b, x = x, y = y };
        index[(b, x, y)] = l;
        all.Add(l);
        return l;
    }

    public static Ledger LedgerOf(CelestialBody b, CityLogistics.City c)
        => b == null || c == null || c.building == null ? null : LedgerAt(b, c.building.x, c.building.y);

    /// The city a ledger belongs to, or null (the reserve, or a city that no longer stands).
    public static CityLogistics.City CityOf(Ledger l)
    {
        if (l == null || l.body == null) return null;
        foreach (var c in CityLogistics.CitiesOf(l.body))
            if (c.building != null && c.building.x == l.x && c.building.y == l.y) return c;
        return null;
    }

    /// What one ledger can hold of each resource: its city's storage (CityLogistics.City.Storage); the
    /// reserve holds DesignBalance.unsettledStorage, the ceiling the empire had before any capitol.
    public static float CapacityOf(Ledger l)
    {
        if (l == null) return 0f;
        if (l.IsReserve) return DesignBalance.Current.unsettledStorage;
        var c = CityOf(l);
        return c != null ? c.Storage : 0f;
    }

    /// Chebyshev tiles from a cell to the nearest cell of a city, the map's x wrapping round the world.
    public static int Distance(CelestialBody b, CityLogistics.City c, Vector2Int at)
    {
        if (c == null || c.cells == null) return int.MaxValue;
        // A cube-sphere (2026-12-18): tiles along the ball, across face seams, rounded.
        if (b?.surface != null && SphereGrid.IsCube(b.surface)) return CityLogistics.CubeDist(b.surface, c.cells, at);
        int w = b?.surface != null ? b.surface.width : 0;
        int best = int.MaxValue;
        foreach (var cell in c.cells)
        {
            int dx = Mathf.Abs(cell.x - at.x);
            if (w > 0) dx = Mathf.Min(dx, w - dx);
            int d = Mathf.Max(dx, Mathf.Abs(cell.y - at.y));
            if (d < best) best = d;
        }
        return best;
    }

    public static CityLogistics.City NearestCity(CelestialBody b, Vector2Int at)
    {
        if (b == null) return null;
        CityLogistics.City best = null; int bestD = int.MaxValue;
        foreach (var c in CityLogistics.CitiesOf(b))
        {
            int d = Distance(b, c, at);
            if (d < bestD || (d == bestD && c.isCapital)) { bestD = d; best = c; }
        }
        return best;
    }

    /// A world's seat (capitol / colony base) if it has one, else its first city.
    public static CityLogistics.City SeatOf(CelestialBody b)
    {
        if (b == null) return null;
        CityLogistics.City first = null;
        foreach (var c in CityLogistics.CitiesOf(b))
        {
            if (c.building == null) continue;
            if (c.building.Type == SurfaceBuildingType.PlanetCapitol) return c;
            if (first == null || (c.isCapital && !first.isCapital)) first = c;
        }
        return first;
    }

    static int capitalFrame = -1;
    static CelestialBody capitalWorld;

    /// The player's capital world: the home system's birthright world if it has a city, else any owned
    /// world with a Planet Capitol, else any owned world with a city. Memoised per frame.
    public static CelestialBody CapitalWorld()
    {
        if (capitalFrame == Time.frameCount) return capitalWorld;
        capitalFrame = Time.frameCount;
        capitalWorld = null;
        var g = SystemContext.Galaxy;
        if (g == null) return null;
        var home = g.Home;
        if (home != null)
            foreach (var b in home.AllBodies())
                if (b != null && b.owner == FactionManager.Player && b.birthrightClaim && SeatOf(b) != null) { capitalWorld = b; return b; }
        CelestialBody anyCity = null;
        foreach (var b in SystemContext.AllBodies())
        {
            if (b == null || b.owner != FactionManager.Player || b.placedBuildings == null) continue;
            var seat = SeatOf(b);
            if (seat == null) continue;
            if (seat.building.Type == SurfaceBuildingType.PlanetCapitol) { capitalWorld = b; return b; }
            if (anyCity == null) anyCity = b;
        }
        capitalWorld = anyCity;
        return anyCity;
    }

    /// The capital city's ledger, or the reserve while there is no city at all.
    public static Ledger CapitalLedger()
    {
        var w = CapitalWorld();
        var seat = SeatOf(w);
        return seat != null ? LedgerOf(w, seat) : Reserve;
    }

    static bool Owned(CelestialBody b) => b != null && b.owner == FactionManager.Player;

    /// Where income from this world / cell lands: the nearest city to the cell (the world's seat when no
    /// cell is given); the capital when the world has no city or none is given.
    public static Ledger IncomeLedger(CelestialBody b, Vector2Int? at)
    {
        Maintain();
        if (Owned(b))
        {
            var c = at.HasValue ? NearestCity(b, at.Value) : SeatOf(b);
            if (c != null) return LedgerOf(b, c);
        }
        return CapitalLedger();
    }

    /// Where a building's output lands: its own ledger if it IS a city, else its district's city.
    public static Ledger LedgerFor(CelestialBody b, PlacedBuilding p)
    {
        Maintain();
        if (!Owned(b) || p == null) return CapitalLedger();
        if (CityLogistics.IsCity(p.Type)) return LedgerAt(b, p.x, p.y);
        var d = CityLogistics.DistrictOf(b, p);
        if (d != null) return LedgerOf(b, d);
        return IncomeLedger(b, new Vector2Int(p.x, p.y));
    }

    // ---- moving stock --------------------------------------------------------------------------------

    /// Put `amount` into a ledger. CAPPED (income): only up to its storage, the rest spilling into the
    /// other cities of its road network with room, the remainder lost. Uncapped (refunds, grants, cargo
    /// arriving): all of it, always. Returns what was stored.
    public static float Deposit(Ledger l, ResourceType t, float amount, bool capped)
    {
        if (amount <= 0f) return 0f;
        if (l == null) l = Reserve;
        int k = (int)t;
        if (!capped) { Change(l, k, amount); return amount; }

        float room = Mathf.Max(0f, CapacityOf(l) - l.amt[k]);
        float put = Mathf.Min(room, amount);
        if (put > 0f) Change(l, k, put);
        float left = amount - put;
        if (left > 0.0001f && !l.IsReserve)
        {
            var home = CityOf(l);
            if (home != null)
                foreach (var c in CityLogistics.CitiesOf(l.body))
                {
                    if (c == home || c.network != home.network || c.building == null) continue;
                    var o = LedgerOf(l.body, c);
                    float r = Mathf.Max(0f, c.Storage - o.amt[k]);
                    float p = Mathf.Min(r, left);
                    if (p <= 0f) continue;
                    Change(o, k, p); left -= p; put += p;
                    if (left <= 0.0001f) break;
                }
            // Still more: it waits in this city's yard for a truck (CityFreight.ShipSurplus) when the world has
            // another city to send it to; a world with one city simply loses it at the ceiling.
            if (left > 0.0001f && home != null && CityLogistics.CitiesOf(l.body).Count > 1)
            {
                Change(l, k, left); l.overflow[k] += left; put += left;
            }
        }
        return put;
    }

    static readonly List<Ledger> orderScratch = new List<Ledger>();

    /// The order a spend at (world, cell) draws in — see the header. Fills `into` (cleared first).
    public static void DrawOrder(CelestialBody b, Vector2Int? at, List<Ledger> into)
    {
        Maintain();
        into.Clear();
        var seen = new HashSet<Ledger>();
        if (Owned(b)) AddWorld(into, seen, b, at);
        var cap = CapitalLedger();
        if (cap != null && !cap.IsReserve)
        {
            if (seen.Add(cap)) into.Add(cap);
            AddWorld(into, seen, cap.body, cap.Cell);
        }
        foreach (var l in all)
            if (!l.IsReserve && seen.Add(l)) into.Add(l);
        if (seen.Add(Reserve)) into.Add(Reserve);
    }

    static void AddWorld(List<Ledger> into, HashSet<Ledger> seen, CelestialBody b, Vector2Int? at)
    {
        var cities = new List<CityLogistics.City>(CityLogistics.CitiesOf(b));
        if (at.HasValue)
        {
            var a = at.Value;
            // Same tie-break as NearestCity (the seat wins), so the site's "own" city is drawn from first.
            cities.Sort((p, q) =>
            {
                int byDist = Distance(b, p, a).CompareTo(Distance(b, q, a));
                return byDist != 0 ? byDist : q.isCapital.CompareTo(p.isCapital);
            });
        }
        else
        {
            var seat = SeatOf(b);
            if (seat != null) { cities.Remove(seat); cities.Insert(0, seat); }
        }
        foreach (var c in cities)
        {
            var l = LedgerOf(b, c);
            if (l != null && seen.Add(l)) into.Add(l);
        }
    }

    /// Take `amount` of one resource, in `order`. If the empire as a whole has less (a caller that did not
    /// check first — upkeep), the shortfall is booked against the first ledger so the TOTAL behaves exactly
    /// as the old single pool did. Each source is noted in `record` when one is given.
    public static void Withdraw(ResourceType t, float amount, List<Ledger> order, List<Draw> record)
    {
        if (amount <= 0f) return;
        int k = (int)t;
        float left = amount;
        foreach (var l in order)
        {
            float have = l.amt[k];
            if (have <= 0f) continue;
            float take = Mathf.Min(have, left);
            Change(l, k, -take);
            l.overflow[k] = Mathf.Max(0f, Mathf.Min(l.overflow[k] - take, l.amt[k]));
            Note(record, l, k, take);
            left -= take;
            if (left <= 0.0001f) { left = 0f; break; }
        }
        if (left > 0f)
        {
            var first = order.Count > 0 ? order[0] : Reserve;
            Change(first, k, -left);
            Note(record, first, k, left);
        }
    }

    /// Withdraw from the standard order at (world, cell).
    public static void Withdraw(ResourceType t, float amount, CelestialBody b, Vector2Int? at, List<Draw> record)
    {
        if (amount <= 0f) return;
        DrawOrder(b, at, orderScratch);
        Withdraw(t, amount, orderScratch, record);
    }

    static void Note(List<Draw> record, Ledger l, int k, float v)
    {
        if (record == null || v <= 0f) return;
        Draw d = null;
        foreach (var r in record) if (r.from == l) { d = r; break; }
        if (d == null) { d = new Draw { from = l }; record.Add(d); }
        d.amt[k] += v;
    }

    /// Every ledger's stock of `t` set to exactly zero (the Dev "clear" control).
    public static void Zero(ResourceType t)
    {
        int k = (int)t;
        foreach (var l in all) { l.amt[k] = 0f; l.overflow[k] = 0f; }
        totals[k] = 0f;
    }

    static void MoveAll(Ledger from, Ledger to)
    {
        if (from == null || to == null || from == to) return;
        for (int k = 0; k < Kinds; k++)
        {
            float v = from.amt[k];
            from.overflow[k] = 0f;
            if (v == 0f) continue;
            from.amt[k] = 0f;
            to.amt[k] += v;
        }
    }

    static void Remove(Ledger l)
    {
        if (l == null || l.IsReserve) return;
        all.Remove(l);
        index.Remove((l.body, l.x, l.y));
    }

    // ---- housekeeping ---------------------------------------------------------------------------------

    /// Once a frame at most: re-home ledgers whose city is gone or whose world was lost, and split the
    /// reserve across the player's cities (by storage; the capital takes the remainder).
    public static void Maintain()
    {
        int f = Time.frameCount;
        if (f == maintainedFrame) return;
        maintainedFrame = f;

        bool moved = false;
        for (int i = all.Count - 1; i >= 0; i--)
        {
            var l = all[i];
            if (l.IsReserve) continue;
            bool owned = Owned(l.body);
            if (owned && CityOf(l) != null) continue;
            Ledger to = null;
            if (owned)
            {
                var near = NearestCity(l.body, l.Cell);
                if (near != null) to = LedgerOf(l.body, near);
            }
            if (to == null || to == l) to = Reserve;
            MoveAll(l, to);
            Remove(l);
            moved = true;
        }

        // Trucks on a world that is no longer ours unload into the reserve (CityFreight).
        CityFreight.Maintain();
        if (reserve != null && HasAny(reserve)) { DistributeReserve(); moved = true; }
        if (moved) Recount();
    }

    static bool HasAny(Ledger l)
    {
        for (int k = 0; k < Kinds; k++) if (Mathf.Abs(l.amt[k]) > 0.0001f) return true;
        return false;
    }

    static void DistributeReserve()
    {
        if (SystemContext.Galaxy == null) return;
        var cities = new List<Ledger>();
        var weights = new List<float>();
        float sum = 0f;
        foreach (var b in SystemContext.AllBodies())
        {
            if (!Owned(b) || b.placedBuildings == null) continue;
            foreach (var c in CityLogistics.CitiesOf(b))
            {
                var l = LedgerOf(b, c);
                if (l == null) continue;
                float w = Mathf.Max(0f, c.Storage);
                cities.Add(l); weights.Add(w); sum += w;
            }
        }
        if (cities.Count == 0) return;
        var capital = CapitalLedger();
        if (capital == null || capital.IsReserve) capital = cities[0];

        for (int k = 0; k < Kinds; k++)
        {
            float amt = reserve.amt[k];
            if (Mathf.Abs(amt) <= 0.0001f) continue;
            float given = 0f;
            if (sum > 0f && amt > 0f)
                for (int i = 0; i < cities.Count; i++)
                {
                    if (cities[i] == capital) continue;
                    float part = Mathf.Floor(amt * weights[i] / sum);
                    if (part <= 0f) continue;
                    cities[i].amt[k] += part;
                    given += part;
                }
            capital.amt[k] += amt - given;   // the capital gets the remainder (and any debt)
            reserve.amt[k] = 0f;
        }
    }

    // ---- readouts --------------------------------------------------------------------------------------

    /// This world's stock of one resource, all its cities together.
    public static float WorldTotal(CelestialBody b, ResourceType t)
    {
        if (b == null) return 0f;
        float s = 0f; int k = (int)t;
        foreach (var l in all) if (l.body == b) s += l.amt[k];
        return s;
    }

    /// One city's stock of one resource.
    public static float CityAmount(CelestialBody b, CityLogistics.City c, ResourceType t)
    {
        if (b == null || c?.building == null) return 0f;
        var l = Find(b, c.building.x, c.building.y);
        return l != null ? l.amt[(int)t] : 0f;
    }

    // ---- save / load (2026-12-14, P5) -------------------------------------------------------------------

    /// Every ledger with anything in it, as DTOs (bodyId -1 = the reserve).
    public static List<CityStockDTO> Export()
    {
        var list = new List<CityStockDTO>();
        foreach (var l in all)
        {
            if (!HasAny(l)) continue;
            list.Add(new CityStockDTO
            {
                bodyId = l.body != null ? l.body.id : -1, x = l.x, y = l.y,
                metal = l.amt[(int)ResourceType.Metal], energy = l.amt[(int)ResourceType.Energy],
                water = l.amt[(int)ResourceType.Water], food = l.amt[(int)ResourceType.Food]
            });
        }
        return list;
    }

    /// Replace every ledger with a save's. A ledger whose world is missing goes to the reserve; Maintain
    /// re-homes one whose city has gone, as it would in play.
    public static void Import(List<CityStockDTO> list, Dictionary<int, CelestialBody> byId)
    {
        Clear();
        if (list == null) return;
        foreach (var d in list)
        {
            if (d == null) continue;
            CelestialBody b = null;
            if (d.bodyId >= 0 && byId != null) byId.TryGetValue(d.bodyId, out b);
            var l = b != null ? LedgerAt(b, d.x, d.y) : Reserve;
            l.amt[(int)ResourceType.Metal] += d.metal;
            l.amt[(int)ResourceType.Energy] += d.energy;
            l.amt[(int)ResourceType.Water] += d.water;
            l.amt[(int)ResourceType.Food] += Mathf.Max(0f, d.food);
        }
        Recount();
    }
}
