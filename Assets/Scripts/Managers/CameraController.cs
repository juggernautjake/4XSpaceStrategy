using UnityEngine;
using UnityEngine.EventSystems;

public class CameraController : MonoBehaviour
{
    // ============================================================================================
    // TUNING — const, and that is LOAD-BEARING. Do not make these public fields again.
    //
    // These were `public float`, which means Unity SERIALIZED them into the scene. Once a value is baked
    // into SampleScene.unity, the scene's copy is deserialized OVER the script's default every time the
    // component loads — so editing the default here does exactly nothing to the instance in the scene.
    //
    // That is not a hypothetical. The scene held:
    //     minHeight: 10        maxHeight: 80        panSpeed: 20        heightSpeed: 5
    // while this file claimed 0.04 / 120000 / 30 / 130. The camera was hard-capped at 80 units the whole
    // time. The ceiling was raised here three separate times — 9000, then 60000, then 120000 — and every
    // one of those edits was silently discarded on load. "Zooming out doesn't go far enough", three
    // times over, was this: the number being read was never the number being written.
    //
    // A const cannot be serialized, so the script is now the only source of truth and the two cannot
    // drift apart again. The old keys still sitting in the scene YAML are simply ignored — an unknown
    // key deserializes to nothing.
    //
    // The rule this encodes: a value that is TUNING (one right answer, same for every instance) does not
    // belong in the Inspector. Only genuinely per-instance data should be a serialized field.
    // ============================================================================================

    const float panSpeed = 30f;            // WASD panning speed
    // heightSpeed is gone: it was declared, serialized (as 5), and never read by anything. Zoom is
    // proportional (HandleHeightChange), so a linear "units per notch" speed has nothing to mean.

    // The absolute floor. Low, because a moon is only ~0.35 world units across and filling the screen
    // with one genuinely needs the camera this close.
    const float minHeight = 0.04f;

    // The floor when nothing is selected — and the one that actually governs "how far can I zoom in",
    // since with a body selected the limit is that body's own surface (see ZoomFloor). Low enough to get
    // right down among the planets. The scene's serialized minHeight of 10 was overriding this into
    // uselessness: 10 units up is further away than a whole planet is wide.
    const float freeLookMinHeight = 0.35f;

    // Farthest view. Framing the whole galaxy needs only ~1.12 * its radius (see HeightToFrame), so for
    // any galaxy this generates that's a few thousand units — this ceiling is orders of magnitude beyond
    // anything reachable, on purpose. Headroom costs nothing but a bigger far clip, which
    // UpdateClipPlanes already tracks, and a ceiling that binds is a ceiling that fights you.
    const float maxHeight = 120000f;

    private float targetHeight;            // For smooth movement

    public static CameraController Instance;
    private Camera cam;

    // The camera's far clip plane is the thing that actually decides how far out you can see. The scene
    // ships with Unity's default of 1000, so pulling back past that height quietly clipped the entire
    // galaxy away and made zooming out look broken. We now drive it from the current height every frame,
    // which is what lets you pull all the way back to the whole map.
    const float MinFarClip = 1200f;

    // The fixed top-down angle the view is locked to, in degrees below horizontal. Was hardcoded as a
    // bare 55f in four places, including the framing maths that decides how far out you can see.
    public const float Pitch = 55f;

    // Extra room around the galaxy when framing it, so the outermost systems aren't on the screen edge.
    const float FrameMargin = 1.15f;

    // RenderOrigin also serves the close follow (2026-12-18), so it has to exist before any surface visit.
    private void Awake() { Instance = this; cam = GetComponent<Camera>(); RenderOrigin.EnsureOn(gameObject); }

    private void Start()
    {
        RebaseZoom(transform.position.y);
        if (cam == null) cam = GetComponent<Camera>();
        UpdateClipPlanes();
    }

    // How far out the galaxy actually extends, in world units (0 when there's no galaxy yet).
    public static float GalaxyRadius()
    {
        var g = SystemContext.Galaxy;
        if (g == null || g.systems == null || g.systems.Count == 0) return 0f;
        float r = 0f;
        foreach (var sys in g.systems)
        {
            var p = sys.galaxyPosition;
            r = Mathf.Max(r, new Vector2(p.x, p.z).magnitude);
        }
        return r;
    }

    // The height needed to frame a disc of this radius on screen.
    //
    // Worked from the actual geometry rather than a fudge factor. The camera looks down at Pitch, and
    // the vertical FOV spreads +/- fov/2 around that, so on the ground the view runs from
    //   near edge = h / tan(Pitch + fov/2)   to   far edge = h / tan(Pitch - fov/2)
    // and the usable DEPTH is the difference. Depth is what binds here — the view is far wider than it
    // is deep at this pitch — so solve depth >= 2*radius and add a margin.
    public float HeightToFrame(float radius)
    {
        if (cam == null) cam = GetComponent<Camera>();
        float fov = cam != null ? cam.fieldOfView : 60f;
        float half = fov * 0.5f;

        float topAng = Mathf.Max(2f, Pitch - half) * Mathf.Deg2Rad;      // shallower ray -> reaches furthest
        float botAng = Mathf.Min(88f, Pitch + half) * Mathf.Deg2Rad;     // steeper ray -> lands closest
        float depthPerHeight = (1f / Mathf.Tan(topAng)) - (1f / Mathf.Tan(botAng));
        if (depthPerHeight <= 0.01f) return Mathf.Clamp(radius * 1.5f, 50f, maxHeight);

        float needed = (radius * 2f * FrameMargin) / depthPerHeight;
        return Mathf.Clamp(needed, 50f, maxHeight);
    }

    /// How far out the wheel may actually go, derived from the galaxy rather than the absolute ceiling.
    ///
    /// `maxHeight` is a 120,000-unit backstop, which is orders of magnitude past anything worth looking
    /// at — a galaxy frames at a few thousand. Left as the wheel's limit, most of the scroll range was
    /// empty black with the whole galaxy a dot in the middle, and the representative stars shrank to
    /// nothing long before you reached it. This puts the ceiling just past the point where the deep view
    /// has fully faded in, so "fully zoomed out" is a composed shot — the spiral, its core, and the system
    /// stars still readable inside it — rather than an unbounded void.
    ///
    /// 2.4x the framing height: the deep view finishes fading in at ~2.08x (see GalaxyLOD), so this
    /// clears it with a little room and nothing more.
    /// Public because GalaxyLOD has to keep the deep view's fade INSIDE this ceiling — a fade that
    /// completes above the height the wheel stops at can never be seen finished.
    public const float DeepZoomFactor = 2.4f;

    public float ZoomCeiling()
    {
        float r = GalaxyRadius();
        if (r <= 0f) return Mathf.Min(maxHeight, 4000f);
        return Mathf.Clamp(HeightToFrame(r) * DeepZoomFactor, 200f, maxHeight);
    }

    // ---- Named zoom levels -----------------------------------------------------------------------
    //
    // The three rungs of the ladder, as things the player can ask for by name rather than by scrolling
    // until it looks right. Each targets the height GalaxyLOD actually switches at, so "System" lands
    // safely inside system mode and "Galaxy" safely inside galaxy mode rather than on a boundary.

    /// Frame the selected body (or the focused system's first world) close up.
    public void ViewPlanet()
    {
        var body = PlanetUI.Selected;
        if (body == null)
        {
            var sys = GameManager.Instance != null ? GameManager.Instance.FocusedSystem : null;
            if (sys != null && sys.bodies != null && sys.bodies.Count > 0) body = sys.bodies[0];
        }
        if (body == null || body.visualObject == null) { ViewSystem(); return; }

        // Into the body's LOCAL GRAVITY (follow), so the close-up rides along with the world rather than
        // watching it drift out of frame.
        FocusAndZoom(body.visualObject.transform, body.surfaceSize, true);
    }

    /// Frame the focused system: its star(s) and every planet in it.
    public void ViewSystem()
    {
        var sys = GameManager.Instance != null ? GameManager.Instance.FocusedSystem : null;
        if (sys == null) { ViewWholeGalaxy(); return; }

        // Reach of the outermost body, so the whole system fits rather than just the inner planets.
        float reach = 12f;
        if (sys.bodies != null)
            foreach (var b in sys.bodies)
            {
                if (b == null) continue;
                reach = Mathf.Max(reach, b.orbitRadius + OrbitSafety.SystemReach(b));
            }

        ClearFocus();
        float want = HeightToFrame(reach);

        // Hold it below the system/galaxy boundary, or asking for "System" would hand you the galaxy
        // overview — the systems are laid out far enough apart that a large one can frame above it.
        want = Mathf.Min(want, SystemModeCeiling(sys));

        JumpTo(sys.galaxyPosition, want);
    }

    /// The highest height that is still system mode, with a margin off the boundary.
    float SystemModeCeiling(StarSystemData sys = null)
    {
        // Per system since the option-4 swap (GalaxyLOD.SwapHeightFor): aim under THIS system's return
        // edge, so "System" lands in system view for a small system as well as a large one.
        if (sys != null && GalaxyLOD.Instance != null)
            return Mathf.Max(50f, GalaxyLOD.SwapHeightFor(sys) * GalaxyLOD.SystemSwapReturnFrac * 0.95f);
        // Read from GalaxyLOD rather than mirrored here: the swap is ONE band (GalaxyLOD.SystemSwapHeight)
        // and a copy of its formula is how the two drifted apart before. Aimed under the RETURN edge, so
        // "System" lands in system view whichever side of the band the camera started on.
        float floor = GalaxyLOD.SystemViewFloor;
        if (floor <= 0f) return Mathf.Max(50f, HeightToFrame(GalaxyRadius()) * 0.40f * 0.85f);   // no galaxy built yet
        return Mathf.Max(50f, floor * 0.95f);
    }

    /// Pull all the way back so the entire generated galaxy is on screen at once.
    public void ViewWholeGalaxy()
    {
        // HOME (2026-12-14, Jacob: "a home button to reposition us to the same angle every time"): leave fly
        // mode, and come back on the same bearing too, not just the same height, so Home is one fixed view.
        FreeFlyCamera.Land();
        ClearFocus();
        float radius = GalaxyRadius();
        if (radius <= 0f) { ResetRotation(); RebaseZoom(Mathf.Min(maxHeight, 1600f)); return; }

        // Centre on the galaxy's middle rather than wherever we happened to be.
        Vector3 centre = Vector3.zero;
        var g = SystemContext.Galaxy;
        if (g != null && g.systems != null && g.systems.Count > 0)
        {
            foreach (var sys in g.systems) centre += sys.galaxyPosition;
            centre /= g.systems.Count;
        }
        // Flies out rather than cutting (2026-12-09). The ease is log-space, so the pull-back reads as
        // one smooth zoom out with the re-centring happening at altitude, not a lurch sideways first.
        // The bearing swings back to north ON the same glide (2026-12-18) instead of snapping first.
        GlideTo(centre, HeightToFrame(radius), 0f);
        UpdateClipPlanes();
    }

    // Keep the view volume big enough for whatever height we're at. Without this the far plane silently
    // eats the galaxy; with it, zooming out simply works.
    /// Public because the genesis sequence flies the camera itself and must keep the view volume in step.
    /// Frozen clip planes are not cosmetic: a near plane left at 10.24 (what framing a whole galaxy
    /// produces) sits IN FRONT of a homeworld filmed from ~10 units away, and the entire intro renders
    /// empty. The far plane has the mirror problem on the closing pull-back.
    public void UpdateClipPlanes()
    {
        if (cam == null) cam = GetComponent<Camera>();
        if (cam == null) return;
        float h = Mathf.Max(transform.position.y, targetHeight);
        // The ground is reached at h/sin(pitch); everything beyond that still has to be drawn, so give
        // the far plane the slant range plus the galaxy's own extent plus headroom.
        float slant = h / Mathf.Sin(Pitch * Mathf.Deg2Rad);

        // Near plane has to grow with distance or z-fighting sets in at galaxy scale. What matters for
        // depth precision is the far:near RATIO, not either number, so the near plane has to keep pace
        // as the ceiling rises — pinning it at 5 while the far plane runs past 100,000 is a 20,000:1
        // ratio and the depth buffer starts tearing. Nothing is within 240 units of the camera when it's
        // 120,000 up, so a near plane that far out clips nothing you could see anyway. The 0.01 floor is
        // what lets the other end work: at minHeight the camera is centimetres off a moon's surface.
        //
        // QUANTIZED, and that's the anti-jitter part.
        //
        // The near plane is what decides how depth-buffer precision is distributed across the scene.
        // Computed straight from h, it slid a little EVERY FRAME while zooming — so every surface's depth
        // quantisation shifted every frame, and the z-fighting boundaries between near-coplanar surfaces
        // (a planet and its atmosphere shell, a ring and the plane it lies in) crawled. That reads as a
        // faint shimmer on the assets, and only while zooming, because h is only moving then.
        //
        // Snapping to powers of two means the planes hold still through a whole octave of zoom and change
        // once, briefly, when you cross a boundary — one discrete step instead of a continuous crawl. The
        // cost is up to 2x more near-plane than strictly needed, which is far cheaper than the shimmer.
        cam.nearClipPlane = QuantizeUp(h * 0.002f, 0.01f, 240f);
        cam.farClipPlane = QuantizeUp(slant + GalaxyRadius() * 2.5f + 1000f, MinFarClip, 1e7f);
    }

    /// Round `v` UP to the next power-of-two multiple of `min`, clamped to [min, max].
    ///
    /// Up, never down, and that matters for the far plane: rounding down would clip away scenery that
    /// was meant to be visible, which is the bug this whole method exists to avoid. Rounding up only ever
    /// draws slightly more than needed.
    static float QuantizeUp(float v, float min, float max)
    {
        if (v <= min) return min;
        if (v >= max) return max;
        float steps = Mathf.Ceil(Mathf.Log(v / min, 2f));
        return Mathf.Clamp(min * Mathf.Pow(2f, steps), min, max);
    }

    // Recenters the view on a world position (used by notifications to jump to a discovery).
    public void FocusOn(Vector3 worldPos)
    {
        // Any deliberate move invalidates the zoom anchor — it's a stale answer to "where should the
        // camera be so the thing under the cursor stays put", and the cursor was somewhere else when it
        // was computed. Left set, it would drag the view back mid-flight.
        //
        // Cleared HERE because FocusOn is the choke point: ViewWholeGalaxy, JumpTo, FocusAndZoom and the
        // notification jumps all route through it. Clearing at each of those instead would be four places
        // to remember and one to forget.
        ClearAnchor();
        panVel = Vector3.zero;   // a WASD coast would carry the camera off what it was just sent to

        Vector3 f = transform.forward;
        if (Mathf.Abs(f.y) < 0.001f)
        {
            transform.position = new Vector3(worldPos.x, transform.position.y, worldPos.z);
            return;
        }
        float h = transform.position.y;
        float d = (worldPos.y - h) / f.y;   // distance along forward until it hits the body's height
        Vector3 pos = worldPos - f * d;
        pos.y = h;
        transform.position = pos;
        // NOTE: do NOT touch targetHeight here. While following, this runs every frame; resetting the
        // zoom target would fight the scroll wheel and make zooming feel janky/stuck when a body is
        // selected. Zoom is owned solely by HandleHeightChange/SmoothHeightMovement.
    }

    // Convenience: focus whatever camera controller exists (or the main camera as a fallback).
    // Glides when near (control-group recall, research reports) rather than teleporting — see GlideCentre.
    public static void Focus(Vector3 worldPos)
    {
        if (Instance != null) { Instance.GlideCentre(worldPos); return; }
        var cam = Camera.main;
        if (cam != null) cam.transform.position = new Vector3(worldPos.x, cam.transform.position.y, worldPos.z - 10f);
    }

    [Header("Follow / Focus")]
    public Transform followTarget;
    public bool following;

    // Default preference: clicking a planet auto-follows it. Turned off if the user unfollows.
    public static bool AutoFollow = true;

