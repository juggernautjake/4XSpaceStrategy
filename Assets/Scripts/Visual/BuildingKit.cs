using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// THE MESH KIT FOR PROCEDURAL BUILDINGS (2026-12-18).
///
/// Jacob: "We will need to work on the 3D representations of cities and utilities and stuff."
///
/// BuildingModels (the library) describes every building out of a handful of primitives: boxes, lathed
/// solids (cylinders, cones, domes, hyperboloid cooling towers, tanks), tori, beams between two points and
/// extruded prisms (gable and sawtooth roofs). This kit turns those calls into ONE combined mesh per model,
/// with everything the building shader (Buildings/Procedural) needs written into the vertices:
///
///   colour.rgb   albedo (darkened a little near the ground: cheap contact occlusion on walls)
///   colour.a     gloss 0..1 (concrete ~0.1, metal ~0.45, glass / solar panels ~0.85)
///   uv0.x        night glow: windows that light up at night (_BuildingNight / the globe's night side)
///   uv0.y        faction tint weight: roofs, flags and trim take the owner's colour
///   uv0.z        constant emission (reactor glow, beacons, forge vents)
///   uv0.w        1 = blinking (aviation beacons)
///   uv1, uv2     ANIMATION (only on meshes that have any; 2026-12-18 second pass): uv1 = (pivot xyz, mode +
///                phase), uv2 = (axis or rise vector xyz, speed). The shader moves the vertex: SPIN about the
///                axis through the pivot (turbine rotors, radar, sheave wheels, dishes slewing), BILLOW (a puff
///                born at the pivot grows, rises along the vector and shrinks away, looping: steam and smoke),
///                PULSE (emission breathes: plasma, capacitor rings, flares), ROCK (swings to and fro by
///                |axis| degrees). Everything between Anim() and EndAnim() takes it; ruins never move.
///
/// UNITS: metres, one surface cell = 32 m square centred on the origin (x east, z north, y up, ground y = 0).
///
/// LOD: in Globe mode parts smaller than MinGlobePart are dropped, curved parts get half the segments and
/// window bands collapse (callers check `Full`), so the same generator yields the cheap globe model.
///
/// RUINS: with ruin 1 (damaged) or 2 (wrecked) every part is clipped against a ragged "collapse ceiling"
/// (a smooth noise field over the model): whatever stands above it is gone, whatever crosses it is broken
/// off there, and rubble is heaped where the mass came down. Colours are sooted and most lights die. The
/// same seed builds the same building, so a ruin is recognisably the building it was.
public sealed class BuildingKit
{
    public struct Mat
    {
        public Color col; public float gloss, glow, tint, emit, blink;
        public Mat(Color c, float gloss = 0.1f, float glow = 0f, float tint = 0f, float emit = 0f, float blink = 0f)
        { col = c; this.gloss = gloss; this.glow = glow; this.tint = tint; this.emit = emit; this.blink = blink; }
        public Mat Tinted(float w) { var m = this; m.tint = w; return m; }
        public Mat Glow(float g) { var m = this; m.glow = g; return m; }
        public Mat Emit(float e) { var m = this; m.emit = e; return m; }
        public Mat Shade(float f) { var m = this; m.col = new Color(col.r * f, col.g * f, col.b * f, 1f); return m; }
        public Mat WithCol(Color c) { var m = this; m.col = c; return m; }
    }

    /// A ground-standing solid part: battlefield cover / blocking (local metres).
    public struct Solid { public Vector2 centre; public float w, d, yaw; }

    public const float Half = 16f;            // half a cell
    public const float Sink = 2.5f;           // ground-standing parts reach this far down (slopes)
    public const float MinGlobePart = 2.2f;   // parts smaller than this are dropped in the globe LOD

    public readonly bool globe;
    public bool Full => !globe;
    public readonly int ruin, level, variant;
    public readonly BuildingModels.Role role;
    public readonly SurfaceBuildingType type;
    public readonly System.Random rng;
    readonly System.Random ruinRng;
    readonly float ruinSeedX, ruinSeedZ;

