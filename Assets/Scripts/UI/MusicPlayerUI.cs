using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using TMPro;

// ============================================================================================
// MUSIC PLAYER UI (2026-12-09) — "we need to be able to change the song playing if we want"
//
//   MusicUI         shared bits: mood colours, the pixel transport glyphs, the one-line status caption.
//   MusicMiniPlayer the small strip at the top-right under the HUD bar: a note (hover = what is playing,
//                   click = Settings scrolled to the MUSIC section) and previous / pause-play / next.
//   MusicTrackList  the scrollable list of every song in Settings: name, coloured mood tag, the playing
//                   one highlighted with a small animated equaliser; click a row to play it.
//
// Everything here is main-thread UI over MusicDirector's player API (TrackCount, Play, Next, Previous,
// SetPaused, ChangeSerial). Labels are rebuilt only when MusicDirector.ChangeSerial (or the master
// mute) changes, never per frame.
//
// Glyphs are 16x16 pixel textures, not text: the TMP default font has no ▶ / ❚❚ / ♪ and substitutes □
// with a warning on every rebuild (see GameHUD.SpeedLabel). Built here rather than in PixelIcons so the
// music UI stays in one file.
// ============================================================================================
public static class MusicUI
{
    // ---- mood colours (the tag in the track list) ----
    public static Color MoodColor(MusicMood m)
    {
        switch (m)
        {
            case MusicMood.Light: return new Color(1.00f, 0.88f, 0.48f);
            case MusicMood.Dark: return new Color(0.65f, 0.55f, 1.00f);
            case MusicMood.Slow: return new Color(0.44f, 0.84f, 0.77f);
            case MusicMood.Groovy: return new Color(1.00f, 0.60f, 0.32f);
            case MusicMood.Wonder: return new Color(0.45f, 0.77f, 1.00f);
            case MusicMood.Jazz: return new Color(1.00f, 0.49f, 0.71f);
        }
        return UITheme.SubText;
    }

    /// Is the music inaudible for a reason other than pause: its own mute, its slider at 0, or master mute?
    public static bool SoundOff()
    {
        if (MusicDirector.Muted || MusicDirector.Volume <= 0.001f) return true;
        var sa = SimpleAudio.Instance;
        return sa != null && sa.Muted;
    }

    /// "Now playing: Saturn Lounge (Jazz)" / "Paused: ..." / "Between tracks", plus "(muted)". Allocates:
    /// call it only when MusicDirector.ChangeSerial or SoundOff changes.
    public static string StatusLine()
    {
        int cur = MusicDirector.CurrentIndex;
        bool paused = MusicDirector.Paused;
        string line;
        if (MusicDirector.Instance == null) line = "Music is not running";
        else if (cur < 0) line = paused ? "Paused (between tracks)" : "Between tracks (a short silence)";
        else line = (paused ? "Paused: " : "Now playing: ") + MusicDirector.TrackDisplay(cur);
        return SoundOff() ? line + "  (muted)" : line;
    }

    // ---- glyphs ----
    static readonly string[] NoteRows =
    {
        "................",
        "................",
        ".....##########.",
        ".....##########.",
        ".....##......##.",
        ".....##......##.",
        ".....##......##.",
        ".....##......##.",
        ".....##......##.",
        ".....##......##.",
        "..#####...#####.",
        ".######..######.",
        ".######..######.",
        "..####....####..",
        "................",
        "................",
    };

    // Next is this, mirrored.
    static readonly string[] PrevRows =
    {
        "................",
        "................",
        "................",
        ".##.....#.....#.",
        ".##....##....##.",
        ".##...###...###.",
        ".##..####..####.",
        ".##.#####.#####.",
        ".##.#####.#####.",
        ".##..####..####.",
        ".##...###...###.",
        ".##....##....##.",
        ".##.....#.....#.",
        "................",
        "................",
        "................",
    };

