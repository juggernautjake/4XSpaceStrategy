using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using VSpecies = VegetationLibrary.Species;
using Cat = VegetationLibrary.Cat;

/// THE BATTLEFIELD'S VEGETATION LAYER (2026-12-18, docs/ground-warfare-design.md §3.3 and §11, stage G3).
///
/// Jacob: "really work on trees and stuff too, and grass and different terrains", and "Different kinds of
/// rocks and plants and trees and grass and terrain." Holds every tree, plant, rock and grass clump of a
/// field (meshes from VegetationLibrary) and draws them instanced with Battlefield/Foliage:
///
///   PALETTE   ForWorld: the leaf colours of this world. Temperate green, lush tropical, dusty arid, dark
///             boreal; on temperate worlds near 0..14 °C a share of the trees turn (autumn by temperature,
///             more toward the poles). ALIEN worlds (exotic world types, extreme temperatures, crystal or
///             metal crust, like BattlefieldSeabed's rule) get violet, crimson, teal or gold foliage,
///             glowing grass and their own species.
///   WIND      strength from the world's air (none on airless worlds) x WindSetting (global), a direction
///             from the world's seed, storms blow harder; slow gusts. Shader globals each frame.
///   CHUNKS    static instances (trees, shrubs, rocks) live in 64 m chunks, one instanced batch per
///             (mesh, material) per chunk. Per frame: frustum-cull chunks, trees and big rocks switch to their
///             far LOD mesh past LodDistance, small rocks and plants are dropped past their range.
///   GRASS     streamed: 32 m grass chunks are generated on demand when the camera comes within GrassRange
///             (a few per frame, deterministic from the tile, so a chunk always grows the same grass),
///             dropped again when far. Near chunks draw every clump, outer ones a thinning share, and the
///             shader shrinks blades into the ground over the last quarter of the range. Kind, density and
///             colour come from the terrain under each tile (GrassFor), with wildflower patches in meadows.
///   QUALITY   GraphicsQuality's preset sets grass range, density, the instance cap and the LOD distance.
public sealed class BattlefieldVegetation
{
    /// Global wind multiplier (0 = still, 1 = normal, 2 = gale). Dev / future settings slider.
    public static float WindSetting = 1f;
    /// Dev: force alien (true) or native (false) vegetation on any world.
    public static bool? ForceAlien;

    // ---- quality -------------------------------------------------------------------------------

    public static float GrassRange
    {
        get
        {
            switch (GraphicsQuality.Current)
            {
                case GraphicsQuality.Preset.Low: return 110f;
                case GraphicsQuality.Preset.Medium: return 160f;
                case GraphicsQuality.Preset.High: return 210f;
                case GraphicsQuality.Preset.Ultra: return 250f;
                default: return Mathf.Clamp(160f * Mathf.Sqrt(Mathf.Max(0.2f, GraphicsQuality.D.lodDistance)), 90f, 260f);
            }
        }
    }

    public static float GrassDensity
    {
        get
        {
            switch (GraphicsQuality.Current)
            {
                case GraphicsQuality.Preset.Low: return 0.35f;
                case GraphicsQuality.Preset.Medium: return 0.6f;
                case GraphicsQuality.Preset.High: return 0.85f;
                case GraphicsQuality.Preset.Ultra: return 1.1f;
                default: return Mathf.Clamp(0.6f * GraphicsQuality.D.lodDistance, 0.3f, 1.1f);
            }
        }
    }

    public static int MaxGrass
    {
        get
        {
            switch (GraphicsQuality.Current)
            {
                case GraphicsQuality.Preset.Low: return 15000;
                case GraphicsQuality.Preset.Medium: return 35000;
                case GraphicsQuality.Preset.High: return 70000;
                case GraphicsQuality.Preset.Ultra: return 120000;
                default: return Mathf.RoundToInt(35000 * Mathf.Clamp(GraphicsQuality.D.lodDistance, 0.4f, 3f));
            }
        }
    }

    public static float LodDistance => 170f * Mathf.Clamp(GraphicsQuality.D.lodDistance, 0.5f, 2.5f);
    public static float PlantRange => 240f * Mathf.Clamp(GraphicsQuality.D.lodDistance, 0.6f, 2f);
    public static float SmallRockRange => 520f * Mathf.Clamp(GraphicsQuality.D.lodDistance, 0.6f, 2f);

