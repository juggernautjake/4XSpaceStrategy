using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// CAPITAL RANGE (2026-12-08 outline §2) — growth radiates from capitals
//
// A world's seat of government (the capitol, or the colony ship base before it) defines a HARD build
// range: DesignBalance.capitalRange tiles (6), +1 per Civic Planning tech (I-IV), +3 with a Planetary
// Administration on the world — never more than DesignBalance.capitalRangeCap (10). Distance is Chebyshev
// (a square around the seat's footprint), measured from the nearest cell of the seat — the same "from any
// cell of its own footprint" rule power reach uses.
//
// NEW CITIES (2026-12-09): a City Center (placed with its tech, or a Town upgraded) anchors the same hard
// range as the seat, and a player-FOUNDED Town (PlacedBuilding.founded) anchors DesignBalance.townRange (3).
// They are not THE seat (IsSeat stays "the one seat of government": capital storage, the capital city in
// CityLogistics); IsAnchor/AnchorRange are the "range radiates from here" questions.
//
// EXTENDERS: a Logistics Hub reaches DesignBalance.extenderRange (3) from its own footprint, and grown
// Towns / Cities reach 1 / 2 — civic buildings carry the range outward. A hub must itself stand in range,
// so the range grows outward one hub at a time.
//
// THE SOFT BAND: DesignBalance.softBand tiles past the hard range are buildable at a price — output there
// runs at softOutputMult (80%) — and the cursor says so. 0 by default since 2026-12-09 (the player was
// seeing 6 + 2 = 8 and asked for 6); kept so the sandbox can turn it back on. Past it nothing may be built.
//
// EXEMPT: the seat itself (founding, landing — there is no range before it exists), grown settlements
// (CityGrowth places them), new-city founders (Town, City Center — founding a city is how you build
// somewhere new), Roads (they connect cities, which are by definition far apart) and Power Nodes (the
// outline: "power nodes only link separate city power grids"). A world with no seat has no range at all,
// and Dev Mode ignores it.
// ============================================================================================
public enum RangeZone { Unrestricted, Inside, Soft, Outside }

public static class CapitalRange
{
    struct Anchor { public List<Vector2Int> cells; public int range; }

    // Memoised per world per frame: the placement cursor and every output readout ask, many times a frame.
    static readonly Dictionary<CelestialBody, List<Anchor>> memo = new Dictionary<CelestialBody, List<Anchor>>();
    static readonly Dictionary<CelestialBody, bool> seatMemo = new Dictionary<CelestialBody, bool>();
    static readonly Dictionary<PlacedBuilding, float> multMemo = new Dictionary<PlacedBuilding, float>();
    static int memoFrame = -1;

