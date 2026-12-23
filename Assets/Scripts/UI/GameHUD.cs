using UnityEngine;
using UnityEngine.UI;
using TMPro;

// Top command bar. Opens tool windows and the pause menu, controls simulation speed via a slider +
// pause/play (which remembers the last speed), toggles camera-follow on the selection, and shows the
// current species / research points / speed.
public class GameHUD : MonoBehaviour
{
    TMP_Text statusText;
    TMP_Text speedReadout;
    Button orbitBtn, terrainBtn, detailedBtn, followBtn, devBtn, objectsBtn, sandboxBtn, researchBtn;
    readonly Button[] speedButtons = new Button[TimeControl.Steps.Length];
    Button pauseBtn;
    // 2026-12-14 (race identity): a 2 px stripe along the bottom of the bar and the status strip's outline in
    // the player's race colour (RacePalette.ui), and the race's name written in it. Re-tinted on
    // SpeciesManager.OnSpeciesChanged (ApplyRaceAccent); nothing per frame.
    Image raceStripe;
    Outline stripOutline;
    string raceHex = "FFFFFF";

    public void Build(Transform canvas)
    {
        var bar = UIFactory.Panel(canvas, "HUDBar", UITheme.HeaderBg);
        var brt = bar.rectTransform;
        brt.anchorMin = new Vector2(0, 1); brt.anchorMax = new Vector2(1, 1);
        brt.pivot = new Vector2(0.5f, 1); brt.sizeDelta = new Vector2(0, 40); brt.anchoredPosition = Vector2.zero;

        raceStripe = UIFactory.Panel(bar.transform, "RaceStripe", UITheme.AccentDim);
        raceStripe.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;   // not one of the bar's buttons
        raceStripe.raycastTarget = false;
        var rsrt = raceStripe.rectTransform;
        rsrt.anchorMin = new Vector2(0f, 0f); rsrt.anchorMax = new Vector2(1f, 0f);
        rsrt.pivot = new Vector2(0.5f, 0f); rsrt.sizeDelta = new Vector2(0f, 2f); rsrt.anchoredPosition = Vector2.zero;

        var h = bar.gameObject.AddComponent<HorizontalLayoutGroup>();
        h.padding = new RectOffset(8, 8, 5, 5); h.spacing = 5;
        h.childControlWidth = true; h.childControlHeight = true;
        h.childForceExpandWidth = false; h.childForceExpandHeight = true;
        h.childAlignment = TextAnchor.MiddleLeft;

        BarButton(bar.transform, "Menu", 66, () => EscapeMenu.Instance?.Toggle());
        BarButton(bar.transform, "Species", 72, () => SpeciesWindow.Instance?.Toggle());
        // "Research" (was "Ore Codex"): the window is the tech tree first now — three pools, the core-
        // systems tree — with the ore codex below it. Same width, so the bar's budget is unchanged.
        // Hidden in Sandbox Mode (2026-12-18): everything is researched there, so there is no tree to use.
        researchBtn = BarButton(bar.transform, "Research", 84, () => ResearchWindow.Instance?.Toggle());
        BarButton(bar.transform, "Resources", 92, () => ResourceTreeWindow.Instance?.Toggle());   // empire→system→planet→city tree
        BarButton(bar.transform, "Tiles", 54, () => TileCatalogWindow.Instance?.Toggle());
        BarButton(bar.transform, "Codex", 58, () => AncientClueWindow.Instance?.Toggle());
        BarButton(bar.transform, "Notices", 70, () => NotificationManager.Instance?.ToggleHistory());
        BarButton(bar.transform, "Zone", 56, () => SystemContext.Zone?.Toggle());
        orbitBtn = BarButton(bar.transform, "Orbit", 58, () => OrbitControlPanel.Instance?.Toggle());
        // Terrain is a TAB of the Planet View now, not its own window — it edits that map, so it lives
        // on it. This opens the world and lands you on that tab.
        terrainBtn = BarButton(bar.transform, "Terrain", 68, OpenTerrainTab);
        detailedBtn = BarButton(bar.transform, "Map", 52, OpenDetailed);
        followBtn = BarButton(bar.transform, "Follow", 66, ToggleFollow);
        BarButton(bar.transform, "Fleet", 56, () => FleetWindow.Instance?.Toggle());
        BarButton(bar.transform, "Diplomacy", 86, () => DiplomacyWindow.Instance?.Toggle());   // 2026-12-20
        BarButton(bar.transform, "Build", 56, () => ShipyardWindow.Instance?.Toggle());
        // The grid ship designer (2026-12-08 outline §8). The Sandbox opens from inside it in Dev Mode,
        // so this is the bar's one new button.
        BarButton(bar.transform, "Design", 62, () => ShipDesignerWindow.Instance?.Toggle());
        BarButton(bar.transform, "Terraform", 84, () => TerraformWindow.Instance?.Toggle());
        BarButton(bar.transform, "Inspect", 68, () => InspectorWindow.Instance?.Toggle());
        BarButton(bar.transform, "Surface", 72, () => PlanetViewWindow.Instance?.Toggle());
        // Pull all the way back to the whole generated map in one click (Home also does it).
        BarButton(bar.transform, "⌂ Home", 70, () => CameraController.Instance?.ViewWholeGalaxy());
        // 2026-12-14: fly anywhere, at any angle (G does the same; Home or this bar's Home lands it).
        BarButton(bar.transform, "Fly", 44, FreeFlyCamera.ToggleFromButton);
        // Camera controls — pan/zoom/spin plus the three named zoom levels. Not Dev-gated: it moves the
        // camera and nothing else, and it is where the rotate control is actually written down.
        BarButton(bar.transform, "View", 56, () => ViewEditorWindow.Instance?.Toggle());
        // Free-look 3D globe of the selected body — spin it to any angle, including the poles and the far
        // side, which the fixed-pitch world camera can never reach.
        BarButton(bar.transform, "Globe", 60, () => PlanetGlobeWindow.Instance?.Toggle());
        // Every object in the galaxy, with a hide switch and a bin. Dev Mode only — it deletes things.
        //
        // SHOWN rather than greyed, unlike the other Dev-gated buttons, because the bar is nearly full at
        // the 1920 reference width: the fixed-width children plus the time controls and a minimum status
        // readout leave only ~100px of slack, and a permanently visible button spends a third of it to
        // display something that cannot be clicked. Dev Mode gets the width; normal play keeps the bar
        // exactly as it was.
        objectsBtn = BarButton(bar.transform, "Objects", 72, () => ObjectVisibilityWindow.Instance?.Toggle());
        objectsBtn.gameObject.SetActive(false);
        // SANDBOX (2026-12-14, Jacob: "make sure the sandbox is available in dev mode and easy to find for Raptok
        // while he is building and testing"). It was only on the main menu, behind Ctrl+Shift+B, and inside the
        // ship designer's dev row. Now an orange button sits right next to the Dev toggle whenever Dev Mode is
        // on (it appears and disappears like Objects, for the same bar-width reason).
        sandboxBtn = BarButton(bar.transform, "Sandbox", 72, () => SandboxWindow.Instance?.Toggle());
        UIFactory.Tooltip(sandboxBtn.gameObject, "Dev Mode sandbox tools: resources, techs, spawning, balance numbers, AI readout (also Ctrl+Shift+B).");
        // Orange on the button's own image (the colour block only tints it, which darkened it to brown).
        var sbImg = sandboxBtn.GetComponent<Image>(); if (sbImg != null) sbImg.color = new Color(0.85f, 0.45f, 0.1f);
        sandboxBtn.gameObject.SetActive(false);
        devBtn = BarButton(bar.transform, "Dev: OFF", 78, () => GameMode.Toggle());

        // Flexible gap: the time controls dock to the right edge, and the gap is what gives first when
        // the screen is narrow (the buttons only start to shrink once it is down to its 10px minimum).
        var gap = UIFactory.NewUI(bar.transform, "Spacer");
        var gapLE = gap.AddComponent<LayoutElement>();
        gapLE.minWidth = 10; gapLE.preferredWidth = 10; gapLE.flexibleWidth = 1;
        pauseBtn = BarButton(bar.transform, "Pause", 56, () => PlayerCommands.TogglePause());
        // Discrete speed buttons (2026-12-23): 0.25x .. 8x, the active one highlighted. At 1x one in-game
        // day lasts TimeControl.RealSecondsPerDayAt1x real seconds (see TimeControl). No continuous slider.
        for (int i = 0; i < TimeControl.Steps.Length; i++)
        {
            float s = TimeControl.Steps[i];
            var b = BarButton(bar.transform, SpeedTag(s), 34, () => PlayerCommands.SetSpeed(s));
            UIFactory.Tooltip(b.gameObject, $"{SpeedTag(s)} speed — one in-game day every {(TimeControl.RealSecondsPerDayAt1x / s):0.##} real seconds.");
            speedButtons[i] = b;
        }
        // Wide enough for "0001-01-01  1.0x" — this carries the DATE now, not just the multiplier.
        speedReadout = UIFactory.Text(bar.transform, "0001-01-01  1.0x", UITheme.SmallSize, UITheme.Accent, TextAlignmentOptions.Center);
        var sle = speedReadout.gameObject.AddComponent<LayoutElement>(); sle.preferredWidth = 122; sle.minWidth = 122;

        // ---- THE STATUS STRIP ----
        // Resources, species and research used to be the last item IN the bar, with whatever width the
        // ~21 buttons and the time controls left over: about 100px at 1920, for a readout that is 500+
        // wide now that it carries the empire's net rates. It overflowed leftwards over the buttons. It
        // gets its own slim strip, centred under the bar and sized to its content, instead.
        var strip = UIFactory.Panel(canvas, "HUDStatusStrip", new Color(UITheme.HeaderBg.r * 0.8f, UITheme.HeaderBg.g * 0.8f, UITheme.HeaderBg.b * 0.8f, 0.92f));
        var srt = strip.rectTransform;
        srt.anchorMin = srt.anchorMax = new Vector2(0.5f, 1f);
        srt.pivot = new Vector2(0.5f, 1f);
        srt.anchoredPosition = new Vector2(0, -40);
        srt.sizeDelta = new Vector2(600, StatusStripHeight);
        var sol = strip.gameObject.AddComponent<Outline>();
        sol.effectColor = new Color(UITheme.AccentDim.r, UITheme.AccentDim.g, UITheme.AccentDim.b, 0.6f);
        sol.effectDistance = new Vector2(1f, -1f);
        stripOutline = sol;
        var sh = strip.gameObject.AddComponent<HorizontalLayoutGroup>();
        sh.padding = new RectOffset(16, 16, 2, 2);
        sh.childControlWidth = true; sh.childControlHeight = true;
        sh.childForceExpandWidth = false; sh.childForceExpandHeight = true;
        sh.childAlignment = TextAnchor.MiddleCenter;
        var sfit = strip.gameObject.AddComponent<ContentSizeFitter>();
        sfit.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;

        statusText = UIFactory.Text(strip.transform, "", UITheme.SmallSize + 1, UITheme.SubText, TextAlignmentOptions.Center);
        statusText.textWrappingMode = TextWrappingModes.NoWrap;
        var stle = statusText.gameObject.AddComponent<LayoutElement>();
        stle.minWidth = 420;   // so the strip does not twitch in width as single digits tick over
        // Hover for the research breakdown (three pools, their income and focus); click opens Research.
        statusText.raycastTarget = true;
        var tip = statusText.gameObject.AddComponent<LiveHoverTip>();
        tip.text = ResearchBreakdown;
        tip.onClick = () => ResearchWindow.Instance?.Toggle();

        PlanetUI.OnBodySelected += HandleSelected;
        PlanetUI.OnClosed += UpdateContext;
        SpeciesManager.OnSpeciesChanged += ApplyRaceAccent;
        SpeciesManager.OnSpeciesChanged += UpdateStatus;
        ResearchManager.OnChanged += UpdateStatus;
        PlayerEconomy.OnChanged += UpdateStatus;
        TimeControl.OnChanged += UpdateSpeed;
        GameMode.OnChanged += UpdateContext;

        // The planet income bar (PlanetIncomeBar.cs, 2026-12-18): this strip's twin, hung under it while the
        // surface view is on one of your settled worlds. Guarded like the music player below.
        try { PlanetIncomeBar.Create(canvas, strip.color, sol.effectColor); }
        catch (System.Exception ex) { Debug.LogException(ex); }

        ApplyRaceAccent();
        UpdateContext();
        UpdateStatus();
        UpdateSpeed();

        // The music mini player (MusicPlayerUI.cs): its own small strip at the top-right under this bar,
        // because the bar has no room left. Guarded so a fault there can never cost the HUD.
        try { MusicMiniPlayer.Create(canvas); }
        catch (System.Exception ex) { Debug.LogException(ex); }
    }

