using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

// ============================================================================================
// THE SURFACE TOOLBOX (2026-12-08 outline §2) — the shortcut column grows four buttons
//
// "Toolbox (bottom right of planet surface map, with topography and bulldozer): road placement button +
// brush tools (sizes 1×1, 2×2, 3×3… and simple shapes)."
//
// Above the bulldozer / power buttons (slots 0-1), from the bottom:
//   2  RD   Road paint tool      — roads come from here, never from the Civil list
//   3  HW   Interstate Highway   — 2026-12-14: the fast road (tech SO_INTERSTATE); freight runs 150% on it
//   4  ST   Storage paint tool   — the 1×1 Storage Facility, painted
//   5  BR   Paint Brush          — opens a flyout row to its left holding:
//             1x1  brush size           — cycles 1×1 / 2×2 / 3×3
//             SQ   brush shape          — cycles square / round / line
//             ▭    Area fill toggle (B) — click-drag brush (default) vs. drag a rectangle; see AREA FILL below
//
// ONE PAINT BRUSH BUTTON (2026-12-14, outline: "Single expandable Paint Brush button (shape/size options
// inside)"). Size, shape and area fill used to be three slots of their own (5-7), stacked over the map
// above a heightmap button that is now gone too (see BuildShortcutBar). They are set once and then left,
// so they live behind one button: click it and a row of the three opens beside it; click it again, or
// anywhere else, and the row closes. The settings themselves, and the B hotkey for Area fill, work
// whether the row is open or not. The collapsed button turns Area-fill green while that method is on, so
// the paint method still shows at a glance.
// With a paint tool on, press and drag on the map: every cell under the brush that can take one gets its
// own 1×1 structure, queued through the normal fixed-structure path (SurfaceBuildQueue.EnqueueFixed), so
// cost, Labor, build time and every placement rule (tech, capital range — roads are exempt — water,
// occupied ground, pending sites) apply exactly as for a click. A refusal is flashed at the tile on the
// press. Right-click or Esc puts the tool down; picking up a building or the bulldozer does too.
// ============================================================================================
public partial class PlanetViewWindow
{
    SurfaceBuildingType? paintTool;
    int brushSize = 1;
    int brushShape;   // 0 square, 1 round, 2 line
    TMP_Text brushSizeLabel, brushShapeLabel;
    Image roadFrame, storeFrame, highwayFrame;
    readonly HashSet<Vector2Int> strokeCells = new HashSet<Vector2Int>();
    bool painting;
    Vector2Int lastBrushAt = new Vector2Int(int.MinValue, int.MinValue);
    bool brushStrokeFlashed;

    // ---- AREA FILL (2026-12-09) ----
    //
    // "Some buildings have two different paint methods. Drag and select, or place 1 grid at a time while
    // click-dragging over the tile. Use the click-dragging to place 1 grid at a time and make the other
    // method a toggle option on the bottom right with the other paint methods."
    //
    // So click-drag painting is the DEFAULT for every painted class, and the rectangle is this toggle
    // (in the Paint Brush flyout, hotkey B). With it on, every painted class drags a box instead:
    //   Free classes (farm, mine, ...)        one building, the filled rectangle (BuildPlacement.SetBox)
    //   Square / Rectangle (reactor, ...)     one building, the dragged square / rectangle (as before)
    //   one-tile fixed (Storage Facility)     one structure per cell in the box, on release (FillArea)
    //   the toolbox Road / Storage brushes    the same, ignoring brush size and shape
    // The power-node chain keeps its own drag (a run of spaced pylons is not an area).
    // Remembered in PlayerPrefs, so it stays as the player left it.
    const string AreaFillPref = "PlanetView.AreaFill";
    const int AreaFillMaxSide = 24;   // a box past this is clamped: the preview re-asks CanPlace per cell
    bool areaFill;
    RawImage areaFillIcon;
    Image areaFillFrame;
    bool areaDragging;
    Vector2Int areaAnchor, areaCorner;
    readonly List<Vector2Int> areaFillCells = new List<Vector2Int>();

    const int ToolboxSlots = 7;          // bulldozer, power, roads, interstate (2026-12-14), storage, paint brush, auto-roads (2026-12-14, PlanetViewAutoRoads.cs)
    const int BrushSlot = 5;
    const int BrushFlyoutCells = 3;      // size, shape, area fill
    static readonly string[] ShapeNames = { "SQ", "O", "LN" };
    static readonly string[] ShapeWords = { "square", "round", "line" };

    // ---- The Paint Brush flyout (2026-12-14) ----
    RectTransform brushButton, brushFlyout;
    TMP_Text brushLabel;
    Image brushFrame;
    bool brushOpen;

