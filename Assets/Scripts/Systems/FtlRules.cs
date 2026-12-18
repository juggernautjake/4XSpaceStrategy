using System.Collections.Generic;
using System.Text;
using UnityEngine;

// ============================================================================================
// FTL METHODS AND DRIVES (2026-12-10, rewritten the same day — replaces the class ladder of ac212df)
//
// "All ships should be allowed to use Sublight propulsion to leave their solar system ... FTL is just a
// quicker traversal method." Nothing is ever stranded: a trip between the stars without FTL is SUBLIGHT,
// drastically slower outside a system (FtlTravel.SublightDays). FTL methods are faster ways across:
//
//   Hyperlane  (PH_FTL_LANE)  — a HYPER DRIVE along charted hyperlanes only (Hyperlanes.cs: a fixed lane
//                               graph between nearby stars; each route must be researched (RouteResearch)
//                               or scanned by Survey Scopes before it can be used)
//   Jump       (PH_FTL_JUMP)  — a JUMP DRIVE: charge, then teleport to any point within jump range
//   Warp       (PH_FTL_WARP)  — WARP COILS: charge (bigger cores charge faster), then a very fast straight
//                               line that cannot change course until it drops out
//   Wormhole   (PH_FTL_WORM)  — no drive: Wormhole Gates built by Construction Ships (hooks in FtlTravel)
//   Fling      (PH_FTL_FLING) — no drive: Fling Beacons built by Construction Ships (hooks in FtlTravel)
//
// THE EMPIRE starts with the method picked at game setup (EmpireStart.Ftl); the others are mid- to late-game
// Physics techs (TechContent). PH_FTLD2..5 (ids kept) are FTL II..V: upgrades that apply to every method you
// own — more drive rating per tile, longer jumps, shorter charges, faster lanes and warp (DesignBalance lists,
// indexed by level).
//
// DRIVES (ShipComponents, ComponentDef.ftlDrive = rating per tile, ftlMethod = which method): Hyper Drive,
// Jump Drive, Warp Coil. Offered in the designer for the methods the empire owns, on every hull but the
// hangar-sized Fighter / Bomber squadrons (ShipComponents.AllowedOn). The ac212df "FTL Drive" / "Compact FTL
// Drive" (ids ftl_drive / ftl_drive_compact) still load: they are LEGACY UNIVERSAL drives (ftlMethod Sublight)
// whose rating counts for every drive method; they are no longer offered for new designs, and the STANDARD
// designs have theirs converted to the empire's primary drive on load (ShipDesignLibrary.ConvertLegacyDrives).
//
// EFFICIENCY: a design needs drive RATING DriveNeeded(size) = max(1, ceil(size x ftlDrivePerSize)) — bigger
// hulls need more drive tiles. (2026-12-14: `size` is the design's WEIGHTED size, ShipDesign.WeightedSize, so the
// hulls the Master Outline grew — Destroyer .. Titan — need the drive they needed at their old size.) Efficiency = rating x RatingMult(level) / needed, capped at 1. Below
// ftlMinEfficiency (50%) the method can't be used; between, charges take longer (/ eff), jumps reach less
// (x eff) and lanes / warp are slower (x eff). Catalogue ships and grandfathered ships (saves from before
// FTL rules, Unit.ftlGrandfathered) have built-in drives for every method their empire owns, at 100%.
// Probes and stations have none. Ionized ships (Ion Cannon) can't use FTL but may still go sublight.
// ============================================================================================

/// How a ship crosses between the stars. APPEND-ONLY: saved as an int (Unit.ftlMode, ShipOrder.ftl).
/// On a drive component, Sublight means a legacy UNIVERSAL drive (counts for every drive method).
public enum FtlMethod { Sublight, Hyperlane, Jump, Warp, Wormhole, Fling }

