using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

// ============================================================================================
// SPACE BATTLE ASTEROIDS — a procedural asteroid field for the space arena: instanced, LOD'd rocks that
// ships hide behind and crash into (2026-12-18, docs/battle-theatres.md §1 "a belt or ring section:
// physical rocks, cover and ambush" and §4)
//
// Jacob: "...space battles and space station takeovers..." and the asteroid battles of the theatres doc.
//
// THE FIELD. Generate(seed, centre, size, count) scatters rocks through a flattened slab with clumps: radii
// follow a power law (many 3-10 m pebbles, a few 60-110 m mountains), each with its own tumble. The meshes
// are AsteroidMesh's 16 rock variants (two LODs) and the material is the belt's Debris/AsteroidRock shader,
// so the sandbox's rocks are the same rocks as the system map's belts.
//
// DRAWING. Graphics.RenderMeshInstanced, one batch per (variant, LOD): sphere-vs-frustum culling, distance
// culling, LOD 0 only for rocks that are big on screen. Matrices go into preallocated arrays; no allocation
// per frame.
//
// COLLISIONS. A uniform spatial hash (120 m cells, built once; each rock is filed in every cell its sphere
// touches): Overlap(sphere) for ships, Raycast(ray) for rounds and beams (a DDA through the cells). Rocks
// under 9 m can be blasted to gravel by splash weapons.
// ============================================================================================
public sealed class SbAsteroids
{
    struct Rock { public Vector3 pos; public float r; public Quaternion rot; public Vector3 spinAxis; public float spin; public int variant; public bool alive; }

    readonly List<Rock> rocks = new List<Rock>(1024);
    readonly Dictionary<long, List<int>> hash = new Dictionary<long, List<int>>();
    const float Cell = 120f;
    readonly SbFx fx;
    Material mat;
    Vector3 sunPos;
    public int Count => rocks.Count;
    public int Drawn { get; private set; }

    const int Variants = AsteroidMesh.RockVariants, Batch = 1023;
    readonly Matrix4x4[][] buf = new Matrix4x4[Variants * 2][];
    readonly int[] n = new int[Variants * 2];
    readonly Plane[] planes = new Plane[6];
    MaterialPropertyBlock mpb;

    public SbAsteroids(SbFx fx) { this.fx = fx; for (int i = 0; i < buf.Length; i++) buf[i] = new Matrix4x4[Batch]; }

    // =========================================================================================
    // generation
    // =========================================================================================

    /// Scatter `count` rocks in an ellipsoid slab of half-size `half` round `centre` (world), clear of `keepOut`.
    public void Generate(int seed, Vector3 centre, Vector3 half, int count, List<Vector4> keepOut, Vector3 sun)
    {
        sunPos = sun;
        var rng = new System.Random(seed);
        float R() => (float)rng.NextDouble();
        // A few clumps make lanes and walls instead of an even fog.
        int clumps = 6;
        var clumpC = new Vector3[clumps];
        for (int i = 0; i < clumps; i++) clumpC[i] = centre + Vector3.Scale(new Vector3(R() * 2f - 1f, R() * 2f - 1f, R() * 2f - 1f), half * 0.8f);
        int tries = 0;
        while (rocks.Count < count && tries++ < count * 8)
        {
            Vector3 p;
            if (R() < 0.55f) p = clumpC[rng.Next(clumps)] + new Vector3(R() * 2f - 1f, (R() * 2f - 1f) * 0.5f, R() * 2f - 1f) * (half.x * 0.35f);
            else p = centre + Vector3.Scale(new Vector3(R() * 2f - 1f, R() * 2f - 1f, R() * 2f - 1f), half);
            Vector3 q = Vector3.Scale(p - centre, new Vector3(1f / half.x, 1f / half.y, 1f / half.z));
            if (q.sqrMagnitude > 1f) continue;
            // Power law radius: 3 .. 110 m.
            float u = R();
            float r = 3f + 107f * Mathf.Pow(u, 6f);
            bool clear = true;
            if (keepOut != null) foreach (var k in keepOut) if ((p - (Vector3)k).sqrMagnitude < (k.w + r) * (k.w + r)) { clear = false; break; }
            if (!clear) continue;
            if (r > 25f) { foreach (int j in Near(p)) { var o = rocks[j]; if ((o.pos - p).sqrMagnitude < (o.r + r + 10f) * (o.r + r + 10f)) { clear = false; break; } } }
            if (!clear) continue;
            var rock = new Rock
            {
                pos = p, r = r, rot = Quaternion.Euler(R() * 360f, R() * 360f, R() * 360f), spinAxis = new Vector3(R() - 0.5f, R() - 0.5f, R() - 0.5f).normalized,
                spin = (R() * 2f - 1f) * Mathf.Lerp(14f, 1.5f, Mathf.Clamp01(r / 60f)), variant = rng.Next(Variants), alive = true,
            };
            rocks.Add(rock);
            File(rocks.Count - 1);
        }
    }