    void BuildToolbox()
    {
        if (shortcutBar == null) return;
        shortcutBar.sizeDelta = new Vector2(ShortcutPx, ShortcutPx * ToolboxSlots + ShortcutGap * (ToolboxSlots - 1));
        areaFill = PlayerPrefs.GetInt(AreaFillPref, 0) == 1;
        ToolTextButton(2, "RD", new Color(0.85f, 0.78f, 0.62f), () => TogglePaint(SurfaceBuildingType.Road),
            "<b>Roads</b>\nPaint roads (drag). Freight between cities runs twice as fast on a road as overland; cities joined by road share spare storage, build faster and trade specialisations. Right-click or Esc to stop.",
            out roadFrame);
        // 2026-12-14 (transport plan): the Interstate Highway, its own paint tool beside the road.
        ToolTextButton(3, "HW", new Color(0.70f, 0.74f, 0.80f), () => TogglePaint(SurfaceBuildingType.Interstate),
            "<b>Interstate Highways</b>\nPaint highways (drag). Freight runs at 150% speed on them (100% on roads, 50% overland), and they join road networks like a road. Needs Interstate Highways research.",
            out highwayFrame);
        ToolTextButton(4, "ST", new Color(0.75f, 0.80f, 0.85f), () => TogglePaint(SurfaceBuildingType.StorageFacility),
            "<b>Storage Facilities</b>\nPaint 1×1 storage yards: +1,000 storage and +1 Labor each.",
            out storeFrame);
        brushLabel = ToolTextButton(BrushSlot, "BR", Color.white, ToggleBrushFlyout,
            "<b>Paint brush</b>\nClick for the brush options: size, shape and Area fill (B).\nClick again, or anywhere else, to close them.",
            out brushFrame);
        brushButton = brushLabel != null ? brushLabel.transform.parent as RectTransform : null;

        // The row, to the LEFT of the brush button (the column hugs the map's right edge), at its height.
        // A child of the column, so KeepControlsOnTop lifts it with the column above every pane.
        float rowW = ShortcutPx * BrushFlyoutCells + ShortcutGap * (BrushFlyoutCells - 1);
        brushFlyout = UIFactory.NewUI(shortcutBar, "BrushFlyout").GetComponent<RectTransform>();
        brushFlyout.anchorMin = brushFlyout.anchorMax = new Vector2(0f, 0f);
        brushFlyout.pivot = new Vector2(1f, 0f);
        brushFlyout.sizeDelta = new Vector2(rowW, ShortcutPx);
        brushFlyout.anchoredPosition = new Vector2(-ShortcutGap, BrushSlot * (ShortcutPx + ShortcutGap));

        // Cell i's bottom centre, measured from the row's bottom centre (the buttons' anchor).
        float step = ShortcutPx + ShortcutGap, x0 = -rowW * 0.5f + ShortcutPx * 0.5f;
        brushSizeLabel = ToolTextButton(brushFlyout, new Vector2(x0, 0f), $"{brushSize}x{brushSize}", Color.white, CycleBrushSize,
            "<b>Brush size</b>\n1×1, 2×2 or 3×3 — how many tiles each stroke covers.", out _);
        brushShapeLabel = ToolTextButton(brushFlyout, new Vector2(x0 + step, 0f), ShapeNames[brushShape], Color.white, CycleBrushShape,
            "<b>Brush shape</b>\nSquare, round or a horizontal line.", out _);
        areaFillIcon = ShortcutButton(brushFlyout, new Vector2(x0 + step * 2f, 0f), PixelIcons.AreaFill, Color.white, ToggleAreaFill,
            "<b>Area fill: drag a rectangle</b>  (B)\nOff (default): click-drag paints one tile — or one smallest-size " +
            "building — at a time under the cursor.\nOn: press, drag a box and release to fill it. Applies to every " +
            "painted structure and to the Road / Storage brushes.", out areaFillFrame);
        brushOpen = false;
        brushFlyout.gameObject.SetActive(false);
        BuildAutoRoadsToggle();   // 2026-12-14 auto-roads: slot 6 (PlanetViewAutoRoads.cs)
    }

    void ToggleBrushFlyout() => SetBrushOpen(!brushOpen);

    void SetBrushOpen(bool open)
    {
        brushOpen = open;
        if (brushFlyout != null && brushFlyout.gameObject.activeSelf != open) brushFlyout.gameObject.SetActive(open);
    }

    bool PointerOverBrushFlyout(Vector2 p) => brushOpen && Showing(brushFlyout, p);

    TMP_Text ToolTextButton(int slot, string text, Color tint, System.Action onClick, string tip, out Image frame)
        => ToolTextButton(shortcutBar, new Vector2(0f, slot * (ShortcutPx + ShortcutGap)), text, tint, onClick, tip, out frame);

    /// A text button anywhere (2026-12-14, for the brush flyout); `pos` is from the parent's bottom centre.
    TMP_Text ToolTextButton(RectTransform parent, Vector2 pos, string text, Color tint, System.Action onClick, string tip, out Image frame)
    {
        var cell = UIFactory.NewUI(parent, "Tool").GetComponent<RectTransform>();
        cell.anchorMin = cell.anchorMax = new Vector2(0.5f, 0f);
        cell.pivot = new Vector2(0.5f, 0f);
        cell.sizeDelta = new Vector2(ShortcutPx, ShortcutPx);
        cell.anchoredPosition = pos;

        var plate = cell.gameObject.AddComponent<Image>();
        plate.color = ShortcutPlate;
        var btn = cell.gameObject.AddComponent<Button>();
        btn.targetGraphic = plate;
        btn.onClick.AddListener(() => onClick());

        var label = UIFactory.Text(cell, text, 10, tint, TextAlignmentOptions.Center);
        UIFactory.Stretch(label.rectTransform, 1, 1, 1, 1);
        label.fontStyle = FontStyles.Bold;

        frame = UIFactory.Panel(cell, "Frame", new Color(0, 0, 0, 0));
        frame.raycastTarget = false;
        UIFactory.Stretch(frame.rectTransform);
        FrameEdge(frame.rectTransform, new Vector2(0, 1), new Vector2(1, 1), new Vector2(0, -3), Vector2.zero);
        FrameEdge(frame.rectTransform, new Vector2(0, 0), new Vector2(1, 0), Vector2.zero, new Vector2(0, 3));
        FrameEdge(frame.rectTransform, new Vector2(0, 0), new Vector2(0, 1), Vector2.zero, new Vector2(3, 0));
        FrameEdge(frame.rectTransform, new Vector2(1, 0), new Vector2(1, 1), new Vector2(-3, 0), Vector2.zero);

        UIFactory.Tooltip(cell.gameObject, tip);
        return label;
    }

