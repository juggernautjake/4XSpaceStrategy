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
public class StartMenu : MonoBehaviour
{
    public static StartMenu Instance;

    // Wide enough for the 44px buttons' labels and the title with ~28px of air either side.
    const float PanelWidth = 340f;

    GameObject root;
    Button firstButton;
    RawImage planetView;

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
        // A full-screen, fully transparent layer. It used to be an 88% black dim; it is see-through now so
        // the backdrop shows beside the strip, but it is still an Image so it keeps swallowing clicks the
        // way the dim did — nothing behind the main menu should be clickable.
        var layer = UIFactory.Panel(canvas, "StartMenu", new Color(0f, 0f, 0f, 0f));
        root = layer.gameObject;
        UIFactory.Stretch(layer.rectTransform);
        // Fade in rather than pop (WindowChrome). Screen-sized, so it is flagged as a main view: it fades
        // without the scale-settle, and Escape is left to this menu's own handling (it has no X).
        root.AddComponent<WindowChrome>().isMainView = true;

        BuildShowcaseView(layer.transform);

        var side = UIFactory.Panel(layer.transform, "Side", UITheme.PanelBg);
        var srt = side.rectTransform;
        srt.anchorMin = new Vector2(0f, 0f);
        srt.anchorMax = new Vector2(0f, 1f);
        srt.pivot = new Vector2(0f, 0.5f);
        srt.anchoredPosition = Vector2.zero;
        srt.sizeDelta = new Vector2(PanelWidth, 0f);
        side.gameObject.AddComponent<Outline>().effectColor = UITheme.AccentDim;
        var vlg = side.gameObject.AddComponent<VerticalLayoutGroup>();
        vlg.padding = new RectOffset(28, 28, 28, 28); vlg.spacing = 12;
        vlg.childControlWidth = true; vlg.childControlHeight = true; vlg.childForceExpandWidth = true;
        // OFF, and it has to be: the default (on) shares a full screen height out between the children,
        // which turns four 44px buttons into four 200px slabs. The stack keeps its own size and sits in
        // the middle of the strip instead.
        vlg.childForceExpandHeight = false;
        vlg.childAlignment = TextAnchor.MiddleCenter;

        UIFactory.Label(side.transform, "<b>4X SPACE STRATEGY</b>", UITheme.TitleSize, UITheme.Accent, 34).alignment = TMPro.TextAlignmentOptions.Center;
        BuildLights(side.transform);

        firstButton = UIFactory.Button(side.transform, "New Game", () => { CancelSandboxStart(); GenerationMenu.Instance?.Open(); }, 44);
        UIFactory.HoverTint(firstButton);
        UIFactory.HoverTint(UIFactory.Button(side.transform, "Load Game", () => { CancelSandboxStart(); SaveLoadMenu.Instance?.Open(); }, 44));
        UIFactory.HoverTint(UIFactory.Button(side.transform, "Sandbox", StartSandbox, 44));
        UIFactory.HoverTint(UIFactory.Button(side.transform, "Options", () => SettingsWindow.Instance?.Open(), 44));
        UIFactory.HoverTint(UIFactory.Button(side.transform, "Exit", Exit, 44), new Color(0.40f, 0.17f, 0.17f, 1f));

        root.SetActive(false);
    }

    void BuildLights(Transform parent)
    {
        var row = UIFactory.NewUI(parent, "Lights");
        UIFactory.AddLayout(row, 16);
        var hl = row.AddComponent<HorizontalLayoutGroup>();
        hl.spacing = 8; hl.childAlignment = TextAnchor.MiddleCenter;
        hl.childControlWidth = true; hl.childControlHeight = true; hl.childForceExpandWidth = false;

        Color[] palette = { UITheme.Accent, UITheme.Good, UITheme.Accent, UITheme.Warn, UITheme.Accent, UITheme.Good, UITheme.Accent };
        var dots = new Image[palette.Length];
        for (int i = 0; i < palette.Length; i++)
        {
            var d = UIFactory.Panel(row.transform, "Dot", palette[i]);
            var le = d.gameObject.AddComponent<LayoutElement>();
            le.preferredWidth = 10; le.preferredHeight = 10; le.minWidth = 10; le.minHeight = 10;
            dots[i] = d;
        }
        row.AddComponent<BlinkingLights>().lights = dots;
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

    void Update()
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
        // A fresh world every time the menu comes up, not the one from last time.
        StartShowcase();
    }

    public void Close()
    {
        root.SetActive(false);
        if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
        TearDownShowcase();
        RestoreGameUI();
    }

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
        // The free area: everything right of the strip. The planet is a square fitted inside it with a
        // margin, so it stays centred in the open space at any aspect ratio.
        var free = UIFactory.NewUI(parent, "ShowcaseArea").GetComponent<RectTransform>();
        UIFactory.Stretch(free, PanelWidth, 0f, 0f, 0f);
        var frame = UIFactory.NewUI(free, "Frame").GetComponent<RectTransform>();
        frame.anchorMin = new Vector2(0.1f, 0.1f);
        frame.anchorMax = new Vector2(0.9f, 0.9f);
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
        camGo.transform.position = globe.position + new Vector3(0f, 0f, -3.2f * GlobeScale);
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
