using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

// The shipyard: a CATALOGUE of hulls you can lay down, and below it the STOCKS — every ship currently
// being built or queued, with its own progress bar.
//
// Clicking a hull in the catalogue queues one of it (click three times, get three). Your shipyards pool
// their build power, and the stocks spend it in queue order, so several ships genuinely build at once.
// Queue widgets can be dragged to reorder, paused (which hands their power to the next ship), or
// cancelled for a full refund.
//
// The window rebuilds its widgets ONLY when something structural changes (a signature check), and
// refreshes affordability, power and progress in place every frame. Rebuilding on every economy tick —
// which fires several times a second — is what used to make the buttons strobe.
public class ShipyardWindow : MonoBehaviour
{
    public static ShipyardWindow Instance;

    GameObject root;
    TMP_Text resourceText, powerText, yardText;
    RectTransform catalogue, stocks;

    // One hull in the catalogue. Held so affordability can be re-evaluated without a rebuild.
    // The label is resolved once at build time, and the last written values are remembered: writing
    // TMP text or CanvasGroup alpha dirties the layout, and these cards are nested layout groups inside
    // a scrolling layout group, so writing them every frame rebuilds the whole catalogue every frame.
    class ShipCard
    {
        public UnitType type;
        public Button button;
        public CanvasGroup group;
        public TMP_Text costLine;
        public TMP_Text buttonLabel;
        public string lastButtonText, lastCostText;
        public bool? lastCan;
    }

    // One ship on the stocks, bound to its BuildOrder (not to an index — the order moves when dragged).
    class QueueRow
    {
        public BuildOrder order;
        public RectTransform rt;
        public Image fill;
        public TMP_Text label;
        public TMP_Text pauseLabel;
        public string lastLabel, lastPause;
        public float lastFill = float.NaN;
        public Color lastColor;
    }

    // One slot on the REINFORCE row: "Off", then squadrons 1-9. Built once and re-tinted, like
    // everything else in this window — rebuilding a row of ten buttons as the economy ticks is what
    // the signature machinery here exists to avoid.
    class ReinforceButton
    {
        public int slot;                 // 0 = Off
        public Button button;
        public Image image;
    }

    readonly List<ShipCard> cards = new List<ShipCard>();

    // A player design in the catalogue (2026-12-08): same card shape, bound to the design.
    class DesignCard
    {
        public ShipDesign design;
        public Button button;
        public CanvasGroup group;
        public TMP_Text costLine, buttonLabel;
        public string lastButtonText, lastCostText;
        public bool? lastCan;
    }
    readonly List<DesignCard> designCards = new List<DesignCard>();
    readonly List<QueueRow> rows = new List<QueueRow>();
    readonly List<ReinforceButton> reinforce = new List<ReinforceButton>();
    string lastReinforceSig = null;
    // null = "never built yet". An empty queue has an empty signature, so "" can't mean unbuilt.
    string lastCatalogueSig = null, lastQueueSig = null;

    public static void Create(Transform parent)
    {
        if (Instance != null) return;
        var go = new GameObject("ShipyardWindow");
        go.transform.SetParent(parent, false);
        Instance = go.AddComponent<ShipyardWindow>();
        Instance.Build(parent);
    }

