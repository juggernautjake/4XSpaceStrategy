using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using TMPro;

// ============================================================================================
// THE MAP PICKER — one place decides what a click on the system map means (2026-12-09)
//
// "I don't want to be trying to click on a planet from the top of solar system view, and click on a
// ship or the moon that's in front of it. And when zoomed in, I want to be able to click on individual
// ships/fleets and stations etc, and I can't do that when multiple things have overlapping interact
// fields."
//
// Before this, every clickable thing carried its own oversized collider (ClickColliderScaler adds up
// to twelve world units as you zoom out) and Unity's nearest-hit test plus ClickPriority's hand-overs
// decided the winner. Pick fields overlapped at every zoom, so the answer was a coin flip between a
// planet, its moon and the ships parked round it. Now the decision is made here, in SCREEN SPACE, from
// what is actually drawn, and every map consumer asks the same question:
//
//   * the left-click router (MapPickerDriver, below)          * the hover ring (NameplateManager)
//   * the ship hover bracket + label (ShipMarkers)            * right-click orders and the object menu
//   * "which ship is under the cursor" (ClickPriority)          (FleetMovementController)
//   * box-select / click-away "did that land on anything" (BoxSelectController, PlanetUI)
//
// TIERS — decided PER GRAVITY WELL, so the rules fall out of the zoom rather than a global switch:
//
//   A well is OPEN when it is the camera's local gravity (CameraController.LocalGravityPlanet), or the
//   camera is low enough over it that zooming in would enter it (CameraController.EnterHeightFor).
//   Otherwise it is CLOSED.
//
//   CLOSED well (solar-system view): the well's own disc is the ONLY thing in it you can click — a
//   generous screen circle of its radius. Clicking it flies the camera into that planet's local gravity
//   and selects the PLANET. Moons, ships and stations inside it are not individually clickable; hovering
//   them highlights the well.
//
//   OPEN well (planet view): the well is no longer an interactable. Everything inside shrinks to its
//   drawn footprint (screen radius, floored at MinPickPx) — the planet on its disc, each moon, each ship
//   marker or hull, each stack badge.
//
//   Outside every well: fleets and ships are always clickable (a generous marker radius), stars and
//   suns as before, belt rocks on their drawn disc.
//
// OVERLAPS — the candidate with the lowest SCORE wins: distance from the cursor in pixels plus a quarter
// of its pick radius. So the nearest thing wins, and between two things equally near, the SMALLER one
// (a ship over the planet behind it, a moon over the well it sits in). Ships get a hair of extra
// priority on an exact tie.
//
// COST — screen-space maths only, no physics. Hover is cached per frame and only recomputed when the
// mouse or the camera moved (or 0.1 s passed, for things moving under a still cursor). No allocations:
// the well list is reused, and the stars come from a registry rather than a scene search.
// ============================================================================================
public enum MapPickKind { None, Well, Body, Star, Unit }

public struct MapPick
{
    public MapPickKind kind;
    public CelestialBody body;        // Well: its planet. Body: the planet / moon / belt rock.
    public StarInteraction star;      // Star
    public Unit unit;                 // Unit: the ship, or a stack's lead
    public List<Unit> stack;          // Unit: every ship a stack badge stands for; null for one ship
    public Vector2 screen;            // its centre on screen
    public float screenRadius;        // its pick radius in pixels (a well: the well's on-screen radius)
}

public static class MapPicker
{
    /// Smallest pick radius anything gets in an open well — "a small minimum like 6–8 px".
    public const float MinPickPx = 7f;
    /// A ship marker's glyph (9x9 texels at 2x) inside an open well: its own footprint, no halo.
    public const float MarkerPickPx = 10f;
    /// A fleet out in open space at solar-system zoom: generous, it is the only thing there.
    public const float FreeMarkerPickPx = 14f;
    /// A star's floor, so a distant sun stays a target.
    public const float StarMinPx = 12f;
    /// A closed well's floor, so a planet seen from far out is still easy to hit.
    public const float WellMinPx = 16f;
    /// Score = distance + SizeBias x radius: nearest wins, the smaller target wins a tie.
    const float SizeBias = 0.25f;

