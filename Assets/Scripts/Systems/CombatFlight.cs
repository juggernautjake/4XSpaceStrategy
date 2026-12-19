using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// COMBAT FLIGHT (2026-12-14 flight model) — a pilot in every warship in a fight
//
// "Really work on flight pathing and patterns based on where the thrusters are on ships … a realistic but
// sci-fi space battle feeling. The manoeuvres should make sense with the physics and build of the ships,
// and they should feel cool. It should feel like a real pilot is operating the ship."
//
// Until now a ship in a fight sat at its station (an orbit slot, a parking spot) and drew a small evasive
// weave around it. Where it pointed was decided only when it was idle in open space. Fights were two
// clouds of hulls trading fire from wherever the move orders had left them.
//
// Now, while a ship is in a fight (CombatManager.InCombat), a PILOT flies it, and the drawn hull, the
// position combat aims at (CombatSpace.PosOf), the velocity the gunnery leads (UnitModelRenderer.VelocityOf)
// and the heading its firing arcs are measured against (CombatManager.UpdateHeading) all come from here.
// It is the TACTICAL layer: orders and doctrine (the player, SquadronAI, RivalTactics) still decide where a
// ship's STATION is (its anchor: the sim marker plus the slot it was drawn at); the pilot flies the fight
// around that station, never further than its tether, and flies back to it when the fight is over.
//
// ---- THE PHYSICS (Integrate) — Newtonian-flavoured, arcade-readable --------------------------------
//
// Position, velocity, heading, yaw rate. Thrust only goes where the drives point (ShipHandling):
//   * the MAIN drive pushes along the bow (rotated by the hull's crab if its drives sit off the centre
//     line), RETRO pushes astern, side jets push port / starboard, dorsal / ventral jets up / down — each
//     with its own limit, from the drives this hull actually carries;
//   * the nose turns at the hull's yaw rate each way, and the rate itself takes time to build (turn
//     acceleration from the RCS lever arm) — so the nose LEADS a course change and then the ship follows;
//   * what the pilot wants is an acceleration; whatever the jets on the current heading cannot supply is
//     "unmet", and the more is unmet the more the pilot swings the nose toward the burn. That one rule is
//     where flip-and-burn, wide loops and side-slips all come from: a hull with no retro that must stop
//     turns round and burns; a hull with good RCS slides sideways with its guns still on the target.
//   * arcade guard-rails: a speed cap, a mild damping of sideways drift the pilot did not ask for, and an
//     arrive controller (never faster than it can stop from) — so everything always converges.
//
// ---- THE PILOT (Decide, every DecideEvery s; Command, every frame) --------------------------------------
//
// Manoeuvres, picked from the hull's guns (where they point: FiringArcs per mount), its handling and its
// race (RaceDoctrine for rivals' stance, PilotStyle for everyone's flying):
//
//   ATTACK RUN   fast, forward-gunned (or agile) hulls: approach (afterburner on entry), strafing pass
//                with the nose on the target, extend out past it, then come about — a FLIP with good RCS,
//                a wide loop without — and go again. Wingmen of a disciplined race fly the lead's run in
//                echelon. Pyrothians make it a head-on RAM run; Aquarii SWIRL (always curl the same way).
//   BROADSIDE    side-battery hulls circle the target with the battery facing it; Terran wingmen follow
//                their lead round the same circle in line astern.
//   STANDOFF     spinal-weapon (and slow forward-gunned) hulls: keel on the target, hold at range, slide
//                sideways on RCS to dodge without losing the bearing.
//   KITE         out-ranging hulls with aft / turret guns or good retro: keep just outside the enemy's
//                reach, back off while firing (aft guns, or nose-on on retro), else turn, run and flip
//                back. The Cryithn GLIDE: slow, smooth, engines cold when on station.
//   ENGAGE       everything else: hold at its range, drifting slowly round the target with its best
//                battery bearing.
//   HOLD         a hold-position order or a Rooted Grove: stay on station and ROTATE to bring a fresh,
//                well-armoured face (and guns) to bear as one side takes the punishment.
//   LURK         an ambush (RivalTactics): sit still, engines cold, guns on the enemy, until it is sprung.
//   EVADE        unarmed hulls (or nothing to shoot at): jink near the station, away from the threat.
//   TRANSIT      under a real move order mid-fight: follow the marker, strafing the target on RCS if it can.
//   FORMATION    no target yet: hold a slot on the squadron's lead; break to engage when a target appears.
//
// On top of every manoeuvre a JINK — the old combat weave's race shapes (RaceDoctrine.weave*, radius x
// rate kept at 1 so every race evades equally) laid across the line of fire — whose achieved amplitude
// now depends on the hull's side jets (better with good RCS), and EVASIVE BREAKS: a hard sideways burst
// when hit, likelier with good RCS.
//
// Drawing-side (UnitModelRenderer, ShipLights): bank into turns, pitch with climbs, engine glow scaled
// by the main burn, a brief afterburner on attack-run entry, RCS puffs on the side that fires (and on
// the nose and tail when the yaw rate changes, at the bow when braking on retro).
//
// Runtime only, nothing saved. Allocation-free per frame (pilots are pooled per ship). Off with Enabled.
// ============================================================================================
[DefaultExecutionOrder(-60)]   // before CombatManager (0), which aims at what this has just flown
public class CombatFlight : MonoBehaviour
{
    public static CombatFlight Instance;
    public static bool Enabled = true;

    public enum Manoeuvre : byte { None, Formation, Engage, AttackRun, Broadside, Standoff, Kite, Hold, Lurk, Evade, Transit, Return }
    enum Run : byte { Approach, Attack, Extend, Reverse }

    static readonly string[] ManName = { "none", "formation", "engage", "attack run", "broadside", "standoff", "kite", "hold", "lurk", "evade", "transit", "return" };
    static readonly string[] RunName = { "attack run: approach", "attack run: strafing pass", "attack run: extend", "attack run: come about" };

    const int Bins = 24;                  // gun coverage sampled every 15°, bearing -180..165
    const float Step = 1f / 30f;          // longest integration step
    const float Linger = 3f;              // seconds out of the fight before heading back
    const float ReturnMax = 12f;          // ...and the longest the trip back may take before handing over
    const float DecideEvery = 0.45f;
    const float RechooseEvery = 3f;       // a manoeuvre is kept at least this long (unless the target changes)
    const float MaxAlt = 1.6f;            // how far above / below its station a hull will climb or dive
    const float FastTravel = 12f;         // u/s: a marker faster than this is a real trip — the renderer flies it
    // 2026-12-14 play-test fix: the old combat weave's radius (UnitModelRenderer.MaxWeaveRadius), so the
    // jink's peak crossing speed — what the gunnery's dispersion charges — is what the balance was tuned on.
    const float JinkRadius = 0.75f;
    // Contact scan (play-test fix): ships near a hostile they can see fly to meet it, in a fight or not.
    const float ScanEvery = 0.5f;
    const float CellSize = 64f;           // the grid cell; a contact is looked for in the 3x3 cells around
    const float ContactMax = 46f;         // ...never further than this (a warship looking for a fight)
    const float StalkMax = 62f;           // ...or this (an ambusher lying dark: it stalks from further out)
    const float ContactHold = 1.6f;       // seconds a contact keeps a pilot "in the fight" after the last sighting
    const float DriftDamp = 0.35f;        // per second: sideways drift the pilot did not ask for bleeds away
    const float YawGain = 2.8f;
    // 2026-12-15 even-mirror fix: race flying is SHAPE, not capability. A tactics-off mirror (same hulls) ran
    // 6/6 to whichever side flew the livelier race: PilotStyle's speed x1.15 / x0.8, jink x1.2 / x0.5 and
    // response 1.4-2.8 were real edges in speed, evasion and band-keeping. In a fight every race now flies at
    // the hull's own speed, with one control gain and equal evasion; the race shows in manoeuvre choice,
    // orbit direction, pass offsets, wing discipline, jink shape and engine glow.
    const float CombatSpeedMult = 1f;
    const float CombatResponse = 2.2f;
    const float LeadsEvery = 0.5f;

    sealed class Pilot
    {
        public Unit u;
        public bool active, returning, wasTraveling;
        public float quiet, returnFor, suppressUntil, kitAt;

        // ---- the body ----
        public Vector3 pos, vel;
        public float yaw, yawRate, bank, pitch, latAcc, vertAcc;
        public Vector3 anchorOffset, anchor, lastMarker, markerVel;
        public bool markerSet;

        // ---- what it can do ----
        public ShipHandling hand;
        public ShipHandling.Envelope env;
        public PilotStyle style;
        public RaceDoctrine doc;        // tactical doctrine (rival factions only)
        public RaceDoctrine flight;     // flight style (any race, the player's included)

        // ---- its guns (attack shares, normalised) ----
        public float fwd, port, stbd, aft, turret, spinal;
        public readonly float[] bins = new float[Bins];
        public float bestBearing, portBearing = -90f, stbdBearing = 90f, aftBearing = 180f;
        public float effReach, maxReach, spinalReach, accReach;
        public bool armed;

        // ---- the fight ----
        public Unit target;
        public float targetAt;
        public Vector3 tPos, tVel;
        public Manoeuvre man;
        public float manAge;
        public Run run;
        public float runT;
        public Vector3 runDir, runPerp;
        public float passSide = 1f;
        public bool boosted;
        public int orbitSign = 1;
        public float range, tether;
        public int holdFace;
        public readonly float[] faceDamage = new float[4];
        public float lastHp, hitHeat;
        public float breakT, breakCool;
        public Vector3 breakDir;
        public float boostT;
        public float jinkPhase;
        public float decideIn;
        public Vector3 lurkAt;
        public Pilot lead;
        public int wingIdx;

        // ---- this frame's command ----
        public Vector3 goal, goalVel;
        public float faceYaw, facePri, speedCap, response;
        public bool faceSet;
        // 2026-12-14 play-test fix: the UNPREDICTABLE part of its motion (jinks, breaks), for the gunnery.
        public Vector3 evadeCmd;
        // ...a hostile seen near it by the contact scan (null = none), and until when that counts
        public Unit contact;
        public float contactUntil;
        public string why = "";

        // ---- what the jets did (drawing) ----
        public float outMain, outRetro, outStbd, outPort, outUp, outDown, outYaw;
        public float puffIn;
        public bool puffFore;
    }

    static readonly Dictionary<Unit, Pilot> pilots = new Dictionary<Unit, Pilot>();
    static readonly List<Pilot> all = new List<Pilot>();
    static int activeCount;

