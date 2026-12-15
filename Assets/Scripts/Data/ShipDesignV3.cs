using System.Collections.Generic;
using System.Text;
using UnityEngine;

// ============================================================================================
// SHIP DESIGN v3, PHASE P0: THE LAYOUT FORMAT (docs/ship-design-v3.md §11)
//
// The data foundation for cell shapes (P3), exterior attachments (P4), paint and finish (P5) and gun sizes
// (P6). P0 stores and round-trips the new data; nothing reads it for stats or looks yet (hidden defaults).
//
// LAYOUT STRING. LayoutSnapshot is "hull|role|size|parts|F" followed by TAGGED, order-free sections:
//
//     hull|role|size|id@x,y#g*/f;...|F[|S<species>][|V3][|C<x,y,s;...>][|M<x,y,r;...>][|X<att;...>]
//
//   S   Dev Mode "Design as" species, an int 0..4 (the old positional "|S<n>", now one tag of many).
//   V3  schema marker; written iff any of C, M, X is.
//   C   cell shapes, only the non-zero ones: "x,y,shape[,z]" joined by ';' (shape 1..ShapeMax, §2.1; z = layer
//       when not 0, 2026-12-14 lattice).
//   M   multi-tile weapon mounts: "x,y,rot[,z]" (anchor tile, footprint rotation 0..3; z = layer, 2026-12-14). The footprint and the
//       size class come from the anchor tile's component (MountSizeOf), never from the string.
//   X   exterior attachments: "id@x,y,side,size,design,dihedral,sweep,z,region,m" (m = mirrored 0/1).
//
// READER: FromLayout hands every field after "F" to ReadLayoutSection; its first character picks the parser
//   and an unknown tag is skipped, so later versions can add sections. A malformed entry inside a known
//   section is dropped, the rest of the section still reads. Fixed-grid layouts (no "F") only read S.
// WRITER: sections go out in the fixed order S, V3, C, M, X and only when non-empty, so A DESIGN THAT USES
//   NOTHING NEW SNAPSHOTS BYTE-FOR-BYTE AS BEFORE (no "outdated" flood: UnitManager compares snapshots).
//   Shapes, mounts and attachments change stats, so changing them does mark ships outdated.
//
// COSMETICS ARE NOT IN THE LAYOUT. Paint, pattern, decals and per-cell FINISH live in ShipSkin (§5), saved in
//   ShipDesignDTO.skin. Repainting never changes LayoutSnapshot, so it never outdates a ship. Three hashes:
//     StatsHash     = the layout (what ships are built to; same identity as the Outdated compare).
//     SkinGeomHash  = only the skin fields that change GEOMETRY (default finish + finish map); 0 = none, so
//                     an unpainted design's model cache key is unchanged. Goes into the model cache key.
//     LookHash      = the whole skin (colours, pattern, decals, finish); 0 = inherit. Materials/thumbnails.
//
// SAVE: ShipDesignDTO.layoutVersion / mounts / attachments / skin; ShipDesignPart.shape. All default for an
//   old save (JsonUtility keeps the initializer of a missing field).
//
// Offline mirror + round-trip test: tools/layout-format-check.mjs (keep the two in step).
// ============================================================================================

/// Weapon mount size class (§6.1). Append only. Until ComponentDef carries its own sizeClass (P6), it is read
/// from the component id (ShipDesign.SizeClassOfId).
public enum WeaponSizeClass { S, M, L, H, Spinal }

/// A multi-tile weapon mount (§6.1): its anchor tile (= the system's primary) and footprint rotation. The
/// covered tiles are ordinary ShipDesignParts with the mount's id and group.
[System.Serializable]
public class ShipMount
{
    public int x, y;
    /// Footprint rotation 0..3 (90° steps clockwise in plan).
    public int rot;
    /// 2026-12-14 lattice: the anchor tile's layer (0 for every mount before the lattice). Layout "M x,y,r[,z]".
    public int z;

    public ShipMount Copy() => new ShipMount { x = x, y = y, rot = rot, z = z };
}

