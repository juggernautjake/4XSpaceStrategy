using UnityEngine;

// ============================================================================================
// VEHICLE AI — a simple crew for enemy (and friendly) vehicles (2026-12-18)
//
// Jacob: "we need fully drivable controlable mechs and tanks and flying vehicles and boats and underwater
// ships and stuff like that." Test battles need something shooting back.
//
// It drives through the same IDrivable.Drive the player uses, so every kind handles the same way for both:
//   PATROL    no enemy seen: drive to a random waypoint near home (on water for boats and subs, at
//             altitude for flyers), then another.
//   ENGAGE    the nearest visible enemy its weapons can reach: close to the kind's preferred range, back
//             off if too close, circle at range; every crewed seat leads the target (speed and drop)
//             and fires when its barrel is on and there's line of sight (guided weapons fire once locked).
//   ARTILLERY stops, deploys (F), and lobs shells from far off; packs up to move.
//   JETS      attack runs: dive at the target, fire, pull up and away past 220 m, come round again.
//   SUBS      hunt at depth, ping sonar every 12 s (a sub deeper than 6 m is invisible past 150 m
//             unless pinged), match the target's depth.
//   Specials  flares / smoke when a missile is incoming or the hull is half gone.
// Stuck (throttle on, no speed for 2.5 s): reverse and turn for 1.5 s.
//
// 2026-12-18 (test battles): with no enemy vehicle in view the crew engages enemy SOLDIERS of the ground
// battle (GcWorld) with its guns, cannons and rockets (not torpedoes, depth charges or lock-on missiles);
// `holdFire` keeps a fresh spawn's guns quiet for a few seconds; `advanceTo` sends an idle crew toward the
// enemy's side instead of wandering round its spawn; Tick(dt) lets a synchronous simulation drive it.
// ============================================================================================
public class VehicleAI : MonoBehaviour
{
    public VehicleBase V { get; private set; }
    public VehicleBase Target { get; private set; }
    public float preferredRange = 150f;
    public Vector3 home;
    public bool passive;            // drive but never fire (tests)
    public float holdFire = 3f;     // seconds after spawning before the crew may open fire
    public Vector3? advanceTo;      // idle: patrol round this point (the enemy's side) instead of home
    public Combatant TargetSoldier { get; private set; }

    Vector3 waypoint;
    bool hasWaypoint, los;
    float thinkT, stuckT, reverseT, breakT, pingT, losT;
    bool specialPulse;
    float reverseSteer = 1f;

    public static VehicleAI Attach(VehicleBase v)
    {
        var ai = v.gameObject.AddComponent<VehicleAI>();
        ai.V = v;
        ai.home = v.transform.position;
        ai.preferredRange = PreferredRange(v.Spec.kind);
        v.SetAiCrew(true);
        return ai;
    }

    public static float PreferredRange(VehicleKind k)
    {
        switch (k)
        {
            case VehicleKind.Buggy: return 60f;
            case VehicleKind.Apc: return 120f;
            case VehicleKind.HoverTank: return 140f;
            case VehicleKind.Mech: return 110f;
            case VehicleKind.Spider: return 90f;
            case VehicleKind.Artillery: return 650f;
            case VehicleKind.Gunship: return 230f;
            case VehicleKind.Jet: return 0f;
            case VehicleKind.Dropship: return 300f;
            case VehicleKind.Drone: return 90f;
            case VehicleKind.PatrolBoat: return 180f;
            case VehicleKind.Hovercraft: return 120f;
            case VehicleKind.LandingCraft: return 200f;
            case VehicleKind.AttackSub: return 260f;
            case VehicleKind.MiniSub: return 110f;
            case VehicleKind.Crawler: return 120f;
            default: return 150f;
        }
    }

    void OnDestroy() { if (V != null && !V.Dead) V.SetAiCrew(false); }

