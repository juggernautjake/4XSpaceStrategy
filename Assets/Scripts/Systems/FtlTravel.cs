using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// FTL TRAVEL (2026-12-10) — how a ship actually crosses between the stars
//
// A trip that leaves the ship's star system (ShipRoster.SystemOf != the destination's system, open space
// between stars included) is decided here, per ship, when UnitManager.SendUnits / SendUnitsToPoint start it:
//
//   METHOD   the order's (ShipOrder.ftl — stamped by UnitManager.Issue: a method the player picked in a menu,
//            else the fastest method EVERY ship of the ordered group can use, so a fleet stays together), and
//            when this ship can't use that, its own fastest. Sublight is always possible.
//   SUBLIGHT one ordinary leg (no plan): inside a detection circle at the ship's speed, between the stars at
//            sublightInterstellarMult of it, never below sublightInterstellarFloor units/day (SublightDays;
//            capped at sublightMaxDays, not the 120-day in-system cap).
//   JUMP     a CHARGE leg (the ship holds still, turned toward its target), then it TELEPORTS — flash at both
//            ends — and finishes as an ordinary arrival (docks at the body, or holds the point).
//   WARP     a CHARGE leg, then a TRANSIT leg straight to the target at warp speed (aimed at where a body will
//            be). In transit the course is COMMITTED: a new order waits (UnitManager.Issue sets ftlDropOut and
//            queues it) until the ship drops out at the end of the leg; Stop All drops out on the spot.
//   HYPERLANE an APPROACH leg (sublight) to the departure gate, then per lane a TRANSIT leg (committed, lane
//            speed) to the arrival gate, and through each junction system an APPROACH leg at lane speed. At the
//            last system the ship parks at the gate and the order continues in-system as normal.
//
// The plan lives on the ship (Unit.ftlMode / ftlPhase / ftlDest / ftlRoute / ftlFromSys / ftlDropOut, saved in
// UnitDTO); each leg is an ordinary Traveling leg (travelFrom / travelTo / travelDuration), so every renderer,
// ETA and save path keeps working. UnitManager.Travel calls OnLegDone when a leg ends with a plan active.
// A ship in flight in a save from before this has no plan and arrives as it always did.
//
// WORMHOLE / FLING: at the bottom (StructureEstimate, BeginStructure, StructureLegDone), over
// Systems/FtlStructures.cs (Wormhole Gates, Fling Beacons, built by Construction Ships).
// ============================================================================================
public static class FtlTravel
{
    public const int PhaseNone = 0, PhaseCharge = 1, PhaseTransit = 2, PhaseApproach = 3;
    /// OnLegDone: the next leg has started / finish as an ordinary arrival / hold position here and take up the queue.
    public const int LegContinue = 0, LegArrive = 1, LegPark = 2;
    /// No FTL leg is shorter than this (days).
    public const float MinTransit = 0.5f;

    static float nextNotify;
    static readonly List<int> scratchRoute = new List<int>();

    // ---- Where -----------------------------------------------------------------------------------

    /// Does a trip between these systems leave one (open space between stars counts; open space to open space
    /// doesn't, and nothing does in a single-system game)?
    public static bool Interstellar(StarSystemData from, StarSystemData to) => SystemContext.Galaxy != null && from != to;

    public static bool IsInterstellar(Unit u, StarSystemData to) => u != null && Interstellar(ShipRoster.SystemOf(u), to);

    static string WhereName(Vector3 p)
    {
        var s = ShipRoster.SystemAt(p);
        return s != null ? s.name : "deep space";
    }

    // ---- Sublight between the stars ----------------------------------------------------------------

    /// Days for a sublight crossing from `from` to `to` at this speed. Inside one system: the ordinary
    /// UnitManager.TravelTime. Otherwise the stretch inside detection circles flies at full speed and the
    /// rest at sublightInterstellarMult of it (at least sublightInterstellarFloor units/day, never faster
    /// than full speed), clamped to [MinTravelSeconds, sublightMaxDays].
    public static float SublightDays(float speed, Vector3 from, Vector3 to)
    {
        var a = ShipRoster.SystemAt(from);
        var b = ShipRoster.SystemAt(to);
        float dist = Vector3.Distance(from, to);
        if (a != null && a == b) return UnitManager.TravelTime(dist, speed);
        float inside = Inside(from, to, a);
        if (b != a) inside += Inside(from, to, b);
        inside = Mathf.Min(inside, dist);
        var bal = DesignBalance.Current;
        float v = Mathf.Max(1f, speed) * UnitManager.EffSpeedScale();
        float vOut = Mathf.Min(v, Mathf.Max(Mathf.Max(0.1f, bal.sublightInterstellarFloor), v * Mathf.Clamp(bal.sublightInterstellarMult, 0.01f, 1f)));
        float days = inside / v + (dist - inside) / vOut;
        return Mathf.Clamp(days, UnitManager.MinTravelSeconds, Mathf.Max(UnitManager.MinTravelSeconds, bal.sublightMaxDays));
    }

