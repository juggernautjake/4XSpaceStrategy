using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// FTL VISUALS (2026-12-10) — hyperlane conduits, charge rings around charging ships, jump / warp flashes
//
// Created lazily by CoreSystemsTicker (Ensure), lives for the session. Nothing allocates per frame once warm.
//   LANES   one MESH per lane, built once when the lane graph is built (Hyperlanes.GraphVersion) along the
//           lane's curve (Hyperlanes.Curve: anchor to anchor just outside the orbit rings, bent around third
//           systems' ring discs, faded under one where it can't bend), plus a gate glyph at each anchor. Shown
//           for the lanes the player can see (Hyperlanes.PlayerState; nothing without Hyperlane Navigation).
//           Drawn by Resources/Shaders/HyperlaneConduit.shader ("FX/HyperlaneConduit"): constant screen width,
//           glowing core + haze, flowing pulses — all animated in the shader. Per lane a MaterialPropertyBlock
//           carries the state (charted bright / uncharted faint dashed / researching shimmer filling to the
//           progress), the colour (the owner of both ends, else neutral blue; research amber) and highlights:
//     SWEEP   RouteOrdered(u) (FtlTravel.StartLanes): a soft highlight runs once along each lane of the route,
//             in sequence (SweepSecondsPerLane), and the route stays gently LIT while the ship approaches a gate.
//     COMET   a ship in a lane: a small comet at the ship's RENDERED position (UnitVisuals.TransformOf, read in
//             LateUpdate and projected onto the lane), a short tail, the lane ahead faintly brighter, the lane
//             "in use" (faster, brighter pulses). Fades out over CometFade s when it leaves; the exit gate gets
//             a tiny Flare (FtlTravel). At most MaxComets at once; one per lane.
//           Clock: _LaneTime advances with real time only while the game is not paused (TimeControl), so every
//           animation pauses with the game. _LaneWpp (world per pixel at the camera's focus) keeps dashes and
//           pulses a constant size on screen.
//   RINGS   a closing ring around every visible ship that is charging a Jump Drive or Warp Coils.
//   FLASHES Flash(pos, colour): an expanding, fading ring (jump in / out, entering / leaving warp); Flare: a
//           small, faint one (lane gates).
// ============================================================================================
public class FtlVisuals : MonoBehaviour
{
    public static readonly Color JumpColour = new Color(0.78f, 0.6f, 1f, 1f);
    public static readonly Color WarpColour = new Color(0.5f, 0.92f, 1f, 1f);
    public static readonly Color LaneColour = new Color(0.56f, 0.72f, 1f, 1f);
    public static readonly Color WormholeColour = new Color(1f, 0.82f, 0.4f, 1f);
    public static readonly Color FlingColour = new Color(1f, 0.62f, 0.3f, 1f);
    public static readonly Color RouteResearchColour = new Color(1f, 0.76f, 0.36f, 1f);

    static FtlVisuals instance;
    Camera cam;
    Material mat, conduitMat;
    bool warnedShader;

    const float RingWidthPx = 2f, RingPx = 26f, FlashPx = 60f, FlashLife = 0.7f;
    const int RingSegments = 32;
    const int CurveSamples = 64;
    const float SweepSecondsPerLane = 0.75f, CometFade = 0.45f;
    const int MaxComets = 12;

    static readonly int IdColor = Shader.PropertyToID("_Color"), IdParams = Shader.PropertyToID("_Params"),
        IdSweep = Shader.PropertyToID("_Sweep"), IdShip = Shader.PropertyToID("_Ship"), IdShipCol = Shader.PropertyToID("_ShipCol"),
        IdLen = Shader.PropertyToID("_Len"), IdLaneTime = Shader.PropertyToID("_LaneTime"), IdLaneWpp = Shader.PropertyToID("_LaneWpp");

