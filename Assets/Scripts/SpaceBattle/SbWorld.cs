using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// SPACE BATTLE WORLD — the simulation of the space battle sandbox (2026-12-18)
//
// Jacob: "I want it so that we can do little test battles and stuff in the different settings and
// contexts. I want to be able to have space battles and space station takeovers..."
//
// One plain object owns the fight: the ships (SbShip), the rounds in flight (a fixed pool of structs, no
// allocation), the asteroid field (SbAsteroids), the effects (SbFx) and the score. Step(dt) runs it all at a
// fixed rate — the host calls it from Update with unscaled time (the galaxy is paused while the sandbox is
// open, so nothing here ever reads Time.timeScale), and SpaceBattleSandbox.Simulate calls it in a loop.
//
//   1  brains think (5 Hz, staggered) and steer;      2  ships fly, shields regenerate, guns cool
//   3  guns fire from the controls (player or brain); 4  rounds move, home, hit ships / subsystems / rocks
//   5  point defence shoots down missiles and torpedoes and flak bursts round fighters
//   6  collisions (rocks, capital hulls), the arena edge;  7  deaths: pops, capital break-ups, escape pods
//   8  the mode's script (waves, objectives) — SbModes
//
// HITS. A round is a segment per step, tested against every live enemy (bounding sphere first, then the
// hull spheres and subsystem spheres of capitals). Shields soak first; generators are always hittable,
// other subsystems once the shield is down. Splash damages everything near the blast.
// ============================================================================================
public struct SbRound
{
    public bool on;
    public SbWeaponSpec spec;
    public Vector3 pos, vel;
    public float life, damageK;
    public int team;
    public SbShip owner, homing;
    public int homingSub;
    public Vector3 decoy; public bool chasingDecoy;
    public float trailT;
}

public sealed class SbWorld
{
    public readonly List<SbShip> ships = new List<SbShip>(128);
    public const int MaxRounds = 1536;
    public readonly SbRound[] rounds = new SbRound[MaxRounds];
    public int liveRounds;
    public SbAsteroids rocks;
    public SbFx fx;
    public SbModes mode;
    public Transform root;
    public Vector3 origin;
    public float arenaR = 6000f;
    public float time;
    public int nextId = 1;
    public SbShip player;

    // score
    public readonly int[] kills = new int[2], losses = new int[2], hits = new int[2], shots = new int[2];
    public readonly float[] damage = new float[2];
    public int missilesShotDown, podsLaunched;
    public readonly string[] feed = new string[6];
    public readonly float[] feedT = new float[6];
    public readonly Color[] feedC = new Color[6];
    int feedHead;
    public string banner = ""; public float bannerT;

    public event System.Action<SbShip, SbShip> Killed;      // victim, killer

    // 2026-12-18 strategic battles (StrategicBattle): run after every step (supply, flight from the edge,
    // reserves, the end), and asked before a craft rearms its torpedoes between runs (null = free, the sandbox).
    public System.Action<SbWorld, float> PostStep;
    public System.Func<SbShip, SbGun, bool> Rearm;
    // 2026-12-19 (StrategicBattle.Compare): every hit's damage (shield + hull + subsystem, battle points), shooter
    // first; and a world with no views at all (no GameObjects per craft) for the headless comparison runs.
    public System.Action<SbShip, SbShip, float> Dealt;
    public bool headless;

    public SbWorld(Transform root, Vector3 origin)
    {
        this.root = root; this.origin = origin;
        fx = new SbFx(root);
    }

    // =========================================================================================
    // spawning
    // =========================================================================================

    public SbShip Spawn(SbHull hull, int team, Vector3 localPos, Quaternion rot, string nameOverride = null)
    {
        var spec = SbSpecs.Hull(hull);
        var s = new SbShip
        {
            id = nextId++, team = team, hull = hull, spec = spec,
            pos = origin + localPos, rot = rot,
            hp = spec.hp, maxHp = spec.hp, shield = spec.shield, maxShield = spec.shield, flares = spec.flares,
            name = nameOverride ?? spec.Name(team),
        };
        s.speed = spec.maxSpeed * 0.6f; s.vel = s.Fwd * s.speed; s.throttle = 0.6f;
        var lay = SbModels.Layout(hull, team);
        if (!headless) SbModels.Instantiate(s, lay, root);
        foreach (var g in lay.guns)
            s.guns.Add(new SbGun { spec = g.spec, mounts = g.mounts, side = g.side, sub = g.sub, ammo = g.spec.ammo });
        foreach (var d in lay.subs)
            s.subs.Add(new SbSub { name = d.name, kind = d.kind, local = d.local, radius = d.radius, hp = d.hp, maxHp = d.hp, exposed = d.exposed, view = d.viewIndex >= 0 && s.go != null ? FindView(s, d.viewIndex) : null });
        s.colliders = lay.colliders;
        s.boundR = lay.boundR;
        s.engines = lay.engines;
        s.breachPoints = lay.breachPoints;
        s.hangarMouth = lay.hangarMouth;
        s.launchesFighters = s.HasLive(SbSubKind.Hangar);
        s.hangarT = Random.Range(6f, 14f);
        ships.Add(s);
        SyncView(s);
        return s;
    }