    void CycleBrushSize()
    {
        brushSize = brushSize % 3 + 1;
        if (brushSizeLabel != null) brushSizeLabel.text = $"{brushSize}x{brushSize}";
    }

    void CycleBrushShape()
    {
        brushShape = (brushShape + 1) % ShapeNames.Length;
        if (brushShapeLabel != null) brushShapeLabel.text = ShapeNames[brushShape];
        NotificationManager.Instance?.Push("Brush", $"Brush shape: {ShapeWords[brushShape]}.", null, NotifKind.Info);
    }

    void TogglePaint(SurfaceBuildingType t)
    {
        if (paintTool == t) { paintTool = null; return; }
        if (body == null) return;
        if (!TabAvailable(Tab.Build, out string why))
        {
            NotificationManager.Instance?.Push("Can't build here", why, null, NotifKind.Info);
            return;
        }
        var info = SurfaceBuildingDatabase.Get(t);
        if (info != null && !GameMode.DevMode && !string.IsNullOrEmpty(info.requiredTech) && !TechManager.IsResearched(info.requiredTech))
        {
            var tech = TechDatabase.Get(info.requiredTech);
            NotificationManager.Instance?.Push($"{info.name}: not researched", $"Research {(tech != null ? tech.name : info.requiredTech)} first.", null, NotifKind.Info);
            return;
        }
        if (BuildDemolition.IsFor(body)) ExitDemolition();
        // Same hand-off as EnterDemolition: put down whatever is held and go to Build, where the map draws
        // queued work and refusals.
        tab = Tab.Build;
        selected = null;
        CancelPlace();
        BuildPlacement.Cancel();
        lastSig = null;
        paintTool = t;
        painting = false;
        strokeCells.Clear();
    }

    /// Per frame, from TickShortcutBar: frames on the active tool; the bulldozer or a held piece puts the tool down.
    void TickToolbox()
    {
        if (paintTool.HasValue && (BuildDemolition.IsFor(body) || selected.HasValue)) paintTool = null;
        SetShortcutFrame(roadFrame, paintTool == SurfaceBuildingType.Road, new Color(0.95f, 0.85f, 0.55f));
        SetShortcutFrame(highwayFrame, paintTool == SurfaceBuildingType.Interstate, new Color(0.80f, 0.86f, 0.95f));
        SetShortcutFrame(storeFrame, paintTool == SurfaceBuildingType.StorageFacility, new Color(0.75f, 0.85f, 1.00f));
        TickAutoRoadsView();   // 2026-12-14 auto-roads: the AR button and the planned-route ghost (PlanetViewAutoRoads.cs)

        // B toggles Area fill — not with Ctrl (Ctrl+Shift+B is the Designer's Sandbox), not while typing,
        // not while a placement confirm is asking its question.
        if (Input.GetKeyDown(KeyCode.B) && !Input.GetKey(KeyCode.LeftControl) && !Input.GetKey(KeyCode.RightControl)
            && !pendingType.HasValue && !TypingInField())
            ToggleAreaFill();
        SetShortcutFrame(areaFillFrame, areaFill, AreaFillOn);
        if (areaFillIcon != null)
        {
            var want = areaFill ? AreaFillOn : Color.white;
            if (areaFillIcon.color != want) areaFillIcon.color = want;
        }

        // The Paint Brush flyout (2026-12-14): framed while open; the collapsed button wears the Area-fill
        // green while that method is on. A left press anywhere but the row or the button closes the row.
        // The button itself is left out because it toggles on its RELEASE (Button.onClick): counting it
        // here would close the row on the press and reopen it on the release.
        SetShortcutFrame(brushFrame, brushOpen, new Color(0.85f, 0.88f, 0.92f));
        if (brushLabel != null)
        {
            var bw = areaFill ? AreaFillOn : Color.white;
            if (brushLabel.color != bw) brushLabel.color = bw;
        }
        if (brushOpen && Input.GetMouseButtonDown(0))
        {
            Vector2 mp = Input.mousePosition;
            if (!PointerOverBrushFlyout(mp) && !Showing(brushButton, mp)) SetBrushOpen(false);
        }
    }

    static readonly Color AreaFillOn = new Color(0.55f, 0.95f, 0.65f);

    void ToggleAreaFill()
    {
        // Never mid-stroke: the stroke under the button was begun by the other method. `drawing` /
        // `areaDragging` also cover the release frame (button already up, the commit not yet run — the
        // toolbox ticks before PollBuildDraw), where toggling would drop the stroke instead of building it.
        bool areaLive = areaDragging && areaPolledFrame >= Time.frameCount - 1;   // not one abandoned
        if (Input.GetMouseButton(0) || drawing || areaLive) { SimpleAudio.Instance?.PlayTick(); return; }
        areaFill = !areaFill;
        PlayerPrefs.SetInt(AreaFillPref, areaFill ? 1 : 0);
        areaDragging = false;
        stamping = false;
        // A half-painted shape (a farm short of its minimum) was drawn by the other method; drop it
        // rather than reinterpret it as the first corner of a box.
        if (BuildPlacement.IsFor(body) && BuildPlacement.Tiles > 0) BuildPlacement.ClearShape();
        RecomputeHoverValidity();
        lastSig = null;
        SimpleAudio.Instance?.PlayTick();
        NotificationManager.Instance?.Push("Paint method", areaFill
            ? "Area fill: press, drag a rectangle and release to fill it."
            : "Brush: click-drag paints one at a time under the cursor.", null, NotifKind.Info);
    }

