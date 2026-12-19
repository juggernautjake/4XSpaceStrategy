using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// BUILDINGS ON THE GLOBE (2026-12-17, docs/sphere-surface-spec.md §6, stage 7).
///
/// Every structure on a world is drawn on its sphere as PLACEHOLDER 3D BLOCKS: one box per footprint
/// cell, coloured by the building's category (decision 20), standing on the cell's own patch of the
/// sphere, aligned to the ground's normal and to the cell's north/east. Queued construction sites are
/// drawn as low, pale slabs that rise with the job's progress.
///
/// MODEL SWAP POINT: `Shape(type)` is the one place that says what a building looks like (mesh, height,
/// inset). Replacing a placeholder with a real model means returning that model's mesh/material
/// here (or spawning a prefab per building in Rebuild) and nothing else.
///
/// 2026-12-18 REAL MODELS (Jacob: "We will need to work on the 3D representations of cities and
/// utilities and stuff."): each footprint cell now draws the globe LOD of its BuildingModels model
/// (the same procedural library the battlefield uses: towers, farms, cooling towers, pads ...), placed
/// on the cell's patch, turned by the building's rotation, its height exaggerated by GlobeHeight so a
/// city still stands out against a cell tens of km wide. One instanced batch per distinct model; the
/// shader lights them by the system's star and turns the windows on across the world's night side
/// (property block per world: _GlobeCentre, _SunPos, _Tint = the owner's colour). Construction sites
/// are the library's Site model, rising with the job's progress. `UseModels = false` restores the
/// category-coloured blocks below.
///
/// LOD: a world's blocks are drawn only while one of its cells covers at least MinCellPx pixels
/// (scaled by GraphicsQuality lodDistance). Below that they would be sub-pixel specks, and the
/// globe's own cell colours already say what is there. Drawn with GPU instancing
/// (Graphics.RenderMeshInstanced), one batch per colour, so a city costs a handful of draw calls.
/// Per-world instance lists are cached and rebuilt only when that world's buildings or build queue
/// change. Per frame they are just multiplied by the globe's moving matrix.
///
/// 2026-12-18 second pass, MODEL LOD: each model batch now has two meshes. Far (the default) is the
/// library's globe LOD; when one building's cell covers at least NearCellPx pixels (the surface camera
/// close in) that instance switches to the FULL model (windows, mullions, spokes, rotor tip bands ...),
/// built lazily, at most NearBuildsPerFrame a frame, so landing never hitches. Instances past the
/// globe's horizon are skipped. Both LODs stand on the category apron (BuildingModels.Apron) and carry the
/// shader animation (turning rotors, billowing steam).
public class SurfaceBuildings3D : MonoBehaviour
{
    static SurfaceBuildings3D instance;
    const float MinCellPx = 3f;

    sealed class WorldSet
    {
        public long sig = long.MinValue;
        public readonly Dictionary<int, List<Matrix4x4>> local = new Dictionary<int, List<Matrix4x4>>();   // per colour key
        public readonly Dictionary<Mesh, ModelBatch> models = new Dictionary<Mesh, ModelBatch>();   // per library model (far mesh)
        public MaterialPropertyBlock mpb;
    }

    /// One library model's instances on a world: the far (globe LOD) mesh, and the full model to swap in
    /// for instances close to the camera (built on first need).
    sealed class ModelBatch
    {
        public SurfaceBuildingType type; public int level, variant, ruin; public BuildingModels.Role role;
        public Mesh far, near; public bool nearTried;
        public readonly List<Matrix4x4> local = new List<Matrix4x4>();
    }

    /// A cell this many pixels across (or more) draws the full model instead of the globe LOD.
    public const float NearCellPx = 120f;
    const int NearBuildsPerFrame = 3;
    readonly List<Matrix4x4> nearScratch = new List<Matrix4x4>(256);

    /// Draw BuildingModels' globe LOD (true) or the old category-coloured blocks (false).
    public static bool UseModels = true;
    /// Model heights (metres, a cell = 32 m) are multiplied by this on the globe.
    public const float GlobeHeight = 0.4f;

