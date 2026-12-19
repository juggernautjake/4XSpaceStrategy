using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// RIVAL STRATEGY — what each rival empire builds, settles and sends where (2026-12-19 rival audit)
//
// The play-test (default galaxy, Normal sliders, five years at 5x) found the rivals all but asleep: 0-2
// worlds and 0-6 ships each, 14 units in the whole galaxy. The causes (docs/rival-ai.md):
//   - RivalFleets kept a fixed garrison of 2 + one ship per world, at most 8, one ship every 25 days, and
//     every ship sat docked at a world; nothing else was ever built.
//   - FactionAI colonised by teleport, only planets its race rated at its hardiness or better, and in a
//     small galaxy there were none; with no candidate the clock just reset.
//   - Raids went only at the player, only from Enemy empires; the rest of the galaxy never moved.
//
// This layer is the empire's strategic mind, one decision pass per empire every ThinkDays game days
// (staggered: at most one empire thinks per tick). Its pieces:
//
//   BUDGET    build points a day from the empire's economy: EconomyMult x (0.35 + 0.15/world + 0.003/pop).
//             A hull costs its build time (UnitInfo.buildTime) x its race's yard time and cost
//             (RaceMilitary.buildTime, .cost). Ships launch at the capital (the most populous world).
//   COLONIES  FactionAI's expansion clock says when it wants a colony (ColonyDue); this builds a Colony Ship
//             and flies it to FactionAI.PickColonyTarget (a charted system, near ones first). On arrival
//             the ship is spent and the world settled. People gate it: one colony per 30 population.
//   SCOUTS    1-2 survey ships chart systems (the target list only holds charted systems: its own, the
//             nearest 2-4 to each of them, and what scouts have visited).
//   FLEET     warships up to (4 + 3/world + pop/60) x aggression (AIDifficulty.FleetSizeMult) x race doctrine.
//   POSTURE   guards at the capital (40% of the fleet, at least 2) and one per colony when it can spare
//             them; the rest PATROL the empire's worlds in rotation, and every guard and patrol turns to a
//             world with hostile warships in its system. Posts are RivalTactics', so the race still fights
//             its own way and goes home to resupply (FleetSupply) as before.
//   WAR       war-bands are RivalTactics.TryRaid's, now aimed at the weaker hostile neighbour — the player
//             (after the raid grace) or an empire on the other side — and a band that holds a rival world
//             unopposed takes it (Conquest.Conquer).
//   STATIONS  a Battle Station over the capital after the first year; a Supply Station at the capital
//             with 3+ worlds; a Battle Station over each colony of 40+ people after the second year.
//
// Uses only UnitManager's public order methods (CreateUnit, IssueMove, RemoveUnit) so a command layer that
// wraps them still sees every rival order. Runtime-only state (missions, budgets, charts, the decision log):
// after a load each empire starts a fresh plan and its colony ships / scouts are re-tasked on the next think.
// RivalAudit.Report() prints every plan; RivalAudit.Simulate(days) runs the clocks headless.
// ============================================================================================
public static class RivalStrategy
{
    public static bool Enabled = true;

    // ---- tuning ----
    const float ThinkDays = 3f;
    const float PatrolDays = 20f;
    const int LogSize = 10;
    const float PopPerColony = 30f;        // the empire's people per world it may try to hold
    const float StationAfterDays = 360f;   // first Battle Station
    const float ColonyStationAfterDays = 720f;
    const float MissionTimeoutDays = 720f; // a colony ship that has not arrived by then is re-tasked

    public enum Role { War, Colony, Scout, Station, Other }