    /// The picker owns map clicks in system view (galaxy view has its own proxy colliders).
    public static bool Owns => GalaxyLOD.SystemMode && Camera.main != null && !GenesisCamera.Active;

    /// True while the router is acting on a pick — ShipSelect accepts map clicks only then.
    public static bool Dispatching { get; private set; }

    struct Well
    {
        public CelestialBody b;
        public Vector3 pos;
        public float r;
        public bool open;
    }

    static readonly List<Well> wells = new List<Well>(64);

    // ---- hover cache ---------------------------------------------------------------------------

    static int cacheFrame = -1;
    static bool cacheHas;
    static MapPick cachePick;
    static Vector2 lastMouse = new Vector2(-1f, -1f);
    static Vector3 lastCamPos;
    static Quaternion lastCamRot;
    static float lastAt = -10f;

    /// What a left click at the cursor would pick right now (and what hover shows). None over a window,
    /// while a box is being dragged, or outside system view.
    public static bool UnderCursor(out MapPick hit)
    {
        if (Time.frameCount != cacheFrame)
        {
            cacheFrame = Time.frameCount;
            var es = EventSystem.current;
            bool blocked = !Owns || BoxSelectController.Dragging || (es != null && es.IsPointerOverGameObject());
            if (blocked)
            {
                cacheHas = false;
                cachePick = default;
                lastAt = -10f;   // recompute the moment the cursor comes back
            }
            else
            {
                var cam = Camera.main;
                Vector2 m = Input.mousePosition;
                Transform ct = cam.transform;
                bool stale = m != lastMouse || ct.position != lastCamPos || ct.rotation != lastCamRot
                             || Time.unscaledTime - lastAt > 0.1f
                             || Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(1);
                if (stale)
                {
                    lastMouse = m; lastCamPos = ct.position; lastCamRot = ct.rotation; lastAt = Time.unscaledTime;
                    cacheHas = Pick(m, out cachePick);
                }
            }
        }
        hit = cachePick;
        return cacheHas;
    }

    /// Would a click here land on anything at all — a picked target, or a comet / derelict (which keep
    /// their own colliders)? The "was that a click on empty space" question for deselect / click-away.
    public static bool ClickWouldHitSomething()
    {
        if (UnderCursor(out _)) return true;
        var cam = Camera.main;
        if (cam == null) return false;
        if (!Physics.Raycast(cam.ScreenPointToRay(Input.mousePosition), out RaycastHit rh, Mathf.Infinity)) return false;
        var col = rh.collider;
        return col != null && (col.GetComponentInParent<CometClick>() != null || col.GetComponentInParent<DerelictClick>() != null);
    }

    /// For colliders the picker does not know (comets, derelicts): should their own OnMouseDown stand
    /// down because the picker has a target under the cursor?
    public static bool ClaimsClick() => Owns && UnderCursor(out _);

    // ---- the pick --------------------------------------------------------------------------------

