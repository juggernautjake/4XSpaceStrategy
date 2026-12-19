using UnityEngine;

// ============================================================================================
// VEHICLE PLAYER — keyboard and mouse into a vehicle, and the vehicle HUD (2026-12-18)
//
// Jacob: "we need fully drivable controlable mechs and tanks and flying vehicles and boats and underwater
// ships and stuff like that."
//
// The project reads the legacy Input Manager (Input.GetKey / GetAxis "Mouse X"), so this does too.
// It turns the keys into a DriveInput each frame and calls IDrivable.Drive on the player's seat; the
// on-foot shooter's controller can do the same thing itself. Controls (every kind):
//   W / S        throttle / reverse (jet: throttle up / down, held)
//   A / D        steer (tank pivots; hover tank and gunship strafe; jet rolls)
//   Mouse        look and aim (jet: the nose follows the mouse)
//   Space / Ctrl up / down (flyers, subs' ballast); Space is also the handbrake / airbrake on others;
//                Ctrl is the mech's stomp      (Q / E do the same as Ctrl / Space)
//   Shift        boost (FOV widens)
//   LMB / RMB    primary / secondary weapon (one-weapon gunner seats: RMB zooms)
//   F            special: smoke, hop, dash, jump jets (hold), deploy, flares, sonar ping, ramp, troops,
//                self-destruct
//   1-4          swap seats            E   get out (and back in: E near a vehicle)
//   Alt / Esc    free the mouse (to click the UI); click the view to take it back
// On foot (the test range's stand-in pilot, when there is no soldier): WASD walk, mouse look, E boards the
// nearest vehicle. While a G6 ground battle runs (GcPlayer.I set) the soldier boards and drives instead.
//
// HUD (OnGUI, strings rebuilt 10 times a second): the camera crosshair and the gun's own reticle (where
// the barrel really points: they meet when the turret has caught up), lock boxes, red markers on
// enemies (sonar contacts under water), health and damage state, speed, altitude / depth, weapons with
// ammo and reload, the special's state, hit and kill markers, a red flash on being hit, warnings
// (MISSILE INCOMING, STALL, CRUSH DEPTH), and the artillery's flight time to the landing marker.
// ============================================================================================
public class VehiclePlayer : MonoBehaviour
{
    public static VehiclePlayer Instance { get; private set; }
    public VehicleBase Vehicle { get; private set; }
    public int SeatIndex { get; private set; }
    /// The stand-in pilot (a soldier model) used when there is no on-foot soldier.
    public GameObject Pilot { get; private set; }
    public bool InputEnabled = true;

    GroundUnitRig pilotRig;
    bool cursorFree;
    float hudTick;
    string hudText = "", weaponText = "", helpText = "";
    GUIStyle style, bigStyle, smallStyle;
    float exitHold;

    public static VehiclePlayer Create(Transform parent)
    {
        if (Instance != null) return Instance;
        var go = new GameObject("VehiclePlayer");
        go.transform.SetParent(parent, false);
        Instance = go.AddComponent<VehiclePlayer>();
        return Instance;
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
        if (Pilot != null) Destroy(Pilot);
        ReleaseCursor();
        VehicleCamera.Unbind();
        VehicleFx.Marker(null, 0f, Color.clear);
    }

    GameObject EnsurePilot()
    {
        if (Pilot != null) return Pilot;
        try
        {
            var model = GroundUnitModels.Get(UnitRequest.Soldier(Mathf.Max(0, SpeciesManager.CurrentIndex), InfantryKit.Medium));
            pilotRig = GroundUnitModels.Spawn(model, transform, transform.position, Quaternion.identity, VehicleCatalog.TeamColour(0), SpawnLod.FullOnly);
            pilotRig.useUnscaledTime = true;
            Pilot = pilotRig.gameObject;
            Pilot.name = "Pilot";
        }
        catch (System.Exception e)
        {
            Debug.LogWarning($"[Vehicles] pilot model failed ({e.Message}); using an empty stand-in.");
            Pilot = new GameObject("Pilot");
            Pilot.transform.SetParent(transform, false);
        }
        return Pilot;
    }

