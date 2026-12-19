using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

/// RENDER ORIGIN (2026-12-18, Raptok's play-test: "lots of jitter at full zoom; the hover selection jitters too").
///
/// WHY. Worlds are about 1 unit wide but orbit 2,000-3,500 units from the scene origin. A float there
/// resolves about 0.00024 units, and at full zoom the surface camera sits only ~0.006 units above the
/// ground: 4% of its own height. The GPU multiplies every vertex by its object-to-world matrix in float,
/// so the globe, the buildings and the camera each rounded to that grid, differently every frame as the
/// world orbits and spins, and the ground swam by tens of pixels.
///
/// WHAT. While the surface view is up, the MAIN CAMERA'S RENDER (and nothing else) happens in a shifted
/// frame with the focused world at (0, 0, 0):
///   - beginCameraRendering (main camera only): every scene root (all loaded scenes and the
///     DontDestroyOnLoad scene, except screen-space canvases and the camera itself) is moved by -Offset,
///     the camera is put at its pose RELATIVE TO THE WORLD (SurfaceCamera.RenderRelative: small numbers,
///     computed in the world's own frame), material vectors that hold world positions (_SunPos,
///     _PlanetPos, _GlobeCentre) on the focused system's renderers are moved too, and world-space lines,
///     trails and particles (whose vertices ignore their transform) are hidden for the frame.
///   - endCameraRendering: everything is put back EXACTLY (saved values, not "+Offset", so no float drift
///     ever accumulates in a transform).
/// So Update, FixedUpdate, LateUpdate, physics, saves and every piece of game data only ever see the
/// true coordinates; nothing outside one camera render knows the shift exists.
///
/// Things drawn straight through Graphics.RenderMesh* in LateUpdate (SurfaceBuildings3D, DebrisRenderer)
/// pass their matrices through ToRender() so they land in the same frame. Anything else drawn that way
/// with world matrices (ship engine glows, selection rings) is simply off-screen in the surface view.
///
/// Off switch for A/B checks: RenderOrigin.Enabled (Ctrl + ` in the surface view).
[DefaultExecutionOrder(-32000)]
public class RenderOrigin : MonoBehaviour
{
    /// Master switch. Off = the old behaviour (render in true coordinates).
    public static bool Enabled = true;

    /// True for the frames the shift is in use (the surface view is up). Set at the start of LateUpdate.
    public static bool Active { get; private set; }
    /// True world position = render position + Offset. The focused world's true position this frame.
    public static Vector3 Offset { get; private set; }
    /// True only inside the main camera's render, while the world is actually moved.
    public static bool Shifted { get; private set; }

    static RenderOrigin instance;

    /// A true-space point in the render frame (unchanged while inactive).
    public static Vector3 ToRender(Vector3 p) => Active ? p - Offset : p;

    /// A true-space matrix in the render frame: its translation moved, the rest untouched.
    public static Matrix4x4 ToRender(Matrix4x4 m)
    {
        if (!Active) return m;
        m.m03 -= Offset.x; m.m13 -= Offset.y; m.m23 -= Offset.z;
        return m;
    }

    /// A world-position vector (w = 1 means "in use") moved into the render frame.
    public static Vector4 ToRender(Vector4 v)
    {
        if (!Active || v.w <= 0.5f) return v;
        return new Vector4(v.x - Offset.x, v.y - Offset.y, v.z - Offset.z, v.w);
    }

    public static void EnsureOn(GameObject host)
    {
        if (instance != null || host == null) return;
        instance = host.GetComponent<RenderOrigin>();
        if (instance == null) instance = host.AddComponent<RenderOrigin>();
    }

    void Awake()
    {
        instance = this;
        // The DontDestroyOnLoad scene has no public handle: a throwaway object placed in it gives one.
        var probe = new GameObject("RenderOriginProbe");
        DontDestroyOnLoad(probe);
        ddolScene = probe.scene;
        haveDdol = true;
        Destroy(probe);
    }

    void OnEnable()
    {
        RenderPipelineManager.beginCameraRendering += OnBeginCamera;
        RenderPipelineManager.endCameraRendering += OnEndCamera;
    }

    void OnDisable()
    {
        RenderPipelineManager.beginCameraRendering -= OnBeginCamera;
        RenderPipelineManager.endCameraRendering -= OnEndCamera;
        Unshift();
        Active = false;
    }

    void OnDestroy() { Unshift(); if (instance == this) instance = null; }

    // Belt and braces: the shift never outlives a render. If a frame's render threw (or never ran), the
    // first script callback of the next frame puts the world back before any game code reads it.
    void FixedUpdate() { if (Shifted) Unshift(); }
    void Update() { if (Shifted) Unshift(); }

