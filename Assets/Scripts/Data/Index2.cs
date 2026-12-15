using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

// ============================================================================================
// INDEX 2.0 — every survey index read as a MULTIPLIER, x0.75 .. x1.25 in 0.05 steps (2026-12-14)
//
// Master Outline §7, verbatim: "Multipliers: 0.75–1.25 in 0.05 steps. 1.0 = exact base output. Colors:
// 1.0 white; >1 greener; <1 yellow → orange → red. Symbol left of number; multiples stack vertically ...
// Toggles appear only if the index currently exists. Re-checked against active (years-long) terraforming.
// Worlds may lack Mineral, Geothermal, Water, Solar, Weather, etc."
//
// WHAT CHANGED, AND WHAT DID NOT. SurfaceIndex still computes the same 0..1 score per tile from the same
// terrain field (that is what gives every world its character: where the seams, the plate lines, the
// storm belts and the farm belts are). What changed is what that score MEANS to a building:
//
//   before  output = authored rate x the footprint's average score (0.40 .. 1.00; 0.70 .. 1.00 for
//           minerals; 0.20 .. 1.00 for solar), anything under the index's floor yielding nothing.
//   now     output = authored rate x BASE x MULTIPLIER, where
//             MULTIPLIER = the footprint's average score mapped linearly from [floor .. 1.00] onto
//                          [x0.75 .. x1.25] and then SNAPPED to the nearest 0.05 ("average, then snap"),
//             BASE       = the old score at x1.00, i.e. the middle of the index's usable band:
//                          Mineral 0.85, Solar 0.60, every other index 0.70 (x DesignBalance.index2YieldScale).
//
// So a building on ground that reads x1.00 produces EXACTLY what a building on mid-band ground produced
// before ("1.0 = exact base output"), and the economy's average does not move. The extremes are what
// Index 2.0 compresses on purpose: the old 0.40-at-the-floor geothermal plant made 40% of its rate and
// the old 100% one made 100% — a 2.5x spread that made everything but the best few tiles not worth
// building on. Now the spread is 0.75 .. 1.25 (1.67x): ground still matters, a lot, but poor ground is a
// real option rather than a trap. Concretely, against the old numbers:
//
//                 at the floor        mid-band          the very best
//   Mineral       0.70 -> 0.64        0.85 -> 0.85      1.00 -> 1.06
//   Solar         0.20 -> 0.45        0.60 -> 0.60      1.00 -> 0.75
//   others        0.40 -> 0.53        0.70 -> 0.70      1.00 -> 0.88
//
// THE FLOOR STAYS, AS "ABSENT HERE". Under an index's floor there is no seam / no heat / no farmland at
// that tile: it is not drawn, it refuses placement, and it yields nothing, exactly as before. Index 2.0
// does not invent x0.50 ground — the multiplier range is for ground the index reaches. A footprint that
// somehow straddles dead tiles (Dev Mode, a rival, a terraform that dried the lake under a pump) averages
// them in as zeros, so its multiplier can fall under x0.75, down to x0 when the whole footprint is dead.
//
// STORED AS IT ALWAYS WAS. PlacedBuilding.efficiency keeps holding the footprint's average SCORE (0..1),
// as every save already does, and the multiplier is derived from it on read (SitingYield). No save format
// changes, no migration: an old save simply produces at Index 2.0 rates on load.
//
// COMPOSES WITH THE RACE GROUND MULTIPLIER BY MULTIPLYING. RaceResources.GroundMult (the owner race's take
// on the TERRAIN family under the footprint, +-35%) is applied at the consumers (SurfaceOutput, Carrying),
// this one inside PlacedBuilding.OutputMult. They read different things (the index score vs the tile's
// terrain type) and are never folded into each other, so the UI shows them as two lines (SiteText).
// ============================================================================================
public static class Index2
{
    public const float MinMult = 0.75f;
    public const float MaxMult = 1.25f;
    public const float StepSize = 0.05f;
    /// x0.75, x0.80 .. x1.25: eleven steps. The overlay bands and its legend are drawn one per step.
    public const int StepCount = 11;

    // ---- The mapping ---------------------------------------------------------------------------