    bool Visible(VehicleBase o)
    {
        float d = (o.Centre - V.Centre).magnitude;
        if (d > (V.Spec.Air ? 1100f : 750f)) return false;
        float wy = VehicleWorld.WaterY(o.Centre);
        bool deep = !float.IsNaN(wy) && wy - o.Centre.y > 6f;
        if (deep && !o.Revealed && d > 150f) return false;
        if (o.Smoked && d > 60f) return false;
        return true;
    }

    bool CanHurtSoldiers()
    {
        foreach (var s in V.SeatList)
            foreach (var w in s.weapons)
                if (SoldierWeapon(w.spec)) return true;
        return false;
    }

    static bool SoldierWeapon(WeaponSpec s) => s.lockTime <= 0f && s.kind != WeaponKind.Torpedo && s.kind != WeaponKind.DepthCharge && s.kind != WeaponKind.Shell;

    bool CanHurt(VehicleBase o)
    {
        foreach (var s in V.SeatList)
            foreach (var w in s.weapons)
                if (VehicleBase.CanTarget(w.spec, o)) return true;
        return false;
    }

    void Think()
    {
        thinkT = 0.5f;
        VehicleBase best = null; float bestD = float.MaxValue;
        foreach (var o in VehicleBase.Live)
        {
            if (o == V || o == null || o.Dead || o.Team == V.Team) continue;
            if (!Visible(o) || !CanHurt(o)) continue;
            float d = (o.Centre - V.Centre).sqrMagnitude;
            if (d < bestD) { bestD = d; best = o; }
        }
        Target = best;
        los = Target != null && VehicleWorld.LineOfSight(V.Centre + Vector3.up * 1.5f, Target.Centre + Vector3.up);
        // No vehicle to fight: enemy soldiers of the ground battle.
        TargetSoldier = null;
        var gw = GcWorld.I;
        if (Target == null && gw != null && CanHurtSoldiers())
        {
            float reach = V.Spec.Air ? 520f : 380f, bd = reach * reach;
            Combatant sbest = null;
            Vector3 eye = V.Centre + Vector3.up * 1.5f;
            foreach (var c in gw.all)
            {
                if (c.team == V.Team || c.life == GcLife.Dead || c.vehicle != null) continue;
                float d2 = (c.Chest - V.Centre).sqrMagnitude;
                if (d2 >= bd) continue;
                if (VehicleWorld.Underwater(c.Chest) && !VehicleWorld.Underwater(V.Centre)) continue;
                if (!VehicleWorld.LineOfSight(eye, c.Chest) || !gw.Sees(eye, c.Chest)) continue;
                bd = d2; sbest = c;
            }
            TargetSoldier = sbest;
            los = sbest != null;
        }
        if (Target == null && TargetSoldier == null && (!hasWaypoint || Flat(waypoint - V.transform.position).magnitude < 20f)) PickWaypoint();
    }

