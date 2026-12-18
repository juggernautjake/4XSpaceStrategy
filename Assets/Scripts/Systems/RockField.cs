using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// ROCK FIELD (2026-12-17) — every ring and belt as rocks you can hide behind, with no colliders
//
// Spec §2: "Overall scale must allow space battles to take place inside the rocks/debris of a planet's
// belt." Decision (b): rocks BLOCK line of fire and ships STEER around them.
//
// Every ring (CelestialBody.ring) and every star asteroid belt (bodies sharing a beltId) is a ZONE: an
// annulus in its own local frame (centre, tilt, slow spin). The zone's plane is cut into square CELLS of
// `Cell` world units, and each cell's rocks come from DebrisHash of (zone seed, cell x, cell z) — so a rock
// exists at the same place for the renderer, for gunnery and for the pilots, and nothing is stored:
//
//   COVER rocks  (CoverTries candidates a cell, radius 0.22..0.82) — the only ones that block and repel.
//                Independent of the graphics settings: what can hide you never depends on someone's GPU.
//   DUST rocks   (DustPerCell x GraphicsQuality.beltDensity candidates, radius 0.03..0.18) — drawn only.
//
// A candidate is kept with a probability equal to the zone's material density at its radius (the same
// RingRules.DensityAt that bakes the far texture), so the 3D rocks follow the bands and gaps you see
// from orbit, and every moon's gap is empty.
//
// QUERIES (main thread; the zone frames are refreshed lazily once per frame):
//   Blocks(from, to, out hit)          first cover rock on a line of fire, if any (CombatManager.FireOne)
//   Nearest(pos, within, ...)          the closest cover rock surface near a point (CombatFlight pilots)
// Both walk only the few cells the segment / neighbourhood touches. Measured: PerfProbe sections
// "RockField.Blocks" and "RockField.Nearest", plus per-second counts (QueriesPerSecond).
// ============================================================================================
public sealed class DebrisZone
{
    public CelestialBody planet;     // the ring's host, or null for a star belt
    public StarSystemData sys;
    public int beltId;
    public CelestialBody beltLead;   // a belt member whose orbit angle the belt's rocks turn with
    public uint seed;
    public float inner, outer, halfThick, planetRadius;
    public Color color;

    // Frame (refreshed once a frame by RockField.EnsureFrame).
    public Vector3 center;
    public Quaternion rot = Quaternion.identity, inv = Quaternion.identity;
    public float spin, spinRate;
    public bool live;

    public bool IsRing => planet != null;

    /// Material density 0..1 at world-unit distance `r` from the zone's centre.
    public float Density(float r)
    {
        if (r <= inner || r >= outer) return 0f;
        if (planet != null) return RingRules.DensityAt(planet, r) * RingRules.DockClear(planetRadius, r);
        return RingRules.BeltDensity(seed, (r - inner) / (outer - inner));
    }

    public Vector3 ToLocal(Vector3 world) => inv * (world - center);
    public Vector3 ToWorld(Vector3 local) => center + rot * local;

    /// Is the thing this zone belongs to drawn right now (so its debris should be)?
    public bool Visible()
    {
        var host = planet != null ? planet.visualObject : beltLead?.visualObject;
        if (host == null || !host.activeInHierarchy) return false;
        var r = host.GetComponent<Renderer>();
        return r == null || r.enabled;
    }
}

public static class RockField
{
    public struct Rock
    {
        public Vector3 p;    // local
        public float r;
        public uint h;       // per-rock hash (shape variant, rotation)
    }

    public const float Cell = 3f;
    public const float CoverPerCell = 1.2f;       // expected cover rocks per cell at density 1
    public const int CoverTries = 3;
    public const float CoverMinR = 0.22f, CoverMaxR = 0.82f;
    public const float DustPerCell = 9f;          // candidates per cell at beltDensity 1
    public const int DustMaxTries = 30;
    /// A round must pass this deep inside a rock's radius to be stopped: grazing shots go by.
    public const float BlockFraction = 0.85f;
    /// Hits this close to the muzzle are ignored (a hull hugging a rock still fires past it).
    const float MuzzleIgnore = 0.4f;

    static readonly List<DebrisZone> zones = new List<DebrisZone>();
    public static IReadOnlyList<DebrisZone> Zones { get { Refresh(); return zones; } }

    static Galaxy builtFor;
    static bool dirty = true;
    static int frameStamp = -1, lateStamp = -1;