    public bool Single => role == BuildingModels.Role.Single;
    public bool Anchor => role == BuildingModels.Role.Anchor || role == BuildingModels.Role.Single;

    readonly List<Vector3> V = new List<Vector3>(4096);
    readonly List<Vector3> N = new List<Vector3>(4096);
    readonly List<Color> C = new List<Color>(4096);
    readonly List<Vector4> U = new List<Vector4>(4096);
    readonly List<int> T = new List<int>(8192);
    public readonly List<Solid> solids = new List<Solid>();
    public int parts;
    public float top;

    // ---- animation (see the header; shader: BuildingLit.shader Animate) -----------------------------
    public const int AnimSpin = 2, AnimBillow = 3, AnimPulse = 4, AnimRock = 5;
    readonly List<Vector4> A1 = new List<Vector4>(4096);
    readonly List<Vector4> A2 = new List<Vector4>(4096);
    Vector4 animA, animB;
    bool anyAnim;
    public bool Animated => anyAnim;

    /// Following parts move: `mode` (AnimSpin/Billow/Pulse/Rock) about/along `axis` through `pivot` (both
    /// in the current frame), at `speed` (radians/s for spin, cycles/s for billow/pulse/rock), offset by
    /// `phase` 0..1 so neighbours don't move in step. Ruins stay still.
    public void Anim(int mode, Vector3 pivot, Vector3 axis, float speed, float phase = 0f)
    {
        if (ruin > 0) { EndAnim(); return; }
        Vector3 wp = P(pivot), wa = D(axis);
        animA = new Vector4(wp.x, wp.y, wp.z, mode + Mathf.Repeat(phase, 1f) * 0.98f);
        animB = new Vector4(wa.x, wa.y, wa.z, speed);
        anyAnim = true;
    }
    public void EndAnim() { animA = Vector4.zero; animB = Vector4.zero; }

    Matrix4x4 xf = Matrix4x4.identity;
    float xfYaw;

    public BuildingKit(SurfaceBuildingType type, int level, int variant, BuildingModels.Role role, bool globe, int ruin)
    {
        this.type = type; this.level = Mathf.Clamp(level, 1, 3); this.variant = variant; this.role = role;
        this.globe = globe; this.ruin = Mathf.Clamp(ruin, 0, 2);
        int seed = (int)type * 7919 + variant * 104729 + (int)role * 1543 + 97;
        rng = new System.Random(seed);
        ruinRng = new System.Random(seed ^ 0x5bd1e995);
        ruinSeedX = (float)ruinRng.NextDouble() * 50f; ruinSeedZ = (float)ruinRng.NextDouble() * 50f;
    }

    public float R() => (float)rng.NextDouble();
    public float R(float a, float b) => Mathf.Lerp(a, b, (float)rng.NextDouble());
    public int RI(int a, int bExclusive) => rng.Next(a, bExclusive);
    public bool Chance(float p) => rng.NextDouble() < p;
    public T Pick<T>(T[] a) => a[rng.Next(a.Length)];

    // ---- frame ------------------------------------------------------------------------------------

    /// Place following parts at (x, z) turned by yaw (degrees). Frames do not nest: At() replaces.
    public void At(float x, float z, float yaw = 0f, float y = 0f)
    {
        xf = Matrix4x4.TRS(new Vector3(x, y, z), Quaternion.Euler(0f, yaw, 0f), Vector3.one);
        xfYaw = yaw;
    }
    public void Reset() { xf = Matrix4x4.identity; xfYaw = 0f; }

    // ---- ruin --------------------------------------------------------------------------------------

    /// Height above which nothing survives at model point (x, z); +inf when intact.
    public float Ceiling(float x, float z)
    {
        if (ruin == 0) return float.MaxValue;
        float n = Mathf.PerlinNoise(ruinSeedX + x * 0.07f, ruinSeedZ + z * 0.07f);
        return ruin == 1 ? Mathf.Lerp(3f, 46f, n * n * 1.2f) : Mathf.Lerp(1.2f, 11f, n);
    }

