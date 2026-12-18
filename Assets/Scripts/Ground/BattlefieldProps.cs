using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// BATTLEFIELD PROPS AND THE INSTANCED DRAWER (2026-12-18, docs/ground-warfare-design.md §3.3, §11; G3).
///
/// Design §3.3: "Cover types are shown by props, not just by ground colour. Placeholder primitives come
/// first; real models can be swapped in at one point, the way SurfaceBuildings3D.Shape() works today."
/// §11: "Props are GPU-instanced per type (trees, rocks, crops)."
///
/// BattlefieldInstancer collects every placeholder part (box, cylinder, sphere, cone, capsule) of the
/// field, props and structures alike, as world matrices batched by (shape, colour), and draws each batch
/// with Graphics.RenderMeshInstanced: a 24 x 24 cell forest is a few dozen draw calls.
///
/// BattlefieldProps.Scatter places props per tile from one table (Scatters: per terrain, which props at
/// what density per tile and what size). BattlefieldProps.Emit is THE MODEL SWAP POINT: it is the only
/// place that says what a prop looks like (its parts). Replace a case's parts with a real mesh (add a
/// Shape, or give the instancer a Mesh) and nothing else changes.
public sealed class BattlefieldInstancer
{
    public enum Shape { Cube, Cylinder, Sphere, Cone, Capsule }

    static Mesh[] meshes;
    readonly Dictionary<long, List<Matrix4x4>> batches = new Dictionary<long, List<Matrix4x4>>();
    readonly Dictionary<int, Material> mats = new Dictionary<int, Material>();
    readonly Dictionary<long, Matrix4x4[]> frozen = new Dictionary<long, Matrix4x4[]>();
    public int Count { get; private set; }
    public int Batches => batches.Count + models.Count;

    // 2026-12-18: whole building models from BuildingModels (one shared mesh per model, instanced per
    // (mesh, owner tint)). The meshes and the material belong to the library: never destroyed here.
    sealed class ModelBatch { public Mesh mesh; public Material mat; public MaterialPropertyBlock mpb; public List<Matrix4x4> list = new List<Matrix4x4>(); public Matrix4x4[] frozen; }
    readonly Dictionary<long, ModelBatch> models = new Dictionary<long, ModelBatch>();

    /// Add one instance of a library model (BuildingModels) with the owner's tint (a = strength).
    public void AddModel(Mesh mesh, Material mat, Matrix4x4 m, Color tint)
    {
        if (mesh == null || mat == null) return;
        int tk = (Mathf.RoundToInt(Mathf.Clamp01(tint.r) * 63) << 18) | (Mathf.RoundToInt(Mathf.Clamp01(tint.g) * 63) << 12)
               | (Mathf.RoundToInt(Mathf.Clamp01(tint.b) * 63) << 6) | Mathf.RoundToInt(Mathf.Clamp01(tint.a) * 63);
        long key = ((long)mesh.GetInstanceID() << 32) | (uint)tk;
        if (!models.TryGetValue(key, out var b))
        {
            b = new ModelBatch { mesh = mesh, mat = mat, mpb = new MaterialPropertyBlock() };
            b.mpb.SetColor(BuildingModels.TintId, tint);
            b.mpb.SetVector(BuildingModels.GlobeCentreId, Vector4.zero);
            models[key] = b;
        }
        b.list.Add(m);
        Count++;
    }

    static void EnsureMeshes()
    {
        if (meshes != null && meshes[0] != null) return;
        meshes = new Mesh[5];
        meshes[0] = PrimitiveMesh(PrimitiveType.Cube);
        meshes[1] = PrimitiveMesh(PrimitiveType.Cylinder);
        meshes[2] = PrimitiveMesh(PrimitiveType.Sphere);
        meshes[3] = ConeMesh(12);
        meshes[4] = PrimitiveMesh(PrimitiveType.Capsule);
    }

    static Mesh PrimitiveMesh(PrimitiveType t)
    {
        var go = GameObject.CreatePrimitive(t);
        var m = go.GetComponent<MeshFilter>().sharedMesh;
        Object.Destroy(go);
        return m;
    }

