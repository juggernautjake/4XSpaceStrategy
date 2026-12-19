using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// VEGETATION MESH KIT (2026-12-18, docs/ground-warfare-design.md §3.3, stage G3 look pass).
///
/// Jacob: "really work on trees and stuff too, and grass and different terrains. Work on under water
/// plants…" and "Different kinds of rocks and plants and trees and grass and terrain." The battlefield's
/// trees were a sphere on a stick. This is the small geometry toolkit every procedural plant, rock and
/// sea creature in VegetationLibrary is built from: tapered tubes (trunks, branches, stems), lumpy
/// flat-shaded blobs (crown lobes, rocks), blades (grass, reeds, fronds), leaf cards, prisms (basalt,
/// crystals), frustum tiers (conifers) and discs (lily pads, table corals).
///
/// THE VERTEX FORMAT the Battlefield/Foliage shader reads (no textures anywhere):
///   colour.rgb   albedo. For TINTED leaves (class 1) it is a grey (0.5 = the palette colour as is) that
///                the material's leaf palette multiplies, so one mesh serves green, autumn and alien worlds.
///   colour.a     FLEX: 0 = rigid (trunk base, rocks), 1 = bends fully in the wind (the tip). ToMesh fills
///                it from height (or leaves it 0 for rigid meshes); parts can add extra flex.
///   uv0.x        class: 0 solid (bark, stone: colour as baked), 1 tinted leaf (palette, flutters, light
///                passes through), 2 fixed-colour leaf or petal (baked colour, flutters, translucent).
///   uv0.y        glow 0..1 (fungus gills, crystals, alien tips; brighter at night).
///   uv0.z        gloss 0..1 (obsidian, ice, metal, wet stems).
///   uv0.w        a random 0..1 per part (flutter phase).
/// Meshes are built once per (species, variant, LOD) and cached for the whole session.
public sealed class MeshKit
{
    public readonly List<Vector3> v = new List<Vector3>(1024);
    public readonly List<Vector3> n = new List<Vector3>(1024);
    public readonly List<Color> c = new List<Color>(1024);
    public readonly List<Vector4> uv = new List<Vector4>(1024);
    public readonly List<int> t = new List<int>(2048);
    public readonly List<float> extraFlex = new List<float>(1024);
    /// Low detail (the far LOD): fewer sides, lobes subdivided less, no small bits.
    public bool lod;
    public System.Random rng;

    public MeshKit(int seed, bool lod = false) { rng = new System.Random(seed); this.lod = lod; }

    public float R() => (float)rng.NextDouble();
    public float R(float a, float b) => a + (b - a) * (float)rng.NextDouble();
    public int Count => v.Count;

    public int Vert(Vector3 p, Vector3 nn, Color col, float cls, float glow = 0f, float gloss = 0f, float phase = -1f, float flex = 0f)
    {
        v.Add(p); n.Add(nn); c.Add(col);
        uv.Add(new Vector4(cls, glow, gloss, phase < 0f ? R() : phase));
        extraFlex.Add(flex);
        return v.Count - 1;
    }

    public void Tri(int a, int b, int d) { t.Add(a); t.Add(b); t.Add(d); }
    public void Quad(int a, int b, int d, int e) { t.Add(a); t.Add(b); t.Add(d); t.Add(a); t.Add(d); t.Add(e); }

    // ---- noise -------------------------------------------------------------------------------------

    static float Hash(int x, int y, int z)
    {
        unchecked
        {
            uint h = (uint)(x * 73856093) ^ (uint)(y * 19349663) ^ (uint)(z * 83492791);
            h ^= h >> 13; h *= 0x5bd1e995; h ^= h >> 15;
            return (h & 0xffffff) / 16777216f;
        }
    }

    /// Smooth 3D value noise, 0..1.
    public static float Noise(Vector3 p)
    {
        int ix = Mathf.FloorToInt(p.x), iy = Mathf.FloorToInt(p.y), iz = Mathf.FloorToInt(p.z);
        float fx = p.x - ix, fy = p.y - iy, fz = p.z - iz;
        fx = fx * fx * (3f - 2f * fx); fy = fy * fy * (3f - 2f * fy); fz = fz * fz * (3f - 2f * fz);
        float a = Mathf.Lerp(Hash(ix, iy, iz), Hash(ix + 1, iy, iz), fx);
        float b = Mathf.Lerp(Hash(ix, iy + 1, iz), Hash(ix + 1, iy + 1, iz), fx);
        float c0 = Mathf.Lerp(Hash(ix, iy, iz + 1), Hash(ix + 1, iy, iz + 1), fx);
        float d = Mathf.Lerp(Hash(ix, iy + 1, iz + 1), Hash(ix + 1, iy + 1, iz + 1), fx);
        return Mathf.Lerp(Mathf.Lerp(a, b, fy), Mathf.Lerp(c0, d, fy), fz);
    }