/// An exterior attachment (§4.1): wing, fin, radiator, antenna, … rooted on a hull cell's edge, outside the
/// hull. Not a cell. The catalogue (AttachmentDef) arrives with P4; P0 keeps whatever id it is given.
[System.Serializable]
public class ShipAttachment
{
    public string id;
    /// The hull cell it roots on.
    public int x, y;
    /// Which edge of that cell: 0 astern, 1 bow, 2 port, 3 starboard.
    public int side;
    /// 0 S, 1 M, 2 L.
    public int size;
    /// Cosmetic profile, e.g. "swept". Never contains ',', ';', '|' or '@' (SafeToken).
    public string design = "";
    /// Degrees −20..30, extra sweep −30..30, mount height −1 ventral / 0 mid / 1 dorsal.
    public int dihedral, sweep, z;
    /// Paint region 0..3 (hull / secondary / accent / trim).
    public int region;
    /// The twin on the mirror edge is implied (not stored) when true.
    public bool mirrored = true;

    public ShipAttachment Copy() => new ShipAttachment { id = id, x = x, y = y, side = side, size = size, design = design,
        dihedral = dihedral, sweep = sweep, z = z, region = region, mirrored = mirrored };
}

/// A design's cosmetic skin (§5.1): paint, pattern, weathering, decals and per-cell finish. Saved as JSON in
/// ShipDesignDTO.skin; ShipDesign.skin == null means "inherit the empire's fleet skin" with civ-default finish.
/// P5 builds the editor and renderer; P0 only stores it.
[System.Serializable]
public class ShipSkin
{
    public int v = 1;
    /// true = colours/pattern/decals come from the empire's fleet default (CivLivery.FleetSkin, P5). The
    /// finish fields are per design either way.
    public bool inherit = true;
    public Color32 primary, secondary, accent, trim;
    public byte pattern; public float pScale = 1.5f, pRot, pOffX, pOffY;
    public byte patA = 1, patB = 2;
    public float weather, grime;
    /// §3 finish for cells the map doesn't name: 0 = civ default, 1 Angular, 2 Smooth, 3 Plated, 4 Faceted, 5 Organic.
    public byte finishDefault;
    /// Painted finishes, "x,y,f;..." (geometry: in SkinGeomHash).
    public string finishMap = "";
    /// Per-cell paint region override, "x,y,r[,p];..." (r 0..3; p = 1 turns the pattern off there).
    public string paintMap = "";
    public string emblem = ""; public Vector2 emblemPos; public float emblemSize = 1.5f, emblemRot; public bool emblemBoth = true;
    public string hullText = ""; public Vector2 textPos; public float textSize = 0.6f; public byte textFont;

    public const int FinishMax = 5;

    public string ToJson() => JsonUtility.ToJson(this);

    /// null for "" or unreadable text (= inherit).
    public static ShipSkin FromJson(string json)
    {
        if (string.IsNullOrEmpty(json)) return null;
        try { return JsonUtility.FromJson<ShipSkin>(json); }
        catch (System.Exception) { return null; }
    }

    public ShipSkin Copy() => FromJson(ToJson());
}

public partial class ShipDesign
{
    // ---- v3 data (§11.2) ----
    /// Multi-tile weapon mounts (P6). Empty on every design before v3.
    public List<ShipMount> mounts = new List<ShipMount>();
    /// Exterior attachments (P4). Empty on every design before v3.
    public List<ShipAttachment> attachments = new List<ShipAttachment>();
    /// Cosmetic skin (P5); null = inherit the fleet skin. Never part of LayoutSnapshot.
    public ShipSkin skin;

    /// Cell shape codes (§2.1): 0 square; 1–4 right triangle (solid corner c0..c3); 5–8 quarter-round; 9–16 wedges.
    /// 2026-12-14 (designer pieces, Data/ShipPieces.cs): 17 slope, 18 half, 19 corner, 20 inner corner — 3D lattice
    /// plate shapes oriented by the part's rot. An older build reads 17+ as square (its ShapeMax was 16).
    /// 2026-12-14 hull shapes: 21..45 (ShipShapes: quarter, panel, truss, 1:2 and 2:1 slopes, hips, valleys, bevels,
    /// curves, cylinder, cone, angled plate, pyramid, prow). An older build reads them as square.
    public const byte ShapeSquare = 0, ShapeMax = ShipShapes.Last;
    public const int LayoutV3 = 3;
    /// 2026-12-14 (3D lattice designer): ShipDesignDTO.layoutVersion of a design with a tile off layer 0 or a
    /// rotated piece. Informational: the layout string carries z / rot per entry, nothing branches on it.
    public const int LayoutLattice = 4;

