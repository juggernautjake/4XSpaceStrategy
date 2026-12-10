using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

// ============================================================================================
// HYPERLANE ROUTE UI (2026-12-10) — the "?" on uncharted lanes, lane tooltips, and the route-research panel
//
// Screen space, on its own canvas (like SurveyShipBars), created by CoreSystemsTicker (Ensure).
//   MARKERS  at galaxy zoom, one at the middle of every lane the player can see (Hyperlanes.PlayerState):
//            UNCHARTED "?" (pale blue), RESEARCHING its percent (amber), CHARTED a small dot. Hover = a live
//            tooltip with the lane's state, length, cost / progress / ETA. Click = a menu: "Research route"
//            on an uncharted lane; "work on this first" / "cancel" on one being researched.
//   PANEL    "HYPERLANE ROUTES" under the HUD's Research button while any route project is queued: one row
//            per project — "Chart route: A – B", a bar, percent and ETA, ships waiting, Top / X buttons.
//            Rows are rebuilt only when RouteResearch.Version changes; bars and numbers refresh twice a second.
// Pooled; nothing is allocated per frame (strings only when a shown number changes).
// Does NOT touch ResearchWindow (another window owns research proper).
// ============================================================================================
public class HyperlaneRouteUI : MonoBehaviour
{
    static HyperlaneRouteUI instance;

    static readonly Color UnchartedCol = new Color(0.62f, 0.76f, 1f, 1f);
    static readonly Color ResearchCol = new Color(1f, 0.76f, 0.36f, 1f);
    static readonly Color ChartedCol = new Color(0.56f, 0.72f, 1f, 0.7f);
    static readonly Color MarkerBg = new Color(0.03f, 0.05f, 0.09f, 0.85f);

    class Marker
    {
        public RectTransform rt;
        public Image bg;
        public TMP_Text label;
        public int lane = -1;
        public int shownState = -1, shownPct = -1;
    }

    class Row
    {
        public int key;
        public RectTransform fill;
        public TMP_Text info;
        public int shownPct = -1;
    }

    Canvas canvas;
    Camera cam;
    readonly List<Marker> markers = new List<Marker>();
    readonly List<int> visible = new List<int>();
    int builtLanes = -1;

    RectTransform panel, rowsHolder;
    TMP_Text header;
    readonly List<Row> rows = new List<Row>();
    int builtRows = -1;
    float nextRefresh;

    public static void Ensure()
    {
        if (instance != null) return;
        var go = new GameObject("HyperlaneRouteUI");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<HyperlaneRouteUI>();
    }

    void Awake()
    {
        canvas = UIFactory.CreateCanvas("HyperlaneRouteCanvas", 43);   // under SurveyShipBars (44) and nameplates (45)
        canvas.transform.SetParent(transform, false);
        BuildPanel();
    }

    // ---- Markers -------------------------------------------------------------------------------------

    Marker MakeMarker()
    {
        var m = new Marker();
        m.bg = UIFactory.Panel(canvas.transform, "LaneMarker", MarkerBg);
        m.rt = m.bg.rectTransform;
        m.rt.pivot = new Vector2(0.5f, 0.5f);
        m.rt.sizeDelta = new Vector2(18f, 18f);
        m.label = UIFactory.Text(m.rt, "?", 13, UnchartedCol, TextAlignmentOptions.Center);
        m.label.fontStyle = FontStyles.Bold;
        m.label.textWrappingMode = TextWrappingModes.NoWrap;
        UIFactory.Stretch(m.label.rectTransform);
        var tip = m.bg.gameObject.AddComponent<LiveHoverTip>();
        tip.text = () => Tooltip(m.lane);
        tip.onClick = () => Click(m.lane);
        m.rt.gameObject.SetActive(false);
        markers.Add(m);
        return m;
    }

