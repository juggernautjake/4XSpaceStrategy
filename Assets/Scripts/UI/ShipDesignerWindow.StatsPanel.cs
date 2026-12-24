using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// ============================================================================================
// SHIP DESIGNER — STATS COLUMN LAYOUT (2026-12-14 designer browser)
//
// The right-hand column was one long text: totals, weapon systems, role bonuses, performance, then problems
// and the selected part at the very bottom. Now, top to bottom:
//
//   name / hull / role / power bar       (as before)
//   WARNINGS box                         the design's Problems AND the performance warnings, tinted, at the
//                                        top where they are seen (green "No problems" when clean)
//   Overview      the numbers that matter most (health, shields, damage, speed, cost, interior, control)
//   Defence       armour + resistances, shields, point defence (+ its systems), evasion
//   Offence       damage, weapon systems with their arcs, what bears ahead / abeam / astern
//   Mobility      speed, mass, acceleration, FTL
//   Logistics & roles  upkeep, support command, sensors, role bonuses / extras, what the ship does
//   Performance   ShipDesignerWindow.Performance.cs's lines (with their "why" tooltips)
//   Synergies     EMPTY SLOT for the synergy pass: hidden until SetStatSection("synergies", text, summary)
//                 gives it text. (BuildPerformanceText also gets the Performance body, so anything that pass
//                 adds there lands inside Performance.)
//   Selected & hovered  the hovered system / tile readout (HoverReadout), or a short line on the brush with
//                 a button that pins its info card
//
// Every section is collapsible (click its header), and a closed header shows a one-line summary, so the whole
// column can be folded to the headline numbers. All the old numbers are still there (BuildStats fills them).
// ============================================================================================
public partial class ShipDesignerWindow
{
    class StatSection
    {
        public string key, title, summary = "";
        public bool open, hideWhenEmpty;
        public TMP_Text head, text;
        public RectTransform body;
    }

    readonly List<StatSection> statSections = new List<StatSection>();
    Image warnBox;

    /// Build(): the whole right column, in `statsCol` (a scroll view's content). Assigns powerText, the power
    /// bar, problemsText, statsText (= the Overview text) and hoverText, which BuildStats / UpdateHover fill.
    void BuildStatsColumn(RectTransform statsCol)
    {
        powerText = UIFactory.WrapText(statsCol, "", UITheme.SmallSize, UITheme.Text);
        var powerBg = UIFactory.Panel(statsCol, "PowerBar", UITheme.TrackBg);
        UIFactory.AddLayout(powerBg.gameObject, 8, 8);
        powerFillImg = UIFactory.Panel(powerBg.transform, "Fill", UITheme.Good);
        powerFill = powerFillImg.rectTransform;
        powerFill.anchorMin = Vector2.zero; powerFill.anchorMax = new Vector2(0f, 1f); powerFill.offsetMin = powerFill.offsetMax = Vector2.zero;

        var wb = UIFactory.NewUI(statsCol, "Warnings").GetComponent<RectTransform>();
        warnBox = wb.gameObject.AddComponent<Image>();
        warnBox.color = new Color(0.35f, 0.18f, 0.06f, 0.55f);
        warnBox.raycastTarget = false;
        UIFactory.VerticalLayout(wb, 2, new RectOffset(6, 6, 4, 4));
        problemsText = UIFactory.WrapText(wb, "", UITheme.SmallSize, UITheme.Warn);

        statsText = AddStatSection(statsCol, "overview", "Overview", true).text;
        // 2026-12-15: where the price comes from, and the hull class's rules (ShipDesignerWindow.CostLimits.cs).
        AddStatSection(statsCol, "limits", "Class limits", true);
        AddStatSection(statsCol, "cost", "Cost breakdown", false);
        AddStatSection(statsCol, "defence", "Defence", true);
        AddStatSection(statsCol, "offence", "Offence", true);
        AddStatSection(statsCol, "mobility", "Mobility", true);
        AddStatSection(statsCol, "logistics", "Logistics & roles", true);
        var perf = AddStatSection(statsCol, "performance", "Performance", true, false);
        BuildPerformanceText(perf.body);   // derived performance with "why" tooltips (ShipDesignerWindow.Performance.cs)
        // 2026-12-14: the slot for the synergy pass (ShipSynergy): SetStatSection("synergies", text, summary).
        var syn = AddStatSection(statsCol, "synergies", "Synergies", true);
        syn.hideWhenEmpty = true;
        RefreshStatSection(syn);
        var hov = AddStatSection(statsCol, "hover", "Selected & hovered", true);
        hoverText = hov.text;
        var cardBtn = UIFactory.Button(hov.body, "Open the part card for your brush", () => PinCardFor(selectedComponent), 22);
        cardBtn.GetComponentInChildren<TMP_Text>().fontSize = UITheme.SmallSize;
        UIFactory.Tooltip(cardBtn.gameObject, "Pin the selected part's info card: what it does, its stats, placement rules and unlock.");
    }

