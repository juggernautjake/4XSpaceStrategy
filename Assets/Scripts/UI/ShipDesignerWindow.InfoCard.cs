using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// ============================================================================================
// SHIP DESIGNER — PART INFO CARD (2026-12-14 designer browser)
//
// Jacob: "make sure we can read about the different parts easily and understand quickly what they do". The
// selected part's details used to be a dense text block at the bottom of the stats column, shown only once
// the part was picked. Now a CARD appears beside the parts list while you hover a row, and (after a short rest,
// so it doesn't flicker while you paint) at the top right of the build view while you hover a placed piece:
//
//   header   the part's art, name in its system colour, category / kind / mark, race, and its status
//            (your brush / locked: the research it needs / not on this hull)
//   What it does   the part's own blurb + a plain-language paragraph written per category and family
//                  (WhatItDoes: guns by family, point defence by type, shields, armour, drives, reactors, ...)
//   Stats    a table, with green / red deltas against the part you are painting with (the selected one)
//   Footprint      power, mass, interior, cost, supply, control use (per cell), with deltas
//   Firing arc     weapons and point defence: the arc and how it is aimed
//   Placement      the rules: faces open space / may be buried / spinal along the keel / interior / hull limits
//   Synergies      the adjacency bonuses the game already has (reactor feed, fire control, Shield Tap,
//                  Fabrication Line, armour cover) + a placeholder line for the synergy pass (ShipSynergy)
//   Unlock         the tech that unlocks it, researched or not, and race exclusivity
//   More details   the old full tooltip (ComponentTip), folded, so nothing the old block said is lost
//
// The card is a child of the window content (NOT gridHolder: EnsureGrid destroys gridHolder's children),
// anchored to the build area's left edge (browser) or right edge (build view), so it follows the window when
// it is resized or restored from full screen. Its height fits its text, capped to the window, and the body
// scrolls. Pin keeps it open on that part; X closes it. A build-view card never takes the pointer (it would
// steal the hover that summoned it); "Part cards in the build view" in the Controls panel turns them off.
// ============================================================================================
public partial class ShipDesignerWindow
{
    const float IcWidth = 390f, IcHeadH = 66f;
    const string IcBuildCardsKey = "ShipDesigner.BuildViewCards";

    RectTransform icRoot, icBodyContent;
    CanvasGroup icGroup;
    RawImage icIcon;
    TMP_Text icTitle, icSub, icBody, icMore, icPinLabel, icMoreLabel;
    ScrollRect icScroll;
    string icShownId;               // the part on the card (null = hidden)
    int icShownSource;              // 0 hidden, 1 the parts list, 2 the build view
    string icShownSel;              // the brush it was compared with
    int icShownGroup = int.MinValue;
    string icPinnedId;
    string icRowHoverId;
    float icRowEnterAt, icRowExitAt = -10f;
    bool icCardHovered;
    bool icMoreOpen;
    bool icBuildCards = true;
    string icBuildHoverId;
    Vector3Int icBuildHoverCell = new Vector3Int(-1, -1, 0);
    float icBuildHoverSince;

