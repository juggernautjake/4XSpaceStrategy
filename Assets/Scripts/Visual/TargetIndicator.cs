using UnityEngine;

// A pulsing round "target lock" ring shown where you right-click to send a fleet. If you clicked on
// (or near) a body it locks onto that body and travels with it as it orbits; otherwise it sits at the
// clicked point in space. Auto-fades after a few seconds.
public class TargetIndicator : MonoBehaviour
{
    public static TargetIndicator Instance;

    const int Seg = 48;
    LineRenderer ring;
    Transform followBody;
    Vector3 point;
    float hideAt;
    bool active;

    public static void Create()
    {
        if (Instance != null) return;
        new GameObject("TargetIndicator").AddComponent<TargetIndicator>();
    }

    void Awake()
    {
        Instance = this;
        var go = new GameObject("Ring");
        go.transform.SetParent(transform, false);
        ring = go.AddComponent<LineRenderer>();
        ring.useWorldSpace = true;
        ring.loop = true;
        ring.positionCount = Seg;
        ring.widthMultiplier = 0.35f;
        ring.numCapVertices = 2;
        ring.material = new Material(Shader.Find("Sprites/Default"));
        ring.startColor = ring.endColor = new Color(0.4f, 1f, 0.6f, 0.9f);
        ring.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        ring.enabled = false;
    }

    public void ShowAtBody(CelestialBody b)
    {
        followBody = (b != null && b.visualObject != null) ? b.visualObject.transform : null;
        if (b != null) point = BodyPos(b);
        Begin();
    }

    public void ShowAtPoint(Vector3 p) { followBody = null; point = p; Begin(); }

    void Begin() { active = true; hideAt = Time.unscaledTime + 3.5f; shownAt = Time.unscaledTime; ring.enabled = true; }

    float shownAt;
    Camera cam;

    /// World units per screen pixel at a point (a small constant if there is no camera to measure with).
    float WorldPerPixel(Vector3 at)
    {
        if (cam == null) cam = Camera.main;
        if (cam == null) return 0.05f;
        float dist = Mathf.Max(0.01f, Vector3.Distance(cam.transform.position, at));
        return 2f * dist * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) / Mathf.Max(1, Screen.height);
    }

    public void Hide() { active = false; ring.enabled = false; followBody = null; }

    static Vector3 BodyPos(CelestialBody b)
    {
        if (b.visualObject != null) return b.visualObject.transform.position;
        if (b.system != null) return b.system.galaxyPosition;
        return Vector3.zero;
    }

    void LateUpdate()
    {
        if (!active) return;
        if (Time.unscaledTime > hideAt) { Hide(); return; }

        Vector3 c = followBody != null ? followBody.position : point;

        // SIZED ON SCREEN (2026-12-09). The ring was a fixed 1.6-3 world units with a 0.35-unit line:
        // zoomed onto a moon it was a fat band far bigger than the world it marked, and at system or
        // galaxy zoom it shrank to a speck nobody saw, so a right-click order gave no visible answer.
        // It now hugs a targeted world's disc (a little outside it) with a floor of ~16 px, and the line
        // holds ~2.5 px, whatever the zoom. It also lands with a short shrink-in so the click reads.
        float wpp = WorldPerPixel(c);
        float bodyR = followBody != null ? followBody.lossyScale.x * 0.5f * 1.35f : 0f;
        float baseR = Mathf.Max(bodyR, wpp * 16f);
        float landing = Mathf.Clamp01((Time.unscaledTime - shownAt) / 0.2f);
        baseR *= Mathf.Lerp(1.8f, 1f, 1f - (1f - landing) * (1f - landing));
        float pulse = baseR * (1f + Mathf.Sin(Time.unscaledTime * 4f) * 0.08f);
        ring.widthMultiplier = wpp * 2.5f;
        float alpha = Mathf.Lerp(0.2f, 0.95f, (hideAt - Time.unscaledTime) / 3.5f);
        var col = new Color(0.4f, 1f, 0.6f, alpha);
        ring.startColor = ring.endColor = col;
        for (int i = 0; i < Seg; i++)
        {
            float a = i * Mathf.PI * 2f / Seg;
            ring.SetPosition(i, c + new Vector3(Mathf.Cos(a) * pulse, wpp * 2f, Mathf.Sin(a) * pulse));
        }
    }
}
