using UnityEngine;
using UnityEngine.UI;

// Unified settings: sound (volume/mute) and the space background / view. This is the one place for
// the "game vibe" controls, opened from the pause menu or the HUD. Since 2026-12-14 in three tabs:
// Audio, Graphics, Gameplay (see "Tabs" below).
public class SettingsWindow : MonoBehaviour
{
    public static SettingsWindow Instance;

    GameObject root;
    Toggle muteT, spaceT, cityGrowthT, pixelT, shieldT, damageT, musicMuteT, genLooksT, perfT;
    Toggle autoRoadsT;   // 2026-12-14 auto-roads: the default for every world
    // 2026-12-18 camera feel (CameraPrefs, docs/camera.md)
    Slider camPanS, camZoomS;
    Toggle camInvertT, camEdgeT, camDoubleT;
    Slider volS, effS, humS, ambS, musicS, rS, gS, bS, combatS;
    Button combatFxB;
    Button battlePromptB;   // 2026-12-18 fleet behaviour: the game-wide battle prompt default (BattlePrompt)
    TMPro.TMP_Text nowPlayingT;
    int shownMusicSerial = int.MinValue;
    bool shownMusicOff, shownMusicPaused;
    RawImage musicPlayGlyph;
    RectTransform musicHeader;
    ScrollRect mainScroll;
    int scrollToMusicFrames;
    Image swatch;
    bool suppress;

    public static void Create(Transform parent)
    {
        if (Instance != null) return;
        var go = new GameObject("SettingsWindow");
        go.transform.SetParent(parent, false);
        Instance = go.AddComponent<SettingsWindow>();
        // The ship-effect switches are persisted; read them before anything is drawn.
        ShipFxPrefs.Load();
        Instance.Build(parent);
    }

    // ---- Tabs (2026-12-14) ----
    // "Audio tab: Master Volume at top, then organized sliders for music, ambience, SFX." The one long
    // scrolling list became three tabs — Audio, Graphics, Gameplay — each its own scroll view, shown one at
    // a time. No setting was added or removed, and every control still writes and persists through exactly
    // the call it did before; only where it is drawn changed. Audio now leads with Master Volume, then
    // Mute, then the sound effects (Effects, Combat, Hum), Ambience and Music.
    enum Tab { Audio, Graphics, Gameplay }
    static readonly string[] TabNames = { "Audio", "Graphics", "Gameplay" };
    GameObject[] tabPages;
    Button[] tabButtons;

