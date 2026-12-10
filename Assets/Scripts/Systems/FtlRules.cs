using System.Collections.Generic;
using System.Text;
using UnityEngine;

// ============================================================================================
// FTL PROGRESSION (2026-12-10) — which ships may jump between stars, and how well
//
// "In the more advanced techs we are able to give more and more ships faster than light travel, until all
// ships can have FTL travel." An FTL TRIP is any move that leaves the star system a ship is in (into
// another system's detection circle, or out into the deep space between stars). A move inside the
// system is always allowed: a ship without FTL is SYSTEM-BOUND, not grounded.
//
// THE EMPIRE'S FTL LEVEL (PlayerLevel / LevelOf), a ladder:
//   0      no FTL method at all (never happens to the player: every empire starts with one)
//   1      FTL I   — any FTL method: Hyperlane Navigation, Jump Drive, Wormhole Generators, Fling Beacons
//                    (the empire-creation pick; Jump Drives / Wormhole Cartography count through their twins)
//   2..5   FTL II..V — PH_FTLD2..5 (TechContent), each needing the one before
// WHAT EACH SHIP NEEDS (data: HullBalance.ftlLevel / ftlDrive for designs, UnitInfo.ftlLevel for the
// catalogue — DefaultHullLevel / UnitDatabase are the built-in tables):
//   FTL I   pathfinders (Scout and Science hulls; catalogue scouts, explorers, research and colony
//           ships) with no drive part; capital hulls (Cruiser, Battleship, Dreadnought, Titan) with an
//           FTL Drive; catalogue capitals (Cruiser, Carrier, Dreadnought) — their drive is built in
//   FTL II  medium warships (Missile Boat, Gunship, Destroyer) with an FTL Drive; catalogue Frigate,
//           Fighter Mk II / III
//   FTL III civilian hulls (Construction, Cargo) and the Corvette with an FTL Drive; the Compact FTL Drive
//           part (counts double); catalogue Miner, Transport, Terraformer, Construction Ship
//   FTL IV  INTEGRATED DRIVES (DesignBalance.ftlIntegratedLevel): no hull needs a drive part any more;
//           every other hull and the catalogue Fighter and space stations jump
//   FTL V   fighter and bomber squadrons jump on their own
// Probes are exempt (they coast at sublight and ignore range, as before).
// DRIVE PARTS: a design needs FTL Drive RATING >= DriveNeeded(size) = max(1, ceil(size x ftlDrivePerSize))
// (ShipDesignStats.ftlDrive: FTL Drive 1 per tile, Compact FTL Drive 2).
// BETTER JUMPS: each level has a jump RANGE (DesignBalance.ftlJumpRange[level] x ShipUpgrades.RangeMult,
// 0 = unlimited) that replaces a ship's sublight range on FTL trips, and a TRANSIT speed multiplier
// (ftlSpeedMult[level]) applied to UnitManager.TravelTime on FTL trips only.
// GRANDFATHERING: a ship from a save written before this existed (UnitDTO.ftl == -1) keeps FTL for good
// (Unit.ftlGrandfathered) — every ship had FTL then, so none is stranded.
// RIVALS: their level is their own research (FactionResearch), floored at FTL I. Their garrisons never
// leave their worlds and their expansion is abstract (FactionAI), so nothing of theirs is stranded.
// ============================================================================================
public static class FtlRules
{
    public const int MaxLevel = 5;
    /// The four FTL methods: any one is FTL I.
    public static readonly string[] MethodTechs = { "PH_FTL_LANE", "PH_FTL_JUMP", "PH_FTL_WORM", "PH_FTL_FLING" };
    /// Index = level. Levels 0 and 1 have no single tech (1 = any method).
    public static readonly string[] TierTechs = { null, null, "PH_FTLD2", "PH_FTLD3", "PH_FTLD4", "PH_FTLD5" };
    public const string DriveId = "ftl_drive", CompactDriveId = "ftl_drive_compact";

    static float nextNotify;

    // ---- The empire's level -----------------------------------------------------------------------

    public static int IntegratedLevel => Mathf.Clamp(DesignBalance.Current.ftlIntegratedLevel, 1, MaxLevel + 1);

    public static int PlayerLevel()
    {
        if (GameMode.DevMode) return MaxLevel;
        bool method = false;
        for (int i = 0; i < MethodTechs.Length; i++) if (TechContent.Has(MethodTechs[i])) { method = true; break; }
        if (!method) return 0;
        int lvl = 1;
        for (int i = 2; i <= MaxLevel; i++) { if (TechContent.Has(TierTechs[i])) lvl = i; else break; }
        return lvl;
    }

