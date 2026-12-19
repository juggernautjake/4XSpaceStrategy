using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using TMPro;

// The research window: a RADIAL technology tree on the left, and a side panel on the right with the
// selected technology, the research queue, focus, the Empire Tech card, the Dev Mode panel and the ore
// Codex.
//
// THE TREE (2026-12-09, the owner's sketch): three coloured wedges meet at a central "Starting Tech"
// circle — Engineering (orange) points up, Physics (blue) lower-right, Society (green) lower-left. Every
// visible technology sits in its pool's wedge at a distance set by its DEPTH (the longest prerequisite
// chain under it), so the tree visibly branches outward as it gets more advanced. A technology whose
// prerequisites come from two pools sits ON the line between those two wedges, so both branches reach it.
// Lines join each tech to its prerequisites; techs with none join the centre circle.
//
// It is a pannable (drag) / zoomable (wheel) canvas. Nodes are built once per open and again only when the
// tree's shape or colours change (researched set, reveals, Dev Mode); everything that ticks — availability,
// queue position, progress, "how long at current income" — is refreshed in place four times a second.
public partial class ResearchWindow : MonoBehaviour   // + ResearchWindowSecrets.cs (secret techs, Dev tree view)
{
    public static ResearchWindow Instance;

    GameObject root;
    TMP_Text header;
    RectTransform list;          // the SIDE PANEL's scroll content: every card below builds into it

    // ---- Tree geometry (content-space pixels at zoom 1) ----
    const float SideWidth = 400f;
    const float IconSize = 56f;          // the tech emblem (TechIcons); its state ring sits round it
    const float RingSize = IconSize + 18f;
    const float LabelW = 150f;
    // Arc distance between neighbouring node centres on one ring. Wider than a node so the requirement
    // line under each box has room too.
    const float NodeSpacing = 150f;
    const float RingGap = 150f;          // minimum radial step between depths
    const float FirstRing = 210f;
    const float CenterRadius = 70f;
    const float WedgeHalfDeg = 60f;      // three wedges of 120°
    const float MinZoom = 0.25f, MaxZoom = 1.6f;

    static readonly Color NodeGrey = new Color(0.19f, 0.20f, 0.23f, 1f);
    static readonly Color NodeGreyText = new Color(0.66f, 0.68f, 0.72f, 1f);
    /// MILESTONE techs (Tech.milestone, 2026-12-18: the FTL II-V breakthroughs): a gold double halo, a gold
    /// "MILESTONE" tag over the node and a gold-tinted name.
    static readonly Color MilestoneGold = new Color(1f, 0.82f, 0.30f, 1f);
    const string MilestoneHex = "FFD24A";
    static readonly Color LineIdle = new Color(0.55f, 0.58f, 0.64f, 0.22f);

    ScrollRect treeScroll;
    RectTransform treeViewport, treeContent;
    float treeRadius = 400f;
    readonly List<float> ringRadii = new List<float>();
    bool needsFit;
    float nodeRefreshAt;

    string selectedId;
    string lastClickId; float lastClickTime;

    enum NodeState { None, Locked, Reachable, Available, Queued, Researching, Done, Mystery }

    // One technology placed on the tree, and the bits of its node that change without a rebuild.
    class TreeNode
    {
        public Tech tech;
        public int depth;
        public int slot;            // 0..2 = inside that ResearchPool's wedge; 3..5 = on boundary 0..2
        public float angle;         // degrees, 0 = right, counter-clockwise
        public float desired;       // the angle it would like (mean of its parents), for ordering
        public Vector2 pos;
        public bool done;
        public readonly List<TreeNode> parents = new List<TreeNode>();
        // The node: a holder (scaled on hover, faded when another chain is hovered) carrying the state
        // shape, the progress ring + spinner, the selection ring, the emblem, the queue badge and labels.
        public RectTransform holder;
        public CanvasGroup group;
        public Image glow, shape, progress, spinner, select, icon, badge;
        public TMP_Text badgeText, nameText, req;
        public Image planBadge;               // hollow amber ring + number: its place in the research PLAN
        public TMP_Text planText;
        public int planPos = -1;              // last shown plan position (-1 = not planned)
        public NodeState state = NodeState.None;
        public ResearchOrder order;           // set by RefreshNodes while queued / researching
        public float scale = 1f, scaleTarget = 1f, alphaTarget = 1f;
        public bool iconReady;                // false while TechIcons is still drawing its emblem
        // Secret techs v2 (ResearchWindowSecrets): a "?" node — a secret at Rumour / Fragment. It wears iconTech's
        // emblem (a "?"), shows no links, and can only be selected. minDepth = the ring a parentless secret sits on.
        public bool mystery;
        public Tech iconTech;
        public int minDepth = 1;
    }

    // A prerequisite link (src null = from the Starting Tech circle): a thin line, and over it a
    // streak texture that FLOWS toward the child (material UV offset — no mesh work per frame).
    class Link
    {
        public TreeNode src, dst;
        public Image line;
        public RawImage flow;
        public Color idle, flowCol;
        public bool flowing;                  // the frontier: prerequisite researched, child not yet
    }
    readonly List<Link> links = new List<Link>();

    // Layers rebuilt with the tree, and the per-frame animation state.
    RectTransform backLayer, orbitLayer, orbitLayer2, glowPulseLayer, glowStillLayer, nodeLayer, fxLayer;
    CanvasGroup glowPulseGroup, glowStillGroup;
    RawImage starsFar, starsNear;
    Image spotlight;
    Vector2 mouseSmooth, spotPos;
    static Material flowMat, hotMat, starFarMat, starNearMat;
    readonly List<TreeNode> scaling = new List<TreeNode>();
    readonly List<TreeNode> activeNodes = new List<TreeNode>();
    readonly List<TreeNode> waitingIcons = new List<TreeNode>();
    readonly HashSet<TreeNode> chain = new HashSet<TreeNode>();
    readonly HashSet<TreeNode> kids = new HashSet<TreeNode>();
    bool dimAnimating;
    // Completion bursts: techs researched since the last tree build while the window was open.
    readonly HashSet<string> lastDone = new HashSet<string>();
    bool burstReady;
    class Burst { public Image ring, flash; public float t0; }
    readonly List<Burst> bursts = new List<Burst>();
    // Queue ETAs (seconds of game time = days), simulated from capacity and the project rate 4x/s.
    readonly Dictionary<string, float> etaById = new Dictionary<string, float>();
    readonly List<float> simLeft = new List<float>();
    readonly List<bool> simDone = new List<bool>(), simActive = new List<bool>();
    // The "Researching:" bar over the tree.
    class ActiveRow { public GameObject go; public Image icon, fill; public TMP_Text label; public ResearchOrder order; }
    readonly ActiveRow[] activeRows = new ActiveRow[3];
    TMP_Text activeIdle;
    RectTransform activeBar;
    Vector2 starSize;
    float glowDim = 1f;

    TreeNode hoveredNode;
    // Smooth zoom: the wheel sets a target; Update eases the scale there about the pointer.
    float zoomTarget = -1f;
    Vector2 zoomAnchor;
    // The side panel's signatures, header and live captions refresh ten times a second, not every frame:
    // each check builds strings over every tech, and nothing on them changes faster than that.
    float panelRefreshAt;

    readonly List<TreeNode> nodes = new List<TreeNode>();

    // One project on the queue, bound to its ResearchOrder (not to an index — orders move when dragged).
    class QueueRow
    {
        public ResearchOrder order;
        public RectTransform rt;
        public Image fill;
        public TMP_Text label;
        public TMP_Text pauseLabel;
    }

    // A button whose enabled state and caption depend on live values (points, capacity, affordability).
    // Re-evaluated in place each frame so the list never has to be rebuilt just because RP ticked up.
    class DynamicButton
    {
        public UnityEngine.UI.Button button;
        public TMP_Text label;
        public System.Func<(bool can, string text)> evaluate;
    }

    readonly List<QueueRow> rows = new List<QueueRow>();
    readonly List<DynamicButton> dynamics = new List<DynamicButton>();

    // ---- Research PLAN (2026-12-10; TechManager.Plan) ----
    // One row per planned tech, bound to its id (rows move when dragged). Rebuilt when TechManager.PlanVersion
    // changes; captions refresh in place with the nodes (4x/s).
    class PlanRow { public string id; public RectTransform rt; public TMP_Text label; }
    readonly List<PlanRow> planRows = new List<PlanRow>();
    RectTransform planHolder;
    int lastPlanVersion = -1;
    string planMessage;                 // the last plan action's outcome, shown under the plan for a while
    float planMessageUntil;
    bool showPlanPath, planPanelHovered;
    // The planned path on the tree: one dashed strip (repeating texture, marching via planMat) per step.
    RectTransform planPathLayer;
    readonly List<RawImage> planDashes = new List<RawImage>();
    readonly Dictionary<string, TreeNode> nodeById = new Dictionary<string, TreeNode>();
    int planPathVersion = -1;
    bool planPathShown;
    static Material planMat;
    static Texture2D dashTex;
    readonly List<string> pathPreview = new List<string>();
    readonly float[] planNeed = new float[3];
    static readonly Color PlanAmber = new Color(1f, 0.75f, 0.25f, 1f);
    const string PlanHex = "FFBF40";
    RectTransform queueHolder;
    string lastSig = null, lastQueueSig = null, lastTreeSig = null;

    static Transform buildParent;

    public static void Create(Transform parent)
    {
        if (Instance != null) return;
        buildParent = parent;
        var go = new GameObject("ResearchWindow");
        go.transform.SetParent(parent, false);
        Instance = go.AddComponent<ResearchWindow>();
        Instance.Build(parent);
    }

    void Build(Transform parent)
    {
        var content = UIFactory.Window(parent, "Research — Technology Tree", new Vector2(1500, 880), out root, out _);
        var rt = root.GetComponent<RectTransform>();
        rt.anchoredPosition = Vector2.zero;

        header = UIFactory.Text(content, "", UITheme.HeaderSize, UITheme.Good, TextAlignmentOptions.Left);
        var hrt = header.rectTransform;
        hrt.anchorMin = new Vector2(0, 1); hrt.anchorMax = new Vector2(1, 1);
        hrt.pivot = new Vector2(0.5f, 1); hrt.sizeDelta = new Vector2(0, 24);

        // Side panel: fixed width on the right, its own vertical scroll.
        var side = UIFactory.NewUI(content, "SidePanel").GetComponent<RectTransform>();
        side.anchorMin = new Vector2(1, 0); side.anchorMax = new Vector2(1, 1); side.pivot = new Vector2(1, 1);
        side.offsetMin = new Vector2(-SideWidth, 0); side.offsetMax = new Vector2(0, -30);
        UIFactory.ScrollView(side, out list);

        // The tree takes everything else, so resizing the window grows the tree, not the side panel.
        var area = UIFactory.NewUI(content, "TreeArea").GetComponent<RectTransform>();
        UIFactory.Stretch(area, 0, SideWidth + 10f, 30, 0);
        BuildTreeCanvas(area);

        root.SetActive(false);
    }

    // The pannable canvas. A real ScrollRect does the dragging (with inertia) — and, as a side benefit,
    // UIScroll.PointerOverScroller sees it, so the wheel over the tree zooms the TREE and not the galaxy
    // camera behind the window. The wheel itself is taken by TreeZoom on the viewport before the
    // ScrollRect can turn it into a vertical scroll.
    void BuildTreeCanvas(RectTransform area)
    {
        var bg = UIFactory.Panel(area, "TreeCanvas", new Color(0.02f, 0.03f, 0.06f, 1f));
        UIFactory.Stretch(bg.rectTransform);
        treeScroll = bg.gameObject.AddComponent<ScrollRect>();
        treeScroll.horizontal = true; treeScroll.vertical = true;
        treeScroll.movementType = ScrollRect.MovementType.Unrestricted;   // ClampPan keeps it in reach
        treeScroll.inertia = true; treeScroll.decelerationRate = 0.08f;
        treeScroll.scrollSensitivity = 0f;

        treeViewport = UIFactory.NewUI(bg.transform, "Viewport").GetComponent<RectTransform>();
        UIFactory.Stretch(treeViewport);
        // Invisible but raycastable, so a drag that starts on empty space still reaches the ScrollRect.
        var vpImg = treeViewport.gameObject.AddComponent<Image>();
        vpImg.color = new Color(0f, 0f, 0f, 0f);
        treeViewport.gameObject.AddComponent<RectMask2D>();
        var zoom = treeViewport.gameObject.AddComponent<TreeZoom>();
        zoom.onScroll = OnTreeScroll;

        // Ambient: two starfield layers that drift and parallax with the pan (material UV offsets), and a
        // soft light that follows the pointer. Built under the content, so the tree draws over them.
        EnsureMaterials();
        starsFar = StarLayer(treeViewport, "StarsFar", starFarMat, new Color(0.75f, 0.85f, 1f, 0.45f));
        starsNear = StarLayer(treeViewport, "StarsNear", starNearMat, new Color(1f, 1f, 1f, 0.75f));
        spotlight = UIFactory.Panel(treeViewport, "Spotlight", new Color(0.45f, 0.65f, 1f, 0.07f));
        spotlight.sprite = TechIcons.Glow;
        spotlight.raycastTarget = false;
        spotlight.rectTransform.sizeDelta = new Vector2(560f, 560f);

        treeContent = UIFactory.NewUI(treeViewport, "TreeContent").GetComponent<RectTransform>();
        treeContent.anchorMin = treeContent.anchorMax = new Vector2(0.5f, 0.5f);
        treeContent.pivot = new Vector2(0.5f, 0.5f);
        treeContent.sizeDelta = new Vector2(3000f, 3000f);
        treeContent.anchoredPosition = Vector2.zero;

        treeScroll.viewport = treeViewport;
        treeScroll.content = treeContent;

        // Overlays: siblings AFTER the viewport, so they stay put while the tree moves under them.
        BuildActiveBar(bg.transform);

        var legend = UIFactory.Text(bg.transform,
            "<color=#9FB4C8>Grey hexagon = locked · dim ring = needs points or capacity · <b>glowing</b> = can queue now · " +
            "<color=#8FD0FF>blue disc + number</color> = queued · <color=#FFBF40>hollow amber number</color> = planned · <color=#4DFF6E>filling ring</color> = researching · lit = researched. " +
            "Emblem: frame = tier, diamonds = level in its line, corner badge = what it builds on.</color>",
            UITheme.SmallSize, UITheme.SubText, TextAlignmentOptions.BottomLeft);
        var lrt = legend.rectTransform;
        lrt.anchorMin = new Vector2(0, 0); lrt.anchorMax = new Vector2(1, 0); lrt.pivot = new Vector2(0, 0);
        lrt.sizeDelta = new Vector2(-16f, 34f); lrt.anchoredPosition = new Vector2(8f, 26f);

        var hint = UIFactory.Text(bg.transform,
            "Drag to pan · wheel to zoom · hover to trace a line · click for details · double/right-click to queue (or plan it, with its path, if it can't be queued yet) · Shift+click to plan",
            UITheme.SmallSize, UITheme.SubText, TextAlignmentOptions.BottomLeft);
        var hrt = hint.rectTransform;
        hrt.anchorMin = new Vector2(0, 0); hrt.anchorMax = new Vector2(1, 0); hrt.pivot = new Vector2(0, 0);
        hrt.sizeDelta = new Vector2(-16f, 20f); hrt.anchoredPosition = new Vector2(8f, 6f);

        var recentre = UIFactory.Button(bg.transform, "Recentre", FitTree, 26);
        var rrt = recentre.GetComponent<RectTransform>();
        rrt.anchorMin = rrt.anchorMax = new Vector2(1, 1); rrt.pivot = new Vector2(1, 1);
        rrt.sizeDelta = new Vector2(110f, 26f); rrt.anchoredPosition = new Vector2(-8f, -8f);

        BuildDevOverlay(bg.transform);   // Dev Mode: "Tree as: <race>" and "Secrets: shown" (ResearchWindowSecrets)
    }

    // 2026-12-09 ("Research page does not open upon clicking it"): if the window failed to build, or its
    // root was destroyed, a click used to throw here and nothing opened. Now it rebuilds the window
    // (logging why) and opens it, and a failure while building the tree is logged once in Update rather than
    // thrown every frame.
    public void Toggle()
    {
        // Sandbox Mode (2026-12-18): no research tree — everything is already researched. Every way in (the
        // HUD tip, the laboratory's tab) lands here.
        if (SandboxMode.On)
        {
            if (root != null) root.SetActive(false);
            NotificationManager.Instance?.Push("Sandbox Mode", "There is no research tree in Sandbox Mode: every technology is already researched.", null, NotifKind.Info);
            return;
        }
        if (root == null || header == null || treeContent == null)
        {
            Debug.LogWarning("ResearchWindow: the window was missing or half-built; rebuilding it.");
            if (root != null) Destroy(root);
            root = null;
            var p = buildParent != null ? buildParent : transform.parent;
            try { if (p != null) Build(p); }
            catch (System.Exception e) { Debug.LogException(e); }
            if (root == null) return;
        }
        // Already open but buried under another window (the planet view, the designer…): a click on
        // "Research" means "show me research", so bring it to the front instead of closing it unseen.
        if (root.activeSelf && CoveredByAnotherWindow())
        {
            root.GetComponent<RectTransform>().SetAsLastSibling();
            return;
        }
        bool show = !root.activeSelf;
        root.SetActive(show);
        if (show)
        {
            // Null signatures = rebuild everything on the next Update: the nodes are built once per open.
            lastSig = null; lastQueueSig = null; lastTreeSig = null;
            needsFit = true;
            zoomTarget = -1f;
            hoveredNode = null;
            panelRefreshAt = 0f;
            burstReady = false;      // techs finished while it was shut don't all burst at once
            loggedUpdateError = false;
            root.GetComponent<RectTransform>().SetAsLastSibling();
        }
    }