    // Wings: the first pilot of a side on a target (or, with no target, of a squadron) leads the rest.
    static readonly Dictionary<long, Pilot> squadLead = new Dictionary<long, Pilot>();
    static readonly Dictionary<long, Pilot> targetLead = new Dictionary<long, Pilot>();
    static readonly Dictionary<long, int> squadCount = new Dictionary<long, int>();
    static readonly Dictionary<long, int> targetCount = new Dictionary<long, int>();
    float leadsIn, sweepIn;

    static readonly PerfSection PerfFly = PerfProbe.Section("CombatFlight.Fly");

    // ---- the contact grid (2026-12-14 play-test fix), rebuilt every ScanEvery: pooled, allocation-free warm ----
    static readonly Dictionary<long, List<Unit>> grid = new Dictionary<long, List<Unit>>();
    static readonly List<long> gridKeys = new List<long>();
    static readonly Stack<List<Unit>> cellPool = new Stack<List<Unit>>();
    static readonly Dictionary<Unit, Vector3> gridPos = new Dictionary<Unit, Vector3>();
    float scanIn;

    public static void Create()
    {
        if (Instance != null) return;
        Instance = new GameObject("CombatFlight").AddComponent<CombatFlight>();
    }

    void Awake() { Instance = this; }

    /// 2026-12-18 strategic battles: forget one ship's pilot (it was moved off the field by a battle instance,
    /// so the pilot's remembered position must not pull it back).
    public static void Forget(Unit u)
    {
        if (u == null || !pilots.TryGetValue(u, out var p)) return;
        if (p.active) Release(p, 0f);
        pilots.Remove(u);
        all.Remove(p);
    }

    /// Forget every pilot (a galaxy was replaced: CombatManager.ResetAll).
    public static void Reset()
    {
        pilots.Clear(); all.Clear(); activeCount = 0;
        squadLead.Clear(); targetLead.Clear(); squadCount.Clear(); targetCount.Clear();
        ClearGrid();
    }

    // ============================================================================================
    // WHAT THE REST OF THE GAME ASKS
    // ============================================================================================

    static bool Flying(Unit u, out Pilot p)
    {
        p = null;
        if (activeCount <= 0 || u == null) return false;
        return pilots.TryGetValue(u, out p) && p.active;
    }

    /// Is a pilot flying this ship right now?
    public static bool IsFlying(Unit u) => Flying(u, out _);

    /// Where the pilot has the hull (its centre), if one is flying it.
    public static bool TryPos(Unit u, out Vector3 pos)
    {
        if (Flying(u, out var p)) { pos = p.pos; return true; }
        pos = Vector3.zero;
        return false;
    }

    public static bool TryVel(Unit u, out Vector3 vel)
    {
        if (Flying(u, out var p)) { vel = p.vel; return true; }
        vel = Vector3.zero;
        return false;
    }

    /// 2026-12-14 play-test fix — the velocity the gunnery's DISPERSION should charge a shooter for. Leading
    /// a target (Ballistics.LeadAimFor) uses its whole velocity: a steady course is simply led. What a gunner
    /// cannot predict is the jink and the evasive break, plus a share of the rest (a course does change).
    /// The first version charged the whole velocity, so an orbiting frigate became 3x harder to hit than the
    /// old weave ever made it and the mirror match's hit rate fell from ~95% to ~33%.
    public static bool TryEvasionVel(Unit u, out Vector3 vel)
    {
        if (Flying(u, out var p)) { vel = p.evadeCmd + (p.vel - p.evadeCmd) * SteadyShare; return true; }
        vel = Vector3.zero;
        return false;
    }

    /// The share of a piloted hull's steady motion the dispersion cone is charged for (the rest is led).
    public const float SteadyShare = 0.2f;

    /// The evasive (jink + break) and steady parts of a piloted hull's velocity (CombatSpace's gunnery log).
    public static bool TryEvasionParts(Unit u, out Vector3 evasive, out Vector3 steady)
    {
        if (Flying(u, out var p)) { evasive = p.evadeCmd; steady = p.vel - p.evadeCmd; return true; }
        evasive = steady = Vector3.zero;
        return false;
    }

    /// Why the pilot picked its manoeuvre (agent tests, Dev inspector). Empty when not flying.
    public static string WhyOf(Unit u) => Flying(u, out var p) ? p.why : "";

    /// 2026-12-14 play-test fix: how far from its station a pilot will take this ship to fight — RivalTactics
    /// leaves positioning against a contact inside this to the pilot instead of moving the ship's marker
    /// (the two layers fought: every re-order made the ship "travel" and dropped it out of its manoeuvre).
    public static float FightRadius(Unit u) => Flying(u, out var p) ? p.tether + p.effReach : 0f;

    /// The flat bow and starboard the pilot is holding (CombatManager.UpdateHeading: firing arcs).
    public static bool TryHeading(Unit u, out Vector3 bow, out Vector3 starboard)
    {
        if (Flying(u, out var p)) { bow = BowOf(p.yaw); starboard = StbdOf(p.yaw); return true; }
        bow = starboard = Vector3.zero;
        return false;
    }

    /// Everything the renderer needs to draw the hull: centre, attitude (yaw, pitch, bank) and velocity.
    public static bool TryPose(Unit u, out Vector3 pos, out Quaternion rot, out Vector3 vel)
    {
        if (Flying(u, out var p))
        {
            pos = p.pos; vel = p.vel;
            rot = Quaternion.AngleAxis(p.yaw, Vector3.up) * Quaternion.AngleAxis(p.pitch, Vector3.right)
                * Quaternion.AngleAxis(p.bank, Vector3.forward);
            return true;
        }
        pos = vel = Vector3.zero; rot = Quaternion.identity;
        return false;
    }

    /// "attack run: strafing pass" — for the inspector and the agent tests. Null when not flying.
    public static string ManoeuvreOf(Unit u)
    {
        if (!Flying(u, out var p)) return null;
        if (p.returning) return "returning to station";
        return p.man == Manoeuvre.AttackRun ? RunName[(int)p.run] : ManName[(int)p.man];   // cached: no allocation
    }

    /// The ship's handling profile and current envelope, one line (agent tests, Dev inspector).
    public static string HandlingLine(Unit u)
    {
        if (u == null) return "";
        var h = ShipHandling.Of(u);
        var e = ShipHandling.EnvelopeOf(u, h, 1f);
        return $"{h.Summary()} | top {e.top:0.0} accel {e.accel:0.0} brake {e.brake:0.0} strafe {e.strafePort:0.0}/{e.strafeStbd:0.0} " +
               $"turn {e.turnPort:0}/{e.turnStbd:0}°/s agility {e.agility:0.00}";
    }

    public static int ActiveCount => activeCount;

    /// How many pilots are flying each manoeuvre right now (agent tests).
    public static string Census()
    {
        var n = new int[ManName.Length];
        int returning = 0;
        for (int i = 0; i < all.Count; i++)
        {
            var p = all[i];
            if (!p.active) continue;
            if (p.returning) returning++; else n[(int)p.man]++;
        }
        var sb = new System.Text.StringBuilder();
        for (int i = 1; i < n.Length; i++) if (n[i] > 0) sb.Append(ManName[i]).Append(' ').Append(n[i]).Append("  ");
        if (returning > 0) sb.Append("returning ").Append(returning);
        return sb.Length > 0 ? sb.ToString().TrimEnd() : "none";
    }

    /// A round struck this ship from `from` (CombatManager.ResolveHit): which face took it, for HOLD's armour
    /// rotation, and a nudge toward an evasive break.
    public static void NoteHit(Unit target, Vector3 from, float damage)
    {
        if (!Flying(target, out var p) || damage <= 0f) return;
        int face = ShipPerformance.FaceOf(BowOf(p.yaw), StbdOf(p.yaw), p.pos, from);
        p.faceDamage[face] += damage;
        p.hitHeat = Mathf.Min(3f, p.hitHeat + 0.5f);
    }

    // ============================================================================================
    // THE FRAME
    // ============================================================================================
    void Update()
    {
        if (!Enabled)
        {
            if (activeCount > 0) for (int i = 0; i < all.Count; i++) if (all[i].active) Release(all[i], 0f);
            return;
        }
        var um = UnitManager.Instance;
        if (um == null || SystemContext.Galaxy == null) return;
        float dt = Time.deltaTime;
        if (dt <= 0f) return;   // paused: the pilots hold where they are (TryPose keeps answering)
        using var perf = PerfFly.Measure();

        // ---- who has just come into a fight ----
        var units = um.Units;
        float now = Time.time;
        for (int i = 0; i < units.Count; i++)
        {
            var u = units[i];
            if (u == null || u.IsDestroyed || !CombatManager.InCombat(u)) continue;
            TryActivate(um, u, now);
        }
        // ---- ...and who has a hostile close by (2026-12-14 play-test fix). Before, a pilot only took over once
        // CombatManager had a gun in range — two fleets docked round a big world, orbiting out of each other's
        // reach, never fought at all (FlightSim.Ambush: no damage either way for 100 s). Now a warship that
        // can SEE a hostile within its reach x 1.3 flies to meet it. ----
        scanIn -= dt;
        if (scanIn <= 0f) { scanIn = ScanEvery; Scan(um, now); }

        // ---- the forgotten (destroyed or removed ships), now and then ----
        sweepIn -= dt;
        if (sweepIn <= 0f)
        {
            sweepIn = 3f;
            for (int i = all.Count - 1; i >= 0; i--)
            {
                var p = all[i];
                if (p.u != null && !p.u.IsDestroyed && (p.active || ContainsUnit(units, p.u))) continue;
                if (p.active) Release(p, 0f);
                if (p.u != null) pilots.Remove(p.u);
                all[i] = all[all.Count - 1];
                all.RemoveAt(all.Count - 1);
            }
        }

        if (activeCount <= 0) return;

        leadsIn -= dt;
        if (leadsIn <= 0f) { leadsIn = LeadsEvery; AssignWings(); }

        for (int i = 0; i < all.Count; i++)
        {
            var p = all[i];
            if (p.active) Fly(um, p, dt);
        }
    }

    void TryActivate(UnitManager um, Unit u, float now)
    {
        pilots.TryGetValue(u, out var p);
        if (p != null && (p.active || now < p.suppressUntil)) return;
        if (!Eligible(u)) return;
        if (p == null) { p = new Pilot { u = u }; pilots[u] = p; all.Add(p); }
        Activate(um, p);
    }

    // ============================================================================================
    // THE CONTACT SCAN (2026-12-14 play-test fix) — a coarse grid, rebuilt twice a second
    // ============================================================================================
    static long CellKey(int cx, int cz) => ((long)cx << 32) ^ (uint)cz;
    static int CellOf(float v) => Mathf.FloorToInt(v / CellSize);

