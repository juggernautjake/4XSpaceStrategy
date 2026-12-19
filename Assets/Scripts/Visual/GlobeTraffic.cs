using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// STAGE 11: VEHICLES ON THE LANDED GLOBE (2026-12-19, docs/surface-view.md "Vehicles").
///
/// The globe's own traffic, while the surface camera is on a world. The trips are the 2D Planet View's
/// (Systems/SurfaceTrafficRoutes: ore to the refinery, food to the cities, commuters, freight, repair
/// crews, shuttles to orbit), so every vehicle has a real reason; this only draws them in 3D:
///   - CARS (commuters, civic, data runs) and TRUCKS (ore, metal, goods, food, water, fuel, service,
///     construction) drive the lane's path on the ground, keeping right, headlights and tail lights on at
///     night (BuildingLit "lamps"), pausing at each end and driving back.
///   - HOVER-FREIGHT: a freight lane that runs mostly along Interstate cells is a four-car hover train with
///     glowing underside strips.
///   - DRONES fly the air lanes (lifters) a little above the ground, blinking nav lights.
///   - CARGO SHUTTLES on the orbit lanes: drop out of the sky onto a pad of the port's footprint, sit,
///     then lift off and climb out of sight, engines glowing, beacons blinking.
///   - AIRCRAFT circle the cities (capitol, cities, city centres, arcologies, the spaceport), banked.
///   - BOATS potter between water cells near any port or city on a coast.
/// Positions are unit directions on the ball (paths from the atlas are turned into directions once per
/// rebuild, so nothing hops across a cube seam) plus a height: the ground's (GlobeSurface.GroundRise, so
/// they ride the terrain relief) plus a cruise height.
///
/// COST: one Graphics.RenderMeshInstanced per vehicle kind (7 meshes, BuildingKit boxes, BuildingLit
/// material, the buildings' property block values), matrices through RenderOrigin.ToRender, no GameObject
/// per vehicle and no per-frame allocation. Counts follow the "Surface traffic" setting
/// (SurfaceTrafficSettings.MaxVehicles; Off draws nothing). Not drawn while a cell is under 8 px; vehicles
/// over the horizon are skipped. The route table is rebuilt only when SurfaceTrafficRoutes.Signature changes
/// (checked twice a second). Vehicles are drawn a little larger than life (x1.5 close in, growing as the
/// camera climbs, so they still read as specks from high up).
public class GlobeTraffic : MonoBehaviour
{
    static GlobeTraffic instance;

    public static void Ensure()
    {
        if (instance != null) return;
        var go = new GameObject("GlobeTraffic");
        instance = go.AddComponent<GlobeTraffic>();
    }

    enum Kind { Car, Truck, Freight, Drone, Shuttle, Plane, Boat }
    const int KindCount = 7;
    const float CellMetres = 32f;
    const int TrainCars = 4;

    sealed class Veh
    {
        public Kind kind;
        public int start, count;        // into dirs / cum (paths)
        public float s, len, speed, wait, side, alt;
        public int dirSign = 1, seg;
        // Shuttles: pad, phase (0 descend, 1 ground, 2 climb, 3 away), timer.
        public Vector3 pad; public int phase; public float t, phaseLen;
        // Planes: centre, frame, radius (rad), angle.
        public Vector3 c, e, n; public float r, ang;
        // Boats: water cells near the port (into waterDirs), current from/to.
        public int wStart, wCount; public Vector3 from, to;
        public float blinkSeed;
    }

    CelestialBody body;
    TrafficPlan plan;
    long sig;
    float nextSig;
    readonly List<Veh> vehs = new List<Veh>();
    readonly List<Vector3> dirs = new List<Vector3>(2048);
    readonly List<float> cum = new List<float>(2048);
    readonly List<Vector3> waterDirs = new List<Vector3>(256);
    System.Random rng = new System.Random(1);
    float cpr = 40f, unit = 0.0125f;
    int W, H;
    bool[] interstate;

    readonly Mesh[] meshes = new Mesh[KindCount];
    readonly List<Matrix4x4>[] lists = new List<Matrix4x4>[KindCount];
    MaterialPropertyBlock mpb;

    void Awake()
    {
        for (int i = 0; i < KindCount; i++) lists[i] = new List<Matrix4x4>(256);
    }

    void OnDestroy()
    {
        for (int i = 0; i < KindCount; i++) if (meshes[i] != null) Destroy(meshes[i]);
        if (instance == this) instance = null;
    }

    float Rand() => (float)rng.NextDouble();
    float Rand(float a, float b) => a + (b - a) * (float)rng.NextDouble();

    // ---- per frame ----------------------------------------------------------------------------------