    /// Cone: base radius 0.5 at y = 0, tip at y = 1.
    static Mesh ConeMesh(int seg)
    {
        var v = new List<Vector3>(); var n = new List<Vector3>(); var tri = new List<int>();
        float slope = 0.5f;   // radius / height
        for (int i = 0; i < seg; i++)
        {
            float a0 = i * Mathf.PI * 2f / seg, a1 = (i + 1) * Mathf.PI * 2f / seg, am = (a0 + a1) * 0.5f;
            Vector3 p0 = new Vector3(Mathf.Cos(a0) * 0.5f, 0, Mathf.Sin(a0) * 0.5f), p1 = new Vector3(Mathf.Cos(a1) * 0.5f, 0, Mathf.Sin(a1) * 0.5f);
            Vector3 n0 = new Vector3(Mathf.Cos(a0), slope, Mathf.Sin(a0)).normalized, n1 = new Vector3(Mathf.Cos(a1), slope, Mathf.Sin(a1)).normalized;
            Vector3 nm = new Vector3(Mathf.Cos(am), slope, Mathf.Sin(am)).normalized;
            int b = v.Count;
            v.Add(p0); v.Add(Vector3.up); v.Add(p1); n.Add(n0); n.Add(nm); n.Add(n1);
            tri.Add(b); tri.Add(b + 1); tri.Add(b + 2);
            int c = v.Count;   // base
            v.Add(Vector3.zero); v.Add(p0); v.Add(p1); n.Add(Vector3.down); n.Add(Vector3.down); n.Add(Vector3.down);
            tri.Add(c); tri.Add(c + 1); tri.Add(c + 2);
        }
        // Wind the side triangles outward (Unity: clockwise seen from outside).
        for (int i = 0; i < tri.Count; i += 3)
        {
            Vector3 a = v[tri[i]], b2 = v[tri[i + 1]], c2 = v[tri[i + 2]];
            Vector3 fn = Vector3.Cross(b2 - a, c2 - a);
            if (Vector3.Dot(fn, n[tri[i]] + n[tri[i + 1]] + n[tri[i + 2]]) < 0f) { int t = tri[i + 1]; tri[i + 1] = tri[i + 2]; tri[i + 2] = t; }
        }
        var m = new Mesh { name = "BattlefieldCone" };
        m.SetVertices(v); m.SetNormals(n); m.SetTriangles(tri, 0); m.RecalculateBounds();
        return m;
    }

    static int ColourKey(Color c, bool emissive)
        => (Mathf.RoundToInt(Mathf.Clamp01(c.r) * 31) << 11) | (Mathf.RoundToInt(Mathf.Clamp01(c.g) * 31) << 6)
         | (Mathf.RoundToInt(Mathf.Clamp01(c.b) * 31) << 1) | (emissive ? 1 : 0);

    // ---- adding parts --------------------------------------------------------------------------

    public void Add(Shape s, Color c, Matrix4x4 m, bool emissive = false)
    {
        int ck = ColourKey(c, emissive);
        if (!mats.ContainsKey(ck)) mats[ck] = MakeMat(c, emissive);
        long key = ((long)s << 32) | (uint)ck;
        if (!batches.TryGetValue(key, out var l)) batches[key] = l = new List<Matrix4x4>(256);
        l.Add(m);
        Count++;
    }

    /// A box standing on `bottom` (world), size in metres, turned by yaw (and optionally pitch/roll).
    public void Box(Vector3 bottom, Vector3 size, float yaw, Color c, float pitch = 0f, float roll = 0f, bool emissive = false)
    {
        var rot = Quaternion.Euler(pitch, yaw, roll);
        Add(Shape.Cube, c, Matrix4x4.TRS(bottom + rot * new Vector3(0f, size.y * 0.5f, 0f), rot, size), emissive);
    }

    public void BoxAt(Vector3 centre, Quaternion rot, Vector3 size, Color c, bool emissive = false)
        => Add(Shape.Cube, c, Matrix4x4.TRS(centre, rot, size), emissive);

    public void Cylinder(Vector3 bottom, float diameter, float height, Color c, bool emissive = false)
        => Add(Shape.Cylinder, c, Matrix4x4.TRS(bottom + new Vector3(0f, height * 0.5f, 0f), Quaternion.identity, new Vector3(diameter, height * 0.5f, diameter)), emissive);

