using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using UnityEngine.Rendering.Universal;
using TMPro;

// ============================================================================================
// SHIP DESIGNER — 3D LATTICE BUILD VIEW (2026-12-14, MASTER-OUTLINE §9; plan:
// dev-requests/planning/2026-12-14-designer-3d-plan.md §4)
//
// The designer's middle area is now a 3D build view of the design's LATTICE (ShipDesign: x stern→bow,
// y port→starboard, z layer, + = up). The old 2D board is still there underneath as "Plan": the top-down
// view of the ACTIVE LAYER, with all its tile art. The "3D | Plan" button on the slice bar swaps them.
//
// LAYERED BUILD MODE. You build on one SLICE of the lattice at a time. The default axis is horizontal (Z):
// the slice is a layer (layerZ). The X / Y axis toggles turn the slice upright: X = a frame across the ship
// at one station (fixed x), Y = a profile along the keel (fixed y). "−" / "+" (or PageDown / PageUp) step the
// slice. The pointer is ray-cast onto the slice's mid-plane to pick the cell, and every edit goes through the
// window's lattice edit core (PressCell / PointerOver / StrokeTo / EndStroke in ShipDesignerWindow.cs), so
// painting, erasing, Move, Ctrl+click pick and Mirror behave exactly as on the Plan board.
//
// CONTROLS (build view): left-drag paints, right-drag erases, MIDDLE-drag or W/A/S/D orbits the camera
// around the lattice centre (yaw + clamped pitch only, never roll), the wheel zooms, Shift+wheel over a
// weapon turns its arc, R turns a directional piece (drive, shaped armour) 90° (Shift+R pitches it),
// PageUp / PageDown step the slice, Shift+PageUp / PageDown nudge the whole design a layer. "View" on the
// slice bar resets the camera.
//
// DRAWING. A disabled perspective camera on its own off-world stage renders into a RenderTexture shown in a
// RawImage (the View 3D technique; the stage is active only inside Camera.Render). Every cell is a cube in
// its component's colour, faces shaded by direction (unlit materials, one per colour, cached); faces between
// two cells are skipped. Cells OFF the slice are dimmed, and the cells between the slice and the camera are
// drawn as a faint ghost so the slice is never hidden. Red = a system that must face space and doesn't;
// amber = cut off from the main hull; the hovered system is lit. The slice carries a thin grid. The mesh is
// rebuilt only when something it shows changes (l3Dirty, set by RefreshGrid after every edit / hover).
//
// CLEANUP: everything made here (stage, camera, RenderTexture, meshes, materials) is destroyed when the
// window is destroyed (CloseLattice from OnDestroy). While the designer is closed nothing renders.
// ============================================================================================
public partial class ShipDesignerWindow
{
    enum SliceAxis { Z, X, Y }

    static readonly Vector3 L3StageOrigin = new Vector3(0f, -30000f, 33000f);
    const float L3CX = ShipDesign.CanvasW * 0.5f, L3CY = ShipDesign.CanvasH * 0.5f;

    bool l3On = true;                    // the 3D build view (default) vs the Plan board
    SliceAxis sliceAxis = SliceAxis.Z;   // the outline's default: horizontal layers
    int layerZ;                          // the active layer: Z slices and the Plan board
    int sliceX = ShipDesign.CanvasW / 2, sliceY = ShipDesign.CanvasH / 2;
    bool l3Dirty = true;

    RectTransform l3Panel, l3Bar;
    RawImage l3Image;
    TMP_Text l3SliceLabel, l3Help;
    UnityEngine.UI.Button l3ViewButton, l3AxisZ, l3AxisX, l3AxisY;
    UnityEngine.UI.Button l3MirX, l3MirY, l3MirZ;

    Transform l3Stage;
    Camera l3Cam;
    RenderTexture l3Rt;
    GameObject l3Solid, l3Ghost, l3Grid, l3CursorGo;
    readonly List<GameObject> l3MirrorGos = new List<GameObject>();   // a cursor per mirror copy (up to 7)
    // P3 mirror planes: one quad per axis (X red, Y green, Z blue) and four draggable corner tabs each.
    readonly GameObject[] l3Planes = new GameObject[3];
    readonly GameObject[,] l3Tabs = new GameObject[3, 4];
    readonly Material[] l3PlaneMats = new Material[3], l3TabMats = new Material[3];
    int l3DragAxis = -1;                 // 0 X, 1 Y, 2 Z while a corner tab is being dragged
    int l3DragStart2;
    Vector2 l3DragStartUv, l3DragAxisPx;
    Mesh l3SolidMesh, l3GhostMesh, l3GridMesh;
    Material l3GhostMat, l3GridMat, l3CursorMat, l3MirrorMat;
    readonly Dictionary<int, Material> l3Mats = new Dictionary<int, Material>();

    float l3Yaw = 35f, l3Pitch = 38f, l3Dist = 52f;
    /// Where the orbit centre has been slid to (Shift+WASD, Shift+middle-drag, F), flat in stage space.
    Vector3 l3Pan;
    /// A view gliding into place (Home, F, C, numpad): the goals, until it arrives or a key / drag takes over.
    bool l3Glide; float l3YawGoal, l3PitchGoal, l3DistGoal; Vector3 l3PanGoal;
    bool l3Orbiting, l3PointerIn;
    Vector3 l3LastMouse;
    int l3CutSide;                       // which side of the slice the camera is on (the ghosted side)
    Vector3Int l3LastCell = new Vector3Int(-1, -1, 0);

    // ---- hooks (called from ShipDesignerWindow.cs) ------------------------------------------------
    /// Every frame from Update, after the 2D board exists. Builds the panel lazily (EnsureGrid clears the
    /// grid area the first time it runs), then input, mesh and render while the build view is up.
    void TickLattice()
    {
        if (!IsOpen || working == null || gridHolder == null || board == null) return;
        if (l3Bar == null) L3BuildUi();
        bool show = l3On && !v3On;
        if (l3Panel.gameObject.activeSelf != show) l3Panel.gameObject.SetActive(show);
        if (l3Bar.gameObject.activeSelf == v3On) l3Bar.gameObject.SetActive(!v3On);   // View 3D (the model) has its own bar
        if (v3On) return;
        L3Keys();
        if (!l3On) return;
        L3EnsureStage();
        if (l3DragAxis >= 0) L3TabDrag(); else L3Pointer();
        L3Orbit();
        int side = L3CameraSide();
        if (side != l3CutSide) { l3CutSide = side; l3Dirty = true; }
        if (l3Dirty) { l3Dirty = false; L3Rebuild(); }
        L3PlaceCursors();   // every frame: cheap, and the mesh is only rebuilt when the design / slice changes
        L3UpdatePreview();  // 2026-12-14 designer pieces: the selected piece under the cursor (rebuilt on change only)
        L3PlaceMirrors();
        L4Tick();           // blueprint box, lattice fade + valid dots, arcs, forward arrow
        L3Render();
    }