    void Build(Transform parent)
    {
        var content = UIFactory.Window(parent, "Shipyard", new Vector2(560, 720), out root, out _);
        root.GetComponent<RectTransform>().anchoredPosition = Vector2.zero;

        // --- Header: stockpile, pooled build power, and the selected yard's own contribution ---
        resourceText = UIFactory.Text(content, "", UITheme.SmallSize, UITheme.Accent, TextAlignmentOptions.Left);
        var rrt = resourceText.rectTransform;
        rrt.anchorMin = new Vector2(0, 1); rrt.anchorMax = new Vector2(1, 1); rrt.pivot = new Vector2(0.5f, 1);
        rrt.sizeDelta = new Vector2(0, 18); rrt.anchoredPosition = Vector2.zero;

        powerText = UIFactory.Text(content, "", UITheme.SmallSize, UITheme.Text, TextAlignmentOptions.Left);
        var prt = powerText.rectTransform;
        prt.anchorMin = new Vector2(0, 1); prt.anchorMax = new Vector2(1, 1); prt.pivot = new Vector2(0.5f, 1);
        prt.sizeDelta = new Vector2(0, 18); prt.anchoredPosition = new Vector2(0, -18);

        yardText = UIFactory.Text(content, "", UITheme.SmallSize, UITheme.SubText, TextAlignmentOptions.Left);
        var yrt = yardText.rectTransform;
        yrt.anchorMin = new Vector2(0, 1); yrt.anchorMax = new Vector2(1, 1); yrt.pivot = new Vector2(0.5f, 1);
        yrt.sizeDelta = new Vector2(0, 18); yrt.anchoredPosition = new Vector2(0, -36);

        // --- REINFORCE: where the hulls you are about to queue will go ---
        //
        // Directly above the catalogue, because it applies to the ships queued AFTER it is set. Put
        // anywhere else and it becomes a setting the player finds once they have already built the
        // fleet they wanted it for.
        var reRow = UIFactory.NewUI(content, "ReinforceRow").GetComponent<RectTransform>();
        reRow.anchorMin = new Vector2(0, 1); reRow.anchorMax = new Vector2(1, 1);
        reRow.pivot = new Vector2(0.5f, 1);
        reRow.sizeDelta = new Vector2(0, 22);
        reRow.anchoredPosition = new Vector2(0, -56);
        var reH = reRow.gameObject.AddComponent<HorizontalLayoutGroup>();
        reH.spacing = 3;
        reH.childControlWidth = true; reH.childControlHeight = true; reH.childForceExpandWidth = true;

        var lbl = UIFactory.Text(reRow, "New ships ->", UITheme.SmallSize, UITheme.SubText,
                                 TextAlignmentOptions.Right);
        var lle = UIFactory.Ensure<LayoutElement>(lbl.gameObject);
        lle.preferredWidth = 86; lle.flexibleWidth = 0;
        lbl.raycastTarget = false;

        AddReinforceButton(reRow, 0, "Off", "New ships stay at the yard that built them.");
        for (int g = 1; g <= ControlGroups.Count; g++) AddReinforceButton(reRow, g, g.ToString(), null);

        // --- Catalogue (top half) ---
        var catHolder = UIFactory.NewUI(content, "CatalogueHolder").GetComponent<RectTransform>();
        catHolder.anchorMin = new Vector2(0, 0.42f); catHolder.anchorMax = new Vector2(1, 1);
        catHolder.offsetMin = new Vector2(0, 4); catHolder.offsetMax = new Vector2(0, -82);
        UIFactory.ScrollView(catHolder, out catalogue);

        // --- Stocks (bottom) ---
        var stocksTitle = UIFactory.Text(content, "<b>ON THE STOCKS</b>", UITheme.SmallSize, UITheme.Accent, TextAlignmentOptions.Left);
        var strt = stocksTitle.rectTransform;
        strt.anchorMin = new Vector2(0, 0.42f); strt.anchorMax = new Vector2(1, 0.42f);
        strt.pivot = new Vector2(0.5f, 0); strt.sizeDelta = new Vector2(0, 18); strt.anchoredPosition = Vector2.zero;

        var stocksHolder = UIFactory.NewUI(content, "StocksHolder").GetComponent<RectTransform>();
        stocksHolder.anchorMin = new Vector2(0, 0); stocksHolder.anchorMax = new Vector2(1, 0.42f);
        stocksHolder.offsetMin = Vector2.zero; stocksHolder.offsetMax = new Vector2(0, -20);
        UIFactory.ScrollView(stocksHolder, out stocks);

        root.SetActive(false);
    }

    void AddReinforceButton(Transform parent, int slot, string label, string tip)
    {
        var btn = UIFactory.Button(parent, label, () =>
        {
            PlayerCommands.SetReinforceSquadron(slot);
            lastReinforceSig = null;                       // re-tint on the next poll
        }, 20f);
        // Ensure, not AddComponent: UIFactory.Button already puts a LayoutElement on for its height,
        // and a second one on the same object leaves the layout system resolving two sets of values.
        var le = UIFactory.Ensure<LayoutElement>(btn.gameObject);
        le.preferredWidth = slot == 0 ? 34 : 26; le.flexibleWidth = 0;

        if (!string.IsNullOrEmpty(tip)) UIFactory.Tooltip(btn.gameObject, tip);

        reinforce.Add(new ReinforceButton { slot = slot, button = btn, image = btn.GetComponent<Image>() });
    }

    /// Re-tint the reinforce row, and refresh the tooltips that name the squadrons.
    ///
    /// Signature-gated like the rest of this window: the squadron names and their emptiness change
    /// rarely, and writing ten tooltips a frame would dirty the layout continuously for nothing.
    void RefreshReinforce(UnitManager um)
    {
        var sb = new System.Text.StringBuilder();
        sb.Append(um.ReinforceSquadron).Append('|');
        for (int g = 1; g <= ControlGroups.Count; g++)
            sb.Append(ControlGroups.IsEmpty(g) ? '-' : 'x').Append(Squadrons.NameOf(g)).Append(',');
        string sig = sb.ToString();
        if (sig == lastReinforceSig) return;
        lastReinforceSig = sig;

        foreach (var r in reinforce)
        {
            bool empty = r.slot >= 1 && ControlGroups.IsEmpty(r.slot);
            bool active = um.ReinforceSquadron == r.slot;

            // An empty slot stays visible and goes dead rather than disappearing: a row of nine
            // buttons with holes in it looks like a bug, and a control the player never sees is a
            // feature they never learn about.
            r.button.interactable = !empty && !active;
            if (r.image != null)
                r.image.color = active ? UITheme.Accent
                              : empty ? new Color(0.10f, 0.12f, 0.15f, 0.85f)
                                      : UITheme.ButtonBg;

            if (r.slot >= 1)
                UIFactory.Tooltip(r.button.gameObject, empty
                    ? $"Squadron {r.slot} is empty. Bind ships to it first (Ctrl+{r.slot})."
                    : $"Send new hulls to {Squadrons.NameOf(r.slot)}" +
                      (Squadrons.Of(r.slot).hasRally
                          ? ", and on to its rally point."
                          : ". Give it a rally point and they will fly there too."));
        }
    }

