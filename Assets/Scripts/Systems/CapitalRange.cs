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
// OUTSIDE THE LIMITS — ALLOWED, AT A STEEPENING PENALTY (2026-12-14; replaces the 12-09 rule "refused
// outside the limits", and the soft band that went with it). Jacob: "Allow at -20%/tile, and the penalty
// should increase the further away you get from what is needed, to the point of non-function." Outline §4:
// "Outside range: -20% efficiency per grid beyond boundary (warnings given; building still allowed)".
//   * d = whole tiles past the nearest circle (TilesBeyond: ceil of Excess; a building is judged at its
//     NEAREST tile, FitOf). OutsideMult(d) = max(0, 1 - a*d - g*d*(d-1)) with a = outsideFirstTilePenalty
//     (0.20) and g = outsidePenaltyGrowth (0.05): 80% / 50% / 10% / 0% at 1 / 2 / 3 / 4 tiles, and 0 from
//     outsideZeroTiles (4) out regardless. OutputMult applies it to every output (SurfaceOutput.Run / Energy).
//   * The PLAYER may build there: nothing in the build gate refuses it any more. The placement panels say
//     the % and, at 0%, that the building will be non-functional — and a 0% placement needs a click on a
//     confirm button (PlanetViewWindow: AskPlace for fixed classes, "Build anyway" for drawn shapes).
//   * POWER: "what is needed" is the city's power. The limits ARE the grid's circles, so ground past them
//     is outside the power grid — no seat or node lights it. PowerGrid is not changed: a building out
//     there can still be fed by CONTACT with a powered neighbour (the hop rule), exactly like an old
//     save's corner building always was, and a linked Power Node whose circle reaches it pulls it back
//     inside the limits (no penalty at all). Cutting contact power as well would stack the 15% emergency
//     floor on top of this curve and make the first -20% tile meaningless, and would switch off old saves.
//   * The GAME does not build out there: SurfaceBuildManager.FindSpot and the founding-plant search ask
//     InsideLimits per cell, so rivals and auto-placement stay inside, as before.
//
// EXEMPT from the penalty: the seat itself, grown settlements (CityGrowth places them), new-city
// founders (Town, City Center — founding a city is how you build somewhere new), Roads (they connect
// cities) and Power Nodes (they link separate cities' grids). A world with no seat has no limits at all,
// and Dev Mode ignores them. A building already standing outside every circle (an old save's square
// corners) keeps standing and pays the same curve as a new one, plus the full edge transmission loss.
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
// ON A CUBE-SPHERE (2026-12-18, docs/cube-sphere-plan.md) the same circles are measured along the ball
// (great-circle distance in cells, SurfGrid.PointDistance) instead of on the flat lat/long map, so they
// cross face seams; the cells inside come from a flood out over SphereGrid.Step (SurfGrid.DiscAtPoint).
// Every lat/long answer is computed exactly as before.
//
// COST: the circles are rebuilt only when what they are a function of changes (Signature: the anchor
// buildings, the ranges, the map width) — checked at most once a frame per world, without allocating —
// and each building's distance to them is cached against the same signature (Fit).
// ============================================================================================
// 2026-12-14: Soft / Outside (refused) became Outside (allowed, reduced output) / NonFunctional (0%).
public enum RangeZone { Unrestricted, Inside, Outside, NonFunctional }

