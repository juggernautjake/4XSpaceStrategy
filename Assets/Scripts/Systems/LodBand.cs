using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// LOD BAND — the one way to ask "how big is this on screen, and how much detail does that earn?"
// (docs/sphere-surface-spec.md §3 / stage 4, 2026-12-17; docs/lod-and-graphics.md)
//
// Before this every level-of-detail system invented its own measure: ShipLOD used Unity's LODGroup
// screen heights, ShipMarkers measured hull pixels, ZoomFieldRenderer a radius/distance ratio, GalaxyLOD
// camera height. They could not share a quality setting because they did not share a unit.
//
// THE UNIT is SCREEN FRACTION: the object's bounding-sphere DIAMETER as a fraction of the viewport
// height — the same unit Unity's LODGroup uses, so it is resolution- and FOV-independent. 0.01 is about
// 11 px at 1080p. Every threshold in the LOD code is written in it.
//
// THE DIAL: `Biased(size)` multiplies the fraction by GraphicsQuality.D.lodDistance. A bigger dial makes
// everything count as bigger, so detail is kept further out. Medium = 1.0 = the old thresholds exactly.
//
// THE THREE TOOLS:
//   Ramp(x, from, to)  — a smoothstep 0..1 cross-fade weight across a band (no pop: the band IS the fade).
//   LodSwitch          — an on/off decision with hysteresis (on above `on`, off only below `off`).
//   LodFade            — a weight eased over TIME toward a target, so a jittering camera cannot flicker it.
//
// LodBand.Client + the registry at the bottom: a LOD component registers in OnEnable and is ticked once
// a frame by GraphicsRuntime (one PerfProbe section for all of them), after the camera has moved. A
// component under an inactive system (galaxy view) is disabled with it and so costs nothing.
// ============================================================================================
public static class LodBand
{
    // ---- Per-frame camera cache: one Camera.main lookup and one tan() per frame for every caller ----
    static int frame = -1;
    static Camera cam;
    static Vector3 camPos;
    static float invViewHeightAtUnit;   // 1 / (2 tan(fov/2)) for perspective
    static bool ortho;
    static float orthoHeight;

    /// The camera the LOD measures against (Camera.main), refreshed once a frame. Null if none.
    public static Camera Cam { get { Refresh(); return cam; } }
    public static Vector3 CamPos { get { Refresh(); return camPos; } }

    /// Viewport height in pixels (for code that thinks in pixels; 1080 when no camera).
    public static float PixelHeight { get { Refresh(); return cam != null ? Mathf.Max(1f, cam.pixelHeight) : 1080f; } }

    public static bool Refresh()
    {
        if (frame == Time.frameCount && cam != null) return true;
        frame = Time.frameCount;
        if (cam == null) cam = Camera.main;
        if (cam == null) return false;
        camPos = cam.transform.position;
        ortho = cam.orthographic;
        orthoHeight = Mathf.Max(0.0001f, cam.orthographicSize * 2f);
        float tan = Mathf.Tan(Mathf.Clamp(cam.fieldOfView, 1f, 179f) * 0.5f * Mathf.Deg2Rad);
        invViewHeightAtUnit = 1f / Mathf.Max(0.0001f, 2f * tan);
        return true;
    }

    /// The RAW screen fraction of a sphere of `worldRadius` at `worldPos`: diameter / viewport height.
    /// Not biased by the quality dial — see Biased. Returns 1 when the camera is inside the sphere.
    public static float ScreenFraction(Vector3 worldPos, float worldRadius)
    {
        if (!Refresh()) return 0f;
        float d = 2f * Mathf.Max(0f, worldRadius);
        if (ortho) return d / orthoHeight;
        float dist = Vector3.Distance(camPos, worldPos);
        if (dist <= worldRadius) return 1f;
        return d * invViewHeightAtUnit / dist;
    }