    /// An owner's FTL level. No owner (wrecks, derelicts) = not gated. Rivals: their research, at least FTL I.
    public static int LevelOf(Faction f)
    {
        if (f == null) return MaxLevel;
        if (f == FactionManager.Player) return PlayerLevel();
        int lvl = 1;
        for (int i = 2; i <= MaxLevel; i++) { if (FactionResearch.Has(f, TierTechs[i])) lvl = i; else break; }
        return lvl;
    }

    public static string TierName(int level) => level <= 0 ? "no FTL" : "FTL " + TechContent.Roman(level);

    /// What to research for a level: "Compact Warp Cores (FTL II)".
    public static string TierTechName(int level)
    {
        if (level <= 1) return "an FTL method (Hyperlane Navigation, Jump Drive, Wormhole Generators or Fling Beacons)";
        if (level > MaxLevel) return "nothing yet";
        var t = TechDatabase.Get(TierTechs[level]);
        return t != null ? t.name : TierName(level);
    }

    /// The FTL level a tech gives (1 for a method, 2..5 for the tiers), or 0.
    public static int LevelOfTech(string id)
    {
        if (string.IsNullOrEmpty(id)) return 0;
        for (int i = 0; i < MethodTechs.Length; i++) if (MethodTechs[i] == id) return 1;
        for (int i = 2; i <= MaxLevel; i++) if (TierTechs[i] == id) return i;
        return 0;
    }

    // ---- Jump range and transit speed ---------------------------------------------------------------

    static float At(List<float> list, int i, float fallback)
        => list != null && i >= 0 && i < list.Count ? list[i] : fallback;

    /// FTL jump reach in world units at a level (float.MaxValue = unlimited). Scaled like sublight range by
    /// the empire's drive research, Empire Tech level and relays (ShipUpgrades.RangeMult).
    public static float JumpRangeAt(int level)
    {
        if (level <= 0) return 0f;
        float r = At(DesignBalance.Current.ftlJumpRange, Mathf.Min(level, MaxLevel), 0f);
        return r <= 0f ? float.MaxValue : r * Mathf.Max(0.1f, ShipUpgrades.RangeMult);
    }

    public static float JumpRange(Faction f) => JumpRangeAt(LevelOf(f));

    /// Transit-speed multiplier on FTL trips at a level (>= 1).
    public static float SpeedMultAt(int level)
        => level <= 0 ? 1f : Mathf.Max(1f, At(DesignBalance.Current.ftlSpeedMult, Mathf.Min(level, MaxLevel), 1f));

    public static float SpeedMult(Faction f) => SpeedMultAt(LevelOf(f));

    static string RangeText(float r) => r >= float.MaxValue ? "unlimited" : r.ToString("N0");

    // ---- What a hull / ship needs -------------------------------------------------------------------

    /// Built-in table (HullBalance.ftlLevel 0 / a hull added by a mod falls here too).
    public static int DefaultHullLevel(string hullId)
    {
        switch (hullId)
        {
            case "Scout": case "Science": return 1;                                          // pathfinders
            case "Cruiser": case "Battleship": case "Dreadnought": case "Titan": return 1;   // capital, with a drive
            case "MissileBoat": case "Gunship": case "Destroyer": return 2;                 // medium, with a drive
            case "Corvette": case "Construction": case "Cargo": return 3;                   // small + civilian, with a drive
            case "Fighter": case "Bomber": return 5;                                        // squadrons
            default: return 4;
        }
    }

    /// Built-in table: does this hull need FTL Drive parts (below the integrated level)? Pathfinders and
    /// squadrons don't (a squadron can't mount one at all — ShipComponents.AllowedOn).
    public static bool DefaultHullDrive(string hullId)
    {
        switch (hullId)
        {
            case "Scout": case "Science": case "Fighter": case "Bomber": return false;
            default: return true;
        }
    }

    public static int HullLevel(HullBalance h)
        => h == null ? IntegratedLevel : (h.ftlLevel > 0 ? Mathf.Clamp(h.ftlLevel, 1, MaxLevel) : DefaultHullLevel(h.id));

    public static bool HullDrive(HullBalance h)
        => h != null && !h.squadron && (h.ftlLevel > 0 ? h.ftlDrive : DefaultHullDrive(h.id));

    /// Does this hull need drive parts at the PLAYER's current level?
    public static bool HullNeedsDriveNow(HullBalance h) => HullDrive(h) && PlayerLevel() < IntegratedLevel;

