using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// SHIP SHAPES (2026-12-14, hull shapes pass) — the GEOMETRY of every hull plate shape (ShipDesignPart.shape),
// shared by the piece mesher (Visual/ShipModelGen/ShipPieceKit: designer build view, cursor preview, in-game
// model), the designer's shape palette icons, auto-orient and "Bevel edges", and the stats (volume).
//
// Jacob: "many more hull and ship geometries so that we can have sloped and angled pieces ... all kinds of shapes
// and designs within reason". The family is built on SHARED EDGE PROFILES so neighbours meet flush:
//   * 45° slope (17) — its side is the right triangle every 45° corner / hip / valley / bevel shares;
//   * 1:2 slope pair (24 low = a half-height wedge, 25 long) — the low one's back matches Half (18), the long
//     one's front matches the low one's back; their hips / valleys (30..33) tile a 2 × 2 corner exactly;
//   * 2:1 steep pair (26, 27) — the 1:2 pair stood up;
//   * curves (37..40) are tangent-plane polygons of a radius-1 quarter cylinder about a cell EDGE, the same
//     polygon as the plan Round (5..8), so curved slope, round corner, round valley and dome meet flush;
//   * bevels (34..36) cut 45° chamfers of half a cell, so a chamfered box closes at its corners.
// (Verified offline: a box with every exposed edge converted to slope+corner, bevel+bevel tip, or curved
// slope+dome meets flush on every shared face; see the 2026-12-14 PROJECT-LOG entry.)
//
// Local frame of a shape (the mesh frame): +x starboard, +y up, +z forward (the piece's Forward), cube ±0.5.
// A shape is one or more CONVEX PARTS, each the cube clipped by planes (n·p ≤ d). Non-convex shapes (valleys)
// are split into convex parts along an INNER plane whose faces are never drawn. Codes 1..16 (v3 plan
// shapes) are given here too (their old corner yaw baked into the planes) so everything has one source.
//
// Orientation = ShipDesignPart.rot (ShipDesign.RotYaw / RotPitch / RotRoll / RotFlip). In LATTICE axes
// (x bow, y starboard, z up) a local point q sits at Right·q.x + Up·q.y + Forward·q.z (Right negated by the
// reflection flag). Signatures (a 4×4×4 occupancy sample and an 8×8 sample of each cube face) tell
// orientations apart, find flush neighbours, and pick the canonical rot of a mirrored shape.
//
// Pure data and math (thread-safe: the caches lock). ShipShapes.For* helpers that read a design run on the
// main thread (ShipComponents).
// ============================================================================================
public enum ShapeGroup { Blocks, Slopes, Corners, Curves, Details }

/// One cutting plane of a convex part: keep n·p ≤ d (n unit length). `inner` planes split a non-convex shape
/// into convex parts (their faces are inside the solid and never drawn). A `smooth` plane belongs to a curved
/// surface: its vertex normals are radial from the axis `a` through `c`, tilted by k along a (cones).
public struct ShapePlane
{
    public Vector3 n;
    public float d;
    public bool inner, smooth;
    public Vector3 c, a;
    public float k;
}

public sealed class ShapeInfo
{
    public byte id;
    public string name, blurb;
    public ShapeGroup group;
    /// Share of a cube it fills: mass, cost and hull points scale by it (armour-class plates only).
    public float volume = 1f;
    /// Effective-armour bonus for angled faces (armour = volume × (1 + bonus)); see ArmourFactor.
    public float slopeBonus;
    public ShapePlane[][] parts;
    /// The truss: drawn as bars, not clipped planes.
    public bool truss;
}

public static class ShipShapes
{
    // ---- codes (17..20 in ShipPieces; appended 2026-12-14, never renumber) ----
    public const byte Quarter = 21, Panel = 22, Truss = 23, LowSlope = 24, LongSlope = 25, SteepBase = 26, SteepTip = 27,
        Hip = 28, Valley = 29, LowHip = 30, LongHip = 31, LowValley = 32, LongValley = 33,
        Bevel = 34, BevelCorner = 35, BevelTip = 36, CurvedSlope = 37, RoundCorner = 38, RoundValley = 39, Dome = 40,
        Cylinder = 41, AngledPlate = 42, Pyramid = 43, Prow = 44, Cone = 45;
    /// The highest shape code (ShipDesign.ShapeMax follows it).
    public const byte Last = 45;

    static readonly ShapeInfo[] infos = new ShapeInfo[Last + 1];
    static readonly ShapeGroup[] GroupOrder = { ShapeGroup.Blocks, ShapeGroup.Slopes, ShapeGroup.Corners, ShapeGroup.Curves, ShapeGroup.Details };