    public static float Fbm(Vector3 p) => (Noise(p) * 0.55f + Noise(p * 2.1f + new Vector3(5.2f, 1.3f, 7.7f)) * 0.3f + Noise(p * 4.3f + new Vector3(2.9f, 8.1f, 3.3f)) * 0.15f);

    // ---- icosphere ---------------------------------------------------------------------------------

    static readonly Dictionary<int, (Vector3[] p, int[] f)> spheres = new Dictionary<int, (Vector3[], int[])>();

    public static (Vector3[] p, int[] f) Icosphere(int subdiv)
    {
        subdiv = Mathf.Clamp(subdiv, 0, 3);
        if (spheres.TryGetValue(subdiv, out var have)) return have;
        float g = (1f + Mathf.Sqrt(5f)) * 0.5f;
        var p = new List<Vector3>
        {
            new Vector3(-1, g, 0), new Vector3(1, g, 0), new Vector3(-1, -g, 0), new Vector3(1, -g, 0),
            new Vector3(0, -1, g), new Vector3(0, 1, g), new Vector3(0, -1, -g), new Vector3(0, 1, -g),
            new Vector3(g, 0, -1), new Vector3(g, 0, 1), new Vector3(-g, 0, -1), new Vector3(-g, 0, 1),
        };
        for (int i = 0; i < p.Count; i++) p[i] = p[i].normalized;
        var f = new List<int>
        {
            0, 11, 5, 0, 5, 1, 0, 1, 7, 0, 7, 10, 0, 10, 11, 1, 5, 9, 5, 11, 4, 11, 10, 2, 10, 7, 6, 7, 1, 8,
            3, 9, 4, 3, 4, 2, 3, 2, 6, 3, 6, 8, 3, 8, 9, 4, 9, 5, 2, 4, 11, 6, 2, 10, 8, 6, 7, 9, 8, 1,
        };
        for (int s = 0; s < subdiv; s++)
        {
            var mid = new Dictionary<long, int>();
            int Mid(int a, int b)
            {
                long k = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
                if (mid.TryGetValue(k, out int at)) return at;
                p.Add(((p[a] + p[b]) * 0.5f).normalized);
                mid[k] = p.Count - 1;
                return p.Count - 1;
            }
            var nf = new List<int>(f.Count * 4);
            for (int i = 0; i < f.Count; i += 3)
            {
                int a = f[i], b = f[i + 1], d = f[i + 2];
                int ab = Mid(a, b), bd = Mid(b, d), da = Mid(d, a);
                nf.AddRange(new[] { a, ab, da, b, bd, ab, d, da, bd, ab, bd, da });
            }
            f = nf;
        }
        var res = (p.ToArray(), f.ToArray());
        spheres[subdiv] = res;
        return res;
    }

    // ---- shapes ------------------------------------------------------------------------------------

