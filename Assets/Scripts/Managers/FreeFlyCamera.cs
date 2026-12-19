using UnityEngine;

// FREE-FLY CAMERA (2026-12-14, Jacob: "make sure there is a fly-around mode for the camera ... in general").
//
// G toggles it anywhere in the game view (galaxy, a system, close to a planet or a fleet). The strategy camera
// is a rig: it looks down at 55°, slides over the plane, and zooms by height, which is right for playing but
// can never look along the galactic disc, fly between a planet and its moon, or follow a battle from inside
// it. Fly mode takes the camera outright, the way GenesisCamera does for the creation film (CameraController
// stands down while Active), and hands it back to the rig at the spot the player was looking at.
//
//   W / S         forward / back             A / D        strafe
//   E / Q         rise / sink                Middle-drag  look (arrow keys look too)
//   Shift         ×4 faster   Alt ×¼ slower  Wheel        cruise speed up / down (shown on screen)
//   G             back to the strategy camera, centred where you were looking
//
// Speed is set from the height you start at (fly from the galaxy view and you cross it in seconds; fly from
// beside a planet and you drift past it), then the wheel adjusts it. Selecting and ordering still work: they
// cast from Camera.main, whatever its pose.
public class FreeFlyCamera : MonoBehaviour
{
    public static FreeFlyCamera Instance { get; private set; }
    public static bool Active { get; private set; }
    public const KeyCode Key = KeyCode.G;

    const float Look = 0.22f;         // degrees per pixel of middle-drag
    const float KeyLook = 70f;        // degrees a second on the arrow keys
    const float Ease = 8f;            // 1/s: how fast motion reaches / leaves full speed

    Camera cam;
    float yaw, pitch, speed, speedMult = 1f;
    Vector3 vel;
    bool looking; Vector3 lastMouse;
    GUIStyle hudStyle;

    public static void Create()
    {
        if (Instance != null) return;
        var go = new GameObject("FreeFlyCamera");
        Instance = go.AddComponent<FreeFlyCamera>();
    }

    void Update()
    {
        if (GenesisCamera.Active) { if (Active) Exit(); return; }
        if (BattlefieldViewer.Active || GroundUnitGallery.Active) return;   // the battlefield viewer (G3) / unit gallery (A2) own the camera
        if (!Active && !CanToggle()) return;
        if (CanToggle() && Input.GetKeyDown(Key) && !Mod())
        {
            if (Active) Exit(); else Enter();
            return;
        }
        if (!Active) return;
        if (Input.GetKeyDown(KeyCode.Home) && !UIFactory.IsTypingInField()) { CameraController.Instance?.ViewWholeGalaxy(); return; }
        // A menu that takes over the screen ends the flight (the rig would otherwise wake behind it confused).
        if (MenuOpen()) { Exit(); return; }
        Fly();
    }

    /// Leave fly mode without a hand-back target (the caller — Home — is about to place the camera itself).
    public static void Land()
    {
        if (!Active || Instance == null) return;
        Active = false;
        Instance.looking = false;
        var c = Instance.cam;
        // The rig measures zoom as height above the galactic plane: never hand it a camera under the plane.
        if (c != null && c.transform.position.y < 0.05f)
        {
            var p = c.transform.position; p.y = Mathf.Max(0.05f, Mathf.Abs(p.y)); c.transform.position = p;
        }
        if (CameraController.Instance != null) { CameraController.Instance.Yaw = Instance.yaw; CameraController.Instance.SyncToCurrentPose(); }
    }

    /// The HUD's Fly button.
    public static void ToggleFromButton()
    {
        if (Instance == null || !CanToggle()) return;
        if (Active) Instance.Exit(); else Instance.Enter();
    }