    static void ClearGrid()
    {
        for (int i = 0; i < gridKeys.Count; i++)
            if (grid.TryGetValue(gridKeys[i], out var l)) { l.Clear(); cellPool.Push(l); }
        grid.Clear(); gridKeys.Clear(); gridPos.Clear();
    }

    void Scan(UnitManager um, float now)
    {
        ClearGrid();
        var units = um.Units;
        for (int i = 0; i < units.Count; i++)
        {
            var u = units[i];
            if (u == null || u.IsDestroyed || u.hideReason != HideReason.None) continue;
            if (u.status == UnitStatus.Traveling && u.ftlPhase != FtlTravel.PhaseNone) continue;   // between the stars
            Vector3 pos = CombatSpace.PosOf(u);
            gridPos[u] = pos;
            long key = CellKey(CellOf(pos.x), CellOf(pos.z));
            if (!grid.TryGetValue(key, out var l))
            {
                l = cellPool.Count > 0 ? cellPool.Pop() : new List<Unit>(8);
                grid[key] = l; gridKeys.Add(key);
            }
            l.Add(u);
        }

        var cm = CombatManager.Instance;
        if (cm == null) return;
        for (int i = 0; i < units.Count; i++)
        {
            var u = units[i];
            if (u == null || u.IsDestroyed || u.Info == null || u.Info.isStation) continue;
            if (!gridPos.TryGetValue(u, out Vector3 pos)) continue;
            float reach = cm.ReachOf(u);
            if (reach <= 0f) continue;
            if (FleetStance.HoldingFire(u)) continue;   // told not to start anything (squadron Hold Fire, or the stance)
            if (FleetStance.AvoidsCombat(u)) continue;  // 2026-12-18 Evasive / Hold Fire stance: never fly to meet a contact
            float look = RivalTactics.HoldingFire(u) ? StalkMax : Mathf.Min(ContactMax, reach * 1.3f + 4f);
            Unit c = NearestVisibleHostile(u, pos, look, reach);
            if (c == null) continue;
            pilots.TryGetValue(u, out var p);
            if (p == null || !p.active) { TryActivate(um, u, now); pilots.TryGetValue(u, out p); }
            if (p != null && p.active) { p.contact = c; p.contactUntil = now + ContactHold; }
        }
    }

    /// The nearest hostile within `range` that this ship can see: an ambusher running dark only close in
    /// (RivalTactics.ConcealMult of the looker's reach), a cloak at its detection cut.
    static Unit NearestVisibleHostile(Unit u, Vector3 pos, float range, float reach)
    {
        int cx = CellOf(pos.x), cz = CellOf(pos.z);
        Unit best = null; float bestSq = range * range;
        for (int dx = -1; dx <= 1; dx++)
            for (int dz = -1; dz <= 1; dz++)
            {
                if (!grid.TryGetValue(CellKey(cx + dx, cz + dz), out var l)) continue;
                for (int k = 0; k < l.Count; k++)
                {
                    var o = l[k];
                    if (o == u || o.IsDestroyed || !CombatManager.AreHostile(u, o)) continue;
                    if (!gridPos.TryGetValue(o, out Vector3 op)) continue;
                    Vector3 d = op - pos; d.y = 0f;
                    float sq = d.sqrMagnitude;
                    if (sq >= bestSq) continue;
                    float mult = TechHooks.DetectMult(o) * RivalTactics.ConcealMult(o);
                    float cut = mult < 0.999f ? Mathf.Min(range, reach * mult) : range;
                    if (sq > cut * cut) continue;
                    best = o; bestSq = sq;
                }
            }
        return best;
    }

    static bool ContainsUnit(IReadOnlyList<Unit> units, Unit u)
    {
        for (int i = 0; i < units.Count; i++) if (units[i] == u) return true;
        return false;
    }

    /// May a pilot fly this ship? Not stations, not hidden hulls, not a ship crossing between the stars or on a
    /// real trip across the system (the renderer's momentum model flies those, and its leash keeps the ETA).
    static bool Eligible(Unit u)
    {
        var info = u.Info;
        if (info == null || info.isStation || u.hideReason != HideReason.None) return false;
        if (u.status == UnitStatus.Traveling)
        {
            if (u.ftlPhase != FtlTravel.PhaseNone) return false;
            if (MarkerSpeed(u) > FastTravel) return false;
        }
        return true;
    }

    static float MarkerSpeed(Unit u)
        => u.status == UnitStatus.Traveling && u.travelDuration > 0.01f
            ? Vector3.Distance(u.travelFrom, u.travelTo) / u.travelDuration : 0f;

    void Activate(UnitManager um, Pilot p)
    {
        var u = p.u;
        // Start exactly where and how the hull is drawn, so taking over is invisible.
        Vector3 start;
        var umr = UnitModelRenderer.Instance;
        if (umr == null || !umr.TryCentre(u, out start)) start = CombatSpace.RestPos(u);
        Vector3 bow;
        if (!FiringArcs.TryHeading(u, out bow, out _) && !CombatManager.TrySimHeading(u, out bow))
            bow = Quaternion.Euler(0f, (u.id * 137) % 360, 0f) * Vector3.forward;
        bow.y = 0f;
        if (bow.sqrMagnitude < 1e-6f) bow = Vector3.forward;

        p.pos = start;
        p.vel = UnitModelRenderer.VelocityOf(u);   // not flying yet, so this is the hull's own
        p.yaw = YawOf(bow);
        p.yawRate = 0f; p.bank = 0f; p.pitch = 0f;

        Vector3 marker = um.UnitPos(u);
        p.anchorOffset = Vector3.ClampMagnitude(start - marker, 20f);
        p.anchor = marker + p.anchorOffset;
        p.lastMarker = marker; p.markerVel = Vector3.zero; p.markerSet = true;
        p.wasTraveling = u.status == UnitStatus.Traveling;

        p.active = true; p.returning = false; p.quiet = 0f; p.returnFor = 0f;
        p.target = null; p.man = Manoeuvre.None; p.manAge = 0f; p.run = Run.Approach; p.runT = 0f;
        p.boostT = 0f; p.breakT = 0f; p.breakCool = 0f; p.hitHeat = 0f; p.boosted = false;
        p.lastHp = u.Health; p.decideIn = 0f; p.lead = null; p.wingIdx = 0;
        p.evadeCmd = Vector3.zero; p.why = "";
        for (int k = 0; k < 4; k++) p.faceDamage[k] = 0f;
        p.jinkPhase = (Mathf.Abs(u.id) % 628) * 0.01f;
        activeCount++;
        RefreshKit(p);
    }

    /// Hand the hull back to the renderer (which settles it from here, with this velocity).
    static void Release(Pilot p, float suppress)
    {
        if (!p.active) return;
        p.active = false;
        p.target = null; p.lead = null;
        p.suppressUntil = Time.time + suppress;
        activeCount = Mathf.Max(0, activeCount - 1);
    }

    static void RefreshKit(Pilot p)
    {
        var u = p.u;
        p.hand = ShipHandling.Of(u);
        p.flight = RaceDoctrine.FlightOf(u);
        // Tactical doctrine only while RivalTactics runs (the agent mirror match switches it off).
        p.doc = RivalTactics.Enabled ? RaceDoctrine.For(u) : null;
        p.style = PilotStyle.For(p.flight);
        p.env = ShipHandling.EnvelopeOf(u, p.hand, CombatSpeedMult);
        ReadGuns(p);
        p.kitAt = Time.time;
    }

    // ============================================================================================
    // ONE PILOT, ONE FRAME
    // ============================================================================================
    void Fly(UnitManager um, Pilot p, float dt)
    {
        var u = p.u;
        if (u == null || u.IsDestroyed) { Release(p, 0f); return; }
        if (!Eligible(u)) { Release(p, 1.5f); return; }   // a real trip began: the renderer flies it

        // ---- the station it is tethered to ----
        Vector3 marker = um.UnitPos(u);
        if (p.markerSet)
        {
            Vector3 mv = (marker - p.lastMarker) / dt;
            if (mv.sqrMagnitude > 60f * 60f) mv = Vector3.zero;   // a jump (a world reached, a re-dock)
            p.markerVel = Vector3.Lerp(p.markerVel, mv, Damp(5f, dt));
        }
        p.lastMarker = marker; p.markerSet = true;
        bool traveling = u.status == UnitStatus.Traveling;
        // Under way the slot offset it was drawn at melts away; docked or parked it keeps it.
        if (traveling) p.anchorOffset *= 1f - Damp(0.35f, dt);
        p.anchor = marker + p.anchorOffset;
        if ((p.anchor - p.pos).sqrMagnitude > 85f * 85f) { Release(p, 1.5f); return; }
        if (traveling != p.wasTraveling) { p.wasTraveling = traveling; p.manAge = RechooseEvery; p.decideIn = 0f; }

        // ---- in the fight, lingering, or going home ----
        bool fighting = CombatManager.InCombat(u)
                        || (p.contact != null && !p.contact.IsDestroyed && Time.time < p.contactUntil);
        if (fighting) { p.quiet = 0f; p.returning = false; p.returnFor = 0f; }
        else
        {
            p.quiet += dt;
            if (p.quiet > Linger) p.returning = true;
        }
        if (p.returning)
        {
            p.returnFor += dt;
            bool home = (p.pos - p.anchor).sqrMagnitude < 0.36f && (p.vel - p.markerVel).sqrMagnitude < 0.64f;
            if (home || p.returnFor > ReturnMax) { Release(p, 0f); return; }
        }

        if (p.breakCool > 0f) p.breakCool -= dt;
        if (p.boostT > 0f) p.boostT -= dt;
        p.hitHeat = Mathf.Max(0f, p.hitHeat - dt * 0.4f);

        if (p.target != null && (p.target.IsDestroyed || p.target.hideReason != HideReason.None)) { p.target = null; p.decideIn = 0f; }
        p.decideIn -= dt;
        if (p.decideIn <= 0f) { p.decideIn = DecideEvery; Decide(um, p); }

        if (p.target != null)
        {
            p.tPos = CombatSpace.PosOf(p.target);
            p.tVel = CombatSpace.VelOf(p.target);
        }

        Command(p, dt);
        Integrate(p, dt);
    }