    void LateUpdate()
    {
        if (cam == null || !cam.isActiveAndEnabled) cam = Camera.main;
        bool galaxy = SystemContext.Galaxy != null && cam != null && !GenesisSequence.Running && !GenesisCamera.Active;
        bool showMarkers = galaxy && !GalaxyLOD.SystemMode && FtlRules.PlayerOwns(FtlMethod.Hyperlane);

        int used = 0;
        if (showMarkers)
        {
            if (builtLanes != Hyperlanes.Version) RebuildVisible();
            for (int i = 0; i < visible.Count; i++)
            {
                int lane = visible[i];
                if (lane >= Hyperlanes.Count) continue;
                Vector3 mid = Hyperlanes.Curve(lane, 0.5f);   // the middle of the drawn (curved) lane
                Vector3 c = cam.WorldToScreenPoint(mid);
                if (c.z <= 0f || c.x < -20f || c.x > Screen.width + 20f || c.y < -20f || c.y > Screen.height + 20f) continue;
                var m = used < markers.Count ? markers[used] : MakeMarker();
                used++;
                m.lane = lane;
                Style(m, Hyperlanes.PlayerState(lane), lane);
                m.rt.position = new Vector3(Mathf.Round(c.x), Mathf.Round(c.y), 0f);
                if (!m.rt.gameObject.activeSelf) m.rt.gameObject.SetActive(true);
            }
        }
        for (int i = used; i < markers.Count; i++)
            if (markers[i].rt.gameObject.activeSelf) { markers[i].rt.gameObject.SetActive(false); markers[i].lane = -1; }

        UpdatePanel(galaxy);
    }

    void RebuildVisible()
    {
        builtLanes = Hyperlanes.Version;
        visible.Clear();
        int n = Hyperlanes.Count;
        for (int i = 0; i < n; i++) if (Hyperlanes.PlayerState(i) != Hyperlanes.LaneState.Hidden) visible.Add(i);
    }

    static void Style(Marker m, Hyperlanes.LaneState st, int lane)
    {
        int s = (int)st;
        if (s != m.shownState)
        {
            m.shownState = s;
            m.shownPct = -1;
            switch (st)
            {
                case Hyperlanes.LaneState.Uncharted:
                    m.rt.sizeDelta = new Vector2(18f, 18f);
                    m.bg.color = MarkerBg;
                    m.label.color = UnchartedCol;
                    m.label.text = "?";
                    break;
                case Hyperlanes.LaneState.Researching:
                    m.rt.sizeDelta = new Vector2(36f, 16f);
                    m.bg.color = MarkerBg;
                    m.label.color = ResearchCol;
                    m.label.fontSize = 11;
                    break;
                default:
                    m.rt.sizeDelta = new Vector2(8f, 8f);
                    m.bg.color = ChartedCol;
                    m.label.text = "";
                    break;
            }
            if (st != Hyperlanes.LaneState.Researching) m.label.fontSize = 13;
        }
        if (st == Hyperlanes.LaneState.Researching)
        {
            int pct = Mathf.FloorToInt(Mathf.Max(0f, RouteResearch.Progress01(Hyperlanes.KeyOf(lane))) * 100f);
            if (pct != m.shownPct) { m.shownPct = pct; m.label.text = pct + "%"; }
        }
    }

    // ---- Tooltip and click ------------------------------------------------------------------------

