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
        RivalTactics.Reset();         // race doctrines' posts and war-bands (2026-12-14); runtime only
        TradeRoutes.Reset();
        DiplomacyManager.Reset();     // 2026-12-20: active diplomatic deals (also reverts alliance relations)
        Migration.Reset();
        Workforce.Reset();
        FogOwnerRings.Reset();
        OrbitalStructures.Reset();    // placed structures and construction sites (2026-12-10)
        Hyperlanes.Reset();           // charted hyperlanes and lane scans (2026-12-10, FTL)
        TechDiscovery.Reset();        // secret-tech discovery stages and clues (2026-12-10, tech tree v2 A5)
        AutoRoads.Reset();            // 2026-12-14 auto-roads: per-world toggles, "no road" tiles, plans
        Migration.Reset();            // 2026-12-18b population: migration carries (runtime only)
        Workforce.Reset();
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
            treaties = DiplomacyManager.Export(),   // 2026-12-20 diplomacy
            orbital = OrbitalStructures.Export(),
            lanesFound = Hyperlanes.ExportFound(),
            laneScans = Hyperlanes.ExportScans(),
            routes = RouteResearch.Export(),
            autoRoads = AutoRoads.Export(),   // 2026-12-14 auto-roads
            popVersion = PopulationVersion,   // 2026-12-18b population (docs/population.md)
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
        RivalTactics.Reset();         // race doctrines' posts and war-bands (2026-12-14); runtime only
        TradeRoutes.Reset();
        Migration.Reset();
        Workforce.Reset();
        // Placed structures / construction sites (2026-12-10). Absent in older saves: nothing placed, and
        // every existing station stays docked where it was.
        OrbitalStructures.Import(d != null ? d.orbital : null);
        // Charted hyperlanes (2026-12-10). Older saves: none charted; the lane graph itself is rebuilt
        // from the galaxy seed, so every save has one.
        Hyperlanes.Import(d != null ? d.lanesFound : null, d != null ? d.laneScans : null);
        // Route research under way and rivals' charted lanes (2026-12-10). Older saves: none.
        RouteResearch.Import(d != null ? d.routes : null);
        // 2026-12-14 auto-roads: per-world toggles and "no road" tiles. Older saves: none (every world on the default).
        AutoRoads.Import(d != null ? d.autoRoads : null);
        // 2026-12-18b population: a save from before it gives every settled world with nobody on it a
        // sensible population from its housing (Population.DeriveStart). Bodies, buildings, owners and the
        // species are all restored by now.
        if (d == null || d.popVersion < PopulationVersion) MigratePopulation();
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
        DiplomacyManager.Import(d.treaties);   // 2026-12-20 diplomacy (deals reference factions by id; re-applies alliances)
        // No GrantFlownHulls here: a core-systems save already carries its researched hulls, and granting
        // from flown ships on every load leaked hull techs from captured or Dev-Mode ships into the campaign.
    }

    /// Catalogue warships are gated by hull techs: an OLD (pre-core-systems) campaign keeps every class it
    /// already flies, so loading never takes away a ship it could build before. Grant skips what is known.
    /// The hull's own prerequisite chain comes with it, so a granted Dreadnought hull doesn't sit on top of
    /// an empire that still can't build Frigates.
    /// Bumped when the population model changes in a way an older save must be converted for.
    public const int PopulationVersion = 1;

    static void MigratePopulation()
    {
        if (SystemContext.Galaxy == null) return;
        int fixedWorlds = 0;
        foreach (var b in SystemContext.AllBodies())
        {
            if (b == null || !b.settled || b.owner == null || b.population > 0) continue;
            b.population = Population.DeriveStart(b);
            fixedWorlds++;
        }
        if (fixedWorlds > 0) Debug.Log($"Population: an older save had {fixedWorlds} settled world(s) with no people; derived from their housing.");
    }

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
    /// 2026-12-20: active diplomatic deals (DiplomacyManager). Empty in older saves.
    public List<DiplomaticDealDTO> treaties = new List<DiplomaticDealDTO>();
    /// 2026-12-10: placed orbital structures and construction sites (OrbitalStructures). Empty in older saves.
    public OrbitalStructuresDTO orbital = new OrbitalStructuresDTO();
    /// 2026-12-10 FTL: the player's charted hyperlanes (Hyperlanes.Key) and lane scans under way. Empty in older saves.
    public List<int> lanesFound = new List<int>();
    public List<LaneScanDTO> laneScans = new List<LaneScanDTO>();
    /// 2026-12-10 route research (RouteResearch): projects, waiting orders, rivals' lanes. Empty in older saves.
    public RouteResearchDTO routes = new RouteResearchDTO();
    /// 2026-12-14 auto-roads (AutoRoads): per-world toggles and "no road" tiles. Empty in older saves.
    public AutoRoadsDTO autoRoads = new AutoRoadsDTO();
    // 2026-12-18b population: 0 in older saves (CoreSystems.MigratePopulation runs), PopulationVersion after.
    public int popVersion;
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
        using (PRivalRaids.Measure()) RivalTactics.TickDays(dt);
        using (PTrade.Measure()) TradeRoutes.Tick(dt);
        DiplomacyManager.Tick(dt);   // 2026-12-20: pay deal flows, bank research-pact points, expire terms
        using (PLanes.Measure()) Hyperlanes.Tick(dt);
        using (PResurvey.Measure()) AnomalyResurvey.Tick(dt);
        using (PRepair.Measure()) ShipRepair.Tick(dt);
        using (PGround.Measure()) GroundWar.Tick(dt);   // 2026-12-18 ground warfare G1: battles, garrisons, conquest
        using (PFogRings.Measure()) FogOwnerRings.Tick();
        AutoRoads.Tick(dt);   // 2026-12-14 auto-roads: measures itself (PerfProbe "Core.AutoRoads" / ".Plan")
    }

    static readonly PerfSection PEnsure = PerfProbe.Section("Core.Ensure");
    static readonly PerfSection PReveals = PerfProbe.Section("Core.TechReveals");
    static readonly PerfSection PDiscovery = PerfProbe.Section("Core.TechDiscovery");
    static readonly PerfSection PHealth = PerfProbe.Section("Core.PlanetHealth");
    static readonly PerfSection PBombard = PerfProbe.Section("Core.Bombardment");
    static readonly PerfSection PDebris = PerfProbe.Section("Core.Debris");
    static readonly PerfSection PResearch = PerfProbe.Section("Core.FactionResearch");
    static readonly PerfSection PRivalFleets = PerfProbe.Section("Core.RivalFleets");
    static readonly PerfSection PRivalRaids = PerfProbe.Section("Core.RivalRaids");
    static readonly PerfSection PTrade = PerfProbe.Section("Core.TradeRoutes");
    static readonly PerfSection PLanes = PerfProbe.Section("Core.Hyperlanes");
    static readonly PerfSection PResurvey = PerfProbe.Section("Core.AnomalyResurvey");
    static readonly PerfSection PRepair = PerfProbe.Section("Core.ShipRepair");
    static readonly PerfSection PGround = PerfProbe.Section("Core.GroundWar");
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
// Out of combat, a damaged ship mends a share of its maximum hull per day. 2026-12-14 ("ships can look
// damaged and can be repaired"): the rule was extended, not replaced — one BASE rate for where the ship is
// (the best that applies), plus what it carries with it:
//   BASE (best of)
//     docked at one of its owner's worlds with a shipyard (drydock) ... 15%  (the player pays metal, below)
//     at a world where its owner has a station (any role) ............. 8%   (2026-12-14)
//     docked at any other world its owner holds ....................... 4%
//     anywhere in a system its owner has claimed (StarSystemData.owner)  1.5% (2026-12-14)
//   PLUS, anywhere
//     Adaptive Damage Control (W6) researched ......................... +2% (the OWNER's research, 2026-12-10:
//                                                                         rivals' ships too; TechHooks.FieldRepair)
//     a design carrying Living Armor .................................. +1% per plate (max +5%)
//     a design carrying Bio-Hydraulic / Grown Hull .................... its selfRepair (ShipDesignStats, max +5%)
//   and the whole rate x the design's repairMult (Modular Plating 1.5)
// NOT WHILE FIGHTING (2026-12-14): no repair while the ship is engaged (shooting or shot at:
// CombatManager.InCombat) or for RepairDelay (4) days after it was last hit (Unit.shieldHitAt, which
// Shields.Absorb stamps on EVERY hit, screen or no screen). Before this a ship mended between volleys.
// COST (2026-12-14, the player only — rivals' economy is abstract): the drydock rate is paid for in metal,
// YardCostShare (10%) of the hull's metal price per full hull mended there, drawn a whole unit at a time
// through PlayerEconomy.Spend (CostKind.Ship). With no metal the yard works at the plain world rate (4%)
// until there is some again. Ordinary world / station / field repair stays free.
//
// The rate for every damaged ship is worked out twice a (real) second into a cache (it can ask which
// system a parked ship is in, which walks the systems) and applied every tick from it; the visuals
// (ShipCombatFx: welding sparks, scan sweep, drones) and the UI (status icon "Repairing", the ship panel's
// ETA) read the same cache through IsRepairing / RateOf / EtaDays / StatusLine. Runtime only, never saved.
// ============================================================================================
public static class ShipRepair
{
    public const float YardPerDay = 0.15f, WorldPerDay = 0.04f, FieldPerDay = 0.02f;
    public const float StationPerDay = 0.08f, SystemPerDay = 0.015f;
    /// Days (game seconds, Shields.Clock) after the last hit before repairs start.
    public const float RepairDelay = 4f;
    /// Metal per full hull mended at a drydock, as a share of the hull's metal price (player only).
    public const float YardCostShare = 0.10f;