    // Nothing subscribes to the economy or build events: the window polls in Update while it is open,
    // and only touches widgets when a signature actually changes. That is the whole fix for the strobe —
    // an event-driven Refresh() fires several times a second and rebuilt every button each time.
    void MarkDirty() { lastQueueSig = null; }

    public void Toggle()
    {
        bool show = !root.activeSelf;
        root.SetActive(show);
        if (show)
        {
            lastCatalogueSig = null; lastQueueSig = null;   // force one rebuild on open
            root.GetComponent<RectTransform>().SetAsLastSibling();
        }
    }

    void Update()
    {
        if (root == null || !root.activeSelf) return;
        var um = UnitManager.Instance;
        if (um == null) return;

        RefreshHeader(um);
        RefreshReinforce(um);

        // Never tear widgets down while a row is being dragged — the dragged object would be destroyed
        // under the cursor and the drag would die with it.
        if (!QueueDragHandle.Dragging)
        {
            RebuildCatalogueIfChanged(um);
            RebuildStocksIfChanged(um);
        }

        UpdateCardStates(um);
        UpdateQueueRows(um);
    }

    string lastRes, lastPower, lastYard;

    void RefreshHeader(UnitManager um)
    {
        int total = um.TotalBuildPower, used = um.UsedBuildPower;

        string res = PlayerEconomy.Summary();
        if (res != lastRes) { lastRes = res; resourceText.text = res; }

        Color powerColor = used >= total ? UITheme.Warn : UITheme.Good;
        string hex = ColorUtility.ToHtmlStringRGB(powerColor);
        string power = $"Build Power: <color=#{hex}><b>{total - used}</b> free</color> of <b>{total}</b>" +
                       $"   <color=#9FB4C8>({used} in use · {BuildPower.PlayerYardCount()} shipyard(s) pooling)</color>";
        if (power != lastPower) { lastPower = power; powerText.text = power; }

        // The individually selected yard, so you can see what each world contributes to the pool.
        var sel = PlanetUI.Selected;
        string yard;
        if (sel != null && sel.owner == FactionManager.Player && sel.shipyardLevel >= 1)
            yard = $"Selected: <b>{sel.name}</b> — shipyard Lv{sel.shipyardLevel}/{Colony.MaxShipyardLevel}, " +
                   $"contributing <b>{BuildPower.ForBody(sel)}</b> build power" +
                   (TechEffects.ShipyardPowerBonus > 0 ? $" <color=#9FB4C8>(incl. +{TechEffects.ShipyardPowerBonus} from research)</color>" : "");
        else
            yard = "<color=#9FB4C8>Select one of your shipyard worlds to see what it contributes.</color>";
        if (yard != lastYard) { lastYard = yard; yardText.text = yard; }
    }

    // ---- Catalogue ----
    // Grouped, ordered sections so the (large) catalogue stays navigable. Predicates are mutually
    // exclusive and together cover every UnitType.
    static readonly (string name, System.Func<UnitInfo, bool> pred)[] Categories =
    {
        ("Starter Hulls", i => i.type == UnitType.Scout || i.type == UnitType.ResearchShip || i.type == UnitType.Fighter || i.type == UnitType.ColonyShip),
        ("Upgraded Hulls (Mk II / III)", i => i.type == UnitType.ScoutII || i.type == UnitType.ResearchShipII || i.type == UnitType.FighterII || i.type == UnitType.ScoutIII || i.type == UnitType.FighterIII || i.type == UnitType.ResearchShipIII),
        ("Civilian & Logistics", i => i.isWorker),
        ("Warships", i => i.type == UnitType.Frigate || i.type == UnitType.Cruiser || i.type == UnitType.Carrier || i.type == UnitType.Dreadnought),
        ("Science, Exploration & Terraforming", i => i.type == UnitType.ScienceVessel || i.type == UnitType.Explorer || i.type == UnitType.Probe || i.type == UnitType.Terraformer),
        ("Space Stations", i => i.isStation),
    };

