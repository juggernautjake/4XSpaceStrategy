using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// SHIP PIECE KIT (2026-12-14, designer pieces pass) — one procedural mini-mesh per lattice piece, in its
// race's form language. Shared by the designer's 3D build view (ShipDesignerWindow.Lattice.cs), the piece
// preview under the cursor, and the GENERATED in-game model of a lattice design (ShipModelGen.Pieces.cs),
// so what you build is what flies.
//
// A CELL is drawn as:
//   * a BODY — the cell's cube, only its faces that do not touch another full cube (so a hull reads as one
//     skin), with the race's edge profile on its convex edges (bevel width and segments, corner caps), and
//     per-race surface detail: Terran panel insets + greebles, Pyrothian thick slabs + glowing vents + rim
//     spikes, Cryithn wide faceted cuts + crystal growths, Sylvan rounded edges + ribs, Aquarii fully
//     rounded teardrop edges. Machinery cells carry a band of their system colour (MARK) on open sides.
//     Shaped plates (ShipDesignPart.shape, ShipPieces.cs) are convex cuts of the cube oriented by rot.
//   * a FITTING — what the piece IS (ShipPieces.ArchOf): turret + kinetic barrels, beam lens, missile tube
//     grid, torpedo tube, hangar door frame, PD ball, engine bell / ion grid / magnetic rings / gravitic ring,
//     reactor core, shield emitter, dish / phased panel, cargo frame, crane, drill, bridge, warp coils,
//     struts, spines, wings, fins. Built once per (arch, race, lod, primary, palette) in a local frame and
//     CACHED (thread-safe), then stamped with the cell's orientation: weapons turn to their firing facing,
//     drives point their exhaust by rot, structure follows rot.
//   * the race's FORM PROFILE (PieceProfile) is applied to every cached fitting: cylinder sides (Terran 8,
//     Aquarii 12, Pyrothian 6, Cryithn 4, Sylvan 9), bulk, taper toward the muzzle (Aquarii teardrops),
//     an upward bend (Sylvan growth), crystals for balls and flat facet normals (Cryithn).
//
// Frames. Model space: +Z bow (lattice x), +X starboard (lattice y), +Y up (lattice z), one cell = 1 unit.
// Fitting frames: MOUNT (mount plane y = 0, +Y out of the hull, +Z = facing), EXHAUST (face plane z = 0,
// +Z = exhaust out of the hull), DOOR (face plane y = 0, +Y out), CENTRE (cell centre, +Z = forward by rot).
//
// Threads: Cells() reads ShipDesign / ShipComponents / ShipBlockStyle (main thread). Everything else is
// pure GenMesh math (worker-safe; the fitting cache locks).
// ============================================================================================

/// One lattice cell, resolved for the piece mesher (main thread fills it; pure afterwards).
public struct PieceCell
{
    public int x, y, z;
    public PieceArch arch;
    public byte rot, shape;
    /// Weapon / PD systems: firing facing, degrees clockwise from the bow. Others 0.
    public int facing;
    public int group;
    public bool primary;
    /// ShipBlockPalette index of the component's style (MARK / glow colours).
    public int pal;
    /// 6 bits per direction (ShipPieceKit.Up..Port): a neighbour cell is there / it is a full cube / the face
    /// is on open space.
    public byte occ, solid, open;
    /// Where the fitting sits (ShipPieceKit direction index).
    public byte mount;
}

/// A race's form language for the piece meshes.
public sealed class PieceProfile
{
    public string name;
    public float bevel;          // edge cut / round width on convex body edges
    public int bevelSegs;        // 1 = chamfer, 2+ = rounded
    public float plate;          // raised panel height on hull plates (0 = none)
    public int segs;             // cylinder / sphere sides
    public float bulk = 1f;      // fitting scale across
    public float taper;          // fitting narrowing toward +Z (muzzle / tip)
    public float bend;           // fitting curving upward toward +Z
    public bool facet;           // flat normals on fittings (crystal)
    public bool crystals;        // balls and domes as crystal bipyramids
    public bool greeble, ribs, vents, spikes;
}

public static class ShipPieceKit
{
    // ---- directions (lattice order, same as the designer's L3Faces) ----
    public const int Up = 0, Down = 1, Bow = 2, Stern = 3, Stbd = 4, Port = 5;
    static readonly Vector3Int[] LDir =
    {
        new Vector3Int(0, 0, 1), new Vector3Int(0, 0, -1), new Vector3Int(1, 0, 0),
        new Vector3Int(-1, 0, 0), new Vector3Int(0, 1, 0), new Vector3Int(0, -1, 0),
    };
    /// Lattice vector (x bow, y starboard, z up) -> model vector (+X starboard, +Y up, +Z bow).
    public static Vector3 ModelDir(Vector3Int v) => new Vector3(v.y, v.z, v.x);
    public static Vector3 ModelDir(int d) => ModelDir(LDir[d]);
    public static Vector3Int LatticeDir(int d) => LDir[d];
    public static Vector3 ModelPos(int x, int y, int z) => new Vector3(y, z, x);

    public static int DirIndex(Vector3Int v)
    {
        for (int d = 0; d < 6; d++) if (LDir[d] == v) return d;
        return Up;
    }

    const int HULL = GenMesh.Hull, ACC = GenMesh.Accent, DARK = GenMesh.Dark;
    static int Mark(int pal) => GenMesh.Paint(GenMesh.Mark, pal);
    static int Glow(int pal) => GenMesh.Paint(GenMesh.Emis, pal);
    static readonly int WarpGlow = GenMesh.Paint(GenMesh.Emis, ShipBlockPalette.Warp);

    // ---- race profiles ----
    static readonly PieceProfile[] Profiles =
    {
        // Terran: clean industrial boxes, small chamfers, panel insets, greebles.
        new PieceProfile { name = "Terran", bevel = 0.07f, bevelSegs = 1, plate = 0.022f, segs = 8, greeble = true },
        // Aquarii: smooth rounded teardrops, fin-like.
        new PieceProfile { name = "Aquarii", bevel = 0.30f, bevelSegs = 3, plate = 0f, segs = 12, bulk = 1.05f, taper = 0.32f },
        // Pyrothian: heavy angular slabs, vents, spikes.
        new PieceProfile { name = "Pyrothian", bevel = 0.10f, bevelSegs = 1, plate = 0.065f, segs = 6, bulk = 1.18f, vents = true, spikes = true },
        // Cryithn: faceted crystal shards.
        new PieceProfile { name = "Cryithn", bevel = 0.25f, bevelSegs = 1, plate = 0f, segs = 4, facet = true, crystals = true },
        // Sylvan: organic curves, branching ribs.
        new PieceProfile { name = "Sylvan", bevel = 0.21f, bevelSegs = 2, plate = 0f, segs = 9, taper = 0.16f, bend = 0.22f, ribs = true },
    };

    /// The form profile of a race (SpeciesDatabase order 0 Terrans .. 4 Sylvans; out of range = Terran).
    public static PieceProfile ProfileOf(int species) => Profiles[species >= 0 && species < Profiles.Length ? species : 0];

    // ============================================================================================
    // STAGE 0 (main thread): a design -> cells
    // ============================================================================================
    /// Every part of `d` resolved for the mesher. Main thread.
    public static PieceCell[] Cells(ShipDesign d)
    {
        if (d == null) return new PieceCell[0];
        var at = new Dictionary<int, ShipDesignPart>(d.parts.Count);
        foreach (var p in d.parts) at[ShipDesign.CellKey(p.x, p.y, p.z)] = p;
        var facings = new Dictionary<int, int>();
        foreach (var sys in d.Systems())
        {
            var sc = ShipComponents.Get(sys[0].id);
            if (ShipDesign.HasArc(sc)) facings[sys[0].group] = d.FacingOf(sys);
        }
        var cells = new PieceCell[d.parts.Count];
        for (int i = 0; i < d.parts.Count; i++)
        {
            var p = d.parts[i];
            var c = ShipComponents.Get(p.id);
            var pc = new PieceCell
            {
                x = p.x, y = p.y, z = p.z, rot = p.rot, shape = p.shape, group = p.group, primary = p.primary,
                arch = c != null ? ShipPieces.ArchOf(c) : ShipPieces.ArchOf(p.id),
                pal = ShipBlockPalette.Of(c != null ? ShipBlockStyle.For(c) : ShipBlockStyle.For(p.id ?? "")),
            };
            if (facings.TryGetValue(p.group, out int fdeg)) pc.facing = fdeg;
            Neighbours(d, at, ref pc);
            cells[i] = pc;
        }
        return cells;
    }

    /// The neighbour / open masks and the mount of a cell, from the design's cells (`at`, by CellKey).
    static void Neighbours(ShipDesign d, Dictionary<int, ShipDesignPart> at, ref PieceCell pc)
    {
        pc.occ = pc.solid = pc.open = 0;
        for (int dd = 0; dd < 6; dd++)
        {
            var v = LDir[dd];
            int nx = pc.x + v.x, ny = pc.y + v.y, nz = pc.z + v.z;
            ShipDesignPart n = null;
            if (at != null) at.TryGetValue(ShipDesign.CellKey(nx, ny, nz), out n);
            else n = d.At(nx, ny, nz);
            if (n != null)
            {
                pc.occ |= (byte)(1 << dd);
                // 2026-12-14 hull shapes: "solid" = the neighbour COVERS this cell's face there (its face toward us
                // holds all of ours): a cube against a cube or a slope's full back; a slope's side triangle against
                // a cube or the same triangle of a flush slope / corner. Covered faces are not drawn.
                ulong mine = OwnFace(pc, dd), theirs = ShipShapes.FaceToward(n, ShipShapes.Opposite(dd));
                if (mine != 0 && (mine & ~theirs) == 0) pc.solid |= (byte)(1 << dd);
            }
            else if (dd <= Down || d.Outside(nx, ny, nz)) pc.open |= (byte)(1 << dd);
        }
        pc.mount = (byte)MountOf(pc);
    }

    /// A piece that is NOT placed yet (the designer's preview under the cursor), as it would sit at (x, y, z)
    /// of `d`. `facingDeg` is used only by guns. Main thread.
    public static PieceCell CellFor(ShipDesign d, int x, int y, int z, string id, byte rot, byte shape, int facingDeg, bool primary)
    {
        var c = ShipComponents.Get(id);
        var pc = new PieceCell
        {
            x = x, y = y, z = z, rot = rot, shape = shape, facing = facingDeg, primary = primary,
            arch = c != null ? ShipPieces.ArchOf(c) : ShipPieces.ArchOf(id),
            pal = ShipBlockPalette.Of(c != null ? ShipBlockStyle.For(c) : ShipBlockStyle.For(id ?? "")),
        };
        if (d != null) Neighbours(d, null, ref pc);
        else { pc.open = 63; pc.mount = (byte)MountOf(pc); }
        return pc;
    }

    /// The coverage of a cell's own face toward `dir` (ShipShapes face samples): a full cube all of it, thin
    /// structure none, a shaped plate its shape's.
    static ulong OwnFace(PieceCell pc, int dir)
    {
        if (ShipPieces.IsThinStructure(pc.arch)) return 0;
        if (pc.shape == 0 || !ShipShapes.Known(pc.shape)) return ShipShapes.FullFace;
        return ShipShapes.FaceSig(pc.shape, pc.rot, dir);
    }

    /// Clear the "solid neighbour" bit toward direction `dir` (the designer: a neighbour drawn as a see-through
    /// ghost does not hide this cell's face).
    public static PieceCell Unsolid(PieceCell pc, int dir) { pc.solid &= (byte)~(1 << dir); return pc; }

    /// Does this piece fill its whole cube (so the neighbour's face against it is hidden)?
    public static bool IsSolid(PieceArch a, byte shape) => ShipPieces.IsFullCube(shape) && !ShipPieces.IsThinStructure(a);

    static bool Has(byte mask, int d) => (mask & (1 << d)) != 0;

    /// Where the fitting goes: a drive on its exhaust face (by rot), a spinal through the bow, a hangar door on
    /// an open side (toward its facing first), everything else on the open top, else the open bottom, else the
    /// open side nearest its facing.
    public static int MountOf(PieceCell c)
    {
        if (ShipPieces.IsEngineArch(c.arch))
        {
            var f = ShipPieces.Forward(c.rot);
            return DirIndex(new Vector3Int(-f.x, -f.y, -f.z));
        }
        if (c.arch == PieceArch.SpinalRail || c.arch == PieceArch.SpinalLance || c.arch == PieceArch.Cracker) return Bow;
        // 2026-12-14 rotate any part: a system turned by hand (rot != 0) stands on the face its up points out of,
        // when nothing sits against that face; else the auto rule below (as for every unturned system).
        if (c.rot != 0 && !ShipPieces.IsHullBlock(c.arch) && FrameKind(c.arch) != Frame.Centre)
        {
            int d = DirIndex(ShipPieces.Up(c.rot));
            if (!Has(c.occ, d)) return d;
        }
        int faceSide = SideOfFacing(c.facing);
        bool door = c.arch == PieceArch.Hangar || c.arch == PieceArch.HeavyDeck || c.arch == PieceArch.Brood;
        if (door)
        {
            if (Has(c.open, faceSide)) return faceSide;
            for (int d = 2; d < 6; d++) if (Has(c.open, d)) return d;
        }
        if (Has(c.open, Up)) return Up;
        if (Has(c.open, Down)) return Down;
        if (Has(c.open, faceSide)) return faceSide;
        for (int d = 2; d < 6; d++) if (Has(c.open, d)) return d;
        return Up;
    }