    // ---- Area fill for the one-cell classes (tray Storage Facility, toolbox Road / Storage) ----

    SurfaceBuildingType areaType;
    int areaPolledFrame = -10;

    /// Press, drag, release: every empty cell of the box gets its own structure, queued through the fixed
    /// path (SurfaceBuildQueue.EnqueueFixed — cost, Labor, every rule), as one undo stroke.
    void PollAreaFill(SurfaceBuildingType t)
    {
        // A drag abandoned without a release (the piece was put down, the tool switched) is forgotten
        // rather than filled the next time this runs.
        if (areaDragging && (areaType != t || areaPolledFrame < Time.frameCount - 1)) areaDragging = false;
        areaPolledFrame = Time.frameCount;

        if (!areaDragging)
        {
            if (!Input.GetMouseButtonDown(0) || !HasHoverCell || OverFloatingMapControl()) return;
            areaDragging = true;
            areaType = t;
            areaAnchor = hoverCell;
            areaCorner = hoverCell;
            return;
        }
        if (HasHoverCell) areaCorner = ClampAreaCorner(hoverCell);
        if (Input.GetMouseButton(0)) return;

        areaDragging = false;
        FillArea(t);
    }

    Vector2Int ClampAreaCorner(Vector2Int c)
    {
        int m = AreaFillMaxSide - 1;
        return new Vector2Int(areaAnchor.x + Mathf.Clamp(c.x - areaAnchor.x, -m, m),
                              areaAnchor.y + Mathf.Clamp(c.y - areaAnchor.y, -m, m));
    }

    /// The cells of the dragged box, clipped to the map.
    void AreaRect(List<Vector2Int> into)
    {
        into.Clear();
        if (body == null || body.surface == null) return;
        int w = body.surface.width, h = body.surface.height;
        int x0 = Mathf.Max(0, Mathf.Min(areaAnchor.x, areaCorner.x));
        int x1 = Mathf.Min(w - 1, Mathf.Max(areaAnchor.x, areaCorner.x));
        int y0 = Mathf.Max(0, Mathf.Min(areaAnchor.y, areaCorner.y));
        int y1 = Mathf.Min(h - 1, Mathf.Max(areaAnchor.y, areaCorner.y));
        for (int yy = y0; yy <= y1; yy++)
            for (int xx = x0; xx <= x1; xx++)
                into.Add(new Vector2Int(xx, yy));
    }

    void FillArea(SurfaceBuildingType t)
    {
        if (body == null || body.surface == null) return;
        AreaRect(areaFillCells);
        BeginUndoStroke();
        string firstWhy = null;
        Vector2Int firstAt = areaAnchor;
        int queued = 0, dead = 0;
        var fillInfo = SurfaceBuildingDatabase.Get(t);
        var one = new Vector2Int[1];
        foreach (var c in areaFillCells)
        {
            // Standing or already queued: filling over your own road is not an error (as the brush).
            if (SurfaceBuildManager.At(body, c.x, c.y) != null || SurfaceBuildQueue.JobAt(body, c.x, c.y) != null) continue;
            // 0% output this far outside the city limits (2026-12-14): a fill never places those — each
            // needs its own confirmed click (PlanetViewWindow.AskPlace via the one-tile brush's press).
            one[0] = c;
            if (CapitalRange.NonFunctionalAt(body, fillInfo, one)) { dead++; continue; }
            var job = SurfaceBuildQueue.EnqueueFixed(body, t, c.x, c.y, 0, out string fillWhy);
            if (job != null) { queued++; RecordUndo(job, false); }
            else if (firstWhy == null) { firstWhy = fillWhy; firstAt = c; }
        }
        if (firstWhy == null && dead > 0)
        {
            firstWhy = $"{dead} skipped at 0% output, too far outside your Power Infrastructure — click one on its own to build it anyway";
            firstAt = areaAnchor;
        }
        if (firstWhy != null) BuildPlacement.Flash(firstAt, queued > 0 ? $"{queued} queued — {firstWhy}" : firstWhy);
        else if (queued > 0) BuildPlacement.FlashGood(firstAt, $"{queued} queued");
        SimpleAudio.Instance?.PlayTick();
        RecomputeHoverValidity();
    }

    readonly Dictionary<Vector2Int, bool> fillVerdicts = new Dictionary<Vector2Int, bool>();
    readonly HashSet<Vector2Int> fillTaken = new HashSet<Vector2Int>();
    long fillVerdictKey;
    float fillVerdictsUntil;

