using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

// The Inspector's tabs for a PLANET or MOON: everything known about a world, paged.
//
//   Overview   — the at-a-glance card, plus Map / Focus / Terraform actions
//   Climate    — the world as a place: starlight, temperature, day length, tilt, air, gravity
//   Ores       — what is in the ground and whether you have researched it
//   Society    — cities (drill in), population, and WHY the population feels how it does
//   Production — the facilities (drill into the shipyard or research centre) and the build queue
//   Orbit      — moons, stations and ships associated with this world (all selectable)
//   Terraform  — the fault list and the ceiling, with a link to the full console
public partial class InspectorWindow
{
    void CollectBodyTabs()
    {
        // ============================================================================================
        // WHAT A WORLD WILL TELL YOU, AND WHEN
        //
        // Three gates, in the order the player crosses them:
        //
        //   nothing        — a black sphere with a name and an orbit. Overview only, and most of that
        //                    reads Unknown. Every other tab is greyed: they exist, they are about this
        //                    world, and none of them has anything true to say yet.
        //   in the system  — a ship crossed the detection threshold. The world has a TYPE and a face,
        //                    and Orbit opens: what is in orbit around it is a thing you can see from
        //                    across a solar system.
        //   survey level 1 — the ground is mapped. Climate and Terraform open, because both are about
        //                    the surface and neither has an answer before there is one.
        //
        // GREYED, not hidden. A tab that vanishes teaches nothing and makes the window change shape as
        // the player explores; a greyed one shows the road and names the missing step when clicked.
        // ============================================================================================
        tabs.Add(new InspectorTab("Overview", BuildBodyOverview));

        tabs.Add(new InspectorTab("Climate", BuildBodyClimate, null,
            () => target.body != null && target.body.Surveyed,
            () => "Survey this world first — its climate is read off the surface map."));

        // Hidden while ores are switched off (OreGenerator.Enabled) — it could only ever be empty.
        tabs.Add(new InspectorTab("Ores", BuildBodyOres, () => OreGenerator.Enabled && target.body != null && target.body.Surveyed));
        // SOCIETY NEEDS A SOCIETY. Visible on any world you hold — it is plainly about that world — but
        // dead until somebody lives there. Owning a bare rock used to open a tab that reported a
        // population of nobody and then explained, at length and with a factor breakdown, how satisfied
        // that nobody was. A satisfaction score for an empty world is not a small cosmetic wrong: it is
        // the panel asserting a colony exists, on the one screen the player uses to check whether one
        // does.
        tabs.Add(new InspectorTab("Society", BuildBodySociety,
            () => target.body != null && target.body.owner == FactionManager.Player,
            () => target.body != null && target.body.settled,
            () => "Nobody lives here yet — this world is claimed, not settled. Land a colony ship to found one."));
        tabs.Add(new InspectorTab("Production", BuildBodyProduction, () => target.body != null && target.body.owner == FactionManager.Player));

        tabs.Add(new InspectorTab("Orbit", BuildBodyObjects, null,
            () => target.body != null && SystemPresence.Revealed(target.body),
            () => "Send a ship into this system — you cannot see what is in orbit from outside it."));

        tabs.Add(new InspectorTab("Terraform", BuildBodyTerraform,
            () => target.body != null && target.body.type != CelestialBodyType.GasGiant,
            () => target.body != null && target.body.Surveyed,
            () => "Survey this world first — there is nothing to plan against until its surface is mapped."));
    }

