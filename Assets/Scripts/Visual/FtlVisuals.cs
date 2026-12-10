using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// FTL VISUALS (2026-12-10) — charted hyperlanes, charge rings around charging ships, jump / warp flashes
//
// Created lazily by CoreSystemsTicker (Ensure), lives for the session. Everything is pooled LineRenderers
// with a Sprites/Default material held at a constant width ON SCREEN (like the move path). Nothing
// allocates per frame once the pools are warm.
//   LANES   one line per hyperlane the player has charted (Hyperlanes.Known), from detection edge to
//           detection edge; brighter when either end is a system the player owns. Rebuilt when
//           Hyperlanes.Version changes; hidden systems' lanes are skipped.
//   RINGS   a closing ring around every visible ship that is charging a Jump Drive or Warp Coils.
//   FLASHES Flash(pos, colour): an expanding, fading ring (jump in / out, entering / leaving warp or a lane).
// ============================================================================================
public class FtlVisuals : MonoBehaviour
{
    public static readonly Color JumpColour = new Color(0.78f, 0.6f, 1f, 1f);
    public static readonly Color WarpColour = new Color(0.5f, 0.92f, 1f, 1f);
    public static readonly Color LaneColour = new Color(0.56f, 0.72f, 1f, 1f);
    public static readonly Color WormholeColour = new Color(1f, 0.82f, 0.4f, 1f);
    public static readonly Color FlingColour = new Color(1f, 0.62f, 0.3f, 1f);

    static FtlVisuals instance;
    Camera cam;
    Material mat;

    const float LaneWidthPx = 2f, RingWidthPx = 2f, RingPx = 26f, FlashPx = 60f, FlashLife = 0.7f;
    const int RingSegments = 32;

    readonly List<LineRenderer> laneLines = new List<LineRenderer>();
    readonly List<int> laneIndex = new List<int>();
    int builtVersion = -1;

    readonly List<LineRenderer> rings = new List<LineRenderer>();

    class Fx { public LineRenderer lr; public Vector3 pos; public Color col; public float born; public bool live; }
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
        instance.AddFlash(pos, colour);
    }

    void Awake()
    {
        var sh = Shader.Find("Sprites/Default");
        mat = new Material(sh);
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
        UpdateLanes();
        UpdateRings();
        UpdateFlashes();
    }

    // ---- Lanes ----------------------------------------------------------------------------------------

    void UpdateLanes()
    {
        bool show = SystemContext.Galaxy != null && cam != null;
        if (show && builtVersion != Hyperlanes.Version) RebuildLanes();
        for (int i = 0; i < laneLines.Count; i++)
        {
            var lr = laneLines[i];
            if (!show || i >= laneIndex.Count || laneIndex[i] < 0) { if (lr.enabled) lr.enabled = false; continue; }
            if (laneIndex[i] >= Hyperlanes.Count) { lr.enabled = false; continue; }
            var lane = Hyperlanes.Get(laneIndex[i]);
            var sa = Hyperlanes.SystemAtIndex(lane.a);
            var sb = Hyperlanes.SystemAtIndex(lane.b);
            if (sa == null || sb == null) { lr.enabled = false; continue; }
            Vector3 p0 = Hyperlanes.Edge(sa, sb), p1 = Hyperlanes.Edge(sb, sa);
            lr.SetPosition(0, p0);
            lr.SetPosition(1, p1);
            lr.widthMultiplier = WorldPerPixel((p0 + p1) * 0.5f) * LaneWidthPx;
            if (!lr.enabled) lr.enabled = true;
        }
    }

    void RebuildLanes()
    {
        builtVersion = Hyperlanes.Version;
        laneIndex.Clear();
        int n = Hyperlanes.Count;
        for (int i = 0; i < n; i++)
        {
            if (!Hyperlanes.Known(i)) continue;
            var lane = Hyperlanes.Get(i);
            var sa = Hyperlanes.SystemAtIndex(lane.a);
            var sb = Hyperlanes.SystemAtIndex(lane.b);
            if (sa == null || sb == null || sa.hideReason != HideReason.None || sb.hideReason != HideReason.None) continue;
            laneIndex.Add(i);
        }
        while (laneLines.Count < laneIndex.Count) laneLines.Add(NewLine("Hyperlane", false, 2));
        for (int i = 0; i < laneLines.Count; i++)
        {
            if (i >= laneIndex.Count) { laneLines[i].enabled = false; continue; }
            var lane = Hyperlanes.Get(laneIndex[i]);
            var sa = Hyperlanes.SystemAtIndex(lane.a);
            var sb = Hyperlanes.SystemAtIndex(lane.b);
            bool owned = (sa != null && sa.owner == FactionManager.Player) || (sb != null && sb.owner == FactionManager.Player);
            var c = LaneColour; c.a = owned ? 0.75f : 0.4f;
            var c2 = c; c2.a *= 0.6f;
            laneLines[i].startColor = c;
            laneLines[i].endColor = c2;
        }
        for (int i = laneIndex.Count; i < laneLines.Count; i++) laneIndex.Add(-1);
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
                Vector3 c = um.UnitPos(u);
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

    void AddFlash(Vector3 pos, Color col)
    {
        Fx fx = null;
        for (int i = 0; i < flashes.Count; i++) if (!flashes[i].live) { fx = flashes[i]; break; }
        if (fx == null)
        {
            if (flashes.Count >= 48) return;
            fx = new Fx { lr = NewLine("FtlFlash", true, RingSegments) };
            flashes.Add(fx);
        }
        fx.pos = pos; fx.col = col; fx.born = Time.unscaledTime; fx.live = true;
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
            DrawCircle(fx.lr, fx.pos, wpp * FlashPx * Mathf.Lerp(0.15f, 1f, Mathf.Sqrt(t)));
            fx.lr.widthMultiplier = wpp * Mathf.Lerp(5f, 1f, t);
            var c = fx.col; c.a = 1f - t;
            fx.lr.startColor = fx.lr.endColor = c;
            if (!fx.lr.enabled) fx.lr.enabled = true;
        }
    }
}
