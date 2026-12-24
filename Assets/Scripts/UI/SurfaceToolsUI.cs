using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// SURFACE VIEW TOOLS (2026-12-17, docs/sphere-surface-spec.md §6-9, stages 7-9).
///
/// What the player sees and uses while the camera is down on a world (SurfaceCamera):
///
///   TOP LEFT     [Surface tools] opens / closes the left panel; it is always there, so the panel
///                can be closed for a clean view of the globe. [Back to orbit] glides back to the system.
///                The world's name sits beside them.
///   LEFT PANEL   docked to the left edge, never covering the globe's middle. Tabs:
///                  Build      every structure this world offers, by category. Pick one, then place
///                             it ON THE GLOBE: click for fixed footprints (R rotates), paint by
///                             dragging for drawn ones (farms, mines...), release to commit. The rules
///                             are the 2D view's own (SurfaceBuildManager / BuildPlacement /
///                             SurfaceBuildQueue), so a placement means exactly what it meant before.
///                  Lens       the one overlay picker (SurfaceLens).
///                  World      the world's facts, the selected building, and a link to the classic panel
///                             for anything not yet carried over (decision 23).
///                  Terraform  opens the terraforming console.
///   BOTTOM       one line about the cell under the cursor, and any refusal or hint.
///
/// Right click or Esc drops what is held; Esc with nothing held flies back to orbit.
public class SurfaceToolsUI : MonoBehaviour
{
    public static SurfaceToolsUI Instance { get; private set; }

    // ---- the legacy switch (decision 23) ------------------------------------------------------
    const string LegacyKey = "surface.legacyWindow";
    public static bool UseLegacyWindow
    {
        get => PlayerPrefs.GetInt(LegacyKey, 0) != 0;
        set { PlayerPrefs.SetInt(LegacyKey, value ? 1 : 0); PlayerPrefs.Save(); }
    }
    /// Lets one PlanetViewWindow.ShowFor through to the classic window (the "Classic panel" button).
    static bool allowLegacyOnce;

    public enum Tab { Build, Survey, Overview, Terraform }   // Q18 (Jacob 12-17)

    /// Called at the top of PlanetViewWindow.ShowFor. True when the request was taken by the globe.
    public static bool RedirectToGlobe(CelestialBody b, PlanetViewWindow.Tab? openOn)
    {
        if (allowLegacyOnce) { allowLegacyOnce = false; return false; }
        if (UseLegacyWindow || b == null) return false;
        // Choosing a homeworld keeps the classic preview flow (HomeworldOnboardingUI drives the window).
        if (HomeworldOnboarding.Choosing) return false;
        if (!SurfaceCamera.CanLand(b)) return false;
        if (!(SurfaceCamera.Active && SurfaceCamera.Body == b)) SurfaceCamera.Enter(b);
        Tab tab = openOn switch
        {
            PlanetViewWindow.Tab.Build => Tab.Build,
            PlanetViewWindow.Tab.Terraform => Tab.Terraform,
            null => Tab.Build,
            _ => Tab.Overview,
        };
        Show(b);
        Instance?.OpenPanel(tab);
        return true;
    }

    public static void Show(CelestialBody b)
    {
        Ensure();
        Instance.body = b;
        Instance.root.SetActive(true);
        Instance.dirty = true;
        SurfaceBuildings3D.Ensure();
    }

    public static void Hide()
    {
        if (Instance == null) return;
        Instance.CancelHeld();
        Instance.ClearSelection();
        Instance.SetLens(SurfaceLens.Kind.None);
        var g = GlobeSurface.Of(Instance.body);
        if (g != null) { g.SetHover(default, false, true); g.ClearMarks(); }
        Instance.root.SetActive(false);
        Instance.body = null;
    }

    /// A building is in hand (clicks place it): the surface camera's double-click glide stands down.
    public static bool Holding => Instance != null && Instance.held.HasValue;

    public static bool PointerOverPanel()
        => EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();

    static void Ensure()
    {
        if (Instance != null) return;
        var go = new GameObject("SurfaceToolsUI");
        Instance = go.AddComponent<SurfaceToolsUI>();
        Instance.BuildUI();
    }

    // ---- state ----------------------------------------------------------------------------------
    CelestialBody body;
    GameObject root, panel;
    RectTransform content;
    TMP_Text titleText, readout, hint;
    readonly Dictionary<Tab, Button> tabButtons = new Dictionary<Tab, Button>();
    Tab tab = Tab.Build;
    bool panelOpen = true;
    bool dirty = true;
    float nextRefresh;

    SurfaceBuildingType? held;
    int rotation;
    PlacedBuilding selected;
    SurfaceLens.Kind lens = SurfaceLens.Kind.None;
    float lensRefreshAt;
    bool painting;
    Vector2Int paintAnchor;
    Vector2Int hoverCell = new Vector2Int(-1, -1);
    bool hoverOn;
    string flash; float flashUntil;
    HashSet<Vector2Int> guidance;
    int guidanceVersion = -1;

    // Build tab (2026-12-18): the category filter (null = every category, the list as it always was), the
    // signature that decides when the cards need rebuilding, and the tutorial's "scroll to this card".
    SurfaceBuildingCategory? buildFilter;
    int buildSig;
    float buildForceAt;
    bool scrollToTarget;
    SurfaceBuildingType? lastTarget;
    ScrollRect scroll;

    // ---- UI construction ----------------------------------------------------------------------