    /// The side face nearest a horizontal facing (degrees clockwise from the bow).
    static int SideOfFacing(int deg)
    {
        int q = ((Mathf.RoundToInt(deg / 90f) % 4) + 4) % 4;
        return q == 0 ? Bow : q == 1 ? Stbd : q == 2 ? Stern : Port;
    }

    // ============================================================================================
    // EMIT (pure)
    // ============================================================================================
    /// One cell into `m` at model-space `centre` (its cube spans ±0.5). lod 0 full, 1 lighter, 2 plainest
    /// (no bevel, no detail, fittings only where they matter). `o` (may be null) collects effect anchors.
    public static void EmitCell(GenMesh m, PieceCell c, Vector3 centre, PieceProfile pf, int lod, ShipGenOut o)
    {
        bool thin = ShipPieces.IsThinStructure(c.arch);
        if (!thin)
        {
            if (ShipPieces.IsFullCube(c.shape)) Body(m, c, centre, pf, lod);
            else Shaped(m, c, centre, pf, lod);
        }
        if (ShipPieces.IsHullBlock(c.arch) && !thin) return;
        if (lod >= 2 && !ShipPieces.IsEngineArch(c.arch) && !thin && !(c.primary && ShipPieces.IsWeaponArch(c.arch))) return;
        // Buried machinery shows nothing past its body (nothing open to put a fitting on).
        if (!thin && c.open == 0 && !ShipPieces.IsEngineArch(c.arch)) return;
        if (ShipPieces.IsEngineArch(c.arch) && Has(c.occ, c.mount)) return;   // a nozzle against another cell is hidden
        bool showFitting = thin || c.primary || FittingOnEveryCell(c.arch);
        if (!showFitting) { if (lod == 0) MinorFitting(m, c, centre, pf); return; }

        var fit = Fitting(c.arch, ProfileIndex(pf), pf, lod, c.primary, c.pal);
        FrameOf(c, centre, out Rot3 R, out Vector3 t);
        if (FrameKind(c.arch) == Frame.Mount && (c.mount != Up && c.mount != Down) && !TurnedMount(c, out _, out _))
        {
            // A side mount: a short bracket out of the wall to a sponson the fitting stands on.
            Vector3 n = ModelDir(c.mount);
            Vector3 a = centre + n * 0.45f, b = t - Vector3.up * 0.02f;
            GenPrim.Box(m, new Xf((a + b) * 0.5f), Mathf.Abs(n.x) > 0.5f ? Mathf.Abs(b.x - a.x) + 0.1f : 0.36f, 0.08f, Mathf.Abs(n.z) > 0.5f ? Mathf.Abs(b.z - a.z) + 0.1f : 0.36f, HULL, true);
        }
        Stamp(m, fit.mesh, R, t);
        if (o != null) Anchors(o, c, fit, R, t);
    }

    static int ProfileIndex(PieceProfile pf)
    {
        for (int i = 0; i < Profiles.Length; i++) if (Profiles[i] == pf) return i;
        return 0;
    }

    /// Archetypes that put their fitting on every open cell of a system, not just the primary.
    static bool FittingOnEveryCell(PieceArch a)
        => ShipPieces.IsEngineArch(a) || a == PieceArch.Missile || a == PieceArch.Swarm || a == PieceArch.SeedPod
        || a == PieceArch.PdTracking || a == PieceArch.PdLaser || a == PieceArch.Flak || a == PieceArch.Pdc
        || a == PieceArch.Autocannon || a == PieceArch.Laser || a == PieceArch.Gauss || a == PieceArch.Coilgun
        || a == PieceArch.FtlWarp || a == PieceArch.FtlHyper || a == PieceArch.FtlLegacy
        || a == PieceArch.CargoBay || a == PieceArch.ContainerHold || a == PieceArch.Hangar || a == PieceArch.HeavyDeck || a == PieceArch.Brood;

    // ---- frames ----
    enum Frame { Mount, Exhaust, Door, Centre }

    static Frame FrameKind(PieceArch a)
    {
        if (ShipPieces.IsEngineArch(a)) return Frame.Exhaust;
        if (a == PieceArch.Hangar || a == PieceArch.HeavyDeck || a == PieceArch.Brood) return Frame.Door;
        if (ShipPieces.IsThinStructure(a) || a == PieceArch.SpinalRail || a == PieceArch.SpinalLance || a == PieceArch.Cracker) return Frame.Centre;
        return Frame.Mount;
    }

    /// A rotation whose local +Y is `up` and local +Z is `fwd` (they must be perpendicular unit vectors).
    public static Rot3 Basis(Vector3 up, Vector3 fwd)
    {
        Vector3 x = Vector3.Cross(up, fwd);
        return new Rot3 { m00 = x.x, m10 = x.y, m20 = x.z, m01 = up.x, m11 = up.y, m21 = up.z, m02 = fwd.x, m12 = fwd.y, m22 = fwd.z };
    }

    /// The model-space rotation of a piece turned by rot (forward, up from ShipPieces).
    /// 2026-12-14 designer mirror: with rot's reflection flag (ShipDesign.RotFlip) the piece's local x is negated
    /// first (a mirror twin is the true mirror image), so the matrix has determinant -1: normals still transform
    /// by it (orthogonal), GenMesh.Tri re-winds from them, and Stamp reverses the copied triangles.
    public static Rot3 RotOf(int rot)
    {
        var R = Basis(ModelDir(ShipPieces.Up(rot)), ModelDir(ShipPieces.Forward(rot)));
        if (ShipDesign.RotFlip(rot)) { R.m00 = -R.m00; R.m10 = -R.m10; R.m20 = -R.m20; }
        return R;
    }

    /// Does R reflect (determinant < 0)? Then copied triangles must be wound the other way.
    static bool Mirrors(Rot3 R)
        => R.m00 * (R.m11 * R.m22 - R.m12 * R.m21) - R.m01 * (R.m10 * R.m22 - R.m12 * R.m20) + R.m02 * (R.m10 * R.m21 - R.m11 * R.m20) < 0f;

    static Vector3 FacingDir(int deg)
    {
        float r = deg * Mathf.Deg2Rad;
        return new Vector3(Mathf.Sin(r), 0f, Mathf.Cos(r));
    }

    /// 2026-12-14 rotate any part: is this system turned by hand and standing on the face its rot's up points out
    /// of (MountOf honoured it)? Then `n` is that face's outward normal and `f` the fitting's forward (model
    /// space): a gun's firing facing laid into the face, anything else its rot's forward. A gun on a side wall
    /// that fires straight out of that wall keeps the sponson (false: upright on a bracket, as before).
    static bool TurnedMount(PieceCell c, out Vector3 n, out Vector3 f)
    {
        n = f = Vector3.zero;
        if (c.rot == 0 || ShipPieces.IsHullBlock(c.arch) || ShipPieces.IsEngineArch(c.arch)) return false;
        if (c.mount != DirIndex(ShipPieces.Up(c.rot))) return false;
        n = ModelDir(c.mount);
        if (ShipPieces.IsWeaponArch(c.arch))
        {
            Vector3 fd = FacingDir(c.facing);
            f = fd - n * Vector3.Dot(fd, n);
            if (f.sqrMagnitude < 0.25f) return false;
            f.Normalize();
            return true;
        }
        f = ModelDir(ShipPieces.Forward(c.rot));
        return true;
    }

    /// Negate a frame's local x (the reflection flag: the fitting is drawn as its mirror image; Stamp re-winds).
    static Rot3 FlipX(Rot3 R) { R.m00 = -R.m00; R.m10 = -R.m10; R.m20 = -R.m20; return R; }

    static void FrameOf(PieceCell c, Vector3 centre, out Rot3 R, out Vector3 t)
    {
        bool flip = ShipDesign.RotFlip(c.rot);
        switch (FrameKind(c.arch))
        {
            case Frame.Exhaust:
            {
                Vector3 e = ModelDir(c.mount);
                Vector3 up = Mathf.Abs(e.y) > 0.5f ? Vector3.forward : Vector3.up;
                // 2026-12-14 rotate any part: a ROLLED drive turns its nozzle about the thrust axis by its rot's up
                // (unrolled drives keep the old frame, so old ships look the same); a flagged one is mirrored.
                if (ShipDesign.RotRoll(c.rot) != 0) up = ModelDir(ShipPieces.Up(c.rot));
                R = Basis(up, e); if (flip) R = FlipX(R); t = centre + e * 0.5f; return;
            }
            case Frame.Door:
            {
                if (TurnedMount(c, out Vector3 tn, out Vector3 tf)) { R = Basis(tn, tf); if (flip) R = FlipX(R); t = centre + tn * 0.5f; return; }
                Vector3 n = ModelDir(c.mount);
                Vector3 f = Mathf.Abs(n.y) > 0.5f ? Vector3.forward : Vector3.up;
                R = Basis(n, f); t = centre + n * 0.5f; return;
            }
            case Frame.Centre:
                if (ShipPieces.IsThinStructure(c.arch)) R = RotOf(c.rot);
                else R = Basis(Vector3.up, Vector3.forward);
                t = centre; return;
            default:
            {
                // 2026-12-14 rotate any part: a turned system stands on its chosen face, rolled and flipped as set.
                if (TurnedMount(c, out Vector3 tn, out Vector3 tf)) { R = Basis(tn, tf); if (flip) R = FlipX(R); t = centre + tn * 0.5f; return; }
                Vector3 fd = FacingDir(c.facing);
                if (c.mount == Up) { R = Basis(Vector3.up, fd); t = centre + Vector3.up * 0.5f; return; }
                if (c.mount == Down) { R = Basis(Vector3.down, fd); t = centre + Vector3.down * 0.5f; return; }
                Vector3 n = ModelDir(c.mount);
                R = Basis(Vector3.up, fd); t = centre + n * 0.62f - Vector3.up * 0.12f; return;
            }
        }
    }

    /// Copy `src` into `dst`, rotated by R and moved to t.
    public static void Stamp(GenMesh dst, GenMesh src, Rot3 R, Vector3 t)
    {
        int b0 = dst.v.Count;
        for (int i = 0; i < src.v.Count; i++)
        {
            dst.v.Add(t + R.Mul(src.v[i]));
            dst.n.Add(R.Mul(src.n[i]));
            dst.uv.Add(src.uv[i]);
            dst.uvKind.Add(src.uvKind[i]);
        }
        bool flip = Mirrors(R);   // 2026-12-14 designer mirror: a reflected copy keeps its faces outward
        for (int k = 0; k < GenMesh.Slots; k++)
        {
            var s = src.tris[k]; var d = dst.tris[k];
            if (!flip) { for (int q = 0; q < s.Count; q++) d.Add(s[q] + b0); continue; }
            for (int q = 0; q + 2 < s.Count; q += 3) { d.Add(s[q] + b0); d.Add(s[q + 2] + b0); d.Add(s[q + 1] + b0); }
        }
    }

    // ============================================================================================
    // BODY: the cell's cube, open faces only, race edge profile
    // ============================================================================================
    static Vector3 D(int d) => ModelDir(d);
    static int Axis(int d) => d >> 1;