    // ---- Lanes (indexed by lane) ----
    class LaneFx
    {
        public GameObject go;
        public MeshRenderer mr;
        public Mesh mesh;
        public Vector3[] samples;   // centre line, CurveSamples + 1
        public float[] arc;         // arc fraction at each sample
        public float length;
    }
    readonly List<LaneFx> laneFx = new List<LaneFx>();
    int builtGraph = -1, builtVersion = -1;
    byte[] state = new byte[0];          // Hyperlanes.LaneState
    Color[] colour = new Color[0];
    float[] sweepT0 = new float[0], sweepDir = new float[0], lit = new float[0];
    float[] shipAt = new float[0], shipDir = new float[0], shipStr = new float[0];
    Color[] shipCol = new Color[0];
    bool[] cometNow = new bool[0];
    MaterialPropertyBlock mpb;
    float laneTime;

    readonly List<LineRenderer> rings = new List<LineRenderer>();

    class Fx { public LineRenderer lr; public Vector3 pos; public Color col; public float born, scale = 1f; public bool live; }
    readonly List<Fx> flashes = new List<Fx>();

    public static void Ensure()
    {
        if (instance != null) return;
        var go = new GameObject("FtlVisuals");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<FtlVisuals>();
    }

    /// A ring that bursts outward and fades at `pos`. Hidden when the ship isn't shown to the player.
    public static void Flash(Vector3 pos, Color colour, Unit u)
    {
        if (instance == null) return;
        if (u != null && !VisibilityService.ShownToPlayer(u)) return;
        instance.AddFlash(pos, colour, 1f);
    }

    /// A small, faint flash (a ship entering or leaving a hyperlane at its gate).
    public static void Flare(Vector3 pos, Color colour, Unit u)
    {
        if (instance == null) return;
        if (u != null && !VisibilityService.ShownToPlayer(u)) return;
        colour.a *= 0.6f;
        instance.AddFlash(pos, colour, 0.4f);
    }

    /// FtlTravel.StartLanes: a ship set off along a lane route — sweep a highlight along it, lane by lane.
    public static void RouteOrdered(Unit u)
    {
        if (instance == null || u == null || u.ftlRoute == null || u.ftlRoute.Count == 0) return;
        if (!VisibilityService.ShownToPlayer(u)) return;
        instance.Sweep(u);
    }

    void Awake()
    {
        var sh = Shader.Find("Sprites/Default");
        mat = new Material(sh);
        var conduit = Resources.Load<Shader>("Shaders/HyperlaneConduit");
        if (conduit != null) conduitMat = new Material(conduit);
        mpb = new MaterialPropertyBlock();
    }

