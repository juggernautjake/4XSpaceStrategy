using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

/// BUILDING SHOWCASE: A STAMPED TOWN AND A GALLERY OF EVERY MODEL (2026-12-18, dev tool).
///
/// Jacob: "We will need to work on the 3D representations of cities and utilities and stuff."
///
/// Two ways to look at the BuildingModels library without playing a long game first:
///
///   StampTown(body)  force-places a representative town round the world's seat (placing a Planet
///                    Capitol if it has none): cities, city blocks, towns and a settlement close in,
///                    farms, one of every power plant, pylons, industry, labs, a spaceport, mines and
///                    the military yards further out, each with a one-cell gap round it, then roads
///                    from every building back to the seat. Uses SurfaceBuildManager.ForcePlace (the
///                    game's own placement, so index ground and water rules hold) and only when a type
///                    fits nowhere near does it drop the index rule (dev only; still dry, clear,
///                    in-bounds ground). Neighbours are always found with SphereGrid.Step, never x + 1,
///                    so it works across cube-face seams. Then open the battlefield or zoom the globe.
///   Gallery()        every building type in a row, far below the galaxy: for each level 1..3 its
///                    ANCHOR and a FILL cell, then the one-cell SINGLE model, the DAMAGED and WRECKED
///                    variants, and the GLOBE LOD, with the type's name on the ground. Its own sun and
///                    orbit camera (right-drag orbit, WASD pan, wheel zoom, N night/day, [ ] sun,
///                    Backspace closes). Call again to close. Focus(type) puts the camera on a row.
///
/// Both are buttons in the Sandbox window, next to "View battlefield at selected world".
[DefaultExecutionOrder(10001)]
public class BuildingShowcase : MonoBehaviour
{
    // ============================================================================================
    // STAMP TOWN
    // ============================================================================================

    static readonly (SurfaceBuildingType t, int level)[] Wish =
    {
        (SurfaceBuildingType.City, 3), (SurfaceBuildingType.City, 2), (SurfaceBuildingType.CityBlock, 3), (SurfaceBuildingType.CityBlock, 2),
        (SurfaceBuildingType.Town, 2), (SurfaceBuildingType.Town, 1), (SurfaceBuildingType.Settlement, 1),
        (SurfaceBuildingType.CityCenter, 2), (SurfaceBuildingType.PlanetaryAdministration, 2), (SurfaceBuildingType.CulturalInstitute, 2),
        (SurfaceBuildingType.StorageFacility, 2), (SurfaceBuildingType.LogisticsHub, 3),
        (SurfaceBuildingType.Farm, 1), (SurfaceBuildingType.Farm, 2), (SurfaceBuildingType.Farm, 3), (SurfaceBuildingType.IrrigationHub, 2),
        (SurfaceBuildingType.FissionReactor, 2), (SurfaceBuildingType.FusionReactor, 3), (SurfaceBuildingType.CombustionPlant, 1),
        (SurfaceBuildingType.SteamTurbine, 2), (SurfaceBuildingType.GeothermalPlant, 2), (SurfaceBuildingType.HydroPlant, 2),
        (SurfaceBuildingType.SolarArray, 3), (SurfaceBuildingType.WindFarm, 2), (SurfaceBuildingType.WindFarm, 3),
        (SurfaceBuildingType.PowerNode, 2), (SurfaceBuildingType.PowerNode, 2), (SurfaceBuildingType.PowerDistribution, 2), (SurfaceBuildingType.Capacitor, 2),
        (SurfaceBuildingType.Factory, 2), (SurfaceBuildingType.Refinery, 2), (SurfaceBuildingType.Mine, 2), (SurfaceBuildingType.DeepCoreMine, 3),
        (SurfaceBuildingType.ResearchOutpost, 2), (SurfaceBuildingType.ResearchCenter, 3), (SurfaceBuildingType.ParticleAccelerator, 2), (SurfaceBuildingType.DeepSpaceArray, 2),
        (SurfaceBuildingType.Spaceport, 3), (SurfaceBuildingType.SurfaceShipyard, 2), (SurfaceBuildingType.OrbitalFoundry, 2), (SurfaceBuildingType.ProvingGrounds, 1),
        (SurfaceBuildingType.Habitat, 1),
    };

