using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// SUPPORT BUILDINGS — one model for the area-of-effect boosters (2026-12-09)
//
// "Similar to the Refinery for Mines, and Power Distribution for energy, there should be a buff
// building to Farmland. I want all these buildings to be researchable and they will have area of effect
// building buffs. They'll only effect the specific buildings they're aimed at."
//
// THREE FAMILIES, each a support class and the ONE set of buildings it boosts:
//   Refinery            -> Mine                              (Industry tab, tech I2 "Refineries")
//   Power Distribution  -> power plants (Electrical + makes energy; not the capitol/cities)
//                                                            (Electrical tab, tech PH_GRIDDIST "Switchyards")
//   Irrigation Hub      -> Farmland                          (Agriculture tab, tech AG_IRRIGATION "Irrigation Networks")
// A support boosts ONLY its own family's targets, and only those whose footprint overlaps its AREA.
//
// THE AREA (Chebyshev/square distance from the support's footprint; longitude wraps, the poles clip):
//   tier 0  a square of radius 1 (3x3 round a 1x1 building) — what you start with
//   tier 1..5  squares of radius 2..6                                     Support Reach I..V (5 = max)
// (2026-12-13: was a "plus" ring at tier 0 and radius = tier after; the player asked for every booster
// to start on a full 3x3 and for each research to add one tile of square range.)
// The REACH techs (SUP_REACH1..5) are SHARED by all three families: one line of research for "support
// networks", rather than fifteen near-identical nodes. Each family's own identity is its unlock tech.
//
// THE STRENGTH: +20% base, +5% per Support Efficiency tech (SUP_YIELD1..4, shared) -> +40% at most.
//
// STACKING: supports of one family DO NOT STACK. A target inside several areas takes the strongest one
// (a browned-out or damaged support counts at its running factor, as every synergy source does), so a
// mine ringed with refineries is no better than a mine beside one — the way to cover more is reach,
// not density. The result is one Part of SurfaceSynergy, under its +75% total cap.
//
// A support has to be RUNNING to help (its power factor x condition), except for power plants: a
// switchyard draws nothing, and the grid's generation must never depend on the grid.
//
// COST: who covers whom is memoised per world and rebuilt only when the world's buildings or the reach
// tier change (Signature) — or when PowerGrid.Invalidate clears it through SurfaceSynergy.Invalidate.
// The per-frame cost is one hash over the building list per world that is asked about.
//
// Nothing here is saved: coverage derives from what stands and what is researched.
// ============================================================================================
public static class SupportBuildings
{
    public const int MaxTier = 5;
    public const float BaseBonus = 0.20f;
    public const float BonusPerStrengthTech = 0.05f;

    /// Support Reach I..V: each moves every support's area one tier out (0 -> 5).
    public static readonly string[] ReachTechs = { "SUP_REACH1", "SUP_REACH2", "SUP_REACH3", "SUP_REACH4", "SUP_REACH5" };
    /// Support Efficiency I..IV: each adds BonusPerStrengthTech to every support's boost.
    public static readonly string[] StrengthTechs = { "SUP_YIELD1", "SUP_YIELD2", "SUP_YIELD3", "SUP_YIELD4" };

    public sealed class Family
    {
        public SurfaceBuildingType support;
        public string targetNoun;                                 // "Mines"
        public string label;                                      // the card's "+20% <label>"
        public SurfaceIndexKind index;                            // the area's colour; None = energy yellow
        public System.Func<SurfaceBuildingInfo, bool> target;
        public bool generators;                                   // targets make power: no running factor
    }

    static bool IsMine(SurfaceBuildingInfo i) => i.type == SurfaceBuildingType.Mine;
    static bool IsPlant(SurfaceBuildingInfo i) => i.category == SurfaceBuildingCategory.Electrical && i.energyPerSec > 0f;
    static bool IsFarm(SurfaceBuildingInfo i) => i.type == SurfaceBuildingType.Farm;

    public static readonly Family[] Families =
    {
        new Family { support = SurfaceBuildingType.Refinery, targetNoun = "Mines",
                     label = "smelted on site by a Refinery in reach", index = SurfaceIndexKind.Mineral, target = IsMine },
        new Family { support = SurfaceBuildingType.PowerDistribution, targetNoun = "power plants",
                     label = "switchyard: a Power Distribution hub in reach", index = SurfaceIndexKind.None, target = IsPlant,
                     generators = true },
        new Family { support = SurfaceBuildingType.IrrigationHub, targetNoun = "Farmland",
                     label = "watered by an Irrigation Hub in reach", index = SurfaceIndexKind.Fertile, target = IsFarm },
    };

    // ---- Who is what ------------------------------------------------------------------------------