    // ============================================================================================
    // DECIDING — target, manoeuvre, breaks (a few times a second)
    // ============================================================================================
    void Decide(UnitManager um, Pilot p)
    {
        var u = p.u;
        if (Time.time - p.kitAt > 4f) RefreshKit(p);
        else p.env = ShipHandling.EnvelopeOf(u, p.hand, CombatSpeedMult);   // drive damage changes it

        // ---- hits since last time (and the faces they landed on fade) ----
        float hp = u.Health;
        bool hit = hp < p.lastHp - 0.5f || Shields.Clock - u.shieldHitAt < DecideEvery + 0.1f;
        p.lastHp = hp;
        if (hit) p.hitHeat = Mathf.Min(3f, p.hitHeat + 1f);
        for (int k = 0; k < 4; k++) p.faceDamage[k] *= 0.94f;

        // ---- the target: what its guns are on, else what is shooting at it ----
        Unit want = CombatManager.TargetOf(u);
        if (want == null || want.IsDestroyed) want = FallbackTarget(um, p);
        if ((want == null || want.IsDestroyed) && p.contact != null && !p.contact.IsDestroyed && Time.time < p.contactUntil)
            want = p.contact;   // seen by the contact scan, not yet in any gun's reach: go and meet it
        // Sticky: a pilot does not chase every flicker of the gunnery's retargeting, and never abandons a
        // strafing pass halfway through it.
        bool canSwitch = p.target == null || p.target.IsDestroyed
                         || ((p.man != Manoeuvre.AttackRun || p.run == Run.Approach || p.run == Run.Reverse)
                             && Time.time - p.targetAt > 2.5f);
        if (want != p.target && want != null && canSwitch) { p.target = want; p.targetAt = Time.time; p.manAge = RechooseEvery; }
        else if (want == null && p.target != null && Time.time - p.targetAt > 2.5f
                 && (CombatSpace.PosOf(p.target) - p.pos).sqrMagnitude > SquadronAI.SensorRange * SquadronAI.SensorRange)
        { p.target = null; p.manAge = RechooseEvery; }
        if (p.target != null) { p.tPos = CombatSpace.PosOf(p.target); p.tVel = CombatSpace.VelOf(p.target); }

        // ---- the manoeuvre ----
        p.manAge += DecideEvery;
        if (p.man == Manoeuvre.None || p.manAge >= RechooseEvery)
        {
            var m = Choose(p);
            if (m != p.man) EnterManoeuvre(p, m);
            p.manAge = 0f;
        }
        p.tether = TetherOf(p);

        // ---- an evasive break when hit: likelier, and sharper, with good side jets ----
        if (p.hitHeat >= 1f && p.breakCool <= 0f && p.breakT <= 0f
            && p.man != Manoeuvre.Hold && p.man != Manoeuvre.Lurk && p.man != Manoeuvre.Formation)
        {
            // 2026-12-14 tune pass: under focus fire every hit was a chance to break, and each break threw a
            // weak-retro hull 3+ units sideways at full speed — the mirror's shots averaged 16-17 out against an
            // accurate range of 12. Breaks are now rarer, shorter and slower, and a hull already outside its
            // band breaks INWARD (a pilot dodges toward the fight, not out of it).
            float chance = 0.15f + 0.3f * p.env.rcs;   // race-neutral (2026-12-15 even-mirror fix)
            if (Random.value < chance)
            {
                Vector3 line = p.target != null ? p.tPos - p.pos : BowOf(p.yaw);
                line.y = 0f;
                float lineLen = line.magnitude;
                Vector3 side = lineLen > 1e-2f ? new Vector3(line.z, 0f, -line.x) / lineLen : StbdOf(p.yaw);
                p.breakDir = side * (Random.value < 0.5f ? -1f : 1f);
                float band = BandOf(p);
                if (p.target != null && band > 0f && lineLen > band) p.breakDir += line / lineLen * 0.8f;
                if (p.env.liftUp > p.env.accel * 0.1f) p.breakDir += Vector3.up * Random.Range(-0.5f, 0.5f);
                p.breakDir.Normalize();
                p.breakT = Mathf.Lerp(0.45f, 0.9f, p.env.rcs);
                p.breakCool = Random.Range(5f, 8f);
                p.hitHeat = 0f;
            }
        }

        if (p.man == Manoeuvre.Hold && p.target != null) ChooseHoldFace(p);
    }

    /// With nothing in its own guns' reach: the nearest hostile that is in a fight and that it can see (an
    /// ambusher running dark is not given away), within sensor range.
    Unit FallbackTarget(UnitManager um, Pilot p)
    {
        // 2026-12-14 play-test fix: from the contact grid (3x3 cells), not a scan of every unit per pilot.
        float reach = Mathf.Max(8f, p.maxReach);
        return NearestVisibleHostile(p.u, p.pos, Mathf.Min(ContactMax, reach * 1.3f + 4f), reach);
    }

    // Reasons, as constants (no allocation): what the agent tests and the Dev inspector show.
    const string WhyTransit = "under way: following its orders", WhyUnarmed = "unarmed: dodging",
                 WhyHoldOrder = "hold-position order", WhyLurk = "lying in ambush (RivalTactics)",
                 WhyNoTarget = "no target yet", WhyDocHold = "doctrine: HOLD (rooted)", WhyDocKite = "doctrine: KITE",
                 WhySpinal = "spinal guns: nose on", WhyRam = "race: ram runs", WhyFwdRun = "forward guns + agile: attack runs",
                 WhyFwdStand = "forward guns, heavy: standoff", WhySide = "side batteries: broadside",
                 WhyOutrange = "out-ranges it: kite", WhySwirl = "race: swirling passes", WhyAgile = "very agile: attack runs",
                 WhyEngage = "turrets / mixed: engage", WhyStance = "stance: avoiding combat";

    Manoeuvre Choose(Pilot p)
    {
        var u = p.u; var st = p.style; var e = p.env;
        bool traveling = u.status == UnitStatus.Traveling;
        if (traveling && (MarkerSpeed(u) > e.top * 0.9f || (p.anchor - p.pos).sqrMagnitude > 14f * 14f)) { p.why = WhyTransit; return Manoeuvre.Transit; }
        if (!p.armed) { p.why = WhyUnarmed; return Manoeuvre.Evade; }
        if (CombatOrders.Holding(u)) { p.why = WhyHoldOrder; return Manoeuvre.Hold; }
        if (RivalTactics.HoldingFire(u)) { p.why = WhyLurk; return Manoeuvre.Lurk; }
        // 2026-12-18 fleet behaviour: an explicit Evasive / Hold Fire stance dodges near its station, edging away
        // from the threat, instead of flying an attack pattern (an Evasive ship's guns still return fire).
        if (FleetStance.AvoidsCombat(u)) { p.why = WhyStance; return Manoeuvre.Evade; }
        if (p.target == null) { p.why = WhyNoTarget; return p.lead != null && p.lead.active ? Manoeuvre.Formation : Manoeuvre.Evade; }

        // Rivals' stance comes from their doctrine (as its techs allow); the player's ships fly by their guns.
        RaceStance stance = p.doc != null ? p.doc.Tactic(u.owner) : RaceStance.Engage;
        if (p.doc != null && stance == RaceStance.Hold) { p.why = WhyDocHold; return Manoeuvre.Hold; }
        if (p.doc != null && stance == RaceStance.Kite) { p.why = WhyDocKite; return Manoeuvre.Kite; }

        float side = Mathf.Max(p.port, p.stbd);
        float theirs = CombatSpace.MaxReach(p.target);
        bool outranges = p.maxReach > 0f && theirs > 0f && p.maxReach >= theirs * 1.25f;
        bool canKite = p.aft + p.turret >= 0.4f || e.rcs >= 0.5f || e.brake >= e.accel * 0.45f;

        // 2026-12-14 play-test fix: strafing runs spend half their time with the guns off the target (extend,
        // come about), and that cost the mirror match most of its damage. Only genuinely nimble hulls fly
        // them now (fighters, corvettes, a Forge-Host's lighter hulls); a frigate fights on station.
        if (p.spinal >= 0.4f) { p.why = WhySpinal; return Manoeuvre.Standoff; }
        if (st.ram && e.agility >= 0.45f) { p.why = WhyRam; return Manoeuvre.AttackRun; }
        if (p.fwd >= 0.45f)
        {
            if (e.agility >= 0.6f) { p.why = WhyFwdRun; return Manoeuvre.AttackRun; }
            p.why = WhyFwdStand; return Manoeuvre.Standoff;
        }
        if (side >= 0.35f || (st.broadside && side >= 0.2f)) { p.why = WhySide; return Manoeuvre.Broadside; }
        if (outranges && canKite) { p.why = WhyOutrange; return Manoeuvre.Kite; }
        if (st.swirl && e.agility >= 0.55f) { p.why = WhySwirl; return Manoeuvre.AttackRun; }
        if (e.agility >= 0.8f) { p.why = WhyAgile; return Manoeuvre.AttackRun; }
        p.why = WhyEngage;
        return Manoeuvre.Engage;
    }

    void EnterManoeuvre(Pilot p, Manoeuvre m)
    {
        var u = p.u;
        p.man = m;
        p.run = Run.Approach; p.runT = 0f; p.boosted = false;
        // A rival holds where its doctrine likes to fight (the same range RivalTactics stations it at, so the two
        // layers agree); the player's ships at the manoeuvre's own.
        float frac = p.doc != null ? p.doc.rangeFrac
                   : m == Manoeuvre.Broadside ? 0.65f : m == Manoeuvre.Standoff ? 0.8f : 0.7f;
        switch (m)
        {
            case Manoeuvre.Kite:
                p.range = CombatSpace.StandoffRange(u, p.target, 0.95f, true);
                break;
            case Manoeuvre.Standoff:
                p.range = p.spinal > 0.01f && p.spinalReach > 0f
                    ? Mathf.Max(3f, Mathf.Min(p.spinalReach * 0.8f, Mathf.Max(p.accReach, p.spinalReach * 0.5f)))
                    : CombatSpace.StandoffRange(u, p.target, Mathf.Max(frac, 0.75f), false);
                break;
            case Manoeuvre.Broadside:
                p.range = CombatSpace.StandoffRange(u, p.target, Mathf.Min(frac, 0.7f), false);
                p.orbitSign = p.stbd >= p.port ? 1 : -1;
                break;
            case Manoeuvre.Engage:
                p.range = CombatSpace.StandoffRange(u, p.target, frac, false);
                // Disciplined and shoaling races all drift round the same way; the rest by the hull.
                p.orbitSign = p.style.discipline >= 0.8f || p.style.swirl ? 1 : ((u.id & 1) == 0 ? 1 : -1);
                break;
            case Manoeuvre.Lurk:
                p.lurkAt = p.pos;
                break;
            case Manoeuvre.AttackRun:
                p.passSide = (u.id & 1) == 0 ? 1f : -1f;
                break;
        }
    }