    LineRenderer NewLine(string name, bool loop, int count)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        var lr = go.AddComponent<LineRenderer>();
        lr.useWorldSpace = true;
        lr.loop = loop;
        lr.positionCount = count;
        lr.numCapVertices = 2;
        lr.sharedMaterial = mat;
        lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        lr.receiveShadows = false;
        lr.enabled = false;
        return lr;
    }

    float WorldPerPixel(Vector3 at)
    {
        if (cam == null) return 1f;
        float dist = Mathf.Max(0.01f, Vector3.Distance(cam.transform.position, at));
        return 2f * dist * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) / Mathf.Max(1, Screen.height);
    }

    void LateUpdate()
    {
        if (cam == null || !cam.isActiveAndEnabled) cam = Camera.main;
        if (!TimeControl.IsPaused) laneTime += Time.unscaledDeltaTime;
        UpdateLanes();
        UpdateRings();
        UpdateFlashes();
    }

    // ---- Lanes ----------------------------------------------------------------------------------------

    void UpdateLanes()
    {
        bool show = SystemContext.Galaxy != null && cam != null && conduitMat != null;
        if (conduitMat == null && !warnedShader) { warnedShader = true; Debug.LogWarning("FtlVisuals: Resources/Shaders/HyperlaneConduit missing - hyperlanes are not drawn."); }
        if (!show)
        {
            for (int i = 0; i < laneFx.Count; i++) if (laneFx[i] != null && laneFx[i].mr.enabled) laneFx[i].mr.enabled = false;
            return;
        }
        if (builtGraph != Hyperlanes.GraphVersion || laneFx.Count != Hyperlanes.Count) RebuildGraph();
        if (builtVersion != Hyperlanes.Version) RefreshStates();

        // The camera's focus on the galactic plane: pattern spacing (dashes, pulses) per screen pixel.
        Vector3 focus = cam.transform.position;
        var fwd = cam.transform.forward;
        if (fwd.y < -0.01f) focus += fwd * (-focus.y / fwd.y);
        Shader.SetGlobalFloat(IdLaneWpp, WorldPerPixel(focus));
        Shader.SetGlobalFloat(IdLaneTime, laneTime);

        ScanShips();

        float fadeStep = TimeControl.IsPaused ? 0f : Time.unscaledDeltaTime / CometFade;
        int n = laneFx.Count;
        for (int i = 0; i < n; i++)
        {
            var fx = laneFx[i];
            if (fx == null) continue;
            var st = (Hyperlanes.LaneState)state[i];
            bool on = st != Hyperlanes.LaneState.Hidden;
            if (fx.mr.enabled != on) fx.mr.enabled = on;
            if (!on) continue;
            // Comet fade: it holds its last spot and dims once the ship has left the lane.
            if (!cometNow[i] && shipStr[i] > 0f) shipStr[i] = Mathf.Max(0f, shipStr[i] - fadeStep);
            float kind = st == Hyperlanes.LaneState.Charted ? 0f : st == Hyperlanes.LaneState.Uncharted ? 1f : 2f;
            float progress = st == Hyperlanes.LaneState.Researching ? Mathf.Max(0f, RouteResearch.Progress01(Hyperlanes.KeyOf(i))) : 0f;
            mpb.Clear();
            mpb.SetColor(IdColor, colour[i]);
            mpb.SetVector(IdParams, new Vector4(kind, progress, cometNow[i] ? 1f : 0f, (i * 0.618f) % 1f));
            mpb.SetVector(IdSweep, new Vector4(sweepT0[i], SweepSecondsPerLane, sweepDir[i], lit[i]));
            mpb.SetVector(IdShip, new Vector4(shipAt[i], shipDir[i], shipStr[i], 0f));
            mpb.SetColor(IdShipCol, shipCol[i]);
            mpb.SetFloat(IdLen, fx.length);
            fx.mr.SetPropertyBlock(mpb);
        }
    }

    void RebuildGraph()
    {
        builtGraph = Hyperlanes.GraphVersion;
        for (int i = 0; i < laneFx.Count; i++)
            if (laneFx[i] != null) { Destroy(laneFx[i].mesh); Destroy(laneFx[i].go); }
        laneFx.Clear();
        int n = Hyperlanes.Count;
        state = new byte[n]; colour = new Color[n];
        sweepT0 = new float[n]; sweepDir = new float[n]; lit = new float[n];
        shipAt = new float[n]; shipDir = new float[n]; shipStr = new float[n]; shipCol = new Color[n];
        cometNow = new bool[n];
        for (int i = 0; i < n; i++) { sweepT0[i] = -1000f; sweepDir[i] = 1f; shipDir[i] = 1f; laneFx.Add(BuildLane(i)); }
        builtVersion = -1;
    }

    LaneFx BuildLane(int lane)
    {
        var l = Hyperlanes.Get(lane);
        var fx = new LaneFx { samples = new Vector3[CurveSamples + 1], arc = new float[CurveSamples + 1] };
        float len = 0f;
        for (int k = 0; k <= CurveSamples; k++)
        {
            fx.samples[k] = Hyperlanes.Curve(lane, k / (float)CurveSamples);
            if (k > 0) len += Vector3.Distance(fx.samples[k - 1], fx.samples[k]);
            fx.arc[k] = len;
        }
        fx.length = Mathf.Max(1f, len);
        for (int k = 0; k <= CurveSamples; k++) fx.arc[k] /= fx.length;

        int rv = (CurveSamples + 1) * 2;
        var verts = new Vector3[rv + 8];
        var norms = new Vector3[rv + 8];
        var uv0 = new Vector2[rv + 8];
        var uv1 = new Vector2[rv + 8];
        var cols = new Color[rv + 8];
        for (int k = 0; k <= CurveSamples; k++)
        {
            Vector3 p = fx.samples[k];
            Vector3 tan = fx.samples[Mathf.Min(k + 1, CurveSamples)] - fx.samples[Mathf.Max(k - 1, 0)];
            tan.y = 0f;
            if (tan.sqrMagnitude < 1e-6f) tan = Vector3.forward;
            tan.Normalize();
            var side = new Vector3(-tan.z, 0f, tan.x);
            float fade = Hyperlanes.DiscFade(lane, p);
            float a = fx.arc[k];
            for (int s = 0; s < 2; s++)
            {
                int vi = k * 2 + s;
                float sgn = s == 0 ? -1f : 1f;
                verts[vi] = p; norms[vi] = side * sgn;
                uv0[vi] = new Vector2(a, sgn);
                uv1[vi] = new Vector2(a * fx.length, 0f);
                cols[vi] = new Color(1f, 1f, 1f, fade);
            }
        }
        // Gate glyphs at both anchors.
        for (int e = 0; e < 2; e++)
        {
            Vector3 at = Hyperlanes.Anchor(lane, e == 0 ? l.a : l.b);
            for (int c = 0; c < 4; c++)
            {
                int vi = rv + e * 4 + c;
                float cx = (c & 1) == 0 ? -1f : 1f, cz = (c & 2) == 0 ? -1f : 1f;
                verts[vi] = at; norms[vi] = new Vector3(cx, 0f, cz);
                uv0[vi] = new Vector2(cx, cz); uv1[vi] = new Vector2(0f, 1f);
                cols[vi] = Color.white;
            }
        }
        var tris = new int[CurveSamples * 6 + 12];
        int ti = 0;
        for (int k = 0; k < CurveSamples; k++)
        {
            int v0 = k * 2;
            tris[ti++] = v0; tris[ti++] = v0 + 2; tris[ti++] = v0 + 1;
            tris[ti++] = v0 + 1; tris[ti++] = v0 + 2; tris[ti++] = v0 + 3;
        }
        for (int e = 0; e < 2; e++)
        {
            int b = rv + e * 4;
            tris[ti++] = b; tris[ti++] = b + 2; tris[ti++] = b + 1;
            tris[ti++] = b + 1; tris[ti++] = b + 2; tris[ti++] = b + 3;
        }
        var mesh = new Mesh { name = "Hyperlane" };
        mesh.vertices = verts; mesh.normals = norms; mesh.uv = uv0; mesh.uv2 = uv1; mesh.colors = cols;
        mesh.triangles = tris;
        mesh.RecalculateBounds();
        var bounds = mesh.bounds;
        bounds.Expand(4000f);   // the shader widens the ribbon in screen pixels: never cull it early
        mesh.bounds = bounds;

        fx.mesh = mesh;
        fx.go = new GameObject("Hyperlane");
        fx.go.transform.SetParent(transform, false);
        fx.go.AddComponent<MeshFilter>().sharedMesh = mesh;
        fx.mr = fx.go.AddComponent<MeshRenderer>();
        fx.mr.sharedMaterial = conduitMat;
        fx.mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        fx.mr.receiveShadows = false;
        fx.mr.enabled = false;
        return fx;
    }

    /// State and colour per lane, when Hyperlanes.Version changes (charted, research, known systems, tech).
    void RefreshStates()
    {
        builtVersion = Hyperlanes.Version;
        for (int i = 0; i < laneFx.Count; i++)
        {
            var st = Hyperlanes.PlayerState(i);
            state[i] = (byte)st;
            var l = Hyperlanes.Get(i);
            var sa = Hyperlanes.SystemAtIndex(l.a); var sb = Hyperlanes.SystemAtIndex(l.b);
            Color c;
            if (st == Hyperlanes.LaneState.Researching) { c = RouteResearchColour; c.a = 0.9f; }
            else if (st == Hyperlanes.LaneState.Uncharted) { c = LaneColour; c.a = 0.7f; }
            else
            {
                // The owner of both ends tints the lane; anything else is neutral blue. Brighter by your systems.
                Faction oa = sa != null ? sa.owner : null, ob = sb != null ? sb.owner : null;
                Faction owner = oa != null && oa == ob ? oa : null;
                c = owner != null ? Color.Lerp(LaneColour, owner.color, 0.55f) : LaneColour;
                bool mine = oa == FactionManager.Player || ob == FactionManager.Player;
                c.a = mine ? 1f : 0.7f;
            }
            colour[i] = c;
        }
    }

    // Ships on lanes and routes waiting to depart: lit lanes and comets. No allocation.
    void ScanShips()
    {
        int n = laneFx.Count;
        for (int i = 0; i < n; i++) { lit[i] = 0f; cometNow[i] = false; }
        var um = UnitManager.Instance;
        if (um == null) return;
        var list = um.Units;
        int comets = 0;
        for (int ui = 0; ui < list.Count; ui++)
        {
            var u = list[ui];
            if (u == null || u.status != UnitStatus.Traveling || u.ftlMode != (int)FtlMethod.Hyperlane || u.ftlRoute.Count == 0) continue;
            if (!VisibilityService.ShownToPlayer(u)) continue;
            if (u.ftlPhase == FtlTravel.PhaseApproach)
            {
                // Waiting to depart: the rest of the route glows gently.
                int prev = u.ftlFromSys;
                for (int k = 0; k < u.ftlRoute.Count; k++)
                {
                    int lane = Hyperlanes.LaneBetween(prev, u.ftlRoute[k]);
                    prev = u.ftlRoute[k];
                    if (lane >= 0 && lane < n) lit[lane] = 1f;
                }
                continue;
            }
            if (u.ftlPhase != FtlTravel.PhaseTransit || comets >= MaxComets) continue;
            int ln = Hyperlanes.LaneBetween(u.ftlFromSys, u.ftlRoute[0]);
            if (ln < 0 || ln >= n || cometNow[ln] || laneFx[ln] == null) continue;
            var t = UnitVisuals.TransformOf(u);
            Vector3 p = t != null ? t.position : um.UnitPos(u);
            shipAt[ln] = Project(laneFx[ln], p);
            shipDir[ln] = Hyperlanes.Get(ln).a == u.ftlFromSys ? 1f : -1f;
            shipStr[ln] = 1f;
            var oc = u.owner != null ? u.owner.color : LaneColour;
            shipCol[ln] = Color.Lerp(oc, Color.white, 0.35f) * 0.8f;
            cometNow[ln] = true;
            comets++;
        }
    }

    /// Arc fraction (0 at end a) of the lane point nearest `p` (on the plane).
    static float Project(LaneFx fx, Vector3 p)
    {
        float best = float.MaxValue, at = 0f;
        var s = fx.samples;
        for (int k = 0; k < s.Length - 1; k++)
        {
            Vector3 a = s[k], b = s[k + 1];
            float abx = b.x - a.x, abz = b.z - a.z;
            float den = abx * abx + abz * abz;
            float t = den > 1e-6f ? Mathf.Clamp01(((p.x - a.x) * abx + (p.z - a.z) * abz) / den) : 0f;
            float qx = a.x + abx * t - p.x, qz = a.z + abz * t - p.z;
            float d = qx * qx + qz * qz;
            if (d < best) { best = d; at = Mathf.Lerp(fx.arc[k], fx.arc[k + 1], t); }
        }
        return at;
    }

    void Sweep(Unit u)
    {
        int n = laneFx.Count;
        int prev = u.ftlFromSys;
        float t0 = laneTime + 0.1f;
        for (int k = 0; k < u.ftlRoute.Count && k < 8; k++)
        {
            int lane = Hyperlanes.LaneBetween(prev, u.ftlRoute[k]);
            // A fleet ordered together starts one sweep, not one per ship.
            if (lane >= 0 && lane < n && (laneTime - sweepT0[lane] > SweepSecondsPerLane * 1.2f || sweepT0[lane] > laneTime + 0.2f))
            {
                sweepT0[lane] = t0;
                sweepDir[lane] = Hyperlanes.Get(lane).a == prev ? 1f : -1f;
            }
            prev = u.ftlRoute[k];
            t0 += SweepSecondsPerLane;
        }
    }

    // ---- Charge rings -------------------------------------------------------------------------------

    void UpdateRings()
    {
        int used = 0;
        var um = UnitManager.Instance;
        if (um != null && cam != null)
        {
            var list = um.Units;
            for (int i = 0; i < list.Count; i++)
            {
                var u = list[i];
                if (!FtlTravel.Charging(u) || !VisibilityService.ShownToPlayer(u)) continue;
                if (used >= rings.Count) rings.Add(NewLine("ChargeRing", true, RingSegments));
                var lr = rings[used++];
                // Round the DRAWN hull (2026-12-10): a charging ship waits on its orbit slot
                // (UnitMotionSmoother.DepartureOffset) while the marker sits at the world's centre.
                var ut = UnitVisuals.TransformOf(u);
                Vector3 c = ut != null ? UnitMotionSmoother.DrawnCentre(u, ut) : um.UnitPos(u);
                float wpp = WorldPerPixel(c);
                float prog = u.TravelProgress;
                float r = wpp * RingPx * Mathf.Lerp(1.6f, 0.7f, prog);
                DrawCircle(lr, c, r);
                lr.widthMultiplier = wpp * RingWidthPx;
                var col = u.ftlMode == (int)FtlMethod.Jump ? JumpColour : WarpColour;
                col.a = Mathf.Lerp(0.35f, 1f, prog) * (0.75f + 0.25f * Mathf.Sin(Time.unscaledTime * 8f));
                lr.startColor = lr.endColor = col;
                if (!lr.enabled) lr.enabled = true;
            }
        }
        for (int i = used; i < rings.Count; i++) if (rings[i].enabled) rings[i].enabled = false;
    }

    static void DrawCircle(LineRenderer lr, Vector3 c, float r)
    {
        for (int k = 0; k < RingSegments; k++)
        {
            float a = k * Mathf.PI * 2f / RingSegments;
            lr.SetPosition(k, c + new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r));
        }
    }

    // ---- Flashes ------------------------------------------------------------------------------------

    void AddFlash(Vector3 pos, Color col, float scale)
    {
        Fx fx = null;
        for (int i = 0; i < flashes.Count; i++) if (!flashes[i].live) { fx = flashes[i]; break; }
        if (fx == null)
        {
            if (flashes.Count >= 48) return;
            fx = new Fx { lr = NewLine("FtlFlash", true, RingSegments) };
            flashes.Add(fx);
        }
        fx.pos = pos; fx.col = col; fx.born = Time.unscaledTime; fx.scale = scale; fx.live = true;
    }

    void UpdateFlashes()
    {
        for (int i = 0; i < flashes.Count; i++)
        {
            var fx = flashes[i];
            if (!fx.live) continue;
            float t = (Time.unscaledTime - fx.born) / FlashLife;
            if (t >= 1f || cam == null) { fx.live = false; fx.lr.enabled = false; continue; }
            float wpp = WorldPerPixel(fx.pos);
            DrawCircle(fx.lr, fx.pos, wpp * FlashPx * fx.scale * Mathf.Lerp(0.15f, 1f, Mathf.Sqrt(t)));
            fx.lr.widthMultiplier = wpp * Mathf.Lerp(5f, 1f, t) * Mathf.Max(0.5f, fx.scale);
            var c = fx.col; c.a *= 1f - t;
            fx.lr.startColor = fx.lr.endColor = c;
            if (!fx.lr.enabled) fx.lr.enabled = true;
        }
    }
}
