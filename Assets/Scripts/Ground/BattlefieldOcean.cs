using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// THE MOVING OCEAN OF A BATTLEFIELD (2026-12-18, docs/battle-theatres.md §5, stage A3).
///
/// Jacob: "Work on under water plans and the movement of the waves and the ocean", and earlier "Please
/// really work on how water is rendered at every level of play". Until now the battlefield's sea was a
/// flat sheet per terrain chunk; its waves existed only in the normal map. Now:
///
///   ONE GRID   a camera-following grid (321 x 321 vertices, 0.5 m apart under the camera and spreading
///              out geometrically to ~1.3 km), drawn in one draw per pass (Battlefield/Water: from above and
///              the underside). It is clipped to the water by the OCEAN TEXTURE baked here from the builder's
///              data, one texel per 2 m vertex: still surface, signed depth, shore travel time, openness.
///   WAVES      eight Gerstner waves (Resources/Shaders/BattlefieldOcean.hlsl, mirrored below): three swells
///              40-120 m long running with the world's prevailing wind, five chop waves 3-26 m spread round
///              it. Height and steepness from the SEA STATE: the world's air (no air: a glassy sea with a
///              faint swell), a seeded jitter, ocean worlds rougher; alien seas (methane, ammonia, sulphur)
///              in lower gravity run slower. Lakes, rivers and pools get only a little chop.
///   SHOALING   every wave fades in water shallower than a quarter of its length; a SHORE SWELL takes over
///              whose phase is the travel time to the shore (an eikonal solve at sqrt(g h)), so near land
///              the crests turn parallel to the beach, slow and bunch up, grow (Green's law) until they are
///              0.38 x the depth, then break; past the waterline the SWASH runs up the sand and drains back,
///              and the terrain darkens the sand it has just wet (OceanWetSand, read by Battlefield/Terrain).
///   PREVAILING WIND  the same on the globe and the battlefield: along the latitude lines, westward in the
///              tropics and the polar caps, eastward in the mid-latitudes, flipped per world by its seed
///              (GlobeSwell feeds Planet/Surface's swell normals).
///   FLOATING   HeightAt / NormalAt / Displacement give the same surface on the CPU (no LOD fade), so boats,
///              debris and units can ride it; a few buoys, crates, barrels and logs near the coast show it.
///
/// Dev: BattlefieldOcean.SetSeaState(0..1) (calm .. storm; -1 = the world's own), or - / = in the viewer.
[DefaultExecutionOrder(10002)]
public sealed class BattlefieldOcean : MonoBehaviour
{
    public const int MaxWaves = 8;
    const int GridHalf = 160;              // 321 x 321 vertices
    const float GridSpacing = 0.5f;        // metres between vertices under the camera
    const float GridExtent = 1300f;        // half-width of the grid
    const float Gravity = 9.81f;

    public static BattlefieldOcean Instance { get; private set; }
    /// The ocean's clock: the time HeightAt and the shaders use (seconds).
    public static float Clock { get; private set; }
    /// Sea state on show, 0 calm .. 1 storm.
    public static float SeaState => Instance != null ? Instance.state : 0f;

    BattlefieldData d;
    Texture2D tex;
    Mesh grid;
    Material mat;
    readonly List<Material> ownMats = new List<Material>();
    GameObject gridGo;
    float gridB;                           // spacing growth: spacing(x) = GridSpacing + gridB * |x|

    // CPU copy of the ocean texture (r, g, b, a per vertex).
    float[] still, depth, travel, open;
    int V;
    float tm;

    // The world's sea.
    float worldState, state, gEff, windAngle;
    float overrideState = -1f;
    int seed;

    // The wave set (shared with the shader).
    readonly Vector4[] waveA = new Vector4[MaxWaves];
    readonly Vector4[] waveB = new Vector4[MaxWaves];
    Vector4 shore;
    float whitecap;
    float causticClock;

    static readonly int IdTex = Shader.PropertyToID("_OceanTex");
    static readonly int IdTexMap = Shader.PropertyToID("_OceanTexMap");
    static readonly int IdTexInfo = Shader.PropertyToID("_OceanTexInfo");
    static readonly int IdWaveA = Shader.PropertyToID("_OceanWaveA");
    static readonly int IdWaveB = Shader.PropertyToID("_OceanWaveB");
    static readonly int IdShore = Shader.PropertyToID("_OceanShore");
    static readonly int IdState = Shader.PropertyToID("_OceanState");
    static readonly int IdGrid = Shader.PropertyToID("_OceanGrid");
    static readonly int IdTime = Shader.PropertyToID("_OceanTime");
    static readonly int IdCaustic = Shader.PropertyToID("_OceanCausticTime");