    // ---- hooks ---------------------------------------------------------------------------------------
    /// Build(): the card, hidden. Built last so it draws over the build view and the stats column.
    void BuildInfoCard(RectTransform content)
    {
        try { icBuildCards = PlayerPrefs.GetInt(IcBuildCardsKey, 1) != 0; } catch { icBuildCards = true; }
        var go = UIFactory.NewUI(content, "PartInfoCard");
        icRoot = go.GetComponent<RectTransform>();
        var bg = go.AddComponent<Image>();
        bg.color = new Color(0.04f, 0.07f, 0.12f, 0.97f);
        var ol = go.AddComponent<Outline>();
        ol.effectColor = UITheme.AccentDim; ol.effectDistance = new Vector2(1f, -1f);
        icGroup = go.AddComponent<CanvasGroup>();
        var hov = go.AddComponent<DesignerPartHover>();
        hov.onEnter = () => icCardHovered = true;
        hov.onExit = () => icCardHovered = false;

        // Header: art, name, sub line, Pin and X.
        icIcon = UIFactory.NewUI(icRoot, "Art").AddComponent<RawImage>();
        icIcon.raycastTarget = false;
        var irt = icIcon.rectTransform;
        irt.anchorMin = irt.anchorMax = new Vector2(0f, 1f); irt.pivot = new Vector2(0f, 1f);
        irt.sizeDelta = new Vector2(52f, 52f); irt.anchoredPosition = new Vector2(8f, -7f);

        icTitle = UIFactory.Text(icRoot, "", UITheme.HeaderSize + 1, UITheme.Text, TextAlignmentOptions.TopLeft);
        icTitle.textWrappingMode = TextWrappingModes.NoWrap; icTitle.overflowMode = TextOverflowModes.Ellipsis;
        var trt = icTitle.rectTransform;
        trt.anchorMin = new Vector2(0f, 1f); trt.anchorMax = new Vector2(1f, 1f); trt.pivot = new Vector2(0f, 1f);
        trt.offsetMin = new Vector2(68f, -30f); trt.offsetMax = new Vector2(-70f, -6f);

        icSub = UIFactory.Text(icRoot, "", UITheme.SmallSize, UITheme.SubText, TextAlignmentOptions.TopLeft);
        icSub.textWrappingMode = TextWrappingModes.Normal; icSub.overflowMode = TextOverflowModes.Ellipsis;
        var srt = icSub.rectTransform;
        srt.anchorMin = new Vector2(0f, 1f); srt.anchorMax = new Vector2(1f, 1f); srt.pivot = new Vector2(0f, 1f);
        srt.offsetMin = new Vector2(68f, -IcHeadH + 2f); srt.offsetMax = new Vector2(-8f, -30f);

        var pin = UIFactory.Button(icRoot, "Pin", TogglePinCard, 22);
        PlaceCorner(pin.GetComponent<RectTransform>(), new Vector2(-36f, -6f), 38f);
        icPinLabel = pin.GetComponentInChildren<TMP_Text>();
        icPinLabel.fontSize = UITheme.SmallSize;
        UIFactory.Tooltip(pin.gameObject, "Keep this card open on this part (it stops following the pointer) until you unpin or close it.");
        var close = UIFactory.Button(icRoot, "X", CloseCard, 22);
        PlaceCorner(close.GetComponent<RectTransform>(), new Vector2(-6f, -6f), 26f);
        close.GetComponentInChildren<TMP_Text>().fontSize = UITheme.SmallSize;

        // Body: a scroll view, so a long card never runs off a small window.
        var bodyArea = UIFactory.NewUI(icRoot, "Body").GetComponent<RectTransform>();
        bodyArea.anchorMin = Vector2.zero; bodyArea.anchorMax = Vector2.one;
        bodyArea.offsetMin = new Vector2(4f, 4f); bodyArea.offsetMax = new Vector2(-4f, -IcHeadH);
        icScroll = UIFactory.ScrollView(bodyArea, out icBodyContent);
        var vl = icBodyContent.GetComponent<VerticalLayoutGroup>();
        vl.spacing = 4; vl.padding = new RectOffset(6, 6, 2, 6);
        icBody = UIFactory.WrapText(icBodyContent, "", UITheme.BodySize - 1, UITheme.Text);
        var more = UIFactory.Button(icBodyContent, "", () => { icMoreOpen = !icMoreOpen; ApplyMore(); FitCard(); }, 22);
        icMoreLabel = more.GetComponentInChildren<TMP_Text>();
        icMoreLabel.fontSize = UITheme.SmallSize; icMoreLabel.alignment = TextAlignmentOptions.Left; icMoreLabel.margin = new Vector4(8, 0, 4, 0);
        more.GetComponent<Image>().color = UITheme.HeaderBg;
        icMore = UIFactory.WrapText(icBodyContent, "", UITheme.SmallSize, UITheme.Text);
        ApplyMore();

        go.SetActive(false);
    }

    static void PlaceCorner(RectTransform rt, Vector2 pos, float w)
    {
        rt.anchorMin = rt.anchorMax = new Vector2(1f, 1f); rt.pivot = new Vector2(1f, 1f);
        rt.sizeDelta = new Vector2(w, 22f); rt.anchoredPosition = pos;
    }

    void ApplyMore()
    {
        if (icMoreLabel != null) icMoreLabel.text = $"{(icMoreOpen ? "▼" : "►")}  More details <color=#9FB4C8><size=10>(every number, as the old tooltip)</size></color>";
        if (icMore != null) icMore.gameObject.SetActive(icMoreOpen);
    }

    /// A parts-list row: the pointer came in / went out.
    void CardRowEnter(string id) { icRowHoverId = id; icRowEnterAt = Time.unscaledTime; }
    void CardRowExit(string id)
    {
        if (icRowHoverId != id) return;
        icRowHoverId = null;
        icRowExitAt = Time.unscaledTime;
    }