    /// The designer palette: every brush shape by group, in button order.
    public static readonly byte[][] Palette =
    {
        new byte[] { ShipPieces.ShapeCube, ShipPieces.ShapeHalf, Quarter, Panel },
        new byte[] { ShipPieces.ShapeSlope, LowSlope, LongSlope, SteepBase, SteepTip, ShipPieces.ShapePrism, Prow },
        new byte[] { ShipPieces.ShapeCorner, ShipPieces.ShapeInnerCorner, Hip, Valley, LowHip, LongHip, LowValley, LongValley },
        new byte[] { CurvedSlope, RoundCorner, RoundValley, Dome, ShipPieces.ShapeRound, Cylinder, Cone },
        new byte[] { Bevel, BevelCorner, BevelTip, AngledPlate, Pyramid, Truss },
    };

    public static string GroupName(ShapeGroup g)
    {
        switch (g)
        {
            case ShapeGroup.Blocks: return "Blocks";
            case ShapeGroup.Slopes: return "Slopes";
            case ShapeGroup.Corners: return "Corners";
            case ShapeGroup.Curves: return "Curves";
            default: return "Details";
        }
    }

    static ShipShapes()
    {
        const float r2 = 0.70710678f;
        // ---- existing lattice shapes (17..20) and the cube ----
        Add(ShipPieces.ShapeCube, "Cube", ShapeGroup.Blocks, 1f, 0f, "A full block. Every shape below fits flush against it.");
        Add(ShipPieces.ShapeSlope, "Slope", ShapeGroup.Slopes, 0.5f, 0.15f, "45° ramp: full bottom and back, sloping down toward its front. The basic hull bevel.",
            Part(Pl(0, 1, 1, 0)));
        Add(ShipPieces.ShapeHalf, "Half", ShapeGroup.Blocks, 0.5f, 0f, "Half-height slab (bottom half). Pairs with the Low slope.",
            Part(Pl(0, 1, 0, 0)));
        Add(ShipPieces.ShapeCorner, "Corner", ShapeGroup.Corners, 1f / 6f, 0.15f, "Outer corner tetrahedron where three 45° slopes meet (a fully bevelled box corner).",
            Part(Pl(1, 1, 1, -0.5f)));
        Add(ShipPieces.ShapeInnerCorner, "Inner corner", ShapeGroup.Corners, 5f / 6f, 0.15f, "A cube with one corner cut at 45°: fills the inside corner of three slopes.",
            Part(Pl(1, 1, 1, 0.5f)));
        // ---- new blocks ----
        Add(Quarter, "Quarter", ShapeGroup.Blocks, 0.25f, 0f, "Quarter block (half height, half width): ledges, rails and steps.",
            Part(Pl(0, 1, 0, 0), Pl(1, 0, 0, 0)));
        Add(Panel, "Panel", ShapeGroup.Blocks, 0.2f, 0f, "Thin plate along the bottom face: light skins, decks and fins.",
            Part(Pl(0, 1, 0, -0.3f)));
        var truss = Add(Truss, "Truss", ShapeGroup.Details, 0.25f, 0f, "Open frame of bars along the cube's edges: light structure you can see through.");
        truss.truss = true;
        // ---- slopes ----
        Add(LowSlope, "Low slope", ShapeGroup.Slopes, 0.25f, 0.10f, "Half-height wedge (1:2). Its back meets a Half block; put a Long slope behind it for a two-cell 1:2 ramp.",
            Part(Pl(0, 1, 0.5f, -0.25f)));
        Add(LongSlope, "Long slope", ShapeGroup.Slopes, 0.75f, 0.10f, "Upper half of a two-cell 1:2 ramp: full back, half-height front (meets a Low slope).",
            Part(Pl(0, 1, 0.5f, 0.25f)));
        Add(SteepBase, "Steep base", ShapeGroup.Slopes, 0.75f, 0.15f, "Lower cell of a two-cell steep (2:1) face: full bottom, half-depth top.",
            Part(Pl(0, 0.5f, 1, 0.25f)));
        Add(SteepTip, "Steep tip", ShapeGroup.Slopes, 0.25f, 0.15f, "Upper cell of a two-cell steep (2:1) face; sits on a Steep base.",
            Part(Pl(0, 0.5f, 1, -0.25f)));
        // ---- corners (45° and 1:2) ----
        Add(Hip, "Hip", ShapeGroup.Corners, 1f / 3f, 0.15f, "Outer corner where two 45° slopes meet (a roof hip): continues both slopes exactly.",
            Part(Pl(0, 1, 1, 0), Pl(1, 1, 0, 0)));
        Add(Valley, "Valley", ShapeGroup.Corners, 2f / 3f, 0.15f, "Inner corner where two 45° slopes meet (a roof valley).",
            Part(Pl(0, 1, 1, 0), Inner(-1, 0, 1)), Part(Pl(1, 1, 0, 0), Inner(1, 0, -1)));
        Add(LowHip, "Low hip", ShapeGroup.Corners, 1f / 6f, 0.10f, "Outer corner of two Low slopes (the outer cell of a 1:2 hip).",
            Part(Pl(0, 1, 0.5f, -0.25f), Pl(0.5f, 1, 0, -0.25f)));
        Add(LongHip, "Long hip", ShapeGroup.Corners, 2f / 3f, 0.10f, "Outer corner of two Long slopes (the inner cell of a 1:2 hip).",
            Part(Pl(0, 1, 0.5f, 0.25f), Pl(0.5f, 1, 0, 0.25f)));
        Add(LowValley, "Low valley", ShapeGroup.Corners, 1f / 3f, 0.10f, "Inner corner of two Low slopes.",
            Part(Pl(0, 1, 0.5f, -0.25f), Inner(-1, 0, 1)), Part(Pl(0.5f, 1, 0, -0.25f), Inner(1, 0, -1)));
        Add(LongValley, "Long valley", ShapeGroup.Corners, 5f / 6f, 0.10f, "Inner corner of two Long slopes.",
            Part(Pl(0, 1, 0.5f, 0.25f), Inner(-1, 0, 1)), Part(Pl(0.5f, 1, 0, 0.25f), Inner(1, 0, -1)));
        // ---- bevels ----
        Add(Bevel, "Bevel", ShapeGroup.Details, 0.875f, 0.05f, "A cube with one edge chamfered at 45° (half a cell): a crisp bevelled hull edge.",
            Part(Pl(0, 1, 1, 0.5f)));
        Add(BevelCorner, "Bevel corner", ShapeGroup.Details, 0.79f, 0.05f, "Two chamfered edges meeting: the corner of a box bevelled along its top edges.",
            Part(Pl(0, 1, 1, 0.5f), Pl(1, 1, 0, 0.5f)));
        Add(BevelTip, "Bevel tip", ShapeGroup.Details, 0.73f, 0.05f, "Three chamfered edges meeting: the corner of a box bevelled on every edge.",
            Part(Pl(0, 1, 1, 0.5f), Pl(1, 1, 0, 0.5f), Pl(1, 0, 1, 0.5f)));
        // ---- curves (radius-1 quarter cylinders about a cell edge, tangent at 22.5° / 45° / 67.5°) ----
        Add(CurvedSlope, "Curved slope", ShapeGroup.Curves, 0.79f, 0.10f, "Quarter-round edge: a curved hull shoulder, full bottom and back.",
            Part(Cyl(0)));
        Add(RoundCorner, "Round corner", ShapeGroup.Curves, 0.68f, 0.10f, "Outer corner where two Curved slopes meet.",
            Part(Join(Cyl(0), Cyl(2))));
        Add(RoundValley, "Round valley", ShapeGroup.Curves, 0.91f, 0.10f, "Inner (curved) corner where two Curved slopes meet.",
            Part(Join(Cyl(0), new[] { Inner(-1, 0, 1) })), Part(Join(Cyl(2), new[] { Inner(1, 0, -1) })));
        Add(Dome, "Dome corner", ShapeGroup.Curves, 0.60f, 0.10f, "Rounded box corner where three curved edges meet.",
            Part(Join(Join(Cyl(0), Cyl(2)), Cyl(1))));
        var cyl = new List<ShapePlane>();
        for (int k = 0; k < 12; k++)
        {
            float a = k * 30f * Mathf.Deg2Rad;
            cyl.Add(Smooth(Pl(Mathf.Cos(a), Mathf.Sin(a), 0, 0.5f), Vector3.zero, Vector3.forward, 0f));
        }
        Add(Cylinder, "Cylinder", ShapeGroup.Curves, 0.80f, 0.05f, "A round tube along its forward axis: booms, round hulls, barrels. Ends meet flush.",
            cyl.ToArray());
        var cone = new List<ShapePlane>();
        for (int k = 0; k < 12; k++)
        {
            float a = k * 30f * Mathf.Deg2Rad;
            cone.Add(Smooth(Pl(Mathf.Cos(a), Mathf.Sin(a), 0.5f, 0.25f), Vector3.zero, Vector3.forward, 0.5f));
        }
        Add(Cone, "Cone", ShapeGroup.Curves, 0.27f, 0.15f, "A cone tapering to a point at its front: nose tips, spikes, sensor masts. Its base matches a Cylinder end.",
            cone.ToArray());
        // ---- details ----
        Add(AngledPlate, "Angled plate", ShapeGroup.Details, 0.21f, 0.15f, "A thin plate along the cube's diagonal: angled armour panels, fins, vanes.",
            Part(Pl(0, 1, 1, 0.075f / r2), Pl(0, -1, -1, 0.075f / r2)));
        Add(Pyramid, "Pyramid", ShapeGroup.Details, 1f / 3f, 0.15f, "Square pyramid, base down, point up: spikes, nose tips, crystal points.",
            Part(Pl(2, 1, 0, 0.5f), Pl(-2, 1, 0, 0.5f), Pl(0, 1, 2, 0.5f), Pl(0, 1, -2, 0.5f)));
        Add(Prow, "Prow", ShapeGroup.Slopes, 0.5f, 0.15f, "Wedge nose narrowing to a vertical knife edge at its front (turn it for a leading edge).",
            Part(Pl(2, 0, 1, 0.5f), Pl(-2, 0, 1, 0.5f)));

        // ---- the v3 plan shapes 1..16 (ShipPieceKit's planes before 2026-12-14, corner yaw baked in) ----
        for (byte s = 1; s <= 16; s++)
        {
            int yaw = (s - 1) % 4;
            var planes = new List<ShapePlane>();
            if (s <= 4) planes.Add(Pl(1, 0, 1, 0));
            else if (s <= 8)
                for (int k = 1; k <= 3; k++)
                {
                    float a = k * 22.5f * Mathf.Deg2Rad, ca = Mathf.Cos(a), sa = Mathf.Sin(a);
                    planes.Add(Smooth(Pl(ca, 0, sa, 1f - 0.5f * ca - 0.5f * sa), new Vector3(-0.5f, 0f, -0.5f), Vector3.up, 0f));
                }
            else
            {
                // Wedges keep their long axis along the keel (doc §2.1): the corner flips the cut, it does not turn it.
                int corner = (s - 9) % 4;
                float fx = corner == 2 || corner == 3 ? -1f : 1f, fz = corner == 1 || corner == 2 ? -1f : 1f;
                planes.Add(Pl(fx, 0, 0.5f * fz, s <= 12 ? -0.25f : 0.25f));
                yaw = 0;
            }
            for (int i = 0; i < planes.Count; i++) planes[i] = YawPlane(planes[i], yaw);
            string nm = s <= 4 ? "Prism" : s <= 8 ? "Round" : "Wedge";
            string blurb = s <= 4 ? "Upright 45° wedge: the slope with its edge vertical, cutting a plan corner off."
                         : s <= 8 ? "Upright quarter-round: rounds a plan corner (a vertical curved edge)."
                         : "Plan wedge (2:1) along the keel.";
            Add(s, nm, s <= 4 ? ShapeGroup.Slopes : s <= 8 ? ShapeGroup.Curves : ShapeGroup.Slopes,
                s <= 4 ? 0.5f : s <= 8 ? 0.785f : s <= 12 ? 0.25f : 0.75f, s <= 8 ? 0.10f : 0.10f, blurb, planes.ToArray());
        }
    }

