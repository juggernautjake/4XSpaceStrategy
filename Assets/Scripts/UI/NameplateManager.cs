using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

// ============================================================================================
// NAMEPLATES — where the things you have found are (2026-10-09)
//
// "These nameplates will help the player to see and know where things are that they have already
// discovered and not have to search for them." Two kinds:
//
//   BODY PLATES   — over every SURVEYED planet, moon and asteroid, riding along as it orbits.
//   SYSTEM PLATES — over every system (an unexplored one without its owner's colours), pinned to
//                   the system's pivot. The pivot IS the barycentre, so a binary's plate stays still
//                   while its suns circle underneath it rather than chasing one of them.
//
// Each plate is a bordered box with the name, and the owner's mark on its left: the player's own crest
// (CivEmblem) on the player's ground, a swatch of the owner's colour on a rival's — rivals have no crest
// art yet, and the player's must never be drawn over somebody else's world — and nothing when unclaimed.
// The border takes the owner's colour too, so ownership reads at a glance even where the mark is small.
//
// HABITABILITY ICON (2026-12-13): a world at 55%+ habitability for the player's species carries a small
// planet disc on the RIGHT of its name, in five steps from red to green. Below 55% there is no mark at
// all — the selection labels' "Habitability: N/100" line is gone, and this replaces it. Discrete bands,
// not a gradient, so two worlds can be compared by eye:
//   red 55-62 · orange 62-70 · yellow 70-77 · yellow-green 77-85 · green 85-100
//
// Screen-space, like ObjectLabelManager, on its own canvas just under it (the selected object's labels
// win where they overlap). Nothing here takes a raycast: a plate over a planet must never eat the click
// meant for the planet. The plate SET is reconciled a few times a second; positions every frame.
// ============================================================================================
public class NameplateManager : MonoBehaviour
{
    public static NameplateManager Instance;

    const float ReconcileEvery = 0.5f;
    const float PlateHeight = 22f;
    const float EmblemSize = 16f;
    const float HabIconSize = 11f;
    const float HabShowFrom = 55f;
    static readonly float[] HabBandFloor = { 55f, 62f, 70f, 77f, 85f };
    static readonly Color[] HabBandColor =
    {
        new Color(0.92f, 0.26f, 0.22f),   // red
        new Color(1.00f, 0.56f, 0.16f),   // orange
        new Color(1.00f, 0.86f, 0.22f),   // yellow
        new Color(0.68f, 0.88f, 0.26f),   // yellow-green
        new Color(0.30f, 0.86f, 0.36f),   // green
    };
    const int FontSize = 13;
    /// A moon's plate is dropped when it would sit this close to its planet's on screen — at system
    /// zoom every moon crowds its host and the names would just stack into an unreadable block.
    const float MoonCrowdPx = 34f;

    static readonly Color Fill = new Color(0.04f, 0.06f, 0.09f, 0.82f);
    static readonly Color Unowned = new Color(0.55f, 0.60f, 0.66f, 0.9f);

    class Plate
    {
        public RectTransform rt;
        public Image border;
        public RawImage emblem;
        public Image swatch;
        public TMP_Text label;
        public Image hab;
        public Faction shownOwner;
        public bool ownerSet;
        public string shownName;
        public int shownBand = -1;
    }

    /// 0..4 (red..green) for a world at HabShowFrom% or better for the player's species, -1 below it.
    static int HabBand(CelestialBody b)
    {
        if (b == null || b.habitability < HabShowFrom) return -1;
        int band = 0;
        for (int i = 1; i < HabBandFloor.Length; i++) if (b.habitability >= HabBandFloor[i]) band = i;
        return band;
    }

    Canvas canvas;
    Camera cam;
    float nextReconcile;
    readonly Dictionary<CelestialBody, Plate> bodyPlates = new Dictionary<CelestialBody, Plate>();
    readonly Dictionary<StarSystemData, Plate> systemPlates = new Dictionary<StarSystemData, Plate>();
    readonly List<CelestialBody> deadBodies = new List<CelestialBody>();
    readonly List<StarSystemData> deadSystems = new List<StarSystemData>();
    readonly HashSet<CelestialBody> wantBodies = new HashSet<CelestialBody>();
    readonly HashSet<StarSystemData> wantSystems = new HashSet<StarSystemData>();

