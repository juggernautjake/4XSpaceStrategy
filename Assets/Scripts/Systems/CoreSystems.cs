using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// THE 2026-12-08 CORE SYSTEMS — one place that starts, ticks and saves them
//
// NewGame      — called by GameManager right after TechManager.Reset on both new-game paths: starting
//                techs and empire-creation choices, default ship designs, empty debris/planet state.
// CoreSystemsTicker — one MonoBehaviour (GameBootstrap) that advances the new systems on game time:
//                hidden-tech reveals, planet HP regeneration and deep core mining, debris study, rival
//                research, anomaly re-surveys.
// Capture/Apply — the CoreSystemsDTO section of the save (SaveGame.core). An older save has no section:
//                JsonUtility leaves it at its initializer (empty), and Apply treats that as "start fresh",
//                granting the starting techs so an old campaign can open the new menus.
// ============================================================================================
public static class CoreSystems
{
    public static void NewGame()
    {
        DebrisManager.Reset();
        PlanetHealth.Reset();
        CityLogistics.Reset();
        FactionResearch.Reset();
        AnomalyResurvey.Reset();
        RivalFleets.Reset();
        TradeRoutes.Reset();
        FogOwnerRings.Reset();
        OrbitalStructures.Reset();    // placed structures and construction sites (2026-12-10)
        Hyperlanes.Reset();           // charted hyperlanes and lane scans (2026-12-10, FTL)
        TechDiscovery.Reset();        // secret-tech discovery stages and clues (2026-12-10, tech tree v2 A5)
        ShipDesignLibrary.Clear();
        EmpireStart.Apply();          // starting techs + chosen weapon/FTL, then default designs
    }

    public static CoreSystemsDTO Capture()
    {
        var d = new CoreSystemsDTO
        {
            present = true,
            startWeapon = (int)EmpireStart.Weapon,
            startFtl = (int)EmpireStart.Ftl,
            revealed = TechManager.ExportRevealed(),
            designs = ShipDesignLibrary.Export(),
            bodies = PlanetHealth.Export(),
            debris = DebrisManager.Export(),
            factionResearch = FactionResearch.Export(),
            resurveyed = AnomalyResurvey.Export(),
            tradeRoutes = TradeRoutes.Export(),
            orbital = OrbitalStructures.Export(),
            lanesFound = Hyperlanes.ExportFound(),
            laneScans = Hyperlanes.ExportScans(),
            routes = RouteResearch.Export(),
        };
        foreach (var v in ResearchManager.ExportPools()) d.researchPools.Add(v);
        foreach (var v in ResearchManager.ExportFocus()) d.researchFocus.Add(v);
        TechManager.ExportInsight(d.insightIds, d.insightValues);
        return d;
    }

    /// After research, the galaxy and units are restored (GameStateSerializer.Apply).
    public static void Apply(CoreSystemsDTO d)
    {
        DebrisManager.Reset();
        PlanetHealth.Reset();
        CityLogistics.Reset();
        FactionResearch.Reset();
        AnomalyResurvey.Reset();
        RivalFleets.Reset();
        TradeRoutes.Reset();
        // Placed structures / construction sites (2026-12-10). Absent in older saves: nothing placed, and
        // every existing station stays docked where it was.
        OrbitalStructures.Import(d != null ? d.orbital : null);
        // Charted hyperlanes (2026-12-10). Older saves: none charted; the lane graph itself is rebuilt
        // from the galaxy seed, so every save has one.
        Hyperlanes.Import(d != null ? d.lanesFound : null, d != null ? d.laneScans : null);
        // Route research under way and rivals' charted lanes (2026-12-10). Older saves: none.
        RouteResearch.Import(d != null ? d.routes : null);
        if (d == null || !d.present)
        {
            // A save from before the core systems: forget the last session's hidden-tech state and choices,
            // then grant the basics so the new menus aren't empty.
            TechManager.ImportHidden(null, null, null);
            EmpireStart.Weapon = StartingWeapon.Energy;
            EmpireStart.Ftl = StartingFtl.Hyperlane;
            ShipDesignLibrary.Clear();
            EmpireStart.Apply();
            GrantFlownHulls();
            return;
        }
        EmpireStart.Weapon = (StartingWeapon)Mathf.Clamp(d.startWeapon, 0, 2);
        EmpireStart.Ftl = (StartingFtl)Mathf.Clamp(d.startFtl, 0, 3);
        TechManager.ImportHidden(d.revealed, d.insightIds, d.insightValues);
        // A tech that became part of the starting list after this save was made (2026-12-09: Construction
        // Bays, so construction ships are basic) is granted, as a new game would have. Grant skips the known.
        // The queue is already restored (ImportQueue runs first): a copy of it queued in the old save is
        // dropped with its unspent points refunded, rather than left to be paid for and finished twice.
        foreach (var st in TechDatabase.All)
        {
            if (!st.starting || TechManager.IsResearched(st.id)) continue;
            TechManager.Grant(st.id);
            var queued = TechManager.Find(st.id);
            if (queued != null) TechManager.RemoveOrder(queued);
        }
        ShipDesignLibrary.Import(d.designs);
        ShipDesignLibrary.FitAllToLimits();   // research is already restored, so the limits are the real ones
        PlanetHealth.Import(d.bodies);
        DebrisManager.Import(d.debris);
        FactionResearch.Import(d.factionResearch);
        AnomalyResurvey.Import(d.resurveyed);
        TradeRoutes.Import(d.tradeRoutes);
        // No GrantFlownHulls here: a core-systems save already carries its researched hulls, and granting
        // from flown ships on every load leaked hull techs from captured or Dev-Mode ships into the campaign.
    }

