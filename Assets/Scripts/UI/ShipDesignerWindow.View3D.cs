using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using UnityEngine.Rendering.Universal;
using TMPro;

// ============================================================================================
// SHIP DESIGNER — VIEW 3D (2026-12-10)
//
// "Design | View 3D" (the tool-row button, or V while the designer is open and no text field has focus)
// swaps the grid area for a live render of the generated model (Visual/ShipModelGen) of the design on
// the bench — the UNSAVED working copy — in the player's civ style (Dev Mode: the "Design as" race), owner colour and livery, the same
// model the map will fly once it is built.
//
// HOW. The same capture approach as ShipThumbnails / PlanetGlobeWindow: a disabled perspective camera
// on a stage far below the galaxy, rendered on demand (Camera.Render) into a RenderTexture shown in a
// RawImage. The stage is only active inside that call, so the main camera never sees it and nothing on
// it can be picked. Three point lights (key, rim, fill) live on the stage; the hull's glow slot and a
// soft additive glow on every nozzle are the engine light.
//
// LIVE. Every 0.25 s the layout snapshot is compared with the one on screen; a change waits 0.2 s for
// the edits to settle (debounce), then stage 0 (ShipBlueprint, main thread) runs and stages 1–6
// (ShipModelGen.BuildData, pure) run on a worker Task; the finished arrays are uploaded on the main
// thread. A newer edit supersedes an older build (only the latest result is shown). Empty designs show
// a hint instead of a model.
//
// CONTROLS. Slow auto-rotate (paused for 3 s after you touch it); left-, right- or middle-drag orbits, W/A/S/D
// orbit too (2026-12-14, outline §9: yaw and pitch only, pitch clamped, never roll), the wheel zooms,
// double-click resets. "Hardpoints" overlays the nozzles (orange) and gun muzzles (red, with a
// short line along their facing). Escape returns to Design first (SwallowsEscape), then closes.
//
// CLEANUP. The RenderTexture, the stage (camera, lights) and every mesh/material this view made are
// destroyed when the view closes, the window closes or the designer is destroyed. Materials of the hull
// come from ShipModelGen / HullMaterials' shared caches and are not owned here.
// ============================================================================================
public partial class ShipDesignerWindow
{
    public const KeyCode View3DKey = KeyCode.V;
    static readonly Vector3 V3StageOrigin = new Vector3(0f, -30000f, 30000f);

    bool v3On;
    UnityEngine.UI.Button v3Button;
    RectTransform v3Panel;
    RawImage v3Image;
    TMP_Text v3Message;
    UnityEngine.UI.Button v3HpButton;
    bool v3ShowHardpoints;

    Transform v3Stage;
    Camera v3Cam;
    Light v3Key, v3Rim, v3Fill;
    RenderTexture v3Rt;
    GameObject v3Model, v3Markers;
    Mesh v3Mesh;
    Material v3GlowMat, v3NozzleMat, v3GunMat;
    readonly System.Collections.Generic.List<Transform> v3Glows = new System.Collections.Generic.List<Transform>();

    float v3Yaw = 35f, v3Pitch = 28f, v3Zoom = 1f, v3Radius = 1f;
    bool v3Glide; float v3YawGoal, v3PitchGoal, v3ZoomGoal;   // a view gliding into place (CameraKeys)
    float v3IdleUntil, v3PollAt, v3DirtyAt = -1f;
    bool v3Dragging;
    Vector3 v3LastMouse;
    string v3ShownLayout, v3PendingLayout;
    int v3Request, v3ShownCiv = -1;
    Task<ShipGenResult> v3Task;
    int v3TaskRequest;
    int v3EscFrame = -1;

    /// Escape in View 3D goes back to Design, and must not also close the window or open the pause menu.
    public static bool SwallowsEscape
        => Instance != null && Instance.IsOpen
           && (Instance.v3EscFrame == Time.frameCount || (Instance.v3On && V3EscFree && Input.GetKeyDown(KeyCode.Escape)));

