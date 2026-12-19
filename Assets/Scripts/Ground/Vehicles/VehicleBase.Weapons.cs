using UnityEngine;

// ============================================================================================
// VEHICLE BASE — WEAPONS (2026-12-18). See VehicleBase.cs.
//
// Jacob: "we need fully drivable controlable mechs and tanks and flying vehicles and boats and underwater
// ships and stuff like that."
//
// Each seat's weapons fire from their mount: along a Barrel part (so the turret's slew and the barrel's
// pitch matter, as in the big shooters: the gun reticle trails the camera crosshair), straight ahead from
// the hull within a small cone (rocket pods, a jet's nose gun, torpedo tubes), or from a pintle point
// straight at the aim (roof and door guns). Magazines and reloads per weapon; guided missiles and
// torpedoes lock the enemy nearest the crosshair after lockTime and home on it; the beam is a hitscan
// that heats up and overheats; the howitzer only fires deployed, on a ballistic arc to the crosshair,
// with a landing marker on the ground where the shell will fall.
// ============================================================================================
public partial class VehicleBase
{
    public sealed class Weapon
    {
        public readonly SeatWeapon mount;
        public readonly WeaponSpec spec;
        public int ammo;
        public float cooldown, reloadLeft, heat;
        public bool overheated, firing;
        public VehicleBase lockTarget;
        public float lockT;
        public int shot, fired;
        public LineRenderer beam;
        public int beamFrame = -10;
        public float beamTick;
        public Weapon(SeatWeapon m) { mount = m; spec = m.spec; ammo = spec.magazine; }
        public bool Locked => lockTarget != null && spec.lockTime > 0f && lockT >= spec.lockTime && !lockTarget.Dead;
        public bool Reloading => reloadLeft > 0f;
        public float Reload01 => spec.reload > 0f ? Mathf.Clamp01(1f - reloadLeft / spec.reload) : 1f;
    }

    /// Where the howitzer's shell would land now (the marker), and its flight time.
    public Vector3? PredictedImpact { get; private set; }
    public float PredictedFlight { get; private set; }

    void TickWeapons(float dt)
    {
        for (int si = 0; si < SeatList.Length; si++)
        {
            var seat = SeatList[si];
            for (int k = 0; k < seat.weapons.Length; k++)
            {
                var w = seat.weapons[k];
                if (w.cooldown > 0f) w.cooldown -= dt;
                if (w.reloadLeft > 0f)
                {
                    w.reloadLeft -= dt;
                    if (w.reloadLeft <= 0f) { w.reloadLeft = 0f; w.ammo = w.spec.magazine; }
                }
                if (w.spec.kind == WeaponKind.Beam)
                {
                    if (Time.frameCount - w.beamFrame > 1)
                    {
                        w.firing = false;
                        if (w.beam != null) w.beam.enabled = false;
                        w.heat = Mathf.Max(0f, w.heat - dt / 2f);
                        if (w.overheated && w.heat <= 0f) w.overheated = false;
                    }
                }
                if (w.spec.lockTime > 0f)
                {
                    if (seat.Taken && seat.hasAim) UpdateLock(seat, w, dt);
                    else { w.lockTarget = null; w.lockT = 0f; }
                }
            }
        }
    }

    /// Can this weapon hurt `v` where it is? (Torpedoes only in the water; missiles and guns not deep under it.)
    public static bool CanTarget(WeaponSpec s, VehicleBase v)
    {
        float wy = VehicleWorld.WaterY(v.Centre);
        bool wet = !float.IsNaN(wy);
        if (s.kind == WeaponKind.Torpedo || s.kind == WeaponKind.DepthCharge) return wet && v.Centre.y < wy + 1.5f && !v.Spec.Air;
        if (wet && v.Centre.y < wy - 3f) return s.waterOk;   // a submerged hull: only underwater weapons
        return true;
    }

