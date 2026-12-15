using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// SHIP HANDLING (2026-12-14 flight model) — what a hull can do in a fight, read off where its drives are
//
// "The manoeuvres and mechanics should make sense with the physics and build of the ships."
//
// ShipPerformance already turns a design into ONE acceleration (main thrust / mass, less a thrust line that
// sits off the centre of mass) and ONE turn rate (agility x handling). That is enough for a ship crossing a
// system. It is not enough for a ship in a knife fight, where the question is not "how fast" but "which
// ways": can it slide sideways while its guns stay on the target, can it stop without turning round, does
// it crab because its drives are all on one side. Those answers are in the layout, drive by drive, and
// this file reads them out ONCE per design (cached) as plain ratios. CombatFlight scales them by the same
// numbers the travel model uses (ShipPhysics: spool time, base turn rate, drive damage), so a hull's combat
// flying and its cruising can never disagree about how heavy it is.
//
// ---- INPUTS (per design, exposed drive systems only, as ShipDesignStats counts them) ----------------
//
//   Each drive tile pushes the ship along ShipPieces.Forward(rot) (RotYaw / RotPitch only — the REFLECT
//   bit the hull-shapes work adds to rot is ignored there) with its component's `thrust`:
//     forward (+x)          MAIN drive          -> main
//     backward (-x)         RETRO               -> retro
//     sideways (+y / -y)    lateral RCS         -> starboard / port push, and YAW torque  (lever = x - CoM)
//     vertical (+z / -z)    dorsal / ventral    -> lift up / down, and PITCH torque       (lever = x - CoM)
//   Mass and centre of mass exactly as ShipLayout.Analyse (tile mass + the hull's structure share).
//
// ---- OUTPUTS (ratios to the main drive; CombatFlight turns them into world units) -----------------
//
//   retroRatio            (retro drives / main) + attitude x 1.2       brake = accel x retroRatio
//   strafeStbd / Port     (side drives / main) + attitude              strafe = accel x ratio
//   liftUp / Down         vertical push / main
//   yawStbd / yawPort     yaw torque each way (side drives + attitude + gimbal + differential) / (main x half length)
//                         turn = ShipPhysics.BaseTurnRate x lerp(0.8, 1.3, yaw score)  — and it can be
//                         LOPSIDED: a single bow thruster turns one way far better than the other
//   crabDeg               main drives off the centre line push the nose round; RCS on the right side
//                         can trim half of that out. What is left is flown as a CRAB: the nose sits this
//                         many degrees off the burn (+ = nose to starboard). A symmetric hull flies straight.
//   rcs (0..1)            how well it can side-slip: 0 = must turn its nose to change course and must
//                         flip-and-burn to stop; 1 = strafes and jukes with its guns still on target
//
// ---- WHAT EVERY HULL HAS ANYWAY (2026-12-14 flight model, play-test fix) ----------------------------
//
// The first play-test read ZERO for everything but main thrust on every standard design (Corvette to
// Titan): the standard layouts carry only aft-facing drives, and there is no "RCS block" in the parts
// catalogue at all — so a profile built only from sideways drive tiles said nothing. Real hulls steer
// with three things besides dedicated side drives, and now all three are read from the layout:
//
//   ATTITUDE JETS   cold-gas quads every hull carries (not a designer part). Their share of the main burn
//                   falls with hull size — a corvette's quads shove it about, a titan's barely trim it:
//                   attitude = lerp(0.24, 0.07, tiles 6..400). Gives every hull retro (x1.2), strafe (x1),
//                   lift (x0.8) and yaw (x0.8) on top of any real drives.
//   GIMBAL          a main drive steers by swivelling its nozzle (8°): yaw torque = thrust x sin 8° x how
//                   far AFT of the centre of mass it sits. A long hull with its drives at the stern turns on
//                   its engines; a stubby one with drives amidships cannot.
//   DIFFERENTIAL    drives spread across the beam turn the hull by throttling one side: torque ~ thrust x
//                   its distance off the centre line (x0.35, the share a pilot can spare from the burn).
//
// So the profile is never all zeros, and it differs by design: size, where the drives sit, how wide they
// are spread, and any real side / retro / dorsal drives a designer adds (rotated drive tiles).
// Catalogue ships (no layout) get one middle-of-the-road profile.
//
// Synergy rules (ShipSynergy, another session's work) may later reward balanced drives; this file stays
// plain values and owns only the physics.
// ============================================================================================
public sealed class ShipHandling
{
    // ---- floors (a damaged or odd hull still corrects a drift), as a share of its main-drive acceleration ----
    public const float BaseStrafe = 0.04f, BaseRetro = 0.06f, BaseLift = 0.03f;
    /// A side push of this share of the main drive counts as "full" RCS (rcs score 1).
    const float FullStrafe = 0.30f;
    /// A yaw torque of this share of (main x half length) counts as a full yaw score.
    const float FullYaw = 0.45f;
    const float MaxCrab = 15f;
    // 2026-12-14 play-test fix: the attitude jets, gimbal and differential thrust every hull steers with.
    const float AttitudeSmall = 0.24f, AttitudeBig = 0.07f;
    const float GimbalSin = 0.139f;        // sin 8°
    const float DifferentialShare = 0.35f;