    // ============================================================================================
    // BUILD
    // ============================================================================================

    /// Make the ocean of a freshly built field (BattlefieldBuilder, after the meshes). `seaFraction` is the
    /// builder's blurred open-sea channel per vertex. Null when the field has no water at all.
    public static BattlefieldOcean Create(BattlefieldBuilder.Result res, float[] seaFraction)
    {
        var d = res.data;
        bool any = false;
        for (int i = 0; i < d.waterY.Length && !any; i++) any = !float.IsNaN(d.waterY[i]);
        if (!any) return null;
        var shader = Resources.Load<Shader>("Shaders/BattlefieldWater");
        if (shader == null) { Debug.LogWarning("[Battlefield] Shaders/BattlefieldWater missing: no water drawn."); return null; }

        var go = new GameObject("BattlefieldOcean");
        go.transform.SetParent(res.root.transform, false);
        var o = go.AddComponent<BattlefieldOcean>();
        o.d = d;
        o.mat = new Material(shader) { name = "BattlefieldWater" };
        res.materials.Add(o.mat);
        // Alien seas (methane, ammonia, sulphur...) take the world's sea colour; Earth-like seas keep the
        // tuned turquoise-to-navy look.
        if (d.hasSea && d.alienSea)
        {
            var sc = d.seaColor;
            o.mat.SetColor("_ShallowColor", new Color(Mathf.Min(1f, sc.r * 1.8f + 0.08f), Mathf.Min(1f, sc.g * 1.8f + 0.08f), Mathf.Min(1f, sc.b * 1.8f + 0.08f), 0.35f));
            o.mat.SetColor("_DeepColor", new Color(sc.r * 0.45f, sc.g * 0.45f, sc.b * 0.45f, 0.95f));
        }
        o.Bake(seaFraction);
        o.WorldSea();
        o.ApplyState();
        o.BuildGrid(go.transform);
        res.meshes.Add(o.grid);
        Instance = o;
        o.MakeFloaters(go.transform);
        o.PushGlobals();
        return o;
    }

    /// The ocean texture: still surface, signed depth, shore travel time, openness.
    void Bake(float[] seaFraction)
    {
        V = d.vertsX; tm = BattlefieldScale.TileMetres;
        int VV = V * V;
        still = new float[VV]; depth = new float[VV]; travel = new float[VV]; open = new float[VV];
        for (int i = 0; i < VV; i++)
        {
            float wy = d.waterY[i], g = d.height[i];
            bool water = !float.IsNaN(wy) && wy > g - 2f;
            still[i] = float.IsNaN(wy) ? g - 0.3f : wy;
            depth[i] = still[i] - g;
            float sea = seaFraction != null ? Mathf.Clamp01(seaFraction[i] * 1.5f) : 0f;
            open[i] = water ? 0.1f + 0.9f * sea : 0f;
        }

        // Shore travel time: 0 on land, then sweep outward with slowness 1 / sqrt(g h) (chamfer, two rounds).
        float g0 = Mathf.Max(0.5f, GravityOf());
        var slow = new float[VV];
        for (int i = 0; i < VV; i++)
        {
            slow[i] = 1f / Mathf.Sqrt(g0 * Mathf.Clamp(depth[i], 0.3f, 40f));
            travel[i] = depth[i] <= 0.05f ? 0f : 1e6f;
        }
        float diag = tm * 1.41421356f;
        for (int round = 0; round < 2; round++)
        {
            for (int z = 0; z < V; z++)
                for (int x = 0; x < V; x++)
                {
                    int i = z * V + x;
                    if (travel[i] == 0f) continue;
                    float best = travel[i];
                    if (x > 0) best = Mathf.Min(best, travel[i - 1] + tm * 0.5f * (slow[i] + slow[i - 1]));
                    if (z > 0)
                    {
                        best = Mathf.Min(best, travel[i - V] + tm * 0.5f * (slow[i] + slow[i - V]));
                        if (x > 0) best = Mathf.Min(best, travel[i - V - 1] + diag * 0.5f * (slow[i] + slow[i - V - 1]));
                        if (x < V - 1) best = Mathf.Min(best, travel[i - V + 1] + diag * 0.5f * (slow[i] + slow[i - V + 1]));
                    }
                    travel[i] = best;
                }
            for (int z = V - 1; z >= 0; z--)
                for (int x = V - 1; x >= 0; x--)
                {
                    int i = z * V + x;
                    if (travel[i] == 0f) continue;
                    float best = travel[i];
                    if (x < V - 1) best = Mathf.Min(best, travel[i + 1] + tm * 0.5f * (slow[i] + slow[i + 1]));
                    if (z < V - 1)
                    {
                        best = Mathf.Min(best, travel[i + V] + tm * 0.5f * (slow[i] + slow[i + V]));
                        if (x < V - 1) best = Mathf.Min(best, travel[i + V + 1] + diag * 0.5f * (slow[i] + slow[i + V + 1]));
                        if (x > 0) best = Mathf.Min(best, travel[i + V - 1] + diag * 0.5f * (slow[i] + slow[i + V - 1]));
                    }
                    travel[i] = best;
                }
        }
        // No land anywhere: no shore swell (a constant field has no slope).
        for (int i = 0; i < VV; i++) if (travel[i] > 1e5f) travel[i] = 0f;
        // Soften the chamfer's octagonal fronts (one 3 x 3 pass over the water only).
        var tmp = (float[])travel.Clone();
        for (int z = 1; z < V - 1; z++)
            for (int x = 1; x < V - 1; x++)
            {
                int i = z * V + x;
                if (travel[i] == 0f) continue;
                float sum = 0f;
                for (int dz = -1; dz <= 1; dz++) for (int dx = -1; dx <= 1; dx++) sum += travel[i + dz * V + dx];
                tmp[i] = sum / 9f;
            }
        travel = tmp;

        tex = new Texture2D(V, V, TextureFormat.RGBAHalf, false, true)
        {
            name = "BattlefieldOceanTex", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp,
        };
        var px = new ushort[VV * 4];
        for (int i = 0; i < VV; i++)
        {
            px[i * 4] = Mathf.FloatToHalf(still[i]);
            px[i * 4 + 1] = Mathf.FloatToHalf(depth[i]);
            px[i * 4 + 2] = Mathf.FloatToHalf(travel[i]);
            px[i * 4 + 3] = Mathf.FloatToHalf(open[i]);
        }
        tex.SetPixelData(px, 0);
        tex.Apply(false, true);
    }