    /// A lumpy ellipsoid. `rough` 0 smooth .. 0.5 craggy; `flat` = faceted (one normal per face).
    /// `shade(dirOnUnitSphere, faceCentreLocal) -> colour` lets callers paint lichen, strata, moss, petals.
    public void Blob(Vector3 centre, Vector3 radii, int subdiv, float rough, int seed, Color col, float cls,
                     float glow = 0f, float gloss = 0f, bool flat = true, Quaternion? rot = null,
                     System.Func<Vector3, Vector3, Color> shade = null, float flattenBelow = -2f, float flex = 0f,
                     float terrace = 0f, float terraceStep = 0.3f, float flattenAbove = 2f)
    {
        if (lod) subdiv = Mathf.Max(0, subdiv - 1);
        var (sp, sf) = Icosphere(subdiv);
        var q = rot ?? Quaternion.identity;
        var off = new Vector3(seed * 1.37f % 97f, seed * 2.11f % 89f, seed * 0.73f % 83f);
        var pos = new Vector3[sp.Length];
        for (int i = 0; i < sp.Length; i++)
        {
            var d = sp[i];
            float k = 1f + (Fbm(d * 1.6f + off) - 0.5f) * 2f * rough;
            var lp = Vector3.Scale(d * k, radii);
            if (lp.y < flattenBelow * radii.y) lp.y = flattenBelow * radii.y + (lp.y - flattenBelow * radii.y) * 0.15f;
            if (lp.y > flattenAbove * radii.y) lp.y = flattenAbove * radii.y + (lp.y - flattenAbove * radii.y) * 0.1f;
            if (terrace > 0f) lp.y = Mathf.Lerp(lp.y, Mathf.Round(lp.y / terraceStep) * terraceStep, terrace);
            pos[i] = centre + q * lp;
        }
        float phase = R();
        if (flat)
        {
            for (int i = 0; i < sf.Length; i += 3)
            {
                Vector3 a = pos[sf[i]], b = pos[sf[i + 1]], d = pos[sf[i + 2]];
                var fn = Vector3.Cross(b - a, d - a).normalized;
                var fc = (a + b + d) / 3f;
                var cc = shade != null ? shade((sp[sf[i]] + sp[sf[i + 1]] + sp[sf[i + 2]]).normalized, fc - centre) : col;
                if (cls > 0.5f && shade == null) cc = Shade(col, fn, R());
                int ia = Vert(a, fn, cc, cls, glow, gloss, phase, flex), ib = Vert(b, fn, cc, cls, glow, gloss, phase, flex), id = Vert(d, fn, cc, cls, glow, gloss, phase, flex);
                Tri(ia, ib, id);   // front face: Cross(b - a, c - a) points out
            }
        }
        else
        {
            int b0 = v.Count;
            for (int i = 0; i < pos.Length; i++)
            {
                var nn = (q * Vector3.Scale(sp[i], new Vector3(1f / Mathf.Max(radii.x, 1e-3f), 1f / Mathf.Max(radii.y, 1e-3f), 1f / Mathf.Max(radii.z, 1e-3f)))).normalized;
                var cc = shade != null ? shade(sp[i], pos[i] - centre) : col;
                Vert(pos[i], nn, cc, cls, glow, gloss, phase, flex);
            }
            for (int i = 0; i < sf.Length; i += 3) Tri(b0 + sf[i], b0 + sf[i + 1], b0 + sf[i + 2]);
        }
    }

    /// Leaf grey for tinted foliage: brighter on top and facing out, with per-face jitter.
    public static Color Shade(Color baseGrey, Vector3 normal, float r)
    {
        float k = 0.86f + 0.16f * Mathf.Clamp01(normal.y * 0.5f + 0.5f) + (r - 0.5f) * 0.14f;
        return new Color(baseGrey.r * k, baseGrey.g * k, baseGrey.b * k, 1f);
    }

    /// A tapered tube along a polyline (trunks, branches, stems, culms). `colourAt(ring 0..1)` optional.
    public void Tube(IList<Vector3> pts, IList<float> radii, int sides, Color col, float cls = 0f, float gloss = 0f,
                     System.Func<float, float, Color> colourAt = null, bool capTop = true, float glow = 0f, float flex = 0f, float ribs = 0f)
    {
        if (lod) sides = Mathf.Max(3, sides / 2);
        int rings = pts.Count;
        if (rings < 2) return;
        Vector3 prevSide = Vector3.right;
        int start = v.Count;
        float phase = R();
        for (int i = 0; i < rings; i++)
        {
            Vector3 dir = i < rings - 1 ? pts[i + 1] - pts[i] : pts[i] - pts[i - 1];
            if (dir.sqrMagnitude < 1e-8f) dir = Vector3.up;
            dir.Normalize();
            Vector3 side = Vector3.Cross(dir, Mathf.Abs(dir.y) < 0.95f ? Vector3.up : Vector3.right).normalized;
            if (i > 0 && Vector3.Dot(side, prevSide) < 0f) side = -side;
            prevSide = side;
            Vector3 up = Vector3.Cross(side, dir);
            float t01 = i / (float)(rings - 1);
            for (int s = 0; s <= sides; s++)
            {
                float a = s / (float)sides * Mathf.PI * 2f;
                float rr = radii[i] * (1f + (ribs > 0f && (s & 1) == 1 ? -ribs : 0f));
                var o = side * Mathf.Cos(a) + up * Mathf.Sin(a);
                var cc = colourAt != null ? colourAt(t01, s / (float)sides) : col;
                Vert(pts[i] + o * rr, o, cc, cls, glow, gloss, phase, flex);
            }
        }
        int row = sides + 1;
        for (int i = 0; i < rings - 1; i++)
            for (int s = 0; s < sides; s++)
            {
                int a = start + i * row + s, b = a + 1, d = a + row, e = d + 1;
                Tri(a, d, b); Tri(b, d, e);
            }
        if (capTop && radii[rings - 1] > 0.001f)
        {
            Vector3 dir = (pts[rings - 1] - pts[rings - 2]).normalized;
            int ctr = Vert(pts[rings - 1] + dir * radii[rings - 1] * 0.3f, dir, colourAt != null ? colourAt(1f, 0f) : col, cls, glow, gloss, phase, flex);
            int baseI = start + (rings - 1) * row;
            for (int s = 0; s < sides; s++) Tri(baseI + s, ctr, baseI + s + 1);
        }
    }

