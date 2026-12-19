using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

// ============================================================================================
// BUILDING THUMBNAILS — a small 3D portrait of every structure, for the build cards (2026-12-19)
//
// One 96x96 Texture2D per (building type, level, species, owner colour): the ACTUAL BuildingModels models
// (the full LOD the surface camera shows close in, on their category apron), laid out in the type's real
// footprint (anchor and fill cells in place, each cell's variant and turn picked exactly as the globe
// picks them), seen from a fixed three-quarter view above, framed to the models' bounds, transparent round
// the outside with a soft dark halo so it reads on any card colour.
//
// WHERE THEY SHOW. The 3D surface view's Build cards (SurfaceToolsUI.CardPicture: the thumbnail fills the
// category-framed slot; the coloured square with its footprint stays until the picture is ready) and the
// selected building in its World tab. The classic 2D tray keeps BuildingArt's pixel art (real art exists
// there); thumbnails only replace coloured-square fallbacks.
//
// HOW IT IS MADE. Like ShipThumbnails (same studio rules), lazily and a little at a time:
//   * Get() returns the finished texture, or queues the key and returns null (callers keep their fallback);
//   * BuildThumbRunner (one hidden GameObject) works the queue in LateUpdate: building the job's models
//     one BuildingModels.Get at a time (a cold model is a few ms; the library caches it for the session),
//     then — once all of a job's meshes exist — renders it: a stage 40,000 units below the galaxy is
//     ACTIVATED, an orthographic camera that sees only layer 30 renders it (Camera.Render; URP renders a
//     disabled camera on demand), one ReadPixels, and the stage is DEACTIVATED again. The stage is only
//     active inside that call, so the main camera never sees it, and the main camera's RenderOrigin
//     shift (which only happens inside the MAIN camera's render) never touches it.
//   * at most MaxRendersPerFrame captures and BudgetSeconds of work a frame (the first step always runs).
//
// LIGHTING without touching the scene: the building shader's GLOBE mode is used (per-renderer property
// block: _GlobeCentre far below the stage, _SunPos far off in a fixed camera-relative direction), so the
// light is the shader's own studio sun — not the scene's main light, not its night — and every thumbnail
// is lit the same wherever and whenever it is made. RenderSettings.fog is switched off for the one
// Render() call and put straight back. Nothing else global is changed.
//
// Transparency: as ShipThumbnails — if URP drops the clear alpha, each capture renders on black and on
// white and recovers alpha from the difference.
//
// Dev: BuildThumbs.Sheet() renders every type at levels 1-3 synchronously into one contact-sheet PNG under
// Screenshots/ (with a .txt index), also a Sandbox button.
// ============================================================================================
public static class BuildThumbs
{
    public const int Size = 96;

    internal struct Req
    {
        public SurfaceBuildingType type;
        public int level, species;
        public Color tint;
    }

    static readonly Dictionary<long, Texture2D> done = new Dictionary<long, Texture2D>();
    static readonly Dictionary<long, Req> waiting = new Dictionary<long, Req>();
    static readonly Queue<long> queue = new Queue<long>();
    /// Keys whose render failed (no model, an exception): not retried until Clear(), callers keep their fallback.
    static readonly HashSet<long> failed = new HashSet<long>();
    static BuildThumbRunner runner;

    /// How many thumbnails are waiting to be made.
    public static int Pending => queue.Count;

    /// The player's owner colour as the building shader wants it (a = tint strength), as the globe draws it.
    public static Color PlayerTint()
    {
        var p = FactionManager.Player;
        if (p == null) return new Color(1f, 1f, 1f, 0f);
        var c = p.color; c.a = 0.85f;
        return c;
    }

    public static int PlayerSpecies => SpeciesManager.CurrentIndex;

