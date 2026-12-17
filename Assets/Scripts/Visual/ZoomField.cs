using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// THE PLANET ZOOM FIELD — a planet's own space (2026-10-09)
//
// A flat disc around every PLANET (never a moon, never a belt rock), a little wider than its outermost
// moon's orbit. It is three things at once, which is why it is one definition rather than three:
//
//   * THE PLANET'S LOCAL GRAVITY — zoom in on a point inside a field and the camera starts riding along
//     with the planet (CameraController, LOCAL GRAVITY), so a world moving round its sun doesn't slide
//     out of a close-up. Moons have a smaller region of their own (LocalRadius). At solar-system zoom
//     the field is also the planet's one click target (MapPicker).
//   * THE PLANET'S ORBIT — every ship, station and moon inside it belongs in that planet's Orbit tab.
//     Docked ships and stations already ride with the planet; this adds anything parked in the field.
//   * WHERE NEW HULLS WAIT — a ship built at a planet's yard rolls out docked there, in its field, and
//     stays until it is given orders (UnitManager.YardFor).
//
// Drawn as a circle with a grid infill, 50% transparent, for every planet while the main screen's
// Gravity Wells switch is on (MapGrids.Show — on by default, remembered). With it off, a planet's own
// Orbit-tab toggle or something being built for its orbit (ForceShow) still shows that one field. It
// sits ON TOP of its system's grid (SystemGridVisual) by render queue, never by height. Never drawn in
// an unexplored system (system fog). Colour and grid style are per-planet Dev settings
// (OrbitControlPanel) and are saved with the body.
// ============================================================================================
public static class ZoomFieldRules
{
    /// The field reaches this much past the outermost moon's orbit (or the planet's own edge).
    public const float ReachMargin = 1.35f;
    /// ...and never less than this many planet radii, so a moonless world still has room for ships.
    public const float MinPlanetRadii = 5f;
    /// ...but that floor never more than this far past the surface (2026-12-17): with gas giants drawn
    /// bigger (MassRules.GasGiantDiameterScale), five radii of a giant grew wider than the gap to a
    /// neighbouring giant. A rocky world is unaffected (five of its radii are well inside this).
    public const float MinFloorPastSurface = 8f;
    /// A ring (CelestialBody.ring) sits inside the field with this margin past its outer edge.
    public const float RingMargin = 1.06f;

    // A cool blue-teal (2026-12-14), was a 50% light grey. With the old bright grid that grey made every
    // well a grey wireframe bubble with a speck of a planet lost inside it — at system zoom the wells,
    // not the worlds, were what the player saw. Only the DEFAULT changed: a Dev-set colour is saved on
    // the body (zoomFieldColorSet) and still wins.
    public static readonly Color DefaultColor = new Color(0.40f, 0.76f, 0.92f, 0.55f);

    /// Grid styles the Dev window can pick between.
    public static readonly string[] GridNames = { "Square", "Fine square", "Polar", "None" };

    public static bool IsHost(CelestialBody b)
        => b != null && b.parentBody == null && b.type != CelestialBodyType.Asteroid && b.beltId == 0;

    public static float Radius(CelestialBody b)
    {
        if (b == null) return 0f;
        float disc = OrbitSafety.DiscRadius(b);
        float r = Mathf.Max(OrbitSafety.SystemReach(b) * ReachMargin, Mathf.Min(disc * MinPlanetRadii, disc + MinFloorPastSurface));
        // The planet's ring is part of its local space: ships fight in it, and the camera's local
        // region should hold it (2026-12-17, docs/rings-and-scale.md).
        if (b.ring != null) r = Mathf.Max(r, RingRules.OuterWorld(b) * RingMargin);
        return r * Mathf.Clamp(b.zoomFieldScale <= 0f ? 1f : b.zoomFieldScale, 0.5f, 3f);
    }

    /// A moon's own local-gravity region reaches this many of its radii...
    public const float MoonRegionRadii = 6f;

