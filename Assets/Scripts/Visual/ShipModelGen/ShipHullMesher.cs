using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// SHIP HULL MESHER — stage 2's mesh, plus the mesh buffer and primitives every later stage shares.
// Pure C#: Vector3/Mathf are plain structs and math, no Unity objects, so this can run on a worker.
//
// GenMesh — vertex/normal/uv lists and FIVE triangle lists, one per material slot:
//     0 HULL   civ hull colour × panel texture (uv: explicit grid-aligned on hull faces, else box-
//              projected at the end, 0.25 per tile)
//     1 ACCENT livery / civ accent
//     2 EMIS   glowing palette colours (block hue leaned toward the civ glow)   — emissive material
//     3 MARK   painted palette colours (the 2D block art's family hue), not glowing
//     4 DARK   gunmetal (engine bells, barrels, greeble machinery) — v3, 2026-12-10
// A paint value is slot | palette << 4 (ShipBlockPalette index, 0 = the civ's own glow). Vertices
// written under a palette slot (EMIS / MARK) get uv = (−1, index); ToMesh swaps that for the palette
// texel. VertUv writes an explicit uv (the hull's panel layout, so plate seams sit on cell edges).
// Tri() orients each triangle from its vertex normals (Unity front face = Cross(b − a, c − a)), so a
// recipe never has to think about winding.
//
// MeshHull (v3 hard surface, docs/ship-design-v3.md §1) — from ShipHullLevels' exact per-cell heights:
// each cell's deck and keel is a flat region, bevel bands along its bevelled sides (the finish's
// profile; smooth finishes carry profile normals), and corner patches where two bands meet (split
// along the crease where their drops are equal) or valley rings where only the diagonal drops; then a
// wall on every cell side between the two surfaces that meet there (space: the cell's own keel to its
// deck; a neighbour: wherever one deck stands above the other or one keel hangs below). Every face
// has its own normals (hard edges) and grid-aligned uvs. Straight runs (bands, flats, constant walls)
// are merged across cells. Watertight at shared vertices (T-junctions remain where runs merge).
// HullDetail adds lit windows on tall step walls and port / starboard / stern running lights.
// Smooth / Organic / Faceted hulls (F.shell != null) are meshed by ShipHullShell instead: the same
// levels with smoothed outlines, rounded edges and coved steps.
// ============================================================================================
public sealed class GenMesh
{
    public const int Hull = 0, Accent = 1, Emis = 2, Mark = 3, Dark = 4;
    /// Material slots (submeshes) per generated mesh.
    public const int Slots = 5;
    public const int Race = ShipBlockPalette.Race;
    /// uvKind per vertex: box-projected at Pack, a palette texel (uv = (−1, index)), or explicit.
    public const byte UvBox = 0, UvPalette = 1, UvExplicit = 2;

    public readonly List<Vector3> v = new List<Vector3>();
    public readonly List<Vector3> n = new List<Vector3>();
    public readonly List<Vector2> uv = new List<Vector2>();
    public readonly List<byte> uvKind = new List<byte>();
    public readonly List<int>[] tris = { new List<int>(), new List<int>(), new List<int>(), new List<int>(), new List<int>() };
    int curPal = -1;

    public static int Paint(int slot, int pal) => slot | (pal << 4);

    /// Selects the paint for the vertices that follow; returns the slot for Tri.
    public int Use(int paint)
    {
        int slot = paint & 15;
        curPal = slot == Emis || slot == Mark ? (paint >> 4) : -1;
        return slot;
    }

    public int Vert(Vector3 p, Vector3 nrm)
    {
        v.Add(p); n.Add(nrm);
        if (curPal >= 0) { uv.Add(new Vector2(-1f, curPal)); uvKind.Add(UvPalette); }
        else { uv.Add(Vector2.zero); uvKind.Add(UvBox); }
        return v.Count - 1;
    }

    /// A vertex with an explicit uv (hull faces: the grid-aligned panel layout). Under a palette slot
    /// the palette texel still wins.
    public int VertUv(Vector3 p, Vector3 nrm, Vector2 uv0)
    {
        if (curPal >= 0) return Vert(p, nrm);
        v.Add(p); n.Add(nrm); uv.Add(uv0); uvKind.Add(UvExplicit);
        return v.Count - 1;
    }

    public void Tri(int slot, int a, int b, int c)
    {
        Vector3 pa = v[a];
        Vector3 fn = Vector3.Cross(v[b] - pa, v[c] - pa);
        Vector3 want = n[a] + n[b] + n[c];
        var list = tris[slot >= 0 && slot < Slots ? slot : Hull];
        list.Add(a);
        if (Vector3.Dot(fn, want) < 0f) { list.Add(c); list.Add(b); }
        else { list.Add(b); list.Add(c); }
    }

    public int TriCount => (tris[0].Count + tris[1].Count + tris[2].Count + tris[3].Count + tris[4].Count) / 3;

    public void Append(GenMesh o)
    {
        int b0 = v.Count;
        v.AddRange(o.v); n.AddRange(o.n); uv.AddRange(o.uv); uvKind.AddRange(o.uvKind);
        for (int k = 0; k < Slots; k++)
        {
            var src = o.tris[k];
            var dst = tris[k];
            for (int q = 0; q < src.Count; q++) dst.Add(src[q] + b0);
        }
    }

    public void SetNormal(int idx, Vector3 nrm) => n[idx] = nrm;
}

/// Unity's Quaternion.Euler(x, y, z) as a 3×3 matrix (R = Ry · Rx · Rz), by hand: Quaternion.Euler is a
/// native call and stages 1–5 must stay pure.
public struct Rot3
{
    public float m00, m01, m02, m10, m11, m12, m20, m21, m22;

    public static Rot3 Euler(float ex, float ey, float ez)
    {
        const float D = Mathf.PI / 180f;
        float cx = Mathf.Cos(ex * D), sx = Mathf.Sin(ex * D);
        float cy = Mathf.Cos(ey * D), sy = Mathf.Sin(ey * D);
        float cz = Mathf.Cos(ez * D), sz = Mathf.Sin(ez * D);
        // Ry·Rx
        float a00 = cy, a01 = sy * sx, a02 = sy * cx;
        float a10 = 0f, a11 = cx, a12 = -sx;
        float a20 = -sy, a21 = cy * sx, a22 = cy * cx;
        // ·Rz  (Rz = [[cz, −sz, 0], [sz, cz, 0], [0, 0, 1]])
        return new Rot3
        {
            m00 = a00 * cz + a01 * sz, m01 = -a00 * sz + a01 * cz, m02 = a02,
            m10 = a10 * cz + a11 * sz, m11 = -a10 * sz + a11 * cz, m12 = a12,
            m20 = a20 * cz + a21 * sz, m21 = -a20 * sz + a21 * cz, m22 = a22,
        };
    }

    public Vector3 Mul(Vector3 p) => new Vector3(
        m00 * p.x + m01 * p.y + m02 * p.z,
        m10 * p.x + m11 * p.y + m12 * p.z,
        m20 * p.x + m21 * p.y + m22 * p.z);
}

/// Position + rotation + scale for one primitive.
public struct Xf
{
    public Vector3 pos, scale;
    public Rot3 R;

