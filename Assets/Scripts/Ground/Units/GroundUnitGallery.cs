using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

// ============================================================================================
// GROUND UNIT GALLERY — dev tool for the A2 unit models (2026-12-18, docs/battle-theatres.md §6 A2)
//
// "Please keep working on the assets and stuff for the space game. Think through the space battles and
//  ground battles..." [Jacob, 2026-12-18]
//
// A2 asks for "a unit gallery": every unit model on one lit pad so it can be looked at (and screenshot)
// before the battle instance exists. GroundUnitGallery.Open() builds a 200 x 150 m pad far from the
// galaxy (GalleryOrigin, x/z -6000 at y = -30000: the battlefield viewer's depth, beside it), takes the
// main camera like BattlefieldViewer does, and lays out in rows (front to back):
//
//   1-5   each species' soldier (its body plan) in each kit: light, medium, heavy, sealed, powered,
//         then a medium heavy-gunner and a medium launcher; all cycling walk -> aim -> stand;
//   6     the fallback body plan in each kit;
//   7-8   the poses frozen side by side (stand, walk A, walk B, aim, prone) for a Terran and a Cryithn;
//   9     the LODs: a soldier and a tank as LOD0, LOD1 and the far banner;
//   10-11 every vehicle, alternating blue / red faction tints, driving / walking in place and aiming.
//
//   WASD pan · right/middle drag orbit · wheel zoom · Q/E turn · R/F tilt · L labels · Backspace close.
//   In code: GroundUnitGallery.Open(); GroundUnitGallery.Shot(yaw, pitch, dist); GroundUnitGallery.Close();
//
// GroundUnitGallery.PlaceOnBattlefield() drops two opposing mixed forces (infantry squads with one
// LODGroup and banner each, plus vehicles) onto the open BattlefieldViewer field, on its ground heights
// (BattlefieldData.HeightAt through BattlefieldViewer.Current), avoiding water (unless the race swims),
// lava and buildings; they are parented under the viewer, so closing the battlefield removes them.
// Sandbox window: "Unit gallery" and "Units on battlefield", beside "View battlefield at selected world".
// ============================================================================================
[DefaultExecutionOrder(10000)]
public class GroundUnitGallery : MonoBehaviour
{
    public static GroundUnitGallery Instance { get; private set; }
    public static bool Active => Instance != null;
    public static readonly Vector3 GalleryOrigin = new Vector3(-6000f, -30000f, -6000f);

    Camera cam;
    Vector3 savedPos; Quaternion savedRot;
    float savedNear, savedFar, savedFov;
    CameraClearFlags savedClear; Color savedBg;
    BattlefieldAtmosphere.Saved savedAtmo;
    bool hidSpaceBackground;
    Mesh padMesh;

    Vector3 focus;
    float yaw = 0f, pitch = 28f, dist = 70f;
    Vector3 lastMouse; bool dragging;
    bool showLabels = true;
    GUIStyle labelStyle, rowStyle, hud;
    int unitCount;

    struct Label { public Transform at; public Vector3 pos; public string text; public bool row; }
    readonly List<Label> labels = new List<Label>();

    // Units face the default camera (which looks north, +Z): soldiers straight at it, vehicles three-quarter.
    static readonly Quaternion Facing = Quaternion.Euler(0f, 180f, 0f), VehicleFacing = Quaternion.Euler(0f, 150f, 0f);
    static readonly Color Blue = new Color(0.22f, 0.45f, 0.95f), Red = new Color(0.92f, 0.26f, 0.20f);

    public static bool Toggle() { if (Active) { Close(); return false; } return Open(); }

