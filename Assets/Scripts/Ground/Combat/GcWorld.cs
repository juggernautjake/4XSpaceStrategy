using System;
using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// GROUND COMBAT WORLD — the simulation of a direct-control battle (2026-12-18, G6 direct control)
//
// Jacob: "Please work on the models for the ground units. Like, work on the weapons and controls and all
// of that. Should feel like helldivers or halo or call of duty or battle field or battlefront."
//
// One component owns the fight on a BattlefieldData: every soldier (Combatant), squad, projectile,
// deployable, static turret, smoke cloud and fire, the capture points (GcObjectives), the call-ins
// (GcCallIns), the effects (GcFx) and the sound hooks (GcAudio). It runs on its OWN clock (unscaled,
// clamped; Step(dt) can also be called by tests: GroundCombatSandbox.SimulateSeconds), so the galaxy's
// pause and speed never touch it.
//
// NO PHYSICS SCENE IS NEEDED. The field has no colliders, so hits are traced against the data:
//   terrain   a march along the ray over BattlefieldData.HeightAt (step shrinks near the ground, then a
//             bisection), structures (tile flag + BattlefieldData.structureTop) and the water surface;
//   soldiers  a capsule per body (stand / crouch / prone / swimming) plus a head sphere (headshots);
//   drivables colliders if a vehicle has them (Physics.Raycast), else the bounds of its renderers;
//   deployables and shield walls  simple spheres and quads.
// Bullets that pass close to a soldier add SUPPRESSION (worse aim, AI goes to ground; the player's view
// darkens). Movement walks on HeightAt with the slope limit of the infantry cost grid (cliffs block,
// small steps can be vaulted), wades and swims in water (aquatic species swim fast), and stops at
// structures.
//
// Performance: everything pooled (projectiles, effects, lines, lights); AI thinks at 5 Hz, staggered;
// traces and explosions use preallocated buffers; no per-frame allocation in the step.
// ============================================================================================
[Flags] public enum GcMask { Terrain = 1, Actors = 2, Drivables = 4, Deployables = 8, Walls = 16, All = 31, World = 1 | 16 }

public struct GcTrace
{
    public bool hit;
    public float dist;
    public Vector3 point, normal;
    public GcSurface surface;
    public Combatant actor;
    public bool head;
    public IDrivable drivable;
    public GcDeployable deployable;
}

public struct GcProjectile
{
    public bool on;
    public WeaponDef def;
    public Vector3 pos, vel;
    public float life, fuse, smokeT;
    public int team, bounces;
    public Combatant owner;
    public object homing;
    public Transform view;
    public LineRenderer line;
    public int beaconKind;       // CallInKind + 1 when this is a call-in beacon
    public Vector3 beaconFrom;
    public bool energy;
}

[DefaultExecutionOrder(10050)]
public class GcWorld : MonoBehaviour
{
    public static GcWorld I { get; private set; }

    public BattlefieldData d;
    public float time;
    public bool paused;
    public float hitStop;
    public Combatant player;
    /// [ICombatSpace 2026-12-18] null = the plain battlefield (unchanged); a station deck or an asteroid surface
    /// otherwise (ICombatSpace.cs: ceilings, doors, low gravity, room-aware paths).
    public ICombatSpace space;

    public readonly List<Combatant> all = new List<Combatant>();
    public readonly List<GcSquad> squads = new List<GcSquad>();
    public readonly List<GcDeployable> deployables = new List<GcDeployable>();
    public readonly List<GcStaticTurret> turrets = new List<GcStaticTurret>();
    public GcFx fx;
    public GcObjectives objectives;
    public GcCallIns callIns;

    public static readonly Color Blue = new Color(0.25f, 0.5f, 1f), Red = new Color(0.95f, 0.28f, 0.2f);
    public Color[] teamColor = { Blue, Red };
    public readonly Vector3[] spawn = new Vector3[2];

    // bars (design §6): strength and supply per side, 0..100
    public readonly float[] strength = { 100f, 100f };
    public readonly float[] supply = { 100f, 100f };
    public const float BreakPoint = 30f;
    public int winner = -1;
    public string result = "";

    // grids
    byte[] block;        // per tile: 0 free, 1 cliff, 2 structure
    float[] cover;
    public float[] Cover => cover;

    // projectiles
    public const int MaxProjectiles = 256;
    public readonly GcProjectile[] proj = new GcProjectile[MaxProjectiles];
    readonly Stack<Transform> projViews = new Stack<Transform>();
    int nextId = 1;

    // zones
    public struct Zone { public Vector3 pos; public float radius, until, nextFx; public int team; public Combatant source; public bool fire; }
    public readonly List<Zone> zones = new List<Zone>(32);

    // kill feed
    public const int FeedSize = 6;
    public readonly string[] feed = new string[FeedSize];
    public readonly float[] feedTime = new float[FeedSize];
    public readonly Color[] feedColor = new Color[FeedSize];
    public int feedHead, feedVersion;

    // player feedback
    public event Action<bool, bool> OnPlayerHitConfirm;          // headshot, kill
    public event Action<Vector3, float> OnPlayerHurt;            // from (world), damage
    public event Action<Vector3, float> OnShake;                 // where, amount 0..1+
    public event Action<GcWeaponState> OnPlayerShot;
    public event Action<string> OnMessage;
    public int shotsFired, hitsLanded, explosions;
    // Accuracy counters (2026-12-18 test-battle work): hitsLanded only ever counted the PLAYER's hits while
    // shotsFired counted everyone's, so "shots 3634 hits 21" read as a broken AI. These count every shooter.
    // shotsBy / hitsBy are SOLDIER marksmanship only: hand-held hitscan rounds fired at soldiers, a hit being
    // an enemy soldier struck. (Second Editor run: beach landing read 70 % because rounds that struck any
    // drivable — an enemy MG nest's sandbags in front of its gunner, a tank hull, even a friendly boat —
    // counted as hits.) Turret rounds, soldiers' rounds at vehicles and ordnance (rockets, grenade-launcher
    // rounds: travel-time projectiles) are counted apart.
    public readonly int[] shotsBy = new int[2], hitsBy = new int[2];
    public readonly int[] turretShots = new int[2], turretHits = new int[2];
    public readonly int[] vsVehicleShots = new int[2], vsVehicleHits = new int[2];
    public readonly int[] ordnanceShots = new int[2];
    public int playerShots, blockedShots;
    /// Sandbox / deathmatch / waves: the strength and supply bars neither drain nor end the battle.
    public bool barsOff;
    /// Seconds a downed soldier bleeds out before dying (can crawl and use the sidearm meanwhile).
    public float downedSeconds = 25f;
    /// Self-test: AI soldiers, AI turret gunners and AI vehicles stand still and hold fire, so a scripted
    /// check is not decided by a stray round from the live battle.
    public bool aiFrozen;
    bool shotHit, shotHitAny, shotBlocked;

    /// The side a drivable fights for (-1: empty turret, unknown).
    public static int DrivableTeam(IDrivable d) => d is VehicleBase v ? v.Team : d is GcStaticTurret t ? t.team : -1;

    // buffers
    readonly Combatant[] nearMiss = new Combatant[16];
    readonly float[] nearMissT = new float[16];
    int nearMissCount;
    readonly Dictionary<IDrivable, Bounds> drivableBounds = new Dictionary<IDrivable, Bounds>();
    readonly List<Renderer> rendBuf = new List<Renderer>(64);

    public Transform Root => transform;

    // =========================================================================================
    // setup
    // =========================================================================================

    public static GcWorld Create(BattlefieldData data, Transform parent)
    {
        var go = new GameObject("GroundCombatWorld");
        if (parent != null) go.transform.SetParent(parent, false);
        var w = go.AddComponent<GcWorld>();
        I = w;
        w.d = data;
        w.BuildGrids();
        w.fx = new GcFx(go.transform);
        w.objectives = new GcObjectives(w);
        w.callIns = new GcCallIns(w);
        CombatEvents.Hit += w.OnVehicleImpact;
        VehicleProjectiles.SoldierProbe = w.ProbeSoldiers;
        return w;
    }

    void OnDestroy()
    {
        if (I == this) I = null;
        CombatEvents.Hit -= OnVehicleImpact;
        if (VehicleProjectiles.SoldierProbe == (VehicleProjectiles.SoldierProbeFn)ProbeSoldiers) VehicleProjectiles.SoldierProbe = null;
        foreach (var c in all) c.DestroyView();
        fx?.Dispose();
        for (int i = 0; i < proj.Length; i++) proj[i].on = false;
    }

    void BuildGrids()
    {
        int n = d.tilesX * d.tilesX;
        block = new byte[n];
        cover = d.CoverGrid();
        for (int tz = 0; tz < d.tilesX; tz++)
            for (int tx = 0; tx < d.tilesX; tx++)
            {
                int i = tz * d.tilesX + tx;
                if (d.Has(i, BattlefieldData.TileFlag.Structure)) { block[i] = 2; continue; }
                bool water = d.Has(i, BattlefieldData.TileFlag.Water);
                if (!water && !d.Has(i, BattlefieldData.TileFlag.Road) && d.TileSlope(tx, tz) > GroundTerrainRules.MaxSlope(GroundTerrainRules.Mobility.Infantry)) block[i] = 1;
            }
    }

    // =========================================================================================
    // field queries
    // =========================================================================================

    public Vector3 Local(Vector3 world) => world - d.origin;
    public int TileOf(Vector3 world)
    {
        float t = BattlefieldScale.TileMetres;
        int tx = Mathf.Clamp((int)((world.x - d.origin.x) / t), 0, d.tilesX - 1), tz = Mathf.Clamp((int)((world.z - d.origin.z) / t), 0, d.tilesX - 1);
        return tz * d.tilesX + tx;
    }
    public float GroundY(Vector3 world) => d.origin.y + d.HeightAt(world.x - d.origin.x, world.z - d.origin.z);
    public float GroundY(float wx, float wz) => d.origin.y + d.HeightAt(wx - d.origin.x, wz - d.origin.z);
    public Vector3 OnGround(Vector3 world) { world.y = GroundY(world); return world; }
    public float WaterY(Vector3 world)
    {
        float w = d.WaterYAt(world.x - d.origin.x, world.z - d.origin.z);
        return float.IsNaN(w) ? float.NaN : w + d.origin.y;
    }
    public float WaterDepth(Vector3 world) => d.WaterDepthAt(world.x - d.origin.x, world.z - d.origin.z);
    public bool InField(Vector3 world, float margin = 0f)
    {
        float x = world.x - d.origin.x, z = world.z - d.origin.z;
        return x >= margin && z >= margin && x <= d.sizeMetres - margin && z <= d.sizeMetres - margin;
    }
    public Vector3 Clamp(Vector3 world, float margin = 3f)
    {
        world.x = Mathf.Clamp(world.x, d.origin.x + margin, d.origin.x + d.sizeMetres - margin);
        world.z = Mathf.Clamp(world.z, d.origin.z + margin, d.origin.z + d.sizeMetres - margin);
        return world;
    }
    public Vector3 Centre => d.World(d.sizeMetres * 0.5f, d.sizeMetres * 0.5f);

    /// Roof of a structure on a tile (world y), or NaN.
    public float StructureTop(int tile)
    {
        if (block[tile] != 2) return float.NaN;
        float top = d.structureTop != null ? d.structureTop[tile] : 0f;
        if (top <= 0f)
        {
            float t = BattlefieldScale.TileMetres;
            int tx = tile % d.tilesX, tz = tile / d.tilesX;
            top = d.HeightAt((tx + 0.5f) * t, (tz + 0.5f) * t) + 6f;
        }
        return top + d.origin.y;
    }

