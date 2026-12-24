using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

// ============================================================================================
// SHIP DESIGNER — PARTS BROWSER (2026-12-14 designer browser; Jacob: "make the editor more intuitive ...
// things more easily findable and categorized ... read about the different parts easily and understand
// quickly what they do")
//
// The left panel used to be category tabs over one long flat list, most of it greyed out, where a part only
// said what it was for once you selected it. Now:
//
//   * A fixed HEADER (built once, so the search box keeps focus while the list under it is rebuilt on every
//     keystroke): the search box, Sort / Expand / Locked buttons, and category chips with available/total
//     counts. Search matches name, category, kind, family, blurb, purpose line, unlocking tech and race, plus
//     plain keywords per kind ("missile", "shield", "power", "engine", "cloak"...). Every word must match.
//     Esc (while the box has focus) clears it; EscapeMenu asks BrowserSwallowsEscape so the same Esc doesn't
//     also close the window. No new global keys.
//   * FAVOURITES (● on any row) and RECENT (the last few parts you picked) at the top, both remembered in
//     PlayerPrefs (try/catch, as ForwardPrefKey: a locked prefs store never breaks the window).
//   * Collapsible CATEGORIES (ShipPieces.Categories) with the art of one of their parts as an icon and
//     available/total counts. Usable parts first; the LOCKED ones sit behind "Show locked (N)" at the bottom
//     of each category, each naming the research that unlocks it (search shows locked matches straight away).
//   * Each ROW: the part's art, its name (+ the race it belongs to), a one-line PURPOSE ("+120 shield, regen
//     6/day") and stat chips (power, cost, mass). Hovering a row shows the part's info card
//     (ShipDesignerWindow.InfoCard.cs); clicking picks it as the brush, as before.
//
// The shape row (BuildShapePicker, ShipDesignerWindow.Pieces.cs) is still drawn first in the list: that row
// and the brush belong to the hull-shapes pass. The old tabs / rows (BuildPaletteTabs, BuildPaletteCategory,
// PaletteRow) are no longer called but are left in place for that pass to reuse or remove.
// ============================================================================================
public partial class ShipDesignerWindow
{
    enum PbSort { Default, Name, Power, Cost, Size }
    static readonly string[] PbSortNames = { "Default", "Name", "Power", "Cost", "Size" };

    const float PbHeaderH = 108f;
    const float PbRowH = 40f;
    const int PbRecentMax = 6;
    const string PbFavKey = "ShipDesigner.Favourites", PbRecentKey = "ShipDesigner.Recent", PbSortKey = "ShipDesigner.PartSort";

    TMP_InputField pbSearch;
    string pbQuery = "";
    PbSort pbSort = PbSort.Default;
    int pbTab = -1;                            // -1 = All, else (int)PaletteCategory
    UnityEngine.UI.Button pbSortButton, pbLockedButton, pbExpandButton;
    RectTransform pbChipRows;
    ScrollRect pbScroll;
    readonly HashSet<PaletteCategory> pbCollapsed = new HashSet<PaletteCategory>();
    readonly HashSet<PaletteCategory> pbLockedOpen = new HashSet<PaletteCategory>();
    bool pbFavOpen = true, pbRecentOpen = true;
    readonly List<string> pbFavs = new List<string>();
    readonly List<string> pbRecent = new List<string>();
    string pbLastSelected;
    bool pbPrefsLoaded;
    bool pbSearchWasFocused;
    int pbClearFrames;                         // Esc: clear the box this frame and the next (TMP may restore it on cancel)
    static Dictionary<string, string> pbHaystack;
    static Dictionary<string, int> pbOrder;