    /// Length of the segment p0-p1 inside a system's detection circle (on the galactic plane).
    static float Inside(Vector3 p0, Vector3 p1, StarSystemData s)
    {
        if (s == null) return 0f;
        float r = SystemPresence.DetectionRadius(s);
        if (r <= 0f) return 0f;
        Vector3 c = Hyperlanes.Centre(s);
        float dx = p1.x - p0.x, dz = p1.z - p0.z;
        float fx = p0.x - c.x, fz = p0.z - c.z;
        float qa = dx * dx + dz * dz;
        if (qa < 1e-6f) return 0f;
        float qb = 2f * (fx * dx + fz * dz);
        float qc = fx * fx + fz * fz - r * r;
        float disc = qb * qb - 4f * qa * qc;
        if (disc <= 0f) return 0f;
        float sq = Mathf.Sqrt(disc);
        float t1 = Mathf.Clamp01((-qb - sq) / (2f * qa));
        float t2 = Mathf.Clamp01((-qb + sq) / (2f * qa));
        return Mathf.Max(0f, t2 - t1) * Mathf.Sqrt(qa);
    }

    // ---- Estimates (one ship, one method) ------------------------------------------------------------

    /// Can ship `u` go from `from` to `to` by method `m`, and in how many days (charge included)? `explain`
    /// false builds no strings and allocates nothing — per-frame previews call it.
    public static bool Estimate(Unit u, FtlMethod m, Vector3 from, Vector3 to, bool explain, out float days, out float charge, out string why)
    {
        days = 0f; charge = 0f; why = null;
        if (u == null) return false;
        float speed = u.TravelSpeed;   // x the owner's propulsion research (tech-tree-v2 §2.9)
        if (m == FtlMethod.Sublight) { days = SublightDays(speed, from, to); return true; }
        if (!FtlRules.ShipCan(u, m, explain, out float eff, out why)) return false;
        var fromSys = ShipRoster.SystemAt(from);
        var toSys = ShipRoster.SystemAt(to);
        float dist = Vector3.Distance(from, to);
        switch (m)
        {
            case FtlMethod.Hyperlane:
            {
                if (fromSys == null) { if (explain) why = "hyperlanes start at a star — this ship is in open space"; return false; }
                if (toSys == null) { if (explain) why = "hyperlanes end at a star — that is open space"; return false; }
                if (fromSys == toSys) { if (explain) why = "already in that system"; return false; }
                // Only lanes the OWNER has charted (route research or a Survey Scope scan; rivals their own).
                if (!Hyperlanes.Route(Hyperlanes.IndexOf(fromSys), Hyperlanes.IndexOf(toSys), u.owner, scratchRoute))
                {
                    if (explain) why = $"no charted hyperlane route to {toSys.name} — research the route, or scan with Survey Scopes";
                    return false;
                }
                days = LaneRouteDays(u, eff, speed, from, to, fromSys, scratchRoute);
                return true;
            }
            case FtlMethod.Jump:
            {
                float jr = FtlRules.JumpRange(u, eff);
                if (dist > jr) { if (explain) why = $"out of jump range ({dist:N0} / {jr:N0})"; return false; }
                charge = FtlRules.ChargeDays(u, m, eff);
                days = charge;
                return true;
            }
            case FtlMethod.Warp:
            {
                float wr = FtlRules.WarpRange(u, eff);
                if (dist > wr) { if (explain) why = $"out of warp range ({dist:N0} / {wr:N0})"; return false; }
                charge = FtlRules.ChargeDays(u, m, eff);
                days = charge + Mathf.Max(MinTransit, dist / FtlRules.WarpSpeed(u, eff));
                return true;
            }
            default:
                return StructureEstimate(u, m, from, to, fromSys, toSys, explain, out days, out charge, out why);
        }
    }

    /// A lane route's days: sublight to the first gate, each lane and junction at lane speed, then the
    /// in-system approach from the last arrival gate (as the order will fly it).
    static float LaneRouteDays(Unit u, float eff, float speed, Vector3 from, Vector3 to, StarSystemData fromSys, List<int> route)
    {
        float laneV = FtlRules.LaneSpeed(u, eff);
        var cur = fromSys;
        var first = Hyperlanes.SystemAtIndex(route[0]);
        Vector3 at = Hyperlanes.Gate(fromSys, first);
        float total = UnitManager.TravelTime(Vector3.Distance(from, at), speed);
        for (int i = 0; i < route.Count; i++)
        {
            var next = Hyperlanes.SystemAtIndex(route[i]);
            if (next == null) break;
            if (i > 0)
            {
                Vector3 outGate = Hyperlanes.Gate(cur, next);
                total += Mathf.Max(MinTransit, Vector3.Distance(at, outGate) / laneV);
                at = outGate;
            }
            Vector3 inGate = Hyperlanes.Gate(next, cur);
            total += Mathf.Max(MinTransit, Vector3.Distance(at, inGate) / laneV);
            at = inGate;
            cur = next;
        }
        total += UnitManager.TravelTime(Vector3.Distance(at, to), speed);
        return total;
    }

    // ---- Groups ---------------------------------------------------------------------------------------

    /// Estimate for one ship of a group order: a ship already in the destination's system flies there
    /// in-system whatever the order's method (SendFar keeps it out of the FTL plan), so it counts at sublight.
    static bool MemberEstimate(Unit u, FtlMethod m, Vector3 from, Vector3 to, StarSystemData toSys, bool explain, out float days, out float charge, out string why)
    {
        if (m != FtlMethod.Sublight && !IsInterstellar(u, toSys)) m = FtlMethod.Sublight;
        return Estimate(u, m, from, to, explain, out days, out charge, out why);
    }

