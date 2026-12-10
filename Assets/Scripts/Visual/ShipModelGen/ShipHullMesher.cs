using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// SHIP HULL MESHER — stage 2's mesh, plus the mesh buffer and primitives every later stage shares.
// Pure C#: Vector3/Mathf are plain structs and math, no Unity objects, so this can run on a worker.
//
// GenMesh — vertex/normal/uv lists and FOUR triangle lists, one per material slot:
//     0 HULL   civ hull colour × panel texture (uv box-projected at the end, 0.25 per tile)
//     1 ACCENT livery / civ accent
//     2 EMIS   glowing palette colours (block hue leaned toward the civ glow)   — emissive material
//     3 MARK   painted palette colours (the 2D block art's family hue), not glowing
// A paint value is slot | palette << 4 (ShipBlockPalette index, 16 = the civ's own glow). Vertices
// written under a palette slot get uv = (−1, index); ToMesh swaps that for the palette texel.
// Tri() orients each triangle from its vertex normals (Unity front face = Cross(b − a, c − a)), so a
// recipe never has to think about winding.
//
// MeshHull — marching squares over ShipField: a deck at the height field, a keel mirrored below
// (−top × keelRatio), and straight side walls between rim and −rim × keel along the iso line.
// Crossings are shared by grid-edge key, so the outline is watertight; flat civs get per-triangle
// normals (facets), the rest smooth area-weighted normals.
// ============================================================================================
public sealed class GenMesh
{
    public const int Hull = 0, Accent = 1, Emis = 2, Mark = 3;
    public const int Race = ShipBlockPalette.Race;

    public readonly List<Vector3> v = new List<Vector3>();
    public readonly List<Vector3> n = new List<Vector3>();
    public readonly List<Vector2> uv = new List<Vector2>();
    public readonly List<int>[] tris = { new List<int>(), new List<int>(), new List<int>(), new List<int>() };
    int curPal = -1;

    public static int Paint(int slot, int pal) => slot | (pal << 4);

    /// Selects the paint for the vertices that follow; returns the slot for Tri.
    public int Use(int paint)
    {
        int slot = paint & 15;
        curPal = slot >= Emis ? (paint >> 4) : -1;
        return slot;
    }

    public int Vert(Vector3 p, Vector3 nrm)
    {
        v.Add(p); n.Add(nrm);
        uv.Add(curPal >= 0 ? new Vector2(-1f, curPal) : Vector2.zero);
        return v.Count - 1;
    }

    public void Tri(int slot, int a, int b, int c)
    {
        Vector3 pa = v[a];
        Vector3 fn = Vector3.Cross(v[b] - pa, v[c] - pa);
        Vector3 want = n[a] + n[b] + n[c];
        var list = tris[slot & 3];
        list.Add(a);
        if (Vector3.Dot(fn, want) < 0f) { list.Add(c); list.Add(b); }
        else { list.Add(b); list.Add(c); }
    }

    public int TriCount => (tris[0].Count + tris[1].Count + tris[2].Count + tris[3].Count) / 3;

    public void Append(GenMesh o)
    {
        int b0 = v.Count;
        v.AddRange(o.v); n.AddRange(o.n); uv.AddRange(o.uv);
        for (int k = 0; k < 4; k++)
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
}

public static class ShipHullMesher
{
    struct Item { public bool edge; public int ai, aj, bi, bj; }