    // ---- hooks (called from ShipDesignerWindow.cs) ------------------------------------------------
    /// Build(): the palette box becomes the fixed header over the scrolling list (paletteHolder).
    void BuildBrowserFrame(RectTransform palBox)
    {
        PbLoadPrefs();
        var head = UIFactory.NewUI(palBox, "BrowserHeader").GetComponent<RectTransform>();
        head.anchorMin = new Vector2(0f, 1f); head.anchorMax = new Vector2(1f, 1f); head.pivot = new Vector2(0.5f, 1f);
        head.sizeDelta = new Vector2(0f, PbHeaderH); head.anchoredPosition = Vector2.zero;
        var hv = head.gameObject.AddComponent<VerticalLayoutGroup>();
        hv.spacing = 3; hv.padding = new RectOffset(2, 2, 2, 2);
        hv.childControlWidth = true; hv.childControlHeight = true; hv.childForceExpandWidth = true; hv.childForceExpandHeight = false;

        // Row 1: the search box and its clear button.
        var r1 = PbHRow(head, 28f);
        pbSearch = UIFactory.InputField(r1, "Search parts: name, \"shield\", \"missile\"...", "", 28f);
        Flex(pbSearch.gameObject);
        if (pbSearch.textComponent != null) pbSearch.textComponent.fontSize = UITheme.SmallSize + 1;
        var ph = pbSearch.placeholder as TMP_Text;
        if (ph != null) { ph.fontSize = UITheme.SmallSize; ph.textWrappingMode = TextWrappingModes.NoWrap; ph.overflowMode = TextOverflowModes.Ellipsis; }
        pbSearch.onValueChanged.AddListener(v =>
        {
            pbQuery = v ?? "";
            if (working != null) BuildPalette();
            if (pbScroll != null) pbScroll.verticalNormalizedPosition = 1f;
        });
        UIFactory.Tooltip(pbSearch.gameObject, "Type to filter the parts: names, categories and what they do (\"shield\", \"missile\", \"power\", \"engine\", a race...). " +
            "Every word must match. Esc clears the search.");
        var clr = Btn(r1, "x", () => { if (pbSearch != null) pbSearch.text = ""; }, 26f);
        UIFactory.Tooltip(clr.gameObject, "Clear the search (Esc while typing does the same).");

        // Row 2: sort, expand / collapse all, show / hide every locked part.
        var r2 = PbHRow(head, 22f);
        pbSortButton = Btn(r2, "", CyclePbSort, 110f);
        UIFactory.Tooltip(pbSortButton.gameObject, "Sort each category: Default (the catalogue order), Name, Power (makers first, then the lowest draw), " +
            "Cost (cheapest first) or Size (mass per cell: every part fills one lattice cell; heavier parts are the bulky ones). Locked parts always stay at the bottom.");
        pbExpandButton = Btn(r2, "Collapse all", ToggleAllPbCategories, 96f);
        pbLockedButton = Btn(r2, "Show locked", ToggleAllPbLocked, 96f);
        UIFactory.Tooltip(pbLockedButton.gameObject, "Show or hide the parts still waiting for research in every category (each names the research it needs).");
        Flex(UIFactory.NewUI(r2, "Fill"));

        // Rows 3-4: category chips (rebuilt with the list: their counts follow research and the hull).
        pbChipRows = UIFactory.NewUI(head, "Chips").GetComponent<RectTransform>();
        var cv = pbChipRows.gameObject.AddComponent<VerticalLayoutGroup>();
        cv.spacing = 2; cv.padding = new RectOffset(0, 0, 0, 0);
        cv.childControlWidth = true; cv.childControlHeight = true; cv.childForceExpandWidth = true; cv.childForceExpandHeight = false;

        // The list itself, under the header.
        var listArea = UIFactory.NewUI(palBox, "BrowserList").GetComponent<RectTransform>();
        listArea.anchorMin = Vector2.zero; listArea.anchorMax = Vector2.one;
        listArea.offsetMin = Vector2.zero; listArea.offsetMax = new Vector2(0f, -PbHeaderH - 2f);
        pbScroll = UIFactory.ScrollView(listArea, out paletteHolder);
        PbRefreshHeaderButtons();
    }

    /// BuildPalette(): every row of the list (after the shape row).
    void BuildPartsBrowser(HullBalance hull)
    {
        PbNoteSelection();
        PbBuildChips(hull);
        PbRefreshHeaderButtons();
        var tokens = PbTokens(pbQuery);
        bool searching = tokens.Count > 0;
        int matches = 0;

        // Favourites and Recent: on the All view only (a category chip narrows the list to that category).
        if (pbTab < 0)
        {
            if (pbFavs.Count > 0) matches += PbQuickSection("● Favourites", pbFavs, pbFavOpen, () => { pbFavOpen = !pbFavOpen; BuildPalette(); }, hull, tokens);
            if (pbRecent.Count > 0) matches += PbQuickSection("Recent", pbRecent, pbRecentOpen, () => { pbRecentOpen = !pbRecentOpen; BuildPalette(); }, hull, tokens);
        }
        foreach (var cat in ShipPieces.Categories)
            if (pbTab < 0 || pbTab == (int)cat) matches += PbCategory(cat, hull, tokens);
        if (searching && matches == 0)
            UIFactory.WrapText(paletteHolder, $"<color=#9FB4C8>No parts match \"{pbQuery.Trim()}\"{(pbTab >= 0 ? " in this category (try All)" : "")}. Esc or x clears the search.</color>",
                UITheme.SmallSize, UITheme.SubText);
    }

    /// Esc in the search box, the remembered focus (for BrowserSwallowsEscape). From TickDesignerBrowser.
    void TickBrowserKeys()
    {
        if (pbSearch == null) return;
        bool focused = pbSearch.isFocused;
        if ((focused || pbSearchWasFocused) && Input.GetKeyDown(KeyCode.Escape))
        {
            pbClearFrames = 2;
            pbSearch.DeactivateInputField();
            if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
        }
        if (pbClearFrames > 0)
        {
            pbClearFrames--;
            if (!string.IsNullOrEmpty(pbSearch.text)) pbSearch.text = "";
        }
        pbSearchWasFocused = focused;
    }

