using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

// ============================================================================================
// RESEARCH WINDOW — secret techs v2 and the Dev tree view (2026-12-10, tech tree v2 phase A5).
//
// What the tree shows (InView, which replaces TechManager.IsVisible in the layout and the detail card):
//   * normal play — every visible tech, plus a "?" node for each Mystery-mode secret at Rumour / Fragment
//     (TechDiscovery). A "?" wears a question-mark emblem (a Fragment adds the real tech's glyph as its badge),
//     sits where its prerequisites would put it but draws no links, and can only be selected: its card is the
//     clue journal. Hidden-mode secrets are absent until understood.
//   * Dev Mode — "Tree as: <race>" (top-right of the tree) shows one species' civ techs (TechContentSpecies,
//     Tech.species) instead of your own; "Secrets: shown" puts every secret on the tree with its full route in
//     the card and a "Dev: advance discovery" button; "as discovered" shows them as a player would see them.
//     Both are VIEW switches: your species never changes. Since 2026-12-18 another race's tech can't be queued,
//     Dev Mode included (only your own species' tech); to research it, switch species (Sandbox window "Species").
// ============================================================================================
public partial class ResearchWindow
{
    // ---- Dev view state: static so a window rebuild keeps it; never saved ----
    static int devViewSpecies = -1;      // -1 = your own race
    static bool devShowSecrets = true;   // the old Dev behaviour (everything visible) is the default

    static int ViewSpecies => GameMode.DevMode && devViewSpecies >= 0 ? devViewSpecies : SpeciesManager.CurrentIndex;

    static readonly Color MysteryTint = new Color(0.84f, 0.62f, 1f, 1f);
    const string MysteryHex = "D58CFF";

    /// Is this tech on the tree, and is it a "?" there?
    static bool InView(Tech t, out bool mystery)
    {
        mystery = false;
        if (t == null || t.deprecated) return false;
        if (GameMode.DevMode)
        {
            if (t.species >= 0 && t.species != ViewSpecies) return false;
            if (!TechManager.IsSecret(t) || devShowSecrets) return true;
            return SecretShown(t, out mystery);
        }
        if (TechManager.IsVisible(t)) return true;
        if (!TechManager.SpeciesMet(t)) return false;
        return SecretShown(t, out mystery);
    }

    static bool SecretShown(Tech t, out bool mystery)
    {
        mystery = false;
        if (TechManager.IsResearched(t.id) || TechManager.IsRevealed(t.id)) return true;
        if (TechDiscovery.ShowsAsMystery(t.id)) { mystery = true; return true; }
        return false;
    }

    /// The ring a secret with no prerequisite on the tree sits on (normal techs: 1, next to the centre).
    static int SecretRing(Tech t)
    {
        var d = TechContentSecrets.Get(t.id);
        return d != null ? d.ring : 1;
    }

    static void AppendSecretSignature(System.Text.StringBuilder sb)
    {
        sb.Append('S').Append(TechDiscovery.Version).Append(',').Append(GameMode.DevMode ? ViewSpecies : -1)
          .Append(devShowSecrets ? '+' : '-').Append(SpeciesManager.CurrentIndex).Append('|');
    }

    static string SurfaceBuildingName(SurfaceBuildingType type)
    {
        var info = SurfaceBuildingDatabase.Get(type);
        return info != null && !string.IsNullOrEmpty(info.name) ? info.name : type.ToString();
    }

    bool IsMysteryNode(string id) => id != null && nodeById.TryGetValue(id, out var n) && n.mystery;

    // ---- The "?" emblem: one stand-in Tech per (pool, tier, badge), drawn and cached by TechIcons ----
    static readonly Dictionary<string, Tech> mysteryIcons = new Dictionary<string, Tech>();

    static Tech MysteryIcon(Tech t)
    {
        bool fragment = TechDiscovery.StageOf(t.id) >= SecretStage.Fragment;
        string badge = fragment ? TechIcons.GlyphOf(t).ToString() : "None";
        string key = "SECRET?" + (int)t.Pool + "|" + t.tier + "|" + badge;
        if (!mysteryIcons.TryGetValue(key, out var m))
        {
            m = new Tech(key, "Unknown", TechBranch.Hidden, t.tier, 0, 1, null, "");
            m.poolOverride = (int)t.Pool;
            m.WithIcon("Question", badge);
            mysteryIcons[key] = m;
        }
        return m;
    }

    static string KindNoun(string kind)
    {
        if (string.IsNullOrEmpty(kind)) return "technology";
        if (kind.StartsWith("an ")) return kind.Substring(3);
        if (kind.StartsWith("a ")) return kind.Substring(2);
        return kind;
    }

