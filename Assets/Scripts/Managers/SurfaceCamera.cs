using UnityEngine;

/// SURFACE VIEW CAMERA (2026-12-17, docs/sphere-surface-spec.md §4, stage 5).
///
/// Zooming in on a world no longer opens a full-screen 2D map. The camera flies down onto the
/// globe itself and stays in world space. While it is down there it is held in the WORLD'S OWN
/// FRAME: a look-point on the sphere (a body-local direction), a heading, and an altitude in
/// planet radii. So the surface stays still under the player while the world spins and orbits. The
/// sun moves across the sky instead (the day passes), and nothing needs freezing.
///
///   - Wheel: altitude, eased in log space, toward the cursor's point on the ground.
///   - WASD / arrows: pan across the surface; speed scales with altitude (slow when close).
///     Shift doubles it.
///   - Middle drag: turn (x) and tilt (y). Q / E turn too.
///   - Tilt follows altitude: straight down from high up, leaning toward the horizon close in.
///   - Scroll out past ExitAltitude (or the "Back to orbit" button, or Esc with nothing held): the
///     camera glides back to the standard pitch over the world and hands back to CameraController's
///     local-gravity ride. No cut, no snap.
///
/// Owns the camera outright while active, the same contract FreeFlyCamera and GenesisCamera use:
/// CameraController.Update/LateUpdate stand down while SurfaceCamera.Active.
[DefaultExecutionOrder(100)]
public class SurfaceCamera : MonoBehaviour
{
    public static SurfaceCamera Instance { get; private set; }
    /// True from the moment the dive starts until the hand-back to the orbit camera is complete.
    public static bool Active { get; private set; }
    public static CelestialBody Body { get; private set; }
    /// True once the dive has landed (the surface tools may act).
    public static bool Landed => Active && Instance != null && Instance.phase == Phase.Surface;

    /// Altitude (planet radii above the ground) at which a scroll out hands back to orbit.
    public const float ExitAltitude = 2.6f;
    /// Where a dive settles.
    public const float LandAltitude = 0.55f;
    const float GlideSeconds = 0.9f;
    const float ExitGlideSeconds = 0.6f;
    const float WheelStep = 0.16f;       // log-altitude per notch
    const float EaseRate = 9f;
    const float PanSpeed = 0.9f;         // ground speed in altitudes per second
    const float TurnSpeed = 80f;         // deg/s for Q/E
    const float MaxTilt = 58f;

    enum Phase { Off, Gliding, Surface, Leaving }
    Phase phase = Phase.Off;

    Camera cam;
    Vector3 look = Vector3.forward;      // body-local unit direction of the look point
    float heading;                       // degrees, 0 = north
    float alt = 1f, targetAlt = 1f;      // planet radii
    float tiltBias;                      // player tilt offset (middle drag), degrees
    float glideT;
    Vector3 glideFromPos; Quaternion glideFromRot;
    Vector3 dragLast; bool dragging;
    float savedNear, savedFar;
    float savedReveal = 1f;
    Material cloudMat; float cloudAlpha = 1f;

    public static void EnsureExists()
    {
        if (Instance != null) return;
        var cc = CameraController.Instance;
        var host = cc != null ? cc.gameObject : (Camera.main != null ? Camera.main.gameObject : null);
        if (host == null) return;
        Instance = host.GetComponent<SurfaceCamera>();
        if (Instance == null) Instance = host.AddComponent<SurfaceCamera>();
    }

    void Awake() { Instance = this; cam = GetComponent<Camera>(); }

    /// Can this world be landed on? Anything with a surface grid and a globe.
    public static bool CanLand(CelestialBody b)
        => b != null && b.surface != null && b.visualObject != null && GlobeSurface.Of(b) != null;

    /// Dive onto `b`. `towards` (optional, world space) picks where on the globe to land; otherwise the
    /// point facing the camera.
    public static bool Enter(CelestialBody b, Vector3? towards = null)
    {
        if (!CanLand(b)) return false;
        EnsureExists();
        if (Instance == null) return false;
        Instance.Begin(b, towards);
        return true;
    }

    /// Glide back out to the orbit camera.
    public static void Exit()
    {
        if (Instance != null && Active && Instance.phase != Phase.Leaving) Instance.BeginLeave();
    }

