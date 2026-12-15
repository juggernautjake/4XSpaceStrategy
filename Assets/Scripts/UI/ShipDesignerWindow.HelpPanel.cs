using TMPro;
using UnityEngine;
using UnityEngine.UI;

// ============================================================================================
// SHIP DESIGNER — CONTROLS PANEL AND HINT STRIP (2026-12-14 designer browser)
//
// Two walls of small help text sat on the build view: a paragraph of camera / key help at its top (l3Help,
// ShipDesignerWindow.Lattice.cs) and a paragraph of painting rules under it (hintText, set by RefreshTools).
// They are replaced by:
//
//   * a ONE-LINE HINT STRIP under the build view that says what matters right now: the tool, what a click on
//     the hovered cell would do (PaintVerdict) or why it can't, what Ctrl+click / R would do over a placed part,
//     the stroke in progress, the search box, View 3D;
//   * a "?" button at its left that opens the CONTROLS panel: every key and rule, grouped Build / Camera /
//     Mirror / Pieces, the current tool's full text (RefreshTools still writes it, into toolHelpText), the
//     old build-view line verbatim under "Quick reference" (so anything added to l3Help later still shows),
//     and the "part cards in the build view" switch. Nothing was dropped; it is organised.
//
// The camera code is untouched: the Camera group only LISTS its keys (CameraKeys.cs, FlyCam.cs, View3D.cs).
// l3Help is still built by Lattice.cs; TickDesignerBrowser hides it (one line here instead of an edit to the
// camera agent's file).
// ============================================================================================
public partial class ShipDesignerWindow
{
    RectTransform ctlPanel;
    UnityEngine.UI.Button ctlButton, ctlCardsButton;
    TMP_Text ctlToolText, ctlRefText, ctlRefLabel;
    bool ctlRefOpen;
    /// The current tool's full help (RefreshTools writes it; it used to be the paragraph under the build view).
    string toolHelpText = "";
    float ctlHintAt;

    // ---- hooks ---------------------------------------------------------------------------------------
    /// Build(): the hint strip (hintText) with its "?" button, under the build view, and the Controls panel.
    void BuildHintStrip(RectTransform content)
    {
        ctlButton = UIFactory.Button(content, "?", ToggleControls, 22);
        var brt = ctlButton.GetComponent<RectTransform>();
        brt.anchorMin = brt.anchorMax = new Vector2(0.215f, 0f); brt.pivot = new Vector2(0f, 0f);
        brt.sizeDelta = new Vector2(84f, 22f); brt.anchoredPosition = new Vector2(0f, 27f);
        var bt = ctlButton.GetComponentInChildren<TMP_Text>();
        bt.text = "<b>?</b> Controls"; bt.fontSize = UITheme.SmallSize;
        UIFactory.Tooltip(ctlButton.gameObject, "Every key, mouse action and building rule, grouped: Build, Camera, Mirror, Pieces.");

        hintText = UIFactory.Text(content, "", UITheme.SmallSize, UITheme.SubText, TextAlignmentOptions.Left);
        hintText.textWrappingMode = TextWrappingModes.NoWrap; hintText.overflowMode = TextOverflowModes.Ellipsis;
        var hrt = hintText.rectTransform;
        hrt.anchorMin = new Vector2(0.215f, 0f); hrt.anchorMax = new Vector2(0.70f, 0f); hrt.pivot = new Vector2(0.5f, 0f);
        hrt.offsetMin = new Vector2(90f, 27f); hrt.offsetMax = new Vector2(0f, 49f);
        BuildControlsPanel(content);
    }

    /// Every frame from Update (after TickLattice): the browser's keys, the info card, the hint strip.
    void TickDesignerBrowser()
    {
        if (l3Help != null && l3Help.gameObject.activeSelf) l3Help.gameObject.SetActive(false);   // its text lives in the Controls panel now
        TickBrowserKeys();
        TickInfoCard();
        if (Time.unscaledTime >= ctlHintAt)
        {
            ctlHintAt = Time.unscaledTime + 0.1f;
            string h = ContextHint();
            if (hintText != null && hintText.text != h) hintText.text = h;
        }
    }