    /// EscapeMenu: this Escape belongs to the parts search box (it clears it), so it must not also close the
    /// designer. True on the press itself and on the frame the box handled it.
    public static bool BrowserSwallowsEscape
        => Instance != null && Instance.IsOpen && Instance.pbSearch != null
           && Input.GetKeyDown(KeyCode.Escape) && (Instance.pbSearch.isFocused || Instance.pbSearchWasFocused || Instance.pbClearFrames > 0);

    // ---- header -----------------------------------------------------------------------------------
    static RectTransform PbHRow(Transform parent, float h)
    {
        var go = UIFactory.NewUI(parent, "Row");
        var hl = go.AddComponent<HorizontalLayoutGroup>();
        hl.spacing = 3; hl.childControlWidth = true; hl.childControlHeight = true;
        hl.childForceExpandWidth = false; hl.childForceExpandHeight = true;
        UIFactory.AddLayout(go, h, h);
        return go.GetComponent<RectTransform>();
    }

    void PbRefreshHeaderButtons()
    {
        if (pbSortButton != null) pbSortButton.GetComponentInChildren<TMP_Text>().text = $"Sort: {PbSortNames[(int)pbSort]}";
        if (pbExpandButton != null) pbExpandButton.GetComponentInChildren<TMP_Text>().text = pbCollapsed.Count >= ShipPieces.Categories.Length ? "Expand all" : "Collapse all";
        if (pbLockedButton != null)
        {
            bool all = pbLockedOpen.Count >= ShipPieces.Categories.Length;
            pbLockedButton.GetComponentInChildren<TMP_Text>().text = all ? "Hide locked" : "Show locked";
            pbLockedButton.GetComponent<Image>().color = all ? UITheme.ButtonActive : UITheme.ButtonBg;
        }
    }

    void CyclePbSort()
    {
        pbSort = (PbSort)(((int)pbSort + 1) % PbSortNames.Length);
        try { PlayerPrefs.SetInt(PbSortKey, (int)pbSort); PlayerPrefs.Save(); } catch { }
        if (working != null) BuildPalette();
    }

    void ToggleAllPbCategories()
    {
        if (pbCollapsed.Count >= ShipPieces.Categories.Length) pbCollapsed.Clear();
        else foreach (var c in ShipPieces.Categories) pbCollapsed.Add(c);
        if (working != null) BuildPalette();
    }

    void ToggleAllPbLocked()
    {
        if (pbLockedOpen.Count >= ShipPieces.Categories.Length) pbLockedOpen.Clear();
        else foreach (var c in ShipPieces.Categories) pbLockedOpen.Add(c);
        if (working != null) BuildPalette();
    }

    /// All + one chip per category, two rows of five, each "Guns 1/18" (available on this hull / listed).
    void PbBuildChips(HullBalance hull)
    {
        if (pbChipRows == null) return;
        for (int i = pbChipRows.childCount - 1; i >= 0; i--) Destroy(pbChipRows.GetChild(i).gameObject);
        int n = ShipPieces.Categories.Length + 1;
        int perRow = (n + 1) / 2;
        RectTransform row = null;
        for (int k = -1; k < ShipPieces.Categories.Length; k++)
        {
            if ((k + 1) % perRow == 0)
            {
                row = UIFactory.NewUI(pbChipRows, "ChipRow").GetComponent<RectTransform>();
                var h = row.gameObject.AddComponent<HorizontalLayoutGroup>();
                h.spacing = 2; h.childControlWidth = true; h.childControlHeight = true; h.childForceExpandWidth = true; h.childForceExpandHeight = true;
                UIFactory.AddLayout(row.gameObject, 22f, 22f);
            }
            int tab = k < 0 ? -1 : (int)ShipPieces.Categories[k];
            string label;
            string tip;
            if (k < 0)
            {
                label = "All";
                tip = "Every category.";
            }
            else
            {
                var cat = ShipPieces.Categories[k];
                PbCount(cat, hull, out int usable, out int total);
                label = $"{ShipPieces.CategoryShort(cat)} <color=#9FB4C8><size=9>{usable}/{total}</size></color>";
                tip = $"{ShipPieces.CategoryName(cat)}: {usable} of {total} parts available on this hull now (the rest wait for research or need another hull).";
            }
            var b = UIFactory.Button(row, label, () => { pbTab = tab; if (working != null) BuildPalette(); }, 22);
            var t = b.GetComponentInChildren<TMP_Text>();
            t.enableAutoSizing = true; t.fontSizeMin = 8; t.fontSizeMax = UITheme.SmallSize - 1;
            t.textWrappingMode = TextWrappingModes.NoWrap;
            b.GetComponent<Image>().color = pbTab == tab ? UITheme.ButtonActive : UITheme.ButtonBg;
            UIFactory.Tooltip(b.gameObject, tip);
        }
    }

