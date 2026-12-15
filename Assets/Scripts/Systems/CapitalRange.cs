using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// CITY LIMITS — ONE MECHANIC FOR BUILD RANGE AND POWER REACH (2026-12-09, merged)
//
// "Merge the building systems Power Grid and Capitol Build Range into one mechanic. Have that be the
// reason why the outer range of cities is a certain length: it becomes more expensive to get power out
// that far. Upgrades will be to power transportation quality."
//
// Every CITY SEAT carries power out to a CIRCLE around itself — its "city limits", or power reach — and
// that circle is both where you may build and where the city's grid lights the ground (PowerGrid asks
// CircleOf / AddCircleCells, so the two can never disagree):
//
//   * the world's seat of government (Planet Capitol, or the landed Colony Ship Base before it) and a
//     City Center reach HardRange: DesignBalance.capitalRange (6) tiles, +1 per Power Transmission tech
//     (ids SO_CIVIC1..4 — they were "Civic Planning"; ids kept so saved research still applies), +3 with
//     a Planetary Administration on the world, never more than DesignBalance.capitalRangeCap (10);
//   * a player-FOUNDED Town (PlacedBuilding.founded) reaches DesignBalance.townRange (3);
//   * SUBSTATIONS carry it further (until 2026-12-13 — see POWER NODES AND LOGISTICS HUBS below): a Logistics Hub reached DesignBalance.extenderRange (3) — and relays
//     power like a Power Node once it is itself on the grid — and grown Cities / Towns reach 2.
//
// THE SHAPE: Euclidean, from the centre of the building's footprint box with the footprint's half-size
// added (radius = range + max(width, height) / 2). A cell belongs to a circle when its CENTRE is inside.
// On the axes this is exactly the old square's reach ("6 tiles out from the sides"); toward the corners
// it is rounder. Longitude wraps (the map does), the poles do not.
//
// WHY THE LIMIT EXISTS — TRANSMISSION LOSS: power delivered far from a seat costs more. A consumer's
// draw is multiplied by 1 + TransmissionLoss: nothing inside transmissionLossStart (50%) of the nearest
// circle's radius, rising smoothly (smoothstep) to +transmissionLossMax (+50%) at the edge, and each
// Power Transmission tech cuts the loss by transmissionLossCutPerTech (20%) of itself. PowerGrid.DrawOf
// applies it, so the grid's demand, the WorldEconomy books, the building card and the placement hover
// are one number. Measured from the building's nearest tile to the circle that serves it best (the
// smallest distance / radius over every seat and substation) — so a Logistics Hub out at the edge is a
// substation: the ground next to it is cheap again.
//
// THE SOFT BAND: DesignBalance.softBand tiles past the limits are buildable at a price (output at
// softOutputMult). 0 by default since 2026-12-09; kept so the sandbox can turn it back on.
//
// EXEMPT from the build gate: the seat itself, grown settlements (CityGrowth places them), new-city
// founders (Town, City Center — founding a city is how you build somewhere new), Roads (they connect
// cities) and Power Nodes (they link separate cities' grids). A world with no seat has no limits at all,
// and Dev Mode ignores them. A building standing outside every circle (an old save's square corners) is
// left alone: it keeps working, pays the full edge transmission loss, and nothing new goes up beside it.
//
// POWER NODES AND LOGISTICS HUBS (2026-12-13): "Capitol Build Range needs to BE the Power Grid."
//   * A Power Node is LINKED when it stands within DesignBalance.nodeLinkReach (6) tiles of a building
//     that makes power (the capitol included) or of another linked node. A linked node carries its own
//     circle of limits, powerNodeRange (4) tiles — it merges with the capitol's, the outline is redrawn
//     round the union, and the new ground is inside the limits like any other. An unlinked node carries
//     none. The links themselves are what the power overlay draws as electric-blue wires (Links).
//   * A Logistics Hub has no circle of its own any more. Each one on a world adds logisticsRangePerHub
//     (+1) to the seat's circle and every linked node's, up to logisticsMaxBonus (HubBonus). Counted per
//     WORLD rather than per grid: a hub has to stand inside the limits to be built, so on a world with one
//     city the two are the same thing, and counting per world keeps the circles independent of the power
//     derivation that is itself built FROM the circles.
//
// COST: the circles are rebuilt only when what they are a function of changes (Signature: the anchor
// buildings, the ranges, the map width) — checked at most once a frame per world, without allocating —
// and each building's distance to them is cached against the same signature (Fit).
// ============================================================================================
public enum RangeZone { Unrestricted, Inside, Soft, Outside }