    /// A design was loaded or started: back to its middle layer and a fresh camera.
    void LatticeOnLoad()
    {
        layerZ = 0;
        sliceX = ShipDesign.CanvasW / 2; sliceY = ShipDesign.CanvasH / 2;
        if (working != null && working.Bounds(out int x0, out int y0, out int x1, out int y1)) { sliceX = (x0 + x1) / 2; sliceY = (y0 + y1) / 2; }
        l3Dirty = true;
        L3RefreshBar();
    }

    /// Destroy everything the build view made (window destroyed).
    void CloseLattice()
    {
        if (l3Rt != null)
        {
            if (l3Cam != null) l3Cam.targetTexture = null;
            if (l3Image != null) l3Image.texture = null;
            l3Rt.Release();
            Destroy(l3Rt);
            l3Rt = null;
        }
        if (l3Stage != null) { Destroy(l3Stage.gameObject); l3Stage = null; l3Cam = null; }
        CloseBlueprint();
        ClosePieces();
        if (l3SolidMesh != null) { Destroy(l3SolidMesh); l3SolidMesh = null; }
        if (l3GhostMesh != null) { Destroy(l3GhostMesh); l3GhostMesh = null; }
        if (l3GridMesh != null) { Destroy(l3GridMesh); l3GridMesh = null; }
        CloseSynergyLinks();   // 2026-12-14 synergy
        foreach (var m in l3Mats.Values) if (m != null) Destroy(m);
        l3Mats.Clear();
        if (l3GhostMat != null) { Destroy(l3GhostMat); l3GhostMat = null; }
        if (l3GridMat != null) { Destroy(l3GridMat); l3GridMat = null; }
        if (l3CursorMat != null) { Destroy(l3CursorMat); l3CursorMat = null; }
        if (l3MirrorMat != null) { Destroy(l3MirrorMat); l3MirrorMat = null; }
        for (int a = 0; a < 3; a++)
        {
            if (l3PlaneMats[a] != null) { Destroy(l3PlaneMats[a]); l3PlaneMats[a] = null; }
            if (l3TabMats[a] != null) { Destroy(l3TabMats[a]); l3TabMats[a] = null; }
        }
        l3MirrorGos.Clear();
    }

    // ---- UI -----------------------------------------------------------------------------------------
    void L3BuildUi()
    {
        // The render panel covers the Plan board (same parent, drawn after it).
        var panelGo = UIFactory.NewUI(gridHolder, "Lattice3D");
        l3Panel = panelGo.GetComponent<RectTransform>();
        UIFactory.Stretch(l3Panel);
        panelGo.AddComponent<Image>().color = new Color(0.02f, 0.03f, 0.05f, 1f);
        var imgGo = UIFactory.NewUI(l3Panel, "Render");
        l3Image = imgGo.AddComponent<RawImage>();
        l3Image.color = Color.white;
        UIFactory.Stretch(l3Image.rectTransform);
        var input = imgGo.AddComponent<LatticeInput>();
        input.onDown = L3Down;
        input.onUp = EndStroke;
        input.onEnter = () => l3PointerIn = true;
        input.onExit = () => l3PointerIn = false;
        input.onScroll = L3Scroll;
        l3Help = UIFactory.Text(l3Panel, "", UITheme.SmallSize - 1, UITheme.SubText, TextAlignmentOptions.TopLeft);
        l3Help.raycastTarget = false;
        UIFactory.Stretch(l3Help.rectTransform, 8f, 8f, 6f, 40f);
        l3Help.text = "<color=#9FB4C8>3D build: left-drag paints on the slice, right-drag erases · " +
                      "<b>Camera</b>: W S tilt, A D orbit, Q E (or wheel) zoom, Shift+W A S D (or Shift+middle-drag) slide, middle-drag orbits · " +
                      "F frames the piece under the cursor · Home resets · C cycles top / bow / side (numpad 7 1 3, Ctrl for the far side) · <b>G</b> fly mode · " +
                      "Shift+wheel turns a weapon · R / Shift+R turn the piece under the cursor, else the brush (see-through preview) · " +
                      "PageUp / PageDown step the slice (Shift: move the ship a layer)</color>";

        // The slice bar, bottom-left of the grid area, over both views.
        var bar = UIFactory.NewUI(gridHolder, "SliceBar");
        l3Bar = bar.GetComponent<RectTransform>();
        l3Bar.anchorMin = new Vector2(0f, 0f); l3Bar.anchorMax = new Vector2(1f, 0f); l3Bar.pivot = new Vector2(0f, 0f);
        l3Bar.offsetMin = new Vector2(6f, 6f); l3Bar.offsetMax = new Vector2(-6f, 34f);
        var h = bar.AddComponent<HorizontalLayoutGroup>();
        h.spacing = 4; h.childControlWidth = true; h.childControlHeight = true; h.childForceExpandWidth = false; h.childForceExpandHeight = true;
        h.childAlignment = TextAnchor.LowerLeft;
        l3ViewButton = Btn(bar.transform, "Plan", L3ToggleView, 54f);
        // 2026-12-14: one click back to the same whole-ship view every time (the Home key does the same),
        // and fly mode for getting in among the pieces (G).
        var home = Btn(bar.transform, "⌂ Home", CameraHome, 64f);
        UIFactory.Tooltip(home.gameObject, "Back to the whole ship from the same three-quarter angle, every time (Home key). Also leaves fly mode.");
        var fly = Btn(bar.transform, "Fly", ToggleFly, 40f);
        UIFactory.Tooltip(fly.gameObject, "Fly mode (G): W A S D fly, E / Q rise / sink, middle-drag looks, Shift fast. You can keep building while flying.");
        UIFactory.Tooltip(l3ViewButton.gameObject, "Swap the 3D build view and the Plan board (the top-down view of the active layer, with the tile art).");
        l3AxisZ = Btn(bar.transform, "Z", () => L3SetAxis(SliceAxis.Z), 30f);
        UIFactory.Tooltip(l3AxisZ.gameObject, "Build in horizontal LAYERS (the default). The Plan board always shows the active layer.");
        l3AxisX = Btn(bar.transform, "X", () => L3SetAxis(SliceAxis.X), 30f);
        UIFactory.Tooltip(l3AxisX.gameObject, "Build on an upright FRAME across the ship (one station from stern to bow).");
        l3AxisY = Btn(bar.transform, "Y", () => L3SetAxis(SliceAxis.Y), 30f);
        UIFactory.Tooltip(l3AxisY.gameObject, "Build on an upright PROFILE along the keel (one line from port to starboard).");
        Btn(bar.transform, "-", () => L3StepSlice(-1), 28f);
        l3SliceLabel = UIFactory.Text(bar.transform, "", UITheme.SmallSize, UITheme.Text, TextAlignmentOptions.Center);
        Width(l3SliceLabel.gameObject, 118f);
        Btn(bar.transform, "+", () => L3StepSlice(1), 28f);
        var fit = Btn(bar.transform, "View", L3ResetView, 46f);
        UIFactory.Tooltip(fit.gameObject, "Back to the three-quarter view of the lattice.");
        // P3: the three mirror planes (the tool row's "Mirror" is the Y plane too).
        Spacer(bar.transform, 10f);
        var ml = UIFactory.Text(bar.transform, "<color=#9FB4C8>Mirror</color>", UITheme.SmallSize, UITheme.Text, TextAlignmentOptions.Right);
        Width(ml.gameObject, 46f);
        l3MirX = Btn(bar.transform, "X", () => ToggleMirrorAxis(1), 30f);
        UIFactory.Tooltip(l3MirX.gameObject, "Mirror FORE-AFT (red plane across the ship): build the bow and the stern follows. Drag a corner tab of the plane in 3D to move it (half a cell a step: through cell centres or between cells).");
        l3MirY = Btn(bar.transform, "Y", () => ToggleMirrorAxis(2), 30f);
        UIFactory.Tooltip(l3MirY.gameObject, "Mirror PORT-STARBOARD (green plane along the keel) — the classic ship symmetry. Same as the tool row's Mirror.");
        l3MirZ = Btn(bar.transform, "Z", () => ToggleMirrorAxis(4), 30f);
        UIFactory.Tooltip(l3MirZ.gameObject, "Mirror DORSAL-VENTRAL (blue horizontal plane): build the top and the belly follows.");
        L4BarButtons(bar.transform);   // P4: Lattice, Snap (ShipDesignerWindow.Blueprint.cs)
        L3RefreshBar();
    }