    // The catalogue's SHAPE only changes when what you're allowed to build changes. Affordability is
    // handled per-frame in UpdateCardStates instead, so a ticking economy never rebuilds anything.
    void RebuildCatalogueIfChanged(UnitManager um)
    {
        // The designs and the hull techs are part of the catalogue's shape now (2026-12-08).
        var dsb = new System.Text.StringBuilder();
        foreach (var d in ShipDesignLibrary.All)
        {
            dsb.Append(d.name).Append(d.hull).Append(d.role).Append(d.size).Append('s').Append(d.species).Append(':');   // species: the card's thumbnail style
            foreach (var part in d.parts)
            {
                dsb.Append(part.id).Append(part.x).Append('.').Append(part.y);
                if (part.z != 0 || part.rot != 0) dsb.Append('.').Append(part.z).Append('^').Append(part.rot);   // 2026-12-14 lattice
                dsb.Append(';');
            }
            dsb.Append(',');
        }
        foreach (var hb in DesignBalance.Current.hulls) dsb.Append(ShipDesignLibrary.HullUnlocked(hb) ? '1' : '0');
        // 2026-12-09: roles (Carrier) and the catalogue classes behind techs (Fighter, Transport) are gated too.
        foreach (var rb in DesignBalance.Current.roles) dsb.Append(ShipDesignLibrary.RoleUnlocked(rb) ? '1' : '0');
        foreach (var ui in UnitDatabase.All) if (ui != null) dsb.Append(TechContent.CatalogueHidden(ui.type) ? '0' : '1');
        string sig = $"{Colony.PlayerMaxShipyardLevel()}|{EmpireTech.Level}|{um.TotalBuildPower}|{GameMode.DevMode}|{ShipModelGen.Generated}|P{FleetPresets.Version}|{dsb}";
        if (sig == lastCatalogueSig && catalogue.childCount > 0) return;
        lastCatalogueSig = sig;

        cards.Clear();
        designCards.Clear();
        for (int i = catalogue.childCount - 1; i >= 0; i--) Destroy(catalogue.GetChild(i).gameObject);

        // FLEET PRESETS (2026-12-23, Phase 5a): saved compositions, build a whole fleet in one click.
        BuildPresetsSection();

        // YOUR DESIGNS first: what the designer made, for every hull you have researched.
        bool designHeader = false;
        foreach (var d in ShipDesignLibrary.All)
        {
            if (!ShipDesignLibrary.DesignUnlocked(d, out _)) continue;   // hull AND role researched
            if (!designHeader)
            {
                var h = UIFactory.WrapText(catalogue, "<b>Your designs</b>  <size=11><color=#9FB4C8>(edit them in Design)</color></size>", UITheme.HeaderSize, UITheme.Accent);
                UIFactory.Ensure<LayoutElement>(h.gameObject).minHeight = 24;
                designHeader = true;
            }
            BuildDesignCard(d);
        }

        foreach (var cat in Categories)
        {
            bool headerAdded = false;
            foreach (var info in UnitDatabase.All)
            {
                if (info == null || !cat.pred(info)) continue;
                if (TechContent.CatalogueHidden(info.type)) continue;   // design-only, or its tech isn't researched (2026-12-09)
                if (!headerAdded)
                {
                    var h = UIFactory.WrapText(catalogue, $"<b>{cat.name}</b>", UITheme.HeaderSize, UITheme.Accent);
                    var hle = UIFactory.Ensure<LayoutElement>(h.gameObject);
                    hle.minHeight = 24;
                    headerAdded = true;
                }
                BuildCard(info);
            }
        }
    }

    // FLEET PRESETS section (2026-12-23, Phase 5a). Lists the saved compositions, each with a one-click Build
    // and a delete, then a button to snapshot the current build queue into a new preset. Lives at the top of
    // the catalogue; rebuilt with it (FleetPresets.Version is in the catalogue signature).
    void BuildPresetsSection()
    {
        var h = UIFactory.WrapText(catalogue,
            "<b>Fleet presets</b>  <size=11><color=#9FB4C8>(saved compositions — queue a whole fleet in one click)</color></size>",
            UITheme.HeaderSize, UITheme.Accent);
        UIFactory.Ensure<LayoutElement>(h.gameObject).minHeight = 24;

        foreach (var preset in FleetPresets.All)
        {
            var p = preset;   // capture per row
            var card = UIFactory.Panel(catalogue, "PresetRow", UITheme.RowBg);
            UIFactory.Ensure<LayoutElement>(card.gameObject).minHeight = 40;
            var row = card.gameObject.AddComponent<HorizontalLayoutGroup>();
            row.padding = new RectOffset(6, 6, 3, 3); row.spacing = 4;
            row.childControlWidth = true; row.childControlHeight = true;
            row.childForceExpandWidth = false; row.childAlignment = TextAnchor.MiddleLeft;

            var info = UIFactory.Text(card.transform,
                $"<b>{p.name}</b>  <size=11><color=#9FB4C8>{FleetPresets.ShipCount(p)} ships · {FleetPresets.Summary(p)}</color></size>",
                UITheme.SmallSize, UITheme.Text, TextAlignmentOptions.Left);
            info.textWrappingMode = TextWrappingModes.Normal;
            UIFactory.Ensure<LayoutElement>(info.gameObject).flexibleWidth = 1;

            var build = UIFactory.Button(card.transform, "Build", () =>
            {
                int n = FleetPresets.QueueAll(p, null, out string skipped);
                MarkDirty();
                string msg = n > 0 ? $"Queued {n} ship{(n == 1 ? "" : "s")} from \"{p.name}\"." : $"Nothing from \"{p.name}\" could be built right now.";
                if (!string.IsNullOrEmpty(skipped)) msg += $" Skipped {skipped} (design removed, or its class not researched yet).";
                NotificationManager.Instance?.Push("Fleet preset", msg, null, n > 0 ? NotifKind.Info : NotifKind.Danger);
            }, 26);
            UIFactory.Ensure<LayoutElement>(build.gameObject).preferredWidth = 52;
            UIFactory.Tooltip(build.gameObject, "Queue this whole composition at the best shipyard.");

            var del = UIFactory.Button(card.transform, "×", () => { FleetPresets.Remove(p); MarkDirty(); }, 26);
            UIFactory.Ensure<LayoutElement>(del.gameObject).preferredWidth = 26;
            UIFactory.Tooltip(del.gameObject, "Delete this preset.");
        }

        var save = UIFactory.Button(catalogue, "＋  Save current queue as preset", () =>
        {
            var p = FleetPresets.SaveFromQueue();
            MarkDirty();
            if (p != null)
                NotificationManager.Instance?.Push("Fleet preset saved", $"\"{p.name}\" — {FleetPresets.ShipCount(p)} ships. Build it again any time from the Shipyard.", null, NotifKind.Info);
            else
                NotificationManager.Instance?.Push("Nothing to save", "Queue some ships first, then save the queue as a reusable fleet preset.", null, NotifKind.Danger);
        }, 24);
        UIFactory.Ensure<LayoutElement>(save.gameObject).minHeight = 24;
    }

