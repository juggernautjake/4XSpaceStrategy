using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

// The pause / main menu. Opening it pauses the simulation; closing resumes the previous speed.
public class EscapeMenu : MonoBehaviour
{
    public static EscapeMenu Instance;

    GameObject root;
    Button firstButton;

    public bool IsOpen => root != null && root.activeSelf;

    public static void Create(Transform canvas)
    {
        if (Instance != null) return;
        var go = new GameObject("EscapeMenu");
        go.transform.SetParent(canvas, false);
        Instance = go.AddComponent<EscapeMenu>();
        Instance.Build(canvas);
    }

    void Build(Transform canvas)
    {
        // Full-screen dim overlay that blocks the game while paused.
        var dim = UIFactory.Panel(canvas, "EscapeMenu", new Color(0.01f, 0.02f, 0.04f, 0.72f));
        root = dim.gameObject;
        UIFactory.Stretch(dim.rectTransform);
        // Fade in rather than pop (WindowChrome). Screen-sized, so it is flagged as a main view: it fades
        // without the scale-settle, and Escape is left to this menu's own handling (it has no X).
        root.AddComponent<WindowChrome>().isMainView = true;

        // Centred box of options.
        var box = UIFactory.Panel(dim.transform, "Box", UITheme.PanelBg);
        var brt = box.rectTransform;
        brt.anchorMin = brt.anchorMax = new Vector2(0.5f, 0.5f);
        brt.pivot = new Vector2(0.5f, 0.5f);
        brt.sizeDelta = new Vector2(300, 380);
        box.gameObject.AddComponent<Outline>().effectColor = UITheme.AccentDim;
        var vlg = box.gameObject.AddComponent<VerticalLayoutGroup>();
        vlg.padding = new RectOffset(18, 18, 18, 18); vlg.spacing = 10;
        vlg.childControlWidth = true; vlg.childControlHeight = true; vlg.childForceExpandWidth = true;
        vlg.childAlignment = TextAnchor.UpperCenter;

        UIFactory.Label(box.transform, "<b>PAUSED</b>", UITheme.TitleSize, UITheme.Accent, 30).alignment = TMPro.TextAlignmentOptions.Center;

        BuildLights(box.transform);

        firstButton = UIFactory.Button(box.transform, "Resume", Close, 40);
        UIFactory.HoverTint(firstButton);
        UIFactory.HoverTint(UIFactory.Button(box.transform, "New Game", NewGame, 40));
        // Open, not Toggle: pressing Save while the window is already up (from Load, say) must not shut it.
        UIFactory.HoverTint(UIFactory.Button(box.transform, "Save", () => { SaveLoadMenu.Instance?.Open(); }, 40));
        UIFactory.HoverTint(UIFactory.Button(box.transform, "Load", () => { SaveLoadMenu.Instance?.Open(); }, 40));
        UIFactory.HoverTint(UIFactory.Button(box.transform, "Settings", () => { SettingsWindow.Instance?.Open(); }, 40));
        UIFactory.HoverTint(UIFactory.Button(box.transform, "Exit", Exit, 40), new Color(0.40f, 0.17f, 0.17f, 1f));

        root.SetActive(false);
    }

    void BuildLights(Transform parent)
    {
        var row = UIFactory.NewUI(parent, "Lights");
        UIFactory.AddLayout(row, 16);
        var hl = row.AddComponent<HorizontalLayoutGroup>();
        hl.spacing = 8; hl.childAlignment = TextAnchor.MiddleCenter;
        hl.childControlWidth = true; hl.childControlHeight = true; hl.childForceExpandWidth = false;

        Color[] palette = { UITheme.Good, UITheme.Accent, UITheme.Warn, UITheme.Good, UITheme.Accent, UITheme.Bad, UITheme.Good };
        var dots = new Image[palette.Length];
        for (int i = 0; i < palette.Length; i++)
        {
            var d = UIFactory.Panel(row.transform, "Dot", palette[i]);
            var le = d.gameObject.AddComponent<LayoutElement>();
            le.preferredWidth = 10; le.preferredHeight = 10; le.minWidth = 10; le.minHeight = 10;
            dots[i] = d;
        }
        var bl = row.AddComponent<BlinkingLights>();
        bl.lights = dots;
    }