    static long Key(SurfaceBuildingType t, int level, int species, Color tint)
    {
        int r = Mathf.RoundToInt(Mathf.Clamp01(tint.r) * 63f), g = Mathf.RoundToInt(Mathf.Clamp01(tint.g) * 63f);
        int b = Mathf.RoundToInt(Mathf.Clamp01(tint.b) * 63f), a = Mathf.RoundToInt(Mathf.Clamp01(tint.a) * 15f);
        long col = ((long)r << 22) | ((long)g << 16) | ((long)b << 10) | ((long)a << 6);
        return ((long)(int)t << 40) | ((long)Mathf.Clamp(level, 1, 3) << 36) | ((long)(species & 255) << 28) | col;
    }

    /// The player's thumbnail of `t` at `level` (a new building is level 1), or null while it is being made.
    public static Texture2D Get(SurfaceBuildingType t, int level = 1) => Get(t, level, PlayerSpecies, PlayerTint(), out _);

    /// The thumbnail for this type, level, species and owner colour (a = tint strength, 0 = none). Null
    /// (and `ready` false) while it is queued; it appears within a few frames.
    public static Texture2D Get(SurfaceBuildingType t, int level, int species, Color tint, out bool ready)
    {
        long k = Key(t, level, species, tint);
        if (done.TryGetValue(k, out var tex) && tex != null) { ready = true; return tex; }
        ready = false;
        if (failed.Contains(k)) return null;
        if (!waiting.ContainsKey(k))
        {
            waiting[k] = new Req { type = t, level = Mathf.Clamp(level, 1, 3), species = species, tint = tint };
            queue.Enqueue(k);
        }
        EnsureRunner();
        return null;
    }

    static void EnsureRunner()
    {
        if (runner != null) return;
        var go = new GameObject("BuildThumbs");
        Object.DontDestroyOnLoad(go);
        runner = go.AddComponent<BuildThumbRunner>();
    }

    internal static bool TryDequeue(out long key, out Req req)
    {
        while (queue.Count > 0)
        {
            key = queue.Dequeue();
            if (waiting.TryGetValue(key, out req)) return true;
        }
        key = 0; req = default;
        return false;
    }

    internal static void Store(long key, Texture2D tex)
    {
        waiting.Remove(key);
        if (done.TryGetValue(key, out var old) && old != null && old != tex) Object.Destroy(old);
        if (tex != null) done[key] = tex; else failed.Add(key);
    }

    /// Drop every cached picture (they re-render on next request). For a dev check after a model change.
    public static void Clear()
    {
        foreach (var t in done.Values) if (t != null) Object.Destroy(t);
        done.Clear();
        failed.Clear();
    }

    // ---- UI helpers ------------------------------------------------------------------------------

    /// Bind `img` to the player's thumbnail of `t`: the image stays hidden (and `fallback`, if any, shown)
    /// until the picture is ready, then the picture replaces the fallback.
    public static BuildThumbView Bind(RawImage img, SurfaceBuildingType t, int level = 1, GameObject fallback = null)
    {
        if (img == null) return null;
        var v = img.GetComponent<BuildThumbView>();
        if (v == null) v = img.gameObject.AddComponent<BuildThumbView>();
        v.Set(img, t, level, fallback);
        return v;
    }

