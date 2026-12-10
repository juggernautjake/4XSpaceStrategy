using UnityEngine;
using UnityEngine.UI;
using TMPro;

// ============================================================================================
// NEW GAME — "EMPIRE COLOURS & MARK" BLOCK  (2026-12-10, replaces CivIdentityPanel on the New Game screen)
//
// Sits to the right of the Species list. Layout, top to bottom:
//
//   EMPIRE COLOURS & MARK
//   [ crest 84 ]  [Primary ]  [Secondary]   <mark name + note>
//                 [ swatch ]  [ swatch  ]
//                  Cobalt       Gold
//   Choose a mark
//   [m][m][m][m][m]
//   [m][m][m][m][m]
//
// The two swatches show the CURRENT colours. Clicking one slides a palette drawer out to its RIGHT
// (a RectMask2D clip with the panel easing in from behind the swatch's edge, unscaled time). Picking a
// colour sets that slot, repaints the crest and every mark preview, and closes the drawer. Clicking the
// other swatch switches the drawer to that slot; clicking anywhere else, or Escape, closes it.
//
// ESCAPE: the drawer carries its own WindowChrome with an X. EscapeMenu closes the most recently opened
// WindowChrome first, and the drawer is always opened after the New Game window, so Escape closes the
// drawer and leaves the menu up — no change to EscapeMenu needed.
//
// The drawer is parented to the New Game WINDOW ROOT (not the scroll content), so the scroll view's
// RectMask2D never clips it and it draws above every block; it is clamped to the canvas.
// The palette itself is CivLivery.Palette, the same fixed set CivIdentityPanel offered (see there for
// why it is a fixed palette rather than a wheel).
// ============================================================================================
public class NewGameIdentityBlock : MonoBehaviour
{
    const float CrestSize = 84f, SwatchGroupW = 66f, SwatchBox = 44f, MarkCell = 42f;
    const int MarkColumns = 5;
    const float ChipSize = 30f, ChipGap = 6f, PopupPad = 10f, PopupHeader = 22f, PopupGap = 8f;
    const int PopupColumns = 6;
    const float SlideTime = 0.16f, ScreenMargin = 8f;

    System.Action onChanged;
    RectTransform windowRoot;

    RawImage crest;
    TMP_Text markNote;
    RawImage[] markImages;
    Outline[] markFrames;

    RectTransform primaryBox, secondaryBox;
    Image primaryFill, secondaryFill;
    Image primaryFrame, secondaryFrame;
    TMP_Text primaryName, secondaryName;

    RectTransform popup;        // the clip (RectMask2D) — positioned beside the swatch
    RectTransform popupPanel;   // slides inside the clip
    TMP_Text popupTitle;
    Outline[] chipFrames;
    float popupW, popupH;
    int slot = -1;              // 0 primary, 1 secondary, -1 closed
    float slideT = 1f;

    Canvas canvas;
    readonly Vector3[] corners = new Vector3[4];

    /// Build the block as a layout column inside `parent` (a HorizontalLayoutGroup row). `windowRoot` is
    /// the New Game window's root, which hosts the colour drawer.
    public static NewGameIdentityBlock Build(Transform parent, RectTransform windowRoot, System.Action onChanged)
    {
        var go = UIFactory.NewUI(parent, "IdentityColumn");
        var v = go.AddComponent<VerticalLayoutGroup>();
        v.spacing = 6; v.padding = new RectOffset(0, 0, 0, 0);
        v.childControlWidth = true; v.childControlHeight = true;
        v.childForceExpandWidth = true; v.childForceExpandHeight = false;
        v.childAlignment = TextAnchor.UpperLeft;
        var le = go.AddComponent<LayoutElement>();
        le.minWidth = 360f; le.flexibleWidth = 1f;

        var block = go.AddComponent<NewGameIdentityBlock>();
        block.onChanged = onChanged;
        block.windowRoot = windowRoot;
        block.BuildContents(go.transform);
        block.BuildPopup();

        // Same seeding as CivIdentityPanel: the player has opened the screen, so they own the choice from
        // here on and the swatches show colours that are actually applied.
        CivLivery.Set(CivLivery.Primary, CivLivery.Secondary);
        block.Refresh();
        return block;
    }

    // ---- build ----------------------------------------------------------------------------------