    // NOT DURING GENERATION.
    //
    // `Galaxy` is assigned and the start menu is closed roughly HALFWAY through the load, so without the
    // third clause Escape opens the pause menu over the loading screen — on top of it, since Open() calls
    // SetAsLastSibling — with Save, Load and New Game all live. Saving there captured the galaxy mid-
    // cinematic, with every system flagged as concealed by the genesis sequence; loading or starting
    // another game there ran a second generation into the middle of the first one. The loading screen is
    // not a state the player is meant to be able to act from.
    public static bool GameRunning => GameManager.Instance != null && GameManager.Instance.Galaxy != null
                               && !GameManager.Instance.IsGenerating
                               && !(StartMenu.Instance != null && StartMenu.Instance.IsOpen);

    void Update()
    {
        // Esc opens the pause menu only once a game is actually running (the start menu handles launch).
        //
        // ...and never while a prompt is using Escape to mean "abandon what I was typing". A dialog
        // that dismisses itself AND pauses the game is answering one keypress twice.
        if (NamePrompt.SwallowsEscape) return;
        if (SaveLoadMenu.SwallowsEscape) return;   // Esc cancelling an Overwrite / Delete confirm
        if (HomeworldOnboardingUI.SwallowsEscape) return;
        if (PlanetViewWindow.SwallowsEscape) return;   // Esc restoring a maximised map pane
        if (ShipDesignerWindow.SwallowsEscape) return; // Esc leaving the designer's View 3D
        if (ShipDesignerWindow.BrowserSwallowsEscape) return; // 2026-12-14: Esc clearing the designer's parts search
        if (VictoryPopup.SwallowsEscape) return;   // 2026-12-20: Esc = "keep playing" on the victory popup
        if (LoadingFiesta.Active) return;   // the fiesta owns every key until it ends
        if (GroundCombatSandbox.SwallowsEscape) return;   // 2026-12-18: Esc pauses the ground battle instead
        if (SpaceBattleSandbox.OwnsCamera) return;        // 2026-12-18: ...and the space battle / station takeover
        if (!Input.GetKeyDown(KeyCode.Escape)) return;
        // Escape is the map tools' cancel key too (a fleet move being aimed, a patrol being drawn). When
        // they run first they have already disarmed; this covers the order where this runs first.
        if (FleetMovementController.Instance != null && FleetMovementController.Instance.IsTargeting) return;
        if (PatrolTool.Instance != null && PatrolTool.Instance.IsArming) return;
        if (OrbitalPlacementTool.Busy) return;   // Esc cancels a structure placement (2026-12-10)

        // ONE THING PER KEYPRESS, TOP DOWN. An open window closes before the pause menu opens; with the
        // menu up, a window opened FROM it (Settings, Save / Load) closes before the menu does. Only when
        // there is nothing left over the game does Escape mean "pause". Not during generation, where
        // Escape is the intro's Skip (GenesisSequence).
        bool generating = GameManager.Instance != null && GameManager.Instance.IsGenerating;
        if (!generating)
        {
            if (ContextMenu.Instance != null && ContextMenu.Instance.IsOpen) { ContextMenu.Instance.Hide(); return; }
            var top = WindowChrome.Topmost(IsOpen ? openedAt : float.NegativeInfinity);
            if (top != null) { top.CloseViaButton(); return; }
        }

        if (IsOpen || GameRunning) Toggle();
    }

    float openedAt = float.NegativeInfinity;

    public void Toggle() { if (root.activeSelf) Close(); else Open(); }

    public void Open()
    {
        if (!GameRunning) return;   // no game yet -> the start menu is showing
        TimeControl.Pause();
        openedAt = Time.unscaledTime;
        root.SetActive(true);
        root.GetComponent<RectTransform>().SetAsLastSibling();
        // Give the menu keyboard focus so WASD / arrows navigate the options.
        if (firstButton != null && EventSystem.current != null)
            EventSystem.current.SetSelectedGameObject(firstButton.gameObject);
    }

    public void Close()
    {
        root.SetActive(false);
        TimeControl.Resume();
        if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
    }

    void NewGame()
    {
        // Open the galaxy generation menu (systems + avg planets).
        GenerationMenu.Instance?.Open();
    }

    void Exit()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }
}