    float GravityOf() => d.alienSea ? Gravity * 0.45f : Gravity;

    /// The world's own sea state and prevailing wind.
    void WorldSea()
    {
        var b = d.body;
        seed = Mathf.RoundToInt(Mathf.Repeat(b.terrainSeed * 7.31f, 1f) * 100000f) + b.id * 131;
        float air = Mathf.Clamp01(b.atmosphereThickness);
        float jitter = Hash01(seed * 0.37f) - 0.5f;
        worldState = air < 0.05f ? 0.04f : Mathf.Clamp(0.18f + 0.42f * air + 0.3f * jitter, 0.08f, 0.85f);
        if (b.type == CelestialBodyType.OceanPlanet) worldState = Mathf.Min(0.95f, worldState + 0.12f);
        if (d.alienSea) worldState *= 0.8f;
        gEff = GravityOf();
        // The prevailing wind at the field's centre, in the field's frame (x east along E, z north along N).
        Vector3 c = d.C;
        float cosLat = Mathf.Sqrt(Mathf.Max(1e-6f, c.x * c.x + c.z * c.z));
        Vector3 east = new Vector3(-c.z, 0f, c.x) / cosLat;      // toward increasing longitude atan2(z, x), as Planet/Surface
        float sgn = WindSign(c.y, b);
        Vector2 w = new Vector2(Vector3.Dot(east, d.E), Vector3.Dot(east, d.N)) * sgn;
        if (w.sqrMagnitude < 1e-6f) w = new Vector2(1f, 0f);
        windAngle = Mathf.Atan2(w.y, w.x) + (Hash01(seed * 0.91f) - 0.5f) * 0.6f;
    }

    /// +1 / -1: which way the prevailing wind runs along the latitude lines at sin(latitude) = `sinLat`.
    static float WindSign(float sinLat, CelestialBody b)
    {
        float lat = Mathf.Abs(Mathf.Asin(Mathf.Clamp(sinLat, -1f, 1f)));
        float band = lat < 0.52f ? -1f : (lat < 1.05f ? 1f : -1f);   // trades, westerlies, polar easterlies
        return band * WorldFlip(b);
    }

    static float WorldFlip(CelestialBody b) => ((b.id * 7 + Mathf.RoundToInt(b.terrainSeed * 13f)) & 1) == 0 ? 1f : -1f;