    static void Body(GenMesh m, PieceCell c, Vector3 centre, PieceProfile pf, int lod)
    {
        const float h = 0.5f;
        bool hullBlock = ShipPieces.IsHullBlock(c.arch);
        float b = lod >= 2 ? 0f : pf.bevel;
        if (c.arch == PieceArch.Bulkhead) b *= 0.6f;
        int segs = lod >= 1 ? 1 : Mathf.Max(1, pf.bevelSegs);
        int slot = m.Use(HULL);
        bool Exp(int d) => (c.solid & (1 << d)) == 0;
        // faces
        for (int f = 0; f < 6; f++)
        {
            if (!Exp(f)) continue;
            int a1 = (Axis(f) + 1) % 3, a2 = (Axis(f) + 2) % 3;
            Vector3 nf = D(f);
            var idx = new int[4];
            int k = 0;
            for (int s1 = 0; s1 < 2; s1++)
                for (int s2 = 0; s2 < 2; s2++)
                {
                    int d1 = a1 * 2 + (s1 == 0 ? 0 : 1), d2 = a2 * 2 + ((s1 ^ s2) == 0 ? 0 : 1);
                    Vector3 p = centre + nf * h + D(d1) * (h - (Exp(d1) ? b : 0f)) + D(d2) * (h - (Exp(d2) ? b : 0f));
                    idx[k++] = m.Vert(p, nf);
                }
            m.Tri(slot, idx[0], idx[1], idx[2]); m.Tri(slot, idx[0], idx[2], idx[3]);
        }
        if (b > 0.001f)
        {
            // edges between two open faces
            for (int f = 0; f < 6; f++)
                for (int g = f + 1; g < 6; g++)
                {
                    if (Axis(f) == Axis(g) || !Exp(f) || !Exp(g)) continue;
                    int a3 = 3 - Axis(f) - Axis(g);
                    int dp = a3 * 2, dn = a3 * 2 + 1;
                    float ep = h - (Exp(dp) ? b : 0f), en = h - (Exp(dn) ? b : 0f);
                    Vector3 C = centre + (D(f) + D(g)) * (h - b);
                    int prevP = -1, prevN = -1;
                    for (int s = 0; s <= segs; s++)
                    {
                        float th = 0.5f * Mathf.PI * s / segs;
                        Vector3 dir = D(f) * Mathf.Cos(th) + D(g) * Mathf.Sin(th);
                        Vector3 nrm = segs == 1 ? Xf.Norm(D(f) + D(g)) : dir;
                        int ip = m.Vert(C + dir * b + D(dp) * ep, nrm);
                        int iN = m.Vert(C + dir * b + D(dn) * en, nrm);
                        if (s > 0) { m.Tri(slot, prevP, ip, iN); m.Tri(slot, prevP, iN, prevN); }
                        prevP = ip; prevN = iN;
                    }
                }
            // corners where three open faces meet
            for (int sx = 0; sx < 2; sx++)
                for (int sy = 0; sy < 2; sy++)
                    for (int sz = 0; sz < 2; sz++)
                    {
                        int fx = Stbd + sx, fy = Up + sy, fz = Bow + sz;
                        if (!Exp(fx) || !Exp(fy) || !Exp(fz)) continue;
                        Vector3 C3 = centre + (D(fx) + D(fy) + D(fz)) * (h - b);
                        if (segs == 1)
                        {
                            Vector3 nn = Xf.Norm(D(fx) + D(fy) + D(fz));
                            int i0 = m.Vert(C3 + D(fx) * b, nn), i1 = m.Vert(C3 + D(fy) * b, nn), i2 = m.Vert(C3 + D(fz) * b, nn);
                            m.Tri(slot, i0, i1, i2);
                            continue;
                        }
                        int apex = m.Vert(C3 + Xf.Norm(D(fx) + D(fy) + D(fz)) * b, Xf.Norm(D(fx) + D(fy) + D(fz)));
                        int[] ring = { fy, fx, fz, fy };
                        int first = -1, prev = -1;
                        for (int e = 0; e < 3; e++)
                            for (int s = 0; s < segs; s++)
                            {
                                float th = 0.5f * Mathf.PI * s / segs;
                                Vector3 dir = D(ring[e]) * Mathf.Cos(th) + D(ring[e + 1]) * Mathf.Sin(th);
                                int iv = m.Vert(C3 + dir * b, dir);
                                if (prev >= 0) m.Tri(slot, apex, prev, iv); else first = iv;
                                prev = iv;
                            }
                        m.Tri(slot, apex, prev, first);
                    }
        }
        if (lod > 0) return;
        // ---- surface detail ----
        var rng = new GenRng(ShipGenHash.Hash3(0x51ECu + (uint)c.z * 7919u, c.x, c.y));
        for (int f = 0; f < 6; f++)
        {
            if (!Exp(f)) continue;
            Vector3 nf = D(f);
            int a1 = (Axis(f) + 1) % 3, a2 = (Axis(f) + 2) % 3;
            Vector3 u = D(a1 * 2), v = D(a2 * 2);
            Vector3 fc = centre + nf * h;
            if (hullBlock)
            {
                float lift = pf.plate * (c.arch == PieceArch.Bulkhead ? 1.6f : 1f);
                if (c.arch == PieceArch.Plate && lift > 0f) RaisedPanel(m, fc, nf, u, v, 0.5f - b - 0.06f, lift, HULL, Mark(c.pal));
                else if (c.arch == PieceArch.Bulkhead) RaisedPanel(m, fc, nf, u, v, 0.5f - b - 0.05f, Mathf.Max(0.03f, lift), HULL, DARK);
                if (f == Up)
                {
                    if (pf.greeble && c.arch == PieceArch.Frame && rng.F() < 0.4f)
                        GenPrim.Box(m, new Xf(fc + new Vector3(rng.Range(-0.2f, 0.2f), 0.04f, rng.Range(-0.2f, 0.2f))), rng.Range(0.12f, 0.26f), 0.08f, rng.Range(0.1f, 0.22f), DARK);
                    if (pf.ribs)
                        for (int r = 0; r < 2; r++)
                            GenPrim.Cyl(m, new Xf(fc + new Vector3(-0.45f, 0f, r == 0 ? -0.22f : 0.22f), new Vector3(0f, 90f, 0f)), 0.045f, 0.045f, 0.9f, 5, ACC, false, false);
                    if (pf.crystals && rng.F() < 0.22f)
                        GenPrim.Prism(m, new Xf(fc + new Vector3(rng.Range(-0.2f, 0.2f), 0f, rng.Range(-0.2f, 0.2f))), 0.08f, 0.3f, 5, ACC);
                }
                if (pf.spikes && Axis(f) != 0 && Has(c.open, f) && rng.F() < 0.3f)
                {
                    Vector3 dir = nf;
                    float yaw = Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg;
                    GenPrim.Prism(m, new Xf(fc, new Vector3(90f, yaw, 0f)), 0.07f, 0.28f, 4, DARK);
                }
            }
            else if (Axis(f) != 0)
            {
                // machinery: a band of its system colour, or Pyrothian vents, on open sides
                if (pf.vents)
                {
                    FlatQuad(m, fc + nf * 0.006f + Vector3.up * 0.12f, nf, u, v, 0.34f, 0.025f, Glow(c.pal));
                    FlatQuad(m, fc + nf * 0.006f - Vector3.up * 0.05f, nf, u, v, 0.34f, 0.025f, Glow(c.pal));
                }
                else FlatQuad(m, fc + nf * 0.006f, nf, u, v, 0.5f - b, 0.07f, Mark(c.pal));
            }
        }
    }

    /// A flat rectangle on a face: centre fc, normal nf; spans `halfAcross` along the face's horizontal axis
    /// and `halfUp` along its vertical (for a top / bottom face: along u and v).
    static void FlatQuad(GenMesh m, Vector3 fc, Vector3 nf, Vector3 u, Vector3 v, float halfAcross, float halfUp, int paint)
    {
        int slot = m.Use(paint);
        Vector3 across = Mathf.Abs(u.y) > 0.5f ? v : u, up = Mathf.Abs(u.y) > 0.5f ? u : v;
        if (Mathf.Abs(nf.y) > 0.5f) { across = u; up = v; }
        int i0 = m.Vert(fc - across * halfAcross - up * halfUp, nf), i1 = m.Vert(fc + across * halfAcross - up * halfUp, nf);
        int i2 = m.Vert(fc + across * halfAcross + up * halfUp, nf), i3 = m.Vert(fc - across * halfAcross + up * halfUp, nf);
        m.Tri(slot, i0, i1, i2); m.Tri(slot, i0, i2, i3);
    }

    /// A raised square panel on a face: top in `top`, the four sloped sides in `side`.
    static void RaisedPanel(GenMesh m, Vector3 fc, Vector3 nf, Vector3 u, Vector3 v, float half, float lift, int top, int side)
    {
        if (half < 0.05f) return;
        float inner = half - lift * 0.8f;
        Vector3 t = fc + nf * lift;
        Vector3[] lo = { fc - u * half - v * half, fc + u * half - v * half, fc + u * half + v * half, fc - u * half + v * half };
        Vector3[] hi = { t - u * inner - v * inner, t + u * inner - v * inner, t + u * inner + v * inner, t - u * inner + v * inner };
        int slot = m.Use(top);
        int a = m.Vert(hi[0], nf), bb = m.Vert(hi[1], nf), c = m.Vert(hi[2], nf), d = m.Vert(hi[3], nf);
        m.Tri(slot, a, bb, c); m.Tri(slot, a, c, d);
        slot = m.Use(side);
        for (int e = 0; e < 4; e++)
        {
            int e2 = (e + 1) % 4;
            Vector3 mid = (lo[e] + lo[e2]) * 0.5f - fc;
            Vector3 nn = Xf.Norm(nf * 0.6f + Xf.Norm(mid));
            int p0 = m.Vert(lo[e], nn), p1 = m.Vert(lo[e2], nn), p2 = m.Vert(hi[e2], nn), p3 = m.Vert(hi[e], nn);
            m.Tri(slot, p0, p1, p2); m.Tri(slot, p0, p2, p3);
        }
    }

    // ============================================================================================
    // SHAPED PLATES: the cube cut by planes (ShipShapes catalogue), oriented by rot
    // 2026-12-14 hull shapes: the planes now come from Data/ShipShapes.cs (one source for the mesh, the designer
    // icons, auto-orient and the stats), a shape may be several convex parts (valleys; their INNER split faces are
    // never drawn), a face that lies on the cell's cube face is hidden when the neighbour there covers it (the
    // `solid` bits, now coverage: a slope's back against a cube, two flush slopes side by side), curved planes get
    // smooth radial normals, and the race's form language reaches the shapes (see Shaped).
    // ============================================================================================
    static readonly Vector3[] CubeN = { Vector3.up, Vector3.down, Vector3.forward, Vector3.back, Vector3.right, Vector3.left };

    /// The unit cube (±0.5) clipped by `planes` (keep n·p ≤ d): convex faces with their normals and their source
    /// (0..5 = a cube face in CubeN order, 6 + i = planes[i]). A plane that cuts nothing adds no face.
    static void ClipCube(ShapePlane[] planes, List<List<Vector3>> faces, List<Vector3> normals, List<int> src)
    {
        for (int f = 0; f < 6; f++)
        {
            Vector3 n = CubeN[f];
            Vector3 u = Mathf.Abs(n.y) > 0.5f ? Vector3.right : Vector3.up;
            Vector3 v = Vector3.Cross(n, u);
            Vector3 c = n * 0.5f;
            faces.Add(new List<Vector3> { c - u * 0.5f - v * 0.5f, c + u * 0.5f - v * 0.5f, c + u * 0.5f + v * 0.5f, c - u * 0.5f + v * 0.5f });
            normals.Add(n);
            src.Add(f);
        }
        for (int pi = 0; pi < planes.Length; pi++)
        {
            Vector3 pn = planes[pi].n;
            float pd = planes[pi].d;
            var cap = new List<Vector3>();
            bool cut = false;
            for (int i = faces.Count - 1; i >= 0; i--)
            {
                var poly = faces[i];
                var outP = new List<Vector3>();
                for (int k = 0; k < poly.Count; k++)
                {
                    Vector3 a = poly[k], b = poly[(k + 1) % poly.Count];
                    float da = Vector3.Dot(pn, a) - pd, db = Vector3.Dot(pn, b) - pd;
                    if (da > 1e-5f) cut = true;
                    if (da <= 1e-5f) outP.Add(a);
                    if ((da < -1e-5f && db > 1e-5f) || (da > 1e-5f && db < -1e-5f))
                    {
                        Vector3 x = a + (b - a) * (da / (da - db));
                        outP.Add(x); cap.Add(x);
                    }
                    else if (Mathf.Abs(da) <= 1e-5f) cap.Add(a);
                }
                if (outP.Count < 3) { faces.RemoveAt(i); normals.RemoveAt(i); src.RemoveAt(i); }
                else faces[i] = outP;
            }
            if (!cut) continue;   // the plane only touches the solid (a cylinder side on a cube face): no cap
            // the cap: the cut's points sorted round their centre
            var uniq = new List<Vector3>();
            foreach (var p in cap) { bool dup = false; foreach (var q in uniq) if ((q - p).sqrMagnitude < 1e-8f) { dup = true; break; } if (!dup) uniq.Add(p); }
            if (uniq.Count < 3) continue;
            Vector3 cen = Vector3.zero;
            foreach (var p in uniq) cen += p;
            cen /= uniq.Count;
            Vector3 bu = Mathf.Abs(pn.y) < 0.9f ? Vector3.Cross(pn, Vector3.up).normalized : Vector3.Cross(pn, Vector3.right).normalized;
            Vector3 bv = Vector3.Cross(pn, bu);
            uniq.Sort((p, q) => Mathf.Atan2(Vector3.Dot(p - cen, bv), Vector3.Dot(p - cen, bu)).CompareTo(Mathf.Atan2(Vector3.Dot(q - cen, bv), Vector3.Dot(q - cen, bu))));
            faces.Add(uniq); normals.Add(pn); src.Add(6 + pi);
        }
    }

    /// The lattice direction (Up..Port) a model-space unit vector points along, or -1.
    static int DirOfModel(Vector3 v)
    {
        for (int d = 0; d < 6; d++) if (Vector3.Dot(D(d), v) > 0.9f) return d;
        return -1;
    }