    /// Force-place a showcase town round the world's seat. Returns a one-line summary.
    public static string StampTown(CelestialBody b)
    {
        if (b == null || b.surface == null || b.surface.tiles == null) return "That world has no surface map.";
        var s = b.surface;
        if (b.placedBuildings == null) b.placedBuildings = new List<PlacedBuilding>();

        var seat = SurfaceBuildManager.FirstOf(b, SurfaceBuildingType.PlanetCapitol)
                ?? SurfaceBuildManager.FirstOf(b, SurfaceBuildingType.CityCenter)
                ?? SurfaceBuildManager.FirstOf(b, SurfaceBuildingType.ColonyShipBase);
        if (seat == null && SurfaceBuildManager.FindSeatSpot(b, SurfaceBuildingType.PlanetCapitol, out int sx, out int sy)
            && SurfaceBuildManager.ForcePlace(b, SurfaceBuildingType.PlanetCapitol, sx, sy, 0))
            seat = b.placedBuildings[b.placedBuildings.Count - 1];
        if (seat == null) return $"No room for a capitol on {b.name}.";
        seat.level = PlacedBuilding.MaxLevel;
        var seatCells = SurfaceBuildingDatabase.Footprint(seat);
        var centre = seatCells[seatCells.Count / 2];

        // Candidate origins: every cell within reach, nearest first (breadth-first over SphereGrid.Step).
        var order = new List<Vector2Int>();
        var dist = new Dictionary<Vector2Int, int> { [centre] = 0 };
        var q = new Queue<Vector2Int>(); q.Enqueue(centre);
        while (q.Count > 0)
        {
            var c = q.Dequeue();
            order.Add(c);
            int dc = dist[c];
            if (dc >= 18) continue;
            for (int k = 0; k < 4; k++)
            {
                if (!SphereGrid.Step(s, c.x, c.y, k, out int nx, out int ny)) continue;
                var n = new Vector2Int(nx, ny);
                if (dist.ContainsKey(n)) continue;
                dist[n] = dc + 1; q.Enqueue(n);
            }
        }

        int placed = 0, forced = 0, failed = 0;
        var made = new List<PlacedBuilding>();
        var missing = new List<string>();
        foreach (var (t, level) in Wish)
        {
            var p = TryPlace(b, t, order, true) ?? TryPlace(b, t, order, false);
            if (p == null) { failed++; missing.Add(t.ToString()); continue; }
            if (p.efficiency < 0f) { p.efficiency = 1f; forced++; }
            p.level = Mathf.Clamp(level, 1, PlacedBuilding.MaxLevel);
            made.Add(p); placed++;
        }

        // Roads: from each building to the seat, through free ground (or roads already there).
        int roads = 0;
        foreach (var p in made) roads += RoadBetween(b, p, seat, dist);
        PowerGrid.Invalidate();
        SurfaceBuildManager.SyncFacilityTiers(b);
        string msg = $"Showcase town on {b.name}: {placed} buildings ({forced} off their index ground), {roads} road cells"
                   + (failed > 0 ? $"; no room for {string.Join(", ", missing)}" : "") + ".";
        Debug.Log("[BuildingShowcase] " + msg);
        return msg;
    }

    static PlacedBuilding TryPlace(CelestialBody b, SurfaceBuildingType t, List<Vector2Int> order, bool byTheRules)
    {
        var s = b.surface;
        var occ = SurfaceBuildManager.Occupied(b);
        var n8 = new List<Vector2Int>(8);
        for (int i = 4; i < order.Count; i++)
        {
            var o = order[i];
            for (int rot = 0; rot < 4; rot++)
            {
                if (!SurfGrid.ShapeFits(s, o.x, o.y, SurfaceBuildingDatabase.CellsOf(t, rot))) continue;
                var fp = SurfaceBuildingDatabase.Footprint(t, o.x, o.y, rot);
                if (!Moated(b, fp, occ, n8)) continue;
                if (byTheRules)
                {
                    if (SurfaceBuildManager.ForcePlace(b, t, o.x, o.y, rot)) return b.placedBuildings[b.placedBuildings.Count - 1];
                }
                else if (RawPlace(b, t, o.x, o.y, rot, fp)) return b.placedBuildings[b.placedBuildings.Count - 1];
            }
        }
        return null;
    }