    void BuildContents(Transform col)
    {
        UIFactory.Label(col, "EMPIRE COLOURS & MARK", UITheme.SmallSize, UITheme.Accent, 16);

        // Crest + the two swatches + the mark's name, one row.
        var rowGo = UIFactory.NewUI(col, "CrestRow");
        var h = rowGo.AddComponent<HorizontalLayoutGroup>();
        h.spacing = 12; h.childAlignment = TextAnchor.MiddleLeft;
        h.childControlWidth = true; h.childControlHeight = true;
        h.childForceExpandWidth = false; h.childForceExpandHeight = false;
        UIFactory.AddLayout(rowGo, CrestSize, CrestSize);

        var plate = UIFactory.Panel(rowGo.transform, "CrestPlate", UITheme.RowBg);
        plate.raycastTarget = true;
        Fixed(plate.gameObject, CrestSize, CrestSize);
        var crestGo = UIFactory.NewUI(plate.transform, "Crest");
        crest = crestGo.AddComponent<RawImage>();
        crest.raycastTarget = false;
        UIFactory.Stretch(crestGo.GetComponent<RectTransform>(), 4, 4, 4, 4);
        UIFactory.Tooltip(plate.gameObject, "Your empire's mark, in your colours. It flies on your ships and " +
                                            "flags the worlds you hold.");

        BuildSwatch(rowGo.transform, 0, "Primary", out primaryBox, out primaryFrame, out primaryFill, out primaryName);
        BuildSwatch(rowGo.transform, 1, "Secondary", out secondaryBox, out secondaryFrame, out secondaryFill, out secondaryName);

        markNote = UIFactory.Text(rowGo.transform, "", UITheme.SmallSize, UITheme.Text, TextAlignmentOptions.MidlineLeft);
        var nle = markNote.gameObject.AddComponent<LayoutElement>();
        nle.minWidth = 80f; nle.flexibleWidth = 1f; nle.preferredHeight = CrestSize;

        // The other marks, below.
        UIFactory.Label(col, "Choose a mark", UITheme.SmallSize, UITheme.SubText, 15);
        var gridGo = UIFactory.NewUI(col, "MarkGrid");
        var g = gridGo.AddComponent<GridLayoutGroup>();
        g.cellSize = new Vector2(MarkCell, MarkCell);
        g.spacing = new Vector2(6, 6);
        g.startCorner = GridLayoutGroup.Corner.UpperLeft;
        g.childAlignment = TextAnchor.UpperLeft;
        g.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
        g.constraintCount = MarkColumns;
        int n = CivEmblem.Symbols.Length;
        int rows = (n + MarkColumns - 1) / MarkColumns;
        UIFactory.AddLayout(gridGo, rows * (MarkCell + 6f), rows * (MarkCell + 6f));

        markImages = new RawImage[n];
        markFrames = new Outline[n];
        for (int i = 0; i < n; i++)
        {
            int idx = i;
            string symName = CivEmblem.Symbols[i];
            var cell = UIFactory.Button(gridGo.transform, "", () =>
            {
                CivEmblem.SetSymbol(idx);
                Refresh();
                if (onChanged != null) onChanged();
            }, MarkCell);
            cell.gameObject.name = "Mark_" + symName;
            PaintButton(cell, new Color(UITheme.RowBg.r, UITheme.RowBg.g, UITheme.RowBg.b, 0.7f));
            var frame = cell.gameObject.AddComponent<Outline>();
            frame.effectColor = UITheme.Accent;
            frame.effectDistance = new Vector2(1.5f, -1.5f);
            frame.enabled = false;
            markFrames[i] = frame;

            var imgGo = UIFactory.NewUI(cell.transform, "Symbol");
            var img = imgGo.AddComponent<RawImage>();
            img.raycastTarget = false;
            UIFactory.Stretch(imgGo.GetComponent<RectTransform>(), 3, 3, 3, 3);
            markImages[i] = img;

            UIFactory.Tooltip(cell.gameObject, $"{symName} — worn by your ships and shown on the worlds you hold.");
        }
    }