    /// Not while the pause menu (or a window opened from it) or a name prompt owns this Escape.
    static bool V3EscFree => !(EscapeMenu.Instance != null && EscapeMenu.Instance.IsOpen) && !NamePrompt.SwallowsEscape;

    // ---- hooks (called from ShipDesignerWindow.cs) ------------------------------------------------
    void BuildView3DButton(Transform row)
    {
        v3Button = Btn(row, "View 3D", ToggleView3D, 72f);
        UIFactory.Tooltip(v3Button.gameObject, "Design | View 3D (V): see the ship this layout builds, in your civilization's style — it updates as you paint. " +
            "Drag (left, right or middle) or W A S D to orbit, Q E or the wheel to zoom, Home or double-click to reset, " +
            "C (or numpad 7 1 3) for top / bow / side views, G to fly around it freely. Escape returns to Design.");
    }

    /// Every frame, first thing in Update (also while the window is closed, so a close tears the view down).
    void TickView3D()
    {
        if (!v3On)
        {
            if (IsOpen && !UIFactory.IsTypingInField() && Input.GetKeyDown(View3DKey) && !Input.GetKey(KeyCode.LeftControl) && !Input.GetKey(KeyCode.RightControl))
                ToggleView3D();
            return;
        }
        if (!IsOpen || working == null) { CloseView3D(); return; }
        bool esc = Input.GetKeyDown(KeyCode.Escape) && V3EscFree;
        if (esc || (!UIFactory.IsTypingInField() && Input.GetKeyDown(View3DKey)))
        {
            if (esc) v3EscFrame = Time.frameCount;
            CloseView3D();
            return;
        }
        V3Poll();
        V3Collect();
        V3Controls();
        V3Render();
    }

    void ToggleView3D()
    {
        if (v3On) CloseView3D();
        else OpenView3D();
    }

    void OpenView3D()
    {
        if (gridHolder == null || working == null) return;
        v3On = true;
        if (v3Panel == null) V3BuildPanel();
        v3Panel.gameObject.SetActive(true);
        v3Panel.SetAsLastSibling();
        V3EnsureStage();
        v3ShownLayout = null; v3ShownCiv = -1;
        v3PollAt = 0f; v3DirtyAt = Time.unscaledTime;     // build straight away
        v3IdleUntil = 0f;
        V3SetMessage("Building the model...");
        V3RefreshButtons();
    }

    /// Back to Design: everything the view made is released (also on window close / destroy).
    void CloseView3D()
    {
        v3On = false;
        v3Request++;                       // any build still running is ignored when it lands
        v3Task = null;
        if (v3Panel != null) v3Panel.gameObject.SetActive(false);
        V3ClearModel();
        if (v3Rt != null)
        {
            if (v3Cam != null) v3Cam.targetTexture = null;
            if (v3Image != null) v3Image.texture = null;
            v3Rt.Release();
            Destroy(v3Rt);
            v3Rt = null;
        }
        if (v3Stage != null) { Destroy(v3Stage.gameObject); v3Stage = null; v3Cam = null; v3Key = v3Rim = v3Fill = null; }
        if (v3GlowMat != null) { Destroy(v3GlowMat); v3GlowMat = null; }
        if (v3NozzleMat != null) { Destroy(v3NozzleMat); v3NozzleMat = null; }
        if (v3GunMat != null) { Destroy(v3GunMat); v3GunMat = null; }
        v3ShownLayout = null;
        V3RefreshButtons();
    }

    void V3RefreshButtons()
    {
        if (v3Button != null)
        {
            var t = v3Button.GetComponentInChildren<TMP_Text>();
            if (t != null) t.text = v3On ? "Design" : "View 3D";
        }
        if (v3HpButton != null)
        {
            var t2 = v3HpButton.GetComponentInChildren<TMP_Text>();
            if (t2 != null) t2.text = v3ShowHardpoints ? "Hardpoints: on" : "Hardpoints: off";
        }
    }

