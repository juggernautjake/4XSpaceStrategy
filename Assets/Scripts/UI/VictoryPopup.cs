using UnityEngine;
using UnityEngine.UI;
using TMPro;

// The "you have won" modal. Built once (hidden) in GameBootstrap; Show(condition) fills it in, pauses
// the game and brings it to the front. Two choices, matching the request: keep playing, or leave to
// the main menu. Structure follows EscapeMenu — a full-screen dim overlay with a centred box.
public class VictoryPopup : MonoBehaviour
{
    public static VictoryPopup Instance;

    GameObject root;
    TMP_Text titleText, bodyText;

    public bool IsOpen => root != null && root.activeSelf;

    // Lets EscapeMenu leave Escape to this popup while it is up (it closes on "keep playing").
    public static bool SwallowsEscape => Instance != null && Instance.IsOpen;

    public static void Create(Transform canvas)
    {
        if (Instance != null) return;
        var go = new GameObject("VictoryPopup");
        go.transform.SetParent(canvas, false);
        Instance = go.AddComponent<VictoryPopup>();
        Instance.Build(canvas);
    }

    void Build(Transform canvas)
    {
        var dim = UIFactory.Panel(canvas, "VictoryPopup", new Color(0.01f, 0.02f, 0.04f, 0.78f));
        root = dim.gameObject;
        UIFactory.Stretch(dim.rectTransform);
        root.AddComponent<WindowChrome>().isMainView = true;

        var box = UIFactory.Panel(dim.transform, "Box", UITheme.PanelBg);
        var brt = box.rectTransform;
        brt.anchorMin = brt.anchorMax = new Vector2(0.5f, 0.5f);
        brt.pivot = new Vector2(0.5f, 0.5f);
        brt.sizeDelta = new Vector2(440, 300);
        box.gameObject.AddComponent<Outline>().effectColor = UITheme.Good;
        var vlg = box.gameObject.AddComponent<VerticalLayoutGroup>();
        vlg.padding = new RectOffset(24, 24, 22, 22); vlg.spacing = 14;
        vlg.childControlWidth = true; vlg.childControlHeight = true; vlg.childForceExpandWidth = true;
        vlg.childAlignment = TextAnchor.UpperCenter;

        titleText = UIFactory.Label(box.transform, "<b>VICTORY</b>", UITheme.TitleSize + 6, UITheme.Good, 36);
        titleText.alignment = TextAlignmentOptions.Center;

        bodyText = UIFactory.Text(box.transform, "", 15, Color.white, TextAlignmentOptions.Center);
        var bodyLe = bodyText.gameObject.AddComponent<LayoutElement>();
        bodyLe.flexibleHeight = 1; bodyLe.minHeight = 90;

        UIFactory.HoverTint(UIFactory.Button(box.transform, "Continue Playing", KeepPlaying, 40));
        UIFactory.HoverTint(UIFactory.Button(box.transform, "Exit to Main Menu", ToMenu, 40),
                            new Color(0.40f, 0.17f, 0.17f, 1f));

        root.SetActive(false);
    }

    public void Show(VictoryCondition c)
    {
        if (root == null) return;
        titleText.text = $"<b>VICTORY</b>\n<size=70%>{Victory.Name(c)}</size>";
        bodyText.text = $"You have met the <b>{Victory.Name(c)}</b> victory condition.\n\n" +
                        $"{Victory.Blurb(c)}\n\nKeep playing, or leave to the main menu?";
        TimeControl.Pause();
        root.SetActive(true);
        root.GetComponent<RectTransform>().SetAsLastSibling();
    }

    void KeepPlaying()
    {
        root.SetActive(false);
        TimeControl.Resume();
    }

    void ToMenu()
    {
        root.SetActive(false);
        // Leave the game paused behind the menu, exactly as the pause menu's New Game path does.
        StartMenu.Instance?.Open();
    }

    void Update()
    {
        if (IsOpen && Input.GetKeyDown(KeyCode.Escape)) KeepPlaying();
    }
}
