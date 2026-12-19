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

    /// 2026-12-18: the field's trees, plants, rocks and grass (BattlefieldVegetation), drawn with the parts.
    public BattlefieldVegetation vegetation;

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
        vegetation?.Seal();
    }

    public void Draw(Bounds bounds, bool shadows)
    {
        vegetation?.Draw(Camera.main);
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
        vegetation?.Dispose(); vegetation = null;
    }

    /// Start building (meshes are needed before the first Seal; primitives come from the engine).
    public void Begin() => EnsureMeshes();
}

/// Terrain props: what grows or lies on each terrain, and what each prop looks like.
///
/// 2026-12-18 VEGETATION AND ROCK PASS. Jacob: "really work on trees and stuff too, and grass and different
/// terrains", then "Different kinds of rocks and plants and trees and grass and terrain." The table is now
/// per terrain, in two layers per tile (a CANOPY/ROCK layer: trees, boulders, outcrops; and a FLOOR layer:
/// shrubs, ferns, flowers, fungi, reeds), each entry a GROUP that Resolve turns into a species from
/// VegetationLibrary by the world (alien or native, temperature, the world's own common rock) and a random:
/// a temperate forest is oaks, maples, poplars and beeches with birches mixed in and the odd blossom tree, a
/// taiga is pine, spruce and fir by temperature, a canyon has sandstone boulders, hoodoos and the odd mesa.
/// Densities are clumped by noise (copses, glades, heath patches), rocks pile up on bedrock OUTCROPS
/// (BattlefieldGround.Outcrop, the same mask that greys the ground), the banks of water get river stones,
/// reeds and cattails, shallow swamp and lake water gets lily pads. Everything goes to the field's
/// BattlefieldVegetation (instanced, chunk-culled, LODs); grass is streamed by that layer, not placed here.
/// Without a vegetation layer (none attached) the old placeholder primitives are drawn (EmitPrimitive).
public static class BattlefieldProps
{
    public enum Kind { BroadTree, JungleTree, Conifer, Bush, Rock, Boulder, Reed, Crystal, IceChunk, Cactus, Vent, MetalPlate, DeadTree, PalmTree }

    public enum Group
    {
        None, Broadleaf, Conifer, Jungle, Palm, Savanna, Swamp, Dead, Burnt, Shrub, TundraShrub, Cactus, DesertPlant, DryScrub, Heath,
        Fern, JungleFloor, Flowers, Mushroom, Moss, Reeds, Bamboo,
        Rock, Boulder, Outcrop, Scree, RiverStone, Mesa, Hoodoo, Basalt, Obsidian, LavaRock, Ice, Serac, Crystal, Metal, AlienRock, Vent,
    }

    public struct Spawn
    {
        public Group g; public float density; public float sMin, sMax; public float clump;
        public Spawn(Group g, float d, float a, float b, float clump = 0.5f) { this.g = g; density = d; sMin = a; sMax = b; this.clump = clump; }
    }

    static Spawn[][] canopy, floor;

    static Spawn S(Group g, float d, float a = 0.8f, float b = 1.25f, float clump = 0.5f) => new Spawn(g, d, a, b, clump);

