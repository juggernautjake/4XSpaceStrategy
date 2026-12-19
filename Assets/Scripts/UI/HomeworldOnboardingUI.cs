using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

// The opening's screens (see HomeworldOnboarding): the instruction banner across the bottom of the screen
// and the naming window. Choosing a world no longer pops an "Are you sure?" dialog (2026-12-09): a click
// opens the world's surface view, whose side panel is the confirmation card (PlanetViewChooseWorld.cs) —
// "Settle here" opens the naming window (the old dialog's Yes), "Keep looking" (or Esc) goes back to the
// system. Built in code like every other window.
public class HomeworldOnboardingUI : MonoBehaviour
{
    public static HomeworldOnboardingUI Instance;

    /// True while the naming dialog is up, so hotkeys and the camera's wheel know a text box may be live.
    public static bool DialogOpen => Instance != null && Instance.nameRoot != null && Instance.nameRoot.activeSelf;

    /// Open, or closed on this very frame — so the Escape that closes a dialog does not also open the
    /// pause menu. Same reason as NamePrompt.SwallowsEscape. Also the Escape that means "Keep looking"
    /// while a candidate's surface view is up (EscKeepsLooking).
    public static bool SwallowsEscape => Instance != null &&
        (DialogOpen || Instance.closedOnFrame == Time.frameCount || EscKeepsLooking);
    int closedOnFrame = -1;

    /// The surface view is open on a candidate while the opening is choosing (PlanetViewChooseWorld.cs).
    static bool PreviewOpen
    {
        get
        {
            var pv = PlanetViewWindow.Instance;
            return HomeworldOnboarding.Choosing && pv != null && pv.ChoosingPreview;
        }
    }

    /// Escape this frame means "Keep looking": the preview is up, and nothing above it on the Escape ladder
    /// wants the key — the naming dialog, a context menu, a window Escape would close, the pause menu, or
    /// the surface view's own pane restore. Input is tested first, so this costs nothing on other frames.
    /// Decided ONCE per frame, at the first ask: if EscapeMenu's Update runs first and spends the key (closes
    /// the pause menu, a context menu or a window), re-asking afterwards would see nothing above the preview
    /// and "keep looking" on the same press.
    static bool EscKeepsLooking
    {
        get
        {
            if (!Input.GetKeyDown(KeyCode.Escape)) return false;
            if (escDecidedOnFrame != Time.frameCount)
            {
                escDecidedOnFrame = Time.frameCount;
                escKeepsLooking = PreviewOpen && !DialogOpen
                    && !(EscapeMenu.Instance != null && EscapeMenu.Instance.IsOpen)
                    && !(ContextMenu.Instance != null && ContextMenu.Instance.IsOpen)
                    && !NamePrompt.SwallowsEscape
                    && !PlanetViewWindow.SwallowsEscape
                    && WindowChrome.Topmost(float.NegativeInfinity) == null;
            }
            return escKeepsLooking;
        }
    }
    static int escDecidedOnFrame = -1;
    static bool escKeepsLooking;

    Transform canvas;
    GameObject banner;
    TMP_Text bannerText;
    Button bannerButton;
    TMP_Text bannerButtonText;

    GameObject catcher;

    GameObject nameRoot;
    TMP_InputField nameField;

    CelestialBody pending;

    public static void Create(Transform parent)
    {
        if (Instance != null) return;
        var go = new GameObject("HomeworldOnboardingUI");
        go.transform.SetParent(parent, false);
        Instance = go.AddComponent<HomeworldOnboardingUI>();
        Instance.Build(parent);
    }