    void Build(Transform parent)
    {
        var content = UIFactory.Window(parent, "Settings", new Vector2(440, 490), out root, out _);
        root.GetComponent<RectTransform>().anchoredPosition = Vector2.zero;

        // Tab strip across the top of the content area; the pages fill the rest below it.
        var strip = UIFactory.NewUI(content, "Tabs");
        var srt = strip.GetComponent<RectTransform>();
        srt.anchorMin = new Vector2(0f, 1f); srt.anchorMax = new Vector2(1f, 1f);
        srt.pivot = new Vector2(0.5f, 1f);
        srt.sizeDelta = new Vector2(0f, 28f);
        srt.anchoredPosition = Vector2.zero;
        var hl = strip.AddComponent<HorizontalLayoutGroup>();
        hl.spacing = 4;
        hl.childControlWidth = true; hl.childControlHeight = true;
        hl.childForceExpandWidth = true; hl.childForceExpandHeight = true;

        var pages = UIFactory.NewUI(content, "Pages").GetComponent<RectTransform>();
        UIFactory.Stretch(pages, 0f, 0f, 34f, 0f);

        tabPages = new GameObject[TabNames.Length];
        tabButtons = new Button[TabNames.Length];
        var cols = new RectTransform[TabNames.Length];
        ScrollRect[] scrolls = new ScrollRect[TabNames.Length];
        for (int i = 0; i < TabNames.Length; i++)
        {
            var page = UIFactory.NewUI(pages, TabNames[i] + "Page");
            UIFactory.Stretch(page.GetComponent<RectTransform>());
            scrolls[i] = UIFactory.ScrollView(page.transform, out RectTransform pageCol);
            cols[i] = pageCol;
            tabPages[i] = page;
            var tab = (Tab)i;   // captured per iteration
            tabButtons[i] = UIFactory.Button(strip.transform, TabNames[i], () => ShowTab(tab), 26);
        }
        mainScroll = scrolls[(int)Tab.Audio];

        // ================= AUDIO =================
        var col = cols[(int)Tab.Audio];
        volS = UIFactory.LabeledSlider(col, "Master Volume", 0f, 1f, 0.8f, v => { if (!suppress) SimpleAudio.Instance?.SetVolume(v); }, "F2");
        muteT = UIFactory.Toggle(col, "Mute all sound", false, on => { if (!suppress) SimpleAudio.Instance?.SetMuted(on); });

        UIFactory.Label(col, "SOUND EFFECTS", UITheme.SmallSize, UITheme.Accent, 18);
        effS = UIFactory.LabeledSlider(col, "Effects (clicks & alerts)", 0f, 1f, 0.9f, v => { if (!suppress) SimpleAudio.Instance?.SetEffectsVolume(v); }, "F2");
        combatS = UIFactory.LabeledSlider(col, "Combat sounds (weapons, hits, fires)", 0f, 1f, 0.9f, v => { if (!suppress) SimpleAudio.Instance?.SetCombatVolume(v); }, "F2");
        humS = UIFactory.LabeledSlider(col, "Deep Hum (constant drone)", 0f, 1f, 1.0f, v => { if (!suppress) SimpleAudio.Instance?.SetHumVolume(v); }, "F2");
        BuildDroneStyleButtons(col);

        UIFactory.Label(col, "AMBIENCE", UITheme.SmallSize, UITheme.Accent, 18);
        ambS = UIFactory.LabeledSlider(col, "Ambient Chirps & Space Noises", 0f, 1f, 0.6f, v => { if (!suppress) SimpleAudio.Instance?.SetAmbientVolume(v); }, "F2");

        // The songs (MusicDirector): their own knob and mute, persisted. Master mute still silences them.
        // Their own heading, so the HUD mini player's note can open the window scrolled to it (OpenMusic).
        musicHeader = UIFactory.Label(col, "MUSIC", UITheme.SmallSize, UITheme.Accent, 18).rectTransform;
        musicS = UIFactory.LabeledSlider(col, "Music", 0f, 1f, MusicDirector.Volume, v => { if (!suppress) MusicDirector.SetVolume(v); }, "F2");
        musicMuteT = UIFactory.Toggle(col, "Mute music", MusicDirector.Muted, on => { if (!suppress) MusicDirector.SetMuted(on); });
        BuildMusicTransport(col);
        // Every song: click one to play it now (MusicPlayerUI.cs).
        MusicTrackList.Build(col, mainScroll, 178f);

        // ================= GRAPHICS =================
        col = cols[(int)Tab.Graphics];
        BuildQualitySection(col);   // 2026-12-17: presets + Advanced dials (GraphicsQuality)
        UIFactory.Label(col, "BACKGROUND / VIEW", UITheme.SmallSize, UITheme.Accent, 18);
        spaceT = UIFactory.Toggle(col, "Show space background", true, on => { if (!suppress) SpaceBackground.Instance?.SetEnabled(on); });
        // The background's own controls sit with its switch (they used to come after the SHIPS section,
        // where "the solid colour below" pointed at nothing in particular).
        UIFactory.Label(col, "<size=10><color=#7C8CA0>When off, the solid colour at the bottom of this tab is used.</color></size>",
                        UITheme.SmallSize, UITheme.SubText, 18);
        UIFactory.Button(col, "Regenerate Space", () => SpaceBackground.Instance?.Regenerate(), 30);

        UIFactory.Label(col, "SHIPS", UITheme.SmallSize, UITheme.Accent, 18);
        pixelT = UIFactory.Toggle(col, "Pixelated ships", ShipPixelation.On, on => { if (!suppress) ShipPixelation.Set(on); });
        UIFactory.Label(col, "<size=10><color=#7C8CA0>Hulls are drawn at half resolution with crisp pixels; planets, " +
                             "effects and the interface stay sharp.</color></size>", UITheme.SmallSize, UITheme.SubText, 30);
        shieldT = UIFactory.Toggle(col, "Show shield bubbles", ShieldBubble.Enabled, on => { if (!suppress) ShipFxPrefs.SetShields(on); });
        damageT = UIFactory.Toggle(col, "Battle damage smoke & fire", ShipLights.DamageEffects, on => { if (!suppress) ShipFxPrefs.SetDamage(on); });
        // Combat effects High / Medium / Low (CombatFx: beams, debris, wrecks, fires, voices).
        combatFxB = UIFactory.Button(col, CombatFx.Label, () => { if (suppress) return; CombatFx.Cycle(); SyncCombatFx(); }, 26);
        UIFactory.Tooltip(combatFxB.gameObject, "Beams, wrecks, flying debris, fires, turret animation and combat voices. " +
            "Auto follows Graphics > Quality (Low preset = Low, Medium and up = High). Click to cycle Auto / High / Medium / Low.");
        // Surface traffic High / Medium / Low / Off (Visual/SurfaceTraffic.cs: craft on the Planet View).
        Button trafficB = null;
        trafficB = UIFactory.Button(col, SurfaceTrafficSettings.Label, () =>
        {
            if (suppress) return;
            SurfaceTrafficSettings.Cycle();
            var trafficLabel = trafficB != null ? trafficB.GetComponentInChildren<TMPro.TMP_Text>() : null;
            if (trafficLabel != null) trafficLabel.text = SurfaceTrafficSettings.Label;
        }, 26);
        // Designed ship looks: Generated (from the design's own layout, ShipModelGen) / Class art (off).
        genLooksT = UIFactory.Toggle(col, "Designed ship looks: generated (off = class art)", ShipModelGen.Generated, on => { if (!suppress) ShipModelGen.SetGenerated(on); });

        // The corner readout of frame rate, game speed and the costliest systems (PerfOverlay), plus a
        // "[Perf]" line in the log every ten seconds while it is on.
        UIFactory.Label(col, "PERFORMANCE", UITheme.SmallSize, UITheme.Accent, 18);
        perfT = UIFactory.Toggle(col, "Performance overlay", PerfOverlay.On, on => { if (!suppress) PerfOverlay.Set(on); });
        UIFactory.Label(col, "<size=10><color=#7C8CA0>FPS, frame time, game speed and the costliest systems in the " +
                             "bottom-right corner; logs a [Perf] summary every 10 s while on.</color></size>",
                        UITheme.SmallSize, UITheme.SubText, 30);

        UIFactory.Label(col, "BACKGROUND COLOUR", UITheme.SmallSize, UITheme.Accent, 18);
        rS = UIFactory.LabeledSlider(col, "Red", 0f, 1f, 0.02f, _ => ApplyColor(), "F2");
        gS = UIFactory.LabeledSlider(col, "Green", 0f, 1f, 0.03f, _ => ApplyColor(), "F2");
        bS = UIFactory.LabeledSlider(col, "Blue", 0f, 1f, 0.06f, _ => ApplyColor(), "F2");
        swatch = UIFactory.Panel(col, "Swatch", new Color(0.02f, 0.03f, 0.06f));
        UIFactory.AddLayout(swatch.gameObject, 26);

        // ================= GAMEPLAY =================
        col = cols[(int)Tab.Gameplay];

        // 2026-12-18 camera feel (CameraPrefs; every camera reads them: galaxy / system, the surface view).
        UIFactory.Label(col, "CAMERA", UITheme.SmallSize, UITheme.Accent, 18);
        camPanS = UIFactory.LabeledSlider(col, "Camera speed (pan and turn)", CameraPrefs.MinSpeed, CameraPrefs.MaxSpeed,
            CameraPrefs.PanSpeed, v => { if (!suppress) CameraPrefs.SetPanSpeed(v); }, "F2");
        camZoomS = UIFactory.LabeledSlider(col, "Zoom speed (per wheel notch)", CameraPrefs.MinSpeed, CameraPrefs.MaxSpeed,
            CameraPrefs.ZoomSpeed, v => { if (!suppress) CameraPrefs.SetZoomSpeed(v); }, "F2");
        camInvertT = UIFactory.Toggle(col, "Invert drag-pan (move the camera, not the map)", CameraPrefs.InvertDrag,
            on => { if (!suppress) CameraPrefs.SetInvertDrag(on); });
        camEdgeT = UIFactory.Toggle(col, "Edge pan (cursor at a screen edge pans)", CameraPrefs.EdgePan,
            on => { if (!suppress) CameraPrefs.SetEdgePan(on); });
        camDoubleT = UIFactory.Toggle(col, "Double-click flies the camera there", CameraPrefs.DoubleClickFly,
            on => { if (!suppress) CameraPrefs.SetDoubleClickFly(on); });
        UIFactory.Label(col, "<size=10><color=#7C8CA0>WASD / arrows pan, right-drag grabs the map, wheel zooms toward the cursor, " +
                             "Q / E or middle-drag turn, F follows the selection, Home shows the whole galaxy. " +
                             "Alt+Shift+1..5 saves a camera bookmark, Alt+1..5 flies back to it.</color></size>",
                        UITheme.SmallSize, UITheme.SubText, 44);

        UIFactory.Label(col, "COLONIES", UITheme.SmallSize, UITheme.Accent, 18);
        // Taste, not balance — some people want a world to stay exactly as they built it.
        cityGrowthT = UIFactory.Toggle(col, "Organic city growth", GameConfig.OrganicCityGrowth,
            on => { if (!suppress) GameConfig.SetOrganicCityGrowth(on); });
        UIFactory.Label(col, "<size=10><color=#7C8CA0>Colonies grow their own settlements as they populate, and those " +
                             "take up ground you might have wanted. Off: worlds only ever hold what you place.</color></size>",
                        UITheme.SmallSize, UITheme.SubText, 30);
        // 2026-12-14 auto-roads: the default for every world; the Planet View toolbox (AR) overrides it per world.
        autoRoadsT = UIFactory.Toggle(col, "Auto-build roads", AutoRoads.DefaultOn,
            on => { if (!suppress) AutoRoads.SetDefault(on); });
        UIFactory.Label(col, "<size=10><color=#7C8CA0>Your worlds lay roads between their cities and out to buildings past your " +
                             "Power Infrastructure, and upgrade the busiest to Interstates once researched, paying as you would. " +
                             "Switch it per world with AR in the Planet View toolbox. A road you bulldoze is never rebuilt.</color></size>",
                        UITheme.SmallSize, UITheme.SubText, 30);

        // 2026-12-18 autosave (SaveLoad/Autosave.cs): Off / 2 / 5 / 10 / 15 minutes of unpaused play, persisted.
        UIFactory.Label(col, "SAVING", UITheme.SmallSize, UITheme.Accent, 18);
        Button autosaveB = null;
        autosaveB = UIFactory.Button(col, Autosave.IntervalLabel, () =>
        {
            if (suppress) return;
            Autosave.CycleInterval();
            var autosaveLabel = autosaveB != null ? autosaveB.GetComponentInChildren<TMPro.TMP_Text>() : null;
            if (autosaveLabel != null) autosaveLabel.text = Autosave.IntervalLabel;
        }, 26);
        UIFactory.Label(col, "<size=10><color=#7C8CA0>Counts real minutes of unpaused play and keeps the last three as " +
                             "Autosave 1-3 in the Load menu. F5 quicksaves to \"Quicksave\".</color></size>",
                        UITheme.SmallSize, UITheme.SubText, 30);

        // 2026-12-18 (decisions-2026-12-18 item 6): "Ask every time at first. Give the player an option to be
        // offered a battle only above a ship size, set in Settings or with a fleet behaviour button." The game-wide
        // default (PlayerPrefs); a ship or fleet can override it from the command bar's Behaviour button.
        UIFactory.Label(col, "BATTLES", UITheme.SmallSize, UITheme.Accent, 18);
        battlePromptB = UIFactory.Button(col, BattlePromptLabel(), () =>
        {
            if (suppress) return;
            PlayerCommands.CycleGlobalPrompt();
            SyncBattlePrompt();
        }, 26);
        UIFactory.Label(col, "<size=10><color=#7C8CA0>Whether a battle offers Take command / Auto-resolve: always, only when the " +
                             "enemy brings a ship of that size class or larger, or never. Click to cycle. Fleets and ships can " +
                             "override it with the Behaviour button. (The battle screen itself is still to come.)</color></size>",
                        UITheme.SmallSize, UITheme.SubText, 44);

        ShowTab(Tab.Audio);
        root.SetActive(false);
    }

