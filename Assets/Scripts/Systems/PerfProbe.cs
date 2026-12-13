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
            // 0 = "not timing". A scope opened before the overlay came on stays untimed, rather than
            // being charged from the beginning of time.
            start = Enabled ? Stopwatch.GetTimestamp() : 0L;
        }

        public void Dispose()
        {
            if (section == null) return;   // a default(Scope) — never opened
            section.marker.End();
            if (start == 0L) return;
            long d = Stopwatch.GetTimestamp() - start;
            section.ticks += d;
            section.logTicks += d;
        }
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