    readonly Dictionary<CelestialBody, WorldSet> worlds = new Dictionary<CelestialBody, WorldSet>();
    readonly Dictionary<int, Material> mats = new Dictionary<int, Material>();
    readonly List<Matrix4x4> scratch = new List<Matrix4x4>(1024);
    Mesh cube;

    public static void Ensure()
    {
        if (instance != null) return;
        var go = new GameObject("SurfaceBuildings3D");
        instance = go.AddComponent<SurfaceBuildings3D>();
        GlobeTraffic.Ensure();   // stage 11: vehicles on the landed globe
    }

    void Awake()
    {
        var tmp = GameObject.CreatePrimitive(PrimitiveType.Cube);
        cube = tmp.GetComponent<MeshFilter>().sharedMesh;
        Destroy(tmp);
    }

    // ---- what a building looks like (the model swap point) -------------------------------------

    /// Height in cell widths, and the share of the cell the block covers.
    public static void Shape(SurfaceBuildingInfo info, out float height, out float inset)
    {
        height = 0.45f; inset = 0.84f;
        if (info == null) return;
        switch (info.category)
        {
            case SurfaceBuildingCategory.Civil: height = 0.75f; inset = 0.86f; break;
            case SurfaceBuildingCategory.Industry: height = 0.6f; inset = 0.9f; break;
            case SurfaceBuildingCategory.Electrical: height = 0.5f; inset = 0.7f; break;
            case SurfaceBuildingCategory.Agriculture: height = 0.08f; inset = 0.96f; break;
            case SurfaceBuildingCategory.Science: height = 0.7f; inset = 0.72f; break;
            case SurfaceBuildingCategory.Military: height = 0.55f; inset = 0.88f; break;
        }
        switch (info.type)
        {
            case SurfaceBuildingType.PlanetCapitol: height = 1.6f; inset = 0.9f; break;
            case SurfaceBuildingType.PowerNode: height = 0.9f; inset = 0.3f; break;
        }
        if (info.name != null && info.name.IndexOf("Road", System.StringComparison.OrdinalIgnoreCase) >= 0) { height = 0.03f; inset = 1f; }
        // Heights above are relative; a cell is a big patch of a world (tens of km), so even a capital
        // stands low against it. Scaled so the tallest block is about half a cell.
        height *= 0.32f;
    }

    /// Decision 20: colour by category.
    public static Color ColourOf(SurfaceBuildingInfo info)
    {
        if (info == null) return Color.grey;
        switch (info.category)
        {
            case SurfaceBuildingCategory.Industry: return new Color(0.95f, 0.55f, 0.20f);
            case SurfaceBuildingCategory.Electrical: return new Color(1.00f, 0.86f, 0.25f);
            case SurfaceBuildingCategory.Civil: return new Color(0.40f, 0.62f, 1.00f);
            case SurfaceBuildingCategory.Science: return new Color(0.70f, 0.45f, 1.00f);
            case SurfaceBuildingCategory.Military: return new Color(0.95f, 0.30f, 0.28f);
            case SurfaceBuildingCategory.Agriculture: return new Color(0.45f, 0.85f, 0.35f);
        }
        return Color.grey;
    }

    // ---- per world -------------------------------------------------------------------------------

    static long Signature(CelestialBody b)
    {
        long sig = 17 + GlobeSurface.ReliefVersion(b) * 1000003L;   // the ground moved (relief on/off/rebuilt)
        var list = SurfaceBuildManager.On(b);
        if (list != null)
            foreach (var p in list) sig = sig * 31 + (p.type * 7919 + p.x * 131 + p.y + p.TileCount * 104729 + p.level + p.rotation * 17 + BuildingModels.RuinOf(p.health) * 5);
        var jobs = SurfaceBuildQueue.Peek(b);
        if (jobs != null)
            foreach (var j in jobs) sig = sig * 37 + j.GetHashCode() + Mathf.RoundToInt(JobProgress(j) * 20f);
        return sig;
    }