    /// Show one tab's page and mark its button (driven through the ColorBlock, as SyncDroneStyle explains).
    void ShowTab(Tab tab)
    {
        if (tabPages == null) return;
        for (int i = 0; i < tabPages.Length; i++)
        {
            bool on = i == (int)tab;
            if (tabPages[i] != null) tabPages[i].SetActive(on);
            if (tabButtons == null || i >= tabButtons.Length || tabButtons[i] == null) continue;
            var c = tabButtons[i].colors;
            c.normalColor = on ? UITheme.ButtonActive : UITheme.ButtonBg;
            c.highlightedColor = c.normalColor;
            c.selectedColor = c.normalColor;
            tabButtons[i].colors = c;
        }
    }

    // ---- Graphics quality (2026-12-17, docs/sphere-surface-spec.md §3 stage 4) ----
    // A preset row (Low / Medium / High / Ultra) and an Advanced foldout with one control per
    // GraphicsQuality dial. Every control writes through GraphicsQuality.SetPreset / SetDials, which save
    // and fire Changed (GraphicsRuntime, the sky, the LOD components and the globe builders listen). A dial
    // moved by hand turns the preset into Custom unless the set still matches a preset exactly.
    static readonly GraphicsQuality.Preset[] PresetOrder =
        { GraphicsQuality.Preset.Low, GraphicsQuality.Preset.Medium, GraphicsQuality.Preset.High, GraphicsQuality.Preset.Ultra };
    Button[] presetBtns;
    TMPro.TMP_Text presetNote;
    GameObject advancedBox;
    TMPro.TMP_Text advancedLabel;
    bool advancedOpen;
    Toggle bloomT;
    readonly System.Collections.Generic.List<System.Action> dialSyncs = new System.Collections.Generic.List<System.Action>();