    /// Planet/Surface's swell (GlobeSurface): x = the world's flip (the shader works out the latitude
    /// bands itself, the same as WindSign), y = swell strength (0 on airless worlds).
    public static Vector4 GlobeSwell(CelestialBody b)
    {
        if (b == null) return new Vector4(1f, 0f, 0f, 0f);
        float air = Mathf.Clamp01(b.atmosphereThickness);
        float strength = air < 0.05f ? 0.15f : Mathf.Lerp(0.5f, 1f, air);
        return new Vector4(WorldFlip(b), strength, 0f, 0f);
    }

    static float Hash01(float x) { float s = Mathf.Sin(x * 12.9898f + 78.233f) * 43758.5453f; return s - Mathf.Floor(s); }

    /// The eight waves and the shore swell for sea state `state`.
    void ApplyState()
    {
        state = overrideState >= 0f ? overrideState : worldState;
        float S = Mathf.Clamp01(state);
        float swellL = Mathf.Lerp(40f, 120f, S), chopL = Mathf.Lerp(5f, 12f, S);
        float q = Mathf.Lerp(0.25f, 0.85f, S);
        float spread = Mathf.Lerp(1.2f, 0.7f, S);
        float swellSteep = Mathf.Lerp(0.0015f, 0.011f, S), chopSteep = Mathf.Lerp(0.003f, 0.018f, S);
        if (d.body.atmosphereThickness < 0.05f) chopSteep *= 0.15f;   // no wind: hardly any chop
        for (int i = 0; i < MaxWaves; i++)
        {
            bool swell = i < 3;
            float lambda = swell ? swellL * Lams[i] : chopL * Lams[i];
            float steep = (swell ? swellSteep : chopSteep) * Steeps[i];
            float amp = steep * lambda;
            float k = 2f * Mathf.PI / lambda;
            float ang = windAngle + Angles[i] * (swell ? 1f : spread);
            float omega = Mathf.Sqrt(gEff * k);
            float Q = Mathf.Min(1f, q / (k * amp * MaxWaves));
            float phase = Hash01(seed + i * 17.3f) * 6.2831853f;
            waveA[i] = new Vector4(Mathf.Cos(ang), Mathf.Sin(ang), k, amp);
            waveB[i] = new Vector4(omega, Q, phase, swell ? 1f : 0f);
        }
        float a0 = waveA[0].w * 1.2f + 0.05f;
        shore = new Vector4(Mathf.Sqrt(gEff * 2f * Mathf.PI / swellL), a0, Mathf.Min(1.2f, 0.12f + 0.9f * a0), d.origin.y);
        whitecap = 1f - q * Mathf.Lerp(1.4f, 0.55f, S);
    }

    static readonly float[] Lams = { 1f, 0.72f, 0.5f, 2.2f, 1.5f, 1.1f, 0.8f, 0.55f };
    static readonly float[] Steeps = { 1f, 0.8f, 0.6f, 1f, 0.9f, 0.8f, 0.7f, 0.6f };
    static readonly float[] Angles = { 0f, 0.32f, -0.45f, 0.6f, -0.35f, 0.95f, -0.8f, 0.2f };

    /// The camera-following grid: x(i) = sign(i) * (s0 / b) * (e^(|i| b) - 1), so spacing = s0 + b |x|.
    void BuildGrid(Transform parent)
    {
        // Solve (s0 / b)(e^(n b) - 1) = extent for b (bisection).
        float lo = 1e-4f, hi = 0.2f;
        for (int it = 0; it < 60; it++)
        {
            float mid = (lo + hi) * 0.5f;
            float x = GridSpacing / mid * (Mathf.Exp(GridHalf * mid) - 1f);
            if (x > GridExtent) hi = mid; else lo = mid;
        }
        gridB = (lo + hi) * 0.5f;
        int row = GridHalf * 2 + 1;
        var coord = new float[row];
        for (int i = -GridHalf; i <= GridHalf; i++)
            coord[i + GridHalf] = Mathf.Sign(i) * GridSpacing / gridB * (Mathf.Exp(Mathf.Abs(i) * gridB) - 1f);
        var verts = new Vector3[row * row];
        for (int z = 0; z < row; z++)
            for (int x = 0; x < row; x++)
                verts[z * row + x] = new Vector3(coord[x], 0f, coord[z]);
        var tris = new int[(row - 1) * (row - 1) * 6];
        int t = 0;
        for (int z = 0; z < row - 1; z++)
            for (int x = 0; x < row - 1; x++)
            {
                int a = z * row + x, b = a + 1, c = a + row, e = c + 1;
                // Diagonals turn toward the centre so the rings stay symmetric.
                bool flip = (x < GridHalf) == (z < GridHalf);
                if (flip) { tris[t++] = a; tris[t++] = c; tris[t++] = e; tris[t++] = a; tris[t++] = e; tris[t++] = b; }
                else { tris[t++] = a; tris[t++] = c; tris[t++] = b; tris[t++] = b; tris[t++] = c; tris[t++] = e; }
            }
        grid = new Mesh { name = "BattlefieldOceanGrid", indexFormat = IndexFormat.UInt32 };
        grid.vertices = verts;
        grid.triangles = tris;
        grid.bounds = new Bounds(Vector3.zero, new Vector3(GridExtent * 2f, 4000f, GridExtent * 2f));
        gridGo = new GameObject("OceanGrid");
        gridGo.transform.SetParent(parent, false);
        gridGo.AddComponent<MeshFilter>().sharedMesh = grid;
        var mr = gridGo.AddComponent<MeshRenderer>();
        mr.sharedMaterial = mat;
        mr.shadowCastingMode = ShadowCastingMode.Off;
        mr.receiveShadows = true;
        mr.lightProbeUsage = LightProbeUsage.Off;
        mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
    }