    /// Does this body carry a nameplate? The same test Reconcile uses, so the selection labels can drop
    /// their own name line wherever a plate already says it (ObjectLabelManager).
    public static bool HasPlate(CelestialBody b)
        => b != null && (b.explorationProgress >= 1f || b.owner == FactionManager.Player);

    /// Is this body's plate actually on screen right now? Plates are hidden at galaxy zoom, during the
    /// intro, and for a moon crowding its planet — and in those cases the selection label must keep its
    /// own name line, or a selected moon would show no name at all.
    public static bool IsShowing(CelestialBody b)
        => Instance != null && b != null && Instance.bodyPlates.TryGetValue(b, out var p)
           && p != null && p.rt != null && p.rt.gameObject.activeSelf && Instance.canvas.enabled;

    public static void Create()
    {
        if (Instance != null) return;
        new GameObject("NameplateManager").AddComponent<NameplateManager>();
    }

    void Awake()
    {
        Instance = this;
        canvas = UIFactory.CreateCanvas("NameplateCanvas", 45);   // under ObjectLabelManager's 50
        canvas.transform.SetParent(transform, false);
        // No GraphicRaycaster: plates are labels, never targets.
        var gr = canvas.GetComponent<GraphicRaycaster>();
        if (gr != null) Destroy(gr);
    }

    void OnEnable() { CivEmblem.OnChanged += ForceOwnerRefresh; }
    void OnDisable() { CivEmblem.OnChanged -= ForceOwnerRefresh; }

    void ForceOwnerRefresh()
    {
        foreach (var p in bodyPlates.Values) p.ownerSet = false;
        foreach (var p in systemPlates.Values) p.ownerSet = false;
    }

    // ---- The set of plates ------------------------------------------------------------------------

    void Reconcile()
    {
        wantBodies.Clear();
        wantSystems.Clear();
        var galaxy = SystemContext.Galaxy;
        if (galaxy != null && galaxy.systems != null)
            foreach (var sys in galaxy.systems)
            {
                if (sys == null) continue;
                // Every system, discovered or not (2026-12-09): an unexplored system shows its star and
                // the star's NAME — the plate just carries no owner (see LateUpdate).
                if (sys.pivot != null) wantSystems.Add(sys);
                foreach (var b in sys.AllBodies())
                    // A REAL survey, not CelestialBody.Surveyed — that is true of everything in Dev Mode, and
                    // a plate over every rock in the galaxy would bury the ones that mean something.
                    if (b != null && b.visualObject != null && HasPlate(b))
                        wantBodies.Add(b);
            }

        deadBodies.Clear();
        foreach (var kv in bodyPlates) if (!wantBodies.Contains(kv.Key)) deadBodies.Add(kv.Key);
        foreach (var b in deadBodies) { Kill(bodyPlates[b]); bodyPlates.Remove(b); }
        foreach (var b in wantBodies) if (!bodyPlates.ContainsKey(b)) bodyPlates[b] = MakePlate();

        deadSystems.Clear();
        foreach (var kv in systemPlates) if (!wantSystems.Contains(kv.Key)) deadSystems.Add(kv.Key);
        foreach (var s in deadSystems) { Kill(systemPlates[s]); systemPlates.Remove(s); }
        foreach (var s in wantSystems) if (!systemPlates.ContainsKey(s)) systemPlates[s] = MakePlate();
    }

    static void Kill(Plate p) { if (p != null && p.rt != null) Destroy(p.rt.gameObject); }

