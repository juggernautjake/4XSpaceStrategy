using System.Collections.Generic;
using System.Text;
using UnityEngine;

// ============================================================================================
// SHIP DESIGNS (2026-12-08 outline §8)
//
// A design = hull type + role + size + components placed on a grid. The grid follows the planet-surface
// convention (x across, y down, one component per cell). Its size comes from the hull SIZE, so "editable
// size" in the designer really does give more room — and costs more, and is slower.
//
// COMPONENT SYSTEMS (2026-12-09, Star Ruler 2 on square tiles). Tiles are painted as SYSTEMS: every
// tile carries a `group` (which system it belongs to) and one tile per system is its PRIMARY — the
// turret, the nozzle, the reactor core — placed first; the rest are the system's sub-grid. Two systems
// of the same component may sit side by side and stay separate (the designer draws a wall between
// them). A system is always one connected run of one component; Normalize keeps it that way.
//
// THE GRID RULES, all in Problems/Stats:
//   - Weapons, point defence and thrusters face OUTWARD: their primary tile must be on the grid's outer
//     edge (the grid is the whole hull — empty cells are still hull, the keel runs under them — so the
//     edge is the only place a muzzle or nozzle meets space). A system with no edge tile does not fire /
//     screen / push. Reactors, shields, bridges, armour and the rest may be fully enclosed. (Point
//     defence joined the rule 2026-12-09, with firing arcs: a screen turret buried in the hull could
//     never have had a field of fire to give it.)
//   - FIRING ARCS (2026-12-09). Every weapon and point-defence system has a FACING — eight steps of 45°,
//     clockwise from the bow as the designer draws it (bow right, +y down = starboard), stored on its
//     primary tile — and an ARC width from its component (ArcOf: turrets wide, heavy guns narrow, spinal
//     along the keel, guided launchers widest; numbers in DesignBalance). Facing 0 on the tile means
//     AUTO: outward from the edge the primary sits on (bow edge ahead, side edges abeam, stern astern,
//     corners diagonal), so it follows the primary when it moves, and every layout saved before arcs
//     reads as auto. A spinal mount always faces ahead. Combat (FiringArcs, CombatManager) fires a mount
//     only at a target inside its arc, measured against the hull's current heading.
//   - A weapon system's size scales it: n tiles fire as n guns, and every extra tile adds +10% damage
//     and +3% accuracy to the whole system (cap +50% / +15%) — the old "cluster" bonus, now per painted
//     system rather than per contiguous blob, so an old layout keeps its numbers (see Normalize).
//     Everything else is per tile: a 4-tile reactor makes four reactors' power.
//   - A SPINAL weapon is a one-tile system on the bow edge (rightmost column), one per design; its
//     damage grows with the hull's size. Hulls under size 6 cannot mount one.
//   - Component LIMIT (CountWith): unchanged by systems — every non-armour TILE is one slot, armour
//     plates half a slot. Counting systems instead would have made one 20-tile gun cost a single slot.
// ============================================================================================
[System.Serializable]
public class ShipDesignPart
{
    public int x, y; public string id;
    /// The system this tile belongs to (1+). 0 = not assigned yet — a design or layout from before
    /// systems existed — and Normalize gives it one.
    public int group;
    /// The system's main tile (turret, nozzle, core). Exactly one per system after Normalize.
    public bool primary;
    /// Firing-arc facing of the system, on its PRIMARY tile only: 0 = auto (outward from its edge, the
    /// value every older save reads as — JsonUtility fills a missing int with 0), 1..8 = (facing-1)·45°
    /// clockwise from the bow. See ShipDesign.FacingOf.
    public int facing;

    public ShipDesignPart Copy() => new ShipDesignPart { x = x, y = y, id = id, group = group, primary = primary, facing = facing };
}

public class ShipDesign
{
    public string name = "New Design";
    public string hull = "Corvette";
    public string role = "";
    public int size = 2;
    public bool isDefault;           // generated or saved as the hull's default (sandbox)
    public List<ShipDesignPart> parts = new List<ShipDesignPart>();

    public HullBalance Hull => DesignBalance.Hull(hull);
    public RoleBalance Role => DesignBalance.Role(role);

    // ---- Grid geometry ----
    /// Cells for a given size: 6 + 3 per size point — a fighter has 9, a titan ~96.
    public static void GridFor(int size, out int w, out int h)
    {
        int cells = 6 + 3 * Mathf.Max(1, size);
        w = Mathf.CeilToInt(Mathf.Sqrt(cells * 1.6f));
        h = Mathf.CeilToInt(cells / (float)w);
        if (h < 2) h = 2;
    }