    static Transform FindView(SbShip s, int index)
    {
        var t = s.tr.Find("part" + index);
        if (t == null) foreach (var sec in s.sections) { if (sec == null) continue; t = sec.Find("part" + index); if (t != null) break; }
        return t;
    }

    public void SyncView(SbShip s)
    {
        if (s.tr == null) return;
        s.tr.SetPositionAndRotation(s.pos, s.rot);
    }

    // =========================================================================================
    // the step
    // =========================================================================================

    public void Step(float dt)
    {
        if (dt <= 0f) return;
        time += dt;
        for (int i = 0; i < ships.Count; i++)
        {
            var s = ships[i];
            if (!s.alive || s.dying) continue;
            if (s.brain != null) s.brain.Step(this, dt);
        }
        for (int i = 0; i < ships.Count; i++)
        {
            var s = ships[i];
            if (!s.alive) continue;
            if (s.dying) { StepDying(s, dt); continue; }
            s.Fly(dt);
            s.Regen(dt, time);
            Targeting(s, dt);
            FireControls(s, dt);
            if (s.Capital) Turrets(s, dt);
            Collide(s, dt);
            Edge(s, dt);
            HullFx(s, dt);
        }
        StepRounds(dt);
        if (rocks != null) rocks.Step(dt);
        mode?.Step(this, dt);
        PostStep?.Invoke(this, dt);
        for (int i = ships.Count - 1; i >= 0; i--)
        {
            var s = ships[i];
            if (!s.alive) { if (s.go != null) Object.Destroy(s.go); ships.RemoveAt(i); continue; }
            SyncView(s);
        }
        fx.Step(dt);
        bannerT -= dt;
    }

    // =========================================================================================
    // targeting and lock-on
    // =========================================================================================

    void Targeting(SbShip s, float dt)
    {
        if (s.target != null && (!s.target.alive || s.target.dying || s.target.jumped)) { s.target = null; s.targetSub = -1; }
        if (s.targetSub >= 0 && (s.target == null || s.targetSub >= s.target.subs.Count || !s.target.subs[s.targetSub].alive)) s.targetSub = -1;
        var g = s.Guided();
        if (g == null || g.ammo == 0 || s.target == null) { s.lockT = Mathf.Max(0f, s.lockT - dt * 2f); s.locked = false; s.lockTarget = null; return; }
        Vector3 aim = s.target.AimPoint(s.targetSub) - s.pos;
        float d = aim.magnitude;
        bool inCone = Vector3.Angle(s.Fwd, aim) < g.spec.lockCone && d < g.spec.range;
        // Torpedoes only lock on capital ships; seekers lock on anything.
        if (g.spec.kind == SbWeaponKind.Torpedo && !s.target.Capital) inCone = false;
        if (inCone)
        {
            if (s.lockTarget != s.target) { s.lockTarget = s.target; s.lockT = 0f; }
            s.lockT += dt;
        }
        else s.lockT = Mathf.Max(0f, s.lockT - dt * 1.5f);
        s.locked = inCone && s.lockT >= g.spec.lockTime;
    }

    // =========================================================================================
    // firing
    // =========================================================================================

    void FireControls(SbShip s, float dt)
    {
        var c = s.ctl;
        if (c.flare && s.flares > 0 && s.flareCool <= 0f) DropFlares(s);
        if (s.Capital)
        {
            // Spinal lance: hold fire2 to charge, it fires on full charge.
            if (s.spec.spinal > 0f)
            {
                if (c.fire2 && s.lanceCool <= 0f) { s.lanceCharging = true; s.lanceCharge += dt / 2.5f; }
                else { s.lanceCharging = false; s.lanceCharge = Mathf.Max(0f, s.lanceCharge - dt); }
                if (s.lanceCharge >= 1f) { FireLance(s); s.lanceCharge = 0f; s.lanceCool = SbSpecs.Lance.interval; }
            }
            return;
        }
        if (s.overheatT <= 0f && c.fire1)
            for (int i = 0; i < s.guns.Count; i++)
            {
                var g = s.guns[i];
                if (g.spec.Guided || g.IsTurret || g.spec.kind == SbWeaponKind.Missile) continue;
                if (g.cooldown > 0f || g.ammo == 0) continue;
                FireForward(s, g);
                if (s.overheatT > 0f) break;
            }
        // Secondary: the guided launcher (missiles / torpedoes) or rockets.
        if (c.fire2Down)
        {
            for (int i = 0; i < s.guns.Count; i++)
            {
                var g = s.guns[i];
                if (g.IsTurret || (g.spec.kind != SbWeaponKind.Missile && g.spec.kind != SbWeaponKind.Torpedo)) continue;
                if (g.cooldown > 0f || g.ammo == 0) continue;
                FireForward(s, g);
                break;
            }
        }
    }