    /// Is another open UIFactory window (they all carry WindowFit) drawn above this one?
    bool CoveredByAnotherWindow()
    {
        var parentT = root.transform.parent;
        if (parentT == null) return false;
        for (int i = root.transform.GetSiblingIndex() + 1; i < parentT.childCount; i++)
        {
            var sib = parentT.GetChild(i);
            if (sib.gameObject.activeSelf && sib.GetComponent<WindowFit>() != null) return true;
        }
        return false;
    }

    bool loggedUpdateError;

    static bool AncientsUnlocked() => TechManager.AncientsOpen;   // the plan uses the same rule

    // What the TREE's shape and colours depend on. Points, queue and income are absent on purpose: those
    // are refreshed in place (RefreshNodes), so a ticking bank never rebuilds 150 nodes.
    static string TreeSignature()
    {
        var sb = new System.Text.StringBuilder();
        sb.Append(GameMode.DevMode ? 'D' : '-').Append(AncientsUnlocked() ? 'A' : '-')
          .Append(TechManager.RevealedCount).Append('|');
        AppendSecretSignature(sb);   // discovery stages, the Dev "Tree as" race and "show secrets" switch
        foreach (var t in TechDatabase.All) if (TechManager.IsResearched(t.id)) sb.Append(t.id).Append(',');
        return sb.ToString();
    }

    // What the SIDE PANEL's shape depends on. Research points are deliberately absent: they tick constantly,
    // and rebuilding the whole list on every tick is what made the buttons strobe. Point-dependent
    // captions are refreshed in place instead (see dynamics).
    string Signature()
    {
        var sb = new System.Text.StringBuilder();
        // Dev state is part of the SHAPE: the dev card appears and disappears with the mode, and granting
        // the tree changes what its own toggle should read.
        sb.Append(GameMode.DevMode ? 'D' : '-').Append(DevCheats.AllTechGranted ? 'A' : '-').Append('|');
        sb.Append(selectedId).Append('|');
        sb.Append(EmpireTech.Level).Append('|').Append(AncientLore.SchematicsFound).Append('|');
        sb.Append(TechManager.TotalCapacity).Append('|');
        sb.Append(TechManager.RevealedCount).Append('|');
        AppendSecretSignature(sb);
        foreach (ResearchPool rp in System.Enum.GetValues(typeof(ResearchPool)))
            sb.Append(Mathf.RoundToInt(ResearchManager.Focus(rp) * 100f)).Append(',');
        sb.Append('|');
        foreach (var t in TechDatabase.All) if (TechManager.IsResearched(t.id)) sb.Append(t.id).Append(',');
        sb.Append('|');
        foreach (var info in OreDatabase.All())
            sb.Append(ResearchManager.IsDiscovered(info.type) ? '1' : '0')
              .Append(ResearchManager.IsResearched(info.type) ? '1' : '0');
        return sb.ToString();
    }

    static string QueueSig()
    {
        var sb = new System.Text.StringBuilder();
        foreach (var o in TechManager.Queue) sb.Append(o.id).Append(',');
        return sb.ToString();
    }

    void Rebuild()
    {
        rows.Clear();
        dynamics.Clear();
        queueHolder = null;
        planRows.Clear();
        planHolder = null;
        planPanelHovered = false;
        for (int i = list.childCount - 1; i >= 0; i--) Destroy(list.GetChild(i).gameObject);

        BuildDetailCard();
        BuildResearchQueuePanel();
        BuildResearchPlanPanel();
        BuildFocusRow();
        BuildEmpireCard();
        BuildDevPanel();

        UIFactory.WrapText(list, "<b>ORE CODEX</b>", UITheme.SmallSize, UITheme.Accent);
        foreach (var info in OreDatabase.All())
            BuildCard(info);

        lastQueueSig = QueueSig();
    }

    void Update()
    {
        if (root == null || !root.activeSelf) return;
        try { UpdateOpen(); }
        catch (System.Exception e)
        {
            if (!loggedUpdateError) { loggedUpdateError = true; Debug.LogException(e); }
        }
    }

    static readonly ResearchPool[] HeaderPools = { ResearchPool.Physics, ResearchPool.Society, ResearchPool.Engineering };

    void UpdateOpen()
    {
        // A null signature (open, a click, a queue change) is answered this frame; otherwise 10×/second.
        bool forced = lastSig == null || lastTreeSig == null || lastQueueSig == null;
        bool panelDue = forced || Time.unscaledTime >= panelRefreshAt;
        if (panelDue)
        {
            panelRefreshAt = Time.unscaledTime + 0.1f;
            var hb = new System.Text.StringBuilder("Research:");
            foreach (var p in HeaderPools)
                hb.Append($"   {GameHUD.PoolTag(p)} <b>{ResearchManager.PoolPoints(p)}</b> " +
                          $"<size=11><color=#9FB4C8>+{ResearchManager.IncomePerSecond(p):0.0}/day</color></size>");
            string htext = hb.ToString();
            if (header.text != htext) header.text = htext;

            if (!QueueDragHandle.Dragging)
            {
                string tsig = TreeSignature();
                if (tsig != lastTreeSig) { lastTreeSig = tsig; RebuildTree(); }

                string sig = Signature();
                if (sig != lastSig) { lastSig = sig; Rebuild(); }
                else if (QueueSig() != lastQueueSig) BuildQueueRows();
                if (TechManager.PlanVersion != lastPlanVersion) BuildPlanRows();
            }
        }

        if (needsFit) FitTree();
        StepZoom();
        ClampPan();

        if (panelDue)
        {
            // Live captions and enabled states, updated in place — never a rebuild.
            foreach (var d in dynamics)
            {
                var (can, text) = d.evaluate();
                if (d.button != null) d.button.interactable = can;
                if (d.label != null && d.label.text != text) d.label.text = text;
            }

            UpdateQueueRows();
            UpdateActiveBar();
            UpdateDevOverlay();
        }

        Animate();

        // Node states (availability, queue, progress, time at income) four times a second: frequent enough
        // to look live, cheap enough that 150 CanQueue checks never show up in a profile.
        if (Time.unscaledTime >= nodeRefreshAt)
        {
            nodeRefreshAt = Time.unscaledTime + 0.25f;
            RefreshNodes();
            UpdatePlanRows();
            UpdatePlanPath();
        }
    }

    // =====================================================================================================
    // TREE LAYOUT
    //
    // Angles are degrees, 0 = right, counter-clockwise (UI y is up). Wedges: Engineering 30..150 (up),
    // Society 150..270 (lower left), Physics 270..390 (lower right). Boundaries: 0 = Eng/Phys at 30°,
    // 1 = Eng/Soc at 150°, 2 = Soc/Phys at 270°.
    //
    // Ring by ring, outward:
    //   1. depth = 1 + the deepest prerequisite (no visible prerequisite = depth 1, next to the centre);
    //   2. each node wants the circular MEAN angle of its parents (already placed, one ring in) — that is
    //      what makes branches fan out instead of crossing;
    //   3. the ring's radius is the larger of "one RingGap past the last ring" and "wide enough that the
    //      most crowded wedge fits at NodeSpacing apart";
    //   4. boundary nodes sit on their line, spread either side of it in parent order;
    //   5. wedge nodes are sorted by wanted angle and spread with a cluster-merge pass (overlapping runs
    //      are packed and centred on the mean of what their members want), inside the wedge minus the room
    //      the boundary nodes take.
    // =====================================================================================================
    static float WedgeCenterDeg(ResearchPool p) =>
        p == ResearchPool.Engineering ? 90f : p == ResearchPool.Society ? 210f : 330f;

    static float BoundaryDeg(int b) => b == 0 ? 30f : b == 1 ? 150f : 270f;

    // The boundary on a wedge's clockwise (lower-angle) and counter-clockwise (higher-angle) edge.
    static int LowBoundary(ResearchPool p) =>
        p == ResearchPool.Engineering ? 0 : p == ResearchPool.Society ? 1 : 2;
    static int HighBoundary(ResearchPool p) =>
        p == ResearchPool.Engineering ? 1 : p == ResearchPool.Society ? 2 : 0;

    // Pools on either side of a boundary, for its labels.
    static ResearchPool BoundaryLowPool(int b) =>
        b == 0 ? ResearchPool.Physics : b == 1 ? ResearchPool.Engineering : ResearchPool.Society;
    static ResearchPool BoundaryHighPool(int b) =>
        b == 0 ? ResearchPool.Engineering : b == 1 ? ResearchPool.Society : ResearchPool.Physics;

    // How many node-gaps a boundary cluster of `b` nodes pushes a wedge's own nodes in from that edge.
    static float EdgeUnits(int b) => b > 0 ? (b - 1) * 0.5f + 1f : 0.5f;

    void LayoutTree()
    {
        nodes.Clear(); ringRadii.Clear();
        // The Ancients branch stays hidden until you've opened the path — by studying precursor ruins
        // (Xenoarchaeology) or recovering your first schematic in the field. Hidden rare techs stay off
        // the tree until revealed (TechManager.IsVisible), exactly as in the old list.
        bool ancients = AncientsUnlocked();
        var map = new Dictionary<string, TreeNode>();
        foreach (var t in TechDatabase.All)
        {
            // Secret techs v2 / Dev "Tree as": InView replaces TechManager.IsVisible (ResearchWindowSecrets).
            if (!InView(t, out bool mystery)) continue;
            if (t.branch == TechBranch.Ancients && !ancients) continue;
            var n = new TreeNode { tech = t, mystery = mystery, minDepth = SecretRing(t) };
            if (mystery) n.iconTech = MysteryIcon(t);
            nodes.Add(n); map[t.id] = n;
        }
        foreach (var n in nodes)
            if (n.tech.prereqs != null)
                foreach (var p in n.tech.prereqs)
                    if (map.TryGetValue(p, out var pn) && pn != n && !n.parents.Contains(pn)) n.parents.Add(pn);

        var visiting = new HashSet<TreeNode>();
        int maxDepth = 0;
        foreach (var n in nodes) maxDepth = Mathf.Max(maxDepth, DepthOf(n, visiting));
        foreach (var n in nodes) n.slot = SlotOf(n);

        float spanRad = WedgeHalfDeg * 2f * Mathf.Deg2Rad;
        float prevR = 0f;
        var ring = new List<TreeNode>();
        var group = new List<TreeNode>();
        for (int d = 1; d <= maxDepth; d++)
        {
            ring.Clear();
            foreach (var n in nodes) if (n.depth == d) ring.Add(n);
            float minR = d == 1 ? FirstRing : prevR + RingGap;
            if (ring.Count == 0) { ringRadii.Add(minR); prevR = minR; continue; }

            var wedgeCount = new int[3]; var boundCount = new int[3];
            foreach (var n in ring) { if (n.slot < 3) wedgeCount[n.slot]++; else boundCount[n.slot - 3]++; }

            float units = 1f;
            for (int w = 0; w < 3; w++)
            {
                var pool = (ResearchPool)w;
                float u = Mathf.Max(0, wedgeCount[w] - 1) + EdgeUnits(boundCount[LowBoundary(pool)])
                                                          + EdgeUnits(boundCount[HighBoundary(pool)]);
                units = Mathf.Max(units, u);
            }
            float r = Mathf.Max(minR, NodeSpacing * units / spanRad);
            float gapDeg = NodeSpacing / r * Mathf.Rad2Deg;

            for (int b = 0; b < 3; b++)
            {
                float bAng = BoundaryDeg(b);
                group.Clear();
                foreach (var n in ring)
                    if (n.slot == 3 + b) { n.desired = Mathf.DeltaAngle(bAng, ParentMeanDeg(n, bAng)); group.Add(n); }
                group.Sort(CompareDesired);
                for (int i = 0; i < group.Count; i++) group[i].angle = bAng + (i - (group.Count - 1) * 0.5f) * gapDeg;
            }

            for (int w = 0; w < 3; w++)
            {
                var pool = (ResearchPool)w;
                float c = WedgeCenterDeg(pool);
                float lo = c - WedgeHalfDeg + EdgeUnits(boundCount[LowBoundary(pool)]) * gapDeg;
                float hi = c + WedgeHalfDeg - EdgeUnits(boundCount[HighBoundary(pool)]) * gapDeg;
                group.Clear();
                foreach (var n in ring)
                    if (n.slot == w)
                    {
                        // Unwrapped around the wedge centre, so Physics (270..390) never splits at 360.
                        n.desired = Mathf.Clamp(c + Mathf.DeltaAngle(c, ParentMeanDeg(n, c)), lo, hi);
                        group.Add(n);
                    }
                group.Sort(CompareDesired);
                Spread(group, lo, hi, gapDeg);
            }

            foreach (var n in ring)
            {
                float a = n.angle * Mathf.Deg2Rad;
                n.pos = new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r;
            }
            ringRadii.Add(r);
            prevR = r;
        }
        treeRadius = Mathf.Max(400f, prevR);
        // A "?" sits where its prerequisites put it, but must not point at them: no links in, none out.
        foreach (var n in nodes) if (n.mystery) n.parents.Clear();
    }

    static int DepthOf(TreeNode n, HashSet<TreeNode> visiting)
    {
        if (n.depth > 0) return n.depth;
        if (!visiting.Add(n)) return 1;   // a prerequisite cycle would be a data bug; don't recurse forever
        int d = n.parents.Count == 0 ? Mathf.Max(1, n.minDepth) : 1;
        foreach (var p in n.parents) d = Mathf.Max(d, DepthOf(p, visiting) + 1);
        visiting.Remove(n);
        n.depth = d;
        return d;
    }

    // Prerequisites from exactly two pools put a tech on the line between those two wedges (the owner's
    // rule), whatever pool pays for it. Anything else lives in its own pool's wedge.
    static int SlotOf(TreeNode n)
    {
        bool phy = false, soc = false, eng = false;
        foreach (var p in n.parents)
        {
            var pool = p.tech.Pool;
            if (pool == ResearchPool.Physics) phy = true;
            else if (pool == ResearchPool.Society) soc = true;
            else eng = true;
        }
        int count = (phy ? 1 : 0) + (soc ? 1 : 0) + (eng ? 1 : 0);
        if (count == 2)
        {
            if (eng && phy) return 3;
            if (eng && soc) return 4;
            return 5;
        }
        return (int)n.tech.Pool;
    }

    static float ParentMeanDeg(TreeNode n, float fallback)
    {
        float x = 0f, y = 0f;
        foreach (var p in n.parents)
        {
            float a = p.angle * Mathf.Deg2Rad;
            x += Mathf.Cos(a); y += Mathf.Sin(a);
        }
        if (x * x + y * y < 1e-4f) return fallback;
        return Mathf.Atan2(y, x) * Mathf.Rad2Deg;
    }

    // Ties (siblings of one parent, or the whole first ring) fall back to branch order, so a branch's
    // techs stay side by side and its children follow them outward.
    static int CompareDesired(TreeNode a, TreeNode b)
    {
        int c = a.desired.CompareTo(b.desired); if (c != 0) return c;
        c = ((int)a.tech.branch).CompareTo((int)b.tech.branch); if (c != 0) return c;
        c = a.tech.cost.CompareTo(b.tech.cost); if (c != 0) return c;
        return string.CompareOrdinal(a.tech.id, b.tech.id);
    }

    // Place sorted items at least `gap` apart inside [lo, hi], each as close to its `desired` as it can be.
    // Runs of items that would overlap are merged into a cluster packed `gap` apart and centred on the
    // average of what its members want (least squares), merging again whenever clusters collide.
    static void Spread(List<TreeNode> items, float lo, float hi, float gap)
    {
        int count = items.Count;
        if (count == 0) return;
        var first = new List<int>(); var size = new List<int>(); var sum = new List<float>();
        // sum = Σ(desired_i - index_in_cluster * gap): its mean is the cluster's best start.
        float StartOf(int ci) => Mathf.Clamp(sum[ci] / size[ci], lo, Mathf.Max(lo, hi - (size[ci] - 1) * gap));

        for (int i = 0; i < count; i++)
        {
            first.Add(i); size.Add(1); sum.Add(items[i].desired);
            while (first.Count > 1)
            {
                int k = first.Count - 1;
                if (StartOf(k - 1) + size[k - 1] * gap <= StartOf(k) + 0.001f) break;
                sum[k - 1] += sum[k] - size[k - 1] * gap * size[k];
                size[k - 1] += size[k];
                first.RemoveAt(k); size.RemoveAt(k); sum.RemoveAt(k);
            }
        }
        for (int c = 0; c < first.Count; c++)
        {
            float s = StartOf(c);
            for (int j = 0; j < size[c]; j++) items[first[c] + j].angle = s + j * gap;
        }
    }

    // =====================================================================================================
    // TREE BUILD
    // =====================================================================================================
    void RebuildTree()
    {
        hoveredNode = null;
        scaling.Clear(); activeNodes.Clear(); waitingIcons.Clear(); links.Clear();
        chain.Clear(); kids.Clear(); bursts.Clear();
        dimAnimating = false;
        glowDim = 1f;
        for (int i = treeContent.childCount - 1; i >= 0; i--) Destroy(treeContent.GetChild(i).gameObject);
        LayoutTree();

        float size = 2f * (treeRadius + 320f);
        treeContent.sizeDelta = new Vector2(size, size);

        // Layer order = draw order: wedges, slow orbit dashes, lines, flowing streaks, glows, nodes, bursts.
        EnsureMaterials();
        backLayer = NewLayer("Backdrop");
        orbitLayer = NewLayer("Orbits");
        orbitLayer2 = NewLayer("OrbitsSlow");
        var lines = NewLayer("Lines");
        var flows = NewLayer("Flows");
        planPathLayer = NewLayer("PlanPath");
        planDashes.Clear(); planPathShown = false; planPathVersion = -1;
        glowStillLayer = NewLayer("GlowStill");
        glowPulseLayer = NewLayer("GlowPulse");
        glowStillGroup = glowStillLayer.gameObject.AddComponent<CanvasGroup>();
        glowPulseGroup = glowPulseLayer.gameObject.AddComponent<CanvasGroup>();
        glowStillGroup.blocksRaycasts = false; glowStillGroup.interactable = false;
        glowPulseGroup.blocksRaycasts = false; glowPulseGroup.interactable = false;
        nodeLayer = NewLayer("Nodes");
        fxLayer = NewLayer("Fx");

        DrawBackdrop(backLayer);
        DrawOrbits();
        DrawLines(lines, flows);
        nodeById.Clear();
        foreach (var n in nodes) nodeById[n.tech.id] = n;
        BuildStartCircle(nodeLayer);
        foreach (var n in nodes) BuildNode(n);

        // Completion: a burst on every technology finished since the last build — only while the window
        // stayed open (so opening it doesn't fire the whole history), and never a flood (Dev grant-all).
        int fresh = 0;
        foreach (var n in nodes) if (n.done && !lastDone.Contains(n.tech.id)) fresh++;
        if (burstReady && fresh > 0 && fresh <= 6)
            foreach (var n in nodes) if (n.done && !lastDone.Contains(n.tech.id)) SpawnBurst(n);
        lastDone.Clear();
        foreach (var n in nodes) if (n.done) lastDone.Add(n.tech.id);
        SecretBursts();   // a secret that just appeared (or became understood) flares once
        burstReady = true;

        RefreshNodes();
    }