    public int Width { get { GridFor(size, out int w, out _); return w; } }
    public int Height { get { GridFor(size, out _, out int h); return h; } }
    public bool InGrid(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height;
    public bool OnEdge(int x, int y) => x == 0 || y == 0 || x == Width - 1 || y == Height - 1;
    public bool OnBow(int x) => x == Width - 1;
    /// Does this tile face space? The grid's outer edge (see the header for why only the edge).
    public bool Exterior(int x, int y) => InGrid(x, y) && OnEdge(x, y);

    /// Weapons, point defence and drives must face outward; everything else may be buried in the hull.
    public static bool NeedsExterior(ComponentDef c)
        => c != null && (c.IsWeapon || c.kind == ComponentKind.Thruster || c.kind == ComponentKind.PointDefense);

    // ---- Firing arcs ----
    /// Does a system of this component have a facing and a firing arc? Guns and point defence.
    public static bool HasArc(ComponentDef c) => c != null && (c.IsWeapon || c.kind == ComponentKind.PointDefense);

    /// Full arc width in degrees (360 = all-round), from DesignBalance so it can be tuned in one place.
    public static float ArcOf(ComponentDef c)
    {
        if (c == null) return 360f;
        var b = DesignBalance.Current;
        float a;
        if (c.kind == ComponentKind.PointDefense) a = b.arcPointDefence;
        else if (!c.IsWeapon) a = 360f;
        else if (c.spinal) a = b.arcSpinal;
        else if (c.family == WeaponFamily.Hangar) a = b.arcHangar;
        else if (c.family == WeaponFamily.Explosive) a = b.arcGuided;
        else if (c.heavyMount) a = b.arcHeavy;
        else a = b.arcTurret;
        return Mathf.Clamp(a, 1f, 360f);
    }

    /// The AUTO facing of a primary at (x, y): outward from the edge it sits on, in 45° steps clockwise
    /// from the bow (+x). Atan2 on the grid's own axes, where +y (down) is starboard, gives exactly that;
    /// an interior tile (a primary that should not be there) faces ahead.
    public int AutoFacing(int x, int y)
    {
        int dx = x == Width - 1 ? 1 : x == 0 ? -1 : 0;
        int dy = y == Height - 1 ? 1 : y == 0 ? -1 : 0;
        if (dx == 0 && dy == 0) return 0;
        int deg = Mathf.RoundToInt(Mathf.Atan2(dy, dx) * Mathf.Rad2Deg / 45f) * 45;
        return ((deg % 360) + 360) % 360;
    }

    /// A system's facing in degrees clockwise from the bow (0, 45 … 315).
    public int FacingOf(List<ShipDesignPart> sys)
    {
        var prim = PrimaryOf(sys);
        if (prim == null) return 0;
        var c = ShipComponents.Get(prim.id);
        if (c != null && c.spinal) return 0;    // a spinal gun IS the keel
        if (prim.facing >= 1 && prim.facing <= 8) return (prim.facing - 1) * 45;
        return AutoFacing(prim.x, prim.y);
    }

    /// Turn the weapon / point-defence system at (x, y) by `steps` × 45° (+ = clockwise). False if there
    /// is nothing there that turns (no arc, or a spinal mount).
    public bool RotateFacing(int x, int y, int steps)
    {
        var sys = SystemAt(x, y);
        if (sys.Count == 0) return false;
        var c = ShipComponents.Get(sys[0].id);
        if (!HasArc(c) || c.spinal || steps == 0) return false;
        int step = FacingOf(sys) / 45;
        step = ((step + steps) % 8 + 8) % 8;
        var prim = PrimaryOf(sys);
        foreach (var m in sys) m.facing = 0;
        // Turned back to where auto would point it: store AUTO (0), not an explicit facing, so the layout
        // text is what it was and built ships are not flagged outdated for a change that changes nothing.
        prim.facing = step * 45 == AutoFacing(prim.x, prim.y) ? 0 : step + 1;
        return true;
    }

    /// "ahead", "starboard bow" … for readouts.
    public static string FacingName(int deg)
    {
        switch (((deg % 360) + 360) % 360)
        {
            case 0: return "ahead";
            case 45: return "starboard bow";
            case 90: return "starboard";
            case 135: return "starboard quarter";
            case 180: return "astern";
            case 225: return "port quarter";
            case 270: return "port";
            case 315: return "port bow";
            default: return deg + "°";
        }
    }

    /// Is a bearing (degrees clockwise from the bow) inside an arc of `width` centred on `facing`?
    public static bool InArc(float bearing, float facing, float width)
        => width >= 359.9f || Mathf.Abs(Mathf.DeltaAngle(bearing, facing)) <= width * 0.5f + 0.01f;

    /// May a system of `c` have its primary tile here?
    public bool PrimaryOk(ComponentDef c, int x, int y)
    {
        if (c == null) return true;
        if (c.spinal) return OnBow(x);
        return !NeedsExterior(c) || Exterior(x, y);
    }

    /// What a component's primary tile IS, for messages and the tile readout.
    public static string MountName(ComponentDef c)
    {
        if (c == null) return "core";
        switch (c.kind)
        {
            case ComponentKind.Weapon: return c.spinal ? "muzzle" : c.family == WeaponFamily.Hangar ? "launch door" : "turret";
            case ComponentKind.PointDefense: return "turret";
            case ComponentKind.Thruster: return "nozzle";
            case ComponentKind.Power: return "reactor core";
            case ComponentKind.Command: return "bridge";
            case ComponentKind.Shield: return "emitter";
            case ComponentKind.Sensor: return "dish";
            case ComponentKind.Armor: return "plate";
            case ComponentKind.Bay: return "hatch";
            default: return "core";
        }
    }

    public ShipDesignPart At(int x, int y)
    {
        foreach (var p in parts) if (p.x == x && p.y == y) return p;
        return null;
    }

    public ShipDesign Clone()
    {
        var d = new ShipDesign { name = name, hull = hull, role = role, size = size, isDefault = false };
        foreach (var p in parts) d.parts.Add(p.Copy());
        return d;
    }

    /// A compact copy of the layout, stored on every ship built to it (Unit.designLayout):
    /// "hull|role|size|id@x,y#g*/f;id@x,y#g;..." — `#g` is the tile's system, `*` marks its primary, `/f`
    /// its firing-arc facing (ShipDesignPart.facing, written only when set — an auto facing writes
    /// nothing, so a design nobody turned snapshots exactly as before arcs and is not "outdated").
    /// Ids never contain '|', '@', ',', ';', '#', '*' or '/'. Layouts from before systems have no `#g`;
    /// FromLayout reads every form.
    public string LayoutSnapshot()
    {
        var sb = new StringBuilder();
        sb.Append(hull).Append('|').Append(role ?? "").Append('|').Append(size).Append('|');
        for (int i = 0; i < parts.Count; i++)
        {
            var p = parts[i];
            if (i > 0) sb.Append(';');
            sb.Append(p.id).Append('@').Append(p.x).Append(',').Append(p.y);
            if (p.group > 0) sb.Append('#').Append(p.group);
            if (p.primary) sb.Append('*');
            if (p.primary && p.facing > 0) sb.Append('/').Append(p.facing);
        }
        return sb.ToString();
    }

    /// Rebuild a design from LayoutSnapshot's text (null if it can't be read). Old, group-less layouts
    /// come back with their systems rebuilt by Normalize, so their stats are what they were. `migrate`
    /// applies the load-time rule updates (MigrateRules); the designer's undo passes false, so stepping
    /// back through an edit never moves a tile the player left where it was.
    public static ShipDesign FromLayout(string text, string name, bool migrate = true)
    {
        if (string.IsNullOrEmpty(text)) return null;
        var f = text.Split('|');
        if (f.Length < 4 || !int.TryParse(f[2], out int sz)) return null;
        var d = new ShipDesign { name = name ?? "", hull = f[0], role = f[1], size = sz };
        if (f[3].Length > 0)
            foreach (var item in f[3].Split(';'))
            {
                int at = item.IndexOf('@'); if (at <= 0) continue;
                string rest = item.Substring(at + 1);
                int facing = 0;
                int slash = rest.IndexOf('/');
                if (slash >= 0)
                {
                    if (!int.TryParse(rest.Substring(slash + 1), out facing) || facing < 0 || facing > 8) facing = 0;
                    rest = rest.Substring(0, slash);
                }
                bool primary = rest.EndsWith("*");
                if (primary) rest = rest.Substring(0, rest.Length - 1);
                int group = 0;
                int hash = rest.IndexOf('#');
                if (hash >= 0)
                {
                    if (!int.TryParse(rest.Substring(hash + 1), out group)) group = 0;
                    rest = rest.Substring(0, hash);
                }
                var xy = rest.Split(',');
                if (xy.Length == 2 && int.TryParse(xy[0], out int x) && int.TryParse(xy[1], out int y))
                    d.parts.Add(new ShipDesignPart { id = item.Substring(0, at), x = x, y = y, group = group, primary = primary, facing = facing });
            }
        d.Normalize();
        if (migrate) d.MigrateRules();
        return d;
    }

    /// Rules that changed under saved designs, applied when a design or a built ship's layout is LOADED
    /// (FromDTO, FromLayout) — never during editing, where moving a tile behind the player's back would
    /// be a bug. Both the library copy and every ship's built layout go through the same steps from the
    /// same text, so they still compare equal (UnitManager.Outdated). True if anything moved.
    ///   2026-12-09: point defence must reach the outer edge. An enclosed PD run is moved to a free edge
    ///   cell, or swapped with an edge tile that has no facing rule — PD counts per tile, so moving it
    ///   changes nothing but where its turret looks out (the same RehomeEnclosed step that moves a legacy layout's buried drives).
    public bool MigrateRules()
    {
        bool moved = RehomeEnclosed(c => c.kind == ComponentKind.PointDefense);
        if (moved) Normalize();
        return moved;
    }

    /// Drop parts that fell outside the grid after a size change (or name a component that no longer
    /// exists), then re-knit the systems that may have split.
    public void Trim()
    {
        parts.RemoveAll(p => !InGrid(p.x, p.y) || ShipComponents.Get(p.id) == null);
        Normalize();
    }

    // ---- Systems ----
    static int Key(int x, int y) => x * 1000 + y;

    /// The next unused system number.
    public int NextGroup()
    {
        int n = 1;
        foreach (var p in parts) if (p.group >= n) n = p.group + 1;
        return n;
    }

    /// Every tile of one system.
    public List<ShipDesignPart> PartsOf(int group)
    {
        var l = new List<ShipDesignPart>();
        if (group > 0) foreach (var p in parts) if (p.group == group) l.Add(p);
        return l;
    }

    /// Every system on the design, each a list of its tiles. A design that is not normalized (a caller
    /// built parts by hand) is read through a normalized copy, so stats never lump two systems.
    public List<List<ShipDesignPart>> Systems()
    {
        foreach (var p in parts)
            if (p.group <= 0) { var c = Clone(); c.Normalize(); return c.Systems(); }
        var byGroup = new Dictionary<int, List<ShipDesignPart>>();
        var result = new List<List<ShipDesignPart>>();
        foreach (var p in parts)
        {
            if (!byGroup.TryGetValue(p.group, out var l)) { l = new List<ShipDesignPart>(); byGroup[p.group] = l; result.Add(l); }
            l.Add(p);
        }
        return result;
    }

    public static ShipDesignPart PrimaryOf(List<ShipDesignPart> sys)
    {
        if (sys == null || sys.Count == 0) return null;
        foreach (var p in sys) if (p.primary) return p;
        return sys[0];
    }

    /// Does this system meet its facing rule — any tile on the outer edge (spinal: on the bow)?
    /// "Any tile", not "the primary": the old rule let a gun bank reach the edge through its own cells,
    /// and a primary that has slipped inward is a Problem to fix, not a gun that silently stops firing.
    public bool SystemExposed(List<ShipDesignPart> sys)
    {
        if (sys == null || sys.Count == 0) return false;
        var c = ShipComponents.Get(sys[0].id);
        if (c == null) return false;
        if (c.spinal) { foreach (var p in sys) if (OnBow(p.x)) return true; return false; }
        if (!NeedsExterior(c)) return true;
        foreach (var p in sys) if (Exterior(p.x, p.y)) return true;
        return false;
    }

    /// Put the design's systems in order, after any edit or load:
    ///   1. A LEGACY layout (no tile has a system — saved before systems existed): a thruster run that
    ///      never reaches the edge is moved to a free edge cell, or swapped with an edge tile that has no
    ///      facing rule. Drives had no rule then, so without this an old ship would lose its speed;
    ///      moving a tile changes nothing else (stats are per tile, and weapons are never moved).
    ///   2. Tiles with no system join their connected same-component neighbours: every old contiguous
    ///      blob becomes ONE system, which is exactly the old weapon cluster, so damage and accuracy
    ///      bonuses come out the same as before. (One system per TILE would have dropped every cluster
    ///      bonus.)
    ///   3. A system is one connected run of one component: a split one (a tile erased from its middle)
    ///      becomes two, each keeping its own primary or getting one.
    ///   4. Exactly one primary per system, moved to a tile that meets the facing rule if it stands on
    ///      one that doesn't and a better one exists.
    public void Normalize()
    {
        // Two tiles on one cell can only come from a hand-edited file: the later one wins.
        var cell = new Dictionary<int, ShipDesignPart>();
        foreach (var p in parts) cell[Key(p.x, p.y)] = p;
        if (cell.Count != parts.Count) parts.RemoveAll(p => cell[Key(p.x, p.y)] != p);
        ShipDesignPart Get(int x, int y) => cell.TryGetValue(Key(x, y), out var hit) ? hit : null;

        bool legacy = parts.Count > 0 && parts.TrueForAll(p => p.group <= 0);
        if (legacy && RehomeEnclosed(c => c.kind == ComponentKind.Thruster))
        {
            cell.Clear();
            foreach (var p in parts) cell[Key(p.x, p.y)] = p;
        }

        int next = NextGroup();
        // 2. ungrouped runs
        foreach (var p in parts)
        {
            if (p.group > 0) continue;
            int g = next++;
            p.group = g;
            var q = new Queue<ShipDesignPart>(); q.Enqueue(p);
            while (q.Count > 0)
            {
                var cur = q.Dequeue();
                foreach (var d in Dirs)
                {
                    var n = Get(cur.x + d.x, cur.y + d.y);
                    if (n != null && n.group <= 0 && n.id == p.id) { n.group = g; q.Enqueue(n); }
                }
            }
        }
        // 3 + 4. connected runs of (group, id)
        var seen = new HashSet<ShipDesignPart>();
        var used = new HashSet<int>();
        foreach (var p in parts)
        {
            if (seen.Contains(p)) continue;
            var run = new List<ShipDesignPart>();
            var q = new Queue<ShipDesignPart>(); q.Enqueue(p); seen.Add(p);
            while (q.Count > 0)
            {
                var cur = q.Dequeue(); run.Add(cur);
                foreach (var d in Dirs)
                {
                    var n = Get(cur.x + d.x, cur.y + d.y);
                    if (n != null && n.group == p.group && n.id == p.id && seen.Add(n)) q.Enqueue(n);
                }
            }
            if (!used.Add(p.group))
            {
                int g = next++;
                used.Add(g);
                foreach (var m in run) m.group = g;
            }
            FixPrimary(run);
        }
    }

    void FixPrimary(List<ShipDesignPart> sys)
    {
        var c = ShipComponents.Get(sys[0].id);
        ShipDesignPart cur = null;
        foreach (var m in sys)
        {
            if (!m.primary) { m.facing = 0; continue; }   // a facing lives on the primary only
            if (cur == null) cur = m; else { m.primary = false; m.facing = 0; }
        }
        if (cur != null && PrimaryOk(c, cur.x, cur.y)) return;
        var best = BestPrimary(sys, c);
        // Keep the player's primary when no tile would be any better; else move it.
        if (cur != null && !PrimaryOk(c, best.x, best.y)) return;
        int keepFacing = 0;
        if (cur != null) { keepFacing = cur.facing; cur.primary = false; cur.facing = 0; }
        best.primary = true;
        best.facing = keepFacing;   // a turned battery stays turned when its turret moves
    }

    /// Where a system's primary should go: a tile meeting the facing rule if there is one — guns as far
    /// toward the bow as possible, drives toward the stern — else the tile nearest the system's middle.
    ShipDesignPart BestPrimary(List<ShipDesignPart> sys, ComponentDef c)
    {
        float cx = 0f, cy = 0f;
        foreach (var m in sys) { cx += m.x; cy += m.y; }
        cx /= sys.Count; cy /= sys.Count;
        ShipDesignPart best = null; float bestScore = float.MaxValue;
        foreach (var m in sys)
        {
            float score = Mathf.Abs(m.x - cx) + Mathf.Abs(m.y - cy);
            if (!PrimaryOk(c, m.x, m.y)) score += 10000f;
            if (c != null && c.IsWeapon) score -= m.x * 10f;
            else if (c != null && c.kind == ComponentKind.Thruster) score += m.x * 10f;
            if (best == null || score < bestScore) { best = m; bestScore = score; }
        }
        return best;
    }

    /// Step 1 of Normalize (thrusters, legacy layouts) and MigrateRules (point defence): every tile of
    /// a `which` component whose run never reaches the edge moves to the edge. True if anything moved.
    bool RehomeEnclosed(System.Predicate<ComponentDef> which)
    {
        bool moved = false;
        foreach (var t in parts)
        {
            var c = ShipComponents.Get(t.id);
            if (c == null || !which(c) || RunReachesEdge(t)) continue;
            // A free edge cell, stern first; else an edge tile with no facing rule, stern first.
            Vector2Int? to = null; ShipDesignPart swap = null;
            for (int x = 0; x < Width && to == null; x++)
                for (int y = 0; y < Height && to == null; y++)
                    if (OnEdge(x, y) && At(x, y) == null) to = new Vector2Int(x, y);
            if (to == null)
                for (int x = 0; x < Width && swap == null; x++)
                    for (int y = 0; y < Height && swap == null; y++)
                    {
                        if (!OnEdge(x, y)) continue;
                        var e = At(x, y);
                        var ec = e != null ? ShipComponents.Get(e.id) : null;
                        if (ec != null && !NeedsExterior(ec) && !ec.spinal) swap = e;
                    }
            if (to != null) { t.x = to.Value.x; t.y = to.Value.y; moved = true; }
            else if (swap != null)
            {
                int sx = swap.x, sy = swap.y;
                swap.x = t.x; swap.y = t.y; t.x = sx; t.y = sy;
                moved = true;
            }
        }
        return moved;
    }

    /// Does this tile's same-component run (within its own system, once it has one) touch the edge?
    bool RunReachesEdge(ShipDesignPart start)
    {
        var seen = new HashSet<int>();
        var q = new Queue<Vector2Int>();
        q.Enqueue(new Vector2Int(start.x, start.y)); seen.Add(Key(start.x, start.y));
        while (q.Count > 0)
        {
            var c = q.Dequeue();
            if (OnEdge(c.x, c.y)) return true;
            foreach (var d in Dirs)
            {
                int nx = c.x + d.x, ny = c.y + d.y;
                if (!InGrid(nx, ny) || !seen.Add(Key(nx, ny))) continue;
                var p = At(nx, ny);
                if (p != null && p.id == start.id && (start.group <= 0 || p.group == start.group)) q.Enqueue(new Vector2Int(nx, ny));
            }
        }
        return false;
    }

    // ---- Limits ----
    public int ComponentLimit
    {
        get
        {
            var h = Hull; if (h == null) return 0;
            float scale = h.size > 0 ? size / (float)h.size : 1f;
            return Mathf.Max(1, Mathf.RoundToInt(h.baseComponents * scale))
                 + TechEffects.FleetLogisticsLevel * DesignBalance.Current.componentLimitPerTech;
        }
    }

    public int CountedComponents => CountWith(null, -1, -1);

    /// Slots used if `id` were placed at (x, y) (null = as the design stands): every non-armour part is
    /// one slot, armour plates half a slot each (rounded up).
    public int CountWith(string id, int x, int y)
    {
        int n = 0, plates = 0;
        foreach (var p in parts)
        {
            if (id != null && p.x == x && p.y == y) continue;   // the cell being replaced
            var c = ShipComponents.Get(p.id); if (c == null) continue;
            if (c.kind == ComponentKind.Armor) plates++; else n++;
        }
        if (id != null)
        {
            var nc = ShipComponents.Get(id);
            if (nc != null) { if (nc.kind == ComponentKind.Armor) plates++; else n++; }
        }
        return n + (plates + 1) / 2;
    }

    // ---- Placement ----
    public bool CanPlace(string id, int x, int y, out string why)
    {
        why = null;
        var c = ShipComponents.Get(id);
        var h = Hull;
        if (c == null || h == null) { why = "unknown component"; return false; }
        if (!InGrid(x, y)) { why = "outside the hull"; return false; }
        if (!ShipComponents.Unlocked(c)) { why = $"not researched"; return false; }
        if (!ShipComponents.AllowedOn(c, h, out why)) return false;
        // The DESIGN's size, not the hull's nominal one: a size-5 destroyer is too small for a spinal mount.
        if (c.spinal && size < 6) { why = "a spinal mount needs a hull of size 6 or more"; return false; }
        var existing = At(x, y);
        if (c.spinal)
        {
            if (!OnBow(x)) { why = "spinal weapons sit on the bow edge (right-hand column)"; return false; }
            foreach (var p in parts)
            {
                var pc = ShipComponents.Get(p.id);
                if (pc != null && pc.spinal && p != existing) { why = "one spinal weapon per design"; return false; }
            }
        }
        int after = CountWith(id, x, y);
        if (after > ComponentLimit && after > CountedComponents)
        { why = $"component limit {ComponentLimit} reached (two armour plates fill one slot; Fleet Logistics raises it)"; return false; }
        return true;
    }

    /// Paint one tile. `group` <= 0 starts a NEW system here, and this tile is its primary, so it must
    /// meet the facing rule. Otherwise the tile joins that system, which must be the same component and
    /// touch the tile. Painting over another system's tile takes it from that system. `usedGroup` is the
    /// system the tile ended up in, for the next tile of the same stroke.
    public bool Paint(string id, int x, int y, int group, out int usedGroup, out string why)
    {
        usedGroup = group;
        var existing = At(x, y);
        if (group > 0 && existing != null && existing.group == group && existing.id == id) { why = null; return true; }
        if (!CanPlace(id, x, y, out why)) return false;
        var c = ShipComponents.Get(id);
        if (group > 0)
        {
            var members = PartsOf(group);
            if (members.Count == 0 || members[0].id != id) group = 0;   // the stroke's system is gone: start afresh
            else
            {
                if (c.spinal) { why = "a spinal mount is a single tile"; return false; }
                bool touches = members.Exists(m => Mathf.Abs(m.x - x) + Mathf.Abs(m.y - y) == 1);
                if (!touches) { why = "a system's tiles must touch each other"; return false; }
            }
        }
        if (group <= 0 && !PrimaryOk(c, x, y))
        {
            why = c.spinal ? "spinal weapons sit on the bow edge (right-hand column)"
                           : $"a {c.name}'s {MountName(c)} must face space: start it on the hull's outer edge";
            return false;
        }
        bool fresh = group <= 0;
        if (existing != null) parts.Remove(existing);
        if (fresh) group = NextGroup();
        parts.Add(new ShipDesignPart { x = x, y = y, id = id, group = group, primary = fresh });
        usedGroup = group;
        Normalize();   // the replaced tile may have split its old system or been its primary
        return true;
    }

    public void Remove(int x, int y)
    {
        if (parts.RemoveAll(p => p.x == x && p.y == y) > 0) Normalize();
    }

    /// Move a system's primary to another of its own tiles (the designer's drag), if that tile meets the
    /// component's facing rule.
    public bool MovePrimary(int fromX, int fromY, int toX, int toY, out string why)
    {
        why = null;
        var from = At(fromX, fromY); var to = At(toX, toY);
        if (from == null || to == null || from.group != to.group) { why = "drop it on another tile of the same system"; return false; }
        if (from == to) return false;
        var c = ShipComponents.Get(to.id);
        if (!PrimaryOk(c, toX, toY))
        { why = c != null && c.spinal ? "a spinal muzzle stays on the bow" : $"the {MountName(c)} must face space: pick a tile on the outer edge"; return false; }
        // The facing rides with the turret: a battery the player turned stays turned; an auto one now
        // faces out of its new edge.
        int keep = from.facing;
        foreach (var m in PartsOf(to.group)) { m.primary = m == to; m.facing = 0; }
        to.facing = keep;
        return true;
    }

    /// The system at this cell, or an empty list.
    public List<ShipDesignPart> SystemAt(int x, int y)
    {
        var p = At(x, y);
        return p != null ? PartsOf(p.group) : new List<ShipDesignPart>();
    }

    /// Does the system at this cell meet its facing rule?
    public bool Exposed(int x, int y) => SystemExposed(SystemAt(x, y));

    static readonly Vector2Int[] Dirs = { new Vector2Int(1, 0), new Vector2Int(-1, 0), new Vector2Int(0, 1), new Vector2Int(0, -1) };

    /// The weapon systems (the old "clusters", now one per painted system).
    public List<List<ShipDesignPart>> Clusters()
    {
        var result = new List<List<ShipDesignPart>>();
        foreach (var sys in Systems())
        {
            var c = ShipComponents.Get(sys[0].id);
            if (c != null && c.IsWeapon) result.Add(sys);
        }
        return result;
    }

    /// Every problem with the design as it stands; empty = savable.
    public List<string> Problems()
    {
        var list = new List<string>();
        var h = Hull;
        if (h == null) { list.Add("unknown hull"); return list; }
        if (string.IsNullOrWhiteSpace(name)) list.Add("needs a name");
        if (size < h.minSize || size > h.maxSize) list.Add($"size must be {h.minSize}–{h.maxSize}");
        var role0 = Role;
        if (role0 == null || role0.hull != hull) list.Add("pick a role");
        if (CountedComponents > ComponentLimit) list.Add($"{CountedComponents} components, limit {ComponentLimit}");
        foreach (var sys in Systems())
        {
            var c = ShipComponents.Get(sys[0].id);
            if (c == null) continue;
            var prim = PrimaryOf(sys);
            string at = $"{prim.x + 1},{prim.y + 1}";
            if (c.spinal)
            {
                if (!OnBow(prim.x)) list.Add($"{c.name} must be on the bow edge");
                if (sys.Count > 1) list.Add($"{c.name} is a single tile");
                if (size < 6) list.Add($"{c.name} needs a hull of size 6 or more");
            }
            else if (NeedsExterior(c))
            {
                if (!SystemExposed(sys)) list.Add($"{c.name} at {at} has no tile on the hull's outer edge");
                else if (!PrimaryOk(c, prim.x, prim.y)) list.Add($"{c.name} at {at}: its {MountName(c)} must be on the outer edge (drag it there)");
            }
            if (!ShipComponents.AllowedOn(c, h, out string why)) list.Add($"{c.name}: {why}");
        }
        var s = ShipDesignStats.Of(this);
        if (s.powerUse > s.powerGen + 0.01f) list.Add($"underpowered: needs {s.powerUse:0.#}, makes {s.powerGen:0.#} (weapons and shields run at {s.powerFactor * 100f:0}%)");
        return list;
    }

    // ---- Random names ----
    static readonly string[] NameA = { "Valiant", "Iron", "Silent", "Crimson", "Distant", "Bright", "Grim", "Swift", "Ardent", "Pale",
        "Stellar", "Hollow", "Vigilant", "Unbroken", "Restless", "Northern", "Solar", "Ember", "Frost", "Storm" };
    static readonly string[] NameB = { "Lance", "Warden", "Herald", "Spear", "Comet", "Anvil", "Talon", "Aegis", "Vanguard", "Corsair",
        "Sentinel", "Harrier", "Bastion", "Tempest", "Pilgrim", "Reaver", "Halberd", "Kestrel", "Dirge", "Monarch" };

    public static string RandomName(System.Random rng = null)
    {
        int a = rng != null ? rng.Next(NameA.Length) : Random.Range(0, NameA.Length);
        int b = rng != null ? rng.Next(NameB.Length) : Random.Range(0, NameB.Length);
        return NameA[a] + " " + NameB[b];
    }
}

// ============================================================================================
// LIVE STATS — everything the designer's stats panel shows, from hull + role + components.
// ============================================================================================
public class WeaponClusterStats
{
    public string id, name;
    public WeaponFamily family;
    public int count;
    public int group;            // the design system it came from (ShipDesignPart.group), for the designer's readout
    public float damage, fireRate, accuracy, tracking, range, perDay;   // perDay = expected damage per day vs evasion 0
    public bool exposed;
    public int facing;           // firing arc: degrees clockwise from the bow (ShipDesign.FacingOf)
    public float arc;            // full arc width in degrees, 360 = all-round (ShipDesign.ArcOf)
}

/// One point-defence system: its screen value and its field of fire. Combat hands each PD mount of the
/// built ship the arcs of the systems it stands for (FiringArcs.ForMounts).
public class PdSystemStats
{
    public string id, name;
    public int group, count, facing;
    public float value, arc;
    public bool exposed;
}

public class ShipDesignStats
{
    public float powerUse, powerGen, powerFactor = 1f;
    public float sensor, hp, armor, shield, shieldRegen, speed, evasion, supply;
    public float pdTracking, pdFlak, pdPdc;
    public float labor, survey, anomaly, mining, hangar, command, stealth;
    public float vsKinetic = 1f, vsEnergy = 1f, vsExplosive = 1f;
    public int metal, energy;
    public float damagePerDay;
    public List<WeaponClusterStats> weapons = new List<WeaponClusterStats>();
    public List<PdSystemStats> pdSystems = new List<PdSystemStats>();
    public List<string> roleBonuses = new List<string>();