    void BuildQualitySection(Transform col)
    {
        UIFactory.Label(col, "QUALITY", UITheme.SmallSize, UITheme.Accent, 18);
        var row = UIFactory.NewUI(col, "Presets");
        UIFactory.AddLayout(row, 28);
        var h = row.AddComponent<HorizontalLayoutGroup>();
        h.spacing = 4;
        h.childControlWidth = true; h.childControlHeight = true;
        h.childForceExpandWidth = true; h.childForceExpandHeight = true;
        presetBtns = new Button[PresetOrder.Length];
        for (int i = 0; i < PresetOrder.Length; i++)
        {
            var p = PresetOrder[i];   // captured per iteration
            presetBtns[i] = UIFactory.Button(row.transform, GraphicsQuality.PresetName(p), () =>
            {
                if (suppress) return;
                GraphicsQuality.SetPreset(p);
                SyncQuality(true);
            }, 26);
        }
        presetNote = UIFactory.Label(col, "", UITheme.SmallSize, UITheme.SubText, 30);

        var adv = UIFactory.Button(col, "Show advanced settings", () =>
        {
            advancedOpen = !advancedOpen;
            if (advancedBox != null) advancedBox.SetActive(advancedOpen);
            if (advancedLabel != null) advancedLabel.text = advancedOpen ? "Hide advanced settings" : "Show advanced settings";
        }, 26);
        advancedLabel = adv.GetComponentInChildren<TMPro.TMP_Text>();

        advancedBox = UIFactory.NewUI(col, "Advanced");
        UIFactory.VerticalLayout(advancedBox.GetComponent<RectTransform>(), 6f, new RectOffset(0, 0, 0, 0));
        var box = advancedBox.transform;

        UIFactory.Label(box, "<size=10><color=#7C8CA0>Moving any of these switches the preset to Custom.</color></size>",
                        UITheme.SmallSize, UITheme.SubText, 18);
        DialSlider(box, "Detail distance (LOD)", 0.3f, 3f, false,
            d => d.lodDistance, (d, v) => { d.lodDistance = v; return d; }, v => "x" + v.ToString("F2"),
            "How far out full detail is kept: ship models, star surfaces, atmospheres. Bigger = more detail, slower.");
        DialSlider(box, "Shader detail", 0, 2, true,
            d => d.shaderComplexity, (d, v) => { d.shaderComplexity = Mathf.RoundToInt(v); return d; },
            v => GraphicsQuality.ShaderName(Mathf.RoundToInt(v)),
            "Simple: no animated star surfaces, cheaper bloom. Standard: star surfaces up close. Full: coronal streamers, extra nebula, best bloom.");
        DialSlider(box, "Atmospheres", 0, 2, true,
            d => d.atmosphereQuality, (d, v) => { d.atmosphereQuality = Mathf.RoundToInt(v); return d; },
            v => GraphicsQuality.AtmosphereName(Mathf.RoundToInt(v)),
            "Glow: a flat glow ring. Limb: the lit atmosphere shell. Full: shell plus inner haze and a sunset band at the terminator.");
        // 2026-12-18: planet cloud layers (CloudLod / PlanetAppearance.AddClouds). Applies live.
        DialSlider(box, "Clouds", 1, 4, true,
            d => d.clouds, (d, v) => { d.clouds = Mathf.RoundToInt(v); return d; },
            v => GraphicsQuality.CloudName(Mathf.RoundToInt(v)),
            "Planet cloud layers. Off: none on the map. Light: a smaller cloud map and a coarser shell. Standard: the usual look. Full: a sharper cloud map and a smoother shell.");
        DialSlider(box, "Background detail", 0.25f, 2.5f, false,
            d => d.backgroundDetail, (d, v) => { d.backgroundDetail = v; return d; }, v => "x" + v.ToString("F2"),
            "How many background stars, nebula clouds and distant galaxies, and the nebula's resolution.");
        DialSlider(box, "Particles", 0.1f, 2f, false,
            d => d.particles, (d, v) => { d.particles = v; return d; }, v => "x" + v.ToString("F2"),
            "Sparks, debris and smoke in explosions, impacts and hull damage, building smoke and sparks on the Planet View, " +
            "and (with Combat effects on Auto) the beam, wreck and debris budgets.");
        DialSlider(box, "Belt and ring debris", 0.1f, 3f, false,
            d => d.beltDensity, (d, v) => { d.beltDensity = v; return d; }, v => "x" + v.ToString("F2"),
            "How many rocks a planetary ring or asteroid belt draws near the camera.");
        DialSlider(box, "Surface grid lines", 0, 2, true,
            d => d.surfaceGridDetail, (d, v) => { d.surfaceGridDetail = Mathf.RoundToInt(v); return d; },
            v => GraphicsQuality.GridName(Mathf.RoundToInt(v)),
            "Off: no grid on the globe. Close: grid lines only near the surface. Orbit: lines fade in from orbit too.");
        DialSlider(box, "Globe texels per cell", 1, 12, true,
            d => d.globeTexelsPerCell, (d, v) => { d.globeTexelsPerCell = Mathf.RoundToInt(v); return d; },
            v => Mathf.RoundToInt(v).ToString(),
            "Sharpness of a planet's terrain texture. Applies as worlds are redrawn.");
        DialSlider(box, "Max globe texture", 9, 13, true,
            d => Mathf.Round(Mathf.Log(Mathf.Max(512, d.maxGlobeTexture), 2f)), (d, v) => { d.maxGlobeTexture = 1 << Mathf.RoundToInt(v); return d; },
            v => (1 << Mathf.RoundToInt(v)).ToString(),
            "The largest terrain texture one globe may use (texels). Applies as worlds are redrawn.");
        DialSlider(box, "Sphere segments", 16, 256, true,
            d => d.sphereSegments, (d, v) => { d.sphereSegments = Mathf.RoundToInt(v); return d; },
            v => Mathf.RoundToInt(v).ToString(),
            "Roundness of a planet up close (mesh segments around the equator).");

        UIFactory.Label(box, "RENDERER", UITheme.SmallSize, UITheme.Accent, 18);
        DialSlider(box, "Anti-aliasing (MSAA)", 0, 3, true,
            d => d.msaa >= 8 ? 3 : d.msaa >= 4 ? 2 : d.msaa >= 2 ? 1 : 0, (d, v) => { d.msaa = 1 << Mathf.RoundToInt(v); return d; },
            v => Mathf.RoundToInt(v) == 0 ? "Off" : (1 << Mathf.RoundToInt(v)) + "x",
            "Smooths the edges of planets, rings and hulls. Costs GPU time and memory.");
        DialSlider(box, "Render scale", 0.5f, 1.5f, false,
            d => d.renderScale, (d, v) => { d.renderScale = v; return d; }, v => "x" + v.ToString("F2"),
            "Below 1 draws the world at a lower resolution (faster); above 1 supersamples. The interface stays sharp.");
        DialSlider(box, "Shadow distance", 5, 300, true,
            d => d.shadowDistance, (d, v) => { d.shadowDistance = v; return d; }, v => Mathf.RoundToInt(v).ToString(),
            "How far from the camera shadows are drawn.");
        bloomT = UIFactory.Toggle(box, "Bloom (glow around bright things)", !GraphicsQuality.D.bloomOff, on =>
        {
            if (suppress) return;
            var d = GraphicsQuality.D; d.bloomOff = !on;
            GraphicsQuality.SetDials(d);
            SyncQuality(false);
        });

        advancedBox.SetActive(false);
        SyncQuality(true);
    }

