using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// PLACING AN ORBITAL STRUCTURE (2026-12-10) — the map half of OrbitalStructures
//
// Armed from a construction ship's ORBITAL CONSTRUCTION list (InspectorOrbitalSection) with a structure
// type and the ship(s) that will build it. While armed:
//   * a GHOST of the structure follows the cursor on the system plane;
//   * within SnapPixels (screen space) of a planet's orbit line the line is HIGHLIGHTED (brighter, thicker,
//     the accent colour), the ghost SNAPS onto it, and an arc shows its fixed phase from the planet — it
//     will ride that orbit with the world;
//   * otherwise it is a FREE point between the planets: green when allowed, red (with the reason at the
//     cursor) when it is in a planet's orbital lane, too near the star or another structure, or outside
//     any system;
//   * left-click lays the site down (Shift keeps the tool armed for another), right-click or Escape cancels.
// While armed it owns the mouse: MapPicker, box-select, the right-click move and the Escape menu stand down
// (OrbitalPlacementTool.Busy, true through the frame of the click that ends it).
// ============================================================================================
public class OrbitalPlacementTool : MonoBehaviour
{
    public static OrbitalPlacementTool Instance;

    /// The tool owns the mouse this frame (armed, or it just consumed the click / key that disarmed it).
    public static bool Busy => Instance != null && (Instance.armed || Instance.consumedFrame == Time.frameCount);

    public bool IsArmed => armed;
    public UnitType ArmedType => type;

    static readonly Color OrbitHighlight = new Color(0.45f, 0.92f, 1f, 1f);
    static readonly Color GhostValid = new Color(0.35f, 1f, 0.5f, 0.45f);
    static readonly Color GhostOrbit = new Color(0.45f, 0.9f, 1f, 0.55f);
    static readonly Color GhostBad = new Color(1f, 0.35f, 0.3f, 0.45f);

    const int OrbitSamples = 96;
    const int LineSegments = 128;
    const int ArcSegments = 40;

    Camera cam;
    bool armed;
    int consumedFrame = -1;
    UnitType type;
    readonly List<Unit> builders = new List<Unit>();

    GameObject ghost;
    Material ghostMat;
    Color ghostColor;
    LineRenderer orbitLine, arcLine;
    readonly Vector3[] linePts = new Vector3[LineSegments];
    readonly Vector3[] arcPts = new Vector3[ArcSegments];
    string shownTip;
    float nextBadNote;

    public static void Create()
    {
        if (Instance != null) return;
        Instance = new GameObject("OrbitalPlacementTool").AddComponent<OrbitalPlacementTool>();
    }

    void Awake()
    {
        Instance = this;
        cam = Camera.main != null ? Camera.main : FindFirstObjectByType<Camera>();

        orbitLine = MakeLine("PlacementOrbitHighlight", LineSegments, true);
        arcLine = MakeLine("PlacementPhaseArc", ArcSegments, false);
    }