public static class CapitalRange
{
    struct Anchor { public float cx, cy, radius; public Vector3 dir; }   // dir: the centre on the ball (cube only)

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
        public PlanetSurface surf;   // the surface the circles were built on
        public bool cube;            // a cube-sphere grid: distances along the ball (see the header)
        public float cpr;            // cells per radian (cube)
        public List<Vector2Int> limitCells;   // cube: cells inside the limits + a margin (LimitsCells), lazily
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
        return CircleFor(b, p, range, out centre, out radius);
    }

    static bool CircleFor(CelestialBody b, PlacedBuilding p, int range, out Vector2 centre, out float radius)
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
        // A cube footprint that straddles faces (placement refuses one, but a converted old save may hold
        // one): its atlas box means nothing, so centre on the mean direction and size by the farthest cell.
        var surf = b?.surface;
        if (surf != null && SphereGrid.IsCube(surf) && !SurfGrid.OneFace(surf, cells))
        {
            Vector3 sum = Vector3.zero;
            for (int i = 0; i < cells.Count; i++)
                if (SphereGrid.Valid(surf, cells[i].x, cells[i].y)) sum += SphereGrid.CellDir(surf, cells[i].x, cells[i].y);
            if (sum.sqrMagnitude > 1e-8f)
            {
                centre = SphereGrid.GridPos(surf.width, surf.height, sum.normalized);
                float far = 0f;
                for (int i = 0; i < cells.Count; i++)
                    far = Mathf.Max(far, SurfGrid.PointDistance(surf, centre, new Vector2(cells[i].x + 0.5f, cells[i].y + 0.5f)));
                half = far + 0.5f;
            }
        }
        radius = range + half;
        return true;
    }

    /// Every map cell whose centre lies inside the circle (longitude wraps; the poles clip).
    public static void AddCircleCells(CelestialBody b, Vector2 centre, float radius, HashSet<Vector2Int> into)
    {
        if (b == null || b.surface == null || into == null || radius <= 0f) return;
        int w = b.surface.width, h = b.surface.height;
        if (w <= 0 || h <= 0) return;
        // A cube-sphere: the cells whose centres are within `radius` along the ball, across seams.
        if (SphereGrid.IsCube(b.surface)) { SurfGrid.DiscAtPoint(b.surface, centre, radius, into); return; }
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
        h = Mix(h, b.surface != null ? b.surface.height : 0);   // tells a cube-sphere from a lat/long grid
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
        s.surf = b.surface;
        s.cube = SphereGrid.IsCube(b.surface);
        s.cpr = s.cube ? SphereGrid.CellsPerRadian(b.surface) : 0f;
        s.limitCells = null;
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
            if (CircleFor(b, p, r, out var c, out float rad))
                s.list.Add(MakeAnchor(s, c.x, c.y, rad));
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
                if (CircleFor(b, p, 0, out var nc, out _)) nodes.Add((p, nc));
                continue;
            }
            if (IsProducer(p.Info) && CircleFor(b, p, 0, out var pc, out float half))
            {
                sources.Add((p, pc, half));
                s.linkPoints.Add(MakeAnchor(s, pc.x, pc.y, reach + half));
            }
            // Only circles whose building makes power itself (the capitol, the colony base, a City
            // Center): a node must never be linked to something with no power behind it.
            int r = IsProducer(p.Info) ? RangeOf(b, p, seatRange, hard) : -1;
            if (r >= 0 && CircleFor(b, p, r, out var sc, out float srad))
            {
                seeds.Add((p, sc, srad));
                s.linkPoints.Add(MakeAnchor(s, sc.x, sc.y, srad));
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
                if (Dist(s, nodes[n].c, sources[k].c) > reach + sources[k].half) continue;
                linked = true;
                s.wires.Add(new Wire { a = sources[k].c, b = nodes[n].c, from = sources[k].p, to = nodes[n].p, fromProducer = true });
            }
            if (!linked)
                for (int k = 0; k < seeds.Count; k++)
                {
                    if (Dist(s, nodes[n].c, seeds[k].c) > seeds[k].r) continue;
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
                if (Dist(s, nodes[n].c, nodes[u].c) > reach) continue;
                done[n] = true;
                frontier.Enqueue(n);
                s.wires.Add(new Wire { a = nodes[u].c, b = nodes[n].c, from = nodes[u].p, to = nodes[n].p, fromProducer = false });
            }
        }

        for (int n = 0; n < nodes.Count; n++)
            if (done[n])
            {
                s.linked.Add(nodes[n].p);
                s.linkPoints.Add(MakeAnchor(s, nodes[n].c.x, nodes[n].c.y, reach));
            }

        // Node-to-node wires between linked nodes in reach that the walk did not need (a loop in the
        // chain): drawn too, so a ring of pylons reads as a ring.
        for (int i = 0; i < nodes.Count; i++)
        {
            if (!done[i]) continue;
            for (int j = i + 1; j < nodes.Count; j++)
            {
                if (!done[j] || Dist(s, nodes[i].c, nodes[j].c) > reach) continue;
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

    /// Distance in tiles between two points (cell units): flat with longitude wrap on lat/long, along
    /// the ball on a cube-sphere.
    static float Dist(AnchorSet s, Vector2 a, Vector2 c)
    {
        if (s.cube) return SurfGrid.PointDistance(s.surf, a, c);
        float dx = WrapDx(a.x - c.x, s.width), dy = a.y - c.y;
        return Mathf.Sqrt(dx * dx + dy * dy);
    }

    static Anchor MakeAnchor(AnchorSet s, float cx, float cy, float radius)
        => new Anchor { cx = cx, cy = cy, radius = radius, dir = s.cube ? SurfGrid.PointDir(s.surf, cx, cy) : Vector3.zero };

    /// Distance in tiles from a query point to an anchor's centre. `q` is the query's direction on a cube
    /// (QueryDir, computed once per query), unused on lat/long.
    static float AnchorDist(AnchorSet s, in Anchor a, float px, float py, Vector3 q)
    {
        if (s.cube) return Mathf.Acos(Mathf.Clamp(Vector3.Dot(q, a.dir), -1f, 1f)) * s.cpr;
        float dx = WrapDx(px - a.cx, s.width), dy = py - a.cy;
        return Mathf.Sqrt(dx * dx + dy * dy);
    }

    static Vector3 QueryDir(AnchorSet s, float px, float py) => s.cube ? SurfGrid.PointDir(s.surf, px, py) : Vector3.zero;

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
            if (s.cube)
            {
                if (!SphereGrid.Valid(s.surf, c.x, c.y)) continue;
                var q = QueryDir(s, px, py);
                foreach (var a in s.linkPoints)
                    if (AnchorDist(s, a, px, py, q) <= a.radius) return true;
                continue;
            }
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
        var q = QueryDir(s, px, py);
        for (int i = 0; i < s.list.Count; i++)
        {
            var a = s.list[i];
            float e = AnchorDist(s, a, px, py, q) - a.radius;
            if (e < best) best = e;
        }
        return best;
    }

    static float Frac(AnchorSet s, float px, float py)
    {
        float best = float.MaxValue;
        var q = QueryDir(s, px, py);
        for (int i = 0; i < s.list.Count; i++)
        {
            var a = s.list[i];
            if (a.radius <= 0.0001f) continue;
            float f = AnchorDist(s, a, px, py, q) / a.radius;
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

    /// The cell rectangle that holds every circle of the city limits (plus a one-tile margin),
    /// for searches that would otherwise scan the whole map (SurfaceBuildManager.FindSpot). Its x range may
    /// cross the map's east-west seam (x < 0 or past the width): wrap x when reading it. False when there
    /// is no seat, or the limits span the whole width — search everything then.
    public static bool LimitsBounds(CelestialBody b, out RectInt box)
    {
        box = default;
        if (b?.surface == null) return false;
        var s = Anchors(b);
        if (!s.seat || s.list.Count == 0) return false;
        // A cube-sphere's circles cross face seams, so no atlas rectangle holds them: use LimitsCells.
        if (s.cube) return false;
        // Just the margin (2026-12-14: was softBand + 1). The game's own searches stay INSIDE the limits
        // even though the player may build past them (InsideLimits), so the box needs nothing more.
        float pad = 1f;
        float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
        foreach (var a in s.list)
        {
            x0 = Mathf.Min(x0, a.cx - a.radius - pad); x1 = Mathf.Max(x1, a.cx + a.radius + pad);
            y0 = Mathf.Min(y0, a.cy - a.radius - pad); y1 = Mathf.Max(y1, a.cy + a.radius + pad);
        }
        int ix0 = Mathf.FloorToInt(x0), ix1 = Mathf.CeilToInt(x1);
        // ACROSS THE SEAM (2026-12-15): the box may now run past x = 0 or x = width; the caller wraps x.
        // Refusing here sent a seam city's every search over the WHOLE map (~43,000 anchors on a 293-wide
        // world, per building type): the 200 ms-1 s Rival.BuildSearch spikes in the second play-test log.
        if (ix1 - ix0 + 1 >= b.surface.width) return false;   // the circles span the whole width
        int iy0 = Mathf.Max(0, Mathf.FloorToInt(y0)), iy1 = Mathf.Min(b.surface.height - 1, Mathf.CeilToInt(y1));
        if (iy1 < iy0) return false;
        box = new RectInt(ix0, iy0, ix1 - ix0 + 1, iy1 - iy0 + 1);
        return true;
    }

    /// CUBE-SPHERE counterpart of LimitsBounds: every cell within three tiles of the city limits (the union
    /// of the circles, each padded by three tiles, so a footprint's corner anchor is never missed), circle by circle in building order. Cached with the circles;
    /// read-only. Null when there is no seat. Works on lat/long too, but the old box search is kept there.
    public static List<Vector2Int> LimitsCells(CelestialBody b)
    {
        if (b?.surface == null) return null;
        var s = Anchors(b);
        if (!s.seat || s.list.Count == 0) return null;
        if (s.limitCells != null) return s.limitCells;
        var set = new HashSet<Vector2Int>();
        var list = new List<Vector2Int>();
        foreach (var a in s.list)
        {
            var tmp = new List<Vector2Int>();
            SurfGrid.DiscAtPoint(b.surface, new Vector2(a.cx, a.cy), a.radius + 3f, tmp);
            foreach (var c in tmp) if (set.Add(c)) list.Add(c);
        }
        s.limitCells = list;
        return list;
    }

    // ---- Outside the limits: the penalty curve (2026-12-14, see the header) ----

    /// Whole tiles past the limits for an Excess / FitOf distance: 0 inside (or on the edge), 1 for a
    /// cell whose centre is up to a tile past the circle, and so on. int.MaxValue with no circles.
    public static int TilesBeyond(float excess)
    {
        if (excess <= 0f) return 0;
        if (excess >= 1000000f) return int.MaxValue;
        return Mathf.CeilToInt(excess);
    }

    /// The output multiplier d tiles past the limits: 1 inside, then 0.80 / 0.50 / 0.10 / 0 with the
    /// defaults. DesignBalance.outsideFirstTilePenalty / outsidePenaltyGrowth / outsideZeroTiles.
    public static float OutsideMult(int d)
    {
        if (d <= 0) return 1f;
        var bal = DesignBalance.Current;
        if (bal.outsideZeroTiles > 0 && d >= bal.outsideZeroTiles) return 0f;
        if (d > 1000) return 0f;   // int.MaxValue (no circles) — and keeps the float maths small
        float fd = d;
        return Mathf.Clamp01(1f - bal.outsideFirstTilePenalty * fd - bal.outsidePenaltyGrowth * fd * (fd - 1f));
    }

    /// The first distance (tiles past the limits) at which output is 0 — the "non-functional from N
    /// tiles" the notes quote. -1 if the curve never gets there within 64 tiles (a sandbox set to 0s).
    public static int ZeroOutputTiles()
    {
        for (int d = 1; d <= 64; d++)
            if (OutsideMult(d) <= 0f) return d;
        return -1;
    }

    public static RangeZone ZoneAt(CelestialBody b, int x, int y)
    {
        if (b == null || GameMode.DevMode || !HasSeat(b)) return RangeZone.Unrestricted;
        float e = Excess(b, x, y);
        if (e <= 0f) return RangeZone.Inside;
        return OutsideMult(TilesBeyond(e)) > 0f ? RangeZone.Outside : RangeZone.NonFunctional;
    }

    /// For the GAME's own placements (rival colonies, founding plants, SurfaceBuildManager.FindSpot): may it
    /// put this class on this cell? Only inside the limits — a rival never builds at a penalty — unless the
    /// class is exempt, the world has no seat, or Dev Mode is on. The player's build gate no longer asks
    /// this (2026-12-14: outside is allowed for the player, at OutsideMult).
    public static bool InsideLimits(CelestialBody b, SurfaceBuildingInfo info, int x, int y)
    {
        if (info == null || Exempt(info.type)) return true;
        var z = ZoneAt(b, x, y);
        return z == RangeZone.Unrestricted || z == RangeZone.Inside;
    }

    // (CellAllowed — the per-cell refusal outside the limits SurfaceBuildManager.CellBuildable called — was
    // removed on 2026-12-14: nothing about the limits refuses a player's building any more.)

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

    /// Output multiplier for a standing building: OutsideMult of how far its NEAREST tile stands past the
    /// limits (2026-12-14; was the soft band's flat softOutputMult). 1 for exempt classes, in Dev Mode, and
    /// on a world with no seat. An old save's building outside the circles simply pays the curve.
    public static float OutputMult(CelestialBody b, PlacedBuilding p)
    {
        if (b == null || p == null || Exempt(p.Type) || GameMode.DevMode) return 1f;
        var s = Anchors(b);
        if (!s.seat || s.list.Count == 0) return 1f;
        return OutsideMult(TilesBeyond(FitOf(s, p).excess));
    }

    /// Tiles a standing building's nearest tile is past the limits (0 inside / exempt / no seat / Dev Mode).
    public static int TilesBeyond(CelestialBody b, PlacedBuilding p)
    {
        if (b == null || p == null || Exempt(p.Type) || GameMode.DevMode) return 0;
        var s = Anchors(b);
        if (!s.seat || s.list.Count == 0) return 0;
        return TilesBeyond(FitOf(s, p).excess);
    }

    /// What a building of this class would produce on these cells: judged, like a standing one, at the
    /// footprint's NEAREST tile. `beyond` = that tile's distance past the limits (0 inside).
    public static float OutputMultAt(CelestialBody b, SurfaceBuildingInfo info, IEnumerable<Vector2Int> cells, out int beyond)
    {
        beyond = 0;
        if (b == null || info == null || cells == null || Exempt(info.type) || GameMode.DevMode) return 1f;
        var s = Anchors(b);
        if (!s.seat || s.list.Count == 0) return 1f;
        float best = float.MaxValue;
        foreach (var c in cells)
        {
            float e = Signed(s, c.x + 0.5f, c.y + 0.5f);
            if (e < best) best = e;
        }
        if (best == float.MaxValue) return 1f;   // no cells
        beyond = TilesBeyond(best);
        return OutsideMult(beyond);
    }

    /// Would a building of this class on these cells be non-functional (0% output past the limits)? The
    /// placement UI asks for a confirmation when it would.
    public static bool NonFunctionalAt(CelestialBody b, SurfaceBuildingInfo info, IEnumerable<Vector2Int> cells)
        => OutputMultAt(b, info, cells, out int beyond) <= 0f && beyond > 0;

    /// The placement words for these cells: null inside the limits (or exempt), otherwise the % output,
    /// that it is outside the power grid, and — at 0% — that it will not work. Plain text (no colour tags);
    /// `nonFunctional` says which colour the caller should use.
    public static string OutsideNote(CelestialBody b, SurfaceBuildingInfo info, IEnumerable<Vector2Int> cells, out bool nonFunctional)
    {
        nonFunctional = false;
        float mult = OutputMultAt(b, info, cells, out int beyond);
        if (beyond <= 0) return null;
        int zero = ZeroOutputTiles();
        string tiles = beyond >= 1000 ? "far" : $"{beyond} tile{(beyond == 1 ? "" : "s")}";
        string rule = $"-{DesignBalance.Current.outsideFirstTilePenalty * 100f:0}% for the first tile, steeper each tile after" +
                      (zero > 0 ? $"; 0% from {zero} tiles out" : "");
        if (mult <= 0f)
        {
            nonFunctional = true;
            return $"Outside the city limits and the power grid ({tiles} out): output 0% — this building will be " +
                   $"NON-FUNCTIONAL here ({rule}). Extend the limits with a linked Power Node, or build closer.";
        }
        return $"Outside the city limits and the power grid ({tiles} out): output {mult * 100f:0}% ({rule}).";
    }

    /// The cursor's words for one cell (OutsideNote for a single tile).
    public static string ZoneNote(CelestialBody b, SurfaceBuildingInfo info, int x, int y)
        => OutsideNote(b, info, new[] { new Vector2Int(x, y) }, out _);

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
