using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

// ============================================================================================
// STATUS ICONS ON THE MAP (2026-12-10) — see ShipStatusIcons for the states, priorities and art.
//
// SYSTEM VIEW — a small icon ABOVE each ship (screen-space, so it is a crisp billboard at any zoom):
//   * placed from ShipMarkers' own drawn items (it runs at 1000, this at 1001, after the camera), so an
//     icon sits exactly over the marker it belongs to: above the class glyph while the hull is small,
//     above the hull itself once the hull is big enough that the marker has faded;
//   * a STACK (ships collapsed into one badge) shows the most important state among its members;
//   * WHEN: your ships show an icon unless they are simply resting (in orbit / holding) with no problem
//     badge; everyone else's only for COMBAT and FTL (so you see a fight, a warp-in, a charge); ANY ship
//     shows it while it is selected or under the cursor;
//   * badges (up to two, ShipStatusIcons) ride on the icon's right edge.
//
// GALAXY VIEW — the hulls and markers are hidden at galaxy zoom (MapTierVisibility), so fleets had no
// presence there at all. Each owner's visible ships in a system become ONE fleet marker beside that
// system's star (owner-coloured class glyph of its biggest ship + the highest-priority state icon + a
// count), stacked per owner (yours first); ships between the stars cluster on screen where they are.
//
// COST: icons and badges are pooled RawImages on one overlay canvas (no raycasts); textures are cached
// in ShipStatusIcons; states are re-evaluated at most 4x a second per ship; the galaxy grouping runs at
// 4 Hz into pooled lists; per frame it only projects and moves what it already has. No allocation per
// frame once the pools have grown.
// ============================================================================================
[DefaultExecutionOrder(1001)]   // after ShipMarkers (1000), which runs after the camera and the hulls
public class ShipStatusBillboards : MonoBehaviour
{
    public static ShipStatusBillboards Instance;

    /// Master switch (e.g. for a settings toggle), and "show every ship's icon, resting ones too".
    public static bool Enabled = true;
    public static bool ShowResting = false;

    /// Primary icon and badge sizes in canvas units (x the integer UI scale ShipMarkers uses).
    const float IconPx = 16f, BadgePx = 9f, GalaxyIconPx = 18f, GalaxyGlyphPx = 14f;

    class Slot
    {
        public RectTransform rt;
        public RawImage icon, badge0, badge1, glyph;
        public TMP_Text count;
        public ShipState s, b0, b1;
    }

    Canvas canvas;
    CanvasScaler scaler;
    Camera cam;
    readonly List<Slot> pool = new List<Slot>();
    int used;

    public static void Create()
    {
        if (Instance != null) return;
        new GameObject("ShipStatusBillboards").AddComponent<ShipStatusBillboards>();
    }

    void Awake()
    {
        Instance = this;
        // Just above the ship markers (47): an icon is never buried under the glyph it labels.
        canvas = UIFactory.CreateCanvas("ShipStatusCanvas", 48);
        canvas.transform.SetParent(transform, false);
        var gr = canvas.GetComponent<GraphicRaycaster>();
        if (gr != null) Destroy(gr);   // labels, never targets
        scaler = canvas.GetComponent<CanvasScaler>();
        if (scaler != null) scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
    }

    float Scale => canvas != null ? Mathf.Max(1f, canvas.scaleFactor) : 1f;

    void LateUpdate()
    {
        if (cam == null) cam = Camera.main;
        var um = UnitManager.Instance;
        bool show = Enabled && cam != null && um != null && !GenesisSequence.Running && !GenesisCamera.Active;
        if (canvas.enabled != show) canvas.enabled = show;
        used = 0;
        if (show)
        {
            if (scaler != null)
            {
                float want = Mathf.Max(1, Mathf.RoundToInt(Screen.height / 1080f));
                if (!Mathf.Approximately(scaler.scaleFactor, want)) scaler.scaleFactor = want;
            }
            if (GalaxyLOD.SystemMode) DrawSystemView(um);
            else DrawGalaxyView(um);
        }
        for (int i = used; i < pool.Count; i++)
            if (pool[i].rt.gameObject.activeSelf) pool[i].rt.gameObject.SetActive(false);
    }

    // ---- system view -----------------------------------------------------------------------------

    Unit hoverUnit;