    public Xf(Vector3 p) : this(p, Vector3.zero, Vector3.one) { }
    public Xf(Vector3 p, Vector3 euler) : this(p, euler, Vector3.one) { }
    public Xf(Vector3 p, Vector3 euler, Vector3 s)
    {
        pos = p; scale = s;
        R = Rot3.Euler(euler.x, euler.y, euler.z);
    }

    public Vector3 P(Vector3 q) => pos + R.Mul(new Vector3(q.x * scale.x, q.y * scale.y, q.z * scale.z));
    public Vector3 D(Vector3 nv)
    {
        Vector3 w = R.Mul(new Vector3(nv.x / scale.x, nv.y / scale.y, nv.z / scale.z));
        return Norm(w);
    }

    public static Vector3 Norm(Vector3 w)
    {
        float l = Mathf.Sqrt(w.x * w.x + w.y * w.y + w.z * w.z);
        return l > 1e-9f ? w / l : Vector3.up;
    }
}

/// The primitive set every recipe is built from (same shapes as the preview script).
public static class GenPrim
{
    static readonly Vector3[] boxN = { Vector3.right, Vector3.left, Vector3.up, Vector3.forward, Vector3.back, Vector3.down };

    public static void Box(GenMesh m, Xf xf, float sx, float sy, float sz, int paint, bool bottom = false)
    {
        int slot = m.Use(paint);
        float hx = sx * 0.5f, hy = sy * 0.5f, hz = sz * 0.5f;
        int faces = bottom ? 6 : 5;
        for (int f = 0; f < faces; f++)
        {
            Vector3 c0, c1, c2, c3;
            switch (f)
            {
                case 0: c0 = new Vector3(hx, -hy, -hz); c1 = new Vector3(hx, hy, -hz); c2 = new Vector3(hx, hy, hz); c3 = new Vector3(hx, -hy, hz); break;
                case 1: c0 = new Vector3(-hx, -hy, -hz); c1 = new Vector3(-hx, -hy, hz); c2 = new Vector3(-hx, hy, hz); c3 = new Vector3(-hx, hy, -hz); break;
                case 2: c0 = new Vector3(-hx, hy, -hz); c1 = new Vector3(-hx, hy, hz); c2 = new Vector3(hx, hy, hz); c3 = new Vector3(hx, hy, -hz); break;
                case 3: c0 = new Vector3(-hx, -hy, hz); c1 = new Vector3(hx, -hy, hz); c2 = new Vector3(hx, hy, hz); c3 = new Vector3(-hx, hy, hz); break;
                case 4: c0 = new Vector3(-hx, -hy, -hz); c1 = new Vector3(-hx, hy, -hz); c2 = new Vector3(hx, hy, -hz); c3 = new Vector3(hx, -hy, -hz); break;
                default: c0 = new Vector3(-hx, -hy, -hz); c1 = new Vector3(hx, -hy, -hz); c2 = new Vector3(hx, -hy, hz); c3 = new Vector3(-hx, -hy, hz); break;
            }
            Vector3 nw = xf.D(boxN[f]);
            int i0 = m.Vert(xf.P(c0), nw), i1 = m.Vert(xf.P(c1), nw), i2 = m.Vert(xf.P(c2), nw), i3 = m.Vert(xf.P(c3), nw);
            m.Tri(slot, i0, i1, i2); m.Tri(slot, i0, i2, i3);
        }
    }

    /// Frustum along local +Z from z = 0 (radius r0) to z = ln (radius r1).
    public static void Cyl(GenMesh m, Xf xf, float r0, float r1, float ln, int seg, int paint, bool cap0 = true, bool cap1 = true)
    {
        int slot = m.Use(paint);
        float slope = ln > 1e-6f ? (r0 - r1) / ln : 0f;
        int start = m.v.Count;
        for (int k = 0; k <= seg; k++)
        {
            float a = 2f * Mathf.PI * k / seg;
            float ca = Mathf.Cos(a), sa = Mathf.Sin(a);
            Vector3 nl = xf.D(Xf.Norm(new Vector3(ca, sa, slope)));
            m.Vert(xf.P(new Vector3(ca * r0, sa * r0, 0f)), nl);
            m.Vert(xf.P(new Vector3(ca * r1, sa * r1, ln)), nl);
        }
        for (int k = 0; k < seg; k++)
        {
            int a0 = start + k * 2, b0 = a0 + 1, a1 = a0 + 2, b1 = a0 + 3;
            m.Tri(slot, a0, a1, b1); m.Tri(slot, a0, b1, b0);
        }
        if (cap1 && r1 > 1e-4f) Disc(m, xf, r1, ln, seg, paint, 1f);
        if (cap0 && r0 > 1e-4f) Disc(m, xf, r0, 0f, seg, paint, -1f);
    }

    public static void Disc(GenMesh m, Xf xf, float r, float z, int seg, int paint, float sign)
    {
        int slot = m.Use(paint);
        Vector3 nw = xf.D(new Vector3(0f, 0f, sign));
        int c = m.Vert(xf.P(new Vector3(0f, 0f, z)), nw);
        int first = m.v.Count;
        for (int k = 0; k < seg; k++)
        {
            float a = 2f * Mathf.PI * k / seg;
            m.Vert(xf.P(new Vector3(Mathf.Cos(a) * r, Mathf.Sin(a) * r, z)), nw);
        }
        for (int k = 0; k < seg; k++) m.Tri(slot, c, first + k, first + (k + 1) % seg);
    }

    /// Sphere about the origin; hemi = the +Y half only (a dome).
    public static void Sphere(GenMesh m, Xf xf, float r, int seg, int rings, int paint, bool hemi = false)
    {
        int slot = m.Use(paint);
        int r0 = hemi ? rings / 2 : 0;
        int start = m.v.Count, stride = seg + 1;
        for (int i = r0; i <= rings; i++)
        {
            float th = Mathf.PI * i / rings;
            float y = -Mathf.Cos(th), rr = Mathf.Sin(th);
            for (int k = 0; k <= seg; k++)
            {
                float a = 2f * Mathf.PI * k / seg;
                var nv = new Vector3(Mathf.Cos(a) * rr, y, Mathf.Sin(a) * rr);
                m.Vert(xf.P(nv * r), xf.D(nv));
            }
        }
        int rows = rings - r0 + 1;
        for (int i = 0; i < rows - 1; i++)
            for (int k = 0; k < seg; k++)
            {
                int a = start + i * stride + k, b = a + 1, c = a + stride + 1, dd = a + stride;
                m.Tri(slot, a, b, c); m.Tri(slot, a, c, dd);
            }
    }

    /// Ring in the local XZ plane (axis +Y); arc < 1 draws only part of it.
    public static void Torus(GenMesh m, Xf xf, float R, float r, int segM, int segm, int paint, float arc = 1f)
    {
        int slot = m.Use(paint);
        int start = m.v.Count, stride = segm + 1;
        for (int i = 0; i <= segM; i++)
        {
            float a = 2f * Mathf.PI * arc * i / segM;
            float ca = Mathf.Cos(a), sa = Mathf.Sin(a);
            for (int k = 0; k <= segm; k++)
            {
                float b = 2f * Mathf.PI * k / segm;
                float cb = Mathf.Cos(b), sb = Mathf.Sin(b);
                m.Vert(xf.P(new Vector3((R + r * cb) * ca, r * sb, (R + r * cb) * sa)), xf.D(new Vector3(ca * cb, sb, sa * cb)));
            }
        }
        for (int i = 0; i < segM; i++)
            for (int k = 0; k < segm; k++)
            {
                int a = start + i * stride + k, b = a + stride, c = b + 1, dd = a + 1;
                m.Tri(slot, a, b, c); m.Tri(slot, a, c, dd);
            }
    }