    /// The fill preview: the structure's colour where one can go, red where it can't, clear where
    /// something already stands or is queued. Shared by the toolbox brush and the area box.
    void DrawFillPreview(SurfaceBuildingInfo info, List<Vector2Int> cells)
    {
        var okTint = Vivid(info.color); okTint.a = 0.45f;
        var badTint = new Color(1f, 0.25f, 0.2f, 0.55f);
        // Verdicts are remembered per cell (fillVerdicts): CanPlace and At / JobAt walk every building and
        // job on the world per call, and a 24x24 box is redrawn on every cursor step and the ghost's 0.25 s
        // refresh. Forgotten when the world, the type, the queue or the standing count changes, and each second.
        long vk = KeyMix(KeyMix(KeyMix(queueSig, (int)info.type),
                                System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(body)),
                         SurfaceBuildManager.On(body).Count);
        if (vk != fillVerdictKey || Time.unscaledTime >= fillVerdictsUntil)
        {
            fillVerdicts.Clear(); fillTaken.Clear();
            fillVerdictKey = vk;
            fillVerdictsUntil = Time.unscaledTime + 1f;   // the economy moves: "can you afford one" is in CanPlace
        }
        foreach (var c in cells)
        {
            if (!fillVerdicts.TryGetValue(c, out bool fits))
            {
                // Standing or queued counts as "clear" (-> no quad), cached alongside the verdict.
                bool taken = SurfaceBuildManager.At(body, c.x, c.y) != null || SurfaceBuildQueue.JobAt(body, c.x, c.y) != null;
                if (taken) { fillTaken.Add(c); fits = false; }
                else fits = SurfaceBuildManager.CanPlace(body, info.type, c.x, c.y, 0, out _);
                fillVerdicts[c] = fits;
            }
            if (fillTaken.Contains(c)) continue;
            AddCellQuad(ghostLayer, c.x, c.y, fits ? okTint : badTint);
        }
        OutlineGhost(cells);
    }

    // ============================================================================================
    // MINIMUM-FOOTPRINT STAMPS (2026-12-09)
    //
    // "Some buildings are at minimum 2x2 grids, the fusion reactor only displays 1 grid when in placement
    // mode, but should display all 4, like how the planet capitol is displayed as a 2x2 in placement mode."
    //
    // A Square or Rectangle class (Fusion Reactor, Geothermal Plant — 2x2 at minimum) cannot be painted a
    // tile at a time: a ribbon of single tiles is not a legal reactor. So with Area fill OFF its brush
    // STAMPS its smallest footprint: the ghost is the full NxN (anchored like the capitol's: the hovered
    // cell is its first corner, the rest at +x/+y), each tile coloured by whether it can be built on, and
    // a click builds exactly that. Dragging lays further stamps on an NxN lattice snapped to the first
    // one, so stamps never overlap; each stamp is its own building, queued through
    // SurfaceBuildQueue.Enqueue as one undo stroke. A BIGGER reactor is the Area fill toggle (drag a
    // square). With Area fill ON the idle ghost is the same NxN — the smallest box a press makes.
    // ============================================================================================
    bool stamping;
    Vector2Int stampAnchor;
    int stampPolledFrame = -10;
    bool stampStrokeFlashed;
    readonly HashSet<Vector2Int> stampOrigins = new HashSet<Vector2Int>();
    readonly List<Vector2Int> stampGhost = new List<Vector2Int>();

    /// The side of a class's smallest footprint: 2 for the 2x2-minimum Square / Rectangle classes, 1 for
    /// everything painted a tile at a time.
    static int StampSide(SurfaceBuildingInfo info)
    {
        if (info == null) return 1;
        if (info.drawMode == BuildDrawMode.Square) return BuildPlacement.MinSide(info);
        if (info.drawMode == BuildDrawMode.Rectangle) return Mathf.Max(2, BuildPlacement.MinSide(info));
        return 1;
    }

    /// Does the held class stamp its minimum footprint (rather than paint tiles or drag a box)?
    bool StampsFootprint(SurfaceBuildingInfo info) => !areaFill && StampSide(info) > 1;

    /// Is the held class's Placement Mode session dragged as a box right now?
    bool UsesBox(SurfaceBuildingInfo info) => areaFill && UsesPlacementSession(info);

    /// "How do I place this?" for a painted class, under the current paint method — the status line and
    /// the Placement Mode banner.
    string PaintHowText(SurfaceBuildingInfo info)
    {
        if (info == null) return "";
        int s = StampSide(info);
        if (StampsFootprint(info))
            return $"click to build one {s}x{s}, or drag to lay more side by side · B: area fill for a bigger one";
        if (info.drawMode == BuildDrawMode.Square)
            return $"press and drag out a square (min {s}x{s}) · B: brush";
        if (info.drawMode == BuildDrawMode.Rectangle)
            return "press and drag out a rectangle (min 2 wide both ways) · B: brush";
        if (areaFill)
            return "press and drag a box — release builds it as one · B: brush";
        return info.minTiles > 1
            ? $"press and drag to draw it — at least {info.minTiles} tiles, edge to edge · B: area fill"
            : "click, or press and drag to paint tiles edge to edge · B: area fill";
    }

    static int FloorDiv(int a, int b) => a >= 0 ? a / b : -((-a + b - 1) / b);

    /// Where the stamp under `cell` starts: the cell itself, or mid-stroke the lattice slot holding it.
    Vector2Int StampOrigin(SurfaceBuildingInfo info, Vector2Int cell)
    {
        if (!stamping) return cell;
        int s = StampSide(info);
        return new Vector2Int(stampAnchor.x + FloorDiv(cell.x - stampAnchor.x, s) * s,
                              stampAnchor.y + FloorDiv(cell.y - stampAnchor.y, s) * s);
    }

    static void StampCellsInto(SurfaceBuildingInfo info, Vector2Int origin, List<Vector2Int> into)
    {
        into.Clear();
        int s = StampSide(info);
        for (int j = 0; j < s; j++)
            for (int i = 0; i < s; i++)
                into.Add(new Vector2Int(origin.x + i, origin.y + j));
    }