    // ---- UI ---------------------------------------------------------------------------------------
    void V3BuildPanel()
    {
        var panelGo = UIFactory.NewUI(gridHolder, "View3D");
        v3Panel = panelGo.GetComponent<RectTransform>();
        UIFactory.Stretch(v3Panel);
        panelGo.AddComponent<Image>().color = new Color(0.02f, 0.03f, 0.05f, 1f);

        var imgGo = UIFactory.NewUI(v3Panel, "Render");
        v3Image = imgGo.AddComponent<RawImage>();
        v3Image.color = Color.white;
        UIFactory.Stretch(v3Image.rectTransform);
        var input = imgGo.AddComponent<View3DInput>();
        input.onDown = () => { v3Dragging = true; v3LastMouse = Input.mousePosition; v3IdleUntil = Time.unscaledTime + 3f; };
        input.onScroll = d => { if (v3Fly) { V3FlyScroll(d); return; } v3Glide = false; v3Zoom = Mathf.Clamp(v3Zoom * (d > 0f ? 0.88f : 1.14f), 0.35f, 3f); v3IdleUntil = Time.unscaledTime + 3f; };
        input.onDoubleClick = V3ResetView;

        v3Message = UIFactory.Text(v3Panel, "", UITheme.BodySize, UITheme.SubText, TextAlignmentOptions.Center);
        UIFactory.Stretch(v3Message.rectTransform, 20f, 20f, 20f, 20f);
        v3Message.raycastTarget = false;

        var bar = UIFactory.NewUI(v3Panel, "View3DBar");
        var brt = bar.GetComponent<RectTransform>();
        brt.anchorMin = new Vector2(0f, 1f); brt.anchorMax = new Vector2(1f, 1f); brt.pivot = new Vector2(0.5f, 1f);
        brt.offsetMin = new Vector2(6f, -32f); brt.offsetMax = new Vector2(-6f, -4f);
        var h = bar.AddComponent<HorizontalLayoutGroup>();
        h.spacing = 4; h.childControlWidth = true; h.childControlHeight = true; h.childForceExpandWidth = false; h.childForceExpandHeight = true;
        h.childAlignment = TextAnchor.UpperRight;
        v3HpButton = Btn(bar.transform, "Hardpoints: off", () => { v3ShowHardpoints = !v3ShowHardpoints; if (v3Markers != null) v3Markers.SetActive(v3ShowHardpoints); V3RefreshButtons(); }, 120f);
        UIFactory.Tooltip(v3HpButton.gameObject, "Show where the engines (orange) and guns (red) are: plumes and muzzle flashes come from these points in battle.");
        var flyB = Btn(bar.transform, "Fly", ToggleFly, 40f);
        UIFactory.Tooltip(flyB.gameObject, "Fly mode (G): W A S D fly, E / Q rise / sink, drag looks, Shift fast.");
        var reset = Btn(bar.transform, "⌂ Home", CameraHome, 70f);
        UIFactory.Tooltip(reset.gameObject, "Back to the same three-quarter view every time (Home key or double-click). Also leaves fly mode.");
        v3Panel.gameObject.SetActive(false);
    }

    void V3SetMessage(string text)
    {
        if (v3Message != null) v3Message.text = text ?? "";
    }

    void V3ResetView()
    {
        v3Yaw = 35f; v3Pitch = 28f; v3Zoom = 1f;
        v3IdleUntil = 0f;
        v3Glide = false;
    }

