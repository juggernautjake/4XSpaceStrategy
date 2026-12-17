using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using TMPro;

// ============================================================================================
// THE INDEXES BECOME MAP FURNITURE
//
// An index used to be something you went and switched on in the Survey tab, one at a time, from a
// list of cards. Three things were wrong with that and they compound:
//
//   IT WAS SOMEWHERE ELSE. The question "where is the good ground" is asked WHILE looking at the
//   ground. Making the answer live in a different tab means leaving the thing you are asking about.
//
//   IT WAS ONE AT A TIME. Every real siting decision is a conjunction — a farm wants fertile soil AND
//   a grid connection, a geothermal plant wants heat AND somewhere to put it. One index at a time
//   turns that into memorising one map and then looking at another.
//
//   IT DID NOT SAY WHAT WAS AVAILABLE. A world with no water still showed a Water card.
//
// So the indexes are now a row of icons in the top right corner of the map itself. The icons ARE the
// buttons. Several can be up at once, and their highlights are allowed to overlap — which is why every
// highlight dropped to 40% opacity (see SurfaceIndex.HighlightAlphaMax): at the old 94% the top index
// simply painted over everything under it and a second overlay was worse than useless.
//
// ---- WHAT IS SHOWN, AND WHEN -----------------------------------------------------------------
//
// An icon appears only if the world HAS that index — no plates means no Geothermal button, not a
// Geothermal button that reports nothing — and only once a level-2 survey has reached it, or is
// reaching it right now. That second half matters: the icons appear one at a time as the science ship
// works through them, so the bar filling up IS the progress readout for a deep survey.
//
// An active icon is framed in a square of that index's own brightest colour, so which overlays are up
// is readable from the same glance that reads the map. Colour rather than a checkbox because the frame
// then also says WHICH of the overlapping washes belongs to which button.
//
// ---- WHY THE STATE IS PER WORLD AND NOT PER WINDOW ---------------------------------------------
//
// Because a moon pane and its host planet are two maps of two different worlds open at the same time,
// and "show me the minerals" is a question about a world rather than about a window. Keyed on the body
// means switching to a moon and back does not lose what was up, and the moon's own bar starts from its
// own state rather than inheriting the planet's.
// ============================================================================================

/// Which index overlays are up, per world.
public static class IndexToggles
{
    static readonly Dictionary<CelestialBody, HashSet<SurfaceIndexKind>> on =
        new Dictionary<CelestialBody, HashSet<SurfaceIndexKind>>();

    /// Fired whenever anything is toggled, so every open map can redraw without polling.
    public static System.Action OnChanged;

    /// Bumped on every change (2026-12-09), so something that switched an overlay on for the player
    /// (HydroAutoOverlay) can tell whether the player has touched the overlays since.
    public static int Version { get; private set; }

    public static bool IsOn(CelestialBody b, SurfaceIndexKind k)
        => b != null && on.TryGetValue(b, out var set) && set.Contains(k);

    public static void Toggle(CelestialBody b, SurfaceIndexKind k)
    {
        if (b == null || k == SurfaceIndexKind.None) return;
        if (!on.TryGetValue(b, out var set)) on[b] = set = new HashSet<SurfaceIndexKind>();
        if (!set.Remove(k)) set.Add(k);
        Version++;
        OnChanged?.Invoke();
    }

    /// Toggle an index on a planet AND all its moons together, keyed off the planet's state — the one
    /// switch the map's index bar and the Survey tab's cards both use (2026-10-09).
    public static void ToggleSystem(CelestialBody host, SurfaceIndexKind k)
    {
        if (host == null || k == SurfaceIndexKind.None) return;
        bool next = !IsOn(host, k);
        Set(host, k, next);
        if (host.moons != null)
            foreach (var m in host.moons) if (m != null) Set(m, k, next);
    }

    public static void Set(CelestialBody b, SurfaceIndexKind k, bool state)
    {
        if (b == null || k == SurfaceIndexKind.None) return;
        if (!on.TryGetValue(b, out var set)) on[b] = set = new HashSet<SurfaceIndexKind>();
        bool changed = state ? set.Add(k) : set.Remove(k);
        if (changed) { Version++; OnChanged?.Invoke(); }
    }

