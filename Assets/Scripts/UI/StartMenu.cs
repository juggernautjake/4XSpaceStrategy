using System.Collections;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using UnityEngine.Rendering.Universal;

// The main menu shown when the game launches (over the nebula backdrop, time paused):
// New Game / Load Game / Sandbox / Options / Exit. Starting or loading a game closes it and resumes time.
//
// SANDBOX (2026-12-14). "Sandbox button on main menu under New Game / Load Game." It starts a new game
// exactly as New Game does — the same GenerationMenu wizard and its Start — but marks the start as a
// sandbox one: once GameManager has finished generating that galaxy, Dev Mode goes on and the Sandbox
// window opens. Watched from Update (IsGenerating seen true, then false) so neither the wizard nor the
// generator needs to know about it. New Game, Load Game and reopening this menu cancel a pending sandbox
// start, so backing out of the wizard and choosing New Game gives an ordinary game.
//
// LAYOUT (2026-12-13). "Main Menu shift to the left side of the screen and have it anchored to the left
// side of the screen and reach the top and bottom of the screen. Keep the width enough to fit the buttons
// with some padding space." So the buttons live in a full-height strip docked left, and the rest of the
// screen is left open to the space backdrop — with one planet turning slowly in the middle of it.
//
// TITLE SCREEN (2026-12-14). "Please really work on the home menu." It was a 340px strip with a small
// title, a row of placeholder light-bars and five plain buttons, over whatever the last game's camera was
// looking at — usually a half-covered planet. It is a title screen now (MenuBackdrop builds the scene):
//   * an opaque, animated procedural backdrop — a domain-warped nebula with a slow Ken Burns drift, two
//     parallax star layers, a turning spiral galaxy and drifting motes, all re-rolled every time the menu
//     opens and all following the mouse a little (parallax);
//   * the showcase planet as the foreground beauty shot, lower right, with a coloured rim light;
//   * a real title treatment on the left (gradient, glow, rule, tagline) over a soft shade;
//   * MenuButtons — borderless, with an accent bar that grows, a label that slides and a glow on hover;
//   * a footer with the version and what is playing; and a staggered entrance on every open.
// The live game behind is fully covered, so the last game's camera position no longer matters.
public class StartMenu : MonoBehaviour
{
    public static StartMenu Instance;

    // The left column the title and buttons live in (reference pixels, 1920x1080 canvas).
    const float ColumnWidth = 640f;
    const float ButtonWidth = 430f;
    const float ButtonHeight = 54f;

    GameObject root;
    Button firstButton;
    RawImage planetView;
    MenuBackdrop backdrop;

    // Entrance animation: each group fades and slides in on its own delay.
    readonly System.Collections.Generic.List<(CanvasGroup g, RectTransform rt, Vector2 home, float delay)> intro =
        new System.Collections.Generic.List<(CanvasGroup, RectTransform, Vector2, float)>();
    float openedAt = -100f;
    bool introDone = true;
    RectTransform titleRule;
    TMPro.TMP_Text nowPlaying;
    int musicSerial = -1;

    public bool IsOpen => root != null && root.activeSelf;

    public static void Create(Transform canvas)
    {
        if (Instance != null) return;
        var go = new GameObject("StartMenu");
        go.transform.SetParent(canvas, false);
        Instance = go.AddComponent<StartMenu>();
        Instance.Build(canvas);
    }