    /// THE TABLE: per terrain, the canopy/rock layer and the floor layer.
    static void Build()
    {
        int n = System.Enum.GetValues(typeof(TerrainType)).Length;
        canopy = new Spawn[n][]; floor = new Spawn[n][];
        for (int i = 0; i < n; i++) { canopy[i] = new Spawn[0]; floor[i] = new Spawn[0]; }
        void T(TerrainType t, Spawn[] c, Spawn[] f) { canopy[(int)t] = c ?? new Spawn[0]; floor[(int)t] = f ?? new Spawn[0]; }
        T(TerrainType.Plains, new[] { S(Group.Broadleaf, 0.003f, 0.9f, 1.3f, 0.9f), S(Group.Outcrop, 0.004f), S(Group.Rock, 0.003f, 0.3f, 0.7f), S(Group.Boulder, 0.0008f, 0.8f, 1.3f) },
                              new[] { S(Group.Shrub, 0.012f, 0.6f, 1.2f, 0.7f) });
        T(TerrainType.Grassland, new[] { S(Group.Outcrop, 0.005f), S(Group.Rock, 0.002f, 0.3f, 0.7f), S(Group.Broadleaf, 0.0015f, 0.9f, 1.3f, 0.9f) },
                                 new[] { S(Group.Shrub, 0.01f, 0.6f, 1.1f, 0.7f) });
        T(TerrainType.Steppe, new[] { S(Group.Rock, 0.005f, 0.3f, 0.8f), S(Group.Outcrop, 0.004f) },
                              new[] { S(Group.DryScrub, 0.012f, 0.7f, 1.2f), S(Group.Shrub, 0.003f, 0.5f, 0.9f) });
        T(TerrainType.Savanna, new[] { S(Group.Savanna, 0.006f, 0.8f, 1.35f, 0.8f), S(Group.Rock, 0.002f, 0.4f, 0.9f), S(Group.Outcrop, 0.002f) },
                               new[] { S(Group.DryScrub, 0.006f), S(Group.Shrub, 0.004f, 0.6f, 1f) });
        T(TerrainType.Forest, new[] { S(Group.Broadleaf, 0.11f, 0.8f, 1.3f, 0.4f), S(Group.Rock, 0.004f, 0.5f, 1.1f), S(Group.Dead, 0.002f) },
                              new[] { S(Group.Fern, 0.05f, 0.7f, 1.2f, 0.8f), S(Group.Shrub, 0.03f, 0.6f, 1.1f), S(Group.Mushroom, 0.006f, 0.8f, 1.4f, 0.9f), S(Group.Moss, 0.006f), S(Group.Flowers, 0.004f, 0.8f, 1.2f, 0.9f) });
        T(TerrainType.Taiga, new[] { S(Group.Conifer, 0.10f, 0.8f, 1.35f, 0.4f), S(Group.Rock, 0.005f, 0.5f, 1.1f), S(Group.Dead, 0.002f) },
                             new[] { S(Group.Moss, 0.02f, 0.8f, 1.3f, 0.7f), S(Group.Fern, 0.015f), S(Group.Mushroom, 0.005f, 0.8f, 1.4f, 0.9f), S(Group.TundraShrub, 0.01f) });
        T(TerrainType.Jungle, new[] { S(Group.Jungle, 0.14f, 0.85f, 1.3f, 0.3f), S(Group.Palm, 0.02f, 0.8f, 1.2f), S(Group.Bamboo, 0.01f, 0.8f, 1.2f, 1f) },
                              new[] { S(Group.JungleFloor, 0.07f, 0.8f, 1.4f, 0.5f), S(Group.Fern, 0.05f, 0.9f, 1.5f), S(Group.Flowers, 0.004f, 0.9f, 1.3f) });
        T(TerrainType.Hills, new[] { S(Group.Outcrop, 0.006f), S(Group.Rock, 0.01f, 0.4f, 1f), S(Group.Broadleaf, 0.006f, 0.8f, 1.2f, 0.8f) },
                             new[] { S(Group.Shrub, 0.012f), S(Group.Heath, 0.006f, 0.8f, 1.3f, 0.8f) });
        T(TerrainType.Highlands, new[] { S(Group.Rock, 0.014f, 0.4f, 1.1f), S(Group.Boulder, 0.004f, 0.7f, 1.3f), S(Group.Outcrop, 0.006f), S(Group.Conifer, 0.003f, 0.7f, 1f, 0.8f) },
                                 new[] { S(Group.Heath, 0.02f, 0.8f, 1.3f, 0.8f), S(Group.Shrub, 0.006f), S(Group.Moss, 0.004f) });
        T(TerrainType.Mountains, new[] { S(Group.Boulder, 0.02f, 0.8f, 1.8f), S(Group.Rock, 0.025f, 0.4f, 1.2f), S(Group.Scree, 0.012f, 0.8f, 1.4f, 0.7f), S(Group.Conifer, 0.006f, 0.6f, 1f) },
                                 new[] { S(Group.Moss, 0.004f), S(Group.Heath, 0.002f) });
        T(TerrainType.Canyon, new[] { S(Group.Boulder, 0.015f, 0.7f, 1.5f), S(Group.Rock, 0.015f, 0.4f, 1f), S(Group.Hoodoo, 0.0015f, 0.8f, 1.4f, 0.8f), S(Group.Mesa, 0.00025f, 0.8f, 1.3f, 0f), S(Group.Scree, 0.008f) },
                              new[] { S(Group.DryScrub, 0.004f), S(Group.Cactus, 0.002f) });
        T(TerrainType.Badlands, new[] { S(Group.Hoodoo, 0.002f, 0.8f, 1.5f, 0.8f), S(Group.Boulder, 0.006f, 0.7f, 1.4f), S(Group.Rock, 0.01f, 0.4f, 1f), S(Group.Mesa, 0.0002f, 0.8f, 1.2f, 0f), S(Group.Scree, 0.005f) },
                                new[] { S(Group.DryScrub, 0.006f) });
        T(TerrainType.Swamp, new[] { S(Group.Swamp, 0.03f, 0.8f, 1.2f, 0.6f) },
                             new[] { S(Group.Reeds, 0.14f, 0.7f, 1.3f, 0.6f), S(Group.Mushroom, 0.004f), S(Group.Fern, 0.01f), S(Group.Moss, 0.006f) });
        T(TerrainType.Desert, new[] { S(Group.Rock, 0.003f, 0.4f, 1f), S(Group.Cactus, 0.002f, 0.7f, 1.2f, 0.7f) },
                              new[] { S(Group.DesertPlant, 0.002f, 0.7f, 1.3f, 0.7f), S(Group.DryScrub, 0.003f) });
        T(TerrainType.Dunes, null, new[] { S(Group.DryScrub, 0.0008f) });
        T(TerrainType.SaltFlat, new[] { S(Group.Rock, 0.0006f, 0.3f, 0.6f) }, null);
        T(TerrainType.Tundra, new[] { S(Group.Rock, 0.008f, 0.4f, 1f), S(Group.Boulder, 0.002f, 0.6f, 1.2f), S(Group.Outcrop, 0.003f) },
                              new[] { S(Group.TundraShrub, 0.025f, 0.7f, 1.3f, 0.6f), S(Group.Moss, 0.02f, 0.7f, 1.3f, 0.7f) });
        T(TerrainType.Snow, new[] { S(Group.Rock, 0.004f, 0.4f, 1f), S(Group.Conifer, 0.002f, 0.6f, 1f, 0.8f) }, null);
        T(TerrainType.Glacier, new[] { S(Group.Ice, 0.012f, 0.6f, 1.6f), S(Group.Serac, 0.002f, 0.7f, 1.3f, 0.8f) }, null);
        T(TerrainType.Ice, new[] { S(Group.Ice, 0.01f, 0.5f, 1.4f) }, null);
        T(TerrainType.FrozenSea, new[] { S(Group.Ice, 0.008f, 0.5f, 1.6f) }, null);
        T(TerrainType.Beach, new[] { S(Group.RiverStone, 0.002f), S(Group.Palm, 0.002f, 0.8f, 1.1f, 0.8f) }, new[] { S(Group.DryScrub, 0.001f) });
        T(TerrainType.Island, new[] { S(Group.Palm, 0.02f, 0.8f, 1.2f), S(Group.Broadleaf, 0.005f) }, new[] { S(Group.Shrub, 0.02f), S(Group.JungleFloor, 0.01f) });
        T(TerrainType.Crater, new[] { S(Group.Rock, 0.012f, 0.4f, 1.2f), S(Group.Boulder, 0.004f, 0.6f, 1.3f), S(Group.AlienRock, 0.0003f, 0.8f, 1.2f, 0f) }, null);
        T(TerrainType.Barren, new[] { S(Group.Rock, 0.01f, 0.4f, 1.1f), S(Group.Boulder, 0.002f, 0.6f, 1.2f), S(Group.Scree, 0.003f), S(Group.AlienRock, 0.0003f, 0.8f, 1.2f, 0f) }, null);
        T(TerrainType.Regolith, new[] { S(Group.Rock, 0.006f, 0.3f, 0.9f), S(Group.Boulder, 0.001f, 0.6f, 1.2f) }, null);
        T(TerrainType.Wasteland, new[] { S(Group.Rock, 0.008f, 0.4f, 1f), S(Group.Dead, 0.004f, 0.7f, 1.1f) }, new[] { S(Group.DryScrub, 0.006f) });
        T(TerrainType.AshWaste, new[] { S(Group.LavaRock, 0.006f, 0.4f, 1f), S(Group.Burnt, 0.004f, 0.7f, 1.1f, 0.7f) }, null);
        T(TerrainType.LavaRock, new[] { S(Group.LavaRock, 0.012f, 0.4f, 1.2f), S(Group.Basalt, 0.003f, 0.7f, 1.2f, 0.7f), S(Group.Obsidian, 0.002f) }, null);
        T(TerrainType.ObsidianFlat, new[] { S(Group.Obsidian, 0.006f, 0.5f, 1.3f), S(Group.Basalt, 0.002f) }, null);
        T(TerrainType.CrackedGround, new[] { S(Group.Rock, 0.008f, 0.4f, 1f), S(Group.LavaRock, 0.002f) }, null);
        T(TerrainType.Volcano, new[] { S(Group.Basalt, 0.004f), S(Group.Obsidian, 0.002f) }, null);
        T(TerrainType.GeyserField, new[] { S(Group.Vent, 0.004f, 0.7f, 1.4f), S(Group.Rock, 0.006f, 0.4f, 0.9f) }, new[] { S(Group.Moss, 0.004f) });
        T(TerrainType.CryoVolcano, new[] { S(Group.Vent, 0.004f, 0.7f, 1.4f), S(Group.Ice, 0.006f, 0.5f, 1f) }, null);
        T(TerrainType.CrystalField, new[] { S(Group.Crystal, 0.045f, 0.6f, 1.6f, 0.6f) }, null);
        T(TerrainType.MetallicCrust, new[] { S(Group.Metal, 0.02f, 0.7f, 1.4f), S(Group.Rock, 0.004f, 0.4f, 0.9f) }, null);
        // Oceans, lava, storms: nothing (the ground itself is the look).
    }