    // ---- builders ----
    static ShapePlane Pl(float x, float y, float z, float d)
    {
        var n = new Vector3(x, y, z);
        float m = n.magnitude;
        return new ShapePlane { n = n / m, d = d / m };
    }

    static ShapePlane Inner(float x, float y, float z) { var p = Pl(x, y, z, 0f); p.inner = true; return p; }

    static ShapePlane Smooth(ShapePlane p, Vector3 c, Vector3 a, float k) { p.smooth = true; p.c = c; p.a = a; p.k = k; return p; }

    static ShapePlane[] Part(params ShapePlane[] planes) => planes;

    static ShapePlane[] Join(ShapePlane[] a, ShapePlane[] b)
    {
        var r = new ShapePlane[a.Length + b.Length];
        a.CopyTo(r, 0); b.CopyTo(r, a.Length);
        return r;
    }

    /// The radius-1 quarter cylinder about the cell edge at local (-0.5, -0.5) of the two axes other than
    /// `axis` (0 = along x: the curved slope facing up + forward; 1 = along y: upright; 2 = along z: facing up + right).
    static ShapePlane[] Cyl(int axis)
    {
        var r = new ShapePlane[3];
        for (int k = 1; k <= 3; k++)
        {
            float t = k * 22.5f * Mathf.Deg2Rad, c = Mathf.Cos(t), s = Mathf.Sin(t);
            float d = 1f - 0.5f * c - 0.5f * s;
            if (axis == 0) r[k - 1] = Smooth(Pl(0, s, c, d), new Vector3(0f, -0.5f, -0.5f), Vector3.right, 0f);
            else if (axis == 2) r[k - 1] = Smooth(Pl(c, s, 0, d), new Vector3(-0.5f, -0.5f, 0f), Vector3.forward, 0f);
            else r[k - 1] = Smooth(Pl(c, 0, s, d), new Vector3(-0.5f, 0f, -0.5f), Vector3.up, 0f);
        }
        return r;
    }