    /// A square thumbnail of `size` px as a layout child of `parent` (hidden until ready).
    public static RawImage Icon(Transform parent, SurfaceBuildingType t, int level, float size)
    {
        var go = new GameObject("BuildThumb", typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var le = go.AddComponent<LayoutElement>();
        le.minWidth = le.preferredWidth = size; le.minHeight = le.preferredHeight = size;
        le.flexibleWidth = 0f; le.flexibleHeight = 0f;
        var img = go.AddComponent<RawImage>();
        img.raycastTarget = false;
        Bind(img, t, level);
        return img;
    }

    // ---- dev: the contact sheet --------------------------------------------------------------------

    /// Render every building type at levels 1, 2 and 3 (synchronously: a dev call, it hitches) into one
    /// PNG under Screenshots/, grouped by category, each picture on a tile tinted in its category colour,
    /// with a .txt beside it naming what is where. Returns the PNG's path (or an error line).
    public static string Sheet() => Sheet(null);

    public static string Sheet(string path)
    {
        EnsureRunner();
        var types = new List<SurfaceBuildingType>();
        foreach (SurfaceBuildingType t in System.Enum.GetValues(typeof(SurfaceBuildingType)))
        {
            SurfaceBuildingInfo info = null;
            try { info = SurfaceBuildingDatabase.Get(t); } catch { }
            if (info != null) types.Add(t);
        }
        if (types.Count == 0) return "No building types.";
        types.Sort((a, b) =>
        {
            int ca = (int)SurfaceBuildingDatabase.Get(a).category, cb = (int)SurfaceBuildingDatabase.Get(b).category;
            return ca != cb ? ca.CompareTo(cb) : ((int)a).CompareTo((int)b);
        });

        const int Pad = 6, PerRow = 4;   // four types a row, each as L1 L2 L3
        int cell = Size + Pad * 2;
        int cols = PerRow * 3;
        int rows = (types.Count + PerRow - 1) / PerRow;
        int W = cols * cell + (PerRow - 1) * Pad * 2, H = rows * cell;
        var px = new Color32[W * H];
        var bg = new Color32(18, 21, 27, 255);
        for (int i = 0; i < px.Length; i++) px[i] = bg;

        var index = new System.Text.StringBuilder();
        index.Append("Building thumbnails contact sheet, ").Append(System.DateTime.Now.ToString("yyyy-MM-dd HH:mm"))
             .Append(". Rows top to bottom; each type is three tiles: level 1, 2, 3.\n\n");
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Color tint = PlayerTint();
        int species = PlayerSpecies;
        for (int n = 0; n < types.Count; n++)
        {
            var t = types[n];
            var info = SurfaceBuildingDatabase.Get(t);
            int row = n / PerRow, slot = n % PerRow;
            index.Append($"row {row + 1}, slot {slot + 1}: {info.name} ({t}, {info.category})\n");
            Color cat = SurfaceBuildingCategoryStyle.Of(info.category);
            for (int lv = 1; lv <= 3; lv++)
            {
                long k = Key(t, lv, species, tint);
                if (!done.TryGetValue(k, out var tex) || tex == null)
                {
                    tex = runner.RenderNow(new Req { type = t, level = lv, species = species, tint = tint });
                    Store(k, tex);
                }
                int x0 = (slot * 3 + lv - 1) * cell + slot * Pad * 2;
                int y0 = H - (row + 1) * cell;   // row 1 at the top
                Tile(px, W, x0, y0, cell, cat);
                if (tex != null) Blit(px, W, tex, x0 + Pad, y0 + Pad);
            }
        }
        sw.Stop();

        var sheet = new Texture2D(W, H, TextureFormat.RGBA32, false);
        sheet.SetPixels32(px);
        sheet.Apply(false, false);
        byte[] png = sheet.EncodeToPNG();
        Object.Destroy(sheet);
        if (string.IsNullOrEmpty(path))
        {
            string dir = System.IO.Path.GetFullPath(System.IO.Path.Combine(Application.dataPath, "..", "Screenshots"));
            System.IO.Directory.CreateDirectory(dir);
            path = System.IO.Path.Combine(dir, $"building-thumbs-{System.DateTime.Now:yyyyMMdd-HHmmss}.png");
        }
        System.IO.File.WriteAllBytes(path, png);
        System.IO.File.WriteAllText(System.IO.Path.ChangeExtension(path, ".txt"), index.ToString());
        BuildingModels.LogBuildReport("thumbnail sheet");
        string msg = $"Building thumbnails: {types.Count} types x 3 levels in {sw.Elapsed.TotalMilliseconds:F0} ms -> {path}";
        Debug.Log("[BuildThumbs] " + msg);
        return msg;
    }

    static void Tile(Color32[] px, int W, int x0, int y0, int size, Color cat)
    {
        Color fill = new Color(cat.r * 0.28f, cat.g * 0.28f, cat.b * 0.28f, 1f);
        for (int y = 1; y < size - 1; y++)
            for (int x = 1; x < size - 1; x++)
            {
                bool edge = x < 3 || y < 3 || x >= size - 3 || y >= size - 3;
                px[(y0 + y) * W + x0 + x] = edge ? (Color32)cat : (Color32)fill;
            }
    }

    static void Blit(Color32[] px, int W, Texture2D tex, int x0, int y0)
    {
        Color32[] src;
        try { src = tex.GetPixels32(); } catch { return; }   // not readable: leave the tile plain
        int s = tex.width;
        for (int y = 0; y < tex.height; y++)
            for (int x = 0; x < s; x++)
            {
                var c = src[y * s + x];
                if (c.a == 0) continue;
                int o = (y0 + y) * W + x0 + x;
                var d = px[o];
                float a = c.a / 255f;
                px[o] = new Color32((byte)(c.r * a + d.r * (1f - a)), (byte)(c.g * a + d.g * (1f - a)), (byte)(c.b * a + d.b * (1f - a)), 255);
            }
    }
}

/// Works the BuildThumbs queue (see the header there). One hidden, DontDestroyOnLoad GameObject.
public class BuildThumbRunner : MonoBehaviour
{
    /// 40,000 units below the galactic plane: clear of the ship-thumbnail stage (-20,000), the building
    /// gallery and the battle arenas (-60,000 and below). Only ACTIVE inside a capture.
    static readonly Vector3 StageOrigin = new Vector3(0f, -40000f, 0f);
    /// The only layer the thumbnail camera sees, and the stage's renderers' layer. Unnamed and unused
    /// elsewhere (ShipPixelation uses 8).
    public const int Layer = 30;

