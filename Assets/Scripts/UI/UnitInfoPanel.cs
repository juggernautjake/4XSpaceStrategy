using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

// Shows a selected ship's stats, rank, owner and current task with a loading bar + time remaining.
// Lets you rename it, send it, and (once at a location) survey/research or begin colonizing.
public class UnitInfoPanel : MonoBehaviour
{
    public static UnitInfoPanel Instance;

    GameObject root;
    TMP_Text titleText, body, progressLabel;
    TMP_InputField nameInput;
    Image progressFill;
    // Hull and shield condition, side by side (Shields.cs).
    Image hullFill, shieldFill;
    TMP_Text hullLabel, shieldLabel;
    GameObject shieldHalf;
    Button surveyBtn, researchBtn, colonizeBtn, terraformBtn, returnBtn, scrapBtn, pauseBtn;
    Button laneBtn; TMP_Text laneLabel;   // "Scan for Hyperlanes" (2026-12-10, Hyperlanes)
    TMP_Text researchLabel;
    TMP_Text pauseLabel, colonizeLabel, terraformLabel;
    Toggle queueModeToggle;
    RectTransform queueList;
    TMP_Text queueHeader;
    string lastQueueSig = "";
    Unit current;
    RawImage portrait;   // the ship's hull thumbnail beside its name (ShipThumbnails; hover = ship type)

    bool QueueMode => queueModeToggle != null && queueModeToggle.isOn;

    public static void Create(Transform parent)
    {
        if (Instance != null) return;
        var go = new GameObject("UnitInfoPanel");
        go.transform.SetParent(parent, false);
        Instance = go.AddComponent<UnitInfoPanel>();
        Instance.Build(parent);
    }

