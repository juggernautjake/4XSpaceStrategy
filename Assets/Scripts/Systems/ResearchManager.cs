using System;
using System.Collections.Generic;
using UnityEngine;

// The three research fields (2026-12-08 outline §6). Every technology belongs to one and is paid from it.
public enum ResearchPool { Physics, Society, Engineering }

// Tracks which ores the player has discovered (encountered in the field) and which have been
// fully researched (unlocking their uses / refining notes). Research spends research points, which
// are earned by discovering ores and exploring anomalies. State is part of the save file.
public static class ResearchManager
{
    static readonly HashSet<OreType> discovered = new HashSet<OreType>();
    static readonly HashSet<OreType> researched = new HashSet<OreType>();

    // ---- THE THREE RESEARCH POOLS (2026-12-08 core-systems outline §6) ----------------------------
    //
    // Research is banked in three separate pools — Physics, Society, Engineering — and every technology
    // is paid from its own pool (Tech.Pool). That is what makes specialising mean something: an empire
    // whose laboratories lean to Engineering gets its hulls and armour sooner and its terraforming later.
    //
    // ResearchPoints stays, as the TOTAL of the three, because thirty-odd readouts and gates (ore
    // samples, anomaly studies, the Empire Tech level) are about "how much research do I have" rather
    // than one field. Spending from the total (SpendAny) draws from the fullest pools first.
    //
    // Where points land:
    //   - AddPoints(pool, p): a source that belongs to one field (surveys -> Physics, debris -> its field).
    //   - AddPoints(p): general research (labs, stations, comets, anomalies) split by the empire's FOCUS
    //     (SetFocus; defaults from DesignBalance). The remainder of a split is carried per pool so small
    //     trickles are not lost to rounding.
    static readonly int[] pools = new int[3];
    static readonly float[] splitCarry = new float[3];
    static readonly float[] focus = { 1f / 3f, 1f / 3f, 1f / 3f };

    public static int ResearchPoints => pools[0] + pools[1] + pools[2];
    public static int PoolPoints(ResearchPool p) => pools[(int)p];
    public static float Focus(ResearchPool p) => focus[(int)p];

    /// The empire's research focus: how general research is shared out. Normalised; all-zero = balanced.
    public static void SetFocus(float physics, float society, float engineering)
    {
        float sum = Mathf.Max(0f, physics) + Mathf.Max(0f, society) + Mathf.Max(0f, engineering);
        if (sum <= 0.0001f) { physics = society = engineering = 1f; sum = 3f; }
        focus[0] = Mathf.Max(0f, physics) / sum;
        focus[1] = Mathf.Max(0f, society) / sum;
        focus[2] = Mathf.Max(0f, engineering) / sum;
        OnChanged?.Invoke();
    }

    static void ResetFocusFromBalance()
    {
        var d = DesignBalance.Current;
        SetFocus(d.focusPhysics, d.focusSociety, d.focusEngineering);
    }

    public static void AddPoints(ResearchPool pool, int p)
    {
        if (p == 0) return;
        if (p < 0) { SpendFrom(pool, -p); return; }
        pools[(int)pool] += p;
        OnChanged?.Invoke();
    }

    /// Spend from one pool. Callers check affordability first; this never takes a pool below zero.
    public static bool SpendFrom(ResearchPool pool, int cost)
    {
        if (cost <= 0) return true;
        if (pools[(int)pool] < cost) return false;
        pools[(int)pool] -= cost;
        OnChanged?.Invoke();
        return true;
    }

    /// Spend from the total, fullest pool first — for costs that belong to no one field (ore samples,
    /// anomaly studies, the Empire Tech level).
    public static bool SpendAny(int cost)
    {
        if (cost <= 0) return true;
        if (ResearchPoints < cost) return false;
        int left = cost;
        while (left > 0)
        {
            int best = 0;
            for (int i = 1; i < 3; i++) if (pools[i] > pools[best]) best = i;
            int take = Mathf.Min(left, Mathf.Max(1, pools[best]));
            pools[best] -= take; left -= take;
        }
        OnChanged?.Invoke();
        return true;
    }

    /// Share general research out by focus, carrying fractions per pool.
    static void Split(int p)
    {
        for (int i = 0; i < 3; i++)
        {
            splitCarry[i] += p * focus[i];
            int whole = Mathf.FloorToInt(splitCarry[i]);
            if (whole > 0) { pools[i] += whole; splitCarry[i] -= whole; }
        }
    }