    Mat Soot(Mat m, float y)
    {
        if (ruin == 0) return m;
        float f = ruin == 1 ? 0.78f : 0.55f;
        m.col = Color.Lerp(m.col * f, new Color(0.2f, 0.19f, 0.18f), ruin == 1 ? 0.12f : 0.3f);
        m.glow *= ruin == 1 ? 0.35f : 0f;
        m.emit *= ruin == 1 ? 0.3f : 0f;
        m.blink = 0f; m.tint *= 0.5f;
        return m;
    }

    void Rubble(Vector3 at, float lostHeight, float spread, Color col)
    {
        if (globe) return;
        int n = Mathf.Clamp(Mathf.RoundToInt(lostHeight * spread * 0.08f), 1, 7);
        var rm = new Mat(Color.Lerp(col * 0.7f, new Color(0.36f, 0.34f, 0.31f), 0.6f), 0.05f);
        var save = xf; var saveYaw = xfYaw; xf = Matrix4x4.identity; xfYaw = 0f;
        var saveA = animA; var saveB = animB; animA = Vector4.zero; animB = Vector4.zero;
        int saveRuin = ruinGuard; ruinGuard = 1;
        for (int i = 0; i < n; i++)
        {
            float a = (float)ruinRng.NextDouble() * 360f, r = (float)ruinRng.NextDouble() * spread * 0.7f + 0.5f;
            var p = at + Quaternion.Euler(0f, a, 0f) * new Vector3(r, 0f, 0f);
            float s = Mathf.Lerp(0.8f, 2.8f, (float)ruinRng.NextDouble()) * Mathf.Clamp(spread / 6f, 0.6f, 1.6f);
            var q = Quaternion.Euler((float)ruinRng.NextDouble() * 50f - 25f, a, (float)ruinRng.NextDouble() * 50f - 25f);
            BoxQ(new Vector3(p.x, s * 0.2f, p.z), new Vector3(s * 1.3f, s * 0.7f, s), q, rm);
        }
        // a low heap
        Lathe(new Vector3(at.x, 0f, at.z), new[] { spread * 0.75f, spread * 0.4f, 0.2f }, new[] { 0f, Mathf.Min(2.5f, lostHeight * 0.12f + 0.6f), Mathf.Min(3.2f, lostHeight * 0.15f + 0.9f) }, 7, rm, true, false);
        ruinGuard = saveRuin; xf = save; xfYaw = saveYaw; animA = saveA; animB = saveB;
    }
    int ruinGuard;   // >0 while emitting rubble (never clipped)

    // ---- low level emission ----------------------------------------------------------------------

    int Vert(Vector3 p, Vector3 n, Mat m)
    {
        var col = m.col;
        // Cheap contact occlusion on walls near the ground.
        if (n.y < 0.5f && p.y < 5f) { float ao = Mathf.Lerp(0.7f, 1f, Mathf.Clamp01(p.y / 5f)); col = new Color(col.r * ao, col.g * ao, col.b * ao); }
        col.a = m.gloss;
        V.Add(p); N.Add(n); C.Add(col); U.Add(new Vector4(m.glow, m.tint, m.emit, m.blink));
        A1.Add(animA); A2.Add(animB);
        if (p.y > top) top = p.y;
        return V.Count - 1;
    }

    void Tri(int a, int b, int c) { T.Add(a); T.Add(b); T.Add(c); }