    public static ShipDesignStats Of(ShipDesign d)
    {
        var s = new ShipDesignStats();
        var h = d.Hull; if (h == null) return s;
        var r = d.Role ?? new RoleBalance();
        int size = Mathf.Max(1, d.size);

        s.metal = h.metalPerSize * size; s.energy = h.energyPerSize * size;
        s.hp = h.baseHp + h.hpPerSize * size; s.armor = h.armorPerSize * size;
        s.sensor = 25f + 2f * size;
        float thrust = 0f, evasionAdd = 0f, armorWeight = 0f, vsK = 0f, vsE = 0f, vsX = 0f;

        // Per TILE, as always: a system's size scales its effect linearly. The only system-level rule
        // here is facing: a drive or point-defence system with no tile on the outer edge pushes / screens
        // nothing (it still costs, draws power and burns supply — it is installed, just useless).
        var systems = d.Systems();
        foreach (var sys in systems)
        {
            bool facing = d.SystemExposed(sys);
            var sc = ShipComponents.Get(sys[0].id);
            if (sc != null && sc.kind == ComponentKind.PointDefense)
                s.pdSystems.Add(new PdSystemStats
                {
                    id = sc.id, name = sc.name, group = sys[0].group, count = sys.Count, exposed = facing,
                    value = facing ? sc.pdValue * sys.Count : 0f, facing = d.FacingOf(sys), arc = ShipDesign.ArcOf(sc)
                });
            foreach (var p in sys)
            {
                var c = ShipComponents.Get(p.id); if (c == null) continue;
                s.metal += c.metal; s.energy += c.energy;
                if (c.power > 0f) s.powerUse += c.power; else s.powerGen -= c.power;
                s.supply += c.supply;
                s.hp += c.hp; s.armor += c.armor; s.shield += c.shield; s.shieldRegen += c.shieldRegen;
                if (c.kind != ComponentKind.Thruster || facing) { thrust += c.thrust; evasionAdd += c.evasion; }
                s.sensor += c.sensor;
                s.labor += c.labor; s.survey += c.survey; s.anomaly += c.anomaly; s.mining += c.mining;
                s.hangar += c.hangar; s.command += c.command; s.stealth += c.stealth;
                // A buried point-defence turret has no field of fire, so it screens nothing.
                bool screens = c.kind != ComponentKind.PointDefense || facing;
                if (screens && c.pd == PdType.Tracking) s.pdTracking += c.pdValue;
                else if (screens && c.pd == PdType.Flak) s.pdFlak += c.pdValue;
                else if (screens && c.pd == PdType.Pdc) s.pdPdc += c.pdValue;
                if (c.kind == ComponentKind.Armor) { armorWeight += c.armor; vsK += c.armor * c.vsKinetic; vsE += c.armor * c.vsEnergy; vsX += c.armor * c.vsExplosive; }
            }
        }
        if (armorWeight > 0f) { s.vsKinetic = vsK / armorWeight; s.vsEnergy = vsE / armorWeight; s.vsExplosive = vsX / armorWeight; }

        // An underpowered ship runs its weapons, shields and drives at the share it can feed.
        s.powerFactor = s.powerUse <= 0.01f ? 1f : Mathf.Clamp01(s.powerGen / s.powerUse);

        s.hp *= 1f + r.hp;
        s.armor *= 1f + r.armor;
        s.shield *= (1f + r.shields) * s.powerFactor;
        s.shieldRegen *= (1f + r.shieldRegen) * s.powerFactor;
        // NOT x TechEffects.SensorRangeMult: the fog (Visibility.PlayerSensorsSee) applies the Sensors techs
        // to every ship at run time, so baking them in here counted them twice for a designed ship.
        s.sensor *= 1f + r.sensors;
        // Speed: thrust against mass (size). Diminishing, so stacking thrusters helps but never doubles twice.
        s.speed = h.baseSpeed * (1f + Mathf.Sqrt(thrust * s.powerFactor / (size * 1.5f))) * (1f + r.speed);
        s.evasion = Mathf.Clamp((h.baseEvasion + evasionAdd / Mathf.Sqrt(size)) * (1f + r.evasion), 0f, 0.75f);
        s.hangar *= 1f + r.hangar;
        s.command *= 1f + r.command;
        float pdMult = 1f + r.pointDefense;
        s.pdTracking *= pdMult; s.pdFlak *= pdMult; s.pdPdc *= pdMult;
        foreach (var pds in s.pdSystems) pds.value *= pdMult;

        foreach (var cl in systems)
        {
            var c = ShipComponents.Get(cl[0].id);
            if (c == null || !c.IsWeapon) continue;
            int n = cl.Count;
            float clusterDmg = Mathf.Min(0.5f, 0.10f * (n - 1));
            float clusterAcc = Mathf.Min(0.15f, 0.03f * (n - 1));
            float dmg = c.damage * (1f + clusterDmg) * (1f + r.damage) * FamilyTechMult(c.family);
            if (c.spinal) dmg *= 0.5f + size / 12f;   // big hulls, big spinal mounts
            float rate = c.fireRate * (1f + r.fireRate) * s.powerFactor;
            float acc = Mathf.Min(0.98f, c.accuracy * (1f + clusterAcc) * (1f + r.accuracy));
            if (c.family == WeaponFamily.Energy) acc = Mathf.Min(acc, 0.98f);   // very high, never perfect
            bool exposed = d.SystemExposed(cl);
            var w = new WeaponClusterStats
            {
                id = c.id, name = c.name, family = c.family, count = n, group = cl[0].group, damage = dmg, fireRate = rate,
                accuracy = acc, tracking = Mathf.Clamp01(c.tracking + r.tracking), range = c.range * (1f + r.range),
                exposed = exposed, facing = d.FacingOf(cl), arc = ShipDesign.ArcOf(c)
            };
            // Planet weapons are not ship guns: a Planetcracker and a Bombardment Battery hit worlds
            // (Bombardment), not hulls, so neither adds to the ship's attack. (The battery used to count, and
            // out-gunned the railgun slot for slot.)
            bool shipGun = c.family != WeaponFamily.PlanetBuster && c.family != WeaponFamily.Bombard;
            w.perDay = exposed && shipGun ? dmg * rate * n * acc : 0f;
            s.weapons.Add(w);
            s.damagePerDay += w.perDay;
        }

        AddBonus(s, "damage", r.damage); AddBonus(s, "accuracy", r.accuracy); AddBonus(s, "evasion", r.evasion);
        AddBonus(s, "speed", r.speed); AddBonus(s, "sensors", r.sensors); AddBonus(s, "hull", r.hp);
        AddBonus(s, "armour", r.armor); AddBonus(s, "shields", r.shields); AddBonus(s, "shield regen", r.shieldRegen);
        AddBonus(s, "point defense", r.pointDefense); AddBonus(s, "range", r.range); AddBonus(s, "fire rate", r.fireRate);
        AddBonus(s, "tracking", r.tracking); AddBonus(s, "hangar output", r.hangar); AddBonus(s, "command", r.command);
        AddBonus(s, "damage vs smaller ships", r.damageVsSmall); AddBonus(s, "damage vs larger ships", r.damageVsLarge);
        AddBonus(s, "accuracy vs small craft", r.accuracyVsSmall); AddBonus(s, "fleet aura", r.fleetAura);
        return s;
    }