    void BuildCard(UnitInfo info)
    {
        var card = UIFactory.Panel(catalogue, "Card", UITheme.RowBg);
        var vlg = card.gameObject.AddComponent<VerticalLayoutGroup>();
        vlg.padding = new RectOffset(8, 8, 6, 6); vlg.spacing = 2;
        vlg.childControlWidth = true; vlg.childControlHeight = true; vlg.childForceExpandWidth = true;
        var fit = card.gameObject.AddComponent<ContentSizeFitter>(); fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        var group = card.gameObject.AddComponent<CanvasGroup>();

        // Title row: the ship's icon next to its name and gates.
        var titleRow = UIFactory.NewUI(card.transform, "Title");
        UIFactory.AddLayout(titleRow, 40);
        var hl = titleRow.AddComponent<HorizontalLayoutGroup>();
        hl.spacing = 6; hl.childControlWidth = true; hl.childControlHeight = true;
        hl.childForceExpandWidth = false; hl.childAlignment = TextAnchor.MiddleLeft;

        AddIcon(titleRow.transform, info.type, 40);

        string gates = "";
        if (info.minShipyardLevel > 1) gates += $"  <size=11><color=#C9A94D>[Lv{info.minShipyardLevel} shipyard]</color></size>";
        if (info.minEmpireLevel > 1) gates += $"  <size=11><color=#8FC1FF>[Empire Lv{info.minEmpireLevel}]</color></size>";
        var nameText = UIFactory.Text(titleRow.transform, $"<b>{info.name}</b>{gates}", UITheme.BodySize,
            new Color(info.iconColor.r, info.iconColor.g, info.iconColor.b), TextAlignmentOptions.Left);
        var nle = nameText.gameObject.AddComponent<LayoutElement>(); nle.flexibleWidth = 1;

        // Cost line: resources, build power and time — everything the click will actually spend.
        var cost = UIFactory.WrapText(card.transform, "", UITheme.SmallSize, UITheme.SubText);

        UIFactory.WrapText(card.transform, $"{ResourceIcons.Tag(StatIcon.Hull)}HP {info.health}  {ResourceIcons.Tag(StatIcon.Armor)}Armor {info.armor}  {ResourceIcons.Tag(StatIcon.Speed)}Speed {info.speed}  {ResourceIcons.Tag(ResourceKind.Research)}Research {info.research}  {ResourceIcons.Tag(StatIcon.Attack)}Attack {info.attack}", UITheme.SmallSize, UITheme.SubText);
        string fx = EffectSummary(info);
        if (fx != "") UIFactory.WrapText(card.transform, fx, UITheme.SmallSize, UITheme.Good);
        UIFactory.WrapText(card.transform, info.description, UITheme.SmallSize, UITheme.Text);

        var t = info.type;
        var btn = UIFactory.Button(card.transform, "Build", () => { PlayerCommands.QueueBuild(t); MarkDirty(); }, 26);

        cards.Add(new ShipCard
        {
            type = t, button = btn, group = group, costLine = cost,
            buttonLabel = btn.GetComponentInChildren<TMP_Text>()
        });
    }

