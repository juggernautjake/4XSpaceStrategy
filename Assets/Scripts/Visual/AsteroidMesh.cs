using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// ASTEROID MESH (2026-12-18) — real asteroid shapes for asteroid bodies and for the rocks of rings/belts
//
// ONE GENERATOR, TWO USES.
//
//   BODIES  For(b) / For(b, lod) / Apply(b, go): a unit-DIAMETER, irregular mesh for an asteroid body
//           (type Asteroid, or a small belt member). Deterministic from the body's id and terrainSeed,
//           cached by id. The surface shader (Planet/Surface) colours cells by the object-space
//           DIRECTION of each fragment, and GlobeSurface.Pick ray-casts a sphere of radius 0.5, so the
//           shape is kept STAR-SHAPED around the centre (every displacement is radial) and its radius
//           inside 0.75..1.08 of 0.5 — the grid lands where it always did and picking still feels right.
//   ROCKS   Rock(variant, lod): a small library of rock meshes (RockVariants of them), unit RADIUS (the
//           old RockMesh convention, so DebrisRenderer's rock radius is still the matrix scale), in a
//           spread of kinds: chunky potatoes, elongated, flat shards, fractured blocks, cratered.
//
// THE SHAPE, in the order it is built (all radial, as a function of the unit direction d):
//   1. a base body: an ellipsoid (potato / elongated / flat), or two overlapping lobes (a peanut /
//      contact binary like Itokawa), in a random orientation;
//   2. low-frequency lumps (3-octave Perlin over the sphere);
//   3. plane CUTS: r = min(r, o / dot(d, n)) — flat fractured faces (blocks and shards), soft-min'd;
//   4. impact CRATERS: a size power law (a few big, many small), bowl floor, raised rim, ejecta apron;
//      big ones have flat floors; younger (smaller, later) craters partly erase what was there; craters
//      smaller than ~2 vertex spacings of the mesh are skipped, so every LOD has the same big shape;
//   5. fine roughness.
// Then the radius range is normalised (bodies: into 0.75..1.08 of 0.5).
//
// VERTEX COLOURS (read by Debris/AsteroidRock; Planet/Surface ignores them):
//   r = cavity (0 rim/plain .. 1 deepest crater floor), g = rim / ridge, b = low-frequency mottling 0..1.
//
// Mesh sizes: icosphere subdivisions 2 (162 verts), 3 (642), 4 (2562), 5 (10242). Bodies: 4 for
// LOD 0-1, 5 for LOD 2 (the surface view). Rocks: 3 near, 2 far. All built once, lazily, on the main
// thread; nothing is allocated per frame.
//
// INTEGRATION (the lead wires these; this file edits nothing else):
//   PlanetAppearance.Apply(body, go): call AsteroidMesh.Apply(body, go) FIRST, before GlobeSurface.Install
//     (GlobeSurface captures the MeshFilter's mesh at install as its LOD-0 "originalMesh").
//   GlobeSurface's mesh LOD swaps in UV spheres at levels 1-2: for AsteroidMesh.IsAsteroid(Body) it
//     should use AsteroidMesh.For(Body, level) instead of SphereMesh(..).
// ============================================================================================
public static class AsteroidMesh
{
    public const int RockVariants = 16;
    /// Bodies' radius band, as a fraction of the 0.5 sphere radius.
    public const float BodyMinR = 0.75f, BodyMaxR = 1.08f;

    enum Kind { Potato, Peanut, Elongated, Blocky, Shard, Flat }

    struct Crater
    {
        public Vector3 c;
        public float a, cosReach, depth, rim, flat;
    }

    struct Recipe
    {
        public Kind kind;
        public Quaternion orient;
        public Vector3 axes;            // ellipsoid semi-axes (before orient)
        public float lobeOffset, lobeR1, lobeR2;
        public float lumpAmp, lumpFreq;
        public Vector3 noiseOff;
        public Vector4[] cuts;          // xyz = normal, w = offset
        public Crater[] craters;
        public float roughAmp, roughFreq;
        public Vector3 stretch;         // rocks only: anisotropic scale after the radial shape
    }

    // ---- body cache ----------------------------------------------------------------------------

    sealed class Entry { public uint seed; public Mesh lod0, lod2; }
    static readonly Dictionary<int, Entry> bodies = new Dictionary<int, Entry>();
    static object cacheGalaxy;