    void DrawSystemView(UnitManager um)
    {
        var sm = ShipMarkers.Instance;
        if (sm == null) return;
        hoverUnit = null;
        if (MapPicker.Owns && MapPicker.UnderCursor(out var hp) && hp.kind == MapPickKind.Unit) hoverUnit = hp.unit;

        float k = Scale;
        // 1) every marker item still drawn (small hulls, and stacks)
        for (int i = 0; i < sm.ItemCount; i++)
        {
            sm.GetItem(i, out Unit lead, out List<Unit> members, out Vector2 pos, out float alpha, out CelestialBody _);
            if (lead == null || alpha <= 0.05f) continue;
            ShipState state, b0 = ShipState.None, b1 = ShipState.None;
            bool focus;
            if (members != null && members.Count > 1)
            {
                state = ShipStatusIcons.TopState(members, out bool problem);
                if (problem) b0 = ShipState.NeedsRepair;   // "someone in here needs looking at"
                focus = lead == hoverUnit || AnySelected(members);
                if (!WantsIcon(lead, state, b0, ShipState.None, focus)) continue;
            }
            else
            {
                var st = ShipStatusIcons.Evaluate(lead);
                state = st.state; b0 = st.badge0; b1 = st.badge1;
                focus = lead == hoverUnit || UnitSelection.IsSelected(lead);
                if (!WantsIcon(lead, state, b0, b1, focus)) continue;
            }
            // Above the 18-unit class glyph (ShipMarkers draws it 9 units either side of pos).
            Place(new Vector2(pos.x, pos.y + (9f + 2f + IconPx * 0.5f) * k), state, b0, b1, IconPx);
        }

        // 2) hulls big enough that their marker has faded: the icon sits above the hull itself
        for (int i = 0; i < sm.HullCount; i++)
        {
            sm.GetHull(i, out Unit u, out Vector2 pos, out float hullPx, out float alpha, out bool inStack);
            if (u == null || inStack || alpha > 0.05f) continue;
            var st = ShipStatusIcons.Evaluate(u);
            bool focus = u == hoverUnit || UnitSelection.IsSelected(u);
            if (!WantsIcon(u, st.state, st.badge0, st.badge1, focus)) continue;
            float lift = Mathf.Min(hullPx * 0.55f, Screen.height * 0.25f) + (4f + IconPx * 0.5f) * k;
            Place(new Vector2(pos.x, pos.y + lift), st.state, st.badge0, st.badge1, IconPx);
        }
    }

    static bool AnySelected(List<Unit> members)
    {
        for (int i = 0; i < members.Count; i++) if (UnitSelection.IsSelected(members[i])) return true;
        return false;
    }

    /// The billboard rule (see the header).
    static bool WantsIcon(Unit u, ShipState s, ShipState b0, ShipState b1, bool focus)
    {
        if (s == ShipState.None) return false;
        if (focus || ShowResting) return true;
        var cat = ShipStatusIcons.CategoryOf(s);
        bool station = u.Info != null && u.Info.isStation;
        if (u.owner != FactionManager.Player)
            return cat == ShipStateCategory.Combat || (cat == ShipStateCategory.Movement && s != ShipState.Travelling);
        if (station) return cat == ShipStateCategory.Combat || cat == ShipStateCategory.Problem
                            || ShipStatusIcons.IsProblemBadge(b0) || ShipStatusIcons.IsProblemBadge(b1);
        if (!ShipStatusIcons.IsResting(s)) return true;
        return ShipStatusIcons.IsProblemBadge(b0) || ShipStatusIcons.IsProblemBadge(b1);
    }

    // ---- galaxy view -----------------------------------------------------------------------------

    class Group
    {
        public StarSystemData sys;   // null = between the stars
        public Faction owner;
        public readonly List<Unit> ships = new List<Unit>();
        public Vector3 world;        // a clustered group's centre (between the stars)
        public Vector2 screen;       // ...and where that centre was on screen at the regroup
        public int ownerSlot;       // stacking order beside a star
        public ShipState state;
        public bool problem;
        public Unit lead;
    }

    readonly List<Group> groups = new List<Group>();
    readonly List<Group> groupPool = new List<Group>();
    // One lookup per ship rather than a walk of every group (hundreds of fleets in a late game).
    readonly Dictionary<(StarSystemData, Faction), Group> bySystem = new Dictionary<(StarSystemData, Faction), Group>();
    float nextRegroup;