    static readonly PerfSection PerfBlocks = PerfProbe.Section("RockField.Blocks");
    static readonly PerfSection PerfNearest = PerfProbe.Section("RockField.Nearest");
    static readonly PerfSection PerfFrame = PerfProbe.Section("RockField.Frame");

    // Per-second counters (for the perf overlay / logs / the doc).
    static int blocksCalls, blocksHits, nearestCalls, statCells;
    static float statT;
    public static int BlocksPerSecond { get; private set; }
    public static int BlockedPerSecond { get; private set; }
    public static int NearestPerSecond { get; private set; }
    public static int CellsPerSecond { get; private set; }

    /// Rings or belts changed (a galaxy built or loaded, a body moved by Dev tools): rebuild on next use.
    public static void MarkDirty() => dirty = true;

    // ============================================================================================
    // ZONES
    // ============================================================================================

    static void Refresh()
    {
        var g = SystemContext.Galaxy;
        if (!dirty && g == builtFor) return;
        dirty = false;
        // A different galaxy: the previous one's asteroid body meshes can go (AsteroidMesh also checks
        // this itself when asked for a mesh, so the order of the two does not matter).
        if (g != null && g != builtFor) AsteroidMesh.GalaxyChanged(g);
        builtFor = g;
        zones.Clear();
        if (g?.systems == null) return;
        var seen = new List<int>();
        foreach (var sys in g.systems)
        {
            if (sys?.bodies == null) continue;
            seen.Clear();
            foreach (var b in sys.bodies)
            {
                if (b == null) continue;
                if (b.ring != null && RingRules.CanHaveRing(b)) zones.Add(MakeRing(sys, b));
                else if (b.beltId != 0 && !seen.Contains(b.beltId))
                {
                    seen.Add(b.beltId);
                    var z = MakeBelt(sys, b);
                    if (z != null) zones.Add(z);
                }
            }
        }
        frameStamp = -1; lateStamp = -1;

        // A line whenever the count changes (a new or loaded galaxy, a ring dropped by a refit), so a
        // play-test can find the rings (TEST-PLAN §20).
        if (zones.Count != loggedCount)
        {
            loggedCount = zones.Count;
            int rings = 0; string last = null;
            foreach (var z in zones) if (z.planet != null) { rings++; last = $"{z.planet.name} ({z.sys?.name})"; }
            if (zones.Count > 0)
                Debug.Log($"[Rings] {rings} ringed planet(s), {zones.Count - rings} belt field(s) in the galaxy. Latest ring: {last ?? "none"}.");
        }
    }
    static int loggedCount;

    static DebrisZone MakeRing(StarSystemData sys, CelestialBody b)
    {
        var z = new DebrisZone { planet = b, sys = sys, seed = (uint)b.ring.seed, color = b.ring.color };
        SizeRing(z);
        // A slow rigid turn at the speed a moon would have mid-ring (half of it: a ring reads as still,
        // and a rigid ring cannot shear). Cosmetic: nothing in the game reads ring angles.
        float mid = (z.inner + z.outer) * 0.5f;
        z.spinRate = 0.5f * OrbitalMechanics.MoonAngularSpeed(b, Mathf.Max(0.5f, mid)) * (b.rotationDirection < 0 ? -1f : 1f);
        z.spin = (z.seed % 360u);
        return z;
    }

    static void SizeRing(DebrisZone z)
    {
        var b = z.planet;
        z.planetRadius = RingRules.PlanetRadius(b);
        z.inner = RingRules.InnerWorld(b);
        z.outer = RingRules.OuterWorld(b);
        z.halfThick = RingRules.HalfThickness(z.outer - z.inner);
    }

    static DebrisZone MakeBelt(StarSystemData sys, CelestialBody lead)
    {
        float half = RingRules.BeltHalfWidth(sys.bodies, lead.beltId, sys.combinedStar);
        if (half <= 0f) return null;
        float r = lead.orbitRadius;
        var z = new DebrisZone
        {
            sys = sys, beltId = lead.beltId, beltLead = lead, seed = RingRules.BeltSeed(sys, lead.beltId),
            inner = Mathf.Max(0.5f, r - half), outer = r + half,
            color = new Color(0.55f, 0.51f, 0.47f, 1f),
        };
        z.halfThick = Mathf.Clamp(0.08f * (z.outer - z.inner), 0.8f, 2.5f);
        z.spinRate = lead.orbitSpeed * (lead.orbitDirection < 0 ? -1f : 1f);
        return z;
    }