    /// Footprint in bounds and free, with a free cell all round it (room for a road).
    static bool Moated(CelestialBody b, List<Vector2Int> fp, HashSet<Vector2Int> occ, List<Vector2Int> n8)
    {
        var s = b.surface;
        foreach (var c in fp)
        {
            if (!SphereGrid.Valid(s, c.x, c.y) || occ.Contains(c)) return false;
            SphereGrid.Neighbours8(s.width, s.height, c.x, c.y, n8);
            foreach (var n in n8)
                if (occ.Contains(n))
                {
                    var at = SurfaceBuildManager.At(b, n.x, n.y);
                    if (at == null || !BuildingModels.IsRoad(at.Type)) return false;
                }
        }
        return true;
    }

    /// Dev placement without the index rule (dry, clear, buildable latitude). Efficiency -1 marks it.
    static bool RawPlace(CelestialBody b, SurfaceBuildingType t, int x, int y, int rot, List<Vector2Int> fp)
    {
        var s = b.surface;
        var info = SurfaceBuildingDatabase.Get(t);
        foreach (var c in fp)
        {
            var tile = s.tiles[c.x, c.y];
            if (tile == null || tile.occupied || SphereGrid.InPolarCap(s, c.y)) return false;
            if (PlanetTerrainGenerator.IsWater(tile.type) && !SurfaceBuildManager.WaterAllowed(b, info)) return false;
        }
        b.placedBuildings.Add(new PlacedBuilding { type = (int)t, x = x, y = y, rotation = rot, efficiency = -1f });
        foreach (var c in fp) s.tiles[c.x, c.y].occupied = true;
        return true;
    }

    static int RoadBetween(CelestialBody b, PlacedBuilding from, PlacedBuilding to, Dictionary<Vector2Int, int> reach)
    {
        var s = b.surface;
        var occ = SurfaceBuildManager.Occupied(b);
        var goal = new HashSet<Vector2Int>();
        foreach (var c in SurfaceBuildingDatabase.Footprint(to))
            for (int k = 0; k < 4; k++)
                if (SphereGrid.Step(s, c.x, c.y, k, out int nx, out int ny)) goal.Add(new Vector2Int(nx, ny));
        bool Passable(Vector2Int c)
        {
            if (!reach.ContainsKey(c) || !SphereGrid.Valid(s, c.x, c.y)) return false;
            var tile = s.tiles[c.x, c.y];
            if (tile == null || PlanetTerrainGenerator.IsWater(tile.type) || SphereGrid.InPolarCap(s, c.y)) return false;
            if (!occ.Contains(c)) return true;
            var at = SurfaceBuildManager.At(b, c.x, c.y);
            return at != null && BuildingModels.IsRoad(at.Type);
        }
        var prev = new Dictionary<Vector2Int, Vector2Int>();
        var q = new Queue<Vector2Int>();
        foreach (var c in SurfaceBuildingDatabase.Footprint(from))
            for (int k = 0; k < 4; k++)
            {
                if (!SphereGrid.Step(s, c.x, c.y, k, out int nx, out int ny)) continue;
                var n = new Vector2Int(nx, ny);
                if (prev.ContainsKey(n) || !Passable(n)) continue;
                prev[n] = n; q.Enqueue(n);
            }
        Vector2Int end = default; bool found = false;
        while (q.Count > 0 && prev.Count < 4000)
        {
            var c = q.Dequeue();
            if (goal.Contains(c)) { end = c; found = true; break; }
            for (int k = 0; k < 4; k++)
            {
                if (!SphereGrid.Step(s, c.x, c.y, k, out int nx, out int ny)) continue;
                var n = new Vector2Int(nx, ny);
                if (prev.ContainsKey(n) || !Passable(n)) continue;
                prev[n] = c; q.Enqueue(n);
            }
        }
        if (!found) return 0;
        int laid = 0;
        var cur = end;
        for (int guard = 0; guard < 200; guard++)
        {
            if (!occ.Contains(cur))
            {
                if (SurfaceBuildManager.ForcePlace(b, SurfaceBuildingType.Road, cur.x, cur.y, 0)
                    || RawPlace(b, SurfaceBuildingType.Road, cur.x, cur.y, 0, new List<Vector2Int> { cur }))
                { laid++; occ.Add(cur); }
            }
            var p = prev[cur];
            if (p == cur) break;
            cur = p;
        }
        return laid;
    }