    /// The multiplier for an index score before snapping. Linear from the index's floor (x0.75) to 1.00
    /// (x1.25); under the floor it falls in proportion toward 0 (only an AVERAGE that includes dead
    /// tiles can land there — a single tile under its floor is simply not index ground, see TileMult).
    public static float RawMult(SurfaceIndexKind k, float score)
    {
        if (k == SurfaceIndexKind.None) return 1f;
        if (score <= 0f) return 0f;
        float floor = SurfaceIndex.Floor(k);
        if (score < floor) return MinMult * score / Mathf.Max(0.0001f, floor);
        return Mathf.Lerp(MinMult, MaxMult, Mathf.InverseLerp(floor, 1f, score));
    }

    /// To the nearest 0.05, never above x1.25.
    public static float Snap(float m)
    {
        if (m <= 0f) return 0f;
        return Mathf.Clamp(Mathf.Round(m / StepSize) * StepSize, 0f, MaxMult);
    }

    /// The Index 2.0 multiplier for a score (a tile's, or a footprint's average): mapped, then snapped.
    public static float Mult(SurfaceIndexKind k, float score)
        => k == SurfaceIndexKind.None ? 1f : Snap(RawMult(k, score));

    /// One tile: its snapped multiplier, or 0 where the index does not reach it (under the floor).
    public static float TileMult(CelestialBody b, SurfaceIndexKind k, int x, int y)
    {
        if (k == SurfaceIndexKind.None) return 1f;
        float v = SurfaceIndex.Get(b, k, x, y);
        return v < SurfaceIndex.Floor(k) ? 0f : Mult(k, v);
    }

    /// Which of the eleven steps a multiplier is, 0 (x0.75) .. 10 (x1.25).
    public static int StepOf(float m) => Mathf.Clamp(Mathf.RoundToInt((m - MinMult) / StepSize), 0, StepCount - 1);

    /// The step as 0..1, for the overlay's colour ramps (SurfaceIndex.Band).
    public static float BandT(float m) => StepOf(m) / (float)(StepCount - 1);

    /// The footprint's average score — PlacedBuilding.efficiency. Dead tiles count as 0 (Productive).
    public static float FootprintScore(CelestialBody b, SurfaceIndexKind k, IEnumerable<Vector2Int> cells)
    {
        if (k == SurfaceIndexKind.None) return 1f;
        if (b?.surface == null || cells == null) return 0f;
        float sum = 0f; int n = 0;
        foreach (var c in cells) { sum += SurfaceIndex.Productive(k, SurfaceIndex.Get(b, k, c.x, c.y)); n++; }
        return n > 0 ? Mathf.Clamp01(sum / n) : 0f;
    }

    // ---- The yield ------------------------------------------------------------------------------

    /// What x1.00 produces for this index, as a fraction of the authored rate: the middle of the index's
    /// old usable band (Mineral 0.85, Solar 0.60, the rest 0.70) — see the header for why — times
    /// DesignBalance.index2YieldScale (1 = today's economy).
    public static float BaseYield(SurfaceIndexKind k)
    {
        if (k == SurfaceIndexKind.None) return 1f;
        var bal = DesignBalance.Current;
        float scale = bal != null ? Mathf.Max(0f, bal.index2YieldScale) : 1f;
        return 0.5f * (SurfaceIndex.Floor(k) + 1f) * scale;
    }

    /// What a building's SITING contributes to PlacedBuilding.OutputMult: base x multiplier for a
    /// building that reads an index, the stored efficiency (always 1) for one that does not.
    public static float SitingYield(SurfaceIndexKind k, float efficiency)
        => k == SurfaceIndexKind.None ? Mathf.Clamp01(efficiency) : BaseYield(k) * Mult(k, efficiency);

    // ---- Absent indexes ---------------------------------------------------------------------------

    /// Does this world HAVE this index — is any of its ground index ground at all? False on a world
    /// without it (SurfaceIndex.Present: no plates, no water, no biosphere, a gas giant) and on one whose
    /// best tile still falls under the floor (an airless world's "weather", a dim star's "sun"). The
    /// index's toggle is not offered there and nothing that reads it may be built.
    public static bool Exists(CelestialBody b, SurfaceIndexKind k)
        => b?.surface != null && k != SurfaceIndexKind.None && SurfaceIndex.Present(b, k)
           && SurfaceIndex.Best(b, k) >= SurfaceIndex.Floor(k);