public static class CapitalRange
{
    struct Anchor { public float cx, cy, radius; }

    /// A building's place relative to the circles: its nearest tile's signed distance past the limits
    /// (tiles, <= 0 inside) and its best distance / radius (0 at a centre, 1 on an edge).
    struct Fit { public int x, y, rot, tiles; public float excess, frac; }

    sealed class AnchorSet
    {
        public long sig;
        public bool built;
        public int frame = -1;
        public bool seat;
        public int width;
        public readonly List<Anchor> list = new List<Anchor>();
        public readonly Dictionary<PlacedBuilding, Fit> fits = new Dictionary<PlacedBuilding, Fit>();
        // Power Nodes that are linked to power, and the wires that link them (see Links).
        public readonly HashSet<PlacedBuilding> linked = new HashSet<PlacedBuilding>();
        public readonly List<Wire> wires = new List<Wire>();
        // Where a new node may go: the centres of every producer (with its half-size) and linked node.
        public readonly List<Anchor> linkPoints = new List<Anchor>();
    }

    /// One wire between two linked things: cell units (a cell's centre is x + 0.5), `fromProducer` when
    /// `a` is a building that makes power rather than another node.
    public struct Wire
    {
        public Vector2 a, b;
        public PlacedBuilding from, to;
        public bool fromProducer;
    }

    // KEYED ON THE BODY OBJECT (ids repeat across systems — see PowerGrid's memo).
    static readonly Dictionary<CelestialBody, AnchorSet> sets = new Dictionary<CelestialBody, AnchorSet>();

    /// Forget every cached circle. PowerGrid.Invalidate calls this, so a placement is answered on the
    /// same frame it happened.
    public static void Invalidate() => sets.Clear();

    public static int HardRange(CelestialBody b)
    {
        // Each empire's OWN Power Transmission research: the player's used to widen every rival's range too.
        int civic = b == null || b.owner == null || b.owner == FactionManager.Player
            ? TechEffects.CapitalRangeBonus
            : FactionResearch.CivicPlanning(b.owner) * DesignBalance.Current.capitalRangePerTech;
        int r = DesignBalance.Current.capitalRange + civic;
        if (b != null && SurfaceBuildManager.CountOf(b, SurfaceBuildingType.PlanetaryAdministration) > 0) r += 3;
        // The hard cap (2026-12-09): techs and the Administration together never take a seat past it.
        int cap = DesignBalance.Current.capitalRangeCap;
        if (cap > 0 && r > cap) r = cap;
        return r;
    }

    /// Extra tiles on the seat's circle and every linked node's, from the world's Logistics Hubs.
    public static int HubBonus(CelestialBody b)
    {
        if (b == null) return 0;
        var d = DesignBalance.Current;
        int n = SurfaceBuildManager.CountOf(b, SurfaceBuildingType.LogisticsHub);
        return Mathf.Clamp(n * d.logisticsRangePerHub, 0, Mathf.Max(0, d.logisticsMaxBonus));
    }

    /// The seat's whole reach: HardRange plus the Logistics Hubs (which sit on top of the cap).
    public static int SeatRange(CelestialBody b) => HardRange(b) + HubBonus(b);

    /// A linked Power Node's reach.
    public static int NodeRange(CelestialBody b) => DesignBalance.Current.powerNodeRange + HubBonus(b);

    /// Makes power: what a Power Node may link to (the capitol and the colony base included — both are
    /// Reactors, SurfaceBuildingDatabase).
    public static bool IsProducer(SurfaceBuildingInfo info)
        => info != null && info.energyPerSec > 0f && info.powerRange > 0f;

    /// THE seat of government: the capitol, or the landed colony ship before it. One per world. Use
    /// IsAnchor for "do city limits radiate from this building as from a seat".
    public static bool IsSeat(SurfaceBuildingType t)
        => t == SurfaceBuildingType.PlanetCapitol || t == SurfaceBuildingType.ColonyShipBase;