    // ---- palette -------------------------------------------------------------------------------

    public struct Palette
    {
        public Color leafA, leafB, autumnA, autumnB, alienGrass;
        public float autumn;
        public bool alien;
        public string name;
    }

    public static Palette Temperate(float autumn = 0f) => new Palette
    {
        leafA = new Color(0.22f, 0.40f, 0.13f), leafB = new Color(0.34f, 0.47f, 0.16f),
        autumnA = new Color(0.82f, 0.46f, 0.10f), autumnB = new Color(0.70f, 0.16f, 0.07f), autumn = autumn, name = autumn > 0.05f ? "temperate (autumn)" : "temperate",
    };

    public static Palette AlienPalette(int which)
    {
        switch (((which % 4) + 4) % 4)
        {
            case 0: return new Palette { alien = true, name = "alien violet", leafA = new Color(0.40f, 0.16f, 0.55f), leafB = new Color(0.26f, 0.12f, 0.46f), autumnA = new Color(0.2f, 0.5f, 0.7f), autumnB = new Color(0.8f, 0.3f, 0.6f), alienGrass = new Color(0.30f, 0.32f, 0.70f) };
            case 1: return new Palette { alien = true, name = "alien crimson", leafA = new Color(0.58f, 0.10f, 0.12f), leafB = new Color(0.42f, 0.08f, 0.22f), autumnA = new Color(0.9f, 0.5f, 0.1f), autumnB = new Color(0.3f, 0.05f, 0.1f), alienGrass = new Color(0.62f, 0.16f, 0.16f) };
            case 2: return new Palette { alien = true, name = "alien teal", leafA = new Color(0.08f, 0.42f, 0.48f), leafB = new Color(0.14f, 0.28f, 0.55f), autumnA = new Color(0.5f, 0.9f, 0.7f), autumnB = new Color(0.1f, 0.2f, 0.4f), alienGrass = new Color(0.18f, 0.50f, 0.62f) };
            default: return new Palette { alien = true, name = "alien gold", leafA = new Color(0.68f, 0.40f, 0.08f), leafB = new Color(0.52f, 0.26f, 0.10f), autumnA = new Color(0.9f, 0.8f, 0.3f), autumnB = new Color(0.5f, 0.1f, 0.05f), alienGrass = new Color(0.72f, 0.52f, 0.14f) };
        }
    }

    /// Is this world's life alien? Exotic world types, extreme temperatures, crystal or metal crust.
    public static bool IsAlienWorld(BattlefieldData d, float celsius)
    {
        if (ForceAlien.HasValue) return ForceAlien.Value;
        var t = d.body.type;
        if (t == CelestialBodyType.VolcanicPlanet || t == CelestialBodyType.BarrenPlanet || t == CelestialBodyType.Moon
            || t == CelestialBodyType.Asteroid || t == CelestialBodyType.GasGiant) return true;
        if (celsius > 70f || celsius < -45f) return true;
        foreach (var c in d.cells.Values)
            if (c.tile != null && (c.tile.type == TerrainType.CrystalField || c.tile.type == TerrainType.MetallicCrust)) return true;
        return false;
    }

    public static Palette ForWorld(BattlefieldData d)
    {
        float celsius = 15f;
        var centre = d.CellAt(new Vector2Int(d.cx, d.cy));
        if (centre != null) celsius = centre.celsius;
        if (IsAlienWorld(d, celsius)) return AlienPalette(Mathf.FloorToInt(Mathf.Repeat(d.body.terrainSeed * 0.731f, 1f) * 4f));
        // latitude: the centre's distance from the equator (body-local y is the spin axis)
        float lat = Mathf.Abs(d.C.y);
        var p = Temperate();
        if (celsius > 24f) { p.leafA = new Color(0.12f, 0.38f, 0.10f); p.leafB = new Color(0.24f, 0.48f, 0.12f); p.name = "tropical"; }
        else if (celsius < 2f) { p.leafA = new Color(0.16f, 0.30f, 0.16f); p.leafB = new Color(0.24f, 0.34f, 0.18f); p.name = "boreal"; }
        // dry worlds: dusty olive
        int dry = 0, all = 0;
        foreach (var c in d.cells.Values)
        {
            if (c.tile == null || !c.inRegion) continue;
            all++;
            var tt = c.tile.type;
            if (tt == TerrainType.Desert || tt == TerrainType.Dunes || tt == TerrainType.Savanna || tt == TerrainType.Steppe || tt == TerrainType.Badlands) dry++;
        }
        if (all > 0 && dry > all * 0.4f) { p.leafA = Color.Lerp(p.leafA, new Color(0.36f, 0.40f, 0.20f), 0.6f); p.leafB = Color.Lerp(p.leafB, new Color(0.46f, 0.44f, 0.24f), 0.6f); p.name = "arid"; }
        // autumn: temperate band, stronger toward the poles
        float band = Mathf.Clamp01((16f - celsius) / 10f) * Mathf.Clamp01((celsius + 4f) / 8f);
        p.autumn = Mathf.Clamp01(band * (0.35f + 0.6f * Mathf.Clamp01((lat - 0.3f) * 2f)));
        if (p.autumn > 0.05f) p.name += $" (autumn {p.autumn:P0})";
        return p;
    }