    /// The single best target at a screen point under the tier rules in the header.
    public static bool Pick(Vector2 screen, out MapPick hit)
    {
        hit = default;
        var cam = Camera.main;
        if (cam == null || !GalaxyLOD.SystemMode) return false;

        Transform ct = cam.transform;
        Vector3 camPos = ct.position;
        Vector3 right = ct.right;
        CelestialBody lgPlanet = CameraController.LocalGravityPlanet;
        float best = float.MaxValue;
        wells.Clear();

        // ---- worlds and wells ----
        var g = SystemContext.Galaxy;
        if (g != null && g.systems != null)
        {
            float cull = camPos.y * 6f + 2500f;
            for (int si = 0; si < g.systems.Count; si++)
            {
                var sys = g.systems[si];
                if (sys == null || sys.bodies == null) continue;
                float sx = sys.galaxyPosition.x - camPos.x, sz = sys.galaxyPosition.z - camPos.z;
                if (sx * sx + sz * sz > cull * cull) continue;
                // A fogged system shows its star only (and at most a giant's black silhouette, which
                // has never been selectable).
                if (VisibilityService.Unexplored(sys)) continue;

                for (int bi = 0; bi < sys.bodies.Count; bi++)
                {
                    var b = sys.bodies[bi];
                    if (!Shown(b)) continue;
                    Vector3 wp = b.visualObject.transform.position;

                    if (ZoomFieldRules.IsHost(b))
                    {
                        float r = ZoomFieldRules.Radius(b);
                        bool open = b == lgPlanet || camPos.y - wp.y <= CameraController.EnterHeightFor(b);
                        wells.Add(new Well { b = b, pos = wp, r = r, open = open });
                        if (!open)
                        {
                            Vector3 s = cam.WorldToScreenPoint(wp);
                            if (s.z <= 0f) continue;
                            float sr = Mathf.Max(WellMinPx, ScreenRadius(cam, wp, right, r, s));
                            Consider(screen, s, sr, 0f, ref best, ref hit, MapPickKind.Well, b);
                            continue;   // the planet, its moons and its ships ARE the well at this tier
                        }
                    }

                    ConsiderBody(cam, right, screen, b, ref best, ref hit);
                    if (b.moons != null)
                        for (int mi = 0; mi < b.moons.Count; mi++)
                        {
                            var m = b.moons[mi];
                            if (Shown(m)) ConsiderBody(cam, right, screen, m, ref best, ref hit);
                        }
                }
            }
        }

        // ---- stars ----
        var stars = StarInteraction.All;
        for (int i = 0; i < stars.Count; i++)
        {
            var si = stars[i];
            if (si == null || !si.isActiveAndEnabled) continue;
            var bind = si.GetComponent<ConcealBinding>();
            if (bind != null && bind.Concealed) continue;
            Transform t = si.transform;
            Vector3 s = cam.WorldToScreenPoint(t.position);
            if (s.z <= 0f) continue;
            float sr = Mathf.Max(StarMinPx, ScreenRadius(cam, t.position, right, Mathf.Max(0.01f, t.lossyScale.x * 0.5f), s));
            float d = Vector2.Distance(screen, s);
            if (d > sr) continue;
            float score = d + SizeBias * sr;
            if (score >= best) continue;
            best = score;
            hit = new MapPick { kind = MapPickKind.Star, star = si, screen = s, screenRadius = sr };
        }

        // ---- ships, stations and stacks (from what ShipMarkers drew last frame) ----
        var sm = ShipMarkers.Instance;
        if (sm != null)
        {
            float scale = sm.PickScale;

            for (int i = 0; i < sm.ItemCount; i++)
            {
                sm.GetItem(i, out Unit lead, out List<Unit> members, out Vector2 pos, out float alpha, out CelestialBody at);
                if (lead == null || lead.IsDestroyed || alpha < 0.2f) continue;   // faded: the hull is picked below
                int where = WellOf(lead, at);
                if (where == Closed) continue;
                float sr = (where == Free ? FreeMarkerPickPx : MarkerPickPx) * scale;
                float d = Vector2.Distance(screen, pos);
                if (d > sr) continue;
                float score = d + SizeBias * sr - 0.01f;
                if (score >= best) continue;
                best = score;
                hit = new MapPick { kind = MapPickKind.Unit, unit = lead, stack = members, screen = pos, screenRadius = sr };
            }

            for (int i = 0; i < sm.HullCount; i++)
            {
                sm.GetHull(i, out Unit u, out Vector2 pos, out float hullPx, out float alpha, out bool inStack);
                if (u == null || u.IsDestroyed || inStack || alpha >= 0.2f) continue;   // its marker stands for it
                int where = WellOf(u, null);
                if (where == Closed) continue;
                float sr = Mathf.Max(MinPickPx * scale, hullPx * 0.5f);
                float d = Vector2.Distance(screen, pos);
                if (d > sr) continue;
                float score = d + SizeBias * sr - 0.01f;
                if (score >= best) continue;
                best = score;
                hit = new MapPick { kind = MapPickKind.Unit, unit = u, stack = null, screen = pos, screenRadius = sr };
            }
        }

        return hit.kind != MapPickKind.None;
    }