    void UpdateLock(Seat seat, Weapon w, float dt)
    {
        Vector3 eye = Centre;
        Vector3 aimDir = seat.aim - eye;
        if (aimDir.sqrMagnitude < 1f) aimDir = transform.forward;
        aimDir.Normalize();
        var cur = w.lockTarget;
        if (cur != null && (cur.Dead || cur.Flaring || !CanTarget(w.spec, cur))) { w.lockTarget = null; w.lockT = 0f; cur = null; }
        if (cur != null)
        {
            // Hold the target we have while it stays near the crosshair (a little looser once locked).
            float a = Vector3.Angle(aimDir, cur.Centre - eye);
            if (a < (w.Locked ? 18f : 12f) && (cur.Centre - eye).magnitude <= w.spec.range)
            {
                w.lockT = Mathf.Min(w.lockT + dt, w.spec.lockTime + 1f);
                return;
            }
        }
        VehicleBase best = null; float bestAng = 12f;
        for (int i = 0; i < Live.Count; i++)
        {
            var v = Live[i];
            if (v == this || v.Dead || v.Team == Team) continue;
            Vector3 to = v.Centre - eye;
            float d = to.magnitude;
            if (d > w.spec.range || d < 12f) continue;
            if (!CanTarget(w.spec, v) || v.Flaring) continue;
            float ang = Vector3.Angle(aimDir, to);
            if (ang < bestAng) { bestAng = ang; best = v; }
        }
        w.lockTarget = best; w.lockT = 0f;
    }

    void Trigger(Seat seat, Weapon w, bool held, float dt)
    {
        if (w.spec.kind == WeaponKind.Beam) { BeamFire(seat, w, held, dt); return; }
        if (held) TryFire(seat, w, false);
    }

    /// Fire one round if the weapon is ready (`force`: ignore cooldown, reload and deploy; the test hook).
    public bool TryFire(Seat seat, Weapon w, bool force)
    {
        var s = w.spec;
        if (s.kind == WeaponKind.Beam) { BeamFire(seat, w, true, 0.1f); return true; }
        if (!force)
        {
            if (w.cooldown > 0f || w.reloadLeft > 0f) return false;
            if (w.ammo <= 0) { w.reloadLeft = s.reload; return false; }
            if (s.kind == WeaponKind.Shell && Spec.special == VehicleSpecial.Deploy && !Deployed) { Say("Deploy first (F) to fire the howitzer"); return false; }
        }
        Muzzle(seat, w, out Vector3 pos, out Vector3 dir);
        float wy = VehicleWorld.WaterY(pos.x, pos.z);
        if (s.needsWater && (float.IsNaN(wy) || pos.y - wy > 25f)) { Say("Torpedoes need water"); return false; }
        if (s.maxLaunchDepth < 9000f && !float.IsNaN(wy) && wy - pos.y > s.maxLaunchDepth) { Say($"Too deep: missiles launch above {s.maxLaunchDepth:F0} m"); return false; }
        if (s.spread > 0f)
        {
            Vector2 r = Random.insideUnitCircle * s.spread;
            dir = Quaternion.LookRotation(dir) * Quaternion.Euler(r.y, r.x, 0f) * Vector3.forward;
        }
        Vector3 v0;
        switch (s.kind)
        {
            case WeaponKind.DepthCharge: v0 = vel * 0.6f - transform.forward * 3f + Vector3.up * 1.5f; break;
            case WeaponKind.Torpedo: v0 = dir * s.speed * 0.6f + vel; break;
            case WeaponKind.Missile: v0 = dir * s.speed + vel * 0.5f; break;
            default: v0 = dir * s.speed + vel; break;
        }
        VehicleProjectiles.Fire(s, this, pos, v0, w.Locked ? w.lockTarget : null);
        w.shot++; w.fired++;
        if (!force || w.ammo > 0)
        {
            w.ammo--;
            w.cooldown = s.interval;
            if (w.ammo <= 0) { w.ammo = 0; w.reloadLeft = s.reload; }
        }
        seat.recoil = Mathf.Max(seat.recoil, s.recoil);
        if (s.kind == WeaponKind.Cannon || s.kind == WeaponKind.Shell) rock -= s.recoil * 5f;
        if (VehicleCamera.BoundVehicle == this) VehicleCamera.Shake(s.shake);
        float fx = MuzzleSize(s.kind);
        if (fx > 0f) VehicleFx.Muzzle(pos, dir, fx, vel);
        return true;
    }