    // ---- state ---------------------------------------------------------------------------------

    public readonly BattlefieldData d;
    public readonly List<Palette> palettes = new List<Palette>();
    public Palette Pal => palettes[0];
    public float windStrength;
    public Vector2 windDir = new Vector2(1f, 0f);
    readonly Vector3 origin; readonly float size;
    readonly int seed;

    const float ChunkM = 64f;
    const float GrassChunkM = 32f;

    sealed class Bucket
    {
        public VegetationLibrary.Entry e;
        public Material mat;
        public Cat cat;
        public readonly List<Matrix4x4> list = new List<Matrix4x4>(64);
        public Matrix4x4[] arr;
    }

    sealed class Chunk
    {
        public Bounds b; public bool any;
        public readonly Dictionary<long, Bucket> map = new Dictionary<long, Bucket>();
        public Bucket[] buckets = new Bucket[0];
    }

    sealed class GChunk
    {
        public Bounds b; public bool built; public int x, z;
        public Bucket[] buckets = new Bucket[0];
    }

    readonly int nc, ngc;
    readonly Chunk[] chunks;
    readonly GChunk[] gchunks;
    readonly Dictionary<long, Material> mats = new Dictionary<long, Material>();
    static Shader shader;
    readonly Plane[] planes = new Plane[6];

    public int Count { get; private set; }
    public int GrassDrawn { get; private set; }
    public int DrawCalls { get; private set; }
    public int GrassChunksBuilt { get; private set; }
    public readonly Dictionary<VSpecies, int> perSpecies = new Dictionary<VSpecies, int>();

    /// A layer over a square of the world (`origin` = its south-west corner, `size` metres). `d` may be null
    /// (the gallery): then nothing streams and everything is added by hand.
    public BattlefieldVegetation(BattlefieldData data, Vector3 origin, float size, Palette pal, int seed)
    {
        d = data; this.origin = origin; this.size = Mathf.Max(1f, size); this.seed = seed;
        palettes.Add(pal);
        nc = Mathf.Max(1, Mathf.CeilToInt(this.size / ChunkM));
        chunks = new Chunk[nc * nc];
        for (int i = 0; i < chunks.Length; i++) chunks[i] = new Chunk();
        if (d != null)
        {
            ngc = Mathf.Max(1, Mathf.CeilToInt(this.size / GrassChunkM));
            gchunks = new GChunk[ngc * ngc];
            for (int z = 0; z < ngc; z++)
                for (int x = 0; x < ngc; x++)
                {
                    var g = new GChunk { x = x, z = z };
                    var c = origin + new Vector3((x + 0.5f) * GrassChunkM, 0f, (z + 0.5f) * GrassChunkM);
                    float h = d.HeightAt((x + 0.5f) * GrassChunkM, (z + 0.5f) * GrassChunkM);
                    g.b = new Bounds(c + Vector3.up * h, new Vector3(GrassChunkM, 80f, GrassChunkM));
                    gchunks[z * ngc + x] = g;
                }
        }
        if (shader == null) shader = Resources.Load<Shader>("Shaders/BattlefieldFoliage");
    }