    // ---- list sections ------------------------------------------------------------------------------
    /// Favourites / Recent: a collapsible header and a row per part (filtered by the search). Returns the rows shown.
    int PbQuickSection(string title, List<string> ids, bool open, System.Action toggle, HullBalance hull, List<string> tokens)
    {
        var shown = new List<ComponentDef>();
        foreach (var id in ids)
        {
            var c = ShipComponents.Get(id);
            if (c != null && PbLists(c) && PbMatches(c, tokens)) shown.Add(c);
        }
        if (shown.Count == 0) return 0;
        PbHeader(title, $"{shown.Count}", null, open || tokens.Count > 0, toggle, UITheme.SubText);
        if (!open && tokens.Count == 0) return shown.Count;
        foreach (var c in shown) PbRowFor(c, PbLockWhy(c, hull));
        return shown.Count;
    }

    /// One category: header (icon, name, available/total, matches while searching), usable rows, then the
    /// locked rows behind their toggle. Returns the parts that matched.
    int PbCategory(PaletteCategory cat, HullBalance hull, List<string> tokens)
    {
        bool searching = tokens.Count > 0;
        var usable = new List<ComponentDef>();
        var locked = new List<ComponentDef>();
        foreach (var c in ShipComponents.All)
        {
            if (ShipPieces.CategoryOf(c) != cat || !PbLists(c) || !PbMatches(c, tokens)) continue;
            if (PbUsable(c, hull)) usable.Add(c); else locked.Add(c);
        }
        if (usable.Count + locked.Count == 0) return 0;
        usable.Sort(PbCompare);
        locked.Sort(PbCompare);
        PbCount(cat, hull, out int avail, out int total);

        ComponentDef iconPart = usable.Count > 0 ? usable[0] : locked[0];
        bool open = searching || !pbCollapsed.Contains(cat);
        string count = $"{avail}/{total}" + (searching ? $"  · {usable.Count + locked.Count} match{(usable.Count + locked.Count == 1 ? "" : "es")}" : "");
        PbHeader(ShipPieces.CategoryName(cat), count, iconPart, open,
            () => { if (!pbCollapsed.Add(cat)) pbCollapsed.Remove(cat); if (working != null) BuildPalette(); }, UITheme.Text);
        if (!open) return usable.Count + locked.Count;

        foreach (var c in usable) PbRowFor(c, "");
        if (usable.Count == 0 && !searching)
            UIFactory.WrapText(paletteHolder, "<color=#9FB4C8>  Nothing here is available on this hull yet.</color>", UITheme.SmallSize - 1, UITheme.SubText);
        if (locked.Count > 0)
        {
            bool showLocked = searching || pbLockedOpen.Contains(cat);
            if (!searching)
            {
                var lb = UIFactory.Button(paletteHolder, showLocked ? $"Hide locked ({locked.Count})" : $"Show locked ({locked.Count}) <color=#9FB4C8><size=10>— waiting for research</size></color>",
                    () => { if (!pbLockedOpen.Add(cat)) pbLockedOpen.Remove(cat); if (working != null) BuildPalette(); }, 20);
                var lt = lb.GetComponentInChildren<TMP_Text>();
                lt.fontSize = UITheme.SmallSize - 1; lt.alignment = TextAlignmentOptions.Left; lt.margin = new Vector4(26, 0, 4, 0);
                lt.color = new Color(1f, 0.72f, 0.44f);
                lb.GetComponent<Image>().color = new Color(0.10f, 0.11f, 0.14f, 0.9f);
            }
            if (showLocked) foreach (var c in locked) PbRowFor(c, PbLockWhy(c, hull));
        }
        return usable.Count + locked.Count;
    }

    void PbHeader(string title, string count, ComponentDef iconPart, bool open, System.Action toggle, Color ink)
    {
        var head = UIFactory.Button(paletteHolder, $"{(open ? "▼" : "►")}  <b>{title}</b>  <color=#9FB4C8><size=10>{count}</size></color>", () => toggle(), 24);
        var ht = head.GetComponentInChildren<TMP_Text>();
        ht.alignment = TextAlignmentOptions.Left; ht.margin = new Vector4(iconPart != null ? 30 : 8, 0, 4, 0);
        ht.fontSize = UITheme.SmallSize; ht.color = ink;
        ht.textWrappingMode = TextWrappingModes.NoWrap; ht.overflowMode = TextOverflowModes.Ellipsis;
        head.GetComponent<Image>().color = UITheme.HeaderBg;
        if (iconPart != null)
        {
            var icon = UIFactory.NewUI(head.transform, "CatIcon").AddComponent<RawImage>();
            icon.texture = ShipComponentArt.Primary(iconPart);
            icon.raycastTarget = false;
            var irt = icon.rectTransform;
            irt.anchorMin = irt.anchorMax = new Vector2(0f, 0.5f); irt.pivot = new Vector2(0f, 0.5f);
            irt.sizeDelta = new Vector2(20f, 20f); irt.anchoredPosition = new Vector2(5f, 0f);
        }
    }