    void PushGlobals()
    {
        float size = V * tm;
        Shader.SetGlobalTexture(IdTex, tex);
        // Texel i's centre sits on vertex i (local x = i * tm): uv = (x / tm + 0.5) / V.
        Shader.SetGlobalVector(IdTexMap, new Vector4(1f / size, 1f / size, 0.5f / V - d.origin.x / size, 0.5f / V - d.origin.z / size));
        Shader.SetGlobalVector(IdTexInfo, new Vector4(1f / V, tm, 0f, 0f));
        Shader.SetGlobalVectorArray(IdWaveA, waveA);
        Shader.SetGlobalVectorArray(IdWaveB, waveB);
        Shader.SetGlobalVector(IdShore, shore);
        Shader.SetGlobalVector(IdState, new Vector4(state, whitecap, 1f, windAngle));
        Shader.SetGlobalFloat(IdTime, Clock);
        Shader.SetGlobalFloat(IdCaustic, causticClock);
    }

    // ============================================================================================
    // PER FRAME
    // ============================================================================================

    void LateUpdate()
    {
        if (d == null) return;
        float dt = Time.deltaTime;
        Clock += dt;
        causticClock += dt * (0.6f + 0.9f * state);
        Shader.SetGlobalFloat(IdTime, Clock);
        Shader.SetGlobalFloat(IdCaustic, causticClock);
        var cam = Camera.main;
        if (cam != null && gridGo != null)
        {
            // Under the camera (densest there), but never off the field: every bit of water stays
            // within the grid's reach however far out the camera zooms.
            var p = cam.transform.position;
            float px = Mathf.Clamp(p.x, d.origin.x, d.origin.x + d.sizeMetres), pz = Mathf.Clamp(p.z, d.origin.z, d.origin.z + d.sizeMetres);
            float sx = Mathf.Round(px / GridSpacing) * GridSpacing, sz = Mathf.Round(pz / GridSpacing) * GridSpacing;
            gridGo.transform.position = new Vector3(sx, d.origin.y, sz);
            Shader.SetGlobalVector(IdGrid, new Vector4(sx, sz, GridSpacing, gridB));
        }
        UpdateFloaters();
    }

    void OnDestroy()
    {
        if (Instance == this)
        {
            Instance = null;
            Shader.SetGlobalVector(IdState, Vector4.zero);   // the terrain's wet sand turns off
        }
        if (tex != null) Destroy(tex);
        foreach (var m in ownMats) if (m != null) Destroy(m);
        ownMats.Clear();
    }

    // ============================================================================================
    // DEV
    // ============================================================================================

    /// Calm (0) .. storm (1) for screenshots; a negative value goes back to the world's own sea.
    public static void SetSeaState(float s)
    {
        var o = Instance;
        if (o == null) return;
        o.overrideState = s < 0f ? -1f : Mathf.Clamp01(s);
        o.ApplyState();
        o.PushGlobals();
    }

    // ============================================================================================
    // THE SURFACE ON THE CPU (the same sum as BattlefieldOcean.hlsl, without the grid's LOD fade)
    // ============================================================================================

    /// One evaluation at a still point.
    public struct Surface
    {
        public Vector3 disp;      // from the still point
        public Vector3 normal;
        public float stillY;      // world y of the still water
        public bool water;
    }