    /// Put the player in a vehicle's seat (the driver's by default) and take the camera.
    public void Board(VehicleBase v, int seat = 0)
    {
        if (v == null || v.Dead) return;
        var p = EnsurePilot();
        if (Vehicle != null && Vehicle != v) LeaveVehicle(false);
        v.Enter(seat, p);
        int got = v.SeatOf(p);
        if (got < 0) return;
        Vehicle = v; SeatIndex = got;
        p.SetActive(false);
        v.Cam(got);
        GrabCursor();
    }

    void LeaveVehicle(bool walk)
    {
        if (Vehicle == null) return;
        Vector3 at;
        Vehicle.Exit(SeatIndex, out at);
        var p = EnsurePilot();
        p.transform.position = at;
        p.transform.rotation = Quaternion.Euler(0f, VehicleCamera.Yaw, 0f);
        p.SetActive(true);
        Vehicle = null;
        VehicleFx.Marker(null, 0f, Color.clear);
        if (walk) VehicleCamera.BindFoot(p.transform);
    }

    void SwapSeat(int to)
    {
        if (Vehicle == null || to < 0 || to >= Vehicle.Seats || to == SeatIndex) return;
        if (Vehicle.SeatList[to].Taken) { return; }
        Vehicle.Enter(to, Pilot);
        int got = Vehicle.SeatOf(Pilot);
        if (got >= 0) { SeatIndex = got; Vehicle.Cam(got); }
    }

    void GrabCursor() { cursorFree = false; Cursor.lockState = CursorLockMode.Locked; Cursor.visible = false; }
    void ReleaseCursor() { Cursor.lockState = CursorLockMode.None; Cursor.visible = true; }