    // ---- the hint strip ------------------------------------------------------------------------------
    string SliceName()
    {
        if (!l3On || sliceAxis == SliceAxis.Z) return $"layer {layerZ:+0;-0;0}";
        return sliceAxis == SliceAxis.X ? $"the frame at x {sliceX + 1}" : $"the profile at y {sliceY + 1}";
    }

    /// One line: what the pointer / tool does right now.
    string ContextHint()
    {
        const string HintTag = "<color=#57C7FF><b>{0}</b></color>  ";
        if (pbSearch != null && pbSearch.isFocused)
            return string.Format(HintTag, "SEARCH") + "Type to filter the parts list (names, categories, \"shield\", \"missile\", \"power\"...) · Esc clears it";
        if (v3On)
            return string.Format(HintTag, "VIEW 3D") + "Drag or W A S D orbit · Q E / wheel zoom · Home resets · C views · G fly · double-click resets · Esc or V back to Design";
        var sel = ShipComponents.Get(selectedComponent);
        string selName = sel != null ? sel.name : "the selected part";
        if (icRowHoverId != null)
        {
            var hc = ShipComponents.Get(icRowHoverId);
            if (hc != null) return string.Format(HintTag, "PARTS") + $"{hc.name}: click to paint with it · ★ to favourite it · Pin keeps its card open";
        }
        switch (stroke)
        {
            case Stroke.Paint: return string.Format(HintTag, "PAINT") + $"Painting {selName} — release to finish{(AnyMirror ? "; the mirror copies follow" : "")}";
            case Stroke.Erase: return string.Format(HintTag, "ERASE") + "Erasing — release to finish";
            case Stroke.MovePrimary: return string.Format(HintTag, "MOVE") + "Release on another cell of the same system to move its main tile there";
        }
        if (!paintMode)
            return string.Format(HintTag, "MOVE") + "Drag a system's main tile (turret, nozzle, core) onto another tile of the same system · right-drag erases · ? Controls lists every key";
        if (working != null && IsCell(hover) && working.InGrid(hover.x, hover.y, hover.z))
        {
            var part = working.At(hover.x, hover.y, hover.z);
            if (part != null)
            {
                var pc = ShipComponents.Get(part.id);
                string pn = pc != null ? pc.name : part.id;
                if (part.id == selectedComponent)
                    return string.Format(HintTag, "PAINT") + $"Drag from here to grow this {pn} system · right-drag erases · R / Shift+R turn it";
                return string.Format(HintTag, "PAINT") + $"{pn}: Ctrl+click picks it up · right-drag erases · R / Shift+R turn it · drag here starts a new {selName}";
            }
            if (sel != null)
                return PaintVerdict(hover, out string why)
                    ? string.Format(HintTag, "PAINT") + $"<color=#4DFF6E>Click to paint {selName} here</color> (a new system) · drag to make it bigger"
                    : string.Format(HintTag, "PAINT") + $"<color=#FF8A80>Can't paint {selName} here: {why}</color>";
        }
        return string.Format(HintTag, "PAINT") + $"Left-drag paints {selName} on {SliceName()} · right-drag erases · Ctrl+click picks up a part · ? Controls lists every key";
    }

    // ---- the Controls panel --------------------------------------------------------------------------
    void ToggleControls()
    {
        if (ctlPanel == null) return;
        bool show = !ctlPanel.gameObject.activeSelf;
        ctlPanel.gameObject.SetActive(show);
        if (show) { ctlPanel.SetAsLastSibling(); RefreshControlsText(); }
        if (ctlButton != null) ctlButton.GetComponent<Image>().color = show ? UITheme.ButtonActive : UITheme.ButtonBg;
    }

