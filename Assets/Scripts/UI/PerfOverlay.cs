using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

// ============================================================================================
// PERFORMANCE OVERLAY (2026-12-13)
//
// "Can you add a toggle in settings for game speed and processing data to be shown in one of the
// corners of the game window. Maybe add some debug logs to figure out what is using up the most
// compute so we can find ways to streamline it."
//
// A small read-only box low in the bottom-right corner: FPS, frame time (average and worst over the last
// second), game speed and date, a few counts, and the most expensive PerfProbe sections. While it is on,
// a one-line "[Perf]" summary of the biggest costs goes to the log every ten seconds, so a long session
// leaves a trail to read afterwards.
//
// Bottom-right because the other corners are taken: the HUD bar and route panel along the top, Order of
// Battle top-right, Ships Here bottom-left. It sits just LEFT of the Gravity Wells button (MapGridToggle:
// a 38px cell in the corner's 16px gutter) rather than over it — on this canvas it would hide the button.
// That keeps it right of the fleet command bar (whose right edge is x=1550 of 1920) and below the
// right-edge windows. It never takes a click (CanvasGroup.blocksRaycasts off), so anything it does
// overlap stays usable underneath it.
//
// Its own canvas at 4990: above every window (100) so a window cannot bury it, below the tooltips (5000)
// so it cannot hide one.
//
// ---- UNEXPLAINED SLOW FRAMES (2026-12-14) ----------------------------------------------------
// PerfProbe's spike line only fires when ONE measured call takes 30 ms. A 300 ms hitch made of ten
// 30 ms-ish pieces, or of something nobody has wrapped in a section yet, said nothing at all. So every
// frame over SlowFrameMs now logs one line: the frame's length, every section that ran in it with its
// own total, and how many gen-0 collections happened — "[Perf] slow frame 412 ms: Load.Apply 380.2 ms,
// Load.Apply.Surfaces 301.7 ms (x40), ..., GC gen0 +2". If the sections add up to far less than the
// frame, the cost is somewhere unmeasured (or in rendering), which is itself the answer.
//
// It runs with the overlay OFF too: the per-frame accumulator in PerfSection is always kept (two adds a
// call), and this check is a subtraction and a compare per frame. At most one line a second.
//
// Runs FIRST in the frame (DefaultExecutionOrder) so that "since the last check" is one whole frame:
// last frame's Updates, LateUpdates and rendering, then this frame's input and FixedUpdates. The gap is
// measured on realtimeSinceStartup between two of these checks rather than read from unscaledDeltaTime,
// so it is exactly the span the sections were collected over.
// ============================================================================================
[DefaultExecutionOrder(-10000)]
public class PerfOverlay : MonoBehaviour
{
    public static PerfOverlay Instance;

    const string PrefKey = "Debug.PerfOverlay";
    const float WindowSeconds = 1f;
    const float LogSeconds = 10f;
    const int TopShown = 6;
    const int TopLogged = 8;

    /// Is the overlay switched on (persisted)?
    public static bool On { get; private set; }

    Canvas canvas;
    TMP_Text text;

    // The one-second window.
    int frames;
    float elapsed, worstDt;
    // The ten-second log period.
    int logFrames;
    float logElapsed, logWorstDt;

    readonly StringBuilder sb = new StringBuilder(512);
    readonly List<PerfSection> ranked = new List<PerfSection>();
    readonly List<KeyValuePair<string, double>> logRows = new List<KeyValuePair<string, double>>();

    // Slow-frame logger (2026-12-14).
    const float SlowFrameMs = 100f;
    const int SlowFrameSections = 10;
    float lastCheckRealtime = -1f;   // < 0: no previous check yet
    float lastSlowLog = -10f;
    int lastGen0 = -1;
    bool lostFocus;
    readonly StringBuilder slowSb = new StringBuilder(256);

    public static void Create()
    {
        if (Instance != null) return;
        try { On = PlayerPrefs.GetInt(PrefKey, 0) != 0; } catch { On = false; }
        var go = new GameObject("PerfOverlay");
        Instance = go.AddComponent<PerfOverlay>();
        Instance.Build();
        Instance.Apply();
    }