    /// Is this body drawn with an asteroid mesh? Asteroids, and small members of a belt.
    public static bool IsAsteroid(CelestialBody b)
    {
        if (b == null) return false;
        if (b.type == CelestialBodyType.Asteroid) return true;
        return b.beltId != 0 && b.type != CelestialBodyType.GasGiant && b.mass > 0f && b.mass <= MassRules.AsteroidMax * 1.5f;
    }

    /// The body's asteroid mesh (LOD 0/1: 2562 verts). Null for a body that is not an asteroid.
    public static Mesh For(CelestialBody b) => For(b, 0);

    /// The body's asteroid mesh for GlobeSurface's mesh LOD level (0, 1, 2; 2 = surface view, 10242 verts).
    public static Mesh For(CelestialBody b, int lod)
    {
        if (!IsAsteroid(b)) return null;
        SweepIfGalaxyChanged();
        uint seed = BodySeed(b);
        if (!bodies.TryGetValue(b.id, out var e) || e.seed != seed)
        {
            e = new Entry { seed = seed };
            bodies[b.id] = e;
        }
        if (lod >= 2)
        {
            if (e.lod2 == null) e.lod2 = Build(BodyRecipe(seed), 5, true, $"Asteroid_{b.id}_L2");
            return e.lod2;
        }
        if (e.lod0 == null) e.lod0 = Build(BodyRecipe(seed), 4, true, $"Asteroid_{b.id}");
        return e.lod0;
    }

    /// Swap the MeshFilter's sphere for the body's asteroid mesh. Does nothing for other bodies.
    public static void Apply(CelestialBody b, GameObject go)
    {
        if (go == null || !IsAsteroid(b)) return;
        var mf = go.GetComponent<MeshFilter>();
        if (mf == null) return;
        var m = For(b, 0);
        if (m != null) mf.sharedMesh = m;
    }

    /// A new galaxy (RockField.Refresh calls this when its galaxy changes; For() checks too): free the
    /// previous galaxy's body meshes. Rock meshes are shared and kept.
    public static void GalaxyChanged(object galaxy)
    {
        if (ReferenceEquals(galaxy, cacheGalaxy)) return;
        cacheGalaxy = galaxy;
        foreach (var e in bodies.Values)
        {
            if (e.lod0 != null) Object.Destroy(e.lod0);
            if (e.lod2 != null) Object.Destroy(e.lod2);
        }
        bodies.Clear();
    }

    static void SweepIfGalaxyChanged()
    {
        var g = SystemContext.Galaxy;
        if (g != null && !ReferenceEquals(g, cacheGalaxy)) GalaxyChanged(g);
    }

    static uint BodySeed(CelestialBody b)
    {
        unchecked
        {
            uint s = (uint)b.id * 0x9E3779B1u ^ (uint)Mathf.RoundToInt(b.terrainSeed * 7919f) * 0x85EBCA77u;
            return DebrisHash.Mix(s ^ 0xA57E801Du);
        }
    }

    // ---- rock library ---------------------------------------------------------------------------

    static Mesh[] rocksNear, rocksFar;

    /// Rock `variant` (0..RockVariants-1): lod 0 = 642 verts (near), 1 = 162 verts (far / dust).
    public static Mesh Rock(int variant, int lod)
    {
        if (rocksNear == null)
        {
            rocksNear = new Mesh[RockVariants];
            rocksFar = new Mesh[RockVariants];
        }
        variant = ((variant % RockVariants) + RockVariants) % RockVariants;
        var arr = lod == 0 ? rocksNear : rocksFar;
        if (arr[variant] == null)
        {
            uint seed = DebrisHash.Mix(0x5EEDu + (uint)variant * 7919u);
            arr[variant] = Build(RockRecipe(seed, variant), lod == 0 ? 3 : 2, false, $"Rock_{variant}_L{lod}");
        }
        return arr[variant];
    }

    // ============================================================================================
    // RECIPES
    // ============================================================================================

    static float R(ref uint s) => DebrisHash.U01(ref s);
    static float R(ref uint s, float lo, float hi) => lo + (hi - lo) * DebrisHash.U01(ref s);
    static Vector3 RDir(ref uint s)
    {
        for (int i = 0; i < 8; i++)
        {
            var v = new Vector3(R(ref s) * 2f - 1f, R(ref s) * 2f - 1f, R(ref s) * 2f - 1f);
            float m = v.sqrMagnitude;
            if (m > 0.01f && m <= 1f) return v / Mathf.Sqrt(m);
        }
        return Vector3.up;
    }
    static Quaternion RRot(ref uint s) => Quaternion.LookRotation(RDir(ref s), RDir(ref s));

