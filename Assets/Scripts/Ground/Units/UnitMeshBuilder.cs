using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

// ============================================================================================
// UNIT MESH BUILDER (2026-12-18, docs/battle-theatres.md §6 stage A2: ground unit models)
//
// "Please keep working on the assets and stuff for the space game. Think through the space battles and
//  ground battles..." [Jacob, 2026-12-18]
//
// The one tool every procedural ground unit is drawn with: boxes, limb segments (a box from point A to
// point B), cylinders / cones (wheels, barrels), spheres (heads, helmets, domes), all appended into ONE
// list of vertices with vertex colours, then baked into a Mesh. A transform stack (Push / Pop) lets a
// generator draw a part in its own frame.
//
// VERTEX COLOUR CONVENTION (read by Resources/Shaders/GroundUnit.shader):
//   rgb = albedo.   a = what kind of surface it is:
//     a = 0     plain paint / skin / metal
//     a = 0.5   GLOW (visors, engines, crystal cracks): emits its rgb
//     a = 1     FACTION MARK: rgb is a grey shade, multiplied by the per-instance faction tint (_Tint)
//   UnitPaint.Plain / Glow / Mark make those colours.
// ============================================================================================

/// Vertex colours in the GroundUnit shader's convention (alpha = surface kind).
public static class UnitPaint
{
    public static Color Plain(Color c) => new Color(c.r, c.g, c.b, 0f);
    public static Color Plain(float r, float g, float b) => new Color(r, g, b, 0f);
    public static Color Glow(Color c) => new Color(c.r, c.g, c.b, 0.5f);
    /// A faction-coloured surface. `shade` 0..1 scales the tint (0.66 ~ the faction colour itself).
    public static Color Mark(float shade = 0.66f) => new Color(shade, shade, shade, 1f);
    public static Color Dark(Color c, float k) => new Color(c.r * k, c.g * k, c.b * k, c.a);
}

public sealed class UnitMeshBuilder
{
    readonly List<Vector3> verts = new List<Vector3>(1024);
    readonly List<Vector3> norms = new List<Vector3>(1024);
    readonly List<Color> cols = new List<Color>(1024);
    readonly List<int> tris = new List<int>(2048);
    readonly Stack<Matrix4x4> stack = new Stack<Matrix4x4>();
    Matrix4x4 m = Matrix4x4.identity;

    /// Low detail (LOD1): fewer sides on round things; generators skip small details when set.
    public bool Low;
    public int VertexCount => verts.Count;
    public bool Empty => verts.Count == 0;
    /// The current frame (model space of the part being drawn).
    public Matrix4x4 Frame { get => m; set => m = value; }

    public UnitMeshBuilder(bool low = false) { Low = low; }

    public void Push(Vector3 pos, Quaternion rot, float scale = 1f)
    {
        stack.Push(m);
        m = m * Matrix4x4.TRS(pos, rot, Vector3.one * scale);
    }
    public void Push(Vector3 pos) => Push(pos, Quaternion.identity);
    public void Pop() { if (stack.Count > 0) m = stack.Pop(); }

    int Sides(int high) => Low ? Mathf.Max(4, high / 2) : high;

    int V(Vector3 p, Vector3 n, Color c)
    {
        verts.Add(m.MultiplyPoint3x4(p));
        norms.Add(m.MultiplyVector(n).normalized);
        cols.Add(c);
        return verts.Count - 1;
    }