    void LateUpdate()
    {
        if (Shifted) Unshift();
        var b = SurfaceCamera.Active ? SurfaceCamera.Body : null;
        if (Enabled && b != null && b.visualObject != null && SurfaceCamera.Instance != null)
        {
            Active = true;
            // Every world has moved for this frame (OrbitController runs in Update), and nothing moves
            // it again before the render. The planet's own float position, so its render position comes
            // out as (0, 0, 0) exactly.
            Offset = b.visualObject.transform.position;
            if (b != focus) { focus = b; nextGather = 0f; }
            if (Time.unscaledTime >= nextGather) Gather(b);
        }
        else
        {
            Active = false;
            Offset = Vector3.zero;
            if (focus != null) { focus = null; ClearLists(); }
        }
    }

    // ---- what moves -----------------------------------------------------------------------------

    CelestialBody focus;
    float nextGather;

    struct MatVec { public Material mat; public int id; public Vector4 saved; public bool set; }
    readonly List<MatVec> matVecs = new List<MatVec>();
    readonly List<Renderer> hidden = new List<Renderer>();      // world-space renderers to hide
    readonly List<Renderer> hiddenNow = new List<Renderer>();   // the ones actually hidden this render

    static readonly int SunPosId = Shader.PropertyToID("_SunPos");
    static readonly int PlanetPosId = Shader.PropertyToID("_PlanetPos");
    static readonly int GlobeCentreId = Shader.PropertyToID("_GlobeCentre");

    void ClearLists() { matVecs.Clear(); hidden.Clear(); }

    static readonly List<Renderer> rendScratch = new List<Renderer>();
    static readonly List<Material> matScratch = new List<Material>();
    static readonly HashSet<Material> seenMats = new HashSet<Material>();

    /// Refresh (about once a second) the material vectors to move and the world-space renderers to hide.
    void Gather(CelestialBody b)
    {
        nextGather = Time.unscaledTime + 1f;
        skipRoot.Clear();
        matVecs.Clear();
        seenMats.Clear();
        var sys = SystemPresence.SystemOf(b);
        Transform root = sys != null && sys.pivot != null ? sys.pivot : b.visualObject.transform;
        root.GetComponentsInChildren(true, rendScratch);
        for (int i = 0; i < rendScratch.Count; i++)
        {
            var r = rendScratch[i];
            if (r == null) continue;
            r.GetSharedMaterials(matScratch);
            for (int k = 0; k < matScratch.Count; k++)
            {
                var m = matScratch[k];
                if (m == null || !seenMats.Add(m)) continue;
                if (m.HasProperty(SunPosId)) matVecs.Add(new MatVec { mat = m, id = SunPosId });
                if (m.HasProperty(PlanetPosId)) matVecs.Add(new MatVec { mat = m, id = PlanetPosId });
                if (m.HasProperty(GlobeCentreId)) matVecs.Add(new MatVec { mat = m, id = GlobeCentreId });
            }
        }
        rendScratch.Clear();
        matScratch.Clear();

        hidden.Clear();
        foreach (var lr in FindObjectsByType<LineRenderer>(FindObjectsSortMode.None))
            if (lr.useWorldSpace) hidden.Add(lr);
        foreach (var tr in FindObjectsByType<TrailRenderer>(FindObjectsSortMode.None))
            hidden.Add(tr);
        foreach (var ps in FindObjectsByType<ParticleSystem>(FindObjectsSortMode.None))
        {
            if (ps.main.simulationSpace == ParticleSystemSimulationSpace.Local) continue;
            if (ps.TryGetComponent<ParticleSystemRenderer>(out var pr)) hidden.Add(pr);
        }
    }

    // ---- the shift --------------------------------------------------------------------------------

    struct RootSave { public Transform t; public Vector3 saved, shifted; }
    readonly List<RootSave> roots = new List<RootSave>();
    static readonly List<GameObject> rootScratch = new List<GameObject>();
    Scene ddolScene;
    bool haveDdol;
    Transform camT;
    Vector3 camSavedPos; Quaternion camSavedRot;
    Vector3 shiftedBy;
    Transform focusRoot;

    Camera MainCam()
    {
        var sc = SurfaceCamera.Instance;
        return sc != null ? sc.GetComponent<Camera>() : null;
    }

    void OnBeginCamera(ScriptableRenderContext ctx, Camera camera)
    {
        if (!Active || Shifted || camera == null) return;
        var main = MainCam();
        if (camera != main) return;
        var b = SurfaceCamera.Body;
        if (b == null || b.visualObject == null) return;
        Shift(camera, b);
    }

    void OnEndCamera(ScriptableRenderContext ctx, Camera camera)
    {
        if (Shifted && camera == MainCam()) Unshift();
    }