    public static Spawn[] Canopy(TerrainType t) { if (canopy == null) Build(); int i = (int)t; return i >= 0 && i < canopy.Length ? canopy[i] : new Spawn[0]; }
    public static Spawn[] Floor(TerrainType t) { if (floor == null) Build(); int i = (int)t; return i >= 0 && i < floor.Length ? floor[i] : new Spawn[0]; }

    static float Hash01(int x, int y, int salt)
    {
        unchecked
        {
            uint h = (uint)(x * 73856093) ^ (uint)(y * 19349663) ^ (uint)(salt * 83492791);
            h ^= h >> 13; h *= 0x5bd1e995; h ^= h >> 15;
            return (h & 0xffffff) / 16777216f;
        }
    }

    // ---- the world context and group -> species -------------------------------------------------

    public struct Ctx
    {
        public bool alien;
        public float celsius;
        public int lith;        // the world's common rock on open ground: 0 granite, 1 limestone, 2 sandstone, 3 slate
        public bool hot;        // lava nearby (glowing lava rocks)
    }

    /// The species (and variant, and a size factor) a group becomes here.
    public static bool Resolve(Group g, TerrainType t, Ctx c, float r, float r2, out VegetationLibrary.Species s, out int v, out float k)
    {
        s = VegetationLibrary.Species.Granite; v = Mathf.FloorToInt(r2 * 8f); k = 1f;
        switch (g)
        {
            case Group.Broadleaf:
                if (c.alien) { s = r < 0.3f ? VegetationLibrary.Species.FungusTree : r < 0.5f ? VegetationLibrary.Species.BulbTree : VegetationLibrary.Species.Broadleaf; break; }
                if (c.celsius < 6f && r < 0.55f) { s = VegetationLibrary.Species.Birch; break; }
                if (c.celsius > 6f && c.celsius < 22f && r > 0.95f) { s = VegetationLibrary.Species.Blossom; break; }
                s = r < 0.16f ? VegetationLibrary.Species.Birch : VegetationLibrary.Species.Broadleaf; break;
            case Group.Conifer:
                if (c.alien) { s = r < 0.35f ? VegetationLibrary.Species.CrystalSpire : r < 0.7f ? VegetationLibrary.Species.Spruce : VegetationLibrary.Species.Fir; break; }
                if (c.celsius < -2f) s = r < 0.6f ? VegetationLibrary.Species.Spruce : VegetationLibrary.Species.Fir;
                else s = r < 0.45f ? VegetationLibrary.Species.Pine : r < 0.8f ? VegetationLibrary.Species.Spruce : VegetationLibrary.Species.Fir;
                break;
            case Group.Jungle:
                if (c.alien) { s = r < 0.5f ? VegetationLibrary.Species.FungusTree : r < 0.7f ? VegetationLibrary.Species.TubePlant : VegetationLibrary.Species.JungleGiant; break; }
                if (r < 0.7f) s = VegetationLibrary.Species.JungleGiant; else { s = VegetationLibrary.Species.Broadleaf; v = 1; k = 1.25f; }
                break;
            case Group.Palm: s = c.alien ? VegetationLibrary.Species.TubePlant : VegetationLibrary.Species.Palm; v = r < 0.45f ? 0 : r < 0.75f ? 1 : 2; break;
            case Group.Savanna:
                if (c.alien) { s = VegetationLibrary.Species.BulbTree; break; }
                if (r < 0.8f) s = VegetationLibrary.Species.Acacia; else { s = VegetationLibrary.Species.Broadleaf; v = 3; }
                break;
            case Group.Swamp:
                if (c.alien) { s = VegetationLibrary.Species.FungusTree; break; }
                s = r < 0.4f ? VegetationLibrary.Species.Willow : r < 0.7f ? VegetationLibrary.Species.DeadTree : VegetationLibrary.Species.Broadleaf;
                if (s == VegetationLibrary.Species.Broadleaf) v = 1;
                break;
            case Group.Dead: s = VegetationLibrary.Species.DeadTree; break;
            case Group.Burnt: s = VegetationLibrary.Species.BurntTree; break;
            case Group.Shrub: s = c.alien && r < 0.5f ? VegetationLibrary.Species.TubePlant : VegetationLibrary.Species.Bush; if (s == VegetationLibrary.Species.TubePlant) k = 0.5f; break;
            case Group.TundraShrub: s = VegetationLibrary.Species.TundraShrub; break;
            case Group.Cactus:
                if (c.alien) { s = VegetationLibrary.Species.CrystalCluster; break; }
                s = r < 0.5f ? VegetationLibrary.Species.Saguaro : r < 0.75f ? VegetationLibrary.Species.BarrelCactus : VegetationLibrary.Species.PricklyPear; break;
            case Group.DesertPlant: s = VegetationLibrary.Species.Agave; break;
            case Group.DryScrub: s = r < 0.8f ? VegetationLibrary.Species.DryScrub : VegetationLibrary.Species.Tumbleweed; break;
            case Group.Heath: s = r < 0.6f ? VegetationLibrary.Species.Heather : VegetationLibrary.Species.Gorse; break;
            case Group.Fern: s = c.alien ? VegetationLibrary.Species.TubePlant : VegetationLibrary.Species.Fern; if (c.alien) k = 0.4f; break;
            case Group.JungleFloor: s = r < 0.5f ? VegetationLibrary.Species.BigLeafPlant : r < 0.7f ? VegetationLibrary.Species.TreeFern : VegetationLibrary.Species.Fern; break;
            case Group.Flowers: s = VegetationLibrary.Species.Wildflowers; break;
            case Group.Mushroom: s = VegetationLibrary.Species.Mushrooms; if (c.alien) { s = VegetationLibrary.Species.FungusTree; k = 0.3f; } break;
            case Group.Moss: s = VegetationLibrary.Species.Moss; v = c.celsius < 0f ? 1 : 0; break;
            case Group.Reeds: s = r < 0.55f ? VegetationLibrary.Species.Reeds : VegetationLibrary.Species.Cattails; break;
            case Group.Bamboo: s = VegetationLibrary.Species.Bamboo; break;
            case Group.Rock: case Group.Boulder: case Group.Outcrop:
                s = RockFor(t, c, r); k = g == Group.Rock ? 0.55f : 1f; break;
            case Group.Scree: s = VegetationLibrary.Species.Scree; v = t == TerrainType.Mountains ? 0 : 1; break;
            case Group.RiverStone: s = VegetationLibrary.Species.RiverStones; break;
            case Group.Mesa: s = VegetationLibrary.Species.Mesa; break;
            case Group.Hoodoo: s = VegetationLibrary.Species.Hoodoo; break;
            case Group.Basalt: s = VegetationLibrary.Species.Basalt; break;
            case Group.Obsidian: s = VegetationLibrary.Species.Obsidian; break;
            case Group.LavaRock: s = VegetationLibrary.Species.LavaRock; v = c.hot && r < 0.4f ? 1 : 0; break;
            case Group.Ice: s = VegetationLibrary.Species.IceBoulder; break;
            case Group.Serac: s = VegetationLibrary.Species.Serac; break;
            case Group.Crystal: s = r < 0.4f ? VegetationLibrary.Species.CrystalSpire : VegetationLibrary.Species.CrystalCluster; if (s == VegetationLibrary.Species.CrystalSpire) k = 0.7f; break;
            case Group.Metal: s = VegetationLibrary.Species.MetalNodules; break;
            case Group.AlienRock:
                if (!c.alien) return false;
                s = r < 0.3f ? VegetationLibrary.Species.AlienArch : VegetationLibrary.Species.AlienSpire; break;
            default: return false;
        }
        return true;
    }