    void LateUpdate()
    {
        var b = SurfaceCamera.Active ? SurfaceCamera.Body : null;
        if (b == null || b.surface == null || SurfaceTrafficSettings.MaxVehicles <= 0)
        {
            if (body != null) { body = null; plan = null; vehs.Clear(); }
            return;
        }
        var globe = GlobeSurface.Of(b);
        if (globe == null) return;
        float now = Time.unscaledTime;
        if (b != body || now >= nextSig)
        {
            nextSig = now + 0.5f;
            long s = SurfaceTrafficRoutes.Signature(b) * 31 + SurfaceTrafficSettings.MaxVehicles;
            if (b != body || s != sig)
            {
                body = b; sig = s;
                Rebuild();
            }
        }
        if (vehs.Count == 0) return;

        float ts = Mathf.Max(0f, Time.timeScale);
        float dt = Mathf.Min(0.05f, Time.unscaledDeltaTime) * Mathf.Sqrt(ts);
        if (dt > 0f) for (int i = 0; i < vehs.Count; i++) Step(vehs[i], dt);

        Draw(globe);
    }

    // ---- building the vehicle set -------------------------------------------------------------------

    void Rebuild()
    {
        vehs.Clear(); dirs.Clear(); cum.Clear(); waterDirs.Clear();
        var s = body.surface;
        W = s.width; H = s.height;
        cpr = SphereGrid.CellsPerRadian(W, H);
        unit = 0.5f / cpr;
        rng = new System.Random(body.id * 92821 + 7);
        try { plan = SurfaceTrafficRoutes.Build(body); }
        catch (System.Exception e) { Debug.LogWarning("GlobeTraffic: route plan failed on " + body.name + ": " + e.Message); plan = null; }
        if (plan == null) return;

        // Interstate cells (for the hover-freight).
        interstate = null;
        var list = SurfaceBuildManager.On(body);
        if (list != null)
            foreach (var p in list)
            {
                if (p == null || p.Type != SurfaceBuildingType.Interstate) continue;
                if (interstate == null) interstate = new bool[W * H];
                List<Vector2Int> fp;
                try { fp = SurfaceBuildingDatabase.Footprint(p); } catch { continue; }
                foreach (var c in fp)
                {
                    int x = SphereGrid.WrapX(s, c.x);
                    if (SphereGrid.Valid(s, x, c.y)) interstate[c.y * W + x] = true;
                }
            }

        int max = SurfaceTrafficSettings.MaxVehicles;
        // The lanes: the plan's density, shared by weight (Little's law as in the 2D view).
        int target = Mathf.Min(max, Mathf.CeilToInt(plan.density));
        int shuttles = 0;
        if (plan.totalWeight > 0f)
            for (int li = 0; li < plan.lanes.Count && vehs.Count < max; li++)
            {
                var l = plan.lanes[li];
                float want = target * l.weight / plan.totalWeight;
                int n = Mathf.FloorToInt(want) + (Rand() < want - Mathf.Floor(want) ? 1 : 0);
                for (int k = 0; k < n && vehs.Count < max; k++)
                {
                    if (l.to < 0) { if (shuttles >= 6) break; shuttles++; AddShuttle(l); }
                    else AddLaneVehicle(l);
                }
            }

        // Aircraft over the cities, boats off the ports.
        int planes = 0, boats = 0;
        for (int i = 0; i < plan.nodes.Count && vehs.Count < max; i++)
        {
            var node = plan.nodes[i];
            if (planes < 6 && IsCity(node.type) && Rand() < 0.85f) { AddPlane(node); planes++; }
            if (boats < 8 && IsPort(node.type)) boats += AddBoats(node, Mathf.Min(2, 8 - boats));
        }
    }

    static bool IsCity(SurfaceBuildingType t) => t == SurfaceBuildingType.PlanetCapitol || t == SurfaceBuildingType.City
        || t == SurfaceBuildingType.CityCenter || t == SurfaceBuildingType.Arcology || t == SurfaceBuildingType.Spaceport
        || t == SurfaceBuildingType.PlanetaryAdministration;

    static bool IsPort(SurfaceBuildingType t) => IsCity(t) || t == SurfaceBuildingType.Town || t == SurfaceBuildingType.Settlement
        || t == SurfaceBuildingType.DesalinationPlant || t == SurfaceBuildingType.TidalGenerator || t == SurfaceBuildingType.LogisticsHub
        || t == SurfaceBuildingType.SurfaceShipyard;

