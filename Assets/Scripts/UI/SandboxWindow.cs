using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

// ============================================================================================
// SANDBOX / CREATIVE MODE (2026-12-08 outline §10) — Dev Mode only
//
// Opened from the Ship Designer's Sandbox button (Dev Mode) or Ctrl+Shift+B — and, since 2026-12-14, by the
// main menu's Sandbox button once its new galaxy is generated (StartMenu). WORLDS and SHIPS (below) come
// first since 2026-12-18; then four sections:
//   BALANCE  — live sliders over DesignBalance: city limits, transmission loss and soft band, storage, sharing, roads,
//              fleet logistics, planet HP, sensors, debris; a hull's size range and interior space;
//              a role's bonuses. Save writes persistentDataPath/design-balance.json (read on every start),
//              Reset deletes it. Edits apply immediately to everything that reads DesignBalance.
//   PLACE    — on the selected world: add an anomaly, drop a debris field, hand it to a rival empire
//              (FactionAI.Settle), bombard it / strike it with a planetcracker (to test planet HP); add a
//              whole new star system to the galaxy; spawn a test battle.
//   DESIGNS  — save the designer's current designs as every hull's DEFAULT (ShipDesignLibrary).
//   TEST     — reveal every hidden tech, toggle the fog tint, and each rival's research state (AI).
// Closes itself when Dev Mode goes off, like the Objects window.
//
// 2026-12-18 (decisions: Sandbox Mode). The main menu's Sandbox now starts in ONE empty star system
// (GameManager.GenerateSandbox, SandboxMode: everything unlocked). So:
//   WORLDS   — "Add a planet" works on the selected world's system, or with nothing selected on the system
//              nearest where the camera looks (an empty system has nothing to select); "Add a star system"
//              comes generated (with worlds) or empty (just its star).
//   SHIPS    — two teams: Friendly (yours) and Hostile (SandboxMode.Hostile, the first faction at war with
//              you). Pick a hull and spawn 1 or 5, or one of every hull, for the chosen team; friendly ships
//              park just behind the camera's focus and hostile just ahead, so they fight. Outside Sandbox
//              Mode the friendly team offers only hulls your research has unlocked (DevBattle).
// ============================================================================================
public class SandboxWindow : MonoBehaviour
{
    public static SandboxWindow Instance;

    GameObject root;
    RectTransform list;
    TMP_Text aiText, statusText;
    int hullIndex, roleIndex;
    int spawnIndex;        // SHIPS: the hull to spawn (index into SpawnableHulls)
    bool hostileTeam;      // SHIPS: spawn for the hostile team instead of yours

    public static void Create(Transform parent)
    {
        if (Instance != null) return;
        var go = new GameObject("SandboxWindow");
        go.transform.SetParent(parent, false);
        Instance = go.AddComponent<SandboxWindow>();
        Instance.Build(parent);
    }

    void Build(Transform parent)
    {
        var content = UIFactory.Window(parent, "Sandbox", new Vector2(560, 700), out root, out _);
        root.GetComponent<RectTransform>().anchoredPosition = new Vector2(300, 0);
        UIFactory.ScrollView(content, out list);
        GameMode.OnChanged += OnModeChanged;
        root.SetActive(false);
    }

    void OnDestroy() { GameMode.OnChanged -= OnModeChanged; }
    void OnModeChanged() { if (!GameMode.DevMode && root != null) root.SetActive(false); }

    public void Toggle()
    {
        if (!GameMode.DevMode)
        {
            NotificationManager.Instance?.Push("Sandbox", "The sandbox is part of Dev Mode — switch Dev Mode on first.", null, NotifKind.Info);
            return;
        }
        bool show = !root.activeSelf;
        root.SetActive(show);
        if (show) { root.GetComponent<RectTransform>().SetAsLastSibling(); Rebuild(); }
    }

    /// Show the window (no toggle) — the main menu's Sandbox start opens it once the galaxy exists
    /// (2026-12-14). Dev Mode must already be on, as for Toggle.
    public void Open()
    {
        if (root == null || !GameMode.DevMode) return;
        if (!root.activeSelf) Toggle();
        else root.GetComponent<RectTransform>().SetAsLastSibling();
    }

    void Update()
    {
        if (Input.GetKey(KeyCode.LeftControl) && Input.GetKey(KeyCode.LeftShift) && Input.GetKeyDown(KeyCode.B) && !UIFactory.IsTypingInField())
            Toggle();
        if (root != null && root.activeSelf && aiText != null && Time.frameCount % 30 == 0) aiText.text = AiReadout();
    }

    void Status(string s, bool good = true)
    {
        if (statusText == null) return;
        statusText.text = s; statusText.color = good ? UITheme.Good : UITheme.Warn;
    }