    void BuildDesignCard(ShipDesign d)
    {
        var card = UIFactory.Panel(catalogue, "DesignCard", UITheme.RowBg);
        var vlg = card.gameObject.AddComponent<VerticalLayoutGroup>();
        vlg.padding = new RectOffset(8, 8, 6, 6); vlg.spacing = 2;
        vlg.childControlWidth = true; vlg.childControlHeight = true; vlg.childForceExpandWidth = true;
        var fit = card.gameObject.AddComponent<ContentSizeFitter>(); fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        var group = card.gameObject.AddComponent<CanvasGroup>();

        var h = d.Hull; var r = d.Role;
        string flag = h != null && h.flagship ? "  <size=11><color=#D98CFF>[flagship]</color></size>" : "";
        // The hull it rolls out as (HullBalance.modelType), as a thumbnail beside the title.
        var dTitle = UIFactory.NewUI(card.transform, "Title");
        var dhl = dTitle.AddComponent<HorizontalLayoutGroup>();
        dhl.spacing = 6; dhl.childControlWidth = true; dhl.childControlHeight = true;
        dhl.childForceExpandWidth = false; dhl.childForceExpandHeight = false; dhl.childAlignment = TextAnchor.MiddleLeft;
        if (UnitManager.DesignModelType(d, out UnitType dType))
            ShipThumbnails.Icon(dTitle.transform, d, dType, 40f,   // the design's own generated model (class art while it renders)
                ShipThumbnails.Tip(dType, ShipThumbnails.PlayerCiv, false) + $"\n<size=10><color=#9FB4C8>Design: {d.name}</color></size>");
        var dName = UIFactory.WrapText(dTitle.transform, $"<b>{d.name}</b>{flag}  <size=11><color=#9FB4C8>{(h != null ? h.name : d.hull)} · {(r != null ? r.name : "no role")} · size {d.size}" +
            $" · Lv{UnitManager.DesignYardLevel(d)} shipyard</color></size>", UITheme.BodySize, UITheme.Text);
        var dnle = UIFactory.Ensure<LayoutElement>(dName.gameObject);
        dnle.flexibleWidth = 1f; dnle.preferredWidth = 1f;   // take the row's remaining width and wrap in it
        var cost = UIFactory.WrapText(card.transform, "", UITheme.SmallSize, UITheme.SubText);
        var s = ShipDesignStats.Of(d);
        s.ToUnit(out int hpv, out int armor, out int attack, out int spd, out int sensor);
        UIFactory.WrapText(card.transform, $"{ResourceIcons.Tag(StatIcon.Hull)}HP {hpv}  {ResourceIcons.Tag(StatIcon.Armor)}Armor {armor}  {ResourceIcons.Tag(StatIcon.Speed)}Speed {spd}  {ResourceIcons.Tag(StatIcon.Attack)}Attack {attack}  {ResourceIcons.Tag(StatIcon.Shield)}Shields {Mathf.Max(0, s.ShieldToUnit())}  {ResourceIcons.Tag(StatIcon.Sensors)}Sensors {sensor}",
            UITheme.SmallSize, UITheme.SubText);

        var dd = d;
        var btn = UIFactory.Button(card.transform, "Build", () => { PlayerCommands.QueueDesign(dd); MarkDirty(); }, 26);
        designCards.Add(new DesignCard { design = d, button = btn, group = group, costLine = cost, buttonLabel = btn.GetComponentInChildren<TMP_Text>() });
    }

    float nextDesignUpdate;

    void UpdateDesignCards(UnitManager um)
    {
        // Four times a second is plenty for affordability, and each card computes the design's stats.
        if (Time.unscaledTime < nextDesignUpdate) return;
        nextDesignUpdate = Time.unscaledTime + 0.25f;
        foreach (var c in designCards)
        {
            bool can = um.CanBuildDesign(c.design, out string why);
            if (c.lastCan != can) { c.lastCan = can; c.group.alpha = can ? 1f : 0.45f; c.button.interactable = can; }
            string btnText = can ? "Build" : why;
            if (c.buttonLabel != null && btnText != c.lastButtonText) { c.lastButtonText = btnText; c.buttonLabel.text = btnText; }
            var s = ShipDesignStats.Of(c.design);
            int cm = ColonyManager.DiscCost(s.metal), ce = ColonyManager.DiscCost(s.energy);
            bool affordable = GameMode.DevMode || PlayerEconomy.CanAfford(cm, ce, CostKind.Ship);
            string costHex = ColorUtility.ToHtmlStringRGB(affordable ? UITheme.SubText : UITheme.Bad);
            string costText = $"<color=#{costHex}>{ResourceIcons.Price(cm, ce, CostKind.Ship)}</color>   " +
                              $"<color=#8FD0FF>{UnitManager.DesignPower(c.design)} build power</color>   " +
                              $"{ResourceIcons.Tag(StatIcon.Time)}<color=#9FB4C8>{GameMode.BuildTimeText(UnitManager.DesignBuildDays(c.design) * TechEffects.BuildTimeMult * RaceMilitary.Player.buildTime)}</color>";
            if (costText != c.lastCostText) { c.lastCostText = costText; c.costLine.text = costText; }
        }
    }

