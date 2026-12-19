using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// ASTEROID SURFACE — a low-gravity ground skirmish on a mined asteroid (2026-12-18)
//
// Jacob: "...little test battles and stuff in the different settings and contexts..." — one of them is the
// surface of a rock in the belt: two mining derricks and an ore depot to fight over, the gas giant hanging in
// the black overhead.
//
// The ground shooter runs unchanged on a synthetic BattlefieldData (a 256 m heightfield: rolling regolith,
// craters with raised rims, boulders as low Structure tiles for cover); ICombatSpace adds the rest:
//   GravityScale  0.18 — jumps carry 5x higher and further, falls are slow (fall damage barely triggers).
//   CeilingY      ground + 18 m: the suits' tether lines stop anyone jumping off into space.
// Traces, paths and walkability are the battlefield's own (OwnsTraces = false). Everyone wears a sealed suit.
// ============================================================================================
public sealed class AsteroidSurface : ICombatSpace
{
    public const float Gravity = 0.18f, Tether = 18f;
    public readonly BattlefieldData data;
    public readonly Vector3 origin;
    public GcWorld w;
    public GameObject view;
    public readonly Vector3[] derricks = new Vector3[2];
    public Vector3 depot, blueStart, redStart;
    readonly List<Vector4> boulders = new List<Vector4>();   // local xz, radius, height
    readonly int seed;

    static readonly Dictionary<int, Mesh[]> meshCache = new Dictionary<int, Mesh[]>();

    public AsteroidSurface(Vector3 origin, int seed)
    {
        this.origin = origin; this.seed = seed;
        data = Bake();
    }

    BattlefieldData Bake()
    {
        const int N = 128;
        var rng = new System.Random(seed);
        var d = new BattlefieldData { tilesX = N, vertsX = N + 1, sizeMetres = N * 2f, origin = origin, cellsAcross = 1, gridW = 1, gridH = 1 };
        int V = N + 1;
        d.height = new float[V * V];
        d.waterY = new float[V * V];
        for (int i = 0; i < d.waterY.Length; i++) d.waterY[i] = float.NaN;
        float ox = (float)rng.NextDouble() * 100f, oz = (float)rng.NextDouble() * 100f;
        var craters = new List<Vector4>();
        for (int k = 0; k < 9; k++) craters.Add(new Vector4(20f + (float)rng.NextDouble() * 216f, 20f + (float)rng.NextDouble() * 216f, 8f + (float)rng.NextDouble() * 22f, 0f));
        for (int z = 0; z < V; z++)
            for (int x = 0; x < V; x++)
            {
                float mx = x * 2f, mz = z * 2f;
                float h = Mathf.PerlinNoise(ox + mx * 0.012f, oz + mz * 0.012f) * 9f + Mathf.PerlinNoise(ox + mx * 0.05f, oz + mz * 0.05f) * 2f;
                // the asteroid's curve: the field falls away towards its edges
                float ex = mx / 256f - 0.5f, ez = mz / 256f - 0.5f;
                h -= (ex * ex + ez * ez) * 26f;
                foreach (var c in craters)
                {
                    float r = Mathf.Sqrt((mx - c.x) * (mx - c.x) + (mz - c.y) * (mz - c.y)) / c.z;
                    if (r < 1f) h -= (1f - r * r) * c.z * 0.28f;
                    else if (r < 1.5f) h += Mathf.Sin((r - 1f) / 0.5f * Mathf.PI) * c.z * 0.07f;
                }
                d.height[z * V + x] = h;
            }
        d.tileType = new TerrainType[N * N];
        d.tileCell = new int[N * N];
        d.tileFlags = new byte[N * N];
        d.structureTop = new float[N * N];
        for (int i = 0; i < N * N; i++) d.tileType[i] = TerrainType.Regolith;

        blueStart = new Vector3(40f, 0f, 40f);
        redStart = new Vector3(216f, 0f, 216f);
        derricks[0] = new Vector3(70f + (float)rng.NextDouble() * 30f, 0f, 170f + (float)rng.NextDouble() * 20f);
        derricks[1] = new Vector3(170f + (float)rng.NextDouble() * 20f, 0f, 70f + (float)rng.NextDouble() * 30f);
        depot = new Vector3(150f, 0f, 150f);
        // Boulders (cover), kept off the spawns and objective pads.
        for (int k = 0; k < 70; k++)
        {
            float bx = 8f + (float)rng.NextDouble() * 240f, bz = 8f + (float)rng.NextDouble() * 240f;
            var p = new Vector3(bx, 0f, bz);
            if (Near(p, blueStart, 14f) || Near(p, redStart, 14f) || Near(p, derricks[0], 12f) || Near(p, derricks[1], 12f) || Near(p, depot, 12f)) continue;
            float r = 1.2f + (float)rng.NextDouble() * 2.2f, h = 1.2f + (float)rng.NextDouble() * 1.8f;
            boulders.Add(new Vector4(bx, bz, r, h));
            int t0x = (int)((bx - r) / 2f), t1x = (int)((bx + r) / 2f), t0z = (int)((bz - r) / 2f), t1z = (int)((bz + r) / 2f);
            float ground = d.HeightAt(bx, bz);
            for (int tz = Mathf.Max(0, t0z); tz <= Mathf.Min(N - 1, t1z); tz++)
                for (int tx = Mathf.Max(0, t0x); tx <= Mathf.Min(N - 1, t1x); tx++)
                {
                    int i = tz * N + tx;
                    d.tileFlags[i] |= (byte)BattlefieldData.TileFlag.Structure;
                    d.structureTop[i] = Mathf.Max(d.structureTop[i], ground + h);
                }
        }
        // The derrick towers (one tile, tall) and the depot's ore hoppers.
        foreach (var p in new[] { derricks[0] + new Vector3(4f, 0f, 4f), derricks[1] + new Vector3(4f, 0f, 4f), depot + new Vector3(-5f, 0f, 3f), depot + new Vector3(5f, 0f, -3f) })
        {
            int i = (int)(p.z / 2f) * N + (int)(p.x / 2f);
            d.tileFlags[i] |= (byte)BattlefieldData.TileFlag.Structure;
            d.structureTop[i] = d.HeightAt(p.x, p.z) + 8f;
        }
        d.summary = $"Asteroid surface: {boulders.Count} boulders, {craters.Count} craters, gravity {Gravity:0.00} g";
        return d;
    }