    public static void Set(bool on)
    {
        On = on;
        try { PlayerPrefs.SetInt(PrefKey, on ? 1 : 0); PlayerPrefs.Save(); } catch { }
        if (Instance != null) Instance.Apply();
    }

    void Build()
    {
        canvas = UIFactory.CreateCanvas("PerfOverlayCanvas", 4990);
        canvas.transform.SetParent(transform, false);
        var group = canvas.gameObject.AddComponent<CanvasGroup>();
        group.blocksRaycasts = false;
        group.interactable = false;

        var panel = UIFactory.Panel(canvas.transform, "PerfPanel", new Color(0.02f, 0.03f, 0.06f, 0.78f));
        panel.raycastTarget = false;
        var rt = panel.rectTransform;
        rt.anchorMin = rt.anchorMax = new Vector2(1f, 0f);
        rt.pivot = new Vector2(1f, 0f);
        rt.anchoredPosition = new Vector2(-(16f + 38f + 8f), 16f);   // gutter + Gravity Wells cell + gap
        rt.sizeDelta = new Vector2(290f, 0f);
        var vlg = panel.gameObject.AddComponent<VerticalLayoutGroup>();
        vlg.padding = new RectOffset(8, 8, 6, 6);
        vlg.childControlWidth = true; vlg.childControlHeight = true;
        vlg.childForceExpandWidth = true; vlg.childForceExpandHeight = false;
        // Height follows the text, so the box never clips a line or leaves a gap as sections come and go.
        var fit = panel.gameObject.AddComponent<ContentSizeFitter>();
        fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        text = UIFactory.Text(panel.transform, "", UITheme.SmallSize, UITheme.Text, TextAlignmentOptions.TopLeft);
        text.textWrappingMode = TextWrappingModes.NoWrap;
    }

    void Apply()
    {
        PerfProbe.Enabled = On;
        if (canvas != null) canvas.gameObject.SetActive(On);
        frames = 0; elapsed = 0f; worstDt = 0f;
        logFrames = 0; logElapsed = 0f; logWorstDt = 0f;
        PerfProbe.ResetAll();
        if (On && text != null) text.text = "Measuring…";
    }

    void Update()
    {
        CheckSlowFrame();
        if (!On) return;

        // Unscaled: the frame rate is a fact about the machine, not about the game's speed — a paused
        // game still has to draw.
        float dt = Time.unscaledDeltaTime;
        frames++; elapsed += dt; if (dt > worstDt) worstDt = dt;
        logFrames++; logElapsed += dt; if (dt > logWorstDt) logWorstDt = dt;

        if (elapsed >= WindowSeconds)
        {
            PerfProbe.RollWindow(frames);
            Refresh();
            frames = 0; elapsed = 0f; worstDt = 0f;
        }

        if (logElapsed >= LogSeconds)
        {
            Log();
            logFrames = 0; logElapsed = 0f; logWorstDt = 0f;
        }
    }

    /// Log the previous frame if it ran over SlowFrameMs, naming what ran in it; then start a new frame.
    void CheckSlowFrame()
    {
        float now = Time.realtimeSinceStartup;
        int gen0 = System.GC.CollectionCount(0);
        if (lastCheckRealtime >= 0f && !lostFocus)
        {
            float ms = (now - lastCheckRealtime) * 1000f;
            if (ms > SlowFrameMs && now - lastSlowLog >= 1f)
            {
                lastSlowLog = now;
                slowSb.Clear();
                slowSb.Append("[Perf] slow frame ").Append(ms.ToString("0")).Append(" ms: ");
                PerfProbe.AppendFrame(slowSb, SlowFrameSections);
                slowSb.Append(", GC gen0 +").Append(lastGen0 >= 0 ? gen0 - lastGen0 : 0);
                Debug.LogWarning(slowSb.ToString());
            }
        }
        // A frame that spanned an alt-tab (or the editor's pause) is long because nobody was drawing,
        // not because anything was slow: skip the one after focus came back.
        lostFocus = false;
        lastCheckRealtime = now;
        lastGen0 = gen0;
        PerfProbe.EndFrame();
    }