    StatSection AddStatSection(RectTransform col, string key, string title, bool open, bool withText = true)
    {
        var s = new StatSection { key = key, title = title, open = open };
        var head = UIFactory.Button(col, "", () => ToggleStatSection(key), 22);
        head.GetComponent<Image>().color = UITheme.HeaderBg;
        s.head = head.GetComponentInChildren<TMP_Text>();
        s.head.alignment = TextAlignmentOptions.Left; s.head.margin = new Vector4(8, 0, 4, 0);
        s.head.fontSize = UITheme.SmallSize + 1;
        s.head.textWrappingMode = TextWrappingModes.NoWrap; s.head.overflowMode = TextOverflowModes.Ellipsis;
        s.body = UIFactory.NewUI(col, "Section_" + key).GetComponent<RectTransform>();
        UIFactory.VerticalLayout(s.body, 2, new RectOffset(2, 2, 2, 6));
        if (withText) s.text = UIFactory.WrapText(s.body, "", UITheme.SmallSize, UITheme.Text);
        statSections.Add(s);
        RefreshStatSection(s);
        return s;
    }

    StatSection FindStatSection(string key)
    {
        foreach (var s in statSections) if (s.key == key) return s;
        return null;
    }

    void ToggleStatSection(string key)
    {
        var s = FindStatSection(key);
        if (s == null) return;
        s.open = !s.open;
        RefreshStatSection(s);
    }

    void RefreshStatSection(StatSection s)
    {
        bool empty = s.text != null && string.IsNullOrEmpty(s.text.text);
        bool hidden = s.hideWhenEmpty && empty;
        s.head.transform.parent.gameObject.SetActive(!hidden);   // the header button
        s.head.text = $"{(s.open ? "▼" : "►")}  <b>{s.title}</b>{(s.summary.Length > 0 ? $"   <color=#9FB4C8><size=11>{s.summary}</size></color>" : "")}";
        s.body.gameObject.SetActive(s.open && !hidden);
    }

    /// Fill a section's text and its header summary (shown when closed and open alike). Other passes may call
    /// this for their own section (the synergy pass: "synergies").
    void SetStatSection(string key, string text, string summary)
    {
        var s = FindStatSection(key);
        if (s == null) return;
        if (s.text != null) s.text.text = text ?? "";
        s.summary = summary ?? "";
        RefreshStatSection(s);
    }

    /// After BuildPerformance: the performance warnings (its "! " lines) for the warnings box at the top.
    /// Read back from perfText rather than by editing Performance.cs, which the synergy pass is changing.
    List<string> PerfWarnings()
    {
        var l = new List<string>();
        if (perfText == null || string.IsNullOrEmpty(perfText.text)) return l;
        foreach (var raw in perfText.text.Split('\n'))
        {
            string line = StripTags(raw).Trim();
            if (line.StartsWith("! ")) l.Add(line.Substring(2));
        }
        return l;
    }

    /// The Performance section has its own header now: drop the block's first "Performance (hover ...)" line
    /// (only if it still reads that way) and keep its hint.
    void TrimPerformanceHeading()
    {
        if (perfText == null) return;
        string t = perfText.text;
        const string Head = "\n<b>Performance</b>";
        if (t == null || !t.StartsWith(Head)) return;
        int nl = t.IndexOf('\n', 1);
        if (nl < 0) return;
        perfText.text = "<size=10><color=#9FB4C8>Hover a line for why.</color></size>\n" + t.Substring(nl + 1);
    }

    /// The warnings box: Problems (won't save / won't build) first, then the performance warnings.
    void FillWarnings(List<string> problems, string lockLine)
    {
        if (problemsText == null) return;
        var perf = PerfWarnings();
        var sb = new System.Text.StringBuilder();
        if (problems.Count > 0)
        {
            sb.Append("<color=#FF8A80><b>Problems</b></color>\n");
            foreach (var p in problems) sb.Append("- ").Append(p).Append('\n');
        }
        if (!string.IsNullOrEmpty(lockLine)) sb.Append(lockLine).Append('\n');
        if (perf.Count > 0)
        {
            sb.Append("<color=#FFB070><b>Warnings</b></color>\n");
            foreach (var w in perf) sb.Append("! ").Append(w).Append('\n');
        }
        if (problems.Count == 0) sb.Insert(0, "<color=#4DFF6E>No problems — ready to save.</color>\n");
        problemsText.text = sb.ToString().TrimEnd('\n');
        if (warnBox != null)
            warnBox.color = problems.Count > 0 ? new Color(0.42f, 0.10f, 0.08f, 0.60f)
                          : perf.Count > 0 || !string.IsNullOrEmpty(lockLine) ? new Color(0.35f, 0.22f, 0.05f, 0.50f)
                          : new Color(0.06f, 0.25f, 0.10f, 0.45f);
        var ps = FindStatSection("performance");
        if (ps != null) { ps.summary = perf.Count > 0 ? $"{perf.Count} warning{(perf.Count == 1 ? "" : "s")}" : "no warnings"; RefreshStatSection(ps); }
    }
}