    /// Catalogue warships are gated by hull techs: an OLD (pre-core-systems) campaign keeps every class it
    /// already flies, so loading never takes away a ship it could build before. Grant skips what is known.
    /// The hull's own prerequisite chain comes with it, so a granted Dreadnought hull doesn't sit on top of
    /// an empire that still can't build Frigates.
    static void GrantFlownHulls()
    {
        if (UnitManager.Instance == null) return;
        foreach (var u in UnitManager.Instance.Units)
        {
            if (u == null || u.owner != FactionManager.Player) continue;
            string hullTech = TechContent.HullTechFor(u.type);
            if (hullTech != null) TechManager.GrantWithPrereqs(hullTech);
        }
    }
}

[System.Serializable]
public class CoreSystemsDTO
{
    /// False in a save written before this section existed (JsonUtility leaves the bool false).
    public bool present;
    public int startWeapon, startFtl;
    public List<int> researchPools = new List<int>();
    public List<float> researchFocus = new List<float>();
    public List<string> revealed = new List<string>();
    public List<string> insightIds = new List<string>();
    public List<float> insightValues = new List<float>();
    public List<ShipDesignDTO> designs = new List<ShipDesignDTO>();
    public List<BodyHealthDTO> bodies = new List<BodyHealthDTO>();
    public List<DebrisDTO> debris = new List<DebrisDTO>();
    public List<FactionResearchDTO> factionResearch = new List<FactionResearchDTO>();
    public List<string> resurveyed = new List<string>();
    public List<TradeRouteDTO> tradeRoutes = new List<TradeRouteDTO>();
    /// 2026-12-10: placed orbital structures and construction sites (OrbitalStructures). Empty in older saves.
    public OrbitalStructuresDTO orbital = new OrbitalStructuresDTO();
    /// 2026-12-10 FTL: the player's charted hyperlanes (Hyperlanes.Key) and lane scans under way. Empty in older saves.
    public List<int> lanesFound = new List<int>();
    public List<LaneScanDTO> laneScans = new List<LaneScanDTO>();
    /// 2026-12-10 route research (RouteResearch): projects, waiting orders, rivals' lanes. Empty in older saves.
    public RouteResearchDTO routes = new RouteResearchDTO();
}

// ============================================================================================
// THE LIMITED HIGH-TIER BUILDINGS' EFFECTS (outline §6: "limited per empire, strong buffs, high-value
// targets"). Counted once a second across the player's worlds.
// ============================================================================================
public static class CoreBuildings
{
    static float countedAt = -10f;
    static readonly Dictionary<SurfaceBuildingType, int> counts = new Dictionary<SurfaceBuildingType, int>();

    static void Recount()
    {
        if (Time.unscaledTime - countedAt < 1f) return;
        countedAt = Time.unscaledTime;
        counts.Clear();
        if (SystemContext.Galaxy == null) return;
        foreach (var b in SystemContext.AllBodies())
        {
            if (b == null || b.owner != FactionManager.Player || b.placedBuildings == null) continue;
            foreach (var p in b.placedBuildings)
            {
                if (p == null || p.Info == null || !p.Info.empireUnique) continue;
                counts.TryGetValue(p.Type, out int n);
                counts[p.Type] = n + 1;
            }
        }
    }

    /// Built anywhere in the empire, or under construction (the placement gate needs both, live).
    public static int EmpireCount(SurfaceBuildingType t)
    {
        int n = 0;
        if (SystemContext.Galaxy == null) return 0;
        foreach (var b in SystemContext.AllBodies())
        {
            if (b == null || b.owner != FactionManager.Player) continue;
            n += SurfaceBuildManager.CountOf(b, t) + SurfaceBuildQueue.CountQueued(b, t);
        }
        return n;
    }