    public enum Source { None, Field, System, World, Station, Yard }

    struct Entry { public float rate; public Source source; }
    static readonly Dictionary<Unit, Entry> cache = new Dictionary<Unit, Entry>();
    static readonly HashSet<(CelestialBody, Faction)> stations = new HashSet<(CelestialBody, Faction)>();
    static float evalIn;
    static float owedMetal;          // the player's drydock bill, paid a whole unit at a time
    static bool yardUnpaid;          // the last payment failed: yards work at the world rate until affordable
    static readonly PerfSection PEval = PerfProbe.Section("Core.ShipRepair.Evaluate");

    /// Shot at, shooting, or hit in the last RepairDelay days: no repairs.
    public static bool Blocked(Unit u)
        => u != null && (CombatManager.InCombat(u) || Shields.Clock - u.shieldHitAt < RepairDelay);

    /// What this ship WOULD mend per day where it is now, ignoring the combat block (uncached — it may walk
    /// the systems for a parked ship; the UI reads RateOf instead).
    public static float RatePerDay(Unit u) => Evaluate(u, out _);

    static float Evaluate(Unit u, out Source source)
    {
        source = Source.None;
        if (u == null || u.IsDestroyed || u.Info == null) return 0f;
        float rate = 0f;
        var at = u.location;
        if (at != null && u.owner != null)
        {
            if (at.owner == u.owner)
            {
                bool yard = at.shipyardLevel > 0 && !(yardUnpaid && u.owner == FactionManager.Player);
                rate = yard ? YardPerDay : WorldPerDay;
                source = yard ? Source.Yard : Source.World;
            }
            if (rate < StationPerDay && stations.Contains((at, u.owner))) { rate = StationPerDay; source = Source.Station; }
        }
        if (source == Source.None && u.owner != null)
        {
            var sys = ShipRoster.SystemOf(u);
            if (sys != null && sys.owner == u.owner) { rate = SystemPerDay; source = Source.System; }
        }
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
        if (rate > 0f && source == Source.None) source = Source.Field;
        // 2026-12-18 fleet supply: field repairs use repair materials (combat supply); none with it low.
        if (source == Source.Field && !FleetSupply.FieldRepairAllowed(u)) { rate = 0f; source = Source.None; }
        return rate;
    }