    Vector4 Sample(float wx, float wz)
    {
        float fx = (wx - d.origin.x) / tm, fz = (wz - d.origin.z) / tm;
        if (fx < 0f || fz < 0f || fx > V - 1 || fz > V - 1) return new Vector4(0f, 0f, 0f, 0f);
        int ix = Mathf.Min((int)fx, V - 2), iz = Mathf.Min((int)fz, V - 2);
        float ax = fx - ix, az = fz - iz;
        int i0 = iz * V + ix, i1 = i0 + 1, i2 = i0 + V, i3 = i2 + 1;
        float w0 = (1 - ax) * (1 - az), w1 = ax * (1 - az), w2 = (1 - ax) * az, w3 = ax * az;
        return new Vector4(
            still[i0] * w0 + still[i1] * w1 + still[i2] * w2 + still[i3] * w3,
            depth[i0] * w0 + depth[i1] * w1 + depth[i2] * w2 + depth[i3] * w3,
            travel[i0] * w0 + travel[i1] * w1 + travel[i2] * w2 + travel[i3] * w3,
            open[i0] * w0 + open[i1] * w1 + open[i2] * w2 + open[i3] * w3);
    }

    static float Fract(float x) => x - Mathf.Floor(x);
    static float Smooth(float a, float b, float x) { float t = Mathf.Clamp01((x - a) / (b - a)); return t * t * (3f - 2f * t); }

    // The same small-argument hash as OceanHash (no big sin(), so the CPU and every GPU agree).
    static float HashV(float x, float y)
    {
        float a = Fract(x * 0.1031f), b = Fract(y * 0.1031f), c = a;
        float dd = a * (b + 33.33f) + b * (c + 33.33f) + c * (a + 33.33f);
        a += dd; b += dd; c += dd;
        return Fract((a + b) * c);
    }
    static float NoiseV(float x, float y)
    {
        float ix = Mathf.Floor(x), iy = Mathf.Floor(y), fx = x - ix, fy = y - iy;
        float ux = fx * fx * (3f - 2f * fx), uy = fy * fy * (3f - 2f * fy);
        float a = HashV(ix, iy), b = HashV(ix + 1f, iy), c = HashV(ix, iy + 1f), e = HashV(ix + 1f, iy + 1f);
        return Mathf.Lerp(Mathf.Lerp(a, b, ux), Mathf.Lerp(c, e, ux), uy);
    }

    static float SwashShape(float phase)
    {
        float u = Fract(phase * 0.15915494f);
        return u < 0.3f ? Smooth(0f, 0.3f, u) : 1f - Smooth(0.3f, 1f, u);
    }

    /// The surface at the still point (wx, wz) (world) at time t.
    public Surface Evaluate(float wx, float wz, float t)
    {
        var o = new Surface();
        var s = Sample(wx, wz);
        bool mask = s.w > 0.05f;
        o.water = mask;
        o.stillY = d.origin.y + s.x;
        float op = mask ? Mathf.Clamp01((s.w - 0.1f) / 0.9f) : 0f;
        float h = Mathf.Max(s.y, 0f);
        float dx = 0f, dy = 0f, dz = 0f, sx = 0f, sz = 0f, jxx = 0f, jzz = 0f;
        if (mask)
            for (int i = 0; i < MaxWaves; i++)
            {
                var a = waveA[i]; var b = waveB[i];
                float lambda = 2f * Mathf.PI / a.z;
                float amp = a.w * Mathf.Clamp01(h / (0.25f * lambda));
                amp *= b.w > 0.5f ? op : Mathf.Lerp(0.2f, 1f, op);
                float th = a.z * (a.x * wx + a.y * wz) - b.x * t + b.z;
                float sn = Mathf.Sin(th), cs = Mathf.Cos(th);
                dx += b.y * amp * a.x * cs; dz += b.y * amp * a.y * cs;
                dy += amp * sn;
                float wa = a.z * amp;
                sx += a.x * wa * cs; sz += a.y * wa * cs;
                float qw = b.y * wa * sn;
                jxx += qw * a.x * a.x; jzz += qw * a.y * a.y;
            }
        float ny = 1f - (jxx + jzz);

        // Shore swell.
        float e = tm;
        float gx = (Sample(wx + e, wz).z - Sample(wx - e, wz).z) / (2f * e);
        float gz = (Sample(wx, wz + e).z - Sample(wx, wz - e).z) / (2f * e);
        float gl = Mathf.Sqrt(gx * gx + gz * gz);
        float dsx = gl > 1e-5f ? -gx / gl : 0f, dsz = gl > 1e-5f ? -gz / gl : 0f;
        float wS = (1f - Smooth(6f, 20f, h)) * op;
        float grow = shore.y * Mathf.Pow(15f / Mathf.Max(h, 0.3f), 0.25f);
        float cap = 0.38f * h;
        float As = Mathf.Min(grow, cap) * wS;
        float ks = shore.x * gl;
        float breaker = wS * Smooth(0.7f, 1f, grow / Mathf.Max(cap, 1e-3f));
        float th2 = shore.x * (t + s.z) + NoiseV(wx * 0.013f, wz * 0.013f) * 6.2831853f;
        float p = 1f + 2f * breaker;
        float sn2 = Mathf.Sin(th2), cs2 = Mathf.Cos(th2);
        float u = Mathf.Max(0.5f + 0.5f * sn2, 1e-4f);
        float up = Mathf.Pow(u, p);
        float f = 2f * up - 1f;
        float df = p * up / u * cs2;
        float Qs = Mathf.Lerp(0.4f, 0.9f, breaker);
        dx += Qs * As * dsx * cs2; dz += Qs * As * dsz * cs2;
        dy += As * f;
        sx -= As * df * ks * dsx; sz -= As * df * ks * dsz;
        float sw = (1f - Smooth(0.3f, 1.5f, s.y)) * (mask ? 1f : 0f) * Mathf.Lerp(0.15f, 1f, op);
        dy += shore.z * SwashShape(th2) * sw;

        o.disp = new Vector3(dx, dy, dz);
        o.normal = new Vector3(-sx, Mathf.Max(ny, 0.05f), -sz).normalized;
        return o;
    }