    /// Every index currently up on this world that is still legitimately available. Filtered on the
    /// way out rather than pruned on the way in, because availability CHANGES — an index becomes
    /// available part-way through a deep survey, and a world can be regenerated under a set that was
    /// switched on for the world it used to be.
    public static void Active(CelestialBody b, List<SurfaceIndexKind> into)
    {
        into.Clear();
        if (b == null || !on.TryGetValue(b, out var set)) return;
        // Canonical order, not hash order, so the compositing is deterministic: two overlapping washes
        // must not swap which one is on top between frames.
        foreach (var k in SurfaceIndex.All)
            if (set.Contains(k) && Available(b, k)) into.Add(k);
    }

    /// Should this world offer this index at all?
    ///
    /// Two gates, and they answer different questions. `Present` is about the WORLD — a dry rock has no
    /// hydrology and never will. The reveal is about the SURVEY — the ground is there, nobody has read
    /// it yet. Both have to pass, and the second is what makes the bar fill in as a science ship works.
    public static bool Available(CelestialBody b, SurfaceIndexKind k)
    {
        if (b == null || k == SurfaceIndexKind.None) return false;
        if (!SurfaceIndex.Present(b, k)) return false;
        return Survey.RevealOf(b, k).started;
    }

    // ============================================================================================
    // THE TECTONIC PLATES OVERLAY (2026-12-14, Index 2.0)
    //
    // Outline §7: "Tectonic plates: separate Voronoi-style overlay with pressure/shear." The plate lines
    // and push arrows used to come up only with the Geothermal index, drawn over its ramp. They still do;
    // this is the SEPARATE view on top of that — every plate washed in its own tint (the Voronoi cells the
    // plate map is grown from) and every boundary coloured by what it does: red where the plates are driven
    // together (pressure), blue where they pull apart (a rift), violet where they slide past (shear). Not
    // a SurfaceIndexKind: it is no building's index, it has no multiplier and no survey of its own, so it is
    // a plain per-world switch beside the index set and reuses OnChanged so every open map repaints.
    // ============================================================================================
    static readonly HashSet<CelestialBody> plates = new HashSet<CelestialBody>();

    public static bool PlatesOn(CelestialBody b) => b != null && plates.Contains(b);

    /// Can this world show plates: it has them, and the survey has started reading its crust (the
    /// Geothermal index — the plate map IS what that survey reveals), or Dev Mode.
    public static bool PlatesAvailable(CelestialBody b)
        => b?.surface != null && TectonicsMap.Active(b)
           && (GameMode.DevMode || (b.Surveyed && Survey.RevealOf(b, SurfaceIndexKind.Geothermal).started));

    /// The planet and its moons together, keyed off the planet, like ToggleSystem.
    public static void TogglePlatesSystem(CelestialBody host)
    {
        if (host == null) return;
        bool next = !PlatesOn(host);
        SetPlates(host, next);
        if (host.moons != null)
            foreach (var m in host.moons) if (m != null) SetPlates(m, next);
        Version++;
        OnChanged?.Invoke();
    }

    static void SetPlates(CelestialBody b, bool state)
    {
        if (state) plates.Add(b); else plates.Remove(b);
    }

    /// Forget everything. Called when a galaxy is replaced — the keys are bodies about to stop
    /// existing, and this dictionary would otherwise hold them alive.
    public static void ResetAll()
    {
        plates.Clear();
        on.Clear();
        Version++;
        OnChanged?.Invoke();
    }
}

/// A row of index toggle buttons pinned to the top right of one map.
///
/// Rebuilt rather than updated when the AVAILABLE set changes, and merely re-tinted when only the
/// active set does — a rebuild is cheap at six buttons and the alternative is a diffing pass nobody
/// will maintain, but re-tinting every frame is cheaper still and that is the common case.
public class IndexIconBar : MonoBehaviour
{
    CelestialBody body;
    RectTransform bar;

    // ============================================================================================
    // NESTED TOGGLES (2026-12-14, outline)
    //
    // "Natural Resources parent: Geothermal, Solar, Wind. Surface Ecology parent: Water and Fertility.
    // Toggles appear only if the index currently exists."
    //
    // Six buttons in one column was a list to read rather than a control to use, and the six are really
    // two questions plus one: "where is the energy" (heat, sun, wind), "what is the land like" (water,
    // fertility) and "where is the ore". So the column now holds a PARENT button per group and Mineral on
    // its own. Clicking a parent opens a row of its children to its LEFT (the column hugs the map's right
    // edge), clicking it again closes the row; the children are the same toggles as before. A parent is
    // shown only while at least one of its children is offered (Has, on an open world, revealed by the
    // survey), and only offered children appear in its row — so the twice-a-second availability re-check
    // keeps working under terraforming: water arriving on a dry world brings Surface Ecology with it.
    // A parent wears the frame of whichever of its children is on, so a collapsed group still says that
    // something inside it is showing. Open/closed is per bar (UI state, not a fact about a world).
    // ============================================================================================
    const int NoGroup = -1;
    static readonly string[] GroupNames = { "Natural Resources", "Surface Ecology" };
    static readonly SurfaceIndexKind[][] GroupKids =
    {
        new[] { SurfaceIndexKind.Geothermal, SurfaceIndexKind.Solar, SurfaceIndexKind.Wind },
        new[] { SurfaceIndexKind.Water, SurfaceIndexKind.Fertile },
    };
    readonly bool[] groupOpen = new bool[2];