    static void Shaped(GenMesh m, PieceCell c, Vector3 centre, PieceProfile pf, int lod)
    {
        var info = ShipShapes.Info(c.shape);
        if (info == null) { Body(m, c, centre, pf, lod); return; }
        if (info.truss) { Truss(m, c, centre, pf, lod); return; }
        Rot3 R = RotOf(c.rot);
        bool smooth = !pf.facet;                                    // Cryithn keeps every curve faceted (crystal)
        float soften = pf.bevelSegs >= 3 ? 0.30f : pf.bevelSegs == 2 ? 0.15f : 0f;   // Aquarii / Sylvan: softer cut faces
        bool hullBlock = ShipPieces.IsHullBlock(c.arch);
        var rng = lod == 0 ? new GenRng(ShipGenHash.Hash3(0x5A9Eu + (uint)c.z * 7919u + c.shape, c.x, c.y)) : null;
        int slot = m.Use(HULL);
        var faces = new List<List<Vector3>>();
        var normals = new List<Vector3>();
        var src = new List<int>();
        var decor = new List<List<Vector3>>();
        var decorN = new List<Vector3>();
        foreach (var part in info.parts)
        {
            faces.Clear(); normals.Clear(); src.Clear();
            ClipCube(part, faces, normals, src);
            for (int f = 0; f < faces.Count; f++)
            {
                var poly = faces[f];
                ShapePlane pl = default;
                bool fromPlane = src[f] >= 6;
                if (fromPlane)
                {
                    pl = part[src[f] - 6];
                    if (pl.inner) continue;   // the split between two convex parts: inside the solid
                }
                Vector3 n = R.Mul(normals[f]);
                if (!fromPlane)
                {
                    // On the cell's own cube face: hidden when the neighbour there covers it.
                    int dir = DirOfModel(n);
                    if (dir >= 0 && Has(c.solid, dir)) continue;
                }
                bool curved = fromPlane && pl.smooth && smooth;
                var idx = new int[poly.Count];
                for (int k = 0; k < poly.Count; k++)
                {
                    Vector3 nl = normals[f];
                    if (curved) nl = ShipShapes.SmoothNormal(pl, poly[k]);
                    else if (fromPlane && soften > 0f) nl = Xf.Norm(normals[f] + soften * Xf.Norm(poly[k]));
                    idx[k] = m.Vert(centre + R.Mul(poly[k]), R.Mul(nl));
                }
                for (int k = 2; k < poly.Count; k++) m.Tri(slot, idx[0], idx[k - 1], idx[k]);
                if (fromPlane && !pl.smooth && lod == 0 && PolyArea(poly) > 0.12f)
                {
                    var w = new List<Vector3>(poly.Count);
                    foreach (var p in poly) w.Add(centre + R.Mul(p));
                    decor.Add(w); decorN.Add(n);
                }
            }
        }
        if (lod > 0 || !hullBlock) return;
        // ---- the race's form language on the cut (sloped) faces, as Body does on a cube's open faces ----
        for (int i = 0; i < decor.Count; i++)
        {
            var poly = decor[i];
            Vector3 n = decorN[i];
            Vector3 cen = Vector3.zero;
            foreach (var p in poly) cen += p;
            cen /= poly.Count;
            if (c.arch == PieceArch.Plate && pf.plate > 0f) RaisedPoly(m, poly, cen, n, pf.plate, HULL, Mark(c.pal));   // Terran / Pyrothian plating
            else if (c.arch == PieceArch.Bulkhead) RaisedPoly(m, poly, cen, n, Mathf.Max(0.03f, pf.plate * 1.6f), HULL, DARK);
            if (pf.vents && c.arch == PieceArch.Plate)
            {
                // a glowing slit across the slab (Pyrothian)
                var slit = new List<Vector3>(poly.Count);
                foreach (var p in poly) slit.Add(cen + (p - cen) * 0.28f + n * (pf.plate + 0.006f));
                FlatPoly(m, slit, n, Glow(c.pal));
            }
            if (pf.crystals && rng.F() < 0.3f) GenPrim.Prism(m, new Xf(cen + (poly[0] - cen) * rng.Range(0f, 0.4f), Along(n)), 0.07f, 0.26f, 5, ACC);
            if (pf.spikes && rng.F() < 0.3f) GenPrim.Prism(m, new Xf(cen, Along(n)), 0.06f, 0.24f, 4, DARK);
            if (pf.ribs)
            {
                // two living ribs across the face, along its longest edge
                Vector3 e = Vector3.zero;
                for (int k = 0; k < poly.Count; k++) { Vector3 d = poly[(k + 1) % poly.Count] - poly[k]; if (d.sqrMagnitude > e.sqrMagnitude) e = d; }
                Vector3 across = Xf.Norm(Vector3.Cross(n, e));
                for (int r = -1; r <= 1; r += 2)
                {
                    Vector3 o = cen + across * (0.18f * r) + n * 0.03f;
                    Rod(m, o - e * 0.42f, o + e * 0.42f, 0.04f, 0.04f, 5, ACC);
                }
            }
        }
    }

    /// Euler angles (GenPrim / Xf convention) that turn +Y onto `n`.
    static Vector3 Along(Vector3 n)
    {
        float pitch = Mathf.Acos(Mathf.Clamp(n.y, -1f, 1f)) * Mathf.Rad2Deg;
        float yaw = Mathf.Atan2(n.x, n.z) * Mathf.Rad2Deg;
        return new Vector3(pitch, yaw, 0f);
    }

    static float PolyArea(List<Vector3> poly)
    {
        Vector3 s = Vector3.zero;
        for (int k = 2; k < poly.Count; k++) s += Vector3.Cross(poly[k - 1] - poly[0], poly[k] - poly[0]);
        return s.magnitude * 0.5f;
    }

    static void FlatPoly(GenMesh m, List<Vector3> poly, Vector3 n, int paint)
    {
        int slot = m.Use(paint);
        int first = m.Vert(poly[0], n), prev = m.Vert(poly[1], n);
        for (int k = 2; k < poly.Count; k++) { int iv = m.Vert(poly[k], n); m.Tri(slot, first, prev, iv); prev = iv; }
    }

    /// A raised plate on a polygon face (the shaped-plate RaisedPanel): its top inset toward the centre and lifted
    /// along n, sloped sides.
    static void RaisedPoly(GenMesh m, List<Vector3> poly, Vector3 cen, Vector3 n, float lift, int top, int side)
    {
        int cnt = poly.Count;
        var lo = new Vector3[cnt];
        var hi = new Vector3[cnt];
        for (int k = 0; k < cnt; k++)
        {
            lo[k] = cen + (poly[k] - cen) * 0.88f + n * 0.002f;
            hi[k] = cen + (poly[k] - cen) * 0.76f + n * lift;
        }
        int slot = m.Use(top);
        int first = m.Vert(hi[0], n), prev = m.Vert(hi[1], n);
        for (int k = 2; k < cnt; k++) { int iv = m.Vert(hi[k], n); m.Tri(slot, first, prev, iv); prev = iv; }
        slot = m.Use(side);
        for (int e = 0; e < cnt; e++)
        {
            int e2 = (e + 1) % cnt;
            Vector3 mid = (lo[e] + lo[e2]) * 0.5f - cen;
            Vector3 nn = Xf.Norm(n * 0.6f + Xf.Norm(mid - n * Vector3.Dot(mid, n)));
            int p0 = m.Vert(lo[e], nn), p1 = m.Vert(lo[e2], nn), p2 = m.Vert(hi[e2], nn), p3 = m.Vert(hi[e], nn);
            m.Tri(slot, p0, p1, p2); m.Tri(slot, p0, p2, p3);
        }
    }

    /// The open-frame TRUSS (ShipShapes.Truss): a bar along each of the cube's 12 edges, and (lod 0) a cross-brace
    /// on each side open to space. Fully symmetric, so rot does not matter.
    static void Truss(GenMesh m, PieceCell c, Vector3 centre, PieceProfile pf, int lod)
    {
        float t = 0.11f * pf.bulk, o = 0.5f - t * 0.5f;
        for (int axis = 0; axis < 3; axis++)
            for (int s1 = -1; s1 <= 1; s1 += 2)
                for (int s2 = -1; s2 <= 1; s2 += 2)
                {
                    Vector3 p = axis == 0 ? new Vector3(0f, s1 * o, s2 * o) : axis == 1 ? new Vector3(s1 * o, 0f, s2 * o) : new Vector3(s1 * o, s2 * o, 0f);
                    Bx(m, centre + p, axis == 0 ? 1f : t, axis == 1 ? 1f : t, axis == 2 ? 1f : t, HULL);
                }
        if (lod > 0) return;
        for (int d = 0; d < 6; d++)
        {
            if (!Has(c.open, d)) continue;
            Vector3 n = D(d);
            Vector3 u = Mathf.Abs(n.y) > 0.5f ? Vector3.right : Vector3.up;
            Vector3 v = Vector3.Cross(n, u);
            Vector3 fc = centre + n * o;
            Rod(m, fc - (u + v) * o, fc + (u + v) * o, t * 0.32f, t * 0.32f, Mathf.Max(4, Seg(pf, 1)), pf.ribs ? ACC : DARK);
        }
    }

    // ============================================================================================
    // FITTINGS (cached per arch, race, lod, primary, palette)
    // ============================================================================================
    sealed class Fit
    {
        public GenMesh mesh;
        public Vector3 muzzle, muzzleDir;   // guns (local)
        public bool gun, nozzle, reactor, shield, door;
        public float nozzleR, glow;
    }

    static readonly Dictionary<long, Fit> cache = new Dictionary<long, Fit>();
    static readonly object cacheGate = new object();

    static Fit Fitting(PieceArch a, int race, PieceProfile pf, int lod, bool primary, int pal)
    {
        long key = ((((long)a * 8 + race) * 4 + lod) * 2 + (primary ? 1 : 0)) * 512 + (pal & 511);
        lock (cacheGate) { if (cache.TryGetValue(key, out var hit)) return hit; }
        var f = new Fit { mesh = new GenMesh() };
        Build(f, a, pf, lod, primary, pal);
        Deform(f.mesh, pf, FrameKind(a));
        if (pf.facet) f.mesh = Facet(f.mesh);
        lock (cacheGate) { if (cache.Count > 4096) cache.Clear(); cache[key] = f; }
        return f;
    }

    /// Clear the fitting cache (rarely needed: the kit is pure and keyed on everything that changes a fitting).
    public static void ClearCache() { lock (cacheGate) cache.Clear(); }

    /// The race's taper and bend on a cached fitting (local frame: +Z toward the muzzle / tip).
    static void Deform(GenMesh m, PieceProfile pf, Frame fr)
    {
        if (pf.taper <= 0f && pf.bend <= 0f) return;
        if (fr == Frame.Exhaust || fr == Frame.Door) return;
        for (int i = 0; i < m.v.Count; i++)
        {
            Vector3 p = m.v[i];
            if (p.z > 0f && pf.taper > 0f) p.x *= 1f - pf.taper * Mathf.Min(1f, p.z);
            if (pf.bend > 0f && p.z > 0f) p.y += pf.bend * p.z * p.z * 0.35f;   // grows upward toward the tip
            m.v[i] = p;
        }
    }

    /// Flat-shaded copy (every triangle its own vertices, its face normal): the crystal look.
    static GenMesh Facet(GenMesh s)
    {
        var o = new GenMesh();
        for (int k = 0; k < GenMesh.Slots; k++)
        {
            var t = s.tris[k];
            for (int q = 0; q + 2 < t.Count; q += 3)
            {
                Vector3 a = s.v[t[q]], b = s.v[t[q + 1]], c = s.v[t[q + 2]];
                Vector3 n = Xf.Norm(Vector3.Cross(b - a, c - a));
                int b0 = o.v.Count;
                for (int j = 0; j < 3; j++)
                {
                    int src = t[q + j];
                    o.v.Add(s.v[src]); o.n.Add(n); o.uv.Add(s.uv[src]); o.uvKind.Add(s.uvKind[src]);
                }
                o.tris[k].Add(b0); o.tris[k].Add(b0 + 1); o.tris[k].Add(b0 + 2);
            }
        }
        return o;
    }

    // ---- primitive helpers (local frame) ----
    static int Seg(PieceProfile pf, int lod) => Mathf.Max(4, pf.segs >> lod);

    static void Bx(GenMesh m, Vector3 c, float sx, float sy, float sz, int paint) => GenPrim.Box(m, new Xf(c), sx, sy, sz, paint, true);

    /// 2026-12-14 rotate any part: an arrow from a to b (shaft and cone, HULL slot) — the designer's orientation
    /// gizmo on the placement preview.
    public static void Arrow(GenMesh m, Vector3 a, Vector3 b, float r)
    {
        Vector3 s = a + (b - a) * 0.7f;
        Rod(m, a, s, r, r, 6, HULL);
        Rod(m, s, b, r * 2.6f, 0.002f, 8, HULL);
    }

    /// A capped cylinder from a to b.
    static void Rod(GenMesh m, Vector3 a, Vector3 b, float r0, float r1, int seg, int paint)
    {
        Vector3 d = b - a;
        float ln = d.magnitude;
        if (ln < 1e-4f) return;
        float yaw = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
        float pitch = -Mathf.Asin(Mathf.Clamp(d.y / ln, -1f, 1f)) * Mathf.Rad2Deg;
        GenPrim.Cyl(m, new Xf(a, new Vector3(pitch, yaw, 0f)), r0, r1, ln, seg, paint);
    }

    static void Ball(GenMesh m, PieceProfile pf, int lod, Vector3 c, float r, int paint, bool hemi = false)
    {
        if (pf.crystals) GenPrim.Prism(m, new Xf(c - Vector3.up * (hemi ? 0f : r * 0.4f)), r, r * (hemi ? 1.3f : 1.8f), 5, paint);
        else GenPrim.Sphere(m, new Xf(c), r, Seg(pf, lod), Mathf.Max(4, Seg(pf, lod) / 2 * 2), paint, hemi);
    }

    /// A ring (torus) round axis `axis` (local), centre c.
    static void Ring(GenMesh m, PieceProfile pf, int lod, Vector3 c, Vector3 axis, float R, float r, int paint)
    {
        float yaw = Mathf.Atan2(axis.x, axis.z) * Mathf.Rad2Deg;
        float pitch = Mathf.Abs(axis.y) > 0.99f ? 0f : 90f - Mathf.Asin(Mathf.Clamp(axis.y, -1f, 1f)) * Mathf.Rad2Deg;
        GenPrim.Torus(m, new Xf(c, new Vector3(pitch, yaw, 0f)), R, r, Mathf.Max(6, Seg(pf, lod) + 2), 4, paint);
    }