    void Rebuild()
    {
        for (int i = list.childCount - 1; i >= 0; i--) Destroy(list.GetChild(i).gameObject);
        var d = DesignBalance.Current;
        statusText = UIFactory.WrapText(list, "", UITheme.SmallSize, UITheme.Good);
        if (SandboxMode.On)
            UIFactory.WrapText(list, "<b>Sandbox Mode</b>: every technology of your species is researched and every hull unlocked.", UITheme.SmallSize, UITheme.Accent);

        // SPECIES (2026-12-18, decisions-2026-12-18b answer 2): only your own species' tech, buildings and ship
        // parts are available, so testing another race means BEING it. SandboxMode.SwitchSpecies swaps them all.
        var species = SpeciesDatabase.All;
        if (species.Count > 0)
        {
            int cur = SpeciesManager.CurrentIndex;
            var curSp = SpeciesManager.Current;
            Stepper($"Species: {(curSp != null ? curSp.name : "?")}",
                () => SwitchSpecies((cur + species.Count - 1) % species.Count),
                () => SwitchSpecies((cur + 1) % species.Count));
        }

        // First, because they are what a Sandbox start needs (2026-12-18).
        Section("WORLDS (selected world's system, else the one in view)");
        Row(("Add a planet to this system", () => { var sys = TargetSystem(); if (sys == null) Status("No system in view.", false); else AddPlanet(sys); }));
        Row(("Add a star system", () => AddSystem(false)),
            ("Add an empty star system", () => AddSystem(true)));
        ShipRows();

        Section("BALANCE");
        Int("Power Infrastructure reach (tiles)", d.capitalRange, 2, 20, v => d.capitalRange = v);
        Int("Power Infrastructure cap (tiles)", d.capitalRangeCap, 2, 30, v => d.capitalRangeCap = v);
        // 2026-12-14: the soft band is gone; building outside the limits is allowed at a falling output.
        Float("Outside Power Infra.: 1st tile penalty", d.outsideFirstTilePenalty, 0f, 1f, v => d.outsideFirstTilePenalty = v, "F2");
        Float("Outside Power Infra.: penalty growth", d.outsidePenaltyGrowth, 0f, 0.5f, v => d.outsidePenaltyGrowth = v, "F2");
        Int("Outside Power Infra.: 0% from (tiles, 0 = curve)", d.outsideZeroTiles, 0, 12, v => d.outsideZeroTiles = v);
        Int("Founded Town Power Infrastructure (tiles)", d.townRange, 1, 10, v => d.townRange = v);
        Float("Transmission loss starts at (of radius)", d.transmissionLossStart, 0f, 0.95f, v => d.transmissionLossStart = v, "F2");
        Float("Transmission loss at the edge", d.transmissionLossMax, 0f, 2f, v => d.transmissionLossMax = v, "F2");
        Float("Loss cut per Power Transmission tech", d.transmissionLossCutPerTech, 0f, 0.5f, v => d.transmissionLossCutPerTech = v, "F2");
        Int("Town -> City Center pop (units)", d.townUpgradePop, 1, 400, v => d.townUpgradePop = v);
        Int("Power Node reach (tiles)", d.powerNodeRange, 1, 10, v => d.powerNodeRange = v);
        Int("Power Node link distance (tiles)", d.nodeLinkReach, 1, 12, v => d.nodeLinkReach = v);
        Int("Logistics Hub bonus (tiles each)", d.logisticsRangePerHub, 0, 3, v => d.logisticsRangePerHub = v);
        Int("Logistics Hub bonus cap (tiles)", d.logisticsMaxBonus, 0, 10, v => d.logisticsMaxBonus = v);
        Float("Capital minimum storage", d.capitalMinStorage, 1000f, 20000f, v => d.capitalMinStorage = v, "F0");
        Float("Storage Facility storage", d.storageFacilityStorage, 100f, 5000f, v => d.storageFacilityStorage = v, "F0");
        Float("Road-connected share", d.shareBase, 0f, 0.5f, v => d.shareBase = v, "F2");
        Float("Road build speed bonus", d.roadBuildSpeed, 0f, 1f, v => d.roadBuildSpeed = v, "F2");
        // 2026-12-14 auto-roads: pace and reserve (AutoRoads).
        Float("Auto-roads tiles per world per day", d.autoRoadTilesPerDay, 0f, 10f, v => d.autoRoadTilesPerDay = v, "F1");
        Float("Auto-roads metal reserve", d.autoRoadReserveMetal, 0f, 2000f, v => d.autoRoadReserveMetal = v, "F0");
        Float("Specialisation bonus per city", d.specialisationPerCity, 0f, 0.2f, v => d.specialisationPerCity = v, "F2");
        Int("Support ships per flagship (base)", d.supportCapacityBase, 0, 20, v => d.supportCapacityBase = v);
        Int("Designer interior tiles per Fleet Logistics", d.componentLimitPerTech, 0, 20, v => d.componentLimitPerTech = v);
        Float("Planet HP per Earth mass", d.hpPerMass, 1000f, 50000f, v => d.hpPerMass = v, "F0");
        Float("Severe-loss threshold", d.severeLossThreshold, 0.05f, 0.6f, v => d.severeLossThreshold = v, "F2");
        Float("Planet HP regen per day", d.hpRegenPerDay, 0f, 0.1f, v => d.hpRegenPerDay = v, "F3");
        Float("Debris study days", d.debrisStudyDays, 5f, 200f, v => d.debrisStudyDays = v, "F0");
        // Control Rooms and the Ion Cannon (2026-12-09)
        Int("Control per Control Room", d.controlPerRoom, 1, 12, v => d.controlPerRoom = v);
        Float("Over-control penalty per point", d.controlPenaltyPerPoint, 0f, 0.3f, v => d.controlPenaltyPerPoint = v, "F2");
        Float("Ionized duration (days)", d.ionDurationDays, 0.5f, 20f, v => d.ionDurationDays = v, "F1");
        Float("Ion fire-rate loss per stack", d.ionFireRatePerStack, 0f, 0.3f, v => d.ionFireRatePerStack = v, "F2");
        Float("Ion speed loss per stack", d.ionSpeedPerStack, 0f, 0.3f, v => d.ionSpeedPerStack = v, "F2");
        // Soft zoom resistance (2026-12-14): wheel notches a zoom boundary absorbs before crossing (0 = off).
        Float("Zoom resistance at boundaries (notches)", d.zoomResistance, 0f, 6f, v => d.zoomResistance = v, "F1");

        // ---- one hull ----
        var hulls = d.hulls;
        hullIndex = Mathf.Clamp(hullIndex, 0, hulls.Count - 1);
        var h = hulls[hullIndex];
        Stepper($"Hull: {h.name}", () => { hullIndex = (hullIndex + hulls.Count - 1) % hulls.Count; roleIndex = 0; Rebuild(); },
                                   () => { hullIndex = (hullIndex + 1) % hulls.Count; roleIndex = 0; Rebuild(); });
        // The three stay consistent: min <= size <= max whichever one moves.
        Int("  size", h.size, 1, 80, v => { h.size = v; h.minSize = Mathf.Min(h.minSize, v); h.maxSize = Mathf.Max(h.maxSize, v); });
        Int("  min size", h.minSize, 1, 80, v => { h.minSize = v; h.maxSize = Mathf.Max(h.maxSize, v); h.size = Mathf.Clamp(h.size, h.minSize, h.maxSize); });
        Int("  max size", h.maxSize, 1, 80, v => { h.maxSize = v; h.minSize = Mathf.Min(h.minSize, v); h.size = Mathf.Clamp(h.size, h.minSize, h.maxSize); });
        Int("  interior space (tiles)", DesignBalance.InteriorOf(h), 4, 400, v => h.interior = v);
        Float("  base speed", h.baseSpeed, 1f, 20f, v => h.baseSpeed = v);
        Float("  base evasion", h.baseEvasion, 0f, 0.6f, v => h.baseEvasion = v, "F2");

        // ---- one role of that hull ----
        var roles = new List<RoleBalance>(DesignBalance.RolesFor(h.id));
        if (roles.Count > 0)
        {
            roleIndex = Mathf.Clamp(roleIndex, 0, roles.Count - 1);
            var r = roles[roleIndex];
            Stepper($"Role: {r.name}", () => { roleIndex = (roleIndex + roles.Count - 1) % roles.Count; Rebuild(); },
                                       () => { roleIndex = (roleIndex + 1) % roles.Count; Rebuild(); });
            Float("  damage", r.damage, -0.3f, 0.5f, v => r.damage = v, "F2");
            Float("  accuracy", r.accuracy, -0.3f, 0.5f, v => r.accuracy = v, "F2");
            Float("  evasion", r.evasion, -0.3f, 0.5f, v => r.evasion = v, "F2");
            Float("  speed", r.speed, -0.3f, 0.5f, v => r.speed = v, "F2");
            Float("  hull", r.hp, -0.3f, 0.5f, v => r.hp = v, "F2");
            Float("  armour", r.armor, -0.3f, 0.5f, v => r.armor = v, "F2");
            Float("  shields", r.shields, -0.3f, 0.5f, v => r.shields = v, "F2");
            Float("  point defense", r.pointDefense, -0.3f, 0.5f, v => r.pointDefense = v, "F2");
            Float("  range", r.range, -0.3f, 0.5f, v => r.range = v, "F2");
        }

        Row(("Save balance", () => { bool ok = DesignBalance.SaveUser(out string where); Status(ok ? $"Saved to {where}" : "Could not save (see console).", ok); }),
            ("Reset to defaults", () => { DesignBalance.ResetUser(); Status("Balance reset to the defaults."); Rebuild(); }));

        Section("PLACE (on the selected world)");
        Row(("Add anomaly", () => WithWorld(b =>
            {
                if (b.surface == null) { Status("This world has no surface map.", false); return; }
                int before = b.pointsOfInterest != null ? b.pointsOfInterest.Count : 0;
                AnomalyResurvey.AddFind(b);
                int after = b.pointsOfInterest != null ? b.pointsOfInterest.Count : 0;
                Status(after > before ? $"Anomaly added on {b.name}." : "No dry land found for it — try again.", after > before);
            })),
            ("Drop debris", () => WithWorld(b =>
            {
                var at = b.visualObject != null ? b.visualObject.transform.position + Vector3.right * 3f : Vector3.zero;
                DebrisManager.Spawn(at, "HID_ALIEN", "Sandbox wreckage");
                Status($"Debris field placed beside {b.name}.");
            })));
        Row(("Bombard (500)", () => WithWorld(b => Status($"{b.name}: {PlanetHealth.Damage(b, 500f, WeaponFamily.Bombard):0} HP lost; surface damaged."))),
            ("Planetcracker (5000)", () => WithWorld(b => Status($"{b.name}: {PlanetHealth.Damage(b, 5000f, WeaponFamily.PlanetBuster):0} HP lost."))));
        Row(("Give to a rival empire", () => WithWorld(b =>
            {
                // Never your own world: it would hand over your capital, buildings and docked ships with
                // no way back. Test on an unclaimed world, or another rival's.
                if (b.owner == FactionManager.Player) { Status($"{b.name} is yours: pick an unclaimed or rival world.", false); return; }
                Faction f = null;
                foreach (var x in FactionManager.All) if (x != null && x.relation != FactionRelation.Player && FactionAI.ProfileFor(x) != null && x != b.owner) { f = x; break; }
                if (f == null) { Status("No rival empires in this galaxy.", false); return; }
                FactionAI.Settle(b, f, FactionAI.SpeciesOf(f), false);
                Status($"{b.name} now belongs to {f.name}.");
            })),
            ("Clear fog ghosts", () => { FogGhosts.Clear(); Status("Fog ghosts cleared."); }));
        Row(("Survey fully", () => WithWorld(b => { UnitManager.Instance?.DevCompleteSurvey(b); Status($"{b.name} surveyed."); })));
        // Ground warfare G3 (2026-12-18): the battle ground a fight here would be cut from — its capital
        // (or seat / any town / the middle of its map), 25 x 25 cells. Backspace or the Close button returns.
        Row(("View battlefield at selected world", () => WithWorld(b =>
            {
                if (b.surface == null) { Status("This world has no surface map.", false); return; }
                if (BattlefieldViewer.Active) { BattlefieldViewer.Close(); Status("Battlefield closed."); return; }
                bool ok = BattlefieldViewer.OpenAtCapital(b);
                var d = BattlefieldViewer.Current;
                Status(ok && d != null ? $"Battlefield on {b.name}: {d.cellsAcross}x{d.cellsAcross} cells, built in {d.buildMs:F0} ms. Backspace closes."
                                       : "Could not build a battlefield here (see console).", ok);
            })));
        // G6 direct control (2026-12-18): play a ground battle as one soldier on this world's battlefield.
        Row(("Play ground battle (direct control)", () => WithWorld(b =>
            {
                if (GroundCombatSandbox.Active) { GroundCombatSandbox.Stop(); Status("Ground battle ended."); return; }
                Status(GroundCombatSandbox.Start(b), GroundCombatSandbox.Active);
            })));
        // Building models (2026-12-18): stamp a representative town round the selected world's seat (then
        // view it on the globe or the battlefield), or open the gallery of every type x level far below.
        Row(("Stamp showcase town at selected world", () => WithWorld(b => Status(BuildingShowcase.StampTown(b)))),
            ("Building gallery (every type × level)", () => Status(BuildingShowcase.Gallery())));
        // 2026-12-18 second pass: every type once, real footprint on its category apron, framed for a screenshot
        // (P in the grid, or BuildingShowcase.Shot(), saves a PNG to Screenshots/).
        Row(("Building grid L3 (screenshot)", () => Status(BuildingShowcase.Active ? CloseShowcase() : BuildingShowcase.Grid(3, false, true))),
            ("Building grid, globe LOD", () => Status(BuildingShowcase.Active ? CloseShowcase() : BuildingShowcase.Grid(3, true, true))));
        // Vegetation (2026-12-18): every tree, plant, grass, rock, sea-life species and ground surface, far below.
        Row(("Vegetation gallery (every species)", () => Status(VegetationGallery.Toggle())),
            ("Wind: calm / normal / gale", () => { BattlefieldVegetation.WindSetting = BattlefieldVegetation.WindSetting < 0.5f ? 1f : BattlefieldVegetation.WindSetting < 1.5f ? 2.5f : 0.25f; Status($"Wind x{BattlefieldVegetation.WindSetting:F2}"); }));
        // Underwater battlefield A3 (2026-12-18): the deepest, most open sea near the selected world's capital
        // (or the oceanic world), a demo seabed colony if none is built there, camera 25 m under.
        Row(("Sea battlefield + dive", () =>
            {
                if (BattlefieldViewer.Active) { BattlefieldViewer.Close(); Status("Battlefield closed."); return; }
                bool ok = BattlefieldViewer.OpenSea(PlanetUI.Selected) && BattlefieldViewer.Dive(25f);
                var d = BattlefieldViewer.Current;
                Status(ok && d != null ? $"Sea battlefield on {d.body.name}: sea to {d.maxSeaDepth:F0} m. Z/X sink/rise, R/F tilt. Backspace closes."
                                       : "No open sea found (see console).", ok);
            }));
        // Ground unit models A2 (2026-12-18): every unit model on a lit pad; or two forces on the open battlefield.
        Row(("Unit gallery", () => { bool open = GroundUnitGallery.Toggle(); Status(open ? "Unit gallery open. Backspace closes." : "Unit gallery closed."); }),
            ("Units on battlefield", () =>
            {
                int n = GroundUnitGallery.PlaceOnBattlefield();
                Status(n > 0 ? $"{n} units placed on the battlefield." : "Open a battlefield first (View battlefield at selected world).", n > 0);
            }));
        // Drivable vehicles (2026-12-18): drive any kind on a real battlefield against targets and AI enemies.
        Stepper("Vehicle test range: " + VehicleSandbox.Label(VehicleSandbox.Selected), () => { VehicleSandbox.Cycle(-1); Rebuild(); }, () => { VehicleSandbox.Cycle(1); Rebuild(); });
        Row(("Start vehicle range", () => Status(VehicleSandbox.Start(PlanetUI.Selected, VehicleSandbox.Selected) ? $"Driving the {VehicleSandbox.Label(VehicleSandbox.Selected)}. E exits, R respawns, Backspace closes." : "No battlefield for that vehicle (see console).", VehicleSandbox.Running)),
            ("Stop", () => { VehicleSandbox.Stop(); Status("Vehicle range closed."); }));
        // Test battles (2026-12-18): pick a theatre, sides, vehicles, mode or a preset (F8 anywhere).
        Row(("Test battles…", () => { TestBattleLauncher.Toggle(); Status("Test battle launcher (F8)."); }));
        // Space battles and station takeovers (2026-12-18): self-contained arenas; Backspace leaves, the galaxy waits.
        Stepper($"Space battle: {SpaceBattleSandbox.SelectedMode}", () => { SpaceBattleSandbox.SelectedMode = (SpaceBattleMode)(((int)SpaceBattleSandbox.SelectedMode + 4) % 5); Rebuild(); }, () => { SpaceBattleSandbox.SelectedMode = (SpaceBattleMode)(((int)SpaceBattleSandbox.SelectedMode + 1) % 5); Rebuild(); });
        Stepper($"Craft: {SpaceBattleSandbox.SelectedCraft}", () => { SpaceBattleSandbox.SelectedCraft = (SpaceCraft)(((int)SpaceBattleSandbox.SelectedCraft + 4) % 5); Rebuild(); }, () => { SpaceBattleSandbox.SelectedCraft = (SpaceCraft)(((int)SpaceBattleSandbox.SelectedCraft + 1) % 5); Rebuild(); });
        Row(("Start space battle", () => Status(SpaceBattleSandbox.Start(SpaceBattleSandbox.SelectedMode, SpaceBattleSandbox.SelectedCraft) ? $"{SpaceBattleSandbox.SelectedMode} as {SpaceBattleSandbox.SelectedCraft}. H help, C change craft, Backspace leaves." : "Could not start (see console).", SpaceBattleSandbox.Running)),
            ("Stop", () => { SpaceBattleSandbox.Stop(); Status("Space battle closed."); }));
        // Strategic battle (2026-12-18): a hostile fleet spawned where the camera looks (and a squadron of yours if none is
        // near), fought as a battle instance with the real ships; results are written back to them (StrategicBattle).
        Row(("Strategic battle: spawn hostiles + take command", () => Status(StrategicBattle.DevStart(), StrategicBattle.Running)),
            ("Via prompt", () => Status(StrategicBattle.DevStart(true), StrategicBattle.Prompting)),
            ("End", () => Status(StrategicBattle.End())));
        Stepper($"Station takeover: {StationAssault.SelectedPhase}", () => { StationAssault.SelectedPhase = (StationPhase)(((int)StationAssault.SelectedPhase + 3) % 4); Rebuild(); }, () => { StationAssault.SelectedPhase = (StationPhase)(((int)StationAssault.SelectedPhase + 1) % 4); Rebuild(); });
        Row(("Start station takeover", () => Status(StationAssault.Start(StationAssault.SelectedPhase) ? $"Station takeover: {StationAssault.SelectedPhase}. Backspace leaves." : "Could not start (see console).", StationAssault.Running)),
            ("Stop", () => { StationAssault.Stop(); Status("Station takeover closed."); }));

        Section("DESIGNS");
        Row(("Ship looks: " + (ProceduralShips.Enabled ? "procedural (from designs)" : "existing models"),
                () => { ProceduralShips.SetEnabled(!ProceduralShips.Enabled); Rebuild(); }));
        Row(("Save designs as hull defaults", () => { bool ok = ShipDesignLibrary.SaveDefaultsFile(out string where); Status(ok ? $"Saved to {where}" : "Could not save.", ok); }),
            ("Open designer", () => ShipDesignerWindow.Instance?.Open()));
        Row(("Ship thumbnails (every hull × civ)", () => ShipThumbnailGallery.Toggle(transform.parent)),
            ("Building thumbnails sheet (PNG)", () => Status(BuildThumbs.Sheet())));

        Section("TEST");
        Row(("Reveal hidden techs", () =>
            {
                foreach (var t in TechDatabase.All) if (t.hidden) TechManager.Reveal(t, "Sandbox.");
                Status("Every hidden technology revealed.");
            }),
            ("Fog tint in Dev Mode: " + (FogTint.ForceInDev ? "on" : "off"), () => { FogTint.ForceInDev = !FogTint.ForceInDev; Rebuild(); }));
        // 2026-12-18: the duplicate-unlock self-check (TechAudit) — full report in the console.
        Row(("Tech audit (console)", () =>
            {
                TechAudit.Report();
                int d = TechAudit.DuplicateUnlocks().Count;
                Status(d == 0 ? "Tech audit: no building or part is unlocked by two techs (report in the console)."
                              : $"Tech audit: {d} item(s) unlocked by two techs — see the console.", d == 0);
            }),
            // 2026-12-18b: the population balance table (PopulationAudit) — model world + your worlds.
            ("Population audit (console)", () =>
            {
                PopulationAudit.Report();
                Status("Population audit: model world at five habitabilities, plus your worlds — see the console.");
            }));
        UIFactory.WrapText(list, "<b>Rival research (AI)</b>", UITheme.SmallSize, UITheme.Accent);
        aiText = UIFactory.WrapText(list, AiReadout(), UITheme.SmallSize, UITheme.Text);
        ShipVoiceRows();
    }