    /// The zone for a ringed planet, or null.
    public static DebrisZone ZoneFor(CelestialBody planet)
    {
        Refresh();
        for (int i = 0; i < zones.Count; i++) if (zones[i].planet == planet) return zones[i];
        return null;
    }

    /// The zone for a star belt, or null.
    public static DebrisZone ZoneForBelt(StarSystemData sys, int beltId)
    {
        Refresh();
        for (int i = 0; i < zones.Count; i++) if (zones[i].sys == sys && zones[i].beltId == beltId && zones[i].planet == null) return zones[i];
        return null;
    }

    /// Bring every zone's frame (centre, tilt, spin) up to this frame. Cheap; the spin advances once a
    /// frame. `late` (the renderers, in LateUpdate) re-reads the centres once more after the planets have
    /// moved this frame, so rocks and sheet sit exactly on the drawn planet; gameplay queries in Update see
    /// the start-of-frame positions, a fraction of a unit behind, which no one can tell apart.
    public static void EnsureFrame(bool late = false)
    {
        Refresh();
        int f = Time.frameCount;
        if (late)
        {
            if (lateStamp == f) return;
            if (frameStamp == f) { lateStamp = f; Place(0f); return; }
            lateStamp = f;
        }
        else if (frameStamp == f) return;
        frameStamp = f;
        Place(Time.deltaTime);
        Stats();
    }

    static void Place(float dt)
    {
        using var perf = PerfFrame.Measure();

        for (int i = 0; i < zones.Count; i++)
        {
            var z = zones[i];
            if (z.planet != null)
            {
                var b = z.planet;
                if (b.ring == null || b.visualObject == null) { z.live = false; continue; }
                z.live = true;
                z.center = b.visualObject.transform.position;
                if (Mathf.Abs(z.outer - RingRules.OuterWorld(b)) > 1e-3f || Mathf.Abs(z.inner - RingRules.InnerWorld(b)) > 1e-3f) SizeRing(z);
                z.spin = Mathf.Repeat(z.spin + z.spinRate * dt, 360f);
                var ring = b.ring;
                float nr = ring.node * Mathf.Deg2Rad;
                var tiltQ = Quaternion.AngleAxis(ring.tilt, new Vector3(Mathf.Cos(nr), 0f, Mathf.Sin(nr)));
                z.rot = tiltQ * Quaternion.AngleAxis(z.spin, Vector3.up);
            }
            else
            {
                if (z.sys?.pivot == null) { z.live = false; continue; }
                z.live = true;
                z.center = z.sys.pivot.position;
                var lead = z.beltLead;
                if (lead?.visualObject != null)
                {
                    // Turn WITH the belt's own rocks, so the debris holds formation around them.
                    Vector3 d = lead.visualObject.transform.position - z.center;
                    z.spin = -Mathf.Atan2(d.z, d.x) * Mathf.Rad2Deg;
                }
                else z.spin = Mathf.Repeat(z.spin - z.spinRate * dt, 360f);
                z.rot = Quaternion.AngleAxis(z.spin, Vector3.up);
            }
            z.inv = Quaternion.Inverse(z.rot);
        }
    }

    static void Stats()
    {
        statT += Time.unscaledDeltaTime;
        if (statT >= 1f)
        {
            BlocksPerSecond = Mathf.RoundToInt(blocksCalls / statT);
            BlockedPerSecond = Mathf.RoundToInt(blocksHits / statT);
            NearestPerSecond = Mathf.RoundToInt(nearestCalls / statT);
            CellsPerSecond = Mathf.RoundToInt(statCells / statT);
            blocksCalls = blocksHits = nearestCalls = statCells = 0;
            statT = 0f;
        }
    }

    // ============================================================================================
    // ROCKS PER CELL
    // ============================================================================================

    /// Could this cell hold any rock of zone z? (A cheap radial test before any hashing.)
    static bool CellInBand(DebrisZone z, int ix, int iz)
    {
        float cx = (ix + 0.5f) * Cell, cz = (iz + 0.5f) * Cell;
        float rc = Mathf.Sqrt(cx * cx + cz * cz);
        const float halfDiag = Cell * 0.7072f;
        return rc + halfDiag > z.inner && rc - halfDiag < z.outer;
    }