    /// The radius of a body's LOCAL GRAVITY region (CameraController): a planet's is its whole field;
    /// a moon's is a smaller disc of its own inside the parent's — six moon radii, but never more than
    /// half the gap to its planet's surface, and never less than two radii. 0 for anything else (belt
    /// rocks, stray bodies), which never captures the camera.
    public static float LocalRadius(CelestialBody b)
    {
        if (b == null) return 0f;
        if (IsHost(b)) return Radius(b);
        var p = b.parentBody;
        if (p == null) return 0f;
        float disc = OrbitSafety.DiscRadius(b);
        float orbit = b.orbitRadius;
        float parentDisc = OrbitSafety.DiscRadius(p);
        if (b.visualObject != null && p.visualObject != null)
        {
            // What is DRAWN, so the region matches the moon on screen.
            disc = Mathf.Max(0.01f, b.visualObject.transform.lossyScale.x * 0.5f);
            parentDisc = p.visualObject.transform.lossyScale.x * 0.5f;
            Vector3 d = b.visualObject.transform.position - p.visualObject.transform.position;
            orbit = Mathf.Sqrt(d.x * d.x + d.z * d.z);
        }
        float room = Mathf.Max(0f, orbit - parentDisc) * 0.5f;
        return Mathf.Max(disc * 2f, Mathf.Min(disc * MoonRegionRadii, room));
    }

    public static Color ColorOf(CelestialBody b)
        => b != null && b.zoomFieldColorSet ? b.zoomFieldColor : DefaultColor;

    /// Is a world point inside this planet's field? Measured flat (x/z), because the field is a disc in
    /// the planet's orbital plane and a ship a little above or below it is still in orbit.
    public static bool Contains(CelestialBody b, Vector3 world)
    {
        if (!IsHost(b) || b.visualObject == null) return false;
        Vector3 c = b.visualObject.transform.position;
        float dx = world.x - c.x, dz = world.z - c.z;
        float r = Radius(b);
        return dx * dx + dz * dz <= r * r;
    }

    /// The planet whose field holds this point, nearest centre first, or null.
    public static CelestialBody HostAt(Vector3 world)
    {
        CelestialBody best = null; float bestD = float.MaxValue;
        foreach (var b in SystemContext.AllBodies())
        {
            if (!IsHost(b) || b.visualObject == null || !b.visualObject.activeInHierarchy) continue;
            Vector3 c = b.visualObject.transform.position;
            float dx = world.x - c.x, dz = world.z - c.z, d = dx * dx + dz * dz;
            float r = Radius(b);
            if (d <= r * r && d < bestD) { best = b; bestD = d; }
        }
        return best;
    }

    /// Ships and stations PARKED in open space inside this planet's field — the ones body.units does
    /// not already list because they are not docked. A snapshot: a parked ship holds a fixed point while
    /// the planet orbits on, so it leaves the field over time. Docking (body.units) is what rides along.
    public static void ParkedIn(CelestialBody b, List<Unit> into)
    {
        if (into == null || b == null || UnitManager.Instance == null) return;
        foreach (var u in UnitManager.Instance.Units)
            if (u != null && u.location == null && u.inSpace && u.owner == FactionManager.Player && Contains(b, u.parkPosition))
                into.Add(u);
    }
}

/// Draws every field that should be visible. One component for all of them, reconciled a few times a
/// second and positioned every frame, because a field must follow its planet round the sun and a
/// per-planet child would inherit the planet's own scale and spin.
public class ZoomFieldRenderer : MonoBehaviour
{
    public static ZoomFieldRenderer Instance;

    /// A planet whose field is shown regardless of its own toggle — while something is being built for
    /// its orbit. Times out on its own (ShowFor), so nothing has to remember to clear it.
    public static CelestialBody ForceShow;
    static float forceUntil;

    public static void ShowFor(CelestialBody b, float seconds)
    {
        ForceShow = b;
        forceUntil = Time.unscaledTime + seconds;
    }