    /// An elliptical ring lying flat at centre c (the edge of a merged shield dome).
    public static void EllipseRing(GenMesh m, Vector3 c, float rx, float rz, float r, int segM, int segm, int paint)
    {
        int slot = m.Use(paint);
        int start = m.v.Count, stride = segm + 1;
        for (int i = 0; i <= segM; i++)
        {
            float a = 2f * Mathf.PI * i / segM;
            float ca = Mathf.Cos(a), sa = Mathf.Sin(a);
            for (int k = 0; k <= segm; k++)
            {
                float b = 2f * Mathf.PI * k / segm;
                float cb = Mathf.Cos(b), sb = Mathf.Sin(b);
                m.Vert(new Vector3(c.x + (rx + r * cb) * ca, c.y + r * sb, c.z + (rz + r * cb) * sa), Xf.Norm(new Vector3(ca * cb, sb, sa * cb)));
            }
        }
        for (int i = 0; i < segM; i++)
            for (int k = 0; k < segm; k++)
            {
                int a = start + i * stride + k, b = a + stride, cc = b + 1, dd = a + 1;
                m.Tri(slot, a, b, cc); m.Tri(slot, a, cc, dd);
            }
    }

    /// Crystal: a faceted bipyramid along +Y (tip at h, lower tip at −0.35 h).
    public static void Prism(GenMesh m, Xf xf, float r, float h, int sides, int paint)
    {
        int slot = m.Use(paint);
        Vector3 cen = xf.P(new Vector3(0f, h * 0.25f, 0f));
        for (int k = 0; k < sides; k++)
        {
            float a0 = 2f * Mathf.PI * k / sides, a1 = 2f * Mathf.PI * ((k + 1) % sides) / sides;
            Vector3 pa = xf.P(new Vector3(Mathf.Cos(a0) * r, h * 0.25f, Mathf.Sin(a0) * r));
            Vector3 pb = xf.P(new Vector3(Mathf.Cos(a1) * r, h * 0.25f, Mathf.Sin(a1) * r));
            for (int t = 0; t < 2; t++)
            {
                Vector3 pc = xf.P(t == 0 ? new Vector3(0f, h, 0f) : new Vector3(0f, -h * 0.35f, 0f));
                Vector3 fn = Xf.Norm(Vector3.Cross(pb - pa, pc - pa));
                Vector3 mid = (pa + pb + pc) / 3f;
                if (Vector3.Dot(fn, mid - cen) < 0f) fn = -fn;
                int i0 = m.Vert(pa, fn), i1 = m.Vert(pb, fn), i2 = m.Vert(pc, fn);
                m.Tri(slot, i0, i1, i2);
            }
        }
    }

    /// A swept fin: profile (z 0..ln at y = 0, apex at z = ln·sweep, y = h), thickness th across X.
    public static void Fin(GenMesh m, Xf xf, float ln, float h, float th, float sweep, int paint)
    {
        int slot = m.Use(paint);
        float z0 = 0f, y0 = 0f, z1 = ln, y1 = 0f, z2 = ln * sweep, y2 = h;
        float cz = (z0 + z1 + z2) / 3f, cy = (y0 + y1 + y2) / 3f;
        for (int side = 0; side < 2; side++)
        {
            float sx = side == 0 ? th * 0.5f : -th * 0.5f;
            Vector3 nw = xf.D(new Vector3(side == 0 ? 1f : -1f, 0f, 0f));
            int i0 = m.Vert(xf.P(new Vector3(sx, y0, z0)), nw);
            int i1 = m.Vert(xf.P(new Vector3(sx, y1, z1)), nw);
            int i2 = m.Vert(xf.P(new Vector3(sx, y2, z2)), nw);
            m.Tri(slot, i0, i1, i2);
        }
        for (int e = 0; e < 3; e++)
        {
            float za = e == 0 ? z0 : e == 1 ? z1 : z2, ya = e == 0 ? y0 : e == 1 ? y1 : y2;
            float zb = e == 0 ? z1 : e == 1 ? z2 : z0, yb = e == 0 ? y1 : e == 1 ? y2 : y0;
            Vector3 en = Xf.Norm(new Vector3(0f, zb - za, -(yb - ya)));
            float mz = (za + zb) * 0.5f, my = (ya + yb) * 0.5f;
            if (en.y * (my - cy) + en.z * (mz - cz) < 0f) en = new Vector3(0f, -en.y, -en.z);
            Vector3 nw = xf.D(en);
            int i0 = m.Vert(xf.P(new Vector3(th * 0.5f, ya, za)), nw);
            int i1 = m.Vert(xf.P(new Vector3(th * 0.5f, yb, zb)), nw);
            int i2 = m.Vert(xf.P(new Vector3(-th * 0.5f, yb, zb)), nw);
            int i3 = m.Vert(xf.P(new Vector3(-th * 0.5f, ya, za)), nw);
            m.Tri(slot, i0, i1, i2); m.Tri(slot, i0, i2, i3);
        }
    }

    /// A cylinder from a to b (the struts between hull islands).
    public static void Strut(GenMesh m, Vector3 a, Vector3 b, float r, int seg, int paint)
    {
        Vector3 d = b - a;
        float ln = d.magnitude;
        if (ln < 1e-4f) return;
        float yaw = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
        float pitch = -Mathf.Asin(Mathf.Clamp(d.y / ln, -1f, 1f)) * Mathf.Rad2Deg;
        Cyl(m, new Xf(a, new Vector3(pitch, yaw, 0f)), r, r, ln, seg, paint, false, false);
    }