    void Build(Transform parent)
    {
        canvas = parent;

        // ---- Banner ----
        // Along the BOTTOM of the screen: the top is the HUD and the notification stack, and a banner
        // there drew over the very toasts that tell the player what to do next. It takes no clicks
        // itself (only its button does), so the map under it stays usable.
        var bimg = UIFactory.Panel(parent, "OnboardingBanner", new Color(0.05f, 0.09f, 0.14f, 0.94f));
        bimg.raycastTarget = false;
        banner = bimg.gameObject;
        var brt = bimg.rectTransform;
        brt.anchorMin = brt.anchorMax = new Vector2(0.5f, 0f);
        brt.pivot = new Vector2(0.5f, 0f);
        brt.anchoredPosition = new Vector2(0f, 110f);
        brt.sizeDelta = new Vector2(760f, 44f);
        var outline = banner.AddComponent<Outline>();
        outline.effectColor = new Color(1f, 0.85f, 0.2f, 0.9f);
        outline.effectDistance = new Vector2(1.5f, -1.5f);
        var row = banner.AddComponent<HorizontalLayoutGroup>();
        row.padding = new RectOffset(14, 8, 6, 6);
        row.spacing = 10;
        row.childAlignment = TextAnchor.MiddleLeft;
        row.childControlWidth = true; row.childControlHeight = true;
        row.childForceExpandWidth = false; row.childForceExpandHeight = true;

        bannerText = UIFactory.Text(banner.transform, "", UITheme.SmallSize + 1, new Color(1f, 0.92f, 0.55f), TextAlignmentOptions.Left);
        bannerText.raycastTarget = false;
        var tle = bannerText.gameObject.AddComponent<LayoutElement>(); tle.flexibleWidth = 1f;

        bannerButton = UIFactory.Button(banner.transform, "Open", OpenWorld, 30f);
        UIFactory.HoverTint(bannerButton);   // built once, never rebuilt — safe to light on hover
        var ble = bannerButton.GetComponent<LayoutElement>();
        if (ble == null) ble = bannerButton.gameObject.AddComponent<LayoutElement>();
        ble.preferredWidth = 170f; ble.flexibleWidth = 0f;
        bannerButtonText = bannerButton.GetComponentInChildren<TMP_Text>();
        banner.SetActive(false);

        // ---- Modal backdrop ----
        catcher = UIFactory.Panel(parent, "OnboardingCatcher", new Color(0f, 0f, 0f, 0.45f)).gameObject;
        UIFactory.Stretch(catcher.GetComponent<RectTransform>());
        catcher.SetActive(false);

        // (The "Are you sure?" dialog is gone, 2026-12-09: the surface view's side panel asks instead.)

        // ---- Naming ----
        var n = UIFactory.Window(parent, "Name Your Home World", new Vector2(420, 210), out nameRoot, out _, closeButton: false);
        Centre(nameRoot);
        UIFactory.VerticalLayout(n, 8);
        nameField = UIFactory.InputField(n, "World name", "", 34f);
        nameField.characterLimit = 28;
        // The request's wording, uneditable, BELOW the box.
        UIFactory.WrapText(n, "What would you like your Home World to be called?", UITheme.SmallSize, UITheme.SubText);
        var nrow = ButtonRow(n);
        UIFactory.HoverTint(UIFactory.Button(nrow, "Back", BackToChoosing, 28f));
        UIFactory.HoverTint(UIFactory.Button(nrow, "Confirm", ConfirmName, 28f));
        nameRoot.SetActive(false);
    }

    static void Centre(GameObject root)
    {
        var rt = root.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = Vector2.zero;
    }

    static Transform ButtonRow(Transform parent)
    {
        var row = UIFactory.NewUI(parent, "Buttons");
        UIFactory.AddLayout(row, 30f);
        var h = row.AddComponent<HorizontalLayoutGroup>();
        h.spacing = 8;
        h.childControlWidth = true; h.childControlHeight = true; h.childForceExpandWidth = true;
        return row.transform;
    }

    // ---- Picking ----