    /// A secondary city seat the player founded: a City Center, or a Town placed from the Build tray.
    public static bool IsCitySeat(PlacedBuilding p)
        => p != null && (p.Type == SurfaceBuildingType.CityCenter || (p.Type == SurfaceBuildingType.Town && p.founded));

    /// The reach a building anchors as a seat, or -1 if it is not one (substations aside).
    public static int AnchorRange(CelestialBody b, PlacedBuilding p)
    {
        if (p == null) return -1;
        if (IsSeat(p.Type) || p.Type == SurfaceBuildingType.CityCenter) return SeatRange(b);
        if (p.Type == SurfaceBuildingType.Town && p.founded)
            return Mathf.Min(DesignBalance.Current.townRange, HardRange(b));
        return -1;
    }

    /// Does the city limit radiate from this building as from a seat (the seat, a City Center, a founded Town)?
    public static bool IsAnchor(PlacedBuilding p) => p != null && (IsSeat(p.Type) || IsCitySeat(p));

    public static bool Exempt(SurfaceBuildingType t)
        => IsSeat(t) || CityGrowth.IsSettlement(t) || t == SurfaceBuildingType.CityCenter
        || CityFreight.IsRoad(t) || t == SurfaceBuildingType.PowerNode;   // 2026-12-14: interstates too

    /// A substation's own reach: grown Cities and Towns, and the Power Node (its circle counts toward the
    /// limits only while it is linked — see Anchors). -1 for anything else. The Logistics Hub left this
    /// list on 2026-12-13: it widens the others instead (HubBonus).
    /// (A grown Town reached 1 tile of build range and lit 2 tiles of power; merged, it reaches 2.)
    static int ExtenderRange(CelestialBody b, SurfaceBuildingType t)
    {
        switch (t)
        {
            case SurfaceBuildingType.PowerNode: return NodeRange(b);
            case SurfaceBuildingType.City: return 2;
            case SurfaceBuildingType.Town: return 2;
            default: return -1;
        }
    }

    /// The reach in tiles this building carries the city limits (and its grid) out to, or -1 for none.
    /// `seat` is SeatRange and `hard` HardRange for this world (passed in so a rebuild computes them once).
    static int RangeOf(CelestialBody b, PlacedBuilding p, int seat, int hard)
    {
        if (p == null) return -1;
        if (IsSeat(p.Type) || p.Type == SurfaceBuildingType.CityCenter) return seat;
        if (p.Type == SurfaceBuildingType.Town && p.founded) return Mathf.Min(DesignBalance.Current.townRange, hard);
        // A Power Node's upgrades still buy reach: +1 tile of city limits per tier above the first.
        if (p.Type == SurfaceBuildingType.PowerNode) return ExtenderRange(b, p.Type) + Mathf.Max(0, p.level - 1);
        return ExtenderRange(b, p.Type);
    }

    /// Does this building carry city limits at all (a seat, a founded city, a substation, a Power Node)?
    public static bool CarriesLimits(PlacedBuilding p)
        => p != null && (IsAnchor(p) || p.Type == SurfaceBuildingType.PowerNode
                         || p.Type == SurfaceBuildingType.City || p.Type == SurfaceBuildingType.Town);

    /// The circle a building's reach covers: centre in cell units (cell (x, y) spans x..x+1) and radius.
    /// False when the building carries no city limits. Allocates (the footprint): call on rebuilds only.
    /// A Power Node's circle is returned whether or not it is linked — this answers "what would it
    /// cover" (PowerGrid lights it once the node is live); Anchors decides whether it is part of the limits.
    public static bool CircleOf(CelestialBody b, PlacedBuilding p, out Vector2 centre, out float radius)
    {
        centre = Vector2.zero; radius = 0f;
        if (p == null || !CarriesLimits(p)) return false;
        int range = RangeOf(b, p, SeatRange(b), HardRange(b));
        if (range < 0) return false;
        return CircleFor(p, range, out centre, out radius);
    }