    static string MysteryName(Tech t)
        => TechDiscovery.StageOf(t.id) >= SecretStage.Fragment ? "Unknown " + KindNoun(TechDiscovery.KindText(t.id)) : "Unknown";

    static string MysteryReqLine(string id)
    {
        var d = TechContentSecrets.Get(id);
        if (d == null) return "";
        return $"<color=#{MysteryHex}>{TechDiscovery.StageName(TechDiscovery.StageOf(id))} · {Mathf.Min(TechDiscovery.Points(id), d.understoodAt)}/{d.understoodAt}</color>";
    }

    void RefreshMystery(TreeNode n)
    {
        if (n.state != NodeState.Mystery) ApplyState(n, NodeState.Mystery);
        bool sel = n.tech.id == selectedId;
        if (n.select.enabled != sel) n.select.enabled = sel;
    }

    void ApplyMystery(TreeNode n)
    {
        n.glow.enabled = true;
        n.glow.color = Fade(MysteryTint, 0.22f);
        n.shape.sprite = TechIcons.HexRing;
        n.shape.color = Fade(MysteryTint, 0.55f);
        n.nameText.color = Fade(MysteryTint, 0.95f);
        n.nameText.fontStyle = FontStyles.Italic;
        n.progress.enabled = false;
        n.spinner.enabled = false;
        n.badge.gameObject.SetActive(false);
        n.planBadge.gameObject.SetActive(false);
        n.planPos = -1;
        n.icon.color = n.iconReady ? MysteryTint : IconWaiting;
        // Stage changes bump TechDiscovery.Version, which rebuilds the tree: the line is set once per build.
        n.req.text = MysteryReqLine(n.tech.id);
    }

    static readonly List<string> secretLines = new List<string>();

    string MysteryTooltip(Tech t)
    {
        var sb = new System.Text.StringBuilder();
        var st = TechDiscovery.StageOf(t.id);
        sb.Append("<b><i>").Append(MysteryName(t)).Append("</i></b>  <color=#9FB4C8>secret technology</color>");
        sb.Append("\n<i>").Append(TechDiscovery.RumourText(t.id)).Append("</i>");
        sb.Append("\n<color=#").Append(MysteryHex).Append('>').Append(TechDiscovery.Progress(t.id)).Append("</color>");
        if (st >= SecretStage.Fragment)
            sb.Append("\n<color=#FFBF4D>It still needs:</color> ").Append(TechDiscovery.Requirement(t.id));
        TechDiscovery.Leads(t.id, 2, secretLines);
        foreach (var l in secretLines) sb.Append("\n<color=#9FB4C8>Lead:</color> ").Append(l);
        sb.Append("\n<color=#9FB4C8>Discovered in the field, not in the laboratory. Click for its clue journal.</color>");
        return sb.ToString();
    }

    // ---- Side panel: the "?" card (clue journal) ----
    void BuildMysteryCard(Transform card, Tech t)
    {
        var st = TechDiscovery.StageOf(t.id);
        var head = UIFactory.NewUI(card, "Head");
        var hlg = head.AddComponent<HorizontalLayoutGroup>();
        hlg.spacing = 8; hlg.childControlWidth = true; hlg.childControlHeight = true;
        hlg.childForceExpandWidth = false; hlg.childForceExpandHeight = false; hlg.childAlignment = TextAnchor.MiddleLeft;
        UIFactory.AddLayout(head, 60);
        var emblem = UIFactory.Panel(head.transform, "Emblem", MysteryTint);
        emblem.sprite = TechIcons.GetNow(MysteryIcon(t));
        emblem.preserveAspect = true;
        emblem.raycastTarget = false;
        var ele = emblem.gameObject.AddComponent<LayoutElement>();
        ele.preferredWidth = 60; ele.minWidth = 60; ele.preferredHeight = 60; ele.minHeight = 60; ele.flexibleWidth = 0;
        var title = UIFactory.Text(head.transform, $"<b><i>{MysteryName(t)}</i></b>", UITheme.HeaderSize, MysteryTint, TextAlignmentOptions.Left);
        var tle = title.gameObject.AddComponent<LayoutElement>();
        tle.flexibleWidth = 1; tle.preferredHeight = 60;

        UIFactory.WrapText(card, $"<color=#{MysteryHex}>{TechDiscovery.Progress(t.id)}</color>", UITheme.SmallSize, UITheme.Text);
        UIFactory.WrapText(card, $"<i>{TechDiscovery.RumourText(t.id)}</i>", UITheme.SmallSize, UITheme.Text);
        if (st >= SecretStage.Fragment)
        {
            UIFactory.WrapText(card, $"<color=#9FB4C8>What it is:</color> {TechDiscovery.KindText(t.id)}.", UITheme.SmallSize, UITheme.Text);
            UIFactory.WrapText(card, $"<color=#FFBF4D>It still needs:</color> {TechDiscovery.Requirement(t.id)}", UITheme.SmallSize, UITheme.Text);
        }
        else
            UIFactory.WrapText(card, "<color=#9FB4C8>Only a rumour so far. Find more clues to learn what kind of technology it is and what it needs.</color>",
                UITheme.SmallSize, UITheme.SubText);
        AddJournal(card, t.id, "Clues found:");
        TechDiscovery.Leads(t.id, 3, secretLines);
        foreach (var l in secretLines) UIFactory.WrapText(card, $"<color=#9FB4C8>Lead:</color> <i>{l}</i>", UITheme.SmallSize, UITheme.Text);
        UIFactory.WrapText(card,
            "<color=#9FB4C8>Discovered in the field, not in the laboratory: it cannot be queued or planned until it is understood.</color>",
            UITheme.SmallSize, UITheme.SubText);
        AddDevRoute(card, t);
    }