    void Begin(CelestialBody b, Vector3? towards)
    {
        if (cam == null) cam = GetComponent<Camera>();
        var t = b.visualObject.transform;
        bool already = Active && Body == b;
        // HOP: already on one surface and going straight to another (moon <-> planet button). The orbit
        // camera's clip planes and reveal alpha were saved when we first landed; keep them, and hand the
        // old world's clouds back before taking the new one's.
        bool hop = Active && Body != null && Body != b;
        if (hop) { SetCloudFade(1f); cloudMat = null; if (GlobeSurface.GridForcedOn == Body) GlobeSurface.GridForcedOn = null; }
        Body = b;
        Active = true;
        if (!already)
        {
            if (!hop) { savedNear = cam.nearClipPlane; savedFar = cam.farClipPlane; }
            Vector3 from = towards ?? cam.transform.position;
            look = t.InverseTransformPoint(from).normalized;
            if (look.sqrMagnitude < 0.5f) look = Vector3.forward;
            look = ClampLat(look);
            float R = Radius();
            alt = Mathf.Clamp((Vector3.Distance(cam.transform.position, t.position) - R) / Mathf.Max(R, 1e-5f), 0.3f, ExitAltitude * 0.95f);
            heading = 0f;
            tiltBias = 0f;
        }
        if (!already)
        {
            if (!hop) savedReveal = OrbitController.RevealAlpha;
            var clouds = t.Find("Clouds");
            var cloudRend = clouds != null ? clouds.GetComponent<Renderer>() : null;
            cloudMat = cloudRend != null ? cloudRend.material : null;
            cloudAlpha = cloudMat != null ? cloudMat.color.a : 1f;
        }
        targetAlt = LandAltitude;
        glideFromPos = cam.transform.position;
        glideFromRot = cam.transform.rotation;
        glideT = 0f;
        phase = Phase.Gliding;
        GlobeSurface.GridForcedOn = b;
        SurfaceToolsUI.Show(b);
    }

    void BeginLeave()
    {
        phase = Phase.Leaving;
        glideT = 0f;
        glideFromPos = cam.transform.position;
        glideFromRot = cam.transform.rotation;
        SurfaceToolsUI.Hide();
        if (GlobeSurface.GridForcedOn == Body) GlobeSurface.GridForcedOn = null;
    }

    void Finish()
    {
        var b = Body;
        OrbitController.SetRevealAlpha(savedReveal);
        SetCloudFade(1f);
        cloudMat = null;
        phase = Phase.Off;
        Active = false;
        Body = null;
        if (cam != null) { cam.nearClipPlane = savedNear > 0f ? savedNear : 0.01f; cam.farClipPlane = Mathf.Max(savedFar, 1000f); }
        var cc = CameraController.Instance;
        if (cc != null)
        {
            cc.SyncToCurrentPose();
            if (b != null) cc.FlyIntoLocalGravity(b);
        }
    }

    float Radius() => Body != null && Body.visualObject != null ? Body.visualObject.transform.lossyScale.x * 0.5f : 1f;

    static Vector3 ClampLat(Vector3 d)
    {
        // Keep the look point off the exact poles, where "north" stops meaning anything.
        const float maxY = 0.9986f;   // ~87 degrees
        if (Mathf.Abs(d.y) > maxY)
        {
            Vector2 flat = new Vector2(d.x, d.z);
            if (flat.sqrMagnitude < 1e-8f) flat = new Vector2(1f, 0f);
            flat = flat.normalized * Mathf.Sqrt(1f - maxY * maxY);
            d = new Vector3(flat.x, Mathf.Sign(d.y) * maxY, flat.y);
        }
        return d.normalized;
    }

    void Basis(out Vector3 up, out Vector3 north, out Vector3 east)
    {
        up = look;
        east = Vector3.Cross(up, Vector3.up);
        if (east.sqrMagnitude < 1e-8f) east = Vector3.right;
        east.Normalize();
        north = Vector3.Cross(east, up).normalized;
    }

