using UnityEngine;

// SHIP DESIGNER — FLY MODE (2026-12-14, Jacob: "make sure there is a fly-around mode for the camera in the ship
// editor, as well as in general").
//
// G toggles it in both 3D views (the 3D build lattice and View 3D). The orbit camera always looks AT the
// ship's middle, which is right for turning a design over but wrong for getting in among the pieces: inside
// a big hull, between two wings, under the belly to reach a keel turret. Flying lets the camera go anywhere.
//
//   W / S         fly forward / back            A / D    strafe left / right
//   E / Q         rise / sink (as in the Unity editor; in the orbit camera they zoom)
//   Middle-drag   look around (in View 3D any drag looks)
//   Shift         three times faster          Wheel    a quick dolly forward / back
//   G             back to the orbit camera, looking at what you were looking at
//
// Building works exactly as before while flying: the lattice picks cells with a ray from whatever the camera
// is, so you can fly right up to a spot and paint it. The keys go through ReadCameraKeys (CameraKeys.cs), so
// flying eases in and out the same way the orbit does.
public partial class ShipDesignerWindow
{
    public const KeyCode FlyKey = KeyCode.G;
    const float FlySpeedLattice = 14f;    // lattice cells a second
    const float FlyLook = 0.25f;          // degrees per pixel of drag
    const float FlyFast = 3f;

    bool l3Fly; Vector3 l3FlyPos; float l3FlyYaw, l3FlyPitch;
    bool v3Fly; Vector3 v3FlyPos; float v3FlyYaw, v3FlyPitch;

    static bool FlyKeyPressed()
        => Input.GetKeyDown(FlyKey) && !Input.GetKey(KeyCode.LeftControl) && !Input.GetKey(KeyCode.RightControl)
           && !Input.GetKey(KeyCode.LeftAlt) && !Input.GetKey(KeyCode.RightAlt);