    /// Why a world lacks an index, in a phrase ("no surface water anywhere").
    public static string AbsentReason(CelestialBody b, SurfaceIndexKind k)
    {
        if (b == null) return "no world";
        if (b.type == CelestialBodyType.GasGiant) return "a gas giant has no ground";
        switch (k)
        {
            case SurfaceIndexKind.Mineral:
                return "no seam anywhere on it reaches workable grade";
            case SurfaceIndexKind.Geothermal:
                return GeothermalMap.Active(b)
                    ? "its crust is too quiet — no ground is hot enough to tap"
                    : "no plates and no hotspots — cold, dead crust";
            case SurfaceIndexKind.Fertile:
                return b.biosphereActive
                    ? "no ground fertile enough to farm"
                    : "no biosphere — sterile ground grows nothing (seed one by terraforming)";
            case SurfaceIndexKind.Wind:
                return b.atmospheres < 0.3f
                    ? $"too little air for weather ({b.atmospheres:0.##} atmospheres)"
                    : "its air is too calm to harvest anywhere";
            case SurfaceIndexKind.Solar:
                return $"too far from its star, or under too much air ({b.atmospheres:0.#} atmospheres) — no ground gets enough sun";
            case SurfaceIndexKind.Water:
                return "no surface water anywhere (terraform water onto it and the Hydro Index appears)";
            default:
                return "nothing to read";
        }
    }

    /// "Geothermal is absent on this world: no plates and no hotspots — cold, dead crust".
    public static string AbsentText(CelestialBody b, SurfaceIndexKind k)
        => $"{SurfaceIndex.ShortName(k)} is absent on this world: {AbsentReason(b, k)}";

    /// The best multiplier anywhere on this world, or 0 when the index is absent.
    public static float BestMult(CelestialBody b, SurfaceIndexKind k)
    {
        if (b?.surface == null || k == SurfaceIndexKind.None) return 0f;
        float best = SurfaceIndex.Best(b, k);
        return best < SurfaceIndex.Floor(k) ? 0f : Mult(k, best);
    }

    // ---- Presentation -----------------------------------------------------------------------------

    /// The placement highlight's threshold: tiles at or above this are "best spots" (DesignBalance).
    public static float BestSpot
    {
        get
        {
            var bal = DesignBalance.Current;
            float v = bal != null ? bal.index2BestSpot : 1.15f;
            return Mathf.Clamp(v, MinMult, MaxMult);
        }
    }

    public static bool IsBestSpot(float m) => m >= BestSpot - 0.001f;

    static readonly Color Green = new Color(0.40f, 1.00f, 0.48f);
    static readonly Color Yellow = new Color(1.00f, 0.92f, 0.32f);
    static readonly Color Orange = new Color(1.00f, 0.60f, 0.18f);
    static readonly Color Red = new Color(1.00f, 0.28f, 0.22f);
    static readonly Color Dead = new Color(0.55f, 0.58f, 0.62f);

    /// Outline §7: x1.00 white; above it greener; below it yellow -> orange -> red.
    public static Color ColorOf(float m)
    {
        if (m <= 0f) return Dead;
        if (m > 1.0005f) return Color.Lerp(Color.white, Green, Mathf.InverseLerp(1f, MaxMult, m));
        if (m >= 0.9995f) return Color.white;
        if (m >= 0.95f) return Color.Lerp(Color.white, Yellow, Mathf.InverseLerp(1f, 0.95f, m));
        if (m >= 0.85f) return Color.Lerp(Yellow, Orange, Mathf.InverseLerp(0.95f, 0.85f, m));
        if (m >= MinMult) return Color.Lerp(Orange, Red, Mathf.InverseLerp(0.85f, MinMult, m));
        return Red;
    }

    // Cached hex per snapped step (and the two off-scale ends), because the per-tile numbers ask this for
    // every line of every cell of the block round the cursor.
    static string[] stepHex;
    static string deadHex, lowHex;

