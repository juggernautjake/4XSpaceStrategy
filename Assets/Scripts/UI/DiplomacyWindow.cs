using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

// The Diplomacy tab (top bar). Two halves: a fixed "propose a deal" panel (cycle buttons + sliders, so
// no native dropdown is needed), and a live list of every active agreement with a Cancel button each —
// the thing Jacob asked for: "any and all current ongoing trades ... found here ... allow cancellation
// while in the list view." Deals apply and expire in DiplomacyManager; this is only the front end.
public class DiplomacyWindow : MonoBehaviour
{
    public static DiplomacyWindow Instance;

    GameObject root;
    TMP_Text titleText;
    RectTransform dealsList;
    int lastVersion = -1;

    // Proposal state.
    int partnerIdx;
    DealKind kind = DealKind.Alliance;
    ResourceType resource = ResourceType.Energy;
    bool playerGives = true;
    float amountPerYear = 10f;
    int durationYears = 10;
    bool indefinite;

    // Live control labels.
    TMP_Text partnerLabel, kindLabel, resourceLabel, dirLabel, resultLabel;

    public static void Create(Transform parent)
    {
        if (Instance != null) return;
        var go = new GameObject("DiplomacyWindow");
        go.transform.SetParent(parent, false);
        Instance = go.AddComponent<DiplomacyWindow>();
        Instance.Build(parent);
    }

    void Build(Transform parent)
    {
        var content = UIFactory.Window(parent, "Diplomacy", new Vector2(520, 620), out root, out titleText);
        UIFactory.VerticalLayout(content, 8, new RectOffset(12, 12, 12, 12));

        // ---- Propose ----------------------------------------------------------------------------
        UIFactory.Label(content, "<b>PROPOSE A DEAL</b>", UITheme.TitleSize, UITheme.Accent, 26);

        partnerLabel = CycleButton(content, CyclePartner);
        kindLabel = CycleButton(content, CycleKind);
        resourceLabel = CycleButton(content, CycleResource);

        var dirToggle = UIFactory.Toggle(content, "", playerGives, v => { playerGives = v; RefreshControls(); });
        dirLabel = dirToggle.GetComponentInChildren<TMP_Text>();

        UIFactory.LabeledSlider(content, "Amount / year", 1f, 200f, amountPerYear,
            v => amountPerYear = Mathf.Round(v), "F0");
        UIFactory.LabeledSlider(content, "Duration (years)", 1f, DiplomacyManager.MaxDurationYears, durationYears,
            v => durationYears = Mathf.RoundToInt(v), "F0");
        UIFactory.Toggle(content, "Indefinite (until cancelled)", indefinite, v => indefinite = v);

        UIFactory.HoverTint(UIFactory.Button(content, "Offer", DoOffer, 34));
        resultLabel = UIFactory.WrapText(content, "", UITheme.SmallSize, UITheme.SubText);

        // ---- Active agreements ------------------------------------------------------------------
        UIFactory.Label(content, "<b>ACTIVE AGREEMENTS</b>", UITheme.TitleSize, UITheme.Accent, 26);
        var scroll = UIFactory.ScrollView(content, out dealsList);
        var le = scroll.gameObject.AddComponent<LayoutElement>();
        le.flexibleHeight = 1; le.minHeight = 160;

        RefreshControls();
        root.SetActive(false);
    }

    // A full-width button whose label we drive; clicking it runs `onClick` then refreshes the labels.
    TMP_Text CycleButton(RectTransform parent, System.Action onClick)
    {
        var b = UIFactory.Button(parent, "", () => { onClick(); RefreshControls(); }, 30);
        UIFactory.HoverTint(b);
        return b.GetComponentInChildren<TMP_Text>();
    }

    public void Toggle()
    {
        bool show = !root.activeSelf;
        root.SetActive(show);
        if (show)
        {
            lastVersion = -1;              // force the list to rebuild
            RefreshControls();
            root.GetComponent<RectTransform>().SetAsLastSibling();
        }
    }

    void Update()
    {
        if (root == null || !root.activeSelf) return;
        if (DiplomacyManager.Version != lastVersion)
        {
            lastVersion = DiplomacyManager.Version;
            RebuildDeals();
        }
    }

    // ---- proposal controls ---------------------------------------------------------------------
    List<Faction> Partners() => DiplomacyManager.Partners();

    void CyclePartner() { var p = Partners(); if (p.Count > 0) partnerIdx = (partnerIdx + 1) % p.Count; }
    void CycleKind() { kind = (DealKind)(((int)kind + 1) % 4); }
    void CycleResource() { resource = (ResourceType)(((int)resource + 1) % 4); }

    void RefreshControls()
    {
        var partners = Partners();
        if (partners.Count == 0)
        {
            partnerLabel.text = "◄  (no empires in play)  ►";
        }
        else
        {
            partnerIdx = Mathf.Clamp(partnerIdx, 0, partners.Count - 1);
            var p = partners[partnerIdx];
            partnerLabel.text = $"◄  {p.name}  —  {p.relation}  ►";
        }

        kindLabel.text = $"◄  {DiplomacyManager.KindName(kind)}  ►";

        bool isResource = kind == DealKind.ResourceFlow;
        resourceLabel.text = isResource ? $"◄  {resource}  ►" : "◄  (resource — trade deals only)  ►";
        if (dirLabel != null) dirLabel.text = !isResource ? "(direction — trade deals only)"
                                            : playerGives ? "You send the resource" : "They send the resource";
    }

    void DoOffer()
    {
        var partners = Partners();
        if (partners.Count == 0) { resultLabel.text = "There are no rival empires to deal with."; return; }
        var partner = partners[Mathf.Clamp(partnerIdx, 0, partners.Count - 1)];
        bool ok = DiplomacyManager.Propose(partner, kind, resource, amountPerYear, playerGives,
                                           durationYears, indefinite, out string msg);
        resultLabel.text = (ok ? "<color=#5AD88C>" : "<color=#FF8F85>") + msg + "</color>";
    }

    // ---- active-agreements list ----------------------------------------------------------------
    void RebuildDeals()
    {
        if (dealsList == null) return;
        for (int i = dealsList.childCount - 1; i >= 0; i--) Destroy(dealsList.GetChild(i).gameObject);

        var all = DiplomacyManager.All;
        if (all.Count == 0)
        {
            UIFactory.Label(dealsList, "<i>No active agreements.</i>", UITheme.SmallSize, UITheme.SubText, 24);
            return;
        }

        foreach (var deal in all)
        {
            var captured = deal;
            var row = UIFactory.Panel(dealsList, "Deal", UITheme.PanelBg);
            var hl = row.gameObject.AddComponent<HorizontalLayoutGroup>();
            hl.padding = new RectOffset(8, 8, 4, 4); hl.spacing = 8;
            hl.childControlWidth = true; hl.childControlHeight = true; hl.childForceExpandWidth = false;
            hl.childAlignment = TextAnchor.MiddleLeft;
            row.gameObject.AddComponent<LayoutElement>().minHeight = 30;

            var t = UIFactory.Text(row.transform, DiplomacyManager.Describe(captured), UITheme.SmallSize, UITheme.Text);
            t.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1;

            // Rebuilt button -> no HoverTint (documented strobe on rebuilt buttons).
            UIFactory.Button(row.transform, "Cancel", () => DiplomacyManager.Cancel(captured), 26);
        }
    }
}