    RectTransform NewLayer(string name)
    {
        var rt = UIFactory.NewUI(treeContent, name).GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = Vector2.zero;
        rt.anchoredPosition = Vector2.zero;
        return rt;
    }

    static Color[] poolColors;
    static Color PoolColor(ResearchPool p)
    {
        if (poolColors == null)
        {
            poolColors = new Color[3];
            for (int i = 0; i < 3; i++)
                poolColors[i] = ColorUtility.TryParseHtmlString("#" + GameHUD.PoolHex((ResearchPool)i), out var c) ? c : UITheme.Text;
        }
        return poolColors[(int)p];
    }

    static Color Fade(Color c, float a) => new Color(c.r, c.g, c.b, a);

    void DrawBackdrop(RectTransform layer)
    {
        float outer = treeRadius + 160f;
        var g = RadialSectors.Create(layer, "Wedges");
        g.raycastTarget = false;
        // The rect must cover the whole mesh, or RectMask2D culls the wedges once the centre pans away.
        g.rectTransform.sizeDelta = new Vector2(outer * 2f, outer * 2f);
        foreach (ResearchPool p in System.Enum.GetValues(typeof(ResearchPool)))
        {
            float c = WedgeCenterDeg(p);
            g.sectors.Add(new RadialSectors.Sector
            { fromDeg = c - WedgeHalfDeg, toDeg = c + WedgeHalfDeg, inner = CenterRadius, outer = outer, color = Fade(PoolColor(p), 0.07f) });
        }
        // A faint guide circle per depth: "further out = more advanced" reads at a glance.
        foreach (float r in ringRadii)
            g.sectors.Add(new RadialSectors.Sector
            { fromDeg = 0f, toDeg = 360f, inner = r - 1f, outer = r + 1f, color = new Color(1f, 1f, 1f, 0.035f) });
        g.SetVerticesDirty();

        for (int b = 0; b < 3; b++)
        {
            float a = BoundaryDeg(b) * Mathf.Deg2Rad;
            var dir = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
            Line(layer, dir * CenterRadius, dir * outer, 2f, new Color(1f, 1f, 1f, 0.22f));
            // Each wedge's name runs along both of its boundary lines, near the centre and at the rim.
            foreach (float r in new[] { CenterRadius + 100f, treeRadius + 70f })
            {
                BoundaryLabel(layer, BoundaryDeg(b), r, +1f, BoundaryHighPool(b));
                BoundaryLabel(layer, BoundaryDeg(b), r, -1f, BoundaryLowPool(b));
            }
        }
    }

    static void BoundaryLabel(RectTransform layer, float boundaryDeg, float r, float side, ResearchPool pool)
    {
        float a = boundaryDeg * Mathf.Deg2Rad;
        var dir = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
        var normal = new Vector2(-dir.y, dir.x);   // points into the higher-angle wedge
        var t = UIFactory.Text(layer, pool.ToString().ToUpperInvariant(), 15, Fade(PoolColor(pool), 0.8f), TextAlignmentOptions.Center);
        t.fontStyle = FontStyles.Bold;
        t.characterSpacing = 6f;
        t.textWrappingMode = TextWrappingModes.NoWrap;
        var rt = t.rectTransform;
        rt.sizeDelta = new Vector2(220f, 22f);
        rt.anchoredPosition = dir * r + normal * (side * 15f);
        // Along the line, but never upside down.
        float rot = boundaryDeg;
        if (rot > 90f && rot <= 270f) rot -= 180f;
        rt.localRotation = Quaternion.Euler(0f, 0f, rot);
    }