    /// An engine bell along local +Z: throat radius r0 at z = 0 flaring to r1 at z = ln, r(t) = r0 +
    /// (r1 − r0)·√t (rings at t = 0, 0.3, 1). Outer skin in `outer`, an inner skin (wall 8% of r1, facing
    /// in) in `inner`, the lip ring between them, and a glow disc down the throat in `glow`.
    public static void Bell(GenMesh m, Xf xf, float r0, float r1, float ln, int seg, int outer, int inner, int glow)
    {
        float wall = r1 * 0.08f;
        for (int skin = 0; skin < 2; skin++)
        {
            int slot = m.Use(skin == 0 ? outer : inner);
            float off = skin == 0 ? 0f : wall, sgn = skin == 0 ? 1f : -1f;
            for (int band = 0; band < 2; band++)
            {
                float ta = band == 0 ? 0f : 0.3f, tb = band == 0 ? 0.3f : 1f;
                float ra = Mathf.Max(0.01f, r0 + (r1 - r0) * Mathf.Sqrt(ta) - off), rb = Mathf.Max(0.01f, r0 + (r1 - r0) * Mathf.Sqrt(tb) - off);
                float za = ln * ta, zb = ln * tb;
                float slope = (ra - rb) / Mathf.Max(1e-5f, zb - za);
                int start = m.v.Count;
                for (int k = 0; k <= seg; k++)
                {
                    float a = 2f * Mathf.PI * k / seg;
                    float ca = Mathf.Cos(a), sa = Mathf.Sin(a);
                    Vector3 nl = xf.D(Xf.Norm(new Vector3(ca * sgn, sa * sgn, slope * sgn)));
                    m.Vert(xf.P(new Vector3(ca * ra, sa * ra, za)), nl);
                    m.Vert(xf.P(new Vector3(ca * rb, sa * rb, zb)), nl);
                }
                for (int k = 0; k < seg; k++)
                {
                    int a0 = start + k * 2, b0 = a0 + 1, a1 = a0 + 2, b1 = a0 + 3;
                    m.Tri(slot, a0, a1, b1); m.Tri(slot, a0, b1, b0);
                }
            }
        }
        {
            int slot = m.Use(outer);
            Vector3 nl = xf.D(new Vector3(0f, 0f, 1f));
            int start = m.v.Count;
            for (int k = 0; k <= seg; k++)
            {
                float a = 2f * Mathf.PI * k / seg;
                float ca = Mathf.Cos(a), sa = Mathf.Sin(a);
                m.Vert(xf.P(new Vector3(ca * r1, sa * r1, ln)), nl);
                m.Vert(xf.P(new Vector3(ca * (r1 - wall), sa * (r1 - wall), ln)), nl);
            }
            for (int k = 0; k < seg; k++)
            {
                int a0 = start + k * 2, b0 = a0 + 1, a1 = a0 + 2, b1 = a0 + 3;
                m.Tri(slot, a0, a1, b1); m.Tri(slot, a0, b1, b0);
            }
        }
        float rg = Mathf.Max(0.01f, r0 + (r1 - r0) * Mathf.Sqrt(0.3f) - wall) * 0.98f;
        Disc(m, xf, rg, ln * 0.3f, seg, glow, 1f);
    }
}

public static class ShipHullMesher
{
    const float UV = 0.25f;
    static readonly int[] DX = ShipHullLevels.DX, DY = ShipHullLevels.DY;
    static readonly int[] CSA = ShipHullLevels.CSA, CSB = ShipHullLevels.CSB, SC0 = ShipHullLevels.SC0, SC1 = ShipHullLevels.SC1;

    // ---- straight runs: a band strip, a flat piece or a constant wall that continues into the next
    // cell becomes one longer quad (keyed by what it is and the line it lies on).
    struct RunKey : System.IEquatable<RunKey>
    {
        public int kind, pass, s, i;
        public float line, h, p, q;
        public bool Equals(RunKey o) => kind == o.kind && pass == o.pass && s == o.s && i == o.i && line == o.line && h == o.h && p == o.p && q == o.q;
        public override bool Equals(object o) => o is RunKey k && Equals(k);
        public override int GetHashCode()
        {
            unchecked
            {
                int x = kind;
                x = x * 31 + pass; x = x * 31 + s; x = x * 31 + i;
                x = x * 31 + line.GetHashCode(); x = x * 31 + h.GetHashCode(); x = x * 31 + p.GetHashCode(); x = x * 31 + q.GetHashCode();
                return x;
            }
        }
    }

    sealed class Runs
    {
        sealed class Pending { public float a, b; public System.Action<float, float> build; }
        readonly Dictionary<RunKey, Pending> map = new Dictionary<RunKey, Pending>();

        public void Add(RunKey key, float a, float b, System.Action<float, float> build)
        {
            if (map.TryGetValue(key, out var r))
            {
                if (Mathf.Abs(r.b - a) < 1e-5f) { r.b = b; return; }
                r.build(r.a, r.b);
                r.a = a; r.b = b; r.build = build;
                return;
            }
            map[key] = new Pending { a = a, b = b, build = build };
        }

        public void Flush()
        {
            foreach (var p in map.Values) p.build(p.a, p.b);
            map.Clear();
        }
    }

    /// One convex face: a Newell normal turned toward `hint`, explicit uvs, optional per-vertex normals
    /// (smooth bevels). Degenerate faces are skipped.
    static void Face(GenMesh m, Vector3[] pts, Vector2[] uvs, Vector3 hint, Vector3[] nrms, int count = -1)
    {
        int n = count < 0 ? pts.Length : count;
        if (n < 3) return;
        Vector3 a = Vector3.zero;
        for (int i = 0; i < n; i++)
        {
            Vector3 p = pts[i], q = pts[(i + 1) % n];
            a.x += (p.y - q.y) * (p.z + q.z); a.y += (p.z - q.z) * (p.x + q.x); a.z += (p.x - q.x) * (p.y + q.y);
        }
        float area = a.magnitude;
        if (area < 1e-6f) return;
        Vector3 fn = a / area;
        if (Vector3.Dot(fn, hint) < 0f) fn = -fn;
        m.Use(GenMesh.Hull);
        int first = m.v.Count;
        for (int i = 0; i < n; i++) m.VertUv(pts[i], nrms != null ? Xf.Norm(nrms[i]) : fn, uvs[i]);
        for (int i = 1; i < n - 1; i++) m.Tri(GenMesh.Hull, first, first + i, first + i + 1);
    }

    /// Sutherland–Hodgman: keep p + q ≥ c (points (p, q, z) in corner space).
    static List<Vector3> ClipPQ(List<Vector3> poly, float c)
    {
        if (c <= 0f) return poly;
        var o = new List<Vector3>(poly.Count + 2);
        for (int i = 0; i < poly.Count; i++)
        {
            Vector3 A = poly[i], B = poly[(i + 1) % poly.Count];
            float da = A.x + A.y - c, db = B.x + B.y - c;
            if (da >= 0f) o.Add(A);
            if ((da >= 0f) != (db >= 0f)) o.Add(Vector3.Lerp(A, B, da / (da - db)));
        }
        return o;
    }

    /// The surface along side s of cell k as (t, z) points: h − max(own drop, the perpendicular bands'
    /// drops) — exactly what the cell's patch makes at that edge, so walls meet it vertex for vertex.
    static List<Vector2> SidePoly(ShipHullLevels L, int k, int s, bool top)
    {
        var f = L.fin;
        float h = top ? L.top[k] : L.bot[k], sg = top ? 1f : -1f;
        float[] W4 = top ? L.tw : L.bw, V4 = top ? L.tv : L.bv;
        float w = W4[k * 4 + s];
        int c0 = SC0[s], c1 = SC1[s];
        float fs = Feat(W4, V4, k, s, c0, w), fe = Feat(W4, V4, k, s, c1, w);
        float G = w > 0f ? w * f.rise * f.df[0] : 0f;
        float t0 = L.clip[k * 4 + c0], t1 = 1f - L.clip[k * 4 + c1];
        var ts = new List<float>(4 * f.seg + 8) { t0, t1 };
        for (int i = 0; i <= f.seg; i++) { ts.Add(fs * f.xf[i]); ts.Add(1f - fe * f.xf[i]); }
        if (G > 0f)
        {
            if (fs > 0f && fs * f.rise * f.df[0] > G) ts.Add(f.DistAt(fs, G));
            if (fe > 0f && fe * f.rise * f.df[0] > G) ts.Add(1f - f.DistAt(fe, G));
        }
        ts.Sort();
        var pts = new List<Vector2>(ts.Count);
        float last = float.NegativeInfinity;
        foreach (float t in ts)
        {
            if (t < t0 - 1e-6f || t > t1 + 1e-6f || t - last < 1e-5f) continue;
            last = t;
            float d = Mathf.Max(G, Mathf.Max(f.DropAt(fs, t), f.DropAt(fe, 1f - t)));
            pts.Add(new Vector2(t, h - sg * d));
        }
        if (pts.Count < 2) { pts.Clear(); pts.Add(new Vector2(t0, h - sg * G)); pts.Add(new Vector2(t1, h - sg * G)); return pts; }
        var o = new List<Vector2>(pts.Count) { pts[0] };
        for (int i = 1; i < pts.Count - 1; i++)
        {
            Vector2 a = o[o.Count - 1], b = pts[i], c = pts[i + 1];
            float cr = (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x);
            if (Mathf.Abs(cr) > 1e-7f) o.Add(b);
        }
        o.Add(pts[pts.Count - 1]);
        return o;
    }