    /// Is this ship mending right now? (damaged, a rate > 0, not blocked by combat). Cheap: a cache lookup.
    public static bool IsRepairing(Unit u)
        => u != null && cache.TryGetValue(u, out var e) && e.rate > 0f && !Blocked(u) && u.HealthFraction < 0.999f;

    /// Hull fraction per day this ship is mending at (0 when not repairing).
    public static float RateOf(Unit u) => IsRepairing(u) ? cache[u].rate : 0f;

    /// Where the repair comes from (None when not repairing).
    public static Source SourceOf(Unit u) => IsRepairing(u) ? cache[u].source : Source.None;

    /// Days to a full hull at the current rate, or -1 when not repairing.
    public static float EtaDays(Unit u)
    {
        float r = RateOf(u);
        if (r <= 0f) return -1f;
        return (1f - u.HealthFraction) / r;
    }

    /// One line for the ship panel / tooltips: "Repairing at drydock — 15%/day, full in 4 days",
    /// "Repairs held — under fire", or "" for a whole ship / one with nowhere to mend.
    public static string StatusLine(Unit u)
    {
        if (u == null || u.IsDestroyed || u.HealthFraction >= 0.999f) return "";
        if (IsRepairing(u))
        {
            string where;
            switch (cache[u].source)
            {
                case Source.Yard: where = "at drydock"; break;
                case Source.Station: where = "at station"; break;
                case Source.World: where = "in orbit"; break;
                case Source.System: where = "in friendly space"; break;
                default: where = "in the field"; break;
            }
            return $"Repairing {where} — {RateOf(u) * 100f:0.#}%/day, full in {GameCalendar.Duration(EtaDays(u))}";
        }
        if (cache.ContainsKey(u) && Blocked(u)) return "Repairs held — under fire";
        if (yardUnpaid && u.owner == FactionManager.Player && u.location != null && u.location.owner == u.owner
            && u.location.shipyardLevel > 0)
            return "Drydock repairs need metal";
        return "";
    }

