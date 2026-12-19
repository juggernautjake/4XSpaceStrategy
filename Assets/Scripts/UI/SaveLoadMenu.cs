using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using TMPro;

// Named save management: type a name and Save, or Load/Delete any existing save. Multiple saves
// per game are supported — each is its own file.
//
// ---- BANNERS AND OVERWRITE (2026-12-09) --------------------------------------------------------
//
// Each existing save is ONE full-size button (the banner): hover lightens it, press darkens it, and a
// click selects it — accent frame — and copies its title into the name box, so Save overwrites it.
// Load and Delete are smaller buttons laid on the banner's right end. They are the banner's CHILDREN,
// so they draw over it and win the raycast, and a click on them goes to their own handler, never up
// to the banner's.
//
// The highlight means "Save will write over this one": typing a name that matches an existing save
// (SaveSystem.FileKey, case-insensitive — the file the save would land in) highlights it, typing
// anything else clears it. Saving onto an existing save asks "Overwrite Save?" first; a new name
// saves straight away. Delete asks too. The confirm is a modal inside this window: Escape and Cancel
// close it (SwallowsEscape keeps that keypress from also closing the window or opening the pause
// menu), Enter or the red button accepts.
public class SaveLoadMenu : MonoBehaviour
{
    public static SaveLoadMenu Instance;

    GameObject root;
    TMP_InputField nameInput;
    RectTransform list;
    TMP_Text status;

    // ---- the banners ----
    class SaveRow
    {
        public SaveHeader header;
        public UnityEngine.UI.Button button;
        public GameObject frame;   // the selected-state border
    }
    readonly List<SaveRow> rows = new List<SaveRow>();
    List<SaveHeader> listed = new List<SaveHeader>();
    SaveHeader selected;

    static readonly Color RowHover    = new Color(0.14f, 0.21f, 0.30f, 0.95f);
    static readonly Color RowPressed  = new Color(0.20f, 0.33f, 0.47f, 1.00f);
    static readonly Color RowSelected = new Color(0.11f, 0.23f, 0.35f, 0.95f);
    static readonly Color DangerBg    = new Color(0.55f, 0.16f, 0.16f, 1.00f);
    static readonly Color DangerHover = new Color(0.72f, 0.22f, 0.22f, 1.00f);
    static readonly Color DangerPress = new Color(0.86f, 0.30f, 0.30f, 1.00f);

    // ---- the confirm modal ----
    GameObject confirmRoot;
    TMP_Text confirmTitle;
    TMP_Text confirmBody;
    TMP_Text confirmOkLabel;
    System.Action confirmAction;
    int confirmOpenedOnFrame = -1;
    int confirmClosedOnFrame = -1;

    /// The overwrite / delete confirm is showing.
    public static bool ConfirmOpen
        => Instance != null && Instance.confirmRoot != null && Instance.confirmRoot.activeInHierarchy;

    /// Open, or closed on this very frame — so the Escape that dismisses the confirm does not also close
    /// the window or open the pause menu (EscapeMenu checks this). Same idea as NamePrompt.SwallowsEscape.
    public static bool SwallowsEscape
        => Instance != null && (ConfirmOpen || Instance.confirmClosedOnFrame == Time.frameCount);

    public static void Create(Transform parent)
    {
        if (Instance != null) return;
        var go = new GameObject("SaveLoadMenu");
        go.transform.SetParent(parent, false);
        Instance = go.AddComponent<SaveLoadMenu>();
        Instance.Build(parent);
    }

    void Build(Transform parent)
    {
        var content = UIFactory.Window(parent, "Save / Load", new Vector2(520, 560), out root, out _);
        root.GetComponent<RectTransform>().anchoredPosition = Vector2.zero;

        UIFactory.VerticalLayout(content, 8);

        UIFactory.Label(content, "Save current game", UITheme.HeaderSize, UITheme.Accent, 22);
        nameInput = UIFactory.InputField(content, "Enter a save name…", DefaultName());
        // Enter in the name box saves, as it would anywhere else a name is typed.
        nameInput.onSubmit.AddListener(_ => DoSave());
        // A name that matches an existing save highlights it (Save will overwrite it); anything else clears it.
        nameInput.onValueChanged.AddListener(OnNameChanged);

        UIFactory.HoverTint(UIFactory.Button(content, "Save", DoSave, 32));

        status = UIFactory.Label(content, "", UITheme.SmallSize, UITheme.Good, 18);

        UIFactory.Label(content, "Existing saves", UITheme.HeaderSize, UITheme.Accent, 22);

        var holder = UIFactory.NewUI(content, "ListHolder").GetComponent<RectTransform>();
        // Takes whatever height the window has left (and grows when the window is resized) rather than a
        // fixed 340 — which, added to the rows above, ran past the bottom of the 560px window.
        var holderLE = UIFactory.AddLayout(holder.gameObject, 220, 120);
        holderLE.flexibleHeight = 1f;
        UIFactory.ScrollView(holder, out list);

        // Built last, so it is the window's last child: drawn over everything, title bar and X included,
        // and it swallows every click meant for the window while it is up.
        BuildConfirm();

        root.SetActive(false);
    }

