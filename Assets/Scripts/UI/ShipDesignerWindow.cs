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
//   Middle: the hull grid. Components are painted as SYSTEMS (see ShipDesign): a drag that starts on an
//           empty tile lays out a NEW system — its first tile is the primary (turret, nozzle, core) —
//           and a drag that starts inside a system of the selected component grows that one. Two systems
//           of one component can touch and stay separate; a wall is drawn between them. Right-drag
//           erases. In Move mode, drag a system's primary onto another of its own tiles. Under the grid:
//           a hint line and the interior-space bar (component slots used / limit).
//           FIRING ARCS (2026-12-09): the hovered weapon / point-defence system's arc is drawn as a
//           translucent wedge from its main tile (the "Arcs" toggle draws every one), and the MOUSE WHEEL
//           over such a system turns its facing 45° a notch, in either tool. The grid carries a
//           UIWheelOwner so the wheel there never also zooms the galaxy camera behind the window.
//   Right:  the design's totals (only stats with a mechanic behind them: ShipDesignStats), then the
//           HOVERED SYSTEM (its size-scaled numbers) and HOVERED TILE.
//
// The grid's cells are built once per grid size and RE-COLOURED on edits, not rebuilt: a paint stroke
// edits a tile per pointer move, and destroying the pressed cell mid-drag would lose the drag.
// ============================================================================================
public class ShipDesignerWindow : MonoBehaviour
{
    public static ShipDesignerWindow Instance;

    GameObject root;
    TMP_InputField nameField;
    TMP_Text hullLabel, roleLabel, sizeLabel, costText, statusText, powerText, statsText, hoverText, problemsText, hintText, spaceText;
    RectTransform listHolder, paletteHolder, gridHolder, powerFill, spaceFill;
    Image powerFillImg, spaceFillImg;
    UnityEngine.UI.Button paintButton, moveButton, arcsButton;
    bool showAllArcs;
    // The wheel's undo step covers a whole burst of turning one system, not one step per notch.
    int wheelGroup = -1;
    float wheelTime;
    readonly List<RawImage> wedges = new List<RawImage>();
    static readonly Dictionary<int, Texture2D> wedgeTex = new Dictionary<int, Texture2D>();
    ShipDesign working;          // the design on the bench (a copy until saved)
    ShipDesign source;           // the library design it came from, or null for a new one
    string selectedComponent = "arm_composite";
    GameObject devRow;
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
    class CellView { public Image bg; public RawImage art; public Outline outline; public readonly Image[] walls = new Image[4]; }
    CellView[,] cells;
    int cellsW, cellsH;
    float cellSize;
    Image cursor;
    // Wall sides, in the same order as CellView.walls: right, left, below (+y is down the grid), above.
    static readonly Vector2Int[] Sides = { new Vector2Int(1, 0), new Vector2Int(-1, 0), new Vector2Int(0, 1), new Vector2Int(0, -1) };
    static readonly Color SysWall = new Color(0.55f, 0.58f, 0.63f, 1f);
    static readonly Color TwinWall = new Color(0.86f, 0.88f, 0.92f, 1f);   // between two systems of ONE component: brightest, so they read as two
    static readonly Color HullWall = new Color(0.30f, 0.34f, 0.40f, 1f);
    static readonly Color HoverWall = new Color(1f, 1f, 1f, 1f);
    static readonly Color GridLine = new Color(0f, 0f, 0f, 0.45f);

    // ---- the pointer ----
    enum Stroke { None, Paint, Erase, MovePrimary }
    Stroke stroke;
    int strokeGroup;
    Vector2Int strokeFrom, strokeLast = new Vector2Int(-1, -1);
    Vector2Int hover = new Vector2Int(-1, -1);