    /// The cover rocks of one cell, written from `start`; returns the new count.
    public static int CoverRocks(DebrisZone z, int ix, int iz, Rock[] buf, int start)
    {
        int n = start;
        if (!CellInBand(z, ix, iz)) return n;
        float accept = CoverPerCell / CoverTries;
        for (int k = 0; k < CoverTries && n < buf.Length; k++)
        {
            uint s = DebrisHash.Cell(z.seed, ix, iz, 0xC0u + (uint)k);
            float x = (ix + DebrisHash.U01(ref s)) * Cell;
            float zz = (iz + DebrisHash.U01(ref s)) * Cell;
            float r = Mathf.Sqrt(x * x + zz * zz);
            float dens = z.Density(r);
            if (dens <= 0f || DebrisHash.U01(ref s) >= dens * accept) continue;
            float y = z.halfThick * (DebrisHash.U01(ref s) + DebrisHash.U01(ref s) + DebrisHash.U01(ref s) - 1.5f) / 1.5f;
            float u = DebrisHash.U01(ref s);
            buf[n++] = new Rock { p = new Vector3(x, y, zz), r = CoverMinR + (CoverMaxR - CoverMinR) * u * u, h = DebrisHash.Mix(s) };
        }
        return n;
    }

    /// The drawn-only dust of one cell (`tries` candidates), written from `start`; returns the new count.
    public static int DustRocks(DebrisZone z, int ix, int iz, int tries, Rock[] buf, int start)
    {
        int n = start;
        if (tries <= 0 || !CellInBand(z, ix, iz)) return n;
        for (int k = 0; k < tries && n < buf.Length; k++)
        {
            uint s = DebrisHash.Cell(z.seed, ix, iz, 0xD00u + (uint)k);
            float x = (ix + DebrisHash.U01(ref s)) * Cell;
            float zz = (iz + DebrisHash.U01(ref s)) * Cell;
            float r = Mathf.Sqrt(x * x + zz * zz);
            float dens = z.Density(r);
            if (dens <= 0f || DebrisHash.U01(ref s) >= dens) continue;
            float y = z.halfThick * (DebrisHash.U01(ref s) + DebrisHash.U01(ref s) - 1f);
            float u = DebrisHash.U01(ref s);
            buf[n++] = new Rock { p = new Vector3(x, y, zz), r = 0.03f + 0.15f * u * u, h = DebrisHash.Mix(s) };
        }
        return n;
    }

    // ============================================================================================
    // QUERIES
    // ============================================================================================

    static readonly Rock[] scratch = new Rock[64];
    static readonly List<long> visited = new List<long>(64);

    static long Key(int ix, int iz) => ((long)ix << 32) ^ (uint)iz;

    /// Does a cover rock stand on the line from `from` to `to`? `hit` is where the line meets it (world).
    /// Only the first rock along the line counts.
    public static bool Blocks(Vector3 from, Vector3 to, out Vector3 hit)
    {
        hit = to;
        if (!Enabled) return false;
        EnsureFrame();
        if (zones.Count == 0) return false;
        using var perf = PerfBlocks.Measure();
        blocksCalls++;

        float bestT = float.MaxValue;
        Vector3 seg = to - from;
        float len = seg.magnitude;
        if (len < 1e-3f) return false;

        for (int zi = 0; zi < zones.Count; zi++)
        {
            var z = zones[zi];
            if (!z.live) continue;
            // Bounding sphere of the zone against the segment.
            float reach = z.outer + z.halfThick + CoverMaxR;
            if (SegPointDistSq(from, to, z.center) > reach * reach) continue;

            Vector3 a = z.ToLocal(from), b = z.ToLocal(to);
            float pad = z.halfThick + CoverMaxR;
            // Clip the segment to the slab |y| <= pad.
            float t0 = 0f, t1 = 1f;
            float dy = b.y - a.y;
            if (Mathf.Abs(dy) < 1e-6f) { if (Mathf.Abs(a.y) > pad) continue; }
            else
            {
                float ta = (-pad - a.y) / dy, tb = (pad - a.y) / dy;
                if (ta > tb) { float tmp = ta; ta = tb; tb = tmp; }
                t0 = Mathf.Max(t0, ta); t1 = Mathf.Min(t1, tb);
                if (t0 >= t1) continue;
            }

            // March the clipped part, collecting every cell within a rock radius of the line.
            Vector3 p0 = a + (b - a) * t0, p1 = a + (b - a) * t1;
            float plen = Vector2.Distance(new Vector2(p0.x, p0.z), new Vector2(p1.x, p1.z));
            int steps = Mathf.Max(1, Mathf.CeilToInt(plen / 1f));
            visited.Clear();
            for (int st = 0; st <= steps; st++)
            {
                Vector3 p = Vector3.Lerp(p0, p1, (float)st / steps);
                int x0 = Mathf.FloorToInt((p.x - CoverMaxR) / Cell), x1 = Mathf.FloorToInt((p.x + CoverMaxR) / Cell);
                int z0 = Mathf.FloorToInt((p.z - CoverMaxR) / Cell), z1 = Mathf.FloorToInt((p.z + CoverMaxR) / Cell);
                for (int ix = x0; ix <= x1; ix++)
                    for (int iz = z0; iz <= z1; iz++)
                    {
                        long k = Key(ix, iz);
                        if (visited.Contains(k)) continue;
                        visited.Add(k);
                        statCells++;
                        int n = CoverRocks(z, ix, iz, scratch, 0);
                        for (int i = 0; i < n; i++)
                        {
                            float rr = scratch[i].r * BlockFraction;
                            if (RaySphere(a, b - a, scratch[i].p, rr, out float t) && t < bestT && t * len > MuzzleIgnore && t <= 1f)
                            {
                                bestT = t;
                            }
                        }
                    }
            }
        }

        if (bestT > 1f) return false;
        blocksHits++;
        hit = from + seg * bestT;
        return true;
    }

