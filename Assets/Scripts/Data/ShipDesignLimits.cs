using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// SHIP CLASS LIMITS (2026-12-15, Jacob: "how to parameterize each ship class so that when we are building a
// specific ship type we have limitations on what exactly we can build")
//
// Every hull class already had gates: the interior budget, hangarAllowed, flagship-only parts, the spinal
// minimum size, no FTL on squadrons, a Control Room on everything but a squadron. This adds the per-class
// SYSTEM caps of HullBalance (maxWeaponSystems, maxHangarSystems; forbiddenKinds goes through
// ShipComponents.AllowedOn) and gathers every gate into one readout, so the designer can show them as
// used / max counters ("Class limits") and say why a placement is refused:
//
//   * NewSystemAllowed: may a NEW system of this part start? Paint asks it for every fresh system; CanPlace asks
//     it for a cell that cannot be growing an existing system of the same part (nothing of it touches the cell).
//   * Problems lists a design over a cap (an old design, or one made before the caps were tightened): it is
//     flagged and refused by Save / the shipyard like any other blocking problem, never silently trimmed.
//   * ClassLimits(): the rows of the readout.
//
// The standard-design generators (ShapedLayout, RaceLayout) already check Problems() and step their gun count
// down until a layout passes, so they stay legal under any caps; the default caps are generous enough
// (DesignBalance.DefaultWeaponSystems) that they do not bind on the standard ships.
// ============================================================================================
public partial class ShipDesign
{
    /// Which capped group a part counts in: 1 weapon systems, 2 hangar systems, 0 none.
    public static int LimitGroupOf(ComponentDef c)
    {
        if (c == null) return 0;
        if (c.hangarOnly || (c.IsWeapon && c.family == WeaponFamily.Hangar)) return 2;   // a hangar bay is a Bay, not a Weapon
        return c.IsWeapon ? 1 : 0;
    }

    /// The cap of a limit group on this design's hull (-1 = none).
    public int LimitOf(int limitGroup)
    {
        var h = Hull;
        return limitGroup == 1 ? DesignBalance.WeaponSystemsOf(h) : limitGroup == 2 ? DesignBalance.HangarSystemsOf(h) : -1;
    }

    public static string LimitName(int limitGroup) => limitGroup == 1 ? "weapon systems" : limitGroup == 2 ? "hangar systems" : "systems";

    /// The systems now aboard in a limit group.
    public int SystemsIn(int limitGroup)
    {
        if (limitGroup == 0) return 0;
        int n = 0;
        foreach (var sys in Systems())
            if (sys.Count > 0 && LimitGroupOf(ShipComponents.Get(sys[0].id)) == limitGroup) n++;
        return n;
    }

    /// May a NEW system of `id` start on this design? (Growing an existing one is always fine.) `replacing`, if
    /// not null, is the tile the new system would paint over: a one-tile system of the same group there is
    /// replaced, not added to.
    public bool NewSystemAllowed(string id, ShipDesignPart replacing, out string why)
    {
        why = null;
        var c = ShipComponents.Get(id);
        int g = LimitGroupOf(c);
        if (g == 0) return true;
        int max = LimitOf(g);
        if (max < 0) return true;
        int used = SystemsIn(g);
        if (replacing != null && replacing.group > 0 && LimitGroupOf(ShipComponents.Get(replacing.id)) == g && PartsOf(replacing.group).Count == 1) used--;
        if (used < max) return true;
        var h = Hull;
        why = $"the {(h != null ? h.name : hull)} class allows {max} {LimitName(g)} ({used} aboard): grow an existing battery instead, or remove one";
        return false;
    }

    /// CanPlace's part of the caps: refuse only when the cell cannot be part of a grow (no tile of the same part
    /// touches it), since CanPlace is not told whether the stroke is growing a system or starting one.
    bool ClassLimitBlocks(string id, int x, int y, int z, out string why)
    {
        why = null;
        var c = ShipComponents.Get(id);
        if (LimitGroupOf(c) == 0) return false;
        foreach (var d in Dirs6)
        {
            var n = At(x + d.x, y + d.y, z + d.z);
            if (n != null && n.id == id) return false;   // may be growing that system: Paint decides
        }
        return !NewSystemAllowed(id, At(x, y, z), out why);
    }