    /// The direction of atlas grid point (gx, gy) (cell units), in the frame of the cell it falls in.
    Vector3 GridDir(Vector2 g)
    {
        int cx = Mathf.Clamp(Mathf.FloorToInt(g.x), 0, W - 1), cy = Mathf.Clamp(Mathf.FloorToInt(g.y), 0, H - 1);
        if (!SphereGrid.IsCube(W, H)) cx = ((Mathf.FloorToInt(g.x) % W) + W) % W;
        return SphereGrid.PointDir(W, H, g.x, g.y, cx, cy).normalized;
    }

    float Arc(Vector3 a, Vector3 b) => Mathf.Acos(Mathf.Clamp(Vector3.Dot(a, b), -1f, 1f)) * cpr;

    void AddLaneVehicle(TrafficLane l)
    {
        if (l.pathCount < 2) return;
        var v = new Veh { start = dirs.Count, blinkSeed = Rand() };
        float len = 0f; int onI = 0;
        for (int i = 0; i < l.pathCount; i++)
        {
            var g = plan.path[l.pathStart + i];
            var d = GridDir(g);
            if (i > 0) len += Arc(dirs[dirs.Count - 1], d);
            dirs.Add(d); cum.Add(len);
            if (interstate != null)
            {
                int x = Mathf.Clamp(Mathf.FloorToInt(g.x), 0, W - 1), y = Mathf.Clamp(Mathf.FloorToInt(g.y), 0, H - 1);
                if (interstate[y * W + x]) onI++;
            }
        }
        v.count = l.pathCount; v.len = len;
        if (len < 0.05f) { dirs.RemoveRange(v.start, v.count); cum.RemoveRange(v.start, v.count); return; }
        bool freight = l.kind != TripKind.Commute && l.kind != TripKind.Civic && l.kind != TripKind.Data;
        if (!l.ground) { v.kind = Kind.Drone; v.alt = Rand(0.35f, 0.6f); v.speed = Rand(0.5f, 0.7f); }
        else if (freight && l.onRoad && onI >= l.pathCount * 0.4f && len > 4f) { v.kind = Kind.Freight; v.alt = 0.02f; v.speed = Rand(0.8f, 1f); }
        else if (freight) { v.kind = Kind.Truck; v.speed = Rand(0.3f, 0.4f); }
        else { v.kind = Kind.Car; v.speed = Rand(0.4f, 0.55f); }
        v.side = l.ground ? 0.1f : 0f;
        v.s = Rand() * len;
        v.dirSign = Rand() < 0.5f ? 1 : -1;
        vehs.Add(v);
    }

    void AddShuttle(TrafficLane l)
    {
        var g = new Vector2(Rand(l.padMin.x, l.padMax.x), Rand(l.padMin.y, l.padMax.y));
        var v = new Veh { kind = Kind.Shuttle, pad = GridDir(g), blinkSeed = Rand(), ang = Rand(0f, 360f) };
        v.phase = Random4(); v.phaseLen = PhaseLen(v.phase); v.t = Rand() * v.phaseLen;
        vehs.Add(v);
    }

    int Random4() => rng.Next(4);
    float PhaseLen(int p) => p == 0 ? 7f : p == 1 ? Rand(3f, 6f) : p == 2 ? 6f : Rand(4f, 12f);

    void AddPlane(TrafficNode node)
    {
        var c = GridDir(node.centre);
        Frame(c, out var e, out var n);
        var v = new Veh { kind = Kind.Plane, c = c, e = e, n = n, blinkSeed = Rand() };
        v.r = Rand(1.4f, 2.6f) / cpr;
        v.alt = Rand(1.2f, 2f);
        v.ang = Rand(0f, Mathf.PI * 2f);
        v.speed = Rand(1f, 1.4f) * (Rand() < 0.5f ? 1f : -1f);
        vehs.Add(v);
    }

    int AddBoats(TrafficNode node, int max)
    {
        var s = body.surface;
        int cx = Mathf.Clamp(Mathf.FloorToInt(node.centre.x), 0, W - 1), cy = Mathf.Clamp(Mathf.FloorToInt(node.centre.y), 0, H - 1);
        var cells = new List<Vector2Int>();
        SphereGrid.Disc(W, H, cx, cy, 5.5f, cells);
        int start = waterDirs.Count, near = 0;
        Vector3 cd = SphereGrid.CellDir(W, H, cx, cy);
        foreach (var c in cells)
        {
            if (!SphereGrid.Valid(s, c.x, c.y) || !IsOpenWater(c.x, c.y)) continue;
            var d = SphereGrid.CellDir(W, H, c.x, c.y);
            if (Arc(d, cd) < 3f) near++;
            waterDirs.Add(d);
        }
        int count = waterDirs.Count - start;
        if (near == 0 || count < 4) { waterDirs.RemoveRange(start, count); return 0; }
        int made = 0;
        for (int k = 0; k < max; k++)
        {
            var v = new Veh { kind = Kind.Boat, wStart = start, wCount = count, blinkSeed = Rand(), speed = Rand(0.12f, 0.2f) };
            v.from = waterDirs[start + rng.Next(count)];
            v.to = v.from;
            v.wait = Rand(0f, 3f);
            vehs.Add(v); made++;
        }
        return made;
    }