public static class FtlRules
{
    public const int MaxLevel = 5;
    /// The methods as techs. Warp (PH_FTL_WARP) is new 2026-12-10; the other four ids are the ones every save has.
    public static readonly string[] MethodTechs = { "PH_FTL_LANE", "PH_FTL_JUMP", "PH_FTL_WORM", "PH_FTL_FLING", "PH_FTL_WARP" };
    /// Index = level. Level 1 = owning any method; 2..5 = the upgrade chain.
    public static readonly string[] TierTechs = { null, null, "PH_FTLD2", "PH_FTLD3", "PH_FTLD4", "PH_FTLD5" };
    /// Legacy universal drives (ac212df) — still load, no longer offered.
    public const string DriveId = "ftl_drive", CompactDriveId = "ftl_drive_compact";
    public const string HyperDriveId = "ftl_hyper", JumpDriveId = "ftl_jump", WarpCoilId = "ftl_warp";
    public const string WarpTech = "PH_FTL_WARP";
    /// Every FTL method, in the order menus list them.
    public static readonly FtlMethod[] Methods = { FtlMethod.Hyperlane, FtlMethod.Jump, FtlMethod.Warp, FtlMethod.Wormhole, FtlMethod.Fling };

    // ---- Methods ---------------------------------------------------------------------------------

    public static string TechOf(FtlMethod m)
    {
        switch (m)
        {
            case FtlMethod.Hyperlane: return "PH_FTL_LANE";
            case FtlMethod.Jump: return "PH_FTL_JUMP";
            case FtlMethod.Warp: return WarpTech;
            case FtlMethod.Wormhole: return "PH_FTL_WORM";
            case FtlMethod.Fling: return "PH_FTL_FLING";
            default: return null;
        }
    }

    public static string Name(FtlMethod m)
    {
        switch (m)
        {
            case FtlMethod.Hyperlane: return "Hyperlane";
            case FtlMethod.Jump: return "Jump";
            case FtlMethod.Warp: return "Warp";
            case FtlMethod.Wormhole: return "Wormhole";
            case FtlMethod.Fling: return "Fling";
            default: return "Sublight";
        }
    }

    /// Hyper Drive, Jump Drive and Warp Coils are parts; Wormholes and Fling Beacons are structures.
    public static bool NeedsDrive(FtlMethod m) => m == FtlMethod.Hyperlane || m == FtlMethod.Jump || m == FtlMethod.Warp;

    public static string DriveIdOf(FtlMethod m)
        => m == FtlMethod.Hyperlane ? HyperDriveId : m == FtlMethod.Jump ? JumpDriveId : m == FtlMethod.Warp ? WarpCoilId : null;

    public static string DriveName(FtlMethod m)
        => m == FtlMethod.Hyperlane ? "Hyper Drive" : m == FtlMethod.Jump ? "Jump Drive" : m == FtlMethod.Warp ? "Warp Coil" : "FTL drive";

    /// "Hyperlane Navigation" — the tech's own name.
    public static string TechName(FtlMethod m)
    {
        var t = TechDatabase.Get(TechOf(m));
        return t != null ? t.name : Name(m);
    }

    /// Does this owner have the method? Player: researched (or its twin), or Dev Mode. Rivals: their research.
    public static bool Owns(Faction f, FtlMethod m)
    {
        if (m == FtlMethod.Sublight) return true;
        string t = TechOf(m);
        if (t == null || f == null) return false;
        if (f == FactionManager.Player) return GameMode.DevMode || TechContent.Has(t);
        return FactionResearch.Has(f, t);
    }

    public static bool PlayerOwns(FtlMethod m) => Owns(FactionManager.Player, m);

    /// The method picked at game setup (EmpireStart.Ftl).
    public static FtlMethod StartMethod()
    {
        switch (EmpireStart.Ftl)
        {
            case StartingFtl.JumpDrive: return FtlMethod.Jump;
            case StartingFtl.WormholeGenerators: return FtlMethod.Wormhole;
            case StartingFtl.FlingBeacons: return FtlMethod.Fling;
            default: return FtlMethod.Hyperlane;
        }
    }