    public static Family OfSupport(SurfaceBuildingType t)
    {
        for (int i = 0; i < Families.Length; i++) if (Families[i].support == t) return Families[i];
        return null;
    }

    public static Family OfTarget(SurfaceBuildingInfo info)
    {
        if (info == null) return null;
        for (int i = 0; i < Families.Length; i++) if (Families[i].target(info)) return Families[i];
        return null;
    }

    /// The family a class belongs to, as its support or as one of its targets. Null for everything else.
    public static Family Related(SurfaceBuildingType t)
    {
        var f = OfSupport(t);
        return f != null ? f : OfTarget(SurfaceBuildingDatabase.Get(t));
    }

    /// The family's colour at full strength (the index's outline colour; energy yellow for plants).
    public static Color Tint(Family f)
        => f == null ? Color.white
         : f.index != SurfaceIndexKind.None ? SurfaceIndex.Outline(f.index) : ResourceIcons.ColorOf(ResourceKind.Energy);

    // ---- Research ---------------------------------------------------------------------------------

    /// Has this world's OWNER researched it? The player's research for the player's worlds (and for
    /// unowned ones, which only the player's previews ask about), a rival's own for a rival's.
    static bool Has(CelestialBody b, string id)
    {
        if (b == null || b.owner == null || b.owner == FactionManager.Player) return TechManager.IsResearched(id);
        return FactionResearch.Has(b.owner, id);
    }

    /// 0..MaxTier: how far every support on this world reaches.
    public static int ReachTier(CelestialBody b)
    {
        int n = 0;
        for (int i = 0; i < ReachTechs.Length; i++) if (Has(b, ReachTechs[i])) n = i + 1;
        return Mathf.Clamp(n, 0, MaxTier);
    }

    /// The boost one running support gives a target on this world (0.20 .. 0.40).
    public static float Strength(CelestialBody b)
    {
        int n = 0;
        for (int i = 0; i < StrengthTechs.Length; i++) if (Has(b, StrengthTechs[i])) n++;
        return BaseBonus + BonusPerStrengthTech * n;
    }

    /// The square radius (Chebyshev, from the footprint) a support reaches at this tier: 1..MaxTier+1.
    public static int Radius(int tier) => Mathf.Clamp(tier, 0, MaxTier) + 1;

    /// "1 tile all round" / "3 tiles all round".
    public static string AreaWords(int tier)
    {
        int r = Radius(tier);
        return r == 1 ? "1 tile all round" : $"{r} tiles all round";
    }

    // ---- The area ---------------------------------------------------------------------------------

    /// Adds the area of a support whose footprint is `cells`, at this tier, INCLUDING the footprint
    /// itself. `wrap`: longitude wraps onto the map (the economy); false keeps raw coordinates (the
    /// placement ghost, drawn in unwrapped space). Rows past the poles are clipped either way.
    public static void AddArea(int w, int h, IReadOnlyList<Vector2Int> cells, int tier, bool wrap, HashSet<Vector2Int> into)
    {
        if (cells == null || into == null) return;
        int r = Radius(tier);
        // A CUBE-SPHERE (2026-12-18): the same square "r tiles all round", walked with SphereGrid.Offset
        // so it carries on round a face seam (turning with the frame). Nothing wraps or clips there.
        if (SphereGrid.IsCube(w, h))
        {
            for (int i = 0; i < cells.Count; i++)
            {
                var f = cells[i];
                if (f.x < 0 || f.y < 0 || f.x >= w || f.y >= h) continue;
                for (int dy = -r; dy <= r; dy++)
                    for (int dx = -r; dx <= r; dx++)
                        if (SphereGrid.Offset(w, h, f.x, f.y, dx, dy, out int nx, out int ny))
                            into.Add(new Vector2Int(nx, ny));
            }
            return;
        }
        for (int i = 0; i < cells.Count; i++)
        {
            var f = cells[i];
            for (int dy = -r; dy <= r; dy++)
                for (int dx = -r; dx <= r; dx++)
                    Put(f.x + dx, f.y + dy, w, h, wrap, into);
        }
    }

    static void Put(int x, int y, int w, int h, bool wrap, HashSet<Vector2Int> into)
    {
        if (y < 0 || y >= h) return;
        if (wrap && w > 0) x = ((x % w) + w) % w;
        into.Add(new Vector2Int(x, y));
    }

    // ---- Coverage, memoised per world -------------------------------------------------------------

    sealed class Cover
    {
        public long sig;
        public int checkedFrame = -1;
        public readonly Dictionary<PlacedBuilding, List<PlacedBuilding>> coveredBy = new Dictionary<PlacedBuilding, List<PlacedBuilding>>();
        public readonly Dictionary<PlacedBuilding, List<PlacedBuilding>> covers = new Dictionary<PlacedBuilding, List<PlacedBuilding>>();
    }