    float TetherOf(Pilot p)
    {
        var u = p.u;
        if (CombatOrders.Holding(u)) return 3f;
        if (p.man == Manoeuvre.Hold)
        {
            // Rooted, but not out of reach (play-test fix): it steps out just far enough to bring its guns to bear.
            if (p.target == null) return 4f;
            Vector3 d = p.tPos - p.anchor; d.y = 0f;
            return Mathf.Clamp(d.magnitude - Mathf.Max(3f, Mathf.Min(p.effReach * 0.8f, p.accReach > 0f ? p.accReach : p.effReach)), 4f, 30f);
        }
        if (u.status == UnitStatus.Traveling) return 10f;
        if (!p.armed) return 6f;
        // Room to reach a foe sitting just outside its guns (the stalled-standoff fix) and to fly a run — and
        // (play-test fix) always enough to bring the target inside its effective reach.
        float t = Mathf.Clamp(p.maxReach * 0.85f + 4f, 12f, 40f);
        if (p.target != null)
        {
            // Tune pass: enough to reach the BAND (where the guns hit), not just the effective reach (0.6 x a
            // missile's 40 = 24 left a frigate pinned 20+ out when a fight drifted off its station).
            Vector3 d = p.tPos - p.anchor; d.y = 0f;
            t = Mathf.Max(t, d.magnitude - Mathf.Max(3f, BandOf(p) * 0.8f) + 2f);
        }
        return Mathf.Min(t, 70f);
    }

    /// HOLD: which face to turn to the enemy — the one with guns that bear and fresh, thick armour. Hysteresis
    /// keeps it from twitching; the Grove weighs armour most, so it visibly rotates a battered side away.
    void ChooseHoldFace(Pilot p)
    {
        float total = p.faceDamage[0] + p.faceDamage[1] + p.faceDamage[2] + p.faceDamage[3] + 1e-3f;
        float best = float.NegativeInfinity;
        int pick = p.holdFace;
        for (int k = 0; k < 4; k++)
        {
            int bin = BinOf(k * 90f);
            float guns = p.bins[bin];
            float armour = ShipPerformance.CoverMult(p.u, k) * (1f - 0.6f * p.faceDamage[k] / total);
            float score = guns + armour * p.style.armour + (k == p.holdFace ? 0.15f : 0f);
            if (score > best) { best = score; pick = k; }
        }
        p.holdFace = pick;
    }

    void AssignWings()
    {
        squadLead.Clear(); targetLead.Clear(); squadCount.Clear(); targetCount.Clear();
        for (int i = 0; i < all.Count; i++)
        {
            var p = all[i];
            p.lead = null; p.wingIdx = 0;
            if (!p.active || p.returning || p.u == null) continue;
            long side = (long)(p.u.owner != null ? p.u.owner.id + 1 : 0) << 32;
            if (p.target != null)
            {
                long key = side | (uint)p.target.id;
                if (targetLead.TryGetValue(key, out var lead))
                {
                    targetCount.TryGetValue(key, out int c);
                    targetCount[key] = ++c;
                    p.lead = lead; p.wingIdx = c;
                }
                else targetLead[key] = p;
            }
            else
            {
                int g = Squadrons.Of(p.u);
                if (g <= 0) continue;
                long key = side | (uint)g;
                if (squadLead.TryGetValue(key, out var lead))
                {
                    squadCount.TryGetValue(key, out int c);
                    squadCount[key] = ++c;
                    p.lead = lead; p.wingIdx = c;
                }
                else squadLead[key] = p;
            }
        }
    }

    /// The range its guns hit from (CombatSpace.AccurateRange; the effective reach if that is unknown).
    static float BandOf(Pilot p) => p.accReach > 0f ? p.accReach : Mathf.Max(3f, p.effReach * 0.7f);

    /// Does this wingman keep station on its lead (a disciplined race, the same manoeuvre)?
    static bool Follows(Pilot p, Manoeuvre m, int maxWing)
        => p.lead != null && p.lead.active && !p.lead.returning && p.lead.man == m && p.lead.target == p.target
           && p.wingIdx >= 1 && p.wingIdx <= maxWing && p.style.discipline >= 0.5f;

    // ============================================================================================
    // COMMANDING — where to be, how fast, which way to point (every frame)
    // ============================================================================================
    void Command(Pilot p, float dt)
    {
        var e = p.env; var st = p.style;
        Vector3 me = p.pos;
        p.faceSet = false; p.facePri = 0f; p.goalVel = Vector3.zero; p.speedCap = e.top;
        // 2026-12-15 even-mirror fix: one control gain in a fight for every race; a race's own (a Cryithn's smooth
        // glide) only off the line — returning, in transit, in formation.
        p.response = p.returning || p.man == Manoeuvre.Transit || p.man == Manoeuvre.Formation ? st.response : CombatResponse;

        bool hasT = p.target != null;
        Vector3 tp = hasT ? p.tPos : p.anchor;
        Vector3 toT = tp - me; toT.y = 0f;
        float dist = toT.magnitude;
        Vector3 dirT = dist > 1e-3f ? toT / dist : BowOf(p.yaw);
        Vector3 perp = new Vector3(dirT.z, 0f, -dirT.x);   // starboard of the line to the target
        float yawT = YawOf(dirT);
        Vector3 tVel = hasT ? Flat(p.tVel) : Vector3.zero;
        float jink = 1f;

        var man = p.returning ? Manoeuvre.Return : p.man;
        switch (man)
        {
            case Manoeuvre.Engage:
            case Manoeuvre.Broadside:
            {
                bool broad = man == Manoeuvre.Broadside;
                float r = Mathf.Max(3f, p.range);
                int sign = p.orbitSign;
                Vector3 radial = me - tp; radial.y = 0f;
                float rd = radial.magnitude;
                radial = rd > 1e-3f ? radial / rd : -dirT;
                float ang = Mathf.Atan2(radial.z, radial.x);
                // Line astern: a disciplined wingman takes the lead's circle, a couple of units behind it.
                if (broad && Follows(p, Manoeuvre.Broadside, 6))
                {
                    var lead = p.lead;
                    sign = p.orbitSign = lead.orbitSign;
                    r = Mathf.Max(3f, lead.range);
                    Vector3 lr = lead.pos - tp; lr.y = 0f;
                    if (lr.sqrMagnitude > 1e-4f) ang = Mathf.Atan2(lr.z, lr.x) + sign * p.wingIdx * 2.2f / r;
                }
                float bearing = broad ? (sign > 0 ? p.stbdBearing : p.portBearing) : p.bestBearing;
                // Circling needs a push toward the centre (v²/r) from whatever jets face the target at this
                // bearing. A hull with weak side jets circles SLOWLY rather than swinging its battery off the
                // target to use its main drive (the agent flight sim: a 0.22 u/s² frigate at 4 u/s held the
                // target 33° off its beam; at 1.7 u/s it holds it dead abeam).
                float br = bearing * Mathf.Deg2Rad, cb = Mathf.Cos(br);
                float inward = e.accel * Mathf.Max(0f, cb) + e.brake * Mathf.Max(0f, -cb)
                             + (bearing >= 0f ? e.strafeStbd : e.strafePort) * Mathf.Abs(Mathf.Sin(br));
                // 2026-12-14 play-test fix: a SLOW drift (the guns need the time on target), and a range BAND
                // rather than a line — inside it the pilot does not chase an exact radius, so a ship already in
                // reach stays in reach and keeps shooting instead of manoeuvring for a better spot.
                float vOrbit = Mathf.Min(e.top * (broad ? 0.3f : 0.12f), Mathf.Sqrt(0.8f * inward * r));
                // (Round 2: a tighter band — r is where the guns hit (CombatSpace.AccurateRange); drifting out to
                // 1.15 r cost a lot of hits, since the chance falls off steeply with range.)
                float rMax = Mathf.Min(r * 1.05f, Mathf.Max(3f, p.effReach * 0.9f));
                float rMin = Mathf.Min(r * 0.7f, rMax);
                float rHold = Mathf.Clamp(rd, rMin, rMax);
                if (broad && Follows(p, Manoeuvre.Broadside, 6)) rHold = r;
                // On the circle at its own bearing (the tangent velocity carries it round — a lead point on top
                // of it doubled the speed), the tangent for +1 being Cross(up, radial): target to starboard.
                p.goal = tp + new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang)) * rHold;
                Vector3 tangent = new Vector3(radial.z, 0f, -radial.x) * sign;
                p.goalVel = tVel + tangent * vOrbit;
                p.faceYaw = yawT - bearing; p.faceSet = hasT;
                p.facePri = broad ? 0.9f : Mathf.Lerp(0.85f, 0.35f, p.turret);
                p.speedCap = e.top * (broad ? 0.8f : 0.7f);
                break;
            }
            case Manoeuvre.Standoff:
                p.goal = tp - dirT * Mathf.Max(3f, p.range);
                p.goalVel = tVel;
                p.faceYaw = yawT - (p.spinal > 0.01f ? 0f : p.bestBearing); p.faceSet = hasT; p.facePri = 1f;
                p.speedCap = e.top * 0.6f;
                break;

            case Manoeuvre.Kite:
            {
                float r = Mathf.Max(3f, p.range);
                p.speedCap = e.top * (st.glide ? 0.75f : 0.9f);
                p.faceSet = hasT;
                p.goalVel = tVel;
                if (dist < r * 0.82f)
                {
                    // Too close: open the range. Aft guns keep firing as it runs; good retro or RCS backs off
                    // nose-on; anything else turns, burns and flips back once clear.
                    p.goal = tp - dirT * (r * 1.05f);
                    if (p.aft + p.turret >= 0.4f) { p.faceYaw = yawT - p.aftBearing; p.facePri = 0.75f; }
                    else if (e.brake >= e.accel * 0.45f || e.rcs >= 0.5f) { p.faceYaw = yawT - p.bestBearing; p.facePri = 0.9f; }
                    else { p.faceYaw = yawT + 180f; p.facePri = 0.2f; }
                }
                else if (dist > r * 1.12f)
                {
                    p.goal = tp - dirT * r;
                    p.faceYaw = yawT - p.bestBearing; p.facePri = 0.6f;
                }
                else
                {
                    p.goal = tp - dirT * dist;   // on the band: hold it, guns on
                    p.faceYaw = yawT - p.bestBearing; p.facePri = 0.85f;
                    if (st.glide) jink = 0.5f;
                }
                break;
            }
            case Manoeuvre.AttackRun:
                CommandRun(p, dt, tp, dist, dirT, perp, yawT, tVel);
                break;