    /// The right column's "Part card" button: pin the brush's card.
    void PinCardFor(string id)
    {
        if (ShipComponents.Get(id) == null) return;
        icPinnedId = id;
        icShownId = null;   // force a refill
    }

    void TogglePinCard()
    {
        icPinnedId = icPinnedId == null ? icShownId : null;
        if (icPinnedId == null && icShownSource == 1) icRowExitAt = Time.unscaledTime;   // stays while the pointer is on it
        RefreshPinLabel();
    }

    void CloseCard()
    {
        icPinnedId = null;
        icRowHoverId = null;
        icRowExitAt = -10f;
        HideCard();
    }

    void HideCard()
    {
        icShownId = null;
        icShownSource = 0;
        icCardHovered = false;
        if (icRoot != null && icRoot.gameObject.activeSelf) icRoot.gameObject.SetActive(false);
    }

    void SetBuildViewCards(bool on)
    {
        icBuildCards = on;
        try { PlayerPrefs.SetInt(IcBuildCardsKey, on ? 1 : 0); PlayerPrefs.Save(); } catch { }
        if (!on && icShownSource == 2) HideCard();
    }

    /// Every frame (TickDesignerBrowser): which part, if any, the card should show, and from where.
    void TickInfoCard()
    {
        if (icRoot == null || working == null) return;
        float now = Time.unscaledTime;
        string want = null; int src = 0;
        if (icPinnedId != null) { want = icPinnedId; src = 1; }
        else if (icRowHoverId != null) { if (now - icRowEnterAt > 0.12f || icShownSource == 1) { want = icRowHoverId; src = 1; } }
        else if (icShownSource == 1 && (icCardHovered || now - icRowExitAt < 0.35f)) { want = icShownId; src = 1; }   // on its way to the card
        else if (icBuildCards && !v3On)
        {
            string id = BuildHoverPartId();
            if (id != icBuildHoverId || hover != icBuildHoverCell) { icBuildHoverId = id; icBuildHoverCell = hover; icBuildHoverSince = now; }
            if (id != null && now - icBuildHoverSince > 0.45f) { want = id; src = 2; }
        }
        if (want == null) { if (icShownSource != 0) HideCard(); return; }

        // 2026-12-15: keep the card on top. It was raised only when it was (re)filled, so a pinned card went UNDER
        // the Controls panel or View 3D opened after it (both raise themselves) and looked like it never opened.
        if (icRoot.gameObject.activeSelf && icRoot.parent != null && icRoot.GetSiblingIndex() != icRoot.parent.childCount - 1)
            icRoot.SetAsLastSibling();

        int group = int.MinValue;
        if (src == 2) { var p = working.At(hover.x, hover.y, hover.z); if (p != null) group = p.group; }
        if (want == icShownId && src == icShownSource && selectedComponent == icShownSel && group == icShownGroup) return;
        var c = ShipComponents.Get(want);
        if (c == null) { HideCard(); return; }
        icShownId = want; icShownSource = src; icShownSel = selectedComponent; icShownGroup = group;
        FillCard(c, src);
    }

    /// The part under the pointer in the build view, while nothing is being painted.
    string BuildHoverPartId()
    {
        if (stroke != Stroke.None || Input.GetMouseButton(0) || Input.GetMouseButton(1) || Input.GetMouseButton(2)) return null;
        if (!IsCell(hover) || !working.InGrid(hover.x, hover.y, hover.z)) return null;
        var p = working.At(hover.x, hover.y, hover.z);
        return p != null ? p.id : null;
    }

    void RefreshPinLabel()
    {
        if (icPinLabel != null) icPinLabel.text = icPinnedId != null ? "<b>Pinned</b>" : "Pin";
    }