    static float JobProgress(SurfaceBuildJob j)
    {
        if (j == null) return 0f;
        return j.duration > 0f ? Mathf.Clamp01(j.elapsed / j.duration) : 0f;
    }

    CelestialBody building;   // the world Rebuild is placing on (for the ground height)

    void Rebuild(CelestialBody b, WorldSet ws)
    {
        building = b;
        foreach (var l in ws.local.Values) l.Clear();
        foreach (var l in ws.models.Values) l.local.Clear();
        if (UseModels) { RebuildModels(b, ws); return; }
        var s = b.surface;
        var list = SurfaceBuildManager.On(b);
        if (list != null)
            foreach (var p in list)
            {
                var info = p.Info;
                Shape(info, out float hgt, out float inset);
                int key = ColourKey(ColourOf(info), false);
                foreach (var c in SurfaceBuildingDatabase.Footprint(p)) AddCell(ws, key, s, c, hgt, inset);
            }
        var jobs = SurfaceBuildQueue.Peek(b);
        if (jobs != null)
            foreach (var j in jobs)
            {
                var info = SurfaceBuildingDatabase.Get(j.type);
                Shape(info, out float hgt, out float inset);
                float prog = JobProgress(j);
                int key = ColourKey(Color.Lerp(new Color(0.75f, 0.78f, 0.82f), ColourOf(info), 0.25f), true);
                foreach (var c in j.cells) AddCell(ws, key, s, c, Mathf.Max(0.04f, hgt * Mathf.Lerp(0.15f, 0.9f, prog)), inset * 0.92f);
            }
    }

    // ---- library models ----------------------------------------------------------------------

    void RebuildModels(CelestialBody b, WorldSet ws)
    {
        var s = b.surface;
        var list = SurfaceBuildManager.On(b);
        if (list != null)
            foreach (var p in list)
            {
                if (p == null) continue;
                List<Vector2Int> fp;
                try { fp = SurfaceBuildingDatabase.Footprint(p); } catch { continue; }
                if (fp.Count == 0) continue;
                int anchor = AnchorIndex(fp);
                int level = Mathf.Clamp(p.level, 1, PlacedBuilding.MaxLevel);
                int ruin = BuildingModels.RuinOf(p.health);
                for (int i = 0; i < fp.Count; i++)
                {
                    var c = fp[i];
                    var role = BuildingModels.RoleFor(i == anchor, i, fp.Count);
                    // Two variants on the globe (half the meshes to draw), each turned its own way.
                    int v = BuildingModels.VariantOf(c.x, c.y, p.type);
                    var model = BuildingModels.Get(p.Type, level, v & 1, role, true, ruin, true);
                    AddModel(ws, model.mesh, p.Type, level, v & 1, role, ruin, s, c, (p.rotation + (v >> 1) * 2) * 90f, 1f);
                }
            }
        var jobs = SurfaceBuildQueue.Peek(b);
        if (jobs != null)
            foreach (var j in jobs)
            {
                float prog = JobProgress(j);
                var model = BuildingModels.Get(j.type, 1, 0, BuildingModels.Role.Site, true, 0);
                foreach (var c in j.cells) AddModel(ws, model.mesh, j.type, 1, 0, BuildingModels.Role.Site, 0, s, c, 0f, Mathf.Lerp(0.25f, 1f, prog));
            }
        BuildingModels.LogBuildReport("globe " + b.name);
    }

    static int AnchorIndex(List<Vector2Int> fp)
    {
        Vector2 mid = Vector2.zero;
        foreach (var c in fp) mid += c;
        mid /= fp.Count;
        int best = 0; float bd = float.MaxValue;
        for (int i = 0; i < fp.Count; i++) { float d = ((Vector2)fp[i] - mid).sqrMagnitude; if (d < bd) { bd = d; best = i; } }
        return best;
    }

