using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// SPACE BATTLE SHIP — one craft in the space battle sandbox: arcade 6-DOF flight, guns, shields, hull and
// (for capital ships and stations) targetable subsystems (2026-12-18)
//
// Jacob: "...fully drivable controllable ... flying vehicles..." — the starfighter play of the big sci-fi
// shooters, in our own designs.
//
// FLIGHT (small craft). Arcade, not Newtonian: the craft turns at its pitch / yaw / roll rates (smoothed, so
// a flick of the stick eases in), its speed eases toward the throttle (boost burns a fuel bar for extra
// speed) and its velocity is pulled back onto its nose by GRIP. DRIFT drops the grip to a fifth and adds a
// turn-rate bonus: the craft slides through a turn while the nose swings round to bring guns to bear, then
// grip comes back as you let go. Capital ships use the same model with tiny rates and slow accelerations.
//
// SHIELDS AND HULL. A shield soaks damage (weapon x shieldMult) and regenerates after shieldDelay unhurt. A
// capital's shield only regenerates while one of its SHIELD GENERATORS lives; with all of them shot off the
// shield collapses for good. Generators sit OUTSIDE the bubble (always hittable); every other subsystem can
// only be hit once the shield is down: engines (speed falls to 20%), turrets (that gun is silent), the hangar
// (no more launches), the bridge (the ship's aim gets worse), point defence, the reactor (the ship breaks up).
//
// Everything is plain data stepped by SbWorld (no physics scene); the GameObject is only the view.
// ============================================================================================
public sealed class SbSub
{
    public string name;
    public SbSubKind kind;
    public Vector3 local;
    public float radius, hp, maxHp;
    public bool exposed;                // outside the shield bubble (shield generators)
    public bool alive = true;
    public Transform view;              // turret heads turn; destroyed parts are hidden
    public float aimYaw, aimPitch;
}

public sealed class SbGun
{
    public SbWeaponSpec spec;
    public Vector3[] mounts;            // local
    public Vector3 side;                // local direction a turret looks along at rest; zero = fixed forward gun
    public int sub = -1;                // the subsystem it belongs to (dead sub = silent gun)
    public float cooldown;
    public int next;
    public int ammo;
    public int fired;
    public SbShip aiTarget; public int aiSub = -1;   // turret's own target (capitals)
    public float thinkT;
    public bool IsTurret => side != Vector3.zero;
}

public sealed class SbShip
{
    public int id, team;
    public SbHull hull;
    public SbHullSpec spec;
    public string name;
    public bool isPlayer;
    public bool alive = true, dying;
    public float dieT;

    // motion
    public Vector3 pos, vel;
    public Quaternion rot = Quaternion.identity;
    public Vector3 angVel;              // deg/s, local (pitch, yaw, roll)
    public float throttle = 0.6f, speed;
    public SbControl ctl;
    public float boostFuel = 1f;
    public bool boosting, drifting;

    // health
    public float hp, shield, maxShield;
    public float lastHurt = -99f;
    public bool shieldBroken;           // capital: every generator is gone
    public float heat; public float overheatT;
    public int flares; public float flareCool;
    public float decoyUntil;            // flares out: seekers may break off

    // weapons and targeting
    public readonly List<SbGun> guns = new List<SbGun>(8);
    public readonly List<SbSub> subs = new List<SbSub>(16);
    public Vector4[] colliders;          // local xyz + radius (capital hull spheres)
    public float boundR;
    public SbShip target; public int targetSub = -1;
    public SbShip lockTarget; public float lockT; public bool locked;
    public int lockGun = -1;
    public float lanceCharge; public bool lanceCharging; public float lanceCool;
    public SbShip lastAttacker;

    // AI and orders
    public SbBrain brain;
    public SbOrder order = SbOrder.Free;
    public SbShip ward;                 // escorts guard this ship
    public bool launchesFighters; public float hangarT;
    public int wave;
    public bool immortal;               // stations under siege: the prize stays (hull floors at 25%)
    public bool jumped;                 // freighters that reached the jump point

    // stats
    public int kills, shotsFired, hits; public float dealt, taken;