    static string Tooltip(int lane)
    {
        if (lane < 0 || lane >= Hyperlanes.Count) return null;
        var l = Hyperlanes.Get(lane);
        int key = Hyperlanes.KeyOf(lane);
        string head = $"<b>Hyperlane {Hyperlanes.LaneName(lane)}</b>\n<color=#9FB4C8>{l.length:N0} units</color>\n";
        switch (Hyperlanes.PlayerState(lane))
        {
            case Hyperlanes.LaneState.Charted:
                return head + $"<color=#8FB8FF>CHARTED</color> — ships with a Hyper Drive travel it at {DesignBalance.Current.laneSpeed:0} units/day.";
            case Hyperlanes.LaneState.Researching:
            {
                int q = RouteResearch.QueueIndex(key);
                var p = q >= 0 ? RouteResearch.Projects[q] : null;
                int waiting = RouteResearch.WaitingShips(key);
                return head + $"<color=#FFC25C>RESEARCHING</color> — {RouteResearch.Progress01(key) * 100f:0}%" +
                       (p != null ? $" ({p.progress:0} / {p.cost:0} RP)" : "") +
                       $", about {GameCalendar.Duration(RouteResearch.EtaDays(key))}" +
                       (q == 0 ? " (being charted now)" : $" (#{q + 1} in the route queue)") +
                       (waiting > 0 ? $"\n{waiting} ship{(waiting == 1 ? "" : "s")} waiting to use it." : "") +
                       "\n<color=#9FB4C8>Click: work on it first, or cancel.</color>";
            }
            case Hyperlanes.LaneState.Uncharted:
                return head + "<color=#9FC0FF>UNCHARTED</color> — can't be travelled until charted.\n" +
                       $"Click to research the route: {RouteResearch.CostOf(lane):0} RP, about {GameCalendar.Duration(EtaForNew(lane))}." +
                       "\n<color=#9FB4C8>Or scan either system with a ship carrying Survey Scopes (faster). Sublight always works, slowly.</color>";
        }
        return null;
    }

    static float EtaForNew(int lane)
    {
        float left = RouteResearch.CostOf(lane);
        var ps = RouteResearch.Projects;
        for (int i = 0; i < ps.Count; i++) left += Mathf.Max(0f, ps[i].cost - ps[i].progress);
        return left / Mathf.Max(0.01f, RouteResearch.RatePerDay());
    }

    static void Click(int lane)
    {
        var cm = ContextMenu.Instance;
        if (lane < 0 || lane >= Hyperlanes.Count || cm == null) return;
        TooltipManager.HideIfAlive();
        int key = Hyperlanes.KeyOf(lane);
        string name = Hyperlanes.LaneName(lane);
        var opts = new List<ContextMenu.Option>();
        switch (Hyperlanes.PlayerState(lane))
        {
            case Hyperlanes.LaneState.Uncharted:
                opts.Add(new ContextMenu.Option($"{ResourceIcons.Tag(ResourceKind.Research)}Research route: {name} — {RouteResearch.CostOf(lane):0} RP, about {GameCalendar.Duration(EtaForNew(lane))}",
                    () => RouteResearch.Start(lane, true)));
                break;
            case Hyperlanes.LaneState.Researching:
                opts.Add(new ContextMenu.Option($"<color=#FFC25C>Charting {name}: {RouteResearch.Progress01(key) * 100f:0}%, about {GameCalendar.Duration(RouteResearch.EtaDays(key))}</color>", () => { }, false));
                if (RouteResearch.QueueIndex(key) > 0) opts.Add(new ContextMenu.Option("Work on this route first", () => RouteResearch.Prioritise(key)));
                opts.Add(new ContextMenu.Option("Cancel route research", () => RouteResearch.Cancel(key)));
                break;
            case Hyperlanes.LaneState.Charted:
                opts.Add(new ContextMenu.Option($"<color=#8FB8FF>Charted: {name}</color>", () => { }, false));
                break;
            default:
                return;
        }
        opts.Add(new ContextMenu.Option("Close", () => { }));
        cm.Show(Input.mousePosition, opts);
    }

    // ---- Route panel ------------------------------------------------------------------------------

