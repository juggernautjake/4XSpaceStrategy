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
        ShipDesignLibrary.Import(d.designs);
        PlanetHealth.Import(d.bodies);
        DebrisManager.Import(d.debris);
        FactionResearch.Import(d.factionResearch);
        AnomalyResurvey.Import(d.resurveyed);
        TradeRoutes.Import(d.tradeRoutes);
        GrantFlownHulls();
    }

    /// Catalogue warships are gated by hull techs: a loaded campaign keeps every class it already flies,
    /// so loading never takes away a ship it could build before. Grant skips what is already known.
    static void GrantFlownHulls()
    {
        if (UnitManager.Instance == null) return;
        foreach (var u in UnitManager.Instance.Units)
        {
            if (u == null || u.owner != FactionManager.Player) continue;
            string hullTech = TechContent.HullTechFor(u.type);
            if (hullTech != null) TechManager.Grant(hullTech);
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

    public static void Create()
    {
        if (Instance != null) return;
        var go = new GameObject("CoreSystems");
        DontDestroyOnLoad(go);
        Instance = go.AddComponent<CoreSystemsTicker>();
    }

    void Update()
    {
        if (GameManager.Instance != null && GameManager.Instance.IsGenerating) { lastDay = -1; return; }
        double now = GameCalendar.TotalDays;
        if (lastDay < 0 || now < lastDay) { lastDay = now; return; }
        float dt = (float)(now - lastDay);
        lastDay = now;

        // Reveals are cheap lambdas, but there are a dozen of them: four times a second is plenty.
        revealIn -= Time.unscaledDeltaTime;
        if (revealIn <= 0f) { revealIn = 0.25f; TechManager.CheckReveals(); }

        if (dt <= 0f) return;
        PlanetHealth.Tick(dt);
        Bombardment.Tick(dt);
        DebrisManager.Tick(dt);
        FactionResearch.Tick(dt);
        RivalFleets.Tick(dt);
        TradeRoutes.Tick(dt);
        AnomalyResurvey.Tick(dt);
    }
}

// ============================================================================================
// WHAT A DESIGNED SHIP'S BAYS DO IN THE WORLD (2026-12-08 outline §8, role extras)
//   Construction / Factory Bays: Labor on the world the ship is docked at (SurfaceLabor.Max).
//   Science Lab / Deep Sensor Array: the ship counts as a science ship for debris study (DebrisManager).
// Read from the ship's design (by name), cached per second.
// ============================================================================================
public static class ShipBays
{
    static readonly Dictionary<string, ShipDesignStats> stats = new Dictionary<string, ShipDesignStats>();
    static float at = -10f;

    static ShipDesignStats StatsOf(Unit u)
    {
        if (u == null || !u.FromDesign) return null;
        if (Time.unscaledTime - at > 1f) { stats.Clear(); at = Time.unscaledTime; }
        if (stats.TryGetValue(u.designName, out var s)) return s;
        var d = ShipDesignLibrary.Find(u.designName);
        s = d != null ? ShipDesignStats.Of(d) : null;
        stats[u.designName] = s;
        return s;
    }

    public static bool IsScience(Unit u)
    {
        var s = StatsOf(u);
        return s != null && (s.survey > 0f || s.anomaly > 0f);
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