    // ---- raw sums (component thrust) ----
    public float mainThrust, retroThrust, stbdThrust, portThrust, upThrust, downThrust;
    // ---- ratios to the main drive ----
    public float retroRatio, strafeStbd, strafePort, liftUp, liftDown;
    public float yawStbd, yawPort, pitchAuth;
    public float crabDeg;
    // ---- where the steering comes from (2026-12-14 play-test fix; ratios as above) ----
    public float attitude, gimbalYaw, diffYaw;
    // ---- 0..1 scores ----
    public float rcs, yawScore;
    // ---- shape, in tiles ----
    public float length = 3f, beam = 1f;
    public bool fromLayout;

    int stamp;

    /// One profile for every catalogue ship: a competent all-rounder — strafes a little, brakes at a third of
    /// its burn, turns at exactly its ShipPhysics rate (yaw score 0.4 -> x1.0).
    public static readonly ShipHandling Catalogue = new ShipHandling
    {
        retroRatio = 0.20f, strafeStbd = 0.15f, strafePort = 0.15f, liftUp = 0.12f, liftDown = 0.12f,
        yawStbd = 0.18f, yawPort = 0.18f, pitchAuth = 0.15f, crabDeg = 0f, rcs = 0.5f, yawScore = 0.4f,
        attitude = 0.15f, gimbalYaw = 0.06f, diffYaw = 0f,
    };

    static readonly Dictionary<ShipDesign, ShipHandling> cache = new Dictionary<ShipDesign, ShipHandling>();

    /// The handling of the hull this ship was built to (cached per design).
    public static ShipHandling Of(Unit u)
    {
        if (u == null || !u.FromDesign) return Catalogue;
        var d = u.BuiltDesign;
        return d != null ? Of(d) : Catalogue;
    }

    public static ShipHandling Of(ShipDesign d)
    {
        if (d == null || d.parts == null || d.parts.Count == 0) return Catalogue;
        // A layout-built design is immutable (Unit.BuiltDesign parses a fresh one per layout); a library design
        // can be edited in place, so the stamp folds in the library's version and the tile count.
        int st = d.parts.Count * 7919 + ShipDesignLibrary.Version;
        if (cache.TryGetValue(d, out var h) && h.stamp == st) return h;
        if (cache.Count > 512) cache.Clear();   // designs come and go; a refit makes a new one
        h = Analyse(d);
        h.stamp = st;
        cache[d] = h;
        return h;
    }

    public static void ClearCache() => cache.Clear();