    // ---------------- Overview ----------------
    void BuildBodyOverview(Transform p)
    {
        var b = target.body;

        // The globe sits BESIDE the readout, not above it: type, owner, status and habitability on the
        // left, the world itself on the right, at just the size needed to see the whole sphere.
        //
        // It was a full-width 210px band above the card, which spent most of its area on letterbox —
        // the render target is square and the Inspector is not — and pushed the numbers you actually
        // read down the panel. Sized to the sphere and set alongside them, both halves earn their space.
        //
        // It shares PlanetGlobeWindow's single render stage rather than building its own camera, sphere,
        // light and RenderTexture. Both viewers always want the same subject — the selected body — so a
        // second stage would be a second copy of the same picture at twice the cost.
        const float GlobeSize = 156f;

        var topRow = UIFactory.NewUI(p, "OverviewRow");
        UIFactory.AddLayout(topRow, GlobeSize, GlobeSize);
        var rh = topRow.AddComponent<HorizontalLayoutGroup>();
        rh.spacing = 8; rh.childControlWidth = true; rh.childControlHeight = true;
        // childForceExpandWidth OFF: with it on, Unity treats every child as flexible and the globe's
        // own flexibleWidth = 0 is overridden — the holder stretches past its fixed size and the
        // AspectRatioFitter letterboxes the sides, which is the exact waste this layout removes.
        rh.childForceExpandWidth = false; rh.childForceExpandHeight = true;

        // Only the four IDENTITY stats sit beside the globe. The rest (surface, moons, ships, points of
        // interest) go in their own card below, because eight stat rows — two of which wrap — will not
        // fit in 156px and a HorizontalLayoutGroup answers that by crushing them.
        var card = Card(topRow.transform);
        var globe = EmbeddedGlobe.Build(topRow.transform, b, GlobeSize, GlobeSize);

        // WORLD MODIFIERS, across the top of the sphere: a "?" after a level-1 survey, the real icon after
        // a level-2. Inside the globe's own box so they read as facts about THIS world, framed in a colour
        // that stands off the black backing.
        if (globe != null)
        {
            var badges = WorldModifierBadges.Attach(globe.transform, b, 22f);
            var brt = badges.GetComponent<RectTransform>();
            brt.anchorMin = new Vector2(0f, 1f); brt.anchorMax = new Vector2(0f, 1f);
            brt.pivot = new Vector2(0f, 1f);
            brt.anchoredPosition = new Vector2(4f, -4f);
        }

        // ---- WHAT YOU MAY KNOW, AND WHEN ----
        //
        // Three gates, and each row sits behind the one that actually earns it (see SystemPresence and
        // Survey). A world nobody has been near is a black sphere with a name and an orbit, and every
        // other line says so rather than quietly showing a number the player has not paid for.
        //
        //   in the system   — TYPE. You can see a frozen world is frozen from across a solar system.
        //   survey level 1  — habitability, the surface map.
        //   survey level 2  — the index overlays (elsewhere; this panel only reports the level).
        //
        // Atmospheres sits with type: it is the same kind of observation, made with the same telescope.
        bool seen = SystemPresence.Revealed(b);

        // TYPE is the one thing a telescope gives you. That a world is frozen, or an ocean, or a gas
        // giant is legible from across a solar system the moment there is something in it to look with.
        Stat(card, "Type", () => seen ? TerraformDiagnosis.Pretty(b) : "<color=#7E8B9C>Unknown</color>");
        if (seen) WorldExplanationPanel.TooltipOnLastRow(card, b);

        // EVERYTHING ELSE IS A MEASUREMENT, and a measurement needs a ship on station. Air pressure, who
        // holds the ground, whether anyone is living on it — none of these are readable from a
        // silhouette, and showing them the moment a scout crosses the system boundary would make the
        // level-1 survey a formality rather than the thing that buys the world's numbers.
        // MASS just before the air (2026-10-09): the number players reach for most, and the one that
        // decides grid size, gravity and how much air a world can hold. Visible on sight, like Type —
        // a world's size is a telescope observation.
        Stat(card, "Mass", () => seen
            ? $"{MassRules.Format(b.mass)} <size=10><color=#9FB4C8>Earths</color></size>"
            : "<color=#7E8B9C>Unknown</color>");
        Stat(card, "Atmospheres", () => b.Surveyed
            ? $"{b.atmospheres:0.#} <size=10><color=#9FB4C8>({AtmosphereRules.Describe(b)})</color></size>"
            : "<color=#7E8B9C>Not surveyed</color>");
        Stat(card, "Owner", () =>
        {
            if (!b.Surveyed) return "<color=#7E8B9C>Not surveyed</color>";
            string hex = "#" + ColorUtility.ToHtmlStringRGB(FactionManager.OwnerColor(b.owner));
            return $"<color={hex}>{FactionManager.OwnerLabel(b.owner)}</color>";
        });

        // ABOVE Status, because it is the thing that decides how much of the rest of this panel is
        // real — and because a player looking for "why can't I see the ore map" should hit this line
        // before they hit anything that could be mistaken for an answer.
        Stat(card, "Survey", () => seen
            ? Survey.LevelLabel(b)
            : "<color=#7E8B9C>Not surveyed</color>");
        // Claimed and settled are different things (see Claim.cs) and the difference is most of the
        // mid-game, so it's stated rather than left to be inferred from whether a city happens to exist.
        Stat(card, "Status", () =>
        {
            if (!b.Surveyed) return "<color=#7E8B9C>Not surveyed</color>";
            var st = Claim.StageOf(b);
            string hex = "#" + ColorUtility.ToHtmlStringRGB(Claim.StageColor(st));
            string note = st == WorldStage.Claimed
                ? (b.habitability >= Colony.FoundThreshold ? " — liveable, send a colony ship" : " — nobody can live here yet")
                : "";
            return $"<color={hex}>{Claim.StageLabel(st)}</color>{note}";
        });
        // Habitability is a LEVEL-1 fact: it is what finishing the surface map tells you, so it stays
        // hidden until that is done rather than being readable off a world nobody has landed on.
        Stat(card, "Habitability", () =>
        {
            if (!b.Surveyed) return "<color=#7E8B9C>Not surveyed</color>";
            string hex = Habitability.ScoreColorHex(b.habitability);
            return $"<color={hex}><b>{b.habitability:F0}%</b> ({Habitability.Label(b.habitability, b.isHabitable)})</color>" +
                   $" <color=#9FB4C8>for {SpeciesManager.Current.name}</color>";
        });

        if (!b.Surveyed)
        {
            var warn = Card(p, new Color(0.16f, 0.13f, 0.06f, 0.9f));
            UIFactory.WrapText(warn, "<b><color=#FFBF4D>Unexplored world</color></b>", UITheme.SmallSize, UITheme.Warn);
            Note(warn, "Known: name, type, owner, orbit and host star. Send a ship to survey it and its habitability, resources, ores and points of interest are revealed.");

            // ONLY WHILE THERE IS SOMETHING TO REPORT. A permanent "Survey 0%" on every unvisited world
            // in the galaxy reads as a stalled job rather than as one nobody has started: it draws the
            // eye to a bar that will never move on its own. It appears when a ship is actually working
            // or when some progress already stands, which is when a progress bar means anything.
            if (Survey.InProgress(b) || b.explorationProgress > 0f)
                Bar(warn, () => (b.explorationProgress, $"Survey {b.explorationProgress * 100f:F0}%", UITheme.Accent));
        }
        else
        {
            // Its own card BELOW the globe row, not squeezed in beside it — see the note there.
            var detail = Card(p);
            Stat(detail, "Surface", () => $"{MapMetrics.SurfW(b)}×{MapMetrics.SurfH(b)} cells");
            Stat(detail, "Moons", () => b.moons != null ? b.moons.Count.ToString() : "0");
            Stat(detail, "Ships here", () => b.units != null ? b.units.Count.ToString() : "0");
            Stat(detail, "Points of interest", () => b.pointsOfInterest != null ? b.pointsOfInterest.Count.ToString() : "0");
        }

        // WHY IT IS LIKE THIS — a basic description on sight, more with each survey level. Behind the same
        // fog gate as Type: a world nobody can see has nothing to explain.
        if (seen)
        {
            var why = Card(p);
            Header(why, WorldExplanationPanel.Title);
            WorldExplanationPanel.Build(why, () => b, Live);
        }

        // 2026-12-08 core systems: what the world is made of (base + layers), its world-scale resources
        // and hit points, and — on a world with cities — each city's storage and road network.
        if (seen)
        {
            var prof = Card(p);
            Header(prof, "Planet type");
            var pt = UIFactory.WrapText(prof, "", UITheme.SmallSize, UITheme.Text);
            live.Text(pt, () => PlanetProfile.Readout(b));

            var res = Card(p);
            Header(res, "World resources and integrity");
            var rt = UIFactory.WrapText(res, "", UITheme.SmallSize, UITheme.Text);
            live.Text(rt, () => PlanetHealth.Readout(b));
        }
        if (b.owner == FactionManager.Player && b.settled && TradeRoutes.Unlocked)
        {
            // INTERSTELLAR TRADE ROUTES (2026-12-09): this world's routes, and buttons to open new ones.
            var tr = Card(p);
            Header(tr, "Trade routes");
            var tt = UIFactory.WrapText(tr, "", UITheme.SmallSize, UITheme.Text);
            live.Text(tt, () =>
            {
                var sbt = new System.Text.StringBuilder();
                int n = 0;
                foreach (var r in TradeRoutes.All)
                {
                    var o = r.Other(b);
                    if (o == null) continue;
                    n++;
                    sbt.Append($"To <b>{o.name}</b>\n");
                }
                if (n == 0) sbt.Append("<color=#9FB4C8>No routes from this world.</color>\n");
                sbt.Append($"<color=#9FB4C8>{TradeRoutes.All.Count}/{TradeRoutes.Capacity} routes in use. Each route: +5% output here " +
                           $"(max +15%) and extra Labor here equal to {CityLogistics.SharePercent * 100f:0}% of the partner's (visiting crews). " +
                           $"Opening one costs {TradeRoutes.OpenMetal} metal and {TradeRoutes.OpenEnergy} energy.</color>");
                return sbt.ToString();
            });
            foreach (var r in TradeRoutes.All)
            {
                var rr = r;
                var o = r.Other(b);
                if (o == null) continue;
                UIFactory.Button(tr, $"Close route to {o.name}", () => TradeRoutes.Close(rr), 22);
            }
            int offered = 0;
            if (SystemContext.Galaxy != null)
                foreach (var w in SystemContext.AllBodies())
                {
                    if (w == null || w == b || w.owner != FactionManager.Player || !w.settled || TradeRoutes.Linked(b, w)) continue;
                    if (++offered > 6) break;
                    var ww = w;
                    var ob = UIFactory.Button(tr, "", () => TradeRoutes.Open(b, ww), 22);
                    live.Button(ob, () => (TradeRoutes.CanOpen(b, ww, out _),
                        TradeRoutes.CanOpen(b, ww, out string why2) ? $"Open route to {ww.name}" : $"Route to {ww.name} — {why2}"));
                }
        }
        if (b.owner == FactionManager.Player && b.settled)
        {
            var cities = Card(p);
            Header(cities, "Cities, storage and roads");
            var ct = UIFactory.WrapText(cities, "", UITheme.SmallSize, UITheme.Text);
            live.Text(ct, () => CityLogistics.Readout(b) + $"\n<color=#9FB4C8>City limits (power reach) {CapitalRange.HardRange(b)} tiles" +
                (DesignBalance.Current.softBand > 0 ? $" (+{DesignBalance.Current.softBand} at reduced output)" : "") +
                $"; power costs up to +{DesignBalance.Current.transmissionLossMax * CapitalRange.LossScale(b) * 100f:0}% more near the edge.</color>");
        }

        // SURVEY STATUS, both levels — the same line and numbers as the Planet View's Survey card
        // (SurveyProgressUI.StatusLine): which level, who is working it, the ETA, or what to send next.
        {
            var sc = Card(p);
            var st = UIFactory.WrapText(sc, "", UITheme.SmallSize, UITheme.SubText);
            live.Text(st, () => SurveyProgressUI.StatusLine(b));
            // The deep bar only while there is something to report (same reasoning as the level-1 bar above).
            if (b.Surveyed && (Survey.ResearchInProgress(b) || (b.deepProgress > 0f && b.deepProgress < 1f)))
                Bar(sc, () => (b.deepProgress, $"Deep Survey {b.deepProgress * 100f:F0}%", UITheme.Good));

            // DEV: survey fully now, through the real completion path (UnitManager.DevCompleteSurvey).
            if (GameMode.DevMode)
            {
                var dev = UIFactory.Button(sc, "Dev: survey fully now  (Ctrl+Shift+U)", () =>
                {
                    if (GameMode.DevMode) UnitManager.Instance?.DevCompleteSurvey(b);
                }, 22);
                live.Button(dev, () => (GameMode.DevMode && (b.explorationProgress < 1f || b.deepProgress < 1f),
                    b.explorationProgress >= 1f && b.deepProgress >= 1f ? "Dev: already fully surveyed" : "Dev: survey fully now  (Ctrl+Shift+U)"));
            }
        }

        // Colonization progress by someone else.
        if (b.claimProgress > 0f && b.owner != FactionManager.Player)
            Bar(p, () => (b.claimProgress, $"Being colonized — {b.claimProgress * 100f:F0}%", UITheme.Warn));

        BuildClaimSection(p, b);

        // Actions.
        Header(p, "ACTIONS");
        // Named for what it is rather than `row`. This method is long and builds several cards, and a
        // bare `row` is exactly the name the next block added here will also want — which is how it
        // collided (CS0128) once already.
        var actionRow = UIFactory.NewUI(p, "Actions"); UIFactory.AddLayout(actionRow, 28);
        var h = actionRow.AddComponent<HorizontalLayoutGroup>();
        h.spacing = 6; h.childControlWidth = true; h.childControlHeight = true; h.childForceExpandWidth = true;

        // ONE map. The Planet View is the world: info, sites, the build grid, and the survey overlays,
        // all on the same terrain at the same zoom.
        //
        // There used to be a second "Map" button here opening a separate detailed-surface window, which
        // drew the same terrain again purely to hang point-of-interest markers on it. Two maps of one
        // world is two things to keep in step and one of them is always slightly wrong — the sites are a
        // TAB now, not a window. It opens unsurveyed too: there's nothing to hide about a world's name
        // and orbit, and the tabs that need a survey say so themselves.
        // ---- THE MAP UNLOCKS WHEN A SHIP STARTS WORK, NOT WHEN IT FINISHES ----
        //
        // The blacked-out grid filling in cell by cell is the thing worth watching, so locking the window
        // until the survey completes would hide the mechanic behind its own completion. Before a ship
        // arrives there is genuinely nothing to show — not even the grid's shape, which is itself a fact
        // about a world nobody has been to.
        //
        // Greyed rather than absent, and it says WHY: a control that vanishes teaches nothing, and one
        // that is dead without explanation is worse than either.
        var surfaceBtn = UIFactory.Button(actionRow.transform, "Surface View",
            () => PlanetViewWindow.Instance?.ShowFor(b), 26);
        if (!Survey.MapUnlocked(b))
        {
            surfaceBtn.interactable = false;
            var lbl = surfaceBtn.GetComponentInChildren<TMP_Text>();
            if (lbl != null) lbl.color = UITheme.SubText;
            UIFactory.Tooltip(surfaceBtn.gameObject, SystemPresence.Revealed(b)
                ? "Send a ship to survey this world — the surface map opens as soon as one starts."
                : "Nothing is known about this world. Send a ship to its system.");
        }

        UIFactory.Button(actionRow.transform, "Focus Camera", () =>
        {
            if (b.visualObject != null)
                CameraController.Instance?.FocusAndZoom(b.visualObject.transform, b.surfaceSize, true);
        }, 26);
    }