    static float MuzzleSize(WeaponKind k)
    {
        switch (k)
        {
            case WeaponKind.Cannon: return 1.6f;
            case WeaponKind.Shell: return 2.4f;
            case WeaponKind.MachineGun: return 0.35f;
            case WeaponKind.Autocannon: return 0.6f;
            case WeaponKind.Rockets: return 0.6f;
            case WeaponKind.Missile: return 0.9f;
            case WeaponKind.Torpedo: return 0.7f;
            default: return 0f;
        }
    }

    /// The world muzzle point and firing direction of a weapon now.
    public void Muzzle(Seat seat, Weapon w, out Vector3 pos, out Vector3 dir)
    {
        var m = w.mount;
        Vector3 off = m.offset;
        if (m.mirror && (w.shot & 1) == 1) off.x = -off.x;
        Vector3 f = transform.forward;
        switch (m.mount)
        {
            case WeaponMount.Barrel:
                {
                    int bi = m.barrel >= 0 ? m.barrel : (barrels.Length > 0 ? w.shot % barrels.Length : 0);
                    if (bi < barrels.Length && barrels[bi] != null) { pos = barrels[bi].TransformPoint(off); dir = barrels[bi].forward; }
                    else { pos = transform.TransformPoint(off); dir = f; }
                    break;
                }
            case WeaponMount.Body:
                {
                    pos = transform.TransformPoint(off);
                    if (w.spec.kind == WeaponKind.Missile && w.spec.waterOk) { dir = (transform.up * 2f + f).normalized; break; }
                    float cone = Spec.mover == VehicleMover.Jet ? 4f : 15f;
                    dir = seat.hasAim ? Vector3.RotateTowards(f, (seat.aim - pos).normalized, cone * Mathf.Deg2Rad, 0f) : f;
                    break;
                }
            default:
                pos = transform.TransformPoint(off);
                dir = w.spec.kind == WeaponKind.DepthCharge ? -f : seat.hasAim ? (seat.aim - pos).normalized : f;
                if (w.spec.kind == WeaponKind.Missile && Spec.mover == VehicleMover.Boat) dir = (dir + Vector3.up * 0.4f).normalized;   // canted launcher
                break;
        }
    }

    void BeamFire(Seat seat, Weapon w, bool held, float dt)
    {
        var s = w.spec;
        bool want = held && !w.overheated;
        if (want)
        {
            w.heat += dt / 3.5f;
            if (w.heat >= 1f) { w.heat = 1f; w.overheated = true; want = false; Say("Beam overheated"); }
        }
        if (!want) { w.firing = false; if (w.beam != null) w.beam.enabled = false; return; }
        w.firing = true; w.beamFrame = Time.frameCount;
        Muzzle(seat, w, out Vector3 pos, out Vector3 dir);
        float best = s.range; VehicleBase hitV = null; Vector3 n = -dir;
        if (VehicleProjectiles.SegmentHit(pos, pos + dir * s.range, this, out var v, out float t, out Vector3 nn)) { best = t * s.range; hitV = v; n = nn; }
        if (VehicleWorld.RayGround(pos, dir, best, out Vector3 gp, 2f)) { best = (gp - pos).magnitude; hitV = null; n = VehicleWorld.Normal(gp.x, gp.z); }
        if (Physics.Raycast(pos, dir, out RaycastHit rh, best, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) && !rh.collider.TryGetComponent<VehicleBase>(out _))
        { best = rh.distance; hitV = null; n = rh.normal; }
        Vector3 hp = pos + dir * best;
        if (hitV != null)
        {
            bool was = !hitV.Dead;
            float dealt = hitV.TakeDamageFrom(new CombatHit { point = hp, normal = n, damage = s.damage * dt, armourPierce = s.ap, team = Team }, this);
            if (dealt > 0f) OnShotHit(dealt, was && hitV.Dead);
        }
        w.beamTick += dt;
        if (w.beamTick >= 0.1f)
        {
            CombatEvents.Raise(new CombatHit { point = hp, normal = n, damage = s.damage * w.beamTick, armourPierce = s.ap, team = Team, explosive = false, radius = 1f });
            w.beamTick = 0f;
            if (best < s.range - 0.5f) VehicleFx.Impact(hp, n, 0.8f);
        }
        if (w.beam == null) w.beam = VehicleFx.NewLine("Beam");
        if (w.beam == null) return;   // the application is closing
        w.beam.enabled = true;
        w.beam.SetPosition(0, pos);
        w.beam.SetPosition(1, hp);
        float flick = 0.3f + 0.08f * Mathf.Sin(Time.unscaledTime * 60f);
        w.beam.widthMultiplier = flick;
        var col = Color.Lerp(new Color(0.4f, 0.9f, 1f, 1f), new Color(1f, 0.4f, 0.3f, 1f), w.heat);
        w.beam.startColor = col; w.beam.endColor = col;
        if (VehicleCamera.BoundVehicle == this) VehicleCamera.Shake(s.shake);
    }