    static readonly PerfSection PerfUpdate = PerfProbe.Section("CameraController.Update");   // PerfOverlay / Unity Profiler
    private void Update()
    {
        using var perf = PerfUpdate.Measure();
        // FLY MODE (FreeFlyCamera, G) owns the camera outright too, exactly as the genesis film does below.
        if (FreeFlyCamera.Active) return;
        // ...and so does the SURFACE VIEW (SurfaceCamera, 2026-12-17) while the camera is down on a world.
        if (SurfaceCamera.Active) return;
        // ...and so does the BATTLEFIELD dev viewer (BattlefieldViewer, 2026-12-18, ground warfare G3).
        if (BattlefieldViewer.Active || GroundUnitGallery.Active) return;   // (and the unit gallery, A2)
        // ...and so do the SPACE BATTLE sandbox and the station takeover (2026-12-18).
        if (SpaceBattleSandbox.OwnsCamera) return;
        // THE GENESIS SEQUENCE OWNS THE CAMERA WHILE IT RUNS.
        //
        // Exclusive, not cooperative. Two systems easing the same transform toward different targets is
        // a fight neither wins: the sequence composes a shot, this rig's zoom easing pulls toward its own
        // targetHeight on the same frame, and the result is a camera that judders and never settles. So
        // input, zoom smoothing, follow and the clip-plane update all stand down for the duration, and
        // GenesisCamera.Release hands back a synced rig.
        if (GenesisCamera.Active) return;

        bool menuOpen = (EscapeMenu.Instance != null && EscapeMenu.Instance.IsOpen)
                     || (StartMenu.Instance != null && StartMenu.Instance.IsOpen);
        bool planetViewOpen = PlanetViewWindow.Instance != null && PlanetViewWindow.Instance.IsOpen;

        // WASD pans the world camera whenever the keys aren't wanted elsewhere: not while the pause menu
        // is open, and not while the full-screen Planet View is up (it has its own map). Selecting a
        // planet does not block panning — the old mini-map tile cursor that used to claim WASD is gone,
        // so a selected planet pans just like a selected star.
        //
        // FOLLOWING NO LONGER BLOCKS IT EITHER, and that is the point. This used to read
        // `!following && ...` on the reasoning that the camera is locked to the body and you release it
        // with F or by clicking away. But HandlePanning's first act is to release the follow, so the gate
        // was preventing the very code written to handle this case from ever running: a player watching a
        // world and pressing W got nothing at all, with no hint that some other key was the way out.
        //
        // Pressing a direction IS the player asking for the camera, and it is answered by handing it to
        // them and moving that way in the same frame. ClearFocus carries the zoom over rather than the
        // camera's world height (see EndFollowRebase), so the view does not lurch on the way out.
        // ...and not while TYPING (2026-10-09): naming a world "Westwater" used to fly the camera off it,
        // because every W, A, S and D in the name was also a pan key.
        bool typing = UIFactory.IsTypingInField();
        // ...and not while the SHIP DESIGNER is open (2026-12-14): its View 3D orbits on WASD and its board
        // nudges the design on the arrow keys, and both used to pan the galaxy behind the window too.
        bool designerOpen = ShipDesignerWindow.Instance != null && ShipDesignerWindow.Instance.IsOpen;
        bool canPan = !menuOpen && !planetViewOpen && !typing && !designerOpen;
        if (canPan) { HandleDragPan(); HandlePanning(); }
        else { panVel = Vector3.zero; EndDragPan(false); }   // a coast must not resume when the menu closes

        // Rotation is allowed even while following a body — spinning around what you are watching is the
        // main reason to want it. Blocked only by a modal menu, the full-screen Planet View, and typing.
        if (!menuOpen && !planetViewOpen && !typing) HandleRotationInput(!designerOpen);   // the designer's Q / E zoom it
        else yawVel = 0f;

        // CAMERA FEEL (2026-12-18, docs/camera.md): double-click to fly, Alt+1..5 bookmarks, eased yaw glides.
        if (canPan) { HandleDoubleClick(); HandleBookmarks(); }
        StepYawGlide();

        // Wheel-zoom the WORLD only when the wheel isn't wanted elsewhere: not while a modal menu is open,
        // not while the full-screen Planet View is up (its own map owns the wheel there), and — the fix for
        // the weird double action — not while the cursor is over a SCROLLABLE menu, which consumes the wheel
        // to scroll itself. Over a NON-scrolling panel the wheel still zooms the world behind it.
        //
        // POLISH (2026-12-09): the UI question is only asked on a frame the wheel actually moved. It is an
        // EventSystem.RaycastAll plus a GetComponentInParent walk per hit, and asking it every frame of the
        // game to answer a question about a wheel that is not turning was pure waste. And a real WINDOW
        // (anything built by UIFactory.Window) now keeps the wheel even when its content fits — scrolling
        // over the Inspector and having the galaxy lurch behind it read as the window being broken. Small
        // HUD readouts that are not windows still let the wheel through.
        if (Input.GetAxis("Mouse ScrollWheel") != 0f)
        {
            bool overScroller = UIScroll.PointerOverScroller() || UIScroll.PointerOverWindow();
            if (!menuOpen && !planetViewOpen && !overScroller) HandleHeightChange();
            else if (ZoomLog)
                Debug.Log($"[Zoom] scroll IGNORED — menuOpen={menuOpen} planetView={planetViewOpen} overScroller={overScroller}.");
        }

        // F9 = dump the whole zoom chain. See LogZoomReport.
        if (Input.GetKeyDown(KeyCode.F9))
        {
            ZoomLog = !ZoomLog;
            LogZoomReport(ZoomLog ? "logging ON" : "logging OFF (final report)");
        }

        // Home = pull back to the whole galaxy. A one-key way to see the entire map.
        // Not while the Planet View is up: there Home (and F, below) fit the map pane under the cursor,
        // and flying the galaxy camera off behind the window would answer the key twice.
        // ...and not while the ship designer is open: there Home resets the designer's own 3D camera, and F / Q
        // frame and zoom it (ShipDesignerWindow.CameraKeys) — the galaxy behind the window must not move too.
        if (!menuOpen && !planetViewOpen && !designerOpen && Input.GetKeyDown(KeyCode.Home)) ViewWholeGalaxy();

        // F = focus the current selection (fly to it and lock on). Selection no longer auto-focuses the
        // camera, so this and the Inspector's "Focus" button are how you deliberately fly to a body/star.
        // A selected planet goes through PlanetUI.Selected; a selected star/facility/etc. through the
        // Inspector's current subject. Suppressed while typing into a text field so renaming a world (or a
        // save name) doesn't yank the camera.
        // Q used to be a second focus key; since 2026-12-18 Q / E turn the view in every camera (docs/camera.md).
        if (!menuOpen && !planetViewOpen && !designerOpen && !UIFactory.IsTypingInField() && Input.GetKeyDown(KeyCode.F))
        {
            // SHIPS FIRST. Selecting a ship is the most immediate "I mean that one" the game has, and
            // until now F ignored it entirely: it looked at the selected WORLD, and a player who had
            // just clicked a scout got the camera flown to whichever planet happened to still be
            // selected underneath — the wrong subject, confidently.
            if (UnitSelection.Selected.Count > 0)
                FocusUnit(UnitSelection.Selected[0]);
            else
            {
                var sel = PlanetUI.Selected;
                if (sel != null && sel.visualObject != null)
                    FocusAndZoom(sel.visualObject.transform, sel.surfaceSize, true);
                else
                    InspectorWindow.Instance?.FocusCurrent();   // a selected star / facility / etc.
            }
        }

        SmoothHeightMovement();   // identical zoom smoothing whether following or not
        KeepCameraAngle();
        UpdateClipPlanes();       // the view volume has to keep up with the zoom, or the galaxy vanishes
    }

    // ============================================================================================
    // THE SYSTEM FOG OF WAR, FOR THE CAMERA — REMOVED (2026-12-09)
    //
    // This used to hold the zoom just above system view while the camera looked into an unexplored
    // system, and soften pans into its circle, so the camera could never centre that system's star. The
    // owner asked for the barrier to go: any system may be zoomed into, and an unexplored one is simply
    // drawn as its fogged version — the star and its name, at most a giant's black silhouette
    // (VisibilityService.Apply). The fog is now purely a question of what is DRAWN, so nothing on this
    // rig knows about it any more.
    // ============================================================================================

    // ---- Following a SHIP -----------------------------------------------------------------------
    //
    // A ship cannot be followed by Transform the way a world can. A world's visualObject lives for as
    // long as the galaxy is drawn; a ship's token or hull is destroyed and rebuilt by
    // UnitTokenRenderer/UnitModelRenderer every time the fleet changes — a ship built, a ship lost, a
    // ship graduating from a billboard to a real mesh. A camera holding the old Transform would go
    // fake-null and silently stop tracking, usually seconds after the player asked it to.
    //
    // So a ship is followed by IDENTITY, and its transform is re-resolved each frame through
    // UnitVisuals, which is the one place that knows which renderer currently owns it.
    public Unit followUnit;

    /// Lock the camera onto a ship and keep it there.
    public void FocusUnit(Unit u, bool follow = true)
    {
        if (u == null) return;
        var t = UnitVisuals.TransformOf(u);
        if (t == null) return;

        followUnit = follow ? u : null;
        FocusAndZoom(t, ShipFrameHint, follow);
    }

    /// How much room to leave around a followed ship. Ships are tiny next to a world, and framing one
    /// by its own bounds would put the camera close enough that its own drive flare fills the screen.
    const float ShipFrameHint = 3f;

    static readonly PerfSection PerfLateUpdate = PerfProbe.Section("CameraController.LateUpdate");   // PerfOverlay / Unity Profiler
    private void LateUpdate()
    {
        using var perf = PerfLateUpdate.Measure();
        // See Update: the sequence owns the camera outright while it runs (and so does fly mode).
        if (OtherCameraOwner()) { precise = false; haveRenderRel = false; return; }

        // A followed SHIP's transform is re-resolved every frame — see followUnit. Done before the
        // follow test below so a ship whose token was rebuilt this frame is picked straight back up
        // rather than dropping the follow for a frame (which reads as a stutter).
        if (followUnit != null)
        {
            var live = UnitVisuals.TransformOf(followUnit);
            if (live != null) followTarget = live;
            else
            {
                // No transform this frame. That is normal for one frame while a renderer rebuilds, so
                // the camera only lets go once the ship is genuinely gone from the fleet — destroyed,
                // or scrapped. Walked by hand rather than with Contains: Units is an IReadOnlyList,
                // which has no Contains without pulling in LINQ.
                bool alive = false;
                var um = UnitManager.Instance;
                if (um != null)
                    foreach (var u in um.Units) if (u == followUnit) { alive = true; break; }
                if (!alive) ClearFocus();   // clears followUnit too
            }
        }

        // LOCAL GRAVITY: keep the ridden body's transform current (a galaxy rebuild replaces it), and let go
        // if it stops being drawn — hidden, fogged, or the whole system view switched off at galaxy zoom.
        if (gravityBody != null)
        {
            var gv = gravityBody.visualObject;
            if (gv == null || !gv.activeInHierarchy || BodyConcealed(gravityBody)) ExitLocalGravity(false);
            else followTarget = gv.transform;
        }
        UpdateLocalGravityTransitions();

        // Re-place the camera on the followed body after orbits move it.
        if (following && followTarget != null)
        {
            // ROTATION FIRST. The placement below projects back along `transform.forward`, so it has to
            // read this frame's orientation — otherwise spinning the view while following solves the
            // position against the previous frame's bearing, and the body slides off centre for as long
            // as you keep rotating.
            KeepCameraAngle();

            // What the camera looks at: the subject itself, or — in local gravity — the point the player
            // has panned to, held in the body's own moving frame.
            // A followed SHIP is tracked at its hull's visual centre through a critically damped spring
            // with velocity feed-forward (CameraFollowShip, 2026-12-10): no lag at speed, no shake from its
            // jinks, a short blend or a cut across a jump. Worlds and stars are still placed exactly.
            // `lookOff` is the same look point as an offset from the subject, worked out in SMALL numbers
            // (the ship spring's own offset, the pan within a well), for the precise render frame.
            Vector3 lookOff = Vector3.zero;
            Vector3 look;
            if (followUnit != null && gravityBody == null)
            {
                look = CameraFollowShip.Look(followUnit, followTarget, SlantRange);
                lookOff = CameraFollowShip.LookOffset(followTarget);
            }
            else look = followTarget.position;
            if (gravityBody != null)
            {
                RideGravity(look);
                look.x += gravityPan.x;
                look.z += gravityPan.y;
                lookOff.x += gravityPan.x;
                lookOff.z += gravityPan.y;
            }

            Vector3 rel = lookOff - transform.forward * SlantRange;
            if (lockBlend < 1f)
            {
                // Gliding onto a fresh zoom lock: the camera's offset from the follow pose, captured on
                // the first frame, shrinks to nothing along a smoothstep. Measured from the pose rather
                // than eased in world space, so it rides along with a moving planet and lands exactly.
                Vector3 want = look - transform.forward * SlantRange;
                if (lockBlend <= 0f) lockOffset = transform.position - want;
                lockBlend = Mathf.Min(1f, lockBlend + Time.unscaledDeltaTime * lockBlendRate);
                float s = lockBlend * lockBlend * (3f - 2f * lockBlend);
                transform.position = want + lockOffset * (1f - s);
                rel += lockOffset * (1f - s);
                ClearAnchor();
            }
            else PlaceAtConstantDistance(look);
            renderRel = rel;
            haveRenderRel = true;
            renderRelFrame = Time.frameCount;
            UpdatePrecise(followTarget.position, SlantRange);
        }
        else { RideOut(); haveRenderRel = false; precise = false; }
    }

    /// Put the camera exactly `SlantRange` away from `worldPos`, along its own view direction.
    ///
    /// THIS IS WHY A FOLLOWED PLANET NO LONGER SWELLS AND SHRINKS AS IT ORBITS.
    ///
    /// The old path called FocusOn, which holds the camera's CURRENT height and slides x/z until the
    /// view ray meets the body — so the camera-to-body distance came out as `(body.y - camera.y) /
    /// forward.y`. An orbit is inclined, so a planet's world Y swings once per lap, and that swing landed
    /// straight in the distance. Apparent size goes as 1/d, so the planet grew on the near side of its
    /// orbit and shrank on the far side.
    ///
    /// FollowPlaneY was an attempt at this: it aimed the height LERP at `body.y + targetHeight`. But a
    /// lerp only ever chases — it lags a continuously moving target by an amount proportional to how fast
    /// the target moves, and the residual error is exactly the wobble it was meant to remove. Worse, the
    /// lerp runs in Update while the body is moved elsewhere in the frame, so the height was solved
    /// against a position the body had already left.
    ///
    /// Solving for DISTANCE instead removes the problem rather than damping it. The camera is placed a
    /// fixed slant range back along its own forward vector, so the distance is constant BY CONSTRUCTION
    /// — independent of the body's height, of frame ordering, and of how fast it is moving. A planet
    /// holds precisely the size the zoom asked for, all the way around its orbit, on both sides.
    void PlaceAtConstantDistance(Vector3 worldPos)
    {
        ClearAnchor();   // same reasoning as FocusOn: a stale zoom anchor would drag the view off centre
        transform.position = worldPos - transform.forward * SlantRange;
    }

    /// The camera-to-subject distance implied by the current zoom.
    ///
    /// `heightNow` is the zoom expressed as height above the subject; the camera looks down at a fixed
    /// Pitch, so the straight-line distance is that height over sin(Pitch). Reading the SMOOTHED height
    /// rather than `targetHeight` keeps the scroll wheel's ease intact — zooming still glides, it just
    /// glides along the view axis instead of down the world Y axis.
    float SlantRange
    {
        get
        {
            float h = Mathf.Max(minHeight * 0.25f, smoothHeight);
            return h / Mathf.Sin(Pitch * Mathf.Deg2Rad);
        }
    }

