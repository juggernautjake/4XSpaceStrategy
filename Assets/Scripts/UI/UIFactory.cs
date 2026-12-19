using System;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using TMPro;

// Builds uGUI elements in code, styled with UITheme. Everything the runtime windows need:
// canvases, panels, text, buttons, sliders, toggles, input fields and scroll views.
public static class UIFactory
{
    public static GameObject NewUI(Transform parent, string name)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        return go;
    }

    public static void Stretch(RectTransform rt, float l = 0, float r = 0, float t = 0, float b = 0)
    {
        rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
        rt.offsetMin = new Vector2(l, b); rt.offsetMax = new Vector2(-r, -t);
    }

    public static Canvas CreateCanvas(string name, int sortOrder)
    {
        var go = new GameObject(name);
        var canvas = go.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = sortOrder;
        var scaler = go.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight = 0.5f;
        go.AddComponent<GraphicRaycaster>();
        EnsureEventSystem();
        return canvas;
    }

    public static void EnsureEventSystem()
    {
        if (UnityEngine.Object.FindFirstObjectByType<EventSystem>() == null)
        {
            var es = new GameObject("EventSystem");
            es.AddComponent<EventSystem>();
            es.AddComponent<StandaloneInputModule>();
        }
    }

    public static Image Panel(Transform parent, string name, Color color)
    {
        var go = NewUI(parent, name);
        var img = go.AddComponent<Image>();
        img.color = color;
        return img;
    }

    // A draggable window shell with a title bar and a vertical content area. Returns the content
    // RectTransform to add controls to.
    public static RectTransform Window(Transform parent, string title, Vector2 size, out GameObject root, out TMP_Text titleText, bool closeButton = true)
    {
        var win = Panel(parent, title + "Window", UITheme.PanelBg);
        var rootGO = win.gameObject; // local: 'out' params can't be captured in a lambda below
        root = rootGO;
        var rt = win.rectTransform;
        rt.sizeDelta = size;
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        var outline = win.gameObject.AddComponent<Outline>();
        outline.effectColor = UITheme.AccentDim;
        outline.effectDistance = new Vector2(1.5f, -1.5f);

        // Title bar
        var bar = Panel(rt, "TitleBar", UITheme.HeaderBg);
        var barRT = bar.rectTransform;
        barRT.anchorMin = new Vector2(0, 1); barRT.anchorMax = new Vector2(1, 1);
        barRT.pivot = new Vector2(0.5f, 1); barRT.sizeDelta = new Vector2(0, 34);
        barRT.anchoredPosition = Vector2.zero;
        bar.gameObject.AddComponent<DraggableWindow>().target = rt;

        titleText = Text(barRT, title, UITheme.HeaderSize, UITheme.Accent, TextAlignmentOptions.Left);
        Stretch(titleText.rectTransform, 12, 40, 0, 0);

        UnityEngine.UI.Button closeButtonRef = null;
        if (closeButton)
        {
            var close = Button(barRT, "X", null);
            closeButtonRef = close;
            var crt = close.GetComponent<RectTransform>();
            crt.anchorMin = new Vector2(1, 0.5f); crt.anchorMax = new Vector2(1, 0.5f);
            crt.pivot = new Vector2(1, 0.5f); crt.sizeDelta = new Vector2(30, 26);
            crt.anchoredPosition = new Vector2(-4, 0);
            close.onClick.AddListener(() => rootGO.SetActive(false));
            // The one button on every window that is never rebuilt, so it can show hover safely — in red,
            // because it is the button that makes things go away.
            HoverTint(close, new Color(0.55f, 0.18f, 0.18f, 1f));
        }

        // A hairline of accent under the title bar: separates the bar from the content without a heavier
        // border, and gives every window the same finished edge.
        var rule = Panel(rt, "TitleRule", new Color(UITheme.Accent.r, UITheme.Accent.g, UITheme.Accent.b, 0.35f));
        rule.raycastTarget = false;
        var ruleRT = rule.rectTransform;
        ruleRT.anchorMin = new Vector2(0, 1); ruleRT.anchorMax = new Vector2(1, 1);
        ruleRT.pivot = new Vector2(0.5f, 1); ruleRT.sizeDelta = new Vector2(0, 1);
        ruleRT.anchoredPosition = new Vector2(0, -34);

        // Content area — generous horizontal inset so nothing hugs (or hides under) the frame.
        var content = NewUI(rt, "Content").GetComponent<RectTransform>();
        Stretch(content, 18, 18, 42, 16);

        // Resize grip (bottom-right corner) — drag to resize the window.
        var grip = Panel(rt, "ResizeGrip", new Color(UITheme.Accent.r, UITheme.Accent.g, UITheme.Accent.b, 0.55f));
        var grt = grip.rectTransform;
        grt.anchorMin = grt.anchorMax = new Vector2(1, 0);
        grt.pivot = new Vector2(1, 0);
        grt.sizeDelta = new Vector2(18, 18);
        grt.anchoredPosition = Vector2.zero;
        var resize = grip.gameObject.AddComponent<ResizableWindow>();
        resize.target = rt;
        resize.minSize = new Vector2(Mathf.Min(size.x, 260f), Mathf.Min(size.y, 150f));

        // Keep the window within the screen at any resolution.
        rootGO.AddComponent<WindowFit>();

        // Open animation and "Escape closes the topmost window" (see WindowChrome).
        // The close button is invoked rather than the root hidden directly, so a window that hung extra
        // teardown on its X (PlanetViewWindow does) gets it from Escape too.
        var chrome = rootGO.AddComponent<WindowChrome>();
        chrome.closeButton = closeButtonRef;
        // The Planet View is the screen the player is working IN, not a dialog over it — and its build
        // mode spends Escape on a ladder of its own (drop the piece, clear the shape, leave demolition)
        // that does not all report back to EscapeMenu. Escape must never close it from under that.
        chrome.isMainView = title == "Planet View";

        // Dev-Mode layout watchdog: logs any clipped text / off-screen / too-small control in this window
        // with its element path, so "the button/slider/text isn't fully visible" bugs are found and fixed
        // rather than eyeballed. Read-only; does nothing outside Dev Mode. (See UISanity.)
        rootGO.AddComponent<UISanityGuard>();

        return content;
    }

    // ============================================================================================
    // Adds a VerticalLayoutGroup to a container for stacked controls — or RECONFIGURES the one that is
    // already there.
    //
    // That second half is not politeness, it is a crash fix. Unity permits exactly one LayoutGroup per
    // GameObject, and AddComponent on an object that already has one does not throw: it logs a warning
    // and returns NULL. The next line then dereferences that null, and the exception escapes into
    // whatever was building the UI.
    //
    // Which is how a duplicate layout group on ONE panel cost the entire game its interface.
    // ScrollView already puts a VerticalLayoutGroup on the content it hands back; FleetRosterPanel
    // asked for a second one to change the spacing to 3; the NullReferenceException unwound out of
    // FleetRosterPanel.Create and aborted GameBootstrap.Init halfway down — taking StartMenu,
    // EscapeMenu, GenerationMenu and the whole GameHUD with it, none of which had been created yet.
    // The symptom was a game that booted to a black hole and nothing else.
    //
    // Reusing the existing group makes the call mean what everybody calling it plainly thought it
    // meant: "this container stacks its children, with these settings."
    // ============================================================================================
    public static VerticalLayoutGroup VerticalLayout(RectTransform container, float spacing = 6f, RectOffset padding = null)
    {
        if (container == null) return null;
        // Ensure, not `??`. Ensure tests with `== null`, which is the overload that also reports a
        // destroyed component as null; `??` does not. See tools/check-unity-null.mjs.
        var v = Ensure<VerticalLayoutGroup>(container.gameObject);
        v.spacing = spacing;
        v.padding = padding ?? new RectOffset(14, 14, 10, 10);
        v.childControlWidth = true; v.childControlHeight = true;
        v.childForceExpandWidth = true; v.childForceExpandHeight = false;
        return v;
    }

    public static TMP_Text Text(Transform parent, string content, int size, Color color, TextAlignmentOptions align = TextAlignmentOptions.Left)
    {
        var go = NewUI(parent, "Text");
        var t = go.AddComponent<TextMeshProUGUI>();
        t.text = content;
        t.fontSize = size;
        t.color = color;
        t.alignment = align;
        t.richText = true;
        t.raycastTarget = false;
        // Inline resource symbols: `<sprite name="metal">` (ResourceIcons.Tag) works in every runtime text.
        ResourceIcons.Apply(t);
        return t;
    }

    public static TMP_Text Label(Transform parent, string content, int size, Color color, float height = 22f)
    {
        var t = Text(parent, content, size, color);
        StretchHorizontally(t);
        t.margin = new Vector4(4, 1, 4, 1);   // small inner text inset so it never touches the edge
        // Content-driven height (with a floor) so multi-line labels never clip inside layout groups.
        var le = t.gameObject.AddComponent<LayoutElement>();
        le.minHeight = height;
        le.flexibleWidth = 1;                 // encourage the layout group to give it the full width
        return t;
    }

    // Multi-line text whose HEIGHT is driven by its content (no fixed height -> never clipped).
    // Use inside a VerticalLayoutGroup with childControlHeight = true.
    public static TMP_Text WrapText(Transform parent, string content, int size, Color color)
    {
        var t = Text(parent, content, size, color);
        StretchHorizontally(t);
        t.margin = new Vector4(4, 1, 4, 1);
        var le = t.gameObject.AddComponent<LayoutElement>();
        le.minHeight = size + 4;             // at least one line
        le.flexibleWidth = 1;
        // No preferredHeight: the VerticalLayoutGroup will query TMP's own preferred height.
        return t;
    }

    // Anchor a text element to fill its parent's width so it can't end up center-anchored and clipped.
    static void StretchHorizontally(TMP_Text t)
    {
        var rt = t.rectTransform;
        rt.anchorMin = new Vector2(0, rt.anchorMin.y);
        rt.anchorMax = new Vector2(1, rt.anchorMax.y);
        rt.offsetMin = new Vector2(0, rt.offsetMin.y);
        rt.offsetMax = new Vector2(0, rt.offsetMax.y);
    }

    /// Get a component, adding it if it isn't there. Use this instead of `GetComponent<T>() ?? Add...`.
    ///
    /// That idiom is broken for Unity components and it has already caused one crash
    /// (MissingComponentException on a CanvasGroup during the loading finale). GetComponent can hand
    /// back a FAKE null — a live C# reference wrapping a native object that isn't there — and Unity
    /// expresses that through an overloaded `==` operator. `??` does not call operator==; it tests for
    /// real null. So the fake sails straight through, AddComponent is never reached, and the first
    /// member access on the result throws.
    ///
    /// `c == null` DOES call Unity's overload, which is why this works where `??` doesn't.
    // ============================================================================================
    // IS THE PLAYER TYPING?
    //
    // Every keyboard shortcut in this game has to ask, because the shortcuts are BARE LETTERS and
    // DIGITS — 1..9 recall squadrons, T concentrates fire, H holds position, O opens the roster, F
    // flies the camera. Name a save file "Fleet 1" without this check and the game recalls squadron 1,
    // flies the camera to it, and the player has no idea why.
    //
    // Two copies of this test already existed — one in CameraController, one in PlanetGridVisualizer —
    // and the handler that most needed it, the one that owns the digits, had none at all. So it lives
    // here now and there is one of it.
    //
    // `isFocused` rather than merely "a field is selected": a field the player has tabbed away from is
    // still `currentSelectedGameObject` in some states, and a shortcut that stayed dead afterwards
    // would be a worse bug than the one this fixes, because it would look like the key was broken.
    // ============================================================================================
    /// G6 direct control (2026-12-18): while a ground battle owns the keyboard, every hotkey that checks
    /// IsTypingInField stands down (Space no longer unpauses the galaxy, and so on).
    public static bool KeyboardCaptured;

    public static bool IsTypingInField()
    {
        if (KeyboardCaptured) return true;
        var es = EventSystem.current;
        if (es == null || es.currentSelectedGameObject == null) return false;
        var input = es.currentSelectedGameObject.GetComponent<TMP_InputField>();
        return input != null && input.isFocused;
    }

    public static T Ensure<T>(GameObject go) where T : Component
    {
        if (go == null) return null;
        var c = go.GetComponent<T>();
        return c == null ? go.AddComponent<T>() : c;
    }

    public static LayoutElement AddLayout(GameObject go, float preferredHeight, float minHeight = -1)
    {
        var le = Ensure<LayoutElement>(go);
        le.preferredHeight = preferredHeight;
        if (minHeight >= 0) le.minHeight = minHeight;
        return le;
    }

    public static UnityEngine.UI.Button Button(Transform parent, string label, Action onClick, float height = 30f)
    {
        var go = NewUI(parent, "Button");
        var img = go.AddComponent<Image>();
        img.color = UITheme.ButtonBg;
        var btn = go.AddComponent<UnityEngine.UI.Button>();
        // A button sits at its normal colour and only lights up while it is actually being pressed.
        // Hover and post-click selection deliberately do NOT tint: windows rebuild their contents as
        // the economy ticks, and a hover/selected tint restarts its fade on every rebuild, which reads
        // as a blue strobe rather than as feedback.
        var colors = btn.colors;
        colors.normalColor = UITheme.ButtonBg;
        colors.highlightedColor = UITheme.ButtonBg;
        colors.pressedColor = UITheme.ButtonActive;
        colors.selectedColor = UITheme.ButtonBg;
        colors.disabledColor = new Color(0.1f, 0.12f, 0.15f, 0.6f);
        colors.fadeDuration = 0.06f;
        btn.colors = colors;
        // No keyboard/gamepad navigation: nothing can leave a button sitting in the selected state.
        btn.navigation = new Navigation { mode = Navigation.Mode.None };

        var t = Text(go.transform, label, UITheme.BodySize, UITheme.Text, TextAlignmentOptions.Center);
        Stretch(t.rectTransform);
        btn.onClick.AddListener(() => SimpleAudio.Instance?.PlayClick());
        // Drop focus after a click so the EventSystem can't hold this button highlighted.
        btn.onClick.AddListener(() => { if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null); });
        if (onClick != null) btn.onClick.AddListener(() => onClick());
        go.AddComponent<ButtonHoverSound>();   // soft hover cue
        AddLayout(go, height);
        return btn;
    }

    /// Give a button a hover state. OPT-IN, for buttons that are built once and never rebuilt — the HUD
    /// bar, the menus, a window's X. (See Button for why rebuilt buttons must not tint on hover: a
    /// rebuilt button under a resting cursor drops its hover for a frame and the tint strobes.)
    /// `hover` defaults to UITheme.ButtonHover.
    public static void HoverTint(UnityEngine.UI.Button b, Color? hover = null)
    {
        if (b == null) return;
        var c = b.colors;
        c.highlightedColor = hover.HasValue ? hover.Value : UITheme.ButtonHover;
        c.fadeDuration = 0.08f;
        b.colors = c;
    }

    public static UnityEngine.UI.Toggle Toggle(Transform parent, string label, bool isOn, Action<bool> onChanged, float height = 28f)
    {
        var go = NewUI(parent, "Toggle");
        var toggle = go.AddComponent<UnityEngine.UI.Toggle>();
        // minHeight = preferred, so a crowded VerticalLayoutGroup cannot shrink this. A toggle is a
        // CONTROL: below about 20px it is both unclickable and too short for its own label, and a layout
        // group with no minHeight set will squeeze it to whatever is left over. 28 rather than 24 for the
        // same reason the buttons went up — a 24px row leaves a 24px box for a 16px font with no margin.
        AddLayout(go, height, height);

        var box = Panel(go.transform, "Box", UITheme.TrackBg);
        var boxRT = box.rectTransform;
        boxRT.anchorMin = new Vector2(0, 0.5f); boxRT.anchorMax = new Vector2(0, 0.5f);
        boxRT.pivot = new Vector2(0, 0.5f); boxRT.sizeDelta = new Vector2(18, 18);
        boxRT.anchoredPosition = new Vector2(2, 0);
        var check = Panel(box.transform, "Check", UITheme.Good);
        Stretch(check.rectTransform, 3, 3, 3, 3);

        var t = Text(go.transform, label, UITheme.BodySize, UITheme.Text, TextAlignmentOptions.Left);
        var trt = t.rectTransform;
        Stretch(trt, 26, 2, 0, 0);

        toggle.targetGraphic = box;
        toggle.graphic = check;
        toggle.isOn = isOn;
        toggle.onValueChanged.AddListener(_ => SimpleAudio.Instance?.PlayClick());
        if (onChanged != null) toggle.onValueChanged.AddListener(v => onChanged(v));
        return toggle;
    }

    // A labelled slider with a live value readout. Returns the Slider; updates the readout itself.
    public static UnityEngine.UI.Slider LabeledSlider(Transform parent, string label, float min, float max, float value,
                                       Action<float> onChanged, string valueFormat = "F1", float height = 44f)
    {
        var group = NewUI(parent, label + "Group");
        var grt = group.GetComponent<RectTransform>();
        AddLayout(group, height);

        var caption = Text(group.transform, label, UITheme.SmallSize, UITheme.SubText, TextAlignmentOptions.TopLeft);
        caption.margin = new Vector4(2, 0, 4, 0);
        var caprt = caption.rectTransform;
        caprt.anchorMin = new Vector2(0, 1); caprt.anchorMax = new Vector2(0.82f, 1);
        caprt.pivot = new Vector2(0, 1); caprt.sizeDelta = new Vector2(0, 16); caprt.anchoredPosition = Vector2.zero;

        var readout = Text(group.transform, value.ToString(valueFormat), UITheme.SmallSize, UITheme.Accent, TextAlignmentOptions.TopRight);
        readout.margin = new Vector4(0, 0, 2, 0);
        var readrt = readout.rectTransform;
        readrt.anchorMin = new Vector2(0.82f, 1); readrt.anchorMax = new Vector2(1, 1);
        readrt.pivot = new Vector2(1, 1); readrt.sizeDelta = new Vector2(0, 16); readrt.anchoredPosition = Vector2.zero;

        var slider = Slider(group.transform, min, max, value, v =>
        {
            readout.text = v.ToString(valueFormat);
            SimpleAudio.Instance?.PlayTick();
            onChanged?.Invoke(v);
        });
        var srt = slider.GetComponent<RectTransform>();
        srt.anchorMin = new Vector2(0, 0); srt.anchorMax = new Vector2(1, 0);
        srt.pivot = new Vector2(0.5f, 0); srt.sizeDelta = new Vector2(0, 18); srt.anchoredPosition = new Vector2(0, 2);
        return slider;
    }

    public static UnityEngine.UI.Slider Slider(Transform parent, float min, float max, float value, Action<float> onChanged)
    {
        var go = NewUI(parent, "Slider");
        // Transparent root graphic so the whole slider area reliably receives drags.
        var rootImg = go.AddComponent<Image>();
        rootImg.color = new Color(0, 0, 0, 0);
        var slider = go.AddComponent<UnityEngine.UI.Slider>();

        var bg = Panel(go.transform, "Background", UITheme.TrackBg);
        var bgRT = bg.rectTransform;
        bgRT.anchorMin = new Vector2(0, 0.35f); bgRT.anchorMax = new Vector2(1, 0.65f);
        bgRT.offsetMin = Vector2.zero; bgRT.offsetMax = Vector2.zero;

        var fillArea = NewUI(go.transform, "Fill Area").GetComponent<RectTransform>();
        fillArea.anchorMin = new Vector2(0, 0.35f); fillArea.anchorMax = new Vector2(1, 0.65f);
        fillArea.offsetMin = new Vector2(5, 0); fillArea.offsetMax = new Vector2(-15, 0);
        var fill = Panel(fillArea, "Fill", UITheme.Accent);
        var fillRT = fill.rectTransform;
        fillRT.anchorMin = new Vector2(0, 0); fillRT.anchorMax = new Vector2(1, 1);
        fillRT.sizeDelta = new Vector2(10, 0);

        var handleArea = NewUI(go.transform, "Handle Slide Area").GetComponent<RectTransform>();
        handleArea.anchorMin = new Vector2(0, 0); handleArea.anchorMax = new Vector2(1, 1);
        handleArea.offsetMin = new Vector2(10, 0); handleArea.offsetMax = new Vector2(-10, 0);
        var handle = Panel(handleArea, "Handle", new Color(0.6f, 0.85f, 1f));
        var handleRT = handle.rectTransform;
        handleRT.sizeDelta = new Vector2(16, 0);
        handleRT.anchorMin = new Vector2(0, 0); handleRT.anchorMax = new Vector2(0, 1);

        slider.fillRect = fillRT;
        slider.handleRect = handleRT;
        slider.targetGraphic = handle;
        slider.direction = UnityEngine.UI.Slider.Direction.LeftToRight;
        // No keyboard navigation, so WASD/arrow panning never changes a slider (e.g. the time slider).
        slider.navigation = new Navigation { mode = Navigation.Mode.None };
        slider.minValue = min; slider.maxValue = max; slider.value = value;
        if (onChanged != null) slider.onValueChanged.AddListener(v => onChanged(v));
        return slider;
    }

    public static TMP_InputField InputField(Transform parent, string placeholder, string initial = "", float height = 30f)
    {
        var go = NewUI(parent, "InputField");
        var bg = go.AddComponent<Image>();
        bg.color = UITheme.TrackBg;
        var input = go.AddComponent<TMP_InputField>();
        AddLayout(go, height);

        var area = NewUI(go.transform, "Text Area").GetComponent<RectTransform>();
        Stretch(area, 8, 8, 4, 4);
        area.gameObject.AddComponent<RectMask2D>();

        var ph = Text(area, placeholder, UITheme.BodySize, UITheme.SubText, TextAlignmentOptions.Left);
        Stretch(ph.rectTransform);
        ph.fontStyle = FontStyles.Italic;

        var txt = Text(area, "", UITheme.BodySize, UITheme.Text, TextAlignmentOptions.Left);
        Stretch(txt.rectTransform);

        input.textViewport = area;
        input.textComponent = txt;
        input.placeholder = ph;
        input.text = initial;
        input.lineType = TMP_InputField.LineType.SingleLine;
        return input;
    }

    // Vertical scroll view. Returns the ScrollRect; out param is the content to fill.
    public static ScrollRect ScrollView(Transform parent, out RectTransform content)
    {
        var go = NewUI(parent, "ScrollView");
        Stretch(go.GetComponent<RectTransform>()); // fill parent (else it collapses to zero size)
        var img = go.AddComponent<Image>();
        img.color = new Color(0, 0, 0, 0.15f);
        var scroll = go.AddComponent<ScrollRect>();
        scroll.horizontal = false; scroll.vertical = true;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        scroll.scrollSensitivity = 20f;

        var viewport = NewUI(go.transform, "Viewport").GetComponent<RectTransform>();
        Stretch(viewport);
        var vpImg = viewport.gameObject.AddComponent<Image>();
        vpImg.color = new Color(1, 1, 1, 0.02f);
        viewport.gameObject.AddComponent<RectMask2D>();

        content = NewUI(viewport, "Content").GetComponent<RectTransform>();
        content.anchorMin = new Vector2(0, 1); content.anchorMax = new Vector2(1, 1);
        content.pivot = new Vector2(0.5f, 1); content.anchoredPosition = Vector2.zero;
        // Force the content to be EXACTLY the viewport width (left/right offsets = 0). Without this a
        // nonzero default horizontal offset makes the content wider than the viewport and centred, so
        // left-aligned rows spill off the left edge and get clipped — the root cause of the text-cutoff
        // seen across scrolling menus (Fleet, New Game, Settings, Species, Save/Load, etc.).
        content.offsetMin = new Vector2(0f, content.offsetMin.y);
        content.offsetMax = new Vector2(0f, content.offsetMax.y);
        var fitter = content.gameObject.AddComponent<ContentSizeFitter>();
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        var vlg = content.gameObject.AddComponent<VerticalLayoutGroup>();
        vlg.spacing = 6; vlg.padding = new RectOffset(14, 14, 10, 10);
        vlg.childControlWidth = true; vlg.childControlHeight = true;
        vlg.childForceExpandWidth = true; vlg.childForceExpandHeight = false;

        scroll.viewport = viewport;
        scroll.content = content;
        return scroll;
    }

    /// Attach a hover tooltip to any UI object.
    ///
    /// Its own component rather than the Button's own handlers, because the main use is explaining a
    /// DISABLED control — and a Button with interactable=false stops running its own pointer callbacks.
    /// The raycast still lands, so a separate handler still hears it. A control that's greyed out and
    /// won't say why is the exact thing this is for.
    public static void Tooltip(GameObject go, string text)
    {
        if (go == null) return;
        var t = Ensure<HoverTip>(go);
        t.text = text;
    }
}