    public static event Action OnChanged;

    const int StartingPoints = 120;
    const int PointsPerDiscovery = 10;
    /// Research points a world's level-1 survey data is worth (UnitManager.CompleteGround).
    public const int PointsPerExploration = 25;
    /// ...and each index overlay a deep survey reads (UnitManager.DoDeepResearch).
    public const int PointsPerIndexRead = 12;

    public static void NewGame()
    {
        discovered.Clear();
        researched.Clear();
        ResetFocusFromBalance();
        for (int i = 0; i < 3; i++) { pools[i] = 0; splitCarry[i] = 0f; }
        // The starting bank is split evenly whatever the focus: the opening techs of all three fields
        // (basic sensors, roads, the first hull) must be affordable on turn one.
        int start = GameConfig.StartingResearchPoints;   // difficulty-scaled
        pools[0] = start / 3; pools[1] = start / 3; pools[2] = start - 2 * (start / 3);
        OnChanged?.Invoke();
    }

    public static bool IsDiscovered(OreType ore) => discovered.Contains(ore);
    public static bool IsResearched(OreType ore) => researched.Contains(ore);

    public static IEnumerable<OreType> Discovered => discovered;

    // Returns true if this was a newly discovered ore.
    public static bool Discover(OreType ore)
    {
        if (ore == OreType.None) return false;
        if (discovered.Add(ore))
        {
            AddPhysics(PointsPerDiscovery);
            var info = OreDatabase.Get(ore);
            NotificationManager.Instance?.Push($"New ore discovered: {info.displayName}", info.description, null, NotifKind.Discovery);
            OnChanged?.Invoke();
            return true;
        }
        return false;
    }

    public static bool CanResearch(OreType ore)
    {
        return ore != OreType.None
            && discovered.Contains(ore)
            && !researched.Contains(ore)
            && ResearchPoints >= RaceResources.StudyCost(ore);   // the player's race's price (2026-12-14)
    }

    public static bool Research(OreType ore)
    {
        if (!CanResearch(ore)) return false;
        SpendAny(RaceResources.StudyCost(ore));
        researched.Add(ore);
        OnChanged?.Invoke();
        return true;
    }

    // Complete research for free. Reserve this for things the player has genuinely already paid for in
    // another currency — finishing a timed field-research task at an anomaly, say. Facilities studying
    // ore samples must go through TryResearchSample instead, so their work costs points.
    public static void ForceResearch(OreType ore)
    {
        if (ore == OreType.None) return;
        discovered.Add(ore);
        researched.Add(ore);
        OnChanged?.Invoke();
    }

    // A research facility (a research ship, an orbital laboratory, or a colony's research centre)
    // studying an ore sample brought back from the field. This is REAL work and it is charged for:
    // the facility spends research points, and if the bank can't cover this ore's cost the sample sits
    // in the hold until it can. Rarer, higher-tier ores cost far more to crack.
    //
    // Returns false when it couldn't be afforded, so the caller can keep hold of the sample.
    public static bool TryResearchSample(OreType ore)
    {
        if (ore == OreType.None) return true;          // nothing to do; don't strand the sample
        discovered.Add(ore);
        if (researched.Contains(ore)) return true;     // already known — the sample is redundant

        int cost = RaceResources.StudyCost(ore);   // cheaper for the race's prized ores (2026-12-14, RaceResources)
        if (ResearchPoints < cost) return false;       // can't afford it yet; hold the sample

        SpendAny(cost);
        researched.Add(ore);
        var info = OreDatabase.Get(ore);
        NotificationManager.Instance?.Push($"Researched: {info.displayName}",
            $"{cost} research points spent. {info.uses}", null, NotifKind.Research);
        OnChanged?.Invoke();
        return true;
    }

    /// Can a facility afford to study this ore right now?
    public static bool CanAffordSample(OreType ore)
        => ore == OreType.None || researched.Contains(ore) || ResearchPoints >= RaceResources.StudyCost(ore);

    public static void AwardExploration()
    {
        AddPhysics(PointsPerExploration);
    }