    static bool CircleFor(PlacedBuilding p, int range, out Vector2 centre, out float radius)
    {
        centre = Vector2.zero; radius = 0f;
        var cells = SurfaceBuildingDatabase.Footprint(p);
        if (cells == null || cells.Count == 0) return false;
        int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;
        for (int i = 0; i < cells.Count; i++)
        {
            var c = cells[i];
            if (c.x < minX) minX = c.x;
            if (c.x > maxX) maxX = c.x;
            if (c.y < minY) minY = c.y;
            if (c.y > maxY) maxY = c.y;
        }
        centre = new Vector2((minX + maxX + 1) * 0.5f, (minY + maxY + 1) * 0.5f);
        float half = Mathf.Max(maxX - minX + 1, maxY - minY + 1) * 0.5f;
        radius = range + half;
        return true;
    }

    /// Every map cell whose centre lies inside the circle (longitude wraps; the poles clip).
    public static void AddCircleCells(CelestialBody b, Vector2 centre, float radius, HashSet<Vector2Int> into)
    {
        if (b == null || b.surface == null || into == null || radius <= 0f) return;
        int w = b.surface.width, h = b.surface.height;
        if (w <= 0 || h <= 0) return;
        float r2 = radius * radius;
        int x0 = Mathf.FloorToInt(centre.x - radius - 1f), x1 = Mathf.CeilToInt(centre.x + radius + 1f);
        int y0 = Mathf.Max(0, Mathf.FloorToInt(centre.y - radius - 1f)), y1 = Mathf.Min(h - 1, Mathf.CeilToInt(centre.y + radius + 1f));
        // Never walk more than one map width, or a circle wider than a small world would add cells twice
        // (harmless in a set, but pointless work).
        if (x1 - x0 >= w) x1 = x0 + w - 1;
        for (int y = y0; y <= y1; y++)
        {
            float dy = y + 0.5f - centre.y;
            for (int x = x0; x <= x1; x++)
            {
                int wx = ((x % w) + w) % w;
                float dx = WrapDx(wx + 0.5f - centre.x, w);
                if (dx * dx + dy * dy <= r2) into.Add(new Vector2Int(wx, y));
            }
        }
    }

    static float WrapDx(float dx, int w)
    {
        if (dx < 0f) dx = -dx;
        if (w > 0)
        {
            dx %= w;
            if (dx > w * 0.5f) dx = w - dx;
        }
        return dx;
    }

    static long Mix(long h, long v) { unchecked { return (h ^ v) * 1099511628211L; } }

    /// Everything the circles depend on, hashed without allocating.
    static long Signature(CelestialBody b, List<PlacedBuilding> all, int hard)
    {
        var d = DesignBalance.Current;
        long h = 1469598103934665603L;
        h = Mix(h, b.surface != null ? b.surface.width : 0);
        h = Mix(h, hard);
        h = Mix(h, HubBonus(b));
        h = Mix(h, d.townRange);
        h = Mix(h, d.powerNodeRange);
        h = Mix(h, d.nodeLinkReach);
        for (int i = 0; i < all.Count; i++)
        {
            var p = all[i];
            // Producers too: whether a node is linked depends on where the plants stand.
            if (p == null || !(CarriesLimits(p) || IsProducer(p.Info) || p.Type == SurfaceBuildingType.LogisticsHub)) continue;
            h = Mix(h, System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(p));
            h = Mix(h, p.type * 4L + (p.founded ? 1L : 0L));
            h = Mix(h, p.x); h = Mix(h, p.y); h = Mix(h, p.rotation); h = Mix(h, p.level);
            if (p.HasDrawnShape)
            {
                h = Mix(h, p.cellsX.Count);
                for (int k = 0; k < p.cellsX.Count; k++) h = Mix(h, p.cellsX[k] * 73856093L ^ p.cellsY[k] * 19349663L);
            }
        }
        return h;
    }