/// See UIFactory.Tooltip.
public class HoverTip : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    public string text;
    bool showing;

    public void OnPointerEnter(PointerEventData e)
    {
        if (string.IsNullOrEmpty(text)) return;
        TooltipManager.Instance.ShowAtCursorDelayed(text);
        showing = true;
    }

    public void OnPointerExit(PointerEventData e)
    {
        if (!showing) return;
        showing = false;
        TooltipManager.Instance.Hide();
    }

    // A control hidden or rebuilt under the cursor gets no pointer-exit, and its tip would hang on screen
    // until something else happened to hide it.
    void OnDisable()
    {
        if (!showing) return;
        showing = false;
        TooltipManager.HideIfAlive();
    }
}

/// A hover tip whose text is computed when shown (live numbers), with an optional click action.
/// HoverTip's text is fixed at build time; the HUD's research breakdown changes every second.
public class LiveHoverTip : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerClickHandler
{
    public System.Func<string> text;
    public System.Action onClick;
    bool hovered;
    float nextRefresh;

    public void OnPointerEnter(PointerEventData e)
    {
        hovered = true;
        nextRefresh = Time.unscaledTime + 0.5f;
        string s = text != null ? text() : null;
        if (!string.IsNullOrEmpty(s)) TooltipManager.Instance.ShowAtCursorDelayed(s);
    }