    void Build(Transform parent)
    {
        var win = UIFactory.Window(parent, "Ship", new Vector2(400, 580), out root, out titleText);
        var rt = root.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = new Vector2(1f, 0.5f);
        rt.pivot = new Vector2(1f, 0.5f);
        rt.anchoredPosition = new Vector2(-16, -60);

        // SCROLLED, not a plain VerticalLayoutGroup on the window.
        //
        // This panel stacks roughly 730px of controls — name field, seven buttons, two rows, a toggle, a
        // progress bar and the order queue — into a 580px window that the player can then resize smaller.
        // A layout group answers that overflow by shrinking every child toward zero, and it shrinks the
        // things with no minHeight hardest: that is how the queue-mode toggle ended up 14px tall, too
        // short to click and too short for its own 16px label. A ScrollView's ContentSizeFitter gives
        // every control its full preferred height instead and puts the overflow below the fold, which is
        // also what makes the panel survive being resized.
        var holder = UIFactory.NewUI(win, "Holder").GetComponent<RectTransform>();
        UIFactory.Stretch(holder);
        UIFactory.ScrollView(holder, out RectTransform content);

        // Name is read-only until you press Edit Name (so a stray click can't rename a ship).
        // The hull's portrait beside the name.
        var nameRow = UIFactory.NewUI(content, "NameRow");
        UIFactory.AddLayout(nameRow, 64f, 64f);
        var nrh = nameRow.AddComponent<HorizontalLayoutGroup>();
        nrh.spacing = 8; nrh.childAlignment = TextAnchor.MiddleLeft;
        nrh.childControlWidth = true; nrh.childControlHeight = true;
        nrh.childForceExpandWidth = false; nrh.childForceExpandHeight = false;
        portrait = ShipThumbnails.Icon(nameRow.transform, UnitType.Scout, ShipThumbnails.PlayerCiv, 64f, null);
        nameInput = UIFactory.InputField(nameRow.transform, "Ship name…", "", 44f);
        UIFactory.Ensure<LayoutElement>(nameInput.gameObject).flexibleWidth = 1f;
        nameInput.interactable = false;
        if (nameInput.textComponent != null) nameInput.textComponent.fontSize = UITheme.HeaderSize;
        var phc = nameInput.placeholder as TMP_Text; if (phc != null) phc.fontSize = UITheme.HeaderSize;
        nameInput.onEndEdit.AddListener(v =>
        {
            if (current != null && !string.IsNullOrWhiteSpace(v)) { current.name = v.Trim(); Refresh(); }

            // LOCKED BACK NEXT FRAME, not here.
            //
            // onEndEdit fires from inside TMP_InputField.OnDeselect, which is itself running inside
            // EventSystem's selection change. Writing `interactable = false` there re-enters Selectable's
            // selection handling while it is already mid-flight, and Unity logs "Attempting to select
            // while already selecting an object" every time a ship is renamed. Nothing breaks, but a
            // warning the player's own actions produce on a normal path is one nobody can then use to
            // find a real fault.
            //
            // Deferring by one frame lets the selection change finish first, and the field is only
            // editable for that one extra frame — which nothing can reach, because the click that ended
            // the edit has already been consumed.
            StartCoroutine(LockNameNextFrame());
        });
        UIFactory.Button(content, "Edit Name", () =>
        {
            if (current == null) return;
            nameInput.interactable = true;
            nameInput.ActivateInputField();
        }, 34);

        body = UIFactory.Label(content, "", UITheme.SmallSize, UITheme.Text, 168);
        body.alignment = TextAlignmentOptions.TopLeft;

        // Hull and shield: two bars on one row, the shield to the right of the hull it protects.
        var condRow = UIFactory.NewUI(content, "Condition");
        UIFactory.AddLayout(condRow, 18);
        var ch = condRow.AddComponent<HorizontalLayoutGroup>();
        ch.spacing = 6; ch.childControlWidth = true; ch.childControlHeight = true; ch.childForceExpandWidth = true;
        CondBar(condRow.transform, "Hull", UITheme.Good, out hullFill, out hullLabel);
        shieldHalf = CondBar(condRow.transform, "Shield", Shields.BarColour(1f), out shieldFill, out shieldLabel);

        // Task loading bar.
        var barHolder = UIFactory.NewUI(content, "Bar");
        UIFactory.AddLayout(barHolder, 20);
        var track = UIFactory.Panel(barHolder.transform, "Track", UITheme.TrackBg);
        UIFactory.Stretch(track.rectTransform);
        progressFill = UIFactory.Panel(track.transform, "Fill", UITheme.Good);
        var frt = progressFill.rectTransform;
        frt.anchorMin = new Vector2(0, 0); frt.anchorMax = new Vector2(0, 1); frt.offsetMin = Vector2.zero; frt.offsetMax = Vector2.zero;
        progressLabel = UIFactory.Text(barHolder.transform, "", UITheme.SmallSize, UITheme.Text, TextAlignmentOptions.Center);
        UIFactory.Stretch(progressLabel.rectTransform);

        // When Queue mode is ON, the action buttons ADD to the queue instead of replacing; when OFF
        // they do it now. (Right-clicking the map with Ctrl also queues.)
        queueModeToggle = UIFactory.Toggle(content, "Queue mode (add to end instead of doing now)", false, null);

        surveyBtn = UIFactory.Button(content, ResourceIcons.Tag(StatIcon.Survey) + "Survey / Collect Samples", DoSurvey, 28);
        // "Deep Survey", not "Research Here": it is the second half of the survey ladder — the surface
        // pass any explorer can fly, then the long landing a research ship makes on top of it.
        researchBtn = UIFactory.Button(content, ResourceIcons.With(ResourceKind.Research, "Deep Survey"), DoResearch, 28);
        researchLabel = researchBtn.GetComponentInChildren<TMP_Text>();
        colonizeBtn = UIFactory.Button(content, ResourceIcons.Tag(StatIcon.Colonize) + "Found Colony", DoColonize, 28);
        colonizeLabel = colonizeBtn.GetComponentInChildren<TMP_Text>();
        terraformBtn = UIFactory.Button(content, ResourceIcons.Tag(StatIcon.Terraform) + "Terraform", DoTerraform, 28);
        terraformLabel = terraformBtn.GetComponentInChildren<TMP_Text>();
        // Science ships with Survey Scopes chart the hyperlanes out of the system they are in (Hyperlanes).
        laneBtn = UIFactory.Button(content, ResourceIcons.Tag(StatIcon.Survey) + "Scan for Hyperlanes", DoLaneScan, 28);
        laneLabel = laneBtn.GetComponentInChildren<TMP_Text>();

        var row = UIFactory.NewUI(content, "Row"); UIFactory.AddLayout(row, 30);
        var h = row.AddComponent<HorizontalLayoutGroup>(); h.spacing = 6; h.childControlWidth = true; h.childControlHeight = true; h.childForceExpandWidth = true;
        // TWO ways to send, because they answer different situations. "Send…" arms click-to-target and
        // is the fast one when the destination is on screen. "Send to…" lists everywhere you have
        // actually charted, which is the only workable route to a world three systems over.
        UIFactory.Button(row.transform, ResourceIcons.Tag(StatIcon.Move) + "Send…", DoSend, 28);
        UIFactory.Button(row.transform, ResourceIcons.Tag(StatIcon.Move) + "Send to…", DoSendTo, 28);
        returnBtn = UIFactory.Button(row.transform, ResourceIcons.Tag(StatIcon.Home) + "Return Home", DoReturn, 28);

        // Queue controls + a live list of queued orders (each removable).
        var qrow = UIFactory.NewUI(content, "QueueRow"); UIFactory.AddLayout(qrow, 30);
        var qh = qrow.AddComponent<HorizontalLayoutGroup>(); qh.spacing = 6; qh.childControlWidth = true; qh.childControlHeight = true; qh.childForceExpandWidth = true;
        pauseBtn = UIFactory.Button(qrow.transform, ResourceIcons.With(StatIcon.Pause, "Pause Queue"), TogglePause, 28);
        pauseLabel = pauseBtn.GetComponentInChildren<TMP_Text>();
        UIFactory.Button(qrow.transform, ResourceIcons.Tag(StatIcon.Stop) + "Stop All", DoStop, 28);

        queueHeader = UIFactory.Label(content, "Orders", UITheme.SmallSize, UITheme.Accent, 16);
        var qholder = UIFactory.NewUI(content, "QueueHolder").GetComponent<RectTransform>();
        UIFactory.AddLayout(qholder.gameObject, 110);
        UIFactory.ScrollView(qholder, out queueList);

        var row2 = UIFactory.NewUI(content, "Row2"); UIFactory.AddLayout(row2, 30);
        var h2 = row2.AddComponent<HorizontalLayoutGroup>(); h2.spacing = 6; h2.childControlWidth = true; h2.childControlHeight = true; h2.childForceExpandWidth = true;
        var sd = UIFactory.Button(row2.transform, ResourceIcons.Tag(StatIcon.SelfDestruct) + "Self-Destruct", () => { if (current != null) { UnitManager.Instance?.DestroyUnit(current, false); root.SetActive(false); } }, 28);
        var sdc = sd.colors; sdc.normalColor = new Color(0.4f, 0.15f, 0.15f); sd.colors = sdc;
        scrapBtn = UIFactory.Button(row2.transform, ResourceIcons.Tag(StatIcon.Scrap) + "Scrap (20-30%)", () => { if (current != null) { UnitManager.Instance?.DestroyUnit(current, true); root.SetActive(false); } }, 28);

        root.SetActive(false);
    }

