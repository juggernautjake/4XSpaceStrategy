using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// SHIP BLUEPRINT — model pipeline stage 0 (docs/ship-building-v2.md §7.2)
//
// Everything the generator needs from a design, copied into plain arrays ONCE on the main thread, so
// stages 1–5 (ShipSilhouette, ShipHullMesher, ShipModuleKit) never touch ShipDesign, ShipComponents,
// DesignBalance or any Unity object and can move to a worker thread later (M4).
//
// Local cell coords: lx = canvas x − bounds x0 (stern → bow), ly = canvas y − bounds y0 (port →
// starboard). 3D: +Z = bow (lx), +X = starboard (ly), 1 tile = 1 unit, the same axes ProceduralShips used.
//
// Unknown component ids (a block added after this file, e.g. `control_room`) are classified from
// ComponentDef.kind/family when the def exists, and from the id text when it doesn't — never dropped.
// ============================================================================================
public enum ModuleFamily { None, Frame, Armour, Thruster, Gun, Pd, Spinal, Hangar, Shield, Reactor, Sensor, Command, Bay, Radiator, Special, Generic }

public enum ModuleVariant
{
    None, Bare, Composite, Reactive, Ablative, Spaced, Crystal, Living, Monolith, Neutronium,
    Bell, Twin, Railgun, Bombard, Laser, Ion, Xeno, Missile, Torpedo, Rail, Lance, Cracker, HangarBay, Ball, Dome,
    Fission, Fusion, Antimatter, Zpe, WarpCore, Mast, DeepDish, Targeting, Scope, Bridge, Net,
    Cargo, Mining, Construction, Lab, Factory, Magazine, Crate, Fins, Cloak, Block
}

public sealed class BlueprintSystem
{
    public int index, group, primary, facing;   // primary = cell index (ly * W + lx); facing = degrees clockwise from the bow
    public string id;
    public ModuleFamily family;
    public ModuleVariant variant;
    public int[] cells;
    public float thrust;
    public bool exposed;
    /// Palette index of this system's component (ShipBlockPalette.Of(ShipBlockStyle)): the 2D grid's
    /// colours for the MARK and glow slots.
    public int pal;
}

public sealed class ShipBlueprint
{
    public string hull = "";
    public int W, H, tiles, civ;
    public uint seed;
    public bool mirrored;                 // stage 4: ≥ 90% of tiles mirror onto the same component
    public bool[] filled, pocket, exterior;
    public byte[] open;                   // bit 0 astern (−x), 1 ahead (+x), 2 port (−y), 3 starboard (+y)
    public ModuleFamily[] family;
    public ModuleVariant[] variant;
    public int[] system;                  // per cell: index into systems, −1
    public readonly List<BlueprintSystem> systems = new List<BlueprintSystem>();
    /// 2026-12-14 designer pieces: a lattice design (or every design, by preference) is meshed piece by piece
    /// in 3D (ShipPieceModel) from these cells, read from the FULL design (not its plan view). Null otherwise.
    public PieceCell[] pieces;
    public bool usePieces;