    public void FireForward(SbShip s, SbGun g)
    {
        var sp = g.spec;
        int m = g.next++ % Mathf.Max(1, g.mounts.Length);
        Vector3 muzzle = s.World(g.mounts[m]);
        Vector3 dir = s.Fwd;
        // Fixed guns converge on the target's lead when it is near the nose (aim assist, arcade style).
        if (s.target != null && !sp.Homing)
        {
            Vector3 lead = SbMath.Lead(muzzle, s.vel, s.target, s.targetSub, sp.speed);
            Vector3 to = (lead - muzzle).normalized;
            if (Vector3.Angle(dir, to) < (s.isPlayer ? 3.5f : 2.5f)) dir = to;
        }
        dir = Spread(dir, sp.spread);
        SbShip homing = null; int hs = -1;
        if (sp.Guided && s.locked && s.lockTarget != null) { homing = s.lockTarget; hs = s.targetSub; }
        SpawnRound(sp, s, muzzle, dir * sp.speed + (sp.Homing ? s.vel * 0.6f : Vector3.zero), homing, hs);
        g.cooldown = sp.interval * s.fireK;
        g.fired++;
        if (g.ammo > 0) g.ammo--;
        if (sp.Guided) { s.lockT = 0f; s.locked = false; }
        if (sp.heat > 0f)
        {
            s.heat += sp.heat;
            if (s.heat >= 1f) { s.heat = 1f; s.overheatT = 2.2f; if (s.isPlayer) Banner("OVERHEATED", 1f); }
        }
        fx.Muzzle(muzzle, dir, ColourOf(sp, s.team), sp.size);
        if (s.isPlayer) SbAudio.Shot(sp.kind);
    }

    public Color ColourOf(SbWeaponSpec sp, int team)
        => sp.kind == SbWeaponKind.Laser || sp.kind == SbWeaponKind.Cannon ? SbSpecs.BoltColour(team) : sp.colour;

    static Vector3 Spread(Vector3 dir, float deg)
    {
        if (deg <= 0f) return dir;
        return Quaternion.Euler(Random.Range(-deg, deg), Random.Range(-deg, deg), 0f) * dir;
    }

    public int SpawnRound(SbWeaponSpec sp, SbShip owner, Vector3 at, Vector3 vel, SbShip homing, int homingSub, float damageK = 1f)
    {
        for (int i = 0; i < MaxRounds; i++)
        {
            ref var r = ref rounds[i];
            if (r.on) continue;
            r.on = true; r.spec = sp; r.pos = at; r.vel = vel; r.team = owner != null ? owner.team : 1; r.owner = owner;
            r.homing = homing; r.homingSub = homingSub; r.chasingDecoy = false; r.trailT = 0f;
            r.life = sp.range / Mathf.Max(1f, sp.speed) * (sp.Homing ? 1.6f : 1f);
            r.damageK = damageK;
            liveRounds++;
            if (owner != null) { owner.shotsFired++; shots[owner.team]++; }
            return i;
        }
        return -1;
    }

    void DropFlares(SbShip s)
    {
        s.flares--; s.flareCool = 1.2f; s.decoyUntil = time + 2.5f;
        for (int k = 0; k < 6; k++) fx.Flare(s.pos - s.Fwd * s.spec.length * 0.5f, s.vel * 0.4f + Random.insideUnitSphere * 40f - s.Fwd * 30f);
        // Seekers on this ship may break off for the flares.
        for (int i = 0; i < MaxRounds; i++)
        {
            ref var r = ref rounds[i];
            if (!r.on || r.homing != s) continue;
            if (Random.value < (r.spec.kind == SbWeaponKind.Torpedo ? 0.35f : 0.75f))
            { r.homing = null; r.chasingDecoy = true; r.decoy = s.pos - s.Fwd * 30f + Random.insideUnitSphere * 25f; }
        }
        if (s.isPlayer) SbAudio.Flare();
    }

    void FireLance(SbShip s)
    {
        Vector3 from = s.World(new Vector3(0f, 0f, s.spec.length * 0.5f));
        Vector3 dir = s.Fwd;
        if (s.ctl.hasAim) { Vector3 to = (s.ctl.aimPoint - from).normalized; if (Vector3.Angle(dir, to) < 8f) dir = to; }
        float range = SbSpecs.Lance.range;
        // The beam stops at the first hull it meets.
        SbShip hit = null; float best = range; Vector3 hp = from + dir * range;
        for (int i = 0; i < ships.Count; i++)
        {
            var o = ships[i];
            if (!o.alive || o.dying || o.team == s.team) continue;
            if (o.Segment(from, from + dir * range, 0f, out float t, out Vector3 p) && t < best) { best = t; hit = o; hp = p; }
        }
        if (rocks != null && rocks.Raycast(from, dir, best, out float rt, out _)) { best = rt; hit = null; hp = from + dir * rt; rocks.Blast(hp, 60f); }
        fx.Beam(from, hp, SbSpecs.Lance.colour, 14f, 1.1f);
        fx.Flash(from, 40f, SbSpecs.Lance.colour, 0.5f);
        if (hit != null) Hit(hit, hp, SbSpecs.Lance, s, 1f, dir);
        if (s.isPlayer) { SbAudio.Lance(); Banner("LANCE FIRED", 1.2f); }
    }

    // =========================================================================================
    // capital turrets (batteries, point defence, flak)
    // =========================================================================================

