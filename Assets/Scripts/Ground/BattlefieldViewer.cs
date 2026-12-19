using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

/// BATTLEFIELD DEV VIEWER (2026-12-18, docs/ground-warfare-design.md §12 stage G3: "a dev viewer to
/// fly over it").
///
/// Jacob: "How would we zoom into battle and join the fray?" Before the G4 battle scene exists, this
/// shows the ground a battle would be fought on. BattlefieldViewer.Open builds the region far below the
/// galaxy (BattlefieldScale.WorldOrigin, y = -30000: no galaxy camera ever looks there), takes the main
/// camera the way FreeFlyCamera and SurfaceCamera do (CameraController stands down while Active), and
/// gives it an orbit view over the field. Close() throws the field away and puts the camera, sky, fog
/// and lights back exactly as they were.
///
///   WASD / arrows   pan the look point (speed grows with distance)    Shift x3 faster
///   Right/middle drag   orbit (yaw, pitch)     Q / E  turn     R / F  tilt
///   Wheel           zoom in / out
///   [ / ]           time of day -1 h / +1 h
///   Z / X, PgDn / PgUp   sink / rise: lift the look point off the floor (to go under water and look about)
///   - / =           sea state calmer / rougher (BattlefieldOcean.SetSeaState; 2026-12-18 moving ocean)
///   Backspace       close (or the Close button top-left)
///
/// UNDER WATER (2026-12-18, docs/battle-theatres.md §5, A3; Jacob: "...and maybe even under water
/// battles"). The camera is clamped to the seabed, not the water surface, so it can go under: zoom in over
/// the sea, or sink the look point (Z / PgDn) and tilt up (R) to see the surface from below. While the
/// camera is under, BattlefieldUnderwater turns on the depth fog, light shafts, marine snow, bubbles and
/// fish; coming back up puts the sky back. Over water the pitch may go negative (looking up).
///
/// Open from the Sandbox window ("View battlefield at selected world", "Sea battlefield + dive") or in code:
///   BattlefieldViewer.Open(body, cx, cy, 12);   BattlefieldViewer.Shot(yaw, pitch, dist);   BattlefieldViewer.Close();
///   BattlefieldViewer.OpenSea(body);   BattlefieldViewer.Dive(25f);   (screenshots under water)
[DefaultExecutionOrder(10000)]
public class BattlefieldViewer : MonoBehaviour
{
    public static BattlefieldViewer Instance { get; private set; }
    public static bool Active => Instance != null;
    /// The field on show (null when closed). G4 and tests can read its grids.
    public static BattlefieldData Current => Instance != null && Instance.build != null ? Instance.build.data : null;
    /// Set while something else drives the camera over the field (the vehicle camera, 2026-12-18): the viewer
    /// keeps drawing the field and Backspace still closes it, but it stops moving the camera.
    public static object CameraOwner;

    BattlefieldBuilder.Result build;
    BattlefieldUnderwater underwater;
    BattlefieldAtmosphere.Saved savedAtmo;
    Light sun;
    Camera cam;
    Vector3 savedPos; Quaternion savedRot;
    float savedNear, savedFar, savedFov;
    CameraClearFlags savedClear; Color savedBg;
    bool hidSpaceBackground;

    // Orbit state (local metres; y of the focus follows the ground).
    Vector2 focus;
    float yaw = 30f, pitch = 38f, dist = 420f;
    float lift;          // metres the look point floats above the ground (sink / rise)
    float hour = 14f;
    Vector3 lastMouse; bool dragging;
    Bounds bounds;
    GUIStyle hud;

    /// Build the battlefield for `body` around cell (cx, cy) and view it. Radius in cells (12 = ~25 x 25 cells).
    public static bool Open(CelestialBody body, int cx, int cy, int radius = BattlefieldScale.DefaultRadius) => Open(body, cx, cy, radius, false);