    public void OnPointerExit(PointerEventData e)
    {
        if (!hovered) return;
        hovered = false;
        TooltipManager.Instance.Hide();
    }

    public void OnPointerClick(PointerEventData e) { onClick?.Invoke(); }

    // The numbers are live, so keep them live while the tip is up — twice a second, not every frame.
    void Update()
    {
        if (!hovered || text == null || Time.unscaledTime < nextRefresh) return;
        nextRefresh = Time.unscaledTime + 0.5f;
        var tm = TooltipManager.Instance;
        if (!tm.IsShowing) return;
        string s = text();
        if (!string.IsNullOrEmpty(s)) tm.ShowAtCursor(s);
    }

    void OnDisable()
    {
        if (!hovered) return;
        hovered = false;
        TooltipManager.HideIfAlive();
    }
}

// ============================================================================================
// WINDOW CHROME — the behaviour every UIFactory.Window shares.
//
//  * OPENING: a quick fade-and-settle (0.14s, unscaled, so it runs while paused) instead of a pop. Only
//    the root's CanvasGroup alpha and localScale move; activeSelf is untouched, so every `IsOpen` and
//    `root.activeSelf` test in the game reads exactly as before. A window hidden and re-shown within a
//    quarter-second (a refresh that toggles it) does not replay the animation, or it would flicker.
//  * ESCAPE: EscapeMenu asks Topmost() for the most recently opened or touched window with an X and
//    closes that before it will open the pause menu. "Most recent" stands in for "on top": it is what
//    the player last looked at, and it does not depend on which canvas or holder a window was built in.
// ============================================================================================
public class WindowChrome : MonoBehaviour
{
    public UnityEngine.UI.Button closeButton;   // null: the window has no X, and Escape leaves it alone
    public bool isMainView;                     // see UIFactory.Window
    public float focusTime;