    static float Feat(float[] W4, float[] V4, int k, int s, int c, float w)
    {
        int perp = CSA[c] == s ? CSB[c] : CSA[c];
        float wp = W4[k * 4 + perp];
        return wp > 0f ? wp : (w > 0f ? 0f : V4[k * 4 + c]);
    }

    static float Eval(List<Vector2> P, float t)
    {
        if (t <= P[0].x) return P[0].y;
        for (int i = 0; i < P.Count - 1; i++)
            if (t <= P[i + 1].x)
            {
                Vector2 a = P[i], b = P[i + 1];
                float d = b.x - a.x;
                return d > 1e-7f ? a.y + (b.y - a.y) * (t - a.x) / d : b.y;
            }
        return P[P.Count - 1].y;
    }

    // ------------------------------------------------------------------ MeshHull
    /// The hull from the field's levels into `m` (HULL slot, grid-aligned uvs).
    public static void MeshHull(ShipBlueprint bp, ShipField F, GenMesh m)
    {
        if (F.shell != null) { F.shell.Mesh(m); return; }
        var L = F.L;
        int W = L.W, H = L.H;
        var runs = new Runs();
        for (int pass = 0; pass < 2; pass++)
        {
            Caps(L, m, runs, pass == 0, pass);
            runs.Flush();
        }
        for (int k = 0; k < W * H; k++)
        {
            if (!L.hull[k]) continue;
            int cx = k % W, cy = k / W;
            for (int s = 0; s < 4; s++)
            {
                int j = L.At(cx + DX[s], cy + DY[s]);
                var Tk = SidePoly(L, k, s, true);
                var Bk = SidePoly(L, k, s, false);
                if (j < 0 || !L.hull[j]) { Strip(L, m, runs, k, s, Bk, Tk); continue; }
                int so = s ^ 1;
                Strip(L, m, runs, k, s, SidePoly(L, j, so, true), Tk);     // my deck stands above the neighbour's
                Strip(L, m, runs, k, s, Bk, SidePoly(L, j, so, false));    // my keel hangs below the neighbour's
            }
            PlanBevels(L, m, k);
        }
        runs.Flush();
    }

    static Vector3 P3(ShipHullLevels L, float x, float y, float z) => new Vector3(y - L.H * 0.5f, z, x - L.W * 0.5f);
    static Vector2 UvT(float x, float y) => new Vector2(x * UV, y * UV);
    static Vector3 Out3(int s) => new Vector3(DY[s], 0f, DX[s]);

    /// Deck (top) or keel caps of every hull cell.
    static void Caps(ShipHullLevels L, GenMesh m, Runs runs, bool top, int pass)
    {
        var f = L.fin;
        int W = L.W, H = L.H, n = f.seg;
        float sg = top ? 1f : -1f;
        Vector3 up = new Vector3(0f, sg, 0f);
        float[] W4 = top ? L.tw : L.bw, V4 = top ? L.tv : L.bv, HV = top ? L.top : L.bot;
        var w = new float[4]; var d = new float[4]; var cl = new float[4];
        var ys = new List<float>(8);
        for (int k = 0; k < W * H; k++)
        {
            if (!L.hull[k]) continue;
            int cx = k % W, cy = k / W;
            float h = HV[k];
            bool plain = true;
            for (int q = 0; q < 4; q++)
            {
                w[q] = W4[k * 4 + q]; d[q] = V4[k * 4 + q]; cl[q] = L.clip[k * 4 + q];
                if (w[q] != 0f || d[q] != 0f) plain = false;
            }
            if (plain)
            {
                runs.Add(new RunKey { kind = 2, pass = pass, h = h, p = cy, q = cy + 1 }, cx, cx + 1, (A, B) =>
                    Face(m, new[] { P3(L, A, cy, h), P3(L, B, cy, h), P3(L, B, cy + 1, h), P3(L, A, cy + 1, h) },
                         new[] { UvT(A, cy), UvT(B, cy), UvT(B, cy + 1), UvT(A, cy + 1) }, up, null));
                continue;
            }
            // ---- flat region: the cell minus its bands and valley squares, in horizontal slabs
            ys.Clear();
            ys.Add(w[2]); ys.Add(1f - w[3]);
            if (d[0] > 0f) ys.Add(d[0]);
            if (d[1] > 0f) ys.Add(d[1]);
            if (d[3] > 0f) ys.Add(1f - d[3]);
            if (d[2] > 0f) ys.Add(1f - d[2]);
            ys.Sort();
            bool haveRun = false;
            float r0 = 0f, r1 = 0f, r2 = 0f, r3 = 0f;
            for (int i = 0; i < ys.Count - 1; i++)
            {
                float va = Mathf.Max(ys[i], w[2]), vb = Mathf.Min(ys[i + 1], 1f - w[3]);
                if (vb - va < 1e-5f) continue;
                float mv = (va + vb) * 0.5f;
                float ul = w[0] + (d[0] > 0f && mv < d[0] ? d[0] : 0f) + (d[3] > 0f && mv > 1f - d[3] ? d[3] : 0f);
                float ur = 1f - w[1] - (d[1] > 0f && mv < d[1] ? d[1] : 0f) - (d[2] > 0f && mv > 1f - d[2] ? d[2] : 0f);
                if (ur - ul < 1e-5f)
                {
                    if (haveRun) FlatQuad(L, m, runs, pass, cx, cy, h, up, r0, r1, r2, r3);
                    haveRun = false;
                    continue;
                }
                if (haveRun && Mathf.Abs(r0 - ul) < 1e-6f && Mathf.Abs(r1 - ur) < 1e-6f && Mathf.Abs(r3 - va) < 1e-6f) r3 = vb;
                else
                {
                    if (haveRun) FlatQuad(L, m, runs, pass, cx, cy, h, up, r0, r1, r2, r3);
                    haveRun = true; r0 = ul; r1 = ur; r2 = va; r3 = vb;
                }
            }
            if (haveRun) FlatQuad(L, m, runs, pass, cx, cy, h, up, r0, r1, r2, r3);

            // ---- bands
            for (int s = 0; s < 4; s++)
            {
                float ws = w[s];
                if (ws <= 0f) continue;
                bool xs = s < 2;
                float tS = xs ? (w[2] > 0f ? w[2] : 0f) : (w[0] > 0f ? w[0] : 0f);
                float tE = xs ? 1f - (w[3] > 0f ? w[3] : 0f) : 1f - (w[1] > 0f ? w[1] : 0f);
                if (tE - tS < 1e-5f) continue;
                float bse = xs ? cy : cx, line = s == 0 ? cx : s == 1 ? cx + 1 : s == 2 ? cy : cy + 1;
                for (int i = 0; i < n; i++)
                {
                    float d0 = ws * f.xf[i], d1 = ws * f.xf[i + 1];
                    float z0 = h - sg * f.rise * ws * f.df[i], z1 = h - sg * f.rise * ws * f.df[i + 1];
                    Vector3[] nr = null;
                    if (f.smooth)
                    {
                        Vector3 na = SmoothN(f, s, i, sg), nb = SmoothN(f, s, i + 1, sg);
                        nr = new[] { na, na, nb, nb };
                    }
                    int ss = s;
                    runs.Add(new RunKey { kind = 1, pass = pass, s = s, i = i, line = line, h = h, p = ws }, bse + tS, bse + tE, (A, B) =>
                    {
                        Vector2 q0 = BandMap(ss, d0, A - bse), q1 = BandMap(ss, d0, B - bse), q2 = BandMap(ss, d1, B - bse), q3 = BandMap(ss, d1, A - bse);
                        Face(m, new[] { P3(L, cx + q0.x, cy + q0.y, z0), P3(L, cx + q1.x, cy + q1.y, z0), P3(L, cx + q2.x, cy + q2.y, z1), P3(L, cx + q3.x, cy + q3.y, z1) },
                             new[] { UvT(cx + q0.x, cy + q0.y), UvT(cx + q1.x, cy + q1.y), UvT(cx + q2.x, cy + q2.y), UvT(cx + q3.x, cy + q3.y) }, up, nr);
                    });
                }
            }

            // ---- corners
            for (int c = 0; c < 4; c++)
            {
                int sa = CSA[c], sb = CSB[c];
                float a = w[sa], b = w[sb];
                if (a > 0f && b > 0f) Crease(L, m, cx, cy, c, a, b, h, sg, cl[c], up);
                else if (d[c] > 0f) Valley(L, m, cx, cy, c, d[c], h, sg, up);
            }
        }
    }