    void Update()
    {
        if (!InputEnabled) return;
        if (GcPlayer.I != null) return;   // G6 (2026-12-18): in a ground battle the real soldier drives; this pilot is the fallback
        bool typing = UIFactory.IsTypingInField();
        if (typing) return;
        if (Input.GetKeyDown(KeyCode.Escape) || Input.GetKeyDown(KeyCode.LeftAlt)) { cursorFree = true; ReleaseCursor(); }
        if (cursorFree && Input.GetMouseButtonDown(0) && !(UnityEngine.EventSystems.EventSystem.current != null && UnityEngine.EventSystems.EventSystem.current.IsPointerOverGameObject()))
            GrabCursor();
        float dt = VehicleTime.Dt;
        Vector2 look = cursorFree ? Vector2.zero : new Vector2(Input.GetAxisRaw("Mouse X"), Input.GetAxisRaw("Mouse Y"));

        if (Vehicle != null && Vehicle.Dead)
        {
            // Thrown clear of the wreck after a moment.
            exitHold += dt;
            VehicleCamera.Look(look);
            if (exitHold > 2f) { exitHold = 0f; LeaveVehicle(true); }
            return;
        }
        exitHold = 0f;

        if (Vehicle == null)
        {
            FootUpdate(dt, look);
            return;
        }

        if (Input.GetKeyDown(KeyCode.E)) { LeaveVehicle(true); return; }
        for (int i = 0; i < 4; i++) if (Input.GetKeyDown(KeyCode.Alpha1 + i)) SwapSeat(i);

        var di = new DriveInput
        {
            move = new Vector2(Axis(KeyCode.D, KeyCode.A, KeyCode.RightArrow, KeyCode.LeftArrow), Axis(KeyCode.W, KeyCode.S, KeyCode.UpArrow, KeyCode.DownArrow)),
            look = look,
            fire1 = !cursorFree && Input.GetMouseButton(0),
            fire2 = !cursorFree && Input.GetMouseButton(1),
            boost = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift),
            special = Input.GetKey(KeyCode.F),
            seat = SeatIndex,
        };
        float up = (Input.GetKey(KeyCode.Space) ? 1f : 0f) - (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.C) || Input.GetKey(KeyCode.Q) ? 1f : 0f);
        di.vertical = up;
        var mover = Vehicle.Spec.mover;
        bool flyer = mover == VehicleMover.Heli || mover == VehicleMover.Sub;
        di.brake = !flyer && Input.GetKey(KeyCode.Space);
        Vehicle.Drive(di, dt);
    }

    static float Axis(KeyCode pos, KeyCode neg, KeyCode pos2, KeyCode neg2)
        => (Input.GetKey(pos) || Input.GetKey(pos2) ? 1f : 0f) - (Input.GetKey(neg) || Input.GetKey(neg2) ? 1f : 0f);

    void FootUpdate(float dt, Vector2 look)
    {
        var p = EnsurePilot();
        if (VehicleCamera.BoundFoot != p.transform) VehicleCamera.BindFoot(p.transform);
        VehicleCamera.Look(look);
        float yaw = VehicleCamera.Yaw;
        Vector3 f = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward, r = Quaternion.Euler(0f, yaw, 0f) * Vector3.right;
        Vector2 mv = new Vector2(Axis(KeyCode.D, KeyCode.A, KeyCode.RightArrow, KeyCode.LeftArrow), Axis(KeyCode.W, KeyCode.S, KeyCode.UpArrow, KeyCode.DownArrow));
        float spd = Input.GetKey(KeyCode.LeftShift) ? 9f : 5f;
        Vector3 d = (f * mv.y + r * mv.x);
        if (d.sqrMagnitude > 1f) d.Normalize();
        Vector3 pos = p.transform.position + d * spd * dt;
        pos = VehicleWorld.ClampToField(pos, 4f);
        pos.y = VehicleWorld.SurfaceY(pos.x, pos.z);
        p.transform.position = pos;
        if (d.sqrMagnitude > 0.01f) p.transform.rotation = Quaternion.RotateTowards(p.transform.rotation, Quaternion.LookRotation(d), 540f * dt);
        if (pilotRig != null) pilotRig.speed = d.magnitude * spd;
        if (Input.GetKeyDown(KeyCode.E))
        {
            var near = DrivableRegistry.Nearest(pos, 14f) as VehicleBase;
            if (near != null && near.CanEnter(pos)) Board(near, near.FreeSeat(0));
        }
    }

    // ---- HUD -------------------------------------------------------------------------------------

    void RebuildText()
    {
        var v = Vehicle;
        if (v == null)
        {
            var near = Pilot != null ? DrivableRegistry.Nearest(Pilot.transform.position, 14f) : null;
            hudText = "<b>On foot</b>\n" + (near != null ? $"E: board the {near.DisplayName}" : "Walk to a vehicle (WASD, Shift runs)");
            weaponText = ""; helpText = "";
            return;
        }
        var s = v.Spec;
        var seat = v.SeatList[SeatIndex];
        var sb = new System.Text.StringBuilder(256);
        sb.Append("<b>").Append(s.name).Append("</b>  <size=11>").Append(s.role).Append("</size>\n");
        sb.Append("Seat ").Append(SeatIndex + 1).Append('/').Append(v.Seats).Append(": ").Append(seat.spec.name).Append('\n');
        string state = v.Dead ? "<color=#ff5544>DESTROYED</color>" : v.Disabled ? "<color=#ff7744>DISABLED</color>" : v.Health01 < 0.25f ? "<color=#ffaa33>ON FIRE</color>" : v.Health01 < 0.5f ? "<color=#cccc66>SMOKING</color>" : "OK";
        sb.Append("Hull ").Append(Mathf.CeilToInt(v.Hp)).Append(" / ").Append(s.hp).Append("  ").Append(state).Append('\n');
        sb.Append("Speed ").Append(Mathf.RoundToInt(v.Speed * 3.6f)).Append(" km/h");
        if (s.Air) sb.Append("   Alt ").Append(Mathf.RoundToInt(v.AltitudeAboveSurface)).Append(" m");
        if (s.mover == VehicleMover.Jet) sb.Append("   Throttle ").Append(Mathf.RoundToInt(v.Throttle * 100f)).Append('%');
        if (s.Underwater) sb.Append("   Depth ").Append(Mathf.RoundToInt(Mathf.Max(0f, v.DepthBelowSurface))).Append(" m (crush ").Append(s.crushDepth < 9000f ? Mathf.RoundToInt(s.crushDepth).ToString() : "-").Append(')');
        sb.Append('\n');
        switch (s.special)
        {
            case VehicleSpecial.JumpJets: sb.Append("F jump jets: ").Append(Mathf.RoundToInt(v.JumpFuel * 100f)).Append("%   Ctrl stomp"); break;
            case VehicleSpecial.Deploy: sb.Append("F deploy: ").Append(v.Deployed ? "<color=#ffd040>DEPLOYED</color>" : "packed"); break;
            case VehicleSpecial.Ramp: sb.Append("F ramp: ").Append(v.RampOpen ? "down" : "up").Append(v.Beached ? "  (beached)" : ""); break;
            case VehicleSpecial.None: break;
            default: sb.Append("F ").Append(s.special).Append(v.SpecialCooldown > 0f ? $": {v.SpecialCooldown:F0} s" : ": ready"); break;
        }
        if (s.kind == VehicleKind.Artillery && v.PredictedImpact.HasValue) sb.Append("\nShell flight ").Append(v.PredictedFlight.ToString("F1")).Append(" s to the marker");
        hudText = sb.ToString();

        sb.Length = 0;
        for (int i = 0; i < seat.weapons.Length; i++)
        {
            var w = seat.weapons[i];
            sb.Append(i == 0 ? "LMB " : "RMB ").Append(w.spec.name).Append("  ");
            if (w.spec.kind == WeaponKind.Beam) sb.Append(w.overheated ? "<color=#ff5544>OVERHEATED</color>" : $"heat {Mathf.RoundToInt(w.heat * 100f)}%");
            else if (w.Reloading) sb.Append("<color=#ffaa33>reloading ").Append(Mathf.RoundToInt(w.Reload01 * 100f)).Append("%</color>");
            else sb.Append(w.ammo).Append('/').Append(w.spec.magazine);
            if (w.spec.lockTime > 0f) sb.Append(w.Locked ? "  <color=#ff4444>LOCKED</color>" : w.lockTarget != null ? "  locking..." : "");
            sb.Append('\n');
        }
        if (seat.weapons.Length == 1 && seat.spec.zoom) sb.Append("RMB zoom\n");
        if (seat.weapons.Length == 0) sb.Append(seat.spec.passenger ? "Passenger seat\n" : "No weapons at this seat (1-4 to swap)\n");
        weaponText = sb.ToString();

        switch (s.mover)
        {
            case VehicleMover.Jet: helpText = "Mouse steer · W/S throttle · A/D roll · Shift afterburner · Space airbrake · F flares · E exit"; break;
            case VehicleMover.Heli: helpText = "WASD move · mouse turn/aim · Space/Ctrl up/down · Shift boost · F " + s.special + " · 1-4 seats · E exit"; break;
            case VehicleMover.Sub: helpText = "W/S throttle · A/D rudder · Space/Ctrl ballast up/down · F sonar · 1-4 seats · E exit"; break;
            case VehicleMover.Biped: helpText = "W/S walk · A/D turn · mouse torso aim · F (hold) jump jets · Ctrl stomp / slam · Shift run · E exit"; break;
            case VehicleMover.Hover: helpText = s.kind == VehicleKind.HoverTank ? "W/S move · A/D strafe · mouse turn/aim · F dash · Shift boost · E exit" : "W/S throttle · A/D turn · Space brake · F smoke · 1-4 seats · E exit"; break;
            case VehicleMover.Boat: helpText = "W/S throttle · A/D rudder · Space brake · F " + s.special + " · 1-4 seats · E exit"; break;
            default: helpText = "W/S drive · A/D steer · mouse aim · Space brake · Shift boost · F " + s.special + " · 1-4 seats · E exit"; break;
        }
        helpText += " · Alt/Esc frees the mouse";
    }

    void OnGUI()
    {
        if (GcPlayer.I != null && Vehicle == null) return;   // G6: the soldier's HUD is up
        if (style == null)
        {
            style = new GUIStyle(GUI.skin.label) { fontSize = 14, richText = true };
            bigStyle = new GUIStyle(GUI.skin.label) { fontSize = 22, richText = true, alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
            smallStyle = new GUIStyle(GUI.skin.label) { fontSize = 12, richText = true };
        }
        if (Time.unscaledTime > hudTick) { hudTick = Time.unscaledTime + 0.1f; RebuildText(); }
        float W = Screen.width, H = Screen.height;
        var cam = VehicleCamera.Camera;
        var v = Vehicle;
        var now = VehicleTime.Now;

        // Hit flash.
        if (v != null && now - v.LastHitTime < 0.35f)
        {
            float a = 0.35f * (1f - (now - v.LastHitTime) / 0.35f);
            var old = GUI.color; GUI.color = new Color(1f, 0f, 0f, a);
            GUI.DrawTexture(new Rect(0, 0, W, 18), Texture2D.whiteTexture); GUI.DrawTexture(new Rect(0, H - 18, W, 18), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(0, 0, 18, H), Texture2D.whiteTexture); GUI.DrawTexture(new Rect(W - 18, 0, 18, H), Texture2D.whiteTexture);
            GUI.color = old;
        }

        // Crosshair (camera) and gun reticle (barrel).
        if (v != null && !v.Dead)
        {
            Cross(W * 0.5f, H * 0.5f, 9f, VehicleCamera.AimOnHull ? new Color(1f, 0.35f, 0.3f, 0.95f) : new Color(1f, 1f, 1f, 0.85f));
            var seat = v.SeatList[SeatIndex];
            if (seat.weapons.Length > 0 && cam != null)
            {
                float d = Mathf.Max(20f, (VehicleCamera.AimPoint - v.Centre).magnitude);
                Vector3 sp = cam.WorldToScreenPoint(v.GunPoint(SeatIndex, d));
                if (sp.z > 0f) Ring(sp.x, H - sp.y, 14f, new Color(0.4f, 1f, 0.5f, 0.9f));
                // Lock boxes.
                foreach (var w in seat.weapons)
                {
                    if (w.spec.lockTime <= 0f || w.lockTarget == null) continue;
                    Vector3 tp = cam.WorldToScreenPoint(w.lockTarget.Centre);
                    if (tp.z <= 0f) continue;
                    float k = Mathf.Clamp01(w.lockT / w.spec.lockTime);
                    float size = Mathf.Lerp(60f, 26f, k);
                    Box(tp.x, H - tp.y, size, w.Locked ? new Color(1f, 0.2f, 0.2f, 1f) : new Color(1f, 0.85f, 0.2f, 0.9f));
                }
            }
            // Hit / kill marker.
            if (now - v.HitMarkerTime < 0.18f) XMark(W * 0.5f, H * 0.5f, 16f, now - v.KillMarkerTime < 0.6f ? new Color(1f, 0.3f, 0.2f, 1f) : Color.white);
            else if (now - v.KillMarkerTime < 0.8f) XMark(W * 0.5f, H * 0.5f, 22f, new Color(1f, 0.3f, 0.2f, 1f));
        }
        else if (v == null) Cross(W * 0.5f, H * 0.5f, 6f, new Color(1f, 1f, 1f, 0.6f));

        // Enemy markers (sonar contacts under water).
        if (cam != null)
        {
            Vector3 me = v != null ? v.Centre : (Pilot != null ? Pilot.transform.position : cam.transform.position);
            foreach (var o in VehicleBase.Live)
            {
                if (o == null || o.Dead || o == v) continue;
                Vector3 c = o.Centre;
                float dist = (c - me).magnitude;
                bool hidden = VehicleWorld.Underwater(c) && VehicleWorld.WaterY(c) - c.y > 6f && !o.Revealed && dist > 120f;
                if (hidden || dist > 1500f) continue;
                Vector3 sp = cam.WorldToScreenPoint(c + Vector3.up * (o.Spec.size.y * 0.6f + 1f));
                if (sp.z <= 0f) continue;
                Color col = o.Team == 0 ? new Color(0.35f, 0.7f, 1f, 0.9f) : o.Team == 1 ? new Color(1f, 0.3f, 0.25f, 0.95f) : new Color(0.6f, 1f, 0.6f, 0.9f);
                if (o.Revealed && o.Team != 0) col = new Color(0.3f, 1f, 0.8f, 1f);
                Diamond(sp.x, H - sp.y, 6f, col);
            }
        }

        // Panels.
        GUI.color = Color.white;
        float pw = 430f;
        GUI.Box(new Rect(10, H - 190, pw, 180), GUIContent.none);
        GUI.Label(new Rect(18, H - 186, pw - 12, 112), hudText, style);
        GUI.Label(new Rect(18, H - 84, pw - 12, 72), weaponText, style);
        if (v != null)
        {
            // Health bar.
            float h = v.Health01;
            GUI.color = new Color(0f, 0f, 0f, 0.6f); GUI.DrawTexture(new Rect(pw + 20, H - 40, 220, 14), Texture2D.whiteTexture);
            GUI.color = Color.Lerp(new Color(1f, 0.25f, 0.2f), new Color(0.3f, 1f, 0.4f), h); GUI.DrawTexture(new Rect(pw + 22, H - 38, 216 * h, 10), Texture2D.whiteTexture);
            GUI.color = Color.white;
        }
        if (!string.IsNullOrEmpty(helpText)) GUI.Label(new Rect(10, H - 212, W - 20, 22), "<size=12>" + helpText + "</size>", smallStyle);

        // Warnings and notices.
        string warn = null;
        if (v != null && !v.Dead)
        {
            if (VehicleProjectiles.IncomingOn(v) > 0) warn = "<color=#ff4040>MISSILE INCOMING</color>  (F: flares / smoke)";
            if (now < v.NoticeUntil) warn = (warn != null ? warn + "\n" : "") + v.Notice;
        }
        else if (v != null && v.Dead) warn = "<color=#ff4040>VEHICLE DESTROYED</color>";
        if (warn != null) GUI.Label(new Rect(0, H * 0.22f, W, 80), warn, bigStyle);
        if (VehicleSandbox.Running) GUI.Label(new Rect(W - 380, 70, 370, 60), "<size=12>" + VehicleSandbox.ShortStatus + "</size>", smallStyle);
    }

    static void Line(float x, float y, float w, float h, Color c) { var o = GUI.color; GUI.color = c; GUI.DrawTexture(new Rect(x, y, w, h), Texture2D.whiteTexture); GUI.color = o; }

    static void Cross(float x, float y, float s, Color c)
    {
        Line(x - s, y - 1, s * 0.65f, 2, c); Line(x + s * 0.35f, y - 1, s * 0.65f, 2, c);
        Line(x - 1, y - s, 2, s * 0.65f, c); Line(x - 1, y + s * 0.35f, 2, s * 0.65f, c);
        Line(x - 1, y - 1, 2, 2, c);
    }

    static void Ring(float x, float y, float r, Color c)
    {
        for (int i = 0; i < 16; i++)
        {
            float a = i / 16f * Mathf.PI * 2f;
            Line(x + Mathf.Cos(a) * r - 1, y + Mathf.Sin(a) * r - 1, 2, 2, c);
        }
    }

    static void Box(float x, float y, float s, Color c)
    {
        float h = s * 0.5f, k = s * 0.3f;
        Line(x - h, y - h, k, 2, c); Line(x - h, y - h, 2, k, c);
        Line(x + h - k, y - h, k, 2, c); Line(x + h - 2, y - h, 2, k, c);
        Line(x - h, y + h - 2, k, 2, c); Line(x - h, y + h - k, 2, k, c);
        Line(x + h - k, y + h - 2, k, 2, c); Line(x + h - 2, y + h - k, 2, k, c);
    }

    static void XMark(float x, float y, float s, Color c)
    {
        for (int i = 3; i < 9; i++)
        {
            float d = i * s / 9f;
            Line(x - d - 1, y - d - 1, 3, 3, c); Line(x + d - 1, y - d - 1, 3, 3, c);
            Line(x - d - 1, y + d - 1, 3, 3, c); Line(x + d - 1, y + d - 1, 3, 3, c);
        }
    }

    static void Diamond(float x, float y, float s, Color c)
    {
        for (int i = 0; i < (int)s; i++)
        {
            float w = (s - i) * 2f;
            Line(x - w * 0.5f, y - i, w, 1, c);
            Line(x - w * 0.5f, y + i, w, 1, c);
        }
    }
}