    /// The rock of a terrain on this world.
    static VegetationLibrary.Species RockFor(TerrainType t, Ctx c, float r)
    {
        switch (t)
        {
            case TerrainType.Forest: case TerrainType.Taiga: case TerrainType.Jungle: case TerrainType.Swamp:
                return r < 0.75f ? VegetationLibrary.Species.MossyRock : VegetationLibrary.Species.Granite;
            case TerrainType.Desert: case TerrainType.Canyon: case TerrainType.Badlands: case TerrainType.Dunes:
                return r < 0.8f ? VegetationLibrary.Species.Sandstone : VegetationLibrary.Species.Limestone;
            case TerrainType.LavaRock: case TerrainType.AshWaste: case TerrainType.ObsidianFlat: case TerrainType.Volcano:
                return r < 0.6f ? VegetationLibrary.Species.LavaRock : VegetationLibrary.Species.Basalt;
            case TerrainType.Mountains: case TerrainType.Highlands:
                return r < 0.5f ? VegetationLibrary.Species.Granite : r < 0.8f ? VegetationLibrary.Species.Slate : VegetationLibrary.Species.Limestone;
            case TerrainType.Crater: case TerrainType.Regolith: case TerrainType.Barren:
                return VegetationLibrary.Species.DarkBoulder;
            case TerrainType.Wasteland: case TerrainType.CrackedGround:
                return r < 0.5f ? VegetationLibrary.Species.DarkBoulder : VegetationLibrary.Species.Sandstone;
            case TerrainType.Beach: case TerrainType.Island:
                return VegetationLibrary.Species.RiverStones;
            case TerrainType.Snow: case TerrainType.Tundra:
                return r < 0.25f ? VegetationLibrary.Species.Slate : VegetationLibrary.Species.Granite;
            case TerrainType.Glacier: case TerrainType.Ice: case TerrainType.FrozenSea:
                return VegetationLibrary.Species.IceBoulder;
            case TerrainType.CrystalField: return VegetationLibrary.Species.CrystalCluster;
            case TerrainType.MetallicCrust: return VegetationLibrary.Species.MetalNodules;
        }
        if (c.alien && r < 0.15f) return VegetationLibrary.Species.DarkBoulder;
        switch (c.lith)
        {
            case 1: return r < 0.75f ? VegetationLibrary.Species.Limestone : VegetationLibrary.Species.Granite;
            case 2: return r < 0.75f ? VegetationLibrary.Species.Sandstone : VegetationLibrary.Species.Granite;
            case 3: return r < 0.6f ? VegetationLibrary.Species.Slate : VegetationLibrary.Species.Granite;
            default: return r < 0.8f ? VegetationLibrary.Species.Granite : VegetationLibrary.Species.Limestone;
        }
    }