    /// True when any tile sits off layer 0 or carries a rotation (the lattice designer's data).
    public bool UsesLattice
    {
        get
        {
            foreach (var p in parts) if (p.z != 0 || p.rot != 0) return true;
            foreach (var m in mounts) if (m != null && m.z != 0) return true;
            return false;
        }
    }
    public const string V3Mark = "V3";

    /// True when the design uses any v3 layout feature (a shaped cell, a mount or an attachment).
    public bool UsesV3Layout
    {
        get
        {
            if (mounts.Count > 0 || attachments.Count > 0) return true;
            foreach (var p in parts) if (p.shape != ShapeSquare) return true;
            return false;
        }
    }

    /// ShipDesignDTO.layoutVersion: 0 = pre-v3, 3 = uses v3 data, 4 = uses the 3D lattice (2026-12-14).
    public int LayoutVersion => UsesLattice ? LayoutLattice : UsesV3Layout ? LayoutV3 : 0;

    // ---- accessors (for the mesher, the designer and the race recipes) ----
    /// The shape of the tile at (x, y); 0 (square) when empty.
    public byte ShapeAt(int x, int y) => ShapeAt(x, y, 0);
    public byte ShapeAt(int x, int y, int z) { var p = At(x, y, z); return p != null ? p.shape : ShapeSquare; }

    /// The mount anchored at (x, y) (layer 0), or null.
    public ShipMount MountAt(int x, int y) => MountAt(x, y, 0);

    public ShipMount MountAt(int x, int y, int z)
    {
        foreach (var m in mounts) if (m.x == x && m.y == y && m.z == z) return m;
        return null;
    }

    /// The mount's size class, from its anchor tile's component (S when the anchor is gone).
    public WeaponSizeClass MountSizeOf(ShipMount m) { var p = m != null ? At(m.x, m.y, m.z) : null; return SizeClassOfId(p?.id); }

    /// A component's mount size class: spinal blocks are Spinal; ids ending "_m" / "_l" / "_h" are the §6.1
    /// size variants; everything else (every block today) is Small.
    public static WeaponSizeClass SizeClassOfId(string id)
    {
        if (string.IsNullOrEmpty(id)) return WeaponSizeClass.S;
        var c = ShipComponents.Get(id);
        if (c != null && c.spinal) return WeaponSizeClass.Spinal;
        if (id.EndsWith("_m")) return WeaponSizeClass.M;
        if (id.EndsWith("_l")) return WeaponSizeClass.L;
        if (id.EndsWith("_h")) return WeaponSizeClass.H;
        return WeaponSizeClass.S;
    }

    /// Per-cell finish, CanvasW × CanvasH, index y * CanvasW + x: the skin's map, else its default; 0 = the civ
    /// default (the mesher resolves 0 by race). All zero when there is no skin.
    public byte[] FinishGrid()
    {
        var g = new byte[CanvasW * CanvasH];
        if (skin == null) return g;
        byte def = (byte)Mathf.Clamp(skin.finishDefault, 0, ShipSkin.FinishMax);
        if (def != 0) for (int i = 0; i < g.Length; i++) g[i] = def;
        if (!string.IsNullOrEmpty(skin.finishMap))
            foreach (var item in skin.finishMap.Split(';'))
            {
                var t = item.Split(',');
                if (t.Length >= 3 && int.TryParse(t[0], out int x) && int.TryParse(t[1], out int y) && int.TryParse(t[2], out int f)
                    && InCanvas(x, y) && f >= 0 && f <= ShipSkin.FinishMax)
                    g[y * CanvasW + x] = (byte)f;
            }
        return g;
    }

    /// One cell's finish (see FinishGrid). Reads a grid cached until the skin, its default or its map changes
    /// (strings are immutable, so a reference check on finishMap sees every edit): no allocation per call.
    public int FinishAt(int x, int y)
    {
        if (!InCanvas(x, y) || skin == null) return 0;
        if (finishCache == null || finishCacheSkin != skin || finishCacheDef != skin.finishDefault
            || !ReferenceEquals(finishCacheMap, skin.finishMap))
        {
            finishCache = FinishGrid();
            finishCacheSkin = skin; finishCacheDef = skin.finishDefault; finishCacheMap = skin.finishMap;
        }
        return finishCache[y * CanvasW + x];
    }
    byte[] finishCache; ShipSkin finishCacheSkin; string finishCacheMap; byte finishCacheDef;

