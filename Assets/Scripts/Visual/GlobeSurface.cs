using System.Collections.Generic;
using UnityEngine;

/// THE SURFACE, DRAWN ON THE GLOBE (2026-12-17, docs/sphere-surface-spec.md stages 4-8).
///
/// Lives on every world's sphere (PlanetAppearance.Apply installs it). It puts the world's surface
/// grid onto the ball with Resources/Shaders/PlanetSurface.shader, and runs the globe's level of detail:
///   - MESH: Unity's 768-triangle sphere far away, a 64-segment sphere in the middle distance, and the
///     quality setting's segment count up close (GraphicsQuality.D.sphereSegments).
///   - GRID: lines fade in as a cell grows past a few pixels on screen (GraphicsQuality surfaceGridDetail),
///     and the shader itself softens sub-pixel cells into a filtered map so the world still shows its
///     biome regions from orbit.
///   - LIGHT: the system's star position, every frame (the shader lights like the atmosphere shell).
///
/// The surface tools draw through it:
///   - SetLens(colours): one tint per cell (the overlay "lens").
///   - Marks: placement footprints and selections, per cell.
///   - SetHover(cell, valid): the cell under the cursor.
///   - Pick(ray): which world and which cell a screen ray hits.
///
/// All per-cell textures are one texel per cell in SphereGrid's layout: on lat/long x = longitude,
/// y = latitude from the south; on a cube-sphere the 3 x 2 face atlas. The shader is told which
/// (_GridLayout) and works the cell out from the direction either way.
[DisallowMultipleComponent]
public class GlobeSurface : MonoBehaviour
{
    public const string ShaderName = "Planet/Surface";
    static Shader shader;
    static bool shaderLooked;

    public CelestialBody Body { get; private set; }

    Renderer rend;
    MeshFilter filter;
    Mesh originalMesh;
    int meshLevel = -1;
    Texture2D splitTex, lensTex, markTex, reliefTex;
    int litBuildings = -1;   // placedBuildings.Count the night lights were last drawn for
    Color32[] markPx;
    bool marksDirty, splitsDirty;
    int w, h;
    bool forcedGrid;

    /// Every live globe, for picking.
    public static readonly List<GlobeSurface> All = new List<GlobeSurface>();

    /// Set by the surface view while it is open: grid lines at full strength on this body whatever the
    /// quality setting (you cannot build on a grid you cannot see).
    public static CelestialBody GridForcedOn;

    static Shader GetShader()
    {
        if (!shaderLooked) { shaderLooked = true; shader = Shader.Find(ShaderName); }
        return shader;
    }

    /// Put the surface shader on this globe's material and (re)build the grid textures. Returns false
    /// (and leaves URP/Lit in place) if the shader is missing or the body has no grid.
    public static Material Install(CelestialBody body, GameObject go, Material m)
    {
        if (body == null || go == null || m == null || body.surface == null) return m;
        var sh = GetShader();
        if (sh == null || !sh.isSupported) return m;
        if (m.shader != sh)
        {
            // A FRESH material rather than swapping the shader on URP/Lit's: a swapped material keeps
            // Lit's keyword state, which the Editor asserts on ("incompatible keyword space").
            var rend = go.GetComponent<Renderer>();
            var nm = new Material(sh) { name = "GlobeSurface" };
            if (m.mainTexture != null) nm.mainTexture = m.mainTexture;
            if (rend != null) rend.material = nm;   // the setter marks it as this renderer's own instance
            Object.Destroy(m);
            m = nm;
        }
        var gs = go.GetComponent<GlobeSurface>();
        if (gs == null) gs = go.AddComponent<GlobeSurface>();
        gs.Bind(body, m);
        return m;
    }