    static int GroupOf(SurfaceIndexKind k)
    {
        for (int g = 0; g < GroupKids.Length; g++)
            for (int i = 0; i < GroupKids[g].Length; i++)
                if (GroupKids[g][i] == k) return g;
        return NoGroup;
    }

    /// One built button: an index toggle (`group` = NoGroup or the row it sits in), or a group parent.
    struct Built
    {
        public SurfaceIndexKind kind;
        public int group;
        public bool parent;
        public bool plates;    // the Tectonic Plates toggle (2026-12-14), not an index
        public Image frame, plate;
    }

    /// The Tectonic Plates button's bit in the offered mask, and its entry in the column (2026-12-14).
    const int PlatesBit = 1 << 20;
    const int PlatesEntry = int.MinValue;
    static readonly Color PlatesFrame = new Color(1.00f, 0.42f, 0.30f, 1f);

    readonly List<Built> built = new List<Built>();
    readonly List<RectTransform> rows = new List<RectTransform>();   // open child rows, for the hover mask
    int builtMask = -1;                                              // offered kinds, one bit per kind

    const float IconPx = 26f;      // the art is 16x16; drawn larger so it is a comfortable click target
    const float GapPx = 4f;
    const float MarginPx = 6f;
    // THREE, not two. "Buttons should have a border outline when selected." There WAS one at 2px, and
    // at 26px across a two-pixel edge reads as an anti-aliasing artefact rather than as a selection.
    const float FramePx = 3f;      // the active square's thickness

    /// The dark plate behind an icon, inactive then ACTIVE.
    ///
    /// "The background fill is fine but lower the opacity a LOT because the icon can barely be seen
    /// when the button is toggled on." Both plates were 0.82, and on top of the frame and the wash the
    /// lit button was the one you could read LEAST — which is backwards. The inactive plate keeps most
    /// of its opacity because an unlit icon still has to be legible over terrain (that is what the
    /// plate is for); the active one drops to a quarter, because the frame is already saying it is on.
    static readonly Color PlateIdle = new Color(0.04f, 0.06f, 0.09f, 0.78f);
    static readonly Color PlateOn   = new Color(0.04f, 0.06f, 0.09f, 0.22f);

    /// Attach a bar to a map frame. `parent` should be the frame the map is clipped to rather than the
    /// map image itself — the bar is furniture pinned to the window, and a bar that panned and zoomed
    /// away with the terrain would be a bar you have to go and find.
    public static IndexIconBar Attach(RectTransform parent, CelestialBody b)
    {
        var go = UIFactory.NewUI(parent, "IndexBar");
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = new Vector2(1f, 1f);
        rt.pivot = new Vector2(1f, 1f);
        rt.anchoredPosition = new Vector2(-MarginPx, -MarginPx);
        rt.sizeDelta = new Vector2(IconPx, 10f);

        var bar = go.AddComponent<IndexIconBar>();
        bar.bar = rt;
        bar.body = b;
        bar.Rebuild();
        return bar;
    }

    public void SetBody(CelestialBody b)
    {
        if (body == b) return;
        body = b;
        Rebuild();
    }

    void OnEnable() { IndexToggles.OnChanged += Retint; }
    void OnDisable() { IndexToggles.OnChanged -= Retint; }

    float nextCheck;

    void Update()
    {
        // Availability changes as a deep survey works through the indexes, and it changes on a clock
        // nobody raises an event for. Twice a second is far more often than an index can appear and far
        // less often than a frame.
        if (Time.unscaledTime >= nextCheck)
        {
            nextCheck = Time.unscaledTime + 0.5f;
            if (AvailabilityChanged()) Rebuild();
        }
        Retint();
    }