    void AddJournal(Transform card, string id, string heading)
    {
        TechDiscovery.Journal(id, secretLines);
        if (secretLines.Count == 0) return;
        UIFactory.WrapText(card, $"<color=#C9A94D>{heading}</color>", UITheme.SmallSize, UITheme.Text);
        foreach (var l in secretLines) UIFactory.WrapText(card, "  · " + l, UITheme.SmallSize, UITheme.Text);
    }

    // ---- Side panel: the discovery block on a secret's ordinary card ----
    void BuildSecretBlock(Transform card, Tech t)
    {
        var d = TechContentSecrets.Get(t.id);
        if (d == null) return;
        var st = TechDiscovery.StageOf(t.id);
        UIFactory.WrapText(card,
            $"<color=#{MysteryHex}>Secret technology</color> <color=#9FB4C8>— " +
            (d.unlock == SecretUnlock.Instant ? "standalone: granted the moment it is understood" : "researchable once understood") +
            $" · {TechDiscovery.StageName(st)}</color>", UITheme.SmallSize, UITheme.SubText);
        if (st >= SecretStage.Understood && !string.IsNullOrEmpty(d.lore))
            UIFactory.WrapText(card, $"<i>{d.lore}</i>", UITheme.SmallSize, UITheme.Text);
        AddJournal(card, t.id, st >= SecretStage.Understood ? "How it was found:" : "Clues found:");
        if (st < SecretStage.Understood && GameMode.DevMode)
            UIFactory.WrapText(card, $"<color=#FFBF4D>Dev: shown in full; your discovery stage is {TechDiscovery.StageName(st)}.</color>",
                UITheme.SmallSize, UITheme.SubText);
        AddDevRoute(card, t);
    }

    void AddDevRoute(Transform card, Tech t)
    {
        if (!GameMode.DevMode) return;
        UIFactory.WrapText(card, "<color=#FFBF4D><b>DEV: DISCOVERY ROUTE</b></color>", UITheme.SmallSize, UITheme.Warn);
        UIFactory.WrapText(card, $"<size=10>{TechDiscovery.Route(t.id)}</size>", UITheme.SmallSize, UITheme.Text);
        if (TechDiscovery.StageOf(t.id) >= SecretStage.Understood) return;
        string id = t.id;
        UIFactory.Button(card, "Dev: advance discovery one stage", () =>
        {
            TechDiscovery.DevAdvance(id);
            lastSig = null; lastTreeSig = null;
        }, 26);
    }

    // ---- Secret bursts: a secret that appears (or turns from "?" into the real thing) flares once ----
    readonly HashSet<string> secretSeen = new HashSet<string>();
    readonly List<TreeNode> secretFresh = new List<TreeNode>();

    void SecretBursts()
    {
        secretFresh.Clear();
        bool any = false;
        foreach (var n in nodes)
        {
            if (!TechDiscovery.IsTracked(n.tech.id)) continue;
            any = true;
            string key = n.mystery ? "?" + n.tech.id : n.tech.id;
            if (!n.done && !secretSeen.Contains(key)) secretFresh.Add(n);
        }
        if (burstReady && secretFresh.Count > 0 && secretFresh.Count <= 4)
            foreach (var n in secretFresh) SpawnBurst(n);
        secretSeen.Clear();
        if (!any) return;
        foreach (var n in nodes)
            if (TechDiscovery.IsTracked(n.tech.id)) secretSeen.Add(n.mystery ? "?" + n.tech.id : n.tech.id);
    }

