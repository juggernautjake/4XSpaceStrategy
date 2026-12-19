using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// RIVAL RESEARCH (2026-12-08 outline §9)
//
// "AI chooses research based on current needs across the three pools (not randomly). Personality weights
// can bias toward energy, kinetic, economic, or balanced paths and toward certain ship roles."
//
// Every rival civilisation (a FactionAI profile) keeps its own three pools and researched set and studies
// the same tech tree the player does. Each research step it:
//   1. scores its NEEDS per pool — Engineering when it has few hulls/weapons or a hostile neighbour
//      count is high, Society when it has room to expand (fewer worlds than its cap, low city limits),
//      Physics when its sensors and drives lag;
//   2. multiplies by its PERSONALITY (Energy favours Physics weapons/shields/power; Kinetic favours
//      Engineering guns and armour; Economic favours Society and industry; Balanced none);
//   3. picks the pool with the highest score, then the tech in that pool whose prerequisites it has met
//      with the best value: personality match / cost.
// Income comes from its worlds (1 + population/50 per world, per day) and 60% of it flows to the pool it
// is working in, the rest evenly — so a need really does accelerate that field.
//
// It also has a PREFERRED SHIP ROLE (Screen, Hunter, Carrier…) for when rival fleets are built — the
// outline's "toward certain ship roles". RivalFleets builds their garrisons (of the hulls this research
// has reached) and their surface buildings; their research, choices and progress are saved and shown in
// the Sandbox's AI section so the logic can be watched in sandbox mode, as the outline recommends.
// ============================================================================================
public enum AIPersonality { Balanced, Energy, Kinetic, Economic }

public class FactionResearchState
{
    public int factionId;
    public AIPersonality personality;
    public string preferredRole;
    public float[] pools = new float[3];
    public HashSet<string> researched = new HashSet<string>();
    public string current;
    public string lastReason;
}

[System.Serializable]
public class FactionResearchDTO
{
    public int factionId, personality;
    public string preferredRole, current, lastReason;
    public List<float> pools = new List<float>();
    public List<string> researched = new List<string>();
}

public static class FactionResearch
{
    static readonly Dictionary<int, FactionResearchState> states = new Dictionary<int, FactionResearchState>();
    static readonly string[] Roles = { "Screen", "Hunter", "Assault", "Carrier", "Saturation", "Firepower", "LineCombatant", "ScoutRaider" };
    /// Score multiplier for the rival's own species' civ techs (tech tree v2 A4): only its own are ever offered
    /// (Choose's species filter), and it leans toward them.
    public const float CivPreference = 1.5f;

    public static void Reset() { states.Clear(); TechHooks.Reset(); }

    public static IEnumerable<FactionResearchState> All => states.Values;

    static FactionResearchState For(Faction f)
    {
        if (states.TryGetValue(f.id, out var s)) return s;
        s = new FactionResearchState
        {
            factionId = f.id,
            personality = (AIPersonality)((f.id * 7 + 3) % 4),
            preferredRole = Roles[(f.id * 5 + 1) % Roles.Length],
        };
        // Its RACE decides how it makes war (RaceDoctrine, 2026-12-14): the research personality and the
        // ship role follow the race's doctrine, with a little variety in the role between two rivals of one race.
        var doc = RaceDoctrine.For(f);
        if (doc != null)
        {
            s.personality = doc.personality;
            if (doc.roles != null && doc.roles.Length > 0)
                s.preferredRole = doc.roles[(f.id * 3) % Mathf.Min(2, doc.roles.Length)];
        }
        // Everyone starts with the outline's basics, like the player.
        foreach (var t in TechDatabase.All) if (t.starting) s.researched.Add(t.id);
        s.researched.Add(s.personality == AIPersonality.Energy ? "PH_LASER" : s.personality == AIPersonality.Kinetic ? "EN_AUTOCANNON" : "EN_MISSILE");
        TechDatabase.SyncMerged(s.researched);   // merged ids ride with their survivors, as for the player
        states[f.id] = s;
        TechHooks.MarkDirty();   // its in-place ship upgrades (TechHooks) are re-read
        return s;
    }