    public static GlobeSurface Of(CelestialBody b)
    {
        if (b == null || b.visualObject == null) return null;
        if (b.visualObject.TryGetComponent<GlobeSurface>(out var g)) return g;
        // A revealed world whose face was left until it is seen (BodyFog.DeferFace): build it now, since
        // whoever is asking needs the globe (landing, the surface tools).
        return BodyFog.EnsureFace(b) && b.visualObject.TryGetComponent<GlobeSurface>(out g) ? g : null;
    }

    void Bind(CelestialBody body, Material m)
    {
        Body = body;
        rend = GetComponent<Renderer>();
        filter = GetComponent<MeshFilter>();
        if (filter != null && originalMesh == null) originalMesh = filter.sharedMesh;
        var s = body.surface;
        bool resized = s.width != w || s.height != h;
        w = s.width; h = s.height;
        if (resized)
        {
            Free();
            markPx = null;
            // CUT CORNERS (2026-12-18): 2 x 2 texels per cell, one per corner (x = 2 cx + east, y = 2 cy +
            // north). rgb = the cut corner's colour, a = 255 when the corner is cut. sRGB like _BaseMap
            // (BuildGrid's texture), so a cut comes out the same colour as a whole cell of that terrain.
            splitTex = NewTex("GlobeSplits", TextureFormat.RGBA32, false, 2);
            // RELIEF (2026-12-18): R = ground height, G = water, B = city lights, A = water depth. Bilinear, so the shader
            // can take a smooth slope from it (bump shading) and a soft coastline.
            reliefTex = NewTex("GlobeRelief", TextureFormat.RGBA32);
            reliefTex.filterMode = FilterMode.Bilinear;
        }
        mat = m;
        RebuildSplits();   // rebuilds the relief too
        m.SetTexture("_SplitTex", splitTex);
        // LAZY (2026-12-18): the lens and mark maps are made the first time a lens or a mark is drawn on
        // this world; until then the shader reads one clear texel, which draws exactly what an all-clear
        // map did. Most worlds never get either, and each was a w x h texture (a CPU and a GPU copy).
        m.SetTexture("_OverlayTex", lensTex != null ? lensTex : Clear());
        m.SetTexture("_MarkTex", markTex != null ? markTex : Clear());
        m.SetTexture("_ReliefTex", reliefTex);
        m.SetFloat("_Relief", ReliefFor(body));
        m.SetVector("_GridSize", new Vector4(w, h, SphereGrid.CapRows(s), 0));   // no caps on a cube
        m.SetFloat("_GridLayout", SphereGrid.IsCube(w, h) ? 1f : 0f);
        m.SetFloat("_Splits", 1f);
        m.SetFloat("_GridAlpha", 0f);
        m.SetVector("_Hover", Vector4.zero);
        if (body.type == CelestialBodyType.OceanPlanet) m.SetFloat("_Smoothness", 0.5f);
        // Swell along the world's prevailing wind, as on its battlefields (2026-12-18, BattlefieldOcean).
        m.SetVector("_Swell", BattlefieldOcean.GlobeSwell(body));
        meshLevel = -1;
    }

    Texture2D NewTex(string name, TextureFormat fmt, bool linear = true, int scale = 1)
        => new Texture2D(w * scale, h * scale, fmt, false, linear)
        {
            name = name,
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp,
        };

    Material mat;   // the material Bind dressed (the lazy lens/mark maps are set on it)
    static Texture2D clearTex;

    /// The material on the globe now (what LateUpdate drives), else the one Bind dressed.
    Material LiveMaterial => rend != null && rend.sharedMaterial != null ? rend.sharedMaterial : mat;

    /// One fully transparent texel: what an unused lens or mark map reads as.
    static Texture2D Clear()
    {
        if (clearTex != null) return clearTex;
        clearTex = new Texture2D(1, 1, TextureFormat.RGBA32, false, true)
        {
            name = "GlobeClear", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp,
        };
        clearTex.SetPixel(0, 0, new Color(0f, 0f, 0f, 0f));
        clearTex.Apply(false, true);
        return clearTex;
    }