    void BuildPanel()
    {
        var bg = UIFactory.Panel(canvas.transform, "RoutePanel", UITheme.PanelBg);
        panel = bg.rectTransform;
        // Under the HUD bar's Research button (third from the left).
        panel.anchorMin = panel.anchorMax = new Vector2(0f, 1f);
        panel.pivot = new Vector2(0f, 1f);
        panel.anchoredPosition = new Vector2(150f, -46f);
        panel.sizeDelta = new Vector2(310f, 30f);

        header = UIFactory.Text(panel, "HYPERLANE ROUTES", UITheme.SmallSize, UITheme.Accent, TextAlignmentOptions.Left);
        header.fontStyle = FontStyles.Bold;
        header.textWrappingMode = TextWrappingModes.NoWrap;
        var hrt = header.rectTransform;
        hrt.anchorMin = new Vector2(0f, 1f); hrt.anchorMax = new Vector2(1f, 1f); hrt.pivot = new Vector2(0f, 1f);
        hrt.offsetMin = new Vector2(8f, -22f); hrt.offsetMax = new Vector2(-8f, -4f);
        var htip = header.gameObject.AddComponent<LiveHoverTip>();
        header.raycastTarget = true;
        htip.text = () => $"Route research charts hyperlanes so ships with a Hyper Drive can use them. The front project draws {RouteResearch.Share * 100f:0}% of your research income (Physics first) plus {RouteResearch.FloorPerDay:0.##} RP/day of navigators' work: {RouteResearch.RatePerDay():0.##} RP/day now. Normal research carries on beside it. A science ship scanning a system charts its lanes faster.";

        var holder = UIFactory.NewUI(panel, "Rows");
        rowsHolder = holder.GetComponent<RectTransform>();
        rowsHolder.anchorMin = new Vector2(0f, 1f); rowsHolder.anchorMax = new Vector2(1f, 1f); rowsHolder.pivot = new Vector2(0.5f, 1f);
        rowsHolder.offsetMin = new Vector2(6f, -26f); rowsHolder.offsetMax = new Vector2(-6f, -26f);
        panel.gameObject.SetActive(false);
    }

    const float RowH = 40f;
    const int MaxRows = 6;

    void UpdatePanel(bool galaxy)
    {
        var ps = RouteResearch.Projects;
        bool show = galaxy && ps.Count > 0;
        if (panel.gameObject.activeSelf != show) panel.gameObject.SetActive(show);
        if (!show) return;
        if (builtRows != RouteResearch.Version) RebuildRows();
        if (Time.unscaledTime < nextRefresh) return;
        nextRefresh = Time.unscaledTime + 0.5f;
        float rate = RouteResearch.RatePerDay();
        header.text = $"HYPERLANE ROUTES <color=#9FB4C8>· {rate:0.##} RP/day</color>";
        for (int i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            float p = Mathf.Max(0f, RouteResearch.Progress01(r.key));
            r.fill.anchorMax = new Vector2(p, 1f);
            int pct = Mathf.FloorToInt(p * 100f);
            // ETA text in days changes slowly; percent is the trigger, plus the front row every refresh.
            if (pct != r.shownPct || i == 0)
            {
                r.shownPct = pct;
                int waiting = RouteResearch.WaitingShips(r.key);
                r.info.text = $"{pct}% · {GameCalendar.Duration(RouteResearch.EtaDays(r.key))}" + (waiting > 0 ? $" · {waiting} waiting" : "") + (i == 0 ? "" : " · queued");
            }
        }
    }

    void RebuildRows()
    {
        builtRows = RouteResearch.Version;
        for (int i = rowsHolder.childCount - 1; i >= 0; i--) Destroy(rowsHolder.GetChild(i).gameObject);
        rows.Clear();
        var ps = RouteResearch.Projects;
        int n = Mathf.Min(ps.Count, MaxRows);
        for (int i = 0; i < n; i++) rows.Add(MakeRow(ps[i].key, i));
        float extra = 0f;
        if (ps.Count > MaxRows)
        {
            var more = UIFactory.Text(rowsHolder, $"+{ps.Count - MaxRows} more queued", UITheme.SmallSize, UITheme.SubText, TextAlignmentOptions.Left);
            var mrt = more.rectTransform;
            mrt.anchorMin = new Vector2(0f, 1f); mrt.anchorMax = new Vector2(1f, 1f); mrt.pivot = new Vector2(0f, 1f);
            mrt.offsetMin = new Vector2(2f, -(n * RowH) - 18f); mrt.offsetMax = new Vector2(0f, -(n * RowH));
            extra = 18f;
        }
        panel.sizeDelta = new Vector2(310f, 30f + n * RowH + extra + 4f);
        nextRefresh = 0f;
    }