    /// A curved path from `a` heading `dir0`, bending toward `pull`, as `segs + 1` points.
    public static List<Vector3> Curve(Vector3 a, Vector3 dir0, float len, Vector3 pull, float bend, int segs)
    {
        var l = new List<Vector3>(segs + 1) { a };
        var d = dir0.normalized;
        var p = a;
        for (int i = 0; i < segs; i++)
        {
            d = Vector3.Slerp(d, pull.normalized, bend / segs).normalized;
            p += d * (len / segs);
            l.Add(p);
        }
        return l;
    }

    /// A blade: a tapered strip from `root`, rising `h`, leaning along `lean` (horizontal unit) with tip
    /// droop `curve`. Colour graded root -> tip. Two-sided via the shader (Cull Off).
    public void Blade(Vector3 root, Vector3 lean, float h, float w, float curve, int segs, Color rootC, Color tipC, float cls,
                      float glow = 0f, float tipGlow = 0f, float gloss = 0f, float twist = 0f, float flex = 0f)
    {
        if (lod) segs = Mathf.Max(1, segs / 2);
        lean.y = 0f;
        if (lean.sqrMagnitude < 1e-6f) lean = Vector3.forward;
        lean.Normalize();
        var side0 = Vector3.Cross(Vector3.up, lean).normalized;
        float phase = R();
        int b0 = v.Count;
        for (int i = 0; i <= segs; i++)
        {
            float y = i / (float)segs;
            var p = root + Vector3.up * h * y * (1f - curve * 0.35f * y * y) + lean * h * curve * y * y;
            float ww = w * (1f - y * 0.9f);
            var side = Quaternion.AngleAxis(twist * y, Vector3.up) * side0;
            var nn = Vector3.Cross(side, (lean * 2f * curve * y + Vector3.up).normalized).normalized;
            var cc = Color.Lerp(rootC, tipC, y);
            float gl = Mathf.Lerp(glow, tipGlow, y * y);
            Vert(p - side * ww * 0.5f, nn, cc, cls, gl, gloss, phase, flex);
            Vert(p + side * ww * 0.5f, nn, cc, cls, gl, gloss, phase, flex);
        }
        for (int i = 0; i < segs; i++)
        {
            int a = b0 + i * 2;
            Tri(a, a + 1, a + 2); Tri(a + 1, a + 3, a + 2);
        }
    }

    /// A frond: an arched spine with leaflets either side (palms, ferns, cycads, sea fronds). `droop` how
    /// far the tip falls (0..1.5). Leaflets are a zigzag strip so the edge reads as feathered.
    public void Frond(Vector3 root, Vector3 heading, float len, float width, float rise, float droop, int segs, Color rootC, Color tipC, float cls, float glow = 0f)
    {
        if (lod) segs = Mathf.Max(3, segs / 2);
        heading.y = 0f; heading.Normalize();
        var side = Vector3.Cross(Vector3.up, heading).normalized;
        float phase = R();
        int b0 = v.Count;
        Vector3 prev = root;
        for (int i = 0; i <= segs; i++)
        {
            float x = i / (float)segs;
            // a parabola: rises, then droops
            var p = root + heading * len * x + Vector3.up * len * (rise * x - (rise + droop) * x * x);
            float ww = width * Mathf.Sin(Mathf.Min(1f, x * 1.15f + 0.05f) * Mathf.PI) * ((i & 1) == 0 ? 1f : 0.62f);
            var tan = i == 0 ? heading : (p - prev).normalized;
            var nn = Vector3.Cross(tan, side).normalized;
            var cc = Color.Lerp(rootC, tipC, x);
            float drop = 0.18f * ww;   // leaflets hang a little: a shallow V
            Vert(p - side * ww + Vector3.down * drop, nn, cc, cls, glow * x, 0f, phase);
            Vert(p, nn, cc * 0.92f, cls, glow * x, 0f, phase);
            Vert(p + side * ww + Vector3.down * drop, nn, cc, cls, glow * x, 0f, phase);
            prev = p;
        }
        for (int i = 0; i < segs; i++)
        {
            int a = b0 + i * 3, b = a + 3;
            Tri(a, b, a + 1); Tri(a + 1, b, b + 1);
            Tri(a + 1, b + 1, a + 2); Tri(a + 2, b + 1, b + 2);
        }
    }