    void BuildSwatch(Transform row, int which, string title,
                     out RectTransform box, out Image frame, out Image fill, out TMP_Text colourName)
    {
        var group = UIFactory.NewUI(row, title + "Swatch");
        Fixed(group, SwatchGroupW, CrestSize);

        var head = UIFactory.Text(group.transform, title, UITheme.SmallSize, UITheme.SubText, TextAlignmentOptions.Center);
        var hrt = head.rectTransform;
        hrt.anchorMin = new Vector2(0, 1); hrt.anchorMax = new Vector2(1, 1); hrt.pivot = new Vector2(0.5f, 1);
        hrt.sizeDelta = new Vector2(0, 16); hrt.anchoredPosition = Vector2.zero;

        int slotIndex = which;
        var b = UIFactory.Button(group.transform, "", () => TogglePopup(slotIndex), SwatchBox);
        b.gameObject.name = "Box";
        // The frame colour lives on the Image (RefreshFrames: Accent while its drawer is open), so the
        // ColorBlock rests at white rather than multiplying into it.
        PaintButton(b, Color.white);
        frame = b.image;
        box = b.GetComponent<RectTransform>();
        box.anchorMin = box.anchorMax = new Vector2(0.5f, 1); box.pivot = new Vector2(0.5f, 1);
        box.sizeDelta = new Vector2(SwatchBox, SwatchBox); box.anchoredPosition = new Vector2(0, -19);

        fill = UIFactory.Panel(b.transform, "Fill", Color.white);
        fill.raycastTarget = false;
        UIFactory.Stretch(fill.rectTransform, 3, 3, 3, 3);

        colourName = UIFactory.Text(group.transform, "", 10, UITheme.SubText, TextAlignmentOptions.Center);
        var crt = colourName.rectTransform;
        crt.anchorMin = new Vector2(0, 0); crt.anchorMax = new Vector2(1, 0); crt.pivot = new Vector2(0.5f, 0);
        crt.sizeDelta = new Vector2(0, 16); crt.anchoredPosition = Vector2.zero;

        UIFactory.Tooltip(b.gameObject, which == 0
            ? "Primary colour — the broad livery panels of every ship you build, and the main field of " +
              "your mark. Click to choose."
            : "Secondary colour — trim, seams and running lights, and the detail inside your mark. " +
              "Click to choose.");
    }

    void BuildPopup()
    {
        var pal = CivLivery.Palette;
        int rows = (pal.Length + PopupColumns - 1) / PopupColumns;
        popupW = PopupPad * 2f + PopupColumns * ChipSize + (PopupColumns - 1) * ChipGap;
        popupH = PopupPad * 2f + PopupHeader + rows * ChipSize + (rows - 1) * ChipGap;

        var clipGo = UIFactory.NewUI(windowRoot, "ColourPopup");
        popup = clipGo.GetComponent<RectTransform>();
        popup.anchorMin = popup.anchorMax = new Vector2(0.5f, 0.5f);
        popup.pivot = new Vector2(0f, 1f);
        popup.sizeDelta = new Vector2(popupW, popupH);
        clipGo.AddComponent<RectMask2D>();

        // A 1.5px accent frame drawn as a backing panel (an Outline would be clipped by the mask).
        var frame = UIFactory.Panel(popup, "Frame", UITheme.AccentDim);
        popupPanel = frame.rectTransform;
        popupPanel.anchorMin = new Vector2(0, 0); popupPanel.anchorMax = new Vector2(0, 1);
        popupPanel.pivot = new Vector2(0, 0.5f);
        popupPanel.sizeDelta = new Vector2(popupW, 0); popupPanel.anchoredPosition = Vector2.zero;
        var bg = UIFactory.Panel(popupPanel, "Bg", new Color(UITheme.PanelBg.r, UITheme.PanelBg.g, UITheme.PanelBg.b, 1f));
        UIFactory.Stretch(bg.rectTransform, 1.5f, 1.5f, 1.5f, 1.5f);

        popupTitle = UIFactory.Text(popupPanel, "", UITheme.SmallSize, UITheme.Accent, TextAlignmentOptions.MidlineLeft);
        var trt = popupTitle.rectTransform;
        trt.anchorMin = new Vector2(0, 1); trt.anchorMax = new Vector2(1, 1); trt.pivot = new Vector2(0, 1);
        trt.offsetMin = new Vector2(PopupPad, -PopupPad - 18f); trt.offsetMax = new Vector2(-PopupPad - 26f, -PopupPad);

        var close = UIFactory.Button(popupPanel, "X", ClosePopup, 20);
        var xrt = close.GetComponent<RectTransform>();
        xrt.anchorMin = xrt.anchorMax = new Vector2(1, 1); xrt.pivot = new Vector2(1, 1);
        xrt.sizeDelta = new Vector2(22, 20); xrt.anchoredPosition = new Vector2(-6, -6);
        close.GetComponent<LayoutElement>().ignoreLayout = true;
        var xt = close.GetComponentInChildren<TMP_Text>();
        if (xt != null) xt.fontSize = UITheme.SmallSize;

        var gridGo = UIFactory.NewUI(popupPanel, "Chips");
        var grt = gridGo.GetComponent<RectTransform>();
        UIFactory.Stretch(grt, PopupPad, PopupPad, PopupPad + PopupHeader, PopupPad);
        var g = gridGo.AddComponent<GridLayoutGroup>();
        g.cellSize = new Vector2(ChipSize, ChipSize);
        g.spacing = new Vector2(ChipGap, ChipGap);
        g.childAlignment = TextAnchor.UpperLeft;
        g.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
        g.constraintCount = PopupColumns;

        chipFrames = new Outline[pal.Length];
        for (int i = 0; i < pal.Length; i++)
        {
            int ci = i;
            var chip = UIFactory.Button(gridGo.transform, "", () => PickColour(ci), ChipSize);
            chip.gameObject.name = "Chip_" + pal[i].name;
            chip.image.color = pal[i].color;
            var cc = chip.colors;
            cc.normalColor = Color.white; cc.highlightedColor = new Color(0.85f, 0.85f, 0.85f, 1f);
            cc.selectedColor = Color.white; cc.pressedColor = new Color(0.7f, 0.7f, 0.7f, 1f);
            chip.colors = cc;
            var o = chip.gameObject.AddComponent<Outline>();
            o.effectColor = Color.white;
            o.effectDistance = new Vector2(2f, -2f);
            o.enabled = false;
            chipFrames[i] = o;
            UIFactory.Tooltip(chip.gameObject, pal[i].name);
        }

        // Escape closes the drawer (and only the drawer) — see the header.
        var chrome = clipGo.AddComponent<WindowChrome>();
        chrome.closeButton = close;

        clipGo.SetActive(false);
    }