    static readonly string[] PlayRows =
    {
        "................",
        "................",
        "....##..........",
        "....####........",
        "....######......",
        "....########....",
        "....##########..",
        "....###########.",
        "....###########.",
        "....##########..",
        "....########....",
        "....######......",
        "....####........",
        "....##..........",
        "................",
        "................",
    };

    static readonly string[] PauseRows =
    {
        "................",
        "................",
        "................",
        "...####..####...",
        "...####..####...",
        "...####..####...",
        "...####..####...",
        "...####..####...",
        "...####..####...",
        "...####..####...",
        "...####..####...",
        "...####..####...",
        "...####..####...",
        "................",
        "................",
        "................",
    };

    static readonly string[] SlashRows =
    {
        "................",
        ".............##.",
        "............##..",
        "...........##...",
        "..........##....",
        ".........##.....",
        "........##......",
        ".......##.......",
        "......##........",
        ".....##.........",
        "....##..........",
        "...##...........",
        "..##............",
        ".##.............",
        "##..............",
        "................",
    };

    static Texture2D noteTex, prevTex, nextTex, playTex, pauseTex, slashTex;

    public static Texture2D NoteIcon { get { if (noteTex == null) noteTex = BuildIcon("note", NoteRows, false); return noteTex; } }
    public static Texture2D PrevIcon { get { if (prevTex == null) prevTex = BuildIcon("prev", PrevRows, false); return prevTex; } }
    public static Texture2D NextIcon { get { if (nextTex == null) nextTex = BuildIcon("next", PrevRows, true); return nextTex; } }
    public static Texture2D PlayIcon { get { if (playTex == null) playTex = BuildIcon("play", PlayRows, false); return playTex; } }
    public static Texture2D PauseIcon { get { if (pauseTex == null) pauseTex = BuildIcon("pause", PauseRows, false); return pauseTex; } }
    public static Texture2D SlashIcon { get { if (slashTex == null) slashTex = BuildIcon("slash", SlashRows, false); return slashTex; } }

    static Texture2D BuildIcon(string key, string[] rows, bool mirror)
    {
        var tex = new Texture2D(16, 16, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp,
            name = "MusicIcon_" + key
        };
        var px = new Color32[256];
        for (int y = 0; y < 16; y++)
        {
            string row = y < rows.Length ? rows[y] : "";
            for (int x = 0; x < 16; x++)
            {
                int sx = mirror ? 15 - x : x;
                char ch = sx < row.Length ? row[sx] : '.';
                // Texture rows run bottom-up; the grids are written top-down.
                px[(15 - y) * 16 + x] = ch == '#' ? new Color32(255, 255, 255, 255) : new Color32(0, 0, 0, 0);
            }
        }
        tex.SetPixels32(px);
        tex.Apply(false, true);
        return tex;
    }

    /// A compact button carrying a tinted 16px glyph instead of a text label.
    public static Button IconButton(Transform parent, Texture2D icon, float width, float height, System.Action onClick, out RawImage glyph)
    {
        var btn = UIFactory.Button(parent, "", onClick, height);
        var le = btn.GetComponent<LayoutElement>();
        if (le != null) { le.preferredWidth = width; le.minWidth = width; le.flexibleWidth = 0f; le.minHeight = height; }
        glyph = AddGlyph(btn.transform, icon, UITheme.Text);
        UIFactory.HoverTint(btn);
        return btn;
    }

    public static RawImage AddGlyph(Transform parent, Texture2D icon, Color tint)
    {
        var go = UIFactory.NewUI(parent, "Glyph");
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(16f, 16f);
        rt.anchoredPosition = Vector2.zero;
        var ri = go.AddComponent<RawImage>();
        ri.texture = icon;
        ri.color = tint;
        ri.raycastTarget = false;
        return ri;
    }
}