    /// Re-lock the name field one frame after the edit ends.
    ///
    /// See the note at onEndEdit: that callback runs from inside the EventSystem's own selection change,
    /// and writing `interactable` there re-enters Selectable's selection handling — which Unity reports
    /// as "Attempting to select while already selecting an object" on every single rename. One frame's
    /// delay lets the selection settle first.
    System.Collections.IEnumerator LockNameNextFrame()
    {
        yield return null;
        if (nameInput != null) nameInput.interactable = false;
    }

    /// One labelled condition bar filling half a row. Returns its holder, so the shield half can be
    /// hidden for a hull that carries no shield.
    static GameObject CondBar(Transform parent, string name, Color colour, out Image fill, out TMP_Text label)
    {
        var holder = UIFactory.NewUI(parent, name);
        var track = UIFactory.Panel(holder.transform, "Track", UITheme.TrackBg);
        track.raycastTarget = false;
        UIFactory.Stretch(track.rectTransform);
        fill = UIFactory.Panel(track.transform, "Fill", colour);
        fill.raycastTarget = false;
        var frt = fill.rectTransform;
        frt.anchorMin = Vector2.zero; frt.anchorMax = new Vector2(1f, 1f);
        frt.offsetMin = Vector2.zero; frt.offsetMax = Vector2.zero;
        label = UIFactory.Text(holder.transform, "", UITheme.SmallSize, UITheme.Text, TextAlignmentOptions.Center);
        label.raycastTarget = false;
        UIFactory.Stretch(label.rectTransform);
        return holder;
    }