    const int Capture = BuildThumbs.Size * 2;   // rendered at 2x, box-filtered down
    const int MaxRendersPerFrame = 2;
    const float BudgetSeconds = 0.004f;
    const int ReleaseAfterIdleFrames = 120;

    /// The fixed three-quarter view: from above the +x / -z corner.
    static readonly Vector3 ViewDir = new Vector3(0.78f, 0.82f, -1.0f).normalized;
    /// The studio sun, from the upper left of the view: every visible face gets some light (top brightest,
    /// the left wall next, the right wall least), so the shapes read.
    static readonly Vector3 SunDir = new Vector3(0.45f, 1.0f, -0.75f).normalized;

    sealed class Job
    {
        public long key;
        public BuildThumbs.Req req;
        public readonly List<Vector2Int> cells = new List<Vector2Int>();
        public readonly List<BuildingModels.Role> roles = new List<BuildingModels.Role>();
        public readonly List<int> variants = new List<int>();
        public readonly List<Mesh> meshes = new List<Mesh>();
    }

    Job current;
    Transform stage;
    Camera cam;
    RenderTexture rt;
    Texture2D scratch;
    readonly List<MeshRenderer> pool = new List<MeshRenderer>();
    MaterialPropertyBlock mpb;
    int idleFrames;
    bool warned;

    /// 0 not yet known, 1 the clear alpha survives URP, 2 recover alpha from a black + white pair.
    static int alphaMode;
    static Color32[] blackBuf, outBuf;
    static float[] accR, accG, accB, accA;

    static readonly PerfSection PerfLateUpdate = PerfProbe.Section("BuildThumb.LateUpdate");
    static readonly PerfSection PerfModels = PerfProbe.Section("BuildThumb.Models");
    static readonly PerfSection PerfRender = PerfProbe.Section("BuildThumb.Render");

    void LateUpdate()
    {
        using var perf = PerfLateUpdate.Measure();
        if (current == null && BuildThumbs.Pending == 0)
        {
            if (rt != null && ++idleFrames > ReleaseAfterIdleFrames) ReleaseTarget();
            return;
        }
        idleFrames = 0;
        float start = Time.realtimeSinceStartup;
        int renders = 0;
        bool worked = false;
        while (!worked || Time.realtimeSinceStartup - start <= BudgetSeconds)
        {
            if (current == null)
            {
                if (!BuildThumbs.TryDequeue(out long k, out var req)) break;
                current = Plan(k, req);
            }
            worked = true;
            if (current.meshes.Count < current.cells.Count)
            {
                // One model a step: a cold one is the expensive part (a few ms); cached ones are free.
                using (PerfModels.Measure()) current.meshes.Add(MeshOf(current, current.meshes.Count));
                continue;
            }
            if (renders >= MaxRendersPerFrame) break;
            BuildThumbs.Store(current.key, RenderJob(current));
            current = null;
            renders++;
        }
    }