    /// RefreshTools: the current tool's paragraph, and the quick reference (the old build-view line).
    void RefreshControlsText()
    {
        if (ctlToolText != null) ctlToolText.text = string.IsNullOrEmpty(toolHelpText) ? "" : "<color=#57C7FF><b>Current tool</b></color>\n" + toolHelpText;
        if (ctlRefText != null) ctlRefText.text = l3Help != null ? l3Help.text : "";
        if (ctlRefLabel != null) ctlRefLabel.text = $"{(ctlRefOpen ? "▼" : "▶")}  Quick reference <color=#9FB4C8><size=10>(the one-line summary that used to sit on the build view)</size></color>";
        if (ctlRefText != null) ctlRefText.gameObject.SetActive(ctlRefOpen);
        if (ctlCardsButton != null)
        {
            ctlCardsButton.GetComponentInChildren<TMP_Text>().text = $"Part cards in the build view: <b>{(icBuildCards ? "On" : "Off")}</b>";
            ctlCardsButton.GetComponent<Image>().color = icBuildCards ? UITheme.ButtonActive : UITheme.ButtonBg;
        }
    }

    void BuildControlsPanel(RectTransform content)
    {
        var go = UIFactory.NewUI(content, "ControlsPanel");
        ctlPanel = go.GetComponent<RectTransform>();
        ctlPanel.anchorMin = new Vector2(0.215f, 0f); ctlPanel.anchorMax = new Vector2(0.70f, 0.72f);
        ctlPanel.offsetMin = new Vector2(4f, 52f); ctlPanel.offsetMax = new Vector2(-4f, 0f);
        var bg = go.AddComponent<Image>();
        bg.color = new Color(0.035f, 0.055f, 0.09f, 0.97f);
        var ol = go.AddComponent<Outline>();
        ol.effectColor = UITheme.AccentDim; ol.effectDistance = new Vector2(1f, -1f);

        // Header: title, the build-view card switch, close.
        var head = UIFactory.NewUI(ctlPanel, "Head").GetComponent<RectTransform>();
        head.anchorMin = new Vector2(0f, 1f); head.anchorMax = new Vector2(1f, 1f); head.pivot = new Vector2(0.5f, 1f);
        head.sizeDelta = new Vector2(-12f, 26f); head.anchoredPosition = new Vector2(0f, -6f);
        var hl = head.gameObject.AddComponent<HorizontalLayoutGroup>();
        hl.spacing = 6; hl.childControlWidth = true; hl.childControlHeight = true; hl.childForceExpandWidth = false; hl.childForceExpandHeight = true;
        var title = UIFactory.Text(head, "<b>CONTROLS</b>  <color=#9FB4C8><size=11>keys, mouse and building rules</size></color>", UITheme.HeaderSize, UITheme.Accent, TextAlignmentOptions.Left);
        Flex(title.gameObject);
        ctlCardsButton = Btn(head, "", () => { SetBuildViewCards(!icBuildCards); RefreshControlsText(); }, 230f);
        UIFactory.Tooltip(ctlCardsButton.gameObject, "Show a part's info card when you rest the pointer on a placed piece in the build view (the parts list always shows them).");
        Btn(head, "X", ToggleControls, 28f);

        var body = UIFactory.NewUI(ctlPanel, "Body").GetComponent<RectTransform>();
        body.anchorMin = Vector2.zero; body.anchorMax = Vector2.one;
        body.offsetMin = new Vector2(4f, 4f); body.offsetMax = new Vector2(-4f, -36f);
        UIFactory.ScrollView(body, out RectTransform col);
        var vl = col.GetComponent<VerticalLayoutGroup>();
        vl.spacing = 6; vl.padding = new RectOffset(10, 10, 6, 10);

        ctlToolText = UIFactory.WrapText(col, "", UITheme.SmallSize + 1, UITheme.Text);

        // Two columns: Build + Pieces | Camera + Mirror.
        var row = UIFactory.NewUI(col, "Groups");
        var rh = row.AddComponent<HorizontalLayoutGroup>();
        rh.spacing = 16; rh.childControlWidth = true; rh.childControlHeight = true; rh.childForceExpandWidth = true; rh.childForceExpandHeight = false;
        var left = CtlColumn(row.transform);
        var right = CtlColumn(row.transform);
        CtlGroup(left, "Build", BuildHelp);
        CtlGroup(left, "Pieces", PiecesHelp);
        CtlGroup(right, "Camera", CameraHelp);
        CtlGroup(right, "Mirror", MirrorHelp);

        var refBtn = UIFactory.Button(col, "", () => { ctlRefOpen = !ctlRefOpen; RefreshControlsText(); }, 22);
        ctlRefLabel = refBtn.GetComponentInChildren<TMP_Text>();
        ctlRefLabel.fontSize = UITheme.SmallSize; ctlRefLabel.alignment = TextAlignmentOptions.Left; ctlRefLabel.margin = new Vector4(8, 0, 4, 0);
        refBtn.GetComponent<Image>().color = UITheme.HeaderBg;
        ctlRefText = UIFactory.WrapText(col, "", UITheme.SmallSize, UITheme.SubText);

        RefreshControlsText();
        go.SetActive(false);
    }