    /// A plane turned `q` quarter turns about +y the way Rot3.Euler(0, 90q, 0) turns a point.
    static ShapePlane YawPlane(ShapePlane p, int q)
    {
        for (int i = 0; i < q; i++) { p.n = Yaw90(p.n); p.c = Yaw90(p.c); p.a = Yaw90(p.a); }
        return p;
    }

    static Vector3 Yaw90(Vector3 v) => new Vector3(v.z, v.y, -v.x);

    static ShapeInfo Add(byte id, string name, ShapeGroup g, float vol, float bonus, string blurb, params ShapePlane[][] parts)
    {
        var i = new ShapeInfo { id = id, name = name, group = g, volume = vol, slopeBonus = bonus, blurb = blurb, parts = parts };
        infos[id] = i;
        return i;
    }

    // ---- queries ----
    /// The shape's description (null for an unknown code).
    public static ShapeInfo Info(byte s) => s < infos.Length ? infos[s] : null;

    public static bool Known(byte s) => s < infos.Length && infos[s] != null;

    public static string Name(byte s) { var i = Info(s); return i != null ? i.name : "Cube"; }

    public static float Volume(byte s) { var i = Info(s); return i != null ? i.volume : 1f; }

    /// Effective armour of a plate of this shape, as a share of a cube's: its volume × (1 + its slope bonus).
    /// 2026-12-14 hull shapes: an angled face makes a round travel through more plate (line-of-sight thickness),
    /// so a sloped plate gives a little more armour than its metal alone: 45° slopes / corners / prows / cones
    /// +15%, 1:2 slopes and curves +10%, chamfers and cylinders +5%, flat blocks 0. Kept modest on purpose: a
    /// 45° slope is half a cube's metal for 57.5% of its armour, never more armour than a cube.
    public static float ArmourFactor(byte s) { var i = Info(s); return i != null ? Mathf.Min(1f, i.volume * (1f + i.slopeBonus)) : 1f; }

