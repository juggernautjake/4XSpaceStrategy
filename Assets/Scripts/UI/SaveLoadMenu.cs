using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

// Named save management: type a name and Save, or Load/Delete any existing save. Multiple saves
// per game are supported — each is its own file.
public class SaveLoadMenu : MonoBehaviour
{
    public static SaveLoadMenu Instance;

    GameObject root;
    TMP_InputField nameInput;
    RectTransform list;
    TMP_Text status;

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

        UIFactory.HoverTint(UIFactory.Button(content, "Save", DoSave, 32));

        status = UIFactory.Label(content, "", UITheme.SmallSize, UITheme.Good, 18);

        UIFactory.Label(content, "Existing saves", UITheme.HeaderSize, UITheme.Accent, 22);

        var holder = UIFactory.NewUI(content, "ListHolder").GetComponent<RectTransform>();
        // Takes whatever height the window has left (and grows when the window is resized) rather than a
        // fixed 340 — which, added to the rows above, ran past the bottom of the 560px window.
        var holderLE = UIFactory.AddLayout(holder.gameObject, 220, 120);
        holderLE.flexibleHeight = 1f;
        UIFactory.ScrollView(holder, out list);

        root.SetActive(false);
    }

    string DefaultName()
    {
        var star = GameManager.Instance != null && GameManager.Instance.CurrentStar != null
            ? GameManager.Instance.CurrentStar.type.ToString() : "System";
        return $"{star} save";
    }

    public void Toggle()
    {
        bool show = !root.activeSelf;
        root.SetActive(show);
        if (show) { RefreshList(); root.GetComponent<RectTransform>().SetAsLastSibling(); }
    }

    /// Show (never hide) — for menu buttons, where a second press must not close the window.
    public void Open()
    {
        if (!root.activeSelf) { status.text = ""; root.SetActive(true); }
        RefreshList();
        root.GetComponent<RectTransform>().SetAsLastSibling();
        // Already open (from before the pause menu): re-raise it for Escape too, or Esc shuts the menu first.
        var chrome = root.GetComponent<WindowChrome>();
        if (chrome != null) chrome.Focus();
    }

    void DoSave()
    {
        // The opening owns nothing until the capitol is down, and the loader treats the first player
        // world in the home system as the capital — so there is nothing yet that a save could restore.
        if (HomeworldOnboarding.BlocksSaving)
        {
            status.text = "Choose your homeworld and place its capitol before saving.";
            SimpleAudio.Instance?.PlayNotify(NotifKind.Danger);
            return;
        }

        string name = string.IsNullOrWhiteSpace(nameInput.text) ? DefaultName() : nameInput.text.Trim();

        // If a save with this name already exists, confirm before overwriting it.
        if (SaveExists(name))
        {
            status.text = $"'{name}' already exists — confirm overwrite.";
            SimpleAudio.Instance?.PlayNotify(NotifKind.Danger);
            ContextMenu.Instance?.Show(Input.mousePosition, new List<ContextMenu.Option>
            {
                new ContextMenu.Option($"Overwrite '{name}'", () => WriteSave(name)),
                new ContextMenu.Option("Cancel", () => { status.text = "Save cancelled."; })
            });
            return;
        }

        WriteSave(name);
    }

    void WriteSave(string name)
    {
        var game = GameStateSerializer.Capture(name);
        SaveSystem.Save(game);
        SimpleAudio.Instance?.PlaySave();
        status.text = $"Saved '{name}'.";
        RefreshList();
    }

    bool SaveExists(string name)
    {
        foreach (var g in SaveSystem.ListSaves())
            if (string.Equals(g.saveName, name, System.StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    void RefreshList()
    {
        for (int i = list.childCount - 1; i >= 0; i--) Destroy(list.GetChild(i).gameObject);

        var saves = SaveSystem.ListSaves();
        if (saves.Count == 0)
        {
            UIFactory.Label(list, "No saves yet.", UITheme.SmallSize, UITheme.SubText, 20);
            return;
        }

        foreach (var g in saves)
            BuildRow(g);
    }

    void BuildRow(SaveHeader g)
    {
        var row = UIFactory.Panel(list, "Row", UITheme.RowBg);
        UIFactory.AddLayout(row.gameObject, 58);

        var info = UIFactory.Text(row.transform, $"<b>{g.saveName}</b>\n<size=11><color=#8FA4BE>{g.summary}  ·  {ShortDate(g.savedAtIso)}</color></size>",
            UITheme.SmallSize, UITheme.Text, TextAlignmentOptions.Left);
        var irt = info.rectTransform;
        irt.anchorMin = new Vector2(0, 0); irt.anchorMax = new Vector2(1, 1);
        irt.offsetMin = new Vector2(8, 0); irt.offsetMax = new Vector2(-150, 0);

        var load = UIFactory.Button(row.transform, "Load", () => DoLoad(g.saveName), 26);
        var lrt = load.GetComponent<RectTransform>();
        lrt.anchorMin = new Vector2(1, 0.5f); lrt.anchorMax = new Vector2(1, 0.5f);
        lrt.pivot = new Vector2(1, 0.5f); lrt.sizeDelta = new Vector2(66, 30); lrt.anchoredPosition = new Vector2(-78, 0);
        load.GetComponent<LayoutElement>().ignoreLayout = true;

        var del = UIFactory.Button(row.transform, "Delete", () => DoDelete(g.saveName), 26);
        var drt = del.GetComponent<RectTransform>();
        drt.anchorMin = new Vector2(1, 0.5f); drt.anchorMax = new Vector2(1, 0.5f);
        drt.pivot = new Vector2(1, 0.5f); drt.sizeDelta = new Vector2(66, 30); drt.anchoredPosition = new Vector2(-6, 0);
        del.GetComponent<LayoutElement>().ignoreLayout = true;
        var dc = del.colors; dc.normalColor = new Color(0.4f, 0.15f, 0.15f); del.colors = dc;
    }

    void DoLoad(string name)
    {
        var g = SaveSystem.Load(name);
        if (g == null) { status.text = $"Could not load '{name}'."; return; }
        GameStateSerializer.Apply(g);
        SimpleAudio.Instance?.PlayLoad();
        status.text = $"Loaded '{name}'.";
        root.SetActive(false);
        StartMenu.Instance?.Close();     // in case we loaded from the main menu
        EscapeMenu.Instance?.Close();
        TimeControl.Resume();
    }

    void DoDelete(string name)
    {
        SaveSystem.Delete(name);
        status.text = $"Deleted '{name}'.";
        RefreshList();
    }

    static string ShortDate(string iso)
    {
        if (string.IsNullOrEmpty(iso)) return "";
        return iso.Length >= 16 ? iso.Substring(0, 16).Replace('T', ' ') : iso;
    }
}