    /// The drive a STANDARD design carries: the starting method's when it uses one, else the first drive
    /// method the empire owns (Hyperlane, Jump, Warp). Sublight = none (a Wormhole or Fling start).
    public static FtlMethod PrimaryDriveMethod()
    {
        var s = StartMethod();
        if (NeedsDrive(s) && PlayerOwns(s)) return s;
        if (PlayerOwns(FtlMethod.Hyperlane)) return FtlMethod.Hyperlane;
        if (PlayerOwns(FtlMethod.Jump)) return FtlMethod.Jump;
        if (PlayerOwns(FtlMethod.Warp)) return FtlMethod.Warp;
        return FtlMethod.Sublight;
    }

    // ---- The empire's FTL level (the PH_FTLD2..5 upgrade chain) -------------------------------------

    public static int PlayerLevel()
    {
        if (GameMode.DevMode) return MaxLevel;
        int lvl = 1;
        for (int i = 2; i <= MaxLevel; i++) { if (TechContent.Has(TierTechs[i])) lvl = i; else break; }
        return lvl;
    }

    /// An owner's level. No owner = the top (never gated). Rivals: their own research.
    public static int LevelOf(Faction f)
    {
        if (f == null) return MaxLevel;
        if (f == FactionManager.Player) return PlayerLevel();
        int lvl = 1;
        for (int i = 2; i <= MaxLevel; i++) { if (FactionResearch.Has(f, TierTechs[i])) lvl = i; else break; }
        return lvl;
    }

    public static string TierName(int level) => level <= 0 ? "no FTL" : "FTL " + TechContent.Roman(Mathf.Min(level, MaxLevel));

    /// 1 for a method tech, 2..5 for an upgrade tier, else 0.
    public static int LevelOfTech(string id)
    {
        if (string.IsNullOrEmpty(id)) return 0;
        for (int i = 0; i < MethodTechs.Length; i++) if (MethodTechs[i] == id) return 1;
        for (int i = 2; i <= MaxLevel; i++) if (TierTechs[i] == id) return i;
        return 0;
    }

    public static FtlMethod MethodOfTech(string id)
    {
        for (int i = 0; i < Methods.Length; i++) if (TechOf(Methods[i]) == id) return Methods[i];
        return FtlMethod.Sublight;
    }

    static float At(List<float> list, int i, float fallback)
        => list != null && i >= 0 && i < list.Count ? list[i] : fallback;

    static int Lv(int level) => Mathf.Clamp(level, 1, MaxLevel);

    /// Drive rating per tile, x this (FTL II..V make every drive tile count for more).
    public static float RatingMult(int level) => Mathf.Max(0.1f, At(DesignBalance.Current.ftlRatingMult, Lv(level), 1f));
    /// Jump / warp charge time, x this.
    public static float ChargeMult(int level) => Mathf.Max(0.05f, At(DesignBalance.Current.ftlChargeMult, Lv(level), 1f));
    /// Lane and warp transit speed, x this.
    public static float SpeedMult(int level) => Mathf.Max(0.1f, At(DesignBalance.Current.ftlSpeedMult, Lv(level), 1f));
    /// Base jump reach in world units at a level (float.MaxValue = unlimited), before efficiency and ShipUpgrades.RangeMult.
    public static float BaseRange(int level)
    {
        float r = At(DesignBalance.Current.ftlJumpRange, Lv(level), 3200f);
        return r <= 0f ? float.MaxValue : r;
    }

    public static float MinEfficiency => Mathf.Clamp(DesignBalance.Current.ftlMinEfficiency, 0.05f, 1f);

    // ---- Drives on designs ------------------------------------------------------------------------

    /// Every hull but the hangar-sized squadrons may carry FTL drives (Scout, Science, Corvette and larger).
    public static bool HullTakesDrive(HullBalance h) => h != null && !h.squadron;

    /// Drive rating a design of this WEIGHTED size (ShipDesign.WeightedSize, 2026-12-14) needs for 100% efficiency.
    public static int DriveNeeded(float weightedSize)
        => Mathf.Max(1, Mathf.CeilToInt(Mathf.Max(1f, weightedSize) * Mathf.Max(0f, DesignBalance.Current.ftlDrivePerSize) - 0.001f));