    /// The layer for a battlefield: the world's palette and wind.
    public static BattlefieldVegetation ForField(BattlefieldData d, int seed)
    {
        var v = new BattlefieldVegetation(d, d.origin, d.sizeMetres, ForWorld(d), seed);
        float air = Mathf.Clamp01(d.body.atmosphereThickness);
        bool storm = false;
        foreach (var c in d.cells.Values) if (c.tile != null && c.inRegion && (c.tile.type == TerrainType.Storm || c.tile.type == TerrainType.GasClouds)) { storm = true; break; }
        v.windStrength = air < 0.02f ? 0f : (0.25f + 0.85f * Mathf.Sqrt(air)) * (storm ? 1.8f : 1f);
        float a = Mathf.Repeat(d.body.terrainSeed * 0.917f, 1f) * Mathf.PI * 2f;
        v.windDir = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
        return v;
    }

    public int AddPalette(Palette p) { palettes.Add(p); return palettes.Count - 1; }

    // ---- materials -----------------------------------------------------------------------------

    Material Mat(Cat cat, int slot, Color? grassTint)
    {
        long key = ((long)cat << 40) | ((long)slot << 32);
        if (grassTint.HasValue)
        {
            var g = grassTint.Value;
            key |= (uint)((Mathf.RoundToInt(Mathf.Clamp01(g.r) * 63) << 12) | (Mathf.RoundToInt(Mathf.Clamp01(g.g) * 63) << 6) | Mathf.RoundToInt(Mathf.Clamp01(g.b) * 63)) | (1L << 31);
        }
        if (mats.TryGetValue(key, out var m) && m != null) return m;
        var sh = shader != null ? shader : Shader.Find("Universal Render Pipeline/Lit");
        m = new Material(sh) { enableInstancing = true, name = $"Foliage_{cat}_{slot}" };
        var p = palettes[Mathf.Clamp(slot, 0, palettes.Count - 1)];
        if (grassTint.HasValue)
        {
            var g = grassTint.Value;
            m.SetColor("_LeafA", g);
            m.SetColor("_LeafB", new Color(Mathf.Min(1f, g.r * 1.12f + 0.02f), Mathf.Min(1f, g.g * 1.06f), g.b * 0.92f));
            m.SetFloat("_Autumn", 0f);
        }
        else
        {
            m.SetColor("_LeafA", p.leafA); m.SetColor("_LeafB", p.leafB);
            m.SetColor("_AutumnA", p.autumnA); m.SetColor("_AutumnB", p.autumnB);
            m.SetFloat("_Autumn", cat == Cat.Tree ? p.autumn : p.autumn * 0.5f);
        }
        float wind = cat == Cat.Tree ? 1f : cat == Cat.Plant ? 2.6f : cat == Cat.Grass ? 5f : 0f;
        m.SetFloat("_WindScale", wind);
        m.SetFloat("_Jitter", cat == Cat.Rock || cat == Cat.BigRock ? 0.22f : 0.3f);
        m.SetFloat("_Translucency", cat == Cat.Grass ? 0.45f : 0.65f);
        if (cat == Cat.Grass) { float r = GrassRange; m.SetFloat("_FadeStart", r * 0.72f); m.SetFloat("_FadeEnd", r); }
        else if (cat == Cat.Plant) { float r = PlantRange; m.SetFloat("_FadeStart", r * 0.8f); m.SetFloat("_FadeEnd", r); }
        mats[key] = m;
        return m;
    }

    // ---- adding --------------------------------------------------------------------------------

    /// Add one instance: species variant at a world ground point, uniform `scale`, `yaw` degrees, a lean
    /// (degrees, random direction from `yaw2`), a height stretch `tall` (1 = as built).
    public void Add(VSpecies s, int variant, Vector3 world, float scale, float yaw, float lean = 0f, float tall = 1f, int slot = 0, Color? grassTint = null)
    {
        var e = VegetationLibrary.Get(s, variant);
        var rot = Quaternion.Euler(0f, yaw, 0f) * Quaternion.Euler(lean, 0f, lean * 0.6f);
        var m = Matrix4x4.TRS(world, rot, new Vector3(scale, scale * tall, scale));
        float lx = world.x - origin.x, lz = world.z - origin.z;
        int cx = Mathf.Clamp(Mathf.FloorToInt(lx / ChunkM), 0, nc - 1), cz = Mathf.Clamp(Mathf.FloorToInt(lz / ChunkM), 0, nc - 1);
        var ch = chunks[cz * nc + cx];
        var mat = Mat(e.cat, slot, e.cat == Cat.Grass ? grassTint ?? new Color(0.32f, 0.46f, 0.16f) : (Color?)null);
        long key = ((long)e.near.GetInstanceID() << 24) ^ mat.GetInstanceID();
        if (!ch.map.TryGetValue(key, out var b)) ch.map[key] = b = new Bucket { e = e, mat = mat, cat = e.cat };
        b.list.Add(m);
        var top = world + Vector3.up * (e.height * scale * tall + 1f);
        float rad = Mathf.Max(2f, e.height * scale * 0.6f);
        var bb = new Bounds(world, Vector3.one * rad * 2f); bb.Encapsulate(top);
        if (!ch.any) { ch.b = bb; ch.any = true; } else ch.b.Encapsulate(bb);
        Count++;
        perSpecies.TryGetValue(s, out int n); perSpecies[s] = n + 1;
    }