    // Snap onto an object and zoom until it FILLS the view — a small moon gets a close look, a giant
    // gets a wider one, automatically. See FillHeight for how close, and why.
    //
    // `objectSizeHint` is now only a fallback. It used to be the whole calculation
    //     targetHeight = 3.5 + objectSize * 0.45   (clamped 3.5 .. 22)
    // which was wrong twice over. First, callers disagreed about what it MEANT: bodies passed
    // surfaceSize (a gameplay number, 3-28), the star passed lossyScale.x (a world diameter), tokens
    // passed a literal 3 — all fed to one formula as if they were the same unit. Second, a planet is
    // only ~0.6-2.2 world units across, so parking the camera 9.8 units up left it a speck.
    //
    // The object's real size is a property of the object, so we measure it: renderer bounds first,
    // falling back to scale, and only then to the hint.
    public void FocusAndZoom(Transform target, float objectSizeHint, bool follow)
    {
        // Already watching this exact body? Then this is a re-focus, not a new one — keep the distance the
        // player has settled on rather than re-framing them.
        //
        // Re-framing is what made editing a planet's orbit appear to zoom the camera: anything that
        // re-focused the same body (a notification, a rebuilt panel, a second press of Focus) recomputed
        // the framing height from the body's current reach and eased there, so the view jumped even though
        // nothing about the subject had changed. Re-centring is always wanted; re-zooming almost never is.
        bool reFocus = following && followTarget == target && target != null;
        // An explicit focus is the player's own follow, not a ship zoom lock.
        autoLocked = false;
        lockBlend = 1f;

        // Following a WORLD (planet or moon) is LOCAL GRAVITY: the same ride the zoom enters, so panning
        // keeps riding with it and zooming out to system distance lets go. Stars and ships stay plain
        // follows (panning releases them).
        var focusPc = target != null ? target.GetComponent<PlanetClick>() : null;
        CelestialBody gravityTo = follow && focusPc != null && focusPc.data != null
                                  && ZoomFieldRules.LocalRadius(focusPc.data) > 0f ? focusPc.data : null;

        // Rebase the zoom if this call is what STOPS the follow. `targetHeight` is body-relative while
        // following, so releasing without re-expressing it in world terms lurches the camera by the
        // body's whole Y offset. Same reasoning as ClearFocus.
        if (following && !follow)
        {
            if (gravityBody != null) ExitLocalGravity(false);
            else EndFollowRebase();
        }

        followTarget = target;
        following = follow;
        gravityBody = gravityTo;
        gravityPan = Vector2.zero;
        panGlide = false;
        haveGravAnchor = false;
        rideFrom = null;
        rideBlend = 1f;
        gravitySuppress = null;
        if (gravityTo != null) gravityLast = target.position;

        if (reFocus)
        {
            // Re-centre on the world: in local gravity that is gliding the panned look point home.
            if (gravityTo != null) { lockBlend = 0f; lockBlendRate = FocusGlideRate; }
            else FocusOn(target.position);
            return;
        }

        float radius = WorldRadius(target, objectSizeHint);
        // For a PLANET, frame its whole neighbourhood — the planet AND its moons / orbiting stations —
        // rather than filling the screen with just the globe (which read as "too zoomed in"). Use the
        // system's orbital reach (its outermost moon); for a moonless world still pull back a couple of
        // radii so there's room to see whatever is in orbit around it. The zoom FLOOR is unchanged (it's
        // still the planet's own surface), so you can hand-zoom right down onto it afterwards — even during
        // an orbit migration: focus follows the planet and zoom is bounded only by the planet's surface and
        // the galaxy ceiling, never by keeping the star in view, so you can zoom right in as it moves.
        var pc = target != null ? target.GetComponent<PlanetClick>() : null;
        if (pc != null && pc.data != null)
            radius = Mathf.Max(OrbitSafety.SystemReach(pc.data), radius * 2.2f);

        targetHeight = Mathf.Clamp(FillHeight(radius), minHeight, maxHeight);
        if (target == null) return;

        // GLIDE, DON'T CUT (2026-12-09). Focus used to teleport X/Z onto the subject on the click frame and
        // only ease the height, so F, the Inspector's Focus button and every notification jump read as a
        // hard cut. Within glide range the camera now flies there: a FOLLOW starts the same lock glide the
        // zoom lock uses (LateUpdate eases from the current pose onto the follow pose, riding along with a
        // moving planet), and a non-follow focus lets the anchored ease carry X, Y and Z together. Beyond
        // glide range — across the galaxy at planet zoom — a fly-over would be a smear through every
        // system in between, so that keeps the old cut.
        if (WithinGlide(target.position, targetHeight))
        {
            if (follow)
            {
                ClearAnchor();
                panVel = Vector3.zero;
                // The zoom is measured from the subject while following (see BeginAutoLock).
                smoothHeight = Mathf.Max(minHeight, transform.position.y - target.position.y);
                lockBlend = 0f;
                lockBlendRate = FocusGlideRate;
            }
            else AnchorOnCentre(target.position, targetHeight);
            return;
        }

        FocusOn(target.position);

        // Aim the EASE at the target as well, not just the snap.
        //
        // FocusOn centres the target for the height the camera is at RIGHT NOW. The height then eases to
        // targetHeight while x/z sit still — and the point the camera looks at is a function of its
        // height, so the target slides off centre as the zoom comes in. It ends up framed at the size you
        // asked for and no longer under the middle of the screen.
        //
        // Following hid this: LateUpdate re-centres a followed body every frame, so it's corrected
        // continuously. Stars pass follow=false, nothing re-centred them, and clicking a star zoomed
        // toward where it USED to be — which is the "doesn't zoom in on the star correctly" bug.
        //
        // Same anchor the cursor zoom uses (see HandleHeightChange), aimed at the screen centre instead
        // of the pointer: solve where the camera must be at targetHeight for the target to be centred,
        // and let the one easing carry x, y and z there together.
        if (!follow) AnchorOnCentre(target.position, targetHeight);
    }

    /// Frame a body IMMEDIATELY — no ease, no travel, already there on the next frame.
    ///
    /// For the loading screen's handoff, where the camera has to be sitting on the real homeworld
    /// before the panel covering it dissolves. Anything that eased would be halfway to the planet at
    /// the moment it became visible, which is precisely the cut the handoff exists to avoid.
    public void SnapFocus(Transform target, bool follow, float screenFraction = 0f)
    {
        if (target == null) return;

        FocusAndZoom(target, 0f, follow);
        // FocusAndZoom may have started a glide; a snap is the one caller that must not have one.
        lockBlend = 1f;
        ClearAnchor();

        // Optional TIGHT framing, for the handoff: make the planet occupy a given fraction of the
        // viewport height, so it lands at the same apparent size as the image being cross-faded out.
        //
        // FocusAndZoom's normal answer for a planet is to frame its whole neighbourhood — the world plus
        // its moons' orbits — which is right when the player clicks Focus and wrong here, where the
        // target is a specific on-screen size. The solve: a body of radius R fills fraction f of a
        // viewport of vertical FOV V at distance d = R / tan(f * V / 2); the rig's height relates to
        // that distance by h = d * sin(Pitch).
        if (screenFraction > 0.001f)
        {
            float r = WorldRadius(target, 0f);
            var cam = GetComponent<Camera>();
            float vfov = cam != null ? cam.fieldOfView : 60f;
            // ONE solve, shared with the genesis sequence — see GenesisCamera.DistanceForFraction for
            // the derivation. This used to be `r / tan(f·V/2)`, which treats screen height as
            // proportional to ANGLE; perspective is linear in tan, so that came out ~9% short at a 60°
            // FOV. It matters here more than anywhere: this framing exists to match an apparent size
            // across a cut, and both sides have to compute it the same way or the cut pops.
            float d = GenesisCamera.DistanceForFraction(r, vfov * Mathf.Deg2Rad, screenFraction);
            targetHeight = Mathf.Clamp(d * Mathf.Sin(Pitch * Mathf.Deg2Rad), minHeight, maxHeight);
        }

        // Complete the ease BY HAND rather than letting Update glide into it. This is the one moment
        // that has to match exactly — the loading finale cross-fades into it — so the camera is placed
        // at its final pose in a single step.
        //
        // RebaseZoom collapses the ease so the placement below is solved against the height that was
        // just computed, not the one the camera is drifting away from.
        RebaseZoom(targetHeight);
        haveAnchor = false;          // no pending anchor to drag the view off centre afterwards

        if (following && followTarget != null)
        {
            // Exactly the placement the follow uses every frame, so the very first followed frame is
            // identical to the handoff frame and the cut cannot pop.
            PlaceAtConstantDistance(target.position);
        }
        else
        {
            var p = transform.position;
            p.y = targetHeight;
            transform.position = p;
            FocusOn(target.position);
        }
    }

    /// Point the ease at `worldPos` being centred once the camera reaches `atHeight`.
    void AnchorOnCentre(Vector3 worldPos, float atHeight) => AnchorOnCentre(worldPos, atHeight, transform.forward);

    void AnchorOnCentre(Vector3 worldPos, float atHeight, Vector3 f)
    {
        if (f.y > -0.0001f) return;              // not looking down: nothing to solve
        float kx = f.x / f.y, kz = f.z / f.y;    // same xz/y slope the cursor anchor uses
        anchorXZ = new Vector2(worldPos.x + atHeight * kx, worldPos.z + atHeight * kz);
        haveAnchor = true;
        panVel = Vector3.zero;
    }

    // ============================================================================================
    // HOW CLOSE "FOCUS ON THIS" GETS — expressed as a multiple of the object's own radius.
    //
    // The whole geometry, once, so these numbers can be read rather than guessed at:
    //   camera distance    d = h / sin(Pitch)          (Pitch = 55, so d = 1.221 * h)
    //   angular size       a = 2 * asin(R / d)
    //   the SURFACE is at  d = R,  i.e.  h = R * sin(55) = 0.819 * R   <- a hard wall
    //
    //   h = 2.01R -> 48 deg -> fills  81% of the 60 deg FOV   (what this used to do)
    //   h = 1.30R -> 78 deg -> fills 130%                     (overflows the screen)
    //   h = 1.00R -> 110 deg -> fills 183%
    //   h = 0.82R -> the camera is touching the surface
    //
    // 2.01R was the old "fill 80% of the FOV" target, and 80% of the screen is exactly the framing you
    // want to start zooming in FROM, not to land on. Worse, it made clicking a body you were already
    // close to PULL THE CAMERA BACK to it — you'd zoom in by hand, click the planet to look at it, and
    // get yanked away. Landing above 1.0R means every focus overflows the view: the body is the screen.
    //
    // Small things get proportionally closer still. A moon at 1.0R and a gas giant at 1.3R both overfill
    // the view, but the moon lets you right down onto it — which is what "even more zoomed in for
    // smaller planets and moons and ships" means, and it can't come from a single multiplier, because a
    // single multiplier IS proportional and would treat them identically.
    // ============================================================================================

    const float FocusKSmall = 1.00f;   // R <= FocusRSmall: nearly on the surface
    const float FocusKLarge = 1.30f;   // R >= FocusRLarge: still overflows the screen
    const float FocusRSmall = 0.2f;    // a ship token / small moon
    const float FocusRLarge = 1.3f;    // a gas giant

    /// The height at which an object of this radius FILLS the view (and then some).
    public float FillHeight(float radius)
    {
        float k = Mathf.Lerp(FocusKSmall, FocusKLarge,
                             Mathf.InverseLerp(FocusRSmall, FocusRLarge, radius));
        return radius * k;
    }

    /// An object's actual radius in world units. Bounds are authoritative (they account for children
    /// and any scaling); lossyScale is the fallback; the caller's hint is the last resort.
    public static float WorldRadius(Transform t, float hint = 1f)
    {
        if (t != null)
        {
            // Measure the BODY, not its decorations. GetComponentsInChildren would pull in the atmosphere
            // shell, floating labels, fog, AND the orbit-ring LineRenderer — which spans the whole orbit,
            // tens of units across. Encapsulating those set the zoom floor way out at the orbit's scale, so
            // you could never zoom in on the planet at all — the "zoom is broken when a planet is focused"
            // bug. The body's OWN renderer (or, failing that, its transform scale, which is set to the body
            // size) is the true radius, and it excludes every child decoration.
            // The first NON-LINE renderer on the body itself — its sphere mesh. Skipping LineRenderer /
            // TrailRenderer guards against a stray line component (e.g. a prefab's leftover world-space
            // ring) being measured instead of the body, which would blow the radius up to orbit scale and
            // stop you zooming in at all.
            Renderer own = null;
            foreach (var rr in t.GetComponents<Renderer>())
                if (rr != null && !(rr is LineRenderer) && !(rr is TrailRenderer)) { own = rr; break; }
            if (own != null)
            {
                var e = own.bounds.extents;
                float r = Mathf.Max(e.x, Mathf.Max(e.y, e.z));
                if (r > 0.0001f) return r;
            }
            float s = t.lossyScale.x * 0.5f;
            if (s > 0.0001f) return s;
        }
        return Mathf.Max(0.25f, hint * 0.5f);
    }

    // Jump to a world position at a chosen height (used by the galaxy view's "Go to system").
    //
    // Glides there when the trip is short enough to read as a camera move (see WithinGlide), and cuts
    // otherwise — "Go to system" from the galaxy view and the System / Galaxy view buttons now fly.
    public void JumpTo(Vector3 worldPos, float height)
    {
        float h = Mathf.Clamp(height, minHeight, maxHeight);
        if (WithinGlide(worldPos, h)) { GlideTo(worldPos, h); return; }
        ClearFocus();
        RebaseZoom(h);
        var p = transform.position; p.y = targetHeight; transform.position = p;
        FocusOn(worldPos);
    }

    /// Ease the camera so `worldPos` ends up centred at `height` — X, Y and Z on the one zoom easing,
    /// which (being log-space, see SmoothHeightMovement) pans early on the way in and late on the way out.
    public void GlideTo(Vector3 worldPos, float height)
    {
        ClearFocus();
        targetHeight = Mathf.Clamp(height, minHeight, maxHeight);
        AnchorOnCentre(worldPos, targetHeight);
    }

    /// GlideTo that also turns the view to bearing `toYaw` on the way (Home, bookmarks). The anchor is
    /// solved for the FINAL bearing, and StepYawGlide eases the yaw there at the zoom's own rate, so the
    /// turn and the flight arrive together with no snap at either end.
    public void GlideTo(Vector3 worldPos, float height, float toYaw)
    {
        ClearFocus();
        targetHeight = Mathf.Clamp(height, minHeight, maxHeight);
        BeginYawGlide(toYaw);
        AnchorOnCentre(worldPos, targetHeight, Quaternion.Euler(Pitch, toYaw, 0f) * Vector3.forward);
    }

    /// Re-centre on `worldPos` at the current zoom, gliding when it is near enough, cutting when not.
    public void GlideCentre(Vector3 worldPos)
    {
        if (WithinGlide(worldPos, targetHeight)) { GlideTo(worldPos, targetHeight); return; }
        ClearFocus();
        FocusOn(worldPos);
    }

    /// Is `worldPos` close enough to the current view centre to fly to rather than cut? Measured in
    /// camera heights (so it scales with the zoom) with an absolute floor of about one large system, so a
    /// hop between worlds of one system always glides.
    bool WithinGlide(Vector3 worldPos, float toHeight)
    {
        Vector3 look = GroundAtScreenCentre();
        float dx = worldPos.x - look.x, dz = worldPos.z - look.z;
        float reach = Mathf.Max(Mathf.Max(transform.position.y, toHeight) * GlideMaxTravel, GlideMinReach);
        return dx * dx + dz * dz <= reach * reach;
    }

    const float GlideMaxTravel = 8f;      // camera heights
    const float GlideMinReach = 400f;     // world units: about one large system across
    /// How fast a Focus glide lands, in lock-blend units per second (~0.55 s).
    const float FocusGlideRate = 1.8f;

    public float Height => transform.position.y;

    /// Adopt whatever pose the camera is in right now as the rig's own resting state.
    ///
    /// Called when the genesis sequence hands the camera back without naming a subject. `targetHeight`
    /// is the zoom, and it is what Update eases toward — so if it still held the value it had before the
    /// sequence, the very first frame of player control would glide the camera away from the shot the
    /// intro just spent thirty seconds composing.
    public void SyncToCurrentPose()
    {
        RebaseZoom(transform.position.y);
        following = false;
        followTarget = null;
        followUnit = null;
        haveAnchor = false;
        lockBlend = 1f;
        panVel = Vector3.zero;
        gravityBody = null;
        haveGravAnchor = false;
        rideFrom = null;
        rideBlend = 1f;
        gravitySuppress = null;
        panGlide = false;
        yawGlide = false;
        yawVel = 0f;
        EndDragPan(false);
    }

    /// Same rebase as ClearFocus when it turns following OFF — the reference plane the zoom is measured
    /// from is changing, so the height has to be re-expressed in the new one or the camera jumps.
    public void SetFollow(bool on)
    {
        if (!on && following)
        {
            if (gravityBody != null) ExitLocalGravity(false);
            else EndFollowRebase();
        }
        following = on;
    }

    /// A click on empty map: drop a star / ship follow, but never LOCAL GRAVITY — riding a planet ends by
    /// zooming out to system distance or panning off its well, not by clicking the space inside it.
    public void ReleaseFocus()
    {
        if (gravityBody != null) return;
        ClearFocus();
    }

    /// Hand the camera back to free-look without moving what is on screen.
    ///
    /// THE NAIVE VERSION — `RebaseZoom(transform.position.y)` — DROPS THE CAMERA ONTO THE ECLIPTIC.
    ///
    /// While following, the camera sits at `body.y + smoothHeight`, and a body's Y is SIGNED: an orbit is
    /// inclined, so it spends half of every lap below the plane (planets ±7°, moons ±15°, and the orbit
    /// panel allows ±45° plus a ±10 vertical offset). Zoomed in on a world, `smoothHeight` is under a
    /// unit — so on that half of the orbit the camera's own Y is NEGATIVE. Clamping it into
    /// [minHeight, maxHeight] turned that into 0.04, and free-look then eased the camera from, say, −6 up
    /// to 0.04: the planet leaves the frame entirely and the view ends up lying on the ecliptic pointing
    /// at nothing. Clicking empty space over a world on the low half of its orbit did that.
    ///
    /// So the ZOOM is what carries over, not the camera's world height. The camera is lifted to that
    /// height and re-centred on the same subject, which keeps the framing and leaves a legal free-look
    /// state. The one visible difference is a small size change equal to the body's Y offset — which is
    /// simply free-look's own geometry, arriving at the moment the player asked to leave follow.
    void EndFollowRebase()
    {
        // Released MID-GLIDE (a pan or a click-away in the half-second after Focus): the camera is still
        // between where it was and the subject, so re-centring on the subject would finish the glide in
        // one frame. Keep the pose it is in and carry its height over instead.
        if (lockBlend < 1f && transform.position.y > minHeight)
        {
            RebaseZoom(transform.position.y);
            return;
        }

        Vector3 subject = followTarget != null ? followTarget.position : Vector3.zero;

        RebaseZoom(smoothHeight);     // the zoom the player chose, not where the orbit happened to be
        var p = transform.position;
        p.y = targetHeight;
        transform.position = p;

        if (followTarget != null) FocusOn(subject);
    }
    public bool IsFollowing => following;
    /// Stop following, and REBASE the zoom on the way out.
    ///
    /// While following, the camera's world Y is wherever the constant-distance placement puts it — which
    /// depends on where the body is in its orbit, and is NOT the zoom. Drop `following` without rebasing
    /// and the free-look path immediately starts easing the camera's Y toward `targetHeight` as an
    /// absolute world height, so it lurches by the body's entire Y offset — up to ±5 units for an inner
    /// world and ±18 for an outer one. Zoomed right in, where the ground distance is well under a unit,
    /// that is the camera violently jumping the instant you press Unfollow or click empty space.
    ///
    /// Carrying the ZOOM over — rather than the camera's world height, which is signed and can be
    /// negative — means the framing survives and the camera stays legal. See EndFollowRebase.
    public void ClearFocus()
    {
        if (gravityBody != null) ExitLocalGravity(false);   // keeps the pose exactly (see there)
        else if (following) EndFollowRebase();
        autoLocked = false;
        lockBlend = 1f;
        following = false;
        followTarget = null;
        followUnit = null;   // or the next LateUpdate would re-acquire the ship we just released
        rideFrom = null;     // an explicit camera move: no leftover drift from a well we left earlier
        rideBlend = 1f;
    }