    /// Days for the whole group by one method (its slowest ship), or float.MaxValue when any ship can't.
    /// No allocation.
    public static float GroupDays(List<Unit> group, FtlMethod m, Vector3 to)
    {
        var um = UnitManager.Instance;
        if (group == null || um == null) return float.MaxValue;
        float worst = 0f; int n = 0;
        var toSys = ShipRoster.SystemAt(to);
        for (int i = 0; i < group.Count; i++)
        {
            var u = group[i];
            if (u == null) continue;
            if (!MemberEstimate(u, m, um.UnitPos(u), to, toSys, false, out float gd, out _, out _)) return float.MaxValue;
            worst = Mathf.Max(worst, gd); n++;
        }
        return n > 0 ? worst : float.MaxValue;
    }

    /// The method a group order takes when none was picked: the fastest one EVERY ship can use (so the
    /// fleet stays together), else Sublight. `days` = the group's ETA. No allocation (hover previews).
    public static FtlMethod AutoMethod(List<Unit> group, Vector3 to, out float days)
    {
        FtlMethod pick = FtlMethod.Sublight;
        float best = GroupDays(group, FtlMethod.Sublight, to);
        for (int i = 0; i < FtlRules.Methods.Length; i++)
        {
            float gd = GroupDays(group, FtlRules.Methods[i], to);
            if (gd < best) { best = gd; pick = FtlRules.Methods[i]; }
        }
        days = best >= float.MaxValue ? 0f : best;
        return pick;
    }

    /// The longest charge among the group's ships that can use the method — every ship waits for it, so a
    /// fleet jumps / enters warp together (stamped on the order: ShipOrder.ftlCharge).
    public static float GroupCharge(List<Unit> group, FtlMethod m, Vector3 to)
    {
        if (m != FtlMethod.Jump && m != FtlMethod.Warp) return 0f;
        var um = UnitManager.Instance;
        if (group == null || um == null) return 0f;
        float worst = 0f;
        var toSys = ShipRoster.SystemAt(to);
        for (int i = 0; i < group.Count; i++)
        {
            var u = group[i];
            if (u == null) continue;
            if (MemberEstimate(u, m, um.UnitPos(u), to, toSys, false, out _, out float gc, out _)) worst = Mathf.Max(worst, gc);
        }
        return worst;
    }

    /// One way the group could make the trip, for menus.
    public class Choice
    {
        public FtlMethod method;
        public int able, total;
        public float days, charge;   // the slowest able ship
        public string why;           // the first refusal
    }

    /// Sublight, then every FTL method the group's owner has: how many ships can use it, the ETA and why not.
    /// Builds strings — for menus and windows, not per frame.
    public static List<Choice> Choices(List<Unit> group, Vector3 to)
    {
        var list = new List<Choice>();
        var um = UnitManager.Instance;
        if (group == null || group.Count == 0 || um == null) return list;
        Faction owner = group[0] != null ? group[0].owner : null;
        AddChoice(list, group, FtlMethod.Sublight, to, um);
        for (int i = 0; i < FtlRules.Methods.Length; i++)
            if (FtlRules.Owns(owner, FtlRules.Methods[i])) AddChoice(list, group, FtlRules.Methods[i], to, um);
        return list;
    }

    static void AddChoice(List<Choice> list, List<Unit> group, FtlMethod m, Vector3 to, UnitManager um)
    {
        var c = new Choice { method = m };
        var toSys = ShipRoster.SystemAt(to);
        for (int i = 0; i < group.Count; i++)
        {
            var u = group[i];
            if (u == null) continue;
            c.total++;
            if (MemberEstimate(u, m, um.UnitPos(u), to, toSys, true, out float cd, out float cc, out string cw))
            { c.able++; c.days = Mathf.Max(c.days, cd); c.charge = Mathf.Max(c.charge, cc); }
            else if (c.why == null) c.why = cw;
        }
        list.Add(c);
    }

    /// "Jump — charge 4 days" / "Hyperlane — 18 days" / "Sublight — 3 months 4d".
    public static string Label(FtlMethod m, float days, float charge)
    {
        string name = FtlRules.Name(m);
        if (m == FtlMethod.Jump) return $"{name} — charge {GameCalendar.Duration(charge)}, then instant";
        if (m == FtlMethod.Warp) return $"{name} — charge {GameCalendar.Duration(charge)}, {GameCalendar.Duration(days)} in all";
        return $"{name} — {GameCalendar.Duration(days)}";
    }