    // ---- stage ------------------------------------------------------------------------------------
    void V3EnsureStage()
    {
        if (v3Stage != null) return;
        v3Stage = new GameObject("ShipDesigner3DStage").transform;
        v3Stage.position = V3StageOrigin;
        var camGo = new GameObject("ShipDesigner3DCam");
        camGo.transform.SetParent(v3Stage, false);
        v3Cam = camGo.AddComponent<Camera>();
        v3Cam.enabled = false;                    // rendered on demand only
        v3Cam.clearFlags = CameraClearFlags.SolidColor;
        v3Cam.backgroundColor = new Color(0.02f, 0.03f, 0.05f, 1f);
        v3Cam.fieldOfView = 30f;
        v3Cam.nearClipPlane = 0.05f;
        v3Cam.farClipPlane = 400f;
        v3Cam.allowMSAA = false;
        v3Cam.useOcclusionCulling = false;
        var data = v3Cam.GetUniversalAdditionalCameraData();
        if (data != null)
        {
            data.renderPostProcessing = false;
            data.antialiasing = AntialiasingMode.FastApproximateAntialiasing;
            data.renderShadows = false;
        }
        v3Key = V3Light("Key", new Color(1f, 0.95f, 0.88f));
        v3Rim = V3Light("Rim", new Color(0.65f, 0.82f, 1f));
        v3Fill = V3Light("Fill", new Color(0.5f, 0.56f, 0.72f));
        v3Stage.gameObject.SetActive(false);
    }

    Light V3Light(string name, Color c)
    {
        var go = new GameObject("ShipDesigner3D" + name);
        go.transform.SetParent(v3Stage, false);
        var l = go.AddComponent<Light>();
        l.type = UnityEngine.LightType.Point;
        l.color = c;
        l.shadows = LightShadows.None;
        return l;
    }

    void V3ClearModel()
    {
        v3Glows.Clear();
        if (v3Model != null) { Destroy(v3Model); v3Model = null; }
        v3Markers = null;                          // a child of the model
        if (v3Mesh != null) { Destroy(v3Mesh); v3Mesh = null; }
    }

    // ---- live rebuild -----------------------------------------------------------------------------
    void V3Poll()
    {
        float now = Time.unscaledTime;
        if (now >= v3PollAt)
        {
            v3PollAt = now + 0.25f;
            string layout = working.LayoutSnapshot();
            int civ = DesignCiv;   // Dev Mode "Design as" race, else the player's
            if (layout != v3ShownLayout || civ != v3ShownCiv)
            {
                if (layout != v3PendingLayout) { v3PendingLayout = layout; v3DirtyAt = now + 0.2f; }
            }
            else v3PendingLayout = null;
        }
        if (v3PendingLayout == null || v3DirtyAt < 0f || now < v3DirtyAt || v3Task != null) return;

        string want = v3PendingLayout;
        int civNow = DesignCiv;
        v3PendingLayout = null; v3DirtyAt = -1f;
        v3ShownLayout = want; v3ShownCiv = civNow;
        var bp = ShipBlueprint.From(working, civNow, want);    // stage 0: main thread
        if (bp == null || bp.tiles <= 0)
        {
            V3ClearModel();
            V3SetMessage("Paint some blocks on the grid to see the ship.");
            return;
        }
        var st = CivShipStyle.For(civNow);
        int req = ++v3Request;
        v3TaskRequest = req;
        v3Task = Task.Run(() => ShipModelGen.BuildData(bp, st));   // stages 1-6: pure, off the main thread
    }

    void V3Collect()
    {
        if (v3Task == null || !v3Task.IsCompleted) return;
        var task = v3Task;
        v3Task = null;
        if (v3TaskRequest != v3Request) return;      // superseded
        if (task.IsFaulted || task.Result == null)
        {
            V3ClearModel();
            V3SetMessage(task.IsFaulted ? "Could not build the model (see the console)." : "Paint some blocks on the grid to see the ship.");
            if (task.IsFaulted && task.Exception != null) Debug.LogWarning("[ShipDesigner] View 3D: " + task.Exception.GetBaseException().Message);
            return;
        }
        V3Show(task.Result, v3ShownCiv);
    }

