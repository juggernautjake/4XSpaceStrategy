using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

// The Inspector's tabs for SHIPS, STATIONS and FLEETS.
//
//   Ship:    Overview (task + actions) · Orders (the queue) · Stats · Effects (stations only)
//   Fleet:   Ships (the roster) · Orders (issued to everyone at once)
public partial class InspectorWindow
{
    void CollectUnitTabs()
    {
        tabs.Add(new InspectorTab("Overview", BuildUnitOverview));
        tabs.Add(new InspectorTab("Orders", BuildUnitOrders));
        tabs.Add(new InspectorTab("Stats", BuildUnitStats));
        tabs.Add(new InspectorTab("Effects", BuildUnitEffects,
            () => target.unit != null && (target.unit.Info.isStation || target.unit.Info.isWorker)));
    }

    // ---------------- Ship overview ----------------
    void BuildUnitOverview(Transform p)
    {
        var u = target.unit;

        var card = Card(p);
        // The hull's portrait (ShipThumbnails; hover = ship type).
        var portraitHolder = UIFactory.NewUI(card, "Portrait");
        UIFactory.AddLayout(portraitHolder, 84f, 84f);
        ShipThumbnails.Icon(portraitHolder.transform, u, 80f);
        {   // 2026-12-10: what it is doing, on the portrait's corner (ShipStatusIcons; hover = details)
            var sc = ShipStatusIcons.Chip(portraitHolder.transform, u, 22f, false);
            sc.anchorMin = sc.anchorMax = sc.pivot = new Vector2(0f, 1f);
            sc.anchoredPosition = new Vector2(1f, -1f);
        }
        Stat(card, "Class", () => u.FromDesign
            ? $"{u.designName} <color=#9FB4C8>(design, drawn as {u.Info.name})</color>" : u.Info.name);
        if (u.FromDesign)
            Stat(card, "Design stats", () => $"{ResourceIcons.Tag(StatIcon.Hull)}HP {u.EffectiveHealth} · {ResourceIcons.Tag(StatIcon.Armor)}Armour {u.Armor} · {ResourceIcons.Tag(StatIcon.Attack)}Attack {u.EffectiveAttack} · " +
                $"{ResourceIcons.Tag(StatIcon.Speed)}Speed {u.Speed} · {ResourceIcons.Tag(StatIcon.Shield)}Shields {u.MaxShield} · {ResourceIcons.Tag(StatIcon.Sensors)}Sensors {u.SensorRange}");
        // Dev Mode: where the 3D model came from (UnitModelRenderer.ModelSourceLine — a cached string, no work).
        if (GameMode.DevMode)
            Stat(card, "Dev", () => UnitModelRenderer.ModelSourceLine(u) ?? "Model: (renderer not running)");
        // 2026-12-14 flight model (Dev Mode): what its pilot is flying, and the handling its drives give it.
        if (GameMode.DevMode)
            Stat(card, "Flight", () => (CombatFlight.ManoeuvreOf(u) is string man ? man + " (" + CombatFlight.WhyOf(u) + ")" : "not in a fight") + "\n" + CombatFlight.HandlingLine(u));
        // Ionized by an Ion Cannon (2026-12-09): slower energy weapons and drives, FTL offline (Ionization).
        Stat(card, ResourceIcons.Tag(StatIcon.Ion) + "Systems", () =>
        {
            // Ion debuff and blocks knocked out by damage (ShipDamage, 2026-12-10).
            string ion = Ionization.Ionized(u) ? Ionization.StatusLine(u) : "", hurt = ShipDamage.StatusLine(u);
            if (ion.Length == 0 && hurt.Length == 0) return "<color=#9FB4C8>nominal</color>";
            return ion.Length > 0 && hurt.Length > 0 ? ion + "\n" + hurt : ion + hurt;
        });
        Stat(card, ResourceIcons.Tag(StatIcon.Rank) + "Rank", () => $"<color=#FFD24D>{u.RankName}</color>  <color=#9FB4C8>({u.experience:F0} XP)</color>");

        // REFIT (2026-12-09): upgrade this ship to the newest version of its design, or another design of
        // the same hull class, at one of your shipyards. One button per option; each says why it can't.
        if (u.owner == FactionManager.Player && UnitManager.Instance != null)
        {
            var options = UnitManager.RefitOptions(u);
            if (options.Count > 0)
            {
                Header(p, "REFIT");
                var rc = Card(p);
                var status = UIFactory.WrapText(rc, "", UITheme.SmallSize, UITheme.SubText);
                live.Text(status, () =>
                    UnitManager.Instance != null && UnitManager.Instance.IsRefitting(u) ? "<color=#8FD0FF>On the stocks for a refit — see Build.</color>"
                    : UnitManager.Outdated(u) ? "<color=#FFC251>Out of date: its design or your research has moved on. Refit to upgrade.</color>"
                    : "Rebuild to another design of this hull class at one of your shipyards (the new design's price less half this ship's value; half the build time).");
                foreach (var d in options)
                {
                    var dd = d;
                    var b = UIFactory.Button(rc, "", () => UnitManager.Instance?.QueueRefit(u, dd), 24);
                    live.Button(b, () =>
                    {
                        var um = UnitManager.Instance;
                        if (um == null) return (false, dd.name);
                        UnitManager.RefitPrice(u, dd, out int cm, out int ce);
                        bool ok = um.CanRefit(u, dd, out string why);
                        string label = dd.name == u.designName ? $"{ResourceIcons.Tag(StatIcon.Refit)}Refit to latest {dd.name}" : $"{ResourceIcons.Tag(StatIcon.Refit)}Refit to {dd.name}";
                        return (ok, ok ? $"{label}  ({ResourceIcons.Tag(ResourceKind.Metal)}{cm} {ResourceIcons.Tag(ResourceKind.Energy)}{ce})" : $"{label} — {why}");
                    });
                }
            }
        }
        Stat(card, "Owner", () =>
        {
            string hex = "#" + ColorUtility.ToHtmlStringRGB(FactionManager.OwnerColor(u.owner));
            return $"<color={hex}>{FactionManager.OwnerName(u.owner)}</color>";
        });
        Stat(card, "Control group", () =>
        {
            int g = ControlGroups.GroupOf(u);
            return g > 0 ? $"<color=#5AB4F0>{g}</color>  <color=#9FB4C8>(press {g} to recall)</color>" : "<color=#9FB4C8>none — Ctrl+1..9 to bind</color>";
        });

        // Hull, and the shield in front of it (Shields.cs).
        Header(p, "CONDITION");
        Bar(p, () =>
        {
            float f = u.HealthFraction;
            return (f, $"{ResourceIcons.Tag(StatIcon.Hull)}Hull {u.Health:F0} / {u.EffectiveHealth}", Fleets.ConditionColor(f));
        });
        if (u.MaxShield > 0)
            Bar(p, () =>
            {
                float f = u.ShieldFraction;
                return (f, f <= 0.001f ? ResourceIcons.With(StatIcon.Shield, "Shield DOWN — recharging once out of the fight") : $"{ResourceIcons.Tag(StatIcon.Shield)}Shield {u.Shield:F0} / {u.MaxShield}",
                        Shields.BarColour(f));
            });
        // Repairs (2026-12-14, ShipRepair): "Repairing at drydock — 15%/day, full in 4 days", "Repairs held — under fire".
        var repair = UIFactory.WrapText(p, "", UITheme.SmallSize, UITheme.Text);
        live.Text(repair, () =>
        {
            string line = ShipRepair.StatusLine(u);
            if (line.Length == 0) return "";
            return ShipRepair.IsRepairing(u) ? $"<color=#7FE0C0>{line}</color>" : $"<color=#FFBF4D>{line}</color>";
        });

        // What it's doing right now, with the matching progress bar.
        Header(p, "CURRENT TASK");
        var task = UIFactory.WrapText(p, "", UITheme.SmallSize, UITheme.Text);
        live.Text(task, () => TaskLine(u));
        Bar(p, () =>
        {
            float prog = TaskProgress(u);
            return (prog, prog > 0f ? $"{prog * 100f:F0}%" : "", u.queuePaused ? UITheme.Warn : UITheme.Good);
        });

        // Carried ore samples — easy to forget a scout is holding research you haven't cashed in.
        var samples = UIFactory.WrapText(p, "", UITheme.SmallSize, UITheme.Accent);
        live.Text(samples, () => u.samples != null && u.samples.Count > 0
            ? $"<color=#8FD0FF>Carrying {u.samples.Count} ore sample(s)</color> — take them to a world with a research centre."
            : "");

        // Construction ships: build orbital structures at placed sites (InspectorOrbitalSection, 2026-12-10).
        BuildOrbitalConstruction(p, u);

        // Actions. Each explains itself when it can't be used.
        Header(p, "ACTIONS");

        // Same Focus offered on right-click, here for a ship you already have selected.
        // The explicit focus control (a click on the ship itself never moves the camera — see
        // ShipSelect). Through ShipSelect.Focus, the same identity-follow F uses, so the camera stays on
        // the ship when its token is rebuilt rather than losing it.
        var focusBtn = UIFactory.Button(p, "Focus Camera", () => ShipSelect.Focus(u), 26);
        live.Button(focusBtn, () => UnitVisuals.TransformOf(u) != null
            ? (true, $"Focus on {u.name}  (F)")
            : (false, "Focus — this ship isn't on screen"));

        var surveyBtn = UIFactory.Button(p, "", () =>
        {
            if (u.location != null) UnitManager.Instance?.IssueAction(new List<Unit> { u }, OrderKind.Survey, u.location, false);
        }, 26);
        live.Button(surveyBtn, () =>
        {
            if (!Survey.CanSurvey(u.location, u, out string why)) return (false, $"{ResourceIcons.Tag(StatIcon.Survey)}Survey — {why}");
            return (true, $"{ResourceIcons.Tag(StatIcon.Survey)}Survey {u.location.name}");
        });

        var researchBtn = UIFactory.Button(p, "", () =>
        {
            if (u.location != null) UnitManager.Instance?.IssueAction(new List<Unit> { u }, OrderKind.Research, u.location, false);
        }, 26);
        live.Button(researchBtn, () =>
        {
            // Survey owns the rules and answers in words. A research hull may take an UNMAPPED world:
            // it maps it first and then reads it (UnitManager.BeginAction), and the caption says so.
            if (!Survey.CanDeepSurvey(u.location, u, out string why)) return (false, $"{ResourceIcons.Tag(ResourceKind.Research)}Deep Survey — {why}");
            return (true, u.location.Surveyed
                ? $"{ResourceIcons.Tag(ResourceKind.Research)}Deep Survey {u.location.name}"
                : $"{ResourceIcons.Tag(ResourceKind.Research)}Survey + Deep Survey {u.location.name}");
        });

        var colonizeBtn = UIFactory.Button(p, "", () =>
        {
            if (u.location != null) UnitManager.Instance?.IssueAction(new List<Unit> { u }, OrderKind.Colonize, u.location, false);
        }, 26);
        live.Button(colonizeBtn, () =>
        {
            if (!u.Info.canColonize) return (false, ResourceIcons.With(StatIcon.Colonize, "Found Colony — colony ships only"));
            if (u.location == null) return (false, ResourceIcons.With(StatIcon.Colonize, "Found Colony — travel to a world first"));
            if (!Claim.ColonyShipMayTarget(u.location))
                return (false, ResourceIcons.With(StatIcon.Colonize, u.location.settled ? "Found Colony — already yours" : "Found Colony — a landing is already pending here"));
            if (u.location.habitability < UnitManager.ColonizeMinHabitability)
                return (false, $"{ResourceIcons.Tag(StatIcon.Colonize)}Found Colony — needs {UnitManager.ColonizeMinHabitability:F0}% hab (this: {u.location.habitability:F0}%)");
            return (true, $"{ResourceIcons.Tag(StatIcon.Colonize)}Found Colony on {u.location.name} (consumes ship)");
        });

        if (u.Info.canTerraform)
        {
            var tfBtn = UIFactory.Button(p, "", () =>
            {
                if (u.location != null) UnitManager.Instance?.IssueAction(new List<Unit> { u }, OrderKind.Terraform, u.location, false);
            }, 26);
            live.Button(tfBtn, () =>
            {
                if (u.location == null) return (false, ResourceIcons.With(StatIcon.Terraform, "Terraform — travel to a world first"));
                if (u.location.habitability >= Colony.FoundThreshold) return (false, ResourceIcons.With(StatIcon.Terraform, "Terraform — already habitable"));
                if (!Colony.CanReachLivable(u.location)) return (false, ResourceIcons.With(StatIcon.Terraform, "Terraform — can't be made livable yet"));
                return (true, $"{ResourceIcons.Tag(StatIcon.Terraform)}Terraform {u.location.name}");
            });
        }

        var row = UIFactory.NewUI(p, "Row"); UIFactory.AddLayout(row, 28);
        var h = row.AddComponent<HorizontalLayoutGroup>();
        h.spacing = 6; h.childControlWidth = true; h.childControlHeight = true; h.childForceExpandWidth = true;
        UIFactory.Button(row.transform, ResourceIcons.Tag(StatIcon.Move) + "Send…", () =>
        {
            var fleet = new List<Unit>();
            foreach (var s in UnitSelection.Selected) if (s.location != null || s.inSpace) fleet.Add(s);
            if (fleet.Count == 0 && (u.location != null || u.inSpace)) fleet.Add(u);
            FleetMovementController.Instance?.Arm(fleet);
        }, 26);
        var homeBtn = UIFactory.Button(row.transform, ResourceIcons.With(StatIcon.Home, "Return Home"), () =>
        {
            UnitManager.Instance?.SendUnitsHome(new List<Unit> { u });
        }, 26);
        live.Button(homeBtn, () => (u.location != UnitManager.Instance?.HomePlanet, ResourceIcons.With(StatIcon.Home, "Return Home")));

        // Where it is, so you can jump to the world it's sitting at.
        var locBtn = UIFactory.Button(p, "", () => { if (u.location != null) PlanetUI.Instance?.Show(u.location); }, 24);
        live.Button(locBtn, () => u.location != null
            ? (true, $"{ResourceIcons.Tag(StatIcon.Info)}Inspect {u.location.name} »")
            : (false, u.inSpace ? ResourceIcons.With(StatIcon.Hold, "Holding position in deep space") : ResourceIcons.With(StatIcon.Move, "In transit")));

        // Disposal.
        Header(p, "DISPOSE");
        var row2 = UIFactory.NewUI(p, "Row2"); UIFactory.AddLayout(row2, 28);
        var h2 = row2.AddComponent<HorizontalLayoutGroup>();
        h2.spacing = 6; h2.childControlWidth = true; h2.childControlHeight = true; h2.childForceExpandWidth = true;
        var sd = UIFactory.Button(row2.transform, ResourceIcons.Tag(StatIcon.SelfDestruct) + "Self-Destruct", () => { UnitManager.Instance?.DestroyUnit(u, false); Hide(); }, 26);
        var sdc = sd.colors; sdc.normalColor = new Color(0.4f, 0.15f, 0.15f); sdc.highlightedColor = sdc.normalColor; sdc.selectedColor = sdc.normalColor; sd.colors = sdc;
        var scrapBtn = UIFactory.Button(row2.transform, "", () => { UnitManager.Instance?.DestroyUnit(u, true); Hide(); }, 26);
        live.Button(scrapBtn, () =>
        {
            bool can = UnitManager.Instance != null && UnitManager.Instance.CanScrap(u);
            return (can, can ? ResourceIcons.With(StatIcon.Scrap, "Scrap (recover 20-30%)") : ResourceIcons.With(StatIcon.Scrap, "Scrap — only at a world you hold"));
        });
    }

