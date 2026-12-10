using UnityEngine;
using UnityEngine.UI;
using TMPro;

// A single floating tooltip used by the terrain viewers and POI markers. It can follow the cursor
// or dock just above a given viewer window. Self-creates on first use so nothing needs wiring.
public class TooltipManager : MonoBehaviour
{
    static TooltipManager _instance;
    public static TooltipManager Instance => _instance != null ? _instance : Create();

    RectTransform panel;
    TMP_Text label;
    Canvas canvas;

    static TooltipManager Create()
    {
        var go = new GameObject("TooltipManager");
        _instance = go.AddComponent<TooltipManager>();
        _instance.Build();
        return _instance;
    }

    void Awake() { if (_instance == null) { _instance = this; Build(); } }

    void Build()
    {
        if (panel != null) return;
        canvas = UIFactory.CreateCanvas("TooltipCanvas", 5000); // above all windows
        canvas.transform.SetParent(transform, false);

        var bg = UIFactory.Panel(canvas.transform, "Tooltip", new Color(0.04f, 0.07f, 0.11f, 0.96f));
        panel = bg.rectTransform;
        panel.pivot = new Vector2(0.5f, 0f);
        var outline = bg.gameObject.AddComponent<Outline>();
        outline.effectColor = UITheme.Accent;
        outline.effectDistance = new Vector2(1f, -1f);

        var fitter = bg.gameObject.AddComponent<ContentSizeFitter>();
        fitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        var vlg = bg.gameObject.AddComponent<VerticalLayoutGroup>();
        vlg.padding = new RectOffset(10, 10, 8, 8);
        vlg.childControlWidth = true; vlg.childControlHeight = true;

        label = UIFactory.Text(panel, "", UITheme.SmallSize, UITheme.Text, TextAlignmentOptions.TopLeft);
        var le = label.gameObject.AddComponent<LayoutElement>();
        le.preferredWidth = 240;
        bg.raycastTarget = false;
        label.raycastTarget = false;

        panel.gameObject.SetActive(false);
    }

    // ---- Behaviour (2026-12-09 polish) ----
    //  * A cursor tip FOLLOWS the cursor while it is up, and flips to the other side of the cursor rather
    //    than running off the right or bottom edge of the screen.
    //  * Hover tips on controls (HoverTip / LiveHoverTip) wait a beat before appearing, so sweeping the
    //    mouse across a row of buttons does not flash a tip on each one — but once a tip is up, or was up a
    //    moment ago, the next one appears at once, so reading along a row is not slowed down.
    const float ShowDelay = 0.28f;
    const float WarmWindow = 0.30f;
    const float EdgePad = 6f;

    bool followCursor;
    Vector3 lastMouse = new Vector3(-1f, -1f, 0f);
    string pendingText;
    readonly Vector3[] rectCorners = new Vector3[4];
    float pendingAt;
    float hiddenAt = -10f;

    public bool IsShowing => panel != null && panel.gameObject.activeSelf;

    /// Hide, without creating the manager if it does not exist (safe from OnDisable during teardown).
    public static void HideIfAlive() { if (_instance != null) _instance.Hide(); }

    // Set the text and, only when it actually changed, re-measure now: the size is needed this frame to
    // keep the tip on screen, and the layout system would otherwise only get to it at end of frame.
    void SetText(string text)
    {
        if (label.text == text) return;
        label.text = text;
        LayoutRebuilder.ForceRebuildLayoutImmediate(panel);
    }

    // Docks the tooltip just above the top edge of a viewer window (below it if there is no room above).
    public void ShowAboveRect(RectTransform target, string text)
    {
        if (target == null) { ShowAtCursor(text); return; }
        pendingText = null;
        followCursor = false;
        panel.gameObject.SetActive(true);
        panel.SetAsLastSibling();
        SetText(text);

        var corners = rectCorners;
        target.GetWorldCorners(corners); // overlay -> screen pixels
        Vector3 topCenter = (corners[1] + corners[2]) * 0.5f;
        float s = canvas != null && canvas.scaleFactor > 0f ? canvas.scaleFactor : 1f;
        Vector2 size = panel.rect.size * s;
        bool below = topCenter.y + 10f + size.y > Screen.height - EdgePad;
        panel.pivot = new Vector2(0.5f, below ? 1f : 0f);
        float x = Mathf.Clamp(topCenter.x, EdgePad + size.x * 0.5f, Mathf.Max(EdgePad + size.x * 0.5f, Screen.width - EdgePad - size.x * 0.5f));
        float y = below ? ((corners[0].y + corners[3].y) * 0.5f) - 10f : topCenter.y + 10f;
        panel.position = new Vector3(x, y, 0f);
    }

    public void ShowAtCursor(string text)
    {
        pendingText = null;
        followCursor = true;
        panel.gameObject.SetActive(true);
        panel.SetAsLastSibling();
        SetText(text);
        PlaceAtCursor();
    }

    /// ShowAtCursor after a short hover delay — immediately if a tip is already up or just went down.
    public void ShowAtCursorDelayed(string text)
    {
        if (IsShowing || Time.unscaledTime - hiddenAt < WarmWindow) { ShowAtCursor(text); return; }
        pendingText = text;
        pendingAt = Time.unscaledTime + ShowDelay;
    }

    public void Hide()
    {
        pendingText = null;
        if (panel != null && panel.gameObject.activeSelf)
        {
            panel.gameObject.SetActive(false);
            hiddenAt = Time.unscaledTime;
        }
    }

    // Below-right of the cursor by default; flips left / above when that would leave the screen, then
    // clamps, so a tip is always wholly visible.
    void PlaceAtCursor()
    {
        float s = canvas != null && canvas.scaleFactor > 0f ? canvas.scaleFactor : 1f;
        Vector2 size = panel.rect.size * s;
        Vector3 m = Input.mousePosition;
        lastMouse = m;

        bool flipLeft = m.x + 16f + size.x > Screen.width - EdgePad;
        bool flipUp = m.y - 8f - size.y < EdgePad;
        float x = flipLeft ? m.x - 10f - size.x : m.x + 16f;      // left edge
        float y = flipUp ? m.y + 22f + size.y : m.y - 8f;         // top edge
        x = Mathf.Clamp(x, EdgePad, Mathf.Max(EdgePad, Screen.width - EdgePad - size.x));
        y = Mathf.Clamp(y, Mathf.Min(Screen.height - EdgePad, size.y + EdgePad), Screen.height - EdgePad);

        panel.pivot = new Vector2(0f, 1f);
        panel.position = new Vector3(x, y, 0f);
    }

    void Update()
    {
        if (pendingText != null && Time.unscaledTime >= pendingAt)
        {
            string t = pendingText;
            pendingText = null;
            ShowAtCursor(t);
            return;
        }
        if (!followCursor || panel == null || !panel.gameObject.activeSelf) return;
        if (Input.mousePosition != lastMouse) PlaceAtCursor();
    }
}
