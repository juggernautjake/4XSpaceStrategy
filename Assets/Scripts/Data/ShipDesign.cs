using System.Collections.Generic;
using System.Text;
using UnityEngine;

// ============================================================================================
// SHIP DESIGNS (2026-12-08 outline §8)
//
// A design = hull type + role + size + component tiles painted FREEFORM on an open canvas (2026-12-09;
// before that a fixed W×H rectangle sized by the hull size). x across, y down, one tile per cell, the bow
// to the right (+x). The ship's SHAPE is the set of painted tiles, and it must be ONE piece (4-connected).
//
// INTERIOR SPACE is a fixed budget per hull class (DesignBalance.InteriorOf: squadrons 12 … battleships
// 100 … titans 180), plus Fleet Logistics. Every non-armour tile uses one; ARMOUR (and the Hull Frame)
// uses none but has mass. The size slider no longer changes the interior — it still sets hull HP, cost,
// mass, spinal damage and shipyard needs.
//
// OPEN SPACE: an empty cell joined to the canvas border through empty cells (Outside). An enclosed
// pocket is not space. A tile is EXTERIOR if it touches open space on a side (Exterior).
//
// OLD SAVES (ConvertLegacy): a layout/DTO without the freeform marker is moved onto the canvas, centred,
// every tile where it was; the cells it left empty become Hull Frame, so the outline, which tiles face
// space, auto facings and spinal mounts come out exactly as before.
//
// COMPONENT SYSTEMS (2026-12-09, Star Ruler 2 on square tiles). Tiles are painted as SYSTEMS: every
// tile carries a `group` (which system it belongs to) and one tile per system is its PRIMARY — the
// turret, the nozzle, the reactor core — placed first; the rest are the system's sub-grid. Two systems
// of the same component may sit side by side and stay separate (the designer draws a wall between
// them). A system is always one connected run of one component; Normalize keeps it that way.
//
// THE GRID RULES, all in Problems/Stats:
//   - Weapons, point defence and thrusters face OUTWARD: their primary tile must touch open space
//     DIRECTLY — armour or frame over its face does not count (plating can't cover a muzzle). A system
//     with no exterior tile does not fire / screen / push. Reactors, shields, bridges, armour and the
//     rest may be fully enclosed by anything.
//   - FIRING ARCS (2026-12-09). Every weapon and point-defence system has a FACING — eight steps of 45°,
//     clockwise from the bow as the designer draws it (bow right, +y down = starboard), stored on its
//     primary tile — and an ARC width from its component (ArcOf: turrets wide, heavy guns narrow, spinal
//     along the keel, guided launchers widest; numbers in DesignBalance). Facing 0 on the tile means
//     AUTO: outward toward the open space the primary touches (space ahead → ahead, on a side → abeam,
//     astern → astern, two sides → diagonal), so it follows the primary when it moves, and every layout
//     saved before arcs reads as auto. A spinal mount always faces ahead. Combat (FiringArcs,
//     CombatManager) fires a mount only at a target inside its arc, measured against the hull's heading.
//   - A weapon system's size scales it: n tiles fire as n guns, and every extra tile adds +10% damage
//     and +3% accuracy to the whole system (cap +50% / +15%) — the old "cluster" bonus, now per painted
//     system rather than per contiguous blob, so an old layout keeps its numbers (see Normalize).
//     Everything else is per tile: a 4-tile reactor makes four reactors' power.
//   - A SPINAL weapon is a one-tile system with nothing of the ship ahead of it in its row (OnBow), one
//     per design; its damage grows with the hull's size. Designs under size 8 cannot mount one (2026-12-14
//     Master Outline sizes: DesignBalance.SpinalMinSize; it was 6 on the old hull table).
//   - INTERIOR (InteriorWith): every non-armour TILE is one, armour none. Counting systems instead would
//     have made one 20-tile gun cost a single tile.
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
    /// Ship Design v3 §2 cell shape (ShipDesign.ShapeSquare … ShapeMax): 0 = full square — every tile before
    /// v3 (JsonUtility fills a missing byte with 0). Carried in the layout's "|C" section (ShipDesignV3.cs).
    public byte shape;
    // 2026-12-14 (3D lattice designer, dev-requests/planning/2026-12-14-designer-3d-plan.md §2): the LAYER
    // (+ = dorsal / up), ShipDesign.LayerMin..LayerMax. 0 for every design made before the lattice
    // (JsonUtility fills a missing int with 0), so every old 2D design IS layer 0 — no conversion step.
    public int z;
    /// Orientation of a DIRECTIONAL piece (ShipDesign.IsDirectional: drives, shaped armour / frame) in 90°
    /// steps: bits 0-1 yaw (quarter turns clockwise seen from above, 0 = toward the bow), bits 2-3 pitch
    /// (quarter turns nose-up). No roll. Always 0 on a cube (Normalize clears it). Written "^r" in the layout.
    /// 2026-12-14 designer mirror: bit 4 (16, ShipDesign.RotFlipBit) = the piece's own geometry is REFLECTED
    /// across its keel plane (local starboard <-> port) before the rotation, so a mirror twin of a one-sided
    /// piece (corner plate, delta wing) is its true mirror image, not the same piece on the other side.
    public byte rot;

    public ShipDesignPart Copy() => new ShipDesignPart { x = x, y = y, z = z, id = id, group = group, primary = primary, facing = facing, shape = shape, rot = rot };
}

/// Partial: the v3 layout sections, mounts, attachments, skin and hashes live in ShipDesignV3.cs.
public partial class ShipDesign
{
    public string name = "New Design";
    public string hull = "Corvette";
    public string role = "";
    public int size = 2;
    public bool isDefault;           // generated or saved as the hull's default (sandbox)
    /// Dev Mode "Design as" (2026-12-10): the species (SpeciesDatabase index 0..4) whose civ style the ship is
    /// drawn in; -1 = the owner's species (every design before it, and the default). Carried in LayoutSnapshot
    /// ("|S<n>", only when set), so a built ship keeps it (Unit.designLayout) and the model cache keys on it.
    public int species = -1;
    public List<ShipDesignPart> parts = new List<ShipDesignPart>();

    public HullBalance Hull => DesignBalance.Hull(hull);
    public RoleBalance Role => DesignBalance.Role(role);
    /// 2026-12-14: the size on the formulas every hull shares (mass, base sensor, spinal damage, FTL drive need,
    /// build time and power): size x the hull's sizeWeight (DesignBalance.WeightedSize). Equal to size except
    /// on the hulls the Master Outline grew, where it is the old-table size (a standard Titan 60 -> 30).
    public float WeightedSize => DesignBalance.WeightedSize(Hull, size);

    // ---- The canvas (freeform, 2026-12-09) ----
    /// The open design canvas, in tiles: room for the largest hull's interior and its armour in any
    /// reasonable shape. Bow = +x (right), +y (down) = starboard.
    public const int CanvasW = 40, CanvasH = 28;
    /// Bare structure (ShipComponents): armour-class, so it uses no interior space. An old fixed-grid
    /// design gets it in the cells it left empty (ConvertLegacy).
    public const string FrameId = "hull_frame";

    public static bool InCanvas(int x, int y) => x >= 0 && y >= 0 && x < CanvasW && y < CanvasH;
    public bool InGrid(int x, int y) => InCanvas(x, y);

    // ---- The 3D lattice (2026-12-14, dev-requests/planning/2026-12-14-designer-3d-plan.md) ----
    // The canvas is now one LAYER of a CanvasW × CanvasH × LayerCount lattice; z = layer, + = dorsal (up).
    // Every design made before sits on layer 0, so it has room above and below without moving.
    //
    // THE RULES IN 3D, built so a ONE-LAYER design behaves exactly as before:
    //   - open space is flooded PER LAYER from that layer's canvas border (each layer is a deck plan);
    //   - a tile is EXTERIOR if a side face in its own layer meets open space (the 2D rule), OR — only once the
    //     design spans two or more layers (IsLayered) — its top / bottom face meets an empty cell that is open
    //     space in ITS layer (or the lattice's edge). A flat design keeps the old "implied deck plating".
    //   - pieces and systems join face to face (6 neighbours); a spinal needs nothing ahead in its row AND layer;
    //   - facings and arcs stay horizontal (bearing from the bow).
    public const int LayerMin = -6, LayerMax = 6, LayerCount = LayerMax - LayerMin + 1;
    public static bool InLayers(int z) => z >= LayerMin && z <= LayerMax;
    public static bool InLattice(int x, int y, int z) => InCanvas(x, y) && InLayers(z);
    public bool InGrid(int x, int y, int z) => InLattice(x, y, z);

    /// A unique int per lattice cell; layer 0 gives the old 2D key (x * 1000 + y), so 2D callers still match.
    public static int CellKey(int x, int y, int z) => x * 1000 + y + z * 1000000;

    /// Armour (and the hull frame) is the ship's skin: no interior space, but mass.
    public static bool IsArmour(ComponentDef c) => c != null && c.kind == ComponentKind.Armor;

    // Open space, cached against the shape (ShapeSig): parts is a public list edited in place, so the
    // cache is checked by content, not by a dirty flag someone could forget to set.
    long outsideSig = long.MinValue;

    long ShapeSig()
    {
        unchecked
        {
            long a = parts.Count * 1000003L, b = 0, s = 0;
            foreach (var p in parts) { long k = Key(p.x, p.y, p.z) + 7; s += k; b ^= k * 2654435761L; a += k * k; }
            return a * 31 + b * 17 + s;
        }
    }

    /// Is this cell open SPACE — empty, and joined to its LAYER's canvas border through empty cells of that
    /// layer? A pocket enclosed by the hull is empty but not space. Off the lattice is space.
    public bool Outside(int x, int y) => Outside(x, y, 0);

    public bool Outside(int x, int y, int z)
    {
        if (!InLattice(x, y, z)) return true;
        return OutsideMap(z)[y * CanvasW + x];
    }

    /// Layer 0's open-space mask (every design before the lattice). See OutsideMap(z).
    public bool[] OutsideMap() => OutsideMap(0);

    /// One layer's open-space mask (index y * CanvasW + x), rebuilt only when the shape changed. For callers
    /// that test many cells at once: one shape check instead of one per cell. Read it, don't write it. A layer
    /// with no tiles is all open (one shared array). Off the lattice: the shared all-open array.
    public bool[] OutsideMap(int z)
    {
        RefreshShapeCache();
        if (!InLayers(z)) return AllOpen;
        return outsideLayers[z - LayerMin] ?? AllOpen;
    }

    static bool[] allOpen;
    static bool[] AllOpen
    {
        get
        {
            if (allOpen == null) { allOpen = new bool[CanvasW * CanvasH]; for (int i = 0; i < allOpen.Length; i++) allOpen[i] = true; }
            return allOpen;
        }
    }

    bool[][] outsideLayers;
    bool layeredCache;

    /// Does the design use two or more layers? Only then do top / bottom faces count as exterior.
    public bool IsLayered { get { RefreshShapeCache(); return layeredCache; } }

    void RefreshShapeCache()
    {
        long sig = ShapeSig();
        if (outsideLayers != null && sig == outsideSig) return;
        outsideSig = sig;
        if (outsideLayers == null) outsideLayers = new bool[LayerCount][];
        int firstZ = int.MinValue; layeredCache = false;
        var used = new bool[LayerCount];
        foreach (var p in parts)
        {
            if (!InLayers(p.z)) continue;
            used[p.z - LayerMin] = true;
            if (firstZ == int.MinValue) firstZ = p.z; else if (p.z != firstZ) layeredCache = true;
        }
        for (int li = 0; li < LayerCount; li++)
        {
            if (!used[li]) { outsideLayers[li] = null; continue; }
            var mask = outsideLayers[li];
            if (mask == null) { mask = new bool[CanvasW * CanvasH]; outsideLayers[li] = mask; }
            FloodLayer(li + LayerMin, mask);
        }
    }

    /// The old 2D flood, on one layer: every empty cell joined to the canvas border through empty cells.
    void FloodLayer(int z, bool[] mask)
    {
        System.Array.Clear(mask, 0, mask.Length);
        var filled = new bool[CanvasW * CanvasH];
        foreach (var p in parts) if (p.z == z && InCanvas(p.x, p.y)) filled[p.y * CanvasW + p.x] = true;
        var open = new Queue<int>();
        void Seed(int sx, int sy)
        {
            int k = sy * CanvasW + sx;
            if (!filled[k] && !mask[k]) { mask[k] = true; open.Enqueue(k); }
        }
        for (int bx = 0; bx < CanvasW; bx++) { Seed(bx, 0); Seed(bx, CanvasH - 1); }
        for (int by = 0; by < CanvasH; by++) { Seed(0, by); Seed(CanvasW - 1, by); }
        while (open.Count > 0)
        {
            int cur = open.Dequeue();
            int ix = cur % CanvasW, iy = cur / CanvasW;
            if (ix > 0) Seed(ix - 1, iy);
            if (ix < CanvasW - 1) Seed(ix + 1, iy);
            if (iy > 0) Seed(ix, iy - 1);
            if (iy < CanvasH - 1) Seed(ix, iy + 1);
        }
    }

    /// Does this tile touch open space on a side? Armour and frame are hull, not space: a gun with
    /// plating over every face does not.
    public bool Exterior(int x, int y) => Exterior(x, y, 0);

    /// The 3D rule (see the lattice notes above): a side face in its own layer on open space; on a LAYERED
    /// design also a top / bottom face on an empty cell that is open space in its layer (or off the lattice).
    public bool Exterior(int x, int y, int z)
    {
        if (!InLattice(x, y, z)) return false;
        var m = OutsideMap(z);   // one shape check for all four sides
        if (x + 1 >= CanvasW || m[y * CanvasW + x + 1]
            || x - 1 < 0 || m[y * CanvasW + x - 1]
            || y + 1 >= CanvasH || m[(y + 1) * CanvasW + x]
            || y - 1 < 0 || m[(y - 1) * CanvasW + x]) return true;
        if (!IsLayered) return false;
        return VerticalOpen(x, y, z + 1) || VerticalOpen(x, y, z - 1);
    }

    /// The cell above / below a tile: open if off the lattice, or empty and open space in its own layer.
    bool VerticalOpen(int x, int y, int z) => !InLayers(z) || OutsideMap(z)[y * CanvasW + x];

    /// The spinal-mount test: nothing of the ship ahead (+x) of this cell in its row (and, since the lattice,
    /// its layer).
    public bool OnBow(int x, int y) => OnBow(x, y, 0);

    public bool OnBow(int x, int y, int z)
    {
        if (!InLattice(x, y, z)) return false;
        foreach (var p in parts) if (p.y == y && p.z == z && p.x > x) return false;
        return true;
    }

    /// The painted tiles' bounding box (false, and all zero, for an empty design).
    public bool Bounds(out int x0, out int y0, out int x1, out int y1)
    {
        if (parts.Count == 0) { x0 = y0 = x1 = y1 = 0; return false; }
        x0 = y0 = int.MaxValue; x1 = y1 = int.MinValue;
        foreach (var p in parts)
        {
            if (p.x < x0) x0 = p.x; if (p.x > x1) x1 = p.x;
            if (p.y < y0) y0 = p.y; if (p.y > y1) y1 = p.y;
        }
        return true;
    }

    /// The layers in use (false, and both 0, for an empty design).
    public bool LayerBounds(out int z0, out int z1)
    {
        if (parts.Count == 0) { z0 = z1 = 0; return false; }
        z0 = int.MaxValue; z1 = int.MinValue;
        foreach (var p in parts) { if (p.z < z0) z0 = p.z; if (p.z > z1) z1 = p.z; }
        return true;
    }

    /// How many separate pieces the hull is in (tiles join face to face — edge to edge on a layer, or
    /// straight above / below; corners don't). `largest` = the cells (CellKey) of the biggest piece. 0 for
    /// an empty design.
    public int Pieces(out HashSet<int> largest)
    {
        largest = new HashSet<int>();
        var occupied = new HashSet<int>();
        foreach (var p in parts) occupied.Add(Key(p.x, p.y, p.z));
        var seen = new HashSet<int>();
        int n = 0;
        foreach (var p in parts)
        {
            int k0 = Key(p.x, p.y, p.z);
            if (!seen.Add(k0)) continue;
            n++;
            var piece = new HashSet<int> { k0 };
            var q = new Queue<Vector3Int>();
            q.Enqueue(new Vector3Int(p.x, p.y, p.z));
            while (q.Count > 0)
            {
                var at = q.Dequeue();
                foreach (var dir in Dirs6)
                {
                    int nx = at.x + dir.x, ny = at.y + dir.y, nz = at.z + dir.z, k = Key(nx, ny, nz);
                    if (occupied.Contains(k) && seen.Add(k)) { piece.Add(k); q.Enqueue(new Vector3Int(nx, ny, nz)); }
                }
            }
            if (piece.Count > largest.Count) largest = piece;
        }
        return n;
    }

    public int Pieces() => Pieces(out _);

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

    /// The AUTO facing of a primary at (x, y): toward the open space it touches, in 45° steps clockwise
    /// from the bow (+x). Atan2 on the canvas's own axes, where +y (down) is starboard, gives exactly that
    /// (space on two adjacent sides = diagonal). Space on two OPPOSITE sides cancels: then the first open
    /// side of ahead / starboard / port / astern. An enclosed tile (a primary that should not be there)
    /// faces ahead. On an old design's filled rectangle this is exactly the old edge rule.
    public int AutoFacing(int x, int y) => AutoFacing(x, y, 0);