    static string TaskLine(Unit u)
    {
        string task;
        switch (u.status)
        {
            case UnitStatus.Traveling:
                task = $"Traveling to {(u.travelTarget != null ? u.travelTarget.name : "a point in space")} " +
                       $"({GameCalendar.Duration(Mathf.Max(0f, u.travelDuration - u.travelElapsed))})"; break;
            case UnitStatus.Exploring: task = $"Surveying {(u.location != null ? u.location.name : "?")}"; break;
            case UnitStatus.Colonizing: task = $"Colonizing {(u.location != null ? u.location.name : "?")}"; break;
            case UnitStatus.Researching: task = $"Deep surveying {(u.location != null ? u.location.name : "?")}"; break;
            case UnitStatus.Returning: task = "Returning home"; break;
            default: task = u.location != null ? $"Idle at {u.location.name}" : (u.inSpace ? "Holding position in deep space" : "Idle"); break;
        }
        if (u.queuePaused) task += "  <color=#FFBF4D>(queue paused)</color>";
        return task;
    }

    static float TaskProgress(Unit u)
    {
        switch (u.status)
        {
            case UnitStatus.Traveling: return u.TravelProgress;
            case UnitStatus.Exploring: return Survey.Progress(u.location, false);
            case UnitStatus.Colonizing: return u.location != null ? u.location.claimProgress : 0f;
            case UnitStatus.Researching: return Survey.Progress(u.location, true);
            default: return 0f;
        }
    }