    // 2026-12-18 strategic battles (StrategicBattle): per-craft scales so a craft fights with its real Unit's
    // numbers. All 1 (and maxHp = spec.hp) in the sandbox, which never sets them.
    public float maxHp;                 // full hull (spec.hp unless a strategic battle scaled it)
    public float dmgK = 1f;             // x every round this craft lands
    public float armourK = 1f;          // x hull damage it takes (its Unit's armour as a share)
    public float regenK = 1f;           // x the hull spec's shield regeneration
    public float fireK = 1f;            // x gun cooldowns (low combat supply slows the guns)
    public float vsSmallK = 1f;         // x every round it lands on a SMALL craft (2026-12-19 accuracy table)
    public bool screened;               // its Unit carries point defence (the map's PD kills interceptable rounds)
    public float vsScreenedK = 1f;      // x every round it lands on a screened craft (its non-interceptable share)
    public object tag;                  // what the craft stands for (StrategicBattle: its record)
    public bool realHull;               // 2026-12-19: drawn with its Unit's own design mesh (SbRealHull), not SbModels

    // view
    public GameObject go;
    public Transform tr;
    public Transform[] sections;
    public Renderer[] rends;
    public Vector3[] engines;
    public Vector3[] breachPoints;
    public Vector3 hangarMouth;
    public float scarT, ventT;

    public bool Capital => spec.capital;
    public bool Small => !spec.capital;
    public Vector3 Fwd => rot * Vector3.forward;
    public Vector3 Up => rot * Vector3.up;
    public Vector3 Right => rot * Vector3.right;
    public float Hull01 => MaxHp > 0f ? Mathf.Clamp01(hp / MaxHp) : 0f;
    public float MaxHp => maxHp > 0f ? maxHp : spec.hp;
    public float Shield01 => maxShield > 0f ? Mathf.Clamp01(shield / maxShield) : 0f;
    public Vector3 World(Vector3 local) => pos + rot * local;
    public string Label => name;

    public Vector3 SubWorld(int i) => i >= 0 && i < subs.Count ? World(subs[i].local) : pos;
    public bool HasLive(SbSubKind k) { for (int i = 0; i < subs.Count; i++) if (subs[i].alive && subs[i].kind == k) return true; return false; }
    public int CountLive(SbSubKind k) { int n = 0; for (int i = 0; i < subs.Count; i++) if (subs[i].alive && subs[i].kind == k) n++; return n; }
    public int CountAll(SbSubKind k) { int n = 0; for (int i = 0; i < subs.Count; i++) if (subs[i].kind == k) n++; return n; }

    /// Where a shot at this ship should go: a live subsystem if one is picked, else the centre.
    public Vector3 AimPoint(int sub) => sub >= 0 && sub < subs.Count && subs[sub].alive ? SubWorld(sub) : pos;

    public float EngineFactor
    {
        get
        {
            int all = CountAll(SbSubKind.Engine);
            if (all == 0) return 1f;
            int live = CountLive(SbSubKind.Engine);
            return Mathf.Lerp(0.2f, 1f, live / (float)all);
        }
    }

    public SbGun Gun(SbWeaponKind k) { for (int i = 0; i < guns.Count; i++) if (guns[i].spec.kind == k) return guns[i]; return null; }
    public SbGun Guided() { for (int i = 0; i < guns.Count; i++) if (guns[i].spec.Guided && guns[i].mounts != null && !guns[i].IsTurret) return guns[i]; return null; }

    // =========================================================================================
    // flight
    // =========================================================================================