    /// An explicit method for a group order (menus): the ships that can't use it stay where they are with
    /// their orders untouched, and one message says why. Returns who goes (the same list when everyone can).
    public static List<Unit> SplitFor(List<Unit> group, FtlMethod m, Vector3 to)
    {
        var um = UnitManager.Instance;
        if (group == null || um == null || m == FtlMethod.Sublight) return group;
        List<Unit> go = null;
        int stayed = 0; string first = null;
        for (int i = 0; i < group.Count; i++)
        {
            var u = group[i];
            bool stays = u != null && IsInterstellar(u, ShipRoster.SystemAt(to)) && !Estimate(u, m, um.UnitPos(u), to, false, out _, out _, out _);
            if (stays)
            {
                if (go == null) { go = new List<Unit>(group.Count); for (int k = 0; k < i; k++) go.Add(group[k]); }
                stayed++;
                if (first == null) { Estimate(u, m, um.UnitPos(u), to, true, out _, out _, out string sw); first = $"{u.name}: {sw}"; }
                continue;
            }
            if (go != null) go.Add(u);
        }
        if (go == null) return group;
        Notify(group, $"{FtlRules.Name(m)}: {stayed} ship{(stayed == 1 ? "" : "s")} stayed behind",
            (stayed == 1 ? first : $"{first} (and {stayed - 1} more)") + ". Send them separately — every ship can always go at sublight.");
        return go;
    }

    static void Notify(List<Unit> group, string title, string text)
    {
        if (group == null || Time.unscaledTime < nextNotify) return;
        bool mine = false;
        for (int i = 0; i < group.Count; i++) if (group[i] != null && group[i].owner == FactionManager.Player) { mine = true; break; }
        if (!mine) return;
        nextNotify = Time.unscaledTime + 4f;
        var nm = NotificationManager.Instance;
        if (nm != null) nm.Push(title, text, null, NotifKind.Info);
    }

    // ---- Starting a trip ---------------------------------------------------------------------------

    /// UnitManager.SendUnits / SendUnitsToPoint, for a ship whose trip leaves its system: pick the method
    /// (the order's when this ship can use it, else its fastest) and start the first leg. False = Sublight:
    /// the caller flies the ordinary trip with SublightDays.
    public static bool Begin(UnitManager um, Unit u, CelestialBody target, Vector3 to)
    {
        if (um == null || u == null) return false;
        var order = u.orders.Count > 0 ? u.orders[0] : null;
        int req = order != null ? order.ftl : -1;
        if (req == (int)FtlMethod.Sublight) return false;   // the player chose sublight
        Vector3 from = um.UnitPos(u);
        FtlMethod pick = FtlMethod.Sublight;
        float pickCharge = 0f;
        bool chosen = false;
        if (req > 0 && req <= (int)FtlMethod.Fling && Estimate(u, (FtlMethod)req, from, to, false, out _, out float rc, out _))
        { pick = (FtlMethod)req; pickCharge = rc; chosen = true; }
        if (!chosen)
        {
            Estimate(u, FtlMethod.Sublight, from, to, false, out float bestDays, out _, out _);
            for (int i = 0; i < FtlRules.Methods.Length; i++)
            {
                var m = FtlRules.Methods[i];
                if (Estimate(u, m, from, to, false, out float md, out float mc, out _) && md < bestDays)
                { bestDays = md; pickCharge = mc; pick = m; }
            }
        }
        if (pick == FtlMethod.Sublight) return false;
        // A fleet charges together: the longest charge of the ships ordered with it (Issue stamps it).
        float charge = Mathf.Max(pickCharge, order != null && order.ftl == (int)pick ? order.ftlCharge : 0f);
        switch (pick)
        {
            case FtlMethod.Jump:
            case FtlMethod.Warp:
                StartCharge(u, pick, target, to, from, charge);
                return true;
            case FtlMethod.Hyperlane:
                return StartLanes(u, target, to, from);
            default:
                return BeginStructure(um, u, pick, target, to, from);
        }
    }

    static void StartLeg(Unit u, Vector3 from, Vector3 to, float days, int phase)
    {
        if (u.location != null && u.location.units != null) u.location.units.Remove(u);
        u.location = null;
        u.inSpace = false;
        u.status = UnitStatus.Traveling;
        u.travelFrom = from;
        u.travelTo = to;
        u.travelElapsed = 0f;
        u.travelDuration = Mathf.Max(MinTransit, days);
        u.missionTimer = 0f;
        u.ftlPhase = phase;
    }

    static void StartCharge(Unit u, FtlMethod m, CelestialBody target, Vector3 to, Vector3 from, float days)
    {
        // Held in place, nose toward the target (a hair of travel gives the renderers a heading).
        Vector3 dir = to - from; dir.y = 0f;
        if (dir.sqrMagnitude < 1e-6f) dir = Vector3.forward;
        StartLeg(u, from, from + dir.normalized * 0.05f, days, PhaseCharge);
        u.travelTarget = target;
        u.ftlMode = (int)m;
        u.ftlDest = to;
        u.ftlRoute.Clear();
        u.ftlFromSys = -1;
        u.ftlDropOut = false;
    }

