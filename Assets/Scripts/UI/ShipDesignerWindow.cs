using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using TMPro;

// ============================================================================================
// THE SHIP DESIGNER (2026-12-08 outline §8; reworked 2026-12-09 after Star Ruler 2's) — HUD "Design"
//
//   Top:    name, hull, role, size, the design's cost; tools (Paint / Move / Undo / Redo / Clear) and
//           New / Save / Copy / Delete (Dev Mode adds Sandbox and "save as hull defaults").
//   Left:   the components in COLLAPSIBLE categories (only unlocked ones that fit this hull), each row
//           in its system colour with its art; under them the hull's saved designs.
//   Middle: the open design CANVAS (freeform, 2026-12-09: ShipDesign.CanvasW × CanvasH, no fixed hull
//           rectangle) — the ship's shape is whatever is painted, and must be one piece. Middle-drag pans,
//           the wheel zooms (over a weapon it turns the arc instead), "Fit" frames the ship. Components
//           are painted as SYSTEMS (see ShipDesign): a drag that starts on an
//           empty tile lays out a NEW system — its first tile is the primary (turret, nozzle, core) —
//           and a drag that starts inside a system of the selected component grows that one. Two systems
//           of one component can touch and stay separate; a wall is drawn between them. Right-drag
//           erases. In Move mode, drag a system's primary onto another of its own tiles. Under the canvas:
//           a hint line and the interior-space bar (non-armour tiles used / the hull class's budget,
//           red when over). Tiles cut off from the main hull are tinted amber; enclosed empty pockets
//           (not open space) are shaded.
//           FIRING ARCS (2026-12-09): the hovered weapon / point-defence system's arc is drawn as a
//           translucent wedge from its main tile (the "Arcs" toggle draws every one), and the MOUSE WHEEL
//           over such a system turns its facing 45° a notch, in either tool. The grid carries a
//           UIWheelOwner so the wheel there never also zooms the galaxy camera behind the window.
//   Right:  the design's totals (only stats with a mechanic behind them: ShipDesignStats), then the
//           HOVERED SYSTEM (its size-scaled numbers) and HOVERED TILE.
//
// The canvas's cells are built ONCE (on a "board" that pans and scales inside a clipped viewport) and
// RE-COLOURED on edits, not rebuilt: a paint stroke edits a tile per pointer move, and destroying the
// pressed cell mid-drag would lose the drag. A cell's four wall images are made the first time the cell
// is painted, so the ~1100 empty cells cost one image each.
// ============================================================================================
public partial class ShipDesignerWindow : MonoBehaviour   // + ShipDesignerWindow.View3D.cs
{
    public static ShipDesignerWindow Instance;

    GameObject root;
    /// Open and on screen. The Planet View asks, so one Ctrl+Z never undoes in both windows.
    public bool IsOpen => root != null && root.activeSelf;
    TMP_InputField nameField;
    TMP_Text hullLabel, roleLabel, sizeLabel, costText, statusText, powerText, statsText, hoverText, problemsText, hintText, spaceText;
    TMP_Text lockHint;   // "More hulls unlock with research: …" (the locked hulls themselves are hidden), 2026-12-09
    RectTransform listHolder, paletteHolder, gridHolder, powerFill, spaceFill;
    Image powerFillImg, spaceFillImg;
    RawImage hullThumb;   // the hull's model class, as a thumbnail in the hull stepper (ShipThumbnails)
    UnityEngine.UI.Button paintButton, moveButton, arcsButton, mirrorButton;
    UnityEngine.UI.Button undoButton, redoButton;   // 2026-12-15: greyed out when their history is empty
    bool showAllArcs;
    // FORWARD ARROW (2026-12-14, outline §9): the old fixed "< stern ... bow >" caption is now an arrow
    // overlay on the canvas pointing at the bow (+x), on by default for ships and toggled by "Fwd". The
    // choice is remembered in PlayerPrefs (the designer had no prefs before; same try/catch pattern as
    // MapGridToggle / PerfOverlay, so a locked prefs store never breaks the window).
    const string ForwardPrefKey = "ShipDesigner.ForwardArrow";
    bool showForward = true;
    UnityEngine.UI.Button forwardButton;
    GameObject forwardArrow;
    // MIRROR (polish 2026-12-09): paint / erase on one side of the ship's long axis and the other side
    // follows. The axis is a ROW SUM (y + mirrorY = mirrorAxis2): even = on a row (that row is its own
    // mirror), odd = between two rows. Fixed when the toggle goes on or a design loads, so it doesn't
    // wander while the ship grows; drawn as a line on the board.
    //
    // 2026-12-14 (3D lattice designer P3, outline §9): THREE mirror planes, each on its own toggle —
    //   X (red)   fore-aft:        x + x' = mirrorAxisX2   (a plane across the ship; "forward-backward")
    //   Y (green) port-starboard:  y + y' = mirrorAxis2    (the old gold line, now green; `mirror` is its toggle)
    //   Z (blue)  dorsal-ventral:  z + z' = mirrorAxisZ2
    // Each sum is even = through cell centres, odd = between cells. Any combination: a brush stroke is copied
    // to every reflection of the enabled planes (up to 8 cells), and a stroke stays on its starting side of
    // each plane. The planes are drawn in the 3D view with draggable corner tabs (ShipDesignerWindow.Lattice.cs).
    bool mirror;                  // Y
    bool mirrorX, mirrorZ;
    int mirrorAxis2 = ShipDesign.CanvasH - 2;
    int mirrorAxisX2 = ShipDesign.CanvasW - 2, mirrorAxisZ2;
    /// The stroke's mirrored systems, per reflection mask (bit 1 = X, 2 = Y, 4 = Z).
    readonly int[] mirrorGroups = new int[8];
    int strokeSide, strokeSideX, strokeSideZ;   // which side of each plane the stroke paints (-1 / +1; 0 = not decided yet)
    Image axisLine, axisLineX;
    readonly Image[] mirrorCursors = new Image[3];   // the Plan board: copies on the active layer
    // Hover changes are coalesced to one refresh per frame, and the (whole-board) re-colour only runs
    // when the hovered SYSTEM changes: an exit + enter pair per tile used to repaint the board twice.
    bool hoverPending;
    int shownHoverGroup = -1;
    // The wheel's undo step covers a whole burst of turning one system, not one step per notch.
    int wheelGroup = -1;
    float wheelTime;
    readonly List<RawImage> wedges = new List<RawImage>();
    static readonly Dictionary<int, Texture2D> wedgeTex = new Dictionary<int, Texture2D>();
    ShipDesign working;          // the design on the bench (a copy until saved)
    ShipDesign source;           // the library design it came from, or null for a new one
    string selectedComponent = "arm_composite";
    GameObject devRow;
    TMP_Text designAsLabel;   // Dev Mode "Design as: <race>" (2026-12-10): ShipDesign.species of the bench design
    bool paintMode = true;
    readonly HashSet<ComponentKind> collapsed = new HashSet<ComponentKind>();
    ShipDesignStats lastStats;

    // The palette's categories, in SR2's order: control first, then guns, drives, defences, equipment.
    static readonly ComponentKind[] CatKinds =
    {
        ComponentKind.Command, ComponentKind.Weapon, ComponentKind.PointDefense, ComponentKind.Thruster, ComponentKind.Power,
        ComponentKind.Shield, ComponentKind.Armor, ComponentKind.Sensor, ComponentKind.Bay, ComponentKind.Special
    };
    static readonly string[] CatNames =
    {
        "Control", "Weapons", "Point Defense", "Propulsion", "Power", "Shields", "Armour", "Sensors", "Bays & Supply", "Special"
    };

    // ---- grid views ----
    class CellView { public Image bg; public RawImage art; public Outline outline; public Image[] walls; }
    CellView[,] cells;
    readonly ShipBlockArt.Board blockArt = new ShipBlockArt.Board();   // the cells' connected tile art (UI/ShipBlockArt.cs)
    int cellsW, cellsH;
    const float cellSize = 32f;          // board units per tile; the board's scale is the zoom
    Image cursor;
    // The board (all cells, wedges and the cursor) pans and zooms inside gridHolder, which clips it.
    RectTransform board;
    float zoom = 1f;
    const float MinZoom = 0.25f, MaxZoom = 2.5f;
    bool needFit = true;                 // frame the ship once the viewport has its real size
    bool panning;
    Vector2 panLast;
    static Texture2D boardTex;
    // Wall sides, in the same order as CellView.walls: right, left, below (+y is down the grid), above.
    static readonly Vector2Int[] Sides = { new Vector2Int(1, 0), new Vector2Int(-1, 0), new Vector2Int(0, 1), new Vector2Int(0, -1) };
    static readonly Color SysWall = new Color(0.55f, 0.58f, 0.63f, 1f);
    static readonly Color TwinWall = new Color(0.86f, 0.88f, 0.92f, 1f);   // between two systems of ONE component: brightest, so they read as two
    static readonly Color HullWall = new Color(0.30f, 0.34f, 0.40f, 1f);
    static readonly Color HoverWall = new Color(1f, 1f, 1f, 1f);

    // ---- the pointer ----
    enum Stroke { None, Paint, Erase, MovePrimary }
    Stroke stroke;
    int strokeGroup;
    // 2026-12-14: lattice cells (x, y, z) — see "pointer" below.
    Vector3Int strokeFrom, strokeLast = new Vector3Int(-1, -1, 0);
    Vector3Int hover = new Vector3Int(-1, -1, 0);

    // ---- undo: whole-layout snapshots, which are small ----
    readonly List<string> undo = new List<string>();
    readonly List<string> redo = new List<string>();
    // 2026-12-14: each step also keeps the skin (JSON; null = none), kept in step with undo / redo. The layout
    // snapshot leaves the skin out, and Shift moves the skin's finish / paint maps, so without this an Undo of
    // Recenter or a nudge would put the tiles back but leave the paint where it was moved to.
    readonly List<string> undoSkin = new List<string>();
    readonly List<string> redoSkin = new List<string>();
    const int UndoDepth = 60;

    const float TopBar = 70f;

    public static void Create(Transform parent)
    {
        if (Instance != null) return;
        var go = new GameObject("ShipDesignerWindow");
        go.transform.SetParent(parent, false);
        Instance = go.AddComponent<ShipDesignerWindow>();
        Instance.Build(parent);
    }

    public void Toggle()
    {
        bool show = !root.activeSelf;
        if (show) Open(); else root.SetActive(false);
    }

    public void Open()
    {
        ShipDesignLibrary.EnsureDefaults();
        // A new game or a load replaces the whole library: drop a bench design from the old one. A bench
        // design on a hull that is hidden now (a new campaign, Dev Mode turned off) goes too.
        if (working == null || (source != null && !ShipDesignLibrary.Contains(source))
            || !ShipDesignLibrary.HullUnlocked(working.Hull)) LoadFirstUnlocked();
        root.SetActive(true);
        root.GetComponent<RectTransform>().SetAsLastSibling();
        RefreshAll();
    }