    Plate MakePlate()
    {
        var p = new Plate();
        // Border = the outer image; the dark fill sits one pixel inside it.
        p.border = UIFactory.Panel(canvas.transform, "Nameplate", Unowned);
        p.border.raycastTarget = false;
        p.rt = p.border.rectTransform;
        p.rt.pivot = new Vector2(0.5f, 0f);
        p.rt.sizeDelta = new Vector2(80f, PlateHeight);

        var fill = UIFactory.Panel(p.rt, "Fill", Fill);
        fill.raycastTarget = false;
        UIFactory.Stretch(fill.rectTransform, 1, 1, 1, 1);

        var row = fill.gameObject.AddComponent<HorizontalLayoutGroup>();
        row.padding = new RectOffset(5, 7, 2, 2);
        row.spacing = 5;
        row.childAlignment = TextAnchor.MiddleLeft;
        row.childControlWidth = true; row.childControlHeight = true;
        row.childForceExpandWidth = false; row.childForceExpandHeight = false;

        var eGo = UIFactory.NewUI(fill.transform, "Emblem");
        p.emblem = eGo.AddComponent<RawImage>();
        p.emblem.raycastTarget = false;
        var eLe = eGo.AddComponent<LayoutElement>();
        eLe.preferredWidth = eLe.minWidth = EmblemSize; eLe.preferredHeight = eLe.minHeight = EmblemSize;

        p.swatch = UIFactory.Panel(fill.transform, "Swatch", Color.white);
        p.swatch.raycastTarget = false;
        var sLe = p.swatch.gameObject.AddComponent<LayoutElement>();
        sLe.preferredWidth = sLe.minWidth = EmblemSize * 0.6f; sLe.preferredHeight = sLe.minHeight = EmblemSize * 0.6f;

        p.label = UIFactory.Text(fill.transform, "", FontSize, UITheme.Text, TextAlignmentOptions.Left);
        p.label.raycastTarget = false;
        p.label.overflowMode = TextOverflowModes.Overflow;
        p.label.fontStyle = FontStyles.Bold;

        // After the label, so it sits on the right end of the banner. A dark rim keeps the yellow and
        // green discs readable against the plate's border colour.
        p.hab = UIFactory.Panel(fill.transform, "Habitability", Color.white);
        p.hab.sprite = TechIcons.Disc;
        p.hab.raycastTarget = false;
        var hLe = p.hab.gameObject.AddComponent<LayoutElement>();
        hLe.preferredWidth = hLe.minWidth = HabIconSize; hLe.preferredHeight = hLe.minHeight = HabIconSize;
        var rim = UIFactory.Panel(p.hab.transform, "Rim", new Color(0f, 0f, 0f, 0.55f));
        rim.sprite = SurfaceMarkerArt.Ring();
        rim.raycastTarget = false;
        UIFactory.Stretch(rim.rectTransform);
        p.hab.gameObject.SetActive(false);
        return p;
    }

    /// `habBand`: HabBand of the world, or -1 for no habitability icon (every system plate).
    void SetContent(Plate p, string name, Faction owner, int habBand = -1)
    {
        if (p.shownName != name || p.shownBand != habBand)
        {
            if (p.shownName != name) p.label.text = name;
            p.shownName = name;
            p.shownBand = habBand;
            bool icon = habBand >= 0;
            p.hab.gameObject.SetActive(icon);
            if (icon) p.hab.color = HabBandColor[habBand];
            // Width from the text itself: TMP's preferred width plus the row's padding, mark, gap and icon.
            float w = p.label.GetPreferredValues(name).x + 14f + 2f + EmblemSize + 5f + (icon ? HabIconSize + 5f : 0f);
            p.rt.sizeDelta = new Vector2(Mathf.Max(48f, w), PlateHeight);
        }
        if (p.ownerSet && p.shownOwner == owner) return;
        p.ownerSet = true;
        p.shownOwner = owner;

        bool mine = owner != null && owner == FactionManager.Player;
        Texture2D crest = mine ? CivEmblem.Current : null;
        p.emblem.gameObject.SetActive(crest != null);
        p.emblem.texture = crest;
        // A rival (or the player with no crest art loaded) gets a swatch of their colour instead.
        p.swatch.gameObject.SetActive(owner != null && crest == null);
        if (owner != null) p.swatch.color = FactionManager.OwnerColor(owner);
        p.border.color = owner != null ? FactionManager.OwnerColor(owner) : Unowned;
    }

    // ---- Every frame: where they go ---------------------------------------------------------------