    const int Free = 0, Open = 1, Closed = 2;

    /// Is this ship in open space, in an open well, or in a closed one? Docked ships go with the world
    /// they are docked at; everything else by where it is drawn.
    static int WellOf(Unit u, CelestialBody dockedAt)
    {
        CelestialBody at = dockedAt != null ? dockedAt : u.location;
        if (at != null)
        {
            CelestialBody host = at.parentBody != null ? at.parentBody : at;
            for (int i = 0; i < wells.Count; i++)
                if (wells[i].b == host) return wells[i].open ? Open : Closed;
        }
        var t = UnitVisuals.TransformOf(u);
        if (t == null) return Free;
        Vector3 p = t.position;
        int result = Free;
        for (int i = 0; i < wells.Count; i++)
        {
            var w = wells[i];
            float dx = p.x - w.pos.x, dz = p.z - w.pos.z;
            if (dx * dx + dz * dz > w.r * w.r) continue;
            if (!w.open) return Closed;
            result = Open;
        }
        return result;
    }

    static void ConsiderBody(Camera cam, Vector3 right, Vector2 screen, CelestialBody b, ref float best, ref MapPick hit)
    {
        Transform t = b.visualObject.transform;
        Vector3 s = cam.WorldToScreenPoint(t.position);
        if (s.z <= 0f) return;
        float sr = Mathf.Max(MinPickPx, ScreenRadius(cam, t.position, right, Mathf.Max(0.01f, t.lossyScale.x * 0.5f), s));
        Consider(screen, s, sr, 0f, ref best, ref hit, MapPickKind.Body, b);
    }

    static void Consider(Vector2 screen, Vector3 s, float sr, float bias, ref float best, ref MapPick hit,
                         MapPickKind kind, CelestialBody b)
    {
        float d = Vector2.Distance(screen, s);
        if (d > sr) return;
        float score = d + SizeBias * sr + bias;
        if (score >= best) return;
        best = score;
        hit = new MapPick { kind = kind, body = b, screen = s, screenRadius = sr };
    }

    /// The on-screen radius of a world-space radius at `wp` (measured sideways, the axis a flat well is
    /// not foreshortened on).
    static float ScreenRadius(Camera cam, Vector3 wp, Vector3 right, float worldR, Vector3 sCentre)
    {
        Vector3 e = cam.WorldToScreenPoint(wp + right * worldR);
        float dx = e.x - sCentre.x, dy = e.y - sCentre.y;
        return Mathf.Sqrt(dx * dx + dy * dy);
    }

    /// Drawn, revealed and not concealed — the only bodies the player can point at.
    static bool Shown(CelestialBody b)
    {
        if (b == null || b.visualObject == null || !b.visualObject.activeInHierarchy) return false;
        var bind = b.visualObject.GetComponent<ConcealBinding>();
        return bind == null || !bind.Concealed;
    }

    // ---- acting on a pick --------------------------------------------------------------------------