    private void HandlePanning()
    {
        // Raw (no built-in smoothing) so the speed depends only on our unscaled multiplier.
        float h = Input.GetAxisRaw("Horizontal");
        float v = Input.GetAxisRaw("Vertical");
        // Screen-edge pan (Settings, off by default), not while a drag owns the mouse.
        if (!grabbing && !dragRotating)
        {
            Vector2 edge = CameraPrefs.EdgePanInput();
            h = Mathf.Clamp(h + edge.x, -1f, 1f);
            v = Mathf.Clamp(v + edge.y, -1f, 1f);
        }

        // Unscaled time so panning speed is constant regardless of the simulation speed (and works
        // while paused). Scale with height so panning stays usable when zoomed far out — the cap is
        // generous enough to cross the whole galaxy at galaxy-scale zoom without feeling glacial.
        //
        // EASED (2026-12-09). The camera used to go from rest to full speed and back on the key frame,
        // which reads as a stutter at the start and a hard stop at the end of every pan. It now eases its
        // velocity toward the wanted one — a short ramp in, a slightly longer coast out — so WASD glides.
        // Diagonals are normalised (W+D used to be 41% faster than W), and Shift doubles the speed.
        Vector3 wantVel = Vector3.zero;
        if (h != 0f || v != 0f)
        {
            // Panning is the player saying where to look, which overrides where the zoom was heading.
            // Without this the anchor keeps easing X/Z back and WASD fights it.
            ClearAnchor();
            yawGlide = false;
            panGlide = false;

            // It also RELEASES a followed body. LateUpdate re-centres on the follow target every frame,
            // so panning while following is a fight the player cannot win — they push the view off the
            // planet and it snaps straight back. This matters now that a new game opens already following
            // the homeworld around its orbit: the first WASD press is the moment the player takes over,
            // and it has to actually hand them the camera.
            //
            // EXCEPT IN LOCAL GRAVITY (2026-12-09): there the pan moves the look point WITHIN the body's
            // moving frame (gravityPan), and the ride only ends when the look point leaves the well
            // (CheckGravityPanExit). A cursor-anchored zoom still easing is dropped, like the free one.
            if (gravityBody != null) haveGravAnchor = false;
            else if (following) ClearFocus();

            // SLOWER WHEN CLOSE (2026-10-09). Pan speed keeps falling with the zoom: a close-up nudges,
            // the galaxy view still sweeps. The floor is now low enough (0.015) that it no longer binds
            // above the free-look floor, so the speed in SCREENS per second is the same at every height.
            float heightFactor = Mathf.Clamp(PanRefHeight / 20f, PanCloseFloor, 200f);
            bool fast = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);

            // Rotated into the camera's own bearing, so W is always "away from the viewer" whichever way
            // the view has been spun.
            Vector3 dir = Vector3.ClampMagnitude(new Vector3(h, 0f, v), 1f);
            wantVel = Quaternion.Euler(0f, yaw, 0f) * dir * (panSpeed * heightFactor * (fast ? 2f : 1f) * CameraPrefs.PanSpeed);
        }
        else if (panVel.sqrMagnitude == 0f) return;

        // A focus started mid-coast owns the camera; the coast just stops. (Local gravity is the exception:
        // a pan there moves the look point in the body's frame — below.)
        if (following && gravityBody == null) { panVel = Vector3.zero; return; }

        float rate = wantVel.sqrMagnitude > 0f ? PanAccelRate : PanStopRate;
        panVel = Vector3.Lerp(panVel, wantVel, 1f - Mathf.Exp(-rate * Time.unscaledDeltaTime));
        // Settle to an exact stop once the coast is below a hundredth of the current pan speed.
        float stopAt = panSpeed * Mathf.Clamp(PanRefHeight / 20f, PanCloseFloor, 200f) * 0.01f;
        if (wantVel.sqrMagnitude == 0f && panVel.sqrMagnitude < stopAt * stopAt) { panVel = Vector3.zero; return; }