    public static bool Open()
    {
        if (SurfaceCamera.Active) SurfaceCamera.Exit();
        if (FreeFlyCamera.Active) FreeFlyCamera.Land();
        if (BattlefieldViewer.Active) BattlefieldViewer.Close();
        Close();
        var cam = Camera.main;
        if (cam == null) { Debug.LogWarning("[UnitGallery] no main camera."); return false; }

        var go = new GameObject("GroundUnitGallery");
        go.transform.position = GalleryOrigin;
        var g = go.AddComponent<GroundUnitGallery>();
        Instance = g;
        g.cam = cam;
        g.savedPos = cam.transform.position; g.savedRot = cam.transform.rotation;
        g.savedNear = cam.nearClipPlane; g.savedFar = cam.farClipPlane; g.savedFov = cam.fieldOfView;
        g.savedClear = cam.clearFlags; g.savedBg = cam.backgroundColor;
        g.savedAtmo = BattlefieldAtmosphere.Save();
        if (SpaceBackground.Instance != null && SpaceBackground.Instance.gameObject.activeSelf)
        {
            SpaceBackground.Instance.gameObject.SetActive(false);
            g.hidSpaceBackground = true;
        }
        try { g.Build(); }
        catch (System.Exception e) { Debug.LogError($"[UnitGallery] build failed: {e}"); Close(); return false; }
        g.focus = GalleryOrigin + new Vector3(0f, 1f, -12f);
        g.ApplyCamera();
        return true;
    }

    public static void Close()
    {
        if (Instance == null) return;
        var g = Instance;
        Instance = null;
        BattlefieldAtmosphere.Restore(g.savedAtmo);
        if (g.cam != null)
        {
            g.cam.transform.SetPositionAndRotation(g.savedPos, g.savedRot);
            g.cam.nearClipPlane = g.savedNear; g.cam.farClipPlane = g.savedFar; g.cam.fieldOfView = g.savedFov;
            g.cam.clearFlags = g.savedClear; g.cam.backgroundColor = g.savedBg;
        }
        if (g.hidSpaceBackground && SpaceBackground.Instance != null) SpaceBackground.Instance.gameObject.SetActive(true);
        if (g.padMesh != null) Destroy(g.padMesh);
        Destroy(g.gameObject);
    }

    /// Camera for a screenshot: yaw (0 = looking north / +Z), pitch (degrees down), distance (m) from the
    /// pad's centre of interest.
    public static void Shot(float yaw, float pitch, float dist)
    {
        if (Instance == null) return;
        var g = Instance;
        g.focus = GalleryOrigin + new Vector3(0f, 1f, -2f);
        g.yaw = yaw; g.pitch = Mathf.Clamp(pitch, 2f, 89f); g.dist = Mathf.Clamp(dist, 3f, 600f);
        g.ApplyCamera();
    }

    /// Camera looking at one point of the pad (local metres from GalleryOrigin), for close-ups.
    public static void ShotAt(Vector3 local, float yaw, float pitch, float dist)
    {
        if (Instance == null) return;
        Instance.focus = GalleryOrigin + local;
        Instance.yaw = yaw; Instance.pitch = Mathf.Clamp(pitch, 2f, 89f); Instance.dist = Mathf.Clamp(dist, 3f, 600f);
        Instance.ApplyCamera();
    }

    // ---- building ----------------------------------------------------------------------------

    void Build()
    {
        // Light, sky, ambient.
        var sunGo = new GameObject("GallerySun");
        sunGo.transform.SetParent(transform, false);
        var sun = sunGo.AddComponent<Light>();
        sun.type = LightType.Directional;
        sun.shadows = LightShadows.Soft;
        sun.shadowStrength = 0.85f;
        sun.intensity = 1.35f;
        sun.color = new Color(1f, 0.97f, 0.92f);
        sunGo.transform.rotation = Quaternion.Euler(50f, 35f, 0f);
        RenderSettings.sun = sun;
        if (GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp) urp.shadowDistance = Mathf.Max(urp.shadowDistance, 260f);
        var sh = new SphericalHarmonicsL2();
        var sky = new Color(0.50f, 0.58f, 0.70f);
        sh.AddAmbientLight(sky * 0.55f);
        sh.AddDirectionalLight(Vector3.up, sky * 0.45f, 1f);
        sh.AddDirectionalLight(Vector3.down, new Color(0.22f, 0.2f, 0.17f) * 0.4f, 1f);
        RenderSettings.ambientMode = AmbientMode.Custom;
        RenderSettings.ambientProbe = sh;
        RenderSettings.ambientLight = sky * 0.6f;
        RenderSettings.fog = false;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.56f, 0.63f, 0.72f);