    static readonly Dictionary<CelestialBody, Cover> cache = new Dictionary<CelestialBody, Cover>();
    static readonly HashSet<Vector2Int> scratchCells = new HashSet<Vector2Int>();
    static readonly HashSet<PlacedBuilding> scratchSeen = new HashSet<PlacedBuilding>();
    static readonly List<PlacedBuilding> noBuildings = new List<PlacedBuilding>();

    /// Forget every world's coverage (SurfaceSynergy.Invalidate, on every map mutation).
    public static void Invalidate() => cache.Clear();

    static Cover CoverOf(CelestialBody b)
    {
        if (b == null || b.surface == null) return null;
        int frame = Time.frameCount;
        cache.TryGetValue(b, out var c);
        if (c != null && c.checkedFrame == frame) return c;
        var all = SurfaceBuildManager.On(b);
        long sig = Signature(b, all);
        if (c == null || c.sig != sig)
        {
            c = Build(b, all, sig);
            cache[b] = c;
        }
        c.checkedFrame = frame;
        return c;
    }

    static long Mix(long h, long v) { unchecked { return (h ^ v) * 1099511628211L; } }

    /// What coverage depends on, hashed without allocating: the records, their types, places and drawn
    /// cells, and the reach tier.
    static long Signature(CelestialBody b, List<PlacedBuilding> all)
    {
        long h = 1469598103934665603L;
        h = Mix(h, b.surface.width); h = Mix(h, b.surface.height);
        h = Mix(h, ReachTier(b));
        h = Mix(h, all != null ? all.Count : 0);
        if (all == null) return h;
        for (int i = 0; i < all.Count; i++)
        {
            var p = all[i];
            if (p == null) { h = Mix(h, -1); continue; }
            h = Mix(h, System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(p));
            h = Mix(h, p.type); h = Mix(h, p.x); h = Mix(h, p.y); h = Mix(h, p.rotation);
            if (p.HasDrawnShape)
            {
                h = Mix(h, p.cellsX.Count);
                for (int k = 0; k < p.cellsX.Count; k++) h = Mix(h, p.cellsX[k] * 73856093L ^ p.cellsY[k] * 19349663L);
            }
        }
        return h;
    }

    static Cover Build(CelestialBody b, List<PlacedBuilding> all, long sig)
    {
        var c = new Cover { sig = sig };
        if (all == null) return c;
        int tier = ReachTier(b);
        int w = b.surface.width, h = b.surface.height;
        for (int i = 0; i < all.Count; i++)
        {
            var s = all[i];
            if (s == null || s.Info == null) continue;
            var fam = OfSupport(s.Type);
            if (fam == null) continue;
            scratchCells.Clear();
            scratchSeen.Clear();
            AddArea(w, h, SurfaceBuildingDatabase.Footprint(s), tier, true, scratchCells);
            List<PlacedBuilding> list = null;
            foreach (var cell in scratchCells)
            {
                var q = PowerGrid.OwnerAt(b, cell);
                if (q == null || q == s || q.Info == null || !fam.target(q.Info) || !scratchSeen.Add(q)) continue;
                if (list == null) list = new List<PlacedBuilding>();
                list.Add(q);
                if (!c.coveredBy.TryGetValue(q, out var by)) { by = new List<PlacedBuilding>(); c.coveredBy[q] = by; }
                by.Add(s);
            }
            if (list != null) c.covers[s] = list;
        }
        scratchCells.Clear();
        scratchSeen.Clear();
        return c;
    }

    /// The support's contribution to one target, from a source standing at its current running factor.
    static float From(CelestialBody b, Family fam, PlacedBuilding src, float strength)
    {
        float run = fam.generators ? 1f : PowerGrid.PowerFactor(b, src) * Mathf.Clamp01(src.health);
        return strength * run;
    }

    /// The boost this building gets from the supports whose area it is in: the STRONGEST one only
    /// (supports of a family do not stack). 0 when none reach it. Read by SurfaceSynergy.Collect.
    public static float BestFor(CelestialBody b, PlacedBuilding p, out PlacedBuilding from)
    {
        from = null;
        if (b == null || p == null || p.Info == null) return 0f;
        var fam = OfTarget(p.Info);
        if (fam == null) return 0f;
        var c = CoverOf(b);
        if (c == null || !c.coveredBy.TryGetValue(p, out var by)) return 0f;
        float strength = Strength(b), best = 0f;
        for (int i = 0; i < by.Count; i++)
        {
            float v = From(b, fam, by[i], strength);
            if (v > best) { best = v; from = by[i]; }
        }
        return best;
    }

