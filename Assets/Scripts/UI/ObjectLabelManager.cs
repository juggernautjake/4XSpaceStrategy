using UnityEngine;
using TMPro;

// Floating world-tracking labels for the selected object: name above it and, for a star, its category
// just below. Positions update every frame so the text follows the body as it orbits.
//
// 2026-12-13: a selected WORLD no longer gets the type / owner line or the "Habitability: N/100" line
// under it ("remove the planet type and Claim status from the solar system view"). Habitability is now a
// small planet icon on the world's nameplate, shown only from 55% (NameplateManager).
public class ObjectLabelManager : MonoBehaviour
{
    public static ObjectLabelManager Instance;

    Camera cam;
    RectTransform nameRT, catRT;
    TMP_Text nameT, catT;

    Transform target;
    float worldRadius;
    CelestialBody body;      // set for a world (name only), null for a star (name and category)

    public static void Create(Transform ignored)
    {
        if (Instance != null) return;
        new GameObject("ObjectLabelManager").AddComponent<ObjectLabelManager>();
    }

    void Awake()
    {
        Instance = this;
        cam = Camera.main != null ? Camera.main : FindFirstObjectByType<Camera>();

        var canvas = UIFactory.CreateCanvas("ObjectLabelCanvas", 50); // above 3D, below windows(100)
        canvas.transform.SetParent(transform, false);

        nameT = MakeLabel(canvas.transform, 18, FontStyles.Bold, UITheme.Text, out nameRT);
        catT = MakeLabel(canvas.transform, 12, FontStyles.Normal, UITheme.SubText, out catRT);

        HideNow();
    }

    TMP_Text MakeLabel(Transform parent, int size, FontStyles style, Color color, out RectTransform rt)
    {
        var t = UIFactory.Text(parent, "", size, color, TextAlignmentOptions.Center);
        t.fontStyle = style;
        rt = t.rectTransform;
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(320, 26);
        // Soft shadow so text never disappears against bright bodies.
        var sh = t.gameObject.AddComponent<UnityEngine.UI.Shadow>();
        sh.effectColor = new Color(0, 0, 0, 0.85f);
        sh.effectDistance = new Vector2(1.5f, -1.5f);
        return t;
    }

    public void ShowForBody(CelestialBody b)
    {
        if (b == null || b.visualObject == null) { Hide(); return; }
        body = b;
        target = b.visualObject.transform;
        worldRadius = Mathf.Max(0.3f, target.lossyScale.x * 0.5f);
        nameT.text = b.name;
        catT.text = "";
        nameT.gameObject.SetActive(true);
        catT.gameObject.SetActive(false);
    }

    public void ShowForStar(Transform starT, float radius, string name, string category)
    {
        body = null;
        target = starT;
        worldRadius = Mathf.Max(0.5f, radius);
        nameT.text = name;
        catT.text = category;
        nameT.gameObject.SetActive(true);
        catT.gameObject.SetActive(true);
    }

    public void Hide() { target = null; body = null; HideNow(); }

    void HideNow()
    {
        if (nameT) nameT.gameObject.SetActive(false);
        if (catT) catT.gameObject.SetActive(false);
    }

    // True while the labels are being withheld because the thing they name has been concealed. Tracked
    // rather than re-applied every frame so this costs two component reads and a branch.
    bool suppressed;

    void LateUpdate()
    {
        // A DESTROYED TARGET MUST TAKE THE LABELS WITH IT.
        //
        // This used to be a bare `return`, which is fine while nothing ever destroys a body's visual out
        // from under a live selection — and the galaxy rebuild now does exactly that (a deleted system,
        // a restored one). The labels are separate GameObjects, so they simply stayed active at whatever
        // screen position they were last written to, frozen over empty space until something else
        // happened to call Hide.
        if (target == null) { if (body != null || nameT.gameObject.activeSelf) Hide(); return; }

        if (cam == null) cam = Camera.main;
        if (cam == null) return;

        // A CONCEALED OBJECT MUST NOT KEEP ITS NAME BADGE.
        //
        // Concealment can happen to whatever is already selected — hide the selected world from the
        // object panel, or cloak the ship you are watching — and the labels track a transform rather
        // than a renderer, so they would go on floating over the empty space where it used to be. Read
        // off the binding rather than off the data, because that covers stars and bodies with one test
        // and needs no back-reference from a Transform to whatever it is drawing.
        var binding = target.GetComponent<ConcealBinding>();
        bool concealed = binding != null && binding.Concealed;
        if (concealed != suppressed)
        {
            suppressed = concealed;
            if (concealed) HideNow();
            else
            {
                nameT.gameObject.SetActive(true);
                catT.gameObject.SetActive(body == null);   // only a star keeps its category line
            }
        }
        if (concealed) return;

        // A surveyed world already has its NAMEPLATE above it (NameplateManager); this older name line
        // popped up over the top of it on selection. Re-asked every frame, because a survey finishing
        // while the world is selected is exactly when the plate appears.
        if (body != null) nameT.gameObject.SetActive(!NameplateManager.IsShowing(body));

        Vector3 center = cam.WorldToScreenPoint(target.position);
        // Behind the camera, OR not drawn at all — in the galaxy view the whole system is switched off,
        // and the labels used to float over the star proxies at the world's old position.
        if (center.z < 0f || !target.gameObject.activeInHierarchy)
        {
            // Behind the camera: park the labels off-screen this frame.
            Vector3 off = new Vector3(-2000, -2000, 0);
            nameRT.position = catRT.position = off;
            return;
        }

        Vector3 edge = cam.WorldToScreenPoint(target.position + cam.transform.up * worldRadius);
        float screenR = Mathf.Max(14f, Mathf.Abs(edge.y - center.y));

        nameRT.position = new Vector3(center.x, center.y + screenR + 20f, 0);
        catRT.position = new Vector3(center.x, center.y - screenR - 14f, 0);
    }
}