    // ---------------- Ship orders ----------------
    void BuildUnitOrders(Transform p)
    {
        var u = target.unit;

        Header(p, "ORDER QUEUE");
        Note(p, "Ctrl+right-click the map to add an order to the end instead of replacing the queue.");

        var row = UIFactory.NewUI(p, "Row"); UIFactory.AddLayout(row, 28);
        var h = row.AddComponent<HorizontalLayoutGroup>();
        h.spacing = 6; h.childControlWidth = true; h.childControlHeight = true; h.childForceExpandWidth = true;
        var pauseBtn = UIFactory.Button(row.transform, "", () => UnitManager.Instance?.SetPaused(u, !u.queuePaused), 26);
        live.Button(pauseBtn, () => (true, u.queuePaused ? ResourceIcons.With(StatIcon.Play, "Resume Queue") : ResourceIcons.With(StatIcon.Pause, "Pause Queue")));
        UIFactory.Button(row.transform, ResourceIcons.Tag(StatIcon.Stop) + "Stop All", () => { UnitManager.Instance?.StopAll(u); lastSig = null; }, 26);

        int count = u.orders != null ? u.orders.Count : 0;
        if (count == 0) { Note(p, "No orders queued. The ship is following its class default."); return; }

        for (int i = 0; i < count; i++)
        {
            int idx = i;
            var o = u.orders[i];
            var card = Card(p);
            var t = UIFactory.WrapText(card, "", UITheme.SmallSize, UITheme.Text);
            live.Text(t, () =>
            {
                string tag = idx == 0 ? "<color=#4DFF6E>» now</color>" : $"<color=#9FB4C8>{idx}.</color>";
                return $"{tag}  {ResourceIcons.OrderTag(o.kind)}{o.Describe()}";
            });
            UIFactory.Button(card, "Remove", () => { UnitManager.Instance?.RemoveOrder(u, idx); lastSig = null; }, 22);
        }
    }

