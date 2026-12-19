using UnityEngine;

// ============================================================================================
// SPACE BATTLE CAMERA — chase, cockpit and command views for the space battle sandbox (2026-12-18)
//
// Jacob: "...fully drivable controllable ... flying vehicles..."
//
//   CHASE (small craft, default)  behind and above the craft, its rotation lagging the craft's a little so
//                                 turns read; it swings out with speed and kicks the field of view on boost.
//   COCKPIT (V)                   at the canopy, locked to the craft.
//   COMMAND (capital ships)       an orbit round the hull: the mouse looks (the batteries aim where you
//                                 look), the wheel zooms. Also used while dead (a slow orbit of the wreck).
// Pos is the camera's position last frame, for distance-scaled sounds.
// ============================================================================================
public static class SbCamera
{
    public static Vector3 Pos;
    public static bool Cockpit;
    public static float OrbitYaw, OrbitPitch = 12f, OrbitDist = 900f;
    static Quaternion smoothRot = Quaternion.identity;
    static Vector3 smoothPos;
    static float fov = 70f;
    static bool hasPrev;

    public static void Reset() { hasPrev = false; Cockpit = false; OrbitYaw = 0f; OrbitPitch = 12f; OrbitDist = 900f; }

    public static void Follow(Camera cam, SbShip s, float dt, bool command)
    {
        if (cam == null || s == null) return;
        float wantFov = 70f;
        if (command || s.Capital || s.dying || !s.alive)
        {
            float minD = s.Capital ? s.boundR * 1.6f : 40f;
            OrbitDist = Mathf.Clamp(OrbitDist, minD * 0.7f, minD * 6f);
            Quaternion r = Quaternion.Euler(OrbitPitch, OrbitYaw, 0f);
            Vector3 focus = s.pos + Vector3.up * (s.Capital ? s.spec.radius * 0.8f : 3f);
            Vector3 p = focus - r * Vector3.forward * OrbitDist;
            cam.transform.SetPositionAndRotation(p, r);
            hasPrev = false;
        }
        else if (Cockpit)
        {
            Vector3 eye = s.World(new Vector3(0f, s.spec.radius * 0.18f, s.spec.length * 0.12f));
            cam.transform.SetPositionAndRotation(eye, s.rot);
            hasPrev = false;
            wantFov = s.boosting ? 80f : 72f;
        }
        else
        {
            if (!hasPrev) { smoothRot = s.rot; smoothPos = s.pos; hasPrev = true; }
            smoothRot = Quaternion.Slerp(smoothRot, s.rot, 1f - Mathf.Exp(-9f * dt));
            float spd = Mathf.Clamp01(s.speed / Mathf.Max(1f, s.spec.boostSpeed));
            float back = s.spec.length * 1.9f + 6f + spd * s.spec.length * 0.6f;
            float up = s.spec.length * 0.42f + 1.5f;
            Vector3 p = s.pos - smoothRot * Vector3.forward * back + smoothRot * Vector3.up * up;
            // Look a little ahead of the craft so the reticle sits above it.
            Vector3 look = s.pos + s.Fwd * 60f + smoothRot * Vector3.up * (up * 0.6f);
            cam.transform.SetPositionAndRotation(p, Quaternion.LookRotation(look - p, smoothRot * Vector3.up));
            wantFov = s.boosting ? 84f : 70f + spd * 6f;
        }
        fov = Mathf.Lerp(fov, wantFov, 1f - Mathf.Exp(-4f * dt));
        cam.fieldOfView = fov;
        Pos = cam.transform.position;
    }

    /// Mouse look for the command view.
    public static void Orbit(Vector2 mouse, float wheel)
    {
        OrbitYaw += mouse.x * 2.4f;
        OrbitPitch = Mathf.Clamp(OrbitPitch - mouse.y * 2f, -70f, 80f);
        if (Mathf.Abs(wheel) > 0.01f) OrbitDist *= Mathf.Pow(0.88f, wheel);
    }
}
