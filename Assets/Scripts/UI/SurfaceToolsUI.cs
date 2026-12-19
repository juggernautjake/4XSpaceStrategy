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
        hopRt.anchoredPosition = new Vector2(360, -84); hopRt.sizeDelta = new Vector2(700, 34);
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
        UIFactory.ScrollView(body0, out content);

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

        if (dirty || Time.unscaledTime >= nextRefresh) { dirty = false; nextRefresh = Time.unscaledTime + 1.5f; RebuildPanel(); }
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
        if (!overUI && cam != null && GlobeSurface.Pick(cam.ScreenPointToRay(Input.mousePosition), out var g, out cell, out _) && g == globe)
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
            if (Input.GetMouseButtonDown(1)) { if (held.HasValue) CancelHeld(); else ClearSelection(); }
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
        else h = "WASD pan · wheel zoom · middle-drag turn/tilt · click a building to select it";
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
            bool ok = BuildPlacement.CanPaint(cell, out why) || BuildPlacement.HasCell(cell);
            globe.Mark(cell.x, cell.y, ok ? new Color32(120, 255, 150, 150) : new Color32(255, 90, 80, 160));
            return ok;
        }
        bool can = SurfaceBuildManager.CanPlace(body, held.Value, cell.x, cell.y, rotation, out why);
        var col = can ? new Color32(110, 255, 140, 170) : new Color32(255, 85, 75, 170);
        foreach (var c in SurfaceBuildingDatabase.Footprint(held.Value, cell.x, cell.y, rotation)) globe.Mark(c.x, c.y, col);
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
        var job = SurfaceBuildQueue.EnqueueFixed(body, t, cell.x, cell.y, rotation, out string why);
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
        for (int i = content.childCount - 1; i >= 0; i--) Destroy(content.GetChild(i).gameObject);
    }

    void RebuildPanel()
    {
        if (content == null || body == null) return;
        Clear();
        switch (tab)
        {
            case Tab.Build: BuildTab(); break;
            case Tab.Survey: SurveyTab(); break;
            case Tab.Overview: OverviewTab(); break;
            case Tab.Terraform: TerraformTab(); break;
        }
    }

    void BuildTab()
    {
        if (held.HasValue)
        {
            var hi = SurfaceBuildingDatabase.Get(held.Value);
            UIFactory.Label(content, $"<b>Holding:</b> {hi.name}", 17, UITheme.Accent, 26);
            UIFactory.Button(content, "Stop building (right-click)", CancelHeld, 30);
        }
        var byCat = new SortedDictionary<SurfaceBuildingCategory, List<SurfaceBuildingInfo>>();
        foreach (var info in SurfaceBuildingDatabase.All)
        {
            if (info == null || info.retired || info.toolboxOnly) continue;
            if (!SurfaceBuildManager.OfferedOn(body, info.type)) continue;
            if (!byCat.TryGetValue(info.category, out var l)) byCat[info.category] = l = new List<SurfaceBuildingInfo>();
            l.Add(info);
        }
        if (byCat.Count == 0)
        {
            UIFactory.WrapText(content, "Nothing can be built here yet. Settle the world (land a colony ship or found a capital) first.", 15, UITheme.SubText);
            return;
        }
        foreach (var kv in byCat)
        {
            var head = UIFactory.Label(content, SurfaceBuildingCategoryStyle.Name(kv.Key).ToUpperInvariant(), 14, SurfaceBuildingCategoryStyle.Of(kv.Key), 22);
            head.fontStyle = FontStyles.Bold;
            foreach (var info in kv.Value)
            {
                var t = info.type;
                bool ok = SurfaceBuildManager.CanPlaceType(body, t, out string why);
                SurfaceBuildManager.MinimumCost(info, out int m, out int e);
                string label = $"{info.name}  <size=13><color=#9fb6d0>{m}m {e}e</color></size>";
                var btn = UIFactory.Button(content, label, () => Hold(t), 30);
                if (held == t) btn.image.color = UITheme.ButtonActive;
                var txt = btn.GetComponentInChildren<TMP_Text>();
                if (txt != null) { txt.alignment = TextAlignmentOptions.Left; txt.margin = new Vector4(10, 0, 6, 0); if (!ok) txt.color = UITheme.Disabled; }
                UIFactory.Tooltip(btn.gameObject, ok ? info.description : info.description + "\n\n<color=#ff8a80>" + why + "</color>");
            }
        }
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
            UIFactory.Label(content, $"<b>{info.name}</b>", 19, UITheme.Accent, 26);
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
        UIFactory.WrapText(content, "Controls: WASD pan · wheel zoom · Q/E or middle-drag to turn · N face north · Tab hide this panel · Esc back to orbit.", 13, UITheme.SubText);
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