    void RefreshCondition(Unit u)
    {
        if (hullFill == null) return;
        float hf = u.HealthFraction;
        hullFill.rectTransform.anchorMax = new Vector2(hf, 1f);
        hullFill.color = Fleets.ConditionColor(hf);
        hullLabel.text = $"{ResourceIcons.Tag(StatIcon.Hull)}Hull {u.Health:F0}/{u.EffectiveHealth}";
        // 2026-12-14: repairing (ShipRepair) — the ETA rides on the bar; the full line is the status icon's tooltip.
        float eta = ShipRepair.EtaDays(u);
        if (eta >= 0f) hullLabel.text += $" <color=#7FE0C0>repairing, {GameCalendar.Duration(eta)}</color>";
        else if (u.HealthFraction < 0.999f && ShipRepair.Blocked(u)) hullLabel.text += " <color=#FFBF4D>(repairs held)</color>";

        bool shielded = u.MaxShield > 0;
        if (shieldHalf != null && shieldHalf.activeSelf != shielded) shieldHalf.SetActive(shielded);
        if (!shielded) return;
        float sf = u.ShieldFraction;
        shieldFill.rectTransform.anchorMax = new Vector2(sf, 1f);
        shieldFill.color = Shields.BarColour(sf);
        shieldLabel.text = sf <= 0.001f ? ResourceIcons.With(StatIcon.Shield, "Shield DOWN") : $"{ResourceIcons.Tag(StatIcon.Shield)}Shield {u.Shield:F0}/{u.MaxShield}";
    }

    public void Show(Unit u)
    {
        current = u;
        if (u == null) { root.SetActive(false); return; }
        nameInput.text = u.name;
        titleText.text = u.name;
        if (portrait != null) ShipThumbnails.Bind(portrait, u);
        root.SetActive(true);
        root.GetComponent<RectTransform>().SetAsLastSibling();
        Refresh();
    }

    // These issue ORDERS (so they travel-then-act if needed, and can be queued/interrupted).
    // Actions target the ship's current location, or — in Queue mode — the destination of its last
    // queued order (so you can chain "go to X, then survey X").
    CelestialBody ActionTarget()
    {
        if (current == null) return null;
        if (QueueMode && current.orders != null && current.orders.Count > 0)
        {
            for (int i = current.orders.Count - 1; i >= 0; i--)
                if (current.orders[i].target != null) return current.orders[i].target;
        }
        return current.location;
    }

    void DoSurvey()
    {
        var t = ActionTarget();
        if (current == null || t == null || !current.Info.canExplore) return;
        UnitManager.Instance?.IssueAction(new List<Unit> { current }, OrderKind.Survey, t, QueueMode);
    }

    void DoResearch()
    {
        var t = ActionTarget();
        if (current == null || t == null || !current.Info.canResearch) return;
        UnitManager.Instance?.IssueAction(new List<Unit> { current }, OrderKind.Research, t, QueueMode);
    }

    void DoColonize()
    {
        var t = ActionTarget();
        if (current == null || t == null || !current.Info.canColonize) return;
        if (!Claim.ColonyShipMayTarget(t)) return;
        UnitManager.Instance?.IssueAction(new List<Unit> { current }, OrderKind.Colonize, t, QueueMode);
    }

    void DoTerraform()
    {
        var t = ActionTarget();
        if (current == null || t == null || !current.Info.canTerraform) return;
        UnitManager.Instance?.IssueAction(new List<Unit> { current }, OrderKind.Terraform, t, QueueMode);
    }

    // One-line summary of a station/worker's passive effects (matches the shipyard card).
    static string StationEffectText(Unit u)
    {
        var i = u.Info;
        var parts = new List<string>();
        if (i.researchAura > 0f) parts.Add($"+{i.researchAura:0.#} research/s");
        // A designed Cargo Ship hauls by its Cargo Bays; a Construction Ship lends its bays' Labor (2026-12-09).
        if (i.supplyBonus > 0f) parts.Add($"{ResourceIcons.Tag(ResourceKind.Metal)}{ResourceIcons.Tag(ResourceKind.Energy)}+{i.supplyBonus * ShipBays.CargoFactor(u):0.##}/s supply");
        var bays = ShipBays.StatsOf(u);
        if (bays != null && bays.labor > 0f) parts.Add($"{ResourceIcons.Tag(ResourceKind.Labor)}+{bays.labor:0.#} Labor where docked");
        if (i.mineBonus > 0f) parts.Add($"{ResourceIcons.Tag(ResourceKind.Metal)}+{i.mineBonus:0.#}/s mining");
        if (i.terraformAura > 0f) parts.Add($"+{i.terraformAura:0.#}× terraform speed at its world");
        if (i.relayBoost > 0f) parts.Add($"+{i.relayBoost * 100f:0}% fleet range & speed");
        return string.Join("   ", parts);
    }