    void V3Show(ShipGenResult res, int civ)
    {
        V3EnsureStage();
        V3ClearModel();
        v3Mesh = ShipModelGen.ToMesh(res.hi, "Designer3D");
        v3Model = new GameObject("Designer3DModel");
        v3Model.transform.SetParent(v3Stage, false);
        var mf = v3Model.AddComponent<MeshFilter>();
        mf.sharedMesh = v3Mesh;
        var mr = v3Model.AddComponent<MeshRenderer>();
        mr.sharedMaterials = ShipModelGen.BaseMaterials(civ);
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;
        HullMaterials.PrepareGenerated(v3Model, FactionManager.OwnerColor(FactionManager.Player), SpeciesManager.CurrentIndex);
        v3Radius = Mathf.Max(0.5f, v3Mesh.bounds.extents.magnitude);

        // ---- engine glow: a soft additive dot on every nozzle ----
        var hp = res.hardpoints;
        var civStyle = CivShipStyle.For(civ);
        if (v3GlowMat == null)
        {
            v3GlowMat = SpaceMaterials.Additive(civStyle.emissive);
            v3GlowMat.mainTexture = SpaceMaterials.SoftDot();
        }
        for (int i = 0; i < hp.nozzleP.Count; i++)
        {
            var g = SpaceMaterials.Primitive(PrimitiveType.Quad, v3Model.transform, "NozzleGlow");
            g.transform.localPosition = hp.nozzleP[i] + Vector3.back * 0.05f;
            g.transform.localScale = Vector3.one * (hp.nozzleR[i] * 3.2f);
            g.GetComponent<Renderer>().sharedMaterial = v3GlowMat;
            v3Glows.Add(g.transform);
        }

        // ---- hardpoint markers ----
        if (v3NozzleMat == null) v3NozzleMat = SpaceMaterials.Unlit(new Color(1f, 0.62f, 0.15f));
        if (v3GunMat == null) v3GunMat = SpaceMaterials.Unlit(new Color(1f, 0.25f, 0.25f));
        v3Markers = new GameObject("Hardpoints");
        v3Markers.transform.SetParent(v3Model.transform, false);
        for (int i = 0; i < hp.nozzleP.Count; i++)
        {
            var s = SpaceMaterials.Primitive(PrimitiveType.Sphere, v3Markers.transform, "Nozzle");
            s.transform.localPosition = hp.nozzleP[i];
            s.transform.localScale = Vector3.one * 0.16f;
            s.GetComponent<Renderer>().sharedMaterial = v3NozzleMat;
        }
        for (int i = 0; i < hp.gunP.Count; i++)
        {
            var s = SpaceMaterials.Primitive(PrimitiveType.Sphere, v3Markers.transform, "Gun");
            s.transform.localPosition = hp.gunP[i];
            s.transform.localScale = Vector3.one * 0.12f;
            s.GetComponent<Renderer>().sharedMaterial = v3GunMat;
            var line = SpaceMaterials.Primitive(PrimitiveType.Cube, v3Markers.transform, "GunDir");
            Vector3 d = hp.gunD[i].sqrMagnitude > 1e-6f ? hp.gunD[i].normalized : Vector3.forward;
            line.transform.localPosition = hp.gunP[i] + d * 0.25f;
            line.transform.localRotation = Quaternion.LookRotation(d, Mathf.Abs(d.y) > 0.95f ? Vector3.forward : Vector3.up);
            line.transform.localScale = new Vector3(0.025f, 0.025f, 0.5f);
            line.GetComponent<Renderer>().sharedMaterial = v3GunMat;
        }
        v3Markers.SetActive(v3ShowHardpoints);
        V3SetMessage("");
    }