    /// Orbital construction for this planet: take the camera to its field and light the field up, so the
    /// player sees where the new station will live.
    public static void FocusForConstruction(CelestialBody b)
    {
        if (!ZoomFieldRules.IsHost(b) || b.visualObject == null) return;
        ShowFor(b, 8f);
        // Framed on the whole FIELD, not just the moon reach FocusAndZoom would pick, so its rim is on
        // screen: the camera is lifted to the height that frames the field radius after the focus.
        var cam = CameraController.Instance;
        if (cam == null) return;
        cam.FocusAndZoom(b.visualObject.transform, b.surfaceSize, true);
        cam.FrameRadius(ZoomFieldRules.Radius(b) * 1.1f);
    }

    class Field { public GameObject go; public MeshRenderer mr; public Material mat; public LineRenderer rim; public int grid = -1; }

    readonly Dictionary<CelestialBody, Field> fields = new Dictionary<CelestialBody, Field>();
    readonly List<CelestialBody> drop = new List<CelestialBody>();
    readonly HashSet<CelestialBody> want = new HashSet<CelestialBody>();
    float nextReconcile;
    static Mesh quad;
    static readonly Dictionary<int, Texture2D> gridTex = new Dictionary<int, Texture2D>();

    public static void Create()
    {
        if (Instance != null) return;
        Instance = new GameObject("ZoomFieldRenderer").AddComponent<ZoomFieldRenderer>();
    }

    /// Render queue for the field and its rim. Sprites/Default's own (Transparent, 3000), written out so
    /// the ordering against the system grid (SystemGridVisual.Queue, below this) is stated rather than
    /// assumed. Both are ZWrite Off, so they cannot z-fight however their planes cross; the queue alone
    /// decides that the well is drawn over the system grid.
    public const int Queue = 3000;

    /// Which planets should have a field object at all.
    ///
    /// NOT gated on the planet being active in the hierarchy any more. At galaxy zoom the whole
    /// SystemParent goes inactive, and with the switch on by default that used to mean destroying and
    /// rebuilding every planet's field (two materials and a LineRenderer each) on every crossing of the
    /// system/galaxy boundary. They are kept and merely hidden now — see `show` in LateUpdate.
    static bool Wanted(CelestialBody b)
        => ZoomFieldRules.IsHost(b) && b.visualObject != null
           && (MapGrids.Show || b.showZoomField || ForceShow == b)
           && !VisibilityService.Unexplored(b);

    static readonly PerfSection PerfLate = PerfProbe.Section("ZoomFieldRenderer.LateUpdate");
    Camera cam;

    // ---- FAR AWAY, A WELL IS A RING (2026-12-14) ----
    // How big the field looks is roughly its radius over the camera's distance. Close in (the camera
    // riding the well) the grid is drawn in full; out at system zoom the infill drops to a whisper and
    // the rim carries the shape, so the planet in the middle is the thing you see.
    const float NearRatio = 0.30f, FarRatio = 0.04f;
    const float FarInfill = 0.35f, FarRim = 0.65f;
    // CLOSE IN IT STAYS A WHISPER TOO (2026-12-14, play-test screenshots): at full strength near the
    // camera, the infill turned every close look at a planet — a fight in orbit, the planet itself — into
    // a bright cyan cage filling the screen. Close in, the camera is INSIDE the well, so the grid is
    // background, never the subject: it tops out at NearInfill of its colour.
    const float NearInfill = 0.28f;
    // INSIDE THE WELL IT GOES (2026-12-14, 1080p close-ups). The grid's lines are a fixed share of a
    // cell, so once the camera is close enough that a cell spans the screen each line is a band tens of
    // pixels wide — the blue bars behind every close-up of a ship. At that zoom the grid says nothing the
    // planet doesn't, so past InsideRatio the infill fades to nothing by GoneRatio. The rim stays.
    const float InsideRatio = 0.9f, GoneRatio = 2.5f;