    void BuildUI()
    {
        var canvas = UIFactory.CreateCanvas("SurfaceToolsCanvas", 45);
        canvas.transform.SetParent(transform, false);
        root = canvas.gameObject;

        // Top-left cluster, just under the HUD bar.
        var bar = UIFactory.NewUI(root.transform, "SurfaceBar").GetComponent<RectTransform>();
        bar.anchorMin = bar.anchorMax = new Vector2(0, 1); bar.pivot = new Vector2(0, 1);
        bar.anchoredPosition = new Vector2(10, -44); bar.sizeDelta = new Vector2(620, 36);
        var hl = bar.gameObject.AddComponent<HorizontalLayoutGroup>();
        hl.spacing = 6; hl.childControlWidth = true; hl.childControlHeight = true; hl.childForceExpandWidth = false;
        var toggle = UIFactory.Button(bar, "Surface tools", () => { panelOpen = !panelOpen; panel.SetActive(panelOpen); }, 34);
        Width(toggle.gameObject, 150);
        UIFactory.Tooltip(toggle.gameObject, "Open or close the surface tools panel (Tab).");
        var orbit = UIFactory.Button(bar, "Back to orbit", () => SurfaceCamera.Exit(), 34);
        Width(orbit.gameObject, 140);
        UIFactory.Tooltip(orbit.gameObject, "Fly back up to the solar system (or scroll out).");
        titleText = UIFactory.Text(bar, "", 20, UITheme.Text, TextAlignmentOptions.Left);
        Width(titleText.gameObject, 320);

        // Hop row (Q17, Jacob 12-17): jump the surface view straight to this planet's moons, or from a moon
        // back to its planet. Generic icons: a white moon; a planet disc tinted by world type.
        var hopRt = UIFactory.NewUI(root.transform, "HopBar").GetComponent<RectTransform>();
        hopRt.anchorMin = hopRt.anchorMax = new Vector2(0, 1); hopRt.pivot = new Vector2(0, 1);
        hopRt.anchoredPosition = new Vector2(360, -104); hopRt.sizeDelta = new Vector2(700, 34);   // -104: under the planet income bar (PlanetIncomeBar)
        var hh = hopRt.gameObject.AddComponent<HorizontalLayoutGroup>();
        hh.spacing = 6; hh.childControlWidth = true; hh.childControlHeight = true; hh.childForceExpandWidth = false;
        hopBar = hopRt;

        // The left-docked panel.
        var bg = UIFactory.Panel(root.transform, "SurfacePanel", UITheme.PanelBg);
        panel = bg.gameObject;
        var prt = bg.rectTransform;
        prt.anchorMin = new Vector2(0, 0); prt.anchorMax = new Vector2(0, 1); prt.pivot = new Vector2(0, 1);
        prt.offsetMin = new Vector2(10, 70); prt.offsetMax = new Vector2(10 + 340, -86);

        var tabs = UIFactory.NewUI(panel.transform, "Tabs").GetComponent<RectTransform>();
        tabs.anchorMin = new Vector2(0, 1); tabs.anchorMax = new Vector2(1, 1); tabs.pivot = new Vector2(0.5f, 1);
        tabs.offsetMin = new Vector2(6, -40); tabs.offsetMax = new Vector2(-6, -6);
        var th = tabs.gameObject.AddComponent<HorizontalLayoutGroup>();
        th.spacing = 4; th.childControlWidth = true; th.childControlHeight = true; th.childForceExpandWidth = true;
        foreach (Tab t in System.Enum.GetValues(typeof(Tab)))
        {
            var tt = t;
            tabButtons[t] = UIFactory.Button(tabs, t.ToString(), () => OpenPanel(tt), 32);
        }

        var body0 = UIFactory.NewUI(panel.transform, "Body").GetComponent<RectTransform>();
        body0.anchorMin = Vector2.zero; body0.anchorMax = Vector2.one;
        body0.offsetMin = new Vector2(4, 4); body0.offsetMax = new Vector2(-4, -44);
        scroll = UIFactory.ScrollView(body0, out content);

        // Bottom readout.
        var rbg = UIFactory.Panel(root.transform, "Readout", new Color(0.03f, 0.05f, 0.09f, 0.82f));
        var rrt = rbg.rectTransform;
        rrt.anchorMin = rrt.anchorMax = new Vector2(0.5f, 0); rrt.pivot = new Vector2(0.5f, 0);
        rrt.anchoredPosition = new Vector2(120, 12); rrt.sizeDelta = new Vector2(900, 58);
        rbg.raycastTarget = false;
        readout = UIFactory.Text(rbg.transform, "", 17, UITheme.Text, TextAlignmentOptions.Center);
        UIFactory.Stretch(readout.rectTransform, 8, 8, 4, 26);
        hint = UIFactory.Text(rbg.transform, "", 15, UITheme.Warn, TextAlignmentOptions.Center);
        UIFactory.Stretch(hint.rectTransform, 8, 8, 30, 2);

        root.SetActive(false);
    }

    static void Width(GameObject go, float w)
    {
        var le = UIFactory.Ensure<LayoutElement>(go);
        le.preferredWidth = w; le.minWidth = w;
    }

    public void OpenPanel(Tab t)
    {
        tab = t;
        panelOpen = true;
        if (panel != null) panel.SetActive(true);
        if (t != Tab.Build) CancelHeld();
        if (t == Tab.Terraform && body != null) TerraformWindow.Instance?.ShowFor(body);
        dirty = true;
    }

    // ---- per frame ---------------------------------------------------------------------------------

    void Update()
    {
        if (body == null || !root.activeSelf) return;
        if (!SurfaceCamera.Active || SurfaceCamera.Body != body) { Hide(); return; }

        titleText.text = $"<b>{body.name}</b>  <size=15><color=#9fb6d0>{WorldLine(body)}</color></size>";
        if (hopFor != body) RebuildHops();
        foreach (var kv in tabButtons)
            kv.Value.image.color = kv.Key == tab ? UITheme.ButtonActive : UITheme.ButtonBg;

        if (!UIFactory.IsTypingInField())
        {
            if (Input.GetKeyDown(KeyCode.Tab)) { panelOpen = !panelOpen; panel.SetActive(panelOpen); }
            if (Input.GetKeyDown(KeyCode.Escape))
            {
                if (held.HasValue) CancelHeld();
                else if (selected != null) ClearSelection();
                else SurfaceCamera.Exit();
            }
            if (Input.GetKeyDown(KeyCode.R) && held.HasValue) { rotation = (rotation + 1) & 3; }
        }

        // The Build tab's cards are rebuilt only when something they show has changed (BuildSignature,
        // asked twice a second) — a rebuild under the cursor resets the hover and the tooltip — plus once
        // every few seconds for the slow-moving figures (tech multipliers). The other tabs keep the plain
        // 1.5 s refresh.
        bool rebuild = dirty;
        if (!rebuild && Time.unscaledTime >= nextRefresh)
        {
            if (tab == Tab.Build)
            {
                nextRefresh = Time.unscaledTime + 0.5f;
                FollowTutorial();
                rebuild = BuildSignature() != buildSig || Time.unscaledTime >= buildForceAt;
            }
            else { nextRefresh = Time.unscaledTime + 1.5f; rebuild = true; }
        }
        if (rebuild) { dirty = false; RebuildPanel(); }
        if (lens != SurfaceLens.Kind.None && Time.unscaledTime >= lensRefreshAt) ApplyLens();

        if (SurfaceCamera.Landed) Interact();
    }

    static string WorldLine(CelestialBody b)
    {
        var sb = new StringBuilder();
        sb.Append(b.type.ToString().Replace("Planet", " world"));
        int n = SurfaceBuildManager.On(b)?.Count ?? 0;
        sb.Append(" · ").Append(n).Append(n == 1 ? " structure" : " structures");
        int q = SurfaceBuildQueue.Count(b);
        if (q > 0) sb.Append(" · ").Append(q).Append(" building");
        return sb.ToString();
    }

    // ---- the globe under the cursor -------------------------------------------------------------

