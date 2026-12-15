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
    Slider volS, effS, humS, ambS, musicS, rS, gS, bS, combatS;
    Button combatFxB;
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
        UIFactory.Label(col, "<size=10><color=#7C8CA0>Your worlds lay roads between their cities and out to buildings past the " +
                             "city limits, and upgrade the busiest to Interstates once researched, paying as you would. " +
                             "Switch it per world with AR in the Planet View toolbox. A road you bulldoze is never rebuilt.</color></size>",
                        UITheme.SmallSize, UITheme.SubText, 30);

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
        if (pixelT != null) pixelT.isOn = ShipPixelation.On;
        if (shieldT != null) shieldT.isOn = ShieldBubble.Enabled;
        if (damageT != null) damageT.isOn = ShipLights.DamageEffects;
        if (combatS != null && a != null) combatS.value = a.CombatVolume;
        SyncCombatFx();
        if (genLooksT != null) genLooksT.isOn = ShipModelGen.Generated;
        if (perfT != null) perfT.isOn = PerfOverlay.On;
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