    public static int HardRange(CelestialBody b)
    {
        // Each empire's OWN Civic Planning: the player's research used to widen every rival's range too.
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

    /// THE seat of government: the capitol, or the landed colony ship before it. One per world. Use
    /// IsAnchor for "does build range radiate from this building".
    public static bool IsSeat(SurfaceBuildingType t)
        => t == SurfaceBuildingType.PlanetCapitol || t == SurfaceBuildingType.ColonyShipBase;

    /// A secondary city seat the player founded: a City Center, or a Town placed from the Build tray.
    public static bool IsCitySeat(PlacedBuilding p)
        => p != null && (p.Type == SurfaceBuildingType.CityCenter || (p.Type == SurfaceBuildingType.Town && p.founded));

    /// The hard range a building anchors on its own, or -1 if it anchors none (extenders aside).
    public static int AnchorRange(CelestialBody b, PlacedBuilding p)
    {
        if (p == null) return -1;
        if (IsSeat(p.Type) || p.Type == SurfaceBuildingType.CityCenter) return HardRange(b);
        if (p.Type == SurfaceBuildingType.Town && p.founded)
            return Mathf.Min(DesignBalance.Current.townRange, HardRange(b));
        return -1;
    }

    /// Does build range radiate from this building as from a seat (the seat, a City Center, a founded Town)?
    public static bool IsAnchor(PlacedBuilding p) => p != null && (IsSeat(p.Type) || IsCitySeat(p));

    public static bool Exempt(SurfaceBuildingType t)
        => IsSeat(t) || CityGrowth.IsSettlement(t) || t == SurfaceBuildingType.CityCenter
        || t == SurfaceBuildingType.Road || t == SurfaceBuildingType.PowerNode;

    static int ExtenderRange(SurfaceBuildingType t)
    {
        switch (t)
        {
            case SurfaceBuildingType.LogisticsHub: return DesignBalance.Current.extenderRange;
            case SurfaceBuildingType.City: return 2;
            case SurfaceBuildingType.Town: return 1;
            default: return -1;
        }
    }

    static List<Anchor> Anchors(CelestialBody b)
    {
        if (memoFrame != Time.frameCount) { memo.Clear(); seatMemo.Clear(); multMemo.Clear(); memoFrame = Time.frameCount; }
        if (memo.TryGetValue(b, out var list)) return list;
        list = new List<Anchor>();
        int hard = HardRange(b);
        bool seat = false;
        foreach (var p in SurfaceBuildManager.On(b))
        {
            if (p == null) continue;
            if (IsSeat(p.Type)) seat = true;
            int r = IsSeat(p.Type) ? hard : IsCitySeat(p) ? AnchorRange(b, p) : ExtenderRange(p.Type);
            if (r < 0) continue;
            list.Add(new Anchor { cells = SurfaceBuildingDatabase.Footprint(p), range = r });
        }
        memo[b] = list;
        seatMemo[b] = seat;
        return list;
    }

    /// Does this world have a seat (and so a range at all)?
    public static bool HasSeat(CelestialBody b)
    {
        if (b == null) return false;
        Anchors(b);
        return seatMemo.TryGetValue(b, out bool s) && s;
    }

    /// Tiles past the nearest anchor's range (<= 0 = inside), or int.MaxValue with no anchors.
    public static int Excess(CelestialBody b, int x, int y)
    {
        int best = int.MaxValue;
        foreach (var a in Anchors(b))
        {
            if (a.cells == null) continue;
            int d = int.MaxValue;
            foreach (var c in a.cells)
            {
                int cd = Mathf.Max(Mathf.Abs(c.x - x), Mathf.Abs(c.y - y));
                if (cd < d) d = cd;
            }
            int e = d - a.range;
            if (e < best) best = e;
        }
        return best;
    }

    public static RangeZone ZoneAt(CelestialBody b, int x, int y)
    {
        if (b == null || GameMode.DevMode || !HasSeat(b)) return RangeZone.Unrestricted;
        int e = Excess(b, x, y);
        if (e <= 0) return RangeZone.Inside;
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
        why = $"outside capital range ({HardRange(b)} tiles from the capitol{(soft > 0 ? $", +{soft} at reduced output" : "")}) — " +
              "research Civic Planning, build a Logistics Hub nearer, or found a new city (Town)";
        return false;
    }

    /// Output multiplier for a standing building: the soft band's penalty, judged at its nearest cell.
    public static float OutputMult(CelestialBody b, PlacedBuilding p)
    {
        if (b == null || p == null || Exempt(p.Type) || GameMode.DevMode || !HasSeat(b)) return 1f;
        // Memoised per frame (cleared with the anchors in Anchors): the output formulas ask several times
        // per building per frame, and this walks footprint x anchors.
        if (multMemo.TryGetValue(p, out float cached)) return cached;
        int best = int.MaxValue;
        foreach (var c in SurfaceBuildingDatabase.Footprint(p))
        {
            int e = Excess(b, c.x, c.y);
            if (e < best) best = e;
        }
        float mult = best > 0 ? DesignBalance.Current.softOutputMult : 1f;
        multMemo[p] = mult;
        return mult;
    }

    /// The cursor's words for a cell: null inside range, a warning in the soft band.
    public static string ZoneNote(CelestialBody b, SurfaceBuildingInfo info, int x, int y)
    {
        if (info == null || Exempt(info.type)) return null;
        switch (ZoneAt(b, x, y))
        {
            case RangeZone.Soft: return $"Just outside capital range: output {DesignBalance.Current.softOutputMult * 100f:0}%";
            case RangeZone.Outside: return "Outside capital range";
            default: return null;
        }
    }
}