        // The pad: a slab with a 5 m grid.
        var pb = new UnitMeshBuilder(false);
        pb.Box(new Vector3(0f, -0.25f, 5f), new Vector3(200f, 0.5f, 150f), UnitPaint.Plain(0.44f, 0.45f, 0.43f));
        for (int i = -20; i <= 20; i++)
            pb.Box(new Vector3(i * 5f, 0.004f, 5f), new Vector3(0.06f, 0.01f, 150f), UnitPaint.Plain(0.36f, 0.37f, 0.36f));
        for (int i = -14; i <= 15; i++)
            pb.Box(new Vector3(0f, 0.004f, i * 5f), new Vector3(200f, 0.01f, 0.06f), UnitPaint.Plain(0.36f, 0.37f, 0.36f));
        padMesh = pb.ToMesh("GalleryPad");
        var pad = new GameObject("Pad");
        pad.transform.SetParent(transform, false);
        pad.AddComponent<MeshFilter>().sharedMesh = padMesh;
        var pr = pad.AddComponent<MeshRenderer>();
        pr.sharedMaterial = GroundUnitModels.Material;
        pr.shadowCastingMode = ShadowCastingMode.Off;
        GroundUnitModels.SetTint(pr, Color.white);

        var all = SpeciesDatabase.All;
        float z = -30f;
        const float dx = 3.2f;

        // Rows 1-5: each species in each kit (+ heavy gun and launcher).
        for (int s = 0; s < all.Count; s++)
        {
            Color tint = RacePalette.For(s).accent;
            RowLabel(new Vector3(-dx * 4.6f, 0f, z), $"{all[s].name} — {BodyPlans.For(s)}");
            int col = 0;
            foreach (var kit in BodyPlans.Kits)
                Soldier(UnitRequest.Soldier(s, kit), new Vector3((col++ - 3f) * dx, 0f, z), tint, kit.ToString());
            Soldier(UnitRequest.Soldier(s, InfantryKit.Medium, InfantryWeapon.HeavyGun), new Vector3((col++ - 3f) * dx, 0f, z), tint, "heavy gun");
            Soldier(UnitRequest.Soldier(s, InfantryKit.Medium, InfantryWeapon.Launcher), new Vector3((col++ - 3f) * dx, 0f, z), tint, "launcher");
            z += s == 3 ? 4.5f : 3.8f;   // the Cryithn row is deeper
        }

        // Row 6: the fallback body plan.
        RowLabel(new Vector3(-dx * 4.6f, 0f, z), "Fallback body plan (any other species)");
        {
            int col = 0;
            foreach (var kit in BodyPlans.Kits)
                Soldier(UnitRequest.Soldier(-1, kit, InfantryWeapon.Rifle, BodyPlan.Fallback), new Vector3((col++ - 3f) * dx, 0f, z), new Color(0.75f, 0.7f, 0.3f), kit.ToString());
        }
        z += 4f;

        // Rows 7-8: poses, frozen.
        foreach (int s in new[] { 0, 3 })
        {
            RowLabel(new Vector3(-dx * 4.6f, 0f, z), $"Poses — {all[Mathf.Min(s, all.Count - 1)].name}");
            int col = 0;
            foreach (var pose in BodyPlans.Poses)
            {
                var rig = Soldier(UnitRequest.Soldier(s, InfantryKit.Medium), new Vector3((col++ - 3f) * dx, 0f, z), RacePalette.For(s).accent, pose.ToString());
                rig.demo = false; rig.frozenPose = true; rig.ShowPose(pose);
            }
            z += 4.5f;
        }

        // Row 9: LODs.
        RowLabel(new Vector3(-dx * 4.6f, 0f, z), "LODs: full · low-poly · far banner");
        {
            var soldier = GroundUnitModels.Get(UnitRequest.Soldier(0, InfantryKit.Medium));
            var tank = GroundUnitModels.Get(UnitRequest.Vehicle(GroundUnitKind.Tank));
            var r0 = GroundUnitModels.Spawn(soldier, transform, GalleryOrigin + new Vector3(-3f * dx, 0f, z), Facing, Blue, SpawnLod.FullOnly);
            r0.idleScan = false;
            AddLabel(r0.transform, "soldier LOD0"); unitCount++;
            StaticMesh(soldier.lod1, new Vector3(-2f * dx, 0f, z), Blue, "soldier LOD1");
            StaticMesh(soldier.banner, new Vector3(-1f * dx, 0f, z), Blue, "squad banner", 0.35f);
            var rt = GroundUnitModels.Spawn(tank, transform, GalleryOrigin + new Vector3(1.5f * dx, 0f, z + 2f), VehicleFacing, Red, SpawnLod.FullOnly);
            AddLabel(rt.transform, "tank LOD0"); unitCount++;
            StaticMesh(tank.lod1, new Vector3(4.2f * dx, 0f, z + 2f), Red, "tank LOD1");
            StaticMesh(tank.banner, new Vector3(6.6f * dx, 0f, z), Red, "armour banner", 0.5f);
        }
        z += 14f;