    /// Do what a left click on this target means. Called by MapPickerDriver only.
    public static void Dispatch(MapPick hit)
    {
        Dispatching = true;
        try
        {
            switch (hit.kind)
            {
                case MapPickKind.Unit:
                    ShipSelect.Click(hit.unit, hit.stack);
                    break;
                case MapPickKind.Well:
                    // Fly into the planet's local gravity and select the PLANET — never a moon or a ship
                    // that happened to be drawn in front of it.
                    PlanetClick.Select(hit.body);
                    var camCtl = CameraController.Instance;
                    if (camCtl != null) camCtl.FlyIntoLocalGravity(hit.body);
                    break;
                case MapPickKind.Body:
                    PlanetClick.Select(hit.body);
                    break;
                case MapPickKind.Star:
                    if (hit.star != null) hit.star.Activate();
                    break;
            }
        }
        finally { Dispatching = false; }
        lastAt = -10f;   // the world may have changed under the cursor (a camera flight starts)
    }
}

// ============================================================================================
// THE LEFT-CLICK ROUTER, and the "Local Gravity: <name>" indicator.
//
// Runs before every other Update (execution order -100), which is where Unity's OnMouseDown used to
// land, so PlanetUI's click-away and BoxSelectController see a click that has already been resolved —
// exactly the ordering the old collider handlers gave them.
// ============================================================================================
[DefaultExecutionOrder(-100)]
public class MapPickerDriver : MonoBehaviour
{
    public static MapPickerDriver Instance;

    Canvas canvas;
    RectTransform plate;
    TMP_Text label;
    CelestialBody shownFor;

    public static void Create()
    {
        if (Instance != null) return;
        Instance = new GameObject("MapPicker").AddComponent<MapPickerDriver>();
    }

    void Awake()
    {
        Instance = this;
        canvas = UIFactory.CreateCanvas("LocalGravityCanvas", 46);
        canvas.transform.SetParent(transform, false);
        var gr = canvas.GetComponent<UnityEngine.UI.GraphicRaycaster>();
        if (gr != null) Destroy(gr);   // a label, never a target

        var img = UIFactory.Panel(canvas.transform, "LocalGravity", new Color(0.03f, 0.05f, 0.08f, 0.72f));
        img.raycastTarget = false;
        plate = img.rectTransform;
        plate.anchorMin = plate.anchorMax = new Vector2(0.5f, 1f);
        plate.pivot = new Vector2(0.5f, 1f);
        plate.anchoredPosition = new Vector2(0f, -46f);   // just under the 40 px top bar
        plate.sizeDelta = new Vector2(180f, 18f);
        label = UIFactory.Text(plate.transform, "", 11, UITheme.Accent, TextAlignmentOptions.Center);
        label.raycastTarget = false;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        label.overflowMode = TextOverflowModes.Overflow;
        UIFactory.Stretch(label.rectTransform, 6, 6, 1, 1);
        plate.gameObject.SetActive(false);
    }

    void Update()
    {
        if (!Input.GetMouseButtonDown(0)) return;
        if (!MapPicker.Owns) return;
        if (BoxSelectController.SwallowsClick) return;   // Ctrl+drag box-select owns this press
        if (OrbitalPlacementTool.Busy) return;           // placing an orbital structure owns the click (2026-12-10)
        var es = EventSystem.current;
        if (es != null && es.IsPointerOverGameObject()) return;
        if (GenesisSequence.Running) return;
        // While a fleet is being aimed, the click is its destination — FleetMovementController owns it.
        if (FleetMovementController.Instance != null && FleetMovementController.Instance.IsTargeting) return;
        if (!MapPicker.UnderCursor(out var hit)) return;
        MapPicker.Dispatch(hit);
    }

    void LateUpdate()
    {
        var lg = CameraController.LocalGravity;
        bool show = lg != null && GalaxyLOD.SystemMode && !GenesisCamera.Active;
        if (plate.gameObject.activeSelf != show) plate.gameObject.SetActive(show);
        if (!show) { shownFor = null; return; }
        if (lg == shownFor) return;
        shownFor = lg;
        string text = "Local Gravity: " + (lg.name ?? "?");
        label.text = text;
        plate.sizeDelta = new Vector2(label.GetPreferredValues(text).x + 16f, 18f);
    }
}
