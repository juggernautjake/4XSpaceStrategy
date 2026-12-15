using UnityEngine;

// SHIP DESIGNER — KEYBOARD CAMERA (2026-12-14, Jacob: "make the keyboard camera controls more intuitive").
//
// One set of keys for both 3D views (the 3D build lattice and View 3D), read in one place so they can never
// drift apart:
//
//   W / S         tilt the camera over the top / round underneath        (unchanged)
//   A / D         orbit left / right round the ship                       (unchanged)
//   Q / E         zoom out / in            (also - / + and the numpad - / +)
//   Shift+W A S D slide the view (build view only: pan across a big lattice to work on the bow or the stern)
//   F             frame the piece under the cursor (build view) — the view glides to centre on it
//   Home          reset: the whole ship, from the three-quarter angle
//   C             cycle views: three-quarter → top → bow → starboard side → three-quarter
//   Numpad 7/1/3  top / bow / starboard side; with Ctrl the opposite (bottom / stern / port); Numpad 5 three-quarter
//
// Why it felt awkward before: the keys moved the camera at a fixed speed from the first frame (a tap jumped,
// a hold could not be fine-tuned), there was no zoom or pan on the keyboard at all, no way back to a known
// angle except a double-click, and Home / F / Q also flew the GALAXY camera behind the window.
// Now: motion eases in and out (a tap nudges a few degrees, a hold reaches full speed in about a quarter of a
// second), snapped views glide rather than cut, and any key or drag takes over from a glide at once.
public partial class ShipDesignerWindow
{
    // ---- tuning ---------------------------------------------------------------------------------------
    const float CamYawRate = 100f;     // degrees a second at full hold
    const float CamPitchRate = 70f;
    const float CamZoomRate = 1.9f;    // zoom factor per second at full hold (Q/E)
    const float CamPanRate = 0.9f;     // lattice units a second, per unit of camera distance (Shift+WASD)
    const float CamEase = 10f;         // how fast key motion reaches / leaves full speed (1/s)
    const float CamGlide = 9f;         // how fast a snapped view glides into place (1/s)

    /// The named angles C cycles through and the numpad picks. The bow is +stage z (the forward arrow), the
    /// camera at yaw 0 sits ahead of it looking back at it; yaw 90 is the starboard (+x) side.
    static readonly (string name, float yaw, float pitch)[] CamViews =
    {
        ("Three-quarter", 35f, 32f),
        ("Top", 0f, 89.5f),
        ("Bow", 0f, 6f),
        ("Starboard side", 90f, 6f),
    };

    /// Smoothed key motion: yaw, pitch, zoom, pan x, pan z (in their per-second units).
    Vector2 camOrbitVel; float camZoomVel; Vector2 camPanVel;
    int camViewIndex;
    /// The on-screen "⌂ Home" buttons ask for the same thing as the Home key, through the same path.
    bool camHomeRequest;
    public void CameraHome() { camHomeRequest = true; }

    /// What the keys asked for this frame (after easing). Zero everything when the designer hasn't the keys.
    struct CamInput
    {
        public float yaw, pitch, zoom, panRight, panForward;   // per second, already eased
        public bool reset, frame, anyManual;
        public int view;                                       // -1 none; else an index in CamViews, or 10+ for the
                                                               // opposite views (bottom 11, stern 12, port 13)
    }

    /// Read the camera keys once per frame. `canPan`: the build view (Shift+WASD slides the view);
    /// elsewhere Shift+WASD orbits like plain WASD.
    CamInput ReadCameraKeys(bool canPan)
    {
        var o = new CamInput { view = -1 };
        float dt = Time.unscaledDeltaTime;
        bool keys = KeysFocus();
        bool ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
        bool alt = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
        bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);