    /// The closest cover rock to `pos` whose surface is within `within` world units. `away` is the unit
    /// direction from the rock's centre to `pos`; `surface` the distance from `pos` to its surface (<0
    /// inside it).
    public static bool Nearest(Vector3 pos, float within, out Vector3 away, out float surface)
    {
        away = Vector3.zero; surface = float.MaxValue;
        if (!Enabled) return false;
        EnsureFrame();
        if (zones.Count == 0) return false;
        using var perf = PerfNearest.Measure();
        nearestCalls++;
        bool found = false;
        float span = within + CoverMaxR;

        for (int zi = 0; zi < zones.Count; zi++)
        {
            var z = zones[zi];
            if (!z.live) continue;
            float reach = z.outer + z.halfThick + span;
            if ((pos - z.center).sqrMagnitude > reach * reach) continue;
            Vector3 p = z.ToLocal(pos);
            if (Mathf.Abs(p.y) > z.halfThick + span) continue;
            float pr = Mathf.Sqrt(p.x * p.x + p.z * p.z);
            if (pr + span < z.inner || pr - span > z.outer) continue;

            int x0 = Mathf.FloorToInt((p.x - span) / Cell), x1 = Mathf.FloorToInt((p.x + span) / Cell);
            int z0 = Mathf.FloorToInt((p.z - span) / Cell), z1 = Mathf.FloorToInt((p.z + span) / Cell);
            for (int ix = x0; ix <= x1; ix++)
                for (int iz = z0; iz <= z1; iz++)
                {
                    statCells++;
                    int n = CoverRocks(z, ix, iz, scratch, 0);
                    for (int i = 0; i < n; i++)
                    {
                        Vector3 d = p - scratch[i].p;
                        float dist = d.magnitude;
                        float s = dist - scratch[i].r;
                        if (s < within && s < surface)
                        {
                            surface = s;
                            away = dist > 1e-4f ? z.rot * (d / dist) : z.rot * Vector3.up;
                            found = true;
                        }
                    }
                }
        }
        return found;
    }

    /// Off switch (Dev / A-B testing): no cover, no steering. Drawing is DebrisRenderer.Enabled.
    public static bool Enabled = true;

    static float SegPointDistSq(Vector3 a, Vector3 b, Vector3 p)
    {
        Vector3 ab = b - a;
        float t = Mathf.Clamp01(Vector3.Dot(p - a, ab) / Mathf.Max(1e-6f, ab.sqrMagnitude));
        return (a + ab * t - p).sqrMagnitude;
    }

    /// First t >= 0 where origin + dir * t enters the sphere (dir not normalised: t is in segment units).
    static bool RaySphere(Vector3 o, Vector3 dir, Vector3 c, float r, out float t)
    {
        t = 0f;
        Vector3 m = o - c;
        float a = Vector3.Dot(dir, dir);
        float b = Vector3.Dot(m, dir);
        float cc = Vector3.Dot(m, m) - r * r;
        if (cc > 0f && b > 0f) return false;
        float disc = b * b - a * cc;
        if (disc < 0f) return false;
        t = (-b - Mathf.Sqrt(disc)) / a;
        if (t < 0f) t = 0f;   // starts inside
        return true;
    }
}