    /// A shallow dish (open cone) facing along `dir`.
    static void Dish(GenMesh m, PieceProfile pf, int lod, Vector3 c, Vector3 dir, float r, float depth, int paint)
    {
        Rod(m, c, c + dir.normalized * depth, r * 0.18f, r, Seg(pf, lod) + 2, paint);
    }

    /// The turret ring every mounted fitting stands on.
    static void Base(GenMesh m, PieceProfile pf, int lod, float r, float hgt)
        => GenPrim.Cyl(m, new Xf(Vector3.zero, new Vector3(-90f, 0f, 0f)), r * pf.bulk, r * 0.92f * pf.bulk, hgt, Seg(pf, lod), DARK, false, true);

    static void Build(Fit f, PieceArch a, PieceProfile pf, int lod, bool primary, int pal)
    {
        var m = f.mesh;
        int s = Seg(pf, lod);
        float k = pf.bulk;
        int mark = Mark(pal), glow = Glow(pal);
        switch (a)
        {
            // ---------------- kinetic guns ----------------
            case PieceArch.Autocannon:
            case PieceArch.Gauss:
            case PieceArch.Coilgun:
            {
                Base(m, pf, lod, 0.27f, 0.07f);
                Bx(m, new Vector3(0f, 0.16f, 0f), 0.40f * k, 0.18f, 0.38f, HULL);
                Bx(m, new Vector3(0f, 0.16f, 0.2f), 0.24f * k, 0.12f, 0.05f, mark);
                int n = a == PieceArch.Gauss ? 3 : 2;
                for (int i = 0; i < n; i++)
                {
                    float x = n == 3 ? (i - 1) * 0.1f : (i == 0 ? -0.075f : 0.075f);
                    Rod(m, new Vector3(x, 0.17f, 0.2f), new Vector3(x, 0.17f, 0.72f), 0.034f, 0.03f, Mathf.Max(4, s - 2), DARK);
                    if (lod == 0 && a != PieceArch.Autocannon)
                        for (int r = 0; r < (a == PieceArch.Coilgun ? 3 : 2); r++)
                            Rod(m, new Vector3(x, 0.17f, 0.32f + r * 0.12f), new Vector3(x, 0.17f, 0.36f + r * 0.12f), 0.055f, 0.055f, Mathf.Max(4, s - 2), glow);
                }
                f.gun = true; f.muzzle = new Vector3(0f, 0.17f, 0.74f); f.muzzleDir = Vector3.forward;
                return;
            }
            case PieceArch.Railgun:
                Base(m, pf, lod, 0.28f, 0.07f);
                Bx(m, new Vector3(0f, 0.13f, -0.02f), 0.36f * k, 0.13f, 0.42f, HULL);
                Bx(m, new Vector3(-0.075f, 0.17f, 0.4f), 0.05f, 0.07f, 0.8f, DARK);
                Bx(m, new Vector3(0.075f, 0.17f, 0.4f), 0.05f, 0.07f, 0.8f, DARK);
                Bx(m, new Vector3(0f, 0.16f, 0.4f), 0.03f, 0.025f, 0.76f, glow);
                f.gun = true; f.muzzle = new Vector3(0f, 0.17f, 0.82f); f.muzzleDir = Vector3.forward;
                return;
            case PieceArch.Bombard:
                Base(m, pf, lod, 0.32f, 0.1f);
                Bx(m, new Vector3(0f, 0.17f, -0.05f), 0.44f * k, 0.16f, 0.36f, HULL);
                Rod(m, new Vector3(0f, 0.2f, 0.05f), new Vector3(0f, 0.42f, 0.38f), 0.12f * k, 0.13f * k, s, DARK);
                Ring(m, pf, lod, new Vector3(0f, 0.42f, 0.38f), new Vector3(0f, 0.55f, 0.83f), 0.13f * k, 0.03f, mark);
                f.gun = true; f.muzzle = new Vector3(0f, 0.43f, 0.4f); f.muzzleDir = new Vector3(0f, 0.55f, 0.83f);
                return;
            // ---------------- beam weapons ----------------
            case PieceArch.Laser:
            case PieceArch.Ion:
            case PieceArch.Xeno:
            {
                Base(m, pf, lod, 0.25f, 0.07f);
                Ball(m, pf, lod, new Vector3(0f, 0.07f, 0f), 0.2f * k, HULL, true);
                float y = 0.17f;
                Rod(m, new Vector3(0f, y, 0.1f), new Vector3(0f, y, 0.42f), 0.065f * k, 0.06f * k, s, a == PieceArch.Xeno ? mark : DARK);
                GenPrim.Disc(m, new Xf(new Vector3(0f, y, 0.42f)), 0.055f * k, 0.002f, s, glow, 1f);
                Ring(m, pf, lod, new Vector3(0f, y, 0.4f), Vector3.forward, 0.075f * k, 0.018f, mark);
                if (a == PieceArch.Ion && lod == 0)
                {
                    Ring(m, pf, lod, new Vector3(0f, y, 0.22f), Vector3.forward, 0.1f, 0.022f, glow);
                    Ring(m, pf, lod, new Vector3(0f, y, 0.3f), Vector3.forward, 0.1f, 0.022f, glow);
                    Bx(m, new Vector3(0f, 0.2f, -0.17f), 0.22f, 0.12f, 0.14f, mark);
                }
                if (a == PieceArch.Xeno && lod == 0)
                    for (int i = 0; i < 3; i++)
                    {
                        float ang = i * 120f * Mathf.Deg2Rad;
                        Rod(m, new Vector3(0f, y, 0.36f), new Vector3(Mathf.Cos(ang) * 0.12f, y + Mathf.Sin(ang) * 0.12f, 0.56f), 0.02f, 0.012f, 4, glow);
                    }
                f.gun = true; f.muzzle = new Vector3(0f, y, 0.44f); f.muzzleDir = Vector3.forward;
                return;
            }
            case PieceArch.Plasma:
                Base(m, pf, lod, 0.29f, 0.08f);
                Bx(m, new Vector3(0f, 0.15f, -0.05f), 0.38f * k, 0.18f, 0.32f, HULL);
                Rod(m, new Vector3(0f, 0.2f, 0.08f), new Vector3(0f, 0.2f, 0.56f), 0.1f * k, 0.085f * k, s, DARK);
                for (int r = 0; r < (lod == 0 ? 3 : 1); r++) Ring(m, pf, lod, new Vector3(0f, 0.2f, 0.22f + r * 0.13f), Vector3.forward, 0.11f * k, 0.025f, glow);
                GenPrim.Disc(m, new Xf(new Vector3(0f, 0.2f, 0.56f)), 0.07f, 0.002f, s, glow, 1f);
                f.gun = true; f.muzzle = new Vector3(0f, 0.2f, 0.58f); f.muzzleDir = Vector3.forward;
                return;
            case PieceArch.Resonance:
            case PieceArch.IceLaser:
                Base(m, pf, lod, 0.25f, 0.07f);
                Bx(m, new Vector3(0f, 0.12f, -0.04f), 0.3f, 0.1f, 0.3f, HULL);
                if (a == PieceArch.Resonance)
                {
                    GenPrim.Prism(m, new Xf(new Vector3(-0.08f, 0.18f, 0.05f), new Vector3(90f, 0f, 0f)), 0.05f, 0.45f, 4, mark);
                    GenPrim.Prism(m, new Xf(new Vector3(0.08f, 0.18f, 0.05f), new Vector3(90f, 0f, 0f)), 0.05f, 0.45f, 4, mark);
                    Ball(m, pf, lod, new Vector3(0f, 0.18f, 0.32f), 0.05f, glow);
                }
                else GenPrim.Prism(m, new Xf(new Vector3(0f, 0.18f, 0.08f), new Vector3(90f, 0f, 0f)), 0.08f, 0.5f, 6, glow);
                f.gun = true; f.muzzle = new Vector3(0f, 0.18f, 0.5f); f.muzzleDir = Vector3.forward;
                return;
            // ---------------- launchers ----------------
            case PieceArch.Missile:
            case PieceArch.Swarm:
            {
                Bx(m, new Vector3(0f, 0.12f, 0f), 0.54f * k, 0.24f, 0.54f, HULL);
                Bx(m, new Vector3(0f, 0.245f, 0f), 0.5f * k, 0.01f, 0.5f, mark);
                if (lod == 0)
                {
                    int n = a == PieceArch.Swarm ? 4 : 2, rows = a == PieceArch.Swarm ? 4 : 3;
                    float r = a == PieceArch.Swarm ? 0.035f : 0.065f;
                    for (int i = 0; i < n; i++)
                        for (int j = 0; j < rows; j++)
                            GenPrim.Disc(m, new Xf(new Vector3((i - (n - 1) * 0.5f) * 0.42f / n * 1.6f, 0.252f, (j - (rows - 1) * 0.5f) * 0.42f / rows * 1.6f), new Vector3(-90f, 0f, 0f)),
                                r, 0f, 6, DARK, 1f);
                }
                f.gun = true; f.muzzle = new Vector3(0f, 0.26f, 0.1f); f.muzzleDir = new Vector3(0f, 0.6f, 0.8f);
                return;
            }
            case PieceArch.SeedPod:
                Rod(m, Vector3.zero, new Vector3(0f, 0.18f, 0f), 0.06f, 0.05f, s, ACC);
                for (int i = 0; i < 3; i++)
                {
                    float ang = i * 120f * Mathf.Deg2Rad;
                    Vector3 c = new Vector3(Mathf.Cos(ang) * 0.14f, 0.24f, Mathf.Sin(ang) * 0.14f);
                    GenPrim.Sphere(m, new Xf(c, Vector3.zero, new Vector3(1f, 1f, 1.5f)), 0.09f, s, Mathf.Max(4, s / 2 * 2), mark);
                }
                Ball(m, pf, lod, new Vector3(0f, 0.3f, 0f), 0.05f, glow);
                f.gun = true; f.muzzle = new Vector3(0f, 0.3f, 0.1f); f.muzzleDir = new Vector3(0f, 0.6f, 0.8f);
                return;
            case PieceArch.Torpedo:
            case PieceArch.AmTorpedo:
                Bx(m, new Vector3(0f, 0.06f, -0.05f), 0.38f * k, 0.12f, 0.6f, HULL);
                Rod(m, new Vector3(0f, 0.2f, -0.4f), new Vector3(0f, 0.2f, 0.48f), 0.15f * k, 0.15f * k, s, HULL);
                GenPrim.Disc(m, new Xf(new Vector3(0f, 0.2f, 0.481f)), 0.115f * k, 0f, s, DARK, 1f);
                Ring(m, pf, lod, new Vector3(0f, 0.2f, 0.46f), Vector3.forward, 0.15f * k, 0.025f, a == PieceArch.AmTorpedo ? glow : mark);
                if (lod == 0) Ring(m, pf, lod, new Vector3(0f, 0.2f, -0.1f), Vector3.forward, 0.155f * k, 0.02f, mark);
                f.gun = true; f.muzzle = new Vector3(0f, 0.2f, 0.5f); f.muzzleDir = Vector3.forward;
                return;
            // ---------------- hangars (DOOR frame: face plane y = 0, +Y out, +Z along the door's height) ----------------
            case PieceArch.Hangar:
            case PieceArch.HeavyDeck:
            case PieceArch.Brood:
                if (a == PieceArch.Brood)
                {
                    GenPrim.Torus(m, new Xf(new Vector3(0f, 0.02f, 0f)), 0.3f, 0.07f, Mathf.Max(8, s + 4), 5, ACC);
                    GenPrim.Disc(m, new Xf(new Vector3(0f, 0.01f, 0f), new Vector3(-90f, 0f, 0f)), 0.28f, 0f, Mathf.Max(8, s + 4), DARK, 1f);
                }
                else
                {
                    float w = a == PieceArch.HeavyDeck ? 0.44f : 0.4f;
                    Bx(m, new Vector3(0f, 0.004f, 0f), w * 2f - 0.1f, 0.01f, 0.6f, DARK);                    // the dark mouth
                    Bx(m, new Vector3(-w, 0.04f, 0f), 0.08f, 0.08f, 0.8f, HULL);
                    Bx(m, new Vector3(w, 0.04f, 0f), 0.08f, 0.08f, 0.8f, HULL);
                    Bx(m, new Vector3(0f, 0.04f, 0.36f), w * 2f + 0.08f, 0.08f, 0.08f, mark);
                    Bx(m, new Vector3(0f, 0.03f, -0.36f), w * 2f + 0.08f, 0.06f, 0.06f, HULL);
                    Bx(m, new Vector3(0f, 0.012f, -0.28f), w * 1.6f, 0.012f, 0.03f, glow);               // deck lights
                }
                f.door = true;
                return;
            // ---------------- spinal (CENTRE frame) ----------------
            case PieceArch.SpinalRail:
            case PieceArch.SpinalLance:
            case PieceArch.Cracker:
            {
                float r = a == PieceArch.Cracker ? 0.3f : 0.22f;
                Rod(m, new Vector3(0f, 0.05f, 0f), new Vector3(0f, 0.05f, 0.95f), r * k, r * 0.9f * k, s, a == PieceArch.SpinalLance ? HULL : DARK);
                GenPrim.Disc(m, new Xf(new Vector3(0f, 0.05f, 0.951f)), r * 0.7f, 0f, s, a == PieceArch.SpinalLance ? glow : DARK, 1f);
                for (int i = 0; i < (lod == 0 ? 3 : 1); i++) Ring(m, pf, lod, new Vector3(0f, 0.05f, 0.45f + i * 0.2f), Vector3.forward, r * k + 0.02f, 0.035f, i == 2 ? glow : mark);
                if (a == PieceArch.Cracker && lod == 0)
                    for (int i = 0; i < 4; i++)
                    {
                        float ang = (45f + i * 90f) * Mathf.Deg2Rad;
                        Vector3 o = new Vector3(Mathf.Cos(ang), Mathf.Sin(ang), 0f) * (r + 0.05f);
                        Bx(m, new Vector3(o.x, 0.05f + o.y, 0.45f), 0.05f, 0.05f, 0.9f, mark);
                    }
                f.gun = true; f.muzzle = new Vector3(0f, 0.05f, 1f); f.muzzleDir = Vector3.forward;
                return;
            }
            // ---------------- point defence ----------------
            case PieceArch.PdTracking:
            case PieceArch.PdLaser:
            case PieceArch.Flak:
            case PieceArch.Pdc:
                Rod(m, Vector3.zero, new Vector3(0f, 0.1f, 0f), 0.07f, 0.06f, s, DARK);
                if (a == PieceArch.Flak)
                {
                    Bx(m, new Vector3(0f, 0.16f, 0f), 0.22f * k, 0.12f, 0.2f, HULL);
                    for (int i = 0; i < 4; i++)
                        Rod(m, new Vector3((i % 2 == 0 ? -0.05f : 0.05f), 0.14f + (i / 2) * 0.05f, 0.08f), new Vector3((i % 2 == 0 ? -0.05f : 0.05f), 0.14f + (i / 2) * 0.05f, 0.3f), 0.018f, 0.018f, 4, DARK);
                }
                else if (a == PieceArch.Pdc)
                {
                    Rod(m, new Vector3(0f, 0.16f, -0.1f), new Vector3(0f, 0.16f, 0.08f), 0.09f * k, 0.09f * k, s, HULL);
                    for (int i = 0; i < (lod == 0 ? 6 : 3); i++)
                    {
                        float ang = i * (360f / (lod == 0 ? 6 : 3)) * Mathf.Deg2Rad;
                        Vector3 o = new Vector3(Mathf.Cos(ang) * 0.04f, 0.16f + Mathf.Sin(ang) * 0.04f, 0.08f);
                        Rod(m, o, o + new Vector3(0f, 0f, 0.24f), 0.012f, 0.012f, 4, DARK);
                    }
                }
                else
                {
                    Ball(m, pf, lod, new Vector3(0f, 0.16f, 0f), 0.12f * k, HULL);
                    if (a == PieceArch.PdLaser) GenPrim.Disc(m, new Xf(new Vector3(0f, 0.17f, 0.121f)), 0.045f, 0f, s, glow, 1f);
                    else
                    {
                        Rod(m, new Vector3(-0.035f, 0.17f, 0.08f), new Vector3(-0.035f, 0.17f, 0.3f), 0.016f, 0.016f, 4, DARK);
                        Rod(m, new Vector3(0.035f, 0.17f, 0.08f), new Vector3(0.035f, 0.17f, 0.3f), 0.016f, 0.016f, 4, DARK);
                    }
                }
                Bx(m, new Vector3(0f, 0.04f, 0f), 0.18f, 0.02f, 0.18f, mark);
                f.gun = true; f.muzzle = new Vector3(0f, 0.17f, 0.3f); f.muzzleDir = Vector3.forward;
                return;
            // ---------------- drives (EXHAUST frame: face plane z = 0, +Z out) ----------------
            case PieceArch.EngineChem:
            case PieceArch.EngineNuclear:
            case PieceArch.EngineElectro:
            case PieceArch.EngineAntimatter:
            {
                float r1 = a == PieceArch.EngineElectro ? 0.24f : a == PieceArch.EngineAntimatter ? 0.38f : 0.34f;
                float ln = a == PieceArch.EngineAntimatter ? 0.5f : a == PieceArch.EngineElectro ? 0.26f : 0.32f;
                GenPrim.Cyl(m, new Xf(new Vector3(0f, 0f, -0.02f)), r1 * 0.9f, r1 * 0.75f, 0.08f, s, HULL);
                GenPrim.Bell(m, new Xf(new Vector3(0f, 0f, 0.04f)), r1 * 0.4f, r1, ln, s, DARK, DARK, glow);
                if (a == PieceArch.EngineNuclear && lod == 0)
                    for (int i = 0; i < 4; i++)
                    {
                        float ang = (45f + i * 90f) * Mathf.Deg2Rad;
                        Bx(m, new Vector3(Mathf.Cos(ang) * 0.36f, Mathf.Sin(ang) * 0.36f, 0.06f), 0.03f + Mathf.Abs(Mathf.Sin(ang)) * 0.12f, 0.03f + Mathf.Abs(Mathf.Cos(ang)) * 0.12f, 0.2f, mark);
                    }
                if (a == PieceArch.EngineAntimatter || a == PieceArch.EngineElectro) Ring(m, pf, lod, new Vector3(0f, 0f, 0.1f), Vector3.forward, r1 * 0.7f, 0.03f, a == PieceArch.EngineAntimatter ? mark : glow);
                f.nozzle = true; f.nozzleR = r1; f.glow = a == PieceArch.EngineAntimatter ? 1.4f : 1f;
                return;
            }
            case PieceArch.EngineIon:
                GenPrim.Cyl(m, new Xf(new Vector3(0f, 0f, -0.02f)), 0.42f, 0.4f, 0.1f, s + 2, HULL);
                GenPrim.Disc(m, new Xf(new Vector3(0f, 0f, 0.075f)), 0.36f, 0f, s + 2, glow, 1f);
                if (lod == 0)
                {
                    Bx(m, new Vector3(0f, 0f, 0.085f), 0.72f, 0.025f, 0.02f, DARK);
                    Bx(m, new Vector3(0f, 0f, 0.085f), 0.025f, 0.72f, 0.02f, DARK);
                    Ring(m, pf, lod, new Vector3(0f, 0f, 0.08f), Vector3.forward, 0.38f, 0.03f, DARK);
                }
                f.nozzle = true; f.nozzleR = 0.36f; f.glow = 0.7f;
                return;
            case PieceArch.EnginePlasma:
                GenPrim.Cyl(m, new Xf(new Vector3(0f, 0f, -0.02f)), 0.26f, 0.2f, 0.2f, s, DARK);
                Ring(m, pf, lod, new Vector3(0f, 0f, 0.12f), Vector3.forward, 0.26f, 0.045f, glow);
                if (lod == 0) Ring(m, pf, lod, new Vector3(0f, 0f, 0.28f), Vector3.forward, 0.3f, 0.04f, glow);
                GenPrim.Disc(m, new Xf(new Vector3(0f, 0f, 0.181f)), 0.18f, 0f, s, glow, 1f);
                f.nozzle = true; f.nozzleR = 0.28f; f.glow = 1.2f;
                return;
            case PieceArch.EngineGrav:
                GenPrim.Disc(m, new Xf(new Vector3(0f, 0f, 0.01f)), 0.3f, 0f, s + 2, DARK, 1f);
                Ring(m, pf, lod, new Vector3(0f, 0f, 0.2f), Vector3.forward, 0.32f, 0.05f, glow);
                for (int i = 0; i < 3; i++)
                {
                    float ang = (90f + i * 120f) * Mathf.Deg2Rad;
                    Rod(m, new Vector3(Mathf.Cos(ang) * 0.2f, Mathf.Sin(ang) * 0.2f, 0f), new Vector3(Mathf.Cos(ang) * 0.3f, Mathf.Sin(ang) * 0.3f, 0.17f), 0.025f, 0.02f, 4, mark);
                }
                f.nozzle = true; f.nozzleR = 0.3f; f.glow = 0.9f;
                return;
            case PieceArch.EngineSail:
                Rod(m, Vector3.zero, new Vector3(0f, 0f, 0.5f), 0.025f, 0.02f, 5, DARK);
                Bx(m, new Vector3(0f, 0f, 0.52f), 1.05f, 1.05f, 0.012f, mark);
                Bx(m, new Vector3(0f, 0f, 0.51f), 1.07f, 0.03f, 0.02f, ACC);
                Bx(m, new Vector3(0f, 0f, 0.51f), 0.03f, 1.07f, 0.02f, ACC);
                f.nozzle = true; f.nozzleR = 0.2f; f.glow = 0.4f;
                return;
            // ---------------- reactors ----------------
            case PieceArch.ReactorFission:
                Rod(m, Vector3.zero, new Vector3(0f, 0.32f, 0f), 0.2f * k, 0.2f * k, s, HULL);
                Ball(m, pf, lod, new Vector3(0f, 0.32f, 0f), 0.2f * k, HULL, true);
                for (int i = 0; i < (lod == 0 ? 2 : 1); i++) Rod(m, new Vector3(0f, 0.1f + i * 0.12f, 0f), new Vector3(0f, 0.13f + i * 0.12f, 0f), 0.207f * k, 0.207f * k, s, glow);
                if (lod == 0) for (int i = 0; i < 4; i++) Bx(m, new Vector3(i < 2 ? (i == 0 ? -0.3f : 0.3f) : 0f, 0.15f, i >= 2 ? (i == 2 ? -0.3f : 0.3f) : 0f), i < 2 ? 0.12f : 0.03f, 0.26f, i < 2 ? 0.03f : 0.12f, mark);
                f.reactor = true;
                return;
            case PieceArch.ReactorFusion:
                Rod(m, Vector3.zero, new Vector3(0f, 0.3f, 0f), 0.06f, 0.06f, s, DARK);
                GenPrim.Torus(m, new Xf(new Vector3(0f, 0.16f, 0f)), 0.26f * k, 0.075f, Mathf.Max(8, s + 4), 5, glow);
                if (lod == 0) for (int i = 0; i < 4; i++) { float ang = i * 90f * Mathf.Deg2Rad; Bx(m, new Vector3(Mathf.Cos(ang) * 0.26f, 0.16f, Mathf.Sin(ang) * 0.26f), 0.1f, 0.2f, 0.1f, mark); }
                f.reactor = true;
                return;
            case PieceArch.ReactorAntimatter:
                Ball(m, pf, lod, new Vector3(0f, 0.25f, 0f), 0.15f, glow);
                for (int i = 0; i < 4; i++) { float ang = (45f + i * 90f) * Mathf.Deg2Rad; Rod(m, new Vector3(Mathf.Cos(ang) * 0.22f, 0f, Mathf.Sin(ang) * 0.22f), new Vector3(Mathf.Cos(ang) * 0.22f, 0.45f, Mathf.Sin(ang) * 0.22f), 0.025f, 0.025f, 4, DARK); }
                GenPrim.Torus(m, new Xf(new Vector3(0f, 0.08f, 0f)), 0.22f, 0.03f, Mathf.Max(8, s + 2), 4, mark);
                GenPrim.Torus(m, new Xf(new Vector3(0f, 0.44f, 0f)), 0.22f, 0.03f, Mathf.Max(8, s + 2), 4, mark);
                f.reactor = true;
                return;
            case PieceArch.ReactorZpe:
            case PieceArch.ReactorSupercool:
                GenPrim.Torus(m, new Xf(new Vector3(0f, 0.04f, 0f)), 0.24f, 0.04f, Mathf.Max(8, s + 2), 4, mark);
                GenPrim.Prism(m, new Xf(new Vector3(0f, 0.16f, 0f)), 0.12f, 0.36f, a == PieceArch.ReactorZpe ? 4 : 6, glow);
                if (a == PieceArch.ReactorSupercool) Rod(m, Vector3.zero, new Vector3(0f, 0.12f, 0f), 0.18f, 0.16f, s, ACC);
                f.reactor = true;
                return;
            case PieceArch.ReactorMagma:
                Rod(m, Vector3.zero, new Vector3(0f, 0.26f, 0f), 0.26f * k, 0.3f * k, s, DARK);
                GenPrim.Disc(m, new Xf(new Vector3(0f, 0.262f, 0f), new Vector3(-90f, 0f, 0f)), 0.26f * k, 0f, s, glow, 1f);
                if (lod == 0) Bx(m, new Vector3(0.18f, 0.35f, 0.18f), 0.08f, 0.2f, 0.08f, DARK);
                f.reactor = true;
                return;
            // ---------------- shields / cloak ----------------
            case PieceArch.ShieldGen:
            case PieceArch.ShieldCap:
            case PieceArch.ShieldPhased:
            case PieceArch.ShieldFilm:
            case PieceArch.ShieldLumen:
                if (a == PieceArch.ShieldLumen)
                {
                    Bx(m, new Vector3(0f, 0.03f, 0f), 0.7f, 0.05f, 0.7f, HULL);
                    Bx(m, new Vector3(0f, 0.06f, 0f), 0.6f, 0.012f, 0.6f, glow);
                }
                else if (a == PieceArch.ShieldCap)
                {
                    for (int i = 0; i < 3; i++) { float x = (i - 1) * 0.18f; Rod(m, new Vector3(x, 0f, 0f), new Vector3(x, 0.3f, 0f), 0.07f, 0.07f, s, mark); Rod(m, new Vector3(x, 0.3f, 0f), new Vector3(x, 0.33f, 0f), 0.05f, 0.05f, s, glow); }
                }
                else if (a == PieceArch.ShieldPhased)
                {
                    for (int i = 0; i < 3; i++)
                    {
                        float ang = i * 120f * Mathf.Deg2Rad;
                        Vector3 tip = new Vector3(Mathf.Cos(ang) * 0.2f, 0.42f, Mathf.Sin(ang) * 0.2f);
                        Rod(m, new Vector3(Mathf.Cos(ang) * 0.08f, 0f, Mathf.Sin(ang) * 0.08f), tip, 0.03f, 0.02f, 5, mark);
                        Ball(m, pf, lod, tip, 0.04f, glow);
                    }
                }
                else
                {
                    Rod(m, Vector3.zero, new Vector3(0f, 0.18f, 0f), 0.06f, 0.05f, s, DARK);
                    if (a == PieceArch.ShieldFilm) GenPrim.Sphere(m, new Xf(new Vector3(0f, 0.22f, 0f), Vector3.zero, new Vector3(1f, 0.45f, 1f)), 0.24f, s, Mathf.Max(4, s / 2 * 2), ACC);
                    else Ball(m, pf, lod, new Vector3(0f, 0.16f, 0f), 0.2f, mark, true);
                    Ball(m, pf, lod, new Vector3(0f, 0.38f, 0f), 0.045f, glow);
                }
                f.shield = true;
                return;
            case PieceArch.Cloak:
                Rod(m, Vector3.zero, new Vector3(0f, 0.06f, 0f), 0.32f, 0.3f, s + 2, DARK);
                Ring(m, pf, lod, new Vector3(0f, 0.06f, 0f), Vector3.up, 0.31f, 0.02f, glow);
                Ball(m, pf, lod, new Vector3(0f, 0.06f, 0f), 0.12f, mark, true);
                f.shield = true;
                return;
            // ---------------- sensors ----------------
            case PieceArch.SensorMast:
                Rod(m, Vector3.zero, new Vector3(0f, 0.42f, 0f), 0.03f, 0.022f, 5, DARK);
                Dish(m, pf, lod, new Vector3(0f, 0.28f, 0.02f), new Vector3(0f, 0.5f, 0.86f), 0.17f, 0.08f, mark);
                Ball(m, pf, lod, new Vector3(0f, 0.44f, 0f), 0.03f, glow);
                return;
            case PieceArch.SensorDeep:
                Rod(m, Vector3.zero, new Vector3(0f, 0.15f, 0f), 0.08f, 0.06f, s, DARK);
                Dish(m, pf, lod, new Vector3(0f, 0.15f, -0.05f), new Vector3(0f, 0.7f, 0.7f), 0.38f, 0.12f, mark);
                Rod(m, new Vector3(0f, 0.2f, 0f), new Vector3(0f, 0.42f, 0.2f), 0.015f, 0.015f, 4, DARK);
                Ball(m, pf, lod, new Vector3(0f, 0.42f, 0.2f), 0.03f, glow);
                return;
            case PieceArch.SensorArray:
                Rod(m, Vector3.zero, new Vector3(0f, 0.12f, 0f), 0.05f, 0.05f, 5, DARK);
                GenPrim.Box(m, new Xf(new Vector3(0f, 0.25f, 0f), new Vector3(-30f, 0f, 0f)), 0.74f, 0.04f, 0.48f, mark, true);
                if (lod == 0) GenPrim.Box(m, new Xf(new Vector3(0f, 0.272f, 0.012f), new Vector3(-30f, 0f, 0f)), 0.7f, 0.006f, 0.02f, glow, false);
                return;
            case PieceArch.SensorSonar:
                Ball(m, pf, lod, Vector3.zero, 0.26f, ACC, true);
                Ring(m, pf, lod, new Vector3(0f, 0.1f, 0f), Vector3.up, 0.25f, 0.02f, glow);
                Ring(m, pf, lod, new Vector3(0f, 0.19f, 0f), Vector3.up, 0.17f, 0.02f, glow);
                return;
            case PieceArch.SensorLens:
                for (int i = 0; i < 3; i++)
                {
                    float ang = i * 120f * Mathf.Deg2Rad;
                    GenPrim.Prism(m, new Xf(new Vector3(Mathf.Cos(ang) * 0.12f, 0f, Mathf.Sin(ang) * 0.12f), new Vector3(Mathf.Cos(ang) * 15f, 0f, Mathf.Sin(ang) * 15f)), 0.07f, 0.34f, 5, i == 0 ? glow : mark);
                }
                return;
            case PieceArch.Scope:
            case PieceArch.DroneBay:
                if (a == PieceArch.DroneBay)
                {
                    Bx(m, new Vector3(0f, 0.05f, 0f), 0.5f, 0.1f, 0.5f, HULL);
                    Bx(m, new Vector3(0f, 0.105f, 0f), 0.36f, 0.01f, 0.36f, DARK);
                    Bx(m, new Vector3(-0.1f, 0.3f, 0.05f), 0.1f, 0.04f, 0.1f, mark);
                    Bx(m, new Vector3(0.12f, 0.38f, -0.08f), 0.1f, 0.04f, 0.1f, mark);
                }
                else
                {
                    Rod(m, Vector3.zero, new Vector3(0f, 0.12f, 0f), 0.06f, 0.05f, s, DARK);
                    Rod(m, new Vector3(0f, 0.12f, -0.15f), new Vector3(0f, 0.42f, 0.2f), 0.08f, 0.08f, s, HULL);
                    GenPrim.Disc(m, new Xf(new Vector3(0f, 0.42f, 0.2f), new Vector3(-50f, 0f, 0f)), 0.065f, 0.001f, s, glow, 1f);
                    Dish(m, pf, lod, new Vector3(0.22f, 0.05f, -0.15f), new Vector3(0.3f, 0.9f, 0f), 0.12f, 0.05f, mark);
                }
                return;
            // ---------------- bays ----------------
            case PieceArch.CargoBay:
            case PieceArch.ContainerHold:
                for (int i = 0; i < 4; i++) Bx(m, new Vector3(i % 2 == 0 ? -0.4f : 0.4f, 0.17f, i < 2 ? -0.4f : 0.4f), 0.05f, 0.34f, 0.05f, DARK);
                if (a == PieceArch.ContainerHold)
                {
                    Bx(m, new Vector3(-0.18f, 0.1f, 0f), 0.32f, 0.2f, 0.7f, mark);
                    Bx(m, new Vector3(0.18f, 0.1f, 0f), 0.32f, 0.2f, 0.7f, ACC);
                    Bx(m, new Vector3(0f, 0.26f, 0.05f), 0.32f, 0.12f, 0.6f, mark);
                }
                else
                {
                    Bx(m, new Vector3(0f, 0.1f, 0f), 0.7f, 0.2f, 0.7f, mark);
                    if (lod == 0) Bx(m, new Vector3(0f, 0.205f, 0f), 0.06f, 0.01f, 0.7f, DARK);
                }
                Bx(m, new Vector3(0f, 0.34f, -0.4f), 0.85f, 0.05f, 0.05f, DARK);
                return;
            case PieceArch.ConstructionBay:
                Bx(m, new Vector3(-0.3f, 0.22f, -0.2f), 0.06f, 0.44f, 0.06f, DARK);
                Bx(m, new Vector3(0.3f, 0.22f, -0.2f), 0.06f, 0.44f, 0.06f, DARK);
                Bx(m, new Vector3(0f, 0.44f, -0.05f), 0.68f, 0.06f, 0.36f, mark);
                Rod(m, new Vector3(0.1f, 0.42f, 0.08f), new Vector3(0.1f, 0.18f, 0.08f), 0.012f, 0.012f, 4, DARK);
                Bx(m, new Vector3(0.1f, 0.16f, 0.08f), 0.08f, 0.05f, 0.08f, mark);
                Ball(m, pf, lod, new Vector3(-0.3f, 0.46f, -0.2f), 0.035f, glow);
                return;
            case PieceArch.MiningBay:
            case PieceArch.CoreDrill:
            {
                float r = a == PieceArch.CoreDrill ? 0.24f : 0.18f;
                Bx(m, new Vector3(0f, 0.08f, -0.1f), 0.42f, 0.16f, 0.4f, HULL);
                Rod(m, new Vector3(0f, 0.18f, 0.05f), new Vector3(0f, 0.18f, 0.6f), r * k, 0.01f, s, DARK);
                Ring(m, pf, lod, new Vector3(0f, 0.18f, 0.12f), Vector3.forward, r * k, 0.03f, a == PieceArch.CoreDrill ? glow : mark);
                if (lod == 0) Ring(m, pf, lod, new Vector3(0f, 0.18f, 0.3f), Vector3.forward, r * 0.65f * k, 0.025f, mark);
                return;
            }
            case PieceArch.FactoryBay:
                Bx(m, new Vector3(0f, 0.1f, 0f), 0.6f, 0.2f, 0.6f, HULL);
                GenPrim.Torus(m, new Xf(new Vector3(-0.1f, 0.24f, 0f), new Vector3(0f, 0f, 90f)), 0.14f, 0.04f, Mathf.Max(8, s), 4, mark);
                Rod(m, new Vector3(0.2f, 0.2f, 0.15f), new Vector3(0.2f, 0.55f, 0.15f), 0.06f, 0.05f, s, DARK);
                Ball(m, pf, lod, new Vector3(0.2f, 0.56f, 0.15f), 0.04f, glow);
                return;
            // ---------------- control ----------------
            case PieceArch.ControlRoom:
            case PieceArch.Bridge:
            case PieceArch.Cic:
            case PieceArch.Nexus:
            {
                float hgt = a == PieceArch.ControlRoom ? 0.2f : 0.3f;
                if (a == PieceArch.Cic) Ball(m, pf, lod, new Vector3(0f, 0f, 0f), 0.3f, ACC, true);
                else
                {
                    Bx(m, new Vector3(0f, hgt * 0.5f, -0.05f), 0.5f * k, hgt, 0.46f, HULL);
                    if (a != PieceArch.ControlRoom) Bx(m, new Vector3(0f, hgt + 0.08f, -0.1f), 0.34f * k, 0.16f, 0.3f, HULL);
                }
                float wy = a == PieceArch.Cic ? 0.14f : hgt * 0.65f;
                Bx(m, new Vector3(0f, wy, a == PieceArch.Cic ? 0.27f : 0.181f), 0.36f, 0.05f, 0.012f, glow);
                if (a == PieceArch.Bridge) Bx(m, new Vector3(0f, hgt + 0.01f, -0.05f), 0.52f * k, 0.02f, 0.48f, mark);
                if (a == PieceArch.Nexus) Ring(m, pf, lod, new Vector3(0f, hgt + 0.3f, -0.1f), Vector3.up, 0.24f, 0.025f, glow);
                Rod(m, new Vector3(0.12f, hgt, -0.2f), new Vector3(0.12f, hgt + 0.36f, -0.2f), 0.012f, 0.008f, 4, DARK);
                return;
            }
            case PieceArch.CommandNet:
                Bx(m, new Vector3(0f, 0.05f, 0f), 0.4f, 0.1f, 0.4f, HULL);
                for (int i = 0; i < 3; i++)
                {
                    float x = (i - 1) * 0.14f;
                    Rod(m, new Vector3(x, 0.1f, 0f), new Vector3(x, 0.4f + (i == 1 ? 0.12f : 0f), 0f), 0.014f, 0.01f, 4, DARK);
                    Ball(m, pf, lod, new Vector3(x, 0.41f + (i == 1 ? 0.12f : 0f), 0f), 0.028f, glow);
                }
                return;
            // ---------------- FTL ----------------
            case PieceArch.FtlHyper:
            case PieceArch.FtlLegacy:
                Rod(m, new Vector3(0f, 0.18f, -0.42f), new Vector3(0f, 0.18f, 0.42f), 0.17f * k, 0.17f * k, s, HULL);
                for (int i = 0; i < (lod == 0 ? 3 : 1); i++) Ring(m, pf, lod, new Vector3(0f, 0.18f, -0.25f + i * 0.25f), Vector3.forward, 0.19f * k, 0.035f, WarpGlow);
                Bx(m, new Vector3(0f, 0.04f, 0f), 0.24f, 0.08f, 0.6f, DARK);
                return;
            case PieceArch.FtlJump:
                Ball(m, pf, lod, new Vector3(0f, 0.24f, 0f), 0.13f, WarpGlow);
                Ring(m, pf, lod, new Vector3(0f, 0.24f, 0f), Vector3.up, 0.22f, 0.025f, mark);
                if (lod == 0)
                {
                    Ring(m, pf, lod, new Vector3(0f, 0.24f, 0f), Vector3.forward, 0.22f, 0.025f, mark);
                    Ring(m, pf, lod, new Vector3(0f, 0.24f, 0f), Vector3.right, 0.22f, 0.025f, mark);
                }
                Rod(m, Vector3.zero, new Vector3(0f, 0.1f, 0f), 0.08f, 0.06f, s, DARK);
                return;
            case PieceArch.FtlWarp:
                Bx(m, new Vector3(0f, 0.05f, 0f), 0.16f, 0.1f, 0.9f, DARK);
                for (int i = 0; i < 2; i++) Ring(m, pf, lod, new Vector3(0f, 0.24f, i == 0 ? -0.2f : 0.2f), Vector3.forward, 0.22f * k, 0.05f, WarpGlow);
                return;
            // ---------------- structure (CENTRE frame: +Z forward by rot, +Y up) ----------------
            case PieceArch.Strut:
                if (pf.bend > 0f)   // Sylvan: one branching living limb
                {
                    Rod(m, new Vector3(0f, 0f, -0.5f), new Vector3(0f, 0f, 0.5f), 0.08f, 0.065f, s, HULL);
                    if (lod == 0) Rod(m, new Vector3(0f, 0f, -0.05f), new Vector3(0.18f, 0.22f, 0.22f), 0.035f, 0.015f, 5, ACC);
                }
                else
                {
                    for (int i = 0; i < 4; i++)
                        Rod(m, new Vector3(i % 2 == 0 ? -0.12f : 0.12f, i < 2 ? -0.12f : 0.12f, -0.5f), new Vector3(i % 2 == 0 ? -0.12f : 0.12f, i < 2 ? -0.12f : 0.12f, 0.5f), 0.028f * k, 0.028f * k, Mathf.Max(4, s - 2), HULL);
                    if (lod == 0)
                    {
                        Rod(m, new Vector3(-0.12f, 0.12f, -0.45f), new Vector3(0.12f, -0.12f, 0.45f), 0.018f, 0.018f, 4, DARK);
                        Rod(m, new Vector3(0.12f, 0.12f, -0.45f), new Vector3(-0.12f, -0.12f, 0.45f), 0.018f, 0.018f, 4, DARK);
                    }
                }
                return;
            case PieceArch.Spine:
                if (pf.segs >= 9) Rod(m, new Vector3(0f, 0f, -0.5f), new Vector3(0f, 0f, 0.5f), 0.22f, 0.2f, s, HULL);
                else Bx(m, Vector3.zero, 0.36f * k, 0.36f * k, 1f, HULL);
                for (int i = 0; i < (lod == 0 ? 2 : 0); i++)
                {
                    if (pf.segs >= 9) Ring(m, pf, lod, new Vector3(0f, 0f, i == 0 ? -0.25f : 0.25f), Vector3.forward, 0.22f, 0.04f, ACC);
                    else Bx(m, new Vector3(0f, 0f, i == 0 ? -0.25f : 0.25f), 0.42f * k, 0.42f * k, 0.06f, Mark(pal));
                }
                return;
            case PieceArch.Wing:
                Airfoil(m, pf, lod, -0.5f, 0.5f);
                if (lod == 0 && !pf.facet) GenPrim.Box(m, new Xf(new Vector3(0f, 0.045f, -0.05f)), 0.98f, 0.006f, 0.12f, pf.ribs ? ACC : mark, false);
                return;
            case PieceArch.DeltaWing:
                DeltaSlab(m, pf);
                return;
            case PieceArch.Fin:
                if (pf.crystals) GenPrim.Prism(m, new Xf(new Vector3(0f, -0.4f, 0f)), 0.12f, 0.9f, 4, HULL);
                else
                {
                    GenPrim.Fin(m, new Xf(new Vector3(0f, -0.5f, -0.5f)), 1f, pf.spikes ? 0.95f : 0.8f, 0.07f * k, pf.taper > 0.2f ? 0.25f : 0.38f, HULL);
                    if (lod == 0) GenPrim.Fin(m, new Xf(new Vector3(0f, -0.5f, -0.45f)), 0.5f, 0.35f, 0.08f * k, 0.3f, pf.ribs ? ACC : mark);
                }
                return;
            default:
                Bx(m, new Vector3(0f, 0.1f, 0f), 0.4f, 0.2f, 0.4f, mark);
                return;
        }
    }