    /// Dev audition of every ship voice (ShipVoices): the name plays the full voice (selection / launch),
    /// "order" the quieter cut played when a hull is queued. Two voices per row.
    void ShipVoiceRows()
    {
        Section("SHIP VOICES");
        int voiceCount = System.Enum.GetValues(typeof(ShipVoice)).Length;
        for (int vi = 0; vi < voiceCount; vi += 2)
        {
            var va = (ShipVoice)vi;
            if (vi + 1 >= voiceCount)
            {
                Row((ShipVoices.Name(va), () => SimpleAudio.AuditionShipVoice(va, false)),
                    ("order", () => SimpleAudio.AuditionShipVoice(va, true)));
                continue;
            }
            var vb = (ShipVoice)(vi + 1);
            Row((ShipVoices.Name(va), () => SimpleAudio.AuditionShipVoice(va, false)),
                ("order", () => SimpleAudio.AuditionShipVoice(va, true)),
                (ShipVoices.Name(vb), () => SimpleAudio.AuditionShipVoice(vb, false)),
                ("order", () => SimpleAudio.AuditionShipVoice(vb, true)));
        }
    }

    static string AiReadout()
    {
        var sb = new System.Text.StringBuilder();
        foreach (var f in FactionManager.All)
        {
            if (f == null || f.relation == FactionRelation.Player || FactionAI.ProfileFor(f) == null) continue;
            sb.Append($"<b>{f.name}</b>: {FactionResearch.Summary(f)}\n");
        }
        return sb.Length > 0 ? sb.ToString() : "<color=#9FB4C8>No rival empires.</color>";
    }