    /// One dial: a labelled slider whose readout shows the dial's own words, writing through SetDials.
    void DialSlider(Transform parent, string label, float min, float max, bool whole,
                    System.Func<GraphicsQuality.Dials, float> get,
                    System.Func<GraphicsQuality.Dials, float, GraphicsQuality.Dials> set,
                    System.Func<float, string> format, string tip)
    {
        TMPro.TMP_Text readout = null;
        var slider = UIFactory.LabeledSlider(parent, label, min, max, get(GraphicsQuality.D), v =>
        {
            if (readout != null) readout.text = format(v);
            if (suppress) return;
            GraphicsQuality.SetDials(set(GraphicsQuality.D, v));
            SyncQuality(false);
        }, "F2");
        slider.wholeNumbers = whole;
        // LabeledSlider writes a numeric readout first; take it over (its right-aligned text).
        var group = slider.transform.parent;
        foreach (var t in group.GetComponentsInChildren<TMPro.TMP_Text>(true))
            if (t.alignment == TMPro.TextAlignmentOptions.TopRight) { readout = t; break; }
        if (readout != null) readout.text = format(slider.value);
        if (!string.IsNullOrEmpty(tip)) UIFactory.Tooltip(group.gameObject, tip);
        dialSyncs.Add(() =>
        {
            slider.value = get(GraphicsQuality.D);
            if (readout != null) readout.text = format(slider.value);
        });
    }