    // ---- behaviour -------------------------------------------------------------------------------

    void TogglePopup(int which)
    {
        if (slot == which && popup.gameObject.activeSelf) { ClosePopup(); return; }
        slot = which;

        popupTitle.text = which == 0 ? "Primary colour" : "Secondary colour";
        Color cur = which == 0 ? CivLivery.Primary : CivLivery.Secondary;
        var pal = CivLivery.Palette;
        for (int i = 0; i < chipFrames.Length; i++)
            if (chipFrames[i] != null) chipFrames[i].enabled = pal[i].color == cur;

        PlacePopup(which == 0 ? primaryBox : secondaryBox);
        popup.SetAsLastSibling();
        if (!popup.gameObject.activeSelf) popup.gameObject.SetActive(true);
        slideT = 0f;
        popupPanel.anchoredPosition = new Vector2(-popupW, 0f);
        RefreshFrames();
    }

    /// Close the colour drawer if it is open. Safe to call at any time.
    public void ClosePopup()
    {
        slot = -1;
        if (popup != null && popup.gameObject.activeSelf) popup.gameObject.SetActive(false);
        RefreshFrames();
    }

    void PickColour(int index)
    {
        var pal = CivLivery.Palette;
        if (index < 0 || index >= pal.Length) return;
        Color c = pal[index].color;
        if (slot == 0) CivLivery.Set(c, CivLivery.Secondary);
        else if (slot == 1) CivLivery.Set(CivLivery.Primary, c);
        else return;
        CivEmblem.InvalidateColours();
        Refresh();
        if (onChanged != null) onChanged();
        ClosePopup();
    }

    /// Put the drawer's left edge just right of `box`, vertically centred on it, clamped to the canvas.
    void PlacePopup(RectTransform box)
    {
        if (box == null || windowRoot == null) return;
        box.GetWorldCorners(corners);
        Vector3 bl = windowRoot.InverseTransformPoint(corners[0]);
        Vector3 tr = windowRoot.InverseTransformPoint(corners[2]);
        float x = tr.x + PopupGap;
        float yTop = (bl.y + tr.y) * 0.5f + popupH * 0.5f;

        if (canvas == null) canvas = GetComponentInParent<Canvas>();
        if (canvas != null)
        {
            var crt = canvas.rootCanvas.transform as RectTransform;
            if (crt != null)
            {
                crt.GetWorldCorners(corners);
                Vector3 cMin = windowRoot.InverseTransformPoint(corners[0]);
                Vector3 cMax = windowRoot.InverseTransformPoint(corners[2]);
                if (x + popupW > cMax.x - ScreenMargin) x = cMax.x - ScreenMargin - popupW;
                if (x < cMin.x + ScreenMargin) x = cMin.x + ScreenMargin;
                if (yTop > cMax.y - ScreenMargin) yTop = cMax.y - ScreenMargin;
                if (yTop - popupH < cMin.y + ScreenMargin) yTop = cMin.y + ScreenMargin + popupH;
            }
        }
        popup.anchoredPosition = new Vector2(x, yTop);
    }