    /// Open the window on this technology (a discovery notification's click). A "?" opens its clue journal.
    public static void ShowTech(string id)
    {
        var w = Instance;
        if (w == null) return;
        if (w.root == null || !w.root.activeSelf || w.CoveredByAnotherWindow()) w.Toggle();
        w.Select(id);
    }

    // ---- Dev overlay: "Tree as: <race>" and "Secrets: shown / as discovered" (top-right of the tree) ----
    GameObject devOverlay;
    TMP_Text devRaceLabel, devSecretsLabel;
    int devOverlayKey = int.MinValue;

    void BuildDevOverlay(Transform parent)
    {
        var panel = UIFactory.Panel(parent, "DevTreeView", new Color(0.20f, 0.11f, 0.05f, 0.92f));
        var rt = panel.rectTransform;
        rt.anchorMin = rt.anchorMax = new Vector2(1, 1); rt.pivot = new Vector2(1, 1);
        rt.sizeDelta = new Vector2(300f, 62f); rt.anchoredPosition = new Vector2(-8f, -40f);
        devOverlay = panel.gameObject;

        var prev = UIFactory.Button(rt, "<", () => StepTreeAs(-1), 24);
        Place(prev.GetComponent<RectTransform>(), 6f, -5f, 30f, 24f);
        devRaceLabel = UIFactory.Text(rt, "", UITheme.SmallSize, UITheme.Warn, TextAlignmentOptions.Center);
        devRaceLabel.textWrappingMode = TextWrappingModes.NoWrap;
        Place(devRaceLabel.rectTransform, 40f, -5f, 220f, 24f);
        var next = UIFactory.Button(rt, ">", () => StepTreeAs(1), 24);
        Place(next.GetComponent<RectTransform>(), 264f, -5f, 30f, 24f);
        UIFactory.Tooltip(devRaceLabel.gameObject,
            "Dev Mode: show another race's civ techs on the tree. View only — your species does not change. " +
            "Dev Mode can queue anything on the tree, so researching one here grants it to your empire.");

        var sec = UIFactory.Button(rt, "", ToggleDevSecrets, 24);
        Place(sec.GetComponent<RectTransform>(), 6f, -33f, 288f, 24f);
        devSecretsLabel = sec.GetComponentInChildren<TMP_Text>();
        UIFactory.Tooltip(sec.gameObject,
            "Dev Mode: \"shown\" puts every secret technology on the tree with its full discovery route; " +
            "\"as discovered\" shows them the way a player would (\"?\" rumours, hidden until understood).");

        devOverlay.SetActive(GameMode.DevMode);
        devOverlayKey = int.MinValue;
        UpdateDevOverlay();
    }

    static void Place(RectTransform r, float x, float y, float w, float h)
    {
        r.anchorMin = r.anchorMax = new Vector2(0, 1); r.pivot = new Vector2(0, 1);
        r.sizeDelta = new Vector2(w, h); r.anchoredPosition = new Vector2(x, y);
    }

    /// 10x a second with the panel: shows / hides with Dev Mode, relabels only when something changed.
    void UpdateDevOverlay()
    {
        if (devOverlay == null) return;
        bool dev = GameMode.DevMode;
        if (devOverlay.activeSelf != dev) devOverlay.SetActive(dev);
        if (!dev) return;
        int key = ViewSpecies * 64 + SpeciesManager.CurrentIndex * 2 + (devShowSecrets ? 1 : 0);
        if (key == devOverlayKey) return;
        devOverlayKey = key;
        int v = ViewSpecies;
        var sp = SpeciesDatabase.Get(v);
        string name = sp != null ? sp.name : "?";
        if (devRaceLabel != null)
            devRaceLabel.text = $"Tree as: <b>{name}</b>" + (v == SpeciesManager.CurrentIndex ? " <color=#9FB4C8>(yours)</color>" : " <color=#9FB4C8>(view only)</color>");
        if (devSecretsLabel != null)
            devSecretsLabel.text = devShowSecrets ? "Secrets: shown in full" : "Secrets: as discovered";
    }

    void StepTreeAs(int dir)
    {
        if (!GameMode.DevMode) return;
        int n = Mathf.Max(1, SpeciesDatabase.All.Count);
        int next = ((ViewSpecies + dir) % n + n) % n;
        devViewSpecies = next == SpeciesManager.CurrentIndex ? -1 : next;
        lastTreeSig = null; lastSig = null; needsFit = true;
        UpdateDevOverlay();
    }

    void ToggleDevSecrets()
    {
        if (!GameMode.DevMode) return;
        devShowSecrets = !devShowSecrets;
        lastTreeSig = null; lastSig = null;
        UpdateDevOverlay();
    }
}