    static readonly System.Collections.Generic.List<WindowChrome> all = new System.Collections.Generic.List<WindowChrome>();

    const float Duration = 0.14f;
    const float StartScale = 0.965f;

    CanvasGroup group;
    float anim = 1f;
    float hiddenAt = -10f;

    void Awake() { all.Add(this); }
    void OnDestroy() { all.Remove(this); }

    void OnEnable()
    {
        focusTime = Time.unscaledTime;
        if (Time.unscaledTime - hiddenAt < 0.25f) { Finish(); return; }
        if (group == null) group = UIFactory.Ensure<CanvasGroup>(gameObject);
        anim = 0f;
        Apply(0f);
    }

    void OnDisable()
    {
        hiddenAt = Time.unscaledTime;
        Finish();
    }

    void Update()
    {
        if (anim >= 1f) return;
        anim = Mathf.Min(1f, anim + Time.unscaledDeltaTime / Duration);
        float k = 1f - (1f - anim) * (1f - anim) * (1f - anim);   // ease-out cubic
        Apply(k);
    }

    void Apply(float k)
    {
        if (group != null) group.alpha = k;
        // The main view fades but does not scale: it is screen-sized, and its map converts cursor
        // positions to cells — it should never be measured mid-settle.
        float sc = isMainView ? 1f : Mathf.LerpUnclamped(StartScale, 1f, k);
        transform.localScale = new Vector3(sc, sc, 1f);
    }