    public class Plan
    {
        public Faction f;
        public float budget, income, thinkIn, patrolIn;
        public int colonyDue, wantWar, wantScouts, patrolTurn;
        public string goal = "Settling in";
        public bool saving;
        public readonly List<string> log = new List<string>();
        public readonly Dictionary<Unit, CelestialBody> colonists = new Dictionary<Unit, CelestialBody>();
        public readonly Dictionary<Unit, float> missionAge = new Dictionary<Unit, float>();
        public readonly Dictionary<Unit, StarSystemData> scouting = new Dictionary<Unit, StarSystemData>();
        public readonly HashSet<StarSystemData> charted = new HashSet<StarSystemData>();
        public readonly HashSet<StarSystemData> known = new HashSet<StarSystemData>();
        public int built, settled, lostColonyShips;
    }

    static readonly Dictionary<int, Plan> plans = new Dictionary<int, Plan>();
    static int rr;   // round-robin start for the staggered think

    static readonly PerfSection PerfThink = PerfProbe.Section("Rival.Strategy");

    public static void Reset() { plans.Clear(); rr = 0; }

    public static Plan PlanOf(Faction f)
    {
        if (f == null) return null;
        if (plans.TryGetValue(f.id, out var p)) return p;
        p = new Plan { f = f, thinkIn = (f.id * 0.7f) % ThinkDays, patrolIn = PatrolDays * (0.5f + 0.1f * f.id) };
        plans[f.id] = p;
        return p;
    }

    // ============================================================================================
    // CLASSIFYING SHIPS AND SIDES
    // ============================================================================================
    public static Role RoleOf(Unit u)
    {
        if (u == null || u.Info == null) return Role.Other;
        if (u.Info.isStation) return Role.Station;
        switch (u.type)
        {
            case UnitType.ColonyShip: return Role.Colony;
            case UnitType.Scout: case UnitType.ScoutII: case UnitType.ScoutIII: case UnitType.Explorer:
            case UnitType.Probe: case UnitType.ResearchShip: case UnitType.ResearchShipII:
            case UnitType.ResearchShipIII: case UnitType.ScienceVessel:
                return Role.Scout;
            case UnitType.Miner: case UnitType.Transport: case UnitType.Terraformer: case UnitType.ConstructionShip:
                return Role.Other;
        }
        return u.BaseAttack > 0 ? Role.War : Role.Other;
    }

    /// A rival's colony ship or survey ship: flown by this layer, never by RivalTactics or a war-band.
    public static bool IsCivilian(Unit u)
    {
        if (u == null || u.owner == null || u.owner == FactionManager.Player) return false;
        var r = RoleOf(u);
        return r == Role.Colony || r == Role.Scout;
    }

    /// Are these two empires at war? The sides CombatManager.AreHostile fights on: the player and its allies
    /// against the Enemy empires; neutrals fight nobody.
    public static bool FactionsHostile(Faction a, Faction b)
    {
        if (a == null || b == null || a == b) return false;
        bool aSide = a.relation == FactionRelation.Player || a.relation == FactionRelation.Ally;
        bool bSide = b.relation == FactionRelation.Player || b.relation == FactionRelation.Ally;
        return (aSide && b.relation == FactionRelation.Enemy) || (a.relation == FactionRelation.Enemy && bSide);
    }

    /// Record a decision in the empire's log (RivalAudit.Report shows the last few).
    public static void Note(Faction f, string what)
    {
        if (f == null || FactionAI.ProfileFor(f) == null) return;
        var p = PlanOf(f);
        p.log.Add($"{GameCalendar.Short()}  {what}");
        if (p.log.Count > LogSize) p.log.RemoveAt(0);
    }

    /// FactionAI's expansion clock: this empire wants another colony.
    public static void ColonyDue(Faction f)
    {
        var p = PlanOf(f);
        if (p != null) p.colonyDue = Mathf.Min(p.colonyDue + 1, 2);
    }