    /// Height of the resource/research strip that hangs under the bar. Public so the toast stack can sit
    /// below it rather than over it.
    public const float StatusStripHeight = 26f;

    Button BarButton(Transform parent, string label, float width, System.Action onClick)
    {
        var b = UIFactory.Button(parent, label, onClick, 30);
        var le = b.GetComponent<LayoutElement>();
        // Shrinkable to ~80%: on a narrow screen the bar squeezes its buttons (whose labels auto-size down
        // to fit) instead of pushing the time controls off the right-hand edge.
        le.preferredWidth = width; le.minWidth = Mathf.Round(width * 0.8f); le.preferredHeight = 30;
        var lbl = b.GetComponentInChildren<TMP_Text>();
        if (lbl != null)
        {
            lbl.textWrappingMode = TextWrappingModes.NoWrap;
            lbl.enableAutoSizing = true;
            lbl.fontSizeMin = 10f;
            lbl.fontSizeMax = UITheme.BodySize;
            lbl.margin = new Vector4(3, 0, 3, 0);
        }
        // The bar is built once and never rebuilt, so it can light up under the cursor.
        UIFactory.HoverTint(b);
        return b;
    }

    void Spacer(Transform parent, float width)
    {
        var go = UIFactory.NewUI(parent, "Spacer");
        var le = go.AddComponent<LayoutElement>();
        le.preferredWidth = width; le.minWidth = width;
    }

