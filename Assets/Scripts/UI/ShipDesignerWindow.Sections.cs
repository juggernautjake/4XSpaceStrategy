using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// ============================================================================================
// SHIP DESIGNER — DESIGN SECTIONS (2026-12-14, P5 of the 3D lattice designer; MASTER-OUTLINE §9; plan
// dev-requests/planning/2026-12-14-designer-3d-plan.md §8)
//
// The design list (bottom-left) is three faded sections — MILITARY (red), CIVILIAN (blue), STATIONS (green) —
// each listing the saved designs of every unlocked hull in it, under a big "+ New Design". The flow the outline
// asks for: section → "+ New Design" → pick the hull (skipped when the section has only one) → place parts on the
// lattice → Save. Clicking a design loads it, whatever hull it is on.
//
// Sections: STATIONS = a hull id naming a station or starbase (IsShipHull false; none ship yet, so the section
// says so), CIVILIAN = a hull with a civilian payload (ShipDesignLibrary.CivilianPayload: Science, Construction,
// Cargo, Scout), MILITARY = every other hull. The tool row's hull stepper still switches hulls as before.
//
// 2026-12-14 designer browser: COMPACT and SEARCHABLE. A search box beside the "DESIGNS" title filters by
// design name, hull and role; each section is one header row ("▼ MILITARY (3)" + a small "+ New") and
// collapses; each design is a 26-px row with its THUMBNAIL (ShipThumbnails: its own generated model, class art
// while it renders), so the list no longer pushes the parts browser into a corner.
// ============================================================================================
public partial class ShipDesignerWindow
{
    static readonly string[] SectionNames = { "MILITARY", "CIVILIAN", "STATIONS" };
    static readonly Color[] SectionTints =
    {
        new Color(0.55f, 0.14f, 0.14f, 0.32f),
        new Color(0.14f, 0.28f, 0.62f, 0.32f),
        new Color(0.14f, 0.50f, 0.24f, 0.32f),
    };
    static readonly Color[] SectionInk =
    {
        new Color(1f, 0.62f, 0.58f),
        new Color(0.62f, 0.78f, 1f),
        new Color(0.62f, 1f, 0.70f),
    };
    int pickingSection = -1;   // the section whose "+ New Design" is showing its hull choice
    // 2026-12-14 designer browser: the design list's search and folded sections.
    TMP_InputField dsSearch;
    string dsQuery = "";
    readonly HashSet<int> dsCollapsed = new HashSet<int>();

    /// Build(): "DESIGNS" and the design search box, above the list.
    void BuildDesignListHeader(RectTransform listBox)
    {
        var row = UIFactory.NewUI(listBox, "DesignsHead");
        var h = row.AddComponent<HorizontalLayoutGroup>();
        h.spacing = 4; h.childControlWidth = true; h.childControlHeight = true; h.childForceExpandWidth = false; h.childForceExpandHeight = true;
        UIFactory.AddLayout(row, 24f, 24f);
        var title = UIFactory.Text(row.transform, "<b>DESIGNS</b>", UITheme.SmallSize, UITheme.Accent, TextAlignmentOptions.Left);
        Width(title.gameObject, 66f);
        dsSearch = UIFactory.InputField(row.transform, "Find a design...", "", 24f);
        Flex(dsSearch.gameObject);
        if (dsSearch.textComponent != null) dsSearch.textComponent.fontSize = UITheme.SmallSize;
        var ph = dsSearch.placeholder as TMP_Text;
        if (ph != null) ph.fontSize = UITheme.SmallSize;
        dsSearch.onValueChanged.AddListener(v => { dsQuery = v ?? ""; if (listHolder != null) BuildList(); });
        UIFactory.Tooltip(dsSearch.gameObject, "Filter the saved designs by name, hull or role.");
    }

    bool DesignMatches(ShipDesign d, string q)
    {
        if (string.IsNullOrEmpty(q)) return true;
        var hb = d.Hull; var rb = d.Role;
        string hay = ((d.name ?? "") + " " + (hb != null ? hb.name : d.hull) + " " + (rb != null ? rb.name : "")).ToLowerInvariant();
        foreach (var w in q.Split(' '))
            if (w.Length > 0 && hay.IndexOf(w, System.StringComparison.Ordinal) < 0) return false;
        return true;
    }

    /// 0 military, 1 civilian, 2 station.
    static int SectionOf(string hull)
    {
        if (!IsShipHull(hull)) return 2;
        if (ShipDesignLibrary.CivilianPayload(hull, out _, out _)) return 1;
        return 0;
    }