    /// Can the whole minimum footprint go down at `origin`? Every tile is asked what a drawn class's
    /// first tile is asked (CanStartAt: type, ground, nothing standing or queued, the minimum's price).
    bool StampFits(SurfaceBuildingType t, Vector2Int origin, out string why)
    {
        why = null;
        int s = StampSide(SurfaceBuildingDatabase.Get(t));
        // Cube-sphere: a footprint stays on one face (docs/cube-sphere-plan.md, rule 3).
        if (body?.surface != null && SphereGrid.IsCube(body.surface)
            && !SphereGrid.FootprintFits(body.surface.width, body.surface.height, origin.x, origin.y, s, s))
        {
            why = SeamWhy;
            return false;
        }
        for (int j = 0; j < s; j++)
            for (int i = 0; i < s; i++)
                if (!SurfaceBuildManager.CanStartAt(body, t, new Vector2Int(origin.x + i, origin.y + j), out why))
                    return false;
        return true;
    }

    void PollStampPaint(SurfaceBuildingInfo info)
    {
        if (stamping && stampPolledFrame < Time.frameCount - 1) stamping = false;   // abandoned stroke
        stampPolledFrame = Time.frameCount;
        if (!Input.GetMouseButton(0)) { stamping = false; return; }

        bool press = false;
        if (!stamping)
        {
            if (!Input.GetMouseButtonDown(0) || !HasHoverCell || OverFloatingMapControl()) return;
            stamping = true; press = true;
            stampAnchor = hoverCell;
            stampStrokeFlashed = false;
            stampOrigins.Clear();
            BeginUndoStroke();
        }
        if (!HasHoverCell || body == null || body.surface == null) return;

        var origin = StampOrigin(info, hoverCell);
        if (!stampOrigins.Add(origin)) return;   // this lattice slot was already tried this stroke

        SurfaceBuildJob job = null;
        string stampWhy;
        if (StampFits(info.type, origin, out stampWhy))
        {
            var cells = new List<Vector2Int>();   // the job keeps its own copy; one per stamp, not per frame
            StampCellsInto(info, origin, cells);
            job = SurfaceBuildQueue.Enqueue(body, info.type, cells, out stampWhy);
        }
        if (job != null) { SimpleAudio.Instance?.PlayTick(); RecordUndo(job, false); }
        else if (press || !stampStrokeFlashed)
        {
            stampStrokeFlashed = true;
            BuildPlacement.Flash(origin, stampWhy ?? "can't build that here");
            SimpleAudio.Instance?.PlayTick();
        }
        RecomputeHoverValidity();
    }

    /// The idle ghost of a 2x2-minimum class: the whole minimum footprint, its art when it all fits,
    /// otherwise each tile in the structure's colour where it could stand and red where it can't (all red
    /// when every tile is fine but the building itself isn't — price, tech, uniqueness).
    void DrawStampGhost(SurfaceBuildingInfo info)
    {
        if (body == null || body.surface == null) return;
        var origin = StampOrigin(info, hoverCell);
        // Mid-stroke over a slot already stamped: the construction site is the picture.
        if (stamping && stampOrigins.Contains(origin)) return;

        StampCellsInto(info, origin, stampGhost);
        int w = body.surface.width, h = body.surface.height;
        for (int i = stampGhost.Count - 1; i >= 0; i--)
        {
            var sc = stampGhost[i];
            if (sc.x < 0 || sc.y < 0 || sc.x >= w || sc.y >= h) stampGhost.RemoveAt(i);
        }
        if (stampGhost.Count == 0) return;

        if (hoverValid)
        {
            GhostBed(stampGhost);
            AddBuildingArt(ghostLayer, info.type, stampGhost, GhostArtAlpha);
        }
        else
        {
            var vivid = Vivid(info.color);
            var okTint = new Color(vivid.r, vivid.g, vivid.b, 0.55f);
            var badTint = new Color(1f, 0.25f, 0.2f, 0.85f);
            int bad = 0;
            foreach (var tc in stampGhost) if (!StampTileFree(info, tc)) bad++;
            bool allRed = bad == 0;
            foreach (var qc in stampGhost)
                AddCellQuad(ghostLayer, qc.x, qc.y, allRed || !StampTileFree(info, qc) ? badTint : okTint);
        }
        OutlineGhost(stampGhost);
    }

    bool StampTileFree(SurfaceBuildingInfo info, Vector2Int c)
        => SurfaceBuildManager.CellBuildable(body, info, c.x, c.y, out _)
           && SurfaceBuildManager.At(body, c.x, c.y) == null && SurfaceBuildQueue.JobAt(body, c.x, c.y) == null;

    IEnumerable<Vector2Int> BrushCells(Vector2Int at)
    {
        int n = Mathf.Clamp(brushSize, 1, 3);
        int lo = -(n - 1) / 2, hi = lo + n - 1;
        if (brushShape == 2)
        {
            for (int dx = lo; dx <= hi; dx++) yield return new Vector2Int(at.x + dx, at.y);
            yield break;
        }
        float r = n * 0.5f - 0.25f;   // 1.25 at 3x3: keeps the edges, drops the corners
        for (int dy = lo; dy <= hi; dy++)
            for (int dx = lo; dx <= hi; dx++)
            {
                if (brushShape == 1 && n > 2)
                {
                    float cx = dx - (lo + hi) * 0.5f, cy = dy - (lo + hi) * 0.5f;
                    if (cx * cx + cy * cy > r * r) continue;   // round: drop the corners
                }
                yield return new Vector2Int(at.x + dx, at.y + dy);
            }
    }