    /// Drive rating this design needs for 100% efficiency (its weighted size, 2026-12-14).
    public static int DriveNeeded(ShipDesign d) => DriveNeeded(d != null ? d.WeightedSize : 1f);

    /// A design's raw rating for a method: its own drive tiles plus any legacy universal drive tiles.
    public static float DesignRating(ShipDesignStats s, FtlMethod m)
    {
        if (s == null) return 0f;
        float own = m == FtlMethod.Hyperlane ? s.ftlHyper : m == FtlMethod.Jump ? s.ftlJump : m == FtlMethod.Warp ? s.ftlWarp : 0f;
        return own + s.ftlLegacy;
    }

    /// 0..1: how well a design's drive serves a method at an FTL level.
    public static float DesignEfficiency(ShipDesign d, ShipDesignStats s, FtlMethod m, int level)
    {
        if (d == null || !HullTakesDrive(d.Hull) || !NeedsDrive(m)) return 0f;
        return Mathf.Clamp01(DesignRating(s, m) * RatingMult(level) / DriveNeeded(d));
    }

    /// The design already carries the full rating for this method.
    public static bool DesignHasDrive(ShipDesign d, FtlMethod m, int level)
        => d != null && DesignEfficiency(d, ShipDesignStats.Of(d), m, level) >= 0.999f;

    /// A STANDARD design whose hull takes a drive but lacks the full rating of the empire's primary drive.
    public static bool DesignWantsDrive(ShipDesign d)
    {
        var h = d != null ? d.Hull : null;
        if (h == null || !HullTakesDrive(h)) return false;
        var m = PrimaryDriveMethod();
        return m != FtlMethod.Sublight && !DesignHasDrive(d, m, PlayerLevel());
    }

    // ---- Drives on ships --------------------------------------------------------------------------

    /// Does this ship carry FTL drives at all? Designs: any hull but a squadron. Catalogue: everything but the
    /// Fighter / Bomber squadrons, probes and stations.
    public static bool ShipTakesDrive(Unit u)
    {
        if (u == null || u.Info == null || u.Info.isProbe || u.Info.isStation) return false;
        var d = u.FromDesign ? u.BuiltDesign : null;
        if (d != null) return HullTakesDrive(d.Hull);
        return u.type != UnitType.Fighter && u.type != UnitType.FighterII && u.type != UnitType.FighterIII && u.type != UnitType.Bomber;
    }

    /// 0..1 efficiency of the ship's drive for a method. Catalogue and grandfathered ships: built in, 1.
    public static float ShipEfficiency(Unit u, FtlMethod m)
    {
        if (!ShipTakesDrive(u)) return 0f;
        if (!NeedsDrive(m)) return 1f;
        var d = u.FromDesign ? u.BuiltDesign : null;
        if (d == null || u.ftlGrandfathered) return 1f;
        return DesignEfficiency(d, u.BuiltStats, m, LevelOf(u.owner));
    }

    /// May this ship use the method right now, and how well (eff 0..1)? `explain` false builds no strings
    /// (per-frame previews). Wormhole and Fling need no drive — whether a gate / beacon serves the trip is
    /// FtlTravel's question. Sublight: always.
    public static bool ShipCan(Unit u, FtlMethod m, bool explain, out float eff, out string why)
    {
        eff = 0f; why = null;
        if (m == FtlMethod.Sublight) { eff = 1f; return true; }
        if (u == null || u.Info == null) return false;
        if (u.Info.isProbe) { if (explain) why = "probes coast at sublight"; return false; }
        if (u.Info.isStation) { if (explain) why = "stations don't travel between stars by FTL"; return false; }
        if (!Owns(u.owner, m)) { if (explain) why = "research " + TechName(m); return false; }
        if (Ionization.Ionized(u)) { if (explain) why = $"drive ionized for {Ionization.RemainingDays(u):0} more days (sublight still works)"; return false; }
        if (!NeedsDrive(m)) { eff = 1f; return true; }
        if (!ShipTakesDrive(u)) { if (explain) why = "fighter and bomber squadrons carry no FTL drive"; return false; }
        eff = ShipEfficiency(u, m);
        if (eff + 0.0001f < MinEfficiency)
        {
            if (explain)
                why = eff <= 0.0001f ? $"no {DriveName(m)} fitted"
                    : $"{DriveName(m)} too small for the hull ({eff * 100f:0}% — needs {MinEfficiency * 100f:0}%)";
            return false;
        }
        return true;
    }

