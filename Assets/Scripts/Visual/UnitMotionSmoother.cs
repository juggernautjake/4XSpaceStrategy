using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// SMOOTHER SHIP MOTION — the presentation-only helpers UnitModelRenderer calls (2026-12-10)
//
// "Make the ship animations and rendering smoother and not so jittery."
//
// NOTHING HERE TOUCHES THE SIMULATION. UnitManager still owns where a ship is (travelFrom / travelTo /
// travelElapsed, FlightEase) and when it arrives; every ETA, interception and save is unchanged. These
// helpers only decide how the DRAWN hull gets from where it was drawn last frame to where the
// simulation says it is now. What was found, and what each helper fixes:
//
//   1. ORBIT INSERTION STOPPED DEAD (Settle).  A hull arrives still moving — it trails its marker by a
//      few units under the momentum model and closes at its approach speed — and the old settle eased
//      the jump to the orbit slot along a SmoothStep, whose velocity starts at ZERO. So the hull froze
//      on the frame it arrived and then accelerated into its slot: a visible stop-start hitch at every
//      arrival. SettleStart/SpringToZero run a critically damped spring seeded with the hull's real
//      velocity, so it carries its momentum and curves into the slot (no overshoot to speak of: the
//      seed is clamped to what the gap can absorb).
//
//   2. DEPARTURES TUGGED BACKWARDS (BeginDeparture/DepartureOffset).  The simulation's marker leaves
//      from the world's CENTRE while the hull sits on its orbit slot, so the first thing the momentum
//      model did was chase a marker behind or beside it. The gap the hull starts with is now carried
//      on the marker and eased away over the burn (and held for an FTL charge, which the hull waits
//      out on its slot instead of sliding into the planet's middle).
//
//   3. THE MARKER STEPPED INSIDE A FRAME (SubMarker).  At 5x or on a slow frame the integrator is
//      sub-stepped (SteerStep), but every sub-step chased the END-of-frame marker — a staircase target.
//      The sub-steps now chase the marker interpolated across the frame.
//
//   4. THE BANK CHATTERED, AND LEANED THE WRONG WAY (Bank/YawOff).  Roll came from "angle still to turn",
//      measured with Quaternion.Angle on the CURRENT rotation — which includes the roll itself, so a
//      banked ship flying straight read as off-course, and the left/right sign came from a dot product
//      that flips with noise near zero. Result: a few degrees of roll shimmer on every straight run.
//      The sign also leaned OUT of turns (AngleAxis(+a, forward) is a LEFT bank in Unity, and right
//      turns got +a). Roll now follows the heading's turn RATE, filtered, through a critically damped
//      spring, leaning into the turn like the docked ring (which banks -9 degrees = into its clockwise
//      curve).
//
//   5. FOLLOWING THE ROOT, NOT THE HULL (DrawnCentre).  Anything that tracks a ship — the camera, the
//      markers, the status icons — read transform.position, which is the mesh PIVOT. For a hull whose
//      pivot is off its centre, that point circles the hull as it turns; a docked ship turns a full lap
//      per orbit, so the camera locked on it traced a little loop. The visual centre is what to track.
//
// Per-unit state lives in a dictionary here so the renderer's Model class only grows by the settle
// velocity; stale entries are pruned every few seconds. No allocation per frame once a unit has an entry.
// ============================================================================================
public static class UnitMotionSmoother
{
    class State
    {
        // departure
        public Vector3 departOffset;
        public bool departing;
        // sub-step marker
        public Vector3 prevMarker;
        public int prevFrame = -10;
        // bank
        public Vector3 lastHeading;
        public bool haveHeading;
        public float yawRate;      // filtered, degrees per (scaled) second
        public float bank, bankVel;
        public int bankFrame = -10;
        public int seenFrame;
    }

    static readonly Dictionary<Unit, State> states = new Dictionary<Unit, State>();
    static readonly List<Unit> scratchStale = new List<Unit>();
    static float nextPrune;

    static State Get(Unit u)
    {
        if (!states.TryGetValue(u, out var s)) { s = new State(); states[u] = s; }
        s.seenFrame = Time.frameCount;
        if (Time.unscaledTime >= nextPrune) Prune();
        return s;
    }

    /// Drop entries for ships nobody has asked about for a while (destroyed, scrapped, or no longer drawn).
    static void Prune()
    {
        nextPrune = Time.unscaledTime + 5f;
        scratchStale.Clear();
        int cutoff = Time.frameCount - 600;
        foreach (var kv in states)
            if (kv.Key == null || kv.Key.IsDestroyed || kv.Value.seenFrame < cutoff) scratchStale.Add(kv.Key);
        for (int i = 0; i < scratchStale.Count; i++) states.Remove(scratchStale[i]);
        scratchStale.Clear();
    }