    // ---- camera -----------------------------------------------------------------------------------
    void V3Controls()
    {
        // 2026-12-14: the middle button orbits too (View3DInput now starts a drag on it), so it must also
        // keep the drag alive here; before, a middle press started a drag that ended on the next frame.
        var ck = ReadCameraKeys(false);   // every frame, so the key easing stays continuous
        if (V3FlyUpdate(ck)) return;       // G: fly mode (ShipDesignerWindow.FlyCam.cs)
        if (v3Dragging)
        {
            v3Glide = false;
            if (!Input.GetMouseButton(0) && !Input.GetMouseButton(1) && !Input.GetMouseButton(2)) v3Dragging = false;
            else
            {
                Vector3 m = Input.mousePosition;
                Vector3 dm = m - v3LastMouse;
                v3LastMouse = m;
                v3Yaw += dm.x * 0.4f;
                v3Pitch = Mathf.Clamp(v3Pitch - dm.y * 0.3f, -89.5f, 89.5f);
                v3IdleUntil = Time.unscaledTime + 3f;
            }
        }
        else
        {
            // 2026-12-14 (outline §9 "WASD rotate, no roll"): A/D yaw, W/S pitch (same pitch clamp as the drag;
            // the orbit is built from pitch + yaw only, so it can never roll). Only while the designer has the
            // keys (KeysFocus: front window, not typing, no pause menu), and not with Ctrl (Ctrl+S and friends).
            // 2026-12-14 keyboard camera (CameraKeys.cs): eased W/S tilt and A/D orbit, Q/E zoom, Home / F reset,
            // C and the numpad for named views. A named view holds still for a while before the auto-turn resumes.
            float dt = Time.unscaledDeltaTime;
            if (ck.anyManual) v3Glide = false;
            if (ck.yaw != 0f || ck.pitch != 0f || ck.zoom != 0f)
            {
                v3Yaw += ck.yaw * dt;
                v3Pitch = Mathf.Clamp(v3Pitch + ck.pitch * dt, -89.5f, 89.5f);
                if (ck.zoom != 0f) v3Zoom = Mathf.Clamp(v3Zoom * Mathf.Pow(CamZoomRate, -ck.zoom * dt), 0.35f, 3f);
                v3IdleUntil = Time.unscaledTime + 3f;
            }
            if (ck.reset || ck.frame) { V3GlideTo(35f, 28f, 1f); v3IdleUntil = Time.unscaledTime + 3f; }
            if (ck.view >= 0)
            {
                CamViewAngles(ck.view, out float vy, out float vp, out string vname);
                V3GlideTo(vy, Mathf.Clamp(vp, -89.5f, 89.5f), v3Zoom);
                v3IdleUntil = Time.unscaledTime + 8f;
                SetStatus($"View: {vname}  (C cycles views; Home resets)", true);
            }
            if (v3Glide)
            {
                float k = 1f - Mathf.Exp(-CamGlide * dt);
                bool done = GlideAngle(ref v3Yaw, v3YawGoal, k);
                done &= GlideValue(ref v3Pitch, v3PitchGoal, k, 0.05f);
                done &= GlideValue(ref v3Zoom, v3ZoomGoal, k, 0.002f);
                if (done) v3Glide = false;
                v3IdleUntil = Mathf.Max(v3IdleUntil, Time.unscaledTime + 1f);
            }
            else if (Time.unscaledTime > v3IdleUntil) v3Yaw += Time.unscaledDeltaTime * 10f;   // slow auto-rotate
        }
        if (v3Yaw > 360f) v3Yaw -= 360f; else if (v3Yaw < 0f) v3Yaw += 360f;
    }

    void V3GlideTo(float yaw, float pitch, float zoom)
    {
        v3YawGoal = yaw; v3PitchGoal = pitch; v3ZoomGoal = zoom; v3Glide = true;
    }