    LineRenderer MakeLine(string name, int points, bool loop)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        var lr = go.AddComponent<LineRenderer>();
        lr.useWorldSpace = true;
        lr.loop = loop;
        lr.positionCount = points;
        lr.material = new Material(SpaceMaterials.SpriteShader());
        lr.startColor = lr.endColor = OrbitHighlight;
        lr.startWidth = lr.endWidth = 0.22f;
        lr.numCapVertices = 2;
        lr.alignment = LineAlignment.View;
        lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        lr.receiveShadows = false;
        OrbitController.HoldScreenWidth(lr, 0.22f, loop ? 0.0042f : 0.003f);
        lr.enabled = false;
        return lr;
    }

    /// Start placing `t`, to be built by `by` (construction ships; may be empty — the site then waits).
    public void Arm(UnitType t, List<Unit> by)
    {
        Cancel();
        type = t;
        builders.Clear();
        if (by != null) foreach (var u in by) if (OrbitalStructures.IsBuilder(u)) builders.Add(u);
        armed = true;

        ghost = OrbitalStructureVisuals.BuildModel(t, transform, FactionManager.OwnerColor(FactionManager.Player));
        ghostColor = GhostValid;
        ghostMat = OrbitalStructureVisuals.MakeGhost(ghost, ghostColor);

        var nm = NotificationManager.Instance;
        if (nm != null)
            nm.Push($"Place {UnitDatabase.Get(t).name}",
                "Click a free point BETWEEN the planets, or hover a planet's orbit line to snap onto it — the structure then rides that orbit with the planet. " +
                "Shift-click to place another. Right-click or Escape cancels.", null, NotifKind.Info);
    }

    public void Cancel()
    {
        armed = false;
        builders.Clear();
        if (ghost != null) { Destroy(ghost); ghost = null; }
        ghostMat = null;
        if (orbitLine != null) orbitLine.enabled = false;
        if (arcLine != null) arcLine.enabled = false;
        if (shownTip != null) { TooltipManager.HideIfAlive(); shownTip = null; }
    }

    void Update()
    {
        if (!armed) return;
        if (cam == null) cam = Camera.main;
        if (cam == null) { Cancel(); return; }
        // The planet view covers the map, and its own Escape handlers (placement, panes) would answer the
        // same keypress: placing a structure ends when it opens.
        if (PlanetViewWindow.Instance != null && PlanetViewWindow.Instance.IsOpen) { Cancel(); return; }

        // An Escape a prompt, a confirm or the designer's View 3D answers is theirs, not a cancel.
        bool escTaken = NamePrompt.SwallowsEscape || SaveLoadMenu.SwallowsEscape || ShipDesignerWindow.SwallowsEscape;
        if ((Input.GetKeyDown(KeyCode.Escape) && !escTaken) || RightDrag.Clicked)   // a right CLICK: a right-drag pans (2026-12-18)
        {
            consumedFrame = Time.frameCount;
            Cancel();
            return;
        }

        var es = UnityEngine.EventSystems.EventSystem.current;
        bool overUI = es != null && es.IsPointerOverGameObject();

        bool have = Resolve(out OrbitalStructures.Candidate c, out OrbitController snapped);
        DrawPreview(have, c, snapped);

        if (Input.GetMouseButtonDown(0) && !overUI)
        {
            consumedFrame = Time.frameCount;
            if (!have) return;
            if (!c.valid)
            {
                if (Time.unscaledTime >= nextBadNote)
                {
                    nextBadNote = Time.unscaledTime + 1.5f;
                    var nm = NotificationManager.Instance;
                    if (nm != null) nm.Push("Can't build there", c.Why, null, NotifKind.Danger);
                }
                return;
            }
            var site = OrbitalStructures.PlaceSite(FactionManager.Player, type, c, builders, out string why);
            if (site == null)
            {
                var nm2 = NotificationManager.Instance;
                if (nm2 != null) nm2.Push($"Can't build the {UnitDatabase.Get(type).name}", why, null, NotifKind.Danger);
                return;
            }
            var au = SimpleAudio.Instance;
            if (au != null) au.PlayClick();
            bool again = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            if (!again) Cancel();
            else builders.Clear();   // the ships are on the first site; another needs its own (or waits)
        }
    }

    /// The candidate under the cursor: snapped onto the nearest orbit line within SnapPixels, else free.
    bool Resolve(out OrbitalStructures.Candidate c, out OrbitController snapped)
    {
        c = default(OrbitalStructures.Candidate);
        snapped = null;
        Vector2 mouse = Input.mousePosition;
        var ray = cam.ScreenPointToRay(mouse);

        // The plane of the system under the cursor (system centres share the galaxy plane; refine to it).
        var plane = new Plane(Vector3.up, Vector3.zero);
        if (!plane.Raycast(ray, out float d0)) return false;
        Vector3 p = ray.GetPoint(d0);
        var sys = ShipRoster.SystemAt(p);
        if (sys != null)
        {
            var sysPlane = new Plane(Vector3.up, OrbitalStructures.SystemCenter(sys));
            if (sysPlane.Raycast(ray, out float d1)) p = ray.GetPoint(d1);
        }

        CelestialBody bestBody = null;
        float bestPx = OrbitalStructures.SnapPixels;
        float bestAngle = 0f;
        if (sys != null)
            foreach (var b in sys.bodies)
            {
                if (!ZoomFieldRules.IsHost(b)) continue;
                var oc = OrbitalStructures.OrbitOf(b);
                if (oc == null || !b.visualObject.activeInHierarchy) continue;
                if (NearestOnScreen(oc, mouse, out float ang, out float px) && px < bestPx)
                { bestPx = px; bestAngle = ang; bestBody = b; snapped = oc; }
            }

        c = bestBody != null ? OrbitalStructures.EvaluateOrbit(FactionManager.Player, bestBody, bestAngle)
                             : OrbitalStructures.EvaluateFree(FactionManager.Player, p);
        if (bestBody == null) snapped = null;
        return true;
    }

    /// The orbit angle whose point is nearest the mouse on screen, and that distance in pixels. Coarse
    /// samples, then a few bisections around the best.
    bool NearestOnScreen(OrbitController oc, Vector2 mouse, out float bestAng, out float bestPx)
    {
        bestAng = 0f; bestPx = float.MaxValue;
        float step = 360f / OrbitSamples;
        for (int i = 0; i < OrbitSamples; i++)
        {
            float a = i * step;
            float d = ScreenDist(OrbitalStructures.PointOn(oc, a), mouse);
            if (d < bestPx) { bestPx = d; bestAng = a; }
        }
        if (bestPx == float.MaxValue) return false;
        float span = step;
        for (int it = 0; it < 6; it++)
        {
            span *= 0.5f;
            float lo = ScreenDist(OrbitalStructures.PointOn(oc, bestAng - span), mouse);
            float hi = ScreenDist(OrbitalStructures.PointOn(oc, bestAng + span), mouse);
            if (lo < bestPx && lo <= hi) { bestPx = lo; bestAng -= span; }
            else if (hi < bestPx) { bestPx = hi; bestAng += span; }
        }
        return true;
    }

    float ScreenDist(Vector3 world, Vector2 mouse)
    {
        Vector3 s = cam.WorldToScreenPoint(world);
        if (s.z <= 0f) return float.MaxValue;
        float dx = s.x - mouse.x, dy = s.y - mouse.y;
        return Mathf.Sqrt(dx * dx + dy * dy);
    }

    void DrawPreview(bool have, OrbitalStructures.Candidate c, OrbitController snapped)
    {
        if (ghost != null) ghost.SetActive(have);
        if (!have)
        {
            orbitLine.enabled = false; arcLine.enabled = false;
            SetTip(null);
            return;
        }

        // The ghost, never smaller than ~26 px on screen.
        float size = OrbitalStructureVisuals.ModelSize(type);
        float k = Mathf.Max(1f, 26f * FxKit.WorldPerPixel(c.world) / Mathf.Max(0.05f, size));
        ghost.transform.position = c.world;
        ghost.transform.localScale = Vector3.one * k;
        Color want = !c.valid ? GhostBad : (snapped != null ? GhostOrbit : GhostValid);
        if (want != ghostColor && ghostMat != null) { ghostColor = want; SpaceMaterials.ApplyColor(ghostMat, want); }

        if (snapped != null)
        {
            // The hovered orbit line, highlighted: its exact ellipse, brighter and thicker.
            for (int i = 0; i < LineSegments; i++)
                linePts[i] = OrbitalStructures.PointOn(snapped, i * 360f / LineSegments);
            orbitLine.SetPositions(linePts);
            Color lc = c.valid ? OrbitHighlight : new Color(1f, 0.5f, 0.4f, 1f);
            orbitLine.startColor = lc; orbitLine.endColor = lc;
            orbitLine.enabled = true;

            // The phase arc from the planet to the snapped point: the gap it will keep as it rides the orbit.
            if (c.parent != null && c.parent.visualObject != null)
            {
                float from = OrbitalStructures.AngleOn(snapped, c.parent.visualObject.transform.position);
                for (int i = 0; i < ArcSegments; i++)
                    arcPts[i] = OrbitalStructures.PointOn(snapped, from + c.phase * i / (ArcSegments - 1)) + Vector3.up * 0.05f;
                arcLine.SetPositions(arcPts);
                Color ac = new Color(1f, 0.85f, 0.4f, 0.9f);
                arcLine.startColor = ac; arcLine.endColor = ac;
                arcLine.enabled = true;
            }
            else arcLine.enabled = false;
        }
        else { orbitLine.enabled = false; arcLine.enabled = false; }

        // The cursor note is rebuilt only when what it says changes (no string per frame).
        int deg = Mathf.RoundToInt(Mathf.Abs(c.phase));
        if (c.valid == tipValid && c.problem == tipProblem && c.problemName == tipName && c.mode == tipMode
            && c.parent == tipParent && c.system == tipSystem && deg == tipDeg && shownTip != null) return;
        tipValid = c.valid; tipProblem = c.problem; tipName = c.problemName; tipMode = c.mode;
        tipParent = c.parent; tipSystem = c.system; tipDeg = deg;

        string label = UnitDatabase.Get(type).name;
        string tip;
        if (!c.valid) tip = $"<color=#FF7A6A>{c.Why}</color>";
        else if (c.mode == OrbitalPlaceMode.Orbit && c.parent != null)
            tip = $"<b>{label}</b> — on {c.parent.name}'s orbit, {deg}° from it\n<color=#9FB4C8>Rides the orbit with the planet. Click to build.</color>";
        else tip = $"<b>{label}</b> — between the planets{(c.system != null ? " of " + c.system.name : "")}\n<color=#9FB4C8>Holds this point. Click to build.</color>";
        SetTip(tip);
    }

    bool tipValid;
    OrbitalStructures.Problem tipProblem;
    string tipName;
    OrbitalPlaceMode tipMode;
    CelestialBody tipParent;
    StarSystemData tipSystem;
    int tipDeg = -1;

    void SetTip(string tip)
    {
        if (tip == shownTip) return;
        shownTip = tip;
        if (tip == null) TooltipManager.HideIfAlive();
        else TooltipManager.Instance.ShowAtCursor(tip);
    }
}
