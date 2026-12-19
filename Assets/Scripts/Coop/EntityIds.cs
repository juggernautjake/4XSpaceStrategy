using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// ENTITY IDS — one stable name for everything a player command can refer to (co-op step 1, 2026-12-19)
//
// A command that crosses the network (docs/coop-plan.md) cannot carry a Unit or a CelestialBody: the
// object only exists in the memory of the machine that made it. It carries an id, and the host turns
// the id back into its own object. Every id here survives a save and a load:
//
//   Faction        Faction.id (the fixed roster, FactionManager.Get).
//   Star system    its index in Galaxy.systems (saved in order).
//   Body           BodyKey = (system index + 1) * 65536 + CelestialBody.id. Body ids restart at 0 in every
//                  system, so the id alone is ambiguous (see UnitManager.SysKey); system 0 = no galaxy.
//   Unit           Unit.id (UnitDTO.id; UnitManager restores its counter past the highest).
//   Building       (BodyKey, origin x, origin y) — PlacedBuilding.x/y, saved with the body.
//   Build site     (BodyKey, first cell) — SurfaceBuildJob.cells never overlap another job's.
//   Squadron       1..Squadrons.Count, Fleet 1..Fleets.Count (saved: SquadronOrdersDTO / FleetDTO).
//   Ship order     BuildOrder.id (saved since 2026-12-19: BuildOrderDTO.id).
//   Research       the tech id string (ResearchOrder.id).
//   Terraform job  (BodyKey, TerraformProjectType) — one project of a type per world.
//   Ship design    its name (ShipDesignLibrary.Find).
//
// Lookups are cached and self-checking: a cache entry is used only if it still names the same object,
// so a ship destroyed or a galaxy reloaded since the last lookup never returns a stale reference.
// ============================================================================================
public static class EntityIds
{
    public const int None = -1;

    // ---------------- Factions / systems ----------------
    public static int FactionId(Faction f) => f != null ? f.id : None;
    public static Faction Faction(int id) => FactionManager.Get(id);

    public static int SystemIndex(StarSystemData s)
    {
        var g = SystemContext.Galaxy;
        return s != null && g != null ? g.systems.IndexOf(s) : None;
    }

    public static StarSystemData System(int index)
    {
        var g = SystemContext.Galaxy;
        return g != null && index >= 0 && index < g.systems.Count ? g.systems[index] : null;
    }

    // ---------------- Bodies ----------------
    public static int BodyKey(CelestialBody b)
    {
        if (b == null) return None;
        if (b.id < 0 || b.id > 0xFFFF) { Debug.LogWarning($"EntityIds: body id {b.id} ({b.name}) is outside 0..65535"); return None; }
        return (UnitManager.SysKey(b) << 16) | b.id;
    }

    static readonly Dictionary<int, CelestialBody> bodies = new Dictionary<int, CelestialBody>();
    static Galaxy bodiesFor;
    static int bodiesCount;

    public static CelestialBody Body(int key)
    {
        if (key < 0) return null;
        var g = SystemContext.Galaxy;
        if (g != bodiesFor) { bodies.Clear(); bodiesFor = g; }
        if (bodies.TryGetValue(key, out var hit) && hit != null && hit.id == (key & 0xFFFF)
            && UnitManager.SysKey(hit) == (key >> 16)) return hit;
        if (bodies.Count == 0 || bodiesCount != SystemContext.Bodies.Count || hit != null) RebuildBodies();
        return bodies.TryGetValue(key, out hit) ? hit : FindBodySlow(key);
    }

    static void RebuildBodies()
    {
        bodies.Clear();
        bodiesCount = SystemContext.Bodies.Count;
        var g = SystemContext.Galaxy;
        if (g != null)
        {
            for (int i = 0; i < g.systems.Count; i++)
            {
                if (g.systems[i] == null) continue;
                foreach (var b in g.systems[i].AllBodies()) Add(b, i + 1);
            }
            return;
        }
        foreach (var b in SystemContext.AllBodies()) Add(b, 0);
    }

    static void Add(CelestialBody b, int sys1)
    {
        if (b == null || b.id < 0 || b.id > 0xFFFF) return;
        int k = (sys1 << 16) | b.id;
        if (!bodies.ContainsKey(k)) bodies[k] = b;
    }