    void OpenDetailed()
    {
        var b = PlanetUI.Selected;
        if (b == null) return;
        // Opens whatever the world's state allows. The window's own tabs gate themselves and say what's
        // missing (PlanetViewWindow.TabAvailable) — refusing to open it at all just meant the player
        // couldn't read the thing that would have told them what to do.
        PlanetViewWindow.Instance?.ShowFor(b);
    }

    void OpenTerrainTab()
    {
        var b = PlanetUI.Selected;
        if (b == null) return;
        PlanetViewWindow.Instance?.ShowFor(b, PlanetViewWindow.Tab.Terrain);
    }

    void ToggleFollow()
    {
        var cam = CameraController.Instance;
        bool newFollow = !(cam != null && cam.IsFollowing);
        CameraController.AutoFollow = newFollow;   // persists as the default for future selections
        var sel = PlanetUI.Selected;
        if (cam != null && sel != null && sel.visualObject != null)
        {
            if (newFollow) cam.FocusAndZoom(sel.visualObject.transform, sel.surfaceSize, true);
            else cam.ClearFocus();
        }
        UpdateContext();
    }

    void HandleSelected(CelestialBody b) => UpdateContext();

    void UpdateContext()
    {
        bool has = PlanetUI.Selected != null;
        bool dev = GameMode.DevMode;
        // Orbit / terrain editors are Dev-Mode sandbox tools.
        if (orbitBtn != null) orbitBtn.interactable = has && dev;
        if (terrainBtn != null) terrainBtn.interactable = has && dev;
        // Needs no selection — it lists the whole galaxy — but it does need Dev Mode, because it deletes.
        // Appears and disappears rather than greying; see the note where it is built.
        if (objectsBtn != null && objectsBtn.gameObject.activeSelf != dev) objectsBtn.gameObject.SetActive(dev);
        if (researchBtn != null && researchBtn.gameObject.activeSelf == SandboxMode.On) researchBtn.gameObject.SetActive(!SandboxMode.On);
        if (sandboxBtn != null && sandboxBtn.gameObject.activeSelf != dev)
        {
            sandboxBtn.gameObject.SetActive(dev);
            if (dev && Time.unscaledTime > 5f)
                NotificationManager.Instance?.Push("Dev Mode on", "The Sandbox button is on the top bar, next to DEV MODE (or press Ctrl+Shift+B).", null, NotifKind.Info);
        }
        if (devBtn != null)
        {
            var lbl = devBtn.GetComponentInChildren<TMP_Text>();
            if (lbl != null) lbl.text = dev ? "DEV MODE" : "Dev: OFF";
            var c = devBtn.colors;
            c.normalColor = dev ? new Color(0.5f, 0.25f, 0.1f) : UITheme.ButtonBg;
            devBtn.colors = c;
        }
        if (detailedBtn != null) detailedBtn.interactable = has;
        if (followBtn != null)
        {
            followBtn.interactable = has;
            var lbl = followBtn.GetComponentInChildren<TMP_Text>();
            if (lbl != null) lbl.text = (CameraController.Instance != null && CameraController.Instance.IsFollowing) ? "Unfollow" : "Follow";
        }
        UpdateStatus();
    }