    /// Freeze the static instance lists (after placing).
    public void Seal()
    {
        foreach (var ch in chunks)
        {
            var l = new List<Bucket>();
            foreach (var b in ch.map.Values) { b.arr = b.list.ToArray(); l.Add(b); }
            ch.buckets = l.ToArray();
        }
    }

    // ---- grass ---------------------------------------------------------------------------------

    static float Hash01(int x, int y, int salt)
    {
        unchecked
        {
            uint h = (uint)(x * 73856093) ^ (uint)(y * 19349663) ^ (uint)(salt * 83492791);
            h ^= h >> 13; h *= 0x5bd1e995; h ^= h >> 15;
            return (h & 0xffffff) / 16777216f;
        }
    }

    /// The grass on a terrain: main kind and clumps per tile, a second kind, and the colour.
    public static bool GrassFor(TerrainType t, out VSpecies a, out float da, out VSpecies b, out float db, out Color tint)
    {
        a = VSpecies.GrassLawn; b = VSpecies.GrassLawn; da = 0f; db = 0f; tint = new Color(0.32f, 0.46f, 0.16f);
        switch (t)
        {
            case TerrainType.Grassland: a = VSpecies.GrassLawn; da = 1.5f; b = VSpecies.GrassMeadow; db = 0.8f; tint = new Color(0.30f, 0.46f, 0.16f); break;
            case TerrainType.Plains: a = VSpecies.GrassMeadow; da = 1.2f; b = VSpecies.GrassLawn; db = 0.6f; tint = new Color(0.42f, 0.50f, 0.20f); break;
            case TerrainType.Steppe: a = VSpecies.GrassTussock; da = 0.9f; b = VSpecies.GrassLawn; db = 0.4f; tint = new Color(0.56f, 0.54f, 0.30f); break;
            case TerrainType.Savanna: a = VSpecies.GrassSavanna; da = 1.2f; b = VSpecies.GrassTussock; db = 0.3f; tint = new Color(0.74f, 0.62f, 0.30f); break;
            case TerrainType.Hills: a = VSpecies.GrassLawn; da = 1.2f; b = VSpecies.GrassMeadow; db = 0.5f; tint = new Color(0.34f, 0.46f, 0.18f); break;
            case TerrainType.Highlands: a = VSpecies.GrassTussock; da = 0.7f; b = VSpecies.GrassAlpine; db = 0.6f; tint = new Color(0.46f, 0.46f, 0.26f); break;
            case TerrainType.Forest: a = VSpecies.GrassLawn; da = 0.35f; tint = new Color(0.26f, 0.38f, 0.14f); break;
            case TerrainType.Taiga: a = VSpecies.GrassAlpine; da = 0.45f; tint = new Color(0.34f, 0.40f, 0.20f); break;
            case TerrainType.Jungle: a = VSpecies.GrassMeadow; da = 0.6f; tint = new Color(0.20f, 0.42f, 0.12f); break;
            case TerrainType.Swamp: a = VSpecies.GrassSedge; da = 1.3f; tint = new Color(0.36f, 0.44f, 0.20f); break;
            case TerrainType.Tundra: a = VSpecies.GrassAlpine; da = 1.2f; b = VSpecies.GrassTussock; db = 0.2f; tint = new Color(0.48f, 0.46f, 0.30f); break;
            case TerrainType.Beach: a = VSpecies.GrassTussock; da = 0.1f; tint = new Color(0.62f, 0.60f, 0.38f); break;
            case TerrainType.Island: a = VSpecies.GrassLawn; da = 0.8f; tint = new Color(0.30f, 0.48f, 0.18f); break;
            case TerrainType.Mountains: a = VSpecies.GrassAlpine; da = 0.25f; tint = new Color(0.40f, 0.44f, 0.24f); break;
            case TerrainType.Canyon: a = VSpecies.GrassTussock; da = 0.05f; tint = new Color(0.62f, 0.54f, 0.32f); break;
            case TerrainType.Desert: a = VSpecies.GrassTussock; da = 0.03f; tint = new Color(0.68f, 0.60f, 0.38f); break;
            case TerrainType.Wasteland: a = VSpecies.GrassTussock; da = 0.12f; tint = new Color(0.55f, 0.50f, 0.32f); break;
            case TerrainType.Badlands: a = VSpecies.GrassTussock; da = 0.05f; tint = new Color(0.62f, 0.52f, 0.32f); break;
            case TerrainType.Snow: a = VSpecies.GrassAlpine; da = 0.04f; tint = new Color(0.50f, 0.48f, 0.34f); break;
            case TerrainType.GeyserField: a = VSpecies.GrassAlpine; da = 0.15f; tint = new Color(0.50f, 0.52f, 0.30f); break;
            default: return false;
        }
        return da > 0f;
    }