    void Update()
    {
        if (slot < 0 || popup == null) return;
        if (!popup.gameObject.activeSelf) { slot = -1; RefreshFrames(); return; }   // closed by its X / Escape

        if (slideT < 1f)
        {
            slideT = Mathf.Min(1f, slideT + Time.unscaledDeltaTime / SlideTime);
            float inv = 1f - slideT;
            float k = 1f - inv * inv * inv;   // ease-out cubic
            popupPanel.anchoredPosition = new Vector2(Mathf.Lerp(-popupW, 0f, k), 0f);
        }

        // A press anywhere but the drawer or a swatch closes it. The swatches are excluded so their own
        // click (which runs in whichever order relative to this) switches or toggles the drawer.
        if (Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(1))
        {
            Vector2 m = Input.mousePosition;
            if (!Inside(popup, m) && !Inside(primaryBox, m) && !Inside(secondaryBox, m)) ClosePopup();
        }
    }

    bool Inside(RectTransform rt, Vector2 screen)
    {
        if (rt == null) return false;
        if (canvas == null) canvas = GetComponentInParent<Canvas>();
        Camera cam = null;
        if (canvas != null && canvas.rootCanvas.renderMode != RenderMode.ScreenSpaceOverlay) cam = canvas.rootCanvas.worldCamera;
        return RectTransformUtility.RectangleContainsScreenPoint(rt, screen, cam);
    }

    /// Repaint the crest, swatches and every mark preview from the current choice.
    public void Refresh()
    {
        Color p = CivLivery.Primary, s = CivLivery.Secondary;
        if (crest != null) crest.texture = CivEmblem.Current;
        if (primaryFill != null) primaryFill.color = p;
        if (secondaryFill != null) secondaryFill.color = s;
        if (primaryName != null) primaryName.text = PaletteName(p);
        if (secondaryName != null) secondaryName.text = PaletteName(s);

        for (int i = 0; i < markImages.Length; i++)
        {
            if (markImages[i] == null) continue;
            bool chosen = i == CivEmblem.SymbolIndex;
            markImages[i].texture = CivEmblem.Preview(i, p, s);
            // Chosen at full strength, the rest dimmed (as CivIdentityPanel did), plus an accent frame on
            // the cell's plate — the plate, not the mark, so the frame never reads as part of the symbol.
            markImages[i].color = chosen ? Color.white : new Color(1, 1, 1, 0.45f);
            if (markFrames[i] != null) markFrames[i].enabled = chosen;
        }

        if (markNote != null)
            markNote.text = $"<b>{CivEmblem.SymbolName}</b>\n<size=10><color=#9FB4C8>Flown on your ships " +
                            "and on every world you hold.</color></size>";
        RefreshFrames();
    }

    void RefreshFrames()
    {
        if (primaryFrame != null) primaryFrame.color = slot == 0 ? UITheme.Accent : UITheme.AccentDim;
        if (secondaryFrame != null) secondaryFrame.color = slot == 1 ? UITheme.Accent : UITheme.AccentDim;
    }

    static string PaletteName(Color c)
    {
        var pal = CivLivery.Palette;
        for (int i = 0; i < pal.Length; i++)
            if (pal[i].color == c) return pal[i].name;
        return "Default";
    }

    // ---- small helpers ----------------------------------------------------------------------------

    static void Fixed(GameObject go, float w, float h)
    {
        var le = UIFactory.Ensure<LayoutElement>(go);
        le.minWidth = w; le.preferredWidth = w; le.flexibleWidth = 0f;
        le.minHeight = h; le.preferredHeight = h; le.flexibleHeight = 0f;
    }

    /// Give a UIFactory.Button a resting colour of `normal` (the Image is set to white and the colour
    /// lives in the ColorBlock, so it can be changed later — selection — without the two multiplying).
    /// Pressed still flashes ButtonActive; hover stays flat, like every UIFactory button.
    public static void PaintButton(Button b, Color normal)
    {
        if (b == null) return;
        if (b.image != null) b.image.color = Color.white;
        var c = b.colors;
        c.normalColor = normal; c.highlightedColor = normal; c.selectedColor = normal;
        c.pressedColor = UITheme.ButtonActive;
        b.colors = c;
    }
}