    static void AddBonus(ShipDesignStats s, string what, float v)
    { if (Mathf.Abs(v) > 0.0001f) s.roleBonuses.Add($"{(v > 0 ? "+" : "")}{v * 100f:0}% {what}"); }

    /// Upgrade techs that keep a starting weapon family viable (+15% each).
    public static float FamilyTechMult(WeaponFamily f)
    {
        switch (f)
        {
            case WeaponFamily.Kinetic: return TechManager.IsResearched("EN_KINETIC2") ? 1.15f : 1f;
            case WeaponFamily.Energy: return (TechManager.IsResearched("PH_LASER2") ? 1.15f : 1f) * (TechManager.IsResearched("HID_LUMEN") ? 1.10f : 1f);
            case WeaponFamily.Explosive: return TechManager.IsResearched("EN_WARHEAD2") ? 1.15f : 1f;
            default: return 1f;
        }
    }

    /// The outline's accuracy rule: energy barely cares about evasion, kinetic takes all of it, and
    /// explosives' tracking cancels part of it.
    public static float HitChance(WeaponClusterStats w, float targetEvasion)
    {
        targetEvasion = Mathf.Clamp01(targetEvasion);
        switch (w.family)
        {
            case WeaponFamily.Energy: return w.accuracy * (1f - targetEvasion * 0.3f);
            case WeaponFamily.Kinetic:
            case WeaponFamily.Bombard: return w.accuracy * (1f - targetEvasion);
            default: return w.accuracy * (1f - targetEvasion * (1f - w.tracking));
        }
    }