    void OnApplicationFocus(bool focused) { lostFocus = true; }   // either way: the gap straddles it
    void OnApplicationPause(bool paused) { if (paused) lostFocus = true; }

    void Refresh()
    {
        if (text == null) return;
        float avgMs = elapsed / Mathf.Max(1, frames) * 1000f;

        sb.Clear();
        sb.Append("<b>FPS ").Append((frames / Mathf.Max(0.0001f, elapsed)).ToString("0")).Append("</b>  ")
          .Append(avgMs.ToString("0.0")).Append(" ms avg · ")
          .Append((worstDt * 1000f).ToString("0.0")).Append(" ms worst\n");

        sb.Append("Speed ");
        if (TimeControl.IsPaused) sb.Append("paused (resumes x").Append(TimeControl.LastNonZero.ToString("0.##")).Append(')');
        else sb.Append('x').Append(TimeControl.Current.ToString("0.##"));
        if (GameManager.Instance != null && GameManager.Instance.IsGenerating) sb.Append(" · generating");
        sb.Append('\n');

        var g = SystemContext.Galaxy;
        if (g != null)
        {
            sb.Append(GameCalendar.Stamp()).Append('\n');
            int bodies = 0;
            foreach (var sys in g.systems)
            {
                if (sys?.bodies == null) continue;
                foreach (var b in sys.bodies) { if (b == null) continue; bodies++; if (b.moons != null) bodies += b.moons.Count; }
            }
            int units = UnitManager.Instance != null ? UnitManager.Instance.Units.Count : 0;
            sb.Append("Systems ").Append(g.systems.Count).Append(" · bodies ").Append(bodies)
              .Append(" · units ").Append(units).Append('\n');
        }

        // The costliest sections over the last second.
        ranked.Clear();
        var all = PerfProbe.Sections;
        for (int i = 0; i < all.Count; i++) if (all[i].MsPerFrame > 0.0) ranked.Add(all[i]);
        // Name as the tie-break: List.Sort is unstable, and equal rows swapping each second reads as flicker.
        ranked.Sort((a, b) => { int c = b.MsPerFrame.CompareTo(a.MsPerFrame); return c != 0 ? c : string.CompareOrdinal(a.Name, b.Name); });
        sb.Append("<color=#7FC8FF>Top costs (ms / frame)</color>");
        if (ranked.Count == 0) sb.Append("\n<color=#7C8CA0>nothing measured yet</color>");
        for (int i = 0; i < ranked.Count && i < TopShown; i++)
            sb.Append('\n').Append(ranked[i].MsPerFrame.ToString("0.00").PadLeft(6)).Append("  ").Append(ranked[i].Name);

        text.text = sb.ToString();
    }

    void Log()
    {
        PerfProbe.RollLog(logFrames, logRows);
        logRows.Sort((a, b) => b.Value.CompareTo(a.Value));

        float avgMs = logElapsed / Mathf.Max(1, logFrames) * 1000f;
        sb.Clear();
        sb.Append("[Perf] ").Append(logElapsed.ToString("0")).Append("s: ")
          .Append((logFrames / Mathf.Max(0.0001f, logElapsed)).ToString("0.0")).Append(" fps, avg ")
          .Append(avgMs.ToString("0.0")).Append(" ms, worst ").Append((logWorstDt * 1000f).ToString("0.0"))
          .Append(" ms, speed x").Append(TimeControl.Current.ToString("0.##")).Append(" | top ms/frame: ");
        if (logRows.Count == 0) sb.Append("(none measured)");
        for (int i = 0; i < logRows.Count && i < TopLogged; i++)
        {
            if (i > 0) sb.Append(", ");
            sb.Append(logRows[i].Key).Append(' ').Append(logRows[i].Value.ToString("0.00"));
        }
        Debug.Log(sb.ToString());
    }

    void OnDestroy()
    {
        if (Instance == this) { Instance = null; PerfProbe.Enabled = false; }
    }
}