    void WithWorld(System.Action<CelestialBody> act)
    {
        var b = PlanetUI.Selected;
        if (b == null) { Status("Select a world first.", false); return; }
        act(b);
    }

    /// Sandbox: a new rocky planet on a fresh orbit just outside the system's outermost world (1 AU in an empty
    /// system), built by the same climate + surface pipeline generation uses (SolarSystemGenerator.ReconcileClimate).
    void AddPlanet(StarSystemData sys)
    {
        if (sys == null || sys.combinedStar == null) { Status("Can't find that system's star.", false); return; }
        int id = 0; float outer = 0f;
        foreach (var x in sys.AllBodies())
        {
            if (x == null) continue;
            if (x.id >= id) id = x.id + 1;
            if (x.parentBody == null && x.orbitRadius > outer) outer = x.orbitRadius;
        }
        float mass = MassRules.QuantizeTerrestrial(Random.Range(0.8f, 2.5f));
        var b = new CelestialBody(CelestialBodyType.RockyPlanet)
        {
            id = id, name = $"{sys.name} {RomanNumeral(sys.bodies.Count + 1)}", mass = mass,
            surfaceSize = MassRules.SurfaceSize(mass),
        };
        b.system = sys;
        b.hostStar = sys.combinedStar;   // climate, habitability and indexes all read the host star
        b.orbitRadius = outer > 0f ? outer + StarDatabase.AU * 0.6f : StarDatabase.AU;
        b.distanceFromStar = b.orbitRadius;
        b.orbitPhase = Random.Range(0f, 360f);
        b.orbitSpeed = OrbitalMechanics.PlanetAngularSpeed(sys.combinedStar, b.orbitRadius);
        b.terrainSeed = Random.Range(0f, 10000f);
        b.continentFrequency = Mathf.Clamp(b.surfaceSize * 0.32f, 2.5f, 8f);
        TerrainVariance.Apply(b);
        // Rotation, field and plates first: the atmosphere ReconcileClimate rolls depends on the field.
        b.spinSpeed = RotationRules.Roll(b.mass, false);
        b.hasMagneticField = RotationRules.GeneratesField(b.type, b.mass, b.spinSpeed);
        b.hasTectonics = TectonicsRules.Roll(b.type, b.mass);
        SolarSystemGenerator.ReconcileClimate(b, sys.combinedStar);
        POIGenerator.Populate(b);
        sys.bodies.Add(b);
        SpeciesManager.RecomputeWorld();
        GameManager.Instance?.RebuildVisuals();
        Status($"Added {b.name} ({b.type}, mass {mass:0.#}) at the edge of {sys.name}.");
    }