    /// FTL Drive rating a design of this size needs.
    public static int DriveNeeded(int size)
        => Mathf.Max(1, Mathf.CeilToInt(Mathf.Max(1, size) * Mathf.Max(0f, DesignBalance.Current.ftlDrivePerSize) - 0.001f));

    /// The level a ship needs, and whether drive parts are part of the rule. 0 = exempt (probes).
    static int NeedLevel(Unit u, out bool drive, out HullBalance hull)
    {
        drive = false; hull = null;
        if (u == null || u.Info == null || u.Info.isProbe) return 0;
        var d = u.FromDesign ? u.BuiltDesign : null;
        hull = d != null ? d.Hull : null;
        if (hull != null) { drive = HullDrive(hull); return HullLevel(hull); }
        return Mathf.Clamp(u.Info.ftlLevel, 0, MaxLevel);
    }

    /// "Corvette", "Cruiser", "Scout Mk II" — the hull a rule names.
    public static string ClassName(Unit u)
    {
        if (u == null) return "ship";
        var d = u.FromDesign ? u.BuiltDesign : null;
        var h = d != null ? d.Hull : null;
        return h != null ? h.name : (u.Info != null ? u.Info.name : "ship");
    }

    static float DriveRating(Unit u)
    {
        if (u == null || !u.FromDesign) return 0f;
        var s = u.BuiltStats;
        return s != null ? s.ftlDrive : 0f;
    }

    /// May this ship make an FTL trip right now? `explain` false builds no string (per-frame previews).
    public static bool CanJump(Unit u, bool explain, out string why)
    {
        why = null;
        if (u == null || u.owner == null || u.ftlGrandfathered) return true;
        int need = NeedLevel(u, out bool drive, out HullBalance hull);
        if (need <= 0) return true;
        int have = LevelOf(u.owner);
        if (have < need)
        {
            if (explain)
                why = $"{u.name}: {Plural(ClassName(u))} can't jump between stars yet — research {TierTechName(need)} ({TierName(need)})" +
                      (drive && need < IntegratedLevel ? ", and fit an FTL Drive" : "") + ". It can still move inside its system.";
            return false;
        }
        if (drive && have < IntegratedLevel)
        {
            int size = hull != null && u.BuiltDesign != null ? u.BuiltDesign.size : 1;
            int req = DriveNeeded(size);
            float rating = DriveRating(u);
            if (rating + 0.001f < req)
            {
                if (explain)
                    why = $"{u.name} has no FTL Drive (rating {rating:0}/{req}) — refit it to a design that carries one, " +
                          $"or research {TierTechName(IntegratedLevel)} ({TierName(IntegratedLevel)}) for built-in drives. It can still move inside its system.";
                return false;
            }
        }
        return true;
    }

    static string Plural(string n)
        => string.IsNullOrEmpty(n) ? "ships" : (n.EndsWith("s") ? n : n + "s");

    /// Is a move to `to` an FTL trip for this ship? Leaving its system (or entering deep space from it).
    /// A ship already adrift between stars (no system) may always move: it is coming in, not jumping out.
    public static bool IsJump(Unit u, StarSystemData to)
    {
        if (u == null || (u.Info != null && u.Info.isProbe)) return false;
        var from = ShipRoster.SystemOf(u);
        return from != null && from != to;
    }

    /// The first ship of `group` that would need FTL for a trip to `to` and can't make it.
    public static bool Blocks(List<Unit> group, StarSystemData to, out string why)
    {
        why = null;
        if (group == null) return false;
        for (int i = 0; i < group.Count; i++)
        {
            var u = group[i];
            if (u == null || !IsJump(u, to)) continue;
            if (!CanJump(u, true, out why)) return true;
        }
        return false;
    }

    /// The trip's transit multiplier: the owner's FTL speed when any ship of the group jumps, else 1.
    public static float TripSpeedMult(List<Unit> group, StarSystemData to)
    {
        if (group == null) return 1f;
        for (int i = 0; i < group.Count; i++)
        {
            var u = group[i];
            if (u != null && IsJump(u, to)) return SpeedMult(u.owner);
        }
        return 1f;
    }

    /// Tell the player (throttled; only when one of the ships is theirs).
    public static void Notify(List<Unit> group, string why)
    {
        if (group == null || string.IsNullOrEmpty(why) || Time.unscaledTime < nextNotify) return;
        bool mine = false;
        for (int i = 0; i < group.Count; i++) if (group[i] != null && group[i].owner == FactionManager.Player) { mine = true; break; }
        if (!mine) return;
        nextNotify = Time.unscaledTime + 6f;
        var nm = NotificationManager.Instance;
        if (nm != null) nm.Push("No FTL", why, null, NotifKind.Danger);
    }

