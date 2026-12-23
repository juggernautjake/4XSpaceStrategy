using UnityEngine;

// Central control of simulation speed. Keeps the scene TimeController (which writes Time.timeScale
// every frame) in sync, and remembers the last non-zero speed so Pause/Play can restore it.
//
// DISPLAY SPEED vs Time.timeScale (2026-12-23, docs/cities-resource-tree.md Phase 3).
// The player picks a DISPLAY speed from discrete buttons — 0.25x / 0.5x / 1x / 2x / 4x / 8x. This API
// speaks in those display units; internally it scales Time.timeScale down so that at 1x one in-game day
// lasts RealSecondsPerDayAt1x real seconds. The whole simulation (economy, calendar, travel, animation)
// already runs off Time.deltaTime, so it all slows together uniformly and stays perfectly in sync — the
// day-tick logic itself (GameCalendar.SecondsPerDay, the per-second accrual formulas, every "/day"
// readout) is untouched and still correct. This is what makes a day a real ~2-second beat without
// rebalancing a single number.
//
//   Time.timeScale = displaySpeed * Scale,  Scale = SecondsPerDay / RealSecondsPerDayAt1x  (= 0.5 today)
public static class TimeControl
{
    /// How many real seconds one in-game day lasts at 1x display speed (Jacob, 2026-12-23).
    public const float RealSecondsPerDayAt1x = 2f;

    /// Max DISPLAY speed. The buttons top out at 8x.
    public const float Max = 8f;

    /// Game-seconds advanced per real second at 1x = one day every RealSecondsPerDayAt1x seconds.
    static float Scale => GameCalendar.SecondsPerDay / RealSecondsPerDayAt1x;

    static float last = 1f;   // last non-zero DISPLAY speed, for Resume

    public static event System.Action OnChanged;

    /// The current DISPLAY speed (0 when paused), e.g. 1 for 1x even though Time.timeScale is 0.5.
    public static float Current { get { float s = Scale; return s > 0f ? Time.timeScale / s : Time.timeScale; } }
    public static float LastNonZero => last;
    public static bool IsPaused => Time.timeScale <= 0.001f;

    /// Set the DISPLAY speed (0.25 .. Max). 0 pauses.
    public static void Set(float displaySpeed)
    {
        displaySpeed = Mathf.Clamp(displaySpeed, 0f, Max);
        if (displaySpeed > 0.001f) last = displaySpeed;   // remember the speed for Resume
        float ts = displaySpeed * Scale;
        Time.timeScale = ts;
        TimeController.timeScale = ts;           // the scene component re-applies this each frame
        OnChanged?.Invoke();
    }

    public static void Pause() => Set(0f);
    public static void Resume() => Set(last <= 0.001f ? 1f : last);
    public static void TogglePause() { if (IsPaused) Resume(); else Pause(); }

    /// The discrete display speeds the HUD offers.
    public static readonly float[] Steps = { 0.25f, 0.5f, 1f, 2f, 4f, 8f };
}