            case Manoeuvre.Hold:
                p.goal = p.anchor; p.goalVel = p.markerVel; p.speedCap = e.top * 0.5f;
                // Out of its own reach: step toward the enemy just far enough (the tether keeps it near its post).
                float holdAt = Mathf.Max(3f, Mathf.Min(p.effReach * 0.8f, p.accReach > 0f ? p.accReach : p.effReach));
                if (hasT && dist > holdAt * 1.08f) p.goal = tp - dirT * holdAt;
                if (hasT) { p.faceYaw = yawT - p.holdFace * 90f; p.faceSet = true; p.facePri = 1f; }
                jink = 0.35f;
                break;

            case Manoeuvre.Lurk:
            {
                // Lying in wait: still, dark, guns on the enemy. 2026-12-14 play-test fix: if the quarry has
                // settled out of the trap's reach (two fleets docked on opposite sides of a big world), the
                // ambusher STALKS — a slow, cold creep until the trap can be sprung — instead of both sides
                // waiting for ever (RivalTactics springs it at AmbushFrac of reach).
                float trap = Mathf.Max(3f, p.maxReach * (p.doc != null ? p.doc.AmbushFrac(p.u.owner) : 0.7f) * 0.9f);
                if (hasT && dist > trap)
                {
                    p.lurkAt = tp - dirT * trap;
                    p.speedCap = e.top * 0.3f;
                }
                else p.speedCap = e.top * 0.2f;
                p.goal = p.lurkAt; p.goalVel = Vector3.zero;
                if (hasT) { p.faceYaw = yawT - p.bestBearing; p.faceSet = true; p.facePri = 0.7f; }
                jink = 0f;
                break;
            }

            case Manoeuvre.Evade:
                p.goal = p.anchor - (hasT ? dirT * 3f : Vector3.zero);
                p.goalVel = p.markerVel; p.speedCap = e.top * 0.8f;
                jink = 1.4f;
                break;

            case Manoeuvre.Transit:
                p.goal = p.anchor + p.markerVel * 0.6f; p.goalVel = p.markerVel;
                p.speedCap = Mathf.Max(e.top * 1.3f, p.markerVel.magnitude * 1.3f);
                // Strafing on the way: a hull with side jets and forward guns keeps them on the target.
                if (hasT && dist <= p.maxReach && e.rcs >= 0.45f && p.fwd + p.spinal + p.turret >= 0.3f)
                { p.faceYaw = yawT - p.bestBearing; p.faceSet = true; p.facePri = 0.55f; }
                jink = 0.5f;
                break;