    void L3RefreshBar()
    {
        if (l3Bar == null) return;
        l3Bar.SetAsLastSibling();
        var t = l3ViewButton != null ? l3ViewButton.GetComponentInChildren<TMP_Text>() : null;
        if (t != null) t.text = l3On ? "Plan" : "3D";
        if (l3AxisZ != null) l3AxisZ.GetComponent<Image>().color = sliceAxis == SliceAxis.Z || !l3On ? UITheme.ButtonActive : UITheme.ButtonBg;
        if (l3AxisX != null) l3AxisX.GetComponent<Image>().color = sliceAxis == SliceAxis.X && l3On ? UITheme.ButtonActive : UITheme.ButtonBg;
        if (l3AxisY != null) l3AxisY.GetComponent<Image>().color = sliceAxis == SliceAxis.Y && l3On ? UITheme.ButtonActive : UITheme.ButtonBg;
        if (l3MirX != null) l3MirX.GetComponent<Image>().color = mirrorX ? Shade(MirrorColX, 0.6f) : UITheme.ButtonBg;
        if (l3MirY != null) l3MirY.GetComponent<Image>().color = mirror ? Shade(MirrorColY, 0.5f) : UITheme.ButtonBg;
        if (l3MirZ != null) l3MirZ.GetComponent<Image>().color = mirrorZ ? Shade(MirrorColZ, 0.6f) : UITheme.ButtonBg;
        L4RefreshBar();
        if (l3SliceLabel != null)
        {
            if (!l3On || sliceAxis == SliceAxis.Z) l3SliceLabel.text = $"<color=#9FB4C8>Layer</color> {layerZ:+0;-0;0}";
            else if (sliceAxis == SliceAxis.X) l3SliceLabel.text = $"<color=#9FB4C8>Frame</color> x {sliceX + 1}";
            else l3SliceLabel.text = $"<color=#9FB4C8>Profile</color> y {sliceY + 1}";
        }
    }

    static Color Shade(Color c, float k) => new Color(c.r * k, c.g * k, c.b * k, 1f);

    void L3ToggleView()
    {
        l3On = !l3On;
        stroke = Stroke.None;
        hover = NoCell;
        l3Dirty = true;
        L3RefreshBar();
        RefreshGrid();
        UpdateHover();
    }

    void L3SetAxis(SliceAxis a)
    {
        if (!l3On) { l3On = true; }
        sliceAxis = a;
        stroke = Stroke.None;
        l3Dirty = true;
        L3RefreshBar();
        SetStatus(a == SliceAxis.Z ? $"Building on layer {layerZ:+0;-0;0}." : a == SliceAxis.X ? $"Building on the frame at x {sliceX + 1}." : $"Building on the profile at y {sliceY + 1}.", true);
    }

    /// Step the active slice. The Plan board follows the layer.
    void L3StepSlice(int dir)
    {
        if (!l3On || sliceAxis == SliceAxis.Z)
        {
            int to = Mathf.Clamp(layerZ + dir, ShipDesign.LayerMin, ShipDesign.LayerMax);
            if (to == layerZ) { SetStatus("That is the last layer of the lattice.", false); return; }
            layerZ = to;
            RefreshGrid();   // the Plan board shows the new layer
        }
        else if (sliceAxis == SliceAxis.X) sliceX = Mathf.Clamp(sliceX + dir, 0, ShipDesign.CanvasW - 1);
        else sliceY = Mathf.Clamp(sliceY + dir, 0, ShipDesign.CanvasH - 1);
        stroke = Stroke.None;
        l3Dirty = true;
        L3RefreshBar();
        UpdateHover();
    }

    void L3ResetView()
    {
        l3Yaw = 35f; l3Pitch = 38f;
        l3Dist = 52f;
        l3Pan = Vector3.zero; l3Glide = false;
        if (working != null && working.Bounds(out int x0, out int y0, out int x1, out int y1))
        {
            l3Dist = Mathf.Clamp(Mathf.Max(x1 - x0, y1 - y0) * 2.2f + 14f, 16f, 110f);
            // Centre on the SHIP, not the lattice: a design built toward one end used to sit off to the side.
            l3Pan = new Vector3((y0 + y1 + 1) * 0.5f - L3CY, 0f, (x0 + x1 + 1) * 0.5f - L3CX);
        }
    }