    void ApplyRaceAccent()
    {
        var pal = RacePalette.Player;
        raceHex = ColorUtility.ToHtmlStringRGB(pal.ui);
        if (raceStripe != null) raceStripe.color = new Color(pal.ui.r, pal.ui.g, pal.ui.b, 0.85f);
        if (stripOutline != null) stripOutline.effectColor = new Color(pal.uiDim.r, pal.uiDim.g, pal.uiDim.b, 0.8f);
        PlanetIncomeBar.Instance?.SetAccent(new Color(pal.uiDim.r, pal.uiDim.g, pal.uiDim.b, 0.8f));
    }

    void UpdateStatus()
    {
        if (statusText == null) return;
        // The income beside the bank, so a new laboratory visibly does something (ResearchManager.IncomePerSecond).
        //
        // THREE POOLS (2026-12-08): each with its own colour mark, then the TOTAL income. Hover breaks it
        // down (ResearchBreakdown). Letters, not glyphs: the TMP default font has no pictographs (see
        // SpeedLabel), so the "icon" is a coloured tag the same colour as the pool everywhere else.
        // (2026-12-09) The pools carry their ResourceIcons symbol now (PoolTag), and the resources theirs.
        float rpIncome = ResearchManager.IncomePerSecond();
        string rpRate = rpIncome > 0.005f ? $" <color=#{ResourceIcons.HexOf(ResourceKind.Research)}>(+{rpIncome:0.0}/day)</color>" : "";
        statusText.text = $"{EmpireResources()}   ·   <b><color=#{raceHex}>{SpeciesManager.Current.name}</color></b>   ·   " +
            $"{PoolTag(ResearchPool.Physics)} <b>{ResearchManager.PoolPoints(ResearchPool.Physics)}</b> " +
            $"{PoolTag(ResearchPool.Society)} <b>{ResearchManager.PoolPoints(ResearchPool.Society)}</b> " +
            $"{PoolTag(ResearchPool.Engineering)} <b>{ResearchManager.PoolPoints(ResearchPool.Engineering)}</b>{rpRate}";
    }