    static AnchorSet Anchors(CelestialBody b)
    {
        int frame = Time.frameCount;
        if (!sets.TryGetValue(b, out var s))
        {
            if (sets.Count > 512) sets.Clear();   // a replaced galaxy's worlds, mostly
            s = new AnchorSet();
            sets[b] = s;
        }
        if (s.frame == frame) return s;
        s.frame = frame;

        var all = SurfaceBuildManager.On(b);
        int hard = HardRange(b);
        long sig = Signature(b, all, hard);
        if (s.built && s.sig == sig)
        {
            // Demolished buildings' cached fits, now and then.
            if (s.fits.Count > all.Count * 2 + 64) s.fits.Clear();
            return s;
        }

        s.sig = sig;
        s.built = true;
        s.seat = false;
        s.width = b.surface != null ? b.surface.width : 0;
        s.list.Clear();
        s.fits.Clear();
        s.linked.Clear();
        s.wires.Clear();
        s.linkPoints.Clear();

        int seat = SeatRange(b);
        LinkNodes(b, all, s);

        for (int i = 0; i < all.Count; i++)
        {
            var p = all[i];
            if (p == null) continue;
            if (IsSeat(p.Type)) s.seat = true;
            // An unlinked node carries no limits: it is a pylon standing in the dark.
            if (p.Type == SurfaceBuildingType.PowerNode && !s.linked.Contains(p)) continue;
            int r = RangeOf(b, p, seat, hard);
            if (r < 0) continue;
            if (CircleFor(p, r, out var c, out float rad))
                s.list.Add(new Anchor { cx = c.x, cy = c.y, radius = rad });
        }
        return s;
    }

    // ============================================================================================
    // WHICH NODES ARE LINKED (2026-12-13)
    //
    // A breadth-first walk out from every building that makes power: a node within nodeLinkReach of a
    // producer's footprint, or of a node already linked, is linked. Distances are measured centre to centre
    // with the producer's half-size added, so "six tiles from the capitol" means from its edge, the same
    // way the circles are measured. Each link is recorded as a wire — node to the nearest thing that
    // linked it — which is what the power overlay draws.
    // ============================================================================================
    static void LinkNodes(CelestialBody b, List<PlacedBuilding> all, AnchorSet s)
    {
        float reach = DesignBalance.Current.nodeLinkReach;
        int seatRange = SeatRange(b), hard = HardRange(b);
        // Sources a node links to by DISTANCE: buildings that make power. (Not Logistics Hubs: a Hub has
        // no power of its own, and as a source it could hold up a node chain cut off from every plant.)
        var sources = new List<(PlacedBuilding p, Vector2 c, float half)>();
        // ...and the city's own circles (seats, City Centers, founded Towns, grown Cities): a node
        // standing anywhere inside the city limits is linked, so what carries power and what carries
        // limits is always the same set of pylons.
        var seeds = new List<(PlacedBuilding p, Vector2 c, float r)>();
        var nodes = new List<(PlacedBuilding p, Vector2 c)>();
        for (int i = 0; i < all.Count; i++)
        {
            var p = all[i];
            if (p == null || p.Info == null) continue;
            if (p.Type == SurfaceBuildingType.PowerNode)
            {
                if (CircleFor(p, 0, out var nc, out _)) nodes.Add((p, nc));
                continue;
            }
            if (IsProducer(p.Info) && CircleFor(p, 0, out var pc, out float half))
            {
                sources.Add((p, pc, half));
                s.linkPoints.Add(new Anchor { cx = pc.x, cy = pc.y, radius = reach + half });
            }
            // Only circles whose building makes power itself (the capitol, the colony base, a City
            // Center): a node must never be linked to something with no power behind it.
            int r = IsProducer(p.Info) ? RangeOf(b, p, seatRange, hard) : -1;
            if (r >= 0 && CircleFor(p, r, out var sc, out float srad))
            {
                seeds.Add((p, sc, srad));
                s.linkPoints.Add(new Anchor { cx = sc.x, cy = sc.y, radius = srad });
            }
        }
        if ((sources.Count == 0 && seeds.Count == 0) || nodes.Count == 0) return;

        var done = new bool[nodes.Count];
        var frontier = new Queue<int>();

        // First ring: nodes inside the limits, or within reach of a source. A wire to EVERY source in
        // reach (a node between two plants is fed by both); a node linked only by standing inside the
        // limits is wired to the circle's centre — the capitol, usually.
        for (int n = 0; n < nodes.Count; n++)
        {
            bool linked = false;
            for (int k = 0; k < sources.Count; k++)
            {
                if (Dist(nodes[n].c, sources[k].c, s.width) > reach + sources[k].half) continue;
                linked = true;
                s.wires.Add(new Wire { a = sources[k].c, b = nodes[n].c, from = sources[k].p, to = nodes[n].p, fromProducer = true });
            }
            if (!linked)
                for (int k = 0; k < seeds.Count; k++)
                {
                    if (Dist(nodes[n].c, seeds[k].c, s.width) > seeds[k].r) continue;
                    linked = true;
                    s.wires.Add(new Wire { a = seeds[k].c, b = nodes[n].c, from = seeds[k].p, to = nodes[n].p, fromProducer = true });
                    break;
                }
            if (!linked) continue;
            done[n] = true;
            frontier.Enqueue(n);
        }

        // Then outward, node to node.
        while (frontier.Count > 0)
        {
            int u = frontier.Dequeue();
            for (int n = 0; n < nodes.Count; n++)
            {
                if (done[n]) continue;
                if (Dist(nodes[n].c, nodes[u].c, s.width) > reach) continue;
                done[n] = true;
                frontier.Enqueue(n);
                s.wires.Add(new Wire { a = nodes[u].c, b = nodes[n].c, from = nodes[u].p, to = nodes[n].p, fromProducer = false });
            }
        }

        for (int n = 0; n < nodes.Count; n++)
            if (done[n])
            {
                s.linked.Add(nodes[n].p);
                s.linkPoints.Add(new Anchor { cx = nodes[n].c.x, cy = nodes[n].c.y, radius = reach });
            }

        // Node-to-node wires between linked nodes in reach that the walk did not need (a loop in the
        // chain): drawn too, so a ring of pylons reads as a ring.
        for (int i = 0; i < nodes.Count; i++)
        {
            if (!done[i]) continue;
            for (int j = i + 1; j < nodes.Count; j++)
            {
                if (!done[j] || Dist(nodes[i].c, nodes[j].c, s.width) > reach) continue;
                if (HasWire(s, nodes[i].p, nodes[j].p)) continue;
                s.wires.Add(new Wire { a = nodes[i].c, b = nodes[j].c, from = nodes[i].p, to = nodes[j].p, fromProducer = false });
            }
        }
    }