    /// World y of the moving water surface above world (x, z) at time t (NaN where there is no water).
    /// The Gerstner sum moves water sideways too, so the still point under (x, z) is found by iteration.
    public static float HeightAt(float x, float z, float t)
    {
        var o = Instance;
        if (o == null) return float.NaN;
        var s = o.Settle(x, z, t);
        return s.water ? s.stillY + s.disp.y : float.NaN;
    }

    public static float HeightAt(float x, float z) => HeightAt(x, z, Clock);

    /// The surface normal above world (x, z) at time t (up where there is no water).
    public static Vector3 NormalAt(float x, float z, float t)
    {
        var o = Instance;
        if (o == null) return Vector3.up;
        var s = o.Settle(x, z, t);
        return s.water ? s.normal : Vector3.up;
    }

    public static Vector3 NormalAt(float x, float z) => NormalAt(x, z, Clock);

    /// Where a floating thing whose rest point is world (x, z) is now: the still point moved along its
    /// wave orbit (exactly on the surface), and the surface normal there. False where there is no water.
    public static bool Displacement(float x, float z, float t, out Vector3 position, out Vector3 normal)
    {
        position = new Vector3(x, 0f, z); normal = Vector3.up;
        var o = Instance;
        if (o == null) return false;
        var s = o.Evaluate(x, z, t);
        if (!s.water) return false;
        position = new Vector3(x + s.disp.x, s.stillY + s.disp.y, z + s.disp.z);
        normal = s.normal;
        return true;
    }

    Surface Settle(float x, float z, float t)
    {
        float qx = x, qz = z;
        var s = Evaluate(qx, qz, t);
        for (int it = 0; it < 3; it++)
        {
            qx = x - s.disp.x; qz = z - s.disp.z;
            s = Evaluate(qx, qz, t);
        }
        return s;
    }

    /// Field-frame water surface (metres above sea level) at local (lx, lz), with the waves when the
    /// ocean is up (BattlefieldUnderwater's above/below test); the builder's still surface otherwise.
    public static float WaterYLocal(BattlefieldData d, float lx, float lz)
    {
        float wy = d.WaterYAt(lx, lz);
        var o = Instance;
        if (o == null || o.d != d || float.IsNaN(wy) || !d.InField(lx, lz)) return wy;
        float h = HeightAt(d.origin.x + lx, d.origin.z + lz);
        return float.IsNaN(h) ? wy : h - d.origin.y;
    }

    // ============================================================================================
    // FLOATERS: a few buoys, crates, barrels and logs near the coast
    // ============================================================================================

    struct Floater
    {
        public Transform tr;
        public float x, z, draft, yaw;
        public Vector3 up;
    }
    readonly List<Floater> floaters = new List<Floater>();

    void MakeFloaters(Transform parent)
    {
        if (!d.hasSea) return;
        var lit = Shader.Find("Universal Render Pipeline/Lit");
        if (lit == null) return;
        Material M(Color c, float smooth)
        {
            var m = new Material(lit);
            m.SetColor("_BaseColor", c);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smooth);
            ownMats.Add(m);
            return m;
        }
        var red = M(new Color(0.75f, 0.12f, 0.08f), 0.4f);
        var white = M(new Color(0.85f, 0.85f, 0.8f), 0.4f);
        var wood = M(new Color(0.42f, 0.3f, 0.18f), 0.1f);
        var drum = M(new Color(0.2f, 0.33f, 0.45f), 0.35f);