    // ---- EMPIRE-WIDE RESOURCES (2026-12-09) ----
    //
    // The stock is the empire's one pooled stockpile (PlayerEconomy) against the sum of every owned world's
    // storage (PlayerEconomy.Capacity), and beside each is the empire's NET rate: every owned world's books
    // added together (WorldEconomy.Empire) — the same numbers each Planet View's stats strip shows for its
    // own world. Rates are re-read once a second (Update), not on every economy tick.
    float empMetalNet, empEnergyNet, empWaterNet, empFoodNet;
    float nextEmpireRefresh;

    string EmpireResources()
    {
        float cap = PlayerEconomy.Capacity(ResourceType.Metal);
        return $"{OneResource("Metal", ResourceType.Metal, cap, empMetalNet)}   " +
               $"{OneResource("Energy", ResourceType.Energy, cap, empEnergyNet)}   " +
               $"{OneResource("Water", ResourceType.Water, cap, empWaterNet)}" +
               // Drinking water (WaterSupply): a dry stockpile is a crisis, so it says so on the bar.
               (WaterSupply.Dry ? " <size=10><color=#FF6659><b>DRY</b></color></size>" : "") +
               // Food (2026-12-10): the banked surplus, which the Sylvans build with (SpeciesCosts).
               $"   {OneResource("Food", ResourceType.Food, cap, empFoodNet)}";
    }