    public static void Tick(float dtDays)
    {
        if (SystemContext.Galaxy == null) return;
        foreach (var f in FactionManager.All)
        {
            if (f == null || f.relation == FactionRelation.Player || FactionAI.ProfileFor(f) == null) continue;
            var s = For(f);
            int worlds = 0; float income = 0f;
            foreach (var b in SystemContext.AllBodies())
                if (b != null && b.owner == f) { worlds++; income += 1f + b.population / 50f; }
            if (worlds == 0) continue;
            income *= AIDifficulty.EconomyMult(f);   // 2026-12-18b this empire's economy level (AIDifficulty.cs); 1 on Normal

            if (string.IsNullOrEmpty(s.current) || s.researched.Contains(s.current)) Choose(s, f, worlds);
            var t = TechDatabase.Get(s.current);   // null-safe: null when there is nothing left to study
            int focus = t != null ? (int)t.Pool : 0;
            for (int i = 0; i < 3; i++) s.pools[i] += income * dtDays * (i == focus ? 0.6f : 0.2f);
            if (t != null && s.pools[focus] >= t.cost)
            {
                s.pools[focus] -= t.cost;
                s.researched.Add(t.id);
                TechDatabase.SyncMerged(s.researched);
                s.current = null;
                TechHooks.MarkDirty();
            }
        }
    }

    static int Count(FactionResearchState s, TechBranch br)
    {
        int n = 0;
        foreach (var id in s.researched) { var t = TechDatabase.Get(id); if (t != null && !t.deprecated && t.branch == br) n++; }
        return n;
    }

    static void Choose(FactionResearchState s, Faction f, int worlds)
    {
        var doc = RaceDoctrine.For(f);
        // ---- needs, per pool ----
        float eng = 1f + Mathf.Max(0, 4 - Count(s, TechBranch.Hulls)) * 0.3f + Mathf.Max(0, 3 - Count(s, TechBranch.Weapons)) * 0.3f;
        float soc = 1f + Mathf.Max(0, 6 - worlds) * 0.15f + Mathf.Max(0, 2 - Count(s, TechBranch.Logistics)) * 0.25f;
        float phy = 1f + Mathf.Max(0, 2 - Count(s, TechBranch.Sensors)) * 0.35f + Mathf.Max(0, 2 - Count(s, TechBranch.Propulsion)) * 0.2f;
        // A player that has out-teched this rival in hulls pushes it toward Engineering.
        int playerHulls = 0;
        foreach (var t in TechDatabase.InBranch(TechBranch.Hulls)) if (TechManager.IsResearched(t.id)) playerHulls++;
        if (playerHulls > Count(s, TechBranch.Hulls)) eng += 0.4f;

        // ---- personality ----
        switch (s.personality)
        {
            case AIPersonality.Energy: phy *= 1.4f; break;
            case AIPersonality.Kinetic: eng *= 1.4f; break;
            case AIPersonality.Economic: soc *= 1.4f; break;
        }
        // Pools in order of need; a pool with nothing researchable right now hands over to the next, so a
        // prerequisite that lives in another pool can never stall a rival for good.
        var order = new List<(ResearchPool pool, float need)>
        {
            (ResearchPool.Engineering, eng), (ResearchPool.Society, soc), (ResearchPool.Physics, phy)
        };
        order.Sort((x, y) => y.need.CompareTo(x.need));

        // Tech tree v2 (2026-12-10): never a merged node, a secret, or another species' civ tech; never past an
        // exclusive group's cap (two doctrines). A required building is not tracked for rivals, so it is ignored.
        var prof = FactionAI.ProfileFor(f);
        int mySpecies = prof != null ? prof.speciesIndex : -1;
        Tech best = null; ResearchPool chosen = order[0].pool;
        foreach (var (pool, _) in order)
        {
            float bestScore = 0f;
            foreach (var t in TechDatabase.All)
            {
                if (t.Pool != pool || s.researched.Contains(t.id) || t.deprecated || TechManager.IsSecret(t)) continue;
                if (t.species >= 0 && t.species != mySpecies) continue;
                if (!string.IsNullOrEmpty(t.exclusiveGroup) && GroupTaken(s, t) >= TechManager.ExclusiveCap(t.exclusiveGroup)) continue;
                bool ok = true;
                foreach (var p in t.prereqs) if (!s.researched.Contains(p)) { ok = false; break; }
                if (!ok || t.reqSchematics > 0) continue;
                // Its own species' civ techs (TechContentSpecies) are what make it that species: preferred.
                float score = Match(s.personality, t) * (t.species >= 0 ? CivPreference : 1f) / Mathf.Max(20f, t.cost);
                // ...and toward the techs its race's way of war is built on (RaceDoctrine.techLean).
                if (doc != null && doc.Leans(t.id)) score *= RaceDoctrine.TechLeanMult;
                if (score > bestScore) { bestScore = score; best = t; }
            }
            if (best != null) { chosen = pool; break; }
        }
        s.current = best?.id;
        s.lastReason = best == null ? "nothing left to research"
            : $"{chosen} need (eng {eng:0.0} / soc {soc:0.0} / phy {phy:0.0}), {s.personality} personality";
    }