            case Manoeuvre.Formation:
            {
                var lead = p.lead;
                if (lead != null && lead.active && p.wingIdx >= 1)
                {
                    Vector3 lb = BowOf(lead.yaw), ls = StbdOf(lead.yaw);
                    int rank = (p.wingIdx + 1) / 2;
                    float side = (p.wingIdx & 1) == 1 ? 1f : -1f;
                    p.goal = lead.pos - lb * (1.4f * rank) + ls * (1.2f * rank * side);
                    p.goalVel = lead.vel;
                    p.faceYaw = lead.yaw; p.faceSet = true; p.facePri = 0.7f;
                    p.speedCap = e.top * 1.2f;
                    jink = 0f;
                }
                else { p.goal = p.anchor; p.goalVel = p.markerVel; }
                break;
            }
            default:   // Return / None: back to station, nose where the burn goes
                p.goal = p.anchor; p.goalVel = p.markerVel; p.speedCap = e.top * 0.8f;
                jink = 0f;
                break;
        }

        // ---- GUNS FIRST (2026-12-14 play-test fix) ----
        // The first version let the pilot swing the nose toward whatever burn it wanted, and in the mirror
        // match the guns were in arc a fraction of the time (444 shots in 150 s against ~1900 in 80 s).
        // Now: with the target inside its reach a pilot on station keeps the guns on it and moves only on
        // what the jets on that heading can give; out of reach, it turns and burns to close.
        if (hasT && p.faceSet && man != Manoeuvre.AttackRun && man != Manoeuvre.Transit)
        {
            // Tune pass: "in reach" means where the guns HIT (the band), not the longest gun's reach. Out past
            // the band the pilot may swing the nose toward the burn and closes at full speed; on the band the
            // guns stay on.
            float band = BandOf(p);
            if (dist <= band * 1.2f) p.facePri = Mathf.Max(p.facePri, 0.97f);
            else
            {
                p.facePri = Mathf.Min(p.facePri, dist <= p.maxReach ? 0.6f : 0.4f);
                if (man != Manoeuvre.Kite && man != Manoeuvre.Lurk && man != Manoeuvre.Hold) p.speedCap = Mathf.Max(p.speedCap, e.top);
            }
        }
        p.evadeCmd = Vector3.zero;

        // ---- level: a fight is flown round the station's plane; climbs and dives come from the jink ----
        p.goal.y = man == Manoeuvre.Formation && p.lead != null ? p.lead.pos.y : p.anchor.y;

        // ---- the jink: the race's weave shape, laid across the line of fire ----
        if (jink > 0f)
        {
            var fd = p.flight;
            float ra = 2f, rb = 3f, vert = 0f, rMul = 1f, wMul = 1f;
            if (fd != null) { rMul = fd.weaveRadius; wMul = fd.weaveRate; ra = fd.weaveA; rb = fd.weaveB; vert = fd.weaveVertical; }
            // Peak crossing equal for every shape (radius x rate = 1 in every doctrine). 2026-12-15 even-mirror
            // fix: normalised on the velocity actually commanded below (lateral ra, along 0.5 rb, vertical
            // 1.5 vert) — the old sqrt(ra^2 + rb^2) ignored the along and vertical weights, so a bobbing race
            // crossed faster — and the race's jink style changes the SHAPE only (wider and slower, or tighter
            // and quicker), never the peak speed the gunnery charges.
            float norm = 2.5f / Mathf.Sqrt(ra * ra + 0.25f * rb * rb + 2.25f * vert * vert);
            float shape = Mathf.Clamp(st.jink, 0.4f, 2.5f);
            float omega = Mathf.Lerp(0.55f, 1.9f, e.agility) * wMul * norm / shape;
            float r = JinkRadius * Mathf.Lerp(0.25f, 1f, e.agility) * rMul * shape * jink * Mathf.Lerp(0.6f, 1.2f, e.rcs);
            p.jinkPhase += omega * dt;
            float t = p.jinkPhase;
            Vector3 lat = hasT ? perp : StbdOf(p.yaw);
            Vector3 along = hasT ? dirT : BowOf(p.yaw);
            p.goal += (lat * Mathf.Sin(t * ra) + along * (0.5f * Mathf.Sin(t * rb + 1.3f)) + Vector3.up * (vert * Mathf.Sin(t * 1.5f))) * r;
            Vector3 jv = (lat * (ra * Mathf.Cos(t * ra)) + along * (0.5f * rb * Mathf.Cos(t * rb + 1.3f))
                          + Vector3.up * (vert * 1.5f * Mathf.Cos(t * 1.5f))) * (r * omega);
            p.goalVel += jv;
            p.evadeCmd += jv;
        }

        // ---- an evasive break: a hard sideways burst, guns second ----
        if (p.breakT > 0f)
        {
            p.breakT -= dt;
            p.goal += p.breakDir * 1.5f;
            p.goalVel += p.breakDir * (e.top * 0.6f);
            p.evadeCmd += p.breakDir * (e.top * 0.6f);
            p.facePri *= 0.5f;
            p.speedCap = Mathf.Max(p.speedCap, e.top);
        }

        // ---- the tether: never further from its station than its orders allow ----
        Vector3 off = p.goal - p.anchor; off.y = 0f;
        float tether = Mathf.Max(1f, p.tether);
        if (off.sqrMagnitude > tether * tether)
        {
            off = off.normalized * tether;
            p.goal = new Vector3(p.anchor.x + off.x, p.goal.y, p.anchor.z + off.z);
            float outward = Vector3.Dot(p.goalVel, off.normalized);
            if (outward > 0f) p.goalVel -= off.normalized * outward;
        }
        p.goal.y = Mathf.Clamp(p.goal.y, p.anchor.y - MaxAlt, p.anchor.y + MaxAlt);

        // ---- and never through the world it is fighting over ----
        var body = p.u.location != null ? p.u.location : (hasT ? p.target.location : null);
        if (body != null && body.visualObject != null) AvoidBody(p, body.visualObject.transform);

        // ---- ...nor through a ring's rocks (2026-12-17, RockField) ----
        AvoidRocks(p);
    }

    void CommandRun(Pilot p, float dt, Vector3 tp, float dist, Vector3 dirT, Vector3 perp, float yawT, Vector3 tVel)
    {
        var e = p.env; var st = p.style;
        float reach = Mathf.Max(6f, p.effReach);
        float off = Mathf.Clamp(reach * 0.16f, 1.5f, 6f) * st.passOffset;
        float vRun = e.top * 1.25f;
        p.runT += dt;
        p.speedCap = vRun;

        // A disciplined wingman flies its lead's run in echelon, a length behind and off to one side.
        if (Follows(p, Manoeuvre.AttackRun, 2))
        {
            var lead = p.lead;
            p.run = lead.run; p.runDir = lead.runDir; p.runPerp = lead.runPerp; p.passSide = lead.passSide;
            Vector3 lb = BowOf(lead.yaw), ls = StbdOf(lead.yaw);
            float side = p.wingIdx == 1 ? 1f : -1f;
            p.goal = lead.pos - lb * 1.6f + ls * (1.3f * side);
            p.goalVel = lead.vel;
            p.faceSet = true;
            p.faceYaw = lead.run == Run.Attack ? yawT - p.bestBearing : lead.yaw;
            p.facePri = lead.run == Run.Attack ? 0.75f : 0.5f;
            p.speedCap = vRun * 1.35f;
            if (lead.boostT > p.boostT) p.boostT = lead.boostT;
            return;
        }

        switch (p.run)
        {
            case Run.Approach:
            {
                // In toward an entry point beside the target, nose where the burn goes; light the afterburner
                // as the run begins.
                Vector3 entry = tp + perp * (p.passSide * off * 1.5f);
                Vector3 toEntry = entry - p.pos; toEntry.y = 0f;
                p.goal = entry;
                p.goalVel = tVel + (toEntry.sqrMagnitude > 1e-4f ? toEntry.normalized * (vRun * 0.6f) : Vector3.zero);
                if (!p.boosted && st.boost && dist > reach * 0.6f) { p.boostT = 1.4f; p.boosted = true; }
                if (dist < reach * 0.9f)
                {
                    p.run = Run.Attack; p.runT = 0f;
                    p.runDir = dirT; p.runPerp = perp;
                }
                break;
            }
            case Run.Attack:
                // The strafing pass: a straight line just off the target, nose (and forward guns) on it.
                p.goal = tp + p.runPerp * (p.passSide * off) + p.runDir * (off * 2f);
                p.goalVel = tVel + p.runDir * vRun;
                p.faceYaw = yawT - p.bestBearing; p.faceSet = true; p.facePri = 0.8f;
                if (Vector3.Dot(p.runDir, tp - p.pos) < 0f || p.runT > 12f) { p.run = Run.Extend; p.runT = 0f; }
                break;

            case Run.Extend:
            {
                // Keep going out past it, curving a little away, until there is room to come round.
                p.goal = p.pos + p.runDir * 8f + p.runPerp * (p.passSide * 2f);
                p.goalVel = p.runDir * vRun;
                // Out past it, but not out of its own reach (play-test fix: the old 0.7 x reach x extend let a run
                // spend seconds with nothing able to fire).
                float extend = Mathf.Min(Mathf.Max(off * 3f, reach * 0.5f * st.extend), reach * 0.75f);
                if (dist > extend || p.runT > 4f)
                {
                    p.run = Run.Reverse; p.runT = 0f;
                    if (!st.swirl) p.passSide = -p.passSide;   // a shoal curls the same way every time
                }
                break;
            }
            case Run.Reverse:
            {
                // Come about. Good RCS or a nimble hull FLIPS: the nose snaps round while it still slides
                // outward, then burns back in. A heavy hull without side jets loops round on its main drive.
                p.goal = tp + perp * (p.passSide * off * 1.5f);
                p.goalVel = tVel;
                if (e.rcs >= 0.4f || e.agility >= 0.75f) { p.faceYaw = yawT; p.faceSet = true; p.facePri = 1f; }
                if (Mathf.Abs(Mathf.DeltaAngle(p.yaw, yawT)) < 35f || p.runT > 8f) { p.run = Run.Approach; p.runT = 0f; p.boosted = false; }
                break;
            }
        }
    }

    // ROCKS (2026-12-17). Inside a ring or belt the pilot steers round the cover rocks (RockField, the same
    // ones that stop rounds): within RockClear of a rock's surface the goal is pushed out of it and the
    // pilot is given a velocity away from it, harder the closer it is, at up to the hull's top speed.
    // One RockField.Nearest a pilot a frame, over the handful of cells round the hull.
    const float RockClear = 1.1f;

    static void AvoidRocks(Pilot p)
    {
        if (!RockField.Nearest(p.pos, RockClear, out Vector3 away, out float surface)) return;
        float k = 1f - Mathf.Clamp01(surface / RockClear);   // 0 at the edge of the margin, 1 at the surface
        p.goalVel += away * (p.env.top * 0.9f * k);
        // A goal parked inside (or against) the rock is moved off it along the same line.
        if (RockField.Nearest(p.goal, 0.35f, out Vector3 gAway, out float gSurf))
            p.goal += gAway * (0.35f - gSurf);
    }

    static void AvoidBody(Pilot p, Transform host)
    {
        Vector3 c = host.position;
        float r = host.lossyScale.x * 0.5f + 0.45f;   // just off the surface: docking orbits sit 0.4..1.6 out
        Vector3 d = p.goal - c; d.y = 0f;
        if (d.sqrMagnitude < r * r)
        {
            Vector3 n = d.sqrMagnitude > 1e-4f ? d.normalized : -Flat(p.anchor - c).normalized;
            p.goal = new Vector3(c.x + n.x * r, p.goal.y, c.z + n.z * r);
        }
        Vector3 me = p.pos - c; me.y = 0f;
        if (me.sqrMagnitude < r * r && me.sqrMagnitude > 1e-6f) p.goalVel += me.normalized * p.env.top;
    }

    // ============================================================================================
    // FLYING — thrust where the drives point, a nose that turns at the hull's rate
    // ============================================================================================
    void Integrate(Pilot p, float dt)
    {
        var e = p.env;
        int steps = Mathf.Clamp(Mathf.CeilToInt(dt / Step), 1, 6);
        float h = dt / steps;
        float hardCap = Mathf.Max(0.5f, p.speedCap * 1.25f);
        float response = Mathf.Max(0.5f, p.response);
        float lastRate = p.yawRate;
        float main = 0f, retro = 0f, stb = 0f, prt = 0f, up = 0f, dn = 0f;

        for (int s = 0; s < steps; s++)
        {
            // ---- what it wants: arrive at the goal, never faster than it could stop from ----
            Vector3 to = p.goal - p.pos;
            float d = to.magnitude;
            // How hard it can stop: half retro, half "turn and burn" — but a pilot told to keep its nose on the
            // target can only stop on its retro, so it comes in slower instead of overshooting (flight sim).
            float decel = e.brake * 0.5f + e.accel * 0.5f;
            if (p.faceSet) decel = Mathf.Lerp(decel, e.brake, Mathf.Clamp01(p.facePri));
            float stopFrom = Mathf.Sqrt(2f * Mathf.Max(0.05f, decel) * d);
            Vector3 vDes = p.goalVel;
            if (d > 1e-4f) vDes += to / d * Mathf.Min(p.speedCap, stopFrom, d * 1.5f);
            if (vDes.sqrMagnitude > hardCap * hardCap) vDes = vDes.normalized * hardCap;
            Vector3 aDes = (vDes - p.vel) * response;

            // ---- what the jets on this heading can give ----
            Vector3 bow = BowOf(p.yaw), sb = StbdOf(p.yaw);
            float f = Vector3.Dot(aDes, bow), l = Vector3.Dot(aDes, sb), v = aDes.y;
            float fa = f >= 0f ? Mathf.Min(f, e.accel) : Mathf.Max(f, -e.brake);
            float la = l >= 0f ? Mathf.Min(l, e.strafeStbd) : Mathf.Max(l, -e.strafePort);
            float va = v >= 0f ? Mathf.Min(v, e.liftUp) : Mathf.Max(v, -e.liftDown);
            // A crabbing hull's main drive pushes off its bow (the nose sits crabDeg starboard of the track).
            Vector3 mainDir = fa > 0f && Mathf.Abs(e.crabDeg) > 0.1f ? BowOf(p.yaw - e.crabDeg) : bow;
            Vector3 a = mainDir * fa + sb * la + Vector3.up * va;

            p.vel += a * h;
            // Arcade guard-rail: sideways drift nobody asked for bleeds off slowly, so nothing skids forever.
            float latErr = Vector3.Dot(p.vel - vDes, sb);
            p.vel -= sb * (latErr * Mathf.Min(1f, DriftDamp * h));
            float sp = p.vel.magnitude;
            if (sp > hardCap) p.vel *= hardCap / sp;
            p.pos += p.vel * h;

            main = Mathf.Max(main, fa > 0f ? fa / e.accel : 0f);
            retro = Mathf.Max(retro, fa < 0f ? -fa / Mathf.Max(0.01f, e.brake) : 0f);
            stb = Mathf.Max(stb, la > 0f ? la / Mathf.Max(0.01f, e.strafeStbd) : 0f);
            prt = Mathf.Max(prt, la < 0f ? -la / Mathf.Max(0.01f, e.strafePort) : 0f);
            up = Mathf.Max(up, va > 0f ? va / Mathf.Max(0.01f, e.liftUp) : 0f);
            dn = Mathf.Max(dn, va < 0f ? -va / Mathf.Max(0.01f, e.liftDown) : 0f);
            p.latAcc = la; p.vertAcc = va;

            // ---- where the nose goes ----
            // The more of the wanted acceleration these jets could NOT supply, the more the pilot swings the
            // nose toward the burn — flip-and-burn, loops and side-slips all fall out of this one blend.
            Vector3 unmet = aDes - a; unmet.y = 0f;
            float need = unmet.magnitude / Mathf.Max(0.05f, e.accel);
            Vector3 aFlat = Flat(aDes);
            float burnYaw = aFlat.sqrMagnitude > 1e-4f ? YawOf(aFlat) : p.yaw;
            float want;
            if (!p.faceSet)
            {
                // No guns to point: the nose follows the burn, or the motion when coasting.
                Vector3 vf = Flat(p.vel);
                want = aFlat.sqrMagnitude > 0.04f ? burnYaw : vf.sqrMagnitude > 0.04f ? YawOf(vf) : p.yaw;
            }
            else
            {
                // (Play-test fix: at facePri 1 the nose stays on the guns' bearing outright.)
                float wBurn = Mathf.Clamp01((need - 0.15f) * 1.4f) * (1f - Mathf.Clamp01(p.facePri));
                want = p.faceYaw + Mathf.DeltaAngle(p.faceYaw, burnYaw) * wBurn;
                want += e.crabDeg * wBurn;
            }
            if (!p.faceSet) want += e.crabDeg * Mathf.Clamp01(main);
            float err = Mathf.DeltaAngle(p.yaw, want);
            float wantRate = Mathf.Clamp(err * YawGain, -e.turnPort, e.turnStbd);
            p.yawRate = Mathf.MoveTowards(p.yawRate, wantRate, e.turnAccel * h);
            p.yaw = Mathf.Repeat(p.yaw + p.yawRate * h + 180f, 360f) - 180f;
        }

        p.outMain = main; p.outRetro = retro; p.outStbd = stb; p.outPort = prt; p.outUp = up; p.outDown = dn;
        // Steady rotation needs no thrust; STARTING or stopping one does — that is when the nose / tail jets fire.
        p.outYaw = Mathf.Clamp((p.yawRate - lastRate) / Mathf.Max(1e-3f, e.turnAccel * dt), -1f, 1f);

        // ---- attitude for the drawing: bank into the turn (and the slide), pitch with the climb ----
        float speed = Flat(p.vel).magnitude;
        float bankWant = Mathf.Clamp(-p.yawRate * 0.35f * Mathf.Clamp01(speed / 1.5f) - p.latAcc * 2.5f, -40f, 40f);
        p.bank = Mathf.Lerp(p.bank, bankWant, Damp(3.5f, dt));
        float pitchWant = -Mathf.Clamp(p.vel.y * 8f + p.vertAcc * 3f, -18f, 18f);
        p.pitch = Mathf.Lerp(p.pitch, pitchWant, Damp(3f, dt));
    }

    // ============================================================================================
    // THE LIGHTS — engines and RCS from the jets actually doing the work (UnitModelRenderer calls this)
    // ============================================================================================
    static readonly Color RcsColour = new Color(0.82f, 0.92f, 1f, 1f);

    public static void DriveLights(Unit u, ShipLights l, float dt)
    {
        if (l == null || !Flying(u, out var p)) return;
        l.SetPiloted(true);
        bool cold = p.man == Manoeuvre.Lurk || (p.style.glide && p.outMain < 0.15f);
        l.SetThrottle(Mathf.Max(cold ? 0.02f : 0.08f, p.outMain));
        if (p.boostT > 0f) l.Afterburn(1f);

        p.puffIn -= dt;
        if (p.puffIn > 0f) return;
        // The strongest jet this frame gets a puff (rate-limited: a puff, not a stream).
        float best = 0.25f; int which = -1;
        if (p.outRetro > best) { best = p.outRetro; which = 0; }
        if (p.outStbd > best) { best = p.outStbd; which = 1; }
        if (p.outPort > best) { best = p.outPort; which = 2; }
        if (p.outUp > best) { best = p.outUp; which = 3; }
        if (p.outDown > best) { best = p.outDown; which = 4; }
        if (Mathf.Abs(p.outYaw) > best) { best = Mathf.Abs(p.outYaw); which = 5; }
        if (which < 0) return;
        p.puffFore = !p.puffFore;
        float along = p.puffFore ? 0.6f : -0.6f;
        float k = Mathf.Clamp01(best);
        switch (which)
        {
            case 0: l.RcsPuff(new Vector3(0f, 0f, -1f), 0.9f, k, RcsColour); break;   // braking: jets at the bow fire forward
            case 1: l.RcsPuff(new Vector3(1f, 0f, 0f), along, k, RcsColour); break;   // pushed starboard: jets fire to port
            case 2: l.RcsPuff(new Vector3(-1f, 0f, 0f), along, k, RcsColour); break;
            case 3: l.RcsPuff(new Vector3(0f, 1f, 0f), along, k, RcsColour); break;
            case 4: l.RcsPuff(new Vector3(0f, -1f, 0f), along, k, RcsColour); break;
            default:
            {
                // A yaw kick to starboard: the bow jet pushes starboard and the stern jet port (and vice versa).
                float sgn = p.outYaw > 0f ? 1f : -1f;
                l.RcsPuff(new Vector3(sgn, 0f, 0f), 0.8f, k, RcsColour);
                l.RcsPuff(new Vector3(-sgn, 0f, 0f), -0.8f, k, RcsColour);
                break;
            }
        }
        p.puffIn = Mathf.Lerp(0.25f, 0.07f, k);
    }

    // ============================================================================================
    // GUNS — where they bear, read once per kit refresh
    // ============================================================================================
    static float BinBearing(int b) => b * (360f / Bins) - 180f;
    static int BinOf(float bearing)
    {
        float b = Mathf.Repeat(bearing + 180f, 360f);
        return Mathf.Clamp(Mathf.RoundToInt(b / (360f / Bins)) % Bins, 0, Bins - 1);
    }

    static void ReadGuns(Pilot p)
    {
        var lo = CombatManager.LoadoutOf(p.u, out var arcs);
        for (int b = 0; b < Bins; b++) p.bins[b] = 0f;
        p.fwd = p.port = p.stbd = p.aft = p.turret = p.spinal = 0f;
        p.maxReach = 0f; p.spinalReach = 0f;
        float total = 0f, mx = 0f, mz = 0f;
        if (lo != null)
        {
            for (int k = 0; k < lo.Length; k++)
            {
                var w = lo[k];
                if (w == null || w.attackShare <= 0f) continue;   // point defence fires on its own
                float s = w.attackShare;
                total += s;
                if (w.range > p.maxReach) p.maxReach = w.range;
                FiringArc[] a = arcs != null && k < arcs.Length ? arcs[k] : null;
                float widest = 0f;
                if (a != null) for (int j = 0; j < a.Length; j++) widest = Mathf.Max(widest, a[j].width);
                if (a == null || a.Length == 0 || widest >= 359f)
                {
                    p.turret += s;
                    for (int b = 0; b < Bins; b++) p.bins[b] += s;
                    continue;
                }
                for (int b = 0; b < Bins; b++) if (FiringArcs.Covers(a, BinBearing(b))) p.bins[b] += s;
                float fr = a[0].facing * Mathf.Deg2Rad;
                mx += Mathf.Sin(fr) * s; mz += Mathf.Cos(fr) * s;
                // Classified by the main arc: a wide turret (270°) covers most bearings and counts as a turret; a
                // narrow forward arc is a spinal / fixed bow gun; heavy batteries (120°) count to the side they face.
                if (widest >= 240f) { p.turret += s; continue; }
                if (a.Length == 1 && widest <= 60f && Mathf.Abs(Mathf.DeltaAngle(a[0].facing, 0f)) <= 15f)
                {
                    p.spinal += s;
                    if (w.range > p.spinalReach) p.spinalReach = w.range;
                    continue;
                }
                if (FiringArcs.Covers(a, 0f)) p.fwd += s;
                if (FiringArcs.Covers(a, 90f)) p.stbd += s;
                if (FiringArcs.Covers(a, -90f)) p.port += s;
                if (FiringArcs.Covers(a, 180f)) p.aft += s;
            }
        }
        p.armed = total > 0f;
        if (total > 0f)
        {
            float inv = 1f / total;
            p.fwd *= inv; p.port *= inv; p.stbd *= inv; p.aft *= inv; p.turret *= inv; p.spinal *= inv;
            for (int b = 0; b < Bins; b++) p.bins[b] *= inv;
        }
        p.effReach = CombatSpace.EffectiveReach(lo);
        p.accReach = CombatSpace.AccurateRange(lo);   // round 2: where its guns actually hit

        // The best bearings: overall (ties to the guns' mean facing, else the bow), each beam, and astern.
        float meanFacing = (mx * mx + mz * mz) > 1e-6f ? Mathf.Atan2(mx, mz) * Mathf.Rad2Deg : 0f;
        p.bestBearing = BestBin(p.bins, -180f, 180f, meanFacing, 0f);
        p.stbdBearing = BestBin(p.bins, 15f, 165f, 90f, 90f);
        p.portBearing = BestBin(p.bins, -165f, -15f, -90f, -90f);
        float aS = BestBin(p.bins, 120f, 180f, 180f, 180f), aP = BestBin(p.bins, -180f, -120f, -180f, 180f);
        p.aftBearing = p.bins[BinOf(aS)] >= p.bins[BinOf(aP)] ? aS : aP;
    }

    /// The bearing in [lo, hi] with the most guns bearing; ties go to the one nearest `prefer`; `none` if no gun
    /// bears anywhere in the range.
    static float BestBin(float[] bins, float lo, float hi, float prefer, float none)
    {
        float best = 0f, bearing = none, bestGap = float.MaxValue;
        for (int b = 0; b < Bins; b++)
        {
            float br = BinBearing(b);
            if (br < lo - 0.01f || br > hi + 0.01f) continue;
            float v = bins[b];
            float gap = Mathf.Abs(Mathf.DeltaAngle(br, prefer));
            if (v > best + 1e-4f || (v > 1e-4f && Mathf.Abs(v - best) <= 1e-4f && gap < bestGap))
            { best = v; bearing = br; bestGap = gap; }
        }
        return bearing;
    }

    // ============================================================================================
    // HELPERS
    // ============================================================================================
    static Vector3 BowOf(float yaw) { float r = yaw * Mathf.Deg2Rad; return new Vector3(Mathf.Sin(r), 0f, Mathf.Cos(r)); }
    static Vector3 StbdOf(float yaw) { float r = yaw * Mathf.Deg2Rad; return new Vector3(Mathf.Cos(r), 0f, -Mathf.Sin(r)); }
    static float YawOf(Vector3 v) => Mathf.Atan2(v.x, v.z) * Mathf.Rad2Deg;
    static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }
    static float Damp(float rate, float dt) => 1f - Mathf.Exp(-rate * Mathf.Max(0f, dt));
}