    /// Main thread only (reads ShipDesign / ShipComponents). Null for an empty design.
    public static ShipBlueprint From(ShipDesign d, int civ, string layoutKey)
    {
        // 2026-12-14 (3D lattice designer): a LAYERED design is meshed from its plan projection (per column the
        // topmost tile, ShipDesign.PlanView) until the generator builds real decks; a flat design is passed
        // through untouched (PlanView returns the design itself), so its model and cache key are unchanged.
        // 2026-12-14 designer pieces: ...unless the piece mesher draws it (ShipPieceModel.Wants): then the full
        // lattice is kept in bp.pieces and the plan arrays below only feed tiles / mirrored / seed.
        var full = d;
        if (d != null) d = d.PlanView();
        if (d == null || !d.Bounds(out int x0, out int y0, out int x1, out int y1)) return null;
        var bp = new ShipBlueprint { hull = d.hull ?? "", civ = civ };
        if (ShipPieceModel.Wants(full))
        {
            bp.usePieces = true;
            bp.pieces = ShipPieceKit.Cells(full);
        }
        int w = x1 - x0 + 1, h = y1 - y0 + 1;
        bp.W = w; bp.H = h;
        int n = w * h;
        bp.filled = new bool[n]; bp.pocket = new bool[n]; bp.exterior = new bool[n]; bp.open = new byte[n];
        bp.family = new ModuleFamily[n]; bp.variant = new ModuleVariant[n]; bp.system = new int[n];
        var ids = new string[n];
        for (int c = 0; c < n; c++) bp.system[c] = -1;

        foreach (var p in d.parts)
        {
            int lx = p.x - x0, ly = p.y - y0;
            if (lx < 0 || ly < 0 || lx >= w || ly >= h) continue;
            int k = ly * w + lx;
            bp.filled[k] = true;
            ids[k] = p.id;
            Classify(p.id, ShipComponents.Get(p.id), out bp.family[k], out bp.variant[k]);
            bp.exterior[k] = d.Exterior(p.x, p.y);
            byte o = 0;
            if (d.Outside(p.x - 1, p.y)) o |= 1;
            if (d.Outside(p.x + 1, p.y)) o |= 2;
            if (d.Outside(p.x, p.y - 1)) o |= 4;
            if (d.Outside(p.x, p.y + 1)) o |= 8;
            bp.open[k] = o;
        }
        for (int py = 0; py < h; py++)
            for (int px = 0; px < w; px++)
            {
                int k = py * w + px;
                if (!bp.filled[k] && !d.Outside(x0 + px, y0 + py)) bp.pocket[k] = true;
            }
        bp.tiles = bp.usePieces ? full.parts.Count : d.parts.Count;

        var sysList = d.Systems();
        for (int si = 0; si < sysList.Count; si++)
        {
            var s = sysList[si];
            if (s == null || s.Count == 0) continue;
            var prim = ShipDesign.PrimaryOf(s);
            var def = ShipComponents.Get(s[0].id);
            var b = new BlueprintSystem
            {
                index = bp.systems.Count, group = s[0].group, id = s[0].id ?? "",
                primary = (prim.y - y0) * w + (prim.x - x0),
                facing = d.FacingOf(s),
                thrust = def != null ? def.thrust : 0f,
                exposed = d.SystemExposed(s),
                cells = new int[s.Count],
            };
            Classify(b.id, def, out b.family, out b.variant);
            b.pal = ShipBlockPalette.Of(def != null ? ShipBlockStyle.For(def) : ShipBlockStyle.For(b.id));
            for (int q = 0; q < s.Count; q++)
            {
                int k = (s[q].y - y0) * w + (s[q].x - x0);
                b.cells[q] = k;
                if (k >= 0 && k < n) bp.system[k] = b.index;
            }
            bp.systems.Add(b);
        }

        // Stage 4 — symmetry: the mirror axis through the middle of the bounds (the designer's row sum).
        int same = 0;
        foreach (var p in d.parts)
        {
            int my = y0 + y1 - p.y;
            int k = (my - y0) * w + (p.x - x0);
            if (k >= 0 && k < n && ids[k] != null && ids[k] == p.id) same++;
        }
        bp.mirrored = same >= 0.9f * d.parts.Count;
        bp.seed = ShipGenHash.Hash32(ShipGenHash.Fnv1a(layoutKey ?? "") ^ unchecked((uint)civ * 0x9E3779B9u));
        return bp;
    }

    /// What a component LOOKS like — read from Data/ShipBlockStyle (the same motif and sub-variant the
    /// designer's 2D tile art draws), so the grid and the 3D model always agree. Main thread (the first
    /// lookup of an id reads ShipComponents). A Generic motif falls back to the def's kind / the id text.
    public static void Classify(string id, ComponentDef c, out ModuleFamily fam, out ModuleVariant v)
    {
        var bs = c != null ? ShipBlockStyle.For(c) : ShipBlockStyle.For(id ?? "");
        if (bs != null && FromMotif(bs, c, out fam, out v)) return;
        ClassifyFallback(id, c, out fam, out v);
    }