    Row MakeRow(int key, int index)
    {
        var r = new Row { key = key };
        var bg = UIFactory.Panel(rowsHolder, "RouteRow", UITheme.RowBg);
        var rt = bg.rectTransform;
        rt.anchorMin = new Vector2(0f, 1f); rt.anchorMax = new Vector2(1f, 1f); rt.pivot = new Vector2(0.5f, 1f);
        rt.offsetMin = new Vector2(0f, -(index * RowH) - (RowH - 4f)); rt.offsetMax = new Vector2(0f, -(index * RowH));

        int lane = Hyperlanes.IndexOfKey(key);
        var title = UIFactory.Text(rt, $"Chart route: {Hyperlanes.LaneName(lane)}", UITheme.SmallSize, index == 0 ? ResearchCol : UITheme.Text, TextAlignmentOptions.Left);
        title.textWrappingMode = TextWrappingModes.NoWrap;
        title.overflowMode = TextOverflowModes.Ellipsis;
        var trt = title.rectTransform;
        trt.anchorMin = new Vector2(0f, 1f); trt.anchorMax = new Vector2(1f, 1f); trt.pivot = new Vector2(0f, 1f);
        trt.offsetMin = new Vector2(6f, -17f); trt.offsetMax = new Vector2(-58f, -2f);

        r.info = UIFactory.Text(rt, "", 11, UITheme.SubText, TextAlignmentOptions.Left);
        r.info.textWrappingMode = TextWrappingModes.NoWrap;
        var irt = r.info.rectTransform;
        irt.anchorMin = new Vector2(0f, 1f); irt.anchorMax = new Vector2(1f, 1f); irt.pivot = new Vector2(0f, 1f);
        irt.offsetMin = new Vector2(6f, -30f); irt.offsetMax = new Vector2(-58f, -17f);

        var track = UIFactory.Panel(rt, "Track", UITheme.TrackBg);
        track.raycastTarget = false;
        var krt = track.rectTransform;
        krt.anchorMin = new Vector2(0f, 0f); krt.anchorMax = new Vector2(1f, 0f); krt.pivot = new Vector2(0.5f, 0f);
        krt.offsetMin = new Vector2(6f, 3f); krt.offsetMax = new Vector2(-58f, 7f);
        var fill = UIFactory.Panel(track.transform, "Fill", ResearchCol);
        fill.raycastTarget = false;
        r.fill = fill.rectTransform;
        r.fill.anchorMin = Vector2.zero; r.fill.anchorMax = new Vector2(0f, 1f);
        r.fill.offsetMin = Vector2.zero; r.fill.offsetMax = Vector2.zero;

        if (index > 0) SmallButton(rt, "Top", -28f, () => RouteResearch.Prioritise(key), "Work on this route first.");
        SmallButton(rt, "X", -4f, () => RouteResearch.Cancel(key), "Cancel this route project (points already spent on it are not refunded).");
        return r;
    }

    static void SmallButton(RectTransform parent, string label, float right, System.Action onClick, string tip)
    {
        var b = UIFactory.Button(parent, label, onClick, 22f);
        var brt = b.GetComponent<RectTransform>();
        brt.anchorMin = brt.anchorMax = new Vector2(1f, 0.5f);
        brt.pivot = new Vector2(1f, 0.5f);
        brt.sizeDelta = new Vector2(label.Length > 1 ? 30f : 22f, 22f);
        brt.anchoredPosition = new Vector2(right, 0f);
        var t = b.GetComponentInChildren<TMP_Text>();
        if (t != null) t.fontSize = UITheme.SmallSize;
        UIFactory.Tooltip(b.gameObject, tip);
    }
}