    /// The stats a built ship carries, on the catalogue's scale (Fighter HP 80 / attack 10, Cruiser 340 /
    /// 48, Dreadnought 950 / 92; speed 3-15). Re-tuned 2026-12-09 against the generated defaults: a
    /// standard Destroyer / Cruiser / Dreadnought now comes out near the Frigate / Cruiser / Dreadnought
    /// it replaces in cost, hull and attack (it was ~40% of their attack at 2-3x the metal). Speed is the
    /// designer's map speed scaled into the catalogue's band.
    public const float HealthToUnit = 0.5f, ArmorToUnit = 0.5f, AttackToUnit = 0.45f, SpeedToUnit = 0.75f;

    public void ToUnit(out int health, out int armorOut, out int attack, out int speedOut, out int sensorOut)
    {
        health = Mathf.Max(10, Mathf.RoundToInt(hp * HealthToUnit));
        armorOut = Mathf.Max(1, Mathf.RoundToInt(armor * ArmorToUnit));
        attack = Mathf.Max(0, Mathf.RoundToInt(damagePerDay * AttackToUnit));
        speedOut = Mathf.Clamp(Mathf.RoundToInt(speed * SpeedToUnit), 2, 15);
        sensorOut = Mathf.RoundToInt(sensor * 1.5f);   // a sensor suite lifts a hull past the fleet default (74)
    }