    static bool Has(SurfaceBuildingType t) { Recount(); return counts.TryGetValue(t, out int n) && n > 0; }

    /// +2 build power at every shipyard with an Orbital Foundry standing.
    public static int FoundryBonus => Has(SurfaceBuildingType.OrbitalFoundry) ? 2 : 0;

    /// +50% sensor range empire-wide with a Deep Space Array standing.
    public static float SensorMult => Has(SurfaceBuildingType.DeepSpaceArray) ? 1.5f : 1f;

    public static void Invalidate() => countedAt = -10f;
}

/// Advances the core systems on game time. Created by GameBootstrap.
public class CoreSystemsTicker : MonoBehaviour
{
    public static CoreSystemsTicker Instance;
    double lastDay = -1;
    float revealIn;

    /// Forget the last tick, so the next frame starts counting afresh. Called after a save is applied: the
    /// calendar JUMPS on load (menu at day 0 -> a day-600 save), and without this the jump would be
    /// simulated as one 600-day tick (Deep Core Mines paying out 600 days, rivals buying a tech a frame).
    public static void ResetClock() { if (Instance != null) Instance.lastDay = -1; }

    // Longest step a single frame may simulate. Normal play at top speed moves well under a day per frame;
    // anything bigger is a jump (load, dev time-skip) and is clamped rather than paid out in one lump.
    const float MaxStepDays = 2f;

    public static void Create()
    {
        if (Instance != null) return;
        var go = new GameObject("CoreSystems");
        DontDestroyOnLoad(go);
        Instance = go.AddComponent<CoreSystemsTicker>();
    }

    static readonly PerfSection PerfUpdate = PerfProbe.Section("CoreSystemsTicker.Update");   // PerfOverlay / Unity Profiler
    void Update()
    {
        using var perf = PerfUpdate.Measure();
        if (GameManager.Instance != null && GameManager.Instance.IsGenerating) { lastDay = -1; return; }
        using (PEnsure.Measure()) FtlVisuals.Ensure();   // hyperlanes, charge rings, jump flashes (2026-12-10)
        using (PEnsure.Measure()) HyperlaneRouteUI.Ensure();   // "?" lane markers + the route-research panel (2026-12-10)
        double now = GameCalendar.TotalDays;
        if (lastDay < 0 || now < lastDay) { lastDay = now; return; }
        float dt = Mathf.Min((float)(now - lastDay), MaxStepDays);
        lastDay = now;

        // Each step timed on its own (2026-12-13): the first play-test log put a ~0.5 s stall somewhere in
        // this method every ten seconds or so. PerfProbe names any call over 30 ms. (Diagnosed as RivalFleets.Develop's failing whole-map FindSpot searches — fixed there and in FindSpot — but every step is timed so a different culprit would show up by name.)
        // Reveals are cheap lambdas, but there are a dozen of them: four times a second is plenty.
        revealIn -= Time.unscaledDeltaTime;
        if (revealIn <= 0f) { revealIn = 0.25f; using (PReveals.Measure()) TechManager.CheckReveals(); }
        // Secret-tech discovery: polled clues every two real seconds (also while paused), rival study by days.
        using (PDiscovery.Measure()) TechDiscovery.Tick(dt);

        if (dt <= 0f) return;
        using (PHealth.Measure()) PlanetHealth.Tick(dt);
        using (PBombard.Measure()) Bombardment.Tick(dt);
        using (PDebris.Measure()) DebrisManager.Tick(dt);
        using (PResearch.Measure()) FactionResearch.Tick(dt);
        using (PRivalFleets.Measure()) RivalFleets.Tick(dt);
        using (PTrade.Measure()) TradeRoutes.Tick(dt);
        using (PLanes.Measure()) Hyperlanes.Tick(dt);
        using (PResurvey.Measure()) AnomalyResurvey.Tick(dt);
        using (PRepair.Measure()) ShipRepair.Tick(dt);
        using (PFogRings.Measure()) FogOwnerRings.Tick();
    }

    static readonly PerfSection PEnsure = PerfProbe.Section("Core.Ensure");
    static readonly PerfSection PReveals = PerfProbe.Section("Core.TechReveals");
    static readonly PerfSection PDiscovery = PerfProbe.Section("Core.TechDiscovery");
    static readonly PerfSection PHealth = PerfProbe.Section("Core.PlanetHealth");
    static readonly PerfSection PBombard = PerfProbe.Section("Core.Bombardment");
    static readonly PerfSection PDebris = PerfProbe.Section("Core.Debris");
    static readonly PerfSection PResearch = PerfProbe.Section("Core.FactionResearch");
    static readonly PerfSection PRivalFleets = PerfProbe.Section("Core.RivalFleets");
    static readonly PerfSection PTrade = PerfProbe.Section("Core.TradeRoutes");
    static readonly PerfSection PLanes = PerfProbe.Section("Core.Hyperlanes");
    static readonly PerfSection PResurvey = PerfProbe.Section("Core.AnomalyResurvey");
    static readonly PerfSection PRepair = PerfProbe.Section("Core.ShipRepair");
    static readonly PerfSection PFogRings = PerfProbe.Section("Core.FogOwnerRings");
}