    // ============================================================================================
    // THE TICK (game days, from RivalFleets.Tick)
    // ============================================================================================
    /// `maxThinks`: how many empires may take a decision pass this call (1 in play, to stagger the cost;
    /// RivalAudit.Simulate lets every due empire think).
    public static void Tick(float dtDays, int maxThinks = 1)
    {
        if (!Enabled || dtDays <= 0f) return;
        var um = UnitManager.Instance;
        if (um == null || SystemContext.Galaxy == null) return;

        var all = FactionManager.All;
        int n = all.Count;
        int thoughts = 0, start = rr;
        for (int k = 0; k < n; k++)
        {
            var f = all[(start + k) % n];
            if (f == null || f.relation == FactionRelation.Player || FactionAI.ProfileFor(f) == null) continue;
            var p = PlanOf(f);
            p.budget += p.income * dtDays;
            p.thinkIn -= dtDays;
            p.patrolIn -= dtDays;
            foreach (var u in p.colonists.Keys) if (u != null) { p.missionAge.TryGetValue(u, out float a); p.missionAge[u] = a + dtDays; }
            // STAGGERED: one empire's think per tick; the others keep their clocks and go next frame.
            if (thoughts < maxThinks && p.thinkIn <= 0f)
            {
                thoughts++;
                p.thinkIn = ThinkDays;
                rr = (start + k + 1) % n;   // the next tick starts after the last empire that thought
                using (PerfThink.Measure()) Think(um, p);
            }
        }
    }

    // ---- what an empire holds ----
    class Census
    {
        public readonly List<CelestialBody> worlds = new List<CelestialBody>();
        public readonly List<Unit> war = new List<Unit>(), colony = new List<Unit>(), scouts = new List<Unit>(), stations = new List<Unit>();
        public CelestialBody capital;
        public int pop;
    }

    static Census Count(UnitManager um, Faction f)
    {
        var c = new Census();
        foreach (var b in SystemContext.AllBodies())
        {
            if (b == null || b.owner != f || !b.settled) continue;
            c.worlds.Add(b);
            c.pop += b.population;
            if (c.capital == null || b.population > c.capital.population) c.capital = b;
        }
        foreach (var u in um.Units)
        {
            if (u == null || u.owner != f || u.IsDestroyed) continue;
            switch (RoleOf(u))
            {
                case Role.War: c.war.Add(u); break;
                case Role.Colony: c.colony.Add(u); break;
                case Role.Scout: c.scouts.Add(u); break;
                case Role.Station: c.stations.Add(u); break;
            }
        }
        return c;
    }

    public static int WantWarships(Faction f, int worlds, int pop)
    {
        float want = (4f + 3f * worlds + pop / 60f) * AIDifficulty.FleetSizeMult(f);
        var doc = RaceDoctrine.For(f);
        if (doc != null) want *= doc.GarrisonMult(f);
        want /= Mathf.Max(0.5f, RaceMilitary.Of(f).cost);   // cheap hulls: more of them
        return Mathf.Clamp(Mathf.RoundToInt(want), 3, 48);
    }

    public static float Income(Faction f, int worlds, int pop)
        => AIDifficulty.EconomyMult(f) * (0.35f + 0.15f * worlds + 0.003f * pop);

    static float CostOf(Faction f, UnitType t)
    {
        var info = UnitDatabase.Get(t);
        var rm = RaceMilitary.Of(f);
        return Mathf.Max(4f, (info != null ? info.buildTime : 20f) * Mathf.Max(0.3f, rm.buildTime) * Mathf.Max(0.3f, rm.cost));
    }

    // ============================================================================================
    // ONE DECISION PASS
    // ============================================================================================
    static void Think(UnitManager um, Plan p)
    {
        var f = p.f;
        var c = Count(um, f);
        p.income = c.worlds.Count > 0 ? Income(f, c.worlds.Count, c.pop) : 0f;
        if (c.worlds.Count == 0 || c.capital == null) { p.goal = c.war.Count > 0 ? "Remnant fleet, no worlds" : "Gone"; return; }

        Chart(p, c);
        RunColonists(um, p, c);
        RunScouts(um, p, c);

        p.wantWar = WantWarships(f, c.worlds.Count, c.pop);
        var prof = FactionAI.ProfileFor(f);
        p.wantScouts = (prof != null && prof.expansionism > 0.6f) || SystemContext.Galaxy.systems.Count > 8 ? 2 : 1;
        if (p.charted.Count >= SystemContext.Galaxy.systems.Count) p.wantScouts = 1;   // everything charted: one to keep watch

        // ---- spend: up to two purchases a pass, in priority order ----
        p.saving = false;
        for (int buy = 0; buy < 2; buy++)
            if (!Purchase(um, p, c)) break;

        Posture(um, p, c);
        p.goal = Goal(p, c);
    }