    /// "[icon] 812/3000 +1.2" — the resource's symbol (ResourceIcons) instead of its name; the hover
    /// (ResearchBreakdown) still spells the names out.
    static string OneResource(string label, ResourceType t, float cap, float net)
    {
        float v = PlayerEconomy.Get(t);
        string icon = ResourceIcons.Tag(ResourceIcons.Of(t));
        string rate = Mathf.Abs(net) < 0.05f ? ""
            : net > 0f ? $" <size=10><color=#4DFF6E>+{net:0.0}</color></size>"
                       : $" <size=10><color=#FF6659>{net:0.0}</color></size>";
        bool full = v >= cap - 0.01f;
        return full
            ? $"{icon}<color=#FFBF4D>{v:F0}/{cap:F0} {label} FULL</color>{rate}"
            : $"{icon}{v:F0}<size=10><color=#7C8CA0>/{cap:F0}</color></size>{rate}";
    }

    void RefreshEmpireRates()
    {
        var e = WorldEconomy.Empire(out _);
        float m = e.metal - e.metalUpkeep, en = e.EnergyNet, w = e.water - e.waterUpkeep, f = e.foodBanked;
        bool changed = Mathf.Abs(m - empMetalNet) > 0.01f || Mathf.Abs(en - empEnergyNet) > 0.01f || Mathf.Abs(w - empWaterNet) > 0.01f
                    || Mathf.Abs(f - empFoodNet) > 0.01f;
        empMetalNet = m; empEnergyNet = en; empWaterNet = w; empFoodNet = f;
        if (changed) UpdateStatus();
    }

    /// The pool's mark: its symbol (ResourceIcons: atom / book / spanner) and a short coloured tag, used in
    /// the HUD, the research window and tooltips.
    public static string PoolTag(ResearchPool p) => $"{ResourceIcons.Tag(ResourceIcons.Of(p))}<color=#{PoolHex(p)}><b>{PoolShort(p)}</b></color>";
    public static string PoolShort(ResearchPool p) => p == ResearchPool.Physics ? "PHY" : p == ResearchPool.Society ? "SOC" : "ENG";
    public static string PoolHex(ResearchPool p) => p == ResearchPool.Physics ? "5AB4FF" : p == ResearchPool.Society ? "5AD88C" : "FFAA4D";

    static string ResearchBreakdown()
    {
        var sb = new System.Text.StringBuilder();
        float total = ResearchManager.IncomePerSecond();
        sb.Append($"{ResourceIcons.Tag(ResourceKind.Research)} <b>Research</b>  total +{total:0.0}/day · {ResearchManager.ResearchPoints} banked\n");
        foreach (ResearchPool p in System.Enum.GetValues(typeof(ResearchPool)))
            sb.Append($"{PoolTag(p)} {p}: <b>{ResearchManager.PoolPoints(p)}</b> banked · +{ResearchManager.IncomePerSecond(p):0.0}/day " +
                      $"<color=#9FB4C8>({ResearchManager.Focus(p) * 100f:0}% focus)</color>\n");
        sb.Append("<color=#9FB4C8>Labs and stations are shared out by focus; surveys pay Physics. Click to open Research.</color>");

        // The empire's economy: every owned world's books added together (WorldEconomy.Empire).
        var e = WorldEconomy.Empire(out int worlds);
        sb.Append($"\n\n<b>Empire economy</b> <color=#9FB4C8>— {worlds} world{(worlds == 1 ? "" : "s")} added together, per day</color>\n");
        sb.Append($"{ResourceIcons.Tag(ResourceKind.Metal)} Metal <color=#4DFF6E>+{e.metal:0.0}</color> <color=#FF6659>-{e.metalUpkeep:0.0}</color> = {WorldEconomy.Signed(e.metal - e.metalUpkeep)}\n");
        sb.Append($"{ResourceIcons.Tag(ResourceKind.Energy)} Energy <color=#4DFF6E>+{e.energyMade:0.0}</color> <color=#FF6659>-{e.energyUsed:0.0}</color> = {WorldEconomy.Signed(e.EnergyNet)}\n");
        sb.Append($"{ResourceIcons.Tag(ResourceKind.Water)} Water <color=#4DFF6E>+{e.water:0.0}</color> <color=#FF6659>-{e.waterUpkeep:0.0}</color> = {WorldEconomy.Signed(e.water - e.waterUpkeep)}" +
                  (e.waterDrunk > 0f ? $" <color=#9FB4C8>({e.waterDrunk:0.0} drunk by your people{(WaterSupply.Dry ? " — the reservoirs are DRY" : "")})</color>" : "") + "\n");
        sb.Append($"{ResourceIcons.Tag(ResourceKind.Food)} Food (Biomass): farms feed {e.foodMade:0}, people eat {e.foodEaten:0}; " +
                  $"the surplus banks <color=#4DFF6E>+{e.foodBanked:0.0}</color> food/day into the stockpile" +
                  (SpeciesCosts.PlayerUsesFood ? " — your people grow their buildings and ships from it" : "") + "\n");
        sb.Append($"{ResourceIcons.Tag(ResourceKind.Storage)} Storage: {PlayerEconomy.Capacity(ResourceType.Metal):0} per resource across all worlds");
        return sb.ToString();
    }