    void Turrets(SbShip s, float dt)
    {
        float bridge = s.CountAll(SbSubKind.Bridge) > 0 && !s.HasLive(SbSubKind.Bridge) ? 2.2f : 1f;   // no bridge: worse aim
        for (int gi = 0; gi < s.guns.Count; gi++)
        {
            var g = s.guns[gi];
            if (!g.IsTurret) continue;
            if (g.sub >= 0 && !s.subs[g.sub].alive) continue;
            var sp = g.spec;
            if (sp.kind == SbWeaponKind.PointDefence) { PointDefence(s, g, dt, bridge); continue; }
            g.thinkT -= dt;
            if (g.thinkT <= 0f) { g.thinkT = 0.5f + Random.value * 0.3f; ChooseTurretTarget(s, g); }
            Vector3 muzzle = s.World(g.mounts[0]);
            Vector3 aimAt;
            bool playerAim = s.isPlayer && s.ctl.fire1 && s.ctl.hasAim && sp.kind == SbWeaponKind.Battery;
            if (playerAim)
            {
                aimAt = s.ctl.aimPoint;
                // Snap to a ship near the aim point (lead it).
                if (s.target != null && (s.target.AimPoint(s.targetSub) - aimAt).sqrMagnitude < 300f * 300f) aimAt = SbMath.Lead(muzzle, s.vel, s.target, s.targetSub, sp.speed);
            }
            else if (g.aiTarget != null && g.aiTarget.alive && !g.aiTarget.dying)
            {
                // The player's batteries only fire on the trigger, except at fighters in close.
                if (s.isPlayer && sp.kind == SbWeaponKind.Battery && !(g.aiTarget.Small && (g.aiTarget.pos - s.pos).sqrMagnitude < 900f * 900f)) { AimTurret(s, g, s.World(g.mounts[0]) + s.rot * g.side * 100f, dt); continue; }
                aimAt = SbMath.Lead(muzzle, s.vel, g.aiTarget, g.aiSub, sp.speed);
            }
            else { AimTurret(s, g, muzzle + s.rot * g.side * 100f, dt); continue; }
            Vector3 to = aimAt - muzzle;
            float dist = to.magnitude;
            bool inArc = Vector3.Angle(s.rot * g.side, to) <= sp.arc;
            AimTurret(s, g, aimAt, dt);
            if (!inArc || dist > sp.range || g.cooldown > 0f) continue;
            Vector3 dir = Spread(to / dist, sp.spread * bridge);
            int m = g.next++ % g.mounts.Length;
            Vector3 from = s.World(g.mounts[m]);
            SpawnRound(sp, s, from, dir * sp.speed, null, -1);
            g.cooldown = sp.interval * s.fireK * Random.Range(0.85f, 1.15f);
            g.fired++;
            fx.Muzzle(from, dir, sp.colour, sp.size * 1.4f);
            if (s.isPlayer && sp.kind == SbWeaponKind.Battery) SbAudio.Shot(sp.kind);
        }
    }

    void AimTurret(SbShip s, SbGun g, Vector3 at, float dt)
    {
        if (g.sub < 0) return;
        var sub = s.subs[g.sub];
        if (sub.view == null) return;
        Vector3 local = Quaternion.Inverse(s.rot) * (at - s.World(sub.local));
        float yaw = Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg;
        float pitch = Mathf.Atan2(local.y, new Vector2(local.x, local.z).magnitude) * Mathf.Rad2Deg;
        sub.aimYaw = Mathf.MoveTowardsAngle(sub.aimYaw, yaw, 60f * dt);
        sub.aimPitch = Mathf.MoveTowards(sub.aimPitch, Mathf.Clamp(pitch, -10f, 80f), 40f * dt);
        sub.view.localRotation = Quaternion.Euler(-sub.aimPitch, sub.aimYaw, 0f);
    }

    void ChooseTurretTarget(SbShip s, SbGun g)
    {
        var sp = g.spec;
        Vector3 from = s.World(g.mounts[0]);
        Vector3 side = s.rot * g.side;
        SbShip best = null; int bestSub = -1; float bestScore = float.MaxValue;
        bool heavy = sp.kind == SbWeaponKind.Battery;
        for (int i = 0; i < ships.Count; i++)
        {
            var o = ships[i];
            if (!o.alive || o.dying || o.team == s.team || o.jumped) continue;
            Vector3 to = o.pos - from;
            float d = to.magnitude;
            if (d > sp.range + o.boundR) continue;
            if (Vector3.Angle(side, to) > sp.arc) continue;
            float score = d;
            int sub = -1;
            if (heavy)
            {
                if (o.Capital)
                {
                    score *= 0.35f;
                    // The ship's own target first (orders), then exposed generators, then anything live.
                    if (o == s.target) score *= 0.5f;
                    sub = PickSub(o, s.target == o ? s.targetSub : -1);
                }
                else score *= o.hull == SbHull.Bomber ? 1.2f : 2.2f;
            }
            else score *= o.Capital ? 3f : (o.hull == SbHull.Bomber ? 0.6f : 1f);
            if (score < bestScore) { bestScore = score; best = o; bestSub = sub; }
        }
        g.aiTarget = best; g.aiSub = bestSub;
    }