    public static bool ShipCan(Unit u, FtlMethod m) => ShipCan(u, m, false, out _, out _);

    /// The largest connected run of Warp Coils (one design system) — bigger cores charge faster.
    /// Legacy drives and catalogue ships count as a 2-tile core.
    public static int WarpCoreTiles(Unit u)
    {
        if (u == null) return 1;
        var d = u.FromDesign ? u.BuiltDesign : null;
        if (d == null || u.ftlGrandfathered) return 2;
        var s = u.BuiltStats;
        if (s == null) return 1;
        int core = s.warpCore;
        if (core <= 0 && s.ftlLegacy > 0f) core = 2;
        return Mathf.Max(1, core);
    }

    /// Jump / warp charge-up in days for this ship (Sublight / Hyperlane: none).
    public static float ChargeDays(Unit u, FtlMethod m, float eff)
    {
        var b = DesignBalance.Current;
        float e = Mathf.Max(MinEfficiency, eff);
        int lvl = u != null ? LevelOf(u.owner) : 1;
        // x (1 - the OWNER's charge-time research, at most 0.75): Tech.ftlChargeCut (SEC_THRESHOLD, the Power line)
        // summed per owner — player and rivals alike (TechHooks.ChargeCut, tech-tree-v2 §2.9).
        float techCut = 1f - (u != null ? TechHooks.ChargeCut(u.owner, m) : 0f);
        if (m == FtlMethod.Jump) return Mathf.Max(0.5f, b.jumpChargeDays * ChargeMult(lvl) * techCut / e);
        if (m == FtlMethod.Warp)
        {
            int tiles = Mathf.Clamp(WarpCoreTiles(u), 1, 12);
            float size = 1f / (1f + Mathf.Max(0f, b.warpChargePerTile) * (tiles - 1));
            return Mathf.Max(0.5f, b.warpChargeDays * ChargeMult(lvl) * size * techCut / e);
        }
        return 0f;
    }

    /// Jump reach (world units) for this ship; warp reach is this x warpRangeMult. float.MaxValue = unlimited.
    public static float JumpRange(Unit u, float eff)
    {
        float r = BaseRange(u != null ? LevelOf(u.owner) : 1);
        if (r >= float.MaxValue) return r;
        return r * Mathf.Clamp01(eff) * Mathf.Max(0.1f, ShipUpgrades.RangeMult);
    }

    public static float WarpRange(Unit u, float eff)
    {
        float r = JumpRange(u, eff);
        return r >= float.MaxValue ? r : r * Mathf.Max(0.1f, DesignBalance.Current.warpRangeMult);
    }

    /// Units per day along a hyperlane / in warp.
    /// x the owner's hyperlane research (TechHooks.LaneSpeedMult, tech-tree-v2 §2.9).
    public static float LaneSpeed(Unit u, float eff)
        => Mathf.Max(1f, DesignBalance.Current.laneSpeed * SpeedMult(u != null ? LevelOf(u.owner) : 1) * Mathf.Max(MinEfficiency, eff) * Mathf.Max(1f, ShipUpgrades.SpeedMult)
            * TechHooks.LaneSpeedMult(u != null ? u.owner : null));

    /// x the owner's warp research (TechHooks.WarpSpeedMult, tech-tree-v2 §2.9).
    public static float WarpSpeed(Unit u, float eff)
        => Mathf.Max(1f, DesignBalance.Current.warpSpeed * SpeedMult(u != null ? LevelOf(u.owner) : 1) * Mathf.Max(MinEfficiency, eff) * Mathf.Max(1f, ShipUpgrades.SpeedMult)
            * TechHooks.WarpSpeedMult(u != null ? u.owner : null));