    // Members of t's exclusive group (other than t) this rival has researched.
    static int GroupTaken(FactionResearchState s, Tech t)
    {
        var members = TechDatabase.GroupMembers(t.exclusiveGroup);
        if (members == null) return 0;
        int n = 0;
        foreach (var m in members) if (m != t && s.researched.Contains(m.id)) n++;
        return n;
    }

    static float Match(AIPersonality p, Tech t)
    {
        string id = t.id;
        switch (p)
        {
            case AIPersonality.Energy:
                return id.StartsWith("PH_LASER") || id == "PH_ION" || id == "PH_PLASMA" || id.StartsWith("PH_SHIELD") || id.StartsWith("PH_PWR") ? 2f : 1f;
            case AIPersonality.Kinetic:
                return id == "EN_AUTOCANNON" || id == "EN_RAILGUN" || id == "EN_KINETIC2" || id == "EN_KINETIC3" || id == "EN_GAUSS" || id.StartsWith("EN_ARMOR") ? 2f : 1f;
            case AIPersonality.Economic:
                return id.StartsWith("SO_") || t.branch == TechBranch.Industry || t.branch == TechBranch.Expansion ? 2f : 1f;
            default: return 1f;
        }
    }

    public static bool Has(Faction f, string techId)
        => f != null && states.TryGetValue(f.id, out var s) && s.researched.Contains(techId);

    public static string PreferredRole(Faction f)
        => f != null && states.TryGetValue(f.id, out var s) ? s.preferredRole : "";

    // ---- What a rival's research does for it (read by FactionAI) ----------------------------------
    static int CountOf(Faction f, string prefix)
    {
        if (f == null || !states.TryGetValue(f.id, out var s)) return 0;
        int n = 0;
        foreach (var id in s.researched) if (id.StartsWith(prefix)) n++;
        return n;
    }

    /// Its researched civ techs (Tech.species >= 0) that `pick` accepts — tech tree v2 A4: a civ tech counts
    /// toward the same rival effect as the general techs it resembles.
    static int CivCount(Faction f, System.Func<Tech, bool> pick)
    {
        if (f == null || !states.TryGetValue(f.id, out var s)) return 0;
        int n = 0;
        foreach (var id in s.researched)
        {
            var t = TechDatabase.Get(id);
            if (t != null && t.species >= 0 && !t.deprecated && pick(t)) n++;
        }
        return n;
    }