    static bool MeadowFlowers(TerrainType t) => t == TerrainType.Grassland || t == TerrainType.Plains || t == TerrainType.Hills
                                                || t == TerrainType.Highlands || t == TerrainType.Tundra || t == TerrainType.Steppe;

    void BuildGrass(GChunk g)
    {
        g.built = true;
        GrassChunksBuilt++;
        if (d == null) return;
        float tm = BattlefieldScale.TileMetres;
        int per = Mathf.RoundToInt(GrassChunkM / tm);
        int t0x = g.x * per, t0z = g.z * per;
        float dens = GrassDensity;
        var pal = Pal;
        var map = new Dictionary<long, Bucket>();
        byte block = (byte)(BattlefieldData.TileFlag.Road | BattlefieldData.TileFlag.Structure | BattlefieldData.TileFlag.Water
                          | BattlefieldData.TileFlag.Lava | BattlefieldData.TileFlag.Paved | BattlefieldData.TileFlag.Crops);
        void Put(VSpecies s, int variant, Vector3 w, float scale, float yaw, float tall, Color? tint)
        {
            var e = VegetationLibrary.Get(s, variant);
            var mat = Mat(e.cat, 0, e.cat == Cat.Grass ? tint : null);
            long key = ((long)e.near.GetInstanceID() << 24) ^ mat.GetInstanceID();
            if (!map.TryGetValue(key, out var b)) map[key] = b = new Bucket { e = e, mat = mat, cat = Cat.Grass };
            b.list.Add(Matrix4x4.TRS(w, Quaternion.Euler(0f, yaw, 0f), new Vector3(scale, scale * tall, scale)));
        }
        for (int tz = t0z; tz < t0z + per && tz < d.tilesX; tz++)
            for (int tx = t0x; tx < t0x + per && tx < d.tilesX; tx++)
            {
                int i = tz * d.tilesX + tx;
                if ((d.tileFlags[i] & block) != 0) continue;
                var type = d.tileType[i];
                if (!GrassFor(type, out var ka, out float da, out var kb, out float db, out var tint)) continue;
                if (d.TileSlope(tx, tz) > 34f) continue;
                float celsius = 15f;
                if (d.cells.TryGetValue(d.tileCell[i], out var bc)) celsius = bc.celsius;
                if (celsius < -10f) continue;
                if (celsius < 4f) tint = Color.Lerp(tint, new Color(0.62f, 0.56f, 0.36f), Mathf.Clamp01((4f - celsius) / 14f) * 0.6f);
                else if (celsius > 30f) tint = Color.Lerp(tint, new Color(0.70f, 0.62f, 0.34f), Mathf.Clamp01((celsius - 30f) / 20f) * 0.5f);
                if (pal.alien) { ka = VSpecies.GrassAlien; kb = VSpecies.GrassAlien; tint = Color.Lerp(tint, pal.alienGrass, 0.8f); }
                // patchy: bare and lush areas, worn by noise
                float x0 = tx * tm, z0 = tz * tm;
                float patch = Mathf.PerlinNoise(x0 / 21f + seed * 0.013f, z0 / 21f + 5.1f);
                float k = Mathf.Lerp(0.25f, 1.45f, patch) * dens;
                float second = Mathf.PerlinNoise(x0 / 37f + 9.7f, z0 / 37f + seed * 0.007f);   // where the second kind takes over
                for (int pass = 0; pass < 2; pass++)
                {
                    float want = (pass == 0 ? da * (1.2f - second * 0.5f) : db * (0.4f + second)) * k;
                    var sp = pass == 0 ? ka : kb;
                    int n = Mathf.FloorToInt(want) + (Hash01(tx, tz, seed + 31 + pass) < want - Mathf.Floor(want) ? 1 : 0);
                    for (int q = 0; q < n; q++)
                    {
                        float jx = Hash01(tx * 7 + q, tz, seed + pass * 13), jz = Hash01(tx, tz * 7 + q, seed + 3 + pass * 13);
                        float x = (tx + jx) * tm, z = (tz + jz) * tm;
                        float r = Hash01(tx + q, tz - q, seed + 77 + pass);
                        var tt = Color.Lerp(tint, tint * 0.86f, Hash01(tx, tz, 5) * 0.6f);
                        tt.r = Mathf.Round(tt.r * 40f) / 40f; tt.g = Mathf.Round(tt.g * 40f) / 40f; tt.b = Mathf.Round(tt.b * 40f) / 40f;   // few materials
                        Put(sp, (q + tx) & 1, d.World(x, z) + Vector3.down * 0.04f, Mathf.Lerp(0.75f, 1.25f, r), r * 360f, Mathf.Lerp(0.8f, 1.25f, Hash01(tx, tz + q, 9)), tt);
                    }
                }
                // wildflowers in meadow patches (one colour per patch)
                if (MeadowFlowers(type) && !pal.alien)
                {
                    float fl = Mathf.PerlinNoise(x0 / 30f + 31.3f, z0 / 30f + seed * 0.011f);
                    if (fl > 0.6f && Hash01(tx, tz, seed + 501) < (fl - 0.6f) * 0.9f * dens)
                    {
                        int col = Mathf.FloorToInt(Mathf.PerlinNoise(x0 / 60f + 3.3f, z0 / 60f + 8.8f) * 5f) % 5;
                        if (celsius < 3f) col = 1;
                        float r = Hash01(tx, tz, seed + 503);
                        Put(VSpecies.Wildflowers, col, d.World((tx + r) * tm, (tz + 1f - r) * tm), Mathf.Lerp(0.8f, 1.3f, r), r * 360f, 1f, null);
                    }
                }
            }
        var list = new List<Bucket>();
        var rng = new System.Random(g.x * 7919 + g.z * 104729 + seed);
        foreach (var b in map.Values)
        {
            // shuffled so a prefix is an even thinning of the chunk
            var l = b.list;
            for (int i = l.Count - 1; i > 0; i--) { int j = rng.Next(i + 1); var t = l[i]; l[i] = l[j]; l[j] = t; }
            b.arr = l.ToArray();
            l.Clear();
            list.Add(b);
        }
        g.buckets = list.ToArray();
    }