    // ---- scatter ---------------------------------------------------------------------------------

    /// Scatter props over every free tile (not road, structure, water or lava), plus water-edge plants.
    public static int ScatterAll(BattlefieldData d, BattlefieldInstancer inst, int seed)
    {
        var veg = inst.vegetation;
        if (veg == null) return ScatterPrimitives(d, inst, seed);
        int placed = 0;
        float t = BattlefieldScale.TileMetres;
        float ox = Mathf.Repeat(d.body.terrainSeed * 0.0137f, 1f) * 500f + 11.3f, oz = Mathf.Repeat(d.body.terrainSeed * 0.0291f, 1f) * 500f + 47.9f;
        byte block = (byte)(BattlefieldData.TileFlag.Road | BattlefieldData.TileFlag.Structure | BattlefieldData.TileFlag.Water
                          | BattlefieldData.TileFlag.Lava | BattlefieldData.TileFlag.Paved | BattlefieldData.TileFlag.Crops);
        var ctx = new Ctx { alien = veg.Pal.alien, lith = Mathf.FloorToInt(Mathf.Repeat(d.body.terrainSeed * 0.389f, 1f) * 4f) };
        int T = d.tilesX;
        for (int tz = 0; tz < T; tz++)
            for (int tx = 0; tx < T; tx++)
            {
                int i = tz * T + tx;
                var type = d.tileType[i];
                float celsius = 15f;
                if (d.cells.TryGetValue(d.tileCell[i], out var bc)) celsius = bc.celsius;
                ctx.celsius = celsius;
                if ((d.tileFlags[i] & block) != 0)
                {
                    if (d.Has(i, BattlefieldData.TileFlag.Water) && (d.tileFlags[i] & (byte)(BattlefieldData.TileFlag.Road | BattlefieldData.TileFlag.Structure)) == 0)
                        placed += WaterPlants(d, veg, tx, tz, type, seed, ctx);
                    continue;
                }
                // what's around: water banks, lava (the field's own flat tile grid, not the cube-sphere atlas)
                bool bank = false, hot = false;
                for (int dz = -1; dz <= 1; dz++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int x = tx + dx, z = tz + dz;
                        if (x < 0 || z < 0 || x >= T || z >= T) continue;
                        int j = z * T + x;
                        if (d.Has(j, BattlefieldData.TileFlag.Water)) bank = true;
                        if (d.Has(j, BattlefieldData.TileFlag.Lava)) hot = true;
                    }
                ctx.hot = hot;
                float x0 = tx * t, z0 = tz * t;
                float clumpN = Mathf.PerlinNoise(x0 / 26f + ox * 0.37f, z0 / 26f + oz * 0.37f);
                float outcrop = BattlefieldGround.OutcropTerrain(type) ? BattlefieldGround.Outcrop(x0 + t * 0.5f, z0 + t * 0.5f, ox, oz) : 0f;
                float slope = d.TileSlope(tx, tz);
                bool done = false;

                // banks: river stones and reeds
                if (bank && !GroundTerrainRules.IsWater(type))
                {
                    float r = Hash01(tx, tz, seed + 900);
                    if (r < 0.05f) { placed += Put(d, veg, VegetationLibrary.Species.RiverStones, 0, tx, tz, seed + 901, 0.7f, 1.2f, 0f); done = true; }
                    else if (r < 0.11f && celsius > -2f && slope < 20f) { placed += Put(d, veg, r < 0.08f ? VegetationLibrary.Species.Reeds : VegetationLibrary.Species.Cattails, 0, tx, tz, seed + 902, 0.7f, 1.2f, 0f); done = true; }
                }

                // canopy / rock layer
                var can = Canopy(type);
                for (int s = 0; s < can.Length && !done; s++)
                {
                    var sp = can[s];
                    float dens = sp.density * Mathf.Lerp(1f - sp.clump, 1f + sp.clump * 1.6f, clumpN);
                    if (sp.g == Group.Outcrop) dens = outcrop > 0.05f ? 0.06f * outcrop : 0f;
                    else if (sp.g == Group.Scree) dens *= Mathf.Clamp01((slope - 12f) / 15f) * 2f;
                    else if (IsTreeGroup(sp.g) && slope > 38f) dens *= 0.2f;
                    if (Hash01(tx, tz, seed + s * 101) >= dens) continue;
                    if (sp.g == Group.Vent)
                    {
                        float vx = (tx + Hash01(tx, tz, seed + 7)) * t, vz = (tz + Hash01(tx, tz, seed + 13)) * t;
                        EmitPrimitive(inst, Kind.Vent, d.World(vx, vz), Mathf.Lerp(sp.sMin, sp.sMax, Hash01(tx, tz, seed + 29)), 0f, Hash01(tx, tz, seed + 41), 0f);
                        placed++; done = true; break;
                    }
                    float r = Hash01(tx, tz, seed + 17 + s), r2 = Hash01(tx, tz, seed + 19 + s);
                    if (!Resolve(sp.g, type, ctx, r, r2, out var species, out int v, out float k)) continue;
                    float scale = Mathf.Lerp(sp.sMin, sp.sMax, Hash01(tx, tz, seed + 29 + s)) * k;
                    if (sp.g == Group.Outcrop)
                    {
                        // a pile: a big rock, a smaller one and a skirt of scree
                        placed += Put(d, veg, species, v, tx, tz, seed + 3, 0.9f * scale, 1.5f * scale, 12f);
                        placed += Put(d, veg, species, v + 1, tx, tz, seed + 5, 0.4f * scale, 0.7f * scale, 15f, 1.6f);
                        placed += Put(d, veg, VegetationLibrary.Species.Scree, 1, tx, tz, seed + 8, 0.6f, 1f, 0f, 1.2f);
                    }
                    else placed += Put(d, veg, species, v, tx, tz, seed + 31 + s, scale, scale, LeanFor(sp.g));
                    done = true;
                }

                // floor layer
                var fl = Floor(type);
                for (int s = 0; s < fl.Length; s++)
                {
                    var sp = fl[s];
                    float dens = sp.density * Mathf.Lerp(1f - sp.clump, 1f + sp.clump * 1.6f, Mathf.PerlinNoise(x0 / 14f + s * 7.7f + ox, z0 / 14f + oz));
                    if (Hash01(tx, tz, seed + 3000 + s * 101) >= dens) continue;
                    float r = Hash01(tx, tz, seed + 3017 + s), r2 = Hash01(tx, tz, seed + 3019 + s);
                    if (sp.g == Group.Flowers) r2 = Mathf.PerlinNoise(x0 / 50f + 2.2f, z0 / 50f + 7.7f);   // a patch shares a colour
                    if (!Resolve(sp.g, type, ctx, r, r2, out var species, out int v, out float k)) continue;
                    float scale = Mathf.Lerp(sp.sMin, sp.sMax, Hash01(tx, tz, seed + 3029 + s)) * k;
                    if (sp.g == Group.Flowers) { veg.Add(species, Mathf.FloorToInt(r2 * 5f) % 5, d.World((tx + 0.3f) * t, (tz + 0.7f) * t), scale, r * 360f); placed++; break; }
                    placed += Put(d, veg, species, v, tx, tz, seed + 3031 + s, scale, scale, LeanFor(sp.g), 1f, true);
                    break;
                }
            }
        return placed;
    }