    void Build(Transform canvas)
    {
        // Full-screen and OPAQUE now: the title scene covers the live game completely. Still an Image,
        // so nothing behind the menu is clickable.
        var layer = UIFactory.Panel(canvas, "StartMenu", new Color(0.004f, 0.006f, 0.014f, 1f));
        root = layer.gameObject;
        UIFactory.Stretch(layer.rectTransform);
        // Fade in rather than pop (WindowChrome). Screen-sized, so it is flagged as a main view: it fades
        // without the scale-settle, and Escape is left to this menu's own handling (it has no X).
        root.AddComponent<WindowChrome>().isMainView = true;

        backdrop = MenuBackdrop.Build(layer.rectTransform);
        BuildShowcaseView(backdrop.PlanetLayer);
        backdrop.BuildShade(layer.rectTransform);

        // ---- The left column: title, buttons, footer --------------------------------------------
        var col = UIFactory.NewUI(layer.transform, "Column").GetComponent<RectTransform>();
        col.anchorMin = new Vector2(0f, 0f); col.anchorMax = new Vector2(0f, 1f);
        col.pivot = new Vector2(0f, 0.5f);
        col.sizeDelta = new Vector2(ColumnWidth, 0f);
        col.anchoredPosition = Vector2.zero;

        BuildTitle(col);

        var stack = UIFactory.NewUI(col, "Buttons").GetComponent<RectTransform>();
        stack.anchorMin = stack.anchorMax = new Vector2(0f, 0.5f);
        stack.pivot = new Vector2(0f, 1f);
        stack.sizeDelta = new Vector2(ButtonWidth, 5f * (ButtonHeight + 8f));
        stack.anchoredPosition = new Vector2(96f, 10f);

        firstButton = AddButton(stack, 0, "New Game", "Forge a new empire in a freshly generated galaxy",
                                () => { CancelSandboxStart(); GenerationMenu.Instance?.Open(); }, false);
        AddButton(stack, 1, "Load Game", "Continue a saved empire",
                  () => { CancelSandboxStart(); SaveLoadMenu.Instance?.Open(); }, false);
        AddButton(stack, 2, "Sandbox", "A new galaxy with Dev Mode and the sandbox tools on", StartSandbox, false);
        AddButton(stack, 3, "Options", "Video, audio, controls and music", () => SettingsWindow.Instance?.Open(), false);
        AddButton(stack, 4, "Exit", "Quit to desktop", Exit, true);

        BuildFooter(layer.rectTransform);

        root.SetActive(false);
    }

    // ---- The title -------------------------------------------------------------------------------
    void BuildTitle(RectTransform col)
    {
        var block = UIFactory.NewUI(col, "Title").GetComponent<RectTransform>();
        block.anchorMin = block.anchorMax = new Vector2(0f, 1f);
        block.pivot = new Vector2(0f, 1f);
        block.sizeDelta = new Vector2(ColumnWidth - 96f, 330f);
        block.anchoredPosition = new Vector2(96f, -120f);

        var over = UIFactory.Text(block, "A  GALAXY  OF  YOUR  MAKING", 17, UITheme.Accent, TMPro.TextAlignmentOptions.TopLeft);
        over.characterSpacing = 14f;
        TopLeft(over.rectTransform, 0f, 560f, 26f);

        // A soft halo: the same words in the accent colour, offset a few pixels each way at a low alpha.
        // Static — built once, never animated — so it costs nothing per frame.
        const string Title = "<b>4X SPACE\nSTRATEGY</b>";
        var halo = new Color(UITheme.Accent.r, UITheme.Accent.g, UITheme.Accent.b, 0.085f);
        for (int i = 0; i < 8; i++)
        {
            float a = i * Mathf.PI / 4f;
            var h = UIFactory.Text(block, Title, 92, halo, TMPro.TextAlignmentOptions.TopLeft);
            h.characterSpacing = 6f; h.lineSpacing = -18f;
            TopLeft(h.rectTransform, -34f, 620f, 230f);
            h.rectTransform.anchoredPosition += new Vector2(Mathf.Cos(a) * 4f, Mathf.Sin(a) * 4f);
        }
        var title = UIFactory.Text(block, Title, 92, Color.white, TMPro.TextAlignmentOptions.TopLeft);
        title.characterSpacing = 6f; title.lineSpacing = -18f;
        title.enableVertexGradient = true;
        title.colorGradient = new TMPro.VertexGradient(Color.white, Color.white,
                                                       Color.Lerp(UITheme.Accent, Color.white, 0.15f), UITheme.Accent);
        TopLeft(title.rectTransform, -34f, 620f, 230f);

        var rule = UIFactory.Panel(block, "Rule", UITheme.Accent);
        rule.raycastTarget = false;
        titleRule = rule.rectTransform;
        titleRule.anchorMin = titleRule.anchorMax = new Vector2(0f, 1f);
        titleRule.pivot = new Vector2(0f, 0.5f);
        titleRule.sizeDelta = new Vector2(380f, 2f);
        titleRule.anchoredPosition = new Vector2(2f, -272f);

        var tag = UIFactory.Text(block, "<i>Every galaxy is born new. Every world is yours to shape.</i>", 21,
                                 UITheme.SubText, TMPro.TextAlignmentOptions.TopLeft);
        TopLeft(tag.rectTransform, -288f, 560f, 30f);

        AddIntro(block, 0.05f);
    }