    void Finish()
    {
        anim = 1f;
        if (group != null) group.alpha = 1f;
        transform.localScale = Vector3.one;
    }

    public void Focus() { focusTime = Time.unscaledTime; }

    // NOT an IPointerDownHandler, deliberately. A press-handler on the window root would catch every press
    // that bubbles up from inside the window, and uGUI then hands the CLICK only to the object that took
    // the press — so any child that listens for clicks without also taking presses (map tiles, tree
    // nodes, LiveHoverTip) would stop receiving clicks. Bring-to-front stays on the title bar.

    /// Can Escape close this window right now?
    bool Closable => closeButton != null && !isMainView && gameObject.activeInHierarchy
                     && closeButton.gameObject.activeInHierarchy && closeButton.interactable;

    /// The most recently opened / touched window that Escape may close, among those focused AFTER
    /// `since` (pass float.NegativeInfinity for any). Null if there is none.
    public static WindowChrome Topmost(float since)
    {
        WindowChrome best = null;
        for (int i = 0; i < all.Count; i++)
        {
            var w = all[i];
            if (w == null || !w.Closable || w.focusTime < since) continue;
            if (best == null || w.focusTime >= best.focusTime) best = w;
        }
        return best;
    }

    /// Close it the way its own X does — every listener on that button runs.
    public void CloseViaButton()
    {
        if (closeButton != null) closeButton.onClick.Invoke();
        else gameObject.SetActive(false);
    }
}