    void DrawGalaxyView(UnitManager um)
    {
        if (Time.unscaledTime >= nextRegroup) { nextRegroup = Time.unscaledTime + 0.25f; Regroup(um); }
        float k = Scale;
        for (int g = 0; g < groups.Count; g++)
        {
            var gr = groups[g];
            Vector3 w = gr.sys != null ? (gr.sys.pivot != null ? gr.sys.pivot.position : gr.sys.galaxyPosition) : gr.world;
            Vector3 sp = cam.WorldToScreenPoint(w);
            if (sp.z <= 0f || sp.x < -40f || sp.y < -40f || sp.x > Screen.width + 40f || sp.y > Screen.height + 40f) continue;
            Vector2 at = new Vector2(sp.x, sp.y);
            // Beside the star (lower right, clear of its name plate above), one row per owner.
            if (gr.sys != null) at += new Vector2(16f * k, (-14f - gr.ownerSlot * (GalaxyIconPx + 3f)) * k);
            // the owner's class glyph to the left, the count to the right
            Place(at, gr.state, gr.problem ? ShipState.NeedsRepair : ShipState.None, ShipState.None, GalaxyIconPx,
                  ShipGlyphs.For(gr.lead), FactionManager.OwnerColor(gr.owner), gr.ships.Count);
        }
    }

    void Regroup(UnitManager um)
    {
        for (int i = 0; i < groups.Count; i++) { groups[i].ships.Clear(); groupPool.Add(groups[i]); }
        groups.Clear();
        bySystem.Clear();
        float clusterPx = 28f * Scale;

        var units = um.Units;   // indexed, not foreach: an IReadOnlyList's enumerator is boxed (4 Hz garbage)
        for (int ui = 0; ui < units.Count; ui++)
        {
            var u = units[ui];
            if (u == null || u.IsDestroyed || !VisibilityService.ShownToPlayer(u)) continue;
            var sys = ShipRoster.SystemOf(u);
            Group g = null;
            if (sys != null)
            {
                bySystem.TryGetValue((sys, u.owner), out g);
            }
            else
            {
                // Between the stars: join an open-space group of the same owner close on screen.
                Vector3 p = um.UnitPos(u);
                Vector2 sp = cam.WorldToScreenPoint(p);
                for (int i = 0; i < groups.Count && g == null; i++)
                {
                    var o = groups[i];
                    if (o.sys != null || o.owner != u.owner) continue;
                    if ((o.screen - sp).sqrMagnitude <= clusterPx * clusterPx) g = o;
                }
                if (g != null)
                {
                    g.world = Vector3.Lerp(g.world, p, 1f / (g.ships.Count + 1));
                    g.screen = cam.WorldToScreenPoint(g.world);
                }
                else { g = NewGroup(null, u.owner); g.world = p; g.screen = sp; }
            }
            if (g == null) g = NewGroup(sys, u.owner);
            g.ships.Add(u);
        }

        // Per system: player first, then by faction id — the stacking order beside the star.
        for (int i = 0; i < groups.Count; i++)
        {
            var g = groups[i];
            g.state = ShipStatusIcons.TopState(g.ships, out g.problem);
            g.lead = g.ships[0];
            for (int j = 1; j < g.ships.Count; j++)
                if (g.ships[j].Info != null && (g.lead.Info == null || g.ships[j].Info.buildPower > g.lead.Info.buildPower)) g.lead = g.ships[j];
            if (g.sys == null) continue;
            int slot = 0;
            for (int j = 0; j < groups.Count; j++)
                if (j != i && groups[j].sys == g.sys && OwnerRank(groups[j].owner) < OwnerRank(g.owner)) slot++;
            g.ownerSlot = slot;
        }
    }

    static int OwnerRank(Faction f) => f == FactionManager.Player ? -1 : (f != null ? f.id : 999);

    Group NewGroup(StarSystemData sys, Faction owner)
    {
        Group g;
        if (groupPool.Count > 0) { g = groupPool[groupPool.Count - 1]; groupPool.RemoveAt(groupPool.Count - 1); }
        else g = new Group();
        g.sys = sys; g.owner = owner; g.ownerSlot = 0; g.ships.Clear();
        groups.Add(g);
        if (sys != null) bySystem[(sys, owner)] = g;
        return g;
    }

    // ---- the pooled icon ---------------------------------------------------------------------------