    /// Power Transmission techs (ids SO_CIVIC*, once Civic Planning) this rival has researched — its city
    /// limits and transmission loss, as for the player — plus civ techs with city limits (United Directorate).
    public static int CivicPlanning(Faction f) => CountOf(f, "SO_CIVIC") + CivCount(f, t => t.capitalRange > 0);
    /// Power Transmission and Logistics Networks let it hold more worlds (+1 each); so do civ techs with city
    /// limits or sharing (United Directorate, Root Networks).
    public static int ExtraWorlds(Faction f) => CountOf(f, "SO_CIVIC") + CountOf(f, "SO_LOGI")
        + CivCount(f, t => t.capitalRange > 0 || t.shareBonus > 0f);
    /// Drives and FTL make it expand sooner (+10% per propulsion tech, up to +60%).
    public static float ExpansionSpeed(Faction f) => 1f + Mathf.Min(0.6f, 0.1f * (CountOf(f, "PH_FTL") + CountOf(f, "PH_THR")));
    /// Terraforming and agriculture grow its people faster (+5% per Expansion tech, up to +50%), and so do civ
    /// techs that grow people or open worlds (growth, world affinity, terraforming, building boosts).
    public static float GrowthMult(Faction f) => 1f + Mathf.Min(0.5f, 0.05f * (CountOf(f, "X") + CountOf(f, "SO_STORAGE")
        + CivCount(f, t => t.popGrowth > 0f || t.affinity != null || t.terraSpeed > 0f || t.buildingBoost.mult > 0f)));

    public static string Summary(Faction f)
    {
        if (f == null || !states.TryGetValue(f.id, out var s)) return "no research yet";
        var cur = TechDatabase.Get(s.current);
        var doc = RaceDoctrine.For(f);
        return (doc != null ? doc.Line(f) + " · " : "") +
               $"{s.personality}, prefers {s.preferredRole} ships · {s.researched.Count} techs · " +
               $"PHY {s.pools[0]:0} SOC {s.pools[1]:0} ENG {s.pools[2]:0} · studying {(cur != null ? cur.name : "nothing")}" +
               (string.IsNullOrEmpty(s.lastReason) ? "" : $" ({s.lastReason})");
    }

    public static List<FactionResearchDTO> Export()
    {
        var l = new List<FactionResearchDTO>();
        foreach (var s in states.Values)
        {
            var d = new FactionResearchDTO { factionId = s.factionId, personality = (int)s.personality, preferredRole = s.preferredRole, current = s.current, lastReason = s.lastReason };
            d.pools.AddRange(s.pools);
            d.researched.AddRange(s.researched);
            l.Add(d);
        }
        return l;
    }

    public static void Import(List<FactionResearchDTO> list)
    {
        Reset();
        if (list == null) return;
        foreach (var d in list)
        {
            var s = new FactionResearchState
            {
                factionId = d.factionId, personality = (AIPersonality)Mathf.Clamp(d.personality, 0, 3),
                preferredRole = d.preferredRole, current = d.current, lastReason = d.lastReason
            };
            for (int i = 0; i < 3 && d.pools != null && i < d.pools.Count; i++) s.pools[i] = d.pools[i];
            if (d.researched != null) foreach (var id in d.researched) if (!string.IsNullOrEmpty(id)) s.researched.Add(id);
            // Tech tree v2 merges (2026-12-10): the same migration as the player's (TechManager.Import) — a merged
            // id brings its survivor, and a merged id being studied becomes its survivor (or nothing, if known).
            TechDatabase.SyncMerged(s.researched);
            var cur = TechDatabase.Get(s.current);
            if (cur != null && cur.deprecated)
            {
                var surv = TechDatabase.Resolve(s.current);
                s.current = surv != null && !surv.deprecated && !s.researched.Contains(surv.id) ? surv.id : null;
                // Rivals pay on completion and Tick doesn't re-check prerequisites: a survivor whose chain this rival
                // lacks (Ion Drives -> Ion Thrusters) is dropped instead, and Choose picks afresh (nothing is lost).
                var st = TechDatabase.Get(s.current);
                if (st != null) foreach (var p in st.prereqs) if (!s.researched.Contains(p)) { s.current = null; break; }
            }
            states[d.factionId] = s;
        }
        TechHooks.MarkDirty();
    }
}