    static bool FromMotif(ShipBlockStyle bs, ComponentDef c, out ModuleFamily fam, out ModuleVariant v)
    {
        var bv = bs.variant;
        fam = ModuleFamily.Generic; v = ModuleVariant.Block;
        switch (bs.motif)
        {
            case BlockMotif.Deck: case BlockMotif.Conduit: fam = ModuleFamily.Frame; v = ModuleVariant.Bare; return true;
            case BlockMotif.Plates:
                fam = ModuleFamily.Armour;
                v = bv == BlockVariant.Reactive ? ModuleVariant.Reactive : bv == BlockVariant.Ablative ? ModuleVariant.Ablative
                  : bv == BlockVariant.Spaced ? ModuleVariant.Spaced : bv == BlockVariant.Crystal ? ModuleVariant.Crystal
                  : bv == BlockVariant.Living ? ModuleVariant.Living : bv == BlockVariant.Monolith ? ModuleVariant.Monolith
                  : bv == BlockVariant.Neutronium ? ModuleVariant.Neutronium : ModuleVariant.Composite;
                return true;
            case BlockMotif.Barrels:
                fam = ModuleFamily.Gun;
                v = bv == BlockVariant.Rail ? ModuleVariant.Railgun : bv == BlockVariant.Mortar || bv == BlockVariant.Cracker ? ModuleVariant.Bombard
                  : bv == BlockVariant.Laser ? ModuleVariant.Laser : bv == BlockVariant.Ion ? ModuleVariant.Ion
                  : bv == BlockVariant.Xeno ? ModuleVariant.Xeno : ModuleVariant.Twin;
                return true;
            case BlockMotif.MissileCells: fam = ModuleFamily.Gun; v = ModuleVariant.Missile; return true;
            case BlockMotif.Torpedo: fam = ModuleFamily.Gun; v = ModuleVariant.Torpedo; return true;
            case BlockMotif.HangarDoor: fam = ModuleFamily.Hangar; v = ModuleVariant.HangarBay; return true;
            case BlockMotif.Spinal:
                fam = ModuleFamily.Spinal;
                v = bv == BlockVariant.SpinalLance ? ModuleVariant.Lance : bv == BlockVariant.Cracker ? ModuleVariant.Cracker : ModuleVariant.Rail;
                return true;
            case BlockMotif.BallTurret: fam = ModuleFamily.Pd; v = ModuleVariant.Ball; return true;
            case BlockMotif.NozzleBell: fam = ModuleFamily.Thruster; v = ModuleVariant.Bell; return true;
            case BlockMotif.RingCore:
                fam = ModuleFamily.Reactor;
                v = bv == BlockVariant.Fusion ? ModuleVariant.Fusion : bv == BlockVariant.Antimatter ? ModuleVariant.Antimatter
                  : bv == BlockVariant.Zpe || bv == BlockVariant.ZpeLink ? ModuleVariant.Zpe : ModuleVariant.Fission;
                return true;
            case BlockMotif.DomeArc: fam = ModuleFamily.Shield; v = ModuleVariant.Dome; return true;
            case BlockMotif.Dish: fam = ModuleFamily.Sensor; v = bv == BlockVariant.Deep ? ModuleVariant.DeepDish : ModuleVariant.Mast; return true;
            case BlockMotif.Crosshair: fam = ModuleFamily.Sensor; v = ModuleVariant.Targeting; return true;
            case BlockMotif.Scope: fam = ModuleFamily.Sensor; v = ModuleVariant.Scope; return true;
            case BlockMotif.CrateGrid:
                if (c != null && c.hangar > 0f) { fam = ModuleFamily.Hangar; v = ModuleVariant.HangarBay; return true; }
                fam = ModuleFamily.Bay; v = bv == BlockVariant.Cargo ? ModuleVariant.Cargo : ModuleVariant.Crate; return true;
            case BlockMotif.Drill: fam = ModuleFamily.Bay; v = ModuleVariant.Mining; return true;
            case BlockMotif.Gear: fam = ModuleFamily.Bay; v = ModuleVariant.Factory; return true;
            case BlockMotif.Pods: fam = ModuleFamily.Bay; v = ModuleVariant.Lab; return true;
            case BlockMotif.Hatch: fam = ModuleFamily.Bay; v = ModuleVariant.Construction; return true;
            case BlockMotif.Magazine: fam = ModuleFamily.Bay; v = ModuleVariant.Magazine; return true;
            case BlockMotif.ConsoleStrip: fam = ModuleFamily.Command; v = bv == BlockVariant.FleetNet ? ModuleVariant.Net : ModuleVariant.Bridge; return true;
            case BlockMotif.Fins: fam = ModuleFamily.Radiator; v = ModuleVariant.Fins; return true;
            case BlockMotif.Lens: fam = ModuleFamily.Special; v = ModuleVariant.Cloak; return true;
            case BlockMotif.WarpCore: fam = ModuleFamily.Special; v = ModuleVariant.WarpCore; return true;
            default: return false;
        }
    }