    /// Try to buy the most pressing thing. False when nothing was bought (saving up, or nothing wanted).
    static bool Purchase(UnitManager um, Plan p, Census c)
    {
        var f = p.f;
        int inFlight = 0;
        foreach (var kv in p.colonists) if (kv.Key != null && !kv.Key.IsDestroyed && kv.Value != null) inFlight++;
        var prof = FactionAI.ProfileFor(f);

        // 1. A minimum guard.
        if (c.war.Count < 2) return BuyWarship(um, p, c, "a minimum guard");

        // 2. A colony, when the expansion clock asks and the empire has the people for it.
        int maxFlight = prof != null && prof.expansionism > 0.6f ? 2 : 1;
        int heldOrHeading = c.worlds.Count + inFlight;
        if (p.colonyDue > 0 && inFlight < maxFlight && heldOrHeading < FactionAI.MaxWorlds(f)
            && c.pop >= PopPerColony * heldOrHeading)
        {
            var exclude = new HashSet<CelestialBody>();
            foreach (var t in p.colonists.Values) if (t != null) exclude.Add(t);
            var target = FactionAI.PickColonyTarget(f, exclude, p.known, um.WorldPos(c.capital));
            // Nowhere it knows of: the request stands while its survey ships chart further (asked each think).
            if (target != null)
            {
                float cost = CostOf(f, UnitType.ColonyShip);
                if (p.budget < cost) { p.saving = true; return false; }   // save for it; only the guard comes first
                p.budget -= cost;
                var ship = Launch(um, f, UnitType.ColonyShip, c.capital);
                p.colonists[ship] = target;
                p.missionAge[ship] = 0f;
                p.colonyDue--;
                c.colony.Add(ship);
                um.IssueMove(new List<Unit>(1) { ship }, target, false);
                Note(f, $"colony ship launched for {target.name} ({target.system?.name})");
                return true;
            }
        }

        // 3. Survey ships.
        if (c.scouts.Count < p.wantScouts)
        {
            float cost = CostOf(f, UnitType.Scout);
            if (p.budget < cost) return false;
            p.budget -= cost;
            var s = Launch(um, f, UnitType.Scout, c.capital);
            c.scouts.Add(s);
            Note(f, "survey ship launched");
            return true;
        }

        // 4. The war fleet.
        if (c.war.Count < p.wantWar) return BuyWarship(um, p, c, null);

        // 5. Stations.
        double day = GameCalendar.TotalDays;
        var stationAt = StationSite(c, day, out UnitType st);
        if (stationAt != null)
        {
            float cost = CostOf(f, st) * 1.5f;
            if (p.budget < cost) return false;
            p.budget -= cost;
            var u = Launch(um, f, st, stationAt);
            c.stations.Add(u);
            Note(f, $"{UnitDatabase.Get(st).name} anchored over {stationAt.name}");
            return true;
        }
        // Nothing wanted: the budget is capped so a quiet empire cannot bank a sudden armada.
        p.budget = Mathf.Min(p.budget, 120f);
        return false;
    }

    static bool BuyWarship(UnitManager um, Plan p, Census c, string why)
    {
        var type = RivalFleets.PickWarship(p.f);
        float cost = CostOf(p.f, type);
        if (p.budget < cost) return false;
        p.budget -= cost;
        // Launched at the capital, or where the fleet is thinnest when the capital is well guarded.
        var at = c.capital;
        var u = Launch(um, p.f, type, at);
        bool first = c.war.Count == 0;
        c.war.Add(u);
        if (first) RivalFleets.WarnArming(p.f);
        if (why != null || c.war.Count % 5 == 0) Note(p.f, $"{UnitDatabase.Get(type).name} built ({c.war.Count}/{p.wantWar} warships{(why != null ? ", " + why : "")})");
        return true;
    }