    /// `stampSeabed`: when no building stands on the field's sea, stamp a demo seabed colony (dev).
    public static bool Open(CelestialBody body, int cx, int cy, int radius, bool stampSeabed)
    {
        if (body == null || body.surface == null || body.surface.tiles == null) { Debug.LogWarning("[Battlefield] that world has no surface grid."); return false; }
        // Leave the landed view first instead of refusing (2026-12-18 play-test: the button just did nothing).
        if (SurfaceCamera.Active) SurfaceCamera.Exit();
        if (FreeFlyCamera.Active) FreeFlyCamera.Land();
        if (GroundUnitGallery.Active) GroundUnitGallery.Close();   // the A2 unit gallery also owns the camera
        Close();
        var cam = Camera.main;
        if (cam == null) { Debug.LogWarning("[Battlefield] no main camera."); return false; }

        BattlefieldBuilder.Result res;
        try { res = BattlefieldBuilder.Build(body, cx, cy, radius, stampSeabed); }
        catch (System.Exception e) { Debug.LogError($"[Battlefield] build failed: {e}"); return false; }

        var go = new GameObject("BattlefieldViewer");
        var v = go.AddComponent<BattlefieldViewer>();
        Instance = v;
        v.build = res;
        v.cam = cam;
        v.savedPos = cam.transform.position; v.savedRot = cam.transform.rotation;
        v.savedNear = cam.nearClipPlane; v.savedFar = cam.farClipPlane; v.savedFov = cam.fieldOfView;
        v.savedClear = cam.clearFlags; v.savedBg = cam.backgroundColor;
        v.savedAtmo = BattlefieldAtmosphere.Save();
        if (SpaceBackground.Instance != null && SpaceBackground.Instance.gameObject.activeSelf)
        {
            SpaceBackground.Instance.gameObject.SetActive(false);
            v.hidSpaceBackground = true;
        }
        var d = res.data;
        v.sun = BattlefieldAtmosphere.Apply(d, res.root.transform, cam, v.hour);
        v.bounds = new Bounds(d.origin + new Vector3(d.sizeMetres * 0.5f, 0f, d.sizeMetres * 0.5f), new Vector3(d.sizeMetres + 400f, 2000f, d.sizeMetres + 400f));
        v.focus = new Vector2(d.sizeMetres * 0.5f, d.sizeMetres * 0.5f);
        v.dist = d.sizeMetres * 0.55f;
        if (d.hasSea && res.seabed != null)
        {
            v.underwater = go.AddComponent<BattlefieldUnderwater>();
            v.underwater.Init(res, cam, v.sun, v.bounds, () => SetHour(v.hour));
        }
        v.ApplyCamera();
        return true;
    }

    /// Destroy the battlefield and give the camera back.
    public static void Close()
    {
        if (Instance == null) return;
        var v = Instance;
        Instance = null;
        CameraOwner = null;
        v.build?.Dispose();
        v.build = null;
        BattlefieldAtmosphere.Restore(v.savedAtmo);
        if (v.cam != null)
        {
            v.cam.transform.SetPositionAndRotation(v.savedPos, v.savedRot);
            v.cam.nearClipPlane = v.savedNear; v.cam.farClipPlane = v.savedFar; v.cam.fieldOfView = v.savedFov;
            v.cam.clearFlags = v.savedClear; v.cam.backgroundColor = v.savedBg;
        }
        if (v.hidSpaceBackground && SpaceBackground.Instance != null) SpaceBackground.Instance.gameObject.SetActive(true);
        Destroy(v.gameObject);
    }

    /// Place the camera for a screenshot: yaw (degrees, 0 = looking north), pitch (degrees down), distance
    /// (metres) from the field's centre.
    public static void Shot(float yaw, float pitch, float dist)
    {
        if (Instance == null || Instance.build == null) return;
        var v = Instance;
        var d = v.build.data;
        v.focus = new Vector2(d.sizeMetres * 0.5f, d.sizeMetres * 0.5f);
        v.yaw = yaw; v.pitch = Mathf.Clamp(pitch, 2f, 89f); v.dist = Mathf.Clamp(dist, 8f, 4000f);
        v.lift = 0f;
        v.ApplyCamera();
    }

    /// Open the sea battlefield of `body` (null: the selected world, else the world with the most ocean):
    /// the deepest, most open sea near its capital (BestSeaCell). `stampSeabed` stamps a demo seabed colony
    /// when no building stands on that sea. False if the world has no open sea.
    public static bool OpenSea(CelestialBody body = null, int radius = BattlefieldScale.DefaultRadius, bool stampSeabed = true)
    {
        if (body == null) body = PlanetUI.Selected;
        if (body == null || body.surface == null || !BestSeaCell(body, out _))
        {
            CelestialBody best = null; int most = 0;
            foreach (var b in SystemContext.AllBodies())
            {
                if (b == null || b.surface == null || b.surface.tiles == null) continue;
                int n = CountSea(b) + (b.type == CelestialBodyType.OceanPlanet ? 100000 : 0);
                if (n > most) { most = n; best = b; }
            }
            if (best == null || most == 0) { Debug.LogWarning("[Battlefield] no world with open sea found."); return false; }
            body = best;
        }
        if (!BestSeaCell(body, out var at)) { Debug.LogWarning($"[Battlefield] {body.name} has no open sea."); return false; }
        return Open(body, at.x, at.y, radius, stampSeabed);
    }

