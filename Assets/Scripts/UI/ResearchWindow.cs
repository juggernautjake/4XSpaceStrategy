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
public class ResearchWindow : MonoBehaviour
{
    public static ResearchWindow Instance;

    GameObject root;
    TMP_Text header;
    RectTransform list;          // the SIDE PANEL's scroll content: every card below builds into it

    // ---- Tree geometry (content-space pixels at zoom 1) ----
    const float SideWidth = 400f;
    const float NodeW = 128f, NodeH = 34f;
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
    static readonly Color LineIdle = new Color(0.55f, 0.58f, 0.64f, 0.22f);

    ScrollRect treeScroll;
    RectTransform treeViewport, treeContent;
    float treeRadius = 400f;
    readonly List<float> ringRadii = new List<float>();
    bool needsFit;
    float nodeRefreshAt;

    string selectedId;
    string lastClickId; float lastClickTime;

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
        public Image frame, box, progress;
        public TMP_Text req;
        // The lines from its prerequisites (or the centre), lit up while the node is hovered.
        public readonly List<Image> inLines = new List<Image>();
        public readonly List<Color> inLineCols = new List<Color>();
    }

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

        treeContent = UIFactory.NewUI(treeViewport, "TreeContent").GetComponent<RectTransform>();
        treeContent.anchorMin = treeContent.anchorMax = new Vector2(0.5f, 0.5f);
        treeContent.pivot = new Vector2(0.5f, 0.5f);
        treeContent.sizeDelta = new Vector2(3000f, 3000f);
        treeContent.anchoredPosition = Vector2.zero;

        treeScroll.viewport = treeViewport;
        treeScroll.content = treeContent;

        // Overlays: siblings AFTER the viewport, so they stay put while the tree moves under them.
        var legend = UIFactory.Text(bg.transform,
            "<color=#9FB4C8>Grey = not researched · coloured = researched · coloured border = can be queued now · " +
            "<color=#8FD0FF>blue</color> = queued · <color=#4DFF6E>green</color> = being researched</color>",
            UITheme.SmallSize, UITheme.SubText, TextAlignmentOptions.TopLeft);
        var lrt = legend.rectTransform;
        lrt.anchorMin = new Vector2(0, 1); lrt.anchorMax = new Vector2(1, 1); lrt.pivot = new Vector2(0, 1);
        lrt.sizeDelta = new Vector2(-130f, 34f); lrt.anchoredPosition = new Vector2(8f, -6f);

        var hint = UIFactory.Text(bg.transform,
            "Drag to pan · mouse wheel to zoom · click a technology for details · double-click or right-click to queue or remove it",
            UITheme.SmallSize, UITheme.SubText, TextAlignmentOptions.BottomLeft);
        var hrt = hint.rectTransform;
        hrt.anchorMin = new Vector2(0, 0); hrt.anchorMax = new Vector2(1, 0); hrt.pivot = new Vector2(0, 0);
        hrt.sizeDelta = new Vector2(-16f, 20f); hrt.anchoredPosition = new Vector2(8f, 6f);

        var recentre = UIFactory.Button(bg.transform, "Recentre", FitTree, 26);
        var rrt = recentre.GetComponent<RectTransform>();
        rrt.anchorMin = rrt.anchorMax = new Vector2(1, 1); rrt.pivot = new Vector2(1, 1);
        rrt.sizeDelta = new Vector2(110f, 26f); rrt.anchoredPosition = new Vector2(-8f, -8f);
    }

    // 2026-12-09 ("Research page does not open upon clicking it"): if the window failed to build, or its
    // root was destroyed, a click used to throw here and nothing opened. Now it rebuilds the window
    // (logging why) and opens it, and a failure while building the tree is logged once in Update rather than
    // thrown every frame.
    public void Toggle()
    {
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

    static bool AncientsUnlocked() => AncientLore.SchematicsFound > 0 || TechManager.IsResearched("S3");

    // What the TREE's shape and colours depend on. Points, queue and income are absent on purpose: those
    // are refreshed in place (RefreshNodes), so a ticking bank never rebuilds 150 nodes.
    static string TreeSignature()
    {
        var sb = new System.Text.StringBuilder();
        sb.Append(GameMode.DevMode ? 'D' : '-').Append(AncientsUnlocked() ? 'A' : '-')
          .Append(TechManager.RevealedCount).Append('|');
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
        for (int i = list.childCount - 1; i >= 0; i--) Destroy(list.GetChild(i).gameObject);

        BuildDetailCard();
        BuildResearchQueuePanel();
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
        }

        // Node states (availability, queue, progress, time at income) four times a second: frequent enough
        // to look live, cheap enough that 150 CanQueue checks never show up in a profile.
        if (Time.unscaledTime >= nodeRefreshAt)
        {
            nodeRefreshAt = Time.unscaledTime + 0.25f;
            RefreshNodes();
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
            if (!TechManager.IsVisible(t)) continue;
            if (t.branch == TechBranch.Ancients && !ancients) continue;
            var n = new TreeNode { tech = t };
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
    }

    static int DepthOf(TreeNode n, HashSet<TreeNode> visiting)
    {
        if (n.depth > 0) return n.depth;
        if (!visiting.Add(n)) return 1;   // a prerequisite cycle would be a data bug; don't recurse forever
        int d = 1;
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
        for (int i = treeContent.childCount - 1; i >= 0; i--) Destroy(treeContent.GetChild(i).gameObject);
        LayoutTree();

        float size = 2f * (treeRadius + 320f);
        treeContent.sizeDelta = new Vector2(size, size);

        // Layer order = draw order: wedges, then lines, then nodes on top.
        var backdrop = NewLayer("Backdrop");
        var lines = NewLayer("Lines");
        var nodeLayer = NewLayer("Nodes");

        DrawBackdrop(backdrop);
        DrawLines(lines);
        foreach (var n in nodes) BuildNode(nodeLayer, n);
        BuildStartCircle(nodeLayer);

        RefreshNodes();
    }

    // A zero-size layer pinned to the content centre: children position in tree coordinates directly.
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

    void DrawLines(RectTransform layer)
    {
        foreach (var n in nodes)
        {
            var pc = PoolColor(n.tech.Pool);
            bool done = TechManager.IsResearched(n.tech.id);
            n.inLines.Clear(); n.inLineCols.Clear();
            if (n.parents.Count == 0)
            {
                var rootCol = done ? Fade(pc, 0.6f) : LineIdle;
                n.inLines.Add(Line(layer, n.pos.normalized * CenterRadius, n.pos, 2f, rootCol));
                n.inLineCols.Add(rootCol);
                continue;
            }
            foreach (var p in n.parents)
            {
                bool lit = TechManager.IsResearched(p.tech.id);
                var lineCol = done ? Fade(pc, 0.7f) : lit ? Fade(pc, 0.35f) : LineIdle;
                n.inLines.Add(Line(layer, p.pos, n.pos, 2f, lineCol));
                n.inLineCols.Add(lineCol);
            }
        }
    }

    void BuildNode(RectTransform layer, TreeNode n)
    {
        var t = n.tech;
        n.done = TechManager.IsResearched(t.id);
        var pc = PoolColor(t.Pool);

        // Border, drawn behind the box; RefreshNodes colours/hides it (available / queued / active / selected).
        n.frame = UIFactory.Panel(layer, "Frame", Color.white);
        n.frame.raycastTarget = false;
        var frt = n.frame.rectTransform;
        frt.sizeDelta = new Vector2(NodeW + 6f, NodeH + 6f);
        frt.anchoredPosition = n.pos;
        n.frame.enabled = false;

        // Grey until researched; researched techs take their wedge colour.
        var fill = n.done ? new Color(pc.r * 0.45f, pc.g * 0.45f, pc.b * 0.45f, 1f) : NodeGrey;
        n.box = UIFactory.Panel(layer, "Tech_" + t.id, fill);
        var brt = n.box.rectTransform;
        brt.sizeDelta = new Vector2(NodeW, NodeH);
        brt.anchoredPosition = n.pos;
        var btn = n.box.gameObject.AddComponent<UnityEngine.UI.Button>();
        btn.targetGraphic = n.box;
        btn.transition = Selectable.Transition.None;
        btn.navigation = new Navigation { mode = Navigation.Mode.None };
        string id = t.id;
        btn.onClick.AddListener(() => OnNodeClicked(id));
        UIFactory.Tooltip(n.box.gameObject, NodeTooltip(t));
        var hov = n.box.gameObject.AddComponent<TreeNodeHover>();
        var node = n;
        hov.onEnter = () => SetHovered(node, true);
        hov.onExit = () => SetHovered(node, false);
        hov.onRightClick = () => { ToggleQueue(id); Select(id); };

        // A pool stripe on the left, so even a grey node says who pays for it.
        var stripe = UIFactory.Panel(n.box.transform, "Pool", n.done ? pc : Fade(pc, 0.55f));
        stripe.raycastTarget = false;
        var srt = stripe.rectTransform;
        srt.anchorMin = new Vector2(0, 0); srt.anchorMax = new Vector2(0, 1); srt.pivot = new Vector2(0, 0.5f);
        srt.sizeDelta = new Vector2(3f, 0f); srt.anchoredPosition = Vector2.zero;

        var name = UIFactory.Text(n.box.transform, t.name, 11, n.done ? Color.white : NodeGreyText, TextAlignmentOptions.Center);
        name.enableAutoSizing = true; name.fontSizeMin = 8; name.fontSizeMax = 11;
        name.overflowMode = TextOverflowModes.Ellipsis;
        if (n.done) name.fontStyle = FontStyles.Bold;
        UIFactory.Stretch(name.rectTransform, 6, 3, 2, 4);

        n.progress = UIFactory.Panel(n.box.transform, "Progress", UITheme.Good);
        n.progress.raycastTarget = false;
        var prt = n.progress.rectTransform;
        prt.pivot = Vector2.zero;
        prt.anchorMin = Vector2.zero; prt.anchorMax = new Vector2(0f, 0f);
        prt.offsetMin = Vector2.zero; prt.offsetMax = new Vector2(0f, 3f);
        n.progress.enabled = false;

        // The requirement line under the box: cost, pool and time at current income (RefreshNodes).
        n.req = UIFactory.Text(layer, "", 10, UITheme.SubText, TextAlignmentOptions.Center);
        n.req.textWrappingMode = TextWrappingModes.NoWrap;
        n.req.overflowMode = TextOverflowModes.Overflow;
        var qrt = n.req.rectTransform;
        qrt.sizeDelta = new Vector2(NodeW + 16f, 14f);
        qrt.anchoredPosition = n.pos + new Vector2(0f, -(NodeH * 0.5f + 8f));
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

    static string NodeTooltip(Tech t)
    {
        var sb = new System.Text.StringBuilder();
        sb.Append($"<b>{t.name}</b>  {GameHUD.PoolTag(t.Pool)} <color=#9FB4C8>T{t.tier} · {t.cost} RP · {t.CapacityCost} capacity</color>");
        if (!string.IsNullOrEmpty(t.desc)) sb.Append('\n').Append(t.desc);
        string eff = EffectSummary(t);
        if (!string.IsNullOrEmpty(eff)) sb.Append("\n<color=#8FD0FF>").Append(eff).Append("</color>");
        if (!string.IsNullOrEmpty(t.unlockNote)) sb.Append("\n<color=#C9A94D>").Append(t.unlockNote).Append("</color>");
        return sb.ToString();
    }

    // Per-node live state: border, progress, and the requirement line. Never creates or destroys anything.
    void RefreshNodes()
    {
        foreach (var n in nodes)
        {
            if (n.box == null) continue;
            var t = n.tech;
            var order = n.done ? null : TechManager.Find(t.id);
            bool selected = t.id == selectedId;
            bool can = !n.done && order == null && TechManager.CanQueue(t, out _);

            bool show = true;
            Color frame;
            if (selected) frame = Color.white;
            else if (order != null && order.Active) frame = UITheme.Good;
            else if (order != null) frame = UITheme.Accent;
            else if (can) frame = PoolColor(t.Pool);
            else { frame = Color.clear; show = false; }
            bool hot = n == hoveredNode;
            if (hot && !show) { frame = new Color(1f, 1f, 1f, 0.45f); show = true; }
            n.frame.enabled = show;
            n.frame.color = frame;
            float pad = selected ? 10f : hot ? 8f : 6f;
            n.frame.rectTransform.sizeDelta = new Vector2(NodeW + pad, NodeH + pad);

            n.progress.enabled = order != null;
            if (order != null) n.progress.rectTransform.anchorMax = new Vector2(order.Progress01, 0f);

            n.req.text = n.done ? "" : RequirementLine(t, order);
        }
    }

    static string RequirementLine(Tech t, ResearchOrder order)
    {
        if (order != null)
        {
            string pct = $"{order.Progress01 * 100f:0}%";
            return order.Active ? $"<color=#4DFF6E>Researching · {pct}</color>"
                                : $"<color=#8FD0FF>Queued #{TechManager.QueuePosition(t.id) + 1} · {pct}</color>";
        }
        int price = TechManager.PriceOf(t);
        return $"{ResourceIcons.Tag(ResourceIcons.Of(t.Pool))}<color=#{GameHUD.PoolHex(t.Pool)}>{price}</color> · {TimeAtIncome(t.Pool, price)}";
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

    // ---- Hover: lift the node and light the lines from what it needs ----
    void SetHovered(TreeNode n, bool on)
    {
        if (n == null || n.box == null) return;
        if (!on && hoveredNode != n) return;
        hoveredNode = on ? n : null;
        float k = on ? 1.06f : 1f;
        n.box.rectTransform.localScale = new Vector3(k, k, 1f);
        n.frame.rectTransform.localScale = new Vector3(k, k, 1f);
        var pc = PoolColor(n.tech.Pool);
        for (int i = 0; i < n.inLines.Count; i++)
        {
            if (n.inLines[i] == null) continue;
            n.inLines[i].color = on ? Fade(Color.Lerp(pc, Color.white, 0.35f), 0.95f) : n.inLineCols[i];
            n.inLines[i].rectTransform.sizeDelta = new Vector2(n.inLines[i].rectTransform.sizeDelta.x, on ? 3f : 2f);
        }
        nodeRefreshAt = 0f;   // the hover border shows now
    }

    // ---- Selection / queueing from the tree ----

    void OnNodeClicked(string id)
    {
        var sa = SimpleAudio.Instance;
        if (sa != null) sa.PlayClick();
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

    void ToggleQueue(string id)
    {
        if (TechManager.IsQueued(id)) TechManager.RemoveFromQueue(TechManager.QueuePosition(id));
        else TechManager.Enqueue(id);
        lastQueueSig = null;
        nodeRefreshAt = 0f;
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
        if (t == null || !TechManager.IsVisible(t))
        {
            UIFactory.WrapText(card.transform, "<b>SELECTED TECHNOLOGY</b>", UITheme.SmallSize, UITheme.Accent);
            UIFactory.WrapText(card.transform,
                "Click a technology in the tree to see what it does and needs, and to queue it. Double-click or right-click a technology to queue or remove it directly.",
                UITheme.SmallSize, UITheme.SubText);
            return;
        }

        bool done = TechManager.IsResearched(t.id);
        UIFactory.WrapText(card.transform, $"<b>{t.name}</b>", UITheme.HeaderSize, done ? UITheme.Good : PoolColor(t.Pool));
        // Capacity cost sits alongside the point cost: it's what decides whether this can run beside
        // your other projects or needs the laboratories to itself.
        UIFactory.WrapText(card.transform,
            $"{GameHUD.PoolTag(t.Pool)} {t.Pool} <color=#9FB4C8>· {BranchName(t.branch)} · Tier {t.tier} · {t.cost} RP ·</color> " +
            $"<color=#8FD0FF>{t.CapacityCost} capacity</color>", UITheme.SmallSize, UITheme.Text);

        if (!string.IsNullOrEmpty(t.desc)) UIFactory.WrapText(card.transform, t.desc, UITheme.SmallSize, UITheme.Text);
        string eff = EffectSummary(t);
        if (!string.IsNullOrEmpty(eff)) UIFactory.WrapText(card.transform, $"<color=#8FD0FF>Effects:</color> {eff}", UITheme.SmallSize, UITheme.Text);
        if (!string.IsNullOrEmpty(t.unlockNote)) UIFactory.WrapText(card.transform, $"<color=#C9A94D>{t.unlockNote}</color>", UITheme.SmallSize, UITheme.SubText);
        if (t.hidden)
            UIFactory.WrapText(card.transform, "<color=#D58CFF>Rare discovery</color>" +
                (string.IsNullOrEmpty(t.revealHint) ? "" : " — " + t.revealHint), UITheme.SmallSize, UITheme.SubText);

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
            if (t.reqOre != OreType.None)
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
                return (can, can ? $"Queue ({ResourceIcons.Tag(ResourceIcons.Of(t.Pool))}{TechManager.PriceOf(t)} {GameHUD.PoolShort(t.Pool)} · {t.CapacityCost} capacity)" : $"Locked — {reason}");
            }
        });
    }

    static string CostLine(Tech t)
    {
        int price = TechManager.PriceOf(t);
        float inc = ResearchManager.IncomePerSecond(t.Pool);
        return $"<color=#9FB4C8>Cost:</color> {GameHUD.PoolTag(t.Pool)} <b>{price}</b> " +
               $"<color=#9FB4C8>(have {ResearchManager.PoolPoints(t.Pool)} · +{inc:0.0}/day)</color> · " +
               $"{TimeAtIncome(t.Pool, price)} to earn at current income";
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
        var pauseAll = UIFactory.Button(row.transform, "Pause All", () => { TechManager.SetPaused(!TechManager.Paused); }, 26);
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
            (from, to) => { TechManager.MoveOrder(from, to); ResyncRowOrder(); },
            () => { });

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

        var pause = UIFactory.Button(card.transform, "||", () => { TechManager.SetOrderPaused(order, !order.paused); }, 24);
        var ple = pause.GetComponent<LayoutElement>(); ple.preferredWidth = 34; ple.minWidth = 34; ple.flexibleWidth = 0;

        var cancel = UIFactory.Button(card.transform, "X", () => { TechManager.RemoveOrder(order); lastQueueSig = null; }, 24);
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
                    state = $"<color=#4DFF6E>Researching</color> — {o.progress:F0}/{t.cost} RP";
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
                    state = $"<color=#9FB4C8>Queued</color> — waiting for {o.Cost} research capacity";
                    barColor = UITheme.SubText; break;
            }
            r.fill.color = barColor;
            r.label.text = $"<b>{t.name}</b>  <size=10><color=#8FD0FF>{o.Cost}c</color></size>  <size=10>{state}</size>";
            if (r.pauseLabel != null) r.pauseLabel.text = o.paused ? "»" : "||";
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

    static string EffectSummary(Tech t)
    {
        var p = new List<string>();
        if (t.researchRate != 0f) p.Add($"+{t.researchRate * 100f:F0}% research");
        if (t.buildCostCut != 0f) p.Add($"-{t.buildCostCut * 100f:F0}% build cost");
        if (t.buildTimeCut != 0f) p.Add($"-{t.buildTimeCut * 100f:F0}% build time");
        if (t.terraCeiling != 0f) p.Add($"+{t.terraCeiling:F0} terraform ceiling");
        if (t.terraSpeed != 0f) p.Add($"+{t.terraSpeed * 100f:F0}% terraform speed");
        if (t.rangeMult != 0f) p.Add($"+{t.rangeMult * 100f:F0}% ship range");
        if (t.oreYield != 0f) p.Add($"+{t.oreYield * 100f:F0}% ore yield");
        if (t.shipyardPower != 0) p.Add($"+{t.shipyardPower} build power per shipyard");
        if (t.researchCap != 0) p.Add($"+{t.researchCap} research capacity per centre");
        if (t.surveySpeed != 0f) p.Add($"+{t.surveySpeed * 100f:F0}% survey speed");
        if (t.capitalRange != 0) p.Add($"+{t.capitalRange} city limits, -{DesignBalance.Current.transmissionLossCutPerTech * 100f:F0}% transmission loss");
        if (t.shareBonus != 0f) p.Add($"+{t.shareBonus * 100f:F0}% shared between connected cities");
        if (t.sensorRange != 0f) p.Add($"+{t.sensorRange * 100f:F0}% sensor range");
        if (t.fleetLogistics != 0) p.Add("+Fleet Logistics level");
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

        UIFactory.WrapText(card.transform, $"Tier {info.tier}  ·  Value {info.baseValue}cr  ·  Research cost {info.researchCost}", UITheme.SmallSize, UITheme.SubText);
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
                    return (can, can ? $"Research ({info.researchCost} pts)" : $"Need {info.researchCost} pts");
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