    void AddModel(WorldSet ws, Mesh mesh, SurfaceBuildingType t, int level, int variant, BuildingModels.Role role, int ruin, PlanetSurface s, Vector2Int c, float rotDeg, float heightScale)
    {
        if (mesh == null || !CellMatrix(building, c.x, c.y, rotDeg, heightScale, out Matrix4x4 m)) return;
        if (!ws.models.TryGetValue(mesh, out var l))
            ws.models[mesh] = l = new ModelBatch { type = t, level = level, variant = variant, role = role, ruin = ruin, far = mesh };
        l.local.Add(m);
    }

    /// GLOBE-LOCAL matrix of one footprint cell's model (BuildingModels units: metres, a cell = CellMetres):
    /// standing on the cell's patch of the sphere and on the terrain relief while it is shown (GlobeRelief
    /// flattens the cell to exactly this), aligned to the cell's north, turned by `rotDeg` about its up,
    /// heights exaggerated by GlobeHeight * heightScale. Multiply by the globe's localToWorldMatrix (through
    /// RenderOrigin.ToRender for the main camera) to draw. False for a cell off the grid (polar cap, out of
    /// range). Shared by the placed buildings and the placement ghost (SurfaceBuildGhost), so a ghost stands
    /// exactly where the building will.
    public static bool CellMatrix(CelestialBody b, int cx, int cy, float rotDeg, float heightScale, out Matrix4x4 local)
    {
        local = Matrix4x4.identity;
        var s = b != null ? b.surface : null;
        if (s == null || cy < 0 || cy >= s.height) return false;
        int x = SphereGrid.WrapX(s, cx);
        if (!SphereGrid.Valid(s, x, cy)) return false;
        CellExtents(s, x, cy, out Vector3 up, out Vector3 north, out float we, out float hn);
        float k = 0.5f / BuildingModels.CellMetres;   // globe-local units per metre (local radius 0.5)
        float hs = Mathf.Min(we, hn) * k * GlobeHeight * heightScale;
        float rise = GlobeSurface.CellRise(b, x, cy);
        local = Matrix4x4.TRS(up * (0.5f + rise), Quaternion.LookRotation(north, up), new Vector3(we * k, hs, hn * k))
              * Matrix4x4.Rotate(Quaternion.Euler(0f, rotDeg, 0f));
        return true;
    }

    /// The cell's up and north, and its extents (radians on the unit sphere) east and north.
    static void CellExtents(PlanetSurface s, int x, int y, out Vector3 up, out Vector3 north, out float we, out float hn)
    {
        GlobeSurface.CellFrame(s.width, s.height, x, y, out up, out Vector3 east, out north);
        if (SphereGrid.IsCube(s))
        {
            int w = s.width, h = s.height;
            we = Vector3.Angle(SphereGrid.PointDir(w, h, x, y + 0.5f, x, y), SphereGrid.PointDir(w, h, x + 1f, y + 0.5f, x, y)) * Mathf.Deg2Rad;
            hn = Vector3.Angle(SphereGrid.PointDir(w, h, x + 0.5f, y, x, y), SphereGrid.PointDir(w, h, x + 0.5f, y + 1f, x, y)) * Mathf.Deg2Rad;
        }
        else
        {
            float lat = (((float)y + 0.5f) / s.height - 0.5f) * Mathf.PI;
            we = 2f * Mathf.PI / s.width * Mathf.Cos(lat);
            hn = Mathf.PI / s.height;
        }
    }