    // ---- the card's content ----------------------------------------------------------------------------
    void FillCard(ComponentDef c, int src)
    {
        var hull = working.Hull;
        // Place: beside the parts list, or the build view's top-right corner (clear of the forward arrow).
        if (src == 2)
        {
            icRoot.anchorMin = icRoot.anchorMax = new Vector2(0.70f, 1f); icRoot.pivot = new Vector2(1f, 1f);
            icRoot.anchoredPosition = new Vector2(-8f, -TopBar - 30f);
        }
        else
        {
            icRoot.anchorMin = icRoot.anchorMax = new Vector2(0.215f, 1f); icRoot.pivot = new Vector2(0f, 1f);
            icRoot.anchoredPosition = new Vector2(2f, -TopBar);
        }
        icGroup.blocksRaycasts = src == 1;
        icGroup.alpha = src == 2 ? 0.94f : 1f;
        if (!icRoot.gameObject.activeSelf) icRoot.gameObject.SetActive(true);
        icRoot.SetAsLastSibling();
        RefreshPinLabel();

        icIcon.texture = ShipComponentArt.Primary(c);
        string hex = ShipComponentArt.Hex(c);
        icTitle.text = $"{ResourceIcons.Tag(ResourceIcons.For(c))}<color=#{hex}><b>{c.name}</b></color>";
        string lockWhy = PbLockWhy(c, hull);
        string status = c.id == selectedComponent && lockWhy.Length == 0 ? "<color=#4DFF6E>your brush</color>"
                      : lockWhy.StartsWith("not on this hull") ? $"<color=#FF8A80>not on this hull</color>"
                      : lockWhy.Length > 0 ? $"<color=#FFB070>locked</color>"
                      : "<color=#9FB4C8>available</color>";
        string race = c.species >= 0 ? $" · <color=#C9A94D>{ShipComponents.RaceAdjective(c.species)} only</color>" : "";
        icSub.text = $"{ShipPieces.CategoryName(ShipPieces.CategoryOf(c))} · {KindLabel(c)}{(c.mark > 1 ? $" · mark {c.mark}" : "")}{race}\n{status}";

        var sel = ShipComponents.Get(selectedComponent);
        bool compare = sel != null && sel.id != c.id;
        var sb = new StringBuilder();

        CardHead(sb, "What it does");
        sb.Append(WhatItDoes(c)).Append('\n');
        if (lockWhy.Length > 0) sb.Append($"<color=#FFB070>{char.ToUpperInvariant(lockWhy[0])}{lockWhy.Substring(1)}.</color>\n");

        // ---- stats table ----
        int before = sb.Length;
        CardHead(sb, compare ? $"Stats  <size=11><color=#9FB4C8>(vs your brush: {sel.name})</color></size>" : "Stats");
        int head = sb.Length;
        void Row(string label, float mine, float other, bool higherBetter, string fmt, string unit = "")
        {
            if (Mathf.Abs(mine) < 0.0001f && (!compare || Mathf.Abs(other) < 0.0001f)) return;
            sb.Append($"<color=#9FB4C8>{label}</color><pos=44%>{mine.ToString(fmt)}{unit}");
            if (compare) sb.Append("<pos=72%>").Append(Delta(mine, other, higherBetter, fmt));
            sb.Append('\n');
        }
        ComponentDef o = compare ? sel : c;
        Row("Damage / day", c.damage * c.fireRate, o.damage * o.fireRate, true, "0.#");
        Row("Damage / shot", c.damage, o.damage, true, "0.#");
        Row("Shots / day", c.fireRate, o.fireRate, true, "0.##");
        Row("Accuracy", c.accuracy * 100f, o.accuracy * 100f, true, "0", "%");
        Row("Tracking", c.tracking * 100f, o.tracking * 100f, true, "0", "%");
        Row("Range", c.range, o.range, true, "0");
        Row("Point defence", c.pdValue, o.pdValue, true, "0");
        Row("Armour", c.armor, o.armor, true, "0");
        Row("Hull HP", c.hp, o.hp, true, "0");
        Row("Shields", c.shield, o.shield, true, "0");
        Row("Shield regen / day", c.shieldRegen, o.shieldRegen, true, "0.#");
        Row("Thrust", c.thrust, o.thrust, true, "0.#");
        Row("Evasion", c.evasion * 100f, o.evasion * 100f, true, "0", "%");
        Row("Sensors", c.sensor, o.sensor, true, "0");
        Row("FTL rating", c.ftlDrive, o.ftlDrive, true, "0.#");
        Row("Labour", c.labor, o.labor, true, "0.#");
        Row("Mining", c.mining, o.mining, true, "0.#");
        Row("Survey speed", c.survey * 100f, o.survey * 100f, true, "0", "%");
        Row("Cargo bays", c.cargo, o.cargo, true, "0");
        Row("Hangar", c.hangar, o.hangar, true, "0.##");
        Row("Fleet command", c.command, o.command, true, "0");
        float cpr = DesignBalance.Current.controlPerRoom;
        Row("Control capacity", c.control * cpr, o.control * cpr, true, "0");
        Row("Stealth", c.stealth * 100f, o.stealth * 100f, true, "0", "%");
        if (c.armor > 0f) sb.Append($"<color=#9FB4C8>Armour vs</color><pos=44%>kinetic ×{c.vsKinetic:0.#} · energy ×{c.vsEnergy:0.#} · explosive ×{c.vsExplosive:0.#}\n");
        if (c.vsShields > 1.001f) sb.Append($"<color=#9FB4C8>Vs shields</color><pos=44%>×{c.vsShields:0.##} damage\n");
        if (sb.Length == head) sb.Length = before;   // nothing to tabulate (a frame block): no empty heading

        // ---- footprint ----
        CardHead(sb, "Footprint  <size=11><color=#9FB4C8>(per cell)</color></size>");
        string PowerText(ComponentDef d) => d.power > 0f ? $"draws {d.power:0.#}" : d.power < 0f ? $"<color=#4DFF6E>makes {-d.power:0.#}</color>" : "none";
        sb.Append($"<color=#9FB4C8>Power</color><pos=44%>{PowerText(c)}");
        if (compare) sb.Append("<pos=72%>").Append(Delta(c.power, o.power, false, "0.#"));
        sb.Append('\n');
        sb.Append($"<color=#9FB4C8>Mass</color><pos=44%>{ShipDesign.TileMass(c):0.##}");
        if (compare) sb.Append("<pos=72%>").Append(Delta(ShipDesign.TileMass(c), ShipDesign.TileMass(o), false, "0.##"));
        sb.Append('\n');
        sb.Append($"<color=#9FB4C8>Interior space</color><pos=44%>{(ShipDesign.IsArmour(c) ? "none" : "1 cell")}\n");
        sb.Append($"<color=#9FB4C8>Cost</color><pos=44%>{ResourceIcons.Price(c.metal, c.energy, CostKind.Ship)}");
        if (compare) sb.Append("<pos=72%>").Append(Delta(c.metal + c.energy, o.metal + o.energy, false, "0"));
        sb.Append('\n');
        // 2026-12-15 cost breakdown: what this part already costs on the bench design, and its share of the total.
        {
            int tiles = 0; float pm = 0f, pe = 0f;
            foreach (var p in working.parts)
            {
                if (p.id != c.id) continue;
                float vol = p.shape != 0 && ShipDesign.IsArmour(c) ? ShipShapes.Volume(p.shape) : 1f;
                tiles++; pm += c.metal * vol; pe += c.energy * vol;
            }
            if (tiles > 0 && lastStats != null)
            {
                float tot = Mathf.Max(1f, lastStats.metal + lastStats.energy);
                sb.Append($"<color=#9FB4C8>On this design</color><pos=44%>{tiles} tile{(tiles == 1 ? "" : "s")}: {ResourceIcons.Price(Mathf.RoundToInt(pm), Mathf.RoundToInt(pe), water: 0)} " +
                          $"<color=#9FB4C8>({(pm + pe) / tot * 100f:0}% of the ship)</color>\n");
            }
        }
        if (c.supply > 0f || (compare && o.supply > 0f))
        {
            sb.Append($"<color=#9FB4C8>Supply / day</color><pos=44%>{c.supply:0.##}");
            if (compare) sb.Append("<pos=72%>").Append(Delta(c.supply, o.supply, false, "0.##"));
            sb.Append('\n');
        }
        int cc = ShipDesign.ControlCost(c);
        if (cc > 0) sb.Append($"<color=#9FB4C8>Control use</color><pos=44%>{cc} per system\n");

        // ---- arcs ----
        if (ShipDesign.HasArc(c))
        {
            CardHead(sb, "Firing arc");
            float arc = ShipDesign.ArcOf(c);
            if (c.spinal) sb.Append($"{arc:0}° straight ahead, along the keel: aim the whole ship.\n");
            else sb.Append($"{(arc >= 359.9f ? "All-round (360°)" : $"{arc:0}°")}{(c.heavyMount ? " — a heavy mount that barely traverses" : "")}. " +
                           "It faces out toward the open space it touches; Shift+wheel (3D) or the wheel (Plan) turns it 45° a notch, R / Shift+R ±90°. " +
                           "The Arcs button shows every arc.\n");
        }

        // ---- placement ----
        CardHead(sb, "Placement");
        foreach (var line in PlacementRules(c, hull)) sb.Append("• ").Append(line).Append('\n');

        // ---- synergies ----
        CardHead(sb, "Synergies");
        foreach (var line in SynergyHints(c)) sb.Append("• ").Append(line).Append('\n');
        // 2026-12-14: placeholder for the synergy pass (ShipSynergy): it can name more pairings here.
        sb.Append("<size=11><color=#9FB4C8>More pairings come with the synergy pass; the Synergies section on the right lists the ones this design has.</color></size>\n");

        // ---- unlock ----
        CardHead(sb, "Unlock");
        if (string.IsNullOrEmpty(c.tech)) sb.Append("Available from the start.");
        else
        {
            bool have = ShipComponents.Unlocked(c);
            sb.Append($"Research <color=#C9A94D>{ShipDesignLibrary.TechName(c.tech)}</color> — {(have ? "<color=#4DFF6E>done</color>" : "<color=#FFB070>not researched yet</color>")}.");
        }
        if (c.species >= 0) sb.Append($" A {ShipComponents.RaceAdjective(c.species)} design: only that race builds it (any race in Dev Mode).");
        sb.Append('\n');

        // ---- the placed system under the pointer (build-view card) ----
        if (src == 2)
        {
            var part = working.At(hover.x, hover.y, hover.z);
            if (part != null)
            {
                var sys = working.PartsOf(part.group);
                int n = Mathf.Max(1, sys.Count);
                bool faces = working.SystemExposed(sys);
                CardHead(sb, "This placed system");
                sb.Append($"{n} cell{(n == 1 ? "" : "s")} of {c.name}{(ShipDesign.NeedsExterior(c) ? (faces ? " · <color=#4DFF6E>faces space</color>" : " · <color=#FF6659>enclosed: needs open space</color>") : "")}. " +
                          "Ctrl+click picks it up as your brush; right-drag erases; R / Shift+R turn it. The stats column shows its scaled numbers.\n");
            }
        }
        else sb.Append("\n<size=11><color=#9FB4C8>Click the row to paint with it · ★ adds it to Favourites · Pin keeps this card open.</color></size>");

        icBody.text = sb.ToString();
        icMore.text = ComponentTip(c);
        ApplyMore();
        FitCard();
        if (icScroll != null) icScroll.verticalNormalizedPosition = 1f;
    }

    static void CardHead(StringBuilder sb, string title)
    {
        if (sb.Length > 0) sb.Append("<size=6>\n</size>");
        sb.Append($"<color=#57C7FF><b>{title}</b></color>\n");
    }

    static string Delta(float mine, float other, bool higherBetter, string fmt)
    {
        float d = mine - other;
        if (Mathf.Abs(d) < 0.0005f) return "<color=#6F7E8C>=</color>";
        bool good = (d > 0f) == higherBetter;
        return $"<color=#{(good ? "4DFF6E" : "FF6659")}>{(d > 0f ? "+" : "")}{d.ToString(fmt)}</color>";
    }

    /// The card's height: its text, capped to the window (the body scrolls past that).
    void FitCard()
    {
        if (icRoot == null || icBodyContent == null) return;
        LayoutRebuilder.ForceRebuildLayoutImmediate(icBodyContent);
        float want = IcHeadH + LayoutUtility.GetPreferredHeight(icBodyContent) + 10f;
        var parent = icRoot.parent as RectTransform;
        float max = parent != null ? parent.rect.height - TopBar - 40f : 700f;
        icRoot.sizeDelta = new Vector2(IcWidth, Mathf.Clamp(want, 140f, Mathf.Max(140f, max)));
    }

    // ---- plain-language text -----------------------------------------------------------------------------
    static string KindLabel(ComponentDef c)
    {
        if (c.structure) return "structure";
        switch (c.kind)
        {
            case ComponentKind.Weapon:
                switch (c.family)
                {
                    case WeaponFamily.Kinetic: return "kinetic weapon";
                    case WeaponFamily.Energy: return "energy weapon";
                    case WeaponFamily.Explosive: return "missile / torpedo";
                    case WeaponFamily.Hangar: return "hangar";
                    case WeaponFamily.PlanetBuster: return "siege weapon";
                    case WeaponFamily.Bombard: return "bombardment";
                    default: return "weapon";
                }
            case ComponentKind.PointDefense: return "point defence";
            case ComponentKind.Power: return c.power < 0f ? "reactor" : "power";
            case ComponentKind.Thruster: return "drive";
            case ComponentKind.Armor: return c.armor > 0f ? "armour" : "hull frame";
            case ComponentKind.Shield: return "shield";
            case ComponentKind.Sensor: return "sensor";
            case ComponentKind.Bay: return "bay";
            case ComponentKind.Command: return "control";
            default: return c.ftlDrive > 0f ? "FTL drive" : c.stealth > 0f ? "cloak" : "special";
        }
    }

    /// "What it does": the part's own blurb, then 2–3 plain sentences for its category / family (written once
    /// here, so every part has them, including the ones whose blurb is a single line).
    static string WhatItDoes(ComponentDef c)
    {
        string blurb = string.IsNullOrEmpty(c.blurb) ? "" : c.blurb.Trim() + " ";
        return blurb + "<color=#C8D6E5>" + CategoryPlain(c) + "</color>";
    }

    static string CategoryPlain(ComponentDef c)
    {
        if (c.structure)
        {
            var a = ShipPieces.ArchOf(c);
            if (a == PieceArch.Wing || a == PieceArch.DeltaWing || a == PieceArch.Fin)
                return "A wing or fin: light structure that gives the ship its silhouette and lifts its evasion. It uses no interior space; R / Shift+R turn it.";
            return "Structure (a strut, spine or bulkhead): shapes and braces the hull cheaply. It uses no interior space, weighs little and gives little protection; R / Shift+R turn it.";
        }
        switch (c.kind)
        {
            case ComponentKind.Weapon:
                switch (c.family)
                {
                    case WeaponFamily.Kinetic:
                        return "A kinetic gun fires solid rounds: hard-hitting and cheap on power, but less accurate, and evasive targets shrug off much of it. Best against big, slow ships.";
                    case WeaponFamily.Energy:
                        return "An energy weapon is very accurate (never perfect) and tracks well, so it suits fast targets, but it draws power to fire: make sure your reactors keep up.";
                    case WeaponFamily.Explosive:
                        return "Missiles and torpedoes: middling accuracy, but their tracking cancels the target's evasion. Enemy point defence can shoot them down.";
                    case WeaponFamily.Hangar:
                        return "Launches squadrons of strike craft that fight on their own and re-grow over time. Capital and carrier hulls only.";
                    case WeaponFamily.PlanetBuster:
                        return "A siege weapon: the only thing that meaningfully damages a world itself. It does not fire at ships.";
                    case WeaponFamily.Bombard:
                        return "Shells the cities and buildings of a world below; it barely scratches the planet and does not fire at ships.";
                    default: return "A weapon.";
                }
            case ComponentKind.PointDefense:
                string kind = c.pd == PdType.Flak ? "Flak fills the sky with bursts, good against swarms."
                            : c.pd == PdType.Pdc ? "Close-in guns (PDC) are the last wall of fire right around the hull."
                            : "Tracking mounts pick off single targets accurately.";
                return "Point defence shoots down incoming missiles, torpedoes and strike craft before they hit. " + kind;
            case ComponentKind.Shield:
                return "Projects an energy screen that soaks damage before it reaches armour and hull, and refills over time. More shield blocks make a bigger screen; it draws power.";
            case ComponentKind.Armor:
                if (c.armor > 0f)
                    return "Armour plating: hits must get through it before the hull takes damage. It uses no interior space but is the heaviest thing per cell — plate the faces enemies will shoot at.";
                return "Hull frame: fills out the ship's shape cheaply. It uses no interior space, is light, and gives little protection.";
            case ComponentKind.Thruster:
                return "A drive pushes the ship: more thrust for its mass means faster acceleration, a higher top speed and quicker turns. Its nozzle must face open space, pointing astern.";
            case ComponentKind.Power:
                if (c.power < 0f)
                    return "A reactor makes the power that weapons, shields and drives draw. If the ship draws more than it makes, they are all throttled. It can be buried deep inside the hull.";
                return "Power equipment.";
            case ComponentKind.Sensor:
                return "Sees farther through the fog of war, and gives the guns near it fire control (better tracking). A warship with no sensor shoots worse.";
            case ComponentKind.Bay:
                if (c.labor > 0f) return "A construction bay gives the ship labour: it builds stations and sites and helps the world it docks at.";
                if (c.mining > 0f) return "A mining bay digs metal from the world the ship is parked over.";
                if (c.survey > 0f) return "A science lab: the ship surveys worlds faster and crews deep surveys.";
                if (c.cargo > 0f) return "A cargo hold: a Cargo Ship with more holds runs a bigger supply route.";
                if (c.hangar > 0f) return "A hangar launches and re-grows strike craft.";
                if (c.command > 0f) return "Fleet command: lets a flagship lead more ships.";
                return "A utility bay.";
            case ComponentKind.Command:
                if (c.control > 0f)
                    return "A Control Room crews the ship: each gives control capacity, and every system uses one point. Every ship but a fighter or bomber squadron needs one.";
                return "Command equipment.";
            default:
                if (c.ftlDrive > 0f) return "An FTL drive: the ship can jump between stars once the design's total drive rating reaches what its size needs.";
                if (c.stealth > 0f) return "A cloak: enemies have to come much closer to pick the ship out.";
                return "";
        }
    }

    /// The placement rules for a part, one line each (the same rules the paint verdict and Problems apply).
    static System.Collections.Generic.List<string> PlacementRules(ComponentDef c, HullBalance hull)
    {
        var l = new System.Collections.Generic.List<string>();
        if (c.spinal)
            l.Add($"Spinal: along the keel, with nothing of the ship ahead of it in its row; one per design; needs a hull of size {DesignBalance.SpinalMinSize}+; grows with hull size.");
        else if (ShipDesign.NeedsExterior(c))
            l.Add($"<color=#FFB070>Must touch open space</color>: its {ShipDesign.MountName(c)} can't be enclosed, and armour over its face doesn't count.");
        else l.Add("May sit anywhere, even fully enclosed (burying it protects it).");
        l.Add(ShipDesign.IsArmour(c) ? "Uses no interior space (adds mass)." : "Uses one cell of the hull's interior space.");
        if (c.IsWeapon && !c.spinal) l.Add("A bigger system is more guns: each extra cell adds +10% damage and +3% accuracy (to +50% / +15%).");
        if (c.kind == ComponentKind.Thruster)
            l.Add("R / Shift+R turn it: only drives pushing astern add thrust; sideways or vertical ones are manoeuvring thrusters (evasion ×1.5).");
        else if (c.structure) l.Add("R / Shift+R turn it (yaw / pitch).");
        else if (ShipDesign.IsArmour(c)) l.Add("Pick a plate shape in the shape row (cube, slope, half, corner...); R / Shift+R turn a shaped plate.");
        if (c.control > 0f) l.Add("Every hull but a fighter or bomber squadron needs at least one.");
        if (c.flagshipOnly) l.Add("Flagship hulls only.");
        if (c.hangarOnly) l.Add("Capital and carrier hulls only.");
        if (c.ftlDrive > 0f) l.Add("Not on squadrons.");
        if (hull != null && !ShipComponents.AllowedOn(c, hull, out string why)) l.Add($"<color=#FF8A80>Not on this hull ({hull.name}): {why}.</color>");
        return l;
    }

    /// The adjacency bonuses the game already applies (ShipLayout), named where they touch this part.
    static System.Collections.Generic.List<string> SynergyHints(ComponentDef c)
    {
        var l = new System.Collections.Generic.List<string>();
        if (c.IsWeapon && c.family == WeaponFamily.Energy)
            l.Add($"Touching a reactor: fires +{ShipLayout.FeedRatePerContact * 100f:0}% faster per contact (to +{ShipLayout.FeedRateCap * 100f:0}%).");
        if (c.IsWeapon && c.family == WeaponFamily.Kinetic)
            l.Add($"Touching a reactor: hits +{ShipLayout.FeedDamagePerContact * 100f:0}% harder per contact (to +{ShipLayout.FeedDamageCap * 100f:0}%).");
        if (c.IsWeapon && c.family != WeaponFamily.PlanetBuster && c.family != WeaponFamily.Bombard)
            l.Add($"Within {ShipLayout.FireControlReach} cells of a Sensor: +{ShipLayout.FireControlTracking:0.##} tracking (fire control).");
        if (c.kind == ComponentKind.Sensor)
            l.Add($"Guns within {ShipLayout.FireControlReach} cells get fire control: +{ShipLayout.FireControlTracking:0.##} tracking.");
        if (c.kind == ComponentKind.Power && c.power < 0f)
            l.Add("Energy guns touching it fire faster, kinetic guns hit harder (reactor feed); shield blocks against it regen faster (Shield Tap).");
        if (c.kind == ComponentKind.Shield)
            l.Add("Against a reactor: up to +30% regen (Shield Tap).");
        if (c.labor > 0f) l.Add("Touching a Mining Bay: +25% labour (Fabrication Line, to +50%).");
        if (c.mining > 0f) l.Add("Touching a Construction Bay: that bay works +25% faster (Fabrication Line).");
        if (c.kind == ComponentKind.Armor && c.armor > 0f)
            l.Add("On an outer face: hits on that face meet more armour (armour cover), and it shields the blocks behind it from being knocked out.");
        if (c.kind == ComponentKind.Thruster)
            l.Add("Balance drives either side of the keel: thrust off the centre of mass is wasted.");
        if (l.Count == 0) l.Add("None known for this part yet.");
        return l;
    }
}