    /// The subsystem a gun should go for on a capital: the asked-for one, an exposed generator, then a
    /// live part when the shield is down.
    public static int PickSub(SbShip o, int wanted)
    {
        if (wanted >= 0 && wanted < o.subs.Count && o.subs[wanted].alive) return wanted;
        for (int i = 0; i < o.subs.Count; i++) if (o.subs[i].alive && o.subs[i].kind == SbSubKind.ShieldGen) return i;
        if (o.shield > 0.5f) return -1;
        foreach (var k in SubOrder) for (int i = 0; i < o.subs.Count; i++) if (o.subs[i].alive && o.subs[i].kind == k) return i;
        return -1;
    }

    static readonly SbSubKind[] SubOrder = { SbSubKind.Turret, SbSubKind.Hangar, SbSubKind.Engine, SbSubKind.PointDefence, SbSubKind.Bridge, SbSubKind.Reactor };

    void PointDefence(SbShip s, SbGun g, float dt, float bridge)
    {
        if (g.cooldown > 0f) return;
        Vector3 from = s.World(g.mounts[g.next % g.mounts.Length]);
        float range = g.spec.range;
        // Missiles and torpedoes first.
        int bestR = -1; float bd = range * range;
        for (int i = 0; i < MaxRounds; i++)
        {
            ref var r = ref rounds[i];
            if (!r.on || r.team == s.team) continue;
            if (r.spec.kind != SbWeaponKind.Missile && r.spec.kind != SbWeaponKind.Torpedo) continue;
            float d = (r.pos - from).sqrMagnitude;
            if (d < bd) { bd = d; bestR = i; }
        }
        g.cooldown = g.spec.interval;
        g.next++;
        if (bestR >= 0)
        {
            ref var r = ref rounds[bestR];
            fx.Tracer(from, r.pos + Random.insideUnitSphere * 4f, g.spec.colour, 0.07f);
            float kill = (r.spec.kind == SbWeaponKind.Torpedo ? 0.07f : 0.12f) / bridge;
            if (Random.value < kill)
            {
                fx.Flash(r.pos, 10f, new Color(2f, 1.4f, 0.6f), 0.25f);
                r.on = false; liveRounds--; missilesShotDown++;
            }
            return;
        }
        // Then fighters in close: tracer streams with a small chance to land.
        SbShip best = null; float bf = range * range;
        for (int i = 0; i < ships.Count; i++)
        {
            var o = ships[i];
            if (!o.alive || o.dying || o.team == s.team || o.Capital) continue;
            float d = (o.pos - from).sqrMagnitude;
            if (d < bf) { bf = d; best = o; }
        }
        if (best == null) return;
        Vector3 aim = best.pos + Random.insideUnitSphere * best.spec.radius * 3f;
        fx.Tracer(from, aim, g.spec.colour, 0.07f);
        if (Random.value < 0.14f / bridge) Hit(best, best.pos, g.spec, s, 1f, (best.pos - from).normalized);
    }

    // =========================================================================================
    // rounds
    // =========================================================================================

    void StepRounds(float dt)
    {
        for (int i = 0; i < MaxRounds; i++)
        {
            ref var r = ref rounds[i];
            if (!r.on) continue;
            var sp = r.spec;
            r.life -= dt;
            if (r.life <= 0f)
            {
                if (sp.splash > 0f) Detonate(ref r, r.pos, null);
                r.on = false; liveRounds--; continue;
            }
            // Homing.
            if (sp.Homing)
            {
                Vector3 goal = Vector3.zero; bool has = false;
                if (r.homing != null && r.homing.alive && !r.homing.dying)
                {
                    goal = SbMath.Lead(r.pos, Vector3.zero, r.homing, r.homingSub, r.vel.magnitude);
                    has = true;
                }
                else if (r.chasingDecoy) { goal = r.decoy; has = true; if ((r.decoy - r.pos).sqrMagnitude < 400f) { Detonate(ref r, r.pos, null); r.on = false; liveRounds--; continue; } }
                if (has)
                {
                    float spd = r.vel.magnitude;
                    Vector3 want = (goal - r.pos).normalized;
                    Vector3 nv = Vector3.RotateTowards(r.vel / Mathf.Max(1f, spd), want, sp.turnRate * Mathf.Deg2Rad * dt, 0f);
                    spd = Mathf.MoveTowards(spd, sp.speed, sp.speed * dt);
                    r.vel = nv * spd;
                }
                r.trailT -= dt;
                if (r.trailT <= 0f) { r.trailT = 0.035f; fx.Trail(r.pos, sp.kind == SbWeaponKind.Torpedo ? sp.colour * 0.5f : new Color(0.9f, 0.85f, 0.8f), sp.kind == SbWeaponKind.Torpedo ? 3f : 1.6f); }
            }
            Vector3 a = r.pos, b = r.pos + r.vel * dt;
            // Ships.
            SbShip hitShip = null; float best = float.MaxValue; Vector3 hp = b;
            float pad = sp.kind == SbWeaponKind.Flak ? 10f : 0f;
            for (int k = 0; k < ships.Count; k++)
            {
                var o = ships[k];
                if (!o.alive || o.dying || o.team == r.team || o.jumped) continue;
                if (o.Segment(a, b, pad, out float t, out Vector3 p) && t < best) { best = t; hitShip = o; hp = p; }
            }
            // Rocks.
            bool rockHit = false;
            if (rocks != null)
            {
                Vector3 ab = b - a; float len = ab.magnitude;
                if (len > 1e-4f && rocks.Raycast(a, ab / len, Mathf.Min(len, best), out float rt, out Vector3 rn))
                { rockHit = true; hitShip = null; hp = a + ab / len * rt; fx.Impact(hp, rn, new Color(1.2f, 0.9f, 0.6f), sp.size * 1.5f); if (sp.splash > 0f) rocks.Blast(hp, sp.splash); }
            }
            if (hitShip != null || rockHit)
            {
                if (hitShip != null)
                {
                    if (sp.splash > 0f) Detonate(ref r, hp, hitShip);
                    else Hit(hitShip, hp, sp, r.owner, r.damageK, r.vel.normalized);
                }
                else if (sp.splash > 0f) Detonate(ref r, hp, null);
                r.on = false; liveRounds--; continue;
            }
            // Flak bursts by proximity to small craft.
            if (sp.kind == SbWeaponKind.Flak)
            {
                for (int k = 0; k < ships.Count; k++)
                {
                    var o = ships[k];
                    if (!o.alive || o.dying || o.team == r.team || o.Capital) continue;
                    if ((o.pos - b).sqrMagnitude < 30f * 30f) { Detonate(ref r, b, null); r.on = false; liveRounds--; break; }
                }
                if (!r.on) continue;
            }
            r.pos = b;
        }
    }