    // ---- hashes: stats vs look (§5.3, §11.1) ----
    /// FNV-1a 32-bit over the string's UTF-16 code units (stable across runs and platforms; mirrored in
    /// tools/layout-format-check.mjs). 0 for null/"".
    public static uint StableHash(string s)
    {
        if (string.IsNullOrEmpty(s)) return 0;
        uint h = 2166136261;
        for (int i = 0; i < s.Length; i++) { h ^= s[i]; h *= 16777619; }
        return h;
    }

    /// What ships are built to: changes iff LayoutSnapshot does. Repainting never changes it.
    public uint StatsHash() => StableHash(LayoutSnapshot());

    /// The skin fields that change the generated MESH (finish default + finish map). 0 when none, so a design
    /// without finishes keys the model cache exactly as before. Add to the model cache key (§5.3).
    public uint SkinGeomHash()
    {
        if (skin == null || (skin.finishDefault == 0 && string.IsNullOrEmpty(skin.finishMap))) return 0;
        return StableHash("g" + skin.finishDefault + "|" + (skin.finishMap ?? ""));
    }

    /// The whole cosmetic skin (paint, pattern, decals, finish); 0 = inherit. For materials and thumbnails.
    public uint LookHash() => skin == null ? 0 : StableHash(skin.ToJson());

    // ---- copy ----
    /// Deep-copies mounts, attachments and skin onto another design (Clone, the designer's CopyInto).
    public void CopyV3Into(ShipDesign to)
    {
        to.mounts = new List<ShipMount>();
        foreach (var m in mounts) if (m != null) to.mounts.Add(m.Copy());
        to.attachments = new List<ShipAttachment>();
        foreach (var a in attachments) if (a != null) to.attachments.Add(a.Copy());
        to.skin = skin?.Copy();
    }

    /// Drops mounts whose anchor tile is gone (Normalize).
    void PruneMounts()
    {
        if (mounts == null) { mounts = new List<ShipMount>(); return; }
        if (mounts.Count > 0) mounts.RemoveAll(m => m == null || At(m.x, m.y, m.z) == null);
        if (attachments == null) attachments = new List<ShipAttachment>();
    }

    // ---- layout writer ----
    /// Appends "|V3|C…|M…|X…" (each only when non-empty; nothing at all for a pre-v3 design).
    void AppendV3Sections(StringBuilder sb)
    {
        if (!UsesV3Layout) return;
        sb.Append('|').Append(V3Mark);
        bool first = true;
        foreach (var p in parts)
        {
            if (p.shape == ShapeSquare) continue;
            sb.Append(first ? "|C" : ";").Append(p.x).Append(',').Append(p.y).Append(',').Append(p.shape);
            if (p.z != 0) sb.Append(',').Append(p.z);   // 2026-12-14 lattice layer, only off layer 0
            first = false;
        }
        for (int i = 0; i < mounts.Count; i++)
        {
            var m = mounts[i];
            sb.Append(i == 0 ? "|M" : ";").Append(m.x).Append(',').Append(m.y).Append(',').Append(m.rot);
            if (m.z != 0) sb.Append(',').Append(m.z);   // 2026-12-14 lattice layer, only off layer 0
        }
        for (int i = 0; i < attachments.Count; i++)
        {
            var a = attachments[i];
            sb.Append(i == 0 ? "|X" : ";").Append(SafeToken(a.id)).Append('@').Append(a.x).Append(',').Append(a.y)
              .Append(',').Append(a.side).Append(',').Append(a.size).Append(',').Append(SafeToken(a.design))
              .Append(',').Append(a.dihedral).Append(',').Append(a.sweep).Append(',').Append(a.z)
              .Append(',').Append(a.region).Append(',').Append(a.mirrored ? 1 : 0);
        }
    }

    /// A token that can't break the grammar: '|', ';', ',', '@' become '_'.
    static string SafeToken(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        if (s.IndexOfAny(LayoutSeparators) < 0) return s;
        var c = s.ToCharArray();
        for (int i = 0; i < c.Length; i++) if (System.Array.IndexOf(LayoutSeparators, c[i]) >= 0) c[i] = '_';
        return new string(c);
    }
    static readonly char[] LayoutSeparators = { '|', ';', ',', '@' };