    static Vector2 BandMap(int s, float dist, float t) =>
        s == 0 ? new Vector2(dist, t) : s == 1 ? new Vector2(1f - dist, t) : s == 2 ? new Vector2(t, dist) : new Vector2(t, 1f - dist);

    static Vector3 SmoothN(HullFinish f, int s, int i, float sg)
    {
        Vector3 o = Out3(s);
        return new Vector3(o.x * f.nh[i], sg * f.nv[i], o.z * f.nh[i]);
    }

    static Vector3 BandN(HullFinish f, int s, float wd, float x, float sg)
    {
        float u = Mathf.Clamp01(x / wd);
        int i = 0;
        while (i < f.seg - 1 && u > f.xf[i + 1]) i++;
        float t = (u - f.xf[i]) / (f.xf[i + 1] - f.xf[i]);
        float nh = Mathf.Lerp(f.nh[i], f.nh[i + 1], t), nv = Mathf.Lerp(f.nv[i], f.nv[i + 1], t);
        Vector3 o = Out3(s);
        return new Vector3(o.x * nh, sg * nv, o.z * nh);
    }

    static void FlatQuad(ShipHullLevels L, GenMesh m, Runs runs, int pass, int cx, int cy, float h, Vector3 up, float x0, float x1, float y0, float y1)
    {
        System.Action<float, float> build = (A, B) =>
            Face(m, new[] { P3(L, A, cy + y0, h), P3(L, B, cy + y0, h), P3(L, B, cy + y1, h), P3(L, A, cy + y1, h) },
                 new[] { UvT(A, cy + y0), UvT(B, cy + y0), UvT(B, cy + y1), UvT(A, cy + y1) }, up, null);
        // a piece that reaches the cell's −x or +x edge may continue into its neighbour's piece of the same rows
        if (x1 > 1f - 1e-6f || x0 < 1e-6f) runs.Add(new RunKey { kind = 2, pass = pass, h = h, p = cy + y0, q = cy + y1 }, cx + x0, cx + x1, build);
        else build(cx + x0, cx + x1);
    }

    /// Corner c whose two sides are both bevelled: the surface is h − max(dropA(p), dropB(q)), split along
    /// the crease where the two drops are equal; p / q = distance in from the x-side / y-side.
    static void Crease(ShipHullLevels L, GenMesh m, int cx, int cy, int c, float a, float b, float h, float sg, float clip, Vector3 up)
    {
        var f = L.fin;
        int n = f.seg, sa = CSA[c], sb = CSB[c];
        float GA = f.DropAt(a, 0f), GB = f.DropAt(b, 0f), dm = Mathf.Min(GA, GB);
        var ds = new List<float>(2 * n + 4) { dm, 0f };
        for (int i = 0; i <= n; i++)
        {
            float da = a * f.rise * f.df[i], db = b * f.rise * f.df[i];
            if (da < dm) ds.Add(da);
            if (db < dm) ds.Add(db);
        }
        ds.Sort((x, y) => y.CompareTo(x));
        var C = new List<Vector2>(ds.Count);
        float last = float.PositiveInfinity;
        foreach (float dd in ds)
        {
            if (last - dd < 1e-6f) continue;
            last = dd;
            C.Add(new Vector2(f.DistAt(a, dd), f.DistAt(b, dd)));
        }
        var poly = new List<Vector3>(6);
        // where one band alone reaches the corner (its drop exceeds the other band's full drop)
        if (C[0].x > 1e-6f)
        {
            var xs = Profile(f, a, C[0].x);
            for (int i = 0; i < xs.Count - 1; i++)
            {
                poly.Clear();
                poly.Add(new Vector3(xs[i], 0f, h - sg * f.DropAt(a, xs[i]))); poly.Add(new Vector3(xs[i + 1], 0f, h - sg * f.DropAt(a, xs[i + 1])));
                poly.Add(new Vector3(xs[i + 1], b, h - sg * f.DropAt(a, xs[i + 1]))); poly.Add(new Vector3(xs[i], b, h - sg * f.DropAt(a, xs[i])));
                CornerFace(L, m, cx, cy, c, poly, clip, up, sa, a, true, sg);
            }
        }
        if (C[0].y > 1e-6f)
        {
            var ys = Profile(f, b, C[0].y);
            for (int i = 0; i < ys.Count - 1; i++)
            {
                poly.Clear();
                poly.Add(new Vector3(0f, ys[i], h - sg * f.DropAt(b, ys[i]))); poly.Add(new Vector3(a, ys[i], h - sg * f.DropAt(b, ys[i])));
                poly.Add(new Vector3(a, ys[i + 1], h - sg * f.DropAt(b, ys[i + 1]))); poly.Add(new Vector3(0f, ys[i + 1], h - sg * f.DropAt(b, ys[i + 1])));
                CornerFace(L, m, cx, cy, c, poly, clip, up, sb, b, false, sg);
            }
        }
        for (int i = 0; i < C.Count - 1; i++)
        {
            Vector2 P = C[i], Q = C[i + 1];
            float zPA = h - sg * f.DropAt(a, P.x), zQA = h - sg * f.DropAt(a, Q.x);
            float zPB = h - sg * f.DropAt(b, P.y), zQB = h - sg * f.DropAt(b, Q.y);
            poly.Clear();
            poly.Add(new Vector3(P.x, P.y, zPA)); poly.Add(new Vector3(Q.x, Q.y, zQA)); poly.Add(new Vector3(Q.x, b, zQA)); poly.Add(new Vector3(P.x, b, zPA));
            CornerFace(L, m, cx, cy, c, poly, clip, up, sa, a, true, sg);
            poly.Clear();
            poly.Add(new Vector3(P.x, P.y, zPB)); poly.Add(new Vector3(a, P.y, zPB)); poly.Add(new Vector3(a, Q.y, zQB)); poly.Add(new Vector3(Q.x, Q.y, zQB));
            CornerFace(L, m, cx, cy, c, poly, clip, up, sb, b, false, sg);
        }
    }