    static void TopLeft(RectTransform rt, float y, float w, float h)
    {
        rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
        rt.pivot = new Vector2(0f, 1f);
        rt.sizeDelta = new Vector2(w, h);
        rt.anchoredPosition = new Vector2(0f, y);
    }

    // ---- The buttons -----------------------------------------------------------------------------
    Button AddButton(RectTransform stack, int index, string label, string hint, System.Action onClick, bool danger)
    {
        var b = MenuButton.Make(stack, label, hint, onClick, danger, ButtonWidth, ButtonHeight);
        var rt = b.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
        rt.pivot = new Vector2(0f, 1f);
        rt.anchoredPosition = new Vector2(0f, -index * (ButtonHeight + 8f));
        AddIntro(rt, 0.35f + index * 0.08f);
        return b;
    }

    void AddIntro(RectTransform rt, float delay)
    {
        var g = UIFactory.Ensure<CanvasGroup>(rt.gameObject);
        intro.Add((g, rt, rt.anchoredPosition, delay));
    }

    // ---- The footer ------------------------------------------------------------------------------
    void BuildFooter(RectTransform layer)
    {
        var foot = UIFactory.NewUI(layer, "Footer").GetComponent<RectTransform>();
        foot.anchorMin = new Vector2(0f, 0f); foot.anchorMax = new Vector2(1f, 0f);
        foot.pivot = new Vector2(0.5f, 0f);
        foot.sizeDelta = new Vector2(0f, 44f);
        foot.anchoredPosition = Vector2.zero;

        var ver = UIFactory.Text(foot, $"v{Application.version}   ·   Unity {Application.unityVersion}", 14,
                                 new Color(UITheme.SubText.r, UITheme.SubText.g, UITheme.SubText.b, 0.65f),
                                 TMPro.TextAlignmentOptions.BottomLeft);
        UIFactory.Stretch(ver.rectTransform, 96f, 0f, 0f, 18f);

        nowPlaying = UIFactory.Text(foot, "", 14, new Color(UITheme.SubText.r, UITheme.SubText.g, UITheme.SubText.b, 0.8f),
                                    TMPro.TextAlignmentOptions.BottomRight);
        UIFactory.Stretch(nowPlaying.rectTransform, 0f, 32f, 0f, 18f);
        AddIntro(foot, 0.9f);
    }

    void Update()
    {
        if (IsOpen) TickMenu();
        TickSandbox();
    }

    void TickMenu()
    {
        float t = Time.unscaledTime - openedAt;

        // The entrance: each group fades in and slides 26px up into place on its own delay. Stops writing
        // once everything has arrived, so an idle menu costs nothing here.
        if (!introDone)
        {
            bool all = true;
            foreach (var e in intro)
            {
                if (e.g == null) continue;
                float k = Mathf.Clamp01((t - e.delay) / 0.7f);
                if (k < 1f) all = false;
                float ease = 1f - (1f - k) * (1f - k) * (1f - k);
                e.g.alpha = ease;
                e.rt.anchoredPosition = e.home + new Vector2(0f, -26f * (1f - ease));
            }
            if (titleRule != null)
            {
                float k = Mathf.Clamp01((t - 0.3f) / 1.1f);
                titleRule.sizeDelta = new Vector2(380f * (1f - (1f - k) * (1f - k)), 2f);
                if (k < 1f) all = false;
            }
            introDone = all;
        }

        // "Now playing", refreshed only when the music actually changes.
        if (nowPlaying != null && MusicDirector.ChangeSerial != musicSerial)
        {
            musicSerial = MusicDirector.ChangeSerial;
            int i = MusicDirector.CurrentIndex;
            nowPlaying.text = i >= 0 ? "Now playing  —  " + MusicDirector.TrackDisplay(i) : "";
        }
    }

    // ---- Sandbox start (2026-12-14) ----
    bool sandboxPending;        // the next generated galaxy is a sandbox one
    bool sandboxSawGenerating;  // ...and its generation has started