    public void Fly(float dt)
    {
        if (spec.maxSpeed <= 0f)
        {
            // Stations turn slowly on their axis (the view only; their parts are in the local frame).
            rot = Quaternion.Normalize(Quaternion.AngleAxis(1.2f * dt, Up) * rot);
            vel = Vector3.zero; speed = 0f;
            return;
        }
        var c = ctl;
        float eng = EngineFactor;
        drifting = c.drift && Small;
        float rateK = drifting ? 1.35f : 1f;
        Vector3 want = new Vector3(-Mathf.Clamp(c.pitch, -1f, 1f) * spec.pitchRate, Mathf.Clamp(c.yaw, -1f, 1f) * spec.yawRate, -Mathf.Clamp(c.roll, -1f, 1f) * spec.rollRate) * rateK;
        // Boosting stiffens the turn (you trade agility for speed).
        if (boosting) want *= 0.7f;
        float resp = Small ? 7f : 1.2f;
        angVel = Vector3.Lerp(angVel, want, 1f - Mathf.Exp(-resp * dt));
        rot = Quaternion.Normalize(rot * Quaternion.Euler(angVel * dt));

        float target = Mathf.Lerp(spec.minSpeed, spec.maxSpeed, Mathf.Clamp01(c.throttle)) * eng;
        boosting = false;
        if (c.boost && boostFuel > 0.02f && spec.boostSpeed > spec.maxSpeed)
        {
            boosting = true;
            target = spec.boostSpeed * eng;
            boostFuel = Mathf.Max(0f, boostFuel - dt / Mathf.Max(0.5f, spec.boostSeconds));
        }
        else boostFuel = Mathf.Min(1f, boostFuel + dt / Mathf.Max(1f, spec.boostSeconds * 2.2f));
        float acc = spec.accel * (boosting ? 1.8f : 1f);
        speed = Mathf.MoveTowards(speed, target, acc * dt);

        Vector3 fwd = Fwd;
        float grip = drifting ? spec.grip * 0.18f : spec.grip;
        Vector3 wantVel = fwd * speed;
        vel = Vector3.Lerp(vel, wantVel, 1f - Mathf.Exp(-grip * dt));
        // Drifting keeps the momentum but bleeds a little.
        if (drifting) vel *= 1f - 0.12f * dt;
        pos += vel * dt;
    }

    // =========================================================================================
    // health
    // =========================================================================================

    public void Regen(float dt, float now)
    {
        // Shield: capital shields need a live generator.
        bool gens = CountAll(SbSubKind.ShieldGen) == 0 || HasLive(SbSubKind.ShieldGen);
        if (!gens)
        {
            if (!shieldBroken) { shieldBroken = true; shield = 0f; }
        }
        else if (now - lastHurt > spec.shieldDelay && shield < maxShield)
            shield = Mathf.Min(maxShield, shield + spec.shieldRegen * regenK * dt);
        // Heat.
        if (overheatT > 0f) { overheatT -= dt; if (overheatT <= 0f) heat = 0.4f; }
        else heat = Mathf.Max(0f, heat - dt * 0.45f);
        flareCool = Mathf.Max(0f, flareCool - dt);
        lanceCool = Mathf.Max(0f, lanceCool - dt);
        for (int i = 0; i < guns.Count; i++) guns[i].cooldown = Mathf.Max(0f, guns[i].cooldown - dt);
    }

    /// The subsystem nearest a world point, if within its reach (and hittable through the shield).
    public int SubAt(Vector3 world, float slack)
    {
        int best = -1; float bd = float.MaxValue;
        for (int i = 0; i < subs.Count; i++)
        {
            var s = subs[i];
            if (!s.alive) continue;
            float r = s.radius * slack;
            float d = (SubWorld(i) - world).sqrMagnitude;
            if (d < r * r && d < bd) { bd = d; best = i; }
        }
        return best;
    }

    /// Closest approach of the segment a->b to this ship's body: hull spheres (capitals), exposed / open
    /// subsystems, or the bounding sphere (small craft). Returns the hit distance along the segment.
    public bool Segment(Vector3 a, Vector3 b, float pad, out float t, out Vector3 point)
    {
        t = 0f; point = a;
        Vector3 ab = b - a;
        float len = ab.magnitude;
        if (len < 1e-4f) return false;
        Vector3 dir = ab / len;
        // Broad phase.
        if (!SbMath.RaySphere(a, dir, pos, boundR + pad, len, out _)) return false;
        float best = float.MaxValue;
        bool shieldUp = shield > 0.5f;
        if (Small || colliders == null)
        {
            float r = (shieldUp ? spec.radius * 1.15f : spec.radius) + pad;
            if (SbMath.RaySphere(a, dir, pos, r, len, out float h)) best = h;
        }
        else
        {
            float k = shieldUp ? 1.18f : 1f;
            for (int i = 0; i < colliders.Length; i++)
            {
                var c = colliders[i];
                if (SbMath.RaySphere(a, dir, World(c), c.w * k + pad, len, out float h) && h < best) best = h;
            }
            for (int i = 0; i < subs.Count; i++)
            {
                var s = subs[i];
                if (!s.alive) continue;
                if (SbMath.RaySphere(a, dir, SubWorld(i), s.radius + pad, len, out float h) && h < best) best = h;
            }
        }
        if (best == float.MaxValue) return false;
        t = best; point = a + dir * best;
        return true;
    }