    // ---- layout reader ----
    /// One tagged section after "F" (FromLayout). Its first character picks the parser; unknown tags are
    /// ignored. A fixed-grid layout (freeform false) only reads S: v3 data never exists on the old grid.
    void ReadLayoutSection(string sec, bool freeform)
    {
        if (string.IsNullOrEmpty(sec)) return;
        string body = sec.Substring(1);
        switch (sec[0])
        {
            case 'S':
                if (int.TryParse(body, out int sp) && sp >= 0 && sp <= 4) species = sp;
                return;
            case 'C':
                if (!freeform || body.Length == 0) return;
                foreach (var item in body.Split(';'))
                {
                    var t = item.Split(',');
                    if (t.Length < 3 || !int.TryParse(t[0], out int x) || !int.TryParse(t[1], out int y) || !int.TryParse(t[2], out int s)) continue;
                    if (s <= ShapeSquare || s > ShapeMax) continue;
                    int cz = 0;   // 2026-12-14: optional 4th field = layer
                    if (t.Length >= 4 && !int.TryParse(t[3], out cz)) continue;
                    var p = At(x, y, cz);
                    if (p != null) p.shape = (byte)s;
                }
                return;
            case 'M':
                if (!freeform || body.Length == 0) return;
                foreach (var item in body.Split(';'))
                {
                    var t = item.Split(',');   // extra trailing fields (a later version) are ignored
                    if (t.Length < 3 || !int.TryParse(t[0], out int x) || !int.TryParse(t[1], out int y) || !int.TryParse(t[2], out int r)) continue;
                    if (!InCanvas(x, y) || r < 0 || r > 3) continue;
                    // 2026-12-14: an optional 4th field = layer (a non-number there is a later version's field: layer 0).
                    int mz = 0;
                    if (t.Length >= 4 && !int.TryParse(t[3], out mz)) mz = 0;
                    if (!InLayers(mz)) continue;
                    mounts.Add(new ShipMount { x = x, y = y, rot = r, z = mz });
                }
                return;
            case 'X':
                if (!freeform || body.Length == 0) return;
                foreach (var item in body.Split(';'))
                {
                    int at = item.IndexOf('@'); if (at <= 0) continue;
                    var t = item.Substring(at + 1).Split(',');
                    if (t.Length < 10) continue;
                    if (!int.TryParse(t[0], out int x) || !int.TryParse(t[1], out int y) || !int.TryParse(t[2], out int side)
                        || !int.TryParse(t[3], out int size) || !int.TryParse(t[5], out int dih) || !int.TryParse(t[6], out int sweep)
                        || !int.TryParse(t[7], out int z) || !int.TryParse(t[8], out int region) || !int.TryParse(t[9], out int mir)) continue;
                    if (!InCanvas(x, y) || side < 0 || side > 3) continue;
                    attachments.Add(new ShipAttachment { id = item.Substring(0, at), x = x, y = y, side = side, size = size, design = t[4],
                        dihedral = dih, sweep = sweep, z = z, region = region, mirrored = mir != 0 });
                }
                return;
            default:
                return;   // 'V' (the V3 marker) and any tag a later version adds
        }
    }

    // ---- DTO (ShipDesignLibrary.ToDTO / FromDTO) ----
    internal void WriteV3(ShipDesignDTO dto)
    {
        dto.layoutVersion = LayoutVersion;
        dto.mounts = new List<ShipMount>();
        foreach (var m in mounts) if (m != null) dto.mounts.Add(m.Copy());
        dto.attachments = new List<ShipAttachment>();
        foreach (var a in attachments) if (a != null) dto.attachments.Add(a.Copy());
        dto.skin = skin != null ? skin.ToJson() : "";
    }

    internal void ReadV3(ShipDesignDTO dto)
    {
        mounts = new List<ShipMount>();
        attachments = new List<ShipAttachment>();
        skin = ShipSkin.FromJson(dto.skin);
        // Same acceptance rules as ReadLayoutSection, so the library design and a ship's built layout of it
        // always snapshot equal (UnitManager.Outdated) even after a hand-edited save.
        foreach (var p in parts) if (p.shape > ShapeMax) p.shape = ShapeSquare;
        if (dto.canvas < 1) return;   // the old fixed grid never had mounts or attachments
        if (dto.mounts != null) foreach (var m in dto.mounts) if (m != null && InLattice(m.x, m.y, m.z) && m.rot >= 0 && m.rot <= 3) mounts.Add(m.Copy());
        if (dto.attachments != null) foreach (var a in dto.attachments)
            if (a != null && !string.IsNullOrEmpty(a.id) && InCanvas(a.x, a.y) && a.side >= 0 && a.side <= 3) attachments.Add(a.Copy());
    }
}