    static Recipe BodyRecipe(uint seed)
    {
        uint s = seed;
        var r = new Recipe { orient = RRot(ref s), noiseOff = new Vector3(R(ref s, 0f, 120f), R(ref s, 0f, 120f), R(ref s, 0f, 120f)), stretch = Vector3.one };
        float k = R(ref s);
        r.kind = k < 0.42f ? Kind.Potato : k < 0.62f ? Kind.Peanut : k < 0.82f ? Kind.Elongated : Kind.Blocky;
        switch (r.kind)
        {
            case Kind.Potato: r.axes = new Vector3(R(ref s, 1.05f, 1.25f), R(ref s, 0.9f, 1.05f), R(ref s, 0.8f, 0.95f)); break;
            case Kind.Elongated: r.axes = new Vector3(R(ref s, 1.35f, 1.6f), R(ref s, 0.85f, 1f), R(ref s, 0.75f, 0.9f)); break;
            case Kind.Blocky: r.axes = new Vector3(R(ref s, 1.0f, 1.15f), R(ref s, 0.95f, 1.05f), R(ref s, 0.85f, 1f)); break;
            case Kind.Peanut:
                r.axes = Vector3.one;
                r.lobeOffset = R(ref s, 0.38f, 0.5f);
                r.lobeR1 = R(ref s, 0.62f, 0.72f);
                r.lobeR2 = R(ref s, 0.5f, 0.64f);
                break;
        }
        r.lumpAmp = R(ref s, 0.1f, 0.2f);
        r.lumpFreq = R(ref s, 1.1f, 1.7f);
        int cuts = r.kind == Kind.Blocky ? (int)R(ref s, 4f, 8f) : (int)R(ref s, 0f, 3.5f);
        r.cuts = new Vector4[cuts];
        for (int i = 0; i < cuts; i++) { var n = RDir(ref s); r.cuts[i] = new Vector4(n.x, n.y, n.z, R(ref s, 0.78f, 0.95f)); }
        r.craters = MakeCraters(ref s, (int)R(ref s, 3f, 7f), 0.32f, 0.62f, (int)R(ref s, 110f, 170f), 0.035f, 0.3f, 1f);
        r.roughAmp = R(ref s, 0.012f, 0.022f);
        r.roughFreq = R(ref s, 6f, 9f);
        return r;
    }

    static Recipe RockRecipe(uint seed, int variant)
    {
        uint s = seed;
        var r = new Recipe { orient = RRot(ref s), noiseOff = new Vector3(R(ref s, 0f, 120f), R(ref s, 0f, 120f), R(ref s, 0f, 120f)), stretch = Vector3.one };
        // An even spread of kinds over the library (variant % 6), the details from the seed.
        switch (variant % 6)
        {
            case 0: r.kind = Kind.Potato; break;
            case 1: r.kind = Kind.Shard; break;
            case 2: r.kind = Kind.Elongated; break;
            case 3: r.kind = Kind.Blocky; break;
            case 4: r.kind = Kind.Flat; break;
            default: r.kind = R(ref s) < 0.5f ? Kind.Peanut : Kind.Potato; break;
        }
        r.axes = new Vector3(R(ref s, 1f, 1.2f), R(ref s, 0.9f, 1.05f), R(ref s, 0.8f, 1f));
        r.lumpAmp = R(ref s, 0.12f, 0.24f);
        r.lumpFreq = R(ref s, 1.2f, 2f);
        int cuts = 0;
        switch (r.kind)
        {
            case Kind.Shard: r.stretch = new Vector3(R(ref s, 1.2f, 1.6f), R(ref s, 0.45f, 0.65f), 1f); cuts = (int)R(ref s, 6f, 10f); break;
            case Kind.Elongated: r.stretch = new Vector3(R(ref s, 1.6f, 2.1f), 1f, R(ref s, 0.8f, 1f)); cuts = (int)R(ref s, 1f, 4f); break;
            case Kind.Blocky: cuts = (int)R(ref s, 6f, 10f); break;
            case Kind.Flat: r.stretch = new Vector3(1.15f, R(ref s, 0.5f, 0.65f), 1.1f); cuts = (int)R(ref s, 2f, 5f); break;
            case Kind.Peanut: r.lobeOffset = R(ref s, 0.4f, 0.52f); r.lobeR1 = R(ref s, 0.6f, 0.7f); r.lobeR2 = R(ref s, 0.5f, 0.62f); cuts = (int)R(ref s, 0f, 3f); break;
            default: cuts = (int)R(ref s, 1f, 4f); break;
        }
        r.cuts = new Vector4[cuts];
        for (int i = 0; i < cuts; i++) { var n = RDir(ref s); r.cuts[i] = new Vector4(n.x, n.y, n.z, R(ref s, 0.7f, 0.92f)); }
        // Every third rock is a cratered one; the rest get a couple of dents at most.
        bool cratered = variant % 3 == 0;
        r.craters = MakeCraters(ref s, cratered ? (int)R(ref s, 2f, 4f) : (int)R(ref s, 0f, 2f), 0.3f, 0.6f,
                                cratered ? (int)R(ref s, 8f, 14f) : 0, 0.18f, 0.3f, cratered ? 1.2f : 0.9f);
        r.roughAmp = R(ref s, 0.02f, 0.035f);
        r.roughFreq = R(ref s, 3.5f, 5.5f);
        return r;
    }