    public void CylinderAt(Vector3 centre, Quaternion rot, float diameter, float length, Color c)
        => Add(Shape.Cylinder, c, Matrix4x4.TRS(centre, rot, new Vector3(diameter, length * 0.5f, diameter)));

    public void Sphere(Vector3 centre, Vector3 size, Color c, bool emissive = false, float yaw = 0f)
        => Add(Shape.Sphere, c, Matrix4x4.TRS(centre, Quaternion.Euler(0f, yaw, 0f), size), emissive);

    public void Cone(Vector3 bottom, float diameter, float height, Color c, bool emissive = false, float tilt = 0f, float yaw = 0f)
        => Add(Shape.Cone, c, Matrix4x4.TRS(bottom, Quaternion.Euler(tilt, yaw, 0f), new Vector3(diameter, height, diameter)), emissive);

    public void Capsule(Vector3 centre, Quaternion rot, float diameter, float length, Color c)
        => Add(Shape.Capsule, c, Matrix4x4.TRS(centre, rot, new Vector3(diameter, length * 0.5f, diameter)));

    // ---- drawing -------------------------------------------------------------------------------

    static Material MakeMat(Color c, bool emissive)
    {
        var sh = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
        var m = new Material(sh) { enableInstancing = true, name = "BattlefieldPart" };
        m.color = c;
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.15f);
        if (emissive && m.HasProperty("_EmissionColor"))
        {
            m.EnableKeyword("_EMISSION");
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            m.SetColor("_EmissionColor", c * 1.6f);
        }
        return m;
    }

    /// Freeze the lists into arrays (call once after building).
    public void Seal()
    {
        EnsureMeshes();
        frozen.Clear();
        foreach (var kv in batches) frozen[kv.Key] = kv.Value.ToArray();
        foreach (var b in models.Values) b.frozen = b.list.ToArray();
    }

    public void Draw(Bounds bounds, bool shadows)
    {
        foreach (var b in models.Values)
        {
            var arr = b.frozen;
            if (arr == null || arr.Length == 0 || b.mesh == null) continue;
            var rp = new RenderParams(b.mat)
            {
                worldBounds = bounds,
                shadowCastingMode = shadows ? ShadowCastingMode.On : ShadowCastingMode.Off,
                receiveShadows = true,
                matProps = b.mpb,
            };
            for (int start = 0; start < arr.Length; start += 1023)
                Graphics.RenderMeshInstanced(rp, b.mesh, 0, arr, Mathf.Min(1023, arr.Length - start), start);
        }
        if (frozen.Count == 0) return;
        EnsureMeshes();
        foreach (var kv in frozen)
        {
            var arr = kv.Value;
            var mesh = meshes[(int)(kv.Key >> 32)];
            var mat = mats[(int)(kv.Key & 0xffffffff)];
            var rp = new RenderParams(mat)
            {
                worldBounds = bounds,
                shadowCastingMode = shadows ? ShadowCastingMode.On : ShadowCastingMode.Off,
                receiveShadows = true,
            };
            for (int start = 0; start < arr.Length; start += 1023)
                Graphics.RenderMeshInstanced(rp, mesh, 0, arr, Mathf.Min(1023, arr.Length - start), start);
        }
    }

    public void Dispose()
    {
        foreach (var m in mats.Values) if (m != null) Object.Destroy(m);
        mats.Clear(); batches.Clear(); frozen.Clear(); models.Clear();
    }

    /// Start building (meshes are needed before the first Seal; primitives come from the engine).
    public void Begin() => EnsureMeshes();
}

/// Terrain props: what grows or lies on each terrain, and what each prop looks like.
public static class BattlefieldProps
{
    public enum Kind { BroadTree, JungleTree, Conifer, Bush, Rock, Boulder, Reed, Crystal, IceChunk, Cactus, Vent, MetalPlate, DeadTree, PalmTree }

    public struct Scatter
    {
        public Kind kind; public float density; public float sMin, sMax;
        public Scatter(Kind k, float d, float a, float b) { kind = k; density = d; sMin = a; sMax = b; }
    }