    /// A wing slab across the cell (x from x0 to x1), its cross-section in the race's form: Terran flat with a
    /// chamfered nose, Aquarii an elliptic foil, Pyrothian a thick wedge with a serrated trailing edge, Cryithn a
    /// diamond, Sylvan a thin curved leaf.
    static void Airfoil(GenMesh m, PieceProfile pf, int lod, float x0, float x1)
    {
        // profile points (y, z) round the section, nose at +z
        Vector2[] prof;
        if (pf.facet) prof = new[] { new Vector2(0f, 0.48f), new Vector2(0.09f, 0f), new Vector2(0f, -0.48f), new Vector2(-0.09f, 0f) };
        else if (pf.segs >= 12)
        {
            int n = lod == 0 ? 10 : 6;
            prof = new Vector2[n];
            for (int i = 0; i < n; i++) { float a = 2f * Mathf.PI * i / n; prof[i] = new Vector2(Mathf.Sin(a) * 0.06f, Mathf.Cos(a) * 0.48f); }
        }
        else if (pf.spikes) prof = new[] { new Vector2(0f, 0.48f), new Vector2(0.07f, 0.2f), new Vector2(0.06f, -0.48f), new Vector2(-0.06f, -0.48f), new Vector2(-0.07f, 0.2f) };
        else if (pf.bend > 0f) prof = new[] { new Vector2(0.02f, 0.48f), new Vector2(0.05f, 0.1f), new Vector2(0.01f, -0.48f), new Vector2(-0.02f, -0.46f), new Vector2(-0.02f, 0.1f) };
        else prof = new[] { new Vector2(0f, 0.48f), new Vector2(0.045f, 0.4f), new Vector2(0.045f, -0.48f), new Vector2(-0.045f, -0.48f), new Vector2(-0.045f, 0.4f) };
        int slot = m.Use(HULL);
        int n2 = prof.Length;
        for (int i = 0; i < n2; i++)
        {
            Vector2 a = prof[i], b = prof[(i + 1) % n2];
            Vector2 e = b - a;
            Vector3 nrm = Xf.Norm(new Vector3(0f, e.y, -e.x));
            Vector2 mid = (a + b) * 0.5f;
            if (nrm.y * mid.x + nrm.z * mid.y < 0f) nrm = -nrm;
            int i0 = m.Vert(new Vector3(x0, a.x, a.y), nrm), i1 = m.Vert(new Vector3(x1, a.x, a.y), nrm);
            int i2 = m.Vert(new Vector3(x1, b.x, b.y), nrm), i3 = m.Vert(new Vector3(x0, b.x, b.y), nrm);
            m.Tri(slot, i0, i1, i2); m.Tri(slot, i0, i2, i3);
        }
        for (int side = 0; side < 2; side++)
        {
            float x = side == 0 ? x0 : x1;
            Vector3 nrm = side == 0 ? Vector3.left : Vector3.right;
            int c = m.Vert(new Vector3(x, 0f, 0f), nrm);
            for (int i = 0; i < n2; i++)
            {
                Vector2 a = prof[i], b = prof[(i + 1) % n2];
                m.Tri(slot, c, m.Vert(new Vector3(x, a.x, a.y), nrm), m.Vert(new Vector3(x, b.x, b.y), nrm));
            }
        }
        if (pf.spikes && lod == 0)
            for (int i = 0; i < 3; i++)
                GenPrim.Prism(m, new Xf(new Vector3(-0.33f + i * 0.33f, 0f, -0.5f), new Vector3(-90f, 0f, 0f)), 0.05f, 0.18f, 3, DARK);
    }