    // ---- What the empire earns per second, for the HUD ----
    //
    // The HUD showed the bank ("RP 340") and nothing about the income behind it, so whether building a
    // laboratory had done anything was invisible until the number happened to move. This is the same
    // sum the game pays out: every settled world of the player's labs (SurfaceBuildManager.ResearchPerSec,
    // exactly what ColonyManager.TickColony accrues) plus deployed stations' and Science Vessels'
    // research auras (StationEffects), all times the empire's research-rate technologies. Memoised for
    // a second of real time: it walks the galaxy, and it is read whenever the bank changes.
    // Split since 2026-12-09: GENERAL income (labs, centres, cities, stations — shared by focus) and
    // each field's DEDICATED income (the specialised research buildings, SurfaceBuilding.researchMix).
    static float incomeMemo, incomeGeneral, incomeAt = -10f;
    static readonly float[] incomeDedicated = new float[3];

    static void RefreshIncome()
    {
        float now = Time.unscaledTime;
        if (now - incomeAt < 1f) return;
        incomeAt = now;
        for (int i = 0; i < 3; i++) incomeDedicated[i] = 0f;
        float general = 0f;
        if (SystemContext.Galaxy != null)
            foreach (var b in SystemContext.AllBodies())
                if (b != null && b.owner == FactionManager.Player && b.settled)
                    general += SurfaceBuildManager.ResearchSplit(b, incomeDedicated);
        general += StationEffects.ResearchAuraTotal();
        float mult = TechEffects.ResearchRateMult;
        incomeGeneral = general * mult;
        for (int i = 0; i < 3; i++) incomeDedicated[i] *= mult;
        incomeMemo = incomeGeneral + incomeDedicated[0] + incomeDedicated[1] + incomeDedicated[2];
    }

    /// Total research per second across all three fields.
    public static float IncomePerSecond()
    {
        RefreshIncome();
        return incomeMemo;
    }

    /// Pay for a finished deep survey: PointsPerIndexRead for every index the world had. Returns the grant.
    public static int AwardDeepSurvey(int indexes)
    {
        int p = Mathf.Max(0, indexes) * PointsPerIndexRead;
        if (p > 0) AddPhysics(p);
        return p;
    }

    /// Surveys, ore finds and sensor work are Physics: the science ships' own field.
    static void AddPhysics(int p) { pools[(int)ResearchPool.Physics] += p; OnChanged?.Invoke(); }

    /// General research (labs, stations, comets, anomaly rewards): shared out by focus. A NEGATIVE
    /// amount is a spend from the total — the Empire Tech level and anomaly studies pay that way.
    public static void AddPoints(int p)
    {
        if (p == 0) return;
        if (p < 0) { SpendAny(-p); return; }
        Split(p);
        OnChanged?.Invoke();
    }

    /// Income per second, per pool, as the HUD's hover breakdown shows it: general income shared by
    /// focus (the same split AddPoints applies). Survey and debris points are lumps, not a rate.
    /// Includes that field's DEDICATED income from the specialised research buildings.
    public static float IncomePerSecond(ResearchPool p)
    {
        RefreshIncome();
        return incomeGeneral * focus[(int)p] + incomeDedicated[(int)p];
    }

    // ---- Save/Load bridge ----
    public static List<int> ExportDiscovered() { var l = new List<int>(); foreach (var o in discovered) l.Add((int)o); return l; }
    public static List<int> ExportResearched() { var l = new List<int>(); foreach (var o in researched) l.Add((int)o); return l; }

    public static int[] ExportPools() => new[] { pools[0], pools[1], pools[2] };
    public static float[] ExportFocus() => new[] { focus[0], focus[1], focus[2] };

    /// `poolPoints` is null or short for a save written before the three pools: its single bank
    /// (`points`) is then split evenly, so nothing the player had is lost.
    public static void Import(List<int> disc, List<int> res, int points, List<int> poolPoints = null, List<float> focusSaved = null)
    {
        discovered.Clear();
        researched.Clear();
        if (disc != null) foreach (var i in disc) discovered.Add((OreType)i);
        if (res != null) foreach (var i in res) researched.Add((OreType)i);
        for (int i = 0; i < 3; i++) splitCarry[i] = 0f;
        if (poolPoints != null && poolPoints.Count >= 3)
            for (int i = 0; i < 3; i++) pools[i] = Mathf.Max(0, poolPoints[i]);
        else
        { pools[0] = points / 3; pools[1] = points / 3; pools[2] = points - 2 * (points / 3); }
        if (focusSaved != null && focusSaved.Count >= 3) SetFocus(focusSaved[0], focusSaved[1], focusSaved[2]);
        else ResetFocusFromBalance();
        OnChanged?.Invoke();
    }
}
