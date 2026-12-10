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
// Above the bulldozer / power / heightmap buttons (slots 0-2), from the bottom:
//   3  RD   Road paint tool      — roads come from here, never from the Civil list
//   4  ST   Storage paint tool   — the 1×1 Storage Facility, painted
//   5  1x1  brush size           — cycles 1×1 / 2×2 / 3×3
//   6  SQ   brush shape          — cycles square / round / line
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
    Image roadFrame, storeFrame;
    readonly HashSet<Vector2Int> strokeCells = new HashSet<Vector2Int>();
    bool painting;

    const int ToolboxSlots = 7;
    static readonly string[] ShapeNames = { "SQ", "O", "LN" };
    static readonly string[] ShapeWords = { "square", "round", "line" };

    void BuildToolbox()
    {
        if (shortcutBar == null) return;
        shortcutBar.sizeDelta = new Vector2(ShortcutPx, ShortcutPx * ToolboxSlots + ShortcutGap * (ToolboxSlots - 1));
        ToolTextButton(3, "RD", new Color(0.85f, 0.78f, 0.62f), () => TogglePaint(SurfaceBuildingType.Road),
            "<b>Roads</b>\nPaint roads (drag). Cities joined by road share storage, build faster and trade specialisations. Right-click or Esc to stop.",
            out roadFrame);
        ToolTextButton(4, "ST", new Color(0.75f, 0.80f, 0.85f), () => TogglePaint(SurfaceBuildingType.StorageFacility),
            "<b>Storage Facilities</b>\nPaint 1×1 storage yards: +1,000 storage and +1 Labor each.",
            out storeFrame);
        brushSizeLabel = ToolTextButton(5, "1x1", Color.white, CycleBrushSize,
            "<b>Brush size</b>\n1×1, 2×2 or 3×3 — how many tiles each stroke covers.", out _);
        brushShapeLabel = ToolTextButton(6, ShapeNames[0], Color.white, CycleBrushShape,
            "<b>Brush shape</b>\nSquare, round or a horizontal line.", out _);
    }

    TMP_Text ToolTextButton(int slot, string text, Color tint, System.Action onClick, string tip, out Image frame)
    {
        var cell = UIFactory.NewUI(shortcutBar, "Tool").GetComponent<RectTransform>();
        cell.anchorMin = cell.anchorMax = new Vector2(0.5f, 0f);
        cell.pivot = new Vector2(0.5f, 0f);
        cell.sizeDelta = new Vector2(ShortcutPx, ShortcutPx);
        cell.anchoredPosition = new Vector2(0f, slot * (ShortcutPx + ShortcutGap));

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
        SetShortcutFrame(storeFrame, paintTool == SurfaceBuildingType.StorageFacility, new Color(0.75f, 0.85f, 1.00f));
    }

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

    void PollPaintTool()
    {
        if (!paintTool.HasValue) { painting = false; return; }
        if (body == null || body.surface == null) { paintTool = null; return; }
        if (Input.GetKeyDown(KeyCode.Escape) || Input.GetMouseButtonDown(1))
        {
            // The Esc that puts the tool down is spent: it must not also open the pause menu.
            if (Input.GetKeyDown(KeyCode.Escape)) escSwallowedOnFrame = Time.frameCount;
            paintTool = null; painting = false; return;
        }
        if (selected.HasValue || pendingType.HasValue) return;

        if (!Input.GetMouseButton(0)) { painting = false; strokeCells.Clear(); return; }
        bool press = false;
        if (!painting)
        {
            if (!Input.GetMouseButtonDown(0) || !HasHoverCell || OverFloatingMapControl()) return;
            painting = true; press = true;
            strokeCells.Clear();
        }
        if (!HasHoverCell) return;

        string firstWhy = null;
        var firstAt = hoverCell;
        int w = body.surface.width, h = body.surface.height;
        foreach (var c in BrushCells(hoverCell))
        {
            if (c.x < 0 || c.y < 0 || c.x >= w || c.y >= h) continue;
            if (!strokeCells.Add(c)) continue;
            if (SurfaceBuildManager.At(body, c.x, c.y) != null) continue;
            var job = SurfaceBuildQueue.EnqueueFixed(body, paintTool.Value, c.x, c.y, 0, out string why);
            if (job == null && firstWhy == null) { firstWhy = why; firstAt = c; }
        }
        // Said where the player is looking, once per press — a drag along a coast must not chatter.
        if (press && firstWhy != null)
        {
            BuildPlacement.Flash(firstAt, firstWhy);
            SimpleAudio.Instance?.PlayTick();
        }
        // A queued tile needs nothing from here: the queue's shape is watched every frame (QueueSig), which
        // redraws just the construction list and the ghosts. Forcing a full rebuild per tile painted, as
        // this used to, rebuilt the entire side panel — and the map — once per tile of every road drag.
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