    // ============================================================================================
    // GALLERY
    // ============================================================================================

    public static BuildingShowcase Instance { get; private set; }
    public static bool Active => Instance != null;
    static readonly Vector3 Origin = new Vector3(0f, -60000f, 0f);
    const float Col = 36f, RowStep = 58f;

    readonly Dictionary<SurfaceBuildingType, int> rowOf = new Dictionary<SurfaceBuildingType, int>();
    Camera cam;
    Light sun;
    Vector3 savedPos; Quaternion savedRot; float savedNear, savedFar, savedFov;
    CameraClearFlags savedClear; Color savedBg;
    BattlefieldAtmosphere.Saved savedAtmo;
    bool hidSpace;
    Vector3 focus; float yaw = 35f, pitch = 32f, dist = 220f, hour = 15f;
    Vector3 lastMouse; bool dragging;
    int rows;
    readonly List<Material> owned = new List<Material>();

    /// Open the gallery (or close it if open). Returns a status line.
    public static string Gallery()
    {
        if (Instance != null) { Close(); return "Building gallery closed."; }
        if (BattlefieldViewer.Active) BattlefieldViewer.Close();
        if (SurfaceCamera.Active) return "Leave the surface view first (scroll out to orbit).";
        if (FreeFlyCamera.Active) FreeFlyCamera.Land();
        var cam = Camera.main;
        if (cam == null) return "No main camera.";
        var go = new GameObject("BuildingGallery");
        go.transform.position = Origin;
        var g = go.AddComponent<BuildingShowcase>();
        Instance = g;
        g.cam = cam;
        g.savedPos = cam.transform.position; g.savedRot = cam.transform.rotation;
        g.savedNear = cam.nearClipPlane; g.savedFar = cam.farClipPlane; g.savedFov = cam.fieldOfView;
        g.savedClear = cam.clearFlags; g.savedBg = cam.backgroundColor;
        g.savedAtmo = BattlefieldAtmosphere.Save();
        if (SpaceBackground.Instance != null && SpaceBackground.Instance.gameObject.activeSelf)
        { SpaceBackground.Instance.gameObject.SetActive(false); g.hidSpace = true; }
        var sw = System.Diagnostics.Stopwatch.StartNew();
        int n = g.Build();
        sw.Stop();
        BuildingModels.LogBuildReport("gallery");
        g.ApplyLight();
        g.focus = Origin + new Vector3(160f, 0f, 0f);
        g.ApplyCamera();
        return $"Building gallery: {g.rows} types, {n} models, built in {sw.Elapsed.TotalMilliseconds:F0} ms. N = night, Backspace closes.";
    }

    public static void Close()
    {
        if (Instance == null) return;
        var g = Instance; Instance = null;
        BattlefieldAtmosphere.Restore(g.savedAtmo);
        if (g.cam != null)
        {
            g.cam.transform.SetPositionAndRotation(g.savedPos, g.savedRot);
            g.cam.nearClipPlane = g.savedNear; g.cam.farClipPlane = g.savedFar; g.cam.fieldOfView = g.savedFov;
            g.cam.clearFlags = g.savedClear; g.cam.backgroundColor = g.savedBg;
        }
        if (g.hidSpace && SpaceBackground.Instance != null) SpaceBackground.Instance.gameObject.SetActive(true);
        foreach (var m in g.owned) if (m != null) Destroy(m);
        BuildingModels.SetNight(0f);
        Destroy(g.gameObject);
    }

    /// Put the camera on one type's row (for screenshots).
    public static void Focus(SurfaceBuildingType t, float yawDeg = 35f, float pitchDeg = 30f, float distance = 160f)
    {
        if (Instance == null || !Instance.rowOf.TryGetValue(t, out int r)) return;
        Instance.focus = Origin + new Vector3(160f, 0f, r * RowStep);
        Instance.yaw = yawDeg; Instance.pitch = pitchDeg; Instance.dist = distance;
        Instance.ApplyCamera();
    }