        if (gravityBody != null)
        {
            gravityPan.x += panVel.x * Time.unscaledDeltaTime;
            gravityPan.y += panVel.z * Time.unscaledDeltaTime;
            CheckGravityPanExit();
            return;
        }
        transform.Translate(panVel * Time.unscaledDeltaTime, Space.World);
    }

    /// The height pan speed scales with: the zoom above the ridden body in local gravity (the camera's
    /// world Y there includes the body's own orbital height), the camera's height otherwise.
    float PanRefHeight => gravityBody != null ? smoothHeight : transform.position.y;

    /// Current WASD pan velocity (world units / s), eased — see HandlePanning.
    Vector3 panVel;
    const float PanAccelRate = 16f;   // e-folds per second toward the held direction (~0.15 s to speed)
    const float PanStopRate = 11f;    // e-folds per second back to rest once released (~0.2 s coast)

    // Zoom is PROPORTIONAL: each notch changes the height by a percentage rather than a fixed amount.
    // A fixed step can't serve both a 4-unit close-up of a moon and a 2,500-unit galaxy view — it's
    // either unusably coarse up close or takes a hundred scrolls to pull back. This makes one scroll
    // feel the same at every scale, which is what actually lets you reach the whole map by hand.
    private void HandleHeightChange()
    {
        ApplyWheel(Input.GetAxis("Mouse ScrollWheel"));
    }

    /// One frame's wheel input (split out 2026-12-14 so the agent play-tests can drive the zoom exactly as
    /// the wheel does).
    public void ApplyWheel(float scroll)
    {
        if (scroll == 0) return;

        // scroll up -> factor < 1 -> closer. Settings' "Zoom speed" scales the step (2026-12-18).
        float factor = Mathf.Exp(-scroll * 6f * CameraPrefs.ZoomSpeed);
        float floor = ZoomFloor();
        float want = targetHeight * factor;
        float ceiling = ZoomCeiling();
        float got = Mathf.Clamp(want, floor, ceiling);

        if (ZoomLog)
        {
            // The line that matters: what the wheel ASKED for, what it GOT, and which limit ate the
            // difference. A dump of every value is a haystack; naming the binding constraint is the
            // answer. This one line, printed once, is what would have found the eight months the scene
            // was overriding maxHeight to 80 while this file said 120000.
            string why = got < want - 0.001f ? $"CLAMPED BY CEILING (ZoomCeiling={ceiling:F0}, maxHeight={maxHeight:F0})"
                       : got > want + 0.001f ? $"CLAMPED BY FLOOR (ZoomFloor={floor:F2})"
                       : "free";
            Debug.Log($"[Zoom] scroll={scroll:F3} x{factor:F2}  {targetHeight:F1} -> want {want:F1} -> got {got:F1}  [{why}]");
        }

        // SOFT ZOOM RESISTANCE (2026-12-14). "Blocks small accidental wheel nudges across boundaries while
        // allowing deliberate smooth transitions." A notch that would cross a level boundary (system <->
        // galaxy view, entering / leaving a world's or moon's local gravity) is BANKED instead: the camera
        // goes up to the boundary and stops there. Only when the bank reaches DesignBalance.zoomResistance
        // notches inside ZoomBankWindow does the crossing notch go through. See ZoomBoundaryAhead.
        int zoomSign = scroll > 0f ? 1 : -1;
        if (zoomSign != zoomBankSign || Time.unscaledTime - zoomBankTime > ZoomBankWindow) zoomBank = 0f;
        zoomBankSign = zoomSign;
        zoomBankTime = Time.unscaledTime;
        if (ZoomBoundaryAhead(scroll, got, out float hold))
        {
            float strength = DesignBalance.Current.zoomResistance;
            zoomBank += Mathf.Abs(scroll) / WheelNotch;
            if (strength > 0f && zoomBank < strength)
            {
                if (ZoomLog) Debug.Log($"[Zoom] boundary ahead: banked {zoomBank:F2} of {strength:F2} notches; holding at {hold:F1}");
                got = hold;
            }
            else zoomBank = 0f;   // crossed: the next boundary starts a fresh bank
        }

        // LOCAL GRAVITY (2026-12-09; replaced the 2026-10-09 planet zoom lock). Zooming in over a world's
        // gravity well enters it and the camera rides along with the world; zooming in over a moon's own
        // region inside it moves the ride to the moon; zooming back out past the exit height (with
        // hysteresis) hands moon -> planet -> free look. The cursor stays pinned in the body's frame.
        if (gravityBody != null)
        {
            // SCROLL DIVE (2026-12-14): centre-and-hold on the world under the cursor, then the surface.
            if (DiveWheel(scroll, ref got)) return;
            got = GravityWheel(scroll > 0f, got);
            if (gravityBody != null)
            {
                // `got` was clamped against the body ridden BEFORE any planet -> moon hand-over; re-clamp
                // against the one ridden now so a notch can't ease the camera inside the moon.
                targetHeight = Mathf.Max(got, ZoomFloor());
                if (lockBlend >= 1f && diveBody != gravityBody) SetGravityCursorAnchor();
                return;
            }
            // Left local gravity on this notch: `got` is a world height again; free look takes it below.
        }
        else if (scroll > 0f && !following)
        {
            if (TryEnterGravityOnZoom(got, out float gotRel))
            {
                targetHeight = gotRel;
                if (CursorOnBody(gravityBody)) BeginDiveLock(gravityBody);
                else SetGravityCursorAnchor();
                return;
            }
            // A loose ship (outside every well) under the cursor still locks, as before.
            if (TryAutoLockShip(got)) return;   // BeginAutoLock set the zoom
        }
        if (scroll < 0f && autoLocked && following && got > autoLockHeight * AutoReleaseFactor)
        {
            autoLocked = false;
            ClearFocus();
        }

        // Solve the cursor anchor ONCE, here, for the height we're heading to — rather than nudging the
        // camera sideways a little every frame on the way there. See SmoothHeightMovement.
        if (!following && ZoomToCursor && CursorGround(out Vector3 g, out float kx, out float kz))
        {
            // Ground under the cursor is  hit = pos - h * k  (k = dir.xz / dir.y), so the camera has to
            // be at  pos = hit + h * k  for that same ground to still be under the cursor at height h.
            anchorXZ = new Vector2(g.x + got * kx, g.z + got * kz);
            haveAnchor = true;
            panVel = Vector3.zero;   // a coasting pan would slide the anchored point out from under the cursor
        }

        targetHeight = got;
    }

    // ---- SOFT ZOOM RESISTANCE (2026-12-14) ------------------------------------------------------------
    // One wheel notch is ~x1.8 height, so a single stray nudge could swap the whole map to galaxy view or
    // drop the camera into a planet's gravity. The bank absorbs that nudge; a deliberate scroll (several
    // notches in quick succession, same direction) passes after zoomResistance notches. Reversing, or a
    // pause longer than ZoomBankWindow, empties the bank. zoomResistance 0 = off (old behaviour).
    float zoomBank;                    // notches banked against the boundary ahead
    float zoomBankTime = -10f;         // unscaled time of the last wheel input
    int zoomBankSign;                  // +1 zooming in, -1 out
    // 1.5 s, not 0.35 (2026-12-14 review): at 0.35 a player who scrolls one deliberate notch at a time
    // could NEVER cross a boundary, since every pause emptied the bank. A lone accidental nudge still
    // gets held; a second notch in the same direction within 1.5 s goes through.
    const float ZoomBankWindow = 1.5f;
    /// Input.GetAxis("Mouse ScrollWheel") per wheel notch at Unity's default sensitivity (exp(0.1 x 6) =
    /// the ~x1.8 per notch above). Trackpads deliver fractions of it, which bank as fractions.
    const float WheelNotch = 0.1f;
    /// How far past a boundary a held notch stops short of it (fraction of the boundary height).
    const float ZoomHoldMargin = 0.01f;

    /// Would this notch (heading to `got`, in the same frame as targetHeight) cross a level boundary? If so,
    /// `hold` is the furthest it may go without crossing (never further than the notch itself asked, and
    /// never backwards past where the zoom is already heading). Pure test: changes nothing.
    bool ZoomBoundaryAhead(float scroll, float got, out float hold)
    {
        hold = targetHeight;
        bool zoomIn = scroll > 0f;

        if (gravityBody != null)
        {
            if (lockBlend < 1f) return false;   // mid-glide: GravityWheel makes no hand-overs either
            if (!zoomIn)
            {
                // Leaving the ridden moon (to its planet) or planet (to free look): see GravityWheel.
                float exitH = EnterHeightFor(gravityBody) * ExitHeightFactor;
                if (targetHeight <= exitH && got > exitH)
                {
                    hold = Mathf.Max(targetHeight, exitH * (1f - ZoomHoldMargin));
                    return true;
                }
                return false;
            }
            // Riding a planet: a moon under the cursor would take the ride on this notch.
            if (gravityBody.parentBody != null || followTarget == null) return false;
            if (cam == null) cam = GetComponent<Camera>();
            if (cam == null) return false;
            float py = followTarget.position.y;
            var moon = MoonOn(gravityBody, cam.ScreenPointToRay(Input.mousePosition), py + got);
            if (moon == null) return false;
            float moonHold = moon.visualObject.transform.position.y + EnterHeightFor(moon) * (1f + ZoomHoldMargin) - py;
            hold = Mathf.Min(targetHeight, Mathf.Max(got, moonHold));
            return true;
        }

        if (following || GenesisSequence.Running) return false;

        // System view <-> galaxy view (GalaxyLOD.ApplyDetail: out past the ceiling, back in below the floor).
        float ceil = GalaxyLOD.SystemViewCeiling;
        if (ceil > 0f)
        {
            if (!zoomIn && GalaxyLOD.SystemMode && targetHeight < ceil && got >= ceil)
            {
                hold = Mathf.Max(targetHeight, ceil * (1f - ZoomHoldMargin));
                return true;
            }
            float floorH = GalaxyLOD.SystemViewFloor;
            if (zoomIn && !GalaxyLOD.SystemMode && targetHeight >= floorH && got < floorH)
            {
                hold = Mathf.Min(targetHeight, floorH * (1f + ZoomHoldMargin));
                return true;
            }
        }

        // Free look into a world's (or moon's) local gravity: the same test TryEnterGravityOnZoom makes.
        if (zoomIn && TryEnterGravityOnZoom(got, out _, false, out CelestialBody host) && host != null)
        {
            float hostHold = host.visualObject.transform.position.y + EnterHeightFor(host) * (1f + ZoomHoldMargin);
            hold = Mathf.Min(targetHeight, Mathf.Max(got, hostHold));
            return true;
        }
        return false;
    }

    /// The slowest panning gets, as a fraction of the speed at height 20 (see HandlePanning).
    /// 0.015 (was 0.06): at 0.06 the floor bound below height 1.2, so close-ups panned several screens a
    /// second — a tap of W near a moon threw it off screen.
    const float PanCloseFloor = 0.015f;

    // ============================================================================================
    // LOCAL GRAVITY (2026-12-09) — the camera rides with the world it is zoomed in on
    //
    // "When zoomed in on a planet or moon, the camera should transition seamlessly into Local Gravity,
    // and move alongside the planet. The camera moves with the planet gravity grid until zoomed out to
    // solar system distance, or if the player pans the camera off of the grid edge."
    //
    // ONE mechanic, replacing three that overlapped: the 2026-10-09 planet zoom lock (TryAutoLock, which
    // centred the planet and let go the moment you panned), the explicit body follow (F / Focus, same),
    // and ViewPlanet's non-follow framing. All of them now land here.
    //
    // THE REGION. A planet's is its gravity well (ZoomFieldRules.Radius — the drawn grid). A moon has a
    // smaller one of its own inside it (ZoomFieldRules.LocalRadius: six moon radii, at most half the gap
    // to the planet). Belt rocks and stars have none.
    //
    // THE FRAME. While riding, the camera is placed from the body every LateUpdate (the follow path,
    // PlaceAtConstantDistance) at `body + gravityPan`, `smoothHeight` above the body's plane. WASD moves
    // `gravityPan`, so panning carries on normally — relative to the moving world. The wheel zooms toward
    // the cursor in the same frame (SetGravityCursorAnchor: the ground point under the cursor is held
    // fixed relative to the body, which is linear in height, so it is exact on every frame of the ease).
    //
    // ENTER — when the camera's height above a body is at most EnterHeightPerRadius x its region radius
    // AND the look point is inside the region:
    //   * on a wheel notch in: tested at the zoom's DESTINATION (the cursor-anchored look point at the new
    //     height), moon regions first, so zooming at a moon goes straight to the moon;
    //   * every GravityCheckInterval while the camera is free and settled (panned into a well up close,
    //     or a glide that ended low over one) — from the screen-centre look point;
    //   * F / Focus / Follow / ViewPlanet on a world, and a left click on a closed well (MapPicker).
    //   Entering never moves the camera: the pan offset and height are solved from where it already is.
    //   The ride itself eases in over RideEaseSeconds (the body's per-frame motion is added in at a
    //   smoothstep weight), so a fast-moving world does not yank the view on the first frame.
    //
    // MOONS — riding a planet, a moon captures the camera when the look point enters its region at its
    // enter height (wheel, or the periodic check). Leaving the moon (zoom out past its exit height, or
    // pan off its region) hands the ride back to the planet. Switching body keeps the camera exactly
    // where it is and blends the velocity from one body's motion to the other's.
    //
    // EXIT — zooming out past ExitHeightFactor x the enter height (the 1.6x band is the hysteresis), or
    // panning the look point past the region's edge (PanExitFrac). The pose is kept exactly and the
    // camera keeps drifting with the world at a fading weight for RideEaseSeconds (RideOut), so there is
    // no snap in position or in speed. A body you just left is not re-entered by the periodic check
    // until the look point is SuppressClearFrac radii clear of it (a wheel-in over it re-enters at once).
    // ClearFocus / a new focus exits too (no drift: the camera is being sent somewhere).
    // ============================================================================================

    /// A body captures the camera at or below this many region radii above it (was the zoom lock's 2.5).
    public const float EnterHeightPerRadius = 2.5f;
    /// ...and lets it go above enter height x this (hysteresis).
    const float ExitHeightFactor = 1.6f;
    /// Panning the look point past this fraction of the region radius leaves it.
    const float PanExitFrac = 1.02f;
    /// A body just left is not re-captured by the periodic check until the look point is this far out.
    const float SuppressClearFrac = 1.5f;
    /// How long the ride takes to ease in or out.
    const float RideEaseSeconds = 0.4f;
    const float GravityCheckInterval = 0.2f;

    /// The body the camera is riding (planet or moon), or null.
    public static CelestialBody LocalGravity => Instance != null ? Instance.gravityBody : null;

    /// The PLANET whose well the camera is in (a ridden moon's planet), or null.
    public static CelestialBody LocalGravityPlanet
    {
        get
        {
            var b = LocalGravity;
            if (b == null) return null;
            return b.parentBody != null ? b.parentBody : b;
        }
    }

    /// The height above a body at which zooming in enters its local gravity (0 = never).
    public static float EnterHeightFor(CelestialBody b) => ZoomFieldRules.LocalRadius(b) * EnterHeightPerRadius;

    CelestialBody gravityBody;
    Vector2 gravityPan;                // look point - body, in x/z
    Vector3 gravityLast;               // the body's position last frame
    bool haveGravAnchor;               // a wheel notch is easing toward the cursor in the body's frame
    Vector2 gravAnchorRel;             // the ground point under the cursor, relative to the body
    Vector2 gravAnchorK;               // d(look - cursor point)/d(height)
    Transform rideFrom;                // the body whose motion is being blended OUT
    Vector3 rideFromLast;
    float rideBlend = 1f;              // 0 -> 1 over RideEaseSeconds
    float rideLimit = 50f;             // a per-frame jump larger than this is a rebuild, not motion
    CelestialBody gravitySuppress;     // just left: no periodic re-capture until clear of it
    float nextGravityCheck;

    /// Left click on a closed gravity well (MapPicker): fly into the planet's local gravity, framing the
    /// whole well, and ride with it.
    public void FlyIntoLocalGravity(CelestialBody b)
    {
        if (b == null || b.visualObject == null) return;
        FocusAndZoom(b.visualObject.transform, b.surfaceSize, true);
        if (gravityBody == null) return;
        // Frame the well (its grid, moons and anything parked in it), comfortably inside the enter band.
        float r = ZoomFieldRules.LocalRadius(b);
        if (r > 0f) targetHeight = Mathf.Clamp(r * 1.1f, ZoomFloor(), EnterHeightFor(b) * 0.9f);
    }

    static bool BodyConcealed(CelestialBody b)
    {
        if (b == null || b.visualObject == null) return true;
        var bind = b.visualObject.GetComponent<ConcealBinding>();
        return bind != null && bind.Concealed;
    }

    /// Can the camera ride this body: drawn, shown, in an explored system, and with a region?
    static bool Rideable(CelestialBody b)
    {
        if (b == null || b.visualObject == null || !b.visualObject.activeInHierarchy) return false;
        if (BodyConcealed(b) || VisibilityService.Unexplored(b)) return false;
        return ZoomFieldRules.LocalRadius(b) > 0f;
    }

    /// Where a ray meets the horizontal plane at height y (false if it never does, going forward).
    static bool RayAtHeight(Ray r, float y, out Vector3 p)
    {
        p = default;
        if (Mathf.Abs(r.direction.y) < 0.0001f) return false;
        float t = (y - r.origin.y) / r.direction.y;
        if (t <= 0f) return false;
        p = r.origin + r.direction * t;
        return true;
    }

    /// Flat distance squared from a point to a body, in units of its region radius squared.
    static float RegionFrac2(CelestialBody b, Vector3 p)
    {
        Vector3 c = b.visualObject.transform.position;
        float r = ZoomFieldRules.LocalRadius(b);
        if (r <= 0f) return float.MaxValue;
        float dx = p.x - c.x, dz = p.z - c.z;
        return (dx * dx + dz * dz) / (r * r);
    }

    /// The planet whose region the ray's point on that planet's own plane falls in, nearest centre
    /// (relative to its radius) first. No allocation: walks the galaxy's lists by index.
    CelestialBody GravityHostOn(Ray ray, float frac)
    {
        var g = SystemContext.Galaxy;
        if (g == null || g.systems == null) return null;
        Vector3 cp = transform.position;
        float cull = cp.y * 6f + 2500f;
        CelestialBody best = null;
        float bestF = frac * frac;
        for (int si = 0; si < g.systems.Count; si++)
        {
            var sys = g.systems[si];
            if (sys == null || sys.bodies == null) continue;
            float sx = sys.galaxyPosition.x - cp.x, sz = sys.galaxyPosition.z - cp.z;
            if (sx * sx + sz * sz > cull * cull) continue;
            for (int bi = 0; bi < sys.bodies.Count; bi++)
            {
                var b = sys.bodies[bi];
                if (!ZoomFieldRules.IsHost(b) || !Rideable(b)) continue;
                if (!RayAtHeight(ray, b.visualObject.transform.position.y, out Vector3 p)) continue;
                float f2 = RegionFrac2(b, p);
                if (f2 <= bestF) { bestF = f2; best = b; }
            }
        }
        return best;
    }

    /// A moon of `planet` whose region holds the ray's point on its plane, with the camera at or below its
    /// enter height when it is at world height `camY`.
    static CelestialBody MoonOn(CelestialBody planet, Ray ray, float camY)
    {
        if (planet == null || planet.moons == null) return null;
        CelestialBody best = null;
        float bestF = 1f;
        for (int i = 0; i < planet.moons.Count; i++)
        {
            var m = planet.moons[i];
            if (!Rideable(m)) continue;
            float my = m.visualObject.transform.position.y;
            float h = camY - my;
            if (h <= 0f || h > EnterHeightFor(m)) continue;
            if (!RayAtHeight(ray, my, out Vector3 p)) continue;
            float f2 = RegionFrac2(m, p);
            if (f2 <= bestF) { bestF = f2; best = m; }
        }
        return best;
    }

    /// Start riding `b` from wherever the camera is now, without moving it. `targetRel` is the zoom
    /// target expressed as height above the body.
    bool EnterLocalGravity(CelestialBody b, float targetRel, bool easeIn)
    {
        if (!Rideable(b)) return false;
        Transform t = b.visualObject.transform;
        Vector3 bp = t.position;
        Vector3 c = transform.position;
        Vector3 f = transform.forward;
        float h = c.y - bp.y;
        if (h <= minHeight || f.y > -0.0001f) return false;
        Vector3 look = c + f * (h / -f.y);

        ClearAnchor();
        panGlide = false;
        gravityBody = b;
        gravityPan = new Vector2(look.x - bp.x, look.z - bp.z);
        haveGravAnchor = false;
        followTarget = t;
        followUnit = null;
        following = true;
        autoLocked = false;
        lockBlend = 1f;
        smoothHeight = h;
        gravityLast = bp;
        rideFrom = null;
        rideBlend = easeIn ? 0f : 1f;
        rideLimit = ZoomFieldRules.LocalRadius(b) * 4f + 1f;
        gravitySuppress = null;
        targetHeight = Mathf.Clamp(targetRel, ZoomFloor(), maxHeight);
        return true;
    }

    /// Move the ride to another body (planet <-> moon) with the camera held exactly where it is. Returns
    /// the change in the zoom's reference height, which a caller holding a pending zoom adds to it.
    bool TrySwitchGravity(CelestialBody nb, out float delta)
    {
        delta = 0f;
        if (!Rideable(nb) || gravityBody == null) return false;
        Transform nt = nb.visualObject.transform;
        Vector3 np = nt.position;
        Vector3 c = transform.position;
        Vector3 f = transform.forward;
        float h = c.y - np.y;
        if (h <= minHeight || f.y > -0.0001f) return false;
        Vector3 look = c + f * (h / -f.y);

        delta = h - smoothHeight;
        panGlide = false;
        Transform old = followTarget;
        gravityBody = nb;
        followTarget = nt;
        gravityPan = new Vector2(look.x - np.x, look.z - np.z);
        smoothHeight = h;
        targetHeight = Mathf.Max(minHeight, targetHeight + delta);
        haveGravAnchor = false;
        lockBlend = 1f;
        gravityLast = np;
        // Blend from the old body's motion to the new one's.
        rideFrom = old;
        rideFromLast = old != null ? old.position : np;
        rideBlend = 0f;
        rideLimit = Mathf.Max(ZoomFieldRules.LocalRadius(nb), ZoomFieldRules.LocalRadius(nb.parentBody)) * 4f + 1f;
        return true;
    }

    /// Stop riding. The pose is kept exactly; with `easeOut` the camera keeps drifting with the body at a
    /// fading weight (RideOut) so leaving costs no snap in speed either.
    void ExitLocalGravity(bool easeOut)
    {
        diveBody = null; diveCentring = false; diveBank = 0f;
        panGlide = false;
        if (gravityBody == null) return;
        Transform t = followTarget;
        var host = gravityBody.parentBody != null ? gravityBody.parentBody : gravityBody;
        float limit = ZoomFieldRules.LocalRadius(host) * 4f + 1f;

        // The camera's world height becomes the free-look zoom as it stands, so nothing moves. Only a
        // camera left under the free-look floor (below the ecliptic, beside a world on the low half of
        // its orbit) is eased up to a legal height rather than snapped.
        float y = transform.position.y;
        if (y >= freeLookMinHeight) RebaseZoom(y);
        else RebaseZoom(Mathf.Max(freeLookMinHeight, smoothHeight));

        gravityBody = null;
        gravityPan = Vector2.zero;
        haveGravAnchor = false;
        following = false;
        followTarget = null;
        followUnit = null;
        autoLocked = false;
        lockBlend = 1f;
        ClearAnchor();
        gravitySuppress = host;
        if (easeOut && t != null)
        {
            rideFrom = t;
            rideFromLast = t.position;
            rideBlend = 0f;
            rideLimit = limit;
        }
        else
        {
            rideFrom = null;
            rideBlend = 1f;
        }
    }

    /// Per LateUpdate while riding: fold in the ease-in / body-switch blend and the cursor-anchored zoom.
    void RideGravity(Vector3 bodyPos)
    {
        Vector3 dNew = bodyPos - gravityLast;
        gravityLast = bodyPos;
        if (dNew.sqrMagnitude > rideLimit * rideLimit) dNew = Vector3.zero;   // a rebuild, not motion

        if (rideBlend < 1f)
        {
            Vector3 dPrev = Vector3.zero;
            if (rideFrom != null)
            {
                dPrev = rideFrom.position - rideFromLast;
                rideFromLast = rideFrom.position;
                if (dPrev.sqrMagnitude > rideLimit * rideLimit) dPrev = Vector3.zero;
            }
            // The camera moves by s x the new body's motion + (1 - s) x the old frame's (none, entering
            // from free look). The placement adds all of the new body's, so take the rest back off.
            float s = rideBlend * rideBlend * (3f - 2f * rideBlend);
            Vector3 corr = (dNew - dPrev) * (1f - s);
            gravityPan.x -= corr.x; gravityPan.y -= corr.z;
            gravAnchorRel.x -= corr.x; gravAnchorRel.y -= corr.z;
            smoothHeight = Mathf.Max(minHeight, smoothHeight - corr.y);
            targetHeight = Mathf.Max(minHeight, targetHeight - corr.y);
            rideBlend = Mathf.Min(1f, rideBlend + Time.unscaledDeltaTime / RideEaseSeconds);
            if (rideBlend >= 1f) rideFrom = null;
        }

        // Zoom toward the cursor in the body's frame: look = cursor point + height x (k_cursor - k_centre),
        // exact at every height of the ease (see SetGravityCursorAnchor).
        if (haveGravAnchor) gravityPan = gravAnchorRel + smoothHeight * gravAnchorK;
        else if (panGlide)
        {
            // A double-click inside the well: glide the look point there, in the body's moving frame.
            gravityPan = Vector2.Lerp(gravityPan, panGlideTo, 1f - Mathf.Exp(-PanGlideRate * Time.unscaledDeltaTime));
            if ((gravityPan - panGlideTo).sqrMagnitude < 1e-8f) { gravityPan = panGlideTo; panGlide = false; }
            // (The target was clamped inside the well when it was set, so the glide never pans out of it.)
        }
        else if (diveCentring && diveBody == gravityBody)
        {
            // The player panning away takes over from the centring at once.
            if (Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.D)
                || Input.GetKey(KeyCode.UpArrow) || Input.GetKey(KeyCode.DownArrow) || Input.GetKey(KeyCode.LeftArrow) || Input.GetKey(KeyCode.RightArrow))
            { diveCentring = false; diveBody = null; }
            else
            {
            gravityPan = Vector2.Lerp(gravityPan, Vector2.zero, 1f - Mathf.Exp(-DiveCentreRate * Time.unscaledDeltaTime));
            if (gravityPan.sqrMagnitude < 1e-6f) { gravityPan = Vector2.zero; diveCentring = false; }
            }
        }
    }

    // ============================================================================================
    // SCROLL DIVE (2026-12-14, Jacob: "if we continue to scroll in while our cursor is on a planet, it will
    // centre that planet in the view and kind of lock onto it for a second, and then if we are persistent and
    // continue to scroll further, it will actually take us down to see the planet surface and all of the
    // buildings").
    //
    //   1. A zoom-in notch with the cursor ON a world (its disc, not just its gravity well) glides the world
    //      to the centre of the view and holds there: notches in the next DiveHoldSeconds are absorbed, so a
    //      fast scroll doesn't blow straight past it. The cursor anchor is dropped while locked, so the
    //      world STAYS centred as the zoom continues.
    //   2. Further notches zoom in on it as usual, down to the closest framing (ZoomFloor).
    //   3. At that floor, DiveNotches more notches in a row (same window as the soft zoom resistance) open
    //      the Planet View on that world: its surface, buildings and details. A hint by the cursor counts
    //      them down. Scrolling out, panning or a pause resets the count.
    // ============================================================================================
    CelestialBody diveBody;
    bool diveCentring;
    float diveHoldUntil = -10f;
    float diveBank, diveBankTime = -10f;
    float diveHintUntil = -10f; string diveHint;
    // 2026-12-18 (Raptok: "zooming in on planets is not smooth"): the lock-on hold is shorter and the landing
    // count is gone. The notch that would take the camera past the closest framing starts the dive at once,
    // and SurfaceCamera begins it from this exact pose (see SurfaceCamera.Begin), so the zoom carries
    // straight on down to the ground as one eased glide instead of stopping, counting, and cutting.
    const float DiveHoldSeconds = 0.35f;
    const float DiveCentreRate = 7f;
    const float DiveNotches = 1f;
    const float DiveWindow = 2.5f;     // seconds between notches before the landing count starts over

    /// Is the cursor over `b`'s actual disc (a ray into its sphere)?
    bool CursorOnBody(CelestialBody b)
    {
        if (b == null || b.visualObject == null) return false;
        if (cam == null) cam = GetComponent<Camera>();
        if (cam == null) return false;
        if (UIScroll.PointerOverWindow()) return false;
        Ray r = cam.ScreenPointToRay(Input.mousePosition);
        Vector3 c = b.visualObject.transform.position;
        float rad = WorldRadius(b.visualObject.transform) * 1.08f;
        Vector3 oc = c - r.origin;
        float t = Vector3.Dot(oc, r.direction);
        if (t < 0f) return false;
        return (oc - r.direction * t).sqrMagnitude <= rad * rad;
    }

    void BeginDiveLock(CelestialBody b)
    {
        diveBody = b;
        diveCentring = true;
        panGlide = false;
        haveGravAnchor = false;
        diveHoldUntil = Time.unscaledTime + DiveHoldSeconds;
        diveBank = 0f;
    }

    /// A wheel notch while riding a world. True when the dive used the notch (the caller returns).
    bool DiveWheel(float scroll, ref float got)
    {
        if (gravityBody == null || lockBlend < 1f) return false;
        if (scroll < 0f) { diveBank = 0f; if (diveBody == gravityBody && got > ZoomFloor() * 4f) diveBody = null; return false; }

        // Holding after the centring: absorb notches for a moment.
        if (diveBody == gravityBody && Time.unscaledTime < diveHoldUntil)
        {
            targetHeight = Mathf.Max(targetHeight, ZoomFloor());
            return true;
        }
        // Not locked yet, and the cursor is on this world: centre and hold.
        if (diveBody != gravityBody && CursorOnBody(gravityBody))
        {
            BeginDiveLock(gravityBody);
            return true;
        }
        if (diveBody != gravityBody) return false;

        // Locked, at the closest framing: persistent notches land on the surface.
        float floor = ZoomFloor();
        // The floor tracks the world's on-screen scale and drifts a little frame to frame: 'at the floor' is within 15%.
        if (targetHeight > floor * 1.15f) return false;   // not at the closest framing yet: zoom on
        if (Time.unscaledTime - diveBankTime > DiveWindow) diveBank = 0f;
        diveBankTime = Time.unscaledTime;
        diveBank += Mathf.Abs(scroll) / WheelNotch;
        var b = gravityBody;
        bool canLand = b.surface != null && (SurfaceCamera.CanLand(b) || PlanetViewWindow.Instance != null);
        if (!canLand)
        {
            diveHint = "No surface to land on here";
            diveHintUntil = Time.unscaledTime + 1.5f;
            return true;
        }
        if (diveBank >= DiveNotches)
        {
            diveBank = 0f; diveHintUntil = -10f;
            // While the opening is choosing a starting world, a click (PlanetClick.Select) opens the classic
            // 2D preview with the "Settle here" card; zooming in must land on the globe like on any other
            // world (2026-12-18: the cradle opened the 2D map), and SurfaceCamera shows the card itself.
            if (!HomeworldOnboarding.Choosing) PlanetClick.Select(b);
            // 2026-12-17: land ON the globe (SurfaceCamera), in world space, where the cursor points.
            // The old full-screen map only if the world has no globe surface (or the legacy switch is on).
            Vector3? at = null;
            if (cam != null)
            {
                var ray = cam.ScreenPointToRay(Input.mousePosition);
                var bt = b.visualObject.transform;
                if (GlobeSurface.RaySphere(ray, bt.position, bt.lossyScale.x * 0.5f, out float hitT)) at = ray.GetPoint(hitT);
            }
            if (SurfaceToolsUI.UseLegacyWindow || !SurfaceCamera.Enter(b, at)) PlanetViewWindow.Instance?.ShowFor(b);
            return true;
        }
        int left = Mathf.CeilToInt(DiveNotches - diveBank);
        diveHint = left <= 1 ? "Scroll once more to land on the surface" : $"Keep scrolling to land on the surface ({left})";
        diveHintUntil = Time.unscaledTime + 1.6f;
        targetHeight = floor;
        return true;
    }

    GUIStyle diveStyle;
    void OnGUI()
    {
        if (Time.unscaledTime < bookmarkNoteUntil && !string.IsNullOrEmpty(bookmarkNote))
        {
            if (diveStyle == null) diveStyle = new GUIStyle(GUI.skin.label) { fontSize = 14, alignment = TextAnchor.MiddleLeft, richText = true };
            float w = Mathf.Min(520f, diveStyle.CalcSize(new GUIContent(bookmarkNote)).x + 24f);
            var br = new Rect((Screen.width - w) * 0.5f, 110f, w, 26f);
            var oc = GUI.color; GUI.color = new Color(0f, 0f, 0f, 0.6f);
            GUI.DrawTexture(br, Texture2D.whiteTexture);
            GUI.color = oc;
            GUI.Label(new Rect(br.x + 12f, br.y, br.width - 12f, br.height), bookmarkNote, diveStyle);
        }
        if (Time.unscaledTime > diveHintUntil || string.IsNullOrEmpty(diveHint)) return;
        if (diveStyle == null) diveStyle = new GUIStyle(GUI.skin.label) { fontSize = 14, alignment = TextAnchor.MiddleLeft, richText = true };
        Vector2 m = Input.mousePosition;
        var rect = new Rect(m.x + 18f, Screen.height - m.y + 10f, 360f, 26f);
        var old = GUI.color; GUI.color = new Color(0f, 0f, 0f, 0.6f);
        GUI.DrawTexture(new Rect(rect.x - 6f, rect.y, Mathf.Min(360f, diveStyle.CalcSize(new GUIContent(diveHint)).x + 12f), rect.height), Texture2D.whiteTexture);
        GUI.color = old;
        GUI.Label(rect, diveHint, diveStyle);
    }

    /// Per LateUpdate in free look: the fading drift after leaving a well (see ExitLocalGravity).
    void RideOut()
    {
        if (rideFrom == null || rideBlend >= 1f) return;
        Vector3 d = rideFrom.position - rideFromLast;
        rideFromLast = rideFrom.position;
        if (d.sqrMagnitude <= rideLimit * rideLimit)
        {
            float s = rideBlend * rideBlend * (3f - 2f * rideBlend);
            float w = 1f - s;
            transform.position += new Vector3(d.x, 0f, d.z) * w;
            if (haveAnchor) anchorXZ += new Vector2(d.x, d.z) * w;
        }
        rideBlend = Mathf.Min(1f, rideBlend + Time.unscaledDeltaTime / RideEaseSeconds);
        if (rideBlend >= 1f) rideFrom = null;
    }

    /// Pin the ground point under the cursor in the ridden body's frame for the zoom now easing.
    void SetGravityCursorAnchor()
    {
        haveGravAnchor = false;
        panGlide = false;   // the wheel's own target wins over a double-click glide
        if (!ZoomToCursor || followTarget == null) return;
        if (cam == null) cam = GetComponent<Camera>();
        if (cam == null) return;
        Ray r = cam.ScreenPointToRay(Input.mousePosition);
        Vector3 f = transform.forward;
        Vector3 bp = followTarget.position;
        if (r.direction.y > -0.0001f || f.y > -0.0001f) return;
        if (!RayAtHeight(r, bp.y, out Vector3 gp)) return;
        // Camera C, height h above the plane: cursor point G = C - h·k (k = d.xz/d.y), look point
        // L = C - h·kf. So L = G + h·(k - kf), with G fixed in the body's frame.
        gravAnchorRel = new Vector2(gp.x - bp.x, gp.z - bp.z);
        gravAnchorK = new Vector2(r.direction.x / r.direction.y - f.x / f.y, r.direction.z / r.direction.y - f.z / f.y);
        haveGravAnchor = true;
        panVel = Vector3.zero;
    }

    /// A wheel notch IN from free look: enter the well (or moon) the zoom is heading into. `gotAbs` is the
    /// new zoom as a world height; on success `gotRel` is it re-expressed above the body.
    bool TryEnterGravityOnZoom(float gotAbs, out float gotRel) => TryEnterGravityOnZoom(gotAbs, out gotRel, true, out _);

    /// 2026-12-14: with `commit` false this is only the TEST (soft zoom resistance asks whether a notch
    /// would enter, without entering); `host` is the planet whose well it would enter.
    bool TryEnterGravityOnZoom(float gotAbs, out float gotRel, bool commit, out CelestialBody host)
    {
        gotRel = gotAbs;
        host = null;
        if (!GalaxyLOD.SystemMode) return false;
        if (cam == null) cam = GetComponent<Camera>();
        if (cam == null) return false;
        Ray r = cam.ScreenPointToRay(Input.mousePosition);
        Vector3 f = transform.forward;
        if (r.direction.y > -0.0001f || f.y > -0.0001f) return false;
        Vector2 k = new Vector2(r.direction.x / r.direction.y - f.x / f.y, r.direction.z / r.direction.y - f.z / f.y);

        host = GravityHostOn(r, 1f);
        if (host == null) return false;
        float hy = host.visualObject.transform.position.y;
        float hRel = gotAbs - hy;
        if (hRel <= 0f || hRel > EnterHeightFor(host)) return false;
        // The look point once the zoom lands must be inside the well too, or the ride would start with
        // the view already off its edge.
        if (!RayAtHeight(r, hy, out Vector3 gp)) return false;
        Vector3 dest = new Vector3(gp.x + hRel * k.x, hy, gp.z + hRel * k.y);
        if (RegionFrac2(host, dest) > 1f) { host = null; return false; }
        if (!commit) return true;

        // A moon under the cursor at its own enter height takes the ride directly.
        var target = host;
        var moon = MoonOn(host, r, gotAbs);
        if (moon != null) target = moon;
        float ty = target.visualObject.transform.position.y;
        if (!EnterLocalGravity(target, gotAbs - ty, true)) return false;
        gotRel = Mathf.Max(gotAbs - ty, ZoomFloor());
        return true;
    }

    /// A zoom step while riding (`got` is the new zoom above the ridden body). Hands moon -> planet ->
    /// free look on the way out, planet -> moon on the way in. Returns `got` re-expressed for whatever
    /// the camera ends up riding — a WORLD height if it left local gravity.
    float GravityWheel(bool zoomIn, float got)
    {
        if (gravityBody == null || lockBlend < 1f) return got;   // mid-glide: no hand-overs
        if (!zoomIn)
        {
            if (gravityBody.parentBody != null && got > EnterHeightFor(gravityBody) * ExitHeightFactor)
            {
                var moon = gravityBody;
                if (TrySwitchGravity(moon.parentBody, out float dy)) { got += dy; gravitySuppress = moon; }
                else
                {
                    float my = followTarget != null ? followTarget.position.y : 0f;
                    ExitLocalGravity(true);
                    return got + my;
                }
            }
            if (gravityBody != null && gravityBody.parentBody == null && got > EnterHeightFor(gravityBody) * ExitHeightFactor)
            {
                float py = followTarget != null ? followTarget.position.y : 0f;
                ExitLocalGravity(true);
                return got + py;
            }
        }
        else if (gravityBody.parentBody == null && followTarget != null)
        {
            if (cam == null) cam = GetComponent<Camera>();
            if (cam != null)
            {
                // The camera's world height once this notch lands, for the moon's enter test.
                float camYAfter = followTarget.position.y + got;
                var moon = MoonOn(gravityBody, cam.ScreenPointToRay(Input.mousePosition), camYAfter);
                if (moon != null && TrySwitchGravity(moon, out float dyIn)) got += dyIn;
            }
        }
        return got;
    }

    /// Panning in local gravity: past the region's edge, a moon hands back to its planet and a planet
    /// lets go.
    void CheckGravityPanExit()
    {
        if (gravityBody == null) return;
        float r = ZoomFieldRules.LocalRadius(gravityBody) * PanExitFrac;
        if (gravityPan.sqrMagnitude <= r * r) return;
        if (gravityBody.parentBody != null && lockBlend >= 1f)
        {
            var moon = gravityBody;
            if (TrySwitchGravity(moon.parentBody, out _))
            {
                gravitySuppress = moon;
                float pr = ZoomFieldRules.LocalRadius(gravityBody) * PanExitFrac;
                if (gravityPan.sqrMagnitude <= pr * pr) return;
            }
        }
        ExitLocalGravity(true);
    }

    /// Throttled LateUpdate check: capture from free look (the camera is low over a well and settled),
    /// a moon capture while riding its planet, and clearing the just-left suppression.
    void UpdateLocalGravityTransitions()
    {
        if (Time.unscaledTime < nextGravityCheck) return;
        nextGravityCheck = Time.unscaledTime + GravityCheckInterval;
        if (!GalaxyLOD.SystemMode) return;
        if (PlanetViewWindow.Instance != null && PlanetViewWindow.Instance.IsOpen) return;

        Ray centre = new Ray(transform.position, transform.forward);
        if (gravitySuppress != null)
        {
            if (!Rideable(gravitySuppress)) gravitySuppress = null;
            else if (RayAtHeight(centre, gravitySuppress.visualObject.transform.position.y, out Vector3 sp)
                     && RegionFrac2(gravitySuppress, sp) > SuppressClearFrac * SuppressClearFrac)
                gravitySuppress = null;
        }

        if (gravityBody == null)
        {
            if (following || dragRotating || grabbing) return;      // a star / ship follow owns the camera; a drag is mid-gesture
            float y = transform.position.y;
            if (Mathf.Abs(y - targetHeight) > targetHeight * 0.03f) return;   // mid-zoom or mid-glide
            // ...or a level glide (GlideTo / GlideCentre at the current height) still easing X/Z toward its
            // anchor: capturing a well it merely passes over would ClearAnchor and strand the camera there.
            if (haveAnchor)
            {
                float ax = transform.position.x - anchorXZ.x, az = transform.position.z - anchorXZ.y;
                float tol = targetHeight * 0.03f;
                if (ax * ax + az * az > tol * tol) return;
            }
            var host = GravityHostOn(centre, 1f);
            if (host == null || host == gravitySuppress) return;
            if (y - host.visualObject.transform.position.y > EnterHeightFor(host)) return;
            var target = host;
            var moon = MoonOn(host, centre, y);
            if (moon != null && moon != gravitySuppress) target = moon;
            EnterLocalGravity(target, targetHeight - target.visualObject.transform.position.y, true);
            return;
        }

        // Riding a planet, settled (not mid-glide, not mid-zoom): a moon drifting under the look point at
        // its enter height takes the ride.
        if (gravityBody.parentBody == null && lockBlend >= 1f
            && Mathf.Abs(smoothHeight - targetHeight) <= targetHeight * 0.03f)
        {
            var moon = MoonOn(gravityBody, centre, transform.position.y);
            if (moon != null && moon != gravitySuppress) TrySwitchGravity(moon, out _);
        }
    }

    // ---- Ship zoom lock ----------------------------------------------------------------------------
    //
    // Zooming in close onto one of your loose ships (in open space — anything inside a gravity well is
    // that world's, see LOCAL GRAVITY) follows it; zooming back out past the lock height lets it go.

    /// A loose ship locks at or below this height, if the cursor is within ShipPickPx of it.
    const float ShipLockHeight = 25f;
    const float ShipPickPx = 40f;
    /// Zooming out past lock height × this releases an automatic lock.
    const float AutoReleaseFactor = 1.6f;

    bool autoLocked;
    float autoLockHeight;
    /// 0 → 1 over the first moments of a lock, so the camera glides onto its subject rather than
    /// snapping the planet to the middle of the screen.
    float lockBlend = 1f;
    Vector3 lockOffset;
    /// How fast lockBlend runs: 2.5/s (0.4 s) for the ship zoom lock, FocusGlideRate for an explicit focus.
    float lockBlendRate = 2.5f;

    bool TryAutoLockShip(float newHeight)
    {
        if (cam == null) cam = GetComponent<Camera>();
        if (cam == null) return false;
        if (newHeight > ShipLockHeight || UnitManager.Instance == null) return false;

        Unit pick = null; float best = ShipPickPx * ShipPickPx;
        Vector2 mouse = Input.mousePosition;
        foreach (var u in UnitManager.Instance.Units)
        {
            if (u == null || u.location != null) continue;            // docked ships ride their planet
            // Only the player's own, visible ships: a lock onto a cloaked or fogged hull would
            // point the camera at something the player is not supposed to know is there.
            if (u.owner != FactionManager.Player || u.hideReason != HideReason.None) continue;
            var t = UnitVisuals.TransformOf(u);
            if (t == null || !t.gameObject.activeInHierarchy) continue;
            Vector3 s = cam.WorldToScreenPoint(t.position);
            if (s.z <= 0f) continue;
            float d = ((Vector2)s - mouse).sqrMagnitude;
            if (d < best) { best = d; pick = u; }
        }
        if (pick == null) return false;
        var pt = UnitVisuals.TransformOf(pick);
        // A ship inside a gravity well is that world's: zooming there is local gravity's business.
        if (ZoomFieldRules.HostAt(pt.position) != null) return false;
        BeginAutoLock(pt, pick, newHeight, ShipLockHeight);
        return true;
    }

    void BeginAutoLock(Transform t, Unit unit, float newHeight, float lockAt)
    {
        if (t == null) return;
        ClearAnchor();
        // The zoom is measured from the subject while following; start it at the camera's current height
        // above the subject so the lock itself does not zoom, then let the wheel's step ease in.
        smoothHeight = Mathf.Max(minHeight, transform.position.y - t.position.y);
        followTarget = t;
        followUnit = unit;
        following = true;
        autoLocked = true;
        autoLockHeight = lockAt;
        lockBlend = 0f;
        lockBlendRate = 2.5f;
        panVel = Vector3.zero;
        targetHeight = Mathf.Max(newHeight, ZoomFloor());
    }

    // Where the zoom is heading in X/Z, so the point under the cursor lands under the cursor.
    Vector2 anchorXZ;
    bool haveAnchor;

    /// Ground point under the cursor, plus the ray's xz/y slope — everything needed to solve for where
    /// the camera must be at any other height.
    bool CursorGround(out Vector3 ground, out float kx, out float kz)
    {
        ground = default; kx = kz = 0f;
        if (cam == null) cam = GetComponent<Camera>();
        if (cam == null) return false;

        Vector3 dir = cam.ScreenPointToRay(Input.mousePosition).direction;
        if (dir.y > -0.0001f) return false;      // level with or above the horizon: never meets the plane

        kx = dir.x / dir.y;
        kz = dir.z / dir.y;

        Vector3 pos = transform.position;
        ground = new Vector3(pos.x - pos.y * kx, 0f, pos.z - pos.y * kz);
        return true;
    }

    /// Drop the anchor — the camera is being sent somewhere else and shouldn't drift back.
    void ClearAnchor() { haveAnchor = false; }

    // ============================================================================================
    // ZOOM DIAGNOSTICS — F9 toggles.
    //
    // Prints the whole chain in one place, because the zoom's behaviour is the product of about eight
    // numbers that live in five different files, and reading any one of them in isolation is how you end
    // up "fixing" the wrong one. Repeatedly.
    // ============================================================================================
    public static bool ZoomLog;

    public void LogZoomReport(string reason)
    {
        if (cam == null) cam = GetComponent<Camera>();

        float floor = ZoomFloor();
        float h = transform.position.y;
        float gr = GalaxyRadius();
        float frame = HeightToFrame(gr);

        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"===== ZOOM REPORT ({reason}) =====");
        sb.AppendLine($"  height        {h:F2}        target {targetHeight:F2}");
        // The EFFECTIVE ceiling, not maxHeight. The wheel is clamped by ZoomCeiling (a few thousand);
        // maxHeight is a 120,000 backstop that never binds. Reporting the backstop here would recreate
        // this file's original sin in diagnostic form — printing a number that is not the one in force,
        // and computing a "12x further out available" that the wheel will refuse to deliver.
        float ceiling = ZoomCeiling();
        sb.AppendLine($"  LIMITS        floor {floor:F2}  ..  ceiling {ceiling:F0}     range x{(floor > 0.001f ? ceiling / floor : 0f):F0}");
        sb.AppendLine($"    minHeight         {minHeight}       (const - the scene cannot override it)");
        sb.AppendLine($"    freeLookMinHeight {freeLookMinHeight}");
        sb.AppendLine($"    ZoomCeiling       {ceiling:F0}   (galaxy-derived; what the wheel actually obeys)");
        sb.AppendLine($"    maxHeight         {maxHeight}   (absolute backstop, does not bind)");

        // Which end are we sitting on? "At the ceiling" is the single most useful fact here, and it's
        // what an isolated height reading never tells you.
        if (h >= ceiling * 0.999f) sb.AppendLine("  >> AT THE CEILING. Cannot zoom out further.");
        else if (h <= floor * 1.001f) sb.AppendLine("  >> AT THE FLOOR. Cannot zoom in further.");
        else sb.AppendLine($"  >> free: {ceiling / Mathf.Max(0.001f, h):F1}x further out available, " +
                           $"{h / Mathf.Max(0.001f, floor):F1}x further in");

        sb.AppendLine($"  FOCUS         following={following} target={(followTarget != null ? followTarget.name : "<none>")}");
        if (followTarget != null)
        {
            float r = WorldRadius(followTarget);
            sb.AppendLine($"                radius {r:F3}   focus lands at {FillHeight(r):F3} ({FillHeight(r) / Mathf.Max(0.0001f, r):F2}x radius)");
            sb.AppendLine($"                surface at {r * 0.819f:F3}   floor {r * SurfaceK:F3} ({SurfaceK}x radius)");
        }

        sb.AppendLine($"  GALAXY        radius {gr:F1}   frames entirely at height {frame:F1}");
        sb.AppendLine($"                (so a ceiling below {frame:F0} makes the whole map unreachable)");
        sb.AppendLine($"  CLIP          near {cam?.nearClipPlane:F3}  far {cam?.farClipPlane:F0}   fov {cam?.fieldOfView:F0}  pitch {Pitch}");
        sb.AppendLine($"  INPUT         overUI={(EventSystem.current != null && EventSystem.current.IsPointerOverGameObject())}  " +
                      $"scrollAxis={Input.GetAxis("Mouse ScrollWheel"):F3}");
        Debug.Log(sb.ToString());
    }

    // How close the wheel may get.
    //
    // With something focused, the limit comes from THAT OBJECT: you may zoom until it fills the view
    // and then a little closer, so a moon lets you in much further than a gas giant. With nothing
    // focused there's no subject to frame, so it stops at a sensible free-look height.
    private float ZoomFloor()
    {
        if (followTarget == null) return Mathf.Max(minHeight, freeLookMinHeight);

        // Stop just off the SURFACE of the thing you're looking at. Closer than the surface is INSIDE
        // it, where there is nothing to see but backfaces and the near plane — this is the hard limit on
        // zooming in on a body, and it comes from geometry, not taste.
        //
        // Derived from the RADIUS, not from FillHeight. It used to be `fill * 0.44`, which only worked
        // because fill happened to be 2.01R at the time (0.44 * 2.01 = 0.88). The moment FillHeight's
        // framing changed, that fraction silently meant something else — at fill = 1.3R it would put the
        // floor at 0.57R, well inside the planet. A limit defined as a fraction of a framing choice
        // isn't a limit, it's a coincidence waiting to be broken.
        float r = WorldRadius(followTarget);
        // In local gravity with the view panned well off the body (a moon, a station at the edge of the
        // well), the body's own surface is not what the camera would hit: free-look's floor applies.
        if (gravityBody != null && gravityPan.sqrMagnitude > r * r * 2.25f)
            return Mathf.Max(minHeight, freeLookMinHeight);
        return Mathf.Max(minHeight, r * SurfaceK);
    }

    /// Height, as a multiple of the target's radius, at which the closest hand-zoom stops.
    /// The camera grazes the surface at exactly sin(Pitch) = 0.819·R; stopping at 0.90·R (a hair above
    /// that) let you zoom until the globe overflowed the screen and read as "inside the surface". Pulled
    /// back to 1.8·R so the tightest zoom instead frames the WHOLE planet filling most of the centre of
    /// the view with a thin rim around it — close enough to read its terrain, far enough to see the whole
    /// world rather than its crust (at 1.6·R the disc just overflowed a 60° FOV; 1.8·R leaves the margin).
    const float SurfaceK = 1.8f;

    // ============================================================================================
    // ZOOM TOWARD THE CURSOR
    //
    // Whatever is under the pointer stays under the pointer as the height changes. Without it, zooming
    // always converges on the screen centre, so reaching a system in the corner is zoom-pan-zoom-pan
    // instead of just pointing at it and scrolling.
    //
    // Done HERE rather than in HandleHeightChange, and that's the crux: the height is SMOOTHED, so the
    // frame the wheel is read is not the frame the camera actually moves. Correcting at wheel-time would
    // apply the whole shift instantly while the height eased in behind it, and the point under the cursor
    // would visibly slide. Correcting per-frame against the height that ACTUALLY changed keeps them
    // locked together however the smoothing behaves.
    //
    // The maths: the camera looks along `forward` at Pitch, so the ground point under a screen ray is
    // found by walking that ray to y=0. Do it before the height changes and again after; the difference
    // is how far the world slid, so translating back by it pins the point.
    // ============================================================================================
    // ONE EASING, ALL THREE AXES — and this is what killed the zoom jitter.
    //
    // The first cut anchored the cursor by DIFFERENCING per frame: find the ground point under the
    // cursor, move the height a step, find it again, translate by the difference. It's exactly correct
    // on paper and it jittered visibly, because of what it does to frame-time noise.
    //
    // The height step is Lerp(y, target, rate * dt), so it's proportional to dt, and dt is never
    // steady — 8ms, 13ms, 9ms. Jitter in the height step is invisible: it just means the zoom advances
    // slightly unevenly, and nobody can see a 2% variation in zoom speed. But the differencing CONVERTS
    // that jitter into horizontal camera movement, and sideways judder against a starfield is one of the
    // most visible things there is. The bug wasn't the anchoring maths, it was feeding frame-time noise
    // into an axis the eye is good at.
    //
    // So: solve the destination ONCE when the wheel turns (HandleHeightChange), then ease X, Y and Z
    // toward it with a single factor. Now dt noise only affects how fast we approach — which is the
    // invisible kind again — and the anchor is exact at the destination rather than accumulated.
    //
    // The easing is also genuinely frame-rate independent now: 1 - exp(-rate*dt) is the real form. The
    // old `rate * dt` was linear in dt and only approximates it for small dt, so the effective smoothing
    // changed with framerate — the comment claimed "time-independent" while the code wasn't.
    // ============================================================================================
    // A FOLLOWED BODY MUST NOT CHANGE SIZE AS IT ORBITS
    //
    // Solved in PlaceAtConstantDistance — see the note there for why aiming the height LERP at the
    // body's own plane (the previous attempt, `FollowPlaneY`) could only ever damp the wobble rather
    // than remove it.
    // ============================================================================================

    /// Set the zoom AND its eased value together, with no glide.
    ///
    /// Used wherever the zoom is being REBASED rather than changed — leaving a follow, snapping to a
    /// framing, restoring a saved view. In all of those the camera is already where it should be, and
    /// easing from the previous value would be a visible drift away from a position that was just solved
    /// exactly. Anything that genuinely wants to glide sets `targetHeight` alone.
    void RebaseZoom(float h)
    {
        targetHeight = Mathf.Clamp(h, minHeight, maxHeight);
        smoothHeight = targetHeight;
    }

    /// The eased zoom, as a height above the subject. Owned here; `targetHeight` is where it is heading.
    ///
    /// Split out from the camera's world Y because while FOLLOWING the two are no longer the same thing:
    /// the camera's Y is wherever the constant-distance placement puts it, which depends on where the
    /// body happens to be in its orbit, whereas the zoom is a property of the view. Keeping the zoom in
    /// its own variable is what lets the follow path solve for distance without the scroll wheel and the
    /// orbit fighting over one number.
    float smoothHeight;

    private void SmoothHeightMovement()
    {
        float k = 1f - Mathf.Exp(-ZoomEaseRate * Time.unscaledDeltaTime);

        // Ease the ZOOM first, in its own variable, so both paths below read the same value.
        smoothHeight = EaseHeight(smoothHeight, targetHeight, k);

        // While following, LateUpdate places the camera outright from this height (see
        // PlaceAtConstantDistance) — writing Y here as well would fight it and reintroduce the wobble.
        if (following && followTarget != null) return;

        Vector3 pos = transform.position;
        float fromY = pos.y;
        pos.y = EaseHeight(fromY, targetHeight, k);

        if (haveAnchor)
        {
            // X/Z move by the SAME FRACTION of their remaining distance as the height did this frame.
            // The cursor anchor is linear in height (pos = ground + h·k), so this keeps the point under
            // the cursor pinned on every frame of the ease, not just at the end. Once the height has
            // arrived (a pure re-centre, see GlideCentre) the plain easing factor takes over.
            float dh = targetHeight - fromY;
            float f = Mathf.Abs(dh) > 0.0001f * Mathf.Max(1f, targetHeight)
                ? Mathf.Clamp01((pos.y - fromY) / dh)
                : k;
            pos.x = Mathf.Lerp(pos.x, anchorXZ.x, f);
            pos.z = Mathf.Lerp(pos.z, anchorXZ.y, f);
        }

        transform.position = pos;
    }

    /// Exponential ease in LOG space: each frame closes the same fraction of the remaining zoom RATIO,
    /// with a cap on how many e-folds of zoom one second may cover.
    ///
    /// The ease used to be linear in height, which is right for a scroll notch and wrong for a big
    /// change. Pulling back from a planet (h ~ 1) to the galaxy (h ~ 4000) moved the camera ~600 units on
    /// the FIRST frame — a 600x zoom in one step, i.e. a snap, then a long crawl. In log space every frame
    /// is the same visual amount of zoom, in and out, at every scale; the cap (MaxZoomRate) stops a long
    /// fly-in from covering 3x on its first frame. A wheel notch never reaches the cap, so the wheel feels
    /// as before. Falls back to linear for a non-positive end (a follow height can briefly be tiny).
    static float EaseHeight(float a, float b, float k)
    {
        if (a <= 0.0001f || b <= 0.0001f) return Mathf.Lerp(a, b, k);
        float cap = MaxZoomRate * Time.unscaledDeltaTime;
        float step = Mathf.Clamp(Mathf.Log(b / a) * k, -cap, cap);
        return a * Mathf.Exp(step);
    }

    /// Fastest the eased zoom may change, in e-folds per second. A wheel notch is ~0.6 e-folds and never
    /// reaches it; only the long glides (Home, Focus from the galaxy view) do.
    const float MaxZoomRate = 9f;

    /// How fast the camera converges on its zoom target, in e-folds per second.
    const float ZoomEaseRate = 10f;

    /// Toggle for cursor-anchored zoom. On by default; here so the behaviour has a name.
    public static bool ZoomToCursor = true;

    private void KeepCameraAngle()
    {
        // Fixed top-down pitch, free yaw. See the Yaw region below.
        transform.rotation = Quaternion.Euler(Pitch, yaw, 0);
    }

    // ============================================================================================
    // YAW — spinning the view around.
    //
    // The camera was locked to a single compass bearing: KeepCameraAngle rebuilt the rotation every frame
    // from `transform.eulerAngles.y`, which nothing ever wrote, so it was always 0. Yaw is now real state.
    //
    // PITCH STAYS FIXED at 55 degrees, deliberately. It is a `const` that HeightToFrame and UpdateClipPlanes
    // both solve geometry against, and every render-tier boundary in GalaxyLOD is derived from
    // HeightToFrame — so making pitch adjustable would move the framing height, and with it the zoom
    // thresholds, every time the player tilted the view. Yaw has no such coupling: spinning about the
    // world's up axis leaves every one of those distances unchanged.
    // ============================================================================================

    float yaw;

    /// Current bearing in degrees. Setting it takes effect on the next frame's KeepCameraAngle.
    public float Yaw
    {
        get => yaw;
        set { yaw = Mathf.Repeat(value, 360f); KeepCameraAngle(); }
    }

    /// Spin the view, ORBITING the point currently at screen centre rather than the camera's own position.
    ///
    /// This distinction is the whole feature. Rotating in place pivots about the camera, and because the
    /// camera looks down at 55 degrees it sits `h / tan(55)` ≈ 0.7*h to one side of what it is actually
    /// looking at — so at galaxy zoom a 90-degree turn swings the thing you were studying thousands of
    /// units across the screen, and a half-turn throws the whole galaxy out of frame. Orbiting the
    /// look-at point keeps the subject nailed to the middle, which is what "spin the view around" means.
    public void RotateBy(float degrees)
    {
        if (Mathf.Abs(degrees) < 0.0001f) return;

        Vector3 pivot = GroundAtScreenCentre();
        Vector3 offset = transform.position - pivot;
        // Rotate the camera's offset from the pivot about world up, then set the bearing to match.
        offset = Quaternion.AngleAxis(degrees, Vector3.up) * offset;
        transform.position = pivot + offset;

        // A yaw change invalidates a zoom anchor solved for the previous bearing — otherwise the eased
        // X/Z keeps pulling toward a point that no longer means what it did.
        ClearAnchor();
        haveGravAnchor = false;   // same for the local-gravity cursor anchor (its slopes were for the old yaw)
        yawGlide = false;         // the player turning takes over from a Home / bookmark turn
        Yaw = yaw + degrees;
    }

    public void ResetRotation() => RotateBy(-yaw);

    /// The point on the y=0 plane under the middle of the screen — what the camera is looking at.
    Vector3 GroundAtScreenCentre()
    {
        Vector3 p = transform.position;
        Vector3 f = transform.forward;

        // Guard a level or upward-facing camera; with the pitch fixed at 55 this cannot happen, but the
        // division is the kind that turns into a NaN position if it ever does.
        if (f.y > -0.01f) return new Vector3(p.x, 0f, p.z);

        float t = p.y / -f.y;
        return p + f * t;
    }

    /// Ease the zoom to frame a circle of this radius around whatever is in view (or followed).
    public void FrameRadius(float radius)
    {
        if (radius <= 0f) return;
        targetHeight = Mathf.Clamp(HeightToFrame(radius), ZoomFloor(), ZoomCeiling());
    }

    /// One notch of zoom, for UI buttons. Positive pulls out, negative pushes in — the same proportional
    /// step the wheel uses, and clamped by the same floor and ceiling, so a button press and a wheel click
    /// are the same action.
    public void NudgeZoom(int notches)
    {
        if (notches == 0) return;
        // Same as panning and rotating: a deliberate camera move overrides wherever the last cursor-
        // anchored zoom was still easing toward, or X/Z keeps drifting to a stale anchor point.
        ClearAnchor();
        float factor = Mathf.Exp(notches * 0.35f);
        float nudged = Mathf.Clamp(targetHeight * factor, ZoomFloor(), ZoomCeiling());
        // Zooming out by button leaves local gravity at the same exit height the wheel does.
        if (gravityBody != null && notches > 0) nudged = GravityWheel(false, nudged);
        targetHeight = nudged;
        UpdateClipPlanes();
    }

    /// Degrees per second while a rotate button is held, and per 100px of middle-drag.
    public const float RotateSpeed = 90f;
    const float RotateDragPerPixel = 0.35f;

    bool dragRotating;
    Vector3 lastDragPos;

    // Middle-mouse drag spins the view. Middle button because left is selection and right is orders and
    // grab-pan (RightDrag) — this is the one button with nothing else on it.
    //
    // Q / E (2026-12-18, docs/camera.md) turn it too, as they do on the surface and in fly mode's sister
    // viewers. EASED: the turn rate ramps up over ~0.12 s and coasts out over ~0.15 s (exponential, on
    // unscaled time, so it feels the same at any game speed or frame rate). The drag stays 1:1 — a hand on
    // the mouse wants the view to move exactly with it. Not with Ctrl or Alt held: Ctrl+Shift+E is the dev
    // battle spawn (DevBattle) and Alt is the bookmark modifier.
    void HandleRotationInput(bool keys)
    {
        // A middle press that starts on a window belongs to the window, not to the view behind it.
        if (Input.GetMouseButtonDown(2) && !UIScroll.PointerOverWindow())
        {
            dragRotating = true;
            lastDragPos = Input.mousePosition;
        }
        else if (Input.GetMouseButtonUp(2) || !Input.GetMouseButton(2))
        {
            dragRotating = false;
        }

        if (dragRotating)
        {
            Vector3 d = Input.mousePosition - lastDragPos;
            lastDragPos = Input.mousePosition;
            if (Mathf.Abs(d.x) > 0.01f) RotateBy(d.x * RotateDragPerPixel);
        }

        float want = 0f;
        bool mod = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)
                || Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
        if (!mod && keys)
        {
            if (Input.GetKey(KeyCode.Q)) want -= 1f;
            if (Input.GetKey(KeyCode.E)) want += 1f;
        }
        want *= RotateSpeed * CameraPrefs.PanSpeed * (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift) ? 2f : 1f);
        float dt = Time.unscaledDeltaTime;
        float rate = want != 0f ? TurnAccelRate : TurnStopRate;
        yawVel = Mathf.Lerp(yawVel, want, 1f - Mathf.Exp(-rate * dt));
        if (want == 0f && Mathf.Abs(yawVel) < 0.5f) yawVel = 0f;
        if (yawVel != 0f) RotateBy(yawVel * dt);
    }

    float yawVel;                       // eased Q / E turn rate, degrees per second
    const float TurnAccelRate = 18f;    // e-folds per second toward the held turn
    const float TurnStopRate = 14f;     // ...and back to rest once released

    // ---- Eased bearing changes (Home, bookmarks) -----------------------------------------------------
    bool yawGlide;
    float yawGoal;
    const float YawGlideRate = 6f;      // e-folds per second (~0.5 s to settle)

    void BeginYawGlide(float toYaw)
    {
        yawGoal = Mathf.Repeat(toYaw, 360f);
        yawGlide = Mathf.Abs(Mathf.DeltaAngle(yaw, yawGoal)) > 0.01f;
    }

    /// Per Update: turn a step toward yawGoal, orbiting the point at screen centre (as RotateBy does) when
    /// free, or just turning when following (the follow placement re-centres the subject every frame).
    /// Unlike RotateBy it keeps the glide anchor: GlideTo solved that anchor for the FINAL bearing.
    void StepYawGlide()
    {
        if (!yawGlide) return;
        float d = Mathf.DeltaAngle(yaw, yawGoal);
        float step = d * (1f - Mathf.Exp(-YawGlideRate * Time.unscaledDeltaTime));
        if (Mathf.Abs(d) < 0.05f) { step = d; yawGlide = false; }
        if (!following)
        {
            Vector3 pivot = GroundAtScreenCentre();
            transform.position = pivot + Quaternion.AngleAxis(step, Vector3.up) * (transform.position - pivot);
        }
        haveGravAnchor = false;
        Yaw = yaw + step;
    }

    // ---- Grab-pan: right-drag (2026-12-18) -------------------------------------------------------------
    //
    // The ground point under the cursor stays under the cursor. Done INCREMENTALLY: each frame the cursor's
    // last and current positions are cast onto the plane being looked at with the same camera pose, and the
    // camera moves by the difference — for a pure translation that is exact, so the grabbed point is
    // pinned, and nothing accumulates. The drag starts from the PRESS position, so the few pixels the
    // RightDrag threshold swallowed are applied on the first frame (no jump). In local gravity the look
    // point moves in the world's own frame (gravityPan), measured against where the world was when the
    // camera was last placed, so a moving world does not smear the drag. On release the last drag speed
    // carries on as a short coast (the WASD coast). Settings' "Invert drag" moves the camera WITH the mouse.
    bool grabbing;
    Vector2 grabLast;
    Vector3 grabVel;

    void HandleDragPan()
    {
        bool drag = RightDrag.Dragging && !RightDrag.StartedOverUI;
        if (!drag) { if (grabbing) EndDragPan(true); return; }
        if (cam == null) cam = GetComponent<Camera>();
        if (cam == null) return;

        if (!grabbing)
        {
            grabbing = true;
            grabLast = RightDrag.StartPos;
            grabVel = Vector3.zero;
            panVel = Vector3.zero;
            ClearAnchor();
            yawGlide = false;
            panGlide = false;
            diveCentring = false;
            haveGravAnchor = false;
            if (gravityBody == null && following) ClearFocus();   // like WASD: a drag takes the camera
        }

        Vector2 m = Input.mousePosition;
        float dt = Mathf.Max(Time.unscaledDeltaTime, 1e-4f);
        Vector3 move = Vector3.zero;
        if ((m - grabLast).sqrMagnitude > 0.0001f)
        {
            float planeY = gravityBody != null ? gravityLast.y : 0f;
            if (RayAtHeight(cam.ScreenPointToRay(grabLast), planeY, out Vector3 a)
                && RayAtHeight(cam.ScreenPointToRay(m), planeY, out Vector3 b))
            {
                move = a - b;                               // the world follows the cursor
                move.y = 0f;
                if (CameraPrefs.InvertDrag) move = -move;   // ...or the camera does
                // A ray grazing the horizon can throw the hit miles away: never move more than a few
                // camera heights in one frame.
                float cap = Mathf.Max(PanRefHeight, 0.01f) * 4f;
                if (move.sqrMagnitude > cap * cap) move = move.normalized * cap;
            }
            grabLast = m;
        }

        if (gravityBody != null)
        {
            gravityPan.x += move.x;
            gravityPan.y += move.z;
            CheckGravityPanExit();
        }
        else transform.position += move;
        grabVel = Vector3.Lerp(grabVel, move / dt, 1f - Mathf.Exp(-GrabVelFilter * dt));
    }

    /// Stop a grab-pan; with `fling`, hand its last speed to the WASD coast.
    void EndDragPan(bool fling)
    {
        if (!grabbing) return;
        grabbing = false;
        if (fling && (!following || gravityBody != null))
        {
            float cap = Mathf.Max(PanRefHeight, 0.01f) * 6f;   // camera heights per second
            panVel = Vector3.ClampMagnitude(grabVel, cap);
        }
        grabVel = Vector3.zero;
    }

    const float GrabVelFilter = 25f;

    // ---- Double-click to fly (2026-12-18) -----------------------------------------------------------
    //
    // A second left press within DoubleClick.Window: on a world (or its well) = Focus it (local gravity);
    // on a ship = follow it; on a star = centre it; on empty map = glide the view centre there (inside a
    // world's well: glide the look point within the well). In the galaxy view, the nearest system star
    // within StarSnapPx = centre it. This ADDS to what a double-click already does (a world's Planetary
    // Viewer, a ship's select-all-of-class, a star's overview) and never replaces it. Settings can turn it
    // off ("Double-click flies the camera").
    DoubleClick dbl;
    const float StarSnapPx = 30f;
    bool panGlide;
    Vector2 panGlideTo;
    const float PanGlideRate = 6f;

    void HandleDoubleClick()
    {
        if (!Input.GetMouseButtonDown(0)) return;
        var es = EventSystem.current;
        if ((es != null && es.IsPointerOverGameObject()) || UIScroll.PointerOverWindow()) { dbl.Reset(); return; }
        if (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)) { dbl.Reset(); return; }   // box select
        if (FleetMovementController.Instance != null && FleetMovementController.Instance.IsTargeting) { dbl.Reset(); return; }
        if (!dbl.Press(Input.mousePosition)) return;
        if (!CameraPrefs.DoubleClickFly || cam == null) return;
        FlyToCursor();
    }

    void FlyToCursor()
    {
        Vector2 mouse = Input.mousePosition;
        if (GalaxyLOD.SystemMode && MapPicker.UnderCursor(out MapPick hit))
        {
            switch (hit.kind)
            {
                case MapPickKind.Body:
                case MapPickKind.Well:
                    if (hit.body != null && hit.body.visualObject != null)
                    {
                        // Already riding this world: a double-click on it glides it back to the middle.
                        if (gravityBody == hit.body) { panGlide = true; panGlideTo = Vector2.zero; haveGravAnchor = false; diveCentring = false; return; }
                        FocusAndZoom(hit.body.visualObject.transform, hit.body.surfaceSize, true);
                        return;
                    }
                    break;
                case MapPickKind.Unit:
                    if (hit.unit != null) { FocusUnit(hit.unit); return; }
                    break;
                case MapPickKind.Star:
                    if (hit.star != null) { GlideCentre(hit.star.transform.position); return; }
                    break;
            }
        }

        if (!GalaxyLOD.SystemMode)
        {
            // Galaxy view: snap to the nearest system star near the cursor.
            var g = SystemContext.Galaxy;
            if (g != null && g.systems != null)
            {
                StarSystemData best = null;
                float bestD = StarSnapPx * StarSnapPx;
                foreach (var sys in g.systems)
                {
                    if (sys == null) continue;
                    Vector3 sp = cam.WorldToScreenPoint(sys.galaxyPosition);
                    if (sp.z <= 0f) continue;
                    float d = ((Vector2)sp - mouse).sqrMagnitude;
                    if (d < bestD) { bestD = d; best = sys; }
                }
                if (best != null) { GlideCentre(best.galaxyPosition); return; }
            }
        }

        Ray r = cam.ScreenPointToRay(mouse);
        if (gravityBody != null)
        {
            // Inside a world's well: glide the look point there in the world's own frame.
            if (!RayAtHeight(r, gravityLast.y, out Vector3 p)) return;
            Vector2 rel = new Vector2(p.x - gravityLast.x, p.z - gravityLast.z);
            float lim = ZoomFieldRules.LocalRadius(gravityBody) * 0.95f;
            panGlideTo = Vector2.ClampMagnitude(rel, lim);
            panGlide = true;
            haveGravAnchor = false;
            diveCentring = false;
            return;
        }
        if (RayAtHeight(r, 0f, out Vector3 ground)) GlideCentre(ground);
    }

    // ---- Camera bookmarks (2026-12-18) --------------------------------------------------------------
    //
    // Alt+Shift+1..5 saves the view, Alt+1..5 flies back to it. Alt because every other digit chord is a
    // control group's (ControlGroupInput: plain, Shift, Ctrl, Ctrl+Shift, Ctrl+Alt), which stands down for
    // Alt alone. A view on a world (local gravity) or on a followed ship is saved AS that subject, so it
    // comes back to the world wherever its orbit has taken it; anything else is a point on the map, a height
    // and a bearing. Session only (not in the save file).
    struct Bookmark
    {
        public bool set;
        public CelestialBody body;
        public Unit unit;
        public Vector3 look;
        public float height, yaw;
    }

    public const int BookmarkCount = 5;
    static readonly Bookmark[] bookmarks = new Bookmark[BookmarkCount + 1];   // 1..5
    string bookmarkNote; float bookmarkNoteUntil;

    void HandleBookmarks()
    {
        bool alt = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
        if (!alt) return;
        if (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)) return;   // Ctrl+Alt: detach
        for (int i = 1; i <= BookmarkCount; i++)
        {
            if (!Input.GetKeyDown(KeyCode.Alpha0 + i) && !Input.GetKeyDown(KeyCode.Keypad0 + i)) continue;
            bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            if (shift) SaveBookmark(i); else RecallBookmark(i);
            return;
        }
    }

    public void SaveBookmark(int i)
    {
        if (i < 1 || i > BookmarkCount) return;
        var b = new Bookmark { set = true, yaw = yaw, height = targetHeight };
        if (gravityBody != null) b.body = gravityBody;
        else if (following && followUnit != null) b.unit = followUnit;
        b.look = GroundAtScreenCentre();
        bookmarks[i] = b;
        string what = b.body != null ? b.body.name : b.unit != null ? b.unit.name : "this view";
        BookmarkNote($"Camera bookmark {i} saved: {what}  <color=#9FB4C8>(Alt+{i} returns)</color>");
    }

    public void RecallBookmark(int i)
    {
        if (i < 1 || i > BookmarkCount) return;
        var b = bookmarks[i];
        if (!b.set) { BookmarkNote($"No camera bookmark {i} yet  <color=#9FB4C8>(Alt+Shift+{i} saves one)</color>"); return; }

        if (b.body != null && b.body.visualObject != null)
        {
            BeginYawGlide(b.yaw);
            FocusAndZoom(b.body.visualObject.transform, b.body.surfaceSize, true);
            if (gravityBody == b.body) targetHeight = Mathf.Clamp(b.height, ZoomFloor(), EnterHeightFor(b.body) * 0.95f);
            BookmarkNote($"Camera bookmark {i}: {b.body.name}");
            return;
        }
        if (b.unit != null && !b.unit.IsDestroyed && UnitVisuals.TransformOf(b.unit) != null)
        {
            BeginYawGlide(b.yaw);
            FocusUnit(b.unit);
            targetHeight = Mathf.Max(b.height, ZoomFloor());
            BookmarkNote($"Camera bookmark {i}: {b.unit.name}");
            return;
        }
        float h = Mathf.Clamp(b.height, freeLookMinHeight, ZoomCeiling());
        if (WithinGlide(b.look, h)) GlideTo(b.look, h, b.yaw);
        else { Yaw = b.yaw; JumpTo(b.look, h); }   // across the galaxy: a cut, like Focus
        BookmarkNote($"Camera bookmark {i}");
    }

    void BookmarkNote(string text) { bookmarkNote = text; bookmarkNoteUntil = Time.unscaledTime + 2.2f; }

    /// Is a bookmark set (for UI)?
    public static bool HasBookmark(int i) => i >= 1 && i <= BookmarkCount && bookmarks[i].set;

    // ---- Precise rendering of a close follow (2026-12-18, RenderOrigin) -------------------------------
    //
    // Following a SHIP up close puts the camera a few hundredths of a unit from a hull ~2,500 units from
    // the scene origin, where a float resolves ~0.00024: several pixels of swim on the hull and the camera.
    // When that rounding would be visible (PreciseOnPx, with hysteresis), RenderOrigin draws the frame with
    // the followed subject at (0, 0, 0) and the camera placed from `renderRel`, an offset worked out in
    // small numbers (the follow's own look offset minus the slant), exactly as the surface view does.
    Vector3 renderRel;
    bool haveRenderRel, precise;
    const float PreciseOnPx = 0.4f, PreciseOffPx = 0.25f;

    /// For RenderOrigin: the transform to put at the origin and the camera's pose relative to it, when a
    /// close follow needs the precise frame. False otherwise.
    public bool PreciseFollow(out Transform anchor, out Vector3 rel, out Quaternion rot)
    {
        anchor = followTarget; rel = renderRel; rot = transform.rotation;
        return precise && haveRenderRel && following && followTarget != null && isActiveAndEnabled
            && renderRelFrame >= Time.frameCount - 1 && !OtherCameraOwner();
    }

    int renderRelFrame = -10;

    /// Something else drives the camera this frame (the same list Update / LateUpdate stand down for).
    static bool OtherCameraOwner()
        => GenesisCamera.Active || FreeFlyCamera.Active || SurfaceCamera.Active || BattlefieldViewer.Active
        || GroundUnitGallery.Active || SpaceBattleSandbox.OwnsCamera;

    /// Would float rounding at the subject's distance from the origin show on screen at this range?
    void UpdatePrecise(Vector3 subject, float range)
    {
        if (cam == null) cam = GetComponent<Camera>();
        float m = Mathf.Max(Mathf.Abs(subject.x), Mathf.Max(Mathf.Abs(subject.y), Mathf.Abs(subject.z)));
        float ulp = m * 1.1920929e-7f;   // float spacing at that magnitude (upper bound)
        float fov = cam != null ? cam.fieldOfView : 60f;
        float view = Mathf.Max(1e-6f, 2f * range * Mathf.Tan(fov * 0.5f * Mathf.Deg2Rad));
        float px = ulp / view * Screen.height;
        precise = precise ? px > PreciseOffPx : px > PreciseOnPx;
    }

    void OnDisable() { haveRenderRel = false; precise = false; }
}