    void BuildConfirm()
    {
        var overlay = UIFactory.Panel(root.transform, "ConfirmOverlay", new Color(0f, 0f, 0f, 0.62f));
        UIFactory.Stretch(overlay.rectTransform);
        confirmRoot = overlay.gameObject;

        var box = UIFactory.Panel(overlay.transform, "ConfirmBox", UITheme.PanelBg);
        var brt = box.rectTransform;
        brt.anchorMin = brt.anchorMax = new Vector2(0.5f, 0.5f);
        brt.pivot = new Vector2(0.5f, 0.5f);
        brt.sizeDelta = new Vector2(400, 190);
        brt.anchoredPosition = Vector2.zero;
        var boxOutline = box.gameObject.AddComponent<Outline>();
        boxOutline.effectColor = UITheme.Bad;
        boxOutline.effectDistance = new Vector2(1.5f, -1.5f);
        UIFactory.VerticalLayout(brt, 10, new RectOffset(18, 18, 14, 14));
        // Height follows the text, so a long save name or summary never runs out of the box.
        var fit = box.gameObject.AddComponent<ContentSizeFitter>();
        fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        confirmTitle = UIFactory.Label(brt, "Overwrite Save?", UITheme.HeaderSize, UITheme.Warn, 24);
        confirmBody = UIFactory.WrapText(brt, "", UITheme.SmallSize, UITheme.Text);

        var buttons = UIFactory.NewUI(brt, "Buttons");
        UIFactory.AddLayout(buttons, 32f);
        var h = buttons.AddComponent<HorizontalLayoutGroup>();
        h.spacing = 8;
        h.childControlWidth = true; h.childControlHeight = true; h.childForceExpandWidth = true;

        UIFactory.HoverTint(UIFactory.Button(buttons.transform, "Cancel", CancelConfirm, 30f));

        var ok = UIFactory.Button(buttons.transform, "Overwrite", AcceptConfirm, 30f);
        // Image white so the ColorBlock alone sets the colour (the tint multiplies the image colour).
        ok.GetComponent<Image>().color = Color.white;
        var okc = ok.colors;
        okc.normalColor = DangerBg;
        okc.highlightedColor = DangerHover;
        okc.pressedColor = DangerPress;
        okc.selectedColor = DangerBg;
        okc.fadeDuration = 0.08f;
        ok.colors = okc;
        confirmOkLabel = ok.GetComponentInChildren<TMP_Text>();

        confirmRoot.SetActive(false);
    }

    string DefaultName()
    {
        var star = GameManager.Instance != null && GameManager.Instance.CurrentStar != null
            ? GameManager.Instance.CurrentStar.type.ToString() : "System";
        return $"{star} save";
    }

    public void Toggle()
    {
        HideConfirm();
        bool show = !root.activeSelf;
        root.SetActive(show);
        if (show) { RefreshList(); root.GetComponent<RectTransform>().SetAsLastSibling(); }
    }

    /// Show (never hide) — for menu buttons, where a second press must not close the window.
    public void Open()
    {
        HideConfirm();
        if (!root.activeSelf) { status.text = ""; root.SetActive(true); }
        RefreshList();
        root.GetComponent<RectTransform>().SetAsLastSibling();
        // Already open (from before the pause menu): re-raise it for Escape too, or Esc shuts the menu first.
        var chrome = root.GetComponent<WindowChrome>();
        if (chrome != null) chrome.Focus();
    }