    /// A hanging ribbon (willow strands, lianas, glowing tendrils): from `top` down `len`, drifting `drift`.
    public void Strand(Vector3 top, float len, float width, Vector3 drift, int segs, Color topC, Color tipC, float cls, float glow = 0f)
    {
        if (lod) segs = Mathf.Max(2, segs / 2);
        var side = Vector3.Cross(Vector3.up, drift.sqrMagnitude > 1e-6f ? drift.normalized : Vector3.forward).normalized;
        if (side.sqrMagnitude < 1e-6f) side = Vector3.right;
        var nn = Vector3.Cross(side, Vector3.down).normalized;
        float phase = R();
        int b0 = v.Count;
        for (int i = 0; i <= segs; i++)
        {
            float y = i / (float)segs;
            var p = top + Vector3.down * len * y + drift * y * y;
            float ww = width * (1f - 0.6f * y);
            var cc = Color.Lerp(topC, tipC, y);
            Vert(p - side * ww * 0.5f, nn, cc, cls, glow * y, 0f, phase, 0.35f * y);
            Vert(p + side * ww * 0.5f, nn, cc, cls, glow * y, 0f, phase, 0.35f * y);
        }
        for (int i = 0; i < segs; i++)
        {
            int a = b0 + i * 2;
            Tri(a, a + 1, a + 2); Tri(a + 1, a + 3, a + 2);
        }
    }

    /// A leaf card: a diamond (4 verts) at `p` pointing along `dir`, facing roughly `face`.
    public void Leaf(Vector3 p, Vector3 dir, Vector3 face, float len, float width, Color col, float cls, float glow = 0f)
    {
        dir.Normalize();
        var side = Vector3.Cross(face, dir).normalized * width * 0.5f;
        var nn = Vector3.Cross(side, dir).normalized;
        if (Vector3.Dot(nn, face) < 0f) { nn = -nn; side = -side; }
        float phase = R();
        int a = Vert(p, nn, col, cls, glow, 0f, phase);
        int b = Vert(p + dir * len * 0.45f + side, nn, col, cls, glow, 0f, phase);
        int d = Vert(p + dir * len, nn, col * 1.05f, cls, glow, 0f, phase);
        int e = Vert(p + dir * len * 0.45f - side, nn, col, cls, glow, 0f, phase);
        Tri(a, b, d); Tri(a, d, e);
    }

    /// An n-sided column standing on `bottom` (basalt, crystal, cactus barrel...), optional pointed top.
    public void Prism(Vector3 bottom, Vector3 axis, int sides, float r, float h, Color col, float rot0, float point, float gloss = 0f,
                      float glow = 0f, Color? topCol = null, float cls = 0f, float topSlant = 0f)
    {
        axis.Normalize();
        var side = Vector3.Cross(axis, Mathf.Abs(axis.y) < 0.95f ? Vector3.up : Vector3.right).normalized;
        var up = Vector3.Cross(side, axis);
        var top = bottom + axis * h;
        var tc = topCol ?? col;
        for (int s = 0; s < sides; s++)
        {
            float a0 = rot0 + s / (float)sides * Mathf.PI * 2f, a1 = rot0 + (s + 1) / (float)sides * Mathf.PI * 2f;
            var o0 = side * Mathf.Cos(a0) + up * Mathf.Sin(a0);
            var o1 = side * Mathf.Cos(a1) + up * Mathf.Sin(a1);
            float sl0 = topSlant * Mathf.Cos(a0) * r, sl1 = topSlant * Mathf.Cos(a1) * r;
            var fn = (o0 + o1).normalized;
            int a = Vert(bottom + o0 * r, fn, col, cls, glow * 0.3f, gloss);
            int b = Vert(bottom + o1 * r, fn, col, cls, glow * 0.3f, gloss);
            int d = Vert(top + o1 * r + axis * sl1, fn, col * 1.08f, cls, glow, gloss);
            int e = Vert(top + o0 * r + axis * sl0, fn, col * 1.08f, cls, glow, gloss);
            Tri(a, e, d); Tri(a, d, b);
            // top: a point, or a flat (slanted) cap
            var apex = top + axis * (point > 0f ? point : 0f);
            var tn = point > 0f ? (fn * point + axis * r).normalized : axis;
            int f0 = Vert(top + o0 * r + axis * sl0, tn, tc, cls, glow, gloss);
            int f1 = Vert(top + o1 * r + axis * sl1, tn, tc, cls, glow, gloss);
            int fa = Vert(apex, tn, tc, cls, glow, gloss);
            Tri(f0, fa, f1);
        }
    }

