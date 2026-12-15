using System.Collections.Generic;
using System.Diagnostics;
using Unity.Profiling;

// ============================================================================================
// PERF PROBE (2026-12-13) — named timings around the big per-frame systems
//
// "Maybe add some debug logs to figure out what is using up the most compute so we can find ways to
// streamline it."
//
// Each instrumented method holds one PerfSection (a static field, made once) and opens it on entry:
//
//     static readonly PerfSection PerfUpdate = PerfProbe.Section("ColonyManager.Update");
//     void Update() { using var perf = PerfUpdate.Measure(); ... }
//
// A `using` declaration rather than Begin/End pairs because these methods return early all over the
// place, and an End missed on one path would leave a section running forever.
//
// TWO CLOCKS, ONE NAME. Every scope opens a Unity ProfilerMarker of the same name, so the Unity Profiler
// shows exactly what the overlay shows. The Stopwatch half only runs while PerfProbe.Enabled (the
// overlay is on); with it off a scope is a null check and the marker, which Unity makes close to free
// when nothing is recording.
//
// Times are INCLUSIVE: a measured method that calls another measured method counts that time too. Sections
// are a ranking of where the frame goes, not an exclusive breakdown that adds up to the frame.
// Main thread only — that is where every caller lives.
// ============================================================================================
public sealed class PerfSection
{
    public readonly string Name;
    internal ProfilerMarker marker;
    internal long ticks;      // this overlay window (about a second)
    internal long logTicks;   // this log period (about ten seconds)
    internal float lastSpikeLog = -10f;   // realtime of the last spike warning (rate limit)
    // THIS FRAME (2026-12-14): ticks since PerfProbe.EndFrame last ran, kept whatever Enabled says, so a
    // slow frame can be explained after the fact (PerfOverlay's slow-frame line). `inFrame` = already on
    // PerfProbe's touched list, so a reset walks only the sections that actually ran.
    internal long frameTicks;
    internal int frameCalls;
    internal bool inFrame;

    /// Average cost per frame over the last completed window, in milliseconds.
    public double MsPerFrame { get; internal set; }

    internal PerfSection(string name)
    {
        Name = name;
        marker = new ProfilerMarker(name);
    }

    public PerfProbe.Scope Measure() => new PerfProbe.Scope(this);
}

public static class PerfProbe
{
    /// Stopwatch timing on/off. Set by the performance overlay; nothing else needs to touch it.
    public static bool Enabled;

    static readonly List<PerfSection> sections = new List<PerfSection>();
    public static IReadOnlyList<PerfSection> Sections => sections;

    static readonly double MsPerTick = 1000.0 / Stopwatch.Frequency;

    /// A single measured call at least this long is logged by name as a spike.
    public const double SpikeMs = 30.0;

    /// The section with this name, made on first ask. Call once, into a static field — not per frame.
    public static PerfSection Section(string name)
    {
        // Locked only because static field initialisers run whenever a class is first touched, and that
        // is not guaranteed to be on the main thread for every class.
        lock (sections)
        {
            foreach (var s in sections) if (s.Name == name) return s;
            var made = new PerfSection(name);
            sections.Add(made);
            return made;
        }
    }

    public readonly struct Scope : System.IDisposable
    {
        readonly PerfSection section;
        readonly long start;

        internal Scope(PerfSection s)
        {
            section = s;
            s.marker.Begin();
            // Always timed (two timestamps, cheap) so spikes are named with the overlay off; the averages only
            // accumulate while Enabled. 0 = a default(Scope), never opened.
            start = Stopwatch.GetTimestamp();   // always: the spike warning works with the overlay off too
        }

        public void Dispose()
        {
            if (section == null) return;   // a default(Scope) — never opened
            section.marker.End();
            if (start == 0L) return;
            long d = Stopwatch.GetTimestamp() - start;
            if (Enabled) { section.ticks += d; section.logTicks += d; }
            // Per-frame accumulator (2026-12-14): two adds and, the first time a section runs in a frame,
            // one list append — cheap enough to keep on with the overlay off, which is the point: the
            // stall nobody was measuring is the one that needs explaining.
            section.frameTicks += d;
            section.frameCalls++;
            if (!section.inFrame) { section.inFrame = true; touched.Add(section); }
            // SPIKES (2026-12-13): an average per frame hides a half-second stall once every ten seconds
            // (the first play-test log showed exactly that). Name any single call over SpikeMs as it
            // happens, at most once a second per section so a slow frame cannot flood the console.
            double ms = d * MsPerTick;
            if (ms >= SpikeMs && UnityEngine.Time.realtimeSinceStartup - section.lastSpikeLog >= 1f)
            {
                section.lastSpikeLog = UnityEngine.Time.realtimeSinceStartup;
                UnityEngine.Debug.LogWarning($"[Perf] spike: {section.Name} took {ms:0} ms in one call");
            }
        }
    }

    // ---- this frame (2026-12-14) ----
    // The sections that have run since the last EndFrame. Bounded by the number of sections (each joins
    // once per frame), so it cannot grow even if nothing ever calls EndFrame.
    static readonly List<PerfSection> touched = new List<PerfSection>();
    static readonly System.Comparison<PerfSection> ByFrameTicks = (a, b) => b.frameTicks.CompareTo(a.frameTicks);

    /// Append "Name 12.3 ms (xN), ..." for every section that ran since the last EndFrame, costliest
    /// first, at most `max` of them. Sorts the touched list in place; call EndFrame afterwards.
    public static void AppendFrame(System.Text.StringBuilder sb, int max)
    {
        if (touched.Count == 0) { sb.Append("(no measured section ran)"); return; }
        touched.Sort(ByFrameTicks);
        for (int i = 0; i < touched.Count && i < max; i++)
        {
            var t = touched[i];
            if (i > 0) sb.Append(", ");
            sb.Append(t.Name).Append(' ').Append((t.frameTicks * MsPerTick).ToString("0.0")).Append(" ms");
            if (t.frameCalls > 1) sb.Append(" (x").Append(t.frameCalls).Append(')');
        }
        if (touched.Count > max) sb.Append(", +").Append(touched.Count - max).Append(" more");
    }

    /// Forget this frame's per-section times. Called once a frame by PerfOverlay, early in the frame.
    public static void EndFrame()
    {
        for (int i = 0; i < touched.Count; i++)
        {
            var t = touched[i];
            t.frameTicks = 0; t.frameCalls = 0; t.inFrame = false;
        }
        touched.Clear();
    }

    /// Close the overlay window: turn each section's ticks into ms per frame over `frames` and start a
    /// new window.
    public static void RollWindow(int frames)
    {
        double f = System.Math.Max(1, frames);
        foreach (var s in sections)
        {
            s.MsPerFrame = s.ticks * MsPerTick / f;
            s.ticks = 0;
        }
    }

    /// Ms per frame for each section over the log period, and reset it. Fills `into` (cleared first).
    public static void RollLog(int frames, List<KeyValuePair<string, double>> into)
    {
        into.Clear();
        double f = System.Math.Max(1, frames);
        foreach (var s in sections)
        {
            if (s.logTicks > 0) into.Add(new KeyValuePair<string, double>(s.Name, s.logTicks * MsPerTick / f));
            s.logTicks = 0;
        }
    }

    /// Forget everything accumulated — used when timing switches on, so the first window is clean.
    public static void ResetAll()
    {
        foreach (var s in sections) { s.ticks = 0; s.logTicks = 0; s.MsPerFrame = 0; }
    }
}