    /// ColorOf as an RRGGBB string, cached for the eleven steps.
    public static string HexOf(float m)
    {
        if (stepHex == null)
        {
            stepHex = new string[StepCount];
            for (int i = 0; i < StepCount; i++) stepHex[i] = ColorUtility.ToHtmlStringRGB(ColorOf(MinMult + i * StepSize));
            deadHex = ColorUtility.ToHtmlStringRGB(Dead);
            lowHex = ColorUtility.ToHtmlStringRGB(Red);
        }
        if (m <= 0f) return deadHex;
        if (m < MinMult - 0.001f) return lowHex;
        return stepHex[StepOf(m)];
    }

    /// "x1.15" (the multiplication sign, not the letter), or "none" for ground the index does not reach.
    public static string Format(float m) => m <= 0f ? "none" : "×" + m.ToString("0.00");

    /// Format in its outline colour, bold — the one way every readout prints a multiplier.
    public static string Rich(float m) => $"<color=#{HexOf(m)}><b>{Format(m)}</b></color>";

    /// A word for a multiplier: best spot / above base / base / below base / poor / none.
    public static string Label(float m)
    {
        if (m <= 0f) return "none";
        if (IsBestSpot(m)) return "best spot";
        if (m > 1.0005f) return "above base";
        if (m >= 0.9995f) return "base output";
        if (m >= 0.85f) return "below base";
        return "poor";
    }

    /// A standing building's siting in Index 2.0 terms: "Mineral x1.15 (best spot)", or `none` (the caller's
    /// own words) for a building that reads no index. Rich text.
    public static string Sited(PlacedBuilding p, string none = "full output")
    {
        var info = p?.Info;
        if (info == null || info.index == SurfaceIndexKind.None) return $"<color=#9FB4C8>{none}</color>";
        float m = Mult(info.index, p.efficiency);
        return $"{SurfaceIndex.ShortName(info.index)} {Rich(m)} <color=#9FB4C8>({Label(m)})</color>";
    }

    /// The placement readout's siting lines (2026-12-14 Index 2.0), each starting with a newline:
    ///   "Mineral x1.15 (best spot)"                       — the index multiplier this footprint would get
    ///   "Race ground +12% for Pyrothians"                 — RaceResources.GroundMultAt, a SEPARATE factor
    ///   "= x1.29 together (x1.15 index x 1.12 ground)"    — only when both apply, so nothing is counted twice
    /// Empty for a building that reads no index and makes nothing the ground scales.
    public static string SiteText(CelestialBody b, SurfaceBuildingInfo info, List<Vector2Int> cells, float score)
    {
        if (b == null || info == null) return "";
        var sb = new System.Text.StringBuilder();
        float m = 1f;
        if (info.index != SurfaceIndexKind.None)
        {
            if (!Exists(b, info.index) && !GameMode.DevMode)
                return $"\n<color=#FF7A6E>{AbsentText(b, info.index)}</color>";
            m = Mult(info.index, score);
            sb.Append($"\n<color=#8FD0FF>{SurfaceIndex.ShortName(info.index)}</color> {Rich(m)} " +
                      $"<size=10><color=#9FB4C8>({Label(m)}; ×1.00 = base output)</color></size>");
        }
        if (RaceResources.Produces(info))
        {
            float g = RaceResources.GroundMultAt(b, cells);
            if (Mathf.Abs(g - 1f) >= 0.005f)
            {
                int pct = Mathf.RoundToInt((g - 1f) * 100f);
                int sp = SpeciesManager.CurrentIndex;
                sb.Append($"\n<color=#9FB4C8>Race ground</color> <color=#{(g > 1f ? "5AD88C" : "FF7A6E")}><b>{(pct >= 0 ? "+" : "")}{pct}%</b></color>" +
                          $" <color=#{RacePalette.UiHex(sp)}>for {SpeciesDatabase.Get(sp).name}</color>");
                if (info.index != SurfaceIndexKind.None && m > 0f)
                    sb.Append($"\n<size=10><color=#9FB4C8>= ×{m * g:0.00} together (×{m:0.00} index × {g:0.00} ground)</color></size>");
            }
        }
        return sb.ToString();
    }