    // The two-stage road to owning a world: CLAIM it, make it liveable, SETTLE it.
    //
    // Both condition lists are always shown for a world that isn't settled, with the failing ones marked,
    // because the interesting question is never "can I?" — it's "what's stopping me?". A greyed-out
    // button that doesn't say why is a dead end.
    void BuildClaimSection(Transform p, CelestialBody b)
    {
        if (b == null || Claim.IsSettled(b)) return;
        if (b.owner != null && b.owner != FactionManager.Player) return;   // somebody else's problem

        if (!Claim.IsMine(b))
        {
            Header(p, "CLAIM THIS WORLD");
            var card = Card(p);
            Note(card, "A claim is a flag, not a colony. Habitability doesn't matter — claiming a dead " +
                       "rock is the normal case. It's what keeps the world yours while you spend the " +
                       "next hour terraforming it.");
            ConditionList(card, () => Claim.ClaimConditions(b));

            var btn = UIFactory.Button(p, "Claim", () => { if (Claim.DoClaim(b)) lastSig = null; }, 26);
            live.Button(btn, () => Claim.CanClaim(b, out string why)
                ? (true, $"Claim {b.name}  ({Claim.BeaconMetal(b)}m {Claim.BeaconEnergy(b)}e)")
                : (false, $"Claim — {why}"));
        }
        else
        {
            Header(p, "SETTLE THIS WORLD");
            var card = Card(p);
            Note(card, "Claimed. Nobody lives here yet — a world has to be liveable before anyone can, " +
                       "and until it's settled you can't build anything on its surface.");
            ConditionList(card, () => Claim.SettleConditions(b));

            var btn = UIFactory.Button(p, "Settle", () =>
            {
                // Settling is the colony ship's job — it lands and becomes the world's first capitol.
                // This just aims it, so there's one code path that founds a colony rather than two that
                // have to agree.
                var ship = FirstColonyShip(b);
                if (ship != null)
                    UnitManager.Instance?.IssueAction(new List<Unit> { ship }, OrderKind.Colonize, b, false);
            }, 26);
            live.Button(btn, () => Claim.CanSettle(b, out string why)
                ? (true, $"Settle {b.name} — land the colony ship")
                : (false, $"Settle — {why}"));
        }
    }