    static bool HasWire(AnchorSet s, PlacedBuilding x, PlacedBuilding y)
    {
        foreach (var w in s.wires)
            if ((w.from == x && w.to == y) || (w.from == y && w.to == x)) return true;
        return false;
    }

    static float Dist(Vector2 a, Vector2 c, int width)
    {
        float dx = WrapDx(a.x - c.x, width), dy = a.y - c.y;
        return Mathf.Sqrt(dx * dx + dy * dy);
    }

    /// Is this Power Node linked to power (and so carrying city limits)?
    public static bool NodeLinked(CelestialBody b, PlacedBuilding p)
        => b != null && p != null && Anchors(b).linked.Contains(p);

    /// The wires: producer → node and node → node, for every linked node. Read-only; do not keep.
    public static List<Wire> Links(CelestialBody b)
        => b == null ? new List<Wire>() : Anchors(b).wires;

    /// Could a Power Node stand on these cells and be linked? Within nodeLinkReach of a producer's
    /// footprint or of a linked node — the placement rule (PowerGrid.CanPlantNodeAt).
    public static bool NodeReachable(CelestialBody b, IEnumerable<Vector2Int> cells)
    {
        if (b == null || cells == null) return false;
        var s = Anchors(b);
        foreach (var c in cells)
        {
            float px = c.x + 0.5f, py = c.y + 0.5f;
            foreach (var a in s.linkPoints)
            {
                float dx = WrapDx(px - a.cx, s.width), dy = py - a.cy;
                if (dx * dx + dy * dy <= a.radius * a.radius) return true;
            }
        }
        return false;
    }

    /// Changes whenever the city limits on this world change shape (the overlay's repaint key).
    public static long LimitsSignature(CelestialBody b) => b == null ? 0L : Anchors(b).sig;

    /// Does this world have a seat (and so limits at all)?
    public static bool HasSeat(CelestialBody b)
    {
        if (b == null) return false;
        return Anchors(b).seat;
    }