    /// A jump this far in one frame is a teleport (a jump drive, a wormhole, an F10 rebuild) — never eased.
    public const float TeleportDistance = 40f;

    // ---- 1. settling into orbit with momentum ------------------------------------------------------

    /// How stiff the arrival spring is (per second). Critically damped: ~95% of the gap closed in about
    /// 1.2 s, the same feel as the old 1.4 s SmoothStep but starting at the hull's own speed.
    public const float SettleOmega = 4f;

    /// The relative velocity a settle starts with: the hull's flight velocity, horizontal, clamped so the
    /// spring can absorb it within the gap (a warp-speed arrival must not fling the hull past its slot).
    public static Vector3 SettleStartVelocity(Vector3 flightVel, Vector3 offset)
    {
        Vector3 v = new Vector3(flightVel.x, 0f, flightVel.z);
        float cap = Mathf.Min(30f, 1.5f * SettleOmega * offset.magnitude);
        return Vector3.ClampMagnitude(v, cap);
    }

    /// One exact step of a critically damped spring pulling `x` (with velocity `v`) to zero. Exact for any
    /// dt, so it is the same at 1x, 5x and on a hitching frame. dt = 0 (paused) leaves it untouched.
    public static void SpringToZero(ref Vector3 x, ref Vector3 v, float omega, float dt)
    {
        if (dt <= 0f) return;
        float e = Mathf.Exp(-omega * dt);
        Vector3 temp = (v + omega * x) * dt;
        v = (v - omega * temp) * e;
        x = (x + temp) * e;
    }

    /// Scalar version, for the bank.
    static void SpringTo(ref float x, ref float v, float target, float omega, float dt)
    {
        if (dt <= 0f) return;
        float e = Mathf.Exp(-omega * dt);
        float d = x - target;
        float temp = (v + omega * d) * dt;
        v = (v - omega * temp) * e;
        x = target + (d + temp) * e;
    }

    // ---- 2. departures --------------------------------------------------------------------------------

    /// How long (scaled seconds) the departure gap takes to fold into the course, and the share of the
    /// trip after which it is gone whatever the leg's length.
    const float DepartSeconds = 1.6f, DepartProgress = 0.3f;

    /// Called on the frame a parked hull starts a trip: `gap` = where the hull is drawn − the marker.
    public static void BeginDeparture(Unit u, Vector3 gap)
    {
        if (u == null) return;
        var s = Get(u);
        gap.y = 0f;   // the height eases on its own (UnitModelRenderer, HeightEaseRate)
        s.departing = gap.sqrMagnitude < TeleportDistance * TeleportDistance && gap.sqrMagnitude > 1e-8f;
        s.departOffset = s.departing ? gap : Vector3.zero;
    }

    /// What to add to the marker this frame: the starting gap, eased out as the trip gets going. Held in
    /// full while an FTL drive charges (the hull waits on its slot), and released when the next leg starts.
    public static Vector3 DepartureOffset(Unit u)
    {
        if (u == null || !states.TryGetValue(u, out var s) || !s.departing) return Vector3.zero;
        if (u.status != UnitStatus.Traveling) { s.departing = false; return Vector3.zero; }
        if (u.ftlPhase == FtlTravel.PhaseCharge) return s.departOffset;
        float k = Mathf.Max(u.travelElapsed / DepartSeconds, u.TravelProgress / DepartProgress);
        if (k >= 1f) { s.departing = false; return Vector3.zero; }
        float ease = k * k * (3f - 2f * k);
        return s.departOffset * (1f - ease);
    }

    // ---- 3. the marker across a frame's sub-steps -----------------------------------------------------

    /// The marker for sub-step `i` of `n`: interpolated from last frame's marker to this one, so a long
    /// frame's sub-steps chase a moving point instead of a staircase. The last sub-step records the marker.
    public static Vector3 SubMarker(Unit u, Vector3 marker, int i, int n)
    {
        if (u == null) return marker;
        var s = Get(u);
        Vector3 result = marker;
        bool fresh = s.prevFrame == Time.frameCount - 1 || s.prevFrame == Time.frameCount;
        if (n > 1 && fresh && (marker - s.prevMarker).sqrMagnitude < TeleportDistance * TeleportDistance)
            result = Vector3.Lerp(s.prevMarker, marker, (i + 1f) / n);
        if (i >= n - 1) { s.prevMarker = marker; s.prevFrame = Time.frameCount; }
        return result;
    }