    // ============================================================================================
    // ONE BAR FOR THE WHOLE PLANETARY SYSTEM (2026-10-09)
    //
    // There used to be a bar per pane — the planet's, and one on each open moon — each offering its own
    // world's indexes. Now there is ONE, pinned inside the top right of the map window, and it speaks
    // for the planet AND every moon at once: an index is offered if ANY of them has it (Dev Mode offers
    // all), and pressing it switches that overlay on or off on every one of them together.
    //
    // WHICH WORLDS COUNT, AND WHAT "HAS IT" MEANS (revised the same day): only the worlds whose maps are
    // OPEN in the window (`OpenWorlds`, supplied by the Planet View) — so a moon opened on its own from
    // the solar system shows only that moon's indexes, and the planet's map alone shows only the planet's
    // — and a world only "has" an index if some of its ground actually clears that index's floor
    // (`Has`). Present alone said yes to a Weather button on an airless moon in Dev Mode, and to a
    // Mineral button on a moon with no highlighted ground at all.
    // ============================================================================================

    /// The worlds whose maps are open, from the window that owns this bar. Null = the planet and its moons.
    public System.Func<IEnumerable<CelestialBody>> OpenWorlds;

    IEnumerable<CelestialBody> Group()
    {
        if (body == null) yield break;
        if (OpenWorlds != null)
        {
            foreach (var w in OpenWorlds()) if (w != null) yield return w;
            yield break;
        }
        yield return body;
        if (body.moons != null)
            foreach (var m in body.moons) if (m != null) yield return m;
    }

    /// Does this world have any ground the index actually highlights? 2026-12-14: the one Index 2.0 test
    /// (Index2.Exists), shared with the build menu — a toggle appears only if the index currently exists.
    public static bool Has(CelestialBody b, SurfaceIndexKind k) => Index2.Exists(b, k);

    bool Offered(SurfaceIndexKind k)
    {
        if (body == null || k == SurfaceIndexKind.None) return false;
        foreach (var b in Group()) if (Has(b, k)) return true;
        return false;
    }

    /// On if it is on for the planet (the group moves together, so the planet speaks for it).
    bool GroupOn(SurfaceIndexKind k) => IndexToggles.IsOn(body, k);

    void ToggleGroup(SurfaceIndexKind k) => IndexToggles.ToggleSystem(body, k);

    /// Every offered kind as one bit each (2026-12-14): the bar's layout is a function of this and the
    /// open groups, so comparing it is the whole "has availability changed" question.
    int OfferedMask()
    {
        int mask = 0;
        if (body == null) return 0;
        foreach (var k in SurfaceIndex.All)
            if (Offered(k)) mask |= 1 << (int)k;
        // The plates overlay is offered when any open world has plates its survey has reached (2026-12-14).
        foreach (var w in Group())
            if (IndexToggles.PlatesAvailable(w)) { mask |= PlatesBit; break; }
        return mask;
    }

    bool AvailabilityChanged() => OfferedMask() != builtMask;

    static bool InMask(int mask, SurfaceIndexKind k) => (mask & (1 << (int)k)) != 0;

    void ToggleGroupOpen(int g)
    {
        if (g < 0 || g >= groupOpen.Length) return;
        groupOpen[g] = !groupOpen[g];
        Rebuild();
    }