    // ---- input --------------------------------------------------------------------------------------
    /// Keys that work in both views while the designer has focus: slice step, vertical nudge, piece turn.
    void L3Keys()
    {
        if (stroke != Stroke.None || !KeysFocus()) return;
        L5ShapeKeys();   // 2026-12-14 hull shapes: [ ] shape, K auto-orient, Alt+R roll (ShipDesignerWindow.Shapes.cs)
        if (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl) || Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt)) return;
        bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
        int step = Input.GetKeyDown(KeyCode.PageUp) ? 1 : Input.GetKeyDown(KeyCode.PageDown) ? -1 : 0;
        if (step != 0)
        {
            if (shift)
            {
                if (!ShiftDesign(0, 0, step)) SetStatus("Can't nudge that way: part of the design would leave the lattice.", false);
            }
            else L3StepSlice(step);
        }
        // 2026-12-14 designer pieces: R / Shift+R turn the piece under the cursor (a drive, structure or a shaped
        // plate: yaw / pitch; a gun: its facing ±90°), its mirror twins with it; over anything else they turn
        // the BRUSH, so the next piece goes down already turned (the preview shows it).
        if (Input.GetKeyDown(KeyCode.R))
        {
            if (!(IsCell(hover) && RotatePlacedPiece(hover, shift))) RotateBrush(shift);
        }
    }

    void L3Down(PointerEventData.InputButton button)
    {
        if (button == PointerEventData.InputButton.Middle)
        {
            l3Orbiting = true; l3LastMouse = Input.mousePosition;
            return;
        }
        if (button == PointerEventData.InputButton.Left && L3HitTab(out int axis)) { L3BeginTabDrag(axis); return; }
        if (!L3PointerCell(out Vector3Int cell)) return;
        l3LastCell = cell;
        PressCell(button == PointerEventData.InputButton.Left ? L4Snap(cell) : cell, button);
    }

    void L3Scroll(float delta)
    {
        bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
        if (shift && L3PointerCell(out Vector3Int cell) && TurnFacingAt(cell, delta)) return;
        if (l3Fly) { L3FlyScroll(delta); return; }
        l3Glide = false;
        l3Dist = Mathf.Clamp(l3Dist * (delta > 0f ? 0.88f : 1.14f), 8f, 140f);
    }

    /// The pointer over the render: the cell under it on the slice, fed to the edit core when it changes.
    void L3Pointer()
    {
        if (!l3PointerIn && stroke == Stroke.None)
        {
            if (IsCell(l3LastCell)) { l3LastCell = NoCell; if (IsCell(hover)) { hover = NoCell; hoverPending = true; } }
            return;
        }
        if (!L3PointerCell(out Vector3Int cell)) return;
        if (cell == l3LastCell) return;
        l3LastCell = cell;
        PointerOver(L4Snap(cell));   // P4 magnetic snap (hover / press only, never mid-stroke)
    }

    void L3Orbit()
    {
        if (L3FlyUpdate()) return;   // G: fly mode (ShipDesignerWindow.FlyCam.cs) owns the camera this frame
        if (l3Orbiting)
        {
            if (!Input.GetMouseButton(2)) l3Orbiting = false;
            else
            {
                Vector3 m = Input.mousePosition;
                Vector3 dm = m - l3LastMouse;
                l3LastMouse = m;
                l3Glide = false;
                if (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift))
                {
                    // Shift + middle-drag slides the view: the lattice follows the hand ("grab and drag").
                    Quaternion flat = Quaternion.Euler(0f, l3Yaw + 180f, 0f);
                    l3Pan -= (flat * Vector3.right * dm.x + flat * Vector3.forward * dm.y) * (l3Dist * 0.0022f);
                    L3ClampPan();
                }
                else
                {
                    l3Yaw += dm.x * 0.4f;
                    l3Pitch = Mathf.Clamp(l3Pitch - dm.y * 0.3f, -89.5f, 89.5f);
                }
            }
        }
        // KEYBOARD CAMERA (ShipDesignerWindow.CameraKeys.cs): W/S tilt, A/D orbit, Q/E zoom, Shift+WASD slide,
        // F frame the piece under the cursor, Home reset, C / numpad views. Yaw and pitch only, never roll.
        var ck = ReadCameraKeys(true);
        float dt = Time.unscaledDeltaTime;
        if (ck.anyManual) l3Glide = false;
        l3Yaw += ck.yaw * dt;
        l3Pitch = Mathf.Clamp(l3Pitch + ck.pitch * dt, -89.5f, 89.5f);
        if (ck.zoom != 0f) l3Dist = Mathf.Clamp(l3Dist * Mathf.Pow(CamZoomRate, -ck.zoom * dt), 8f, 140f);
        if (ck.panRight != 0f || ck.panForward != 0f)
        {
            Quaternion flat = Quaternion.Euler(0f, l3Yaw + 180f, 0f);
            l3Pan += (flat * Vector3.right * ck.panRight + flat * Vector3.forward * ck.panForward) * (CamPanRate * l3Dist * dt);
            L3ClampPan();
        }
        if (ck.reset || (ck.frame && !IsCell(hover)))
        {
            float y = l3Yaw, p = l3Pitch, d = l3Dist; Vector3 pan = l3Pan;
            L3ResetView();
            L3GlideTo(l3Yaw, l3Pitch, l3Dist, l3Pan);
            l3Yaw = y; l3Pitch = p; l3Dist = d; l3Pan = pan;
            l3Glide = true;
            SetStatus("View reset: the whole ship.", true);
        }
        else if (ck.frame)
        {
            var c = new Vector3(hover.y + 0.5f - L3CY, 0f, hover.x + 0.5f - L3CX);
            L3GlideTo(l3Yaw, l3Pitch, Mathf.Min(l3Dist, 30f), c);
        }
        if (ck.view >= 0)
        {
            CamViewAngles(ck.view, out float vy, out float vp, out string vname);
            L3GlideTo(vy, vp, l3Dist, l3Pan);
            SetStatus($"View: {vname}  (C cycles views; Home resets)", true);
        }
        if (l3Glide)
        {
            float k = 1f - Mathf.Exp(-CamGlide * dt);
            bool done = GlideAngle(ref l3Yaw, l3YawGoal, k);
            done &= GlideValue(ref l3Pitch, l3PitchGoal, k, 0.05f);
            done &= GlideValue(ref l3Dist, l3DistGoal, k, 0.02f);
            Vector3 pd = l3PanGoal - l3Pan;
            if (pd.sqrMagnitude < 1e-4f) l3Pan = l3PanGoal; else { l3Pan += pd * k; done = false; }
            if (done) l3Glide = false;
        }
        if (l3Yaw > 360f) l3Yaw -= 360f; else if (l3Yaw < 0f) l3Yaw += 360f;
    }

    void L3GlideTo(float yaw, float pitch, float dist, Vector3 pan)
    {
        l3YawGoal = yaw; l3PitchGoal = Mathf.Clamp(pitch, -89.5f, 89.5f); l3DistGoal = Mathf.Clamp(dist, 8f, 140f);
        l3PanGoal = new Vector3(Mathf.Clamp(pan.x, -L3CY, L3CY), 0f, Mathf.Clamp(pan.z, -L3CX, L3CX));
        l3Glide = true;
    }

    /// The orbit centre stays over the lattice: sliding can't lose the ship off into empty space.
    void L3ClampPan()
    {
        l3Pan = new Vector3(Mathf.Clamp(l3Pan.x, -L3CY, L3CY), 0f, Mathf.Clamp(l3Pan.z, -L3CX, L3CX));
    }

    /// The lattice cell under the pointer on the active slice's mid-plane (false off the render, off the
    /// lattice, or looking along the plane).
    bool L3PointerCell(out Vector3Int cell)
    {
        cell = NoCell;
        if (l3Cam == null || l3Image == null || l3Stage == null) return false;
        var rt = l3Image.rectTransform;
        var canvas = rt.GetComponentInParent<Canvas>();
        Camera uiCam = null;
        if (canvas != null && canvas.rootCanvas.renderMode != RenderMode.ScreenSpaceOverlay) uiCam = canvas.rootCanvas.worldCamera;
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rt, Input.mousePosition, uiCam, out Vector2 local)) return false;
        var r = rt.rect;
        if (r.width < 1f || r.height < 1f) return false;
        float u = (local.x - r.xMin) / r.width, v = (local.y - r.yMin) / r.height;
        if (u < 0f || u > 1f || v < 0f || v > 1f) return false;
        Ray ray = l3Cam.ViewportPointToRay(new Vector3(u, v, 0f));
        Vector3 o = l3Stage.position;
        Plane plane;
        if (!l3On || sliceAxis == SliceAxis.Z) plane = new Plane(Vector3.up, o + Vector3.up * layerZ);
        else if (sliceAxis == SliceAxis.X) plane = new Plane(Vector3.forward, o + Vector3.forward * (sliceX + 0.5f - L3CX));
        else plane = new Plane(Vector3.right, o + Vector3.right * (sliceY + 0.5f - L3CY));
        if (!plane.Raycast(ray, out float enter) || enter <= 0f) return false;
        Vector3 p = ray.GetPoint(enter) - o;
        int x = Mathf.FloorToInt(p.z + L3CX), y = Mathf.FloorToInt(p.x + L3CY), z = Mathf.RoundToInt(p.y);
        if (sliceAxis == SliceAxis.Z) z = layerZ;
        else if (sliceAxis == SliceAxis.X) x = sliceX;
        else y = sliceY;
        if (!ShipDesign.InLattice(x, y, z)) return false;
        cell = new Vector3Int(x, y, z);
        return true;
    }

    /// Is a cell on the active slice?
    bool OnSlice(int x, int y, int z)
        => sliceAxis == SliceAxis.Z ? z == layerZ : sliceAxis == SliceAxis.X ? x == sliceX : y == sliceY;

    /// +1 / −1: which side of the slice the camera is on (cells on that side are ghosted). 0 = can't tell yet.
    int L3CameraSide()
    {
        if (l3Cam == null || l3Stage == null) return 0;
        Vector3 c = l3Cam.transform.position - l3Stage.position;
        if (sliceAxis == SliceAxis.Z) return c.y >= layerZ ? 1 : -1;
        if (sliceAxis == SliceAxis.X) return c.z >= sliceX + 0.5f - L3CX ? 1 : -1;
        return c.x >= sliceY + 0.5f - L3CY ? 1 : -1;
    }

    /// Is this cell between the slice and the camera (drawn as a ghost)?
    bool Ghosted(int x, int y, int z)
    {
        if (l3CutSide == 0) return false;
        int d = sliceAxis == SliceAxis.Z ? z - layerZ : sliceAxis == SliceAxis.X ? x - sliceX : y - sliceY;
        return d != 0 && System.Math.Sign(d) == l3CutSide;
    }

    // ---- stage --------------------------------------------------------------------------------------
    void L3EnsureStage()
    {
        if (l3Stage != null) return;
        l3Stage = new GameObject("ShipDesignerLatticeStage").transform;
        l3Stage.position = L3StageOrigin;
        var camGo = new GameObject("ShipDesignerLatticeCam");
        camGo.transform.SetParent(l3Stage, false);
        l3Cam = camGo.AddComponent<Camera>();
        l3Cam.enabled = false;                    // rendered on demand only
        l3Cam.clearFlags = CameraClearFlags.SolidColor;
        l3Cam.backgroundColor = new Color(0.02f, 0.03f, 0.05f, 1f);
        l3Cam.fieldOfView = 32f;
        l3Cam.nearClipPlane = 0.1f;
        l3Cam.farClipPlane = 600f;
        l3Cam.allowMSAA = false;
        l3Cam.useOcclusionCulling = false;
        var data = l3Cam.GetUniversalAdditionalCameraData();
        if (data != null)
        {
            data.renderPostProcessing = false;
            data.antialiasing = AntialiasingMode.FastApproximateAntialiasing;
            data.renderShadows = false;
        }
        l3Solid = L3MeshObject("Cells", out l3SolidMesh);
        l3Ghost = L3MeshObject("Ghost", out l3GhostMesh);
        l3Grid = L3MeshObject("SliceGrid", out l3GridMesh);
        l3GhostMat = L3Transparent(new Color(0.62f, 0.74f, 0.92f, 0.10f));
        l3GridMat = L3Transparent(new Color(0.70f, 0.82f, 1f, 0.16f));
        l3Ghost.GetComponent<MeshRenderer>().sharedMaterial = l3GhostMat;
        l3Grid.GetComponent<MeshRenderer>().sharedMaterial = l3GridMat;
        l3CursorMat = L3Transparent(new Color(1f, 1f, 1f, 0.35f));
        l3MirrorMat = L3Transparent(new Color(1f, 1f, 1f, 0.25f));
        l3CursorGo = SpaceMaterials.Primitive(PrimitiveType.Cube, l3Stage, "Cursor");
        l3CursorGo.GetComponent<Renderer>().sharedMaterial = l3CursorMat;
        l3CursorGo.transform.localScale = Vector3.one * 1.06f;
        l3MirrorGos.Clear();
        for (int i = 0; i < 7; i++)
        {
            var mg = SpaceMaterials.Primitive(PrimitiveType.Cube, l3Stage, "MirrorCursor");
            mg.GetComponent<Renderer>().sharedMaterial = l3MirrorMat;
            mg.transform.localScale = Vector3.one * 1.04f;
            mg.SetActive(false);
            l3MirrorGos.Add(mg);
        }
        Color[] pc = { MirrorColX, MirrorColY, MirrorColZ };
        for (int a = 0; a < 3; a++)
        {
            l3PlaneMats[a] = L3Transparent(new Color(pc[a].r, pc[a].g, pc[a].b, 0.16f));
            l3TabMats[a] = L3Transparent(new Color(pc[a].r, pc[a].g, pc[a].b, 0.85f));
            l3Planes[a] = SpaceMaterials.Primitive(PrimitiveType.Quad, l3Stage, "MirrorPlane");
            l3Planes[a].GetComponent<Renderer>().sharedMaterial = l3PlaneMats[a];
            l3Planes[a].SetActive(false);
            for (int k = 0; k < 4; k++)
            {
                var tab = SpaceMaterials.Primitive(PrimitiveType.Cube, l3Stage, "MirrorTab");
                tab.GetComponent<Renderer>().sharedMaterial = l3TabMats[a];
                tab.transform.localScale = Vector3.one * 0.9f;
                tab.SetActive(false);
                l3Tabs[a, k] = tab;
            }
        }
        l3Stage.gameObject.SetActive(false);
        L3ResetView();
    }

    GameObject L3MeshObject(string name, out Mesh mesh)
    {
        var go = new GameObject("Lattice" + name);
        go.transform.SetParent(l3Stage, false);
        mesh = new Mesh { name = "Lattice" + name };
        mesh.MarkDynamic();
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var mr = go.AddComponent<MeshRenderer>();
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;
        return go;
    }

    static Material L3Transparent(Color c)
    {
        var m = SpaceMaterials.Unlit(c, fadeable: true);
        if (m.HasProperty("_Cull")) m.SetFloat("_Cull", 0f);   // both sides: flat grids and ghosts are seen from anywhere
        return m;
    }

    /// One opaque unlit material per colour (cached for the window's life).
    Material L3Mat(Color32 c)
    {
        int key = (c.r << 16) | (c.g << 8) | c.b;
        if (l3Mats.TryGetValue(key, out var m) && m != null) return m;
        m = SpaceMaterials.Unlit(new Color32(c.r, c.g, c.b, 255));
        if (m.HasProperty("_Cull")) m.SetFloat("_Cull", 0f);   // a guard: the cubes are closed, culling isn't needed
        l3Mats[key] = m;
        return m;
    }

    // ---- mesh ---------------------------------------------------------------------------------------
    /// Local position of a cell's centre on the stage: +Z = bow (x), +X = starboard (y), +Y = up (z) — the
    /// same axes as the generated model (ShipBlueprint).
    static Vector3 CellCentre(int x, int y, int z) => new Vector3(y + 0.5f - L3CY, z, x + 0.5f - L3CX);

    static readonly Vector3Int[] L3Faces =
    {
        new Vector3Int(0, 0, 1), new Vector3Int(0, 0, -1),   // +z up, −z down (lattice axes)
        new Vector3Int(1, 0, 0), new Vector3Int(-1, 0, 0),   // bow, stern
        new Vector3Int(0, 1, 0), new Vector3Int(0, -1, 0),   // starboard, port
    };
    static readonly float[] L3Shade = { 1f, 0.42f, 0.82f, 0.70f, 0.62f, 0.62f };

    /// Lattice direction → stage direction.
    static Vector3 StageDir(Vector3Int d) => new Vector3(d.y, d.z, d.x);

    void L3Rebuild()
    {
        if (working == null || l3Stage == null) return;
        var cells3 = new Dictionary<int, ShipDesignPart>(working.parts.Count);
        foreach (var p in working.parts) cells3[ShipDesign.CellKey(p.x, p.y, p.z)] = p;
        var exposed = new Dictionary<int, bool>();
        foreach (var sys in working.Systems())
        {
            var sc = ShipComponents.Get(sys[0].id);
            exposed[sys[0].group] = !ShipDesign.NeedsExterior(sc) || working.SystemExposed(sys);
        }
        var hp = IsCell(hover) ? working.At(hover.x, hover.y, hover.z) : null;
        int hoverGroup = hp != null ? hp.group : -1;
        bool split = working.Pieces(out HashSet<int> mainPiece) > 1;

        // 2026-12-14 designer pieces: every visible cell is drawn as its piece (ShipPieceKit) in the design's race
        // form language with ONE colour-table material (ShipDesignerWindow.Pieces.cs), instead of a cube per cell
        // with a material per colour. Ghosted cells stay see-through cube faces.
        var ghostVerts = new List<Vector3>();
        var ghostTris = new List<int>();
        L3BuildPieces(cells3, exposed, hoverGroup, split, mainPiece, ghostVerts, ghostTris);
        L3BuildSynergyLinks();   // 2026-12-14 synergy: glowing links between synergising pieces (ShipDesignerWindow.Synergy.cs)

        l3GhostMesh.Clear();
        l3GhostMesh.indexFormat = ghostVerts.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
        l3GhostMesh.SetVertices(ghostVerts);
        l3GhostMesh.SetTriangles(ghostTris, 0);
        l3GhostMesh.RecalculateBounds();

        L3BuildGrid();
    }

    /// One square face of a cell: centre + n·h, spanning ±h along the two other axes, wound to face along n
    /// (Unity: clockwise seen from the front; the materials draw both sides anyway).
    static void AddFace(List<Vector3> verts, List<int> tris, Vector3 centre, Vector3 n, float h)
    {
        Vector3 u = Mathf.Abs(n.y) > 0.5f ? Vector3.right : Vector3.up;
        Vector3 v = Vector3.Cross(u, n);          // cross(u, v) = −n: the order below faces along n
        Vector3 c = centre + n * h;
        u *= h; v *= h;
        int b = verts.Count;
        verts.Add(c - u - v); verts.Add(c - u + v); verts.Add(c + u + v); verts.Add(c + u - v);
        tris.Add(b); tris.Add(b + 1); tris.Add(b + 2);
        tris.Add(b); tris.Add(b + 2); tris.Add(b + 3);
    }

    /// A thin line quad in a plane with normal n, from a to b (stage space).
    static void AddLine(List<Vector3> verts, List<int> tris, Vector3 a, Vector3 b, Vector3 n, float w)
    {
        Vector3 side = Vector3.Cross(n, b - a).normalized * (w * 0.5f);
        int i = verts.Count;
        verts.Add(a - side); verts.Add(a + side); verts.Add(b + side); verts.Add(b - side);
        tris.Add(i); tris.Add(i + 1); tris.Add(i + 2);
        tris.Add(i); tris.Add(i + 2); tris.Add(i + 3);
    }

    /// The active slice's grid: cell lines on its mid-plane.
    void L3BuildGrid()
    {
        var gv = new List<Vector3>();
        var gt = new List<int>();
        const float W = 0.05f;
        float zLo = ShipDesign.LayerMin - 0.5f, zHi = ShipDesign.LayerMax + 0.5f;
        if (sliceAxis == SliceAxis.Z)
        {
            float yy = layerZ;
            for (int x = 0; x <= ShipDesign.CanvasW; x++)
                AddLine(gv, gt, new Vector3(-L3CY, yy, x - L3CX), new Vector3(L3CY, yy, x - L3CX), Vector3.up, W);
            for (int y = 0; y <= ShipDesign.CanvasH; y++)
                AddLine(gv, gt, new Vector3(y - L3CY, yy, -L3CX), new Vector3(y - L3CY, yy, L3CX), Vector3.up, W);
        }
        else if (sliceAxis == SliceAxis.X)
        {
            float zz = sliceX + 0.5f - L3CX;
            for (int y = 0; y <= ShipDesign.CanvasH; y++)
                AddLine(gv, gt, new Vector3(y - L3CY, zLo, zz), new Vector3(y - L3CY, zHi, zz), Vector3.forward, W);
            for (int z = ShipDesign.LayerMin; z <= ShipDesign.LayerMax + 1; z++)
                AddLine(gv, gt, new Vector3(-L3CY, z - 0.5f, zz), new Vector3(L3CY, z - 0.5f, zz), Vector3.forward, W);
        }
        else
        {
            float xx = sliceY + 0.5f - L3CY;
            for (int x = 0; x <= ShipDesign.CanvasW; x++)
                AddLine(gv, gt, new Vector3(xx, zLo, x - L3CX), new Vector3(xx, zHi, x - L3CX), Vector3.right, W);
            for (int z = ShipDesign.LayerMin; z <= ShipDesign.LayerMax + 1; z++)
                AddLine(gv, gt, new Vector3(xx, z - 0.5f, -L3CX), new Vector3(xx, z - 0.5f, L3CX), Vector3.right, W);
        }
        l3GridMesh.Clear();
        l3GridMesh.SetVertices(gv);
        l3GridMesh.SetTriangles(gt, 0);
        l3GridMesh.RecalculateBounds();
    }

    void L3PlaceCursors()
    {
        if (l3CursorGo == null) return;
        bool show = IsCell(hover) && working.InGrid(hover.x, hover.y, hover.z) && OnSlice(hover.x, hover.y, hover.z);
        l3CursorGo.SetActive(show);
        foreach (var mg in l3MirrorGos) if (mg != null) mg.SetActive(false);
        if (!show) return;
        l3CursorGo.transform.localPosition = CellCentre(hover.x, hover.y, hover.z);
        var col = CursorColour(hover);
        SpaceMaterials.ApplyColor(l3CursorMat, new Color(col.r, col.g, col.b, Mathf.Max(0.3f, col.a)));
        if (AnyMirror && (paintMode || stroke == Stroke.Erase) && stroke != Stroke.MovePrimary)
        {
            int used = 0;
            foreach (var kv in MirrorCopies(hover))
            {
                if (used >= l3MirrorGos.Count || l3MirrorGos[used] == null) break;
                var mg = l3MirrorGos[used++];
                mg.SetActive(true);
                mg.transform.localPosition = CellCentre(kv.Value.x, kv.Value.y, kv.Value.z);
            }
            if (used > 0) SpaceMaterials.ApplyColor(l3MirrorMat, new Color(col.r, col.g, col.b, Mathf.Max(0.2f, col.a * 0.7f)));
        }
    }

    // ---- mirror planes (P3) -------------------------------------------------------------------------
    bool MirrorOn(int axis) => axis == 0 ? mirrorX : axis == 1 ? mirror : mirrorZ;
    int MirrorSum(int axis) => axis == 0 ? mirrorAxisX2 : axis == 1 ? mirrorAxis2 : mirrorAxisZ2;

    /// Where a plane sits on the stage, along its own normal: X → stage z, Y → stage x, Z → stage y.
    static float PlaneOffset(int axis, int sum2)
        => axis == 0 ? sum2 * 0.5f + 0.5f - L3CX : axis == 1 ? sum2 * 0.5f + 0.5f - L3CY : sum2 * 0.5f;

    /// The four corner-tab positions of a plane (stage space).
    static Vector3 TabPos(int axis, int sum2, int k)
    {
        float o = PlaneOffset(axis, sum2);
        float a = (k & 1) == 0 ? -1f : 1f, b = (k & 2) == 0 ? -1f : 1f;
        float zLo = ShipDesign.LayerMin - 0.5f, zHi = ShipDesign.LayerMax + 0.5f;
        float zMid = (zLo + zHi) * 0.5f, zHalf = (zHi - zLo) * 0.5f;
        if (axis == 0) return new Vector3(a * L3CY, zMid + b * zHalf, o);
        if (axis == 1) return new Vector3(o, zMid + b * zHalf, a * L3CX);
        return new Vector3(a * L3CY, o, b * L3CX);
    }

    static Vector3 PlaneNormal(int axis) => axis == 0 ? Vector3.forward : axis == 1 ? Vector3.right : Vector3.up;

    /// Place (or hide) the planes and their tabs. Every frame: a handful of transforms.
    void L3PlaceMirrors()
    {
        float span = ShipDesign.LayerCount;
        for (int a = 0; a < 3; a++)
        {
            var plane = l3Planes[a];
            if (plane == null) continue;
            bool on = MirrorOn(a);
            plane.SetActive(on);
            for (int k = 0; k < 4; k++) if (l3Tabs[a, k] != null) l3Tabs[a, k].SetActive(on);
            if (!on) continue;
            int sum = MirrorSum(a);
            float o = PlaneOffset(a, sum);
            var t = plane.transform;
            float zMid = (ShipDesign.LayerMin + ShipDesign.LayerMax) * 0.5f;
            // A Unity Quad is 1 × 1 in its XY plane.
            if (a == 0) { t.localPosition = new Vector3(0f, zMid, o); t.localRotation = Quaternion.identity; t.localScale = new Vector3(2f * L3CY, span, 1f); }
            else if (a == 1) { t.localPosition = new Vector3(o, zMid, 0f); t.localRotation = Quaternion.Euler(0f, 90f, 0f); t.localScale = new Vector3(2f * L3CX, span, 1f); }
            else { t.localPosition = new Vector3(0f, o, 0f); t.localRotation = Quaternion.Euler(90f, 0f, 0f); t.localScale = new Vector3(2f * L3CY, 2f * L3CX, 1f); }
            for (int k = 0; k < 4; k++) if (l3Tabs[a, k] != null) l3Tabs[a, k].transform.localPosition = TabPos(a, sum, k);
        }
    }

    /// The pointer in the render's viewport space (0..1), and the render's size in UI units.
    bool L3MouseUv(out Vector2 uv, out Vector2 size)
    {
        uv = Vector2.zero; size = Vector2.one;
        if (l3Image == null) return false;
        var rt = l3Image.rectTransform;
        var canvas = rt.GetComponentInParent<Canvas>();
        Camera uiCam = null;
        if (canvas != null && canvas.rootCanvas.renderMode != RenderMode.ScreenSpaceOverlay) uiCam = canvas.rootCanvas.worldCamera;
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rt, Input.mousePosition, uiCam, out Vector2 local)) return false;
        var r = rt.rect;
        if (r.width < 1f || r.height < 1f) return false;
        size = new Vector2(r.width, r.height);
        uv = new Vector2((local.x - r.xMin) / r.width, (local.y - r.yMin) / r.height);
        return true;
    }

    /// A stage point in the render's viewport space; false behind the camera.
    bool L3Uv(Vector3 stageLocal, out Vector2 uv)
    {
        var v = l3Cam.WorldToViewportPoint(l3Stage.position + stageLocal);
        uv = new Vector2(v.x, v.y);
        return v.z > 0f;
    }

    /// Is the pointer on a corner tab of an enabled plane (within 14 UI px of its centre)? The nearest wins.
    bool L3HitTab(out int axis)
    {
        axis = -1;
        if (l3Cam == null || l3Stage == null || !AnyMirror || !L3MouseUv(out Vector2 m, out Vector2 size)) return false;
        float best = 14f * 14f;
        for (int a = 0; a < 3; a++)
        {
            if (!MirrorOn(a)) continue;
            for (int k = 0; k < 4; k++)
            {
                if (!L3Uv(TabPos(a, MirrorSum(a), k), out Vector2 tuv)) continue;
                Vector2 d = Vector2.Scale(tuv - m, size);
                if (d.sqrMagnitude < best) { best = d.sqrMagnitude; axis = a; }
            }
        }
        return axis >= 0;
    }

    void L3BeginTabDrag(int axis)
    {
        if (!L3MouseUv(out l3DragStartUv, out Vector2 size)) return;
        // One cell along the plane's normal, as UI pixels on screen: the drag is measured against it.
        Vector3 p0 = TabPos(axis, MirrorSum(axis), 0);
        if (!L3Uv(p0, out Vector2 a0) || !L3Uv(p0 + PlaneNormal(axis), out Vector2 a1)) return;
        l3DragAxisPx = Vector2.Scale(a1 - a0, size);
        if (l3DragAxisPx.sqrMagnitude < 4f) { SetStatus("Turn the view a little: that plane is edge-on.", false); return; }
        l3DragAxis = axis;
        l3DragStart2 = MirrorSum(axis);
        stroke = Stroke.None;
    }

    /// Dragging a corner tab moves its plane along its normal in half-cell steps (even sum = through cell
    /// centres, odd = between cells), kept inside the lattice.
    void L3TabDrag()
    {
        if (!Input.GetMouseButton(0)) { l3DragAxis = -1; return; }
        if (!L3MouseUv(out Vector2 m, out Vector2 size)) return;
        Vector2 d = Vector2.Scale(m - l3DragStartUv, size);
        float cellsMoved = Vector2.Dot(d, l3DragAxisPx) / l3DragAxisPx.sqrMagnitude;
        int sum = l3DragStart2 + Mathf.RoundToInt(cellsMoved * 2f);
        int lo = l3DragAxis == 2 ? 2 * ShipDesign.LayerMin : 0;
        int hi = l3DragAxis == 0 ? 2 * (ShipDesign.CanvasW - 1) : l3DragAxis == 1 ? 2 * (ShipDesign.CanvasH - 1) : 2 * ShipDesign.LayerMax;
        sum = Mathf.Clamp(sum, lo, hi);
        if (sum == MirrorSum(l3DragAxis)) return;
        if (l3DragAxis == 0) mirrorAxisX2 = sum; else if (l3DragAxis == 1) mirrorAxis2 = sum; else mirrorAxisZ2 = sum;
        PlaceAxis();
        string where = sum % 2 == 0 ? "through cell centres" : "between cells";
        SetStatus($"{(l3DragAxis == 0 ? "Fore-aft" : l3DragAxis == 1 ? "Port-starboard" : "Dorsal-ventral")} mirror moved ({where}).", true);
    }

    // ---- render -------------------------------------------------------------------------------------
    void L3Render()
    {
        if (l3Stage == null || l3Cam == null || l3Image == null) return;
        var rect = l3Image.rectTransform.rect;
        int w = Mathf.Clamp(Mathf.RoundToInt(rect.width), 64, 2048), h = Mathf.Clamp(Mathf.RoundToInt(rect.height), 64, 2048);
        if (l3Rt == null || Mathf.Abs(l3Rt.width - w) > 8 || Mathf.Abs(l3Rt.height - h) > 8)
        {
            if (l3Rt != null) { l3Cam.targetTexture = null; l3Rt.Release(); Destroy(l3Rt); }
            l3Rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32) { name = "ShipDesignerLatticeRT", antiAliasing = 1, hideFlags = HideFlags.DontSave };
            l3Rt.Create();
        }
        if (l3Image.texture != l3Rt) l3Image.texture = l3Rt;   // also after EnsureGrid(true) rebuilt the panel
        // Orbit the lattice centre (the outline's "camera focused on the grid centre"), at the active layer's height.
        Vector3 centre = l3Stage.position + l3Pan + Vector3.up * (sliceAxis == SliceAxis.Z ? layerZ : 0f);
        Quaternion orbit = Quaternion.Euler(l3Pitch, l3Yaw + 180f, 0f);
        var ct = l3Cam.transform;
        ct.position = centre + orbit * (Vector3.back * l3Dist);
        ct.rotation = Quaternion.LookRotation(centre - ct.position, Vector3.up);
        l3Cam.aspect = (float)w / h;
        l3Cam.nearClipPlane = 0.1f;
        l3Cam.farClipPlane = l3Dist + 120f;
        L3FlyPlace(ct);   // a flying camera overrides the orbit pose
        l3Cam.targetTexture = l3Rt;
        l3Stage.gameObject.SetActive(true);
        l3Cam.Render();
        l3Stage.gameObject.SetActive(false);
    }
}

/// The 3D build view's render: press / release (any button), pointer enter / exit, wheel. (No double-click
/// reset here: a double left-click is two paint presses; the bar's "View" button resets the camera.)
public class LatticeInput : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IPointerEnterHandler, IPointerExitHandler, IScrollHandler
{
    public System.Action<PointerEventData.InputButton> onDown;
    public System.Action onUp, onEnter, onExit;
    public System.Action<float> onScroll;
    public void OnPointerDown(PointerEventData e) { if (onDown != null) onDown(e.button); }
    public void OnPointerUp(PointerEventData e) { if (onUp != null) onUp(); }
    public void OnPointerEnter(PointerEventData e) { if (onEnter != null) onEnter(); }
    public void OnPointerExit(PointerEventData e) { if (onExit != null) onExit(); }
    public void OnScroll(PointerEventData e) { if (onScroll != null) onScroll(e.scrollDelta.y); }
}