    bool IsOpenWater(int x, int y)
    {
        var t = body.surface.tiles[x, y];
        return t != null && (t.type == TerrainType.Ocean || t.type == TerrainType.Lake || t.type == TerrainType.Reef);
    }

    bool WaterAt(Vector3 d)
    {
        var c = SphereGrid.CellAt(W, H, d);
        return IsOpenWater(c.x, c.y);
    }

    static void Frame(Vector3 up, out Vector3 east, out Vector3 north)
    {
        east = Vector3.Cross(up, Vector3.up);
        if (east.sqrMagnitude < 1e-8f) east = Vector3.right;
        east.Normalize();
        north = Vector3.Cross(east, up).normalized;
    }

    // ---- simulation --------------------------------------------------------------------------------

    void Step(Veh v, float dt)
    {
        switch (v.kind)
        {
            case Kind.Shuttle:
                v.t += dt;
                if (v.t >= v.phaseLen) { v.t = 0f; v.phase = (v.phase + 1) & 3; v.phaseLen = PhaseLen(v.phase); }
                break;
            case Kind.Plane:
                v.ang += dt * v.speed / Mathf.Max(1e-4f, v.r * cpr);
                break;
            case Kind.Boat:
                if (v.wait > 0f) { v.wait -= dt; if (v.wait <= 0f) PickBoatTarget(v); break; }
                float arc = Arc(v.from, v.to);
                if (arc < 1e-4f) { v.wait = Rand(1f, 3f); break; }
                v.s += dt * v.speed;
                if (v.s >= arc) { v.from = v.to; v.s = 0f; v.wait = Rand(2f, 5f); }
                break;
            default:
                if (v.wait > 0f) { v.wait -= dt; break; }
                v.s += dt * v.speed * v.dirSign;
                if (v.s >= v.len) { v.s = v.len; v.dirSign = -1; v.wait = Rand(1f, 3f); }
                else if (v.s <= 0f) { v.s = 0f; v.dirSign = 1; v.wait = Rand(1f, 3f); }
                break;
        }
    }

    void PickBoatTarget(Veh v)
    {
        for (int tries = 0; tries < 8; tries++)
        {
            var to = waterDirs[v.wStart + rng.Next(v.wCount)];
            float arc = Arc(v.from, to);
            if (arc < 0.8f || arc > 6f) continue;
            bool ok = true;
            for (int k = 1; k < 8 && ok; k++) ok = WaterAt(Vector3.Slerp(v.from, to, k / 8f));
            if (!ok) continue;
            v.to = to; v.s = 0f;
            return;
        }
        v.wait = Rand(1f, 3f);
    }

    /// Position and heading on a path at arc length s (cells).
    void OnPath(Veh v, float s, out Vector3 dir, out Vector3 fwd)
    {
        int a = v.start, n = v.count;
        int seg = Mathf.Clamp(v.seg, 0, n - 2);
        while (seg < n - 2 && cum[a + seg + 1] < s) seg++;
        while (seg > 0 && cum[a + seg] > s) seg--;
        v.seg = seg;
        float s0 = cum[a + seg], s1 = cum[a + seg + 1];
        float k = s1 > s0 ? Mathf.Clamp01((s - s0) / (s1 - s0)) : 0f;
        Vector3 p0 = dirs[a + seg], p1 = dirs[a + seg + 1];
        dir = Vector3.Slerp(p0, p1, k).normalized;
        fwd = p1 - p0;
        if (fwd.sqrMagnitude < 1e-12f) fwd = Vector3.Cross(dir, Vector3.up);
    }

    // ---- drawing -------------------------------------------------------------------------------------