    void LateUpdate()
    {
        if (Time.unscaledTime >= nextReconcile)
        {
            nextReconcile = Time.unscaledTime + ReconcileEvery;
            Reconcile();
        }

        if (cam == null) cam = Camera.main;
        bool hideAll = cam == null || GenesisSequence.Running || GenesisCamera.Active;
        canvas.enabled = !hideAll;
        if (hideAll) return;

        bool systemZoom = GalaxyLOD.SystemMode;
        float sf = canvas.scaleFactor > 0f ? canvas.scaleFactor : 1f;
        placed.Clear();

        // DECLUTTER (2026-12-09). Plates used to be drawn wherever they landed, so a tight inner system
        // or a crowded patch of the galaxy view stacked names into an unreadable block. Each plate now
        // claims its screen rectangle, in priority order — systems, then the selected world, then
        // planets, then moons — and one that would overlap an earlier claim waits until the zoom pulls
        // them apart. The order is stable (dictionary order), so plates do not flicker between frames.
        foreach (var kv in systemPlates)
        {
            var sys = kv.Key; var p = kv.Value;
            bool show = sys.pivot != null && sys.hideReason == HideReason.None;
            float lift = sys.combinedStar != null ? OrbitSafety.StarRadius(sys.combinedStar) : 2f;
            // In the galaxy view the star is drawn by its proxy, which grows with height — sit above THAT
            // rather than inside it (a cluster spreads its suns about one proxy-width further out).
            if (!systemZoom)
                lift = Mathf.Max(lift, GalaxyLOD.ProxyStarRadius * (sys.stars != null && sys.stars.Count > 1 ? 2.2f : 1.2f));
            if (show) show = Place(p, sys.pivot.position, lift);
            if (show) { SetContent(p, sys.name, VisibilityService.Unexplored(sys) ? null : sys.owner); show = Claim(p, sf); }
            p.rt.gameObject.SetActive(show);
        }

        var selected = PlanetUI.Selected;
        for (int pass = 0; pass < 3; pass++)
            foreach (var kv in bodyPlates)
            {
                var b = kv.Key; var p = kv.Value;
                // pass 0: the selected world; pass 1: planets; pass 2: moons.
                int want = b == selected ? 0 : b.parentBody == null ? 1 : 2;
                if (want != pass) continue;

                bool show = systemZoom && b.visualObject != null && b.visualObject.activeInHierarchy;
                if (show)
                {
                    var bind = b.visualObject.GetComponent<ConcealBinding>();
                    if (bind != null && bind.Concealed) show = false;
                }
                if (show)
                {
                    var t = b.visualObject.transform;
                    show = Place(p, t.position, Mathf.Max(0.2f, t.lossyScale.x * 0.5f));
                    if (show && pass == 2 && b.parentBody.visualObject != null && cam != null)
                    {
                        Vector3 a = cam.WorldToScreenPoint(t.position);
                        Vector3 h = cam.WorldToScreenPoint(b.parentBody.visualObject.transform.position);
                        if (((Vector2)a - (Vector2)h).sqrMagnitude < MoonCrowdPx * MoonCrowdPx) show = false;
                    }
                }
                if (show) { SetContent(p, b.name, b.owner, HabBand(b)); show = Claim(p, sf); }
                p.rt.gameObject.SetActive(show);
            }

        UpdateRings(systemZoom, sf);
    }

    // ---- Declutter ------------------------------------------------------------------------------------

    readonly List<Rect> placed = new List<Rect>();

    /// Claim this plate's screen rectangle, or report that an earlier (higher-priority) plate has it.
    bool Claim(Plate p, float sf)
    {
        Vector3 at = p.rt.position;                       // bottom-centre (pivot 0.5, 0)
        float w = p.rt.sizeDelta.x * sf, h = PlateHeight * sf;
        var r = new Rect(at.x - w * 0.5f - 2f, at.y - 1f, w + 4f, h + 2f);
        for (int i = 0; i < placed.Count; i++)
            if (placed[i].Overlaps(r)) return false;
        placed.Add(r);
        return true;
    }