    List<HullBalance> SectionHulls(int s)
    {
        var l = new List<HullBalance>();
        foreach (var h in UnlockedHulls()) if (SectionOf(h.id) == s) l.Add(h);
        return l;
    }

    /// The list: three tinted sections of designs (called from BuildList).
    void BuildSections()
    {
        for (int i = listHolder.childCount - 1; i >= 0; i--) Destroy(listHolder.GetChild(i).gameObject);
        var lv = listHolder.GetComponent<VerticalLayoutGroup>();
        if (lv != null) { lv.spacing = 3; lv.padding = new RectOffset(2, 2, 2, 2); }
        string q = dsQuery.Trim().ToLowerInvariant();
        bool searching = q.Length > 0;
        int sectionsShown = 0;   // not listHolder.childCount: Destroy above is deferred to the end of the frame
        for (int s = 0; s < 3; s++)
        {
            int sec = s;
            var hulls = SectionHulls(sec);
            var designs = new List<KeyValuePair<ShipDesign, string>>();
            foreach (var h in hulls)
                foreach (var d in ShipDesignLibrary.ForHull(h.id))
                    if (DesignMatches(d, q)) designs.Add(new KeyValuePair<ShipDesign, string>(d, hulls.Count > 1 ? h.name : null));
            if (searching && designs.Count == 0 && pickingSection != sec) continue;   // searching: only sections with a match

            sectionsShown++;
            var box = UIFactory.NewUI(listHolder, "Section" + SectionNames[sec]).GetComponent<RectTransform>();
            var bg = box.gameObject.AddComponent<Image>();
            bg.color = SectionTints[sec];
            bg.raycastTarget = false;
            UIFactory.VerticalLayout(box, 2, new RectOffset(3, 3, 3, 3));
            var ink = SectionInk[sec];

            // One header row: fold toggle with the count, and a small "+ New".
            bool open = searching || !dsCollapsed.Contains(sec);
            var hr = UIFactory.NewUI(box, "Head");
            var hl = hr.AddComponent<HorizontalLayoutGroup>();
            hl.spacing = 3; hl.childControlWidth = true; hl.childControlHeight = true; hl.childForceExpandWidth = false; hl.childForceExpandHeight = true;
            UIFactory.AddLayout(hr, 22f, 22f);
            var fold = UIFactory.Button(hr.transform, $"{(open ? "▼" : "►")} <b>{SectionNames[sec]}</b>  <color=#9FB4C8><size=10>({designs.Count})</size></color>",
                () => { if (!dsCollapsed.Add(sec)) dsCollapsed.Remove(sec); BuildList(); }, 22);
            Flex(fold.gameObject);
            fold.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.18f);
            var ft = fold.GetComponentInChildren<TMP_Text>();
            ft.alignment = TextAlignmentOptions.Left; ft.margin = new Vector4(4, 0, 4, 0); ft.fontSize = UITheme.SmallSize; ft.color = ink;
            var nb = UIFactory.Button(hr.transform, "<b>+ New</b>", () => BeginNewDesign(sec), 22);
            Width(nb.gameObject, 64f);
            nb.GetComponentInChildren<TMP_Text>().fontSize = UITheme.SmallSize;
            nb.GetComponent<Image>().color = new Color(SectionTints[sec].r * 1.3f, SectionTints[sec].g * 1.3f, SectionTints[sec].b * 1.3f, 0.95f);
            nb.interactable = hulls.Count > 0;
            UIFactory.Tooltip(nb.gameObject, hulls.Count == 0 ? $"No {SectionNames[sec].ToLowerInvariant()} hulls are available yet."
                : $"Start a new {SectionNames[sec].ToLowerInvariant()} design: pick the hull, place parts on the lattice, then Save.");

            if (pickingSection == sec)
            {
                UIFactory.Label(box, "<color=#9FB4C8>Pick a hull for the new design:</color>", UITheme.SmallSize - 1, UITheme.Text, 16);
                foreach (var h in hulls)
                {
                    string hid = h.id;
                    UIFactory.Button(box, $"{h.name}  <size=10><color=#9FB4C8>size {h.size}</color></size>", () => StartDesignFor(hid), 24);
                }
                UIFactory.Button(box, "Cancel", () => { pickingSection = -1; BuildList(); }, 20);
                continue;
            }
            if (!open) continue;
            if (hulls.Count == 0)
            {
                UIFactory.WrapText(box, sec == 2 ? "No station hulls yet." : "No hulls in this section are researched yet.", UITheme.SmallSize - 1, UITheme.SubText);
                continue;
            }
            foreach (var kv in designs) DesignButton(box, kv.Key, kv.Value);
            if (designs.Count == 0) UIFactory.WrapText(box, "No designs yet.", UITheme.SmallSize - 1, UITheme.SubText);
        }
        if (searching && sectionsShown == 0)
            UIFactory.WrapText(listHolder, $"<color=#9FB4C8>No designs match \"{dsQuery.Trim()}\".</color>", UITheme.SmallSize, UITheme.SubText);
    }

    /// One saved design's row: its thumbnail, its name, the hull (when the section has several), and what it
    /// still needs. Compact (2026-12-14): one 26-px line, the whole text in the tooltip.
    void DesignButton(Transform parent, ShipDesign dd, string hullName)
    {
        // A design from before the 2026-12-09 role gates (a Carrier without Hangar Bays) says what it needs.
        string need = ShipDesignLibrary.DesignUnlocked(dd, out string needTech) ? ""
                    : $"  <color=#FFB070>(needs {ShipDesignLibrary.TechName(needTech)})</color>";
        // A design saved before Control Rooms (2026-12-09) won't build until it has one.
        if (dd.MissingControlRoom) need += "  <color=#FF8A80>(needs a Control Room)</color>";
        // Dev Mode "Design as" another race; another race's blocks outside Dev Mode won't build.
        if (dd.species >= 0) need += $"  <color=#9FB4C8>({ShipComponents.RaceAdjective(dd.species)})</color>";
        if (ShipComponents.ForeignBlocksProblem(dd, null) != null) need += "  <color=#FF8A80>(another race's blocks)</color>";
        string hullTag = hullName != null ? $"  <size=10><color=#9FB4C8>{hullName}</color></size>" : "";
        string label = $"{dd.name}{(dd.isDefault ? "  <size=10><color=#9FB4C8>(default)</color></size>" : "")}{hullTag}{need}";
        var b = UIFactory.Button(parent, label, () => { pickingSection = -1; Load(dd); }, 26);
        var t = b.GetComponentInChildren<TMP_Text>();
        t.alignment = TextAlignmentOptions.Left; t.fontSize = UITheme.SmallSize;
        t.textWrappingMode = TextWrappingModes.NoWrap; t.overflowMode = TextOverflowModes.Ellipsis;
        t.rectTransform.offsetMin = new Vector2(34f, 0f); t.rectTransform.offsetMax = new Vector2(-4f, 0f);
        if (dd == source)
        {
            b.GetComponent<Image>().color = UITheme.ButtonActive;   // the design on the bench (was a "> " mark)
            t.fontStyle = FontStyles.Bold;
        }
        if (UnitManager.DesignModelType(dd, out UnitType ut))
        {
            var thumb = ShipThumbnails.Icon(b.transform, dd, ut, 24f, null);
            var trt = thumb.rectTransform;
            trt.anchorMin = trt.anchorMax = new Vector2(0f, 0.5f); trt.pivot = new Vector2(0f, 0.5f);
            trt.sizeDelta = new Vector2(24f, 24f); trt.anchoredPosition = new Vector2(4f, 0f);
        }
        var hb = dd.Hull; var rb = dd.Role;
        UIFactory.Tooltip(b.gameObject, $"<b>{dd.name}</b>{(dd == source ? "  <color=#4DFF6E>(on the bench)</color>" : "")}\n" +
            $"<color=#9FB4C8>{(hb != null ? hb.name : dd.hull)} · {(rb != null ? rb.name : "no role")} · size {dd.size}</color>{need}\nClick to load it.");
    }

    /// "+ New Design" in a section: straight to the bench when the section has one hull, else the hull choice.
    void BeginNewDesign(int sec)
    {
        var hulls = SectionHulls(sec);
        if (hulls.Count == 0) { SetStatus($"No {SectionNames[sec].ToLowerInvariant()} hulls are available yet.", false); return; }
        if (hulls.Count == 1) { StartDesignFor(hulls[0].id); return; }
        pickingSection = sec;
        BuildList();
        SetStatus("Pick a hull for the new design.", true);
    }

    void StartDesignFor(string hull)
    {
        pickingSection = -1;
        NewDesignFor(hull);
        var h = DesignBalance.Hull(hull);
        SetStatus($"New {(h != null ? h.name : hull)} design: place parts on the lattice, then Save.", true);
    }
}