    // ---------------- Ship stats ----------------
    void BuildUnitStats(Transform p)
    {
        var u = target.unit;
        var info = u.Info;

        Header(p, "COMBAT & MOVEMENT");
        var card = Card(p);
        Stat(card, ResourceIcons.Tag(StatIcon.Hull) + "Health", () => u.EffectiveHealth.ToString());
        Stat(card, ResourceIcons.Tag(StatIcon.Shield) + "Shield", () => u.MaxShield > 0
            ? $"{u.MaxShield}  <color=#9FB4C8>(regen {Shields.RegenPerSecond * 100f:F0}%/day after {Shields.RegenDelay:F0} quiet days)</color>"
            : "<color=#9FB4C8>none</color>");
        Stat(card, ResourceIcons.Tag(StatIcon.Armor) + "Armor", () => u.Armor.ToString());
        Stat(card, ResourceIcons.Tag(StatIcon.Attack) + "Attack", () => u.EffectiveAttack.ToString());
        // + the owner's propulsion research (tech-tree-v2 §2.9): it quickens every trip, not the rating.
        Stat(card, ResourceIcons.Tag(StatIcon.Speed) + "Speed", () =>
        {
            float rm = TechHooks.SublightMult(u.owner);
            return rm > 1.0001f ? $"{u.Speed}  <color=#9FB4C8>(+{(rm - 1f) * 100f:F0}% travel from research)</color>" : u.Speed.ToString();
        });
        Stat(card, ResourceIcons.Tag(ResourceKind.Research) + "Research", () => u.EffectiveResearch.ToString());
        Stat(card, ResourceIcons.Tag(StatIcon.Reach) + "Range", () =>
        {
            float er = UnitManager.Instance != null ? UnitManager.Instance.EffectiveRange(u) : info.range;
            return (info.range <= 0 || er >= float.MaxValue) ? "unlimited" : $"{er:F0}  <color=#9FB4C8>(base {info.range})</color>";
        });
        // 2026-12-10 FTL progression: can it jump between stars, and what unlocks it (FtlRules).
        Stat(card, ResourceIcons.Tag(StatIcon.Reach) + "FTL", () => FtlRules.StatusLine(u));

        Header(p, "SERVICE RECORD");
        var rec = Card(p);
        Stat(rec, ResourceIcons.Tag(StatIcon.Rank) + "Rank", () => $"<color=#FFD24D>{u.RankName}</color>");
        Stat(rec, "Experience", () => $"{u.experience:F0} XP");
        Stat(rec, "Worlds visited", () => u.worldsExplored.ToString());
        Stat(rec, ResourceIcons.Tag(StatIcon.Time) + "Time in service", () => $"{GameCalendar.Duration(u.serviceTime)}");

        Header(p, "CLASS");
        var cls = Card(p);
        Stat(cls, "Build cost", () => $"{ResourceIcons.Tag(ResourceKind.Metal)}{ColonyManager.DiscCost(info.costMetal)} {ResourceIcons.Tag(ResourceKind.Energy)}{ColonyManager.DiscCost(info.costEnergy)}");
        Stat(cls, "Build power", () => $"{info.buildPower}");
        Stat(cls, ResourceIcons.Tag(StatIcon.Time) + "Build time", () => $"{GameMode.BuildTimeText(info.buildTime * TechEffects.BuildTimeMult * RaceMilitary.Player.buildTime)}");
        Note(cls, info.description);
    }