    // ---- Hover and selection rings (2026-12-09) -------------------------------------------------------
    //
    // Nothing on the system map answered the cursor: a world gave no sign it was under the pointer until
    // it was clicked, and a selected world had no mark on it at all beyond its labels. Two screen-space
    // rings now say both — a faint white one round whatever world or sun a click would pick, and an
    // accent one, gently breathing, round the selected world (it pops in from a little larger when the
    // selection changes, so the click visibly lands). Drawn on this canvas, under the plates, with no
    // raycast targets — they never take a click.

    Image hoverRing, selectRing;
    readonly List<Transform> hovShips = new List<Transform>();

    // SELECTION GLOW (2026-12-14, Jacob: "the highlight circle should actually outline the planet itself from
    // any camera angle, almost like the atmosphere is glowing when selected"). The ring above is a flat sprite
    // sized from the screen projection: from a low or oblique angle, or in fly mode, it sat round the planet
    // rather than on it. Now a world-space shell just outside the planet (and outside its air, which tops out at
    // 1.10x) is drawn with the atmosphere's own limb-glow shader (PlanetAtmosphere: brightest where the line of
    // sight grazes the shell), evenly lit, in the accent colour, so the selected world's limb glows from any
    // angle. The flat ring remains only for a world too small on screen for a glow to read (a few pixels).
    GameObject selShell; Material selShellMat;
    const float SelShellScale = 1.16f;     // shell radius / planet radius
    const float SelShellMinPx = 10f;       // below this on-screen radius the flat ring is used instead
    CelestialBody ringSelected;
    float selectPopAt = -10f;
    float hoverAlpha;
    Transform lastHover;

    Image MakeRing(string name)
    {
        var img = UIFactory.Panel(canvas.transform, name, Color.white);
        img.sprite = SurfaceMarkerArt.Ring();
        img.raycastTarget = false;
        img.rectTransform.pivot = new Vector2(0.5f, 0.5f);
        img.rectTransform.SetAsFirstSibling();   // under every plate
        img.gameObject.SetActive(false);
        return img;
    }