    void Detonate(ref SbRound r, Vector3 at, SbShip direct)
    {
        var sp = r.spec;
        float rad = sp.splash;
        if (sp.kind == SbWeaponKind.Flak) fx.FlakBurst(at, rad);
        else fx.Explosion(at, rad * (sp.kind == SbWeaponKind.Torpedo ? 0.9f : 0.6f), sp.kind == SbWeaponKind.Torpedo ? new Color(2f, 0.9f, 1.8f) : new Color(2.2f, 1.3f, 0.5f), false);
        if (direct != null) Hit(direct, at, sp, r.owner, r.damageK, r.vel.normalized);
        for (int k = 0; k < ships.Count; k++)
        {
            var o = ships[k];
            if (o == direct || !o.alive || o.dying || o.team == r.team) continue;
            float s = o.Surface(at, out _);
            if (s > rad) continue;
            float fall = 1f - Mathf.Clamp01(s / rad);
            Hit(o, at, sp, r.owner, r.damageK * 0.6f * fall, (o.pos - at).normalized);
        }
        if (rocks != null && sp.kind != SbWeaponKind.Flak) rocks.Blast(at, rad);
    }

    // =========================================================================================
    // damage
    // =========================================================================================

    public void Hit(SbShip o, Vector3 at, SbWeaponSpec sp, SbShip src, float k, Vector3 dir)
    {
        if (!o.alive || o.dying) return;
        float dmg = sp.damage * k * (src != null ? src.dmgK : 1f);
        // 2026-12-19 strategic battles: the accuracy table (a craft's rounds on small craft) and the map's point
        // defence (a screened craft is safe from the shooter's interceptable share). Both 1 in the sandbox.
        if (src != null) { if (o.Small) dmg *= src.vsSmallK; if (o.screened) dmg *= src.vsScreenedK; }
        o.lastHurt = time;
        if (src != null) { o.lastAttacker = src; src.hits++; hits[src.team]++; }
        o.brain?.Hurt(src);
        int sub = o.Capital ? o.SubAt(at, 1.35f) : -1;
        bool subOpen = sub >= 0 && (o.subs[sub].exposed || o.shield <= 0.5f);
        float dealt = 0f;
        if (subOpen)
        {
            var s = o.subs[sub];
            float sd = dmg * sp.subMult;
            s.hp -= sd; dealt += sd;
            float hd0 = dmg * sp.hullMult * 0.35f * o.armourK;
            o.hp -= hd0; dealt += hd0;
            fx.Impact(at, -dir, new Color(2.2f, 1.2f, 0.5f), sp.size * 2f);
            if (s.hp <= 0f) SubDestroyed(o, sub, src);
        }
        else if (o.shield > 0.5f)
        {
            float sd = dmg * sp.shieldMult;
            if (sd <= o.shield) { o.shield -= sd; dealt += sd; }
            else
            {
                float over = (sd - o.shield) / Mathf.Max(0.01f, sp.shieldMult);
                dealt += o.shield; o.shield = 0f;
                o.hp -= over * sp.hullMult * o.armourK; dealt += over * sp.hullMult * o.armourK;
                fx.ShieldBreak(o.pos, o.Capital ? o.boundR * 0.6f : o.spec.radius * 1.4f, o.team);
            }
            fx.ShieldHit(o, at, Mathf.Clamp01(sd / Mathf.Max(30f, o.maxShield * 0.08f)));
        }
        else
        {
            float hd = dmg * sp.hullMult * o.armourK;
            o.hp -= hd; dealt += hd;
            fx.Impact(at, -dir, new Color(2.2f, 1.3f, 0.6f), sp.size * (o.Capital ? 2.2f : 1.2f));
            if (o.Capital) fx.Scar(o, at, Mathf.Clamp01(hd / 300f));
        }
        o.taken += dealt;
        if (src != null) { src.dealt += dealt; damage[src.team] += dealt; Dealt?.Invoke(src, o, dealt); }
        if (o.isPlayer) SbAudio.Hurt(o.shield > 0.5f);
        if (src != null && src.isPlayer) SbAudio.HitMarker();
        if (o.immortal && o.hp < o.MaxHp * 0.25f) o.hp = o.MaxHp * 0.25f;
        if (o.hp <= 0f) Kill(o, src);
    }