        Vector2 wasd = Vector2.zero; float zoomIn = 0f;
        if (keys && !ctrl && !alt)
        {
            if (Input.GetKey(KeyCode.A)) wasd.x -= 1f;
            if (Input.GetKey(KeyCode.D)) wasd.x += 1f;
            if (Input.GetKey(KeyCode.W)) wasd.y += 1f;
            if (Input.GetKey(KeyCode.S)) wasd.y -= 1f;
            if (Input.GetKey(KeyCode.Q) || Input.GetKey(KeyCode.Minus) || Input.GetKey(KeyCode.KeypadMinus)) zoomIn -= 1f;
            if (Input.GetKey(KeyCode.E) || Input.GetKey(KeyCode.Equals) || Input.GetKey(KeyCode.KeypadPlus)) zoomIn += 1f;
        }
        bool panning = canPan && shift;
        Vector2 orbitWant = panning ? Vector2.zero : new Vector2(wasd.x * CamYawRate, wasd.y * CamPitchRate);
        Vector2 panWant = panning ? wasd : Vector2.zero;

        // Ease toward what is held. A tap is a small, exact nudge; a hold arrives at full speed smoothly; a
        // release coasts to a stop over a few frames instead of halting dead.
        float k = 1f - Mathf.Exp(-CamEase * dt);
        camOrbitVel = Vector2.Lerp(camOrbitVel, orbitWant, k);
        camPanVel = Vector2.Lerp(camPanVel, panWant, k);
        camZoomVel = Mathf.Lerp(camZoomVel, zoomIn, k);
        if (orbitWant == Vector2.zero && camOrbitVel.sqrMagnitude < 0.05f) camOrbitVel = Vector2.zero;
        if (panWant == Vector2.zero && camPanVel.sqrMagnitude < 1e-4f) camPanVel = Vector2.zero;
        if (zoomIn == 0f && Mathf.Abs(camZoomVel) < 0.01f) camZoomVel = 0f;

        o.yaw = camOrbitVel.x; o.pitch = camOrbitVel.y;
        o.zoom = camZoomVel;
        o.panRight = camPanVel.x; o.panForward = camPanVel.y;
        o.anyManual = wasd != Vector2.zero || zoomIn != 0f;

        if (keys && !alt)
        {
            if (Input.GetKeyDown(KeyCode.Home)) o.reset = true;
            if (!ctrl && Input.GetKeyDown(KeyCode.F)) o.frame = true;
            if (!ctrl && Input.GetKeyDown(KeyCode.C)) { camViewIndex = (camViewIndex + 1) % CamViews.Length; o.view = camViewIndex; }
            int pad = Input.GetKeyDown(KeyCode.Keypad5) ? 0 : Input.GetKeyDown(KeyCode.Keypad7) ? 1
                    : Input.GetKeyDown(KeyCode.Keypad1) ? 2 : Input.GetKeyDown(KeyCode.Keypad3) ? 3 : -1;
            if (pad >= 0) { camViewIndex = pad; o.view = pad > 0 && ctrl ? 10 + pad : pad; }
        }
        if (camHomeRequest) { camHomeRequest = false; o.reset = true; }
        return o;
    }

    /// Yaw and pitch for a view index from ReadCameraKeys (10+ = the opposite side of view - 10).
    static void CamViewAngles(int view, out float yaw, out float pitch, out string name)
    {
        if (view >= 10)
        {
            var v = CamViews[view - 10];
            yaw = v.yaw + 180f; pitch = v.pitch >= 80f ? -89.5f : v.pitch;
            name = view == 11 ? "Bottom" : view == 12 ? "Stern" : view == 13 ? "Port side" : v.name;
            return;
        }
        var w = CamViews[Mathf.Clamp(view, 0, CamViews.Length - 1)];
        yaw = w.yaw; pitch = w.pitch; name = w.name;
    }

    /// Glide an angle toward a goal by the shortest way round. Returns true once it has arrived.
    static bool GlideAngle(ref float a, float goal, float k)
    {
        float d = Mathf.DeltaAngle(a, goal);
        if (Mathf.Abs(d) < 0.05f) { a = goal; return true; }
        a += d * k;
        return false;
    }

    static bool GlideValue(ref float a, float goal, float k, float eps)
    {
        if (Mathf.Abs(goal - a) < eps) { a = goal; return true; }
        a = Mathf.Lerp(a, goal, k);
        return false;
    }
}