    /// `big` craters with angular radius in [bigMin, bigMax] (radians), then `small` ones from a power
    /// law in [smallMin, smallMax]: older (bigger) first, so younger craters are carved over them.
    static Crater[] MakeCraters(ref uint s, int big, float bigMin, float bigMax, int small, float smallMin, float smallMax, float depthScale)
    {
        var list = new Crater[big + small];
        for (int i = 0; i < list.Length; i++)
        {
            float a = i < big
                ? R(ref s, bigMin, bigMax)
                : smallMin * Mathf.Pow(smallMax / smallMin, Mathf.Pow(R(ref s), 2.4f));
            list[i] = new Crater
            {
                c = RDir(ref s),
                a = a,
                cosReach = Mathf.Cos(Mathf.Min(Mathf.PI, a * 2f)),
                // Simple craters: depth ~ 0.2 of the diameter (2a radii); the biggest a little shallower.
                depth = a * R(ref s, 0.26f, 0.38f) * (a > 0.3f ? 0.75f : 1f) * depthScale,
                rim = a * R(ref s, 0.07f, 0.12f) * depthScale,
                flat = a > 0.22f ? R(ref s, 0.55f, 0.75f) : 1f,
            };
        }
        // Order by size, big first (insertion sort; a few hundred at most, once per mesh).
        for (int i = 1; i < list.Length; i++)
        {
            var x = list[i]; int j = i - 1;
            while (j >= 0 && list[j].a < x.a) { list[j + 1] = list[j]; j--; }
            list[j + 1] = x;
        }
        return list;
    }

    // ============================================================================================
    // BUILD
    // ============================================================================================

    static float Noise(Vector3 p) => SphereNoise.Noise(p.x, p.y, p.z);

    static float Fbm(Vector3 p, int oct)
    {
        float sum = 0f, amp = 1f, norm = 0f;
        for (int o = 0; o < oct; o++)
        {
            sum += amp * Noise(p + new Vector3(o * 17.31f, o * 5.77f, o * 11.13f));
            norm += amp; amp *= 0.5f; p *= 2.03f;
        }
        return sum / norm;
    }

    /// Distance from the centre along unit direction d to the ellipsoid / lobes of the recipe.
    static float BaseRadius(in Recipe r, Vector3 dl)
    {
        if (r.kind == Kind.Peanut)
        {
            // Two spheres on the local x axis, centres +-offset; the ray from the origin always starts
            // inside both (offset < radius), so the far root exists. Smooth max keeps a soft waist.
            float t1 = RaySphereFar(dl, new Vector3(r.lobeOffset, 0f, 0f), r.lobeR1);
            float t2 = RaySphereFar(dl, new Vector3(-r.lobeOffset * 0.9f, 0f, 0f), r.lobeR2);
            return SmoothMax(t1, t2, 0.12f) * 1.15f;
        }
        Vector3 q = new Vector3(dl.x / r.axes.x, dl.y / r.axes.y, dl.z / r.axes.z);
        return 1f / Mathf.Max(1e-4f, q.magnitude);
    }

    static float RaySphereFar(Vector3 d, Vector3 c, float rad)
    {
        float b = Vector3.Dot(d, c);
        float disc = b * b - c.sqrMagnitude + rad * rad;
        return b + Mathf.Sqrt(Mathf.Max(0f, disc));
    }