    static string RangeText(float r) => r >= float.MaxValue ? "unlimited" : r.ToString("N0");

    static string Pct(float e) => (e * 100f).ToString("0") + "%";

    /// "██████░░░░" — a ten-cell gauge.
    static string Gauge(float frac)
    {
        int n = Mathf.Clamp(Mathf.RoundToInt(Mathf.Clamp01(frac) * 10f), 0, 10);
        return new string('█', n) + new string('░', 10 - n);
    }

    // ---- Readouts ---------------------------------------------------------------------------------

    /// The ship panel / Inspector "FTL" line: each method the owner has, and how this ship does with it.
    public static string StatusLine(Unit u)
    {
        if (u == null) return "";
        if (u.Info != null && u.Info.isProbe) return "<color=#9FB4C8>none needed: a probe coasts at sublight and ignores range</color>";
        if (u.Info != null && u.Info.isStation) return "<color=#9FB4C8>none: stations cross between stars at sublight</color>";
        if (u.owner == null) return "<color=#9FB4C8>unknown</color>";
        var sb = new StringBuilder();
        bool any = false;
        for (int i = 0; i < Methods.Length; i++)
        {
            var m = Methods[i];
            if (!Owns(u.owner, m)) continue;
            if (sb.Length > 0) sb.Append(" · ");
            if (!NeedsDrive(m))
            {
                sb.Append("<color=#C9A94D>").Append(Name(m)).Append("</color> ").Append(m == FtlMethod.Wormhole ? "(via your gates)" : "(via your beacons)");
                any = true;
                continue;
            }
            if (!ShipTakesDrive(u)) { sb.Append(Name(m)).Append(" <color=#FFB070>no drive (squadron)</color>"); continue; }
            float eff = ShipEfficiency(u, m);
            if (eff + 0.0001f < MinEfficiency)
            {
                sb.Append(Name(m)).Append(eff <= 0.0001f ? " <color=#FFB070>no drive</color>" : $" <color=#FFB070>{Pct(eff)} (too weak)</color>");
                continue;
            }
            any = true;
            string col = eff >= 0.999f ? "4DFF6E" : "FFD24D";
            sb.Append("<color=#").Append(col).Append('>').Append(Name(m)).Append(' ').Append(Pct(eff)).Append("</color>");
            if (m == FtlMethod.Jump) sb.Append($" <size=10><color=#9FB4C8>(reach {RangeText(JumpRange(u, eff))}, charge {ChargeDays(u, m, eff):0.#} d)</color></size>");
            else if (m == FtlMethod.Warp) sb.Append($" <size=10><color=#9FB4C8>(charge {ChargeDays(u, m, eff):0.#} d, core {WarpCoreTiles(u)} tiles)</color></size>");
        }
        string ion = Ionization.Ionized(u) ? "<color=#9FCBFF>ionized — FTL offline</color> · " : "";
        if (sb.Length == 0) return ion + "<color=#FFB070>sublight only</color> <size=10><color=#9FB4C8>(slow between the stars — research or fit a drive)</color></size>";
        return ion + sb + (any ? "" : " <size=10><color=#9FB4C8>· sublight between the stars meanwhile</color></size>");
    }

    /// One short line for the ship tooltip.
    public static string ShortLine(Unit u)
    {
        if (u == null || u.owner != FactionManager.Player || (u.Info != null && u.Info.isProbe)) return "";
        var sb = new StringBuilder();
        for (int i = 0; i < Methods.Length; i++)
        {
            if (!ShipCan(u, Methods[i])) continue;
            if (sb.Length > 0) sb.Append(", ");
            sb.Append(Name(Methods[i]));
        }
        return sb.Length > 0 ? "<color=#4DFF6E>FTL:</color> " + sb : "<color=#FFB070>FTL: none</color> (sublight between stars)";
    }