    static string RomanNumeral(int n) => n >= 1 && n <= 20
        ? new[] { "I", "II", "III", "IV", "V", "VI", "VII", "VIII", "IX", "X", "XI", "XII", "XIII", "XIV", "XV", "XVI", "XVII", "XVIII", "XIX", "XX" }[n - 1]
        : n.ToString();

    /// A new star system at the galaxy's rim; `empty` keeps only its star(s) (2026-12-18, Sandbox Mode).
    void AddSystem(bool empty)
    {
        var gm = GameManager.Instance;
        var g = SystemContext.Galaxy;
        if (gm == null || g == null || gm.solarSystemGenerator == null) { Status("No galaxy to add to.", false); return; }
        int i = g.systems.Count;
        GalaxyGenerator.AddSystem(g, gm.solarSystemGenerator, i, i + 1);
        if (empty) g.systems[i].bodies.Clear();
        SpeciesManager.RecomputeWorld();
        gm.RebuildVisuals();
        Status(empty ? $"Added {g.systems[i].name}, an empty star system, at the galaxy's rim."
                     : $"Added {g.systems[i].name} at the galaxy's rim (experimental: worlds are generated but not modifier-rolled).");
    }

    /// The selected world's system, else the system nearest the point the camera looks at.
    static StarSystemData TargetSystem()
    {
        var b = PlanetUI.Selected;
        if (b != null) return b.system ?? SystemPresence.SystemOf(b);
        var g = SystemContext.Galaxy;
        if (g == null) return null;
        Vector3 look = DevBattle.CameraFocus();
        StarSystemData best = null; float bestD = float.MaxValue;
        foreach (var sys in g.systems)
        {
            if (sys == null) continue;
            Vector3 d = sys.galaxyPosition - look; d.y = 0f;
            if (d.sqrMagnitude < bestD) { bestD = d.sqrMagnitude; best = sys; }
        }
        return best;
    }