    static bool StartLanes(Unit u, CelestialBody target, Vector3 to, Vector3 from)
    {
        var fromSys = ShipRoster.SystemAt(from);
        var toSys = ShipRoster.SystemAt(to);
        if (fromSys == null || toSys == null) return false;
        if (!Hyperlanes.Route(Hyperlanes.IndexOf(fromSys), Hyperlanes.IndexOf(toSys), u.owner, u.ftlRoute) || u.ftlRoute.Count == 0)
        { u.ftlRoute.Clear(); return false; }
        var next = Hyperlanes.SystemAtIndex(u.ftlRoute[0]);
        Vector3 gate = Hyperlanes.Gate(fromSys, next);
        StartLeg(u, from, gate, UnitManager.TravelTime(Vector3.Distance(from, gate), u.TravelSpeed), PhaseApproach);
        u.travelTarget = target;
        u.ftlMode = (int)FtlMethod.Hyperlane;
        u.ftlDest = to;
        u.ftlFromSys = Hyperlanes.IndexOf(fromSys);
        u.ftlDropOut = false;
        FtlVisuals.RouteOrdered(u);   // a soft highlight sweeps along the route, lane by lane
        return true;
    }

    /// Where a travelling ship is at eased progress `t` of its current leg: on the lane's drawn CURVE while in a
    /// hyperlane (Hyperlanes.LanePoint — the leg runs anchor to anchor, the curve's own ends), else the straight
    /// line. The leg's duration stays the straight distance, so ETAs and costs are unchanged.
    public static Vector3 TravelPoint(Unit u, float t)
    {
        if (u.ftlPhase == PhaseTransit && u.ftlMode == (int)FtlMethod.Hyperlane && u.ftlRoute.Count > 0)
        {
            int lane = Hyperlanes.LaneBetween(u.ftlFromSys, u.ftlRoute[0]);
            if (lane >= 0)
            {
                // A save from before the curves may have a leg that doesn't start on this lane's anchor: straight.
                Vector3 a = Hyperlanes.LanePoint(lane, u.ftlFromSys, 0f);
                if ((a - u.travelFrom).sqrMagnitude < 1f) return Hyperlanes.LanePoint(lane, u.ftlFromSys, t);
            }
        }
        return Vector3.Lerp(u.travelFrom, u.travelTo, t);
    }

    // ---- Legs ending ----------------------------------------------------------------------------------

    /// UnitManager.Travel, when a leg ends while a plan is active (Unit.ftlPhase != 0).
    public static int OnLegDone(UnitManager um, Unit u)
    {
        var mode = (FtlMethod)u.ftlMode;
        Vector3 here = u.travelTo;
        // Ionized (Ion Cannon) while charging or on the way to a gate / beacon / lane: it can't enter FTL now.
        // Hold here; the order re-plans (FtlRules.ShipCan refuses every FTL method, so sublight).
        if ((u.ftlPhase == PhaseCharge || u.ftlPhase == PhaseApproach) && Ionization.Ionized(u)) { Clear(u); return LegPark; }
        switch (mode)
        {
            case FtlMethod.Jump:
            {
                Vector3 dest = u.travelTarget != null ? um.WorldPos(u.travelTarget) : u.ftlDest;
                FtlVisuals.Flash(u.travelFrom, FtlVisuals.JumpColour, u);
                FtlVisuals.Flash(dest, FtlVisuals.JumpColour, u);
                // 2026-12-18 (A5): the close-up jump: space pulls in, a flash, out (SpaceFx.Jump, per FTL method).
                SpaceFx.Jump(FtlMethod.Jump, u.travelFrom, dest - u.travelFrom, false, u);
                SpaceFx.Jump(FtlMethod.Jump, dest, dest - u.travelFrom, true, u);
                u.travelFrom = dest;
                u.travelTo = dest;
                Clear(u);
                return LegArrive;
            }
            case FtlMethod.Warp:
            {
                if (u.ftlPhase == PhaseCharge)
                {
                    float weff = FtlRules.ShipEfficiency(u, FtlMethod.Warp);
                    float wv = FtlRules.WarpSpeed(u, weff);
                    Vector3 aim = u.travelTarget != null ? Intercept(um, u.travelTarget, here, wv) : u.ftlDest;
                    FtlVisuals.Flash(here, FtlVisuals.WarpColour, u);
                    SpaceFx.Jump(FtlMethod.Warp, here, aim - here, false, u);
                    StartLeg(u, here, aim, Vector3.Distance(here, aim) / wv, PhaseTransit);
                    return LegContinue;
                }
                FtlVisuals.Flash(here, FtlVisuals.WarpColour, u);
                SpaceFx.Jump(FtlMethod.Warp, here, here - u.travelFrom, true, u);
                bool drop = u.ftlDropOut;
                Clear(u);
                return drop ? LegPark : LegArrive;
            }
            case FtlMethod.Hyperlane:
                return LaneLegDone(u, here);
            case FtlMethod.Wormhole:
            case FtlMethod.Fling:
                return StructureLegDone(um, u, here);
        }
        Clear(u);
        return LegArrive;
    }