// ============================================================================================
// PILOT STYLE (2026-12-14 flight model) — how each race FLIES, on top of what its hulls can do
//
//   TERRANS     disciplined: broadsides by preference, wingmen in echelon and line astern, by-the-book
//               jinks, afterburner on the run in.
//   AQUARII     the shoal: quick, swirling swarm passes that always curl the same way, lots of jink, a
//               swimmer's rise and fall (their weave's vertical).
//   PYROTHIANS  head-on RAM runs: pass almost through the target, short extend, little dodging, always on
//               the afterburner.
//   CRYITHN     slow, precise, long-range: smooth control, wide passes, no afterburner, GLIDE with engines
//               cold when holding the range band.
//   SYLVANS     rooted: rotate on station to turn fresh armour to the enemy (their doctrine's HOLD), slow sway.
//
// The jink SHAPE stays the doctrine's weave (RaceDoctrine.weave*), so every race still evades equally.
// ============================================================================================
public sealed class PilotStyle
{
    // 2026-12-15 even-mirror fix: speed is no longer applied in a fight (CombatSpeedMult), jink only shapes the
    // jink (wider/slower or tighter/quicker at the same peak speed), and response applies off the line only.
    public float speed = 1f;        // kept for the record of each race's feel; not a combat multiplier
    public float jink = 1f;         // jink SHAPE: >1 wider and slower, <1 tighter and quicker
    public float response = 2.2f;   // correction gain off the line (returning, transit, formation): low = smooth glide
    public float passOffset = 1f;   // attack-run pass distance from the target
    public float extend = 1f;       // how far past it before coming about
    public float armour = 0.4f;     // HOLD: weight of fresh armour against guns bearing
    public float discipline = 0.5f; // >= 0.5: wingmen keep station on their lead
    public bool broadside, ram, swirl, glide, boost = true;

    static readonly PilotStyle Default = new PilotStyle();
    static readonly PilotStyle[] bySpecies = Build();

    public static PilotStyle For(RaceDoctrine flight)
    {
        if (flight == null || flight.species < 0 || flight.species >= bySpecies.Length) return Default;
        return bySpecies[flight.species] ?? Default;
    }

    static PilotStyle[] Build()
    {
        var s = new PilotStyle[5];
        s[TechContentSpecies.Terrans] = new PilotStyle { discipline = 0.9f, broadside = true };
        s[TechContentSpecies.Aquarii] = new PilotStyle { speed = 1.15f, jink = 1.2f, passOffset = 1.2f, extend = 0.8f, swirl = true, discipline = 0.2f, response = 2.6f };
        s[TechContentSpecies.Pyrothians] = new PilotStyle { speed = 1.1f, jink = 0.5f, passOffset = 0.35f, extend = 0.55f, ram = true, discipline = 0.4f, response = 2.8f };
        s[TechContentSpecies.Cryithn] = new PilotStyle { speed = 0.8f, jink = 0.6f, passOffset = 1.3f, extend = 1.3f, glide = true, boost = false, discipline = 0.7f, response = 1.4f };
        s[TechContentSpecies.Sylvans] = new PilotStyle { speed = 0.85f, jink = 0.7f, armour = 1.2f, discipline = 0.6f, response = 1.8f };
        return s;
    }
}