    static RectTransform CtlColumn(Transform parent)
    {
        var c = UIFactory.NewUI(parent, "Column").GetComponent<RectTransform>();
        UIFactory.VerticalLayout(c, 4, new RectOffset(0, 0, 0, 0));
        // Equal widths: without a preferred width of its own each column would ask for its text's unwrapped width.
        var le = c.gameObject.AddComponent<LayoutElement>();
        le.minWidth = 120f; le.preferredWidth = 120f; le.flexibleWidth = 1f;
        return c;
    }

    static void CtlGroup(RectTransform col, string title, string text)
    {
        UIFactory.Label(col, $"<b>{title.ToUpperInvariant()}</b>", UITheme.BodySize, UITheme.Accent, 20);
        UIFactory.WrapText(col, text, UITheme.SmallSize + 1, UITheme.Text);
    }

    // The groups. Key column, then what it does (<pos> keeps the second column aligned).
    const string CtlK = "<color=#FFD27A><b>", CtlE = "</b></color><pos=36%>";

    static readonly string BuildHelp =
        CtlK + "Left-drag" + CtlE + "paint the selected part on the active slice. From an empty cell: a NEW system (its first cell is the main tile: turret, nozzle, core); from inside one: grow it\n" +
        CtlK + "Right-drag" + CtlE + "erase\n" +
        CtlK + "Ctrl+click" + CtlE + "pick up a placed tile's part as your brush\n" +
        CtlK + "Move tool" + CtlE + "drag a system's main tile onto another tile of the same system\n" +
        CtlK + "Ctrl+Z, Ctrl+Y" + CtlE + "undo / redo (also Ctrl+Shift+Z): every edit, turn, flip, shape and bevel\n" +
        CtlK + "Arrow keys" + CtlE + "nudge the whole design one cell; Center recentres it\n" +
        CtlK + "PageUp / PageDown" + CtlE + "step the active slice; with Shift, move the ship a layer\n" +
        CtlK + "Slice bar Z / X / Y" + CtlE + "build in horizontal layers / upright frames across the ship / profiles along the keel\n" +
        CtlK + "Plan" + CtlE + "the active layer top-down, with the tile art (middle-drag pans, wheel zooms)\n" +
        CtlK + "V / View 3D" + CtlE + "the ship this layout builds, live (Escape returns to Design)\n" +
        "<color=#9FB4C8><b>Rules</b></color>\n" +
        "• The ship is what you paint, and it must be one piece (cut-off cells show amber; enclosed empty pockets are shaded).\n" +
        "• Weapons, point defence and drives must touch open space directly — armour can't cover a muzzle. Reactors, shields and bridges may be buried.\n" +
        "• Every ship but a fighter or bomber squadron needs a Control Room (Control).\n" +
        "• Armour and Hull Frame use no interior space but add mass. The bar under the build view is the interior space used / the hull's budget.";