    // ---- SHIPS: two teams (2026-12-18) ----

    /// The hulls the chosen team may spawn: every hull for the hostile team and in Sandbox Mode, otherwise
    /// only the ones your research has unlocked.
    List<HullBalance> SpawnableHulls()
    {
        var list = new List<HullBalance>();
        foreach (var h in DesignBalance.Current.hulls)
            if (h != null && (hostileTeam || SandboxMode.HullAllowed(h))) list.Add(h);
        return list;
    }

    void ShipRows()
    {
        Section("SHIPS (where the camera looks)");
        var enemy = SandboxMode.Hostile;
        Row(("Team: " + (hostileTeam ? $"Hostile ({(enemy != null ? enemy.name : "none")})" : "Friendly (yours)"),
            () => { hostileTeam = !hostileTeam; spawnIndex = 0; Rebuild(); }));
        var hulls = SpawnableHulls();
        if (hulls.Count == 0) { UIFactory.WrapText(list, "No hulls unlocked yet.", UITheme.SmallSize, UITheme.Warn); return; }
        spawnIndex = Mathf.Clamp(spawnIndex, 0, hulls.Count - 1);
        var h = hulls[spawnIndex];
        Stepper($"Spawn hull: {h.name}", () => { spawnIndex = (spawnIndex + hulls.Count - 1) % hulls.Count; Rebuild(); },
                                         () => { spawnIndex = (spawnIndex + 1) % hulls.Count; Rebuild(); });
        Row(("Spawn 1", () => SpawnShips(h, 1)), ("Spawn 5", () => SpawnShips(h, 5)),
            ("One of every hull", () =>
            {
                var f = TeamFaction();
                if (f == null) { Status("There is no hostile faction to spawn for.", false); return; }
                DevBattle.SpawnEveryHull(f);
                Status($"One ship of every {(hostileTeam ? "" : "unlocked ")}hull spawned for {f.name}.");
            }));
        Row(("Spawn a test battle", () => { DevBattle.Spawn(); Status("Battle spawned (Ctrl+Shift+E does the same)."); }));
    }