    void Draw(GlobeSurface globe)
    {
        var cam = Camera.main;
        if (cam == null) return;
        var r = globe.GetComponent<Renderer>();
        if (r == null || !r.enabled) return;
        var gt = globe.transform;

        // How big a cell is on screen: nothing below 8 px; larger than life as the camera climbs.
        float diameter = gt.lossyScale.x;
        Vector3 camL = gt.InverseTransformPoint(cam.transform.position);   // mesh space (radius 0.5)
        float camR = camL.magnitude;
        float dist = Mathf.Max(1e-5f, (camR - 0.5f) * diameter);
        float pxPerUnit = cam.pixelHeight / (2f * dist * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad));
        float cellPx = globe.CellSizeWorld * pxPerUnit;
        if (cellPx < 8f) return;
        float ex = Mathf.Clamp(1.5f * 260f / cellPx, 1.5f, 5f);
        float k = unit / CellMetres * ex;              // mesh units per (drawn) metre
        Vector3 camDir = camR > 1e-6f ? camL / camR : Vector3.up;
        float horizon = 0.5f / Mathf.Max(0.5001f, camR);   // cos of the horizon angle from the centre

        for (int i = 0; i < KindCount; i++) lists[i].Clear();
        Matrix4x4 l2w = RenderOrigin.ToRender(gt.localToWorldMatrix);
        var scale = new Vector3(k, k, k);
        float time = Time.time;

        for (int i = 0; i < vehs.Count; i++)
        {
            var v = vehs[i];
            switch (v.kind)
            {
                case Kind.Shuttle:
                {
                    if (v.phase == 3) break;
                    float alt = 0f, spin = 0f;
                    float u = v.t / Mathf.Max(0.01f, v.phaseLen);
                    if (v.phase == 0) { float q = 1f - u; alt = 10f * q * q * q + 0.06f; spin = q * 40f; }        // drops in, slowing
                    else if (v.phase == 1) alt = 0.06f;
                    else { alt = 10f * u * u * u + 0.06f; spin = u * 40f; }                                     // lifts, speeding up
                    if (Vector3.Dot(v.pad, camDir) < horizon - 0.05f) break;
                    Frame(v.pad, out var e, out var n);
                    Vector3 fwd = Quaternion.AngleAxis(v.ang + spin, v.pad) * n;
                    Put(Kind.Shuttle, v.pad, fwd, alt, l2w, scale);
                    break;
                }
                case Kind.Plane:
                {
                    Vector3 off = (v.e * Mathf.Cos(v.ang) + v.n * Mathf.Sin(v.ang)) * v.r;
                    Vector3 d = (v.c + off).normalized;
                    if (Vector3.Dot(d, camDir) < horizon - 0.06f) break;
                    Vector3 fwd = (-v.e * Mathf.Sin(v.ang) + v.n * Mathf.Cos(v.ang)) * Mathf.Sign(v.speed);
                    Put(Kind.Plane, d, fwd, v.alt, l2w, scale, Mathf.Sign(v.speed) * -24f);
                    break;
                }
                case Kind.Boat:
                {
                    float arc = Arc(v.from, v.to);
                    Vector3 d = arc > 1e-4f ? Vector3.Slerp(v.from, v.to, Mathf.Clamp01(v.s / arc)).normalized : v.from;
                    if (Vector3.Dot(d, camDir) < horizon - 0.02f) break;
                    Vector3 fwd = arc > 1e-4f ? v.to - v.from : Vector3.Cross(d, Vector3.up);
                    Put(Kind.Boat, d, fwd, 0f, l2w, scale, 0f, Mathf.Sin(time * 1.3f + v.blinkSeed * 9f) * 3f);
                    break;
                }
                default:
                {
                    OnPath(v, v.s, out var d, out var fwd);
                    if (Vector3.Dot(d, camDir) < horizon - 0.02f) break;
                    if (v.dirSign < 0) fwd = -fwd;
                    if (v.kind == Kind.Freight)
                    {
                        // A train: cars spaced back along the path from the lead.
                        float gap = 23f / CellMetres * ex / 1.5f;
                        for (int c = 0; c < TrainCars; c++)
                        {
                            float sc = v.s - v.dirSign * gap * c;
                            if (sc < 0f || sc > v.len) break;
                            OnPath(v, sc, out var dc, out var fc);
                            if (v.dirSign < 0) fc = -fc;
                            Put(Kind.Freight, Side(dc, fc, v.side), fc, v.alt, l2w, scale);
                        }
                        break;
                    }
                    Put(v.kind, Side(d, fwd, v.side), fwd, v.alt, l2w, scale);
                    break;
                }
            }
        }