    /// The design's armament, for Weaponry.For(unit): every exposed, ship-to-ship weapon cluster as
    /// "id:damagePerDay", and the point-defence mounts as "pd:N". Planet weapons are not ship guns.
    public string WeaponsSnapshot()
    {
        var sb = new StringBuilder();
        foreach (var w in weapons)
        {
            if (!w.exposed || w.family == WeaponFamily.PlanetBuster || w.perDay <= 0f) continue;
            if (sb.Length > 0) sb.Append(';');
            sb.Append(w.id).Append(':').Append(w.perDay.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture));
        }
        int pd = Mathf.Clamp(Mathf.RoundToInt((pdTracking + pdFlak + pdPdc) / 7f), 0, 3);
        if (pd > 0) { if (sb.Length > 0) sb.Append(';'); sb.Append("pd:").Append(pd); }
        return sb.ToString();
    }

    /// Shield points on the catalogue's scale. -1 = the design has no shield generator: the ship gets
    /// none (Shields.MaxFor), rather than the class's default share — a designer choice must count.
    public int ShieldToUnit() => shield > 0.5f ? Mathf.Max(1, Mathf.RoundToInt(shield * HealthToUnit)) : -1;

    /// One-paragraph readout, used for tooltips and the shipyard catalogue.
    public string Summary()
    {
        var sb = new StringBuilder();
        sb.Append($"HP {hp:0} · Armour {armor:0} · Shields {shield:0} (+{shieldRegen:0.#}/day) · Speed {speed:0.#} · Evasion {evasion * 100f:0}%");
        sb.Append($" · Sensors {sensor:0} · {damagePerDay:0} dmg/day · Power {powerUse:0.#}/{powerGen:0.#}");
        return sb.ToString();
    }
}