    void DoStop() { if (current != null) UnitManager.Instance?.StopAll(current); }
    void TogglePause() { if (current != null) UnitManager.Instance?.SetPaused(current, !current.queuePaused); }

    void DoSend()
    {
        // Include ships/stations parked in open space (deep-space stations), not just those at a body.
        var fleet = new List<Unit>();
        foreach (var u in UnitSelection.Selected) if (u.location != null || u.inSpace) fleet.Add(u);
        if (fleet.Count == 0 && current != null && (current.location != null || current.inSpace)) fleet.Add(current);
        FleetMovementController.Instance?.Arm(fleet);
    }

    /// Open the destination list for whatever is selected (or, failing that, the ship on show).
    void DoSendTo()
    {
        var fleet = new List<Unit>();
        foreach (var u in UnitSelection.Selected) if (u.location != null || u.inSpace) fleet.Add(u);
        if (fleet.Count == 0 && current != null && (current.location != null || current.inSpace)) fleet.Add(current);
        SendToWindow.Instance?.Open(fleet);
    }

    void DoLaneScan()
    {
        if (current == null) return;
        if (Hyperlanes.IsScanning(current, out _, out _)) Hyperlanes.CancelScan(current);
        else Hyperlanes.StartScan(current);
        Refresh();
    }

    void DoReturn()
    {
        if (current == null || current.location == null) return;
        UnitManager.Instance?.SendUnitsHome(new List<Unit> { current });
    }

    void Update()
    {
        if (root.activeSelf && current != null) Refresh();
    }