    void UpdateSpeed()
    {
        if (speedReadout != null) speedReadout.text = SpeedLabel();
        RefreshSpeedButtons();
    }

    static string SpeedTag(float s) => $"{s.ToString("0.##")}x";

    // Light up the active speed; grey the rest. When paused, none is active and Pause reads "Resume".
    void RefreshSpeedButtons()
    {
        bool paused = TimeControl.IsPaused;
        float cur = TimeControl.Current;
        for (int i = 0; i < speedButtons.Length; i++)
        {
            var b = speedButtons[i];
            if (b == null) continue;
            bool active = !paused && Mathf.Abs(TimeControl.Steps[i] - cur) < 0.001f;
            var c = b.colors;
            c.normalColor = active ? UITheme.ButtonActive : UITheme.ButtonBg;
            c.selectedColor = c.normalColor;
            b.colors = c;
        }
        if (pauseBtn != null)
        {
            var lbl = pauseBtn.GetComponentInChildren<TMP_Text>();
            if (lbl != null) lbl.text = paused ? "Resume" : "Pause";
        }
    }

    /// The speed control's caption: the DATE, with the multiplier after it.
    ///
    /// The date leads because it is the number that answers a question the player has ("how long has
    /// this taken?", "how long until the colony ship lands?"), while the multiplier answers one they
    /// already know the answer to — they set it. One second of game time is one in-game day
    /// (GameCalendar), so this advances visibly at 1x rather than being a decoration that only moves
    /// when fast-forwarding.
    static string SpeedLabel()
    {
        string date = GameCalendar.Short();
        // "PAUSED" rather than a pause GLYPH, and it has to be. This used to read "❚❚" (U+275A, HEAVY
        // VERTICAL BAR), which LiberationSans SDF — the TMP default — does not contain. TextMeshPro
        // does not fail quietly on a missing glyph: it substitutes □ and logs a warning EVERY time the
        // text is measured or rebuilt, which for a label that repaints as the date ticks meant the
        // console filled with the same warning forever and drowned out everything else.
        //
        // Any decorative glyph outside the font's range would do the same, so the rule here is ASCII
        // unless a glyph has been confirmed present in the SDF asset. A word also parallels the other
        // branch, which already spells out a value ("1x", "2x") rather than drawing an icon.
        return TimeControl.IsPaused ? $"{date}  PAUSED" : $"{date}  {TimeControl.Current:0.##}x";
    }

    // The date changes on its own, without anything raising an event the HUD subscribes to — so unlike
    // every other readout here it has to be polled. Cheap: two integer divisions and a string, once a
    // frame, and only when the whole-day number has actually moved.
    int lastShownDay = -1;

    static readonly PerfSection PerfUpdate = PerfProbe.Section("GameHUD.Update");   // PerfOverlay / Unity Profiler
    void Update()
    {
        using var perf = PerfUpdate.Measure();
        if (Time.unscaledTime >= nextEmpireRefresh)
        {
            nextEmpireRefresh = Time.unscaledTime + 1f;
            RefreshEmpireRates();
        }
        int day = (int)GameCalendar.TotalDays;
        if (day == lastShownDay) return;
        lastShownDay = day;
        if (speedReadout != null) speedReadout.text = SpeedLabel();
    }

    void OnDestroy()
    {
        PlanetUI.OnBodySelected -= HandleSelected;
        PlanetUI.OnClosed -= UpdateContext;
        SpeciesManager.OnSpeciesChanged -= ApplyRaceAccent;
        SpeciesManager.OnSpeciesChanged -= UpdateStatus;
        ResearchManager.OnChanged -= UpdateStatus;
        PlayerEconomy.OnChanged -= UpdateStatus;
        TimeControl.OnChanged -= UpdateSpeed;
        GameMode.OnChanged -= UpdateContext;
    }
}