    // ---------------- Station / worker effects ----------------
    void BuildUnitEffects(Transform p)
    {
        var u = target.unit;
        var info = u.Info;

        Header(p, "ROLE");
        var card = Card(p);
        Stat(card, "Kind", () => info.isStation ? $"Station · {info.stationRole}" : "Civilian worker");
        Stat(card, "Status", () =>
        {
            bool deployed = u.status != UnitStatus.Traveling && (u.location != null || u.inSpace);
            string where = u.location != null ? $"at {u.location.name}" : (u.inSpace ? "in deep space" : "in transit");
            return deployed ? $"<color=#4DFF6E>deployed & working</color> ({where})"
                            : "<color=#FFBF4D>not yet deployed — send it into position</color>";
        });
        StructurePlacementStats(card, u);   // where a placed structure stands (InspectorOrbitalSection)

        Header(p, "PASSIVE EFFECTS");
        var fx = Card(p);
        var parts = new List<string>();
        if (info.researchAura > 0f) parts.Add($"+{info.researchAura:0.#} research per second");
        if (info.supplyBonus > 0f) parts.Add($"{ResourceIcons.Tag(ResourceKind.Metal)}{ResourceIcons.Tag(ResourceKind.Energy)}+{info.supplyBonus * ShipBays.CargoFactor(u):0.##} per second (supply)");
        // A designed Construction Ship (2026-12-09): its bays' crews work on the world it is docked at.
        var bayStats = ShipBays.StatsOf(u);
        if (bayStats != null && bayStats.labor > 0f) parts.Add($"{ResourceIcons.Tag(ResourceKind.Labor)}+{bayStats.labor:0.#} Labor to the world it is docked at");
        if (info.mineBonus > 0f) parts.Add($"{ResourceIcons.Tag(ResourceKind.Metal)}+{info.mineBonus:0.#} per second from mining");
        if (info.terraformAura > 0f) parts.Add($"+{info.terraformAura:0.#}× terraform speed at the world it orbits");
        if (info.relayBoost > 0f) parts.Add($"+{info.relayBoost * 100f:0}% fleet travel range & speed while active");
        if (info.deepSpace) parts.Add("Runs on starlight — can be deployed anywhere, no world needed");
        if (parts.Count == 0) Note(fx, "This hull has no passive effects.");
        else foreach (var s in parts) UIFactory.WrapText(fx, $"<color=#8FE9C0>• {s}</color>", UITheme.SmallSize, UITheme.Good);

        Note(p, "Effects only apply while the station is DEPLOYED — parked at a world (or in open space, for deep-space stations) and not travelling.");
    }