    // ---- The brush's footprint under the cursor (polish 2026-12-09) ----
    //
    // The toolbox brush used to paint blind: nothing on the map said how big a 3x3 round brush is or which
    // of its tiles would take a road. Now the cells under the cursor are washed in the structure's colour
    // where one can go, RED where it can't (water, out of range, can't afford), and left clear where
    // something already stands or is queued — painting over your own road is not an error. Drawn on the
    // ghost layer through DrawGhost's key, so it is rebuilt only when the cell, the brush or the tool moves.
    readonly List<Vector2Int> brushPreview = new List<Vector2Int>();

    void DrawBrushPreview()
    {
        var info = SurfaceBuildingDatabase.Get(paintTool.Value);
        if (info == null || body?.surface == null) return;
        brushPreview.Clear();
        if (areaFill)
        {
            // Area fill: the box being dragged, or before the press the one cell it starts from.
            if (areaDragging) AreaRect(brushPreview);
            else brushPreview.Add(hoverCell);
        }
        else
        {
            int w = body.surface.width, h = body.surface.height;
            foreach (var c in BrushCells(hoverCell))
                if (c.x >= 0 && c.y >= 0 && c.x < w && c.y < h) brushPreview.Add(c);
        }
        if (brushPreview.Count == 0) return;
        DrawFillPreview(info, brushPreview);
    }

    void PollPaintTool()
    {
        if (!paintTool.HasValue) { painting = false; return; }
        if (body == null || body.surface == null) { paintTool = null; return; }
        if (Input.GetKeyDown(KeyCode.Escape) || Input.GetMouseButtonDown(1))
        {
            // The Esc that puts the tool down is spent: it must not also open the pause menu.
            if (Input.GetKeyDown(KeyCode.Escape)) escSwallowedOnFrame = Time.frameCount;
            paintTool = null; painting = false; areaDragging = false; return;
        }
        if (selected.HasValue || pendingType.HasValue) return;

        // Area fill toggled on: the box replaces the brush (size and shape do not apply).
        if (areaFill) { painting = false; PollAreaFill(paintTool.Value); return; }

        if (!Input.GetMouseButton(0)) { painting = false; strokeCells.Clear(); return; }
        bool press = false;
        if (!painting)
        {
            if (!Input.GetMouseButtonDown(0) || !HasHoverCell || OverFloatingMapControl()) return;
            painting = true; press = true;
            strokeCells.Clear();
            BeginUndoStroke();
        }
        if (!HasHoverCell) return;
        // Only when the cursor reaches a new cell: re-walking the brush every frame the button is held
        // allocated its enumerator per frame and re-tested cells the stroke already holds.
        if (!press && hoverCell == lastBrushAt) return;
        lastBrushAt = hoverCell;

        string firstWhy = null;
        var firstAt = hoverCell;
        int w = body.surface.width, h = body.surface.height;
        foreach (var c in BrushCells(hoverCell))
        {
            if (c.x < 0 || c.y < 0 || c.x >= w || c.y >= h) continue;
            if (!strokeCells.Add(c)) continue;
            // Standing or already queued: painting over your own road is not an error (matches the preview).
            if (SurfaceBuildManager.At(body, c.x, c.y) != null || SurfaceBuildQueue.JobAt(body, c.x, c.y) != null) continue;
            var job = SurfaceBuildQueue.EnqueueFixed(body, paintTool.Value, c.x, c.y, 0, out string why);
            if (job == null && firstWhy == null) { firstWhy = why; firstAt = c; }
            if (job != null) RecordUndo(job, false);
        }
        // Said where the player is looking, once per STROKE (not only on the press: running out of metal
        // half way along a road used to stop it silently) — a drag along a coast must not chatter.
        if (press) brushStrokeFlashed = false;
        if (firstWhy != null && !brushStrokeFlashed)
        {
            brushStrokeFlashed = true;
            BuildPlacement.Flash(firstAt, firstWhy);
            SimpleAudio.Instance?.PlayTick();
        }
        // A queued tile needs nothing from here: the queue's shape is watched every frame (QueueSig), which
        // redraws just the construction list and the ghosts. Forcing a full rebuild per tile painted, as
        // this used to, rebuilt the entire side panel — and the map — once per tile of every road drag.
    }
}

// ============================================================================================
// UNDO THE LAST STROKE — Ctrl+Z on the Build tab (polish 2026-12-09)
//
// Placement commits on release now (no confirm), so a slip of the mouse queues and pays for a building.
// Ctrl+Z takes back the most recent stroke — a painted shape, a fixed click, a pylon run, or one press-and-
// drag of the Storage / Road brush — as long as it is still UNFINISHED: SurfaceBuildQueue.Cancel refunds
// every unit paid, exactly like demolishing a construction site. A stroke that has already been built is
// skipped with a pointer to Demolition (85%). Runtime-only, this world only, at most UndoDepth strokes.
// ============================================================================================
public partial class PlanetViewWindow
{
    const int UndoDepth = 24;
    readonly List<List<SurfaceBuildJob>> undoStrokes = new List<List<SurfaceBuildJob>>();
    CelestialBody undoBody;
    bool undoStrokeOpen;

    /// Start a new undo group (a press of a brush). Jobs recorded until the next call join it.
    void BeginUndoStroke() { undoStrokeOpen = false; }