    static float Signed(AnchorSet s, float px, float py)
    {
        float best = float.MaxValue;
        for (int i = 0; i < s.list.Count; i++)
        {
            var a = s.list[i];
            float dx = WrapDx(px - a.cx, s.width), dy = py - a.cy;
            float e = Mathf.Sqrt(dx * dx + dy * dy) - a.radius;
            if (e < best) best = e;
        }
        return best;
    }

    static float Frac(AnchorSet s, float px, float py)
    {
        float best = float.MaxValue;
        for (int i = 0; i < s.list.Count; i++)
        {
            var a = s.list[i];
            if (a.radius <= 0.0001f) continue;
            float dx = WrapDx(px - a.cx, s.width), dy = py - a.cy;
            float f = Mathf.Sqrt(dx * dx + dy * dy) / a.radius;
            if (f < best) best = f;
        }
        return best;
    }

    /// Signed distance, in tiles, from a point (cell units: a cell's centre is x + 0.5) to the edge of the
    /// union of every circle on this world: negative inside, positive outside, float.MaxValue with none.
    /// The overlay samples this per texel; the build gate asks it at cell centres.
    public static float SignedDistance(CelestialBody b, float px, float py)
        => b == null ? float.MaxValue : Signed(Anchors(b), px, py);

    /// Tiles past the nearest circle at this cell's centre (<= 0 = inside), float.MaxValue with none.
    public static float Excess(CelestialBody b, int x, int y) => SignedDistance(b, x + 0.5f, y + 0.5f);

    /// The cell rectangle that holds every circle of the city limits (plus the soft band and a margin),
    /// for searches that would otherwise scan the whole map (SurfaceBuildManager.FindSpot). False when
    /// there is no seat, or the limits cross the map's east-west seam — search everything then.
    public static bool LimitsBounds(CelestialBody b, out RectInt box)
    {
        box = default;
        if (b?.surface == null) return false;
        var s = Anchors(b);
        if (!s.seat || s.list.Count == 0) return false;
        float pad = DesignBalance.Current.softBand + 1f;
        float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
        foreach (var a in s.list)
        {
            x0 = Mathf.Min(x0, a.cx - a.radius - pad); x1 = Mathf.Max(x1, a.cx + a.radius + pad);
            y0 = Mathf.Min(y0, a.cy - a.radius - pad); y1 = Mathf.Max(y1, a.cy + a.radius + pad);
        }
        int ix0 = Mathf.FloorToInt(x0), ix1 = Mathf.CeilToInt(x1);
        if (ix0 < 0 || ix1 >= b.surface.width) return false;   // wraps the seam
        int iy0 = Mathf.Max(0, Mathf.FloorToInt(y0)), iy1 = Mathf.Min(b.surface.height - 1, Mathf.CeilToInt(y1));
        if (iy1 < iy0) return false;
        box = new RectInt(ix0, iy0, ix1 - ix0 + 1, iy1 - iy0 + 1);
        return true;
    }

    public static RangeZone ZoneAt(CelestialBody b, int x, int y)
    {
        if (b == null || GameMode.DevMode || !HasSeat(b)) return RangeZone.Unrestricted;
        float e = Excess(b, x, y);
        if (e <= 0f) return RangeZone.Inside;
        if (e <= DesignBalance.Current.softBand) return RangeZone.Soft;
        return RangeZone.Outside;
    }

    /// The per-cell gate, called from SurfaceBuildManager.CellBuildable.
    public static bool CellAllowed(CelestialBody b, SurfaceBuildingInfo info, int x, int y, out string why)
    {
        why = null;
        if (info == null || Exempt(info.type)) return true;
        if (ZoneAt(b, x, y) != RangeZone.Outside) return true;
        int soft = DesignBalance.Current.softBand;
        why = $"outside the city limits — power can't be carried this far ({SeatRange(b)} tiles from the capitol" +
              $"{(soft > 0 ? $", +{soft} at reduced output" : "")}). Plant a Power Node within " +
              $"{DesignBalance.Current.nodeLinkReach} tiles of power, build a Logistics Hub, research Power Transmission, " +
              "or found a new city (Town)";
        return false;
    }