    /// Lean toward the horizon as the camera comes down: 0 at 1.2 radii and above, MaxTilt at the floor.
    float Tilt()
    {
        float floor = MinAltitude();
        float k = Mathf.InverseLerp(Mathf.Log(1.2f), Mathf.Log(floor), Mathf.Log(Mathf.Max(alt, 1e-4f)));
        return Mathf.Clamp(Mathf.SmoothStep(0f, MaxTilt, k) + tiltBias, 0f, 70f);
    }

    /// The lowest the camera goes: about two cells above the ground.
    float MinAltitude()
    {
        // One cell's angle (radians, = radius fraction): 2 pi / W on lat/long, (pi / 2) / N on a cube.
        float cell = Body != null && Body.surface != null ? 1f / SphereGrid.CellsPerRadian(Body.surface) : 2f * Mathf.PI / 64f;
        return Mathf.Clamp(cell * 1.6f, 0.012f, 0.25f);
    }

    /// The camera pose for the current state, in world space.
    void Pose(out Vector3 pos, out Quaternion rot)
    {
        var t = Body.visualObject.transform;
        Basis(out var up, out var north, out var east);
        float h = heading * Mathf.Deg2Rad;
        Vector3 fwdT = north * Mathf.Cos(h) + east * Mathf.Sin(h);
        float tilt = Tilt() * Mathf.Deg2Rad;
        Vector3 offset = (up * Mathf.Cos(tilt) - fwdT * Mathf.Sin(tilt)) * alt;   // in radii
        Vector3 pLocal = up + offset;                                            // unit-radius sphere
        // TransformPoint works on the radius-0.5 mesh space: halve.
        pos = t.TransformPoint(pLocal * 0.5f);
        Vector3 target = t.TransformPoint(up * 0.5f);
        Vector3 upHint = t.TransformDirection(fwdT * Mathf.Cos(tilt) + up * Mathf.Sin(tilt));
        Vector3 f = target - pos;
        rot = f.sqrMagnitude > 1e-12f ? Quaternion.LookRotation(f, upHint) : cam.transform.rotation;
    }