    void Refresh()
    {
        if (current == null) return;
        var u = current;
        string ownerHex = "#" + ColorUtility.ToHtmlStringRGB(FactionManager.OwnerColor(u.owner));

        float prog = 0f; string task;
        switch (u.status)
        {
            case UnitStatus.Traveling:
                prog = u.TravelProgress;
                task = FtlTravel.TaskText(u) ?? $"Traveling to {(u.travelTarget != null ? u.travelTarget.name : "?")} ({GameCalendar.Duration(Mathf.Max(0f, u.travelDuration - u.travelElapsed))})";
                break;
            case UnitStatus.Exploring:
                prog = Survey.Progress(u.location, false);
                task = $"Surveying {(u.location != null ? u.location.name : "?")}";
                break;
            case UnitStatus.Colonizing:
                prog = u.location != null ? u.location.claimProgress : 0f;
                task = $"Colonizing {(u.location != null ? u.location.name : "?")}";
                break;
            case UnitStatus.Researching:
                prog = Survey.Progress(u.location, true);
                task = $"Deep surveying {(u.location != null ? u.location.name : "?")}";
                break;
            case UnitStatus.Returning: task = "Returning home"; break;
            default: task = u.location != null ? $"Idle at {u.location.name}" : "Idle"; break;
        }
        if (u.status != UnitStatus.Traveling && Hyperlanes.IsScanning(u, out float laneProg, out float laneLeft))
        {
            prog = laneProg;
            task = $"<color=#8FB8FF>Scanning for hyperlanes</color> ({GameCalendar.Duration(laneLeft)} left)";
        }
        if (u.queuePaused) task += "  <color=#FFBF4D>(paused)</color>";

        progressFill.rectTransform.anchorMax = new Vector2(Mathf.Clamp01(prog), 1f);
        progressLabel.text = prog > 0f ? $"{prog * 100f:F0}%" : "";
        RefreshCondition(u);

        string queueLine = "";
        if (u.orders != null && u.orders.Count > 1)
            queueLine = $"\n<color=#9FB4C8>Queue:</color> {u.orders.Count - 1} more order(s)";
        string sampleLine = u.samples != null && u.samples.Count > 0
            ? $"\n<color=#8FD0FF>Carrying {u.samples.Count} ore sample(s)</color> (needs a world with a research centre)"
            : "";

        float er = UnitManager.Instance != null ? UnitManager.Instance.EffectiveRange(u) : u.Info.range;
        string rangeStr = (u.Info.range <= 0 || er >= float.MaxValue) ? "unlimited" : $"{er:F0}";

        // Station / worker readout: role, whether it's deployed and working, and its live effects.
        string structLine = "";
        if (u.Info.isStation || u.Info.isWorker)
        {
            bool deployed = u.status != UnitStatus.Traveling && (u.location != null || u.inSpace);
            string where = u.location != null ? $"at {u.location.name}" : (u.inSpace ? "in deep space" : "in transit");
            string kind = u.Info.isStation ? $"Station · {u.Info.stationRole}" : "Civilian";
            string state = deployed ? $"<color=#4DFF6E>deployed & working</color> ({where})" : "<color=#FFBF4D>not yet deployed — send it to position</color>";
            structLine = $"\n<color=#B39DFF>{kind}:</color> {state}";
            string fx = StationEffectText(u);
            if (fx != "") structLine += $"\n<color=#8FE9C0>{fx}</color>";
        }

        // ---- what it is carrying ----------------------------------------------------------------
        //
        // Only for hulls that have guns, because "Armament: none" on a colony ship is a line that
        // exists to be scrolled past. Ordnance is named to the round, since four torpedoes and four
        // hundred autocannon shells are the same bar and completely different situations, and the
        // one number a player needs before committing to a fight is how many of the scarce thing is
        // left.
        string armsLine = "";
        var loadout = Weaponry.For(u);
        if (loadout != null && loadout.Length > 0)
        {
            armsLine = "\n<color=#8FD0FF>Armament:</color>";
            for (int k = 0; k < loadout.Length; k++)
            {
                var w = loadout[k];
                if (w == null) continue;
                if (w.ammo == AmmoKind.Ordnance)
                {
                    Magazines.MountAmmo(u, k, out float have, out float full);
                    int left = Mathf.FloorToInt(have);
                    string col = left <= 0 ? "#FF6A5C" : (have < full * 0.25f ? "#FFBF4D" : "#D9E6F2");
                    armsLine += $"\n  {ResourceIcons.Tag(ResourceIcons.For(w.cls))}{w.name}  <color={col}>{left}/{Mathf.FloorToInt(full)}</color>";
                }
                else
                {
                    armsLine += $"\n  {ResourceIcons.Tag(ResourceIcons.For(w.cls))}{w.name}  <color=#7FA9D4>reactor</color>";
                }
            }
            armsLine += $"\n  {ResourceIcons.Tag(ResourceKind.Energy)}Capacitor <color=#7FA9D4>{Magazines.EnergyFraction(u) * 100f:F0}%</color>";
            if (Magazines.Resupplying(u)) armsLine += "   <color=#4DFF6E>rearming</color>";
            else if (Magazines.CarriesOrdnance(u) && Magazines.AmmoFraction(u) <= 0.001f)
                armsLine += "   <color=#FF6A5C>out of ordnance — return to a colony, station or carrier</color>";
            // 2026-12-18 fleet supply: combat and crew supply, where it stands, and any low-supply penalty.
            if (FleetSupply.Uses(u)) armsLine += "\n  " + FleetSupply.Report(u);

            // ---- what it has been told to do about it ------------------------------------------
            //
            // Only when there IS a standing order. A line reading "Orders: none" on every warship in
            // the game is a line that trains the eye to skip the whole block, including the times it
            // says something.
            var focus = CombatOrders.FocusFor(u);
            if (focus != null)
                armsLine += $"\n  {ResourceIcons.Tag(StatIcon.Accuracy)}<color=#FF8A7A>Concentrating fire on {focus.name}</color>";
            if (CombatOrders.Holding(u))
                armsLine += $"\n  {ResourceIcons.Tag(StatIcon.Hold)}<color=#FFBF4D>Holding position</color> — its squadron will not move it";
        }

        // Ionized by an Ion Cannon (2026-12-09): what it costs, and when the FTL drive is back.
        string ionLine = Ionization.Ionized(u) ? "\n" + Ionization.StatusLine(u) : "";
        // Blocks knocked out by damage (ShipDamage, 2026-12-10): "Damaged: drives 60% · 2 gun blocks out".
        string blockLine = ShipDamage.StatusLine(u);
        if (blockLine.Length > 0) ionLine += "\n" + blockLine;
        // FTL (2026-12-10, FtlRules): each method the empire has, and how well this ship's drive serves it.
        string ftlLine = "\n<color=#8FD0FF>FTL:</color> " + FtlRules.StatusLine(u);

        body.text =
            $"<b>{u.Info.name}</b>  ·  <color=#FFD24D>{u.RankName}</color>\n" +
            $"Owner: <color={ownerHex}>{FactionManager.OwnerName(u.owner)}</color>\n" +
            $"{ResourceIcons.Tag(StatIcon.Hull)}Health {u.EffectiveHealth}  {ResourceIcons.Tag(StatIcon.Armor)}Armor {u.Armor}  {ResourceIcons.Tag(StatIcon.Speed)}Speed {u.Speed}  {ResourceIcons.Tag(StatIcon.Reach)}Range {rangeStr}\n" +
            $"{ResourceIcons.Tag(ResourceKind.Research)}Research {u.EffectiveResearch}  {ResourceIcons.Tag(StatIcon.Attack)}Attack {u.EffectiveAttack}{ftlLine}{armsLine}{ionLine}\n" +
            $"{ResourceIcons.Tag(StatIcon.Rank)}XP {u.experience:F0}  {ResourceIcons.Tag(StatIcon.Survey)}Worlds {u.worldsExplored}{structLine}\n\n" +
            $"<color=#8FD0FF>Task:</color> {task}{queueLine}{sampleLine}";

        // Button availability. In Queue mode the target is the ship's last queued destination (so you
        // can chain "go to X, then survey/research/colonize X" even before it arrives).
        var t = ActionTarget();
        bool q = QueueMode;
        surveyBtn.interactable = t != null && u.Info.canExplore && (q || !t.Surveyed);
        // One rule (Survey.CanDeepSurvey) for every surface that offers the order. The old three-tier
        // ladder gated this behind Empire Tech 4 and 7 for a "tier" that no longer unlocks anything, so a
        // half-read world from an older save could be locked out of finishing.
        bool canDeep = t != null && Survey.CanDeepSurvey(t, u, out _);
        researchBtn.interactable = t != null && u.Info.canResearch && (q || canDeep);
        if (researchLabel != null)
        {
            if (t == null) researchLabel.text = ResourceIcons.With(ResourceKind.Research, "Deep Survey");
            else if (t.deepProgress >= 1f) researchLabel.text = ResourceIcons.With(ResourceKind.Research, "Fully studied");
            else if (!t.Surveyed && u.Info.canExplore && u.Info.canResearch) researchLabel.text = ResourceIcons.With(ResourceKind.Research, "Survey + Deep Survey");
            else researchLabel.text = t.deepProgress > 0f ? $"{ResourceIcons.Tag(ResourceKind.Research)}Deep Survey ({t.deepProgress * 100f:F0}%)" : ResourceIcons.With(ResourceKind.Research, "Deep Survey");
        }
        returnBtn.interactable = u.location != null && u.location != UnitManager.Instance?.HomePlanet;
        scrapBtn.interactable = UnitManager.Instance != null && UnitManager.Instance.CanScrap(u);
        if (pauseLabel != null) pauseLabel.text = u.queuePaused ? ResourceIcons.With(StatIcon.Play, "Resume Queue") : ResourceIcons.With(StatIcon.Pause, "Pause Queue");

        UpdateColonizeButton(u, t);

        // Scan for Hyperlanes: only on ships with Survey Scopes (2026-12-10, Hyperlanes).
        bool scopes = u.owner == FactionManager.Player && Hyperlanes.ScopeCount(u) > 0;
        laneBtn.gameObject.SetActive(scopes);
        if (scopes)
        {
            if (Hyperlanes.IsScanning(u, out float scanProg, out _))
            {
                laneBtn.interactable = true;
                if (laneLabel != null) laneLabel.text = $"{ResourceIcons.Tag(StatIcon.Stop)}Cancel hyperlane scan ({scanProg * 100f:0}%)";
            }
            else
            {
                bool canScan = Hyperlanes.CanScan(u, true, out string scanWhy);
                laneBtn.interactable = canScan;
                if (laneLabel != null)
                    laneLabel.text = canScan
                        ? $"{ResourceIcons.Tag(StatIcon.Survey)}Scan for Hyperlanes ({GameCalendar.Duration(Hyperlanes.ScanDays(u))})"
                        : $"{ResourceIcons.Tag(StatIcon.Survey)}Scan for Hyperlanes — {scanWhy}";
            }
        }

        // Terraform button only exists for terraformer-capable ships.
        terraformBtn.gameObject.SetActive(u.Info.canTerraform);
        if (u.Info.canTerraform)
        {
            string tr = null;
            if (t == null) tr = QueueMode ? "queue a destination first" : "travel to a world first";
            else if (t.habitability >= Colony.FoundThreshold) tr = "already habitable";
            else if (!Colony.CanReachLivable(t)) tr = "can't be made livable";
            terraformBtn.interactable = tr == null;
            if (terraformLabel != null) terraformLabel.text = tr == null ? $"{ResourceIcons.Tag(StatIcon.Terraform)}Terraform {t.name}" : $"{ResourceIcons.Tag(StatIcon.Terraform)}Terraform — {tr}";
        }

        RefreshQueue(u);
    }