    static long Key(int x, int y, int z) => ((long)(x & 0x1FFFFF) << 42) | ((long)(y & 0x1FFFFF) << 21) | (long)(z & 0x1FFFFF);
    static int C(float v) => Mathf.FloorToInt(v / Cell);

    void File(int i)
    {
        var r = rocks[i];
        float m = r.r + 20f;
        int x0 = C(r.pos.x - m), x1 = C(r.pos.x + m), y0 = C(r.pos.y - m), y1 = C(r.pos.y + m), z0 = C(r.pos.z - m), z1 = C(r.pos.z + m);
        for (int x = x0; x <= x1; x++)
            for (int y = y0; y <= y1; y++)
                for (int z = z0; z <= z1; z++)
                {
                    long k = Key(x, y, z);
                    if (!hash.TryGetValue(k, out var l)) { l = new List<int>(4); hash[k] = l; }
                    l.Add(i);
                }
    }

    static readonly List<int> empty = new List<int>();
    List<int> Near(Vector3 p) => hash.TryGetValue(Key(C(p.x), C(p.y), C(p.z)), out var l) ? l : empty;

    // =========================================================================================
    // queries
    // =========================================================================================

    const float HitK = 0.82f;   // the lumpy mesh vs its sphere

    public bool Overlap(Vector3 p, float r, out Vector3 normal, out float depth)
    {
        normal = Vector3.up; depth = 0f;
        var l = Near(p);
        for (int i = 0; i < l.Count; i++)
        {
            var k = rocks[l[i]];
            if (!k.alive) continue;
            Vector3 d = p - k.pos;
            float rr = k.r * HitK + r;
            float m2 = d.sqrMagnitude;
            if (m2 >= rr * rr) continue;
            float m = Mathf.Sqrt(m2);
            normal = m > 1e-4f ? d / m : Vector3.up;
            depth = rr - m;
            return true;
        }
        return false;
    }

    /// The nearest rock ahead within `look` metres of a moving point (AI obstacle avoidance).
    public bool Ahead(Vector3 p, Vector3 dir, float look, float pad, out Vector3 centre, out float radius)
    {
        centre = Vector3.zero; radius = 0f;
        if (Raycast(p, dir, look, out float t, out _, pad)) { var k = rocks[lastHit]; centre = k.pos; radius = k.r * HitK; return true; }
        return false;
    }

    int lastHit = -1;

    public bool Raycast(Vector3 o, Vector3 dir, float maxDist, out float dist, out Vector3 normal, float pad = 0f)
    {
        dist = maxDist; normal = Vector3.up; lastHit = -1;
        if (rocks.Count == 0) return false;
        // DDA through the hash cells.
        int x = C(o.x), y = C(o.y), z = C(o.z);
        int sx = dir.x >= 0f ? 1 : -1, sy = dir.y >= 0f ? 1 : -1, sz = dir.z >= 0f ? 1 : -1;
        float tdx = Mathf.Abs(dir.x) > 1e-6f ? Cell / Mathf.Abs(dir.x) : float.MaxValue;
        float tdy = Mathf.Abs(dir.y) > 1e-6f ? Cell / Mathf.Abs(dir.y) : float.MaxValue;
        float tdz = Mathf.Abs(dir.z) > 1e-6f ? Cell / Mathf.Abs(dir.z) : float.MaxValue;
        float nx = ((sx > 0 ? x + 1 : x) * Cell - o.x) / (Mathf.Abs(dir.x) > 1e-6f ? dir.x : 1e-6f);
        float ny = ((sy > 0 ? y + 1 : y) * Cell - o.y) / (Mathf.Abs(dir.y) > 1e-6f ? dir.y : 1e-6f);
        float nz = ((sz > 0 ? z + 1 : z) * Cell - o.z) / (Mathf.Abs(dir.z) > 1e-6f ? dir.z : 1e-6f);
        if (Mathf.Abs(dir.x) <= 1e-6f) nx = float.MaxValue;
        if (Mathf.Abs(dir.y) <= 1e-6f) ny = float.MaxValue;
        if (Mathf.Abs(dir.z) <= 1e-6f) nz = float.MaxValue;
        float tCell = 0f, best = float.MaxValue;
        for (int step = 0; step < 64 && tCell <= maxDist; step++)
        {
            if (hash.TryGetValue(Key(x, y, z), out var l))
                for (int i = 0; i < l.Count; i++)
                {
                    var k = rocks[l[i]];
                    if (!k.alive) continue;
                    if (SbMath.RaySphere(o, dir, k.pos, k.r * HitK + pad, maxDist, out float t) && t < best)
                    { best = t; lastHit = l[i]; normal = (o + dir * t - k.pos).normalized; }
                }
            if (best <= Mathf.Min(nx, Mathf.Min(ny, nz))) break;   // nothing nearer can be in a later cell
            if (nx < ny && nx < nz) { tCell = nx; nx += tdx; x += sx; }
            else if (ny < nz) { tCell = ny; ny += tdy; y += sy; }
            else { tCell = nz; nz += tdz; z += sz; }
        }
        if (best <= maxDist) { dist = best; return true; }
        return false;
    }