        // Rows 10-11: vehicles.
        var kinds = GroundUnitModels.VehicleKinds;
        int half = (kinds.Length + 1) / 2;
        for (int row = 0; row < 2; row++)
        {
            RowLabel(new Vector3(-50f, 0f, z), row == 0 ? "Vehicles: wheeled, tracked, AA" : "Vehicles: hover, walkers, artillery, pods, dropship");
            float x = -40f;
            for (int i = row * half; i < Mathf.Min(kinds.Length, (row + 1) * half); i++)
            {
                var m = GroundUnitModels.Get(UnitRequest.Vehicle(kinds[i]));
                float w = Mathf.Max(5f, m.radius * 2f) + 5f;
                x += w * 0.5f;
                var rig = GroundUnitModels.Spawn(m, transform, GalleryOrigin + new Vector3(x, 0f, z), VehicleFacing, (i % 2 == 0) ? Blue : Red, SpawnLod.Standalone);
                bool walks = kinds[i] != GroundUnitKind.DropPod && kinds[i] != GroundUnitKind.DropPodOpen && kinds[i] != GroundUnitKind.Dropship && kinds[i] != GroundUnitKind.Artillery;
                rig.demo = walks;
                if (kinds[i] == GroundUnitKind.TroopTransport) rig.gameObject.AddComponent<GalleryRampCycler>();
                AddLabel(rig.transform, m.label);
                unitCount++;
                x += w * 0.5f;
            }
            z += 20f;
        }
    }

    GroundUnitRig Soldier(UnitRequest r, Vector3 local, Color tint, string label)
    {
        var m = GroundUnitModels.Get(r);
        var rig = GroundUnitModels.Spawn(m, transform, GalleryOrigin + local, Facing, tint, SpawnLod.FullOnly);
        rig.demo = true;
        AddLabel(rig.transform, label);
        unitCount++;
        return rig;
    }

    void StaticMesh(Mesh mesh, Vector3 local, Color tint, string label, float scale = 1f)
    {
        if (mesh == null) return;
        var go = new GameObject(label);
        go.transform.SetParent(transform, false);
        go.transform.SetPositionAndRotation(GalleryOrigin + local, mesh.name.StartsWith("Banner") ? Quaternion.identity : (mesh.name.StartsWith("Inf") ? Facing : VehicleFacing));
        go.transform.localScale = Vector3.one * scale;
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var r = go.AddComponent<MeshRenderer>();
        r.sharedMaterial = GroundUnitModels.Material;
        GroundUnitModels.SetTint(r, tint);
        AddLabel(go.transform, label);
    }

    void AddLabel(Transform t, string text) => labels.Add(new Label { at = t, text = text });
    void RowLabel(Vector3 local, string text) => labels.Add(new Label { pos = GalleryOrigin + local + Vector3.up * 0.3f, text = text, row = true });

    // ---- per frame ---------------------------------------------------------------------------

    void Update()
    {
        if (cam == null) { Close(); return; }
        bool typing = UIFactory.IsTypingInField();
        bool overUI = EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
        float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
        if (!typing)
        {
            if (Input.GetKeyDown(KeyCode.Backspace)) { Close(); return; }
            if (Input.GetKeyDown(KeyCode.L)) showLabels = !showLabels;
            float fast = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift) ? 3f : 1f;
            float pan = Mathf.Max(4f, dist) * 0.9f * fast * dt;
            Vector2 move = Vector2.zero;
            if (Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow)) move.y += 1f;
            if (Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow)) move.y -= 1f;
            if (Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow)) move.x += 1f;
            if (Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow)) move.x -= 1f;
            if (move != Vector2.zero)
            {
                float yr = yaw * Mathf.Deg2Rad;
                Vector3 fwd = new Vector3(Mathf.Sin(yr), 0f, Mathf.Cos(yr)), right = new Vector3(Mathf.Cos(yr), 0f, -Mathf.Sin(yr));
                focus += (fwd * move.y + right * move.x).normalized * pan;
            }
            if (Input.GetKey(KeyCode.Q)) yaw -= 70f * dt * fast;
            if (Input.GetKey(KeyCode.E)) yaw += 70f * dt * fast;
            if (Input.GetKey(KeyCode.R)) pitch += 40f * dt * fast;
            if (Input.GetKey(KeyCode.F)) pitch -= 40f * dt * fast;
        }
        if (!overUI)
        {
            float wheel = Input.mouseScrollDelta.y;
            if (Mathf.Abs(wheel) > 0.01f) dist *= Mathf.Pow(0.88f, wheel);
            if (Input.GetMouseButtonDown(1) || Input.GetMouseButtonDown(2)) { dragging = true; lastMouse = Input.mousePosition; }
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
        if (cam == null) return;
        ApplyCamera();
    }

    void ApplyCamera()
    {
        pitch = Mathf.Clamp(pitch, 2f, 89f);
        dist = Mathf.Clamp(dist, 3f, 600f);
        Vector3 lo = GalleryOrigin + new Vector3(-110f, 0f, -80f), hi = GalleryOrigin + new Vector3(110f, 40f, 90f);
        focus = new Vector3(Mathf.Clamp(focus.x, lo.x, hi.x), Mathf.Clamp(focus.y, GalleryOrigin.y, hi.y), Mathf.Clamp(focus.z, lo.z, hi.z));
        var rot = Quaternion.Euler(pitch, yaw, 0f);
        Vector3 pos = focus - rot * Vector3.forward * dist;
        if (pos.y < GalleryOrigin.y + 0.5f) pos.y = GalleryOrigin.y + 0.5f;
        cam.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(focus - pos, Vector3.up));
        cam.nearClipPlane = 0.1f;
        cam.farClipPlane = 3000f;
        cam.fieldOfView = 50f;
    }

    void OnGUI()
    {
        if (cam == null) return;
        if (hud == null)
        {
            hud = new GUIStyle(GUI.skin.label) { fontSize = 13, richText = true };
            labelStyle = new GUIStyle(GUI.skin.label) { fontSize = 11, alignment = TextAnchor.MiddleCenter, richText = true };
            rowStyle = new GUIStyle(GUI.skin.label) { fontSize = 13, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft, richText = true };
        }
        const float top = 66f;
        GUI.Box(new Rect(8, top - 4, 700, 64), GUIContent.none);
        if (GUI.Button(new Rect(12, top, 130, 28), "Close gallery")) { Close(); return; }
        if (GUI.Button(new Rect(12, top + 30, 130, 24), showLabels ? "Hide labels (L)" : "Show labels (L)")) showLabels = !showLabels;
        GUI.Label(new Rect(152, top - 2, 560, 60),
            $"<b>Ground unit gallery</b> (A2) · {unitCount} units · {GroundUnitModels.CachedCount} models cached\n" +
            "<size=11>WASD pan · right-drag orbit · wheel zoom · Q/E turn · R/F tilt · L labels · Backspace close</size>", hud);

        if (!showLabels) return;
        Vector3 cp = cam.transform.position;
        foreach (var l in labels)
        {
            Vector3 wp = l.at != null ? l.at.position + Vector3.up * 0.05f : l.pos;
            float d = Vector3.Distance(cp, wp);
            if (!l.row && d > 70f) continue;
            if (l.row && d > 220f) continue;
            Vector3 sp = cam.WorldToScreenPoint(wp);
            if (sp.z <= 0f) continue;
            float y = Screen.height - sp.y;
            string txt = $"<color=#101418>{l.text}</color>";
            if (l.row) GUI.Label(new Rect(sp.x - 4f, y - 26f, 420, 22), txt, rowStyle);
            else GUI.Label(new Rect(sp.x - 70f, y + 2f, 140, 18), txt, labelStyle);
        }
    }

    void OnDestroy()
    {
        if (Instance == this) Close();
    }

    // ---- units on the battlefield --------------------------------------------------------------

    /// Drop a mixed force for each of two sides onto the open BattlefieldViewer field (near its centre,
    /// facing each other, on its ground). Returns the number of units placed (0 = no battlefield open).
    public static int PlaceOnBattlefield()
    {
        var d = BattlefieldViewer.Current;
        var host = BattlefieldViewer.Instance;
        if (d == null || host == null) { Debug.LogWarning("[UnitGallery] open a battlefield first (Sandbox: View battlefield at selected world)."); return 0; }
        var old = host.transform.Find("GroundUnits");
        if (old != null) Destroy(old.gameObject);
        var root = new GameObject("GroundUnits").transform;
        root.SetParent(host.transform, false);

        // Sides: the player's race and colour vs. the first enemy empire (its race if it has one).
        int spA = Mathf.Clamp(SpeciesManager.CurrentIndex, 0, SpeciesDatabase.All.Count - 1);
        Color colA = FactionManager.Player != null ? FactionManager.Player.color : Blue;
        Faction foe = null;
        foreach (var f in FactionManager.All) if (f != null && f.relation == FactionRelation.Enemy) { foe = f; break; }
        int spB = (spA + 2) % SpeciesDatabase.All.Count;
        var foeSp = foe != null ? FactionAI.SpeciesOf(foe) : null;
        if (foeSp != null) { int k = SpeciesDatabase.All.IndexOf(foeSp); if (k >= 0 && k != spA) spB = k; }
        Color colB = foe != null ? foe.color : Red;

        float c = d.sizeMetres * 0.5f;
        float gap = Mathf.Min(55f, d.sizeMetres * 0.2f);
        Vector3 centre = d.World(c, c);
        Vector3 aPos = d.World(c, c - gap), bPos = d.World(c, c + gap);
        int n = 0;
        n += PlaceSide(d, root, spA, colA, new Vector3(c, 0f, c - gap), 0f, bPos,
                       new[] { GroundUnitKind.Tank, GroundUnitKind.Apc, GroundUnitKind.Walker, GroundUnitKind.Artillery });
        n += PlaceSide(d, root, spB, colB, new Vector3(c, 0f, c + gap), 180f, aPos,
                       new[] { GroundUnitKind.HoverTank, GroundUnitKind.Spider, GroundUnitKind.AntiAir, GroundUnitKind.TroopTransport, GroundUnitKind.DropPodOpen });
        Debug.Log($"[UnitGallery] {n} units placed on {d.body?.name} around {centre}.");
        return n;
    }

    static int PlaceSide(BattlefieldData d, Transform root, int species, Color tint, Vector3 at, float facing, Vector3 enemy, GroundUnitKind[] vehicles)
    {
        bool swims = SpeciesDatabase.Get(species).aquatic;
        var rot = Quaternion.Euler(0f, facing, 0f);
        int count = 0;
        System.Func<Vector3, float> groundY = wp => d.origin.y + d.HeightAt(Mathf.Clamp(wp.x - d.origin.x, 0f, d.sizeMetres), Mathf.Clamp(wp.z - d.origin.z, 0f, d.sizeMetres));

        // Two infantry squads in wedges, front line.
        for (int sq = 0; sq < 2; sq++)
        {
            var members = new List<GroundUnitModels.Member>();
            for (int i = 0; i < 8; i++)
            {
                InfantryKit kit = sq == 0 ? (i == 0 ? InfantryKit.Heavy : InfantryKit.Medium) : (i < 2 ? InfantryKit.Powered : InfantryKit.Heavy);
                InfantryWeapon w = i == 6 ? InfantryWeapon.HeavyGun : i == 7 ? InfantryWeapon.Launcher : InfantryWeapon.Rifle;
                int row = (i + 1) / 2;
                float side = i == 0 ? 0f : (i % 2 == 0 ? 1f : -1f);
                members.Add(new GroundUnitModels.Member(GroundUnitModels.Get(UnitRequest.Soldier(species, kit, w)), new Vector3(side * row * 2.2f, 0f, -row * 1.8f)));
            }
            Vector3 local = FindGround(d, at + rot * new Vector3(sq == 0 ? -16f : 16f, 0f, 8f), swims, true);
            var view = GroundUnitModels.SpawnSquad(members, root, d.World(local.x, local.z), rot, tint, BannerIcon.Infantry,
                                                   $"{SpeciesDatabase.Get(species).name} squad {sq + 1}", groundY);
            foreach (var r in view.members) { r.useUnscaledTime = true; r.SetTarget(enemy + Vector3.up * 1.2f); }
            count += view.members.Count;
        }

        // Vehicles behind and between them.
        for (int i = 0; i < vehicles.Length; i++)
        {
            float lateral = (i - (vehicles.Length - 1) * 0.5f) * 13f;
            float back = vehicles[i] == GroundUnitKind.Artillery || vehicles[i] == GroundUnitKind.AntiAir || vehicles[i] == GroundUnitKind.TroopTransport || vehicles[i] == GroundUnitKind.DropPodOpen ? -18f : -4f;
            Vector3 local = FindGround(d, at + rot * new Vector3(lateral, 0f, back), false, false);
            var m = GroundUnitModels.Get(UnitRequest.Vehicle(vehicles[i], species));
            Vector3 wp = d.World(local.x, local.z);
            var rig = GroundUnitModels.Spawn(m, root, wp, SlopeRotation(d, local.x, local.z, facing, m.radius), tint, SpawnLod.Standalone);
            if (vehicles[i] != GroundUnitKind.DropPodOpen) rig.SetTarget(enemy + Vector3.up * (vehicles[i] == GroundUnitKind.AntiAir ? 60f : 1.5f));
            count++;
        }
        return count;
    }

    /// Nearest usable spot (local metres) to `want`: inside the field, not lava, not a building, and dry
    /// unless `wetOk`. Searches rings out to 60 m.
    static Vector3 FindGround(BattlefieldData d, Vector3 want, bool wetOk, bool infantry)
    {
        for (int ring = 0; ring <= 30; ring++)
        {
            int steps = ring == 0 ? 1 : ring * 8;
            for (int k = 0; k < steps; k++)
            {
                float a = k * Mathf.PI * 2f / steps;
                Vector3 p = want + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * (ring * 2f);
                if (Usable(d, p.x, p.z, wetOk)) return p;
            }
        }
        return want;
    }

    static bool Usable(BattlefieldData d, float x, float z, bool wetOk)
    {
        if (!d.InField(x, z) || x < 6f || z < 6f || x > d.sizeMetres - 6f || z > d.sizeMetres - 6f) return false;
        int tx = Mathf.Clamp((int)(x / BattlefieldScale.TileMetres), 0, d.tilesX - 1);
        int tz = Mathf.Clamp((int)(z / BattlefieldScale.TileMetres), 0, d.tilesX - 1);
        int tile = tz * d.tilesX + tx;
        if (d.tileFlags == null || tile >= d.tileFlags.Length) return true;
        if (d.Has(tile, BattlefieldData.TileFlag.Lava) || d.Has(tile, BattlefieldData.TileFlag.Structure)) return false;
        if (!wetOk && d.Has(tile, BattlefieldData.TileFlag.Water)) return false;
        return true;
    }

    /// Yaw `facing`, tilted to the ground's slope under a vehicle of footprint `r` (capped at 20°).
    static Quaternion SlopeRotation(BattlefieldData d, float x, float z, float facing, float r)
    {
        r = Mathf.Max(1.5f, r * 0.7f);
        float hx = d.HeightAt(Mathf.Clamp(x + r, 0, d.sizeMetres), z) - d.HeightAt(Mathf.Clamp(x - r, 0, d.sizeMetres), z);
        float hz = d.HeightAt(x, Mathf.Clamp(z + r, 0, d.sizeMetres)) - d.HeightAt(x, Mathf.Clamp(z - r, 0, d.sizeMetres));
        Vector3 n = new Vector3(-hx, 2f * r, -hz).normalized;
        var tilt = Quaternion.FromToRotation(Vector3.up, n);
        float ang = Quaternion.Angle(Quaternion.identity, tilt);
        if (ang > 20f) tilt = Quaternion.Slerp(Quaternion.identity, tilt, 20f / ang);
        return tilt * Quaternion.Euler(0f, facing, 0f);
    }
}

/// The gallery's troop transport opens and closes its ramp every few seconds.
public class GalleryRampCycler : MonoBehaviour
{
    GroundUnitRig rig;
    void Awake() { rig = GetComponent<GroundUnitRig>(); }
    void Update()
    {
        if (rig != null) rig.rampOpen = Mathf.Repeat(Time.unscaledTime, 8f) > 4f;
    }
}