    // ---- drawing -------------------------------------------------------------------------------

    readonly System.Diagnostics.Stopwatch genWatch = new System.Diagnostics.Stopwatch();
    bool firstFrame = true;
    static readonly int WindId = Shader.PropertyToID("_BattlefieldWind");
    readonly List<(GChunk g, float frac)> visibleGrass = new List<(GChunk, float)>(256);

    public void ApplyGlobals()
    {
        float t = Time.time;
        float gust = 0.8f + 0.35f * Mathf.PerlinNoise(t * 0.07f, seed * 0.01f);
        Shader.SetGlobalVector(WindId, new Vector4(windDir.x, windDir.y, windStrength * WindSetting * gust, 0f));
    }

    public void Draw(Camera cam)
    {
        if (cam == null) return;
        ApplyGlobals();
        GeometryUtility.CalculateFrustumPlanes(cam, planes);
        var cp = cam.transform.position;
        float lod = LodDistance, plantR = PlantRange, rockR = SmallRockRange;
        int calls = 0;
        foreach (var ch in chunks)
        {
            if (!ch.any || ch.buckets.Length == 0) continue;
            var cull = ch.b; cull.Expand(30f);
            if (!GeometryUtility.TestPlanesAABB(planes, cull)) continue;
            float dist = Mathf.Sqrt(ch.b.SqrDistance(cp));
            foreach (var b in ch.buckets)
            {
                Mesh mesh = b.e.near;
                var shadows = ShadowCastingMode.On;
                switch (b.cat)
                {
                    case Cat.Tree: if (dist > lod) mesh = b.e.far; break;
                    case Cat.BigRock: if (dist > lod * 1.5f) mesh = b.e.far; break;
                    case Cat.Rock: if (dist > rockR) continue; if (dist > lod) { mesh = b.e.far; shadows = ShadowCastingMode.Off; } break;
                    case Cat.Plant: if (dist > plantR) continue; if (dist > 120f) shadows = ShadowCastingMode.Off; break;
                    case Cat.Grass: if (dist > GrassRange) continue; shadows = ShadowCastingMode.Off; break;
                }
                var rp = new RenderParams(b.mat) { worldBounds = cull, shadowCastingMode = shadows, receiveShadows = true };
                var arr = b.arr;
                for (int start = 0; start < arr.Length; start += 1023)
                {
                    Graphics.RenderMeshInstanced(rp, mesh, 0, arr, Mathf.Min(1023, arr.Length - start), start);
                    calls++;
                }
            }
        }
        calls += DrawGrass(cp);
        DrawCalls = calls;
        firstFrame = false;
    }