    static bool Near(Vector3 a, Vector3 b, float r) { float dx = a.x - b.x, dz = a.z - b.z; return dx * dx + dz * dz < r * r; }

    public Vector3 World(Vector3 local) => data.World(local.x, local.z);

    public void BuildView(Transform parent)
    {
        view = new GameObject("AsteroidSurface");
        view.transform.SetParent(parent, false);
        view.transform.position = origin;
        if (!meshCache.TryGetValue(seed, out var meshes)) { meshes = new[] { TerrainMesh(), PropMesh() }; meshCache[seed] = meshes; }
        foreach (var m in meshes)
        {
            var go = new GameObject(m.name);
            go.transform.SetParent(view.transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = m;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = GroundUnitModels.Material;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            GroundUnitModels.SetTint(mr, new Color(0.8f, 0.55f, 0.2f));
        }
    }

    Mesh TerrainMesh()
    {
        int V = data.vertsX;
        var v = new Vector3[V * V]; var c = new Color[V * V]; var t = new int[(V - 1) * (V - 1) * 6];
        var rng = new System.Random(seed + 11);
        for (int z = 0; z < V; z++)
            for (int x = 0; x < V; x++)
            {
                int i = z * V + x;
                float h = data.height[i];
                v[i] = new Vector3(x * 2f, h, z * 2f);
                float n = Mathf.PerlinNoise(x * 0.09f + 3f, z * 0.09f + 7f);
                float k = Mathf.Clamp01(0.35f + h * 0.03f) * 0.5f + n * 0.25f + (float)rng.NextDouble() * 0.05f;
                c[i] = new Color(0.32f + k * 0.35f, 0.3f + k * 0.32f, 0.28f + k * 0.28f, 0f);
            }
        int ti = 0;
        for (int z = 0; z < V - 1; z++)
            for (int x = 0; x < V - 1; x++)
            {
                int i0 = z * V + x, i1 = i0 + 1, i2 = i0 + V, i3 = i2 + 1;
                t[ti++] = i0; t[ti++] = i2; t[ti++] = i1;
                t[ti++] = i1; t[ti++] = i2; t[ti++] = i3;
            }
        var m = new Mesh { name = "AsteroidGround", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
        m.vertices = v; m.colors = c; m.triangles = t;
        m.RecalculateNormals(); m.RecalculateBounds();
        return m;
    }

    Mesh PropMesh()
    {
        var b = new UnitMeshBuilder();
        var rng = new System.Random(seed + 5);
        foreach (var bo in boulders)
        {
            float g = data.HeightAt(bo.x, bo.y);
            float sh = 0.25f + (float)rng.NextDouble() * 0.15f;
            b.Sphere(new Vector3(bo.x, g + bo.w * 0.35f, bo.y), new Vector3(bo.z * 1.05f, bo.w * 0.8f, bo.z * 0.9f), UnitPaint.Plain(sh, sh * 0.95f, sh * 0.9f), 9, Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, (float)rng.NextDouble() * 20f));
        }
        for (int k = 0; k < 2; k++)
        {
            var p = derricks[k];
            float g = data.HeightAt(p.x, p.z);
            Vector3 c = new Vector3(p.x, g, p.z);
            b.Box(c + Vector3.up * 0.15f, new Vector3(9f, 0.3f, 9f), UnitPaint.Plain(0.3f, 0.3f, 0.32f));
            Vector3 tw = c + new Vector3(4f, 0f, 4f);
            for (int s = 0; s < 4; s++)
            {
                Vector3 off = new Vector3((s & 1) == 0 ? -0.8f : 0.8f, 0f, (s & 2) == 0 ? -0.8f : 0.8f);
                b.Seg(tw + off, tw + Vector3.up * 8f + off * 0.3f, 0.2f, 0.2f, UnitPaint.Plain(0.55f, 0.45f, 0.2f));
            }
            b.Cyl(tw, tw + Vector3.up * 0.6f, 1.3f, UnitPaint.Plain(0.25f, 0.25f, 0.27f), 10);
            b.Ball(tw + Vector3.up * 8.2f, 0.4f, UnitPaint.Glow(new Color(1f, 0.4f, 0.1f)), 8);
            b.Box(c + new Vector3(-2f, 0.9f, -2f), new Vector3(2.4f, 1.5f, 1.6f), UnitPaint.Mark(0.7f));
        }
        {
            float g = data.HeightAt(depot.x, depot.z);
            Vector3 c = new Vector3(depot.x, g, depot.z);
            b.Box(c + Vector3.up * 0.15f, new Vector3(16f, 0.3f, 12f), UnitPaint.Plain(0.28f, 0.28f, 0.3f));
            foreach (var o in new[] { new Vector3(-5f, 0f, 3f), new Vector3(5f, 0f, -3f) })
            {
                b.Cyl(c + o, c + o + Vector3.up * 5f, 1.4f, UnitPaint.Plain(0.45f, 0.42f, 0.36f), 12);
                b.Cone(c + o + Vector3.up * 5f, c + o + Vector3.up * 7.5f, 1.4f, UnitPaint.Plain(0.4f, 0.38f, 0.33f), 12);
            }
            b.Box(c + new Vector3(0f, 1f, 0f), new Vector3(3f, 2f, 2f), UnitPaint.Mark(0.7f));
            b.Box(c + new Vector3(0f, 2.05f, 0f), new Vector3(2.6f, 0.08f, 1.6f), UnitPaint.Glow(new Color(0.3f, 0.9f, 1f)));
        }
        return b.ToMesh("AsteroidProps");
    }

    // ---- ICombatSpace ---------------------------------------------------------------------------

    public string SpaceName => "asteroid surface";
    public BattlefieldData Data => data;
    public bool OwnsTraces => false;
    public float HeightAt(Vector3 world) => origin.y + data.HeightAt(world.x - origin.x, world.z - origin.z);
    public float CeilingY(Vector3 world) => HeightAt(world) + Tether;
    public float GravityScale(Vector3 world) => Gravity;
    public bool Vacuum(Vector3 world) => false;     // everyone is suited out here
    public bool Walkable(Vector3 world, float feetY, float stepUp) => true;
    public bool Raycast(Vector3 from, Vector3 dir, float maxDist, out float dist, out Vector3 normal, out GcSurface surf)
    {
        if (w != null) return w.TraceTerrain(from, dir, maxDist, out dist, out normal, out surf);
        dist = maxDist; normal = Vector3.up; surf = GcSurface.None;
        return false;
    }
    public bool FindPath(Vector3 from, Vector3 to, List<Vector3> outPath) => false;
    public Vector3 Snap(Vector3 slot, Vector3 anchor) => slot;
}