    /// Make one thumbnail now, start to finish (the contact sheet).
    internal Texture2D RenderNow(BuildThumbs.Req req)
    {
        var job = Plan(0, req);
        for (int i = 0; i < job.cells.Count; i++) job.meshes.Add(MeshOf(job, i));
        return RenderJob(job);
    }

    /// The cells a thumbnail shows: a fixed building's real footprint; a painted one at its smallest legal
    /// size (a square of up to 2x2: enough to show how its tiles join). Roles and variants as the globe picks.
    static Job Plan(long key, BuildThumbs.Req req)
    {
        var job = new Job { key = key, req = req };
        SurfaceBuildingInfo info = null;
        try { info = SurfaceBuildingDatabase.Get(req.type); } catch { }
        Vector2Int[] shape = null;
        if (info != null && info.drawMode == BuildDrawMode.Fixed)
        {
            try { shape = SurfaceBuildingDatabase.CellsOf(req.type, 0); } catch { }
        }
        else if (info != null)
        {
            int side = Mathf.Clamp(Mathf.CeilToInt(Mathf.Sqrt(Mathf.Max(1, info.minTiles))), 1, 2);
            shape = new Vector2Int[side * side];
            for (int i = 0; i < shape.Length; i++) shape[i] = new Vector2Int(i % side, i / side);
        }
        if (shape == null || shape.Length == 0) shape = new[] { Vector2Int.zero };
        job.cells.AddRange(shape);
        Vector2 mid = Vector2.zero;
        foreach (var c in shape) mid += c;
        mid /= shape.Length;
        int anchor = 0; float bd = float.MaxValue;
        for (int i = 0; i < shape.Length; i++) { float d = ((Vector2)shape[i] - mid).sqrMagnitude; if (d < bd) { bd = d; anchor = i; } }
        for (int i = 0; i < shape.Length; i++)
        {
            job.roles.Add(BuildingModels.RoleFor(i == anchor, i, shape.Length));
            job.variants.Add(BuildingModels.VariantOf(shape[i].x, shape[i].y, (int)req.type));
        }
        return job;
    }

    static Mesh MeshOf(Job job, int i)
    {
        try { return BuildingModels.Get(job.req.type, job.req.level, job.variants[i] & 1, job.roles[i], false, 0, true).mesh; }
        catch (System.Exception e) { Debug.LogWarning($"[BuildThumbs] {job.req.type}: {e.Message}"); return null; }
    }

    // ---- the stage ----------------------------------------------------------------------------------

    void EnsureRig()
    {
        if (stage != null) return;
        stage = new GameObject("BuildThumbStage").transform;
        stage.SetParent(transform, false);
        stage.position = StageOrigin;
        stage.gameObject.layer = Layer;

        var camGo = new GameObject("BuildThumbCam");
        camGo.transform.SetParent(stage, false);
        camGo.layer = Layer;
        cam = camGo.AddComponent<Camera>();
        cam.enabled = false;                    // rendered on demand only
        cam.orthographic = true;
        cam.cullingMask = 1 << Layer;           // sees nothing but the stage
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0f, 0f, 0f, 0f);
        cam.allowHDR = false;
        cam.allowMSAA = false;
        cam.useOcclusionCulling = false;
        var data = cam.GetUniversalAdditionalCameraData();
        if (data != null)
        {
            data.renderPostProcessing = false;
            data.antialiasing = AntialiasingMode.None;
            data.renderShadows = false;
            data.requiresColorOption = CameraOverrideOption.Off;
            data.requiresDepthOption = CameraOverrideOption.Off;
        }
        scratch = new Texture2D(Capture, Capture, TextureFormat.RGBA32, false) { hideFlags = HideFlags.DontSave };
        mpb = new MaterialPropertyBlock();
        stage.gameObject.SetActive(false);
    }