    /// A world was clicked while the opening is asking for one. Not a confirmation any more: the camera
    /// flies into the world's local gravity and its surface view opens, with the confirmation card as
    /// the side panel (PlanetViewChooseWorld.cs).
    public void Pick(CelestialBody b)
    {
        if (!HomeworldOnboarding.Choosing || DialogOpen) return;
        if (!HomeworldOnboarding.Eligible(b, out string why))
        {
            NotificationManager.Instance?.Push("Not that one", $"{b?.name}: {why}.", null, NotifKind.Info);
            return;
        }
        pending = null;
        var cam = CameraController.Instance;
        if (cam != null) cam.FlyIntoLocalGravity(b);
        var pv = PlanetViewWindow.Instance;
        if (pv != null && !(pv.IsOpen && pv.Body == b)) pv.ShowFor(b, PlanetViewWindow.Tab.Overview);
    }

    /// The card's "Settle here": what the old dialog's Yes did — the naming window, then Claim.
    public void Settle(CelestialBody b)
    {
        if (!HomeworldOnboarding.Choosing || DialogOpen || b == null) return;
        if (!HomeworldOnboarding.Eligible(b, out string why))
        {
            var nm = NotificationManager.Instance;
            if (nm != null) nm.Push("Not that one", $"{b.name}: {why}.", null, NotifKind.Info);
            return;
        }
        pending = b;
        OpenNaming();
    }

    /// The card's "Keep looking" (and Esc): close the surface view and frame the home system again.
    public void KeepLooking()
    {
        pending = null;
        closedOnFrame = Time.frameCount;
        var pv = PlanetViewWindow.Instance;
        if (pv != null) pv.ClosePreview();
        if (!HomeworldOnboarding.Choosing) return;
        var cam = CameraController.Instance;
        if (cam != null) cam.ViewSystem();
    }

    static readonly List<CelestialBody> browseList = new List<CelestialBody>();

    /// The card's Previous / Next: the candidates in orbit order, wrapping.
    public void Browse(CelestialBody from, int dir)
    {
        if (!HomeworldOnboarding.Choosing || DialogOpen) return;
        browseList.Clear();
        var home = SystemContext.Galaxy != null ? SystemContext.Galaxy.Home : null;
        if (home != null)
            foreach (var o in home.AllBodies())
                if (HomeworldOnboarding.IsOption(o)) browseList.Add(o);
        int n = browseList.Count;
        if (n < 2) return;
        int at = browseList.IndexOf(from);
        if (at < 0) at = dir > 0 ? -1 : 0;
        var next = browseList[((at + dir) % n + n) % n];
        // Through the ordinary click, so the selection, the camera and the view all follow.
        PlanetClick.Select(next);
    }

    void OpenNaming()
    {
        if (pending == null) return;
        nameField.text = pending.name;
        Show(nameRoot);
        nameField.Select();
        nameField.ActivateInputField();
        nameField.selectionAnchorPosition = 0;
        nameField.selectionFocusPosition = nameField.text.Length;
    }

    void BackToChoosing() { if (nameField != null) nameField.DeactivateInputField(); Hide(nameRoot); pending = null; }

    void ConfirmName()
    {
        if (pending == null) { Hide(nameRoot); return; }
        string name = (nameField.text ?? "").Trim();
        if (name.Length == 0) name = pending.name;
        var b = pending;
        pending = null;
        nameField.DeactivateInputField();
        Hide(nameRoot);
        HomeworldOnboarding.Claim(b, name);
    }

    void Show(GameObject root)
    {
        catcher.SetActive(true);
        catcher.GetComponent<RectTransform>().SetAsLastSibling();
        root.SetActive(true);
        root.GetComponent<RectTransform>().SetAsLastSibling();
    }

    void Hide(GameObject root)
    {
        if (root != null && root.activeSelf) closedOnFrame = Time.frameCount;
        if (root != null) root.SetActive(false);
        if (!DialogOpen && catcher != null) catcher.SetActive(false);
    }

    /// "Open <world>" / "Show me": land on the world's surface view, Build tab, on the step's category
    /// with its building's card flagged (HomeworldOnboarding.OpenStep; the classic window as fallback).
    void OpenWorld() => HomeworldOnboarding.OpenStep();

    // ---- Every frame ----