    /// Can a soldier stand at world xz? (cliffs and structures taller than `stepUp` over `feetY` block)
    public bool Walkable(Vector3 world, float feetY, float stepUp)
    {
        if (!InField(world, 1f)) return false;
        if (space != null && !space.Walkable(world, feetY, stepUp)) return false;   // [ICombatSpace 2026-12-18] closed doors
        int tile = TileOf(world);
        byte b = block[tile];
        if (b == 0) return true;
        if (b == 2) return StructureTop(tile) - feetY <= stepUp;
        return false;
    }
    public bool Blocked(Vector3 world) => !InField(world, 1f) || block[TileOf(world)] != 0;

    public GcSurface SurfaceAt(Vector3 world)
    {
        if (!InField(world)) return GcSurface.Dirt;
        int i = TileOf(world);
        if (block[i] == 2) return GcSurface.Concrete;
        if (d.Has(i, BattlefieldData.TileFlag.Road) || d.Has(i, BattlefieldData.TileFlag.Paved)) return GcSurface.Concrete;
        if (d.Has(i, BattlefieldData.TileFlag.Lava)) return GcSurface.Lava;
        switch (d.tileType[i])
        {
            case TerrainType.Desert: case TerrainType.Dunes: case TerrainType.Beach: case TerrainType.SaltFlat: case TerrainType.Island: return GcSurface.Sand;
            case TerrainType.Snow: case TerrainType.Tundra: case TerrainType.Glacier: case TerrainType.Ice: case TerrainType.FrozenSea: return GcSurface.Snow;
            case TerrainType.Forest: case TerrainType.Jungle: case TerrainType.Taiga: case TerrainType.Swamp: return GcSurface.Vegetation;
            case TerrainType.Mountains: case TerrainType.Hills: case TerrainType.Highlands: case TerrainType.Canyon: case TerrainType.Barren: case TerrainType.Badlands:
            case TerrainType.CrystalField: case TerrainType.ObsidianFlat: case TerrainType.LavaRock: case TerrainType.Regolith: case TerrainType.Crater: return GcSurface.Rock;
            case TerrainType.MetallicCrust: return GcSurface.Metal;
            case TerrainType.MagmaField: case TerrainType.MoltenRock: case TerrainType.Volcano: return GcSurface.Lava;
            default: return GcSurface.Dirt;
        }
    }

    public Vector3 GroundNormal(Vector3 world)
    {
        float x = world.x - d.origin.x, z = world.z - d.origin.z, e = 0.75f;
        float hx = d.HeightAt(x + e, z) - d.HeightAt(x - e, z), hz = d.HeightAt(x, z + e) - d.HeightAt(x, z - e);
        return new Vector3(-hx / (2f * e), 1f, -hz / (2f * e)).normalized;
    }