    void Shift(Camera camera, CelestialBody b)
    {
        Vector3 o = Offset;
        shiftedBy = o;
        camT = camera.transform;
        Transform camRoot = camT.root;
        focusRoot = b.visualObject.transform.root;

        // Every root but the camera's own and screen-space UI.
        roots.Clear();
        int n = SceneManager.sceneCount;
        for (int s = 0; s < n; s++) AddRoots(SceneManager.GetSceneAt(s), camRoot, o);
        if (haveDdol && ddolScene.IsValid()) AddRoots(ddolScene, camRoot, o);

        // The camera's LOCAL pose is saved and restored, so it comes back bit for bit wherever it hangs.
        camSavedPos = camT.localPosition;
        camSavedRot = camT.localRotation;
        Shifted = true;

        // The world's render position, read back after the move (0, 0, 0 or within a hair of it), and the
        // camera placed relative to it in the world's own frame: no large number anywhere in its pose.
        Vector3 bodyRender = b.visualObject.transform.position;
        if (SurfaceCamera.Instance != null && SurfaceCamera.Instance.RenderRelative(out Vector3 rel, out Quaternion rot))
            camT.SetPositionAndRotation(bodyRender + rel, rot);
        else
            camT.position = camT.position - o;

        // Material vectors holding world positions.
        for (int i = 0; i < matVecs.Count; i++)
        {
            var mv = matVecs[i];
            mv.set = false;
            if (mv.mat != null)
            {
                Vector4 v = mv.mat.GetVector(mv.id);
                bool isPos = mv.id == PlanetPosId ? (v.x != 0f || v.y != 0f || v.z != 0f) : v.w > 0.5f;
                if (isPos)
                {
                    mv.saved = v;
                    mv.set = true;
                    mv.mat.SetVector(mv.id, new Vector4(v.x - o.x, v.y - o.y, v.z - o.z, v.w));
                }
            }
            matVecs[i] = mv;
        }

        // World-space vertices ignore their transform: they cannot follow, so they sit this render out.
        hiddenNow.Clear();
        for (int i = 0; i < hidden.Count; i++)
        {
            var r = hidden[i];
            if (r == null || r.forceRenderingOff || !r.enabled) continue;
            r.forceRenderingOff = true;
            hiddenNow.Add(r);
        }
    }

    void AddRoots(Scene scene, Transform camRoot, Vector3 o)
    {
        if (!scene.IsValid() || !scene.isLoaded) return;
        scene.GetRootGameObjects(rootScratch);
        for (int i = 0; i < rootScratch.Count; i++)
        {
            var go = rootScratch[i];
            if (go == null) continue;
            var t = go.transform;
            if (t == camRoot && t != focusRoot) continue;
            if (t != focusRoot && SkipRoot(go)) continue;   // the world's own root always moves
            Vector3 p = t.localPosition;
            Vector3 q = p - o;
            t.localPosition = q;
            roots.Add(new RootSave { t = t, saved = p, shifted = q });
        }
        rootScratch.Clear();
    }

    /// Roots holding screen-space UI (or the EventSystem) are left alone: moving a screen-space canvas's
    /// parent does nothing for the picture and makes the canvas re-batch. Asked once per root per second.
    readonly Dictionary<int, bool> skipRoot = new Dictionary<int, bool>();
    static readonly List<Canvas> canvasScratch = new List<Canvas>();

    bool SkipRoot(GameObject go)
    {
        int id = go.GetInstanceID();
        if (skipRoot.TryGetValue(id, out bool skip)) return skip;
        skip = go.TryGetComponent<UnityEngine.EventSystems.EventSystem>(out _);
        if (!skip)
        {
            go.GetComponentsInChildren(true, canvasScratch);
            for (int i = 0; i < canvasScratch.Count && !skip; i++)
                if (canvasScratch[i] != null && canvasScratch[i].renderMode != RenderMode.WorldSpace) skip = true;
            canvasScratch.Clear();
        }
        skipRoot[id] = skip;
        return skip;
    }

    void Unshift()
    {
        if (!Shifted) return;
        Shifted = false;
        for (int i = 0; i < roots.Count; i++)
        {
            var r = roots[i];
            if (r.t == null) continue;
            // Untouched during the render (always, in practice): its exact saved value. Moved by someone
            // inside the render: keep their move, carried back into true space.
            r.t.localPosition = r.t.localPosition == r.shifted ? r.saved : r.t.localPosition + shiftedBy;
        }
        roots.Clear();
        if (camT != null) camT.SetLocalPositionAndRotation(camSavedPos, camSavedRot);
        for (int i = 0; i < matVecs.Count; i++)
        {
            var mv = matVecs[i];
            if (mv.set && mv.mat != null) mv.mat.SetVector(mv.id, mv.saved);
            mv.set = false;
            matVecs[i] = mv;
        }
        for (int i = 0; i < hiddenNow.Count; i++) if (hiddenNow[i] != null) hiddenNow[i].forceRenderingOff = false;
        hiddenNow.Clear();
    }
}