    /// The designer's FTL row: the rating the hull needs, then a gauge per drive method the empire owns.
    public static string DesignLine(ShipDesign d, ShipDesignStats s)
    {
        var h = d != null ? d.Hull : null;
        if (h == null) return "";
        if (!HullTakesDrive(h))
            return "<color=#FFB070>none</color> — a squadron carries no FTL drive; it crosses between stars at sublight (slowly)";
        int need = DriveNeeded(d), lvl = PlayerLevel();
        float mult = RatingMult(lvl);
        var sb = new StringBuilder();
        sb.Append($"needs drive rating <b>{need}</b> <size=10><color=#9FB4C8>(size {d.size}; {TierName(lvl)}: x{mult:0.##} per tile)</color></size>");
        bool anyDrive = false;
        for (int i = 0; i < Methods.Length; i++)
        {
            var m = Methods[i];
            if (!PlayerOwns(m)) continue;
            if (!NeedsDrive(m)) { sb.Append($"\n   <color=#C9A94D>{Name(m)}</color> <size=10><color=#9FB4C8>no drive needed (Construction Ships build the {(m == FtlMethod.Wormhole ? "gates" : "beacons")})</color></size>"); continue; }
            anyDrive = true;
            float eff = DesignEfficiency(d, s, m, lvl);
            float rating = DesignRating(s, m) * mult;
            string col = eff >= 0.999f ? "4DFF6E" : eff + 0.0001f >= MinEfficiency ? "FFD24D" : "FF6659";
            sb.Append($"\n   {DriveName(m)} <color=#{col}>{Gauge(eff)} {Pct(eff)}</color> <size=10><color=#9FB4C8>({rating:0.#}/{need})");
            if (eff >= 0.999f) sb.Append(" full speed");
            else if (eff + 0.0001f >= MinEfficiency) sb.Append($" works: charge x{1f / Mathf.Max(0.01f, eff):0.#}, reach and speed x{eff:0.##}");
            else sb.Append($" below {Pct(MinEfficiency)}: can't use {Name(m)} — add {DriveName(m)} tiles");
            if (m == FtlMethod.Warp && s != null && s.warpCore > 0) sb.Append($"; largest core {s.warpCore} tiles (bigger charges faster)");
            sb.Append("</color></size>");
        }
        if (!anyDrive) sb.Append("\n   <size=10><color=#9FB4C8>no drive method researched — sublight between the stars</color></size>");
        return sb.ToString();
    }

    /// A drive part's designer tooltip.
    public static string DriveTip(ComponentDef c)
    {
        if (c == null || c.ftlDrive <= 0f) return "";
        var b = DesignBalance.Current;
        string per = $"Rating {c.ftlDrive:0.#} per tile; a hull needs 1 per {Mathf.RoundToInt(1f / Mathf.Max(0.01f, b.ftlDrivePerSize))} size (Destroyers and bigger count less per size point: a size-60 Titan counts as 30) for full efficiency (below {Pct(MinEfficiency)} it can't be used).";
        switch (c.ftlMethod)
        {
            case FtlMethod.Hyperlane:
                return $"<color=#8FD0FF>Hyper Drive</color> — travel along charted hyperlanes at {b.laneSpeed:0} units/day. {per}";
            case FtlMethod.Jump:
                return $"<color=#8FD0FF>Jump Drive</color> — charge {b.jumpChargeDays:0.#} days, then teleport anywhere within {RangeText(BaseRange(PlayerLevel()))} units. {per}";
            case FtlMethod.Warp:
                return $"<color=#8FD0FF>Warp Coil</color> — charge, then {b.warpSpeed:0} units/day in a straight line (no course changes until it drops out). Coils joined into one bigger core charge faster. {per}";
            default:
                return $"<color=#8FD0FF>Legacy FTL drive</color> — counts toward every drive method you own. No longer built: use a Hyper Drive, Jump Drive or Warp Coil. {per}";
        }
    }