    static float SmoothMax(float a, float b, float k) => -SmoothMin(-a, -b, k);
    static float SmoothMin(float a, float b, float k)
    {
        float h = Mathf.Clamp01(0.5f + 0.5f * (b - a) / k);
        return Mathf.Lerp(b, a, h) - k * h * (1f - h);
    }

    /// Radius (and cavity / rim) for a unit direction. `minA` = smallest crater the mesh can show.
    static float Radius(in Recipe r, Vector3 d, float minA, out float cavity, out float rimV)
    {
        Vector3 dl = Quaternion.Inverse(r.orient) * d;
        float rad = BaseRadius(r, dl);
        rad *= 1f + r.lumpAmp * Fbm(d * r.lumpFreq + r.noiseOff, 3);

        // Plane cuts: flat fractured faces.
        for (int i = 0; i < r.cuts.Length; i++)
        {
            var c = r.cuts[i];
            float dn = d.x * c.x + d.y * c.y + d.z * c.z;
            if (dn <= 0.05f) continue;
            rad = SmoothMin(rad, c.w / dn, 0.06f);
        }

        // Craters (in units of the local radius, so a crater on a lobe scales with it).
        float h = 0f; cavity = 0f; rimV = 0f;
        for (int i = 0; i < r.craters.Length; i++)
        {
            ref readonly var cr = ref r.craters[i];
            if (cr.a < minA) continue;
            float dot = Vector3.Dot(d, cr.c);
            if (dot <= cr.cosReach) continue;
            float x = Mathf.Acos(Mathf.Clamp(dot, -1f, 1f)) / cr.a;
            float hc, w;
            if (x < 1f)
            {
                float bowl = -cr.depth + (cr.depth + cr.rim) * x * x;
                hc = Mathf.Max(bowl, -cr.depth * cr.flat);
                w = 1f;
                cavity = Mathf.Max(cavity, Mathf.Clamp01(-hc / Mathf.Max(1e-4f, cr.depth)) * Mathf.Clamp01(cr.a * 6f));
                rimV = Mathf.Max(rimV, Mathf.SmoothStep(0.75f, 1f, x) * Mathf.Clamp01(cr.a * 6f));
            }
            else
            {
                float t = (x - 1f) / 0.9f;
                if (t >= 1f) continue;
                float f = 1f - t;
                hc = cr.rim * f * f * f;
                w = f * f;
                rimV = Mathf.Max(rimV, f * f * f * f * Mathf.Clamp01(cr.a * 6f));
            }
            // Younger craters partly erase older relief under them.
            h = h * (1f - 0.6f * w) + hc;
        }
        rad *= 1f + h;
        rad *= 1f + r.roughAmp * Fbm(d * r.roughFreq + r.noiseOff * 1.7f, 3);
        return rad;
    }

    static Mesh Build(in Recipe r, int subdiv, bool body, string name)
    {
        var ico = Icosphere(subdiv);
        var dirs = ico.verts;
        int n = dirs.Length;
        // Smallest crater worth carving: about two vertex spacings (edge ~ 1.1 / 2^subdiv radians).
        float minA = 2.2f / (1 << subdiv);

        var pos = new Vector3[n];
        var col = new Color32[n];
        var uv = new Vector2[n];
        var rr = new float[n];
        float rmin = float.MaxValue, rmax = 0f;
        for (int i = 0; i < n; i++)
        {
            Vector3 d = dirs[i];
            float rad = Radius(r, d, minA, out float cav, out float rim);
            rr[i] = rad;
            rmin = Mathf.Min(rmin, rad); rmax = Mathf.Max(rmax, rad);
            float mott = Mathf.Clamp01(0.5f + 0.9f * Fbm(d * 2.3f + r.noiseOff * 0.6f, 2));
            col[i] = new Color32((byte)(cav * 255f), (byte)(Mathf.Clamp01(rim) * 255f), (byte)(mott * 255f), 255);
            uv[i] = SphereNoise.UV(d);
        }

        if (body)
        {
            // Into BodyMinR..BodyMaxR of the 0.5 sphere: proportional when the shape already fits,
            // compressed linearly when it does not.
            float hi = BodyMaxR, lo = Mathf.Max(BodyMinR, BodyMaxR * rmin / Mathf.Max(1e-4f, rmax));
            for (int i = 0; i < n; i++)
            {
                float t = rmax > rmin ? (rr[i] - rmin) / (rmax - rmin) : 1f;
                pos[i] = dirs[i] * (0.5f * Mathf.Lerp(lo, hi, t));
            }
        }
        else
        {
            // Unit radius (max), then the rock's stretch, then back to a max extent of ~1.05.
            float inv = 1f / Mathf.Max(1e-4f, rmax);
            float ext = 0f;
            for (int i = 0; i < n; i++)
            {
                Vector3 p = dirs[i] * (rr[i] * inv);
                p = Vector3.Scale(p, r.stretch);
                pos[i] = p;
                ext = Mathf.Max(ext, p.magnitude);
            }
            float k = 1.05f / Mathf.Max(1e-4f, ext);
            for (int i = 0; i < n; i++) pos[i] *= k;
        }

        var m = new Mesh { name = name };
        if (n > 65000) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        m.vertices = pos;
        m.colors32 = col;
        m.uv = uv;
        m.triangles = ico.tris;
        m.RecalculateNormals();
        m.RecalculateTangents();
        m.RecalculateBounds();
        // Bodies stay readable (OrbitController.FindSubstellar reads vertices/uv); rocks are GPU-only.
        m.UploadMeshData(!body);
        return m;
    }