    static Unit FirstColonyShip(CelestialBody b)
    {
        if (b?.units == null) return null;
        foreach (var u in b.units)
            if (u != null && u.owner == FactionManager.Player && u.Info.canColonize) return u;
        return null;
    }

    /// A live tick-list. Re-read every refresh, so it updates as a ship arrives or terraforming lands.
    void ConditionList(Transform parent, System.Func<List<ColonyObjective>> src)
    {
        var t = UIFactory.WrapText(parent, "", UITheme.SmallSize, UITheme.Text);
        live.Text(t, () =>
        {
            var sb = new System.Text.StringBuilder();
            foreach (var c in src())
            {
                string hex = ColorUtility.ToHtmlStringRGB(c.done ? UITheme.Good : UITheme.Bad);
                sb.AppendLine($"<color=#{hex}>{(c.done ? "+" : "×")}</color> {c.label}  <color=#9FB4C8>{c.detail}</color>");
            }
            return sb.ToString().TrimEnd();
        });
    }

    // ---------------- Climate ----------------
    // The world as a PLACE to stand: what the sky looks like, how long a day is, what the air is.
    void BuildBodyClimate(Transform p)
    {
        var b = target.body;
        var s = SpeciesManager.Current;

        Header(p, "THE WORLD");
        var card = Card(p);
        UIFactory.WrapText(card, ClimateProse(b, s), UITheme.SmallSize, UITheme.Text);

        Header(p, "STARLIGHT & ORBIT");
        var orbit = Card(p);
        Stat(orbit, "Distance from star", () => $"{b.distanceFromStar:F1} units");
        Stat(orbit, "Orbital radius", () => $"{b.orbitRadius:F1}");
        Stat(orbit, "Year", () => GameCalendar.Duration(OrbitalMechanics.PeriodSeconds(b.orbitSpeed)));
        Stat(orbit, "Eccentricity", () => $"{b.eccentricity:F2}");
        Stat(orbit, "Axial tilt", () => $"{b.inclination:F0}°" + (Mathf.Abs(b.inclination) > 28f ? "  <color=#FFBF4D>(severe seasons)</color>" : ""));
        // The DAY, in days, plus which way round it turns and whether that is enough to run a dynamo.
        // Degrees per second is the stored unit and was never a figure a player could reason about; a
        // rotation period in the same days the rest of the game now counts in is (see GameCalendar).
        Stat(orbit, "Day length", () =>
        {
            string s = RotationRules.Describe(b);
            if (Mathf.Abs(b.spinSpeed) < RotationRules.MagneticFieldSpin)
                return s + "  <color=#FFBF4D>(too slow for a magnetic field)</color>";
            return s;
        });

        // The star it orbits, since that's what decides the whole climate.
        if (b.hostStar != null)
        {
            Header(p, "HOST STAR");
            var star = Card(p);
            Stat(star, "Temperature", () => $"{b.hostStar.temperatureK:F0} K");
            Stat(star, "Luminosity", () => $"{b.hostStar.luminosity:F2}×");
            Stat(star, "Habitable zone", () =>
                Habitability.GetZone(b.hostStar, s, out float inner, out float outer)
                    ? $"{inner:F1} – {outer:F1} for {s.name}" + (b.distanceFromStar >= inner && b.distanceFromStar <= outer
                        ? "  <color=#4DFF6E>(this world is inside it)</color>"
                        : "  <color=#FFBF4D>(this world is outside it)</color>")
                    : "none — this star has no habitable band");
        }

        Header(p, "HOW YOUR SPECIES SEES IT");
        var spec = Card(p);
        Note(spec, $"{s.name}: {s.habitat}");
        // Their LUNGS, next to their habitat — the two together are what makes a world livable or not,
        // and the atmosphere half was invisible until now.
        Note(spec, $"<color=#9FB4C8>{s.AtmosphereLine()}. This world has <b>{b.atmospheres:0.#}</b>.</color>");
        Stat(spec, "Affinity for this world type", () =>
        {
            float a = s.Affinity(b.type);
            string hex = Habitability.ScoreColorHex(a * 100f);
            return $"<color={hex}>{a * 100f:F0}%</color>" +
                   (a < Habitability.HabitableAffinity ? "  <color=#FFBF4D>— the wrong kind of world for them</color>" : "");
        });
        Note(spec, $"They would rather be on a {TerraformDiagnosis.Pretty(s.BestType())}. " +
                   (s.PrefersDry ? "They need it dry." : "They need liquid water."));
    }