    /// The research card's short effect.
    public static string TechSummary(Tech t)
    {
        if (t == null) return null;
        int lvl = LevelOfTech(t.id);
        if (lvl <= 0) return null;
        var b = DesignBalance.Current;
        if (lvl >= 2)
            return $"{TierName(lvl)} · drive rating x{RatingMult(lvl):0.##} · jump reach {RangeText(BaseRange(lvl))} · charge x{ChargeMult(lvl):0.##} · lane / warp speed x{SpeedMult(lvl):0.##}";
        switch (MethodOfTech(t.id))
        {
            case FtlMethod.Hyperlane: return $"Hyperlanes: {b.laneSpeed:0} units/day along charted lanes · research each route (or scan with Survey Scopes) before using it";
            case FtlMethod.Jump: return $"Jump: charge {b.jumpChargeDays:0.#} days, teleport up to {RangeText(BaseRange(1))} units";
            case FtlMethod.Warp: return $"Warp: charge {b.warpChargeDays:0.#} days (less with bigger cores), {b.warpSpeed:0} units/day straight line";
            case FtlMethod.Wormhole: return "Wormholes: instant between your Wormhole Gates (built by Construction Ships)";
            case FtlMethod.Fling: return "Fling: launch ships from your Fling Beacons (Energy per flight)";
        }
        return null;
    }

    /// The research card's "Unlocks FTL for" line.
    public static string UnlocksFor(Tech t)
    {
        int lvl = t != null ? LevelOfTech(t.id) : 0;
        if (lvl <= 0) return null;
        if (lvl >= 2) return "every FTL method you own (better drives on every ship that carries one; ships already built benefit too)";
        var m = MethodOfTech(t.id);
        if (NeedsDrive(m)) return $"Designer: {DriveName(m)} on Scout, Science, Corvette and every larger hull (not fighter or bomber squadrons)";
        return m == FtlMethod.Wormhole ? "any ship, through Wormhole Gates your Construction Ships build"
                                       : "any ship, from Fling Beacons your Construction Ships build";
    }

    // ---- Research ---------------------------------------------------------------------------------

    /// TechManager.MarkResearched: a method or an upgrade tier was finished — standard designs get the
    /// primary drive (converted from legacy drives / topped up) and the player hears what changed.
    public static void OnResearched(Tech t)
    {
        int lvl = t != null ? LevelOfTech(t.id) : 0;
        if (lvl <= 0) return;
        int fitted = ShipDesignLibrary.FitStandardFtlDrives();
        Hyperlanes.NotifyChanged();
        var nm = NotificationManager.Instance;
        if (nm == null) return;
        string fit = fitted > 0 ? $" {fitted} standard design{(fitted == 1 ? "" : "s")} now carr{(fitted == 1 ? "ies" : "y")} the drive; refit ships built to the old version." : "";
        if (lvl >= 2)
        {
            nm.Push($"{TierName(PlayerLevel())}: better FTL drives", (TechSummary(t) ?? "") + "." + fit, null, NotifKind.Research);
            return;
        }
        var m = MethodOfTech(t.id);
        string how = m == FtlMethod.Hyperlane ? "Lanes out of the systems you know now show as uncharted (?). Research a route before using it: order ships along it, or click its ?. Science Ships with Survey Scopes chart a system's lanes faster. Ships with a Hyper Drive travel charted hyperlanes."
                   : m == FtlMethod.Jump ? "Ships with a Jump Drive charge, then teleport to any point within range."
                   : m == FtlMethod.Warp ? "Ships with Warp Coils charge, then cross in a fast straight line. Bigger coil cores charge faster."
                   : m == FtlMethod.Wormhole ? "Construction Ships can build Wormhole Gates."
                   : "Construction Ships can build Fling Beacons.";
        nm.Push($"New FTL method: {Name(m)}", how + fit, null, NotifKind.Research);
    }

    // ---- Kept from the class ladder (ac212df) so DesignBalance's defaults still compile --------------
    // HullBalance.ftlLevel / ftlDrive are no longer read: every hull but a squadron may carry drives.
    public static int DefaultHullLevel(string hullId)
    {
        switch (hullId)
        {
            case "Fighter": case "Bomber": return 5;
            default: return 1;
        }
    }

    public static bool DefaultHullDrive(string hullId)
    {
        switch (hullId)
        {
            case "Fighter": case "Bomber": return false;
            default: return true;
        }
    }
}