        // Candidates: open sea 1.5-14 m deep, spread out; nearest the field's centre first.
        var picks = new List<Vector2Int>();
        int step = 6;
        float half = (V - 1) * 0.5f;
        var cand = new List<Vector2Int>();
        for (int z = step; z < V - step; z += step)
            for (int x = step; x < V - step; x += step)
            {
                int i = z * V + x;
                if (open[i] < 0.6f || depth[i] < 1.5f || depth[i] > 14f) continue;
                cand.Add(new Vector2Int(x, z));
            }
        cand.Sort((a, b) => ((a.x - half) * (a.x - half) + (a.y - half) * (a.y - half)).CompareTo((b.x - half) * (b.x - half) + (b.y - half) * (b.y - half)));
        float minGap = 24f / tm;
        foreach (var c in cand)
        {
            bool ok = true;
            foreach (var p in picks) if ((p - c).sqrMagnitude < minGap * minGap) { ok = false; break; }
            if (!ok) continue;
            picks.Add(c);
            if (picks.Count >= 9) break;
        }
        for (int k = 0; k < picks.Count; k++)
        {
            var c = picks[k];
            var root = new GameObject("Floater");
            root.transform.SetParent(parent, false);
            float draft;
            switch (k % 4)
            {
                case 0:   // buoy: red can, white band, light on a mast
                    Part(root, PrimitiveType.Cylinder, red, new Vector3(0f, 0.4f, 0f), new Vector3(1.1f, 0.6f, 1.1f), Quaternion.identity);
                    Part(root, PrimitiveType.Cylinder, white, new Vector3(0f, 1.05f, 0f), new Vector3(0.8f, 0.08f, 0.8f), Quaternion.identity);
                    Part(root, PrimitiveType.Cylinder, red, new Vector3(0f, 1.6f, 0f), new Vector3(0.12f, 0.5f, 0.12f), Quaternion.identity);
                    Part(root, PrimitiveType.Sphere, white, new Vector3(0f, 2.15f, 0f), Vector3.one * 0.3f, Quaternion.identity);
                    draft = 0.25f; break;
                case 1:   // crate
                    Part(root, PrimitiveType.Cube, wood, new Vector3(0f, 0.25f, 0f), new Vector3(1.2f, 0.9f, 1.2f), Quaternion.identity);
                    draft = 0.45f; break;
                case 2:   // drifting log
                    Part(root, PrimitiveType.Cylinder, wood, Vector3.zero, new Vector3(0.45f, 2.2f, 0.45f), Quaternion.Euler(0f, 0f, 90f));
                    draft = 0.12f; break;
                default:  // barrel on its side
                    Part(root, PrimitiveType.Cylinder, drum, Vector3.zero, new Vector3(0.7f, 0.5f, 0.7f), Quaternion.Euler(90f, 0f, 0f));
                    draft = 0.15f; break;
            }
            floaters.Add(new Floater
            {
                tr = root.transform, x = d.origin.x + c.x * tm, z = d.origin.z + c.y * tm,
                draft = draft, yaw = Hash01(seed + k * 3.7f) * 360f, up = Vector3.up,
            });
        }
        UpdateFloaters();
    }

    static void Part(GameObject root, PrimitiveType type, Material m, Vector3 pos, Vector3 scale, Quaternion rot)
    {
        var g = GameObject.CreatePrimitive(type);
        var col = g.GetComponent<Collider>();
        if (col != null) Destroy(col);
        g.transform.SetParent(root.transform, false);
        g.transform.localPosition = pos; g.transform.localScale = scale; g.transform.localRotation = rot;
        var r = g.GetComponent<MeshRenderer>();
        r.sharedMaterial = m;
        r.shadowCastingMode = ShadowCastingMode.On;
    }

    void UpdateFloaters()
    {
        float k = 1f - Mathf.Exp(-Time.deltaTime * 4f);
        for (int i = 0; i < floaters.Count; i++)
        {
            var f = floaters[i];
            if (f.tr == null) continue;
            if (!Displacement(f.x, f.z, Clock, out var pos, out var n)) continue;
            f.up = Vector3.Slerp(f.up, n, k).normalized;
            f.tr.SetPositionAndRotation(pos - Vector3.up * f.draft,
                Quaternion.FromToRotation(Vector3.up, f.up) * Quaternion.Euler(0f, f.yaw + Clock * 3f, 0f));
            floaters[i] = f;
        }
    }
}