    // A readable paragraph rather than a stat dump — what it would actually be like to stand here.
    static string ClimateProse(CelestialBody b, Species s)
    {
        var parts = new List<string>();

        switch (b.type)
        {
            case CelestialBodyType.OceanPlanet: parts.Add("A world of open ocean, broken only by island chains and storm fronts."); break;
            case CelestialBodyType.IcePlanet: parts.Add("A frozen world. Its water is all here — locked in glaciers kilometres deep."); break;
            case CelestialBodyType.VolcanicPlanet: parts.Add("A furnace world of magma fields and ash skies, lit from below as much as above."); break;
            case CelestialBodyType.BarrenPlanet: parts.Add("A dead rock. No air, no water, no magnetic field — just dust and hard radiation."); break;
            case CelestialBodyType.RockyPlanet: parts.Add("A rocky world with real ground underfoot and weather worth the name."); break;
            case CelestialBodyType.GasGiant: parts.Add("A gas giant: banded storms the size of continents, and no surface to stand on at all."); break;
            case CelestialBodyType.Moon: parts.Add("A moon, locked to its primary."); break;
            default: parts.Add("A small body."); break;
        }

        if (b.hostStar != null && Habitability.GetZone(b.hostStar, s, out float inner, out float outer))
        {
            if (b.distanceFromStar < inner) parts.Add($"It sits closer to its star than {s.name} can comfortably bear — too much light, too much heat.");
            else if (b.distanceFromStar > outer) parts.Add($"It orbits out beyond the light {s.name} needs; the sun here is a bright star and little more.");
            else parts.Add($"It sits squarely in the band {s.name} can live in.");
        }

        // Describe the water actually on the surface (its Water Level), not the disconnected Water resource
        // number, and call out frozen water as frozen rather than absent.
        float surfaceWater = PlanetTerrainGenerator.WaterLevelFromSeaLevel(b.terrainParams.SeaLevelOrNeutral);
        if (surfaceWater < 0.15f) parts.Add("There is essentially no water on the surface.");
        else if (!BiosphereRules.HasLiquidWaterClimate(b)) parts.Add("Its water is all here — but frozen solid.");
        else if (surfaceWater > 0.6f) parts.Add("Water is abundant — arguably too abundant.");
        else parts.Add("There is some liquid water.");

        if (b.surfaceSize <= 4) parts.Add("It is small enough that gravity is a suggestion and any atmosphere drifts away.");
        else if (b.surfaceSize >= 14) parts.Add("It is massive, and holds a deep, heavy atmosphere.");

        return string.Join(" ", parts);
    }

    // ---------------- Ores ----------------
    void BuildBodyOres(Transform p)
    {
        var b = target.body;
        var ores = OreGenerator.OresOnBody(b);

        Header(p, "MINERAL SURVEY");
        if (ores.Count == 0) { Note(p, "No ore deposits were found on this world."); return; }

        Note(p, $"{ores.Count} ore type(s) present. Surveying DISCOVERS an ore; researching it in the Codex is what unlocks its uses.");

        foreach (var ore in ores)
        {
            var info = OreDatabase.Get(ore);
            bool known = ResearchManager.IsDiscovered(ore);
            bool done = ResearchManager.IsResearched(ore);

            var card = Card(p);
            var title = UIFactory.WrapText(card, "", UITheme.BodySize,
                known ? new Color(info.color.r, info.color.g, info.color.b) : UITheme.SubText);
            var captured = ore;
            live.Text(title, () =>
            {
                bool k = ResearchManager.IsDiscovered(captured);
                bool r = ResearchManager.IsResearched(captured);
                string state = r ? "<color=#4DFF6E>researched</color>"
                             : k ? "<color=#FFBF4D>discovered — not yet researched</color>"
                                 : "<color=#9FB4C8>undiscovered</color>";
                return $"<b>{(k ? info.displayName : "??? — unidentified")}</b>  <size=10>Tier {info.tier} · {info.baseValue}cr · {state}</size>";
            });

            if (!known) { Note(card, "Click its deposits on the surface map, or survey this world, to identify it."); continue; }
            Note(card, info.description);
            if (done)
            {
                UIFactory.WrapText(card, $"<color=#8FD0FF>Uses:</color> {info.uses}", UITheme.SmallSize, UITheme.Text);
                UIFactory.WrapText(card, $"<color=#FFBF4D>Refining:</color> {info.refining}", UITheme.SmallSize, UITheme.Text);
            }
            else
            {
                var btn = UIFactory.Button(card, "", () => ResearchManager.Research(captured), 24);
                live.Button(btn, () =>
                {
                    bool can = ResearchManager.CanResearch(captured);
                    return (can, can ? $"Research {info.displayName} ({info.researchCost} pts)"
                                     : $"Research — need {info.researchCost} pts (have {ResearchManager.ResearchPoints})");
                });
            }
        }
    }