    static bool IsTreeGroup(Group g) => g == Group.Broadleaf || g == Group.Conifer || g == Group.Jungle || g == Group.Palm || g == Group.Savanna || g == Group.Swamp || g == Group.Bamboo;

    static float LeanFor(Group g)
    {
        switch (g)
        {
            case Group.Dead: case Group.Burnt: return 9f;
            case Group.Rock: case Group.Boulder: return 14f;
            case Group.Bamboo: case Group.Mesa: case Group.Hoodoo: case Group.Basalt: return 2f;
            default: return IsTreeGroup(g) ? 4f : 6f;
        }
    }

    /// Place one species on tile (tx, tz) with hashed jitter, size, yaw, lean, height stretch and variant.
    /// `spread` scatters it further from the tile (outcrop piles); `floorLayer` offsets the jitter so it
    /// misses the canopy layer's spot.
    static int Put(BattlefieldData d, BattlefieldVegetation veg, VegetationLibrary.Species s, int v, int tx, int tz, int salt,
                   float sMin, float sMax, float leanMax, float spread = 1f, bool floorLayer = false)
    {
        float t = BattlefieldScale.TileMetres;
        float jx = Hash01(tx, tz, salt + 7), jz = Hash01(tx, tz, salt + 13);
        if (floorLayer) { jx = Mathf.Repeat(jx + 0.5f, 1f); jz = Mathf.Repeat(jz + 0.5f, 1f); }
        float x = Mathf.Clamp((tx + 0.5f + (jx - 0.5f) * spread) * t, 0f, d.sizeMetres), z = Mathf.Clamp((tz + 0.5f + (jz - 0.5f) * spread) * t, 0f, d.sizeMetres);
        float scale = Mathf.Lerp(sMin, sMax, Hash01(tx, tz, salt + 29));
        float yaw = Hash01(tx, tz, salt + 31) * 360f;
        float lean = (Hash01(tx, tz, salt + 37) - 0.5f) * 2f * leanMax;
        float tall = 0.9f + 0.2f * Hash01(tx, tz, salt + 43);
        var cat = VegetationLibrary.CategoryOf(s);
        var p = d.World(x, z);
        if (cat == VegetationLibrary.Cat.Rock || cat == VegetationLibrary.Cat.BigRock) { p += Vector3.down * 0.12f * scale; tall = 1f; }
        veg.Add(s, v + Mathf.FloorToInt(Hash01(tx, tz, salt + 47) * 7f), p, scale, yaw, lean, tall);
        return 1;
    }