    void LateUpdate()
    {
        if (!Active) return;
        if (Body == null || Body.visualObject == null) { Active = false; phase = Phase.Off; SurfaceToolsUI.Hide(); return; }
        float dt = Time.unscaledDeltaTime;

        if (phase == Phase.Surface || phase == Phase.Gliding) HandleInput(dt);

        // Ease the altitude in log space.
        float la = Mathf.Log(alt), lt = Mathf.Log(Mathf.Max(targetAlt, 1e-4f));
        alt = Mathf.Exp(Mathf.Lerp(la, lt, 1f - Mathf.Exp(-EaseRate * dt)));

        Pose(out var pos, out var rot);
        float R = Radius();
        cam.nearClipPlane = Mathf.Clamp(alt * R * 0.02f, 0.0002f, 0.5f);
        cam.farClipPlane = Mathf.Max(savedFar, 5000f);

        // The orbit lines would cross the sky and the ground: faded out while down here. Clouds thin out
        // as the camera descends through them, so the ground stays readable.
        SetCloudFade(Mathf.InverseLerp(0.12f, 0.5f, alt));

        switch (phase)
        {
            case Phase.Gliding:
                glideT += dt / GlideSeconds;
                float s = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(glideT));
                OrbitController.SetRevealAlpha(Mathf.Lerp(savedReveal, 0f, s));
                cam.transform.SetPositionAndRotation(Vector3.Lerp(glideFromPos, pos, s), Quaternion.Slerp(glideFromRot, rot, s));
                if (glideT >= 1f) phase = Phase.Surface;
                break;
            case Phase.Surface:
                cam.transform.SetPositionAndRotation(pos, rot);
                break;
            case Phase.Leaving:
                glideT += dt / ExitGlideSeconds;
                ExitPose(out var ep, out var er);
                float e = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(glideT));
                OrbitController.SetRevealAlpha(Mathf.Lerp(0f, savedReveal, e));
                cam.transform.SetPositionAndRotation(Vector3.Lerp(glideFromPos, ep, e), Quaternion.Slerp(glideFromRot, er, e));
                if (glideT >= 1f) Finish();
                break;
        }
    }

    void SetCloudFade(float k)
    {
        if (cloudMat == null) return;
        var c = cloudMat.color; c.a = cloudAlpha * Mathf.Clamp01(k); cloudMat.color = c;
    }

    /// The orbit camera's own framing over this world: its fixed pitch and current yaw.
    void ExitPose(out Vector3 pos, out Quaternion rot)
    {
        var cc = CameraController.Instance;
        float yaw = cc != null ? cc.Yaw : 0f;
        rot = Quaternion.Euler(CameraController.Pitch, yaw, 0f);
        float R = Radius();
        float h = R * 2f * 3.2f;   // height above the world's plane: the world well framed
        Vector3 c = Body.visualObject.transform.position;
        pos = c - rot * Vector3.forward * (h / Mathf.Sin(CameraController.Pitch * Mathf.Deg2Rad));
    }

    void HandleInput(float dt)
    {
        bool typing = UIFactory.IsTypingInField();
        bool overUI = UIScroll.PointerOverWindow() || SurfaceToolsUI.PointerOverPanel();

        // ---- zoom ----
        float scroll = overUI ? 0f : Input.mouseScrollDelta.y;
        if (Mathf.Abs(scroll) > 0.01f)
        {
            float before = targetAlt;
            targetAlt = Mathf.Exp(Mathf.Log(targetAlt) - scroll * WheelStep);
            float floor = MinAltitude();
            if (targetAlt < floor) targetAlt = floor;
            if (scroll < 0f && targetAlt >= ExitAltitude) { BeginLeave(); return; }
            // Toward the cursor while zooming IN: slide the look point a share of the way to the ground
            // under the cursor, so you land where you are pointing.
            if (scroll > 0f && targetAlt < before && cam != null)
            {
                var ray = cam.ScreenPointToRay(Input.mousePosition);
                var t = Body.visualObject.transform;
                if (GlobeSurface.RaySphere(ray, t.position, Radius(), out float hit))
                {
                    Vector3 d = t.InverseTransformPoint(ray.GetPoint(hit)).normalized;
                    float share = 1f - targetAlt / before;
                    look = ClampLat(Vector3.Slerp(look, d, share * 0.85f));
                }
            }
        }

        if (typing) return;

        // ---- pan ----
        Vector2 move = Vector2.zero;
        if (Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow)) move.y += 1f;
        if (Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow)) move.y -= 1f;
        if (Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow)) move.x += 1f;
        if (Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow)) move.x -= 1f;
        if (move.sqrMagnitude > 0f)
        {
            move.Normalize();
            bool fast = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            float ang = PanSpeed * alt * (fast ? 2f : 1f) * dt;   // radians: altitude-scaled ground speed
            Basis(out var up, out var north, out var east);
            float h = heading * Mathf.Deg2Rad;
            Vector3 fwdT = north * Mathf.Cos(h) + east * Mathf.Sin(h);
            Vector3 rightT = Vector3.Cross(up, fwdT);
            Vector3 dir = (fwdT * move.y + rightT * move.x).normalized;
            look = ClampLat(look * Mathf.Cos(ang) + dir * Mathf.Sin(ang));
        }

        // ---- turn / tilt ----
        if (Input.GetKey(KeyCode.Q)) heading -= TurnSpeed * dt;
        if (Input.GetKey(KeyCode.E)) heading += TurnSpeed * dt;
        if (Input.GetMouseButtonDown(2) && !overUI) { dragging = true; dragLast = Input.mousePosition; }
        if (Input.GetMouseButtonUp(2)) dragging = false;
        if (dragging)
        {
            Vector3 d = Input.mousePosition - dragLast;
            dragLast = Input.mousePosition;
            heading += d.x * 0.25f;
            tiltBias = Mathf.Clamp(tiltBias - d.y * 0.15f, -40f, 20f);
        }
        heading = Mathf.Repeat(heading, 360f);

        // Home: face north again.
        if (Input.GetKeyDown(KeyCode.N)) { heading = 0f; tiltBias = 0f; }
    }

    /// The point under the screen centre, body-local (for the UI's coordinates readout).
    public static Vector3 LookDir => Instance != null ? Instance.look : Vector3.forward;
    public static float Altitude => Instance != null ? Instance.alt : 0f;
}