    /// Does the shape fill the cell at local point p (mesh frame: +x starboard, +y up, +z forward, cube ±0.5)?
    public static bool Contains(byte s, Vector3 p)
    {
        const float eps = 1e-4f;
        if (Mathf.Abs(p.x) > 0.5f + eps || Mathf.Abs(p.y) > 0.5f + eps || Mathf.Abs(p.z) > 0.5f + eps) return false;
        var info = Info(s);
        if (info == null || s == 0) return true;
        if (info.truss)
        {
            int near = 0;
            if (Mathf.Abs(p.x) >= 0.4f) near++;
            if (Mathf.Abs(p.y) >= 0.4f) near++;
            if (Mathf.Abs(p.z) >= 0.4f) near++;
            return near >= 2;
        }
        foreach (var part in info.parts)
        {
            bool inside = true;
            foreach (var pl in part)
                if (Vector3.Dot(pl.n, p) > pl.d + eps) { inside = false; break; }
            if (inside) return true;
        }
        return false;
    }

    /// The surface normal at a point on the shape's surface (local frame), for icons: the cut plane or cube face
    /// the point lies on (the one it is closest to).
    public static Vector3 NormalAt(byte s, Vector3 p)
    {
        Vector3 best = Vector3.up;
        float bestGap = float.MaxValue;
        void Try(Vector3 n, float gap) { if (gap < bestGap) { bestGap = gap; best = n; } }
        Try(p.x > 0f ? Vector3.right : Vector3.left, 0.5f - Mathf.Abs(p.x));
        Try(p.y > 0f ? Vector3.up : Vector3.down, 0.5f - Mathf.Abs(p.y));
        Try(p.z > 0f ? Vector3.forward : Vector3.back, 0.5f - Mathf.Abs(p.z));
        var info = Info(s);
        if (info != null && info.parts != null)
            foreach (var part in info.parts)
                foreach (var pl in part)
                {
                    if (pl.inner) continue;
                    float gap = Mathf.Abs(pl.d - Vector3.Dot(pl.n, p));
                    if (gap < bestGap) { bestGap = gap; best = pl.smooth ? SmoothNormal(pl, p) : pl.n; }
                }
        return best;
    }

    /// The vertex normal of a curved plane at p (radial from its axis; cones tilt toward the axis by k).
    public static Vector3 SmoothNormal(ShapePlane pl, Vector3 p)
    {
        if (!pl.smooth) return pl.n;
        Vector3 q = p - pl.c;
        Vector3 rad = q - Vector3.Dot(q, pl.a) * pl.a;
        if (rad.sqrMagnitude < 1e-6f) return pl.n;
        Vector3 n = rad.normalized + pl.k * pl.a;
        n.Normalize();
        // keep it on the plane's side (a tangent plane can never face away from its own normal)
        return Vector3.Dot(n, pl.n) > 0.2f ? n : pl.n;
    }

    // ============================================================================================
    // ORIENTATION (lattice axes: x bow, y starboard, z up)
    // ============================================================================================
    /// Lattice directions in ShipPieceKit's order: Up, Down, Bow, Stern, Starboard, Port.
    public static readonly Vector3Int[] Dirs =
    {
        new Vector3Int(0, 0, 1), new Vector3Int(0, 0, -1), new Vector3Int(1, 0, 0),
        new Vector3Int(-1, 0, 0), new Vector3Int(0, 1, 0), new Vector3Int(0, -1, 0),
    };
    public static int Opposite(int dir) => dir ^ 1;

    /// The lattice axes of a piece's local right, up and forward (right negated when the reflection flag is set).
    public static void Basis(int rot, out Vector3 right, out Vector3 up, out Vector3 fwd)
    {
        Vector3Int f = ShipPieces.Forward(rot), u = ShipPieces.Up(rot);
        fwd = f; up = u;
        right = Vector3.Cross(up, fwd);   // pure component formula (no handedness): (0,0,1) × (1,0,0) = (0,1,0) starboard
        if (ShipDesign.RotFlip(rot)) right = -right;
    }