    /// Marching squares over the field. flatTop ≥ 0: a constant deck (the lo LOD extrusion).
    public static void MeshHull(ShipBlueprint bp, ShipField F, CivShipStyle st, GenMesh m, float flatTop = -1f)
    {
        int NI = F.NI, NJ = F.NJ;
        float t = F.t, rim = st.rim, keel = st.keelRatio;
        bool useFlatTop = flatTop >= 0f;
        bool faceted = st.flat && !useFlatTop;
        m.Use(GenMesh.Hull);
        var topIdx = new Dictionary<int, int>();
        var botIdx = new Dictionary<int, int>();
        var accTris = new List<int>();          // a, b, c, top(1/0) per entry
        var walls = new List<Vector4>();        // (xa, za, xb, zb)
        var wallIn = new List<Vector2>();       // inner centroid
        var poly = new List<Item>(8);
        var ids = new List<int>(8);
        var cs = new int[8];                    // corner (i, j) pairs
        var inn = new bool[4];

        for (int j = 0; j < NJ - 1; j++)
            for (int i = 0; i < NI - 1; i++)
            {
                cs[0] = i; cs[1] = j; cs[2] = i + 1; cs[3] = j; cs[4] = i + 1; cs[5] = j + 1; cs[6] = i; cs[7] = j + 1;
                bool any = false;
                float centre = 0f;
                for (int k = 0; k < 4; k++)
                {
                    float fv = F.f[cs[k * 2 + 1] * NI + cs[k * 2]];
                    inn[k] = fv > t; any |= inn[k]; centre += fv;
                }
                if (!any) continue;
                centre *= 0.25f;
                bool saddle = inn[0] == inn[2] && inn[1] == inn[3] && inn[0] != inn[1];
                int npolys = 0;
                for (int pass = 0; pass < 4; pass++)
                {
                    poly.Clear();
                    if (saddle && centre <= t)
                    {
                        int k = pass;
                        if (!inn[k]) continue;
                        int ka = (k + 3) % 4, kb = (k + 1) % 4;
                        poly.Add(new Item { edge = true, ai = cs[ka * 2], aj = cs[ka * 2 + 1], bi = cs[k * 2], bj = cs[k * 2 + 1] });
                        poly.Add(new Item { edge = false, ai = cs[k * 2], aj = cs[k * 2 + 1] });
                        poly.Add(new Item { edge = true, ai = cs[k * 2], aj = cs[k * 2 + 1], bi = cs[kb * 2], bj = cs[kb * 2 + 1] });
                    }
                    else
                    {
                        if (pass > 0) break;
                        for (int k = 0; k < 4; k++)
                        {
                            int k1 = (k + 1) % 4;
                            if (inn[k]) poly.Add(new Item { edge = false, ai = cs[k * 2], aj = cs[k * 2 + 1] });
                            if (inn[k] != inn[k1]) poly.Add(new Item { edge = true, ai = cs[k * 2], aj = cs[k * 2 + 1], bi = cs[k1 * 2], bj = cs[k1 * 2 + 1] });
                        }
                    }
                    npolys++;
                    for (int side = 0; side < 2; side++)
                    {
                        bool top = side == 0;
                        if (faceted)
                        {
                            for (int q = 1; q < poly.Count - 1; q++)
                            {
                                Vector3 pa = ItemPos(bp, F, poly[0], top, rim, keel, flatTop);
                                Vector3 pb = ItemPos(bp, F, poly[q], top, rim, keel, flatTop);
                                Vector3 pc = ItemPos(bp, F, poly[q + 1], top, rim, keel, flatTop);
                                Vector3 fn = Xf.Norm(Vector3.Cross(pb - pa, pc - pa));
                                if ((fn.y < 0f) == top) fn = -fn;
                                int na = m.Vert(pa, fn), nb = m.Vert(pb, fn), nc = m.Vert(pc, fn);
                                m.Tri(GenMesh.Hull, na, nb, nc);
                            }
                        }
                        else
                        {
                            ids.Clear();
                            for (int q = 0; q < poly.Count; q++) ids.Add(ItemIndex(bp, F, m, poly[q], top, top ? topIdx : botIdx, rim, keel, flatTop));
                            for (int q = 1; q < ids.Count - 1; q++) { accTris.Add(ids[0]); accTris.Add(ids[q]); accTris.Add(ids[q + 1]); accTris.Add(top ? 1 : 0); }
                        }
                    }
                    // walls between consecutive crossings
                    int L = poly.Count;
                    for (int q = 0; q < L; q++)
                    {
                        Item ia = poly[q], ib = poly[(q + 1) % L];
                        if (!ia.edge || !ib.edge) continue;
                        Vector2 a2 = CrossXZ(bp, F, ia), b2 = CrossXZ(bp, F, ib);
                        walls.Add(new Vector4(a2.x, a2.y, b2.x, b2.y));
                        float cx = 0f, cz = 0f; int cnt = 0;
                        for (int k = 0; k < 4; k++)
                        {
                            if (!inn[k]) continue;
                            cx += F.SampleX(cs[k * 2 + 1]); cz += F.SampleZ(cs[k * 2]); cnt++;
                        }
                        wallIn.Add(new Vector2(cx / cnt, cz / cnt));
                    }
                }
                if (npolys == 0) continue;
            }

        if (!faceted)
        {
            var acc = new Dictionary<int, Vector3>();
            for (int q = 0; q < accTris.Count; q += 4)
            {
                int a = accTris[q], b = accTris[q + 1], c = accTris[q + 2];
                bool top = accTris[q + 3] == 1;
                Vector3 fn = Vector3.Cross(m.v[b] - m.v[a], m.v[c] - m.v[a]);
                if ((fn.y < 0f) == top) fn = -fn;
                acc.TryGetValue(a, out Vector3 sa); acc[a] = sa + fn;
                acc.TryGetValue(b, out Vector3 sb); acc[b] = sb + fn;
                acc.TryGetValue(c, out Vector3 sc); acc[c] = sc + fn;
            }
            foreach (var kv in acc) m.SetNormal(kv.Key, Xf.Norm(kv.Value));
            for (int q = 0; q < accTris.Count; q += 4) m.Tri(GenMesh.Hull, accTris[q], accTris[q + 1], accTris[q + 2]);
        }

        float yt = rim, yb = -rim * keel;
        for (int w = 0; w < walls.Count; w++)
        {
            Vector4 e = walls[w];
            float dx = e.z - e.x, dz = e.w - e.y;
            Vector3 nrm = Xf.Norm(new Vector3(dz, 0f, -dx));
            Vector2 c = wallIn[w];
            if (nrm.x * (c.x - e.x) + nrm.z * (c.y - e.y) > 0f) nrm = new Vector3(-nrm.x, 0f, -nrm.z);
            int i0 = m.Vert(new Vector3(e.x, yt, e.y), nrm), i1 = m.Vert(new Vector3(e.z, yt, e.w), nrm);
            int i2 = m.Vert(new Vector3(e.z, yb, e.w), nrm), i3 = m.Vert(new Vector3(e.x, yb, e.y), nrm);
            m.Tri(GenMesh.Hull, i0, i1, i2); m.Tri(GenMesh.Hull, i0, i2, i3);
        }
    }