    /// A frustum tier (conifer layer, mushroom cap, sponge barrel): ring radius r0 at y0 to r1 at y1,
    /// edge jagged by `jag`, droop pulls the rim down. Open (no caps): two-sided in the shader.
    public void Tier(Vector3 centre, float r0, float r1, float h, int sides, float jag, Color rimC, Color topC, float cls, float glow = 0f, float droop = 0f, int seed = 0, float gloss = 0f)
    {
        if (lod) sides = Mathf.Max(5, sides * 2 / 3);
        float phase = R();
        int b0 = v.Count;
        for (int s = 0; s <= sides; s++)
        {
            float a = (s + (seed % 7) * 0.13f) / sides * Mathf.PI * 2f;
            float j = (s % sides) % 2 == 0 ? 1f + jag : 1f - jag * 0.5f;
            var o = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
            var lo = centre + o * r0 * j + Vector3.down * droop * j;
            var hi = centre + Vector3.up * h + o * r1;
            var nn = (o * h + Vector3.up * (r0 - r1)).normalized;
            Vert(lo, nn, rimC, cls, glow, gloss, phase);
            Vert(hi, nn, topC, cls, glow * 0.5f, gloss, phase);
        }
        for (int s = 0; s < sides; s++)
        {
            int a = b0 + s * 2;
            Tri(a, a + 1, a + 3); Tri(a, a + 3, a + 2);
        }
    }

    /// A flat disc (lily pad, table coral, mushroom cap underside) with optional notch, facing `up`.
    public void Disc(Vector3 centre, Vector3 up, float r, int sides, Color col, float cls, float notch = 0f, float glow = 0f, float cup = 0f, Color? rimCol = null)
    {
        up.Normalize();
        var side = Vector3.Cross(up, Mathf.Abs(up.y) < 0.95f ? Vector3.up : Vector3.right).normalized;
        var fwd = Vector3.Cross(side, up);
        float phase = R();
        int ctr = Vert(centre, up, col, cls, glow, 0f, phase);
        int b0 = v.Count;
        float start = notch * Mathf.PI;
        for (int s = 0; s <= sides; s++)
        {
            float a = start + s / (float)sides * (Mathf.PI * 2f - 2f * start);
            var o = side * Mathf.Cos(a) + fwd * Mathf.Sin(a);
            Vert(centre + o * r + up * cup * r, (up + o * cup).normalized, rimCol ?? col, cls, glow, 0f, phase);
        }
        for (int s = 0; s < sides; s++) Tri(ctr, b0 + s + 1, b0 + s);
    }

    // ---- finish ------------------------------------------------------------------------------------

    /// Fill colour alpha with flex (0 at the base .. 1 at the top, ^pow) unless `rigid`, add each vertex's
    /// extra flex, and make the mesh. Base is assumed at y = 0.
    public Mesh ToMesh(string name, bool rigid = false, float pow = 1.6f)
    {
        float top = 0.01f;
        for (int i = 0; i < v.Count; i++) top = Mathf.Max(top, v[i].y);
        var cols = new Color[c.Count];
        for (int i = 0; i < c.Count; i++)
        {
            var cc = c[i];
            float f = rigid ? 0f : Mathf.Pow(Mathf.Clamp01(v[i].y / top), pow);
            cc.a = Mathf.Clamp01(f + extraFlex[i]);
            cols[i] = cc;
        }
        var m = new Mesh { name = name, indexFormat = v.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
        m.SetVertices(v); m.SetNormals(n); m.SetColors(cols); m.SetUVs(0, uv); m.SetTriangles(t, 0);
        m.RecalculateBounds();
        m.UploadMeshData(true);
        return m;
    }

    /// The same as ToMesh but keeping the CPU copy (meshes later combined or read).
    public void Clear() { v.Clear(); n.Clear(); c.Clear(); uv.Clear(); t.Clear(); extraFlex.Clear(); }
}