    void StartSandbox()
    {
        sandboxPending = true;
        sandboxSawGenerating = false;
        GenerationMenu.Instance?.Open();
    }

    void CancelSandboxStart() { sandboxPending = false; sandboxSawGenerating = false; }

    void TickSandbox()
    {
        if (!sandboxPending) return;
        var gm = GameManager.Instance;
        if (gm == null) return;
        if (gm.IsGenerating) { sandboxSawGenerating = true; return; }
        if (!sandboxSawGenerating) return;
        // Generation finished: the galaxy exists.
        CancelSandboxStart();
        GameMode.SetDev(true);
        SandboxWindow.Instance?.Open();
    }

    public void Open()
    {
        CancelSandboxStart();
        TimeControl.Pause();
        root.SetActive(true);
        root.GetComponent<RectTransform>().SetAsLastSibling();
        if (firstButton != null && EventSystem.current != null)
            EventSystem.current.SetSelectedGameObject(firstButton.gameObject);
        HideGameUI();
        // A fresh world and a fresh sky every time the menu comes up, not the ones from last time.
        backdrop?.Roll();
        StartShowcase();

        // The title theme (2026-12-14).
        MusicDirector.SetContext(MusicContext.Menu);
        pendingGameplayMusic = false;
        musicSerial = -1;

        openedAt = Time.unscaledTime;
        introDone = false;
        foreach (var e in intro) if (e.g != null) { e.g.alpha = 0f; e.rt.anchoredPosition = e.home + new Vector2(0f, -26f); }
    }

    public void Close()
    {
        root.SetActive(false);
        if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
        TearDownShowcase();
        backdrop?.Stop();
        RestoreGameUI();
        // Back to the game's music — but a frame later, and only if no new galaxy started in the
        // meantime: New Game closes this menu a moment before the load begins, and the load's own cue
        // takes over from the title theme directly (see LateUpdate).
        pendingGameplayMusic = true;
    }

    bool pendingGameplayMusic;

    // ---- The game's own always-on UI, hidden while the menu is up ----
    //
    // The old 88% dim covered the HUD bar, its status strip and the corner buttons. With the dim gone
    // they showed through at full strength beside the menu — a game HUD over a game that does not exist
    // yet. So whatever is VISIBLE on the canvas when the menu opens (and is not a window: windows are
    // closed at that point, and the ones opened from here — New Game, Load, Options — must still show)
    // is faded out with a CanvasGroup and put back on Close.
    //
    // A CanvasGroup rather than SetActive(false): several of these carry their own components, and
    // switching the GameObject off would stop their Update and coroutines along with the picture.
    // With what each had before, so an owner that runs its own CanvasGroup gets its own values back.
    readonly System.Collections.Generic.List<(CanvasGroup group, float alpha, bool blocks)> hiddenUI =
        new System.Collections.Generic.List<(CanvasGroup group, float alpha, bool blocks)>();

    void HideGameUI()
    {
        RestoreGameUI();
        var canvas = root.transform.parent;
        if (canvas == null) return;
        for (int i = 0; i < canvas.childCount; i++)
        {
            var c = canvas.GetChild(i).gameObject;
            if (c == root || c == gameObject || !c.activeSelf) continue;
            if (c.GetComponent<Graphic>() == null || c.GetComponent<WindowChrome>() != null) continue;
            var cg = UIFactory.Ensure<CanvasGroup>(c);
            if (cg.alpha <= 0f) continue;   // already hidden by its owner: not ours to restore
            hiddenUI.Add((cg, cg.alpha, cg.blocksRaycasts));
            cg.alpha = 0f;
            cg.blocksRaycasts = false;
        }
    }

    void RestoreGameUI()
    {
        foreach (var h in hiddenUI)
        {
            if (h.group == null) continue;
            h.group.alpha = h.alpha;
            h.group.blocksRaycasts = h.blocks;
        }
        hiddenUI.Clear();
    }