    // ---- Re-checked against terraforming ----------------------------------------------------------
    //
    // PlacedBuilding.efficiency used to be frozen at placement, on purpose: the old wording promised a
    // Solar Array would NOT improve when the air was thinned. Index 2.0 reverses that ("Re-checked against
    // active (years-long) terraforming"): a world's standing buildings are re-read from the ground they
    // stand on whenever that ground may have changed —
    //   * SurfaceIndex.InvalidateStats(b) marks the world (every terraform step that redraws tiles, a
    //     remodel, a reseed, an orbit move goes through it), and
    //   * a cheap stamp of the world-level facts the indexes read without an invalidation (air pressure,
    //     biosphere, tidal lock, world modifiers, the surface object) catches atmosphere and biosphere
    //     projects.
    // At most once per RecheckSeconds per world, and at most one world per frame, so a galaxy of worlds
    // marked at once (a load) spreads its re-reads over the following seconds instead of a stall. A world
    // first seen is stamped without a re-read: its saved efficiencies are already its ground's.
    // ============================================================================================

    const float RecheckSeconds = 3f;

    sealed class WorldStamp
    {
        public PlanetSurface surface;
        public float seed, atm, at = -999f;
        public bool bio, locked, dirty, seen;
        public int flags, type;

        public bool Drifted(CelestialBody b)
            => !ReferenceEquals(surface, b.surface) || seed != b.terrainSeed || Mathf.Abs(atm - b.atmospheres) >= 0.05f
               || bio != b.biosphereActive || locked != b.tidallyLocked || flags != b.worldModifierFlags || type != (int)b.type;

        public void Stamp(CelestialBody b)
        {
            surface = b.surface; seed = b.terrainSeed; atm = b.atmospheres; bio = b.biosphereActive;
            locked = b.tidallyLocked; flags = b.worldModifierFlags; type = (int)b.type; seen = true;
        }
    }

    static readonly ConditionalWeakTable<CelestialBody, WorldStamp> stamps = new ConditionalWeakTable<CelestialBody, WorldStamp>();
    static int budgetFrame = -1;

    /// Called by SurfaceIndex.InvalidateStats: this world's ground may have changed.
    public static void MarkDirty(CelestialBody b)
    {
        if (b == null) return;
        stamps.GetOrCreateValue(b).dirty = true;
    }

    /// Re-read the standing buildings' siting if this world's ground may have changed (ColonyManager's
    /// 1 s economy step calls this for every world). Cheap when nothing moved: one stamp comparison.
    public static void Recheck(CelestialBody b)
    {
        if (b?.surface == null || b.placedBuildings == null || b.placedBuildings.Count == 0) return;
        var s = stamps.GetOrCreateValue(b);
        if (!s.seen) { s.Stamp(b); s.dirty = false; return; }
        if (!s.dirty && !s.Drifted(b)) return;
        float now = Time.unscaledTime;
        if (now - s.at < RecheckSeconds) return;
        if (budgetFrame == Time.frameCount) return;
        budgetFrame = Time.frameCount;
        s.Stamp(b); s.dirty = false; s.at = now;
        Reread(b);
    }

    /// Every index building on this world re-scored from the ground under its footprint now. A world
    /// that has lost the index entirely (the lake drained, the biosphere died) reads 0 — it produces
    /// nothing until the index returns.
    public static void Reread(CelestialBody b)
    {
        if (b?.surface == null || b.placedBuildings == null) return;
        bool changed = false;
        int types = SurfaceBuildingDatabase.All.Length;
        foreach (var p in b.placedBuildings)
        {
            if (p == null || p.type < 0 || p.type >= types) continue;
            var k = p.Info.index;
            if (k == SurfaceIndexKind.None) continue;
            float score = Exists(b, k) || GameMode.DevMode ? FootprintScore(b, k, SurfaceBuildingDatabase.Footprint(p)) : 0f;
            if (Mathf.Abs(score - p.efficiency) > 0.0001f) { p.efficiency = score; changed = true; }
        }
        if (changed) PowerGrid.Invalidate();   // generation follows OutputMult; any cached totals go stale
    }
}