    /// The lattice form: the four SIDE faces in the tile's own layer (arcs are horizontal). A tile exposed only
    /// above / below faces ahead (the enclosed fallback).
    public int AutoFacing(int x, int y, int z)
    {
        bool r = Outside(x + 1, y, z), l = Outside(x - 1, y, z), dn = Outside(x, y + 1, z), up = Outside(x, y - 1, z);
        int dx = (r ? 1 : 0) - (l ? 1 : 0);
        int dy = (dn ? 1 : 0) - (up ? 1 : 0);
        if (dx == 0 && dy == 0) return r ? 0 : dn ? 90 : up ? 270 : l ? 180 : 0;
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
        return AutoFacing(prim.x, prim.y, prim.z);
    }

    /// Turn the weapon / point-defence system at (x, y) by `steps` × 45° (+ = clockwise). False if there
    /// is nothing there that turns (no arc, or a spinal mount).
    public bool RotateFacing(int x, int y, int steps) => RotateFacing(x, y, 0, steps);

    public bool RotateFacing(int x, int y, int z, int steps)
    {
        var sys = SystemAt(x, y, z);
        if (sys.Count == 0) return false;
        var c = ShipComponents.Get(sys[0].id);
        if (!HasArc(c) || c.spinal || steps == 0) return false;
        int step = FacingOf(sys) / 45;
        step = ((step + steps) % 8 + 8) % 8;
        var prim = PrimaryOf(sys);
        foreach (var m in sys) m.facing = 0;
        // Turned back to where auto would point it: store AUTO (0), not an explicit facing, so the layout
        // text is what it was and built ships are not flagged outdated for a change that changes nothing.
        prim.facing = step * 45 == AutoFacing(prim.x, prim.y, prim.z) ? 0 : step + 1;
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
    public bool PrimaryOk(ComponentDef c, int x, int y) => PrimaryOk(c, x, y, 0);

    public bool PrimaryOk(ComponentDef c, int x, int y, int z)
    {
        if (c == null) return true;
        if (c.spinal) return OnBow(x, y, z);
        return !NeedsExterior(c) || Exterior(x, y, z);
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

    // ---- Control capacity (2026-12-09) ----
    // Every hull but a strike-craft squadron (HullBalance.squadron: Fighter, Bomber) needs a Control Room
    // tile (ComponentDef.control > 0: the Control Room, or a flagship's Command Bridge) — without one the
    // design has the NeedsControlProblem, which blocks saving and building (an old design loads and its
    // ships keep flying). Each such tile gives DesignBalance.controlPerRoom points; each SYSTEM uses
    // ControlCost. Over capacity is a warning (OverControlPrefix) with a soft accuracy / fire-rate penalty
    // (ShipDesignStats.controlPenalty).
    public const string ControlRoomId = "control_room";
    public const string NeedsControlProblem = "needs a Control Room";
    public const string OverControlPrefix = "over control capacity";

    public static bool HullNeedsControl(HullBalance h) => h != null && !h.squadron;

    /// Control points one SYSTEM of this component uses: 0 for reactors, armour, frame and control rooms;
    /// controlPerSystem for anything else (weapons, PD, drives, shields, sensors, bays, special, fleet
    /// command); a spinal mount and a hangar bay more.
    public static int ControlCost(ComponentDef c)
    {
        if (c == null || c.control > 0f) return 0;
        if (c.kind == ComponentKind.Armor || c.kind == ComponentKind.Power) return 0;
        var b = DesignBalance.Current;
        int n = Mathf.Max(0, b.controlPerSystem);
        if (c.spinal) n += Mathf.Max(0, b.controlExtraSpinal);
        if (c.family == WeaponFamily.Hangar) n += Mathf.Max(0, b.controlExtraHangar);
        return n;
    }

    /// Tiles that count as a Control Room (Control Room, Command Bridge).
    public int ControlRoomTiles
    {
        get
        {
            int n = 0;
            foreach (var p in parts) { var c = ShipComponents.Get(p.id); if (c != null && c.control > 0f) n++; }
            return n;
        }
    }

    /// A hull that must have a Control Room, without one (a design saved before 2026-12-09).
    public bool MissingControlRoom => HullNeedsControl(Hull) && ControlRoomTiles == 0;

    /// A Problem that is only a warning: the design still saves and builds (underpowered, over control).
    public static bool IsWarning(string problem)
        => problem != null && (problem.StartsWith("underpowered") || problem.StartsWith(OverControlPrefix));

    /// 2026-12-09 squadron split: a design saved as the old "Fighter / Bomber Squadron" hull flown in the
    /// Strike role IS a bomber — it loads on the Bomber hull (same role). Applied to library designs
    /// (FromDTO) AND built ships' layouts (FromLayout), so the two still compare equal (Outdated).
    public static string MigrateHull(string hull, string role)
        => hull == "Fighter" && role == "Strike" ? "Bomber" : hull;

    /// The tile on layer 0 (every design before the lattice; the standard generators build there).
    public ShipDesignPart At(int x, int y) => At(x, y, 0);

    public ShipDesignPart At(int x, int y, int z)
    {
        foreach (var p in parts) if (p.x == x && p.y == y && p.z == z) return p;
        return null;
    }

    // ---- lattice helpers (2026-12-14) ----
    /// May this piece carry a rotation (ShipDesignPart.rot)? Drives (main and manoeuvring thrusters) and shaped
    /// (wedge / corner) armour or frame. Every cube is unrotated.
    public static bool IsDirectional(ComponentDef c, ShipDesignPart p)
    {
        if (c == null) return false;
        if (c.kind == ComponentKind.Thruster) return true;
        if (c.structure) return true;   // 2026-12-14 designer pieces: struts, spines, wings and fins always turn
        // 2026-12-14 (Jacob: "rotate and flip building parts ... so we can place them in different parts and places
        // on the different geometries of the ship"): every SYSTEM turns too (its fitting stands on the face its up
        // points out of: a side wall, the belly, beside a slope), except a spinal mount, which always runs along the
        // keel. A plain armour / frame cube has nothing to turn. Unturned systems stay rot 0, so old layouts are
        // byte-for-byte the same.
        if (!IsArmour(c)) return !c.spinal;
        return p != null && p.shape != 0;
    }

    /// Plain helpers for the rot codes: yaw 0..3 (bits 0-1), pitch 0..3 (bits 2-3), and (2026-12-14 designer
    /// mirror) the keel REFLECTION flag, bit 4. MakeRot(yaw, pitch) never sets the flag; RotYaw / RotPitch ignore it,
    /// so Forward / Up (and every drive's thrust) are the same with or without it.
    public static int RotYaw(int rot) => rot & 3;
    public static int RotPitch(int rot) => (rot >> 2) & 3;
    public static byte MakeRot(int yaw, int pitch) => (byte)((((yaw % 4) + 4) % 4) | ((((pitch % 4) + 4) % 4) << 2));
    public const int RotFlipBit = 16;
    /// 2026-12-14 hull shapes: bits 5-6 = ROLL, quarter turns about the piece's own forward axis (applied before
    /// pitch and yaw), so every one of the 24 orientations of a shaped plate is reachable (an upright slope, a
    /// sideways hip). Forward (and so every drive's thrust) ignores it.
    public const int RotRollShift = 5;
    /// Highest valid rot code (yaw, pitch, the reflection flag and roll). Older builds read anything above 15 as 0.
    public const int RotMax = 127;
    public static bool RotFlip(int rot) => (rot & RotFlipBit) != 0;
    public static int RotRoll(int rot) => (rot >> RotRollShift) & 3;
    public static byte MakeRot(int yaw, int pitch, bool flip) => (byte)(MakeRot(yaw, pitch) | (flip ? RotFlipBit : 0));
    public static byte MakeRot(int yaw, int pitch, int roll, bool flip) => (byte)(MakeRot(yaw, pitch, flip) | ((((roll % 4) + 4) % 4) << RotRollShift));
    /// The same rot with its roll set to `roll` (yaw, pitch and the flag kept).
    public static byte WithRoll(int rot, int roll) => MakeRot(RotYaw(rot), RotPitch(rot), roll, RotFlip(rot));

    /// A one-layer design as the 2D pipeline expects it (the model generator, thumbnails): the design itself
    /// when it is flat; else a copy with, per (x, y) column, its TOPMOST tile moved to layer 0 (normalized).
    /// Interim until the generator meshes real decks (plan §3).
    public ShipDesign PlanView()
    {
        if (!LayerBounds(out int z0, out int z1) || (z0 == 0 && z1 == 0)) return this;
        var top = new Dictionary<int, ShipDesignPart>();
        foreach (var p in parts)
        {
            int k = Key(p.x, p.y, 0);
            if (!top.TryGetValue(k, out var had) || p.z > had.z) top[k] = p;
        }
        var d = new ShipDesign { name = name, hull = hull, role = role, size = size, species = species, isDefault = isDefault };
        foreach (var p in parts)
        {
            if (top[Key(p.x, p.y, 0)] != p) continue;
            var c = p.Copy(); c.z = 0; c.rot = 0;
            d.parts.Add(c);
        }
        CopyV3Into(d);
        foreach (var m in d.mounts) m.z = 0;
        d.Normalize();
        return d;
    }

    /// One layer as a flat design on layer 0 (the Plan board's art). Systems keep their group numbers.
    public ShipDesign LayerSlice(int z)
    {
        var d = new ShipDesign { name = name, hull = hull, role = role, size = size, species = species };
        foreach (var p in parts)
            if (p.z == z) { var c = p.Copy(); c.z = 0; d.parts.Add(c); }
        return d;
    }

    public ShipDesign Clone()
    {
        var d = new ShipDesign { name = name, hull = hull, role = role, size = size, isDefault = false, species = species };
        foreach (var p in parts) d.parts.Add(p.Copy());   // z and rot ride along (Copy)
        CopyV3Into(d);   // mounts, attachments, skin (ShipDesignV3.cs)
        return d;
    }

    /// A compact copy of the layout, stored on every ship built to it (Unit.designLayout):
    /// "hull|role|size|id@x,y#g*/f;id@x,y#g;..." — `#g` is the tile's system, `*` marks its primary, `/f`
    /// its firing-arc facing (ShipDesignPart.facing, written only when set — an auto facing writes
    /// nothing, so a design nobody turned snapshots exactly as before arcs and is not "outdated").
    /// Ids never contain '|', '@', ',', ';', '#', '*' or '/'. Layouts from before systems have no `#g`;
    /// FromLayout reads every form. A trailing "|F" marks canvas (freeform) coordinates; a layout without
    /// it is on the old fixed grid and is converted when read (ConvertLegacy).
    public const string FreeformMark = "F";

    public string LayoutSnapshot()
    {
        var sb = new StringBuilder();
        sb.Append(hull).Append('|').Append(role ?? "").Append('|').Append(size).Append('|');
        for (int i = 0; i < parts.Count; i++)
        {
            var p = parts[i];
            if (i > 0) sb.Append(';');
            sb.Append(p.id).Append('@').Append(p.x).Append(',').Append(p.y);
            if (p.z != 0) sb.Append(',').Append(p.z);   // 2026-12-14 lattice layer: absent on layer 0, so flat layouts are unchanged
            if (p.group > 0) sb.Append('#').Append(p.group);
            if (p.primary) sb.Append('*');
            if (p.primary && p.facing > 0) sb.Append('/').Append(p.facing);
            if (p.rot != 0) sb.Append('^').Append(p.rot);   // 2026-12-14 directional piece's rotation, LAST on the entry
        }
        sb.Append('|').Append(FreeformMark);
        if (species >= 0) sb.Append("|S").Append(species);   // Dev Mode "Design as"; absent = owner's species
        AppendV3Sections(sb);   // "|V3|C…|M…|X…", only when used: an old design snapshots byte-for-byte as before
        return sb.ToString();
    }

    /// Rebuild a design from LayoutSnapshot's text (null if it can't be read). Old, group-less layouts
    /// come back with their systems rebuilt by Normalize, so their stats are what they were; layouts
    /// from the fixed grid (no "|F") are moved onto the canvas by ConvertLegacy. The designer's undo only
    /// ever holds freeform snapshots, so stepping back never moves a tile.
    public static ShipDesign FromLayout(string text, string name)
    {
        if (string.IsNullOrEmpty(text)) return null;
        var f = text.Split('|');
        if (f.Length < 4 || !int.TryParse(f[2], out int sz)) return null;
        bool freeform = f.Length >= 5 && f[4] == FreeformMark;
        var d = new ShipDesign { name = name ?? "", hull = MigrateHull(f[0], f[1]), role = f[1], size = sz };
        if (f[3].Length > 0)
            foreach (var item in f[3].Split(';'))
            {
                int at = item.IndexOf('@'); if (at <= 0) continue;
                string rest = item.Substring(at + 1);
                // 2026-12-14 lattice: "^r" (rotation) is always last, so it is read first.
                int rot = 0;
                int caret = rest.IndexOf('^');
                if (caret >= 0)
                {
                    if (!int.TryParse(rest.Substring(caret + 1), out rot) || rot < 0 || rot > RotMax) rot = 0;   // 2026-12-14: + the mirror flag (16)
                    rest = rest.Substring(0, caret);
                }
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
                var xy = rest.Split(',');   // "x,y" (layer 0) or "x,y,z" (2026-12-14 lattice)
                int z = 0;
                if ((xy.Length == 2 || (xy.Length == 3 && int.TryParse(xy[2], out z) && InLayers(z)))
                    && int.TryParse(xy[0], out int x) && int.TryParse(xy[1], out int y))
                    d.parts.Add(new ShipDesignPart { id = item.Substring(0, at), x = x, y = y, z = z, group = group, primary = primary, facing = facing, rot = (byte)rot });
            }
        // Ship Design v3 §11.1: every field after "F" is a TAGGED section (S species, V3, C shapes, M mounts,
        // X attachments), order-free; unknown tags are skipped (ShipDesignV3.cs ReadLayoutSection).
        for (int i = 5; i < f.Length; i++) d.ReadLayoutSection(f[i], freeform);
        if (!freeform) d.ConvertLegacy();
        d.Normalize();
        return d;
    }

    /// 2026-12-14 Master Outline hull sizes: a built ship's layout from a save written before them (save format
    /// < 5, GameStateSerializer.Apply) with its size moved onto the new scale (DesignBalance.UpgradeDesignSize),
    /// exactly as its library design is (ShipDesignLibrary.FromDTO), so the two still compare equal. Read with
    /// the OLD size first, so a fixed-grid layout is converted on the grid it was drawn on (ConvertLegacy), then
    /// written back in today's format. Unchanged (same string) for every hull whose size did not change.
    public static string UpgradeLayoutHullScale(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        var d = FromLayout(text, "");
        if (d == null) return text;
        int now = DesignBalance.UpgradeDesignSize(d.hull, d.size);
        if (now == d.size) return text;
        d.size = now;
        return d.LayoutSnapshot();
    }

    // ---- Old saves: the fixed rectangle (before the freeform canvas, 2026-12-09) ----
    /// The old grid for a size: 6 + 3 cells per size point, about 1.6 : 1.
    public static void LegacyGridFor(int size, out int w, out int h)
    {
        int cells = 6 + 3 * Mathf.Max(1, size);
        w = Mathf.CeilToInt(Mathf.Sqrt(cells * 1.6f));
        h = Mathf.CeilToInt(cells / (float)w);
        if (h < 2) h = 2;
    }

    /// A design saved on the old fixed W×H grid, moved onto the open canvas. Applied when a design or a
    /// built ship's layout is LOADED (FromDTO, FromLayout) — never during editing. The library copy and
    /// every ship's built layout go through the same steps from the same text, so they still compare
    /// equal (UnitManager.Outdated).
    ///   1. The old load-time rules, on the old rectangle: a group-less (pre-systems) layout's buried
    ///      drives, and any buried point defence, move to the rectangle's rim, as they always did.
    ///   2. Every tile keeps its place; the rectangle is centred on the canvas.
    ///   3. The cells it left EMPTY become Hull Frame. On the old grid an empty cell was still hull (the
    ///      keel ran under it) and only the rim met space, so this keeps the outline, which tiles face
    ///      space, every auto facing and every spinal mount exactly as they were, and the hull in one
    ///      piece. Frame uses no interior space and adds a little mass.
    /// Tiles outside the old rectangle (only a hand-edited file could hold one) are dropped.
    public void ConvertLegacy()
    {
        LegacyGridFor(size, out int w, out int h);
        parts.RemoveAll(p => p == null || p.x < 0 || p.y < 0 || p.x >= w || p.y >= h);
        if (parts.Count == 0) return;
        bool groupless = parts.TrueForAll(p => p.group <= 0);
        if (groupless) LegacyRehome(c => c.kind == ComponentKind.Thruster, w, h);
        LegacyRehome(c => c.kind == ComponentKind.PointDefense, w, h);
        int ox = (CanvasW - w) / 2, oy = (CanvasH - h) / 2;
        var taken = new HashSet<int>();
        foreach (var p in parts) { p.x += ox; p.y += oy; taken.Add(Key(p.x, p.y)); }
        for (int ly = 0; ly < h; ly++)
            for (int lx = 0; lx < w; lx++)
                if (taken.Add(Key(ox + lx, oy + ly))) parts.Add(new ShipDesignPart { x = ox + lx, y = oy + ly, id = FrameId });
    }

    /// Drop parts off the canvas (or naming a component that no longer exists), then re-knit the
    /// systems that may have split.
    public void Trim()
    {
        parts.RemoveAll(p => !InGrid(p.x, p.y, p.z) || ShipComponents.Get(p.id) == null);
        Normalize();
    }

    // 2026-12-14 (outline §9, "Construct Recenter" and the arrow-key nudge): move the WHOLE design by
    // (dx, dy) cells — every tile, every v3 mount anchor and attachment root, and the skin's per-cell
    // finish / paint maps, so nothing drifts off the tile it was painted on. All or nothing: if any tile,
    // mount or attachment would leave the canvas, it returns false and changes NOTHING (the designer then
    // says so instead of clipping the ship). Facings are relative to the bow, so they need no change.
    // A skin map entry whose cell has no tile (stale paint) is dropped if it would fall off the canvas —
    // it describes nothing, and refusing on it would leave a design that can never be moved.
    public bool Shift(int dx, int dy) => Shift(dx, dy, 0);

    /// 2026-12-14 lattice: dz moves every tile and mount up / down a layer too. The skin's per-cell maps and the
    /// attachments are plan-view (x, y), so a pure layer move leaves them where they are.
    public bool Shift(int dx, int dy, int dz)
    {
        if (dx == 0 && dy == 0 && dz == 0) return true;
        if (!CanShift(dx, dy, dz)) return false;
        foreach (var p in parts) if (p != null) { p.x += dx; p.y += dy; p.z += dz; }
        foreach (var m in mounts) if (m != null) { m.x += dx; m.y += dy; m.z += dz; }
        foreach (var a in attachments) if (a != null) { a.x += dx; a.y += dy; }
        if (skin != null && (dx != 0 || dy != 0))
        {
            skin.finishMap = ShiftCellMap(skin.finishMap, dx, dy);
            skin.paintMap = ShiftCellMap(skin.paintMap, dx, dy);
        }
        return true;
    }

    /// Would Shift(dx, dy) keep every tile, mount anchor and attachment root on the canvas? (No change made.)
    public bool CanShift(int dx, int dy) => CanShift(dx, dy, 0);

    public bool CanShift(int dx, int dy, int dz)
    {
        foreach (var p in parts) if (p != null && !InLattice(p.x + dx, p.y + dy, p.z + dz)) return false;
        foreach (var m in mounts) if (m != null && !InLattice(m.x + dx, m.y + dy, m.z + dz)) return false;
        foreach (var a in attachments) if (a != null && !InCanvas(a.x + dx, a.y + dy)) return false;
        return true;
    }

    /// A skin cell map ("x,y,...;x,y,...") moved by (dx, dy). Entries that don't parse are kept as they are;
    /// an entry that would leave the canvas is dropped (Shift already refused if a TILE would, so only stale
    /// paint on an empty cell can get here).
    static string ShiftCellMap(string map, int dx, int dy)
    {
        if (string.IsNullOrEmpty(map)) return map;
        var sb = new StringBuilder();
        foreach (var item in map.Split(';'))
        {
            if (item.Length == 0) continue;
            string moved = item;
            int c1 = item.IndexOf(',');
            int c2 = c1 >= 0 ? item.IndexOf(',', c1 + 1) : -1;
            if (c1 > 0 && c2 > c1 + 1
                && int.TryParse(item.Substring(0, c1), out int x) && int.TryParse(item.Substring(c1 + 1, c2 - c1 - 1), out int y))
            {
                int nx = x + dx, ny = y + dy;
                if (!InCanvas(nx, ny)) continue;
                moved = nx.ToString() + "," + ny.ToString() + item.Substring(c2);
            }
            if (sb.Length > 0) sb.Append(';');
            sb.Append(moved);
        }
        return sb.ToString();
    }

    // ---- Systems ----
    static int Key(int x, int y) => x * 1000 + y;
    static int Key(int x, int y, int z) => CellKey(x, y, z);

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

    /// Does this system meet its facing rule — any tile touching open space (spinal: clear ahead)?
    /// "Any tile", not "the primary": a gun bank may reach space through its own cells, and a primary
    /// that has slipped inward is a Problem to fix, not a gun that silently stops firing.
    public bool SystemExposed(List<ShipDesignPart> sys)
    {
        if (sys == null || sys.Count == 0) return false;
        var c = ShipComponents.Get(sys[0].id);
        if (c == null) return false;
        if (c.spinal) { foreach (var p in sys) if (OnBow(p.x, p.y, p.z)) return true; return false; }
        if (!NeedsExterior(c)) return true;
        foreach (var p in sys) if (Exterior(p.x, p.y, p.z)) return true;
        return false;
    }

    /// Put the design's systems in order, after any edit or load:
    ///   1. (Was: a pre-systems layout's buried drives moved to the edge. That is now part of
    ///      ConvertLegacy, which runs on the old rectangle before the design reaches the canvas.)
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
        foreach (var p in parts) cell[Key(p.x, p.y, p.z)] = p;
        if (cell.Count != parts.Count) parts.RemoveAll(p => cell[Key(p.x, p.y, p.z)] != p);
        ShipDesignPart Get(int x, int y, int z) => cell.TryGetValue(Key(x, y, z), out var hit) ? hit : null;
        // 2026-12-14 lattice: only a directional piece keeps a rotation (cubes are never rotated).
        foreach (var p in parts)
        {
            if (p.rot > RotMax) p.rot = 0;   // 2026-12-14 designer mirror / hull shapes: bit 4 the reflection flag, bits 5-6 roll
            if (p.rot != 0 && !IsDirectional(ShipComponents.Get(p.id), p)) p.rot = 0;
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
                foreach (var d in Dirs6)
                {
                    var n = Get(cur.x + d.x, cur.y + d.y, cur.z + d.z);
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
                foreach (var d in Dirs6)
                {
                    var n = Get(cur.x + d.x, cur.y + d.y, cur.z + d.z);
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
        PruneMounts();   // v3: a mount whose anchor tile is gone goes with it (ShipDesignV3.cs)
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
        if (cur != null && PrimaryOk(c, cur.x, cur.y, cur.z)) return;
        var best = BestPrimary(sys, c);
        // Keep the player's primary when no tile would be any better; else move it.
        if (cur != null && !PrimaryOk(c, best.x, best.y, best.z)) return;
        int keepFacing = 0;
        if (cur != null) { keepFacing = cur.facing; cur.primary = false; cur.facing = 0; }
        best.primary = true;
        best.facing = keepFacing;   // a turned battery stays turned when its turret moves
    }

    /// Where a system's primary should go: a tile meeting the facing rule if there is one — guns as far
    /// toward the bow as possible, drives toward the stern — else the tile nearest the system's middle.
    ShipDesignPart BestPrimary(List<ShipDesignPart> sys, ComponentDef c)
    {
        float cx = 0f, cy = 0f, cz = 0f;
        foreach (var m in sys) { cx += m.x; cy += m.y; cz += m.z; }
        cx /= sys.Count; cy /= sys.Count; cz /= sys.Count;
        ShipDesignPart best = null; float bestScore = float.MaxValue;
        foreach (var m in sys)
        {
            float score = Mathf.Abs(m.x - cx) + Mathf.Abs(m.y - cy) + Mathf.Abs(m.z - cz);   // z term 0 on a flat design
            if (!PrimaryOk(c, m.x, m.y, m.z)) score += 10000f;
            if (c != null && c.IsWeapon) score -= m.x * 10f;
            else if (c != null && c.kind == ComponentKind.Thruster) score += m.x * 10f;
            if (best == null || score < bestScore) { best = m; bestScore = score; }
        }
        return best;
    }

    static bool LegacyEdge(int x, int y, int w, int h) => x == 0 || y == 0 || x == w - 1 || y == h - 1;

    /// ConvertLegacy step 1, on the old w×h rectangle (old coordinates): every tile of a `which`
    /// component whose run never reaches the rim moves to the rim. True if anything moved.
    bool LegacyRehome(System.Predicate<ComponentDef> which, int w, int h)
    {
        bool moved = false;
        foreach (var t in parts)
        {
            var c = ShipComponents.Get(t.id);
            if (c == null || !which(c) || LegacyRunReachesEdge(t, w, h)) continue;
            // A free edge cell, stern first; else an edge tile with no facing rule, stern first.
            Vector2Int? to = null; ShipDesignPart swap = null;
            for (int x = 0; x < w && to == null; x++)
                for (int y = 0; y < h && to == null; y++)
                    if (LegacyEdge(x, y, w, h) && At(x, y) == null) to = new Vector2Int(x, y);
            if (to == null)
                for (int x = 0; x < w && swap == null; x++)
                    for (int y = 0; y < h && swap == null; y++)
                    {
                        if (!LegacyEdge(x, y, w, h)) continue;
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

    /// Does this tile's same-component run (within its own system, once it has one) touch the old rim?
    bool LegacyRunReachesEdge(ShipDesignPart start, int w, int h)
    {
        var seen = new HashSet<int>();
        var q = new Queue<Vector2Int>();
        q.Enqueue(new Vector2Int(start.x, start.y)); seen.Add(Key(start.x, start.y));
        while (q.Count > 0)
        {
            var c = q.Dequeue();
            if (LegacyEdge(c.x, c.y, w, h)) return true;
            foreach (var d in Dirs)
            {
                int nx = c.x + d.x, ny = c.y + d.y;
                if (nx < 0 || ny < 0 || nx >= w || ny >= h || !seen.Add(Key(nx, ny))) continue;
                var p = At(nx, ny);
                if (p != null && p.id == start.id && (start.group <= 0 || p.group == start.group)) q.Enqueue(new Vector2Int(nx, ny));
            }
        }
        return false;
    }

    // ---- Interior space ----
    /// The hull class's interior budget (DesignBalance.InteriorOf — NOT scaled by the size slider) plus
    /// Fleet Logistics.
    public int InteriorBudget
    {
        get
        {
            var h = Hull; if (h == null) return 0;
            return Mathf.Max(1, DesignBalance.InteriorOf(h))
                 + TechEffects.FleetLogisticsLevel * DesignBalance.Current.componentLimitPerTech;
        }
    }

    /// Interior tiles in use: every non-armour tile. Armour and the hull frame use none.
    public int InteriorUsed => InteriorWith(null, -1, -1, 0);

    /// Armour-class tiles (plates and frame), for readouts.
    public int ArmourTiles
    {
        get { int n = 0; foreach (var p in parts) if (IsArmour(ShipComponents.Get(p.id))) n++; return n; }
    }

    /// Interior used if `id` were placed at (x, y) on layer 0 (null = as the design stands).
    public int InteriorWith(string id, int x, int y) => InteriorWith(id, x, y, 0);

    public int InteriorWith(string id, int x, int y, int z)
    {
        int n = 0;
        foreach (var p in parts)
        {
            if (id != null && p.x == x && p.y == y && p.z == z) continue;   // the cell being replaced
            var c = ShipComponents.Get(p.id);
            if (c != null && !IsArmour(c)) n++;
        }
        if (id != null)
        {
            var nc = ShipComponents.Get(id);
            if (nc != null && !IsArmour(nc)) n++;
        }
        return n;
    }

    /// A tile's mass (DesignBalance): armour heavy, frame light, everything else in between.
    public static float TileMass(ComponentDef c)
    {
        var b = DesignBalance.Current;
        if (c == null) return 0f;
        if (c.id == FrameId) return b.frameTileMass;
        // 2026-12-14 designer pieces: structure (struts, wings, fins, heavy frames) is frame-light x its massMult.
        if (c.structure) return b.frameTileMass * Mathf.Max(0.1f, c.massMult);
        // x the block's own mass multiplier (2026-12-10, B5: Slag Plating 1.3; 1 for everything else).
        return (IsArmour(c) ? b.armourTileMass : b.componentTileMass) * Mathf.Max(0.1f, c.massMult);
    }

    // ---- Placement ----
    public bool CanPlace(string id, int x, int y, out string why) => CanPlace(id, x, y, 0, out why);

    public bool CanPlace(string id, int x, int y, int z, out string why)
    {
        why = null;
        var c = ShipComponents.Get(id);
        var h = Hull;
        if (c == null || h == null) { why = "unknown component"; return false; }
        if (!InGrid(x, y, z)) { why = InCanvas(x, y) ? "past the top or bottom layer of the design lattice" : "off the design canvas"; return false; }
        if (!ShipComponents.Unlocked(c)) { why = $"not researched"; return false; }
        if (!ShipComponents.AllowedOn(c, h, out why)) return false;
        // The DESIGN's size, not the hull's nominal one: a size-7 destroyer is too small for a spinal mount.
        // (2026-12-14: DesignBalance.SpinalMinSize, 8 on the Master Outline sizes; was 6.)
        if (c.spinal && size < DesignBalance.SpinalMinSize) { why = $"a spinal mount needs a hull of size {DesignBalance.SpinalMinSize} or more"; return false; }
        var existing = At(x, y, z);
        if (c.spinal)
        {
            if (!OnBow(x, y, z)) { why = "a spinal mount needs nothing of the ship ahead of it in its row (it fires along the keel)"; return false; }
            foreach (var p in parts)
            {
                var pc = ShipComponents.Get(p.id);
                if (pc != null && pc.spinal && p != existing) { why = "one spinal weapon per design"; return false; }
            }
        }
        // 2026-12-15 class limits (ShipDesignLimits.cs): a cell that can only start a NEW weapon / hangar system.
        if (ClassLimitBlocks(id, x, y, z, out why)) return false;
        int after = InteriorWith(id, x, y, z);
        if (after > InteriorBudget && after > InteriorUsed)
        { why = $"interior space full ({InteriorUsed} / {InteriorBudget}) — armour and hull frame use none; Fleet Logistics adds more"; return false; }
        return true;
    }

    /// Paint one tile. `group` <= 0 starts a NEW system here, and this tile is its primary, so it must
    /// meet the facing rule. Otherwise the tile joins that system, which must be the same component and
    /// touch the tile. Painting over another system's tile takes it from that system. `usedGroup` is the
    /// system the tile ended up in, for the next tile of the same stroke.
    public bool Paint(string id, int x, int y, int group, out int usedGroup, out string why)
        => Paint(id, x, y, 0, group, out usedGroup, out why);

    /// The lattice form (2026-12-14): a system grows face to face, on its layer or straight up / down.
    public bool Paint(string id, int x, int y, int z, int group, out int usedGroup, out string why)
    {
        usedGroup = group;
        var existing = At(x, y, z);
        if (group > 0 && existing != null && existing.group == group && existing.id == id) { why = null; return true; }
        if (!CanPlace(id, x, y, z, out why)) return false;
        var c = ShipComponents.Get(id);
        if (group > 0)
        {
            var members = PartsOf(group);
            if (members.Count == 0 || members[0].id != id) group = 0;   // the stroke's system is gone: start afresh
            else
            {
                if (c.spinal) { why = "a spinal mount is a single tile"; return false; }
                bool touches = members.Exists(m => Mathf.Abs(m.x - x) + Mathf.Abs(m.y - y) + Mathf.Abs(m.z - z) == 1);
                if (!touches) { why = "a system's tiles must touch each other"; return false; }
            }
        }
        // 2026-12-15 class limits: a fresh system must fit the class's system caps (growing one never adds a system).
        if (group <= 0 && !NewSystemAllowed(id, existing, out why)) return false;
        if (group <= 0 && !PrimaryOk(c, x, y, z))
        {
            why = c.spinal ? "a spinal mount needs nothing of the ship ahead of it in its row"
                           : $"a {c.name}'s {MountName(c)} must touch open space: start it on the outside of the hull (not behind armour)";
            return false;
        }
        bool fresh = group <= 0;
        if (existing != null) parts.Remove(existing);
        if (fresh) group = NextGroup();
        parts.Add(new ShipDesignPart { x = x, y = y, z = z, id = id, group = group, primary = fresh });
        usedGroup = group;
        Normalize();   // the replaced tile may have split its old system or been its primary
        return true;
    }

    public void Remove(int x, int y) => Remove(x, y, 0);

    public void Remove(int x, int y, int z)
    {
        if (parts.RemoveAll(p => p.x == x && p.y == y && p.z == z) > 0) Normalize();
    }

    /// Turn a directional piece 90° (yaw about the vertical, or pitch nose-up). False for a cube or an empty cell.
    public bool RotatePiece(int x, int y, int z, bool pitch)
    {
        var p = At(x, y, z);
        if (p == null || !IsDirectional(ShipComponents.Get(p.id), p)) return false;
        // 2026-12-14 designer mirror: turning keeps the piece's reflection flag (a mirrored corner stays mirrored).
        bool flip = RotFlip(p.rot);
        int roll = RotRoll(p.rot);   // 2026-12-14 hull shapes: and its roll
        p.rot = pitch ? MakeRot(RotYaw(p.rot), RotPitch(p.rot) + 1, roll, flip) : MakeRot(RotYaw(p.rot) + 1, RotPitch(p.rot), roll, flip);
        return true;
    }

    /// Move a system's primary to another of its own tiles (the designer's drag), if that tile meets the
    /// component's facing rule.
    public bool MovePrimary(int fromX, int fromY, int toX, int toY, out string why)
        => MovePrimary(fromX, fromY, 0, toX, toY, 0, out why);

    public bool MovePrimary(int fromX, int fromY, int fromZ, int toX, int toY, int toZ, out string why)
    {
        why = null;
        var from = At(fromX, fromY, fromZ); var to = At(toX, toY, toZ);
        if (from == null || to == null || from.group != to.group) { why = "drop it on another tile of the same system"; return false; }
        if (from == to) return false;
        var c = ShipComponents.Get(to.id);
        if (!PrimaryOk(c, toX, toY, toZ))
        { why = c != null && c.spinal ? "a spinal muzzle stays on the bow" : $"the {MountName(c)} must touch open space: pick a tile on the outside of the hull"; return false; }
        // The facing rides with the turret: a battery the player turned stays turned; an auto one now
        // faces out of its new edge.
        int keep = from.facing;
        foreach (var m in PartsOf(to.group)) { m.primary = m == to; m.facing = 0; }
        to.facing = keep;
        return true;
    }

    /// The system at this cell, or an empty list.
    public List<ShipDesignPart> SystemAt(int x, int y) => SystemAt(x, y, 0);

    public List<ShipDesignPart> SystemAt(int x, int y, int z)
    {
        var p = At(x, y, z);
        return p != null ? PartsOf(p.group) : new List<ShipDesignPart>();
    }

    /// Does the system at this cell meet its facing rule?
    public bool Exposed(int x, int y) => SystemExposed(SystemAt(x, y));
    public bool Exposed(int x, int y, int z) => SystemExposed(SystemAt(x, y, z));

    static readonly Vector2Int[] Dirs = { new Vector2Int(1, 0), new Vector2Int(-1, 0), new Vector2Int(0, 1), new Vector2Int(0, -1) };
    /// Face neighbours in the lattice: the four on the layer, then above and below (2026-12-14).
    static readonly Vector3Int[] Dirs6 = { new Vector3Int(1, 0, 0), new Vector3Int(-1, 0, 0), new Vector3Int(0, 1, 0), new Vector3Int(0, -1, 0),
                                           new Vector3Int(0, 0, 1), new Vector3Int(0, 0, -1) };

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
        int used = InteriorUsed, budget = InteriorBudget;
        if (used > budget) list.Add($"interior space {used} / {budget}: {used - budget} tile{(used - budget == 1 ? "" : "s")} over (armour and hull frame use none)");
        int pieces = Pieces();
        if (pieces > 1) list.Add($"the hull is in {pieces} separate pieces: every tile must join the rest edge to edge (paint Hull Frame to connect them)");
        foreach (var sys in Systems())
        {
            var c = ShipComponents.Get(sys[0].id);
            if (c == null) continue;
            var prim = PrimaryOf(sys);
            string at = prim.z != 0 ? $"{prim.x + 1},{prim.y + 1} (layer {prim.z:+0;-0})" : $"{prim.x + 1},{prim.y + 1}";
            if (c.spinal)
            {
                if (!OnBow(prim.x, prim.y, prim.z)) list.Add($"{c.name} needs nothing of the ship ahead of it in its row");
                if (sys.Count > 1) list.Add($"{c.name} is a single tile");
                if (size < DesignBalance.SpinalMinSize) list.Add($"{c.name} needs a hull of size {DesignBalance.SpinalMinSize} or more");
            }
            else if (NeedsExterior(c))
            {
                if (!SystemExposed(sys)) list.Add($"{c.name} at {at} has no tile touching open space (armour over its face doesn't count)");
                else if (!PrimaryOk(c, prim.x, prim.y, prim.z)) list.Add($"{c.name} at {at}: its {MountName(c)} must touch open space (drag it there)");
            }
            if (!ShipComponents.AllowedOn(c, h, out string why)) list.Add($"{c.name}: {why}");
        }
        ClassLimitProblems(list);   // 2026-12-15 class limits: a design over a cap is listed (and blocks), never trimmed
        var s = ShipDesignStats.Of(this);
        if (s.powerUse > s.powerGen + 0.01f) list.Add($"underpowered: needs {s.powerUse:0.#}, makes {s.powerGen:0.#} (weapons and shields run at {s.powerFactor * 100f:0}%)");
        // Control (2026-12-09). No Control Room blocks; over capacity only warns (IsWarning).
        if (s.needsControl && s.controlRooms == 0)
            list.Add($"{NeedsControlProblem} (or a Command Bridge): every ship but a fighter or bomber squadron must have one to run its systems");
        else if (s.needsControl && s.controlUsed > s.controlCap)
            list.Add($"{OverControlPrefix}: systems need {s.controlUsed:0} control, its Control Rooms give {s.controlCap:0} — weapons fire {s.controlPenalty * 100f:0}% slower and less accurately (add a Control Room)");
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

    // 2026-12-14 (outline §9, flavoured names): a name that sounds like the job. Small first/second-word
    // pools per kind of ship — scouts and surveyors, carriers, warships, civilian haulers / builders /
    // colony ships, and the station-like giants (Titans, and any hull whose id says Station / Starbase) —
    // picked from the hull id and the role id. Anything that matches none of them (a modded hull, an
    // empty role) falls back to the generic list above, so this never returns an empty name.
    static readonly string[] ScoutA = { "Far", "Swift", "Wandering", "Quiet", "Keen", "Lone", "Distant", "Silver", "Restless", "Errant" };
    static readonly string[] ScoutB = { "Pathfinder", "Seeker", "Lantern", "Compass", "Wayfarer", "Kestrel", "Outrider", "Horizon", "Starling", "Scout" };
    static readonly string[] CarrierA = { "Mother", "Hive", "Broad", "Iron", "Watchful", "Endless", "Gathering", "High", "Storm", "Patient" };
    static readonly string[] CarrierB = { "Nest", "Roost", "Aerie", "Swarm", "Hangar", "Eyrie", "Flock", "Beacon", "Haven", "Matron" };
    static readonly string[] WarA = { "Iron", "Crimson", "Grim", "Valiant", "Unbroken", "Vengeful", "Fell", "Ardent", "Savage", "Burning" };
    static readonly string[] WarB = { "Lance", "Halberd", "Spear", "Talon", "Reaver", "Hammer", "Fang", "Blade", "Warden", "Vanguard" };
    static readonly string[] CivilA = { "Steady", "Patient", "Broad", "Homeward", "Good", "Honest", "Long", "Hopeful", "Plain", "Faithful" };
    static readonly string[] CivilB = { "Hauler", "Drover", "Mule", "Harvest", "Pilgrim", "Settler", "Furrow", "Tender", "Barrow", "Hearth" };
    static readonly string[] StationA = { "Eternal", "Unmoving", "Great", "Silent", "Bright", "Imperial", "Deep", "Ancient", "Iron", "Northern" };
    static readonly string[] StationB = { "Bastion", "Citadel", "Bulwark", "Keep", "Monolith", "Throne", "Spire", "Anchor", "Fortress", "Crown" };

    /// Station-like hull: the Titan today, and any hull id naming a station or starbase (none ship yet).
    static bool StationLike(string hull)
    {
        if (string.IsNullOrEmpty(hull)) return false;
        string h = hull.ToLowerInvariant();
        return h == "titan" || h.Contains("station") || h.Contains("starbase");
    }

    /// A random name flavoured by the hull id and role id (see the pools above); generic when neither matches.
    public static string RandomName(string hull, string role, System.Random rng = null)
    {
        string h = (hull ?? "").ToLowerInvariant(), r = (role ?? "").ToLowerInvariant();
        string[] a = null, b = null;
        if (StationLike(hull)) { a = StationA; b = StationB; }
        else if (r == "carrier") { a = CarrierA; b = CarrierB; }
        else if (h == "scout" || h == "science" || r == "scoutraider" || r == "explorer" || r == "surveyor") { a = ScoutA; b = ScoutB; }
        else if (h == "cargo" || h == "construction" || h.Contains("colony") || r == "freighter" || r == "constructor" || r.Contains("colony"))
        { a = CivilA; b = CivilB; }
        else if (h == "fighter" || h == "bomber" || h == "corvette" || h == "missileboat" || h == "gunship"
                 || h == "destroyer" || h == "cruiser" || h == "battleship" || h == "dreadnought") { a = WarA; b = WarB; }
        if (a == null) return RandomName(rng);
        int ia = rng != null ? rng.Next(a.Length) : Random.Range(0, a.Length);
        int ib = rng != null ? rng.Next(b.Length) : Random.Range(0, b.Length);
        return a[ia] + " " + b[ib];
    }
}

// ============================================================================================
// LIVE STATS — everything the designer's stats panel shows, from hull + role + components.
// ============================================================================================
public partial class WeaponClusterStats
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

public partial class ShipDesignStats
{
    public float powerUse, powerGen, powerFactor = 1f;
    public float sensor, hp, armor, shield, shieldRegen, speed, evasion, supply;
    /// Mass (hull size × hullMassPerSize + every tile's TileMass — armour included, though it uses no
    /// interior), the thrust that reaches space (drives with an exterior tile, after power), and
    /// acceleration = thrust / mass. Speed and evasion are read from them.
    public float mass, thrust, acceleration;
    public float pdTracking, pdFlak, pdPdc;
    public float labor, survey, anomaly, mining, hangar, command, stealth;
    public float cargo;          // Cargo Bays (ShipBays.CargoFactor)
    public float troops;         // Troop Bay slots (2026-12-18 ground warfare G1, Invasion.Capacity)
    public float supplyStore;    // Fleet Supply Modules: operational endurance away from resupply (2026-12-23)
    public float ftlDrive;       // FTL Drive rating, every drive (2026-12-10, FtlRules)
    /// Per method (FtlRules.DesignRating): Hyper Drive, Jump Drive, Warp Coil tiles, and legacy universal drives
    /// (counted for every method); warpCore = tiles in the largest connected Warp Coil system.
    public float ftlHyper, ftlJump, ftlWarp, ftlLegacy;
    public int warpCore;
    /// Control (2026-12-09): does the hull need a Control Room (not a squadron), how many tiles count as one,
    /// the capacity they give, what the systems use, and the accuracy / fire-rate penalty for the excess.
    public bool needsControl;
    public int controlRooms;
    public float controlCap, controlUsed, controlPenalty;
    public float vsKinetic = 1f, vsEnergy = 1f, vsExplosive = 1f;
    // ---- v2 block flags (2026-12-10, tech tree v2 B5) ----
    /// Repair speed x (the best block aboard: Modular Plating 1.5; ShipRepair). 1 = none.
    public float repairMult = 1f;
    /// Hull fraction healed per day anywhere out of combat (Bio-Hydraulic 0.01, Grown Hull 0.02 per tile, at
    /// most 0.05; ShipRepair).
    public float selfRepair;
    /// Hangar re-arm x (strike craft re-grown: Leviathan Brood Bay 2; Magazines.Tick). 1 = none.
    public float squadronRegrow = 1f;
    /// Accuracy added to every ENERGY weapon (Crystal Lens Array 0.02 per tile).
    public float energyAccuracy;
    /// Fleet aura from non-weapon command blocks' tracking (Fleet Coordination Net +0.05): a flagship's adds
    /// to its whole fleet's attack (FleetLogistics).
    public float fleetTracking;
    /// Shield damage x of the non-ion guns, weighted by damage per day (Resonance Projector 1.5; 1 = none).
    /// The Ion Cannon's own vsShields rides on its mount (Shields.VsShield).
    public float vsShields = 1f;
    /// In-place upgrades folded in from the owner's research (TechHooks), for the readout.
    public float platingMult = 1f, reactorMult = 1f;
    public int metal, energy;
    public float damagePerDay;
    public List<WeaponClusterStats> weapons = new List<WeaponClusterStats>();
    public List<PdSystemStats> pdSystems = new List<PdSystemStats>();
    public List<string> roleBonuses = new List<string>();

    /// The player's view (the designer, the shipyard, build orders).
    public static ShipDesignStats Of(ShipDesign d) => Of(d, null);

    /// 2026-12-10 (tech tree v2 B5): `owner`'s research decides the in-place upgrades — weapon damage
    /// (FamilyTechMult), Hardened Plating, Containment Fields — so a rival's design never gets the player's.
    /// null = the player.
    public static ShipDesignStats Of(ShipDesign d, Faction owner)
    {
        var s = new ShipDesignStats();
        var h = d.Hull; if (h == null) return s;
        var r = d.Role ?? new RoleBalance();
        int size = Mathf.Max(1, d.size);
        // 2026-12-14 Master Outline sizes: HP, armour and price use the hull's own per-size rates (scaled for the
        // grown hulls in DesignBalance.Defaults); the shared formulas below use the weighted size.
        float wsize = DesignBalance.WeightedSize(h, size);

        s.metal = Mathf.RoundToInt(h.metalPerSize * size); s.energy = Mathf.RoundToInt(h.energyPerSize * size);
        s.hp = h.baseHp + h.hpPerSize * size; s.armor = h.armorPerSize * size;
        s.sensor = 25f + 2f * wsize;
        s.mass = wsize * DesignBalance.Current.hullMassPerSize;
        float thrust = 0f, evasionAdd = 0f, armorWeight = 0f, vsK = 0f, vsE = 0f, vsX = 0f;
        float shapedMetal = 0f, shapedEnergy = 0f;   // 2026-12-14 hull shapes: shaped plates' share of a cube's price
        s.platingMult = TechHooks.PlatingMult(owner);
        s.reactorMult = TechHooks.ReactorMult(owner);

        // Per TILE, as always: a system's size scales its effect linearly. The only system-level rule
        // here is facing: a drive or point-defence system with no tile on the outer edge pushes / screens
        // nothing (it still costs, draws power and burns supply — it is installed, just useless).
        var systems = d.Systems();
        int commandParts = 0;   // 2026-12-23: each extra Fleet Command component costs more than the last
        foreach (var sys in systems)
        {
            bool facing = d.SystemExposed(sys);
            var sc = ShipComponents.Get(sys[0].id);
            if (sc != null && sc.ftlDrive > 0f && sc.ftlMethod == FtlMethod.Warp) s.warpCore = Mathf.Max(s.warpCore, sys.Count);
            s.controlUsed += ShipDesign.ControlCost(sc);   // per SYSTEM, not per tile (0 for reactors, armour, control)
            // 2026-12-23 (Phase 4): stacking Fleet Command components on one design escalates its price — the
            // 2nd adds +75% of its cost, the 3rd +150%, and so on, so command capacity is a real investment.
            if (sc != null && sc.kind == ComponentKind.Command && sc.command > 0f)
            {
                commandParts++;
                if (commandParts >= 2)
                {
                    float k = (commandParts - 1) * 0.75f;
                    s.metal += Mathf.RoundToInt(sc.metal * sys.Count * k);
                    s.energy += Mathf.RoundToInt(sc.energy * sys.Count * k);
                }
            }
            if (sc != null && sc.kind == ComponentKind.PointDefense)
                s.pdSystems.Add(new PdSystemStats
                {
                    id = sc.id, name = sc.name, group = sys[0].group, count = sys.Count, exposed = facing,
                    value = facing ? sc.pdValue * sys.Count : 0f, facing = d.FacingOf(sys), arc = ShipDesign.ArcOf(sc)
                });
            foreach (var p in sys)
            {
                var c = ShipComponents.Get(p.id); if (c == null) continue;
                // 2026-12-14 hull shapes: an armour / frame plate cut to a shape weighs, costs and holds hull by its
                // VOLUME (a slope is half a cube) and armours by ShipShapes.ArmourFactor (volume x a small bonus for
                // angled faces). Cubes and every non-armour piece: 1, exactly as before.
                float vol = 1f, armK = 1f;
                if (p.shape != 0 && ShipDesign.IsArmour(c)) { vol = ShipShapes.Volume(p.shape); armK = ShipShapes.ArmourFactor(p.shape); }
                if (vol == 1f) { s.metal += c.metal; s.energy += c.energy; }
                else { shapedMetal += c.metal * vol; shapedEnergy += c.energy * vol; }
                s.mass += ShipDesign.TileMass(c) * vol;
                if (c.power > 0f) s.powerUse += c.power; else s.powerGen -= c.power * s.reactorMult;   // Containment Fields
                s.supply += c.supply;
                s.hp += c.hp * vol; s.armor += (c.kind == ComponentKind.Armor ? c.armor * s.platingMult : c.armor) * armK;   // Hardened Plating
                s.shield += c.shield; s.shieldRegen += c.shieldRegen;
                s.repairMult = Mathf.Max(s.repairMult, c.repairMult); s.selfRepair += c.selfRepair;
                s.squadronRegrow = Mathf.Max(s.squadronRegrow, c.squadronRegrow); s.energyAccuracy += c.energyAccuracy;
                if (c.kind == ComponentKind.Command) s.fleetTracking += c.tracking;
                if (c.kind != ComponentKind.Thruster) evasionAdd += c.evasion;
                else if (facing)
                {
                    // 2026-12-14 (designer pieces): a drive's ROTATION is real. Facing the bow (rot 0, every drive
                    // before the lattice) it pushes along the keel exactly as before; turned sideways or vertical
                    // it is a manoeuvring thruster (no push, evasion x1.5); reversed it only keeps its evasion.
                    thrust += c.thrust * ShipPieces.AxialThrust(p.rot);
                    evasionAdd += c.evasion * (ShipPieces.LateralDrive(p.rot) ? ShipPieces.LateralEvasionMult : 1f);
                }
                s.sensor += c.sensor;
                s.labor += c.labor; s.survey += c.survey; s.anomaly += c.anomaly; s.mining += c.mining;
                s.hangar += c.hangar; s.command += c.command; s.stealth += c.stealth; s.cargo += c.cargo;
                s.troops += c.troops;   // 2026-12-18 ground warfare G1
                s.supplyStore += c.supplyStore;   // 2026-12-23 Fleet Supply Modules
                s.ftlDrive += c.ftlDrive;
                if (c.ftlDrive > 0f)
                {
                    if (c.ftlMethod == FtlMethod.Hyperlane) s.ftlHyper += c.ftlDrive;
                    else if (c.ftlMethod == FtlMethod.Jump) s.ftlJump += c.ftlDrive;
                    else if (c.ftlMethod == FtlMethod.Warp) s.ftlWarp += c.ftlDrive;
                    else s.ftlLegacy += c.ftlDrive;
                }
                if (c.control > 0f) { s.controlRooms++; s.controlCap += c.control * DesignBalance.Current.controlPerRoom; }
                // A buried point-defence turret has no field of fire, so it screens nothing.
                bool screens = c.kind != ComponentKind.PointDefense || facing;
                if (screens && c.pd == PdType.Tracking) s.pdTracking += c.pdValue;
                else if (screens && c.pd == PdType.Flak) s.pdFlak += c.pdValue;
                else if (screens && c.pd == PdType.Pdc) s.pdPdc += c.pdValue;
                if (c.kind == ComponentKind.Armor) { float aw = c.armor * armK; armorWeight += aw; vsK += aw * c.vsKinetic; vsE += aw * c.vsEnergy; vsX += aw * c.vsExplosive; }
            }
        }
        s.metal += Mathf.RoundToInt(shapedMetal); s.energy += Mathf.RoundToInt(shapedEnergy);
        // Layout facts (ShipPerformance.cs, 2026-12-10): thrust line, reactor feed, fire control, shield tap,
        // fabrication line, handling, armour coverage — where the blocks sit, not only how many.
        var lay = ShipLayout.Analyse(d, systems);
        // 2026-12-14 synergy (ShipSynergy.cs): the placement rule book and the owner race's own rules, evaluated
        // ONCE here (a built ship's stats are cached on it), then folded into the numbers below; capped there.
        var syn = ShipSynergy.Evaluate(d, systems, owner, lay);
        s.synergy = syn;
        s.selfRepair = Mathf.Min(0.05f, s.selfRepair + syn.selfRepairAdd);   // synergy: Living tissue, Heartwood
        s.squadronRegrow *= syn.regrowMult;                                   // synergy: Flight-deck support, Brood cluster
        if (armorWeight > 0f) { s.vsKinetic = vsK / armorWeight; s.vsEnergy = vsE / armorWeight; s.vsExplosive = vsX / armorWeight; }

        // An underpowered ship runs its weapons, shields and drives at the share it can feed.
        s.powerFactor = s.powerUse <= 0.01f ? 1f : Mathf.Clamp01(s.powerGen / s.powerUse);

        // Control (2026-12-09): systems past what the Control Rooms can run fire slower and less accurately.
        // A squadron has no rule; a ship with NO Control Room is a Problem instead (no penalty stacked on it).
        s.needsControl = ShipDesign.HullNeedsControl(h);
        if (s.needsControl && s.controlRooms > 0 && s.controlUsed > s.controlCap)
        {
            var cb = DesignBalance.Current;
            s.controlPenalty = Mathf.Clamp((s.controlUsed - s.controlCap) * cb.controlPenaltyPerPoint, 0f, Mathf.Clamp01(cb.controlPenaltyCap));
        }
        float controlMult = 1f - s.controlPenalty;

        s.hp *= 1f + r.hp;
        s.armor *= (1f + r.armor) * syn.armourMult;   // 2026-12-14 synergy: Forge heart
        s.shield *= (1f + r.shields) * s.powerFactor;
        s.shieldRegen *= (1f + r.shieldRegen) * s.powerFactor * (1f + lay.shieldTap);   // Shield Tap
        // 2026-12-14 synergy: Shield lattice / Root network (capacity), Shield focus / Root network (regen).
        s.shield *= syn.shieldMult; s.shieldRegen *= syn.shieldRegenMult;
        // NOT x TechEffects.SensorRangeMult: the fog (Visibility.PlayerSensorsSee) applies the Sensors techs
        // to every ship at run time, so baking them in here counted them twice for a designed ship.
        s.sensor = Mathf.Max(0f, s.sensor + syn.sensorAdd);   // 2026-12-14 synergy: Clear view, Buried sensor, Lens triangulation
        s.sensor *= 1f + r.sensors;
        // Speed: thrust against MASS (hull size + tiles, armour heaviest). Diminishing, so stacking thrusters
        // helps but never doubles twice. With no tiles the mass is size × 1.5, the old formula exactly.
        float massPerSize = Mathf.Max(0.01f, DesignBalance.Current.hullMassPerSize);
        s.mass = Mathf.Max(0.1f, s.mass);
        s.thrust = thrust * s.powerFactor * lay.thrustAlign;   // drives off the centre of mass push less
        s.acceleration = s.thrust / s.mass;
        s.speed = h.baseSpeed * (1f + Mathf.Sqrt(s.acceleration)) * (1f + r.speed);
        s.evasion = Mathf.Clamp((h.baseEvasion + evasionAdd / Mathf.Sqrt(s.mass / massPerSize)) * (1f + r.evasion) * syn.evasionMult, 0f, 0.75f);   // x synergy (Balanced drives, Standard pattern, Shoal darting)
        s.hangar *= 1f + r.hangar;
        s.command *= 1f + r.command;
        s.labor *= 1f + lay.fabrication;   // Fabrication Line: construction bay beside a mining bay
        float pdMult = 1f + r.pointDefense;
        s.pdTracking *= pdMult; s.pdFlak *= pdMult; s.pdPdc *= pdMult;
        foreach (var pds in s.pdSystems) pds.value *= pdMult;

        float vsShW = 0f, vsShSum = 0f;
        foreach (var cl in systems)
        {
            var c = ShipComponents.Get(cl[0].id);
            if (c == null || !c.IsWeapon) continue;
            int n = cl.Count;
            float clusterDmg = Mathf.Min(0.5f, 0.10f * (n - 1));
            float clusterAcc = Mathf.Min(0.15f, 0.03f * (n - 1));
            float dmg = c.damage * (1f + clusterDmg) * (1f + r.damage) * FamilyTechMult(c.family, owner);
            if (c.spinal) dmg *= 0.5f + wsize / 12f;   // big hulls, big spinal mounts (2026-12-14: weighted size)
            float rate = c.fireRate * (1f + r.fireRate) * s.powerFactor * controlMult;
            float acc = Mathf.Min(0.98f, c.accuracy * (1f + clusterAcc) * (1f + r.accuracy)
                + (c.family == WeaponFamily.Energy ? s.energyAccuracy : 0f)) * controlMult;   // Crystal Lens Array
            if (c.family == WeaponFamily.Energy) acc = Mathf.Min(acc, 0.98f);   // very high, never perfect
            // REACTOR FEED and FIRE CONTROL (ShipLayout): a gun touching a reactor cycles (energy) or hits
            // (kinetic) harder; one near a sensor tracks better; a ship with no sensor tracks worse.
            int feed = lay.feedOf.TryGetValue(cl[0].group, out int fd) ? fd : 0;
            float feedBonus = 0f;
            if (feed > 0 && c.family == WeaponFamily.Energy) { feedBonus = Mathf.Min(ShipLayout.FeedRateCap, ShipLayout.FeedRatePerContact * feed); rate *= 1f + feedBonus; }
            else if (feed > 0 && c.family == WeaponFamily.Kinetic) { feedBonus = Mathf.Min(ShipLayout.FeedDamageCap, ShipLayout.FeedDamagePerContact * feed); dmg *= 1f + feedBonus; }
            bool fireControl = lay.fireControl.Contains(cl[0].group);
            float tracking = Mathf.Clamp01(c.tracking + r.tracking + (fireControl ? ShipLayout.FireControlTracking : 0f) - (lay.hasSensor || h.squadron ? 0f : ShipLayout.BlindTracking));
            bool exposed = d.SystemExposed(cl);
            var w = new WeaponClusterStats
            {
                id = c.id, name = c.name, family = c.family, count = n, group = cl[0].group, damage = dmg, fireRate = rate,
                accuracy = acc, tracking = tracking, range = c.range * (1f + r.range),
                exposed = exposed, facing = d.FacingOf(cl), arc = ShipDesign.ArcOf(c),
                feed = feed, feedBonus = feedBonus, fireControl = fireControl
            };
            syn.ApplyWeapon(w);   // 2026-12-14 synergy: this system's placement bonuses, capped per system (ShipSynergy)
            // Planet weapons are not ship guns: a Planetcracker and a Bombardment Battery hit worlds
            // (Bombardment), not hulls, so neither adds to the ship's attack. (The battery used to count, and
            // out-gunned the railgun slot for slot.)
            bool shipGun = c.family != WeaponFamily.PlanetBuster && c.family != WeaponFamily.Bombard;
            w.perDay = exposed && shipGun ? w.damage * w.fireRate * n * w.accuracy : 0f;   // 2026-12-14: read back after synergy
            s.weapons.Add(w);
            s.damagePerDay += w.perDay;
            if (!c.ionizes && w.perDay > 0f) { vsShW += w.perDay; vsShSum += w.perDay * c.vsShields; }
        }
        if (vsShW > 0f) s.vsShields = vsShSum / vsShW;
        s.FinishPerformance(d, h, lay);
        s.turnMult = Mathf.Clamp(s.turnMult * syn.turnMult, 0.5f, 1.6f);   // 2026-12-14 synergy: Manoeuvring jets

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

    /// The player's in-place weapon upgrades (FamilyTechMult(f, null)).
    public static float FamilyTechMult(WeaponFamily f) => FamilyTechMult(f, null);

    /// In-place weapon upgrades from OWNER's research (null = the player), 2026-12-10: kinetic EN_KINETIC2/3,
    /// energy PH_LASER2/3 + HID_LUMEN, explosive EN_WARHEAD2 + W5 (TechHooks has the numbers). It read the
    /// player's research for every design before, so a rival's would have got the player's upgrades.
    public static float FamilyTechMult(WeaponFamily f, Faction owner) => TechHooks.WeaponMult(owner, f);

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
        sb.Append($"HP {hp:0} · Armour {armor:0} · Shields {shield:0} (+{shieldRegen:0.#}/day) · Speed {speed:0.#} · Mass {mass:0.#} · Evasion {evasion * 100f:0}%");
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
    /// 1 = parts are on the freeform canvas (2026-12-09). 0 (every save from before, where the field is
    /// missing) = the old fixed grid: FromDTO converts it (ShipDesign.ConvertLegacy).
    public int canvas;
    /// ShipDesign.species + 1 (0 = the owner's species — every save from before the field).
    public int speciesPlus1;
    /// 2026-12-14: 1 = `size` is on the Master Outline hull table (Destroyer 8 .. Titan 60). 0 (every design
    /// saved before, where the field is missing) = the old table (Destroyer 6 .. Titan 30): FromDTO moves the
    /// size onto the new scale (DesignBalance.UpgradeDesignSize), so an old design is not "size must be …".
    public int hullScale;
    public List<ShipDesignPart> parts = new List<ShipDesignPart>();
    // ---- Ship Design v3 §11.2 (ShipDesignV3.cs). Every field defaults for an older save: JsonUtility leaves a
    // missing field at its initializer. Part shapes ride ShipDesignPart.shape. ----
    /// 0 = pre-v3 (nothing new used); 3 = the design uses a shape, mount or attachment (ShipDesign.LayoutVersion).
    public int layoutVersion;
    public List<ShipMount> mounts = new List<ShipMount>();
    public List<ShipAttachment> attachments = new List<ShipAttachment>();
    /// JSON of the design's ShipSkin; "" = inherit the empire's fleet skin. Cosmetic: never in the layout.
    public string skin = "";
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
        => h != null && (GameMode.DevMode || HullNeed(h) == null);

    /// What research a hull still waits for, or null if none: its unlockTech, else (2026-12-09) its any-of
    /// list as one key "A|B" (the Bomber: "EN_TORPEDO|PH_ION") — TechName reads it as "Torpedoes or Ion
    /// Cannons". Ignores Dev Mode (HullUnlocked adds it).
    public static string HullNeed(HullBalance h)
    {
        if (h == null) return null;
        if (!string.IsNullOrEmpty(h.unlockTech) && !TechContent.Has(h.unlockTech)) return h.unlockTech;
        string any = AnyOfKey(h);
        if (any == null) return null;
        foreach (var t in h.unlockAnyOf) if (!string.IsNullOrEmpty(t) && TechContent.Has(t)) return null;
        return any;
    }

    /// A hull's any-of research as one key ("EN_TORPEDO|PH_ION"), or null when it has none.
    public static string AnyOfKey(HullBalance h)
    {
        if (h == null || h.unlockAnyOf == null) return null;
        string key = null;
        foreach (var t in h.unlockAnyOf)
            if (!string.IsNullOrEmpty(t)) key = key == null ? t : key + "|" + t;
        return key;
    }

    /// 2026-12-09: a role can need research of its own on top of its hull's (Carrier: Hangar Bays).
    public static bool RoleUnlocked(RoleBalance r)
        => r != null && (string.IsNullOrEmpty(r.unlockTech) || TechContent.Has(r.unlockTech) || GameMode.DevMode);

    /// The roles the designer offers for a hull: researched ones only (the rest are hidden).
    public static List<RoleBalance> UnlockedRolesFor(string hull)
    {
        var l = new List<RoleBalance>();
        foreach (var r in DesignBalance.RolesFor(hull)) if (RoleUnlocked(r)) l.Add(r);
        return l;
    }

    /// Hull AND role researched — what the shipyard offers and the designer shows. A design that fails it
    /// (a saved Fighter or Carrier design from before the 2026-12-09 gates) still loads and keeps its ships;
    /// it is hidden from the shipyard and refuses to build with "research <tech> first" until it is.
    public static bool DesignUnlocked(ShipDesign d, out string needTech)
    {
        needTech = null;
        if (d == null) return false;
        var h = d.Hull;
        if (h == null) return false;
        if (!HullUnlocked(h)) { needTech = HullNeed(h) ?? h.unlockTech; return false; }
        var r = d.Role;
        if (r != null && !RoleUnlocked(r)) { needTech = r.unlockTech; return false; }
        return true;
    }

    /// The display name of a tech id, or the id. An any-of key "A|B" (HullNeed) reads "A or B".
    public static string TechName(string id)
    {
        if (string.IsNullOrEmpty(id)) return id;
        if (id.IndexOf('|') >= 0)
        {
            var sb = new StringBuilder();
            var ids = id.Split('|');
            for (int i = 0; i < ids.Length; i++)
            {
                if (i > 0) sb.Append(i == ids.Length - 1 ? " or " : ", ");
                sb.Append(TechName(ids[i]));
            }
            return sb.ToString();
        }
        var t = TechDatabase.Get(id);
        return t != null ? t.name : id;
    }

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
        // Underpowered (and over control capacity) is a warning, not a refusal: a ship that fires at 80% is a
        // legitimate choice. A missing Control Room is not (ShipDesign.Problems).
        problems.RemoveAll(ShipDesign.IsWarning);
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
            // 2026-12-09: and one with a Control Room — a defaults file saved before them gets one fitted if
            // there is room (FitControlRoom), else it is passed over for a generated design.
            if (saved != null)
                foreach (var s in saved)
                    if (s.hull == h.id && WeaponsUnlocked(s) && (!s.MissingControlRoom || FitControlRoom(s))
                        && s.InteriorUsed <= s.InteriorBudget) { FitToLimit(s); pick = s; break; }   // 2026-12-10: not one over a cut interior budget
            designs.Add(pick ?? (CivilianPayload(h.id, out _, out _) ? GenerateCivilian(h) : Generate(h)));
        }
        Changed();
    }

    /// Was (until the freeform canvas): take armour plates off a design over its component limit. Armour
    /// no longer uses interior space, so taking it off can never help, and it is not done: a design over
    /// its interior budget (which no converted old design is — the budgets grew far past the old limits)
    /// is left whole for the player to fix in the designer, flagged by Problems. Kept so callers (the
    /// load path) keep compiling; always false.
    public static bool FitToLimit(ShipDesign d) => false;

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

    /// The standard design of a hull in its default role (DefaultRole). See Generate(h, role).
    public static ShipDesign Generate(HullBalance h) => Generate(h, null);

    /// The standard design of a hull in a role (null, or a role of another hull = DefaultRole).
    /// 2026-12-10 v2: warships (every hull but the Fighter / Bomber squadrons) get a SHAPED hull
    /// (ShapedLayout: tapered prow, sponsons with broadside batteries, a neck, a wide stern of drives, the
    /// role deciding where the guns go); it is checked with the designer's own rules (Problems, FTL rating)
    /// and, should it ever fail them, the plain block (GenerateSlab) is used instead.
    public static ShipDesign Generate(HullBalance h, string role)
    {
        string useRole = role;
        var rb = string.IsNullOrEmpty(useRole) ? null : DesignBalance.Role(useRole);
        if (rb == null || rb.hull != h.id) useRole = DefaultRole(h.id);
        if (!h.squadron)
        {
            ShipDesign shaped = null;
            try { shaped = ShapedLayout.Make(h, useRole); }
            catch (System.Exception e) { Debug.LogWarning($"[ShipDesignLibrary] shaped standard {h.id}: {e.Message}"); shaped = null; }
            if (shaped != null) return shaped;
            Debug.LogWarning($"[ShipDesignLibrary] no shaped standard layout for {h.id} / {useRole}; using the plain block");
        }
        return GenerateSlab(h, useRole);
    }

    /// A sensible default for the freeform canvas (2026-12-09): a solid hull about 2.5 : 1, its area no
    /// more than the hull's interior budget, centred on the canvas. The stern column is drives; the
    /// empire's starting weapon runs down the bow column and back along the top and bottom rims (every
    /// gun touches space, and they are adjacent, so they are one battery); exactly enough fission reactors
    /// to feed it all, inside; a sensor suite on hulls of size 4+; armour plates in whatever cells are
    /// left (armour uses no interior, so it never pushes the design over). Guns are capped at 40% of the
    /// budget and by the rim; drives give way first if a tiny hull can't fit them. Ignores the tech gates
    /// on purpose: the hull itself is what's gated. One piece, within budget, every facing rule met.
    /// Since 2026-12-10 the squadrons' standard design, and the fallback for any warship whose shaped
    /// layout fails a rule.
    static ShipDesign GenerateSlab(HullBalance h, string role)
    {
        var d = new ShipDesign { hull = h.id, size = h.size, isDefault = true, name = h.name + " (standard)" };
        d.role = role;
        string weapon = h.id == "Bomber" ? BomberWeapon()
                      : EmpireStart.Weapon == StartingWeapon.Energy ? "laser"
                      : EmpireStart.Weapon == StartingWeapon.Ballistic ? "autocannon" : "missile";
        // 2026-12-09: one Control Room inside, on every hull that needs one (not the squadrons).
        int C = ShipDesign.HullNeedsControl(h) ? 1 : 0;
        float Draw(string id) { var c = ShipComponents.Get(id); return c != null ? Mathf.Max(0f, c.power) : 0f; }
        var fission = ShipComponents.Get("pwr_fission");
        float perReactor = fission != null ? Mathf.Max(1f, -fission.power) : 6f;
        int Reactors(int wn, int tn, int sn) => Mathf.Max(0, Mathf.CeilToInt((wn * Draw(weapon) + tn * Draw("thr_chem") + sn * Draw("sensor") + C * Draw(ShipDesign.ControlRoomId)) / perReactor - 0.001f));

        int budget = Mathf.Max(4, d.InteriorBudget);
        int ht = Mathf.Clamp(Mathf.RoundToInt(Mathf.Sqrt(budget / 2.5f)), 2, Mathf.Min(8, ShipDesign.CanvasH - 2));
        int len = Mathf.Clamp(budget / ht, 2, ShipDesign.CanvasW - 2);
        int area = len * ht;
        int room = Mathf.Min(area, budget);   // interior tiles the shape can hold within budget

        var sensorDef = ShipComponents.Get("sensor");
        int S = h.size >= 4 && sensorDef != null && ShipComponents.Unlocked(sensorDef) ? 1 : 0;
        int T = ht;                                      // the whole stern column
        int mounts = ht + 2 * Mathf.Max(0, len - 2);     // bow column + top and bottom rims
        int maxGuns = Mathf.Clamp(Mathf.RoundToInt(budget * 0.4f), 1, Mathf.Max(1, mounts));
        int Need(int wn, int tn, int sn) => wn + tn + sn + C + Reactors(wn, tn, sn);
        while (Need(1, T, S) > room && T > 1) T--;
        if (Need(1, T, S) > room) S = 0;
        int W = 1;
        while (W < maxGuns && Need(W + 1, T, S) <= room) W++;
        int R = Reactors(W, T, S);

        int ox = (ShipDesign.CanvasW - len) / 2, oy = (ShipDesign.CanvasH - ht) / 2;
        var taken = new HashSet<int>();
        void PutAt(int lx, int ly, string id)
        {
            if (!taken.Add(lx * 1000 + ly)) return;
            d.parts.Add(new ShipDesignPart { x = ox + lx, y = oy + ly, id = id });
        }
        // Drives: the stern column, centred if fewer than its height.
        int t0 = (ht - T) / 2;
        for (int i = 0; i < T; i++) PutAt(0, t0 + i, "thr_chem");
        // Guns: the bow column top to bottom, then back along the top and bottom rims from the bow.
        var gunCells = new List<Vector2Int>();
        for (int gy = 0; gy < ht; gy++) gunCells.Add(new Vector2Int(len - 1, gy));
        for (int gx = len - 2; gx >= 1; gx--) { gunCells.Add(new Vector2Int(gx, 0)); gunCells.Add(new Vector2Int(gx, ht - 1)); }
        for (int i = 0; i < W && i < gunCells.Count; i++) PutAt(gunCells[i].x, gunCells[i].y, weapon);
        // The rest: enclosed cells first (reactors and the sensor belong inside), then the rim.
        var free = new List<Vector2Int>();
        int enclosed = 0;
        for (int pass = 0; pass < 2; pass++)
            for (int fy = 0; fy < ht; fy++)
                for (int fx = 0; fx < len; fx++)
                {
                    bool rim = fx == 0 || fy == 0 || fx == len - 1 || fy == ht - 1;
                    if ((pass == 0) == rim || taken.Contains(fx * 1000 + fy)) continue;
                    free.Add(new Vector2Int(fx, fy));
                    if (pass == 0) enclosed++;
                }
        int fi = 0;
        for (int i = 0; i < R && fi < free.Count; i++, fi++) PutAt(free[fi].x, free[fi].y, "pwr_fission");
        if (C > 0 && fi < free.Count) { PutAt(free[fi].x, free[fi].y, ShipDesign.ControlRoomId); fi++; }
        if (S > 0 && fi < free.Count) { PutAt(free[fi].x, free[fi].y, "sensor"); fi++; }
        // Left over: plating on the rim, bare frame inside (armour buried in the hull would only be weight).
        for (; fi < free.Count; fi++) PutAt(free[fi].x, free[fi].y, fi < enclosed ? ShipDesign.FrameId : "arm_composite");
        // Every same-component run becomes one system, with its primary on the right tile.
        d.Normalize();
        if (FtlRules.DesignWantsDrive(d)) FitFtlDrive(d);   // 2026-12-10: carry the empire's primary FTL drive
        return d;
    }

    // ============================================================================================
    // SHAPED STANDARD WARSHIPS (2026-12-10 v2). The old standard design was a plain block with guns round
    // the rim, so its 3D model (ShipModelGen) came out a flat slab. This lays a hull out like a real
    // warship, symmetric about the keel (ShipBlueprint mirrors it), every step deterministic:
    //   SILHOUETTE (Plan): stern to bow, sections of a kind, a length and a half-width at each end —
    //   E engine block (wide stern), N neck, M midsection, S sponson (the broadside batteries ride its
    //   outer face), P prow (tapers, its stepped flanks carry the forward guns). A Titan's engine block is
    //   cleft in two nacelles; the Dreadnought has a hammerhead bow. The role changes the plan (a Carrier's
    //   long flight-deck sponsons, a Bulwark's broad belt, a Raider's dart).
    //   ORGANISATION (Build): drives on every stern-facing tile of the engine block (two deep along the keel
    //   on big hulls); the FTL drive one compact block on the keel just ahead of them (a Warp Coil core
    //   stays one system); a spinal mount on the bow tip when the role wants one and it is researched;
    //   weapons as batteries (same system = contiguous, port and starboard separate) on exposed faces in
    //   the role's order (keel tip / gun deck, sponson broadsides two deep, prow flanks, shoulders, flanks);
    //   point defence on what skin is left; sensors on the keel at the root of the prow; shields in the
    //   core; Control Rooms (one per DesignBalance.controlPerRoom of the systems) a compact block on the
    //   keel set back from the middle; fission reactors for every draw, half as packs right inboard of the
    //   broadside guns on big hulls, the rest the protected core; armour on every exposed face left (a
    //   Bulwark two deep), bare Hull Frame inside.
    //   GUNS: ~40% of the interior budget as before (the balance reference for the standard ships), less
    //   for roles that spend it on point defence, hangars or armour; one fewer at a time until every tile
    //   fits the budget and the Control Rooms cover every system.
    // Parts not researched are left out (point defence, shields, torpedoes, spinal mounts, hangars); the
    // starting weapon, chemical drives, fission, composite armour and the Control Room are used as the old
    // generator used them. A JS mirror of this (offline preview, scratchpad) rendered and checked it.
    // ============================================================================================
    sealed class ShapedLayout
    {
        const int HM = 12, NJ = 2 * HM + 1;
        // section kinds
        const int SE = 0, SN = 1, SM = 2, SS = 3, SP = 4;
        // role styles
        const int StLine = 0, StArty = 1, StEscort = 2, StCarrier = 3, StMissile = 4, StRaider = 5, StBulwark = 6;
        const string ThrusterId = "thr_chem", ReactorId = "pwr_fission";

        struct Spot { public int x, y, k; public bool inward; public Spot(int sx, int sy, int sk, bool sin) { x = sx; y = sy; k = sk; inward = sin; } }

        HullBalance hull;
        int st, L, prowX, midX0, engEnd, budget;
        int[] hw, gw, kind, tooth;
        int[,] depth;
        string[,] cellId;
        int[,] cellTag;
        int rooms;
        string weapon, pdId, shieldId, sensorId, armourId, torpId, hangarId, spinalId, ftlId;
        int ftlNeed, wantPd, wantHangar, wantShield, wantSensor, sideDepth, chunk, sideRun, perRoom;
        float perReactor;

        static int Rnd(double v) => (int)System.Math.Floor(v + 0.5);

        static int StyleOf(string role)
        {
            switch (role)
            {
                case "FireSupport": case "Firepower": case "SiegeCommand": return StArty;
                case "LightEscort": case "Screen": case "CruiserEscort": return StEscort;
                case "Carrier": return StCarrier;
                case "Saturation": case "Precision": return StMissile;
                case "ScoutRaider": return StRaider;
                case "Bulwark": return StBulwark;
                default: return StLine;
            }
        }

        /// The silhouette, stern to bow: {kind, length, half-width at the stern end, at the bow end, keel gap}.
        static List<int[]> Plan(string hullId, int style)
        {
            var P = new List<int[]>();
            void Add(int k, int n, int a, int b, int g) => P.Add(new[] { k, n, a, b, g });
            switch (hullId)
            {
                case "Corvette":
                    if (style == StRaider) { Add(SE, 2, 1, 1, 0); Add(SM, 4, 2, 2, 0); Add(SN, 1, 1, 1, 0); Add(SP, 3, 1, 0, 0); }
                    else { Add(SE, 2, 1, 1, 0); Add(SN, 1, 1, 1, 0); Add(SS, 3, 3, 3, 0); Add(SP, 4, 2, 0, 0); }
                    break;
                case "MissileBoat":
                    Add(SE, 2, 2, 2, 0); Add(SN, 1, 1, 1, 0); Add(SS, 4, 3, 3, 0); Add(SM, 2, 2, 2, 0); Add(SP, 4, 2, 1, 0);
                    break;
                case "Gunship":
                    if (style == StArty) { Add(SE, 2, 2, 2, 0); Add(SN, 2, 1, 1, 0); Add(SS, 3, 3, 3, 0); Add(SM, 2, 2, 2, 0); Add(SP, 6, 2, 1, 0); }
                    else { Add(SE, 2, 3, 2, 0); Add(SN, 1, 1, 1, 0); Add(SS, 4, 4, 4, 0); Add(SM, 2, 2, 2, 0); Add(SP, 4, 2, 0, 0); }
                    break;
                case "Destroyer":
                    Add(SE, 3, 3, 2, 0); Add(SN, 1, 2, 2, 0); Add(SS, 4, 4, 4, 0); Add(SM, 3, 2, 2, 0); Add(SP, 7, 2, 0, 0);
                    break;
                case "Cruiser":
                    if (style == StCarrier) { Add(SE, 3, 3, 3, 0); Add(SN, 1, 2, 2, 0); Add(SS, 7, 5, 5, 0); Add(SM, 3, 3, 3, 0); Add(SP, 8, 3, 0, 0); }
                    else { Add(SE, 3, 4, 3, 0); Add(SN, 2, 2, 2, 0); Add(SS, 4, 5, 5, 0); Add(SM, 2, 3, 3, 0); Add(SS, 3, 4, 4, 0); Add(SP, 9, 3, 0, 0); }
                    break;
                case "Battleship":
                    if (style == StBulwark) { Add(SE, 3, 4, 3, 0); Add(SN, 2, 3, 3, 0); Add(SS, 8, 6, 6, 0); Add(SM, 3, 4, 4, 0); Add(SP, 10, 4, 1, 0); }
                    else { Add(SE, 3, 5, 3, 0); Add(SN, 2, 2, 2, 0); Add(SS, 4, 5, 5, 0); Add(SM, 2, 3, 3, 0); Add(SS, 4, 5, 5, 0); Add(SM, 2, 3, 3, 0); Add(SP, 12, 3, 0, 0); }
                    break;
                case "Dreadnought":
                    Add(SE, 4, 6, 4, 0); Add(SN, 2, 3, 3, 0); Add(SS, 5, 6, 6, 0); Add(SM, 2, 4, 4, 0); Add(SS, 5, 6, 6, 0); Add(SM, 3, 3, 3, 0);
                    Add(SP, 6, 3, 2, 0); Add(SP, 3, 5, 5, 0); Add(SP, 4, 3, 1, 0);
                    break;
                case "Titan":
                    Add(SE, 3, 6, 5, 2); Add(SE, 1, 4, 4, 0); Add(SN, 2, 3, 3, 0); Add(SS, 6, 6, 6, 0); Add(SM, 2, 3, 3, 0); Add(SS, 6, 6, 6, 0);
                    Add(SM, 3, 4, 4, 0); Add(SP, 15, 4, 1, 0);
                    break;
                default:
                    Add(SE, 3, 3, 2, 0); Add(SN, 1, 2, 2, 0); Add(SS, 4, 4, 4, 0); Add(SM, 3, 2, 2, 0); Add(SP, 7, 2, 0, 0);
                    break;
            }
            return P;
        }

        bool InHull(int x, int y) { int ay = System.Math.Abs(y); return x >= 0 && x < L && ay <= hw[x] && ay >= gw[x]; }
        bool AftExp(int x, int y) => !InHull(x - 1, y);
        bool FwdExp(int x, int y) => !InHull(x + 1, y);
        bool SideExp(int x, int y) => !InHull(x, y + 1) || !InHull(x, y - 1);
        bool Exposed(int x, int y) => AftExp(x, y) || FwdExp(x, y) || SideExp(x, y);
        bool Free(int x, int y) => InHull(x, y) && cellId[x, y + HM] == null;
        void Put(int x, int y, string cid, int t) { cellId[x, y + HM] = cid; cellTag[x, y + HM] = t; }
        /// A mirrored unit: the cell and its twin across the keel (one cell on the keel). Batteries (tag 1000+)
        /// put port in a system of its own; everything else shares one where the two halves touch.
        int PutUnit(int x, int y, string cid, int t)
        {
            Put(x, y, cid, t);
            if (y != 0) Put(x, -y, cid, t + (t >= 1000 ? 1 : 0));
            return y == 0 ? 1 : 2;
        }

        static bool Have(string cid)
        {
            var c = ShipComponents.Get(cid);
            return c != null && ShipComponents.Unlocked(c);
        }

        public static ShipDesign Make(HullBalance h, string role)
        {
            var lay = new ShapedLayout();
            return lay.Run(h, role);
        }

        private ShipDesign Run(HullBalance h, string role)
        {
            hull = h;
            st = StyleOf(role);
            var plan = Plan(h.id, st);
            L = 0;
            foreach (var sec in plan) L += sec[1];
            L = Mathf.Min(L, ShipDesign.CanvasW - 2);
            if (L < 3) return null;
            hw = new int[L]; gw = new int[L]; kind = new int[L]; tooth = new int[L];
            {
                int px = 0;
                foreach (var sec in plan)
                    for (int i = 0; i < sec[1] && px < L; i++, px++)
                    {
                        double t = sec[1] <= 1 ? 0.0 : (double)i / (sec[1] - 1);
                        hw[px] = Mathf.Clamp(Rnd(sec[2] + (sec[3] - sec[2]) * t), 0, HM);
                        kind[px] = sec[0];
                        gw[px] = Mathf.Min(sec[4], hw[px]);
                        tooth[px] = sec[0] == SS ? i : 0;
                    }
            }
            // depth: steps to the nearest skin tile (1 on the skin)
            depth = new int[L, NJ];
            {
                var q = new List<Vector2Int>();
                for (int dx0 = 0; dx0 < L; dx0++)
                    for (int dy0 = -hw[dx0]; dy0 <= hw[dx0]; dy0++)
                        if (InHull(dx0, dy0) && Exposed(dx0, dy0)) { depth[dx0, dy0 + HM] = 1; q.Add(new Vector2Int(dx0, dy0)); }
                for (int qi = 0; qi < q.Count; qi++)
                {
                    var c = q[qi];
                    int dv = depth[c.x, c.y + HM];
                    for (int di = 0; di < 4; di++)
                    {
                        int nx = c.x + (di == 0 ? 1 : di == 1 ? -1 : 0), ny = c.y + (di == 2 ? 1 : di == 3 ? -1 : 0);
                        if (InHull(nx, ny) && depth[nx, ny + HM] == 0) { depth[nx, ny + HM] = dv + 1; q.Add(new Vector2Int(nx, ny)); }
                    }
                }
            }
            prowX = L; midX0 = -1; engEnd = 0;
            for (int sx = 0; sx < L; sx++)
            {
                if (kind[sx] == SP && prowX == L) prowX = sx;
                if ((kind[sx] == SM || kind[sx] == SS) && midX0 < 0) midX0 = sx;
            }
            if (midX0 < 0) midX0 = L / 3;
            while (engEnd < L && kind[engEnd] == SE) engEnd++;

            // ---- what it carries
            bool big = h.size >= DesignBalance.BigHullSize;   // 2026-12-14: cruiser and up (was 10)
            weapon = EmpireStart.Weapon == StartingWeapon.Energy ? "laser"
                   : EmpireStart.Weapon == StartingWeapon.Ballistic ? "autocannon" : "missile";
            var weaponDef = ShipComponents.Get(weapon);
            var reactorDef = ShipComponents.Get(ReactorId);
            if (weaponDef == null || reactorDef == null || ShipComponents.Get(ThrusterId) == null
                || ShipComponents.Get(ShipDesign.ControlRoomId) == null || ShipComponents.Get(ShipDesign.FrameId) == null) return null;
            perReactor = Mathf.Max(1f, -reactorDef.power);
            pdId = Have("pd_tracking") ? "pd_tracking" : Have("pd_pdc") ? "pd_pdc" : Have("pd_flak") ? "pd_flak" : null;
            shieldId = Have("shield_gen") ? "shield_gen" : null;
            sensorId = Have("sensor") ? "sensor" : null;
            armourId = ShipComponents.Get("arm_composite") != null ? "arm_composite" : ShipDesign.FrameId;
            torpId = st == StMissile && Have("torpedo") ? "torpedo" : null;
            hangarId = st == StCarrier && h.hangarAllowed && Have("hangar") ? "hangar" : null;
            spinalId = null;
            // 2026-12-14 Master Outline sizes: line ships of Dreadnought size and up (was 24); any hull that may mount one (was 6)
            if ((st == StArty || st == StLine && h.size >= DesignBalance.CapitalHullSize) && h.size >= DesignBalance.SpinalMinSize)
            {
                if (weaponDef.family == WeaponFamily.Energy && Have("spinal_lance")) spinalId = "spinal_lance";
                else if (weaponDef.family == WeaponFamily.Kinetic && Have("spinal_rail")) spinalId = "spinal_rail";
            }
            // FTL: the empire's primary drive, full rating at its FTL level (FtlRules), when this hull takes one
            ftlId = null; ftlNeed = 0;
            if (FtlRules.HullTakesDrive(h))
            {
                var m = FtlRules.PrimaryDriveMethod();
                var drive = FtlRules.NeedsDrive(m) ? ShipComponents.Get(FtlRules.DriveIdOf(m)) : null;
                if (drive != null && drive.ftlDrive > 0f)
                {
                    float per = drive.ftlDrive * FtlRules.RatingMult(FtlRules.PlayerLevel());
                    ftlId = drive.id;
                    ftlNeed = Mathf.Max(1, Mathf.CeilToInt(FtlRules.DriveNeeded(DesignBalance.WeightedSize(h, h.size)) / Mathf.Max(0.1f, per) - 0.001f));
                }
            }

            var probe = new ShipDesign { hull = h.id, size = h.size };
            budget = Mathf.Max(4, probe.InteriorBudget);
            perRoom = Mathf.Max(1, DesignBalance.Current.controlPerRoom);
            double gunShare = st == StEscort && pdId != null ? 0.30 : st == StCarrier ? 0.24 : st == StBulwark ? 0.34 : 0.40;
            double pdShare = pdId == null ? 0.0 : st == StEscort ? 0.12 : st == StBulwark || st == StCarrier ? 0.06 : big ? 0.04 : 0.0;
            int wantGuns = Mathf.Max(2, Rnd(budget * gunShare));
            wantPd = Rnd(budget * pdShare); if (wantPd % 2 == 1) wantPd++;
            wantHangar = hangarId != null ? Mathf.Max(2, Rnd(budget * 0.25)) : 0;
            // 2026-12-14 Master Outline sizes: destroyer+ (was 6), battleship+ (was 16), dreadnought+ (was 24); 4 unchanged
            wantShield = shieldId == null ? 0 : st == StBulwark || st == StEscort ? (big ? 4 : 2) : big ? 2 : h.size >= DesignBalance.SpinalMinSize ? 1 : 0;
            wantSensor = sensorId == null ? 0 : h.size >= DesignBalance.HeavyHullSize || st == StRaider && h.size >= 4 ? 2 : h.size >= 4 || st == StRaider ? 1 : 0;
            sideDepth = big ? 2 : 1;
            chunk = h.size >= DesignBalance.CapitalHullSize ? 8 : big ? 6 : 4;
            sideRun = Mathf.Max(2, chunk / sideDepth);

            for (int g = wantGuns; g >= 1; g--)
            {
                if (!Build(g)) continue;
                var d = ToDesign(role);
                // The designer's own rules decide: the drive rating, then nothing that blocks saving or building
                // (checked after any FitFtlDrive top-up, which can add a drive or reactor tile).
                if (FtlRules.DesignWantsDrive(d)) FitFtlDrive(d);
                if (FtlRules.DesignWantsDrive(d)) continue;
                var probs = d.Problems();
                probs.RemoveAll(ShipDesign.IsWarning);
                if (probs.Count > 0) continue;
                return d;
            }
            return null;
        }

        /// One attempt at `guns` gun tiles. False if it cannot fit the budget or crew every system.
        bool Build(int guns)
        {
            cellId = new string[L, NJ];
            cellTag = new int[L, NJ];
            bool big = hull.size >= DesignBalance.BigHullSize;   // 2026-12-14: cruiser and up (was 10)
            // 1. drives: every stern-facing cell of the engine block, two deep along the keel on big hulls
            for (int x = 0; x < Mathf.Max(1, engEnd); x++)
                for (int y = 0; y <= hw[x]; y++)
                    if (AftExp(x, y) && Free(x, y))
                    {
                        PutUnit(x, y, ThrusterId, 10);
                        if (big && y * 2 <= hw[x] && x + 1 < engEnd && Free(x + 1, y) && !Exposed(x + 1, y)) PutUnit(x + 1, y, ThrusterId, 10);
                    }
            // 2. FTL drive: one compact block on the keel just ahead of the drives
            if (ftlId != null)
            {
                var cand = new List<Vector2Int>();
                for (int x = 0; x < L; x++) for (int y = 0; y <= hw[x]; y++) if (InHull(x, y) && !Exposed(x, y)) cand.Add(new Vector2Int(x, y));
                cand.Sort((a, b) => { int c0 = (a.y * 3 + a.x) - (b.y * 3 + b.x); return c0 != 0 ? c0 : a.x - b.x; });
                int got = 0;
                foreach (var c in cand)
                {
                    if (got >= ftlNeed) break;
                    if (Free(c.x, c.y)) got += PutUnit(c.x, c.y, ftlId, 20);
                }
                if (got < ftlNeed) return false;
            }
            // 3. a spinal mount on the bow tip
            bool tipUsed = false;
            if (spinalId != null && Free(L - 1, 0)) { PutUnit(L - 1, 0, spinalId, 30); tipUsed = true; }
            // 4. battery candidates, y >= 0 (mirrored when placed)
            var keel = new List<Spot>(); var prow = new List<Spot>(); var side = new List<Spot>();
            var shoulder = new List<Spot>(); var aftFace = new List<Spot>(); var flank = new List<Spot>();
            if (!tipUsed) keel.Add(new Spot(L - 1, 0, 0, false));
            if (st == StArty && !tipUsed)
            {
                int deck = Mathf.Min(L - prowX, big ? 6 : 3);
                for (int i = 1; i < deck; i++) keel.Add(new Spot(L - 1 - i, 0, 0, false));
            }
            {
                int rank = 0;
                for (int x = L - 1; x >= prowX; x--)
                    for (int y = hw[x]; y >= 1; y--)
                        if (InHull(x, y) && (SideExp(x, y) || FwdExp(x, y))) { prow.Add(new Spot(x, y, rank / chunk, false)); rank++; }
            }
            for (int x = L - 1; x >= 0; x--)
                for (int dd = 0; dd < sideDepth; dd++)
                {
                    if (kind[x] != SS) continue;
                    int y = hw[x] - dd;
                    if (y >= 1) side.Add(new Spot(x, y, tooth[x] / sideRun, dd > 0));
                }
            for (int x = 0; x < L; x++)
                for (int y = 1; y <= hw[x]; y++)
                {
                    if (kind[x] == SE || kind[x] == SP || !InHull(x, y)) continue;
                    if (FwdExp(x, y) && !SideExp(x, y)) shoulder.Add(new Spot(x, y, x, false));
                    if (AftExp(x, y) && !SideExp(x, y)) aftFace.Add(new Spot(x, y, x, false));
                }
            for (int x = prowX - 1; x >= engEnd; x--) if (kind[x] != SS && hw[x] >= 1) flank.Add(new Spot(x, hw[x], x / 3, false));

            var gunLists = new List<List<Spot>>(); var pdLists = new List<List<Spot>>(); var hangarLists = new List<List<Spot>>();
            switch (st)
            {
                case StArty: gunLists.AddRange(new[] { keel, side, prow, shoulder, flank }); pdLists.AddRange(new[] { aftFace, flank }); break;
                case StEscort: gunLists.AddRange(new[] { keel, prow, side, shoulder }); pdLists.AddRange(new[] { shoulder, aftFace, flank, side }); break;
                case StCarrier: hangarLists.Add(side); gunLists.AddRange(new[] { keel, prow, shoulder, flank, side }); pdLists.AddRange(new[] { aftFace, flank }); break;
                case StMissile: gunLists.AddRange(new[] { keel, prow, side, shoulder, flank }); pdLists.Add(aftFace); break;
                case StRaider: gunLists.AddRange(new[] { keel, prow, shoulder, flank, side }); break;
                case StBulwark: gunLists.AddRange(new[] { keel, side, prow, shoulder }); pdLists.AddRange(new[] { shoulder, aftFace, flank }); break;
                default: gunLists.AddRange(new[] { keel, side, prow, shoulder, flank }); pdLists.AddRange(new[] { aftFace, flank }); break;
            }
            if (hangarId != null) Arm(hangarLists, hangarId, wantHangar, 1000);
            int gunsNow = tipUsed ? 1 : 0;
            if (torpId != null) gunsNow += Arm(new List<List<Spot>> { keel, prow }, torpId, Mathf.Max(2, Rnd(guns * 0.35)), 2000);
            Arm(gunLists, weapon, guns - gunsNow, 3000);
            if (pdId != null) Arm(pdLists, pdId, wantPd, 4000);
            // 5. sensors on the keel at the root of the prow
            {
                int got = 0;
                for (int x = Mathf.Min(L - 2, prowX); x >= midX0 && got < wantSensor; x--)
                    if (Free(x, 0) && !Exposed(x, 0)) { PutUnit(x, 0, sensorId, 50); got++; }
            }
            // 6. shields in the protected core
            int cx0 = Rnd((midX0 + prowX) / 2.0 - 1.0);
            var core = new List<Vector2Int>();
            for (int x = engEnd; x < prowX; x++) for (int y = 0; y <= hw[x]; y++) if (InHull(x, y) && !Exposed(x, y)) core.Add(new Vector2Int(x, y));
            int CoreKey(Vector2Int kv) => Mathf.Max(System.Math.Abs(kv.x - cx0), kv.y * 2) * 16 + System.Math.Abs(kv.x - cx0) + kv.y;
            core.Sort((a, b) =>
            {
                int c0 = CoreKey(a) - CoreKey(b);
                if (c0 != 0) return c0;
                return a.x != b.x ? a.x - b.x : a.y - b.y;
            });
            if (shieldId != null)
            {
                int got = 0;
                foreach (var c in core)
                {
                    if (got >= wantShield) break;
                    if (Free(c.x, c.y)) got += PutUnit(c.x, c.y, shieldId, 70);
                }
            }
            // 7. the bridge: Control Rooms for every system, a compact block on the keel set back from the middle
            int bridgeX = Mathf.Max(engEnd, midX0 + Mathf.Max(0, (prowX - midX0) * 3 / 10) - 1);
            rooms = Mathf.Max(1, (CountControl() + perRoom - 1) / perRoom);
            {
                var cand = new List<Vector2Int>();
                for (int x = engEnd; x < prowX; x++) for (int y = 0; y <= hw[x]; y++) if (InHull(x, y) && !Exposed(x, y)) cand.Add(new Vector2Int(x, y));
                cand.Sort((a, b) =>
                {
                    int c0 = (System.Math.Abs(a.x - bridgeX) + a.y * 2) - (System.Math.Abs(b.x - bridgeX) + b.y * 2);
                    return c0 != 0 ? c0 : b.x - a.x;
                });
                int got = 0;
                for (int pass = 0; pass < 2; pass++)
                    foreach (var c in cand)
                    {
                        if (got >= rooms) break;
                        if (Free(c.x, c.y) && (pass == 1 || c.y == 0 || rooms - got >= 2)) got += PutUnit(c.x, c.y, ShipDesign.ControlRoomId, 60);
                    }
                if (got < rooms) return false;
            }
            // 8. reactors for every draw: on big hulls half as packs right inboard of the broadside guns, the rest the core
            float draw = 0f;
            for (int x = 0; x < L; x++)
                for (int y = -hw[x]; y <= hw[x]; y++)
                {
                    string cid = InHull(x, y) ? cellId[x, y + HM] : null;
                    var c = cid != null ? ShipComponents.Get(cid) : null;
                    if (c != null) draw += Mathf.Max(0f, c.power);
                }
            int R = Mathf.Max(1, Mathf.CeilToInt(draw / perReactor - 0.001f));
            {
                int got = 0;
                if (big)
                    for (int x = L - 1; x >= 0 && got < R / 2; x--)
                    {
                        if (kind[x] != SS) continue;
                        for (int y = hw[x]; y >= 1; y--)
                        {
                            if (!InHull(x, y)) break;
                            if (cellId[x, y + HM] != null) continue;
                            if (y < hw[x] && cellId[x, y + 1 + HM] == weapon && got + 2 <= R) got += PutUnit(x, y, ReactorId, 80);
                            break;
                        }
                    }
                // an odd last reactor goes on the keel if it can (pass 0), else a pair (pass 1)
                for (int pass = 0; pass < 2; pass++)
                    foreach (var c in core)
                    {
                        if (got >= R) break;
                        if (Free(c.x, c.y) && (pass == 1 || c.y == 0 || R - got >= 2)) got += PutUnit(c.x, c.y, ReactorId, 90);
                    }
                if (got < R) return false;
            }
            // 9. armour on every exposed face left, bare frame inside; a Bulwark doubles its belt
            for (int x = 0; x < L; x++)
                for (int y = -hw[x]; y <= hw[x]; y++)
                    if (Free(x, y)) Put(x, y, Exposed(x, y) ? armourId : ShipDesign.FrameId, 0);
            if (st == StBulwark)
                for (int x = engEnd; x < L; x++)
                    for (int y = -hw[x]; y <= hw[x]; y++)
                        if (InHull(x, y) && cellId[x, y + HM] == ShipDesign.FrameId && depth[x, y + HM] == 2) Put(x, y, armourId, 0);
            int used = 0;
            for (int x = 0; x < L; x++)
                for (int y = -hw[x]; y <= hw[x]; y++)
                    if (InHull(x, y) && !ShipDesign.IsArmour(ShipComponents.Get(cellId[x, y + HM]))) used++;
            return used <= budget && CountControl() <= rooms * perRoom;
        }

        /// Arm the lists in order until `want` tiles; a battery = tag0 + list × 100 + chunk × 2 (+1 port).
        int Arm(List<List<Spot>> lists, string cid, int want, int tag0)
        {
            int got = 0;
            for (int li = 0; li < lists.Count; li++)
                foreach (var sp in lists[li])
                {
                    if (got >= want) return got;
                    if (!Free(sp.x, sp.y)) continue;
                    int t = tag0 + li * 100 + sp.k * 2;
                    // an inner gun only behind a gun of its own battery, so every battery touches space
                    if (sp.inward && !(InHull(sp.x, sp.y + 1) && cellId[sp.x, sp.y + 1 + HM] == cid && cellTag[sp.x, sp.y + 1 + HM] == t)) continue;
                    got += PutUnit(sp.x, sp.y, cid, t);
                }
            return got;
        }

        /// Control the placed systems use: connected runs of one (component, tag), ShipDesign.ControlCost each.
        int CountControl()
        {
            var seen = new bool[L, NJ];
            int total = 0;
            var stack = new List<Vector2Int>();
            for (int x = 0; x < L; x++)
                for (int y = -hw[x]; y <= hw[x]; y++)
                {
                    if (!InHull(x, y) || seen[x, y + HM]) continue;
                    string cid = cellId[x, y + HM];
                    if (cid == null) continue;
                    int t = cellTag[x, y + HM];
                    seen[x, y + HM] = true;
                    stack.Clear(); stack.Add(new Vector2Int(x, y));
                    while (stack.Count > 0)
                    {
                        var c = stack[stack.Count - 1]; stack.RemoveAt(stack.Count - 1);
                        for (int di = 0; di < 4; di++)
                        {
                            int nx = c.x + (di == 0 ? 1 : di == 1 ? -1 : 0), ny = c.y + (di == 2 ? 1 : di == 3 ? -1 : 0);
                            if (!InHull(nx, ny) || seen[nx, ny + HM]) continue;
                            if (cellId[nx, ny + HM] == cid && cellTag[nx, ny + HM] == t) { seen[nx, ny + HM] = true; stack.Add(new Vector2Int(nx, ny)); }
                        }
                    }
                    total += ShipDesign.ControlCost(ShipComponents.Get(cid));
                }
            return total;
        }

        /// The grid as a design: centred on the canvas, the keel on its middle row; one system per
        /// (component, tag), and Normalize splits any that are not one connected run and picks primaries.
        ShipDesign ToDesign(string role)
        {
            var d = new ShipDesign { hull = hull.id, size = hull.size, isDefault = true, name = hull.name + " (standard)", role = role };
            int ox = (ShipDesign.CanvasW - L) / 2, oy = ShipDesign.CanvasH / 2;
            var groups = new Dictionary<string, int>();
            for (int x = 0; x < L; x++)
                for (int y = -hw[x]; y <= hw[x]; y++)
                {
                    if (!InHull(x, y)) continue;
                    string cid = cellId[x, y + HM];
                    string key = cid + "#" + cellTag[x, y + HM];
                    if (!groups.TryGetValue(key, out int g)) { g = groups.Count + 1; groups[key] = g; }
                    d.parts.Add(new ShipDesignPart { x = ox + x, y = oy + y, id = cid, group = g });
                }
            d.Normalize();
            return d;
        }
    }

    /// The standard Bomber's payload (2026-12-09): its hull needs Torpedoes OR Ion Cannons, so it carries
    /// ion cannons only when those are researched and torpedoes are not, else torpedo tubes.
    static string BomberWeapon()
    {
        var torp = ShipComponents.Get("torpedo");
        var ionGun = ShipComponents.Get("ion");
        bool haveTorp = torp != null && ShipComponents.Unlocked(torp);
        bool haveIon = ionGun != null && ShipComponents.Unlocked(ionGun);
        return haveIon && !haveTorp ? "ion" : "torpedo";
    }

    /// Give a design saved before Control Rooms (2026-12-09) one, in place: a Hull Frame tile is turned into
    /// a Control Room (an enclosed one first), else a plate of armour (enclosed first) — the shape, and so
    /// every facing, stays exactly as it was. Needs one free interior tile. True if it now has one. Used on
    /// the STANDARD designs of an old save and on a sandbox defaults file; player designs are left for the
    /// player to fix (they show "needs a Control Room" and won't build until then).
    public static bool FitControlRoom(ShipDesign d)
    {
        if (d == null || !d.MissingControlRoom) return d != null;
        if (ShipComponents.Get(ShipDesign.ControlRoomId) == null) return false;
        if (d.InteriorUsed + 1 > d.InteriorBudget) return false;
        ShipDesignPart pick = null;
        int bestScore = int.MaxValue;
        foreach (var p in d.parts)
        {
            var pc = ShipComponents.Get(p.id);
            if (pc == null || !ShipDesign.IsArmour(pc)) continue;
            int score = (p.id == ShipDesign.FrameId ? 0 : 2) + (d.Exterior(p.x, p.y, p.z) ? 1 : 0);
            if (score < bestScore) { bestScore = score; pick = p; }
        }
        if (pick == null) return false;
        pick.id = ShipDesign.ControlRoomId;
        pick.group = 0; pick.primary = false; pick.facing = 0;
        d.Normalize();
        return !d.MissingControlRoom;
    }

    /// 2026-12-10 FTL methods (FtlRules): give a STANDARD design the full rating of the empire's primary drive
    /// (FtlRules.PrimaryDriveMethod: Hyper Drive, Jump Drive or Warp Coil), in place — legacy universal drive
    /// tiles become that drive first, then Hull Frame tiles (enclosed first), then armour; one more becomes a
    /// fission reactor if that leaves it underpowered. The shape, and so every facing, is unchanged. Each new
    /// tile needs a free interior tile. True if the design now has the full rating.
    public static bool FitFtlDrive(ShipDesign d)
    {
        if (d == null || d.Hull == null || !FtlRules.HullTakesDrive(d.Hull)) return false;
        var m = FtlRules.PrimaryDriveMethod();
        var drive = ShipComponents.Get(FtlRules.DriveIdOf(m));
        if (drive == null || drive.ftlDrive <= 0f) return false;
        int lvl = FtlRules.PlayerLevel();
        bool changed = false;
        foreach (var lp in d.parts)
        {
            var lc = lp != null ? ShipComponents.Get(lp.id) : null;
            if (lc == null || !lc.legacy || lc.ftlDrive <= 0f) continue;
            lp.id = drive.id;
            lp.group = 0; lp.primary = false; lp.facing = 0;
            changed = true;
        }
        if (changed) d.Normalize();
        for (int guard = 0; guard < 12 && !FtlRules.DesignHasDrive(d, m, lvl); guard++)
        {
            if (!ConvertArmourTile(d, drive.id)) break;
            changed = true;
        }
        if (changed)
        {
            var st = ShipDesignStats.Of(d);
            if (st.powerUse > st.powerGen + 0.01f) ConvertArmourTile(d, "pwr_fission");
        }
        return FtlRules.DesignHasDrive(d, m, lvl);
    }

    /// Does the design still carry a legacy universal FTL drive (ftl_drive / ftl_drive_compact)?
    public static bool HasLegacyDrive(ShipDesign d)
    {
        if (d == null) return false;
        foreach (var p in d.parts)
        {
            var c = p != null ? ShipComponents.Get(p.id) : null;
            if (c != null && c.legacy && c.ftlDrive > 0f) return true;
        }
        return false;
    }

    static bool ConvertArmourTile(ShipDesign d, string id)
    {
        if (d.InteriorUsed + 1 > d.InteriorBudget) return false;
        ShipDesignPart pick = null;
        int bestScore = int.MaxValue;
        foreach (var p in d.parts)
        {
            var pc = ShipComponents.Get(p.id);
            if (pc == null || !ShipDesign.IsArmour(pc)) continue;
            // 2026-12-10: frame before armour, enclosed before exposed, and — among equals — a tile touching
            // one of the same id, so drive tiles added one at a time grow one block (a Warp Coil core).
            bool touches = false;
            foreach (var q in d.parts)
                if (q.id == id && System.Math.Abs(q.x - p.x) + System.Math.Abs(q.y - p.y) + System.Math.Abs(q.z - p.z) == 1) { touches = true; break; }
            int score = (p.id == ShipDesign.FrameId ? 0 : 4) + (d.Exterior(p.x, p.y, p.z) ? 2 : 0) + (touches ? 0 : 1);
            if (score < bestScore) { bestScore = score; pick = p; }
        }
        if (pick == null) return false;
        pick.id = id;
        pick.group = 0; pick.primary = false; pick.facing = 0;
        d.Normalize();
        return true;
    }

    /// Fit drives to every standard design whose hull may now jump with one (FtlRules.OnResearched). The
    /// player's own designs are left alone: the designer's FTL line says what they need.
    public static int FitStandardFtlDrives()
    {
        int n = 0;
        foreach (var d in designs)
            if (d != null && d.isDefault && (HasLegacyDrive(d) || FtlRules.DesignWantsDrive(d)) && FitFtlDrive(d)) n++;
        if (n > 0) Changed();
        return n;
    }

    /// A hull's first researched role (else its first role): what a new or generated design starts as.
    public static string DefaultRole(string hull)
    {
        string first = "";
        foreach (var r in DesignBalance.RolesFor(hull))
        {
            if (first.Length == 0) first = r.id;
            if (RoleUnlocked(r)) return r.id;
        }
        return first;
    }

    /// Civilian hulls (2026-12-09) and the equipment their default design carries.
    /// 2026-12-10: the Science Ship carries two Survey Scopes (id science_lab) when researched — a starting
    /// tech, so normally — else two Sensor Suites; the Scout hull two Sensor Suites. All within 10 interior.
    public static bool CivilianPayload(string hull, out string bay, out int count)
    {
        switch (hull)
        {
            case "Science": bay = ScopesReady() ? "science_lab" : "sensor"; count = 2; return true;
            case "Construction": bay = "bay_construction"; count = 2; return true;
            case "Cargo": bay = "bay_cargo"; count = 2; return true;
            case "Scout": bay = "sensor"; count = 2; return true;
            default: bay = null; count = 0; return false;
        }
    }

    /// A civilian hull's second item (2026-12-10): the Science Ship's Sensor Suite beside its Survey Scopes.
    public static bool CivilianExtra(string hull, out string extra, out int count)
    {
        if (hull == "Science" && ScopesReady()) { extra = "sensor"; count = 1; return true; }
        extra = null; count = 0; return false;
    }

    static bool ScopesReady()
    {
        var scopes = ShipComponents.Get("science_lab");
        return scopes != null && ShipComponents.Unlocked(scopes);
    }

    /// 2026-12-10: the STANDARD Science design of an older campaign (two Sensor Suites, no Survey Scopes)
    /// once Survey Scopes are researched — it is generated afresh (Regenerate) so it carries them.
    static bool ScienceWantsScopes(ShipDesign d)
    {
        if (d == null || !d.isDefault || d.hull != "Science" || d.Hull == null || !ScopesReady()) return false;
        foreach (var p in d.parts) if (p != null && p.id == "science_lab") return false;
        return true;
    }

    /// A standard design generated afresh under the same name (still a default). Ships built to the old one
    /// read "out of date" until refitted.
    static ShipDesign Regenerate(ShipDesign d)
    {
        var fresh = CivilianPayload(d.hull, out _, out _) ? GenerateCivilian(d.Hull) : Generate(d.Hull, d.role);
        fresh.name = d.name;
        fresh.isDefault = true;
        return fresh;
    }

    /// TechManager.MarkResearched (PH_SCIENCE): the standard Science design gains its Survey Scopes, the same
    /// way Import regenerates one on load. The player's own designs are left alone. Returns how many changed.
    public static int RefreshStandardScience()
    {
        int n = 0;
        for (int i = 0; i < designs.Count; i++)
            if (ScienceWantsScopes(designs[i])) { designs[i] = Regenerate(designs[i]); n++; }
        if (n > 0) Changed();
        return n;
    }

    /// The default design of a civilian hull: the same solid hull as Generate, drives on the stern column,
    /// fission reactors and the hull's equipment (CivilianPayload) inside, no guns, composite plating on the
    /// rim and bare frame for the rest. Uses only what its hull's own tech and the starting list give.
    public static ShipDesign GenerateCivilian(HullBalance h)
    {
        var d = new ShipDesign { hull = h.id, size = h.size, isDefault = true, name = h.name + " (standard)" };
        d.role = DefaultRole(h.id);
        CivilianPayload(h.id, out string bay, out int bays);
        var bayDef = ShipComponents.Get(bay);
        var thr = ShipComponents.Get("thr_chem");
        var fission = ShipComponents.Get("pwr_fission");
        float perReactor = fission != null ? Mathf.Max(1f, -fission.power) : 6f;
        int budget = Mathf.Max(4, d.InteriorBudget);
        int ht = Mathf.Clamp(Mathf.RoundToInt(Mathf.Sqrt(budget / 2.5f)), 2, Mathf.Min(8, ShipDesign.CanvasH - 2));
        int len = Mathf.Clamp(budget / ht, 3, ShipDesign.CanvasW - 2);
        int T = ht;
        // 2026-12-09: a Control Room inside, like every non-squadron hull.
        var ctrlDef = ShipComponents.Get(ShipDesign.ControlRoomId);
        int CR = ShipDesign.HullNeedsControl(h) && ctrlDef != null ? 1 : 0;
        float draw = T * (thr != null ? Mathf.Max(0f, thr.power) : 0f) + bays * (bayDef != null ? Mathf.Max(0f, bayDef.power) : 0f)
                   + CR * (ctrlDef != null ? Mathf.Max(0f, ctrlDef.power) : 0f);
        CivilianExtra(h.id, out string extra, out int extras);
        var extraDef = ShipComponents.Get(extra);
        draw += extras * (extraDef != null ? Mathf.Max(0f, extraDef.power) : 0f);
        int R = Mathf.Max(1, Mathf.CeilToInt(draw / perReactor - 0.001f));
        int ox = (ShipDesign.CanvasW - len) / 2, oy = (ShipDesign.CanvasH - ht) / 2;
        var taken = new HashSet<int>();
        void PutCiv(int lx, int ly, string id)
        {
            if (!taken.Add(lx * 1000 + ly)) return;
            d.parts.Add(new ShipDesignPart { x = ox + lx, y = oy + ly, id = id });
        }
        for (int i = 0; i < T; i++) PutCiv(0, i, "thr_chem");
        // Enclosed cells first (reactors and bays may be buried), then the rim behind the bow.
        var cellsFree = new List<Vector2Int>();
        int inner = 0;
        for (int pass = 0; pass < 2; pass++)
            for (int fy = 0; fy < ht; fy++)
                for (int fx = 1; fx < len; fx++)
                {
                    bool rim = fy == 0 || fy == ht - 1 || fx == len - 1;
                    if ((pass == 0) == rim || taken.Contains(fx * 1000 + fy)) continue;
                    cellsFree.Add(new Vector2Int(fx, fy));
                    if (pass == 0) inner++;
                }
        int ci = 0;
        for (int i = 0; i < R && ci < cellsFree.Count; i++, ci++) PutCiv(cellsFree[ci].x, cellsFree[ci].y, "pwr_fission");
        if (CR > 0 && ci < cellsFree.Count) { PutCiv(cellsFree[ci].x, cellsFree[ci].y, ShipDesign.ControlRoomId); ci++; }
        for (int i = 0; i < bays && ci < cellsFree.Count && bay != null; i++, ci++) PutCiv(cellsFree[ci].x, cellsFree[ci].y, bay);
        for (int i = 0; i < extras && ci < cellsFree.Count && extraDef != null; i++, ci++) PutCiv(cellsFree[ci].x, cellsFree[ci].y, extra);
        for (; ci < cellsFree.Count; ci++) PutCiv(cellsFree[ci].x, cellsFree[ci].y, ci < inner ? ShipDesign.FrameId : "arm_composite");
        d.Normalize();
        if (FtlRules.DesignWantsDrive(d)) FitFtlDrive(d);   // 2026-12-10 (FtlRules)
        return d;
    }

    // ---- save / load ----
    public static ShipDesignDTO ToDTO(ShipDesign d)
    {
        var dto = new ShipDesignDTO { name = d.name, hull = d.hull, role = d.role, size = d.size, isDefault = d.isDefault, canvas = 1, speciesPlus1 = d.species >= 0 ? d.species + 1 : 0, hullScale = 1 };
        foreach (var p in d.parts) dto.parts.Add(p.Copy());
        d.WriteV3(dto);   // layoutVersion, mounts, attachments, skin (ShipDesignV3.cs)
        return dto;
    }

    public static ShipDesign FromDTO(ShipDesignDTO dto)
    {
        // A Fighter flown as a Strike bomber is a Bomber since the 2026-12-09 squadron split (MigrateHull).
        var d = new ShipDesign { name = dto.name, hull = ShipDesign.MigrateHull(dto.hull, dto.role), role = dto.role, size = dto.size, isDefault = dto.isDefault,
            species = dto.speciesPlus1 >= 1 && dto.speciesPlus1 <= 5 ? dto.speciesPlus1 - 1 : -1 };
        if (dto.parts != null) foreach (var p in dto.parts) if (p != null) d.parts.Add(p.Copy());
        d.ReadV3(dto);   // mounts, attachments, skin; none on an old fixed-grid design (ShipDesignV3.cs)
        // An old fixed-grid design moves onto the canvas first (the same step FromLayout takes, so a built
        // ship's layout and its library design still compare equal).
        if (dto.canvas < 1) d.ConvertLegacy();
        // 2026-12-14 Master Outline hull sizes: a design saved on the old table gets its size on the new one
        // (after ConvertLegacy, which needs the size it was drawn at). Built ships' layouts in an older save get
        // the same step (ShipDesign.UpgradeLayoutHullScale), so they still match.
        if (dto.hullScale < 1) d.size = DesignBalance.UpgradeDesignSize(d.hull, d.size);
        d.Trim();   // and Normalize: a pre-systems library design gets its systems here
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
        if (list != null)
            foreach (var dto in list)
            {
                if (dto == null || DesignBalance.Hull(ShipDesign.MigrateHull(dto.hull, dto.role)) == null) continue;
                var d = FromDTO(dto);
                // 2026-12-09 Control Rooms: the STANDARD designs of an older save get one fitted (a frame or
                // armour tile becomes the Control Room, the shape unchanged), so a loaded campaign can still
                // build its basics; ships built to them read "out of date" until refitted. The player's own
                // designs are left as they were: they show "needs a Control Room" and won't build until fixed.
                if (d.isDefault) FitControlRoom(d);
                // 2026-12-10 FTL progression: a standard design whose hull may already jump gets its FTL Drive.
                // (2026-12-10 FTL methods: legacy universal drives become the empire's primary drive.)
                if (d.isDefault && (HasLegacyDrive(d) || FtlRules.DesignWantsDrive(d))) FitFtlDrive(d);
                // 2026-12-10: a STANDARD design over its hull's interior budget (Science / Construction cut to 10)
                // is generated afresh under the same name, so the campaign can still build its basics; ships
                // built to the old one read "out of date". The player's own designs load as they are and show
                // "interior space … over", which blocks saving and building until trimmed.
                // Same for the standard Science design from before Survey Scopes once they are known
                // (ScienceWantsScopes; PH_SCIENCE is granted as a starting tech before this runs).
                if (d.isDefault && d.Hull != null && (d.InteriorUsed > d.InteriorBudget || ScienceWantsScopes(d)))
                    d = Regenerate(d);
                designs.Add(d);
            }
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