    /// Gallery time of day (0..24): sun angle and window lights.
    public static void SetHour(float h)
    {
        if (Instance == null) return;
        Instance.hour = Mathf.Repeat(h, 24f);
        Instance.ApplyLight();
    }

    int Build()
    {
        int count = 0;
        var types = (SurfaceBuildingType[])System.Enum.GetValues(typeof(SurfaceBuildingType));
        var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        var groundMat = new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard")) { color = new Color(0.36f, 0.37f, 0.34f) };
        if (groundMat.HasProperty("_BaseColor")) groundMat.SetColor("_BaseColor", new Color(0.36f, 0.37f, 0.34f));
        owned.Add(groundMat);
        var mpb = new MaterialPropertyBlock();
        mpb.SetColor(BuildingModels.TintId, new Color(0.25f, 0.45f, 0.9f, 0.85f));
        mpb.SetVector(BuildingModels.GlobeCentreId, Vector4.zero);

        rows = 0;
        foreach (var t in types)
        {
            int r = rows++;
            rowOf[t] = r;
            float z = r * RowStep;
            int col = 0;
            void Put(int level, BuildingModels.Role role, bool globe, int ruin, string tag)
            {
                var m = BuildingModels.Get(t, level, r, role, globe, ruin);
                var go = new GameObject($"{t} L{level} {tag}");
                go.transform.SetParent(transform, false);
                go.transform.localPosition = new Vector3(col * Col + (col / 2) * 0f, 0f, z);
                go.AddComponent<MeshFilter>().sharedMesh = m.mesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = BuildingModels.Material;
                mr.SetPropertyBlock(mpb);
                col++; count++;
            }
            for (int lv = 1; lv <= 3; lv++) { Put(lv, BuildingModels.Role.Anchor, false, 0, "anchor"); Put(lv, BuildingModels.Role.FillA, false, 0, "fill"); }
            Put(2, BuildingModels.Role.Single, false, 0, "single");
            Put(2, BuildingModels.Role.Anchor, false, 1, "damaged");
            Put(2, BuildingModels.Role.Anchor, false, 2, "wrecked");
            Put(2, BuildingModels.Role.Anchor, true, 0, "globe LOD");

            // the type's name on the ground in front of the row
            var label = new GameObject($"{t} label");
            label.transform.SetParent(transform, false);
            label.transform.localPosition = new Vector3(-22f, 0.2f, z - 6f);
            label.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            var tm = label.AddComponent<TextMesh>();
            tm.text = t.ToString(); tm.font = font; tm.fontSize = 64; tm.characterSize = 0.35f;
            tm.anchor = TextAnchor.MiddleRight; tm.color = new Color(1f, 0.92f, 0.7f);
            label.GetComponent<MeshRenderer>().sharedMaterial = font.material;
        }
        // column captions along the first row
        string[] caps = { "L1 anchor", "L1 fill", "L2 anchor", "L2 fill", "L3 anchor", "L3 fill", "single", "damaged", "wrecked", "globe LOD" };
        for (int c = 0; c < caps.Length; c++)
        {
            var label = new GameObject("caption " + caps[c]);
            label.transform.SetParent(transform, false);
            label.transform.localPosition = new Vector3(c * Col, 0.2f, -30f);
            label.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            var tm = label.AddComponent<TextMesh>();
            tm.text = caps[c]; tm.font = font; tm.fontSize = 64; tm.characterSize = 0.3f;
            tm.anchor = TextAnchor.MiddleCenter; tm.color = Color.white;
            label.GetComponent<MeshRenderer>().sharedMaterial = font.material;
        }
        // the ground
        var ground = GameObject.CreatePrimitive(PrimitiveType.Cube);
        Destroy(ground.GetComponent<Collider>());
        ground.name = "Gallery ground";
        ground.transform.SetParent(transform, false);
        float len = rows * RowStep + 80f;
        ground.transform.localPosition = new Vector3(4.5f * Col, -0.6f, len * 0.5f - 50f);
        ground.transform.localScale = new Vector3(10f * Col + 120f, 1f, len);
        ground.GetComponent<MeshRenderer>().sharedMaterial = groundMat;

        // a sun of its own
        var sg = new GameObject("Gallery sun");
        sg.transform.SetParent(transform, false);
        sun = sg.AddComponent<Light>();
        sun.type = LightType.Directional; sun.shadows = LightShadows.Soft;
        RenderSettings.sun = sun;
        return count;
    }