    /// A flat quad a-b-c-d (clockwise seen from the front, Unity's winding).
    public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color col)
    {
        Vector3 n = Vector3.Cross(b - a, c - a);
        if (n.sqrMagnitude < 1e-12f) n = Vector3.Cross(c - a, d - a);
        n = n.normalized;
        int i = V(a, n, col); V(b, n, col); V(c, n, col); V(d, n, col);
        tris.Add(i); tris.Add(i + 1); tris.Add(i + 2);
        tris.Add(i); tris.Add(i + 2); tris.Add(i + 3);
    }

    public void Tri(Vector3 a, Vector3 b, Vector3 c, Color col)
    {
        Vector3 n = Vector3.Cross(b - a, c - a).normalized;
        int i = V(a, n, col); V(b, n, col); V(c, n, col);
        tris.Add(i); tris.Add(i + 1); tris.Add(i + 2);
    }

    /// A double-sided quad (flags, fins).
    public void Card(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color col)
    {
        Quad(a, b, c, d, col);
        Quad(d, c, b, a, col);
    }

    /// An oriented box from its 8 corners' frame: centre, three half-axes.
    void BoxAxes(Vector3 c, Vector3 ax, Vector3 ay, Vector3 az, Color col, float topScale = 1f)
    {
        // Bottom corners full size; top (along +ay) scaled by topScale in x and z (tapered boxes, hulls).
        Vector3 tx = ax * topScale, tz = az * topScale;
        Vector3 b0 = c - ax - ay - az, b1 = c + ax - ay - az, b2 = c + ax - ay + az, b3 = c - ax - ay + az;
        Vector3 t0 = c - tx + ay - tz, t1 = c + tx + ay - tz, t2 = c + tx + ay + tz, t3 = c - tx + ay + tz;
        Quad(t0, t3, t2, t1, col);   // top
        Quad(b0, b1, b2, b3, col);   // bottom
        Quad(b0, t0, t1, b1, col);   // back (-z)
        Quad(b2, t2, t3, b3, col);   // front (+z)
        Quad(b3, t3, t0, b0, col);   // left (-x)
        Quad(b1, t1, t2, b2, col);   // right (+x)
    }

    /// Axis-aligned (in the current frame) box by centre and full size, optionally rotated about its centre.
    public void Box(Vector3 centre, Vector3 size, Color col) => BoxAxes(centre, new Vector3(size.x * 0.5f, 0, 0), new Vector3(0, size.y * 0.5f, 0), new Vector3(0, 0, size.z * 0.5f), col);
    public void Box(Vector3 centre, Vector3 size, Quaternion rot, Color col)
        => BoxAxes(centre, rot * new Vector3(size.x * 0.5f, 0, 0), rot * new Vector3(0, size.y * 0.5f, 0), rot * new Vector3(0, 0, size.z * 0.5f), col);
    /// A box whose top face is `topScale` of its bottom (hull slopes, turrets).
    public void Taper(Vector3 centre, Vector3 size, float topScale, Color col)
        => BoxAxes(centre, new Vector3(size.x * 0.5f, 0, 0), new Vector3(0, size.y * 0.5f, 0), new Vector3(0, 0, size.z * 0.5f), col, topScale);

    /// A limb: a box from a to b, `w` wide (along the side axis) and `d` deep. `side` hints the width axis.
    public void Seg(Vector3 a, Vector3 b, float w, float d, Color col, Vector3 side = default)
    {
        Vector3 f = b - a;
        float len = f.magnitude;
        if (len < 1e-5f) return;
        f /= len;
        if (side == default) side = Vector3.right;
        Vector3 r = side - f * Vector3.Dot(side, f);
        if (r.sqrMagnitude < 1e-6f) r = Vector3.Cross(f, Vector3.forward);
        if (r.sqrMagnitude < 1e-6f) r = Vector3.Cross(f, Vector3.up);
        r.Normalize();
        Vector3 u = Vector3.Cross(r, f).normalized;   // (r, f, u) right-handed like (x, y, z)
        // ay = along the segment, so "top" is at b.
        BoxAxes((a + b) * 0.5f, r * (w * 0.5f), f * (len * 0.5f), u * (d * 0.5f), col);
    }

    /// A tapered limb: a box from a to b whose end at b is `endScale` of its start.
    public void SegTaper(Vector3 a, Vector3 b, float w, float d, float endScale, Color col, Vector3 side = default)
    {
        Vector3 f = b - a;
        float len = f.magnitude;
        if (len < 1e-5f) return;
        f /= len;
        if (side == default) side = Vector3.right;
        Vector3 r = side - f * Vector3.Dot(side, f);
        if (r.sqrMagnitude < 1e-6f) r = Vector3.Cross(f, Vector3.forward);
        r.Normalize();
        Vector3 u = Vector3.Cross(r, f).normalized;   // (r, f, u) right-handed like (x, y, z)
        BoxAxes((a + b) * 0.5f, r * (w * 0.5f), f * (len * 0.5f), u * (d * 0.5f), col, endScale);
    }

    /// A cylinder (or frustum: r1 at b) from a to b with `sides` sides, smooth sides, flat caps.
    public void Cyl(Vector3 a, Vector3 b, float r0, Color col, int sides = 10, float r1 = -1f, bool caps = true)
    {
        if (r1 < 0f) r1 = r0;
        sides = Sides(sides);
        Vector3 f = b - a;
        if (f.sqrMagnitude < 1e-10f) return;
        f.Normalize();
        Vector3 p = Mathf.Abs(f.y) < 0.9f ? Vector3.Cross(f, Vector3.up).normalized : Vector3.Cross(f, Vector3.right).normalized;
        Vector3 q = Vector3.Cross(f, p);
        float slope = (r0 - r1) / Mathf.Max(1e-4f, Vector3.Distance(a, b));
        int start = verts.Count;
        for (int i = 0; i <= sides; i++)
        {
            float ang = i * Mathf.PI * 2f / sides;
            Vector3 dir = p * Mathf.Cos(ang) + q * Mathf.Sin(ang);
            Vector3 n = (dir + f * slope).normalized;
            V(a + dir * r0, n, col);
            V(b + dir * r1, n, col);
        }
        for (int i = 0; i < sides; i++)
        {
            int k = start + i * 2;
            tris.Add(k); tris.Add(k + 3); tris.Add(k + 1);
            tris.Add(k); tris.Add(k + 2); tris.Add(k + 3);
        }
        if (!caps) return;
        Cap(a, -f, p, q, r0, sides, col);
        if (r1 > 1e-4f) Cap(b, f, p, q, r1, sides, col);
    }

    void Cap(Vector3 c, Vector3 n, Vector3 p, Vector3 q, float r, int sides, Color col)
    {
        int ci = V(c, n, col);
        int first = verts.Count;
        for (int i = 0; i < sides; i++)
        {
            float ang = i * Mathf.PI * 2f / sides;
            V(c + (p * Mathf.Cos(ang) + q * Mathf.Sin(ang)) * r, n, col);
        }
        bool flip = Vector3.Dot(Vector3.Cross(p, q), n) < 0f;
        for (int i = 0; i < sides; i++)
        {
            int a = first + i, b = first + (i + 1) % sides;
            tris.Add(ci);
            if (flip) { tris.Add(b); tris.Add(a); } else { tris.Add(a); tris.Add(b); }
        }
    }

    public void Cone(Vector3 bottom, Vector3 tip, float r, Color col, int sides = 8) => Cyl(bottom, tip, r, col, sides, 0f);

    /// An ellipsoid at c with radii (x, y, z) in the current frame, optionally rotated.
    public void Sphere(Vector3 c, Vector3 radii, Color col, int seg = 10, Quaternion rot = default, float bottomCut = -1f)
    {
        // (Quaternion == compares by dot product, so a default (all-zero) quaternion never equals default.)
        if (rot.x == 0f && rot.y == 0f && rot.z == 0f && rot.w == 0f) rot = Quaternion.identity;
        seg = Sides(seg);
        int rings = Mathf.Max(3, seg / 2);
        int start = verts.Count;
        // bottomCut: -1 = full sphere; 0 = a dome (upper half).
        float vMin = Mathf.Asin(Mathf.Clamp(bottomCut, -1f, 1f));
        for (int y = 0; y <= rings; y++)
        {
            float lat = Mathf.Lerp(vMin, Mathf.PI * 0.5f, y / (float)rings);
            float cy = Mathf.Sin(lat), cr = Mathf.Cos(lat);
            for (int x = 0; x <= seg; x++)
            {
                float lon = x * Mathf.PI * 2f / seg;
                Vector3 unit = new Vector3(Mathf.Cos(lon) * cr, cy, Mathf.Sin(lon) * cr);
                Vector3 pos = new Vector3(unit.x * radii.x, unit.y * radii.y, unit.z * radii.z);
                Vector3 n = new Vector3(unit.x / Mathf.Max(radii.x, 1e-4f), unit.y / Mathf.Max(radii.y, 1e-4f), unit.z / Mathf.Max(radii.z, 1e-4f)).normalized;
                V(c + rot * pos, rot * n, col);
            }
        }
        int row = seg + 1;
        for (int y = 0; y < rings; y++)
            for (int x = 0; x < seg; x++)
            {
                int a = start + y * row + x, b = a + 1, c2 = a + row, d = c2 + 1;
                tris.Add(a); tris.Add(c2); tris.Add(b);
                tris.Add(b); tris.Add(c2); tris.Add(d);
            }
        if (bottomCut > -0.99f)
        {
            // Close the cut with a flat disc.
            float lat = vMin;
            float cy = Mathf.Sin(lat), cr = Mathf.Cos(lat);
            Vector3 cc = c + rot * new Vector3(0, cy * radii.y, 0);
            Vector3 n = rot * Vector3.down;
            int ci = V(cc, n, col);
            int first = verts.Count;
            for (int x = 0; x < seg; x++)
            {
                float lon = x * Mathf.PI * 2f / seg;
                V(c + rot * new Vector3(Mathf.Cos(lon) * cr * radii.x, cy * radii.y, Mathf.Sin(lon) * cr * radii.z), n, col);
            }
            for (int x = 0; x < seg; x++) { tris.Add(ci); tris.Add(first + x); tris.Add(first + (x + 1) % seg); }
        }
    }
    public void Ball(Vector3 c, float r, Color col, int seg = 10) => Sphere(c, new Vector3(r, r, r), col, seg);

    /// Bake (and clear nothing: a builder is used once).
    public Mesh ToMesh(string name)
    {
        var mesh = new Mesh { name = name };
        if (verts.Count > 65000) mesh.indexFormat = IndexFormat.UInt32;
        mesh.SetVertices(verts);
        mesh.SetNormals(norms);
        mesh.SetColors(cols);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateBounds();
        return mesh;
    }
}