    void Update()
    {
        if (confirmRoot == null || !confirmRoot.activeSelf) return;
        // The window went away under it (X, HUD toggle, Escape ladder): drop the question with it.
        if (root == null || !root.activeSelf) { HideConfirm(); return; }
        if (Input.GetKeyDown(KeyCode.Escape)) { CancelConfirm(); return; }
        // Not on the frame it opened: the Enter that submitted the name box is still "down" this frame.
        if (Time.frameCount == confirmOpenedOnFrame) return;
        if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)) AcceptConfirm();
    }

    void DoSave()
    {
        if (ConfirmOpen) return;

        // The opening owns nothing until the capitol is down, and the loader treats the first player
        // world in the home system as the capital — so there is nothing yet that a save could restore.
        if (HomeworldOnboarding.BlocksSaving)
        {
            status.text = "Choose your homeworld and place its capitol before saving.";
            if (SimpleAudio.Instance != null) SimpleAudio.Instance.PlayNotify(NotifKind.Danger);
            return;
        }

        string name = string.IsNullOrWhiteSpace(nameInput.text) ? DefaultName() : nameInput.text.Trim();

        // Read the folder fresh rather than trusting the list on screen: the question is whether a file
        // is about to be replaced, and the list may be older than the last save.
        var existing = Match(SaveSystem.ListSaves(), name);
        if (existing != null) { AskOverwrite(existing); return; }

        WriteSave(name, null);
    }

    void AskOverwrite(SaveHeader target)
    {
        if (SimpleAudio.Instance != null) SimpleAudio.Instance.PlayNotify(NotifKind.Danger);
        ShowConfirm("Overwrite Save?",
            $"{Describe(target)}\n\nSaving replaces this save with the current game. This can't be undone.",
            "Overwrite",
            () => WriteSave(target.saveName, target));
    }

    void AskDelete(SaveHeader target)
    {
        if (SimpleAudio.Instance != null) SimpleAudio.Instance.PlayNotify(NotifKind.Danger);
        ShowConfirm("Delete Save?",
            $"{Describe(target)}\n\nThe save file is deleted. This can't be undone.",
            "Delete",
            () => DoDelete(target));
    }

    static string Describe(SaveHeader g)
        => $"<b><noparse>{g.saveName}</noparse></b>\n<size=12><color=#8FA4BE><noparse>{g.summary}</noparse>\n" +
           $"Saved {FriendlyDate(g.savedAtIso)}</color></size>";

    /// `replacing`: the save being overwritten (null for a new name). The title written is the existing
    /// save's own, and it is written into that save's OWN file (replacing.fileName) — not the file its
    /// title maps to, which for a save renamed on disk could be a different save, clobbered unasked.
    /// So an overwrite never creates a duplicate and never needs to delete anything.
    void WriteSave(string name, SaveHeader replacing)
    {
        if (HomeworldOnboarding.BlocksSaving) return;
        if (StrategicBattle.Active) { status.text = "A battle is being fought. Saving is disabled until it ends."; return; }   // 2026-12-18
        var game = GameStateSerializer.Capture(name);   // fresh savedAtIso and summary
        // Temp file swapped in: a failed write leaves the old save intact.
        if (!SaveSystem.Save(game, replacing != null ? replacing.fileName : null))
        {
            status.text = $"Could not save '{name}'.";
            if (SimpleAudio.Instance != null) SimpleAudio.Instance.PlayNotify(NotifKind.Danger);
            return;
        }

        if (SimpleAudio.Instance != null) SimpleAudio.Instance.PlaySave();
        Autosave.NoteSaved();   // 2026-12-18: a fresh manual save restarts the autosave clock
        status.text = replacing != null ? $"Overwrote '{name}'." : $"Saved '{name}'.";
        RefreshList();
    }

    /// The listed save that a save called `name` would land on: same file key, or the same title.
    static SaveHeader Match(List<SaveHeader> saves, string name)
    {
        if (saves == null || string.IsNullOrWhiteSpace(name)) return null;
        string trimmed = name.Trim();
        string key = SaveSystem.FileKey(trimmed);
        for (int i = 0; i < saves.Count; i++)
        {
            var s = saves[i];
            if (string.Equals(s.fileName, key, System.StringComparison.OrdinalIgnoreCase)
                || string.Equals(s.saveName, trimmed, System.StringComparison.OrdinalIgnoreCase))
                return s;
        }
        return null;
    }

    void OnNameChanged(string text)
    {
        var m = Match(listed, text);
        if (m != selected) Select(m);
    }

    void Select(SaveHeader h)
    {
        selected = h;
        for (int i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            bool on = h != null && r.header == h;
            if (r.frame != null) r.frame.SetActive(on);
            if (r.button == null) continue;
            var c = r.button.colors;
            c.normalColor = on ? RowSelected : UITheme.RowBg;
            c.selectedColor = c.normalColor;
            r.button.colors = c;
        }
    }

    void OnBannerClicked(SaveHeader g)
    {
        if (SimpleAudio.Instance != null) SimpleAudio.Instance.PlayClick();
        if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
        // Setting the text fires OnNameChanged, which matches this same save; Select first anyway so a
        // title that does not round-trip through its file name still highlights.
        Select(g);
        nameInput.text = g.saveName;
        if (selected != g) Select(g);
        status.text = $"Selected '{g.saveName}' — Save will overwrite it.";
    }

    void RefreshList()
    {
        for (int i = list.childCount - 1; i >= 0; i--) Destroy(list.GetChild(i).gameObject);
        rows.Clear();
        selected = null;

        listed = SaveSystem.ListSaves();
        if (listed.Count == 0)
        {
            UIFactory.Label(list, "No saves yet.", UITheme.SmallSize, UITheme.SubText, 20);
            return;
        }

        foreach (var g in listed)
            BuildRow(g);

        // Re-highlight whatever the name box currently points at (after a save: the save just written).
        Select(Match(listed, nameInput.text));
    }

    void BuildRow(SaveHeader g)
    {
        var header = g;   // captured by the listeners below

        // The banner: one full-size button. The image is white so the ColorBlock alone sets its colour.
        var banner = UIFactory.Panel(list, "SaveBanner", Color.white);
        UIFactory.AddLayout(banner.gameObject, 58);
        var btn = banner.gameObject.AddComponent<UnityEngine.UI.Button>();
        btn.targetGraphic = banner;
        var bc = btn.colors;
        bc.normalColor = UITheme.RowBg;
        bc.highlightedColor = RowHover;
        bc.pressedColor = RowPressed;
        bc.selectedColor = UITheme.RowBg;
        bc.disabledColor = UITheme.RowBg;
        bc.colorMultiplier = 1f;
        bc.fadeDuration = 0.08f;
        btn.colors = bc;
        btn.navigation = new UnityEngine.UI.Navigation { mode = UnityEngine.UI.Navigation.Mode.None };
        btn.onClick.AddListener(() => OnBannerClicked(header));
        banner.gameObject.AddComponent<ButtonHoverSound>();

        // Selected state: an accent frame, thicker on the left. Separate images rather than an Outline,
        // because the button's tint multiplies everything the banner's own graphic draws.
        var frame = UIFactory.NewUI(banner.transform, "SelectFrame");
        UIFactory.Stretch(frame.GetComponent<RectTransform>());
        FrameEdge(frame.transform, new Vector2(0, 1), new Vector2(1, 1), new Vector2(0, -2), Vector2.zero);
        FrameEdge(frame.transform, new Vector2(0, 0), new Vector2(1, 0), Vector2.zero, new Vector2(0, 2));
        FrameEdge(frame.transform, new Vector2(0, 0), new Vector2(0, 1), Vector2.zero, new Vector2(4, 0));
        FrameEdge(frame.transform, new Vector2(1, 0), new Vector2(1, 1), new Vector2(-2, 0), Vector2.zero);
        frame.SetActive(false);

        // 2026-12-18: autosaves and the quicksave carry a small tag, so they read apart from named saves.
        string tag = Autosave.IsAutosaveName(g.saveName) ? "  <size=10><color=#7FD0FF>AUTO</color></size>"
                   : Autosave.IsQuicksaveName(g.saveName) ? "  <size=10><color=#FFC857>QUICK</color></size>" : "";
        var info = UIFactory.Text(banner.transform,
            $"<b><noparse>{g.saveName}</noparse></b>{tag}\n<size=11><color=#8FA4BE><noparse>{g.summary}</noparse>  ·  {FriendlyDate(g.savedAtIso)}</color></size>",
            UITheme.SmallSize, UITheme.Text, TextAlignmentOptions.Left);
        var irt = info.rectTransform;
        irt.anchorMin = new Vector2(0, 0); irt.anchorMax = new Vector2(1, 1);
        irt.offsetMin = new Vector2(10, 0); irt.offsetMax = new Vector2(-150, 0);

        // Load and Delete: children of the banner, created after it, so they draw over it and take the
        // click themselves — it never reaches the banner.
        var load = UIFactory.Button(banner.transform, "Load", () => DoLoad(header), 26);
        var lrt = load.GetComponent<RectTransform>();
        lrt.anchorMin = new Vector2(1, 0.5f); lrt.anchorMax = new Vector2(1, 0.5f);
        lrt.pivot = new Vector2(1, 0.5f); lrt.sizeDelta = new Vector2(66, 30); lrt.anchoredPosition = new Vector2(-78, 0);
        load.GetComponent<LayoutElement>().ignoreLayout = true;
        UIFactory.HoverTint(load);

        var del = UIFactory.Button(banner.transform, "Delete", () => AskDelete(header), 26);
        var drt = del.GetComponent<RectTransform>();
        drt.anchorMin = new Vector2(1, 0.5f); drt.anchorMax = new Vector2(1, 0.5f);
        drt.pivot = new Vector2(1, 0.5f); drt.sizeDelta = new Vector2(66, 30); drt.anchoredPosition = new Vector2(-6, 0);
        del.GetComponent<LayoutElement>().ignoreLayout = true;
        var dc = del.colors; dc.normalColor = new Color(0.4f, 0.15f, 0.15f); dc.highlightedColor = new Color(0.6f, 0.22f, 0.22f); del.colors = dc;

        rows.Add(new SaveRow { header = g, button = btn, frame = frame });
    }

    static void FrameEdge(Transform parent, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax)
    {
        var e = UIFactory.Panel(parent, "Edge", UITheme.Accent);
        e.raycastTarget = false;
        var ert = e.rectTransform;
        ert.anchorMin = anchorMin; ert.anchorMax = anchorMax;
        ert.offsetMin = offsetMin; ert.offsetMax = offsetMax;
    }

    // PERF (2026-12-14): a load is the longest single frame in the game, and until now it showed up only
    // as an anonymous hitch. Load.DoLoad is the whole click; Load.Read is the file read + JSON parse, and
    // GameStateSerializer.Apply carries its own Load.Apply.* sections for the rebuild after it.
    static readonly PerfSection PerfDoLoad = PerfProbe.Section("Load.DoLoad");
    static readonly PerfSection PerfRead = PerfProbe.Section("Load.Read");

    void DoLoad(SaveHeader h)
    {
        if (ConfirmOpen) return;
        using var perf = PerfDoLoad.Measure();
        string name = h.saveName;
        SaveGame g;
        using (PerfRead.Measure()) g = SaveSystem.Load(string.IsNullOrEmpty(h.fileName) ? name : h.fileName);
        if (g == null) { status.text = $"Could not load '{name}'."; return; }
        GameStateSerializer.Apply(g);
        if (SimpleAudio.Instance != null) SimpleAudio.Instance.PlayLoad();
        status.text = $"Loaded '{name}'.";
        root.SetActive(false);
        if (StartMenu.Instance != null) StartMenu.Instance.Close();     // in case we loaded from the main menu
        if (EscapeMenu.Instance != null) EscapeMenu.Instance.Close();
        TimeControl.Resume();
    }

    void DoDelete(SaveHeader h)
    {
        SaveSystem.Delete(string.IsNullOrEmpty(h.fileName) ? h.saveName : h.fileName);
        status.text = $"Deleted '{h.saveName}'.";
        RefreshList();
    }

    // ---- confirm modal ----

    void ShowConfirm(string title, string body, string okLabel, System.Action onOk)
    {
        confirmAction = onOk;
        confirmTitle.text = title;
        confirmBody.text = body;
        if (confirmOkLabel != null) confirmOkLabel.text = okLabel;
        // The name box keeps no focus under a modal, or the next keystrokes would edit it unseen.
        nameInput.DeactivateInputField();
        if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
        confirmRoot.SetActive(true);
        confirmRoot.transform.SetAsLastSibling();
        confirmOpenedOnFrame = Time.frameCount;
    }

    void HideConfirm()
    {
        confirmAction = null;
        if (confirmRoot != null && confirmRoot.activeSelf)
        {
            confirmRoot.SetActive(false);
            confirmClosedOnFrame = Time.frameCount;
        }
    }

    void AcceptConfirm()
    {
        var act = confirmAction;
        HideConfirm();
        if (act != null) act();
    }

    void CancelConfirm()
    {
        HideConfirm();
        status.text = "Cancelled.";
    }

    /// Local "yyyy-MM-dd HH:mm" from the save's ISO stamp (written as UTC).
    static string FriendlyDate(string iso)
    {
        if (string.IsNullOrEmpty(iso)) return "";
        System.DateTime dt;
        if (System.DateTime.TryParse(iso, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out dt))
            return dt.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        return ShortDate(iso);
    }

    static string ShortDate(string iso)
    {
        if (string.IsNullOrEmpty(iso)) return "";
        return iso.Length >= 16 ? iso.Substring(0, 16).Replace('T', ' ') : iso;
    }
}