    /// A delta (right-triangle plan) wing slab: full chord at port, a point at starboard.
    static void DeltaSlab(GenMesh m, PieceProfile pf)
    {
        float th = pf.facet ? 0.14f : pf.spikes ? 0.12f : 0.08f;
        Vector3[] plan = { new Vector3(-0.5f, 0f, -0.5f), new Vector3(-0.5f, 0f, 0.5f), new Vector3(0.5f, 0f, -0.5f) };
        int slot = m.Use(HULL);
        if (pf.facet)
        {
            // a raised ridge from the root nose to the tip: two faceted planes
            Vector3 ridge = new Vector3(-0.2f, th, -0.1f);
            for (int e = 0; e < 3; e++)
            {
                Vector3 a = plan[e], b = plan[(e + 1) % 3];
                Vector3 n = Xf.Norm(Vector3.Cross(b - a, ridge - a));
                if (n.y < 0f) n = -n;
                m.Tri(slot, m.Vert(a, n), m.Vert(b, n), m.Vert(ridge, n));
            }
            m.Tri(slot, m.Vert(plan[0], Vector3.down), m.Vert(plan[1], Vector3.down), m.Vert(plan[2], Vector3.down));
            return;
        }
        Vector3 up = Vector3.up * (th * 0.5f);
        m.Tri(slot, m.Vert(plan[0] + up, Vector3.up), m.Vert(plan[1] + up, Vector3.up), m.Vert(plan[2] + up, Vector3.up));
        m.Tri(slot, m.Vert(plan[0] - up, Vector3.down), m.Vert(plan[1] - up, Vector3.down), m.Vert(plan[2] - up, Vector3.down));
        for (int e = 0; e < 3; e++)
        {
            Vector3 a = plan[e], b = plan[(e + 1) % 3];
            Vector3 mid = (a + b) * 0.5f - new Vector3(-0.17f, 0f, -0.17f);
            Vector3 n = Xf.Norm(new Vector3(mid.x, 0f, mid.z));
            int i0 = m.Vert(a - up, n), i1 = m.Vert(b - up, n), i2 = m.Vert(b + up, n), i3 = m.Vert(a + up, n);
            m.Tri(slot, i0, i1, i2); m.Tri(slot, i0, i2, i3);
        }
    }