    public static void Tick(float dtDays)
    {
        var um = UnitManager.Instance;
        if (um == null || dtDays <= 0f) return;

        evalIn -= Time.unscaledDeltaTime;
        if (evalIn <= 0f)
        {
            evalIn = 0.5f;
            using (PEval.Measure()) Rebuild(um);
        }

        var player = FactionManager.Player;
        foreach (var kv in cache)
        {
            var u = kv.Key;
            if (u == null || u.hp < 0f || u.IsDestroyed) continue;     // hp < 0 = never touched, already full
            int max = u.EffectiveHealth;
            if (u.hp >= max || Blocked(u)) continue;
            float rate = kv.Value.rate;
            if (rate <= 0f) continue;
            float before = u.hp;
            u.Health = u.hp + max * rate * dtDays;
            if (kv.Value.source == Source.Field) FleetSupply.OnFieldRepair(u, (u.hp - before) / Mathf.Max(1, max));   // 2026-12-18 fleet supply
            // The drydock bill (player only): this tick's mending at the yard, at YardCostShare of the price.
            if (kv.Value.source == Source.Yard && u.owner == player && u.Info != null && u.Info.costMetal > 0)
                owedMetal += (u.hp - before) / Mathf.Max(1, max) * u.Info.costMetal * YardCostShare;
        }

        if (owedMetal >= 1f)
        {
            int n = Mathf.FloorToInt(owedMetal);
            if (PlayerEconomy.Spend(n, 0, CostKind.Ship)) { owedMetal -= n; yardUnpaid = false; }
            else { yardUnpaid = true; owedMetal = Mathf.Min(owedMetal, 5f); }
        }
    }

    /// Work out every damaged ship's rate (twice a second), and where friendly stations sit.
    static void Rebuild(UnitManager um)
    {
        cache.Clear();
        stations.Clear();
        var list = um.Units;
        for (int i = 0; i < list.Count; i++)
        {
            var u = list[i];
            var info = u != null ? u.Info : null;
            if (info == null || !info.isStation || u.location == null || u.owner == null || u.IsDestroyed) continue;
            if (info.stationRole == StationRole.None || info.stationRole == StationRole.WormholeGate || info.stationRole == StationRole.FlingBeacon) continue;
            stations.Add((u.location, u.owner));
        }
        // A failed payment clears once the empire can pay the bill again.
        if (yardUnpaid && PlayerEconomy.CanAfford(Mathf.Max(1, Mathf.CeilToInt(owedMetal)), 0, CostKind.Ship)) yardUnpaid = false;

        for (int i = 0; i < list.Count; i++)
        {
            var u = list[i];
            if (u == null || u.hp < 0f || u.IsDestroyed) continue;
            if (u.hp >= u.EffectiveHealth) continue;
            float rate = Evaluate(u, out var src);
            if (rate > 0f) cache[u] = new Entry { rate = rate, source = src };
        }
    }

    /// Forget every ship (a galaxy is being replaced). The cache also rebuilds itself twice a second.
    public static void Reset() { cache.Clear(); stations.Clear(); owedMetal = 0f; yardUnpaid = false; evalIn = 0f; }
}