    static Scatter[][] table;

    /// THE TABLE: per terrain, which props, how many per battle tile (0..1), and their size range.
    static void Build()
    {
        int n = System.Enum.GetValues(typeof(TerrainType)).Length;
        table = new Scatter[n][];
        for (int i = 0; i < n; i++) table[i] = new Scatter[0];
        void S(TerrainType t, params Scatter[] s) => table[(int)t] = s;
        S(TerrainType.Plains, new Scatter(Kind.Rock, 0.004f, 0.4f, 1f), new Scatter(Kind.Bush, 0.01f, 0.6f, 1.2f), new Scatter(Kind.BroadTree, 0.002f, 0.8f, 1.2f));
        S(TerrainType.Grassland, new Scatter(Kind.Bush, 0.012f, 0.6f, 1.1f), new Scatter(Kind.Rock, 0.003f, 0.4f, 0.9f));
        S(TerrainType.Steppe, new Scatter(Kind.Bush, 0.008f, 0.5f, 0.9f), new Scatter(Kind.Rock, 0.006f, 0.4f, 1f));
        S(TerrainType.Savanna, new Scatter(Kind.BroadTree, 0.006f, 0.9f, 1.4f), new Scatter(Kind.Bush, 0.01f, 0.6f, 1f));
        S(TerrainType.Forest, new Scatter(Kind.BroadTree, 0.11f, 0.8f, 1.35f), new Scatter(Kind.Bush, 0.03f, 0.6f, 1.1f));
        S(TerrainType.Taiga, new Scatter(Kind.Conifer, 0.10f, 0.8f, 1.4f), new Scatter(Kind.Rock, 0.004f, 0.5f, 1f));
        S(TerrainType.Jungle, new Scatter(Kind.JungleTree, 0.17f, 0.9f, 1.5f), new Scatter(Kind.Bush, 0.08f, 0.8f, 1.4f), new Scatter(Kind.PalmTree, 0.02f, 0.8f, 1.2f));
        S(TerrainType.Hills, new Scatter(Kind.Rock, 0.012f, 0.5f, 1.3f), new Scatter(Kind.Bush, 0.01f, 0.6f, 1f), new Scatter(Kind.BroadTree, 0.006f, 0.8f, 1.2f));
        S(TerrainType.Highlands, new Scatter(Kind.Rock, 0.016f, 0.6f, 1.4f), new Scatter(Kind.Boulder, 0.004f, 0.6f, 1.2f), new Scatter(Kind.Bush, 0.006f, 0.5f, 0.9f));
        S(TerrainType.Mountains, new Scatter(Kind.Boulder, 0.025f, 0.7f, 1.8f), new Scatter(Kind.Rock, 0.03f, 0.5f, 1.4f), new Scatter(Kind.Conifer, 0.006f, 0.6f, 1f));
        S(TerrainType.Canyon, new Scatter(Kind.Boulder, 0.02f, 0.6f, 1.5f), new Scatter(Kind.Rock, 0.02f, 0.5f, 1.2f));
        S(TerrainType.Swamp, new Scatter(Kind.Reed, 0.14f, 0.7f, 1.3f), new Scatter(Kind.DeadTree, 0.012f, 0.8f, 1.3f), new Scatter(Kind.BroadTree, 0.01f, 0.8f, 1.1f));
        S(TerrainType.Desert, new Scatter(Kind.Rock, 0.003f, 0.4f, 1f), new Scatter(Kind.Cactus, 0.002f, 0.7f, 1.2f));
        S(TerrainType.SaltFlat, new Scatter(Kind.Rock, 0.0008f, 0.3f, 0.6f));
        S(TerrainType.Tundra, new Scatter(Kind.Rock, 0.008f, 0.4f, 1f), new Scatter(Kind.Bush, 0.008f, 0.4f, 0.7f));
        S(TerrainType.Snow, new Scatter(Kind.Rock, 0.004f, 0.4f, 1f));
        S(TerrainType.Glacier, new Scatter(Kind.IceChunk, 0.012f, 0.6f, 1.6f));
        S(TerrainType.Ice, new Scatter(Kind.IceChunk, 0.01f, 0.5f, 1.4f));
        S(TerrainType.FrozenSea, new Scatter(Kind.IceChunk, 0.008f, 0.5f, 1.6f));
        S(TerrainType.Beach, new Scatter(Kind.Rock, 0.002f, 0.4f, 0.8f), new Scatter(Kind.PalmTree, 0.002f, 0.8f, 1.1f));
        S(TerrainType.Island, new Scatter(Kind.PalmTree, 0.02f, 0.8f, 1.2f), new Scatter(Kind.Bush, 0.02f, 0.6f, 1f));
        S(TerrainType.Crater, new Scatter(Kind.Rock, 0.012f, 0.4f, 1.2f), new Scatter(Kind.Boulder, 0.004f, 0.6f, 1.3f));
        S(TerrainType.Barren, new Scatter(Kind.Rock, 0.01f, 0.4f, 1.1f), new Scatter(Kind.Boulder, 0.002f, 0.6f, 1.2f));
        S(TerrainType.Regolith, new Scatter(Kind.Rock, 0.006f, 0.3f, 0.9f));
        S(TerrainType.Badlands, new Scatter(Kind.Boulder, 0.008f, 0.6f, 1.4f), new Scatter(Kind.Rock, 0.012f, 0.4f, 1f));
        S(TerrainType.Wasteland, new Scatter(Kind.Rock, 0.008f, 0.4f, 1f), new Scatter(Kind.DeadTree, 0.003f, 0.7f, 1.1f));
        S(TerrainType.AshWaste, new Scatter(Kind.Rock, 0.006f, 0.4f, 1f), new Scatter(Kind.DeadTree, 0.002f, 0.7f, 1.1f));
        S(TerrainType.LavaRock, new Scatter(Kind.Rock, 0.012f, 0.4f, 1.2f), new Scatter(Kind.Boulder, 0.003f, 0.5f, 1f));
        S(TerrainType.ObsidianFlat, new Scatter(Kind.Rock, 0.006f, 0.4f, 1f));
        S(TerrainType.CrackedGround, new Scatter(Kind.Rock, 0.008f, 0.4f, 1f));
        S(TerrainType.GeyserField, new Scatter(Kind.Vent, 0.004f, 0.7f, 1.4f), new Scatter(Kind.Rock, 0.006f, 0.4f, 0.9f));
        S(TerrainType.CryoVolcano, new Scatter(Kind.Vent, 0.004f, 0.7f, 1.4f), new Scatter(Kind.IceChunk, 0.006f, 0.5f, 1f));
        S(TerrainType.CrystalField, new Scatter(Kind.Crystal, 0.045f, 0.6f, 1.8f));
        S(TerrainType.MetallicCrust, new Scatter(Kind.MetalPlate, 0.02f, 0.7f, 1.4f), new Scatter(Kind.Rock, 0.004f, 0.4f, 0.9f));
        // Dunes, oceans, lava, storms: no props (the ground itself is the look).
    }