// ============================================================================================
// HUD MINI PLAYER — top-right, directly under the HUD bar, the same height and style as the status
// strip. The bar itself has ~100px of slack at 1920 (see GameHUD), so the player does not go IN it; the
// strip under the bar is centred and content-sized, and the toasts are centred too, so the right-hand
// corner under the bar is free. Always shown: when the music is muted (its own mute, its slider at 0,
// or master mute) the note dims and gets a red slash instead of the player disappearing.
// ============================================================================================
public class MusicMiniPlayer : MonoBehaviour
{
    public static MusicMiniPlayer Instance;

    RawImage noteGlyph, slashGlyph, playGlyph;
    string noteTip = "", playTip = "";
    int shownSerial = int.MinValue;
    bool shownOff, shownPaused;

    public static void Create(Transform canvas)
    {
        if (Instance != null || canvas == null) return;
        var strip = UIFactory.Panel(canvas, "MusicMiniPlayer",
            new Color(UITheme.HeaderBg.r * 0.8f, UITheme.HeaderBg.g * 0.8f, UITheme.HeaderBg.b * 0.8f, 0.92f));
        Instance = strip.gameObject.AddComponent<MusicMiniPlayer>();
        Instance.Build(strip);
    }

    void Build(Image strip)
    {
        var rt = strip.rectTransform;
        rt.anchorMin = rt.anchorMax = new Vector2(1f, 1f);
        rt.pivot = new Vector2(1f, 1f);
        rt.anchoredPosition = new Vector2(-8f, -40f);
        rt.sizeDelta = new Vector2(120f, GameHUD.StatusStripHeight);
        var ol = strip.gameObject.AddComponent<Outline>();
        ol.effectColor = new Color(UITheme.AccentDim.r, UITheme.AccentDim.g, UITheme.AccentDim.b, 0.6f);
        ol.effectDistance = new Vector2(1f, -1f);

        var h = strip.gameObject.AddComponent<HorizontalLayoutGroup>();
        h.padding = new RectOffset(4, 4, 2, 2);
        h.spacing = 2;
        h.childControlWidth = true; h.childControlHeight = true;
        h.childForceExpandWidth = false; h.childForceExpandHeight = false;
        h.childAlignment = TextAnchor.MiddleCenter;
        var fit = strip.gameObject.AddComponent<ContentSizeFitter>();
        fit.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;

        float bh = GameHUD.StatusStripHeight - 4f;
        var noteBtn = MusicUI.IconButton(strip.transform, MusicUI.NoteIcon, 28f, bh, OpenMusic, out noteGlyph);
        slashGlyph = MusicUI.AddGlyph(noteBtn.transform, MusicUI.SlashIcon, UITheme.Bad);
        slashGlyph.gameObject.SetActive(false);
        var noteHover = noteBtn.gameObject.AddComponent<LiveHoverTip>();
        noteHover.text = NoteTip;

        var prevBtn = MusicUI.IconButton(strip.transform, MusicUI.PrevIcon, 24f, bh, MusicDirector.Previous, out _);
        UIFactory.Tooltip(prevBtn.gameObject, "Previous track  <color=#9FB4C8>(Ctrl+Alt+Comma)</color>");

        var playBtn = MusicUI.IconButton(strip.transform, MusicUI.PauseIcon, 24f, bh, MusicDirector.TogglePaused, out playGlyph);
        var playHover = playBtn.gameObject.AddComponent<LiveHoverTip>();
        playHover.text = PlayTip;

        var nextBtn = MusicUI.IconButton(strip.transform, MusicUI.NextIcon, 24f, bh, MusicDirector.Next, out _);
        UIFactory.Tooltip(nextBtn.gameObject, "Next track  <color=#9FB4C8>(Ctrl+Alt+/eriod)</color>");

        Refresh();
    }

    void OnDestroy() { if (Instance == this) Instance = null; }

    string NoteTip() { return noteTip; }
    string PlayTip() { return playTip; }

    static void OpenMusic()
    {
        var sw = SettingsWindow.Instance;
        if (sw != null) sw.OpenMusic();
    }

    void Update()
    {
        if (MusicDirector.ChangeSerial != shownSerial || MusicUI.SoundOff() != shownOff || MusicDirector.Paused != shownPaused)
            Refresh();
    }