    /// Does a piece of shape s turned by rot fill the lattice-relative point p (cell centre = 0)?
    public static bool ContainsAt(byte s, int rot, Vector3 p)
    {
        Basis(rot, out Vector3 r, out Vector3 u, out Vector3 f);
        return Contains(s, new Vector3(Vector3.Dot(p, r), Vector3.Dot(p, u), Vector3.Dot(p, f)));
    }

    sealed class Sig
    {
        public ulong occ;
        public readonly ulong[] face = new ulong[6];
        public bool Same(Sig o)
        {
            if (occ != o.occ) return false;
            for (int i = 0; i < 6; i++) if (face[i] != o.face[i]) return false;
            return true;
        }
    }

    static readonly Dictionary<int, Sig> sigs = new Dictionary<int, Sig>();
    static readonly Dictionary<byte, byte[]> orients = new Dictionary<byte, byte[]>();
    static readonly object gate = new object();

    static Sig SigOf(byte s, int rot)
    {
        int key = s * 256 + (rot & 255);
        lock (gate) { if (sigs.TryGetValue(key, out var hit)) return hit; }
        var g = new Sig();
        int bit = 0;
        for (int i = 0; i < 4; i++)
            for (int j = 0; j < 4; j++)
                for (int k = 0; k < 4; k++, bit++)
                    if (ContainsAt(s, rot, new Vector3(-0.375f + 0.25f * i, -0.375f + 0.25f * j, -0.375f + 0.25f * k))) g.occ |= 1UL << bit;
        for (int d = 0; d < 6; d++) g.face[d] = FaceSample(s, rot, d);
        lock (gate) { sigs[key] = g; }
        return g;
    }

    /// 8 × 8 samples of the cell face toward lattice direction `dir`, exactly on the face, indexed by the face's
    /// two other lattice axes in increasing order, so a cell's face and its neighbour's opposite face compare
    /// bit for bit (bit set = the shape covers that spot of the face).
    static ulong FaceSample(byte s, int rot, int dir)
    {
        Vector3Int d = Dirs[dir];
        int ax = d.x != 0 ? 0 : d.y != 0 ? 1 : 2;
        int a1 = ax == 0 ? 1 : 0, a2 = ax == 2 ? 1 : 2;
        ulong m = 0;
        int bit = 0;
        for (int i = 0; i < 8; i++)
            for (int j = 0; j < 8; j++, bit++)
            {
                var p = new Vector3(d.x * 0.5f, d.y * 0.5f, d.z * 0.5f);
                p[a1] = -0.4375f + 0.125f * i;
                p[a2] = -0.4375f + 0.125f * j;
                if (ContainsAt(s, rot, p)) m |= 1UL << bit;
            }
        return m;
    }

    public const ulong FullFace = ulong.MaxValue;

    /// The coverage of a shaped piece's face toward lattice direction `dir` (FullFace = the whole square).
    public static ulong FaceSig(byte s, int rot, int dir) => s == 0 ? FullFace : SigOf(s, rot).face[dir];

    public static int Bits(ulong v)
    {
        v = v - ((v >> 1) & 0x5555555555555555UL);
        v = (v & 0x3333333333333333UL) + ((v >> 2) & 0x3333333333333333UL);
        return (int)(unchecked(((v + (v >> 4)) & 0x0F0F0F0F0F0F0F0FUL) * 0x0101010101010101UL) >> 56);
    }

    /// Every geometrically distinct orientation of a shape (its lowest rot code each: yaw/pitch first, then
    /// roll; never the reflection flag — every shape here is its own mirror image under some rotation).
    public static byte[] Orientations(byte s)
    {
        lock (gate) { if (orients.TryGetValue(s, out var hit)) return hit; }
        var list = new List<byte>();
        var seen = new List<Sig>();
        for (int roll = 0; roll < 4; roll++)
            for (int c = 0; c < 16; c++)
            {
                byte rot = (byte)(c | (roll << ShipDesign.RotRollShift));
                var g = SigOf(s, rot);
                bool dup = false;
                foreach (var o in seen) if (o.Same(g)) { dup = true; break; }
                if (dup) continue;
                seen.Add(g); list.Add(rot);
            }
        var arr = list.ToArray();
        lock (gate) { orients[s] = arr; }
        return arr;
    }

    /// The canonical rot of a shape's orientation (the lowest code that draws the same geometry): a mirrored
    /// slope or corner loses its reflection flag, a rolled piece that needs no roll loses its roll. Codes 1..16 and
    /// the cube are returned unchanged (they mirror through their shape code / never turn).
    public static byte Canonical(byte s, int rot)
    {
        if (s <= 16 || !Known(s)) return (byte)rot;
        var g = SigOf(s, rot);
        foreach (var o in Orientations(s)) if (SigOf(s, o).Same(g)) return o;
        return (byte)rot;
    }