    void UpdateProps(GlobeSurface globe, CelestialBody b, WorldSet ws)
    {
        if (ws.mpb == null) ws.mpb = new MaterialPropertyBlock();
        // In the main camera's render frame (RenderOrigin: the focused world at the origin while landed).
        var p = RenderOrigin.ToRender(globe.transform.position);
        ws.mpb.SetVector(BuildingModels.GlobeCentreId, new Vector4(p.x, p.y, p.z, 1f));
        Vector4 sun = Vector4.zero;
        var sys = SystemPresence.SystemOf(b);
        if (sys != null && sys.pivot != null)
        {
            var sp = RenderOrigin.ToRender(sys.pivot.position);
            if ((sp - p).sqrMagnitude < 50000f * 50000f) sun = new Vector4(sp.x, sp.y, sp.z, 1f);
        }
        ws.mpb.SetVector(BuildingModels.SunPosId, sun);
        var tint = b.owner != null ? b.owner.color : Color.white;
        tint.a = b.owner != null ? 0.85f : 0f;
        ws.mpb.SetColor(BuildingModels.TintId, tint);
    }

    void AddCell(WorldSet ws, int key, PlanetSurface s, Vector2Int c, float heightCells, float inset)
    {
        if (c.y < 0 || c.y >= s.height) return;
        int x = SphereGrid.WrapX(s, c.x);
        if (!SphereGrid.Valid(s, x, c.y)) return;
        // The cell's own frame: on a cube its face's U (east) and V (north), so a block lines up with
        // the cells around it on that face; on lat/long true east and north.
        GlobeSurface.CellFrame(s.width, s.height, x, c.y, out Vector3 up, out Vector3 east, out Vector3 north);
        float we, hn;
        if (SphereGrid.IsCube(s))
        {
            // Cell extents on the unit sphere: the angles between its opposite edge midpoints.
            int w = s.width, h = s.height, y = c.y;
            we = Vector3.Angle(SphereGrid.PointDir(w, h, x, y + 0.5f, x, y), SphereGrid.PointDir(w, h, x + 1f, y + 0.5f, x, y)) * Mathf.Deg2Rad;
            hn = Vector3.Angle(SphereGrid.PointDir(w, h, x + 0.5f, y, x, y), SphereGrid.PointDir(w, h, x + 0.5f, y + 1f, x, y)) * Mathf.Deg2Rad;
        }
        else
        {
            // Cell extents on the unit sphere: longitude span shrinks with cos(latitude).
            float lat = (((float)c.y + 0.5f) / s.height - 0.5f) * Mathf.PI;
            we = 2f * Mathf.PI / s.width * Mathf.Cos(lat);
            hn = Mathf.PI / s.height;
        }
        float cellW = Mathf.Min(we, hn);
        float height = heightCells * cellW;
        // Local space of the globe mesh is radius 0.5: halve everything.
        Vector3 centre = up * ((1f + height * 0.5f) * 0.5f + GlobeSurface.CellRise(building, x, c.y));
        var rot = Quaternion.LookRotation(north, up);
        var scale = new Vector3(we * inset, height, hn * inset) * 0.5f;
        if (!ws.local.TryGetValue(key, out var l)) ws.local[key] = l = new List<Matrix4x4>();
        l.Add(Matrix4x4.TRS(centre, rot, scale));
    }