    void Update()
    {
        HomeworldOnboarding.FrameIfPending();
        HomeworldOnboarding.Tick();

        var step = HomeworldOnboarding.Step;
        bool showBanner = step >= OnboardingStep.ChooseWorld && step < OnboardingStep.Done
                          && !GenesisSequence.Running && !GenesisCamera.Active;
        if (banner.activeSelf != showBanner)
        {
            banner.SetActive(showBanner);
            // Brought forward once when it appears, not every frame — it must not cover menus opened later.
            if (showBanner) banner.GetComponent<RectTransform>().SetAsLastSibling();
        }
        if (showBanner)
        {
            // Closing the surface view part-way through a build step is safe (PlanetViewWindow.ResetOnHide
            // drops the held piece and every gesture); the banner then says how to pick the step back up.
            // "Looking at the world" is its 3D surface view now (or the classic window, behind the switch).
            string line = HomeworldOnboarding.Instruction();
            bool there = HomeworldOnboarding.ViewingWorld;
            if (!there && step >= OnboardingStep.PlaceCapitol && HomeworldOnboarding.World != null)
                line += $"  <color=#9FB4C8>(Open {HomeworldOnboarding.World.name} to continue.)</color>";
            bannerText.text = line;
            bool canOpen = HomeworldOnboarding.World != null;
            bannerButton.gameObject.SetActive(canOpen);
            // On the world already, the button finds the building for you: the right category, its card framed.
            if (canOpen && bannerButtonText != null) bannerButtonText.text = there ? "Show me" : $"Open {HomeworldOnboarding.World.name}";
        }

        // A load or a new game mid-naming ends the choice; the dialog must not outlive it.
        if (DialogOpen && !HomeworldOnboarding.Choosing) BackToChoosing();

        if (DialogOpen)
        {
            if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)) ConfirmName();
            else if (Input.GetKeyDown(KeyCode.Escape)) BackToChoosing();
        }
        else if (EscKeepsLooking) KeepLooking();
    }
}

/// Calls back when its GameObject is disabled — however that happens. PlanetViewWindow hangs one on its
/// root so every way the window is hidden ends the build session (the 2026-12-09 tutorial soft-lock: the
/// title-bar X is a bare SetActive(false) that skipped the window's own teardown).
public class OnHideHook : MonoBehaviour
{
    public System.Action onHidden;
    void OnDisable()
    {
        if (!Application.isPlaying) return;
        onHidden?.Invoke();
    }
}

/// A flashing yellow "!" pinned to the top-right corner of a UI element — the opening's "look here".
/// Ignores its parent's layout so it can sit on a tab button or a card's title row without moving them.
public class AlertMarker : MonoBehaviour
{
    TMP_Text text;

    public static AlertMarker Attach(RectTransform parent)
    {
        if (parent == null) return null;
        var go = UIFactory.NewUI(parent, "Alert");
        var le = go.AddComponent<LayoutElement>();
        le.ignoreLayout = true;
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = new Vector2(1f, 1f);
        rt.pivot = new Vector2(1f, 1f);
        rt.anchoredPosition = new Vector2(-2f, 2f);
        rt.sizeDelta = new Vector2(16f, 18f);

        var m = go.AddComponent<AlertMarker>();
        m.text = UIFactory.Text(go.transform, "!", 16, new Color(1f, 0.85f, 0.1f), TextAlignmentOptions.Center);
        m.text.fontStyle = FontStyles.Bold;
        m.text.raycastTarget = false;
        UIFactory.Stretch(m.text.rectTransform);
        var sh = m.text.gameObject.AddComponent<Shadow>();
        sh.effectColor = new Color(0f, 0f, 0f, 0.9f);
        sh.effectDistance = new Vector2(1f, -1f);
        return m;
    }

    void Update()
    {
        if (text == null) return;
        // A blink rather than a fade: about twice a second, unscaled so it flashes while paused.
        float a = Mathf.Repeat(Time.unscaledTime * 2f, 1f) < 0.6f ? 1f : 0.15f;
        var c = text.color; c.a = a; text.color = c;
    }
}