    MeshRenderer Slot(int i)
    {
        while (pool.Count <= i)
        {
            var go = new GameObject("BuildThumbCell" + pool.Count);
            go.layer = Layer;
            go.transform.SetParent(stage, false);
            go.AddComponent<MeshFilter>();
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = BuildingModels.Material;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            mr.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            pool.Add(mr);
        }
        return pool[i];
    }

    void OnDestroy()
    {
        ReleaseTarget();
        if (scratch != null) Destroy(scratch);
    }

    void ReleaseTarget()
    {
        if (cam != null) cam.targetTexture = null;
        if (rt != null) { rt.Release(); Destroy(rt); rt = null; }
    }

    // ---- the capture --------------------------------------------------------------------------------

    Texture2D RenderJob(Job job)
    {
        using var perf = PerfRender.Measure();
        EnsureRig();
        bool fog = RenderSettings.fog;
        try
        {
            // Lay the cells out round the stage's centre, a cell = CellMetres, as they stand on a world.
            const float C = BuildingModels.CellMetres;
            int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;
            foreach (var c in job.cells) { minX = Mathf.Min(minX, c.x); minY = Mathf.Min(minY, c.y); maxX = Mathf.Max(maxX, c.x); maxY = Mathf.Max(maxY, c.y); }
            Vector3 centre = new Vector3((minX + maxX + 1) * 0.5f * C, 0f, (minY + maxY + 1) * 0.5f * C);

            Vector3 sp = stage.position;
            mpb.Clear();
            mpb.SetColor(BuildingModels.TintId, job.req.tint);
            Vector3 gc = sp - Vector3.up * 50000f;
            Vector3 sun = sp + SunDir * 50000f;
            mpb.SetVector(BuildingModels.GlobeCentreId, new Vector4(gc.x, gc.y, gc.z, 1f));
            mpb.SetVector(BuildingModels.SunPosId, new Vector4(sun.x, sun.y, sun.z, 1f));
            mpb.SetFloat(BrightnessId, 1.12f);

            int used = 0;
            for (int i = 0; i < job.cells.Count; i++)
            {
                var mesh = i < job.meshes.Count ? job.meshes[i] : null;
                if (mesh == null) continue;
                var mr = Slot(used++);
                mr.GetComponent<MeshFilter>().sharedMesh = mesh;
                var c = job.cells[i];
                var tr = mr.transform;
                tr.localPosition = new Vector3((c.x + 0.5f) * C, 0f, (c.y + 0.5f) * C) - centre;
                tr.localRotation = Quaternion.Euler(0f, ((job.variants[i] >> 1) * 2) * 90f, 0f);   // as the globe turns it
                tr.localScale = Vector3.one;
                mr.SetPropertyBlock(mpb);
                mr.gameObject.SetActive(true);
            }
            for (int i = used; i < pool.Count; i++) pool[i].gameObject.SetActive(false);
            if (used == 0) return null;

            // Frame: every mesh's bounds corners in the camera's frame, squared up, with a little margin.
            var ct = cam.transform;
            ct.rotation = Quaternion.LookRotation(-ViewDir, Vector3.up);
            float reach = 0f;
            for (int i = 0; i < used; i++) reach = Mathf.Max(reach, WorldRadius(pool[i], sp));
            reach = Mathf.Max(reach, 4f);
            ct.position = sp + ViewDir * (reach * 3f);
            cam.nearClipPlane = reach * 0.5f;
            cam.farClipPlane = reach * 6f;
            float x0 = float.MaxValue, x1 = float.MinValue, y0 = float.MaxValue, y1 = float.MinValue;
            for (int i = 0; i < used; i++) Extents(pool[i], ct, ref x0, ref x1, ref y0, ref y1);
            float half = Mathf.Max(x1 - x0, y1 - y0) * 0.5f;
            if (half <= 1e-4f) return null;
            ct.position += ct.right * ((x0 + x1) * 0.5f) + ct.up * ((y0 + y1) * 0.5f);
            cam.orthographicSize = half * 1.08f;

            if (rt == null)
            {
                rt = new RenderTexture(Capture, Capture, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
                { name = "BuildThumbRT", antiAliasing = 1, hideFlags = HideFlags.DontSave };
                rt.Create();
            }
            cam.targetTexture = rt;
            cam.aspect = 1f;

            RenderSettings.fog = false;
            stage.gameObject.SetActive(true);
            if (blackBuf == null) blackBuf = new Color32[Capture * Capture];
            RenderInto(new Color(0f, 0f, 0f, 0f));
            var pixels = scratch.GetPixelData<Color32>(0);
            if (alphaMode == 0) alphaMode = pixels[0].a < 128 ? 1 : 2;
            bool twoPass = alphaMode == 2;
            for (int i = 0; i < blackBuf.Length; i++) blackBuf[i] = pixels[i];
            if (twoPass)
            {
                RenderInto(new Color(1f, 1f, 1f, 0f));
                pixels = scratch.GetPixelData<Color32>(0);
            }
            stage.gameObject.SetActive(false);
            return Compose(pixels, twoPass, job.req.type);
        }
        catch (System.Exception e)
        {
            if (!warned) { warned = true; Debug.LogWarning($"[BuildThumbs] could not render {job.req.type}: {e.Message}"); }
            return null;
        }
        finally
        {
            RenderSettings.fog = fog;
            if (stage != null && stage.gameObject.activeSelf) stage.gameObject.SetActive(false);
            if (cam != null) cam.targetTexture = null;
        }
    }

    static readonly int BrightnessId = Shader.PropertyToID("_Brightness");

    void RenderInto(Color clear)
    {
        cam.targetTexture = rt;
        cam.backgroundColor = clear;
        cam.Render();
        var prev = RenderTexture.active;
        RenderTexture.active = rt;
        scratch.ReadPixels(new Rect(0, 0, Capture, Capture), 0, 0, false);
        RenderTexture.active = prev;
    }

    static readonly Vector3[] corners = new Vector3[8];

    static void Corners(MeshRenderer r)
    {
        var mf = r.GetComponent<MeshFilter>();
        Bounds lb = mf != null && mf.sharedMesh != null ? mf.sharedMesh.bounds : new Bounds(Vector3.zero, Vector3.one);
        var m = r.transform.localToWorldMatrix;
        Vector3 mn = lb.min, mx = lb.max;
        for (int i = 0; i < 8; i++)
            corners[i] = m.MultiplyPoint3x4(new Vector3((i & 1) == 0 ? mn.x : mx.x, (i & 2) == 0 ? mn.y : mx.y, (i & 4) == 0 ? mn.z : mx.z));
    }

    static float WorldRadius(MeshRenderer r, Vector3 centre)
    {
        Corners(r);
        float best = 0f;
        for (int i = 0; i < 8; i++) best = Mathf.Max(best, (corners[i] - centre).magnitude);
        return best;
    }

    static void Extents(MeshRenderer r, Transform ct, ref float x0, ref float x1, ref float y0, ref float y1)
    {
        Corners(r);
        for (int i = 0; i < 8; i++)
        {
            Vector3 lp = ct.InverseTransformPoint(corners[i]);
            x0 = Mathf.Min(x0, lp.x); x1 = Mathf.Max(x1, lp.x);
            y0 = Mathf.Min(y0, lp.y); y1 = Mathf.Max(y1, lp.y);
        }
    }

    /// 2x box filter to Size, then a soft dark halo round the silhouette (so a pale building reads on a
    /// pale card and a dark one on a dark card). Straight (non-premultiplied) alpha out.
    static Texture2D Compose(Unity.Collections.NativeArray<Color32> pixels, bool twoPass, SurfaceBuildingType t)
    {
        const int S = BuildThumbs.Size;
        int n = S * S;
        if (accA == null) { accR = new float[n]; accG = new float[n]; accB = new float[n]; accA = new float[n]; outBuf = new Color32[n]; }
        for (int oy = 0; oy < S; oy++)
            for (int ox = 0; ox < S; ox++)
            {
                float r = 0f, g = 0f, b = 0f, a = 0f;
                for (int dy = 0; dy < 2; dy++)
                    for (int dx = 0; dx < 2; dx++)
                    {
                        int i = (oy * 2 + dy) * Capture + (ox * 2 + dx);
                        Color32 k = blackBuf[i];
                        float al;
                        if (twoPass)
                        {
                            Color32 w = pixels[i];
                            al = 1f - ((w.r - k.r) + (w.g - k.g) + (w.b - k.b)) / (3f * 255f);
                        }
                        else al = k.a / 255f;
                        // On a black clear the colour is already premultiplied by coverage.
                        r += k.r / 255f; g += k.g / 255f; b += k.b / 255f; a += Mathf.Clamp01(al);
                    }
                int o = oy * S + ox;
                accR[o] = r * 0.25f; accG[o] = g * 0.25f; accB[o] = b * 0.25f; accA[o] = a * 0.25f;
            }

        for (int y = 0; y < S; y++)
            for (int x = 0; x < S; x++)
            {
                int o = y * S + x;
                float near = 0f;
                for (int ny = -2; ny <= 2; ny++)
                    for (int nx = -2; nx <= 2; nx++)
                    {
                        int sx = x + nx, sy = y + ny;
                        if (sx < 0 || sy < 0 || sx >= S || sy >= S) continue;
                        float w = (nx * nx + ny * ny) <= 2 ? 1f : 0.5f;
                        near = Mathf.Max(near, accA[sy * S + sx] * w);
                    }
                float sa = Mathf.Clamp01(accA[o]);
                float ha = near * 0.55f;                         // the halo: near-black, behind the building
                float pr = accR[o], pg = accG[o], pb = accB[o];  // premultiplied building
                float hr = 0.02f, hg = 0.025f, hb = 0.035f;
                float outA = sa + ha * (1f - sa);
                float cr = pr + hr * ha * (1f - sa), cg = pg + hg * ha * (1f - sa), cb = pb + hb * ha * (1f - sa);
                float inv = outA > 0.0001f ? 1f / outA : 0f;
                outBuf[o] = new Color32((byte)(Mathf.Clamp01(cr * inv) * 255f), (byte)(Mathf.Clamp01(cg * inv) * 255f),
                                        (byte)(Mathf.Clamp01(cb * inv) * 255f), (byte)(Mathf.Clamp01(outA) * 255f));
            }

        var tex = new Texture2D(S, S, TextureFormat.RGBA32, false)
        {
            name = "BuildThumb_" + t, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.DontSave
        };
        tex.SetPixels32(outBuf);
        tex.Apply(false, false);   // kept readable: the contact sheet reads it back (96x96: 36 KB)
        return tex;
    }
}

/// Keeps a RawImage showing a building thumbnail: hidden (its fallback shown) until the picture is ready,
/// then swapped in. Re-checks now and then afterwards, so a change of the player's colour re-renders.
public class BuildThumbView : MonoBehaviour
{
    RawImage img;
    GameObject fallback;
    SurfaceBuildingType type;
    int level;
    bool ready;
    Texture shown;

    public void Set(RawImage image, SurfaceBuildingType t, int lv, GameObject fb)
    {
        img = image; type = t; level = lv; fallback = fb;
        ready = false; shown = null;
        Refresh();
    }

    void Refresh()
    {
        if (img == null) return;
        var tex = BuildThumbs.Get(type, level);
        ready = tex != null;
        if (ready && tex != shown) { img.texture = tex; shown = tex; }
        img.enabled = ready;
        if (fallback != null) fallback.SetActive(!ready);
    }

    void OnEnable() { if (img != null) Refresh(); }

    void Update()
    {
        if (ready && (Time.frameCount + GetInstanceID()) % 60 != 0) return;
        Refresh();
    }
}