    /// An order for a whole group (UnitManager.Issue): the system-bound ships that would have to jump stay
    /// where they are (their orders untouched) and one message says why; the rest go. Returns the group to
    /// order — the same list when nobody stays, else a new one.
    public static List<Unit> SplitForOrder(List<Unit> group, StarSystemData to)
    {
        if (group == null) return group;
        List<Unit> go = null;
        int stayed = 0; string first = null;
        for (int i = 0; i < group.Count; i++)
        {
            var u = group[i];
            bool stays = u != null && IsJump(u, to) && !CanJump(u, false, out _);
            if (stays)
            {
                if (go == null) { go = new List<Unit>(group.Count); for (int k = 0; k < i; k++) go.Add(group[k]); }
                stayed++;
                if (first == null) CanJump(u, true, out first);
                continue;
            }
            if (go != null) go.Add(u);
        }
        if (go == null) return group;
        string msg = stayed == 1 ? first : $"{stayed} ships stayed in their system. {first}";
        Notify(group, msg);
        return go;
    }

    // ---- Readouts -----------------------------------------------------------------------------------

    /// "FTL: yes · jump range 3,450 · transit ×1.5" / "FTL: no — research …" for a ship's panels.
    public static string StatusLine(Unit u)
    {
        if (u == null) return "";
        if (u.Info != null && u.Info.isProbe) return "<color=#9FB4C8>none needed: a probe coasts at sublight and ignores range</color>";
        if (u.owner == null) return "<color=#9FB4C8>unknown</color>";
        int lvl = LevelOf(u.owner);
        if (!CanJump(u, true, out string why))
        {
            int cut = why.IndexOf(": ");
            string body = cut >= 0 && !string.IsNullOrEmpty(u.name) && why.StartsWith(u.name) ? why.Substring(cut + 2) : why;
            return $"<color=#FFB070>no — system-bound</color>  <size=10><color=#9FB4C8>{body}</color></size>";
        }
        string how = u.ftlGrandfathered ? "legacy drive" : TierName(lvl);
        return $"<color=#4DFF6E>yes</color> ({how})  <size=10><color=#9FB4C8>jump range {RangeText(JumpRangeAt(Mathf.Max(1, lvl)))} · transit ×{SpeedMultAt(lvl):0.#}</color></size>";
    }

    /// One short line for the ship tooltip.
    public static string ShortLine(Unit u)
    {
        if (u == null || u.owner != FactionManager.Player || (u.Info != null && u.Info.isProbe)) return "";
        if (CanJump(u, false, out _)) return "<color=#4DFF6E>FTL: yes</color>";
        int need = NeedLevel(u, out bool drive, out _);
        return PlayerLevel() < need
            ? $"<color=#FFB070>FTL: no</color> (unlocks with {TierName(need)})"
            : "<color=#FFB070>FTL: no</color> (needs an FTL Drive)";
    }

    /// The designer's FTL line for a design under current research.
    public static string DesignLine(ShipDesign d, ShipDesignStats s)
    {
        var h = d != null ? d.Hull : null;
        if (h == null) return "";
        int need = HullLevel(h), have = PlayerLevel();
        bool drive = HullDrive(h);
        int req = DriveNeeded(d.size);
        float rating = s != null ? s.ftlDrive : 0f;
        if (have < need)
            return $"<color=#FFB070>no</color> — {Plural(h.name)} jump from {TierName(need)}: research {TierTechName(need)}" +
                   (drive && need < IntegratedLevel ? $", and fit FTL Drive rating {rating:0}/{req}" : "");
        if (!drive || have >= IntegratedLevel)
            return $"<color=#4DFF6E>yes</color> — {(drive ? "integrated drive" : "no drive part needed")} · jump range {RangeText(JumpRangeAt(have))} · transit ×{SpeedMultAt(have):0.#}";
        if (rating + 0.001f < req)
            return $"<color=#FFB070>no</color> — fit FTL Drive rating {rating:0}/{req} (or research {TierTechName(IntegratedLevel)} for built-in drives)";
        return $"<color=#4DFF6E>yes</color> — FTL Drive {rating:0}/{req} · jump range {RangeText(JumpRangeAt(have))} · transit ×{SpeedMultAt(have):0.#}";
    }