    /// Screen size in PIXELS (diameter) — for code whose thresholds are already in pixels.
    public static float ScreenPixels(Vector3 worldPos, float worldRadius)
        => ScreenFraction(worldPos, worldRadius) * PixelHeight;

    /// The quality dial applied: a bigger lodDistance makes everything count as bigger on screen.
    public static float Biased(float fraction) => fraction * GraphicsQuality.D.lodDistance;

    /// Screen fraction with the quality dial applied — what every LOD threshold is compared against.
    public static float Size(Vector3 worldPos, float worldRadius) => Biased(ScreenFraction(worldPos, worldRadius));

    /// A pixel threshold adjusted by the dial, for a system that measures in pixels and wants a GENTLER
    /// response than a straight multiply (a marker-to-model handover: readability matters more than
    /// fidelity there). Medium returns `px` unchanged.
    public static float SoftPx(float px) => px / Mathf.Sqrt(Mathf.Max(0.05f, GraphicsQuality.D.lodDistance));

    /// 0 at or below `from`, 1 at or above `to`, smoothstepped between. `from` may exceed `to` (a fade OUT).
    public static float Ramp(float x, float from, float to)
    {
        if (Mathf.Approximately(from, to)) return x >= to ? 1f : 0f;
        return Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((x - from) / (to - from)));
    }

    /// The same band, linear (the ShipMarkers fade has always been linear; kept so its look is unchanged).
    public static float Linear(float x, float from, float to)
    {
        if (Mathf.Approximately(from, to)) return x >= to ? 1f : 0f;
        return Mathf.Clamp01((x - from) / (to - from));
    }

    /// A blend centred on `boundary`, `frac` of it wide each side — GalaxyLOD's zoom-height bands.
    public static float BandBlend(float h, float boundary, float frac)
    {
        float band = Mathf.Max(1f, boundary * frac);
        return Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(boundary - band, boundary + band, h));
    }

    // ============================================================================================
    // THE CLIENT REGISTRY
    // ============================================================================================

    /// A LOD component ticked once per frame by GraphicsRuntime (after the camera moved).
    public interface IClient { void LodTick(float dt); }

    static readonly List<IClient> clients = new List<IClient>(256);
    public static int ClientCount => clients.Count;

    public static void Register(IClient c)
    {
        if (c == null) return;
        GraphicsRuntime.Ensure();
        if (!clients.Contains(c)) clients.Add(c);
    }

    public static void Unregister(IClient c)
    {
        int i = clients.IndexOf(c);
        if (i < 0) return;
        int last = clients.Count - 1;
        clients[i] = clients[last];
        clients.RemoveAt(last);
    }

    /// Tick every client. Iterates backwards so a client that unregisters itself mid-tick is safe.
    internal static void TickAll(float dt)
    {
        if (!Refresh()) return;
        for (int i = clients.Count - 1; i >= 0; i--)
        {
            if (i >= clients.Count) continue;
            var c = clients[i];
            if (c == null || (c is Object o && o == null)) { clients.RemoveAt(i); continue; }
            c.LodTick(dt);
        }
    }
}

/// An on/off LOD decision with hysteresis: switches on at or above `on`, off only below `off`.
/// A bare `size > t` test on a camera that eases toward its target flickers for several frames.
public struct LodSwitch
{
    public bool On;
    public bool Update(float value, float on, float off)
    {
        On = On ? value >= off : value >= on;
        return On;
    }
}

/// A cross-fade weight eased over TIME toward a target (unscaled time: LOD is scenery, it keeps working
/// while the game is paused). `seconds` is how long a full 0..1 swing takes.
public struct LodFade
{
    public float W;
    public bool Primed;

    public float Step(float target, float dt, float seconds)
    {
        target = Mathf.Clamp01(target);
        // The first tick snaps: a freshly built object should appear at its right detail, not fade in.
        if (!Primed) { Primed = true; W = target; return W; }
        W = seconds <= 0f ? target : Mathf.MoveTowards(W, target, dt / seconds);
        return W;
    }
}
