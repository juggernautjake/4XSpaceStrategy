using UnityEngine;
using UnityEngine.UI;
using TMPro;

// ============================================================================================
// FOLLOWING A SHIP THAT IS GOING SOMEWHERE (2026-12-10)
//
// "Make sure the camera easily follows the ship if we view lock it while it is traveling."
//
// The lock itself is CameraController's (F / a double-click / the Inspector's Focus / zooming in on a loose ship:
// followUnit + following). Before this, its LateUpdate put the camera exactly on the hull's
// transform.position every frame, which had three problems:
//
//   * ORDER. Camera and hulls both ran LateUpdate at the default order, so the camera often read the
//     hull's previous-frame position: a lag of one frame's travel that changes with every frame time.
//     At warp (hundreds of units a second) that is the whole ship shuddering. Fixed by ordering
//     (UnitModelRenderer / UnitTokenRenderer run at -50, before the camera), not here.
//   * THE PIVOT. transform.position is the mesh pivot, which circles an off-centre hull as it turns —
//     a docked ship turns a full lap per orbit. The camera now tracks the hull's visual centre
//     (UnitMotionSmoother.DrawnCentre).
//   * RIGIDITY. Every jink of a weaving ship, every separation shove went straight into the camera, so
//     the whole SCENE shook with the ship. Look() runs a critically damped spring toward the centre,
//     with the subject's own (filtered) velocity as the spring's rest velocity — so at a steady speed
//     it sits exactly on the ship with ZERO lag however fast it goes, and only the jitter on top of the
//     motion is filtered out. A leash keeps a violently accelerating ship near the middle regardless.
//
// TELEPORTS (a jump drive, stepping out of a wormhole gate): a move of more than a few view-widths in one
// frame is not motion. Within ~25 view distances the camera BLENDS across in 0.35 s; further than that it
// CUTS (a long glide across empty space reads as a fly-by, not as a jump). Either way it carries on
// following from the far side.
//
// INPUT is untouched: the wheel still zooms (the slant range is CameraController's), drag-rotate still
// turns the view, WASD or a click on empty space still releases (ClearFocus / ReleaseFocus). The
// indicator below says so, and its × releases too.
// ============================================================================================
public static class CameraFollowShip
{
    static Unit unit;
    // The spring's state is kept as an OFFSET from the target (2026-12-18): small numbers, so the precise
    // render frame (RenderOrigin's close follow) can place the camera from it without the ~0.00024 rounding
    // an absolute position 2,500 units out carries. `off` = look point - target; `vel` = look velocity.
    static Vector3 off, vel, targetVel, lastTarget;
    static int lastFrame = -10;
    static Vector3 lastLook, lastOff, lastTargetPos;
    static Vector3 blendOffset;
    static float blendT = 1f;

    /// Spring stiffness (per real second) and how quickly the subject's velocity estimate follows it.
    const float Omega = 14f, VelocityFilter = 10f;
    const float BlendSeconds = 0.35f;

    /// The point the camera should look at this frame for a followed ship drawn at `t`. `slantRange` is the
    /// camera's distance from its subject (the zoom), which scales the teleport and leash thresholds.
    public static Vector3 Look(Unit u, Transform t, float slantRange)
    {
        Vector3 target = UnitMotionSmoother.DrawnCentre(u, t);
        if (lastFrame == Time.frameCount && u == unit) return lastLook;   // asked twice in one frame

        float dt = Time.unscaledDeltaTime;
        bool fresh = u != unit || lastFrame < Time.frameCount - 1;
        lastFrame = Time.frameCount;
        lastTargetPos = target;
        if (fresh)
        {
            // A new subject (or the follow was interrupted): start exactly on it. CameraController's own
            // lockBlend glide flies the camera in, so nothing here needs to.
            unit = u;
            lastTarget = target;
            off = vel = targetVel = Vector3.zero;
            blendT = 1f;
            lastOff = Vector3.zero;
            return lastLook = target;
        }

        Vector3 step = target - lastTarget;
        float teleport = Mathf.Max(UnitMotionSmoother.TeleportDistance, slantRange * 3f);
        if (step.sqrMagnitude > teleport * teleport)
        {
            float cut = Mathf.Max(teleport, slantRange * 25f);
            // Blend from where the camera WAS looking (lastTarget + off), as an offset from the new target.
            if (step.sqrMagnitude < cut * cut) { blendOffset = off - step; blendT = 0f; }
            else blendT = 1f;
            lastTarget = target;
            off = vel = targetVel = Vector3.zero;
            lastOff = Blended(Vector3.zero, dt);
            return lastLook = target + lastOff;
        }

        if (dt > 1e-5f)
        {
            // The subject's velocity, filtered (a frame-time hiccup is not a change of speed).
            targetVel += (step / dt - targetVel) * (1f - Mathf.Exp(-VelocityFilter * dt));

            // Spring in the subject's moving frame: the offset from where the subject WAS, advanced along
            // its velocity. At constant speed x and v stay zero, so the camera rides it with no lag.
            Vector3 x = off, v = vel - targetVel;
            UnitMotionSmoother.SpringToZero(ref x, ref v, Omega, dt);
            // look = lastTarget + targetVel*dt + x, as an offset from the new target.
            off = x + targetVel * dt - step;
            vel = targetVel + v;
        }
        else off -= step;
        lastTarget = target;

        // Never let the ship leave the middle of the view, however hard it accelerates.
        float leash = Mathf.Max(0.05f, slantRange * 0.2f);
        if (off.sqrMagnitude > leash * leash) off = off.normalized * leash;

        lastOff = Blended(off, dt);
        return lastLook = target + lastOff;
    }