    /// The blocking problems the caps add (Problems()).
    void ClassLimitProblems(List<string> list)
    {
        var h = Hull;
        if (h == null) return;
        for (int g = 1; g <= 2; g++)
        {
            if (g == 2 && !h.hangarAllowed) continue;   // AllowedOn already names each hangar on a hull that takes none
            int max = LimitOf(g);
            if (max < 0) continue;
            int used = SystemsIn(g);
            if (used > max)
                list.Add($"{ClassLimitPrefix}: {used} {LimitName(g)}, the {h.name} class allows {max} (merge batteries into bigger systems, or remove {used - max})");
        }
    }

    public const string ClassLimitPrefix = "over the class limit";

    /// One row of the designer's "Class limits" readout.
    public struct LimitRow
    {
        public string label;
        public int used, max;      // max -1 = no cap (the row shows a fact rather than a counter)
        public string note;        // shown instead of used / max when not empty
        public bool bad;           // over the cap, or a rule the design breaks
        public bool full;          // at the cap: one more is refused
        public string tip;
    }

    /// Every limit of the hull class, with how much of it this design uses.
    public List<LimitRow> ClassLimits()
    {
        var rows = new List<LimitRow>();
        var h = Hull;
        if (h == null) return rows;
        int used = InteriorUsed, budget = InteriorBudget;
        rows.Add(new LimitRow { label = "Interior space", used = used, max = budget, bad = used > budget, full = used >= budget,
            tip = "Tiles of everything but armour and hull frame. A fixed budget per class; Fleet Logistics research adds more." });
        for (int g = 1; g <= 2; g++)
        {
            int max = LimitOf(g);
            if (g == 2 && !h.hangarAllowed)
            {
                rows.Add(new LimitRow { label = "Hangar systems", max = -1, note = "not on this class", bad = SystemsIn(2) > 0,
                    tip = "Hangar bays fit capital and carrier hulls only (HullBalance.hangarAllowed)." });
                continue;
            }
            int u = SystemsIn(g);
            rows.Add(new LimitRow { label = g == 1 ? "Weapon systems" : "Hangar systems", used = u, max = max, bad = max >= 0 && u > max, full = max >= 0 && u >= max,
                tip = g == 1 ? "Painted gun / missile / beam batteries (a battery of many tiles is ONE system; point defence and hangars don't count). " +
                               "At the cap you can still grow a battery you have."
                             : "Hangar systems (one bay of any size is one system)." });
        }
        bool spinalOk = size >= DesignBalance.SpinalMinSize;
        int spinals = 0;
        foreach (var p in parts) { var pc = ShipComponents.Get(p.id); if (pc != null && pc.spinal) spinals++; }
        rows.Add(spinalOk
            ? new LimitRow { label = "Spinal mount", used = spinals, max = 1, bad = spinals > 1, full = spinals >= 1, tip = "One spinal weapon per design, along the keel." }
            : new LimitRow { label = "Spinal mount", max = -1, note = $"needs size {DesignBalance.SpinalMinSize}+", bad = spinals > 0,
                tip = $"A spinal mount needs a design of size {DesignBalance.SpinalMinSize} or more." });
        if (HullNeedsControl(h))
        {
            var s = ShipDesignStats.Of(this);
            rows.Add(new LimitRow { label = "Control Room", used = s.controlRooms, max = -1, note = s.controlRooms > 0 ? $"{s.controlRooms} aboard" : "needs one", bad = s.controlRooms == 0,
                tip = "Every hull but a fighter or bomber squadron needs at least one Control Room." });
        }
        rows.Add(new LimitRow { label = "Fleet command parts", max = -1, note = h.flagship ? "allowed (flagship)" : "flagship hulls only", tip = "Fleet-command components fit flagship hulls only." });
        if (h.squadron) rows.Add(new LimitRow { label = "FTL drive", max = -1, note = "not on a squadron", tip = "A squadron has no room for an FTL drive." });
        if (h.forbiddenKinds != null && h.forbiddenKinds.Count > 0)
            rows.Add(new LimitRow { label = "Forbidden parts", max = -1, note = string.Join(", ", h.forbiddenKinds), tip = "Kinds of part this class may not mount (HullBalance.forbiddenKinds)." });
        return rows;
    }
}