    // ---------------- Fleet ----------------
    void CollectFleetTabs()
    {
        tabs.Add(new InspectorTab("Ships", BuildFleetShips));
        tabs.Add(new InspectorTab("Orders", BuildFleetOrders));
    }

    void BuildFleetShips(Transform p)
    {
        Header(p, "SELECTED SHIPS");
        var summary = UIFactory.WrapText(p, "", UITheme.SmallSize, UITheme.Text);
        live.Text(summary, () =>
        {
            var sel = UnitSelection.Selected;
            int slowest = int.MaxValue;
            float range = float.MaxValue;
            foreach (var u in sel)
            {
                slowest = Mathf.Min(slowest, Mathf.Max(1, u.Speed));
                if (UnitManager.Instance != null) range = Mathf.Min(range, UnitManager.Instance.EffectiveRange(u));
            }
            string r = range >= float.MaxValue ? "unlimited" : $"{range:F0}";
            return $"{sel.Count} ships · fleet speed <b>{(slowest == int.MaxValue ? 0 : slowest)}</b> (its slowest ship) · fleet range <b>{r}</b> (its shortest-ranged ship)";
        });

        // Bind this whole selection to a control group without touching the keyboard.
        Header(p, "CONTROL GROUP");
        var row = UIFactory.NewUI(p, "Groups"); UIFactory.AddLayout(row, 24);
        var h = row.AddComponent<HorizontalLayoutGroup>();
        h.spacing = 3; h.childControlWidth = true; h.childControlHeight = true; h.childForceExpandWidth = true;
        for (int g = 1; g <= ControlGroups.Count; g++)
        {
            int captured = g;
            UIFactory.Button(row.transform, g.ToString(), () =>
            {
                ControlGroups.Assign(captured, UnitSelection.Selected);
                lastSig = null;
            }, 22);
        }
        Note(p, "Click a number to bind this selection to that group (same as Ctrl+N). Press the number any time to reselect it and jump the camera there.");

        Header(p, "ROSTER");
        foreach (var u in new List<Unit>(UnitSelection.Selected)) UnitRow(p, u);
    }