    // ---- 4. banking ---------------------------------------------------------------------------------------

    /// Degrees of roll per degree-per-second of turn, the most a hull ever banks, and how fast it follows.
    const float BankPerTurnRate = 0.35f, MaxBank = 30f, BankOmega = 5f, YawFilterRate = 6f;

    /// The roll (degrees, about the hull's forward axis, Unity's sign: negative = right wing down) for a hull
    /// heading along `heading` (horizontal) at `speed` world units per second. Leans INTO the turn in
    /// proportion to how fast it is turning — and only once it is really moving: a hull creeping onto its
    /// marker swings its nose about without rolling (the heading is noise there, not a turn).
    public static float Bank(Unit u, Vector3 heading, float speed, float dt)
    {
        if (u == null) return 0f;
        var s = Get(u);
        heading.y = 0f;
        // Not banked last frame (it was parked, or not drawn): start level, with no turn history, so the
        // first frame of a new trip never reads the whole swing since the last one as one frame's turn.
        if (s.bankFrame < Time.frameCount - 1) { s.haveHeading = false; s.yawRate = 0f; s.bank = 0f; s.bankVel = 0f; }
        s.bankFrame = Time.frameCount;
        if (dt <= 0f || heading.sqrMagnitude < 1e-8f) return s.bank;
        heading.Normalize();
        float rate = 0f;
        if (s.haveHeading) rate = Vector3.SignedAngle(s.lastHeading, heading, Vector3.up) / dt;   // + = turning right
        s.lastHeading = heading;
        s.haveHeading = true;
        s.yawRate += (rate - s.yawRate) * (1f - Mathf.Exp(-YawFilterRate * dt));
        float want = Mathf.Clamp(-s.yawRate * BankPerTurnRate, -MaxBank, MaxBank) * Mathf.Clamp01(speed / 2f);
        SpringTo(ref s.bank, ref s.bankVel, want, BankOmega, dt);
        return s.bank;
    }

    /// How far a hull's nose is off the wanted heading, YAW ONLY — the roll a banked hull carries is not
    /// "off course" (it used to inflate the turn rate and the bank it was derived from).
    public static float YawOff(Quaternion current, Quaternion want)
    {
        Vector3 a = current * Vector3.forward; a.y = 0f;
        Vector3 b = want * Vector3.forward; b.y = 0f;
        if (a.sqrMagnitude < 1e-8f || b.sqrMagnitude < 1e-8f) return Quaternion.Angle(current, want);
        return Vector3.Angle(a, b);
    }

    // ---- the course a ship is flying (2026-12-10: hyperlane legs are CURVED) -----------------------------

    /// Where the simulation's marker is along the current leg — FtlTravel.TravelPoint through the flight ease,
    /// exactly what UnitManager.UnitPos returns for a travelling ship (a hyperlane transit follows its curve).
    public static Vector3 CoursePoint(Unit u)
        => FtlTravel.TravelPoint(u, UnitManager.FlightEase(u.TravelProgress));

    /// The direction of the course AT the ship: the curve's tangent on a hyperlane, the straight leg
    /// elsewhere. What a formation stands off and a hull points along (the endpoints' chord would put a
    /// wedge sideways across a curving lane).
    public static Vector3 CourseDir(Unit u)
    {
        if (u == null) return Vector3.forward;
        Vector3 chord = u.travelTo - u.travelFrom;
        if (u.ftlPhase != FtlTravel.PhaseTransit || u.ftlMode != (int)FtlMethod.Hyperlane) return chord;
        float e = UnitManager.FlightEase(u.TravelProgress);
        Vector3 d = FtlTravel.TravelPoint(u, Mathf.Min(1f, e + 0.01f)) - FtlTravel.TravelPoint(u, Mathf.Max(0f, e - 0.01f));
        return d.sqrMagnitude > 1e-8f ? d : chord;
    }

    // ---- 5. where a ship is drawn -------------------------------------------------------------------------

    /// The drawn hull's visual centre (a meshed ship), else the token's / transform's position. What the
    /// camera, the markers and the status icons track.
    public static Vector3 DrawnCentre(Unit u, Transform t)
    {
        var r = UnitModelRenderer.Instance;
        if (r != null && r.TryCentre(u, out Vector3 c)) return c;
        return t != null ? t.position : Vector3.zero;
    }
}