    /// One pooled icon at a screen point. `glyph` / `count` are the galaxy fleet marker's extras (an owner-
    /// coloured class glyph on the left, a ship count on the right); a system-view icon passes neither.
    void Place(Vector2 screen, ShipState s, ShipState b0, ShipState b1, float size,
               Texture2D glyph = null, Color glyphCol = default, int count = 0)
    {
        var slot = used < pool.Count ? pool[used] : NewSlot();
        used++;
        if (!slot.rt.gameObject.activeSelf) slot.rt.gameObject.SetActive(true);
        slot.rt.position = new Vector3(Mathf.Round(screen.x), Mathf.Round(screen.y), 0f);
        if (!Mathf.Approximately(slot.icon.rectTransform.sizeDelta.x, size))
        {
            slot.icon.rectTransform.sizeDelta = new Vector2(size, size);
            float h = size * 0.5f;
            slot.badge0.rectTransform.anchoredPosition = new Vector2(h + 1f, h - BadgePx * 0.5f + 1f);
            slot.badge1.rectTransform.anchoredPosition = new Vector2(h + 1f, -h + BadgePx * 0.5f - 1f);
            slot.glyph.rectTransform.anchoredPosition = new Vector2(-h - GalaxyGlyphPx * 0.5f - 2f, 0f);
            slot.count.rectTransform.anchoredPosition = new Vector2(h + BadgePx + 3f, 0f);
        }
        if (slot.s != s) { slot.s = s; slot.icon.texture = ShipStatusIcons.Icon(s); slot.icon.enabled = s != ShipState.None; }
        if (slot.b0 != b0) { slot.b0 = b0; slot.badge0.texture = ShipStatusIcons.BadgeIcon(b0); slot.badge0.enabled = b0 != ShipState.None; }
        if (slot.b1 != b1) { slot.b1 = b1; slot.badge1.texture = ShipStatusIcons.BadgeIcon(b1); slot.badge1.enabled = b1 != ShipState.None; }
        if (slot.glyph.texture != glyph) slot.glyph.texture = glyph;
        if (glyph != null && slot.glyph.color != glyphCol) slot.glyph.color = glyphCol;
        if (slot.glyph.enabled != (glyph != null)) slot.glyph.enabled = glyph != null;
        SetCount(slot, count);
    }

    // Counts as text without a per-frame string: cached strings for small counts.
    static readonly string[] countText = new string[100];
    static string CountText(int n)
    {
        if (n < 0 || n >= countText.Length) return n.ToString();
        return countText[n] ?? (countText[n] = n.ToString());
    }

    static void SetCount(Slot slot, int n)
    {
        bool on = n > 1;
        if (slot.count.gameObject.activeSelf != on) slot.count.gameObject.SetActive(on);
        if (!on) return;
        string t = CountText(n);
        if (!ReferenceEquals(slot.count.text, t) && slot.count.text != t) slot.count.text = t;
    }

    Slot NewSlot()
    {
        var s = new Slot();
        var go = UIFactory.NewUI(canvas.transform, "ShipStatus");
        s.rt = go.GetComponent<RectTransform>();
        s.rt.anchorMin = s.rt.anchorMax = Vector2.zero;
        s.rt.pivot = new Vector2(0.5f, 0.5f);
        s.rt.sizeDelta = Vector2.zero;
        s.icon = Img(go.transform, "State", IconPx);
        s.badge0 = Img(go.transform, "Badge0", BadgePx);
        s.badge1 = Img(go.transform, "Badge1", BadgePx);
        s.glyph = Img(go.transform, "Glyph", GalaxyGlyphPx);
        s.glyph.texture = null;
        s.count = UIFactory.Text(go.transform, "", 10, Color.white, TextAlignmentOptions.Left);
        s.count.raycastTarget = false;
        s.count.fontStyle = FontStyles.Bold;
        s.count.textWrappingMode = TextWrappingModes.NoWrap;
        s.count.overflowMode = TextOverflowModes.Overflow;
        var crt = s.count.rectTransform;
        crt.anchorMin = crt.anchorMax = new Vector2(0.5f, 0.5f);
        crt.pivot = new Vector2(0f, 0.5f);
        crt.sizeDelta = new Vector2(24f, 12f);
        s.count.gameObject.SetActive(false);
        s.s = s.b0 = s.b1 = ShipState.None;
        // force the first Place to lay the children out
        s.icon.rectTransform.sizeDelta = Vector2.zero;
        pool.Add(s);
        return s;
    }

    static RawImage Img(Transform parent, string name, float size)
    {
        var go = UIFactory.NewUI(parent, name);
        if (go.GetComponent<CanvasRenderer>() == null) go.AddComponent<CanvasRenderer>();
        var img = go.AddComponent<RawImage>();
        img.raycastTarget = false;
        var rt = img.rectTransform;
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(size, size);
        img.enabled = false;
        return img;
    }
}