    /// This frame's look point as an offset from `t.position`, in small numbers (for the precise render
    /// frame). Zero if Look has not run this frame.
    public static Vector3 LookOffset(Transform t)
    {
        if (lastFrame != Time.frameCount || t == null) return Vector3.zero;
        // The hull's drawn centre sits a little off its pivot; that offset is small and changes slowly.
        return (lastTargetPos - t.position) + lastOff;
    }

    static Vector3 Blended(Vector3 o, float dt)
    {
        if (blendT >= 1f) return o;
        blendT = Mathf.Min(1f, blendT + dt / BlendSeconds);
        float s = blendT * blendT * (3f - 2f * blendT);
        return o + blendOffset * (1f - s);
    }
}

// ============================================================================================
// "Following: <ship>" — a small plate under the top bar while the camera is locked on a ship, in the
// same spot as the "Local Gravity" plate (the two never show together: riding a world is not a ship
// follow). Its × releases the lock (CameraController.ClearFocus), as do WASD and a click on empty space.
// ============================================================================================
public class CameraFollowIndicator : MonoBehaviour
{
    public static CameraFollowIndicator Instance;

    Canvas canvas;
    RectTransform plate;
    TMP_Text label;
    RawImage stateIcon;
    Unit shownFor;
    int shownState = -1;
    float nextState;

    public static void Create()
    {
        if (Instance != null) return;
        Instance = new GameObject("CameraFollowIndicator").AddComponent<CameraFollowIndicator>();
    }

    void Awake()
    {
        Instance = this;
        canvas = UIFactory.CreateCanvas("FollowIndicatorCanvas", 46);
        canvas.transform.SetParent(transform, false);

        var img = UIFactory.Panel(canvas.transform, "Following", new Color(0.03f, 0.05f, 0.08f, 0.78f));
        img.raycastTarget = false;
        plate = img.rectTransform;
        plate.anchorMin = plate.anchorMax = new Vector2(0.5f, 1f);
        plate.pivot = new Vector2(0.5f, 1f);
        plate.anchoredPosition = new Vector2(0f, -46f);   // just under the 40 px top bar, like Local Gravity
        plate.sizeDelta = new Vector2(220f, 20f);

        var iconGo = UIFactory.NewUI(plate, "State");
        if (iconGo.GetComponent<CanvasRenderer>() == null) iconGo.AddComponent<CanvasRenderer>();
        stateIcon = iconGo.AddComponent<RawImage>();
        stateIcon.raycastTarget = false;
        var irt = stateIcon.rectTransform;
        irt.anchorMin = irt.anchorMax = new Vector2(0f, 0.5f);
        irt.pivot = new Vector2(0f, 0.5f);
        irt.sizeDelta = new Vector2(16f, 16f);
        irt.anchoredPosition = new Vector2(4f, 0f);

        label = UIFactory.Text(plate, "", 11, UITheme.Accent, TextAlignmentOptions.Left);
        label.raycastTarget = false;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        label.overflowMode = TextOverflowModes.Overflow;
        UIFactory.Stretch(label.rectTransform, 24, 24, 1, 1);

        var close = UIFactory.Button(plate, "×", () =>
        {
            var cc = CameraController.Instance;
            if (cc != null) cc.ClearFocus();
        }, 16f);
        var crt = close.GetComponent<RectTransform>();
        crt.anchorMin = crt.anchorMax = new Vector2(1f, 0.5f);
        crt.pivot = new Vector2(1f, 0.5f);
        crt.sizeDelta = new Vector2(18f, 16f);
        crt.anchoredPosition = new Vector2(-2f, 0f);
        var ct = close.GetComponentInChildren<TMP_Text>();
        if (ct != null) ct.fontSize = 12;
        UIFactory.Tooltip(close.gameObject, "Stop following this ship (or press W/A/S/D, or click empty space).");

        plate.gameObject.SetActive(false);
    }

    void LateUpdate()
    {
        var cc = CameraController.Instance;
        Unit u = cc != null && cc.following && cc.followTarget != null && CameraController.LocalGravity == null
                 && !GenesisCamera.Active ? cc.followUnit : null;
        bool show = u != null;
        if (plate.gameObject.activeSelf != show) plate.gameObject.SetActive(show);
        if (!show) { shownFor = null; return; }

        if (Time.unscaledTime >= nextState || u != shownFor)
        {
            nextState = Time.unscaledTime + 0.25f;
            var st = ShipStatusIcons.Evaluate(u);
            if ((int)st.state != shownState || u != shownFor)
            {
                shownState = (int)st.state;
                stateIcon.texture = ShipStatusIcons.Icon(st.state);
            }
        }
        if (u == shownFor) return;
        shownFor = u;
        string text = "Following: <b>" + (u.name ?? "?") + "</b>  <color=#7F8FA3><size=10>WASD / click space to release</size></color>";
        label.text = text;
        plate.sizeDelta = new Vector2(label.GetPreferredValues(text).x + 50f, 20f);
    }
}