    public static Scatter[] For(TerrainType t)
    {
        if (table == null) Build();
        int i = (int)t;
        return i >= 0 && i < table.Length ? table[i] : new Scatter[0];
    }

    static float Hash01(int x, int y, int salt)
    {
        unchecked
        {
            uint h = (uint)(x * 73856093) ^ (uint)(y * 19349663) ^ (uint)(salt * 83492791);
            h ^= h >> 13; h *= 0x5bd1e995; h ^= h >> 15;
            return (h & 0xffffff) / 16777216f;
        }
    }

    /// Scatter props over every free tile (not road, structure, water or lava).
    public static int ScatterAll(BattlefieldData d, BattlefieldInstancer inst, int seed)
    {
        int placed = 0;
        float t = BattlefieldScale.TileMetres;
        byte block = (byte)(BattlefieldData.TileFlag.Road | BattlefieldData.TileFlag.Structure | BattlefieldData.TileFlag.Water
                          | BattlefieldData.TileFlag.Lava | BattlefieldData.TileFlag.Paved | BattlefieldData.TileFlag.Crops);
        for (int tz = 0; tz < d.tilesX; tz++)
            for (int tx = 0; tx < d.tilesX; tx++)
            {
                int i = tz * d.tilesX + tx;
                if ((d.tileFlags[i] & block) != 0) continue;
                var list = For(d.tileType[i]);
                if (list.Length == 0) continue;
                for (int s = 0; s < list.Length; s++)
                {
                    var sc = list[s];
                    if (Hash01(tx, tz, seed + s * 101) >= sc.density) continue;
                    float jx = Hash01(tx, tz, seed + 7 + s), jz = Hash01(tx, tz, seed + 13 + s);
                    float x = (tx + jx) * t, z = (tz + jz) * t;
                    float scale = Mathf.Lerp(sc.sMin, sc.sMax, Hash01(tx, tz, seed + 29 + s));
                    float yaw = Hash01(tx, tz, seed + 31 + s) * 360f;
                    float snow = 0f;
                    if (d.cells.TryGetValue(d.tileCell[i], out var bc) && bc.celsius < -4f) snow = Mathf.Clamp01((-4f - bc.celsius) / 12f);
                    Emit(inst, sc.kind, d.World(x, z), scale, yaw, Hash01(tx, tz, seed + 41 + s), snow);
                    placed++;
                    break;   // one prop per tile
                }
            }
        return placed;
    }