    static float Hgt(ShipField F, int i, int j, float flatTop) => flatTop >= 0f ? flatTop : F.top[j * F.NI + i];

    static Vector2 CrossXZ(ShipBlueprint bp, ShipField F, Item it)
    {
        float fa = F.f[it.aj * F.NI + it.ai], fb = F.f[it.bj * F.NI + it.bi];
        float tt = Mathf.Abs(fb - fa) > 1e-9f ? (F.t - fa) / (fb - fa) : 0.5f;
        float xa = F.SampleX(it.aj), za = F.SampleZ(it.ai), xb = F.SampleX(it.bj), zb = F.SampleZ(it.bi);
        return new Vector2(xa + (xb - xa) * tt, za + (zb - za) * tt);
    }

    static Vector3 ItemPos(ShipBlueprint bp, ShipField F, Item it, bool top, float rim, float keel, float flatTop)
    {
        if (it.edge)
        {
            Vector2 xz = CrossXZ(bp, F, it);
            return new Vector3(xz.x, top ? rim : -rim * keel, xz.y);
        }
        float h = Hgt(F, it.ai, it.aj, flatTop);
        return new Vector3(F.SampleX(it.aj), top ? h : -h * keel, F.SampleZ(it.ai));
    }

    static int ItemIndex(ShipBlueprint bp, ShipField F, GenMesh m, Item it, bool top, Dictionary<int, int> dic, float rim, float keel, float flatTop)
    {
        int key;
        if (it.edge)
        {
            int sa = it.aj * F.NI + it.ai, sb = it.bj * F.NI + it.bi;
            key = Mathf.Min(sa, sb) * 3 + 1 + (it.aj == it.bj ? 0 : 1);
        }
        else key = (it.aj * F.NI + it.ai) * 3;
        if (dic.TryGetValue(key, out int idx)) return idx;
        idx = m.Vert(ItemPos(bp, F, it, top, rim, keel, flatTop), top ? Vector3.up : Vector3.down);
        dic[key] = idx;
        return idx;
    }
}