    static bool ShiftHeld() => Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);

    static void PoseAngles(Quaternion q, out float yaw, out float pitch)
    {
        Vector3 e = q.eulerAngles;
        yaw = e.y; pitch = e.x > 180f ? e.x - 360f : e.x;
    }

    /// Move a flying camera from eased key input: W/S along the view, A/D across it, E/Q straight up / down.
    static Vector3 FlyStep(CamInput ck, float yaw, float pitch, float speed)
    {
        Quaternion q = Quaternion.Euler(pitch, yaw, 0f);
        float fwd = ck.pitch / CamPitchRate, side = ck.yaw / CamYawRate, up = ck.zoom;
        float mult = ShiftHeld() ? FlyFast : 1f;
        return (q * Vector3.forward * fwd + q * Vector3.right * side + Vector3.up * up) * (speed * mult * Time.unscaledDeltaTime);
    }

    // ---- the 3D build view ----------------------------------------------------------------------------
    /// From L3Orbit, first thing. Handles the G toggle; while flying it moves and turns the camera and returns
    /// true, so the orbit code is skipped for the frame.
    bool L3FlyUpdate()
    {
        if (KeysFocus() && FlyKeyPressed())
        {
            if (!l3Fly) L3FlyEnter(); else L3FlyExit();
        }
        if (!l3Fly) return false;

        var ck = ReadCameraKeys(false);    // Shift = fast here, not slide
        if (l3Orbiting)
        {
            if (!Input.GetMouseButton(2)) l3Orbiting = false;
            else
            {
                Vector3 m = Input.mousePosition, dm = m - l3LastMouse;
                l3LastMouse = m;
                l3FlyYaw += dm.x * FlyLook;
                l3FlyPitch = Mathf.Clamp(l3FlyPitch - dm.y * FlyLook, -89f, 89f);
            }
        }
        if (ck.reset) { L3FlyExit(); camHomeRequest = true; return false; }   // Home: back to the whole-ship orbit (L3Orbit re-reads it)
        l3FlyPos += FlyStep(ck, l3FlyYaw, l3FlyPitch, FlySpeedLattice);
        // Stay within reach of the lattice: flying off into the dark is never what anyone meant.
        float bx = ShipDesign.CanvasH, bz = ShipDesign.CanvasW;
        l3FlyPos = new Vector3(Mathf.Clamp(l3FlyPos.x, -bx, bx), Mathf.Clamp(l3FlyPos.y, -40f, 60f), Mathf.Clamp(l3FlyPos.z, -bz, bz));
        return true;
    }

    void L3FlyEnter()
    {
        if (l3Cam == null || l3Stage == null) return;
        l3Fly = true; l3Glide = false;
        l3FlyPos = l3Cam.transform.position - l3Stage.position;
        PoseAngles(l3Cam.transform.rotation, out l3FlyYaw, out l3FlyPitch);
        SetStatus("FLY MODE: W A S D fly, E / Q rise / sink, middle-drag looks, Shift fast, wheel dollies. G returns to orbit.", true);
    }

    /// Back to the orbit camera, orbiting the point the flying camera was looking at, from where it was.
    void L3FlyExit()
    {
        if (!l3Fly) return;
        l3Fly = false;
        Quaternion q = Quaternion.Euler(l3FlyPitch, l3FlyYaw, 0f);
        Vector3 centre = l3FlyPos + q * Vector3.forward * l3Dist;
        l3Yaw = Mathf.Repeat(l3FlyYaw - 180f, 360f);
        l3Pitch = Mathf.Clamp(l3FlyPitch, -85f, 85f);
        l3Pan = new Vector3(centre.x, 0f, centre.z);
        L3ClampPan();
        SetStatus("Orbit camera (G flies again).", true);
    }

    /// Wheel while flying: a quick dolly along the view.
    void L3FlyScroll(float delta)
    {
        Quaternion q = Quaternion.Euler(l3FlyPitch, l3FlyYaw, 0f);
        l3FlyPos += q * Vector3.forward * (delta > 0f ? 2f : -2f) * (ShiftHeld() ? FlyFast : 1f);
    }

    /// From L3Render after the orbit placement: a flying camera overrides it.
    void L3FlyPlace(Transform ct)
    {
        if (!l3Fly || l3Stage == null) return;
        ct.position = l3Stage.position + l3FlyPos;
        ct.rotation = Quaternion.Euler(l3FlyPitch, l3FlyYaw, 0f);
        l3Cam.farClipPlane = 600f;
    }

    /// The "Fly" buttons.
    public void ToggleFly()
    {
        if (v3On) { if (!v3Fly) V3FlyEnter(); else V3FlyExit(); }
        else if (l3On) { if (!l3Fly) L3FlyEnter(); else L3FlyExit(); }
        else SetStatus("Fly mode works in the 3D views: switch the board to 3D, or open View 3D (V).", false);
    }

    // ---- View 3D --------------------------------------------------------------------------------------
    /// From V3Controls after the keys are read. Same idea; any drag looks (View 3D has nothing to paint).
    bool V3FlyUpdate(CamInput ck)
    {
        if (KeysFocus() && FlyKeyPressed())
        {
            if (!v3Fly) V3FlyEnter(); else V3FlyExit();
        }
        if (!v3Fly) return false;
        if (v3Dragging)
        {
            if (!Input.GetMouseButton(0) && !Input.GetMouseButton(1) && !Input.GetMouseButton(2)) v3Dragging = false;
            else
            {
                Vector3 m = Input.mousePosition, dm = m - v3LastMouse;
                v3LastMouse = m;
                v3FlyYaw += dm.x * FlyLook;
                v3FlyPitch = Mathf.Clamp(v3FlyPitch - dm.y * FlyLook, -89f, 89f);
            }
        }
        if (ck.reset) { V3FlyExit(); return false; }
        // Speed scales with the model, so a frigate and a dreadnought both take a few seconds to cross.
        float r = Mathf.Max(0.5f, v3Radius);
        v3FlyPos += FlyStep(ck, v3FlyYaw, v3FlyPitch, r * 0.9f);
        v3FlyPos = Vector3.ClampMagnitude(v3FlyPos, r * 8f);
        v3IdleUntil = Time.unscaledTime + 3f;   // no auto-turn while flying
        return true;
    }

    void V3FlyEnter()
    {
        if (v3Cam == null || v3Stage == null) return;
        v3Fly = true; v3Glide = false;
        v3FlyPos = v3Cam.transform.position - v3Stage.position;
        PoseAngles(v3Cam.transform.rotation, out v3FlyYaw, out v3FlyPitch);
        SetStatus("FLY MODE: W A S D fly, E / Q rise / sink, drag to look, Shift fast, wheel dollies. G returns to orbit.", true);
    }

    void V3FlyExit()
    {
        if (!v3Fly) return;
        v3Fly = false;
        // The orbit always looks at the model's centre: come back from the side the camera flew to.
        Vector3 d = v3FlyPos;
        if (d.sqrMagnitude > 1e-4f)
        {
            v3Yaw = Mathf.Repeat(Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg - 180f, 360f);
            v3Pitch = Mathf.Clamp(Mathf.Asin(Mathf.Clamp(d.normalized.y, -1f, 1f)) * Mathf.Rad2Deg, -80f, 80f);
        }
        v3IdleUntil = Time.unscaledTime + 3f;
        SetStatus("Orbit camera (G flies again).", true);
    }

    void V3FlyScroll(float delta)
    {
        Quaternion q = Quaternion.Euler(v3FlyPitch, v3FlyYaw, 0f);
        v3FlyPos += q * Vector3.forward * (delta > 0f ? 0.15f : -0.15f) * Mathf.Max(0.5f, v3Radius) * (ShiftHeld() ? FlyFast : 1f);
    }

    void V3FlyPlace(Transform ct)
    {
        if (!v3Fly || v3Stage == null) return;
        ct.position = v3Stage.position + v3FlyPos;
        ct.rotation = Quaternion.Euler(v3FlyPitch, v3FlyYaw, 0f);
        v3Cam.farClipPlane = Mathf.Max(v3Cam.farClipPlane, v3Radius * 20f);
        v3Cam.nearClipPlane = Mathf.Min(v3Cam.nearClipPlane, Mathf.Max(0.01f, v3Radius * 0.01f));
    }
}