    // ---- icosphere templates (unit directions + outward-wound triangles), per subdivision level ----

    sealed class Ico { public Vector3[] verts; public int[] tris; }
    static readonly Ico[] icos = new Ico[6];

    static Ico Icosphere(int level)
    {
        level = Mathf.Clamp(level, 0, 5);
        if (icos[level] != null) return icos[level];
        float t = (1f + Mathf.Sqrt(5f)) * 0.5f;
        var v = new List<Vector3>
        {
            new Vector3(-1, t, 0), new Vector3(1, t, 0), new Vector3(-1, -t, 0), new Vector3(1, -t, 0),
            new Vector3(0, -1, t), new Vector3(0, 1, t), new Vector3(0, -1, -t), new Vector3(0, 1, -t),
            new Vector3(t, 0, -1), new Vector3(t, 0, 1), new Vector3(-t, 0, -1), new Vector3(-t, 0, 1),
        };
        for (int i = 0; i < v.Count; i++) v[i] = v[i].normalized;
        var f = new List<int>
        {
            0,11,5, 0,5,1, 0,1,7, 0,7,10, 0,10,11, 1,5,9, 5,11,4, 11,10,2, 10,7,6, 7,1,8,
            3,9,4, 3,4,2, 3,2,6, 3,6,8, 3,8,9, 4,9,5, 2,4,11, 6,2,10, 8,6,7, 9,8,1,
        };
        var mid = new Dictionary<long, int>();
        for (int l = 0; l < level; l++)
        {
            mid.Clear();
            var nf = new List<int>(f.Count * 4);
            for (int i = 0; i < f.Count; i += 3)
            {
                int a = f[i], b = f[i + 1], c = f[i + 2];
                int ab = Mid(v, mid, a, b), bc = Mid(v, mid, b, c), ca = Mid(v, mid, c, a);
                nf.Add(a); nf.Add(ab); nf.Add(ca);
                nf.Add(b); nf.Add(bc); nf.Add(ab);
                nf.Add(c); nf.Add(ca); nf.Add(bc);
                nf.Add(ab); nf.Add(bc); nf.Add(ca);
            }
            f = nf;
        }
        var tris = f.ToArray();
        // Unity's front face is the one whose cross(b - a, c - a) points at the viewer: wind every
        // triangle outward whatever the table above used.
        for (int i = 0; i < tris.Length; i += 3)
        {
            Vector3 a = v[tris[i]], b = v[tris[i + 1]], c = v[tris[i + 2]];
            if (Vector3.Dot(Vector3.Cross(b - a, c - a), a + b + c) < 0f) { int tmp = tris[i + 1]; tris[i + 1] = tris[i + 2]; tris[i + 2] = tmp; }
        }
        return icos[level] = new Ico { verts = v.ToArray(), tris = tris };
    }

    static int Mid(List<Vector3> v, Dictionary<long, int> mid, int a, int b)
    {
        long k = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
        if (mid.TryGetValue(k, out int idx)) return idx;
        v.Add(((v[a] + v[b]) * 0.5f).normalized);
        mid[k] = v.Count - 1;
        return v.Count - 1;
    }
}