    void UpdateRings(bool systemZoom, float sf)
    {
        if (hoverRing == null) hoverRing = MakeRing("HoverRing");
        if (selectRing == null) selectRing = MakeRing("SelectRing");

        bool planetView = PlanetViewWindow.Instance != null && PlanetViewWindow.Instance.IsOpen;
        bool live = systemZoom && !planetView && cam != null;

        // ---- selected world ----
        var sel = PlanetUI.Selected;
        if (sel != ringSelected) { ringSelected = sel; selectPopAt = Time.unscaledTime; }
        Transform selT = null;
        if (live && sel != null && sel.visualObject != null && sel.visualObject.activeInHierarchy)
        {
            var bind = sel.visualObject.GetComponent<ConcealBinding>();
            if (bind == null || !bind.Concealed) selT = sel.visualObject.transform;
        }
        if (selT != null)
        {
            float pop = Mathf.Clamp01((Time.unscaledTime - selectPopAt) / 0.18f);
            float grow = Mathf.Lerp(1.35f, 1f, 1f - (1f - pop) * (1f - pop));
            float breathe = 1f + Mathf.Sin(Time.unscaledTime * 3f) * 0.035f;
            var c = UITheme.Accent;
            c.a = Mathf.Lerp(0.35f, 0.9f, pop) * (0.8f + 0.2f * Mathf.Sin(Time.unscaledTime * 3f));
            // 2026-12-18: the screen-space outline (SelectionHighlight) fits the world from any angle and
            // replaces the glow shell; the flat ring stays only when there is nothing on screen to outline.
            SelectionHighlight.SetSelectedBody(selT);
            bool glow = SelectionHighlight.HasVisible(selT);
            if (!glow) glow = UpdateSelectGlow(selT, pop, breathe);
            else if (selShell != null && selShell.activeSelf) selShell.SetActive(false);
            selectRing.color = c;
            if (glow || !PlaceRing(selectRing, selT, grow * breathe, sf)) selT = glow ? selT : null;
            if (glow) { if (selectRing.gameObject.activeSelf) selectRing.gameObject.SetActive(false); }
            else if (selectRing.gameObject.activeSelf != (selT != null)) selectRing.gameObject.SetActive(selT != null);
        }
        else
        {
            if (selectRing.gameObject.activeSelf) selectRing.gameObject.SetActive(false);
            if (selShell != null && selShell.activeSelf) selShell.SetActive(false);
        }

        // ---- hover ----
        // The map picker's answer (MapPicker) — the exact thing a left click would act on. A CLOSED gravity
        // well (solar-system zoom) is ringed round the whole well, because that is what the click takes.
        Transform hov = null;
        float hovWellR = 0f;
        if (live && MapPicker.Owns)
        {
            if (MapPicker.UnderCursor(out var mp))
            {
                if (mp.kind == MapPickKind.Well && mp.body != null && mp.body.visualObject != null)
                { hov = mp.body.visualObject.transform; hovWellR = ZoomFieldRules.Radius(mp.body); }
                else if (mp.kind == MapPickKind.Body && mp.body != null && mp.body.visualObject != null)
                    hov = mp.body.visualObject.transform;
                else if (mp.kind == MapPickKind.Star && mp.star != null)
                    hov = mp.star.transform;
                else if (mp.kind == MapPickKind.Unit && mp.unit != null)
                {
                    // Ships: glow every hull the badge stands for (the brackets still mark the marker).
                    hovShips.Clear();
                    if (mp.stack != null) foreach (var u in mp.stack) { var t = UnitVisuals.TransformOf(u); if (t != null) hovShips.Add(t); }
                    else { var t = UnitVisuals.TransformOf(mp.unit); if (t != null) hovShips.Add(t); }
                }
            }
        }
        else if (live) hov = HoveredBody();
        // 2026-12-18: hovering glows round the object itself (SelectionHighlight); the flat ring is the
        // fallback for something with nothing solid on screen (a far star point, a world a pixel wide).
        if (hovShips.Count > 0) { SelectionHighlight.SetHover(hovShips); hovShips.Clear(); }
        else SelectionHighlight.SetHover(hov);
        if (hov != null && SelectionHighlight.HasVisible(hov)) hov = null;
        if (hov != null && hov == selT && hovWellR <= 0f) hov = null;     // the selection ring already marks it
        if (hov != lastHover) { lastHover = hov; hoverAlpha = 0f; }
        bool hovOn = hov != null;
        if (hovOn)
        {
            hoverAlpha = Mathf.MoveTowards(hoverAlpha, 1f, Time.unscaledDeltaTime / 0.08f);
            hoverRing.color = new Color(1f, 1f, 1f, 0.45f * hoverAlpha);
            hovOn = PlaceRing(hoverRing, hov, 1f, sf, hovWellR);
        }
        if (hoverRing.gameObject.activeSelf != hovOn) hoverRing.gameObject.SetActive(hovOn);
    }

    /// The selection glow shell on `t` (made once, moved between worlds). False when the world is too small on
    /// screen for a glow to read, or the shader is unavailable: the caller then uses the flat ring.
    bool UpdateSelectGlow(Transform t, float pop, float breathe)
    {
        float r = Mathf.Max(0.05f, t.lossyScale.x * 0.5f);
        Vector3 c = cam.WorldToScreenPoint(t.position);
        Vector3 top = cam.WorldToScreenPoint(t.position + cam.transform.up * r);
        bool big = c.z > 0f && Mathf.Abs(top.y - c.y) >= SelShellMinPx;
        if (!big)
        {
            if (selShell != null && selShell.activeSelf) selShell.SetActive(false);
            return false;
        }
        if (selShellMat == null)
        {
            selShellMat = PlanetAppearance.NewRimMaterial(UITheme.Accent, 2.2f, 1.6f, 0.03f);
            if (selShellMat == null) return false;
            if (selShellMat.HasProperty("_EdgeSoft")) selShellMat.SetFloat("_EdgeSoft", 0.22f);
            if (selShellMat.HasProperty("_SunPos")) selShellMat.SetVector("_SunPos", Vector4.zero);   // even all round
        }
        if (selShell == null)
        {
            selShell = SpaceMaterials.Primitive(PrimitiveType.Sphere, t, "SelectionGlow");
            selShell.GetComponent<Renderer>().sharedMaterial = selShellMat;
        }
        if (selShell.transform.parent != t)
        {
            selShell.transform.SetParent(t, false);
            selShell.layer = t.gameObject.layer;
        }
        selShell.transform.localPosition = Vector3.zero;
        selShell.transform.localRotation = Quaternion.identity;
        // Pops in from a wider halo when the selection changes, then breathes gently.
        float grow = Mathf.Lerp(1.25f, 1f, 1f - (1f - pop) * (1f - pop));
        selShell.transform.localScale = Vector3.one * (SelShellScale * grow * (1f + (breathe - 1f) * 0.5f));
        var col = UITheme.Accent;
        col.a = 1f;
        selShellMat.SetColor("_Color", col);
        selShellMat.SetFloat("_Intensity", Mathf.Lerp(2.6f, 1.5f, pop) * (0.85f + 0.15f * Mathf.Sin(Time.unscaledTime * 3f)));
        if (!selShell.activeSelf) selShell.SetActive(true);
        return true;
    }