// ============================================================================================
// THE DESIGN LIBRARY — every design the empire has, saved with the game.
//
// "At least one design must always remain per hull type; the last design cannot be deleted." Defaults
// exist for every hull: generated here, or saved from the sandbox (persistentDataPath/ship-defaults.json),
// which EnsureDefaults prefers when present.
// ============================================================================================
[System.Serializable]
public class ShipDesignDTO
{
    public string name, hull, role;
    public int size;
    public bool isDefault;
    public List<ShipDesignPart> parts = new List<ShipDesignPart>();
}

[System.Serializable]
public class ShipDesignListDTO { public List<ShipDesignDTO> designs = new List<ShipDesignDTO>(); }

public static class ShipDesignLibrary
{
    public const string DefaultsFile = "ship-defaults.json";
    static readonly List<ShipDesign> designs = new List<ShipDesign>();
    public static event System.Action OnChanged;
    /// Bumped on every change, for signatures that need to notice an in-place edit.
    public static int Version { get; private set; }
    static void Changed() { Version++; OnChanged?.Invoke(); }

    public static IReadOnlyList<ShipDesign> All => designs;

    public static IEnumerable<ShipDesign> ForHull(string hull)
    { foreach (var d in designs) if (d.hull == hull) yield return d; }

    public static bool Contains(ShipDesign d) => d != null && designs.Contains(d);

    public static ShipDesign Find(string name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        foreach (var d in designs) if (d.name == name) return d;
        return null;
    }

    public static int CountFor(string hull) { int n = 0; foreach (var d in designs) if (d.hull == hull) n++; return n; }

    public static bool HullUnlocked(HullBalance h)
        => h != null && (string.IsNullOrEmpty(h.unlockTech) || TechManager.IsResearched(h.unlockTech) || GameMode.DevMode);

    /// May a ship of this hull join a fleet as SUPPORT? Cruisers and battleships learn it from Fleet Logistics.
    public static bool CanSupport(HullBalance h)
        => h != null && (h.support || (!string.IsNullOrEmpty(h.supportTech) && TechManager.IsResearched(h.supportTech)));

    /// Support ships one flagship may lead (Fleet Logistics + command components).
    public static int SupportCapacity(ShipDesign flagship)
    {
        var b = DesignBalance.Current;
        int cap = b.supportCapacityBase + TechEffects.FleetLogisticsLevel * b.supportCapacityPerTech;
        if (flagship != null) cap += Mathf.RoundToInt(ShipDesignStats.Of(flagship).command);
        return cap;
    }

    public static bool Save(ShipDesign d, out string why)
    {
        why = null;
        var problems = d.Problems();
        // Underpowered is a warning, not a refusal: a ship that fires at 80% is a legitimate choice.
        problems.RemoveAll(p => p.StartsWith("underpowered"));
        if (problems.Count > 0) { why = problems[0]; return false; }
        // Ships remember their design by NAME, so two designs may not share one.
        foreach (var other in designs)
            if (other != d && other.name == d.name) { why = $"another design is already called \"{d.name}\""; return false; }
        if (!designs.Contains(d)) designs.Add(d);
        Changed();
        return true;
    }

    public static bool CanDelete(ShipDesign d, out string why)
    {
        why = null;
        if (d == null || !designs.Contains(d)) { why = "not saved"; return false; }
        if (CountFor(d.hull) <= 1) { why = "the last design of a hull type can't be deleted"; return false; }
        return true;
    }

    public static bool Delete(ShipDesign d, out string why)
    {
        if (!CanDelete(d, out why)) return false;
        designs.Remove(d);
        Changed();
        return true;
    }

    public static void Clear() { designs.Clear(); Changed(); }

    /// A saved design was renamed: every ship built from it, and every order for it, follows the name.
    public static void Renamed(string oldName, string newName)
    {
        if (string.IsNullOrEmpty(oldName) || oldName == newName) return;
        var um = UnitManager.Instance;
        if (um == null) return;
        foreach (var u in um.Units) if (u != null && u.designName == oldName) u.designName = newName;
        foreach (var o in um.BuildQueue) if (o != null && o.design == oldName) o.design = newName;
    }

    /// Every hull gets at least one design: the sandbox's saved default if there is one, otherwise a
    /// generated one built from the empire's best starting components.
    public static void EnsureDefaults()
    {
        var saved = LoadDefaultsFile();
        foreach (var h in DesignBalance.Current.hulls)
        {
            if (CountFor(h.id) > 0) continue;
            ShipDesign pick = null;
            // A sandbox default only if its guns are ones this empire can field: a defaults file saved with
            // lasers must not hand a Ballistic empire a standard design its shipyard refuses to build.
            if (saved != null) foreach (var s in saved) if (s.hull == h.id && WeaponsUnlocked(s)) { FitToLimit(s); pick = s; break; }
            designs.Add(pick ?? Generate(h));
        }
        Changed();
    }

    /// A design from before armour counted (2026-12-09) may now be over its component limit: take armour
    /// plates off — the last placed first — until it fits. Returns true if it changed. Non-armour parts
    /// are never touched; a design still over after that is left for the player to fix in the designer.
    public static bool FitToLimit(ShipDesign d)
    {
        if (d == null) return false;
        bool changed = false;
        while (d.CountedComponents > d.ComponentLimit)
        {
            int i = d.parts.FindLastIndex(p => ShipComponents.Get(p.id) is ComponentDef c && c.kind == ComponentKind.Armor);
            if (i < 0) break;
            d.parts.RemoveAt(i);
            changed = true;
        }
        if (changed) d.Normalize();   // a plate pulled from the middle of an armour system splits it
        return changed;
    }