    static int LaneLegDone(Unit u, Vector3 here)
    {
        var cur = Hyperlanes.SystemAtIndex(u.ftlFromSys);
        var next = u.ftlRoute.Count > 0 ? Hyperlanes.SystemAtIndex(u.ftlRoute[0]) : null;
        if (cur == null || next == null) { Clear(u); return LegPark; }
        float leff = FtlRules.ShipEfficiency(u, FtlMethod.Hyperlane);
        float lv = FtlRules.LaneSpeed(u, leff);
        if (u.ftlPhase == PhaseApproach)
        {
            // At the departure gate: into the lane (committed until the far end).
            Vector3 arrive = Hyperlanes.Gate(next, cur);
            FtlVisuals.Flare(here, FtlVisuals.LaneColour, u);
            SpaceFx.Jump(FtlMethod.Hyperlane, here, arrive - here, false, u);   // 2026-12-18: streaks off down the lane
            StartLeg(u, here, arrive, Vector3.Distance(here, arrive) / lv, PhaseTransit);
            return LegContinue;
        }
        // Out of the lane, inside `next`.
        u.ftlRoute.RemoveAt(0);
        u.ftlFromSys = Hyperlanes.IndexOf(next);
        FtlVisuals.Flare(here, FtlVisuals.LaneColour, u);   // a tiny flare at the exit gate; the comet fades
        SpaceFx.Jump(FtlMethod.Hyperlane, here, here - u.travelFrom, true, u);   // 2026-12-18: streaks in off the lane
        if (u.ftlDropOut || u.ftlRoute.Count == 0) { Clear(u); return LegPark; }
        // Through this system's junction to the next departure gate, at lane speed.
        var after = Hyperlanes.SystemAtIndex(u.ftlRoute[0]);
        if (after == null) { Clear(u); return LegPark; }
        Vector3 depart = Hyperlanes.Gate(next, after);
        StartLeg(u, here, depart, Vector3.Distance(here, depart) / lv, PhaseApproach);
        return LegContinue;
    }

    /// Where a moving body will be when a ship at `from` reaches it at this speed.
    static Vector3 Intercept(UnitManager um, CelestialBody b, Vector3 from, float unitsPerDay)
    {
        Vector3 p = um.WorldPos(b);
        var oc = b.visualObject != null ? b.visualObject.GetComponent<OrbitController>() : null;
        if (oc == null) return p;
        float t = Vector3.Distance(from, p) / Mathf.Max(0.01f, unitsPerDay);
        for (int i = 0; i < 3; i++)
        {
            p = oc.PredictWorldPosition(Mathf.Max(MinTransit, t));
            t = Vector3.Distance(from, p) / Mathf.Max(0.01f, unitsPerDay);
        }
        return p;
    }

    /// Forget the plan (StopActivity, arrival, load of a ship that isn't travelling).
    public static void Clear(Unit u)
    {
        if (u == null) return;
        u.ftlMode = 0;
        u.ftlPhase = PhaseNone;
        u.ftlRoute.Clear();
        u.ftlFromSys = -1;
        u.ftlDropOut = false;
    }

    // ---- State --------------------------------------------------------------------------------------

    public static bool Charging(Unit u) => u != null && u.status == UnitStatus.Traveling && u.ftlPhase == PhaseCharge;

    /// In warp or inside a hyperlane: the course can't change until the leg ends.
    public static bool Committed(Unit u) => u != null && u.status == UnitStatus.Traveling && u.ftlPhase == PhaseTransit;

    /// UnitManager.Issue: a fresh order reached a ship that can't turn — it waits for the drop-out.
    public static void MarkDropOut(Unit u)
    {
        if (u == null) return;
        u.ftlDropOut = true;
        if (u.owner != FactionManager.Player || Time.unscaledTime < nextNotify) return;
        nextNotify = Time.unscaledTime + 4f;
        var nm = NotificationManager.Instance;
        bool warp = u.ftlMode == (int)FtlMethod.Warp, fling = u.ftlMode == (int)FtlMethod.Fling;
        if (nm != null)
            nm.Push(warp ? $"{u.name} is in warp" : fling ? $"{u.name} has been flung" : $"{u.name} is in a hyperlane",
                (warp ? "It can't change course until it drops out of warp" : fling ? "It can't steer until the throw ends" : "It can't leave the lane until the next star") +
                " — the new orders start there. Stop All drops it out now.", null, NotifKind.Info);
    }

    /// "Charging", "In warp", "In hyperlane" — ShipRoster.StatusWord for a ship that is Traveling.
    public static string StatusWord(Unit u)
    {
        if (u == null || u.status != UnitStatus.Traveling) return null;
        if (u.ftlPhase == PhaseCharge) return "Charging";
        if (u.ftlPhase == PhaseTransit) return u.ftlMode == (int)FtlMethod.Warp ? "In warp" : u.ftlMode == (int)FtlMethod.Fling ? "Flung" : "In hyperlane";
        if (u.ftlMode == (int)FtlMethod.Hyperlane) return "To hyperlane";
        if (u.ftlMode == (int)FtlMethod.Wormhole) return "To gate";
        if (u.ftlMode == (int)FtlMethod.Fling) return "To beacon";
        return null;
    }