    static Unit Launch(UnitManager um, Faction f, UnitType type, CelestialBody at)
    {
        var u = um.CreateUnit(type, f, at);
        RivalFleets.Launched(u);
        PlanOf(f).built++;
        return u;
    }

    static CelestialBody StationSite(Census c, double day, out UnitType type)
    {
        type = UnitType.BattleStation;
        if (day < StationAfterDays) return null;
        int battleAtCap = 0, supply = 0;
        var guarded = new HashSet<CelestialBody>();
        foreach (var s in c.stations)
        {
            if (s.location != null && s.type == UnitType.BattleStation) guarded.Add(s.location);
            if (s.location == c.capital && s.type == UnitType.BattleStation) battleAtCap++;
            if (s.type == UnitType.SupplyStation) supply++;
        }
        if (c.stations.Count >= 1 + c.worlds.Count / 2 + 1) return null;
        if (battleAtCap == 0) return c.capital;
        if (supply == 0 && c.worlds.Count >= 3) { type = UnitType.SupplyStation; return c.capital; }
        if (day < ColonyStationAfterDays) return null;
        foreach (var w in c.worlds)
            if (w != c.capital && w.population >= 40 && !guarded.Contains(w)) return w;
        return null;
    }

    // ============================================================================================
    // CHARTS: which systems the empire knows to settle
    // ============================================================================================
    static void Chart(Plan p, Census c)
    {
        var g = SystemContext.Galaxy;
        p.known.Clear();
        var prof = FactionAI.ProfileFor(p.f);
        int near = 2 + Mathf.RoundToInt((prof != null ? prof.expansionism : 0.5f) * 2f);
        var own = new HashSet<StarSystemData>();
        foreach (var w in c.worlds) if (w.system != null) own.Add(w.system);
        var sorted = new List<StarSystemData>();
        foreach (var sys in own)
        {
            p.known.Add(sys);
            p.charted.Add(sys);
            sorted.Clear();
            foreach (var o in g.systems) if (o != null && o != sys) sorted.Add(o);
            var from = sys.galaxyPosition;
            sorted.Sort((a, b) => (a.galaxyPosition - from).sqrMagnitude.CompareTo((b.galaxyPosition - from).sqrMagnitude));
            for (int i = 0; i < Mathf.Min(near, sorted.Count); i++) p.known.Add(sorted[i]);
        }
        foreach (var s in p.charted) p.known.Add(s);
    }

    // ============================================================================================
    // COLONY SHIPS
    // ============================================================================================
    static void RunColonists(UnitManager um, Plan p, Census c)
    {
        var f = p.f;
        var species = FactionAI.SpeciesOf(f);
        // Ships it holds without a mission (after a load, or a target lost) get one, or wait at the capital.
        foreach (var u in c.colony) if (!p.colonists.ContainsKey(u)) { p.colonists[u] = null; p.missionAge[u] = 0f; }

        var done = new List<Unit>();
        var keys = new List<Unit>(p.colonists.Keys);
        foreach (var u in keys)
        {
            var target = p.colonists[u];
            if (u == null || u.IsDestroyed || !c.colony.Contains(u))
            {
                if (target != null) { p.lostColonyShips++; Note(f, $"colony ship for {target.name} lost"); }
                done.Add(u);
                continue;
            }
            p.missionAge.TryGetValue(u, out float age);
            // Target taken by someone else, or the ship is idle with nowhere to go: find another.
            if (target == null || !FactionAI.CanSettle(target) || age > MissionTimeoutDays)
            {
                var exclude = new HashSet<CelestialBody>();
                foreach (var t in p.colonists.Values) if (t != null && t != target) exclude.Add(t);
                var next = FactionAI.PickColonyTarget(f, exclude, p.known, um.WorldPos(c.capital));
                p.colonists[u] = next;
                p.missionAge[u] = 0f;
                if (next != null)
                {
                    um.IssueMove(new List<Unit>(1) { u }, next, false);
                    if (target != null) Note(f, $"colony ship re-tasked from {target.name} to {next.name}");
                }
                continue;
            }
            // Arrived: the ship is spent and the colony founded.
            if (u.location == target && u.status != UnitStatus.Traveling)
            {
                FactionAI.Settle(target, f, species, false);
                um.RemoveUnit(u);
                p.settled++;
                done.Add(u);
                Note(f, $"founded a colony on {target.name} ({target.system?.name})");
                continue;
            }
            // Idle somewhere else (an order dropped, a load): send it again.
            if (u.status == UnitStatus.Idle && u.orders.Count == 0) um.IssueMove(new List<Unit>(1) { u }, target, false);
        }
        foreach (var u in done) { p.colonists.Remove(u); p.missionAge.Remove(u); }
    }

