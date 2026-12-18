using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// STANCE AI (2026-12-18 fleet behaviour) — the moves an AGGRESSIVE or EVASIVE stance makes
//
// "...set in Settings or with a fleet behaviour button shown when an owned fleet is selected." [Raptok,
//  docs/decisions-2026-12-18.md item 6] See FleetStance for what each stance means and where it comes from.
//
// SquadronAI moves squadrons by their protocol; this moves ships by their explicit stance, and SquadronAI
// leaves those ships out of its contact reactions (SquadronAI.WithoutStance), so a ship is never ordered by
// both. It works the same way and at the same pace: once a second, through the same UnitManager move entry
// points the player uses (so formation, FTL and hold-position all behave as for any other order), with a
// cooldown so a group does not re-order itself every think and never arrive.
//
//   AGGRESSIVE  close on the nearest hostile the group can see (sensor reach, as SquadronAI) and stop just
//               inside weapons range — CombatManager and CombatFlight take the fight from there.
//   EVASIVE     move away from the nearest hostile the group can see: to its squadron's rally point if one is
//               set, else EvadeRun units straight away from the threat.
//   DEFENSIVE / HOLD FIRE  no moves: they stay on station (CombatFlight flies them back to it after a fight).
//
// Ships are grouped by squadron (and stance), so a squadron given one stance still moves as one formation;
// a ship in no squadron moves on its own. Held ships (CombatOrders.Holding), stations and ships between the
// stars are never moved. Runtime only, nothing saved — the stances themselves are saved (Unit, Fleets).
// ============================================================================================
public class StanceAI : MonoBehaviour
{
    public static StanceAI Instance;

    const float ThinkInterval = 1.0f;     // as SquadronAI
    const float InterceptStandoff = 18f;  // as SquadronAI: inside weapons range, not on top of the target
    const float ReactionCooldown = 6f;    // as SquadronAI
    /// How far an Evasive group runs from what it saw: past the longest gun (CombatManager.MaxEngagementRange 48).
    const float EvadeRun = 60f;

    readonly Dictionary<long, List<Unit>> groups = new Dictionary<long, List<Unit>>();
    readonly Dictionary<long, float> nextReaction = new Dictionary<long, float>();
    readonly List<long> keys = new List<long>();
    readonly Stack<List<Unit>> pool = new Stack<List<Unit>>();
    float thinkIn;

    public static void Create()
    {
        if (Instance != null) return;
        Instance = new GameObject("StanceAI").AddComponent<StanceAI>();
    }

    void Awake() { Instance = this; }

    static readonly PerfSection PerfUpdate = PerfProbe.Section("StanceAI.Update");
    void Update()
    {
        float dt = Time.deltaTime;
        if (dt <= 0f) return;
        thinkIn -= dt;
        if (thinkIn > 0f) return;
        thinkIn = ThinkInterval;

        var um = UnitManager.Instance;
        if (um == null || SystemContext.Galaxy == null) return;
        using var perf = PerfUpdate.Measure();

        // ---- group the ships whose stance moves them ----
        foreach (var k in keys) { var l = groups[k]; l.Clear(); pool.Push(l); }
        groups.Clear(); keys.Clear();

        var units = um.Units;
        for (int i = 0; i < units.Count; i++)
        {
            var u = units[i];
            if (u == null || u.IsDestroyed || u.Info == null || u.Info.isStation) continue;
            var s = FleetStance.Explicit(u);
            if (s != CombatStance.Aggressive && s != CombatStance.Evasive) continue;   // the common case: nothing set
            if (CombatOrders.Holding(u)) continue;                                      // a direct order outranks a stance
            if (u.status == UnitStatus.Traveling && u.ftlPhase != FtlTravel.PhaseNone) continue;   // between the stars

            int g = ControlGroups.GroupOf(u);
            long key = (g >= 1 ? g : 1000L + u.id) * 8 + (int)s;   // squadron (or the lone ship) x stance
            if (!groups.TryGetValue(key, out var list))
            {
                list = pool.Count > 0 ? pool.Pop() : new List<Unit>(8);
                groups[key] = list; keys.Add(key);
            }
            list.Add(u);
        }

        // Cooldowns tick in think steps; forget the ones whose groups are gone.
        for (int i = 0; i < keys.Count; i++)
        {
            long k = keys[i];
            if (nextReaction.TryGetValue(k, out float t)) nextReaction[k] = t - ThinkInterval;
        }
        if (nextReaction.Count > keys.Count * 2 + 16) Prune();

        for (int i = 0; i < keys.Count; i++)
        {
            long k = keys[i];
            if (nextReaction.TryGetValue(k, out float wait) && wait > 0f) continue;
            var members = groups[k];
            var stance = (CombatStance)(k % 8);

            Vector3 centre = SquadronAI.CentreOf(um, members);
            Unit contact = SquadronAI.NearestHostile(um, members, centre, out _);
            if (contact == null) continue;

            bool moved = stance == CombatStance.Aggressive ? Intercept(um, members, centre, contact)
                                                           : Evade(um, members, centre, contact);
            if (moved) nextReaction[k] = ReactionCooldown;
        }
    }

    void Prune()
    {
        var stale = new List<long>();
        foreach (var kv in nextReaction) if (!groups.ContainsKey(kv.Key)) stale.Add(kv.Key);
        foreach (var k in stale) nextReaction.Remove(k);
    }

    /// As SquadronAI.Intercept: leave a group already closing on it alone, else stop just short of the target.
    static bool Intercept(UnitManager um, List<Unit> members, Vector3 from, Unit contact)
    {
        Vector3 target = CombatSpace.PosOf(contact);
        foreach (var u in members)
            if (u.status == UnitStatus.Traveling && Vector3.Distance(u.travelTo, target) < InterceptStandoff * 2f)
                return false;

        Vector3 dir = target - from;
        if (dir.magnitude <= InterceptStandoff) return false;   // already in reach: CombatManager has it
        um.IssueMovePoint(new List<Unit>(members), target - dir.normalized * InterceptStandoff, false);   // a copy: the group lists are pooled
        return true;
    }

    /// Away from the contact: the squadron's rally point if it has one, else straight away from the threat.
    static bool Evade(UnitManager um, List<Unit> members, Vector3 from, Unit contact)
    {
        Vector3 threat = CombatSpace.PosOf(contact);
        int g = ControlGroups.GroupOf(members[0]);
        var o = g >= 1 ? Squadrons.Of(g) : null;

        Vector3 dest;
        if (o != null && o.hasRally) dest = o.rally;
        else
        {
            Vector3 away = from - threat; away.y = 0f;
            if (away.sqrMagnitude < 1e-4f) away = Vector3.forward;
            dest = from + away.normalized * EvadeRun;
        }

        // Already running somewhere further from the threat than here? Let it finish the run.
        foreach (var u in members)
            if (u.status == UnitStatus.Traveling
                && Vector3.Distance(u.travelTo, threat) > Vector3.Distance(from, threat) + 10f)
                return false;

        um.IssueMovePoint(new List<Unit>(members), dest, false);   // a copy: the group lists are pooled
        return true;
    }
}
