using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using TMPro;

// ============================================================================================
// PLANET VIEW — the surface map you actually develop a world on.
//
// Four tabs over one shared grid (plus a Dev-Mode-only terrain sandbox), in a strip UNDER the map:
//
//   OVERVIEW — what this world is: name, type, size, climate, weather, and how its colony is doing.
//   BUILD    — pick a structure, then place it. The tray is a row of COLOURED CATEGORY TABS (see
//              SurfaceBuildingCategory) rather than one long list. The selected building follows the
//              cursor as a GHOST: snapped to the mouse while it's over open UI, snapped to the GRID once
//              it's over the map. Right-click rotates it at any point, before or after it snaps.
//              Left-click commits. Footprints are tetromino-like, so packing a dense city is a puzzle.
//   SURVEY   — the index overlays. Each paints the grid with its own colour ramp so you can see, at a
//              glance, where a mine or a geothermal plant or a farm actually wants to go. The Sites list
//              and the power grid are folded in here.
//   ORBIT    — what is in orbit, and the shipyard.
//
// Which tabs you may open depends on how far you have got with the world — see TabAvailable, which is
// also the one place that answers "why can't I click that?" in words.
//
// The grid is drawn as ONE point-filtered texture per layer (terrain tint + overlay), not as hundreds
// of UI objects — a 40x20 world is 800 cells and building a GameObject per cell would be miserable.
// Structures and the ghost are a handful of quads on top of that.
// ============================================================================================
public partial class PlanetViewWindow : MonoBehaviour
{
    public static PlanetViewWindow Instance;

    // Exactly the four tabs Raptok asked for, plus the Dev-Mode-only Terrain sandbox (hidden in normal
    // play). Sites and the Power grid folded into Survey; the Infrastructure list folded into Build.
    // Terraform appended (2026-10-09). Row one is the first four; row two holds Terraform and, in Dev
    // Mode only, Terrain — see BuildTabStrip.
    public enum Tab { Overview, Build, Survey, Orbit, Terrain, Terraform }

    // ============================================================================================
    // WHAT EACH TAB NEEDS, AND WHY
    //
    // This is the one place that answers "why can't I click that tab?", and it answers it in words. A
    // greyed tab that doesn't say what's missing is a dead end — the player can see the feature exists
    // and has no idea what to go and do.
    //
    // The milestones, in the order they actually happen:
    //   VISITED   — a ship has been here. You get the map at all.
    //   SURVEYED  — mapped from orbit. Terrain, ores, and the sites that are visible from up there.
    //   DEEP      — a research ship studied it on the ground. The Heat/Fertile/Wind indexes, and the
    //               anomalies you can only find by walking on them.
    //   SETTLED   — a colony ship landed and people live here. Only now can you build. (There was a
    //               CLAIMED step before it; the player-facing claim went 2026-12-13 — see Claim.cs.)
    // ============================================================================================
    bool TabAvailable(Tab t, out string why)
    {
        why = null;
        if (body == null) { why = "no world"; return false; }

        // The sandbox terrain editor. The ONLY tab that Dev Mode gates rather than opens, so it's tested
        // before the blanket Dev Mode pass below — otherwise Dev Mode would unlock it and then this
        // would never be reached to hide it in normal play.
        if (t == Tab.Terrain)
        {
            if (!GameMode.DevMode) { why = "Dev Mode only"; return false; }
            return true;
        }

        if (GameMode.DevMode) return true;

        switch (t)
        {
            case Tab.Overview:
                return true;                       // always: name, type, orbit and host star are free

            case Tab.Orbit:
                return true;                       // always: what's in orbit is visible from up here, and
                                                   // the shipyard section explains itself when there's none

            case Tab.Survey:
                // Always open: it carries Climate and Terraform (known from orbit — name, type, orbit and
                // host star are free on any world), plus the folded Sites and Power sections. The index
                // overlays, ore list and power section inside gate themselves on survey/ownership state,
                // so an unsurveyed world lands here on a readable Climate/Terraform page, not a locked tab.
                return true;

            case Tab.Build:
                if (!body.Surveyed) { why = "survey this world first"; return false; }
                if (body.owner != FactionManager.Player) { why = "settle this world with a colony ship first"; return false; }

                // THE ONE CASE WHERE BUILD OPENS ON AN UNSETTLED WORLD, and the reason the rule below it
                // has an exception at all. A colony ship in orbit waiting for a landing site needs this
                // tab to place itself, and it cannot make the world settled first — placing the hull is
                // what settles it (UnitManager.FinishColonyLanding). Without this the tab that the
                // landing REQUIRES is greyed out with "nobody lives here to build anything", which is
                // true and completely unhelpful.
                if (ColonyLanding.AwaitingOn(body)) return true;
                // ...and the new game's capitol, for the same reason (HomeworldOnboarding).
                if (HomeworldOnboarding.AwaitingCapitol(body)) return true;

                if (!body.settled)
                {
                    why = body.habitability >= Colony.FoundThreshold
                        ? "settle this world — nobody lives here to build anything"
                        : $"terraform to {Colony.FoundThreshold:F0}% (now {body.habitability:F0}%), then settle it";
                    return false;
                }
                return true;
        }
        return true;
    }

    GameObject root;
    TMP_Text titleText;
    RectTransform tabStrip, sidePanel, gridHolder;
    // The world-modifier badges, under the map's bottom-right corner, level with the tabs on the left.
    WorldModifierBadges modifierBadges;
    RawImage mapImage, overlayImage;
    RectTransform mapRT, pieceLayer, ghostLayer;
    SurfaceFx surfaceFx;
    ResourceMapMarkers resourceMarkers;   // resource symbols on the best ground of each active index overlay
    BuildingGridPopup gridPopup;
    PowerGridBadges gridBadges;   // grid tags on the map + the grid list, while the power overlay is up

    // The tile frame under the cursor (DrawHoverFrame). Its own layer because it is rebuilt on its own
    // trigger — the hovered cell changing — and must not take the pieces or the selection with it.
    RectTransform hoverLayer;

    // Placement Mode's two layers: the translucent guidance grids under the ghost, and the numbers over
    // it (the per-tile yields, the size counter, the refusal label). See DrawPlacement.
    RectTransform placementLayer, placementHud;

    // ---- Horizontal wrap ----------------------------------------------------------------------
    //
    // A planet map is a CYLINDER: its left and right edges are the same meridian, and the terrain is
    // generated to join there (PlanetTerrainGenerator.WrapU). So scrolling east past the right edge should
    // arrive back at the left, endlessly, rather than stopping at a wall.
    //
    // Making the pan wrap is the easy half. The hard half is that at the seam you must see BOTH edges at
    // once, which means the map has to be drawn more than once. Rather than duplicate the whole map node,
    // each mirror carries only what is actually visible — terrain, overlay, structures — and is parented
    // INSIDE mapRT, stretched to it and offset by exactly one map width. That way every mirror inherits
    // the zoom and pan for free: there is one source of truth for where the map is, and the copies are
    // rigidly attached to it rather than being kept in sync by hand.
    //
    // Two mirrors, not one. Which side the gap opens on depends on which way you scrolled, and a single
    // mirror would have to be moved across at the moment the gap flips — one more thing to get wrong at
    // exactly the moment the player is looking at it.
    class WrapMirror
    {
        public RectTransform root;
        public RawImage terrain;
        public RawImage overlay;
        public RectTransform pieces;

        /// The power grid, mirrored ABOVE the pieces exactly as it sits on the real map. Its own field
        /// rather than a second use of `overlay`, because the two layers straddle the pieces: the ground
        /// index below, the grid above. One image cannot be on both sides of them.
        public RawImage power;

        /// The city-limits wash (RefreshRangeOverlay), mirrored so the limits do not stop dead at the
        /// seam while the buildings carry on across it.
        public RawImage range;

        /// The city-limits outline, its own layer so its pulse is a tint change (TickRangeOverlay). Shares
        /// the real outline's run list (RangeOutlineGraphic.ShareFrom).
        public RangeOutlineGraphic rangeEdge;

        /// The blacked-out grid of an unsurveyed world. EVERY layer that covers the map has to be
        /// mirrored or the seam becomes a hole in it: without this one the wrapped strip showed the
        /// terrain of an unsurveyed world in full daylight beside the fogged copy of itself, which
        /// reads as half the map being lit differently rather than as a missing overlay.
        public RawImage fog;
    }

    readonly List<WrapMirror> mirrors = new List<WrapMirror>();

    // How far one arrow press scrolls, as a fraction of the viewport width.
    const float ScrollStepFrac = 0.22f;
    // Degrees... rather, pixels per second while an arrow is held down.
    const float ScrollHoldSpeed = 900f;
    float scrollHoldDir;
    TMP_Text statusText;

    // Host map + moon maps. The host map lives in hostViewport (which shrinks to the bottom when any moon
    // is open); moon maps are drawn in moonLayer's top band; moonTabStrip is the row of moon tabs under
    // the map. See the MOON MAPS section near the bottom of the file.
    RectTransform hostViewport, moonLayer, moonTabStrip;
    TMP_Text emptyHint;              // shown in the map area when no map tab is open

    CelestialBody body;
    Tab tab = Tab.Overview;

    // Which category the Build tab's structure tray is showing. Persists across rebuilds AND across
    // worlds: laying out a city means placing six power pieces in a row, and being dropped back on Civil
    // after each one would be maddening. Civil is the opening category because it is where a new colony
    // starts — habitats and storage before reactors.
    SurfaceBuildingCategory buildCategory = SurfaceBuildingCategory.Civil;

    // ---- Map panes (the planet AND its moons) ----
    // Every map is a toggleable pane now: the planet has its own (bigger) tab alongside the moon tabs, and
    // any mix of up to five can be open at once. The open panes TILE the whole map area with no gaps, sized
    // purely by how many are open, and each pane zooms its CONTENTS inside a fixed frame, from the
    // whole-world fit inward (see PANE VIEWS). The host planet keeps its mapRT and all its placement
    // machinery; each open moon carries its own frame, content image and texture in the dictionaries
    // below, and every pane's zoom and pan live in `views` (keyed by world, so opening or closing one
    // never disturbs another's view).
    readonly List<CelestialBody> openMaps = new List<CelestialBody>();   // in open order; host is `body`
    const int MaxOpenMaps = 5;

    readonly Dictionary<CelestialBody, RectTransform> moonFrame = new Dictionary<CelestialBody, RectTransform>();
    readonly Dictionary<CelestialBody, RawImage> moonImg = new Dictionary<CelestialBody, RawImage>();
    readonly Dictionary<CelestialBody, Texture2D> moonTex = new Dictionary<CelestialBody, Texture2D>();

    // A moon is surveyed exactly as a planet is, so its pane needs the same blackout. Its own layer and
    // its own texture per moon, because each moon has its own grid and its own survey progress.
    readonly Dictionary<CelestialBody, RawImage> moonFog = new Dictionary<CelestialBody, RawImage>();
    readonly Dictionary<CelestialBody, Texture2D> moonFogTex = new Dictionary<CelestialBody, Texture2D>();

    // Downscaled planet/moon thumbnails on the tab strip itself, rebuilt whenever the strip is and freed
    // the same way.
    readonly List<Texture2D> moonTabThumbTextures = new List<Texture2D>();

    // The ACTIVE pane: the one the keyboard and the corner controls act on, marked by a bright border.
    // Set by a click, a wheel turn or a corner button in a pane — never by merely hovering one, or the
    // highlight would chase the mouse across the map. See FocusPane.
    CelestialBody activePane;
    // The one pane shown over the whole map area, or null for the tiled layout.
    CelestialBody maximised;

    // How the open panes are arranged in the map area, cycled by the "Change Map View" button. Four formats,
    // each working with the planet plus any number (0–4) of moons, in any open/closed combination:
    //   MoonsAbove — planet large on the bottom, moons in a row across the top
    //   MoonsBelow — planet large on the top, moons in a row across the bottom
    //   MoonsSplit — planet large in the middle, moons split into a row above AND a row below
    //   MoonsSide  — planet large on the left, moons stacked in a column down the right
    enum MapLayout { MoonsAbove, MoonsBelow, MoonsSplit, MoonsSide }
    MapLayout mapLayout = MapLayout.MoonsAbove;
    RectTransform viewFormatBtn;
    TMP_Text viewFormatLabel;

    // Build-mode state.
    SurfaceBuildingType? selected;      // null = nothing picked up

    /// True while the player is carrying an Electrical Engineering piece and has not placed it yet.
    ///
    /// Siting a plant, node or capacitor is entirely a question of what the existing grid already reaches
    /// — an unpowered mine two tiles out of range looks identical to a powered one on the plain map. So
    /// the power overlay comes up on its own for as long as the piece is in hand. The player never has to
    /// know the overlay exists, which is the point: the information appears when it is what you need.
    ///
    /// "In hand" outlasts a single placement, deliberately. DoPlace does not clear `selected` — you keep
    /// the piece so you can lay a run of nodes without re-picking it each time — so the overlay stays up
    /// across the whole run and clears when you actually put the piece down (Esc, or leaving the Build
    /// tab). Clearing it on the first placement would flash the overlay off and on for every node in a
    /// chain, which is the case where it is most wanted.
    /// Carrying something the GRID is relevant to — which is not only the things that make power.
    ///
    /// Anything that DRAWS power needs to know where the grid reaches, or it will be sited somewhere
    /// pretty and brown out (PowerGrid.UnpoweredFactor). A farm, a mine, a factory, a lab: all of them
    /// want to see the grid while they are being placed, alongside whatever index decides how well they
    /// will actually perform there.
    bool CarryingPowerPiece
    {
        get
        {
            if (!selected.HasValue) return false;
            var info = SurfaceBuildingDatabase.Get(selected.Value);
            return info != null
                && (info.category == SurfaceBuildingCategory.Electrical
                    || info.powerDraw > 0f
                    || info.powerRange > 0f);
        }
    }

    /// The power overlay is up — either switched on (the map's bolt shortcut, or the Survey tab's menu),
    /// or automatically because a power piece is in hand on the Build tab.
    ///
    /// ON EVERY TAB (2026-10-10): this used to require the Survey tab, which was right while the switch
    /// lived only in the Survey menu — and silently wrong once the bolt shortcut put the same switch on
    /// the map on every tab. Pressing it anywhere else lit its frame and drew nothing ("Power Grid toggle
    /// icon does not seem to function").
    bool PowerOverlayActive =>
        showPowerOverlay || (tab == Tab.Build && CarryingPowerPiece);

    /// True while the player is carrying a piece whose siting is a question of ORE — a mine, a refinery,
    /// a combustion plant. Exactly the same bargain the power overlay makes: the one map that answers
    /// "where does this go?" comes up on its own while the piece is in hand.
    ///
    /// Tested by index rather than by category, because the buildings that care about ore are spread
    /// across three categories (Harvesting, Industry, Electrical) and the index is the actual statement
    /// of what a building is sited against.
    bool CarryingMiningPiece =>
        selected.HasValue &&
        SurfaceBuildingDatabase.Get(selected.Value).index == SurfaceIndexKind.Mineral;

    // MineralOverlayActive lived here. It made Mineral the ONLY overlay whenever it was up, which is
    // what erased Solar when the player switched Mineral on. Named ore deposits are drawn by
    // PaintIndexInto's own Mineral branch in every case, so no exclusive path is needed — see
    // RefreshOverlays.
    int rotation;
    Vector2Int hoverCell = new Vector2Int(-1, -1);
    bool hoverValid;

    /// Why the held structure cannot go on `hoverCell`, or null when it can. Set with hoverValid (see
    /// RecomputeHoverValidity) so the ghost's red, the cursor readout and the status line all quote the
    /// same answer, worked out once per cell rather than once per reader per frame.
    string hoverWhy;

    /// Re-ask the hover question a few times a second even when the cursor is still: the economy ticks
    /// and another job can claim the ground, and a verdict that only refreshes on mouse movement would
    /// go on saying "need 60 metal" after the metal has arrived.
    float hoverRecheckIn;

    /// Is `hoverCell` a cell that exists on the world this window is showing RIGHT NOW?
    ///
    /// Every read of hoverCell has to go through this rather than the old `hoverCell.x >= 0`, because
    /// "the cursor was over a cell" and "that cell is still on the map" are different questions. PollHover
    /// clamps the cell it stores, so it is always valid for the surface it was read from — and then the
    /// surface underneath it changes without the cursor moving:
    ///
    ///   the window is pointed at another world (a moon tab, a different planet), whose grid is smaller;
    ///   the surface is regenerated at a different resolution from the Survey tab.
    ///
    /// Either leaves a cell from a 128-wide map indexing a 64-wide one, and `tiles[x, y]` throws — once
    /// per frame, from a live text callback, which is how a stale hover turns into a console full of
    /// IndexOutOfRangeException rather than a single visible glitch.
    bool HasHoverCell => body != null && body.surface != null && body.surface.tiles != null
                      && hoverCell.x >= 0 && hoverCell.y >= 0
                      && hoverCell.x < body.surface.width && hoverCell.y < body.surface.height;

    // Survey-mode state.
    // Kept only so the Survey tab's cards still have something to reflect; the OVERLAY is driven by
    // IndexToggles now. Clicking a card sets both, so the tab and the icon bar agree.
    /// The index the side panel describes: the LAST one switched on, or None.
    ///
    /// Derived from IndexToggles rather than stored. There used to be an `activeIndex` field holding a
    /// second opinion beside the set, and that is how the map and the buttons came to disagree about
    /// which overlays were showing.
    SurfaceIndexKind TopIndex()
    {
        if (body == null) return SurfaceIndexKind.None;
        scratchKinds.Clear();
        IndexToggles.Active(body, scratchKinds);
        return scratchKinds.Count > 0 ? scratchKinds[scratchKinds.Count - 1] : SurfaceIndexKind.None;
    }
    readonly List<SurfaceIndexKind> scratchKinds = new List<SurfaceIndexKind>();

    // ============================================================================================
    // THE SHORTCUT COLUMN — bottom right of the map window, mirroring the index bar (2026-10-09)
    //
    // From the bottom up: Demolish (a white bulldozer that turns red while demolition is on) and Power
    // Grid (a lightning bolt). Black plates like the index buttons, and the same bright square frame
    // round whichever are switched on.
    //
    // TOPOGRAPHICAL OVERLAY REMOVED (2026-12-14, outline): the Terrain Heightmap button that sat in slot 2
    // is gone. SurfaceTextureRenderer.ShowContours is session-only and defaults off, so with no button the
    // contour lines simply never draw. The Dev Mode Terrain TAB is untouched. The toolbox above (roads,
    // storage, the paint brush) moved down a slot to close the gap; nothing addresses a slot by number
    // outside BuildShortcutBar / BuildToolbox.
    // ============================================================================================
    RectTransform shortcutBar;
    RawImage demolishIcon;
    Image powerFrame, demolishFrame;
    const float ShortcutPx = 26f, ShortcutGap = 4f, ShortcutMargin = 6f;
    static readonly Color ShortcutPlate = new Color(0.02f, 0.02f, 0.03f, 0.88f);

    void BuildShortcutBar(RectTransform parent)
    {
        shortcutBar = UIFactory.NewUI(parent, "ShortcutBar").GetComponent<RectTransform>();
        shortcutBar.anchorMin = shortcutBar.anchorMax = new Vector2(1f, 0f);
        shortcutBar.pivot = new Vector2(1f, 0f);
        shortcutBar.anchoredPosition = new Vector2(-ShortcutMargin, ShortcutMargin);
        shortcutBar.sizeDelta = new Vector2(ShortcutPx, ShortcutPx * 2f + ShortcutGap);   // BuildToolbox grows it

        demolishIcon = ShortcutButton(0, PixelIcons.Bulldozer, Color.white, ToggleDemolishShortcut,
            "<b>Demolish</b>  (X)\nClear buildings: paint the tiles, then confirm.", out demolishFrame);
        ShortcutButton(1, PixelIcons.Bolt, new Color(0.45f, 0.82f, 1.00f), () => { showPowerOverlay = !showPowerOverlay; lastSig = null; },
            "<b>Power grid</b>\nShow where electricity reaches.", out powerFrame);
        BuildToolbox();   // roads, storage and the paint brush above these (PlanetViewToolbox.cs, 2026-12-08)
    }

    RawImage ShortcutButton(int slot, Texture2D icon, Color tint, System.Action onClick, string tip, out Image frame)
        => ShortcutButton(shortcutBar, new Vector2(0f, slot * (ShortcutPx + ShortcutGap)), icon, tint, onClick, tip, out frame);

    /// The same button anywhere (2026-12-14): the paint brush's flyout puts its Area fill cell in a row
    /// beside the column rather than in a slot of it. `pos` is from the parent's bottom centre.
    RawImage ShortcutButton(RectTransform parent, Vector2 pos, Texture2D icon, Color tint, System.Action onClick, string tip, out Image frame)
    {
        var cell = UIFactory.NewUI(parent, "Shortcut").GetComponent<RectTransform>();
        cell.anchorMin = cell.anchorMax = new Vector2(0.5f, 0f);
        cell.pivot = new Vector2(0.5f, 0f);
        cell.sizeDelta = new Vector2(ShortcutPx, ShortcutPx);
        cell.anchoredPosition = pos;

        var plate = cell.gameObject.AddComponent<Image>();
        plate.color = ShortcutPlate;
        var btn = cell.gameObject.AddComponent<Button>();
        btn.targetGraphic = plate;
        btn.onClick.AddListener(() => onClick());

        var img = UIFactory.NewUI(cell, "Icon").AddComponent<RawImage>();
        img.texture = icon;
        img.color = tint;
        img.raycastTarget = false;
        var irt = img.rectTransform;
        irt.anchorMin = Vector2.zero; irt.anchorMax = Vector2.one;
        irt.offsetMin = new Vector2(3, 3); irt.offsetMax = new Vector2(-3, -3);

        // The "on" frame: four 3px edges under a transparent holder, recoloured together (same build as
        // the index bar's frame, so the two columns read as one family).
        frame = UIFactory.Panel(cell, "Frame", new Color(0, 0, 0, 0));
        frame.raycastTarget = false;
        UIFactory.Stretch(frame.rectTransform);
        FrameEdge(frame.rectTransform, new Vector2(0, 1), new Vector2(1, 1), new Vector2(0, -3), Vector2.zero);
        FrameEdge(frame.rectTransform, new Vector2(0, 0), new Vector2(1, 0), Vector2.zero, new Vector2(0, 3));
        FrameEdge(frame.rectTransform, new Vector2(0, 0), new Vector2(0, 1), Vector2.zero, new Vector2(3, 0));
        FrameEdge(frame.rectTransform, new Vector2(1, 0), new Vector2(1, 1), new Vector2(-3, 0), Vector2.zero);

        UIFactory.Tooltip(cell.gameObject, tip);
        return img;
    }

    void ToggleDemolishShortcut()
    {
        if (BuildDemolition.IsFor(body)) { ExitDemolition(); return; }
        if (!TabAvailable(Tab.Build, out string why))
        {
            NotificationManager.Instance?.Push("Can't demolish here", why, null, NotifKind.Info);
            return;
        }
        EnterDemolition();
    }

    /// Is a text field taking the keyboard? The window's single-key shortcuts (R, X) must not fire while
    /// the player is typing a world's or a fleet's name somewhere else on screen.
    static bool TypingInField()
    {
        var es = EventSystem.current;
        var go = es != null ? es.currentSelectedGameObject : null;
        if (go == null) return false;
        var tmp = go.GetComponent<TMP_InputField>();
        if (tmp != null && tmp.isFocused) return true;
        var legacy = go.GetComponent<InputField>();
        return legacy != null && legacy.isFocused;
    }

    /// Per frame: the bulldozer goes red while demolishing, and the frames show what is switched on.
    // ============================================================================================
    // THE PLANET STATS STRIP — this world's books, bottom-middle under the map (2026-10-09, widened 2026-12-09)
    //
    // Between the tabs (bottom-left) and the world-modifier badges (bottom-right), on EVERY tab of a world
    // you own: per resource, what this planet makes (+, green), what its upkeep uses (-, red), the net,
    // and what it stores against what it can hold. Read from WorldEconomy, which mirrors the economy's own
    // tick (SurfaceOutput / PowerGrid / Industry / Carrying); the HUD's empire-wide rates are the SAME
    // books summed over every owned world (WorldEconomy.Empire), so a planet's strip adds up to the HUD.
    // Stock is pooled across the empire but STORED in cities, so "stored" is this world's share of it
    // (WorldEconomy.Stored). Hover for the full breakdown. Refreshed 3x a second, not per frame.
    // ============================================================================================
    RectTransform econStrip;
    TMP_Text econMetal, econWater, econEnergy, econFood, econResearch;
    float nextEconRefresh;
    const float TabBlockWidth = 90f * 4f + 4f * 3f;     // four tabs and their gaps
    const float BadgeReserve = 170f;                     // the world-modifier badges at the right end

    void BuildEconStrip(RectTransform content)
    {
        var bg = UIFactory.Panel(content, "ProductionStrip", new Color(0.04f, 0.07f, 0.11f, 0.85f));
        // Raycast ON so the strip can carry its breakdown tooltip (LiveHoverTip below).
        econStrip = bg.rectTransform;
        econStrip.anchorMin = new Vector2(0f, 0f); econStrip.anchorMax = new Vector2(MapFraction, 0f);
        econStrip.pivot = new Vector2(0f, 0f);
        econStrip.offsetMin = new Vector2(TabBlockWidth + 8f, TabStripBottom);
        econStrip.offsetMax = new Vector2(-PanelGap - BadgeReserve, TabStripBottom + TabStripHeight);

        var row = bg.gameObject.AddComponent<HorizontalLayoutGroup>();
        row.padding = new RectOffset(8, 8, 3, 3); row.spacing = 10;
        row.childControlWidth = true; row.childControlHeight = true;
        row.childForceExpandWidth = true; row.childForceExpandHeight = true;

        econMetal = EconCell(econStrip);
        econEnergy = EconCell(econStrip);
        econWater = EconCell(econStrip);
        econFood = EconCell(econStrip);
        econResearch = EconCell(econStrip);

        var tip = bg.gameObject.AddComponent<LiveHoverTip>();
        tip.text = EconTooltip;
        econStrip.gameObject.SetActive(false);
    }

    TMP_Text EconCell(RectTransform parent)
    {
        var t = UIFactory.Text(parent, "", 10, UITheme.Text, TextAlignmentOptions.Left);
        t.raycastTarget = false;
        // SHRINK, don't spill (polish 2026-12-09): five cells share whatever is left between the tabs and
        // the badges, which at 1280-1600 wide is ~70-120px a cell — overflowing text ran into the next
        // cell's numbers. Auto-size keeps each cell inside its own column (text changes at most 3x a second,
        // so the fit pass is cheap); Truncate is the last resort below the floor size.
        t.textWrappingMode = TextWrappingModes.NoWrap;
        t.enableAutoSizing = true; t.fontSizeMin = 7f; t.fontSizeMax = 10f;
        t.overflowMode = TextOverflowModes.Truncate;
        return t;
    }

    void RefreshEconStrip()
    {
        if (econStrip == null) return;
        // Not while the capitol is awaited: the prompt on the second tab row reaches across this space.
        bool show = body != null && body.owner == FactionManager.Player
                    && !HomeworldOnboarding.AwaitingCapitol(body);
        if (econStrip.gameObject.activeSelf != show) { econStrip.gameObject.SetActive(show); nextEconRefresh = 0f; }
        if (!show || Time.unscaledTime < nextEconRefresh) return;
        nextEconRefresh = Time.unscaledTime + 0.33f;

        // Make room for the modifier badges by their REAL width (polish 2026-12-09) rather than a fixed 170px:
        // a world with eight modifiers ran its badges over the RESEARCH cell, and a world with none wasted
        // the space the cells need on a small screen.
        if (modifierBadges != null)
        {
            var brt = (RectTransform)modifierBadges.transform;
            float reserve = brt.gameObject.activeInHierarchy && brt.rect.width > 1f ? brt.rect.width + 10f : 0f;
            float right = -PanelGap - reserve;
            if (Mathf.Abs(econStrip.offsetMax.x - right) > 0.5f)
                econStrip.offsetMax = new Vector2(right, econStrip.offsetMax.y);
        }

        var k = WorldEconomy.Of(body);
        // Each column header carries its resource's symbol and signature colour (ResourceIcons, 2026-12-09).
        SetIfChanged(econMetal, EconBlock("METAL", k.metal, k.metalUpkeep, ResourceType.Metal));
        SetIfChanged(econEnergy, EconBlock("ENERGY", k.energyMade, k.energyUsed, ResourceType.Energy));
        SetIfChanged(econWater, EconBlock("WATER", k.water, k.waterUpkeep, ResourceType.Water));
        // Food is a CAPACITY (people the farms can feed), not a flow, so it says feeds / eats.
        SetIfChanged(econFood, body.settled
            ? $"{ResourceIcons.Header(ResourceKind.Food, "FOOD")} <color=#9FB4C8>people fed</color>\n" +
              $"<color=#4DFF6E>+{k.foodMade:0}</color> <color=#9FB4C8>grown</color>  <color=#FF6659>-{k.foodEaten:0}</color> <color=#9FB4C8>eaten</color>\n" +
              $"<color=#9FB4C8>spare</color> <b>{WorldEconomy.Signed(k.FoodNet, "0")}</b>"
            : $"{ResourceIcons.Header(ResourceKind.Food, "FOOD")}\n<color=#9FB4C8>nobody to feed yet</color>");
        // Research has no upkeep and no per-world store: it banks empire-wide, in three pools.
        float rp = k.research * TechEffects.ResearchRateMult;
        SetIfChanged(econResearch,
            $"{ResourceIcons.Header(ResourceKind.Research, "RESEARCH")} <color=#9FB4C8>banked</color> {ResearchManager.ResearchPoints}\n" +
            $"<color=#4DFF6E>+{rp:0.0}</color> <color=#9FB4C8>made</color>  <color=#7E8B9C>no upkeep</color>\n" +
            $"<color=#9FB4C8>net</color> <b>{WorldEconomy.Signed(rp)}</b>/day");
    }

    static void SetIfChanged(TMP_Text t, string s) { if (t != null && t.text != s) t.text = s; }

    /// "METAL  stored 812/5000 / +1.2 made  -0.4 used / net +0.8/day" — made green, used red.
    string EconBlock(string name, float made, float used, ResourceType r)
    {
        WorldEconomy.Stored(body, r, out float held, out float cap);
        string usedTxt = used > 0.005f ? $"<color=#FF6659>-{used:0.0}</color>" : "<color=#7E8B9C>-0</color>";
        return $"{ResourceIcons.Header(ResourceIcons.Of(r), name)} <color=#9FB4C8>stored</color> {held:0}<size=9><color=#7C8CA0>/{cap:0}</color></size>\n" +
               $"<color=#4DFF6E>+{made:0.0}</color> <color=#9FB4C8>made</color>  {usedTxt} <color=#9FB4C8>used</color>\n" +
               $"<color=#9FB4C8>net</color> <b>{WorldEconomy.Signed(made - used)}</b>/day";
    }

    /// The strip's hover: everything on it spelled out, plus the empire it adds up to.
    string EconTooltip()
    {
        if (body == null) return null;
        var k = WorldEconomy.Of(body);
        var sb = new System.Text.StringBuilder();
        sb.Append($"<b>{body.name} — planet stats</b>  <color=#9FB4C8>(per day; 1 second = 1 day)</color>\n");
        sb.Append($"{ResourceIcons.Tag(ResourceKind.Metal)} Metal: <color=#4DFF6E>+{k.metal:0.00}</color> from {k.mines} mine{(k.mines == 1 ? "" : "s")}, {k.refineries} refiner{(k.refineries == 1 ? "y" : "ies")}" +
                  $" · <color=#FF6659>-{k.metalUpkeep:0.00}</color> factories while building, terraforming\n");
        sb.Append($"{ResourceIcons.Tag(ResourceKind.Energy)} Energy: <color=#4DFF6E>+{k.energyMade:0.00}</color> generated · <color=#FF6659>-{k.energyUsed:0.00}</color> drawn by consumers on the grid");
        float bank = PowerGrid.TotalStorage(body);
        if (bank > 0f) sb.Append($" · batteries {PowerGrid.TotalStored(body):0}/{bank:0}");
        sb.Append("\n");
        sb.Append($"{ResourceIcons.Tag(ResourceKind.Water)} Water: <color=#4DFF6E>+{k.water:0.00}</color> from desalination and pumps · " +
                  $"<color=#FF6659>-{k.waterDrunk:0.00}</color> drunk · <color=#FF6659>-{k.waterUpkeep - k.waterDrunk:0.00}</color> terraforming\n");
        if (k.waterDrunk > 0f) sb.Append($"   <color=#9FB4C8>{WaterSupply.Line(body)}</color>\n");
        if (body.settled) sb.Append($"{ResourceIcons.Tag(ResourceKind.Food)} Food: farms feed {k.foodMade:0}, people eat {k.foodEaten:0}\n");
        sb.Append($"{ResourceIcons.Tag(ResourceKind.Research)} Research: <color=#4DFF6E>+{k.research * TechEffects.ResearchRateMult:0.00}</color> from labs\n");
        if (k.factories > 0) sb.Append($"{ResourceIcons.Tag(ResourceKind.Industry)} Industry: {k.industry:0.0} from {k.factories} factor{(k.factories == 1 ? "y" : "ies")} · builds at x{k.buildSpeed:0.00}\n");
        sb.Append($"{ResourceIcons.Tag(ResourceKind.Storage)} Storage here: {CityLogistics.WorldStorage(body):0} of the empire's {PlayerEconomy.Capacity(ResourceType.Metal):0}\n");
        sb.Append(CityStockLines(body));

        var e = WorldEconomy.Empire(out int worlds);
        sb.Append($"\n<b>Empire</b> <color=#9FB4C8>({worlds} world{(worlds == 1 ? "" : "s")} added together — the HUD's numbers)</color>\n");
        sb.Append($"{ResourceIcons.Tag(ResourceKind.Metal)} {WorldEconomy.Signed(e.metal - e.metalUpkeep)} · {ResourceIcons.Tag(ResourceKind.Energy)} {WorldEconomy.Signed(e.EnergyNet)} · " +
                  $"{ResourceIcons.Tag(ResourceKind.Water)} {WorldEconomy.Signed(e.water - e.waterUpkeep)} · {ResourceIcons.Tag(ResourceKind.Research)} {WorldEconomy.Signed(e.research * TechEffects.ResearchRateMult)} <color=#9FB4C8>net per day</color>");
        return sb.ToString();
    }

    /// Each city's OWN stock on this world and the freight on its roads (2026-12-14, CityStock / CityFreight):
    /// "Capitol: 1,204 metal · 830 energy · 300 water · 0 food (of 6,000 each) · network 1".
    static string CityStockLines(CelestialBody b)
    {
        var cities = CityLogistics.CitiesOf(b);
        if (cities.Count == 0) return "";
        var sb = new System.Text.StringBuilder();
        sb.Append("<color=#9FB4C8>Held in this world's cities (each city keeps its own stock):</color>\n");
        foreach (var c in cities)
        {
            sb.Append($"   <b>{c.Name}</b>{(c.isCapital ? " (seat)" : "")}: " +
                      $"{ResourceIcons.Tag(ResourceKind.Metal)} {CityStock.CityAmount(b, c, ResourceType.Metal):0} · " +
                      $"{ResourceIcons.Tag(ResourceKind.Energy)} {CityStock.CityAmount(b, c, ResourceType.Energy):0} · " +
                      $"{ResourceIcons.Tag(ResourceKind.Water)} {CityStock.CityAmount(b, c, ResourceType.Water):0} · " +
                      $"{ResourceIcons.Tag(ResourceKind.Food)} {CityStock.CityAmount(b, c, ResourceType.Food):0}" +
                      $" <color=#9FB4C8>(holds {c.Storage:0} each · road network {c.network + 1})</color>\n");
        }
        string freight = CityFreight.Readout(b);
        if (!string.IsNullOrEmpty(freight)) sb.Append("<color=#9FB4C8>Freight on the road:</color>\n").Append(freight);
        return sb.ToString();
    }

    void TickShortcutBar()
    {
        if (shortcutBar == null) return;
        bool demo = BuildDemolition.IsFor(body);
        if (demolishIcon != null) demolishIcon.color = demo ? new Color(1f, 0.25f, 0.2f) : Color.white;
        SetShortcutFrame(demolishFrame, demo, new Color(1f, 0.3f, 0.25f));
        SetShortcutFrame(powerFrame, showPowerOverlay, new Color(0.45f, 0.82f, 1.00f));
        TickToolbox();
    }

    static void FrameEdge(RectTransform parent, Vector2 aMin, Vector2 aMax, Vector2 oMin, Vector2 oMax)
    {
        var e = UIFactory.Panel(parent, "Edge", new Color(0, 0, 0, 0));
        e.raycastTarget = false;
        var rt = e.rectTransform;
        rt.anchorMin = aMin; rt.anchorMax = aMax;
        rt.offsetMin = oMin; rt.offsetMax = oMax;
    }

    static void SetShortcutFrame(Image frame, bool on, Color c)
    {
        if (frame == null) return;
        var col = on ? c : new Color(0, 0, 0, 0);
        for (int i = 0; i < frame.transform.childCount; i++)
        {
            var img = frame.transform.GetChild(i).GetComponent<Image>();
            if (img != null) img.color = col;
        }
    }

    // The brush flyout (2026-12-14) hangs OUTSIDE the column's rect, to its left, so it is asked for on
    // its own: a press on a flyout option must not also start a brush stroke on the map behind it.
    bool PointerOverShortcuts(Vector2 p)
        => (shortcutBar != null && shortcutBar.gameObject.activeInHierarchy &&
            RectTransformUtility.RectangleContainsScreenPoint(shortcutBar, p, null))
           || PointerOverBrushFlyout(p);
    // The Power grid is now a Survey overlay rather than its own tab: this flag is the "showing the power
    // grid" option. NOT exclusive with the index ramps any more — the grid has its own layer above the
    // buildings while an index ramp sits below them, so both can be read at once.
    /// How strongly the power grid washes over everything under it.
    ///
    /// The overlay paints its own per-texel alphas — a dull ground at 0.62, lit tiles at 0.34-0.42, the
    /// rim brighter still — and this scales all of them at once on the RawImage, so their RELATIVE
    /// strengths, which are what make the map readable, are untouched. Halving them is what lets a
    /// ground index stay legible underneath: the two are shown together far more often than not, and at
    /// full strength the grid simply erased whichever index the player had also asked for.
    const float PowerOverlayAlpha = 0.5f;
    /// A fully served grid's coverage on the power overlay.
    static readonly Color PowerLitBlue = new Color(0.15f, 0.62f, 1.00f, 0.44f);

    /// Texels a single open MOON pane may spend on its map. A quarter of the host's, because several
    /// moons can be open at once and each is a fraction of the window — a moon-sized grid still gets the
    /// tile art at its native resolution, which is the point.
    const int MoonPaneTexelBudget = 512 * 1024;   // quartered 2026-12-09 with the main map

    bool showPowerOverlay;
    // Not readonly: BuildQueueSection points it at queueLive while the queue's rows are made, so the
    // queue's bindings can be cleared and remade on their own (see RefreshQueueInPlace).
    LiveSet live = new LiveSet();
    readonly LiveSet queueLive = new LiveSet();
    RectTransform queueHolder;   // the queue section of the Build panel; null on every other panel
    string lastSig = null;
    Texture2D overlayTex;
    // The power grid's own layer and texture — see the note where it is built. Separate from
    // overlayTex because the two are drawn at once now, at different depths.
    RawImage powerOverlayImage;
    Texture2D powerTex;
    // The city-limits layers — see RefreshRangeOverlay: the wash, and the pulsing outline above it.
    RawImage rangeOverlayImage;
    Texture2D rangeTex;
    RangeOutlineGraphic rangeEdgeImage;
    readonly List<RangeOutlineGraphic.Run> rangeRuns = new List<RangeOutlineGraphic.Run>();
    bool[] rangeIn;
    long rangeKey;
    float rangeRecheckIn;
    float rangeFade = 1f;
    CelestialBody rangeBody;
    Color32[] rangeOut;
    float powerRepaintIn;   // see Update: the power overlay repaints on a timer, not every frame
    Color[] powerPx;        // reused scratch for that repaint — see RefreshPowerOverlay
    bool[] powerLit;        // ...and which tiles any grid reaches, for the edge pass
    Color[] powerOut;       // ...and the supersampled texels the rim is drawn into
    Color[] powerPrevPx;    // the last repaint's tile colours and lit set, so an unchanged grid skips
    bool[] powerPrevLit;    // the supersample and upload (see RefreshPowerOverlay)

    RawImage surveyFogImage;    // the veil over an unsurveyed world
    RectTransform surveyMarkerLayer;
    readonly List<RectTransform> surveyMarkers = new List<RectTransform>();
    readonly List<Image> surveyMarkerFills = new List<Image>();
    readonly List<Image> surveyMarkerEdges = new List<Image>();
    IndexIconBar hostIndexBar;
    float nextFogRepaint;
    Texture2D surveyFogTex;
    Color32[] surveyFogPx;

    // Selection marker (see DrawSelectionMarker / AnimateMarker).
    RectTransform markerLayer;
    Image markerArrow;
    // The selected building's edge glow (BuildSelectionGlow): one RawImage over its footprint's box, its
    // texture kept while the same building stays selected so a zoom rebuild does not regenerate it.
    RawImage markerGlow;
    float markerShownAt = -10f;
    Texture2D markerGlowTex;
    long markerGlowKey;

    // Per-plate push arrows for the tectonics overlay (see DrawPlateArrows). Its own layer so they clear
    // and redraw independently of the selection marker.
    RectTransform plateArrowLayer;
    float markerArrowBaseY;
    PlacedBuilding lastMarkedSelection;

    // A FULL-SCREEN window (Raptok's request: selecting a planet fills the screen with the Planet
    // View). Measured from the live canvas rather than the 1920x1080 reference so it fills the ACTUAL
    // screen, with a small margin so the frame isn't flush to the edge. Re-measured on every open
    // (ShowFor) since the canvas rect isn't known at bootstrap. The map zooms inside its viewport; the
    // resize grip and draggable title bar still work, so it can be shrunk by hand afterwards.
    // The SAME margin WindowFit clamps to. It used to be its own 8, while WindowFit enforced 14 — so this
    // sized the window 12px wider and taller than the clamp would allow, and every open began with the
    // window over the edge until something re-fitted it. Two numbers describing one relationship is how
    // that happens; there is now one, and it lives with the code that enforces it.
    static Vector2 WindowSize(Transform parent)
    {
        var canvas = parent != null ? parent.GetComponentInParent<Canvas>() : null;
        var crt = canvas != null ? canvas.GetComponent<RectTransform>() : null;
        bool measured = crt != null && crt.rect.width > 1f && crt.rect.height > 1f;
        Vector2 screen = measured ? crt.rect.size : new Vector2(1920f, 1080f);   // fallback: reference res

        // Fill the canvas, less the margin, and nothing else.
        //
        // There were 640x400 minimums here. They are deliberately gone rather than reinstated: a minimum
        // can only ever be honoured by exceeding the canvas, which is precisely the off-canvas state this
        // is meant to prevent — and WindowFit would immediately shrink it back anyway, so the floor was
        // never real. (An earlier attempt wrote it as Min(Max(640, X), X), which is algebraically just X:
        // a floor that reads as a guarantee and provides none. Better to not claim it.)
        float m = WindowFit.Margin * 2f;
        return new Vector2(screen.x - m, screen.y - m);
    }

    // Raptok's layout: the surface map anchors to the LEFT and never takes more than 3/4 of the window
    // width; the far-right 1/4 is the selected tab's panel. Expressed as an anchor fraction rather than a
    // pixel width so it scales with the full-screen window and can never creep past three-quarters.
    const float MapFraction = 0.75f;

    // The status line's height. FIXED, and the map's bottom edge is a matching fixed literal.
    //
    // It was 30px, which fitted the one or two lines it carried at the time. Then the Survey readout
    // learned to describe an index AND the power grid AND the world-wide weather or solar ceiling at
    // once, three lines need ~41px, and UISanityGuard caught the bottom line being clipped.
    //
    // THE OBVIOUS FIX — grow the box and push the map's bottom edge up with it — IS A TRAP, and it was
    // tried first. `gridHolder` is the map viewport, and every one of the map's own bounds is derived
    // from its rect (at the time: the fit, cover and max zoom, and the pan clamp's slack). `tilePx` and
    // `mapPan` were persistent fields that those bounds CLAMPED but never restored, so each resize was a
    // one-way ratchet (the views are relative to their frames now — see PANE VIEWS — but the geometry
    // still should not move under the cursor) — hovering on and off the map stripped about 1% of zoom every time, permanently.
    // Worse, at contain zoom the map's bottom edge coincides with the viewport's, so a cursor in the
    // last few pixels flipped hover-valid → 3-line status → viewport shrinks → hover invalid → 1-line
    // status → viewport grows, a two-frame flicker that rebuilt the moon panes every frame it ran.
    //
    // So the geometry stays still and the TEXT adapts instead: three lines are reserved, and TMP's auto
    // sizing shrinks the font a couple of points on the rare occasion the content needs a fourth.
    // Nothing downstream of the layout can tell the difference, which is the entire point.
    const float StatusHeight = 44f;         // three lines at UITheme.SmallSize
    const float StatusMapGap = 4f;          // breathing room between the status line and the map above it
    const float StatusMapBottom = StatusHeight + StatusMapGap;
    const float PanelGap = 8f;      // gap between the map's right edge and the panel

    // The tab strip sits UNDER the map, between it and the status line — Raptok's layout, and the reason
    // the map column now stacks bottom-up as: status line, tabs, map.
    //
    // Tabs under the map rather than over it puts the control you click NEXT to the thing it changes:
    // the side panel's contents are what a tab switches, and the eye travels tab → panel across the
    // bottom-right corner instead of all the way back up over the map. It also gives the map the full
    // height of the column, since the content area already clears the title bar on its own.
    // Two rows of tabs since 2026-10-09 (four across, then Terraform / Terrain).
    const float TabRowHeight = 26f;
    const float TabRowGap = 3f;
    const float TabStripHeight = TabRowHeight * 2f + TabRowGap;
    const float TabStripGap = 6f;                                    // between the tabs and the map above
    const float TabStripBottom = StatusMapBottom;                    // tabs sit directly on the status line
    const float MapBottom = TabStripBottom + TabStripHeight + TabStripGap;

    public static void Create(Transform parent)
    {
        if (Instance != null) return;
        var go = new GameObject("PlanetViewWindow");
        go.transform.SetParent(parent, false);
        Instance = go.AddComponent<PlanetViewWindow>();
        Instance.Build(parent);
    }

    void Build(Transform parent)
    {
        var content = UIFactory.Window(parent, "Planet View", WindowSize(parent), out root, out titleText);
        root.GetComponent<RectTransform>().anchoredPosition = Vector2.zero;

        // Tabs — UNDER THE MAP (the left 3/4), sitting directly on top of the status line, per Raptok's
        // layout. Inset by PanelGap on the right exactly as the status line is, so the map, the tabs and
        // the status readout share one right edge and the side panel starts cleanly past all three.
        tabStrip = UIFactory.NewUI(content, "Tabs").GetComponent<RectTransform>();
        tabStrip.anchorMin = new Vector2(0, 0); tabStrip.anchorMax = new Vector2(MapFraction, 0);
        tabStrip.pivot = new Vector2(0.5f, 0);
        tabStrip.sizeDelta = new Vector2(-PanelGap, TabStripHeight);
        tabStrip.anchoredPosition = new Vector2(-PanelGap * 0.5f, TabStripBottom);
        // Two ROWS of tabs now (BuildTabStrip), stacked top to bottom, each left-aligned under the map.
        var th = tabStrip.gameObject.AddComponent<VerticalLayoutGroup>();
        th.spacing = TabRowGap; th.childControlWidth = true; th.childControlHeight = true;
        th.childForceExpandWidth = true; th.childForceExpandHeight = false;
        th.childAlignment = TextAnchor.UpperLeft;

        // THE PRODUCTION STRIP (2026-10-09), on every tab (2026-12-09): this world's income, upkeep and net per
        // resource, under the map and to the right of the four tabs. See RefreshEconStrip.
        BuildEconStrip(content);

        // WORLD MODIFIERS — anchored under the map's bottom-RIGHT corner, on the same line as the tabs that
        // hang off its bottom-left. Its own object rather than a child of the tab strip, because the strip
        // is torn down and rebuilt on every Rebuild and these keep themselves current (see
        // WorldModifierBadges); Rebuild only has to tell them which world.
        modifierBadges = WorldModifierBadges.Attach(content, null, 22f);
        var mrt = modifierBadges.GetComponent<RectTransform>();
        mrt.anchorMin = new Vector2(MapFraction, 0); mrt.anchorMax = new Vector2(MapFraction, 0);
        mrt.pivot = new Vector2(1f, 0.5f);
        mrt.anchoredPosition = new Vector2(-PanelGap, TabStripBottom + TabStripHeight * 0.5f);

        // The VIEWPORT: a fixed window onto the surface, anchored to the LEFT and capped at 3/4 of the
        // window width (MapFraction). It never changes size — zooming scales the map INSIDE it, which is
        // what a map window should do. It used to resize the window itself, so zooming in on a big world
        // grew the panel off the edge of the screen.
        gridHolder = UIFactory.NewUI(content, "Viewport").GetComponent<RectTransform>();
        gridHolder.anchorMin = new Vector2(0, 0); gridHolder.anchorMax = new Vector2(MapFraction, 1);
        gridHolder.offsetMin = new Vector2(0, MapBottom);           // clear the tabs AND the status line below
        // Flush to the top of the content area: UIFactory.Window already insets `content` by 42 to clear
        // the title bar, so the old -32 here was reserving room for a tab strip that has moved to the
        // bottom. The map gets that height back.
        gridHolder.offsetMax = new Vector2(-PanelGap, 0);           // gap before the panel
        var vpImg = gridHolder.gameObject.AddComponent<Image>();
        vpImg.color = new Color(0.06f, 0.08f, 0.11f, 1f);          // themed grout that shows between tiled panes
        gridHolder.gameObject.AddComponent<RectMask2D>();          // panes are clipped to the map area

        // Shown when no map tab is open — the map area is otherwise blank, so it says what to do.
        emptyHint = UIFactory.Text(gridHolder, "Click a planet or moon tab to view its map.",
                                   UITheme.SmallSize, UITheme.SubText, TextAlignmentOptions.Center);
        UIFactory.Stretch(emptyHint.rectTransform);
        emptyHint.gameObject.SetActive(false);

        // The HOST planet map lives in its own sub-viewport — one pane among the tiled panes. LayoutPanes
        // positions it into its grid cell (the whole area when it's the only one open) and hides it when the
        // planet tab is closed. Every fit/pan/zoom/confirm calculation measures THIS rect, so the host map
        // re-fits into whatever cell it's given and its clicks keep mapping correctly.
        hostViewport = UIFactory.NewUI(gridHolder, "HostViewport").GetComponent<RectTransform>();
        UIFactory.Stretch(hostViewport);
        hostViewport.gameObject.AddComponent<RectMask2D>();
        AddPaneBackdrop(hostViewport);   // first, so the map draws over it

        // The map sits in its own clip (NewMapClip) so a map narrower than its pane can be cropped to
        // exactly one world wide — the "porthole" that lets it spin endlessly at every zoom.
        mapClip = NewMapClip(hostViewport);
        var mapGO = UIFactory.NewUI(mapClip, "Map");
        mapImage = mapGO.AddComponent<RawImage>();
        mapRT = mapImage.rectTransform;
        // Centre-anchored and free-floating inside the viewport: its size is the zoom, its position is
        // the pan. Everything on the map (pieces, ghost, markers) is anchored in ITS normalised space,
        // so they all follow for free.
        mapRT.anchorMin = mapRT.anchorMax = new Vector2(0.5f, 0.5f);
        mapRT.pivot = new Vector2(0.5f, 0.5f);
        mapRT.anchoredPosition = Vector2.zero;

        var ovGO = UIFactory.NewUI(mapRT, "Overlay");
        overlayImage = ovGO.AddComponent<RawImage>();
        UIFactory.Stretch(overlayImage.rectTransform);
        overlayImage.raycastTarget = false;
        ovGO.SetActive(false);

        // ============================================================================================
        // THE UNSURVEYED GROUND, BLACKED OUT
        //
        // A world nobody has mapped shows its grid and nothing in it: one opaque cell per grid cell,
        // lifting cell by cell as the survey front crosses the world. Above the ground overlay so it
        // hides the indexes and the tectonics with the terrain — an unsurveyed world should not be
        // leaking its fault lines — and below everything else, because there is nothing else on a world
        // nobody has been to.
        // ============================================================================================
        var fogGO = UIFactory.NewUI(mapRT, "SurveyFog");
        surveyFogImage = fogGO.AddComponent<RawImage>();
        UIFactory.Stretch(surveyFogImage.rectTransform);
        surveyFogImage.raycastTarget = false;
        fogGO.SetActive(false);

        // ============================================================================================
        // THE BLOCK A SHIP IS WORKING, FRAMED AND PULSING
        //
        // A child of the MAP, not of the viewport, so it pans and zooms with the ground it is framing —
        // a marker that stayed put while the map moved under it would be pointing at the wrong place
        // the moment anybody scrolled.
        //
        // And a set of RectTransforms rather than pixels baked into the fog texture, which is the whole
        // reason this is affordable: the marker pulses every frame, and a pulsing texture would mean
        // rebuilding and re-uploading a two-hundred-thousand-texel image sixty times a second. Moving a
        // rectangle and changing two colours costs nothing.
        // ============================================================================================
        surveyMarkerLayer = UIFactory.NewUI(mapRT, "SurveyMarkers").GetComponent<RectTransform>();
        UIFactory.Stretch(surveyMarkerLayer);
        surveyMarkerLayer.gameObject.SetActive(false);
        // The scan line at the survey front, and the deep-survey front (SurveyMapScan). The host draws its
        // own level-1 block frames above, so this adds only the lines and the deep front here.
        SurveyMapScan.Attach(mapRT, () => body, false);

        // Points of interest sit ABOVE the terrain but BELOW the pieces: a site is GROUND, so a building
        // put on top of it should cover it. Built before the piece layer so hierarchy order says so.
        siteLayer = UIFactory.NewUI(mapRT, "Sites").GetComponent<RectTransform>();
        UIFactory.Stretch(siteLayer);

        // The index buttons, pinned to the top right of the VIEWPORT rather than of the map — furniture
        // belongs to the window, and a bar that panned off with the terrain would be a bar you have to
        // go and find. Parented to gridHolder rather than hostViewport so the viewport's RectMask2D
        // cannot clip it at the edges.
        hostIndexBar = IndexIconBar.Attach(gridHolder, body);
        // Only the worlds whose maps are open count toward which indexes the bar offers.
        hostIndexBar.OpenWorlds = () => openMaps;
        // ...and its mirror in the bottom-right corner: Demolish, Power Grid, then the toolbox.
        BuildShortcutBar(gridHolder);

        // ============================================================================================
        // THE POWER GRID GETS ITS OWN LAYER, BETWEEN THE GROUND AND THE BUILDINGS
        //
        // Overlays used to share one image, which forced them to be mutually exclusive — and the loser
        // was always the one the player most needed. A Combustion Plant is Electrical (so it wants the
        // power map) but is sited on ORE (so it wants the Mineral map), and one of those had to be
        // thrown away. Same for a Farm, which needs fertile ground AND a grid connection, and for wind
        // and solar arrays, which need their own index AND somewhere to plug in.
        //
        // They cannot simply be composited into one texture either: a ground index and the grid are
        // different KINDS of fact and the player reads them together, so each needs its own depth.
        //
        // IT USED TO SIT ABOVE THE PIECES. The argument was that the grid describes which structures it
        // reaches, so hiding it behind those structures answers the question by obscuring it. True, but
        // it bought that read by paying a worse price: a full-strength wash over every building on the
        // map meant you could not see what was ALREADY BUILT, and the first thing a player does with the
        // power map open is look for somewhere to put the next thing. Losing the standing structures is
        // worse than losing the tint on top of them, so the pieces now draw over it — and the grid is
        // half-transparent (see PowerOverlayAlpha), which is what lets the ground index below it and the
        // buildings above it both stay readable through the wash.
        // ============================================================================================
        // The city limits (RefreshRangeOverlay): a light-grey wash with a pulsing dark-blue edge, under the
        // power grid and the pieces. Up on its own whenever the Build tab is.
        var rgGO = UIFactory.NewUI(mapRT, "RangeOverlay");
        rangeOverlayImage = rgGO.AddComponent<RawImage>();
        UIFactory.Stretch(rangeOverlayImage.rectTransform);
        rangeOverlayImage.raycastTarget = false;
        rgGO.SetActive(false);

        rangeEdgeImage = RangeOutlineGraphic.Create(mapRT, "RangeEdge");
        UIFactory.Stretch(rangeEdgeImage.rectTransform);
        rangeEdgeImage.gameObject.SetActive(false);

        var pwGO = UIFactory.NewUI(mapRT, "PowerOverlay");
        powerOverlayImage = pwGO.AddComponent<RawImage>();
        UIFactory.Stretch(powerOverlayImage.rectTransform);
        powerOverlayImage.raycastTarget = false;
        powerOverlayImage.color = new Color(1f, 1f, 1f, PowerOverlayAlpha);
        pwGO.SetActive(false);

        pieceLayer = UIFactory.NewUI(mapRT, "Pieces").GetComponent<RectTransform>();
        UIFactory.Stretch(pieceLayer);
        var plImg = pieceLayer.gameObject.AddComponent<Image>();
        plImg.color = new Color(0, 0, 0, 0); plImg.raycastTarget = false;

        // The wrap mirrors. Built here, immediately after the things they mirror, so the two cannot
        // drift apart structurally. They sit BELOW the markers/ghost in sibling order because those are
        // deliberately not mirrored — a selection ring or the piece riding the cursor belongs to where
        // you are actually pointing, not to a copy of it one world away.
        // ONE mirror (2026-12-09), moved to whichever side the gap is on (SyncWrapMirrors): the visible
        // strip is never wider than one world, so one copy always closes it — and every structure is
        // drawn twice instead of three times.
        BuildWrapMirror(-1);

        // The living surface: building animations, areas of effect and the power-flow view (SurfaceFx).
        // Above the pieces so smoke rises over the roofs; below the hover frame and markers.
        surfaceFx = SurfaceFx.Create(mapRT);
        surfaceFx.Body = () => body;
        surfaceFx.Visible = () => IsOpen;
        surfaceFx.Hover = () => HasHoverCell ? hoverCell : (Vector2Int?)null;
        surfaceFx.Held = () => tab == Tab.Build ? selected : null;
        surfaceFx.HeldRotation = () => rotation;
        surfaceFx.Wraps = () => WrapEnabled;   // effects get twins across the seam, like the mirrors
        surfaceFx.WrapSide = () => wrapSide;   // ...on the side the one mirror is on

        // Resource symbols on the best ground of every index overlay that is up (ResourceMapMarkers): above
        // the overlays, pieces and effects, below the building card, hover frame and markers. Host map only;
        // the wrap mirror does not carry them.
        resourceMarkers = ResourceMapMarkers.Create(mapRT);
        resourceMarkers.Body = () => body;
        resourceMarkers.Visible = () => IsOpen && hostViewport.gameObject.activeInHierarchy;

        // The selected building's card (its grid's count, output and upkeep). A child of the host
        // viewport, not the map, so it is never clipped by the map's own edges and stays on top of it.
        gridPopup = BuildingGridPopup.Create(mapRT);
        gridPopup.Body = () => body;
        gridPopup.Visible = () => IsOpen && hostViewport.gameObject.activeInHierarchy;

        // Which grid everything is on: tags on the map and the clickable grid list (PowerGridBadges).
        gridBadges = PowerGridBadges.Create(mapRT);
        gridBadges.Body = () => body;
        gridBadges.Visible = () => IsOpen && hostViewport.gameObject.activeInHierarchy && PowerOverlayActive;

        // The hover frame: above the pieces (a frame hidden behind the building it is framing is no
        // frame), below the selection so the selected building's gold always wins.
        hoverLayer = UIFactory.NewUI(mapRT, "HoverFrame").GetComponent<RectTransform>();
        UIFactory.Stretch(hoverLayer);
        var hlImg = hoverLayer.gameObject.AddComponent<Image>();
        hlImg.color = new Color(0, 0, 0, 0); hlImg.raycastTarget = false;

        // Above the pieces so the ring/arrow are never hidden behind a structure's own tiles.
        markerLayer = UIFactory.NewUI(mapRT, "Markers").GetComponent<RectTransform>();
        UIFactory.Stretch(markerLayer);
        var mlImg = markerLayer.gameObject.AddComponent<Image>();
        mlImg.color = new Color(0, 0, 0, 0); mlImg.raycastTarget = false;

        // PLACEMENT MODE'S GUIDANCE GRIDS, under the ghost so the footprint being drawn always reads on
        // top of the hints about where it may go next. Its own layer rather than sharing the ghost's,
        // because the two are rebuilt on different triggers: the ghost follows the cursor every frame,
        // while the guidance only moves when a tile is actually painted.
        placementLayer = UIFactory.NewUI(mapRT, "Placement").GetComponent<RectTransform>();
        UIFactory.Stretch(placementLayer);
        var pcImg = placementLayer.gameObject.AddComponent<Image>();
        pcImg.color = new Color(0, 0, 0, 0); pcImg.raycastTarget = false;

        ghostLayer = UIFactory.NewUI(mapRT, "Ghost").GetComponent<RectTransform>();
        UIFactory.Stretch(ghostLayer);
        var glImg = ghostLayer.gameObject.AddComponent<Image>();
        glImg.color = new Color(0, 0, 0, 0); glImg.raycastTarget = false;

        // The per-tile yield icons and the size counter. ABOVE the ghost: they are text over the very
        // footprint the ghost is filling, and a number the building draws over is not a readout.
        placementHud = UIFactory.NewUI(mapRT, "PlacementHUD").GetComponent<RectTransform>();
        UIFactory.Stretch(placementHud);
        var phImg = placementHud.gameObject.AddComponent<Image>();
        phImg.color = new Color(0, 0, 0, 0); phImg.raycastTarget = false;

        // Topmost overlay layer: the tectonics push arrows, so they sit above the fault-line wash.
        plateArrowLayer = UIFactory.NewUI(mapRT, "PlateArrows").GetComponent<RectTransform>();
        UIFactory.Stretch(plateArrowLayer);
        var palImg = plateArrowLayer.gameObject.AddComponent<Image>();
        palImg.color = new Color(0, 0, 0, 0); palImg.raycastTarget = false;

        // The map itself is the click/hover target for placement.
        var probe = mapGO.AddComponent<SurfaceGridProbe>();
        probe.Init(this, mapRT);

        // The planet pane's border and corner controls, over the map in its own frame. Built once; they
        // ask for `body` when used, since this pane shows whichever world the window is on.
        hostChrome = BuildPaneChrome(hostViewport, () => body);
        // The survey progress strip, top-left of the pane, visible from every tab (SurveyProgressUI).
        SurveyPaneStrip.Attach(hostViewport, () => body);

        // The moon panes live in this full-area container, a sibling of the host viewport that stretches the
        // whole map area. It carries no mask of its own — each moon FRAME has its own RectMask2D — and each
        // frame is positioned into its own grid cell (disjoint from the host's), so the panes never overlap.
        moonLayer = UIFactory.NewUI(gridHolder, "MoonLayer").GetComponent<RectTransform>();
        UIFactory.Stretch(moonLayer);

        BuildViewFormatButton();

        // The map tab strip is anchored inside the area's TOP-LEFT corner and stacks vertically: the planet
        // tab (bigger) first, then a tab per moon closest-first. Rebuilt per world in SetupMapTabs.
        moonTabStrip = UIFactory.NewUI(gridHolder, "MoonTabs").GetComponent<RectTransform>();
        moonTabStrip.anchorMin = new Vector2(0, 1); moonTabStrip.anchorMax = new Vector2(0, 1);
        moonTabStrip.pivot = new Vector2(0, 1);
        moonTabStrip.anchoredPosition = new Vector2(6f, -6f);
        moonTabStrip.sizeDelta = new Vector2(PlanetTabSize, 0);   // wide enough for the bigger planet tab
        var mth = moonTabStrip.gameObject.AddComponent<VerticalLayoutGroup>();
        mth.spacing = 7; mth.childControlWidth = true; mth.childControlHeight = true;
        mth.childForceExpandWidth = false; mth.childForceExpandHeight = false; mth.childAlignment = TextAnchor.UpperLeft;
        var mtf = moonTabStrip.gameObject.AddComponent<ContentSizeFitter>();
        mtf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        // Side panel: the selected tab's controls — the far-right 1/4 of the window (Raptok's layout).
        // Anchored across [MapFraction .. 1] so it's exactly the quarter the map doesn't use and scales
        // with the window, rather than a fixed pixel width.
        var sideHolder = UIFactory.NewUI(content, "SideHolder").GetComponent<RectTransform>();
        sideHolder.anchorMin = new Vector2(MapFraction, 0); sideHolder.anchorMax = new Vector2(1, 1);
        sideHolder.pivot = new Vector2(0.5f, 0.5f);
        sideHolder.offsetMin = new Vector2(0f, 8f);     // full-height control column (the docked hover panel sits under the MAP — a separate column)
        // Top-aligned with the map now that the tab strip has moved to the bottom of the map column. The
        // old -32 kept this level with a map that started 32px down; both start at the content top today,
        // so the panel and the map read as one row rather than one sitting proud of the other.
        sideHolder.offsetMax = new Vector2(0f, 0f);
        UIFactory.ScrollView(sideHolder, out sidePanel);

        // A thin status line at the very bottom of the map column — build hints, the power balance, the
        // survey readout. Tile hover info itself no longer lives here: it's a small floating tooltip that
        // follows the cursor over the map (see PollHover), so the map gets nearly all of this space back.
        statusText = UIFactory.Text(content, "", UITheme.SmallSize, UITheme.SubText, TextAlignmentOptions.TopLeft);
        var srt = statusText.rectTransform;
        srt.anchorMin = new Vector2(0, 0); srt.anchorMax = new Vector2(MapFraction, 0);
        srt.pivot = new Vector2(0.5f, 0); srt.sizeDelta = new Vector2(-PanelGap, StatusHeight);
        srt.anchoredPosition = new Vector2(-PanelGap * 0.5f, 2f);

        // SHRINK THE FONT RATHER THAN CLIP THE TEXT. The three reserved lines cover every ordinary
        // state; the Survey tab at its very fullest — a long index description, the grid legend, the
        // balance and a hovered tile — can still want a fourth, and on a window narrowed by its resize
        // grip, a fifth. Auto sizing gives those states a slightly smaller line instead of a missing
        // one. The floor is 9pt: below that it stops being readable, and a state that needs less than
        // 9pt is a state whose text should be shortened rather than squeezed.
        statusText.enableAutoSizing = true;
        statusText.fontSizeMin = 9f;
        statusText.fontSizeMax = UITheme.SmallSize;

        PlanetUI.OnBodySelected += OnBodySelected;
        PlanetUI.OnClosed += HideOnDeselect;
        // EVERY way this window goes away — the X (a bare SetActive(false) that only reaches CloseAll when a
        // world is SELECTED, which it is not when the tutorial banner or a toast opened the window), the
        // HUD's Surface toggle, a click-away, a lost body — now ends the build session with it (2026-12-09,
        // the tutorial soft-lock). See ResetOnHide.
        root.AddComponent<OnHideHook>().onHidden = ResetOnHide;

        // The title-bar 'X' bakes in a bare root.SetActive(false). Now that this window IS the planet
        // selection, closing it should also clear the selection — otherwise the camera stays locked on a
        // world whose window is gone and the labels linger until the next empty-space click. Route the X
        // through CloseAll so it's symmetric with click-away; the factory's own hide still fires too,
        // which is harmless.
        var closeBtn = root.transform.Find("TitleBar")?.GetComponentInChildren<Button>();
        if (closeBtn != null)
        {
            closeBtn.onClick.AddListener(() => { if (PlanetUI.Selected != null) PlanetUI.Instance?.CloseAll(); });
            closeBtn.onClick.AddListener(() => MapHoverPanel.Instance.Hide());
        }

        root.SetActive(false);
    }

    void OnDestroy()
    {
        PlanetUI.OnBodySelected -= OnBodySelected;
        PlanetUI.OnClosed -= HideOnDeselect;
        ClearMoonPanes();
        foreach (var tx in moonTabThumbTextures) if (tx != null) Destroy(tx);
        moonTabThumbTextures.Clear();
        // Both overlay textures are ours alone — nothing else references them, so nothing else frees them.
        if (overlayTex != null) Destroy(overlayTex);
        if (powerTex != null) Destroy(powerTex);
        if (rangeTex != null) Destroy(rangeTex);
        if (markerGlowTex != null) Destroy(markerGlowTex);
        if (supportTex != null) Destroy(supportTex);              // PlanetViewSupportOverlay.cs
        if (supportGhostTex != null) Destroy(supportGhostTex);
        if (MapHoverPanel.Instance != null) MapHoverPanel.Instance.Hide();
        BuildPlacement.Cancel();   // static state must not outlive the window that drives it
        BuildDemolition.Cancel();
    }

    // A single selection no longer throws the full-screen viewer open — that clutters the map. It just
    // remembers the world, and repaints only if the viewer already happens to be open. The viewer is now
    // opened deliberately: a double-click on the world (PlanetClick) or the compact panel's "Open
    // Planetary View" button.
    void OnBodySelected(CelestialBody b)
    {
        body = b;
        if (b != null && root != null && root.activeSelf) ShowFor(b);
    }

    // Clearing the selection (click-away, Esc-driven CloseAll) closes the window with it, so the
    // full-screen view doesn't stay up over a deselected world.
    void HideOnDeselect()
    {
        if (root != null) root.SetActive(false);
        MapHoverPanel.Instance.Hide();
        // The window is the only way out of Placement Mode, so closing it has to end the session — a
        // session left open would keep answering IsFor() for a window nobody can see. Same for the
        // demolition selection, which would otherwise still be armed the next time the window opened.
        BuildPlacement.Cancel();
        BuildDemolition.Cancel();
    }

    /// The window was hidden, by whatever path. Drop everything that belongs to a session on the map: the
    /// held piece, a pending confirm, the drawing/paint/pan gestures, the placement and demolition sessions,
    /// the ghost, the hover readouts and any UI focus. Several hide paths used to skip this (see the hook in
    /// Build), leaving a held structure, a live gesture and focused UI behind a window nobody could see —
    /// which is how leaving the surface mid-way through a tutorial build step stranded the controls.
    /// Re-opening the world (the tutorial banner's Open button) starts clean and resumes the step.
    void ResetOnHide()
    {
        selected = null; rotation = 0;
        CancelPlace();
        BuildPlacement.Cancel();
        BuildDemolition.Cancel();
        EndDraw();
        panning = false;
        paintTool = null; painting = false;
        fixedPainting = false; demolishing = false; strokeCells.Clear();
        if (ghostLayer != null) ClearGhost();
        lastSig = null;
        if (TooltipManager.Instance != null) TooltipManager.Instance.Hide();
        if (MapHoverPanel.Instance != null) MapHoverPanel.Instance.Hide();
        if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
    }

    public void ShowFor(CelestialBody b) => ShowFor(b, null);

    /// Open on a world, optionally landing on a specific tab. `openOn` is honoured only if that tab is
    /// actually available for this world — asking for Build on an unsettled rock lands on Info, which is
    /// the tab that can explain why.
    public void ShowFor(CelestialBody b, Tab? openOn)
    {
        // THE SURFACE VIEW IS THE GLOBE NOW (2026-12-17, docs/sphere-surface-spec.md §9). Every "open the
        // planet view" path lands the camera on the world instead and opens the left-docked tools on the
        // asked-for tab. This window remains as the "Classic panel" (SurfaceToolsUI) for what has not
        // been carried over yet, and behind the legacy switch.
        if (SurfaceToolsUI.RedirectToGlobe(b, openOn)) return;
        body = b;
        selected = null; rotation = 0;
        // The cursor has not moved, but the map under it has been replaced. A cell remembered from the
        // last world is either out of bounds on this one — the readouts index tiles[x, y] directly — or,
        // worse, in bounds and quietly describing the wrong ground until the mouse next moves.
        hoverCell = new Vector2Int(-1, -1);
        hoverValid = false;
        showPowerOverlay = false;   // a fresh world opens on the plain map, not the last world's power view
        CancelPlace();          // a confirm from the last world means nothing on this one
        // ...and neither does a half-drawn footprint. The session holds cells in the OLD world's grid
        // coordinates, so carrying it over would draw a shape on this world at cells that mean nothing
        // here — and Confirm would then try to build it.
        BuildPlacement.Cancel();
        BuildDemolition.Cancel();   // ...and neither does a selection of the last world's tiles
        lastSig = null;

        // The tab you were on may not exist for THIS world — Build on your capital, then click a
        // barren rock, and Build has to give way to something readable rather than showing an empty
        // build list on a world nobody lives on.
        if (openOn.HasValue && TabAvailable(openOn.Value, out _)) tab = openOn.Value;
        else if (!TabAvailable(tab, out _)) tab = Tab.Overview;

        // A COLONY SHIP WAITING FOR A LANDING SITE OPENS WITH ITSELF ALREADY IN HAND.
        //
        // The whole point of the flow is "here is your world, put the ship somewhere" — making the player
        // find the Build tab and hunt for a building they cannot normally select would turn the one
        // decision into a scavenger hunt. Set AFTER the tab resolution above so it cannot be undone by it.
        if (ColonyLanding.AwaitingOn(b))
        {
            tab = Tab.Build;
            selected = SurfaceBuildingType.ColonyShipBase;
            rotation = 0;
            // On the tab whose card can pick it back up if it is put down (PlaceableFromTray).
            buildCategory = SurfaceBuildingCategory.Civil;
        }
        // The new game's founding capitol does NOT open in hand (2026-10-09): the Build tab opens on the
        // Civil category, where the capitol waits with its "!" marker, and the player picks it up.
        else if (HomeworldOnboarding.AwaitingCapitol(b))
        {
            tab = Tab.Build;
            buildCategory = SurfaceBuildingCategory.Civil;
        }
        // A DIFFERENT world opens fitted — whole and centred — because the zoom of the last planet you
        // looked at means nothing on this one. The SAME world re-opened keeps the views you left it with.
        ResetViewsFor(b);
        root.SetActive(true);

        // Always open centred AND re-sized to fill the current screen. The canvas rect isn't known at
        // bootstrap, so the size is re-measured here where it's real. If you dragged it into a corner
        // last time, that was for last time — a window that opens off where you left it is one you have
        // to go find.
        var rrt = root.GetComponent<RectTransform>();
        rrt.sizeDelta = WindowSize(root.transform);
        rrt.anchoredPosition = Vector2.zero;
        // Guarantee it actually fits the canvas. WindowSize can fall back to the 1920x1080 reference before
        // the canvas rect is measurable (or exceed a smaller canvas), and WindowFit only re-clamps on a
        // canvas SIZE CHANGE — which setting sizeDelta here isn't — so it would otherwise leave the window
        // hanging off the edge (the UISanity "off-canvas" warning). Fit() shrinks it to the canvas and
        // nudges it fully on-screen right now.
        // Not `?.` — that tests the C# reference and cannot see a WindowFit whose native half has been
        // destroyed, which is exactly what a closed-and-reopened window carries. See
        // tools/check-unity-null.mjs.
        var rootFit = root.GetComponent<WindowFit>();
        if (rootFit != null) rootFit.Fit();
        rrt.SetAsLastSibling();
        RefreshMapTexture();

        // Rebuild the tab strip for THIS world (planet + moons), close any panes left open from the last
        // one, and open the planet's own map by default.
        SetupMapTabs();
    }

    /// Is the full-screen viewer currently open? Used by the compact selection panel to get out of the
    /// way while the full view is up.
    public bool IsOpen => root != null && root.activeSelf;

    public void Toggle()
    {
        bool show = !root.activeSelf;
        if (show)
        {
            if (body == null) body = PlanetUI.Selected;
            if (body == null) return;
            ShowFor(body);
            return;
        }
        root.SetActive(false);
        MapHoverPanel.Instance.Hide();
    }

    /// Re-draw this window if it happens to be showing `b`, after something ELSE changed that world.
    ///
    /// The three callers all own their change and have already made it: terraforming and the terrain
    /// editor have regenerated the surface and dropped the derived caches themselves, and a finished
    /// research task has rewritten a site in place. So this only REPAINTS. It deliberately regenerates
    /// nothing — a window that re-derived a world every time someone asked it to redraw would be doing
    /// the caller's job with the caller's data, and would sometimes reach a different answer.
    ///
    /// The `body != b` test is what makes this safe to call from a tick: terraforming fires it every
    /// time a world gains 1.5 habitability, and the window is nearly always closed or looking at
    /// somewhere else, so the common case costs one reference compare.
    ///
    /// (This is the counterpart of DetailedSurfaceWindow.RefreshIfShowing, which these callers used to
    /// reach. When that window was retired into this one's Sites and Terrain tabs, the calls were
    /// repointed here but the method never came with them.)
    public void RefreshIfShowing(CelestialBody b)
    {
        if (root == null || !root.activeSelf) return;
        if (b == null || body != b) return;

        RefreshMapTexture();   // terraforming can remodel a world outright, not just retint it

        // ...and that is a change none of the cached drawings' keys can see: a building can end up
        // standing in water (its art tints), and every index field can move. Drop them all.
        ClearPieceGroups();
        indexOverlayKey = 0;

        // Force the side panel, the structures and the overlay to re-read on the next Update. Going
        // through the signature rather than calling Rebuild() straight away keeps ONE rebuild path, so
        // this can't drift from the one everything else uses — and it collapses naturally if several
        // things ask on the same frame.
        lastSig = null;
    }

    void RefreshMapTexture()
    {
        if (body == null) return;

        // One CELL per build cell, read straight off the grid — so a 1x1 structure covers exactly one
        // terrain cell. The grid is now as fine as the detail render (see MapMetrics.Subdiv), so this
        // is the detailed map AND the build grid at once, rather than two maps six times apart.
        //
        // Textured rather than flat: each cell is filled with its biome's grain instead of one flat
        // texel. That changes the texture's RESOLUTION, not the grid — the one-to-one rule is intact,
        // this window's zoom and hit-testing work in cells and never touch texel counts, and the
        // renderer falls back to the flat build on any world too big to afford the extra texels.
        //
        // Rebuilt on every open rather than cached by body id, because terraforming can remodel a
        // world's terrain outright and a cache keyed only on identity would show the planet it used
        // to be.
        if (mapTex != null) Destroy(mapTex);
        // With its build state kept, so a terraform step can repaint just the cells it changed
        // (OnTerrainStep) instead of rebuilding the whole texture.
        mapTex = SurfaceTextureRenderer.BuildGridTextured(body, SurfaceTextureRenderer.MapTexelBudget, mapTexState);
        mapImage.texture = mapTex;
        titleText.text = $"Planet View — {body.name}";
        ApplyMapSize();
    }

    // The map texture this window owns. Terrain comes out of the renderer at full vibrance — no tone
    // pass, here or there.
    Texture2D mapTex;
    readonly SurfaceTextureRenderer.TexturedMapState mapTexState = new SurfaceTextureRenderer.TexturedMapState();

    // ============================================================================================
    // TERRAFORM STEPS — the dirty list, not the whole window (2026-12-10)
    //
    // A terraform step used to land here as RefreshIfShowing: the whole map texture rebuilt (up to 2M
    // texels and a fresh mip chain), every building drawing destroyed and redrawn, the index overlay
    // repainted and the side panel torn down and rebuilt — every second, for the world on screen.
    //
    // Now a step hands over the cells it changed (TerraformRepaint -> OnTerrainStep), and:
    //   * the MAP repaints those cells only (SurfaceTextureRenderer.RepaintGridTextured), once a frame
    //     however many steps arrived;
    //   * the BUILDING drawings are dropped only if a changed cell lies under a structure or a queued
    //     job — the one thing their keys cannot see (a building now standing in water tints);
    //   * the OVERLAY and the SIDE PANEL re-read at most every TerrainRebuildInterval seconds. The index
    //     overlay cannot be patched cell by cell and stay true: every index reads the world's moisture
    //     and temperature fields and is consolidated against the WHOLE world's distribution, both of
    //     which move with every step. So it is repainted whole, just not every second.
    // ============================================================================================
    const float TerrainRebuildInterval = 2f;
    readonly List<int> terrainPending = new List<int>();
    readonly HashSet<int> terrainFootprint = new HashSet<int>();
    bool terrainMapDirty, terrainMapAll, terrainPanelDue, terrainTouchedPieces;
    float nextTerrainRebuild;

    /// One terraform step changed these cells of `b` in place (see TerraformVisuals.Advance).
    public void OnTerrainStep(CelestialBody b, PlanetTerrainGenerator.TerrainDelta d)
    {
        if (root == null || !root.activeSelf) return;   // closed: the next open builds the map fresh
        if (b == null || body != b || d == null) return;

        terrainPanelDue = true;
        if (d.full) { terrainMapDirty = true; terrainMapAll = true; terrainTouchedPieces = true; return; }
        if (d.cells.Count == 0) return;
        terrainMapDirty = true;
        terrainPending.AddRange(d.cells);
        if (!terrainTouchedPieces && TouchesStructures(d.cells)) terrainTouchedPieces = true;
    }

    // Does any changed cell lie under a standing structure or a queued job's ghost?
    bool TouchesStructures(List<int> cells)
    {
        if (body?.surface == null) return true;
        int w = body.surface.width;
        terrainFootprint.Clear();
        foreach (var p in SurfaceBuildManager.On(body))
        {
            if (p == null) continue;
            foreach (var c in SurfaceBuildingDatabase.Footprint(p)) terrainFootprint.Add(c.y * w + c.x);
        }
        var queued = SurfaceBuildQueue.Peek(body);
        if (queued != null)
            foreach (var job in queued)
                if (job?.cells != null)
                    foreach (var c in job.cells) terrainFootprint.Add(c.y * w + c.x);
        if (terrainFootprint.Count == 0) return false;
        for (int i = 0; i < cells.Count; i++)
            if (terrainFootprint.Contains(cells[i])) return true;
        return false;
    }

    // Called from Update: apply whatever terraform steps arrived since the last frame.
    void TickTerrainSteps()
    {
        if (terrainMapDirty)
        {
            bool patched = !terrainMapAll &&
                           SurfaceTextureRenderer.RepaintGridTextured(body, mapTex, mapTexState, terrainPending, true);
            if (!patched) RefreshMapTexture();
            terrainPending.Clear();
            terrainMapDirty = false;
            terrainMapAll = false;
        }

        if (terrainPanelDue && Time.unscaledTime >= nextTerrainRebuild)
        {
            nextTerrainRebuild = Time.unscaledTime + TerrainRebuildInterval;
            terrainPanelDue = false;
            if (terrainTouchedPieces) { ClearPieceGroups(); terrainTouchedPieces = false; }
            indexOverlayKey = 0;
            // One rebuild path, as RefreshIfShowing does it: through the signature.
            lastSig = null;
        }
    }

    // ============================================================================================
    // PANE VIEWS — ONE zoom/pan model for every map pane, the planet's and each moon's (2026-10-11)
    //
    // "They start at random zoom levels, and the little viewing screens change size and do weird things
    // when zooming." Every one of those came from the old model, which stored each pane's zoom as an
    // ABSOLUTE px-per-cell and its pan as an absolute pixel offset, then CLAMPED both against whatever
    // rect the pane had at the moment:
    //
    //   * ShowFor zeroed tilePx and RefreshMapTexture resolved it at once against hostViewport's rect as
    //     the LAST world's layout had left it (or a zero rect on a first open, which fell back to 4 px).
    //     LayoutPanes then re-fitted the real frame — but tilePx was no longer 0, so it was merely
    //     clamped. A world opened at whatever zoom the previous layout's shape implied.
    //   * Every reflow (a moon opened or closed, the View format cycled, the window resized) kept the old
    //     absolute px and clamped it into the new frame's range, so a pane's zoom drifted every time a
    //     DIFFERENT pane changed.
    //   * The default view was COVER (fill the frame, crop the long axis), so what a pane showed on open
    //     depended on the frame's aspect — and the readout said 137% or 212% at "default".
    //   * Zooming out below cover letterboxed the map inside a frame that had no backing of its own, so
    //     the visible edge of the pane was the map's edge: the "screen" itself appeared to shrink.
    //   * The x pan snapped from wrapped to centred the instant the map got narrower than its frame.
    //
    // Now a view is RELATIVE: `zoom` is a multiple of the pane's FIT (1 = the whole world, centred) and
    // `centre` is the map point (uv) at the middle of the frame. Neither depends on the frame's size, so
    // nothing is ever resolved against a stale or unlaid-out rect, and a reflow keeps exactly what you
    // were looking at. px-per-cell and the pixel offset are DERIVED from them in ApplyView — for the
    // planet into `tilePx` / `mapPan`, which the placement code reads.
    // ============================================================================================

    // Zoomed IN = about MaxVisibleTiles cells fill the pane, so the closest view shows the same amount of
    // ground on every world — but never less than MinZoomRange x past fit, or a tiny moon in a small pane
    // could not be zoomed at all.
    const int MaxVisibleTiles = 200;
    const float MinZoomRange = 4f;
    /// How much one button press, key press or wheel notch changes the zoom.
    const float ZoomStep = 1.5f;
    /// How quickly the drawn zoom catches the requested one (per second). ~0.15s to settle.
    const float ZoomEase = 20f;

    sealed class PaneView
    {
        public float zoom = 1f;                              // requested zoom, a multiple of fit (1 = whole world)
        public float shown = 1f;                             // drawn zoom; eases toward `zoom`
        public Vector2 centre = new Vector2(0.5f, 0.5f);     // the map point (uv) at the frame's centre
        public Vector2 anchor;                               // frame-centre-relative point the zoom pins
    }

    // One per world shown in a pane, kept for the session while the window stays on the same host world —
    // close a moon's tab and reopen it and it comes back as you left it. Cleared when the window moves to
    // a different world (ResetViewsFor), which therefore always opens fitted.
    readonly Dictionary<CelestialBody, PaneView> views = new Dictionary<CelestialBody, PaneView>();
    CelestialBody viewsFor;

    float tilePx;                  // the planet pane's px per cell — DERIVED by ApplyView(body)
    Vector2 mapPan;                // the planet map's offset in its frame — DERIVED by ApplyView(body)
    RectTransform mapClip;         // the host map's porthole clip (NewMapClip)
    int wrapCopy;                  // which copy of the world the real map is drawn as: -1, 0 or +1 widths
    int wrapSide = 1;              // which side the single wrap mirror sits on: -1 west, +1 east
    Vector2 lastViewportSize;      // re-tile when the window is laid out or resized

    // The scroll arrows' press-and-hold: which pane, which way.
    CelestialBody scrollHoldPane;

    PaneView ViewOf(CelestialBody b)
    {
        if (!views.TryGetValue(b, out var v) || v == null) views[b] = v = new PaneView();
        return v;
    }

    void ResetViewsFor(CelestialBody b)
    {
        if (b == viewsFor) return;      // the same world re-opened keeps its views
        views.Clear();
        viewsFor = b;
    }

    /// The fixed frame a world's map is shown in, or null if it has no pane.
    RectTransform FrameOf(CelestialBody b)
    {
        if (b == null) return null;
        if (b == body) return hostViewport;
        return moonFrame.TryGetValue(b, out var f) ? f : null;
    }

    /// The map image inside that frame — its size is the zoom, its position the pan.
    RectTransform ContentOf(CelestialBody b)
    {
        if (b == null) return null;
        if (b == body) return mapRT;
        return moonImg.TryGetValue(b, out var img) && img != null ? img.rectTransform : null;
    }

    /// Open AND on screen: a maximised pane hides the others without closing them.
    bool PaneShown(CelestialBody b)
        => b != null && openMaps.Contains(b) && (maximised == null || maximised == b);

    bool HostShown => PaneShown(body);

    int ShownPaneCount()
    {
        int n = 0;
        foreach (var b in openMaps) if (PaneShown(b)) n++;
        return n;
    }

    /// The pane under a screen point, if any.
    CelestialBody PaneAt(Vector2 screen)
    {
        foreach (var b in openMaps)
        {
            if (!PaneShown(b)) continue;
            var f = FrameOf(b);
            if (f != null && f.gameObject.activeInHierarchy
                && RectTransformUtility.RectangleContainsScreenPoint(f, screen, null)) return b;
        }
        return null;
    }

    /// The active pane: the one last clicked, scrolled or used (if still on screen), else the planet's,
    /// else the first one showing.
    CelestialBody FocusPane
    {
        get
        {
            if (PaneShown(activePane)) return activePane;
            if (HostShown) return body;
            foreach (var b in openMaps) if (PaneShown(b)) return b;
            return null;
        }
    }

    /// What the keyboard acts on: the pane under the cursor, else the active one.
    CelestialBody KeyPane => PaneAt(Input.mousePosition) ?? FocusPane;

    void Activate(CelestialBody b)
    {
        if (b == null || activePane == b) return;
        activePane = b;
        RefreshPaneChrome();
    }

    // ---- The limits, in px per cell, for a world in a frame ----

    /// The whole world fits the frame (letterboxed on the proportionally shorter axis). Zoom 1.
    static float FitPx(Rect fr, CelestialBody b)
    {
        if (b?.surface == null || fr.width < 1f || fr.height < 1f) return 0f;
        return Mathf.Min(fr.width / b.surface.width, fr.height / b.surface.height);
    }

    /// The world exactly fills the frame, cropping the longer axis.
    static float CoverPx(Rect fr, CelestialBody b)
    {
        if (b?.surface == null || fr.width < 1f || fr.height < 1f) return 0f;
        return Mathf.Max(fr.width / b.surface.width, fr.height / b.surface.height);
    }

    /// The closest zoom: ~MaxVisibleTiles cells in view (area / px^2 = tiles), but always at least as
    /// close as cover and MinZoomRange x past fit.
    static float MaxPx(Rect fr, CelestialBody b)
    {
        float ceil = Mathf.Sqrt(Mathf.Max(1f, fr.width * fr.height) / MaxVisibleTiles);
        return Mathf.Max(CoverPx(fr, b), ceil, FitPx(fr, b) * MinZoomRange);
    }

    /// Whole pixels per cell once zoomed in past fit, so cell edges, building quads and the grid land on
    /// the same pixel columns at every step instead of shimmering between them. AT fit the exact value is
    /// kept, so the world meets the frame edge to edge. Never below fit, never above the cap.
    static float SnapPx(float raw, float fit, float max)
    {
        if (raw <= fit * 1.0001f || raw < 3f) return raw;
        float s = Mathf.Round(raw);
        if (s > max) s = Mathf.Floor(max);
        return s < fit ? raw : s;
    }

    /// Resolve a pane's view into its map's size and position. The ONE place either is written, for the
    /// planet and every moon. Safe to call at any time: until the frame has a real rect it does nothing,
    /// and because the view is relative there is nothing to resolve wrongly in the meantime.
    void ApplyView(CelestialBody b)
    {
        var frame = FrameOf(b);
        var content = ContentOf(b);
        if (b?.surface == null || frame == null || content == null) return;
        Rect fr = frame.rect;
        if (fr.width < 8f || fr.height < 8f) return;

        var v = ViewOf(b);
        float fit = FitPx(fr, b);
        float max = MaxPx(fr, b);
        float maxZoom = Mathf.Max(1f, max / fit);
        v.zoom = Mathf.Clamp(v.zoom, 1f, maxZoom);
        v.shown = Mathf.Clamp(v.shown, 1f, maxZoom);

        float px = SnapPx(fit * v.shown, fit, max);
        var size = new Vector2(b.surface.width * px, b.surface.height * px);
        content.sizeDelta = size;
        ClampCentre(v, fr, size, b.surface.width, b.surface.height);

        // Whole-pixel offsets, for the same reason as SnapPx: a map parked on a half pixel smears.
        var pos = new Vector2(Mathf.Round((0.5f - v.centre.x) * size.x), Mathf.Round((0.5f - v.centre.y) * size.y));
        // The host map is drawn as whichever copy of the world the cursor is over (HostCopyFor), so the
        // hover frame, ghost, markers and every other unmirrored layer are always under the pointer.
        if (b == body) pos.x += HostCopyFor(pos.x, size.x) * size.x;
        content.anchoredPosition = pos;
        SetPorthole(content, fr, size);

        if (b == body) { tilePx = px; mapPan = pos; SyncWrapMirrors(); }
        else if (moonImg.TryGetValue(b, out var img) && img != null) SyncMoonMirrors(img, fr, b);
        RefreshPaneLabel(b);
    }

    /// Keep the frame covered by map wherever the map is big enough to cover it, and centred where not.
    ///
    /// LATITUDE clamps: the poles are real edges. LONGITUDE wraps once the map is at least as wide as its
    /// frame (the wrap mirrors fill the seam) — but how far the view may sit off the world's centre grows
    /// smoothly from nothing at that width to the full wrap one doubling later. That is what lets
    /// zooming out land exactly on the centred, whole-world fit without the jump the old clamp made the
    /// instant the map got narrower than the frame and the wrapped pan snapped back to the middle.
    static void ClampCentre(PaneView v, Rect fr, Vector2 size, int cellsWide, int cellsHigh)
    {
        float cx = v.centre.x, cy = v.centre.y;

        // 2026-12-09: longitude wraps at EVERY zoom. A map narrower than its frame is cropped to one
        // world wide (SetPorthole), so it spins in place rather than showing a second copy beside itself.
        // (The old ramp, which only freed the pan once the map was twice its frame's width, read as a wall.)
        // CUBE-SPHERE (2026-12-18): the atlas of six faces does not wrap east-west, so x clamps exactly
        // like y: centred while the map fits, otherwise held so the frame stays covered.
        if (SphereGrid.IsCube(cellsWide, cellsHigh))
        {
            if (size.x <= fr.width + 0.5f) cx = 0.5f;
            else
            {
                float halfX = fr.width * 0.5f / size.x;
                cx = Mathf.Clamp(cx, halfX, 1f - halfX);
            }
        }
        else if (PaneWrapEnabled(fr, size)) cx = Mathf.Repeat(cx, 1f);
        else cx = 0.5f;

        if (size.y <= fr.height + 0.5f) cy = 0.5f;
        else
        {
            float half = fr.height * 0.5f / size.y;
            cy = Mathf.Clamp(cy, half, 1f - half);
        }
        v.centre = new Vector2(cx, cy);
    }

    /// Ask a pane to zoom by `factor`, pinned at a screen point (the cursor) or, with none, the frame's
    /// centre. The request is the target; TickPaneViews eases the drawn zoom to it.
    void ZoomPane(CelestialBody b, float factor, Vector2? screenAnchor)
    {
        var frame = FrameOf(b);
        if (b?.surface == null || frame == null || !PaneShown(b)) return;
        Rect fr = frame.rect;
        float fit = FitPx(fr, b);
        if (fit <= 0f) return;

        var v = ViewOf(b);
        float target = Mathf.Clamp(v.zoom * factor, 1f, Mathf.Max(1f, MaxPx(fr, b) / fit));
        if (Mathf.Approximately(target, v.zoom)) return;

        v.anchor = Vector2.zero;
        if (screenAnchor.HasValue && RectTransformUtility.ScreenPointToLocalPointInRectangle(
                frame, screenAnchor.Value, null, out Vector2 lp))
            v.anchor = lp - fr.center;   // relative to the frame's centre, whatever its pivot
        v.zoom = target;
    }

    /// Ease every shown pane's drawn zoom toward its target, keeping the map point under its anchor still.
    void TickPaneViews()
    {
        float k = 1f - Mathf.Exp(-ZoomEase * Time.unscaledDeltaTime);
        foreach (var b in openMaps)
        {
            if (!PaneShown(b) || !views.TryGetValue(b, out var v) || v == null) continue;
            if (Mathf.Approximately(v.shown, v.zoom)) continue;
            var frame = FrameOf(b);
            var content = ContentOf(b);
            if (frame == null || content == null || b.surface == null) continue;

            Rect fr = frame.rect;
            float fit = FitPx(fr, b);
            if (fit <= 0f) continue;
            float max = MaxPx(fr, b);

            float next = Mathf.Abs(v.zoom - v.shown) < 0.003f * v.zoom ? v.zoom : Mathf.Lerp(v.shown, v.zoom, k);
            Vector2 oldSize = content.sizeDelta;
            float newPx = SnapPx(fit * Mathf.Clamp(next, 1f, Mathf.Max(1f, max / fit)), fit, max);
            Vector2 newSize = new Vector2(b.surface.width * newPx, b.surface.height * newPx);
            if (oldSize.x > 0.5f && oldSize.y > 0.5f)
            {
                // uv under the anchor = centre + anchor / size; hold it fixed across the size change.
                Vector2 uv = v.centre + new Vector2(v.anchor.x / oldSize.x, v.anchor.y / oldSize.y);
                v.centre = uv - new Vector2(v.anchor.x / newSize.x, v.anchor.y / newSize.y);
            }
            v.shown = next;

            float before = tilePx;
            ApplyView(b);
            // Pieces and the ghost ride the map's normalised space for free; the selection ring is sized
            // in pixels, so it is redrawn whenever the planet's scale actually changed.
            if (b == body && !Mathf.Approximately(before, tilePx)) DrawSelectionMarker();
        }
    }

    /// Back to the whole world, centred.
    void FitPane(CelestialBody b)
    {
        if (b == null) return;
        var v = ViewOf(b);
        v.zoom = v.shown = 1f;
        v.centre = new Vector2(0.5f, 0.5f);
        ApplyView(b);
        if (b == body) DrawSelectionMarker();
    }

    /// Move a pane's VIEW by `viewDelta` frame pixels (positive x looks further east, positive y further
    /// north) — the map itself slides the opposite way.
    void ScrollPane(CelestialBody b, Vector2 viewDelta)
    {
        var content = ContentOf(b);
        if (b?.surface == null || content == null || !PaneShown(b)) return;
        Vector2 size = content.sizeDelta;
        if (size.x < 1f || size.y < 1f) return;
        var v = ViewOf(b);
        v.centre += new Vector2(viewDelta.x / size.x, viewDelta.y / size.y);
        ApplyView(b);
    }

    /// Kept for callers outside the panes: zoom the ACTIVE pane about its centre.
    public void ZoomBy(float factor) => ZoomPane(FocusPane, factor, null);

    // ---- Keyboard ----
    //
    // + / - zoom the pane under the cursor (else the active one), pinned at the cursor when it is over
    // that pane. Home or F fits it. A/D and the arrows scroll east-west, W/S north-south. None of it
    // while a text field has focus or a modal is up — renaming a world must not drive the map.
    void TickScrollHold()
    {
        bool modal = (EscapeMenu.Instance != null && EscapeMenu.Instance.IsOpen) || NamePrompt.IsOpen
                     || HomeworldOnboardingUI.DialogOpen;
        bool keys = !modal && !UIFactory.IsTypingInField();

        if (keys)
        {
            bool zin = Input.GetKeyDown(KeyCode.Equals) || Input.GetKeyDown(KeyCode.Plus) || Input.GetKeyDown(KeyCode.KeypadPlus);
            bool zout = Input.GetKeyDown(KeyCode.Minus) || Input.GetKeyDown(KeyCode.KeypadMinus);
            bool fit = Input.GetKeyDown(KeyCode.Home) || Input.GetKeyDown(KeyCode.F);
            if (zin || zout || fit)
            {
                var kp = KeyPane;
                if (kp != null)
                {
                    Activate(kp);
                    if (fit) FitPane(kp);
                    else
                    {
                        Vector2 mouse = Input.mousePosition;
                        ZoomPane(kp, zin ? ZoomStep : 1f / ZoomStep, PaneAt(mouse) == kp ? mouse : (Vector2?)null);
                    }
                }
            }
        }

        // A held "<" / ">" arrow scrolls ITS pane; otherwise the keys scroll the key pane.
        if (scrollHoldPane != null && !Mathf.Approximately(scrollHoldDir, 0f))
        {
            ScrollPane(scrollHoldPane, new Vector2(scrollHoldDir * ScrollHoldSpeed * Time.unscaledDeltaTime, 0f));
            return;
        }
        if (!keys) return;

        Vector2 dir = Vector2.zero;
        if (Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow)) dir.x -= 1f;
        if (Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow)) dir.x += 1f;
        // Latitude clamps rather than wraps, so W/S only move a map zoomed in past its frame's height.
        if (Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow)) dir.y += 1f;
        if (Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow)) dir.y -= 1f;
        if (dir == Vector2.zero) return;
        var target = KeyPane;
        if (target != null) ScrollPane(target, dir * ScrollHoldSpeed * Time.unscaledDeltaTime);
    }

    // ============================================================================================
    // PANE CHROME — each pane's backing, border and corner controls
    //
    // Bottom-left of every pane, the same place for every map: its NAME and zoom, then zoom out / in,
    // Fit, the scroll arrows, Maximise/Restore and Close. These replace the single floating zoom bar,
    // which acted on whichever pane the cursor had last crossed — so the button you pressed was never
    // visibly attached to the map it was about to move. The strip sits at reduced opacity until the
    // cursor is over its pane, and drops its label and then its arrows when a pane is too narrow.
    // ============================================================================================
    sealed class PaneChrome
    {
        public RectTransform strip;
        public CanvasGroup group;
        public TMP_Text label;
        public GameObject labelGO, arrowL, arrowR, maxBtn;
        public RawImage maxIcon;
        public readonly Image[] edges = new Image[4];
    }

    PaneChrome hostChrome;
    readonly Dictionary<CelestialBody, PaneChrome> moonChrome = new Dictionary<CelestialBody, PaneChrome>();

    PaneChrome ChromeOf(CelestialBody b)
    {
        if (b == null) return null;
        if (b == body) return hostChrome;
        return moonChrome.TryGetValue(b, out var c) ? c : null;
    }

    const float PaneStripHeight = 24f;
    const float PaneStripInset = 6f;
    const float PaneBtn = 22f;
    const float PaneLabelWidth = 112f;
    static readonly Color PaneBacking = new Color(0.015f, 0.022f, 0.035f, 1f);   // deep space behind a letterboxed map
    static readonly Color PaneStripBg = new Color(0.04f, 0.07f, 0.11f, 0.88f);

    /// The pane's own dark backing, FIRST in its frame so the map draws over it. With it the frame is a
    /// visible, fixed screen whatever the map inside is doing.
    static void AddPaneBackdrop(RectTransform frame)
    {
        var bg = UIFactory.Panel(frame, "PaneBacking", PaneBacking);
        UIFactory.Stretch(bg.rectTransform);
        bg.raycastTarget = false;
    }

    /// Border and control strip, built LAST in the frame so they sit over the map. `who` is asked at click
    /// time: the planet's pane is built once and shows whichever world the window is on.
    PaneChrome BuildPaneChrome(RectTransform frame, System.Func<CelestialBody> who)
    {
        var c = new PaneChrome();
        for (int i = 0; i < 4; i++)
        {
            c.edges[i] = UIFactory.Panel(frame, "PaneEdge", new Color(0, 0, 0, 0));
            c.edges[i].raycastTarget = false;
        }

        var strip = c.strip = UIFactory.NewUI(frame, "PaneControls").GetComponent<RectTransform>();
        strip.anchorMin = strip.anchorMax = Vector2.zero;
        strip.pivot = Vector2.zero;
        strip.anchoredPosition = new Vector2(PaneStripInset, PaneStripInset);
        strip.sizeDelta = new Vector2(0f, PaneStripHeight);
        var sbg = strip.gameObject.AddComponent<Image>();
        sbg.color = PaneStripBg;
        var h = strip.gameObject.AddComponent<HorizontalLayoutGroup>();
        h.spacing = 3; h.padding = new RectOffset(4, 3, 2, 2);
        h.childControlWidth = true; h.childControlHeight = true;
        h.childForceExpandWidth = false; h.childForceExpandHeight = true;
        h.childAlignment = TextAnchor.MiddleLeft;
        var csf = strip.gameObject.AddComponent<ContentSizeFitter>();
        csf.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
        c.group = strip.gameObject.AddComponent<CanvasGroup>();
        c.group.alpha = 0.6f;

        // A FIXED width, so the strip never changes size as the percentage ticks from 100% to 1250%.
        c.label = UIFactory.Text(strip, "", UITheme.SmallSize, UITheme.Text, TextAlignmentOptions.Left);
        c.label.textWrappingMode = TextWrappingModes.NoWrap;
        c.label.overflowMode = TextOverflowModes.Ellipsis;
        var lle = c.label.gameObject.AddComponent<LayoutElement>();
        lle.preferredWidth = PaneLabelWidth; lle.minWidth = PaneLabelWidth; lle.flexibleWidth = 0f;
        c.labelGO = c.label.gameObject;

        PaneButton(strip, "–", PaneBtn, "Zoom out  <color=#7E93A8>(- or scroll)</color>",
                   () => { var b = who(); Activate(b); ZoomPane(b, 1f / ZoomStep, null); });
        PaneButton(strip, "+", PaneBtn, "Zoom in  <color=#7E93A8>(+ or scroll)</color>",
                   () => { var b = who(); Activate(b); ZoomPane(b, ZoomStep, null); });
        PaneButton(strip, "Fit", 34f, "Fit the whole world  <color=#7E93A8>(Home or F)</color>",
                   () => { var b = who(); Activate(b); FitPane(b); });
        c.arrowL = PaneScrollButton(strip, "←", -1f, who);
        c.arrowR = PaneScrollButton(strip, "→", +1f, who);

        var max = PaneButton(strip, "", PaneBtn, "Maximise or restore this map  <color=#7E93A8>(double-click its tab; Esc restores)</color>",
                             () => ToggleMaximise(who()));
        c.maxBtn = max.gameObject;
        c.maxIcon = UIFactory.NewUI(max.transform, "Icon").AddComponent<RawImage>();
        c.maxIcon.texture = PixelIcons.Maximise;
        c.maxIcon.raycastTarget = false;
        UIFactory.Stretch(c.maxIcon.rectTransform, 3f, 3f, 3f, 3f);

        PaneButton(strip, "×", PaneBtn, "Close this map  <color=#7E93A8>(its tab reopens it)</color>",
                   () => ClosePane(who()));
        return c;
    }

    UnityEngine.UI.Button PaneButton(RectTransform strip, string label, float width, string tip, System.Action onClick)
    {
        var b = UIFactory.Button(strip.transform, label, onClick, PaneBtn - 2f);
        var le = b.gameObject.GetComponent<LayoutElement>();
        if (le == null) le = b.gameObject.AddComponent<LayoutElement>();
        le.preferredWidth = width; le.minWidth = width; le.flexibleWidth = 0f;
        var t = b.GetComponentInChildren<TMP_Text>();
        if (t != null) t.fontSize = UITheme.SmallSize;
        UIFactory.Tooltip(b.gameObject, tip);
        return b;
    }

    /// A press-and-hold scroll arrow for one pane. A click nudges; holding scrolls continuously, for
    /// crossing a whole world rather than clicking twenty times.
    GameObject PaneScrollButton(RectTransform strip, string label, float dir, System.Func<CelestialBody> who)
    {
        var btn = PaneButton(strip, label, PaneBtn, dir < 0f ? "Scroll west  <color=#7E93A8>(A)</color>" : "Scroll east  <color=#7E93A8>(D)</color>",
            () =>
            {
                var b = who();
                var f = FrameOf(b);
                if (f != null) ScrollPane(b, new Vector2(dir * f.rect.width * ScrollStepFrac, 0f));
            });
        var hold = btn.gameObject.AddComponent<ViewHoldButton>();
        hold.onDown = () => { var b = who(); Activate(b); scrollHoldPane = b; scrollHoldDir = dir; };
        hold.onUp = () => { if (Mathf.Approximately(scrollHoldDir, dir)) { scrollHoldDir = 0f; scrollHoldPane = null; } };
        return btn.gameObject;
    }

    /// "Luna · 150%" — the zoom relative to the whole-world fit, so a freshly opened map always reads 100%.
    void RefreshPaneLabel(CelestialBody b)
    {
        var c = ChromeOf(b);
        if (c == null || c.label == null || b == null) return;
        float pct = views.TryGetValue(b, out var v) && v != null ? v.zoom * 100f : 100f;
        string s = $"{b.name} <color=#7E93A8>· {pct:F0}%</color>";
        if (c.label.text != s) c.label.text = s;
    }

    /// Borders, strip contents and the maximise icon, for the current layout and active pane. Run after
    /// every layout and whenever the active pane changes — never per frame.
    void RefreshPaneChrome()
    {
        int shown = ShownPaneCount();
        var focus = FocusPane;
        foreach (var b in openMaps)
        {
            var c = ChromeOf(b);
            var f = FrameOf(b);
            if (c == null || f == null) continue;

            // The border takes the colour of the pane's TAB outline, so tab and pane read as one thing;
            // the active pane's is full strength and thicker. With a single pane there is nothing to
            // choose between, so it stays quiet.
            bool active = shown > 1 && b == focus;
            Color hue = MoonTabHover.HueFor(b);
            hue.a = active ? 1f : 0.32f;
            float t = active ? 2f : 1f;
            SetEdge(c.edges[0], new Vector2(0, 1), new Vector2(1, 1), new Vector2(0, -t), Vector2.zero, hue);
            SetEdge(c.edges[1], new Vector2(0, 0), new Vector2(1, 0), Vector2.zero, new Vector2(0, t), hue);
            SetEdge(c.edges[2], new Vector2(0, 0), new Vector2(0, 1), Vector2.zero, new Vector2(t, 0), hue);
            SetEdge(c.edges[3], new Vector2(1, 0), new Vector2(1, 1), new Vector2(-t, 0), Vector2.zero, hue);

            // Narrow panes shed the label first, then the arrows (both stay reachable: the name is on the
            // tab, and A/D or a drag scrolls).
            float w = f.rect.width;
            bool roomForLabel = w >= 330f;
            bool roomForArrows = w >= 215f;
            if (c.labelGO != null && c.labelGO.activeSelf != roomForLabel) c.labelGO.SetActive(roomForLabel);
            if (c.arrowL != null && c.arrowL.activeSelf != roomForArrows) c.arrowL.SetActive(roomForArrows);
            if (c.arrowR != null && c.arrowR.activeSelf != roomForArrows) c.arrowR.SetActive(roomForArrows);

            // Maximise means nothing with one map open; with one maximised, the button restores.
            bool canMax = openMaps.Count > 1;
            if (c.maxBtn != null && c.maxBtn.activeSelf != canMax) c.maxBtn.SetActive(canMax);
            if (c.maxIcon != null) c.maxIcon.texture = maximised == b ? PixelIcons.Restore : PixelIcons.Maximise;

            RefreshPaneLabel(b);
        }
    }

    static void SetEdge(Image e, Vector2 aMin, Vector2 aMax, Vector2 oMin, Vector2 oMax, Color c)
    {
        if (e == null) return;
        var rt = e.rectTransform;
        rt.anchorMin = aMin; rt.anchorMax = aMax;
        rt.offsetMin = oMin; rt.offsetMax = oMax;
        e.color = c;
    }

    /// Per frame: the strip under the cursor comes up to full strength, the others rest at 60%.
    void TickPaneChrome()
    {
        var under = PaneAt(Input.mousePosition);
        float step = Time.unscaledDeltaTime * 6f;
        foreach (var b in openMaps)
        {
            var c = ChromeOf(b);
            if (c == null || c.group == null) continue;
            float target = b == under ? 1f : 0.6f;
            if (!Mathf.Approximately(c.group.alpha, target)) c.group.alpha = Mathf.MoveTowards(c.group.alpha, target, step);
        }
    }

    /// Is the point over any shown pane's control strip?
    bool OverPaneControls(Vector2 p)
    {
        foreach (var b in openMaps)
        {
            if (!PaneShown(b)) continue;
            var c = ChromeOf(b);
            if (c?.strip != null && c.strip.gameObject.activeInHierarchy
                && RectTransformUtility.RectangleContainsScreenPoint(c.strip, p, null)) return true;
        }
        return false;
    }

    /// Kept for the call sites that resize or retexture the planet's map.
    void ApplyMapSize() => ApplyView(body);

    // ---- Wrap mirrors --------------------------------------------------------------------------

    /// One copy of the map's visible content, offset by `side` map-widths.
    void BuildWrapMirror(int side)
    {
        var m = new WrapMirror();

        m.root = UIFactory.NewUI(mapRT, side < 0 ? "WrapLeft" : "WrapRight").GetComponent<RectTransform>();
        UIFactory.Stretch(m.root);
        m.root.name = side < 0 ? "WrapLeft" : "WrapRight";

        var t = UIFactory.NewUI(m.root, "Terrain");
        m.terrain = t.AddComponent<RawImage>();
        UIFactory.Stretch(m.terrain.rectTransform);
        // A raycast target, deliberately. The mirrors are children of mapRT, so a click on one bubbles up
        // to the probe on the real map — which then wraps the longitude back onto the cell this is a copy
        // of (see ScreenToCellIn). Left non-interactive, the mirrored half of the screen would look like
        // the world and behave like a hole.
        m.terrain.raycastTarget = true;

        var o = UIFactory.NewUI(m.root, "Overlay");
        m.overlay = o.AddComponent<RawImage>();
        UIFactory.Stretch(m.overlay.rectTransform);
        m.overlay.raycastTarget = false;
        o.SetActive(false);

        // Directly above the ground index, exactly where it sits on the real map — it hides the indexes
        // and the tectonics along with the terrain, and a mirror that let either show through would be
        // leaking an unsurveyed world's geology at the seam.
        var fg = UIFactory.NewUI(m.root, "SurveyFog");
        m.fog = fg.AddComponent<RawImage>();
        UIFactory.Stretch(m.fog.rectTransform);
        m.fog.raycastTarget = false;
        fg.SetActive(false);

        // Built BEFORE pieces, so they draw over it — matching the real map's stacking. Miss this and
        // the seam becomes a place where buildings vanish under the grid on one side of it and not the
        // other, which reads as a rendering fault rather than as a wrapped map.
        var rg = UIFactory.NewUI(m.root, "RangeOverlay");
        m.range = rg.AddComponent<RawImage>();
        UIFactory.Stretch(m.range.rectTransform);
        m.range.raycastTarget = false;
        rg.SetActive(false);

        m.rangeEdge = RangeOutlineGraphic.Create(m.root, "RangeEdge");
        UIFactory.Stretch(m.rangeEdge.rectTransform);
        m.rangeEdge.gameObject.SetActive(false);

        var p = UIFactory.NewUI(m.root, "PowerOverlay");
        m.power = p.AddComponent<RawImage>();
        UIFactory.Stretch(m.power.rectTransform);
        m.power.raycastTarget = false;
        p.SetActive(false);

        m.pieces = UIFactory.NewUI(m.root, "Pieces").GetComponent<RectTransform>();
        UIFactory.Stretch(m.pieces);

        m.root.gameObject.SetActive(false);
        mirrors.Add(m);
    }

    /// Put the mirrors one map-width to either side, and copy across what they display.
    ///
    /// Offsetting a STRETCHED rect is done by shifting offsetMin and offsetMax together — that translates
    /// it while it keeps matching the parent's size, so the mirrors track every zoom change for free
    /// rather than needing their own size kept in step.
    void SyncWrapMirrors()
    {
        if (mirrors.Count == 0 || mapRT == null) return;

        float w = mapRT.rect.width;
        bool on = WrapEnabled;

        for (int i = 0; i < mirrors.Count; i++)
        {
            var m = mirrors[i];
            if (m.root == null) continue;

            if (m.root.gameObject.activeSelf != on) m.root.gameObject.SetActive(on);
            if (!on) continue;

            // The gap opens on the side the map has slid away from: map shifted east -> gap in the west.
            wrapSide = mapRT.anchoredPosition.x > 0f ? -1 : 1;
            float dx = wrapSide * w;
            m.root.offsetMin = new Vector2(dx, 0f);
            m.root.offsetMax = new Vector2(dx, 0f);

            if (m.terrain != null && mapImage != null)
            {
                m.terrain.texture = mapImage.texture;
                m.terrain.color = mapImage.color;
            }
            if (m.overlay != null && overlayImage != null)
            {
                bool ov = overlayImage.gameObject.activeSelf && overlayImage.texture != null;
                if (m.overlay.gameObject.activeSelf != ov) m.overlay.gameObject.SetActive(ov);
                m.overlay.texture = overlayImage.texture;
                m.overlay.color = overlayImage.color;
            }

            if (m.fog != null && surveyFogImage != null)
            {
                bool fv = surveyFogImage.gameObject.activeSelf && surveyFogImage.texture != null;
                if (m.fog.gameObject.activeSelf != fv) m.fog.gameObject.SetActive(fv);
                m.fog.texture = surveyFogImage.texture;
                m.fog.color = surveyFogImage.color;
            }

            // Mirrored on its own now that it has its own layer. Miss this and a node chain crossing
            // longitude 0 reads as BROKEN: the mirrored half shows the terrain, the index and the
            // buildings, and the grid simply stops at the seam.
            if (m.power != null && powerOverlayImage != null)
            {
                bool pv = powerOverlayImage.gameObject.activeSelf && powerOverlayImage.texture != null;
                if (m.power.gameObject.activeSelf != pv) m.power.gameObject.SetActive(pv);
                m.power.texture = powerOverlayImage.texture;
                m.power.color = powerOverlayImage.color;
            }

            if (m.range != null && rangeOverlayImage != null)
            {
                bool rv = rangeOverlayImage.gameObject.activeSelf && rangeOverlayImage.texture != null;
                if (m.range.gameObject.activeSelf != rv) m.range.gameObject.SetActive(rv);
                m.range.texture = rangeOverlayImage.texture;
                m.range.color = rangeOverlayImage.color;
            }

            // The outline's pulse is its tint, so copying it every frame carries the pulse over; the runs
            // are shared by reference and only re-laid when they change.
            if (m.rangeEdge != null && rangeEdgeImage != null)
            {
                bool ev = rangeEdgeImage.gameObject.activeSelf && rangeEdgeImage.HasOutline;
                if (m.rangeEdge.gameObject.activeSelf != ev) m.rangeEdge.gameObject.SetActive(ev);
                if (ev) m.rangeEdge.ShareFrom(rangeEdgeImage);
            }
        }
    }

    /// Wrapping only makes sense once the map is at least as wide as the viewport. Below that the whole
    /// world already fits on screen, there is no edge to run off, and a mirror would just draw a second
    /// copy of the planet beside the first.
    bool WrapEnabled =>
        body != null && body.surface != null && hostViewport != null && mapRT != null &&
        mapRT.rect.width > 0.5f && !SphereGrid.IsCube(body.surface);   // a cube atlas never wraps

    /// Scroll the planet's map horizontally by `dx` pixels (the MAP moves; the view goes the other way).
    public void ScrollMap(float dx) => ScrollPane(body, new Vector2(-dx, 0f));

    // Signature covers only the SHAPE of the window: which world, which tab, what's selected, what's
    // built. Live values (costs, efficiency under the cursor) refresh in place, so nothing rebuilds
    // while the economy ticks.
    //
    // Written into one reused builder and compared against the last signature IN PLACE (SignatureChanged)
    // rather than returned as a fresh string: this runs every frame the window is open, and a new string
    // a frame — a few hundred characters on a built-up world — was steady garbage for an answer that is
    // "no change" on all but a handful of frames.
    readonly System.Text.StringBuilder sigSb = new System.Text.StringBuilder(512);

    bool SignatureChanged()
    {
        sigSb.Clear();
        Signature(sigSb);
        if (lastSig != null && lastSig.Length == sigSb.Length)
        {
            bool same = true;
            for (int i = 0; i < lastSig.Length; i++)
                if (lastSig[i] != sigSb[i]) { same = false; break; }
            if (same) return false;
        }
        lastSig = sigSb.ToString();
        return true;
    }

    void Signature(System.Text.StringBuilder sb)
    {
        if (body == null) { sb.Append("none"); return; }
        sb.Append(body.id).Append('|').Append((int)tab).Append('|');
        sb.Append(selected.HasValue ? (int)selected.Value : -1).Append('|');
        // Demolition Mode reshapes the Build panel — the mode button's caption, the instruction under
        // the heading — so entering or leaving it has to rebuild the side panel. Without this the tray
        // would still be telling you to click a structure to pick it up while the map was in demolition.
        sb.Append(BuildDemolition.IsFor(body) ? 1 : 0).Append('|');
        // The opening's current step moves the "!" markers on the Build tab.
        sb.Append((int)HomeworldOnboarding.Step).Append(body.settled ? 1 : 0).Append('|');
        // WHICH INDEX OVERLAYS ARE UP IS NOT IN HERE ANY MORE (2026-12-10). It used to be — the planet's
        // set, each open moon's, and TopIndex — so every toggle tore down and rebuilt the whole side panel
        // and every building drawing just to repaint the map, which was most of the lag on switching an
        // overlay. Nothing in any panel depends on the set (the Survey cards' captions are live text, the
        // status line keys on TopIndex itself), so a toggle now repaints the map alone: see
        // overlayToggleVersion in Update.
        sb.Append('|').Append(showPowerOverlay ? 1 : 0).Append('|').Append(body.Surveyed ? 1 : 0).Append('|').Append(body.deepSurveyed ? 1 : 0).Append('|');

        // A SURVEY IN PROGRESS IS A CHANGING PICTURE, and the whole point of it is that you can watch.
        // Quantised rather than raw so this is not a rebuild every frame: 200 steps across a level is
        // about a cell's worth of change on a mid-sized world, which is the granularity the map is drawn
        // at anyway. Without it the fog and the index passes would only redraw when something else in
        // the window happened to change shape.
        //
        // ...BUT THAT FINE STEP NOW DRIVES THE MAP ALONE (SurveyMapKey in Update repaints the fog and the
        // index passes on it). It used to be here, so the WHOLE side panel was torn down and rebuilt two
        // hundred times per survey level. The panel's own figures are live text; what it needs from the
        // survey as STRUCTURE is which indexes have unlocked and how far each has resolved, which is
        // spelled out exactly below, plus a coarse 5% step for anything else that reads the progress.
        sb.Append(Mathf.FloorToInt(body.explorationProgress * 20f)).Append('|');
        sb.Append(Mathf.FloorToInt(body.deepProgress * 20f)).Append('|');
        foreach (var k in SurfaceIndex.All)
        {
            var rv = Survey.RevealOf(body, k);
            sb.Append(SurfaceIndex.Unlocked(body, k) ? 'u' : '-').Append(rv.pass).Append(rv.complete ? 'c' : 'o').Append(',');
        }
        sb.Append('|');

        // The Overview and Orbit tabs fold in the colony/shipyard structure, so their SHAPE changes when
        // a shipyard or research centre is built or upgraded, when a city appears, when ownership flips,
        // or when a ship arrives or leaves orbit. A count/level alone here is enough — the per-value text
        // (costs, progress, ship status) refreshes in place through the LiveSet.
        sb.Append(body.shipyardLevel).Append('|').Append(body.researchCenterLevel).Append('|').Append(body.cities).Append('|');
        sb.Append(body.owner != null ? body.owner.id : -1).Append('|');
        sb.Append(body.units != null ? body.units.Count : 0).Append('|');
        // The Orbit tab lists every ship ShipRoster finds here — docked, at a moon, or holding in the
        // field, any owner the fog shows — so that SET is structure.
        if (tab == Tab.Orbit) sb.Append(ShipRoster.Signature(body)).Append('|');

        // Species and terraform projects reshape the Survey tab's Climate/Terraform sections (habitability
        // re-scores, the fault list changes) and the Overview's claim/settle road — all structural, and
        // both change rarely, so they belong in the signature rather than in per-frame live text.
        sb.Append(SpeciesManager.CurrentIndex).Append('|');
        if (body.terraformProjects != null) foreach (int pr in body.terraformProjects) sb.Append(pr).Append(',');
        sb.Append('|');

        // The Orbit tab's INBOUND list is drawn from ships in transit toward this world — a set that
        // isn't in body.units, so a ship dispatched here (or diverted away) wouldn't otherwise rebuild
        // the panel. This count only moves on depart/arrive/retarget, never per-frame, so it can't strobe.
        if (tab == Tab.Orbit && UnitManager.Instance != null)
        {
            int inbound = 0;
            foreach (var u in UnitManager.Instance.Units)
                if (u.status == UnitStatus.Traveling && u.travelTarget == body) inbound++;
            sb.Append(inbound).Append('|');
        }

        // The buildings, by TYPE and LEVEL rather than just how many there are. A count alone misses the
        // two mutations that change what's standing here without changing how much of it there is: a
        // structure upgrading a tier, and a settlement growing into a town. Both matter to the Power
        // tab, which lists one card per GRID — and a node's reach scales with its tier, so upgrading one
        // can join two grids into one and leave a card behind pointing at a grid that no longer exists.
        if (body.placedBuildings != null)
        {
            sb.Append(body.placedBuildings.Count).Append('|');
            foreach (var p in body.placedBuildings) sb.Append(p.type).Append(':').Append(p.level).Append(',');
        }
        else sb.Append(0);

        // The build queue's SHAPE — how many jobs, of what, in what order. Confirming, cancelling,
        // reordering or completing a job all change the rows in the queue panel AND the ghosts on the
        // map, and both are structure rather than text, so both have to be rebuilt when this moves.
        //
        // Deliberately WITHOUT progress or pause state: elapsed changes every frame, and putting it here
        // would rebuild the entire side panel several times a second — the exact strobe the LiveSet
        // exists to prevent. Progress is live text and a live bar; pause is a live button caption.
        //
        // AND NOW NOT HERE AT ALL: see QueueSig. The queue's shape used to be part of this signature,
        // so every road tile the toolbox brush queued, every placement confirmed and every Up/Down click
        // tore down and rebuilt the entire side panel. The queue section is rebuilt in place instead,
        // and the map's construction ghosts with it, and nothing else in the panel reads the queue's
        // shape (the structure cards' "can't build" lines are live text).
    }

    /// The build queue's SHAPE — which jobs, of what, how big, in what order — hashed. See Signature.
    long QueueSig()
    {
        long k = 1469598103934665603L;
        if (body == null) return k;
        k = KeyMix(k, System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(body));
        var queue = SurfaceBuildQueue.Peek(body);
        if (queue == null) return KeyMix(k, -1);
        k = KeyMix(k, queue.Count);
        foreach (var job in queue)
        {
            if (job == null) { k = KeyMix(k, -2); continue; }
            k = KeyMix(k, System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(job));
            k = KeyMix(k, (int)job.type);
            k = KeyMix(k, job.Tiles);
        }
        return k;
    }

    /// The survey's fine step, for the MAP: the host's and every open moon's level-1 and level-2
    /// progress at the two-hundred-step granularity the signature used to carry (see the note there).
    long SurveyMapKey()
    {
        long k = 1469598103934665603L;
        if (body == null) return k;
        k = KeyMix(k, Mathf.FloorToInt(body.explorationProgress * 200f));
        k = KeyMix(k, Mathf.FloorToInt(body.deepProgress * 200f));
        foreach (var om in moonOverlay.Keys)
        {
            if (om == null) continue;
            k = KeyMix(k, System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(om));
            k = KeyMix(k, Mathf.FloorToInt(om.explorationProgress * 200f));
            k = KeyMix(k, Mathf.FloorToInt(om.deepProgress * 200f));
        }
        return k;
    }

    long queueSig, surveyMapKey;
    /// IndexToggles.Version as of the last overlay repaint: a toggle repaints the map only, not the panel.
    int overlayToggleVersion = -1;

    void Update()
    {
        // Hydro overlay with a city seat in hand (2026-12-09) — before the early-out, so closing the window
        // or leaving the Build tab puts the overlay back too.
        HydroAutoOverlay.Sync(root != null && root.activeSelf && tab == Tab.Build ? body : null, selected);
        if (root == null || !root.activeSelf) return;
        if (body == null) { root.SetActive(false); return; }

        TickScrollHold();
        // Terraform steps since the last frame: the map's changed cells now, the rest throttled. Before
        // the mirrors, which copy whatever texture the map ends up holding.
        TickTerrainSteps();

        // Once per frame rather than at each of the half-dozen places the map's texture, overlay or size
        // can change. Those are scattered (RefreshMapTexture, the overlay refreshes, ApplyMapSize, the
        // piece rebuild), and a mirror that misses one shows a stale copy of the world beside the real
        // one — a failure that only appears at the seam, which is where nobody is looking during a test.
        // The call is a handful of property writes and early-outs entirely when wrapping is off.
        SyncWrapMirrors();
        // The moon panes' mirrors too, every frame, so an index switched on (or a survey lifting the fog)
        // reaches the far side of the seam at once rather than at the next pan or zoom.
        foreach (var kv in moonImg)
            if (kv.Value != null && moonFrame.TryGetValue(kv.Key, out var mf) && mf != null)
                SyncMoonMirrors(kv.Value, mf.rect, kv.Key);

        if (SignatureChanged()) Rebuild();   // Rebuild re-reads the queue and survey keys itself
        else
        {
            // The two things that used to rebuild the whole window through the signature, and only ever
            // changed one part of it each.
            long sm = SurveyMapKey();
            int tv = IndexToggles.Version;
            if (sm != surveyMapKey || tv != overlayToggleVersion)
            {
                surveyMapKey = sm; overlayToggleVersion = tv;
                RefreshOverlay();
            }
            long qs = QueueSig();
            if (qs != queueSig) { queueSig = qs; RefreshQueueInPlace(); }
        }

        // Every frame, deliberately, and outside the signature check. The marker PULSES and the block
        // under a working ship advances continuously — both are animations, and an animation gated on
        // "has anything changed enough to rebuild the map" would step at whatever rate the signature
        // happens to change at. Costs a rectangle move and two colour writes per surveying ship.
        RefreshSurveyMarkers();
        if (hostIndexBar != null) hostIndexBar.SetBody(body);
        TickShortcutBar();
        RefreshEconStrip();

        // ---- the veil thins continuously, so it has to be repainted continuously ----------------
        //
        // But NOT every frame. The block under a ship clears over three and a half seconds, and eight
        // repaints a second is far smoother than the eye needs for a fade that slow — while sixty would
        // be re-uploading the whole fog texture sixty times a second, which is precisely the cost the
        // block rework was done to remove. The signature check cannot cover this because the fade is a
        // continuous quantity and a signature is a discrete one.
        // ...for an open MOON being surveyed too: this used to ask about the planet only, so a moon's veil
        // stepped at signature changes instead of thinning smoothly.
        if ((Survey.InProgress(body) || AnyOpenMoonSurveying()) && Time.unscaledTime >= nextFogRepaint)
        {
            // ~15 a second on ordinary worlds so the fade behind a band's sweep line reads smoothly; the
            // old 8 on the biggest grids, where one repaint is a large upload.
            long fogCells = body.surface != null ? (long)body.surface.width * body.surface.height : 0L;
            nextFogRepaint = Time.unscaledTime + (fogCells > 60000L ? 0.125f : 0.066f);
            RefreshSurveyFog();
        }

        // The pane sizes are derived from the map area's size, which isn't known until Unity has laid the
        // window out — so the first layout (from ShowFor) can run against a zero rect. Re-tile once it's
        // real, and again whenever the window is resized by its grip. LayoutPanes re-fits every open pane.
        if (gridHolder != null && gridHolder.rect.size != lastViewportSize)
        {
            lastViewportSize = gridHolder.rect.size;
            LayoutPanes();
        }

        live.Tick();
        queueLive.Tick();
        RefreshHostCopy();   // before PollHover: the real map must already be the copy under the cursor
        PollHover();
        PollPaneZoom();
        PollPanePan();
        TickPaneViews();
        TickPaneChrome();
        // AFTER PollHover, which is what resolves `hoverCell` from the cursor — the drag reads that cell
        // every frame, so running first would draw one frame behind the mouse for the whole gesture.
        PollBuildDraw();
        PollDemolish();
        PollPaintTool();   // the toolbox's road / storage brush (PlanetViewToolbox.cs)
        PollClickAway();
        DrawHoverFrame();

        // The confirm panel is anchored to a map cell, so it has to be re-placed whenever the map moves
        // under it — which is every frame you're zooming or panning.
        if (pendingType.HasValue) RefreshConfirmPanel();

        // The selection marker is rebuilt only when the SELECTION changes — not on the signature, since
        // clicking a building must move the ring instantly without tearing down the whole side panel.
        SurfaceSelection.Validate();
        if (SurfaceSelection.Selected != lastMarkedSelection)
        {
            lastMarkedSelection = SurfaceSelection.Selected;
            markerShownAt = Time.unscaledTime;   // the glow eases in (AnimateMarker) rather than popping on
            DrawSelectionMarker();
        }
        AnimateMarker();

        // The construction ghosts pulse and fill in as their jobs progress. Animated in place, like the
        // marker above and for the same reason: rebuilding the piece layer to move a build's opacity
        // would tear down and recreate every quad on the map several times a second.
        AnimateConstruction();

        // Rotate the held piece 90° — before it snaps to the grid and after. Handled here rather than on
        // the map so it works the moment you pick a building up, wherever the cursor happens to be.
        //
        // R ONLY. Rotate used to also be on right-click, and right-click is now the way OUT of placement
        // mode (below), which is the more valuable binding: rotating has a key sitting right under the
        // hand already, while leaving the mode meant travelling back to the tray to put the building
        // down. Not while a confirm is up: the panel is asking about a specific footprint at a specific
        // rotation, and rotating underneath the question would make the answer mean something else.
        if (tab == Tab.Build && selected.HasValue && !pendingType.HasValue && Input.GetKeyDown(KeyCode.R)
            && !TypingInField())
        {
            rotation = (rotation + 1) % 4;
            RecomputeHoverValidity();   // a rotated piece may now fit (or stop fitting) where it is
            SimpleAudio.Instance?.PlayTick();
        }

        // X TOGGLES DEMOLITION — the keyboard half of the bulldozer button in the map's corner, so the
        // one tool every builder reaches for constantly is not a trip across the screen. Not while a
        // name is being typed, and not while a placement confirm is asking its question.
        if (Input.GetKeyDown(KeyCode.X) && !pendingType.HasValue && !TypingInField())
        {
            ToggleDemolishShortcut();
            SimpleAudio.Instance?.PlayTick();
        }

        // CTRL+Z UNDOES THE LAST STROKE while it is still a construction site — full refund
        // (UndoLastStroke, PlanetViewToolbox.cs). Release-builds made a slip cost money; this makes it free.
        // Not mid-gesture: the stroke being drawn is not on the queue yet.
        if (tab == Tab.Build && !pendingType.HasValue && !drawing && !fixedPainting && !painting
            && !((stamping || areaDragging) && Input.GetMouseButton(0))
            && (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl))
            && Input.GetKeyDown(KeyCode.Z) && !TypingInField()
            && !(ShipDesignerWindow.Instance != null && ShipDesignerWindow.Instance.IsOpen))   // the designer owns Ctrl+Z while open
            UndoLastStroke();

        // The hover verdict is re-asked a few times a second while a structure is held, so it follows
        // the economy and the queue rather than only the mouse.
        if (selected.HasValue && HasHoverCell)
        {
            hoverRecheckIn -= Time.unscaledDeltaTime;
            if (hoverRecheckIn <= 0f) RecomputeHoverValidity();
        }

        // ---- RIGHT-CLICK LEAVES PLACEMENT MODE ----
        //
        // One press, all the way out: the piece is dropped and any drawn shape goes with it. Escape
        // keeps its one-step-at-a-time ladder (confirm, then shape, then piece) for the player who wants
        // to undo just the last thing; this is the other half of that pair — the quick way out for the
        // far more common "actually, not here, and not this".
        //
        // A confirm still gets backed out of first rather than dismissed along with everything else. It
        // is a question already on screen, and answering "no" to it is not the same gesture as
        // abandoning the build, so collapsing the two would make a stray click lose more than it looks
        // like it should.
        if (tab == Tab.Build && Input.GetMouseButtonDown(1))
        {
            if (pendingType.HasValue) { CancelPlace(); return; }
            if (selected.HasValue || (BuildPlacement.IsFor(body) && BuildPlacement.Tiles > 0))
            {
                DoCancelPlacement();
                return;
            }
        }

        // Is this Escape free for the map panes? Only when none of the build-mode steps below will take
        // it: those are a ladder the player is partway down, and restoring the tiling instead of putting
        // the piece down would answer a different question than the one they asked.
        // Not while the pause menu is up: there Esc closes the menu, and must not also restore a pane.
        bool escForPanes = Input.GetKeyDown(KeyCode.Escape) && !pendingType.HasValue
            && !(EscapeMenu.Instance != null && EscapeMenu.Instance.IsOpen)
            && escSwallowedOnFrame != Time.frameCount   // the paint tool already spent this Esc
            && !(tab == Tab.Build && (selected.HasValue || BuildDemolition.IsFor(body)
                                      || (BuildPlacement.IsFor(body) && BuildPlacement.Tiles > 0)));

        // A build-mode Escape (one of the steps below) is spent here: mark it so the pause menu does not
        // open on the same keypress (SwallowsEscape).
        // Never while the pause menu is open: that Esc closes the menu, and marking it here would make
        // SwallowsEscape stop the menu from closing (when this Update runs before EscapeMenu's).
        if (BuildEscapeStep() && !(EscapeMenu.Instance != null && EscapeMenu.Instance.IsOpen))
            escSwallowedOnFrame = Time.frameCount;

        // Escape backs out of the confirm first, and only then drops the held piece — one step at a
        // time, so cancelling a misclick doesn't also make you re-pick the building.
        if (pendingType.HasValue && Input.GetKeyDown(KeyCode.Escape)) { CancelPlace(); return; }

        // The same one-step-at-a-time rule for a drawn footprint: Escape throws away what is painted and
        // leaves you still holding the structure, ready to draw it somewhere else. A second Escape puts
        // the structure down. Collapsing the two would make a single slip of the shape cost the trip
        // back to the build tray as well.
        if (tab == Tab.Build && Input.GetKeyDown(KeyCode.Escape)
            && BuildPlacement.IsFor(body) && BuildPlacement.Tiles > 0)
        {
            BuildPlacement.ClearShape();
            SimpleAudio.Instance?.PlayTick();
            return;
        }

        // Escape drops the held piece.
        if (tab == Tab.Build && selected.HasValue && Input.GetKeyDown(KeyCode.Escape))
        {
            selected = null; CancelPlace(); BuildPlacement.Cancel(); lastSig = null; ClearGhost();
        }

        // Escape backs out of demolition the same way Cancel does — question first, then the mode.
        if (tab == Tab.Build && BuildDemolition.IsFor(body) && Input.GetKeyDown(KeyCode.Escape))
        {
            if (BuildDemolition.AwaitingSplitConfirm) BuildDemolition.CancelSplitConfirm();
            else if (BuildDemolition.Tiles > 0) BuildDemolition.ClearShape();
            else ExitDemolition();
            return;
        }

        // Escape with a pane maximised restores the tiled layout (and is kept from the pause menu).
        if (escForPanes && maximised != null)
        {
            maximised = null;
            escSwallowedOnFrame = Time.frameCount;
            SimpleAudio.Instance?.PlayTick();
            LayoutPanes();
        }

        if (tab == Tab.Build) { DrawGhost(); DrawPlacement(); }
        else
        {
            // Leaving the Build tab has to take the build layers with it. It didn't: DrawGhost was only
            // called on the Build tab, so whatever was on the ghost layer when you switched away stayed
            // painted on the map underneath the Survey overlay until you came back.
            ClearGhost();
            ClearPlacementLayers();
        }

        // THE NUMBERS FOLLOW THE CURSOR, on Survey as much as on Build. They used to be a Placement Mode
        // fixture, so surveying a world — the one activity that is entirely about reading these figures —
        // showed colours and no numbers at all, and you had to pick up a building you did not want in
        // order to read the ground. Called out here rather than inside DrawPlacement for exactly that
        // reason: it is not a placement decoration any more.
        RefreshYieldIcons();
        RefreshPlacePanel();
        RefreshDemolishPanel();

        // The power overlay's colour tracks each grid's LIVE supply, so it has to be repainted as the
        // economy moves rather than only when the window rebuilds. A few times a second is plenty: it's
        // following a number that drifts, and repainting up to 70,000 texels every frame to do it would
        // be a real cost for something the eye can't see happening anyway.
        if (PowerOverlayActive && body.surface != null)
        {
            powerRepaintIn -= Time.unscaledDeltaTime;
            if (powerRepaintIn <= 0f) { powerRepaintIn = 0.25f; RefreshPowerOverlay(); }
        }

        // The capital range comes up with the Build tab and goes with it (2026-12-09).
        TickRangeOverlay();

        // The pylon-to-pylon lines, every frame while the grid is up. Unlike the overlay texture — which
        // is anchored in the map's normalised space and rescales itself — these are quads whose LENGTH
        // is in map pixels, so they have to be re-measured whenever the map is zoomed or panned. There
        // are a handful of them, and the ghost layer already rebuilds far more than this per frame.
        DrawNodeLinks(PowerOverlayActive && body.surface != null);

        // Support-building areas while a support or one of its targets is in hand (PlanetViewSupportOverlay.cs).
        TickSupportOverlay();

        UpdateStatus();
    }

    // The status line, like the cursor readout, is re-composed when what it reports moves — or a few
    // times a second for its live figures — rather than every frame. Several of its branches are not
    // cheap to compose: a yield prediction and a percentile lookup under the cursor, the grid's totals,
    // and in demolition a split flood-fill per affected building.
    long statusKey;
    float statusAt;

    void UpdateStatus()
    {
        long sk = 1469598103934665603L;
        sk = KeyMix(sk, body != null ? System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(body) : 0);
        sk = KeyMix(sk, (int)tab);
        sk = KeyMix(sk, selected.HasValue ? (int)selected.Value : -1);
        sk = KeyMix(sk, rotation);
        sk = KeyMix(sk, HasHoverCell ? 1 : 0); sk = KeyMix(sk, hoverCell.x); sk = KeyMix(sk, hoverCell.y);
        sk = KeyMix(sk, hoverValid ? 1 : 0);
        sk = KeyMix(sk, hoverWhy == null ? 0 : hoverWhy.GetHashCode());
        sk = KeyMix(sk, drawing ? 1 : 0); sk = KeyMix(sk, drawCells.Count);
        sk = KeyMix(sk, drawWhy == null ? 0 : drawWhy.GetHashCode());
        sk = KeyMix(sk, BuildPlacement.IsFor(body) ? BuildPlacement.Version : -1);
        sk = KeyMix(sk, BuildDemolition.IsFor(body) ? BuildDemolition.Version : -1);
        sk = KeyMix(sk, showPowerOverlay ? 1 : 0);
        sk = KeyMix(sk, (int)TopIndex());
        sk = KeyMix(sk, body != null && body.Surveyed ? 1 : 0);
        if (sk == statusKey && Time.unscaledTime < statusAt) return;
        statusKey = sk;
        statusAt = Time.unscaledTime + 0.2f;

        switch (tab)
        {
            case Tab.Build:
                if (BuildDemolition.IsFor(body))
                    statusText.text = DemolitionModeBanner();

                else if (!selected.HasValue)
                    statusText.text = "<color=#9FB4C8>Pick a structure on the right, then click or drag on the map — releasing builds it, Ctrl+Z takes it back. " +
                                      "X demolishes.  ·  Scroll to zoom · drag the map to pan.</color>";

                // ============================================================================
                // PLACEMENT MODE: THE READOUT MOVES TO THE CURSOR
                //
                // Everything the branch below prints — the yield here, the index percentage, the
                // efficiency, what it will cost — used to live in this line under the map. Which meant
                // deciding where to put a mine was a matter of looking at the tile, then looking at the
                // bottom of the window, then back at the tile, for every candidate site. The two things
                // you are comparing were at opposite ends of the screen.
                //
                // So while a structure is held, all of it goes into the window locked to the mouse
                // (PlacementHoverText, shown by PollHover) and this line becomes what it should have
                // been: the MODE indicator, saying what you are doing and how to get out of it.
                // ============================================================================
                else if (UsesPlacementSession(SurfaceBuildingDatabase.Get(selected.Value)))
                    statusText.text = PlacementModeBanner();

                else
                {
                    var info = SurfaceBuildingDatabase.Get(selected.Value);
                    var sb = new System.Text.StringBuilder();

                    // ---- MID-DRAG: the size and the bill, live ----
                    //
                    // What it will cost is the one thing that cannot be worked out by looking at the map,
                    // and it is the number that decides how far to keep dragging. Shown while the button
                    // is still down, because afterwards it is too late to want a smaller farm.
                    if (drawing && drawCells.Count > 0)
                    {
                        int tiles = drawCells.Count;
                        if (info.drawMode == BuildDrawMode.NodeChain)
                        {
                            sb.Append($"<b>{info.name}</b> — <b>{tiles}</b> pylon{(tiles == 1 ? "" : "s")}");
                            sb.Append($" <size=10><color=#9FB4C8>· spaced to stay on one grid · release to build</color></size>");
                        }
                        else
                        {
                            float mult = BuildScaling.CostMultiplier(tiles);
                            int cm = Mathf.RoundToInt(ColonyManager.DiscCost(info.costMetal) * mult);
                            int ce = Mathf.RoundToInt(ColonyManager.DiscCost(info.costEnergy) * mult);
                            sb.Append($"<b>{info.name}</b> — <b>{tiles}</b> tile{(tiles == 1 ? "" : "s")}");
                            sb.Append($"  <color=#9FB4C8>{cm}m {ce}e · {GameMode.BuildTimeText(info.buildTime * mult * TechEffects.BuildTimeMult)}</color>");
                            sb.Append($"  <color=#8FD0FF>x{BuildScaling.OutputMultiplier(tiles):0.0} output</color>");
                        }

                        sb.Append(string.IsNullOrEmpty(drawWhy)
                            ? "\n<color=#4DFF6E>Release to build</color>"
                            : $"\n<color=#FF6659>{drawWhy}</color>");
                        statusText.text = sb.ToString();
                        break;
                    }

                    sb.Append($"<b>{info.name}</b>");

                    // The verb differs by class, so the hint has to. Telling a farm's player to
                    // right-click-rotate is telling them about a control that does nothing here.
                    if (IsDrawn(info))
                    {
                        string how =
                            info.drawMode == BuildDrawMode.NodeChain ? "press and drag to lay a run of pylons"
                          : PaintHowText(info);
                        sb.Append($" <size=10><color=#9FB4C8>· {how} · right-click or Esc puts it down</color></size>");
                    }
                    else
                        sb.Append($" <size=10><color=#9FB4C8>· {ControlsHint(info)}</color></size>");

                    // WHAT THE MAP IS SHOWING YOU WHILE YOU HOLD THIS. The overlay switched to this
                    // building's own index the moment it was picked up, so name it — an unexplained
                    // coloured map is a decoration, and a named one is an instruction.
                    if (info.index != SurfaceIndexKind.None)
                    {
                        if (SurfaceIndex.Unlocked(body, info.index))
                        {
                            string ihex = ColorUtility.ToHtmlStringRGB(SurfaceIndex.Outline(info.index));
                            // "•", not "■": the Geometric Shapes block is missing from the LiberationSans
                            // atlas this project ships, so a square draws as a tofu box (see
                            // RefreshConfirmPanel, which settled on this same swatch glyph).
                            sb.Append($"  <size=10><color=#{ihex}>•</color><color=#9FB4C8> the map is showing this world's best " +
                                      $"{SurfaceIndex.Name(info.index)} ground</color></size>");
                            // Index 2.0 (2026-12-14): the green-ringed patches are the best spots for this building.
                            if (Index2.Exists(body, info.index))
                                sb.Append($" <size=10><color=#96FFA5>· green rings = ×{Index2.BestSpot:0.00}+ best spots</color>" +
                                          $"<color=#9FB4C8> (best here {Index2.Format(Index2.BestMult(body, info.index))})</color></size>");
                            else if (!GameMode.DevMode)
                                sb.Append($"\n<size=10><color=#FF7A6E>{Index2.AbsentText(body, info.index)}</color></size>");
                        }
                        else
                            sb.Append($"  <size=10><color=#C9A94D>{SurfaceIndex.Name(info.index)} not surveyed — " +
                                      $"{SurfaceIndex.LockReason(body, info.index)}</color></size>");
                    }

                    if (HasHoverCell)
                    {
                        // PREDICTED YIELD at whatever the cursor is over — the honest number, so hovering
                        // a hot spot visibly out-earns hovering cold rock, on every world.
                        sb.Append($"\n<color=#9FB4C8>({hoverCell.x},{hoverCell.y})</color> ");
                        sb.Append($"<b>{SurfaceBuildManager.PredictedYield(body, selected.Value, hoverCell.x, hoverCell.y, rotation)}</b>");
                        string under = UnderwaterNote(new[] { hoverCell }, info);
                        if (under != null) sb.Append($"\n{under}");
                        string zone = RangeNote(new[] { hoverCell }, info);
                        if (zone != null) sb.Append($"\n{zone}");

                        // 2026-12-14 Index 2.0: the multiplier this footprint would get ("Mineral x1.15
                        // (best spot)"), the race's ground as its own line, and the two multiplied — the
                        // figures above already include both (SurfaceBuildManager.PredictedYield).
                        if (info.index != SurfaceIndexKind.None || RaceResources.Produces(info))
                        {
                            float e = SurfaceBuildManager.EfficiencyAt(body, selected.Value, hoverCell.x, hoverCell.y, rotation);
                            var foot = SurfaceBuildingDatabase.Footprint(selected.Value, hoverCell.x, hoverCell.y, rotation);
                            sb.Append(Index2.SiteText(body, info, foot, e));
                            // Absolute AND relative: what it yields, and how that ranks on THIS world —
                            // because on a poor world the best available site is still worth knowing.
                            if (info.index != SurfaceIndexKind.None && Index2.Exists(body, info.index))
                            {
                                float pct = SurfaceIndex.Percentile(body, info.index, hoverCell.x, hoverCell.y);
                                sb.Append($" <size=10><color=#9FB4C8>· better than {pct * 100f:F0}% of this world</color></size>");
                            }
                        }

                        // A drawn class has nothing to say about a single hovered cell yet — the shape
                        // does not exist until the drag does, and "Left-click to build" would be a
                        // straight lie about a control that starts a drag rather than building anything.
                        if (IsDrawn(info))
                            sb.Append("   <color=#4DFF6E>Press and drag</color>");
                        else
                            sb.Append(hoverValid
                                ? "   <color=#4DFF6E>Left-click to build</color>"
                                : $"   <color=#FF6659>{HoverWhy()}</color>");
                    }
                    else if (!string.IsNullOrEmpty(info.siteRequirement))
                        sb.Append($"\n<color=#C9A94D>{info.siteRequirement}</color>");

                    statusText.text = sb.ToString();
                }
                break;
            case Tab.Survey:
                // BOTH overlays can be up at once now, so the status line ACCUMULATES rather than
                // branching. The old `if power / else index` meant switching the grid on left the index
                // ramp on screen with no legend and no description — a coloured map and nothing saying
                // what the colours were.
                {
                    var sur = new System.Text.StringBuilder();

                    var activeIndex = TopIndex();
                    if (activeIndex != SurfaceIndexKind.None)
                    {
                        sur.Append($"<b>{SurfaceIndex.Name(activeIndex)}</b> — {SurfaceIndex.Describe(activeIndex)}");

                        // The Weather index is the one whose ceiling is a fact about the WHOLE WORLD
                        // rather than about any tile — an airless world's map is uniformly black, and
                        // without this the player is left to guess whether that means "nowhere is windy"
                        // or "this world has no air". Say which.
                        if (activeIndex == SurfaceIndexKind.Wind)
                            sur.Append($"  <color=#9FB4C8>·</color> <b>{SurfaceIndex.WeatherLabel(body)}</b> " +
                                       $"<size=10><color=#9FB4C8>at {body.atmospheres:0.#} atmospheres</color></size>");

                        // ...and for Geothermal, whose map is decided by two facts about the whole world:
                        // whether it has plates at all, and how strong its volcanic hotspots are. A world
                        // with neither shows an empty map, and "there is nothing here" and "there will
                        // never be anything here" are answers a player has to be able to tell apart
                        // before deciding whether to bring a science ship back.
                        if (activeIndex == SurfaceIndexKind.Geothermal)
                            sur.Append($"  <color=#9FB4C8>·</color> <b>{GeothermalMap.Label(body)}</b>");

                        // Same for Solar, where pressure sets a hard ceiling on the best tile.
                        if (activeIndex == SurfaceIndexKind.Solar)
                        {
                            // The sum, laid out: what the orbit allows, what the air takes, what flat ground
                            // at the datum is left with. Height then moves each tile from there.
                            float region = SurfaceIndex.SolarRegionMax(body);
                            float air = SurfaceIndex.SolarAirLoss(body);
                            float flat = SurfaceIndex.SolarSurfaceMax(body);
                            string hex = ColorUtility.ToHtmlStringRGB(flat >= SurfaceIndex.Floor(SurfaceIndexKind.Solar) ? UITheme.Good : flat > 0f ? UITheme.Accent : UITheme.Bad);
                            sur.Append($"  <color=#9FB4C8>·</color> <color=#{hex}><b>{flat * 100f:F0}% at the datum</b></color> " +
                                       $"<size=10><color=#9FB4C8>(orbit {region * 100f:F0}% - air {air * 100f:F0}%; ±10 per 1,500 m" +
                                       $"{(body.tidallyLocked ? "; night side dark" : "")})</color></size>");
                        }

                        // The player's race's leaning on this ground (2026-12-14, RaceResources / RaceWays):
                        // "Pyrothian: Heart Vent +25%".
                        string raceTag = RaceResources.IndexTag(activeIndex);
                        if (raceTag.Length > 0) sur.Append($"  <color=#9FB4C8>·</color> <size=10>{raceTag}</size>");
                    }

                    // The Tectonic Plates view's key (2026-12-14, outline §7).
                    if (IndexToggles.PlatesOn(body) && IndexToggles.PlatesAvailable(body))
                    {
                        if (sur.Length > 0) sur.Append('\n');
                        sur.Append("<b>Tectonic Plates</b> — <color=#FF5A48>red</color> margins press together, " +
                                   "<color=#5AA8FF>blue</color> pull apart, <color=#C878FF>violet</color> slide past; " +
                                   "<size=10><color=#9FB4C8>brighter = working harder = hotter Geothermal ground. Arrows: each plate's push.</color></size>");
                    }

                    if (showPowerOverlay)
                    {
                        if (sur.Length > 0) sur.Append('\n');

                        var nets = PowerGrid.Nets(body);
                        if (nets.Count == 0)
                        {
                            sur.Append("<color=#FFBF4D>No power on this world.</color> <size=10><color=#9FB4C8>" +
                                       "The map is dark because there is no grid on it — build a plant from the Build tab.</color></size>");
                        }
                        else
                        {
                            float gen = PowerGrid.TotalGeneration(body), draw = PowerGrid.TotalDraw(body);
                            string hex = ColorUtility.ToHtmlStringRGB(gen >= draw ? UITheme.Good : UITheme.Bad);
                            sur.Append("<color=#F5F58C>■</color> grid   <color=#4DC8FF>■</color> plants & relays");
                            sur.Append($"   ·   <b>{gen:0.0}</b> made, <b>{draw:0.0}</b> drawn, ");
                            sur.Append($"<color=#{hex}><b>{(gen - draw >= 0f ? "+" : "")}{gen - draw:0.0}/s</b></color>");
                            if (HasHoverCell)
                            {
                                var n = PowerGrid.NetAt(body, hoverCell.x, hoverCell.y);
                                sur.Append($"\n<color=#9FB4C8>({hoverCell.x},{hoverCell.y})</color> ");
                                sur.Append(n == null
                                    ? "<color=#FF6659>dark — no grid reaches this tile</color>"
                                    : $"<color=#F5F58C>on Grid {n.index}</color> <size=10><color=#9FB4C8>· {PowerGrid.SupplyLabel(n)}</color></size>");
                            }
                        }
                    }

                    if (sur.Length == 0)
                        sur.Append("<color=#9FB4C8>Pick an index and/or the power grid on the right to overlay them on the map.</color>");

                    statusText.text = sur.ToString();
                }
                break;
            default:
                statusText.text = body.Surveyed
                    ? "<color=#9FB4C8>Surveyed. Use the Build tab to develop the surface, or Survey to see where things belong.</color>"
                    : "<color=#FFBF4D>This world is unsurveyed — send a ship to map it before building on it.</color>";
                break;
        }
    }

    // ============================================================================================
    // THE PLACEMENT MODE INDICATOR
    //
    // A short, loud line saying which mode the window is in, what is being placed, and the two ways out.
    // It replaces the detailed readout that used to live here, all of which has moved to the cursor.
    //
    // It says the SIZE as well, because the floating counter on the map only shows progress toward the
    // minimum and clamps there — past the minimum the only place the real tile count appears is here and
    // on the Confirm panel.
    // ============================================================================================
    string PlacementModeBanner()
    {
        var info = SurfaceBuildingDatabase.Get(selected.Value);
        string hex = ColorUtility.ToHtmlStringRGB(Vivid(info.color));
        var sb = new System.Text.StringBuilder();

        sb.Append($"<color=#4DFF6E><b>PLACEMENT MODE</b></color>  <color=#{hex}>•</color> <b>{info.name}</b>");

        int tiles = BuildPlacement.IsFor(body) ? BuildPlacement.Tiles : 0;
        if (tiles == 0)
        {
            string how = PaintHowText(info);   // brush or Area fill, per the toolbox toggle (PlanetViewToolbox.cs)
            sb.Append($"  <size=10><color=#9FB4C8>{how}</color></size>");

            // The offer the merge rule makes, said out loud. The coloured cells around a standing farm
            // are meaningless if nobody has told the player what they are.
            int sites = BuildPlacement.IsFor(body) ? BuildPlacement.ExpansionSites().Count : 0;
            if (sites > 0)
                sb.Append($"  <size=10><color=#{hex}>•</color><color=#9FB4C8> the tinted ground is where you " +
                          $"could extend a {info.name.ToLower()} you already have, instead of starting another</color></size>");
        }
        else
        {
            BuildPlacement.Cost(out int m, out int e);
            bool met = BuildPlacement.MeetsMinimum;
            string mh = ColorUtility.ToHtmlStringRGB(met ? UITheme.Good : UITheme.Bad);
            sb.Append($"  <color=#{mh}><b>{tiles} tile{(tiles == 1 ? "" : "s")}</b></color>");
            sb.Append($" <color=#9FB4C8>· {ResourceIcons.Price(m, e, SpeciesCosts.KindForTiles(tiles))}</color>");
            sb.Append(met
                ? "  <size=10><color=#9FB4C8>Release to build it.</color></size>"
                : $"  <size=10><color=#FF6659>needs {BuildPlacement.MinTiles - BuildPlacement.MergedTiles} more</color></size>");
        }

        // The one thing the player must always be able to find: the way out.
        sb.Append(tiles > 0
            ? "\n<size=10><color=#9FB4C8>Esc clears the shape · Esc again puts the structure down · right-click or Cancel does both</color></size>"
            : "\n<size=10><color=#9FB4C8>Right-click or Esc puts the structure down</color></size>");

        // AT THE CEILING. Said here as well as at the tile, because the tile label fades and this does
        // not: a player who stopped painting a while ago and is wondering why the shape will not grow
        // should not have to try again to be told.
        if (BuildPlacement.IsFor(body) && BuildPlacement.AtResourceCeiling)
            sb.Append($"   <color=#FF6659><b>At your limit</b> — {tiles + 1} tiles would {BuildPlacement.ShortfallFor(tiles + 1)}</color>");

        return sb.ToString();
    }

    /// The demolition equivalent of PlacementModeBanner.
    string DemolitionModeBanner()
    {
        var sb = new System.Text.StringBuilder();
        sb.Append("<color=#FF6659><b>DEMOLITION MODE</b></color>");

        int tiles = BuildDemolition.Tiles;
        if (tiles == 0)
        {
            sb.Append("  <size=10><color=#9FB4C8>left-drag over built tiles or construction sites to select them · " +
                      "right-drag to un-select · nothing comes down until you confirm</color></size>");
            sb.Append($"\n<size=10><color=#9FB4C8>Refunds: unfinished sites give back everything paid · fully built structures " +
                      $"{SurfaceBuildManager.DemolishRefund * 100f:F0}% (rounded up)</color></size>");
            sb.Append("\n<size=10><color=#9FB4C8>Esc, X or right-click leaves the mode · fixed structures (spaceport, shipyard, capitol) come down whole</color></size>");
            return sb.ToString();
        }

        DemolitionStats(out int m, out int e, out int split, out int extra, out int destroyed);

        sb.Append($"  <b>{tiles} tile{(tiles == 1 ? "" : "s")}</b> selected");
        sb.Append($" <color=#9FB4C8>· {m}m {e}e back</color>");
        if (destroyed > 0)
            sb.Append($"  <color=#FFBF4D>{destroyed} structure{(destroyed == 1 ? "" : "s")} removed outright</color>");
        if (split > 0)
            sb.Append($"  <color=#FFBF4D>{split} will split into {split + extra}</color>");

        sb.Append("\n<size=10><color=#9FB4C8>Esc clears the selection · Esc again leaves the mode</color></size>");
        return sb.ToString();
    }

    // ============================================================================================
    // WHAT THE CURSOR WINDOW SAYS WHILE PLACING
    //
    // The whole siting decision, at the mouse: what this tile would yield, how good the ground is both
    // absolutely and relative to the rest of the world, whether the grid reaches, and what the building
    // as drawn so far costs. This is the readout that used to be under the map.
    //
    // It keeps the plain tile readout at the top — biome, ore, temperature — because that is context for
    // the numbers below it and losing it would make Placement Mode strictly less informative than idly
    // hovering.
    // ============================================================================================
    /// The cursor window while a FIXED-footprint structure (capitol, spaceport, shipyard) is held: the
    /// tile, and only the index that structure is sited by — the same rule as PlacementHoverText.
    string HeldHoverText(int x, int y)
    {
        var info = SurfaceBuildingDatabase.Get(selected.Value);
        var sb = new System.Text.StringBuilder();
        sb.Append(TileHoverText(body, x, y, info.index, placing: true));
        AppendHeldIndex(sb, info, x, y);

        // The verdict for this spot, then — only when it could go here — what the grid will do to it.
        sb.Append(HoverVerdict(x, y));
        if (hoverValid && info.drawMode == BuildDrawMode.Fixed)
        {
            string pw = SurfaceBuildManager.PowerWarning(body, info,
                SurfaceBuildingDatabase.Footprint(selected.Value, x, y, rotation));
            if (pw != null) sb.Append($"\n<size=10><color=#{ColorUtility.ToHtmlStringRGB(UITheme.Warn)}>{pw}</color></size>");
        }
        sb.Append($"\n<size=10><color=#9FB4C8>{ControlsHint(info)}</color></size>");
        return sb.ToString();
    }

    string PlacementHoverText(int x, int y)
    {
        var info = SurfaceBuildingDatabase.Get(selected.Value);
        var sb = new System.Text.StringBuilder();

        // `placing`: no list of the OTHER indexes (2026-10-09). A farm's cursor window used to quote
        // the tile's Solar, Weather and Hydro too; only the index this building runs on is a reason to
        // put it here, and it gets its own line below.
        sb.Append(TileHoverText(body, x, y, info.index, placing: true));
        AppendHeldIndex(sb, info, x, y);
        // Directly under the index figure, because the index is usually the reason: "Mineral Index 34%"
        // and then "Can't build here: needs 70%" read as one thought.
        sb.Append(HoverVerdict(x, y));
        return AppendPlacementTail(sb, x, y);
    }

    /// The held structure's own index at this tile: its value, efficiency label and percentile.
    void AppendHeldIndex(System.Text.StringBuilder sb, SurfaceBuildingInfo info, int x, int y)
    {
        // ---- This tile, for this building ----
        if (info.index != SurfaceIndexKind.None)
        {
            if (SurfaceIndex.Unlocked(body, info.index))
            {
                // 2026-12-14 Index 2.0: this tile's multiplier, and the race's ground as a separate line.
                float v = SurfaceIndex.Get(body, info.index, x, y);
                sb.Append(Index2.SiteText(body, info, new List<Vector2Int> { new Vector2Int(x, y) }, SurfaceIndex.Productive(info.index, v)));
                if (Index2.Exists(body, info.index))
                {
                    float pct = SurfaceIndex.Percentile(body, info.index, x, y);
                    sb.Append($"\n<size=10><color=#9FB4C8>better than {pct * 100f:F0}% of this world</color></size>");
                }
            }
            else
                sb.Append($"\n<color=#C9A94D>{SurfaceIndex.Name(info.index)} not surveyed — " +
                          $"{SurfaceIndex.LockReason(body, info.index)}</color>");
        }
    }

    string AppendPlacementTail(System.Text.StringBuilder sb, int x, int y)
    {
        // ---- What it would produce, sited here ----
        // Quoted for a SINGLE tile of this class, because that is the honest answer to "what does this
        // tile give me": the drawn building's total is the sum over its cells and is on the Confirm
        // panel. PredictedYield takes an origin and a rotation, which for a one-cell question is this
        // cell and no rotation.
        string yield = SurfaceBuildManager.PredictedYield(body, selected.Value, x, y, 0);
        if (!string.IsNullOrEmpty(yield) && yield != "no direct output")
            sb.Append($"\n<size=10><color=#9FB4C8>per tile here:</color></size> <b>{yield}</b>");

        // ---- Would this join something already standing? ----
        //
        // Said BEFORE the first tile as well as after, because "this will become part of that farm
        // rather than a new one" changes the decision: the merged building's efficiency is area-weighted
        // across both, so extending a good farm onto poor ground drags it down and the player deserves
        // to know that at the moment they are choosing where to start.
        var joining = BuildPlacement.Expanding
                   ?? SurfaceBuildManager.ExpansionTargetAt(body, selected.Value, new Vector2Int(x, y));
        if (joining != null)
        {
            sb.Append($"\n<color=#4DFF6E>Joins the {joining.Info.name.ToLower()} here</color> " +
                      $"<size=10><color=#9FB4C8>({joining.TileCount} tiles, {Index2.Sited(joining)})</color></size>");
        }

        // ---- The building as drawn so far ----
        if (BuildPlacement.IsFor(body) && BuildPlacement.Tiles > 0)
        {
            int tiles = BuildPlacement.Tiles;
            BuildPlacement.Cost(out int m, out int e);
            bool met = BuildPlacement.MeetsMinimum;
            string mh = ColorUtility.ToHtmlStringRGB(met ? UITheme.Good : UITheme.Bad);

            // A plain tile count — the old "2/3" fraction is gone (2026-12-09); only a shape still short of
            // its minimum says so, in red.
            sb.Append($"\n<color=#{mh}>{tiles} tile{(tiles == 1 ? "" : "s")}</color>");
            if (!met) sb.Append($" <color=#FF6659>needs {BuildPlacement.MinTiles - BuildPlacement.MergedTiles} more</color>");

            // THE RUNNING TOTAL, which is the number the player is actually spending. Red the moment the
            // next tile is out of reach, so the limit is visible before it is hit rather than only when
            // the brush stops responding.
            string ch = ColorUtility.ToHtmlStringRGB(
                BuildPlacement.AtResourceCeiling ? UITheme.Bad : UITheme.SubText);
            sb.Append($"  <color=#{ch}><b>{ResourceIcons.Price(m, e, SpeciesCosts.KindForTiles(tiles))}</b></color>");

            if (BuildPlacement.AtResourceCeiling)
                sb.Append($"\n<color=#FF6659><b>Cannot afford another tile</b> — {BuildPlacement.ShortfallFor(tiles + 1)}</color>");
        }
        else
        {
            // A 2x2-minimum class stamped by the brush (PlanetViewToolbox.cs): each stamp's price.
            var stampInfo = SurfaceBuildingDatabase.Get(selected.Value);
            if (StampsFootprint(stampInfo))
            {
                SurfaceBuildManager.MinimumCost(stampInfo, out int stampM, out int stampE);
                int ss = StampSide(stampInfo);
                sb.Append($"\n<size=10><color=#9FB4C8>each {ss}x{ss}:</color></size> <b>{ResourceIcons.Price(stampM, stampE, SpeciesCosts.KindFor(stampInfo))}</b>");
            }
        }

        sb.Append($"\n<size=10><color=#9FB4C8>{ControlsHint(SurfaceBuildingDatabase.Get(selected.Value))}</color></size>");
        return sb.ToString();
    }

    /// The cursor window in Demolition Mode: what is under the mouse, and what taking it would do.
    string DemolitionHoverText(int x, int y)
    {
        var sb = new System.Text.StringBuilder();
        sb.Append(TileHoverText(body, x, y));

        var hit = SurfaceBuildManager.At(body, x, y);
        var site = hit == null ? SurfaceBuildQueue.JobAt(body, x, y) : null;
        if (hit == null && site != null)
        {
            // NOT FULLY BUILT: comes down whole, and gives back everything that was paid.
            var sinfo = SurfaceBuildingDatabase.Get(site.type);
            string shex = ColorUtility.ToHtmlStringRGB(Vivid(sinfo != null ? sinfo.color : Color.white));
            sb.Append($"\n<color=#{shex}>•</color> <b>{(sinfo != null ? sinfo.name : "Construction")}</b> " +
                      $"<size=10><color=#9FB4C8>under construction · {site.Progress * 100f:F0}% · {site.Tiles} tiles</color></size>");
            sb.Append($"\n<color=#4DFF6E>Not finished — full refund:</color> {ResourceIcons.Refund(site.metalPaid, site.energyPaid, site.Kind)}");
        }
        else if (hit == null)
            sb.Append("\n<size=10><color=#9FB4C8>nothing built here</color></size>");
        else
        {
            var info = hit.Info;
            string hex = ColorUtility.ToHtmlStringRGB(Vivid(info.color));
            sb.Append($"\n<color=#{hex}>•</color> <b>{info.name}</b> " +
                      $"<size=10><color=#9FB4C8>Lv{hit.level} · {hit.TileCount} tiles</color></size>");
            // What taking the WHOLE structure would give back: 85% of its cost, rounded up per resource.
            SurfaceBuildManager.RefundOfCut(hit, hit.TileCount, 0, out int wm, out int we);
            sb.Append($"\n<size=10><color=#9FB4C8>Fully built — whole structure refunds " +
                      $"{SurfaceBuildManager.DemolishRefund * 100f:F0}%:</color> <color=#4DFF6E>{ResourceIcons.Refund(wm, we, SpeciesCosts.StandingRefundKind(hit.Type, hit.TileCount))}</color></size>");

            // WHAT REMOVING THIS TILE ALONE WOULD DO — the live version of the split warning, so the
            // player can see a cut coming while they are still choosing where to make it rather than
            // being told about it by a dialog after the fact.
            var probe = new HashSet<Vector2Int>(BuildDemolition.Cells) { new Vector2Int(x, y) };
            int pieces = SurfaceBuildManager.WouldSplitInto(hit, probe);
            if (BuildDemolition.ComesDownWhole(hit))
                sb.Append("\n<color=#FFBF4D>A fixed structure — it comes down whole</color>");
            else if (pieces == 0)
                sb.Append("\n<color=#FFBF4D>Taking this removes the whole structure</color>");
            else if (pieces > 1)
                sb.Append($"\n<color=#FFBF4D>Taking this splits it into {pieces}</color>");
        }

        int tiles = BuildDemolition.Tiles;
        if (tiles > 0)
        {
            DemolitionStats(out int m, out int e, out _, out _, out _);
            sb.Append($"\n<color=#FF6659><b>{tiles} tile{(tiles == 1 ? "" : "s")} selected</b></color>" +
                      $" <color=#9FB4C8>· {m}m {e}e back</color>");
        }
        else
            sb.Append("\n<size=10><color=#9FB4C8>Left-drag to select · right-drag to un-select · Esc or X leaves</color></size>");

        return sb.ToString();
    }

    string HoverWhy()
    {
        if (!selected.HasValue || !HasHoverCell) return "";
        return hoverWhy ?? "";
    }

    // ---- Rebuild ----
    void Rebuild()
    {
        live.Clear();
        queueLive.Clear();
        queueHolder = null;   // destroyed with the rest of the panel below
        for (int i = sidePanel.childCount - 1; i >= 0; i--) Destroy(sidePanel.GetChild(i).gameObject);
        for (int i = tabStrip.childCount - 1; i >= 0; i--) Destroy(tabStrip.GetChild(i).gameObject);

        // Choosing a starting world: no tabs and no populated data, just the confirmation card
        // (PlanetViewChooseWorld.cs). Claim moves the step on, which is in the signature, so the normal
        // panel is built on the next frame.
        bool choosingCard = ChoosingPreview;
        if (!choosingCard) BuildTabStrip();
        if (modifierBadges != null) modifierBadges.SetBody(body);
        if (choosingCard) BuildChoosePanel();
        else switch (tab)
        {
            case Tab.Overview: BuildOverviewPanel(); break;
            case Tab.Build: BuildBuildPanel(); break;
            case Tab.Survey: BuildSurveyPanel(); break;
            case Tab.Orbit: BuildOrbitPanel(); break;
            case Tab.Terrain: BuildTerrainPanel(); break;
            case Tab.Terraform: BuildTerraformPanel(); break;
        }

        RefreshOverlay();
        DrawPieces();
        RefreshSiteMarkers();
        if (tab != Tab.Build) ClearGhost();

        // Everything is now drawn from the current queue and survey state; don't redo it next frame.
        queueSig = QueueSig();
        surveyMapKey = SurveyMapKey();
        overlayToggleVersion = IndexToggles.Version;
    }

    /// Two rows, four across (2026-10-09): Overview, Build, Survey, Orbit on top; Terraform first on the
    /// second row, then Terrain in Dev Mode only.
    static readonly Tab[] TabRowOne = { Tab.Overview, Tab.Build, Tab.Survey, Tab.Orbit };
    static readonly Tab[] TabRowTwo = { Tab.Terraform, Tab.Terrain };
    Transform tabRow1, tabRow2;

    Transform TabRow(string name)
    {
        var row = UIFactory.NewUI(tabStrip, name);
        var h = row.AddComponent<HorizontalLayoutGroup>();
        h.spacing = 4; h.childControlWidth = true; h.childControlHeight = true;
        h.childForceExpandWidth = false; h.childForceExpandHeight = true;
        h.childAlignment = TextAnchor.MiddleLeft;
        var le = row.AddComponent<LayoutElement>();
        le.preferredHeight = TabRowHeight; le.minHeight = TabRowHeight; le.flexibleHeight = 0f;
        return row.transform;
    }

    void BuildTabStrip()
    {
        tabRow1 = TabRow("TabRow1");
        tabRow2 = TabRow("TabRow2");
        var order = new List<Tab>(TabRowOne);
        order.AddRange(TabRowTwo);
        foreach (Tab t in order)
        {
            // The terrain editor doesn't exist outside Dev Mode — greying it would advertise a sandbox
            // tool to a player who can never use it. Every other tab is a real feature they can unlock,
            // so those stay visible and explain themselves.
            if (t == Tab.Terrain && !GameMode.DevMode) continue;

            var captured = t;
            bool active = t == tab;
            bool open = TabAvailable(t, out string why);
            Transform rowParent = System.Array.IndexOf(TabRowOne, t) >= 0 ? tabRow1 : tabRow2;

            var btn = UIFactory.Button(rowParent, t.ToString(), () =>
            {
                if (!TabAvailable(captured, out _)) return;
                tab = captured;
                // Leaving the Build tab ends Placement Mode. The spec asks for other UI to be locked out
                // while placing; disabling the tabs outright would be the literal reading and a trap —
                // a player who wants to go and check the Survey map should not have to hunt for the exit
                // first. Leaving CANCELS instead, which costs nothing (nothing is spent until Confirm)
                // and cannot strand anyone in a mode.
                if (captured != Tab.Build)
                { selected = null; CancelPlace(); BuildPlacement.Cancel(); BuildDemolition.Cancel(); }
                lastSig = null;
            }, 22);
            btn.interactable = open;

            var le = btn.GetComponent<LayoutElement>();
            le.preferredWidth = 90; le.minWidth = 70; le.flexibleWidth = 0;

            // The active tab is state, not hover, so a persistent tint is correct here.
            var colors = btn.colors;
            colors.normalColor = active ? UITheme.ButtonActive : UITheme.ButtonBg;
            colors.highlightedColor = colors.normalColor;
            colors.selectedColor = colors.normalColor;
            btn.colors = colors;
            var lbl = btn.GetComponentInChildren<TMP_Text>();
            if (lbl != null)
            {
                lbl.fontSize = UITheme.SmallSize;
                lbl.color = !open ? new Color(0.45f, 0.52f, 0.62f) : active ? Color.white : UITheme.SubText;
            }

            // The reason lives on the tab itself, so it's there when you go looking for it rather than
            // only in a status line you have to already be reading.
            if (!open && why != null) UIFactory.Tooltip(btn.gameObject, $"{t} — {why}");

            // The opening's "!" on the Build tab itself while the player is elsewhere, so the trail of
            // markers starts at the first thing they have to click.
            if (t == Tab.Build && !active && open &&
                (HomeworldOnboarding.TargetOn(body).HasValue || HomeworldOnboarding.AwaitingCapitol(body)))
                AlertMarker.Attach(btn.transform as RectTransform);
        }

        // THE CAPITOL PROMPT, beside the tabs under the map (2026-10-09): the one instruction that matters
        // on the first visit to the new homeworld, where the eye already is rather than in a banner.
        if (HomeworldOnboarding.AwaitingCapitol(body))
        {
            var box = UIFactory.Panel(tabRow2, "CapitolPrompt", new Color(0.10f, 0.08f, 0.02f, 0.92f));
            box.raycastTarget = false;
            var ol = box.gameObject.AddComponent<Outline>();
            ol.effectColor = new Color(1f, 0.85f, 0.2f, 0.9f);
            ol.effectDistance = new Vector2(1.2f, -1.2f);
            var ble = box.gameObject.AddComponent<LayoutElement>();
            ble.preferredWidth = 360f; ble.minWidth = 220f; ble.flexibleWidth = 0f;
            var txt = UIFactory.Text(box.transform, "Choose where to place your <b>Capital</b> — Build > Civil > Planet Capitol",
                                     UITheme.SmallSize, new Color(1f, 0.9f, 0.55f), TextAlignmentOptions.Center);
            txt.raycastTarget = false;
            UIFactory.Stretch(txt.rectTransform, 6, 6, 2, 2);
        }
    }

    // ---------------- OVERVIEW ----------------
    // What this world IS, and — for a world you own — how its colony is doing. The Society/Production
    // summary (population, cities, development, objectives) and the research-centre ladder were folded in
    // here from the retired "Colony" and Inspector windows. The shipyard, being a space construct, went
    // to the Orbit tab instead (Raptok's mapping); the research centre is ground infrastructure, so its
    // upgrade stays on this colony-side tab.
    void BuildOverviewPanel()
    {
        Header("THIS WORLD");
        var card = Card();
        Stat(card, "Name", () => body.name);
        Stat(card, "Type", () => TerraformDiagnosis.Pretty(body));
        WorldExplanationPanel.TooltipOnLastRow(card, body);
        // The conditionals MUST be parenthesised: inside an interpolation hole a bare ':' is parsed as
        // the start of a format specifier, not as part of a ternary.
        Stat(card, "Surface", () => $"{(body.surface != null ? body.surface.width : 0)} × {(body.surface != null ? body.surface.height : 0)} tiles");
        Stat(card, "Mass", () => MassWord(body.mass));
        // Beside Mass, because Mass is what SETS it — one atmosphere per unit of mass, halved without a
        // magnetic field. Putting them next to each other is what makes that relationship legible
        // without a tooltip explaining it.
        Stat(card, "Atmospheres", () =>
        {
            string suit = "";
            var sp = SpeciesManager.Current;
            if (sp != null && body.atmospheres > 0.01f)
            {
                float fit = sp.AtmosphereSuitability(body.atmospheres);
                if (fit < 0.999f)
                    suit = body.atmospheres < sp.minAtmospheres
                        ? $" <color=#FFBF4D>· too thin for {sp.name}</color>"
                        : $" <color=#FFBF4D>· too dense for {sp.name}</color>";
            }
            return $"{body.atmospheres:0.#} <size=10><color=#9FB4C8>({AtmosphereRules.Describe(body)})</color></size>{suit}";
        });
        Stat(card, "Magnetic field", () => body.hasMagneticField
            ? "<color=#4DFF6E>Yes</color>"
            : $"<color=#FF8F5C>No</color> <size=10><color=#9FB4C8>— ceiling halved to {AtmosphereRules.Ceiling(body):0.#}</color></size>");
        Stat(card, "Owner", () =>
        {
            string hex = "#" + ColorUtility.ToHtmlStringRGB(FactionManager.OwnerColor(body.owner));
            return $"<color={hex}>{FactionManager.OwnerLabel(body.owner)}</color>";
        });
        Stat(card, "Habitability", () => $"<color={Habitability.ScoreColorHex(body.habitability)}>{body.habitability:F0}%</color> for {SpeciesManager.Current.name}");

        // The direct "establish city" path the Colony/Production windows offered for an owned world.
        BuildOwnershipSection();

        Header("CLIMATE & WEATHER");
        var w = Card();
        var t = UIFactory.WrapText(w, "", UITheme.SmallSize, UITheme.Text);
        live.Text(t, () => WeatherProse(body));

        // Why this world is the way it is — basic always, more with each survey level (WorldExplanation).
        Header(WorldExplanationPanel.Title);
        WorldExplanationPanel.Build(Card(), () => body, live);

        Header("DEVELOPMENT");
        var d = Card();
        var dt = UIFactory.WrapText(d, "", UITheme.SmallSize, UITheme.Text);
        live.Text(dt, () =>
        {
            int n = body.placedBuildings != null ? body.placedBuildings.Count : 0;
            float dens = SurfaceBuildManager.Density(body);
            return $"<b>{n}</b> structure(s) on the surface\nLand developed: <b>{dens * 100f:F0}%</b> of buildable ground";
        });

        Header("URBANISATION");
        Bar(d, () =>
        {
            float f = CityGrowth.UrbanFraction(body);
            return (f, $"{CityGrowth.UrbanLabel(body)} — {f * 100f:F0}% of the land is settled", UITheme.Accent);
        });
        var ut = UIFactory.WrapText(d, "", UITheme.SmallSize, UITheme.SubText);
        live.Text(ut, () =>
        {
            if (!GameConfig.OrganicCityGrowth)
                return "<color=#9FB4C8>Organic city growth is off — this world holds only what you place on it.</color>";
            if (body.owner != FactionManager.Player) return "";

            float live01 = CityGrowth.Liveability(body);
            if (live01 <= 0.01f)
                return $"<color=#FFBF4D>At {body.habitability:F0}% habitability nobody will settle here on their own.</color> " +
                       $"Terraform it past {Colony.FoundThreshold:F0}% and the population will start spreading.";

            int have = CityGrowth.CountSettlements(body);
            int cap = CityGrowth.MaxSettlements(body);
            string ceiling = CityGrowth.MaxTier(body) == 3 ? "full cities"
                           : CityGrowth.MaxTier(body) == 2 ? "towns" : "small settlements";
            return $"{have}/{cap} settlements · this world can grow <b>{ceiling}</b>\n" +
                   $"<size=10><color=#9FB4C8>At {body.habitability:F0}% habitability, a new one roughly every " +
                   $"{GameCalendar.Duration(CityGrowth.SpawnInterval(body))} once there are people to fill it.</color></size>";
        });

        // ---- Society & Production (folded from the retired Colony window) ----
        // Only for a world you own: population, cities and the objectives that establish a colony are
        // meaningless on somebody else's planet or a dead rock.
        if (body.owner == FactionManager.Player)
        {
            // ---- SOCIETY AND SATISFACTION NEED SOMEBODY TO BE SATISFIED ----
            //
            // Claimed is not settled (Claim.StageOf draws exactly that line), and everything under these
            // two headings is about people: how many, how they feel, and what that does to the birth
            // rate. On a claimed rock with nobody on it the panel reported a population of nobody and
            // then explained, factor by factor, how content that nobody was — a satisfaction percentage
            // for an empty world, on the screen the player uses to check whether the world is empty.
            //
            // CAPABILITY and OBJECTIVES below stay: "no food, no power, no research" is a true statement
            // about a bare claim, and the objectives list is the road out of being one.
            if (!Claim.IsSettled(body))
            {
                Header("SOCIETY");
                Note(Card(), "This world is <b>yours, but nobody lives on it</b>. Land a colony ship to found a " +
                             "settlement; population and satisfaction " +
                             "start once there is someone here to count.");
            }
            else
            {
                Header("SOCIETY");
                var soc = Card();
                Stat(soc, "Population", () => $"{Population.Format(body.population)} <color=#9FB4C8>of {Population.Format(Colony.PopTarget(body))} capacity</color>");
                Stat(soc, "Cities", () => body.cities.ToString());
                Stat(soc, "Development", () => $"<b>{Colony.ClaimProgress(body) * 100f:F0}%</b>" +
                    (Colony.IsFullyEstablished(body) ? "  <color=#4DFF6E>fully established</color>" : ""));
                Bar(soc, () =>
                {
                    int popCap = Colony.PopTarget(body);
                    float f = popCap > 0 ? body.population / (float)popCap : 0f;
                    var c = f >= 1f ? UITheme.Bad : f > 0.9f ? UITheme.Warn : UITheme.Accent;
                    return (f, $"Population {body.population}/{popCap}", c);
                });
                // The three ceilings are shown apart: "capacity" is a min() of three different problems, and
                // the number alone doesn't say which one you have — land wants terraforming, housing wants
                // building, food wants farms.
                Stat(soc, "Land supports", () => Population.Format(Carrying.LandCap(body)));
                Stat(soc, "Housing for", () => Population.Format(Carrying.HousingCap(body)));
                Stat(soc, "Food", () => Carrying.FoodLine(body));

                // Satisfaction, with the full reasoning — an unhappy colony should say exactly what it's
                // unhappy about, and whether that's stalling its growth. Folded from the Inspector's Society tab.
                Header("SATISFACTION");
                Bar(sidePanel, () =>
                {
                    float sat = Satisfaction.For(body);
                    return (sat / 100f, $"{Satisfaction.Label(sat)} — {sat:F0}%", Satisfaction.Color(sat));
                });
                var breakdown = Card();
                var bt = UIFactory.WrapText(breakdown, "", UITheme.SmallSize, UITheme.Text);
                live.Text(bt, () =>
                {
                    var sb = new System.Text.StringBuilder();
                    foreach (var f in Satisfaction.Breakdown(body))
                    {
                        string hex = ColorUtility.ToHtmlStringRGB(f.delta >= 0f ? UITheme.Good : UITheme.Bad);
                        sb.AppendLine($"<color=#{hex}>{(f.delta >= 0f ? "+" : "")}{f.delta:F0}</color>  <b>{f.label}</b>  <color=#9FB4C8>{f.detail}</color>");
                    }
                    float mult = Satisfaction.GrowthMultiplier(body);
                    string stall = Population.StallReason(body, InfrastructureGrowth(body));
                    sb.AppendLine(stall != null
                        ? $"\n<color=#FF6659>Not growing — {stall}.</color>"
                        : $"\n<color=#9FB4C8>Birth rate ×{mult:0.00} from satisfaction · " +
                          $"{Population.Format(Mathf.RoundToInt(Population.BirthRate(body, InfrastructureGrowth(body)) * 60f))} per minute" +
                          $"{Population.Forecast(body, InfrastructureGrowth(body))}</color>");
                    return sb.ToString();
                });
            }

            // What this colony can actually DO — food/power/research/industry/housing counted across BOTH
            // colony facilities and surface structures. The Production tab's rollup, folded here.
            Header("CAPABILITY");
            var capCard = Card();
            var ct = UIFactory.WrapText(capCard, "", UITheme.SmallSize, UITheme.Text);
            live.Text(ct, () =>
            {
                int food = ColonyFacilities.FoodSources(body);
                int power = ColonyFacilities.PowerSources(body);
                int res = ColonyFacilities.ResearchSources(body);
                int ind = ColonyFacilities.IndustrySources(body);
                int hou = ColonyFacilities.HousingSources(body);
                string F(int n, string good, string bad) =>
                    n > 0 ? $"<color=#4DFF6E>{good}</color>" : $"<color=#FF7A6E>{bad}</color>";
                return $"{F(food, $"{food} food source(s)", "no food")}  ·  {F(power, $"{power} generator(s)", "no power")}\n" +
                       $"{F(res, $"{res} research tier(s)", "no research")}  ·  {F(ind, $"{ind} industry tier(s)", "no industry")}  ·  " +
                       $"{F(hou, $"{hou} housing", "no housing")}";
            });

            Header("OBJECTIVES TO FULLY ESTABLISH");
            var obj = Card();
            var ot = UIFactory.WrapText(obj, "", UITheme.SmallSize, UITheme.Text);
            live.Text(ot, () =>
            {
                var sb = new System.Text.StringBuilder();
                foreach (var o in Colony.Objectives(body))
                    sb.AppendLine($"{(o.done ? "<color=#4DFF6E>[x]</color>" : "<color=#FF7A6E>[ ]</color>")} {o.label}  <color=#9FB4C8>({o.detail})</color>");
                return sb.ToString().TrimEnd();
            });

            BuildResearchCentreSection();
        }

        Header("SURVEY STATE");
        var s = Card();
        var st = UIFactory.WrapText(s, "", UITheme.SmallSize, UITheme.Text);
        live.Text(st, () =>
        {
            if (!body.Surveyed) return $"<color=#FFBF4D>Unsurveyed — {body.explorationProgress * 100f:F0}% mapped.</color> Send a ship to map it.";
            if (!body.deepSurveyed) return "<color=#4DFF6E>Surveyed.</color> The Mineral Index is available.\n" +
                                          "<color=#FFBF4D>No deep survey yet</color> — send a research ship to study this world and unlock the Heat, Fertile and Weather indexes.";
            return "<color=#4DFF6E>Fully surveyed.</color> Every index overlay is available.";
        });

        // Restore the world's ORIGINAL look — the terrain seed and natural climate it generated with —
        // undoing however terraforming (or the Dev terrain sandbox) has remodelled its surface. The world's
        // structures, ownership, population and terraform PROJECT list are untouched; only the terrain
        // appearance snaps back to the planet you first found.
        Header("APPEARANCE");
        var ap = Card();
        Note(ap, "Make this world look the way it did when it was first generated. Its colony and terraforming " +
                 "progress stay; only the surface's appearance resets.");
        UIFactory.Button(ap, "Reset appearance to original", () =>
        {
            body.terrainSeed = body.naturalSeed;
            body.terrainParams = body.naturalParams;
            RegenerateTerrain();
            lastSig = null;   // rebuild so any dependent readouts refresh
        }, 26);
    }

    // The direct "establish city" founding an owned world can use. The claim/settle road that stood here
    // went 2026-12-13: the player no longer claims worlds; a colony ship settles them (a ship order, from
    // the right-click menu with the ship selected).
    void BuildOwnershipSection()
    {
        var b = body;
        var mgr = ColonyManager.Instance;

        // An owned world without a city can found one directly (a home moon, say) — the Colony/Production
        // windows' "Establish City" path, kept alive now those windows are retired.
        if (mgr != null && b.owner == FactionManager.Player && !b.buildings.Contains((int)BuildingType.City))
        {
            var cityBtn = UIFactory.Button(sidePanel, "", () => { if (mgr.StartEstablishCity(b)) lastSig = null; }, 26);
            live.Button(cityBtn, () =>
            {
                bool can = mgr.CanEstablishCity(b, out string why);
                return (can, can ? $"Establish City ({ColonyManager.CityMetal}m {ColonyManager.CityEnergy}e, {GameMode.BuildTimeText(ColonyManager.CityBuildTime)})"
                                 : $"Establish City — {why}");
            });
        }
    }

    /// Jump to the Build tab with a category already selected.
    ///
    /// The panels that used to carry a "Build X" button for an abstract facility now carry one of these
    /// instead. The distinction matters: the old button BUILT something invisible, this one takes you to
    /// where you draw a real one. Refused on a world the Build tab is not open on (unowned, unsurveyed) —
    /// TabAvailable is the same gate the tab strip uses, so this can never strand the window on a tab
    /// that will not render.
    void GoToBuild(SurfaceBuildingCategory cat, string label)
    {
        if (!TabAvailable(Tab.Build, out string why))
        {
            Note($"<color=#C9A94D>{why}</color>");
            return;
        }

        UIFactory.Button(sidePanel, label, () =>
        {
            tab = Tab.Build;
            buildCategory = cat;
            lastSig = null;
        }, 26);
    }

    // The colony's total capacity to raise people — every building's popGrowthPerSec scaled by siting,
    // plus surface structures. Mirrors what ColonyManager feeds Population.BirthRate, so the readout and
    // the simulation can't disagree. Ported from the Inspector's Society tab.
    static float InfrastructureGrowth(CelestialBody b)
    {
        float g = 0f;
        foreach (int id in b.buildings) g += BuildingDatabase.Get((BuildingType)id).popGrowthPerSec;
        g += SurfaceBuildManager.PopGrowthPerSec(b);
        return g;
    }

    // The research-centre ladder, folded from the Colony window. A tier of research centre adds a point
    // of research CAPACITY (how many technologies can study at once). It's ground infrastructure, so it
    // lives on Overview rather than Orbit. If the world hasn't got one yet, offer to build one.
    void BuildResearchCentreSection()
    {
        var mgr = ColonyManager.Instance;
        Header("RESEARCH CENTRE");

        if (body.researchCenterLevel < 1)
        {
            var card = Card();
            // NO "BUILD RESEARCH CENTRE" BUTTON HERE ANY MORE.
            //
            // This used to start an ABSTRACT facility: a timer, and then a word in a list. Nothing stood
            // anywhere on the world, and the entire laboratory was the line of text above this one. A
            // Research Centre is now a structure you draw on the surface like any other, so the button
            // that conjured one out of nothing is gone and this points at the tab that actually builds it.
            Note(card, "No research centre here. Draw one on the surface from the <b>Build</b> tab " +
                       "(Science) — a campus scales with every tile you give it, and its tier is this " +
                       "world's research capacity.");
            GoToBuild(SurfaceBuildingCategory.Science, "Build a Research Centre »");
            return;
        }

        var rc = Card();
        Stat(rc, "Tier", () => $"Level <b>{body.researchCenterLevel}</b> / {Colony.MaxResearchCenterLevel}");
        Stat(rc, "Research capacity", () => $"<color=#8FD0FF><b>{ResearchCapacity.ForBody(body)}</b></color>");

        if (mgr != null && body.researchCenterLevel < Colony.MaxResearchCenterLevel)
        {
            int next = body.researchCenterLevel + 1;
            var btn = UIFactory.Button(rc, "", () => { if (mgr.StartLabUpgrade(body)) lastSig = null; }, 24);
            live.Button(btn, () =>
            {
                bool can = mgr.CanUpgradeLab(body, out string why, out _);
                return (can, can
                    ? $"Upgrade -> Lv{next} ({ColonyManager.LabUpgradeMetal(next)}m {ColonyManager.LabUpgradeEnergy(next)}e, {GameMode.BuildTimeText(ColonyManager.LabUpgradeTime(next))}) -> {ResearchCapacity.ForLevel(next)} capacity"
                    : $"Upgrade -> Lv{next} — {why}");
            });
        }
        else if (body.researchCenterLevel >= Colony.MaxResearchCenterLevel)
            UIFactory.WrapText(rc, "<color=#4DFF6E>At maximum tier.</color>", UITheme.SmallSize, UITheme.Good);
    }

    // ---------------- ORBIT ----------------
    // Space constructs and everything in dock or orbit around this world, folded from the retired Colony
    // window's shipyard controls and the Inspector's "Objects" tab (Raptok's mapping). The shipyard is
    // the headline: a tier of it is PARALLELISM — how many hulls it can hold on the stocks at once,
    // pooled with every other yard you own. Moons are NOT listed here; they get their own tabs under the
    // map (see the moon-tab work), so this is ships, stations and inbound traffic.
    void BuildOrbitPanel()
    {
        var mgr = ColonyManager.Instance;

        // Per-world orbit-ring visibility (the request's "click a planet, turn its orbit and its moons'
        // orbits off"). For a planet the toggle also hides every one of its moons' rings; for a moon it's
        // just that moon's own ring.
        Header("ORBIT DISPLAY");
        {
            bool isMoon = body.parentBody != null;
            var card = Card();
            UIFactory.Toggle(card,
                isMoon ? "Show this moon's orbit ring" : "Show this world's + its moons' orbit rings",
                body.showRing, on => SetPlanetOrbitRings(body, on));
            Note(card, isMoon
                ? "Hide the blue ring this moon traces around its planet."
                : "Hide the blue orbit ring for this world and all of its moons at once.");

            // The planet's orbital field (ZoomField.cs): the space its ships, stations and moons live
            // in. Always drawn in Dev Mode; this shows it in normal play too.
            if (ZoomFieldRules.IsHost(body))
            {
                UIFactory.Toggle(card, "Show orbital field", body.showZoomField, on => body.showZoomField = on);
                Note(card, "Everything inside this circle is in this world's orbit.");
            }
        }

        Header("SHIPYARD");
        if (body.shipyardLevel < 1)
        {
            var card = Card();
            // Same retirement as the research centre on Overview: the abstract "Build Shipyard" button
            // produced a number and no building. A yard is ground infrastructure with an orbital tether —
            // it is placed on the surface grid, in the Military category — so this points at the tab that
            // builds one rather than pretending to build it here.
            Note(card, "No shipyard on this world. A shipyard is where hulls are laid down; every one you " +
                       "own pools its build power. Place one on the surface from the <b>Build</b> tab (Military).");
            if (body.owner == FactionManager.Player)
                GoToBuild(SurfaceBuildingCategory.Military, "Build a Shipyard »");
        }
        else
        {
            var card = Card();
            Stat(card, "Tier", () => $"Level <b>{body.shipyardLevel}</b> / {Colony.MaxShipyardLevel}  <color=#9FB4C8>({Colony.ShipyardPerk(body.shipyardLevel)})</color>");
            Stat(card, "Build power", () => $"<color=#8FD0FF><b>{BuildPower.ForBody(body)}</b></color>" +
                (TechEffects.ShipyardPowerBonus > 0 ? $"  <color=#9FB4C8>(+{TechEffects.ShipyardPowerBonus} from research)</color>" : ""));

            // The tier/build-power readout above is informational and shows for any world (an enemy
            // yard's tier is intel). The interactive controls — upgrade and the build-ships link — are
            // gated to worlds you own, matching the "Build Shipyard" path and the retired Colony window.
            if (body.owner == FactionManager.Player)
            {
                if (mgr != null && body.shipyardLevel < Colony.MaxShipyardLevel)
                {
                    int next = body.shipyardLevel + 1;
                    var up = UIFactory.Button(card, "", () => { if (mgr.StartShipyardUpgrade(body)) lastSig = null; }, 24);
                    live.Button(up, () =>
                    {
                        bool can = mgr.CanUpgradeShipyard(body, out string why, out _);
                        return (can, can
                            ? $"Upgrade -> Lv{next} ({ColonyManager.ShipyardUpgradeMetal(next)}m {ColonyManager.ShipyardUpgradeEnergy(next)}e, {GameMode.BuildTimeText(ColonyManager.ShipyardUpgradeTime(next))}) -> {BuildPower.ForLevel(next)} build power"
                            : $"Upgrade -> Lv{next} — {why}");
                    });
                }
                else UIFactory.WrapText(card, "<color=#4DFF6E>This yard is at its maximum tier.</color>", UITheme.SmallSize, UITheme.Good);

                // Laying down hulls is the empire-wide Shipyard window's job (yards pool their power, so
                // the catalogue isn't per-world). Link straight to it rather than re-implementing stocks.
                UIFactory.Button(sidePanel, "Open Shipyard (build ships) »", () => ShipyardWindow.Instance?.Toggle(), 26);
            }
        }

        // ---- What's in orbit ----
        // Stations are infrastructure; ships are a fleet. Listed apart, like the Objects tab did, plus
        // what's inbound so you can see traffic before you decide anything.
        // Every ship in this world's orbit — docked here or at one of its moons, or holding inside its
        // orbital field — yours first, then any rival the fog lets you see, then stations. One list,
        // built by ShipRoster and drawn by ShipRosterUI, shared with the Inspector (2026-10-11).
        ShipRosterUI.OrbitSections(sidePanel, body, live, (p, t) => Header(t), (p, t) => Note(t));

        // Inbound, and only what the player can see coming: a rival fleet hidden by the fog must not be
        // announced here before it is drawn on the map.
        var inbound = new List<Unit>();
        if (UnitManager.Instance != null)
            foreach (var u in UnitManager.Instance.Units)
                if (u.status == UnitStatus.Traveling && u.travelTarget == body && VisibilityService.ShownToPlayer(u)) inbound.Add(u);
        if (inbound.Count > 0)
        {
            Header("INBOUND");
            foreach (var u in inbound)
            {
                var cap = u;
                var card = Card();
                var t = UIFactory.WrapText(card, "", UITheme.SmallSize, UITheme.SubText);
                live.Text(t, () => $"<b>{cap.name}</b> — arriving in {GameCalendar.Duration(Mathf.Max(0f, cap.travelDuration - cap.travelElapsed))}");
                UIFactory.Button(card, "Select »", () => UnitSelection.SelectOnly(cap), 22);
            }
        }
    }

    // Turn a world's orbit ring on/off, and — for a planet — all of its moons' rings with it. Writes the
    // body data (so it saves and survives re-visualization) and drives the live OrbitController.
    void SetPlanetOrbitRings(CelestialBody b, bool show)
    {
        if (b == null) return;
        ApplyOrbitRing(b, show);
        if (b.parentBody == null && b.moons != null)
            foreach (var m in b.moons) ApplyOrbitRing(m, show);
    }

    static void ApplyOrbitRing(CelestialBody b, bool show)
    {
        if (b == null) return;
        b.showRing = show;
        if (b.visualObject != null)
        {
            var oc = b.visualObject.GetComponent<OrbitController>();
            if (oc != null) oc.SetRingVisible(show);
        }
    }

    // (The Orbit tab's per-ship rows are ShipRosterUI.Row now, shared with the Inspector and the Fleet list.)

    static string SizeWord(int size)
    {
        if (size <= 4) return $"Tiny ({size})";
        if (size <= 7) return $"Small ({size})";
        if (size <= 11) return $"Medium ({size})";
        if (size <= 15) return $"Large ({size})";
        return $"Huge ({size})";
    }

    // The world's MASS VALUE as the player sees it — a descriptor plus the number (Earth-like ~2, gas
    // giants 10-40, moons/asteroids at or under 0.5). This replaces the old surfaceSize "size class" readout.
    static string MassWord(float mass)
    {
        // Against the Earth-relative scale: 1 IS Earth, so "Small" has to straddle it rather than sit
        // below it, and the old cuts (which assumed Earth was 2) called an Earth-mass world Small and a
        // 4-mass super-Earth Medium.
        string w = mass <= MassRules.AsteroidMax ? "Tiny"
                 : mass < 0.9f ? "Small"
                 : mass < 1.6f ? "Earth-sized"
                 : mass < 3f ? "Large"
                 : mass < WorldClassifier.GasGiantMassFloor ? "Super-Earth"
                 : "Giant";
        return $"{w} ({MassRules.Format(mass)})";
    }

    static string WeatherProse(CelestialBody b)
    {
        var sb = new System.Text.StringBuilder();
        // Against the rotation the generator actually produces (RotationRules: 0.4..40, dynamo line at
        // 12). The old cuts were 3 and 45, and neither could fire: nothing ever exceeded 45, and 3 only
        // caught the very deepest tidal locks — so a braked world with no magnetosphere and no air was
        // described as having "a steady day/night cycle".
        float spin = Mathf.Abs(b.spinSpeed);
        float dayLength = RotationRules.RotationPeriodDays(spin);
        sb.Append(spin < RotationRules.MagneticFieldSpin
                    ? $"Turns once every {dayLength:0.#} days — one face bakes while the other freezes, and it is too slow to run a dynamo. "
                : spin > RotationRules.MaxSpin * 0.85f
                    ? $"A {dayLength:0.#}-day rotation; it spins violently and the storms never stop. "
                    : $"A steady {dayLength:0.#}-day cycle of day and night. ");
        sb.Append(Mathf.Abs(b.inclination) > 28f ? "Its severe axial tilt gives it savage seasons. " : "Mild seasons. ");
        // Read the water actually on the surface (its Water Level), not the disconnected Water resource
        // number — so a world covered in ocean tiles never reads "bone dry".
        float waterLevel = PlanetTerrainGenerator.WaterLevelFromSeaLevel(b.terrainParams.SeaLevelOrNeutral);
        sb.Append(waterLevel < 0.15f ? "Bone dry — no weather to speak of. "
                : waterLevel > 0.6f ? "Wet, with heavy cloud and frequent storms. "
                : "Moderate moisture and weather. ");
        if (b.surfaceSize >= 14) sb.Append("Massive enough to hold a deep, heavy atmosphere.");
        else if (b.surfaceSize <= 4) sb.Append("Too small to hold much of an atmosphere at all.");
        return sb.ToString();
    }

    // ---------------- BUILD ----------------
    void BuildBuildPanel()
    {
        if (body.owner != FactionManager.Player)
        { Header("STRUCTURES"); Note("You can only build on worlds you own. Colonize this world first."); return; }
        if (!body.Surveyed)
        { Header("STRUCTURES"); Note("Survey this world before developing it."); return; }

        // THE QUEUE COMES FIRST, above the catalogue. What this world is already building is both more
        // urgent than what it could build — it is spending the Labor and holding the ground — and the
        // thing the player has come back to the tab to check on. Below the tray it would be under a
        // scroll, on a panel whose length depends on which category tab happens to be selected.
        BuildQueuePanel();

        // ---- The two modes, side by side ----
        //
        // Demolition is a MODE, like placement, rather than a button on each building's row — because
        // what it operates on is tiles rather than buildings, and "take those four tiles back" has
        // nowhere to live in a per-building list. The per-building Demolish buttons are still there and
        // still work; they now open this mode with that building already selected.
        var modeRow = UIFactory.NewUI(sidePanel, "ModeRow");
        UIFactory.AddLayout(modeRow, 24);
        var mh = modeRow.AddComponent<HorizontalLayoutGroup>();
        mh.spacing = 4;
        mh.childControlWidth = true; mh.childControlHeight = true;
        mh.childForceExpandWidth = true; mh.childForceExpandHeight = true;

        bool demo = BuildDemolition.IsFor(body);
        var demoBtn = UIFactory.Button(modeRow.transform, demo ? "Stop demolishing" : "Demolish...",
            () => { if (BuildDemolition.IsFor(body)) ExitDemolition(); else EnterDemolition(); }, 22);
        UIFactory.Tooltip(demoBtn.gameObject,
            "Paint over built tiles to take them back. Left-drag selects, right-drag un-selects, and " +
            "nothing comes down until you confirm. Removing the middle of a building splits it into " +
            "separate ones — you'll be asked again before that happens.");

        Header("STRUCTURES");
        Note(demo
            ? "<color=#FF6659><b>Demolition mode.</b></color> Left-drag over built tiles to select them, right-drag to un-select. Confirm below the selection."
            : "Click a structure to pick it up, then click or drag on the map — releasing builds it. Right-click or Esc puts it down; Ctrl+Z undoes (full refund while unfinished); X demolishes. A card that can't be built says why in red.");

        // A ROW OF COLOURED TABS, not one long list with headings.
        //
        // The catalogue outgrew the list: twenty-five structures under six headings in a quarter-width
        // scrolling panel meant hunting for a reactor past every farm and habitat. Tabs cost one click and
        // give back the whole panel, and the colour is what makes the click a reflex rather than a read —
        // you go to "the yellow one" for power without processing the word ELECTRICAL first.
        BuildCategoryTabs();
        Note(SurfaceBuildingCategoryStyle.Blurb(buildCategory));

        int shown = 0;
        foreach (var info in SurfaceBuildingDatabase.All)
        {
            if (info == null || info.category != buildCategory) continue;
            if (!PlaceableFromTray(info)) continue;
            BuildStructureCard(info);
            shown++;
        }

        // Defensive: no category is empty today (the thinnest, Agriculture and Science, hold one each, and
        // tech-locked structures still show as locked cards rather than being filtered out). It exists so
        // that adding a category before its buildings — or filtering them all out — reads as an empty
        // category rather than as a tab that silently does nothing.
        if (shown == 0)
            Note("<i>Nothing to build here yet.</i>");

        // The built-here list is the (richer) Infrastructure panel, folded in now that Infrastructure is
        // no longer its own tab: per-structure health, siting, power draw, select-on-map, upgrade and
        // demolish. Deliberately NOT filtered by the selected category: it is the inventory of what
        // stands on this world, and hiding four-fifths of it behind whichever tab you happen to be on
        // would make "what have I actually built here?" unanswerable without six clicks.
        BuildInfrastructurePanel();
    }

    // ============================================================================================
    // THE BUILD QUEUE
    //
    // Everything this world is currently putting up: how far along it is, what is holding it back, and
    // the two controls that matter — pause and cancel.
    //
    // It exists because a build now takes TIME. Confirming one used to be the end of the interaction and
    // is now the start of one, and without this panel the player has no way to answer any of the
    // questions that follow: how long, why so slow, and can I have my metal back. The map's ghosts
    // (DrawConstructionGhosts) say WHERE; this says WHEN.
    //
    // Shaped like the shipyard's stocks on purpose — a list of rows, each a bar and a cancel — because
    // that is the queue the player has already learned.
    // ============================================================================================
    // ---- IN ITS OWN HOLDER, SO IT CAN BE REBUILT ALONE ----
    //
    // The queue section lives in a container of its own in the side panel, laid out exactly as the panel
    // lays out its direct children (same spacing, same width rules), with its live bindings in a LiveSet
    // of their own. When the queue changes shape — a job queued, cancelled, reordered or finished — only
    // this holder is emptied and refilled (RefreshQueueInPlace), where it used to cost a rebuild of the
    // entire side panel: every structure card, the infrastructure list, all of it.
    //
    // The holder is hidden rather than left empty when there is no queue: an empty child still takes a
    // gap of spacing in the panel's layout, and "the tray moves up" is the behaviour to keep.
    void BuildQueuePanel()
    {
        queueHolder = UIFactory.NewUI(sidePanel, "BuildQueue").GetComponent<RectTransform>();
        var v = queueHolder.gameObject.AddComponent<VerticalLayoutGroup>();
        v.spacing = 6;   // UIFactory.ScrollView's spacing for the panel itself
        v.childControlWidth = true; v.childControlHeight = true;
        v.childForceExpandWidth = true; v.childForceExpandHeight = false;
        FillQueueSection();
    }

    /// The queue changed shape: rebuild its section of the Build panel (if it is showing) and the map's
    /// construction ghosts — the two things the queue's shape drives.
    void RefreshQueueInPlace()
    {
        if (queueHolder != null) FillQueueSection();
        DrawPieces();
    }

    void FillQueueSection()
    {
        queueLive.Clear();
        for (int i = queueHolder.childCount - 1; i >= 0; i--) Destroy(queueHolder.GetChild(i).gameObject);

        var jobs = SurfaceBuildQueue.Peek(body);
        bool any = jobs != null && jobs.Count > 0;
        if (queueHolder.gameObject.activeSelf != any) queueHolder.gameObject.SetActive(any);
        if (!any) return;   // no heading over an empty list; the tray moves up

        // Header, Card, Bar and the rest write to `sidePanel` and register with `live`; pointed at the
        // holder and the queue's own set for the length of this, they build the section where it belongs.
        var panel = sidePanel;
        var set = live;
        sidePanel = queueHolder;
        live = queueLive;
        try { BuildQueueRows(jobs); }
        finally { sidePanel = panel; live = set; }
    }

    void BuildQueueRows(List<SurfaceBuildJob> jobs)
    {
        Header($"UNDER CONSTRUCTION ({jobs.Count})");

        // THE POOL EVERY ROW BELOW IS COMPETING FOR. Without it, "3 of 5 Labor" on a row is a fraction
        // with no denominator anywhere on screen, and a queue where everything crawls looks broken
        // rather than over-committed.
        var pool = UIFactory.WrapText(sidePanel, "", UITheme.SmallSize, UITheme.SubText);
        live.Text(pool, () =>
        {
            float max = SurfaceLabor.Max(body), used = SurfaceLabor.Used(body);
            string hex = ColorUtility.ToHtmlStringRGB(used > max + 0.01f ? UITheme.Warn : UITheme.SubText);
            string over = used > max + 0.01f
                ? " <size=10>· over-committed, so everything here is stretched</size>"
                : "";
            return $"<color=#{hex}><b>{used:0.#} / {max:0.#} Labor</b> in use</color>{over}   " +
                   $"<size=10>Labor is handed out from the top — the first job gets the workforce it wants.</size>";
        });

        // Copied before iterating: a cancel from one of these rows removes from the live list, and the
        // rows are built once and then live-updated, so the loop must not be walking the same list a
        // click could mutate.
        foreach (var job in new List<SurfaceBuildJob>(jobs)) BuildQueueCard(job);
    }

    void BuildQueueCard(SurfaceBuildJob job)
    {
        var info = SurfaceBuildingDatabase.Get(job.type);
        var card = Card();

        var title = UIFactory.WrapText(card, "", UITheme.SmallSize, UITheme.Text);
        live.Text(title, () =>
        {
            // The POSITION is read live rather than captured from the build loop, because the reorder
            // buttons below can change it without rebuilding the panel — a "#3" frozen at draw time
            // would still say #3 on a job the player had just promoted to the top.
            var list = SurfaceBuildQueue.Peek(body);
            int at = list != null ? list.IndexOf(job) + 1 : 0;
            string hex = ColorUtility.ToHtmlStringRGB(info.color);
            string state = job.paused ? "  <color=#FFBF4D>PAUSED</color>" : "";
            return $"<color=#9FB4C8>#{at}</color> <b><color=#{hex}>{info.name}</color></b>" +
                   $"  <size=10><color=#9FB4C8>{job.Tiles} tiles</color></size>{state}";
        });

        Bar(card, () =>
        {
            float granted = SurfaceBuildQueue.LaborGranted(body, job);
            bool starved = !job.paused && granted < job.labor - 0.01f;
            Color c = job.paused ? UITheme.SubText : starved ? UITheme.Warn : UITheme.Good;
            return (job.Progress, $"{job.Progress * 100f:F0}%  ·  {EtaText(job)}", c);
        });

        var detail = UIFactory.WrapText(card, "", UITheme.SmallSize, UITheme.SubText);
        live.Text(detail, () =>
        {
            if (job.paused)
                return "<color=#FFBF4D>Held.</color> <size=10>Its workforce is free for the jobs below it, " +
                       "and the ground it is standing on is still reserved.</size>";

            float granted = SurfaceBuildQueue.LaborGranted(body, job);
            if (granted < job.labor - 0.01f)
            {
                float factor = BuildScaling.TimeFactorFor(job.labor, granted);
                return $"<color=#FFBF4D>{granted:0.#} of {job.labor:0.#} Labor</color> — " +
                       $"<size=10>running at {100f / factor:F0}% speed. Free some up by pausing or " +
                       $"cancelling a job above it, or build housing and depots.</size>";
            }
            return $"{job.labor:0.#} Labor  <size=10>· fully staffed</size>";
        });

        // ---- Controls ----
        // Two rows, not one. The panel is a quarter of the window wide and the cancel button carries a
        // refund figure ("Cancel — 240m 150e back"), which cannot share a line with three other controls
        // without every label being clipped to two characters.
        //
        // Priority sits ABOVE cancel deliberately: when a job is starving something more important,
        // promoting the important one is the cheap answer and abandoning this one is the expensive one.
        // Burying the cheap answer under the destructive one would be the wrong way round.
        //
        // WORDS, NOT ARROW GLYPHS. The Geometric Shapes block isn't in the LiberationSans atlas this
        // project ships (see RefreshConfirmPanel), so an arrow renders as a tofu box.
        var row = UIFactory.NewUI(card, "QueueRow");
        UIFactory.AddLayout(row, 22);
        var h = row.AddComponent<HorizontalLayoutGroup>();
        h.spacing = 3;
        h.childControlWidth = true; h.childControlHeight = true;
        h.childForceExpandWidth = true; h.childForceExpandHeight = false;

        var up = UIFactory.Button(row.transform, "Up", () => SurfaceBuildQueue.Reorder(body, job, -1), 20f);
        UIFactory.Tooltip(up.gameObject, "Move up the queue. Labor is handed out from the top, so the " +
                                         "higher a job sits the more of the workforce it gets.");
        live.Button(up, () =>
        {
            var list = SurfaceBuildQueue.Peek(body);
            return (list != null && list.IndexOf(job) > 0, "Up");
        });

        var down = UIFactory.Button(row.transform, "Down", () => SurfaceBuildQueue.Reorder(body, job, 1), 20f);
        UIFactory.Tooltip(down.gameObject, "Move down the queue — everything above it takes its Labor first.");
        live.Button(down, () =>
        {
            var list = SurfaceBuildQueue.Peek(body);
            int at = list != null ? list.IndexOf(job) : -1;
            return (at >= 0 && at < list.Count - 1, "Down");
        });

        // Hold keeps the progress and the ground and gives the workforce back. The caption is live rather
        // than rebuilt, so the button doesn't vanish and reappear under the cursor as it toggles.
        var hold = UIFactory.Button(row.transform, "", () => SurfaceBuildQueue.SetPaused(body, job, !job.paused), 20f);
        UIFactory.Tooltip(hold.gameObject,
            "Hold this project. It keeps everything built so far and its ground stays reserved, but it " +
            "hands its workforce back so something else can use it.");
        live.Button(hold, () => (true, job.paused ? "Resume" : "Hold"));

        // CANCEL REFUNDS IN FULL, and says the figure on the button, because a queue you are afraid to
        // cancel out of is a queue that punishes experimenting with a layout. It gives back exactly what
        // was PAID (SurfaceBuildQueue.Cancel), never a re-derived price — a refund at today's cost would
        // turn the queue into somewhere to park metal across an Industry research.
        var cancel = UIFactory.Button(card, "", () =>
        {
            // The row goes, and so do its ghosts on the map — both through QueueSig next frame, which
            // rebuilds just the queue section rather than the whole panel.
            SurfaceBuildQueue.Cancel(body, job);
        }, 22f);
        UIFactory.Tooltip(cancel.gameObject,
            "Abandon this project. Everything paid for it comes straight back and the ground it was " +
            "holding is free to build on again. The work already done is lost.");
        live.Button(cancel, () => (true,
            job.metalPaid > 0 || job.energyPaid > 0
                ? $"Cancel — {SpeciesCosts.Words(job.metalPaid, job.energyPaid, job.Kind)} back"
                : "Cancel"));
    }

    /// "~2m 10s left", on the game clock the build actually runs on.
    ///
    /// Quoted at the CURRENT rate, which is why it can jump when a job above this one finishes: the
    /// alternative — a figure computed as if the queue were empty — would be a promise the queue has no
    /// intention of keeping, and would read as the timer being broken.
    string EtaText(SurfaceBuildJob job)
    {
        if (job.paused) return "held";
        if (job.Progress >= 1f) return "finishing";
        // Materials still on the road (MaterialDelivery): say so, and from where.
        if (!job.Delivered)
            return $"materials arriving in ~{GameCalendar.Duration(Mathf.Max(0.1f, MaterialDelivery.DaysLeft(body, job)))}" +
                   (string.IsNullOrEmpty(job.deliveryFrom) ? "" : $" from {job.deliveryFrom}");

        float s = SurfaceBuildQueue.Eta(body, job);
        if (float.IsInfinity(s) || float.IsNaN(s)) return "held";
        if (s < 1f) return "finishing";
        // "~3m 20s left" was the last place in the game still speaking in minutes and seconds, and it was
        // the exact one the request names: "placing a building on a planet surface would, instead of
        // taking minutes or seconds, take months and days".
        return $"~{GameCalendar.Duration(s)} left";
    }

    /// Whether a structure is offered in the build tray at all. The capitol and the grounded colony ship
    /// aren't placed — the ship arrives with the colony and the capitol is what it becomes — and
    /// settlements/towns/cities are grown by the population. Dev Mode reveals the placeable ones for
    /// testing. Factored out of the tray loop so the tab COUNTS and the list can never disagree about
    /// what is on offer.
    static bool PlaceableFromTray(SurfaceBuildingInfo info)
    {
        if (info == null) return false;
        // The capitol is in the tray (Civil) ONLY while the new game's world is waiting for one, and so
        // only ever once: placing it ends the wait and it leaves the list (HomeworldOnboarding).
        if (info.type == SurfaceBuildingType.PlanetCapitol)
            return Instance != null && HomeworldOnboarding.AwaitingCapitol(Instance.body);
        // The landing hull is in the tray while a colony ship is waiting on THIS world. It opens already
        // in hand (ShowFor), but right-click and Esc put a held piece down — and with no card to pick it
        // back up, one stray click stranded the landing until the window was closed and reopened.
        if (info.type == SurfaceBuildingType.ColonyShipBase)
            return GameMode.DevMode || (Instance != null && ColonyLanding.AwaitingOn(Instance.body));
        // The Town is placeable (2026-12-09: a new city's start); the other grown classes are not.
        if (CityGrowth.IsSettlement(info.type) && info.type != SurfaceBuildingType.Town && !GameMode.DevMode) return false;
        // Habitat under a Colony Ship Base, City blocks under a Planet Capitol (SurfaceBuildManager.OfferedOn).
        if (Instance != null && !SurfaceBuildManager.OfferedOn(Instance.body, info.type)) return false;
        // 2026-12-08: roads come from the toolbox, not the Civil list; and only UNLOCKED structures are
        // offered (outline §6: "only unlocked technologies appear in menus").
        if (info.toolboxOnly || info.retired) return false;
        if (!string.IsNullOrEmpty(info.requiredTech) && !GameMode.DevMode && !TechManager.IsResearched(info.requiredTech)) return false;
        return true;
    }

    static int TrayCount(SurfaceBuildingCategory cat)
    {
        int n = 0;
        foreach (var info in SurfaceBuildingDatabase.All)
            if (info != null && info.category == cat && PlaceableFromTray(info)) n++;
        return n;
    }

    // Two rows of three. A quarter-width panel cannot hold six tabs across, and a horizontally scrolling
    // tab strip is worse than a second row — you cannot see what you are choosing between.
    void BuildCategoryTabs()
    {
        const int PerRow = 3;
        var cats = (SurfaceBuildingCategory[])System.Enum.GetValues(typeof(SurfaceBuildingCategory));

        Transform row = null;
        for (int i = 0; i < cats.Length; i++)
        {
            if (i % PerRow == 0) row = CategoryTabRow();
            AddCategoryTab(row, cats[i]);
        }
    }

    Transform CategoryTabRow()
    {
        var go = UIFactory.NewUI(sidePanel, "CategoryRow");
        var h = go.AddComponent<HorizontalLayoutGroup>();
        h.spacing = 3;
        h.childControlWidth = true; h.childControlHeight = true;
        h.childForceExpandWidth = true; h.childForceExpandHeight = false;
        var le = go.AddComponent<LayoutElement>();
        le.minHeight = 22f; le.preferredHeight = 22f; le.flexibleHeight = 0f;
        return go.transform;
    }

    void AddCategoryTab(Transform row, SurfaceBuildingCategory cat)
    {
        var captured = cat;
        bool active = cat == buildCategory;
        Color tint = SurfaceBuildingCategoryStyle.Of(cat);

        var btn = UIFactory.Button(row, SurfaceBuildingCategoryStyle.Name(cat), () =>
        {
            buildCategory = captured;
            // Picking up a structure and then switching category would leave a ghost from a tab you can
            // no longer see, so the selection is dropped with the tab — same rule the main tab strip uses.
            // ...and the drawing session with it: dropping only `selected` left a half-drawn shape and its
            // live Confirm panel on the map with nothing held.
            selected = null; CancelPlace(); BuildPlacement.Cancel();
            lastSig = null;                 // force one rebuild; the tray is redrawn for the new category
        }, 22f);

        // Equal thirds of the row, whatever the panel's width. Button's own LayoutElement sets a
        // preferred width that would otherwise pin the tabs to their label lengths and leave MILITARY
        // three times the size of CIVIL.
        var le = btn.GetComponent<LayoutElement>();
        if (le != null) { le.minWidth = 0f; le.preferredWidth = 0f; le.flexibleWidth = 1f; }

        // THE COLOUR IS ALWAYS ON, selected or not — a dim wash of the category's hue when it isn't
        // chosen, the full hue when it is. Colour that only appears on the active tab would be useless
        // for finding the tab you want, which is the entire reason for colouring them.
        var colors = btn.colors;
        colors.normalColor = active ? tint : Dim(tint, 0.30f);
        colors.highlightedColor = active ? tint : Dim(tint, 0.45f);
        colors.selectedColor = colors.normalColor;
        colors.pressedColor = tint;
        btn.colors = colors;

        var lbl = btn.GetComponentInChildren<TMP_Text>();
        if (lbl != null)
        {
            lbl.fontSize = 9;
            lbl.color = active ? LabelOn(tint) : tint;
        }

        // The opening's "look here" marker, on the tab holding the structure it is asking for.
        var want = HomeworldOnboarding.TargetOn(body);
        if (want.HasValue && SurfaceBuildingDatabase.Get(want.Value) != null &&
            SurfaceBuildingDatabase.Get(want.Value).category == cat)
            AlertMarker.Attach(btn.transform as RectTransform);

        int n = TrayCount(cat);
        UIFactory.Tooltip(btn.gameObject,
            $"{SurfaceBuildingCategoryStyle.Name(cat)} — {SurfaceBuildingCategoryStyle.Blurb(cat)}\n" +
            (n == 1 ? "1 structure" : $"{n} structures"));
    }

    /// Readable text over a filled category tab. The bright categories (yellow, green, steel) need dark
    /// text and the darker ones (blue, red) need light, so this is decided by PERCEIVED luminance rather
    /// than by a hand-kept list that would go stale the moment a colour is retuned.
    static Color LabelOn(Color bg)
        => (bg.r * 0.299f + bg.g * 0.587f + bg.b * 0.114f) > 0.6f
            ? new Color(0.06f, 0.07f, 0.09f)
            : Color.white;

    /// Darken a colour while keeping it OPAQUE. Unity's `Color * float` scales alpha along with the
    /// channels, so the obvious `tint * 0.3f` would make an unselected tab 30% transparent rather than
    /// 30% bright — the panel behind it showing through, and the dimming barely visible.
    static Color Dim(Color c, float k) => new Color(c.r * k, c.g * k, c.b * k, c.a);

    // ---- THE BUILD TRAY CARD (2026-12-09) ----
    //
    // The WHOLE card is the button — art, name, description, numbers — rather than a black "Select" bar
    // under them. It lightens while hovered and carries a white frame while its structure is held
    // (TrayCardHover, which sets colours directly: a ColorBlock tint would restart its fade on every
    // panel rebuild and strobe — see UIFactory.Button). The numbers say exactly what one gives and what it
    // costs to run, as +green / -red (TrayCardStats).
    void BuildStructureCard(SurfaceBuildingInfo info)
    {
        var t = info.type;
        var card = Card();
        var group = card.gameObject.AddComponent<CanvasGroup>();
        bool isSel = selected.HasValue && selected.Value == t;

        // Title + a little shape preview so you can see the footprint before you pick it up.
        var titleRow = UIFactory.NewUI(card, "T"); UIFactory.AddLayout(titleRow, 34);
        var h = titleRow.AddComponent<HorizontalLayoutGroup>();
        h.spacing = 6; h.childControlWidth = true; h.childControlHeight = true;
        h.childForceExpandWidth = false; h.childAlignment = TextAnchor.MiddleLeft;
        BuildArtPreview(titleRow.transform, t);
        var nm = UIFactory.Text(titleRow.transform, $"<b>{info.name}</b>" + (isSel ? "  <color=#4DFF6E>(held)</color>" : ""),
            UITheme.SmallSize, info.color, TextAlignmentOptions.Left);
        var nle = nm.gameObject.AddComponent<LayoutElement>(); nle.flexibleWidth = 1;
        // ...and on the structure's own card.
        var want = HomeworldOnboarding.TargetOn(body);
        if (want.HasValue && want.Value == t) AlertMarker.Attach(titleRow.transform as RectTransform);

        Note(card, info.description);
        // An aquatic species may put this one on water — said on the card, so the sea is not a
        // surprise discovered by hovering it (SurfaceBuildManager.WaterAllowed).
        string wetNote = SurfaceBuildManager.WaterBuildNote(body, info);
        if (wetNote != null)
            UIFactory.WrapText(card, $"<color=#{UnderwaterHex}>{wetNote}.</color>", UITheme.SmallSize, UITheme.Text);

        // ---- GIVES / UPKEEP, in numbers ----
        var stats = UIFactory.WrapText(card, "", UITheme.SmallSize, UITheme.Text);
        // Re-derived once a second, not per frame: TrayCardStats allocates lists and a builder, and the
        // tray has a card per class, all ticked every frame. Its inputs (tech multipliers) move rarely.
        string statsCache = null;
        float statsDue = 0f;
        live.Text(stats, () =>
        {
            if (statsCache == null || Time.unscaledTime >= statsDue)
            {
                statsCache = TrayCardStats(info);
                statsDue = Time.unscaledTime + 1f;
            }
            return statsCache;
        });

        var meta = UIFactory.WrapText(card, "", UITheme.SmallSize, UITheme.SubText);
        live.Text(meta, () =>
        {
            // THE PRICE OF THE SMALLEST LEGAL BUILDING, not of one tile: a square reactor must be at
            // least 2x2, so quoting a single tile's price showed an affordable card for a building the
            // placement would then refuse for want of four times as much.
            SurfaceBuildManager.MinimumCost(info, out int m, out int e);
            var costKind = SpeciesCosts.KindFor(info);   // what the player's species pays (SpeciesCosts)
            bool afford = GameMode.DevMode || PlayerEconomy.CanAfford(m, e, costKind);
            string hex = ColorUtility.ToHtmlStringRGB(afford ? UITheme.SubText : UITheme.Bad);
            // The ground it needs, with the number: the highlight floor is the actual rule
            // (SurfaceBuildManager.CellBuildable), so the card states it rather than leaving the player
            // to find it by being refused.
            string idx = info.index == SurfaceIndexKind.None
                ? "<color=#9FB4C8>terrain doesn't matter</color>"
                : $"<color=#8FD0FF>on {SurfaceIndex.ShortName(info.index)} ground, ×{Index2.MinMult:0.00}–×{Index2.MaxMult:0.00}</color>";   // 2026-12-14 Index 2.0

            // What it does to the GRID beyond the +/- energy above: how far it carries power, what it banks.
            var pw = new System.Text.StringBuilder();
            if (PowerGrid.Projects(info)) pw.Append($" · <color=#4DC8FF>lights {(t == SurfaceBuildingType.PowerNode ? CapitalRange.NodeRange(body) : info.powerRange):0.#}</color>");
            if (info.powerStorage > 0f) pw.Append($" · <color=#4DC8FF>banks {info.powerStorage:0}</color>");

            bool free = t == SurfaceBuildingType.PlanetCapitol && HomeworldOnboarding.AwaitingCapitol(body);
            string fromWord = info.drawMode == BuildDrawMode.Fixed ? "" : "from ";
            string price = free
                ? "<color=#4DFF6E>free</color>"
                : $"<color=#{hex}>Cost {fromWord}{ResourceIcons.Price(m, e, costKind)}</color>";
            string line = $"{price} · {FootprintWords(info)} · {idx}{pw}";

            // ---- WHY IT CAN'T BE BUILT, ON THE CARD ----
            // In the order that decides what the player should do about it: something about the
            // empire or the world that no siting can fix first, then the money, then the ground. Only
            // the first two grey the card out — a card whose only problem is poor ground stays
            // pickable, so the player can still look at the map for themselves.
            string bad = ColorUtility.ToHtmlStringRGB(UITheme.Bad), warn = ColorUtility.ToHtmlStringRGB(UITheme.Warn);
            if (!free && !string.IsNullOrEmpty(info.requiredTech) && !GameMode.DevMode
                && !TechManager.IsResearched(info.requiredTech))
            {
                var tech = TechDatabase.Get(info.requiredTech);
                return $"{line}\n<color=#{bad}><b>Needs</b> {(tech != null ? tech.name : info.requiredTech)}</color>";
            }
            if (!free && !SurfaceBuildManager.CanPlaceType(body, t, out string blocked))
                return $"{line}\n<color=#{bad}><b>Can't build:</b> {blocked}</color>";
            if (!free && !afford)
            {
                string shortBy = SurfaceBuildManager.ShortfallText(m, e, costKind) ?? "not enough resources";
                return $"{line}\n<color=#{bad}><b>Short:</b> {shortBy}</color>";
            }
            if (info.index != SurfaceIndexKind.None && !GameMode.DevMode)
            {
                // The water collectors need no survey (SurfaceBuildManager.CellBuildable exempts them).
                if (!SurfaceIndex.Unlocked(body, info.index) && !WaterSupply.IsCollector(t))
                    return $"{line}\n<color=#{warn}>{SurfaceIndex.Name(info.index)} not surveyed yet — {SurfaceIndex.LockReason(body, info.index)}</color>";
                // 2026-12-14 Index 2.0: an absent index already greys the card through CanPlaceType above;
                // otherwise the card quotes the best multiplier on offer here.
                if (!Index2.Exists(body, info.index))
                    return $"{line}\n<color=#{warn}>{Index2.AbsentText(body, info.index)}</color>";
                float bestM = Index2.BestMult(body, info.index);
                line += $" · <color=#9FB4C8>best here</color> {Index2.Rich(bestM)}";
            }
            // Water siting that no spot on this world can meet (2026-12-09, WaterSupply).
            if (!GameMode.DevMode && WaterSupply.IsSeat(t) && WaterSupply.SeatRuleApplies(body) && !WaterSupply.AnySeatSite(body)
                && !(free && body == HomeworldOnboarding.Cradle))
                return $"{line}\n<color=#{warn}>{WaterSupply.SeatRefusal(body)}</color>";
            if (!GameMode.DevMode && t == SurfaceBuildingType.DesalinationPlant && !WaterSupply.HasSea(body))
                return $"{line}\n<color=#{warn}>No open sea on this world{(WaterSupply.HasFresh(body) ? " — use a Hydro Pump" : "")}</color>";
            if (!GameMode.DevMode && t == SurfaceBuildingType.HydroPump && !WaterSupply.HasFresh(body))
                return $"{line}\n<color=#{warn}>No lakes or rivers on this world{(WaterSupply.HasSea(body) ? " — use a Desalination Plant" : "")}</color>";
            return line;
        });

        // ---- The card IS the button ----
        var plate = card.GetComponent<Image>();
        var btn = card.gameObject.AddComponent<Button>();
        btn.transition = Selectable.Transition.None;              // TrayCardHover owns the colours
        btn.navigation = new Navigation { mode = Navigation.Mode.None };
        btn.targetGraphic = plate;
        btn.onClick.AddListener(() => SimpleAudio.Instance?.PlayClick());
        btn.onClick.AddListener(() => { if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null); });
        btn.onClick.AddListener(() =>
        {
            bool wasHeld = selected.HasValue && selected.Value == t;
            CancelPlace();            // picking a different structure abandons the pending question
            BuildPlacement.Cancel();  // ...and any half-drawn footprint of the last one
            BuildDemolition.Cancel(); // picking something to BUILD is leaving demolition mode

            if (wasHeld) selected = null;
            else
            {
                selected = t;
                rotation = 0;
                // PICKING A STRUCTURE *IS* ENTERING PLACEMENT MODE: the map lights up its guidance grids
                // and the overlay switches to this class's index before a single tile is painted. Fixed
                // classes have nothing to draw and open no session (a click builds; a one-tile class
                // paints — see PollFixedPaint).
                if (UsesPlacementSession(info)) BuildPlacement.Begin(body, t);
            }
            lastSig = null;
        });
        card.gameObject.AddComponent<ButtonHoverSound>();
        var hover = card.gameObject.AddComponent<TrayCardHover>();
        hover.Init(plate, btn, () => selected.HasValue && selected.Value == t);

        // Live enabled state: greyed (and unclickable) only for what no siting can fix — tech, a world or
        // empire gate, or the money. The held card always stays clickable, so it can be put down.
        bool? lastCan = null;
        live.Custom(() =>
        {
            if (btn == null) return;
            bool can = TrayCardPickable(info);
            if (lastCan == can) return;
            lastCan = can;
            btn.interactable = can;
            group.alpha = can ? 1f : 0.45f;
        });
    }

    /// May this tray card be picked up right now? (The old Select button's rule, without its caption.)
    bool TrayCardPickable(SurfaceBuildingInfo info)
    {
        var t = info.type;
        if (selected.HasValue && selected.Value == t) return true;   // held: clicking puts it down
        // The founding capitol is free (SurfaceBuildManager.Founding): never price-gated.
        if (t == SurfaceBuildingType.PlanetCapitol && HomeworldOnboarding.AwaitingCapitol(body)) return true;
        if (!string.IsNullOrEmpty(info.requiredTech) && !GameMode.DevMode && !TechManager.IsResearched(info.requiredTech))
            return false;
        if (!SurfaceBuildManager.CanPlaceType(body, t, out _)) return false;
        SurfaceBuildManager.MinimumCost(info, out int m, out int e);
        return GameMode.DevMode || PlayerEconomy.CanAfford(m, e, SpeciesCosts.KindFor(info));
    }

    /// "Gives +1.6 metal/day · +0.5 Labor   Upkeep -0.4 energy/day" — exactly what ONE of these provides
    /// and takes, at its smallest legal size on ideal ground, level 1, before synergies. The same base
    /// figures SurfaceOutput / PowerGrid / Industry / Carrying scale at run time, so the card and the
    /// planet's books describe one economy. Gains green with a +, upkeep red with a -.
    static string TrayCardStats(SurfaceBuildingInfo info)
    {
        if (info == null) return "";
        bool drawn = info.drawMode != BuildDrawMode.Fixed;
        int tiles = drawn ? Mathf.Max(1, info.minTiles) : 1;
        float outMult = drawn ? BuildScaling.OutputMultiplier(tiles) : 1f;

        var gains = new List<string>();
        var costs = new List<string>();
        // Symbol + number (ResourceIcons, 2026-12-09): "Gives [metal]+1.6 [labor]+0.5 / Upkeep [energy]-0.4".
        // Flows are per day; Food is people fed, Storage and Labor are capacities — the footnote says so.
        if (info.metalPerSec > 0f) gains.Add(TrayGain(ResourceKind.Metal, info.metalPerSec * outMult * TechEffects.OreYieldMult
            * SpeciesEconomy.OutputMult(SpeciesEconomy.Player, info.type)));
        if (info.energyPerSec > 0f) gains.Add(TrayGain(ResourceKind.Energy, info.energyPerSec * outMult));
        if (info.waterPerSec > 0f) gains.Add(TrayGain(ResourceKind.Water, info.waterPerSec * outMult));
        if (info.researchPerSec > 0f) gains.Add(TrayGain(ResourceKind.Research, info.researchPerSec * outMult * TechEffects.ResearchRateMult));
        if (info.type == SurfaceBuildingType.Farm)
            gains.Add(TrayGain(ResourceKind.Food, Carrying.FoodPerFarm * outMult * Carrying.FarmTechMult()
                * SpeciesEconomy.OutputMult(SpeciesEconomy.Player, info.type), "0.#"));
        else if (SpeciesEconomy.Player.buildingFood > 0f && !SpeciesEconomy.Player.noFood.Contains(info.type))   // a race of plants (SpeciesEconomy)
            gains.Add(TrayGain(ResourceKind.Food, (SpeciesEconomy.Player.foodOf.TryGetValue(info.type, out float seatFood) ? seatFood
                : SpeciesEconomy.Player.buildingFood * outMult) * Carrying.FarmTechMult(), "0.#"));
        if (info.type == SurfaceBuildingType.Factory)
            gains.Add(TrayGain(ResourceKind.Industry, Industry.PerFactory * outMult));
        string supportGain = SupportBuildings.TrayGain(info);   // Refinery / Power Distribution / Irrigation Hub
        if (supportGain != null) gains.Add(supportGain);
        if (info.popGrowthPerSec > 0f) gains.Add(TrayGain(ResourceKind.Population, info.popGrowthPerSec));
        float storage = info.type == SurfaceBuildingType.StorageFacility
            ? DesignBalance.Current.storageFacilityStorage : info.storageCapacity;
        if (storage > 0f) gains.Add(TrayGain(ResourceKind.Storage, storage, "0"));
        float labor = LaborOf(info, tiles);
        if (labor > 0f) gains.Add(TrayGain(ResourceKind.Labor, labor, "0.#"));

        float draw = PowerGrid.DrawFor(info, tiles, drawn);
        if (draw > 0f) costs.Add(TrayCost(ResourceKind.Energy, draw));
        if (info.type == SurfaceBuildingType.Factory)
            costs.Add(TrayCost(ResourceKind.Metal, Industry.PerFactory * outMult * Industry.MetalPerPoint) + " <size=10><color=#7E8B9C>while building</color></size>");

        var sb = new System.Text.StringBuilder();
        sb.Append("<color=#9FB4C8>Gives</color> ");
        sb.Append(gains.Count > 0 ? string.Join("  ", gains) : "<color=#7E8B9C>nothing directly</color>");
        sb.Append("\n<color=#9FB4C8>Upkeep</color> ");
        sb.Append(costs.Count > 0 ? string.Join("  ", costs) : "<color=#7E8B9C>none</color>");
        if (drawn && tiles > 1) sb.Append($"\n<size=10><color=#7E8B9C>per day, at its smallest ({tiles} tiles), ideal ground; bigger builds give more</color></size>");
        else if (drawn) sb.Append("\n<size=10><color=#7E8B9C>per day, per tile on ideal ground; bigger builds give more</color></size>");
        else if (info.index != SurfaceIndexKind.None) sb.Append("\n<size=10><color=#7E8B9C>per day, on ideal ground</color></size>");
        else if (gains.Count > 0 || costs.Count > 0) sb.Append("\n<size=10><color=#7E8B9C>rates per day</color></size>");
        return sb.ToString();
    }

    static string TrayGain(ResourceKind k, float v, string fmt = "0.##") => ResourceIcons.Gain(k, v, fmt);
    static string TrayCost(ResourceKind k, float v, string fmt = "0.##") => ResourceIcons.Cost(k, v, fmt);

    /// The Labor one finished building of this class adds (SurfaceLabor.BaseMax's table, at full condition).
    /// Kept case-for-case with BaseMax: the City block, City Center and Storage Depot were missing, so their
    /// cards said they gave no Labor when they do.
    static float LaborOf(SurfaceBuildingInfo info, int tiles)
    {
        switch (info.type)
        {
            case SurfaceBuildingType.PlanetCapitol: return SurfaceLabor.CapitolBase;
            case SurfaceBuildingType.ColonyShipBase: return SurfaceLabor.CapitolBase;
            case SurfaceBuildingType.Settlement:
            case SurfaceBuildingType.Town:
            case SurfaceBuildingType.City:
            case SurfaceBuildingType.Habitat:
            case SurfaceBuildingType.CityBlock:
            case SurfaceBuildingType.Arcology:
            case SurfaceBuildingType.SpawningReef:
            case SurfaceBuildingType.MotherTree: return SurfaceLabor.HousingEach;
            case SurfaceBuildingType.CityCenter: return SurfaceLabor.CapitolBase * 0.85f;
            case SurfaceBuildingType.StorageFacility: return DesignBalance.Current.storageFacilityLabor;
            case SurfaceBuildingType.LogisticsHub: return 1f;
            case SurfaceBuildingType.StorageDepot: return SurfaceLabor.DepotPerTile * Mathf.Max(1, tiles);
            default: return 0f;
        }
    }

    /// The card's description of a footprint: what shape it has to be and how small it can go.
    static string FootprintWords(SurfaceBuildingInfo info)
    {
        switch (info.drawMode)
        {
            case BuildDrawMode.Fixed:
            {
                int w = 0, h = 0;
                foreach (var c in info.shape) { w = Mathf.Max(w, c.x + 1); h = Mathf.Max(h, c.y + 1); }
                return $"fixed {w}x{h}";
            }
            case BuildDrawMode.Square:
            {
                int s = BuildPlacement.MinSide(info);
                return $"square, {s}x{s} or bigger";
            }
            case BuildDrawMode.Rectangle: return "rectangle, 2x2 or bigger";
            case BuildDrawMode.NodeChain: return "1 tile per pylon";
            default: return info.minTiles > 1 ? $"drawn, {info.minTiles}+ tiles" : "drawn, any size";
        }
    }

    // What's already down, with upgrade and demolish.
    void BuildPlacedList()
    {
        Header("BUILT HERE");
        var placed = SurfaceBuildManager.On(body);
        if (placed.Count == 0) Note("Nothing built on the surface yet.");
        foreach (var p in new List<PlacedBuilding>(placed))
        {
            var cap = p;
            var card = Card();
            var t = UIFactory.WrapText(card, "", UITheme.SmallSize, UITheme.Text);
            live.Text(t, () =>
            {
                var info = cap.Info;
                string eff = Index2.Sited(cap);   // 2026-12-14 Index 2.0: "Mineral x1.15 (best spot)"
                string adj = SurfaceBuildManager.AdjacencyBonus(body, cap) > 0f
                    ? $"  <color=#8FD0FF>+{SurfaceBuildManager.AdjacencyBonus(body, cap) * 100f:F0}% synergy</color>" : "";
                return $"<b>{info.name}</b> at ({cap.x},{cap.y})  <size=10>{eff}{adj}</size>";
            });

            // The Colony Ship Base's one job: become a real capitol.
            if (cap.Info.upgradesTo.HasValue)
            {
                var up = UIFactory.Button(card, "", () => { SurfaceBuildManager.Upgrade(body, cap); lastSig = null; }, 22);
                live.Button(up, () =>
                {
                    var info = cap.Info;
                    if (!info.upgradesTo.HasValue) return (false, "—");
                    var target = SurfaceBuildingDatabase.Get(info.upgradesTo.Value);
                    bool can = SurfaceBuildManager.CanUpgrade(body, cap, out string why);
                    int m = ColonyManager.DiscCost(info.upgradeMetal), e = ColonyManager.DiscCost(info.upgradeEnergy);
                    return (can, can ? $"Upgrade to {target.name} ({m}m {e}e)" : $"Upgrade to {target.name} — {why}");
                });
            }

            // Opens Demolition Mode with this building selected — see the note on the other Demolish
            // button, in BuildInfraRow.
            UIFactory.Button(card, $"Demolish ({SurfaceBuildManager.DemolishRefund * 100f:F0}% back)", () =>
            {
                EnterDemolition();
                BuildDemolition.PaintWhole(cap);
                lastSig = null;
            }, 22);
        }
    }

    // A tiny grid drawing of a footprint, so the list reads like a tetris piece tray.
    /// The structure's PIXEL ART at the smallest size it can be placed at (2026-10-09) — a 1x1 tile for
    /// free-drawn classes, the 2x2 (or 3x3) site for fixed and square ones, the depot's corners for a
    /// rectangle. Replaced the old tetromino footprint preview: this is what will stand on the map.
    void BuildArtPreview(Transform parent, SurfaceBuildingType t)
    {
        var holder = UIFactory.NewUI(parent, "Art");
        var le = holder.AddComponent<LayoutElement>();
        le.preferredWidth = 32; le.minWidth = 32; le.preferredHeight = 32; le.flexibleWidth = 0;
        var img = holder.AddComponent<RawImage>();
        img.texture = BuildingArt.CardArt(t, FactionManager.Player?.color, SpeciesManager.CurrentIndex);   // your colours, your species' architecture
        img.raycastTarget = false;
        // No uGUI Outline any more: the art carries its own ink line and shadow, and on a transparent
        // sprite the effect only stamped a second, offset black copy of it behind the first.
    }

    void BuildShapePreview(Transform parent, SurfaceBuildingType t, Color color)
    {
        var holder = UIFactory.NewUI(parent, "Shape");
        var le = holder.AddComponent<LayoutElement>();
        le.preferredWidth = 34; le.minWidth = 34; le.preferredHeight = 30; le.flexibleWidth = 0;
        var rt = holder.GetComponent<RectTransform>();

        var cells = SurfaceBuildingDatabase.CellsOf(t, 0);
        int maxX = 1, maxY = 1;
        foreach (var c in cells) { maxX = Mathf.Max(maxX, c.x + 1); maxY = Mathf.Max(maxY, c.y + 1); }
        float cell = Mathf.Min(30f / maxX, 26f / maxY);

        foreach (var c in cells)
        {
            var q = UIFactory.Panel(rt, "c", color);
            q.raycastTarget = false;
            var qrt = q.rectTransform;
            qrt.anchorMin = qrt.anchorMax = new Vector2(0, 0);
            qrt.pivot = new Vector2(0, 0);
            qrt.sizeDelta = new Vector2(cell - 1f, cell - 1f);
            qrt.anchoredPosition = new Vector2(c.x * cell, c.y * cell);
        }
    }

    // ---------------- INFRASTRUCTURE ----------------
    // Everything standing on this world: what it is, its tech level, its condition, and how well it was
    // sited. Clicking a row selects that structure and moves the map's ring/arrow onto it — the list
    // half of "select by clicking the map, or the list".
    void BuildInfrastructurePanel()
    {
        Header("BUILT ON THIS WORLD");

        var placed = SurfaceBuildManager.On(body);
        if (placed.Count == 0)
        {
            Note("Nothing built here yet. Use the Build tab to develop the surface.");
            return;
        }

        var summary = UIFactory.WrapText(sidePanel, "", UITheme.SmallSize, UITheme.SubText);
        live.Text(summary, () =>
        {
            int n = SurfaceBuildManager.On(body).Count;
            return $"{n} structure(s) · {SurfaceBuildManager.Density(body) * 100f:F0}% of buildable land developed";
        });

        // ONE BUTTON FOR THE WHOLE COLONY, because that is the shape of the problem a quake creates: it
        // damages a patch, not a structure, and putting the colony back together one row at a time
        // through a list of forty entries is busywork rather than a decision. The per-structure Repair
        // is still there for choosing WHICH one when materials are short.
        var fixAll = UIFactory.Button(sidePanel, "", () => { SurfaceBuildManager.RepairAll(body); lastSig = null; }, 24);
        live.Button(fixAll, () =>
        {
            int hurt = 0, metal = 0, energy = 0;
            foreach (var p in SurfaceBuildManager.On(body))
            {
                if (p == null || p.health >= 0.999f) continue;
                hurt++;
                SurfaceBuildManager.RepairCost(p, out int m, out int e);
                metal += m; energy += e;
            }
            if (hurt == 0) return (false, "Nothing damaged");
            bool afford = GameMode.DevMode || PlayerEconomy.CanAfford(metal, energy);
            // Offered even when the full bill is unaffordable: RepairAll works cheapest-first and stops
            // when the treasury runs out, so a partial repair is a real and useful outcome.
            return (body.owner == FactionManager.Player,
                    afford ? $"Repair all {hurt} damaged ({metal}m {energy}e)"
                           : $"Repair what you can afford — {hurt} damaged, {metal}m {energy}e in full");
        });

        // Grouped by category so a long list stays navigable. Headed in each category's own COLOUR, so
        // this list and the tray's tabs read as the same scheme — the yellow block is your power plant
        // whether you are choosing one or reviewing one.
        foreach (SurfaceBuildingCategory cat in System.Enum.GetValues(typeof(SurfaceBuildingCategory)))
        {
            bool headerAdded = false;
            foreach (var p in new List<PlacedBuilding>(placed))
            {
                if (p.Info.category != cat) continue;
                if (!headerAdded) { CategoryHeader(cat); headerAdded = true; }
                BuildInfraRow(p);
            }
        }
    }

    /// A section heading in its category's colour. Replaces the old plain-accent Header for anything
    /// grouped by category, so the colour scheme is one scheme rather than a tray convention.
    void CategoryHeader(SurfaceBuildingCategory cat)
        => UIFactory.WrapText(sidePanel, $"<b>{SurfaceBuildingCategoryStyle.Name(cat)}</b>",
                              UITheme.SmallSize, SurfaceBuildingCategoryStyle.Of(cat));

    void BuildInfraRow(PlacedBuilding p)
    {
        var cap = p;
        var card = Card();

        // The card itself is the click target, so the whole row selects — not just a button on it.
        var bg = card.GetComponent<Image>();
        var btn = card.gameObject.AddComponent<Button>();
        btn.targetGraphic = bg;
        var colors = btn.colors;
        colors.normalColor = UITheme.RowBg;
        colors.highlightedColor = UITheme.RowBg;
        colors.pressedColor = UITheme.ButtonActive;
        colors.selectedColor = UITheme.RowBg;
        btn.colors = colors;
        btn.navigation = new Navigation { mode = Navigation.Mode.None };
        btn.onClick.AddListener(() =>
        {
            SurfaceSelection.Select(body, cap);
            SimpleAudio.Instance?.PlaySelect();
        });

        // Title: colour chip, name, level. Marked when selected so the list agrees with the map.
        var title = UIFactory.WrapText(card, "", UITheme.SmallSize, UITheme.Text);
        live.Text(title, () =>
        {
            var info = cap.Info;
            string hex = ColorUtility.ToHtmlStringRGB(info.color);
            string mark = SurfaceSelection.IsSelected(cap) ? "<color=#FFF266>» </color>" : "";
            string lvl = cap.CanUpgrade
                ? $"<color=#9FB4C8>Tech Lv {cap.level}/{PlacedBuilding.MaxLevel}</color>"
                : $"<color=#4DFF6E>Tech Lv {cap.level} (max)</color>";
            return $"{mark}<color=#{hex}>•</color> <b>{info.name}</b>  <size=10>{lvl}</size>";
        });

        // Health bar — real data, not a label.
        Bar(card, () =>
        {
            float f = Mathf.Clamp01(cap.health);
            Color c = f > 0.66f ? UITheme.Good : f > 0.33f ? UITheme.Warn : UITheme.Bad;
            return (f, $"{cap.CurrentHealth}/{cap.MaxHealth} HP", c);
        });

        var stats = UIFactory.WrapText(card, "", UITheme.SmallSize, UITheme.SubText);
        live.Text(stats, () =>
        {
            var info = cap.Info;
            // 2026-12-14 Index 2.0: the index multiplier, then the race's ground as its own factor (both are
            // in the Output figure below; RaceResources.GroundNote / GroundMult, never folded into the index).
            string site = Index2.Sited(cap, "terrain-independent");
            float gm = RaceResources.Produces(info) ? RaceResources.GroundMult(body, cap) : 1f;
            if (Mathf.Abs(gm - 1f) >= 0.005f)
                site += $" · <color=#{(gm > 1f ? "5AD88C" : "FF7A6E")}>ground {(gm > 1f ? "+" : "")}{Mathf.RoundToInt((gm - 1f) * 100f)}%</color>";
            string adj = SurfaceBuildManager.AdjacencyBonus(body, cap) > 0f
                ? $" · <color=#8FD0FF>+{SurfaceBuildManager.AdjacencyBonus(body, cap) * 100f:F0}% synergy</color>" : "";

            // Power is now a THIRD multiplier on output, so it has to be visible next to the other two —
            // an Output ×0.35 with no explanation next to it is exactly the kind of unattributed number
            // that sends people reading source code.
            float pf = PowerGrid.PowerFactor(body, cap);
            string power = "";
            if (info.powerDraw > 0f)
            {
                var net = PowerGrid.NetOf(body, cap);
                power = net == null
                    ? " · <color=#FF6659>no grid reaches it</color>"
                    : net.Failed
                        ? $" · <color=#FF6659>Grid {net.index} has no plant</color>"
                        : net.Dead
                            ? $" · <color=#FFBF4D>Grid {net.index} — no plant, on the bank</color>"
                            : net.served >= 0.999f
                                ? $" · <color=#4DFF6E>Grid {net.index}</color>"
                                : $" · <color=#FFBF4D>Grid {net.index} at {net.served * 100f:F0}%</color>";
            }
            return $"({cap.x},{cap.y}) · {site}{adj}{power}\n" +
                   $"<color=#9FB4C8>Output ×{cap.OutputMult * gm * pf * (1f + SurfaceBuildManager.AdjacencyBonus(body, cap)):0.00}</color> (siting × tech level" +
                   $"{(Mathf.Abs(gm - 1f) >= 0.005f ? " × ground" : "")}" +
                   $"{(cap.health < 0.999f ? " × condition" : "")}" +
                   $"{(info.powerDraw > 0f ? " × power" : "")}" +
                   $"{(SurfaceBuildManager.AdjacencyBonus(body, cap) > 0f ? " × synergy" : "")})";
        });

        // BECOME SOMETHING ELSE, in place (2026-12-09): Colony Ship Base -> Planet Capitol, founded Town ->
        // City Center. Its own row, only on buildings that have one (SurfaceBuildManager.HasUpgrade).
        if (SurfaceBuildManager.HasUpgrade(cap))
        {
            var typeUp = UIFactory.Button(card, "", () => { SurfaceBuildManager.Upgrade(body, cap); lastSig = null; }, 22);
            live.Button(typeUp, () =>
            {
                if (!SurfaceBuildManager.HasUpgrade(cap)) return (false, "—");
                var upInfo = cap.Info;
                var toInfo = SurfaceBuildingDatabase.Get(upInfo.upgradesTo.Value);
                bool canUp = SurfaceBuildManager.CanUpgrade(body, cap, out string whyUp);
                int mUp = ColonyManager.DiscCost(upInfo.upgradeMetal), eUp = ColonyManager.DiscCost(upInfo.upgradeEnergy);
                return (canUp, canUp ? $"Upgrade to {toInfo.name} ({mUp}m {eUp}e)" : $"Upgrade to {toInfo.name} — {whyUp}");
            });
        }

        // Upgrade + demolish.
        var row = UIFactory.NewUI(card, "Row"); UIFactory.AddLayout(row, 22);
        var h = row.AddComponent<HorizontalLayoutGroup>();
        h.spacing = 6; h.childControlWidth = true; h.childControlHeight = true; h.childForceExpandWidth = true;

        var up = UIFactory.Button(row.transform, "", () => { SurfaceBuildManager.UpgradeLevel(body, cap); lastSig = null; }, 20);
        live.Button(up, () =>
        {
            if (!cap.CanUpgrade) return (false, "Max tech level");
            bool can = SurfaceBuildManager.CanUpgradeLevel(body, cap, out string why);
            SurfaceBuildManager.LevelUpCost(cap, out int m, out int e);
            return (can, can ? $"Upgrade -> Lv{cap.level + 1} ({m}m {e}e)" : $"Upgrade — {why}");
        });

        // REPAIR sits beside Upgrade because it is the same kind of decision: spend materials on this
        // site rather than somewhere else. It reads "Undamaged" on a healthy structure rather than
        // vanishing, so the row does not change shape every time a quake lands and the player learns
        // the button is there before they need it.
        var fix = UIFactory.Button(row.transform, "", () => { SurfaceBuildManager.Repair(body, cap); lastSig = null; }, 20);
        live.Button(fix, () =>
        {
            if (cap.health >= 0.999f) return (false, "Undamaged");
            bool can = SurfaceBuildManager.CanRepair(body, cap, out string why);
            SurfaceBuildManager.RepairCost(cap, out int m, out int e);
            return (can, can ? $"Repair ({m}m {e}e)" : $"Repair — {why}");
        });

        // DEMOLISH OPENS THE MODE with this building already selected, rather than tearing it down on
        // the spot. Two reasons, and the second is the one that matters:
        //
        //   A twenty-tile farm is not an all-or-nothing proposition any more. The useful verb is "take
        //   those four tiles back", and a button that can only mean "lose the farm" cannot express it.
        //   And the removal is shown on the MAP before it happens, which is where the consequences are —
        //   what it will split, what it will strand off the power grid, what it frees up.
        UIFactory.Button(row.transform, "Demolish", () =>
        {
            EnterDemolition();
            BuildDemolition.PaintWhole(cap);
            lastSig = null;
        }, 20);
    }

    // ---------------- POWER ----------------
    // What the electricity on this world actually reaches, and what it's failing to reach.
    //
    // The map answers "where", so this panel answers "how much" and "is it enough" — a balance per grid,
    // the bank each one is carrying, and a list of everything sitting in the dark. It is deliberately a
    // DIAGNOSTIC view and not a second build tray: the plants and relays are placed from the Build tab
    // like everything else, under ELECTRICAL ENGINEERING. Two places to put a building down would mean
    // two copies of the ghost, the confirm and the rotation handling, all of which live on Build.
    //
    // NOTE on the live closures below: PowerGrid derives fresh PowerNet objects every frame, so a
    // captured `net` would be a snapshot that stops updating the moment the frame ends. Every closure
    // captures the grid's INDEX and looks the grid up again — see NetByIndex.
    void BuildPowerPanel()
    {
        Header("POWER GRID");

        var nets = PowerGrid.Nets(body);

        // Gated on GENERATION, not on whether any grid exists. A world with a node on it has a grid —
        // it just has no power in it, and telling someone with a relay standing right there that there
        // is "no grid at all" would send them to build a second relay.
        //
        // Also gated on the BANK: a world generating nothing but still coasting on charged capacitors
        // has a live grid, a draining reserve and a deadline, and the full panel is the only thing that
        // shows any of that. Bailing out to a "go build a plant" note would hide the countdown.
        if (PowerGrid.TotalGeneration(body) <= 0f && PowerGrid.TotalStored(body) <= 0f)
        {
            Note(nets.Count == 0
                ? "<color=#FFBF4D>Nothing on this world makes power.</color> The map is dark because there is no grid on it at all.\n\n" +
                  "Build a generator from the Build tab under <color=#F5F58C>ELECTRICAL ENGINEERING</color> — a Combustion Plant is cheap and " +
                  "will run on almost anything. A plant lights only the ground immediately around itself; <color=#4DC8FF>Power Nodes</color> " +
                  "are what carry that power anywhere else."
                : "<color=#FF6659>This world has a grid but nothing generating on it.</color> Relays carry power; they don't make it, " +
                  "so a chain of nodes with no plant at the end of it is just wire.\n\n" +
                  "Build a generator from the Build tab under <color=#F5F58C>ELECTRICAL ENGINEERING</color> and anything already " +
                  "standing on this grid will pick it up.");
            return;
        }

        // ---- The world's books ----
        var sum = Card();
        var st = UIFactory.WrapText(sum, "", UITheme.SmallSize, UITheme.Text);
        live.Text(st, () =>
        {
            float gen = PowerGrid.TotalGeneration(body), draw = PowerGrid.TotalDraw(body);
            float net = gen - draw;
            string hex = ColorUtility.ToHtmlStringRGB(net >= 0f ? UITheme.Good : UITheme.Bad);
            int grids = PowerGrid.Nets(body).Count;
            return $"<b>{gen:0.0}</b> generated  ·  <b>{draw:0.0}</b> drawn\n" +
                   $"<color=#{hex}><b>{(net >= 0f ? "+" : "")}{net:0.0} per second</b></color>" +
                   $"  <size=10><color=#9FB4C8>across {grids} grid{(grids == 1 ? "" : "s")}</color></size>";
        });

        // Stored vs capacity — the spec's fill bar. Reads "no capacitors" rather than an empty bar when
        // there's nothing to store with, because an empty bar and a missing building look identical.
        Bar(sum, () =>
        {
            float stored = PowerGrid.TotalStored(body), cap = PowerGrid.TotalStorage(body);
            if (cap <= 0f) return (0f, "no capacitors — nothing banked", UITheme.SubText);
            float f = Mathf.Clamp01(stored / cap);
            Color c = f > 0.5f ? UITheme.Good : f > 0.15f ? UITheme.Warn : UITheme.Bad;
            return (f, $"{stored:0} / {cap:0} banked", c);
        });

        var hint = UIFactory.WrapText(sum, "", UITheme.SmallSize, UITheme.SubText);
        live.Text(hint, () =>
        {
            float net = PowerGrid.TotalGeneration(body) - PowerGrid.TotalDraw(body);
            if (net >= 0f) return "<size=10>Surplus tops up the capacitors first, then goes to the empire's stockpile.</size>";
            return "<size=10><color=#FFBF4D>This world is running at a deficit — it is living off its capacitors, " +
                   "and when they empty everything on the short grids browns out.</color></size>";
        });

        // ---- Per grid ----
        // Separate grids are the whole point of the system, so they're listed separately even when
        // there's only one. Merging them into a single planetary total would hide the exact thing the
        // player is here to see: that grid 2 is failing while grid 1 has power to spare.
        Header(nets.Count == 1 ? "THE GRID" : $"{nets.Count} SEPARATE GRIDS");
        if (nets.Count > 1)
            Note("<size=10>These grids are not connected, so a surplus on one cannot help a shortfall on another. " +
                 "Chain <color=#4DC8FF>Power Nodes</color> between them and they become one grid.</size>");

        foreach (var n in nets) BuildGridCard(n.index);

        // ---- What's in the dark ----
        var dark = PowerGrid.Unpowered(body);
        if (dark.Count > 0)
        {
            Header("IN THE DARK");
            Note($"<color=#FF6659>{dark.Count} structure(s) have no working grid.</color> Anything that needs power falls back " +
                 $"on its own back-up plant and runs at <b>{PowerGrid.UnpoweredFactor * 100f:F0}%</b>. Put a generator nearby, or run " +
                 $"<color=#4DC8FF>Power Nodes</color> out to them from a grid that has power to spare.");
            foreach (var p in dark)
            {
                var cap2 = p;
                var card = Card();
                var t = UIFactory.WrapText(card, "", UITheme.SmallSize, UITheme.Text);
                live.Text(t, () =>
                {
                    var info = cap2.Info;
                    string hex = ColorUtility.ToHtmlStringRGB(info.color);
                    var net = PowerGrid.NetOf(body, cap2);

                    // Three genuinely different faults, and they want three different fixes — so they
                    // are not collapsed into one "unpowered" label. A capacitor draws nothing and can't
                    // be throttled; saying it "wants 0.0" would be nonsense.
                    string fault;
                    if (net == null && info.powerStorage > 0f && info.powerDraw <= 0f)
                        fault = "<color=#FF6659>off the grid — banking nothing</color>";
                    else if (net == null)
                        fault = $"<color=#FF6659>{PowerGrid.ReachText(body, cap2)} — wants {PowerGrid.DrawOf(cap2):0.0}</color>";
                    else
                        fault = $"<color=#FF6659>on Grid {net.index}, which has no plant on it</color>";

                    return $"<color=#{hex}>•</color> <b>{info.name}</b> at ({cap2.x},{cap2.y})  <size=10>{fault}</size>";
                });
            }
        }
    }

    /// Nets are re-derived every frame, so anything that outlives a frame holds the INDEX and re-finds
    /// the grid rather than holding the object.
    PowerNet NetByIndex(int index)
    {
        foreach (var n in PowerGrid.Nets(body)) if (n.index == index) return n;
        return null;
    }

    void BuildGridCard(int index)
    {
        var card = Card();

        var title = UIFactory.WrapText(card, "", UITheme.SmallSize, UITheme.Text);
        live.Text(title, () =>
        {
            var n = NetByIndex(index);
            if (n == null) return "<color=#9FB4C8>grid gone</color>";
            string hex = ColorUtility.ToHtmlStringRGB(PowerGrid.SupplyColor(n));
            return $"<b>Grid {n.index}</b>  <size=10><color=#{hex}>{PowerGrid.SupplyLabel(n)}</color></size>";
        });

        // Supply, as a bar. A grid meeting its load sits full and green; one that doesn't shows exactly
        // how far short it is, which is the number that decides whether you need another plant or
        // another capacitor.
        Bar(card, () =>
        {
            var n = NetByIndex(index);
            if (n == null) return (0f, "", UITheme.SubText);
            if (n.draw <= 0.0001f) return (1f, $"{n.generation:0.0} spare · nothing drawing", UITheme.SubText);

            // The bar tracks what the grid can SUSTAIN, not what it happens to be delivering off the
            // bank this second. A grid generating nothing while its capacitors carry the load is at
            // served = 1, and a full green bar reading "0.0 / 8.5 demanded (100%)" is a sentence that
            // reads as a bug — the bank is a countdown, and the bar is where you'd look to see it.
            float f = Mathf.Clamp01(n.Sustainable);
            string bank = n.served > n.Sustainable + 0.001f ? "  <color=#FFBF4D>· on the bank</color>" : "";
            return (f, $"{n.generation:0.0} / {n.draw:0.0} demanded  ({f * 100f:F0}%){bank}", PowerGrid.SupplyColor(n));
        });

        var detail = UIFactory.WrapText(card, "", UITheme.SmallSize, UITheme.SubText);
        live.Text(detail, () =>
        {
            var n = NetByIndex(index);
            if (n == null) return "";
            var sb = new System.Text.StringBuilder();
            sb.Append($"{n.generators.Count} plant(s) · {n.projectors.Count} projector(s) · {n.consumers.Count} drawing · ");
            sb.Append($"<color=#F5F58C>{n.coverage.Count} tiles lit</color>");
            if (n.storage > 0f)
                sb.Append($"\n<color=#4DC8FF>{n.Stored:0} / {n.storage:0} banked</color> across {n.capacitors.Count} capacitor(s)");
            else if (n.draw > 0f)
                sb.Append("\n<color=#9FB4C8>No capacitors on this grid — it has no reserve to ride a shortfall out on.</color>");

            // The honest diagnosis, in words. A bar tells you the grid is at 60%; this tells you what to
            // go and do about it, which is the only reason anyone opened this tab.
            if (n.Dead)
            {
                sb.Append("\n<color=#FF6659>Nothing on this grid generates.</color> Relays carry power; they don't make it. " +
                          "Build a plant anywhere this grid reaches and everything on it picks it up at once.");
                if (!n.Failed)
                    sb.Append($" <color=#FFBF4D>It is running on {n.Stored:0} banked — full output until that runs out.</color>");
            }
            else if (n.draw > 0.0001f && n.Sustainable < 0.999f)
            {
                float shortfall = n.draw - n.generation;
                sb.Append($"\n<color=#FF6659>Short by {shortfall:0.0}/s.</color> ");
                sb.Append(n.Stored > 0f
                    ? "<color=#FFBF4D>Running on the bank</color> — it holds until the capacitors empty, and then everything here throttles to match."
                    : "Everything on this grid is throttled to match.");
            }
            return sb.ToString();
        });
    }

    // ---------------- SURVEY ----------------
    // ---------------- SITES (points of interest) ----------------
    //
    // What's actually ON this world: ruins, settlements, rich seams, and the anomalies that are just a
    // "?" until somebody goes and looks. This replaces the separate detailed-map window, which drew a
    // second copy of the same terrain purely to hang these markers on it.
    //
    // What you can KNOW about a site is staged like everything else:
    //   surveyed      — the site exists, and its type. Orbit can see that much.
    //   deep survey   — a research ship on the ground. Some sites are only visible from down there.
    //   researched    — what it actually IS. A Mystery reads "?" until studied; that's the whole point
    //                   of it, and it's the only route into the Ancients tech tree.
    void BuildSitesPanel()
    {
        Header("POINTS OF INTEREST");

        // Filtered to what this world has actually given up. Anomalies and rare seams are a level-2
        // finding — see Survey.SiteRevealed, which the map markers use too, so the list and the map
        // always name the same set.
        var pois = new List<PointOfInterest>();
        if (body.pointsOfInterest != null)
            foreach (var poi in body.pointsOfInterest)
                if (Survey.SiteRevealed(body, poi.type)) pois.Add(poi);

        if (pois.Count == 0)
        {
            Note("Nothing of note found here. A deep survey by a research ship sometimes turns up what an orbital pass missed.");
            return;
        }

        if (Survey.LevelOf(body) < 2)
            Note("<color=#FFBF4D>Orbital survey only.</color> Send a research ship to study this world on the ground — some sites can't be seen from orbit at all, and anomalies can't be identified from up there.");

        foreach (var poi in pois)
        {
            var cap = poi;
            var card = Card();

            var t = UIFactory.WrapText(card, "", UITheme.SmallSize, UITheme.Text);
            live.Text(t, () =>
            {
                string hex = ColorUtility.ToHtmlStringRGB(SiteColor(cap));
                var sb = new System.Text.StringBuilder();
                sb.AppendLine($"<color=#{hex}><b>{SiteMark(cap)}</b></color>  <b>{SiteTitle(cap)}</b>");
                sb.AppendLine($"<size=10><color=#9FB4C8>{SiteBlurb(cap)}</color></size>");
                if (cap.IsResearchable)
                    sb.AppendLine($"<size=10><color=#8FD0FF>Study: {cap.researchPointCost} pts · ~{GameCalendar.Duration(cap.researchDuration)} · " +
                                  $"pays {cap.researchReward} pts{(cap.yieldsSchematic ? " · may yield a schematic" : "")}</color></size>");
                return sb.ToString().TrimEnd();
            });

            // Centre the map on it AND light it up. A list entry you cannot find on the map is a list
            // entry; one that takes you there and then flashes the actual ground is a place.
            UIFactory.Button(card, "Show on map", () => FocusSite(cap), 22);

            if (poi.IsResearchable)
            {
                var btn = UIFactory.Button(card, "", () => ResearchTaskManager.Instance?.StartResearch(body, cap), 22);
                live.Button(btn, () =>
                {
                    var rtm = ResearchTaskManager.Instance;
                    if (rtm == null) return (false, "Study — unavailable");
                    if (rtm.IsResearching(cap)) return (false, "Studying…");
                    return rtm.CanStart(body, cap, out string why)
                        ? (true, $"Study this site ({cap.researchPointCost} pts)")
                        : (false, $"Study — {why}");
                });
            }
        }
    }

    // ============================================================================================
    // SITES ON THE GROUND
    //
    // A point of interest has always had a real position (u,v) on the surface, but nothing drew it —
    // the list said a world had ancient ruins and the map showed undifferentiated terrain. These put
    // the site where it actually is: a marked patch of tiles you can see, hover for its report, and
    // jump to from the list.
    //
    // The patch is DERIVED from (u,v) and the site's type rather than stored, so it costs nothing in
    // the save and cannot disagree with the list. Radius by type: a settlement sprawls, an anomaly is
    // a point.
    // ============================================================================================
    RectTransform siteLayer;
    PointOfInterest focusedSite;     // the one currently pulsing, from "Show on map"
    float sitePulseUntil;            // unscaled time the emphasis pulse ends

    /// How many tiles out from its centre a site covers, by kind.
    static int SiteRadius(PointOfInterest p)
    {
        switch (p.type)
        {
            case POIType.Settlement: return 2;        // a town has a footprint
            case POIType.AncientRuins: return 2;      // so does a ruin field
            case POIType.SpecialResource: return 1;   // a seam is tight
            default: return 1;                        // an anomaly is a point
        }
    }

    /// The cells a site covers, clamped to the grid. Longitude wraps; latitude does not (lat/long); on a
    /// cube-sphere the patch carries on across a face seam. u, v are fractions of the tile array.
    List<Vector2Int> SiteCells(PointOfInterest p)
    {
        var cells = new List<Vector2Int>();
        if (body?.surface == null) return cells;

        int w = body.surface.width, h = body.surface.height;
        // p.u, p.v are lat/long (CellUV): on a cube they are not atlas fractions.
        var pc = SphereGrid.UVCell(body.surface, p.u, p.v);
        int cx = pc.x, cy = pc.y;
        int r = SiteRadius(p);

        for (int dy = -r; dy <= r; dy++)
            for (int dx = -r; dx <= r; dx++)
            {
                // Round patch, not square — a square reads as a building, which is the one thing a
                // natural feature must not look like. `> r*r` and not `> r*r + r`: the looser test
                // admits the diagonals at r=1 (1+1=2), which renders a single-tile anomaly as a full
                // 3x3 block — exactly the shape this is avoiding.
                if (dx * dx + dy * dy > r * r) continue;
                // Offset: the old wrap/pole rule on lat/long, and across a face seam on a cube.
                if (!SphereGrid.Offset(w, h, cx, cy, dx, dy, out int sx, out int sy)) continue;
                var sc = new Vector2Int(sx, sy);
                if (!cells.Contains(sc)) cells.Add(sc);   // a cube corner can fold two offsets onto one cell
            }
        return cells;
    }

    /// Jump the map to a site and start it pulsing so the eye lands on it.
    void FocusSite(PointOfInterest p)
    {
        if (p == null) return;
        var mf = SphereGrid.MapFrac(body?.surface, p.u, p.v);
        CentreOn(mf.x, mf.y);
        focusedSite = p;
        sitePulseUntil = Time.unscaledTime + SitePulseSeconds;
        // No rebuild: the markers already exist and SitePulse reads the focus live every frame. Forcing
        // one here would tear down and rebuild the whole side panel on every "Show on map" click.
    }

    const float SitePulseSeconds = 4f;

    /// Draw every visible site's patch onto the marker layer.
    ///
    /// Only for a world that has been surveyed — before that the player has not been there, and a map
    /// dotted with things they have not found would give away the survey's whole payoff.
    // Kept across Rebuilds when nothing about the sites has changed. The patches are a quad per tile with
    // a hover component each, and Rebuild runs for reasons that never touch them (a tab switch, a queued
    // building, a toggled overlay) — tearing them all down and making them again each time was pure
    // churn. The hash covers everything the drawing below reads.
    long siteMarkerKey;

    long SiteMarkerKey()
    {
        long k = 1469598103934665603L;
        k = KeyMix(k, System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(body));
        k = KeyMix(k, body.surface.width); k = KeyMix(k, body.surface.height);
        k = KeyMix(k, body.Surveyed ? 1 : 0); k = KeyMix(k, GameMode.DevMode ? 1 : 0);
        if (body.pointsOfInterest == null) return KeyMix(k, -1);
        k = KeyMix(k, body.pointsOfInterest.Count);
        foreach (var poi in body.pointsOfInterest)
        {
            if (poi == null) { k = KeyMix(k, -2); continue; }
            k = KeyMix(k, System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(poi));
            k = KeyMix(k, (int)poi.type);
            k = KeyMix(k, poi.u.GetHashCode()); k = KeyMix(k, poi.v.GetHashCode());
            k = KeyMix(k, poi.explored ? 1 : 0);
            k = KeyMix(k, Survey.SiteRevealed(body, poi.type) ? 1 : 0);
            k = KeyMix(k, SiteRadius(poi));
            k = KeyMix(k, SiteColor(poi).GetHashCode());
        }
        return k;
    }

    void RefreshSiteMarkers()
    {
        if (siteLayer == null || body?.surface == null) return;

        long key = SiteMarkerKey();
        if (key == siteMarkerKey && siteLayer.childCount > 0) return;
        siteMarkerKey = key;

        for (int i = siteLayer.childCount - 1; i >= 0; i--) Destroy(siteLayer.GetChild(i).gameObject);
        if (!body.Surveyed && !GameMode.DevMode) return;
        if (body.pointsOfInterest == null) return;

        int w = body.surface.width, h = body.surface.height;

        foreach (var poi in body.pointsOfInterest)
        {
            // An anomaly or a rare seam is a READING, not a sighting — the level-2 pass finds those.
            // See Survey.SiteRevealed, which is also what the Survey tab's list filters on, so the map
            // and the list cannot disagree about what has been found.
            if (!Survey.SiteRevealed(body, poi.type)) continue;

            // An UNIDENTIFIED anomaly is drawn faintly — you can see something is there, not what.
            // Keyed off `explored`, the same flag SiteTitle and SiteMark use, so the patch and the words
            // next to it can never disagree about how much is known.
            bool known = poi.explored || poi.type != POIType.Mystery;
            var col = SiteColor(poi);

            // ONE holder per site, carrying a CanvasGroup.
            //
            // The pulse is then a single alpha write per site per frame instead of one per TILE. A
            // colour write dirties a Graphic and forces a canvas re-batch, and a couple of ruin fields
            // is already ~40 tiles — re-tinting all of them every frame, forever, on the canvas that
            // also carries the whole side panel, is the kind of cost that does not show up until the
            // map is busy.
            var holderGO = UIFactory.NewUI(siteLayer, $"Site{poi.type}");
            var holder = holderGO.GetComponent<RectTransform>();
            UIFactory.Stretch(holder);
            var group = UIFactory.Ensure<CanvasGroup>(holderGO);

            foreach (var c in SiteCells(poi))
            {
                var go = UIFactory.NewUI(holder, "c");
                var rt = go.GetComponent<RectTransform>();
                // NORMALISED anchors, exactly like AddCellQuad. mapRT's sizeDelta IS the zoom — it is
                // rewritten on every scroll notch — and Signature carries no zoom term, so nothing
                // rebuilds these on a zoom. Pixel offsets captured at build time would keep their old
                // size and collapse toward the map's corner the moment the player scrolled.
                rt.anchorMin = new Vector2(c.x / (float)w, c.y / (float)h);
                rt.anchorMax = new Vector2((c.x + 1) / (float)w, (c.y + 1) / (float)h);
                rt.offsetMin = new Vector2(0.5f, 0.5f);
                rt.offsetMax = new Vector2(-0.5f, -0.5f);

                var img = go.AddComponent<Image>();
                img.color = new Color(col.r, col.g, col.b, known ? 0.55f : 0.35f);
                // Raycast target ON: hovering a site's ground is how you read it, which is the whole
                // point of putting it on the map. Clicks still reach the map's own probe — uGUI walks
                // UP the parent chain to find a handler, which is the same mechanism the wrap mirrors
                // already rely on.
                img.raycastTarget = true;

                go.AddComponent<SiteHover>().Init(this, poi);
            }

            holderGO.AddComponent<SitePulse>().Init(this, poi, group);
        }
    }

    /// Is this site the one the player just asked to be shown, and still within its pulse window?
    public bool IsSitePulsing(PointOfInterest p) =>
        p != null && p == focusedSite && Time.unscaledTime < sitePulseUntil;

    /// The hover text for a site's ground — the same information the list card carries, so the map and
    /// the list can never say different things.
    public string SiteTooltip(PointOfInterest p)
    {
        if (p == null) return "";
        var sb = new System.Text.StringBuilder();
        string hex = ColorUtility.ToHtmlStringRGB(SiteColor(p));
        sb.AppendLine($"<color=#{hex}><b>{SiteTitle(p)}</b></color>");
        sb.AppendLine(SiteBlurb(p));
        if (!p.surveyed && p.type == POIType.Mystery)
            sb.AppendLine("<size=10><color=#FFBF4D>Not yet identified — a research ship must deep-survey this world.</color></size>");
        else if (p.IsResearchable)
            sb.AppendLine($"<size=10><color=#8FD0FF>Study: {p.researchPointCost} pts · ~{GameCalendar.Duration(p.researchDuration)}</color></size>");
        else if (p.explored)
            sb.AppendLine("<size=10><color=#9FB4C8>Already studied.</color></size>");
        return sb.ToString().TrimEnd();
    }

    /// Scroll the map so a normalized surface position sits in the middle of the viewport.
    void CentreOn(float u, float v)
    {
        if (body?.surface == null || mapRT == null) return;
        ViewOf(body).centre = new Vector2(u, v);
        ApplyView(body);   // clamps it: at the whole-world fit the site is already in view
    }

    static Color SiteColor(PointOfInterest p)
    {
        // A sensor re-survey's new find is bright yellow until explored (AnomalyResurvey, 2026-12-08).
        if (AnomalyResurvey.IsNewFind(p)) return new Color(1f, 0.95f, 0.10f);
        switch (p.type)
        {
            case POIType.Settlement: return new Color(0.30f, 1f, 0.45f);
            case POIType.AncientRuins: return new Color(0.72f, 0.55f, 1f);
            case POIType.SpecialResource: return new Color(0.56f, 0.82f, 1f);
            default: return p.explored ? new Color(0.7f, 0.85f, 1f) : new Color(1f, 0.82f, 0.30f);
        }
    }

    static string SiteMark(PointOfInterest p)
    {
        switch (p.type)
        {
            case POIType.Settlement: return "C";
            case POIType.AncientRuins: return "R";
            case POIType.SpecialResource: return "M";
            default: return p.explored ? "!" : "?";
        }
    }

    /// The site's name — or the absence of one. An unstudied Mystery is deliberately anonymous.
    static string SiteTitle(PointOfInterest p)
        => p.type == POIType.Mystery && !p.explored ? "Unknown anomaly"
         : p.type == POIType.Mystery ? p.revealTitle
         : p.title;

    static string SiteBlurb(PointOfInterest p)
    {
        if (p.type == POIType.Mystery)
            return p.explored ? p.revealText : "Something is down there. Nothing more is known until it's studied.";
        if (p.type == POIType.SpecialResource)
        {
            string ore = p.relatedOre != OreType.None ? OreDatabase.Get(p.relatedOre).displayName : "an unidentified material";
            bool known = p.relatedOre == OreType.None || ResearchManager.IsDiscovered(p.relatedOre);
            return known ? $"A rich {ore} deposit. {p.description}" : $"A rich seam of something unidentified. {p.description}";
        }
        return p.description;
    }

    // ---------------- TERRAIN (Dev Mode sandbox) ----------------
    //
    // The old free-floating Terrain Controls window, moved in here. It edited the body's shared
    // terrainParams and then had to remember to refresh three different viewers by name — the low-res
    // grid, the detailed map, and the 3D globe. Two of those are gone now, and living inside the map it
    // edits means the result is right there as you drag rather than in another window you have to find.
    // Widened mostly toward the cold end so an actually-frozen world is reachable (at 0.05 the equator
    // itself can't clear ~0.06, so every biome classifier's coldest branch fires everywhere). The hot end
    // was already saturating (SampleNormalized clamps temperature to 0..1) well below the old max in the
    // tropics, so 2.2 barely changes anything there; it does still shrink the polar cold cap a bit
    // further than 2.0 did, so it's not purely inert, just mostly cold-end headroom.
    //
    // NOTE: on a body with active terraforming (body.terraforming == true), TerraformVisuals.Compose
    // clamps heat back to [0.30, 2.20] every tick, so a sandbox value below 0.30 won't stick on a world
    // that's actively terraforming — only on one that isn't.
    // WIDENED, to reach both ends of the new −270 °C .. 1000 °C range (PlanetTemperature).
    //
    // The old 0.05 .. 2.2 could not: the temperature law is 288.15·√heat, so 2.2 tops out around 155 °C
    // before greenhouse and type, and a developer could not build a molten world to look at even though
    // the terrain generator now lays magma fields down above 650 °C. Eight reaches ~542 °C on its own,
    // which with a thick atmosphere and a volcanic world's internal heat covers the whole molten band;
    // 0.02 bottoms out near −232 °C, which with an ice world's own modifier reaches the floor.
    //
    // NOTE: on a body with active terraforming (body.terraforming == true), TerraformVisuals.Compose
    // clamps heat back to its own range every tick, so an extreme sandbox value won't stick on a world
    // that's actively terraforming — only on one that isn't.
    const float TempMin = 0.02f, TempMax = 8f;

    // The BioSphere slider drives terrainParams.moisture, whose barren floor is 0.3 and whose lush
    // maximum is 2.0. Named because the 0..1 BioSphere ceiling has to be mapped onto that range in three
    // separate places, and three copies of `Lerp(0.3f, 2f, …)` is three chances to disagree.
    const float BioFloor = 0.3f, BioMax = 2f;

    void BuildTerrainPanel()
    {
        Header("TERRAIN SANDBOX");
        Note("<color=#FFBF4D>Dev Mode.</color> Regenerates this world's surface live. Every map reads the same terrainParams, so what you see here is what the world becomes.");

        // The CLASSIFICATION these sliders produce, live. Generation sets the attributes and the type is
        // derived from them (WorldClassifier); this is the same derivation, so a developer can dial in
        // Mass, Atmosphere, Water and Temperature and watch the world-class change — the spec's
        // "prerequisite settings represented with sliders" made visible.
        var cls = Card();
        Stat(cls, "Classifies as", () => $"<color=#DCE6F0>{WorldClassifier.DescribeLive(body)}</color>");

        var p = body.terrainParams;
        SliderRow("Feature scale", "continent size", 0.4f, 3f, p.scale, v => SetTerrain(0, v));
        // Water Level and Relief are now SEPARATE axes. Water drives seaLevel (slot 5) and only floods;
        // Relief drives elevation amplitude (slot 1) and only changes how tall the land is. They used to
        // be the same number, so dragging water up flattened the mountains rather than drowning them.
        SliderRow("Water Level", "dry world <-> even the peaks drowned", 0f, 1f,
            PlanetTerrainGenerator.WaterLevelFromSeaLevel(p.SeaLevelOrNeutral),
            v => SetTerrain(5, PlanetTerrainGenerator.SeaLevelFromWaterLevel(v)));
        // ---- THE ONE SURFACE-RELIEF SLIDER ----
        //
        // There used to be two, "Elevation range" and "Ruggedness", and between them they could put a
        // mountain anywhere: Ruggedness drove an independent mountain-building noise field that peaked
        // wherever it liked, including in the middle of a plain and in the middle of an ocean. Both are
        // gone, replaced by this — and the replacement is not a rename, it is a different KIND of control.
        //
        // ELEVATION ACCENTUATES WHAT IS ALREADY THERE. A world's shape comes from its geology now: its
        // plates draw its continents, its convergent margins fold up its mountains, its volcanic hotspots
        // pile up their cones (see PlanetTerrainGenerator's elevation pipeline). This slider scales that
        // shape's deviation from sea level, so high ground goes higher and low ground goes lower and
        // ground at the waterline does not move at all. Turn it up and the mountains this world HAS
        // become dramatic; it cannot make one appear where the ground was flat, because there is nothing
        // there to accentuate. That is the request in one sentence.
        //
        // Relief is meaningless on a gas giant — TerraformDiagnosis says so in as many words on the same
        // world ("A gas giant: there is no ground to stand on") — so the control is HIDDEN there rather
        // than greyed. A greyed control asserts the axis exists and is merely unavailable; this axis does
        // not apply to that class of body at all, which is a different statement.
        //
        // Deliberately NOT extended to the other sliders. Atmosphere, Temperature and Feature scale all
        // remain meaningful on a gas giant — it is very much made of atmosphere at a temperature, and the
        // cloud bands the surface renderer draws are laid out by `scale`. Only relief is meaningless.
        bool hasSolidSurface = body.type != CelestialBodyType.GasGiant;

        if (hasSolidSurface)
            SliderRow("Elevation", "flatten toward sea level <-> accentuate this world's own peaks and basins",
                PlanetTerrainGenerator.ElevationMin, PlanetTerrainGenerator.ElevationMax, p.elevation,
                v => SetTerrain(1, v));

        // Dev Mode lets you paint plant life on ANY world (the whole Terrain tab is a Dev sandbox), so the
        // slider is freed there — otherwise it stays gated on a genuinely habitable, biosphere-active world.
        // Without this the range collapses to 0.3..0.3 on a barren world and the handle can't move at all.
        // THE BIOSPHERE CEILING IS REAL EVEN IN DEV MODE.
        //
        // The sandbox used to hand Dev Mode a free 0.3..2.0 range on any world, so you could paint a
        // jungle onto an airless rock. That is now the one slider that is NOT free, because the whole
        // point of the ceiling is that plant life is downstream of water, temperature and air — and a
        // sandbox that ignores its own rule cannot be used to explore the rule.
        //
        // Nothing is actually lost: the Water Level, Temperature and Atmosphere sliders are all right
        // here, and raising them raises this. The ceiling moves when you fix the world, which is the
        // behaviour the spec is describing.
        float bioCeiling01 = BiosphereRules.Ceiling(body);
        float bioCeiling = Mathf.Lerp(BioFloor, BioMax, bioCeiling01);
        bool canGrow = bioCeiling > BioFloor + 0.01f;

        // Open at the world's real state: its moisture if it has a living biosphere, otherwise the barren
        // floor — so the handle position matches what the map is actually showing.
        float bioValue = body.biosphereActive ? Mathf.Min(p.moisture, bioCeiling) : BioFloor;
        SliderRow("BioSphere",
            canGrow ? $"sparse <-> lush plant life  ·  capped at {bioCeiling01 * 100f:F0}%" : "capped — see note below",
            BioFloor, Mathf.Max(bioCeiling, BioFloor + 0.001f), bioValue, v => SetTerrain(2, v));

        if (bioCeiling01 < 0.999f)
            Note($"<color=#FF8F5C>BioSphere capped at {bioCeiling01 * 100f:F0}%:</color> {BiosphereRules.LimitingFactor(body)}. " +
                 $"<size=10><color=#9FB4C8>The ceiling is the average of Water Level ({PlanetTerrainGenerator.WaterLevelFromSeaLevel(p.SeaLevelOrNeutral) * 100f:F0}%) " +
                 $"and how close Temperature is to 1.0 ({BiosphereRules.TemperatureTerm(p.heat) * 100f:F0}%).</color></size>");

        SliderRow("Temperature", "extreme cold <-> extreme heat", TempMin, TempMax, p.heat, v => SetTerrain(3, v));

        // ---- Atmosphere ----
        Header("ATMOSPHERE");
        var air = Card();
        Stat(air, "Atmospheres", () => $"{body.atmospheres:0.#} ({AtmosphereRules.Describe(body)})");
        Stat(air, "Ceiling", () => $"{AtmosphereRules.Ceiling(body):0.#} — mass {body.mass:0.#}" +
                                   (body.hasMagneticField ? "" : ", halved with no magnetic field") +
                                   (body.hasTectonics ? $", +{AtmosphereRules.TectonicBonus(body):0.#} from tectonics" : "") +
                                   (AtmosphereRules.InnerOrbitRetention(WorldClassifier.RelOf(body)) < 0.999f ? ", cut close to the star" : ""));

        // What TERRAFORMING can reach, which is the ceiling above cut again by the heat the world is
        // actually at — the limit air projects clamp to. Shown separately rather than folded into the
        // line above because the two differ for a reason worth seeing: the ceiling is structural (mass,
        // core, orbit), this one is reversible, and watching it climb as the Temperature slider comes
        // down is the clearest demonstration of why shades come before processors.
        Stat(air, "Terraformable to", () =>
        {
            float sustainable = AtmosphereRules.SustainableCeiling(body);
            float heatKeep = AtmosphereRules.HeatRetention(Mathf.Max(0f, body.mass), body.terrainParams.heat);
            return $"{sustainable:0.#}" + (heatKeep < 0.999f ? $" — {(1f - heatKeep) * 100f:F0}% boils off at this temperature" : "")
                   + $" (headroom {AtmosphereRules.Headroom(body):0.#})";
        });

        SliderRow("Atmosphere", "vacuum <-> gas-giant deep", 0f, 12f, body.atmospheres, v =>
        {
            body.atmospheres = AtmosphereRules.Quantize(v);
            SetAtmosphere();
        });

        UIFactory.Button(air, body.hasMagneticField ? "Magnetic field: ON — remove it" : "Magnetic field: OFF — give it one", () =>
        {
            body.hasMagneticField = !body.hasMagneticField;
            // Losing the field halves the ceiling, so anything above the new ceiling has to go with it —
            // otherwise the sandbox would show a world holding more air than its own ceiling allows.
            body.atmospheres = Mathf.Min(body.atmospheres, AtmosphereRules.Ceiling(body));
            SetAtmosphere();
        }, 24);

        // THE RUGGEDNESS SLIDER USED TO BE HERE, and it is gone rather than moved.
        //
        // It drove `ridge`, an independent mountain-building noise field that the classifiers thresholded
        // directly (`ridge > 0.82` is Mountains on most world types). That field is what put mountains in
        // the middle of plains and on the floors of oceans: it peaked wherever the noise peaked, with no
        // relationship to how the ground got there. Ridge is DERIVED now — from the height the geology
        // produced, plus the collision or the vent that produced it (PlanetTerrainGenerator.
        // RidgeFromRelief) — so there is no longer an independent axis for a slider to drive, and adding
        // one back would mean adding the artefact back with it.
        //
        // What the slider was really for is served by Elevation above: a world with dramatic mountains is
        // a world whose existing peaks are accentuated, not one with extra roughness sprinkled over it.

        Header("GEOLOGY");
        var geo = Card();
        Stat(geo, "Plate tectonics", () => body.hasTectonics
            ? "<color=#FF8F5C>active</color> — its plates draw its continents and fold its mountains"
            : "<color=#9FB4C8>none</color> — no plates, so no continental margins");
        Stat(geo, "Geothermal", () => GeothermalMap.Label(body));
        Stat(geo, "Rotation", () => RotationRules.Describe(body) +
            (body.hasMagneticField ? " — fast enough for a magnetic field" : " — too slow for a magnetic field"));

        Header("SEED");
        var seed = Card();
        Stat(seed, "Terrain seed", () => $"{body.terrainSeed:F0}");
        UIFactory.Button(seed, "Randomize (new world, same settings)", () =>
        {
            body.terrainSeed = Random.Range(0f, 10000f);
            RegenerateTerrain();
        }, 24);

        UIFactory.Button(sidePanel, "Reset to default", () =>
        {
            // Restore the world as it was GENERATED — its original terrain seed and the per-world
            // natural params — not the flat NoiseParams.Default. This is the way back to the planet you
            // started with after rerolling the seed above or dragging the sliders.
            body.terrainSeed = body.naturalSeed;
            body.terrainParams = body.naturalParams;
            RegenerateTerrain();
            lastSig = null;    // rebuild so the sliders and seed readout snap back to the restored values
        }, 26);
    }

    void SliderRow(string label, string hint, float min, float max, float value, System.Action<float> onChanged)
    {
        var card = Card();
        UIFactory.WrapText(card, $"<b>{label}</b>  <size=10><color=#9FB4C8>{hint}</color></size>", UITheme.SmallSize, UITheme.Text);
        UIFactory.LabeledSlider(card, "", min, max, value, onChanged, "F2", 34f);
    }

    // 0=scale 1=elevation(Water Level) 2=moisture(BioSphere) 3=heat 4=ridge
    void SetTerrain(int which, float v)
    {
        if (body == null) return;
        var p = body.terrainParams;
        switch (which)
        {
            case 0: p.scale = v; break;
            case 1: p.elevation = v; break;
            // In the Dev sandbox the BioSphere slider paints plant life directly: dragging it above the
            // floor switches the world's biosphere ON (which lifts the generator's no-biosphere moisture
            // floor in SampleNormalized so plants actually appear), and dragging back to the floor switches
            // it OFF (barren). Outside Dev Mode the biosphere gates stand and moisture stays capped at the
            // floor. Re-checked here (not just at the slider's max bound) so a value set before conditions
            // changed can't linger above the ceiling once something else moves it.
            case 2:
            {
                // Clamped to the LIVE ceiling, recomputed here rather than trusting the slider's bound —
                // a value set while the world was wet and temperate must not survive dragging the
                // temperature to 2.0 afterwards. This is the one place that guarantee can be made, since
                // every other slider routes through this same method.
                float ceiling = Mathf.Lerp(BioFloor, BioMax, BiosphereRules.Ceiling(body));
                p.moisture = Mathf.Clamp(v, BioFloor, Mathf.Max(BioFloor, ceiling));
                if (GameMode.DevMode) body.biosphereActive = p.moisture > BioFloor + 0.01f;
                break;
            }
            case 3: p.heat = v; break;
            // Ridge no longer has a slider — it is derived from the ground the geology raised (see the
            // note where the Ruggedness slider used to be). The case survives because `ridge` is still a
            // real field in the save format and in every world's captured natural params, and a future
            // terraforming project that genuinely flattens or roughens a whole world would come through
            // here. Nothing in the UI reaches it today.
            case 4: p.ridge = v; break;
            // Sea level — the height the water sits at, independent of how tall the land is.
            case 5: p.seaLevel = Mathf.Clamp01(v); break;
        }
        body.terrainParams = p;

        // ONLY THE SLIDERS THAT FEED THE CEILING RE-CLAMP IT.
        //
        // The ceiling is a function of water level and temperature, so dragging the world hotter or drier
        // has to take the plant life down with it. Ruggedness and Feature scale are NOT inputs to it, and
        // running the clamp for them was actively harmful: no world's generated moisture had ever been
        // checked against a ceiling that did not exist until now, so nudging Ruggedness by one pixel
        // could silently strip a world's vegetation on an axis the player never touched — irreversibly,
        // since dragging it back does not restore the old moisture.
        //
        // Case 2 does its own clamp against the same value, so it is not listed here.
        if (which == 3 || which == 5) ClampBiosphereToCeiling();

        RegenerateTerrain();
    }

    /// Everything that has to happen after the sandbox changes a world's AIR.
    ///
    /// The atmosphere controls sit outside SetTerrain, so they were bypassing all of its consequences.
    /// Air is not a cosmetic number: it multiplies the biosphere ceiling, and below 0.6 atmospheres it
    /// takes the surface water with it. Dragging Atmosphere to zero used to leave a jungle standing on a
    /// drowned world in a hard vacuum, with the BioSphere slider's own "capped at N%" note still
    /// reporting the old figure, because nothing rebuilt the panel either.
    void SetAtmosphere()
    {
        AtmosphereRules.ApplyWaterLoss(body);   // thin air boils the oceans off first
        ClampBiosphereToCeiling();              // then whatever was living in them
        RegenerateTerrain();
        Rebuild();                              // the cap note and the slider bounds both moved
    }

    /// Pull plant life back down to whatever the world can currently support.
    ///
    /// Shared because three different things move the ceiling — temperature, water level, and atmosphere
    /// — and the atmosphere controls live in a different method entirely. When this only existed inline
    /// in SetTerrain, dragging Atmosphere from 3 to 0 left a jungle standing in a hard vacuum: the exact
    /// thing the ceiling was added to prevent, reachable from the slider directly above it.
    void ClampBiosphereToCeiling()
    {
        if (body == null) return;

        float cap = Mathf.Lerp(BioFloor, BioMax, BiosphereRules.Ceiling(body));
        var p = body.terrainParams;
        if (p.moisture <= cap) return;

        p.moisture = Mathf.Max(BioFloor, cap);
        body.terrainParams = p;

        // Cleared regardless of Dev Mode. The old guard only touched the flag inside the Dev arm, so a
        // world could end up sitting at the barren moisture floor with biosphereActive still true —
        // reported as living, rendered as dead.
        if (p.moisture <= BioFloor + 0.01f) body.biosphereActive = false;
    }

    void RegenerateTerrain()
    {
        if (body == null) return;
        body.surface = PlanetTerrainGenerator.GenerateSurface(body);
        OreGenerator.Populate(body);

        // The grid the cursor was over no longer exists — and a regenerated surface can come back at a
        // different resolution, so the remembered cell may not even be a cell any more. Dropped here
        // rather than left for the next mouse move, because the readouts refresh every frame and the
        // mouse may never move again.
        hoverCell = new Vector2Int(-1, -1);
        hoverValid = false;

        // Every derived read of the surface has to be dropped, or the map shows a new world scored
        // against the old one's statistics.
        SurfaceIndex.InvalidateStats(body);

        // ...and the habitability rating, which reads the same climate, air, water and life the sliders just
        // moved. It used to be left alone here, so a world warmed, watered and seeded in the sandbox kept the
        // rating it had as a frozen rock. The home world's difficulty-set rating stays locked.
        if (!body.habitabilityLocked && body.hostStar != null && SpeciesManager.Current != null)
            body.habitability = Habitability.Rate(body.hostStar, SpeciesManager.Current, body);

        RefreshMapTexture();                                   // this window's map
        PlanetAppearance.RefreshTexture(body, body.visualObject);   // and the globe in space
    }

    void BuildSurveyPanel()
    {
        // Folded from the retired Inspector body window (Raptok's mapping: Climate, Ores, Terraform all
        // land on the Survey tab). Climate first (what the world IS), then its ores, then how to fix it,
        // then Sites (points of interest), then the index overlays and the power grid.
        // The survey's own progress first: level, live bar, ETA, ship — for the world and its moons.
        SurveyProgressUI.BuildSection(sidePanel, body, live);
        BuildSurveyClimate();
        BuildSurveyOres();
        // Terraforming has its own tab now (Tab.Terraform); Survey is about what the world IS.
        // Points of interest — folded from the retired Sites tab, which required a survey to reveal what's
        // on the world. Keep that gate now that Survey itself is always open.
        if (body.Surveyed || GameMode.DevMode) BuildSitesPanel();

        Header("INDEX OVERLAYS");
        // SHOW, DON'T TELL (2026-10-09). This was two paragraphs on floors, bands and plate lines; the
        // legend strips below already show every band's colour and starting value, so one line is enough.
        Note("<color=#9FB4C8>Each overlay lights up where a building belongs. Brighter is better.</color>");

        AddIndexToggle(SurfaceIndexKind.None, "None (plain terrain)");
        // PRESENT, not All. An index this world has nothing for — hydrology on a dry rock, farmland on a
        // sterile one, geothermal on a world with no plates and no plumes — is not offered at all. It is
        // not locked and it is not greyed: greying says "not yet", and there is no yet. See
        // SurfaceIndex.Present, which is re-asked every rebuild, so terraforming water onto a world makes
        // its Hydro row appear.
        foreach (var k in SurfaceIndex.All)
            if (SurfaceIndex.Present(body, k)) AddIndexToggle(k, null);

        // The power grid — folded from the retired Power tab. Its map overlay is a Survey overlay now,
        // reachable from this toggle (mutually exclusive with the index ramps); the diagnostic panel is
        // shown below for a world of yours that's settled, since a grid only exists once something's built.
        AddPowerToggle();
        // "Show tectonics" USED TO BE A TOGGLE HERE. The plate lines and push arrows come up with the
        // Geothermal index now — see the note where AddTectonicsToggle was.
        if (body.owner == FactionManager.Player && body.settled)
            BuildPowerPanel();

        // THE PER-TILE READOUT IS NOT HERE ANY MORE. It moved to the window anchored to the cursor,
        // under the tile's name and temperature — see AppendIndexReadout. It was always a readout about
        // wherever the pointer is, and putting it in a side panel meant reading it cost a look away from
        // the tile and a look back, by which time the number was no longer about anywhere in particular.
        Note("<color=#9FB4C8>Point at a tile to see its numbers.</color>");
    }

    void AddIndexToggle(SurfaceIndexKind k, string labelOverride)
    {
        var card = Card();
        var group = card.gameObject.AddComponent<CanvasGroup>();

        if (k != SurfaceIndexKind.None)
        {
            // THE LEGEND IS THE MAP, one cell per band. It draws Highlight and Outline at exactly the
            // band values the overlay uses, so the strip is a sample of the real thing rather than an
            // approximation of it — and it stops where the overlay stops, because a legend showing
            // colours the map no longer paints is worse than no legend.
            //
            // Each cell carries its band's own outline down its right-hand edge, which is what the map
            // does at the boundary between two bands. Read left to right it is x0.75 .. x1.25 (Index 2.0).
            int steps = SurfaceIndex.Steps(k);
            var strip = UIFactory.NewUI(card, "Ramp"); UIFactory.AddLayout(strip, 14);
            var srt = strip.GetComponent<RectTransform>();
            for (int i = 0; i < steps; i++)
            {
                float t = steps > 1 ? i / (float)(steps - 1) : 1f;
                var cell = UIFactory.Panel(srt, "s", SurfaceIndex.Highlight(k, t));
                cell.raycastTarget = false;
                var qrt = cell.rectTransform;
                qrt.anchorMin = new Vector2(i / (float)steps, 0); qrt.anchorMax = new Vector2((i + 1) / (float)steps, 1);
                qrt.offsetMin = Vector2.zero; qrt.offsetMax = Vector2.zero;

                var line = UIFactory.Panel(qrt, "edge", SurfaceIndex.Outline(k, t));
                line.raycastTarget = false;
                var lrt = line.rectTransform;
                lrt.anchorMin = new Vector2(0.86f, 0f); lrt.anchorMax = Vector2.one;
                lrt.offsetMin = Vector2.zero; lrt.offsetMax = Vector2.zero;

                // 2026-12-14 Index 2.0: one cell per MULTIPLIER step, x0.75 .. x1.25. Eleven cells are too
                // narrow for eleven labels, so every other one is named (.75, .85, .95, 1.05, 1.15, 1.25)
                // in the number colours the map's per-tile figures use (white at x1.00, greener above,
                // yellow -> orange -> red below), on a dark pip so they read over any index's hue.
                if (i % 2 == 0)
                {
                    float legendM = Index2.MinMult + i * Index2.StepSize;
                    var lab = UIFactory.Text(qrt, $"<color=#{Index2.HexOf(legendM)}>{legendM:0.00}</color>".Replace(">0.", ">."),
                                             9, Color.white, TextAlignmentOptions.Center);
                    lab.raycastTarget = false;
                    lab.outlineWidth = 0.25f;
                    lab.outlineColor = new Color32(0, 0, 0, 255);
                    lab.overflowMode = TextOverflowModes.Overflow;
                    UIFactory.Stretch(lab.rectTransform);
                }
            }
            Note(card, SurfaceIndex.Describe(k));
            // Index 2.0 (2026-12-14): what the strip's numbers mean, once.
            Note(card, $"<size=10><color=#9FB4C8>Each band is an output multiplier: ×1.00 is a building's base output; " +
                       $"×{Index2.MinMult:0.00} to ×{Index2.MaxMult:0.00} in steps of {Index2.StepSize:0.00}. Uncoloured ground has none.</color></size>");
            // Which of the player's race's buildings do better or worse on this ground (2026-12-14, RaceResources).
            string raceTag = RaceResources.IndexTag(k);
            if (raceTag.Length > 0) Note(card, raceTag);

            // ---- PLATES GET SAID OUT LOUD ----
            //
            // Whether a world has continental plates is the single most consequential fact the
            // Geothermal Index carries: it decides where the mountains came from, where the rifts are,
            // where quakes can reach, and whether those faint 40% lines on the map are boundaries or
            // just quiet ground. It was legible only by looking at the map and knowing what to look
            // for. In the index's own red, so it reads as part of the overlay rather than as a caption.
            if (k == SurfaceIndexKind.Geothermal && body != null)
            {
                string hex = ColorUtility.ToHtmlStringRGB(SurfaceIndex.Outline(SurfaceIndexKind.Geothermal));
                Note(card, TectonicsMap.Active(body)
                    ? $"<color=#{hex}><b>Continental plates.</b> Faint lines are plate boundaries.</color>"
                    : $"<color=#{hex}><b>No plates.</b> Pressure comes from hotspots only.</color>");
            }
        }

        // Picking an index no longer switches the grid off — they draw on separate layers now, and the
        // exclusivity was asymmetric anyway: index-then-power worked, power-then-index killed the grid
        // with nothing on screen to explain why.
        var btn = UIFactory.Button(card, "", () =>
        {
            // The card and the icon on the map are two views of one switch. Toggling through
            // IndexToggles means pressing either one moves both, rather than the tab quietly holding a
            // different opinion from the map it is describing.
            IndexToggles.ToggleSystem(body, k);   // the planet and its moons together, like the map bar
            // No rebuild: the map repaints on IndexToggles.Version (Update) and this card's caption is live.
        }, 24);
        live.Button(btn, () =>
        {
            bool on = IndexToggles.IsOn(body, k);   // an index and the power grid can both be up
            string nm = labelOverride ?? SurfaceIndex.Name(k);
            if (k == SurfaceIndexKind.None) return (true, on ? $"• {nm}" : nm);
            if (!SurfaceIndex.Unlocked(body, k)) return (false, $"{nm} — {SurfaceIndex.LockReason(body, k)}");
            // The resource this index finds leads the caption, as on the map's index buttons (ResourceIcons).
            return (true, on ? $"{IndexResourceTag(k)} • {nm} (showing)" : $"{IndexResourceTag(k)} Show {nm}");
        }, group);
    }

    /// The inline symbol of the resource an index finds, or "" (cached strings, no allocation).
    static string IndexResourceTag(SurfaceIndexKind k)
        => ResourceIcons.ForIndex(k, out var res) ? ResourceIcons.Tag(res) : "";

    // The power-grid overlay toggle — the Power tab's map view, now one of the Survey overlays. Picking
    // it clears any index ramp; picking an index clears it. Only meaningful on a settled world of yours,
    // so it disables itself elsewhere with the reason on the button.
    void AddPowerToggle()
    {
        var card = Card();
        var group = card.gameObject.AddComponent<CanvasGroup>();
        Note(card, "<color=#2E9EFF>■</color> grid   <color=#C7F5FF>■</color> plants & relays — where the electricity reaches.");
        var btn = UIFactory.Button(card, "", () =>
        {
            showPowerOverlay = !showPowerOverlay;
            // The power grid no longer clears the chosen index — it has its own layer above the pieces
            // and the two are legible together.
            lastSig = null;
        }, 24);
        live.Button(btn, () =>
        {
            if (body.owner != FactionManager.Player || !body.settled)
                return (false, "Power grid — settle this world first");
            return (true, showPowerOverlay ? "• Power grid (showing)" : "Show power grid");
        }, group);
    }

    // ============================================================================================
    // THE PLATE VIEW — no longer a toggle of its own
    //
    // There used to be a "Show tectonics" button here, mutually exclusive with the index ramps: picking
    // it cleared the chosen index and picking an index cleared it. That WAS the two-systems problem, in
    // UI form. A player wanting to know where the crust was hot had one map, a player wanting to know
    // where the plates were had a different one, and the two could not be looked at together — which is
    // exactly how a red fault line ended up running across ground the Heat Index called cold.
    //
    // Selecting the GEOTHERMAL index now draws the plate lines and the per-plate push arrows over its own
    // ramp (see RefreshIndexOverlay / PaintPlateLines / DrawPlateArrows). One map, and it answers both
    // questions at once, because they were always one question.
    //
    // The one thing genuinely lost is the plate-OWNERSHIP wash — a flat tint per plate. It is not missed:
    // the plates are still bounded by their own drawn margins and still carry their arrows, so which
    // continent is which reads off the lines. Putting a per-plate tint under an index ramp would mean two
    // colour scales competing for the same pixels, and the index is the one carrying the numbers.
    //
    // What remains of that overlay — RefreshTectonicsOverlay — is kept and unreferenced rather than
    // deleted, because "show me the raw plate partition" is a fair thing for a future Dev-Mode tool to
    // want and it is thirty lines.
    // ============================================================================================

    // ---- Folded from the Inspector body window (Climate / Ores / Terraform) ----

    // The world as a PLACE: what the sky looks like, how long a day is, and how well it fits your species.
    void BuildSurveyClimate()
    {
        var b = body;
        var s = SpeciesManager.Current;

        Header("THE WORLD");
        var card = Card();
        UIFactory.WrapText(card, ClimateProse(b, s), UITheme.SmallSize, UITheme.Text);

        Header("STARLIGHT & ORBIT");
        var orbit = Card();
        Stat(orbit, "Distance from star", () => $"{b.distanceFromStar:F1} units");
        Stat(orbit, "Orbital radius", () => $"{b.orbitRadius:F1}");
        Stat(orbit, "Year", () => GameCalendar.Duration(OrbitalMechanics.PeriodSeconds(b.orbitSpeed)));
        Stat(orbit, "Eccentricity", () => $"{b.eccentricity:F2}");
        Stat(orbit, "Average Temperature", () =>
        {
            float c = PlanetTemperature.BodyAverageCelsius(b);
            string hex = ColorUtility.ToHtmlStringRGB(PlanetTemperature.GradientColor(c));
            return $"<color=#{hex}>{PlanetTemperature.Label(c)}</color>";
        });
        Stat(orbit, "Axial tilt", () => $"{b.inclination:F0}°" + (Mathf.Abs(b.inclination) > 28f ? "  <color=#FFBF4D>(severe seasons)</color>" : ""));
        // The DAY, in days, plus which way round it turns and whether that is enough to run a dynamo.
        // Degrees per second is the stored unit and was never a figure a player could reason about; a
        // rotation period in the same days the rest of the game now counts in is (see GameCalendar).
        Stat(orbit, "Day length", () =>
        {
            string s = RotationRules.Describe(b);
            if (Mathf.Abs(b.spinSpeed) < RotationRules.MagneticFieldSpin)
                return s + "  <color=#FFBF4D>(too slow for a magnetic field)</color>";
            return s;
        });

        if (b.hostStar != null)
        {
            Header("HOST STAR");
            var star = Card();
            Stat(star, "Temperature", () => $"{b.hostStar.temperatureK:F0} K");
            Stat(star, "Luminosity", () => $"{b.hostStar.luminosity:F2}×");
            Stat(star, "Habitable zone", () =>
                Habitability.GetZone(b.hostStar, s, out float inner, out float outer)
                    ? $"{inner:F1} – {outer:F1} for {s.name}" + (b.distanceFromStar >= inner && b.distanceFromStar <= outer
                        ? "  <color=#4DFF6E>(this world is inside it)</color>"
                        : "  <color=#FFBF4D>(this world is outside it)</color>")
                    : "none — this star has no habitable band");
        }

        Header("HOW YOUR SPECIES SEES IT");
        var spec = Card();
        Note(spec, $"{s.name}: {s.habitat}");
        Stat(spec, "Affinity for this world type", () =>
        {
            float a = s.Affinity(b.type);
            string hex = Habitability.ScoreColorHex(a * 100f);
            return $"<color={hex}>{a * 100f:F0}%</color>" +
                   (a < Habitability.HabitableAffinity ? "  <color=#FFBF4D>— the wrong kind of world for them</color>" : "");
        });
        Note(spec, $"They would rather be on a {TerraformDiagnosis.Pretty(s.BestType())}. " +
                   (s.PrefersDry ? "They need it dry." : "They need liquid water."));
    }

    // A readable paragraph — what it would actually be like to stand here. Ported from the Inspector.
    static string ClimateProse(CelestialBody b, Species s)
    {
        var parts = new List<string>();

        switch (b.type)
        {
            case CelestialBodyType.OceanPlanet: parts.Add("A world of open ocean, broken only by island chains and storm fronts."); break;
            case CelestialBodyType.IcePlanet: parts.Add("A frozen world. Its water is all here — locked in glaciers kilometres deep."); break;
            case CelestialBodyType.VolcanicPlanet: parts.Add("A furnace world of magma fields and ash skies, lit from below as much as above."); break;
            case CelestialBodyType.BarrenPlanet: parts.Add("A dead rock. No air, no water, no magnetic field — just dust and hard radiation."); break;
            case CelestialBodyType.RockyPlanet: parts.Add("A rocky world with real ground underfoot and weather worth the name."); break;
            case CelestialBodyType.GasGiant: parts.Add("A gas giant: banded storms the size of continents, and no surface to stand on at all."); break;
            case CelestialBodyType.Moon: parts.Add("A moon, locked to its primary."); break;
            default: parts.Add("A small body."); break;
        }

        if (b.hostStar != null && Habitability.GetZone(b.hostStar, s, out float inner, out float outer))
        {
            if (b.distanceFromStar < inner) parts.Add($"It sits closer to its star than {s.name} can comfortably bear — too much light, too much heat.");
            else if (b.distanceFromStar > outer) parts.Add($"It orbits out beyond the light {s.name} needs; the sun here is a bright star and little more.");
            else parts.Add($"It sits squarely in the band {s.name} can live in.");
        }

        // Describe the water actually on the surface (its Water Level), not the disconnected Water resource
        // number, and call out frozen water as frozen rather than absent.
        float surfaceWater = PlanetTerrainGenerator.WaterLevelFromSeaLevel(b.terrainParams.SeaLevelOrNeutral);
        if (surfaceWater < 0.15f) parts.Add("There is essentially no water on the surface.");
        else if (!BiosphereRules.HasLiquidWaterClimate(b)) parts.Add("Its water is all here — but frozen solid.");
        else if (surfaceWater > 0.6f) parts.Add("Water is abundant — arguably too abundant.");
        else parts.Add("There is some liquid water.");

        if (b.surfaceSize <= 4) parts.Add("It is small enough that gravity is a suggestion and any atmosphere drifts away.");
        else if (b.surfaceSize >= 14) parts.Add("It is massive, and holds a deep, heavy atmosphere.");

        return string.Join(" ", parts);
    }

    // What is in the ground, and whether you have researched it. Discovering happens on survey; the Codex
    // is where an ore's uses are unlocked. Gated on the survey state, since orbit can't read the seams.
    void BuildSurveyOres()
    {
        // Ores are switched off (OreGenerator.Enabled); a section that can only ever say "none" is noise.
        if (!OreGenerator.Enabled) return;
        var b = body;

        Header("MINERAL SURVEY");
        if (!b.Surveyed) { Note("Survey this world to reveal the ore deposits in its crust."); return; }

        var ores = OreGenerator.OresOnBody(b);
        if (ores.Count == 0) { Note("No ore deposits were found on this world."); return; }

        Note($"{ores.Count} ore type(s) present. Surveying DISCOVERS an ore; researching it in the Codex unlocks its uses.");

        foreach (var ore in ores)
        {
            var captured = ore;
            var info = OreDatabase.Get(ore);
            var card = Card();
            var title = UIFactory.WrapText(card, "", UITheme.SmallSize, UITheme.Text);
            live.Text(title, () =>
            {
                bool k = ResearchManager.IsDiscovered(captured);
                bool r = ResearchManager.IsResearched(captured);
                string state = r ? "<color=#4DFF6E>researched</color>"
                             : k ? "<color=#FFBF4D>discovered — not yet researched</color>"
                                 : "<color=#9FB4C8>undiscovered</color>";
                return $"<b>{(k ? info.displayName : "??? — unidentified")}</b>  <size=10>Tier {info.tier} · {info.baseValue}cr · {state}</size>";
            });

            if (!ResearchManager.IsDiscovered(ore)) { Note(card, "Click its deposits on the surface map, or survey this world, to identify it."); continue; }
            Note(card, info.description);
            string raceOre = RaceResources.OreTag(ore);   // "Pyrothians: prized (volcanic ground +20%) — study -20%"
            if (raceOre.Length > 0) Note(card, raceOre);
            if (ResearchManager.IsResearched(ore))
            {
                UIFactory.WrapText(card, $"<color=#8FD0FF>Uses:</color> {info.uses}", UITheme.SmallSize, UITheme.Text);
                UIFactory.WrapText(card, $"<color=#FFBF4D>Refining:</color> {info.refining}", UITheme.SmallSize, UITheme.Text);
            }
            else
            {
                var btn = UIFactory.Button(card, "", () => ResearchManager.Research(captured), 24);
                live.Button(btn, () =>
                {
                    bool can = ResearchManager.CanResearch(captured);
                    int cost = RaceResources.StudyCost(captured);   // the player's race's price (2026-12-14)
                    return (can, can ? $"Research {info.displayName} ({cost} pts)"
                                     : $"Research — need {cost} pts (have {ResearchManager.ResearchPoints})");
                });
            }
        }
    }

    // What is wrong with this world for your species, its habitability ceiling, and the road to fixing it:
    // a live terraform toggle, the fault list, and a link to the full projects console.
    /// The Terraform tab (2026-10-09): everything about changing this world, moved here from Survey —
    /// the habitability ceiling, the toggle, the fault list and the projects console.
    void BuildTerraformPanel()
    {
        Note("<color=#9FB4C8>What is wrong with this world for your species, and what can be done about it.</color>");
        BuildSurveyTerraform();
    }

    void BuildSurveyTerraform()
    {
        var b = body;
        var s = SpeciesManager.Current;

        // A GAS GIANT KEEPS THE PROJECTS AND LOSES THE CLIMATE.
        //
        // There is no surface, so the climate half of this tab is meaningless on one: nothing to warm, wet
        // or thicken, a habitability ceiling Habitability short-circuits to nothing anyway, and a terraform
        // toggle offering to change the weather on a body with no ground under it. The Inspector hides its
        // Terraform tab outright for exactly that reason.
        //
        // But it must not be a DEAD END, which is what returning early here made it. Shellworld
        // Construction is gated on this body type and nothing else (see Terraforming's project table) and
        // it is the one project that turns a gas giant into somewhere you can stand — so the single useful
        // thing you can do about a gas giant had no way to be reached from the gas giant's own panel. Skip
        // the ceiling, the bar and the toggle; keep the diagnosis, which names NoSurface as the problem,
        // and keep the console that can actually fix it.
        bool noSurface = b.type == CelestialBodyType.GasGiant;

        if (!noSurface)
        {
            Header("HABITABILITY CEILING");
            var card = Card();
            var t = UIFactory.WrapText(card, "", UITheme.SmallSize, UITheme.Text);
            live.Text(t, () =>
            {
                float now = b.habitability, ceiling = Colony.TerraformCeiling(b);
                float reach = TerraformProjects.ReachableCeiling(b, s), pot = TerraformProjects.PotentialCeiling(b, s);
                return $"Now <color={Habitability.ScoreColorHex(now)}><b>{now:F0}%</b></color>  ->  " +
                       $"ceiling today <color={Habitability.ScoreColorHex(ceiling)}><b>{ceiling:F0}%</b></color>  ->  " +
                       $"with researched projects <color={Habitability.ScoreColorHex(reach)}><b>{reach:F0}%</b></color>  ->  " +
                       $"with all known science <color={Habitability.ScoreColorHex(pot)}><b>{pot:F0}%</b></color>\n" +
                       $"<color=#9FB4C8>Colonizable at {Colony.FoundThreshold:F0}%.</color>";
            });

            Bar(sidePanel, () => (b.habitability / 100f, $"{b.habitability:F0}% habitable", Habitability.ScoreColor(b.habitability)));

            var mgr = ColonyManager.Instance;
            if (mgr != null)
            {
                var tf = UIFactory.Button(sidePanel, "", () => { mgr.ToggleTerraform(b); lastSig = null; }, 26);
                live.Button(tf, () =>
                {
                    if (b.habitability >= Colony.FoundThreshold && !b.terraforming) return (false, "Already habitable");
                    if (!Colony.CanReachLivable(b) && !b.terraforming) return (false, $"Can't be made livable for {s.name} — run projects below first");
                    return (true, b.terraforming ? "Stop terraforming" : "Start terraforming (consumes water, energy, metal)");
                });
            }
        }

        Header("WHAT IS WRONG WITH THIS WORLD");
        var issues = TerraformDiagnosis.Analyze(b, s);
        if (issues.Count == 0) UIFactory.WrapText(sidePanel, $"<color=#4DFF6E>Nothing — this world already suits {s.name}.</color>", UITheme.SmallSize, UITheme.Good);
        foreach (var i in issues)
        {
            var ic = Card();
            string hex = ColorUtility.ToHtmlStringRGB(Color.Lerp(UITheme.Warn, UITheme.Bad, i.severity));
            UIFactory.WrapText(ic, $"<b><color=#{hex}>{TerraformDiagnosis.Describe(i.problem)}</color></b>  <size=10><color=#9FB4C8>severity {i.severity * 100f:F0}%</color></size>",
                UITheme.SmallSize, UITheme.Text);
            Note(ic, i.detail);
        }

        Header("PROJECTS");
        Note(noSurface
            ? "A gas giant has no surface to raise a ceiling on — Shellworld Construction builds one from scratch. The full console has costs, durations and progress."
            : "Projects raise this world's ceiling permanently. The full console has costs, durations and progress.");
        UIFactory.Button(sidePanel, "Open Terraforming Console »", () => TerraformWindow.Instance?.ShowFor(b), 26);
    }

    // ---- Overlay texture ----
    // One point-filtered texture the size of the grid, stretched over the map. A cell per texel means
    // the overlay lines up with the build grid exactly and costs nothing to redraw.
    void RefreshOverlay()
    {
        // The plate arrows belong to the tectonics overlay only — clear them up front so every other path
        // (index ramp, power, build, nothing) leaves none behind; the tectonics branch redraws them.
        ClearPlateArrows();

        // Same reasoning as the power layer below: resolved before any branch can return early, so an
        // unsurveyed world cannot strand a stale fog on screen — or, worse, fail to draw one.
        RefreshSurveyFog();

        // The power layer is resolved FIRST, before any branch can early-return, because it is now
        // independent of whatever the ground layer is doing. Left to the branches, a path that returned
        // early — tectonics, or an unsurveyed world — would strand the grid on screen from the last
        // repaint.
        bool wantPower = PowerOverlayActive && body != null && body.surface != null;
        if (powerOverlayImage != null)
        {
            powerOverlayImage.gameObject.SetActive(wantPower);
            if (wantPower) RefreshPowerOverlay();
        }
        // The transmission lines are NOT drawn here. They are quads measured in map pixels, so they have
        // to be re-laid whenever the map is zoomed or panned — which does not rebuild the overlay. See
        // the call in Update.

        // Two different overlays share one texture:
        //  BUILD  — holding a structure raises THAT STRUCTURE'S OWN INDEX, so a farm shows the Fertile
        //           map, an array the Solar map. It used to be a bespoke hot-pink "best sites" wash,
        //           which threw away the one thing the player had already learned to read (the index
        //           colours) and replaced it with a colour that meant nothing anywhere else.
        //  SURVEY — the same index map, chosen by hand.
        // Both are the SAME drawing now (RefreshIndexOverlay), so picking up a farm shows exactly what
        // the Fertile overlay shows, and the survey you did is the survey you build from.
        // ============================================================================================
        // POWER IS NO LONGER EXCLUSIVE WITH THE GROUND MAPS
        //
        // These used to be an if/else chain, and the comment here explained which building lost: the
        // Combustion Plant is Electrical (so it raised the power overlay) but is sited on a SEAM (so its
        // index is Mineral), and only one could win. The same bind caught every building that needs both
        // a good site and a grid connection — a farm on fertile ground, a wind or solar array where the
        // weather is right AND within reach of something to plug into.
        //
        // Now the power grid draws on its own layer, so it is answered INDEPENDENTLY of whatever ground
        // map is up. Both questions are live at once, which is what siting one of these actually is.
        // ============================================================================================
        // (The power layer was already resolved at the top of this method — see the note there.)

        // The ground overlay always sits below the pieces now — the power layer is the only thing that
        // ever needed to be above them, and it has its own.
        SetOverlayBelowPieces();

        // ---- THE MINERAL EARLY-OUT IS GONE, AND IT WAS A REAL BUG -------------------------------
        //
        // "When turning on the Solar Index and then activating the Mineral Index... it turns off the
        // solar index (even though the solar index still says it is 'showing')."
        //
        // It did. This block used to repaint the overlay with Mineral ALONE and return, so switching
        // Mineral on genuinely erased every other index from the map while their buttons stayed lit.
        // The one thing it existed for — drawing named ore deposits — is not exclusive to it at all:
        // PaintIndexInto already draws them inside its own Mineral branch, and that runs whether
        // Mineral is the only index up or one of six. So the early-out bought nothing and cost the
        // player every other overlay.
        //
        // The activeIndex field went with it. It was a second, single-valued opinion about which index
        // was up, living beside IndexToggles, which is a set — and two sources of truth for one
        // question is exactly how the two came to disagree in front of the player.

        // ---- WHICH INDEXES ARE UP ----------------------------------------------------------------
        //
        // The icon bar owns this now, on every tab rather than only on Survey. That is the point of
        // moving the buttons onto the map: "where is the good ground" is a question you ask while
        // siting a building, while reading the terrain, and while watching a survey run — not only
        // while sitting in the tab that used to hold the switches.
        //
        // Build mode still forces its own index up on top of whatever the player chose. A footprint
        // being dragged around needs the index it will be scored against visible whether or not anyone
        // remembered to switch it on, and now that overlays composite rather than replace, showing it
        // costs the player's own selection nothing.
        // The moon panes follow the same toggles (one bar for the whole system). Before the host's own
        // early-outs, so a moon's highlights update even when the planet has nothing to draw.
        // BEST SPOTS (2026-12-14, Index 2.0): while a building is held, its own index's tiles at or above
        // Index2.BestSpot (x1.15 by default) are painted brighter and ringed green, so the best places for
        // THIS building are what the eye lands on. None otherwise. Resolved before the moons repaint.
        bestSpotKind = SurfaceIndexKind.None;
        if (tab == Tab.Build && selected.HasValue)
        {
            var held = SurfaceBuildingDatabase.Get(selected.Value);
            if (held.index != SurfaceIndexKind.None && SurfaceIndex.Unlocked(body, held.index))
                bestSpotKind = held.index;
        }

        RefreshMoonOverlays();

        overlayKinds.Clear();
        IndexToggles.Active(body, overlayKinds);

        if (tab == Tab.Build && selected.HasValue)
        {
            var info = SurfaceBuildingDatabase.Get(selected.Value);
            if (info.index != SurfaceIndexKind.None && SurfaceIndex.Unlocked(body, info.index)
                && !overlayKinds.Contains(info.index))
                overlayKinds.Add(info.index);
        }

        // THE TECTONIC PLATES VIEW (2026-12-14, outline §7), its own toggle on the index bar.
        overlayPlates = body.surface != null && IndexToggles.PlatesOn(body) && IndexToggles.PlatesAvailable(body);

        bool show = (overlayKinds.Count > 0 || overlayPlates) && body.surface != null;
        overlayImage.gameObject.SetActive(show);
        if (!show) return;

        // the plate arrows below follow the topmost
        var kind = overlayKinds.Count > 0 ? overlayKinds[overlayKinds.Count - 1] : SurfaceIndexKind.None;
        RefreshIndexOverlay(overlayKinds);

        // The plate PUSH ARROWS come up with the Geothermal index too, not only with the dedicated
        // tectonics view. Which way each plate is driving is the fact that explains the map: it is why
        // one margin reads 100% and shakes and the margin on the other side of the same continent reads
        // 45% and does not. Without the arrows the index is a picture of consequences with the cause left
        // out, and the player has to switch views to find it.
        if ((overlayPlates || kind == SurfaceIndexKind.Geothermal) && TectonicsMap.Active(body)) DrawPlateArrows();
    }

    /// The held building's index while placing, whose best spots are emphasised (2026-12-14, Index 2.0).
    SurfaceIndexKind bestSpotKind = SurfaceIndexKind.None;
    /// Is the Tectonic Plates view up on the host map (2026-12-14)?
    bool overlayPlates;

    // ============================================================================================
    // AN INDEX MAP: PATCHES, NOT A WASH
    //
    // Draws only the ground SurfaceIndex.Shown accepts — everything at or above the 70% floor, and
    // nothing else — banded every 10%, with each band outlined in a brightened version of the index's own
    // colour. So a good area has a boundary you can aim a footprint at instead of a gradient you have to
    // squint at, and a BETTER area inside it has one of its own.
    //
    // THE TEXTURE IS SUPERSAMPLED, several texels per tile, purely so the outline can be a LINE. At one
    // texel per tile the only way to mark a boundary is to recolour the whole edge tile, which eats the
    // very ground the outline is pointing at. `sub` is chosen from the map's size so a big world doesn't
    // pay for a texture nobody asked for, and at sub == 1 the outline is simply skipped — the fill still
    // carries the information, and a 640-wide gas giant is not where anyone is siting a farm.
    //
    // SUB WENT 3 -> 6, WHICH IS THE OUTLINE GETTING THINNER. The line is one texel wide, so at sub 3 it
    // was a THIRD of a tile on every open side — and a tile open on two sides lost two thirds of itself
    // to its own border. That is the complaint: the outline was eating the ground and the per-tile
    // numbers it was supposed to be pointing at. At sub 6 the same line is a sixth of a tile.
    //
    // The cost is the texture: a 280x140 world goes from 840x420 to 1680x840, about 5 MB, rebuilt only
    // when the overlay actually changes rather than per frame. The tiers below keep the big worlds off
    // that bill, and they are not the worlds anyone sites a building on.
    // ============================================================================================
    // A CELL IS SIXTEEN TEXELS AND THE OUTLINE IS ONE OF THEM. That is the spec, and it is the right
    // one: the outline exists to say where a band ends, and anything thicker starts eating the ground
    // and the per-tile numbers it is pointing at. One texel in sixteen is a hairline that still lands on
    // a pixel at every sane zoom.
    //
    // The tiers below are a MEMORY ceiling, not a taste one. 16 texels a side is 256 texels per cell:
    //
    //     100x50    ->  1600x800    5 MB     sixteenths
    //     200x100   ->  3200x1600  20 MB     sixteenths
    //     400x200   ->  3200x1600  20 MB     eighths
    //     640x320   ->  2560x1280  13 MB     quarters
    //
    // So every world anyone actually sites a building on gets the sixteenth the spec asks for, and the
    // two sizes above that trade it for not spending eighty megabytes on one overlay. The outline stays
    // ONE texel throughout — the fraction changes because the cell does, never because the line does.
    //
    // LOWERED 2026-12-09 to FOUR texels a side everywhere (Jacob: "surface map resolutions don't need
    // to be very high, as long as they're easily identifiable"). The overlay is a band map; a quarter-
    // tile outline still reads as an outline, and a 200x100 world's overlay drops from 20 MB to 1.3 MB
    // and paints sixteen times faster — the single biggest cost the surface window had left.
    static int OverlaySub(int w, int h) => 4;

    /// How much of a tile the band outline may eat, as a fraction of the tile. The texel count follows
    /// from `sub` so the line is the same visual weight whichever tier a world falls into, rather than
    /// being "one texel" and therefore three times fatter on a world that happens to be smaller.
    /// ONE TEXEL. Not a fraction of the cell that gets rounded — the line is a line, and how much of a
    /// cell it covers is whatever one texel happens to be at that world's supersampling.
    static int OutlineTexels(int sub) => 1;

    // ============================================================================================
    // SEVERAL INDEXES AT ONCE
    //
    // The overlay used to be built for exactly one index, which is why it could write straight into the
    // texture. Now that the icon bar lets any number of them be up together (see IndexIconBar), the
    // texture is cleared once and each index is COMPOSITED into it in the canonical order — so two
    // overlapping patches produce a blend of the two rather than whichever happened to be painted last.
    //
    // Order matters and is deliberately SurfaceIndex.All's, not the order the player clicked them in.
    // Compositing is not commutative, and an overlay that changed appearance depending on which button
    // was pressed first would be the sort of thing nobody could ever describe a bug in.
    // ============================================================================================
    readonly List<SurfaceIndexKind> overlayKinds = new List<SurfaceIndexKind>();

    void RefreshIndexOverlay(SurfaceIndexKind kind)
    {
        overlayKinds.Clear();
        if (kind != SurfaceIndexKind.None) overlayKinds.Add(kind);
        RefreshIndexOverlay(overlayKinds);
    }

    void RefreshIndexOverlay(List<SurfaceIndexKind> kinds)
    {
        // 2026-12-14: the plates view may be up with no index at all.
        if (kinds == null || (kinds.Count == 0 && !overlayPlates) || body?.surface == null) return;

        int w0 = body.surface.width, h0 = body.surface.height;
        int sub0 = OverlaySub(w0, h0);
        int tw0 = w0 * sub0, th0 = h0 * sub0;
        EnsureOverlayTex(tw0, th0);

        // ---- NOT REPAINTED WHEN NOTHING IT SHOWS HAS CHANGED ----
        //
        // This is the most expensive thing the window does: sixteen texels a side per tile, every tile
        // sampled per index and blended per texel, then a 20 MB upload. And it ran on EVERY Rebuild —
        // every placement confirmed, every road tile queued, every job finished, every tab switched —
        // although none of those change the ground. Skipped when the same indexes are up on the same
        // world and each is fully surveyed; a survey still in progress is a moving picture and always
        // repaints, exactly as before. There used to be a 5 s expiry here so slow changes to the ground
        // reached the map; the key now carries SurfaceIndex.DataVersion, which moves exactly when any
        // index value can have changed, so the expiry went (2026-12-10) — switching an overlay off and
        // back on is free, and an idle Rebuild never repaints.
        // The value grids are made current FIRST (a no-op when cached), so a bake they trigger is already
        // in DataVersion when the key below reads it — ground that changed repaints, and only then.
        for (int i = 0; i < kinds.Count; i++) SurfaceIndex.Values(body, kinds[i]);
        long key = 1469598103934665603L;
        key = KeyMix(key, System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(body));
        key = KeyMix(key, tw0); key = KeyMix(key, th0); key = KeyMix(key, GameMode.DevMode ? 1 : 0);
        key = KeyMix(key, SurfaceIndex.DataVersion);
        // 2026-12-14 Index 2.0: the best-spot emphasis and the plates view change the picture too.
        key = KeyMix(key, (int)bestSpotKind + 100);
        key = KeyMix(key, overlayPlates ? 7 : 3);
        key = KeyMix(key, Mathf.RoundToInt(Index2.BestSpot * 100f));
        bool settled = true;
        for (int i = 0; i < kinds.Count; i++)
        {
            key = KeyMix(key, (int)kinds[i]);
            if (!Survey.RevealOf(body, kinds[i]).complete) settled = false;
        }
        if (settled && key == indexOverlayKey && overlayTex != null)
        {
            overlayImage.texture = overlayTex;
            return;
        }
        indexOverlayKey = settled ? key : 0;

        if (overlayPx == null || overlayPx.Length != tw0 * th0) overlayPx = new Color32[tw0 * th0];
        // Zeroed is fully transparent, which is what "no index reaches this ground" means.
        System.Array.Clear(overlayPx, 0, overlayPx.Length);

        for (int i = 0; i < kinds.Count; i++) PaintIndexInto(kinds[i], overlayPx, tw0, th0, sub0);
        if (overlayPlates) PaintPlatesInto(body, overlayPx, tw0, th0, sub0);

        overlayTex.SetPixels32(overlayPx);
        overlayTex.Apply();
        overlayImage.texture = overlayTex;
    }

    Color32[] overlayPx;
    long indexOverlayKey;          // what overlayTex currently holds (0 = unknown) — see RefreshIndexOverlay

    /// Composite one index into an overlay buffer that may already hold others.
    void PaintIndexInto(SurfaceIndexKind kind, Color32[] px, int tw, int th, int sub)
        => PaintIndexInto(body, kind, px, tw, th, sub);

    /// The same, for ANY world — the host planet, or a moon pane (RefreshMoonOverlays, 2026-10-09).
    void PaintIndexInto(CelestialBody pb, SurfaceIndexKind kind, Color32[] px, int tw, int th, int sub)
    {
        int w = pb.surface.width, h = pb.surface.height;

        // THE WORLD'S CACHED VALUE GRID (2026-12-10), not SurfaceIndex.Get per tile — Get used to
        // re-sample the terrain noise for every tile on every repaint, and a survey in progress repaints
        // hundreds of times. The grid is baked once per world and index (SurfaceIndex.Values).
        var vals = SurfaceIndex.Values(pb, kind);
        if (vals == null || vals.Length != w * h) return;

        // Resolved for every tile FIRST, because the outline pass has to ask about neighbours.
        // `step` is the tile's 10% band, -1 for ground the index does not reach at all. Scratch buffers
        // reused across repaints (were three fresh arrays per index per repaint).
        int n = w * h;
        if (paintFill == null || paintFill.Length < n)
        {
            paintFill = new Color32[n]; paintEdge = new Color32[n]; paintStep = new int[n];
        }
        var fill = paintFill;
        var edgeOf = paintEdge;
        var step = paintStep;
        int steps = SurfaceIndex.Steps(kind);
        for (int i = 0; i < n; i++) step[i] = -1;

        // Each band's fill and outline, once per paint rather than once per tile — a tile is always
        // drawn at t = band / (steps - 1), so this is the same colour Highlight/Outline gave per tile.
        if (bandFill == null || bandFill.Length < steps) { bandFill = new Color32[steps]; bandEdge = new Color32[steps]; }
        for (int bi = 0; bi < steps; bi++)
        {
            float tb = steps > 1 ? bi / (float)(steps - 1) : 1f;
            bandFill[bi] = SurfaceIndex.Highlight(kind, tb);
            bandEdge[bi] = SurfaceIndex.Outline(kind, tb);
        }

        // ============================================================================================
        // THE SURVEY IS DRAWN WHILE IT HAPPENS
        //
        // An index is not a thing you have or have not got any more — it arrives in three passes, and
        // this is what those passes look like. `pass` is how many 10% bands the ship has resolved, so
        // a tile is drawn at min(its own band, pass): during the first pass the whole 70-and-up region
        // is one flat 70s colour, and the 80s and 90s separate out of it as the later passes land.
        //
        // Within the pass in progress, a tile is only upgraded once the survey has REACHED it — see
        // Survey.Reached, which is a ragged front travelling across the world rather than a dissolve.
        // A tile the front has not got to yet stays at the previous pass's fidelity, and during the
        // very first pass that means it is not drawn at all.
        // BAND SURVEY (2026-12-10): the level-2 survey is one band sweep that resolves a cell fully as
        // its line passes, so a reached cell shows its real colour step and an unreached one nothing.
        var reveal = Survey.RevealOf(pb, kind);
        int maxBand = reveal.complete ? steps - 1 : Mathf.Min(Survey.ResolvedBand(reveal.pass, steps), steps - 1);
        int prevBand = reveal.complete ? steps - 1 : -1;

        // The sweep head, same as the level-1 blackout has. Without it a level-2 pass is a picture that
        // quietly fills in, and the player cannot tell whether anything is happening or where — which is
        // the whole reason the survey is drawn while it runs rather than reported when it ends.
        var activeMark = new Color32(240, 246, 255, 150);
        int deepShips = Mathf.Max(1, Survey.ShipsOn(pb, true));

        // BEST SPOTS (2026-12-14, Index 2.0): the held building's own index, at or above Index2.BestSpot.
        // The band IS the multiplier step now (SurfaceIndex.Band), so the test is one integer compare.
        bool markBest = kind == bestSpotKind;
        int bestStep = Index2.StepOf(Index2.BestSpot);
        var bestEdge = new Color32(150, 255, 165, 255);
        bool sweeping = !reveal.complete && reveal.started;

        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = y * w + x;
                float v = vals[i];
                if (!SurfaceIndex.ShownFor(pb, kind, v, out float t)) continue;

                int band = Mathf.Clamp(Mathf.RoundToInt(t * (steps - 1)), 0, steps - 1);

                if (!reveal.complete)
                {
                    // Has the front reached this cell during the pass currently being painted?
                    bool reached = Survey.Reached(pb, x, y, reveal.frac);
                    int resolved = reached ? maxBand : prevBand;
                    if (resolved < 0) continue;                 // first pass, not yet reached: nothing here
                    band = Mathf.Min(band, resolved);
                    t = steps > 1 ? band / (float)(steps - 1) : 1f;
                }

                step[i] = band;
                fill[i] = bandFill[band];
                edgeOf[i] = bandEdge[band];
                if (markBest && band >= bestStep)
                {
                    // Lifted toward green and made more solid, ringed in bright green: unmistakable, but
                    // still the index's own hue underneath so overlapping indexes stay tellable apart.
                    var bf = Color32.Lerp(fill[i], new Color32(110, 255, 130, 255), 0.35f);
                    bf.a = (byte)Mathf.Max(fill[i].a, 165);
                    fill[i] = bf;
                    edgeOf[i] = bestEdge;
                }

                // Under the sweep head, the cell is drawn white instead of its band colour — it is being
                // read right now, and what it is worth is not settled until the head has passed.
                if (sweeping && Survey.BeingSurveyed(pb, x, y, reveal.frac, deepShips))
                {
                    fill[i] = activeMark;
                    edgeOf[i] = activeMark;
                }

                // NAMED ORE DEPOSITS, on the mineral map only, and the one thing here that is a find
                // rather than a field: drawn in the ore's own colour at near-full strength so a seam
                // reads as Ferralite or Aurelium rather than as slightly warmer ground. Always inside
                // the shown band by construction — a deposit floors the Mineral index at 0.6.
                if (kind == SurfaceIndexKind.Mineral)
                {
                    var tile = pb.surface.tiles[x, y];
                    if (tile != null && tile.HasOre)
                    {
                        var oc = OreDatabase.Get(tile.ore).color;
                        fill[i] = new Color(oc.r, oc.g, oc.b, Mathf.Lerp(0.62f, 0.95f, tile.oreRichness));
                    }
                }
            }

        // Consecutive texels almost always blend the same pair (a cell's interior over the same layer
        // beneath), so the last blend is remembered — the same result, a fraction of the float maths.
        Color32 memoUnder = default, memoOver = default, memoOut = default;
        bool memoSet = false;

        // ============================================================================================
        // EVERY BAND GETS ITS OWN EDGE, so the contours NEST
        //
        // The outline test used to be "is my neighbour unlit", which drew one line round the whole
        // highlighted region and said nothing about its inside: a 95% core and a 72% fringe came out as
        // one shape with one border, and the only way to tell them apart was to zoom in far enough for
        // the numbers to appear. Now a tile draws an edge against any neighbour in a LOWER band — unlit
        // ground being the lowest of all — so the 90s patch is ringed inside the 80s patch, which is
        // ringed inside the 70s. The quality distribution reads from across the map: aim for the
        // innermost ring, and zoom in only to confirm the exact number.
        //
        // The HIGHER band draws the line, never the lower one, so a bright ring sits inside its own
        // bright ground rather than eating a tile of the weaker ground beside it.
        // ============================================================================================
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = y * w + x;
                int me = step[i];
                if (me < 0) continue;
                Color32 c = fill[i], edge = edgeOf[i];

                // LONGITUDE WRAPS and latitude does not, exactly as the map itself does: a patch running
                // over the date line is one patch and must not be outlined down the seam, while a patch
                // that reaches the pole row genuinely ends there.
                // On a cube-sphere the neighbour across a face seam is the true one (SurfaceGridUI), so a
                // patch that carries on over the seam is not outlined there.
                int nL = SurfaceGridUI.NeighbourIndex(w, h, x, y, 2), nR = SurfaceGridUI.NeighbourIndex(w, h, x, y, 0);
                int nD = SurfaceGridUI.NeighbourIndex(w, h, x, y, 3), nU = SurfaceGridUI.NeighbourIndex(w, h, x, y, 1);
                bool openL = nL < 0 || step[nL] < me;
                bool openR = nR < 0 || step[nR] < me;
                bool openD = nD < 0 || step[nD] < me;
                bool openU = nU < 0 || step[nU] < me;

                int et = OutlineTexels(sub);
                for (int sy = 0; sy < sub; sy++)
                    for (int sx = 0; sx < sub; sx++)
                    {
                        bool onEdge = sub > 1 &&
                            ((openL && sx < et) || (openR && sx >= sub - et) ||
                             (openD && sy < et) || (openU && sy >= sub - et));
                        int t = (y * sub + sy) * tw + (x * sub + sx);
                        Color32 under = px[t], over = onEdge ? edge : c;
                        if (!memoSet || !Same(under, memoUnder) || !Same(over, memoOver))
                        {
                            memoUnder = under; memoOver = over; memoOut = Blend(under, over); memoSet = true;
                        }
                        px[t] = memoOut;
                    }
            }

        // ============================================================================================
        // THE PLATE LINES BELONG TO THE GEOTHERMAL INDEX
        //
        // "If a planet has Tectonic Activity (continental plates), then when viewing the Heat Index —
        // either in the survey tab, or while a science ship is doing a level 2 survey — the Tectonic
        // Plate Lines should appear."
        //
        // They are not a separate view any more, because they were never describing separate ground. The
        // index's own gradient already reaches its brightest exactly along a convergent margin (that is
        // what puts a head-on collision at 100%), so the line drawn here is a GUIDELINE over the top of
        // it: it says precisely where the boundary runs, which the smooth field can only imply.
        //
        // Drawn after the bands and their outlines, so it sits over them, and only on tiles the survey
        // has already resolved — a plate map handed over before the survey reached that ground would be
        // giving away the very thing the survey is for.
        if (kind == SurfaceIndexKind.Geothermal && TectonicsMap.Active(pb))
            PaintPlateLines(pb, px, tw, th, sub, reveal, maxBand);
    }

    // PaintIndexInto's reused scratch (per-tile band, fill and edge; per-band colours).
    Color32[] paintFill, paintEdge, bandFill, bandEdge;
    int[] paintStep;

    static bool Same(Color32 a, Color32 b) => a.r == b.r && a.g == b.g && a.b == b.b && a.a == b.a;

    /// Source-over. The straightforward compositing rule, written out because the alternative — letting
    /// the later index simply overwrite — is what made a second overlay useless before highlights
    /// dropped to 40%.
    static Color32 Blend(Color32 under, Color32 over)
    {
        float sa = over.a / 255f;
        if (sa <= 0.001f) return under;
        if (sa >= 0.999f && under.a == 0) return over;
        float ua = under.a / 255f;
        float outA = sa + ua * (1f - sa);
        if (outA <= 0.0001f) return new Color32(0, 0, 0, 0);
        float inv = 1f / outA;
        return new Color32(
            (byte)Mathf.Clamp((over.r * sa + under.r * ua * (1f - sa)) * inv, 0f, 255f),
            (byte)Mathf.Clamp((over.g * sa + under.g * ua * (1f - sa)) * inv, 0f, 255f),
            (byte)Mathf.Clamp((over.b * sa + under.b * ua * (1f - sa)) * inv, 0f, 255f),
            (byte)Mathf.Clamp(outA * 255f, 0f, 255f));
    }

    /// The fault lines, painted over a finished Geothermal overlay.
    ///
    /// Reads the SAME TectonicsMap.Tiles raster the standalone tectonics view does — one plate map, so
    /// the line cannot be in one place on one overlay and somewhere else on the other.
    ///
    /// ============================================================================================
    /// THE LINE IS NOT PART OF THE HEAT FIELD, AND USED TO BE DRAWN AS THOUGH IT WERE
    /// ============================================================================================
    ///
    /// This took `step` — the tile's 10% heat band — and skipped any tile whose entry was -1. That
    /// reads like a survey test and is not one: `step` is -1 for *ground the index does not reach*,
    /// so the boundary was drawn only where the ground under it happened to be hot enough to paint.
    ///
    /// A margin's heat varies enormously along its own length. It reads 40 where the plates merely
    /// touch and 100 where they drive together, it is cut by 45% under water, and the radiated band
    /// around it fades with activity. So the red line was solid across active, dry, mountainous
    /// stretches and simply absent across quiet or submerged ones — the same boundary, drawn in
    /// pieces, with no way for the player to tell a gap in the line from a gap in the crust.
    ///
    /// Two rasters were being conflated. `map.border` is a plate boundary: a fact about the geometry
    /// of the crust, true or false, with no magnitude at all. The heat field is a continuous quantity
    /// that happens to peak near boundaries. The line belongs to the first one.
    ///
    /// So the only gate left is the SURVEY — which is a real reason to withhold a boundary, since a
    /// plate map handed over before the survey reached that ground would be giving away the very
    /// thing the survey is for. Asked here per border tile rather than precomputed for the whole
    /// world, because the border is a hairline: a few hundred tiles out of tens of thousands.
    void PaintPlateLines(CelestialBody pb, Color32[] px, int tw, int th, int sub, Survey.Reveal reveal, int maxBand)
    {
        var map = TectonicsMap.Tiles(pb);
        if (map == null) return;
        int w = pb.surface.width, h = pb.surface.height;
        if (map.width != w || map.height != h) return;

        // Slightly deeper and more opaque than anything the Geothermal ramp itself can reach, so the line
        // reads as a line over the field rather than as the field's own hottest contour.
        var fault = new Color32(255, 40, 34, 250);

        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = y * w + x;
                if (!map.border[i]) continue;

                // Exactly the rule the fill uses for whether the survey has resolved this ground —
                // reached during the pass in progress, or already carried by an earlier one.
                if (!reveal.complete)
                {
                    bool reached = Survey.Reached(pb, x, y, reveal.frac);
                    // Unreached ground has nothing resolved yet (one band sweep, see PaintIndexInto).
                    if (!reached) continue;
                }

                for (int sy = 0; sy < sub; sy++)
                    for (int sx = 0; sx < sub; sx++)
                        px[(y * sub + sy) * tw + (x * sub + sx)] = fault;
            }
    }

    // ============================================================================================
    // THE TECTONIC PLATES VIEW (2026-12-14, Index 2.0 — outline §7: "Tectonic plates: separate
    // Voronoi-style overlay with pressure/shear")
    //
    // The plates already exist: TectonicsMap grows them from Voronoi cells on the sphere, gives each a
    // push, and every margin a convergence (driven together > 0, pulled apart < 0) and a shear (sliding
    // past). The terrain folds its ranges from them and the Geothermal index reads its heat off them
    // (GeothermalMap: activity = max(convergence, 0.85 x shear)), so high-pressure and high-shear margins
    // ARE the hot ground — this view shows the cause the Geothermal map shows the consequence of.
    //
    //   * Every plate is washed in its own faint tint (a golden-ratio hue per plate id, so neighbours
    //     differ and the same plate is the same colour every time).
    //   * Every boundary tile (TectonicsMap.Tiles' one-tile, 4-connected line) is coloured by what that
    //     stretch of margin does: RED for pressure, BLUE for a rift, VIOLET for shear — whichever is
    //     strongest there — and brighter the harder it works. One Sample per border tile only.
    //
    // Composited over any index washes already in the buffer (cheap: one blend per texel, repainted only
    // when the overlay key changes) and drawn with the push arrows (DrawPlateArrows).
    // ============================================================================================
    void PaintPlatesInto(CelestialBody pb, Color32[] px, int tw, int th, int sub)
    {
        if (pb?.surface == null || !TectonicsMap.Active(pb)) return;
        var map = TectonicsMap.Tiles(pb);
        if (map == null) return;
        int w = pb.surface.width, h = pb.surface.height;
        if (map.width != w || map.height != h || map.plate == null || map.border == null) return;

        int lastPlate = int.MinValue;
        Color32 tint = default;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = y * w + x;
                Color32 c;
                if (map.border[i])
                {
                    var cuv = SphereGrid.CellUV(w, h, x, y);   // lat/long map coordinate (cube: the cell's direction)
                    var hit = TectonicsMap.Sample(pb, cuv.x, cuv.y);
                    c = PlateStressColour(hit.convergence, hit.shear);
                    for (int sy = 0; sy < sub; sy++)
                        for (int sx = 0; sx < sub; sx++)
                            px[(y * sub + sy) * tw + (x * sub + sx)] = c;
                    continue;
                }
                int pid = map.plate[i];
                if (pid != lastPlate) { lastPlate = pid; tint = PlateTint(pid); }
                for (int sy = 0; sy < sub; sy++)
                    for (int sx = 0; sx < sub; sx++)
                    {
                        int t = (y * sub + sy) * tw + (x * sub + sx);
                        px[t] = Blend(px[t], tint);
                    }
            }
    }

    /// A plate's faint wash: hue by golden ratio on its id.
    static Color32 PlateTint(int plateId)
    {
        float hue = Mathf.Repeat(plateId * 0.61803398f + 0.11f, 1f);
        var c = Color.HSVToRGB(hue, 0.42f, 0.95f);
        c.a = 0.22f;
        return c;
    }

    /// A margin's colour: red = pressure, blue = rift, violet = shear, whichever is strongest; dim grey
    /// where the margin is barely working. Shared with the tile readout's legend words.
    static Color32 PlateStressColour(float convergence, float shear)
    {
        float press = Mathf.Max(0f, convergence), rift = Mathf.Max(0f, -convergence);
        shear = Mathf.Clamp01(shear);
        Color hue; float mag;
        if (press >= rift && press >= shear) { hue = new Color(1.00f, 0.28f, 0.20f); mag = press; }
        else if (rift >= shear) { hue = new Color(0.35f, 0.66f, 1.00f); mag = rift; }
        else { hue = new Color(0.80f, 0.47f, 1.00f); mag = shear; }
        var c = Color.Lerp(new Color(0.55f, 0.55f, 0.60f), hue, Mathf.Clamp01(0.35f + mag * 1.3f));
        c.a = 0.95f;
        return c;
    }

    /// "Plate margin: pressure 62% · shear 20%" for the tile readout, or null off the margins / plates off.
    static string PlateMarginText(CelestialBody b, int x, int y)
    {
        if (b?.surface == null || !IndexToggles.PlatesOn(b) || !TectonicsMap.Active(b)) return null;
        var map = TectonicsMap.Tiles(b);
        int w = b.surface.width, h = b.surface.height;
        if (map == null || map.width != w || map.height != h || x < 0 || y < 0 || x >= w || y >= h) return null;
        int plateId = map.plate[y * w + x];
        if (!map.border[y * w + x]) return $"<size=10><color=#9FB4C8>Plate {plateId + 1}</color></size>";
        var cuv = SphereGrid.CellUV(w, h, x, y);   // lat/long map coordinate (cube: the cell's direction)
        var hit = TectonicsMap.Sample(b, cuv.x, cuv.y);
        string hex = ColorUtility.ToHtmlStringRGB(PlateStressColour(hit.convergence, hit.shear));
        string kind = hit.convergence >= 0f ? "pressure" : "rift";
        return $"<size=10><color=#{hex}><b>Plate margin</b></color> <color=#9FB4C8>{kind} {Mathf.Abs(hit.convergence) * 100f:F0}% · " +
               $"shear {hit.shear * 100f:F0}%</color></size>";
    }

    /// Park the ground overlay at the very bottom of the map stack.
    ///
    /// This used to take an `above` flag, back when ONE RawImage served every overlay and the grid had to
    /// climb over the buildings while the ground indexes stayed under them. The grid has its own layer
    /// now (`powerOverlayImage`), so this one is always ground and always belongs at the bottom — and the
    /// flag had become a landmine: with the power layer inserted, the old `above` arithmetic would have
    /// landed the ground map ON TOP of the grid, the exact inversion the second layer exists to prevent.
    ///
    /// Index 0 rather than "just below the pieces": the site markers live between the two, and aiming at
    /// the piece layer used to leave the overlay tinting over them.
    void SetOverlayBelowPieces()
    {
        if (overlayImage == null) return;
        var rt = overlayImage.rectTransform;
        if (rt.GetSiblingIndex() != 0) rt.SetSiblingIndex(0);
    }

    // ---- Power overlay ----
    // Reading the grid is a question about REACH, and reach is invisible against full-vibrance terrain.
    // So this overlay does something none of the index ramps do: it DULLS the whole map first, and then
    // paints the electricity back on top in the only two colours on screen.
    //
    //   YELLOW — the grid. Every tile the electricity reaches.
    //   BLUE   — the infrastructure. What's doing the reaching: the plants and the relays.
    //
    // Yellow is the grid, blue is the source. Once you know that you can read a world's power at a
    // glance: blue dots joined by yellow puddles, and the gaps between the puddles are the problem.
    //
    // On a world with nothing generating, every tile stays dull — which is itself the answer, and a
    // more honest one than an empty overlay that looks like it failed to load.
    void RefreshPowerOverlay()
    {
        int w = body.surface.width, h = body.surface.height;
        // Deliberately NOT EnsureOverlayTex: that texture belongs to the ground layer, which is very
        // likely showing an index at the same time now. This writes its own (see the tail of this
        // method), or the two would fight over one image every repaint.

        // Reused across repaints. This runs several times a second for as long as the tab is open, and a
        // big world is 384x192 — a fresh Color[73728] each time is ~1.2 MB of garbage per repaint.
        if (powerPx == null || powerPx.Length != w * h) powerPx = new Color[w * h];
        var px = powerPx;

        var dull = new Color(0.02f, 0.03f, 0.06f, 0.62f);
        for (int i = 0; i < px.Length; i++) px[i] = dull;

        // Which tiles any grid lights, kept so the edge pass below can find the outside of the lit
        // region. Reused across repaints for the same reason `powerPx` is — this runs several times a
        // second for as long as the tab is open.
        if (powerLit == null || powerLit.Length != w * h) powerLit = new bool[w * h];
        System.Array.Clear(powerLit, 0, powerLit.Length);

        foreach (var net in PowerGrid.Nets(body))
        {
            // A failing grid is drawn in a sicklier, dimmer yellow than a healthy one, so "which of
            // these grids is in trouble" is answerable from the map rather than only from the list.
            //
            // A FAILED grid — relays with no plant behind them and no charge left — is drawn in dead
            // grey rather than any shade of yellow. It has no load it can serve either, so a
            // supply-based tint would paint it the same confident yellow as a working one, and the
            // player would be looking at an apparently healthy grid wondering why the mine under it is
            // at a third output. A dead grid still coasting on its capacitors gets amber: it IS
            // delivering, it just has nothing behind it and a deadline.
            float s = Mathf.Clamp01(net.served);
            var lit = net.Failed
                ? new Color(0.38f, 0.40f, 0.45f, 0.34f)
                : net.Dead
                    ? new Color(0.90f, 0.55f, 0.15f, 0.40f)
                    // ELECTRIC BLUE for a grid delivering in full (2026-10-10, was yellow); a short grid
                    // stays amber, deepening toward orange the shorter it runs, so trouble still reads.
                    : s >= 0.999f ? PowerLitBlue
                    : Color.Lerp(new Color(0.85f, 0.45f, 0.10f, 0.34f), new Color(1.00f, 0.80f, 0.25f, 0.40f), s);
            foreach (var c in net.coverage)
            {
                if (c.x < 0 || c.y < 0 || c.x >= w || c.y >= h) continue;
                px[c.y * w + c.x] = lit;
                powerLit[c.y * w + c.x] = true;
            }
        }

        // Sources and relays go on before the rim so the rim can still draw over their own edge — they
        // are lit tiles like any other and a grid that ends on a relay should still show where it ends.
        // Pale, near-white cyan now the wash itself is electric blue — still "infrastructure", still
        // standing out from the ground it lights.
        var electricBlue = new Color(0.78f, 0.96f, 1.00f, 0.90f);
        foreach (var p in SurfaceBuildManager.On(body))
        {
            // The blue "this is infrastructure" mark goes on what MAKES or MOVES or BANKS power. Read
            // through Projects rather than off powerRange, so a switchyard that no longer lights ground
            // stops being drawn as though it did.
            if (!PowerGrid.Projects(p.Info) && p.Info.powerStorage <= 0f) continue;
            foreach (var c in SurfaceBuildingDatabase.Footprint(p))
            {
                if (c.x < 0 || c.y < 0 || c.x >= w || c.y >= h) continue;
                px[c.y * w + c.x] = electricBlue;
            }
        }

        // ============================================================================================
        // THE GRID'S EDGE, IN A LIGHTER YELLOW — AND AS A LINE, NOT A TILE
        //
        // The yellow coverage is a translucent wash, and a translucent wash over terrain has no boundary
        // you can point at: you can see roughly where the power is and not where it STOPS, which is the
        // only question the overlay is really asked. Worse, the wash is a reach radius, so its edge is
        // exactly the thing the player is trying to plan a pylon against.
        //
        // So every lit tile with an unlit side neighbour gets a rim in a paler, more opaque version of
        // its own grid's colour — paler rather than a fixed white, so a failing grid's rim stays grey and
        // a healthy one's stays yellow and the two are still told apart at the edge as well as in the
        // middle. The lit set is shared across grids on purpose: where two grids' coverage touches they
        // are ONE grid by definition (PowerGrid's whole rule), and drawing a rim down the middle of a
        // single grid would say the opposite.
        //
        // IT USED TO RECOLOUR THE WHOLE TILE, because the texture was one texel per tile and a whole
        // tile was the thinnest line available. That made the border of the grid a full cell wide —
        // wider than any index outline, and it swallowed the ground and the per-tile numbers at exactly
        // the edge where a player is deciding where the next pylon goes. Supersampling like the index
        // overlay makes the rim a third of a tile instead.
        //
        // A COARSER SUB THAN THE INDEXES, deliberately. This repaints four times a second for as long as
        // the tab is open, where an index overlay is rebuilt only when it changes; the indexes can
        // afford 36 texels per tile and this cannot.
        // ============================================================================================
        int sub = PowerSub(w, h);
        int tw = w * sub, th = h * sub;
        int et = OutlineTexels(sub);

        // ---- THE SAME PICTURE IS NOT UPLOADED TWICE ----
        //
        // Everything below is a pure function of the two per-tile buffers just filled. This runs four
        // times a second for as long as the grid is up, and the supersample plus SetPixels plus Apply is
        // several megabytes of float colour converted and pushed to the GPU each time — while a grid that
        // is fully served (the usual case) paints exactly the same tiles in exactly the same colours, tick
        // after tick. So the tile buffers are compared with the last repaint's, and an identical pair
        // keeps the texture it already has.
        if (powerTex != null && powerTex.width == tw && powerTex.height == th
            && powerPrevPx != null && powerPrevPx.Length == px.Length && powerPrevLit != null && powerPrevLit.Length == powerLit.Length)
        {
            bool same = true;
            for (int i = 0; i < px.Length && same; i++)
                if (powerLit[i] != powerPrevLit[i] || px[i] != powerPrevPx[i]) same = false;
            if (same)
            {
                if (powerOverlayImage != null) powerOverlayImage.texture = powerTex;
                return;
            }
        }
        if (powerPrevPx == null || powerPrevPx.Length != px.Length) powerPrevPx = new Color[px.Length];
        if (powerPrevLit == null || powerPrevLit.Length != powerLit.Length) powerPrevLit = new bool[powerLit.Length];
        System.Array.Copy(px, powerPrevPx, px.Length);
        System.Array.Copy(powerLit, powerPrevLit, powerLit.Length);

        if (powerOut == null || powerOut.Length != tw * th) powerOut = new Color[tw * th];
        var outp = powerOut;

        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = y * w + x;
                Color c = px[i];

                // Longitude wraps, latitude does not — the pole rows genuinely are the end of the map,
                // and a grid reaching one has its edge there.
                bool lit = powerLit[i];
                // On a cube-sphere the true neighbour across a face seam (SurfaceGridUI).
                bool openL = false, openR = false, openD = false, openU = false;
                if (lit)
                {
                    int nL = SurfaceGridUI.NeighbourIndex(w, h, x, y, 2), nR = SurfaceGridUI.NeighbourIndex(w, h, x, y, 0);
                    int nD = SurfaceGridUI.NeighbourIndex(w, h, x, y, 3), nU = SurfaceGridUI.NeighbourIndex(w, h, x, y, 1);
                    openL = nL < 0 || !powerLit[nL];
                    openR = nR < 0 || !powerLit[nR];
                    openD = nD < 0 || !powerLit[nD];
                    openU = nU < 0 || !powerLit[nU];
                }

                Color rim = (openL || openR || openD || openU)
                    ? new Color(Mathf.Lerp(c.r, 1f, 0.55f), Mathf.Lerp(c.g, 1f, 0.6f),
                                Mathf.Lerp(c.b, 1f, 0.5f), Mathf.Min(1f, c.a + 0.34f))
                    : c;

                for (int sy = 0; sy < sub; sy++)
                    for (int sx = 0; sx < sub; sx++)
                    {
                        bool onEdge = sub > 1 &&
                            ((openL && sx < et) || (openR && sx >= sub - et) ||
                             (openD && sy < et) || (openU && sy >= sub - et));
                        outp[(y * sub + sy) * tw + (x * sub + sx)] = onEdge ? rim : c;
                    }
            }

        // Its OWN texture and its OWN image — the ground index is very likely using the other one at the
        // same time now.
        if (powerTex == null || powerTex.width != tw || powerTex.height != th)
        {
            if (powerTex != null) Destroy(powerTex);
            powerTex = new Texture2D(tw, th, TextureFormat.RGBA32, false)
            { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
        }

        powerTex.SetPixels(outp);
        powerTex.Apply();
        if (powerOverlayImage != null) powerOverlayImage.texture = powerTex;
    }

    // ============================================================================================
    // THE CITY LIMITS, SHOWN WHILE BUILDING (2026-12-09; circles and a pulsing blue edge since the
    // build range and the power grid were merged into one mechanic — see CapitalRange)
    //
    // "Make the merged highlighted city limit be a circle and not a square. Have the black line around
    // the perimeter pulse in and out instead of solid, and have a dark blue color."
    //
    // "Capitol build range has a circle line around it but what I meant was to outline the grids in range
    // with outlines that have a pulsing outline for the highlighted section." (same day) — so the drawing
    // is now per TILE, not the smooth circle: what you see is exactly where the build gate says yes.
    //
    // Up whenever the Build tab is (placing, painting or demolishing), on a world with a seat, outside
    // Dev Mode (which ignores the limits). TWO layers, both rebuilt only when the limits change:
    //   * the WASH ("RangeOverlay"): one point-filtered texel per tile, light grey on every tile inside
    //     the limits (CapitalRange.ZoneAt == Inside). 2026-12-14: building past the limits is allowed at a
    //     falling output (CapitalRange.OutsideMult), so the band past them is SHADED BY ITS PENALTY —
    //     amber where a building would still make 80%, deepening to red as it nears 0%, and clear from
    //     where it would be non-functional (CapitalRange.ZeroOutputTiles) outward. (Was: the soft band, faint grey.)
    //   * the EDGE ("RangeEdge", a RangeOutlineGraphic): a stair-step line along the tile edges wherever
    //     an in-range tile (inside the limits — the penalty band is outside it) meets an out-of-range one or the top/bottom of the map, drawn inside the
    //     in-range tile, LinePx canvas pixels thick at every zoom. East-west neighbours wrap, so there is
    //     no line at the seam when both sides are in range. Its PULSE (TickRangeEdge: dark blue #1E3A8A
    //     breathing between 60% and 100% alpha, and a little brighter, every 1.6 s) is a CanvasRenderer
    //     tint — no mesh rebuild — and the wrap mirror shares the runs and copies the tint.
    //
    // Rebuilt only when what it is a function of changes — CapitalRange.LimitsSignature (the seats,
    // substations and their ranges) and the outside-penalty curve — checked twice a second.
    // ============================================================================================
    static readonly Color32 RangeInsideFill = new Color32(214, 216, 220, 60);
    // The outside-the-limits penalty band (2026-12-14): amber at the first tile, red near 0% output.
    static readonly Color32 RangePenaltyMild = new Color32(255, 194, 82, 46);
    static readonly Color32 RangePenaltySevere = new Color32(255, 80, 64, 72);
    static readonly Color RangeEdgeDim = new Color(0.118f, 0.227f, 0.541f, 1f);      // #1E3A8A
    static readonly Color RangeEdgeBright = new Color(0.20f, 0.36f, 0.78f, 1f);
    const float RangeEdgePulsePeriod = 1.6f;

    bool RangeOverlayActive =>
        tab == Tab.Build && body != null && body.surface != null && body.surface.tiles != null
        && !GameMode.DevMode && CapitalRange.HasSeat(body);

    void TickRangeOverlay()
    {
        if (rangeOverlayImage == null) return;
        bool want = IsOpen && RangeOverlayActive;
        if (rangeOverlayImage.gameObject.activeSelf != want)
        {
            rangeOverlayImage.gameObject.SetActive(want);
            rangeRecheckIn = 0f;
            if (want) rangeFade = 0f;
        }
        if (!want)
        {
            if (rangeEdgeImage != null && rangeEdgeImage.gameObject.activeSelf) rangeEdgeImage.gameObject.SetActive(false);
            return;
        }

        // Fades in over a fraction of a second when the Build tab opens rather than slamming on with the
        // tab (polish 2026-12-09). The wrap mirrors copy this colour, so they fade with it.
        if (rangeFade < 1f)
        {
            rangeFade = Mathf.Min(1f, rangeFade + Time.unscaledDeltaTime / 0.2f);
            var rc = rangeOverlayImage.color;
            rc.a = rangeFade;
            rangeOverlayImage.color = rc;
        }

        // A different world is a different range: repaint now, not at the next half-second check, or the
        // last world's outline sat on this one for up to half a second.
        if (rangeBody != body) { rangeBody = body; rangeRecheckIn = 0f; }

        rangeRecheckIn -= Time.unscaledDeltaTime;
        if (rangeRecheckIn <= 0f || rangeOverlayImage.texture == null)
        {
            rangeRecheckIn = 0.5f;
            long key = RangeKey();
            if (key != rangeKey || rangeTex == null || rangeOverlayImage.texture != rangeTex)
            {
                rangeKey = key;
                RefreshRangeOverlay();   // the wrap mirrors pick the textures up in next frame's SyncWrapMirrors
            }
        }

        TickRangeEdge();
    }

    /// The outline's pulse: only its tint changes, every frame — no mesh rebuild, no allocation.
    void TickRangeEdge()
    {
        if (rangeEdgeImage == null) return;
        bool edgeOn = rangeEdgeImage.HasOutline;
        if (rangeEdgeImage.gameObject.activeSelf != edgeOn) rangeEdgeImage.gameObject.SetActive(edgeOn);
        if (!edgeOn) return;
        float wave = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * (2f * Mathf.PI / RangeEdgePulsePeriod));
        Color edgeCol = Color.Lerp(RangeEdgeDim, RangeEdgeBright, wave * 0.6f);
        edgeCol.a = rangeFade * Mathf.Lerp(0.6f, 1f, wave);
        rangeEdgeImage.SetTint(edgeCol);
    }

    long RangeKey()
    {
        long k = 1469598103934665603L;
        k = KeyMix(k, System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(body));
        k = KeyMix(k, body.surface.width); k = KeyMix(k, body.surface.height);
        // Everything the circles are a function of (the seats, substations, their ranges, the map width).
        // Any other building going up leaves it alone, so it does not force a whole-map repaint.
        k = KeyMix(k, CapitalRange.LimitsSignature(body));
        // The penalty curve shades the band past the limits (2026-12-14; was the soft band's width).
        var bal = DesignBalance.Current;
        k = KeyMix(k, Mathf.RoundToInt(bal.outsideFirstTilePenalty * 10000f));
        k = KeyMix(k, Mathf.RoundToInt(bal.outsidePenaltyGrowth * 10000f));
        k = KeyMix(k, bal.outsideZeroTiles);
        return k;
    }

    void RefreshRangeOverlay()
    {
        int w = body.surface.width, h = body.surface.height;
        int n = w * h;
        if (rangeIn == null || rangeIn.Length != n) rangeIn = new bool[n];
        if (rangeOut == null || rangeOut.Length != n) rangeOut = new Color32[n];
        var inside = rangeIn;
        var washPx = rangeOut;
        var clear = new Color32(0, 0, 0, 0);

        // Per TILE. The outline follows the limits themselves (ZoneAt == Inside); past them each tile is
        // tinted by what an ordinary building would make there (2026-12-14): one CapitalRange.Excess per
        // tile, the same distance ZoneAt reads, turned into the penalty with the same curve OutputMult uses.
        float firstMult = CapitalRange.OutsideMult(1);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int idx = y * w + x;
                float e = CapitalRange.Excess(body, x, y);
                inside[idx] = e <= 0f;
                if (e <= 0f) { washPx[idx] = RangeInsideFill; continue; }
                float m = CapitalRange.OutsideMult(CapitalRange.TilesBeyond(e));
                if (m <= 0f) { washPx[idx] = clear; continue; }
                // 0 at the first tile's output (mild amber) .. 1 as output nears 0 (red).
                float sev = firstMult > 0.0001f ? Mathf.Clamp01(1f - m / firstMult) : 1f;
                washPx[idx] = Color32.Lerp(RangePenaltyMild, RangePenaltySevere, sev);
            }

        if (rangeTex == null || rangeTex.width != w || rangeTex.height != h)
        {
            if (rangeTex != null) Destroy(rangeTex);
            rangeTex = new Texture2D(w, h, TextureFormat.RGBA32, false)
            { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
        }
        rangeTex.SetPixels32(washPx);
        rangeTex.Apply();
        rangeOverlayImage.texture = rangeTex;

        if (rangeEdgeImage == null) return;

        // The outline: every tile edge between an in-range tile and an out-of-range one (or the top or
        // bottom of the map), merged into straight runs. Rows first (the top and bottom edges)...
        rangeRuns.Clear();
        for (int y = 0; y < h; y++)
        {
            int topFrom = -1, bottomFrom = -1;
            for (int x = 0; x <= w; x++)
            {
                bool cellIn = x < w && inside[y * w + x];
                // The true neighbour above/below (across a face seam on a cube-sphere; SurfaceGridUI).
                int nU = cellIn ? SurfaceGridUI.NeighbourIndex(w, h, x, y, 1) : -1;
                int nD = cellIn ? SurfaceGridUI.NeighbourIndex(w, h, x, y, 3) : -1;
                bool top = cellIn && (nU < 0 || !inside[nU]);
                bool bottom = cellIn && (nD < 0 || !inside[nD]);
                if (top && topFrom < 0) topFrom = x;
                if (!top && topFrom >= 0)
                {
                    rangeRuns.Add(new RangeOutlineGraphic.Run { x0 = topFrom, x1 = x, y0 = y + 1, y1 = y + 1, inY = -1 });
                    topFrom = -1;
                }
                if (bottom && bottomFrom < 0) bottomFrom = x;
                if (!bottom && bottomFrom >= 0)
                {
                    rangeRuns.Add(new RangeOutlineGraphic.Run { x0 = bottomFrom, x1 = x, y0 = y, y1 = y, inY = 1 });
                    bottomFrom = -1;
                }
            }
        }
        // ...then columns (the west and east edges). Longitude wraps: column 0's western neighbour is
        // column w-1, so a range spanning the seam has no line there. On a cube-sphere the neighbour
        // across a face seam is the true one, so a range carrying on over the seam has no line there
        // either (it simply reaches the edge of that square of the atlas).
        for (int x = 0; x < w; x++)
        {
            AddRangeColumnRuns(inside, w, h, x, 2, x, 1);
            AddRangeColumnRuns(inside, w, h, x, 0, x + 1, -1);
        }

        rangeEdgeImage.SetRuns(rangeRuns, w, h);
    }

    /// One column's outline runs on one side: the tiles of column `x` that are in range while their
    /// neighbour in direction `k` (0 east, 2 west; SurfaceGridUI) is not, as a line at `lineX` drawn toward `inX`. Each end is pulled in
    /// by a line's width at an outer corner (the row's top/bottom run already covers that square) and
    /// pushed out at an inner corner (or the two lines would meet with a notch between them).
    void AddRangeColumnRuns(bool[] inside, int w, int h, int x, int k, float lineX, sbyte inX)
    {
        int runFrom = -1;
        for (int y = 0; y <= h; y++)
        {
            int ni = y < h && inside[y * w + x] ? SurfaceGridUI.NeighbourIndex(w, h, x, y, k) : -1;
            bool edge = y < h && inside[y * w + x] && (ni < 0 || !inside[ni]);
            if (edge && runFrom < 0) runFrom = y;
            if (edge || runFrom < 0) continue;

            // The run is tiles runFrom..y-1. Below its start / above its end: map edge or out of range =
            // an outer corner; in range (its neighbour then necessarily in range too) = an inner one.
            sbyte startAdj = (sbyte)(runFrom == 0 || !inside[(runFrom - 1) * w + x] ? 1 : -1);
            sbyte endAdj = (sbyte)(y >= h || !inside[y * w + x] ? 1 : -1);
            rangeRuns.Add(new RangeOutlineGraphic.Run
            {
                x0 = lineX, x1 = lineX, y0 = runFrom, y1 = y,
                inX = inX, adj0 = startAdj, adj1 = endAdj
            });
            runFrom = -1;
        }
    }

    // ============================================================================================
    // THE SURVEY FOG — one black cell per grid cell, lifting as the ship works
    //
    // Deliberately ONE TEXEL PER TILE and point-filtered, because the thing being drawn is the GRID:
    // the player is meant to see the shape of the map they are about to be given and watch it fill in
    // square by square. Supersampling it would soften exactly the edges that make it read as cells.
    //
    // ============================================================================================

    // ---- THE VEIL IS TRANSLUCENT AGAIN, AND IT IS THE COLOUR OF THE SKY -------------------------
    //
    // It was alpha 255 — solid black — on the reasoning that a partly transparent blackout reads as a
    // DIMMED map rather than a covered one, and a map that is merely dim reads as a rendering fault.
    //
    // That was right about the failure and wrong about the fix. What made the old translucent version
    // look broken was that it was a flat grey wash at a low alpha, and a flat grey wash IS what a
    // rendering fault looks like. The answer is not opacity, it is making the veil look like something:
    // cloud, over a world that has air, in the colour that world's air actually is, and denser where
    // the air is denser. See SurveyVeil, which owns all of that.
    //
    // The per-cell alpha: 1 over unswept ground, 0 over mapped ground, and fading from 0.6 to 0 over
    // the last Survey.FadeColumns columns behind a band's sweep line (band survey, 2026-12-10), so the
    // ground fades in behind the line.

    /// Does this world's map need blacking out at all?
    static bool WantsFog(CelestialBody b) =>
        b?.surface != null && !GameMode.DevMode && !b.Surveyed;

    /// Paint one world's blackout into `tex`, creating or resizing it as needed. Returns the texture.
    ///
    /// Shared by the host map and every moon pane, because a moon is surveyed exactly as a planet is and
    /// two implementations of "which cells are still dark" is two places for them to disagree.
    Texture2D BuildFogTexture(CelestialBody b, Texture2D tex)
    {
        int w = b.surface.width, h = b.surface.height;
        if (surveyFogPx == null || surveyFogPx.Length != w * h) surveyFogPx = new Color32[w * h];

        // One colour for the whole world, sampled once rather than per cell — it depends only on the
        // body, and asking sixty thousand times for the same answer is the sort of thing that makes a
        // texture rebuild expensive.
        Color veil = SurveyVeil.ColorFor(b);
        byte vr = (byte)Mathf.Clamp(veil.r * 255f, 0f, 255f);
        byte vg = (byte)Mathf.Clamp(veil.g * 255f, 0f, 255f);
        byte vb = (byte)Mathf.Clamp(veil.b * 255f, 0f, 255f);
        float peak = veil.a;

        // BAND SURVEY (2026-12-10): the bands being swept right now, fetched ONCE (never per pixel). A
        // tile clears when the sweep line passes its column; the last FadeColumns behind the line are
        // still thinning, so the ground fades in behind the line instead of popping.
        int nb = Survey.ActiveBlocks(b, fogBlocks);
        float fade = Survey.FadeColumns(b);

        for (int y = 0; y < h; y++)
        {
            int band = -1;
            for (int i = 0; i < nb; i++)
                if (y >= fogBlocks[i].y0 && y < fogBlocks[i].y0 + fogBlocks[i].h) { band = i; break; }
            float line = band >= 0 ? fogBlocks[band].frac * w : 0f;

            for (int x = 0; x < w; x++)
            {
                float cover;
                if (Survey.ReachedGround(b, x, y))
                {
                    cover = 0f;
                    if (band >= 0)
                    {
                        float behind = line - (x + 1);
                        if (behind < fade) cover = FogFadeResidual * (1f - Mathf.Max(0f, behind) / fade);
                    }
                }
                else cover = 1f;

                byte a = (byte)Mathf.Clamp(cover * peak * 255f, 0f, 255f);
                surveyFogPx[y * w + x] = new Color32(vr, vg, vb, a);
            }
        }

        if (tex == null || tex.width != w || tex.height != h)
        {
            if (tex != null) Destroy(tex);
            tex = new Texture2D(w, h, TextureFormat.RGBA32, false)
            { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
        }

        tex.SetPixels32(surveyFogPx);
        tex.Apply();
        return tex;
    }

    // Reused between rebuilds; matches Survey's own scratch size.
    // Eight ships times Survey.MaxHeads rects each — a ship on a large world works several adjacent
    // blocks at once and draws a marker over each. Sized off the constant so the two cannot drift.
    static readonly Survey.Block[] fogBlocks = new Survey.Block[8 * Survey.MaxHeads];

    /// How much veil a just-revealed tile still carries at the sweep line (fading to 0 over FadeColumns).
    const float FogFadeResidual = 0.6f;

    // ============================================================================================
    // THE MARKERS
    //
    // One translucent band per ship on station (band survey, 2026-12-10: the full map width, H rows
    // tall), framing the rows it is sweeping, pulsing on the fleet beat. The sweep line, its wake and
    // the scanline shimmer are SurveyMapScan's.
    // Pooled: a world is worked by at most a handful of ships and the rectangles are reused rather
    // than rebuilt, so this runs every frame without allocating.
    // ============================================================================================
    void RefreshSurveyMarkers()
    {
        if (surveyMarkerLayer == null) return;

        int n = (body?.surface != null && !GameMode.DevMode && !body.Surveyed)
            ? Survey.ActiveBlocks(body, fogBlocks) : 0;

        if (n == 0)
        {
            if (surveyMarkerLayer.gameObject.activeSelf) surveyMarkerLayer.gameObject.SetActive(false);
            return;
        }
        if (!surveyMarkerLayer.gameObject.activeSelf) surveyMarkerLayer.gameObject.SetActive(true);

        while (surveyMarkers.Count < n) MakeSurveyMarker();

        int w = body.surface.width, h = body.surface.height;
        Color fill = SurveyVeil.MarkerColor();
        Color edge = SurveyVeil.MarkerEdgeColor();

        for (int i = 0; i < surveyMarkers.Count; i++)
        {
            var rt = surveyMarkers[i];
            bool live = i < n;
            if (rt.gameObject.activeSelf != live) rt.gameObject.SetActive(live);
            if (!live) continue;

            var blk = fogBlocks[i];

            // Blocks wrap in rank space. A block straddling the seam is drawn at its left run only —
            // the map's own mirror layers redraw the wrapped remainder, so a second rectangle here
            // would double up on exactly the worlds where the mirrors are already doing the job.
            float x0 = blk.x0 / (float)w;
            float x1 = Mathf.Min(1f, (blk.x0 + blk.w) / (float)w);
            float y0 = blk.y0 / (float)h;
            float y1 = Mathf.Min(1f, (blk.y0 + blk.h) / (float)h);

            rt.anchorMin = new Vector2(x0, y0);
            rt.anchorMax = new Vector2(x1, y1);
            rt.offsetMin = Vector2.zero; rt.offsetMax = Vector2.zero;

            surveyMarkerFills[i].color = fill;
            surveyMarkerEdges[i].color = edge;
        }
    }

    void MakeSurveyMarker()
    {
        var rt = UIFactory.NewUI(surveyMarkerLayer, "Block").GetComponent<RectTransform>();
        rt.pivot = new Vector2(0.5f, 0.5f);

        var f = rt.gameObject.AddComponent<Image>();
        f.raycastTarget = false;

        // The border is four child edges at a fixed pixel thickness, so the frame stays a hairline at
        // every zoom instead of growing into the block it is supposed to be outlining.
        var holder = UIFactory.NewUI(rt, "Edges").GetComponent<RectTransform>();
        holder.anchorMin = Vector2.zero; holder.anchorMax = Vector2.one;
        holder.offsetMin = Vector2.zero; holder.offsetMax = Vector2.zero;
        var tint = holder.gameObject.AddComponent<Image>();
        tint.color = new Color(0, 0, 0, 0);
        tint.raycastTarget = false;

        const float T = 2f;
        MarkerEdge(holder, new Vector2(0, 1), new Vector2(1, 1), new Vector2(0, -T), Vector2.zero);
        MarkerEdge(holder, new Vector2(0, 0), new Vector2(1, 0), Vector2.zero, new Vector2(0, T));
        MarkerEdge(holder, new Vector2(0, 0), new Vector2(0, 1), Vector2.zero, new Vector2(T, 0));
        MarkerEdge(holder, new Vector2(1, 0), new Vector2(1, 1), new Vector2(-T, 0), Vector2.zero);

        surveyMarkers.Add(rt);
        surveyMarkerFills.Add(f);
        surveyMarkerEdges.Add(tint);
    }

    static void MarkerEdge(RectTransform parent, Vector2 aMin, Vector2 aMax, Vector2 oMin, Vector2 oMax)
    {
        var e = UIFactory.NewUI(parent, "Edge").GetComponent<RectTransform>();
        e.anchorMin = aMin; e.anchorMax = aMax;
        e.offsetMin = oMin; e.offsetMax = oMax;
        var img = e.gameObject.AddComponent<Image>();
        img.raycastTarget = false;
        e.gameObject.AddComponent<FrameEdgeTint>();
    }

    /// Is a ship mapping any moon whose pane is open? (No allocation: a Dictionary's own enumerator.)
    bool AnyOpenMoonSurveying()
    {
        foreach (var kv in moonFog) if (Survey.InProgress(kv.Key)) return true;
        return false;
    }

    void RefreshSurveyFog()
    {
        // ---- The host map ----
        if (surveyFogImage != null)
        {
            bool want = WantsFog(body);
            if (!want)
            {
                if (surveyFogImage.gameObject.activeSelf) surveyFogImage.gameObject.SetActive(false);
            }
            else
            {
                surveyFogTex = BuildFogTexture(body, surveyFogTex);
                surveyFogImage.texture = surveyFogTex;
                if (!surveyFogImage.gameObject.activeSelf) surveyFogImage.gameObject.SetActive(true);
            }
        }

        // ---- And every open moon pane, on its own progress ----
        foreach (var kv in moonFog)
        {
            var m = kv.Key;
            var img = kv.Value;
            if (img == null) continue;

            bool want = WantsFog(m);
            if (!want)
            {
                if (img.gameObject.activeSelf) img.gameObject.SetActive(false);
                continue;
            }

            moonFogTex.TryGetValue(m, out var mtex);
            mtex = BuildFogTexture(m, mtex);
            moonFogTex[m] = mtex;
            img.texture = mtex;
            if (!img.gameObject.activeSelf) img.gameObject.SetActive(true);
        }
    }

    /// Texels per tile for the power overlay. See the rim note in RefreshPowerOverlay for why this is
    /// coarser than the index overlays' — this one repaints on a timer, they repaint on a change.
    // Halved 2026-12-09 with OverlaySub, for the same reason.
    static int PowerSub(int w, int h)
    {
        long cells = (long)w * h;
        if (cells <= 90_000) return 4;
        return 2;
    }

    // ============================================================================================
    // THE TRANSMISSION LINES
    //
    // Electric blue, pylon to pylon, in the Power overlay — the same blue the plants and relays are
    // drawn in, because it is the same thing: the infrastructure, as opposed to the yellow ground it
    // lights. A chain of relays used to read as a row of unrelated dots, and whether any two of them
    // were actually carrying power to each other was invisible.
    //
    // Drawn as ROTATED QUADS on their own layer rather than into the overlay texture. The texture is one
    // texel per tile, so a diagonal line in it would be a staircase of whole cells — unreadable at the
    // zoom levels where the chain matters, and it would also stamp over the yellow it is supposed to sit
    // on top of. A quad is a straight line at any angle and any zoom, and its thickness stays in pixels.
    // ============================================================================================
    RectTransform nodeLinkLayer;

    // WHICH pylons are joined, cached; WHERE those joins are on screen, per frame.
    //
    // The two change on completely different clocks and separating them matters. The link list is an
    // O(relays^2) scan with a dictionary lookup per pair, and it only moves when a building does — but
    // the QUADS are measured in map pixels and have to be re-laid every time the map is zoomed or
    // panned. Rebuilding the list every frame to satisfy the quads would put a quadratic scan on the
    // frame budget for a set of wires that had not changed.
    List<PowerGrid.NodeLink> nodeLinks = new List<PowerGrid.NodeLink>();
    float nodeLinkRefreshIn;

    void DrawNodeLinks(bool show)
    {
        if (nodeLinkLayer == null)
        {
            if (!show) return;
            nodeLinkLayer = UIFactory.NewUI(mapRT, "NodeLinks").GetComponent<RectTransform>();
            UIFactory.Stretch(nodeLinkLayer);
            var img = nodeLinkLayer.gameObject.AddComponent<Image>();
            img.color = new Color(0, 0, 0, 0); img.raycastTarget = false;
        }

        if (nodeLinkLayer.gameObject.activeSelf != show) nodeLinkLayer.gameObject.SetActive(show);
        if (!show || body?.surface == null) { nodeLinks.Clear(); nodeLinkLaidKey = 0; return; }

        // On the same cadence as the power overlay's repaint, and for the same reason: it follows a
        // number that drifts, and a quarter-second of lag on a wire appearing is invisible.
        bool relinked = false;
        nodeLinkRefreshIn -= Time.unscaledDeltaTime;
        if (nodeLinkRefreshIn <= 0f || nodeLinks == null)
        {
            nodeLinkRefreshIn = 0.25f;
            nodeLinks = PowerGrid.NodeLinks(body);
            relinked = true;
        }

        int w = body.surface.width, h = body.surface.height;
        float tileW = mapRT.rect.width / w, tileH = mapRT.rect.height / h;

        // RE-LAID ONLY WHEN SOMETHING MOVED: the link list was refreshed, or the map's scale changed. The
        // quads used to be destroyed and recreated every frame the grid was up — a GameObject per wire per
        // frame, and a canvas rebuild with them — to re-measure lengths that only change on a zoom. A pan
        // moves the map under the layer, which carries the wires with it for free.
        long laid = KeyMix(KeyMix(KeyMix(1469598103934665603L, Mathf.RoundToInt(tileW * 64f)), Mathf.RoundToInt(tileH * 64f)),
                           System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(body));
        if (!relinked && laid == nodeLinkLaidKey) return;
        nodeLinkLaidKey = laid;

        var nets = PowerGrid.Nets(body);

        int used = 0;
        foreach (var link in nodeLinks)
        {
            // The same electric blue RefreshPowerOverlay paints the relays themselves in — dulled to
            // the grey it paints a FAILED grid in when this span is carrying nothing. A chain that is
            // intact but dead should not look identical to one delivering power; the yellow underneath
            // it already says so, and the wire agreeing costs one lookup.
            var net = link.net >= 1 && link.net <= nets.Count ? nets[link.net - 1] : null;
            var wire = net != null && net.Failed
                ? new Color(0.42f, 0.45f, 0.50f, 0.85f)
                : new Color(0.25f, 0.72f, 1.00f, 0.95f);

            // The link's ends are cell CENTRES in cell units (2026-12-13: a wire can start at a 2x2
            // capitol's middle, not only at a 1x1 pylon's cell). A wire across the lat/long date line or a
            // cube face seam is drawn in pieces, each run to the map's / face's edge where it leaves
            // (SurfaceGridUI.LinePieces); a wire the map shows whole is one piece, exactly as before.
            linkPieces.Clear();
            int pieces = SurfaceGridUI.LinePieces(w, h, link.a, link.b, linkPieces);
            for (int pi = 0; pi < pieces; pi++)
            {
                // Cell units -> the map's local space (origin at its middle, which is what anchoring at
                // 0.5,0.5 and offsetting by an anchoredPosition means).
                var pa = linkPieces[pi * 2]; var pb = linkPieces[pi * 2 + 1];
                Vector2 a = new Vector2((pa.x - w * 0.5f) * tileW, (pa.y - h * 0.5f) * tileH);
                Vector2 bb = new Vector2((pb.x - w * 0.5f) * tileW, (pb.y - h * 0.5f) * tileH);

                Vector2 d = bb - a;
                float len = d.magnitude;
                if (len < 0.01f) continue;

                // Pooled: a wire quad is reused from the last layout rather than made afresh.
                Image q;
                if (used < nodeLinkQuads.Count && nodeLinkQuads[used] != null)
                {
                    q = nodeLinkQuads[used];
                    q.color = wire;
                    if (!q.gameObject.activeSelf) q.gameObject.SetActive(true);
                }
                else
                {
                    q = UIFactory.Panel(nodeLinkLayer, "wire", wire);
                    q.raycastTarget = false;
                    if (used < nodeLinkQuads.Count) nodeLinkQuads[used] = q; else nodeLinkQuads.Add(q);
                }
                used++;
                var rt = q.rectTransform;
                rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
                rt.pivot = new Vector2(0.5f, 0.5f);
                rt.sizeDelta = new Vector2(len, NodeLinkPx);
                rt.anchoredPosition = (a + bb) * 0.5f;
                rt.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg);
            }
        }

        // Spare quads from a longer list are parked, not destroyed — the next pylon will want one.
        for (int i = used; i < nodeLinkQuads.Count; i++)
            if (nodeLinkQuads[i] != null && nodeLinkQuads[i].gameObject.activeSelf) nodeLinkQuads[i].gameObject.SetActive(false);
    }

    readonly List<Image> nodeLinkQuads = new List<Image>();
    readonly List<Vector2> linkPieces = new List<Vector2>();   // scratch for SurfaceGridUI.LinePieces
    long nodeLinkLaidKey;

    /// Wire thickness, in screen pixels — like the building outlines, so it stays a line at every zoom.
    const float NodeLinkPx = 2.5f;

    void EnsureOverlayTex(int w, int h)
    {
        if (overlayTex != null && overlayTex.width == w && overlayTex.height == h) return;
        if (overlayTex != null) Destroy(overlayTex);
        indexOverlayKey = 0;   // a new texture holds nothing yet
        overlayTex = new Texture2D(w, h, TextureFormat.RGBA32, false)
        { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
    }

    // ---- Tectonics overlay ----
    // Like the power overlay, this doesn't ramp an index — it draws the plate geometry directly: a
    // translucent WHITE wash over the whole map (so it reads at a glance as the tectonic view), with the
    // FAULT LINES between plates painted red. Built from the same TectonicsMap the terrain generator folds
    // its mountains from, so the red lines mark exactly the margins the ranges and volcanoes gather along
    // — the line is a GUIDELINE, not a boundary the mountains stay inside: the belt the terrain reads is
    // several times wider than the line drawn here, and deliberately so. Static (plates don't move frame
    // to frame), so it's painted once per rebuild rather than on a timer.
    void RefreshTectonicsOverlay()
    {
        int w = body.surface.width, h = body.surface.height;
        EnsureOverlayTex(w, h);

        var wash  = new Color(0.86f, 0.89f, 0.93f, 0.30f);   // translucent white plate wash
        var fault = new Color(0.95f, 0.16f, 0.16f, 0.98f);   // solid red plate border

        // READ OFF THE PLATE MAP, not off a sampled distance field. TectonicsMap.Tiles has already decided
        // which plate owns every tile and which tiles carry the line, and it guarantees the three things a
        // thresholded band could not: exactly one tile of red between any two plates, never two; a line
        // that is never dashed or missing; and a line that is 4-CONNECTED, stepping sideways one tile at a
        // time as it climbs, rather than a staircase of corner-touching dots. See the header there.
        var map = TectonicsMap.Tiles(body);
        var px = new Color[w * h];

        if (map == null || map.width != w || map.height != h)
        {
            for (int i = 0; i < px.Length; i++) px[i] = wash;
        }
        else
        {
            for (int i = 0; i < px.Length; i++) px[i] = map.border[i] ? fault : wash;
        }

        overlayTex.SetPixels(px);
        overlayTex.Apply();
        overlayImage.texture = overlayTex;
        indexOverlayKey = 0;   // the shared texture no longer holds an index map
    }

    // A red arrow per plate, at the plate's centre, pointing the way the plate pushes and sized by how
    // hard — the request's "each continent should have a red arrow ... the size should indicate how
    // strongly it is pushing". Same TectonicsMap geometry as the fault wash and the terrain.
    void DrawPlateArrows()
    {
        ClearPlateArrows();
        if (plateArrowLayer == null || body?.surface == null || !TectonicsMap.Active(body)) return;
        var layout = TectonicsMap.Get(body);
        if (layout?.plates == null) return;

        // A plate the absorption pass took off the map has no arrow. It has no ground either — an arrow
        // over somebody else's continent, pushing a plate that is no longer drawn anywhere, is the map
        // annotating a thing that is not on it.
        var tiles = TectonicsMap.Tiles(body);

        foreach (var plate in layout.plates)
        {
            if (tiles?.plateDrawn != null && plate.id < tiles.plateDrawn.Length && !tiles.plateDrawn[plate.id])
                continue;

            TectonicsMap.ArrowOnMap(plate, out float u, out float v, out Vector2 dir, out float strength);
            if (dir.sqrMagnitude < 1e-6f) continue;
            // ArrowOnMap speaks lat/long; on a cube place it on the atlas and turn the arrow by the face's
            // frame (a short step along it, mapped through the same projection).
            if (SphereGrid.IsCube(body.surface))
            {
                var a0 = SphereGrid.MapFrac(body.surface, u, v);
                float eps = 0.004f;
                var a1 = SphereGrid.MapFrac(body.surface, Mathf.Repeat(u + dir.x * eps, 1f), Mathf.Clamp01(v + dir.y * eps * 2f));
                var d2 = new Vector2((a1.x - a0.x) * body.surface.width, (a1.y - a0.y) * body.surface.height);
                u = a0.x; v = a0.y;
                if (d2.sqrMagnitude > 1e-8f) dir = d2.normalized * dir.magnitude;
            }

            var go = UIFactory.NewUI(plateArrowLayer, "PlateArrow");
            var img = go.AddComponent<Image>();
            img.sprite = SurfaceMarkerArt.Arrow();
            img.raycastTarget = false;
            img.color = new Color(0.96f, 0.18f, 0.18f, 0.95f);   // same red as the fault lines
            var rt = img.rectTransform;
            rt.anchorMin = rt.anchorMax = new Vector2(u, v);
            rt.pivot = new Vector2(0.5f, 0.5f);
            float sz = Mathf.Lerp(16f, 34f, Mathf.Clamp01(strength));
            rt.sizeDelta = new Vector2(sz * 0.7f, sz);
            rt.anchoredPosition = Vector2.zero;
            // SurfaceMarkerArt.Arrow points straight DOWN (-Y) by default. Rotating a down-vector by z=θ
            // (CCW) sends it to (sinθ, -cosθ); solving that == dir gives θ = atan2(dir.x, -dir.y).
            rt.localEulerAngles = new Vector3(0f, 0f, Mathf.Atan2(dir.x, -dir.y) * Mathf.Rad2Deg);
        }
    }

    void ClearPlateArrows()
    {
        if (plateArrowLayer == null) return;
        for (int i = plateArrowLayer.childCount - 1; i >= 0; i--) Destroy(plateArrowLayer.GetChild(i).gameObject);
    }

    // ---- Structures on the map ----
    // ============================================================================================
    // DRAWN INCREMENTALLY: ONE GROUP PER BUILDING AND PER QUEUED JOB
    //
    // This used to tear down every structure on the map — art, footprint lines, and both wrap-mirror
    // copies of each — and build them all again on every Rebuild. Rebuild runs whenever the window's
    // shape changes, which includes every placement confirmed, every road tile the toolbox brush
    // queues, every job that completes and every step of a survey; on a built-up world that is thousands
    // of GameObjects destroyed and recreated per event, and it was the hitch after every click.
    //
    // Now each building and each queued job owns a group (a stretched holder in the piece layer and one
    // in each mirror), stamped with a hash of everything its drawing reads. A rebuild keeps every group
    // whose hash still matches, redraws the ones that changed, and drops the ones whose building or job
    // is gone. The picture is the same; only the work is different.
    //
    // The hash includes what stands on the cells AROUND a footprint, because some art joins its
    // neighbours (the storage yard reads as one warehouse) — a facility going up next door has to redraw
    // the one already standing, exactly as the old full redraw did.
    // ============================================================================================
    sealed class PieceGroup
    {
        public long sig;
        public int seenPass;
        public RectTransform[] roots;                              // [0] the real layer, then one per wrap mirror
        public readonly List<Graphic> art = new List<Graphic>();   // a construction ghost's quads, for the breath
        public readonly List<Graphic> fill = new List<Graphic>();  // ...and its full-colour art, clipped to progress
    }

    /// Identity, not equality: two records with the same fields are still two buildings.
    sealed class RefComparer : IEqualityComparer<object>
    {
        bool IEqualityComparer<object>.Equals(object a, object b) => ReferenceEquals(a, b);
        int IEqualityComparer<object>.GetHashCode(object o) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(o);
    }

    readonly Dictionary<object, PieceGroup> pieceGroups = new Dictionary<object, PieceGroup>(new RefComparer());
    readonly List<object> pieceGroupScratch = new List<object>();
    readonly Dictionary<Vector2Int, int> pieceCellType = new Dictionary<Vector2Int, int>();
    int piecePass;

    /// Throw every group away, so the next DrawPieces draws the world from scratch — for when something
    /// the hashes do not cover has changed (terraforming can put a building under water).
    void ClearPieceGroups()
    {
        foreach (var kv in pieceGroups) DestroyPieceGroup(kv.Value);
        pieceGroups.Clear();
        constructionQuads.Clear();
        constructionFills.Clear();
        prevFills.Clear();
    }

    static void DestroyPieceGroup(PieceGroup g)
    {
        if (g?.roots == null) return;
        foreach (var r in g.roots) if (r != null) Destroy(r.gameObject);
    }

    /// Everything a footprint's drawing depends on: the map's size, the class, its tier, the owner's
    /// livery, the cells, and what stands on the cells around them.
    long PieceSig(int type, int level, List<Vector2Int> cells)
    {
        int w = body.surface.width, h = body.surface.height;
        long k = 1469598103934665603L;
        k = KeyMix(k, w); k = KeyMix(k, h); k = KeyMix(k, mirrors.Count);
        k = KeyMix(k, type); k = KeyMix(k, level);
        k = KeyMix(k, body.owner != null ? body.owner.color.GetHashCode() : 0);
        k = KeyMix(k, BuildingArt.SpeciesOf(body));   // the architecture style (BuildingArtSpecies)
        k = KeyMix(k, cells.Count);
        for (int i = 0; i < cells.Count; i++)
        {
            var c = cells[i];
            k = KeyMix(k, c.x * 73856093L ^ c.y * 19349663L);
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dy == 0) continue;
                    if (!SphereGrid.Offset(w, h, c.x, c.y, dx, dy, out int ox, out int oy)) continue;
                    var n = new Vector2Int(ox, oy);
                    if (pieceCellType.TryGetValue(n, out int nt)) k = KeyMix(k, (dx + 2) * 7 + (dy + 2) * 131 + nt * 1009L);
                }
        }
        return k;
    }

    /// The group for `key`, kept if its hash still matches and made afresh (empty, `fresh`) if not.
    PieceGroup PieceGroupFor(object key, long sig, out bool fresh)
    {
        if (pieceGroups.TryGetValue(key, out var g) && g != null && g.sig == sig && g.roots != null && g.roots[0] != null)
        {
            g.seenPass = piecePass;
            fresh = false;
            return g;
        }
        if (g != null) DestroyPieceGroup(g);

        g = new PieceGroup { sig = sig, seenPass = piecePass, roots = new RectTransform[1 + mirrors.Count] };
        g.roots[0] = NewPieceRoot(pieceLayer);
        for (int i = 0; i < mirrors.Count; i++)
            g.roots[i + 1] = mirrors[i].pieces != null ? NewPieceRoot(mirrors[i].pieces) : null;
        pieceGroups[key] = g;
        fresh = true;
        return g;
    }

    static RectTransform NewPieceRoot(RectTransform parent)
    {
        var rt = UIFactory.NewUI(parent, "piece").GetComponent<RectTransform>();
        UIFactory.Stretch(rt);
        return rt;
    }

    void DrawPieces()
    {
        piecePass++;
        storeCellsFrame = -1;   // a building may have gone up or come down earlier this same frame

        // The animated ghosts are re-collected below from whichever job groups survive; the list must not
        // keep references to quads in groups that are about to go.
        constructionQuads.Clear();
        prevFills.Clear();
        foreach (var f in constructionFills) if (f.img != null) prevFills[f.img] = f;
        constructionFills.Clear();

        if (body?.surface == null) { ClearPieceGroups(); return; }

        // What stands where, once, for the neighbour term of every hash.
        pieceCellType.Clear();
        foreach (var p in SurfaceBuildManager.On(body))
        {
            if (p == null) continue;
            foreach (var c in SurfaceBuildingDatabase.Footprint(p)) pieceCellType[c] = p.type;
        }
        var queued = SurfaceBuildQueue.Peek(body);
        if (queued != null)
            foreach (var job in queued)
                if (job?.cells != null)
                    foreach (var c in job.cells) pieceCellType[c] = 100000 + (int)job.type;

        foreach (var p in SurfaceBuildManager.On(body))
        {
            if (p == null) continue;
            var cells = SurfaceBuildingDatabase.Footprint(p);
            var g = PieceGroupFor(p, PieceSig(p.type, p.level, cells), out bool fresh);
            if (!fresh) continue;

            // Drawn into the real layer AND both wrap mirrors. Structures have to survive the seam: a map
            // that loops but whose cities vanish as they cross the join is worse than one that does not
            // loop at all, because it looks like the buildings were destroyed.
            //
            // TRANSPARENT ART (2026-10-10): a building stands on the terrain instead of on a square of
            // its own colour, so the tiles it owns are no longer obvious from a filled block. What says
            // which ground is the building's is a FAINT footprint line round its perimeter, always on
            // and drawn UNDER the art — enough to plan around, quiet enough that a colony reads as
            // buildings on a world rather than a spreadsheet of boxes. The hover frame (DrawHoverFrame)
            // and the selected building's gold frame (DrawSelectionMarker) say it loudly on demand.
            for (int r = 0; r < g.roots.Length; r++)
            {
                if (g.roots[r] == null) continue;
                OutlineFootprint(g.roots[r], cells, FootprintLine);
                AddBuildingArt(g.roots[r], p.Type, cells, 1f);
            }
        }

        DrawConstructionGhosts();

        // Whatever was not met this pass has been demolished, finished or cancelled.
        pieceGroupScratch.Clear();
        foreach (var kv in pieceGroups) if (kv.Value == null || kv.Value.seenPass != piecePass) pieceGroupScratch.Add(kv.Key);
        foreach (var key in pieceGroupScratch) { DestroyPieceGroup(pieceGroups[key]); pieceGroups.Remove(key); }
        pieceGroupScratch.Clear();

        SyncWrapMirrors();

        // A building may have just appeared or gone under a cursor that has not moved.
        hoverFrameDirty = true;
    }

    /// The line every standing building carries round its footprint: black, a little over a quarter
    /// strength. Visible on bright grassland and on snow; gone into the ground on dark rock, where the
    /// building's own ink outline and shadow already separate it.
    static readonly Color FootprintLine = new Color(0f, 0f, 0f, 0.3f);

    // ============================================================================================
    // CONSTRUCTION GHOSTS — the ground a queued build has already claimed
    //
    // A confirmed build takes real time, and until this the map showed absolutely nothing for it: you
    // drew a six-tile farm, paid for it, and the world looked exactly as it had a second earlier. The
    // ground was reserved (SurfaceBuildQueue.PendingCells refuses a second job on it) but the only
    // evidence was a refusal when you tried to build there again. So the tiles a job holds are drawn as
    // a translucent shell of the building that is coming.
    //
    // READS AS UNFINISHED, THREE WAYS, because "faint version of a building" alone would just look like
    // a building drawn wrong:
    //
    //   IT BREATHES        a slow pulse in alpha — nothing else on this map moves, so movement means work
    //   IT FILLS IN        opacity rises with progress, so a site at 90% is nearly solid and one just
    //                      confirmed is a whisper. The map answers "how far along?" without the panel.
    //   ITS OUTLINE IS ITS OWN COLOUR, not the black every standing structure carries. That black line
    //                      is what makes a placed building look planted; withholding it is what makes
    //                      this one look pencilled in.
    //
    // A PAUSED job holds still and dims. It is not slow, it is stopped, and a paused site that kept
    // breathing at the same rate as a working one would say the opposite of what the pause button did.
    // ============================================================================================

    /// One ghost quad and the job it belongs to, so the animation can read that job's live progress
    /// rather than baking a brightness in at draw time and freezing it there until the next rebuild.
    struct ConstructionQuad
    {
        public Graphic img;
        public SurfaceBuildJob job;
    }
    readonly List<ConstructionQuad> constructionQuads = new List<ConstructionQuad>();

    // ============================================================================================
    // THE BUILD FILLS FROM THE BOTTOM UP (2026-12-09)
    //
    // "Have the ghost placement fill from bottom to top with the full colour image coinciding with the
    // completion percentage." Over the translucent ghost, each job carries a second copy of its art at
    // full opacity, CLIPPED to a progress line: the line runs from the bottom edge of the footprint's
    // lowest row (0%) to the top edge of its highest (100%), across the whole footprint at once, so a
    // tall multi-cell building fills as one picture rather than cell by cell.
    //
    // Clipping is done per cell image by pulling its rect's top anchor down to the line and shrinking its
    // uvRect's height by the same fraction (BuildingArt's uv rects grow upward from their y), so the
    // revealed part is the bottom of the art at its true scale — nothing squashes. A cell wholly above
    // the line is disabled. Written only when a cell's fraction moves by a texel's worth or so, so a
    // long build costs nothing between steps.
    // ============================================================================================
    struct ConstructionFill
    {
        public RawImage img;
        public SurfaceBuildJob job;
        public Rect uv;            // the cell's full uv slice
        public float cellBottom;   // the cell, in the map's normalised y
        public float cellTop;
        public float lineBottom;   // the footprint's whole extent, in the map's normalised y
        public float lineTop;
        public float shown;        // the fraction last written, -1 for never
    }
    readonly List<ConstructionFill> constructionFills = new List<ConstructionFill>();
    // Last pass's fills by image, so a kept group's already-clipped images recover their full uv.
    readonly Dictionary<RawImage, ConstructionFill> prevFills = new Dictionary<RawImage, ConstructionFill>();

    void DrawConstructionGhosts()
    {
        var jobs = SurfaceBuildQueue.Peek(body);
        if (jobs == null || jobs.Count == 0) return;

        foreach (var job in jobs)
        {
            if (job?.cells == null || job.cells.Count == 0) continue;
            var info = SurfaceBuildingDatabase.Get(job.type);
            if (info == null) continue;

            // The finished building's own ART, see-through (2026-10-10; it was a flat block of the class
            // colour, the last coloured square left on the map), so the ghost is recognisably THAT
            // structure — you can tell the queued reactor from the queued farm without reading a word.
            // Alpha is set per frame by AnimateConstruction; 0.3 is only the first frame's.

            // The outline is the class colour at near full strength: a shell that fades toward nothing
            // still has a crisp edge, so the FOOTPRINT — which is the thing the player needs to plan
            // around — is legible even when the site has barely started.
            var edge = Vivid(info.color);
            edge.a = 0.85f;

            // Its own group, like a building's (see DrawPieces): a job that is still standing keeps the
            // quads it has, and AnimateConstruction goes on breathing them where they are.
            var grp = PieceGroupFor(job, PieceSig((int)job.type, -1, job.cells), out bool fresh);
            if (fresh)
            {
                grp.art.Clear();
                grp.fill.Clear();
                // Real layer first, then onto the wrap mirrors, for the same reason the buildings go
                // there: a site that vanishes as it crosses the seam looks like a cancelled project.
                for (int r = 0; r < grp.roots.Length; r++)
                {
                    if (grp.roots[r] == null) continue;
                    OutlineFootprint(grp.roots[r], job.cells, edge);
                    AddBuildingArt(grp.roots[r], job.type, job.cells, 0.3f, grp.art);
                    // The finished art over the ghost, revealed from the bottom (AnimateConstruction).
                    AddBuildingArt(grp.roots[r], job.type, job.cells, 1f, grp.fill);
                }
            }
            foreach (var g in grp.art)
                if (g != null) constructionQuads.Add(new ConstructionQuad { img = g, job = job });

            // The footprint's vertical extent, for the progress line.
            int jobMinY = int.MaxValue, jobMaxY = int.MinValue;
            foreach (var jc in job.cells) { jobMinY = Mathf.Min(jobMinY, jc.y); jobMaxY = Mathf.Max(jobMaxY, jc.y); }
            float mapH = body.surface.height;
            foreach (var g in grp.fill)
            {
                var ri = g as RawImage;
                if (ri == null) continue;
                var frt = ri.rectTransform;
                // A rebuilt group's images arrive with their full anchors and uv; a kept group's have
                // already been clipped, so their full values are recovered from the cell they sit on.
                float cb = frt.anchorMin.y;
                int cellY = Mathf.RoundToInt(cb * mapH);
                var full = ri.uvRect;
                float shownBefore = -1f;
                if (prevFills.TryGetValue(ri, out var before)) { full = before.uv; shownBefore = before.shown; }
                constructionFills.Add(new ConstructionFill
                {
                    img = ri, job = job, uv = full,
                    cellBottom = cellY / mapH, cellTop = (cellY + 1) / mapH,
                    lineBottom = jobMinY / mapH, lineTop = (jobMaxY + 1) / mapH,
                    shown = shownBefore
                });
            }
        }

        // Clip the new fills now, so a fresh group never shows one frame of the finished building.
        AnimateConstructionFill();
    }

    /// The breath and the fill-in, per frame. Cheap: an alpha write per ghost cell, and only when it
    /// actually changed — writing a Graphic's colour dirties its mesh, and these sit on the same canvas
    /// as everything else in the window.
    void AnimateConstruction()
    {
        AnimateConstructionFill();
        if (constructionQuads.Count == 0) return;

        float breath = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 2.2f);

        for (int i = 0; i < constructionQuads.Count; i++)
        {
            var q = constructionQuads[i];
            if (q.img == null || q.job == null) continue;

            // A held job sits at a flat, dim alpha with no breath in it at all: still, and visibly
            // stalled, however far along it happens to be. The ghost no longer brightens with progress
            // (2026-12-09): the full-colour fill rising through it says how far along it is, and a
            // ghost that stayed a ghost keeps the line between built and unbuilt sharp.
            float a = q.job.paused
                ? 0.16f
                : 0.26f + 0.08f * breath;

            var c = q.img.color;
            if (Mathf.Abs(c.a - a) < 0.004f) continue;
            c.a = a;
            q.img.color = c;
        }
    }

    /// Clip each construction fill image to its job's progress line (see ConstructionFill). Touches an
    /// image only when its revealed fraction has moved by 1/32 of a cell, or crossed empty/full.
    void AnimateConstructionFill()
    {
        for (int i = 0; i < constructionFills.Count; i++)
        {
            var f = constructionFills[i];
            if (f.img == null || f.job == null) continue;

            // The art rises in the CLADDING stage, over the frame ConstructionAnim has put up (ConstructionFx).
            float line = Mathf.Lerp(f.lineBottom, f.lineTop, ConstructionFx.CladFraction(f.job.type, f.job.Progress));
            float span = f.cellTop - f.cellBottom;
            float frac = span > 0f ? Mathf.Clamp01((line - f.cellBottom) / span) : 0f;
            // Snap to 1/32 of a cell (two texels of 16px art): finer movement is invisible and would
            // only dirty the canvas.
            frac = Mathf.Floor(frac * 32f) / 32f;
            if (f.shown >= 0f && Mathf.Approximately(frac, f.shown)) continue;

            f.shown = frac;
            constructionFills[i] = f;

            bool on = frac > 0f;
            if (f.img.enabled != on) f.img.enabled = on;
            if (!on) continue;
            var rt = f.img.rectTransform;
            rt.anchorMax = new Vector2(rt.anchorMax.x, f.cellBottom + frac * span);
            f.img.uvRect = new Rect(f.uv.x, f.uv.y, f.uv.width, f.uv.height * frac);
        }
    }

    // ---- Confirm before building ----
    //
    // The panel is a child of the VIEWPORT and anchored to the map cell, so it sits next to the thing it
    // is asking about. A dialog in the middle of the screen would ask "place the Mine?" while covering
    // the ground you were looking at to decide.
    RectTransform confirmPanel;
    TMP_Text confirmText;
    Vector2Int pendingCell = new Vector2Int(-1, -1);
    int pendingRotation;
    SurfaceBuildingType? pendingType;

    /// The founding capitol / the landing hull on the world awaiting it: the only placements that keep
    /// a confirm step (see OnGridClick).
    bool SettlesWorld(SurfaceBuildingType t)
        => (t == SurfaceBuildingType.PlanetCapitol && HomeworldOnboarding.AwaitingCapitol(body))
        || (t == SurfaceBuildingType.ColonyShipBase && ColonyLanding.AwaitingOn(body));

    // ---- Confirming a non-functional placement (2026-12-14) ----
    //
    // Building outside the city limits is allowed now, at a falling output (CapitalRange.OutsideMult:
    // 80% / 50% / 10% / 0% at 1 / 2 / 3 / 4 tiles past them). Outline §4: "Building allowed most places with
    // confirmation + warnings for efficiency loss or no power." Every placement outside carries the warning
    // (RangeNote); one that would make NOTHING (0%) also needs a deliberate click, through the confirm step
    // each placement path already has: the fixed classes' AskPlace panel, the painted one-tile brush
    // (it asks on the press, skips such tiles mid-drag), the area fill (skips them), and a drawn shape's
    // "Build anyway" button (release no longer builds it).

    /// Would this fixed-footprint placement be non-functional (0% output past the limits)?
    bool NonFunctionalFixed(SurfaceBuildingType t, int x, int y, int rot)
        => body != null && CapitalRange.NonFunctionalAt(body, SurfaceBuildingDatabase.Get(t), SurfaceBuildingDatabase.Footprint(t, x, y, rot));

    /// Would the painted shape be non-functional? An extension is judged with the building it joins (a
    /// standing building is measured at its NEAREST tile, so joining one that works still works).
    bool DrawnShapeNonFunctional()
    {
        if (body == null || !BuildPlacement.IsFor(body) || BuildPlacement.Tiles == 0) return false;
        if (!CapitalRange.NonFunctionalAt(body, BuildPlacement.Info, BuildPlacement.Cells)) return false;
        var join = BuildPlacement.Expanding;
        return join == null || CapitalRange.OutputMult(body, join) <= 0f;
    }

    void AskPlace(int x, int y)
    {
        pendingCell = new Vector2Int(x, y);
        pendingRotation = rotation;
        pendingType = selected;
        BuildConfirmPanel();
        confirmKey = 0;   // a fresh question: compose its text now, whatever was asked last
        RefreshConfirmPanel();
    }

    void CancelPlace()
    {
        pendingType = null;
        pendingCell = new Vector2Int(-1, -1);
        if (confirmPanel != null) confirmPanel.gameObject.SetActive(false);
    }

    void DoPlace()
    {
        if (!pendingType.HasValue) { CancelPlace(); return; }

        // Re-check rather than trust the check from when the panel opened. Between then and now the
        // economy has ticked, another world may have spent the metal, and organic growth may have put a
        // settlement on the very cell being asked about.
        // Captured BEFORE the placement, because placing it is what ends the landing — asking
        // afterwards would always say no and the ship would never be consumed.
        bool wasLanding = ColonyLanding.AwaitingOn(body)
                       && pendingType.Value == SurfaceBuildingType.ColonyShipBase;
        bool wasFounding = HomeworldOnboarding.AwaitingCapitol(body)
                        && pendingType.Value == SurfaceBuildingType.PlanetCapitol;

        // EVERYTHING ELSE IS QUEUED. Only the two placements that SETTLE a world — the landing hull and
        // the founding capitol — go up on the spot, because they are what make building possible at all.
        // A spaceport or a shipyard now takes its build time and Labor like every other structure
        // (SurfaceBuildQueue.EnqueueFixed), and a refusal says why at the tile rather than just ticking.
        if (!wasLanding && !wasFounding)
        {
            var job = SurfaceBuildQueue.EnqueueFixed(body, pendingType.Value, pendingCell.x, pendingCell.y,
                                                     pendingRotation, out string why);
            if (job != null)
            {
                // The queue gained a row and the map a ghost: QueueSig picks both up next frame.
                SimpleAudio.Instance?.PlayComplete();
                RecordUndo(job, true);
                // Unique classes are done once queued — holding a second shipyard would only show red.
                if (SurfaceBuildingDatabase.Get(pendingType.Value).uniquePerWorld) selected = null;
            }
            else
            {
                SimpleAudio.Instance?.PlayTick();
                BuildPlacement.Flash(pendingCell, why);
            }
            CancelPlace();
            RecomputeHoverValidity();
            return;
        }

        if (SurfaceBuildManager.CanPlace(body, pendingType.Value, pendingCell.x, pendingCell.y, pendingRotation, out string refused) &&
            SurfaceBuildManager.Place(body, pendingType.Value, pendingCell.x, pendingCell.y, pendingRotation))
        {
            lastSig = null;   // the built list and the map both changed
            SimpleAudio.Instance?.PlayComplete();

            // THE HULL IS DOWN — the world becomes a colony and the ship in orbit is consumed.
            // Only after a placement that actually SUCCEEDED, so a refused landing leaves the ship
            // exactly where it was rather than deleting it for a building that never went up.
            if (wasLanding)
            {
                ColonyLanding.Complete();
                selected = null;          // stop holding the piece; the landing is over
            }
            if (wasFounding)
            {
                selected = null;
                HomeworldOnboarding.CapitolPlaced(body);
            }
        }
        else
        {
            SimpleAudio.Instance?.PlayTick();
            BuildPlacement.Flash(pendingCell, refused ?? "that spot is no longer free");
        }

        CancelPlace();
    }

    void BuildConfirmPanel()
    {
        if (confirmPanel != null) { confirmPanel.gameObject.SetActive(true); confirmPanel.SetAsLastSibling(); return; }

        confirmPanel = UIFactory.NewUI(hostViewport, "ConfirmPlace").GetComponent<RectTransform>();
        confirmPanel.sizeDelta = new Vector2(212, 62);
        var bg = confirmPanel.gameObject.AddComponent<Image>();
        bg.color = new Color(0.05f, 0.09f, 0.14f, 0.97f);
        var outline = confirmPanel.gameObject.AddComponent<Outline>();
        outline.effectColor = UITheme.Accent;
        outline.effectDistance = new Vector2(1.2f, -1.2f);

        var v = confirmPanel.gameObject.AddComponent<VerticalLayoutGroup>();
        v.padding = new RectOffset(6, 6, 5, 5); v.spacing = 4;
        v.childControlWidth = true; v.childControlHeight = true;
        v.childForceExpandWidth = true; v.childForceExpandHeight = false;

        confirmText = UIFactory.Text(confirmPanel, "", UITheme.SmallSize, UITheme.Text, TextAlignmentOptions.Left);
        var tle = confirmText.gameObject.AddComponent<LayoutElement>();
        tle.preferredHeight = 30f;

        var row = UIFactory.NewUI(confirmPanel, "Row");
        UIFactory.AddLayout(row, 22);
        var h = row.AddComponent<HorizontalLayoutGroup>();
        h.spacing = 4;
        h.childControlWidth = true; h.childControlHeight = true;
        h.childForceExpandWidth = true; h.childForceExpandHeight = true;

        UIFactory.Button(row.transform, "Build", DoPlace, 20);
        UIFactory.Button(row.transform, "Cancel", CancelPlace, 20);

        confirmPanel.SetAsLastSibling();   // above the pane's corner controls, also a child of the viewport
    }

    /// Grow a floating confirm panel to fit its text, so a warning line never spills over the buttons.
    /// The width is fixed; the height follows the text. Padding and the button row match how the three
    /// panels (fixed confirm, placement confirm, demolition confirm) are built.
    static void FitPanelToText(RectTransform panel, TMP_Text text, float width)
    {
        if (panel == null || text == null) return;
        float th = Mathf.Ceil(text.GetPreferredValues(text.text, width - 12f, 0f).y);
        var le = text.GetComponent<LayoutElement>();
        if (le != null) le.preferredHeight = th;
        panel.sizeDelta = new Vector2(width, th + 5f + 5f + 4f + 22f);
    }

    // The confirm panel is re-placed every frame (it is anchored to a cell of a map that may be moving)
    // but its text only changes with the question or the economy, so it is re-composed — and re-measured
    // by TextMeshPro — when the question changes or a few times a second, not every frame.
    long confirmKey;
    float confirmAt;

    void RefreshConfirmPanel()
    {
        if (confirmPanel == null || !pendingType.HasValue || body?.surface == null) return;

        long ck = 1469598103934665603L;
        ck = KeyMix(ck, System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(body));
        ck = KeyMix(ck, (int)pendingType.Value);
        ck = KeyMix(ck, pendingCell.x); ck = KeyMix(ck, pendingCell.y); ck = KeyMix(ck, pendingRotation);
        if (ck != confirmKey || Time.unscaledTime >= confirmAt)
        {
            confirmKey = ck;
            confirmAt = Time.unscaledTime + 0.25f;
            ComposeConfirmText();
        }
        PositionConfirmPanel();
    }

    void ComposeConfirmText()
    {
        var info = SurfaceBuildingDatabase.Get(pendingType.Value);
        int m = ColonyManager.DiscCost(info.costMetal), e = ColonyManager.DiscCost(info.costEnergy);
        string hex = ColorUtility.ToHtmlStringRGB(Vivid(info.color));
        // "•" and not "■": the Geometric Shapes block isn't in the LiberationSans atlas, so a square
        // renders as a tofu box. This is the same swatch glyph the rest of the UI settled on.
        // The founding capitol costs nothing (SurfaceBuildManager.Founding), so it says so.
        bool free = pendingType.Value == SurfaceBuildingType.PlanetCapitol && HomeworldOnboarding.AwaitingCapitol(body);
        string price = free ? "free" : ResourceIcons.Price(m, e, SpeciesCosts.KindForTiles(info.Cells));
        bool settles = free || (ColonyLanding.AwaitingOn(body) && pendingType.Value == SurfaceBuildingType.ColonyShipBase);
        var csb = new System.Text.StringBuilder();
        csb.Append($"<color=#{hex}>•</color> Build <b>{info.name}</b> here?\n");
        csb.Append($"<size=10><color=#9FB4C8>{price} · ({pendingCell.x},{pendingCell.y})</color></size>");
        // How long, and how much of the workforce — the same figures the queue row will show, so the
        // decision is made with them rather than discovered after.
        csb.Append(settles
            ? "\n<size=10><color=#9FB4C8>goes up at once and settles this world</color></size>"
            : GameMode.DevMode
                ? $"\n<size=10><color=#9FB4C8>{GameMode.InstantBuildLabel}</color></size>"
                : $"\n<size=10><color=#9FB4C8>builds in {GameCalendar.Duration(info.buildTime * TechEffects.BuildTimeMult)} · " +
                  $"{BuildScaling.LaborPerTile(pendingType.Value):0.#} Labor</color></size>");
        string pw = SurfaceBuildManager.PowerWarning(body, info,
            SurfaceBuildingDatabase.Footprint(pendingType.Value, pendingCell.x, pendingCell.y, pendingRotation));
        if (pw != null) csb.Append($"\n<size=10><color=#{ColorUtility.ToHtmlStringRGB(UITheme.Warn)}>{pw}</color></size>");
        string underFixed = UnderwaterNote(
            SurfaceBuildingDatabase.Footprint(pendingType.Value, pendingCell.x, pendingCell.y, pendingRotation), info);
        if (underFixed != null) csb.Append($"\n<size=10>{underFixed}</size>");
        string zoneFixed = RangeNote(
            SurfaceBuildingDatabase.Footprint(pendingType.Value, pendingCell.x, pendingCell.y, pendingRotation), info);
        if (zoneFixed != null) csb.Append($"\n<size=10>{zoneFixed}</size>");
        string composed = csb.ToString();
        if (composed != confirmText.text)
        {
            confirmText.text = composed;
            FitPanelToText(confirmPanel, confirmText, 212f);
        }
    }

    void PositionConfirmPanel()
    {
        // Follow the cell. Anchored in the MAP's normalised space so it tracks through zoom and pan
        // rather than being pinned to a screen position the map has since slid out from under.
        int w = body.surface.width, hgt = body.surface.height;
        Vector2 cellCentre = new Vector2((pendingCell.x + 0.5f) / w, (pendingCell.y + 0.5f) / hgt);
        Vector2 inMap = new Vector2((cellCentre.x - 0.5f) * mapRT.rect.width,
                                    (cellCentre.y - 0.5f) * mapRT.rect.height);
        Vector2 pos = inMap + mapPan + new Vector2(0f, 46f);   // just above the footprint

        // Keep it inside the viewport: a confirm you have to pan to find is worse than no confirm.
        var vp = hostViewport.rect;
        float hw = confirmPanel.sizeDelta.x * 0.5f, hh = confirmPanel.sizeDelta.y * 0.5f;
        pos.x = Mathf.Clamp(pos.x, vp.xMin + hw, vp.xMax - hw);
        pos.y = Mathf.Clamp(pos.y, vp.yMin + hh, vp.yMax - hh);

        confirmPanel.anchorMin = confirmPanel.anchorMax = new Vector2(0.5f, 0.5f);
        confirmPanel.pivot = new Vector2(0.5f, 0.5f);
        confirmPanel.anchoredPosition = pos;
    }

    // A thin black outline around a placed structure's PERIMETER.
    //
    // The perimeter, not each cell. Outlining every cell would draw a black grid THROUGH a multi-cell
    // building and read as several small structures rather than one large one — the opposite of what an
    // outline is for. So an edge is drawn only where the neighbouring cell isn't part of this same
    // building.
    //
    // Thickness is in PIXELS, not in cells, so it stays a hairline at every zoom. In cells it would
    // vanish when zoomed out and become a fat black border when zoomed in.
    ///
    /// `edge` overrides the colour. A standing building outlines in black — that black line is what
    /// separates it from the ground — while a construction site outlines in its own hue, so the two
    /// never read as the same kind of thing even at a glance.
    ///
    /// `px` is the thickness in screen pixels; the hover and selection frames are heavier than the
    /// standing building's hairline.
    void OutlineFootprint(RectTransform layer, List<Vector2Int> cells, Color? edge = null, float px = OutlinePx)
    {
        if (cells == null || cells.Count == 0) return;

        var set = new HashSet<Vector2Int>(cells);
        foreach (var cell in cells)
        {
            if (!set.Contains(cell + Vector2Int.up))    AddEdgeQuad(layer, cell.x, cell.y, 0, edge, px);
            if (!set.Contains(cell + Vector2Int.right)) AddEdgeQuad(layer, cell.x, cell.y, 1, edge, px);
            if (!set.Contains(cell + Vector2Int.down))  AddEdgeQuad(layer, cell.x, cell.y, 2, edge, px);
            if (!set.Contains(cell + Vector2Int.left))  AddEdgeQuad(layer, cell.x, cell.y, 3, edge, px);
        }
    }

    /// Outline thickness, in screen pixels. Thin, but never sub-pixel — below 1 it starts dropping out
    /// entirely on some edges as the rasteriser rounds.
    const float OutlinePx = 1.5f;

    /// One edge of one cell. dir: 0=top, 1=right, 2=bottom, 3=left. Drawn INSIDE the cell, so the
    /// outline never encroaches on the neighbouring tile's ground.
    void AddEdgeQuad(RectTransform layer, int x, int y, int dir, Color? edge = null, float px = OutlinePx)
    {
        if (body?.surface == null) return;
        int w = body.surface.width, h = body.surface.height;

        float l = x / (float)w, r = (x + 1) / (float)w;
        float b = y / (float)h, t = (y + 1) / (float)h;

        var q = UIFactory.Panel(layer, "o", edge ?? Color.black);
        q.raycastTarget = false;
        var rt = q.rectTransform;

        // The ANCHORS collapse onto the edge; the OFFSETS then give it thickness. Both halves matter:
        // collapsing the anchors is what makes it an edge rather than the whole cell, and expressing the
        // thickness as a pixel offset is what keeps it a hairline at every zoom (an anchor-space
        // thickness would scale with the map and become a fat black border zoomed in).
        switch (dir)
        {
            case 0:  // top
                rt.anchorMin = new Vector2(l, t); rt.anchorMax = new Vector2(r, t);
                rt.offsetMin = new Vector2(0f, -px); rt.offsetMax = Vector2.zero;
                break;
            case 1:  // right
                rt.anchorMin = new Vector2(r, b); rt.anchorMax = new Vector2(r, t);
                rt.offsetMin = new Vector2(-px, 0f); rt.offsetMax = Vector2.zero;
                break;
            case 2:  // bottom
                rt.anchorMin = new Vector2(l, b); rt.anchorMax = new Vector2(r, b);
                rt.offsetMin = Vector2.zero; rt.offsetMax = new Vector2(0f, px);
                break;
            default: // left
                rt.anchorMin = new Vector2(l, b); rt.anchorMax = new Vector2(l, t);
                rt.offsetMin = Vector2.zero; rt.offsetMax = new Vector2(px, 0f);
                break;
        }
    }

    // Push a colour away from grey, so a structure's own hue is as strong as it can be.
    static Color Vivid(Color c)
    {
        float grey = c.r * 0.299f + c.g * 0.587f + c.b * 0.114f;
        var v = Color.LerpUnclamped(new Color(grey, grey, grey), c, 1.35f);
        return new Color(Mathf.Clamp01(v.r), Mathf.Clamp01(v.g), Mathf.Clamp01(v.b), 1f);
    }

    // ---- Selection marker ----
    // A pulsing yellow glow round the selected structure's footprint plus a downward arrow hovering over
    // it. Rebuilt only when the SELECTION changes (or the zoom); the pulse/spin is animated in place each
    // frame (AnimateMarker).
    void DrawSelectionMarker()
    {
        for (int i = markerLayer.childCount - 1; i >= 0; i--) Destroy(markerLayer.GetChild(i).gameObject);
        markerGlow = null; markerArrow = null;

        var sel = SurfaceSelection.Selected;
        if (sel == null || SurfaceSelection.Body != body || body?.surface == null) return;

        // Centre the marker on the footprint's middle, so it sits on the building rather than its origin.
        var cells = SurfaceBuildingDatabase.Footprint(sel);
        if (cells.Count == 0) return;

        // THE SELECTED FRAME: the building's exact footprint in gold, over a dark keyline so it holds on
        // pale ground (desert, snow) as well as dark. The glow round it says "this one" from across the
        // map; the frame says precisely which tiles "this one" is, which the transparent art no longer
        // shows by itself. Both edges sit inside the cells, the dark one wider, so it shows as a thin
        // rule just inside the gold.
        // Thinner when the map is zoomed far out: at ~8 px a tile a full-weight frame would bury the very
        // building it frames. This method re-runs on every zoom change, so the weight follows the zoom.
        float cellPx = mapRT.rect.width / Mathf.Max(1, body.surface.width);
        float selPx = Mathf.Clamp(cellPx * 0.1f, 1f, SelectedEdgePx);
        // THE GLOW first, so the crisp frame draws over its brightest band (2026-12-09: it replaced a
        // pulsing CIRCLE, which ignored the building's shape — "I don't like the circle").
        AddSelectionGlow(sel, cells);
        OutlineFootprint(markerLayer, cells, SelectedKeyline, selPx + Mathf.Min(1.5f, selPx));
        OutlineFootprint(markerLayer, cells, SelectedEdge, selPx);

        float sx = 0f, sy = 0f;
        foreach (var c in cells) { sx += c.x + 0.5f; sy += c.y + 0.5f; }
        Vector2 centre = new Vector2(sx / cells.Count, sy / cells.Count);

        int w = body.surface.width, h = body.surface.height;

        int maxY = int.MinValue;
        foreach (var c in cells) maxY = Mathf.Max(maxY, c.y);

        // Arrow hovering above, pivoted at its point so it aims AT the building.
        var arrowGO = UIFactory.NewUI(markerLayer, "SelArrow");
        markerArrow = arrowGO.AddComponent<Image>();
        markerArrow.sprite = SurfaceMarkerArt.Arrow();
        markerArrow.raycastTarget = false;
        markerArrow.color = new Color(1f, 0.95f, 0.4f);
        var art = markerArrow.rectTransform;
        art.anchorMin = art.anchorMax = new Vector2(centre.x / w, (maxY + 1) / (float)h);
        art.pivot = new Vector2(0.5f, 0f);
        art.sizeDelta = new Vector2(22f, 28f);
        art.anchoredPosition = new Vector2(0, 6f);
        markerArrowBaseY = 6f;
    }

    static readonly Color SelectedEdge = new Color(1f, 0.92f, 0.42f, 1f);
    static readonly Color SelectedKeyline = new Color(0f, 0f, 0f, 0.55f);
    const float SelectedEdgePx = 2.5f;

    // ============================================================================================
    // THE SELECTION GLOW (2026-12-09) — the footprint's edges, lit, fading outward
    //
    // A small texture over the footprint's bounding box plus one tile of margin: yellow at the edge of
    // the building's actual cells (whatever polyomino it is), falling off to nothing SelGlowReach tiles
    // outward, with a thin bright rim just inside the edge. Built once per selection — the texture is
    // kept while the same building with the same footprint stays selected, so the zoom-driven rebuilds of
    // the marker reuse it — and pulsed by the RawImage's alpha alone (AnimateMarker), never repainted.
    //
    // Distance is to the nearest cell of the other kind among the 3x3 around a texel, which is exact for
    // a reach under one tile. Bilinear, so the falloff stays smooth at any zoom. At most 256 texels a
    // side (texels per tile shrink for a big drawn farm), so even a forty-tile field is a few hundred KB.
    // ============================================================================================
    const float SelGlowReach = 0.8f;    // tiles the glow fades over, outward from the footprint edge
    const float SelGlowInner = 0.14f;   // tiles of rim inside the edge
    static readonly Color SelGlowColour = new Color(1f, 0.86f, 0.22f, 1f);

    void AddSelectionGlow(PlacedBuilding sel, List<Vector2Int> cells)
    {
        if (body?.surface == null || cells == null || cells.Count == 0) return;
        int w = body.surface.width, h = body.surface.height;

        int minX = int.MaxValue, maxX = int.MinValue, minY = int.MaxValue, maxY = int.MinValue;
        long key = 1469598103934665603L;
        key = KeyMix(key, System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(sel));
        foreach (var c in cells)
        {
            minX = Mathf.Min(minX, c.x); maxX = Mathf.Max(maxX, c.x);
            minY = Mathf.Min(minY, c.y); maxY = Mathf.Max(maxY, c.y);
            key = KeyMix(key, c.x * 73856093L ^ c.y * 19349663L);
        }
        const int pad = 1;
        int bw = maxX - minX + 1 + 2 * pad, bh = maxY - minY + 1 + 2 * pad;

        if (markerGlowTex == null || key != markerGlowKey)
        {
            if (markerGlowTex != null) Destroy(markerGlowTex);
            markerGlowTex = BuildSelectionGlow(cells, minX - pad, minY - pad, bw, bh);
            markerGlowKey = key;
        }

        var go = UIFactory.NewUI(markerLayer, "SelGlow");
        markerGlow = go.AddComponent<RawImage>();
        markerGlow.texture = markerGlowTex;
        markerGlow.raycastTarget = false;
        markerGlow.color = new Color(1f, 1f, 1f, 0.85f);
        var rt = markerGlow.rectTransform;
        rt.anchorMin = new Vector2((minX - pad) / (float)w, (minY - pad) / (float)h);
        rt.anchorMax = new Vector2((minX - pad + bw) / (float)w, (minY - pad + bh) / (float)h);
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
    }

    /// The glow's alpha mask, in the colour SelGlowColour, for a box of bw x bh tiles whose lower-left
    /// tile is (ox, oy).
    static Texture2D BuildSelectionGlow(List<Vector2Int> cells, int ox, int oy, int bw, int bh)
    {
        int sub = Mathf.Clamp(256 / Mathf.Max(bw, bh), 4, 16);
        int tw = bw * sub, th = bh * sub;

        var inside = new bool[bw, bh];
        foreach (var c in cells)
        {
            int ix = c.x - ox, iy = c.y - oy;
            if (ix >= 0 && iy >= 0 && ix < bw && iy < bh) inside[ix, iy] = true;
        }

        byte cr = (byte)(SelGlowColour.r * 255f), cg = (byte)(SelGlowColour.g * 255f), cb = (byte)(SelGlowColour.b * 255f);
        var px = new Color32[tw * th];
        for (int ty = 0; ty < th; ty++)
            for (int tx = 0; tx < tw; tx++)
            {
                float fx = (tx + 0.5f) / sub, fy = (ty + 0.5f) / sub;
                int cx = Mathf.Min(bw - 1, (int)fx), cy = Mathf.Min(bh - 1, (int)fy);
                bool inCell = inside[cx, cy];

                // Distance to the nearest cell of the OTHER kind: the footprint, from outside it; the
                // outside, from within it.
                float best = 99f;
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        if (dx == 0 && dy == 0) continue;
                        int nx = cx + dx, ny = cy + dy;
                        bool nIn = nx >= 0 && ny >= 0 && nx < bw && ny < bh && inside[nx, ny];
                        if (nIn == inCell) continue;
                        float ddx = Mathf.Max(Mathf.Max(nx - fx, 0f), fx - (nx + 1));
                        float ddy = Mathf.Max(Mathf.Max(ny - fy, 0f), fy - (ny + 1));
                        float dist = Mathf.Sqrt(ddx * ddx + ddy * ddy);
                        if (dist < best) best = dist;
                    }

                float a;
                if (inCell) a = best < SelGlowInner ? 1f - best / SelGlowInner : 0f;
                else
                {
                    float k = best < SelGlowReach ? 1f - best / SelGlowReach : 0f;
                    a = k * k;   // bright at the edge, a long soft tail
                }
                px[ty * tw + tx] = new Color32(cr, cg, cb, (byte)(Mathf.Clamp01(a) * 255f));
            }

        var tex = new Texture2D(tw, th, TextureFormat.RGBA32, false)
        { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
        tex.SetPixels32(px);
        tex.Apply();
        return tex;
    }

    // ============================================================================================
    // THE HOVER FRAME — which tile the cursor is on, now that a building no longer fills its tile
    //
    // With the art transparent, the ground under a building is the biome, not a block of colour, so
    // "which tile is that on?" needs an answer the art does not give. Three tiers, loudest last:
    //
    //   ALWAYS     a faint dark line round every standing building's footprint (DrawPieces)
    //   HOVER      a white frame on the tile under the cursor — and, if a building stands there, a
    //              softer one round that building's whole footprint, so you see what a click selects
    //   SELECTED   a gold frame round the selected building (DrawSelectionMarker)
    //
    // Hover is OFF while a structure is in hand or demolition is painting: those draw their own
    // cursor (the ghost with its black edge, the red demolition brush) and a second frame on the
    // same tile would only argue with it.
    //
    // Rebuilt only when what it shows changes — the cell, the building under it, or whether it shows
    // at all — never per frame.
    // ============================================================================================
    static readonly Color HoverCellEdge = new Color(1f, 1f, 1f, 0.8f);
    static readonly Color HoverBuildingEdge = new Color(1f, 1f, 1f, 0.5f);
    const float HoverEdgePx = 1.5f;

    Vector2Int hoverFrameCell = new Vector2Int(-1, -1);
    CelestialBody hoverFrameBody;
    bool hoverFrameDirty = true;
    readonly List<Vector2Int> hoverFrameOne = new List<Vector2Int>(1);

    void DrawHoverFrame()
    {
        if (hoverLayer == null) return;

        bool show = HasHoverCell && !selected.HasValue && !pendingType.HasValue && !BuildDemolition.IsFor(body);
        var cell = show ? hoverCell : new Vector2Int(-1, -1);
        if (!hoverFrameDirty && cell == hoverFrameCell && body == hoverFrameBody) return;

        var building = show ? SurfaceBuildManager.At(body, cell.x, cell.y) : null;
        hoverFrameDirty = false;
        hoverFrameCell = cell;
        hoverFrameBody = body;

        for (int i = hoverLayer.childCount - 1; i >= 0; i--) Destroy(hoverLayer.GetChild(i).gameObject);
        if (!show) return;

        if (building != null)
            OutlineFootprint(hoverLayer, SurfaceBuildingDatabase.Footprint(building), HoverBuildingEdge, HoverEdgePx);
        hoverFrameOne.Clear();
        hoverFrameOne.Add(cell);
        OutlineFootprint(hoverLayer, hoverFrameOne, HoverCellEdge, HoverEdgePx);
    }

    // The pulse and the spin. Runs every frame, touching only transform/colour — never the layout.
    void AnimateMarker()
    {
        if (markerGlow == null && markerArrow == null) return;
        float t = Time.unscaledTime;

        // The glow breathes in alpha only — the texture is never touched.
        // ...and eases in over ~0.18 s after a NEW selection (polish 2026-12-09): it used to pop on at full
        // strength. Keyed on the selection changing, not on the marker being rebuilt, so zooming (which
        // rebuilds the marker) does not restart the fade.
        if (markerGlow != null)
        {
            float easeIn = Mathf.Clamp01((t - markerShownAt) / 0.18f);
            easeIn = easeIn * easeIn * (3f - 2f * easeIn);
            markerGlow.color = new Color(1f, 1f, 1f, easeIn * (0.62f + 0.38f * (0.5f + 0.5f * Mathf.Sin(t * 3.2f))));
        }

        if (markerArrow != null)
        {
            // Squashing X to cos(t) reads as an arrow spinning about its own vertical axis. Actually
            // ROTATING a downward arrow in 2D would just make it point sideways, which is not what a
            // "spinning downward arrow" means.
            float spin = Mathf.Cos(t * 2.4f);
            var rt = markerArrow.rectTransform;
            rt.localScale = new Vector3(Mathf.Max(0.12f, Mathf.Abs(spin)), 1f, 1f);
            rt.anchoredPosition = new Vector2(0, markerArrowBaseY + 3f + Mathf.Sin(t * 2f) * 3f);
        }
    }

    // ---- The ghost ----
    // Snapped to the GRID whenever the cursor is over the map; when it isn't, the piece rides the mouse
    // as a loose ghost so you can see what you're carrying.
    // ---- Redrawn only when what it shows changes ----
    //
    // This ran every frame on the Build tab, and every frame it DESTROYED and RECREATED the whole ghost:
    // a wash quad, an art image and the edge quads for every cell, which for a painted forty-tile farm is
    // a couple of hundred GameObjects created, laid out and thrown away sixty times a second — plus the
    // canvas rebuild that follows each batch. That was the lag you felt the moment a structure was in hand.
    //
    // Now everything the drawing reads goes into one hash, and the layer is only rebuilt when the hash
    // moves. Nothing here animates, so an unchanged hash means an identical picture. The quarter-second
    // refresh catches the inputs that drift without an event: the resource ceiling, the box's blocked
    // cells, a building finishing under the shape.
    long ghostKey;
    bool ghostDrawn;
    float ghostRefreshAt;
    const float LayerRefreshSeconds = 0.25f;

    static long KeyMix(long h, long v) { unchecked { return (h ^ v) * 1099511628211L; } }

    long GhostKey()
    {
        long k = 1469598103934665603L;
        k = KeyMix(k, body != null ? System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(body) : 0);
        k = KeyMix(k, selected.HasValue ? (int)selected.Value : -1);
        k = KeyMix(k, rotation);
        k = KeyMix(k, pendingType.HasValue ? (int)pendingType.Value : -1);
        k = KeyMix(k, pendingCell.x); k = KeyMix(k, pendingCell.y); k = KeyMix(k, pendingRotation);
        k = KeyMix(k, BuildPlacement.IsFor(body) ? BuildPlacement.Version : -1);
        bool hasHover = HasHoverCell;
        k = KeyMix(k, hasHover ? 1 : 0);
        k = KeyMix(k, hoverCell.x); k = KeyMix(k, hoverCell.y);
        k = KeyMix(k, hoverValid ? 1 : 0);
        k = KeyMix(k, drawing ? 1 : 0); k = KeyMix(k, drawCells.Count);
        k = KeyMix(k, drawAnchor.x); k = KeyMix(k, drawAnchor.y);
        k = KeyMix(k, drawWhy == null ? 0 : drawWhy.GetHashCode());
        k = KeyMix(k, paintTool.HasValue ? (int)paintTool.Value : -1);
        k = KeyMix(k, brushSize); k = KeyMix(k, brushShape);
        // The paint method and its two gestures (PlanetViewToolbox.cs): the area box, the stamp stroke.
        k = KeyMix(k, areaFill ? 1 : 0); k = KeyMix(k, areaDragging ? 1 : 0);
        k = KeyMix(k, areaAnchor.x); k = KeyMix(k, areaAnchor.y);
        k = KeyMix(k, stamping ? 1 : 0); k = KeyMix(k, stampAnchor.x); k = KeyMix(k, stampAnchor.y);
        k = KeyMix(k, stampOrigins.Count);
        // Off the grid the piece rides the cursor in screen space, sized from the map's current scale.
        if (!hasHover)
        {
            Vector2 mp = Input.mousePosition;
            k = KeyMix(k, Mathf.RoundToInt(mp.x)); k = KeyMix(k, Mathf.RoundToInt(mp.y));
            if (mapRT != null) { k = KeyMix(k, Mathf.RoundToInt(mapRT.rect.width * 8f)); k = KeyMix(k, Mathf.RoundToInt(mapRT.rect.height * 8f)); }
        }
        return k;
    }

    void DrawGhost()
    {
        long key = GhostKey();
        if (ghostDrawn && key == ghostKey && Time.unscaledTime < ghostRefreshAt) return;

        ClearGhost();
        ghostDrawn = true;
        ghostKey = key;
        ghostRefreshAt = Time.unscaledTime + LayerRefreshSeconds;
        // The toolbox brush (roads / storage) shows its footprint under the cursor (PlanetViewToolbox.cs).
        if (!selected.HasValue && paintTool.HasValue && body?.surface != null && HasHoverCell)
        {
            DrawBrushPreview();
            return;
        }
        if (!selected.HasValue || body?.surface == null) return;

        var info = SurfaceBuildingDatabase.Get(selected.Value);

        // A confirm is up: freeze the ghost on the footprint being asked about. Letting it keep chasing
        // the cursor would show the piece in one place while the panel asks about another.
        if (pendingType.HasValue)
        {
            var pending = SurfaceBuildingDatabase.Footprint(pendingType.Value, pendingCell.x, pendingCell.y, pendingRotation);
            // The ghost wears the building's own ART (2026-10-09) — exactly what will stand there.
            GhostBed(pending);
            AddBuildingArt(ghostLayer, pendingType.Value, pending, GhostArtAlpha);
            OutlineGhost(pending);
            return;
        }

        // The ghost carries the structure's FULL colour — Vivid, exactly as the placed building will be
        // drawn. It used to be a 62%-alpha wash of it, which made every structure look like a different,
        // paler thing while you were choosing where to put it than it did once it landed. You should be
        // deciding with the real colour in front of you.
        //
        // Every ghost is traced with a black border round its outer edge (OutlineGhost) so it reads
        // against bright terrain; the validity tint and the cursor brush are what set it apart from a
        // placed structure.

        // ---- PLACEMENT MODE: the footprint being drawn ----
        //
        // Drawn in the structure's own colour rather than the old red/green pass-fail wash. The wash was
        // the only feedback the release-commits gesture could give, and it had to carry every possible
        // refusal in one bit. Now an illegal tile is simply UNPAINTABLE — the brush refuses it and says
        // why, at the tile (see the refusal label) — so what is on the map is by construction a legal
        // footprint, and colouring it as though it might not be would be a lie.
        if (BuildPlacement.IsFor(body) && BuildPlacement.Tiles > 0)
        {
            var pc = Vivid(info.color);
            // Each painted tile shows the variant it will be built with (BuildingArt.Variant is a hash
            // of the cell, so the ghost and the finished building agree).
            var painted = new List<Vector2Int>(BuildPlacement.Cells);
            GhostBed(painted);
            AddBuildingArt(ghostLayer, selected.Value, painted, GhostArtAlpha);
            OutlineGhost(BuildPlacement.Cells);

            bool box = UsesBox(info);   // Area fill on (PlanetViewToolbox.cs): the shape is a dragged box

            // A BOX may hold cells it cannot be built on — it is a shape, and SetBox deliberately leaves
            // them in (see there). Each such cell is marked red over the art, so the reason Confirm is
            // greyed is visible on the map and not only in the panel.
            if (box)
            {
                var occ = SurfaceBuildManager.Occupied(body);
                var pend = SurfaceBuildQueue.PendingCells(body);
                foreach (var c in BuildPlacement.Cells)
                    if (occ.Contains(c) || pend.Contains(c) || !SurfaceBuildManager.CellBuildable(body, info, c.x, c.y, out _))
                        AddCellQuad(ghostLayer, c.x, c.y, new Color(1f, 0.25f, 0.2f, 0.7f));
            }

            // The brush still rides the cursor, so it is clear the shape is still being drawn: in the
            // structure's colour over ground the next tile could go on, and RED over ground it could not —
            // so "not there" is visible before the click, with the reason in the cursor window.
            if (!box && HasHoverCell && !BuildPlacement.HasCell(hoverCell))
            {
                if (BuildPlacement.Guidance().Contains(hoverCell) && !BuildPlacement.AtResourceCeiling)
                    AddCellQuad(ghostLayer, hoverCell.x, hoverCell.y, new Color(pc.r, pc.g, pc.b, 0.55f));
                else
                    AddCellQuad(ghostLayer, hoverCell.x, hoverCell.y, new Color(1f, 0.25f, 0.2f, 0.6f));
            }
            return;
        }

        // ---- The node chain, which is still a release-commits drag ----
        if (drawing && drawCells.Count > 0)
        {
            if (string.IsNullOrEmpty(drawWhy)) { GhostBed(drawCells); AddBuildingArt(ghostLayer, selected.Value, drawCells, GhostArtAlpha); }
            else foreach (var cell in drawCells) AddCellQuad(ghostLayer, cell.x, cell.y, new Color(1f, 0.25f, 0.2f, 0.85f));
            OutlineGhost(drawCells);
            return;
        }

        // ---- Area fill of a one-tile fixed class (the Storage Facility) — the box being dragged ----
        if (areaDragging && areaType == info.type && PaintsAsBrush(info))
        {
            AreaRect(areaFillCells);
            if (areaFillCells.Count > 0) DrawFillPreview(info, areaFillCells);
            return;
        }

        if (HasHoverCell)
        {
            // Vivid when it fits, red when it doesn't, so validity is obvious before you click.
            Color c = hoverValid ? Vivid(info.color) : new Color(1f, 0.25f, 0.2f, 0.85f);

            // A DRAWN class has no authored footprint worth previewing — a farm's stored 2x3 is not what
            // you are about to build, it is only the fallback for saves older than drawing. Showing it
            // would promise a shape the drag does not produce, so the idle ghost is a single-cell brush:
            // "press here and drag". The drag itself takes over the instant the button goes down.
            // Valid: the building's art. Invalid: a red block, so "not here" is unmistakable.
            // EXCEPT a class whose minimum is bigger than a tile (Fusion Reactor, Geothermal Plant: 2x2):
            // its ghost is the whole minimum footprint, anchored like a fixed structure's (2026-12-09).
            if (IsDrawn(info) && StampSide(info) > 1) DrawStampGhost(info);
            else if (IsDrawn(info))
            {
                var one = new List<Vector2Int> { hoverCell };
                if (hoverValid) { GhostBed(one); AddBuildingArt(ghostLayer, selected.Value, one, GhostArtAlpha); }
                else AddCellQuad(ghostLayer, hoverCell.x, hoverCell.y, c);
                OutlineGhost(one);
            }
            else
            {
                var fp = SurfaceBuildingDatabase.Footprint(selected.Value, hoverCell.x, hoverCell.y, rotation);
                if (hoverValid) { GhostBed(fp); AddBuildingArt(ghostLayer, selected.Value, fp, GhostArtAlpha); }
                else foreach (var cell in fp) AddCellQuad(ghostLayer, cell.x, cell.y, c);
                OutlineGhost(fp);
            }
        }
        else
        {
            // Loose: follow the mouse in screen space.
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(
                    ghostLayer, Input.mousePosition, null, out Vector2 lp)) return;
            float cw = mapRT.rect.width / body.surface.width;
            float ch = mapRT.rect.height / body.surface.height;
            var c = Vivid(info.color);
            foreach (var cell in SurfaceBuildingDatabase.CellsOf(selected.Value, rotation))
            {
                var q = UIFactory.Panel(ghostLayer, "g", c);
                q.raycastTarget = false;
                // Off the grid there is no footprint to trace, so each cell gets its own black rim.
                var rim = q.gameObject.AddComponent<Outline>();
                rim.effectColor = GhostEdge;
                rim.effectDistance = new Vector2(1.5f, -1.5f);
                var qrt = q.rectTransform;
                qrt.anchorMin = qrt.anchorMax = new Vector2(0.5f, 0.5f);
                qrt.pivot = new Vector2(0.5f, 0.5f);
                qrt.sizeDelta = new Vector2(cw - 1f, ch - 1f);
                qrt.anchoredPosition = lp + new Vector2(cell.x * cw, cell.y * ch);
            }
        }
    }

    // ============================================================================================
    // WHAT PLACEMENT MODE PUTS ON THE MAP
    //
    // Three things, and they answer three different questions the player is holding at once:
    //
    //   GUIDANCE GRIDS   "where may the next tile go?" — a translucent wash over every legal neighbour,
    //                    updated as the shape grows. Cells with a building already on them are simply
    //                    absent, which is how the map says "not there" without drawing a refusal.
    //   THE COUNTER      "am I big enough yet?" — n/min over the middle of the shape, red then green.
    //   THE REFUSAL      "why did nothing happen?" — at the tile the player just tried, fading out.
    //
    // The yield numbers used to be a fourth. They belong to the CURSOR rather than to this mode — they
    // are up on the Survey tab too now — so Update owns them; see RefreshYieldIcons.
    //
    // ALL THREE ARE BOUNDED by the drawn shape rather than by the size of the world (the guidance is at
    // most four cells per painted tile) — but they are still rebuilt only when the shape, the mode or the
    // cursor's demolition brush moves, not every frame; see the key at the top of DrawPlacement.
    // ============================================================================================
    // The same rule as the ghost (see GhostKey): rebuilt when its inputs move, not every frame. The two
    // layers are keyed separately because only the HUD animates — the refusal label fades and drifts, so
    // the HUD is redrawn every frame while one is up, and the guidance wash under it (up to four quads per
    // painted tile, or every extension site on the world) is left alone while it does.
    long placementKey, placementHudKey;
    bool placementDrawn, placementHudDrawn;
    float placementRefreshAt;

    /// Empty both placement layers and forget what they showed.
    void ClearPlacementLayers()
    {
        if (placementLayer != null && placementLayer.childCount > 0) ClearLayer(placementLayer);
        if (placementHud != null && placementHud.childCount > 0) ClearLayer(placementHud);
        placementDrawn = placementHudDrawn = false;
    }

    void DrawPlacement()
    {
        if (body?.surface == null) { ClearPlacementLayers(); return; }

        bool demo = BuildDemolition.IsFor(body);
        bool session = BuildPlacement.IsFor(body);

        long k = 1469598103934665603L;
        k = KeyMix(k, System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(body));
        k = KeyMix(k, demo ? BuildDemolition.Version : -1);
        k = KeyMix(k, session ? BuildPlacement.Version : -1);
        // The demolition brush follows the cursor; the placement wash does not.
        if (demo) { k = KeyMix(k, HasHoverCell ? 1 : 0); k = KeyMix(k, hoverCell.x); k = KeyMix(k, hoverCell.y); }
        bool layerStale = !placementDrawn || k != placementKey || Time.unscaledTime >= placementRefreshAt;

        bool refusal = !demo && BuildPlacement.RefusalShowing;
        long hk = KeyMix(k, refusal ? 1 : 0);
        bool hudStale = layerStale || !placementHudDrawn || hk != placementHudKey || refusal;

        if (layerStale)
        {
            ClearLayer(placementLayer);
            placementDrawn = true;
            placementKey = k;
            placementRefreshAt = Time.unscaledTime + LayerRefreshSeconds;
        }
        if (hudStale)
        {
            ClearLayer(placementHud);
            placementHudDrawn = true;
            placementHudKey = hk;
        }
        if (!layerStale && !hudStale) return;

        // Demolition draws on the same layer and is mutually exclusive with placement — you cannot be
        // putting something down and taking something up at the same time.
        if (demo) { if (layerStale) DrawDemolition(); return; }

        // Before the session check: a fixed structure's refused click and a pylon run that laid nothing
        // put their reason up here too (BuildPlacement.Flash), and neither opens a drawing session.
        if (hudStale) DrawRefusal();

        if (!session) return;

        if (layerStale) DrawGuidanceGrids();
        // The floating "2/3" size counter is gone (2026-12-09): the fraction read as noise ("1/1" on almost
        // everything). A shape short of its minimum says so in the banner and the cursor window instead.

        // The yield numbers are NOT drawn from here any more. They belong to the cursor rather than to
        // Placement Mode — they are up on the Survey tab too — so Update owns them, and clearing them on
        // every frame this method took an early return would have reset their signature and rebuilt every
        // label every frame, which is the exact cost the signature exists to avoid.
    }

    void ClearLayer(RectTransform layer)
    {
        if (layer == null) return;
        for (int i = layer.childCount - 1; i >= 0; i--) Destroy(layer.GetChild(i).gameObject);
    }

    /// The translucent "you may build here" wash. Deliberately faint and white rather than the
    /// structure's own colour: it is not a preview of the building, it is a statement about the ground,
    /// and painting it in the building's hue made a half-drawn farm look twice the size it was.
    void DrawGuidanceGrids()
    {
        // ---- Before a tile is drawn: where you could EXTEND something you already have ----
        //
        // In the structure's own colour, not the neutral white the guidance uses, because it is a
        // statement about a specific existing building rather than about the ground: "that farm down
        // there could be bigger". The two must not read as the same highlight — see
        // BuildPlacement.ExpansionSites.
        if (BuildPlacement.Tiles == 0)
        {
            var sites = BuildPlacement.ExpansionSites();
            if (sites.Count > 0)
            {
                var info = BuildPlacement.Info;
                var ec = Vivid(info.color);
                ec.a = 0.30f;
                foreach (var cell in sites) AddCellQuad(placementLayer, cell.x, cell.y, ec);
            }
            return;
        }

        var guide = BuildPlacement.Guidance();
        if (guide.Count == 0) return;

        // Brighter when the shape is still short of its minimum, because that is when the player most
        // needs to be told where the next tile can go; once it is big enough the hint recedes and the
        // building itself is what the eye should be on.
        float a = BuildPlacement.MeetsMinimum ? 0.16f : 0.26f;
        var c = new Color(0.85f, 0.95f, 1.00f, a);

        foreach (var cell in guide) AddCellQuad(placementLayer, cell.x, cell.y, c);
    }

    /// "Need 34 metal!" in red at the tile the player just tried to build on, fading out.
    void DrawRefusal()
    {
        if (!BuildPlacement.RefusalShowing) return;

        var cell = BuildPlacement.RefusalCell;
        float fade = BuildPlacement.RefusalFade;

        var go = UIFactory.NewUI(placementHud, "Refusal");

        // A DARK PLATE behind the words rather than a uGUI Shadow, which TextMeshPro ignores — the old
        // label sat bare on the terrain, red on red ground. Sized to the text and wrapped, because the
        // reasons now carry their numbers ("Mineral Index here 34%, needs 70%") and no longer fit one
        // fixed 190-pixel line.
        var plate = go.AddComponent<Image>();
        plate.color = new Color(0f, 0f, 0f, 0.78f * fade);
        plate.raycastTarget = false;

        string text = $"<b>{BuildPlacement.RefusalText}</b>";
        var label = UIFactory.Text(go.transform, text, 12,
            BuildPlacement.RefusalIsGood ? new Color(0.45f, 1f, 0.55f, fade) : new Color(1f, 0.42f, 0.38f, fade),
            TextAlignmentOptions.Center);
        label.raycastTarget = false;
        label.textWrappingMode = TextWrappingModes.Normal;
        const float MaxRefusalWidth = 280f;
        Vector2 pref = label.GetPreferredValues(text, MaxRefusalWidth, 0f);

        int w = body.surface.width, h = body.surface.height;
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = new Vector2((cell.x + 0.5f) / w, (cell.y + 0.5f) / h);
        rt.pivot = new Vector2(0.5f, 0f);
        rt.sizeDelta = new Vector2(Mathf.Min(pref.x, MaxRefusalWidth) + 12f, pref.y + 6f);
        // Drifts upward as it fades — the standard "this happened just now" motion, and it also lifts the
        // text off the tile so the ground underneath is visible again by the time it matters.
        rt.anchoredPosition = new Vector2(0f, 14f + (1f - fade) * 12f);
        UIFactory.Stretch(label.rectTransform, 6f, 6f, 3f, 3f);
    }

    // ============================================================================================
    // THE TILE YIELDS — a block around the cursor, not a wall over the map
    //
    // Every tile near the pointer shows what the index actually reads there. This is what turns the
    // overlay from a picture into a decision: the bands say "this patch is better than that one", the
    // numbers say by how much.
    //
    // IT USED TO COVER THE WHOLE VIEWPORT, and that was the wrong shape for the job in two ways. It cost
    // hundreds of TMP objects, which is a stall you can watch on a big world at high zoom — the reported
    // lag. And it was unreadable anyway: a screen of two-digit numbers is not a survey, it is noise, and
    // you cannot pick a site out of it. You read numbers about the tile you are pointing at and its
    // immediate neighbours, so that is what is drawn — a block four tiles out in every direction, which
    // is enough to cover any footprint in the game and its surroundings, and about eighty labels at the
    // very most instead of several hundred.
    //
    // THREE THINGS STILL GATE IT:
    //
    //   ONLY WHEN THE TILES ARE BIG ENOUGH. Below about 22 pixels a percentage does not fit in a cell,
    //   so it is simply not drawn — zoom in and the numbers appear.
    //   ONLY GROUND THE OVERLAY LIT. SurfaceIndex.Shown is the same test the index map uses, so a number
    //   appears exactly where there is colour under it and the two can never disagree.
    //   ONLY WHEN SOMETHING MOVED. Keyed on the index, the hovered cell and the zoom, and skipped on the
    //   frames where none of those changed — which, while the mouse is still, is all of them.
    //   SurfaceIndex.Get re-samples the terrain noise field per call, so the loop is not free either.
    //
    // ON SURVEY AS WELL AS BUILD. Surveying a world is the activity that is entirely about reading these
    // figures, and it was the one place they never appeared: you had to pick up a building you did not
    // want in order to read the ground under it.
    // ============================================================================================

    /// Below this many pixels per tile the yield numbers are suppressed — they would not fit.
    /// 22 -> 36 (2026-12-14, Index 2.0): a line is now a symbol plus "×1.15", about four ems wide.
    const float YieldIconMinTilePx = 36f;

    /// How far out from the hovered tile the numbers reach, in tiles. Four gives a 9x9 block: big enough
    /// to hold any footprint in the game with room around it, small enough to read at a glance.
    const int YieldIconRadius = 4;

    RectTransform yieldLayer;
    long yieldSig;
    bool yieldSigSet;

    void ClearYieldIcons()
    {
        // Called every frame the numbers are off (no hover, zoomed too far out), so only touch the layer
        // when there is something on it.
        if (yieldLayer != null && yieldLayer.childCount > 0) ClearLayer(yieldLayer);
        yieldSigSet = false;
    }

    // ============================================================================================
    // EVERY INDEX THAT REACHES A TILE PRINTS ITS OWN NUMBER, STACKED
    //
    // "When Multiple indexes are highlighting the same grid, Stack the index values vertically and keep
    // the index color for the Texts the same as their respective index."
    //
    // This used to print ONE index — YieldIndex, "the last one switched on" — and that is the other
    // half of the reported cross-toggling. Switch Solar on and every lit tile carries a number; switch
    // Mineral on as well and every one of those numbers becomes Mineral's, which on an asteroid with no
    // minerals means they all vanish. The Solar button still says "showing", the Solar wash is still on
    // the map, and the figures the player was reading are gone. That reads as Solar being switched off,
    // and the report says so almost exactly.
    //
    // Every active index now contributes a line, in its own colour, stacked down the cell.
    // ============================================================================================

    /// Which indexes the numbers should be about: the held structure's on Build (that is the one being
    /// scored, and the only one that matters while placing), every active one otherwise.
    void YieldIndexes(List<SurfaceIndexKind> into)
    {
        into.Clear();
        if (body == null) return;

        if (tab == Tab.Build)
        {
            var info = BuildPlacement.IsFor(body) ? BuildPlacement.Info
                     : selected.HasValue ? SurfaceBuildingDatabase.Get(selected.Value) : null;
            if (info != null && info.index != SurfaceIndexKind.None) into.Add(info.index);
            return;
        }

        IndexToggles.Active(body, into);
    }

    readonly List<SurfaceIndexKind> yieldKinds = new List<SurfaceIndexKind>();

    /// The index lines a single cell has to show, in canonical order. Filtered to the ones that are
    /// READABLE — surveyed, finished, and actually reaching this tile.
    ///
    /// The "finished" gate is per index and not per map: a finished Solar may stack beside a Mineral
    /// survey still in its second pass, and the unfinished one simply does not contribute a line rather
    /// than suppressing the whole readout. Printing an exact figure over a map that is still coarse is
    /// the thing that gate exists to prevent, and it is a fact about one index at a time.
    int LinesFor(int x, int y, SurfaceIndexKind[] kinds, float[] vals, float[] ts, int max)
    {
        int n = 0;
        for (int i = 0; i < yieldKinds.Count && n < max; i++)
        {
            var k = yieldKinds[i];
            if (!SurfaceIndex.Unlocked(body, k)) continue;
            if (!Survey.RevealOf(body, k).complete) continue;

            float v = SurfaceIndex.Get(body, k, x, y);
            if (!SurfaceIndex.ShownFor(body, k, v, out float t)) continue;

            kinds[n] = k; vals[n] = v; ts[n] = t; n++;
        }
        return n;
    }

    /// The most lines one cell will print. Past this the stack is taller than the cell and the numbers
    /// overlap the neighbours — six indexes at eleven point is sixty-six pixels of text.
    const int MaxYieldLines = 4;

    void RefreshYieldIcons()
    {
        YieldIndexes(yieldKinds);

        if (body?.surface == null || yieldKinds.Count == 0 || !HasHoverCell)
        { ClearYieldIcons(); return; }

        int w = body.surface.width, h = body.surface.height;
        float tileW = mapRT.rect.width / w, tileH = mapRT.rect.height / h;

        // The size gate scales with the STACK. One number needs a cell 22px tall; four need four times
        // the room, or they are drawn on top of each other and none of them is readable.
        int lines = Mathf.Min(yieldKinds.Count, MaxYieldLines);
        if (Mathf.Min(tileW, tileH) < YieldIconMinTilePx * (0.55f + 0.45f * lines)) { ClearYieldIcons(); return; }

        // The block, clipped to the map. Latitude does not wrap, so the block simply runs out at the
        // poles rather than folding over — there is no tile on the other side of the top row.
        int x0 = hoverCell.x - YieldIconRadius, x1 = hoverCell.x + YieldIconRadius;
        int y0 = Mathf.Max(0, hoverCell.y - YieldIconRadius);
        int y1 = Mathf.Min(h - 1, hoverCell.y + YieldIconRadius);
        if (y1 < y0) { ClearYieldIcons(); return; }

        // Everything the drawn output depends on. THE WHOLE ACTIVE SET, not one kind — keyed on a single
        // index, switching a second one on would not redraw the stack, which is the same class of bug as
        // the one this method is fixing.
        // Hashed rather than spelled out as a string: this is asked every frame the cursor is on the map,
        // and the string it used to build was a fresh allocation each time to answer "nothing moved".
        long sig = 1469598103934665603L;
        foreach (var k in yieldKinds) sig = KeyMix(sig, (int)k);
        sig = KeyMix(sig, System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(body));
        sig = KeyMix(sig, hoverCell.x); sig = KeyMix(sig, hoverCell.y); sig = KeyMix(sig, Mathf.RoundToInt(tileW));
        if (yieldSigSet && sig == yieldSig && yieldLayer != null) return;
        yieldSig = sig;
        yieldSigSet = true;

        if (yieldLayer == null)
        {
            yieldLayer = UIFactory.NewUI(mapRT, "YieldIcons").GetComponent<RectTransform>();
            UIFactory.Stretch(yieldLayer);
            var img = yieldLayer.gameObject.AddComponent<Image>();
            img.color = new Color(0, 0, 0, 0); img.raycastTarget = false;
        }
        ClearLayer(yieldLayer);

        var kinds = new SurfaceIndexKind[MaxYieldLines];
        var vals = new float[MaxYieldLines];
        var ts = new float[MaxYieldLines];

        for (int y = y0; y <= y1; y++)
            for (int gx = x0; gx <= x1; gx++)
            {
                // LONGITUDE WRAPS, so a block straddling the date line carries on round rather than
                // stopping dead — the same rule the map itself draws by. A cube-sphere atlas does not
                // wrap: the block is clipped to the picture (a label is drawn where its cell is drawn,
                // so cells across a face seam, elsewhere in the atlas, are left out).
                int x = gx;
                if (!SurfaceGridUI.Normalise(w, h, ref x, y)) continue;

                int n = LinesFor(x, y, kinds, vals, ts, MaxYieldLines);
                if (n == 0) continue;

                var go = UIFactory.NewUI(yieldLayer, "Y");
                var rt = go.GetComponent<RectTransform>();
                rt.anchorMin = new Vector2(x / (float)w, y / (float)h);
                rt.anchorMax = new Vector2((x + 1) / (float)w, (y + 1) / (float)h);
                rt.offsetMin = Vector2.zero; rt.offsetMax = Vector2.zero;

                // ONE TMP OBJECT PER CELL, not one per line. A 9x9 block of cells with four indexes up
                // is 324 labels if each line is its own object, and the reason this readout was cut down
                // to a block around the cursor in the first place was the cost of the objects. Rich-text
                // colour tags do the same job inside a single label.
                //
                // Canonical order (SurfaceIndex.All), so two cells never list the same pair of indexes
                // in different orders — that would read as noise even though every number is right.
                var text = new System.Text.StringBuilder();
                for (int i = 0; i < n; i++)
                {
                    if (i > 0) text.Append('\n');
                    // 2026-12-14 Index 2.0: the figure is the tile's MULTIPLIER ("×1.15"), coloured by the
                    // outline's scale — white at ×1.00, greener above, yellow -> orange -> red below — rather
                    // than in the index's hue. Which index a line belongs to is the symbol's job now (left of
                    // the number, below); the colour says how good the ground is, the same on every index.
                    float m = Index2.Mult(kinds[i], vals[i]);
                    string hex = Index2.HexOf(m);
                    // SYMBOL LEFT OF THE NUMBER (2026-12-14, outline: "Symbol left of number; multiples
                    // stack vertically"). A stack of bare figures in four hues said "these are different
                    // indexes" but not which; the index's symbol in front of each line says which. An
                    // inline TMP sprite (ResourceIcons.IndexTag, a cached string) in this same label, so
                    // it costs no object at all — this runs for every tile of the block round the cursor.
                    text.Append(ResourceIcons.IndexTag(kinds[i]));
                    text.Append("<color=#").Append(hex).Append("><b>");
                    text.Append(Index2.Format(m));
                    text.Append("</b></color>");
                }

                // LARGER AND HIGHER-CONTRAST (2026-10-10): "it is a bit hard to see the relevant numbers
                // of the tiles". A dark plate inset in the cell, a black TMP outline, and a size that grows
                // with the cell instead of a fixed 10-11pt. (The old uGUI Shadow did nothing at all — mesh
                // effects don't apply to TextMeshPro — so the numbers sat bare on the terrain.)
                var plate = UIFactory.Panel(go.transform, "plate", new Color(0f, 0f, 0f, 0.55f));
                plate.raycastTarget = false;
                float inset = Mathf.Clamp(Mathf.Min(tileW, tileH) * 0.06f, 0.5f, 3f);
                UIFactory.Stretch(plate.rectTransform, inset, inset, inset, inset);

                // Width factor 0.42 -> 0.32 (2026-12-14): each line is now a symbol (about one em) plus
                // up to three digits, so the old size would spill a two-digit line over the cell's sides.
                // 0.32 -> 0.22 the same day (Index 2.0): "×1.15" is five glyphs, not two or three.
                float size = Mathf.Clamp(Mathf.Min(tileW * 0.22f, tileH * 0.78f / n), 9f, 20f);
                var label = UIFactory.Text(go.transform, text.ToString(),
                                           Mathf.RoundToInt(size), Color.white, TextAlignmentOptions.Center);
                label.raycastTarget = false;
                label.lineSpacing = -size * 0.9f;   // tight, so a four-line stack still sits inside its cell
                label.outlineWidth = 0.28f;
                label.outlineColor = new Color32(0, 0, 0, 255);
                label.overflowMode = TextOverflowModes.Overflow;

                UIFactory.Stretch(label.rectTransform);
            }
    }

    // ============================================================================================
    // THE CONFIRM PANEL
    //
    // Anchored under the BOTTOM of the drawn shape, so it belongs to the thing it is asking about. It
    // follows the footprint as the footprint grows, and through zoom and pan, because it is positioned
    // in the map's own normalised space rather than pinned to a screen point the map slides out from
    // under.
    //
    // Confirm goes live only when the shape is genuinely buildable; Cancel is always available, which is
    // the property that makes drawing safe to experiment with.
    // ============================================================================================
    RectTransform placePanel;
    TMP_Text placeText;
    UnityEngine.UI.Button placeAnywayBtn;   // "Build anyway": a drawn shape at 0% output (2026-12-14)

    // ---- The validity check, throttled ----
    //
    // CanConfirm is not a cheap question: it walks the world's buildings, builds two hash sets and
    // re-runs the shape rules. Asking it every frame for a panel whose answer changes only when a tile
    // is painted or the economy ticks is pure waste — and unlike most waste in this file it ALLOCATES,
    // so it would be garbage every frame for as long as a shape sits on the map waiting to be confirmed.
    //
    // Re-asked immediately when the footprint changes (the tile count is the trigger) and otherwise a
    // few times a second, which is fast enough to catch the case that actually matters: another world
    // spending the metal out from under a shape the player is still looking at.
    bool placeOk;
    string placeWhy;
    string placePlan;   // synergies + power route for the drawn shape (SurfaceSynergy.PlacementSummary), throttled with placeOk
    int placeCheckedTiles = -1;
    float placeCheckIn;

    void RefreshPlacePanel()
    {
        bool want = BuildPlacement.IsFor(body) && BuildPlacement.Tiles > 0 && tab == Tab.Build;

        if (!want)
        {
            if (placePanel != null) placePanel.gameObject.SetActive(false);
            placeCheckedTiles = -1;
            return;
        }

        BuildPlacePanel();
        if (!placePanel.gameObject.activeSelf) { placePanel.gameObject.SetActive(true); placeCheckedTiles = -1; }

        var info = BuildPlacement.Info;
        BuildPlacement.Cost(out int m, out int e);
        int tiles = BuildPlacement.Tiles;

        // Keyed on the session's VERSION rather than its tile count, so a box dragged to a different
        // shape of the same area is re-checked at once too.
        placeCheckIn -= Time.unscaledDeltaTime;
        if (BuildPlacement.Version != placeCheckedTiles || placeCheckIn <= 0f)
        {
            placeCheckedTiles = BuildPlacement.Version;
            placeCheckIn = 0.25f;
            placeOk = BuildPlacement.CanConfirm(out placeWhy);
            placePlan = SurfaceSynergy.PlacementSummary(body, BuildPlacement.Info, BuildPlacement.Cells, BuildPlacement.Expanding);
        }
        else
        {
            // Nothing the text says has moved since it was last written — only the map under it can have,
            // so the panel just follows the shape. Composing the text, measuring it with TextMeshPro and
            // refitting the panel every frame was the bulk of this method's cost while a shape sat waiting.
            PositionPlacePanel();
            return;
        }
        bool ok = placeOk;
        string why = placeWhy;

        string hex = ColorUtility.ToHtmlStringRGB(Vivid(info.color));
        float mult = BuildScaling.CostMultiplier(tiles);
        var sb = new System.Text.StringBuilder();

        // An extension names what it is joining and what the merged building will be, because the size
        // and cost above describe only the NEW tiles — the thing that will be standing afterwards is
        // bigger than the shape on screen, and confirming without knowing that is confirming blind.
        var join = BuildPlacement.Expanding;
        if (join != null)
            sb.Append($"<color=#{hex}>•</color> Extend <b>{info.name}</b> — " +
                      $"{join.TileCount} + {tiles} = <b>{join.TileCount + tiles}</b> tiles\n");
        else
            sb.Append($"<color=#{hex}>•</color> <b>{info.name}</b> — {tiles} tile{(tiles == 1 ? "" : "s")}\n");
        sb.Append($"<size=10><color=#9FB4C8>{ResourceIcons.Price(m, e, SpeciesCosts.KindForTiles(tiles))} · " +
                  $"{GameMode.BuildTimeText(info.buildTime * mult * TechEffects.BuildTimeMult)} · " +
                  $"x{BuildScaling.OutputMultiplier(tiles):0.0} output</color></size>");
        string underDrawn = UnderwaterNote(BuildPlacement.Cells, info);
        if (underDrawn != null) sb.Append($"\n<size=10>{underDrawn}</size>");
        string zoneDrawn = RangeNote(BuildPlacement.Cells, info);
        if (zoneDrawn != null) sb.Append($"\n<size=10>{zoneDrawn}</size>");
        if (!string.IsNullOrEmpty(placePlan)) sb.Append($"\n<size=10>{placePlan}</size>");
        // The refusal leads with "Can't build:" so it reads as the reason Confirm is greyed, not as one
        // more figure in the list above it.
        if (!ok) sb.Append($"\n<size=10><color=#{ColorUtility.ToHtmlStringRGB(UITheme.Bad)}><b>Can't build:</b> {why}</color></size>");
        // Non-functional out here (2026-12-14): say that releasing will not build it, and show the button.
        bool dead = ok && DrawnShapeNonFunctional();
        if (placeAnywayBtn != null && placeAnywayBtn.gameObject.activeSelf != dead) placeAnywayBtn.gameObject.SetActive(dead);
        if (dead)
            sb.Append($"\n<size=10><color=#{ColorUtility.ToHtmlStringRGB(UITheme.Bad)}><b>0% output here.</b> " +
                      "Releasing won't build it — press Build anyway to confirm.</color></size>");
        if (ok)
        {
            // Not a refusal — an off-grid consumer is legal, just poor — so amber, and only once the
            // shape is otherwise buildable.
            string pw = SurfaceBuildManager.PowerWarning(body, info, BuildPlacement.Cells);
            if (pw != null) sb.Append($"\n<size=10><color=#{ColorUtility.ToHtmlStringRGB(UITheme.Warn)}>{pw}</color></size>");
        }
        sb.Append($"\n<size=9><color=#7E8B9C>{ControlsHint(info)}</color></size>");
        string composed = sb.ToString();
        if (composed != placeText.text)
        {
            placeText.text = composed;
            FitPanelToText(placePanel, placeText, 228f);
        }

        // Written directly rather than registered with `live`. This runs every frame while a shape is
        // drawn, and LiveSet entries are registered once and ticked — feeding it a new closure per frame
        // would grow the set without bound until the next panel rebuild cleared it.

        PositionPlacePanel();
    }

    /// Under the bottom edge of the footprint's bounding box, clamped inside the viewport.
    void PositionPlacePanel()
    {
        if (placePanel == null || body?.surface == null || BuildPlacement.Tiles == 0) return;

        int minX = int.MaxValue, maxX = int.MinValue, minY = int.MaxValue;
        foreach (var c in BuildPlacement.Cells)
        {
            if (c.x < minX) minX = c.x;
            if (c.x > maxX) maxX = c.x;
            if (c.y < minY) minY = c.y;
        }

        int w = body.surface.width, h = body.surface.height;
        float u = (minX + maxX + 1) * 0.5f / w;      // horizontal centre of the shape
        float v = minY / (float)h;                    // its bottom edge

        Vector2 inMap = new Vector2((u - 0.5f) * mapRT.rect.width, (v - 0.5f) * mapRT.rect.height);
        float halfH = placePanel.sizeDelta.y * 0.5f;
        Vector2 pos = inMap + mapPan + new Vector2(0f, -halfH - 10f);   // just below the shape

        var vp = hostViewport.rect;
        float hw = placePanel.sizeDelta.x * 0.5f;
        pos.x = Mathf.Clamp(pos.x, vp.xMin + hw, vp.xMax - hw);
        pos.y = Mathf.Clamp(pos.y, vp.yMin + halfH, vp.yMax - halfH);

        placePanel.anchorMin = placePanel.anchorMax = new Vector2(0.5f, 0.5f);
        placePanel.pivot = new Vector2(0.5f, 0.5f);
        placePanel.anchoredPosition = pos;
    }

    void BuildPlacePanel()
    {
        if (placePanel != null) { placePanel.SetAsLastSibling(); return; }

        placePanel = UIFactory.NewUI(hostViewport, "ConfirmPlacement").GetComponent<RectTransform>();
        placePanel.sizeDelta = new Vector2(228, 78);
        var bg = placePanel.gameObject.AddComponent<Image>();
        bg.color = new Color(0.05f, 0.09f, 0.14f, 0.97f);
        var outline = placePanel.gameObject.AddComponent<Outline>();
        outline.effectColor = UITheme.Accent;
        outline.effectDistance = new Vector2(1.2f, -1.2f);

        var v = placePanel.gameObject.AddComponent<VerticalLayoutGroup>();
        v.padding = new RectOffset(6, 6, 5, 5); v.spacing = 4;
        v.childControlWidth = true; v.childControlHeight = true;
        v.childForceExpandWidth = true; v.childForceExpandHeight = false;

        placeText = UIFactory.Text(placePanel, "", UITheme.SmallSize, UITheme.Text, TextAlignmentOptions.Left);
        var tle = placeText.gameObject.AddComponent<LayoutElement>();
        tle.minHeight = 44f;
        // Grows with the synergy and power-route lines (placePlan) rather than clipping them.
        placePanel.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        var row = UIFactory.NewUI(placePanel, "Row");
        UIFactory.AddLayout(row, 22);
        var hl = row.AddComponent<HorizontalLayoutGroup>();
        hl.spacing = 4;
        hl.childControlWidth = true; hl.childControlHeight = true;
        hl.childForceExpandWidth = true; hl.childForceExpandHeight = true;

        // No Confirm (2026-12-09): releasing the stroke builds. The panel is the live preview while a stroke
        // is drawn, and what stays up under a shape still short of its minimum; Cancel drops it.
        // The one exception (2026-12-14): a shape that would be non-functional outside the city limits is
        // NOT built on release; "Build anyway" (shown only then, RefreshPlacePanel) is its confirmation.
        placeAnywayBtn = UIFactory.Button(row.transform, "Build anyway", DoConfirmPlacement, 20);
        placeAnywayBtn.gameObject.SetActive(false);
        UIFactory.Button(row.transform, "Cancel", DoCancelPlacement, 20);

        placePanel.SetAsLastSibling();   // above the pane's corner controls, also a child of the viewport
    }

    // ============================================================================================
    // DEMOLITION MODE
    //
    // The same interaction as Placement Mode, run backwards: enter the mode, paint tiles, a panel
    // appears under what you painted, nothing happens until you confirm. Everything below is the drawing
    // and the panel; every rule lives in BuildDemolition and SurfaceBuildManager.DemolishCells.
    //
    // The one thing this adds that placement does not have is the SECOND question, asked when the
    // removal would split a building into pieces that no longer touch. That is the only outcome the
    // player cannot read off the tiles they clicked, so it is the only one worth interrupting for.
    // ============================================================================================

    void EnterDemolition()
    {
        tab = Tab.Build;
        selected = null;              // demolishing and placing are different modes; you cannot be in both
        CancelPlace();
        BuildPlacement.Cancel();
        BuildDemolition.Begin(body);
        lastSig = null;
    }

    void ExitDemolition()
    {
        BuildDemolition.Cancel();
        lastSig = null;
    }

    /// The drag, mirroring PollBuildDraw. Left paints, right erases.
    void PollDemolish()
    {
        if (!BuildDemolition.IsFor(body) || tab != Tab.Build) { demolishing = false; return; }

        // The split question is a modal moment: the panel is asking about exactly the tiles that are
        // selected, and letting the brush keep running underneath it would change the question while it
        // was on screen.
        if (BuildDemolition.AwaitingSplitConfirm) { demolishing = false; return; }

        // RIGHT-CLICK WITH NOTHING SELECTED LEAVES THE MODE (polish 2026-12-09) — the same way out right-click
        // is everywhere else in build mode. With tiles selected a right-press is still the un-select brush.
        if (Input.GetMouseButtonDown(1) && BuildDemolition.Tiles == 0 && !demolishing && !OverFloatingMapControl())
        {
            ExitDemolition();
            SimpleAudio.Instance?.PlayTick();
            return;
        }

        bool paint = Input.GetMouseButton(0);
        bool erase = Input.GetMouseButton(1);
        if (!paint && !erase) { demolishing = false; return; }

        if (!demolishing)
        {
            if (!Input.GetMouseButtonDown(0) && !Input.GetMouseButtonDown(1)) return;
            if (!HasHoverCell) return;
            if (OverFloatingMapControl()) return;
            demolishing = true;
        }

        if (!HasHoverCell) return;
        if (erase) BuildDemolition.Unpaint(hoverCell);
        else BuildDemolition.Paint(hoverCell);
    }

    bool demolishing;

    /// The selection, in demolition red, plus a wash over every OTHER cell of a building it touches — so
    /// "these four tiles" and "the farm those four tiles are part of" are both visible at once. Without
    /// the wash, the extent of what you are cutting into is invisible and the split warning arrives from
    /// nowhere.
    void DrawDemolition()
    {
        if (!BuildDemolition.IsFor(body) || body?.surface == null) return;

        var red = new Color(1.00f, 0.24f, 0.20f, 0.85f);
        var context = new Color(1.00f, 0.55f, 0.35f, 0.20f);

        foreach (var p in BuildDemolition.Affected())
            foreach (var c in SurfaceBuildingDatabase.Footprint(p))
                if (!BuildDemolition.HasCell(c)) AddCellQuad(placementLayer, c.x, c.y, context);

        foreach (var c in BuildDemolition.Cells) AddCellQuad(placementLayer, c.x, c.y, red);

        // The brush, so it is clear the mode is live even over ground with nothing on it.
        if (HasHoverCell && !BuildDemolition.HasCell(hoverCell)
            && (SurfaceBuildManager.At(body, hoverCell.x, hoverCell.y) != null
                || SurfaceBuildQueue.JobAt(body, hoverCell.x, hoverCell.y) != null))
            AddCellQuad(placementLayer, hoverCell.x, hoverCell.y, new Color(1f, 0.4f, 0.3f, 0.45f));
    }

    RectTransform demolishPanel;
    TMP_Text demolishText;
    Button demolishConfirmBtn;

    void RefreshDemolishPanel()
    {
        bool want = BuildDemolition.IsFor(body) && BuildDemolition.Tiles > 0 && tab == Tab.Build;
        if (!want)
        {
            if (demolishPanel != null) demolishPanel.gameObject.SetActive(false);
            return;
        }

        BuildDemolishPanel();
        if (!demolishPanel.gameObject.activeSelf) demolishPanel.gameObject.SetActive(true);

        DemolitionStats(out int m, out int e, out int split, out int extra, out int destroyed);
        int tiles = BuildDemolition.Tiles;
        bool asking = BuildDemolition.AwaitingSplitConfirm;

        // Composed only when a figure it quotes moves — it was a fresh StringBuilder and string every frame
        // the selection sat on the map. Position still follows the map every frame.
        long pk = 1469598103934665603L;
        pk = KeyMix(pk, m); pk = KeyMix(pk, e); pk = KeyMix(pk, split); pk = KeyMix(pk, extra);
        pk = KeyMix(pk, destroyed); pk = KeyMix(pk, tiles); pk = KeyMix(pk, asking ? 1 : 0);
        pk = KeyMix(pk, demoSites); pk = KeyMix(pk, demoSiteM); pk = KeyMix(pk, demoSiteE);
        if (pk == demolishPanelKey && demolishText != null && demolishText.text.Length > 0)
        {
            PositionDemolishPanel();
            return;
        }
        demolishPanelKey = pk;

        var sb = new System.Text.StringBuilder();

        if (asking)
        {
            // THE SECOND QUESTION. Phrased as the consequence rather than as a warning label: the player
            // does not need to be told this is dangerous, they need to be told what they will have
            // afterwards, because "you will have 3 farms instead of 1" is a thing they can decide about.
            sb.Append("<color=#FFBF4D><b>This will split a building.</b></color>\n");
            sb.Append($"<size=10><color=#9FB4C8>{split} structure{(split == 1 ? "" : "s")} will come apart into " +
                      $"{split + extra} separate one{(split + extra == 1 ? "" : "s")}, each with its own " +
                      $"efficiency and its own entry in the list. They will not re-join — buildings only " +
                      $"merge when they are built touching.</color></size>");
        }
        else
        {
            sb.Append($"<color=#FF6659>•</color> Demolish <b>{tiles} tile{(tiles == 1 ? "" : "s")}</b>\n");
            sb.Append($"<size=10><color=#4DFF6E>{ResourceIcons.Refund(m, e)}</color> <color=#9FB4C8>back</color></size>");
            if (demoSites > 0)
                sb.Append($"\n<size=10><color=#9FB4C8>{demoSites} unfinished site{(demoSites == 1 ? "" : "s")}: full refund " +
                          $"({ResourceIcons.Refund(demoSiteM, demoSiteE)}) · built: {SurfaceBuildManager.DemolishRefund * 100f:F0}%</color></size>");
            else
                sb.Append($"\n<size=10><color=#9FB4C8>fully built: {SurfaceBuildManager.DemolishRefund * 100f:F0}% back, rounded up</color></size>");
            if (destroyed > 0)
                sb.Append($"\n<size=10><color=#FFBF4D>{destroyed} structure{(destroyed == 1 ? "" : "s")} " +
                          $"removed completely</color></size>");
            if (split > 0)
                sb.Append($"\n<size=10><color=#FFBF4D>{split} will be split apart — you'll be asked again" +
                          $"</color></size>");
        }

        string composed = sb.ToString();
        if (composed != demolishText.text) demolishText.text = composed;

        if (demolishConfirmLabel == null) demolishConfirmLabel = demolishConfirmBtn.GetComponentInChildren<TMP_Text>();
        if (demolishConfirmLabel != null)
        {
            string cap = asking ? "Split it" : "Confirm";
            if (demolishConfirmLabel.text != cap) demolishConfirmLabel.text = cap;
        }

        PositionDemolishPanel();
    }

    long demolishPanelKey;
    TMP_Text demolishConfirmLabel;   // resolved once; GetComponentInChildren walked the button every frame

    // ---- What the selection would do, cached ----
    //
    // Refund, split and destroy counts each walk every building on the world, and the split count flood-
    // fills each one the selection touches. The panel, the status banner and the cursor readout all
    // quote them, every frame, so the selection was being flood-filled several times a frame for as long
    // as it sat on the map. Recomputed when the selection changes, and a few times a second for the
    // buildings changing under it.
    int demoStatsVersion = -1;
    float demoStatsAt;
    int demoM, demoE, demoSplit, demoExtra, demoDestroyed;
    int demoSiteM, demoSiteE, demoSites;

    void DemolitionStats(out int m, out int e, out int split, out int extra, out int destroyed)
    {
        if (BuildDemolition.Version != demoStatsVersion || Time.unscaledTime >= demoStatsAt)
        {
            demoStatsVersion = BuildDemolition.Version;
            demoStatsAt = Time.unscaledTime + 0.25f;
            BuildDemolition.RefundParts(out int builtM, out int builtE, out demoSiteM, out demoSiteE, out demoSites);
            demoM = builtM + demoSiteM;
            demoE = builtE + demoSiteE;
            BuildDemolition.SplitSummary(out demoSplit, out demoExtra);
            demoDestroyed = BuildDemolition.WouldDestroy();
        }
        m = demoM; e = demoE; split = demoSplit; extra = demoExtra; destroyed = demoDestroyed;
    }

    void PositionDemolishPanel()
    {
        if (demolishPanel == null || body?.surface == null || BuildDemolition.Tiles == 0) return;

        int minX = int.MaxValue, maxX = int.MinValue, minY = int.MaxValue;
        foreach (var c in BuildDemolition.Cells)
        {
            if (c.x < minX) minX = c.x;
            if (c.x > maxX) maxX = c.x;
            if (c.y < minY) minY = c.y;
        }

        int w = body.surface.width, h = body.surface.height;
        float u = (minX + maxX + 1) * 0.5f / w;
        float v = minY / (float)h;

        Vector2 inMap = new Vector2((u - 0.5f) * mapRT.rect.width, (v - 0.5f) * mapRT.rect.height);
        float halfH = demolishPanel.sizeDelta.y * 0.5f;
        Vector2 pos = inMap + mapPan + new Vector2(0f, -halfH - 10f);

        var vp = hostViewport.rect;
        float hw = demolishPanel.sizeDelta.x * 0.5f;
        pos.x = Mathf.Clamp(pos.x, vp.xMin + hw, vp.xMax - hw);
        pos.y = Mathf.Clamp(pos.y, vp.yMin + halfH, vp.yMax - halfH);

        demolishPanel.anchorMin = demolishPanel.anchorMax = new Vector2(0.5f, 0.5f);
        demolishPanel.pivot = new Vector2(0.5f, 0.5f);
        demolishPanel.anchoredPosition = pos;
    }

    void BuildDemolishPanel()
    {
        if (demolishPanel != null) { demolishPanel.SetAsLastSibling(); return; }

        demolishPanel = UIFactory.NewUI(hostViewport, "ConfirmDemolish").GetComponent<RectTransform>();
        demolishPanel.sizeDelta = new Vector2(240, 92);
        var bg = demolishPanel.gameObject.AddComponent<Image>();
        bg.color = new Color(0.12f, 0.05f, 0.05f, 0.97f);
        var outline = demolishPanel.gameObject.AddComponent<Outline>();
        outline.effectColor = UITheme.Bad;
        outline.effectDistance = new Vector2(1.2f, -1.2f);

        var v = demolishPanel.gameObject.AddComponent<VerticalLayoutGroup>();
        v.padding = new RectOffset(6, 6, 5, 5); v.spacing = 4;
        v.childControlWidth = true; v.childControlHeight = true;
        v.childForceExpandWidth = true; v.childForceExpandHeight = false;

        demolishText = UIFactory.Text(demolishPanel, "", UITheme.SmallSize, UITheme.Text, TextAlignmentOptions.Left);
        var tle = demolishText.gameObject.AddComponent<LayoutElement>();
        tle.minHeight = 58f;
        // Grows with the refund breakdown line rather than clipping it.
        demolishPanel.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        var row = UIFactory.NewUI(demolishPanel, "Row");
        UIFactory.AddLayout(row, 22);
        var hl = row.AddComponent<HorizontalLayoutGroup>();
        hl.spacing = 4;
        hl.childControlWidth = true; hl.childControlHeight = true;
        hl.childForceExpandWidth = true; hl.childForceExpandHeight = true;

        demolishConfirmBtn = UIFactory.Button(row.transform, "Confirm", DoConfirmDemolition, 20);
        UIFactory.Button(row.transform, "Cancel", DoCancelDemolition, 20);

        demolishPanel.SetAsLastSibling();
    }

    void DoConfirmDemolition()
    {
        // Confirm returns false BOTH when it merely raised the split question and when it genuinely
        // failed, which is why the state is asked rather than the return value: the two need different
        // sounds and only one of them is a refusal.
        bool asking = BuildDemolition.AwaitingSplitConfirm;
        bool done = BuildDemolition.Confirm(out string why);

        if (done)
        {
            lastSig = null;
            SimpleAudio.Instance?.PlayComplete();
            return;
        }

        if (BuildDemolition.AwaitingSplitConfirm && !asking)
        {
            SimpleAudio.Instance?.PlayTick();   // the question, not a refusal
            return;
        }

        SimpleAudio.Instance?.PlayTick();
        if (!string.IsNullOrEmpty(why))
            NotificationManager.Instance?.Push("Can't demolish that", why, null, NotifKind.Danger);
    }

    /// Cancel backs out ONE step: out of the split question first, and only then out of the mode.
    ///
    /// The same one-step-at-a-time rule Escape follows during placement, and for the same reason —
    /// answering "no, not like that" to the split question should not also throw away the selection the
    /// player spent a drag making.
    void DoCancelDemolition()
    {
        if (BuildDemolition.AwaitingSplitConfirm)
        {
            BuildDemolition.CancelSplitConfirm();
            SimpleAudio.Instance?.PlayTick();
            return;
        }
        ExitDemolition();
        SimpleAudio.Instance?.PlayTick();
    }

    void DoConfirmPlacement()
    {
        if (BuildPlacement.Confirm(out string why))
        {
            // The queue gained a row and the map a ghost: QueueSig picks both up next frame, without a
            // rebuild of the whole side panel.
            SimpleAudio.Instance?.PlayComplete();
            RecordUndo(BuildPlacement.LastJob, true);   // Ctrl+Z takes the stroke back (PlanetViewToolbox.cs)
            // The structure stays held, so laying down a row of habitats is one pick and several draws
            // rather than a trip back to the tray between each. Esc or Cancel puts it down.
            if (selected.HasValue) BuildPlacement.Begin(body, selected.Value);
        }
        else
        {
            SimpleAudio.Instance?.PlayTick();
            if (!string.IsNullOrEmpty(why))
                NotificationManager.Instance?.Push("Can't build that yet", why, null, NotifKind.Danger);
        }
    }

    /// Cancel clears the drawing and leaves Placement Mode entirely — the structure is put down too.
    ///
    /// Clearing the shape but staying armed would leave the player in a mode with no visible state and
    /// no obvious way out, which is the thing a Cancel button is supposed to prevent.
    void DoCancelPlacement()
    {
        BuildPlacement.Cancel();
        selected = null;
        lastSig = null;
        ClearGhost();
        SimpleAudio.Instance?.PlayTick();
    }

    void ClearGhost()
    {
        // Whoever clears the layer from outside DrawGhost has changed what it should show; the next
        // DrawGhost must draw rather than trust its key.
        ghostDrawn = false;
        if (ghostLayer.childCount == 0) return;
        for (int i = ghostLayer.childCount - 1; i >= 0; i--) Destroy(ghostLayer.GetChild(i).gameObject);
    }

    static readonly Color GhostEdge = new Color(0f, 0f, 0f, 0.95f);
    /// Ghost art is nearly solid — the real building, a touch see-through so it reads as not built yet.
    const float GhostArtAlpha = 0.88f;
    const float GhostEdgePx = 2f;

    /// A pale wash under a VALID ghost's art (2026-10-10). The art is transparent now, so a ghost of a
    /// pylon or a turbine covers a sliver of its tile and the rest is plain ground; the wash fills each
    /// tile it will take, so the footprint is unmistakable before you commit to it. White and faint,
    /// deliberately not green: an illegal tile is a solid red block, and a green "yes" beside it would
    /// turn the two into a traffic light the eye compares instead of reading the building.
    static readonly Color GhostWash = new Color(1f, 1f, 1f, 0.2f);

    void GhostBed(IEnumerable<Vector2Int> cells)
    {
        foreach (var c in cells) AddCellQuad(ghostLayer, c.x, c.y, GhostWash);
    }
    readonly HashSet<Vector2Int> ghostCells = new HashSet<Vector2Int>();

    /// A BLACK BORDER round the ghost's outer edge (2026-10-09), so the structure riding the cursor
    /// reads against any terrain — a bright farm over bright grassland used to vanish. Only the
    /// perimeter: a side is edged where the neighbouring cell is not part of the footprint.
    void OutlineGhost(IEnumerable<Vector2Int> cells)
    {
        if (body?.surface == null) return;
        ghostCells.Clear();
        foreach (var c in cells) ghostCells.Add(c);
        int w = body.surface.width, h = body.surface.height;
        foreach (var c in ghostCells)
        {
            Vector2 a0 = new Vector2(c.x / (float)w, c.y / (float)h);
            Vector2 a1 = new Vector2((c.x + 1) / (float)w, (c.y + 1) / (float)h);
            if (!ghostCells.Contains(new Vector2Int(c.x, c.y + 1)))   // top
                Edge(new Vector2(a0.x, a1.y), a1, new Vector2(0f, -GhostEdgePx), Vector2.zero);
            if (!ghostCells.Contains(new Vector2Int(c.x, c.y - 1)))   // bottom
                Edge(a0, new Vector2(a1.x, a0.y), Vector2.zero, new Vector2(0f, GhostEdgePx));
            if (!ghostCells.Contains(new Vector2Int(c.x - 1, c.y)))   // left
                Edge(a0, new Vector2(a0.x, a1.y), Vector2.zero, new Vector2(GhostEdgePx, 0f));
            if (!ghostCells.Contains(new Vector2Int(c.x + 1, c.y)))   // right
                Edge(new Vector2(a1.x, a0.y), a1, new Vector2(-GhostEdgePx, 0f), Vector2.zero);
        }

        void Edge(Vector2 aMin, Vector2 aMax, Vector2 oMin, Vector2 oMax)
        {
            var e = UIFactory.Panel(ghostLayer, "edge", GhostEdge);
            e.raycastTarget = false;
            var rt = e.rectTransform;
            rt.anchorMin = aMin; rt.anchorMax = aMax;
            rt.offsetMin = oMin; rt.offsetMax = oMax;
        }
    }

    // ---- Underwater structures (the aquatic species, 2026-10-11) ----

    /// The sea-blue wash on a structure's art where it stands on water. Subtle on purpose: the art and
    /// the owner's livery still read through it.
    static readonly Color UnderwaterTint = new Color(0.70f, 0.90f, 1.00f);
    const string UnderwaterHex = "5FD3E0";

    /// "Underwater · Aquarii can build on water", when any of these cells is water and this class may
    /// stand there for this world's builder; null otherwise.
    string UnderwaterNote(IEnumerable<Vector2Int> cells, SurfaceBuildingInfo info)
    {
        if (body == null || cells == null || info == null) return null;
        string note = SurfaceBuildManager.WaterBuildNote(body, info);
        if (note == null) return null;
        int wet = 0, all = 0;
        foreach (var c in cells)
        {
            all++;
            if (SurfaceBuildManager.IsWaterCell(body, c.x, c.y)) wet++;
        }
        if (wet == 0) return null;
        string where = wet == all ? "Underwater" : $"{wet} of {all} tiles underwater";
        return $"<color=#{UnderwaterHex}>{where} \u00b7 {note}</color>";
    }

    /// The placement hover's city-limits words: past the limits (2026-12-14, CapitalRange.OutsideNote)
    /// "Outside the city limits and the power grid (2 tiles out): output 50% ..." in amber, or in red with
    /// "NON-FUNCTIONAL" at 0% (which also makes the placement ask for a confirmation — see
    /// ConfirmNonFunctional); was the soft band's note (2026-12-08). And — for anything that draws power — the
    /// transmission loss it would pay here, "Transmission loss +18% power upkeep here" (2026-12-09): the
    /// same multiplier PowerGrid.DrawOf charges once it stands (CapitalRange.TransmissionLossAt).
    string RangeNote(IEnumerable<Vector2Int> cells, SurfaceBuildingInfo info)
    {
        if (body == null || cells == null || info == null) return null;
        string softNote = null;
        string outside = CapitalRange.OutsideNote(body, info, cells, out bool dead);
        if (outside != null)
            softNote = $"<color=#{ColorUtility.ToHtmlStringRGB(dead ? UITheme.Bad : UITheme.Warn)}>{outside}</color>";
        string lossNote = null;
        if (info.powerDraw > 0f)
        {
            float tl = CapitalRange.TransmissionLossAt(body, cells);
            if (tl >= 0.005f)
            {
                string lossHex = tl >= 0.25f ? ColorUtility.ToHtmlStringRGB(UITheme.Warn) : "8FB8FF";
                lossNote = $"<color=#{lossHex}>Transmission loss +{tl * 100f:0}% power upkeep here</color>";
            }
        }
        if (softNote == null) return lossNote;
        return lossNote == null ? softNote : softNote + "\n" + lossNote;
    }

    /// A structure's footprint, drawn with its pixel art: one RawImage per cell showing that cell's slice
    /// of the art (BuildingArt.CellArt), anchored exactly as AddCellQuad anchors a flat quad.
    ///
    /// The art's accents are painted in the world owner's colour (BuildingArt.Livery) — on an unclaimed
    /// world, the art's own. `collect`, if given, receives every image made, for a caller that animates
    /// them afterwards (the construction ghosts).
    void AddBuildingArt(RectTransform layer, SurfaceBuildingType t, ICollection<Vector2Int> cells, float alpha,
                        List<Graphic> collect = null)
    {
        if (body?.surface == null || cells == null) return;
        int w = body.surface.width, h = body.surface.height;
        var tint = new Color(1f, 1f, 1f, alpha);
        Color? livery = body.owner != null ? body.owner.color : (Color?)null;
        // A rectangle's slice and a painted cell's merge mask depend on its neighbours; hand the art a set
        // once rather than searching a list per cell.
        var info = SurfaceBuildingDatabase.Get(t);
        if (info != null && (info.drawMode == BuildDrawMode.Rectangle || BuildingArt.IsPainted(t)) && !(cells is HashSet<Vector2Int>))
            cells = new HashSet<Vector2Int>(cells);
        // Drawn in the architecture of the species that owns the world (BuildingArtSpecies, 2026-12-09).
        int species = BuildingArt.SpeciesOf(body);
        // UNDERWATER, a structure an aquatic species built on the sea reads as submerged: its cells are
        // washed a cool sea-blue (UnderwaterTint) so the map shows at a glance what stands in the water.
        var wetTint = new Color(UnderwaterTint.r, UnderwaterTint.g, UnderwaterTint.b, alpha);
        // PAINTED classes merge with their neighbours of the same type — across separate pieces too, so two
        // farms painted side by side read as one field (BuildingArt.StyledCellArt). Storage Facilities, as
        // before, join into one warehouse. The test is over STANDING buildings (pieceCellType, refreshed by
        // DrawPieces; PieceSig hashes the neighbours, so a piece redraws when one appears beside it),
        // wrapped east-west so a block straddling longitude 0 still reads as one. On a cube-sphere the art
        // asks for the TRUE neighbour across a face seam (StyledCellArt with the map's height).
        System.Func<Vector2Int, bool> joins = null;
        if (t == SurfaceBuildingType.StorageFacility)
        {
            var store = StorageCells();
            joins = c => store.Contains(SurfaceGridUI.Normalise(w, h, c));
        }
        else if (BuildingArt.IsPainted(t))
        {
            int want = (int)t;
            joins = c => pieceCellType.TryGetValue(SurfaceGridUI.Normalise(w, h, c), out int there) && there == want;
        }
        foreach (var cell in cells)
        {
            var tex = BuildingArt.StyledCellArt(t, cells, cell, out Rect uv, livery, species, joins, w, h);
            var img = UIFactory.NewUI(layer, "a").AddComponent<RawImage>();
            collect?.Add(img);
            img.texture = tex;
            img.uvRect = uv;
            img.color = SurfaceBuildManager.IsWaterCell(body, cell.x, cell.y) ? wetTint : tint;
            img.raycastTarget = false;
            var rt = img.rectTransform;
            rt.anchorMin = new Vector2(cell.x / (float)w, cell.y / (float)h);
            rt.anchorMax = new Vector2((cell.x + 1) / (float)w, (cell.y + 1) / (float)h);
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }
    }

    // Every Storage Facility cell standing on this world (not queued ones), for the joined art.
    // Rebuilt at most once a frame (and at the start of every DrawPieces, see there): a redraw draws every facility, and walking the building list for
    // each one would be quadratic in a big storage yard.
    HashSet<Vector2Int> storeCells = new HashSet<Vector2Int>();
    int storeCellsFrame = -1;
    CelestialBody storeCellsBody;
    HashSet<Vector2Int> StorageCells()
    {
        if (storeCellsFrame == Time.frameCount && storeCellsBody == body) return storeCells;
        storeCellsFrame = Time.frameCount; storeCellsBody = body;
        storeCells.Clear();
        foreach (var p in SurfaceBuildManager.On(body))
            if (p != null && p.Type == SurfaceBuildingType.StorageFacility)
                foreach (var c in SurfaceBuildingDatabase.Footprint(p)) storeCells.Add(c);
        return storeCells;
    }

    // Grid cell -> a quad anchored in the map's normalized space, so it scales with the window.
    /// Returns the quad it made, so a caller that wants to keep animating it (the construction ghosts,
    /// which breathe) can hold onto it instead of hunting it back out of the layer's children.
    Image AddCellQuad(RectTransform layer, int x, int y, Color c)
    {
        if (body?.surface == null) return null;
        int w = body.surface.width, h = body.surface.height;
        var q = UIFactory.Panel(layer, "c", c);
        q.raycastTarget = false;
        var rt = q.rectTransform;
        rt.anchorMin = new Vector2(x / (float)w, y / (float)h);
        rt.anchorMax = new Vector2((x + 1) / (float)w, (y + 1) / (float)h);
        rt.offsetMin = new Vector2(0.5f, 0.5f);
        rt.offsetMax = new Vector2(-0.5f, -0.5f);
        return q;
    }

    // ---- Hover ----
    /// Screen point -> grid cell. Public so the click probe shares exactly this mapping.
    public bool ScreenToCell(Vector2 screenPos, Camera cam, out int x, out int y)
        => ScreenToCellIn(mapRT, body, screenPos, cam, out x, out y);

    // Map a screen point over ANY surface RawImage (the host map OR a moon map) to a cell in that body's
    // surface. The texture always fills its rect (uv 0..1), so normalising the local point against the
    // rect's own bounds yields the cell directly, at any zoom/pan.
    bool ScreenToCellIn(RectTransform mapRect, CelestialBody b, Vector2 screenPos, Camera cam, out int x, out int y)
    {
        x = y = -1;
        if (b?.surface == null || mapRect == null) return false;
        if (!InsidePorthole(mapRect, screenPos, cam)) return false;   // the cropped-off margin is not map
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(mapRect, screenPos, cam, out Vector2 lp)) return false;

        // The local point is relative to the rect's pivot; normalize against the rect's own bounds.
        var r = mapRect.rect;
        float u = (lp.x - r.xMin) / r.width;
        float v = (lp.y - r.yMin) / r.height;

        // Longitude WRAPS for the host map once the wrap mirrors are up.
        //
        // Without this, clicking on a mirror resolves to a u outside 0..1 and gets rejected — so exactly
        // the half of the screen showing mirrored world would be dead to clicks, hover and building,
        // while still scrolling and looking perfectly normal. At a half-width pan that is half the
        // viewport. Wrapping u maps a point on a mirror back onto the cell it is a copy of, which is the
        // whole reason the mirror looks like that cell.
        // Moon panes wrap too. Their map is centre-anchored inside its frame, which is its parent, so the
        // same "is the map at least as wide as what shows it" test applies — and without this a moon
        // would grow the identical dead zone the host map just had fixed.
        bool wrapU;
        if (mapRect == mapRT) wrapU = WrapEnabled;
        else
        {
            var frameRT = mapRect.parent as RectTransform;
            wrapU = frameRT != null && PaneWrapEnabled(frameRT.rect, mapRect.sizeDelta) && !SphereGrid.IsCube(b.surface);
        }

        if (wrapU) u = Mathf.Repeat(u, 1f);
        else if (u < 0f || u > 1f) return false;

        if (v < 0f || v > 1f) return false;

        x = Mathf.Clamp(Mathf.FloorToInt(u * b.surface.width), 0, b.surface.width - 1);
        y = Mathf.Clamp(Mathf.FloorToInt(v * b.surface.height), 0, b.surface.height - 1);
        return true;
    }

    // Scroll over a pane to zoom ITS map, pinned at the cursor — the frame itself never moves or resizes.
    // Proportional, so one notch feels the same at every scale, and only over a pane, so scrolling the
    // side panel still scrolls the side panel.
    void PollPaneZoom()
    {
        float scroll = Input.GetAxis("Mouse ScrollWheel");
        if (Mathf.Approximately(scroll, 0f)) return;
        // A scrollable menu dragged OVER the map owns the wheel — let it scroll, don't also zoom the map.
        if (UIScroll.PointerOverScroller() || OverMapChrome(Input.mousePosition)) return;
        var b = PaneAt(Input.mousePosition);
        if (b == null) return;
        Activate(b);
        // One wheel notch = one press of + or -. Unity's ScrollWheel axis is ~0.1 per notch, hence the
        // 10x before raising ZoomStep to it: pow(1.5, 0.1*10) = 1.5.
        ZoomPane(b, Mathf.Pow(ZoomStep, scroll * 10f), Input.mousePosition);
    }

    // ---- Grab a map and drag it ----
    //
    // LEFT drag is the pan, because that's what "grab the map" means everywhere else. On the planet it
    // only conflicts with left-click-to-select for as long as it takes to move DragThreshold pixels:
    // under that it's still a click; over it, `panDragged` latches and OnGridClick ignores the release.
    //
    // Left-drag is off on the planet while a piece is held or in Demolition Mode — there a left press is
    // the brush. Middle drag pans in every case. Right drag never pans: right-click leaves placement.
    // Moon panes are viewers, so a left drag always pans them.
    //
    // Measured in the FRAME's local units rather than raw screen pixels, so the map tracks the cursor
    // exactly whatever the canvas scale.
    Vector2 panGrabScreen;
    Vector2 panGrabLocal;
    Vector2 panGrabCentre;
    CelestialBody panPane;
    bool panning;

    void PollPanePan()
    {
        // Cleared on ANY press, not just one that starts a pan, or one drag would latch it true and
        // silently swallow every click from then on.
        if (Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(2)) panDragged = false;

        if (!panning && (Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(2)))
        {
            Vector2 p = Input.mousePosition;
            var b = PaneAt(p);
            // The tab strip, the corner controls, the index bar, the building card and the confirm panels
            // all float over the panes; pressing one of them and twitching must not drag the map.
            if (b != null && !OverMapChrome(p))
            {
                Activate(b);
                bool leftPans = b != body || (!selected.HasValue && !BuildDemolition.IsFor(body) && !paintTool.HasValue);
                var frame = FrameOf(b);
                if (((leftPans && Input.GetMouseButtonDown(0)) || Input.GetMouseButtonDown(2)) && frame != null
                    && RectTransformUtility.ScreenPointToLocalPointInRectangle(frame, p, null, out panGrabLocal))
                {
                    panning = true;
                    panPane = b;
                    panGrabScreen = p;
                    panGrabCentre = ViewOf(b).centre;
                }
            }
        }

        if (!panning) return;
        if ((!Input.GetMouseButton(0) && !Input.GetMouseButton(2)) || !PaneShown(panPane))
        {
            panning = false; panPane = null;
            return;
        }

        var f = FrameOf(panPane);
        var content = ContentOf(panPane);
        if (f == null || content == null) { panning = false; panPane = null; return; }
        if (!panDragged && ((Vector2)Input.mousePosition - panGrabScreen).sqrMagnitude < DragThreshold * DragThreshold) return;
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(f, Input.mousePosition, null, out Vector2 now)) return;

        panDragged = true;
        Vector2 size = content.sizeDelta;
        if (size.x < 1f || size.y < 1f) return;
        Vector2 delta = now - panGrabLocal;
        ViewOf(panPane).centre = panGrabCentre - new Vector2(delta.x / size.x, delta.y / size.y);
        ApplyView(panPane);
    }

    /// Pixels of movement before a press stops being a click and becomes a drag.
    const float DragThreshold = 5f;

    bool panDragged;

    // ============================================================================================
    // DRAWING A BUILDING
    //
    // Most structures are no longer a fixed tetromino you stamp down — you press on the grid and DRAW the
    // footprint, and everything about the building scales with how much you drew (BuildScaling). What a
    // drag means depends on the class, and BuildShapeRules owns all four answers:
    //
    //   Free        paint. Every cell the cursor crosses joins the footprint. This is the farm you extend
    //               by four tiles because the colony is hungry.
    //   Square      the anchor is one corner and the square grows toward the cursor: 2x2, 3x3, 4x4.
    //   Rectangle   same, but any filled box at least 2 wide in both directions.
    //   NodeChain   lay a RUN of power pylons toward the cursor, auto-spaced to stay on one grid.
    //   Fixed       no drag at all. Falls through to the old click-and-confirm path below.
    //
    // WHY A DRAG AND NOT A SEQUENCE OF CLICKS. The whole appeal of the mechanic is gestural — you sweep
    // out a farm the size you want and let go. Clicking tile by tile would make a ten-tile building ten
    // decisions instead of one, and would make the power-pole chain (the control this is modelled on)
    // pointless, since its entire purpose is covering distance in a single motion.
    //
    // Left-drag is free to mean this because PollPanePan turns left-panning OFF while a piece is held
    // (`leftPans`), so there is no gesture conflict to resolve.
    // ============================================================================================

    bool drawing;
    Vector2Int drawAnchor = new Vector2Int(-1, -1);

    /// The footprint currently proposed by the drag. Ordered, because for a Free paint the FIRST cell is
    /// the origin the building will remember (PlacedBuilding.SetDrawnShape).
    readonly List<Vector2Int> drawCells = new List<Vector2Int>();

    /// Set membership for the Free paint, so re-crossing a tile doesn't add it twice.
    readonly HashSet<Vector2Int> drawSet = new HashSet<Vector2Int>();

    /// Why the current drag would be refused, or null. Shown live so the player knows before releasing.
    string drawWhy;

    /// Does this class use the drag at all?
    static bool IsDrawn(SurfaceBuildingInfo info)
        => info != null && info.drawMode != BuildDrawMode.Fixed;

    /// Does this class go through Placement Mode (BuildPlacement)?
    ///
    /// Everything drawn except the node chain. A chain lays a RUN of independent one-tile pylons rather
    /// than one footprint, so a session that tracks a single connected shape has nothing to hold for it;
    /// it keeps the immediate drag below. Fixed classes have no shape to draw at all.
    static bool UsesPlacementSession(SurfaceBuildingInfo info)
        => info != null && info.drawMode != BuildDrawMode.Fixed && info.drawMode != BuildDrawMode.NodeChain;

    /// The shortest side a square building may have, from its tile minimum.
    static int MinSideFor(SurfaceBuildingInfo info) => BuildPlacement.MinSide(info);

    void PollBuildDraw()
    {
        // A Fixed class's confirm dialog is up, or nothing is held: no drag. Any in-flight one is
        // abandoned rather than left latched, or the next press would resume a gesture the player has
        // forgotten about.
        if (tab != Tab.Build || !selected.HasValue || pendingType.HasValue) { EndDraw(); return; }

        var info = SurfaceBuildingDatabase.Get(selected.Value);
        if (!IsDrawn(info))
        {
            EndDraw();
            // A one-tile fixed class (the Storage Facility) is PAINTED: every cell the drag crosses gets
            // its own structure, queued at once (PollFixedPaint). Larger fixed classes are one click each.
            if (PaintsAsBrush(info)) PollFixedPaint(info);
            else fixedPainting = false;
            return;
        }
        fixedPainting = false;

        if (info.drawMode == BuildDrawMode.NodeChain) { PollNodeChainDrag(info); return; }

        // The session should already be open — picking the card opens it — but a tab change or a world
        // change can leave the two out of step, and a brush with no session behind it would paint into
        // nothing.
        if (!BuildPlacement.IsFor(body)) BuildPlacement.Begin(body, selected.Value);

        // PAINT METHOD (2026-12-09): click-drag painting is the default for every class; the toolbox's
        // Area fill toggle (B) makes the drag a box instead (PlanetViewToolbox.cs). A 2x2-minimum class
        // (Square / Rectangle) paints by STAMPING its minimum footprint, since single tiles of it are
        // not a legal shape.
        if (StampsFootprint(info)) { PollStampPaint(info); return; }
        bool box = UsesBox(info);

        // ---- Begin ----
        if (!drawing)
        {
            if (!Input.GetMouseButtonDown(0)) return;
            if (!HasHoverCell) return;                   // not over the host map
            if (OverFloatingMapControl()) return;        // the pane controls / Confirm panel float over the map

            drawing = true;
            drawAnchor = hoverCell;
            // A press on a tile that will not take paint gets a sound as well as the label Paint puts up,
            // so a refused click never passes in silence. Only on the PRESS: dragging along a coastline
            // must not chatter once per wet tile.
            if (!box && !BuildPlacement.HasCell(hoverCell) && !BuildPlacement.CanPaint(hoverCell, out _))
                SimpleAudio.Instance?.PlayTick();
            Brush(info, box);
            return;
        }

        // ---- Continue ----
        if (Input.GetMouseButton(0)) { Brush(info, box); return; }

        // ---- Release ----
        //
        // RELEASE BUILDS (2026-12-09, "remove the Confirmation when painting buildings"). Letting go of
        // the button commits what was painted — the job is queued and paid exactly as Confirm used to —
        // and the structure stays held for the next stroke. Every placement rule still applies
        // (BuildPlacement.CanConfirm); a stroke that cannot be built says why at the tile and is cleared.
        // The one exception is a shape still SHORT of its class minimum: it stays on the map so the next
        // stroke can add to it, and builds on the release that completes it.
        drawing = false;
        CommitPaintedShape();
    }

    /// Commit the painted footprint the moment the stroke ends — the no-confirm placement.
    void CommitPaintedShape()
    {
        if (!BuildPlacement.IsFor(body) || BuildPlacement.Tiles == 0) return;
        var at = BuildPlacement.Cells[BuildPlacement.Cells.Count - 1];

        if (!BuildPlacement.MeetsMinimum)
        {
            int more = BuildPlacement.MinTiles - BuildPlacement.MergedTiles;
            BuildPlacement.Flash(at, $"needs {more} more tile{(more == 1 ? "" : "s")} — keep painting");
            SimpleAudio.Instance?.PlayTick();
            return;
        }

        if (!BuildPlacement.CanConfirm(out string why))
        {
            BuildPlacement.ClearShape();
            BuildPlacement.Flash(at, why ?? "can't build that here");
            SimpleAudio.Instance?.PlayTick();
            return;
        }
        // 0% OUTPUT THIS FAR OUT (2026-12-14): legal, but the release does not build it. The shape stays on
        // the map (like one short of its minimum) and the panel under it offers "Build anyway".
        if (DrawnShapeNonFunctional())
        {
            BuildPlacement.Flash(at, "0% output this far outside your Power Infrastructure — press Build anyway to build it");
            SimpleAudio.Instance?.PlayTick();
            return;
        }
        DoConfirmPlacement();
    }

    // ---- One-tile fixed classes, painted (2026-12-09) ----
    //
    // "Allow Storage Facility to be painted like other buildings instead of having to place one at a time
    // and confirming placement each time." Held from the Build tray, a one-cell fixed class paints like
    // the toolbox brush: press and drag, and every cell crossed that can take one gets its own structure,
    // queued through the normal fixed path (SurfaceBuildQueue.EnqueueFixed — cost, Labor, every rule).
    // A refusal is flashed at the tile, once per press so a drag along a coast does not chatter.
    bool fixedPainting;
    bool fixedStrokeFlashed;

    static bool PaintsAsBrush(SurfaceBuildingInfo info)
        => info != null && info.drawMode == BuildDrawMode.Fixed && info.shape != null && info.shape.Length == 1
           && !info.uniquePerWorld && !info.empireUnique;

    void PollFixedPaint(SurfaceBuildingInfo info)
    {
        // Area fill toggled on: drag a box, release fills it one per cell (PlanetViewToolbox.cs).
        if (areaFill) { fixedPainting = false; PollAreaFill(info.type); return; }
        if (!Input.GetMouseButton(0)) { fixedPainting = false; strokeCells.Clear(); return; }
        bool press = false;
        if (!fixedPainting)
        {
            if (!Input.GetMouseButtonDown(0) || !HasHoverCell || OverFloatingMapControl()) return;
            fixedPainting = true; press = true;
            fixedStrokeFlashed = false;
            strokeCells.Clear();
            BeginUndoStroke();
        }
        if (!HasHoverCell || body?.surface == null) return;

        var c = hoverCell;
        if (!strokeCells.Add(c)) return;
        if (SurfaceBuildManager.At(body, c.x, c.y) != null || SurfaceBuildQueue.JobAt(body, c.x, c.y) != null)
        {
            if (press) { BuildPlacement.Flash(c, "something is already here"); SimpleAudio.Instance?.PlayTick(); }
            return;
        }
        // 0% output this far outside the city limits (2026-12-14): never painted on by a drag. The press
        // asks (the fixed confirm panel, AskPlace); a tile crossed mid-drag is skipped, said once a stroke.
        if (CapitalRange.NonFunctionalAt(body, info, new[] { c }))
        {
            if (press) AskPlace(c.x, c.y);
            else if (!fixedStrokeFlashed)
            {
                fixedStrokeFlashed = true;
                BuildPlacement.Flash(c, "skipped: 0% output this far outside your Power Infrastructure — click the tile on its own to build it anyway");
                SimpleAudio.Instance?.PlayTick();
            }
            return;
        }
        var job = SurfaceBuildQueue.EnqueueFixed(body, info.type, c.x, c.y, 0, out string why);
        if (job != null) { SimpleAudio.Instance?.PlayTick(); RecordUndo(job, false); }
        else if (press || !fixedStrokeFlashed)
        {
            // The first refusal of the stroke is said even mid-drag (running out of metal halfway along a
            // row used to just stop painting, silently); later ones are not, so a coastline doesn't chatter.
            fixedStrokeFlashed = true;
            BuildPlacement.Flash(c, why);
            SimpleAudio.Instance?.PlayTick();
        }
        RecomputeHoverValidity();
    }

    /// One brush stroke, for whichever kind of brush this class uses.
    ///
    /// A BOX REPLACES and a PAINT ADDS, which is the difference that makes both feel right: dragging a
    /// reactor's corner should resize the one square, while painting a farm should let you release the
    /// button, move, and carry on adding tiles to the same farm.
    void Brush(SurfaceBuildingInfo info, bool box)
    {
        if (!HasHoverCell) return;
        if (box) BuildPlacement.SetBox(drawAnchor, hoverCell, info.drawMode == BuildDrawMode.Square);
        else BuildPlacement.Paint(hoverCell);
    }

    // The node chain keeps its old immediate behaviour: press, drag out a run of pylons, release and
    // they go up. Left alone here deliberately — the power rules that decide where a node may be placed
    // at all are a separate change, and rebuilding this control before those land would mean building
    // it twice.
    void PollNodeChainDrag(SurfaceBuildingInfo info)
    {
        if (!drawing)
        {
            if (!Input.GetMouseButtonDown(0)) return;
            if (!HasHoverCell) return;
            if (OverFloatingMapControl()) return;

            drawing = true;
            drawAnchor = hoverCell;
            drawSet.Clear(); drawCells.Clear();
            RecomputeDraw(info);
            return;
        }

        // Re-walked when the cursor reaches a new cell, and otherwise a few times a second for the economy
        // moving under the run — not every frame: each pass re-asks CanPlace of every pylon in it.
        if (Input.GetMouseButton(0))
        {
            var cursor = HasHoverCell ? hoverCell : drawAnchor;
            if (cursor != chainCursor || Time.unscaledTime >= chainRecheckAt) RecomputeDraw(info);
            return;
        }
        CommitDraw(info);
    }

    Vector2Int chainCursor = new Vector2Int(int.MinValue, int.MinValue);
    float chainRecheckAt;

    // ---- The node chain's own drag ----
    //
    // Everything that used to live here for the OTHER four draw modes has moved into BuildPlacement,
    // which is the session behind Placement Mode. What is left is the chain, which is not a footprint at
    // all: it is a run of independent one-tile pylons, so it has no shape to validate, no minimum, and
    // nothing for a Confirm panel to be anchored to.

    /// Rebuild the proposed pylon run from the anchor and wherever the cursor is now.
    void RecomputeDraw(SurfaceBuildingInfo info)
    {
        var cursor = HasHoverCell ? hoverCell : drawAnchor;
        chainCursor = cursor;
        chainRecheckAt = Time.unscaledTime + 0.25f;

        drawCells.Clear(); drawSet.Clear();
        // Spaced by the LINK reach (2026-12-13): a node links to the one before it within nodeLinkReach.
        foreach (var c in BuildShapeRules.NodeChain(body?.surface, drawAnchor, cursor, DesignBalance.Current.nodeLinkReach))
            if (drawSet.Add(c)) drawCells.Add(c);

        // THE CHAIN IS VALID IF ANY PYLON CAN GO UP, not if all of them can. CommitDraw deliberately
        // skips the ones on bad ground and raises the rest — you dragged across a lake and expect poles
        // on both shores — so reddening the whole run because one pylon landed in water would contradict
        // what releasing actually does.
        drawWhy = null;
        string last = null;
        foreach (var c in drawCells)
            if (SurfaceBuildManager.CanPlace(body, selected.Value, c.x, c.y, 0, out last)) return;
        drawWhy = last ?? "nowhere along that line will take a pylon";
    }

    void CommitDraw(SurfaceBuildingInfo info)
    {
        var cells = new List<Vector2Int>(drawCells);
        var type = selected.Value;
        EndDraw();

        if (cells.Count == 0) return;

        // A CHAIN IS N BUILDINGS, NOT ONE. Each pylon is its own relay that can be destroyed on its own
        // and break the chain in half, so they are queued one at a time, and one that lands on bad
        // ground is skipped rather than failing the whole run.
        //
        // QUEUED, NOT PLACED. These used to go up the instant the button was released — the only
        // structure in the game that appeared out of nothing. A pylon is cheap, not free of effort, and
        // an instant one made the relay the answer to every power problem because it was the only
        // building with no delay attached. Now it takes its eight seconds like everything else, which
        // also means a long chain across a continent is a real commitment of time and Labor.
        //
        // ---- THE CHAIN VALIDATES AGAINST ITSELF ----
        //
        // A pylon may only be planted where there is already power. Applied naively to a queued chain
        // that rule refuses everything past the first one, because the pylons ahead do not exist yet and
        // the grid they will make does not either — so a drag across a continent would lay exactly one
        // mast and the control would be pointless.
        //
        // So the run is walked IN ORDER and each pylon is accepted if the grid reaches it OR a pylon
        // already accepted in this same run does. That is the same rule, applied to the chain as the
        // player is committing to it: the first mast has to start from real power, and every one after
        // it hangs off the one before. A drag that begins in empty desert still lays nothing.
        //
        // The reach test uses the pylon's own powerRange at tier 1, which is what a newly built one will
        // have. Being conservative here is correct — quoting an upgraded reach for a mast that has not
        // been upgraded would let a chain be committed that then fails to connect.
        int queued = 0;
        string firstWhy = null;
        BeginUndoStroke();   // the whole run is one Ctrl+Z
        var one = new List<Vector2Int>(1) { Vector2Int.zero };
        var accepted = new List<Vector2Int>();
        // 2026-12-13: a pylon links to the one before it within nodeLinkReach — the same distance
        // CapitalRange.LinkNodes tests, centre to centre.
        float reach = DesignBalance.Current.nodeLinkReach;
        float reach2 = reach * reach;

        foreach (var c in cells)
        {
            // The ordinary ground checks — in bounds, dry, clear, affordable, and the node rule.
            bool ok = SurfaceBuildManager.CanPlace(body, type, c.x, c.y, 0, out string why);

            // ...but a refusal that is ONLY about power is forgiven when the pylon behind it will
            // supply it. Anything else (water, occupied ground, no metal) still refuses.
            if (!ok && WithinReach(body.surface, accepted, c, reach, reach2)
                && SurfaceBuildManager.CanPlace(body, type, c.x, c.y, 0, out _, ignoreNodePower: true))
                ok = true;

            if (!ok) { firstWhy = firstWhy ?? why; continue; }

            one[0] = c;
            var queuedJob = SurfaceBuildQueue.Enqueue(body, type, one, out why);
            if (queuedJob != null) { queued++; accepted.Add(c); RecordUndo(queuedJob, false); }
            else firstWhy = firstWhy ?? why;
        }

        if (queued > 0)
        {
            // The pylons are queued jobs: QueueSig redraws the queue section and the ghosts next frame.
            SimpleAudio.Instance?.PlayComplete();
            // Some masts were skipped (water, occupied ground, the money ran out): say so at the first
            // one, so a chain that stops short is not a mystery.
            if (queued < cells.Count && !string.IsNullOrEmpty(firstWhy))
                BuildPlacement.Flash(cells[0], $"{queued} of {cells.Count} pylons queued — {firstWhy}");
        }
        else
        {
            SimpleAudio.Instance?.PlayTick();
            // At the tile, where the player is looking — the notification alone was a corner of the
            // screen away from the drag that caused it.
            if (!string.IsNullOrEmpty(firstWhy))
            {
                BuildPlacement.Flash(cells[0], firstWhy);
                NotificationManager.Instance?.Push("Can't run pylons there", firstWhy, null, NotifKind.Danger);
            }
        }
    }

    /// Is `c` inside the relay reach of any pylon already accepted in this run?
    static bool WithinReach(PlanetSurface s, List<Vector2Int> accepted, Vector2Int c, float reach, float reach2)
    {
        // Cube-sphere: measured along the ball (across face seams), like every other range there.
        if (SphereGrid.IsCube(s))
        {
            foreach (var a in accepted)
                if (SphereGrid.CellDistance(s, a, c) <= reach) return true;
            return false;
        }
        foreach (var a in accepted)
        {
            float dx = a.x - c.x, dy = a.y - c.y;
            if (dx * dx + dy * dy <= reach2) return true;
        }
        return false;
    }

    void EndDraw()
    {
        drawing = false;
        drawAnchor = new Vector2Int(-1, -1);
        drawCells.Clear(); drawSet.Clear();
        drawWhy = null;
    }

    // Click outside the window to dismiss it.
    //
    // Only a click that lands on NO UI at all counts: clicking another window is working with that
    // window, not dismissing this one, and closing it out from under the player would be obnoxious.
    // A piece held for placement swallows the click too — Esc drops it first.
    void PollClickAway()
    {
        if (!Input.GetMouseButtonDown(0)) return;
        if (selected.HasValue) return;
        if (panning) return;

        var es = UnityEngine.EventSystems.EventSystem.current;
        if (es != null && es.IsPointerOverGameObject()) return;   // over some UI — not a click-away

        root.SetActive(false);
    }

    // Polled every frame. Cheap, and independent of which input module is installed.
    // ============================================================================================
    // THE MAP ENDS WHERE THE VIEWPORT ENDS
    //
    // `mapRT` is far bigger than the window shows. Zoomed in it runs several screens wide, and the wrap
    // mirrors extend it a whole world further in each direction; the RectMask2D on the viewport clips
    // what is DRAWN, and nothing else. So the map is still lying there, full size, underneath the side
    // panel, the tab strip and the status line.
    //
    // That was invisible for as long as everything went through uGUI, whose raycast the mask does filter.
    // The build DRAG does not: PollBuildDraw reads Input.GetMouseButtonDown directly and starts from
    // whatever cell PollHover last resolved — and PollHover resolved it against mapRT's own bounds. So
    // clicking a card in the side panel with a structure in hand pressed and released over a cell of
    // hidden map, and quietly built there. Hovering the panel showed that hidden tile's readout too.
    //
    // Hence one gate, asked before any cell is resolved: is the cursor inside the pane that is actually
    // showing this world?
    bool PointerOverHostMap()
    {
        if (!HostShown || hostViewport == null) return false;
        return RectTransformUtility.RectangleContainsScreenPoint(hostViewport, Input.mousePosition, null);
    }

    /// Forget the host map's hover. Called from every path that is NOT over the host map, so a cell can
    /// never survive the cursor leaving the map and become the anchor of a drag somewhere else.
    void ClearHostHover()
    {
        if (hoverCell.x < 0 && !hoverValid) return;
        hoverCell = new Vector2Int(-1, -1);
        hoverValid = false;
    }

    void PollHover()
    {
        // The moon-tab strip owns MapHoverPanel while the cursor is over IT — MoonTabHover shows its own
        // content on OnPointerEnter/Exit, event-driven rather than polled. If this method touched the panel
        // at all over that rect (even just to Hide() it), it would stomp MoonTabHover's own state every
        // single frame, since this runs unconditionally and that only runs once on the enter/exit edge.
        if (moonTabStrip != null && RectTransformUtility.RectangleContainsScreenPoint(moonTabStrip, Input.mousePosition, null))
        {
            // The tab strip floats OVER the host map, so the cell underneath it is still resolvable — and
            // pressing a moon tab while holding a structure would otherwise start a drag on the map behind
            // the button. Dropping the hover is the one thing this branch must still do.
            ClearHostHover();
            return;
        }

        // The index toggle icons float over the top-right of every map and show their own tooltip. The
        // tile behind them must not be read out (or clicked through to) while the cursor is on one.
        // The building card (BuildingGridPopup) likewise: no tile readout, hover frame or area of effect
        // for the ground hidden under it.
        if (IndexIconBar.PointerOverAny(Input.mousePosition) || PointerOverShortcuts(Input.mousePosition)
            || OverPaneControls(Input.mousePosition)
            || (gridPopup != null && gridPopup.Covers(Input.mousePosition))
            || (gridBadges != null && gridBadges.Covers(Input.mousePosition)))
        {
            ClearHostHover();
            MapHoverPanel.Instance.Hide();
            return;
        }

        // Over an open MOON map's frame? Show that moon's tile info in the floating tooltip — the same
        // biome / ore / temperature readout the main map gives, so a moon's surface is as inspectable as
        // the planet's. Each moon has its own framed pane now, so this just tests each frame in turn.
        foreach (var m in openMaps)
        {
            if (m == body || !PaneShown(m)) continue;
            if (!moonFrame.TryGetValue(m, out var frame) || frame == null) continue;
            if (!moonImg.TryGetValue(m, out var img) || img == null || m.surface == null) continue;
            if (!RectTransformUtility.RectangleContainsScreenPoint(frame, Input.mousePosition, null)) continue;
            ClearHostHover();   // over a MOON's pane: the host map is not under this cursor
            if (ScreenToCellIn(img.rectTransform, m, Input.mousePosition, null, out int mx, out int my))
            {
                long mk = KeyMix(KeyMix(KeyMix(1469598103934665603L,
                    System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(m)), mx), my);
                if (HoverTextStale(mk))
                    hoverTextCache = $"<size=11><color=#8FD0FF>{m.name}</color></size>\n" + TileHoverText(m, mx, my);
                MapHoverPanel.Instance.ShowAtCursor(hoverTextCache);
            }
            else
                MapHoverPanel.Instance.Hide();
            return;
        }

        // Otherwise the host planet's map — but only where it is actually VISIBLE. PointerOverHostMap is
        // the mask the RectMask2D only applies to drawing; without it the map answers for the whole
        // screen, including everything the side panel is sitting on top of.
        if (PointerOverHostMap() && ScreenToCell(Input.mousePosition, null, out int x, out int y))
        {
            if (x != hoverCell.x || y != hoverCell.y)
            {
                hoverCell = new Vector2Int(x, y);
                RecomputeHoverValidity();
            }
            // Suppressed over the pane controls / confirm dialog: they float over the same part of the map the
            // tooltip targets, and covering their own buttons and text would be worse than no tooltip
            // there. Re-shown every frame (not just on cell change) so it tracks the mouse WITHIN a cell.
            //
            // WHILE PLACING, this window carries the siting decision rather than the plain tile readout —
            // see PlacementHoverText. That is the whole of "put the information under the mouse instead
            // of at the bottom of the window": one panel, already anchored to the cursor, told to say
            // something more useful while a structure is in hand.
            if (OverFloatingMapControl()) MapHoverPanel.Instance.Hide();
            else
            {
                // The panel is re-placed every frame so it follows the mouse, but its TEXT is only
                // re-composed when what it describes moves — the cell, the mode, the held piece or its
                // shape — or a few times a second for the live figures in it (a job's progress, the
                // grid). Composing it was a temperature, a pass over every index and a yield estimate,
                // plus a split flood-fill in demolition, every frame the cursor sat still.
                long hk = 1469598103934665603L;
                hk = KeyMix(hk, System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(body));
                hk = KeyMix(hk, x); hk = KeyMix(hk, y);
                hk = KeyMix(hk, (int)tab);
                hk = KeyMix(hk, selected.HasValue ? (int)selected.Value : -1);
                hk = KeyMix(hk, rotation);
                hk = KeyMix(hk, hoverValid ? 1 : 0);
                hk = KeyMix(hk, hoverWhy == null ? 0 : hoverWhy.GetHashCode());
                hk = KeyMix(hk, BuildDemolition.IsFor(body) ? BuildDemolition.Version : -1);
                hk = KeyMix(hk, BuildPlacement.IsFor(body) ? BuildPlacement.Version : -1);
                if (HoverTextStale(hk))
                {
                    if (tab == Tab.Build && BuildDemolition.IsFor(body))
                        hoverTextCache = DemolitionHoverText(x, y);
                    else if (tab == Tab.Build && selected.HasValue
                             && UsesPlacementSession(SurfaceBuildingDatabase.Get(selected.Value)))
                        hoverTextCache = PlacementHoverText(x, y);
                    else if (tab == Tab.Build && selected.HasValue)
                        hoverTextCache = HeldHoverText(x, y);
                    else hoverTextCache = TileHoverText(x, y);
                }
                MapHoverPanel.Instance.ShowAtCursor(hoverTextCache);
            }
        }
        else
        {
            ClearHostHover();
            MapHoverPanel.Instance.Hide();
        }
    }

    // ---- The cursor readout, composed only when it has to be (see PollHover) ----
    string hoverTextCache;
    long hoverTextKey;
    float hoverTextAt;
    const float HoverTextSeconds = 0.2f;

    /// True (and the key taken) when the cached readout no longer describes what is under the cursor.
    bool HoverTextStale(long key)
    {
        if (hoverTextCache != null && key == hoverTextKey && Time.unscaledTime < hoverTextAt) return false;
        hoverTextKey = key;
        hoverTextAt = Time.unscaledTime + HoverTextSeconds;
        return true;
    }

    // Is the cursor over one of the controls that float ON TOP of the map? The tile panel hides there, and
    // neither brush starts there. See OverMapChrome for the list.
    bool OverFloatingMapControl() => OverMapChrome(Input.mousePosition);

    // Tile type (coloured like the tile), its ore if one has been discovered here, and this spot's
    // temperature (coloured on PlanetTemperature's global gradient) — every field fetched from data the
    // game already tracks, nothing new stored per tile.
    string TileHoverText(int x, int y) => TileHoverText(body, x, y);

    // Tile readout for ANY body's surface (the main planet or an open moon), so a moon map's tiles show
    // the same biome / ore / temperature info the main map does.
    /// `except` drops one index from the readout — the one the caller is about to report in more detail
    /// itself. While placing, the held structure's index gets its own line with an efficiency label and a
    /// percentile on it, and printing the plain figure directly above that is the same fact twice.
    string TileHoverText(CelestialBody b, int x, int y, SurfaceIndexKind except = SurfaceIndexKind.None,
                         bool placing = false)
    {
        var tile = b.surface.tiles[x, y];
        var sb = new System.Text.StringBuilder();

        // A CELL STILL UNDER THE BLACKOUT SAYS NOTHING, and that has to be enforced here as well as in
        // the drawing. The mask hides the colour; the readout would otherwise hand over the biome, the
        // temperature and the ore of a cell the player is looking at a black square of — which is the
        // whole survey given away by hovering.
        if (!GameMode.DevMode && !b.Surveyed && !Survey.ReachedGround(b, x, y))
        {
            sb.Append("<b><color=#7E8B9C>Unknown</color></b>");
            sb.Append("\n<size=10><color=#7E8B9C>Not yet surveyed</color></size>");
            return sb.ToString();
        }

        string typeHex = ColorUtility.ToHtmlStringRGB(TerrainColorMap.Get(tile.type));
        sb.Append($"<b><color=#{typeHex}>{tile.type}</color></b>");

        // WHAT IS UNDERNEATH, when this tile is water, sea ice or snow. Those are covers, not biomes —
        // "if I wanted to remove the water, it will still be there" — and since terraforming cannot move
        // a tile's elevation, draining or thawing this one really would uncover exactly this. Saying so
        // here is what lets a player judge a terraforming project before paying for it, instead of
        // finding out what was under the ice by melting it.
        if (tile.HasCover)
        {
            string underHex = ColorUtility.ToHtmlStringRGB(TerrainColorMap.Get(tile.ground));
            sb.Append($" <size=10><color=#9FB4C8>over</color> <color=#{underHex}>{tile.ground}</color></size>");
        }

        // What this ground is worth to the player's race (2026-12-14, RaceResources): "volcanic ground +20% for Pyrothians".
        string groundTag = RaceResources.TerrainTag(tile.type);
        if (groundTag.Length > 0) sb.Append($"\n<size=10>{groundTag}</size>");

        if (tile.HasOre && ResearchManager.IsDiscovered(tile.ore))
            sb.Append($"\n<color=#8FD0FF>{OreDatabase.Get(tile.ore).displayName}</color> ({tile.oreRichness * 100f:F0}% rich)");

        // ---- ELEVATION, as a band and as a number ----
        //
        // "You could see information such as 'Mountain, [elevation], [Temperature]' inside the mouse
        // window." The band is the word the terrain used to be NAMED after (Highlands, Hills) before
        // those stopped being biomes and became what they always were: a statement about height. The
        // metres are measured against this world's own datum — its waterline when it has a sea, a
        // fixed level when it does not (PlanetTerrainGenerator.DatumShift) — so the number means what a
        // player expects it to mean whether the world is drowned or bone dry.
        // ...EXCEPT ON A GAS GIANT, WHICH HAS NO GROUND TO BE HIGH OR LOW.
        //
        // "Lets also remove the elevation indicator and index indicator on the mouse window when
        // inspecting Gas Giants surfaces. Elevation has no meaning for a Gaseous surface with no solid
        // ground."
        //
        // Right, and worse than meaningless: the metres are measured against a WATERLINE, so on a world
        // with neither ground nor water the readout was a number derived from a noise field, quoted to
        // the metre, about a place that does not exist. A blank line is more honest than that.
        if (b.type != CelestialBodyType.GasGiant)
        {
            float metres = PlanetTerrainGenerator.ElevationMetres(b, tile.elevation);
            string band = PlanetTerrainGenerator.ElevationBand(b, tile.elevation);
            sb.Append($"\n<color=#B8C6D4>{band}</color> <size=10><color=#9FB4C8>{metres:N0} m</color></size>");
        }

        // Elevation included — a peak and the plain beside it are not the same temperature, and the map
        // plainly shows they are not.
        float celsius = PlanetTemperature.CelsiusAt(b, x, y);
        string tempHex = ColorUtility.ToHtmlStringRGB(PlanetTemperature.GradientColor(celsius));
        sb.Append($"\n<color=#{tempHex}>{PlanetTemperature.Label(celsius)}</color>");

        // While a structure is held, the caller reports the one index that matters to it; the rest are
        // noise for that decision.
        if (!placing) AppendIndexReadout(sb, b, x, y, except);

        // A construction site names itself. The ghost on the map says a structure is coming and roughly
        // how far along it is; this is where you find out WHICH structure without going to the panel and
        // matching colours by eye.
        var job = SurfaceBuildQueue.JobAt(b, x, y);
        if (job != null)
        {
            var jinfo = SurfaceBuildingDatabase.Get(job.type);
            string jhex = ColorUtility.ToHtmlStringRGB(Vivid(jinfo.color));
            sb.Append(job.paused
                ? $"\n<color=#{jhex}>{jinfo.name}</color> <color=#FFBF4D>— held at {job.Progress * 100f:F0}%</color>"
                : $"\n<color=#{jhex}>{jinfo.name}</color> — under construction, {job.Progress * 100f:F0}%");
        }

        return sb.ToString();
    }

    // ============================================================================================
    // THE INDEX READOUT, UNDER THE TILE TITLE
    //
    // This used to live at the bottom of the Survey side panel, under a heading called UNDER THE CURSOR,
    // and it was in the wrong place for the one thing it is for. Reading it meant looking away from the
    // tile you were pointing at, across to a panel on the other side of the window, and then back — and
    // in that round trip the number you had just read stopped being about anywhere in particular. A
    // readout about the cursor belongs AT the cursor, under the tile's name and its temperature, where
    // the eye already is.
    //
    // It follows the same rule as everything else: a tile that no index reaches says so in one line,
    // rather than listing six single-digit percentages and inviting the player to weigh a 9% against an
    // 11% as though either were a reason to build somewhere.
    //
    // Locked indexes are still named. That is a fact about your RESEARCH rather than about this tile,
    // and silence would read as "nothing here" when it means "you cannot see this yet".
    // ============================================================================================
    void AppendIndexReadout(System.Text.StringBuilder sb, CelestialBody b, int x, int y, SurfaceIndexKind except)
    {
        if (b?.surface == null) return;

        int listed = 0, locked = 0;
        foreach (var k in SurfaceIndex.All)
        {
            if (k == except) continue;
            // An index this world has no use for is not "locked" — there is nothing behind it. Skipping
            // it silently keeps it out of the cursor readout's "N more locked" tally, which would
            // otherwise promise readings that will never exist.
            if (!SurfaceIndex.Present(b, k)) continue;
            if (!SurfaceIndex.Unlocked(b, k)) { locked++; continue; }

            float v = SurfaceIndex.Get(b, k, x, y);
            if (!SurfaceIndex.ShownFor(b, k, v, out float t)) continue;

            listed++;
            // 2026-12-14 Index 2.0: symbol, name in the index's hue, then the multiplier in the outline's
            // number colours (white x1.00, greener above, yellow -> orange -> red below).
            string hex = ColorUtility.ToHtmlStringRGB(SurfaceIndex.Outline(k, t));
            sb.Append($"\n<size=11>{ResourceIcons.IndexTag(k)}<color=#{hex}>{SurfaceIndex.ShortName(k)}</color> {Index2.Rich(Index2.Mult(k, v))}</size>");
        }

        // "The 'no resource here' indicator will never have anything to show on Gas Giants."
        //
        // Correct — SurfaceIndex returns 0 for GasClouds and Storm in every one of the six indexes, so
        // on a giant this line is not reporting an empty tile, it is reporting a question that does not
        // apply. "Nothing here" reads as bad luck; the truth is that there is nothing to have.
        if (listed == 0 && b.type != CelestialBodyType.GasGiant)
            sb.Append("\n<size=10><color=#5A6A7A><i>no resource here</i></color></size>");

        // The Tectonic Plates view's own line (2026-12-14): which plate, and on a margin its pressure/shear.
        string margin = PlateMarginText(b, x, y);
        if (margin != null) sb.Append('\n').Append(margin);

        if (locked > 0)
            sb.Append($"\n<size=10><color=#5A6A7A>{locked} more index{(locked == 1 ? "" : "es")} not yet surveyed</color></size>");
    }

    void RecomputeHoverValidity()
    {
        hoverRecheckIn = 0.25f;
        hoverWhy = null;
        if (!selected.HasValue || !HasHoverCell) { hoverValid = false; return; }
        hoverValid = PlacementCheck(selected.Value, hoverCell, out hoverWhy);
        if (hoverValid) hoverWhy = null;
    }

    /// Can the held structure go on this cell — the ONE question every placement readout asks.
    ///
    /// A fixed structure is asked about its authored footprint at this origin and rotation (CanPlace). A
    /// drawn one is asked about THIS CELL (CanStartAt): its authored shape is only a thumbnail, and testing
    /// that — a farm's 2x3 — used to turn a perfectly good tile red whenever the six-tile block beside it
    /// clipped water, and then quote the water as the reason.
    bool PlacementCheck(SurfaceBuildingType t, Vector2Int cell, out string why)
    {
        var info = SurfaceBuildingDatabase.Get(t);
        // A 2x2-minimum class is asked about its WHOLE minimum footprint at this corner (mid-stamp-stroke,
        // the lattice slot under the cursor) — the ghost shows all of it, so the verdict is about all of it.
        if (IsDrawn(info) && StampSide(info) > 1) return StampFits(t, StampOrigin(info, cell), out why);
        if (IsDrawn(info)) return SurfaceBuildManager.CanStartAt(body, t, cell, out why);
        // Cube-sphere: a fixed footprint may not cross a face seam. Shown here so the ghost reddens even
        // before the placement code (BuildPlacement / CanPlace, which owns the real rule) says so.
        if (body?.surface != null && SphereGrid.IsCube(body.surface)
            && !SurfaceGridUI.FootprintOnOneFace(body.surface, SurfaceBuildingDatabase.Footprint(t, cell.x, cell.y, rotation)))
        {
            why = SeamWhy;
            return false;
        }
        return SurfaceBuildManager.CanPlace(body, t, cell.x, cell.y, rotation, out why);
    }

    /// The refusal for a footprint that would cross a cube-sphere face seam.
    const string SeamWhy = "can't build across a face edge";

    /// The verdict line for the cursor window: green when the held structure can go here, otherwise the
    /// reason in red. While a free-drawn shape is being painted it answers for the NEXT tile instead,
    /// which is the decision actually in front of the player.
    string HoverVerdict(int x, int y)
    {
        if (!selected.HasValue) return "";
        var info = SurfaceBuildingDatabase.Get(selected.Value);
        var cell = new Vector2Int(x, y);
        string good = ColorUtility.ToHtmlStringRGB(UITheme.Good), bad = ColorUtility.ToHtmlStringRGB(UITheme.Bad);

        bool ok; string why;
        if (BuildPlacement.IsFor(body) && BuildPlacement.Tiles > 0)
        {
            // A box is re-dragged whole rather than added to, so a per-tile answer means nothing here; the
            // Confirm panel under the box carries its verdict.
            if (UsesBox(info)) return "";
            if (BuildPlacement.HasCell(cell)) return "\n<size=10><color=#9FB4C8>part of the shape</color></size>";
            ok = BuildPlacement.CanPaint(cell, out why);
            return ok ? $"\n<color=#{good}>Drag here to add this tile</color>"
                      : $"\n<color=#{bad}><b>Can't add this tile:</b> {why}</color>";
        }

        if (cell == hoverCell) { ok = hoverValid; why = hoverWhy; }
        else ok = PlacementCheck(selected.Value, cell, out why);

        if (!ok) return $"\n<color=#{bad}><b>Can't build here:</b> {why}</color>";
        string verb = info.drawMode == BuildDrawMode.Fixed ? "Click to place"
                    : info.drawMode == BuildDrawMode.NodeChain ? "Click, or drag to lay a run of pylons"
                    : StampsFootprint(info) ? "Click to build, or drag to lay more"
                    : areaFill ? "Press and drag a box"
                    : "Click or drag to start drawing";
        return $"\n<color=#{good}>{verb}</color>";
    }

    /// The controls for the held structure, in one short line — shown in the status bar, the cursor
    /// window and the Confirm panel so the player never has to remember which verb this class uses.
    string ControlsHint(SurfaceBuildingInfo info)
    {
        if (info == null) return "";
        string cancel = "right-click or Esc puts it down · Ctrl+Z undoes";
        switch (info.drawMode)
        {
            case BuildDrawMode.Fixed:
            {
                // R only when it changes anything. Every fixed footprint in the game is a square today,
                // and advertising a rotate key that visibly does nothing reads as a broken control.
                var a = new HashSet<Vector2Int>(SurfaceBuildingDatabase.CellsOf(info.type, 0));
                bool turns = !a.SetEquals(SurfaceBuildingDatabase.CellsOf(info.type, 1));
                if (PaintsAsBrush(info)) return areaFill
                    ? $"drag a box, release fills it — one per tile · B: brush · {cancel}"
                    : $"click or drag to paint — each tile queues one · B: area fill · {cancel}";
                if (SettlesWorld(info.type)) return $"click to place, then Build to confirm{(turns ? " · R rotates" : "")} · right-click or Esc puts it down";
                return $"click to build{(turns ? " · R rotates" : "")} · {cancel}";
            }
            case BuildDrawMode.NodeChain:
                return $"click for one pylon, drag to lay a spaced run · {cancel}";
            case BuildDrawMode.Square:
            case BuildDrawMode.Rectangle:
            {
                int s = StampSide(info);
                if (!areaFill) return $"click for one {s}x{s}, drag to lay more · B: area fill (bigger) · {cancel}";
                return info.drawMode == BuildDrawMode.Square
                    ? $"drag out a square from a corner · release builds · B: brush · {cancel}"
                    : $"drag out a rectangle, 2+ wide · release builds · B: brush · {cancel}";
            }
            default:
                return areaFill
                    ? $"drag a box, release builds it as one · B: brush · {cancel}"
                    : $"click or drag to paint tiles edge to edge · release builds · B: area fill · {cancel}";
        }
    }

    public void OnGridClick(int x, int y)
    {
        // The release that ends a pan is not a click. uGUI fires OnPointerClick on release whenever the
        // press and release landed on the same object, however far the pointer travelled in between — so
        // without this, every drag of the map would also select (or deselect) whatever was under where
        // you grabbed it.
        if (panDragged) return;
        if (paintTool.HasValue) return;   // the toolbox brush owns the click (PlanetViewToolbox)

        // In Demolition Mode the click has already been handled by the brush (PollDemolish). Selecting
        // the building underneath as well would move the marker to something the player is in the middle
        // of taking down, and then Validate would clear it the moment they confirmed.
        if (tab == Tab.Build && BuildDemolition.IsFor(body)) return;

        // Holding a piece? The click ASKS to place it — it doesn't place it. Building costs resources
        // and permanently occupies ground on a grid where siting decides yield, so it's not something to
        // do on a stray click.
        if (tab == Tab.Build && selected.HasValue)
        {
            // DRAWN CLASSES ARE THE DRAG'S BUSINESS, NOT THIS METHOD'S. A press-and-release over one cell
            // reaches both PollBuildDraw and here, and without this the drag would commit the footprint
            // while this simultaneously opened a confirm dialog for the type's AUTHORED shape — two
            // different buildings from one click. Fixed classes still use the click-and-confirm path,
            // which is the whole of their placement.
            if (IsDrawn(SurfaceBuildingDatabase.Get(selected.Value))) return;
            // One-tile fixed classes are painted by the drag (PollFixedPaint), which has already queued
            // this cell — a second placement here would only flash "already here".
            if (PaintsAsBrush(SurfaceBuildingDatabase.Get(selected.Value))) return;

            // A REFUSED CLICK SAYS WHY, AT THE TILE. It used to return silently, so a click on the wrong
            // ground did nothing at all and the only explanation was a status line at the far edge of the
            // window. Same floating label the drawing brush uses (BuildPlacement.Flash), so "no" looks
            // the same whatever is being placed.
            if (!SurfaceBuildManager.CanPlace(body, selected.Value, x, y, rotation, out string refusal))
            {
                BuildPlacement.Flash(new Vector2Int(x, y), refusal);
                SimpleAudio.Instance?.PlayTick();
                return;
            }
            // NO CONFIRM (2026-12-09): the click places it — queued and paid exactly as Build used to.
            // Only the two placements that SETTLE a world (the founding capitol and the colony landing
            // hull) still ask, because they are free, one-off and cannot be taken back — and, since
            // 2026-12-14, a building that would be NON-FUNCTIONAL this far outside the city limits (0%
            // output, CapitalRange.OutsideMult): allowed, but paid for, so it asks first. The confirm
            // panel carries the red RangeNote saying why.
            if (SettlesWorld(selected.Value) || NonFunctionalFixed(selected.Value, x, y, rotation)) AskPlace(x, y);
            else
            {
                pendingCell = new Vector2Int(x, y);
                pendingRotation = rotation;
                pendingType = selected;
                DoPlace();
            }
            return;
        }

        // Otherwise the click SELECTS whatever is standing on that cell — the map half of "select a
        // building by clicking it on the map, or in the list". Clicking bare ground clears.
        var hit = SurfaceBuildManager.At(body, x, y);
        if (hit != null)
        {
            if (SurfaceSelection.Selected == hit && gridPopup != null) gridPopup.Reopen();   // clicked again: card back
            SurfaceSelection.Select(body, hit);
            SimpleAudio.Instance?.PlaySelect();
        }
        else SurfaceSelection.Clear();
    }

    public CelestialBody Body => body;
    public bool BuildMode => tab == Tab.Build && selected.HasValue;

    // ============================================================================================
    // MAP PANES — the planet and each of its moons are toggleable tabs (the planet's a touch bigger). Any
    // mix of up to five open panes TILES the whole map area, sized only by how many are open and the View
    // format; closing a tab reflows the rest. Any one pane can be MAXIMISED over the whole area — its
    // corner button or a double-click on its tab; the button again, or Esc, restores the tiling.
    //
    // A pane's FRAME is set by that layout and by nothing else: zooming never resizes it. Each frame has
    // its own dark backing and a hairline border in its tab's colour, so it reads as a fixed screen
    // whatever the map inside is doing, and the ACTIVE pane's border is brighter. Zoom and pan are the
    // PANE VIEWS section's; the planet's pane also carries all the placement machinery.
    // ============================================================================================
    const float MoonTabSize = 34f;            // square moon tab — big enough to read its terrain thumbnail
    const float PlanetTabSize = 46f;          // the planet's own tab, a touch bigger so it reads as the host
    const float PaneGap = 3f;                 // hairline grout between tiled panes (the themed bg shows through)

    // Moons closest to the host first (topmost tab), ordered by orbit radius.
    List<CelestialBody> MoonsClosestFirst()
    {
        var list = new List<CelestialBody>();
        if (body?.moons != null) list.AddRange(body.moons);
        list.Sort((a, b) => a.orbitRadius.CompareTo(b.orbitRadius));
        return list;
    }

    // Rebuild the tab strip for the current world, close any panes left open from the previous one, and open
    // the planet's own map by default so the window still lands on the world you clicked.
    void SetupMapTabs()
    {
        openMaps.Clear();
        ClearMoonPanes();
        panning = false; panPane = null;
        activePane = null; maximised = null;
        scrollHoldPane = null; scrollHoldDir = 0f;
        if (body != null) openMaps.Add(body);   // the planet map is open by default
        BuildMapTabStrip();
        LayoutPanes();
    }

    // The tab buttons by world, so opening and closing a map only RETINTS them. Rebuilding the strip on
    // every toggle (as it used to) re-rendered every thumbnail per click, and destroyed the button under
    // the cursor — which is what made a double-click impossible to detect: the input module counts the
    // second click only against the SAME object as the first.
    readonly Dictionary<CelestialBody, Button> mapTabs = new Dictionary<CelestialBody, Button>();

    void BuildMapTabStrip()
    {
        if (moonTabStrip == null) return;
        foreach (var tx in moonTabThumbTextures) if (tx != null) Destroy(tx);
        moonTabThumbTextures.Clear();
        mapTabs.Clear();
        for (int i = moonTabStrip.childCount - 1; i >= 0; i--) Destroy(moonTabStrip.GetChild(i).gameObject);

        moonTabStrip.gameObject.SetActive(true);
        if (body != null) BuildMapTab(body, PlanetTabSize);           // the planet's own (bigger) tab first
        foreach (var m in MoonsClosestFirst()) BuildMapTab(m, MoonTabSize);

        // The View button sits beside this strip. The ContentSizeFitter has not run yet at this point in
        // the frame, so the height is computed from the tabs just built rather than read back — and
        // counted from mapTabs, not childCount, which still includes the old tabs (Destroy is deferred).
        int tabs = mapTabs.Count;
        pendingTabStripHeight = tabs <= 0 ? 0f : PlanetTabSize + (tabs - 1) * (MoonTabSize + 7f);
        PositionViewFormatButton();
    }

    /// The tab strip's height as of the last rebuild. See BuildMapTabStrip for why it is not read off
    /// the RectTransform.
    float pendingTabStripHeight;

    // One tab: a square terrain thumbnail of the body it opens, tinted when that map is open, with a hover
    // survey card. Used for both the planet (bigger) and each moon. Click shows or hides the map;
    // double-click FOCUSES it — opens it if need be and maximises it.
    void BuildMapTab(CelestialBody target, float size)
    {
        var captured = target;
        var btn = UIFactory.Button(moonTabStrip, "", null, size);   // clicks come through MapTabClicks
        var le = UIFactory.Ensure<LayoutElement>(btn.gameObject);
        le.preferredWidth = size; le.minWidth = size;
        le.preferredHeight = size; le.minHeight = size;
        le.flexibleWidth = 0; le.flexibleHeight = 0;
        mapTabs[target] = btn;
        TintMapTab(btn, openMaps.Contains(target));

        // A downscaled image of the body itself, from the same renderer the open maps use.
        var thumbGO = UIFactory.NewUI(btn.transform, "Thumb");
        var thumbImg = thumbGO.AddComponent<RawImage>();
        thumbImg.raycastTarget = false;
        UIFactory.Stretch(thumbImg.rectTransform, 2f, 2f, 2f, 2f);
        Texture2D tex = target.surface != null ? SurfaceTextureRenderer.BuildGrid(target) : null;
        thumbImg.texture = tex;
        if (tex != null) moonTabThumbTextures.Add(tex);

        var hover = btn.gameObject.AddComponent<MoonTabHover>();
        hover.Configure(target);

        var clicks = btn.gameObject.AddComponent<MapTabClicks>();
        clicks.onClick = n => OnMapTabClick(captured, n);
    }

    // Active-tab tint like the main strip: an open map reads as the selected one.
    static void TintMapTab(Button btn, bool open)
    {
        if (btn == null) return;
        var colors = btn.colors;
        colors.normalColor = open ? UITheme.ButtonActive : UITheme.ButtonBg;
        colors.highlightedColor = colors.normalColor;
        colors.selectedColor = colors.normalColor;
        btn.colors = colors;
    }

    void RefreshMapTabTints()
    {
        foreach (var kv in mapTabs) TintMapTab(kv.Value, openMaps.Contains(kv.Key));
    }

    void OnMapTabClick(CelestialBody b, int clickCount)
    {
        if (b == null) return;
        if (clickCount >= 2) FocusMap(b);   // the first click of the pair already toggled; this settles it
        else ToggleMap(b);
    }

    bool HostOpen => body != null && openMaps.Contains(body);

    /// Add a map to the open set. A sixth pushes out the oldest MOON — never the planet, which stays the
    /// primary pane however many moons come and go.
    void OpenMap(CelestialBody m)
    {
        if (m == null || openMaps.Contains(m)) return;
        if (openMaps.Count >= MaxOpenMaps)
        {
            int drop = openMaps.FindIndex(x => x != body);
            openMaps.RemoveAt(drop < 0 ? 0 : drop);
        }
        openMaps.Add(m);
    }

    // Open or close a body's map (planet or moon). Closing reflows the rest to fill the freed space; opening
    // makes the new pane the active one, and brings back the tiling if a pane was maximised so it shows.
    void ToggleMap(CelestialBody m)
    {
        if (m == null) return;
        if (openMaps.Contains(m))
        {
            openMaps.Remove(m);
            if (activePane == m) activePane = null;
            if (maximised == m) maximised = null;
        }
        else
        {
            OpenMap(m);
            maximised = null;
            activePane = m;
        }
        panning = false; panPane = null;    // the open set just changed — an in-flight drag means nothing now
        if (scrollHoldPane != null && !openMaps.Contains(scrollHoldPane)) { scrollHoldPane = null; scrollHoldDir = 0f; }
        SimpleAudio.Instance?.PlayTick();
        RefreshMapTabTints();
        LayoutPanes();
    }

    /// Open a map if need be, maximise it and make it active: "show me this one".
    void FocusMap(CelestialBody b)
    {
        if (b == null) return;
        OpenMap(b);
        maximised = b;
        activePane = b;
        RefreshMapTabTints();
        LayoutPanes();
    }

    void ClosePane(CelestialBody b)
    {
        if (b != null && openMaps.Contains(b)) ToggleMap(b);
    }

    void ToggleMaximise(CelestialBody b)
    {
        if (b == null || !openMaps.Contains(b)) return;
        maximised = maximised == b ? null : b;
        activePane = b;
        SimpleAudio.Instance?.PlayTick();
        LayoutPanes();
    }

    /// Escape restoring a maximised pane must not ALSO open the pause menu. EscapeMenu asks this, the same
    /// way it asks NamePrompt; Unity does not order the two Updates, so it covers both orders — the frame
    /// this window used the key on, and the frame it is about to.
    public static bool SwallowsEscape
        => Instance != null && Instance.IsOpen
           && (Instance.escSwallowedOnFrame == Time.frameCount
               || (Instance.BuildEscapeStep() && !(EscapeMenu.Instance != null && EscapeMenu.Instance.IsOpen))
               || ((Instance.maximised != null || Instance.paintTool.HasValue) && Input.GetKeyDown(KeyCode.Escape)
                   // ...but never the Esc that closes an open pause menu, or the menu could not be shut.
                   && !(EscapeMenu.Instance != null && EscapeMenu.Instance.IsOpen)));

    int escSwallowedOnFrame = -1;

    /// True on an Escape press that the build-mode ladder will take (held piece, drawn shape, demolition).
    bool BuildEscapeStep()
        => Input.GetKeyDown(KeyCode.Escape)
           && (pendingType.HasValue
               || (tab == Tab.Build && body != null
                   && (selected.HasValue || BuildDemolition.IsFor(body)
                       || (BuildPlacement.IsFor(body) && BuildPlacement.Tiles > 0))));

    // Fractions used by the map-view formats.
    const float MoonRowFrac = 0.42f;    // a single moon row's share of the height (planet takes the rest)
    const float SplitRowFrac = 0.30f;   // each row's share when moons are split ABOVE and BELOW the planet
    const float SideColFrac = 0.34f;    // the moon column's share of the width in the "beside" format

    // A small "Change Map View" button floating in the map area's top-right corner. Clicking it cycles the
    // arrangement of the open panes (moons above / below / split / beside the planet).
    void BuildViewFormatButton()
    {
        // ---- TOP LEFT, UNDER THE MAP TABS. IT USED TO BE TOP RIGHT, ON TOP OF THE INDEX BAR. -------
        //
        // "No index Icons are visible within the top right of the map itself unless the map is
        // minimized by the Grid Map Icon on the top left."
        //
        // Nothing was conditional on minimising. Both this button and IndexIconBar were anchored to
        // gridHolder's top-right corner at (-6, -6) — the same six pixels — and this one is created
        // LATER (BuildViewFormatButton runs after the bar is attached), so it is a later sibling and
        // draws on top. A 150x26 opaque button over a 26-tall icon bar hides it completely. Minimising
        // the map moved the bar out from under it, which is why it appeared to depend on that.
        //
        // "Lets move the View: Moons button to the left side instead of the right side. Have it next to
        // the Map Toggle buttons." Which fixes the overlap as a side effect, and is where it belongs
        // anyway: it is a control ABOUT the map tabs, and it now sits directly under them.
        var b = UIFactory.Button(gridHolder, "", CycleMapLayout, 24f);
        viewFormatBtn = b.GetComponent<RectTransform>();
        viewFormatBtn.anchorMin = viewFormatBtn.anchorMax = new Vector2(0f, 1f);
        viewFormatBtn.pivot = new Vector2(0f, 1f);
        viewFormatBtn.sizeDelta = new Vector2(150f, 26f);
        PositionViewFormatButton();
        viewFormatLabel = b.GetComponentInChildren<TMP_Text>();
        if (viewFormatLabel != null) viewFormatLabel.fontSize = UITheme.SmallSize;
        UpdateViewFormatLabel();
    }

    /// Park the View button at the TOP of the map, immediately to the right of the tab strip.
    ///
    /// It used to sit UNDER the strip, and the strip is a VerticalLayoutGroup that grows with the
    /// number of moons — so on a four-moon giant the button floated a third of the way down the map,
    /// over the terrain (that is the "View: Moons Above" hanging mid-left in the report's screenshot).
    /// Beside the strip its position no longer depends on how many tabs there are: the strip is one
    /// planet tab wide whatever it holds, so the button is always at the same spot, top-left, next to
    /// the map toggles it belongs with. Kept as a method because the strip's width is a layout fact.
    void PositionViewFormatButton()
    {
        if (viewFormatBtn == null) return;
        float stripWidth = Mathf.Max(PlanetTabSize,
                                     moonTabStrip != null ? moonTabStrip.rect.width : 0f);
        viewFormatBtn.anchoredPosition = new Vector2(6f + stripWidth + 8f, -6f);
    }

    void CycleMapLayout()
    {
        mapLayout = (MapLayout)(((int)mapLayout + 1) % 4);
        SimpleAudio.Instance?.PlayTick();
        UpdateViewFormatLabel();
        LayoutPanes();
    }

    void UpdateViewFormatLabel()
    {
        if (viewFormatLabel == null) return;
        string name = mapLayout switch
        {
            MapLayout.MoonsAbove => "Moons Above",
            MapLayout.MoonsBelow => "Moons Below",
            MapLayout.MoonsSplit => "Moons Split",
            MapLayout.MoonsSide  => "Moons Beside",
            _ => "Map View",
        };
        viewFormatLabel.text = $"View: {name}";
    }

    // Arrange the open panes according to the current map-view FORMAT (cycled by the Change Map View
    // button), or give the maximised one the whole area. Every format keeps the planet as the large map and
    // lays the moons out around it. This is the ONLY thing that sizes a pane's frame; each pane's view is
    // relative to its frame (PANE VIEWS), so a reflow keeps what every pane was showing.
    void LayoutPanes()
    {
        if (gridHolder == null) return;
        if (maximised != null && !openMaps.Contains(maximised)) maximised = null;
        RebuildMoonPanes();

        int k = openMaps.Count;
        bool hostOpen = HostOpen;
        if (hostViewport != null) hostViewport.gameObject.SetActive(HostShown);
        if (emptyHint != null) emptyHint.gameObject.SetActive(k == 0);
        if (viewFormatBtn != null) viewFormatBtn.gameObject.SetActive(k > 0 && maximised == null);
        if (k == 0) { RefreshPaneChrome(); KeepControlsOnTop(); return; }

        var area = gridHolder.rect;
        float W = area.width, H = area.height;
        if (W < 1f || H < 1f) { KeepControlsOnTop(); return; }

        // The open moons, in the order their tabs were opened.
        var moons = new List<CelestialBody>();
        foreach (var b in openMaps) if (b != body) moons.Add(b);
        int n = moons.Count;

        if (maximised != null)
        {
            foreach (var kv in moonFrame)
                if (kv.Value != null && kv.Key != maximised) kv.Value.gameObject.SetActive(false);
            var full = new Rect(0f, 0f, W, H);
            if (maximised == body) PlaceHost(full);
            else if (moonFrame.TryGetValue(maximised, out var mf) && mf != null) { PlaceFrame(mf, full); ApplyView(maximised); }
        }
        else if (!hostOpen) LayoutMoonsNoPlanet(moons, W, H);
        else if (n == 0) PlaceHost(new Rect(0f, 0f, W, H));   // planet only — fills the area
        else switch (mapLayout)
        {
            case MapLayout.MoonsBelow:
            {
                float rowH = H * MoonRowFrac;
                LayoutMoonRow(moons, new Rect(0f, 0f, W, rowH));
                PlaceHost(new Rect(0f, rowH, W, H - rowH));
                break;
            }
            case MapLayout.MoonsSide:
            {
                float colW = W * SideColFrac;
                PlaceHost(new Rect(0f, 0f, W - colW, H));
                LayoutMoonColumn(moons, new Rect(W - colW, 0f, colW, H));
                break;
            }
            case MapLayout.MoonsSplit:
            {
                int topN = (n + 1) / 2;                          // ceil: the top row gets the extra one
                var top = moons.GetRange(0, topN);
                var bot = moons.GetRange(topN, n - topN);
                float rowH = H * SplitRowFrac;
                bool hasBot = bot.Count > 0;
                float planetY = hasBot ? rowH : 0f;
                float planetH = H - rowH - (hasBot ? rowH : 0f);   // top row is always present (topN >= 1)
                PlaceHost(new Rect(0f, planetY, W, planetH));
                LayoutMoonRow(top, new Rect(0f, H - rowH, W, rowH));
                if (hasBot) LayoutMoonRow(bot, new Rect(0f, 0f, W, rowH));
                break;
            }
            default: // MoonsAbove
            {
                float rowH = H * MoonRowFrac;
                PlaceHost(new Rect(0f, 0f, W, H - rowH));
                LayoutMoonRow(moons, new Rect(0f, H - rowH, W, rowH));
                break;
            }
        }

        DrawSelectionMarker();
        RefreshPaneChrome();
        KeepControlsOnTop();
    }

    // With the planet closed, the moons fill the whole area themselves, matching the format's spirit: a
    // single row (Above/Below), two rows top+bottom (Split), or a single column (Beside).
    void LayoutMoonsNoPlanet(List<CelestialBody> moons, float W, float H)
    {
        int n = moons.Count;
        if (n == 0) return;
        switch (mapLayout)
        {
            case MapLayout.MoonsSplit:
            {
                int topN = (n + 1) / 2;
                var top = moons.GetRange(0, topN);
                var bot = moons.GetRange(topN, n - topN);
                if (bot.Count == 0) LayoutMoonRow(top, new Rect(0f, 0f, W, H));
                else
                {
                    LayoutMoonRow(top, new Rect(0f, H * 0.5f, W, H * 0.5f));
                    LayoutMoonRow(bot, new Rect(0f, 0f, W, H * 0.5f));
                }
                break;
            }
            case MapLayout.MoonsSide:
                LayoutMoonColumn(moons, new Rect(0f, 0f, W, H));
                break;
            default:
                LayoutMoonRow(moons, new Rect(0f, 0f, W, H));
                break;
        }
    }

    void PlaceHost(Rect r) { PlaceFrame(hostViewport, r); ApplyView(body); }

    // Moons side by side across a region, column widths proportional to each moon's aspect (w/h) so a wide
    // moon gets a wider column; the row fills the region exactly (last column absorbs rounding).
    void LayoutMoonRow(List<CelestialBody> moons, Rect region)
    {
        int n = moons.Count;
        if (n == 0) return;
        float total = 0f;
        for (int i = 0; i < n; i++) total += MoonAspect(moons[i]);
        if (total < 0.001f) total = n;

        float x = region.x;
        for (int i = 0; i < n; i++)
        {
            var m = moons[i];
            float cw = (i == n - 1) ? region.x + region.width - x : region.width * (MoonAspect(m) / total);
            if (moonFrame.TryGetValue(m, out var f) && f != null)
            {
                PlaceFrame(f, new Rect(x, region.y, cw, region.height));
                ApplyView(m);
            }
            x += cw;
        }
    }

    // Moons stacked top-to-bottom in a region, row heights proportional to each moon's INVERSE aspect (h/w)
    // so a tall moon gets a taller row; the column fills the region exactly (last row absorbs rounding).
    void LayoutMoonColumn(List<CelestialBody> moons, Rect region)
    {
        int n = moons.Count;
        if (n == 0) return;
        float total = 0f;
        for (int i = 0; i < n; i++) total += 1f / MoonAspect(moons[i]);
        if (total < 0.001f) total = n;

        float used = 0f;
        for (int i = 0; i < n; i++)
        {
            var m = moons[i];
            float ch = (i == n - 1) ? region.height - used : region.height * ((1f / MoonAspect(m)) / total);
            float y = region.y + region.height - used - ch;   // first moon at the top
            if (moonFrame.TryGetValue(m, out var f) && f != null)
            {
                PlaceFrame(f, new Rect(region.x, y, region.width, ch));
                ApplyView(m);
            }
            used += ch;
        }
    }

    // A body's surface aspect ratio (width / height), clamped to a sane band so one freakishly long map
    // can't starve the others of column width (or height, when stacked).
    static float MoonAspect(CelestialBody b)
    {
        if (b?.surface == null || b.surface.height < 1) return 1.5f;
        return Mathf.Clamp(b.surface.width / (float)b.surface.height, 0.5f, 3f);
    }

    // The floating controls (index bar, shortcut column, view-format button, tab strip) have to stay above the panes, which
    // are (re)ordered as tabs open and close.
    void KeepControlsOnTop()
    {
        // The index bar and the shortcut column are furniture of the map WINDOW and must sit above every
        // pane, including moon panes laid out after them.
        if (hostIndexBar != null) hostIndexBar.transform.SetAsLastSibling();
        if (shortcutBar != null) shortcutBar.SetAsLastSibling();
        if (viewFormatBtn != null) viewFormatBtn.SetAsLastSibling();
        if (moonTabStrip != null) moonTabStrip.SetAsLastSibling();
    }

    // Is the point over one of the controls that float ON TOP of the maps — the tab strip, the View button,
    // a pane's corner controls, the index bar, the shortcut column, the building card, or a confirm panel?
    // The panes' zoom, pan, hover and both brushes go by geometry rather than raycasts, so every one of
    // them asks this first; otherwise pressing a button that overlays a map would also move or paint it.
    // ONE list, where there used to be two that had drifted apart (the wheel zoomed the planet through
    // the index bar; a press on a confirm panel could start a moon drag).
    bool OverMapChrome(Vector2 p)
    {
        if (Showing(viewFormatBtn, p) || Showing(moonTabStrip, p)) return true;
        if (OverPaneControls(p)) return true;
        if (IndexIconBar.PointerOverAny(p) || PointerOverShortcuts(p)) return true;
        if (gridPopup != null && gridPopup.Covers(p)) return true;
        if (gridBadges != null && gridBadges.Covers(p)) return true;
        // Placement Mode's Confirm/Cancel panel sits ON the map, directly under the shape it is asking
        // about — without this, pressing Confirm would also paint the cell behind the button.
        if (Showing(confirmPanel, p) || Showing(placePanel, p) || Showing(demolishPanel, p)) return true;
        return false;
    }

    static bool Showing(RectTransform rt, Vector2 p)
        => rt != null && rt.gameObject.activeInHierarchy && RectTransformUtility.RectangleContainsScreenPoint(rt, p, null);

    // Place a frame into a grid cell, inset by the hairline gap so the themed background reads as thin grout
    // rather than dead space. Cells are gridHolder-local, origin bottom-left; the frame is centre-pivoted so
    // its content's centre-relative pan lines up with a cursor point measured against the frame (the same
    // relationship the host map has with hostViewport).
    void PlaceFrame(RectTransform f, Rect cell)
    {
        f.anchorMin = f.anchorMax = new Vector2(0f, 0f);
        f.pivot = new Vector2(0.5f, 0.5f);
        f.sizeDelta = new Vector2(Mathf.Max(1f, cell.width - PaneGap), Mathf.Max(1f, cell.height - PaneGap));
        f.anchoredPosition = new Vector2(cell.x + cell.width * 0.5f, cell.y + cell.height * 0.5f);
        f.gameObject.SetActive(true);
    }

    // Bring the moon frames in line with the open set: build one for each open moon that lacks one, destroy
    // any whose tab was closed. The planet is not a moon frame — it uses hostViewport / mapRT.
    void RebuildMoonPanes()
    {
        bool addedPane = false;
        List<CelestialBody> stale = null;
        foreach (var kv in moonFrame)
            if (!openMaps.Contains(kv.Key)) (stale ??= new List<CelestialBody>()).Add(kv.Key);
        if (stale != null)
            foreach (var m in stale)
            {
                if (moonFrame.TryGetValue(m, out var f) && f != null) Destroy(f.gameObject);
                if (moonTex.TryGetValue(m, out var t) && t != null) Destroy(t);
                // Same reasoning as ClearMoonPanes: the fog image dies with the frame, its texture does
                // not belong to a GameObject and has to go by hand or it leaks per closed tab.
                if (moonFogTex.TryGetValue(m, out var ft) && ft != null) Destroy(ft);
                if (moonOverlayTex.TryGetValue(m, out var ot) && ot != null) Destroy(ot);
                moonFrame.Remove(m); moonImg.Remove(m); moonTex.Remove(m);
                moonFog.Remove(m); moonFogTex.Remove(m);
                moonOverlay.Remove(m); moonOverlayTex.Remove(m); moonOverlayPx.Remove(m);
                moonChrome.Remove(m);
            }

        foreach (var m in openMaps)
        {
            if (m == body || moonFrame.ContainsKey(m)) continue;

            var frame = UIFactory.NewUI(moonLayer, "MoonFrame").GetComponent<RectTransform>();
            frame.gameObject.AddComponent<RectMask2D>();
            AddPaneBackdrop(frame);   // first, so the map draws over it

            var contentGO = UIFactory.NewUI(NewMapClip(frame), "MoonMap");
            var img = contentGO.AddComponent<RawImage>();
            img.raycastTarget = true;   // a click on a moon map is UI, not a click-away that closes the window
            // TEXTURED, like the host planet's map — this is a real scrollable map of a real world that
            // the player pans, zooms and builds on, not a thumbnail. It used to take the flat build,
            // which meant a moon's ground was untextured beside a planet's textured ground in the same
            // window, and the difference read as the moon having failed to load rather than as two
            // renderers.
            //
            // A smaller texel budget than the host's, because a moon pane is a fraction of the window:
            // it still buys the art at full resolution on the moon-sized grids that matter, and it stops
            // three open moons costing more memory than the planet they orbit.
            Texture2D tex = m.surface != null
                ? SurfaceTextureRenderer.BuildGridTextured(m, MoonPaneTexelBudget)
                : null;
            img.texture = tex;
            if (tex == null) img.color = new Color(0.10f, 0.12f, 0.16f, 1f);
            var crt = img.rectTransform;
            crt.anchorMin = crt.anchorMax = new Vector2(0.5f, 0.5f);
            crt.pivot = new Vector2(0.5f, 0.5f);
            crt.anchoredPosition = Vector2.zero;

            // ---- THE SAME BLACKOUT THE HOST GETS ----
            //
            // A moon is surveyed exactly as a planet is, so an unsurveyed moon has to be exactly as
            // blank. Without its own mask layer a moon pane sat there showing every coastline of a world
            // nobody had been to, beside a host planet correctly blacked out — and the pane is the same
            // scrollable map, so it gave away everything the host's mask was protecting.
            //
            // A child of the map image, stretched over it, so it pans and zooms with the terrain for free.
            // ---- ITS INDEX OVERLAY (2026-10-09) ----
            // The one index bar switches every index on the planet and its moons together, so each moon
            // pane paints its own world's highlights here — the same drawing as the host's, on the
            // moon's own survey. Below the fog, exactly like the host's overlay.
            var movGO = UIFactory.NewUI(crt, "MoonIndex");
            var mov = movGO.AddComponent<RawImage>();
            UIFactory.Stretch(mov.rectTransform);
            mov.raycastTarget = false;
            movGO.SetActive(false);
            moonOverlay[m] = mov;

            var fogGO = UIFactory.NewUI(crt, "MoonFog");
            var mfog = fogGO.AddComponent<RawImage>();
            UIFactory.Stretch(mfog.rectTransform);
            mfog.raycastTarget = false;
            fogGO.SetActive(false);

            // NO PER-MOON INDEX BAR any more (2026-10-09): the one bar inside the top right of the map
            // window toggles every index on the planet and all its moons together (IndexIconBar).

            moonFrame[m] = frame; moonImg[m] = img; moonTex[m] = tex; moonFog[m] = mfog;
            // Border and corner controls last, over the map. The view itself survives the pane: it lives
            // in `views`, so a moon closed and reopened comes back as it was left.
            var paneBody = m;
            moonChrome[m] = BuildPaneChrome(frame, () => paneBody);
            // The moon's own survey: scan lines + block frames on its map, and its progress strip.
            SurveyMapScan.Attach(crt, () => paneBody, true);
            SurveyPaneStrip.Attach(frame, () => paneBody);
            addedPane = true;
        }
        // A freshly built pane starts blank; paint its highlights now rather than waiting for the next
        // change to the window's signature.
        if (addedPane) RefreshMoonOverlays();
    }

    void ClearMoonPanes()
    {
        foreach (var kv in moonFrame) if (kv.Value != null) Destroy(kv.Value.gameObject);
        foreach (var kv in moonTex) if (kv.Value != null) Destroy(kv.Value);
        // The fog IMAGE is a child of the frame and dies with it; its TEXTURE is not owned by any
        // GameObject and leaks one per moon per world change if it is not destroyed here by hand.
        foreach (var kv in moonFogTex) if (kv.Value != null) Destroy(kv.Value);
        foreach (var kv in moonOverlayTex) if (kv.Value != null) Destroy(kv.Value);
        moonFrame.Clear(); moonImg.Clear(); moonTex.Clear();
        moonFog.Clear(); moonFogTex.Clear();
        moonOverlay.Clear(); moonOverlayTex.Clear(); moonOverlayPx.Clear();
        moonOverlayKey.Clear(); moonOverlayExpires.Clear();
        moonChrome.Clear();
    }

    // ---- Moon index overlays ----
    readonly Dictionary<CelestialBody, RawImage> moonOverlay = new Dictionary<CelestialBody, RawImage>();
    readonly Dictionary<CelestialBody, Texture2D> moonOverlayTex = new Dictionary<CelestialBody, Texture2D>();
    readonly List<SurfaceIndexKind> moonKinds = new List<SurfaceIndexKind>();
    readonly Dictionary<CelestialBody, Color32[]> moonOverlayPx = new Dictionary<CelestialBody, Color32[]>();
    readonly Dictionary<CelestialBody, long> moonOverlayKey = new Dictionary<CelestialBody, long>();
    readonly Dictionary<CelestialBody, float> moonOverlayExpires = new Dictionary<CelestialBody, float>();

    /// Paint each open moon pane's index highlights from that moon's own toggles and survey. Called with
    /// the host's overlay refresh, which the shared toggles already drive.
    void RefreshMoonOverlays()
    {
        foreach (var kv in moonOverlay)
        {
            var m = kv.Key; var img = kv.Value;
            if (m == null || img == null) continue;
            IndexToggles.Active(m, moonKinds);
            // 2026-12-14: the Tectonic Plates view rides along on moons with plates, like the indexes do.
            bool moonPlates = m.surface != null && IndexToggles.PlatesOn(m) && IndexToggles.PlatesAvailable(m);
            bool show = (moonKinds.Count > 0 || moonPlates) && m.surface != null;
            img.gameObject.SetActive(show);
            if (!show) continue;

            int w = m.surface.width, h = m.surface.height;
            // Moons are small grids, and a pane is a fraction of the window: eighths are plenty.
            int sub = Mathf.Min(OverlaySub(w, h), 8);
            int tw = w * sub, th = h * sub;
            bool fresh = false;
            if (!moonOverlayTex.TryGetValue(m, out var tex) || tex == null || tex.width != tw || tex.height != th)
            {
                if (tex != null) Destroy(tex);
                tex = new Texture2D(tw, th, TextureFormat.RGBA32, false)
                { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
                moonOverlayTex[m] = tex;
                fresh = true;
            }

            // The host's rule (RefreshIndexOverlay): an unchanged set of fully surveyed indexes on the same
            // moon is not repainted on every Rebuild, and the cache lapses after a few seconds so slow
            // changes to the ground still arrive at the next one.
            for (int i = 0; i < moonKinds.Count; i++) SurfaceIndex.Values(m, moonKinds[i]);   // see the host's note
            long key = 1469598103934665603L;
            key = KeyMix(key, tw); key = KeyMix(key, th); key = KeyMix(key, GameMode.DevMode ? 1 : 0);
            key = KeyMix(key, SurfaceIndex.DataVersion);
            key = KeyMix(key, moonPlates ? 7 : 3); key = KeyMix(key, (int)bestSpotKind + 100);   // 2026-12-14
            bool settled = true;
            for (int i = 0; i < moonKinds.Count; i++)
            {
                key = KeyMix(key, (int)moonKinds[i]);
                if (!Survey.RevealOf(m, moonKinds[i]).complete) settled = false;
            }
            if (!fresh && settled && moonOverlayKey.TryGetValue(m, out var had) && had == key
                && moonOverlayExpires.TryGetValue(m, out var until) && Time.unscaledTime < until)
            {
                img.texture = tex;
                continue;
            }
            moonOverlayKey[m] = settled ? key : 0;
            moonOverlayExpires[m] = Time.unscaledTime + 5f;
            // One buffer per moon, cleared rather than reallocated — the host does the same with overlayPx.
            if (!moonOverlayPx.TryGetValue(m, out var px) || px == null || px.Length != tw * th)
                moonOverlayPx[m] = px = new Color32[tw * th];
            else System.Array.Clear(px, 0, px.Length);
            for (int i = 0; i < moonKinds.Count; i++) PaintIndexInto(m, moonKinds[i], px, tw, th, sub);
            if (moonPlates) PaintPlatesInto(m, px, tw, th, sub);
            tex.SetPixels32(px);
            tex.Apply();
            img.texture = tex;
        }
    }

    /// Same rule as the host map: wrapping only means something once the map is at least as wide as the
    /// frame showing it. Below that the whole moon already fits and there is no edge to run off.
    static bool PaneWrapEnabled(Rect frame, Vector2 size)
        => size.x > 0.5f;

    // ---- Endless east-west scrolling at every zoom (2026-12-09) -------------------------------------
    //
    // THE PORTHOLE. Each map sits in a clip (a RectMask2D) the same size as its pane. When the map is
    // narrower than the pane — the whole-world fit — the clip's left/right padding crops it to exactly one
    // world wide, so scrolling spins the planet inside its box instead of sliding a second copy in beside
    // it. Padding is a property write on an existing mask: no extra draw, no texture work.
    //
    // THE COPY UNDER THE CURSOR. The visible strip is never wider than one world, so the real map plus ONE
    // mirror always covers it. Which of the two is the "real" one is free, since the world repeats: the
    // host map is placed as whichever copy the cursor is over (HostCopyFor). Everything that is not
    // mirrored — hover frame, held-piece ghost, placement guides, markers, popups — therefore always lies
    // under the pointer, and crossing the seam just moves the map by exactly one world, which looks
    // identical. Cost: one comparison a frame (RefreshHostCopy) and a re-position when it changes.

    /// A stretched child of `frame` with its own RectMask2D, to hold a map and crop it (SetPorthole).
    static RectTransform NewMapClip(RectTransform frame)
    {
        var clip = UIFactory.NewUI(frame, "MapClip").GetComponent<RectTransform>();
        UIFactory.Stretch(clip);
        clip.gameObject.AddComponent<RectMask2D>();
        return clip;
    }

    /// Crop the clip around `content` to one map width when the map is narrower than its frame.
    static void SetPorthole(RectTransform content, Rect fr, Vector2 size)
    {
        if (content == null) return;
        var clip = content.parent != null ? content.parent.GetComponent<RectMask2D>() : null;
        if (clip == null) return;
        // Ceil, not Floor: the strip shown must never be wider than one world, or the map plus its single
        // mirror leaves a sub-pixel sliver of backdrop at the edge away from the mirror (at Fit, pos.x == 0).
        float pad = Mathf.Max(0f, Mathf.Ceil((fr.width - size.x) * 0.5f));
        var cur = clip.padding;
        if (!Mathf.Approximately(cur.x, pad) || !Mathf.Approximately(cur.z, pad) || cur.y != 0f || cur.w != 0f)
            clip.padding = new Vector4(pad, 0f, pad, 0f);
    }

    /// Is the screen point inside the visible (un-cropped) part of the clip that holds `mapRect`?
    static bool InsidePorthole(RectTransform mapRect, Vector2 screenPos, Camera cam)
    {
        var clipRT = mapRect.parent as RectTransform;
        if (clipRT == null) return true;
        var clip = clipRT.GetComponent<RectMask2D>();
        if (clip == null) return true;
        var pad = clip.padding;
        if (pad.x <= 0f && pad.z <= 0f) return true;
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(clipRT, screenPos, cam, out Vector2 lp)) return false;
        var r = clipRT.rect;
        return lp.x >= r.xMin + pad.x && lp.x <= r.xMax - pad.z;
    }

    /// Which copy (-1, 0, +1 world widths from `baseX`) the host map should be drawn as: the one under
    /// the cursor when it is over the map, otherwise the last one chosen if it still covers the middle
    /// of the pane, otherwise the base copy.
    int HostCopyFor(float baseX, float mapW)
    {
        if (mapW < 1f || hostViewport == null || !WrapEnabled) { wrapCopy = 0; return 0; }
        if (PointerOverHostMap() && !OverMapChrome(Input.mousePosition)
            && RectTransformUtility.ScreenPointToLocalPointInRectangle(hostViewport, Input.mousePosition, null, out Vector2 lp))
        {
            // hostViewport and mapRT share a centre (mapRT is centre-anchored in a clip that stretches
            // to the viewport), so local x is directly comparable with the map's anchored x.
            wrapCopy = CopyAt(lp.x, baseX, mapW);
        }
        else if (Mathf.Abs(baseX + wrapCopy * mapW) > mapW * 0.5f + 0.5f)
            wrapCopy = 0;
        return wrapCopy;
    }

    /// Once a frame: if the cursor has crossed onto the other copy of the world, re-place the map.
    void RefreshHostCopy()
    {
        if (body == null || mapRT == null || !HostShown || !WrapEnabled || !PointerOverHostMap()) return;
        // Over a Confirm / placement panel or other chrome floating on the map, the cursor is not on the
        // ground: keep the copy, or reaching for a panel that straddles the seam would flip the map one
        // world over and the panel (re-placed from mapPan every frame) would jump out from under it.
        if (OverMapChrome(Input.mousePosition)) return;
        float w = mapRT.sizeDelta.x;
        if (w < 1f) return;
        float baseX = mapRT.anchoredPosition.x - wrapCopy * w;
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(hostViewport, Input.mousePosition, null, out Vector2 lp)) return;
        if (CopyAt(lp.x, baseX, w) != wrapCopy) ApplyView(body);
    }

    /// The copy of the world whose span holds local x `lx`, with `lx` first held inside the visible strip
    /// (never wider than one world): that keeps the chosen copy within one world of the pane's centre,
    /// which is what lets the single mirror always cover the rest.
    int CopyAt(float lx, float baseX, float mapW)
    {
        float half = Mathf.Min(hostViewport.rect.width, mapW) * 0.5f;
        lx = Mathf.Clamp(lx, -half, half);
        return Mathf.Clamp(Mathf.RoundToInt((lx - baseX) / mapW), -1, 1);
    }

    /// Give a moon's map the same two wrap mirrors the host map has, and keep them in step.
    ///
    /// Terrain only — a moon pane draws no structures, ghost or markers, so unlike the host there is
    /// nothing else to mirror. Idempotent: it creates the mirrors on first call and thereafter just
    /// re-syncs them, so ApplyView can call it unconditionally.
    void SyncMoonMirrors(RawImage img, Rect frame, CelestialBody moon)
    {
        if (img == null) return;
        var rt = img.rectTransform;
        // A cube-sphere moon's atlas does not wrap: no mirrors.
        bool on = PaneWrapEnabled(frame, rt.sizeDelta) && !(moon != null && SphereGrid.IsCube(moon.surface));

        // THE WHOLE STACK, NOT JUST THE GROUND (2026-10-11). A mirror used to copy only the terrain, so
        // scrolling a moon across its seam showed the index highlights vanishing off one side and
        // popping in on the other ("there is a visible seam"), and an unsurveyed moon's coastlines
        // showed through on the mirrored half because the fog was not copied either. Each mirror now
        // carries the same three layers as the real map, in the same order: ground, index, fog.
        var srcIndex = rt.Find("MoonIndex")?.GetComponent<RawImage>();
        var srcFog = rt.Find("MoonFog")?.GetComponent<RawImage>();

        for (int i = 0; i < 2; i++)
        {
            string nm = i == 0 ? "WrapL" : "WrapR";
            var child = rt.Find(nm) as RectTransform;
            if (child == null)
            {
                if (!on) continue;                       // don't build mirrors a map will never need
                child = UIFactory.NewUI(rt, nm).GetComponent<RectTransform>();
                UIFactory.Stretch(child);
                var ri = child.gameObject.AddComponent<RawImage>();
                ri.raycastTarget = false;                // moon panes are viewers, not build surfaces
                foreach (var layer in new[] { "Index", "Fog" })
                {
                    var l = UIFactory.NewUI(child, layer).AddComponent<RawImage>();
                    UIFactory.Stretch(l.rectTransform);
                    l.raycastTarget = false;
                    l.gameObject.SetActive(false);
                }
            }

            var mi = child.GetComponent<RawImage>();
            if (child.gameObject.activeSelf != on) child.gameObject.SetActive(on);
            if (!on) continue;

            float dx = i == 0 ? -rt.rect.width : rt.rect.width;
            child.offsetMin = new Vector2(dx, 0f);
            child.offsetMax = new Vector2(dx, 0f);
            if (mi != null) { mi.texture = img.texture; mi.color = img.color; }
            CopyLayer(child.Find("Index")?.GetComponent<RawImage>(), srcIndex);
            CopyLayer(child.Find("Fog")?.GetComponent<RawImage>(), srcFog);
        }
    }

    /// Make a mirror layer show exactly what its source shows, or nothing when the source is hidden.
    static void CopyLayer(RawImage dst, RawImage src)
    {
        if (dst == null) return;
        bool show = src != null && src.gameObject.activeSelf && src.texture != null;
        if (dst.gameObject.activeSelf != show) dst.gameObject.SetActive(show);
        if (!show) return;
        dst.texture = src.texture;
        dst.color = src.color;
        dst.uvRect = src.uvRect;
    }

    // ---- Small helpers, matching the Inspector's vocabulary ----
    void Header(string t) => UIFactory.WrapText(sidePanel, $"<b>{t}</b>", UITheme.SmallSize, UITheme.Accent);
    void Note(string t) => UIFactory.WrapText(sidePanel, t, UITheme.SmallSize, UITheme.SubText);
    void Note(Transform p, string t) => UIFactory.WrapText(p, t, UITheme.SmallSize, UITheme.SubText);

    Transform Card()
    {
        var card = UIFactory.Panel(sidePanel, "Card", UITheme.RowBg);
        var vlg = card.gameObject.AddComponent<VerticalLayoutGroup>();
        vlg.padding = new RectOffset(6, 6, 5, 5); vlg.spacing = 2;
        vlg.childControlWidth = true; vlg.childControlHeight = true; vlg.childForceExpandWidth = true;
        var fit = card.gameObject.AddComponent<ContentSizeFitter>();
        fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        return card.transform;
    }

    void Stat(Transform parent, string label, System.Func<string> value)
    {
        var t = UIFactory.WrapText(parent, "", UITheme.SmallSize, UITheme.Text);
        live.Text(t, () => $"<color=#9FB4C8>{label}:</color> {value()}");
    }

    // A progress bar bound to live values. Same shape as InspectorWindow's, but this window is a
    // separate class — it can't borrow that one, and the health bars in the infrastructure list need it.
    Image Bar(Transform parent, System.Func<(float t, string text, Color color)> eval)
    {
        var holder = UIFactory.NewUI(parent, "Bar");
        UIFactory.AddLayout(holder, 14);
        var track = UIFactory.Panel(holder.transform, "Track", UITheme.TrackBg);
        UIFactory.Stretch(track.rectTransform);
        var fill = UIFactory.Panel(track.transform, "Fill", UITheme.Good);
        var frt = fill.rectTransform;
        frt.anchorMin = new Vector2(0, 0); frt.anchorMax = new Vector2(0, 1);
        frt.offsetMin = Vector2.zero; frt.offsetMax = Vector2.zero;
        var label = UIFactory.Text(holder.transform, "", UITheme.SmallSize, UITheme.Text, TextAlignmentOptions.Center);
        UIFactory.Stretch(label.rectTransform);
        live.Bar(fill, eval, label);
        return fill;
    }
}

// Turns clicks on the map into grid placements. Hover is POLLED by the window each frame rather than
// handled here: IPointerMoveHandler dispatch depends on which input module the project uses, and the
// ghost following the cursor is far too central to this screen to hang on that.
public class SurfaceGridProbe : MonoBehaviour, IPointerClickHandler
{
    PlanetViewWindow window;
    RectTransform mapRT;

    public void Init(PlanetViewWindow w, RectTransform rt) { window = w; mapRT = rt; }

    public void OnPointerClick(PointerEventData e)
    {
        // Right-click is rotation, handled in the window's Update so it works off the map too.
        if (e.button != PointerEventData.InputButton.Left) return;
        if (window != null && window.ScreenToCell(e.position, e.pressEventCamera, out int x, out int y))
            window.OnGridClick(x, y);
    }
}

// A map tab's clicks, with the click COUNT, so a double-click (focus) can be told from a click (show or
// hide). The input module only counts a second click against the same object as the first, which is why
// the window retints its tabs on a toggle instead of rebuilding them.
public class MapTabClicks : MonoBehaviour, IPointerClickHandler
{
    public System.Action<int> onClick;

    public void OnPointerClick(PointerEventData e)
    {
        if (e.button != PointerEventData.InputButton.Left) return;
        onClick?.Invoke(e.clickCount);
    }
}

// Hovering a moon tab shows its name and a description of the kind of moon it is, anchored the same way
// as the tile hover-info window (Raptok's follow-up request). `CelestialBodyType` has no moon sub-types
// (a moon is just `Moon`), so the "kind" is read off the moon's own generated terrain — its most common
// biome — rather than inventing a new taxonomy or asset.
public class MoonTabHover : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    public CelestialBody moon;

    RectTransform rt, borderLight;
    Outline outline;
    bool hover;
    float t;

    static readonly Color Spark = new Color(0.88f, 0.97f, 1.00f, 1.00f);    // the travelling light
    const float LapsPerSec = 0.55f;   // how fast the light circles the border
    const float HoverScale = 1.14f;

    void Awake()
    {
        rt = GetComponent<RectTransform>();

        // A standout border around the little terrain thumbnail, so a moon tab reads as its own thing.
        // Its COLOUR is set per-moon in Configure() (each tab a different, stable colour).
        outline = UIFactory.Ensure<Outline>(gameObject);
        outline.effectDistance = new Vector2(1.6f, -1.6f);
        outline.effectColor = new Color(0.55f, 0.85f, 1.00f, 0.95f);   // placeholder until Configure

        // A small bright light that travels the border clockwise — built once, moved every frame.
        var go = UIFactory.NewUI(rt, "BorderLight");
        borderLight = go.GetComponent<RectTransform>();
        borderLight.anchorMin = borderLight.anchorMax = new Vector2(0.5f, 0.5f);
        borderLight.pivot = new Vector2(0.5f, 0.5f);
        borderLight.sizeDelta = new Vector2(5f, 5f);
        var img = go.AddComponent<Image>();
        img.color = Spark;
        img.raycastTarget = false;
    }

    // Per-moon styling, applied once the moon is known (called right after the component is added, since
    // Awake runs before `moon` is set): a stable, well-spread border COLOUR and a different STARTING point
    // for the border light — so no two moon tabs share a colour or run their light in sync.
    public void Configure(CelestialBody m)
    {
        moon = m;
        t = Frac(Seed(m) * 0.37f + 0.13f);            // this tab's light starts at a different point
        if (outline != null) outline.effectColor = HueFor(m);
    }

    static float Seed(CelestialBody m)
    {
        float seed = m != null ? Mathf.Abs(m.terrainSeed) : 0f;
        if (seed <= 0.0001f && m != null && m.name != null) seed = Mathf.Abs(m.name.GetHashCode() % 9973);
        return seed;
    }

    /// This world's tab colour — a stable, well-spread hue per world (golden-ratio scatter). Public so the
    /// world's map PANE can wear the same colour on its border, and the two read as one thing.
    public static Color HueFor(CelestialBody m)
    {
        var c = Color.HSVToRGB(Frac(Seed(m) * 0.6180339887f), 0.6f, 1f);
        c.a = 0.95f;
        return c;
    }

    static float Frac(float v) => v - Mathf.Floor(v);

    void Update()
    {
        if (rt == null) return;

        // Clockwise around the border.
        t += Time.unscaledDeltaTime * LapsPerSec;
        if (borderLight != null) borderLight.anchoredPosition = Perimeter(Mathf.Repeat(t, 1f));

        // Hover: a subtle grow so the tab reads as clickable. localScale (not layout size) so it never
        // reflows the neighbours — the other tabs keep sitting neatly together.
        float target = hover ? HoverScale : 1f;
        float k = 1f - Mathf.Exp(-16f * Time.unscaledDeltaTime);
        rt.localScale = Vector3.Lerp(rt.localScale, Vector3.one * target, k);
    }

    // A point on the tab's border rectangle, clockwise from the top-left corner, `f` in [0,1).
    Vector2 Perimeter(float f)
    {
        var r = rt.rect;
        float hw = r.width * 0.5f - 2f, hh = r.height * 0.5f - 2f;
        if (hw < 1f || hh < 1f) return Vector2.zero;
        float eh = 2f * hw, ev = 2f * hh, per = 2f * (eh + ev);
        float d = f * per;
        if (d < eh) return new Vector2(-hw + d, hh);      // top    L -> R
        d -= eh;
        if (d < ev) return new Vector2(hw, hh - d);       // right  T -> B
        d -= ev;
        if (d < eh) return new Vector2(hw - d, -hh);      // bottom R -> L
        d -= eh;
        return new Vector2(-hw, -hh + d);                 // left   B -> T
    }

    public void OnPointerEnter(PointerEventData e)
    {
        hover = true;
        if (moon != null)
            MapHoverPanel.Instance.ShowAtCursor(Tooltip(moon)
                + "\n<size=10><color=#7E93A8>Click to show or hide \u00B7 double-click to focus</color></size>");
    }

    // Everything worth knowing about a world at a glance, so hovering its tab reads like a survey card:
    // what it IS, whether it could be lived on, how warm it runs, how big it is, what it's made of, and
    // whether anyone holds it yet. Detail is gated behind a survey (Dev Mode reveals all) — an unmapped
    // world says so honestly rather than inventing numbers. Used for the planet tab and the moon tabs.
    static string Tooltip(CelestialBody m)
    {
        if (m == null) return "An uncharted world.";
        var sb = new System.Text.StringBuilder();
        sb.Append($"<b>{m.name}</b>  <color=#7E93A8>{TerraformDiagnosis.Pretty(m)}</color>");

        if (!m.Surveyed)
        {
            sb.Append("\n<color=#9FB4C8>Unsurveyed</color> — survey to reveal details.");
            return sb.ToString();
        }

        sb.Append('\n').Append(Describe(m));

        // Habitability + whether it physically sits inside the star's habitable zone.
        string zone = m.isHabitable ? "in the habitable zone" : "outside the habitable zone";
        sb.Append($"\n<color=#9FB4C8>Habitability</color> {m.habitability:F0}%  <color=#7E93A8>({zone})</color>");

        // Temperature, tinted by the same gradient the map uses.
        float c = PlanetTemperature.BodyAverageCelsius(m);
        string tempHex = ColorUtility.ToHtmlStringRGB(PlanetTemperature.GradientColor(c));
        sb.Append($"\n<color=#9FB4C8>Temperature</color> <color=#{tempHex}>{PlanetTemperature.Label(c)}</color>");

        // How far it could be pushed toward livable for the CURRENT species.
        sb.Append($"\n<color=#9FB4C8>Terraformability</color> {m.terraformability:F0}%");

        // Surface extent and what it's made of.
        sb.Append($"\n<color=#9FB4C8>Mass</color> {MassWord(m.mass)}");
        string res = ResourceSummary(m.resources);
        if (res != null) sb.Append($"\n<color=#9FB4C8>Resources</color> {res}");

        // Who, if anyone, holds or lives here.
        if (m.settled && m.population > 0)
            sb.Append($"\n<color=#9FB4C8>Colony</color> {Population.Format(m.population)}");
        else if (m.owner != null)
            sb.Append($"\n<color=#9FB4C8>Claimed by</color> {FactionManager.OwnerName(m.owner)}");

        return sb.ToString();
    }

    static string SizeWord(int cells)
    {
        if (cells <= 0) return "unknown";
        if (cells < 24) return "small";
        if (cells < 40) return "medium";
        if (cells < 56) return "large";
        return "vast";
    }

    // MoonTabHover is its own class, so it needs its own copy of the Mass descriptor (mirrors
    // PlanetViewWindow.MassWord). Kept identical so a moon reads the same in the hover card as in the panel.
    static string MassWord(float mass)
    {
        // Against the Earth-relative scale: 1 IS Earth, so "Small" has to straddle it rather than sit
        // below it, and the old cuts (which assumed Earth was 2) called an Earth-mass world Small and a
        // 4-mass super-Earth Medium.
        string w = mass <= MassRules.AsteroidMax ? "Tiny"
                 : mass < 0.9f ? "Small"
                 : mass < 1.6f ? "Earth-sized"
                 : mass < 3f ? "Large"
                 : mass < WorldClassifier.GasGiantMassFloor ? "Super-Earth"
                 : "Giant";
        return $"{w} ({MassRules.Format(mass)})";
    }

    static string ResourceSummary(ResourceDeposit d)
    {
        if (d == null) return null;
        var parts = new List<string>();
        AddRes(parts, "Metal",  d.Get(ResourceType.Metal));
        AddRes(parts, "Energy", d.Get(ResourceType.Energy));
        AddRes(parts, "Water",  d.Get(ResourceType.Water));
        return parts.Count > 0 ? string.Join(", ", parts) : "none of note";
    }

    static void AddRes(List<string> parts, string name, float v)
    {
        if (v <= 0f) return;
        string grade = v >= 70f ? "rich" : v >= 35f ? "moderate" : "trace";
        parts.Add($"{name} <color=#7E93A8>({grade})</color>");
    }

    public void OnPointerExit(PointerEventData e)
    {
        hover = false;
        MapHoverPanel.Instance.Hide();
    }

    static string Describe(CelestialBody m)
    {
        if (m?.surface?.tiles == null) return "Uncharted — no surface survey yet.";

        var counts = new Dictionary<TerrainType, int>();
        int w = m.surface.width, h = m.surface.height;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                var t = m.surface.tiles[x, y].type;
                counts.TryGetValue(t, out int c);
                counts[t] = c + 1;
            }

        TerrainType dominant = TerrainType.Barren;
        int best = -1;
        foreach (var kv in counts) if (kv.Value > best) { best = kv.Value; dominant = kv.Key; }

        return $"{dominant} terrain — {TerrainColorMap.Describe(dominant)}";
    }
}


// The glow on a point of interest's ground: a slow breath at rest, and a hard fast pulse for a few
// seconds after the player clicks "Show on map" so the eye finds it immediately.
//
// Drives ONE CanvasGroup covering the whole site rather than tinting each tile. A colour write dirties
// a Graphic and forces a canvas re-batch; a couple of ruin fields is already ~40 tiles, and re-tinting
// all of them every frame on the canvas that also carries the side panel is a cost that only shows up
// once the map is busy. One alpha write per site does the same job.
public class SitePulse : MonoBehaviour
{
    PlanetViewWindow owner;
    PointOfInterest poi;
    CanvasGroup group;

    public void Init(PlanetViewWindow window, PointOfInterest site, CanvasGroup g)
    {
        owner = window; poi = site; group = g;
    }

    void Update()
    {
        if (group == null) return;

        // Unscaled, so a site keeps breathing while the game is paused — which is exactly when someone
        // is studying a map.
        bool emphasised = owner != null && owner.IsSitePulsing(poi);
        float speed = emphasised ? 7f : 1.6f;
        float depth = emphasised ? 0.38f : 0.10f;
        float mid = emphasised ? 0.78f : 0.62f;
        group.alpha = Mathf.Clamp01(mid + (Mathf.Sin(Time.unscaledTime * speed) - 0.5f) * depth);
    }
}

// Hovering a site's ground reports it, using the same text the list card carries so the map and the
// list can never say different things about the same place.
public class SiteHover : MonoBehaviour, UnityEngine.EventSystems.IPointerEnterHandler,
                                        UnityEngine.EventSystems.IPointerExitHandler
{
    PlanetViewWindow owner;
    PointOfInterest poi;

    public void Init(PlanetViewWindow window, PointOfInterest site) { owner = window; poi = site; }

    public void OnPointerEnter(UnityEngine.EventSystems.PointerEventData e)
    {
        if (owner == null || poi == null) return;
        string text = owner.SiteTooltip(poi);
        if (!string.IsNullOrEmpty(text)) TooltipManager.Instance?.ShowAtCursor(text);
    }

    public void OnPointerExit(UnityEngine.EventSystems.PointerEventData e) => TooltipManager.Instance?.Hide();

    // A destroyed object never gets OnPointerExit, and these are destroyed wholesale on every rebuild —
    // so without this the tooltip sticks on screen after a site is refreshed out from under the cursor.
    void OnDisable() { TooltipManager.Instance?.Hide(); }
}