    /// Distance from a world point to the hull surface (negative inside), and the outward normal.
    public float Surface(Vector3 p, out Vector3 normal)
    {
        normal = Vector3.up;
        if (Small || colliders == null)
        {
            Vector3 d = p - pos;
            float m = d.magnitude;
            normal = m > 1e-4f ? d / m : Vector3.up;
            return m - spec.radius;
        }
        float best = float.MaxValue;
        for (int i = 0; i < colliders.Length; i++)
        {
            var c = colliders[i];
            Vector3 d = p - World(c);
            float m = d.magnitude;
            float s = m - c.w;
            if (s < best) { best = s; normal = m > 1e-4f ? d / m : Vector3.up; }
        }
        return best;
    }
}

public static class SbMath
{
    /// Ray (unit dir) vs sphere: first hit distance within maxDist (0 when starting inside).
    public static bool RaySphere(Vector3 o, Vector3 dir, Vector3 c, float r, float maxDist, out float t)
    {
        Vector3 oc = o - c;
        float b = Vector3.Dot(oc, dir);
        float cc = oc.sqrMagnitude - r * r;
        t = 0f;
        if (cc <= 0f) return true;
        if (b > 0f) return false;
        float disc = b * b - cc;
        if (disc < 0f) return false;
        t = -b - Mathf.Sqrt(disc);
        return t <= maxDist;
    }

    /// Time for a round at `speed` from `from` to meet a target at p moving at v (0 if it cannot).
    public static float Intercept(Vector3 from, Vector3 p, Vector3 v, float speed)
    {
        Vector3 d = p - from;
        float a = Vector3.Dot(v, v) - speed * speed;
        float b = 2f * Vector3.Dot(v, d);
        float c = Vector3.Dot(d, d);
        if (Mathf.Abs(a) < 1e-3f) return b < 0f ? -c / b : d.magnitude / Mathf.Max(1f, speed);
        float disc = b * b - 4f * a * c;
        if (disc < 0f) return d.magnitude / Mathf.Max(1f, speed);
        float s = Mathf.Sqrt(disc);
        float t1 = (-b - s) / (2f * a), t2 = (-b + s) / (2f * a);
        float t = t1 > 0f && t2 > 0f ? Mathf.Min(t1, t2) : Mathf.Max(t1, t2);
        return t > 0f ? t : d.magnitude / Mathf.Max(1f, speed);
    }

    public static Vector3 Lead(Vector3 from, Vector3 fromVel, SbShip t, int sub, float speed)
    {
        Vector3 p = t.AimPoint(sub);
        Vector3 rel = t.vel - fromVel * 0.0f;
        float time = Intercept(from, p, rel, speed);
        return p + rel * Mathf.Min(time, 6f);
    }

    /// Stick inputs that turn a craft's nose toward a world direction (and roll it into the turn).
    public static void SteerToward(SbShip s, Vector3 dir, ref SbControl c, float gain = 3f, bool bank = true)
    {
        if (dir.sqrMagnitude < 1e-6f) { c.pitch = c.yaw = c.roll = 0f; return; }
        Vector3 local = Quaternion.Inverse(s.rot) * dir.normalized;
        if (local.z < 0f && Mathf.Abs(local.x) < 0.05f && Mathf.Abs(local.y) < 0.05f) local.y = 1f;   // straight behind: loop up
        float yaw = Mathf.Atan2(local.x, local.z), pitch = Mathf.Atan2(local.y, new Vector2(local.x, local.z).magnitude);
        c.yaw = Mathf.Clamp(yaw * gain, -1f, 1f);
        c.pitch = Mathf.Clamp(pitch * gain, -1f, 1f);
        if (bank && s.Small)
        {
            // Bank toward the turn: roll so the turn is mostly a pitch (the strong axis).
            float wantRoll = Mathf.Clamp(Mathf.Atan2(local.x, Mathf.Max(0.1f, local.y + 0.3f)) * 0.9f, -1f, 1f);
            c.roll = Mathf.Clamp(wantRoll * Mathf.Clamp01(Mathf.Abs(yaw) * 2f), -1f, 1f);
        }
        else
        {
            // Level the wings against world up.
            float rollErr = Vector3.SignedAngle(s.Up, Vector3.ProjectOnPlane(Vector3.up, s.Fwd), s.Fwd);
            c.roll = Mathf.Clamp(-rollErr / 30f, -1f, 1f);
        }
    }
}