    /// Mark the current preset; with `sliders`, also move every dial control to the saved values.
    void SyncQuality(bool sliders)
    {
        var cur = GraphicsQuality.Current;
        if (presetBtns != null)
            for (int i = 0; i < presetBtns.Length && i < PresetOrder.Length; i++)
            {
                if (presetBtns[i] == null) continue;
                bool on = PresetOrder[i] == cur;   // ColorBlock, not the Image: see SyncDroneStyle
                var c = presetBtns[i].colors;
                c.normalColor = on ? UITheme.ButtonActive : UITheme.ButtonBg;
                c.highlightedColor = c.normalColor;
                c.selectedColor = c.normalColor;
                presetBtns[i].colors = c;
            }
        if (presetNote != null)
            presetNote.text = "<size=10><color=#7C8CA0>" + PresetBlurb(cur) + "</color></size>";
        SyncCombatFx();   // 2026-12-18: "Combat effects: Auto (Low)" follows the preset
        if (!sliders) return;
        bool was = suppress;
        suppress = true;
        for (int i = 0; i < dialSyncs.Count; i++) dialSyncs[i]();
        if (bloomT != null) bloomT.isOn = !GraphicsQuality.D.bloomOff;
        suppress = was;
    }

    static string PresetBlurb(GraphicsQuality.Preset p) => p switch
    {
        GraphicsQuality.Preset.Low => "Low: for laptops and integrated graphics. Fewer stars and particles, light clouds, simple shaders, glow-ring atmospheres, 85% render scale.",
        GraphicsQuality.Preset.Medium => "Medium: the game's standard look.",
        GraphicsQuality.Preset.High => "High: detail kept further out, full atmospheres, clouds and star surfaces, richer sky and particles, 2x anti-aliasing.",
        GraphicsQuality.Preset.Ultra => "Ultra: everything at its best, 4x anti-aliasing. For a strong graphics card.",
        _ => "Custom: set by the advanced settings below.",
    };

    // ---- The three hums ----
    // Three little buttons under the hum slider. Each is a different METHOD of synthesising the bed, not
    // a preset of the same one: Strata glides additive voices between chords, Monolith swells the chord
    // through a fixed harmonic pillar, Tidal beats detuned pairs against each other. All three are
    // harmonic, all three sit in the same 35-132Hz register (DroneTuning), so switching is a change of
    // character rather than of pitch or volume.
    Button[] droneBtns;
    TMPro.TMP_Text droneBlurb;

    void BuildDroneStyleButtons(Transform col)
    {
        var row = UIFactory.NewUI(col, "DroneStyles");
        UIFactory.AddLayout(row, 26);
        var h = row.AddComponent<HorizontalLayoutGroup>();
        h.spacing = 4;
        h.childControlWidth = true; h.childControlHeight = true;
        h.childForceExpandWidth = true; h.childForceExpandHeight = true;

        var styles = new[] { DroneStyle.Strata, DroneStyle.Monolith, DroneStyle.Tidal };
        droneBtns = new Button[styles.Length];
        for (int i = 0; i < styles.Length; i++)
        {
            var s = styles[i];   // captured per iteration, not the loop variable
            droneBtns[i] = UIFactory.Button(row.transform, DroneTuning.Name(s), () =>
            {
                if (suppress) return;
                AmbientDrone.SetStyle(s);
                SyncDroneStyle();
            }, 24);
        }

        droneBlurb = UIFactory.Label(col, "", UITheme.SmallSize, UITheme.SubText, 34);
    }