    Texture2D EnsureLens()
    {
        if (lensTex == null && w > 0 && h > 0)
        {
            lensTex = NewTex("GlobeLens", TextureFormat.RGBA32);
            var lm = LiveMaterial; if (lm != null) lm.SetTexture("_OverlayTex", lensTex);
        }
        return lensTex;
    }

    Texture2D EnsureMarks()
    {
        if (markTex == null && w > 0 && h > 0)
        {
            markTex = NewTex("GlobeMarks", TextureFormat.RGBA32);
            var lm = LiveMaterial; if (lm != null) lm.SetTexture("_MarkTex", markTex);
        }
        return markTex;
    }

    void OnEnable() { if (!All.Contains(this)) All.Add(this); }
    void OnDisable() { All.Remove(this); }
    void OnDestroy()
    {
        All.Remove(this);
        Free();
        if (reliefMesh != null) { Destroy(reliefMesh); reliefMesh = null; }
        if (filter != null && originalMesh != null) filter.sharedMesh = originalMesh;
    }

    void Free()
    {
        if (splitTex != null) Destroy(splitTex);
        if (lensTex != null) Destroy(lensTex);
        if (markTex != null) Destroy(markTex);
        if (reliefTex != null) Destroy(reliefTex);
        splitTex = lensTex = markTex = reliefTex = null;
    }

    // ---- splits ---------------------------------------------------------------------------------

    /// The world's terrain changed: re-derive the cut corners next frame.
    public static void TerrainChanged(CelestialBody b)
    {
        var g = Of(b);
        if (g != null) { g.splitsDirty = true; g.reliefSig = long.MinValue; }
    }

    /// How strongly a world's relief shades: rugged airless rock the most, oceans and giants not at all.
    static float ReliefFor(CelestialBody b) => b.type switch
    {
        CelestialBodyType.GasGiant => 0f,
        CelestialBodyType.OceanPlanet => 0.6f,
        CelestialBodyType.Asteroid => 0.8f,
        CelestialBodyType.Moon or CelestialBodyType.BarrenPlanet => 1.3f,
        _ => 1f,
    };