    static readonly Color[] Leaf = { new Color(0.16f, 0.36f, 0.12f), new Color(0.22f, 0.42f, 0.14f), new Color(0.13f, 0.30f, 0.10f) };
    static readonly Color[] Jungle = { new Color(0.08f, 0.34f, 0.12f), new Color(0.12f, 0.40f, 0.10f), new Color(0.06f, 0.28f, 0.10f) };
    static readonly Color[] Needle = { new Color(0.09f, 0.24f, 0.14f), new Color(0.12f, 0.28f, 0.16f) };
    static readonly Color[] Stone = { new Color(0.45f, 0.43f, 0.40f), new Color(0.38f, 0.37f, 0.36f), new Color(0.52f, 0.49f, 0.44f) };
    static readonly Color Bark = new Color(0.30f, 0.22f, 0.15f);
    static readonly Color Snow = new Color(0.90f, 0.92f, 0.95f);

    static Color Pick(Color[] p, float r) => p[Mathf.Min(p.Length - 1, (int)(r * p.Length))];
    static Color Snowy(Color c, float snow) => snow > 0.05f ? Color.Lerp(c, Snow, Mathf.Round(snow * 2f) * 0.3f) : c;

    /// THE MODEL SWAP POINT for terrain props: the parts each prop is drawn with. `p` is the ground
    /// point (world), `s` a size multiplier, `r` a 0..1 random for variation, `snow` 0..1 for cold worlds.
    public static void Emit(BattlefieldInstancer inst, Kind k, Vector3 p, float s, float yaw, float r, float snow)
    {
        switch (k)
        {
            case Kind.BroadTree:
            {
                float h = 7f * s;
                inst.Cylinder(p + Vector3.down * 0.3f, 0.5f * s, h * 0.55f, Bark);
                inst.Sphere(p + Vector3.up * h * 0.72f, new Vector3(4.6f, 4.0f, 4.6f) * s, Snowy(Pick(Leaf, r), snow), false, yaw);
                break;
            }
            case Kind.JungleTree:
            {
                float h = 13f * s;
                inst.Cylinder(p + Vector3.down * 0.3f, 0.7f * s, h * 0.8f, Bark);
                inst.Sphere(p + Vector3.up * h * 0.86f, new Vector3(7f, 3.6f, 7f) * s, Pick(Jungle, r), false, yaw);
                break;
            }
            case Kind.PalmTree:
            {
                float h = 8f * s;
                inst.Cylinder(p + Vector3.down * 0.3f, 0.35f * s, h, Bark);
                inst.Sphere(p + Vector3.up * h, new Vector3(4.5f, 1.2f, 4.5f) * s, Pick(Jungle, r), false, yaw);
                break;
            }
            case Kind.Conifer:
            {
                float h = 10f * s;
                inst.Cylinder(p + Vector3.down * 0.3f, 0.4f * s, h * 0.3f, Bark);
                inst.Cone(p + Vector3.up * h * 0.18f, 3.6f * s, h * 0.85f, Snowy(Pick(Needle, r), snow), false, 0f, yaw);
                break;
            }
            case Kind.DeadTree:
            {
                float h = 6f * s;
                inst.Cylinder(p + Vector3.down * 0.3f, 0.35f * s, h, new Color(0.28f, 0.25f, 0.22f));
                inst.Box(p + Vector3.up * h * 0.6f, new Vector3(0.18f, 2.4f, 0.18f) * s, yaw, new Color(0.28f, 0.25f, 0.22f), 0f, 40f);
                break;
            }
            case Kind.Bush:
                inst.Sphere(p + Vector3.up * 0.4f * s, new Vector3(1.8f, 1.2f, 1.8f) * s, Snowy(Pick(Leaf, r) * 0.9f, snow), false, yaw);
                break;
            case Kind.Rock:
                inst.Sphere(p + Vector3.up * 0.15f * s, new Vector3(1.2f, 0.7f, 0.9f) * s, Snowy(Pick(Stone, r), snow), false, yaw);
                break;
            case Kind.Boulder:
                inst.Sphere(p + Vector3.up * 0.6f * s, new Vector3(3.6f, 2.6f, 3.0f) * s, Snowy(Pick(Stone, r), snow), false, yaw);
                inst.Sphere(p + Quaternion.Euler(0f, yaw, 0f) * new Vector3(1.6f, 0.3f, 0.6f) * s, new Vector3(1.6f, 1.2f, 1.4f) * s, Pick(Stone, 1f - r), false, yaw);
                break;
            case Kind.Reed:
            {
                var c = Color.Lerp(new Color(0.42f, 0.45f, 0.22f), new Color(0.30f, 0.38f, 0.16f), r);
                for (int i = 0; i < 3; i++)
                {
                    var off = Quaternion.Euler(0f, yaw + i * 120f, 0f) * new Vector3(0.35f, 0f, 0f);
                    inst.Cylinder(p + off + Vector3.down * 0.2f, 0.08f * s, (1.6f + i * 0.3f) * s, c);
                }
                break;
            }
            case Kind.Crystal:
            {
                var c = Color.Lerp(new Color(0.55f, 0.35f, 0.95f), new Color(0.35f, 0.75f, 0.95f), r);
                inst.Cone(p + Vector3.down * 0.5f, 1.6f * s, 7f * s, c, true, 8f, yaw);
                inst.Cone(p + Quaternion.Euler(0f, yaw, 0f) * new Vector3(1.2f, -0.3f, 0f) * s, 1.0f * s, 4f * s, c, true, -18f, yaw + 60f);
                break;
            }
            case Kind.IceChunk:
                inst.Box(p + Vector3.down * 0.4f, new Vector3(2.4f, 1.6f, 1.8f) * s, yaw, new Color(0.78f, 0.88f, 0.96f), 12f * (r - 0.5f), 20f * (r - 0.5f));
                break;
            case Kind.Cactus:
                inst.Cylinder(p + Vector3.down * 0.2f, 0.5f * s, 3.2f * s, new Color(0.30f, 0.45f, 0.22f));
                inst.Cylinder(p + Quaternion.Euler(0f, yaw, 0f) * new Vector3(0.6f, 1.2f, 0f) * s, 0.35f * s, 1.3f * s, new Color(0.30f, 0.45f, 0.22f));
                break;
            case Kind.Vent:
                inst.Cone(p + Vector3.down * 0.4f, 4.5f * s, 2.2f * s, new Color(0.55f, 0.50f, 0.36f));
                inst.Cylinder(p + Vector3.up * 1.4f * s, 0.6f * s, 0.25f, new Color(0.9f, 0.85f, 0.6f), true);
                break;
            case Kind.MetalPlate:
                inst.Box(p + Vector3.down * 0.3f, new Vector3(4f, 0.6f, 3f) * s, yaw, Color.Lerp(new Color(0.50f, 0.52f, 0.56f), new Color(0.42f, 0.38f, 0.34f), r), 4f * (r - 0.5f), 6f * (r - 0.5f));
                break;
        }
    }
}