    static int CountSea(CelestialBody b)
    {
        var s = b.surface; int n = 0;
        for (int y = 0; y < s.height; y++)
            for (int x = 0; x < s.width; x++)
            {
                var t = s.tiles[x, y];
                if (t != null && BattlefieldSeabed.IsOpenSea(t.type)) n++;
            }
        return n;
    }

    /// The open-sea cell to centre a sea battle on: deep (elevation well under sea level), open (sea all
    /// round, within 4 cells), and near the capital (or the map's default centre).
    public static bool BestSeaCell(CelestialBody body, out Vector2Int best)
    {
        best = default;
        var s = body != null ? body.surface : null;
        if (s == null || s.tiles == null) return false;
        int W = s.width, H = s.height;
        var home = DefaultCentre(body);
        float seaElev = 0.36f + PlanetTerrainGenerator.SeaShift(body.terrainParams.SeaLevelOrNeutral);
        var cand = new List<Vector2Int>();
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                var t = s.tiles[x, y];
                if (t != null && t.type == TerrainType.Ocean) cand.Add(new Vector2Int(x, y));
            }
        if (cand.Count == 0) return false;
        // Keep the work bounded on big maps: the nearest ~2500 candidates to home.
        if (cand.Count > 2500)
        {
            cand.Sort((a, b) => SphereGrid.CellDistance(W, H, home, a).CompareTo(SphereGrid.CellDistance(W, H, home, b)));
            cand.RemoveRange(2500, cand.Count - 2500);
        }
        var disc = new List<Vector2Int>(64);
        float bestScore = float.MinValue;
        foreach (var c in cand)
        {
            SphereGrid.Disc(W, H, c.x, c.y, 4f, disc);
            int sea = 0;
            foreach (var q in disc) { var t = s.tiles[q.x, q.y]; if (t != null && BattlefieldSeabed.IsOpenSea(t.type)) sea++; }
            float open = disc.Count > 0 ? sea / (float)disc.Count : 0f;
            float deep = Mathf.Clamp01((seaElev - s.tiles[c.x, c.y].elevation) / 0.15f);
            float dist = SphereGrid.CellDistance(W, H, home, c);
            float score = open * 2f + deep * 1.2f - dist / 40f;
            if (score > bestScore) { bestScore = score; best = c; }
        }
        return true;
    }

    /// Put the camera `depthMetres` under the water for a screenshot: over the current look point if it
    /// is deep enough, else over the deepest-enough water nearest the field's centre (else the deepest).
    /// `pitch` is degrees down (negative looks up at the surface).
    public static bool Dive(float depthMetres, float pitch = 8f)
    {
        if (Instance == null || Instance.build == null) return false;
        var v = Instance; var d = v.build.data;
        if (!d.hasSea) { Debug.LogWarning("[Battlefield] no sea on this field."); return false; }
        depthMetres = Mathf.Max(0.5f, depthMetres);
        // Look for water a little deeper than the dive (seabed 8-25 m below the camera), so the floor, plants
        // and structures are in view; 2026-12-18 play-test: diving 25 m over 187 m of sea showed only fog.
        float here = d.WaterDepthAt(v.focus.x, v.focus.y);
        if (here < depthMetres + 6f || here > depthMetres + 30f)
        {
            float t = BattlefieldScale.TileMetres, half = d.sizeMetres * 0.5f;
            float bestNear = float.MaxValue, deepest = 0f;
            Vector2 near = v.focus, deep = v.focus;
            for (int vz = 0; vz < d.vertsX; vz += 2)
                for (int vx = 0; vx < d.vertsX; vx += 2)
                {
                    float x = vx * t, z = vz * t;
                    float w = d.WaterDepthAt(x, z);
                    if (w > deepest) { deepest = w; deep = new Vector2(x, z); }
                    if (w < depthMetres + 8f || w > depthMetres + 25f) continue;
                    float dd = (x - half) * (x - half) + (z - half) * (z - half);
                    if (dd < bestNear) { bestNear = dd; near = new Vector2(x, z); }
                }
            v.focus = bestNear < float.MaxValue ? near : deep;
        }
        float ground = d.HeightAt(v.focus.x, v.focus.y);
        float wy = d.WaterYAt(v.focus.x, v.focus.y);
        if (float.IsNaN(wy)) wy = 0f;
        v.pitch = Mathf.Clamp(pitch, -70f, 89f);
        v.dist = 30f;
        // Camera height ≈ look point + dist * sin(pitch): put it at the surface minus depthMetres.
        float camY = wy - depthMetres;
        v.lift = Mathf.Max(0.5f, camY - v.dist * Mathf.Sin(v.pitch * Mathf.Deg2Rad) - ground);
        v.ApplyCamera();
        return true;
    }

    /// Time of day, 0..24 (sun angle, sky, ambient).
    public static void SetHour(float hour)
    {
        if (Instance == null || Instance.build == null) return;
        Instance.hour = Mathf.Repeat(hour, 24f);
        BattlefieldAtmosphere.SetHour(Instance.build.data, Instance.sun, Instance.cam, Instance.hour);
    }

    /// The Sandbox button: the selected world, centred on its capital (or seat, or any town), else the
    /// middle of its first face.
    public static bool OpenAtCapital(CelestialBody body, int radius = BattlefieldScale.DefaultRadius)
    {
        if (body == null || body.surface == null) return false;
        Vector2Int at = DefaultCentre(body);
        return Open(body, at.x, at.y, radius);
    }

    public static Vector2Int DefaultCentre(CelestialBody body)
    {
        var s = body.surface;
        SurfaceBuildingType[] order =
        {
            SurfaceBuildingType.PlanetCapitol, SurfaceBuildingType.CityCenter, SurfaceBuildingType.PlanetaryAdministration,
            SurfaceBuildingType.ColonyShipBase, SurfaceBuildingType.City, SurfaceBuildingType.Town, SurfaceBuildingType.Settlement,
        };
        if (body.placedBuildings != null)
        {
            foreach (var want in order)
                foreach (var p in body.placedBuildings)
                    if (p != null && p.Type == want) return Middle(p, s);
            foreach (var p in body.placedBuildings)
                if (p != null) return Middle(p, s);
        }
        return new Vector2Int(Mathf.Clamp(s.width / 6, 0, s.width - 1), Mathf.Clamp(s.height / 4, 0, s.height - 1));
    }

    static Vector2Int Middle(PlacedBuilding p, PlanetSurface s)
    {
        var fp = SurfaceBuildingDatabase.Footprint(p);
        if (fp == null || fp.Count == 0) return new Vector2Int(Mathf.Clamp(p.x, 0, s.width - 1), Mathf.Clamp(p.y, 0, s.height - 1));
        var c = fp[fp.Count / 2];
        return new Vector2Int(Mathf.Clamp(c.x, 0, s.width - 1), Mathf.Clamp(c.y, 0, s.height - 1));
    }

    // ---- per frame ----------------------------------------------------------------------------

    void Update()
    {
        if (build == null) return;
        if (cam == null) { Close(); return; }
        bool typing = UIFactory.IsTypingInField();
        bool overUI = EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
        float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);

        if (!typing)
        {
            if (Input.GetKeyDown(KeyCode.Backspace)) { Close(); return; }
            if (CameraOwner != null) return;
            float fast = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift) ? 3f : 1f;
            float pan = dist * 0.9f * fast * dt;
            Vector2 move = Vector2.zero;
            if (Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow)) move.y += 1f;
            if (Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow)) move.y -= 1f;
            if (Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow)) move.x += 1f;
            if (Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow)) move.x -= 1f;
            if (move != Vector2.zero)
            {
                float yr = yaw * Mathf.Deg2Rad;
                Vector2 fwd = new Vector2(Mathf.Sin(yr), Mathf.Cos(yr)), right = new Vector2(Mathf.Cos(yr), -Mathf.Sin(yr));
                focus += (fwd * move.y + right * move.x).normalized * pan;
            }
            if (Input.GetKey(KeyCode.Q)) yaw -= 70f * dt * fast;
            if (Input.GetKey(KeyCode.E)) yaw += 70f * dt * fast;
            if (Input.GetKey(KeyCode.R)) pitch += 40f * dt * fast;
            if (Input.GetKey(KeyCode.F)) pitch -= 40f * dt * fast;
            if (Input.GetKeyDown(KeyCode.LeftBracket)) SetHour(hour - 1f);
            if (Input.GetKeyDown(KeyCode.RightBracket)) SetHour(hour + 1f);
            if (Input.GetKeyDown(KeyCode.Minus)) BattlefieldOcean.SetSeaState(BattlefieldOcean.SeaState - 0.1f);
            if (Input.GetKeyDown(KeyCode.Equals)) BattlefieldOcean.SetSeaState(BattlefieldOcean.SeaState + 0.1f);
            float rise = Mathf.Max(4f, dist * 0.5f) * fast * dt;
            if (Input.GetKey(KeyCode.Z) || Input.GetKey(KeyCode.PageDown)) lift -= rise;
            if (Input.GetKey(KeyCode.X) || Input.GetKey(KeyCode.PageUp)) lift += rise;
        }
        if (!overUI)
        {
            float wheel = Input.mouseScrollDelta.y;
            if (Mathf.Abs(wheel) > 0.01f) dist *= Mathf.Pow(0.88f, wheel);
            if ((Input.GetMouseButtonDown(1) || Input.GetMouseButtonDown(2))) { dragging = true; lastMouse = Input.mousePosition; }
        }
        if (!Input.GetMouseButton(1) && !Input.GetMouseButton(2)) dragging = false;
        if (dragging)
        {
            var dm = Input.mousePosition - lastMouse;
            lastMouse = Input.mousePosition;
            yaw += dm.x * 0.25f;
            pitch -= dm.y * 0.2f;
        }
    }

    void LateUpdate()
    {
        if (build == null || cam == null) return;
        if (CameraOwner == null) ApplyCamera();
        build.instancer.Draw(bounds, true);
        build.seabed?.Draw(bounds);
    }

    void ApplyCamera()
    {
        var d = build.data;
        focus.x = Mathf.Clamp(focus.x, 0f, d.sizeMetres);
        focus.y = Mathf.Clamp(focus.y, 0f, d.sizeMetres);
        // Over water the look point can float (lift) and the camera can look up at the surface.
        float waterOver = d.WaterDepthAt(focus.x, focus.y);
        bool overWater = waterOver > 1f;
        lift = Mathf.Clamp(lift, 0f, Mathf.Max(waterOver + 60f, 200f));
        pitch = Mathf.Clamp(pitch, overWater ? -70f : 2f, 89f);
        dist = Mathf.Clamp(dist, 3f, 4000f);
        Vector3 f = d.World(focus.x, focus.y) + Vector3.up * lift;
        var rot = Quaternion.Euler(pitch, yaw, 0f);
        Vector3 pos = f - rot * Vector3.forward * dist;
        // Never under the ground (the seabed, under water: the camera may go below the surface).
        float lx = pos.x - d.origin.x, lz = pos.z - d.origin.z;
        if (d.InField(lx, lz))
        {
            float g = d.origin.y + d.HeightAt(lx, lz) + (d.WaterDepthAt(lx, lz) > 1f ? 1.2f : 2f);
            if (pos.y < g) pos.y = g;
        }
        cam.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(f - pos, Vector3.up));
        cam.nearClipPlane = Mathf.Clamp(dist * 0.004f, 0.1f, 5f);
        cam.farClipPlane = Mathf.Max(3000f, dist * 3f + d.sizeMetres * 2f);
    }

    void OnGUI()
    {
        if (build == null || GroundCombatSandbox.Active) return;   // G6: the ground battle has its own HUD
        if (hud == null) hud = new GUIStyle(GUI.skin.label) { fontSize = 13, richText = true };
        var d = build.data;
        // Below the game's top bar (it was drawn over the menu buttons).
        const float top = 66f;
        bool sea = d.hasSea;
        GUI.Box(new Rect(8, top - 4, 760, sea ? 104 : 86), GUIContent.none);
        if (GUI.Button(new Rect(12, top, 150, 28), "Close battlefield")) { Close(); return; }
        string text = $"<b>{d.body.name}</b>  cell ({d.cx},{d.cy})  r {d.radius}  ·  {d.tilesX}×{d.tilesX} tiles ({d.sizeMetres:F0} m)\n" +
                      $"{d.summary}\n" +
                      $"{d.structureCount} structure parts · {d.propCount} props · built in {d.buildMs:F0} ms  ·  {hour:F0}:00\n" +
                      "<size=11>WASD pan · right-drag orbit · wheel zoom · Q/E turn · R/F tilt · [ ] time · Backspace close</size>";
        if (sea)
        {
            string under = underwater != null && underwater.Under ? $"<b>under water, {underwater.CameraDepth:F0} m</b>" : "above water";
            text += $"\n<size=11>Sea to {d.maxSeaDepth:F0} m{(d.alienSea ? " (alien)" : "")} · {under} · Z/X sink/rise · look point {lift:F0} m up · sea state {BattlefieldOcean.SeaState:F1} (- / =)</size>";
        }
        GUI.Label(new Rect(172, top - 4, 600, sea ? 102 : 84), text, hud);
    }

    void OnDestroy()
    {
        if (Instance == this) Close();
    }
}