    static readonly string CameraHelp =
        "<color=#9FB4C8>The 3D build view and View 3D share these keys.</color>\n" +
        CtlK + "W / S" + CtlE + "tilt over the top / round underneath\n" +
        CtlK + "A / D" + CtlE + "orbit left / right\n" +
        CtlK + "Q / E, wheel" + CtlE + "zoom out / in (also - / + and the numpad - / +)\n" +
        CtlK + "Shift+W A S D" + CtlE + "slide the view (also Shift+middle-drag)\n" +
        CtlK + "Middle-drag" + CtlE + "orbit (View 3D: any drag)\n" +
        CtlK + "F" + CtlE + "frame the piece under the cursor\n" +
        CtlK + "Home, ⌂ Home" + CtlE + "reset: the whole ship from the three-quarter angle (also leaves fly mode)\n" +
        CtlK + "C" + CtlE + "cycle three-quarter / top / bow / starboard side\n" +
        CtlK + "Numpad 7 1 3" + CtlE + "top / bow / side; with Ctrl the far side; numpad 5 three-quarter\n" +
        CtlK + "G" + CtlE + "fly mode: W A S D fly, E / Q rise / sink, middle-drag looks, Shift fast, wheel dollies; you can keep building\n" +
        CtlK + "View, Fit" + CtlE + "back to the three-quarter view / frame the ship\n" +
        CtlK + "Double-click" + CtlE + "(View 3D) reset the view";

    static readonly string MirrorHelp =
        CtlK + "Mirror, slice bar Y" + CtlE + "port-starboard: the green plane along the keel\n" +
        CtlK + "Slice bar X" + CtlE + "fore-aft: the red plane across the ship\n" +
        CtlK + "Slice bar Z" + CtlE + "dorsal-ventral: the blue horizontal plane\n" +
        "• Any combination: a stroke is copied to every reflection, and stays on the side of each plane it started on.\n" +
        "• A plane comes on through the middle of the ship. Drag one of its corner tabs in the 3D view to move it (half a cell a step).";

    static readonly string PiecesHelp =
        CtlK + "R / Shift+R" + CtlE + "turn the piece under the cursor (yaw / pitch; a gun: its facing ±90°), else the brush — the see-through preview shows it\n" +
        // 2026-12-15: the piece keys that were missing from this list (Shapes.cs L5ShapeKeys, Orient.cs).
        CtlK + "Alt+R" + CtlE + "roll the piece under the cursor (else the brush); also the Roll button\n" +
        CtlK + "M" + CtlE + "flip: the piece's true mirror image (else the brush's); also the Flip button\n" +
        CtlK + "[ / ]" + CtlE + "previous / next plate shape (armour and frame brushes)\n" +
        CtlK + "K" + CtlE + "auto-orient on / off: new shaped plates and systems turn to fit the hull surface\n" +
        CtlK + "Red preview" + CtlE + "a click there would be refused: the line under the view says why\n" +
        CtlK + "Shift+wheel" + CtlE + "(3D) turn the weapon under the cursor\n" +
        CtlK + "Wheel on a weapon" + CtlE + "(Plan) turn its arc 45° a notch\n" +
        CtlK + "Arcs" + CtlE + "show every firing arc (hover one to see just its own)\n" +
        CtlK + "Fwd" + CtlE + "the forward arrow: it points at the bow\n" +
        CtlK + "Shape row" + CtlE + "plate shapes for armour (cube, slope, half, corner...)\n" +
        CtlK + "Parts list" + CtlE + "type to search (Esc clears), ★ favourites, Sort, hover a part for its card\n" +
        "• Drives: only drives pushing astern add thrust; sideways or vertical ones are manoeuvring thrusters (evasion ×1.5).";
}