    void Rebuild()
    {
        for (int i = bar.childCount - 1; i >= 0; i--) Destroy(bar.GetChild(i).gameObject);
        built.Clear();
        rows.Clear();

        // NEVER DEACTIVATED. This component lives on the bar's own GameObject, so switching that off
        // when nothing was offered also switched off the Update that checks for something becoming
        // offered — the bar went dark and never came back. That is how the buttons "disappeared". An
        // empty bar is simply a zero-height bar with no children.
        bar.gameObject.SetActive(true);
        builtMask = OfferedMask();
        if (body == null || builtMask == 0) { bar.sizeDelta = new Vector2(IconPx, 0f); return; }

        // The column's entries in canonical order (SurfaceIndex.All): a standalone index where it falls,
        // a group's parent where its FIRST offered child falls (2026-12-14) — so Mineral, then Natural
        // Resources, then Surface Ecology, and a group with nothing offered is simply not there.
        var column = new List<int>();          // >= 0: a group; otherwise -(1 + (int)kind)
        bool[] groupAdded = new bool[GroupKids.Length];
        foreach (var k in SurfaceIndex.All)
        {
            if (!InMask(builtMask, k)) continue;
            int g = GroupOf(k);
            if (g == NoGroup) column.Add(-(1 + (int)k));
            else if (!groupAdded[g]) { groupAdded[g] = true; column.Add(g); }
        }
        // ...and the Tectonic Plates view last, its own button (outline §7: "a separate ... overlay").
        if ((builtMask & PlatesBit) != 0) column.Add(PlatesEntry);

        // A COLUMN, not a row. "The index toggle buttons should stack vertically, not horizontally."
        // Six icons across the top of the map is a strip of furniture over the ground you are reading;
        // down the right edge they are out of the way of everything except the map's own margin.
        float tall = column.Count * IconPx + (column.Count - 1) * GapPx;
        bar.sizeDelta = new Vector2(IconPx, tall);

        var top = new Vector2(0.5f, 1f);
        for (int i = 0; i < column.Count; i++)
        {
            var at = new Vector2(0f, -i * (IconPx + GapPx));
            int entry = column[i];
            if (entry == PlatesEntry) { BuildPlatesButton(bar, top, at); continue; }
            if (entry < 0)
            {
                BuildIndexButton(bar, top, at, (SurfaceIndexKind)(-entry - 1), NoGroup);
                continue;
            }

            int g = entry;
            BuildGroupButton(bar, top, at, g);
            if (!groupOpen[g]) continue;

            // The open group's row: its offered children, left of the parent at the parent's height, in
            // the outline's order (Geothermal, Solar, Wind / Water, Fertility) reading left to right.
            int n = 0;
            foreach (var k in GroupKids[g]) if (InMask(builtMask, k)) n++;
            if (n == 0) continue;
            var row = UIFactory.NewUI(bar, $"Group_{g}_Row").GetComponent<RectTransform>();
            row.anchorMin = row.anchorMax = new Vector2(0f, 1f);
            row.pivot = new Vector2(1f, 1f);
            row.sizeDelta = new Vector2(n * IconPx + (n - 1) * GapPx, IconPx);
            row.anchoredPosition = new Vector2(-GapPx, at.y);
            rows.Add(row);
            int j = 0;
            foreach (var k in GroupKids[g])
            {
                if (!InMask(builtMask, k)) continue;
                BuildIndexButton(row, new Vector2(0f, 1f), new Vector2(IconPx * 0.5f + j * (IconPx + GapPx), 0f), k, g);
                j++;
            }
        }

        Retint();
    }

    /// One square button cell: the dark plate, the active frame. Anchored and pivoted at `anchor`.
    RectTransform MakeCell(RectTransform parent, string name, Vector2 anchor, Vector2 pos, out Image plate, out Image frame)
    {
        var cell = UIFactory.NewUI(parent, name).GetComponent<RectTransform>();
        cell.anchorMin = cell.anchorMax = anchor;
        cell.pivot = new Vector2(0.5f, 1f);
        cell.sizeDelta = new Vector2(IconPx, IconPx);
        cell.anchoredPosition = pos;

        // A dark plate behind the art. The icons are 16x16 pixel art with transparent margins and
        // they sit over a planet's terrain — without something to sit ON, a brown mineral icon over
        // brown desert is invisible, which is the one thing a button must never be.
        plate = cell.gameObject.AddComponent<Image>();
        plate.color = PlateIdle;

        // The active frame, drawn as four edges rather than a sprite so its thickness stays constant
        // and it never depends on an asset that might not import.
        frame = MakeFrame(cell);
        return cell;
    }

    void BuildIndexButton(RectTransform parent, Vector2 anchor, Vector2 pos, SurfaceIndexKind kind, int group)
    {
        var cell = MakeCell(parent, $"Index_{kind}", anchor, pos, out var plate, out var frame);
        built.Add(new Built { kind = kind, group = group, parent = false, frame = frame, plate = plate });

        var iconGO = UIFactory.NewUI(cell, "Icon");
        var icon = iconGO.AddComponent<RawImage>();
        icon.raycastTarget = false;
        icon.texture = IconFor(kind);
        // Point-filtered: the art is 16x16 and drawn at 26, and bilinear on pixel art at a
        // non-integer scale is exactly the mush the artist was avoiding by working at 16x16.
        if (icon.texture != null) icon.texture.filterMode = FilterMode.Point;
        var irt = icon.rectTransform;
        irt.anchorMin = Vector2.zero; irt.anchorMax = Vector2.one;
        irt.offsetMin = new Vector2(3, 3); irt.offsetMax = new Vector2(-3, -3);
        // A missing texture would otherwise draw a white square over the icon's own plate; the
        // index's colour at least says which button it is.
        if (icon.texture == null) icon.color = SurfaceIndex.Outline(kind);

        // WHAT IT FINDS (2026-12-09): the resource this index yields, as its ResourceIcons symbol in the
        // bottom-right corner — the same crystal / bolt / droplet / wheat as the stats strip, the tray
        // cards and the markers this overlay drops on the map (ResourceMapMarkers).
        if (ResourceIcons.ForIndex(kind, out var yields))
            CornerBadge(cell, ResourceIcons.SpriteOf(yields));

        var btn = cell.gameObject.AddComponent<Button>();
        btn.targetGraphic = plate;
        var captured = kind;
        btn.onClick.AddListener(() => ToggleGroup(captured));

        UIFactory.Tooltip(cell.gameObject, TipFor(kind));
    }