    /// Remember a queued job so Ctrl+Z can take it back. `ownStroke` = it is a stroke on its own.
    void RecordUndo(SurfaceBuildJob job, bool ownStroke)
    {
        if (job == null || body == null) return;
        if (undoBody != body) { undoStrokes.Clear(); undoBody = body; undoStrokeOpen = false; }
        if (ownStroke || !undoStrokeOpen || undoStrokes.Count == 0)
        {
            undoStrokes.Add(new List<SurfaceBuildJob>());
            if (undoStrokes.Count > UndoDepth) undoStrokes.RemoveAt(0);
            undoStrokeOpen = !ownStroke;
        }
        undoStrokes[undoStrokes.Count - 1].Add(job);
    }

    void UndoLastStroke()
    {
        if (body == null || undoBody != body || undoStrokes.Count == 0)
        {
            SimpleAudio.Instance?.PlayTick();
            return;
        }
        undoStrokeOpen = false;
        var queue = SurfaceBuildQueue.Peek(body);
        int finishedSkipped = 0;
        while (undoStrokes.Count > 0)
        {
            var stroke = undoStrokes[undoStrokes.Count - 1];
            undoStrokes.RemoveAt(undoStrokes.Count - 1);

            int undone = 0, refundM = 0, refundE = 0;
            Vector2Int at = new Vector2Int(-1, -1);
            foreach (var job in stroke)
            {
                if (job == null || queue == null || !queue.Contains(job)) continue;
                refundM += job.metalPaid; refundE += job.energyPaid;
                if (at.x < 0 && job.cells != null && job.cells.Count > 0) at = job.cells[0];
                SurfaceBuildQueue.Cancel(body, job);
                undone++;
            }
            if (undone == 0) { finishedSkipped++; continue; }   // already built: look further back

            SimpleAudio.Instance?.PlayTick();
            RecomputeHoverValidity();
            if (at.x >= 0)
                BuildPlacement.FlashGood(at, $"Undone — {undone} site{(undone == 1 ? "" : "s")}, {ResourceIcons.Refund(refundM, refundE)} back");
            return;
        }

        SimpleAudio.Instance?.PlayTick();
        if (finishedSkipped > 0)
            NotificationManager.Instance?.Push("Nothing left to undo",
                $"Those are already built. Demolish them (X) for a {SurfaceBuildManager.DemolishRefund * 100f:F0}% refund.", null, NotifKind.Info);
    }
}

/// A Build-tray card that IS its button (2026-12-09): lightens while hovered, and shows a white frame round
/// the whole card while its structure is held. Colours are written directly, never through the Button's
/// ColorBlock — the side panel rebuilds as the economy ticks, and a tint that fades restarts its fade on
/// every rebuild, which strobes (see UIFactory.Button). Hover comes from pointer events, which also fire
/// for a freshly rebuilt card that appears under a still cursor.
public class TrayCardHover : MonoBehaviour, UnityEngine.EventSystems.IPointerEnterHandler,
                             UnityEngine.EventSystems.IPointerExitHandler
{
    Image plate;
    Button button;
    System.Func<bool> isSelected;
    GameObject frame;
    bool hovered;
    Color baseColor, hoverColor;
    int lastState = -1;

    public void Init(Image plate, Button button, System.Func<bool> isSelected)
    {
        this.plate = plate;
        this.button = button;
        this.isSelected = isSelected;
        baseColor = plate != null ? plate.color : UITheme.RowBg;
        hoverColor = new Color(Mathf.Min(1f, baseColor.r + 0.07f), Mathf.Min(1f, baseColor.g + 0.08f),
                               Mathf.Min(1f, baseColor.b + 0.10f), Mathf.Max(baseColor.a, 0.95f));

        // The selection box: four 2px white edges, outside the card's layout.
        frame = UIFactory.NewUI(transform, "SelectFrame");
        frame.AddComponent<LayoutElement>().ignoreLayout = true;
        UIFactory.Stretch(frame.GetComponent<RectTransform>());
        Edge(new Vector2(0, 1), new Vector2(1, 1), new Vector2(0, -2), Vector2.zero);
        Edge(new Vector2(0, 0), new Vector2(1, 0), Vector2.zero, new Vector2(0, 2));
        Edge(new Vector2(0, 0), new Vector2(0, 1), Vector2.zero, new Vector2(2, 0));
        Edge(new Vector2(1, 0), new Vector2(1, 1), new Vector2(-2, 0), Vector2.zero);
        frame.SetActive(false);
        Apply();
    }

    void Edge(Vector2 aMin, Vector2 aMax, Vector2 oMin, Vector2 oMax)
    {
        var e = UIFactory.Panel(frame.transform, "Edge", Color.white);
        e.raycastTarget = false;
        var rt = e.rectTransform;
        rt.anchorMin = aMin; rt.anchorMax = aMax;
        rt.offsetMin = oMin; rt.offsetMax = oMax;
    }

    public void OnPointerEnter(UnityEngine.EventSystems.PointerEventData e) { hovered = true; Apply(); }
    public void OnPointerExit(UnityEngine.EventSystems.PointerEventData e) { hovered = false; Apply(); }
    void OnDisable() { hovered = false; lastState = -1; }
    void Update() => Apply();

    void Apply()
    {
        if (plate == null) return;
        bool sel = isSelected != null && isSelected();
        bool lit = hovered && (button == null || button.interactable);
        int state = (sel ? 2 : 0) + (lit ? 1 : 0);
        if (state == lastState) return;      // write only on change: a colour write dirties the canvas
        lastState = state;
        plate.color = lit ? hoverColor : baseColor;
        if (frame != null && frame.activeSelf != sel) frame.SetActive(sel);
    }
}