// ============================================================================================
// WHAT A DESIGNED SHIP'S BAYS DO IN THE WORLD (2026-12-08 outline §8, role extras)
//   Construction / Factory Bays: Labor on the world the ship is docked at (SurfaceLabor.Max).
//   Survey Scopes (id science_lab) / Deep Sensor Array: the ship counts as a science ship for debris study (DebrisManager).
// Read from the design the ship was BUILT to (Unit.BuiltDesign — editing the design changes the next
// ship, not this one), cached on the ship (Unit.BuiltStats).
// ============================================================================================
public static class ShipBays
{
    public static ShipDesignStats StatsOf(Unit u) => u != null && u.FromDesign ? u.BuiltStats : null;

    public static bool IsScience(Unit u)
    {
        var s = StatsOf(u);
        return s != null && (s.survey > 0f || s.anomaly > 0f);
    }

    /// Cargo Ships (2026-12-09): a ship built from a design runs its model class's supply route (the
    /// Transport's supplyBonus) in proportion to its Cargo Bays — two = the catalogue Transport, three at
    /// most (x1.5), none = nothing. Catalogue ships are x1.
    public const float CargoBaysForFull = 2f, CargoFactorCap = 1.5f;
    public static float CargoFactor(Unit u)
    {
        if (u == null || !u.FromDesign) return 1f;
        var s = StatsOf(u);
        return s != null ? Mathf.Clamp(s.cargo / CargoBaysForFull, 0f, CargoFactorCap) : 0f;
    }

    public static float LaborAt(CelestialBody b)
    {
        var um = UnitManager.Instance;
        if (b == null || um == null) return 0f;
        float labor = 0f;
        foreach (var u in um.Units)
        {
            if (u == null || u.location != b || u.owner != FactionManager.Player || !u.FromDesign) continue;
            var s = StatsOf(u);
            if (s != null) labor += s.labor;
        }
        return labor;
    }
}

// ============================================================================================
// SHIP REPAIR (2026-12-09 review: nothing healed a ship — a refit was the only repair in the game)
//
// Out of combat, a damaged ship mends a share of its maximum hull per day:
//   docked at one of its owner's worlds with a shipyard ....... 15%
//   docked at any other world its owner holds .................. 4%
//   anywhere, once Adaptive Damage Control (W6) is researched .. +2% (the OWNER's research, 2026-12-10:
//                                                                  rivals' ships too; TechHooks.FieldRepair)
//   anywhere, for a design carrying Living Armor ............... +1% per plate (max +5%)
//   anywhere, for a design carrying Bio-Hydraulic / Grown Hull .. its selfRepair (ShipDesignStats, max +5%)
//   and the whole rate x the design's repairMult (Modular Plating 1.5)
// Rival garrisons mend at their own worlds by the same docked rule.
// ============================================================================================
public static class ShipRepair
{
    public const float YardPerDay = 0.15f, WorldPerDay = 0.04f, FieldPerDay = 0.02f;

    public static float RatePerDay(Unit u)
    {
        if (u == null || u.IsDestroyed || u.Info == null) return 0f;
        float rate = 0f;
        var at = u.location;
        if (at != null && u.owner != null && at.owner == u.owner)
            rate += at.shipyardLevel > 0 ? YardPerDay : WorldPerDay;
        if (TechHooks.FieldRepair(u)) rate += FieldPerDay;
        var d = u.FromDesign ? u.BuiltDesign : null;
        if (d != null)
        {
            int living = 0;
            foreach (var p in d.parts) if (p.id == "arm_living") living++;
            rate += Mathf.Min(0.05f, 0.01f * living);
            var st = u.BuiltStats;
            if (st != null) { rate += st.selfRepair; rate *= Mathf.Max(0.1f, st.repairMult); }
        }
        return rate;
    }

    public static void Tick(float dtDays)
    {
        var um = UnitManager.Instance;
        if (um == null || dtDays <= 0f) return;
        foreach (var u in um.Units)
        {
            if (u == null || u.hp < 0f || u.IsDestroyed) continue;     // hp < 0 = never touched, already full
            int max = u.EffectiveHealth;
            if (u.hp >= max || CombatManager.InCombat(u)) continue;
            float rate = RatePerDay(u);
            if (rate > 0f) u.Health = u.hp + max * rate * dtDays;
        }
    }
}