    // A thin rotated Image from a to b (the same technique SurfaceFx uses for power spans).
    static Image Line(RectTransform layer, Vector2 a, Vector2 b, float width, Color col)
    {
        var img = UIFactory.Panel(layer, "Line", col);
        img.raycastTarget = false;
        var rt = img.rectTransform;
        var d = b - a;
        rt.pivot = new Vector2(0f, 0.5f);
        rt.anchoredPosition = a;
        rt.sizeDelta = new Vector2(d.magnitude, width);
        rt.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg);
        return img;
    }

    static void EnsureMaterials()
    {
        if (flowMat == null) flowMat = NewUiMat("TechTreeFlow");
        if (hotMat == null) hotMat = NewUiMat("TechTreeFlowHot");
        if (starFarMat == null) starFarMat = NewUiMat("TechTreeStarsFar");
        if (starNearMat == null) starNearMat = NewUiMat("TechTreeStarsNear");
    }

    // A private copy of the default UI material, so its texture OFFSET can be animated (UI/Default applies
    // _MainTex_ST) without touching any other graphic and without rebuilding a single mesh.
    static Material NewUiMat(string name)
    {
        var m = new Material(Graphic.defaultGraphicMaterial);
        m.name = name;
        return m;
    }

    static RawImage StarLayer(RectTransform parent, string name, Material mat, Color col)
    {
        var go = UIFactory.NewUI(parent, name);
        if (go.GetComponent<CanvasRenderer>() == null) go.AddComponent<CanvasRenderer>();
        var ri = go.AddComponent<RawImage>();
        ri.texture = TechIcons.StarTexture;
        ri.material = mat;
        ri.color = col;
        ri.raycastTarget = false;
        UIFactory.Stretch(ri.rectTransform);
        return ri;
    }

    static Image Img(Transform parent, string name, Sprite sp, Color col, float size)
    {
        var img = UIFactory.Panel(parent, name, col);
        img.sprite = sp;
        img.raycastTarget = false;
        img.rectTransform.sizeDelta = new Vector2(size, size);
        return img;
    }

    // Slow dashed orbits between the depth rings and a ticked ring round the centre, on two layers that
    // turn in opposite directions (transform rotation only) and parallax against the pointer.
    void DrawOrbits()
    {
        float outer = treeRadius + 160f;
        var g = RadialSectors.Create(orbitLayer, "Dashes");
        g.raycastTarget = false;
        g.rectTransform.sizeDelta = new Vector2(outer * 2f, outer * 2f);
        var dashCol = new Color(0.7f, 0.85f, 1f, 0.06f);
        for (int r = 0; r < ringRadii.Count; r++)
        {
            float rad = ringRadii[r] + RingGap * 0.5f;
            float step = Mathf.Clamp(2400f / rad, 3f, 12f);
            float off = r * 7f;
            for (float a = 0f; a < 359.9f; a += step)
                g.sectors.Add(new RadialSectors.Sector
                { fromDeg = a + off, toDeg = a + off + step * 0.35f, inner = rad - 1.5f, outer = rad + 1.5f, color = dashCol });
        }
        for (float ca = 0f; ca < 359.9f; ca += 10f)
            g.sectors.Add(new RadialSectors.Sector
            { fromDeg = ca, toDeg = ca + 4f, inner = CenterRadius + 8f, outer = CenterRadius + 13f, color = new Color(1f, 1f, 1f, 0.18f) });
        g.SetVerticesDirty();

        var g2 = RadialSectors.Create(orbitLayer2, "Arcs");
        g2.raycastTarget = false;
        g2.rectTransform.sizeDelta = new Vector2(outer * 2f, outer * 2f);
        for (int r = 0; r < ringRadii.Count; r++)
        {
            float rad = ringRadii[r] - RingGap * 0.32f;
            if (rad < CenterRadius + 30f) continue;
            for (int k = 0; k < 3; k++)
            {
                float a0 = k * 120f + r * 37f;
                g2.sectors.Add(new RadialSectors.Sector
                { fromDeg = a0, toDeg = a0 + 70f, inner = rad - 1f, outer = rad + 1f, color = new Color(1f, 1f, 1f, 0.045f) });
            }
        }
        g2.SetVerticesDirty();
    }

    void DrawLines(RectTransform layer, RectTransform flowLayer)
    {
        foreach (var n in nodes)
        {
            var pc = PoolColor(n.tech.Pool);
            bool done = TechManager.IsResearched(n.tech.id);
            if (n.mystery) continue;          // a "?" has no visible links
            if (n.parents.Count == 0)
            {
                AddLink(layer, flowLayer, null, n, n.pos.normalized * (CenterRadius + 14f), true, done, pc);
                continue;
            }
            foreach (var p in n.parents)
                if (!p.mystery) AddLink(layer, flowLayer, p, n, p.pos, TechManager.IsResearched(p.tech.id), done, pc);
        }
    }

    void AddLink(RectTransform layer, RectTransform flowLayer, TreeNode src, TreeNode dst, Vector2 start,
                 bool srcDone, bool dstDone, Color pc)
    {
        var idle = dstDone ? Fade(pc, 0.7f) : srcDone ? Fade(pc, 0.35f) : LineIdle;
        var lk = new Link { src = src, dst = dst, idle = idle, flowing = srcDone && !dstDone };
        lk.line = Line(layer, start, dst.pos, 2f, idle);
        lk.flowCol = Fade(Color.Lerp(pc, Color.white, 0.3f), 0.85f);
        lk.flow = FlowLine(flowLayer, start, dst.pos, flowMat, lk.flowCol);
        lk.flow.enabled = lk.flowing;
        links.Add(lk);
    }

    // A streak strip along a link: the texture repeats every ~110px and its UV offset (shared material)
    // moves it from the prerequisite toward the child.
    static RawImage FlowLine(RectTransform layer, Vector2 a, Vector2 b, Material mat, Color col)
    {
        var go = UIFactory.NewUI(layer, "Flow");
        if (go.GetComponent<CanvasRenderer>() == null) go.AddComponent<CanvasRenderer>();
        var ri = go.AddComponent<RawImage>();
        ri.texture = TechIcons.FlowTexture;
        ri.material = mat;
        ri.color = col;
        ri.raycastTarget = false;
        var rt = ri.rectTransform;
        var d = b - a;
        float len = d.magnitude;
        rt.pivot = new Vector2(0f, 0.5f);
        rt.anchoredPosition = a;
        rt.sizeDelta = new Vector2(len, 9f);
        rt.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg);
        ri.uvRect = new Rect(0f, 0f, Mathf.Max(0.2f, len / 110f), 1f);
        return ri;
    }

    void BuildNode(TreeNode n)
    {
        var t = n.tech;
        n.done = TechManager.IsResearched(t.id);
        var pc = PoolColor(t.Pool);

        // The glow lives in a glow layer (pulsing or still), not in the node, so one CanvasGroup alpha
        // animates every pulsing glow at once.
        n.glow = Img(glowStillLayer, "Glow", TechIcons.Glow, Fade(pc, 0f), 132f);
        n.glow.rectTransform.anchoredPosition = n.pos;
        n.glow.enabled = false;

        var h = UIFactory.NewUI(nodeLayer, "Tech_" + t.id).GetComponent<RectTransform>();
        h.sizeDelta = new Vector2(RingSize, RingSize);
        h.anchoredPosition = n.pos;
        n.holder = h;
        n.group = h.gameObject.AddComponent<CanvasGroup>();

        n.shape = Img(h, "Shape", TechIcons.HexRing, Color.white, RingSize);
        n.progress = Img(h, "Progress", TechIcons.Ring, UITheme.Good, RingSize);
        n.progress.type = Image.Type.Filled;
        n.progress.fillMethod = Image.FillMethod.Radial360;
        n.progress.fillOrigin = (int)Image.Origin360.Top;
        n.progress.fillClockwise = true;
        n.progress.fillAmount = 0f;
        n.progress.enabled = false;
        n.spinner = Img(h, "Spinner", TechIcons.Spinner, Color.white, RingSize + 6f);
        n.spinner.enabled = false;
        n.select = Img(h, "Selected", TechIcons.Ring, new Color(1f, 1f, 1f, 0.85f), RingSize + 12f);
        n.select.enabled = false;
        if (t.milestone && !n.mystery) BuildMilestoneMark(h);

        var sp = TechIcons.Get(n.mystery ? n.iconTech : t);
        n.iconReady = sp != null;
        n.icon = Img(h, "Icon", n.iconReady ? sp : TechIcons.Disc, n.iconReady ? Color.white : IconWaiting, IconSize);
        if (!n.iconReady) waitingIcons.Add(n);
        n.icon.raycastTarget = true;
        var btn = n.icon.gameObject.AddComponent<UnityEngine.UI.Button>();
        btn.targetGraphic = n.icon;
        btn.transition = Selectable.Transition.None;
        btn.navigation = new Navigation { mode = Navigation.Mode.None };
        string id = t.id;
        btn.onClick.AddListener(() => OnNodeClicked(id));
        var tip = n.icon.gameObject.AddComponent<LiveHoverTip>();
        var tipTech = t;
        if (n.mystery) tip.text = () => MysteryTooltip(tipTech);
        else tip.text = () => NodeTooltip(tipTech);
        var hov = n.icon.gameObject.AddComponent<TreeNodeHover>();
        var node = n;
        hov.onEnter = () => SetHovered(node, true);
        hov.onExit = () => SetHovered(node, false);
        hov.onRightClick = () => { ToggleQueue(id); Select(id); };

        // Queue position badge (top-right).
        n.badge = Img(h, "Badge", TechIcons.Disc, UITheme.Accent, 22f);
        n.badge.rectTransform.anchoredPosition = new Vector2(IconSize * 0.44f, IconSize * 0.44f);
        n.badgeText = UIFactory.Text(n.badge.transform, "", 12, new Color(0.03f, 0.06f, 0.1f, 1f), TextAlignmentOptions.Center);
        n.badgeText.fontStyle = FontStyles.Bold;
        UIFactory.Stretch(n.badgeText.rectTransform);
        n.badge.gameObject.SetActive(false);

        // Plan position badge (top-left): a HOLLOW amber ring with an amber number — unlike the queue's
        // solid blue disc, so "planned" never reads as "paid for and queued".
        n.planBadge = Img(h, "PlanBadge", TechIcons.Ring, PlanAmber, 24f);
        n.planBadge.rectTransform.anchoredPosition = new Vector2(-IconSize * 0.44f, IconSize * 0.44f);
        var pbBack = Img(n.planBadge.transform, "Back", TechIcons.Disc, new Color(0.05f, 0.04f, 0.02f, 0.85f), 18f);
        pbBack.rectTransform.anchoredPosition = Vector2.zero;
        n.planText = UIFactory.Text(n.planBadge.transform, "", 11, PlanAmber, TextAlignmentOptions.Center);
        n.planText.fontStyle = FontStyles.Bold;
        UIFactory.Stretch(n.planText.rectTransform);
        n.planBadge.gameObject.SetActive(false);
        n.planPos = -1;

        n.nameText = UIFactory.Text(h, n.mystery ? MysteryName(t) : t.name, 11, NodeGreyText, TextAlignmentOptions.Top);
        n.nameText.enableAutoSizing = true; n.nameText.fontSizeMin = 8; n.nameText.fontSizeMax = 11;
        n.nameText.overflowMode = TextOverflowModes.Ellipsis;
        var nrt = n.nameText.rectTransform;
        nrt.sizeDelta = new Vector2(LabelW, 28f);
        nrt.anchoredPosition = new Vector2(0f, -(RingSize * 0.5f + 15f));

        // Cost + research time (or progress / queue ETA), refreshed in place by RefreshNodes.
        n.req = UIFactory.Text(h, "", 10, UITheme.SubText, TextAlignmentOptions.Center);
        n.req.textWrappingMode = TextWrappingModes.NoWrap;
        n.req.overflowMode = TextOverflowModes.Overflow;
        var qrt = n.req.rectTransform;
        qrt.sizeDelta = new Vector2(LabelW + 30f, 14f);
        qrt.anchoredPosition = new Vector2(0f, -(RingSize * 0.5f + 36f));
    }

    static readonly Color IconWaiting = new Color(0.10f, 0.12f, 0.17f, 1f);

    /// The milestone mark (2026-12-18): two gold rings behind the node and a "MILESTONE" tag above it. Behind
    /// the state shape (first siblings), so selection, progress and the icon draw over it; no raycasts.
    static void BuildMilestoneMark(RectTransform h)
    {
        var outer = Img(h, "MilestoneHalo", TechIcons.Ring, Fade(MilestoneGold, 0.55f), RingSize + 26f);
        var inner = Img(h, "MilestoneRing", TechIcons.HexRing, Fade(MilestoneGold, 0.85f), RingSize + 16f);
        inner.transform.SetAsFirstSibling();
        outer.transform.SetAsFirstSibling();
        var tag = UIFactory.Text(h, "<b>MILESTONE</b>", 9, MilestoneGold, TextAlignmentOptions.Center);
        tag.raycastTarget = false;
        tag.textWrappingMode = TextWrappingModes.NoWrap;
        tag.rectTransform.sizeDelta = new Vector2(LabelW, 12f);
        tag.rectTransform.anchoredPosition = new Vector2(0f, RingSize * 0.5f + 16f);
    }

    void BuildStartCircle(RectTransform layer)
    {
        var g = RadialSectors.Create(layer, "StartingTech");
        g.raycastTarget = false;
        g.rectTransform.sizeDelta = new Vector2(CenterRadius * 2f + 8f, CenterRadius * 2f + 8f);
        g.sectors.Add(new RadialSectors.Sector
        { fromDeg = 0f, toDeg = 360f, inner = 0f, outer = CenterRadius, color = new Color(0.10f, 0.14f, 0.22f, 1f) });
        g.sectors.Add(new RadialSectors.Sector
        { fromDeg = 0f, toDeg = 360f, inner = CenterRadius - 2f, outer = CenterRadius + 1f, color = new Color(1f, 1f, 1f, 0.55f) });
        g.SetVerticesDirty();

        var t = UIFactory.Text(layer, "<b>Starting\nTech</b>", 15, UITheme.Text, TextAlignmentOptions.Center);
        t.rectTransform.sizeDelta = new Vector2(CenterRadius * 2f - 12f, 60f);
    }

    // The node's hover tip — LIVE (LiveHoverTip re-asks twice a second): cost, research time, where it
    // stands, what it needs (met / unmet), what it unlocks and what it leads to.
    string NodeTooltip(Tech t)
    {
        var sb = new System.Text.StringBuilder();
        bool done = TechManager.IsResearched(t.id);
        sb.Append("<b>").Append(t.name).Append("</b>  ").Append(GameHUD.PoolTag(t.Pool))
          .Append(" <color=#9FB4C8>Tier ").Append(t.tier).Append(" · ").Append(BranchName(t.branch)).Append("</color>");
        if (t.milestone) sb.Append("\n<color=#").Append(MilestoneHex).Append("><b>MILESTONE</b> — a breakthrough, not a small step</color>");
        if (!string.IsNullOrEmpty(t.desc)) sb.Append('\n').Append(t.desc);

        var order = done ? null : TechManager.Find(t.id);
        if (done) sb.Append("\n<color=#4DFF6E><b>Researched</b></color>");
        else if (order != null)
        {
            bool known = etaById.TryGetValue(t.id, out float eta);
            int pos = TechManager.QueuePosition(t.id) + 1;
            if (order.Active)
                sb.Append("\n<color=#4DFF6E><b>Researching</b> ").Append(Mathf.FloorToInt(order.Progress01 * 100f)).Append("%</color>")
                  .Append(known ? " — <b>" + DaysText(eta) + "</b> left" : "");
            else
                sb.Append("\n<color=#8FD0FF><b>Queued #").Append(pos).Append("</b></color>")
                  .Append(order.state == ResearchState.Paused ? " — paused"
                        : known ? " — done in ~<b>" + DaysText(eta) + "</b> (after what is ahead of it)" : " — waiting for capacity or a prerequisite");
            sb.Append("\n<color=#9FB4C8>Paid in full when queued · ").Append(t.CapacityCost).Append(" capacity while studied</color>");
        }
        else
        {
            int price = TechManager.PriceOf(t);
            int have = ResearchManager.PoolPoints(t.Pool);
            sb.Append("\n<color=#9FB4C8>Cost</color> ").Append(ResourceIcons.Tag(ResourceIcons.Of(t.Pool)))
              .Append("<b>").Append(price).Append("</b> <color=#9FB4C8>(have ").Append(have).Append(")</color>");
            if (have < price)
                sb.Append(" — <color=#FF6659>short ").Append(price - have).Append("</color>, ")
                  .Append(TimeAtIncome(t.Pool, price - have)).Append(" to earn");
            sb.Append("\n<color=#9FB4C8>Research time</color> <b>").Append(DaysText(ResearchSeconds(t)))
              .Append("</b> once started · ").Append(t.CapacityCost).Append(" of ").Append(TechManager.TotalCapacity).Append(" capacity");
            int ppos = TechManager.PlanPosition(t.id);
            if (ppos >= 0)
                sb.Append("\n<color=#FFBF40><b>Planned #").Append(ppos + 1).Append("</b> — ")
                  .Append(TechManager.PlanWaitingReason(ppos)).Append("</color>\n<color=#9FB4C8>Shift+click to take it off the plan</color>");
            if (TechManager.CanQueue(t, out string why))
                sb.Append("\n<color=#4DFF6E>Double-click or right-click to queue it</color>")
                  .Append(ppos < 0 ? "<color=#9FB4C8> · Shift+click to plan it</color>" : "");
            else
            {
                sb.Append("\n<color=#FFBF4D>Not yet: ").Append(why).Append("</color>");
                if (ppos < 0)
                {
                    if (TechManager.CanPlan(t, out string planWhy))
                    {
                        int pathN = TechManager.PlanPathPreview(t, pathPreview);
                        sb.Append("\n<color=#FFBF40>Right-click or Shift+click to ")
                          .Append(pathN > 1 ? "plan its path (" + pathN + " techs)" : "add it to the plan").Append("</color>");
                    }
                    else sb.Append("\n<color=#9FB4C8>Can't be planned: ").Append(planWhy).Append("</color>");
                }
            }
        }

        if (!done && t.prereqs.Length > 0)
        {
            sb.Append("\n<color=#9FB4C8>Requires:</color> ");
            for (int i = 0; i < t.prereqs.Length; i++)
            {
                var pt = TechDatabase.Get(t.prereqs[i]);
                string pname = pt != null && TechManager.IsVisible(pt) ? pt.name : "an undiscovered technology";
                bool met = TechManager.IsResearched(t.prereqs[i]);
                bool queued = !met && TechManager.IsQueued(t.prereqs[i]);
                if (i > 0) sb.Append(", ");
                sb.Append(met ? "<color=#4DFF6E>" : queued ? "<color=#8FD0FF>" : "<color=#FF6659>").Append(pname)
                  .Append(queued ? " (queued)" : "").Append("</color>");
            }
        }
        if (!done && t.minEmpireLevel > 1)
            sb.Append("\n<color=#").Append(EmpireTech.Level >= t.minEmpireLevel ? "4DFF6E" : "FF6659").Append(">Empire Tech Level ")
              .Append(t.minEmpireLevel).Append("</color>");
        if (!string.IsNullOrEmpty(t.unlockNote)) sb.Append("\n<color=#C9A94D>Unlocks:</color> ").Append(t.unlockNote);
        // 2026-12-10 FTL progression: exactly which classes this tier lets jump between stars (FtlRules).
        string ftlFor = FtlRules.UnlocksFor(t);
        if (!string.IsNullOrEmpty(ftlFor)) sb.Append("\n<color=#8FD0FF>Unlocks FTL for:</color> ").Append(ftlFor);
        string eff = EffectSummary(t);
        if (!string.IsNullOrEmpty(eff)) sb.Append("\n<color=#8FD0FF>Effects:</color> ").Append(eff);
        int leads = 0;
        foreach (var o in TechDatabase.All)
        {
            if (!TechManager.IsVisible(o) || System.Array.IndexOf(o.prereqs, t.id) < 0) continue;
            sb.Append(leads == 0 ? "\n<color=#9FB4C8>Leads to:</color> " : ", ").Append(o.name);
            leads++;
        }
        return sb.ToString();
    }

    // Per-node live state: shape, glow, progress, queue badge and the requirement line. Never creates or
    // destroys anything; colours and sprites are only touched when the state actually changes.
    void RefreshNodes()
    {
        ComputeEtas();
        activeNodes.Clear();
        foreach (var n in nodes)
        {
            if (n.holder == null) continue;
            var t = n.tech;
            if (n.mystery) { RefreshMystery(n); continue; }
            var order = n.done ? null : TechManager.Find(t.id);
            n.order = order;
            NodeState st;
            if (n.done) st = NodeState.Done;
            else if (order != null && order.Active) st = NodeState.Researching;
            else if (order != null) st = NodeState.Queued;
            else if (TechManager.CanQueue(t, out _)) st = NodeState.Available;
            else if (PrereqsInReach(t)) st = NodeState.Reachable;
            else st = NodeState.Locked;
            if (st != n.state) ApplyState(n, st);
            if (st == NodeState.Researching) activeNodes.Add(n);

            bool sel = t.id == selectedId;
            if (n.select.enabled != sel) n.select.enabled = sel;
            if (order != null)
            {
                n.progress.fillAmount = order.Progress01;
                if (st == NodeState.Queued)
                {
                    string bt = (TechManager.QueuePosition(t.id) + 1).ToString();
                    if (n.badgeText.text != bt) n.badgeText.text = bt;
                }
            }
            int pp = n.done || order != null ? -1 : TechManager.PlanPosition(t.id);
            if (pp != n.planPos)
            {
                n.planPos = pp;
                n.planBadge.gameObject.SetActive(pp >= 0);
                if (pp >= 0) n.planText.text = (pp + 1).ToString();
            }
            string rq = n.done ? "" : RequirementLine(t, order);
            if (pp >= 0) rq = "<color=#FFBF40>plan #" + (pp + 1) + "</color> " + rq;
            if (n.req.text != rq) n.req.text = rq;
        }
    }

    static bool PrereqsInReach(Tech t)
    {
        foreach (var p in t.prereqs)
            if (!TechManager.IsResearched(p) && !TechManager.IsQueued(p)) return false;
        return true;
    }

    static Color IconTint(NodeState st)
    {
        switch (st)
        {
            case NodeState.Locked: return new Color(0.40f, 0.42f, 0.48f, 1f);
            case NodeState.Reachable: return new Color(0.74f, 0.76f, 0.82f, 1f);
            default: return Color.white;
        }
    }

    void ApplyState(TreeNode n, NodeState st)
    {
        n.state = st;
        if (st == NodeState.Mystery) { ApplyMystery(n); return; }
        var pc = PoolColor(n.tech.Pool);

        bool glowOn = st == NodeState.Available || st == NodeState.Researching || st == NodeState.Done || st == NodeState.Queued;
        bool pulse = st == NodeState.Available || st == NodeState.Researching;
        n.glow.enabled = glowOn;
        if (glowOn)
        {
            var layer = pulse ? glowPulseLayer : glowStillLayer;
            if (layer != null && n.glow.transform.parent != layer) n.glow.rectTransform.SetParent(layer, false);
            float ga = st == NodeState.Done ? 0.30f : st == NodeState.Queued ? 0.25f : 0.6f;
            n.glow.color = Fade(st == NodeState.Queued ? UITheme.Accent : pc, ga);
        }

        n.shape.sprite = st == NodeState.Locked ? TechIcons.HexRing : TechIcons.Ring;
        Color shapeCol, nameCol;
        switch (st)
        {
            case NodeState.Locked: shapeCol = new Color(0.55f, 0.60f, 0.68f, 0.35f); nameCol = Fade(NodeGreyText, 0.75f); break;
            case NodeState.Reachable: shapeCol = Fade(pc, 0.4f); nameCol = NodeGreyText; break;
            case NodeState.Available: shapeCol = Color.Lerp(pc, Color.white, 0.2f); nameCol = Color.white; break;
            case NodeState.Queued: shapeCol = Fade(UITheme.Accent, 0.9f); nameCol = new Color(0.75f, 0.88f, 1f, 1f); break;
            case NodeState.Researching: shapeCol = Fade(pc, 0.25f); nameCol = UITheme.Good; break;
            default: shapeCol = Fade(pc, 0.85f); nameCol = Color.white; break;
        }
        n.shape.color = shapeCol;
        // A milestone's name leans gold once it is in reach (2026-12-18).
        if (n.tech.milestone && st != NodeState.Locked) nameCol = Color.Lerp(nameCol, MilestoneGold, 0.6f);
        n.nameText.color = nameCol;
        n.nameText.fontStyle = st == NodeState.Done ? FontStyles.Bold : FontStyles.Normal;

        n.progress.enabled = st == NodeState.Researching || st == NodeState.Queued;
        n.progress.color = st == NodeState.Researching ? Color.Lerp(UITheme.Good, pc, 0.25f) : Fade(UITheme.Accent, 0.8f);
        n.spinner.enabled = st == NodeState.Researching;
        n.spinner.color = Fade(Color.Lerp(pc, Color.white, 0.5f), 0.9f);
        n.badge.gameObject.SetActive(st == NodeState.Queued);
        n.icon.color = n.iconReady ? IconTint(st) : IconWaiting;
    }

    string RequirementLine(Tech t, ResearchOrder order)
    {
        if (order != null)
        {
            bool known = etaById.TryGetValue(t.id, out float eta);
            int pct = Mathf.FloorToInt(order.Progress01 * 100f);
            if (order.Active)
                return known ? $"<color=#4DFF6E>{pct}% · {DaysText(eta)} left</color>" : $"<color=#4DFF6E>{pct}%</color>";
            int pos = TechManager.QueuePosition(t.id) + 1;
            if (order.state == ResearchState.Paused) return $"<color=#FFBF4D>#{pos} · paused at {pct}%</color>";
            return known ? $"<color=#8FD0FF>#{pos} · done in ~{DaysText(eta)}</color>" : $"<color=#8FD0FF>#{pos} · waiting</color>";
        }
        int price = TechManager.PriceOf(t);
        bool afford = ResearchManager.PoolPoints(t.Pool) >= price;
        return $"{ResourceIcons.Tag(ResourceIcons.Of(t.Pool))}<color=#{(afford ? GameHUD.PoolHex(t.Pool) : "FF6659")}>{price}</color>" +
               $" <color=#9FB4C8>· {DaysText(ResearchSeconds(t))}</color>";
    }

    /// Seconds (= days) a technology takes once its project is running: what's left after insight,
    /// at the per-project research rate (TechManager.ProjectRate).
    static float ResearchSeconds(Tech t)
    {
        float left = t.cost * (1f - TechManager.InsightOf(t.id));
        return left / Mathf.Max(0.0001f, TechManager.ProjectRate);
    }

    /// "4.2 days" under ten days, "38 days" under two months, then GameCalendar's coarser wording.
    static string DaysText(float seconds)
    {
        float d = GameCalendar.DaysFromSeconds(seconds);
        if (d <= 0.05f) return "moments";
        if (d < 10f) return d.ToString("0.0") + " days";
        if (d < 60f) return Mathf.RoundToInt(d) + " days";
        return GameCalendar.Duration(seconds);
    }

    // How long the pool's CURRENT income takes to earn the price. One second of game time is one day, so
    // income per second is income per day and GameCalendar.Duration speaks it in days/months/years.
    static string TimeAtIncome(ResearchPool pool, int price)
    {
        if (price <= 0) return "free";
        float inc = ResearchManager.IncomePerSecond(pool);
        if (inc <= 0.0001f) return "no income";
        return "~" + GameCalendar.Duration(price / inc);
    }

    // When will each queued project finish? Replays TechManager.Schedule forward in time: walk the queue in
    // order handing out capacity (the first that doesn't fit blocks those behind it; paused, impossible and
    // prerequisite-waiting ones are skipped), advance to the next completion at ProjectRate, repeat.
    // Results in etaById (seconds from now); projects that never start under these rules are absent.
    void ComputeEtas()
    {
        etaById.Clear();
        var q = TechManager.Queue;
        simLeft.Clear(); simDone.Clear(); simActive.Clear();
        for (int i = 0; i < q.Count; i++)
        {
            var qd = q[i].Def;
            simLeft.Add(qd != null ? Mathf.Max(0f, qd.cost - q[i].progress) : 0f);
            simDone.Add(false);
            simActive.Add(false);
        }
        float rate = TechManager.ProjectRate;
        if (rate <= 0f || q.Count == 0) return;
        int total = TechManager.TotalCapacity;
        float time = 0f;
        for (int guard = 0; guard <= q.Count; guard++)
        {
            int free = total;
            bool blocked = false;
            float stepT = float.MaxValue;
            int running = 0;
            for (int i = 0; i < q.Count; i++)
            {
                simActive[i] = false;
                if (simDone[i]) continue;
                var o = q[i];
                var def = o.Def;
                if (def == null || o.paused || TechManager.Paused) continue;
                if (!SimPrereqsMet(def)) continue;
                int cap = def.CapacityCost;
                if (cap > total || blocked) continue;
                if (cap <= free)
                {
                    simActive[i] = true; free -= cap; running++;
                    stepT = Mathf.Min(stepT, simLeft[i] / rate);
                }
                else blocked = true;
            }
            if (running == 0) break;
            time += stepT;
            for (int i = 0; i < q.Count; i++)
            {
                if (!simActive[i]) continue;
                simLeft[i] -= rate * stepT;
                if (simLeft[i] <= 0.001f) { simDone[i] = true; etaById[q[i].id] = time; }
            }
        }
    }

    bool SimPrereqsMet(Tech t)
    {
        foreach (var p in t.prereqs)
        {
            if (TechManager.IsResearched(p)) continue;
            int idx = TechManager.QueuePosition(p);
            if (idx >= 0 && idx < simDone.Count && simDone[idx]) continue;
            return false;
        }
        return true;
    }

    // =====================================================================================================
    // ANIMATION — once per frame, bounded: shared material clocks (link flow, starfield), two layer
    // rotations, pointer parallax/spotlight, the pulsing-glow layer's alpha, spinners + progress on the
    // techs being researched, hover scale on at most a few nodes, a short dim fade after a hover change,
    // completion bursts, and the lazily drawn icons arriving. Nothing here allocates.
    // =====================================================================================================
    void Animate()
    {
        if (treeViewport == null || treeContent == null) return;
        float now = Time.unscaledTime, dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);

        // Also pump when only the "Researching:" bar is waiting on an emblem (TechIcons.Get there queues one
        // that no tree node may be waiting for, e.g. a tech off the visible tree) — else it'd stay a plain disc.
        if (waitingIcons.Count > 0 || TechIcons.HasPending)
        {
            TechIcons.Pump(3f);
            for (int i = waitingIcons.Count - 1; i >= 0; i--)
            {
                var wn = waitingIcons[i];
                if (wn.icon == null) { waitingIcons.RemoveAt(i); continue; }
                var wsp = TechIcons.Get(wn.mystery ? wn.iconTech : wn.tech);
                if (wsp == null) continue;
                wn.icon.sprite = wsp;
                wn.iconReady = true;
                wn.icon.color = wn.state == NodeState.Mystery ? MysteryTint : IconTint(wn.state);
                waitingIcons.RemoveAt(i);
            }
        }

        if (flowMat != null) flowMat.mainTextureOffset = new Vector2(-Mathf.Repeat(now * 0.55f, 1f), 0f);
        if (hotMat != null) hotMat.mainTextureOffset = new Vector2(-Mathf.Repeat(now * 1.6f, 1f), 0f);
        if (planPathShown && planMat != null) planMat.mainTextureOffset = new Vector2(-Mathf.Repeat(now * 1.2f, 1f), 0f);
        var pan = treeContent.anchoredPosition;
        if (starFarMat != null)
            starFarMat.mainTextureOffset = new Vector2(Mathf.Repeat(now * 0.004f - pan.x * 0.08f / 512f, 1f), Mathf.Repeat(-pan.y * 0.08f / 512f, 1f));
        if (starNearMat != null)
            starNearMat.mainTextureOffset = new Vector2(Mathf.Repeat(now * 0.008f - pan.x * 0.25f / 256f, 1f), Mathf.Repeat(-pan.y * 0.25f / 256f, 1f));

        var vr = treeViewport.rect;
        if (starsNear != null && starsFar != null && (Mathf.Abs(vr.width - starSize.x) > 1f || Mathf.Abs(vr.height - starSize.y) > 1f))
        {
            starSize = new Vector2(vr.width, vr.height);
            starsNear.uvRect = new Rect(0f, 0f, vr.width / 256f, vr.height / 256f);
            starsFar.uvRect = new Rect(0f, 0f, vr.width / 512f, vr.height / 512f);
        }

        bool inside = RectTransformUtility.ScreenPointToLocalPointInRectangle(treeViewport, Input.mousePosition, null, out Vector2 mouseLocal)
                      && vr.Contains(mouseLocal);
        Vector2 target = Vector2.zero;
        if (inside)
            target = new Vector2(Mathf.Clamp(mouseLocal.x / Mathf.Max(1f, vr.width * 0.5f), -1f, 1f),
                                 Mathf.Clamp(mouseLocal.y / Mathf.Max(1f, vr.height * 0.5f), -1f, 1f));
        mouseSmooth = Vector2.Lerp(mouseSmooth, target, 1f - Mathf.Exp(-4f * dt));
        if (backLayer != null) backLayer.anchoredPosition = mouseSmooth * -10f;
        if (orbitLayer != null)
        {
            orbitLayer.anchoredPosition = mouseSmooth * -18f;
            orbitLayer.localRotation = Quaternion.Euler(0f, 0f, Mathf.Repeat(now * 1.5f, 360f));
        }
        if (orbitLayer2 != null)
        {
            orbitLayer2.anchoredPosition = mouseSmooth * -26f;
            orbitLayer2.localRotation = Quaternion.Euler(0f, 0f, -Mathf.Repeat(now * 0.9f, 360f));
        }
        if (spotlight != null)
        {
            spotPos = Vector2.Lerp(spotPos, inside ? mouseLocal : Vector2.zero, 1f - Mathf.Exp(-10f * dt));
            spotlight.rectTransform.anchoredPosition = spotPos;
            float sa = inside ? 0.07f : 0.03f;
            float ca = spotlight.color.a;
            if (Mathf.Abs(ca - sa) > 0.002f) spotlight.color = Fade(spotlight.color, Mathf.MoveTowards(ca, sa, dt * 0.2f));
        }

        glowDim = Mathf.MoveTowards(glowDim, hoveredNode != null ? 0.45f : 1f, dt * 4f);
        if (glowPulseGroup != null) glowPulseGroup.alpha = (0.55f + 0.45f * Mathf.Sin(now * 2.6f)) * glowDim;
        if (glowStillGroup != null) glowStillGroup.alpha = glowDim;

        for (int i = 0; i < activeNodes.Count; i++)
        {
            var an = activeNodes[i];
            if (an.spinner == null) continue;
            an.spinner.rectTransform.localRotation = Quaternion.Euler(0f, 0f, -Mathf.Repeat(now * 160f, 360f));
            if (an.order != null) an.progress.fillAmount = an.order.Progress01;
        }
        for (int i = 0; i < activeRows.Length; i++)
        {
            var ar = activeRows[i];
            if (ar == null || ar.order == null || !ar.go.activeSelf) continue;
            ar.fill.rectTransform.anchorMax = new Vector2(ar.order.Progress01, 1f);
        }

        for (int i = scaling.Count - 1; i >= 0; i--)
        {
            var sn = scaling[i];
            if (sn.holder == null) { scaling.RemoveAt(i); continue; }
            sn.scale = Mathf.Lerp(sn.scale, sn.scaleTarget, 1f - Mathf.Exp(-14f * dt));
            if (Mathf.Abs(sn.scale - sn.scaleTarget) < 0.002f) { sn.scale = sn.scaleTarget; scaling.RemoveAt(i); }
            sn.holder.localScale = new Vector3(sn.scale, sn.scale, 1f);
        }

        if (dimAnimating)
        {
            bool settled = true;
            float k = 1f - Mathf.Exp(-12f * dt);
            for (int i = 0; i < nodes.Count; i++)
            {
                var dn = nodes[i];
                if (dn.group == null) continue;
                float na = Mathf.Lerp(dn.group.alpha, dn.alphaTarget, k);
                if (Mathf.Abs(na - dn.alphaTarget) < 0.01f) na = dn.alphaTarget; else settled = false;
                dn.group.alpha = na;
            }
            if (settled) dimAnimating = false;
        }

        for (int i = bursts.Count - 1; i >= 0; i--)
        {
            var b = bursts[i];
            float f = (now - b.t0) / 0.9f;
            if (f >= 1f || b.ring == null || b.flash == null)
            {
                if (b.ring != null) Destroy(b.ring.gameObject);
                if (b.flash != null) Destroy(b.flash.gameObject);
                bursts.RemoveAt(i);
                continue;
            }
            float e = 1f - (1f - f) * (1f - f);
            float rs = 1f + 1.9f * e;
            b.ring.rectTransform.localScale = new Vector3(rs, rs, 1f);
            b.ring.color = Fade(b.ring.color, 1f - f);
            float fs = 0.6f + 0.9f * e;
            b.flash.rectTransform.localScale = new Vector3(fs, fs, 1f);
            b.flash.color = Fade(b.flash.color, 0.9f * (1f - f) * (1f - f));
        }
    }

    // A ring that blows outward and a flash, then the node pops from 1.45x back to size.
    void SpawnBurst(TreeNode n)
    {
        if (fxLayer == null) return;
        var col = Color.Lerp(PoolColor(n.tech.Pool), Color.white, 0.35f);
        var flash = Img(fxLayer, "BurstFlash", TechIcons.Glow, col, 170f);
        flash.rectTransform.anchoredPosition = n.pos;
        var ring = Img(fxLayer, "BurstRing", TechIcons.Ring, col, RingSize);
        ring.rectTransform.anchoredPosition = n.pos;
        bursts.Add(new Burst { ring = ring, flash = flash, t0 = Time.unscaledTime });
        n.scale = 1.45f; n.scaleTarget = 1f;
        if (n.holder != null) n.holder.localScale = new Vector3(n.scale, n.scale, 1f);
        if (!scaling.Contains(n)) scaling.Add(n);
    }

    // ---- The "Researching:" bar over the tree: one row per running project (up to three) ----
    void BuildActiveBar(Transform parent)
    {
        activeBar = UIFactory.NewUI(parent, "Researching").GetComponent<RectTransform>();
        activeBar.anchorMin = activeBar.anchorMax = new Vector2(0f, 1f);
        activeBar.pivot = new Vector2(0f, 1f);
        activeBar.sizeDelta = new Vector2(560f, 42f);
        activeBar.anchoredPosition = new Vector2(8f, -6f);
        var back = activeBar.gameObject.AddComponent<Image>();
        back.color = new Color(0.03f, 0.05f, 0.09f, 0.78f);
        back.raycastTarget = false;

        for (int i = 0; i < activeRows.Length; i++)
        {
            var row = UIFactory.NewUI(activeBar, "Row" + i).GetComponent<RectTransform>();
            row.anchorMin = new Vector2(0f, 1f); row.anchorMax = new Vector2(1f, 1f); row.pivot = new Vector2(0.5f, 1f);
            row.sizeDelta = new Vector2(-12f, 28f); row.anchoredPosition = new Vector2(0f, -6f - i * 30f);

            var ic = Img(row, "Icon", TechIcons.Disc, Color.white, 26f);
            var irt = ic.rectTransform;
            irt.anchorMin = irt.anchorMax = new Vector2(0f, 0.5f);
            irt.anchoredPosition = new Vector2(19f, 0f);

            var lab = UIFactory.Text(row, "", UITheme.SmallSize, UITheme.Text, TextAlignmentOptions.Left);
            lab.textWrappingMode = TextWrappingModes.NoWrap;
            lab.overflowMode = TextOverflowModes.Ellipsis;
            var lrt = lab.rectTransform;
            lrt.anchorMin = new Vector2(0f, 1f); lrt.anchorMax = new Vector2(1f, 1f); lrt.pivot = new Vector2(0f, 1f);
            lrt.sizeDelta = new Vector2(-40f, 17f); lrt.anchoredPosition = new Vector2(38f, 0f);

            var track = UIFactory.Panel(row, "Track", UITheme.TrackBg);
            track.raycastTarget = false;
            var trt = track.rectTransform;
            trt.anchorMin = new Vector2(0f, 0f); trt.anchorMax = new Vector2(1f, 0f); trt.pivot = new Vector2(0f, 0f);
            trt.sizeDelta = new Vector2(-40f, 6f); trt.anchoredPosition = new Vector2(38f, 2f);
            var fill = UIFactory.Panel(track.transform, "Fill", UITheme.Good);
            fill.raycastTarget = false;
            var frt = fill.rectTransform;
            frt.anchorMin = Vector2.zero; frt.anchorMax = new Vector2(0f, 1f);
            frt.offsetMin = Vector2.zero; frt.offsetMax = Vector2.zero;

            activeRows[i] = new ActiveRow { go = row.gameObject, icon = ic, fill = fill, label = lab };
            row.gameObject.SetActive(false);
        }

        activeIdle = UIFactory.Text(activeBar, "", UITheme.SmallSize, UITheme.SubText, TextAlignmentOptions.Left);
        UIFactory.Stretch(activeIdle.rectTransform, 10, 8, 4, 4);
    }

    void UpdateActiveBar()
    {
        if (activeBar == null || activeIdle == null) return;
        int shown = 0, running = 0;
        foreach (var ro in TechManager.Queue) if (ro.Active && ro.Def != null) running++;
        foreach (var o in TechManager.Queue)
        {
            if (!o.Active) continue;
            var t = o.Def;
            if (t == null) continue;
            if (shown >= activeRows.Length) break;
            var row = activeRows[shown];
            shown++;
            if (!row.go.activeSelf) row.go.SetActive(true);
            row.order = o;
            var sp = TechIcons.Get(t);
            row.icon.sprite = sp != null ? sp : TechIcons.Disc;
            row.fill.color = Color.Lerp(UITheme.Good, PoolColor(t.Pool), 0.35f);
            bool known = etaById.TryGetValue(t.id, out float eta);
            string txt = (shown == 1 ? "<color=#9FB4C8>Researching:</color> " : "") +
                         $"{GameHUD.PoolTag(t.Pool)} <b>{t.name}</b>  <color=#4DFF6E>{Mathf.FloorToInt(o.Progress01 * 100f)}%</color>" +
                         (known ? $" · <b>{DaysText(eta)}</b> left" : "");
            if (shown == activeRows.Length && running > shown) txt += $"  <color=#9FB4C8>+{running - shown} more</color>";
            if (row.label.text != txt) row.label.text = txt;
        }
        for (int i = shown; i < activeRows.Length; i++)
            if (activeRows[i].go.activeSelf) { activeRows[i].go.SetActive(false); activeRows[i].order = null; }

        string idle = shown > 0 ? ""
            : TechManager.Queue.Count > 0
                ? "<color=#FFBF4D>Research queue waiting</color> — for capacity or a prerequisite (see the queue on the right)"
                : TechManager.Plan.Count > 0
                    ? "<color=#FFBF40>Research plan waiting</color> — " + PlanHeadText()
                    : "Nothing being researched — <b>glowing</b> technologies can be queued now (double-click one)";
        if (activeIdle.text != idle) activeIdle.text = idle;
        float hgt = shown > 0 ? 10f + shown * 30f : 30f;
        if (Mathf.Abs(activeBar.sizeDelta.y - hgt) > 0.5f) activeBar.sizeDelta = new Vector2(activeBar.sizeDelta.x, hgt);
    }

    // ---- Pan / zoom ----

    void OnTreeScroll(PointerEventData e)
    {
        if (treeContent == null) return;
        float s0 = zoomTarget > 0f ? zoomTarget : treeContent.localScale.x;
        // Clamped: the new Input System reports ±120 per notch where the old one reports ±1.
        float steps = Mathf.Clamp(e.scrollDelta.y, -3f, 3f);
        float s1 = Mathf.Clamp(s0 * Mathf.Pow(1.18f, steps), MinZoom, MaxZoom);
        if (Mathf.Approximately(s0, s1)) return;
        // Zoom about the cursor: the tree point under it stays under it (StepZoom eases there).
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(treeViewport, e.position, e.enterEventCamera, out Vector2 m))
            m = Vector2.zero;
        zoomTarget = s1;
        zoomAnchor = m;
        treeScroll.StopMovement();
    }

    /// Ease the tree's scale toward zoomTarget, keeping the tree point under zoomAnchor fixed.
    void StepZoom()
    {
        if (zoomTarget <= 0f || treeContent == null) return;
        float s0 = treeContent.localScale.x;
        float s1 = Mathf.Abs(s0 - zoomTarget) < 0.002f
            ? zoomTarget
            : Mathf.Lerp(s0, zoomTarget, 1f - Mathf.Exp(-16f * Time.unscaledDeltaTime));
        Vector2 under = (zoomAnchor - treeContent.anchoredPosition) / s0;
        treeContent.localScale = new Vector3(s1, s1, 1f);
        treeContent.anchoredPosition = zoomAnchor - under * s1;
        if (s1 == zoomTarget) zoomTarget = -1f;
    }

    // Centre on the Starting Tech circle at a zoom that shows the first few rings legibly. Deferred while
    // the viewport has no size yet (the frame the window opens in).
    void FitTree()
    {
        if (treeViewport == null || treeContent == null) return;
        var vp = treeViewport.rect;
        float view = Mathf.Min(vp.width, vp.height);
        if (view < 50f) { needsFit = true; return; }
        // The centre and the first two rings, at a scale the node names stay readable at (below ~0.6
        // the 11pt labels shrink past legibility; the wheel zooms out for the overview).
        float fitR = ringRadii.Count == 0 ? 400f : ringRadii[Mathf.Min(1, ringRadii.Count - 1)] + 110f;
        float s = Mathf.Clamp(view / (2f * fitR), 0.6f, 1f);
        zoomTarget = -1f;
        treeContent.localScale = new Vector3(s, s, 1f);
        treeContent.anchoredPosition = Vector2.zero;
        treeScroll.StopMovement();
        needsFit = false;
    }

    // Unrestricted scrolling (Clamped snaps a zoomed-out tree to an edge), so keep the tree in reach here.
    void ClampPan()
    {
        if (treeContent == null) return;
        float lim = (treeRadius + 120f) * treeContent.localScale.x;
        var p = treeContent.anchoredPosition;
        var c = new Vector2(Mathf.Clamp(p.x, -lim, lim), Mathf.Clamp(p.y, -lim, lim));
        if (c != p) { treeContent.anchoredPosition = c; treeScroll.StopMovement(); }
    }

    // ---- Hover: grow the node, trace its whole line (every prerequisite back to the root, and what it
    // unlocks next), make that chain's links flow brightly, and dim everything else ----
    void SetHovered(TreeNode n, bool on)
    {
        if (n == null || n.holder == null) return;
        if (!on && hoveredNode != n) return;
        if (on && hoveredNode != null && hoveredNode != n)
        {
            hoveredNode.scaleTarget = 1f;
            if (!scaling.Contains(hoveredNode)) scaling.Add(hoveredNode);
        }
        hoveredNode = on ? n : null;
        n.scaleTarget = on ? 1.2f : 1f;
        if (!scaling.Contains(n)) scaling.Add(n);
        if (on) n.holder.SetAsLastSibling();   // above its neighbours' labels while enlarged

        chain.Clear(); kids.Clear();
        if (on)
        {
            AddAncestors(n);
            foreach (var c in nodes) if (c.parents.Contains(n)) kids.Add(c);
        }
        foreach (var m in nodes)
            m.alphaTarget = !on || chain.Contains(m) || kids.Contains(m) ? 1f : 0.28f;
        dimAnimating = true;
        foreach (var lk in links)
            StyleLink(lk, on && (lk.src == n || (chain.Contains(lk.dst) && (lk.src == null || chain.Contains(lk.src)))));
    }

    void AddAncestors(TreeNode n)
    {
        if (!chain.Add(n)) return;
        foreach (var p in n.parents) AddAncestors(p);
    }

    void StyleLink(Link lk, bool hot)
    {
        if (lk.line == null) return;
        bool dimmed = hoveredNode != null && !hot;
        lk.line.color = hot ? Fade(Color.Lerp(lk.flowCol, Color.white, 0.3f), 0.95f)
                      : dimmed ? Fade(lk.idle, lk.idle.a * 0.4f) : lk.idle;
        var sd = lk.line.rectTransform.sizeDelta;
        lk.line.rectTransform.sizeDelta = new Vector2(sd.x, hot ? 3f : 2f);
        if (lk.flow == null) return;
        lk.flow.enabled = hot || lk.flowing;
        lk.flow.material = hot ? hotMat : flowMat;
        lk.flow.color = hot ? Fade(Color.Lerp(lk.flowCol, Color.white, 0.4f), 1f)
                      : dimmed ? Fade(lk.flowCol, 0.25f) : lk.flowCol;
    }

    // ---- Selection / queueing from the tree ----

    void OnNodeClicked(string id)
    {
        var sa = SimpleAudio.Instance;
        if (sa != null) sa.PlayClick();
        if (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift))
        {
            lastClickId = null;
            TogglePlan(id);
            Select(id);
            return;
        }
        bool dbl = id == lastClickId && Time.unscaledTime - lastClickTime < 0.35f;
        lastClickId = dbl ? null : id;
        lastClickTime = Time.unscaledTime;
        if (dbl) ToggleQueue(id);
        Select(id);
    }

    void Select(string id)
    {
        selectedId = id;
        lastSig = null;          // the side panel's detail card follows the selection
        nodeRefreshAt = 0f;      // and the white border moves now, not in a quarter second
    }

    // Double-click / right-click / the card's button: queue it when it can be bought now; otherwise plan it
    // (with its missing prerequisite path). A second use takes it back off the queue or the plan.
    void ToggleQueue(string id)
    {
        if (IsMysteryNode(id)) return;   // a "?" can be looked at, not bought or planned
        var tq = TechDatabase.Get(id);
        string qmsg = null;
        if (TechManager.IsQueued(id)) PlayerCommands.ResearchRemoveAt(TechManager.QueuePosition(id));
        else if (tq != null && TechManager.CanQueue(tq, out _)) PlayerCommands.ResearchEnqueue(id);
        else if (TechManager.IsPlanned(id)) PlayerCommands.ResearchUnplan(id, out qmsg);
        else PlayerCommands.ResearchPlan(id, out qmsg);
        if (qmsg != null) SetPlanMessage(qmsg);
        lastQueueSig = null;
        nodeRefreshAt = 0f;
    }

    // Shift+click: the plan only — add it (with its path) or take it off.
    void TogglePlan(string id)
    {
        if (IsMysteryNode(id)) return;
        string pmsg;
        if (TechManager.IsPlanned(id)) PlayerCommands.ResearchUnplan(id, out pmsg);
        else if (TechManager.IsQueued(id)) pmsg = "Already in the research queue.";
        else PlayerCommands.ResearchPlan(id, out pmsg);
        if (pmsg != null) SetPlanMessage(pmsg);
        nodeRefreshAt = 0f;
    }

    void SetPlanMessage(string msg)
    {
        planMessage = msg;
        planMessageUntil = Time.unscaledTime + 8f;
    }

    // =====================================================================================================
    // SIDE PANEL
    // =====================================================================================================

    // Everything the old per-tech card showed, plus what the tree can't: requirements one by one, what it
    // leads to, debris insight, its twin, and the live cost / time at current income.
    void BuildDetailCard()
    {
        var card = UIFactory.Panel(list, "SelectedTech", new Color(0.08f, 0.12f, 0.19f, 0.98f));
        var vlg = card.gameObject.AddComponent<VerticalLayoutGroup>();
        vlg.padding = new RectOffset(9, 9, 7, 7); vlg.spacing = 3;
        vlg.childControlWidth = true; vlg.childControlHeight = true; vlg.childForceExpandWidth = true;
        var fit = card.gameObject.AddComponent<ContentSizeFitter>(); fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        var t = TechDatabase.Get(selectedId);
        bool shown = InView(t, out bool selMystery);
        if (shown && selMystery) { BuildMysteryCard(card.transform, t); return; }
        if (t == null || !shown)
        {
            UIFactory.WrapText(card.transform, "<b>SELECTED TECHNOLOGY</b>", UITheme.SmallSize, UITheme.Accent);
            UIFactory.WrapText(card.transform,
                "Click a technology in the tree to see what it does and needs, and to queue it. Double-click or right-click a technology to queue it — or, if it can't be bought yet, to add it (and the techs it needs) to your research plan. Shift+click plans it.",
                UITheme.SmallSize, UITheme.SubText);
            return;
        }

        bool done = TechManager.IsResearched(t.id);
        // Emblem + name: the same procedural icon the tree node wears (TechIcons).
        var head = UIFactory.NewUI(card.transform, "Head");
        var hlg = head.AddComponent<HorizontalLayoutGroup>();
        hlg.spacing = 8; hlg.childControlWidth = true; hlg.childControlHeight = true;
        hlg.childForceExpandWidth = false; hlg.childForceExpandHeight = false; hlg.childAlignment = TextAnchor.MiddleLeft;
        UIFactory.AddLayout(head, 60);
        var emblem = UIFactory.Panel(head.transform, "Emblem", Color.white);
        emblem.sprite = TechIcons.GetNow(t);
        emblem.preserveAspect = true;
        emblem.raycastTarget = false;
        var ele = emblem.gameObject.AddComponent<LayoutElement>();
        ele.preferredWidth = 60; ele.minWidth = 60; ele.preferredHeight = 60; ele.minHeight = 60; ele.flexibleWidth = 0;
        var title = UIFactory.Text(head.transform, $"<b>{t.name}</b>", UITheme.HeaderSize, done ? UITheme.Good : PoolColor(t.Pool), TextAlignmentOptions.Left);
        var tle = title.gameObject.AddComponent<LayoutElement>();
        tle.flexibleWidth = 1; tle.preferredHeight = 60;
        // Capacity cost sits alongside the point cost: it's what decides whether this can run beside
        // your other projects or needs the laboratories to itself.
        UIFactory.WrapText(card.transform,
            $"{GameHUD.PoolTag(t.Pool)} {t.Pool} <color=#9FB4C8>· {BranchName(t.branch)} · Tier {t.tier} · {t.cost} RP ·</color> " +
            $"<color=#8FD0FF>{t.CapacityCost} capacity</color>", UITheme.SmallSize, UITheme.Text);
        if (t.milestone)
            UIFactory.WrapText(card.transform, $"<color=#{MilestoneHex}><b>MILESTONE</b> — a breakthrough: researching it is announced to the whole empire.</color>",
                UITheme.SmallSize, UITheme.Text);

        if (!string.IsNullOrEmpty(t.desc)) UIFactory.WrapText(card.transform, t.desc, UITheme.SmallSize, UITheme.Text);
        string eff = EffectSummary(t);
        if (!string.IsNullOrEmpty(eff)) UIFactory.WrapText(card.transform, $"<color=#8FD0FF>Effects:</color> {eff}", UITheme.SmallSize, UITheme.Text);
        if (!string.IsNullOrEmpty(t.unlockNote)) UIFactory.WrapText(card.transform, $"<color=#C9A94D>{t.unlockNote}</color>", UITheme.SmallSize, UITheme.SubText);
        if (t.hidden && !TechDiscovery.IsTracked(t.id))
            UIFactory.WrapText(card.transform, "<color=#D58CFF>Rare discovery</color>" +
                (string.IsNullOrEmpty(t.revealHint) ? "" : " — " + t.revealHint), UITheme.SmallSize, UITheme.SubText);
        BuildSecretBlock(card.transform, t);   // secret techs v2: how it was discovered (and, in Dev, the route)

        var twin = TechDatabase.Get(TechContent.TwinOf(t.id));
        if (twin != null)
            UIFactory.WrapText(card.transform,
                $"<color=#9FB4C8>Same discovery as</color> <b>{twin.name}</b> {GameHUD.PoolTag(twin.Pool)}" +
                $"{(TechManager.IsResearched(twin.id) ? " <color=#4DFF6E>(researched)</color>" : "")}" +
                "<color=#9FB4C8> — finishing either completes the other when its own requirements are met and it costs " +
                "no more than 1.5×; otherwise it gives the other insight (a discount).</color>",
                UITheme.SmallSize, UITheme.SubText);

        if (!done)
        {
            var req = new List<string>();
            foreach (var p in t.prereqs)
            {
                var pt = TechDatabase.Get(p);
                string pname = pt != null && TechManager.IsVisible(pt) ? pt.name : "an undiscovered technology";
                req.Add($"<color=#{(TechManager.IsResearched(p) ? "4DFF6E" : "FF6659")}>{pname}</color>");
            }
            if (t.minEmpireLevel > 1)
                req.Add($"<color=#{(EmpireTech.Level >= t.minEmpireLevel ? "4DFF6E" : "FF6659")}>Empire Tech Level {t.minEmpireLevel}</color>");
            if (t.reqOre != OreType.None && TechManager.OreGateActive)   // ores off: the gate is skipped (tech tree v2)
                req.Add($"<color=#{(ResearchManager.IsDiscovered(t.reqOre) ? "4DFF6E" : "FF6659")}>{OreDatabase.Get(t.reqOre).displayName} discovered</color>");
            if (t.reqSchematics > 0)
                req.Add($"<color=#{(AncientLore.SchematicsFound >= t.reqSchematics ? "4DFF6E" : "FF6659")}>" +
                        $"{t.reqSchematics} ancient schematic(s) ({AncientLore.SchematicsFound}/{t.reqSchematics})</color>");
            UIFactory.WrapText(card.transform, "<color=#9FB4C8>Requires:</color> " + (req.Count == 0 ? "nothing — a root technology" : string.Join(", ", req)),
                UITheme.SmallSize, UITheme.Text);
        }

        var leads = new List<string>();
        foreach (var o in TechDatabase.All)
            if (TechManager.IsVisible(o) && System.Array.IndexOf(o.prereqs, t.id) >= 0) leads.Add(o.name);
        if (leads.Count > 0)
            UIFactory.WrapText(card.transform, "<color=#9FB4C8>Leads to:</color> " + string.Join(", ", leads), UITheme.SmallSize, UITheme.Text);

        if (done) { UIFactory.WrapText(card.transform, "<color=#4DFF6E>Researched</color>", UITheme.SmallSize, UITheme.Good); return; }

        float ins = TechManager.InsightOf(t.id);
        if (ins > 0f)
            UIFactory.WrapText(card.transform,
                $"<color=#C9A94D>Insight:</color> {ins * 100f:0}% already studied (debris, anomalies or its twin) — " +
                $"queueing costs {TechManager.PriceOf(t)} instead of {t.cost}.", UITheme.SmallSize, UITheme.Text);

        var cost = UIFactory.WrapText(card.transform, "", UITheme.SmallSize, UITheme.Text);
        dynamics.Add(new DynamicButton { button = null, label = cost, evaluate = () => (true, CostLine(t)) });

        // What "Plan path" would add, live (the queue and plan change under it).
        var pathLine = UIFactory.WrapText(card.transform, "", UITheme.SmallSize, UITheme.Text);
        dynamics.Add(new DynamicButton { button = null, label = pathLine, evaluate = () => (true, PlanPathLine(t)) });

        // One button whose caption follows the live state: queue it, or (once queued) drop it.
        // Evaluated every frame in place, so a ticking research bank never rebuilds the panel.
        var id = t.id;
        var qbtn = UIFactory.Button(card.transform, "", () => ToggleQueue(id), 30);
        dynamics.Add(new DynamicButton
        {
            button = qbtn, label = qbtn.GetComponentInChildren<TMP_Text>(),
            evaluate = () =>
            {
                var order = TechManager.Find(id);
                if (order != null)
                {
                    int pos = TechManager.QueuePosition(id) + 1;
                    return (true, order.Active ? $"Researching now (#{pos}) — abandon" : $"Queued (#{pos}) — remove");
                }
                bool can = TechManager.CanQueue(t, out string reason);
                if (can) return (true, $"Queue now ({ResourceIcons.Tag(ResourceIcons.Of(t.Pool))}{TechManager.PriceOf(t)} {GameHUD.PoolShort(t.Pool)} · {t.CapacityCost} capacity)");
                int ppos = TechManager.PlanPosition(id);
                if (ppos >= 0) return (true, $"Planned #{ppos + 1} — remove from plan");
                if (!TechManager.CanPlan(t, out string planReason)) return (false, $"Locked — {planReason}");
                int pathN = TechManager.PlanPathPreview(t, pathPreview);
                return (true, pathN > 1 ? $"Plan path ({pathN} techs)" : "Add to plan");
            }
        });
    }

    static string CostLine(Tech t)
    {
        int price = TechManager.PriceOf(t);
        int have = ResearchManager.PoolPoints(t.Pool);
        float inc = ResearchManager.IncomePerSecond(t.Pool);
        string earn = have >= price ? "<color=#4DFF6E>affordable now</color>"
                                    : $"<color=#FF6659>short {price - have}</color> — {TimeAtIncome(t.Pool, price - have)} to earn";
        return $"<color=#9FB4C8>Cost:</color> {GameHUD.PoolTag(t.Pool)} <b>{price}</b> " +
               $"<color=#9FB4C8>(have {have} · +{inc:0.0}/day)</color> · {earn}\n" +
               $"<color=#9FB4C8>Research time:</color> <b>{DaysText(ResearchSeconds(t))}</b> once started " +
               $"<color=#9FB4C8>(paid up front; uses {t.CapacityCost} of {TechManager.TotalCapacity} capacity)</color>";
    }

    // ---- Dev Mode: the whole tree, on a switch ----
    //
    // Only exists in Dev Mode, and deliberately sits in this window rather than on the HUD: it is a
    // research cheat, and the place you find out what it did is the research window.
    void BuildDevPanel()
    {
        if (!GameMode.DevMode) return;

        var card = UIFactory.Panel(list, "DevTech", new Color(0.20f, 0.11f, 0.05f, 0.98f));
        var vlg = card.gameObject.AddComponent<VerticalLayoutGroup>();
        vlg.padding = new RectOffset(9, 9, 7, 7); vlg.spacing = 4;
        vlg.childControlWidth = true; vlg.childControlHeight = true; vlg.childForceExpandWidth = true;
        var fit = card.gameObject.AddComponent<ContentSizeFitter>(); fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        UIFactory.WrapText(card.transform, "<b>DEV MODE</b>", UITheme.SmallSize, UITheme.Warn);

        UIFactory.Toggle(card.transform, "Grant every technology", DevCheats.AllTechGranted,
                         on => { DevCheats.SetAllTech(on); lastSig = null; lastQueueSig = null; lastTreeSig = null; });

        UIFactory.WrapText(card.transform,
            "<size=10><color=#9FB4C8>A real grant — every building, hull and terraforming option in the " +
            "game unlocks for as long as it is on. Switching it off puts back exactly the technologies " +
            "and research queue you had before, and leaving Dev Mode switches it off for you. Not saved: " +
            "a save taken with this up records the technologies you actually earned.</color></size>",
            UITheme.SmallSize, UITheme.SubText);

        // ---- Manual resource grants ----
        //
        // Dev Mode no longer floods the economy — both modes run the same stockpile at the same costs,
        // which is the only way Dev Mode is any use for testing something economic. These are the hand
        // on the tap instead: take what you need, and keep it when you go back to normal play.
        UIFactory.WrapText(card.transform, "<b>GRANT RESOURCES</b>", UITheme.SmallSize, UITheme.Warn);

        foreach (float step in DevCheats.GrantSteps)
        {
            float amount = step;   // captured per iteration — a shared loop variable would give every
                                   // button the last value
            UIFactory.Button(card.transform, $"+{Short(amount)} of every resource",
                             () => DevCheats.GrantAll(amount), 26);
        }

        UIFactory.Button(card.transform, "+100,000 research points",
                         () => DevCheats.GrantResearchPoints(100_000), 26);
        UIFactory.Button(card.transform, "Empty the stockpile (back to zero)",
                         () => DevCheats.ClearStock(), 26);

        UIFactory.WrapText(card.transform,
            "<size=10><color=#9FB4C8>Granted resources ignore the storage ceiling and are then ordinary " +
            "stock — spendable, saved, and still yours when you leave Dev Mode. Dev Mode does not change " +
            "your balances on its own.</color></size>",
            UITheme.SmallSize, UITheme.SubText);
    }

    static string Short(float v) =>
        v >= 1_000_000f ? $"{v / 1_000_000f:0.#}M" : v >= 1_000f ? $"{v / 1_000f:0.#}k" : $"{v:0}";

    // ---- Research queue: the laboratory twin of the shipyard stocks ----
    // Your research centres pool their capacity; each project occupies its own share while it's being
    // studied. So several small technologies can run side by side, or one huge project can take the lot.
    void BuildResearchQueuePanel()
    {
        var card = UIFactory.Panel(list, "ResQueue", new Color(0.09f, 0.15f, 0.22f, 0.98f));
        var vlg = card.gameObject.AddComponent<VerticalLayoutGroup>();
        vlg.padding = new RectOffset(9, 9, 7, 7); vlg.spacing = 4;
        vlg.childControlWidth = true; vlg.childControlHeight = true; vlg.childForceExpandWidth = true;
        var fit = card.gameObject.AddComponent<ContentSizeFitter>(); fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        UIFactory.WrapText(card.transform, "<b>RESEARCH QUEUE</b>", UITheme.SmallSize, UITheme.Accent);

        // Capacity readout — the research-side twin of the shipyard's build power line.
        var cap = UIFactory.WrapText(card.transform, "", UITheme.SmallSize, UITheme.Text);
        dynamics.Add(new DynamicButton
        {
            button = null, label = cap,
            evaluate = () =>
            {
                int total = TechManager.TotalCapacity, used = TechManager.UsedCapacity;
                string hex = ColorUtility.ToHtmlStringRGB(used >= total ? UITheme.Warn : UITheme.Good);
                int labs = ResearchCapacity.PlayerLabCount();
                return (true, $"Research Capacity: <color=#{hex}><b>{total - used}</b> free</color> of <b>{total}</b>" +
                              $"   <color=#9FB4C8>({used} in use · {labs} research centre(s) pooling)</color>");
            }
        });

        // Global pause / clear.
        var row = UIFactory.NewUI(card.transform, "Row"); UIFactory.AddLayout(row, 28);
        var h = row.AddComponent<HorizontalLayoutGroup>(); h.spacing = 6; h.childControlWidth = true; h.childControlHeight = true; h.childForceExpandWidth = true;
        var pauseAll = UIFactory.Button(row.transform, "Pause All", () => { PlayerCommands.ResearchPauseAll(!TechManager.Paused); }, 26);
        dynamics.Add(new DynamicButton
        {
            button = pauseAll, label = pauseAll.GetComponentInChildren<TMP_Text>(),
            evaluate = () => (true, TechManager.Paused ? "Resume All" : "Pause All")
        });
        UIFactory.Button(row.transform, "Clear Queue (refunds RP)", () => { TechManager.ClearQueue(); lastQueueSig = null; }, 26);

        queueHolder = UIFactory.NewUI(card.transform, "QueueRows").GetComponent<RectTransform>();
        var qv = queueHolder.gameObject.AddComponent<VerticalLayoutGroup>();
        qv.spacing = 4; qv.childControlWidth = true; qv.childControlHeight = true; qv.childForceExpandWidth = true;
        var qfit = queueHolder.gameObject.AddComponent<ContentSizeFitter>(); qfit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        BuildQueueRows();
    }

    void BuildQueueRows()
    {
        if (queueHolder == null) return;
        rows.Clear();
        for (int i = queueHolder.childCount - 1; i >= 0; i--) Destroy(queueHolder.GetChild(i).gameObject);

        if (TechManager.Queue.Count == 0)
        {
            UIFactory.WrapText(queueHolder, "Nothing queued. Research is funded by your Research Points over time — pick a technology in the tree and queue it.", UITheme.SmallSize, UITheme.SubText);
            lastQueueSig = QueueSig();
            return;
        }

        foreach (var o in TechManager.Queue) BuildQueueRow(o);
        lastQueueSig = QueueSig();
    }

    void BuildQueueRow(ResearchOrder order)
    {
        var t = order.Def; if (t == null) return;

        var card = UIFactory.Panel(queueHolder, "QRow", UITheme.RowBg);
        var rt = card.rectTransform;
        UIFactory.AddLayout(card.gameObject, 44);
        var hl = card.gameObject.AddComponent<HorizontalLayoutGroup>();
        hl.padding = new RectOffset(4, 4, 4, 4); hl.spacing = 6;
        hl.childControlWidth = true; hl.childControlHeight = true;
        hl.childForceExpandWidth = false; hl.childAlignment = TextAnchor.MiddleLeft;

        QueueDragHandle.Attach(card.transform, rt,
            () => TechManager.QueuePosition(order.id),
            (from, to) => { PlayerCommands.ResearchMove(from, to); ResyncRowOrder(); },
            () => { });

        var qicon = UIFactory.Panel(card.transform, "Emblem", Color.white);
        qicon.sprite = TechIcons.GetNow(t);
        qicon.preserveAspect = true;
        qicon.raycastTarget = false;
        var qile = qicon.gameObject.AddComponent<LayoutElement>();
        qile.preferredWidth = 34; qile.minWidth = 34; qile.preferredHeight = 34; qile.flexibleWidth = 0;

        var mid = UIFactory.NewUI(card.transform, "Mid");
        var mle = mid.AddComponent<LayoutElement>(); mle.flexibleWidth = 1;
        var mv = mid.AddComponent<VerticalLayoutGroup>();
        mv.spacing = 2; mv.childControlWidth = true; mv.childControlHeight = true; mv.childForceExpandWidth = true;

        var label = UIFactory.Text(mid.transform, "", UITheme.SmallSize, UITheme.Text, TextAlignmentOptions.Left);
        UIFactory.AddLayout(label.gameObject, 16);

        var barHolder = UIFactory.NewUI(mid.transform, "Bar"); UIFactory.AddLayout(barHolder, 12);
        var track = UIFactory.Panel(barHolder.transform, "Track", UITheme.TrackBg);
        UIFactory.Stretch(track.rectTransform);
        var fill = UIFactory.Panel(track.transform, "Fill", UITheme.Good);
        var frt = fill.rectTransform;
        frt.anchorMin = new Vector2(0, 0); frt.anchorMax = new Vector2(0, 1);
        frt.offsetMin = Vector2.zero; frt.offsetMax = Vector2.zero;

        var pause = UIFactory.Button(card.transform, "||", () => { PlayerCommands.ResearchPauseOrder(order, !order.paused); }, 24);
        var ple = pause.GetComponent<LayoutElement>(); ple.preferredWidth = 34; ple.minWidth = 34; ple.flexibleWidth = 0;

        var cancel = UIFactory.Button(card.transform, "X", () => { PlayerCommands.ResearchRemove(order); lastQueueSig = null; }, 24);
        var cle = cancel.GetComponent<LayoutElement>(); cle.preferredWidth = 28; cle.minWidth = 28; cle.flexibleWidth = 0;

        rows.Add(new QueueRow
        {
            order = order, rt = rt, fill = fill, label = label,
            pauseLabel = pause.GetComponentInChildren<TMP_Text>()
        });
    }

    // After a drag reorders the model, re-sort the existing row objects instead of rebuilding them —
    // destroying the row under the cursor would kill the drag.
    void ResyncRowOrder()
    {
        foreach (var r in rows)
        {
            int idx = TechManager.QueuePosition(r.order.id);
            if (idx >= 0) r.rt.SetSiblingIndex(idx);
        }
        lastQueueSig = QueueSig();
    }

    void UpdateQueueRows()
    {
        foreach (var r in rows)
        {
            var o = r.order;
            var t = o.Def; if (t == null) continue;

            r.fill.rectTransform.anchorMax = new Vector2(o.Progress01, 1f);

            string state;
            Color barColor;
            switch (o.state)
            {
                case ResearchState.Researching:
                    state = $"<color=#4DFF6E>Researching</color> — {o.progress:F0}/{t.cost} RP" +
                            (etaById.TryGetValue(o.id, out float etaR) ? $" · <b>{DaysText(etaR)}</b> left" : "");
                    barColor = UITheme.Good; break;
                case ResearchState.Paused:
                    state = $"<color=#FFBF4D>Paused</color> at {o.Progress01 * 100f:F0}% — its {o.Cost} capacity went to the next project";
                    barColor = UITheme.Warn; break;
                case ResearchState.WaitingForPrereq:
                    state = "<color=#9FB4C8>Waiting</color> — its prerequisite is still being researched";
                    barColor = UITheme.SubText; break;
                case ResearchState.Impossible:
                    state = $"<color=#FF6659>Needs {o.Cost} capacity</color> — more than your laboratories can supply";
                    barColor = UITheme.Bad; break;
                default:
                    state = $"<color=#9FB4C8>Queued</color> — waiting for {o.Cost} research capacity" +
                            (etaById.TryGetValue(o.id, out float etaQ) ? $" · done in ~{DaysText(etaQ)}" : "");
                    barColor = UITheme.SubText; break;
            }
            r.fill.color = barColor;
            r.label.text = $"<b>{t.name}</b>  <size=10><color=#8FD0FF>{o.Cost}c</color></size>  <size=10>{state}</size>";
            if (r.pauseLabel != null) r.pauseLabel.text = o.paused ? "»" : "||";
        }
    }

    // =====================================================================================================
    // RESEARCH PLAN (2026-12-10) — the long-term order on top of the paid queue (TechManager.Plan).
    // Anything visible can be planned; TechManager.AdvancePlan moves entries into the queue (paying as
    // normal) as they become possible, never letting a later entry of a pool jump an earlier one that is
    // saving up points.
    // =====================================================================================================

    /// "Plan path (N techs): A → B → C" for the detail card, or "" when planning would add only the tech.
    string PlanPathLine(Tech t)
    {
        if (t == null || TechManager.IsResearched(t.id) || TechManager.IsQueued(t.id)) return "";
        int pos = TechManager.PlanPosition(t.id);
        if (pos >= 0)
            return $"<color=#{PlanHex}>Planned #{pos + 1}</color> — {TechManager.PlanWaitingReason(pos)}";
        if (!TechManager.CanPlan(t, out _)) return "";
        int count = TechManager.PlanPathPreview(t, pathPreview);
        if (count <= 1) return "";
        var sb = new System.Text.StringBuilder();
        sb.Append("<color=#").Append(PlanHex).Append(">Plan path (").Append(count).Append(" techs):</color> ");
        for (int i = 0; i < pathPreview.Count; i++)
        {
            var pt = TechDatabase.Get(pathPreview[i]);
            if (i > 0) sb.Append(" → ");
            sb.Append(pt != null ? pt.name : pathPreview[i]);
        }
        return sb.ToString();
    }

    /// The first plan entry and why it waits, for the idle "Researching:" bar.
    static string PlanHeadText()
    {
        if (TechManager.Plan.Count == 0) return "";
        var t = TechDatabase.Get(TechManager.Plan[0]);
        string why = TechManager.PlanWaitingReason(0);
        return (t != null ? "<b>" + t.name + "</b>" : TechManager.Plan[0]) + (string.IsNullOrEmpty(why) ? "" : ": " + why);
    }

    void BuildResearchPlanPanel()
    {
        var card = UIFactory.Panel(list, "ResPlan", new Color(0.16f, 0.12f, 0.05f, 0.98f));
        var vlg = card.gameObject.AddComponent<VerticalLayoutGroup>();
        vlg.padding = new RectOffset(9, 9, 7, 7); vlg.spacing = 4;
        vlg.childControlWidth = true; vlg.childControlHeight = true; vlg.childForceExpandWidth = true;
        var fit = card.gameObject.AddComponent<ContentSizeFitter>(); fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        // Hovering the panel draws the planned path on the tree (as the toggle does permanently).
        var hov = card.gameObject.AddComponent<TreeNodeHover>();
        hov.onEnter = () => { planPanelHovered = true; UpdatePlanPath(); };
        hov.onExit = () => { planPanelHovered = false; UpdatePlanPath(); };

        UIFactory.WrapText(card.transform, "<b>RESEARCH PLAN</b>", UITheme.SmallSize, PlanAmber);
        UIFactory.WrapText(card.transform,
            "<size=10><color=#9FB4C8>Your long-term order. Anything visible can be planned, affordable or not; planning a tech " +
            "brings the prerequisites it is missing. Each entry moves into the queue above (paid as usual) as soon as it can — " +
            "a later tech never takes the points an earlier one of the same pool is saving for. Shift+click a tech to plan it; " +
            "removing one also drops planned techs that can't be reached without it.</color></size>",
            UITheme.SmallSize, UITheme.SubText);

        var row = UIFactory.NewUI(card.transform, "PlanControls"); UIFactory.AddLayout(row, 28);
        var h = row.AddComponent<HorizontalLayoutGroup>(); h.spacing = 6; h.childControlWidth = true; h.childControlHeight = true; h.childForceExpandWidth = true;
        UIFactory.Toggle(row.transform, "Show path on tree", showPlanPath, on => { showPlanPath = on; UpdatePlanPath(); });
        UIFactory.Button(row.transform, "Clear Plan", () => { TechManager.ClearPlan(); SetPlanMessage("Plan cleared."); nodeRefreshAt = 0f; }, 26);

        var status = UIFactory.WrapText(card.transform, "", UITheme.SmallSize, PlanAmber);
        dynamics.Add(new DynamicButton
        {
            button = null, label = status,
            evaluate = () => (true, !string.IsNullOrEmpty(planMessage) && Time.unscaledTime < planMessageUntil ? "<size=10>" + planMessage + "</size>" : "")
        });

        planHolder = UIFactory.NewUI(card.transform, "PlanRows").GetComponent<RectTransform>();
        var pv = planHolder.gameObject.AddComponent<VerticalLayoutGroup>();
        pv.spacing = 3; pv.childControlWidth = true; pv.childControlHeight = true; pv.childForceExpandWidth = true;
        var pfit = planHolder.gameObject.AddComponent<ContentSizeFitter>(); pfit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        BuildPlanRows();
    }

    void BuildPlanRows()
    {
        lastPlanVersion = TechManager.PlanVersion;
        if (planHolder == null) return;
        planRows.Clear();
        for (int i = planHolder.childCount - 1; i >= 0; i--) Destroy(planHolder.GetChild(i).gameObject);

        if (TechManager.Plan.Count == 0)
        {
            UIFactory.WrapText(planHolder,
                "Nothing planned. Right-click a technology you can't afford yet, or Shift+click any technology, to plan it.",
                UITheme.SmallSize, UITheme.SubText);
        }
        else
            foreach (var pid in TechManager.Plan) BuildPlanRow(pid);
        UpdatePlanRows();
        planPathVersion = -1;   // redraw the path if it is showing
        UpdatePlanPath();
    }

    void BuildPlanRow(string planId)
    {
        var t = TechDatabase.Get(planId); if (t == null) return;
        string rowId = planId;

        var card = UIFactory.Panel(planHolder, "PRow", UITheme.RowBg);
        var rt = card.rectTransform;
        UIFactory.AddLayout(card.gameObject, 40);
        var hl = card.gameObject.AddComponent<HorizontalLayoutGroup>();
        hl.padding = new RectOffset(0, 4, 3, 3); hl.spacing = 5;
        hl.childControlWidth = true; hl.childControlHeight = true;
        hl.childForceExpandWidth = false; hl.childAlignment = TextAnchor.MiddleLeft;

        // Pool colour stripe down the left edge.
        var stripe = UIFactory.Panel(card.transform, "Pool", PoolColor(t.Pool));
        stripe.raycastTarget = false;
        var sle = stripe.gameObject.AddComponent<LayoutElement>();
        sle.preferredWidth = 4; sle.minWidth = 4; sle.flexibleWidth = 0;

        QueueDragHandle.Attach(card.transform, rt,
            () => TechManager.PlanPosition(rowId),
            (from, to) =>
            {
                if (PlayerCommands.ResearchMovePlanned(from, to, out string moveMsg)) ResyncPlanRowOrder();
                else if (!string.IsNullOrEmpty(moveMsg)) SetPlanMessage(moveMsg);
            },
            () => { });

        var picon = UIFactory.Panel(card.transform, "Emblem", Color.white);
        picon.sprite = TechIcons.GetNow(t);
        picon.preserveAspect = true;
        picon.raycastTarget = false;
        var pile = picon.gameObject.AddComponent<LayoutElement>();
        pile.preferredWidth = 30; pile.minWidth = 30; pile.preferredHeight = 30; pile.flexibleWidth = 0;

        var label = UIFactory.Text(card.transform, "", UITheme.SmallSize, UITheme.Text, TextAlignmentOptions.Left);
        label.textWrappingMode = TextWrappingModes.NoWrap;
        label.overflowMode = TextOverflowModes.Ellipsis;
        var lle = label.gameObject.AddComponent<LayoutElement>(); lle.flexibleWidth = 1; lle.preferredHeight = 34;

        var sel = UIFactory.Button(card.transform, "?", () => Select(rowId), 24);
        var sele = sel.GetComponent<LayoutElement>(); sele.preferredWidth = 24; sele.minWidth = 24; sele.flexibleWidth = 0;

        var remove = UIFactory.Button(card.transform, "X", () =>
        {
            if (PlayerCommands.ResearchUnplan(rowId, out string removeMsg) && removeMsg != null) SetPlanMessage(removeMsg);
            nodeRefreshAt = 0f;
        }, 24);
        var rle = remove.GetComponent<LayoutElement>(); rle.preferredWidth = 28; rle.minWidth = 28; rle.flexibleWidth = 0;

        planRows.Add(new PlanRow { id = rowId, rt = rt, label = label });
    }

    // After a drag reorders the plan, re-sort the existing rows (rebuilding would kill the drag).
    void ResyncPlanRowOrder()
    {
        // In PLAN order, ascending: placing slot 0, then 1, ... never disturbs a slot already placed.
        // (Walking planRows in build order instead mis-sorts after a second drag.)
        var plan = TechManager.Plan;
        for (int i = 0; i < plan.Count; i++)
            for (int k = 0; k < planRows.Count; k++)
                if (planRows[k].id == plan[i]) { if (planRows[k].rt != null) planRows[k].rt.SetSiblingIndex(i); break; }
        lastPlanVersion = TechManager.PlanVersion;
        planPathVersion = -1;
        nodeRefreshAt = 0f;
    }

    // Position, name, pool, why it waits and a rough "affordable in": each pool's planned prices are added
    // up in plan order against what the pool holds, then the shortfall is divided by its income. 4x/s.
    void UpdatePlanRows()
    {
        if (planRows.Count == 0) return;
        planNeed[0] = planNeed[1] = planNeed[2] = 0f;
        var plan = TechManager.Plan;
        for (int i = 0; i < plan.Count; i++)
        {
            var t = TechDatabase.Get(plan[i]);
            if (t == null) continue;
            int pool = Mathf.Clamp((int)t.Pool, 0, 2);
            planNeed[pool] += TechManager.PriceOf(t);
            PlanRow row = null;
            for (int k = 0; k < planRows.Count; k++) if (planRows[k].id == plan[i]) { row = planRows[k]; break; }
            if (row == null || row.label == null) continue;

            float shortBy = planNeed[pool] - ResearchManager.PoolPoints(t.Pool);
            string eta;
            if (shortBy <= 0f) eta = "";
            else
            {
                float inc = ResearchManager.IncomePerSecond(t.Pool);
                eta = inc > 0.0001f ? " · affordable in ~" + DaysText(shortBy / inc) : " · no " + t.Pool + " income";
            }
            string why = TechManager.PlanWaitingReason(i);
            if (string.IsNullOrEmpty(why)) why = "ready — going into the queue";
            string txt = $"<b>{i + 1}. {t.name}</b>  {GameHUD.PoolTag(t.Pool)} <size=10><color=#9FB4C8>{TechManager.PriceOf(t)}</color></size>\n" +
                         $"<size=10><color=#{PlanHex}>{why}</color><color=#9FB4C8>{eta}</color></size>";
            if (row.label.text != txt) row.label.text = txt;
        }
    }

    // The planned path on the tree: a marching dashed amber line through the planned nodes in plan order,
    // shown while the plan panel is hovered or its toggle is on. Strips are pooled and only re-laid out when
    // the plan changes; when hidden they are just disabled.
    void UpdatePlanPath()
    {
        if (planPathLayer == null) return;
        bool show = (showPlanPath || planPanelHovered) && TechManager.Plan.Count > 1;
        if (!show)
        {
            if (planPathShown) { for (int i = 0; i < planDashes.Count; i++) if (planDashes[i] != null) planDashes[i].enabled = false; planPathShown = false; }
            return;
        }
        if (planPathShown && planPathVersion == TechManager.PlanVersion) return;
        planPathShown = true;
        planPathVersion = TechManager.PlanVersion;
        EnsurePlanMaterial();

        int used = 0;
        TreeNode prev = null;
        var plan = TechManager.Plan;
        for (int i = 0; i < plan.Count; i++)
        {
            if (!nodeById.TryGetValue(plan[i], out var cur) || cur == null) continue;
            if (prev != null)
            {
                Vector2 a = prev.pos, b = cur.pos;
                Vector2 d = b - a;
                float len = d.magnitude;
                if (len > RingSize + 4f)
                {
                    Vector2 dir = d / len;
                    a += dir * (RingSize * 0.55f);
                    b -= dir * (RingSize * 0.55f);
                    RawImage strip;
                    if (used < planDashes.Count && planDashes[used] != null) strip = planDashes[used];
                    else
                    {
                        var go = UIFactory.NewUI(planPathLayer, "PlanDash");
                        if (go.GetComponent<CanvasRenderer>() == null) go.AddComponent<CanvasRenderer>();
                        strip = go.AddComponent<RawImage>();
                        strip.texture = dashTex;
                        strip.material = planMat;
                        strip.color = PlanAmber;
                        strip.raycastTarget = false;
                        if (used < planDashes.Count) planDashes[used] = strip; else planDashes.Add(strip);
                    }
                    var srt = strip.rectTransform;
                    var seg = b - a;
                    float slen = seg.magnitude;
                    srt.pivot = new Vector2(0f, 0.5f);
                    srt.anchoredPosition = a;
                    srt.sizeDelta = new Vector2(slen, 5f);
                    srt.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(seg.y, seg.x) * Mathf.Rad2Deg);
                    strip.uvRect = new Rect(0f, 0f, Mathf.Max(0.5f, slen / 18f), 1f);
                    strip.enabled = true;
                    used++;
                }
            }
            prev = cur;
        }
        for (int i = used; i < planDashes.Count; i++) if (planDashes[i] != null) planDashes[i].enabled = false;
    }

    static void EnsurePlanMaterial()
    {
        if (planMat == null) planMat = NewUiMat("TechTreePlanPath");
        if (dashTex == null)
        {
            const int w = 18, hgt = 4;
            var px = new Color32[w * hgt];
            for (int y = 0; y < hgt; y++)
                for (int x = 0; x < w; x++)
                    px[y * w + x] = new Color32(255, 255, 255, (byte)(x < 10 ? 255 : 0));
            dashTex = new Texture2D(w, hgt, TextureFormat.RGBA32, false)
            { name = "TechTreePlanDash", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Repeat };
            dashTex.SetPixels32(px);
            dashTex.Apply(false, false);
        }
    }

    static string BranchName(TechBranch b)
    {
        switch (b)
        {
            case TechBranch.Expansion: return "Expansion & Terraforming";
            case TechBranch.Doctrine:  return "Doctrines";
            case TechBranch.Hidden:    return "Rare Discoveries";
            case TechBranch.Ancients:  return $"Ancients — Precursor Secrets ({AncientLore.SchematicsFound} schematic(s) recovered)";
            default: return b.ToString();
        }
    }

    // Effects, each led by the resource symbol it touches (ResourceIcons), for the card and the tooltip.
    static string EffectSummary(Tech t)
    {
        var p = new List<string>();
        string rs = ResourceIcons.Tag(ResourceKind.Research), ind = ResourceIcons.Tag(ResourceKind.Industry);
        string phy = ResourceIcons.Tag(ResourceKind.Physics);
        if (t.researchRate != 0f) p.Add($"{rs}+{t.researchRate * 100f:F0}% research");
        if (t.buildCostCut != 0f) p.Add($"{ind}-{t.buildCostCut * 100f:F0}% build cost");
        if (t.buildTimeCut != 0f) p.Add($"{ind}-{t.buildTimeCut * 100f:F0}% build time");
        if (t.terraCeiling != 0f) p.Add($"{ResourceIcons.Tag(ResourceKind.Water)}+{t.terraCeiling:F0} terraform ceiling");
        if (t.terraSpeed != 0f) p.Add($"{ResourceIcons.Tag(ResourceKind.Water)}+{t.terraSpeed * 100f:F0}% terraform speed");
        if (t.rangeMult != 0f) p.Add($"{phy}+{t.rangeMult * 100f:F0}% ship range");
        if (t.oreYield != 0f) p.Add($"{ResourceIcons.Tag(ResourceKind.Metal)}+{t.oreYield * 100f:F0}% ore yield");
        if (t.shipyardPower != 0) p.Add($"{ind}+{t.shipyardPower} build power per shipyard");
        if (t.researchCap != 0) p.Add($"{rs}+{t.researchCap} research capacity per centre");
        if (t.surveySpeed != 0f) p.Add($"{phy}+{t.surveySpeed * 100f:F0}% survey speed");
        if (t.capitalRange != 0) p.Add($"{ResourceIcons.Tag(ResourceKind.PowerDraw)}+{t.capitalRange} Power Infrastructure, -{DesignBalance.Current.transmissionLossCutPerTech * 100f:F0}% transmission loss");
        if (t.shareBonus != 0f) p.Add($"{ResourceIcons.Tag(ResourceKind.Storage)}+{t.shareBonus * 100f:F0}% shared between connected cities");
        if (t.sensorRange != 0f) p.Add($"{phy}+{t.sensorRange * 100f:F0}% sensor range");
        if (t.fleetLogistics != 0) p.Add($"{ResourceIcons.Tag(ResourceKind.Labor)}+Fleet Logistics level");
        // Tech tree v2 effects (A3 / A4 / A5).
        if (t.popGrowth != 0f) p.Add($"{ResourceIcons.Tag(ResourceKind.Population)}+{t.popGrowth * 100f:F0}% population growth");
        if (t.satisfaction != 0f) p.Add($"{ResourceIcons.Tag(ResourceKind.Population)}+{t.satisfaction * 100f:F0} satisfaction");
        if (t.waterNeedCut != 0f) p.Add($"{ResourceIcons.Tag(ResourceKind.Water)}-{t.waterNeedCut * 100f:F0}% drinking-water need");
        // Propulsion / FTL research (2026-12-18, tech-tree-v2 §2.9): each names the methods it touches.
        if (t.sublightSpeed != 0f) p.Add($"{phy}+{t.sublightSpeed * 100f:F0}% sublight speed");
        if (t.ftlChargeCut != 0f) p.Add($"{phy}-{t.ftlChargeCut * 100f:F0}% FTL charge time (Jump, Warp)");
        if (t.laneSpeed != 0f) p.Add($"{phy}+{t.laneSpeed * 100f:F0}% hyperlane travel speed");
        if (t.warpSpeed != 0f) p.Add($"{phy}+{t.warpSpeed * 100f:F0}% warp travel speed");
        if (t.flingSpeed != 0f) p.Add($"{phy}+{t.flingSpeed * 100f:F0}% fling travel speed");
        if (t.quakeDamageCut != 0f) p.Add($"{ind}-{t.quakeDamageCut * 100f:F0}% earthquake damage");
        if (t.buildingBoost.mult > 0f && t.buildingBoost.mult != 1f)
            p.Add($"{ind}{SurfaceBuildingName(t.buildingBoost.type)} +{(t.buildingBoost.mult - 1f) * 100f:F0}% output");
        string ftlTier = FtlRules.TechSummary(t);   // "FTL II · jump range 4,500 · transit ×2" (2026-12-10)
        if (ftlTier != null) p.Add($"{phy}{ftlTier}");
        return string.Join(" · ", p);
    }

    // Research focus: how general research (labs, stations) is shared between the three pools.
    // Specialising pays: a lab empire leaning Engineering gets hulls and armour sooner.
    void BuildFocusRow()
    {
        UIFactory.WrapText(list,
            $"<b>RESEARCH FOCUS</b>  <size=11><color=#9FB4C8>now {GameHUD.PoolTag(ResearchPool.Physics)} {ResearchManager.Focus(ResearchPool.Physics) * 100f:0}% · " +
            $"{GameHUD.PoolTag(ResearchPool.Society)} {ResearchManager.Focus(ResearchPool.Society) * 100f:0}% · " +
            $"{GameHUD.PoolTag(ResearchPool.Engineering)} {ResearchManager.Focus(ResearchPool.Engineering) * 100f:0}%</color></size>",
            UITheme.SmallSize, UITheme.Accent);
        UIFactory.WrapText(list, "<color=#9FB4C8>How lab and station output is shared between the three pools:</color>",
            UITheme.SmallSize, UITheme.SubText);
        var row = UIFactory.NewUI(list, "FocusRow");
        var h = row.AddComponent<HorizontalLayoutGroup>();
        h.spacing = 4; h.childControlWidth = true; h.childControlHeight = true; h.childForceExpandWidth = true;
        UIFactory.AddLayout(row, 28);
        UIFactory.Button(row.transform, "Balanced", () => ResearchManager.SetFocus(1, 1, 1), 26);
        UIFactory.Button(row.transform, "Physics", () => ResearchManager.SetFocus(2, 0.5f, 0.5f), 26);
        UIFactory.Button(row.transform, "Society", () => ResearchManager.SetFocus(0.5f, 2, 0.5f), 26);
        UIFactory.Button(row.transform, "Engineering", () => ResearchManager.SetFocus(0.5f, 0.5f, 2), 26);
    }

    // The empire-wide Tech Level: the hybrid progression track that gates the big milestones
    // (probes, stations, hyper-relays, terraforming stations, hyperdrives, mega-stations).
    void BuildEmpireCard()
    {
        var card = UIFactory.Panel(list, "EmpireTech", new Color(0.10f, 0.16f, 0.24f, 0.98f));
        var outline = card.gameObject.AddComponent<UnityEngine.UI.Outline>();
        outline.effectColor = new Color(1f, 0.85f, 0.35f, 0.9f);
        var vlg = card.gameObject.AddComponent<VerticalLayoutGroup>();
        vlg.padding = new RectOffset(10, 10, 8, 8); vlg.spacing = 4;
        vlg.childControlWidth = true; vlg.childControlHeight = true; vlg.childForceExpandWidth = true;
        var fit = card.gameObject.AddComponent<ContentSizeFitter>(); fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        UIFactory.WrapText(card.transform,
            $"<b>Empire Tech Level {EmpireTech.Level}<color=#9FB4C8>/{EmpireTech.MaxLevel}</color></b>", UITheme.HeaderSize, new Color(1f, 0.85f, 0.35f));

        if (EmpireTech.AtMax)
        {
            UIFactory.WrapText(card.transform, EmpireTech.CanReachEleven
                ? "Your species has reached the transcendent peak. All milestones are unlocked."
                : "Peak level for your species. A more intelligent race could push to level 11.",
                UITheme.SmallSize, UITheme.Good);
            return;
        }

        UIFactory.WrapText(card.transform, $"<color=#8FD0FF>Next (Lv {EmpireTech.Level + 1}):</color> {EmpireTech.MilestoneFor(EmpireTech.Level + 1)}", UITheme.SmallSize, UITheme.Text);

        var btn = UIFactory.Button(card.transform, "", () => { EmpireTech.Advance(); }, 30);
        dynamics.Add(new DynamicButton
        {
            button = btn, label = btn.GetComponentInChildren<TMP_Text>(),
            evaluate = () =>
            {
                bool can = EmpireTech.CanAdvance;
                return (can, can
                    ? $"Advance to Level {EmpireTech.Level + 1}  ({EmpireTech.NextCost} RP)"
                    : $"Advance to Level {EmpireTech.Level + 1} — need {EmpireTech.NextCost} RP (have {ResearchManager.ResearchPoints})");
            }
        });
    }

    void BuildCard(OreInfo info)
    {
        bool discovered = ResearchManager.IsDiscovered(info.type);
        bool researched = ResearchManager.IsResearched(info.type);

        var card = UIFactory.Panel(list, "Card", UITheme.RowBg);
        var vlg = card.gameObject.AddComponent<VerticalLayoutGroup>();
        vlg.padding = new RectOffset(8, 8, 6, 6); vlg.spacing = 3;
        vlg.childControlWidth = true; vlg.childControlHeight = true; vlg.childForceExpandWidth = true;
        var fitter = card.gameObject.AddComponent<ContentSizeFitter>();
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        // Colour chip + title
        string title = discovered ? info.displayName : "??? — Undiscovered";
        Color titleColor = discovered ? new Color(info.color.r, info.color.g, info.color.b) : UITheme.SubText;
        var t = UIFactory.Text(card.transform, $"<b>{title}</b>", UITheme.BodySize, titleColor, TextAlignmentOptions.Left);
        UIFactory.AddLayout(t.gameObject, 20);

        if (!discovered)
        {
            UIFactory.WrapText(card.transform, "Find this ore on a planet surface to discover it.", UITheme.SmallSize, UITheme.SubText);
            return;
        }

        // The cost is the player's race's (2026-12-14, RaceResources.StudyCost: prized ore families study cheaper).
        UIFactory.WrapText(card.transform, $"Tier {info.tier}  ·  Value {info.baseValue}cr  ·  Research cost {RaceResources.StudyCost(info.type)}", UITheme.SmallSize, UITheme.SubText);
        string raceOre = RaceResources.OreTag(info.type);
        if (raceOre.Length > 0) UIFactory.WrapText(card.transform, raceOre, UITheme.SmallSize, UITheme.SubText);
        UIFactory.WrapText(card.transform, info.description, UITheme.SmallSize, UITheme.Text);

        if (researched)
        {
            UIFactory.WrapText(card.transform, $"<color=#8FD0FF>Uses:</color> {info.uses}", UITheme.SmallSize, UITheme.Text);
            UIFactory.WrapText(card.transform, $"<color=#FFBF4D>Refining:</color> {info.refining}", UITheme.SmallSize, UITheme.Text);
        }
        else
        {
            var ore = info.type;
            var btn = UIFactory.Button(card.transform, "", () => ResearchManager.Research(ore), 28);
            dynamics.Add(new DynamicButton
            {
                button = btn, label = btn.GetComponentInChildren<TMP_Text>(),
                evaluate = () =>
                {
                    bool can = ResearchManager.CanResearch(ore);
                    int cost = RaceResources.StudyCost(ore);
                    return (can, can ? $"Research ({cost} pts)" : $"Need {cost} pts");
                }
            });
        }
    }
}