    // ---- undo: whole-layout snapshots, which are small ----
    readonly List<string> undo = new List<string>();
    readonly List<string> redo = new List<string>();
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
        // A new game or a load replaces the whole library: drop a bench design from the old one.
        if (working == null || (source != null && !ShipDesignLibrary.Contains(source))) LoadFirstUnlocked();
        root.SetActive(true);
        root.GetComponent<RectTransform>().SetAsLastSibling();
        RefreshAll();
    }

    void Build(Transform parent)
    {
        var content = UIFactory.Window(parent, "Ship Designer", new Vector2(1320, 780), out root, out _);
        root.GetComponent<RectTransform>().anchoredPosition = Vector2.zero;

        // ---- top bar: the design ----
        var row1 = HRow(content, 0f, 30f);
        nameField = UIFactory.InputField(row1, "Design name", "", 28);
        Width(nameField.gameObject, 210f);
        nameField.onEndEdit.AddListener(v => { if (working != null) { working.name = v; BuildStats(); } });
        Btn(row1, "Random", () => { if (working == null) return; working.name = ShipDesign.RandomName(); nameField.text = working.name; BuildStats(); }, 70f);
        hullLabel = Stepper(row1, () => StepHull(-1), () => StepHull(1), 260f);
        roleLabel = Stepper(row1, () => StepRole(-1), () => StepRole(1), 200f);
        sizeLabel = Stepper(row1, () => StepSize(-1), () => StepSize(1), 240f);
        costText = UIFactory.Text(row1, "", UITheme.SmallSize, UITheme.Text, TextAlignmentOptions.Right);
        Flex(costText.gameObject);

        // ---- top bar: tools ----
        var row2 = HRow(content, 34f, 28f);
        paintButton = Btn(row2, "Paint", () => SetMode(true), 64f);
        moveButton = Btn(row2, "Move", () => SetMode(false), 64f);
        UIFactory.Tooltip(paintButton.gameObject, "Paint systems onto the grid (right-drag erases).");
        UIFactory.Tooltip(moveButton.gameObject, "Drag a system's main tile (turret, nozzle, core) onto another of its own tiles.");
        Btn(row2, "Undo", Undo, 56f);
        Btn(row2, "Redo", Redo, 56f);
        Btn(row2, "Clear", ClearAll, 56f);
        arcsButton = Btn(row2, "Arcs", () => { showAllArcs = !showAllArcs; RefreshTools(); RefreshGrid(); }, 52f);
        UIFactory.Tooltip(arcsButton.gameObject, "Show every weapon and point-defence firing arc (hover one to see just its own). Mouse wheel over a system turns it.");
        Spacer(row2, 14f);
        Btn(row2, "New", NewDesign, 56f);
        Btn(row2, "Save", SaveDesign, 56f);
        Btn(row2, "Copy", CopyDesign, 56f);
        Btn(row2, "Delete", DeleteDesign, 64f);
        devRow = UIFactory.NewUI(row2, "Dev");
        var dh = devRow.AddComponent<HorizontalLayoutGroup>();
        dh.spacing = 4; dh.childControlWidth = true; dh.childControlHeight = true; dh.childForceExpandWidth = false; dh.childForceExpandHeight = true;
        Width(devRow, 250f);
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
        var palBox = Region(content, 0f, 0.21f, 0.34f, 1f, TopBar, 0f);
        UIFactory.ScrollView(palBox, out paletteHolder);
        var pv = paletteHolder.GetComponent<VerticalLayoutGroup>();
        pv.spacing = 2; pv.padding = new RectOffset(4, 4, 4, 4);

        var listBox = Region(content, 0f, 0.21f, 0f, 0.34f, 4f, 0f);
        UIFactory.VerticalLayout(listBox, 2, new RectOffset(2, 2, 2, 2));
        UIFactory.Label(listBox, "DESIGNS FOR THIS HULL", UITheme.SmallSize, UITheme.Accent, 16);
        var listHold = UIFactory.NewUI(listBox, "ListBox");
        UIFactory.AddLayout(listHold, 100).flexibleHeight = 1;
        UIFactory.ScrollView(listHold.transform, out listHolder);

        // ---- middle: grid, hint line, interior space ----
        gridHolder = Region(content, 0.215f, 0.70f, 0f, 1f, TopBar, 54f);
        gridHolder.gameObject.AddComponent<Image>().color = new Color(0.03f, 0.05f, 0.08f, 0.9f);
        gridHolder.gameObject.AddComponent<UIWheelOwner>();   // the wheel turns facings here; the camera must not zoom too

        hintText = UIFactory.Text(content, "", UITheme.SmallSize, UITheme.SubText, TextAlignmentOptions.Left);
        var hrt = hintText.rectTransform;
        hrt.anchorMin = new Vector2(0.215f, 0f); hrt.anchorMax = new Vector2(0.70f, 0f); hrt.pivot = new Vector2(0.5f, 0f);
        hrt.offsetMin = new Vector2(0f, 28f); hrt.offsetMax = new Vector2(0f, 52f);
        hintText.enableAutoSizing = true; hintText.fontSizeMin = 9; hintText.fontSizeMax = UITheme.SmallSize;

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
        powerText = UIFactory.WrapText(statsCol, "", UITheme.SmallSize, UITheme.Text);
        var powerBg = UIFactory.Panel(statsCol, "PowerBar", UITheme.TrackBg);
        UIFactory.AddLayout(powerBg.gameObject, 8, 8);
        powerFillImg = UIFactory.Panel(powerBg.transform, "Fill", UITheme.Good);
        powerFill = powerFillImg.rectTransform;
        powerFill.anchorMin = Vector2.zero; powerFill.anchorMax = new Vector2(0f, 1f); powerFill.offsetMin = powerFill.offsetMax = Vector2.zero;
        statsText = UIFactory.WrapText(statsCol, "", UITheme.SmallSize, UITheme.Text);
        hoverText = UIFactory.WrapText(statsCol, "", UITheme.SmallSize, UITheme.Text);
        problemsText = UIFactory.WrapText(statsCol, "", UITheme.SmallSize, UITheme.Warn);

        GameMode.OnChanged += OnDevChanged;
        TechManager.OnChanged += OnTechChanged;
        DesignBalance.OnChanged += OnDevChanged;       // sandbox sliders change limits and bonuses live
        ShipDesignLibrary.OnChanged += OnLibraryChanged;
        root.SetActive(false);
    }

    void OnDestroy()
    {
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
        if (root == null || !root.activeSelf || working == null || gridHolder == null) return;
        // The window can be resized by its grip: re-fit the grid when the area really changes.
        var sz = gridHolder.rect.size;
        if ((sz - lastGridSize).sqrMagnitude > 1f) { lastGridSize = sz; EnsureGrid(true); }
        // A release outside every cell (or outside the window) still ends the stroke.
        if (stroke != Stroke.None && !Input.GetMouseButton(0) && !Input.GetMouseButton(1)) EndStroke();
        // Ctrl+Z / Ctrl+Shift+Z. Not Ctrl+Y: Y is the fleets' at-will key (ControlGroups.AtWillKey).
        if (!UIFactory.IsTypingInField() && (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)) && Input.GetKeyDown(KeyCode.Z))
        {
            if (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)) Redo(); else Undo();
        }
    }

    void OnDevChanged() { if (root != null && root.activeSelf) RefreshAll(); }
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

    void RefreshTools()
    {
        if (paintButton != null) paintButton.GetComponent<Image>().color = paintMode ? UITheme.ButtonActive : UITheme.ButtonBg;
        if (moveButton != null) moveButton.GetComponent<Image>().color = !paintMode ? UITheme.ButtonActive : UITheme.ButtonBg;
        if (arcsButton != null) arcsButton.GetComponent<Image>().color = showAllArcs ? UITheme.ButtonActive : UITheme.ButtonBg;
        if (hintText != null)
            hintText.text = paintMode
                ? "PAINT: drag from an empty tile to lay out a NEW system (its first tile is the main one); drag from inside a system to grow it. " +
                  "Right-drag erases. Weapons, point defence and drives start on the outer edge; the bow is on the right. Wheel over a weapon turns its arc."
                : "MOVE: drag a system's main tile (turret, nozzle, core) onto another tile of the same system. " +
                  "A weapon's, point defence's or drive's main tile stays on the outer edge. Wheel over a weapon turns its arc. Right-drag erases.";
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
        var roles = new List<RoleBalance>(DesignBalance.RolesFor(working.hull));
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
        PushUndo();
        int oldW = working.Width, oldH = working.Height;
        working.size = Mathf.Clamp(working.size + dir, h.minSize, h.maxSize);
        // Parts on the far edges ride with them, so a bow battery stays on the bow when the grid grows.
        int dw = working.Width - oldW, dh = working.Height - oldH;
        var taken = new HashSet<int>();
        var moved = new List<ShipDesignPart>();
        var rest = new List<ShipDesignPart>();
        // Edge parts first, so on a shrink the moved bow/edge part wins the cell it lands on.
        foreach (var p in working.parts)
        {
            bool edge = p.x == oldW - 1 || p.y == oldH - 1;
            if (p.x == oldW - 1) p.x += dw;
            if (p.y == oldH - 1) p.y += dh;
            if (edge) { if (taken.Add(p.x * 1000 + p.y)) moved.Add(p); }
            else rest.Add(p);
        }
        foreach (var p in rest) if (taken.Add(p.x * 1000 + p.y)) moved.Add(p);
        working.parts = moved;
        working.Trim();   // and re-knit: a system whose edge row moved away from its middle is now two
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
        RefreshAll();
    }

    void NewDesignFor(string hull)
    {
        var h = DesignBalance.Hull(hull);
        source = null;
        working = new ShipDesign { hull = hull, size = h != null ? h.size : 1, name = ShipDesign.RandomName() };
        foreach (var r in DesignBalance.RolesFor(hull)) { working.role = r.id; break; }
        nameField.text = working.name;
        ClearHistory();
        RefreshAll();
    }

    void NewDesign() { if (working != null) NewDesignFor(working.hull); }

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
        to.name = from.name; to.hull = from.hull; to.role = from.role; to.size = from.size;
        to.parts.Clear();
        foreach (var p in from.parts) to.parts.Add(p.Copy());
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
    void ClearHistory() { undo.Clear(); redo.Clear(); }

    void PushUndo()
    {
        if (working == null) return;
        wheelGroup = -1;   // any other edit ends a burst of wheel-turning
        undo.Add(working.LayoutSnapshot());
        if (undo.Count > UndoDepth) undo.RemoveAt(0);
        redo.Clear();
    }

    /// A stroke that changed nothing (every tile refused) leaves no undo step behind.
    void DropUndoIfUnchanged()
    {
        if (working != null && undo.Count > 0 && undo[undo.Count - 1] == working.LayoutSnapshot()) undo.RemoveAt(undo.Count - 1);
    }

    void Undo()
    {
        if (working == null || undo.Count == 0) return;
        redo.Add(working.LayoutSnapshot());
        Restore(undo[undo.Count - 1]);
        undo.RemoveAt(undo.Count - 1);
        RefreshAll();
    }

    void Redo()
    {
        if (working == null || redo.Count == 0) return;
        undo.Add(working.LayoutSnapshot());
        Restore(redo[redo.Count - 1]);
        redo.RemoveAt(redo.Count - 1);
        RefreshAll();
    }

    void Restore(string snap)
    {
        // No load-time migration: stepping back must not move a tile the player left where it was.
        var d = ShipDesign.FromLayout(snap, working.name, false);
        if (d == null) return;
        working.hull = d.hull; working.role = d.role; working.size = d.size; working.parts = d.parts;
    }

    // ---- refresh ----
    void RefreshAll()
    {
        if (working == null) return;
        RefreshHeader();
        devRow.SetActive(GameMode.DevMode);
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
        hullLabel.text = h != null ? $"{h.name}  <size=10><color=#9FB4C8>size {h.size}{(h.flagship ? " · flagship" : "")}" +
            $"{(ShipDesignLibrary.CanSupport(h) ? " · support" : "")}</color></size>" : working.hull;
        var r = working.Role;
        roleLabel.text = $"<color=#9FB4C8>Role</color> {(r != null ? r.name : "(none)")}";
        sizeLabel.text = h != null ? $"<color=#9FB4C8>Size</color> {working.size}  <size=10><color=#9FB4C8>({h.minSize}–{h.maxSize}) · {working.Width}×{working.Height}</color></size>" : working.size.ToString();
    }

    void BuildList()
    {
        for (int i = listHolder.childCount - 1; i >= 0; i--) Destroy(listHolder.GetChild(i).gameObject);
        foreach (var d in ShipDesignLibrary.ForHull(working.hull))
        {
            var dd = d;
            string mark = dd == source ? "> " : "";
            UIFactory.Button(listHolder, $"{mark}{dd.name}{(dd.isDefault ? "  (default)" : "")}", () => Load(dd), 24);
        }
    }

    // ---- palette ----
    void BuildPalette()
    {
        for (int i = paletteHolder.childCount - 1; i >= 0; i--) Destroy(paletteHolder.GetChild(i).gameObject);
        var hull = working.Hull;
        for (int k = 0; k < CatKinds.Length; k++)
        {
            var kind = CatKinds[k];
            var list = new List<ComponentDef>();
            foreach (var c in ShipComponents.All)
                if (c.kind == kind && ShipComponents.Unlocked(c) && ShipComponents.AllowedOn(c, hull, out _)) list.Add(c);
            if (list.Count == 0) continue;
            bool open = !collapsed.Contains(kind);
            var head = UIFactory.Button(paletteHolder, $"{(open ? "-" : "+")}  {CatNames[k]}  <color=#9FB4C8>({list.Count})</color>",
                () => { if (!collapsed.Add(kind)) collapsed.Remove(kind); BuildPalette(); }, 24);
            var headText = head.GetComponentInChildren<TMP_Text>();
            headText.alignment = TextAlignmentOptions.Left; headText.margin = new Vector4(8, 0, 4, 0);
            headText.fontSize = UITheme.SmallSize; headText.fontStyle = FontStyles.Bold;
            head.GetComponent<Image>().color = UITheme.HeaderBg;
            if (!open) continue;
            foreach (var c in list) PaletteRow(c);
        }
    }

    void PaletteRow(ComponentDef c)
    {
        var cc = c;
        bool sel = c.id == selectedComponent;
        var b = UIFactory.Button(paletteHolder, c.name, () =>
        {
            selectedComponent = cc.id;
            if (!paintMode) SetMode(true);
            BuildPalette();
            UpdateHover();
        }, 26);
        // The row wears its system's colour; no hover tint (the tint would multiply it away).
        b.transition = Selectable.Transition.None;
        var col = ShipComponentArt.Colour(c);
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
        var irt = icon.rectTransform;
        irt.anchorMin = irt.anchorMax = new Vector2(0f, 0.5f); irt.pivot = new Vector2(0f, 0.5f);
        irt.sizeDelta = new Vector2(22f, 22f); irt.anchoredPosition = new Vector2(3f, 0f);
        UIFactory.Tooltip(b.gameObject, ComponentTip(c));
    }

    static string ComponentTip(ComponentDef c)
    {
        var sb = new System.Text.StringBuilder();
        sb.Append($"<b>{c.name}</b> — {c.blurb}\n<color=#9FB4C8>Per tile:</color> {c.metal} metal · {c.energy} energy");
        if (c.power > 0) sb.Append($" · draws {c.power:0.#} power"); else if (c.power < 0) sb.Append($" · makes {-c.power:0.#} power");
        if (c.supply > 0) sb.Append($" · supply {c.supply:0.##}/day");
        if (c.IsWeapon) sb.Append($"\n{c.family}: {c.damage:0.#} dmg × {c.fireRate:0.#}/day · accuracy {c.accuracy * 100f:0}% · tracking {c.tracking * 100f:0}% · range {c.range:0}");
        if (c.pdValue > 0) sb.Append($"\nPoint defense {c.pdValue:0} ({c.pd})");
        if (c.armor > 0) sb.Append($"\nArmour {c.armor:0}, hull {c.hp:0} · vs kinetic ×{c.vsKinetic:0.#} · energy ×{c.vsEnergy:0.#} · explosive ×{c.vsExplosive:0.#}");
        if (c.shield > 0) sb.Append($"\nShields {c.shield:0} (+{c.shieldRegen:0.#}/day)");
        if (c.thrust > 0) sb.Append($"\nThrust {c.thrust:0.#} · evasion +{c.evasion * 100f:0}%");
        if (c.sensor > 0) sb.Append($"\nSensors +{c.sensor:0}");
        if (c.labor > 0) sb.Append($"\nLabor +{c.labor:0.#}");
        if (c.mining > 0) sb.Append($"\nMining {c.mining:0.#}");
        if (c.survey > 0) sb.Append($"\nSurvey speed +{c.survey * 100f:0}%");
        if (c.command > 0) sb.Append($"\nFleet command +{c.command:0}");
        if (c.flagshipOnly) sb.Append("\nFlagship hulls only.");
        if (c.hangarOnly) sb.Append("\nCapital and carrier hulls only.");
        if (ShipDesign.HasArc(c))
            sb.Append(c.spinal ? $"\nFiring arc {ShipDesign.ArcOf(c):0}°, along the keel (always ahead)."
                               : $"\nFiring arc {ShipDesign.ArcOf(c):0}°, facing out from its edge; the mouse wheel turns it.");
        if (c.spinal) sb.Append("\nSpinal: one tile on the bow edge, one per design, grows with hull size.");
        else if (ShipDesign.NeedsExterior(c)) sb.Append($"\n<color=#FFB070>Faces space:</color> start it on the outer edge — its {ShipDesign.MountName(c)} must be an edge tile.");
        else sb.Append("\nMay sit anywhere, even fully enclosed.");
        if (c.IsWeapon && !c.spinal) sb.Append("\nA bigger system is more guns, and each extra tile adds +10% damage and +3% accuracy (to +50% / +15%).");
        sb.Append(c.kind == ComponentKind.Armor ? "\nHalf a component slot per tile." : "\nOne component slot per tile.");
        return sb.ToString();
    }

    // ---- the grid ----
    static int Key(int x, int y) => x * 1000 + y;

    void EnsureGrid(bool force)
    {
        if (working == null || gridHolder == null) return;
        int w = working.Width, ht = working.Height;
        Vector2 area = gridHolder.rect.size;
        if (area.x < 10f || area.y < 10f) area = new Vector2(560f, 420f);   // first frame, before layout
        float cell = Mathf.Floor(Mathf.Min((area.x - 20f) / w, (area.y - 30f) / ht, 64f));
        if (!force && cells != null && w == cellsW && ht == cellsH && Mathf.Abs(cell - cellSize) < 0.5f) return;
        stroke = Stroke.None;   // the cells under a stroke are about to go
        for (int i = gridHolder.childCount - 1; i >= 0; i--) Destroy(gridHolder.GetChild(i).gameObject);
        wedges.Clear();   // they were children of the grid too
        cellsW = w; cellsH = ht; cellSize = cell;
        cells = new CellView[w, ht];
        float ox = (area.x - cell * w) * 0.5f, oy = (area.y - cell * ht) * 0.5f + 8f;

        var caption = UIFactory.Text(gridHolder, "<size=11><color=#9FB4C8>< stern</color></size>                                        <size=11><color=#FFB070>bow  ></color></size>",
            UITheme.SmallSize, UITheme.SubText, TextAlignmentOptions.Center);
        var crt = caption.rectTransform;
        crt.anchorMin = new Vector2(0, 1); crt.anchorMax = new Vector2(1, 1); crt.pivot = new Vector2(0.5f, 1);
        crt.sizeDelta = new Vector2(0, 18); crt.anchoredPosition = Vector2.zero;

        float wall = Mathf.Max(2f, Mathf.Round(cell * 0.07f));
        for (int y = 0; y < ht; y++)
            for (int x = 0; x < w; x++)
            {
                int cx = x, cy = y;
                var bg = UIFactory.Panel(gridHolder, "Cell", Color.black);
                var rt = bg.rectTransform;
                rt.anchorMin = rt.anchorMax = new Vector2(0, 1); rt.pivot = new Vector2(0, 1);
                rt.sizeDelta = new Vector2(cell, cell);
                rt.anchoredPosition = new Vector2(ox + x * cell, -(oy + y * cell));
                var art = UIFactory.NewUI(rt, "Art").AddComponent<RawImage>();
                art.raycastTarget = false;
                UIFactory.Stretch(art.rectTransform);
                var view = new CellView { bg = bg, art = art };
                view.outline = art.gameObject.AddComponent<Outline>();
                view.outline.effectDistance = new Vector2(2, -2);
                view.outline.enabled = false;
                for (int s = 0; s < 4; s++)
                {
                    var wimg = UIFactory.Panel(rt, "Wall", SysWall);
                    wimg.raycastTarget = false;
                    PlaceWall(wimg.rectTransform, s, wall);
                    view.walls[s] = wimg;
                }
                var click = bg.gameObject.AddComponent<DesignerCell>();
                click.onDown = button => CellDown(cx, cy, button);
                click.onEnter = () => CellEnter(cx, cy);
                click.onExit = () => CellExit(cx, cy);
                click.onUp = EndStroke;
                click.onScroll = delta => CellScroll(cx, cy, delta);
                cells[x, y] = view;
            }

        cursor = UIFactory.Panel(gridHolder, "Cursor", Color.clear);
        cursor.raycastTarget = false;
        var cur = cursor.rectTransform;
        cur.anchorMin = cur.anchorMax = new Vector2(0, 1); cur.pivot = new Vector2(0, 1);
        cur.sizeDelta = new Vector2(cell, cell);
        cursor.enabled = false;
        RefreshGrid();
        UpdateCursor();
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
    /// tint on a weapon/drive system with no edge tile, a red outline on a primary off the edge.
    void RefreshGrid()
    {
        if (cells == null || working == null) return;
        if (cellsW != working.Width || cellsH != working.Height) { EnsureGrid(true); return; }
        var map = new Dictionary<int, ShipDesignPart>();
        foreach (var p in working.parts) map[Key(p.x, p.y)] = p;
        var facing = new Dictionary<int, bool>();
        foreach (var sys in working.Systems()) facing[sys[0].group] = working.SystemExposed(sys);
        int hoverGroup = map.TryGetValue(Key(hover.x, hover.y), out var hovered) ? hovered.group : -1;

        for (int y = 0; y < cellsH; y++)
            for (int x = 0; x < cellsW; x++)
            {
                var v = cells[x, y];
                map.TryGetValue(Key(x, y), out var part);
                var c = part != null ? ShipComponents.Get(part.id) : null;
                if (c == null)
                {
                    bool edge = working.OnEdge(x, y);
                    v.bg.color = working.OnBow(x) ? new Color(0.20f, 0.16f, 0.13f, 1f)
                               : edge ? new Color(0.13f, 0.18f, 0.26f, 1f) : new Color(0.08f, 0.11f, 0.16f, 1f);
                    v.art.enabled = false;
                    v.outline.enabled = false;
                    // Empty hull: a plain grid line on two sides, so neighbouring empties share one line.
                    for (int s = 0; s < 4; s++) { v.walls[s].enabled = s == 0 || s == 2; v.walls[s].color = GridLine; }
                    continue;
                }
                v.bg.color = Color.black;
                v.art.enabled = true;
                v.art.texture = part.primary ? ShipComponentArt.Primary(c) : ShipComponentArt.Filler(c);
                bool ok = !facing.TryGetValue(part.group, out bool f) || f;
                v.art.color = ok ? Color.white : new Color(1f, 0.55f, 0.55f, 1f);
                bool badPrimary = part.primary && !working.PrimaryOk(c, x, y);
                v.outline.enabled = badPrimary;
                v.outline.effectColor = UITheme.Bad;
                for (int s = 0; s < 4; s++)
                {
                    map.TryGetValue(Key(x + Sides[s].x, y + Sides[s].y), out var n);
                    bool on = n == null || n.group != part.group;
                    v.walls[s].enabled = on;
                    if (!on) continue;
                    v.walls[s].color = part.group == hoverGroup ? HoverWall : n == null ? HullWall : n.id == part.id ? TwinWall : SysWall;
                }
            }
        RefreshWedges(hoverGroup);
        if (cursor != null) cursor.transform.SetAsLastSibling();
    }

    // ---- firing-arc wedges ----
    /// Draw the arc of the hovered weapon / point-defence system (and, with "Arcs" on, every one, fainter)
    /// as a wedge from its main tile, Star Ruler 2-style. Pooled RawImages over the cells; never raycast,
    /// so they don't steal the cells' pointer events.
    void RefreshWedges(int hoverGroup)
    {
        int used = 0;
        if (cells != null && working != null)
            foreach (var sys in working.Systems())
            {
                var c = ShipComponents.Get(sys[0].id);
                if (!ShipDesign.HasArc(c)) continue;
                bool hovered = sys[0].group == hoverGroup;
                if (!hovered && !showAllArcs) continue;
                var prim = ShipDesign.PrimaryOf(sys);
                if (prim == null || prim.x < 0 || prim.y < 0 || prim.x >= cellsW || prim.y >= cellsH) continue;
                var img = WedgeAt(used++);
                img.texture = WedgeTexture(ShipDesign.ArcOf(c));
                var col = ShipComponentArt.Colour(c);
                img.color = new Color(col.r, col.g, col.b, hovered ? 0.55f : 0.22f);
                var rt = img.rectTransform;
                var cellRt = cells[prim.x, prim.y].bg.rectTransform;
                rt.anchoredPosition = cellRt.anchoredPosition + new Vector2(cellSize * 0.5f, -cellSize * 0.5f);
                float diameter = Mathf.Max(3f, Mathf.Max(cellsW, cellsH) * 1.1f) * cellSize;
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
            var img = UIFactory.NewUI(gridHolder, "ArcWedge").AddComponent<RawImage>();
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
    void CellDown(int x, int y, PointerEventData.InputButton button)
    {
        if (working == null) return;
        hover = new Vector2Int(x, y);
        if (button == PointerEventData.InputButton.Right)
        {
            PushUndo();
            stroke = Stroke.Erase;
            strokeLast = new Vector2Int(-1, -1);
            StrokeTo(x, y);
            RefreshEdit();
            return;
        }
        if (button != PointerEventData.InputButton.Left) return;
        var at = working.At(x, y);
        if (!paintMode)
        {
            if (at != null && at.primary) { stroke = Stroke.MovePrimary; strokeFrom = new Vector2Int(x, y); UpdateCursor(); }
            else SetStatus("Move: drag a system's main tile (turret, nozzle, core) — the one with the big picture.", false);
            return;
        }
        PushUndo();
        stroke = Stroke.Paint;
        // Pressing inside a system of the selected component grows THAT system; anywhere else starts a new one.
        if (at != null && at.id == selectedComponent) { strokeGroup = at.group; strokeLast = new Vector2Int(x, y); }
        else { strokeGroup = 0; strokeLast = new Vector2Int(-1, -1); StrokeTo(x, y); }
        RefreshEdit();
    }

    void CellEnter(int x, int y)
    {
        hover = new Vector2Int(x, y);
        bool painting = (stroke == Stroke.Paint && Input.GetMouseButton(0)) || (stroke == Stroke.Erase && Input.GetMouseButton(1));
        if (painting) { StrokeTo(x, y); RefreshEdit(); }
        else { RefreshGrid(); UpdateHover(); }
    }

    /// The wheel over a weapon or point-defence system turns its facing 45° a notch (wheel up =
    /// anticlockwise), in either tool. Over anything else it does nothing — and, through the grid's
    /// UIWheelOwner, zooms nothing either.
    void CellScroll(int x, int y, float delta)
    {
        if (working == null || stroke != Stroke.None || Mathf.Abs(delta) < 0.01f) return;
        var at = working.At(x, y);
        var c = at != null ? ShipComponents.Get(at.id) : null;
        if (!ShipDesign.HasArc(c)) return;
        if (c.spinal) { SetStatus("A spinal mount fires along the keel: it always faces ahead.", false); return; }
        int group = at.group;
        bool burst = group == wheelGroup && Time.unscaledTime - wheelTime < 1.5f;
        if (!burst) PushUndo();
        wheelGroup = group;
        wheelTime = Time.unscaledTime;
        working.RotateFacing(x, y, delta > 0f ? -1 : 1);
        hover = new Vector2Int(x, y);
        int deg = working.FacingOf(working.SystemAt(x, y));
        SetStatus($"{c.name} faces {ShipDesign.FacingName(deg)} ({deg}°), arc {ShipDesign.ArcOf(c):0}°.", true);
        RefreshEdit();
    }

    void CellExit(int x, int y)
    {
        if (hover.x != x || hover.y != y) return;
        hover = new Vector2Int(-1, -1);
        RefreshGrid();
        UpdateHover();
    }

    /// The pointer can cross several cells in one frame: walk there a step at a time, so a fast stroke
    /// still paints one connected system rather than refusing the tiles it skipped.
    void StrokeTo(int x, int y)
    {
        if (strokeLast.x < 0) { ApplyStroke(x, y); return; }
        int sx = strokeLast.x, sy = strokeLast.y;
        for (int guard = 0; guard < 400 && (sx != x || sy != y); guard++)
        {
            if (sx != x) sx += x > sx ? 1 : -1; else sy += y > sy ? 1 : -1;
            ApplyStroke(sx, sy);
        }
    }

    void ApplyStroke(int x, int y)
    {
        strokeLast = new Vector2Int(x, y);
        if (stroke == Stroke.Erase) { working.Remove(x, y); return; }
        if (stroke != Stroke.Paint) return;
        if (working.Paint(selectedComponent, x, y, strokeGroup, out int g, out string why)) strokeGroup = g;
        else if (!string.IsNullOrEmpty(why)) SetStatus("Can't place: " + why, false);
    }

    void EndStroke()
    {
        if (stroke == Stroke.None) return;
        var was = stroke;
        stroke = Stroke.None;
        if (was == Stroke.MovePrimary)
        {
            if (working.InGrid(hover.x, hover.y) && hover != strokeFrom)
            {
                PushUndo();
                if (working.MovePrimary(strokeFrom.x, strokeFrom.y, hover.x, hover.y, out string why)) SetStatus("Moved the main tile.", true);
                else { DropUndoIfUnchanged(); SetStatus("Can't move it there: " + why, false); }
            }
        }
        else DropUndoIfUnchanged();
        RefreshEdit();
    }

    void UpdateCursor()
    {
        if (cursor == null) return;
        bool inGrid = working != null && cells != null && hover.x >= 0 && hover.y >= 0 && hover.x < cellsW && hover.y < cellsH;
        cursor.enabled = inGrid;
        if (!inGrid) return;
        var src = cells[hover.x, hover.y].bg.rectTransform;
        cursor.rectTransform.anchoredPosition = src.anchoredPosition;
        cursor.rectTransform.sizeDelta = src.sizeDelta;
        cursor.transform.SetAsLastSibling();
        Color col;
        if (stroke == Stroke.MovePrimary)
        {
            var to = working.At(hover.x, hover.y);
            var from = working.At(strokeFrom.x, strokeFrom.y);
            bool ok = to != null && from != null && to.group == from.group && working.PrimaryOk(ShipComponents.Get(to.id), hover.x, hover.y);
            col = ok ? new Color(0.3f, 1f, 0.5f, 0.35f) : new Color(1f, 0.3f, 0.3f, 0.35f);
        }
        else if (paintMode)
        {
            var c = ShipComponents.Get(selectedComponent);
            bool ok = c != null && working.CanPlace(selectedComponent, hover.x, hover.y, out _);
            if (ok) { var k = ShipComponentArt.Colour(c); col = new Color(k.r, k.g, k.b, 0.35f); }
            else col = new Color(1f, 0.3f, 0.3f, 0.3f);
        }
        else
        {
            var p = working.At(hover.x, hover.y);
            col = p != null && p.primary ? new Color(1f, 1f, 1f, 0.25f) : new Color(1f, 1f, 1f, 0.07f);
        }
        cursor.color = col;
    }

    // ---- the right-hand panel ----
    static string L(string label) => $"<color=#9FB4C8>{label}</color><pos=48%>";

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
        head.Append($"\n{L("Power")}<color=#{pc}>{s.powerUse:0.#} used / {s.powerGen:0.#} max</color>");
        if (s.powerFactor < 0.999f) head.Append($"\n<color=#FF6659>Underpowered: weapons, shields and drives run at {s.powerFactor * 100f:0}%</color>");
        powerText.text = head.ToString();
        float ratio = s.powerGen > 0.01f ? Mathf.Clamp01(s.powerUse / s.powerGen) : (s.powerUse > 0f ? 1f : 0f);
        powerFill.anchorMax = new Vector2(ratio, 1f);
        powerFillImg.color = powered ? UITheme.Good : UITheme.Bad;

        var sb = new System.Text.StringBuilder();
        sb.Append($"{L("Total Health")}<b>{s.hp:0}</b>\n");
        sb.Append($"{L("Armour")}<b>{s.armor:0}</b>\n");
        sb.Append($"<size=10><color=#9FB4C8>  vs kinetic ×{s.vsKinetic:0.##} · energy ×{s.vsEnergy:0.##} · explosive ×{s.vsExplosive:0.##}</color></size>\n");
        sb.Append($"{L("Shields")}<b>{s.shield:0}</b> (+{s.shieldRegen:0.#}/day)\n");
        sb.Append($"{L("Damage/Day")}<b>{s.damagePerDay:0}</b>\n");
        sb.Append($"{L("Point Defense")}{s.pdTracking + s.pdFlak + s.pdPdc:0}  <size=10><color=#9FB4C8>(track {s.pdTracking:0} · flak {s.pdFlak:0} · PDC {s.pdPdc:0})</color></size>\n");
        sb.Append($"{L("Speed")}{s.speed:0.#}\n");
        sb.Append($"{L("Evasion")}{s.evasion * 100f:0}%\n");
        sb.Append($"{L("Sensors")}{s.sensor:0}\n");
        sb.Append($"{L("Supply Upkeep")}{s.supply:0.##}/day\n");
        string support = h == null ? "—"
                       : h.flagship ? $"leads {ShipDesignLibrary.SupportCapacity(working)} ships"
                       : ShipDesignLibrary.CanSupport(h) ? "can serve as support"
                       : $"not yet{(string.IsNullOrEmpty(h.supportTech) ? "" : $" (needs {TechDatabase.Get(h.supportTech)?.name})")}";
        sb.Append($"{L("Support Command")}{support}\n");
        sb.Append($"{L("Cost")}{s.metal} metal · {s.energy} energy\n");
        s.ToUnit(out int uHp, out int uArmor, out int uAttack, out int uSpeed, out _);
        sb.Append($"<size=10><color=#9FB4C8>As a built ship: HP {uHp} · armour {uArmor} · attack {uAttack} · speed {uSpeed}</color></size>\n");

        sb.Append("\n<b>Weapon systems</b>\n");
        if (s.weapons.Count == 0) sb.Append("<color=#9FB4C8>none</color>\n");
        foreach (var w in s.weapons)
        {
            var wc = ShipComponents.Get(w.id);
            string hex = wc != null ? ShipComponentArt.Hex(wc) : "FFFFFF";
            sb.Append($"<color=#{hex}>{w.name}</color> × {w.count}<pos=60%>{w.perDay:0}/day");
            if (!w.exposed) sb.Append(" <color=#FF6659>(no edge tile)</color>");
            sb.Append($"\n<size=10><color=#9FB4C8>   arc {ArcText(w.facing, w.arc)}</color></size>\n");
        }
        if (s.pdSystems.Count > 0)
        {
            sb.Append("<b>Point-defence systems</b>\n");
            foreach (var pd in s.pdSystems)
            {
                var pc0 = ShipComponents.Get(pd.id);
                string hex = pc0 != null ? ShipComponentArt.Hex(pc0) : "FFFFFF";
                sb.Append($"<color=#{hex}>{pd.name}</color> × {pd.count}<pos=60%>{pd.value:0}");
                if (!pd.exposed) sb.Append(" <color=#FF6659>(no edge tile)</color>");
                sb.Append($"\n<size=10><color=#9FB4C8>   arc {ArcText(pd.facing, pd.arc)}</color></size>\n");
            }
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
            sb.Append($"<size=10><color=#9FB4C8>Bears per day: ahead {Bears(0f):0} · port {Bears(270f):0} · starboard {Bears(90f):0} · astern {Bears(180f):0}</color></size>\n");
        }
        if (s.roleBonuses.Count > 0) sb.Append("\n<b>Role bonuses</b>\n").Append(string.Join("\n", s.roleBonuses)).Append('\n');
        var extras = new System.Text.StringBuilder();
        if (s.labor > 0) extras.Append($"Labor +{s.labor:0.#} (construction)\n");
        if (s.survey > 0 || s.anomaly > 0) extras.Append($"Survey speed +{s.survey * 100f:0}% · anomaly discovery +{s.anomaly * 100f:0}%\n");
        if (s.mining > 0) extras.Append($"Mining {s.mining:0.#}\n");
        if (s.hangar > 0) extras.Append($"Hangar output {s.hangar:0.##} squadrons\n");
        if (s.stealth > 0) extras.Append("Cloaked\n");
        if (extras.Length > 0) sb.Append("\n<b>Role extras</b>\n").Append(extras.ToString());
        statsText.text = sb.ToString();

        var problems = working.Problems();
        if (problems.Count > 0)
        {
            var pb = new System.Text.StringBuilder("<b>Problems</b>\n");
            foreach (var p in problems) pb.Append("- ").Append(p).Append('\n');
            problemsText.text = pb.ToString();
        }
        else problemsText.text = "<color=#4DFF6E>No problems — ready to save.</color>";

        // The top bar's cost, and the interior-space bar under the grid.
        costText.text = $"<color=#9FB4C8>Cost</color> <b>{s.metal}</b> metal · <b>{s.energy}</b> energy   <color=#9FB4C8>Upkeep</color> {s.supply:0.##}/day";
        int used = working.CountedComponents, limit = working.ComponentLimit;
        spaceFill.anchorMax = new Vector2(limit > 0 ? Mathf.Clamp01(used / (float)limit) : 1f, 1f);
        spaceFillImg.color = used <= limit ? new Color(0.20f, 0.55f, 0.30f, 1f) : new Color(0.65f, 0.20f, 0.18f, 1f);
        spaceText.text = $"Interior Space: {used} / {limit} slots   <size=10>· {working.parts.Count} of {working.Width * working.Height} tiles · two armour tiles fill one slot · Fleet Logistics adds slots</size>";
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
        if (!working.InGrid(hover.x, hover.y))
        {
            var sel = ShipComponents.Get(selectedComponent);
            sb.Append("<b>SELECTED COMPONENT</b>\n");
            if (sel != null) sb.Append(ComponentTip(sel));
            sb.Append("\n\n<color=#9FB4C8>Hover a tile for its system and tile details.</color>");
            return sb.ToString();
        }
        var part = working.At(hover.x, hover.y);
        string where = $"{hover.x + 1}, {hover.y + 1}";
        string place = working.OnBow(hover.x) ? "bow edge" : working.Exterior(hover.x, hover.y) ? "outer edge" : "interior";
        if (part == null)
        {
            sb.Append($"<b>HOVERED TILE</b>\nEmpty hull at {where} · {place}");
            return sb.ToString();
        }
        var c = ShipComponents.Get(part.id);
        if (c == null) return "";
        var sys = working.PartsOf(part.group);
        int n = Mathf.Max(1, sys.Count);
        var prim = ShipDesign.PrimaryOf(sys);
        if (prim == null) prim = part;

        sb.Append("<b>HOVERED SYSTEM</b>\n");
        sb.Append($"<color=#{ShipComponentArt.Hex(c)}><b>{c.name}</b></color> · {n} tile{(n == 1 ? "" : "s")} · {ShipDesign.MountName(c)} at {prim.x + 1}, {prim.y + 1}\n");
        sb.Append($"{L("Cost")}{c.metal * n} metal · {c.energy * n} energy\n");
        if (c.power > 0f) sb.Append($"{L("Power")}draws {c.power * n:0.#}\n");
        else if (c.power < 0f) sb.Append($"{L("Power")}makes {-c.power * n:0.#}\n");
        if (c.supply > 0f) sb.Append($"{L("Supply Cost")}{c.supply * n:0.##}/day\n");
        if (c.IsWeapon)
        {
            WeaponClusterStats w = null;
            if (lastStats != null) foreach (var ws in lastStats.weapons) if (ws.group == part.group) { w = ws; break; }
            if (w != null)
            {
                sb.Append($"{L("Damage/Day")}{w.perDay:0.#}{(w.exposed ? "" : " <color=#FF6659>(no edge tile: won't fire)</color>")}\n");
                sb.Append($"{L("Damage")}{w.damage:0.#} per shot × {w.count} guns\n");
                float reload = w.fireRate > 0.001f ? 1f / w.fireRate : 0f;
                sb.Append($"{L("Reload")}{reload:0.##} days ({w.fireRate:0.##}/day)\n");
                sb.Append($"{L("Accuracy")}{w.accuracy * 100f:0}% · tracking {w.tracking * 100f:0}%\n");
                sb.Append($"{L("Range")}{w.range:0}\n");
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
        if (c.thrust > 0f) sb.Append($"{L("Thrust")}{c.thrust * n:0.#} · evasion +{c.evasion * n * 100f:0}%{(faces ? "" : " <color=#FF6659>(no edge tile: no push)</color>")}\n");
        if (c.armor > 0f) sb.Append($"{L("Armour")}{c.armor * n:0}\n");
        if (c.hp > 0f) sb.Append($"{L("Health")}+{c.hp * n:0}\n");
        if (c.shield > 0f) sb.Append($"{L("Shields")}{c.shield * n:0} (+{c.shieldRegen * n:0.#}/day)\n");
        else if (c.shieldRegen > 0f) sb.Append($"{L("Self-repair")}+{c.shieldRegen * n:0.#}\n");
        if (c.sensor > 0f) sb.Append($"{L("Sensors")}+{c.sensor * n:0}\n");
        if (c.pdValue > 0f) sb.Append($"{L("Point Defense")}{c.pdValue * n:0} ({c.pd}){(faces ? "" : " <color=#FF6659>(no edge tile: screens nothing)</color>")}\n");
        if (c.labor > 0f) sb.Append($"{L("Labor")}+{c.labor * n:0.#}\n");
        if (c.mining > 0f) sb.Append($"{L("Mining")}{c.mining * n:0.#}\n");
        if (c.survey > 0f) sb.Append($"{L("Survey")}+{c.survey * n * 100f:0}%\n");
        if (c.command > 0f) sb.Append($"{L("Command")}+{c.command * n:0}\n");
        if (c.spinal) sb.Append(working.OnBow(prim.x) ? "<color=#4DFF6E>On the bow</color>\n" : "<color=#FF6659>Must sit on the bow edge</color>\n");
        else if (ShipDesign.NeedsExterior(c))
            sb.Append(!faces ? "<color=#FF6659>Needs a tile on the outer edge</color>\n"
                    : working.PrimaryOk(c, prim.x, prim.y) ? "<color=#4DFF6E>Faces space</color>\n"
                    : $"<color=#FFB070>Move its {ShipDesign.MountName(c)} to an edge tile</color>\n");
        sb.Append("<size=10><color=#9FB4C8>Before role and research bonuses (the totals above include them).</color></size>\n");

        sb.Append($"\n<b>HOVERED TILE</b>\n{c.name} {(part.primary ? ShipDesign.MountName(c) : "sub-grid")} at {where}\n");
        sb.Append($"{L("Cost")}{c.metal} metal · {c.energy} energy\n");
        sb.Append($"{L("Slots")}{(c.kind == ComponentKind.Armor ? "0.5" : "1")}\n");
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