    void Build(Transform parent)
    {
        var content = UIFactory.Window(parent, "Ship Designer", new Vector2(1320, 780), out root, out _);
        root.GetComponent<RectTransform>().anchoredPosition = Vector2.zero;
        // 2026-12-14: the designer is a full-screen workspace by default (WindowMaximise): □ in the title bar
        // or a double-click on it toggles back to a 1320x780 window, which the corner grip resizes.
        WindowMaximise.Add(root, true);

        // ---- top bar: the design ----
        var row1 = HRow(content, 0f, 30f);
        nameField = UIFactory.InputField(row1, "Design name", "", 28);
        Width(nameField.gameObject, 210f);
        nameField.onEndEdit.AddListener(v => { if (working != null) { working.name = v; BuildStats(); } });
        Btn(row1, "Random", () => { if (working == null) return; working.name = ShipDesign.RandomName(working.hull, working.role); nameField.text = working.name; BuildStats(); }, 70f);
        hullLabel = Stepper(row1, () => StepHull(-1), () => StepHull(1), 292f);
        hullThumb = ShipThumbnails.Icon(hullLabel.transform.parent, UnitType.Fighter, ShipThumbnails.PlayerCiv, 28f, null);
        hullThumb.transform.SetSiblingIndex(1);   // between "<" and the hull's name
        roleLabel = Stepper(row1, () => StepRole(-1), () => StepRole(1), 200f);
        sizeLabel = Stepper(row1, () => StepSize(-1), () => StepSize(1), 240f);
        costText = UIFactory.Text(row1, "", UITheme.SmallSize, UITheme.Text, TextAlignmentOptions.Right);
        Flex(costText.gameObject);

        // ---- top bar: tools ----
        var row2 = HRow(content, 34f, 28f);
        paintButton = Btn(row2, "Paint", () => SetMode(true), 64f);
        moveButton = Btn(row2, "Move", () => SetMode(false), 64f);
        UIFactory.Tooltip(paintButton.gameObject, "Paint systems anywhere on the canvas — the ship is what you paint (right-drag erases).");
        UIFactory.Tooltip(moveButton.gameObject, "Drag a system's main tile (turret, nozzle, core) onto another of its own tiles.");
        // 2026-12-15: kept, so they grey out when there is nothing to undo / redo (Update), and named in tooltips.
        undoButton = Btn(row2, "Undo", Undo, 56f);
        redoButton = Btn(row2, "Redo", Redo, 56f);
        UIFactory.Tooltip(undoButton.gameObject, "Undo the last edit (Ctrl+Z): painting, erasing, turning, flipping, shapes, bevels, nudges, Clear...");
        UIFactory.Tooltip(redoButton.gameObject, "Redo (Ctrl+Y or Ctrl+Shift+Z).");
        Btn(row2, "Clear", ClearAll, 56f);
        arcsButton = Btn(row2, "Arcs", () => { showAllArcs = !showAllArcs; RefreshTools(); RefreshGrid(); }, 52f);
        UIFactory.Tooltip(arcsButton.gameObject, "Show every weapon and point-defence firing arc (hover one to see just its own). Mouse wheel over a system turns it.");
        // 2026-12-14: forward-arrow toggle (see showForward).
        forwardButton = Btn(row2, "Fwd", ToggleForward, 44f);
        UIFactory.Tooltip(forwardButton.gameObject, "Show the forward arrow on the canvas: it points at the bow, the way the ship flies.");
        mirrorButton = Btn(row2, "Mirror", ToggleMirror, 60f);
        UIFactory.Tooltip(mirrorButton.gameObject, "Symmetry: paint or erase on one side of the ship's long axis (the green Y plane) and the other side follows. " +
            "The plane is set through the middle of the ship when you turn this on. The slice bar adds the fore-aft (X, red) and dorsal-ventral (Z, blue) planes.");
        BuildOrientButtons(row2);   // 2026-12-14 rotate any part: Roll / Flip / Upright (ShipDesignerWindow.Orient.cs)
        var fitButton = Btn(row2, "Fit", FitView, 40f);
        UIFactory.Tooltip(fitButton.gameObject, "Frame the ship on the canvas. Middle-drag pans; the mouse wheel zooms (over a weapon it turns its arc instead).");
        // 2026-12-14 (outline §9 "Construct Recenter"): move the whole design to the middle of the canvas, so
        // a ship built against one edge has room to grow. The arrow keys nudge it one tile at a time.
        var centreButton = Btn(row2, "Center", Recenter, 56f);
        UIFactory.Tooltip(centreButton.gameObject, "Move the whole design to the middle of the canvas (Undo puts it back). " +
            "The arrow keys nudge it one tile at a time.");
        BuildView3DButton(row2);   // Design | View 3D (ShipDesignerWindow.View3D.cs)
        Spacer(row2, 10f);
        // 2026-12-14: the small "New" button that stood here moved to a large "+ New Design" at the top of
        // the design list (outline §9), which also makes room for Center and Fwd on this row.
        Btn(row2, "Save", SaveDesign, 56f);
        Btn(row2, "Copy", CopyDesign, 56f);
        Btn(row2, "Delete", DeleteDesign, 64f);
        devRow = UIFactory.NewUI(row2, "Dev");
        var dh = devRow.AddComponent<HorizontalLayoutGroup>();
        dh.spacing = 4; dh.childControlWidth = true; dh.childControlHeight = true; dh.childForceExpandWidth = false; dh.childForceExpandHeight = true;
        Width(devRow, 430f);
        // DESIGN AS (Dev Mode, 2026-12-10): which race's civ style the design is drawn and built in. Every
        // block of every race is placeable in Dev Mode; outside it the selector is hidden and a design with
        // another race's exclusive blocks shows a Problem and won't build.
        designAsLabel = Stepper(devRow.transform, () => StepDesignAs(-1), () => StepDesignAs(1), 176f);
        UIFactory.Tooltip(designAsLabel.transform.parent.gameObject, "Dev Mode: design (and build) this ship as another race — its civ style in View 3D, " +
            "the thumbnails and the built ship. Every race's blocks are available while Dev Mode is on. Your own race = the default.");
        Btn(devRow.transform, "Sandbox", () => SandboxWindow.Instance?.Toggle(), 90f);
        Btn(devRow.transform, "Save as defaults", () =>
        {
            bool ok = ShipDesignLibrary.SaveDefaultsFile(out string where);
            SetStatus(ok ? $"Saved hull defaults to {where}" : "Could not save the defaults (see console).", ok);
        }, 150f);
        statusText = UIFactory.Text(row2, "", UITheme.SmallSize, UITheme.SubText, TextAlignmentOptions.Left);
        statusText.textWrappingMode = TextWrappingModes.NoWrap; statusText.overflowMode = TextOverflowModes.Ellipsis;
        Flex(statusText.gameObject);

        // ---- left: categories over the hull's designs ----
        // 2026-12-14 designer browser: the parts browser (search, sort, chips, favourites / recent, categories)
        // gets 64% of the column; the design list below is compact now (ShipDesignerWindow.Browser.cs, .Sections.cs).
        var palBox = Region(content, 0f, 0.21f, 0.36f, 1f, TopBar, 0f);
        BuildBrowserFrame(palBox);   // 2026-12-14 designer browser hook: header + the scroll list (paletteHolder)
        var pv = paletteHolder.GetComponent<VerticalLayoutGroup>();
        pv.spacing = 2; pv.padding = new RectOffset(4, 4, 4, 4);

        var listBox = Region(content, 0f, 0.21f, 0f, 0.36f, 4f, 0f);
        UIFactory.VerticalLayout(listBox, 2, new RectOffset(2, 2, 2, 2));
        BuildDesignListHeader(listBox);   // 2026-12-14 designer browser hook: "DESIGNS" + its search box (Sections.cs)
        // 2026-12-14 P5 (outline §9): the list is three sections (Military / Civilian / Stations), each with its
        // own big "+ New Design" (ShipDesignerWindow.Sections.cs).
        var listHold = UIFactory.NewUI(listBox, "ListBox");
        UIFactory.AddLayout(listHold, 100).flexibleHeight = 1;
        UIFactory.ScrollView(listHold.transform, out listHolder);
        // Unobtrusive: which research brings more hulls / roles (they are hidden until then). Hover for detail.
        lockHint = UIFactory.WrapText(listBox, "", UITheme.SmallSize - 1, UITheme.SubText);
        lockHint.raycastTarget = true;   // UIFactory text ignores the pointer; this one carries a hover tooltip

        // ---- middle: grid, hint line, interior space ----
        // 2026-12-14 designer browser: 52 (was 76) — the two-line help paragraph under the view is a one-line hint strip.
        gridHolder = Region(content, 0.215f, 0.70f, 0f, 1f, TopBar, 52f);
        gridHolder.gameObject.AddComponent<Image>().color = new Color(0.03f, 0.05f, 0.08f, 0.9f);
        gridHolder.gameObject.AddComponent<UIWheelOwner>();   // the wheel turns facings / zooms here; the camera must not zoom too
        gridHolder.gameObject.AddComponent<RectMask2D>();     // the board pans and zooms under it
        // Off the board (zoomed out past its edge) the viewport itself pans and zooms.
        var viewEvents = gridHolder.gameObject.AddComponent<DesignerCell>();
        viewEvents.onDown = button => { if (button == PointerEventData.InputButton.Middle) BeginPan(); };
        viewEvents.onScroll = delta => ZoomAt(delta);

        // 2026-12-14 designer browser hook: the one-line contextual hint strip (hintText), its "? Controls" button
        // and the Controls panel the old help paragraphs moved into (ShipDesignerWindow.HelpPanel.cs).
        BuildHintStrip(content);

        var spaceBg = UIFactory.Panel(content, "InteriorSpace", UITheme.TrackBg);
        var srt = spaceBg.rectTransform;
        srt.anchorMin = new Vector2(0.215f, 0f); srt.anchorMax = new Vector2(0.70f, 0f); srt.pivot = new Vector2(0.5f, 0f);
        srt.offsetMin = new Vector2(0f, 0f); srt.offsetMax = new Vector2(0f, 24f);
        spaceFillImg = UIFactory.Panel(spaceBg.transform, "Fill", UITheme.Good);
        spaceFill = spaceFillImg.rectTransform;
        spaceFill.anchorMin = Vector2.zero; spaceFill.anchorMax = new Vector2(0f, 1f); spaceFill.offsetMin = spaceFill.offsetMax = Vector2.zero;
        spaceText = UIFactory.Text(spaceBg.transform, "", UITheme.SmallSize, UITheme.Text, TextAlignmentOptions.Center);
        UIFactory.Stretch(spaceText.rectTransform);

        // ---- right: totals, hovered system, hovered tile ----
        var right = Region(content, 0.71f, 1f, 0f, 1f, TopBar, 0f);
        UIFactory.ScrollView(right, out RectTransform statsCol);
        var sv = statsCol.GetComponent<VerticalLayoutGroup>();
        sv.spacing = 4; sv.padding = new RectOffset(8, 8, 6, 6);
        // 2026-12-14 designer browser hook: warnings at the top, then collapsible Overview / Defence / Offence /
        // Mobility / Logistics / Performance (+ an empty Synergies slot) and Selected & hovered
        // (ShipDesignerWindow.StatsPanel.cs). It assigns powerText, the power bar, problemsText, statsText, hoverText.
        BuildStatsColumn(statsCol);
        BuildInfoCard(content);   // 2026-12-14 designer browser hook: the part info card (ShipDesignerWindow.InfoCard.cs), built last = on top

        try { showForward = PlayerPrefs.GetInt(ForwardPrefKey, 1) != 0; } catch { showForward = true; }
        GameMode.OnChanged += OnDevChanged;
        TechManager.OnChanged += OnTechChanged;
        DesignBalance.OnChanged += OnDevChanged;       // sandbox sliders change limits and bonuses live
        ShipDesignLibrary.OnChanged += OnLibraryChanged;
        root.SetActive(false);
    }

    void OnDestroy()
    {
        CloseView3D();
        CloseLattice();
        GameMode.OnChanged -= OnDevChanged;
        TechManager.OnChanged -= OnTechChanged;
        DesignBalance.OnChanged -= OnDevChanged;
        ShipDesignLibrary.OnChanged -= OnLibraryChanged;
    }

    void OnLibraryChanged()
    {
        if (root == null || !root.activeSelf) return;
        if (source != null && !ShipDesignLibrary.Contains(source)) LoadFirstUnlocked();
        else RefreshAll();
    }