    void LateUpdate()
    {
        using var perf = PerfLate.Measure();
        if (cam == null) cam = Camera.main;
        if (ForceShow != null && Time.unscaledTime >= forceUntil) ForceShow = null;
        if (Time.unscaledTime >= nextReconcile)
        {
            nextReconcile = Time.unscaledTime + 0.25f;
            want.Clear();
            foreach (var b in SystemContext.AllBodies()) if (Wanted(b)) want.Add(b);
            drop.Clear();
            foreach (var kv in fields) if (!want.Contains(kv.Key)) drop.Add(kv.Key);
            foreach (var b in drop)
            {
                var f = fields[b];
                // The two materials are this field's own instances; destroying the object leaves them.
                if (f.mat != null) Destroy(f.mat);
                if (f.rim != null && f.rim.material != null) Destroy(f.rim.material);
                if (f.go != null) Destroy(f.go);
                fields.Remove(b);
            }
            foreach (var b in want) if (!fields.ContainsKey(b)) fields[b] = Make();
        }

        var lgPlanet = CameraController.LocalGravityPlanet;
        foreach (var kv in fields)
        {
            var b = kv.Key; var f = kv.Value;
            if (f.go == null || b.visualObject == null) continue;
            // Concealed worlds keep their secrets: no field drawn round nothing.
            var bind = b.visualObject.GetComponent<ConcealBinding>();
            bool show = b.visualObject.activeInHierarchy && (bind == null || !bind.Concealed) && !GenesisCamera.Active
                        && !SurfaceCamera.Active;   // the flat well disc would slice through the ground in surface view
            if (f.go.activeSelf != show) f.go.SetActive(show);
            if (!show) continue;

            float r = ZoomFieldRules.Radius(b);
            f.go.transform.position = b.visualObject.transform.position;
            f.go.transform.localScale = new Vector3(r * 2f, r * 2f, 1f);

            int g = Mathf.Clamp(b.zoomFieldGrid, 0, ZoomFieldRules.GridNames.Length - 1);
            if (f.grid != g) { f.grid = g; f.mat.mainTexture = GridTexture(g); }
            Color c = ZoomFieldRules.ColorOf(b);
            // The well the camera is riding (local gravity) is drawn brighter — the cheap, in-world half
            // of the "Local Gravity" indicator (the HUD label is MapPickerDriver's).
            if (b == lgPlanet) c.a = Mathf.Min(1f, c.a * 1.25f + 0.05f);
            float near = 1f, inside = 0f;
            if (cam != null)
            {
                float d = Vector3.Distance(cam.transform.position, f.go.transform.position);
                float ratio = r / Mathf.Max(0.001f, d);
                near = Mathf.InverseLerp(FarRatio, NearRatio, ratio);
                inside = Mathf.InverseLerp(InsideRatio, GoneRatio, ratio);
            }
            float baseA = c.a;
            c.a = baseA * Mathf.Lerp(FarInfill, NearInfill, near) * (1f - inside);
            f.mat.color = c;
            f.rim.startColor = f.rim.endColor =
                new Color(c.r, c.g, c.b, Mathf.Clamp01(baseA * 0.8f + 0.12f) * Mathf.Lerp(FarRim, 1f, near));
        }
    }

    Field Make()
    {
        var f = new Field();
        f.go = new GameObject("ZoomField");
        f.go.transform.SetParent(transform, false);
        // Lying flat in the orbital plane: the quad faces +Z, so tip it onto X/Z.
        f.go.transform.rotation = Quaternion.Euler(90f, 0f, 0f);

        var mf = f.go.AddComponent<MeshFilter>();
        mf.sharedMesh = Quad();
        f.mr = f.go.AddComponent<MeshRenderer>();
        f.mat = new Material(Shader.Find("Sprites/Default")) { renderQueue = Queue };
        f.mr.sharedMaterial = f.mat;
        f.mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        f.mr.receiveShadows = false;

        // The rim, in the quad's own unit space (radius 0.5) so it scales with it.
        var rimGo = new GameObject("Rim");
        rimGo.transform.SetParent(f.go.transform, false);
        f.rim = rimGo.AddComponent<LineRenderer>();
        f.rim.useWorldSpace = false;
        f.rim.loop = true;
        f.rim.material = new Material(Shader.Find("Sprites/Default")) { renderQueue = Queue };
        f.rim.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        f.rim.startWidth = f.rim.endWidth = 0.004f;
        const int seg = 96;
        f.rim.positionCount = seg;
        for (int i = 0; i < seg; i++)
        {
            float a = i * Mathf.PI * 2f / seg;
            f.rim.SetPosition(i, new Vector3(Mathf.Cos(a) * 0.5f, Mathf.Sin(a) * 0.5f, 0f));
        }
        return f;
    }