    static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }

    void PickWaypoint()
    {
        var s = V.Spec;
        for (int i = 0; i < 12; i++)
        {
            Vector2 r = Random.insideUnitCircle * (advanceTo.HasValue ? 160f : 300f);
            Vector3 p = VehicleWorld.ClampToField((advanceTo ?? home) + new Vector3(r.x, 0f, r.y), 60f);
            float depth = VehicleWorld.WaterDepth(p.x, p.z);
            bool ok;
            switch (s.mover)
            {
                case VehicleMover.Boat: ok = depth > s.draft + 1.5f; break;
                case VehicleMover.Sub: ok = depth > s.size.y + 12f; break;
                case VehicleMover.Heli: case VehicleMover.Jet: ok = true; break;
                case VehicleMover.Hover: ok = !VehicleWorld.Structure(p.x, p.z) && (depth > 0.5f || VehicleWorld.Slope(p.x, p.z) < s.maxSlope * 0.7f); break;
                default: ok = (s.amphibious || depth < s.fordDepth * 0.5f) && !VehicleWorld.Structure(p.x, p.z) && VehicleWorld.Slope(p.x, p.z) < s.maxSlope * 0.7f; break;
            }
            if (!ok) continue;
            waypoint = p; hasWaypoint = true; return;
        }
        waypoint = advanceTo ?? home; hasWaypoint = true;
    }

    void Update()
    {
        Tick(VehicleTime.Dt);
    }

    // The engaged target as a point (a vehicle or a soldier).
    bool HasAnyTarget => Target != null || TargetSoldier != null;
    Vector3 TCentre => Target != null ? Target.Centre : TargetSoldier != null ? TargetSoldier.Chest : V.Centre;
    Vector3 TVel => Target != null ? Target.Velocity : TargetSoldier != null ? TargetSoldier.vel : Vector3.zero;

    /// One step of the crew (Update calls it each frame; a synchronous simulation calls it directly).
    public void Tick(float dt)
    {
        if (V == null || V.Dead) { enabled = false; return; }
        if (GcWorld.I != null && GcWorld.I.aiFrozen) { V.Drive(default, dt); return; }   // self-test freeze
        thinkT -= dt; pingT -= dt; losT -= dt;
        if (holdFire > 0f) holdFire -= dt;
        if (thinkT <= 0f) Think();
        if (Target != null && Target.Dead) { Target = null; thinkT = 0f; }
        if (TargetSoldier != null && TargetSoldier.life == GcLife.Dead) { TargetSoldier = null; thinkT = 0f; }

        var s = V.Spec;
        Vector3 me = V.transform.position;
        Vector3 goal = hasWaypoint ? waypoint : home;
        float dist = HasAnyTarget ? (TCentre - V.Centre).magnitude : 0f;
        bool engage = HasAnyTarget;
        if (engage)
        {
            Vector3 tpos = Target != null ? Target.transform.position : TargetSoldier.pos;
            Vector3 away = Flat(V.Centre - TCentre).normalized;
            float pref = Target != null ? preferredRange : Mathf.Min(preferredRange, 120f);
            if (s.kind == VehicleKind.Artillery) goal = dist > 2000f ? tpos : me;
            else if (dist > pref * 1.2f) goal = tpos;
            else if (dist < pref * 0.6f) goal = me + away * 60f;
            else goal = me + Vector3.Cross(Vector3.up, away) * 40f;
        }

        var drive = new DriveInput { seat = 0 };
        Steer(ref drive, goal, dist, dt);

        // Specials.
        bool incoming = VehicleProjectiles.IncomingOn(V) > 0;
        bool wantSpecial = false;
        switch (s.special)
        {
            case VehicleSpecial.Flares: wantSpecial = incoming; break;
            case VehicleSpecial.Smoke: wantSpecial = incoming || (V.Health01 < 0.5f && VehicleTime.Now - V.LastHitTime < 0.5f); break;
            case VehicleSpecial.Sonar: if (pingT <= 0f) { pingT = 12f; wantSpecial = true; } break;
            case VehicleSpecial.Deploy:
                bool shouldDeploy = engage && dist < 2200f && V.Speed < 1f;
                wantSpecial = shouldDeploy != V.Deployed && V.Speed < 1.5f;
                break;
        }
        drive.special = wantSpecial && !specialPulse;
        specialPulse = wantSpecial;

        // Seats: aim and fire.
        for (int si = 0; si < V.SeatList.Length; si++)
        {
            var seat = V.SeatList[si];
            if (!seat.ai) continue;
            var di = si == 0 ? drive : new DriveInput { seat = si };
            Vector3 aim;
            if (engage && seat.weapons.Length > 0)
            {
                aim = Lead(seat.weapons[0].spec);
                if (!passive && holdFire <= 0f)
                {
                    di.fire1 = WantFire(seat, seat.weapons[0], dist);
                    if (seat.weapons.Length > 1) di.fire2 = WantFire(seat, seat.weapons[1], dist);
                }
            }
            else if (si == 0) { aim = goal; aim.y = V.transform.position.y + (s.Air ? 0f : 1.5f); }   // look where we go
            else aim = V.transform.position + V.transform.forward * 100f;
            if (si == 0 && s.mover == VehicleMover.Jet) aim = engage ? (breakT > 0f ? jetBreakAim : aim) : jetAim;
            if (si == 0 && seat.weapons.Length == 0 && (s.mover == VehicleMover.Heli || s.mover == VehicleMover.Hover)) aim = goal + Vector3.up * 2f;
            V.SetAim(si, aim);
            V.Drive(di, dt);
        }
    }

    Vector3 jetAim, jetBreakAim;

    void Steer(ref DriveInput d, Vector3 goal, float dist, float dt)
    {
        var s = V.Spec;
        Transform t = V.transform;
        Vector3 me = t.position;
        Vector3 to = Flat(goal - me);
        float far = to.magnitude;
        Vector3 fwd = Flat(t.forward).normalized;
        float ang = far > 0.1f ? Vector3.SignedAngle(fwd, to, Vector3.up) : 0f;
        switch (s.mover)
        {
            case VehicleMover.Jet:
                {
                    float alt = me.y - VehicleWorld.SurfaceY(me.x, me.z);
                    if (Target != null)
                    {
                        if (breakT > 0f) breakT -= dt;
                        else if (dist < 220f) { breakT = 3.5f; jetBreakAim = me + t.forward * 600f + Vector3.up * 260f; }
                    }
                    Vector3 p = goal; p.y = Mathf.Max(VehicleWorld.SurfaceY(goal.x, goal.z) + 160f, me.y - 30f);
                    jetAim = alt < 60f ? me + t.forward * 300f + Vector3.up * 200f : p;
                    d.move = new Vector2(0f, Target != null ? 1f : 0.2f);
                    d.boost = Target != null && dist > 600f;
                    return;
                }
            case VehicleMover.Heli:
                {
                    float wantAlt = (s.kind == VehicleKind.Drone ? 18f : s.kind == VehicleKind.Dropship ? 40f : 32f);
                    float targetY = VehicleWorld.SurfaceY(me.x, me.z) + wantAlt;
                    Vector3 ahead = me + t.forward * 40f;
                    targetY = Mathf.Max(targetY, VehicleWorld.SurfaceY(ahead.x, ahead.z) + wantAlt * 0.8f);
                    d.vertical = Mathf.Clamp((targetY - me.y) / 8f, -1f, 1f);
                    Vector3 local = Quaternion.Inverse(Quaternion.Euler(0f, t.eulerAngles.y, 0f)) * (far > 0.1f ? to / far : Vector3.zero);
                    float k = Mathf.Clamp01(far / 40f);
                    d.move = new Vector2(local.x, local.z) * k;
                    return;
                }
            case VehicleMover.Hover when s.kind == VehicleKind.HoverTank:
                {
                    Vector3 local = Quaternion.Inverse(Quaternion.Euler(0f, t.eulerAngles.y, 0f)) * (far > 0.1f ? to / far : Vector3.zero);
                    float k = Mathf.Clamp01(far / 15f);
                    d.move = new Vector2(local.x, local.z) * k;
                    return;
                }
        }
        // Wheels, tracks, legs, hovercraft, boats, subs: steer and throttle toward the goal.
        float steer = Mathf.Clamp(ang / 30f, -1f, 1f);
        float throttle = far < 8f ? 0f : Mathf.Abs(ang) < 60f ? 1f : 0.35f;
        if (Target != null && s.kind == VehicleKind.Artillery && far < 8f) throttle = 0f;
        if (reverseT > 0f)
        {
            reverseT -= dt;
            d.move = new Vector2(reverseSteer, -1f);
        }
        else
        {
            d.move = new Vector2(steer, throttle);
            if (throttle > 0.5f && V.Speed < 0.6f && !V.Deployed) stuckT += dt; else stuckT = 0f;
            if (stuckT > 2.5f) { stuckT = 0f; reverseT = 1.5f; reverseSteer = -Mathf.Sign(steer == 0f ? 1f : steer); hasWaypoint = false; }
        }
        if (s.mover == VehicleMover.Sub)
        {
            float wy = VehicleWorld.WaterY(me.x, me.z);
            float g = VehicleWorld.GroundY(me.x, me.z);
            float wantY = float.IsNaN(wy) ? me.y : wy - 30f;
            if (Target != null && VehicleWorld.Underwater(Target.Centre)) wantY = Target.Centre.y;
            else if (Target != null) wantY = wy - 12f;   // shallow enough to launch missiles
            wantY = Mathf.Max(wantY, g + s.size.y + 4f);
            d.vertical = Mathf.Clamp((wantY - V.Centre.y) / 6f, -1f, 1f);
        }
    }

    Vector3 Lead(WeaponSpec w)
    {
        Vector3 c = TCentre;
        if (w.kind == WeaponKind.Shell || w.kind == WeaponKind.Beam || w.kind == WeaponKind.DepthCharge) return c;
        float spd = Mathf.Max(10f, w.speed);
        float t = (c - V.Centre).magnitude / spd;
        t = Mathf.Min(t, 6f);
        Vector3 p = c + (TVel - (w.lockTime > 0f ? Vector3.zero : V.Velocity * 0.5f)) * (w.lockTime > 0f ? 0f : t);
        if (w.gravity > 0f && w.lockTime <= 0f) p.y += 0.5f * VehicleWorld.G * w.gravity * t * t;
        return p;
    }

    bool WantFire(VehicleBase.Seat seat, VehicleBase.Weapon w, float dist)
    {
        var s = w.spec;
        if (Target == null && TargetSoldier == null) return false;
        if (Target == null)
        {
            // A soldier: direct-fire guns, cannons and rockets only, with a clear line.
            if (!SoldierWeapon(s) || dist > Mathf.Min(s.range * 0.9f, 450f) || !los) return false;
            V.Muzzle(seat, w, out Vector3 mp0, out Vector3 md0);
            float tol0 = w.mount.mount == WeaponMount.Barrel ? 3f : w.mount.mount == WeaponMount.Body ? 10f : 20f;
            return Vector3.Angle(md0, Lead(s) - mp0) < tol0;
        }
        if (!VehicleBase.CanTarget(s, Target)) return false;
        if (s.kind == WeaponKind.Shell)
        {
            if (!V.Deployed || dist >= s.range) return false;
            V.Muzzle(seat, w, out Vector3 mp, out Vector3 md);
            Vector3 c = Target.Centre;
            if (!VehicleBase.Ballistic(mp, c, s.speed, VehicleWorld.G * s.gravity, true, out Vector3 bd) || Vector3.Angle(bd, new Vector3(bd.x, 0f, bd.z)) > V.Spec.maxPitch)
                VehicleBase.Ballistic(mp, c, s.speed, VehicleWorld.G * s.gravity, false, out bd);
            return Vector3.Angle(md, bd) < 2.5f;   // the barrel is laid
        }
        if (dist > s.range * 0.9f) return false;
        if (s.kind == WeaponKind.DepthCharge) return VehicleWorld.Underwater(Target.Centre) && Flat(Target.Centre - V.Centre).magnitude < 25f;
        bool underwaterShot = s.kind == WeaponKind.Torpedo || (VehicleWorld.Underwater(V.Centre) && VehicleWorld.Underwater(Target.Centre));
        if (!los && !underwaterShot && s.lockTime <= 0f) return false;
        if (s.lockTime > 0f) return w.Locked || (s.kind == WeaponKind.Torpedo && w.lockT > s.lockTime * 0.5f);
        V.Muzzle(seat, w, out Vector3 pos, out Vector3 dir);
        Vector3 want = Lead(s) - pos;
        float tol = w.mount.mount == WeaponMount.Barrel ? 3.5f : w.mount.mount == WeaponMount.Body ? 14f : 25f;
        if (s.kind == WeaponKind.Beam) tol = 4f;
        return Vector3.Angle(dir, want) < tol;
    }
}