    static Fit FitOf(AnchorSet s, PlacedBuilding p)
    {
        int tiles = p.HasDrawnShape ? p.cellsX.Count : -1;
        if (s.fits.TryGetValue(p, out var f) && f.x == p.x && f.y == p.y && f.rot == p.rotation && f.tiles == tiles)
            return f;
        f = new Fit { x = p.x, y = p.y, rot = p.rotation, tiles = tiles, excess = float.MaxValue, frac = float.MaxValue };
        var cells = SurfaceBuildingDatabase.Footprint(p);
        for (int i = 0; i < cells.Count; i++)
        {
            float px = cells[i].x + 0.5f, py = cells[i].y + 0.5f;
            float e = Signed(s, px, py);
            if (e < f.excess) f.excess = e;
            float fr = Frac(s, px, py);
            if (fr < f.frac) f.frac = fr;
        }
        s.fits[p] = f;
        return f;
    }

    /// Output multiplier for a standing building: the soft band's penalty. With no soft band (the default)
    /// there is none — a building outside the limits (an old save's square corner) keeps its output and
    /// pays the full edge transmission loss instead.
    public static float OutputMult(CelestialBody b, PlacedBuilding p)
    {
        if (b == null || p == null || Exempt(p.Type) || GameMode.DevMode || DesignBalance.Current.softBand <= 0) return 1f;
        var s = Anchors(b);
        if (!s.seat) return 1f;
        return FitOf(s, p).excess > 0f ? DesignBalance.Current.softOutputMult : 1f;
    }

    /// The cursor's words for a cell: null inside the limits, a warning in the soft band.
    public static string ZoneNote(CelestialBody b, SurfaceBuildingInfo info, int x, int y)
    {
        if (info == null || Exempt(info.type)) return null;
        switch (ZoneAt(b, x, y))
        {
            case RangeZone.Soft: return $"Just outside the city limits: output {DesignBalance.Current.softOutputMult * 100f:0}%";
            case RangeZone.Outside: return "Outside the city limits";
            default: return null;
        }
    }

    // ---- Transmission loss ----

    /// Power Transmission techs (SO_CIVIC1..4) this world's owner has: the player's, or a rival's own.
    public static int TransmissionTechs(CelestialBody b)
        => b == null || b.owner == null || b.owner == FactionManager.Player
            ? TechEffects.CivicTechs
            : FactionResearch.CivicPlanning(b.owner);

    /// What is left of the transmission loss after research: 1, then 0.8, 0.6 ... never below 0.
    public static float LossScale(CelestialBody b)
        => Mathf.Clamp01(1f - TransmissionTechs(b) * DesignBalance.Current.transmissionLossCutPerTech);

    /// The extra draw (0.18 = +18%) at this distance / radius from the serving circle.
    public static float LossForFraction(CelestialBody b, float frac)
    {
        var d = DesignBalance.Current;
        if (d.transmissionLossMax <= 0f || frac == float.MaxValue) return 0f;
        float start = Mathf.Clamp(d.transmissionLossStart, 0f, 0.99f);
        float t = Mathf.Clamp01((frac - start) / (1f - start));
        t = t * t * (3f - 2f * t);
        return d.transmissionLossMax * t * LossScale(b);
    }

    /// A standing building's transmission loss (extra draw fraction), judged at its nearest tile. 0 on a
    /// world with no city limits. Cached per building; allocation-free once cached.
    public static float TransmissionLoss(CelestialBody b, PlacedBuilding p)
    {
        if (b == null || p == null) return 0f;
        var s = Anchors(b);
        if (s.list.Count == 0) return 0f;
        return LossForFraction(b, FitOf(s, p).frac);
    }

    /// The transmission loss a building would pay on these cells (the placement preview's question).
    public static float TransmissionLossAt(CelestialBody b, IEnumerable<Vector2Int> cells)
    {
        if (b == null || cells == null) return 0f;
        var s = Anchors(b);
        if (s.list.Count == 0) return 0f;
        float best = float.MaxValue;
        foreach (var c in cells)
        {
            float fr = Frac(s, c.x + 0.5f, c.y + 0.5f);
            if (fr < best) best = fr;
        }
        return LossForFraction(b, best);
    }
}