    // ============================================================================================
    // SURVEY SHIPS: chart the nearest uncharted system, then keep watch over the rest
    // ============================================================================================
    static void RunScouts(UnitManager um, Plan p, Census c)
    {
        var g = SystemContext.Galaxy;
        foreach (var u in c.scouts)
        {
            p.scouting.TryGetValue(u, out var goingTo);
            var here = u.location != null ? u.location.system : null;
            if (goingTo != null && here == goingTo && u.status != UnitStatus.Traveling)
            {
                if (p.charted.Add(goingTo)) Note(p.f, $"charted {goingTo.name}");
                goingTo = null;
            }
            if (goingTo != null && (u.status == UnitStatus.Traveling || u.orders.Count > 0)) continue;

            // Low on crew supply: home first (a scout's supply clock is FleetSupply's like anyone's).
            if (FleetSupply.Uses(u) && FleetSupply.Crew(u) < 0.3f && u.location != c.capital)
            {
                p.scouting[u] = c.capital.system;
                um.IssueMove(new List<Unit>(1) { u }, c.capital, false);
                continue;
            }

            Vector3 from = um.UnitPos(u);
            StarSystemData best = null; float bestD = float.MaxValue;
            foreach (var sys in g.systems)
            {
                if (sys == null || sys == here || sys.bodies == null || sys.bodies.Count == 0) continue;
                bool taken = false;
                foreach (var kv in p.scouting) if (kv.Key != u && kv.Value == sys) { taken = true; break; }
                if (taken) continue;
                float d = (sys.galaxyPosition - from).sqrMagnitude;
                if (p.charted.Contains(sys)) d = d * 4f + 1e7f * Random.value;   // re-visit charted systems at random
                if (d < bestD) { bestD = d; best = sys; }
            }
            if (best == null) continue;
            CelestialBody dest = null;
            foreach (var b in best.bodies) if (b != null && !VisibilityService.HiddenInWorld(b)) { dest = b; break; }
            if (dest == null) continue;
            p.scouting[u] = best;
            um.IssueMove(new List<Unit>(1) { u }, dest, false);
        }
        // Forget dead scouts.
        if (p.scouting.Count > c.scouts.Count)
        {
            var gone = new List<Unit>();
            foreach (var kv in p.scouting) if (kv.Key == null || kv.Key.IsDestroyed || !c.scouts.Contains(kv.Key)) gone.Add(kv.Key);
            foreach (var u in gone) p.scouting.Remove(u);
        }
    }