    /// Nearest walkable dry point to `world` (spiral search, metres).
    public Vector3 FindStand(Vector3 world, float maxR = 40f)
    {
        world = Clamp(world, 4f);
        for (float r = 0f; r <= maxR; r += 2f)
        {
            int n = r < 0.5f ? 1 : Mathf.CeilToInt(r * 1.2f);
            for (int i = 0; i < n; i++)
            {
                float a = i * Mathf.PI * 2f / n + r * 0.37f;
                Vector3 p = Clamp(world + new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r), 4f);
                if (block[TileOf(p)] != 0) continue;
                if (WaterDepth(p) > 0.3f) continue;
                return OnGround(p);
            }
        }
        return OnGround(world);
    }

    // =========================================================================================
    // traces
    // =========================================================================================

    /// The terrain, structures and (optionally) the water surface along a ray.
    public bool TraceTerrain(Vector3 from, Vector3 dir, float maxDist, out float dist, out Vector3 normal, out GcSurface surf, bool water = true)
    {
        if (space != null && space.OwnsTraces) return space.Raycast(from, dir, maxDist, out dist, out normal, out surf);   // [ICombatSpace 2026-12-18] walls, ceilings, doors
        dist = maxDist; normal = Vector3.up; surf = GcSurface.None;
        Vector3 o = from - d.origin;
        float size = d.sizeMetres, t = 0f, prevT = 0f, ts = BattlefieldScale.TileMetres;
        bool startUnderWater = false;
        if (water)
        {
            float w0 = d.WaterYAt(o.x, o.z);
            startUnderWater = !float.IsNaN(w0) && o.y < w0;
        }
        for (int i = 0; i < 3000 && t <= maxDist; i++)
        {
            Vector3 p = o + dir * t;
            if (p.x < 0f || p.z < 0f || p.x > size || p.z > size)
            {
                if (t > 0f) return false;
                // Starting outside (an orbital shell, a beacon thrown off the edge): step in.
                prevT = t; t += 2f; continue;
            }
            float g = d.HeightAt(p.x, p.z);
            int tx = Mathf.Min((int)(p.x / ts), d.tilesX - 1), tz = Mathf.Min((int)(p.z / ts), d.tilesX - 1);
            int tile = tz * d.tilesX + tx;
            if (block[tile] == 2)
            {
                float top = StructureTop(tile) - d.origin.y;
                if (p.y < top && p.y > g - 0.5f)
                {
                    dist = t;
                    // Wall normal: which tile face we came through.
                    Vector3 c = new Vector3((tx + 0.5f) * ts, p.y, (tz + 0.5f) * ts);
                    Vector3 dd = p - c;
                    normal = Mathf.Abs(dd.x) > Mathf.Abs(dd.z) ? new Vector3(Mathf.Sign(dd.x), 0f, 0f) : new Vector3(0f, 0f, Mathf.Sign(dd.z));
                    if (p.y > top - 0.4f) normal = Vector3.up;
                    surf = GcSurface.Concrete;
                    return true;
                }
            }
            if (p.y <= g)
            {
                float lo = prevT, hi = t;
                for (int k = 0; k < 7; k++)
                {
                    float m = (lo + hi) * 0.5f;
                    Vector3 q = o + dir * m;
                    if (q.y > d.HeightAt(q.x, q.z)) lo = m; else hi = m;
                }
                dist = hi;
                Vector3 hp = from + dir * hi;
                normal = GroundNormal(hp);
                surf = SurfaceAt(hp);
                return true;
            }
            if (water && !startUnderWater)
            {
                float wy = d.WaterYAt(p.x, p.z);
                if (!float.IsNaN(wy) && p.y <= wy)
                {
                    dist = t; normal = Vector3.up; surf = GcSurface.Water;
                    return true;
                }
            }
            float above = p.y - g;
            float step = Mathf.Clamp(above * 0.6f, 0.3f, above > 25f ? 10f : 1.1f);
            prevT = t;
            t += step;
        }
        return false;
    }

    /// Line of sight between two points (terrain, structures, smoke).
    public bool Sees(Vector3 a, Vector3 b, bool smokeBlocks = true)
    {
        Vector3 dv = b - a;
        float len = dv.magnitude;
        if (len < 0.01f) return true;
        Vector3 dir = dv / len;
        if (TraceTerrain(a, dir, len - 0.3f, out _, out _, out _, false)) return false;
        if (smokeBlocks)
            for (int i = 0; i < zones.Count; i++)
            {
                var z = zones[i];
                if (z.fire) continue;
                if (SegPointDist(a, b, z.pos + Vector3.up * 2f) < z.radius * 0.9f) return false;
            }
        return true;
    }

    static float SegPointDist(Vector3 a, Vector3 b, Vector3 p)
    {
        Vector3 ab = b - a;
        float t = Mathf.Clamp01(Vector3.Dot(p - a, ab) / Mathf.Max(1e-6f, ab.sqrMagnitude));
        return Vector3.Distance(a + ab * t, p);
    }

    /// Closest points between segments p1q1 and p2q2 (Ericson); returns squared distance, s and t in 0..1.
    static float SegSeg(Vector3 p1, Vector3 q1, Vector3 p2, Vector3 q2, out float s, out float t)
    {
        Vector3 d1 = q1 - p1, d2 = q2 - p2, r = p1 - p2;
        float a = Vector3.Dot(d1, d1), e = Vector3.Dot(d2, d2), f = Vector3.Dot(d2, r);
        if (a <= 1e-8f && e <= 1e-8f) { s = t = 0f; return r.sqrMagnitude; }
        if (a <= 1e-8f) { s = 0f; t = Mathf.Clamp01(f / e); }
        else
        {
            float c = Vector3.Dot(d1, r);
            if (e <= 1e-8f) { t = 0f; s = Mathf.Clamp01(-c / a); }
            else
            {
                float b = Vector3.Dot(d1, d2), den = a * e - b * b;
                s = den != 0f ? Mathf.Clamp01((b * f - c * e) / den) : 0f;
                t = (b * s + f) / e;
                if (t < 0f) { t = 0f; s = Mathf.Clamp01(-c / a); }
                else if (t > 1f) { t = 1f; s = Mathf.Clamp01((b - c) / a); }
            }
        }
        Vector3 c1 = p1 + d1 * s, c2 = p2 + d2 * t;
        return (c1 - c2).sqrMagnitude;
    }

    static bool RaySphere(Vector3 o, Vector3 dir, Vector3 c, float r, float max, out float t)
    {
        Vector3 m = o - c;
        float b = Vector3.Dot(m, dir), cc = Vector3.Dot(m, m) - r * r;
        t = 0f;
        if (cc > 0f && b > 0f) return false;
        float disc = b * b - cc;
        if (disc < 0f) return false;
        t = Mathf.Max(0f, -b - Mathf.Sqrt(disc));
        return t <= max;
    }

    Bounds BoundsOf(IDrivable dv)
    {
        if (drivableBounds.TryGetValue(dv, out var b)) return b;
        var root = dv.Root;
        b = new Bounds(Vector3.up, Vector3.one * 2f);
        if (root != null)
        {
            root.GetComponentsInChildren(false, rendBuf);
            bool any = false;
            foreach (var r in rendBuf)
            {
                if (r == null || r is ParticleSystemRenderer || r is LineRenderer) continue;
                var wb = r.bounds;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 c = wb.center + Vector3.Scale(wb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    Vector3 l = root.InverseTransformPoint(c);
                    if (!any) { b = new Bounds(l, Vector3.zero); any = true; } else b.Encapsulate(l);
                }
            }
            b.extents *= 0.9f;   // renderer AABBs are loose
        }
        drivableBounds[dv] = b;
        return b;
    }

    public float DrivableRadius(IDrivable dv) => BoundsOf(dv).extents.magnitude;
    public Vector3 DrivableCentre(IDrivable dv) => dv.Root != null ? dv.Root.TransformPoint(BoundsOf(dv).center) : Vector3.zero;

    /// Everything a round can strike along a ray (mask), nearest first. Records near misses on soldiers of
    /// other sides than `team` into the near-miss buffer (NearMisses).
    public GcTrace Trace(Vector3 from, Vector3 dir, float maxDist, int team, Combatant ignore, GcMask mask = GcMask.All, IDrivable ignoreDrivable = null)
    {
        var tr = new GcTrace { dist = maxDist };
        nearMissCount = 0;
        if ((mask & GcMask.Terrain) != 0 && TraceTerrain(from, dir, maxDist, out float td, out Vector3 tn, out GcSurface ts))
        {
            tr.hit = true; tr.dist = td; tr.normal = tn; tr.surface = ts;
        }
        Vector3 end = from + dir * maxDist;
        if ((mask & GcMask.Actors) != 0)
        {
            for (int i = 0; i < all.Count; i++)
            {
                var c = all[i];
                if (c == ignore || c.life == GcLife.Dead || c.vehicle != null) continue;
                // Cheap reject: far from the ray.
                Vector3 mid = c.pos + Vector3.up;
                float along = Vector3.Dot(mid - from, dir);
                if (along < -2f || along > tr.dist + 2f) continue;
                float perp2 = (mid - (from + dir * along)).sqrMagnitude;
                if (perp2 > 16f) continue;
                c.HitShape(out var a, out var b, out float r, out var head, out float hr);
                if (RaySphere(from, dir, head, hr, tr.dist, out float th) && th < tr.dist)
                {
                    tr.hit = true; tr.dist = th; tr.actor = c; tr.head = true; tr.drivable = null; tr.deployable = null;
                    tr.normal = (from + dir * th - head).normalized; tr.surface = c.shield > 0f ? GcSurface.Shield : GcSurface.Flesh;
                    continue;
                }
                float d2 = SegSeg(from, end, a, b, out float s, out _);
                if (d2 <= r * r)
                {
                    float tt = Mathf.Max(0f, s * maxDist - Mathf.Sqrt(Mathf.Max(0f, r * r - d2)));
                    if (tt < tr.dist)
                    {
                        tr.hit = true; tr.dist = tt; tr.actor = c; tr.head = false; tr.drivable = null; tr.deployable = null;
                        tr.normal = -dir; tr.surface = c.shield > 0f ? GcSurface.Shield : GcSurface.Flesh;
                    }
                }
                else if (c.team != team && d2 < 9f && nearMissCount < nearMiss.Length)
                {
                    nearMiss[nearMissCount] = c; nearMissT[nearMissCount] = s * maxDist; nearMissCount++;
                }
            }
        }
        if ((mask & GcMask.Drivables) != 0)
        {
            if (Physics.Raycast(from, dir, out RaycastHit rh, tr.dist, ~0, QueryTriggerInteraction.Ignore))
            {
                var dv = DrivableRegistry.Owning(rh.collider.transform);
                if (dv != null && dv != ignoreDrivable)
                {
                    tr.hit = true; tr.dist = rh.distance; tr.normal = rh.normal; tr.surface = GcSurface.Metal; tr.drivable = dv; tr.actor = null; tr.deployable = null; tr.head = false;
                }
            }
            for (int i = 0; i < DrivableRegistry.All.Count; i++)
            {
                var dv = DrivableRegistry.All[i];
                if (dv == null || dv == ignoreDrivable || dv.Root == null) continue;
                if (dv is UnityEngine.Object uo && uo == null) continue;
                var root = dv.Root;
                var b = BoundsOf(dv);
                Vector3 lo = root.InverseTransformPoint(from), ld = root.InverseTransformDirection(dir);
                float sc = root.lossyScale.x > 1e-4f ? 1f / root.lossyScale.x : 1f;
                if (RayBox(lo, ld, b, out float tl, out Vector3 nl))
                {
                    float tw = tl / sc;
                    if (tw < tr.dist)
                    {
                        tr.hit = true; tr.dist = tw; tr.normal = root.TransformDirection(nl); tr.surface = GcSurface.Metal; tr.drivable = dv; tr.actor = null; tr.deployable = null;
                        // Weak point: the rear quarter or the top (design: "headshots/weak points").
                        Vector3 lp = lo + ld * tl;
                        tr.head = lp.z < b.min.z + b.size.z * 0.18f || lp.y > b.max.y - b.size.y * 0.12f;
                    }
                }
            }
        }
        if ((mask & (GcMask.Deployables | GcMask.Walls)) != 0)
        {
            for (int i = 0; i < deployables.Count; i++)
            {
                var dp = deployables[i];
                if (!dp.alive) continue;
                if (dp is GcShieldWall wall)
                {
                    if ((mask & GcMask.Walls) == 0 || wall.team == team) continue;
                    if (wall.RayHit(from, dir, tr.dist, out float tw) && tw < tr.dist)
                    {
                        tr.hit = true; tr.dist = tw; tr.normal = -dir; tr.surface = GcSurface.Shield; tr.deployable = wall; tr.actor = null; tr.drivable = null; tr.head = false;
                    }
                    continue;
                }
                if ((mask & GcMask.Deployables) == 0 || dp.radius <= 0f) continue;
                if (RaySphere(from, dir, dp.Centre, dp.radius, tr.dist, out float tdp) && tdp < tr.dist)
                {
                    tr.hit = true; tr.dist = tdp; tr.normal = -dir; tr.surface = GcSurface.Metal; tr.deployable = dp; tr.actor = null; tr.drivable = null; tr.head = false;
                }
            }
        }
        tr.point = from + dir * tr.dist;
        return tr;
    }

    static bool RayBox(Vector3 o, Vector3 dir, Bounds b, out float t, out Vector3 n)
    {
        t = 0f; n = Vector3.up;
        float tmin = 0f, tmax = float.MaxValue;
        Vector3 mn = b.min, mx = b.max;
        int axis = -1; float sign = 1f;
        for (int a = 0; a < 3; a++)
        {
            float oa = o[a], da = dir[a];
            if (Mathf.Abs(da) < 1e-7f) { if (oa < mn[a] || oa > mx[a]) return false; continue; }
            float inv = 1f / da, t1 = (mn[a] - oa) * inv, t2 = (mx[a] - oa) * inv;
            float s = -1f;
            if (t1 > t2) { float tmp = t1; t1 = t2; t2 = tmp; s = 1f; }
            if (t1 > tmin) { tmin = t1; axis = a; sign = s; }
            if (t2 < tmax) tmax = t2;
            if (tmin > tmax) return false;
        }
        t = tmin;
        if (axis >= 0) { n = Vector3.zero; n[axis] = sign; }
        return true;
    }

    // =========================================================================================
    // spawning
    // =========================================================================================

    public Combatant Spawn(GcLoadout l, int team, Vector3 pos, bool isPlayer, GcSquad squad, string name)
    {
        var c = new Combatant
        {
            id = nextId++, name = name, team = team, isPlayer = isPlayer, loadout = GcClasses.Validate(l.Copy()),
            squad = squad,
        };
        c.cls = GcClasses.Get(c.loadout.cls);
        c.trait = GcClasses.Species(c.loadout.species);
        c.pos = FindStand(pos, 30f);
        Vector3 toCentre = Centre - c.pos;
        c.yaw = Mathf.Atan2(toCentre.x, toCentre.z) * Mathf.Rad2Deg;
        c.aimDir = c.Forward;
        c.ApplyKit();
        c.Equip();
        if (squad != null) squad.members.Add(c);
        if (!isPlayer) c.brain = new GcBrain(this, c);
        c.BuildView(transform, teamColor[team]);
        all.Add(c);
        if (isPlayer) player = c;
        return c;
    }

    /// Put a dead soldier back on its feet at `at` with a (new) loadout.
    public void Respawn(Combatant c, Vector3 at, GcLoadout l = null)
    {
        if (l != null) c.loadout = GcClasses.Validate(l.Copy());
        c.cls = GcClasses.Get(c.loadout.cls);
        c.trait = GcClasses.Species(c.loadout.species);
        c.life = GcLife.Alive;
        c.pos = FindStand(at, 25f);
        c.vel = Vector3.zero;
        c.stance = GcStance.Stand; c.wantStance = GcStance.Stand;
        c.swimming = false; c.suppression = 0f; c.empT = 0f; c.deathT = 0f; c.deathFlung = false; c.deathAxis = Vector3.zero;
        c.downT = 0f; c.reviveProgress = 0f; c.vehicle = null; c.healLeft = 0f; c.stimT = 0f;
        c.ApplyKit();
        c.Equip();
        c.BuildView(transform, teamColor[c.team]);
        if (c.isPlayer) c.SetHidden(false);
        c.brain?.Reset();
    }

    // =========================================================================================
    // the step
    // =========================================================================================

    void Update()
    {
        if (paused) return;
        float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
        if (hitStop > 0f) { hitStop -= dt; dt *= 0.06f; }
        Step(dt);
    }

    public void Step(float dt)
    {
        if (dt <= 0f) return;
        time += dt;
        fx.BeginFrame();
        DrivableRegistry.Prune();

        // Brains think (staggered, 5 Hz) and steer every step.
        for (int i = 0; i < all.Count; i++)
        {
            var c = all[i];
            if (c.brain != null && c.life != GcLife.Dead)
            {
                if (aiFrozen) { c.trigger = false; c.wishMove = Vector3.zero; c.wantSprint = false; }
                else c.brain.Step(dt);
            }
        }
        for (int i = 0; i < all.Count; i++)
        {
            var c = all[i];
            if (c.life == GcLife.Dead) continue;
            if (c.vehicle != null) { FollowVehicle(c); continue; }
            Move(c, dt);
            TickSoldier(c, dt);
        }
        StepProjectiles(dt);
        for (int i = deployables.Count - 1; i >= 0; i--)
        {
            var dp = deployables[i];
            if (dp.alive) dp.Tick(this, dt);
            if (!dp.alive && dp.removeAt <= time) { dp.Dispose(); deployables.RemoveAt(i); }
        }
        for (int i = 0; i < turrets.Count; i++) if (turrets[i] != null) turrets[i].Tick(this, dt);
        StepZones(dt);
        objectives.Tick(dt);
        callIns.Tick(dt);
        for (int i = 0; i < squads.Count; i++) squads[i].Tick(dt);
        for (int i = 0; i < all.Count; i++)
        {
            var c = all[i];
            float wy = c.swimming ? WaterY(c.pos) : float.NaN;
            c.UpdateView(dt, time, time - c.lastFire < 1.1f || c.ads, wy);
        }
        fx.Step(dt);
    }

    void FollowVehicle(Combatant c)
    {
        var v = c.vehicle;
        if (v == null || v.Root == null || (v is UnityEngine.Object o && o == null)) { c.vehicle = null; return; }
        c.pos = v.Root.position;
        c.vel = Vector3.zero;
    }

    // =========================================================================================
    // movement
    // =========================================================================================

    public const float WalkSpeed = 4.4f, SprintSpeed = 7.0f, CrouchSpeed = 2.4f, ProneSpeed = 1.1f, SwimSpeed = 2.0f, Gravity = 20f;

    public float MoveSpeed(Combatant c)
    {
        if (c.life == GcLife.Downed) return 0.6f;
        float s;
        if (c.swimming) s = SwimSpeed * c.trait.swimMult;
        else if (c.stance == GcStance.Prone) s = ProneSpeed;
        else if (c.stance == GcStance.Crouch) s = CrouchSpeed;
        else if (c.sprinting) s = SprintSpeed * (c.stimT > 0f ? 1.2f : 1f);
        else s = WalkSpeed;
        if (c.ads && !c.swimming) s *= 0.62f;
        s *= c.KitSpeed * c.cls.speedMult * c.trait.speedMult;
        if (!c.swimming && c.Weapon != null) s *= c.Weapon.def.moveMult;
        if (c.wading) s *= 0.6f;
        if (c.empT > 0f && c.maxShield > 0f) s *= 0.7f;   // powered suits stagger under EMP
        return s;
    }

    void Move(Combatant c, float dt)
    {
        // Stance: sprint stands you up; downed lies flat.
        bool wantSprint = c.wantSprint && c.life == GcLife.Alive && !c.ads && c.wishMove.sqrMagnitude > 0.1f && c.empT <= 0f;
        if (c.life == GcLife.Downed) { c.stance = GcStance.Prone; c.sprinting = false; }
        else
        {
            if (wantSprint && c.wantStance != GcStance.Stand && c.stance == GcStance.Stand && c.grounded)
            {
                // Sprint + crouch = slide; sprint + prone = dive.
                if (c.wantStance == GcStance.Crouch && c.slideT <= 0f) { c.slideT = 0.85f; c.vel = c.wishMove.normalized * 9.2f + Vector3.up * c.vel.y; GcAudio.Slide(c.pos); }
                else if (c.wantStance == GcStance.Prone && c.diveT <= 0f) { c.diveT = 0.7f; c.vel = c.wishMove.normalized * 7.5f + Vector3.up * 4.5f; c.grounded = false; }
            }
            c.stance = c.wantStance;
            if (wantSprint && c.stance != GcStance.Stand && c.slideT <= 0f && c.diveT <= 0f) { c.stance = GcStance.Stand; c.wantStance = GcStance.Stand; }
            c.sprinting = wantSprint && c.stance == GcStance.Stand;
        }

        float speed = MoveSpeed(c);
        Vector3 want = c.wishMove;
        want.y = 0f;
        if (want.sqrMagnitude > 1f) want.Normalize();
        want *= speed;

        Vector3 v = c.vel;
        if (c.slideT > 0f)
        {
            c.slideT -= dt;
            c.stance = GcStance.Crouch;
            // A slide keeps its momentum and bleeds it off; steering is weak.
            Vector3 flat = new Vector3(v.x, 0f, v.z);
            flat = Vector3.MoveTowards(flat, flat.normalized * CrouchSpeed, 8f * dt) + want * 0.6f * dt;
            v.x = flat.x; v.z = flat.z;
        }
        else if (c.diveT > 0f)
        {
            c.diveT -= dt;
            if (c.grounded && c.diveT < 0.5f) { c.stance = GcStance.Prone; c.wantStance = GcStance.Prone; }
        }
        else
        {
            float accel = c.grounded || c.swimming ? 42f : 7f;
            Vector3 flat = new Vector3(v.x, 0f, v.z);
            flat = Vector3.MoveTowards(flat, want, accel * dt);
            v.x = flat.x; v.z = flat.z;
        }

        float ground = GroundY(c.pos);
        float depth = WaterDepth(c.pos);
        float wy = depth > 0f ? WaterY(c.pos) : float.NaN;
        bool aquatic = c.trait.swimMult > 1.5f;
        c.swimming = depth > 1.35f;
        c.wading = !c.swimming && depth > 0.45f && !aquatic;

        // Jump (and vault: a jump against a low wall carries you up and over).
        if (c.wantJump && c.life == GcLife.Alive && c.grounded && !c.swimming && c.stance == GcStance.Stand)
        {
            v.y = 5.8f * c.trait.jumpMult * (c.loadout.kit == InfantryKit.Powered ? 0.9f : 1f);
            c.grounded = false;
            Vector3 ahead = c.pos + c.Forward * 1.1f;
            int tile = TileOf(ahead);
            float obstacle = block[tile] == 2 ? StructureTop(tile) : GroundY(ahead);
            float rise = obstacle - c.pos.y;
            if (rise > 0.5f && rise < 2.1f) { v.y = Mathf.Sqrt(2f * Gravity * (space != null ? space.GravityScale(c.pos) : 1f) * (rise + 0.5f)); c.vaultT = 0.4f; }   // [ICombatSpace 2026-12-18] low-g: vault just over, not to the ceiling
        }
        c.wantJump = false;

        if (c.swimming)
        {
            float target = wy - 1.35f;
            v.y = (target - c.pos.y) * 4f;
            c.grounded = false;
        }
        else if (!c.grounded) v.y -= Gravity * (space != null ? space.GravityScale(c.pos) : 1f) * dt;   // [ICombatSpace 2026-12-18] low-g

        Vector3 next = c.pos + v * dt;
        float stepUp = c.vaultT > 0f ? 2.3f : 0.7f;
        c.vaultT -= dt;
        if (!Walkable(next, Mathf.Min(c.pos.y, next.y), stepUp) && !c.swimming)
        {
            // Slide along whichever axis is free.
            Vector3 nx = new Vector3(next.x, next.y, c.pos.z), nz = new Vector3(c.pos.x, next.y, next.z);
            if (Walkable(nx, c.pos.y, stepUp)) { next = nx; v.z = 0f; }
            else if (Walkable(nz, c.pos.y, stepUp)) { next = nz; v.x = 0f; }
            else { next.x = c.pos.x; next.z = c.pos.z; v.x = v.z = 0f; }
        }
        // Standing on a low wall top: that is the floor.
        float floor = GroundY(next);
        int ntile = TileOf(next);
        if (block[ntile] == 2) { float top = StructureTop(ntile); if (top <= c.pos.y + 0.75f) floor = Mathf.Max(floor, top); }
        next = Clamp(next, 1.5f);
        if (space != null) { float ceil = space.CeilingY(next) - 1.9f; if (next.y > ceil) { next.y = Mathf.Max(floor, ceil); if (v.y > 0f) v.y = 0f; } }   // [ICombatSpace 2026-12-18] ceilings / tethers

        if (c.swimming) { /* float */ }
        else if (c.grounded)
        {
            if (next.y - floor > 0.55f && v.y <= 0f) { c.grounded = false; }   // walked off an edge
            else { next.y = floor; v.y = 0f; }
        }
        if (!c.grounded && !c.swimming && next.y <= floor)
        {
            // Landing; fall damage past ~9 m/s.
            if (v.y < -13f && c.life == GcLife.Alive)
            {
                var hit = CombatHit.Make((-v.y - 13f) * 9f, GcDamage.Crush, next, Vector3.down, -1, null, WeaponId.None);
                Damage(c, hit);
            }
            c.landImpact = Mathf.Clamp01(-v.y / 14f);
            next.y = floor; v.y = 0f; c.grounded = true;
            if (c.diveT > 0f) { c.stance = GcStance.Prone; c.wantStance = GcStance.Prone; }
        }
        if (c.swimming) c.grounded = false;
        else if (!c.grounded && c.pos.y - ground < 0.05f && v.y <= 0f) c.grounded = true;

        c.pos = next;
        c.vel = v;

        // Hazards: lava and fire burn.
        if (c.life != GcLife.Dead && c.grounded && InField(c.pos) && d.Has(TileOf(c.pos), BattlefieldData.TileFlag.Lava))
        {
            var hit = CombatHit.Make(45f * dt, GcDamage.Fire, c.pos, Vector3.up, -1, null, WeaponId.None);
            Damage(c, hit);
        }
    }

    // =========================================================================================
    // per-soldier upkeep and weapons
    // =========================================================================================

    void TickSoldier(Combatant c, float dt)
    {
        c.suppression = Mathf.Max(0f, c.suppression - dt * 0.35f);
        c.empT = Mathf.Max(0f, c.empT - dt);
        c.stimT = Mathf.Max(0f, c.stimT - dt);
        c.meleeT = Mathf.Max(0f, c.meleeT - dt);
        c.swapT = Mathf.Max(0f, c.swapT - dt);

        if (c.life == GcLife.Downed)
        {
            c.downT -= dt;
            if (c.downT <= 0f) { Die(c, c.lastAttacker, c.lastWeapon, false, c.lastHurtFrom); return; }
            // Downed: crawl, and fight on with the sidearm (design: "can crawl and use a pistol").
            var side = c.weapons[1];
            if (side != null && c.current == 1 && side.def.mode != GcFireMode.Melee)
            {
                var ds = new GcShot
                {
                    c = c, team = c.team, origin = c.Muzzle, dir = c.aimDir, spread = SpreadOf(c, side) * 1.3f,
                    fxMuzzle = c.Muzzle, player = c.isPlayer,
                };
                TickWeapon(side, c.trigger && c.swapT <= 0f, ds, dt, c.trait.reloadMult);
            }
            else c.trigger = false;
            return;
        }
        // Shield regenerates after 4 s unhurt; medkit and Sylvan regeneration.
        if (c.maxShield > 0f && time - c.lastHurt > 4f && c.empT <= 0f) c.shield = Mathf.Min(c.maxShield, c.shield + 25f * dt);
        if (c.healLeft > 0f)
        {
            float h = Mathf.Min(c.healLeft, 18f * dt);
            c.healLeft -= h; c.hp = Mathf.Min(c.maxHp, c.hp + h);
        }
        if (c.trait.regen > 0f && time - c.lastHurt > 6f) c.hp = Mathf.Min(c.maxHp, c.hp + c.trait.regen * dt);

        // Weapons. The held weapon can fire; the other one only cools.
        for (int i = 0; i < c.weapons.Length; i++)
        {
            var w = c.weapons[i];
            if (w == null) continue;
            if (i != c.current)
            {
                if (w.def.UsesHeat) { if (w.overheatT > 0f) { w.overheatT -= dt; if (w.overheatT <= 0f) w.heat = 0.5f; } else w.heat = Mathf.Max(0f, w.heat - w.def.coolRate * dt); }
                w.reloading = false;
                continue;
            }
            bool canShoot = c.swapT <= 0f && !c.sprinting && c.slideT <= 0f && (!c.swimming || c.trait.swimMult > 1.5f) && c.vehicle == null;
            var s = new GcShot
            {
                c = c, team = c.team, origin = c.Muzzle, dir = c.aimDir, spread = SpreadOf(c, w),
                fxMuzzle = c.isPlayer && GcPlayer.I != null ? GcPlayer.I.FxMuzzle(c.Muzzle) : c.Muzzle, player = c.isPlayer,
            };
            TickWeapon(w, c.trigger && canShoot, s, dt, c.cls != null ? c.trait.reloadMult : 1f);
        }
    }

    public float SpreadOf(Combatant c, GcWeaponState w)
    {
        var d0 = w.def;
        float s = c.ads ? d0.adsSpread : d0.hipSpread;
        if (c.stance == GcStance.Crouch) s *= 0.75f;
        else if (c.stance == GcStance.Prone) s *= 0.55f;
        float sp = new Vector2(c.vel.x, c.vel.z).magnitude;
        s *= 1f + Mathf.Clamp01(sp / 7f) * (c.ads ? 0.5f : 1.1f);
        if (!c.grounded && !c.swimming) s *= 2.5f;
        s *= 1f + c.suppression * 0.7f;
        if (d0.att.under == UnderKind.Bipod && d0.attachable && c.stance != GcStance.Stand) s *= 0.55f;
        s += w.bloom * (c.ads ? 0.35f : 1f);
        return s;
    }

    public struct GcShot
    {
        public Combatant c;
        public int team;
        public Vector3 origin, dir, fxMuzzle;
        public float spread;
        public bool player;
        public object lockTarget;
        public IDrivable selfDrivable;
    }

    /// Run one weapon for one step: cooling, bloom recovery, reloads (magazine or shell by shell), the
    /// fire mode (auto, semi, burst, pump, bolt, beam, launcher), and the shots. True if it fired.
    public bool TickWeapon(GcWeaponState w, bool trigger, in GcShot s, float dt, float reloadMult = 1f)
    {
        var d0 = w.def;
        if (d0.UsesHeat)
        {
            if (w.overheatT > 0f) { w.overheatT -= dt; if (w.overheatT <= 0f) w.heat = 0.5f; }
            else if (!(d0.mode == GcFireMode.Beam && trigger)) w.heat = Mathf.Max(0f, w.heat - d0.coolRate * dt);
        }
        w.bloom = Mathf.Max(0f, w.bloom - d0.bloomRecover * dt);
        bool pressed = trigger && !w.triggerPrev;
        w.triggerPrev = trigger;
        w.beamOn = false;

        if (w.reloading)
        {
            w.reloadT += dt;
            if (d0.shellReload)
            {
                if (pressed && w.mag > 0) w.reloading = false;   // fire interrupts a shell-by-shell reload
                else if (w.reloadT >= w.reloadDur)
                {
                    w.mag++; w.reserve--; w.reloadT = 0f; w.reloadDur = d0.reloadTactical * reloadMult;
                    if (s.player) GcAudio.Reload(1);
                    if (w.mag >= d0.mag || w.reserve <= 0) w.reloading = false;
                }
            }
            else if (w.reloadT >= w.reloadDur)
            {
                int take = Mathf.Min(d0.mag - w.mag, w.reserve);
                w.mag += take; w.reserve -= take; w.reloading = false;
                if (s.player) GcAudio.Reload(2);
            }
            if (w.reloading) return false;
        }
        if (time < w.nextShot) return false;
        if (w.Overheated) return false;
        if (!d0.UsesHeat && w.mag <= 0)
        {
            if (pressed || (!s.player && trigger) || w.reserve > 0)
            {
                if (s.player && pressed && w.reserve <= 0) GcAudio.Click();
                if (w.StartReload(reloadMult) && s.player) GcAudio.Reload(0);
            }
            return false;
        }
        bool fire;
        switch (d0.mode)
        {
            case GcFireMode.Auto: case GcFireMode.Beam: fire = trigger; break;
            case GcFireMode.Burst:
                if (pressed && w.burstLeft <= 0) w.burstLeft = d0.burst;
                fire = w.burstLeft > 0;
                break;
            default: fire = pressed; break;
        }
        if (!fire) return false;

        if (d0.mode == GcFireMode.Beam)
        {
            BeamTick(w, s, dt);
            w.heat += d0.heatPerShot * dt;
            if (w.heat >= 1f) { w.heat = 1f; w.overheatT = d0.overheatLock; GcAudio.Overheat(s.origin); }
            return true;
        }

        Shoot(w, s);
        if (d0.mode == GcFireMode.Burst)
        {
            w.burstLeft--;
            w.nextShot = time + (w.burstLeft > 0 ? d0.ShotInterval : d0.burstGap);
        }
        else w.nextShot = time + d0.ShotInterval;
        if (d0.UsesHeat)
        {
            w.heat += d0.heatPerShot;
            if (w.heat >= 1f) { w.heat = 1f; w.overheatT = d0.overheatLock; GcAudio.Overheat(s.origin); }
        }
        else
        {
            w.mag--;
            if (w.mag <= 0 && w.reserve > 0) { w.burstLeft = 0; }
        }
        w.bloom = Mathf.Min(d0.bloomMax, w.bloom + d0.bloomPerShot);
        w.shotIndex++;
        return true;
    }

    static Vector3 Spread(Vector3 dir, float deg)
    {
        if (deg <= 0.001f) return dir;
        // Gaussian-ish: most rounds near the middle.
        float r = (UnityEngine.Random.value + UnityEngine.Random.value) * 0.5f * deg;
        float a = UnityEngine.Random.value * Mathf.PI * 2f;
        Vector3 up = Mathf.Abs(dir.y) < 0.95f ? Vector3.up : Vector3.right;
        Vector3 x = Vector3.Cross(dir, up).normalized, y = Vector3.Cross(x, dir);
        return Quaternion.AngleAxis(r * Mathf.Cos(a), y) * Quaternion.AngleAxis(r * Mathf.Sin(a), x) * dir;
    }

    void Shoot(GcWeaponState w, in GcShot s)
    {
        var d0 = w.def;
        shotsFired++;
        bool teamOk = s.team >= 0 && s.team < 2;
        int kindOfShot = s.selfDrivable != null ? 1 : d0.Projectile ? 2 : (s.c != null && s.c.brain != null && (s.c.brain.targetVehicle != null || s.c.brain.targetDeployable != null)) ? 3 : 0;
        if (teamOk)
        {
            if (kindOfShot == 0) shotsBy[s.team]++;
            else if (kindOfShot == 1) turretShots[s.team]++;
            else if (kindOfShot == 2) ordnanceShots[s.team]++;
            else vsVehicleShots[s.team]++;
        }
        if (s.player) playerShots++;
        if (s.c != null) s.c.lastFire = time;
        float spread = s.spread;
        shotHit = false; shotHitAny = false; shotBlocked = false;
        for (int p = 0; p < d0.pellets; p++)
        {
            Vector3 dir = Spread(s.dir, spread);
            if (d0.Projectile) SpawnProjectile(d0, s.origin, dir * d0.speed, s.team, s.c, s.lockTarget ?? w.lockTarget, s.selfDrivable);
            else Hitscan(d0, s, dir, p == 0 && (w.shotIndex % Mathf.Max(1, d0.tracerEvery) == 0 || (!s.player && w.shotIndex % 2 == 0)));
        }
        if (teamOk)
        {
            if (kindOfShot == 0 && shotHit) hitsBy[s.team]++;
            else if (kindOfShot == 1 && shotHitAny) turretHits[s.team]++;
            else if (kindOfShot == 3 && shotHitAny) vsVehicleHits[s.team]++;
        }
        if (!shotHit && shotBlocked) blockedShots++;
        // Muzzle, brass, sound, light.
        bool energy = d0.damageKind == GcDamage.Energy;
        fx.MuzzleFlash(s.fxMuzzle, s.dir, d0.flash, energy ? d0.tracer : new Color(1f, 0.75f, 0.4f));
        if (!energy && d0.mode != GcFireMode.Launcher && d0.damageKind == GcDamage.Bullet && s.c != null)
        {
            Vector3 right = Vector3.Cross(Vector3.up, s.dir).normalized;
            fx.Shell(s.c.isPlayer && GcPlayer.I != null && GcPlayer.I.FirstPerson ? s.fxMuzzle - s.dir * 0.4f : s.c.EjectPort, right * UnityEngine.Random.Range(1.6f, 2.6f) + Vector3.up * UnityEngine.Random.Range(1f, 2f));
        }
        GcAudio.Shot(d0, s.origin, s.player);
        if (!barsOff && s.team == 0 && supply[0] > 0f) supply[0] = Mathf.Max(0f, supply[0] - 0.0025f * d0.pellets * Mathf.Max(0.5f, d0.damage / 25f) * (d0.splashDamage > 0 ? 6f : 1f));
        if (s.player) OnPlayerShot?.Invoke(w);
        if (d0.shake > 0f) OnShake?.Invoke(s.origin, d0.shake * 0.15f);
    }

    void Hitscan(WeaponDef d0, in GcShot s, Vector3 dir, bool tracer)
    {
        // A prone or crouched shooter's muzzle can sit at (or just under) the ground on a slope: every round
        // then "hit" the dirt at 0 m. Start the trace a hand's width above the ground.
        Vector3 origin = s.origin;
        float gy = InField(origin) ? GroundY(origin) + 0.22f : origin.y;
        if (origin.y < gy) origin.y = gy;
        var tr = Trace(origin, dir, d0.range, s.team, s.c, GcMask.All, s.selfDrivable);
        Vector3 end = tr.point;
        if (tracer) fx.Tracer(s.fxMuzzle, end, d0.tracer, d0.damageKind == GcDamage.Energy ? 0.06f : 0.03f);
        // Near misses: suppression, and the crack overhead.
        for (int i = 0; i < nearMissCount; i++)
        {
            if (nearMissT[i] > tr.dist) continue;
            var c = nearMiss[i];
            c.suppression = Mathf.Min(1f, c.suppression + d0.suppression);
            if (c.isPlayer) GcAudio.Whizz(c.Eye);
            c.brain?.UnderFire(s.c, s.origin);
        }
        bool enemyActor = tr.actor != null && tr.actor.team != s.team;
        if (enemyActor) shotHit = true;
        if (enemyActor || (tr.drivable != null && DrivableTeam(tr.drivable) == 1 - s.team) || (tr.deployable != null && tr.deployable.team == 1 - s.team)) shotHitAny = true;
        if (!enemyActor && tr.hit)
        {
            // Stopped by the ground or a wall: would it have struck an enemy behind it? (cover worked)
            var behind = Trace(origin, dir, Mathf.Min(d0.range, tr.dist + 60f), s.team, s.c, GcMask.Actors);
            if (behind.actor != null && behind.actor.team != s.team && behind.dist > tr.dist) shotBlocked = true;
        }
        if (s.c != null && s.selfDrivable == null) AuditShot(s, origin, tr, enemyActor);   // [shot audit 2026-12-18]
        if (!tr.hit) return;
        float dmg = d0.damage * d0.Falloff(tr.dist);
        var hit = new CombatHit
        {
            damage = dmg, kind = d0.damageKind, armourPen = d0.armourPen, point = tr.point, normal = tr.normal, dir = dir, team = s.team,
            source = s.c, weapon = d0.id, headshot = tr.head, suppression = d0.suppression, force = 2f + dmg * 0.03f, distance = tr.dist,
        };
        if (tr.head && tr.actor != null) hit.damage *= d0.headMult;
        if (tr.head && tr.drivable != null) hit.damage *= 1.5f;
        Apply(tr, hit, d0);
    }

    /// [shot audit 2026-12-18] Where every hand-held round ended: 0 an enemy soldier, 1 stopped by cover with an
    /// enemy behind it, 2 a wall / prop side / door, 3 the floor or a prop top, 4 a ceiling, 5 open air
    /// (missed), 6 something else (a friend, a vehicle, a sentry); 7 counts rounds fired when the shooter's
    /// target was out of sight (inside an ICombatSpace only: it costs a trace). Read by StationAssault.Status.
    public readonly int[] shotAudit = new int[8];
    void AuditShot(in GcShot s, Vector3 origin, in GcTrace tr, bool enemyActor)
    {
        int k;
        if (enemyActor) k = 0;
        else if (tr.actor != null || tr.drivable != null || tr.deployable != null) k = 6;
        else if (!tr.hit) k = 5;
        else if (shotBlocked) k = 1;
        else k = tr.normal.y > 0.7f ? 3 : tr.normal.y < -0.7f ? 4 : 2;
        shotAudit[k]++;
        var tg = s.c.brain != null ? s.c.brain.target : null;
        if (space != null && tg != null && tg.life != GcLife.Dead && !Sees(origin, tg.Chest, false)) shotAudit[7]++;
    }

    /// Route a hit to whatever the trace struck, with its impact effect.
    public void Apply(in GcTrace tr, CombatHit hit, WeaponDef d0)
    {
        if (tr.actor != null)
        {
            if (d0 != null && d0.damageKind == GcDamage.Energy && tr.actor.shield > 0f) hit.damage *= d0.shieldMult;
            Damage(tr.actor, hit);
            fx.Impact(tr.point, tr.normal, tr.surface, 1f);
        }
        else if (tr.drivable != null)
        {
            try { HitDrivable(tr.drivable, hit); } catch (Exception e) { Debug.LogException(e); }
            fx.Impact(tr.point, tr.normal, GcSurface.Metal, 1.2f);
            if (hit.source != null && hit.source.isPlayer) { hitsLanded++; OnPlayerHitConfirm?.Invoke(hit.headshot, false); }
        }
        else if (tr.deployable != null)
        {
            tr.deployable.TakeHit(this, hit);
            fx.Impact(tr.point, tr.normal, tr.surface, 1f);
            if (hit.source != null && hit.source.isPlayer && tr.deployable.team != hit.team) { hitsLanded++; OnPlayerHitConfirm?.Invoke(false, false); }
        }
        else
        {
            fx.Impact(tr.point, tr.normal, tr.surface, d0 != null && d0.pellets > 1 ? 0.6f : 1f);
            if (tr.surface != GcSurface.Water && tr.surface != GcSurface.Shield && (d0 == null || d0.splashRadius <= 0f)) fx.Decal(tr.point + tr.normal * 0.03f, 0.14f, new Color(0.05f, 0.05f, 0.05f, 0.8f), 25f);
            GcAudio.Impact(tr.surface, tr.point);
        }
    }

    void BeamTick(GcWeaponState w, in GcShot s, float dt)
    {
        var d0 = w.def;
        w.beamOn = true;
        var tr = Trace(s.origin, s.dir, d0.range, s.team, s.c, GcMask.All, s.selfDrivable);
        fx.Beam(s.fxMuzzle, tr.point, d0.tracer, 0.05f + UnityEngine.Random.value * 0.02f);
        if (s.c != null) s.c.lastFire = time;
        GcAudio.BeamHum(s.origin, s.player);
        if (!tr.hit) return;
        fx.Sparks(tr.point, tr.normal, 2, d0.tracer);
        float dmg = d0.damage * dt * d0.Falloff(tr.dist);
        var hit = new CombatHit { damage = dmg * (tr.head && tr.actor != null ? d0.headMult : 1f), kind = GcDamage.Energy, armourPen = d0.armourPen, point = tr.point, normal = tr.normal, dir = s.dir, team = s.team, source = s.c, weapon = d0.id, headshot = tr.head, suppression = d0.suppression * dt, distance = tr.dist };
        if (tr.actor != null) { if (tr.actor.shield > 0f) hit.damage *= d0.shieldMult; Damage(tr.actor, hit); }
        else if (tr.drivable != null) { try { HitDrivable(tr.drivable, hit); } catch (Exception e) { Debug.LogException(e); } }
        else if (tr.deployable != null) tr.deployable.TakeHit(this, hit);
        else if (UnityEngine.Random.value < dt * 6f) fx.Decal(tr.point + tr.normal * 0.03f, 0.3f, new Color(0.08f, 0.04f, 0.06f, 0.8f), 20f);
        if (s.player && (tr.actor != null || tr.drivable != null) && UnityEngine.Random.value < dt * 6f) OnPlayerHitConfirm?.Invoke(false, false);
    }

    // =========================================================================================
    // melee, grenades, medkits
    // =========================================================================================

    public bool Melee(Combatant c)
    {
        if (c.meleeT > 0f || c.life != GcLife.Alive) return false;
        var kd = GcWeapons.Get(WeaponId.Knife);
        c.meleeT = kd.ShotInterval;
        c.lastFire = time;
        GcAudio.Shot(kd, c.Eye, c.isPlayer);
        Vector3 from = c.Eye;
        var tr = Trace(from, c.aimDir, kd.range, c.team, c, GcMask.Actors | GcMask.Deployables | GcMask.Drivables);
        if (!tr.hit)
        {
            // A lunge: the nearest enemy in a narrow cone also counts.
            Combatant best = null; float bestD = 2.6f;
            foreach (var o in all)
            {
                if (o.team == c.team || o.life == GcLife.Dead || o.vehicle != null) continue;
                Vector3 to = o.Chest - from;
                float dd = to.magnitude;
                if (dd < bestD && Vector3.Dot(to / dd, c.aimDir) > 0.7f) { best = o; bestD = dd; }
            }
            if (best == null) return true;
            tr.hit = true; tr.actor = best; tr.point = best.Chest; tr.normal = -c.aimDir; tr.surface = GcSurface.Flesh;
        }
        float dmg = kd.damage;
        // From behind: a takedown.
        if (tr.actor != null && Vector3.Dot(tr.actor.Forward, c.aimDir) > 0.5f) dmg = 999f;
        var hit = new CombatHit { damage = dmg, kind = GcDamage.Melee, armourPen = kd.armourPen, point = tr.point, normal = tr.normal, dir = c.aimDir, team = c.team, source = c, weapon = WeaponId.Knife, force = 4f };
        Apply(tr, hit, kd);
        if (c.isPlayer) OnShake?.Invoke(c.Eye, 0.25f);
        return true;
    }

    /// Throw (or for AI, lob at a target) a grenade-type weapon from the soldier's hand.
    public bool Throw(Combatant c, WeaponDef g, Vector3 velocity, float cooked)
    {
        if (c.grenades <= 0 || c.life != GcLife.Alive) return false;
        c.grenades--;
        Vector3 from = c.Eye + c.Forward * 0.4f + Vector3.up * 0.1f;
        int i = SpawnProjectile(g, from, velocity, c.team, c, null, null);
        if (i >= 0) proj[i].fuse = Mathf.Max(0.05f, g.fuse - cooked);
        if (cooked >= g.fuse && g.fuse > 0f && i >= 0) proj[i].fuse = 0.01f;   // cooked too long: it goes off in hand
        GcAudio.Shot(g, from, c.isPlayer);
        return true;
    }

    /// Velocity to lob something from `from` to land at `to` (an arc with the given apex height bias).
    public static Vector3 LobVelocity(Vector3 from, Vector3 to, float speed, float gravity)
    {
        Vector3 dv = to - from;
        Vector3 flat = new Vector3(dv.x, 0f, dv.z);
        float x = flat.magnitude, y = dv.y;
        if (x < 0.1f) return Vector3.up * speed;
        float v2 = speed * speed, g = Mathf.Max(0.1f, gravity);
        float disc = v2 * v2 - g * (g * x * x + 2f * y * v2);
        float ang = disc >= 0f ? Mathf.Atan((v2 - Mathf.Sqrt(disc)) / (g * x)) : 45f * Mathf.Deg2Rad;
        return flat / x * Mathf.Cos(ang) * speed + Vector3.up * Mathf.Sin(ang) * speed;
    }

    public bool UseMedkit(Combatant c)
    {
        if (c.medkits <= 0 || c.life != GcLife.Alive || c.hp >= c.maxHp - 1f) return false;
        c.medkits--;
        c.healLeft = Mathf.Max(c.healLeft, 70f);
        GcAudio.Medkit(c.pos);
        fx.Heal(c.Chest);
        return true;
    }

    // =========================================================================================
    // projectiles
    // =========================================================================================

    public int SpawnProjectile(WeaponDef def, Vector3 pos, Vector3 vel, int team, Combatant owner, object homing, IDrivable ignore, int beaconKind = 0)
    {
        int slot = -1;
        for (int i = 0; i < proj.Length; i++) if (!proj[i].on) { slot = i; break; }
        if (slot < 0) return -1;
        var p = new GcProjectile
        {
            on = true, def = def, pos = pos, vel = vel, team = team, owner = owner, homing = homing, fuse = def.fuse, beaconKind = beaconKind,
            energy = def.damageKind == GcDamage.Energy,
        };
        // Visual: fast rounds are tracer lines, the rest a mesh.
        bool bulletLike = def.speed > 200f || (def.model == GcModel.Plasma) || def.damageKind == GcDamage.Energy;
        if (bulletLike) p.line = fx.TakeLine(def.tracer, def.damageKind == GcDamage.Energy ? 0.12f : 0.035f);
        if (!bulletLike || def.model == GcModel.Plasma)
        {
            Mesh mesh;
            if (beaconKind > 0) mesh = GcModels.BeaconMesh();
            else if (def.IsThrowable) mesh = GcModels.Weapon(GcModel.Grenade, default, false).mesh;
            else if (def.model == GcModel.Plasma || p.energy) mesh = GcModels.ProjectileMesh(GcModel.None, true);
            else if (def.model == GcModel.Thumper || def.id == WeaponId.GrenadeLauncher || def.id == WeaponId.UnderbarrelGl) mesh = GcModels.ProjectileMesh(GcModel.Thumper, false);
            else if (def.model == GcModel.Rocket || def.id == WeaponId.SentryRocket) mesh = GcModels.ProjectileMesh(GcModel.Rocket, false);
            else mesh = GcModels.ProjectileMesh(GcModel.None, false);
            p.view = TakeProjView(mesh, team);
            p.view.position = pos;
            p.view.rotation = Quaternion.LookRotation(vel.sqrMagnitude > 1e-4f ? vel : Vector3.forward);
        }
        proj[slot] = p;
        return slot;
    }

    Transform TakeProjView(Mesh mesh, int team)
    {
        Transform t;
        if (projViews.Count > 0) { t = projViews.Pop(); t.gameObject.SetActive(true); }
        else
        {
            var go = new GameObject("Projectile");
            go.transform.SetParent(transform, false);
            go.AddComponent<MeshFilter>();
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = GroundUnitModels.Material;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            t = go.transform;
        }
        t.GetComponent<MeshFilter>().sharedMesh = mesh;
        GroundUnitModels.SetTint(t.GetComponent<MeshRenderer>(), team >= 0 && team < 2 ? teamColor[team] : Color.white);
        return t;
    }

    void ReleaseProj(ref GcProjectile p)
    {
        if (p.view != null) { p.view.gameObject.SetActive(false); projViews.Push(p.view); p.view = null; }
        if (p.line != null) { fx.ReturnLine(p.line); p.line = null; }
        p.on = false;
    }

    void StepProjectiles(float dt)
    {
        for (int i = 0; i < proj.Length; i++)
        {
            if (!proj[i].on) continue;
            ref var p = ref proj[i];
            var d0 = p.def;
            p.life += dt;
            // Fused rounds (grenades, flak) go off when the fuse runs out.
            if (p.fuse > 0f || d0.IsThrowable || d0.id == WeaponId.TurretFlak || d0.id == WeaponId.SentryFlak)
            {
                if (d0.fuse > 0f || p.fuse > 0f)
                {
                    p.fuse -= dt;
                    if (p.fuse <= 0f && p.beaconKind == 0 && (d0.fuse > 0f)) { Detonate(ref p, p.pos, Vector3.up); continue; }
                }
            }
            // Flak: proximity burst near a drivable.
            if ((d0.id == WeaponId.TurretFlak || d0.id == WeaponId.SentryFlak) && p.life > 0.15f)
            {
                bool near = false;
                for (int k = 0; k < DrivableRegistry.All.Count && !near; k++)
                {
                    var dv = DrivableRegistry.All[k];
                    if (dv?.Root == null) continue;
                    if ((DrivableCentre(dv) - p.pos).sqrMagnitude < 25f) near = true;
                }
                if (near) { Detonate(ref p, p.pos, Vector3.up); continue; }
            }
            // Homing (locked rockets).
            if (p.homing != null && d0.turnRate > 0f && p.life > 0.15f)
            {
                Vector3 tgt = Vector3.zero; bool ok = false;
                if (p.homing is IDrivable hd && hd.Root != null && !(hd is UnityEngine.Object ho && ho == null)) { tgt = DrivableCentre(hd); ok = true; }
                else if (p.homing is Combatant hc && hc.life != GcLife.Dead) { tgt = hc.Chest; ok = true; }
                else if (p.homing is GcDeployable hdp && hdp.alive) { tgt = hdp.Centre; ok = true; }
                if (ok)
                {
                    float spd = p.vel.magnitude;
                    Vector3 want = (tgt - p.pos).normalized;
                    p.vel = Vector3.RotateTowards(p.vel.normalized, want, d0.turnRate * Mathf.Deg2Rad * dt, 0f) * spd;
                }
                else p.homing = null;
            }
            if (!(p.beaconKind > 0 && p.vel == Vector3.zero)) p.vel.y -= d0.gravity * (space != null ? space.GravityScale(p.pos) : 1f) * dt;   // [ICombatSpace 2026-12-18] low-g
            Vector3 from = p.pos;
            Vector3 step = p.vel * dt;
            float len = step.magnitude;
            if (len > 1e-5f)
            {
                Vector3 dir = step / len;
                var mask = p.beaconKind > 0 || d0.IsThrowable ? GcMask.Terrain | GcMask.Walls | GcMask.Drivables : GcMask.All;
                var tr = Trace(from, dir, len, p.team, p.life < 0.12f ? p.owner : null, mask);
                if (tr.hit)
                {
                    if (p.beaconKind > 0)
                    {
                        // Beacons stick where they land.
                        p.pos = tr.point + tr.normal * 0.05f;
                        callIns.BeaconLanded(p.beaconKind - 1, p.pos, p.beaconFrom, p.team, p.owner);
                        ReleaseProj(ref p);
                        continue;
                    }
                    if (d0.IsThrowable && d0.bounce && tr.actor == null && tr.drivable == null)
                    {
                        // Bounce, lose energy, roll.
                        p.pos = tr.point + tr.normal * 0.06f;
                        p.vel = Vector3.Reflect(p.vel, tr.normal) * (p.bounces < 1 ? 0.42f : 0.25f);
                        p.bounces++;
                        if (tr.surface == GcSurface.Water) { fx.Splash(tr.point, 0.5f); p.vel *= 0.2f; }
                        else GcAudio.Bounce(p.pos);
                        UpdateProjView(ref p, from);
                        continue;
                    }
                    if (d0.id == WeaponId.GrenadeLauncher || d0.id == WeaponId.UnderbarrelGl)
                    {
                        // 40 mm rounds arm after 6 m; before that they bounce off.
                        if (Vector3.Distance(p.pos, from) + p.life * d0.speed < 6f && tr.actor == null) { p.vel = Vector3.Reflect(p.vel, tr.normal) * 0.3f; p.pos = tr.point + tr.normal * 0.05f; continue; }
                    }
                    p.pos = tr.point;
                    if (d0.splashRadius > 0f || d0.IsThrowable) Detonate(ref p, tr.point, tr.normal, tr);
                    else
                    {
                        // A slow bullet (sniper, plasma): damage like a hitscan round.
                        float dist = p.life * d0.speed;
                        var hit = new CombatHit { damage = d0.damage * d0.Falloff(dist), kind = d0.damageKind, armourPen = d0.armourPen, point = tr.point, normal = tr.normal, dir = dir, team = p.team, source = p.owner, weapon = d0.id, headshot = tr.head, suppression = d0.suppression, force = 3f + d0.damage * 0.04f, distance = dist };
                        if (tr.head && tr.actor != null) hit.damage *= d0.headMult;
                        Apply(tr, hit, d0);
                        if (p.energy) fx.Sparks(tr.point, tr.normal, 6, d0.tracer);
                        ReleaseProj(ref p);
                    }
                    continue;
                }
                // Near-miss suppression from slow rounds too.
                for (int k = 0; k < nearMissCount; k++) { nearMiss[k].suppression = Mathf.Min(1f, nearMiss[k].suppression + d0.suppression * 0.5f); if (nearMiss[k].isPlayer) GcAudio.Whizz(nearMiss[k].Eye); }
                p.pos += step;
            }
            if (!InField(p.pos, -60f) || p.pos.y < d.origin.y - 400f || p.life > 20f) { ReleaseProj(ref p); continue; }
            UpdateProjView(ref p, from);
            // Rocket and shell trails.
            p.smokeT -= dt;
            if (p.smokeT <= 0f && (d0.model == GcModel.Rocket || d0.id == WeaponId.SentryRocket || d0.id == WeaponId.OrbitalShell || d0.id == WeaponId.ArtilleryShell))
            {
                p.smokeT = 0.025f;
                fx.Trail(p.pos - p.vel.normalized * 0.4f, d0.id == WeaponId.OrbitalShell);
            }
        }
    }

    void UpdateProjView(ref GcProjectile p, Vector3 from)
    {
        if (p.view != null)
        {
            p.view.position = p.pos;
            if (p.vel.sqrMagnitude > 0.01f) p.view.rotation = Quaternion.LookRotation(p.vel);
        }
        if (p.line != null)
        {
            Vector3 tail = p.pos - p.vel.normalized * Mathf.Min(p.def.speed * 0.025f, 6f);
            p.line.SetPosition(0, tail);
            p.line.SetPosition(1, p.pos);
        }
    }

    void Detonate(ref GcProjectile p, Vector3 at, Vector3 normal, GcTrace tr = default)
    {
        var d0 = p.def;
        // A direct hit with a rocket also does its contact damage.
        if (tr.hit && d0.damage > 0f && (tr.actor != null || tr.drivable != null || tr.deployable != null))
        {
            var hit = new CombatHit { damage = d0.damage, kind = GcDamage.Explosive, armourPen = d0.armourPen, point = at, normal = normal, dir = p.vel.normalized, team = p.team, source = p.owner, weapon = d0.id, headshot = tr.head, force = 10f };
            Apply(tr, hit, null);
        }
        Vector3 c = at + normal * 0.3f;
        switch (d0.id)
        {
            case WeaponId.SmokeGrenade:
                zones.Add(new Zone { pos = OnGround(c), radius = d0.splashRadius, until = time + 25f, team = p.team });
                GcAudio.Pop(c);
                break;
            case WeaponId.IncendiaryGrenade:
                zones.Add(new Zone { pos = OnGround(c), radius = d0.splashRadius, until = time + 10f, team = p.team, source = p.owner, fire = true });
                fx.Explosion(c, 2f, GcSurface.Lava);
                GcAudio.Boom(c, 0.4f);
                break;
            case WeaponId.EmpGrenade:
                Emp(c, d0.splashRadius, p.team, p.owner, 6f);
                break;
            default:
                Explode(c, d0.splashRadius > 0f ? d0.splashRadius : 3f, d0.splashDamage, p.team, p.owner, d0.id, d0.armourPen);
                break;
        }
        ReleaseProj(ref p);
    }

    // =========================================================================================
    // explosions, EMP, zones
    // =========================================================================================

    /// A blast: damage with falloff (cover between halves it), shove, suppression, vehicles and
    /// deployables, a crater decal, light, screen shake and the boom.
    public void Explode(Vector3 at, float radius, float damage, int team, Combatant source, WeaponId weapon, float pen = 0.5f)
    {
        explosions++;
        var surf = SurfaceAt(at);
        if (WaterDepth(at) > 0.3f && at.y < WaterY(at) + 0.5f) surf = GcSurface.Water;
        fx.Explosion(at, radius, surf);
        fx.Decal(OnGround(at) + Vector3.up * 0.05f, radius * 0.7f, new Color(0.04f, 0.035f, 0.03f, 0.9f), 60f);
        GcAudio.Boom(at, Mathf.Clamp01(radius / 12f));
        float r2 = radius * radius;
        for (int i = 0; i < all.Count; i++)
        {
            var c = all[i];
            if (c.life == GcLife.Dead || c.vehicle != null) continue;
            Vector3 to = c.Chest - at;
            float dist = to.magnitude;
            if (dist < radius * 2.2f) { c.suppression = Mathf.Min(1f, c.suppression + 0.5f * (1f - dist / (radius * 2.2f))); c.brain?.UnderFire(source, at); }
            if (dist > radius) continue;
            if (c.team == team && c != source) continue;   // no friendly fire (but your own grenade hurts you)
            float k = 1f - Mathf.Pow(dist / radius, 1.4f);
            if (!Sees(at + Vector3.up * 0.4f, c.Chest, false)) k *= 0.3f;
            float dmg = damage * k * (c == source ? 0.6f : 1f);
            if (dmg <= 0.5f) continue;
            var hit = new CombatHit { damage = dmg, kind = GcDamage.Explosive, armourPen = pen, point = c.Chest, normal = to.normalized, dir = to / Mathf.Max(0.1f, dist), team = team, source = source, weapon = weapon, force = 14f * k, suppression = 0.6f };
            Damage(c, hit);
        }
        for (int i = 0; i < DrivableRegistry.All.Count; i++)
        {
            var dv = DrivableRegistry.All[i];
            if (dv == null || dv.Root == null) continue;
            Vector3 cc = DrivableCentre(dv);
            float dist = Mathf.Max(0f, Vector3.Distance(cc, at) - DrivableRadius(dv) * 0.6f);
            if (dist > radius) continue;
            float k = 1f - dist / radius;
            var hit = new CombatHit { damage = damage * k, kind = GcDamage.Explosive, explosive = true, radius = radius, armourPen = pen, point = at, normal = (cc - at).normalized, dir = (cc - at).normalized, team = team, source = source, weapon = weapon, force = 8f * k };
            try { HitDrivable(dv, hit); } catch (Exception e) { Debug.LogException(e); }
            if (source != null && source.isPlayer) OnPlayerHitConfirm?.Invoke(false, false);
        }
        for (int i = 0; i < deployables.Count; i++)
        {
            var dp = deployables[i];
            if (!dp.alive) continue;
            float dist = Vector3.Distance(dp.Centre, at);
            if (dist > radius + dp.radius) continue;
            float k = 1f - Mathf.Clamp01((dist - dp.radius) / radius);
            dp.TakeHit(this, new CombatHit { damage = damage * k, kind = GcDamage.Explosive, armourPen = pen, point = at, dir = (dp.Centre - at).normalized, team = team, source = source, weapon = weapon });
        }
        if (player != null)
        {
            float pd = Vector3.Distance(player.Eye, at);
            float shake = Mathf.Clamp01(1f - pd / (radius * 9f)) * Mathf.Clamp(radius / 5f, 0.4f, 2.2f);
            if (shake > 0.01f) OnShake?.Invoke(at, shake);
            if (pd < radius * 1.6f && radius > 3f) hitStop = Mathf.Max(hitStop, 0.05f);
        }
    }

    public void Emp(Vector3 at, float radius, int team, Combatant source, float seconds)
    {
        fx.EmpPulse(at, radius);
        GcAudio.Emp(at);
        foreach (var c in all)
        {
            if (c.life == GcLife.Dead || c.vehicle != null || c.team == team) continue;
            if (Vector3.Distance(c.Chest, at) > radius) continue;
            c.shield = 0f; c.empT = seconds; c.lastHurt = time;
            Damage(c, new CombatHit { damage = 12f, kind = GcDamage.Emp, point = c.Chest, dir = (c.Chest - at).normalized, team = team, source = source, weapon = WeaponId.EmpGrenade, emp = seconds });
        }
        for (int i = 0; i < DrivableRegistry.All.Count; i++)
        {
            var dv = DrivableRegistry.All[i];
            if (dv?.Root == null || Vector3.Distance(DrivableCentre(dv), at) > radius + DrivableRadius(dv)) continue;
            try { HitDrivable(dv, new CombatHit { damage = 15f, kind = GcDamage.Emp, emp = seconds, point = at, dir = (dv.Root.position - at).normalized, team = team, source = source, weapon = WeaponId.EmpGrenade }); } catch (Exception e) { Debug.LogException(e); }
        }
        foreach (var dp in deployables)
            if (dp.alive && dp.team != team && Vector3.Distance(dp.Centre, at) < radius + dp.radius) dp.empT = seconds;
    }

    void StepZones(float dt)
    {
        for (int i = zones.Count - 1; i >= 0; i--)
        {
            var z = zones[i];
            if (time >= z.until) { zones.RemoveAt(i); continue; }
            if (time >= z.nextFx)
            {
                z.nextFx = time + (z.fire ? 0.12f : 0.35f);
                if (z.fire) fx.Fire(z.pos, z.radius);
                else fx.SmokeCloud(z.pos, z.radius);
                zones[i] = z;
            }
            if (!z.fire) continue;
            for (int k = 0; k < all.Count; k++)
            {
                var c = all[k];
                if (c.life == GcLife.Dead || c.vehicle != null) continue;
                Vector3 dd = c.pos - z.pos; dd.y = 0f;
                if (dd.sqrMagnitude > z.radius * z.radius) continue;
                Damage(c, new CombatHit { damage = 28f * dt, kind = GcDamage.Fire, point = c.Chest, dir = Vector3.up, team = z.team, source = z.source, weapon = WeaponId.IncendiaryGrenade });
            }
        }
    }

    // =========================================================================================
    // damage, downed, death
    // =========================================================================================

    public void Damage(Combatant v, CombatHit hit)
    {
        if (v == null || v.life == GcLife.Dead) return;
        if (hit.kind == GcDamage.Heal || hit.kind == GcDamage.Repair) { v.hp = Mathf.Min(v.maxHp, v.hp + hit.damage); return; }
        if (hit.team == v.team && hit.source != v && hit.team >= 0) return;
        float dmg = hit.damage;
        if (hit.kind == GcDamage.Fire) dmg *= 1f - v.trait.fireResist;
        // Cover: crouched or prone in cover (vegetation, rubble), far shots lose some bite.
        if (hit.kind == GcDamage.Bullet && v.stance != GcStance.Stand && hit.distance > 8f)
        {
            float cv = cover[TileOf(v.pos)];
            dmg *= 1f - cv * 0.35f;
        }
        bool isEnergy = hit.kind == GcDamage.Energy;
        if (v.shield > 0f && hit.kind != GcDamage.Fire)
        {
            float absorbed = Mathf.Min(v.shield, dmg);
            v.shield -= absorbed;
            dmg -= absorbed;
            if (v.shield <= 0f) GcAudio.ShieldBreak(v.Chest);
            fx.ShieldFlash(hit.point);
        }
        if (dmg > 0f && hit.kind != GcDamage.Fire && hit.kind != GcDamage.Crush)
            dmg *= 1f - v.armour * (1f - hit.armourPen);
        v.lastHurt = time;
        v.lastHurtFrom = hit.source != null ? hit.source.Eye : hit.point - hit.dir * 10f;
        if (hit.source != null) { v.lastAttacker = hit.source; }
        v.lastWeapon = hit.weapon;
        v.suppression = Mathf.Min(1f, v.suppression + hit.suppression * 0.5f);
        if (v.isPlayer && hit.damage > 0.5f) OnPlayerHurt?.Invoke(v.lastHurtFrom, dmg);
        if (hit.source != null && hit.source.isPlayer && v != hit.source && hit.kind != GcDamage.Fire) { hitsLanded++; }

        if (v.life == GcLife.Downed)
        {
            v.downHp -= dmg;
            if (v.downHp <= 0f) Die(v, hit.source, hit.weapon, hit.headshot, hit.point - hit.dir, hit);
            return;
        }
        v.hp -= dmg;
        bool confirm = hit.source != null && hit.source.isPlayer && v != hit.source;
        if (v.hp > 0f)
        {
            if (confirm && (hit.kind != GcDamage.Fire || UnityEngine.Random.value < 0.1f)) OnPlayerHitConfirm?.Invoke(hit.headshot, false);
            v.brain?.UnderFire(hit.source, v.lastHurtFrom);
            return;
        }
        // Lethal: overkill, headshots and blasts kill outright; otherwise go down and wait for a medic.
        bool outright = hit.headshot || -v.hp > v.maxHp * 0.6f || (hit.kind == GcDamage.Explosive && -v.hp > v.maxHp * 0.25f) || hit.kind == GcDamage.Melee && hit.damage > 500f;
        // The player always goes down first (revivable) unless a blast takes far more than a whole body's
        // health: the 2026-12-18 Editor test found lethal hits killed outright (and DownPlayer, whose damage
        // the armour softened, never downed at all).
        if (v.isPlayer) outright = hit.kind == GcDamage.Explosive && -v.hp > v.maxHp * 1.2f;
        if (outright || v.vehicle != null) Die(v, hit.source, hit.weapon, hit.headshot, hit.point - hit.dir, hit);
        else Down(v, hit);
        if (confirm) OnPlayerHitConfirm?.Invoke(hit.headshot, true);
    }

    public void Down(Combatant v, in CombatHit hit)
    {
        if (v == null || v.life != GcLife.Alive) return;
        v.life = GcLife.Downed;
        v.hp = 0f;
        v.downT = downedSeconds;
        // Draw the sidearm (a knife is no use lying down).
        if (v.weapons[1] != null && v.weapons[1].def.mode != GcFireMode.Melee && v.current != 1) { v.current = 1; v.swapT = 0.6f; v.RefreshWeaponMesh(); }
        v.downHp = 50f;
        v.reviveProgress = 0f;
        v.trigger = false; v.ads = false; v.sprinting = false;
        v.stance = GcStance.Prone;
        AddFeed($"{Name(hit.source)} downed {v.name}", hit.source != null ? teamColor[hit.source.team] : Color.gray);
        GcAudio.Downed(v.Chest, v.isPlayer);
        if (v.isPlayer) OnMessage?.Invoke($"DOWNED — crawl and use your sidearm; a squadmate can revive you within {downedSeconds:0} s (hold Space to give up)");
    }

    public void Die(Combatant v, Combatant killer, WeaponId w, bool head, Vector3 from, CombatHit hit = default)
    {
        if (v.life == GcLife.Dead) return;
        v.life = GcLife.Dead;
        v.hp = 0f;
        v.trigger = false;
        v.deaths++;
        v.deathT = 0f;
        Vector3 dir = v.pos - from; dir.y = 0f;
        if (dir.sqrMagnitude < 0.01f) dir = -v.Forward;
        dir.Normalize();
        v.deathAxis = Vector3.Cross(Vector3.up, dir).normalized;
        v.deathFlung = hit.kind == GcDamage.Explosive && hit.force > 6f;
        if (v.deathFlung) { v.deathVel = dir * hit.force * 0.8f + Vector3.up * hit.force * 0.7f; v.deathSpin = UnityEngine.Random.Range(-300f, 300f); }
        if (v.vehicle != null) { try { v.vehicle.Exit(v.seat, out _); } catch (Exception e) { Debug.LogException(e); } v.vehicle = null; }
        strength[v.team] = Mathf.Max(0f, strength[v.team] - (v.isPlayer ? 2f : 1.5f));
        if (killer != null && killer != v) killer.kills++;
        string wn = w != WeaponId.None ? GcWeapons.Get(w).name : "the field";
        AddFeed(killer != null && killer != v ? $"{killer.name}  [{wn}{(head ? " · headshot" : "")}]  {v.name}" : $"{v.name} died ({wn})", killer != null ? teamColor[killer.team] : Color.gray);
        GcAudio.Death(v.Chest, v.isPlayer);
        if (killer != null && killer.isPlayer && killer != v)
        {
            if (head || w == WeaponId.Sniper || w == WeaponId.Knife) hitStop = Mathf.Max(hitStop, 0.07f);
            GcAudio.Kill();
        }
        if (v.isPlayer) OnMessage?.Invoke("KILLED — choose a class and redeploy");
        v.squad?.MemberDied(v);
    }

    public bool Revive(Combatant medic, Combatant v)
    {
        if (v == null || v.life != GcLife.Downed) return false;
        v.life = GcLife.Alive;
        v.hp = v.maxHp * (medic != null && medic.cls.cls == SoldierClass.Medic ? 0.6f : 0.35f);
        v.stance = GcStance.Crouch; v.wantStance = GcStance.Crouch;
        v.reviveProgress = 0f;
        if (v.current != 0 && v.weapons[0] != null) { v.current = 0; v.swapT = 0.5f; v.RefreshWeaponMesh(); }
        fx.Heal(v.Chest);
        GcAudio.Medkit(v.pos);
        AddFeed($"{Name(medic)} revived {v.name}", medic != null ? teamColor[medic.team] : Color.white);
        if (v.isPlayer) OnMessage?.Invoke("Revived!");
        return true;
    }

    static string Name(Combatant c) => c != null ? c.name : "?";

    public void AddFeed(string text, Color col)
    {
        feed[feedHead] = text;
        feedTime[feedHead] = time;
        feedColor[feedHead] = col;
        feedHead = (feedHead + 1) % FeedSize;
        feedVersion++;
    }

    public void Message(string s) => OnMessage?.Invoke(s);
    public void Shake(Vector3 at, float amount) => OnShake?.Invoke(at, amount);
    public void HitConfirm(bool head, bool kill) => OnPlayerHitConfirm?.Invoke(head, kill);

    /// Mark enemies of `team` within `radius` of a point as spotted (minimap and HUD markers) for `seconds`.
    public int SpotAround(Vector3 at, float radius, int team, float seconds, bool needSight)
    {
        int n = 0;
        foreach (var c in all)
        {
            if (c.team == team || c.life == GcLife.Dead) continue;
            if ((c.pos - at).sqrMagnitude > radius * radius) continue;
            if (needSight && !Sees(at, c.Chest)) continue;
            c.spottedUntil = Mathf.Max(c.spottedUntil, time + seconds);
            n++;
        }
        return n;
    }

    public int Alive(int team)
    {
        int n = 0;
        foreach (var c in all) if (c.team == team && c.life != GcLife.Dead) n++;
        return n;
    }

    public int ActiveProjectiles
    {
        get { int n = 0; for (int i = 0; i < proj.Length; i++) if (proj[i].on) n++; return n; }
    }

    // =========================================================================================
    // vehicles (merged with the vehicle work, 2026-12-18)
    // =========================================================================================

    /// Every soldier-side hit on a drivable goes through here. The vehicle work's VehicleBase knows plain
    /// damage only, so repair is turned into negative Hurt (capped at full health) and an EMP into a small
    /// energy hit; GcStaticTurret and other IDrivables get the hit as it is (they read kind / emp).
    public static void HitDrivable(IDrivable dv, CombatHit h)
    {
        if (dv == null || (dv is UnityEngine.Object uo && uo == null)) return;
        if (h.kind == GcDamage.Explosive) h.explosive = true;
        if (dv is VehicleBase vb)
        {
            if (vb.Dead || vb.Spec == null) return;
            if (h.kind == GcDamage.Heal) return;
            if (h.kind == GcDamage.Repair)
            {
                float missing = (1f - vb.Health01) * vb.Spec.hp;
                if (missing > 0f) vb.Hurt(-Mathf.Min(h.damage, missing));
                return;
            }
            if (h.kind == GcDamage.Emp) { h.kind = GcDamage.Energy; h.damage = Mathf.Max(h.damage, 25f); }
        }
        dv.TakeDamage(h);
    }

    /// VehicleProjectiles.SoldierProbe: the first soldier (not on `team`) a vehicle round's segment a -> b
    /// passes through. Vehicle rounds only met hull boxes and the ground before, so machine guns aimed at
    /// infantry flew through them and struck the dirt behind.
    bool ProbeSoldiers(Vector3 a, Vector3 b, int team, out Vector3 at)
    {
        at = b;
        if (this == null || d == null) return false;
        Vector3 seg = b - a;
        float len = seg.magnitude;
        if (len < 1e-4f || !InField(a, -20f)) return false;
        var tr = Trace(a, seg / len, len, team, null, GcMask.Actors);
        nearMissCount = 0;
        if (tr.actor == null || (team >= 0 && tr.actor.team == team)) return false;
        at = tr.point;
        return true;
    }

    /// CombatEvents.Hit from the vehicles' shells, bullets, beams and blasts: the soldiers and deployables
    /// take their share here (vehicles took theirs through IDrivable.TakeDamage already).
    void OnVehicleImpact(CombatHit h)
    {
        if (this == null || d == null) return;
        if (!InField(h.point, -50f)) return;
        if (h.kind == GcDamage.Bullet && h.explosive) h.kind = GcDamage.Explosive;
        float r = h.explosive ? Mathf.Max(h.radius, 1f) : 0f;
        for (int i = 0; i < all.Count; i++)
        {
            var c = all[i];
            if (c.life == GcLife.Dead || c.vehicle != null) continue;
            Vector3 to = c.Chest - h.point;
            float dist = to.magnitude;
            if (dist < Mathf.Max(6f, r * 2.2f)) { c.suppression = Mathf.Min(1f, c.suppression + (h.explosive ? 0.4f : 0.15f)); c.brain?.UnderFire(null, h.point); }
            if (h.team >= 0 && c.team == h.team) continue;
            float dmg;
            if (h.explosive)
            {
                if (dist > r) continue;
                float k = 1f - Mathf.Pow(dist / r, 1.4f);
                if (!Sees(h.point + Vector3.up * 0.4f, c.Chest, false)) k *= 0.3f;
                dmg = h.damage * k * 0.5f;    // vehicle splash numbers are tuned for hulls: half on a body
            }
            else
            {
                // On (or within a hand of) the body capsule: SoldierProbe puts the round on its surface.
                c.HitShape(out var ca, out var cb, out float cr, out var chead, out float chr);
                if (SegPointDist(ca, cb, h.point) > cr + 0.2f && Vector3.Distance(chead, h.point) > chr + 0.2f) continue;
                dmg = h.damage;
            }
            if (dmg <= 0.5f) continue;
            var hit = h;
            hit.damage = dmg; hit.point = c.Chest; hit.dir = dist > 0.01f ? to / dist : Vector3.up; hit.force = h.explosive ? 10f : 2f;
            if (hit.kind == GcDamage.Bullet && h.explosive) hit.kind = GcDamage.Explosive;
            Damage(c, hit);
        }
        if (h.explosive)
            for (int i = 0; i < deployables.Count; i++)
            {
                var dp = deployables[i];
                if (!dp.alive || (h.team >= 0 && dp.team == h.team)) continue;
                if (Vector3.Distance(dp.Centre, h.point) > r + dp.radius) continue;
                var hit = h; hit.damage *= 0.6f;
                dp.TakeHit(this, hit);
            }
        if (player != null && h.explosive)
        {
            float pd = Vector3.Distance(player.Eye, h.point);
            float shake = Mathf.Clamp01(1f - pd / (r * 9f)) * Mathf.Clamp(r / 5f, 0.3f, 1.8f);
            if (shake > 0.01f) OnShake?.Invoke(h.point, shake);
        }
    }
}