    void SubDestroyed(SbShip o, int i, SbShip src)
    {
        var s = o.subs[i];
        if (!s.alive) return;
        s.alive = false; s.hp = 0f;
        Vector3 at = o.SubWorld(i);
        fx.Explosion(at, s.radius * 2.2f, new Color(2.4f, 1.3f, 0.5f), false);
        fx.Ember(o, s.local, s.radius);
        if (s.view != null) s.view.gameObject.SetActive(false);
        string what = $"{o.name}: {s.name} destroyed";
        AddFeed(what, o.team == 0 ? new Color(1f, 0.5f, 0.4f) : new Color(0.6f, 1f, 0.6f));
        if (s.kind == SbSubKind.ShieldGen && !o.HasLive(SbSubKind.ShieldGen))
        {
            o.shield = 0f; o.shieldBroken = true;
            fx.ShieldBreak(o.pos, o.boundR * 0.7f, o.team);
            Banner($"{o.name.ToUpperInvariant()} SHIELDS DOWN", 3f);
        }
        if (s.kind == SbSubKind.Hangar && !o.HasLive(SbSubKind.Hangar)) o.launchesFighters = false;
        if (s.kind == SbSubKind.Reactor) { o.immortal = false; Kill(o, src); }
        mode?.SubDestroyed(this, o, s, src);
    }

    public void Kill(SbShip o, SbShip src)
    {
        if (!o.alive || o.dying) return;
        o.hp = 0f;
        losses[o.team]++;
        if (src != null && src.team != o.team) { src.kills++; kills[src.team]++; }
        AddFeed(src != null ? $"{src.name} destroyed {o.name}" : $"{o.name} destroyed", o.team == 0 ? new Color(1f, 0.45f, 0.4f) : new Color(0.55f, 1f, 0.55f));
        if (o.Capital)
        {
            // A capital ship breaks up: chained blasts along the hull, then the reactor goes.
            o.dying = true; o.dieT = 0f;
            int pods = Mathf.Clamp((int)(o.spec.length / 18f), 6, 30);
            fx.Pods(o, pods); podsLaunched += pods;
            if (o.isPlayer) Banner("ABANDON SHIP", 3f);
        }
        else
        {
            o.alive = false;
            fx.Explosion(o.pos, o.spec.radius * 3.5f, new Color(2.4f, 1.4f, 0.6f), true);
            fx.Debris(o.pos, o.vel, o.spec.radius, 8);
            if (o.hull == SbHull.Gunboat || o.hull == SbHull.Bomber || o.hull == SbHull.BoardingCraft) { fx.Pods(o, 1); podsLaunched++; }
        }
        SbAudio.Boom(o.Capital ? 1f : 0.4f, (o.pos - (SbCamera.Pos)).magnitude);
        Killed?.Invoke(o, src);
        mode?.ShipKilled(this, o, src);
    }

    void StepDying(SbShip s, float dt)
    {
        s.dieT += dt;
        s.pos += s.vel * dt;
        s.vel *= 1f - 0.2f * dt;
        // Sections drift apart and tumble.
        if (s.sections != null)
            for (int i = 0; i < s.sections.Length; i++)
            {
                var sec = s.sections[i];
                if (sec == null) continue;
                float sign = i == 0 ? 1f : -1f;
                float k = Mathf.Clamp01(s.dieT / 6f);
                sec.localPosition = new Vector3(sign * k * 6f, sign * k * 10f, sign * s.dieT * 6f);
                sec.localRotation = Quaternion.Euler(sign * s.dieT * 2.2f, sign * s.dieT * 1.4f, sign * s.dieT * 3f);
            }
        s.ventT -= dt;
        if (s.ventT <= 0f && s.dieT < 4.5f)
        {
            s.ventT = 0.18f;
            Vector3 at = s.World(new Vector3(Random.Range(-1f, 1f) * s.spec.radius, Random.Range(-1f, 1f) * s.spec.radius * 0.6f, Random.Range(-0.5f, 0.5f) * s.spec.length));
            fx.Explosion(at, s.spec.radius * Random.Range(0.6f, 1.4f), new Color(2.4f, 1.2f, 0.45f), false);
        }
        if (s.dieT >= 4.5f && s.dieT - dt < 4.5f)
        {
            // The reactor: a blue-white flash, a shock ring, burning sections.
            fx.ReactorFlash(s.pos, s.spec.length * 0.9f);
            fx.Debris(s.pos, s.vel, s.spec.radius * 2f, 24);
            SbAudio.Boom(1.4f, (s.pos - SbCamera.Pos).magnitude);
            // Splash on anything near.
            for (int k = 0; k < ships.Count; k++)
            {
                var o = ships[k];
                if (o == s || !o.alive || o.dying) continue;
                float d = o.Surface(s.pos, out _);
                if (d < s.spec.length * 0.6f) Hit(o, o.pos, SbSpecs.Torpedo, null, 1.5f * (1f - d / (s.spec.length * 0.6f)), (o.pos - s.pos).normalized);
            }
        }
        if (s.dieT > 14f) s.alive = false;
    }