    /// The ship panel's task line while an FTL or interstellar sublight trip is under way, else null.
    public static string TaskText(Unit u)
    {
        if (u == null || u.status != UnitStatus.Traveling) return null;
        float left = Mathf.Max(0f, u.travelDuration - u.travelElapsed);
        string where = u.travelTarget != null ? u.travelTarget.name : WhereName(u.ftlPhase != PhaseNone ? u.ftlDest : u.travelTo);
        var mode = (FtlMethod)u.ftlMode;
        if (u.ftlPhase == PhaseCharge)
            return $"<color=#C9A2FF>Charging {(mode == FtlMethod.Jump ? "Jump Drive" : "Warp Coils")}</color> for {where} ({GameCalendar.Duration(left)} left)";
        if (u.ftlPhase == PhaseTransit && mode == FtlMethod.Warp)
            return $"<color=#7FE6FF>In warp</color> to {where} ({GameCalendar.Duration(left)}) — new orders wait until it drops out; Stop All drops out now";
        if (mode == FtlMethod.Wormhole && u.ftlPhase != PhaseNone)
            return $"<color=#C9A94D>To the Wormhole Gate</color>, bound for {where} ({GameCalendar.Duration(left)})";
        if (mode == FtlMethod.Fling && u.ftlPhase == PhaseApproach)
            return $"<color=#C9A94D>To the Fling Beacon</color>, bound for {where} ({GameCalendar.Duration(left)})";
        if (mode == FtlMethod.Fling && u.ftlPhase == PhaseTransit)
            return $"<color=#C9A94D>Flung</color> to {where} ({GameCalendar.Duration(left)}) — new orders wait until it lands; Stop All stops it now";
        if (mode == FtlMethod.Hyperlane && u.ftlPhase != PhaseNone)
        {
            var nx = u.ftlRoute.Count > 0 ? Hyperlanes.SystemAtIndex(u.ftlRoute[0]) : null;
            string via = nx != null ? nx.name : "?";
            return u.ftlPhase == PhaseTransit
                ? $"<color=#8FB8FF>In hyperlane</color> to {via}, bound for {where} ({GameCalendar.Duration(left)} to the next star; {u.ftlRoute.Count} lane{(u.ftlRoute.Count == 1 ? "" : "s")} left)"
                : $"<color=#8FB8FF>To the hyperlane</color> for {via}, bound for {where} ({GameCalendar.Duration(left)}; {u.ftlRoute.Count} lane{(u.ftlRoute.Count == 1 ? "" : "s")} left)";
        }
        if (u.ftlPhase == PhaseNone && Interstellar(ShipRoster.SystemAt(u.travelFrom), ShipRoster.SystemAt(u.travelTo)))
            return $"<color=#FFB070>Sublight between the stars</color> to {where} ({GameCalendar.Duration(left)})";
        return null;
    }

    // ============================================================================================
    // WORMHOLE GATES AND FLING BEACONS (structures built by Construction Ships — Systems/FtlStructures.cs;
    // only completed structures that aren't being towed count). No drive needed: any ship but a probe or a
    // station, of an owner with the method's tech.
    //   WORMHOLE  the owner has a gate in the ship's system AND in the destination's: an APPROACH leg (sublight)
    //             to the local gate, then the ship steps out of the far gate (flash at both) and the order
    //             carries on in-system from there. Gates gone by then: it holds at the gate and re-plans.
    //   FLING     the owner has a beacon in the ship's system: an APPROACH leg to the beacon, which then pays
    //             FlingCost Energy (player only; refused up front, with the cost, when the stock can't cover
    //             it) and throws the ship in a committed TRANSIT leg at flingSpeed to the target — any
    //             distance, any point.
    // ============================================================================================
    static int FactionOf(Unit u) => u != null && u.owner != null ? u.owner.id : -1;

    /// Energy one ship's fling over this distance costs (FtlStructures.FlingEnergyCost x flingEnergyMult).
    public static int FlingCost(float distance)
        => Mathf.CeilToInt(FtlStructures.FlingEnergyCost(distance, 1) * Mathf.Max(0f, DesignBalance.Current.flingEnergyMult));

    /// x the owner's fling research (TechHooks.FlingSpeedMult, tech-tree-v2 §2.9).
    static float FlingSpeed(Unit u)
        => Mathf.Max(1f, DesignBalance.Current.flingSpeed * FtlRules.SpeedMult(u != null ? FtlRules.LevelOf(u.owner) : 1)
            * TechHooks.FlingSpeedMult(u != null ? u.owner : null));

    static bool StructureEstimate(Unit u, FtlMethod m, Vector3 from, Vector3 to, StarSystemData fromSys, StarSystemData toSys,
                                  bool explain, out float days, out float charge, out string why)
    {
        days = 0f; charge = 0f; why = null;
        int f = FactionOf(u);
        float speed = u.TravelSpeed;   // x the owner's propulsion research (tech-tree-v2 §2.9)
        if (fromSys == null) { if (explain) why = m == FtlMethod.Wormhole ? "gates stand in star systems — this ship is in open space" : "beacons stand in star systems — this ship is in open space"; return false; }
        if (m == FtlMethod.Wormhole)
        {
            if (toSys == null) { if (explain) why = "wormholes end at a gate in a star system — that is open space"; return false; }
            if (toSys == fromSys) { if (explain) why = "already in that system"; return false; }
            if (!FtlStructures.HasGate(fromSys, f)) { if (explain) why = $"no Wormhole Gate of yours in {fromSys.name} (Construction Ships build them)"; return false; }
            if (!FtlStructures.HasGate(toSys, f)) { if (explain) why = $"no Wormhole Gate of yours in {toSys.name} (Construction Ships build them)"; return false; }
            Vector3 g1 = FtlStructures.GatePosition(fromSys, f, from);
            Vector3 g2 = FtlStructures.GatePosition(toSys, f, to);
            days = UnitManager.TravelTime(Vector3.Distance(from, g1), speed) + UnitManager.TravelTime(Vector3.Distance(g2, to), speed);
            return true;
        }
        if (m == FtlMethod.Fling)
        {
            if (!FtlStructures.HasBeacon(fromSys, f)) { if (explain) why = $"no Fling Beacon of yours in {fromSys.name} (Construction Ships build them)"; return false; }
            Vector3 bp = FtlStructures.BeaconPosition(fromSys, f, from);
            float throwDist = Vector3.Distance(bp, to);
            if (u.owner == FactionManager.Player)
            {
                int cost = FlingCost(throwDist);
                if (!PlayerEconomy.CanAfford(0, cost))
                {
                    if (explain) why = $"the fling costs {cost} Energy — you have {Mathf.FloorToInt(PlayerEconomy.Get(ResourceType.Energy))}";
                    return false;
                }
            }
            days = UnitManager.TravelTime(Vector3.Distance(from, bp), speed) + Mathf.Max(MinTransit, throwDist / FlingSpeed(u));
            return true;
        }
        if (explain) why = "unknown method";
        return false;
    }