    void Refresh()
    {
        shownSerial = MusicDirector.ChangeSerial;
        shownOff = MusicUI.SoundOff();
        shownPaused = MusicDirector.Paused;

        if (playGlyph != null) playGlyph.texture = shownPaused ? MusicUI.PlayIcon : MusicUI.PauseIcon;
        if (noteGlyph != null) noteGlyph.color = shownOff || shownPaused ? UITheme.Disabled : UITheme.Accent;
        if (slashGlyph != null && slashGlyph.gameObject.activeSelf != shownOff) slashGlyph.gameObject.SetActive(shownOff);

        noteTip = MusicUI.StatusLine() +
                  "\n<color=#9FB4C8>Click for the track list (Settings).  Ctrl+Alt+Comma / Period: previous / next,  Ctrl+Alt+/: pause</color>";
        playTip = shownPaused ? "Resume music  <color=#9FB4C8>(Ctrl+Alt+/)</color>" : "Pause music  <color=#9FB4C8>(Ctrl+Alt+/)</color>";
    }
}

// ============================================================================================
// TRACK LIST — Settings' MUSIC section. A fixed-height ScrollRect inside the window's own scroll; the
// wheel passes on to the window's scroll once the list is at its end (MusicScrollChain).
// ============================================================================================
public class MusicTrackList : MonoBehaviour
{
    static readonly Color RowColor = new Color(0.09f, 0.13f, 0.19f, 0.75f);
    static readonly Color CurrentColor = new Color(0.16f, 0.34f, 0.50f, 1f);

    Button[] rows;
    TMP_Text[] names;
    GameObject[] eqs;
    RectTransform[] eqBars;      // 3 per row
    int shownSerial = int.MinValue;
    int shownCur = -2;

    public static MusicTrackList Build(Transform parent, ScrollRect outer, float height)
    {
        var holder = UIFactory.NewUI(parent, "MusicTrackList");
        var le = holder.AddComponent<LayoutElement>();
        le.preferredHeight = height; le.minHeight = height; le.flexibleWidth = 1f;
        var tl = holder.AddComponent<MusicTrackList>();
        tl.Fill(holder.transform, outer);
        return tl;
    }

    void Fill(Transform holder, ScrollRect outer)
    {
        var list = UIFactory.ScrollView(holder, out RectTransform content);
        UIFactory.VerticalLayout(content, 1f, new RectOffset(4, 4, 4, 4));
        if (outer != null)
        {
            var chain = list.gameObject.AddComponent<MusicScrollChain>();
            chain.inner = list;
            chain.outer = outer;
        }

        int n = MusicDirector.TrackCount;
        rows = new Button[n];
        names = new TMP_Text[n];
        eqs = new GameObject[n];
        eqBars = new RectTransform[n * 3];
        for (int i = 0; i < n; i++)
        {
            int idx = i;   // captured per row, not the loop variable
            var row = UIFactory.Button(content, "", () => MusicDirector.Play(idx), 22f);
            UIFactory.HoverTint(row);
            var lbl = row.GetComponentInChildren<TMP_Text>();
            if (lbl != null)
            {
                lbl.text = MusicDirector.TrackName(i);
                lbl.alignment = TextAlignmentOptions.Left;
                lbl.fontSize = UITheme.SmallSize + 1;
                lbl.margin = new Vector4(24f, 0f, 62f, 0f);
                lbl.textWrappingMode = TextWrappingModes.NoWrap;
                lbl.overflowMode = TextOverflowModes.Ellipsis;
            }
            names[i] = lbl;

            MusicMood mood = MusicDirector.TrackMoodKind(i);
            var moodTag = UIFactory.Text(row.transform, MusicDirector.TrackMood(i), UITheme.SmallSize - 1, MusicUI.MoodColor(mood), TextAlignmentOptions.Right);
            UIFactory.Stretch(moodTag.rectTransform, 0f, 8f, 0f, 0f);

            // The equaliser: three little bars at the row's left, shown on the playing row only.
            var eq = UIFactory.NewUI(row.transform, "Equaliser");
            var ert = eq.GetComponent<RectTransform>();
            ert.anchorMin = ert.anchorMax = new Vector2(0f, 0.5f);
            ert.pivot = new Vector2(0f, 0.5f);
            ert.anchoredPosition = new Vector2(7f, 0f);
            ert.sizeDelta = new Vector2(12f, 12f);
            for (int k = 0; k < 3; k++)
            {
                var barImg = UIFactory.Panel(eq.transform, "Bar", UITheme.Good);
                barImg.raycastTarget = false;
                var brt = barImg.rectTransform;
                brt.anchorMin = brt.anchorMax = Vector2.zero;
                brt.pivot = Vector2.zero;
                brt.anchoredPosition = new Vector2(k * 4f, 0f);
                brt.sizeDelta = new Vector2(3f, 5f);
                eqBars[i * 3 + k] = brt;
            }
            eq.SetActive(false);
            eqs[i] = eq;

            string desc = MusicDirector.Songs[i].desc;
            UIFactory.Tooltip(row.gameObject, "<b>" + MusicDirector.TrackName(i) + "</b>  <color=#" + ColorUtility.ToHtmlStringRGB(MusicUI.MoodColor(mood)) + ">" +
                              MusicDirector.TrackMood(i) + "</color>" + (string.IsNullOrEmpty(desc) ? "" : "\n" + desc) +
                              "\n<color=#9FB4C8>Click to play it now.</color>");
            rows[i] = row;
        }
        Refresh();
    }