    /// The band's profile stations below `upTo`, then upTo itself.
    static List<float> Profile(HullFinish f, float w, float upTo)
    {
        var r = new List<float>(f.seg + 2);
        for (int i = 0; i <= f.seg; i++) { float x = w * f.xf[i]; if (x < upTo) r.Add(x); }
        r.Add(upTo);
        return r;
    }

    /// Emit a corner-space polygon (p, q, z) after the plan clip; byP: the normal follows the x-side band.
    static void CornerFace(ShipHullLevels L, GenMesh m, int cx, int cy, int c, List<Vector3> poly, float clip, Vector3 up, int side, float wd, bool byP, float sg)
    {
        var pp = ClipPQ(poly, clip);
        int cnt = pp.Count;
        if (cnt < 3) return;
        var f = L.fin;
        var pts = new Vector3[cnt]; var uvs = new Vector2[cnt];
        Vector3[] nr = f.smooth ? new Vector3[cnt] : null;
        for (int i = 0; i < cnt; i++)
        {
            Vector3 p = pp[i];
            float u = c == 0 || c == 3 ? p.x : 1f - p.x, v = c == 0 || c == 1 ? p.y : 1f - p.y;
            pts[i] = P3(L, cx + u, cy + v, p.z);
            uvs[i] = UvT(cx + u, cy + v);
            if (nr != null) nr[i] = BandN(f, side, wd, byP ? p.x : p.y, sg);
        }
        Face(m, pts, uvs, up, nr);
    }

    /// Corner c with both sides unbevelled but a lower / open diagonal: an L-shaped ring per segment.
    static void Valley(ShipHullLevels L, GenMesh m, int cx, int cy, int c, float dc, float h, float sg, Vector3 up)
    {
        var f = L.fin;
        int outP = c == 0 || c == 3 ? 0 : 1, outQ = c == 0 || c == 1 ? 2 : 3;
        for (int i = 0; i < f.seg; i++)
        {
            float r0 = dc * f.xf[i], r1 = dc * f.xf[i + 1];
            float z0 = h - sg * f.rise * dc * f.df[i], z1 = h - sg * f.rise * dc * f.df[i + 1];
            Vector3[] n1 = null, n2 = null;
            if (f.smooth)
            {
                Vector3 pa = SmoothN(f, outP, i, sg), pb = SmoothN(f, outP, i + 1, sg), qa = SmoothN(f, outQ, i, sg), qb = SmoothN(f, outQ, i + 1, sg);
                n1 = new[] { pa, pb, pb, pa }; n2 = new[] { qa, qa, qb, qb };
            }
            ValleyFace(L, m, cx, cy, c, new Vector3(r0, 0f, z0), new Vector3(r1, 0f, z1), new Vector3(r1, r1, z1), new Vector3(r0, r0, z0), up, n1);
            ValleyFace(L, m, cx, cy, c, new Vector3(0f, r0, z0), new Vector3(r0, r0, z0), new Vector3(r1, r1, z1), new Vector3(0f, r1, z1), up, n2);
        }
    }

    static void ValleyFace(ShipHullLevels L, GenMesh m, int cx, int cy, int c, Vector3 a, Vector3 b, Vector3 d, Vector3 e, Vector3 up, Vector3[] nr)
    {
        var src = new[] { a, b, d, e };
        var pts = new Vector3[4]; var uvs = new Vector2[4];
        for (int i = 0; i < 4; i++)
        {
            float u = c == 0 || c == 3 ? src[i].x : 1f - src[i].x, v = c == 0 || c == 1 ? src[i].y : 1f - src[i].y;
            pts[i] = P3(L, cx + u, cy + v, src[i].z);
            uvs[i] = UvT(cx + u, cy + v);
        }
        Face(m, pts, uvs, up, nr);
    }

    // ---- walls
    static void WallFace(ShipHullLevels L, GenMesh m, int k, int s, float ta, float tb, float la, float lb, float ua, float ub)
    {
        int cx = k % L.W, cy = k / L.W;
        Vector2 A = WallPos(s, cx, cy, ta), B = WallPos(s, cx, cy, tb);
        float alA = s < 2 ? A.y : A.x, alB = s < 2 ? B.y : B.x;
        var pts = new[] { P3(L, A.x, A.y, la), P3(L, B.x, B.y, lb), P3(L, B.x, B.y, ub), P3(L, A.x, A.y, ua) };
        var uvs = new[] { new Vector2(alA * UV, la * UV), new Vector2(alB * UV, lb * UV), new Vector2(alB * UV, ub * UV), new Vector2(alA * UV, ua * UV) };
        int cnt = 4;
        if (ua - la < 1e-5f) cnt = 3;                                   // a triangle: drop the 4th vertex
        else if (ub - lb < 1e-5f) { pts[2] = pts[3]; uvs[2] = uvs[3]; cnt = 3; }
        Face(m, pts, uvs, Out3(s), null, cnt);
    }

    static Vector2 WallPos(int s, int cx, int cy, float t) =>
        s == 0 ? new Vector2(cx, cy + t) : s == 1 ? new Vector2(cx + 1, cy + t) : s == 2 ? new Vector2(cx + t, cy) : new Vector2(cx + t, cy + 1);