    static bool BeginStructure(UnitManager um, Unit u, FtlMethod m, CelestialBody target, Vector3 to, Vector3 from)
    {
        var fromSys = ShipRoster.SystemAt(from);
        var toSys = ShipRoster.SystemAt(to);
        int f = FactionOf(u);
        Vector3 site;
        if (m == FtlMethod.Wormhole)
        {
            if (fromSys == null || toSys == null || !FtlStructures.HasGate(fromSys, f)) return false;
            site = FtlStructures.GatePosition(fromSys, f, from);
        }
        else if (m == FtlMethod.Fling)
        {
            if (fromSys == null || !FtlStructures.HasBeacon(fromSys, f)) return false;
            site = FtlStructures.BeaconPosition(fromSys, f, from);
        }
        else return false;
        StartLeg(u, from, site, UnitManager.TravelTime(Vector3.Distance(from, site), u.TravelSpeed), PhaseApproach);
        u.travelTarget = target;
        u.ftlMode = (int)m;
        u.ftlDest = to;
        u.ftlRoute.Clear();
        u.ftlFromSys = Hyperlanes.IndexOf(toSys);   // Wormhole: the far gate's system
        u.ftlDropOut = false;
        return true;
    }

    static int StructureLegDone(UnitManager um, Unit u, Vector3 here)
    {
        var mode = (FtlMethod)u.ftlMode;
        int f = FactionOf(u);
        if (mode == FtlMethod.Wormhole)
        {
            var farSys = Hyperlanes.SystemAtIndex(u.ftlFromSys);
            if (farSys == null || !FtlStructures.HasGate(farSys, f) || !FtlStructures.HasGate(ShipRoster.SystemAt(here), f))
            {
                Clear(u);
                return LegPark;   // a gate is gone: hold here; the order re-plans (another method, or sublight)
            }
            Vector3 exit = FtlStructures.GatePosition(farSys, f, u.ftlDest);
            FtlVisuals.Flash(here, FtlVisuals.WormholeColour, u);
            FtlVisuals.Flash(exit, FtlVisuals.WormholeColour, u);
            SpaceFx.Jump(FtlMethod.Wormhole, here, exit - here, false, u);   // 2026-12-18: the iris, both ends
            SpaceFx.Jump(FtlMethod.Wormhole, exit, exit - here, true, u);
            u.travelFrom = exit;
            u.travelTo = exit;
            Clear(u);
            return LegPark;   // out of the far gate; the order carries on in-system
        }
        if (mode == FtlMethod.Fling)
        {
            if (u.ftlPhase == PhaseApproach)
            {
                Vector3 aim0 = u.travelTarget != null ? um.WorldPos(u.travelTarget) : u.ftlDest;
                if (u.owner == FactionManager.Player)
                {
                    int cost = FlingCost(Vector3.Distance(here, aim0));
                    if (!PlayerEconomy.Spend(0, cost))
                    {
                        var nm = NotificationManager.Instance;
                        if (nm != null) nm.Push($"{u.name} can't be flung", $"The beacon needs {cost} Energy for the throw. The ship holds at the beacon; send it again (or at sublight).", null, NotifKind.Info);
                        u.orders.Clear();
                        Clear(u);
                        return LegPark;
                    }
                }
                float fv = FlingSpeed(u);
                Vector3 aim = u.travelTarget != null ? Intercept(um, u.travelTarget, here, fv) : u.ftlDest;
                FtlVisuals.Flash(here, FtlVisuals.FlingColour, u);
                SpaceFx.Jump(FtlMethod.Fling, here, aim - here, false, u);
                StartLeg(u, here, aim, Vector3.Distance(here, aim) / fv, PhaseTransit);
                return LegContinue;
            }
            FtlVisuals.Flash(here, FtlVisuals.FlingColour, u);
            SpaceFx.Jump(FtlMethod.Fling, here, here - u.travelFrom, true, u);
            bool drop = u.ftlDropOut;
            Clear(u);
            return drop ? LegPark : LegArrive;
        }
        Clear(u);
        return LegPark;
    }
}