    // ============================================================================================
    // AUTO-ORIENT and BEVEL (main thread: read a design)
    // ============================================================================================
    /// The coverage of `n`'s face toward lattice direction `dir` as a neighbour sees it: a shaped armour plate
    /// by its shape, thin structure (struts, wings) nothing, any other piece the whole face.
    public static ulong FaceToward(ShipDesignPart n, int dir)
    {
        if (n == null) return 0;
        var c = ShipComponents.Get(n.id);
        if (c != null && c.structure && ShipPieces.IsThinStructure(ShipPieces.ArchOf(c))) return 0;
        if (n.shape != 0 && Known(n.shape) && (c == null || ShipDesign.IsArmour(c))) return FaceSig(n.shape, n.rot, dir);
        return FullFace;
    }

    /// The best orientation for a new plate of shape `s` at (x, y, z): full faces against the neighbours (and
    /// flush with shaped ones), the cut faces toward open space (away from the mass of the 26 cells around it),
    /// then toward `hint` (lattice direction the cursor leans to inside the cell; zero = none), then up, then
    /// `prefer` (the brush). With no neighbour at all it returns `prefer`. `at` maps ShipDesign.CellKey to parts.
    public static byte AutoOrient(byte s, Dictionary<int, ShipDesignPart> at, int x, int y, int z, Vector3 hint, byte prefer)
    {
        if (!Known(s) || s == 0) return prefer;
        var nbFace = new ulong[6];
        var nbHas = new bool[6];
        bool any = false;
        for (int d = 0; d < 6; d++)
        {
            var v = Dirs[d];
            if (at.TryGetValue(ShipDesign.CellKey(x + v.x, y + v.y, z + v.z), out var n) && n != null)
            {
                nbHas[d] = true; any = true;
                nbFace[d] = FaceToward(n, Opposite(d));
            }
        }
        if (!any) return prefer;
        Vector3 outward = Vector3.zero;
        for (int dx = -1; dx <= 1; dx++)
            for (int dy = -1; dy <= 1; dy++)
                for (int dz = -1; dz <= 1; dz++)
                {
                    if (dx == 0 && dy == 0 && dz == 0) continue;
                    if (at.ContainsKey(ShipDesign.CellKey(x + dx, y + dy, z + dz))) outward -= new Vector3(dx, dy, dz).normalized;
                }
        if (outward.sqrMagnitude > 1e-6f) outward.Normalize();
        if (hint.sqrMagnitude > 1e-6f) hint.Normalize();
        var preferSig = SigOf(s, prefer);
        byte best = prefer;
        float bestScore = float.MinValue;
        foreach (var rot in Orientations(s))
        {
            var g = SigOf(s, rot);
            float score = 0f;
            Vector3 missing = Vector3.zero;
            for (int d = 0; d < 6; d++)
            {
                ulong mine = g.face[d];
                float fm = Bits(mine) / 64f;
                missing += (1f - fm) * (Vector3)Dirs[d];
                if (nbHas[d])
                {
                    ulong theirs = nbFace[d];
                    score += 2f * Bits(mine & theirs) / 64f - 0.5f * Bits(mine ^ theirs) / 64f;
                }
                else score -= 0.3f * fm;
            }
            if (missing.sqrMagnitude > 1e-6f)
            {
                missing.Normalize();
                score += 0.6f * Vector3.Dot(missing, outward) + 0.25f * Vector3.Dot(missing, hint) + 0.05f * missing.z;
            }
            if (g.Same(preferSig)) score += 0.02f;
            if (score > bestScore + 1e-4f) { bestScore = score; best = rot; }
        }
        return best;
    }

    // ---- surface-aware mounting (2026-12-14 rotate any part) ------------------------------------------
    /// The outward direction of a shape's cut faces in its own frame (the mean of its drawn plane normals; zero
    /// for a cube). Cached per shape.
    static readonly Dictionary<byte, Vector3> cutNormal = new Dictionary<byte, Vector3>();

    public static Vector3 CutNormal(byte s)
    {
        lock (gate)
        {
            if (cutNormal.TryGetValue(s, out var v)) return v;
            v = Vector3.zero;
            var info = Info(s);
            if (info != null && info.parts != null)
                foreach (var part in info.parts)
                    foreach (var pl in part)
                        if (!pl.inner) v += pl.n;
            if (v.sqrMagnitude > 1e-6f) v.Normalize();
            cutNormal[s] = v;
            return v;
        }
    }