    /// Lily pads on shallow swamp, lake and river water; reeds in the shallowest margins.
    static int WaterPlants(BattlefieldData d, BattlefieldVegetation veg, int tx, int tz, TerrainType type, int seed, Ctx ctx)
    {
        if (ctx.celsius < 0f) return 0;
        if (!(type == TerrainType.Swamp || type == TerrainType.Lake || type == TerrainType.River)) return 0;
        float t = BattlefieldScale.TileMetres;
        float x = (tx + 0.5f) * t, z = (tz + 0.5f) * t;
        float depth = d.WaterDepthAt(x, z);
        float r = Hash01(tx, tz, seed + 777);
        float patch = Mathf.PerlinNoise(x / 17f + 4.4f, z / 17f + 1.9f);
        if (depth > 0.15f && depth < 2.2f && r < 0.1f * patch)
        {
            float wy = d.WaterYAt(x, z);
            if (float.IsNaN(wy)) return 0;
            if (ctx.alien) veg.Add(VegetationLibrary.Species.TubePlant, tx, d.World(x, z), 0.5f, r * 3600f);
            else veg.Add(VegetationLibrary.Species.LilyPads, 0, d.origin + new Vector3(x, wy + 0.02f, z), Mathf.Lerp(0.8f, 1.4f, Hash01(tx, tz, seed + 779)), Hash01(tx, tz, seed + 781) * 360f);
            return 1;
        }
        if (depth < 0.7f && r > 0.9f)
        {
            veg.Add(r > 0.95f ? VegetationLibrary.Species.Cattails : VegetationLibrary.Species.Reeds, 0, d.World(x, z), Mathf.Lerp(0.8f, 1.2f, Hash01(tx, tz, seed + 783)), r * 3600f);
            return 1;
        }
        return 0;
    }

    // ---- the old placeholder props (used when no vegetation layer is attached) ----------------------

    static readonly Dictionary<TerrainType, (Kind k, float d, float a, float b)[]> legacy = new Dictionary<TerrainType, (Kind, float, float, float)[]>
    {
        { TerrainType.Forest, new[] { (Kind.BroadTree, 0.11f, 0.8f, 1.35f), (Kind.Bush, 0.03f, 0.6f, 1.1f) } },
        { TerrainType.Taiga, new[] { (Kind.Conifer, 0.10f, 0.8f, 1.4f) } },
        { TerrainType.Jungle, new[] { (Kind.JungleTree, 0.17f, 0.9f, 1.5f), (Kind.PalmTree, 0.02f, 0.8f, 1.2f) } },
        { TerrainType.Mountains, new[] { (Kind.Boulder, 0.025f, 0.7f, 1.8f), (Kind.Rock, 0.03f, 0.5f, 1.4f) } },
        { TerrainType.Swamp, new[] { (Kind.Reed, 0.14f, 0.7f, 1.3f) } },
        { TerrainType.CrystalField, new[] { (Kind.Crystal, 0.045f, 0.6f, 1.8f) } },
        { TerrainType.Glacier, new[] { (Kind.IceChunk, 0.012f, 0.6f, 1.6f) } },
    };