    void Interact()
    {
        var globe = GlobeSurface.Of(body);
        if (globe == null) return;
        var cam = Camera.main;
        bool overUI = PointerOverPanel();
        bool hit = false;
        Vector2Int cell = default;
        // Picked in the world's own frame from the pose on screen, with hysteresis (SurfaceCamera.PickCell):
        // a world-space ray 2,500 units out wobbled by a cell at full zoom (2026-12-18 jitter fix).
        if (!overUI && cam != null && SurfaceCamera.PickCell(Input.mousePosition, out cell))
            hit = true;

        hoverOn = hit;
        if (hit) hoverCell = cell;
        globe.ClearMarks();

        bool hoverValid = true;
        string why = null;
        if (held.HasValue && hit) hoverValid = HeldPreview(globe, cell, out why);
        else if (held.HasValue && BuildPlacement.IsFor(body)) MarkSession(globe);

        if (selected != null)
            foreach (var c in SurfaceBuildingDatabase.Footprint(selected)) globe.Mark(c.x, c.y, new Color32(80, 220, 255, 170));

        globe.SetHover(hoverCell, hit, hoverValid);

        // Clicks.
        if (!overUI && hit)
        {
            if (RightDrag.Clicked) { if (held.HasValue) CancelHeld(); else ClearSelection(); }   // a right-drag pans (2026-12-18)
            if (held.HasValue) HeldClicks(cell);
            else if (Input.GetMouseButtonDown(0)) Select(cell);
        }
        if (painting && Input.GetMouseButtonUp(0)) FinishStroke();

        // Readout.
        readout.text = hit ? CellLine(body, cell) : "";
        string h = null;
        if (Time.unscaledTime < flashUntil) h = flash;
        else if (BuildPlacement.IsFor(body) && BuildPlacement.RefusalShowing) h = BuildPlacement.RefusalText;
        else if (held.HasValue) h = !hoverValid && why != null ? why : HeldHint();
        else h = "WASD or right-drag pan · wheel zoom · Q/E or middle-drag turn/tilt · double-click glides there · click a building to select it";
        hint.text = h ?? "";
        hint.color = held.HasValue && !hoverValid ? UITheme.Bad : UITheme.Warn;
    }

    static string CellLine(CelestialBody b, Vector2Int c)
    {
        var t = b.surface.tiles[c.x, c.y];
        if (t == null) return "";
        var sb = new StringBuilder();
        sb.Append("<b>").Append(Nice(t.type.ToString())).Append("</b>");
        if (t.HasCover) sb.Append(" over ").Append(Nice(t.ground.ToString()));
        if (t.cuts != 0)   // the biomes its cut corners show (smoothed edges, SphereGrid "CUT CORNERS")
            for (int q = 0; q < 4; q++)
            {
                var ct = t.CutType(q);
                bool seen = ct == t.type;
                for (int k = 0; k < q && !seen; k++) seen = t.CutType(k) == ct;
                if (!seen) sb.Append(" / ").Append(Nice(ct.ToString()));
            }
        sb.Append("  ·  ").Append(Mathf.RoundToInt(PlanetTerrainGenerator.ElevationMetres(b, t.elevation))).Append(" m");
        if (t.HasOre)
        {
            var oi = OreDatabase.Get(t.ore);
            sb.Append("  ·  ").Append(oi != null ? oi.displayName : t.ore.ToString()).Append(' ').Append(Mathf.RoundToInt(t.oreRichness * 100f)).Append('%');
        }
        var pb = SurfaceBuildManager.At(b, c.x, c.y);
        if (pb != null) sb.Append("  ·  <color=#7fdcff>").Append(pb.Info.name).Append("</color>");
        else if (SurfaceBuildQueue.JobAt(b, c.x, c.y) != null) sb.Append("  ·  <color=#cfd6de>construction site</color>");
        if (SphereGrid.InPolarCap(b.surface, c.y)) sb.Append("  ·  <color=#9fb6d0>polar cap</color>");
        sb.Append("  <color=#6f8399>(").Append(c.x).Append(", ").Append(c.y);
        if (SphereGrid.IsCube(b.surface))
        {
            // Which face of the cube the cell is on, since the atlas coordinate alone does not say.
            int face = SphereGrid.FaceOf(b.surface.width, c.x, c.y, out _, out _);
            sb.Append(", face ").Append(face + 1);
        }
        sb.Append(")</color>");
        return sb.ToString();
    }