        if (mpb == null) mpb = new MaterialPropertyBlock();
        var gp = RenderOrigin.ToRender(gt.position);
        mpb.SetVector(BuildingModels.GlobeCentreId, new Vector4(gp.x, gp.y, gp.z, 1f));
        Vector4 sun = Vector4.zero;
        var sys = SystemPresence.SystemOf(body);
        if (sys != null && sys.pivot != null)
        {
            var sp = RenderOrigin.ToRender(sys.pivot.position);
            if ((sp - gp).sqrMagnitude < 50000f * 50000f) sun = new Vector4(sp.x, sp.y, sp.z, 1f);
        }
        mpb.SetVector(BuildingModels.SunPosId, sun);
        var tint = body.owner != null ? body.owner.color : Color.white;
        tint.a = body.owner != null ? 0.85f : 0f;
        mpb.SetColor(BuildingModels.TintId, tint);
        var rp = new RenderParams(BuildingModels.Material) { shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false, matProps = mpb };
        for (int i = 0; i < KindCount; i++)
        {
            var list = lists[i];
            if (list.Count == 0) continue;
            var mesh = MeshFor((Kind)i);
            if (mesh == null) continue;
            for (int start = 0; start < list.Count; start += 1023)
                Graphics.RenderMeshInstanced(rp, mesh, 0, list, Mathf.Min(1023, list.Count - start), start);
        }
    }

    /// Keep right: shift `side` cells to the right of the heading.
    Vector3 Side(Vector3 d, Vector3 fwd, float side)
    {
        if (side == 0f) return d;
        Vector3 right = Vector3.Cross(d, fwd).normalized;
        return (d + right * (side / cpr)).normalized;
    }

    /// One instance: standing on the ground (relief included) at direction d, `alt` cells up, facing fwd.
    void Put(Kind kind, Vector3 d, Vector3 fwd, float altCells, Matrix4x4 l2w, Vector3 scale, float roll = 0f, float pitch = 0f)
    {
        fwd -= d * Vector3.Dot(fwd, d);
        if (fwd.sqrMagnitude < 1e-12f) return;
        float ground = GlobeSurface.GroundRise(body, d);
        Vector3 p = d * (0.5f + ground + altCells * unit);
        var q = Quaternion.LookRotation(fwd.normalized, d);
        if (roll != 0f || pitch != 0f) q *= Quaternion.Euler(pitch, 0f, roll);
        lists[(int)kind].Add(l2w * Matrix4x4.TRS(p, q, scale));
    }

    // ---- the meshes (BuildingKit boxes, metres: x right, y up, z forward) ---------------------------

    Mesh MeshFor(Kind k)
    {
        int i = (int)k;
        if (meshes[i] != null) return meshes[i];
        var kit = new BuildingKit(SurfaceBuildingType.Road, 1, 0, BuildingModels.Role.Single, false, 0);
        lift = k == Kind.Plane ? 3f : k == Kind.Drone ? 2f : k == Kind.Shuttle ? 0.5f : 0f;
        switch (k)
        {
            case Kind.Car: BuildCar(kit); break;
            case Kind.Truck: BuildTruck(kit); break;
            case Kind.Freight: BuildFreight(kit); break;
            case Kind.Drone: BuildDrone(kit); break;
            case Kind.Shuttle: BuildShuttle(kit); break;
            case Kind.Plane: BuildPlane(kit); break;
            case Kind.Boat: BuildBoat(kit); break;
        }
        meshes[i] = kit.ToMesh("GlobeVehicle" + k);
        return meshes[i];
    }

    static readonly BuildingKit.Mat Tyre = new BuildingKit.Mat(new Color(0.08f, 0.08f, 0.09f), 0.1f);
    static readonly BuildingKit.Mat Glass = new BuildingKit.Mat(new Color(0.12f, 0.16f, 0.2f), 0.85f);
    static readonly BuildingKit.Mat Head = new BuildingKit.Mat(new Color(1f, 0.95f, 0.82f), 0.5f, 4f);       // lamp, x3 at night
    static readonly BuildingKit.Mat Tail = new BuildingKit.Mat(new Color(1f, 0.12f, 0.08f), 0.5f, 3f);
    static readonly BuildingKit.Mat Red = new BuildingKit.Mat(new Color(1f, 0.15f, 0.1f), 0.3f, 0f, 0f, 1.2f, 1f);   // blinking
    static readonly BuildingKit.Mat Green = new BuildingKit.Mat(new Color(0.2f, 1f, 0.35f), 0.3f, 0f, 0f, 1.2f, 1f);
    static readonly BuildingKit.Mat White = new BuildingKit.Mat(new Color(0.95f, 0.96f, 0.98f), 0.35f);
    static readonly BuildingKit.Mat Grey = new BuildingKit.Mat(new Color(0.55f, 0.57f, 0.6f), 0.4f);

    /// Raises every part of the model being built (airborne craft: BuildingKit leaves out the underside of a
    /// box that reaches the ground, and these are seen from below).
    static float lift;

    static void Box(BuildingKit k, float x, float y, float z, float w, float h, float d, BuildingKit.Mat m)
        => k.BoxQ(new Vector3(x, y + lift, z), new Vector3(w, h, d), Quaternion.identity, m, true);

    static void BuildCar(BuildingKit k)
    {
        var paint = new BuildingKit.Mat(new Color(0.75f, 0.76f, 0.8f), 0.55f, 0f, 0.9f);
        Box(k, 0, 0.75f, 0, 1.9f, 0.75f, 4.6f, paint);
        Box(k, 0, 1.4f, -0.25f, 1.7f, 0.6f, 2.4f, Glass);
        foreach (float x in new[] { -0.85f, 0.85f })
            foreach (float z in new[] { -1.45f, 1.45f }) Box(k, x, 0.35f, z, 0.3f, 0.7f, 0.75f, Tyre);
        foreach (float x in new[] { -0.6f, 0.6f })
        {
            Box(k, x, 0.85f, 2.32f, 0.45f, 0.22f, 0.08f, Head);
            Box(k, x, 0.9f, -2.32f, 0.45f, 0.2f, 0.08f, Tail);
        }
    }

    static void BuildTruck(BuildingKit k)
    {
        var cab = new BuildingKit.Mat(new Color(0.8f, 0.8f, 0.82f), 0.5f, 0f, 0.9f);
        var box = new BuildingKit.Mat(new Color(0.82f, 0.8f, 0.74f), 0.25f);
        Box(k, 0, 1.75f, 4.4f, 2.5f, 2.5f, 2.4f, cab);
        Box(k, 0, 2.45f, 5.62f, 2.2f, 0.9f, 0.06f, Glass);
        Box(k, 0, 2.15f, -1.4f, 2.55f, 3.1f, 8.6f, box);
        Box(k, 0, 0.55f, 0.6f, 1.2f, 0.35f, 11f, Tyre);
        foreach (float x in new[] { -1.1f, 1.1f })
        {
            foreach (float z in new[] { -4.6f, -3.4f, 1.5f, 4.4f }) Box(k, x, 0.5f, z, 0.45f, 1f, 1f, Tyre);
            Box(k, x * 0.85f, 1.0f, 5.64f, 0.45f, 0.25f, 0.08f, Head);
            Box(k, x * 0.95f, 0.9f, -5.74f, 0.35f, 0.25f, 0.08f, Tail);
        }
    }

    static void BuildFreight(BuildingKit k)
    {
        var shell = new BuildingKit.Mat(new Color(0.78f, 0.8f, 0.84f), 0.6f, 0f, 0.5f);
        var strip = new BuildingKit.Mat(new Color(0.35f, 0.85f, 1f), 0.4f, 0f, 0f, 0.9f);
        Box(k, 0, 1.9f, 0, 3.1f, 2.4f, 21f, shell);
        Box(k, 0, 3.2f, 0, 2.5f, 0.3f, 19f, Grey);
        Box(k, 0, 0.6f, 0, 2.4f, 0.25f, 19.5f, strip);
        foreach (float x in new[] { -1.56f, 1.56f }) Box(k, x, 1.6f, 0, 0.06f, 0.22f, 20f, new BuildingKit.Mat(new Color(0.35f, 0.85f, 1f), 0.4f, 3f));
        Box(k, 0, 1.9f, 10.52f, 1.6f, 0.4f, 0.08f, Head);
        Box(k, 0, 1.9f, -10.52f, 1.6f, 0.3f, 0.08f, Tail);
    }

    static void BuildDrone(BuildingKit k)
    {
        var body = new BuildingKit.Mat(new Color(0.85f, 0.85f, 0.88f), 0.5f, 0f, 0.8f);
        Box(k, 0, 0, 0, 2.6f, 1.4f, 6f, body);
        Box(k, 0, -0.9f, 0, 2f, 0.9f, 3.2f, Grey);           // the cargo pod
        foreach (float x in new[] { -2.4f, 2.4f })
            foreach (float z in new[] { -2.2f, 2.2f })
            {
                Box(k, x * 0.55f, 0.1f, z * 0.8f, Mathf.Abs(x) * 0.9f, 0.25f, 0.4f, Grey);
                Box(k, x, 0.3f, z, 2.2f, 0.12f, 2.2f, new BuildingKit.Mat(new Color(0.2f, 0.2f, 0.22f), 0.2f));
            }
        Box(k, -1.4f, 0.4f, 0, 0.3f, 0.3f, 0.3f, Red);
        Box(k, 1.4f, 0.4f, 0, 0.3f, 0.3f, 0.3f, Green);
        Box(k, 0, 0.2f, 3.05f, 1.2f, 0.3f, 0.1f, Head);
    }

    static void BuildShuttle(BuildingKit k)
    {
        var hull = new BuildingKit.Mat(new Color(0.88f, 0.88f, 0.9f), 0.45f, 0f, 0.6f);
        var engine = new BuildingKit.Mat(new Color(1f, 0.6f, 0.25f), 0.3f, 0f, 0f, 1.6f);
        Box(k, 0, 2.6f, 0, 5f, 4f, 20f, hull);
        Box(k, 0, 4.9f, 2f, 3.6f, 1.2f, 9f, hull);
        Box(k, 0, 3.6f, 9.6f, 3.4f, 1.6f, 1.4f, Glass);
        Box(k, 0, 1.6f, -2f, 18f, 0.6f, 8f, hull);                       // delta wing
        Box(k, 0, 5.8f, -8f, 0.5f, 4f, 3f, hull);                         // fin
        foreach (float x in new[] { -1.4f, 1.4f }) Box(k, x, 2.6f, -10.2f, 1.8f, 1.8f, 0.5f, engine);
        foreach (float x in new[] { -6f, 6f }) Box(k, x, 0.6f, -2f, 0.5f, 1.6f, 0.5f, Grey);
        Box(k, 0, 0.6f, 6f, 0.5f, 1.6f, 0.5f, Grey);
        Box(k, -9f, 1.7f, -2f, 0.5f, 0.5f, 0.5f, Red);
        Box(k, 9f, 1.7f, -2f, 0.5f, 0.5f, 0.5f, Green);
        Box(k, 0, 7.9f, -8f, 0.6f, 0.6f, 0.6f, new BuildingKit.Mat(new Color(1f, 1f, 1f), 0.3f, 0f, 0f, 1.5f, 1f));
        Box(k, 0, 1.2f, 6f, 1.6f, 0.4f, 0.6f, Head);
    }

    static void BuildPlane(BuildingKit k)
    {
        var hull = new BuildingKit.Mat(new Color(0.9f, 0.9f, 0.92f), 0.5f, 0f, 0.5f);
        Box(k, 0, 0, 0, 3.6f, 3.6f, 30f, hull);
        Box(k, 0, 0.6f, 14.8f, 2.4f, 1.2f, 1.2f, Glass);
        Box(k, 0, -0.4f, 1f, 30f, 0.5f, 5f, hull);
        Box(k, 0, 0.4f, -13f, 10f, 0.4f, 2.6f, hull);
        Box(k, 0, 3f, -13f, 0.4f, 5f, 3f, hull);
        foreach (float x in new[] { -6f, 6f }) Box(k, x, -1.4f, 2.4f, 1.6f, 1.6f, 4f, Grey);
        Box(k, -15f, -0.3f, 1f, 0.6f, 0.4f, 0.6f, Red);
        Box(k, 15f, -0.3f, 1f, 0.6f, 0.4f, 0.6f, Green);
        Box(k, 0, 5.6f, -13.5f, 0.5f, 0.5f, 0.5f, new BuildingKit.Mat(new Color(1f, 1f, 1f), 0.3f, 0f, 0f, 1.5f, 1f));
        Box(k, 0, -0.4f, 15.1f, 1.4f, 0.5f, 0.2f, Head);
    }

    static void BuildBoat(BuildingKit k)
    {
        var hull = new BuildingKit.Mat(new Color(0.85f, 0.85f, 0.86f), 0.4f, 0f, 0.7f);
        var deck = new BuildingKit.Mat(new Color(0.55f, 0.42f, 0.3f), 0.15f);
        Box(k, 0, 0.5f, -1f, 4.4f, 1.8f, 14f, hull);
        k.BoxQ(new Vector3(0, 0.5f + lift, 6f), new Vector3(3.1f, 1.8f, 3.1f), Quaternion.Euler(0f, 45f, 0f), hull, true);   // the bow
        Box(k, 0, 1.45f, -1f, 4f, 0.1f, 13.5f, deck);
        Box(k, 0, 2.6f, -3f, 3f, 2.2f, 4.6f, White);
        Box(k, 0, 3.1f, -0.65f, 2.6f, 0.8f, 0.08f, Glass);
        Box(k, 0, 4.6f, -3.6f, 0.25f, 2f, 0.25f, Grey);
        Box(k, 0, 5.7f, -3.6f, 0.35f, 0.35f, 0.35f, new BuildingKit.Mat(new Color(1f, 0.95f, 0.8f), 0.3f, 3f));
        Box(k, -2.25f, 1.6f, 2f, 0.2f, 0.25f, 0.25f, Red);
        Box(k, 2.25f, 1.6f, 2f, 0.2f, 0.25f, 0.25f, Green);
    }
}