    static Mesh Quad()
    {
        if (quad != null) return quad;
        quad = new Mesh { name = "ZoomFieldQuad" };
        quad.vertices = new[] { new Vector3(-0.5f, -0.5f, 0), new Vector3(0.5f, -0.5f, 0), new Vector3(0.5f, 0.5f, 0), new Vector3(-0.5f, 0.5f, 0) };
        quad.uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) };
        // Both windings, so the disc reads from above and below the orbital plane.
        quad.triangles = new[] { 0, 2, 1, 0, 3, 2, 0, 1, 2, 0, 2, 3 };
        quad.RecalculateBounds();
        return quad;
    }

    /// The field's infill: white grid lines over a faint white wash, clipped to a circle. Tinted and
    /// faded by the material colour, so one texture per style serves every planet.
    ///
    /// RESTYLED 2026-12-14 — a tactical overlay, not a plate. The lines are fainter (110, was 200) and
    /// FALL OFF with radius: nothing inside ~a fifth of the field (the planet sits there — a field is at
    /// least MinPlanetRadii = 5 planet radii, so its disc is ≤ 0.2 of the field), rising to full over the
    /// middle and easing off again toward the edge. The wash is almost nothing in the middle and gathers
    /// into a soft inner glow just inside the rim, so the well reads as a bubble's edge with a clear
    /// centre. Baked here, once per style, so it costs nothing per frame.
    static Texture2D GridTexture(int style)
    {
        if (gridTex.TryGetValue(style, out var t) && t != null) return t;
        const int N = 256;
        t = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
        var px = new Color32[N * N];
        int cells = style == 1 ? 24 : 12;
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float u = (x + 0.5f) / N - 0.5f, v = (y + 0.5f) / N - 0.5f;
                float r = Mathf.Sqrt(u * u + v * v) * 2f;           // 0 centre .. 1 rim
                byte a = 0;
                if (r <= 1f)
                {
                    // 0..1 coverage of a line at this texel, antialiased over about one texel.
                    float line = 0f;
                    if (style == 0 || style == 1)
                    {
                        float gx = Mathf.Repeat((u + 0.5f) * cells, 1f), gy = Mathf.Repeat((v + 0.5f) * cells, 1f);
                        float dx = Mathf.Min(gx, 1f - gx), dy = Mathf.Min(gy, 1f - gy);
                        float w = style == 1 ? 0.05f : 0.035f;       // half-width, in cells
                        float soft = cells / (float)N;              // one texel, in cells
                        // (Mathf.SmoothStep is an interpolation, not GLSL's smoothstep — hence 0,1,InverseLerp.)
                        float cx = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(w, w + soft, dx));
                        float cy = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(w, w + soft, dy));
                        line = 1f - Mathf.Min(cx, cy);
                    }
                    else if (style == 2)
                    {
                        float ring = Mathf.Repeat(r * 6f, 1f);
                        float ang = Mathf.Repeat(Mathf.Atan2(v, u) / (Mathf.PI * 2f) * 16f, 1f);
                        line = ring < 0.06f || (ang < 0.04f * Mathf.Max(0.3f, 1f - r) + 0.02f) ? 1f : 0f;
                    }

                    float inner = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.16f, 0.45f, r));   // clear round the planet
                    float outer = 1f - 0.55f * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.75f, 1f, r));
                    float wash = 6f + 46f * Mathf.Pow(Mathf.InverseLerp(0.55f, 1f, r), 2.2f);   // the bubble's edge glow
                    // ...and a hair of antialiasing on the disc's own edge.
                    float edge = 1f - Mathf.InverseLerp(1f - 2f / N, 1f, r);
                    a = (byte)Mathf.Clamp((110f * line * inner * outer + wash) * edge, 0f, 255f);
                }
                px[y * N + x] = new Color32(255, 255, 255, a);
            }
        t.SetPixels32(px);
        t.Apply(false, true);
        gridTex[style] = t;
        return t;
    }
}