    static string Nice(string s)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < s.Length; i++)
        {
            if (i > 0 && char.IsUpper(s[i]) && !char.IsUpper(s[i - 1])) sb.Append(' ');
            sb.Append(s[i]);
        }
        return sb.ToString();
    }

    // ---- holding a structure ---------------------------------------------------------------------

    static bool Drawn(SurfaceBuildingInfo info)
        => info != null && info.drawMode != BuildDrawMode.Fixed && info.drawMode != BuildDrawMode.NodeChain;

    void Hold(SurfaceBuildingType t)
    {
        CancelHeld();
        ClearSelection();
        held = t;
        rotation = 0;
        var info = SurfaceBuildingDatabase.Get(t);
        if (Drawn(info)) BuildPlacement.Begin(body, t);
        guidance = null; guidanceVersion = -1;
        dirty = true;
    }

    void CancelHeld()
    {
        if (held.HasValue && BuildPlacement.IsFor(body)) BuildPlacement.Cancel();
        held = null;
        painting = false;
        guidance = null;
        dirty = true;
    }

    string HeldHint()
    {
        var info = SurfaceBuildingDatabase.Get(held.Value);
        if (Drawn(info))
        {
            string shape = info.drawMode == BuildDrawMode.Square ? "drag a square" : info.drawMode == BuildDrawMode.Rectangle ? "drag a rectangle" : "paint tiles";
            return $"{info.name}: {shape} on the glowing ground, release to build ({BuildPlacement.CounterShown}/{BuildPlacement.MinTiles} tiles) · right-click to stop";
        }
        return $"{info.name}: click to place · R to rotate · right-click to stop";
    }

    /// Marks the footprint under the cursor. Returns whether it can go there.
    bool HeldPreview(GlobeSurface globe, Vector2Int cell, out string why)
    {
        var info = SurfaceBuildingDatabase.Get(held.Value);
        why = null;
        if (Drawn(info))
        {
            MarkSession(globe);
            bool inSession = BuildPlacement.HasCell(cell);
            bool ok = BuildPlacement.CanPaint(cell, out why) || inSession;
            globe.Mark(cell.x, cell.y, ok ? new Color32(120, 255, 150, 150) : new Color32(255, 90, 80, 160));
            // The ghost of the tile under the cursor (the painted ones are ghosted by MarkSession).
            if (!inSession) SurfaceBuildGhost.ShowCell(body, held.Value, cell, ok);
            return ok;
        }
        bool can = SurfaceBuildManager.CanPlace(body, held.Value, cell.x, cell.y, rotation, out why);
        var col = can ? new Color32(110, 255, 140, 170) : new Color32(255, 85, 75, 170);
        var fp = SurfaceBuildingDatabase.Footprint(held.Value, cell.x, cell.y, rotation);
        foreach (var c in fp) globe.Mark(c.x, c.y, col);
        // 2026-12-19: a translucent ghost of the real model on those cells, turned by R (SurfaceBuildGhost).
        SurfaceBuildGhost.Show(body, held.Value, fp, rotation, can);
        return can;
    }

    void MarkSession(GlobeSurface globe)
    {
        if (!BuildPlacement.IsFor(body)) return;
        if (guidance == null || guidanceVersion != BuildPlacement.Version)
        {
            guidance = BuildPlacement.Guidance();
            guidanceVersion = BuildPlacement.Version;
        }
        if (guidance != null) foreach (var c in guidance) globe.Mark(c.x, c.y, new Color32(140, 255, 170, 55));
        foreach (var c in BuildPlacement.Cells) globe.Mark(c.x, c.y, new Color32(90, 190, 255, 200));
        if (held.HasValue && BuildPlacement.Cells.Count > 0)
            SurfaceBuildGhost.Show(body, held.Value, BuildPlacement.Cells, 0, true);   // the painted tiles, as they'll stand
    }

    void HeldClicks(Vector2Int cell)
    {
        var info = SurfaceBuildingDatabase.Get(held.Value);
        if (Drawn(info))
        {
            bool box = info.drawMode == BuildDrawMode.Square || info.drawMode == BuildDrawMode.Rectangle;
            if (Input.GetMouseButtonDown(0)) { painting = true; paintAnchor = cell; if (!box) BuildPlacement.Paint(cell); }
            if (painting && Input.GetMouseButton(0))
            {
                if (box) BuildPlacement.SetBox(paintAnchor, cell, info.drawMode == BuildDrawMode.Square);
                else if (!BuildPlacement.HasCell(cell)) BuildPlacement.Paint(cell);
            }
            return;
        }
        if (Input.GetMouseButtonDown(0)) PlaceFixed(cell);
    }

    void FinishStroke()
    {
        painting = false;
        if (!BuildPlacement.IsFor(body) || !BuildPlacement.MeetsMinimum) return;
        var t = held.Value;
        if (BuildPlacement.Confirm(out string why))
        {
            SimpleAudio.Instance?.PlayComplete();
            BuildPlacement.Begin(body, t);   // stay in the mode, ready for the next one
            guidance = null;
        }
        else Flash(why);
    }

    void PlaceFixed(Vector2Int cell)
    {
        var t = held.Value;
        bool landing = ColonyLanding.AwaitingOn(body) && t == SurfaceBuildingType.ColonyShipBase;
        bool founding = HomeworldOnboarding.AwaitingCapitol(body) && t == SurfaceBuildingType.PlanetCapitol;
        if (landing || founding)
        {
            // The two placements that SETTLE a world go up on the spot, as in the classic view.
            if (SurfaceBuildManager.CanPlace(body, t, cell.x, cell.y, rotation, out string refused) &&
                SurfaceBuildManager.Place(body, t, cell.x, cell.y, rotation))
            {
                SimpleAudio.Instance?.PlayComplete();
                if (landing) ColonyLanding.Complete();
                if (founding) HomeworldOnboarding.CapitolPlaced(body);
                CancelHeld();
            }
            else { SimpleAudio.Instance?.PlayTick(); Flash(refused); }
            return;
        }
        var job = PlayerCommands.EnqueueFixed(body, t, cell.x, cell.y, rotation, out string why);
        if (job != null)
        {
            SimpleAudio.Instance?.PlayComplete();
            if (SurfaceBuildingDatabase.Get(t).uniquePerWorld) CancelHeld();
        }
        else { SimpleAudio.Instance?.PlayTick(); Flash(why); }
    }

    void Flash(string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        flash = char.ToUpper(text[0]) + text.Substring(1);
        flashUntil = Time.unscaledTime + 2.2f;
    }

    // ---- selection ------------------------------------------------------------------------------

    void Select(Vector2Int cell)
    {
        selected = SurfaceBuildManager.At(body, cell.x, cell.y);
        if (selected != null) { tab = Tab.Overview; panelOpen = true; panel.SetActive(true); }
        dirty = true;
    }

    void ClearSelection() { selected = null; dirty = true; }

    void Demolish(PlacedBuilding p)
    {
        if (p == null) return;
        BuildDemolition.Begin(body);
        BuildDemolition.PaintWhole(p);
        if (BuildDemolition.Confirm(out string why)) { SimpleAudio.Instance?.PlayTick(); selected = null; }
        else Flash(why);
        BuildDemolition.Cancel();
        dirty = true;
    }

    // ---- the lens -----------------------------------------------------------------------------

    void SetLens(SurfaceLens.Kind k)
    {
        lens = k;
        ApplyLens();
        dirty = true;
    }

    void ApplyLens()
    {
        lensRefreshAt = Time.unscaledTime + 1f;
        var g = GlobeSurface.Of(body);
        if (g == null) return;
        g.SetLens(SurfaceLens.Build(body, lens));
    }

    // ---- the panel's contents ---------------------------------------------------------------------

    void Clear()
    {
        // Switched off first: Destroy waits for the end of the frame, and a layout pass in between (the
        // tutorial's scroll-to-card) would otherwise still count the old rows.
        for (int i = content.childCount - 1; i >= 0; i--)
        {
            var go = content.GetChild(i).gameObject;
            go.SetActive(false);
            Destroy(go);
        }
    }

    Tab lastRebuiltTab;
    SurfaceBuildingCategory? lastRebuiltFilter;

    void RebuildPanel()
    {
        if (content == null || body == null) return;
        // Keep the scroll position across a refresh of the same page; a new page starts at the top.
        bool samePage = lastRebuiltTab == tab && lastRebuiltFilter == buildFilter;
        lastRebuiltTab = tab; lastRebuiltFilter = buildFilter;
        var keep = content.anchoredPosition;
        Clear();
        if (!samePage) keep = Vector2.zero;
        switch (tab)
        {
            case Tab.Build: BuildTab(); break;
            case Tab.Survey: SurveyTab(); break;
            case Tab.Overview: OverviewTab(); break;
            case Tab.Terraform: TerraformTab(); break;
        }
        content.anchoredPosition = keep;
        if (tab == Tab.Build && scrollToTarget) ScrollToSpotlight();
    }

    // ============================================================================================
    // THE BUILD TAB — building cards (2026-12-18, docs/decisions-2026-12-18b.md "Build panel")
    //
    // The 2D tray's cards (PlanetViewWindow.BuildStructureCard), carried into the 3D panel. Each card is
    // one button: a picture slot (a coloured square for now — category frame, the building's colour and
    // its footprint — until building art exists), the name, one line on what it is, then three slim lines:
    //   Makes  what one gives        green "+N" with resource icons
    //   Takes  what it costs to run  red "-N"
    //   Build  price, Labor, time    red "-N", the time in game days
    // All of it is read from the data through BuildCardInfo (shared with the 2D tray), so a building
    // added, removed or retuned by another pass shows here without touching this file.
    //
    // Categories: a coloured strip (ALL + one tab per category) filters the list. ALL is the list as it
    // has always been, under category headings. The tutorial opens the category holding its next
    // building and flags both the tab and the card (HomeworldOnboarding.TargetOn).
    //
    // Behaviour is the old rows': a card is always clickable and picks the structure up (Hold); one that
    // can't be built here is dimmed and says why in red; hover gives the full description.
    // ============================================================================================

    /// Is this structure listed on the Build tab at all? (The filter the list has always used.)
    bool Listed(SurfaceBuildingInfo info)
        => info != null && !info.retired && !info.toolboxOnly && SurfaceBuildManager.OfferedOn(body, info.type);

    SortedDictionary<SurfaceBuildingCategory, List<SurfaceBuildingInfo>> Offered()
    {
        var byCat = new SortedDictionary<SurfaceBuildingCategory, List<SurfaceBuildingInfo>>();
        foreach (var info in SurfaceBuildingDatabase.All)
        {
            if (!Listed(info)) continue;
            if (!byCat.TryGetValue(info.category, out var l)) byCat[info.category] = l = new List<SurfaceBuildingInfo>();
            l.Add(info);
        }
        return byCat;
    }

    /// Everything the cards show that can change while the tab is open, folded into one number.
    int BuildSignature()
    {
        unchecked
        {
            int h = 17;
            if (body == null) return h;
            h = h * 31 + body.GetHashCode();
            h = h * 31 + (held.HasValue ? (int)held.Value + 1 : 0);
            h = h * 31 + (buildFilter.HasValue ? (int)buildFilter.Value + 1 : 0);
            var target = HomeworldOnboarding.TargetOn(body);
            h = h * 31 + (target.HasValue ? (int)target.Value + 1 : 0);
            h = h * 31 + (GameMode.DevMode ? 1 : 0);
            foreach (var info in SurfaceBuildingDatabase.All)
            {
                if (!Listed(info)) continue;
                bool ok = SurfaceBuildManager.CanPlaceType(body, info.type, out _);
                SurfaceBuildManager.MinimumCost(info, out int m, out int e);
                bool afford = GameMode.DevMode || PlayerEconomy.CanAfford(m, e, SpeciesCosts.KindFor(info));
                h = h * 31 + (int)info.type * 4 + (ok ? 1 : 0) + (afford ? 2 : 0);
            }
            return h;
        }
    }

    /// The tutorial moved on to a structure in another category: follow it, unless something is in hand.
    void FollowTutorial()
    {
        var target = HomeworldOnboarding.TargetOn(body);
        if (target == lastTarget) return;
        lastTarget = target;
        if (!target.HasValue || held.HasValue) return;
        var info = SurfaceBuildingDatabase.Get(target.Value);
        if (info == null || !buildFilter.HasValue || buildFilter.Value == info.category) return;
        buildFilter = info.category;
        scrollToTarget = true;
        dirty = true;
    }

    void BuildTab()
    {
        if (held.HasValue)
        {
            var hi = SurfaceBuildingDatabase.Get(held.Value);
            UIFactory.Label(content, $"<b>Holding:</b> {hi.name}", 17, UITheme.Accent, 26);
            UIFactory.Button(content, "Stop building (right-click)", CancelHeld, 30);
        }
        var byCat = Offered();
        if (byCat.Count == 0)
        {
            UIFactory.WrapText(content, "Nothing can be built here yet. Settle the world (land a colony ship or found a capital) first.", 15, UITheme.SubText);
            buildSig = BuildSignature(); buildForceAt = Time.unscaledTime + 5f;
            return;
        }

        var target = HomeworldOnboarding.TargetOn(body);
        var targetInfo = target.HasValue ? SurfaceBuildingDatabase.Get(target.Value) : null;
        CategoryStrip(byCat, targetInfo != null ? targetInfo.category : (SurfaceBuildingCategory?)null);

        if (buildFilter.HasValue)
        {
            UIFactory.WrapText(content, SurfaceBuildingCategoryStyle.Blurb(buildFilter.Value), 12, UITheme.SubText);
            if (!byCat.ContainsKey(buildFilter.Value))
                UIFactory.WrapText(content, "<i>Nothing in this category can be built on this world yet.</i>", 13, UITheme.SubText);
        }

        spotlightCard = null;
        foreach (var kv in byCat)
        {
            if (buildFilter.HasValue && kv.Key != buildFilter.Value) continue;
            if (!buildFilter.HasValue)
            {
                var head = UIFactory.Label(content, SurfaceBuildingCategoryStyle.Name(kv.Key), 14, SurfaceBuildingCategoryStyle.Of(kv.Key), 22);
                head.fontStyle = FontStyles.Bold;
            }
            foreach (var info in kv.Value) BuildCard(info, target.HasValue && target.Value == info.type);
        }
        buildSig = BuildSignature();
        buildForceAt = Time.unscaledTime + 5f;
    }

    // ---- the category strip ----

    // Two rows of EVEN tabs (2026-12-19: "AGRICULTURE" was squeezed to 7 pt in a row of four while the
    // second row's three tabs were wider): every row holds the same number of slots, the short row is padded
    // with an empty slot, and the long names have short strip labels (the tooltip keeps the full name).
    void CategoryStrip(SortedDictionary<SurfaceBuildingCategory, List<SurfaceBuildingInfo>> byCat, SurfaceBuildingCategory? flagged)
    {
        var cats = (SurfaceBuildingCategory[])System.Enum.GetValues(typeof(SurfaceBuildingCategory));
        int total = 0;
        foreach (var kv in byCat) total += kv.Value.Count;

        int slots = cats.Length + 1;                    // ALL + each category
        int perRow = (slots + 1) / 2;
        Transform row = StripRow();
        CategoryTab(row, null, total, false);
        int i = 1;
        foreach (var c in cats)
        {
            if (i % perRow == 0) row = StripRow();
            CategoryTab(row, c, byCat.TryGetValue(c, out var l) ? l.Count : 0, flagged.HasValue && flagged.Value == c);
            i++;
        }
        for (; i % perRow != 0; i++) StripSpacer(row);
    }

    /// An empty slot the size of a tab, so a short last row keeps the tabs the same width as the row above.
    static void StripSpacer(Transform row)
    {
        var go = UIFactory.NewUI(row, "CategorySpacer");
        var le = go.AddComponent<LayoutElement>();
        le.minWidth = 0f; le.preferredWidth = 0f; le.flexibleWidth = 1f;
        le.minHeight = 22f; le.preferredHeight = 22f;
    }

    /// The strip's label: the category's name, shortened where it would not fit a quarter of the panel
    /// (ELECTRICAL stays whole: the tutorial's instructions name it).
    static string StripLabel(SurfaceBuildingCategory c)
        => c == SurfaceBuildingCategory.Agriculture ? "AGRI" : SurfaceBuildingCategoryStyle.Name(c);

    Transform StripRow()
    {
        var go = UIFactory.NewUI(content, "CategoryRow");
        var h = go.AddComponent<HorizontalLayoutGroup>();
        h.spacing = 3;
        h.childControlWidth = true; h.childControlHeight = true;
        h.childForceExpandWidth = true; h.childForceExpandHeight = false;
        var le = go.AddComponent<LayoutElement>();
        le.minHeight = 22f; le.preferredHeight = 22f; le.flexibleHeight = 0f;
        return go.transform;
    }

    void CategoryTab(Transform row, SurfaceBuildingCategory? cat, int count, bool flagged)
    {
        bool active = buildFilter == cat;
        Color tint = cat.HasValue ? SurfaceBuildingCategoryStyle.Of(cat.Value) : UITheme.Accent;
        string label = cat.HasValue ? StripLabel(cat.Value) : "ALL";
        var btn = UIFactory.Button(row, label, () =>
        {
            buildFilter = cat;
            scrollToTarget = false;
            dirty = true;
        }, 22f);
        var le = btn.GetComponent<LayoutElement>();
        if (le != null) { le.minWidth = 0f; le.preferredWidth = 0f; le.flexibleWidth = 1f; }

        // The colour is always on (a dim wash when not chosen), as on the 2D tray's tabs: the hue is how
        // you find "the yellow one" for power without reading. Written on the image, not the ColorBlock,
        // which only multiplies it (and would turn every hue muddy over ButtonBg).
        btn.image.color = active ? tint : Dim(tint, count > 0 ? 0.30f : 0.16f);
        var cb = btn.colors;
        cb.normalColor = Color.white; cb.highlightedColor = Color.white; cb.selectedColor = Color.white;
        cb.pressedColor = new Color(0.8f, 0.8f, 0.8f);
        btn.colors = cb;

        var lbl = btn.GetComponentInChildren<TMP_Text>();
        if (lbl != null)
        {
            lbl.enableAutoSizing = true; lbl.fontSizeMin = 8f; lbl.fontSizeMax = 10f;
            lbl.textWrappingMode = TextWrappingModes.NoWrap;
            lbl.margin = new Vector4(2, 0, 2, 0);
            lbl.color = active ? LabelOn(tint) : count > 0 ? tint : Dim(tint, 0.7f);
            if (active) lbl.fontStyle = FontStyles.Bold;
        }

        if (flagged) AlertMarker.Attach(btn.transform as RectTransform);
        UIFactory.Tooltip(btn.gameObject, cat.HasValue
            ? $"{SurfaceBuildingCategoryStyle.Name(cat.Value)} — {SurfaceBuildingCategoryStyle.Blurb(cat.Value)}\n{(count == 1 ? "1 structure" : $"{count} structures")} here"
            : $"Every category, under headings.\n{count} structures here");
    }

    static Color Dim(Color c, float k) => new Color(c.r * k, c.g * k, c.b * k, c.a);

    /// Readable text over a filled tab: dark on the bright hues, light on the dark ones.
    static Color LabelOn(Color bg)
        => (bg.r * 0.299f + bg.g * 0.587f + bg.b * 0.114f) > 0.6f ? new Color(0.06f, 0.07f, 0.09f) : Color.white;

    // ---- one card ----

    static readonly Color CardBg = new Color(0.075f, 0.11f, 0.165f, 0.92f);
    RectTransform spotlightCard;

    void BuildCard(SurfaceBuildingInfo info, bool spotlight)
    {
        var t = info.type;
        bool ok = SurfaceBuildManager.CanPlaceType(body, t, out string why);
        bool founding = t == SurfaceBuildingType.PlanetCapitol && HomeworldOnboarding.AwaitingCapitol(body);
        bool afford = true;
        string price = founding ? "<color=#4DFF6E>free</color>" : BuildCardInfo.Price(info, out afford);

        var plate = UIFactory.Panel(content, "BuildCard", CardBg);
        var v = plate.gameObject.AddComponent<VerticalLayoutGroup>();
        v.padding = new RectOffset(6, 6, 5, 5); v.spacing = 1;
        v.childControlWidth = true; v.childControlHeight = true;
        v.childForceExpandWidth = true; v.childForceExpandHeight = false;
        var group = plate.gameObject.AddComponent<CanvasGroup>();
        if (!ok) group.alpha = 0.55f;

        // ---- picture + name + what it is ----
        var top = UIFactory.NewUI(plate.transform, "Top");
        var th = top.AddComponent<HorizontalLayoutGroup>();
        th.spacing = 7; th.childAlignment = TextAnchor.UpperLeft;
        th.childControlWidth = true; th.childControlHeight = true;
        th.childForceExpandWidth = false; th.childForceExpandHeight = false;
        CardPicture(top.transform, info);
        var col = UIFactory.NewUI(top.transform, "Head");
        var cv = col.AddComponent<VerticalLayoutGroup>();
        cv.spacing = 0;
        cv.childControlWidth = true; cv.childControlHeight = true;
        cv.childForceExpandWidth = true; cv.childForceExpandHeight = false;
        var cle = col.AddComponent<LayoutElement>(); cle.flexibleWidth = 1f; cle.minWidth = 0f;
        string heldTag = held == t ? "  <size=11><color=#4DFF6E>(held)</color></size>" : "";
        UIFactory.WrapText(col.transform, $"<b>{info.name}</b>{heldTag}", 14, info.color);
        UIFactory.WrapText(col.transform, BuildCardInfo.WhatItIs(info), 11, UITheme.SubText);

        // ---- Makes / Takes / Build ----
        var gains = new List<string>();
        var costs = new List<string>();
        BuildCardInfo.Flows(info, gains, costs, out string footnote);
        StatLine(plate.transform, "Makes", gains.Count > 0 ? string.Join("  ", gains) : "<color=#7E8B9C>nothing directly</color>");
        StatLine(plate.transform, "Takes", costs.Count > 0 ? string.Join("  ", costs) : "<color=#7E8B9C>no upkeep</color>");
        string build = founding
            ? $"{price}  <size=10><color=#9FB4C8>· stands at once</color></size>"
            : $"{price}   {ResourceIcons.Cost(ResourceKind.Labor, BuildCardInfo.BuildLabor(info), "0.#")}<size=10><color=#9FB4C8> Labor</color></size>" +
              $"   <size=10><color=#9FB4C8>{GameCalendar.Duration(BuildCardInfo.BuildSeconds(info))}</color></size>";
        StatLine(plate.transform, "Build", build);

        // ---- why not (the old row's red tooltip line, now on the card) ----
        string problem = null;
        if (!founding && !ok) problem = why;
        else if (!founding && !afford)
        {
            SurfaceBuildManager.MinimumCost(info, out int m, out int e);
            problem = SurfaceBuildManager.ShortfallText(m, e, SpeciesCosts.KindFor(info)) ?? "not enough resources";
        }
        if (!string.IsNullOrEmpty(problem))
            UIFactory.WrapText(plate.transform, $"<color=#FF6659>{char.ToUpper(problem[0])}{problem.Substring(1)}</color>", 11, UITheme.Bad);

        // ---- the card is the button ----
        var btn = plate.gameObject.AddComponent<Button>();
        btn.transition = Selectable.Transition.None;   // TrayCardHover owns the colours (no strobe on rebuild)
        btn.navigation = new Navigation { mode = Navigation.Mode.None };
        btn.targetGraphic = plate;
        btn.onClick.AddListener(() => SimpleAudio.Instance?.PlayClick());
        btn.onClick.AddListener(() => { if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null); });
        btn.onClick.AddListener(() => Hold(t));
        plate.gameObject.AddComponent<ButtonHoverSound>();
        plate.gameObject.AddComponent<TrayCardHover>().Init(plate, btn, () => held == t);

        // ---- hover: the whole story ----
        var tip = new StringBuilder();
        tip.Append("<b>").Append(info.name).Append("</b>\n").Append(info.description);
        string wet = SurfaceBuildManager.WaterBuildNote(body, info);
        if (wet != null) tip.Append("\n").Append(wet).Append('.');
        tip.Append("\n\n<color=#9FB4C8>").Append(PlanetViewWindow.FootprintWords(info));
        if (info.index != SurfaceIndexKind.None) tip.Append(" · best on ").Append(SurfaceIndex.ShortName(info.index)).Append(" ground");
        tip.Append("</color>");
        if (footnote != null) tip.Append("\n<size=11><color=#7E8B9C>Figures ").Append(footnote).Append(".</color></size>");
        if (!ok) tip.Append("\n\n<color=#ff8a80>").Append(why).Append("</color>");
        UIFactory.Tooltip(plate.gameObject, tip.ToString());

        if (spotlight)
        {
            AlertMarker.Attach(plate.rectTransform);
            SpotlightFrame.Attach(plate.rectTransform);
            spotlightCard = plate.rectTransform;
        }
    }

    static void StatLine(Transform parent, string word, string body)
        => UIFactory.WrapText(parent, $"<color=#9FB4C8><size=10>{word}</size></color>  {body}", 12, UITheme.Text);

    /// The picture slot: framed in the category's colour, filled with a dim wash of the building's own.
    /// In it, the building's 3D THUMBNAIL (BuildThumbs, 2026-12-19: its real model, level 1, in the
    /// player's colours) once rendered; until then (a few frames) its footprint drawn as coloured squares.
    static void CardPicture(Transform parent, SurfaceBuildingInfo info)
    {
        const float S = 48f;
        var frame = UIFactory.Panel(parent, "Picture", SurfaceBuildingCategoryStyle.Of(info.category));
        frame.raycastTarget = false;
        var le = frame.gameObject.AddComponent<LayoutElement>();
        le.minWidth = S; le.preferredWidth = S; le.minHeight = S; le.preferredHeight = S;
        le.flexibleWidth = 0f; le.flexibleHeight = 0f;
        var fill = UIFactory.Panel(frame.transform, "Fill", Dim(info.color, 0.42f));
        fill.raycastTarget = false;
        UIFactory.Stretch(fill.rectTransform, 2, 2, 2, 2);

        // The footprint squares sit in their own holder, so the thumbnail can hide them when it's ready.
        var shape = UIFactory.NewUI(fill.transform, "Footprint");
        UIFactory.Stretch(shape.GetComponent<RectTransform>(), 0, 0, 0, 0);
        var thumbGo = UIFactory.NewUI(fill.transform, "Thumb");
        UIFactory.Stretch(thumbGo.GetComponent<RectTransform>(), -1, -1, -1, -1);
        var thumb = thumbGo.AddComponent<RawImage>();
        thumb.raycastTarget = false;
        BuildThumbs.Bind(thumb, info.type, 1, shape);

        var cells = SurfaceBuildingDatabase.CellsOf(info.type, 0);
        if (cells == null || cells.Length == 0) return;
        int mx = 1, my = 1;
        foreach (var c in cells) { mx = Mathf.Max(mx, c.x + 1); my = Mathf.Max(my, c.y + 1); }
        float cell = Mathf.Min(9f, 30f / Mathf.Max(mx, my));
        float w = mx * cell, h = my * cell;
        var lit = Color.Lerp(info.color, Color.white, 0.25f);
        foreach (var c in cells)
        {
            var q = UIFactory.Panel(shape.transform, "c", lit);
            q.raycastTarget = false;
            var r = q.rectTransform;
            r.anchorMin = r.anchorMax = new Vector2(0.5f, 0.5f);
            r.pivot = Vector2.zero;
            r.sizeDelta = new Vector2(cell - 1f, cell - 1f);
            r.anchoredPosition = new Vector2(-w * 0.5f + c.x * cell, -h * 0.5f + c.y * cell);
        }
    }

    /// Bring the tutorial's card into view (after OpenBuildFor, or when the step moved on).
    void ScrollToSpotlight()
    {
        scrollToTarget = false;
        if (spotlightCard == null || scroll == null) return;
        Canvas.ForceUpdateCanvases();
        LayoutRebuilder.ForceRebuildLayoutImmediate(content);
        float top = -spotlightCard.anchoredPosition.y - spotlightCard.rect.height * (1f - spotlightCard.pivot.y);
        var p = content.anchoredPosition;
        p.y = Mathf.Max(0f, top - 40f);
        content.anchoredPosition = p;
    }

    // ---- the tutorial's way in ----

    /// "Show me": fly down to `b` if the view isn't there, open the Build tab on the category holding
    /// `focus`, and bring its card into view (it carries the tutorial's flag). The founding capitol is
    /// put straight into the player's hand, as the classic window did. False when the 3D view can't take
    /// it (the legacy switch, a world with no surface) — the caller falls back to the classic window.
    public static bool OpenBuildFor(CelestialBody b, SurfaceBuildingType? focus, Vector3? towards = null)
    {
        if (b == null || UseLegacyWindow || !SurfaceCamera.CanLand(b)) return false;
        // `towards` (optional): the direction to face on landing — used by the opening to point the camera
        // at the capitol's best ground. Only honoured when first entering this world's surface.
        if (!(SurfaceCamera.Active && SurfaceCamera.Body == b) && !SurfaceCamera.Enter(b, towards)) return false;
        if (Instance != null && Instance.body != null && Instance.body != b) { Instance.CancelHeld(); Instance.ClearSelection(); }
        Show(b);
        var ui = Instance;
        ui.OpenPanel(Tab.Build);
        var info = focus.HasValue ? SurfaceBuildingDatabase.Get(focus.Value) : null;
        if (info != null)
        {
            ui.buildFilter = info.category;
            ui.scrollToTarget = true;
            ui.lastTarget = focus;
            if (focus.Value == SurfaceBuildingType.PlanetCapitol && HomeworldOnboarding.AwaitingCapitol(b) && ui.held != focus)
                ui.Hold(focus.Value);
        }
        ui.dirty = true;
        return true;
    }

    void SurveyTab()
    {
        UIFactory.WrapText(content, "One lens at a time. It tints the ground on the globe.", 14, UITheme.SubText);
        foreach (SurfaceLens.Kind k in System.Enum.GetValues(typeof(SurfaceLens.Kind)))
        {
            var kk = k;
            var b = UIFactory.Button(content, SurfaceLens.Name(k), () => SetLens(kk), 32);
            if (lens == k) b.image.color = UITheme.ButtonActive;
            UIFactory.Tooltip(b.gameObject, SurfaceLens.Blurb(k));
        }
        UIFactory.WrapText(content, SurfaceLens.Blurb(lens), 14, UITheme.Text);
    }

    void OverviewTab()
    {
        if (selected != null && SurfaceBuildManager.On(body) != null && SurfaceBuildManager.On(body).Contains(selected))
        {
            var info = selected.Info;
            // The building's 3D thumbnail at its own level (BuildThumbs), beside its name.
            var head = UIFactory.NewUI(content, "SelectedHead");
            var hh = head.AddComponent<HorizontalLayoutGroup>();
            hh.spacing = 8; hh.childAlignment = TextAnchor.MiddleLeft;
            hh.childControlWidth = true; hh.childControlHeight = true;
            hh.childForceExpandWidth = false; hh.childForceExpandHeight = false;
            BuildThumbs.Icon(head.transform, selected.Type, Mathf.Clamp(selected.level, 1, 3), 56f);
            UIFactory.Label(head.transform, $"<b>{info.name}</b>", 19, UITheme.Accent, 26);   // flexible width
            UIFactory.WrapText(content,
                $"Level {selected.level} · {selected.TileCount} tile{(selected.TileCount == 1 ? "" : "s")} · health {selected.CurrentHealth}/{selected.MaxHealth}\n" +
                $"Output {Mathf.RoundToInt(selected.OutputMult * 100f)}%\n{info.description}", 14, UITheme.Text);
            var p = selected;
            UIFactory.Button(content, "Demolish", () => Demolish(p), 30);
            UIFactory.Button(content, "Deselect", ClearSelection, 28);
            UIFactory.Label(content, "", 8, UITheme.Text, 8);
        }
        var b = body;
        var sb = new StringBuilder();
        sb.Append($"<b>{b.name}</b>\n");
        sb.Append($"{Nice(b.type.ToString())}, grid {b.surface.width} x {b.surface.height}\n");
        if (SphereGrid.IsCube(b.surface))
            sb.Append($"Cube-sphere grid: 6 faces of {SphereGrid.FaceN(b.surface.width)} x {SphereGrid.FaceN(b.surface.width)}\n");
        else
            sb.Append($"Polar caps: {SphereGrid.CapRows(b.surface.height)} rows at each pole (no construction)\n");
        int n = SurfaceBuildManager.On(b)?.Count ?? 0;
        sb.Append($"{n} structures, {SurfaceBuildQueue.Count(b)} under construction\n");
        sb.Append(b.Surveyed ? "Surveyed" : "Not surveyed").Append(b.deepSurveyed ? " (deep)" : "").Append('\n');
        UIFactory.WrapText(content, sb.ToString(), 15, UITheme.Text);
        UIFactory.Button(content, "Classic panel (survey, orbit, details) »", () =>
        {
            allowLegacyOnce = true;
            PlanetViewWindow.Instance?.ShowFor(b, PlanetViewWindow.Tab.Overview);
        }, 30);
        UIFactory.Toggle(content, "Always use the classic 2D map", UseLegacyWindow, v => UseLegacyWindow = v, 28);
        UIFactory.WrapText(content, "Controls: WASD or right-drag pan · wheel zoom · Q/E or middle-drag to turn/tilt · double-click to glide · N face north · Tab hide this panel · Esc back to orbit.", 13, UITheme.SubText);
    }

    // ---- moon / planet hop (Q17) --------------------------------------------------------------------

    RectTransform hopBar;
    CelestialBody hopFor;

    void RebuildHops()
    {
        hopFor = body;
        for (int i = hopBar.childCount - 1; i >= 0; i--) Destroy(hopBar.GetChild(i).gameObject);
        if (body == null) return;
        if (body.parentBody != null && SurfaceCamera.CanLand(body.parentBody))
            HopButton(body.parentBody, BodyIcons.Planet(body.parentBody.type), "Planet: ");
        if (body.moons != null)
            foreach (var m in body.moons)
                if (m != null && SurfaceCamera.CanLand(m)) HopButton(m, BodyIcons.Moon(), "Moon: ");
    }

    void HopButton(CelestialBody target, Sprite icon, string prefix)
    {
        var t = target;
        var btn = UIFactory.Button(hopBar, "      " + t.name, () => Hop(t), 30);
        Width(btn.gameObject, Mathf.Clamp(60 + t.name.Length * 9, 110, 240));
        var ic = UIFactory.NewUI(btn.transform, "Icon").AddComponent<Image>();
        ic.sprite = icon; ic.raycastTarget = false; ic.preserveAspect = true;
        var irt = ic.rectTransform;
        irt.anchorMin = irt.anchorMax = new Vector2(0, 0.5f); irt.pivot = new Vector2(0, 0.5f);
        irt.anchoredPosition = new Vector2(8, 0); irt.sizeDelta = new Vector2(22, 22);
        UIFactory.Tooltip(btn.gameObject, prefix + t.name + " — jump the surface view there.");
    }

    void Hop(CelestialBody target)
    {
        CancelHeld(); ClearSelection();
        if (!SurfaceCamera.Enter(target)) return;
        body = target; dirty = true;
        // A terraforming console left open for the world we hopped from follows us to the new one.
        var tw = TerraformWindow.Instance;
        if (tw != null && tw.OpenForOther(target)) tw.ShowFor(target);
    }

    void TerraformTab()
    {
        UIFactory.WrapText(content, "Terraforming runs from its own console. Changes appear on the globe as they happen.", 14, UITheme.SubText);
        var b = body;
        UIFactory.Button(content, "Open terraforming console »", () => TerraformWindow.Instance?.ShowFor(b), 32);
    }
}