    /// Fit every saved design (after a load, once research is restored — Fleet Logistics raises limits).
    public static void FitAllToLimits()
    {
        bool any = false;
        foreach (var d in designs) any |= FitToLimit(d);
        if (any) Changed();
    }

    static bool WeaponsUnlocked(ShipDesign d)
    {
        foreach (var p in d.parts)
        {
            var c = ShipComponents.Get(p.id);
            if (c != null && c.IsWeapon && !ShipComponents.Unlocked(c)) return false;
        }
        return true;
    }

    /// A sensible default, sized to the component limit (2026-12-09 rework): half the slots for the
    /// empire's starting weapon down the bow and top edges, drives, exactly enough fission reactors to
    /// feed them, a sensor suite if a slot is left on a hull of size 4+, and armour plates (two per slot)
    /// in whatever slots remain. Guns give way before drives, drives before the last gun. Ignores the
    /// tech gates on purpose: the hull itself is what's gated.
    public static ShipDesign Generate(HullBalance h)
    {
        var d = new ShipDesign { hull = h.id, size = h.size, isDefault = true, name = h.name + " (standard)" };
        foreach (var r in DesignBalance.RolesFor(h.id)) { d.role = r.id; break; }
        string weapon = EmpireStart.Weapon == StartingWeapon.Energy ? "laser"
                      : EmpireStart.Weapon == StartingWeapon.Ballistic ? "autocannon" : "missile";
        float Draw(string id) { var c = ShipComponents.Get(id); return c != null ? Mathf.Max(0f, c.power) : 0f; }
        var fission = ShipComponents.Get("pwr_fission");
        float perReactor = fission != null ? Mathf.Max(1f, -fission.power) : 6f;
        int Reactors(int wn, int tn, int sn) => Mathf.CeilToInt((wn * Draw(weapon) + tn * Draw("thr_chem") + sn * Draw("sensor")) / perReactor - 0.001f);

        int limit = d.ComponentLimit;
        int W = Mathf.Max(1, limit / 2), T = Mathf.Max(1, h.size / 6);
        // Guns give way first, then drives (base speed still moves a hull; the 2-slot fighter flies on it).
        while (W + T + Reactors(W, T, 0) > limit && (W > 1 || T > 0)) { if (W > 1) W--; else T--; }
        var sensorDef = ShipComponents.Get("sensor");
        int S = h.size >= 4 && sensorDef != null && ShipComponents.Unlocked(sensorDef)
                && W + T + Reactors(W, T, 1) + 1 <= limit ? 1 : 0;
        int R = Reactors(W, T, S);

        int w = d.Width, ht = d.Height;
        int placed = 0;
        // Weapons down the bow edge, then along the top edge: all on the outer edge, and adjacent, so they
        // are one battery (one system) — the same cluster the generator always made.
        for (int y = 0; y < ht && placed < W; y++) { d.parts.Add(new ShipDesignPart { x = w - 1, y = y, id = weapon }); placed++; }
        for (int x = w - 2; x >= 0 && placed < W; x--) { d.parts.Add(new ShipDesignPart { x = x, y = 0, id = weapon }); placed++; }
        // Drives on the stern edge, bottom up, then along the bottom edge: a nozzle must face space.
        var stern = new List<Vector2Int>();
        for (int y = ht - 1; y >= 0; y--) if (d.At(0, y) == null) stern.Add(new Vector2Int(0, y));
        for (int x = 1; x < w - 1; x++) if (d.At(x, ht - 1) == null) stern.Add(new Vector2Int(x, ht - 1));
        for (int i = 0; i < T && i < stern.Count; i++) d.parts.Add(new ShipDesignPart { x = stern[i].x, y = stern[i].y, id = "thr_chem" });
        var free = new List<Vector2Int>();
        for (int y = 0; y < ht; y++) for (int x = 0; x < w; x++) if (d.At(x, y) == null) free.Add(new Vector2Int(x, y));
        int fi = 0;
        void Put(string id) { if (fi < free.Count) { d.parts.Add(new ShipDesignPart { x = free[fi].x, y = free[fi].y, id = id }); fi++; } }
        for (int i = 0; i < R; i++) Put("pwr_fission");
        if (S > 0) Put("sensor");
        // Armour in the slots left: two plates per slot, never past the limit.
        while (fi < free.Count && d.CountWith("arm_composite", free[fi].x, free[fi].y) <= limit) Put("arm_composite");
        // Every same-component run becomes one system, with its primary on the right tile.
        d.Normalize();
        return d;
    }

    // ---- save / load ----
    public static ShipDesignDTO ToDTO(ShipDesign d)
    {
        var dto = new ShipDesignDTO { name = d.name, hull = d.hull, role = d.role, size = d.size, isDefault = d.isDefault };
        foreach (var p in d.parts) dto.parts.Add(p.Copy());
        return dto;
    }

    public static ShipDesign FromDTO(ShipDesignDTO dto)
    {
        var d = new ShipDesign { name = dto.name, hull = dto.hull, role = dto.role, size = dto.size, isDefault = dto.isDefault };
        if (dto.parts != null) foreach (var p in dto.parts) if (p != null) d.parts.Add(p.Copy());
        d.Trim();   // and Normalize: a pre-systems library design gets its systems here
        d.MigrateRules();   // e.g. enclosed point defence moves to the edge (same steps FromLayout takes)
        return d;
    }

    public static List<ShipDesignDTO> Export()
    {
        var l = new List<ShipDesignDTO>();
        foreach (var d in designs) l.Add(ToDTO(d));
        return l;
    }

    public static void Import(List<ShipDesignDTO> list)
    {
        designs.Clear();
        if (list != null) foreach (var dto in list) if (DesignBalance.Hull(dto.hull) != null) designs.Add(FromDTO(dto));
        EnsureDefaults();
    }

    /// Sandbox: "save these as the hull defaults" — the first design of each hull, written beside the saves.
    public static bool SaveDefaultsFile(out string where)
    {
        where = System.IO.Path.Combine(Application.persistentDataPath, DefaultsFile);
        var dto = new ShipDesignListDTO();
        foreach (var h in DesignBalance.Current.hulls)
            foreach (var d in designs) if (d.hull == h.id) { var x = ToDTO(d); x.isDefault = true; dto.designs.Add(x); break; }
        try { System.IO.File.WriteAllText(where, JsonUtility.ToJson(dto, true)); return true; }
        catch (System.Exception e) { Debug.LogWarning($"[ShipDesignLibrary] could not save defaults: {e.Message}"); return false; }
    }

    static List<ShipDesign> LoadDefaultsFile()
    {
        try
        {
            string path = System.IO.Path.Combine(Application.persistentDataPath, DefaultsFile);
            if (!System.IO.File.Exists(path)) return null;
            var dto = JsonUtility.FromJson<ShipDesignListDTO>(System.IO.File.ReadAllText(path));
            if (dto?.designs == null) return null;
            var l = new List<ShipDesign>();
            foreach (var x in dto.designs) if (DesignBalance.Hull(x.hull) != null) l.Add(FromDTO(x));
            return l;
        }
        catch (System.Exception e) { Debug.LogWarning($"[ShipDesignLibrary] defaults file unreadable: {e.Message}"); return null; }
    }
}