    void StopBeams(Seat seat)
    {
        if (seat == null) return;
        foreach (var w in seat.weapons) { w.firing = false; if (w.beam != null) w.beam.enabled = false; }
    }

    // ---- turrets ----------------------------------------------------------------------------------

    /// High (or low) firing solution from `from` to `to` at muzzle speed v. False (45 degrees) if out of reach.
    public static bool Ballistic(Vector3 from, Vector3 to, float v, float g, bool high, out Vector3 dir)
    {
        Vector3 d = to - from;
        Vector3 h = new Vector3(d.x, 0f, d.z);
        float x = h.magnitude, y = d.y;
        if (x < 1f) { dir = Vector3.up; return false; }
        h /= x;
        float v2 = v * v;
        float disc = v2 * v2 - g * (g * x * x + 2f * y * v2);
        if (disc < 0f) { dir = (h + Vector3.up).normalized; return false; }
        float s = Mathf.Sqrt(disc);
        float ang = Mathf.Atan((v2 + (high ? s : -s)) / (g * x));
        dir = h * Mathf.Cos(ang) + Vector3.up * Mathf.Sin(ang);
        return true;
    }

    void SlewTurrets(float dt)
    {
        for (int si = 0; si < SeatList.Length; si++)
        {
            var seat = SeatList[si];
            seat.recoil = Mathf.MoveTowards(seat.recoil, 0f, 1.2f * dt);
            int t = seat.spec.turret;
            if (t < 0 || t >= turrets.Length || turrets[t] == null) continue;
            var tr = turrets[t];
            float wantYaw = 0f, wantPitch = Mathf.Max(0f, Spec.minPitch);
            if (seat.Taken && seat.hasAim)
            {
                Quaternion frame = tr.parent.rotation * turretRest[t];
                Vector3 local = Quaternion.Inverse(frame) * (seat.aim - tr.position);
                wantYaw = Mathf.Clamp(Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg, -Spec.yawLimit, Spec.yawLimit);
                Quaternion yawed = frame * Quaternion.Euler(0f, wantYaw, 0f);
                Vector3 pivot = tr.position;
                for (int b = 0; b < barrels.Length; b++) if (barrelTurret[b] == t && barrels[b] != null) { pivot = barrels[b].position; break; }
                Vector3 aimDir = seat.aim - pivot;
                var sw = seat.weapons.Length > 0 ? seat.weapons[0].spec : null;
                if (sw != null && sw.kind == WeaponKind.Shell)
                {
                    if (!Ballistic(pivot, seat.aim, sw.speed, VehicleWorld.G * sw.gravity, true, out Vector3 bd) || Vector3.Angle(bd, new Vector3(bd.x, 0f, bd.z)) > Spec.maxPitch)
                        Ballistic(pivot, seat.aim, sw.speed, VehicleWorld.G * sw.gravity, false, out bd);
                    aimDir = bd;
                }
                Vector3 bl = Quaternion.Inverse(yawed) * aimDir;
                wantPitch = Mathf.Atan2(bl.y, Mathf.Sqrt(bl.x * bl.x + bl.z * bl.z)) * Mathf.Rad2Deg;
            }
            wantPitch = Mathf.Clamp(wantPitch, Spec.minPitch, Spec.maxPitch);
            seat.turretYaw = Mathf.MoveTowardsAngle(seat.turretYaw, wantYaw, Spec.turretRate * dt);
            seat.turretYaw = Mathf.Clamp(Mathf.DeltaAngle(0f, seat.turretYaw), -Spec.yawLimit, Spec.yawLimit);
            seat.barrelPitch = Mathf.MoveTowards(seat.barrelPitch, wantPitch, Spec.turretRate * 0.8f * dt);
        }
    }