    /// The pre-ShipBlockStyle rules: the def's kind/family, else the id text.
    static void ClassifyFallback(string id, ComponentDef c, out ModuleFamily fam, out ModuleVariant v)
    {
        string s = (id ?? "").ToLowerInvariant();
        if (c == null)
        {
            if (s.Contains("control") || s.Contains("bridge") || s.Contains("command")) { fam = ModuleFamily.Command; v = ModuleVariant.Bridge; return; }
            if (s.Contains("radiator")) { fam = ModuleFamily.Radiator; v = ModuleVariant.Fins; return; }
            if (s.Contains("magazine")) { fam = ModuleFamily.Bay; v = ModuleVariant.Magazine; return; }
            if (s.Contains("conduit") || s == ShipDesign.FrameId) { fam = ModuleFamily.Frame; v = ModuleVariant.Bare; return; }
            if (s.Contains("targeting")) { fam = ModuleFamily.Sensor; v = ModuleVariant.Targeting; return; }
            if (s.Contains("science") || s.Contains("scope")) { fam = ModuleFamily.Sensor; v = ModuleVariant.Scope; return; }
            if (s.Contains("ftl") || s.Contains("warp")) { fam = ModuleFamily.Special; v = ModuleVariant.WarpCore; return; }
            fam = ModuleFamily.Generic; v = ModuleVariant.Block; return;
        }
        switch (c.kind)
        {
            case ComponentKind.Weapon:
                if (c.spinal)
                {
                    fam = ModuleFamily.Spinal;
                    v = c.family == WeaponFamily.Energy ? ModuleVariant.Lance : c.family == WeaponFamily.PlanetBuster ? ModuleVariant.Cracker : ModuleVariant.Rail;
                    return;
                }
                if (c.family == WeaponFamily.Hangar || c.hangar > 0f) { fam = ModuleFamily.Hangar; v = ModuleVariant.HangarBay; return; }
                fam = ModuleFamily.Gun;
                if (c.family == WeaponFamily.Explosive) v = s.Contains("torpedo") ? ModuleVariant.Torpedo : ModuleVariant.Missile;
                else if (c.family == WeaponFamily.Energy) v = s.StartsWith("ion") ? ModuleVariant.Ion : s.Contains("xeno") ? ModuleVariant.Xeno : ModuleVariant.Laser;
                else if (c.family == WeaponFamily.Bombard || c.family == WeaponFamily.PlanetBuster) v = ModuleVariant.Bombard;
                else v = c.heavyMount ? ModuleVariant.Railgun : ModuleVariant.Twin;
                return;
            case ComponentKind.PointDefense: fam = ModuleFamily.Pd; v = ModuleVariant.Ball; return;
            case ComponentKind.Power:
                if (s.Contains("radiator")) { fam = ModuleFamily.Radiator; v = ModuleVariant.Fins; return; }
                fam = ModuleFamily.Reactor;
                v = s.Contains("fusion") ? ModuleVariant.Fusion : s.Contains("antimatter") ? ModuleVariant.Antimatter
                  : s.Contains("zpe") ? ModuleVariant.Zpe : ModuleVariant.Fission;
                return;
            case ComponentKind.Thruster: fam = ModuleFamily.Thruster; v = ModuleVariant.Bell; return;
            case ComponentKind.Armor:
                if (c.id == ShipDesign.FrameId || s.Contains("conduit") || c.armor <= 0f) { fam = ModuleFamily.Frame; v = ModuleVariant.Bare; return; }
                fam = ModuleFamily.Armour;
                v = s.Contains("reactive") ? ModuleVariant.Reactive : s.Contains("ablative") ? ModuleVariant.Ablative
                  : s.Contains("spaced") ? ModuleVariant.Spaced : s.Contains("crystal") ? ModuleVariant.Crystal
                  : s.Contains("living") ? ModuleVariant.Living : s.Contains("monolith") ? ModuleVariant.Monolith
                  : s.Contains("neutron") ? ModuleVariant.Neutronium : ModuleVariant.Composite;
                return;
            case ComponentKind.Shield: fam = ModuleFamily.Shield; v = ModuleVariant.Dome; return;
            case ComponentKind.Sensor:
                fam = ModuleFamily.Sensor;
                // science_lab ("Survey Scopes", a Sensor since 2026-12-10): a receiver dish + survey telescope,
                // distinct from the plain mast and the deep array's big dish.
                v = s.Contains("deep") ? ModuleVariant.DeepDish : s.Contains("targeting") ? ModuleVariant.Targeting
                  : s.Contains("science") || s.Contains("lab") || s.Contains("scope") || (c.survey > 0f && c.sensor <= 0f) ? ModuleVariant.Scope
                  : ModuleVariant.Mast;
                return;
            case ComponentKind.Bay:
                fam = ModuleFamily.Bay;
                if (c.cargo > 0f || s.Contains("cargo")) v = ModuleVariant.Cargo;
                else if (c.mining > 0f && c.labor > 0f) v = ModuleVariant.Factory;
                else if (c.mining > 0f) v = ModuleVariant.Mining;
                else if (c.labor > 0f) v = ModuleVariant.Construction;
                else if (c.survey > 0f || s.Contains("lab") || s.Contains("science")) v = ModuleVariant.Lab;
                else if (s.Contains("magazine")) v = ModuleVariant.Magazine;
                else if (c.hangar > 0f) { fam = ModuleFamily.Hangar; v = ModuleVariant.HangarBay; }
                else v = ModuleVariant.Crate;
                return;
            case ComponentKind.Command: fam = ModuleFamily.Command; v = s.Contains("net") ? ModuleVariant.Net : ModuleVariant.Bridge; return;
            case ComponentKind.Special:
                fam = ModuleFamily.Special;
                v = c.ftlDrive > 0f || s.Contains("ftl") ? ModuleVariant.WarpCore : ModuleVariant.Cloak;
                return;
            default: fam = ModuleFamily.Generic; v = ModuleVariant.Block; return;
        }
    }

