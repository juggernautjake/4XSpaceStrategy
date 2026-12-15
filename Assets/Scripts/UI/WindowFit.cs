using UnityEngine;

// Guarantees a window fits the current screen: whenever it's shown (or the screen size changes) it
// clamps the window's size to the canvas (minus a margin) and nudges it fully on-screen. Combined with
// scroll views and pinned action buttons, this keeps every control reachable at any resolution.
public class WindowFit : MonoBehaviour
{
    RectTransform rt;
    Vector2 lastCanvas;
    // The size the window was built at, and the size this component last set. If the window still
    // has exactly the size we gave it, the player hasn't resized it, so it may grow back toward its
    // authored size when the screen gets bigger (2026-12-14: windows built while the screen was small,
    // e.g. a game started windowed then maximised, stayed shrunken for the rest of the session).
    Vector2 authored = -Vector2.one, fitted = -Vector2.one;

    /// FULL SCREEN (WindowMaximise, 2026-12-14): fill the whole canvas, edge to edge, and keep filling it when
    /// the resolution changes. The margin is for windows floating over the game; a full-screen one IS the screen.
    public bool fillScreen;
    int filledFrame = -1;
    public bool FilledThisFrame => filledFrame == Time.frameCount;

    void Awake() { rt = GetComponent<RectTransform>(); }

    void OnEnable() { Fit(); }

    void Update()
    {
        // Re-fit if the canvas (screen) size changed.
        var cr = CanvasRect();
        if (cr != null && cr.rect.size != lastCanvas) Fit();
    }

    RectTransform CanvasRect()
    {
        var canvas = GetComponentInParent<Canvas>();
        return canvas != null ? canvas.transform as RectTransform : null;
    }

    /// Clearance kept between a window's edge and the canvas edge, per side.
    ///
    /// PUBLIC because callers that size a window themselves have to use the same number. PlanetViewWindow
    /// sizes itself to fill the screen, and it used its own 8px margin while this clamped at 14 — two
    /// margins for one relationship, which is how a window ends up sized to one rule and positioned by
    /// another. There is now one number and it lives here, next to the code that enforces it.
    public const float Margin = 14f;

    public void Fit()
    {
        if (rt == null) rt = GetComponent<RectTransform>();
        var cr = CanvasRect();
        if (cr == null) return;

        // Bail if the canvas has not been measured yet, and DO NOT record lastCanvas — so Update sees a
        // change as soon as it is real and fits then.
        //
        // Without this the whole method runs against a zero-size rect: `max` becomes (-28, -28), the
        // Min() assigns a NEGATIVE sizeDelta, and the window is left inside-out until something else
        // resizes it. A canvas legitimately reads zero for the first frame or two after bootstrap, which
        // is exactly when windows are being built.
        Vector2 canvasSize = cr.rect.size;
        if (canvasSize.x < 1f || canvasSize.y < 1f) return;

        lastCanvas = canvasSize;

        if (fillScreen)
        {
            rt.sizeDelta = canvasSize;
            // Centred whatever the anchors: put the window's centre on the canvas's centre.
            var wc = new Vector3[4]; rt.GetWorldCorners(wc);
            var cc = new Vector3[4]; cr.GetWorldCorners(cc);
            Vector3 shift = (cc[0] + cc[2]) * 0.5f - (wc[0] + wc[2]) * 0.5f;
            rt.position += shift;
            filledFrame = Time.frameCount;
            return;
        }

        // Shrink to fit the screen. Grow back only toward the size the window was built at, and only if
        // the player hasn't resized it since we last fitted it (never fight a manual resize).
        Vector2 max = canvasSize - new Vector2(Margin * 2f, Margin * 2f);
        Vector2 s = rt.sizeDelta;
        if (authored.x < 0f) authored = s;
        else if (fitted.x >= 0f && (s - fitted).sqrMagnitude < 0.25f) s = authored;
        else authored = s;   // resized by hand (or by its owner): that is the size to come back to now
        s.x = Mathf.Min(s.x, Mathf.Max(64f, max.x));
        s.y = Mathf.Min(s.y, Mathf.Max(64f, max.y));
        rt.sizeDelta = s;
        fitted = s;

        ClampOnScreen(cr);
    }

    void ClampOnScreen(RectTransform cr)
    {
        var canvas = GetComponentInParent<Canvas>();
        if (canvas == null) return;

        var wc = new Vector3[4]; rt.GetWorldCorners(wc);
        var cc = new Vector3[4]; cr.GetWorldCorners(cc);

        // If the window is STILL wider or taller than the canvas after the shrink above — a layout group
        // can force a minimum size that beats sizeDelta — clamping one edge only pushes the opposite edge
        // further out, and the nudge fights itself frame after frame. Centre it instead: both edges
        // overflow equally, which is the least-bad framing and, unlike the clamp, converges.
        float wW = wc[2].x - wc[0].x, wH = wc[1].y - wc[0].y;
        float cW = cc[2].x - cc[0].x, cH = cc[1].y - cc[0].y;

        float dx = 0f, dy = 0f;
        if (wW > cW) dx = ((cc[0].x + cc[2].x) - (wc[0].x + wc[2].x)) * 0.5f;
        else if (wc[0].x < cc[0].x) dx = cc[0].x - wc[0].x;
        else if (wc[2].x > cc[2].x) dx = cc[2].x - wc[2].x;

        if (wH > cH) dy = ((cc[0].y + cc[1].y) - (wc[0].y + wc[1].y)) * 0.5f;
        else if (wc[0].y < cc[0].y) dy = cc[0].y - wc[0].y;
        else if (wc[1].y > cc[1].y) dy = cc[1].y - wc[1].y;
        if (dx != 0f || dy != 0f)
        {
            float scale = canvas.scaleFactor > 0f ? canvas.scaleFactor : 1f;
            rt.anchoredPosition += new Vector2(dx, dy) / scale;
        }
    }
}