    /// One part: art, name (+ race), purpose line, stat chips, ●. Hover = its info card; click = the brush.
    void PbRowFor(ComponentDef c, string lockWhy)
    {
        var cc = c;
        bool locked = !string.IsNullOrEmpty(lockWhy);
        bool sel = c.id == selectedComponent && !locked;
        var b = UIFactory.Button(paletteHolder, "", () => PbPick(cc, lockWhy), PbRowH);
        b.transition = Selectable.Transition.None;   // the row wears its system's colour; a tint would multiply it away
        var col = ShipComponentArt.Colour(c);
        if (locked) col = Color.Lerp(col, new Color(0.45f, 0.45f, 0.45f), 0.8f);
        float k = sel ? 0.55f : 0.22f;
        var img = b.GetComponent<Image>();
        img.color = new Color(col.r * k, col.g * k, col.b * k, 0.95f);
        if (sel)
        {
            var o = img.gameObject.AddComponent<Outline>();
            o.effectColor = new Color(1f, 1f, 1f, 0.9f); o.effectDistance = new Vector2(2, -2);
        }

        var icon = UIFactory.NewUI(b.transform, "Icon").AddComponent<RawImage>();
        icon.texture = ShipComponentArt.Primary(c);
        icon.raycastTarget = false;
        if (locked) icon.color = new Color(0.5f, 0.5f, 0.5f, 0.6f);
        var irt = icon.rectTransform;
        irt.anchorMin = irt.anchorMax = new Vector2(0f, 0.5f); irt.pivot = new Vector2(0f, 0.5f);
        irt.sizeDelta = new Vector2(32f, 32f); irt.anchoredPosition = new Vector2(4f, 0f);

        // Line 1: the name (the button's own label), and the race the part belongs to.
        var name = b.GetComponentInChildren<TMP_Text>();
        string race = c.species >= 0 ? $"  <size=10><color=#C9A94D>{ShipComponents.RaceAdjective(c.species)}</color></size>" : "";
        name.text = (locked ? $"<color=#7A8794>{c.name}</color>" : sel ? $"<b>{c.name}</b>" : c.name) + race;
        name.alignment = TextAlignmentOptions.BottomLeft; name.fontSize = UITheme.SmallSize + 1;
        name.textWrappingMode = TextWrappingModes.NoWrap; name.overflowMode = TextOverflowModes.Ellipsis;
        var nrt = name.rectTransform;
        nrt.anchorMin = new Vector2(0f, 0.5f); nrt.anchorMax = new Vector2(1f, 1f);
        nrt.offsetMin = new Vector2(42f, 0f); nrt.offsetMax = new Vector2(-28f, -2f);

        // Line 2: what it is for (or the research it waits for), and the chips on the right.
        var purpose = UIFactory.Text(b.transform, locked ? $"<color=#FFB070>{PbLockShort(c, lockWhy)}</color>" : PartPurpose(c),
            UITheme.SmallSize - 1, UITheme.SubText, TextAlignmentOptions.TopLeft);
        purpose.textWrappingMode = TextWrappingModes.NoWrap; purpose.overflowMode = TextOverflowModes.Ellipsis;
        var prt = purpose.rectTransform;
        prt.anchorMin = new Vector2(0f, 0f); prt.anchorMax = new Vector2(0.60f, 0.5f);
        prt.offsetMin = new Vector2(42f, 2f); prt.offsetMax = new Vector2(0f, 0f);

        var chips = UIFactory.Text(b.transform, PartChips(c), UITheme.SmallSize - 2, locked ? UITheme.Disabled : UITheme.SubText, TextAlignmentOptions.TopRight);
        chips.textWrappingMode = TextWrappingModes.NoWrap; chips.overflowMode = TextOverflowModes.Ellipsis;
        var crt = chips.rectTransform;
        crt.anchorMin = new Vector2(0.60f, 0f); crt.anchorMax = new Vector2(1f, 0.5f);
        crt.offsetMin = new Vector2(4f, 2f); crt.offsetMax = new Vector2(-6f, 0f);

        // ● favourite (its own button: a click on it doesn't pick the part).
        bool fav = pbFavs.Contains(c.id);
        var star = UIFactory.Button(b.transform, fav ? "<color=#FFD24D>●</color>" : "<color=#56606B>●</color>", () => TogglePbFavourite(cc.id), 18);
        star.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.25f);
        var srt = star.GetComponent<RectTransform>();
        srt.anchorMin = srt.anchorMax = new Vector2(1f, 1f); srt.pivot = new Vector2(1f, 1f);
        srt.sizeDelta = new Vector2(22f, 18f); srt.anchoredPosition = new Vector2(-3f, -2f);
        star.GetComponentInChildren<TMP_Text>().fontSize = UITheme.SmallSize;
        UIFactory.Tooltip(star.gameObject, fav ? "Remove from Favourites." : "Add to Favourites (the list at the top).");