    void Refresh()
    {
        shownSerial = MusicDirector.ChangeSerial;
        shownCur = MusicDirector.CurrentIndex;
        if (rows == null) return;
        for (int i = 0; i < rows.Length; i++)
        {
            if (rows[i] == null) continue;
            bool on = i == shownCur;
            // The ColorBlock, not the Image: a ColorTint button rewrites its Image from its state.
            var c = rows[i].colors;
            c.normalColor = on ? CurrentColor : RowColor;
            c.selectedColor = c.normalColor;
            rows[i].colors = c;
            if (names[i] != null) names[i].color = on ? UITheme.Accent : UITheme.Text;
            if (eqs[i] != null && eqs[i].activeSelf != on) eqs[i].SetActive(on);
        }
    }

    void Update()
    {
        if (rows == null) return;
        if (MusicDirector.ChangeSerial != shownSerial || MusicDirector.CurrentIndex != shownCur) Refresh();
        int cur = shownCur;
        if (cur < 0 || cur >= rows.Length) return;
        bool still = MusicDirector.Paused || MusicUI.SoundOff();
        float t = Time.unscaledTime;
        for (int k = 0; k < 3; k++)
        {
            var brt = eqBars[cur * 3 + k];
            if (brt == null) continue;
            float bh = still ? 3f : 3f + 9f * Mathf.Abs(Mathf.Sin(t * (4.3f + k * 1.9f) + k * 1.7f));
            brt.sizeDelta = new Vector2(3f, bh);
        }
    }
}

/// Hands the scroll wheel on to an outer ScrollRect once the inner one has nothing left to scroll in
/// that direction, so a list inside a scrolling window does not trap the wheel.
public class MusicScrollChain : MonoBehaviour, IScrollHandler
{
    public ScrollRect inner, outer;

    public void OnScroll(PointerEventData e)
    {
        if (inner == null || outer == null || e == null) return;
        var c = inner.content;
        var v = inner.viewport;
        bool fits = c == null || v == null || c.rect.height <= v.rect.height + 0.5f;
        float p = inner.verticalNormalizedPosition;
        float d = e.scrollDelta.y;
        if (fits || (d > 0f && p >= 0.999f) || (d < 0f && p <= 0.001f)) outer.OnScroll(e);
    }
}