    /// Write the turret yaw, barrel pitch and recoil of every crewed turret into the transforms (after the
    /// rig, which would otherwise idle them).
    void ApplyPose()
    {
        if (SeatList == null) return;
        for (int si = 0; si < SeatList.Length; si++)
        {
            var seat = SeatList[si];
            int t = seat.spec.turret;
            if (t < 0 || t >= turrets.Length || turrets[t] == null) continue;
            turrets[t].localRotation = turretRest[t] * Quaternion.Euler(0f, seat.turretYaw, 0f);
            for (int b = 0; b < barrels.Length; b++)
            {
                if (barrelTurret[b] != t || barrels[b] == null) continue;
                barrels[b].localRotation = barrelRest[b] * Quaternion.Euler(-seat.barrelPitch, 0f, 0f);
                barrels[b].localPosition = barrelRestPos[b] - (barrelRest[b] * Vector3.forward) * seat.recoil;
            }
        }
    }

    /// The point the gun would hit if fired now (the HUD's gun reticle): along the barrel / hull.
    public Vector3 GunPoint(int seatIndex, float dist)
    {
        var seat = SeatList[Mathf.Clamp(seatIndex, 0, SeatList.Length - 1)];
        if (seat.weapons.Length == 0) return seat.aim;
        Muzzle(seat, seat.weapons[0], out Vector3 p, out Vector3 d);
        if (seat.weapons[0].spec.kind == WeaponKind.Shell && PredictedImpact.HasValue) return PredictedImpact.Value;
        return p + d * dist;
    }

    // ---- test hooks (VehicleSandbox.FireAll) --------------------------------------------------------

    /// Let the turrets slew and the locks build for `seconds` (synchronous, 20 Hz), every seat aiming at `aim`.
    /// One synchronous step of everything Update and LateUpdate do (test-battle Simulate: the frame does not
    /// advance, so the components' own Update never runs).
    public void SimTick(float dt)
    {
        if (Spec == null || !enabled) return;
        if (Dead) { WreckUpdate(dt); return; }
        Step(dt, ctl, true);
        TickWeapons(dt);
        DamageStates(dt);
        if (specialCd > 0f) specialCd -= dt;
        if (troopCd > 0f) troopCd -= dt;
        SlewTurrets(dt);
        ApplyPose();
    }

    public void SimSettle(float seconds, Vector3 aim)
    {
        const float dt = 0.05f;
        for (float t = 0f; t < seconds; t += dt)
        {
            for (int s = 0; s < SeatList.Length; s++) SetAim(s, aim);
            SlewTurrets(dt);
            ApplyPose();
            TickWeapons(dt);
        }
    }

    public void SimBeam(Seat seat, Weapon w, float dt) { ApplyPose(); BeamFire(seat, w, true, dt); }
    public void StopBeamsPublic(Seat seat) => StopBeams(seat);
    public void ForceDeploy(bool on) { Deployed = on; deployK = on ? 1f : 0f; }

    void ArtilleryMarker()
    {
        var seat = SeatList[0];
        if (seat.weapons.Length == 0 || seat.weapons[0].spec.kind != WeaponKind.Shell) return;
        var w = seat.weapons[0];
        Muzzle(seat, w, out Vector3 p, out Vector3 d);
        Vector3 v = d * w.spec.speed + vel;
        float g = VehicleWorld.G * w.spec.gravity, t = 0f;
        const float step = 0.05f;
        PredictedImpact = null;
        for (int i = 0; i < 1600; i++)
        {
            Vector3 np = p + v * step;
            v.y -= g * step;
            t += step;
            float s = VehicleWorld.SurfaceY(np.x, np.z);
            if (np.y <= s) { PredictedImpact = new Vector3(np.x, s, np.z); break; }
            p = np;
        }
        PredictedFlight = t;
        VehicleFx.Marker(PredictedImpact, w.spec.splash, Deployed ? new Color(1f, 0.8f, 0.2f, 0.9f) : new Color(0.6f, 0.6f, 0.6f, 0.5f));
    }
}