    /// A group's parent (2026-12-14): the group's symbol (energy for Natural Resources, the terraform
    /// leaf for Surface Ecology), a "+" / "-" in the corner for closed / open, and a click opens the row.
    void BuildGroupButton(RectTransform parent, Vector2 anchor, Vector2 pos, int g)
    {
        var cell = MakeCell(parent, $"Group_{g}", anchor, pos, out var plate, out var frame);
        built.Add(new Built { kind = SurfaceIndexKind.None, group = g, parent = true, frame = frame, plate = plate });

        var art = UIFactory.NewUI(cell, "Icon").AddComponent<Image>();
        art.sprite = g == 0 ? ResourceIcons.SpriteOf(ResourceKind.Energy) : ResourceIcons.SpriteOf(StatIcon.Terraform);
        art.preserveAspect = true;
        art.raycastTarget = false;
        var artRt = art.rectTransform;
        artRt.anchorMin = Vector2.zero; artRt.anchorMax = Vector2.one;
        artRt.offsetMin = new Vector2(4, 4); artRt.offsetMax = new Vector2(-4, -4);

        var mark = UIFactory.Text(cell, groupOpen[g] ? "-" : "+", 11, Color.white, TextAlignmentOptions.BottomLeft);
        mark.raycastTarget = false;
        mark.fontStyle = FontStyles.Bold;
        var mrt = mark.rectTransform;
        mrt.anchorMin = Vector2.zero; mrt.anchorMax = Vector2.one;
        mrt.offsetMin = new Vector2(3, 0); mrt.offsetMax = Vector2.zero;

        var btn = cell.gameObject.AddComponent<Button>();
        btn.targetGraphic = plate;
        int captured = g;
        btn.onClick.AddListener(() => ToggleGroupOpen(captured));

        var names = new System.Text.StringBuilder();
        foreach (var k in GroupKids[g])
            if (InMask(builtMask, k)) names.Append(names.Length > 0 ? ", " : "").Append(SurfaceIndex.Name(k));
        UIFactory.Tooltip(cell.gameObject, $"<b>{GroupNames[g]}</b>\n{names}\n<color=#9FB4C8>Click to {(groupOpen[g] ? "hide" : "show")} these overlays' toggles.</color>");
    }

    /// The Tectonic Plates toggle (2026-12-14): a tiny Voronoi of plates with red margins as its icon.
    void BuildPlatesButton(RectTransform parent, Vector2 anchor, Vector2 pos)
    {
        var cell = MakeCell(parent, "Plates", anchor, pos, out var plate, out var frame);
        built.Add(new Built { kind = SurfaceIndexKind.None, group = NoGroup, parent = false, plates = true, frame = frame, plate = plate });

        var icon = UIFactory.NewUI(cell, "Icon").AddComponent<RawImage>();
        icon.raycastTarget = false;
        icon.texture = PlatesIcon();
        var irt = icon.rectTransform;
        irt.anchorMin = Vector2.zero; irt.anchorMax = Vector2.one;
        irt.offsetMin = new Vector2(3, 3); irt.offsetMax = new Vector2(-3, -3);

        var btn = cell.gameObject.AddComponent<Button>();
        btn.targetGraphic = plate;
        btn.onClick.AddListener(() => IndexToggles.TogglePlatesSystem(body));

        UIFactory.Tooltip(cell.gameObject,
            "<b>Tectonic Plates</b>\nEach plate in its own tint; arrows show which way it pushes.\n" +
            "<color=#FF5A48>Red</color> margins: plates driven together (pressure). " +
            "<color=#5AA8FF>Blue</color>: pulled apart (a rift). <color=#C878FF>Violet</color>: sliding past (shear).\n" +
            "<color=#9FB4C8>The brighter the margin, the harder it works — and the hotter its Geothermal ground.</color>");
    }