/// The tutorial's pulsing yellow frame round the card it wants (SurfaceToolsUI.BuildCard): four 2px edges
/// outside the card's layout, breathing so the eye finds it without it shouting.
public class SpotlightFrame : MonoBehaviour
{
    CanvasGroup group;

    public static SpotlightFrame Attach(RectTransform card)
    {
        var go = UIFactory.NewUI(card, "Spotlight");
        go.AddComponent<LayoutElement>().ignoreLayout = true;
        UIFactory.Stretch(go.GetComponent<RectTransform>(), -2, -2, -2, -2);
        var f = go.AddComponent<SpotlightFrame>();
        f.group = go.AddComponent<CanvasGroup>();
        f.group.blocksRaycasts = false; f.group.interactable = false;
        var col = new Color(1f, 0.85f, 0.1f);
        Edge(go.transform, new Vector2(0, 1), new Vector2(1, 1), new Vector2(0, -2), Vector2.zero, col);
        Edge(go.transform, new Vector2(0, 0), new Vector2(1, 0), Vector2.zero, new Vector2(0, 2), col);
        Edge(go.transform, new Vector2(0, 0), new Vector2(0, 1), Vector2.zero, new Vector2(2, 0), col);
        Edge(go.transform, new Vector2(1, 0), new Vector2(1, 1), new Vector2(-2, 0), Vector2.zero, col);
        return f;
    }

    static void Edge(Transform parent, Vector2 aMin, Vector2 aMax, Vector2 oMin, Vector2 oMax, Color c)
    {
        var e = UIFactory.Panel(parent, "Edge", c);
        e.raycastTarget = false;
        var rt = e.rectTransform;
        rt.anchorMin = aMin; rt.anchorMax = aMax;
        rt.offsetMin = oMin; rt.offsetMax = oMax;
    }

    void Update()
    {
        if (group != null) group.alpha = 0.45f + 0.55f * (0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 5f));
    }
}