    // The Found Colony button is locked with a plain-language reason when it can't be used, so it's
    // always clear WHY colonization isn't available.
    void UpdateColonizeButton(Unit u, CelestialBody t)
    {
        string reason = null;
        if (!u.Info.canColonize) reason = "colony ship only";
        else if (t == null) reason = QueueMode ? "queue a destination first" : "travel to a world first";
        else if (!Claim.ColonyShipMayTarget(t)) reason = t.settled ? "already yours" : "a landing is already pending here";
        else if (t.habitability < UnitManager.ColonizeMinHabitability)
            reason = $"needs {UnitManager.ColonizeMinHabitability:F0}% hab (this: {t.habitability:F0}%)";

        colonizeBtn.interactable = reason == null;
        if (colonizeLabel != null)
            colonizeLabel.text = reason == null ? ResourceIcons.With(StatIcon.Colonize, "Found Colony (consumes ship)") : $"{ResourceIcons.Tag(StatIcon.Colonize)}Found Colony — {reason}";
    }

    // Rebuilds the visible order list only when it actually changes (so it's not recreated per frame).
    void RefreshQueue(Unit u)
    {
        string sig = u.queuePaused ? "P" : "";
        if (u.orders != null) foreach (var o in u.orders) sig += $"|{(int)o.kind}:{(o.target != null ? o.target.name : (o.isPoint ? "space" : "?"))}";
        if (sig == lastQueueSig) return;
        lastQueueSig = sig;

        for (int i = queueList.childCount - 1; i >= 0; i--) Destroy(queueList.GetChild(i).gameObject);

        int count = u.orders != null ? u.orders.Count : 0;
        queueHeader.text = count == 0 ? "Orders — none" : $"Orders ({count})" + (u.queuePaused ? "  <color=#FFBF4D>PAUSED</color>" : "");
        if (count == 0)
        {
            UIFactory.Label(queueList, "<color=#7C8CA0>Idle. Use Queue mode or Ctrl+right-click to line up orders.</color>", UITheme.SmallSize, UITheme.SubText, 30);
            return;
        }

        for (int i = 0; i < count; i++)
        {
            int idx = i;
            var o = u.orders[i];
            var rowGo = UIFactory.NewUI(queueList, "Order");
            UIFactory.AddLayout(rowGo, 26);
            var hl = rowGo.AddComponent<HorizontalLayoutGroup>();
            hl.spacing = 4; hl.childControlWidth = true; hl.childControlHeight = true; hl.childForceExpandWidth = false;

            string tag = i == 0 ? "<color=#4DFF6E>»</color>" : $"{i}.";
            var lbl = UIFactory.Text(rowGo.transform, $"{tag} {ResourceIcons.OrderTag(o.kind)}{o.Describe()}", UITheme.SmallSize, UITheme.Text, TextAlignmentOptions.Left);
            var le = lbl.gameObject.AddComponent<LayoutElement>(); le.flexibleWidth = 1;

            var rm = UIFactory.Button(rowGo.transform, "X", () => UnitManager.Instance?.RemoveOrder(current, idx), 22);
            var rmle = rm.GetComponent<LayoutElement>(); if (rmle != null) { rmle.minWidth = 26; rmle.preferredWidth = 26; }
        }
    }
}
