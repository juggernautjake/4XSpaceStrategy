using System.Collections.Generic;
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
        for (int s = 0; s < 3; s++)
        {
            int sec = s;
            var hulls = SectionHulls(sec);
            var box = UIFactory.NewUI(listHolder, "Section" + SectionNames[sec]).GetComponent<RectTransform>();
            var bg = box.gameObject.AddComponent<Image>();
            bg.color = SectionTints[sec];
            bg.raycastTarget = false;
            UIFactory.VerticalLayout(box, 2, new RectOffset(4, 4, 4, 4));
            var ink = SectionInk[sec];
            UIFactory.Label(box, $"<b>{SectionNames[sec]}</b>", UITheme.SmallSize, ink, 18);

            if (pickingSection == sec)
            {
                UIFactory.Label(box, "<color=#9FB4C8>Pick a hull for the new design:</color>", UITheme.SmallSize - 1, UITheme.Text, 16);
                foreach (var h in hulls)
                {
                    string hid = h.id;
                    UIFactory.Button(box, $"{h.name}  <size=10><color=#9FB4C8>size {h.size}</color></size>", () => StartDesignFor(hid), 26);
                }
                UIFactory.Button(box, "Cancel", () => { pickingSection = -1; BuildList(); }, 22);
                continue;
            }

            var nb = UIFactory.Button(box, "<b>+ New Design</b>", () => BeginNewDesign(sec), 32);
            nb.GetComponent<Image>().color = new Color(SectionTints[sec].r * 1.3f, SectionTints[sec].g * 1.3f, SectionTints[sec].b * 1.3f, 0.95f);
            nb.interactable = hulls.Count > 0;
            UIFactory.Tooltip(nb.gameObject, hulls.Count == 0 ? $"No {SectionNames[sec].ToLowerInvariant()} hulls are available yet."
                : $"Start a new {SectionNames[sec].ToLowerInvariant()} design: pick the hull, place parts on the lattice, then Save.");
            if (hulls.Count == 0)
            {
                UIFactory.WrapText(box, sec == 2 ? "No station hulls yet." : "No hulls in this section are researched yet.", UITheme.SmallSize - 1, UITheme.SubText);
                continue;
            }
            int shown = 0;
            foreach (var h in hulls)
                foreach (var d in ShipDesignLibrary.ForHull(h.id)) { DesignButton(box, d, hulls.Count > 1 ? h.name : null); shown++; }
            if (shown == 0) UIFactory.WrapText(box, "No designs yet.", UITheme.SmallSize - 1, UITheme.SubText);
        }
    }

    /// One saved design's row: its name, the hull (when the section has several), and what it still needs.
    void DesignButton(Transform parent, ShipDesign dd, string hullName)
    {
        string mark = dd == source ? "> " : "";
        // A design from before the 2026-12-09 role gates (a Carrier without Hangar Bays) says what it needs.
        string need = ShipDesignLibrary.DesignUnlocked(dd, out string needTech) ? ""
                    : $"  <color=#FFB070>(needs {ShipDesignLibrary.TechName(needTech)})</color>";
        // A design saved before Control Rooms (2026-12-09) won't build until it has one.
        if (dd.MissingControlRoom) need += "  <color=#FF8A80>(needs a Control Room)</color>";
        // Dev Mode "Design as" another race; another race's blocks outside Dev Mode won't build.
        if (dd.species >= 0) need += $"  <color=#9FB4C8>({ShipComponents.RaceAdjective(dd.species)})</color>";
        if (ShipComponents.ForeignBlocksProblem(dd, null) != null) need += "  <color=#FF8A80>(another race's blocks)</color>";
        string hullTag = hullName != null ? $"  <size=10><color=#9FB4C8>{hullName}</color></size>" : "";
        UIFactory.Button(parent, $"{mark}{dd.name}{(dd.isDefault ? "  (default)" : "")}{hullTag}{need}", () => { pickingSection = -1; Load(dd); }, 24);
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