    /// The face of cell (x, y, z) a SYSTEM's fitting should stand on, as a direction index (Dirs order), or -1 when
    /// every face has a neighbour. Only faces with no neighbour qualify; among them the one most in line with
    /// the local hull surface's outward normal: the cut faces of neighbouring shaped plates (a sensor beside a
    /// slope leans the slope's way) and, weakly, away from the mass of the 26 cells around it, snapped to an
    /// axis. The open top is favoured (then the belly), so a flat one-layer ship mounts on top as it always did.
    /// `at` maps ShipDesign.CellKey to parts.
    public static int MountDir(Dictionary<int, ShipDesignPart> at, int x, int y, int z)
    {
        Vector3 surf = Vector3.zero;
        for (int dx = -1; dx <= 1; dx++)
            for (int dy = -1; dy <= 1; dy++)
                for (int dz = -1; dz <= 1; dz++)
                {
                    if (dx == 0 && dy == 0 && dz == 0) continue;
                    if (!at.TryGetValue(ShipDesign.CellKey(x + dx, y + dy, z + dz), out var n) || n == null) continue;
                    surf -= 0.15f * new Vector3(dx, dy, dz).normalized;
                    if (n.shape != 0 && Known(n.shape))
                    {
                        var c = ShipComponents.Get(n.id);
                        if (c == null || ShipDesign.IsArmour(c))
                        {
                            Vector3 cn = CutNormal(n.shape);
                            Basis(n.rot, out var r, out var u, out var f);
                            surf += r * cn.x + u * cn.y + f * cn.z;
                        }
                    }
                }
        int best = -1;
        float bestScore = float.MinValue;
        for (int d = 0; d < 6; d++)
        {
            var v = Dirs[d];
            if (at.ContainsKey(ShipDesign.CellKey(x + v.x, y + v.y, z + v.z))) continue;
            float score = Vector3.Dot(surf, (Vector3)v) + (d == 0 ? 0.6f : d == 1 ? 0.3f : 0f);
            if (score > bestScore + 1e-4f) { bestScore = score; best = d; }
        }
        return best;
    }

    /// The unflagged rot (codes 0..127) whose Up is Dirs[up] and whose Forward is `fwd` when that is perpendicular to
    /// it (else ahead, else up). The lowest such code, so "up, ahead" is 0.
    public static byte RotWithUp(int up, Vector3Int fwd)
    {
        Vector3Int u = Dirs[up];
        Vector3Int[] tries = { fwd, new Vector3Int(1, 0, 0), new Vector3Int(0, 0, 1) };
        foreach (var f in tries)
        {
            if (f == Vector3Int.zero || f == u || f == -u) continue;
            for (int r = 0; r <= ShipDesign.RotMax; r++)
            {
                if (ShipDesign.RotFlip(r)) continue;
                if (ShipPieces.Up(r) == u && ShipPieces.Forward(r) == f) return (byte)r;
            }
        }
        return 0;
    }

    /// The corner shape that closes a box bevelled with `edge` (slope -> corner, bevel -> bevel tip, curved
    /// slope -> dome); 0 = none.
    public static byte CornerFor(byte edge)
    {
        switch (edge)
        {
            case ShipPieces.ShapeSlope: return ShipPieces.ShapeCorner;
            case Bevel: return BevelTip;
            case CurvedSlope: return Dome;
            default: return 0;
        }
    }

    /// Is `s` an edge shape "Bevel edges" can use?
    public static bool IsEdgeShape(byte s) => CornerFor(s) != 0;

    public struct Change { public ShipDesignPart part; public byte shape, rot; }

    /// "Bevel edges": every exposed armour / frame CUBE of `d` on an outer EDGE (exactly two open faces, at a right
    /// angle) becomes `edge`, and on an outer CORNER (three open faces, one per axis) its CornerFor, each
    /// oriented from the ORIGINAL neighbours (so the result does not depend on the order cells are visited) to
    /// meet its neighbours flush. Cubes on a thin wall (open on opposite sides) or sticking out (4+ open faces)
    /// are left alone. Returns the changes without applying them. `onlyZ` (not null) limits it to one layer.
    public static List<Change> BevelPlan(ShipDesign d, byte edge, int? onlyZ = null)
    {
        var res = new List<Change>();
        if (d == null || !IsEdgeShape(edge)) return res;
        byte corner = CornerFor(edge);
        var at = new Dictionary<int, ShipDesignPart>(d.parts.Count);
        foreach (var p in d.parts) at[ShipDesign.CellKey(p.x, p.y, p.z)] = p;
        foreach (var p in d.parts)
        {
            if (p.shape != 0) continue;
            if (onlyZ.HasValue && p.z != onlyZ.Value) continue;
            var c = ShipComponents.Get(p.id);
            if (c == null || !ShipDesign.IsArmour(c) || c.structure) continue;
            int open = 0, axes = 0, count = 0;
            bool opposite = false;
            for (int dd = 0; dd < 6; dd++)
            {
                var v = Dirs[dd];
                if (at.ContainsKey(ShipDesign.CellKey(p.x + v.x, p.y + v.y, p.z + v.z))) continue;
                open |= 1 << dd; count++;
                int ax = dd >> 1;
                if ((axes & (1 << ax)) != 0) opposite = true;
                axes |= 1 << ax;
            }
            if (opposite || (count != 2 && count != 3)) continue;
            byte s = count == 2 ? edge : corner;
            byte rot = AutoOrient(s, at, p.x, p.y, p.z, Vector3.zero, 0);
            res.Add(new Change { part = p, shape = s, rot = rot });
        }
        return res;
    }
}