    /// The card's words for a support part.
    public static string LabelFor(PlacedBuilding src)
    {
        var fam = src != null ? OfSupport(src.Type) : null;
        return fam != null ? fam.label : "a support building in reach";
    }

    /// Every target in this support's area (whether or not it is the strongest support there). Cached;
    /// do not modify.
    public static IReadOnlyList<PlacedBuilding> TargetsOf(CelestialBody b, PlacedBuilding s)
    {
        if (s == null) return noBuildings;
        var c = CoverOf(b);
        return c != null && c.covers.TryGetValue(s, out var list) ? list : (IReadOnlyList<PlacedBuilding>)noBuildings;
    }

    // ---- The placement ghost ----------------------------------------------------------------------

    /// What a TARGET in hand would get at these cells: the strongest standing support of its family whose
    /// area overlaps them. Allocates nothing; the callers are throttled UI readouts.
    public static float PreviewGets(CelestialBody b, SurfaceBuildingInfo info, ICollection<Vector2Int> cells,
                                    PlacedBuilding extending, out PlacedBuilding from)
    {
        from = null;
        var fam = OfTarget(info);
        if (fam == null || b == null || b.surface == null || cells == null) return 0f;
        // Extending a standing target: whatever already covers it still does.
        float best = extending != null ? BestFor(b, extending, out from) : 0f;
        int tier = ReachTier(b);
        float strength = Strength(b);
        int w = b.surface.width, h = b.surface.height;
        var all = SurfaceBuildManager.On(b);
        for (int i = 0; i < all.Count; i++)
        {
            var s = all[i];
            if (s == null || s.Type != fam.support) continue;
            scratchCells.Clear();
            AddArea(w, h, SurfaceBuildingDatabase.Footprint(s), tier, true, scratchCells);
            bool hit = false;
            // The ghost's cells may run past the seam unwrapped (Footprint(t, x, y, rot)); the area is wrapped.
            // (SphereGrid.WrapX: the old wrap on lat/long, unchanged on a cube, which has none.)
            foreach (var c in cells)
                if (scratchCells.Contains(w > 0 ? new Vector2Int(SphereGrid.WrapX(w, h, c.x), c.y) : c)) { hit = true; break; }
            if (!hit) continue;
            float v = From(b, fam, s, strength);
            if (v > best) { best = v; from = s; }
        }
        scratchCells.Clear();
        return best;
    }

    /// What a SUPPORT in hand would cover at these cells: the distinct standing targets of its family in
    /// the area (the piece it extends included). Returns how many were added to `into`.
    public static int PreviewGives(CelestialBody b, SurfaceBuildingInfo info, IEnumerable<Vector2Int> cells,
                                   PlacedBuilding extending, List<PlacedBuilding> into)
    {
        var fam = info != null ? OfSupport(info.type) : null;
        if (fam == null || b == null || b.surface == null || cells == null || into == null) return 0;
        var foot = new List<Vector2Int>(cells);
        if (extending != null) foot.AddRange(SurfaceBuildingDatabase.Footprint(extending));
        var area = new HashSet<Vector2Int>();
        AddArea(b.surface.width, b.surface.height, foot, ReachTier(b), true, area);
        int n = 0;
        foreach (var c in area)
        {
            var q = PowerGrid.OwnerAt(b, c);
            if (q == null || q == extending || q.Info == null || !fam.target(q.Info) || into.Contains(q)) continue;
            into.Add(q);
            n++;
        }
        return n;
    }

    // ---- Words --------------------------------------------------------------------------------------

    /// The role line for a support or a target class (Industry.RoleLine, the card and the ghost). Null
    /// for anything else. Quotes the PLAYER's research — this is what the player is about to build.
    public static string RoleLine(SurfaceBuildingInfo info)
    {
        if (info == null) return null;
        int tier = ReachTier(null);
        float pct = Strength(null) * 100f;
        var own = OfSupport(info.type);
        if (own != null)
            return $"<color=#C9A94D>Boosts {own.targetNoun} within {AreaWords(tier)}: +{pct:0}% (the strongest support counts; they do not stack).</color>";
        var fam = OfTarget(info);
        if (fam != null)
        {
            var sup = SurfaceBuildingDatabase.Get(fam.support);
            return $"<color=#C9A94D>Inside a {(sup != null ? sup.name : "support")}'s area: +{pct:0}%.</color>";
        }
        return null;
    }

    /// The tray card's extra "Gives" item for a support class, or null.
    public static string TrayGain(SurfaceBuildingInfo info)
    {
        var fam = info != null ? OfSupport(info.type) : null;
        if (fam == null) return null;
        return $"<color=#8FD0FF>+{Strength(null) * 100f:0}% {fam.targetNoun}</color> <size=10><color=#7E8B9C>within {AreaWords(ReachTier(null))}</color></size>";
    }
}