    void Exit()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }

    // ============================================================================================
    // THE SHOWCASE PLANET (2026-12-13)
    //
    // "have one of these planets be on the starting screen ... at the center of the unused space of the
    // screen (accounting for screen space used by the main menu) with no orbit, just have it rotate slowly
    // in place as a neat visual."
    //
    // HOW IT RENDERS: the PlanetGlobeWindow recipe — a private camera, sphere and point light on a stage
    // far beyond the main camera's far plane, drawn into a RenderTexture that a RawImage shows. Its own
    // stage, at (0, 200000, 0): the globe window's is (200000, 0, 0) and the loading/genesis stage is
    // (-200000, 0, 0), so none of the three can ever see or light another. The clear is TRANSPARENT so the
    // backdrop shows round the planet instead of a black square.
    //
    // WHAT IT SHOWS: a real generated world, not a painted ball — the same terrain generator and the same
    // PlanetAppearance the system view uses, on a standalone body that belongs to no system. It is never
    // given a visualObject and never added to any system, so no registry, fog pass or save ever sees it.
    // ============================================================================================

    static readonly Vector3 StageOrigin = new Vector3(0f, 200000f, 0f);

    // Built 100 units across for the same float-precision reason PlanetGlobeWindow gives: at 200,000
    // units a float's spacing is ~0.02, a shimmer on a 1-unit sphere and nothing on a 100-unit one.
    const float GlobeScale = 100f;
    const int TexSize = 1024;
    const float FadeSeconds = 1.6f;
    const float SpinDegPerSec = 6f;

    // An id no generated body can have (ids count up from 0). TectonicsMap caches plate layouts BY ID, so
    // the showcase sharing an id with a real world would hand that world this planet's plates.
    const int ShowcaseId = -1000003;

    static readonly CelestialBodyType[] ShowcaseTypes =
    {
        CelestialBodyType.RockyPlanet, CelestialBodyType.OceanPlanet, CelestialBodyType.IcePlanet,
        CelestialBodyType.VolcanicPlanet, CelestialBodyType.GasGiant, CelestialBodyType.BarrenPlanet,
    };

    static int showcaseCount;

    Transform stage;
    Transform globe;
    Camera stageCam;
    RenderTexture stageRT;
    Material defaultGlobeMat;
    CelestialBody showcaseBody;
    Coroutine showcaseRoutine;
    bool dressed;
    bool alphaChecked;
    float fadeStart;

    void BuildShowcaseView(Transform parent)
    {
        // THE BEAUTY SHOT (2026-12-14): lower right, in front of the galaxy, clear of the title column —
        // a square fitted into that corner region so it holds its place at any aspect ratio. The parent is
        // the backdrop's planet layer, which carries the mouse parallax.
        var frame = UIFactory.NewUI(parent, "Frame").GetComponent<RectTransform>();
        frame.anchorMin = new Vector2(0.50f, -0.04f);
        frame.anchorMax = new Vector2(0.99f, 0.78f);
        frame.offsetMin = frame.offsetMax = Vector2.zero;

        var img = UIFactory.NewUI(frame, "Planet");
        planetView = img.AddComponent<RawImage>();
        planetView.raycastTarget = false;
        planetView.color = new Color(1f, 1f, 1f, 0f);
        planetView.enabled = false;   // a RawImage with no texture draws a white square
        var fit = img.AddComponent<AspectRatioFitter>();
        fit.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
        fit.aspectRatio = 1f;
    }

    void StartShowcase()
    {
        TearDownShowcase();
        BuildStage();
        showcaseRoutine = StartCoroutine(BuildShowcase());
    }

    void BuildStage()
    {
        stage = new GameObject("MenuPlanetStage").transform;
        stage.position = StageOrigin;
        stage.gameObject.hideFlags = HideFlags.DontSave;

        // A tilted pivot, so the world turns about a leaning axis like a real planet rather than spinning
        // flat on to the camera.
        var tilt = new GameObject("Tilt").transform;
        tilt.SetParent(stage, false);
        tilt.localRotation = Quaternion.Euler(0f, 0f, -18f);

        var sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        sphere.name = "Globe";
        var col = sphere.GetComponent<Collider>();
        if (col != null) Destroy(col);
        sphere.transform.SetParent(tilt, false);
        sphere.transform.localScale = Vector3.one * GlobeScale;
        globe = sphere.transform;
        defaultGlobeMat = sphere.GetComponent<Renderer>().sharedMaterial;
        // Unscaled: the menu holds Time.timeScale at 0.
        var spin = sphere.AddComponent<SelfSpin>();
        spin.speed = SpinDegPerSec;
        spin.unscaled = true;

        var camGo = new GameObject("MenuPlanetCam");
        camGo.transform.SetParent(stage, false);
        stageCam = camGo.AddComponent<Camera>();
        stageCam.enabled = false;                       // rendered by hand in LateUpdate
        stageCam.clearFlags = CameraClearFlags.SolidColor;
        stageCam.backgroundColor = new Color(0f, 0f, 0f, 0f);
        stageCam.fieldOfView = 35f;
        stageCam.nearClipPlane = 0.05f * GlobeScale;
        stageCam.farClipPlane = 50f * GlobeScale;
        // The settings ShipThumbnails found keep the clear alpha through URP: an HDR or post-processed
        // camera renders via an intermediate target with no alpha, and the planet would sit in a black box.
        stageCam.allowHDR = false;
        stageCam.allowMSAA = false;
        var data = stageCam.GetUniversalAdditionalCameraData();
        if (data != null)
        {
            data.renderPostProcessing = false;
            data.antialiasing = AntialiasingMode.None;
            data.renderShadows = false;
        }
        camGo.transform.position = globe.position + new Vector3(0f, 0f, -2.7f * GlobeScale);
        camGo.transform.rotation = Quaternion.LookRotation(globe.position - camGo.transform.position, Vector3.up);

        stageRT = new RenderTexture(TexSize, TexSize, 16, RenderTextureFormat.ARGB32) { name = "MenuPlanetRT" };
        stageCam.targetTexture = stageRT;
        if (planetView != null) planetView.texture = stageRT;

        // POINT, not directional — see PlanetGlobeWindow: a directional key would light the whole scene.
        // Off the camera's upper-left shoulder, so the world shows a terminator rather than a flat disc.
        var lightGo = new GameObject("MenuPlanetKey");
        lightGo.transform.SetParent(stage, false);
        var key = lightGo.AddComponent<Light>();
        key.type = UnityEngine.LightType.Point;   // qualified: URP's namespace is imported above
        key.intensity = 1.6f;
        key.range = GlobeScale * 6f;
        key.color = new Color(1f, 0.97f, 0.92f);
        key.shadows = LightShadows.None;
        lightGo.transform.position = globe.position + Quaternion.Euler(18f, 35f, 0f) * new Vector3(0f, 0f, -GlobeScale * 2.2f);

        // A RIM LIGHT from behind and to the upper left, in the backdrop's accent colour (2026-12-14), so the
        // night side carries a thin coloured edge against the nebula instead of dissolving into it.
        var rimGo = new GameObject("MenuPlanetRim");
        rimGo.transform.SetParent(stage, false);
        var rim = rimGo.AddComponent<Light>();
        rim.type = UnityEngine.LightType.Point;
        rim.intensity = 1.1f;
        rim.range = GlobeScale * 5f;
        rim.color = backdrop != null ? backdrop.RimColor : new Color(0.45f, 0.65f, 1f);
        rim.shadows = LightShadows.None;
        rimGo.transform.position = globe.position + new Vector3(-GlobeScale * 1.1f, GlobeScale * 0.7f, GlobeScale * 1.3f);

        dressed = false;
        alphaChecked = false;
        if (planetView != null) { planetView.enabled = false; planetView.color = new Color(1f, 1f, 1f, 0f); }
    }

    IEnumerator BuildShowcase()
    {
        var body = RollShowcaseBody();
        showcaseBody = body;

        // The same time-sliced build generation uses (6 ms a frame), so the menu never hitches while the
        // world is made. It draws nothing from UnityEngine.Random, so a galaxy roll started meanwhile
        // cannot be shifted by it — and Close stops this the moment a game starts anyway.
        var it = PlanetTerrainGenerator.BuildStepped(body, body.terrainParams, PlanetTerrainGenerator.Octaves,
                                                     s => body.surface = s);
        while (it.MoveNext()) yield return it.Current;
        yield return null;

        if (body.surface == null || globe == null) { showcaseRoutine = null; yield break; }
        PlanetAppearance.Apply(body, globe.gameObject);
        // The cloud shell drifts on scaled time; with the clock stopped it would sit frozen on the globe.
        var clouds = globe.Find("Clouds");
        if (clouds != null)
        {
            var cs = clouds.GetComponent<SelfSpin>();
            if (cs != null) cs.unscaled = true;
        }

        dressed = true;
        fadeStart = Time.unscaledTime;
        if (planetView != null) planetView.enabled = true;
        showcaseRoutine = null;
    }

    /// One standalone world of a random main type, with the attributes its terrain and appearance read.
    ///
    /// Hand-set rather than run through SolarSystemGenerator's pipeline: that pipeline CLASSIFIES a type
    /// from orbit and physics, so it cannot be asked for "an ice world", and it lives on the generator
    /// component with that component's star. The surface itself still comes from the real generator.
    ///
    /// THE SHARED RANDOM STREAM. TerrainVariance and the rolls below draw UnityEngine.Random, and galaxy
    /// generation depends on that stream's draw order. So the state is saved first and put back after,
    /// and the draws in between run on a seed of their own — which also means two visits to the menu get
    /// two different worlds instead of replaying the same restored state.
    CelestialBody RollShowcaseBody()
    {
        var saved = Random.state;
        try
        {
            Random.InitState(System.Environment.TickCount ^ (++showcaseCount * 7919));
            var type = ShowcaseTypes[Random.Range(0, ShowcaseTypes.Length)];
            var b = new CelestialBody(type) { id = ShowcaseId };

            float tempC, sea;
            switch (type)
            {
                case CelestialBodyType.OceanPlanet:
                    b.mass = Random.Range(1f, 2.5f);
                    b.hasTectonics = true; b.hasMagneticField = true; b.biosphereActive = true;
                    b.atmospheres = b.mass * Random.Range(0.85f, 1f);
                    // 0.85 is where the real classifier starts calling a world an ocean (WorldClassifier.OceanWater).
                    sea = Random.Range(0.85f, 0.95f); tempC = Random.Range(12f, 26f);
                    break;
                case CelestialBodyType.IcePlanet:
                    b.mass = Random.Range(0.8f, 2f);
                    b.hasTectonics = Random.value < 0.5f; b.hasMagneticField = true;
                    b.atmospheres = Random.Range(0.5f, 1f);
                    sea = Random.Range(0.40f, 0.70f); tempC = Random.Range(-60f, -25f);
                    break;
                case CelestialBodyType.VolcanicPlanet:
                    b.mass = Random.Range(0.8f, 2.5f);
                    // NO PLATES — the volcanic cradle's choice too (Io's kind). A plate world's internal
                    // heat runs ~560 °C on top of starlight (PlanetTemperature.InternalCelsius), which
                    // melts the whole surface into a magma field; hotspot volcanism reads as a volcanic world.
                    b.hasTectonics = false;
                    b.atmospheres = Random.Range(0.6f, 1.5f);
                    sea = Random.Range(0.02f, 0.12f); tempC = Random.Range(200f, 350f);
                    break;
                case CelestialBodyType.GasGiant:
                    b.mass = 5f * Random.Range(2, 8);   // the real giant scale: 10-35 in steps of five
                    b.atmospheres = 10f;
                    sea = 0.5f; tempC = Random.Range(-150f, -90f);
                    break;
                case CelestialBodyType.BarrenPlanet:
                    b.mass = Random.Range(0.6f, 1.5f);
                    b.atmospheres = Random.Range(0f, 0.3f);
                    sea = Random.Range(0.02f, 0.10f); tempC = Random.Range(-60f, 200f);
                    break;
                default: // RockyPlanet — a living, Earth-like world
                    b.mass = Random.Range(0.9f, 2.2f);
                    b.hasTectonics = true; b.hasMagneticField = true; b.biosphereActive = true;
                    b.atmospheres = b.mass * Random.Range(0.85f, 1f);
                    sea = Random.Range(0.42f, 0.60f); tempC = Random.Range(8f, 22f);
                    break;
            }

            b.surfaceSize = MassRules.SurfaceSize(b.mass);
            b.terrainSeed = Random.Range(0f, 10000f);
            b.continentFrequency = Mathf.Clamp(b.surfaceSize * 0.32f, 2.5f, 8f);
            TerrainVariance.Apply(b);   // overwrites terrainParams wholesale, so sea and heat go on after
            var p = b.terrainParams;
            p.seaLevel = sea;
            // Solved for rather than assigned: heat is BEFORE the greenhouse term, so the same heat reads
            // hotter under thicker air (see PlanetTemperature.HeatForCelsius).
            // Less the world's own internal heat, which the terrain adds back on (non-zero only on a
            // volcanic world; read now because it depends on the seed and plates set above).
            p.heat = PlanetTemperature.HeatForCelsius(tempC - PlanetTemperature.InternalCelsius(b),
                                                      b.atmosphereThickness, type, b.atmospheres);
            b.terrainParams = p;
            return b;
        }
        finally
        {
            Random.state = saved;
        }
    }

    void LateUpdate()
    {
        // The deferred hand-back to the game's music (see Close). A load that started in between owns
        // the music now — its Genesis cue replaced the title theme directly.
        if (pendingGameplayMusic && !IsOpen)
        {
            pendingGameplayMusic = false;
            var gm = GameManager.Instance;
            bool loading = (gm != null && gm.IsGenerating) || GenesisSequence.Running;
            if (!loading && MusicDirector.Context == MusicContext.Menu) MusicDirector.SetContext(MusicContext.Gameplay);
        }

        // Anything that hides the menu without calling Close still takes the stage down with it, and
        // gives the game's UI back.
        if (!IsOpen)
        {
            if (stage != null) TearDownShowcase();
            if (hiddenUI.Count > 0) RestoreGameUI();
            return;
        }
        if (stage == null) return;
        if (!dressed || stageCam == null) return;

        float k = Mathf.Clamp01((Time.unscaledTime - fadeStart) / FadeSeconds);
        if (planetView != null) planetView.color = new Color(1f, 1f, 1f, k * k * (3f - 2f * k));
        stageCam.Render();

        if (!alphaChecked) { alphaChecked = true; CheckClearAlpha(); }
    }

    // Once per stage: read back one corner texel. If the transparent clear did not survive URP the
    // planet is drawn in a black square, and that is worth one clear line in the log rather than a
    // mystery. Costs a single 1x1 readback.
    void CheckClearAlpha()
    {
        var prev = RenderTexture.active;
        RenderTexture.active = stageRT;
        var probe = new Texture2D(1, 1, TextureFormat.RGBA32, false);
        probe.ReadPixels(new Rect(0, 0, 1, 1), 0, 0, false);
        RenderTexture.active = prev;
        float a = probe.GetPixel(0, 0).a;
        Destroy(probe);
        if (a > 0.5f)
            Debug.LogWarning("[StartMenu] The showcase planet's transparent background did not survive rendering " +
                             $"(corner alpha {a:0.00}); it will show on a dark square.");
    }

    void TearDownShowcase()
    {
        if (showcaseRoutine != null) { StopCoroutine(showcaseRoutine); showcaseRoutine = null; }

        if (stage != null)
        {
            // PlanetAppearance made a material instance and a surface texture for the globe, and a
            // material (plus a cloud texture) per shell. Destroying the GameObjects alone orphans those.
            // The primitive's own default material is an asset and is skipped.
            foreach (var r in stage.GetComponentsInChildren<Renderer>(true))
            {
                var m = r.sharedMaterial;
                if (m == null || m == defaultGlobeMat) continue;
                if (m.mainTexture != null) Destroy(m.mainTexture);
                Destroy(m);
            }
            Destroy(stage.gameObject);
        }
        stage = null; globe = null; stageCam = null; defaultGlobeMat = null;

        if (stageRT != null) { stageRT.Release(); Destroy(stageRT); stageRT = null; }
        if (planetView != null) { planetView.texture = null; planetView.enabled = false; }

        // The terrain build warmed these per-body caches for the showcase; it should leave nothing behind.
        if (showcaseBody != null)
        {
            TectonicsMap.Invalidate(showcaseBody);
            GeothermalMap.Invalidate(showcaseBody);
            PlanetTerrainGenerator.DropTerraformField(showcaseBody);
            // GasGiantStorms keeps the last giant it sampled; let go of ours and its 200k-tile grid.
            if (showcaseBody.type == CelestialBodyType.GasGiant) GasGiantStorms.Invalidate();
            showcaseBody.surface = null;
            showcaseBody = null;
        }
        dressed = false;
    }

    void OnDestroy()
    {
        TearDownShowcase();
        if (Instance == this) Instance = null;
    }
}