    void BuildFleetOrders(Transform p)
    {
        Header(p, "ORDERS FOR THE WHOLE FLEET");
        Note(p, "These apply to every selected ship at once. The fleet travels at its slowest ship's speed and is limited by its shortest-ranged one.");

        UIFactory.Button(p, "Send…", () =>
        {
            var fleet = new List<Unit>();
            foreach (var u in UnitSelection.Selected) if (u.location != null || u.inSpace) fleet.Add(u);
            FleetMovementController.Instance?.Arm(fleet);
        }, 28);

        UIFactory.Button(p, "Return Home", () =>
        {
            UnitManager.Instance?.SendUnitsHome(new List<Unit>(UnitSelection.Selected));
        }, 28);

        UIFactory.Button(p, "Pause All Queues", () =>
        {
            foreach (var u in UnitSelection.Selected) UnitManager.Instance?.SetPaused(u, true);
        }, 28);

        UIFactory.Button(p, "Resume All Queues", () =>
        {
            foreach (var u in UnitSelection.Selected) UnitManager.Instance?.SetPaused(u, false);
        }, 28);

        UIFactory.Button(p, "Stop All", () =>
        {
            foreach (var u in new List<Unit>(UnitSelection.Selected)) UnitManager.Instance?.StopAll(u);
        }, 28);

        Header(p, "WHAT EACH SHIP IS DOING");
        foreach (var u in new List<Unit>(UnitSelection.Selected))
        {
            var cap = u;
            var card = Card(p);
            var shipRow = UIFactory.NewUI(card, "ShipRow");
            var srh = shipRow.AddComponent<HorizontalLayoutGroup>();
            srh.spacing = 6; srh.childAlignment = TextAnchor.MiddleLeft;
            srh.childControlWidth = true; srh.childControlHeight = true;
            srh.childForceExpandWidth = false; srh.childForceExpandHeight = false;
            ShipThumbnails.Icon(shipRow.transform, cap, 26f);
            ShipStatusIcons.Chip(shipRow.transform, cap, 16f);   // 2026-12-10: its status icon
            var t = UIFactory.WrapText(shipRow.transform, "", UITheme.SmallSize, UITheme.Text);
            t.GetComponent<LayoutElement>().preferredWidth = 1f;
            live.Text(t, () => $"<b>{cap.name}</b>  <size=10><color=#9FB4C8>{TaskLine(cap)}</color></size>");
        }
    }
}
