using UnityEngine;
using UnityEngine.EventSystems;

/// CAMERA FEEL (2026-12-18, docs/camera.md). The player's camera settings (Settings > Gameplay > Camera),
/// persisted in PlayerPrefs, and two small shared input helpers every camera reads the same way:
/// the right-button click-vs-drag split (RightDrag) and the screen-edge pan vector.
public static class CameraPrefs
{
    const string PanKey = "Camera.PanSpeed", ZoomKey = "Camera.ZoomSpeed", InvertKey = "Camera.InvertDrag",
                 EdgeKey = "Camera.EdgePan", DoubleKey = "Camera.DoubleClickFly";

    public const float MinSpeed = 0.25f, MaxSpeed = 3f;

    static bool loaded;
    static float panSpeed = 1f, zoomSpeed = 1f;
    static bool invertDrag, edgePan, doubleClickFly = true;

    static void Load()
    {
        if (loaded) return;
        loaded = true;
        try
        {
            panSpeed = Mathf.Clamp(PlayerPrefs.GetFloat(PanKey, 1f), MinSpeed, MaxSpeed);
            zoomSpeed = Mathf.Clamp(PlayerPrefs.GetFloat(ZoomKey, 1f), MinSpeed, MaxSpeed);
            invertDrag = PlayerPrefs.GetInt(InvertKey, 0) != 0;
            edgePan = PlayerPrefs.GetInt(EdgeKey, 0) != 0;
            doubleClickFly = PlayerPrefs.GetInt(DoubleKey, 1) != 0;
        }
        catch { }
    }

    /// Multiplies keyboard / edge pan and Q / E turning, in every view (1 = default).
    public static float PanSpeed { get { Load(); return panSpeed; } }
    /// Multiplies how far one wheel notch zooms, in every view (1 = default).
    public static float ZoomSpeed { get { Load(); return zoomSpeed; } }
    /// Right-drag moves the CAMERA with the mouse instead of grabbing the ground.
    public static bool InvertDrag { get { Load(); return invertDrag; } }
    /// Pushing the cursor against a screen edge pans (off by default).
    public static bool EdgePan { get { Load(); return edgePan; } }
    /// Double-clicking a world, ship, star or spot flies the camera there.
    public static bool DoubleClickFly { get { Load(); return doubleClickFly; } }

    public static void SetPanSpeed(float v) { Load(); panSpeed = Mathf.Clamp(v, MinSpeed, MaxSpeed); SaveF(PanKey, panSpeed); }
    public static void SetZoomSpeed(float v) { Load(); zoomSpeed = Mathf.Clamp(v, MinSpeed, MaxSpeed); SaveF(ZoomKey, zoomSpeed); }
    public static void SetInvertDrag(bool on) { Load(); invertDrag = on; SaveB(InvertKey, on); }
    public static void SetEdgePan(bool on) { Load(); edgePan = on; SaveB(EdgeKey, on); }
    public static void SetDoubleClickFly(bool on) { Load(); doubleClickFly = on; SaveB(DoubleKey, on); }

    static void SaveF(string k, float v) { try { PlayerPrefs.SetFloat(k, v); PlayerPrefs.Save(); } catch { } }
    static void SaveB(string k, bool v) { try { PlayerPrefs.SetInt(k, v ? 1 : 0); PlayerPrefs.Save(); } catch { } }

    /// Pixels from a screen edge at which edge pan starts, and where it reaches full speed.
    const float EdgeBand = 14f, EdgeFull = 3f;

    /// The edge-pan push this frame, x = right, y = forward (each -1..1), or zero when edge pan is off, the
    /// game window is not focused, the cursor is outside it, a mouse button is held, or it is over a window.
    public static Vector2 EdgePanInput()
    {
        if (!EdgePan || !Application.isFocused) return Vector2.zero;
        if (Input.GetMouseButton(0) || Input.GetMouseButton(1) || Input.GetMouseButton(2)) return Vector2.zero;
        Vector2 m = Input.mousePosition;
        float w = Screen.width, h = Screen.height;
        if (m.x < 0f || m.y < 0f || m.x > w || m.y > h) return Vector2.zero;
        if (UIScroll.PointerOverWindow()) return Vector2.zero;
        Vector2 e = Vector2.zero;
        e.x = Edge(m.x) * -1f + Edge(w - m.x);
        e.y = Edge(m.y) * -1f + Edge(h - m.y);
        return Vector2.ClampMagnitude(e, 1f);
    }

    static float Edge(float d) => d >= EdgeBand ? 0f : Mathf.Clamp01((EdgeBand - d) / (EdgeBand - EdgeFull));
}

/// The right mouse button is both a CLICK (orders, the object menu, cancelling a held building) and a
/// DRAG (grab-pan). A press becomes a drag once the cursor moves DragThreshold pixels; otherwise the
/// release is the click. Everything that used GetMouseButtonDown(1) for an action now reads Clicked, so a
/// drag never also gives an order. Evaluated lazily once per frame by whichever reader asks first.
public static class RightDrag
{
    public const float DragThreshold = 6f;

    static int frame = -1;
    static bool down, dragging, clicked, startedOverUI;
    static Vector2 start;

    static void Tick()
    {
        if (frame == Time.frameCount) return;
        frame = Time.frameCount;
        clicked = false;
        if (Input.GetMouseButtonDown(1))
        {
            down = true;
            dragging = false;
            start = Input.mousePosition;
            var es = EventSystem.current;
            startedOverUI = es != null && es.IsPointerOverGameObject();
        }
        if (down && !dragging && Input.GetMouseButton(1)
            && ((Vector2)Input.mousePosition - start).sqrMagnitude > DragThreshold * DragThreshold)
            dragging = true;
        bool up = Input.GetMouseButtonUp(1);
        if (up || (down && !Input.GetMouseButton(1)))   // (a lost release, e.g. focus lost mid-press, is no click)
        {
            clicked = up && down && !dragging;
            down = false;
            dragging = false;
        }
    }

    /// The right button went up this frame without having been dragged: a right CLICK.
    public static bool Clicked { get { Tick(); return clicked; } }
    /// The right button is held and has moved past the threshold: a grab-pan in progress.
    public static bool Dragging { get { Tick(); return dragging; } }
    /// Where the press started (screen pixels), so a drag can account for the threshold it crossed.
    public static Vector2 StartPos { get { Tick(); return start; } }
    /// The press started over a UI element (a drag that starts on a window belongs to the window).
    public static bool StartedOverUI { get { Tick(); return startedOverUI; } }
}

/// One left double-click detector per camera (a press within Window seconds and Slop pixels of the last).
public struct DoubleClick
{
    public const float Window = 0.35f, Slop = 8f;   // 0.35 s matches PlanetClick / ShipSelect / the galaxy stars
    float lastTime;
    Vector2 lastPos;
    bool armed;

    /// Call on a left press; true if it completes a double-click (which then resets).
    public bool Press(Vector2 pos)
    {
        float now = Time.unscaledTime;
        if (armed && now - lastTime <= Window && (pos - lastPos).sqrMagnitude <= Slop * Slop)
        {
            armed = false;
            return true;
        }
        armed = true;
        lastTime = now;
        lastPos = pos;
        return false;
    }

    public void Reset() { armed = false; }
}