    void SyncDroneStyle()
    {
        if (droneBtns == null) return;
        var cur = AmbientDrone.Style;
        var styles = new[] { DroneStyle.Strata, DroneStyle.Monolith, DroneStyle.Tidal };
        for (int i = 0; i < droneBtns.Length && i < styles.Length; i++)
        {
            if (droneBtns[i] == null) continue;

            // Drive the ColorBlock, NOT the Image directly. A Selectable with ColorTint transition
            // writes its Image's colour from its own state every frame, so an img.color = ... here
            // would be reverted to normalColor before it was ever seen.
            //
            // Selected state can't carry "which one is on" either: these buttons deliberately deselect
            // on click and don't tint when selected — that's the fix for the strobing, and it means the
            // active one has to be shown by changing what NORMAL looks like.
            bool on = styles[i] == cur;
            var c = droneBtns[i].colors;
            c.normalColor = on ? UITheme.ButtonActive : UITheme.ButtonBg;
            c.highlightedColor = c.normalColor;
            c.selectedColor = c.normalColor;
            droneBtns[i].colors = c;
        }
        if (droneBlurb != null)
            droneBlurb.text = $"<size=10><color=#7C8CA0>{DroneTuning.Blurb(cur)}</color></size>";
    }

    // ---- Music transport: "Now playing" with previous / pause-play / next beside it ----
    void BuildMusicTransport(Transform col)
    {
        var row = UIFactory.NewUI(col, "MusicTransport");
        UIFactory.AddLayout(row, 26, 26);
        var h = row.AddComponent<HorizontalLayoutGroup>();
        h.spacing = 3;
        h.childControlWidth = true; h.childControlHeight = true;
        h.childForceExpandWidth = false; h.childForceExpandHeight = true;
        h.childAlignment = TextAnchor.MiddleLeft;

        nowPlayingT = UIFactory.Text(row.transform, "", UITheme.SmallSize, UITheme.SubText, TMPro.TextAlignmentOptions.Left);
        nowPlayingT.textWrappingMode = TMPro.TextWrappingModes.NoWrap;
        nowPlayingT.overflowMode = TMPro.TextOverflowModes.Ellipsis;
        nowPlayingT.margin = new Vector4(4, 0, 4, 0);
        var nle = nowPlayingT.gameObject.AddComponent<LayoutElement>();
        nle.flexibleWidth = 1; nle.minWidth = 60;

        var prevBtn = MusicUI.IconButton(row.transform, MusicUI.PrevIcon, 30, 26, MusicDirector.Previous, out _);
        UIFactory.Tooltip(prevBtn.gameObject, "Previous track  <color=#9FB4C8>(Ctrl+Alt+Comma)</color>");
        var playBtn = MusicUI.IconButton(row.transform, MusicUI.PauseIcon, 30, 26, MusicDirector.TogglePaused, out musicPlayGlyph);
        UIFactory.Tooltip(playBtn.gameObject, "Pause / resume the music  <color=#9FB4C8>(Ctrl+Alt+/)</color>");
        var nextBtn = MusicUI.IconButton(row.transform, MusicUI.NextIcon, 30, 26, MusicDirector.Next, out _);
        UIFactory.Tooltip(nextBtn.gameObject, "Next track  <color=#9FB4C8>(Ctrl+Alt+/eriod)</color>");
    }

    // The track changes on its own while the window is open; refresh the caption only when
    // MusicDirector.ChangeSerial (or the master mute) says something changed, so nothing allocates per frame.
    void Update()
    {
        if (root == null || !root.activeSelf) return;
        if (MusicDirector.ChangeSerial != shownMusicSerial || MusicUI.SoundOff() != shownMusicOff || MusicDirector.Paused != shownMusicPaused)
            RefreshNowPlaying();
        if (scrollToMusicFrames > 0)
        {
            scrollToMusicFrames--;
            ScrollToMusic();   // again after the open animation's first layout passes
        }
    }

    void RefreshNowPlaying()
    {
        shownMusicSerial = MusicDirector.ChangeSerial;
        shownMusicOff = MusicUI.SoundOff();
        shownMusicPaused = MusicDirector.Paused;
        if (musicPlayGlyph != null) musicPlayGlyph.texture = shownMusicPaused ? MusicUI.PlayIcon : MusicUI.PauseIcon;
        if (nowPlayingT == null) return;
        nowPlayingT.text = MusicUI.StatusLine();
    }

    /// Open (or raise) the window with the MUSIC section at the top — the HUD mini player's note.
    public void OpenMusic()
    {
        Open();
        ShowTab(Tab.Audio);   // 2026-12-14: the music section lives on the Audio tab
        ScrollToMusic();
        scrollToMusicFrames = 2;
    }