    /// Stage 2 base heights by role (§7.2): frame 0.5, armour 0.55 (heavy 0.65), interior 0.7, command 1.1, reactor 0.9.
    public static float BaseHeight(ModuleFamily f, ModuleVariant v)
    {
        switch (f)
        {
            case ModuleFamily.Frame: return 0.5f;
            case ModuleFamily.Armour: return v == ModuleVariant.Neutronium || v == ModuleVariant.Monolith ? 0.65f : 0.55f;
            case ModuleFamily.Command: return 1.1f;
            case ModuleFamily.Reactor: return 0.9f;
            default: return 0.7f;
        }
    }

    /// Seeded per cell; on a mirrored design both sides get the same numbers (stage 4).
    public GenRng CellRng(int lx, int ly, int salt)
    {
        int my = mirrored ? Mathf.Min(ly, H - 1 - ly) : ly;
        return new GenRng(ShipGenHash.Hash3(seed ^ unchecked((uint)salt * 0x45d9f3bu), lx, my));
    }

    /// +1 on the port half, −1 on the starboard half of a mirrored design, so mirrored offsets flip.
    public float MirrorSign(int ly) => mirrored && ly > (H - 1) * 0.5f ? -1f : 1f;
}

/// Deterministic hashing shared by every stage (and by tools' preview script, which mirrors it).
public static class ShipGenHash
{
    public static uint Hash32(uint a)
    {
        unchecked
        {
            a = (a ^ 61u) ^ (a >> 16);
            a = a + (a << 3);
            a ^= a >> 4;
            a = a * 0x27d4eb2du;
            a ^= a >> 15;
            return a;
        }
    }

    public static uint Hash3(uint seed, int x, int y)
    {
        unchecked
        {
            return Hash32(seed ^ Hash32((uint)(x * 73856093)) ^ Hash32((uint)(y * 19349663 + 0x5bd1e995)));
        }
    }

    public static uint Fnv1a(string text)
    {
        unchecked
        {
            uint hsh = 2166136261u;
            for (int i = 0; i < text.Length; i++) { hsh ^= (byte)text[i]; hsh *= 16777619u; }
            return hsh;
        }
    }

    /// 64-bit FNV-1a, hex: the layout part of a cache key.
    public static string Fnv64Hex(string text)
    {
        unchecked
        {
            ulong hsh = 14695981039346656037ul;
            for (int i = 0; i < text.Length; i++) { hsh ^= text[i]; hsh *= 1099511628211ul; }
            return hsh.ToString("x16");
        }
    }

    /// Smooth lattice noise in −1..1.
    public static float ValueNoise(uint seed, float x, float y)
    {
        int ix = Mathf.FloorToInt(x), iy = Mathf.FloorToInt(y);
        float fx = x - ix, fy = y - iy;
        float sx = fx * fx * (3f - 2f * fx), sy = fy * fy * (3f - 2f * fy);
        float v00 = Lattice(seed, ix, iy), v10 = Lattice(seed, ix + 1, iy);
        float v01 = Lattice(seed, ix, iy + 1), v11 = Lattice(seed, ix + 1, iy + 1);
        float a = v00 + (v10 - v00) * sx;
        float b = v01 + (v11 - v01) * sx;
        return a + (b - a) * sy;
    }

    static float Lattice(uint seed, int x, int y) => (Hash3(seed, x, y) & 0xFFFF) / 65535f * 2f - 1f;
}

/// xorshift32 — the decoration dice. A class so a recipe can pass it around without copying state.
public sealed class GenRng
{
    uint st;
    public GenRng(uint seed) { st = seed != 0 ? seed : 0x9E3779B9u; }
    public uint Next()
    {
        unchecked
        {
            uint x = st;
            x ^= x << 13; x ^= x >> 17; x ^= x << 5;
            st = x;
            return x;
        }
    }
    public float F() => (Next() & 0xFFFFFF) / 16777216f;
    public float Range(float a, float b) => a + (b - a) * F();
}