    /// R = height (water held at the shore's level, so coasts don't shade as cliffs), G = water,
    /// B = city lights (urban structures, seen on the night side).
    void RebuildRelief()
    {
        var s = Body != null ? Body.surface : null;
        if (s == null || reliefTex == null || s.width != w || s.height != h) return;
        float sea = 1f;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                var t = s.tiles[x, y];
                if (t != null && !PlanetTerrainGenerator.IsWater(t.type)) sea = Mathf.Min(sea, t.elevation);
            }
        if (sea >= 1f) sea = 0.5f;
        var px = new Color32[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                var t = s.tiles[x, y];
                if (t == null) continue;
                bool water = PlanetTerrainGenerator.IsWater(t.type);
                float e = water ? sea : Mathf.Max(t.elevation, sea);
                // A = water depth below the shoreline (shader: depth colour, waves, shore foam).
                byte depth = water ? (byte)(Mathf.Clamp01((sea - t.elevation) / 0.22f) * 230f + 25f) : (byte)0;
                px[y * w + x] = new Color32((byte)(Mathf.Clamp01(e) * 255f), (byte)(water ? 255 : 0), 0, depth);
            }
        var list = Body.placedBuildings;
        if (list != null)
            foreach (var pb in list)
            {
                var ty = pb.Type;
                int glow = ty == SurfaceBuildingType.City || ty == SurfaceBuildingType.PlanetCapitol ? 255
                         : ty == SurfaceBuildingType.Town ? 190 : ty == SurfaceBuildingType.Settlement ? 120 : 60;
                foreach (var c in SurfaceBuildingDatabase.Footprint(pb))
                    if (SphereGrid.Valid(s, c.x, c.y)) { var q = px[c.y * w + c.x]; q.b = (byte)Mathf.Max(q.b, glow); px[c.y * w + c.x] = q; }
            }
        litBuildings = list != null ? list.Count : 0;
        reliefTex.SetPixels32(px);
        reliefTex.Apply(false);
    }

    void RebuildSplits()
    {
        splitsDirty = false;
        RebuildRelief();
        var s = Body != null ? Body.surface : null;
        if (s == null || splitTex == null || s.width != w || s.height != h) return;
        // Per corner (SphereGrid "CUT CORNERS"): the colour the cut shows is the mean of the two cells
        // across the corner's edges (both of the cut's type), found through SphereGrid.CornerCells so a
        // corner on a cube seam reads the right cells on the next faces.
        int tw = w * 2;
        var px = new Color32[tw * h * 2];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                var t = s.tiles[x, y];
                if (t == null || t.cuts == 0) continue;
                for (int c = 0; c < 4; c++)
                {
                    if ((t.cuts & (1 << c)) == 0) continue;
                    Color32 col;
                    if (SphereGrid.CornerCells(w, h, x, y, c, out var a, out var b, out _, out _))
                    {
                        Color32 ca = SurfaceTextureRenderer.GridColor32(Body, s.tiles[a.x, a.y], a.x, a.y);
                        Color32 cb = SurfaceTextureRenderer.GridColor32(Body, s.tiles[b.x, b.y], b.x, b.y);
                        col = new Color32((byte)((ca.r + cb.r + 1) >> 1), (byte)((ca.g + cb.g + 1) >> 1), (byte)((ca.b + cb.b + 1) >> 1), 255);
                    }
                    else { col = SurfaceTextureRenderer.GridColor32(Body, t, x, y); col.a = 255; }
                    px[(y * 2 + (c >> 1)) * tw + x * 2 + (c & 1)] = col;
                }
            }
        splitTex.SetPixels32(px);
        splitTex.Apply(false);
    }

    // ---- lens, marks, hover ---------------------------------------------------------------------

    /// One tint per cell (index y * W + x), alpha = strength. Null clears the lens.
    public void SetLens(Color32[] perCell)
    {
        if (w <= 0 || h <= 0) return;
        // Clearing a lens that was never drawn: nothing to do (the shader already reads it as clear).
        if (lensTex == null && (perCell == null || perCell.Length != w * h)) return;
        if (EnsureLens() == null) return;
        if (perCell == null || perCell.Length != w * h) perCell = new Color32[w * h];
        lensTex.SetPixels32(perCell);
        lensTex.Apply(false);
    }

    public void ClearMarks()
    {
        if (markPx == null) return;
        System.Array.Clear(markPx, 0, markPx.Length);
        marksDirty = true;
    }

    public void Mark(int x, int y, Color32 c)
    {
        if (w <= 0 || h <= 0) return;
        if (markPx == null) markPx = new Color32[w * h];
        if (y < 0 || y >= h) return;
        x = SphereGrid.WrapX(w, h, x);   // lat/long wraps; a cube cell off the atlas is just dropped
        if (x < 0 || x >= w) return;
        markPx[y * w + x] = c;
        marksDirty = true;
    }

    public void SetHover(Vector2Int cell, bool show, bool valid)
    {
        if (rend == null) return;
        rend.sharedMaterial.SetVector("_Hover", new Vector4(cell.x, cell.y, show ? 1 : 0, valid ? 1 : 0));
    }

    /// The world and cell under a screen ray. Uses the globe's real sphere (centre and radius), so it
    /// needs no collider and works on any world, at any zoom.
    public static bool Pick(Ray ray, out GlobeSurface globe, out Vector2Int cell, out Vector3 hitWorld)
    {
        globe = null; cell = default; hitWorld = default;
        float best = float.MaxValue;
        for (int i = 0; i < All.Count; i++)
        {
            var g = All[i];
            if (g == null || g.Body == null || g.Body.surface == null || g.rend == null || !g.rend.isVisible) continue;
            Vector3 c = g.transform.position;
            float r = g.transform.lossyScale.x * 0.5f;
            if (!RaySphere(ray, c, r, out float t) || t >= best) continue;
            best = t;
            globe = g;
            hitWorld = ray.GetPoint(t);
        }
        if (globe == null) return false;
        Vector3 local = globe.transform.InverseTransformPoint(hitWorld);
        cell = SphereGrid.CellAt(globe.Body.surface, local);
        return true;
    }

    public static bool RaySphere(Ray ray, Vector3 c, float r, out float t)
    {
        Vector3 oc = ray.origin - c;
        float b = Vector3.Dot(oc, ray.direction);
        float cc = oc.sqrMagnitude - r * r;
        float disc = b * b - cc;
        t = 0f;
        if (disc < 0f) return false;
        float sq = Mathf.Sqrt(disc);
        t = -b - sq;
        if (t < 0f) t = -b + sq;
        return t >= 0f;
    }

    /// World position of a cell centre on the globe's surface (plus `lift` in world units). Stands on the
    /// terrain relief while it is shown.
    public Vector3 CellWorld(int x, int y, float lift = 0f)
    {
        Vector3 dir = SphereGrid.CellDir(Body.surface, x, y);
        float r = transform.lossyScale.x * 0.5f;
        return transform.position + transform.rotation * dir * (r + lift + CellRise(Body, x, y) * transform.lossyScale.x);
    }

    /// World-space up (surface normal) at a cell.
    public Vector3 CellUp(int x, int y) => transform.rotation * SphereGrid.CellDir(Body.surface, x, y);

    /// World-space size of one cell: at the equator on lat/long (pi D / W), across a face's middle on a
    /// cube (pi D / 4N). Radius / cells-per-radian either way.
    public float CellSizeWorld => w > 0 ? transform.lossyScale.x * 0.5f / SphereGrid.CellsPerRadian(w, h) : 0f;

    /// A cell's local frame on the globe (body-local, unit vectors): up = the ground normal, east and
    /// north = the cell's own +x and +y (on a cube its face's U and V axes, on lat/long true east and
    /// north). Shared by everything that stands or steers on a cell (buildings, the surface camera).
    public static void CellFrame(int w, int h, int x, int y, out Vector3 up, out Vector3 east, out Vector3 north)
    {
        up = SphereGrid.CellDir(w, h, x, y);
        if (SphereGrid.IsCube(w, h))
        {
            // The direction the cell's +x runs, from its west edge to its east edge midpoint.
            Vector3 e = SphereGrid.PointDir(w, h, x + 1f, y + 0.5f, x, y) - SphereGrid.PointDir(w, h, x, y + 0.5f, x, y);
            east = (e - up * Vector3.Dot(e, up)).normalized;
        }
        else
        {
            east = Vector3.Cross(up, Vector3.up);
            if (east.sqrMagnitude < 1e-8f) east = Vector3.right;
            east.Normalize();
        }
        north = Vector3.Cross(east, up).normalized;
    }


    // ---- terrain relief (GlobeRelief.cs; docs/surface-view.md "Terrain relief") ---------------------

    Mesh reliefMesh;
    ReliefField reliefShown;        // the field the drawn relief mesh was built from (null = smooth sphere)
    System.Threading.Tasks.Task<GlobeRelief.Result> reliefJob;
    long reliefSig = long.MinValue, reliefJobSig;
    int reliefSeg;
    float reliefCheckAt;
    int reliefVersion;
    static readonly int DisplacedId = Shader.PropertyToID("_Displaced");

    /// Changes whenever the drawn ground height changes (relief on/off/rebuilt): things standing on the
    /// globe (SurfaceBuildings3D, GlobeTraffic) re-place themselves when it does.
    public static int ReliefVersion(CelestialBody b)
    {
        var g = b != null && b.visualObject != null && b.visualObject.TryGetComponent<GlobeSurface>(out var gs) ? gs : null;
        return g != null ? g.reliefVersion : 0;
    }

    static ReliefField ShownField(CelestialBody b)
        => b != null && b.visualObject != null && b.visualObject.TryGetComponent<GlobeSurface>(out var g) ? g.reliefShown : null;

    /// Ground height above the sea sphere at a body-local direction, in MESH units (globe radius 0.5). 0
    /// while the relief is not shown (orbit view, giants, asteroids).
    public static float GroundRise(CelestialBody b, Vector3 dirLocal)
    {
        var F = ShownField(b);
        if (F == null || dirLocal.sqrMagnitude < 1e-12f) return 0f;
        return F.Height(dirLocal.normalized) * F.unit;
    }

    /// Ground height at a cell's centre in mesh units: a building's pad (it is flattened to exactly this).
    public static float CellRise(CelestialBody b, int x, int y)
    {
        var F = ShownField(b);
        if (F == null || x < 0 || y < 0 || x >= F.w || y >= F.h) return 0f;
        return F.HeightIn(x, y, 0.5f, 0.5f, SphereGrid.CellDir(F.w, F.h, x, y)) * F.unit;
    }

    /// The highest ground can stand on this world while the relief is shown, in mesh units.
    public static float MaxRise(CelestialBody b)
    {
        var F = ShownField(b);
        return F != null ? F.maxCells * F.unit : 0f;
    }

    /// Ray against the drawn ground in MESH space (radius 0.5 at the origin, the world's own rotation): the
    /// same frame SurfaceCamera.PickLocal works in. Falls back to the plain sphere with no relief. FOR THE
    /// CAMERA OWNER: PickLocal should call this instead of RaySphere so a cell on a hillside is picked
    /// where it is drawn (parallax up to ~1 cell on the tallest peaks at full tilt otherwise).
    public static bool RayGround(CelestialBody b, Vector3 originLocal, Vector3 dirLocal, out Vector3 hitLocal)
        => GlobeRelief.Ray(ShownField(b), originLocal, dirLocal.normalized, out hitLocal);

    /// Keep the relief mesh in step: wanted only while the surface camera is on this world.
    void TickRelief(Material m)
    {
        bool want = SurfaceCamera.Active && SurfaceCamera.Body == Body && GlobeRelief.Wants(Body)
                    && !SurfaceGridPreview.Showing(Body) && !TryGetComponent<TerrainMorph>(out _)
                    && Body.surface != null && Body.surface.width == w && Body.surface.height == h;
        if (!want)
        {
            if (reliefShown != null || reliefMesh != null)
            {
                reliefShown = null;
                reliefVersion++;
                if (filter != null && filter.sharedMesh == reliefMesh) filter.sharedMesh = SphereMesh(64);
                if (reliefMesh != null) { Destroy(reliefMesh); reliefMesh = null; }
                meshLevel = -1;   // back to the LOD spheres (the next visible frame picks the level)
            }
            reliefJob = null;
            reliefSig = long.MinValue;
            if (m != null) m.SetFloat(DisplacedId, 0f);
            return;
        }

        // A finished job: swap its mesh in.
        if (reliefJob != null && reliefJob.IsCompleted)
        {
            var r = reliefJob.Status == System.Threading.Tasks.TaskStatus.RanToCompletion ? reliefJob.Result : null;
            reliefJob = null;
            if (r == null || r.error != null) Debug.LogWarning("GlobeRelief: build failed on " + Body.name + ": " + (r != null ? r.error : "task faulted"));
            else if (r.field.w == w && r.field.h == h)
            {
                reliefMesh = GlobeRelief.ToMesh(r, reliefMesh);
                reliefShown = r.field;
                reliefVersion++;
                if (filter != null) filter.sharedMesh = reliefMesh;
                meshLevel = 99;
            }
        }

        // What it depends on changed (a building placed, terrain repainted, quality): rebuild in the background.
        float now = Time.unscaledTime;
        if (reliefJob == null && now >= reliefCheckAt)
        {
            reliefCheckAt = now + 0.5f;
            int seg = GlobeRelief.SegmentsPerCell();
            long sig = GlobeRelief.Signature(Body) * 31 + seg;
            if (sig != reliefSig || seg != reliefSeg)
            {
                reliefSig = sig; reliefSeg = seg;
                var inp = GlobeRelief.Capture(Body, seg);
                reliefJob = System.Threading.Tasks.Task.Run(() => GlobeRelief.Build(inp));
            }
        }
        if (reliefShown != null && filter != null && filter.sharedMesh != reliefMesh) filter.sharedMesh = reliefMesh;
        if (m != null) m.SetFloat(DisplacedId, reliefShown != null ? 1f : 0f);
    }

    // ---- per frame: light, LOD ------------------------------------------------------------------

    static readonly int AmbientId = Shader.PropertyToID("_Ambient");
    static readonly int Time2Id = Shader.PropertyToID("_Time2");
    static readonly int SplitsId = Shader.PropertyToID("_Splits");
    static readonly int GridAlphaId = Shader.PropertyToID("_GridAlpha");
    /// From orbit the night side is near black (2026-12-18): starlight and a little skyglow only.
    public const float OrbitAmbient = 0.03f;

    void LateUpdate()
    {
        if (rend == null || Body == null) return;
        if (splitsDirty) RebuildSplits();
        else if (Body.placedBuildings != null && Body.placedBuildings.Count != litBuildings) RebuildRelief();
        if (marksDirty && markPx != null && EnsureMarks() != null) { marksDirty = false; markTex.SetPixels32(markPx); markTex.Apply(false); }
        TickRelief(rend.sharedMaterial != null && rend.sharedMaterial.shader == GetShader() ? rend.sharedMaterial : null);
        if (!rend.isVisible) return;
        var cam = Camera.main;
        if (cam == null) return;
        var m = rend.sharedMaterial;
        if (m == null || m.shader != shader) return;

        PlanetAppearance.SetRimSun(m, Body, transform);
        SetRingShadow(m);
        // Landed on the surface the player is building, not admiring a terminator: lift the night side
        // enough to read terrain and buildings. From orbit the planet keeps its real day/night look.
        float fill = SurfaceCamera.Active && SurfaceCamera.Body == Body ? Mathf.Lerp(0.42f, 0.16f, Mathf.InverseLerp(0.3f, 1.6f, SurfaceCamera.Altitude)) : OrbitAmbient;
        m.SetFloat(AmbientId, fill);
        m.SetFloat(Time2Id, Time.unscaledTime);
        // While the genesis morph owns _BaseMap its colours are not the grid's: no cut corners.
        // (TryGetComponent: no allocation for the usual "none", which GetComponent makes in the Editor.)
        m.SetFloat(SplitsId, TryGetComponent<TerrainMorph>(out _) ? 0f : 1f);

        // How big the world and one of its cells are on screen.
        float diameter = transform.lossyScale.x;
        float dist = Mathf.Max(0.0001f, Vector3.Distance(cam.transform.position, transform.position) - diameter * 0.5f);
        float pxPerUnit = cam.pixelHeight / (2f * dist * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad));
        float radiusPx = diameter * 0.5f * pxPerUnit;
        float cellPx = CellSizeWorld * pxPerUnit;

        var q = GraphicsQuality.D;
        float grid;
        if (GridForcedOn == Body) grid = 1f;
        else if (q.surfaceGridDetail <= 0 || Body.type == CelestialBodyType.GasGiant) grid = 0f;
        else if (q.surfaceGridDetail == 1) grid = Mathf.SmoothStep(0f, 0.8f, Mathf.InverseLerp(14f, 30f, cellPx));
        else grid = Mathf.SmoothStep(0f, 0.8f, Mathf.InverseLerp(6f, 18f, cellPx));
        m.SetFloat(GridAlphaId, grid);

        // Mesh LOD by on-screen radius, scaled by the quality's LOD distance.
        float lodR = radiusPx / Mathf.Max(0.3f, q.lodDistance);
        int level = lodR < 70f ? 0 : lodR < 350f ? 1 : 2;
        if (reliefShown == null && level != meshLevel && filter != null)   // (the relief mesh, TickRelief, owns it while up)
        {
            meshLevel = level;
            // Asteroids keep their own rock shape at every level (AsteroidMesh); round worlds use the
            // smooth globe sphere even far out: the prefab's 24-segment sphere showed facets on the limb.
            filter.sharedMesh = AsteroidMesh.IsAsteroid(Body) ? AsteroidMesh.For(Body, level)
                : SphereMesh(level == 0 ? 40 : level == 1 ? 64 : Mathf.Max(64, q.sphereSegments));
        }
    }


    // ---- ring shadow (2026-12-19) -------------------------------------------------------------------

    static readonly int RingNId = Shader.PropertyToID("_RingN");
    static readonly int RingRId = Shader.PropertyToID("_RingR");
    static readonly int RingTexId = Shader.PropertyToID("_RingTex");

    /// A ringed world: the ring's plane, its edges (world units from the centre) and its density strip,
    /// for the shader's ring shadow (a ray from the ground toward the star, against the ring plane).
    void SetRingShadow(Material m)
    {
        if (RingVisual.ShadowFor(Body, out Vector3 n, out float inner, out float outer, out Texture tex))
        {
            m.SetVector(RingNId, new Vector4(n.x, n.y, n.z, 1f));
            m.SetVector(RingRId, new Vector4(inner, outer, RingVisual.ShadowStrength, 0f));
            m.SetTexture(RingTexId, tex);
        }
        else m.SetVector(RingNId, Vector4.zero);
    }

    // ---- shared UV-sphere meshes, radius 0.5 like Unity's primitive --------------------------------

    static readonly Dictionary<int, Mesh> meshes = new Dictionary<int, Mesh>();

    public static Mesh SphereMesh(int segments)
    {
        segments = Mathf.Clamp(segments, 16, 256);
        if (meshes.TryGetValue(segments, out var cached) && cached != null) return cached;
        int rings = segments / 2;
        var verts = new Vector3[(segments + 1) * (rings + 1)];
        var norms = new Vector3[verts.Length];
        var uvs = new Vector2[verts.Length];
        int k = 0;
        for (int r = 0; r <= rings; r++)
        {
            float v = (float)r / rings;
            for (int s = 0; s <= segments; s++)
            {
                float u = (float)s / segments;
                Vector3 d = SphereNoise.Dir(u, v);
                verts[k] = d * 0.5f; norms[k] = d; uvs[k] = new Vector2(u, v);
                k++;
            }
        }
        var tris = new int[segments * rings * 6];
        int t = 0;
        for (int r = 0; r < rings; r++)
            for (int s = 0; s < segments; s++)
            {
                int a = r * (segments + 1) + s, b = a + segments + 1;
                // Outward-facing: Unity treats Cross(v1 - v0, v2 - v0) as the front normal. Longitude runs
                // toward +z and latitude toward +y here, so (a, b, a+1) points out. The reverse order
                // draws the inside of the far hemisphere, with the near side culled.
                tris[t++] = a; tris[t++] = b; tris[t++] = a + 1;
                tris[t++] = a + 1; tris[t++] = b; tris[t++] = b + 1;
            }
        var mesh = new Mesh { name = "GlobeSphere" + segments };
        if (verts.Length > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        mesh.vertices = verts; mesh.normals = norms; mesh.uv = uvs; mesh.triangles = tris;
        mesh.RecalculateBounds();
        meshes[segments] = mesh;
        return mesh;
    }
}