    /// Small detail on a non-primary machinery cell's open top (glow vents, nodes, antennas).
    static void MinorFitting(GenMesh m, PieceCell c, Vector3 centre, PieceProfile pf)
    {
        // 2026-12-14 rotate any part: a turned system's small fitting is built upright at the origin and stamped
        // onto the face it stands on (rolled / flipped with it).
        if (c.mount != Up && TurnedMount(c, out _, out _))
        {
            var local = new GenMesh();
            var up = c; up.mount = Up; up.rot = 0;
            MinorFitting(local, up, new Vector3(0f, -0.5f, 0f), pf);
            FrameOf(c, centre, out Rot3 R, out Vector3 tt);
            Stamp(m, local, R, tt);
            return;
        }
        if (c.mount != Up) return;
        Vector3 t = centre + Vector3.up * 0.5f;
        switch (c.arch)
        {
            case PieceArch.ReactorFission: case PieceArch.ReactorFusion: case PieceArch.ReactorAntimatter:
            case PieceArch.ReactorZpe: case PieceArch.ReactorMagma: case PieceArch.ReactorSupercool:
                GenPrim.Box(m, new Xf(t + new Vector3(0f, 0.02f, 0f)), 0.4f, 0.04f, 0.12f, Glow(c.pal), false);
                break;
            case PieceArch.ShieldGen: case PieceArch.ShieldCap: case PieceArch.ShieldPhased: case PieceArch.ShieldFilm: case PieceArch.ShieldLumen: case PieceArch.Cloak:
                if (pf.crystals) GenPrim.Prism(m, new Xf(t), 0.06f, 0.16f, 4, Glow(c.pal));
                else GenPrim.Sphere(m, new Xf(t), 0.07f, 6, 4, Glow(c.pal), true);
                break;
            case PieceArch.SensorMast: case PieceArch.SensorDeep: case PieceArch.SensorArray: case PieceArch.SensorSonar: case PieceArch.SensorLens: case PieceArch.Scope:
                Rod(m, t, t + new Vector3(0f, 0.22f, 0f), 0.015f, 0.01f, 4, DARK);
                break;
            case PieceArch.ControlRoom: case PieceArch.Bridge: case PieceArch.Cic: case PieceArch.Nexus: case PieceArch.CommandNet:
                GenPrim.Box(m, new Xf(t + new Vector3(0f, 0.05f, 0f)), 0.4f, 0.1f, 0.4f, HULL);
                break;
            default:
                if (ShipPieces.IsWeaponArch(c.arch)) GenPrim.Box(m, new Xf(t + new Vector3(0f, 0.015f, 0f)), 0.3f, 0.03f, 0.3f, DARK);   // a feed hatch
                break;
        }
    }

    /// Effect anchors for the in-game model (ShipCombatFx / ShipLights read ShipGenOut).
    static void Anchors(ShipGenOut o, PieceCell c, Fit f, Rot3 R, Vector3 t)
    {
        if (f.gun) o.Gun(t + R.Mul(f.muzzle), Xf.Norm(R.Mul(f.muzzleDir)), c.group);
        if (f.nozzle) o.Nozzle(t + R.Mul(new Vector3(0f, 0f, 0.3f)), f.nozzleR, f.glow);
        if (f.reactor) o.reactorP.Add(t + R.Mul(new Vector3(0f, 0.2f, 0f)));
        if (f.shield) o.shieldP.Add(t + R.Mul(new Vector3(0f, 0.2f, 0f)));
        if (f.door) { o.hangarP.Add(t); o.hangarD.Add(R.Mul(Vector3.up)); o.hangarGroup.Add(c.group); }
    }

    // ============================================================================================
    // A whole design
    // ============================================================================================
    /// Every cell of `cells` into `m`, centred on lattice coordinates (model space = ModelPos). Returns nothing;
    /// `cellStart` (optional) gets each cell's first vertex index, so a caller can tint per cell.
    public static void EmitAll(GenMesh m, PieceCell[] cells, PieceProfile pf, int lod, ShipGenOut o, List<int> cellStart = null)
    {
        for (int i = 0; i < cells.Length; i++)
        {
            if (cellStart != null) cellStart.Add(m.v.Count);
            var c = cells[i];
            EmitCell(m, c, ModelPos(c.x, c.y, c.z), pf, lod, o);
        }
    }
}