// Takes the mouse wheel on the tech tree's viewport before the ScrollRect above it can turn it into a
// vertical scroll: the window zooms instead (ResearchWindow.OnTreeScroll).
public class TreeZoom : MonoBehaviour, IScrollHandler
{
    public System.Action<PointerEventData> onScroll;
    public void OnScroll(PointerEventData e) { onScroll?.Invoke(e); }
}

// A tech-tree node's hover (lift + lit prerequisite lines) and right-click (queue / remove).
public class TreeNodeHover : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerClickHandler
{
    public System.Action onEnter, onExit, onRightClick;
    public void OnPointerEnter(PointerEventData e) { onEnter?.Invoke(); }
    public void OnPointerExit(PointerEventData e) { onExit?.Invoke(); }
    public void OnPointerClick(PointerEventData e)
    {
        if (e.button == PointerEventData.InputButton.Right) onRightClick?.Invoke();
    }
}

// Filled ring sectors as one mesh: the tech tree's three coloured wedges, its depth guide circles and the
// Starting Tech disc. uGUI has no circle primitive and the project ships no circle sprite, so this draws
// them directly. Vertices are relative to the RectTransform's pivot; size the rect to cover the mesh so
// RectMask2D culling sees it.
[RequireComponent(typeof(CanvasRenderer))]
public class RadialSectors : MaskableGraphic
{
    /// Make one. The CanvasRenderer is added FIRST and explicitly: Unity was not adding it for this
    /// graphic, and without the renderer every clip pass threw "There is no 'CanvasRenderer' attached to Wedges" (2026-12-09) — every frame,
    /// which is what broke the Research window.
    public static RadialSectors Create(Transform parent, string name)
    {
        var go = UIFactory.NewUI(parent, name);
        if (go.GetComponent<CanvasRenderer>() == null) go.AddComponent<CanvasRenderer>();
        return go.AddComponent<RadialSectors>();
    }