    Faction TeamFaction() => hostileTeam ? SandboxMode.Hostile : FactionManager.Player;

    void SpawnShips(HullBalance h, int count)
    {
        var f = TeamFaction();
        var um = UnitManager.Instance;
        if (f == null || um == null) { Status("There is no hostile faction to spawn for.", false); return; }
        Vector3 at = DevBattle.TeamSpot(!hostileTeam);
        int n = 0;
        for (int i = 0; i < count; i++)
            if (DevBattle.SpawnHull(h, f, at + Vector3.right * ((i - (count - 1) * 0.5f) * 2.5f)) != null) n++;
        um.NotifyUnitsChanged();
        Status(n > 0 ? $"{n} {h.name} spawned for {f.name}." : $"{h.name} could not be spawned (no buildable model).", n > 0);
    }

    // ---- layout helpers ----
    void SwitchSpecies(int index)
    {
        string msg = SandboxMode.SwitchSpecies(index);
        Rebuild();
        Status(msg);
    }

    void Section(string title) => UIFactory.WrapText(list, $"\n<b>{title}</b>", UITheme.BodySize, UITheme.Accent);

    void Int(string label, int value, int min, int max, System.Action<int> set)
        => UIFactory.LabeledSlider(list, label, min, max, value, v => { set(Mathf.RoundToInt(v)); DesignBalance.NotifyChanged(); }, "F0")
                    .wholeNumbers = true;