    void V3Render()
    {
        if (v3Stage == null || v3Cam == null || v3Image == null) return;
        var rect = v3Image.rectTransform.rect;
        int w = Mathf.Clamp(Mathf.RoundToInt(rect.width), 64, 2048), h = Mathf.Clamp(Mathf.RoundToInt(rect.height), 64, 2048);
        if (v3Rt == null || Mathf.Abs(v3Rt.width - w) > 8 || Mathf.Abs(v3Rt.height - h) > 8)
        {
            if (v3Rt != null) { v3Cam.targetTexture = null; v3Rt.Release(); Destroy(v3Rt); }
            v3Rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32) { name = "ShipDesigner3DRT", antiAliasing = 1, hideFlags = HideFlags.DontSave };
            v3Rt.Create();
            v3Image.texture = v3Rt;
        }
        if (v3Model == null)
        {
            // Nothing to show (empty design, still building): keep the last frame / plain background.
            if (v3ShownLayout == null) return;
        }

        Vector3 centre = v3Stage.position;
        Quaternion orbit = Quaternion.Euler(v3Pitch, v3Yaw + 180f, 0f);
        float fovHalf = v3Cam.fieldOfView * 0.5f * Mathf.Deg2Rad;
        float aspect = (float)w / h;
        float fit = v3Radius / Mathf.Sin(Mathf.Min(fovHalf, Mathf.Atan(Mathf.Tan(fovHalf) * aspect)));
        float dist = fit * 1.05f * v3Zoom;
        var ct = v3Cam.transform;
        ct.position = centre + orbit * (Vector3.back * dist);
        ct.rotation = Quaternion.LookRotation(centre - ct.position, Vector3.up);
        v3Cam.aspect = aspect;
        v3Cam.farClipPlane = dist + v3Radius * 4f;
        V3FlyPlace(ct);   // a flying camera overrides the orbit pose
        v3Cam.nearClipPlane = Mathf.Max(0.02f, dist - v3Radius * 3f);

        float d = Mathf.Max(1f, dist * 1.2f);
        V3PlaceLight(v3Key, centre + (ct.up * 0.85f - ct.right * 0.75f - ct.forward * 0.9f).normalized * d, d, 1.6f);
        V3PlaceLight(v3Rim, centre + (ct.forward * 1.0f + ct.up * 0.55f + ct.right * 0.5f).normalized * d, d, 2.0f);
        V3PlaceLight(v3Fill, centre + (-ct.up * 0.6f + ct.right * 0.6f - ct.forward * 0.7f).normalized * d, d, 0.5f);
        for (int i = 0; i < v3Glows.Count; i++)
            if (v3Glows[i] != null) v3Glows[i].rotation = Quaternion.LookRotation(v3Glows[i].position - ct.position, ct.up);

        v3Cam.targetTexture = v3Rt;
        v3Stage.gameObject.SetActive(true);
        v3Cam.Render();
        v3Stage.gameObject.SetActive(false);
    }

    static void V3PlaceLight(Light l, Vector3 at, float d, float irradiance)
    {
        if (l == null) return;
        l.transform.position = at;
        l.range = d * 3f;
        l.intensity = irradiance * d * d;
    }
}

/// The View 3D render: press (orbit drag), wheel (zoom), double-click (reset).
/// 2026-12-14: left, right and MIDDLE presses all start the orbit drag (explicitly; any other button is ignored).
public class View3DInput : MonoBehaviour, IPointerDownHandler, IScrollHandler, IPointerClickHandler
{
    public System.Action onDown, onDoubleClick;
    public System.Action<float> onScroll;
    public void OnPointerDown(PointerEventData e)
    {
        if (onDown == null) return;
        if (e.button == PointerEventData.InputButton.Left || e.button == PointerEventData.InputButton.Right
            || e.button == PointerEventData.InputButton.Middle) onDown();
    }
    public void OnScroll(PointerEventData e) { if (onScroll != null) onScroll(e.scrollDelta.y); }
    public void OnPointerClick(PointerEventData e) { if (e.clickCount == 2 && onDoubleClick != null) onDoubleClick(); }
}