        var rowHover = b.gameObject.AddComponent<DesignerPartHover>();
        rowHover.onEnter = () => CardRowEnter(cc.id);
        rowHover.onExit = () => CardRowExit(cc.id);
    }

    void PbPick(ComponentDef c, string lockWhy)
    {
        if (!string.IsNullOrEmpty(lockWhy)) { SetStatus($"{c.name}: {lockWhy}.", false); return; }
        selectedComponent = c.id;
        if (!paintMode) SetMode(true);
        BuildPalette();
        UpdateHover();
    }

    void TogglePbFavourite(string id)
    {
        if (!pbFavs.Remove(id)) pbFavs.Add(id);
        PbSavePrefs();
        if (working != null) BuildPalette();
    }

    // ---- favourites / recent / sort prefs ----------------------------------------------------------
    void PbLoadPrefs()
    {
        if (pbPrefsLoaded) return;
        pbPrefsLoaded = true;
        try
        {
            PbSplit(PlayerPrefs.GetString(PbFavKey, ""), pbFavs);
            PbSplit(PlayerPrefs.GetString(PbRecentKey, ""), pbRecent);
            int s = PlayerPrefs.GetInt(PbSortKey, 0);
            pbSort = s >= 0 && s < PbSortNames.Length ? (PbSort)s : PbSort.Default;
        }
        catch { }
    }

    static void PbSplit(string s, List<string> into)
    {
        into.Clear();
        if (string.IsNullOrEmpty(s)) return;
        foreach (var id in s.Split(','))
            if (!string.IsNullOrEmpty(id) && !into.Contains(id)) into.Add(id);
    }

    void PbSavePrefs()
    {
        try
        {
            PlayerPrefs.SetString(PbFavKey, string.Join(",", pbFavs));
            PlayerPrefs.SetString(PbRecentKey, string.Join(",", pbRecent));
            PlayerPrefs.Save();
        }
        catch { }
    }

    /// A newly picked part (a row click, Ctrl+click on the lattice, a showcase) goes to the front of Recent.
    void PbNoteSelection()
    {
        if (selectedComponent == pbLastSelected) return;
        pbLastSelected = selectedComponent;
        if (ShipComponents.Get(selectedComponent) == null) return;
        pbRecent.Remove(selectedComponent);
        pbRecent.Insert(0, selectedComponent);
        while (pbRecent.Count > PbRecentMax) pbRecent.RemoveAt(pbRecent.Count - 1);
        PbSavePrefs();
    }

    // ---- rules (same tests as the old palette: Pieces.cs PaletteLists / PaletteUsable / PaletteLock) ----
    static bool PbLists(ComponentDef c)
    {
        if (c == null || c.legacy) return false;
        if (ShipComponents.Unlocked(c)) return true;
        return c.species < 0 || c.species == ShipComponents.SpeciesIndexOf(null);
    }

    static bool PbUsable(ComponentDef c, HullBalance hull) => ShipComponents.Unlocked(c) && ShipComponents.AllowedOn(c, hull, out _);

    static string PbLockWhy(ComponentDef c, HullBalance hull)
    {
        if (!ShipComponents.Unlocked(c))
        {
            string why = ShipComponents.LockReason(c, null);
            return string.IsNullOrEmpty(why) ? "locked" : why;
        }
        if (!ShipComponents.AllowedOn(c, hull, out string hw)) return "not on this hull: " + hw;
        return "";
    }

    /// The short second line of a locked row: which research (or which hull) it waits for.
    static string PbLockShort(ComponentDef c, string lockWhy)
    {
        if (lockWhy.StartsWith("not on this hull")) return "Not on this hull";
        if (!string.IsNullOrEmpty(c.tech) && ShipComponents.TechExists(c.tech)) return "Needs " + ShipDesignLibrary.TechName(c.tech);
        if (!ShipComponents.TechExists(c.tech)) return "Not in the tech tree yet";
        return "Locked";
    }

    void PbCount(PaletteCategory cat, HullBalance hull, out int usable, out int total)
    {
        usable = 0; total = 0;
        foreach (var c in ShipComponents.All)
        {
            if (ShipPieces.CategoryOf(c) != cat || !PbLists(c)) continue;
            total++;
            if (PbUsable(c, hull)) usable++;
        }
    }

    int PbCompare(ComponentDef a, ComponentDef b)
    {
        int r = 0;
        switch (pbSort)
        {
            case PbSort.Name: r = string.Compare(a.name, b.name, System.StringComparison.OrdinalIgnoreCase); break;
            case PbSort.Power: r = a.power.CompareTo(b.power); break;
            case PbSort.Cost: r = (a.metal + a.energy).CompareTo(b.metal + b.energy); break;
            case PbSort.Size: r = ShipDesign.TileMass(a).CompareTo(ShipDesign.TileMass(b)); break;
        }
        if (r != 0) return r;
        return PbOrderOf(a).CompareTo(PbOrderOf(b));   // List.Sort isn't stable: the catalogue order breaks ties
    }

    static int PbOrderOf(ComponentDef c)
    {
        if (pbOrder == null)
        {
            pbOrder = new Dictionary<string, int>();
            var all = ShipComponents.All;
            for (int i = 0; i < all.Count; i++) if (all[i] != null && !pbOrder.ContainsKey(all[i].id)) pbOrder[all[i].id] = i;
        }
        return pbOrder.TryGetValue(c.id, out int o) ? o : int.MaxValue;
    }

    // ---- search -----------------------------------------------------------------------------------
    static List<string> PbTokens(string q)
    {
        var l = new List<string>();
        if (string.IsNullOrEmpty(q)) return l;
        foreach (var w in q.ToLowerInvariant().Split(' ', ',', '\t'))
            if (w.Length > 0) l.Add(w);
        return l;
    }

    static bool PbMatches(ComponentDef c, List<string> tokens)
    {
        if (tokens.Count == 0) return true;
        string hay = PbHay(c);
        foreach (var t in tokens) if (hay.IndexOf(t, System.StringComparison.Ordinal) < 0) return false;
        return true;
    }

    /// Everything a search word may hit, lower-case, made once per part.
    static string PbHay(ComponentDef c)
    {
        if (pbHaystack == null) pbHaystack = new Dictionary<string, string>();
        if (pbHaystack.TryGetValue(c.id, out string h)) return h;
        var sb = new System.Text.StringBuilder();
        sb.Append(c.name).Append(' ').Append(c.id).Append(' ').Append(c.blurb).Append(' ');
        var cat = ShipPieces.CategoryOf(c);
        sb.Append(ShipPieces.CategoryName(cat)).Append(' ').Append(ShipPieces.CategoryShort(cat)).Append(' ');
        sb.Append(PbKindWords(c)).Append(' ');
        if (!string.IsNullOrEmpty(c.tech)) sb.Append(ShipDesignLibrary.TechName(c.tech)).Append(' ');
        if (c.species >= 0) sb.Append(ShipComponents.RaceAdjective(c.species)).Append(' ');
        sb.Append(StripTags(PartPurpose(c)));
        h = sb.ToString().ToLowerInvariant();
        pbHaystack[c.id] = h;
        return h;
    }

    /// Plain words people search with, per kind / family / flag ("missile" finds torpedoes, "engine" drives).
    static string PbKindWords(ComponentDef c)
    {
        var sb = new System.Text.StringBuilder();
        switch (c.kind)
        {
            case ComponentKind.Weapon: sb.Append("weapon weapons gun guns turret attack damage offence offense "); break;
            case ComponentKind.PointDefense: sb.Append("point defence defense pd anti-missile interceptor screen "); break;
            case ComponentKind.Power: sb.Append("power reactor generator energy "); break;
            case ComponentKind.Thruster: sb.Append("drive drives engine engines thruster thrusters propulsion speed "); break;
            case ComponentKind.Armor: sb.Append("armour armor plate plating hull protection "); break;
            case ComponentKind.Shield: sb.Append("shield shields barrier screen protection defence defense "); break;
            case ComponentKind.Sensor: sb.Append("sensor sensors radar scanner detection fire control "); break;
            case ComponentKind.Bay: sb.Append("bay bays utility module "); break;
            case ComponentKind.Command: sb.Append("control room bridge command crew "); break;
            case ComponentKind.Special: sb.Append("special "); break;
        }
        switch (c.family)
        {
            case WeaponFamily.Kinetic: sb.Append("kinetic cannon slug rounds "); break;
            case WeaponFamily.Energy: sb.Append("energy beam "); break;
            case WeaponFamily.Explosive: sb.Append("explosive missile missiles torpedo torpedoes warhead rocket "); break;
            case WeaponFamily.Hangar: sb.Append("hangar fighter fighters bomber strike craft carrier squadron "); break;
            case WeaponFamily.PlanetBuster: sb.Append("planet buster siege world "); break;
            case WeaponFamily.Bombard: sb.Append("bombard bombardment planet siege city "); break;
        }
        switch (c.pd)
        {
            case PdType.Tracking: sb.Append("tracking "); break;
            case PdType.Flak: sb.Append("flak "); break;
            case PdType.Pdc: sb.Append("pdc close-in "); break;
        }
        if (c.ftlDrive > 0f) sb.Append("ftl jump warp hyperdrive hyperlane interstellar ");
        if (c.stealth > 0f) sb.Append("stealth cloak cloaking hide ");
        if (c.spinal) sb.Append("spinal keel ");
        if (c.structure) sb.Append("structure frame strut spine wing fin ");
        if (c.labor > 0f) sb.Append("construction labour labor build builder ");
        if (c.mining > 0f) sb.Append("mining miner metal ");
        if (c.survey > 0f) sb.Append("survey science research lab ");
        if (c.cargo > 0f) sb.Append("cargo transport supply freight ");
        if (c.hangar > 0f) sb.Append("hangar fighters squadron ");
        if (c.command > 0f) sb.Append("fleet command flagship ");
        if (c.control > 0f) sb.Append("control room bridge crew ");
        if (c.ionizes) sb.Append("ion ionize emp ");
        if (c.power < 0f) sb.Append("power reactor generator ");
        if (c.selfRepair > 0f || c.repairMult > 1f) sb.Append("repair ");
        return sb.ToString();
    }

    static string StripTags(string s)
    {
        if (string.IsNullOrEmpty(s) || s.IndexOf('<') < 0) return s ?? "";
        var sb = new System.Text.StringBuilder(s.Length);
        bool inTag = false;
        foreach (char ch in s)
        {
            if (ch == '<') inTag = true;
            else if (ch == '>') inTag = false;
            else if (!inTag) sb.Append(ch);
        }
        return sb.ToString();
    }

    // ---- one-line purpose and stat chips (also used by the info card and the right panel) --------------
    /// "+120 shield, regen 6/day": what the part is FOR, in one line, from its numbers.
    static string PartPurpose(ComponentDef c)
    {
        if (c == null) return "";
        if (c.IsWeapon)
        {
            string fam = c.family == WeaponFamily.PlanetBuster ? "siege" : c.family.ToString().ToLowerInvariant();
            if (c.family == WeaponFamily.Hangar) return $"Launches strike craft · {c.damage * c.fireRate:0} dmg/day";
            return $"{c.damage * c.fireRate:0} dmg/day · range {c.range:0} · {fam}{(c.spinal ? " · spinal" : "")}{(c.ionizes ? " · ionizes" : "")}";
        }
        if (c.pdValue > 0f) return $"Point defence {c.pdValue:0} ({c.pd.ToString().ToLowerInvariant()}): shoots down missiles";
        if (c.shield > 0f) return $"+{c.shield:0} shield, regen {c.shieldRegen:0.#}/day";
        if (c.ftlDrive > 0f) return $"FTL drive rating {c.ftlDrive:0.#}: jumps between stars";
        if (c.thrust > 0f) return $"Thrust {c.thrust:0.#}{(c.evasion > 0f ? $" · evasion +{c.evasion * 100f:0}%" : "")}";
        if (c.power < 0f) return $"Makes {-c.power:0.#} power";
        if (c.control > 0f) return $"Control Room: +{c.control * DesignBalance.Current.controlPerRoom:0} control";
        if (c.sensor > 0f) return $"Sensors +{c.sensor:0} · fire control for nearby guns";
        if (c.stealth > 0f) return $"Cloak: hard to see ({c.stealth * 100f:0}%)";
        if (c.labor > 0f) return $"Construction: +{c.labor:0.#} labour";
        if (c.mining > 0f) return $"Mining {c.mining:0.#}";
        if (c.survey > 0f) return $"Survey speed +{c.survey * 100f:0}%";
        if (c.cargo > 0f) return $"Cargo hold: {c.cargo:0} bay{(c.cargo == 1f ? "" : "s")}";
        if (c.hangar > 0f) return $"Hangar: {c.hangar:0.##} squadrons";
        if (c.command > 0f) return $"Fleet command +{c.command:0}";
        if (c.armor > 0f) return $"Armour {c.armor:0}, +{c.hp:0} hull";
        if (c.structure)
        {
            var a = ShipPieces.ArchOf(c);
            bool wing = a == PieceArch.Wing || a == PieceArch.DeltaWing || a == PieceArch.Fin;
            return wing ? "Light structure · lifts evasion" : $"Structure · mass {ShipDesign.TileMass(c):0.##}, no interior";
        }
        if (c.hp > 0f) return $"+{c.hp:0} hull · no interior space";
        string b = c.blurb ?? "";
        int dot = b.IndexOf('.');
        return dot > 0 ? b.Substring(0, dot) : b;
    }

    /// Power, cost and mass per cell, as small chips.
    static string PartChips(ComponentDef c)
    {
        string power = c.power > 0f ? $"{ResourceIcons.Tag(ResourceKind.PowerDraw)}{c.power:0.#}"
                     : c.power < 0f ? $"<color=#4DFF6E>{ResourceIcons.Tag(ResourceKind.Energy)}+{-c.power:0.#}</color>" : "";
        string cost = ResourceIcons.Price(c.metal, c.energy, CostKind.Ship);
        return $"{power}{(power.Length > 0 ? "  " : "")}{cost}  <color=#7F93A8>m</color>{ShipDesign.TileMass(c):0.#}";
    }
}

/// 2026-12-14 designer browser: pointer enter / exit only (the parts browser rows and the info card). Not
/// DesignerCell: that one also takes presses, and the rows are Buttons that must keep their clicks.
public class DesignerPartHover : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    public System.Action onEnter, onExit;
    bool inside;
    public void OnPointerEnter(PointerEventData e) { inside = true; onEnter?.Invoke(); }
    public void OnPointerExit(PointerEventData e) { inside = false; onExit?.Invoke(); }
    // 2026-12-15: a row rebuilt (every search keystroke, a click, a ●) or hidden while the pointer is on it gets
    // no pointer-exit from the EventSystem, so the card kept believing that row was hovered: it stayed up after
    // the pointer had left the list, or (window closed and reopened) came back on its own. Leaving the hierarchy
    // counts as the pointer leaving.
    void OnDisable() { if (inside) { inside = false; onExit?.Invoke(); } }
}
