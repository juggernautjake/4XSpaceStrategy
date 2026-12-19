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
///   - WASD / arrows (and the screen edge, if set): pan across the surface with momentum; speed scales
///     with altitude (slow when close) and eases off toward the poles. Shift doubles it.
///   - Right drag: grab the ground and drag it. Double-click a cell: glide the view there.
///   - Middle drag: turn (x) and tilt (y). Q / E turn too (eased). N: swing back to north.
///   (All of it: docs/camera.md, "Surface view".)
///   - Tilt follows altitude: straight down from high up, leaning toward the horizon close in.
///   - ` (back quote): cycle the globe's grid type for comparison (SurfaceGridPreview; visual only).
///     Ctrl + `: render origin on / off (RenderOrigin, for A/B checks of the jitter fix).
///   - Scroll out past ExitAltitude (or the "Back to orbit" button, or Esc with nothing held): the
///     camera glides back to the standard pitch over the world and hands back to CameraController's
///     local-gravity ride. No cut, no snap.
///
/// STABILITY (2026-12-18, Raptok's jitter report; docs/surface-view.md "Precision"):
///   - The pose is computed in the world's own frame (LocalPose: small numbers, body-local) and kept as
///     an offset from the world's centre (camRel, camRot). The camera transform in TRUE space is only
///     an approximation for game code; the frame that is DRAWN places the camera from camRel around the
///     world's render position (RenderOrigin.cs), so planet, buildings and camera share one precise frame.
///   - Picking (PickCell) casts the mouse ray in the same body-local frame, from the pose that was last
///     drawn, so the cell under a still mouse never changes, and keeps the previous cell until the
///     cursor is clearly past its edge (PickHysteresis).
///   - The dive and the climb out are blended RELATIVE TO THE WORLD (direction slerp + log distance), so a
///     world orbiting fast at high game speed does not drag the glide behind it.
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
    const float GlideSeconds = 1.1f;
    const float ExitGlideSeconds = 0.8f;
    const float WheelStep = 0.16f;       // log-altitude per notch
    const float EaseRate = 9f;
    const float PanSpeed = 0.9f;         // ground speed in altitudes per second
    const float TurnSpeed = 80f;         // deg/s for Q/E
    const float MaxTilt = 58f;
    /// How far (in cells) past its edge the cursor must go before the hovered cell changes.
    const float PickHysteresis = 0.12f;

    enum Phase { Off, Gliding, Surface, Leaving }
    Phase phase = Phase.Off;

    Camera cam;
    Vector3 look = Vector3.forward;      // body-local unit direction of the look point
    float heading;                       // degrees, 0 = north
    float alt = 1f, targetAlt = 1f;      // planet radii
    float tiltBias;                      // player tilt offset (middle drag), degrees
    float glideT;
    // Glide start, relative to the world's centre (world orientation), and the dive's own path.
    Vector3 glideFromRel; Quaternion glideFromRot;
    float glideAlt0 = 1f;
    Vector3 lookFrom = Vector3.forward, lookTo = Vector3.forward;
    Vector3 dragLast; bool dragging;
    float savedNear, savedFar;
    float savedReveal = 1f;
    Material cloudMat; float cloudAlpha = 1f;
    bool viewSystemOnExit;

    // The pose last placed: camera - world centre (world orientation) and rotation, for the render frame;
    // and the same pose in the globe's mesh space (radius 0.5) for picking.
    Vector3 camRel; Quaternion camRot = Quaternion.identity; bool haveRel;
    Vector3 posL; Quaternion rotL = Quaternion.identity; bool haveLocal;

    // Picking hysteresis.
    Vector2Int lastPick; bool havePick; CelestialBody pickBody;

    // A short notice line (grid type, render origin) and the choose-world card's screen area.
    string notice; float noticeUntil;
    Rect cardRect, noticeRect;

    public static void EnsureExists()
    {
        if (Instance != null) return;
        var cc = CameraController.Instance;
        var host = cc != null ? cc.gameObject : (Camera.main != null ? Camera.main.gameObject : null);
        if (host == null) return;
        Instance = host.GetComponent<SurfaceCamera>();
        if (Instance == null) Instance = host.AddComponent<SurfaceCamera>();
        RenderOrigin.EnsureOn(host);
    }

    void Awake() { Instance = this; cam = GetComponent<Camera>(); RenderOrigin.EnsureOn(gameObject); }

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
        if (hop)
        {
            SetCloudFade(1f); cloudMat = null;
            if (GlobeSurface.GridForcedOn == Body) GlobeSurface.GridForcedOn = null;
            SurfaceGridPreview.End();
        }
        Body = b;
        Active = true;
        havePick = false;
        panVel = Vector2.zero; turnVel = 0f;
        lookGlide = northGlide = grabbing = dragging = false;
        dbl.Reset();
        Vector3 rel = cam.transform.position - t.position;
        if (!already)
        {
            if (!hop) { savedNear = cam.nearClipPlane; savedFar = cam.farClipPlane; }
            viewSystemOnExit = false;
            float R = Radius();
            // START WHERE THE CAMERA IS (2026-12-18, "zooming in on planets is not smooth"). The point under
            // the camera, its height and its screen-up heading are read from the orbit camera's own pose,
            // so the dive's first frame IS the last orbit frame, and the glide only has to bring it down.
            Vector3 dirL = t.InverseTransformDirection(rel);
            look = dirL.sqrMagnitude > 1e-12f ? ClampLat(dirL.normalized) : Vector3.forward;
            alt = Mathf.Clamp(rel.magnitude / Mathf.Max(R, 1e-5f) - 1f, MinAltitude(), 60f);
            Basis(out _, out var north, out var east);
            Vector3 upL = t.InverseTransformDirection(cam.transform.up);
            heading = Mathf.Repeat(Mathf.Atan2(Vector3.Dot(upL, east), Vector3.Dot(upL, north)) * Mathf.Rad2Deg, 360f);
            tiltBias = 0f;
            lookFrom = look;
            lookTo = look;
            if (towards.HasValue)
            {
                Vector3 d = t.InverseTransformPoint(towards.Value);
                if (d.sqrMagnitude > 1e-12f) lookTo = ClampLat(d.normalized);
            }
            if (!hop) savedReveal = OrbitController.RevealAlpha;
            var clouds = t.Find("Clouds");
            var cloudRend = clouds != null ? clouds.GetComponent<Renderer>() : null;
            cloudMat = cloudRend != null ? cloudRend.material : null;
            cloudAlpha = cloudMat != null ? cloudMat.color.a : 1f;
        }
        else
        {
            lookFrom = lookTo = look;
        }
        glideAlt0 = alt;
        targetAlt = LandAltitude;
        glideFromRel = rel;
        glideFromRot = cam.transform.rotation;
        glideT = 0f;
        phase = Phase.Gliding;
        haveLocal = false;
        GlobeSurface.GridForcedOn = b;
        SurfaceToolsUI.Show(b);
    }

    void BeginLeave()
    {
        phase = Phase.Leaving;
        glideT = 0f;
        haveLocal = false;
        havePick = false;
        if (Body != null && Body.visualObject != null)
            glideFromRel = cam.transform.position - Body.visualObject.transform.position;
        glideFromRot = cam.transform.rotation;
        // Leave facing the way the player was facing: the orbit camera's yaw from the surface heading
        // (forward + up both lean toward where the screen's top points, at any tilt).
        var cc = CameraController.Instance;
        if (cc != null)
        {
            Vector3 f = cam.transform.forward + cam.transform.up;
            f.y = 0f;
            if (f.sqrMagnitude > 1e-4f) cc.Yaw = Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg;
        }
        SurfaceToolsUI.Hide();
        SurfaceGridPreview.End();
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
        haveRel = haveLocal = havePick = false;
        SurfaceGridPreview.End();
        if (cam != null) { cam.nearClipPlane = savedNear > 0f ? savedNear : 0.01f; cam.farClipPlane = Mathf.Max(savedFar, 1000f); }
        var cc = CameraController.Instance;
        if (cc != null)
        {
            cc.SyncToCurrentPose();
            if (viewSystemOnExit) { viewSystemOnExit = false; cc.ViewSystem(); }
            else if (b != null) cc.FlyIntoLocalGravity(b);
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

    /// The camera pose for the current state in the globe's MESH space (radius 0.5, the world's own
    /// rotation): the numbers stay small whatever the world's place in the galaxy.
    void LocalPose(out Vector3 p, out Quaternion r)
    {
        Basis(out var up, out var north, out var east);
        float h = heading * Mathf.Deg2Rad;
        Vector3 fwdT = north * Mathf.Cos(h) + east * Mathf.Sin(h);
        float tilt = Tilt() * Mathf.Deg2Rad;
        Vector3 offset = (up * Mathf.Cos(tilt) - fwdT * Mathf.Sin(tilt)) * alt;   // in radii
        p = (up + offset) * 0.5f;                                                // mesh space: halve
        Vector3 target = up * 0.5f;
        Vector3 upHint = fwdT * Mathf.Cos(tilt) + up * Mathf.Sin(tilt);
        Vector3 f = target - p;
        r = f.sqrMagnitude > 1e-12f ? Quaternion.LookRotation(f, upHint) : rotL;
    }

    /// Mesh-space pose -> offset from the world's centre (world orientation) and world rotation.
    void ToRelative(Transform t, Vector3 p, Quaternion r, out Vector3 rel, out Quaternion rot)
    {
        rel = t.rotation * (p * t.lossyScale.x);
        rot = t.rotation * r;
    }

    /// From a to b (offsets from the world's centre) along an arc: direction slerped, distance eased in
    /// log space. A straight lerp would cut toward the ground and crawl at the far end.
    static Vector3 ArcLerp(Vector3 a, Vector3 b, float s)
    {
        float da = a.magnitude, db = b.magnitude;
        if (da < 1e-7f || db < 1e-7f) return Vector3.Lerp(a, b, s);
        Vector3 dir = Vector3.Slerp(a / da, b / db, s);
        return dir * Mathf.Exp(Mathf.Lerp(Mathf.Log(da), Mathf.Log(db), s));
    }

    /// For RenderOrigin: the camera's offset from the focused world's centre and its rotation, as last
    /// placed. The render puts the camera at (world's render position + rel).
    public bool RenderRelative(out Vector3 rel, out Quaternion rot)
    {
        rel = camRel; rot = camRot;
        return Active && haveRel;
    }

    void LateUpdate()
    {
        if (!Active) return;
        if (Body == null || Body.visualObject == null) { Active = false; phase = Phase.Off; haveRel = haveLocal = false; SurfaceToolsUI.Hide(); SurfaceGridPreview.End(); return; }
        float dt = Time.unscaledDeltaTime;
        var t = Body.visualObject.transform;

        if (phase == Phase.Surface || phase == Phase.Gliding) HandleInput(dt);
        if (!Active || phase == Phase.Off) return;
        float R = Radius();

        switch (phase)
        {
            case Phase.Gliding:
            {
                // One eased glide: altitude in log space, the look point slid to where the cursor was, the
                // pose blended from the orbit camera's along an arc round the world.
                glideT += dt / GlideSeconds;
                float s = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(glideT));
                alt = Mathf.Exp(Mathf.Lerp(Mathf.Log(glideAlt0), Mathf.Log(LandAltitude), s));
                look = ClampLat(Vector3.Slerp(lookFrom, lookTo, s));
                LocalPose(out posL, out rotL);
                ToRelative(t, posL, rotL, out var pr, out var rr);
                camRel = ArcLerp(glideFromRel, pr, s);
                camRot = Quaternion.Slerp(glideFromRot, rr, s);
                OrbitController.SetRevealAlpha(Mathf.Lerp(savedReveal, 0f, s));
                if (glideT >= 1f) { phase = Phase.Surface; OrbitController.SetRevealAlpha(0f); }
                break;
            }
            case Phase.Surface:
            {
                // Ease the altitude in log space.
                float la = Mathf.Log(alt), lt = Mathf.Log(Mathf.Max(targetAlt, 1e-4f));
                alt = Mathf.Exp(Mathf.Lerp(la, lt, 1f - Mathf.Exp(-EaseRate * dt)));
                LocalPose(out posL, out rotL);
                // TERRAIN RELIEF (2026-12-19, GlobeRelief): never inside a hill. If the ground under the camera
                // (mesh units, GlobeSurface.GroundRise) comes within a quarter cell, climb along the view line.
                if (Body.surface != null)
                {
                    float cellMesh = 0.5f / SphereGrid.CellsPerRadian(Body.surface);
                    float clear = 0.5f + GlobeSurface.GroundRise(Body, posL) + 0.25f * cellMesh;
                    float have = posL.magnitude;
                    if (have < clear)
                    {
                        alt += (clear - have) * 2f / Mathf.Max(0.3f, Mathf.Cos(Tilt() * Mathf.Deg2Rad));
                        targetAlt = Mathf.Max(targetAlt, alt);
                        LocalPose(out posL, out rotL);
                    }
                }
                ToRelative(t, posL, rotL, out camRel, out camRot);
                haveLocal = true;
                break;
            }
            case Phase.Leaving:
            {
                glideT += dt / ExitGlideSeconds;
                ExitRelative(out var er, out var erot);
                float e = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(glideT));
                OrbitController.SetRevealAlpha(Mathf.Lerp(0f, savedReveal, e));
                camRel = ArcLerp(glideFromRel, er, e);
                camRot = Quaternion.Slerp(glideFromRot, erot, e);
                break;
            }
        }
        haveRel = true;

        // True-space placement, for everything that reads the camera between renders (LOD, audio, labels).
        // The drawn frame re-places it precisely (RenderOrigin).
        cam.transform.SetPositionAndRotation(t.position + camRel, camRot);

        float above = Mathf.Max(camRel.magnitude - R, 1e-5f);
        cam.nearClipPlane = Mathf.Clamp(above * 0.02f, 0.0002f, 0.5f);
        cam.farClipPlane = Mathf.Max(savedFar, 5000f);

        // The orbit lines would cross the sky and the ground: faded out while down here. Clouds thin out
        // as the camera descends through them, so the ground stays readable.
        SetCloudFade(Mathf.InverseLerp(0.12f, 0.5f, above / Mathf.Max(R, 1e-5f)));

        if (phase == Phase.Leaving && glideT >= 1f) Finish();
    }

    void SetCloudFade(float k)
    {
        if (cloudMat == null) return;
        var c = cloudMat.color; c.a = cloudAlpha * Mathf.Clamp01(k); cloudMat.color = c;
    }

    /// The orbit camera's own framing over this world: its fixed pitch and current yaw, as an offset from
    /// the world's centre.
    void ExitRelative(out Vector3 rel, out Quaternion rot)
    {
        var cc = CameraController.Instance;
        float yaw = cc != null ? cc.Yaw : 0f;
        rot = Quaternion.Euler(CameraController.Pitch, yaw, 0f);
        float R = Radius();
        float h = R * 2f * 3.2f;   // height above the world's plane: the world well framed
        rel = -(rot * Vector3.forward) * (h / Mathf.Sin(CameraController.Pitch * Mathf.Deg2Rad));
    }

    // ---- Eased input (2026-12-18, docs/camera.md "Surface view") ----------------------------------------
    // WASD has momentum (ramps up ~0.1 s, coasts out ~0.15 s), Q / E turn the same way, right-drag grabs
    // the ground, a double-click glides the view to that spot, N swings back to north. Every ease is
    // exponential on unscaled time, so it feels the same at any game speed and frame rate.
    Vector2 panVel;          // x = right, y = forward, in altitudes per second
    float turnVel;           // degrees per second
    bool grabbing; Vector2 grabLast;
    DoubleClick dbl;
    bool lookGlide; Vector3 lookGlideTo;
    bool northGlide;
    const float PanAccelRate = 14f, PanStopRate = 10f;
    const float TurnAccelRate = 16f, TurnStopRate = 12f;
    const float LookGlideRate = 6f, NorthGlideRate = 7f;
    /// Panning toward a pole slows from SoftPoleDeg and stops at ClampLat's ~87 degrees, so the edge is
    /// reached gently instead of hitting a wall (and the north / east frame, which turns quickly that close
    /// to the pole, is never driven hard).
    const float SoftPoleDeg = 78f, HardPoleDeg = 87f;

    void HandleInput(float dt)
    {
        bool typing = UIFactory.IsTypingInField();
        bool overUI = UIScroll.PointerOverWindow() || SurfaceToolsUI.PointerOverPanel() || OverOwnGui(Input.mousePosition);
        bool gliding = phase == Phase.Gliding;

        // ---- zoom ----
        float scroll = overUI ? 0f : Input.mouseScrollDelta.y;
        if (Mathf.Abs(scroll) > 0.01f)
        {
            float before = targetAlt;
            targetAlt = Mathf.Exp(Mathf.Log(targetAlt) - scroll * WheelStep * CameraPrefs.ZoomSpeed);
            float floor = MinAltitude();
            if (targetAlt < floor) targetAlt = floor;
            if (scroll < 0f && targetAlt >= ExitAltitude) { BeginLeave(); return; }
            // Toward the cursor while zooming IN: slide the look point a share of the way to the ground
            // under the cursor, so you land where you are pointing. (Not mid-dive: the dive already heads
            // for the cursor's point, and the extra notches just set where it settles.)
            if (!gliding && scroll > 0f && targetAlt < before && PickLocal(Input.mousePosition, out Vector3 hitL))
            {
                float share = 1f - targetAlt / before;
                look = ClampLat(Vector3.Slerp(look, hitL.normalized, share * 0.85f));
                lookGlide = false;
            }
        }

        if (typing) { panVel = Vector2.zero; turnVel = 0f; grabbing = false; return; }

        // ---- grid type (`) / render origin (Ctrl + `) ----
        if (Input.GetKeyDown(KeyCode.BackQuote))
        {
            if (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl))
            {
                RenderOrigin.Enabled = !RenderOrigin.Enabled;
                Notice(RenderOrigin.Enabled ? "Render origin ON (precise surface view)" : "Render origin OFF (old behaviour, for comparison)");
            }
            else
            {
                Notice(SurfaceGridPreview.Cycle(Body));
                havePick = false;
            }
        }

        if (gliding) return;
        bool fast = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
        bool mod = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)
                || Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);

        // ---- grab-pan (right-drag): the ground point under the cursor stays under it ----
        // Incremental: last and current cursor positions are cast onto the globe from the SAME pose (the
        // one on screen), and the look point turns by the rotation between the two hits. The drag starts
        // from the press position, so the RightDrag threshold costs no jump.
        if (RightDrag.Dragging && !RightDrag.StartedOverUI)
        {
            if (!grabbing) { grabbing = true; grabLast = RightDrag.StartPos; lookGlide = false; panVel = Vector2.zero; }
            Vector2 m = Input.mousePosition;
            if ((m - grabLast).sqrMagnitude > 0.0001f)
            {
                if (PickLocal(grabLast, out Vector3 a) && PickLocal(m, out Vector3 b))
                {
                    Quaternion q = Quaternion.FromToRotation(b.normalized, a.normalized);
                    if (CameraPrefs.InvertDrag) q = Quaternion.Inverse(q);
                    look = ClampLat(q * look);
                }
                grabLast = m;
            }
        }
        else grabbing = false;

        // ---- pan (WASD / arrows / screen edge), with momentum ----
        Vector2 move = Vector2.zero;
        if (!mod)
        {
            if (Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow)) move.y += 1f;
            if (Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow)) move.y -= 1f;
            if (Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow)) move.x += 1f;
            if (Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow)) move.x -= 1f;
        }
        if (!grabbing && !dragging && !SurfaceToolsUI.PointerOverPanel()) move += CameraPrefs.EdgePanInput();
        move = Vector2.ClampMagnitude(move, 1f);
        if (move.sqrMagnitude > 0f) lookGlide = false;
        Vector2 wantPan = move * (PanSpeed * CameraPrefs.PanSpeed * (fast ? 2f : 1f));
        panVel = Vector2.Lerp(panVel, wantPan, 1f - Mathf.Exp(-(move.sqrMagnitude > 0f ? PanAccelRate : PanStopRate) * dt));
        if (move.sqrMagnitude == 0f && panVel.sqrMagnitude < 1e-6f) panVel = Vector2.zero;
        if (panVel.sqrMagnitude > 0f)
        {
            Basis(out var up, out var north, out var east);
            float h = heading * Mathf.Deg2Rad;
            Vector3 fwdT = north * Mathf.Cos(h) + east * Mathf.Sin(h);
            Vector3 rightT = Vector3.Cross(up, fwdT);
            Vector3 dir = fwdT * panVel.y + rightT * panVel.x;   // altitudes per second, on the ground
            // Ease off toward the nearer pole (see SoftPoleDeg).
            float lat = Mathf.Asin(Mathf.Clamp(look.y, -1f, 1f)) * Mathf.Rad2Deg;
            float pole = Vector3.Dot(dir, north) * Mathf.Sign(look.y);
            if (pole > 0f && Mathf.Abs(lat) > SoftPoleDeg)
            {
                float k = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(SoftPoleDeg, HardPoleDeg, Mathf.Abs(lat)));
                dir -= north * (Vector3.Dot(dir, north) * k);
            }
            float speed = dir.magnitude;
            if (speed > 1e-7f)
            {
                float ang = speed * alt * dt;   // radians: altitude-scaled ground speed
                look = ClampLat(look * Mathf.Cos(ang) + (dir / speed) * Mathf.Sin(ang));
            }
        }

        // ---- turn / tilt: Q / E (eased) and middle-drag (1:1) ----
        float wantTurn = 0f;
        if (!mod)
        {
            if (Input.GetKey(KeyCode.Q)) wantTurn -= 1f;
            if (Input.GetKey(KeyCode.E)) wantTurn += 1f;
        }
        if (wantTurn != 0f) northGlide = false;
        wantTurn *= TurnSpeed * CameraPrefs.PanSpeed * (fast ? 2f : 1f);
        turnVel = Mathf.Lerp(turnVel, wantTurn, 1f - Mathf.Exp(-(wantTurn != 0f ? TurnAccelRate : TurnStopRate) * dt));
        if (wantTurn == 0f && Mathf.Abs(turnVel) < 0.5f) turnVel = 0f;
        heading += turnVel * dt;

        if (Input.GetMouseButtonDown(2) && !overUI) { dragging = true; dragLast = Input.mousePosition; northGlide = false; }
        if (Input.GetMouseButtonUp(2) || !Input.GetMouseButton(2)) dragging = false;
        if (dragging)
        {
            Vector3 d = Input.mousePosition - dragLast;
            dragLast = Input.mousePosition;
            heading += d.x * 0.25f;
            tiltBias = Mathf.Clamp(tiltBias - d.y * 0.15f, -40f, 20f);
        }

        // ---- double-click a cell: glide the view there ----
        if (Input.GetMouseButtonDown(0))
        {
            if (overUI || SurfaceToolsUI.Holding) dbl.Reset();
            else if (dbl.Press(Input.mousePosition) && CameraPrefs.DoubleClickFly && PickLocal(Input.mousePosition, out Vector3 at))
            {
                lookGlideTo = ClampLat(at.normalized);
                lookGlide = true;
            }
        }
        if (lookGlide)
        {
            look = ClampLat(Vector3.Slerp(look, lookGlideTo, 1f - Mathf.Exp(-LookGlideRate * dt)));
            if (Vector3.Angle(look, lookGlideTo) < 0.01f) { look = lookGlideTo; lookGlide = false; }
        }

        // N: swing back to face north (and the default tilt), eased rather than cut.
        if (Input.GetKeyDown(KeyCode.N) && !mod) northGlide = true;
        if (northGlide)
        {
            float k = 1f - Mathf.Exp(-NorthGlideRate * dt);
            float dh = Mathf.DeltaAngle(heading, 0f);
            heading += dh * k;
            tiltBias = Mathf.Lerp(tiltBias, 0f, k);
            if (Mathf.Abs(dh) < 0.05f && Mathf.Abs(tiltBias) < 0.05f) { heading = 0f; tiltBias = 0f; northGlide = false; }
        }
        heading = Mathf.Repeat(heading, 360f);
    }

    // ---- precise picking ------------------------------------------------------------------------

    /// The mouse ray in the globe's mesh space (radius 0.5, centred on 0), from the pose last drawn.
    bool LocalRay(Vector2 screen, out Vector3 origin, out Vector3 dir)
    {
        origin = dir = default;
        if (cam == null || !haveLocal) return false;
        Rect px = cam.pixelRect;
        if (px.width < 1f || px.height < 1f) return false;
        float nx = (screen.x - px.x) / px.width * 2f - 1f;
        float ny = (screen.y - px.y) / px.height * 2f - 1f;
        float ty = Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
        origin = posL;
        dir = (rotL * new Vector3(nx * ty * cam.aspect, ny * ty, 1f)).normalized;
        return true;
    }

    /// The ground point under a screen point, in mesh space.
    bool PickLocal(Vector2 screen, out Vector3 hit)
    {
        hit = default;
        if (!LocalRay(screen, out var o, out var d)) return false;
        // Against the raised relief when it is shown (falls back to the sphere otherwise), so a hill's cell is
        // the one under the cursor rather than the one behind it.
        return GlobeSurface.RayGround(Body, o, d, out hit);
    }

    /// The cell of the focused world under a screen point (Input.mousePosition), worked out in the
    /// world's own frame from the pose on screen: it does not wobble with the world's place in the galaxy,
    /// and a cell keeps the hover until the cursor is PickHysteresis of a cell past its edge. False off
    /// the globe, before landing, over this camera's own on-screen card, and during a grid preview.
    public static bool PickCell(Vector2 screen, out Vector2Int cell)
    {
        cell = default;
        var i = Instance;
        if (i == null || !Landed || Body == null || Body.surface == null) return false;
        if (SurfaceGridPreview.Showing(Body) || i.OverOwnGui(screen)) { i.havePick = false; return false; }
        if (!i.PickLocal(screen, out Vector3 hit)) { i.havePick = false; return false; }
        var s = Body.surface;
        if (i.havePick && i.pickBody == Body && SphereGrid.Valid(s, i.lastPick.x, i.lastPick.y)
            && NearCell(s, SphereGrid.GridPos(s.width, s.height, hit), i.lastPick, PickHysteresis))
        {
            cell = i.lastPick;
            return true;
        }
        cell = SphereGrid.CellAt(s, hit);
        if (!SphereGrid.Valid(s, cell.x, cell.y)) { i.havePick = false; return false; }
        i.lastPick = cell; i.havePick = true; i.pickBody = Body;
        return true;
    }

    /// Is grid point gp (cell units) inside cell c grown by m cells on every side? (Lat/long wraps in x; on
    /// a cube a point on another face lands elsewhere on the atlas and is simply not near.)
    static bool NearCell(PlanetSurface s, Vector2 gp, Vector2Int c, float m)
    {
        float dx = gp.x - c.x, dy = gp.y - c.y;
        if (!SphereGrid.IsCube(s))
        {
            if (dx < -s.width * 0.5f) dx += s.width;
            else if (dx > s.width * 0.5f) dx -= s.width;
        }
        return dx >= -m && dx <= 1f + m && dy >= -m && dy <= 1f + m;
    }

    /// The point under the screen centre, body-local (for the UI's coordinates readout).
    public static Vector3 LookDir => Instance != null ? Instance.look : Vector3.forward;
    public static float Altitude => Instance != null ? Instance.alt : 0f;

    // ---- on-screen notice and the choose-world card -----------------------------------------------

    void Notice(string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        notice = text;
        noticeUntil = Time.unscaledTime + 3.5f;
    }

    /// Is a screen point (Input.mousePosition: y up) over the notice or the card this camera draws?
    bool OverOwnGui(Vector2 screen)
    {
        var g = new Vector2(screen.x, Screen.height - screen.y);
        return (cardRect.width > 0f && cardRect.Contains(g)) || (noticeRect.width > 0f && noticeRect.Contains(g));
    }

    GUIStyle noticeStyle, cardStyle;

    void OnGUI()
    {
        cardRect = default; noticeRect = default;
        if (!Active || Body == null) return;
        if (noticeStyle == null)
        {
            noticeStyle = new GUIStyle(GUI.skin.label) { fontSize = 16, alignment = TextAnchor.MiddleCenter, richText = true, wordWrap = true };
            cardStyle = new GUIStyle(GUI.skin.label) { fontSize = 15, alignment = TextAnchor.MiddleCenter, richText = true, wordWrap = true };
        }

        float y = 64f;
        if (Time.unscaledTime < noticeUntil && !string.IsNullOrEmpty(notice))
        {
            float w = Mathf.Min(760f, Screen.width - 40f);
            float hgt = noticeStyle.CalcHeight(new GUIContent(notice), w - 24f) + 14f;
            noticeRect = new Rect((Screen.width - w) * 0.5f, y, w, hgt);
            var old = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.7f);
            GUI.DrawTexture(noticeRect, Texture2D.whiteTexture);
            GUI.color = old;
            GUI.Label(new Rect(noticeRect.x + 12f, noticeRect.y + 7f, noticeRect.width - 24f, noticeRect.height - 14f), notice, noticeStyle);
            y += hgt + 8f;
        }

        // CHOOSING A STARTING WORLD (2026-12-18): zooming in on a candidate (the cradle included) lands on
        // its globe like any other world; this card is the classic preview's "Settle here / Keep looking".
        if (HomeworldOnboarding.Choosing && phase == Phase.Surface && !HomeworldOnboardingUI.DialogOpen && HomeworldOnboardingUI.Instance != null)
        {
            bool ok = HomeworldOnboarding.Eligible(Body, out string why);
            float w = 420f, hgt = ok ? 92f : 78f;
            cardRect = new Rect((Screen.width - w) * 0.5f, y, w, hgt);
            var old = GUI.color;
            GUI.color = new Color(0.03f, 0.06f, 0.1f, 0.85f);
            GUI.DrawTexture(cardRect, Texture2D.whiteTexture);
            GUI.color = old;
            string line = ok ? $"Make <b>{Body.name}</b> your starting world?" : $"<b>{Body.name}</b>: {why}";
            GUI.Label(new Rect(cardRect.x + 10f, cardRect.y + 6f, w - 20f, 40f), line, cardStyle);
            float by = cardRect.y + hgt - 36f;
            if (ok)
            {
                if (GUI.Button(new Rect(cardRect.x + 20f, by, 180f, 28f), "Settle here"))
                    HomeworldOnboardingUI.Instance.Settle(Body);
                if (GUI.Button(new Rect(cardRect.xMax - 200f, by, 180f, 28f), "Keep looking"))
                { viewSystemOnExit = true; Exit(); }
            }
            else if (GUI.Button(new Rect(cardRect.x + (w - 180f) * 0.5f, by, 180f, 28f), "Keep looking"))
            { viewSystemOnExit = true; Exit(); }
        }
    }
}