    /// Splash: small rocks in the blast go to gravel.
    public void Blast(Vector3 at, float radius)
    {
        var l = Near(at);
        for (int i = 0; i < l.Count; i++)
        {
            int id = l[i];
            var k = rocks[id];
            if (!k.alive || k.r > 9f) continue;
            if ((k.pos - at).sqrMagnitude > (radius + k.r) * (radius + k.r)) continue;
            k.alive = false; rocks[id] = k;
            fx.Explosion(k.pos, k.r * 1.2f, new Color(1.2f, 0.9f, 0.6f), false);
            fx.Debris(k.pos, Vector3.zero, k.r * 0.6f, 6);
        }
    }

    public void Step(float dt)
    {
        for (int i = 0; i < rocks.Count; i++)
        {
            var k = rocks[i];
            if (!k.alive || k.spin == 0f) continue;
            k.rot = Quaternion.Normalize(Quaternion.AngleAxis(k.spin * dt, k.spinAxis) * k.rot);
            rocks[i] = k;
        }
    }

    // =========================================================================================
    // drawing
    // =========================================================================================

    void EnsureMat()
    {
        if (mat != null) return;
        var sh = Resources.Load<Shader>("Shaders/AsteroidRock");
        if (sh == null || !sh.isSupported) sh = Shader.Find("Universal Render Pipeline/Lit");
        mat = new Material(sh) { name = "SbAsteroidRock", enableInstancing = true };
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", new Color(0.58f, 0.53f, 0.48f));
        if (mat.HasProperty("_SunStrength")) mat.SetFloat("_SunStrength", 1.5f);
        if (mat.HasProperty("_Ambient")) mat.SetFloat("_Ambient", 0.09f);
        mpb = new MaterialPropertyBlock();
        mpb.SetMatrix("_ZoneInv", Matrix4x4.identity);
        mpb.SetVector("_SunPos", new Vector4(sunPos.x, sunPos.y, sunPos.z, 1f));
    }

    public void Draw(Camera cam)
    {
        if (cam == null || rocks.Count == 0) return;
        EnsureMat();
        GeometryUtility.CalculateFrustumPlanes(cam, planes);
        Vector3 cp = cam.transform.position;
        float k = 2f * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) / Mathf.Max(1, Screen.height);
        for (int i = 0; i < n.Length; i++) n[i] = 0;
        int drawn = 0;
        var rp = new RenderParams(mat) { shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false, worldBounds = new Bounds(cp, Vector3.one * 200000f), matProps = mpb };
        for (int i = 0; i < rocks.Count; i++)
        {
            var r = rocks[i];
            if (!r.alive) continue;
            float d = Vector3.Distance(cp, r.pos);
            float px = r.r * 2f / Mathf.Max(0.01f, d * k);
            if (px < 1.2f) continue;
            bool inside = true;
            for (int p = 0; p < 6; p++) if (planes[p].GetDistanceToPoint(r.pos) < -r.r) { inside = false; break; }
            if (!inside) continue;
            int lod = px > 90f ? 0 : 1;
            int b = lod * Variants + r.variant;
            buf[b][n[b]++] = Matrix4x4.TRS(r.pos, r.rot, Vector3.one * (r.r * 2f));
            drawn++;
            if (n[b] == Batch) { Graphics.RenderMeshInstanced(rp, AsteroidMesh.Rock(r.variant, lod), 0, buf[b], n[b]); n[b] = 0; }
        }
        for (int b = 0; b < n.Length; b++)
            if (n[b] > 0) Graphics.RenderMeshInstanced(rp, AsteroidMesh.Rock(b % Variants, b / Variants), 0, buf[b], n[b]);
        Drawn = drawn;
    }

    public void Dispose()
    {
        if (mat != null) Object.Destroy(mat);
        mat = null;
        rocks.Clear(); hash.Clear();
    }
}