    void ApplyLight()
    {
        float elev = BattlefieldAtmosphere.SunElevation(hour);
        bool night = elev < -3f;
        sun.transform.rotation = Quaternion.Euler(night ? 35f : Mathf.Max(elev, 4f), hour * 15f + 30f, 0f);
        sun.color = night ? new Color(0.55f, 0.65f, 0.9f) : new Color(1f, 0.96f, 0.9f);
        sun.intensity = night ? 0.12f : 1.5f;
        float day = Mathf.Clamp01(elev / 25f + 0.15f);
        var sky = new Color(0.52f, 0.66f, 0.84f) * Mathf.Lerp(0.04f, 1f, day);
        if (cam != null) { cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = sky; }
        var amb = new Color(0.45f, 0.5f, 0.58f) * Mathf.Lerp(0.15f, 0.9f, day);
        var sh = new UnityEngine.Rendering.SphericalHarmonicsL2();
        sh.AddAmbientLight(amb * 0.75f);
        sh.AddDirectionalLight(Vector3.up, amb * 0.6f, 1f);
        RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Custom;
        RenderSettings.ambientProbe = sh;
        RenderSettings.ambientLight = amb;
        RenderSettings.fog = false;
        BuildingModels.SetNight(BuildingModels.NightFromElevation(elev));
    }

    void ApplyCamera()
    {
        if (cam == null) return;
        cam.nearClipPlane = 0.5f; cam.farClipPlane = 6000f; cam.fieldOfView = 45f;
        var rot = Quaternion.Euler(pitch, yaw, 0f);
        cam.transform.SetPositionAndRotation(focus + rot * new Vector3(0f, 0f, -dist), rot);
    }

    void Update()
    {
        if (cam == null) { Close(); return; }
        if (UIFactory.IsTypingInField()) return;
        bool overUI = EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
        float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
        if (Input.GetKeyDown(KeyCode.Backspace)) { Close(); return; }
        if (Input.GetKeyDown(KeyCode.N)) { hour = BattlefieldAtmosphere.SunElevation(hour) < 0f ? 14f : 22f; ApplyLight(); }
        if (Input.GetKeyDown(KeyCode.LeftBracket)) { hour = Mathf.Repeat(hour - 1f, 24f); ApplyLight(); }
        if (Input.GetKeyDown(KeyCode.RightBracket)) { hour = Mathf.Repeat(hour + 1f, 24f); ApplyLight(); }
        float fast = Input.GetKey(KeyCode.LeftShift) ? 3f : 1f;
        Vector3 fwd = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward, right = Quaternion.Euler(0f, yaw, 0f) * Vector3.right;
        Vector3 move = Vector3.zero;
        if (Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow)) move += fwd;
        if (Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow)) move -= fwd;
        if (Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow)) move += right;
        if (Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow)) move -= right;
        if (Input.GetKey(KeyCode.Q)) yaw -= 60f * dt;
        if (Input.GetKey(KeyCode.E)) yaw += 60f * dt;
        focus += move * dist * 0.9f * fast * dt;
        if (!overUI)
        {
            float wheel = Input.mouseScrollDelta.y;
            if (Mathf.Abs(wheel) > 0.01f) dist = Mathf.Clamp(dist * Mathf.Pow(0.88f, wheel), 15f, 3000f);
            if (Input.GetMouseButtonDown(1) || Input.GetMouseButtonDown(2)) { dragging = true; lastMouse = Input.mousePosition; }
        }
        if (!Input.GetMouseButton(1) && !Input.GetMouseButton(2)) dragging = false;
        if (dragging)
        {
            var d = Input.mousePosition - lastMouse; lastMouse = Input.mousePosition;
            yaw += d.x * 0.25f; pitch = Mathf.Clamp(pitch - d.y * 0.2f, 3f, 88f);
        }
    }

    void LateUpdate() => ApplyCamera();

    void OnGUI()
    {
        GUI.Label(new Rect(12, 12, 900, 24), "Building gallery — right-drag orbit, WASD pan, Q/E turn, wheel zoom, N night/day, [ ] hour, Backspace close");
    }
}