    static Texture2D platesIcon;

    /// 16x16, drawn once: five plate cells (nearest-site Voronoi) in muted tints, their margins red.
    static Texture2D PlatesIcon()
    {
        if (platesIcon != null) return platesIcon;
        const int N = 16;
        var sites = new[] { new Vector2(3f, 4f), new Vector2(12f, 3f), new Vector2(8f, 9f), new Vector2(2f, 13f), new Vector2(13f, 13f) };
        var tints = new[]
        {
            new Color32(120, 150, 190, 255), new Color32(170, 150, 110, 255), new Color32(110, 170, 140, 255),
            new Color32(160, 120, 170, 255), new Color32(150, 160, 120, 255),
        };
        var own = new int[N * N];
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                int best = 0; float bd = float.MaxValue;
                for (int s = 0; s < sites.Length; s++)
                {
                    float d = (sites[s] - new Vector2(x + 0.5f, y + 0.5f)).sqrMagnitude;
                    if (d < bd) { bd = d; best = s; }
                }
                own[y * N + x] = best;
            }
        var px = new Color32[N * N];
        var margin = new Color32(255, 70, 50, 255);
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                int i = y * N + x, me = own[i];
                bool edge = (x + 1 < N && own[i + 1] != me) || (y + 1 < N && own[i + N] != me);
                px[i] = edge ? margin : tints[me];
            }
        platesIcon = new Texture2D(N, N, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
        platesIcon.SetPixels32(px);
        platesIcon.Apply();
        return platesIcon;
    }

    static void CornerBadge(RectTransform cell, Sprite sprite)
    {
        var badge = UIFactory.NewUI(cell, "Yields").AddComponent<Image>();
        badge.sprite = sprite;
        badge.preserveAspect = true;
        badge.raycastTarget = false;
        var brt = badge.rectTransform;
        brt.anchorMin = brt.anchorMax = new Vector2(1f, 0f);
        brt.pivot = new Vector2(1f, 0f);
        brt.sizeDelta = new Vector2(13f, 13f);
        brt.anchoredPosition = new Vector2(3f, -3f);
    }

    Image MakeFrame(RectTransform cell)
    {
        // The parent of the four edges. Its own Image is what carries the colour; the edges reference
        // it, so re-tinting is one assignment rather than four.
        var holder = UIFactory.NewUI(cell, "Frame").GetComponent<RectTransform>();
        holder.anchorMin = Vector2.zero; holder.anchorMax = Vector2.one;
        holder.offsetMin = Vector2.zero; holder.offsetMax = Vector2.zero;
        var tint = holder.gameObject.AddComponent<Image>();
        tint.color = new Color(0, 0, 0, 0);      // the holder itself never draws
        tint.raycastTarget = false;

        Edge(holder, new Vector2(0, 1), new Vector2(1, 1), new Vector2(0, -FramePx), Vector2.zero);       // top
        Edge(holder, new Vector2(0, 0), new Vector2(1, 0), Vector2.zero, new Vector2(0, FramePx));        // bottom
        Edge(holder, new Vector2(0, 0), new Vector2(0, 1), Vector2.zero, new Vector2(FramePx, 0));        // left
        Edge(holder, new Vector2(1, 0), new Vector2(1, 1), new Vector2(-FramePx, 0), Vector2.zero);       // right
        return tint;
    }

    static void Edge(RectTransform parent, Vector2 aMin, Vector2 aMax, Vector2 oMin, Vector2 oMax)
    {
        var e = UIFactory.NewUI(parent, "Edge").GetComponent<RectTransform>();
        e.anchorMin = aMin; e.anchorMax = aMax;
        e.offsetMin = oMin; e.offsetMax = oMax;
        var img = e.gameObject.AddComponent<Image>();
        img.raycastTarget = false;
        e.gameObject.AddComponent<FrameEdgeTint>();
    }

    void Retint()
    {
        if (body == null) return;
        for (int i = 0; i < built.Count; i++)
        {
            var b = built[i];
            if (b.frame == null) continue;
            // A parent is lit by its first child that is on (2026-12-14), offered children only.
            if (b.plates)
            {
                // The Tectonic Plates toggle (2026-12-14): its own fixed frame colour, the margins' red.
                bool platesOn = IndexToggles.PlatesOn(body);
                var pWant = platesOn ? PlatesFrame : new Color(0, 0, 0, 0);
                if (b.frame.color != pWant) b.frame.color = pWant;
                if (b.plate != null)
                {
                    var pPlate = platesOn ? PlateOn : PlateIdle;
                    if (b.plate.color != pPlate) b.plate.color = pPlate;
                }
                continue;
            }
            SurfaceIndexKind lit = SurfaceIndexKind.None;
            if (!b.parent) { if (GroupOn(b.kind)) lit = b.kind; }
            else
                foreach (var k in GroupKids[b.group])
                    if (InMask(builtMask, k) && GroupOn(k)) { lit = k; break; }
            bool active = lit != SurfaceIndexKind.None;
            // The index's own BRIGHTEST colour, which is the top band's outline — so the square round
            // the button is literally the colour of the strongest ground that button will show.
            var want = active ? SurfaceIndex.Outline(lit, 1f) : new Color(0, 0, 0, 0);
            if (b.frame.color != want) b.frame.color = want;
            // ...and the plate gets out of the icon's way once the frame is carrying the state.
            if (b.plate != null)
            {
                var plateWant = active ? PlateOn : PlateIdle;
                if (b.plate.color != plateWant) b.plate.color = plateWant;
            }
        }
    }

    static Texture2D IconFor(SurfaceIndexKind k)
        => Resources.Load<Texture2D>($"SpaceAssets/IndexIcons/Index_{k}");

    // ONE SENTENCE ON WHY TO BUILD THERE (2026-10-09), not how the generator picked the ground. The
    // on/off state is no longer quoted: the frame already shows it, and the text was set once per rebuild
    // so it went stale the moment the button was clicked. Survey progress only appears while it matters.
    string TipFor(SurfaceIndexKind k)
    {
        var r = Survey.RevealOf(body, k);
        string prog = r.complete ? ""
                    : $"\n<color=#8FA3B5>Deep survey sweep {r.frac * 100f:F0}% — revealed band by band</color>";
        string finds = ResourceIcons.ForIndex(k, out var yieldKind)
            ? $"\n<color=#9FB4C8>Finds</color> {ResourceIcons.Tag(yieldKind)} <color=#{ResourceIcons.HexOf(yieldKind)}>{ResourceIcons.Label(yieldKind)}</color> <color=#9FB4C8>— the best ground is marked on the map with this symbol</color>"
            : "";
        // The player's race's leaning on this ground (2026-12-14, RaceResources / RaceWays).
        string race = RaceResources.IndexTag(k);
        if (race.Length > 0) race = "\n" + race;
        return $"<b>{SurfaceIndex.Name(k)}</b>\n{SurfaceIndex.Why(k)}{finds}{race}{prog}";
    }

    // ---- Hover mask ------------------------------------------------------------------------------

    static readonly List<IndexIconBar> live = new List<IndexIconBar>();
    void Awake() { live.Add(this); }
    void OnDestroy() { live.Remove(this); }

    /// Is the pointer over any visible index bar? The Planet View's tile hover asks this so the cell
    /// under a button is not read out behind the button's own tooltip.
    public static bool PointerOverAny(Vector2 screen)
    {
        for (int i = 0; i < live.Count; i++)
        {
            var b = live[i];
            if (b == null || b.bar == null || !b.bar.gameObject.activeInHierarchy) continue;
            var canvas = b.bar.GetComponentInParent<Canvas>();
            Camera cam = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
            if (RectTransformUtility.RectangleContainsScreenPoint(b.bar, screen, cam)) return true;
            // An open group's row hangs outside the column's rect (2026-12-14), so it is asked on its own.
            for (int r = 0; r < b.rows.Count; r++)
            {
                var row = b.rows[r];
                if (row != null && row.gameObject.activeInHierarchy
                    && RectTransformUtility.RectangleContainsScreenPoint(row, screen, cam)) return true;
            }
        }
        return false;
    }
}

/// Copies its parent frame's colour onto itself.
///
/// The four edges of an active square have to change colour together, and the alternative to this is
/// the bar keeping a list of four Images per button and setting all of them — twenty-four assignments
/// a frame instead of six, and a list that has to stay in step with the hierarchy.
public class FrameEdgeTint : MonoBehaviour
{
    Image self, parent;

    void Awake()
    {
        self = GetComponent<Image>();
        parent = transform.parent != null ? transform.parent.GetComponent<Image>() : null;
    }

    void LateUpdate()
    {
        if (self == null || parent == null) return;
        if (self.color != parent.color) self.color = parent.color;
    }
}