    // Bright and clickable when you can afford it; dimmed and inert when you can't, with the reason on
    // the button so it's obvious what's missing.
    // Every write below is guarded by a change check. Without the guards this dirtied the layout of
    // every card every frame, which is what made the buttons flash and the whole game stutter.
    void UpdateCardStates(UnitManager um)
    {
        UpdateDesignCards(um);
        foreach (var c in cards)
        {
            var info = UnitDatabase.Get(c.type);
            bool can = um.CanBuildShip(c.type, out string why);

            if (c.lastCan != can)
            {
                c.lastCan = can;
                c.group.alpha = can ? 1f : 0.45f;
                c.button.interactable = can;
            }

            string btnText = can ? (info.isStation ? "Construct" : "Build") : why;
            if (c.buttonLabel != null && btnText != c.lastButtonText)
            {
                c.lastButtonText = btnText;
                c.buttonLabel.text = btnText;
            }

            int cm = ColonyManager.DiscCost(info.costMetal), ce = ColonyManager.DiscCost(info.costEnergy);
            bool affordable = GameMode.DevMode || PlayerEconomy.CanAfford(cm, ce, CostKind.Ship);
            string costHex = ColorUtility.ToHtmlStringRGB(affordable ? UITheme.SubText : UITheme.Bad);
            string costText = $"<color=#{costHex}>{ResourceIcons.Price(cm, ce, CostKind.Ship)}</color>   " +
                              $"<color=#8FD0FF>{info.buildPower} build power</color>   " +
                              $"{ResourceIcons.Tag(StatIcon.Time)}<color=#9FB4C8>{GameMode.BuildTimeText(info.buildTime * TechEffects.BuildTimeMult * RaceMilitary.Player.buildTime)}</color>";
            if (costText != c.lastCostText)
            {
                c.lastCostText = costText;
                c.costLine.text = costText;
            }
        }
    }

    // ---- Stocks (the live queue) ----
    void RebuildStocksIfChanged(UnitManager um)
    {
        var q = um.BuildQueue;
        string sig = BuildSig(um);
        if (sig == lastQueueSig) return;
        lastQueueSig = sig;

        rows.Clear();
        for (int i = stocks.childCount - 1; i >= 0; i--) Destroy(stocks.GetChild(i).gameObject);

        if (q.Count == 0)
        {
            UIFactory.WrapText(stocks, "Nothing under construction. Click a hull above to lay one down — click it again to queue another.", UITheme.SmallSize, UITheme.SubText);
            return;
        }

        // A clear-everything control, since cancelling refunds in full anyway.
        var top = UIFactory.NewUI(stocks, "StocksTools"); UIFactory.AddLayout(top, 26);
        var th = top.AddComponent<HorizontalLayoutGroup>();
        th.spacing = 6; th.childControlWidth = true; th.childControlHeight = true; th.childForceExpandWidth = true;
        UIFactory.Button(top.transform, "Cancel All (full refund)", () =>
        {
            var um2 = UnitManager.Instance; if (um2 == null) return;
            for (int i = um2.BuildQueue.Count - 1; i >= 0; i--) PlayerCommands.CancelShipOrder(um2.BuildQueue[i]);
            MarkDirty();
        }, 24);

        foreach (var o in q) BuildQueueRow(o);
    }

    void BuildQueueRow(BuildOrder order)
    {
        var card = UIFactory.Panel(stocks, "QueueRow", UITheme.RowBg);
        var rt = card.rectTransform;
        UIFactory.AddLayout(card.gameObject, 46);
        var hl = card.gameObject.AddComponent<HorizontalLayoutGroup>();
        hl.padding = new RectOffset(4, 4, 4, 4); hl.spacing = 6;
        hl.childControlWidth = true; hl.childControlHeight = true;
        hl.childForceExpandWidth = false; hl.childAlignment = TextAnchor.MiddleLeft;

        // Grip: drag this to reorder. Bound to the ORDER, so it keeps working as the list shuffles.
        QueueDragHandle.Attach(card.transform, rt,
            () => UnitManager.Instance != null ? UnitManager.Instance.IndexOfOrder(order) : -1,
            (from, to) => { PlayerCommands.MoveShipOrder(from, to); ResyncRowOrder(); },
            () => { });

        AddIcon(card.transform, order.type, 36);

        // Name + state + a progress bar that keeps its fill while paused.
        var mid = UIFactory.NewUI(card.transform, "Mid");
        var mle = mid.AddComponent<LayoutElement>(); mle.flexibleWidth = 1;
        var mv = mid.AddComponent<VerticalLayoutGroup>();
        mv.spacing = 2; mv.childControlWidth = true; mv.childControlHeight = true; mv.childForceExpandWidth = true;

        var label = UIFactory.Text(mid.transform, "", UITheme.SmallSize, UITheme.Text, TextAlignmentOptions.Left);
        UIFactory.AddLayout(label.gameObject, 16);

        var barHolder = UIFactory.NewUI(mid.transform, "Bar"); UIFactory.AddLayout(barHolder, 12);
        var track = UIFactory.Panel(barHolder.transform, "Track", UITheme.TrackBg);
        UIFactory.Stretch(track.rectTransform);
        var fill = UIFactory.Panel(track.transform, "Fill", UITheme.Accent);
        var frt = fill.rectTransform;
        frt.anchorMin = new Vector2(0, 0); frt.anchorMax = new Vector2(0, 1);
        frt.offsetMin = Vector2.zero; frt.offsetMax = Vector2.zero;

        var pause = UIFactory.Button(card.transform, "||", () =>
        {
            PlayerCommands.SetShipOrderPaused(order, !order.paused);
            MarkDirty();
        }, 24);
        var ple = pause.GetComponent<LayoutElement>(); ple.preferredWidth = 34; ple.minWidth = 34; ple.flexibleWidth = 0;

        var cancel = UIFactory.Button(card.transform, "X", () =>
        {
            PlayerCommands.CancelShipOrder(order);
            MarkDirty();
        }, 24);
        var cle = cancel.GetComponent<LayoutElement>(); cle.preferredWidth = 28; cle.minWidth = 28; cle.flexibleWidth = 0;

        rows.Add(new QueueRow
        {
            order = order, rt = rt, fill = fill, label = label,
            pauseLabel = pause.GetComponentInChildren<TMP_Text>()
        });
    }