    Vector2 lastGridSize;
    void Update()
    {
        TickView3D();
        UpdatePerformanceHover();
        if (root == null || !root.activeSelf || working == null || gridHolder == null) return;
        TickLattice();   // the 3D build view (ShipDesignerWindow.Lattice.cs)
        TickDesignerBrowser();   // 2026-12-14 designer browser hook: search Esc, info card, hint strip (HelpPanel.cs)
        ShipBlockArt.SetDisplaySize(cellSize * zoom);   // crisp when near size, smooth when zoomed far out
        // The window can be resized by its grip: keep the board in view when the area really changes,
        // and frame a newly loaded design once the viewport has its real size.
        var sz = gridHolder.rect.size;
        if ((sz - lastGridSize).sqrMagnitude > 1f) { lastGridSize = sz; ClampPan(); }
        if (needFit && sz.x > 10f && sz.y > 10f && board != null) FitView();
        if (panning)
        {
            if (!Input.GetMouseButton(2)) panning = false;
            else if (ViewPoint(out Vector2 now)) { board.anchoredPosition += now - panLast; panLast = now; ClampPan(); }
        }
        // Hover moves since last frame: one refresh, and the board only when the hovered system changed.
        if (hoverPending)
        {
            hoverPending = false;
            var hp = working.At(hover.x, hover.y, hover.z);
            if ((hp != null ? hp.group : -1) != shownHoverGroup) RefreshGrid();
            UpdateHover();
        }
        // A release outside every cell (or outside the window) still ends the stroke.
        if (stroke != Stroke.None && !Input.GetMouseButton(0) && !Input.GetMouseButton(1)) EndStroke();
        // Ctrl+Z / Ctrl+Shift+Z, and (2026-12-15) Ctrl+Y for redo too, the other common binding: ControlGroups'
        // at-will key is a BARE Y (it ignores Y with Ctrl held), so Ctrl+Y is free. Not mid-stroke: an undo under
        // a held brush would restore a layout the stroke then keeps painting into.
        if (!UIFactory.IsTypingInField() && stroke == Stroke.None && (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)))
        {
            if (Input.GetKeyDown(KeyCode.Z))
            {
                if (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)) Redo(); else Undo();
            }
            else if (Input.GetKeyDown(KeyCode.Y)) Redo();
        }
        if (undoButton != null && undoButton.interactable != (undo.Count > 0)) undoButton.interactable = undo.Count > 0;
        if (redoButton != null && redoButton.interactable != (redo.Count > 0)) redoButton.interactable = redo.Count > 0;
        // FINE NUDGE (2026-12-14, outline §9): the arrow keys move the whole design one tile (ShipDesign.Shift,
        // one undo step each). Only on the Design side (not View 3D), not mid-stroke, and only while the designer
        // has focus (KeysFocus: front window, no text field, no pause menu). Ctrl/Alt + arrow is left alone.
        if (!v3On && stroke == Stroke.None && KeysFocus()
            && !Input.GetKey(KeyCode.LeftControl) && !Input.GetKey(KeyCode.RightControl)
            && !Input.GetKey(KeyCode.LeftAlt) && !Input.GetKey(KeyCode.RightAlt))
        {
            int ndx = 0, ndy = 0;
            if (Input.GetKeyDown(KeyCode.LeftArrow)) ndx = -1; else if (Input.GetKeyDown(KeyCode.RightArrow)) ndx = 1;
            if (Input.GetKeyDown(KeyCode.UpArrow)) ndy = -1; else if (Input.GetKeyDown(KeyCode.DownArrow)) ndy = 1;   // +y is down the grid
            if ((ndx != 0 || ndy != 0) && !ShiftDesign(ndx, ndy))
                SetStatus("Can't nudge that way: part of the design would leave the canvas.", false);
        }
    }

    void OnDevChanged()
    {
        if (root == null || !root.activeSelf) return;
        // Dev Mode off hides the unresearched hulls again: don't leave one on the bench.
        if (working != null && !ShipDesignLibrary.HullUnlocked(working.Hull)) LoadFirstUnlocked();
        else RefreshAll();
    }
    void OnTechChanged() { if (root != null && root.activeSelf) RefreshAll(); }

    // ---------------------------------------------------------------------------------------------
    // Layout helpers
    static RectTransform Region(RectTransform parent, float x0, float x1, float y0, float y1, float top, float bottom)
    {
        var rt = UIFactory.NewUI(parent, "Region").GetComponent<RectTransform>();
        rt.anchorMin = new Vector2(x0, y0); rt.anchorMax = new Vector2(x1, y1);
        rt.offsetMin = new Vector2(0f, bottom); rt.offsetMax = new Vector2(0f, -top);
        return rt;
    }

    static RectTransform HRow(RectTransform parent, float top, float height)
    {
        var go = UIFactory.NewUI(parent, "Row");
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = new Vector2(0f, 1f); rt.anchorMax = new Vector2(1f, 1f); rt.pivot = new Vector2(0.5f, 1f);
        rt.sizeDelta = new Vector2(0f, height); rt.anchoredPosition = new Vector2(0f, -top);
        var h = go.AddComponent<HorizontalLayoutGroup>();
        h.spacing = 4; h.childControlWidth = true; h.childControlHeight = true;
        h.childForceExpandWidth = false; h.childForceExpandHeight = true;
        return rt;
    }

    static void Width(GameObject go, float w)
    {
        var le = UIFactory.Ensure<LayoutElement>(go);
        le.preferredWidth = w; le.minWidth = w * 0.6f; le.flexibleWidth = 0;
    }

    static void Flex(GameObject go)
    {
        var le = UIFactory.Ensure<LayoutElement>(go);
        le.flexibleWidth = 1; le.minWidth = 40f;
    }

    static void Spacer(Transform parent, float w) => Width(UIFactory.NewUI(parent, "Spacer"), w);

    static UnityEngine.UI.Button Btn(Transform parent, string label, System.Action onClick, float width)
    {
        var b = UIFactory.Button(parent, label, onClick, 26);
        Width(b.gameObject, width);
        var t = b.GetComponentInChildren<TMP_Text>();
        t.enableAutoSizing = true; t.fontSizeMin = 9; t.fontSizeMax = UITheme.BodySize;
        return b;
    }

    static TMP_Text Stepper(Transform parent, System.Action prev, System.Action next, float width)
    {
        var row = UIFactory.NewUI(parent, "Stepper");
        var h = row.AddComponent<HorizontalLayoutGroup>();
        h.spacing = 2; h.childControlWidth = true; h.childControlHeight = true; h.childForceExpandWidth = false; h.childForceExpandHeight = true;
        Width(row, width);
        Btn(row.transform, "<", prev, 26f);
        var label = UIFactory.Text(row.transform, "", UITheme.SmallSize, UITheme.Text, TextAlignmentOptions.Center);
        label.textWrappingMode = TextWrappingModes.NoWrap; label.overflowMode = TextOverflowModes.Ellipsis;
        Flex(label.gameObject);
        Btn(row.transform, ">", next, 26f);
        return label;
    }

    void SetStatus(string text, bool good)
    {
        if (statusText == null) return;
        statusText.text = text;
        statusText.color = good ? UITheme.Good : UITheme.Warn;
    }

    void SetMode(bool paint)
    {
        paintMode = paint;
        stroke = Stroke.None;
        RefreshTools();
        UpdateCursor();
    }

    /// 2026-12-14: may the designer's plain keys (arrow nudge, View 3D's WASD orbit) act this frame? Open, no
    /// text field focused (the name box, a prompt), no pause menu, and no other WINDOW (UIFactory.Window
    /// roots carry WindowFit) open in front of it — clicking a window's title bar brings it to the front.
    bool KeysFocus()
    {
        if (!IsOpen || UIFactory.IsTypingInField()) return false;
        if (EscapeMenu.Instance != null && EscapeMenu.Instance.IsOpen) return false;
        var t = root.transform;
        var parent = t.parent;
        if (parent == null) return true;
        for (int i = t.GetSiblingIndex() + 1; i < parent.childCount; i++)
        {
            var c = parent.GetChild(i);
            if (c.gameObject.activeSelf && c.GetComponent<WindowFit>() != null) return false;
        }
        return true;
    }

    // ---- recenter / nudge (2026-12-14, outline §9) ----
    /// Move the whole design by (dx, dy) tiles as one undo step. False (and no undo step, no change) when
    /// any of it would leave the canvas — checked BEFORE PushUndo, which would otherwise clear Redo for nothing.
    bool ShiftDesign(int dx, int dy) => ShiftDesign(dx, dy, 0);

    /// 2026-12-14 lattice: dz moves the whole design up / down a layer (Shift+PageUp / PageDown).
    bool ShiftDesign(int dx, int dy, int dz)
    {
        if (working == null || (dx == 0 && dy == 0 && dz == 0)) return false;
        if (!working.CanShift(dx, dy, dz)) return false;
        PushUndo();
        working.Shift(dx, dy, dz);
        // The mirror planes go with the ship (even a plane dragged off-centre keeps its place on the hull).
        mirrorAxisX2 += 2 * dx; mirrorAxis2 += 2 * dy; mirrorAxisZ2 += 2 * dz;
        PlaceAxis();
        RefreshEdit();
        return true;
    }

    /// Shift the design so the centre of its bounds sits on the canvas's centre (and, 2026-12-14, its layers
    /// around layer 0 — the lattice's middle), then frame it.
    void Recenter()
    {
        if (working == null || !working.Bounds(out int x0, out int y0, out int x1, out int y1)) { SetStatus("Nothing to recenter yet.", false); return; }
        int dx = (ShipDesign.CanvasW - 1 - (x0 + x1)) / 2;
        int dy = (ShipDesign.CanvasH - 1 - (y0 + y1)) / 2;
        working.LayerBounds(out int z0, out int z1);
        int dz = -(z0 + z1) / 2;
        if (dx == 0 && dy == 0 && dz == 0) { SetStatus("Already centred.", true); FitView(); return; }
        if (!ShiftDesign(dx, dy, dz)) { SetStatus("Can't recenter: part of the design would leave the canvas.", false); return; }
        if (dz != 0) { layerZ = Mathf.Clamp(layerZ + dz, ShipDesign.LayerMin, ShipDesign.LayerMax); RefreshGrid(); }   // stay on the same deck of the ship
        L3RefreshBar();
        FitView();
        SetStatus("Recentred — Undo puts it back.", true);
    }

    // ---- forward arrow (2026-12-14) ----
    void ToggleForward()
    {
        showForward = !showForward;
        try { PlayerPrefs.SetInt(ForwardPrefKey, showForward ? 1 : 0); PlayerPrefs.Save(); } catch { }
        RefreshTools();
    }

    /// Every hull today is a ship; a future station / starbase hull has no bow, so no arrow.
    static bool IsShipHull(string hullId)
    {
        if (string.IsNullOrEmpty(hullId)) return true;
        string h = hullId.ToLowerInvariant();
        return !h.Contains("station") && !h.Contains("starbase");
    }

    /// The arrow overlay along the top of the canvas viewport: "stern ———> bow", in the old caption's colours.
    /// Built of plain Images (a shaft and a two-bar head) rather than a glyph the font might not have.
    GameObject BuildForwardArrow(RectTransform parent)
    {
        var go = UIFactory.NewUI(parent, "ForwardArrow");
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 1f); rt.pivot = new Vector2(0.5f, 1f);
        rt.sizeDelta = new Vector2(240f, 22f); rt.anchoredPosition = new Vector2(0f, -2f);
        var col = new Color(1f, 0.69f, 0.44f, 0.9f);   // #FFB070, the old "bow >"
        var shaft = UIFactory.Panel(rt, "Shaft", col);
        shaft.raycastTarget = false;
        var srt = shaft.rectTransform;
        srt.anchorMin = srt.anchorMax = new Vector2(0.5f, 0.5f); srt.pivot = new Vector2(0.5f, 0.5f);
        srt.sizeDelta = new Vector2(120f, 3f); srt.anchoredPosition = Vector2.zero;
        for (int i = 0; i < 2; i++)
        {
            // Each head bar's RIGHT end sits on the shaft's tip; turned ±40° it makes the ">".
            var bar = UIFactory.Panel(rt, "Head", col);
            bar.raycastTarget = false;
            var brt = bar.rectTransform;
            brt.anchorMin = brt.anchorMax = new Vector2(0.5f, 0.5f); brt.pivot = new Vector2(1f, 0.5f);
            brt.sizeDelta = new Vector2(14f, 3f); brt.anchoredPosition = new Vector2(61f, 0f);
            brt.localRotation = Quaternion.Euler(0f, 0f, i == 0 ? 40f : -40f);
        }
        var stern = UIFactory.Text(rt, "<size=11><color=#9FB4C8>stern</color></size>", UITheme.SmallSize, UITheme.SubText, TextAlignmentOptions.Right);
        stern.raycastTarget = false;
        var trt = stern.rectTransform;
        trt.anchorMin = new Vector2(0f, 0f); trt.anchorMax = new Vector2(0f, 1f); trt.pivot = new Vector2(0f, 0.5f);
        trt.sizeDelta = new Vector2(52f, 0f); trt.anchoredPosition = Vector2.zero;
        var bow = UIFactory.Text(rt, "<size=11><color=#FFB070><b>BOW</b></color></size>", UITheme.SmallSize, UITheme.SubText, TextAlignmentOptions.Left);
        bow.raycastTarget = false;
        var bwt = bow.rectTransform;
        bwt.anchorMin = new Vector2(1f, 0f); bwt.anchorMax = new Vector2(1f, 1f); bwt.pivot = new Vector2(1f, 0.5f);
        bwt.sizeDelta = new Vector2(52f, 0f); bwt.anchoredPosition = Vector2.zero;
        return go;
    }

    // ---- mirror ----
    static readonly Color MirrorColX = new Color(1f, 0.32f, 0.32f), MirrorColY = new Color(0.35f, 0.95f, 0.45f), MirrorColZ = new Color(0.35f, 0.55f, 1f);

    bool AnyMirror => mirror || mirrorX || mirrorZ;
    /// The enabled planes as reflection bits: 1 = X, 2 = Y, 4 = Z.
    int MirrorMask => (mirrorX ? 1 : 0) | (mirror ? 2 : 0) | (mirrorZ ? 4 : 0);

    void ToggleMirror() => ToggleMirrorAxis(2);

    /// Turn one plane on / off (bit 1 = X fore-aft, 2 = Y port-starboard, 4 = Z dorsal-ventral). A plane that
    /// comes on is put through the middle of the ship.
    void ToggleMirrorAxis(int bit)
    {
        bool on;
        if (bit == 1) on = mirrorX = !mirrorX;
        else if (bit == 4) on = mirrorZ = !mirrorZ;
        else on = mirror = !mirror;
        if (on) RecomputeAxis(bit);
        PlaceAxis();
        RefreshTools();
        L3RefreshBar();
        UpdateCursor();
        string which = bit == 1 ? "fore-aft (red, X)" : bit == 4 ? "dorsal-ventral (blue, Z)" : "port-starboard (green, Y)";
        SetStatus(on ? $"Mirror {which} on: the far side of the plane follows your brush. Drag a plane's corner tab in 3D to move it."
                     : $"Mirror {which} off.", true);
    }

    /// Every plane through the middle of the ship (bounds sum), or the lattice's middle when it is empty.
    void RecomputeAxis() => RecomputeAxis(7);

    void RecomputeAxis(int bits)
    {
        // Declared first (2026-12-14, first Unity compile: CS0165): `out int` inside `a && b(out ...)` is not
        // definitely assigned when `a` is false, even though the next line covers that case.
        int ax0 = 0, ay0 = 0, ax1 = ShipDesign.CanvasW - 2, ay1 = ShipDesign.CanvasH - 2;
        bool any = working != null && working.Bounds(out ax0, out ay0, out ax1, out ay1);
        if (!any) { ax0 = 0; ax1 = ShipDesign.CanvasW - 2; ay0 = 0; ay1 = ShipDesign.CanvasH - 2; }
        int az0 = 0, az1 = 0;
        if (any) working.LayerBounds(out az0, out az1);
        if ((bits & 1) != 0) mirrorAxisX2 = ax0 + ax1;
        if ((bits & 2) != 0) mirrorAxis2 = ay0 + ay1;
        if ((bits & 4) != 0) mirrorAxisZ2 = az0 + az1;
        PlaceAxis();
    }

    void PlaceAxis()
    {
        if (axisLine == null) return;
        axisLine.enabled = mirror;
        axisLine.color = new Color(MirrorColY.r, MirrorColY.g, MirrorColY.b, 0.75f);
        var rt = axisLine.rectTransform;
        rt.sizeDelta = new Vector2(cellsW * cellSize, 3f);
        rt.anchoredPosition = new Vector2(0f, -(mirrorAxis2 + 1) * 0.5f * cellSize);
        axisLine.transform.SetAsLastSibling();
        if (axisLineX != null)
        {
            axisLineX.enabled = mirrorX;
            var xr = axisLineX.rectTransform;
            xr.sizeDelta = new Vector2(3f, cellsH * cellSize);
            xr.anchoredPosition = new Vector2((mirrorAxisX2 + 1) * 0.5f * cellSize, 0f);
            axisLineX.transform.SetAsLastSibling();
        }
        if (cursor != null) cursor.transform.SetAsLastSibling();
        foreach (var mc in mirrorCursors) if (mc != null) mc.transform.SetAsLastSibling();
    }

    /// -1 / 0 / +1: which side of a plane (sum `axis2`) a coordinate is on.
    static int SideOn(int v, int axis2) => 2 * v < axis2 ? -1 : 2 * v > axis2 ? 1 : 0;

    /// -1 / 0 / +1: above the Y axis, on it, below it.
    int SideOf(int y) => SideOn(y, mirrorAxis2);

    /// A cell reflected across the planes in `mask` (bit 1 X, 2 Y, 4 Z).
    Vector3Int Reflect(Vector3Int c, int mask)
        => new Vector3Int((mask & 1) != 0 ? mirrorAxisX2 - c.x : c.x, (mask & 2) != 0 ? mirrorAxis2 - c.y : c.y, (mask & 4) != 0 ? mirrorAxisZ2 - c.z : c.z);

    /// Every distinct mirror copy of a cell under the enabled planes (not the cell itself), with its mask.
    List<KeyValuePair<int, Vector3Int>> MirrorCopies(Vector3Int c)
    {
        var l = new List<KeyValuePair<int, Vector3Int>>();
        int on = MirrorMask;
        if (on == 0) return l;
        for (int m = 1; m < 8; m++)
        {
            if ((m & ~on) != 0) continue;
            var r = Reflect(c, m);
            if (r == c || !working.InGrid(r.x, r.y, r.z)) continue;
            bool dup = false;
            foreach (var kv in l) if (kv.Value == r) { dup = true; break; }
            if (!dup) l.Add(new KeyValuePair<int, Vector3Int>(m, r));
        }
        return l;
    }

    void RefreshTools()
    {
        if (paintButton != null) paintButton.GetComponent<Image>().color = paintMode ? UITheme.ButtonActive : UITheme.ButtonBg;
        if (moveButton != null) moveButton.GetComponent<Image>().color = !paintMode ? UITheme.ButtonActive : UITheme.ButtonBg;
        if (arcsButton != null) arcsButton.GetComponent<Image>().color = showAllArcs ? UITheme.ButtonActive : UITheme.ButtonBg;
        if (mirrorButton != null) mirrorButton.GetComponent<Image>().color = mirror ? UITheme.ButtonActive : UITheme.ButtonBg;
        bool shipHull = working == null || IsShipHull(working.hull);
        if (forwardButton != null)
        {
            forwardButton.GetComponent<Image>().color = showForward && shipHull ? UITheme.ButtonActive : UITheme.ButtonBg;
            forwardButton.interactable = shipHull;
        }
        if (forwardArrow != null) forwardArrow.SetActive(showForward && shipHull);
        // 2026-12-14 designer browser: this paragraph now lives in the Controls panel ("Current tool"); the strip
        // under the build view (hintText) is a one-line contextual hint (ContextHint, HelpPanel.cs).
        toolHelpText = paintMode
                ? "PAINT on the active slice of the 3D lattice (layers by default; X / Y on the slice bar build upright frames and profiles; PageUp / PageDown step it; Plan = the active layer top-down). The ship is what you paint (one piece). Drag from an empty tile for a NEW system, from inside one to grow it; right-drag erases; Ctrl+click picks a tile's component. " +
                  "Weapons, point defence and drives must touch open space directly (armour can't cover a muzzle); reactors, shields, bridges may be buried. " +
                  "Every ship but a fighter or bomber squadron needs a Control Room (Control). " +
                  "Armour and Hull Frame use no interior but add mass. Middle-drag pans; wheel zooms (over a weapon: turns its arc). Arrow keys nudge the whole design; Center recentres it. Ctrl+Z / Ctrl+Shift+Z undo / redo."
                : "MOVE: drag a system's main tile (turret, nozzle, core) onto another tile of the same system. " +
                  "A weapon's, point defence's or drive's main tile must touch open space. Wheel over a weapon turns its arc; elsewhere it zooms. Middle-drag pans. Right-drag erases.";
        RefreshControlsText();
    }

    // ---- hull / role / size ----
    List<HullBalance> UnlockedHulls()
    {
        var l = new List<HullBalance>();
        foreach (var h in DesignBalance.Current.hulls) if (ShipDesignLibrary.HullUnlocked(h)) l.Add(h);
        return l;
    }

    void LoadFirstUnlocked()
    {
        var hulls = UnlockedHulls();
        string hull = hulls.Count > 0 ? hulls[0].id : DesignBalance.Current.hulls[0].id;
        foreach (var d in ShipDesignLibrary.ForHull(hull)) { Load(d); return; }
        NewDesignFor(hull);
    }

    void StepHull(int dir)
    {
        var hulls = UnlockedHulls();
        if (hulls.Count == 0 || working == null) return;
        int i = hulls.FindIndex(h => h.id == working.hull);
        i = ((i < 0 ? 0 : i) + dir + hulls.Count) % hulls.Count;
        string id = hulls[i].id;
        foreach (var d in ShipDesignLibrary.ForHull(id)) { Load(d); return; }
        NewDesignFor(id);
    }

    void StepRole(int dir)
    {
        if (working == null) return;
        // Only researched roles (2026-12-09: the Carrier role waits for Hangar Bays).
        var roles = ShipDesignLibrary.UnlockedRolesFor(working.hull);
        if (roles.Count == 0) return;
        PushUndo();
        int i = roles.FindIndex(r => r.id == working.role);
        i = ((i < 0 ? 0 : i) + dir + roles.Count) % roles.Count;
        working.role = roles[i].id;
        RefreshAll();
    }

    void StepSize(int dir)
    {
        var h = working?.Hull; if (h == null) return;
        // Size no longer changes the canvas or the interior budget (freeform, 2026-12-09): it scales
        // hull HP, cost, mass and spinal damage only, so no tile moves.
        int to = Mathf.Clamp(working.size + dir, h.minSize, h.maxSize);
        if (to == working.size) return;
        PushUndo();
        working.size = to;
        RefreshAll();
    }

    // ---- library actions ----
    void Load(ShipDesign d)
    {
        source = d;
        working = d.Clone();
        working.isDefault = d.isDefault;
        nameField.text = working.name;
        ClearHistory();
        needFit = true;
        LatticeOnLoad();   // back to layer 0, slices through the ship
        if (AnyMirror) RecomputeAxis();
        RefreshAll();
    }

    void NewDesignFor(string hull)
    {
        var h = DesignBalance.Hull(hull);
        source = null;
        // 2026-12-14: the role first, so the random name can be flavoured by hull AND role.
        string role = ShipDesignLibrary.DefaultRole(hull);
        working = new ShipDesign { hull = hull, size = h != null ? h.size : 1, role = role, name = ShipDesign.RandomName(hull, role) };
        nameField.text = working.name;
        ClearHistory();
        needFit = true;
        LatticeOnLoad();
        if (AnyMirror) RecomputeAxis();
        RefreshAll();
    }

    /// The race whose civ style the bench design is drawn in: its "Design as" species, else the player's.
    int DesignCiv => working != null && working.species >= 0 && working.species < ShipThumbnails.CivCount ? working.species : ShipThumbnails.PlayerCiv;

    void StepDesignAs(int dir)
    {
        if (working == null || !GameMode.DevMode) return;
        int n = Mathf.Max(1, ShipThumbnails.CivCount);
        int next = ((DesignCiv + dir) % n + n) % n;
        PushUndo();
        working.species = next == ShipThumbnails.PlayerCiv ? -1 : next;   // your own race is stored as "owner's" (-1)
        SetStatus($"Designing as {ShipComponents.RaceAdjective(next)} — Save to keep it.", true);
        RefreshAll();
    }

    void SaveDesign()
    {
        if (working == null) return;
        working.name = nameField.text;
        // Saving over the design it came from keeps the library's object (and its place in the list).
        if (source != null)
        {
            var backup = source.Clone();
            string oldName = source.name;
            CopyInto(working, source);
            if (!ShipDesignLibrary.Save(source, out string why)) { CopyInto(backup, source); SetStatus("Can't save: " + why, false); return; }
            // Ships remember their design by name: a rename takes them (and queued orders) along.
            ShipDesignLibrary.Renamed(oldName, source.name);
        }
        else
        {
            var fresh = working.Clone();
            if (!ShipDesignLibrary.Save(fresh, out string why)) { SetStatus("Can't save: " + why, false); return; }
            source = fresh;
        }
        SetStatus($"Saved \"{working.name}\".", true);
        RefreshAll();
    }

    static void CopyInto(ShipDesign from, ShipDesign to)
    {
        to.name = from.name; to.hull = from.hull; to.role = from.role; to.size = from.size; to.species = from.species;
        to.parts.Clear();
        foreach (var p in from.parts) to.parts.Add(p.Copy());
        from.CopyV3Into(to);   // v3 mounts, attachments, skin
    }

    void CopyDesign()
    {
        if (working == null) return;
        source = null;
        working = working.Clone();
        working.name += " (copy)";
        nameField.text = working.name;
        SetStatus("Copy on the bench — Save to keep it.", true);
        RefreshAll();
    }

    void DeleteDesign()
    {
        if (source == null) { SetStatus("This design isn't saved yet.", false); return; }
        // Read the hull, then let go of the design BEFORE deleting: the library's change event would
        // otherwise see a missing bench design and jump to another hull.
        string hull = source.hull;
        var doomed = source;
        source = null;
        if (!ShipDesignLibrary.Delete(doomed, out string why)) { source = doomed; SetStatus("Can't delete: " + why, false); return; }
        SetStatus("Deleted.", true);
        foreach (var d in ShipDesignLibrary.ForHull(hull)) { Load(d); return; }
    }

    void ClearAll()
    {
        if (working == null || working.parts.Count == 0) return;
        PushUndo();
        working.parts.Clear();
        SetStatus("Cleared — Undo brings it back.", true);
        RefreshEdit();
    }

    // ---- undo / redo ----
    void ClearHistory() { undo.Clear(); redo.Clear(); undoSkin.Clear(); redoSkin.Clear(); }

    string SkinSnap() => working != null && working.skin != null ? working.skin.ToJson() : null;

    void PushUndo()
    {
        if (working == null) return;
        wheelGroup = -1;   // any other edit ends a burst of wheel-turning
        undo.Add(working.LayoutSnapshot());
        undoSkin.Add(SkinSnap());
        if (undo.Count > UndoDepth) { undo.RemoveAt(0); undoSkin.RemoveAt(0); }
        redo.Clear();
        redoSkin.Clear();
    }

    /// A stroke that changed nothing (every tile refused) leaves no undo step behind.
    void DropUndoIfUnchanged()
    {
        if (working != null && undo.Count > 0 && undo[undo.Count - 1] == working.LayoutSnapshot())
        {
            undo.RemoveAt(undo.Count - 1);
            undoSkin.RemoveAt(undoSkin.Count - 1);
        }
    }

    void Undo()
    {
        // 2026-12-15: say so, rather than a key that seems to do nothing.
        if (working != null && undo.Count == 0) { SetStatus("Nothing to undo.", false); return; }
        if (working == null || undo.Count == 0) return;
        redo.Add(working.LayoutSnapshot());
        redoSkin.Add(SkinSnap());
        Restore(undo[undo.Count - 1]);
        working.skin = ShipSkin.FromJson(undoSkin[undoSkin.Count - 1]);
        undo.RemoveAt(undo.Count - 1);
        undoSkin.RemoveAt(undoSkin.Count - 1);
        // 2026-12-14 review: ShiftDesign moves the mirror axis with the ship, so stepping back over a nudge or
        // Recenter must bring it back too, or mirrored painting lands a row off the restored ship.
        if (AnyMirror) RecomputeAxis();
        l3Dirty = true;   // 2026-12-15: the 3D build view redraws the restored layout at once
        RefreshAll();
        SetStatus($"Undone{(undo.Count > 0 ? $" ({undo.Count} more step{(undo.Count == 1 ? "" : "s")})" : "")}. Ctrl+Y redoes it.", true);
    }

    void Redo()
    {
        if (working != null && redo.Count == 0) { SetStatus("Nothing to redo.", false); return; }
        if (working == null || redo.Count == 0) return;
        undo.Add(working.LayoutSnapshot());
        undoSkin.Add(SkinSnap());
        Restore(redo[redo.Count - 1]);
        working.skin = ShipSkin.FromJson(redoSkin[redoSkin.Count - 1]);
        redo.RemoveAt(redo.Count - 1);
        redoSkin.RemoveAt(redoSkin.Count - 1);
        // 2026-12-14 review: ShiftDesign moves the mirror axis with the ship, so stepping back over a nudge or
        // Recenter must bring it back too, or mirrored painting lands a row off the restored ship.
        if (AnyMirror) RecomputeAxis();
        l3Dirty = true;
        RefreshAll();
        SetStatus("Redone.", true);
    }

    void Restore(string snap)
    {
        // Undo snapshots are always freeform ("|F"), so no load-time conversion runs: nothing moves.
        var d = ShipDesign.FromLayout(snap, working.name);
        if (d == null) return;
        working.hull = d.hull; working.role = d.role; working.size = d.size; working.parts = d.parts; working.species = d.species;
        working.mounts = d.mounts; working.attachments = d.attachments;   // v3 layout sections; the skin is not in the layout, so it stays
    }

    // ---- refresh ----
    void RefreshAll()
    {
        if (working == null) return;
        RefreshHeader();
        devRow.SetActive(GameMode.DevMode);
        if (designAsLabel != null) designAsLabel.text = $"<color=#9FB4C8>As</color> {ShipComponents.RaceAdjective(DesignCiv)}";
        RefreshLockHint();
        BuildList();
        BuildPalette();
        EnsureGrid(false);
        RefreshGrid();
        BuildStats();
        UpdateHover();
        RefreshTools();
    }

    /// After a grid edit: no need to rebuild the palette or the design list.
    void RefreshEdit()
    {
        if (working == null) return;
        RefreshHeader();
        RefreshGrid();
        BuildStats();
        UpdateHover();
    }

    void RefreshHeader()
    {
        var h = working.Hull;
        if (hullThumb != null && UnitManager.DesignModelType(working, out UnitType hullType))
            ShipThumbnails.Bind(hullThumb, hullType, DesignCiv,
                ShipThumbnails.Tip(hullType, DesignCiv, DesignCiv != ShipThumbnails.PlayerCiv) +
                (h != null ? $"\n<size=10><color=#9FB4C8>{h.name} hull</color></size>" : ""));
        hullLabel.text = h != null ? $"{h.name}  <size=10><color=#9FB4C8>size {h.size}{(h.flagship ? " · flagship" : "")}{(h.squadron ? " · squadron" : "")}" +
            $"{(ShipDesignLibrary.CanSupport(h) ? " · support" : "")}</color></size>" : working.hull;
        var r = working.Role;
        roleLabel.text = $"<color=#9FB4C8>Role</color> {(r != null ? r.name : "(none)")}";
        sizeLabel.text = h != null ? $"<color=#9FB4C8>Size</color> {working.size}  <size=10><color=#9FB4C8>({h.minSize}–{h.maxSize}) · interior {working.InteriorBudget}</color></size>" : working.size.ToString();
    }

    void BuildList() => BuildSections();   // 2026-12-14 P5: Military / Civilian / Stations (ShipDesignerWindow.Sections.cs)

    /// The hulls and roles still hidden, by the research that brings them: a short line under the design
    /// list ("More hulls unlock with research: Cargo Bays, Hangar Bays …") and the detail on hover.
    void RefreshLockHint()
    {
        if (lockHint == null) return;
        var techs = new List<string>();
        var what = new Dictionary<string, string>();
        void NoteLock(string tech, string thing)
        {
            if (string.IsNullOrEmpty(tech)) return;
            if (what.TryGetValue(tech, out string had)) { what[tech] = had + ", " + thing; return; }
            what[tech] = thing;
            techs.Add(tech);
        }
        foreach (var hb in DesignBalance.Current.hulls)
        {
            if (ShipDesignLibrary.HullUnlocked(hb)) continue;
            // What it still waits for: its unlockTech, else its any-of research ("Torpedoes or Ion Cannons").
            // The Bomber names its second requirement wherever it is listed (2026-12-09).
            string hullNeed = ShipDesignLibrary.HullNeed(hb) ?? hb.unlockTech;
            string hullAnyOf = ShipDesignLibrary.AnyOfKey(hb);
            NoteLock(hullNeed, hullAnyOf != null && hullNeed != hullAnyOf ? $"{hb.name} (also {ShipDesignLibrary.TechName(hullAnyOf)})" : hb.name);
        }
        foreach (var rb in DesignBalance.Current.roles)
            if (!ShipDesignLibrary.RoleUnlocked(rb)) NoteLock(rb.unlockTech, rb.name + " role");
        if (techs.Count == 0) { lockHint.text = ""; UIFactory.Tooltip(lockHint.gameObject, null); return; }
        // Nearest first: lower tier, then cheaper.
        techs.Sort((a, b) =>
        {
            var ta = TechDatabase.Get(a); var tb = TechDatabase.Get(b);
            int byTier = (ta != null ? ta.tier : 9).CompareTo(tb != null ? tb.tier : 9);
            return byTier != 0 ? byTier : (ta != null ? ta.cost : 0).CompareTo(tb != null ? tb.cost : 0);
        });
        const int Shown = 4;
        var line = new System.Text.StringBuilder("<color=#9FB4C8>More hulls unlock with research:</color> ");
        var tip = new System.Text.StringBuilder("<b>Hulls and roles still to research</b> (hidden in the designer until then)");
        for (int i = 0; i < techs.Count; i++)
        {
            string tn = ShipDesignLibrary.TechName(techs[i]);
            if (i < Shown) line.Append(i == 0 ? "" : ", ").Append(tn);
            tip.Append("\n<color=#C9A94D>").Append(tn).Append(":</color> ").Append(what[techs[i]]);
        }
        if (techs.Count > Shown) line.Append($" +{techs.Count - Shown} more");
        lockHint.text = line.ToString();
        UIFactory.Tooltip(lockHint.gameObject, tip.ToString());
    }

    // ---- palette ----
    void BuildPalette()
    {
        for (int i = paletteHolder.childCount - 1; i >= 0; i--) Destroy(paletteHolder.GetChild(i).gameObject);
        var hull = working.Hull;
        // 2026-12-14 designer pieces: EVERY component listed (locked ones with the research that unlocks them) and
        // the plate shape picker for armour (ShipDesignerWindow.Pieces.cs). The old per-ComponentKind grouping
        // (CatKinds) is no longer drawn.
        // 2026-12-14 designer browser: the category tabs moved into the browser's fixed header (chips with counts);
        // the rows are the browser's (search, favourites / recent, sort, purpose line, info card on hover).
        BuildShapePicker();          // the shape row: the hull-shapes pass's (Pieces.cs)
        BuildPartsBrowser(hull);     // ShipDesignerWindow.Browser.cs
    }

    /// `lockWhy` non-empty (2026-12-14): a greyed row that can't be picked, its reason in the tooltip.
    void PaletteRow(ComponentDef c, string lockWhy = "")
    {
        var cc = c;
        bool locked = !string.IsNullOrEmpty(lockWhy);
        bool sel = c.id == selectedComponent && !locked;
        var b = UIFactory.Button(paletteHolder, locked ? $"<color=#7A8794>{c.name}</color>" : c.name, () =>
        {
            if (locked) { SetStatus($"{cc.name}: {lockWhy}.", false); return; }
            selectedComponent = cc.id;
            if (!paintMode) SetMode(true);
            BuildPalette();
            UpdateHover();
        }, 26);
        // The row wears its system's colour; no hover tint (the tint would multiply it away).
        b.transition = Selectable.Transition.None;
        var col = ShipComponentArt.Colour(c);
        if (locked) col = Color.Lerp(col, new Color(0.45f, 0.45f, 0.45f), 0.8f);
        float k = sel ? 0.55f : 0.26f;
        var img = b.GetComponent<Image>();
        img.color = new Color(col.r * k, col.g * k, col.b * k, 0.95f);
        if (sel)
        {
            var o = img.gameObject.AddComponent<Outline>();
            o.effectColor = new Color(1f, 1f, 1f, 0.9f); o.effectDistance = new Vector2(2, -2);
        }
        var t = b.GetComponentInChildren<TMP_Text>();
        t.alignment = TextAlignmentOptions.Left; t.fontSize = UITheme.SmallSize;
        t.textWrappingMode = TextWrappingModes.NoWrap; t.overflowMode = TextOverflowModes.Ellipsis;
        t.rectTransform.offsetMin = new Vector2(30f, 0f);
        var icon = UIFactory.NewUI(b.transform, "Icon").AddComponent<RawImage>();
        icon.texture = ShipComponentArt.Primary(c);
        icon.raycastTarget = false;
        if (locked) icon.color = new Color(0.5f, 0.5f, 0.5f, 0.6f);
        var irt = icon.rectTransform;
        irt.anchorMin = irt.anchorMax = new Vector2(0f, 0.5f); irt.pivot = new Vector2(0f, 0.5f);
        irt.sizeDelta = new Vector2(22f, 22f); irt.anchoredPosition = new Vector2(3f, 0f);
        UIFactory.Tooltip(b.gameObject, locked ? $"<color=#FFB070>Locked: {lockWhy}.</color>\n" + ComponentTip(c) : ComponentTip(c));
    }

    static string ComponentTip(ComponentDef c)
    {
        var sb = new System.Text.StringBuilder();
        sb.Append($"{ResourceIcons.Tag(ResourceIcons.For(c))}<b>{c.name}</b> — {c.blurb}\n<color=#9FB4C8>Per tile:</color> {ResourceIcons.Price(c.metal, c.energy, CostKind.Ship)}");
        if (c.power > 0) sb.Append($" · draws {c.power:0.#} power"); else if (c.power < 0) sb.Append($" · makes {-c.power:0.#} power");
        if (c.supply > 0) sb.Append($" · {ResourceIcons.Tag(StatIcon.Supply)}supply {c.supply:0.##}/day");
        if (c.IsWeapon) sb.Append($"\n{c.family}: {ResourceIcons.Tag(StatIcon.Attack)}{c.damage:0.#} dmg × {c.fireRate:0.#}/day · {ResourceIcons.Tag(StatIcon.Accuracy)}accuracy {c.accuracy * 100f:0}% · tracking {c.tracking * 100f:0}% · {ResourceIcons.Tag(StatIcon.WeaponRange)}range {c.range:0}");
        if (c.pdValue > 0) sb.Append($"\n{ResourceIcons.Tag(StatIcon.PointDefense)}Point defense {c.pdValue:0} ({c.pd})");
        if (c.armor > 0) sb.Append($"\n{ResourceIcons.Tag(StatIcon.Armor)}Armour {c.armor:0}, {ResourceIcons.Tag(StatIcon.Hull)}hull {c.hp:0} · vs kinetic ×{c.vsKinetic:0.#} · energy ×{c.vsEnergy:0.#} · explosive ×{c.vsExplosive:0.#}");
        if (c.shield > 0) sb.Append($"\n{ResourceIcons.Tag(StatIcon.Shield)}Shields {c.shield:0} (+{c.shieldRegen:0.#}/day)");
        if (c.thrust > 0) sb.Append($"\n{ResourceIcons.Tag(StatIcon.Speed)}Thrust {c.thrust:0.#} · {ResourceIcons.Tag(StatIcon.Evasion)}evasion +{c.evasion * 100f:0}%");
        if (c.sensor > 0) sb.Append($"\n{ResourceIcons.Tag(StatIcon.Sensors)}Sensors +{c.sensor:0}");
        if (c.labor > 0) sb.Append($"\n{ResourceIcons.Tag(ResourceKind.Labor)}Labor +{c.labor:0.#}");
        if (c.mining > 0) sb.Append($"\n{ResourceIcons.Tag(ResourceKind.Metal)}Mining {c.mining:0.#}");
        if (c.cargo > 0) sb.Append($"\nCargo hold: on a Cargo Ship, {ShipBays.CargoBaysForFull:0} bays run a Transport's full supply route (up to x{ShipBays.CargoFactorCap:0.#})");
        if (c.survey > 0) sb.Append($"\n{ResourceIcons.Tag(StatIcon.Survey)}Survey speed +{c.survey * 100f:0}%");
        if (c.command > 0) sb.Append($"\n{ResourceIcons.Tag(StatIcon.Rank)}Fleet command +{c.command:0}");
        // Control (2026-12-09)
        if (c.control > 0f) sb.Append($"\n<color=#C9A94D>Control Room:</color> +{c.control * DesignBalance.Current.controlPerRoom:0} control capacity per tile. Every hull but a fighter or bomber squadron needs one.");
        else if (ShipDesign.ControlCost(c) > 0) sb.Append($"\nUses {ShipDesign.ControlCost(c)} control per system (Control Room capacity).");
        if (c.ionizes)
        {
            var ib = DesignBalance.Current;
            sb.Append($"\n{ResourceIcons.Tag(StatIcon.Ion)}<color=#9FCBFF>Ionizes</color> what it hits for {ib.ionDurationDays:0} days (each hit stacks, to {ib.ionMaxStacks}): energy weapons -{ib.ionFireRatePerStack * 100f:0}% fire rate per stack (to -{ib.ionFireRateCap * 100f:0}%), speed -{ib.ionSpeedPerStack * 100f:0}% (to -{ib.ionSpeedCap * 100f:0}%), FTL offline. Ships with few power-hungry systems suffer less.");
        }
        if (c.ftlDrive > 0f) sb.Append("\n").Append(FtlRules.DriveTip(c));   // 2026-12-10 FTL drives
        if (c.flagshipOnly) sb.Append("\nFlagship hulls only.");
        if (c.hangarOnly) sb.Append("\nCapital and carrier hulls only.");
        if (ShipDesign.HasArc(c))
            sb.Append(c.spinal ? $"\nFiring arc {ShipDesign.ArcOf(c):0}°, along the keel (always ahead)."
                               : $"\nFiring arc {ShipDesign.ArcOf(c):0}°, facing out toward the open space it touches; the mouse wheel turns it.");
        if (c.spinal) sb.Append("\nSpinal: one tile with nothing of the ship ahead of it in its row, one per design, grows with hull size.");
        else if (ShipDesign.NeedsExterior(c)) sb.Append($"\n<color=#FFB070>Faces space:</color> its {ShipDesign.MountName(c)} must touch open space directly — not an enclosed pocket, and armour over its face doesn't count.");
        else sb.Append("\nMay sit anywhere, even fully enclosed.");
        if (c.IsWeapon && !c.spinal) sb.Append("\nA bigger system is more guns, and each extra tile adds +10% damage and +3% accuracy (to +50% / +15%).");
        sb.Append(ShipDesign.IsArmour(c)
            ? $"\nUses NO interior space; mass {ShipDesign.TileMass(c):0.##} per tile (slows the ship)."
            : $"\nOne interior tile per tile; mass {ShipDesign.TileMass(c):0.##} per tile.");
        sb.Append(PieceTipExtra(c));   // 2026-12-14 designer pieces: category, unlock tech, how it turns
        return sb.ToString();
    }

    // ---- the grid ----
    static int Key(int x, int y) => x * 1000 + y;

    /// Build the canvas once: the board (a grid texture the size of ShipDesign.CanvasW × CanvasH tiles),
    /// one cell per tile on it, the cursor. The cells never change size; the board's scale is the zoom
    /// and its position the pan. `force` rebuilds (nothing needs it today; kept for the callers).
    void EnsureGrid(bool force)
    {
        if (working == null || gridHolder == null) return;
        int w = ShipDesign.CanvasW, ht = ShipDesign.CanvasH;
        if (!force && cells != null && board != null && w == cellsW && ht == cellsH) return;
        stroke = Stroke.None;   // the cells under a stroke are about to go
        panning = false;
        for (int i = gridHolder.childCount - 1; i >= 0; i--) Destroy(gridHolder.GetChild(i).gameObject);
        wedges.Clear();   // they were children of the board
        cellsW = w; cellsH = ht;
        cells = new CellView[w, ht];

        var boardImg = UIFactory.NewUI(gridHolder, "Board").AddComponent<RawImage>();
        boardImg.texture = BoardTexture();
        boardImg.uvRect = new Rect(0f, 0f, w, ht);   // one texture repeat per tile
        boardImg.raycastTarget = false;
        board = boardImg.rectTransform;
        board.anchorMin = board.anchorMax = new Vector2(0, 1); board.pivot = new Vector2(0, 1);
        board.sizeDelta = new Vector2(w * cellSize, ht * cellSize);
        board.localScale = new Vector3(zoom, zoom, 1f);

        // 2026-12-14: the fixed "< stern ... bow >" caption became the toggleable forward arrow (BuildForwardArrow).
        forwardArrow = BuildForwardArrow(gridHolder);

        for (int y = 0; y < ht; y++)
            for (int x = 0; x < w; x++)
            {
                int cx = x, cy = y;
                var bg = UIFactory.Panel(board, "Cell", Color.clear);
                var rt = bg.rectTransform;
                rt.anchorMin = rt.anchorMax = new Vector2(0, 1); rt.pivot = new Vector2(0, 1);
                rt.sizeDelta = new Vector2(cellSize, cellSize);
                rt.anchoredPosition = new Vector2(x * cellSize, -y * cellSize);
                var art = UIFactory.NewUI(rt, "Art").AddComponent<RawImage>();
                art.raycastTarget = false;
                art.enabled = false;
                UIFactory.Stretch(art.rectTransform);
                var view = new CellView { bg = bg, art = art };
                view.outline = art.gameObject.AddComponent<Outline>();
                view.outline.effectDistance = new Vector2(2, -2);
                view.outline.enabled = false;
                var click = bg.gameObject.AddComponent<DesignerCell>();
                click.onDown = button => CellDown(cx, cy, button);
                click.onEnter = () => CellEnter(cx, cy);
                click.onExit = () => CellExit(cx, cy);
                click.onUp = EndStroke;
                click.onScroll = delta => CellScroll(cx, cy, delta);
                cells[x, y] = view;
            }

        cursor = UIFactory.Panel(board, "Cursor", Color.clear);
        cursor.raycastTarget = false;
        var cur = cursor.rectTransform;
        cur.anchorMin = cur.anchorMax = new Vector2(0, 1); cur.pivot = new Vector2(0, 1);
        cur.sizeDelta = new Vector2(cellSize, cellSize);
        cursor.enabled = false;

        // The mirror's axis line and its second cursor (where the brush lands on the far side).
        axisLine = UIFactory.Panel(board, "MirrorAxis", new Color(1f, 0.78f, 0.30f, 0.75f));
        axisLine.raycastTarget = false;
        var art0 = axisLine.rectTransform;
        art0.anchorMin = art0.anchorMax = new Vector2(0, 1); art0.pivot = new Vector2(0, 0.5f);
        // 2026-12-14: the fore-aft (X) plane's line, red, and a cursor per mirror copy on this layer.
        axisLineX = UIFactory.Panel(board, "MirrorAxisX", new Color(MirrorColX.r, MirrorColX.g, MirrorColX.b, 0.75f));
        axisLineX.raycastTarget = false;
        var axr = axisLineX.rectTransform;
        axr.anchorMin = axr.anchorMax = new Vector2(0, 1); axr.pivot = new Vector2(0.5f, 1f);
        for (int mi = 0; mi < mirrorCursors.Length; mi++)
        {
            var mc = UIFactory.Panel(board, "MirrorCursor", Color.clear);
            mc.raycastTarget = false;
            var mcr = mc.rectTransform;
            mcr.anchorMin = mcr.anchorMax = new Vector2(0, 1); mcr.pivot = new Vector2(0, 1);
            mcr.sizeDelta = new Vector2(cellSize, cellSize);
            mc.enabled = false;
            mirrorCursors[mi] = mc;
        }
        PlaceAxis();

        forwardArrow.transform.SetAsLastSibling();
        RefreshTools();   // the arrow's visibility (Fwd toggle, ship hull)
        RefreshGrid();
        UpdateCursor();
    }

    /// A cell's four walls, made the first time it is painted (most of the canvas never is).
    void EnsureWalls(CellView v)
    {
        if (v.walls != null) return;
        v.walls = new Image[4];
        float wall = Mathf.Max(2f, Mathf.Round(cellSize * 0.09f));
        for (int s = 0; s < 4; s++)
        {
            var wimg = UIFactory.Panel(v.bg.rectTransform, "Wall", SysWall);
            wimg.raycastTarget = false;
            PlaceWall(wimg.rectTransform, s, wall);
            v.walls[s] = wimg;
        }
    }

    /// One tile of the board: a dark fill with a faint line on its top and left, repeated per tile.
    static Texture2D BoardTexture()
    {
        if (boardTex != null) return boardTex;
        const int N = 16;
        boardTex = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Point };
        var fill = new Color32(13, 19, 28, 255);
        var line = new Color32(30, 40, 54, 255);
        var px = new Color32[N * N];
        for (int py = 0; py < N; py++)
            for (int pxi = 0; pxi < N; pxi++)
                px[py * N + pxi] = pxi == 0 || py == N - 1 ? line : fill;
        boardTex.SetPixels32(px);
        boardTex.Apply(false, true);
        return boardTex;
    }

    // ---- pan and zoom ----
    /// The pointer in the viewport's space, measured from its top-left corner (x right, y up — so
    /// negative going down, like the board's anchoredPosition).
    bool ViewPoint(out Vector2 p)
    {
        p = Vector2.zero;
        if (gridHolder == null) return false;
        var canvas = gridHolder.GetComponentInParent<Canvas>();
        Camera cam = null;
        if (canvas != null && canvas.rootCanvas.renderMode != RenderMode.ScreenSpaceOverlay) cam = canvas.rootCanvas.worldCamera;
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(gridHolder, Input.mousePosition, cam, out Vector2 local)) return false;
        var r = gridHolder.rect;
        p = new Vector2(local.x - r.xMin, local.y - r.yMax);
        return true;
    }

    void BeginPan()
    {
        if (board == null || !ViewPoint(out panLast)) return;
        panning = true;
    }

    /// Zoom by wheel notches about the pointer (the tile under it stays under it).
    void ZoomAt(float delta)
    {
        if (board == null || Mathf.Abs(delta) < 0.01f) return;
        float to = Mathf.Clamp(zoom * Mathf.Pow(1.15f, delta), MinZoom, MaxZoom);
        if (Mathf.Abs(to - zoom) < 0.0001f) return;
        if (!ViewPoint(out Vector2 at)) at = new Vector2(gridHolder.rect.width * 0.5f, -gridHolder.rect.height * 0.5f);
        Vector2 boardPoint = (at - board.anchoredPosition) / zoom;
        zoom = to;
        board.localScale = new Vector3(zoom, zoom, 1f);
        board.anchoredPosition = at - boardPoint * zoom;
        ClampPan();
    }

    /// Keep the middle of the view over the board.
    void ClampPan()
    {
        if (board == null || gridHolder == null) return;
        var view = gridHolder.rect.size;
        float bw = cellsW * cellSize * zoom, bh = cellsH * cellSize * zoom;
        var a = board.anchoredPosition;
        a.x = Mathf.Clamp(a.x, view.x * 0.5f - bw, view.x * 0.5f);
        a.y = Mathf.Clamp(a.y, -view.y * 0.5f, bh - view.y * 0.5f);
        board.anchoredPosition = a;
    }

    /// Frame the ship (or the middle of the canvas, for an empty design) with a margin.
    void FitView()
    {
        L3ResetView();   // 2026-12-14: the 3D build view frames the ship too
        if (board == null || working == null || gridHolder == null) return;
        var view = gridHolder.rect.size;
        if (view.x < 10f || view.y < 10f) return;   // before layout: Update tries again
        needFit = false;
        int x0, y0, x1, y1;
        if (!working.Bounds(out x0, out y0, out x1, out y1))
        {
            x0 = ShipDesign.CanvasW / 2 - 6; x1 = ShipDesign.CanvasW / 2 + 5;
            y0 = ShipDesign.CanvasH / 2 - 4; y1 = ShipDesign.CanvasH / 2 + 3;
        }
        const int margin = 3;
        float bw = (x1 - x0 + 1 + margin * 2) * cellSize, bh = (y1 - y0 + 1 + margin * 2) * cellSize;
        zoom = Mathf.Clamp(Mathf.Min(view.x / bw, (view.y - 20f) / bh), MinZoom, MaxZoom);
        board.localScale = new Vector3(zoom, zoom, 1f);
        var mid = new Vector2((x0 + x1 + 1) * 0.5f * cellSize, -(y0 + y1 + 1) * 0.5f * cellSize);
        board.anchoredPosition = new Vector2(view.x * 0.5f, -view.y * 0.5f - 8f) - mid * zoom;
        ClampPan();
    }

    static void PlaceWall(RectTransform rt, int side, float t)
    {
        switch (side)
        {
            case 0: rt.anchorMin = new Vector2(1, 0); rt.anchorMax = new Vector2(1, 1); rt.pivot = new Vector2(1, 0.5f); rt.sizeDelta = new Vector2(t, 0); break;
            case 1: rt.anchorMin = new Vector2(0, 0); rt.anchorMax = new Vector2(0, 1); rt.pivot = new Vector2(0, 0.5f); rt.sizeDelta = new Vector2(t, 0); break;
            case 2: rt.anchorMin = new Vector2(0, 0); rt.anchorMax = new Vector2(1, 0); rt.pivot = new Vector2(0.5f, 0); rt.sizeDelta = new Vector2(0, t); break;
            default: rt.anchorMin = new Vector2(0, 1); rt.anchorMax = new Vector2(1, 1); rt.pivot = new Vector2(0.5f, 1); rt.sizeDelta = new Vector2(0, t); break;
        }
        rt.anchoredPosition = Vector2.zero;
    }

    /// Re-colour every cell from the design: art (primary or filler), walls where a system ends, a red
    /// tint on a weapon/drive/PD system with no tile touching open space, a red outline on a primary that
    /// doesn't, an amber tint on tiles cut off from the main hull, and a shade on empty pockets the hull
    /// encloses (empty, but not open space).
    void RefreshGrid()
    {
        if (cells == null || working == null) return;
        l3Dirty = true;   // the 3D build view redraws from the same state (ShipDesignerWindow.Lattice.cs)
        // 2026-12-14: the Plan board shows ONE layer of the lattice, the active one (layerZ).
        var map = new Dictionary<int, ShipDesignPart>();
        foreach (var p in working.parts) if (p.z == layerZ) map[Key(p.x, p.y)] = p;
        var facing = new Dictionary<int, bool>();
        foreach (var sys in working.Systems()) facing[sys[0].group] = working.SystemExposed(sys);
        var hoveredPart = IsCell(hover) ? working.At(hover.x, hover.y, hover.z) : null;
        int hoverGroup = hoveredPart != null ? hoveredPart.group : -1;
        shownHoverGroup = hoverGroup;
        bool split = working.Pieces(out HashSet<int> mainPiece) > 1;
        var pocket = new Color(0.30f, 0.12f, 0.10f, 0.55f);
        var detached = new Color(1f, 0.80f, 0.35f, 1f);
        var open = working.OutsideMap(layerZ);   // one shape check, not one per empty cell
        blockArt.Refresh(working, layerZ);       // connected tile art: re-keys only changed cells and their neighbours

        for (int y = 0; y < cellsH; y++)
            for (int x = 0; x < cellsW; x++)
            {
                var v = cells[x, y];
                map.TryGetValue(Key(x, y), out var part);
                var c = part != null ? ShipComponents.Get(part.id) : null;
                if (c == null)
                {
                    // Empty: the board shows through; an enclosed pocket (not open space) is shaded.
                    v.bg.color = part == null && !open[y * ShipDesign.CanvasW + x] ? pocket : Color.clear;
                    v.art.enabled = false;
                    v.outline.enabled = false;
                    if (v.walls != null) for (int s = 0; s < 4; s++) v.walls[s].enabled = false;
                    continue;
                }
                EnsureWalls(v);
                v.bg.color = Color.clear;   // the connected art's chamfered hull corners show the board
                v.art.enabled = true;
                var tile = blockArt.At(x, y);
                v.art.texture = tile != null ? tile : ShipComponentArt.Primary(c);
                bool ok = !facing.TryGetValue(part.group, out bool f) || f;
                bool cutOff = split && !mainPiece.Contains(ShipDesign.CellKey(x, y, layerZ));
                v.art.color = !ok ? new Color(1f, 0.55f, 0.55f, 1f) : cutOff ? detached : Color.white;
                bool badPrimary = part.primary && !working.PrimaryOk(c, x, y, layerZ);
                v.outline.enabled = badPrimary;
                v.outline.effectColor = UITheme.Bad;
                for (int s = 0; s < 4; s++)
                {
                    map.TryGetValue(Key(x + Sides[s].x, y + Sides[s].y), out var n);
                    // The art draws outlines and seams itself; walls only ring the hovered system.
                    bool on = part.group == hoverGroup && (n == null || n.group != part.group);
                    v.walls[s].enabled = on;
                    if (!on) continue;
                    v.walls[s].color = part.group == hoverGroup ? HoverWall : n == null ? HullWall : n.id == part.id ? TwinWall : SysWall;
                }
            }
        RefreshWedges(hoverGroup);
        if (cursor != null) cursor.transform.SetAsLastSibling();
        foreach (var mc in mirrorCursors) if (mc != null) mc.transform.SetAsLastSibling();
    }

    // ---- firing-arc wedges ----
    /// Draw the arc of the hovered weapon / point-defence system (and, with "Arcs" on, every one, fainter)
    /// as a wedge from its main tile, Star Ruler 2-style. Pooled RawImages over the cells; never raycast,
    /// so they don't steal the cells' pointer events.
    void RefreshWedges(int hoverGroup)
    {
        int used = 0;
        // Wedges reach a little past the ship's own length (the old whole-grid size made sense when the
        // grid WAS the ship; the canvas is far bigger than most ships).
        int span = 12;
        if (working != null && working.Bounds(out int bx0, out int by0, out int bx1, out int by1))
            span = Mathf.Max(6, Mathf.Max(bx1 - bx0 + 1, by1 - by0 + 1));
        if (cells != null && working != null && board != null)
            foreach (var sys in working.Systems())
            {
                var c = ShipComponents.Get(sys[0].id);
                if (!ShipDesign.HasArc(c)) continue;
                bool hovered = sys[0].group == hoverGroup;
                if (!hovered && !showAllArcs) continue;
                var prim = ShipDesign.PrimaryOf(sys);
                if (prim == null || prim.z != layerZ || prim.x < 0 || prim.y < 0 || prim.x >= cellsW || prim.y >= cellsH) continue;
                var img = WedgeAt(used++);
                img.texture = WedgeTexture(ShipDesign.ArcOf(c));
                var col = ShipComponentArt.Colour(c);
                img.color = new Color(col.r, col.g, col.b, hovered ? 0.55f : 0.22f);
                var rt = img.rectTransform;
                var cellRt = cells[prim.x, prim.y].bg.rectTransform;
                rt.anchoredPosition = cellRt.anchoredPosition + new Vector2(cellSize * 0.5f, -cellSize * 0.5f);
                float diameter = span * 1.4f * cellSize;
                rt.sizeDelta = new Vector2(diameter, diameter);
                // Facing is clockwise on screen (the grid's +y is down = starboard); UI z turns anticlockwise.
                rt.localRotation = Quaternion.Euler(0f, 0f, -working.FacingOf(sys));
                img.enabled = true;
                if (hovered) img.transform.SetAsLastSibling();   // the one being looked at reads on top
            }
        for (int i = used; i < wedges.Count; i++) if (wedges[i] != null) wedges[i].enabled = false;
    }

    RawImage WedgeAt(int i)
    {
        while (wedges.Count <= i)
        {
            var img = UIFactory.NewUI(board, "ArcWedge").AddComponent<RawImage>();
            img.raycastTarget = false;
            var rt = img.rectTransform;
            rt.anchorMin = rt.anchorMax = new Vector2(0, 1); rt.pivot = new Vector2(0.5f, 0.5f);
            wedges.Add(img);
        }
        return wedges[i];
    }

    /// A white wedge of `width` degrees pointing right (+x), fading outward, with a brighter rim and
    /// edges; tinted per system by the RawImage colour. One texture per arc width, made once.
    static Texture2D WedgeTexture(float width)
    {
        int key = Mathf.Clamp(Mathf.RoundToInt(width), 1, 360);
        if (wedgeTex.TryGetValue(key, out var tex) && tex != null) return tex;
        const int N = 128;
        tex = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
        var px = new Color32[N * N];
        float half = key * 0.5f, R = N * 0.5f;
        for (int py = 0; py < N; py++)
            for (int pxi = 0; pxi < N; pxi++)
            {
                float dx = pxi + 0.5f - R, dy = py + 0.5f - R;
                float r = Mathf.Sqrt(dx * dx + dy * dy);
                float a = 0f;
                if (r < R - 0.5f)
                {
                    float ang = Mathf.Abs(Mathf.Atan2(dy, dx) * Mathf.Rad2Deg);
                    if (key >= 360 || ang <= half)
                    {
                        a = Mathf.Lerp(0.55f, 0.15f, r / R);
                        if (r > R - 3f) a = 0.9f;
                        else if (key < 360 && r * Mathf.Sin((half - ang) * Mathf.Deg2Rad) < 1.5f) a = 0.9f;
                    }
                }
                px[py * N + pxi] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(Mathf.Clamp01(a) * 255f));
            }
        tex.SetPixels32(px);
        tex.Apply(false, true);
        wedgeTex[key] = tex;
        return tex;
    }

    // ---- pointer ----
    // 2026-12-14 (3D lattice designer): the edit core works on LATTICE cells (x, y, z). The Plan board's cells
    // are (x, y) on the active layer (layerZ); the 3D build view (ShipDesignerWindow.Lattice.cs) hands in the
    // cell under the pointer on its slice. `hover`, `strokeFrom` and `strokeLast` are lattice cells.
    static readonly Vector3Int NoCell = new Vector3Int(-1, -1, 0);
    static bool IsCell(Vector3Int c) => c.x >= 0 && c.y >= 0;

    void CellDown(int x, int y, PointerEventData.InputButton button)
    {
        if (button == PointerEventData.InputButton.Middle) { BeginPan(); return; }
        PressCell(new Vector3Int(x, y, layerZ), button);
    }

    /// A left / right press on a lattice cell, from either view.
    void PressCell(Vector3Int cell, PointerEventData.InputButton button)
    {
        if (working == null) return;
        int x = cell.x, y = cell.y, z = cell.z;
        hover = cell;
        strokeSide = mirror ? SideOf(y) : 0;
        strokeSideX = mirrorX ? SideOn(x, mirrorAxisX2) : 0;
        strokeSideZ = mirrorZ ? SideOn(z, mirrorAxisZ2) : 0;
        System.Array.Clear(mirrorGroups, 0, mirrorGroups.Length);
        if (button == PointerEventData.InputButton.Right)
        {
            PushUndo();
            stroke = Stroke.Erase;
            strokeLast = NoCell;
            StrokeTo(cell);
            RefreshEdit();
            return;
        }
        if (button != PointerEventData.InputButton.Left) return;
        var at = working.At(x, y, z);
        // Ctrl+click: the eyedropper — pick up the component under the pointer, in either tool.
        if (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl))
        {
            var pick = at != null ? ShipComponents.Get(at.id) : null;
            if (pick == null) { SetStatus("Ctrl+click a painted tile to pick up its component.", false); return; }
            selectedComponent = pick.id;
            if (!paintMode) SetMode(true);
            BuildPalette();
            UpdateHover();
            SetStatus($"Picked {pick.name}.", true);
            return;
        }
        if (!paintMode)
        {
            if (at != null && at.primary) { stroke = Stroke.MovePrimary; strokeFrom = cell; UpdateCursor(); }
            else SetStatus("Move: drag a system's main tile (turret, nozzle, core) — the one with the big picture.", false);
            return;
        }
        PushUndo();
        stroke = Stroke.Paint;
        // Pressing inside a system of the selected component grows THAT system (and, mirrored, the system
        // facing it across the axis); anywhere else starts a new one.
        if (at != null && at.id == selectedComponent)
        {
            strokeGroup = at.group; strokeLast = cell;
            foreach (var kv in MirrorCopies(cell))
            {
                var twin = working.At(kv.Value.x, kv.Value.y, kv.Value.z);
                if (twin != null && twin.id == selectedComponent) mirrorGroups[kv.Key] = twin.group;
            }
        }
        else { strokeGroup = 0; strokeLast = NoCell; StrokeTo(cell); }
        RefreshEdit();
    }

    void CellEnter(int x, int y) => PointerOver(new Vector3Int(x, y, layerZ));

    /// The pointer is over a lattice cell (from either view): continue a stroke, or note the hover.
    void PointerOver(Vector3Int cell)
    {
        hover = cell;
        if (panning) { hoverPending = true; return; }
        bool painting = (stroke == Stroke.Paint && Input.GetMouseButton(0)) || (stroke == Stroke.Erase && Input.GetMouseButton(1));
        if (painting) { StrokeTo(cell); RefreshEdit(); }
        else hoverPending = true;
    }

    /// The wheel over a weapon or point-defence system turns its facing 45° a notch (wheel up =
    /// anticlockwise), in either tool. Over anything else it zooms the canvas — and, through the grid's
    /// UIWheelOwner, never the galaxy camera behind the window.
    void CellScroll(int x, int y, float delta)
    {
        if (!TurnFacingAt(new Vector3Int(x, y, layerZ), delta)) ZoomAt(delta);
    }

    /// Turn the arc of the weapon / PD system at `cell` by one wheel notch. False if nothing there turns
    /// (the caller zooms instead).
    bool TurnFacingAt(Vector3Int cell, float delta)
    {
        if (working == null || Mathf.Abs(delta) < 0.01f) return true;
        var at = working.At(cell.x, cell.y, cell.z);
        var c = at != null ? ShipComponents.Get(at.id) : null;
        if (!ShipDesign.HasArc(c)) return false;
        if (stroke != Stroke.None) return true;
        if (c.spinal) { SetStatus("A spinal mount fires along the keel: it always faces ahead.", false); return true; }
        int group = at.group;
        bool burst = group == wheelGroup && Time.unscaledTime - wheelTime < 1.5f;
        if (!burst) PushUndo();
        wheelGroup = group;
        wheelTime = Time.unscaledTime;
        working.RotateFacing(cell.x, cell.y, cell.z, delta > 0f ? -1 : 1);
        hover = cell;
        int deg = working.FacingOf(working.SystemAt(cell.x, cell.y, cell.z));
        SetStatus($"{c.name} faces {ShipDesign.FacingName(deg)} ({deg}°), arc {ShipDesign.ArcOf(c):0}°.", true);
        RefreshEdit();
        return true;
    }

    void CellExit(int x, int y)
    {
        if (hover.x != x || hover.y != y || hover.z != layerZ) return;
        hover = NoCell;
        hoverPending = true;   // the next cell's enter (usually this same frame) settles it
    }

    /// The pointer can cross several cells in one frame: walk there a step at a time (x, then y, then z), so
    /// a fast stroke still paints one connected system rather than refusing the cells it skipped. With
    /// Mirror on, a stroke stays on the side of the axis it started on: crossing the line folds back (the
    /// mirror covers the far side), so the two halves never fight over a tile.
    void StrokeTo(Vector3Int to)
    {
        int x = to.x, y = to.y, z = to.z;
        if (mirror)
        {
            if (strokeSide == 0) strokeSide = SideOf(y);
            if (strokeSide != 0 && SideOf(y) == -strokeSide) y = mirrorAxis2 - y;
        }
        if (mirrorX)
        {
            if (strokeSideX == 0) strokeSideX = SideOn(x, mirrorAxisX2);
            if (strokeSideX != 0 && SideOn(x, mirrorAxisX2) == -strokeSideX) x = mirrorAxisX2 - x;
        }
        if (mirrorZ)
        {
            if (strokeSideZ == 0) strokeSideZ = SideOn(z, mirrorAxisZ2);
            if (strokeSideZ != 0 && SideOn(z, mirrorAxisZ2) == -strokeSideZ) z = mirrorAxisZ2 - z;
        }
        if (AnyMirror && !working.InGrid(x, y, z)) return;
        if (!IsCell(strokeLast)) { ApplyStroke(new Vector3Int(x, y, z)); return; }
        int sx = strokeLast.x, sy = strokeLast.y, sz = strokeLast.z;
        for (int guard = 0; guard < 400 && (sx != x || sy != y || sz != z); guard++)
        {
            if (sx != x) sx += x > sx ? 1 : -1; else if (sy != y) sy += y > sy ? 1 : -1; else sz += z > sz ? 1 : -1;
            ApplyStroke(new Vector3Int(sx, sy, sz));
        }
    }

    void ApplyStroke(Vector3Int cell)
    {
        strokeLast = cell;
        var copies = MirrorCopies(cell);
        if (stroke == Stroke.Erase)
        {
            working.Remove(cell.x, cell.y, cell.z);
            foreach (var kv in copies) working.Remove(kv.Value.x, kv.Value.y, kv.Value.z);
            return;
        }
        if (stroke != Stroke.Paint) return;
        if (working.Paint(selectedComponent, cell.x, cell.y, cell.z, strokeGroup, out int g, out string why))
        {
            strokeGroup = g;
            ApplyBrush(cell, 0);   // 2026-12-14 designer pieces: the brush's rot / shape / gun facing
            foreach (var kv in copies) MirrorPaint(kv.Value, kv.Key);
        }
        else if (!string.IsNullOrEmpty(why)) SetStatus("Can't place: " + why, false);
    }

    /// One mirror copy of a stroke (reflection `mask`): join the stroke's own system where it touches (so a
    /// system painted across a plane stays ONE system), else grow / start that copy's own system.
    void MirrorPaint(Vector3Int m, int mask)
    {
        int mg;
        if (mirrorGroups[mask] <= 0 && strokeGroup > 0 && working.Paint(selectedComponent, m.x, m.y, m.z, strokeGroup, out mg, out _)) { mirrorGroups[mask] = mg; ApplyBrush(m, mask); return; }
        if (working.Paint(selectedComponent, m.x, m.y, m.z, mirrorGroups[mask], out mg, out string mwhy)) { mirrorGroups[mask] = mg; ApplyBrush(m, mask); }   // mirrored orientation
        else if (!string.IsNullOrEmpty(mwhy)) SetStatus("Mirror side: " + mwhy, false);
    }

    void EndStroke()
    {
        if (stroke == Stroke.None) return;
        var was = stroke;
        stroke = Stroke.None;
        if (was == Stroke.MovePrimary)
        {
            if (working.InGrid(hover.x, hover.y, hover.z) && hover != strokeFrom)
            {
                PushUndo();
                if (working.MovePrimary(strokeFrom.x, strokeFrom.y, strokeFrom.z, hover.x, hover.y, hover.z, out string why)) SetStatus("Moved the main tile.", true);
                else { DropUndoIfUnchanged(); SetStatus("Can't move it there: " + why, false); }
            }
        }
        else DropUndoIfUnchanged();
        RefreshEdit();
    }

    /// The colour the cursor should be over `cell` (paint verdict, erase, move), shared by both views.
    Color CursorColour(Vector3Int cell)
    {
        if (stroke == Stroke.MovePrimary)
        {
            var to = working.At(cell.x, cell.y, cell.z);
            var from = working.At(strokeFrom.x, strokeFrom.y, strokeFrom.z);
            bool ok = to != null && from != null && to.group == from.group && working.PrimaryOk(ShipComponents.Get(to.id), cell.x, cell.y, cell.z);
            return ok ? new Color(0.3f, 1f, 0.5f, 0.35f) : new Color(1f, 0.3f, 0.3f, 0.35f);
        }
        if (stroke == Stroke.Erase) return new Color(1f, 0.45f, 0.35f, 0.30f);
        if (paintMode)
        {
            bool ok = PaintVerdict(cell, out _);
            var c = ShipComponents.Get(selectedComponent);
            if (ok && c != null) { var k = ShipComponentArt.Colour(c); return new Color(k.r, k.g, k.b, 0.40f); }
            return new Color(1f, 0.3f, 0.3f, 0.32f);
        }
        var p = working.At(cell.x, cell.y, cell.z);
        return p != null && p.primary ? new Color(1f, 1f, 1f, 0.25f) : new Color(1f, 1f, 1f, 0.07f);
    }

    void UpdateCursor()
    {
        if (cursor == null) return;
        // The Plan board's cursor only shows a cell on its own (active) layer.
        bool inGrid = working != null && cells != null && hover.x >= 0 && hover.y >= 0 && hover.x < cellsW && hover.y < cellsH && hover.z == layerZ;
        cursor.enabled = inGrid;
        foreach (var mc in mirrorCursors) if (mc != null) mc.enabled = false;
        if (!inGrid) return;
        var src = cells[hover.x, hover.y].bg.rectTransform;
        cursor.rectTransform.anchoredPosition = src.anchoredPosition;
        cursor.rectTransform.sizeDelta = src.sizeDelta;
        cursor.transform.SetAsLastSibling();
        Color col = CursorColour(hover);
        cursor.color = col;
        // Mirror: where the brush lands on the far side of each plane, a little fainter (copies on this layer).
        if (AnyMirror && (paintMode || stroke == Stroke.Erase) && stroke != Stroke.MovePrimary)
        {
            int used = 0;
            foreach (var kv in MirrorCopies(hover))
            {
                var r = kv.Value;
                if (r.z != layerZ || used >= mirrorCursors.Length || mirrorCursors[used] == null) continue;
                var mc = mirrorCursors[used++];
                mc.rectTransform.anchoredPosition = cells[r.x, r.y].bg.rectTransform.anchoredPosition;
                mc.color = new Color(col.r, col.g, col.b, col.a * 0.7f);
                mc.enabled = true;
                mc.transform.SetAsLastSibling();
            }
        }
    }

    /// Would a left-press here (no stroke yet) or the current stroke paint this cell? A press inside a
    /// system of the selected component grows it; anywhere else starts a new system, whose first tile is
    /// its primary and must meet the facing rule — so the hover tint now matches what the click does.
    bool PaintVerdict(Vector3Int cell, out string why)
    {
        why = null;
        if (working == null) return false;
        int x = cell.x, y = cell.y, z = cell.z;
        var c = ShipComponents.Get(selectedComponent);
        if (c == null) { why = "no component selected"; return false; }
        if (!working.CanPlace(selectedComponent, x, y, z, out why)) return false;
        if (stroke == Stroke.Paint) return true;
        var at = working.At(x, y, z);
        if (at != null && at.id == selectedComponent) return true;
        // 2026-12-15 class limits: a press here starts a NEW system, which must fit the hull class's caps
        // (ShipDesignLimits.cs); the hint strip shows this reason at the cursor.
        if (!working.NewSystemAllowed(selectedComponent, at, out why)) return false;
        if (!working.PrimaryOk(c, x, y, z))
        {
            why = c.spinal ? "a spinal mount needs nothing of the ship ahead of it in its row"
                           : $"a new {c.name} system starts with its {ShipDesign.MountName(c)}, which must touch open space";
            return false;
        }
        return true;
    }

    // ---- the right-hand panel ----
    static string L(string label) => $"<color=#9FB4C8>{label}</color><pos=48%>";
    /// A stats-panel label with its symbol in front (ResourceIcons): "[icon]Label" then the tab stop.
    static string L(string icon, string label) => $"{icon}<color=#9FB4C8>{label}</color><pos=48%>";

    void BuildStats()
    {
        var s = ShipDesignStats.Of(working);
        lastStats = s;
        var h = working.Hull;
        var r = working.Role;

        // Power first, with its bar (SR2's "Power used / max").
        bool powered = s.powerGen + 0.01f >= s.powerUse;
        string pc = powered ? "4DFF6E" : "FF6659";
        var head = new System.Text.StringBuilder();
        head.Append($"<b>{working.name}</b>\n<color=#9FB4C8>{(h != null ? h.name : working.hull)} · {(r != null ? r.name : "no role")} · size {working.size}</color>\n");
        if (r != null && !string.IsNullOrEmpty(r.blurb)) head.Append($"<i>{r.blurb}</i>\n");
        head.Append($"\n{L(ResourceIcons.Tag(ResourceKind.Energy), "Power")}<color=#{pc}>{s.powerUse:0.#} used / {s.powerGen:0.#} max</color>");
        if (s.powerFactor < 0.999f) head.Append($"\n<color=#FF6659>Power: {s.powerFactor * 100f:0}% — weapons, shields and drives throttled</color>");
        powerText.text = head.ToString();
        float ratio = s.powerGen > 0.01f ? Mathf.Clamp01(s.powerUse / s.powerGen) : (s.powerUse > 0f ? 1f : 0f);
        powerFill.anchorMax = new Vector2(ratio, 1f);
        powerFillImg.color = powered ? UITheme.Good : UITheme.Bad;

        // 2026-12-14 designer browser: the same lines as before, sorted into the stats column's collapsible
        // sections (ShipDesignerWindow.StatsPanel.cs): Overview (headline numbers), Defence, Offence, Mobility,
        // Logistics & roles. Problems and the performance warnings go to the warnings box at the top.
        var ov = new System.Text.StringBuilder();   // Overview
        var df = new System.Text.StringBuilder();   // Defence
        var of = new System.Text.StringBuilder();   // Offence
        var mb = new System.Text.StringBuilder();   // Mobility
        var lg = new System.Text.StringBuilder();   // Logistics & roles
        ov.Append($"{L(ResourceIcons.Tag(StatIcon.Hull), "Total Health")}<b>{s.hp:0}</b>\n");
        ov.Append($"{L(ResourceIcons.Tag(StatIcon.Shield), "Shields")}<b>{s.shield:0}</b> (+{s.shieldRegen:0.#}/day)\n");
        ov.Append($"{L(ResourceIcons.Tag(StatIcon.Attack), "Damage/Day")}<b>{s.damagePerDay:0}</b>\n");
        ov.Append($"{L(ResourceIcons.Tag(StatIcon.Speed), "Speed")}<b>{s.speed:0.#}</b>\n");
        ov.Append($"{L("Cost")}{ResourceIcons.Price(s.metal, s.energy, CostKind.Ship)}\n");
        ov.Append($"{L("Interior")}{working.InteriorUsed} / {working.InteriorBudget}  <size=10><color=#9FB4C8>(armour & frame use none)</color></size>\n");
        // Control (2026-12-09): Control Rooms give capacity, systems use it; squadrons need none.
        if (!s.needsControl)
            ov.Append($"{L("Control")}<color=#9FB4C8>flown by its pilots — no Control Room needed</color>\n");
        else if (s.controlRooms == 0)
            ov.Append($"{L("Control")}<color=#FF6659>{s.controlUsed:0} needed, no Control Room</color>\n");
        else
        {
            string cc = s.controlUsed <= s.controlCap ? "4DFF6E" : "FFB070";
            ov.Append($"{L("Control")}<color=#{cc}>{s.controlUsed:0} / {s.controlCap:0}</color>  <size=10><color=#9FB4C8>({s.controlRooms} room{(s.controlRooms == 1 ? "" : "s")} × {DesignBalance.Current.controlPerRoom}; 1 per system)</color></size>\n");
            if (s.controlPenalty > 0f)
                ov.Append($"<size=10><color=#FFB070>  over capacity: weapons -{s.controlPenalty * 100f:0}% accuracy and fire rate</color></size>\n");
        }
        s.ToUnit(out int uHp, out int uArmor, out int uAttack, out int uSpeed, out _);
        ov.Append($"<size=10><color=#9FB4C8>As a built ship: {ResourceIcons.Tag(StatIcon.Hull)}HP {uHp} · {ResourceIcons.Tag(StatIcon.Armor)}armour {uArmor} · {ResourceIcons.Tag(StatIcon.Attack)}attack {uAttack} · {ResourceIcons.Tag(StatIcon.Speed)}speed {uSpeed}</color></size>\n");

        df.Append($"{L(ResourceIcons.Tag(StatIcon.Armor), "Armour")}<b>{s.armor:0}</b>\n");
        df.Append($"<size=10><color=#9FB4C8>  vs kinetic ×{s.vsKinetic:0.##} · energy ×{s.vsEnergy:0.##} · explosive ×{s.vsExplosive:0.##}</color></size>\n");
        df.Append($"{L(ResourceIcons.Tag(StatIcon.Shield), "Shields")}<b>{s.shield:0}</b> (+{s.shieldRegen:0.#}/day)\n");
        df.Append($"{L(ResourceIcons.Tag(StatIcon.PointDefense), "Point Defense")}{s.pdTracking + s.pdFlak + s.pdPdc:0}  <size=10><color=#9FB4C8>(track {s.pdTracking:0} · flak {s.pdFlak:0} · PDC {s.pdPdc:0})</color></size>\n");
        df.Append($"{L(ResourceIcons.Tag(StatIcon.Evasion), "Evasion")}{s.evasion * 100f:0}%\n");
        if (s.pdSystems.Count > 0)
        {
            df.Append("<b>Point-defence systems</b>\n");
            foreach (var pd in s.pdSystems)
            {
                var pc0 = ShipComponents.Get(pd.id);
                string hex = pc0 != null ? ShipComponentArt.Hex(pc0) : "FFFFFF";
                df.Append($"{ResourceIcons.Tag(StatIcon.PointDefense)}<color=#{hex}>{pd.name}</color> × {pd.count}<pos=60%>{pd.value:0}");
                if (!pd.exposed) df.Append(" <color=#FF6659>(enclosed: no open space)</color>");
                df.Append($"\n<size=10><color=#9FB4C8>   arc {ArcText(pd.facing, pd.arc)}</color></size>\n");
            }
        }

        of.Append($"{L(ResourceIcons.Tag(StatIcon.Attack), "Damage/Day")}<b>{s.damagePerDay:0}</b>\n");
        of.Append("<b>Weapon systems</b>\n");
        if (s.weapons.Count == 0) of.Append("<color=#9FB4C8>none</color>\n");
        foreach (var w in s.weapons)
        {
            var wc = ShipComponents.Get(w.id);
            string hex = wc != null ? ShipComponentArt.Hex(wc) : "FFFFFF";
            of.Append($"{ResourceIcons.Tag(ResourceIcons.For(wc))}<color=#{hex}>{w.name}</color> × {w.count}<pos=60%>{w.perDay:0}/day");
            if (!w.exposed) of.Append(" <color=#FF6659>(enclosed: no open space)</color>");
            of.Append($"\n<size=10><color=#9FB4C8>   arc {ArcText(w.facing, w.arc)}</color></size>\n");
        }
        // Arc coverage: the ship-to-ship damage per day that can bear dead ahead, abeam and astern.
        if (s.damagePerDay > 0.5f)
        {
            float Bears(float bearing)
            {
                float sum = 0f;
                foreach (var w in s.weapons) if (ShipDesign.InArc(bearing, w.facing, w.arc)) sum += w.perDay;
                return sum;
            }
            of.Append($"<size=10><color=#9FB4C8>Bears per day: ahead {Bears(0f):0} · port {Bears(270f):0} · starboard {Bears(90f):0} · astern {Bears(180f):0}</color></size>\n");
        }

        mb.Append($"{L(ResourceIcons.Tag(StatIcon.Speed), "Speed")}{s.speed:0.#}\n");
        // 2026-12-14: hull mass reads the weighted size (Master Outline hull sizes), as ShipDesignStats.Of does.
        mb.Append($"{L("Mass")}{s.mass:0.#}  <size=10><color=#9FB4C8>(hull {working.WeightedSize * DesignBalance.Current.hullMassPerSize:0.#} + tiles; armour heaviest)</color></size>\n");
        mb.Append($"{L("Acceleration")}{s.acceleration:0.##}  <size=10><color=#9FB4C8>(thrust {s.thrust:0.#} / mass)</color></size>\n");
        mb.Append($"{L("FTL")}{FtlRules.DesignLine(working, s)}\n");   // 2026-12-10: jumps between stars under current research?

        lg.Append($"{L(ResourceIcons.Tag(StatIcon.Supply), "Supply Upkeep")}{s.supply:0.##}/day\n");
        // 2026-12-23: fleet command is size-based. A ship OCCUPIES command by its size; a flagship holds the
        // role and buffs the fleet; Command components ADD capacity (ShipDesignStats.command).
        string support;
        if (h == null) support = "—";
        else
        {
            var sp = new System.Text.StringBuilder();
            if (h.flagship) sp.Append("<color=#4DFF6E>flagship (+5% fleet buff)</color> · ");
            sp.Append($"occupies {FleetLogistics.SizeCost(h)} command");
            if (s.command > 0.01f) sp.Append($" · <color=#4DFF6E>+{s.command:0.#} fleet capacity</color>");
            support = sp.ToString();
        }
        lg.Append($"{L("Fleet Command")}{support}\n");
        lg.Append($"{L(ResourceIcons.Tag(StatIcon.Sensors), "Sensors")}{s.sensor:0}\n");
        if (s.roleBonuses.Count > 0) lg.Append("<b>Role bonuses</b>\n").Append(string.Join("\n", s.roleBonuses)).Append('\n');
        var extras = new System.Text.StringBuilder();
        if (s.labor > 0) extras.Append($"Labor +{s.labor:0.#} (construction)\n");
        if (s.survey > 0 || s.anomaly > 0) extras.Append($"Survey speed +{s.survey * 100f:0}% · anomaly discovery +{s.anomaly * 100f:0}%\n");
        if (s.mining > 0) extras.Append($"Mining {s.mining:0.#}\n");
        if (s.cargo > 0) extras.Append($"Cargo bays {s.cargo:0} (supply route x{Mathf.Clamp(s.cargo / ShipBays.CargoBaysForFull, 0f, ShipBays.CargoFactorCap):0.##})\n");
        if (s.hangar > 0) extras.Append($"Hangar output {s.hangar:0.##} squadrons\n");
        if (s.stealth > 0) extras.Append($"Cloaked: hostiles pick it out at {(1f - TechHooks.StealthCut * Mathf.Clamp01(s.stealth)) * 100f:0}% of their reach\n");
        // In-place upgrades and v2 block flags (tech tree v2 A3/B5), so research shows up here.
        if (s.platingMult > 1.001f) extras.Append($"Hardened Plating: armour plates +{(s.platingMult - 1f) * 100f:0}%\n");
        if (s.reactorMult > 1.001f) extras.Append($"Containment Fields: reactors +{(s.reactorMult - 1f) * 100f:0}%\n");
        if (s.fleetTracking > 0f) extras.Append($"Fleet aura +{s.fleetTracking * 100f:0}% attack (as a fleet's commander)\n");
        if (s.repairMult > 1.001f) extras.Append($"Repairs x{s.repairMult:0.#}\n");
        if (s.selfRepair > 0f) extras.Append($"Self-repair {s.selfRepair * 100f:0.#}% hull a day\n");
        if (s.squadronRegrow > 1.001f) extras.Append($"Strike craft re-grown x{s.squadronRegrow:0.#} faster\n");
        if (s.energyAccuracy > 0f) extras.Append($"Energy weapons +{s.energyAccuracy * 100f:0}% accuracy\n");
        if (s.vsShields > 1.001f) extras.Append($"Guns x{s.vsShields:0.##} against shields\n");
        if (extras.Length > 0) lg.Append("<b>Role extras</b>\n").Append(extras.ToString());
        // What the built ship can DO comes from the class it flies as (2026-12-09: civilian hulls).
        if (UnitManager.DesignModelType(working, out UnitType flies))
        {
            var fi = UnitDatabase.Get(flies);
            var can = new List<string>();
            if (fi.canExplore) can.Add("surveys worlds");
            if (fi.canResearch) can.Add("deep-surveys worlds and studies debris");
            if (fi.supplyBonus > 0f) can.Add($"parked at a colony, runs a supply route (+{fi.supplyBonus * Mathf.Clamp(s.cargo / ShipBays.CargoBaysForFull, 0f, ShipBays.CargoFactorCap):0.##} metal & energy/s)");
            if (fi.mineBonus > 0f) can.Add("mines the world it anchors over");
            if (s.labor > 0f) can.Add($"lends +{s.labor:0.#} Labor to the world it docks at");
            if (can.Count > 0) lg.Append($"<b>As a ship</b>\n<color=#9FB4C8>Flies as a {fi.name}:</color> {string.Join("; ", can)}\n");
        }
        string Trim(System.Text.StringBuilder b) => b.ToString().TrimEnd('\n');
        SetStatSection("overview", Trim(ov), "");
        SetStatSection("defence", Trim(df), $"armour {s.armor:0} · shields {s.shield:0} · PD {s.pdTracking + s.pdFlak + s.pdPdc:0}");
        SetStatSection("offence", Trim(of), $"{s.damagePerDay:0}/day · {s.weapons.Count} system{(s.weapons.Count == 1 ? "" : "s")}");
        SetStatSection("mobility", Trim(mb), $"speed {s.speed:0.#} · accel {s.acceleration:0.##}");
        SetStatSection("logistics", Trim(lg), $"upkeep {s.supply:0.##}/day · sensors {s.sensor:0}");
        FillCostSection(s);     // 2026-12-15 cost breakdown (ShipDesignerWindow.CostLimits.cs)
        FillLimitsSection();    // 2026-12-15 class limits
        BuildPerformance(s);
        TrimPerformanceHeading();   // 2026-12-14: the Performance section has its own header now

        var problems = working.Problems();
        // Another race's exclusive blocks (designed in Dev Mode): fine in Dev Mode, unbuildable outside it.
        string foreignBlocks = ShipComponents.ForeignBlocksProblem(working, null);
        if (foreignBlocks != null) problems.Add($"This design {foreignBlocks}: the shipyard won't build it");
        // A design from before the 2026-12-09 gates can sit on a role not researched yet (Carrier): it saves,
        // but the shipyard won't build it until then.
        string lockLine = ShipDesignLibrary.DesignUnlocked(working, out string lockedBy) ? null
                        : $"<color=#FFB070>Needs {ShipDesignLibrary.TechName(lockedBy)} research before the shipyard will build it.</color>";
        FillWarnings(problems, lockLine);   // 2026-12-14: the warnings box at the top of the column (StatsPanel.cs)
        // The top bar's cost, and the interior-space bar under the grid.
        costText.text = $"<color=#9FB4C8>Cost</color> <b>{ResourceIcons.Price(s.metal, s.energy, CostKind.Ship)}</b>   <color=#9FB4C8>Upkeep</color> {ResourceIcons.Tag(StatIcon.Supply)}{s.supply:0.##}/day";
        int used = working.InteriorUsed, limit = working.InteriorBudget;
        spaceFill.anchorMax = new Vector2(limit > 0 ? Mathf.Clamp01(used / (float)limit) : 1f, 1f);
        spaceFillImg.color = used <= limit ? new Color(0.20f, 0.55f, 0.30f, 1f) : new Color(0.65f, 0.20f, 0.18f, 1f);
        int pieces = working.Pieces();
        string spaceHead = used <= limit ? $"Interior Space: <b>{used} / {limit}</b>" : $"<color=#FF8A80>Interior Space: <b>{used} / {limit}</b> — {used - limit} over</color>";
        spaceText.text = $"{spaceHead}   <size=10>· {working.ArmourTiles} armour/frame tiles (no interior, add mass) · mass {s.mass:0.#}" +
                         $"{(pieces > 1 ? $" · <color=#FFB070>{pieces} separate pieces</color>" : "")}</size>";
    }

    static string ArcText(int facing, float arc)
        => arc >= 359.9f ? "all-round (360°)" : $"{arc:0}° facing {ShipDesign.FacingName(facing)}";

    void UpdateHover()
    {
        UpdateCursor();
        if (hoverText != null) hoverText.text = HoverReadout();
    }

    string HoverReadout()
    {
        if (working == null) return "";
        var sb = new System.Text.StringBuilder();
        if (!working.InGrid(hover.x, hover.y, hover.z))
        {
            // 2026-12-14 designer browser: the full ComponentTip moved to the part info card ("More details"); here
            // a short line on the brush, and the button under this text pins its card.
            var sel = ShipComponents.Get(selectedComponent);
            sb.Append("<b>YOUR BRUSH</b>\n");
            if (sel != null)
                sb.Append($"{ResourceIcons.Tag(ResourceIcons.For(sel))}<color=#{ShipComponentArt.Hex(sel)}><b>{sel.name}</b></color> — {PartPurpose(sel)}\n" +
                          "<size=10><color=#9FB4C8>Hover a part in the list, or rest on a placed piece, for its full card.</color></size>");
            sb.Append("\n\n<color=#9FB4C8>Hover a tile for its system and tile details.</color>");
            return sb.ToString();
        }
        // In Paint: what a click here would do, and why not when it can't.
        if (paintMode && stroke == Stroke.None)
        {
            var selc = ShipComponents.Get(selectedComponent);
            if (selc != null)
            {
                if (PaintVerdict(hover, out string pwhy)) sb.Append($"<color=#4DFF6E>Click paints {selc.name} here</color>\n\n");
                else sb.Append($"<color=#FF8A80>Can't paint {selc.name} here: {pwhy}</color>\n\n");
            }
        }
        var part = working.At(hover.x, hover.y, hover.z);
        string where = hover.z != 0 ? $"{hover.x + 1}, {hover.y + 1}, layer {hover.z:+0;-0}" : $"{hover.x + 1}, {hover.y + 1}";
        if (part == null)
        {
            string empty = working.Outside(hover.x, hover.y, hover.z) ? "open space" : "an enclosed pocket (not open space: nothing here faces out)";
            sb.Append($"<b>HOVERED TILE</b>\nEmpty at {where} · {empty}");
            return sb.ToString();
        }
        string place = working.Exterior(hover.x, hover.y, hover.z) ? "touches open space" : "enclosed";
        var c = ShipComponents.Get(part.id);
        if (c == null) return "";
        var sys = working.PartsOf(part.group);
        int n = Mathf.Max(1, sys.Count);
        var prim = ShipDesign.PrimaryOf(sys);
        if (prim == null) prim = part;

        sb.Append("<b>HOVERED SYSTEM</b>\n");
        sb.Append($"{ResourceIcons.Tag(ResourceIcons.For(c))}<color=#{ShipComponentArt.Hex(c)}><b>{c.name}</b></color> · {n} tile{(n == 1 ? "" : "s")} · {ShipDesign.MountName(c)} at {prim.x + 1}, {prim.y + 1}{(prim.z != 0 ? $" (layer {prim.z:+0;-0})" : "")}\n");
        sb.Append($"{L("Cost")}{ResourceIcons.Price(c.metal * n, c.energy * n, CostKind.Ship)}\n");
        if (c.power > 0f) sb.Append($"{L(ResourceIcons.Tag(ResourceKind.PowerDraw), "Power")}draws {c.power * n:0.#}\n");
        else if (c.power < 0f) sb.Append($"{L(ResourceIcons.Tag(ResourceKind.Energy), "Power")}makes {-c.power * n:0.#}\n");
        if (c.supply > 0f) sb.Append($"{L(ResourceIcons.Tag(StatIcon.Supply), "Supply Cost")}{c.supply * n:0.##}/day\n");
        if (c.IsWeapon)
        {
            WeaponClusterStats w = null;
            if (lastStats != null) foreach (var ws in lastStats.weapons) if (ws.group == part.group) { w = ws; break; }
            if (w != null)
            {
                sb.Append($"{L(ResourceIcons.Tag(StatIcon.Attack), "Damage/Day")}{w.perDay:0.#}{(w.exposed ? "" : " <color=#FF6659>(enclosed: won't fire)</color>")}\n");
                sb.Append($"{L(ResourceIcons.Tag(StatIcon.Attack), "Damage")}{w.damage:0.#} per shot × {w.count} guns\n");
                float reload = w.fireRate > 0.001f ? 1f / w.fireRate : 0f;
                sb.Append($"{L(ResourceIcons.Tag(StatIcon.Time), "Reload")}{reload:0.##} days ({w.fireRate:0.##}/day)\n");
                sb.Append($"{L(ResourceIcons.Tag(StatIcon.Accuracy), "Accuracy")}{w.accuracy * 100f:0}% · tracking {w.tracking * 100f:0}%\n");
                sb.Append($"{L(ResourceIcons.Tag(StatIcon.WeaponRange), "Range")}{w.range:0}\n");
                if (w.count > 1)
                    sb.Append($"<size=10><color=#9FB4C8>System size: +{Mathf.Min(50f, 10f * (w.count - 1)):0}% damage, +{Mathf.Min(15f, 3f * (w.count - 1)):0}% accuracy</color></size>\n");
                if (w.family == WeaponFamily.PlanetBuster || w.family == WeaponFamily.Bombard)
                    sb.Append("<size=10><color=#9FB4C8>Fires on enemy worlds, not ships.</color></size>\n");
            }
        }
        bool faces = working.SystemExposed(sys);
        if (ShipDesign.HasArc(c))
        {
            int fdeg = working.FacingOf(sys);
            bool auto = c.spinal || prim.facing <= 0;
            sb.Append($"{L("Facing")}{ShipDesign.FacingName(fdeg)} ({fdeg}°){(auto ? " <color=#9FB4C8>auto</color>" : "")}\n");
            sb.Append($"{L("Arc")}{ShipDesign.ArcOf(c):0}°{(c.spinal ? " along the keel" : " <color=#9FB4C8>· wheel turns it</color>")}\n");
        }
        if (c.thrust > 0f) sb.Append($"{L(ResourceIcons.Tag(StatIcon.Speed), "Thrust")}{c.thrust * n:0.#} · evasion +{c.evasion * n * 100f:0}%{(faces ? "" : " <color=#FF6659>(enclosed: no push)</color>")}\n");
        if (c.armor > 0f) sb.Append($"{L(ResourceIcons.Tag(StatIcon.Armor), "Armour")}{c.armor * n:0}\n");
        if (c.hp > 0f) sb.Append($"{L(ResourceIcons.Tag(StatIcon.Hull), "Health")}+{c.hp * n:0}\n");
        if (c.shield > 0f) sb.Append($"{L(ResourceIcons.Tag(StatIcon.Shield), "Shields")}{c.shield * n:0} (+{c.shieldRegen * n:0.#}/day)\n");
        else if (c.shieldRegen > 0f) sb.Append($"{L(ResourceIcons.Tag(StatIcon.Hull), "Self-repair")}+{c.shieldRegen * n:0.#}\n");
        if (c.sensor > 0f) sb.Append($"{L(ResourceIcons.Tag(StatIcon.Sensors), "Sensors")}+{c.sensor * n:0}\n");
        if (c.pdValue > 0f) sb.Append($"{L(ResourceIcons.Tag(StatIcon.PointDefense), "Point Defense")}{c.pdValue * n:0} ({c.pd}){(faces ? "" : " <color=#FF6659>(enclosed: screens nothing)</color>")}\n");
        if (c.labor > 0f) sb.Append($"{L(ResourceIcons.Tag(ResourceKind.Labor), "Labor")}+{c.labor * n:0.#}\n");
        if (c.cargo > 0f) sb.Append($"{L("Cargo")}{c.cargo * n:0} bay{(c.cargo * n == 1f ? "" : "s")}\n");
        if (c.mining > 0f) sb.Append($"{L(ResourceIcons.Tag(ResourceKind.Metal), "Mining")}{c.mining * n:0.#}\n");
        if (c.survey > 0f) sb.Append($"{L(ResourceIcons.Tag(StatIcon.Survey), "Survey")}+{c.survey * n * 100f:0}%\n");
        if (c.command > 0f) sb.Append($"{L(ResourceIcons.Tag(StatIcon.Rank), "Command")}+{c.command * n:0}\n");
        if (c.spinal) sb.Append(working.OnBow(prim.x, prim.y, prim.z) ? "<color=#4DFF6E>Clear ahead</color>\n" : "<color=#FF6659>Something of the ship is ahead of it in its row</color>\n");
        else if (ShipDesign.NeedsExterior(c))
            sb.Append(!faces ? "<color=#FF6659>Needs a tile touching open space (armour over it doesn't count)</color>\n"
                    : working.PrimaryOk(c, prim.x, prim.y, prim.z) ? "<color=#4DFF6E>Faces space</color>\n"
                    : $"<color=#FFB070>Move its {ShipDesign.MountName(c)} to a tile touching open space</color>\n");
        sb.Append("<size=10><color=#9FB4C8>Before role and research bonuses (the totals above include them).</color></size>\n");
        sb.Append(SynergyHoverText(part));   // 2026-12-14 synergy: the synergies this piece takes part in

        sb.Append($"\n<b>HOVERED TILE</b>\n{c.name} {(part.primary ? ShipDesign.MountName(c) : "sub-grid")} at {where}\n");
        sb.Append($"{L("Cost")}{ResourceIcons.Price(c.metal, c.energy, CostKind.Ship)}\n");
        sb.Append($"{L("Interior")}{(ShipDesign.IsArmour(c) ? "none" : "1 tile")} · mass {ShipDesign.TileMass(c):0.##}\n");
        if (c.hp > 0f) sb.Append($"{L("Health")}+{c.hp:0}\n");
        if (c.armor > 0f) sb.Append($"{L("Resistance")}armour {c.armor:0} · ×{c.vsKinetic:0.#} kin / ×{c.vsEnergy:0.#} en / ×{c.vsExplosive:0.#} exp\n");
        sb.Append($"{L("Position")}{place}\n");
        return sb.ToString();
    }
}

/// A designer grid cell: press (either button), release, and the pointer entering and leaving — the
/// last two keep arriving while a button is held, which is what lets a press-and-drag paint — and the
/// wheel (turns a weapon's firing arc).
public class DesignerCell : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IPointerEnterHandler, IPointerExitHandler, IScrollHandler
{
    public System.Action<PointerEventData.InputButton> onDown;
    public System.Action onUp, onEnter, onExit;
    public System.Action<float> onScroll;
    public void OnPointerDown(PointerEventData e) => onDown?.Invoke(e.button);
    public void OnPointerUp(PointerEventData e) => onUp?.Invoke();
    public void OnPointerEnter(PointerEventData e) => onEnter?.Invoke();
    public void OnPointerExit(PointerEventData e) => onExit?.Invoke();
    public void OnScroll(PointerEventData e) => onScroll?.Invoke(e.scrollDelta.y);
}