    // ============================================================================================
    // POSTURE: guards, patrols, and turning out for a threat
    // ============================================================================================
    static void Posture(UnitManager um, Plan p, Census c)
    {
        var f = p.f;
        // Free warships: not raiding or withdrawing (RivalTactics owns those), sorted for stable duty.
        var free = new List<Unit>();
        foreach (var u in c.war) if (!RivalTactics.IsBusy(u)) free.Add(u);
        if (free.Count == 0) return;
        free.Sort((a, b) => a.id.CompareTo(b.id));

        // A THREAT: hostile warships in a system it holds. Every patrol, and half the guards, turn out.
        CelestialBody threatened = null; float threat = 0f;
        foreach (var u in um.Units)
        {
            if (u == null || u.IsDestroyed || u.owner == null || u.EffectiveAttack <= 0 || !FactionsHostile(f, u.owner)) continue;
            var sys = ShipRoster.SystemAt(um.UnitPos(u));
            if (sys == null) continue;
            foreach (var w in c.worlds)
                if (w.system == sys) { threat += u.EffectiveAttack; if (threatened == null || w.population > threatened.population) threatened = w; }
        }

        int guardsCap = Mathf.Max(2, Mathf.CeilToInt(free.Count * 0.4f));
        int colonyGuards = free.Count - guardsCap >= c.worlds.Count - 1 + 2 ? 1 : 0;
        var colonies = new List<CelestialBody>();
        foreach (var w in c.worlds) if (w != c.capital) colonies.Add(w);

        bool rotate = p.patrolIn <= 0f;
        if (rotate) { p.patrolIn = PatrolDays; p.patrolTurn++; }
        int i = 0;
        foreach (var u in free)
        {
            CelestialBody duty;
            if (i < guardsCap) duty = threatened != null && i % 2 == 1 ? threatened : c.capital;
            else if (colonyGuards > 0 && i - guardsCap < colonies.Count) duty = threatened ?? colonies[i - guardsCap];
            else
            {
                // Patrol: walk the empire's worlds in turn, one stop per PatrolDays.
                if (threatened != null) duty = threatened;
                else if (!rotate) { i++; continue; }   // keep its current stop until the next rotation
                else duty = c.worlds[(p.patrolTurn + i) % c.worlds.Count];
            }
            i++;
            if (duty == null) continue;
            var post = RivalTactics.PostWorld(u);
            if (post == duty && (u.location == duty || u.status == UnitStatus.Traveling)) continue;
            // Mid-crossing ships keep going; RivalTactics only re-posts ships that are free to turn.
            if (u.status == UnitStatus.Traveling && u.location == null && post == duty) continue;
            // Low supply: RivalTactics is already taking it home (IsBusy); a ship at its post refills there.
            RivalTactics.SetPost(u, duty);
        }
        if (threatened != null && threat > 0f && rotate) Note(f, $"fleet turned out to defend {threatened.name}");
    }

    static string Goal(Plan p, Census c)
    {
        string raid = RivalTactics.RaidTargetOf(p.f);
        if (raid != null) return "War: band out against " + raid;
        foreach (var kv in p.colonists)
            if (kv.Value != null && kv.Key != null && !kv.Key.IsDestroyed) return $"Expanding: colony ship bound for {kv.Value.name}";
        if (p.saving) return $"Saving for a colony ship ({p.budget:0}/{CostOf(p.f, UnitType.ColonyShip):0})";
        if (c.war.Count < p.wantWar) return $"Building the fleet ({c.war.Count}/{p.wantWar})";
        if (p.colonyDue > 0) return "Looking for a world to settle";
        return "Consolidating: fleet at strength, patrolling";
    }

    // ---- for RivalAudit ----
    public static string Describe(Faction f, out string decisions)
    {
        decisions = "";
        if (f == null || !plans.TryGetValue(f.id, out var p)) return "no plan yet";
        decisions = p.log.Count == 0 ? "  (none yet)" : "  " + string.Join("\n  ", p.log);
        int flying = 0;
        foreach (var kv in p.colonists) if (kv.Value != null) flying++;
        return $"goal: {p.goal}\n  budget {p.budget:0.0} (+{p.income:0.00}/day) · fleet target {p.wantWar} · colonies wanted {p.colonyDue} · " +
               $"colony ships flying {flying} · charted {p.charted.Count}/{SystemContext.Galaxy?.systems.Count} · " +
               $"built {p.built}, settled {p.settled}, colony ships lost {p.lostColonyShips}";
    }
}