    /// A wall on side s of cell k wherever Hi(t) > Lo(t), over the merged breakpoints of both polylines.
    static void Strip(ShipHullLevels L, GenMesh m, Runs runs, int k, int s, List<Vector2> Lo, List<Vector2> Hi)
    {
        float t0 = Mathf.Max(Lo[0].x, Hi[0].x), t1 = Mathf.Min(Lo[Lo.Count - 1].x, Hi[Hi.Count - 1].x);
        if (t1 - t0 < 1e-5f) return;
        var ts = new List<float>(Lo.Count + Hi.Count + 2) { t0, t1 };
        foreach (var p in Lo) if (p.x > t0 && p.x < t1) ts.Add(p.x);
        foreach (var p in Hi) if (p.x > t0 && p.x < t1) ts.Add(p.x);
        ts.Sort();
        int cx = k % L.W, cy = k / L.W;
        bool xs = s < 2;
        float bse = xs ? cy : cx, line = s == 0 ? cx : s == 1 ? cx + 1 : s == 2 ? cy : cy + 1;
        for (int i = 0; i < ts.Count - 1; i++)
        {
            float ta = ts[i], tb = ts[i + 1];
            if (tb - ta < 1e-6f) continue;
            float la = Eval(Lo, ta), lb = Eval(Lo, tb), ua = Eval(Hi, ta), ub = Eval(Hi, tb);
            float da = ua - la, db = ub - lb;
            if (da <= 1e-5f && db <= 1e-5f) continue;
            if (da < -1e-5f || db < -1e-5f)                     // the surfaces cross: keep the positive part
            {
                float tc = ta + (tb - ta) * da / (da - db), zc = la + (lb - la) * (tc - ta) / (tb - ta);
                if (da > 0f) { tb = tc; lb = ub = zc; } else { ta = tc; la = ua = zc; }
            }
            if (Mathf.Abs(la - lb) < 1e-6f && Mathf.Abs(ua - ub) < 1e-6f)
            {
                float lo0 = la, hi0 = ua;
                runs.Add(new RunKey { kind = 3, s = s, line = line, p = la, q = ua }, bse + ta, bse + tb,
                    (A, B) => WallFace(L, m, k, s, A - bse, B - bse, lo0, lo0, hi0, hi0));
            }
            else WallFace(L, m, k, s, ta, tb, la, lb, ua, ub);
        }
    }

    /// The two diagonal faces of a plan-clipped corner (deck bevel down to keel bevel).
    static void PlanBevels(ShipHullLevels L, GenMesh m, int k)
    {
        var f = L.fin;
        int cx = k % L.W, cy = k / L.W;
        for (int c = 0; c < 4; c++)
        {
            float q = L.clip[k * 4 + c];
            if (q <= 0f) continue;
            int sa = CSA[c], sb = CSB[c];
            float a = L.tw[k * 4 + sa], b = L.tw[k * 4 + sb], ak = L.bw[k * 4 + sa], bk = L.bw[k * 4 + sb];
            float r = f.rise, ht = L.top[k], hb = L.bot[k];
            // (p, q, bottom z, top z) along the cut
            var cut = new[]
            {
                new Vector4(q, 0f, hb + r * bk, ht - r * b),
                new Vector4(q * 0.5f, q * 0.5f, hb + r * bk - r * q * 0.5f, ht - r * b + r * q * 0.5f),
                new Vector4(0f, q, hb + r * ak, ht - r * a),
            };
            float ox = c == 0 || c == 3 ? -1f : 1f, oy = c == 0 || c == 1 ? -1f : 1f;
            Vector3 nn = Xf.Norm(new Vector3(oy, 0f, ox));
            for (int i = 0; i < 2; i++)
            {
                Vector4 P = cut[i], Q = cut[i + 1];
                float ax = cx + (c == 0 || c == 3 ? P.x : 1f - P.x), ay = cy + (c == 0 || c == 1 ? P.y : 1f - P.y);
                float bx = cx + (c == 0 || c == 3 ? Q.x : 1f - Q.x), by = cy + (c == 0 || c == 1 ? Q.y : 1f - Q.y);
                Face(m, new[] { P3(L, ax, ay, P.z), P3(L, bx, by, Q.z), P3(L, bx, by, Q.w), P3(L, ax, ay, P.w) },
                     new[] { new Vector2((ax + ay) * UV, P.z * UV), new Vector2((bx + by) * UV, Q.z * UV), new Vector2((bx + by) * UV, Q.w * UV), new Vector2((ax + ay) * UV, P.w * UV) }, nn, null);
            }
        }
    }

    // ------------------------------------------------------------------ hull detail (hi only)
    /// Lit windows on tall step walls of frame / command / bay / sensor cells (three per side), and
    /// running lights: red on the port tip, green on the starboard tip, white astern.
    public static void HullDetail(ShipBlueprint bp, ShipField F, GenMesh m)
    {
        if (F.shell != null) { F.shell.Detail(m); return; }
        var L = F.L;
        int W = L.W, H = L.H;
        var f = L.fin;
        int glow = GenMesh.Paint(GenMesh.Emis, GenMesh.Race);
        for (int k = 0; k < W * H; k++)
        {
            if (!bp.filled[k] || L.step[k] < 1) continue;
            var fam = bp.family[k];
            if (fam != ModuleFamily.Frame && fam != ModuleFamily.Command && fam != ModuleFamily.Bay && fam != ModuleFamily.Sensor) continue;
            int cx = k % W, cy = k / W;
            for (int s = 0; s < 4; s++)
            {
                int j = L.At(cx + DX[s], cy + DY[s]);
                if (j < 0 || !L.hull[j]) continue;
                float zt = L.WallTop(k, s), zb = L.top[j], hgt = zt - zb;
                if (hgt < 0.09f) continue;
                float zc = zb + hgt * 0.5f, hh = Mathf.Min(0.05f, hgt * 0.32f) * 0.5f;
                Vector3 nn = Out3(s), o = nn * 0.006f;
                int slot = m.Use(glow);
                for (int q = 0; q < 3; q++)
                {
                    float tm = 0.22f + q * 0.28f;
                    Vector2 A = WallPos(s, cx, cy, tm - 0.07f), B = WallPos(s, cx, cy, tm + 0.07f);
                    int i0 = m.Vert(P3(L, A.x, A.y, zc - hh) + o, nn), i1 = m.Vert(P3(L, B.x, B.y, zc - hh) + o, nn);
                    int i2 = m.Vert(P3(L, B.x, B.y, zc + hh) + o, nn), i3 = m.Vert(P3(L, A.x, A.y, zc + hh) + o, nn);
                    m.Tri(slot, i0, i1, i2); m.Tri(slot, i0, i2, i3);
                }
            }
        }
        // running lights
        int port = -1, star = -1, stern = -1;
        float midY = (H - 1) * 0.5f;
        for (int k = 0; k < W * H; k++)
        {
            if (!bp.filled[k]) continue;
            int x = k % W, y = k / W;
            if (port < 0 || y < port / W || (y == port / W && x > port % W)) port = k;
            if (star < 0 || y > star / W || (y == star / W && x > star % W)) star = k;
            if (stern < 0 || x < stern % W || (x == stern % W && Mathf.Abs(y - midY) < Mathf.Abs(stern / W - midY))) stern = k;
        }
        if (port >= 0) Lamp(L, m, port, 2, ShipBlockPalette.NavRed);
        if (star >= 0) Lamp(L, m, star, 3, ShipBlockPalette.NavGreen);
        if (stern >= 0 && bp.family[stern] != ModuleFamily.Thruster) Lamp(L, m, stern, 0, ShipBlockPalette.NavWhite);
    }

    static void Lamp(ShipHullLevels L, GenMesh m, int k, int side, int pal)
    {
        int x = k % L.W, y = k / L.W;
        float z = (L.WallTop(k, side) + L.WallBot(k, side)) * 0.5f;
        float px = side == 0 ? x : side == 1 ? x + 1 : x + 0.8f, py = side == 2 ? y : side == 3 ? y + 1 : y + 0.5f;
        Vector3 p = P3(L, px, py, z) + Out3(side) * 0.02f;
        GenPrim.Box(m, new Xf(p), 0.07f, 0.05f, 0.1f, GenMesh.Paint(GenMesh.Emis, pal), true);
    }
}