    // After a drag moves the model, re-sort the EXISTING row objects to match. Never rebuilds — the row
    // under the cursor has to survive for the drag to continue.
    void ResyncRowOrder()
    {
        var um = UnitManager.Instance; if (um == null) return;
        foreach (var r in rows)
        {
            int idx = um.IndexOfOrder(r.order);
            if (idx >= 0) r.rt.SetSiblingIndex(idx + 1);   // +1: the tools row sits at the top
        }
        lastQueueSig = BuildSig(um);
    }

    static string BuildSig(UnitManager um)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var o in um.BuildQueue) sb.Append(o.id).Append(',');
        return sb.ToString();
    }

    void UpdateQueueRows(UnitManager um)
    {
        foreach (var r in rows)
        {
            var o = r.order;
            var info = UnitDatabase.Get(o.type);
            int pos = um.IndexOfOrder(o);
            if (pos < 0) continue;

            // Only nudge the bar when it would visibly move — sub-pixel churn dirties the layout for
            // nothing, and there is one of these per queued ship.
            float prog = o.Progress;
            if (float.IsNaN(r.lastFill) || Mathf.Abs(prog - r.lastFill) > 0.0015f)
            {
                r.lastFill = prog;
                r.fill.rectTransform.anchorMax = new Vector2(prog, 1);
            }

            string state;
            Color barColor;
            switch (o.state)
            {
                case BuildState.Building:
                    state = $"<color=#4DFF6E>Building</color> — {o.Progress * 100f:F0}% ({GameCalendar.Duration(o.Remaining)} left)";
                    barColor = UITheme.Accent; break;
                case BuildState.Paused:
                    state = $"<color=#FFBF4D>Paused</color> at {o.Progress * 100f:F0}% — its {o.Power} power went to the next ship";
                    barColor = UITheme.Warn; break;
                case BuildState.Impossible:
                    state = $"<color=#FF6659>Needs {o.Power} build power</color> — more than your yards can supply";
                    barColor = UITheme.Bad; break;
                default:
                    state = $"<color=#9FB4C8>Queued</color> — waiting for {o.Power} build power";
                    barColor = UITheme.SubText; break;
            }
            if (barColor != r.lastColor) { r.lastColor = barColor; r.fill.color = barColor; }

            // Where this hull is going, when it is going anywhere. On the row rather than only on the
            // control that set it, because the setting applies at QUEUE time: two ships on the same
            // list can be bound for different squadrons, and the only honest place to say so is beside
            // each of them.
            string bound = o.squadron >= 1 && !ControlGroups.IsEmpty(o.squadron)
                ? $"  <size=10><color=#7FE0A0>-> {Squadrons.NameOf(o.squadron)}</color></size>"
                : "";

            string text = $"<b>{o.DisplayName}</b>  <size=10><color=#8FD0FF>{o.Power}p</color></size>{bound}  <size=10>{state}</size>";
            if (text != r.lastLabel) { r.lastLabel = text; r.label.text = text; }

            string pause = o.paused ? "»" : "||";
            if (r.pauseLabel != null && pause != r.lastPause) { r.lastPause = pause; r.pauseLabel.text = pause; }
        }
    }

    // The hull's thumbnail in your civilization's art (ShipThumbnails), with the ship type on hover.
    static void AddIcon(Transform parent, UnitType type, float size)
    {
        ShipThumbnails.Icon(parent, type, ShipThumbnails.PlayerCiv, size,
                            ShipThumbnails.Tip(type, ShipThumbnails.PlayerCiv, false));
    }

    // One-line summary of a hull's passive station/worker effects (blank for plain ships).
    static string EffectSummary(UnitInfo i)
    {
        var parts = new List<string>();
        if (i.researchAura > 0f) parts.Add($"+{i.researchAura:0.#} research/s");
        if (i.supplyBonus > 0f) parts.Add($"{ResourceIcons.Tag(ResourceKind.Metal)}{ResourceIcons.Tag(ResourceKind.Energy)}+{i.supplyBonus:0.#}/s supply");
        if (i.mineBonus > 0f) parts.Add($"{ResourceIcons.Tag(ResourceKind.Metal)}+{i.mineBonus:0.#}/s mining");
        if (i.terraformAura > 0f) parts.Add($"+{i.terraformAura:0.#}× terraform speed");
        if (i.relayBoost > 0f) parts.Add($"+{i.relayBoost * 100f:0}% fleet range & speed");
        if (i.deepSpace) parts.Add("runs on starlight — deploy anywhere");
        return string.Join("   ", parts);
    }

}