    static ShipHandling Analyse(ShipDesign d)
    {
        var h = new ShipHandling { fromLayout = true };
        var systems = d.Systems();

        // ---- mass and centre of mass, exactly as ShipLayout.Analyse ----
        int a = d.parts.Count;
        float structure = d.WeightedSize * DesignBalance.Current.hullMassPerSize / Mathf.Max(1, a);
        float m = 0f, cx = 0f, cy = 0f, cz = 0f;
        foreach (var p in d.parts)
        {
            float pm = ShipDesign.TileMass(ShipComponents.Get(p.id)) + structure;
            m += pm; cx += pm * (p.x + 0.5f); cy += pm * (p.y + 0.5f); cz += pm * p.z;
        }
        m = Mathf.Max(0.001f, m);
        cx /= m; cy /= m; cz /= m;
        d.Bounds(out int x0, out int y0, out int x1, out int y1);
        h.length = Mathf.Max(1f, x1 - x0 + 1);
        h.beam = Mathf.Max(1f, y1 - y0 + 1);
        float halfLen = Mathf.Max(1f, h.length * 0.5f);

        // ---- every exposed drive tile, by which way it pushes ----
        float yawMain = 0f, yawS = 0f, yawP = 0f, pitch = 0f, total = 0f, gimbal = 0f, spread = 0f;
        foreach (var sys in systems)
        {
            if (sys == null || sys.Count == 0) continue;
            var c = ShipComponents.Get(sys[0].id);
            if (c == null || c.kind != ComponentKind.Thruster || c.thrust <= 0f || !d.SystemExposed(sys)) continue;
            foreach (var p in sys)
            {
                // Forward() reads RotYaw / RotPitch only, so a REFLECT bit (rot 16+) cannot confuse it.
                Vector3Int f = ShipPieces.Forward(p.rot);
                float t = c.thrust;
                float rx = p.x + 0.5f - cx, ry = p.y + 0.5f - cy;
                total += t;
                if (f.x > 0)
                {
                    h.mainThrust += t;
                    // Yaw torque, + = nose to starboard: rx·Fy − ry·Fx. A main drive sitting to starboard of
                    // the centre of mass swings the nose to PORT.
                    yawMain += -ry * t;
                    // Gimbal lever: how far AFT of the centre of mass the nozzle sits (in half-lengths, capped).
                    gimbal += t * Mathf.Min(halfLen, Mathf.Max(0f, -rx));
                    // Differential: how far off the centre line (one side throttles back, the other pushes).
                    spread += t * Mathf.Min(h.beam * 0.5f, Mathf.Abs(ry));
                }
                else if (f.x < 0) h.retroThrust += t;
                else if (f.y != 0)
                {
                    if (f.y > 0) h.stbdThrust += t; else h.portThrust += t;
                    // A side jet ahead of the centre of mass pushing starboard turns the nose starboard.
                    float tq = rx * f.y * t;
                    if (tq > 0f) yawS += tq; else yawP -= tq;
                }
                else if (f.z != 0)
                {
                    if (f.z > 0) h.upThrust += t; else h.downThrust += t;
                    pitch += Mathf.Abs(rx) * t;
                }
            }
        }

        // A hull with every drive turned sideways still has SOMETHING to compare against, or every ratio
        // would be infinite: a quarter of all its thrust stands in for the main drive it does not have.
        float refMain = Mathf.Max(h.mainThrust, total * 0.25f, 0.01f);

        // ---- the steering every hull has anyway (see the header) ----
        h.attitude = Mathf.Lerp(AttitudeSmall, AttitudeBig, Mathf.InverseLerp(6f, 400f, a));
        if (h.mainThrust > 0f)
        {
            h.gimbalYaw = gimbal * GimbalSin / (refMain * halfLen);
            h.diffYaw = spread * DifferentialShare / (refMain * halfLen);
        }

        h.retroRatio = h.retroThrust / refMain + h.attitude * 1.2f;
        h.strafeStbd = h.stbdThrust / refMain + h.attitude;
        h.strafePort = h.portThrust / refMain + h.attitude;
        h.liftUp = h.upThrust / refMain + h.attitude * 0.8f;
        h.liftDown = h.downThrust / refMain + h.attitude * 0.8f;
        float common = h.attitude * 0.8f + h.gimbalYaw + h.diffYaw;
        h.yawStbd = yawS / (refMain * halfLen) + common;
        h.yawPort = yawP / (refMain * halfLen) + common;
        h.pitchAuth = pitch / (refMain * halfLen) + h.attitude * 0.6f + h.gimbalYaw;

        h.rcs = Mathf.Clamp01(0.5f * (h.strafeStbd + h.strafePort) / FullStrafe);
        h.yawScore = Mathf.Clamp01(0.5f * (h.yawStbd + h.yawPort) / FullYaw);

        // ---- the crab: main drives off the centre line, less what the RCS can trim out ----
        if (h.mainThrust > 0f)
        {
            float offsetTiles = Mathf.Abs(yawMain) / h.mainThrust;               // the thrust line's lever
            float trimTiles = 0.5f * (yawMain > 0f ? yawP : yawS) / h.mainThrust; // jets on the right side
            float left = Mathf.Max(0f, offsetTiles - trimTiles - 0.5f);            // half a tile is noise
            float halfBeam = Mathf.Max(1f, h.beam * 0.5f);
            h.crabDeg = Mathf.Sign(yawMain) * Mathf.Min(MaxCrab, left / halfBeam * 20f);
        }
        return h;
    }