    // A body added since the last rebuild (a moon spawned by the sandbox, a station world): scan once.
    static CelestialBody FindBodySlow(int key)
    {
        foreach (var b in SystemContext.AllBodies())
            if (b != null && b.id == (key & 0xFFFF) && UnitManager.SysKey(b) == (key >> 16)) { bodies[key] = b; return b; }
        return null;
    }

    // ---------------- Units ----------------
    // Cache: unit id -> index in UnitManager.Units, checked on every hit (the list is reordered by removals).
    static readonly Dictionary<int, int> unitSlot = new Dictionary<int, int>();

    public static int UnitId(Unit u) => u != null ? u.id : None;

    public static Unit Unit(int id)
    {
        var list = UnitManager.Instance != null ? UnitManager.Instance.Units : null;
        if (list == null || id < 0) return null;
        if (unitSlot.TryGetValue(id, out int i) && i < list.Count && list[i] != null && list[i].id == id) return list[i];
        for (int k = 0; k < list.Count; k++)
            if (list[k] != null && list[k].id == id) { unitSlot[id] = k; return list[k]; }
        unitSlot.Remove(id);
        return null;
    }

    public static int[] UnitIds(IEnumerable<Unit> group)
    {
        if (group == null) return new int[0];
        var ids = new List<int>();
        foreach (var u in group) if (u != null) ids.Add(u.id);
        return ids.ToArray();
    }

    /// The units named, in the order named; ids that no longer resolve are dropped (counted in `missing`).
    public static List<Unit> Units(int[] ids, out int missing)
    {
        missing = 0;
        var list = new List<Unit>();
        if (ids == null) return list;
        foreach (int id in ids)
        {
            var u = Unit(id);
            if (u != null) list.Add(u); else missing++;
        }
        return list;
    }

    // ---------------- Buildings and build sites ----------------
    public static PlacedBuilding Building(CelestialBody b, int x, int y)
    {
        if (b == null) return null;
        foreach (var p in SurfaceBuildManager.On(b))
            if (p != null && p.x == x && p.y == y) return p;
        return null;
    }

    public static SurfaceBuildJob Job(CelestialBody b, int x, int y)
    {
        var list = SurfaceBuildQueue.Peek(b);
        if (list == null) return null;
        foreach (var job in list)
            if (job?.cells != null && job.cells.Count > 0 && job.cells[0].x == x && job.cells[0].y == y) return job;
        return null;
    }

    public static Vector2Int JobAnchor(SurfaceBuildJob job)
        => job?.cells != null && job.cells.Count > 0 ? job.cells[0] : new Vector2Int(-1, -1);

    // ---------------- Orders, designs, terraforming ----------------
    public static BuildOrder ShipOrder(int id)
    {
        var um = UnitManager.Instance;
        if (um == null) return null;
        foreach (var o in um.BuildQueue) if (o != null && o.id == id) return o;
        return null;
    }

    public static ShipDesign Design(string name, int indexHint)
    {
        var all = ShipDesignLibrary.All;
        if (indexHint >= 0 && indexHint < all.Count && all[indexHint] != null && all[indexHint].name == name) return all[indexHint];
        return ShipDesignLibrary.Find(name);
    }

    public static int DesignIndex(ShipDesign d)
    {
        var all = ShipDesignLibrary.All;
        for (int i = 0; i < all.Count; i++) if (all[i] == d) return i;
        return None;
    }

    public static TerraformJob Terraform(CelestialBody b, int type)
    {
        var jobs = TerraformManager.Instance != null ? TerraformManager.Instance.JobsFor(b) : null;
        if (jobs == null) return null;
        foreach (var j in jobs) if (j != null && (int)j.type == type) return j;
        return null;
    }

    // ---------------- Cells ----------------
    public static int[] PackCells(IEnumerable<Vector2Int> cells)
    {
        var list = new List<int>();
        if (cells != null) foreach (var c in cells) { list.Add(c.x); list.Add(c.y); }
        return list.ToArray();
    }

    public static List<Vector2Int> UnpackCells(int[] packed)
    {
        var list = new List<Vector2Int>();
        if (packed == null) return list;
        for (int i = 0; i + 1 < packed.Length; i += 2) list.Add(new Vector2Int(packed[i], packed[i + 1]));
        return list;
    }
}