    /// The world or sun a left click would pick right now, if any — never over a window, and never a
    /// concealed or fogged world (a ring would point straight at what the fog withholds).
    Transform HoveredBody()
    {
        var es = UnityEngine.EventSystems.EventSystem.current;
        if (es != null && es.IsPointerOverGameObject()) return null;
        if (BoxSelectController.Dragging) return null;
        if (!Physics.Raycast(cam.ScreenPointToRay(Input.mousePosition), out RaycastHit hit, 5000f)) return null;

        var pc = hit.collider.GetComponent<PlanetClick>();
        if (pc != null && pc.data != null && pc.data.visualObject != null)
        {
            var bind = pc.data.visualObject.GetComponent<ConcealBinding>();
            if (bind != null && bind.Concealed) return null;
            if (VisibilityService.Unexplored(pc.data)) return null;
            return pc.data.visualObject.transform;
        }
        var si = hit.collider.GetComponent<StarInteraction>();
        if (si != null) return si.transform;
        return null;
    }

    /// Centre a ring on a body's drawn disc, a little outside it. False if it is behind the camera.
    /// `wellRadius` > 0 rings a gravity well of that world radius instead of the body's own disc
    /// (measured sideways: the well is a flat disc, foreshortened top to bottom).
    bool PlaceRing(Image ring, Transform t, float scale, float sf, float wellRadius = 0f)
    {
        Vector3 c = cam.WorldToScreenPoint(t.position);
        if (c.z <= 0f) return false;
        float screenR;
        if (wellRadius > 0f)
        {
            Vector3 side = cam.WorldToScreenPoint(t.position + cam.transform.right * wellRadius);
            screenR = Vector2.Distance(side, c);
        }
        else
        {
            float r = Mathf.Max(0.05f, t.lossyScale.x * 0.5f);
            Vector3 top = cam.WorldToScreenPoint(t.position + cam.transform.up * r);
            screenR = Mathf.Abs(top.y - c.y);
        }
        // A world that already fills the view needs no ring round it — it would only frame the screen.
        if (screenR > Screen.height * 0.35f) return false;
        float ringR = Mathf.Max(9f, screenR + Mathf.Max(4f, screenR * 0.18f)) * scale;
        ring.rectTransform.position = new Vector3(c.x, c.y, 0f);
        float d = ringR * 2f / sf;
        ring.rectTransform.sizeDelta = new Vector2(d, d);
        return true;
    }

    /// Put a plate just above a world-space point with the given radius. False if it is behind the
    /// camera or off screen.
    bool Place(Plate p, Vector3 world, float radius)
    {
        Vector3 c = cam.WorldToScreenPoint(world);
        if (c.z <= 0f) return false;
        if (c.x < -100f || c.x > Screen.width + 100f || c.y < -100f || c.y > Screen.height + 100f) return false;
        Vector3 top = cam.WorldToScreenPoint(world + cam.transform.up * radius);
        float r = Mathf.Max(6f, Mathf.Abs(top.y - c.y));
        p.rt.position = new Vector3(c.x, c.y + r + 6f, 0f);
        return true;
    }
}