    void Float(string label, float value, float min, float max, System.Action<float> set, string fmt = "F1")
        => UIFactory.LabeledSlider(list, label, min, max, value, v => { set(v); DesignBalance.NotifyChanged(); }, fmt);

    void Stepper(string label, System.Action prev, System.Action next)
    {
        var row = UIFactory.NewUI(list, "Stepper");
        var hl = row.AddComponent<HorizontalLayoutGroup>();
        hl.spacing = 4; hl.childControlWidth = true; hl.childControlHeight = true; hl.childForceExpandWidth = false;
        UIFactory.AddLayout(row, 28);
        var a = UIFactory.Button(row.transform, "<", prev, 26); a.GetComponent<LayoutElement>().preferredWidth = 30;
        var t = UIFactory.Text(row.transform, $"<b>{label}</b>", UITheme.BodySize, UITheme.Text, TextAlignmentOptions.Center);
        t.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1;
        var b = UIFactory.Button(row.transform, ">", next, 26); b.GetComponent<LayoutElement>().preferredWidth = 30;
    }

    void Row(params (string label, System.Action act)[] buttons)
    {
        var row = UIFactory.NewUI(list, "Row");
        var hl = row.AddComponent<HorizontalLayoutGroup>();
        hl.spacing = 4; hl.childControlWidth = true; hl.childControlHeight = true; hl.childForceExpandWidth = true;
        UIFactory.AddLayout(row, 28);
        foreach (var (label, act) in buttons) UIFactory.Button(row.transform, label, act, 26);
    }

    static string CloseShowcase() { BuildingShowcase.Close(); return "Building showcase closed."; }
}