    int ColourKey(Color c, bool site)
    {
        int key = (Mathf.RoundToInt(c.r * 31) << 11) | (Mathf.RoundToInt(c.g * 31) << 6) | (Mathf.RoundToInt(c.b * 31) << 1) | (site ? 1 : 0);
        if (!mats.ContainsKey(key))
        {
            var sh = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            var m = new Material(sh) { enableInstancing = true, name = "SurfaceBlock" };
            m.color = c;
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.25f);
            if (site && m.HasProperty("_EmissionColor")) { m.EnableKeyword("_EMISSION"); m.SetColor("_EmissionColor", c * 0.15f); }
            mats[key] = m;
        }
        return key;
    }

    int nearBuilds;

    static void Draw(RenderParams rp, Mesh mesh, List<Matrix4x4> list)
    {
        for (int start = 0; start < list.Count; start += 1023)
            Graphics.RenderMeshInstanced(rp, mesh, 0, list, Mathf.Min(1023, list.Count - start), start);
    }

    void LateUpdate()
    {
        var cam = Camera.main;
        if (cam == null || cube == null) return;
        nearBuilds = 0;
        float lodK = Mathf.Max(0.3f, GraphicsQuality.D.lodDistance);
        for (int g = 0; g < GlobeSurface.All.Count; g++)
        {
            var globe = GlobeSurface.All[g];
            if (globe == null || globe.Body == null || globe.Body.surface == null) continue;
            var b = globe.Body;
            var r = globe.GetComponent<Renderer>();
            if (r == null || !r.isVisible || !r.enabled) continue;
            // LOD: only when a cell is big enough on screen to be worth a block.
            float dist = Mathf.Max(1e-4f, Vector3.Distance(cam.transform.position, globe.transform.position) - globe.transform.lossyScale.x * 0.5f);
            float pxPerUnit = cam.pixelHeight / (2f * dist * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad));
            if (globe.CellSizeWorld * pxPerUnit * lodK < MinCellPx) continue;
            if (SurfaceBuildManager.On(b) == null && SurfaceBuildQueue.Peek(b) == null) continue;

            if (!worlds.TryGetValue(b, out var ws)) worlds[b] = ws = new WorldSet();
            long sig = Signature(b);
            if (sig != ws.sig) { ws.sig = sig; Rebuild(b, ws); }

            // Drawn in the main camera's render frame (RenderOrigin): the landed world sits at the origin
            // there, so its buildings' matrices carry no large translation and do not jitter.
            Matrix4x4 l2w = RenderOrigin.ToRender(globe.transform.localToWorldMatrix);
            if (UseModels)
            {
                UpdateProps(globe, b, ws);
                var mrp = new RenderParams(BuildingModels.Material) { shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false, matProps = ws.mpb };
                Vector3 camPos = cam.transform.position, gc = globe.transform.position;
                float gr = Mathf.Max(1e-4f, globe.transform.lossyScale.x * 0.5f);
                float cellW = globe.CellSizeWorld;
                float pxK = cam.pixelHeight / (2f * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad)) * lodK;
                float nearDist = cellW * pxK / NearCellPx;        // closer than this: the full model
                float horizon = -0.6f * cellW * gr;               // dot(up * r, toCam) below this: over the horizon
                foreach (var kv in ws.models)
                {
                    var b2 = kv.Value;
                    var list = b2.local;
                    if (list.Count == 0 || kv.Key == null) continue;
                    scratch.Clear(); nearScratch.Clear();
                    for (int i = 0; i < list.Count; i++)
                    {
                        var w = l2w * list[i];
                        Vector3 pos = new Vector3(w.m03, w.m13, w.m23);
                        Vector3 toCam = camPos - pos;
                        if (Vector3.Dot(pos - gc, toCam) < horizon) continue;
                        if (toCam.sqrMagnitude < nearDist * nearDist) nearScratch.Add(w); else scratch.Add(w);
                    }
                    if (nearScratch.Count > 0 && b2.near == null && !b2.nearTried && nearBuilds < NearBuildsPerFrame)
                    {
                        b2.nearTried = true; nearBuilds++;
                        b2.near = BuildingModels.Get(b2.type, b2.level, b2.variant, b2.role, false, b2.ruin, true).mesh;
                        BuildingModels.LogBuildReport("near LOD " + b.name);
                    }
                    if (nearScratch.Count > 0 && b2.near == null) { scratch.AddRange(nearScratch); nearScratch.Clear(); }
                    Draw(mrp, kv.Key, scratch);
                    if (nearScratch.Count > 0) Draw(mrp, b2.near, nearScratch);
                }
                continue;
            }
            foreach (var kv in ws.local)
            {
                var list = kv.Value;
                if (list.Count == 0) continue;
                scratch.Clear();
                for (int i = 0; i < list.Count; i++) scratch.Add(l2w * list[i]);
                var rp = new RenderParams(mats[kv.Key]) { shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false };
                for (int start = 0; start < scratch.Count; start += 1023)
                    Graphics.RenderMeshInstanced(rp, cube, 0, scratch, Mathf.Min(1023, scratch.Count - start), start);
            }
        }
    }
}