    void ScrollToMusic()
    {
        if (mainScroll == null || musicHeader == null) return;
        var c = mainScroll.content;
        var vp = mainScroll.viewport;
        if (c == null || vp == null) return;
        LayoutRebuilder.ForceRebuildLayoutImmediate(c);
        // A layout group places a child at anchoredPosition.y = -(top + height * (1 - pivot.y)).
        float top = -musicHeader.anchoredPosition.y - musicHeader.rect.height * (1f - musicHeader.pivot.y);
        float max = Mathf.Max(0f, c.rect.height - vp.rect.height);
        mainScroll.StopMovement();
        c.anchoredPosition = new Vector2(c.anchoredPosition.x, Mathf.Clamp(top - 4f, 0f, max));
    }

    void ApplyColor()
    {
        if (suppress) return;
        var c = new Color(rS.value, gS.value, bS.value);
        swatch.color = c;
        SpaceBackground.Instance?.SetSolidColor(c);
    }

    public void Toggle()
    {
        bool show = !root.activeSelf;
        root.SetActive(show);
        if (show) { Sync(); root.GetComponent<RectTransform>().SetAsLastSibling(); }
    }

    public void Open()
    {
        Sync();
        root.SetActive(true);
        root.GetComponent<RectTransform>().SetAsLastSibling();
        // Already open (from before the pause menu): re-raise it for Escape too, or Esc shuts the menu first.
        var chrome = root.GetComponent<WindowChrome>();
        if (chrome != null) chrome.Focus();
    }

    static string BattlePromptLabel()
        => "Battle prompt: " + BattlePrompt.Describe(BattlePrompt.GlobalMode, BattlePrompt.GlobalSize);

    void SyncBattlePrompt()
    {
        if (battlePromptB == null) return;
        var label = battlePromptB.GetComponentInChildren<TMPro.TMP_Text>();
        if (label != null) label.text = BattlePromptLabel();
    }

    void SyncCombatFx()
    {
        if (combatFxB == null) return;
        var label = combatFxB.GetComponentInChildren<TMPro.TMP_Text>();
        if (label != null) label.text = CombatFx.Label;
    }

    void Sync()
    {
        suppress = true;
        var a = SimpleAudio.Instance;
        if (a != null) { muteT.isOn = a.Muted; volS.value = a.MasterVolume; effS.value = a.EffectsVolume; humS.value = a.HumVolume; ambS.value = a.AmbientVolume; }
        if (musicS != null) musicS.value = MusicDirector.Volume;
        if (musicMuteT != null) musicMuteT.isOn = MusicDirector.Muted;
        RefreshNowPlaying();
        SyncDroneStyle();
        // Loading a save can change this underneath us, so re-read rather than trusting the widget.
        if (cityGrowthT != null) cityGrowthT.isOn = GameConfig.OrganicCityGrowth;
        if (autoRoadsT != null) autoRoadsT.isOn = AutoRoads.DefaultOn;   // 2026-12-14 auto-roads
        if (camPanS != null) camPanS.value = CameraPrefs.PanSpeed;
        if (camZoomS != null) camZoomS.value = CameraPrefs.ZoomSpeed;
        if (camInvertT != null) camInvertT.isOn = CameraPrefs.InvertDrag;
        if (camEdgeT != null) camEdgeT.isOn = CameraPrefs.EdgePan;
        if (camDoubleT != null) camDoubleT.isOn = CameraPrefs.DoubleClickFly;
        if (pixelT != null) pixelT.isOn = ShipPixelation.On;
        if (shieldT != null) shieldT.isOn = ShieldBubble.Enabled;
        if (damageT != null) damageT.isOn = ShipLights.DamageEffects;
        if (combatS != null && a != null) combatS.value = a.CombatVolume;
        SyncCombatFx();
        SyncBattlePrompt();
        if (genLooksT != null) genLooksT.isOn = ShipModelGen.Generated;
        if (perfT != null) perfT.isOn = PerfOverlay.On;
        SyncQuality(true);
        var bg = SpaceBackground.Instance;
        if (bg != null)
        {
            spaceT.isOn = bg.SpaceEnabled;
            rS.value = bg.SolidColor.r; gS.value = bg.SolidColor.g; bS.value = bg.SolidColor.b;
            swatch.color = bg.SolidColor;
        }
        suppress = false;
    }
}

/// The persisted ship-effect switches (PlayerPrefs). Pixelation persists itself (ShipPixelation).
public static class ShipFxPrefs
{
    const string ShieldKey = "Graphics.ShieldBubbles", DamageKey = "Graphics.DamageEffects";

    public static void Load()
    {
        try
        {
            ShieldBubble.Enabled = PlayerPrefs.GetInt(ShieldKey, 1) != 0;
            ShipLights.DamageEffects = PlayerPrefs.GetInt(DamageKey, 1) != 0;
        }
        catch { }
    }

    public static void SetShields(bool on) { ShieldBubble.Enabled = on; Save(ShieldKey, on); }
    public static void SetDamage(bool on) { ShipLights.DamageEffects = on; Save(DamageKey, on); }

    static void Save(string key, bool on)
    {
        try { PlayerPrefs.SetInt(key, on ? 1 : 0); PlayerPrefs.Save(); } catch { }
    }
}