    /// A drive part's designer tooltip.
    public static string DriveTip(ComponentDef c)
    {
        if (c == null || c.ftlDrive <= 0f) return "";
        return $"<color=#8FD0FF>FTL Drive rating {c.ftlDrive:0}</color> per tile. A hull that needs a drive jumps between stars once its rating reaches " +
               $"1 per {Mathf.RoundToInt(1f / Mathf.Max(0.01f, DesignBalance.Current.ftlDrivePerSize))} hull size (at least 1). " +
               $"Not needed from {TierName(IntegratedLevel)}; squadrons can't mount one.";
    }

    /// The research card's short effect: "FTL II · jump range 4,500 · transit ×2".
    public static string TechSummary(Tech t)
    {
        int lvl = t != null ? LevelOfTech(t.id) : 0;
        if (lvl <= 0) return null;
        float r = At(DesignBalance.Current.ftlJumpRange, lvl, 0f);
        return $"{TierName(lvl)} · jump range {(r <= 0f ? "unlimited" : r.ToString("N0"))} · transit ×{SpeedMultAt(lvl):0.#}";
    }

    /// "Cruiser, Battleship (with an FTL Drive); Scout, …" — every class whose FTL arrives at this level.
    public static string UnlocksFor(Tech t)
    {
        int lvl = t != null ? LevelOfTech(t.id) : 0;
        if (lvl <= 0) return null;
        var sb = new StringBuilder();
        var hulls = new List<string>();
        foreach (var h in DesignBalance.Current.hulls)
        {
            if (h == null || HullLevel(h) != lvl) continue;
            hulls.Add(HullDrive(h) && lvl < IntegratedLevel ? h.name + " (with an FTL Drive)" : h.name);
        }
        var cat = new List<string>();
        bool stations = false;
        foreach (var info in UnitDatabase.All)
        {
            if (info == null || info.designOnly || info.isProbe || info.ftlLevel != lvl) continue;
            if (info.isStation) { stations = true; continue; }
            if (info.name.Contains(" Mk ")) continue;
            cat.Add(info.name);
        }
        if (stations) cat.Add("space stations");
        if (hulls.Count > 0) sb.Append("designs: ").Append(string.Join(", ", hulls));
        if (cat.Count > 0) { if (sb.Length > 0) sb.Append("; "); sb.Append("catalogue: ").Append(string.Join(", ", cat)); }
        if (lvl == IntegratedLevel) { if (sb.Length > 0) sb.Append(". "); sb.Append("No hull needs an FTL Drive part any more — every ship but a squadron jumps"); }
        if (lvl == 3) { if (sb.Length > 0) sb.Append(". "); sb.Append("Designer: Compact FTL Drive (rating 2 per tile)"); }
        if (lvl == 1) sb.Append(" (any one FTL method gives FTL I)");
        return sb.Length > 0 ? sb.ToString() : null;
    }

    // ---- Standard designs follow the research (ShipDesignLibrary.FitFtlDrive) -------------------------

    /// A design whose hull may jump at the player's level but still lacks the drive rating it needs.
    public static bool DesignWantsDrive(ShipDesign d)
    {
        var h = d != null ? d.Hull : null;
        if (h == null || !HullNeedsDriveNow(h) || HullLevel(h) > PlayerLevel()) return false;
        var s = ShipDesignStats.Of(d);
        return s.ftlDrive + 0.001f < DriveNeeded(d.size);
    }

    /// TechManager.MarkResearched: an FTL tier (or method) was finished — the standard designs of the hulls
    /// it frees get their drive fitted, and the player is told what can now jump.
    public static void OnResearched(Tech t)
    {
        int lvl = t != null ? LevelOfTech(t.id) : 0;
        if (lvl <= 0) return;
        int fitted = ShipDesignLibrary.FitStandardFtlDrives();
        if (lvl == 1) return;   // a second FTL method changes nothing about who may jump
        var nm = NotificationManager.Instance;
        if (nm == null) return;
        string unl = UnlocksFor(t);
        nm.Push($"{TierName(PlayerLevel())}: more ships can jump",
            (string.IsNullOrEmpty(unl) ? "" : "Unlocks FTL for " + unl + ". ") +
            (fitted > 0 ? $"{fitted} standard design{(fitted == 1 ? "" : "s")} now carr{(fitted == 1 ? "ies" : "y")} an FTL Drive; refit ships built to the old version. " : "") +
            $"Jump range {RangeText(JumpRangeAt(PlayerLevel()))}, transit ×{SpeedMultAt(PlayerLevel()):0.#}.", null, NotifKind.Research);
    }
}