    int DrawGrass(Vector3 cp)
    {
        GrassDrawn = 0;
        if (gchunks == null) return 0;
        float range = GrassRange;
        genWatch.Restart();
        float budgetMs = firstFrame ? 60f : 3f;
        visibleGrass.Clear();
        long want = 0;
        foreach (var g in gchunks)
        {
            float dist = Mathf.Sqrt(g.b.SqrDistance(cp));
            if (dist > range)
            {
                if (g.built && dist > range * 2f) { g.built = false; g.buckets = new Bucket[0]; }
                continue;
            }
            if (!GeometryUtility.TestPlanesAABB(planes, g.b)) continue;
            if (!g.built)
            {
                if (genWatch.Elapsed.TotalMilliseconds > budgetMs) continue;
                BuildGrass(g);
            }
            float frac = dist < range * 0.35f ? 1f : Mathf.Lerp(1f, 0.3f, (dist - range * 0.35f) / (range * 0.65f));
            visibleGrass.Add((g, frac));
            foreach (var b in g.buckets) want += Mathf.CeilToInt(b.arr.Length * frac);
        }
        float cap = want > MaxGrass ? MaxGrass / (float)want : 1f;
        int calls = 0;
        foreach (var (g, frac) in visibleGrass)
        {
            foreach (var b in g.buckets)
            {
                int n = Mathf.Min(b.arr.Length, Mathf.CeilToInt(b.arr.Length * frac * cap));
                if (n <= 0) continue;
                var rp = new RenderParams(b.mat) { worldBounds = g.b, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = true };
                for (int start = 0; start < n; start += 1023)
                {
                    Graphics.RenderMeshInstanced(rp, b.e.near, 0, b.arr, Mathf.Min(1023, n - start), start);
                    calls++;
                }
                GrassDrawn += n;
            }
        }
        return calls;
    }

    public string Describe()
    {
        var sb = new System.Text.StringBuilder();
        sb.Append($"{Count} plants and rocks ({Pal.name}, wind {windStrength * WindSetting:F2})");
        var l = new List<KeyValuePair<VSpecies, int>>(perSpecies);
        l.Sort((a, b) => b.Value.CompareTo(a.Value));
        for (int i = 0; i < l.Count && i < 8; i++) sb.Append(i == 0 ? ": " : ", ").Append(l[i].Key).Append(' ').Append(l[i].Value);
        return sb.ToString();
    }

    public void Dispose()
    {
        foreach (var m in mats.Values) if (m != null) Object.Destroy(m);
        mats.Clear();
        foreach (var ch in chunks) { ch.map.Clear(); ch.buckets = new Bucket[0]; }
        if (gchunks != null) foreach (var g in gchunks) { g.buckets = new Bucket[0]; g.built = false; }
    }
}