    /// One line for the inspector and the agent tests.
    public string Summary()
        => $"main {mainThrust:0.#} retro x{retroRatio:0.00} strafe P/S x{strafePort:0.00}/{strafeStbd:0.00} " +
           $"lift x{liftUp:0.00}/{liftDown:0.00} yaw P/S {yawPort:0.00}/{yawStbd:0.00} crab {crabDeg:0}° rcs {rcs:0.00} " +
           $"yawScore {yawScore:0.00} [attitude {attitude:0.00} gimbal {gimbalYaw:0.00} diff {diffYaw:0.00}; {length:0}x{beam:0} tiles]" +
           (fromLayout ? "" : " (catalogue)");

    // ============================================================================================
    // THE ENVELOPE — the same profile in world units for one ship right now (drive damage included)
    // ============================================================================================

    /// What a ship can do this moment, in world units / degrees per second.
    public struct Envelope
    {
        public float top;          // combat cruise cap (u/s)
        public float accel;        // main-drive acceleration (u/s²)
        public float brake;        // retro (u/s²)
        public float strafeStbd, strafePort, liftUp, liftDown;   // u/s²
        public float turnStbd, turnPort;   // yaw rate each way (deg/s)
        public float turnAccel;    // deg/s²
        public float crabDeg;
        public float agility;      // 0..1, the same scale the old combat weave used
        public float rcs;          // 0..1
    }

    // Combat speeds sit near what the old weave made (a scout peaked around 4-5 u/s): fast enough to read as
    // flying, slow enough that crossing speed — the biggest term in every firing solution — stays in the
    // range the gunnery balance was tuned against. Transit stays the renderer's (tens of u/s).
    public const float TopSlow = 2.2f, TopFast = 7.5f;
    /// Combat burns are short and hard: a ship reaches its combat speed in this share of its cruise spool.
    const float CombatSpoolShare = 0.6f;

    public static Envelope EnvelopeOf(Unit u, ShipHandling h, float speedMult)
    {
        if (h == null) h = Catalogue;
        var e = new Envelope();
        float baseTurn = ShipPhysics.BaseTurnRate(u);                  // agility x handling x drive damage
        e.agility = Mathf.InverseLerp(7f, 60f, baseTurn);
        e.top = Mathf.Lerp(TopSlow, TopFast, e.agility) * ShipPerformance.SpeedMult(u) * Mathf.Max(0.3f, speedMult);
        float spool = Mathf.Max(0.5f, ShipPhysics.SpoolTime(u) * CombatSpoolShare);
        e.accel = Mathf.Max(0.12f, e.top / spool);
        // (The profile's ratios already include the attitude jets every hull has; the floors only matter for
        // an odd or shot-up layout.)
        e.brake = e.accel * Mathf.Clamp(h.retroRatio, BaseRetro, 1.1f);
        e.strafeStbd = e.accel * Mathf.Clamp(h.strafeStbd, BaseStrafe, 0.9f);
        e.strafePort = e.accel * Mathf.Clamp(h.strafePort, BaseStrafe, 0.9f);
        e.liftUp = e.accel * Mathf.Clamp(h.liftUp, BaseLift, 0.8f);
        e.liftDown = e.accel * Mathf.Clamp(h.liftDown, BaseLift, 0.8f);
        float ys = Mathf.Clamp01(h.yawStbd / FullYaw), yp = Mathf.Clamp01(h.yawPort / FullYaw);
        if (!h.fromLayout) { ys = yp = h.yawScore; }
        e.turnStbd = baseTurn * Mathf.Lerp(0.8f, 1.3f, ys);
        e.turnPort = baseTurn * Mathf.Lerp(0.8f, 1.3f, yp);
        e.turnAccel = Mathf.Max(e.turnStbd, e.turnPort) * Mathf.Lerp(2f, 6f, h.yawScore);
        e.crabDeg = h.crabDeg;
        e.rcs = h.rcs;
        return e;
    }
}