    // ---------------- Society ----------------
    void BuildBodySociety(Transform p)
    {
        var b = target.body;

        Header(p, "POPULATION");
        var card = Card(p);
        Stat(card, "People", () => $"{Population.Format(b.population)} <color=#9FB4C8>of {Population.Format(Colony.PopTarget(b))} capacity</color>");
        Stat(card, "Cities", () => b.cities.ToString());
        Bar(p, () =>
        {
            int t = Colony.PopTarget(b);
            float f = t > 0 ? b.population / (float)t : 0f;
            // Colour by pressure, not by fill: green while there's room, amber when it's tight, red once
            // the world is over its ceiling. The bar is the fastest read on the page and it should say
            // "this is a problem" without being counted.
            var c = f >= 1f ? UITheme.Bad : f > 0.9f ? UITheme.Warn : UITheme.Accent;
            return (f, $"Population {b.population}/{t}", c);
        });

        // ---- The three ceilings ----
        // Shown SEPARATELY, because "capacity" is a min() of three very different problems and the
        // number alone doesn't tell you which one you have. Land wants terraforming, housing wants
        // building, food wants farms — and the answer is whichever of these is smallest.
        Stat(card, "Land supports", () => Population.Format(Carrying.LandCap(b)));
        Stat(card, "Housing for", () => Population.Format(Carrying.HousingCap(b)));
        Stat(card, "Food", () => Carrying.FoodLine(b));

        // Satisfaction, with the full reasoning shown rather than a bare number — an unhappy colony
        // should always tell you exactly what it is unhappy about.
        Header(p, "SATISFACTION");
        Bar(p, () =>
        {
            float s = Satisfaction.For(b);
            return (s / 100f, $"{ResourceIcons.Tag(StatIcon.Satisfaction)}{Satisfaction.Label(s)} — {s:F0}%", Satisfaction.Color(s));
        });

        var breakdown = Card(p);
        var bt = UIFactory.WrapText(breakdown, "", UITheme.SmallSize, UITheme.Text);
        live.Text(bt, () =>
        {
            var sb = new System.Text.StringBuilder();
            foreach (var f in Satisfaction.Breakdown(b))
            {
                string hex = ColorUtility.ToHtmlStringRGB(f.delta >= 0f ? UITheme.Good : UITheme.Bad);
                sb.AppendLine($"<color=#{hex}>{(f.delta >= 0f ? "+" : "")}{f.delta:F0}</color>  <b>{f.label}</b>  <color=#9FB4C8>{f.detail}</color>");
            }
            // Satisfaction's real teeth: it multiplies the birth rate, and can zero it.
            float mult = Satisfaction.GrowthMultiplier(b);
            string stall = Population.StallReason(b, InfrastructureGrowth(b));
            sb.AppendLine(stall != null
                ? $"\n<color=#FF6659>Not growing — {stall}.</color>"
                : $"\n<color=#9FB4C8>Birth rate ×{mult:0.00} from satisfaction · " +
                  $"{Population.Format(Mathf.RoundToInt(Population.BirthRate(b, InfrastructureGrowth(b)) * 60f))} per minute" +
                  $"{Population.Forecast(b, InfrastructureGrowth(b))}</color>");
            return sb.ToString();
        });

        // The cities themselves, drillable.
        Header(p, "CITIES");
        if (b.buildings.Contains((int)BuildingType.City))
            DrillRow(p, $"{b.name} City", InspectorTarget.CityOf(b),
                () => $"{ResourceIcons.Tag(ResourceKind.Population)}pop {b.population} · {ResourceIcons.Tag(StatIcon.Satisfaction)}{Satisfaction.Label(Satisfaction.For(b))}");
        else
            Note(p, "No city here yet. A colony ship founds one, or an owned world can establish one from the Production tab.");

        // Claim objectives.
        Header(p, "OBJECTIVES TO FULLY ESTABLISH");
        var obj = Card(p);
        var ot = UIFactory.WrapText(obj, "", UITheme.SmallSize, UITheme.Text);
        live.Text(ot, () =>
        {
            var sb = new System.Text.StringBuilder();
            foreach (var o in Colony.Objectives(b))
                sb.AppendLine($"{(o.done ? "<color=#4DFF6E>[x]</color>" : "<color=#FF7A6E>[ ]</color>")} {o.label}  <color=#9FB4C8>({o.detail})</color>");
            sb.Append(Colony.IsFullyEstablished(b) ? "\n<color=#4DFF6E>FULLY ESTABLISHED</color>" : $"\nDevelopment: {Colony.ClaimProgress(b) * 100f:F0}%");
            return sb.ToString();
        });
    }

    // The colony's total capacity to raise people: every building's popGrowthPerSec, scaled by how well
    // each was sited. Mirrors what ColonyManager feeds to Population.BirthRate, so the readout and the
    // simulation can't disagree.
    static float InfrastructureGrowth(CelestialBody b)
    {
        float g = 0f;
        foreach (int id in b.buildings) g += BuildingDatabase.Get((BuildingType)id).popGrowthPerSec;
        g += SurfaceBuildManager.PopGrowthPerSec(b);
        return g;
    }

    // ---------------- Production ----------------
    void BuildBodyProduction(Transform p)
    {
        var b = target.body;
        var mgr = ColonyManager.Instance;

        // The two facilities that are subjects in their own right.
        Header(p, "FACILITIES");
        if (b.shipyardLevel >= 1)
            DrillRow(p, "Shipyard", InspectorTarget.ShipyardOf(b),
                () => $"Level {b.shipyardLevel}/{Colony.MaxShipyardLevel} · {BuildPower.ForBody(b)} build power");
        if (b.researchCenterLevel >= 1)
            DrillRow(p, "Research Centre", InspectorTarget.LabOf(b),
                () => $"Level {b.researchCenterLevel}/{Colony.MaxResearchCenterLevel} · {ResearchCapacity.ForBody(b)} capacity");

        // Everything else that's built here, as plain structures.
        foreach (int id in b.buildings)
        {
            var bt = (BuildingType)id;
            if (bt == BuildingType.Shipyard || bt == BuildingType.ResearchCenter || bt == BuildingType.City) continue;
            var info = BuildingDatabase.Get(bt);
            DrillRow(p, info.name, InspectorTarget.StructureOf(b, bt), () => "operating");
        }

        // ---- Everything on the SURFACE ----
        // The map and this tab are one colony. Structures placed on the surface grid used to be
        // invisible here, which made the two systems feel like different games — and worse, they had no
        // effect on the society readout next door. They're the same infrastructure; they belong here.
        var surface = SurfaceBuildManager.On(b);
        if (surface.Count > 0)
        {
            Header(p, "ON THE SURFACE");
            foreach (var sp in new List<PlacedBuilding>(surface))
            {
                var cap = sp;
                var card = Card(p);
                var t = UIFactory.WrapText(card, "", UITheme.SmallSize, UITheme.Text);
                live.Text(t, () =>
                {
                    var info = cap.Info;
                    string hex = ColorUtility.ToHtmlStringRGB(info.color);
                    string eff = info.index == SurfaceIndexKind.None
                        ? "<color=#9FB4C8>full output</color>"
                        : $"<color=#{ColorUtility.ToHtmlStringRGB(SurfaceBuildManager.EfficiencyColor(cap.efficiency))}>" +
                          $"{cap.efficiency * 100f:F0}% sited</color>";
                    return $"<color=#{hex}>•</color> <b>{info.name}</b> <size=10><color=#9FB4C8>Lv{cap.level} · ({cap.x},{cap.y})</color> · {eff}</size>";
                });
            }
        }

        UIFactory.Button(p, "Open Surface View (build on the surface) »", () => PlanetViewWindow.Instance?.ShowFor(b), 26);

        if (ColonyFacilities.TotalStructures(b) == 0 && b.shipyardLevel < 1 && b.researchCenterLevel < 1)
            Note(p, "Nothing built here yet.");

        // ---- What this colony can actually DO ----
        // Reads both systems (ColonyFacilities), which is exactly what Satisfaction next door reads —
        // so a surface farm visibly feeds the people rather than being decoration.
        Header(p, "CAPABILITY");
        var capCard = Card(p);
        var ct = UIFactory.WrapText(capCard, "", UITheme.SmallSize, UITheme.Text);
        live.Text(ct, () =>
        {
            int food = ColonyFacilities.FoodSources(b);
            int power = ColonyFacilities.PowerSources(b);
            int res = ColonyFacilities.ResearchSources(b);
            int ind = ColonyFacilities.IndustrySources(b);
            int hou = ColonyFacilities.HousingSources(b);
            string F(int n, string good, string bad) =>
                n > 0 ? $"<color=#4DFF6E>{good}</color>" : $"<color=#FF7A6E>{bad}</color>";
            return $"{F(food, $"{food} food source(s)", "no food")}  ·  {F(power, $"{power} generator(s)", "no power")}\n" +
                   $"{F(res, $"{res} research tier(s)", "no research")}  ·  {F(ind, $"{ind} industry tier(s)", "no industry")}  ·  " +
                   $"{F(hou, $"{hou} housing", "no housing")}\n" +
                   $"<size=10><color=#9FB4C8>Counts colony facilities AND surface structures together — both feed the Society tab.</color></size>";
        });

        // The construction queue — one project at a time per world, cancellable for a refund.
        Header(p, "CONSTRUCTION");
        if (mgr != null)
        {
            var queue = mgr.QueueFor(b);
            if (queue.Count == 0) Note(p, "Nothing under construction.");
            foreach (var c in queue)
            {
                var cap = c;
                var card = Card(p);
                var lbl = UIFactory.Text(card, "", UITheme.SmallSize, UITheme.Text, TextAlignmentOptions.Left);
                UIFactory.AddLayout(lbl.gameObject, 15);
                live.Text(lbl, () =>
                {
                    string nm = string.IsNullOrEmpty(cap.Label) ? BuildingDatabase.Get(cap.type).name : cap.Label;
                    bool active = mgr.ConstructionFor(b) == cap;
                    return active ? $"<b>{nm}</b> — {cap.Progress * 100f:F0}%" : $"<b>{nm}</b> — <color=#9FB4C8>queued</color>";
                });
                Bar(card, () => (cap.Progress, "", UITheme.Good));
                UIFactory.Button(card, "Cancel (refund)", () => { mgr.CancelConstruction(cap); lastSig = null; }, 22);
            }
        }

        // What can still be built here.
        Header(p, "BUILD");
        if (mgr != null && b.owner == FactionManager.Player && !b.buildings.Contains((int)BuildingType.City))
        {
            var cityBtn = UIFactory.Button(p, "", () => { if (mgr.StartEstablishCity(b)) lastSig = null; }, 26);
            live.Button(cityBtn, () =>
            {
                bool can = mgr.CanEstablishCity(b, out string why);
                return (can, can ? $"Establish City ({ColonyManager.CityMetal}m {ColonyManager.CityEnergy}e, {GameMode.BuildTimeText(ColonyManager.CityBuildTime)})"
                                 : $"Establish City — {why}");
            });
        }

        // THE ABSTRACT BUILD CARDS ARE GONE.
        //
        // This used to list one card per BuildingType — Farm, Mine, Power Plant, Research Centre,
        // Shipyard — each with a Build button that spent metal, ran a timer, and then added a WORD to a
        // list. Nothing appeared anywhere on the world. You could not see the mine, point at it, choose
        // its ground, damage it or tear it down; the whole of it was the line of text it printed.
        //
        // Every one of them has a real structure on the surface grid now, drawn where you want it and
        // scaled by how much you drew. So the cards are replaced by the one control that still means
        // anything: the way through to the map they are actually built on. (The "Open Surface View"
        // button above this is that control — this is the sentence explaining why there is nothing else.)
        Note(p, "Everything else is built on the SURFACE — a mine on a seam, a farm on green ground, a " +
                "shipyard where there is room for one. Open the Surface View above and draw them on the map.");
    }

    // ---------------- Objects ----------------
    // Everything associated with this world: its moons, and every ship or station here — all selectable.
    void BuildBodyObjects(Transform p)
    {
        var b = target.body;

        Header(p, "MOONS");
        if (b.moons == null || b.moons.Count == 0) Note(p, "This world has no moons.");
        else
            foreach (var m in b.moons)
            {
                var captured = m;
                var card = Card(p);
                var t = UIFactory.WrapText(card, "", UITheme.SmallSize, UITheme.Text);
                live.Text(t, () => $"<b>{captured.name}</b>  <size=10><color=#9FB4C8>{TerraformDiagnosis.Pretty(captured)} · " +
                                   $"hab {captured.habitability:F0}% · {(captured.units != null ? captured.units.Count : 0)} ship(s)</color></size>");
                UIFactory.Button(card, "Inspect »", () => { PlanetUI.Instance?.Show(captured); }, 22);
            }

        // Every ship in this world's orbit — docked here or at one of its moons, or holding inside its
        // orbital field — yours first, then any rival the fog lets you see. One list, built by ShipRoster,
        // shared with the Planet View's Orbit tab (2026-10-11).
        //
        // Clicking a row selects the ship (which re-targets this window to it) — it does not move the
        // camera; F does (ShipSelect). The planet is pushed onto the breadcrumb so Back returns here
        // instead of the trail being wiped.
        ShipRosterUI.OrbitSections(p, b, live, Header, Note, u =>
        {
            var back = target;
            ShipSelect.SelectRow(u);
            if (target.kind == InspectorKind.Unit && back.kind == InspectorKind.Body && !trail.Contains(back))
            {
                trail.Add(back);
                lastSig = null;
            }
        });

        // Ships on their way here are "associated" with this world too, and it's genuinely useful to
        // know what is inbound before you decide what to do.
        var inbound = new List<Unit>();
        if (UnitManager.Instance != null)
            foreach (var u in UnitManager.Instance.Units)
                // Only what the player can see coming — a fogged rival is not announced here.
                if (u.status == UnitStatus.Traveling && u.travelTarget == b && VisibilityService.ShownToPlayer(u)) inbound.Add(u);
        if (inbound.Count > 0)
        {
            Header(p, "INBOUND");
            foreach (var u in inbound)
            {
                var cap = u;
                var card = Card(p);
                var t = UIFactory.WrapText(card, "", UITheme.SmallSize, UITheme.SubText);
                live.Text(t, () => $"<b>{cap.name}</b> — arriving in {GameCalendar.Duration(Mathf.Max(0f, cap.travelDuration - cap.travelElapsed))}");
                UIFactory.Button(card, "Select »", () => { UnitSelection.SelectOnly(cap); }, 22);
            }
        }
    }

    // A selectable ship row. Selecting re-targets the Inspector to that ship via UnitSelection.
    void UnitRow(Transform p, Unit u)
    {
        var cap = u;
        var card = Card(p);
        var row = UIFactory.NewUI(card, "Row"); UIFactory.AddLayout(row, 22);
        var h = row.AddComponent<HorizontalLayoutGroup>();
        h.spacing = 6; h.childControlWidth = true; h.childControlHeight = true;
        h.childForceExpandWidth = false; h.childAlignment = TextAnchor.MiddleLeft;

        var icon = UIFactory.NewUI(row.transform, "Icon");
        var img = icon.AddComponent<Image>();
        img.sprite = UnitIconRenderer.Sprite(u.type);
        img.preserveAspect = true; img.raycastTarget = false;
        var ile = icon.AddComponent<LayoutElement>();
        ile.preferredWidth = 18; ile.minWidth = 18; ile.preferredHeight = 18; ile.flexibleWidth = 0;

        var t = UIFactory.Text(row.transform, "", UITheme.SmallSize, UITheme.Text, TextAlignmentOptions.Left);
        var tle = t.gameObject.AddComponent<LayoutElement>(); tle.flexibleWidth = 1;
        live.Text(t, () =>
        {
            int g = ControlGroups.GroupOf(cap);
            string badge = g > 0 ? $"<color=#5AB4F0>[{g}]</color> " : "";
            return $"{badge}<b>{cap.name}</b>  <size=10><color=#9FB4C8>{cap.Info.name} · {cap.RankName} · {cap.status}</color></size>";
        });

        UIFactory.Button(card, "Select »", () => { UnitSelection.SelectOnly(cap); }, 22);
    }

    // ---------------- Terraform ----------------
    void BuildBodyTerraform(Transform p)
    {
        var b = target.body;
        var s = SpeciesManager.Current;

        Header(p, "HABITABILITY CEILING");
        var card = Card(p);
        var t = UIFactory.WrapText(card, "", UITheme.SmallSize, UITheme.Text);
        live.Text(t, () =>
        {
            float now = b.habitability, ceiling = Colony.TerraformCeiling(b);
            float reach = TerraformProjects.ReachableCeiling(b, s), pot = TerraformProjects.PotentialCeiling(b, s);
            return $"Now <color={Habitability.ScoreColorHex(now)}><b>{now:F0}%</b></color>  ->  " +
                   $"ceiling today <color={Habitability.ScoreColorHex(ceiling)}><b>{ceiling:F0}%</b></color>  ->  " +
                   $"with researched projects <color={Habitability.ScoreColorHex(reach)}><b>{reach:F0}%</b></color>  ->  " +
                   $"with all known science <color={Habitability.ScoreColorHex(pot)}><b>{pot:F0}%</b></color>\n" +
                   $"<color=#9FB4C8>Colonizable at {Colony.FoundThreshold:F0}%.</color>";
        });

        Bar(p, () =>
        {
            float now = b.habitability;
            return (now / 100f, $"{now:F0}% habitable", Habitability.ScoreColor(now));
        });

        // The live grind toggle (terraformers raising habitability toward the ceiling).
        var mgr = ColonyManager.Instance;
        if (mgr != null)
        {
            var tf = UIFactory.Button(p, "", () => { mgr.ToggleTerraform(b); lastSig = null; }, 26);
            live.Button(tf, () =>
            {
                if (b.habitability >= Colony.FoundThreshold && !b.terraforming) return (false, "Already habitable");
                if (!Colony.CanReachLivable(b) && !b.terraforming) return (false, $"Can't be made livable for {s.name} — run projects below first");
                return (true, b.terraforming ? "Stop terraforming" : "Start terraforming (consumes water, energy, metal)");
            });
        }

        Header(p, "SURVEY — WHAT IS WRONG WITH THIS WORLD");
        var issues = TerraformDiagnosis.Analyze(b, s);
        if (issues.Count == 0) UIFactory.WrapText(p, $"<color=#4DFF6E>Nothing — this world already suits {s.name}.</color>", UITheme.SmallSize, UITheme.Good);
        foreach (var i in issues)
        {
            var ic = Card(p, new Color(0.14f, 0.10f, 0.10f, 0.85f));
            string hex = ColorUtility.ToHtmlStringRGB(Color.Lerp(UITheme.Warn, UITheme.Bad, i.severity));
            UIFactory.WrapText(ic, $"<b><color=#{hex}>{TerraformDiagnosis.Describe(i.problem)}</color></b>  <size=10><color=#9FB4C8>severity {i.severity * 100f:F0}%</color></size>",
                UITheme.SmallSize, UITheme.Text);
            Note(ic, i.detail);
        }

        Header(p, "PROJECTS");
        Note(p, "Projects raise this world's ceiling permanently. The full console has costs, durations and progress.");
        UIFactory.Button(p, "Open Terraforming Console »", () => TerraformWindow.Instance?.ShowFor(b), 26);
    }
}