    public struct Sector
    {
        public float fromDeg, toDeg, inner, outer;
        public Color color;
    }

    public readonly List<Sector> sectors = new List<Sector>();

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        foreach (var s in sectors)
        {
            int steps = Mathf.Max(2, Mathf.CeilToInt(Mathf.Abs(s.toDeg - s.fromDeg) / 3f));
            Color32 c = s.color;
            for (int i = 0; i < steps; i++)
            {
                float a0 = Mathf.Lerp(s.fromDeg, s.toDeg, i / (float)steps) * Mathf.Deg2Rad;
                float a1 = Mathf.Lerp(s.fromDeg, s.toDeg, (i + 1) / (float)steps) * Mathf.Deg2Rad;
                int start = vh.currentVertCount;
                AddVert(vh, a0, s.inner, c);
                AddVert(vh, a0, s.outer, c);
                AddVert(vh, a1, s.outer, c);
                AddVert(vh, a1, s.inner, c);
                vh.AddTriangle(start, start + 1, start + 2);
                vh.AddTriangle(start, start + 2, start + 3);
            }
        }
    }

    static void AddVert(VertexHelper vh, float rad, float radius, Color32 c)
    {
        var v = UIVertex.simpleVert;
        v.position = new Vector3(Mathf.Cos(rad) * radius, Mathf.Sin(rad) * radius, 0f);
        v.color = c;
        vh.AddVert(v);
    }
}