    /// Quad a-b-c-d (either winding: fixed up by testing against the normal).
    void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 n, Mat m)
    {
        var fn = Vector3.Cross(b - a, c - a);
        int i0 = Vert(a, n, m), i1 = Vert(b, n, m), i2 = Vert(c, n, m), i3 = Vert(d, n, m);
        // Unity's front faces wind so that Cross(b - a, c - a) points out of the face.
        if (Vector3.Dot(fn, n) > 0f) { Tri(i0, i1, i2); Tri(i0, i2, i3); }
        else { Tri(i0, i2, i1); Tri(i0, i3, i2); }
    }

    void TriFace(Vector3 a, Vector3 b, Vector3 c, Vector3 n, Mat m)
    {
        var fn = Vector3.Cross(b - a, c - a);
        int i0 = Vert(a, n, m), i1 = Vert(b, n, m), i2 = Vert(c, n, m);
        if (Vector3.Dot(fn, n) > 0f) Tri(i0, i1, i2); else Tri(i0, i2, i1);
    }

    Vector3 P(Vector3 local) => xf.MultiplyPoint3x4(local);
    Vector3 D(Vector3 local) => xf.MultiplyVector(local);

    bool CullSmall(float maxDim, bool force) => globe && !force && maxDim < MinGlobePart;

    // ---- primitives --------------------------------------------------------------------------------

    /// A box by its centre (in the current frame), turned by an extra rotation.
    public void BoxQ(Vector3 centre, Vector3 size, Quaternion q, Mat m, bool force = false)
    {
        if (CullSmall(Mathf.Max(size.x, Mathf.Max(size.y, size.z)), force)) return;
        Vector3 c = P(centre);
        Quaternion wq = Quaternion.Euler(0f, xfYaw, 0f) * q;
        float ceil = ruinGuard > 0 ? float.MaxValue : Ceiling(c.x, c.z);
        if (ruin > 0 && ruinGuard == 0)
        {
            // Rotated parts (beams, blades) are either standing or gone.
            float hiY = c.y + size.y * 0.5f;
            if (c.y > ceil) { if (size.magnitude > 4f) Rubble(new Vector3(c.x, 0f, c.z), Mathf.Min(c.y, 10f), Mathf.Min(6f, size.magnitude * 0.3f), m.col); return; }
            m = Soot(m, hiY);
        }
        Vector3 ex = wq * new Vector3(size.x * 0.5f, 0, 0), ey = wq * new Vector3(0, size.y * 0.5f, 0), ez = wq * new Vector3(0, 0, size.z * 0.5f);
        Vector3 nx = (wq * Vector3.right), ny = (wq * Vector3.up), nz = (wq * Vector3.forward);
        Face(c + ex, ey, ez, nx, m);
        Face(c - ex, ey, ez, -nx, m);
        Face(c + ey, ex, ez, ny, m);
        if (c.y - size.y * 0.5f > 0.05f || Mathf.Abs(ny.y) < 0.9f) Face(c - ey, ex, ez, -ny, m);
        Face(c + ez, ex, ey, nz, m);
        Face(c - ez, ex, ey, -nz, m);
        parts++;
    }

    void Face(Vector3 c, Vector3 u, Vector3 v, Vector3 n, Mat m) => Quad(c - u - v, c + u - v, c + u + v, c - u + v, n, m);

    /// A block standing at local (x, z) from y0 up h, w along x, d along z, turned by yaw. Ground-standing
    /// blocks reach Sink metres below ground so they never float on a slope. Returns the (possibly ruined)
    /// top height in local metres.
    public float Block(float x, float z, float w, float d, float h, Mat m, float y0 = 0f, float yaw = 0f, bool solid = true, bool force = false)
    {
        if (h <= 0f) return y0;
        if (CullSmall(Mathf.Max(w, Mathf.Max(d, h)), force)) return y0 + h;
        Vector3 c = P(new Vector3(x, 0f, z));
        float top = y0 + h;
        if (ruin > 0 && ruinGuard == 0)
        {
            float ceil = Ceiling(c.x, c.z);
            if (y0 > ceil) { if (h * w * d > 20f && y0 < ceil + 12f) Rubble(new Vector3(c.x, 0f, c.z), h, Mathf.Min(6f, Mathf.Max(w, d) * 0.5f), m.col); return y0; }
            if (top > ceil)
            {
                float lost = top - ceil;
                top = Mathf.Max(y0 + 0.3f, ceil - (float)ruinRng.NextDouble() * Mathf.Min(2f, ceil - y0));
                if (w * d > 6f) Rubble(new Vector3(c.x, 0f, c.z) + Quaternion.Euler(0f, (float)ruinRng.NextDouble() * 360f, 0f) * new Vector3(Mathf.Max(w, d) * 0.45f, 0f, 0f), lost, Mathf.Min(7f, Mathf.Max(w, d) * 0.5f), m.col);
            }
        }
        float bottom = y0 <= 0.01f ? -Sink : y0;
        float hh = top - bottom;
        int saveGuard = ruinGuard; ruinGuard = 1;   // already clipped
        var mm = ruin > 0 ? Soot(m, top) : m;
        BoxQ(new Vector3(x, bottom + hh * 0.5f, z), new Vector3(w, hh, d), Quaternion.Euler(0f, yaw, 0f), mm, true);
        ruinGuard = saveGuard;
        if (solid && y0 <= 0.5f && h >= 1.8f && Mathf.Min(w, d) >= 1.2f)
            solids.Add(new Solid { centre = new Vector2(c.x, c.z), w = w, d = d, yaw = xfYaw + yaw });
        return top;
    }

    /// A thin beam between two points (in the current frame).
    public void Beam(Vector3 a, Vector3 b, float thick, Mat m, bool force = false)
    {
        Vector3 dir = b - a; float len = dir.magnitude;
        if (len < 1e-3f) return;
        if (CullSmall(len, force)) return;
        BoxQ((a + b) * 0.5f, new Vector3(thick, thick, len), Quaternion.LookRotation(dir, Mathf.Abs(dir.normalized.y) > 0.95f ? Vector3.forward : Vector3.up), m, force);
    }

    /// A solid of revolution about the local y axis at `basePos`: radius r[i] at height y[i] (bottom to top),
    /// optionally rotated (q) about its base. A profile starting at y = 0 on the ground is extended down
    /// by Sink. Capped top / bottom on request.
    public void Lathe(Vector3 basePos, float[] r, float[] y, int segs, Mat m, bool capTop = true, bool capBottom = false, Quaternion? rot = null, bool force = false)
    {
        int n = Mathf.Min(r.Length, y.Length);
        if (n < 2) return;
        float maxR = 0f; foreach (var rr in r) maxR = Mathf.Max(maxR, rr);
        float span = Mathf.Max(maxR * 2f, y[n - 1] - y[0]);
        if (CullSmall(span, force)) return;
        if (globe) segs = Mathf.Max(6, segs / 2);
        Quaternion q = rot ?? Quaternion.identity;
        bool upright = rot == null;
        Vector3 wb = P(basePos);
        var rs = new List<float>(r); var ys = new List<float>(y);
        if (rs.Count > n) rs.RemoveRange(n, rs.Count - n);
        if (ys.Count > n) ys.RemoveRange(n, ys.Count - n);
        bool cappedByRuin = false;
        if (ruin > 0 && ruinGuard == 0)
        {
            float ceil = Ceiling(wb.x, wb.z);
            if (!upright)
            {
                if (wb.y > ceil) { if (span > 4f) Rubble(new Vector3(wb.x, 0f, wb.z), Mathf.Min(10f, wb.y), Mathf.Min(6f, span * 0.4f), m.col); return; }
            }
            else
            {
                float baseY = wb.y;
                if (baseY + ys[0] > ceil) { if (span > 4f && baseY < ceil + 12f) Rubble(new Vector3(wb.x, 0f, wb.z), ys[n - 1] - ys[0], Mathf.Min(7f, maxR), m.col); return; }
                for (int i = 1; i < rs.Count; i++)
                {
                    if (baseY + ys[i] <= ceil) continue;
                    float cut = ceil - baseY - (float)ruinRng.NextDouble() * 1.5f;
                    cut = Mathf.Max(cut, ys[i - 1] + 0.1f);
                    float t = Mathf.InverseLerp(ys[i - 1], ys[i], cut);
                    float rc = Mathf.Lerp(rs[i - 1], rs[i], t);
                    float lost = ys[ys.Count - 1] - cut;
                    rs.RemoveRange(i, rs.Count - i); ys.RemoveRange(i, ys.Count - i);
                    rs.Add(rc); ys.Add(cut);
                    cappedByRuin = true;
                    if (maxR > 2f) Rubble(new Vector3(wb.x, 0f, wb.z) + new Vector3(maxR, 0f, 0f), lost, Mathf.Min(7f, maxR), m.col);
                    break;
                }
            }
            m = Soot(m, wb.y + ys[ys.Count - 1]);
        }
        if (upright && wb.y + ys[0] <= 0.01f && ys[0] >= -0.01f) { rs.Insert(0, rs[0]); ys.Insert(0, -Sink - wb.y); }
        n = rs.Count;
        Quaternion wq = Quaternion.Euler(0f, xfYaw, 0f) * q;

        // Rings (seam duplicated), smooth normals along the profile.
        int ringStart = V.Count;
        for (int i = 0; i < n; i++)
        {
            float dr, dy;
            if (i == 0) { dr = rs[1] - rs[0]; dy = ys[1] - ys[0]; }
            else if (i == n - 1) { dr = rs[n - 1] - rs[n - 2]; dy = ys[n - 1] - ys[n - 2]; }
            else { dr = rs[i + 1] - rs[i - 1]; dy = ys[i + 1] - ys[i - 1]; }
            // outward normal of the profile: (dy, -dr) in (radial, up)
            float nr = dy, ny = -dr; float len = Mathf.Sqrt(nr * nr + ny * ny); if (len < 1e-5f) { nr = 1f; ny = 0f; len = 1f; }
            nr /= len; ny /= len;
            for (int s = 0; s <= segs; s++)
            {
                float a = s * Mathf.PI * 2f / segs;
                float ca = Mathf.Cos(a), sa = Mathf.Sin(a);
                Vector3 lp = new Vector3(ca * rs[i], ys[i], sa * rs[i]);
                Vector3 ln = new Vector3(ca * nr, ny, sa * nr);
                Vert(wb + wq * lp, (wq * ln).normalized, m);
            }
        }
        int stride = segs + 1;
        for (int i = 0; i < n - 1; i++)
            for (int s = 0; s < segs; s++)
            {
                int a = ringStart + i * stride + s, b = a + 1, c = a + stride, d = c + 1;
                // outward winding (clockwise from outside in Unity): a, c, b / b, c, d
                Tri(a, c, b); Tri(b, c, d);
            }
        if ((capTop || cappedByRuin) && rs[n - 1] > 0.01f) Cap(wb, wq, rs[n - 1], ys[n - 1], segs, true, m);
        if (capBottom && rs[0] > 0.01f) Cap(wb, wq, rs[0], ys[0], segs, false, m);
        parts++;
        if (upright && wb.y <= 0.5f && ys[0] <= 0.5f && maxR >= 1.2f && ys[n - 1] >= 1.8f)
            solids.Add(new Solid { centre = new Vector2(wb.x, wb.z), w = rs[Mathf.Min(1, n - 1)] * 1.7f, d = rs[Mathf.Min(1, n - 1)] * 1.7f, yaw = 0f });
    }

    void Cap(Vector3 wb, Quaternion wq, float r, float y, int segs, bool up, Mat m)
    {
        Vector3 n = wq * (up ? Vector3.up : Vector3.down);
        int c = Vert(wb + wq * new Vector3(0f, y, 0f), n, m);
        int first = V.Count;
        for (int s = 0; s <= segs; s++)
        {
            float a = s * Mathf.PI * 2f / segs;
            Vert(wb + wq * new Vector3(Mathf.Cos(a) * r, y, Mathf.Sin(a) * r), n, m);
        }
        for (int s = 0; s < segs; s++)
        {
            if (up) Tri(c, first + s + 1, first + s); else Tri(c, first + s, first + s + 1);
        }
    }

    // Convenience solids of revolution.
    public void Cyl(float x, float z, float radius, float h, Mat m, float y0 = 0f, int segs = 14, bool force = false)
        => Lathe(new Vector3(x, y0, z), new[] { radius, radius }, new[] { 0f, h }, segs, m, true, y0 > 0.01f, null, force);

    public void Cone(float x, float z, float r0, float r1, float h, Mat m, float y0 = 0f, int segs = 12, bool force = false)
        => Lathe(new Vector3(x, y0, z), new[] { r0, Mathf.Max(0.001f, r1) }, new[] { 0f, h }, segs, m, r1 > 0.01f, y0 > 0.01f, null, force);

    /// Hemisphere-ish dome (radius r, height h) sitting at y0.
    public void Dome(float x, float z, float r, float h, Mat m, float y0 = 0f, int segs = 16, bool force = false)
    {
        int k = globe ? 3 : 6;
        var rr = new float[k + 1]; var yy = new float[k + 1];
        for (int i = 0; i <= k; i++)
        {
            float a = i / (float)k * Mathf.PI * 0.5f;
            rr[i] = Mathf.Max(0.001f, Mathf.Cos(a) * r); yy[i] = Mathf.Sin(a) * h;
        }
        Lathe(new Vector3(x, y0, z), rr, yy, segs, m, false, false, null, force);
    }

    public void Sphere(Vector3 c, float r, Mat m, int segs = 12, bool force = false)
    {
        int k = globe ? 4 : 8;
        var rr = new float[k + 1]; var yy = new float[k + 1];
        for (int i = 0; i <= k; i++)
        {
            float a = -Mathf.PI * 0.5f + i / (float)k * Mathf.PI;
            rr[i] = Mathf.Max(0.001f, Mathf.Cos(a) * r); yy[i] = Mathf.Sin(a) * r + r;
        }
        Lathe(new Vector3(c.x, c.y - r, c.z), rr, yy, segs, m, false, false, null, force);
    }

    /// A torus of major radius R and tube radius r, lying flat (or rotated by q), centred at c.
    public void Torus(Vector3 c, float R, float r, Mat m, int segs = 32, int tube = 8, Quaternion? rot = null, bool force = false)
    {
        if (CullSmall(R * 2f, force)) return;
        if (globe) { segs = Mathf.Max(10, segs / 2); tube = Mathf.Max(4, tube / 2); }
        Vector3 wc = P(c);
        if (ruin > 0 && ruinGuard == 0)
        {
            if (wc.y > Ceiling(wc.x, wc.z)) { Rubble(new Vector3(wc.x, 0f, wc.z), wc.y, Mathf.Min(7f, R * 0.5f), m.col); return; }
            m = Soot(m, wc.y);
        }
        Quaternion wq = Quaternion.Euler(0f, xfYaw, 0f) * (rot ?? Quaternion.identity);
        int start = V.Count;
        for (int i = 0; i <= segs; i++)
        {
            float a = i * Mathf.PI * 2f / segs;
            Vector3 dir = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
            for (int j = 0; j <= tube; j++)
            {
                float b = j * Mathf.PI * 2f / tube;
                Vector3 n = dir * Mathf.Cos(b) + Vector3.up * Mathf.Sin(b);
                Vert(wc + wq * (dir * R + n * r), (wq * n).normalized, m);
            }
        }
        int st = tube + 1;
        for (int i = 0; i < segs; i++)
            for (int j = 0; j < tube; j++)
            {
                int a = start + i * st + j, b = a + 1, cc = a + st, d = cc + 1;
                Tri(a, b, cc); Tri(b, d, cc);
            }
        parts++;
    }

    /// A prism: convex cross-section poly (points in (z, y), local to the prism), extruded `len` along x,
    /// centred at (x, z) with bottom y0, turned by yaw. Edge `glassEdge` (from poly[i] to poly[i+1]) gets
    /// `glass` instead of m (sawtooth roof glazing).
    public void Prism(float x, float z, float len, Vector2[] poly, Mat m, float y0 = 0f, float yaw = 0f, int glassEdge = -1, Mat glass = default, bool force = false)
    {
        float maxDim = len; foreach (var p in poly) maxDim = Mathf.Max(maxDim, Mathf.Abs(p.x) * 2f, p.y);
        if (CullSmall(maxDim, force)) return;
        Vector3 wc = P(new Vector3(x, y0, z));
        float py = 0f; foreach (var p in poly) py = Mathf.Max(py, p.y);
        if (ruin > 0 && ruinGuard == 0)
        {
            if (wc.y + py > Ceiling(wc.x, wc.z)) { if (wc.y < Ceiling(wc.x, wc.z) + 12f) Rubble(new Vector3(wc.x, 0f, wc.z), py, Mathf.Min(6f, len * 0.4f), m.col); return; }
            m = Soot(m, wc.y + py); glass = Soot(glass, wc.y + py);
        }
        Quaternion wq = Quaternion.Euler(0f, xfYaw + yaw, 0f);
        Vector3 ax = wq * Vector3.right * (len * 0.5f);
        int k = poly.Length;
        // centroid for outward normals
        Vector2 cen = Vector2.zero; foreach (var p in poly) cen += p; cen /= k;
        for (int i = 0; i < k; i++)
        {
            Vector2 a = poly[i], b = poly[(i + 1) % k];
            Vector3 pa = wc + wq * new Vector3(0f, a.y, a.x), pb = wc + wq * new Vector3(0f, b.y, b.x);
            Vector2 e = b - a; Vector2 n2 = new Vector2(e.y, -e.x).normalized;
            if (Vector2.Dot(n2, (a + b) * 0.5f - cen) < 0f) n2 = -n2;
            Vector3 n = (wq * new Vector3(0f, n2.y, n2.x)).normalized;
            if (n.y < -0.9f && wc.y < 0.05f) continue;   // bottom on the ground
            Quad(pa - ax, pa + ax, pb + ax, pb - ax, n, i == glassEdge ? glass : m);
        }
        // end caps (fan)
        for (int side = -1; side <= 1; side += 2)
        {
            Vector3 n = (ax * side).normalized;
            for (int i = 1; i < k - 1; i++)
            {
                Vector3 p0 = wc + wq * new Vector3(0f, poly[0].y, poly[0].x) + ax * side;
                Vector3 p1 = wc + wq * new Vector3(0f, poly[i].y, poly[i].x) + ax * side;
                Vector3 p2 = wc + wq * new Vector3(0f, poly[i + 1].y, poly[i + 1].x) + ax * side;
                TriFace(p0, p1, p2, n, m);
            }
        }
        parts++;
        if (y0 <= 0.5f && py >= 1.8f)
        {
            float wz = 0f; foreach (var p in poly) wz = Mathf.Max(wz, Mathf.Abs(p.x));
            solids.Add(new Solid { centre = new Vector2(wc.x, wc.z), w = len, d = wz * 2f, yaw = xfYaw + yaw });
        }
    }

    /// A gable roof (ridge along x) on a w x d plan at y0, h tall, with a slight overhang.
    public void Gable(float x, float z, float w, float d, float h, Mat m, float y0, float yaw = 0f)
    {
        float o = 0.35f;
        Prism(x, z, w + o * 2f, new[] { new Vector2(-d * 0.5f - o, 0f), new Vector2(d * 0.5f + o, 0f), new Vector2(0f, h) }, m, y0, yaw);
    }

    // ---- output -------------------------------------------------------------------------------------

    public int VertexCount => V.Count;

    public Mesh ToMesh(string name)
    {
        var mesh = new Mesh { name = name };
        if (V.Count > 65000) mesh.indexFormat = IndexFormat.UInt32;
        mesh.SetVertices(V); mesh.SetNormals(N); mesh.SetColors(C); mesh.SetUVs(0, U);
        if (anyAnim) { mesh.SetUVs(1, A1); mesh.SetUVs(2, A2); }
        mesh.SetTriangles(T, 0, true);
        mesh.UploadMeshData(true);
        return mesh;
    }
}