    // =========================================================================================
    // collisions and the edge
    // =========================================================================================

    void Collide(SbShip s, float dt)
    {
        if (!s.Small) return;
        if (rocks != null && rocks.Overlap(s.pos, s.spec.radius, out Vector3 n, out float depth))
        {
            s.pos += n * (depth + 0.2f);
            float into = -Vector3.Dot(s.vel, n);
            if (into > 0f)
            {
                s.vel += n * into * 1.4f;
                float dmg = into * 0.9f;
                if (dmg > 8f) Hit(s, s.pos - n * s.spec.radius, Bump, null, dmg / Bump.damage, -n);
                fx.Impact(s.pos - n * s.spec.radius, n, new Color(1.4f, 1f, 0.7f), 3f);
                s.speed *= 0.5f;
            }
        }
        for (int i = 0; i < ships.Count; i++)
        {
            var o = ships[i];
            if (!o.alive || !o.Capital || o == s) continue;
            if ((o.pos - s.pos).sqrMagnitude > (o.boundR + s.spec.radius) * (o.boundR + s.spec.radius)) continue;
            float d = o.Surface(s.pos, out Vector3 on) - s.spec.radius;
            if (d >= 0f) continue;
            s.pos += on * (-d + 0.2f);
            float into = -Vector3.Dot(s.vel - o.vel, on);
            if (into > 0f)
            {
                s.vel += on * into * 1.3f;
                if (into > 15f) Hit(s, s.pos, Bump, null, into * 1.2f / Bump.damage, -on);
                s.speed *= 0.4f;
            }
        }
    }

    static readonly SbWeaponSpec Bump = new SbWeaponSpec { name = "Collision", kind = SbWeaponKind.Cannon, damage = 1f, shieldMult = 0.5f, hullMult = 1f, size = 2f };

    void Edge(SbShip s, float dt)
    {
        Vector3 off = s.pos - origin;
        float d = off.magnitude;
        if (d > arenaR + 1500f) { s.pos = origin + off / d * (arenaR + 1500f); }
        if (s.isPlayer && d > arenaR && s.brain == null) { if (bannerT <= 0.2f) Banner("LEAVING THE BATTLE — TURN BACK", 0.6f); }
    }

    // =========================================================================================
    // hull effects: breaches venting, fires, engine glow
    // =========================================================================================

    void HullFx(SbShip s, float dt)
    {
        if (s.Capital && s.Hull01 < 0.6f)
        {
            s.ventT -= dt;
            if (s.ventT <= 0f)
            {
                s.ventT = Mathf.Lerp(0.15f, 0.8f, s.Hull01 / 0.6f);
                Vector3 local = new Vector3(Random.Range(-1f, 1f) * s.spec.radius * 0.9f, Random.Range(-0.6f, 0.8f) * s.spec.radius * 0.6f, Random.Range(-0.45f, 0.45f) * s.spec.length);
                fx.Vent(s, local, s.Hull01 < 0.3f);
            }
        }
        else if (s.Small && s.Hull01 < 0.35f)
        {
            s.ventT -= dt;
            if (s.ventT <= 0f) { s.ventT = 0.06f; fx.Smoke(s.pos - s.Fwd * s.spec.length * 0.4f, s.vel * 0.2f); }
        }
        if (s.Small && s.boosting && s.engines != null && s.engines.Length > 0)
        {
            s.scarT -= dt;
            if (s.scarT <= 0f) { s.scarT = 0.04f; fx.Trail(s.World(s.engines[0]) - s.Fwd * 2f, s.team == 0 ? new Color(0.5f, 0.7f, 1f) : new Color(1f, 0.6f, 0.4f), s.spec.radius * 0.25f); }
        }
    }

    // =========================================================================================
    // feed and banners
    // =========================================================================================

    public void AddFeed(string text, Color c)
    {
        feed[feedHead] = text; feedT[feedHead] = time; feedC[feedHead] = c;
        feedHead = (feedHead + 1) % feed.Length;
    }

    public int FeedHead => feedHead;

    public void Banner(string text, float seconds) { banner = text; bannerT = seconds; }

    public int Alive(int team, bool smallOnly = false)
    {
        int n = 0;
        for (int i = 0; i < ships.Count; i++) { var s = ships[i]; if (s.alive && !s.dying && s.team == team && !s.jumped && (!smallOnly || s.Small)) n++; }
        return n;
    }

    public void Clear()
    {
        for (int i = 0; i < ships.Count; i++) if (ships[i].go != null) Object.Destroy(ships[i].go);
        ships.Clear();
        for (int i = 0; i < MaxRounds; i++) rounds[i].on = false;
        liveRounds = 0;
        fx.Dispose();
        rocks?.Dispose();
    }
}