    static bool Mod() => Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);

    static bool MenuOpen()
        => (EscapeMenu.Instance != null && EscapeMenu.Instance.IsOpen)
        || (StartMenu.Instance != null && StartMenu.Instance.IsOpen)
        || (PlanetViewWindow.Instance != null && PlanetViewWindow.Instance.IsOpen);

    /// Not while typing, not under a full-screen menu, and not while the ship designer is open (there G flies
    /// the designer's own camera — ShipDesignerWindow.FlyCam).
    static bool CanToggle()
        => !UIFactory.IsTypingInField() && !MenuOpen()
        && !(ShipDesignerWindow.Instance != null && ShipDesignerWindow.Instance.IsOpen);

    void Enter()
    {
        cam = Camera.main;
        if (cam == null) return;
        Active = true;
        CameraController.Instance?.ClearFocus();
        Vector3 e = cam.transform.rotation.eulerAngles;
        yaw = e.y; pitch = e.x > 180f ? e.x - 360f : e.x;
        // Cruise speed from where the flight starts: about a third of the height a second.
        speed = Mathf.Clamp(Mathf.Abs(cam.transform.position.y) * 0.35f, 0.05f, 50000f);
        speedMult = 1f; vel = Vector3.zero; looking = false;
    }

    void Exit()
    {
        Active = false;
        looking = false;
        var rig = CameraController.Instance;
        if (rig == null || cam == null) return;
        if (cam.transform.position.y < 0.05f)
        {
            var p0 = cam.transform.position; p0.y = Mathf.Max(0.05f, Mathf.Abs(p0.y)); cam.transform.position = p0;
        }
        // Hand back centred on what the flight was looking at: where the view ray meets the galactic plane,
        // or (looking level or up) a point ahead at the flight's own height.
        Vector3 pos = cam.transform.position, fwd = cam.transform.forward;
        float h = Mathf.Max(0.05f, Mathf.Abs(pos.y));
        Vector3 target;
        if (fwd.y < -0.08f && pos.y > 0f) target = pos + fwd * (pos.y / -fwd.y);
        else { Vector3 flat = new Vector3(fwd.x, 0f, fwd.z); target = new Vector3(pos.x, 0f, pos.z) + (flat.sqrMagnitude > 1e-6f ? flat.normalized : Vector3.forward) * h; }
        float dist = Vector3.Distance(pos, target);
        rig.Yaw = yaw;
        rig.SyncToCurrentPose();
        rig.JumpTo(target, Mathf.Max(0.05f, dist * Mathf.Sin(CameraController.Pitch * Mathf.Deg2Rad)));
    }

    void Fly()
    {
        float dt = Time.unscaledDeltaTime;
        if (Input.GetMouseButtonDown(2) && !UIScroll.PointerOverWindow()) { looking = true; lastMouse = Input.mousePosition; }
        if (!Input.GetMouseButton(2)) looking = false;
        if (looking)
        {
            Vector3 m = Input.mousePosition, d = m - lastMouse;
            lastMouse = m;
            yaw += d.x * Look; pitch -= d.y * Look;
        }
        if (Input.GetKey(KeyCode.LeftArrow)) yaw -= KeyLook * dt;
        if (Input.GetKey(KeyCode.RightArrow)) yaw += KeyLook * dt;
        if (Input.GetKey(KeyCode.UpArrow)) pitch -= KeyLook * dt;
        if (Input.GetKey(KeyCode.DownArrow)) pitch += KeyLook * dt;
        pitch = Mathf.Clamp(pitch, -89f, 89f);

        float wheel = Input.mouseScrollDelta.y;
        if (wheel != 0f && !UIScroll.PointerOverScroller() && !UIScroll.PointerOverWindow())
            speedMult = Mathf.Clamp(speedMult * (wheel > 0f ? 1.25f : 0.8f), 1f / 64f, 64f);

        Vector3 want = Vector3.zero;
        if (!Mod())
        {
            if (Input.GetKey(KeyCode.W)) want.z += 1f;
            if (Input.GetKey(KeyCode.S)) want.z -= 1f;
            if (Input.GetKey(KeyCode.D)) want.x += 1f;
            if (Input.GetKey(KeyCode.A)) want.x -= 1f;
            if (Input.GetKey(KeyCode.E)) want.y += 1f;
            if (Input.GetKey(KeyCode.Q)) want.y -= 1f;
        }
        float mult = speed * speedMult;
        if (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)) mult *= 4f;
        if (Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt)) mult *= 0.25f;
        vel = Vector3.Lerp(vel, want * mult, 1f - Mathf.Exp(-Ease * dt));

        Quaternion q = Quaternion.Euler(pitch, yaw, 0f);
        var t = cam.transform;
        t.rotation = q;
        t.position += (q * new Vector3(vel.x, 0f, vel.z) + Vector3.up * vel.y) * dt;

        // Clip planes keep the far:near ratio sane at any scale (the rig's own rule: near grows with height).
        float h = Mathf.Abs(t.position.y) + t.position.magnitude * 0.05f;
        cam.nearClipPlane = Mathf.Clamp(h * 0.002f, 0.01f, 240f);
        cam.farClipPlane = Mathf.Clamp(t.position.magnitude + CameraController.GalaxyRadius() * 3f + 1000f, 1200f, 1e7f);
    }

    void OnGUI()
    {
        if (!Active) return;
        if (hudStyle == null)
            hudStyle = new GUIStyle(GUI.skin.label) { fontSize = 14, alignment = TextAnchor.UpperCenter, richText = true };
        // Below the HUD's button bar and resource strip (they sit in the top ~70 px), on a dark band so it reads
        // over a bright nebula.
        float w = Mathf.Min(Screen.width - 40f, 1100f), x = (Screen.width - w) * 0.5f;
        var old = GUI.color; GUI.color = new Color(0f, 0f, 0f, 0.55f);
        GUI.DrawTexture(new Rect(x, 76f, w, 28f), Texture2D.whiteTexture);
        GUI.color = old;
        GUI.Label(new Rect(x, 80f, w, 24f),
            $"<b>FLY MODE</b>  ·  W A S D fly · E / Q rise / sink · middle-drag or arrows look · Shift fast · Alt slow · " +
            $"wheel speed ×{speedMult:0.##}  ·  <b>G</b> returns", hudStyle);
    }
}