    static int ScatterPrimitives(BattlefieldData d, BattlefieldInstancer inst, int seed)
    {
        int placed = 0;
        float t = BattlefieldScale.TileMetres;
        byte block = (byte)(BattlefieldData.TileFlag.Road | BattlefieldData.TileFlag.Structure | BattlefieldData.TileFlag.Water
                          | BattlefieldData.TileFlag.Lava | BattlefieldData.TileFlag.Paved | BattlefieldData.TileFlag.Crops);
        for (int tz = 0; tz < d.tilesX; tz++)
            for (int tx = 0; tx < d.tilesX; tx++)
            {
                int i = tz * d.tilesX + tx;
                if ((d.tileFlags[i] & block) != 0 || !legacy.TryGetValue(d.tileType[i], out var list)) continue;
                for (int s = 0; s < list.Length; s++)
                {
                    if (Hash01(tx, tz, seed + s * 101) >= list[s].d) continue;
                    float x = (tx + Hash01(tx, tz, seed + 7 + s)) * t, z = (tz + Hash01(tx, tz, seed + 13 + s)) * t;
                    EmitPrimitive(inst, list[s].k, d.World(x, z), Mathf.Lerp(list[s].a, list[s].b, Hash01(tx, tz, seed + 29 + s)), Hash01(tx, tz, seed + 31 + s) * 360f, Hash01(tx, tz, seed + 41 + s), 0f);
                    placed++;
                    break;
                }
            }
        return placed;
    }

    /// THE MODEL SWAP POINT for terrain props placed by other code (BattlefieldStructures' parks and
    /// orchards): with a vegetation layer the kind becomes a generated species; without one, primitives.
    public static void Emit(BattlefieldInstancer inst, Kind k, Vector3 p, float s, float yaw, float r, float snow)
    {
        var veg = inst.vegetation;
        if (veg == null) { EmitPrimitive(inst, k, p, s, yaw, r, snow); return; }
        VegetationLibrary.Species sp;
        int v = Mathf.FloorToInt(r * 8f);
        bool alien = veg.Pal.alien;
        switch (k)
        {
            case Kind.BroadTree: sp = alien ? VegetationLibrary.Species.BulbTree : r > 0.85f ? VegetationLibrary.Species.Blossom : VegetationLibrary.Species.Broadleaf; s *= 0.8f; break;
            case Kind.JungleTree: sp = VegetationLibrary.Species.JungleGiant; break;
            case Kind.Conifer: sp = VegetationLibrary.Species.Spruce; break;
            case Kind.PalmTree: sp = VegetationLibrary.Species.Palm; break;
            case Kind.DeadTree: sp = VegetationLibrary.Species.DeadTree; break;
            case Kind.Bush: sp = VegetationLibrary.Species.Bush; break;
            case Kind.Rock: sp = VegetationLibrary.Species.Granite; s *= 0.5f; break;
            case Kind.Boulder: sp = VegetationLibrary.Species.Granite; break;
            case Kind.Reed: sp = VegetationLibrary.Species.Reeds; break;
            case Kind.Crystal: sp = VegetationLibrary.Species.CrystalSpire; s *= 0.7f; break;
            case Kind.IceChunk: sp = VegetationLibrary.Species.IceBoulder; break;
            case Kind.Cactus: sp = VegetationLibrary.Species.Saguaro; break;
            default: EmitPrimitive(inst, k, p, s, yaw, r, snow); return;
        }
        veg.Add(sp, v, p, s, yaw, (r - 0.5f) * 6f);
    }
    static readonly Color[] Leaf = { new Color(0.16f, 0.36f, 0.12f), new Color(0.22f, 0.42f, 0.14f), new Color(0.13f, 0.30f, 0.10f) };
    static readonly Color[] Jungle = { new Color(0.08f, 0.34f, 0.12f), new Color(0.12f, 0.40f, 0.10f), new Color(0.06f, 0.28f, 0.10f) };
    static readonly Color[] Needle = { new Color(0.09f, 0.24f, 0.14f), new Color(0.12f, 0.28f, 0.16f) };
    static readonly Color[] Stone = { new Color(0.45f, 0.43f, 0.40f), new Color(0.38f, 0.37f, 0.36f), new Color(0.52f, 0.49f, 0.44f) };
    static readonly Color Bark = new Color(0.30f, 0.22f, 0.15f);
    static readonly Color Snow = new Color(0.90f, 0.92f, 0.95f);

    static Color Pick(Color[] p, float r) => p[Mathf.Min(p.Length - 1, (int)(r * p.Length))];
    static Color Snowy(Color c, float snow) => snow > 0.05f ? Color.Lerp(c, Snow, Mathf.Round(snow * 2f) * 0.3f) : c;

    /// The old placeholder parts each prop was drawn with (and still is without a vegetation layer). `p` the
    /// ground point (world), `s` a size multiplier, `r` a 0..1 random for variation, `snow` 0..1 for cold worlds.
    static void EmitPrimitive(BattlefieldInstancer inst, Kind k, Vector3 p, float s, float yaw, float r, float snow)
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
