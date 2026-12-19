using UnityEngine;

// ============================================================================================
// VEHICLE BASE — MOTION (2026-12-18). See VehicleBase.cs.
//
// Jacob: "we need fully drivable controlable mechs and tanks and flying vehicles and boats and underwater
// ships and stuff like that."
//
// Kinematic movers that sample the battlefield (VehicleWorld): no rigidbody stacks, no terrain colliders.
// Weight and inertia come from each spec's accel, grip, turn rate and mass:
//
//   Tracked   W/S throttle, A/D pivot-steer (turns on the spot), high side grip; the hull pitches and rolls
//             to the ground under its four corners, squats when it accelerates and rocks back when the
//             main gun fires. Water deeper than fordDepth, buildings and cliffs past maxSlope stop it.
//   Wheeled   steering needs speed (bicycle model), lower side grip (Space = handbrake drift); the ground
//             vertical speed is kept when the ground falls away, so a fast buggy takes off over crests
//             (and F hops). Hard landings shake and hurt.
//   Biped     the mech: slow and heavy, A/D turns, the torso twists to the aim on its own; feet planted by a
//             procedural step-and-plant gait with two-bone leg IK on the real ground heights, a thud and
//             dust per footfall. F (held) = jump jets with fuel; Ctrl = stomp (in the air: slam down).
//   Spider    like a walker but climbs to 62 degrees, its body tilting fully to the slope.
//   Hover     rides the ground or the water on a spring; drifts (low side grip); the hover tank strafes
//             (A/D) and turns its hull toward the aim, the hovercraft turns with A/D. Spray over water.
//   Heli      gunship, dropship, drone: W/S/A/D move, Space/Ctrl climb/descend, the nose follows the aim;
//             tilts into its motion; rotor dust or spray near the surface; lands on skids; a ceiling.
//   Jet       mouse-aim arcade flight: the jet banks and pulls toward where the camera looks; W/S throttle
//             (held), Shift afterburner, Space airbrake, A/D manual roll; stalls below 40 m/s; any
//             contact with the ground or sea is a crash; a ceiling and a field edge that turns you back.
//   Boat      rudder needs flow; planes at speed (bow up, hull lifts, less drag); leans into turns;
//             pitches and rolls on the water (waves if BattlefieldOcean exists); wake and bow spray;
//             runs aground in shallows (the landing craft beaches instead).
//   Sub       throttle and rudder like a boat, Space/Ctrl blow and flood ballast (slow to respond);
//             surfaces at the top, scrapes on the seabed; hull damage past crush depth; screw bubbles.
// Vehicles push each other apart; ramming at speed hurts both.
// ============================================================================================
public partial class VehicleBase
{
    DriveInput ctl;
    int ctlFrame = -10;
    Vector3 vel;
    float yaw, yawRate, prevGround, prevVF, accelPitch, rock, steerVis;
    bool grounded;
    Vector3 smoothN = Vector3.up;
    Quaternion airRot = Quaternion.identity;
    float jetSpeed, throttleSet, pitchRate, rollRate;
    bool beached, sinking, slamming;
    float jumpFuel = 1f, stompCd, fxTimer;
    public bool Beached => beached;

    /// Advance the vehicle by dt with the seat-0 input `c` (`piloted`: someone is at the controls).
    /// Update calls it each frame; the sandbox's SimulateDrive calls it directly.
    public void Step(float dt, in DriveInput c, bool piloted)
    {
        if (Dead || dt <= 0f) return;
        if (graceLeft > 0f) graceLeft -= dt;
        switch (Spec.mover)
        {
            case VehicleMover.Tracked: case VehicleMover.Wheeled: case VehicleMover.Biped: case VehicleMover.Spider: StepGround(dt, c); break;
            case VehicleMover.Hover: StepHover(dt, c, piloted); break;
            case VehicleMover.Heli: StepHeli(dt, c, piloted); break;
            case VehicleMover.Jet: StepJet(dt, c, piloted); break;
            case VehicleMover.Boat: StepBoat(dt, c); break;
            case VehicleMover.Sub: StepSub(dt, c); break;
        }
        if (Spec.mover != VehicleMover.Jet) PushApart();
        if (stompCd > 0f) stompCd -= dt;
        rock = Mathf.MoveTowards(rock, 0f, 14f * dt);
    }

    /// Feed a drive input for seat 0 without the camera (tests, AI).
    public void SetControl(in DriveInput c) { ctl = c; ctlFrame = Time.frameCount; HandleSpecial(c); }

    Vector3 Flat(float y) => Quaternion.Euler(0f, y, 0f) * Vector3.forward;

    bool CanStand(Vector3 p)
    {
        if (!VehicleWorld.InField(p, 4f)) return false;
        if (VehicleWorld.Structure(p.x, p.z)) return false;
        if (!Spec.amphibious && VehicleWorld.WaterDepth(p.x, p.z) > Spec.fordDepth) return false;
        if (VehicleWorld.Slope(p.x, p.z) > Spec.maxSlope) return false;
        return true;
    }

    // ---- ground: tracked, wheeled, walkers ------------------------------------------------------------

    void StepGround(float dt, in DriveInput c)
    {
        bool walker = Spec.mover == VehicleMover.Biped || Spec.mover == VehicleMover.Spider;
        bool wheeled = Spec.mover == VehicleMover.Wheeled;
        float throttle = Mathf.Clamp(c.move.y, -1f, 1f), steer = Mathf.Clamp(c.move.x, -1f, 1f);
        if (Disabled || Deployed) { throttle = 0f; steer = Disabled ? 0f : steer * 0f; }
        bool boost = c.boost && throttle > 0.1f;
        Vector3 pos = transform.position;
        float depth = VehicleWorld.WaterDepth(pos.x, pos.z);
        float mob = Spec.amphibious ? (depth > 0.5f ? 1f : 0.7f) : Mathf.Lerp(1f, 0.45f, Mathf.Clamp01(depth / Mathf.Max(0.5f, Spec.fordDepth)));
        float max = Spec.maxSpeed * (boost ? Spec.boost : 1f) * mob;
        Vector3 f = Flat(yaw), r = Vector3.Cross(Vector3.up, f);
        Vector3 velH = new Vector3(vel.x, 0f, vel.z);
        float vF = Vector3.Dot(velH, f), vS = Vector3.Dot(velH, r);
        bool jets = Spec.mover == VehicleMover.Biped && c.special && jumpFuel > 0.02f && !Disabled;

        if (grounded || jets)
        {
            float target = throttle >= 0f ? throttle * max : throttle * Spec.reverseSpeed * mob;
            float a = Spec.accel * (boost ? 1.3f : 1f) * (grounded ? 1f : 0.5f);
            if (c.brake && !wheeled) { target = 0f; a = Spec.accel * 2.5f; }
            else if (Mathf.Abs(throttle) < 0.05f) a = Spec.accel * 0.8f;
            else if (Mathf.Sign(target) != Mathf.Sign(vF) && Mathf.Abs(vF) > 0.5f) a *= 2f;
            vF = Mathf.MoveTowards(vF, target, a * dt);
            if (grounded)
            {
                // The slope pulls (the engine fights half of it).
                Vector3 n = VehicleWorld.Normal(pos.x, pos.z);
                Vector3 fs = Vector3.ProjectOnPlane(f, n).normalized;
                vF -= VehicleWorld.G * fs.y * 0.5f * dt;
                float grip = Spec.grip * (wheeled && c.brake ? 0.22f : 1f);
                vS = Mathf.MoveTowards(vS, 0f, grip * dt);
                if (wheeled && c.brake) vF = Mathf.MoveTowards(vF, 0f, Spec.accel * 0.8f * dt);
            }
            float yr;
            if (wheeled) yr = steer * Spec.turnRate * Mathf.Clamp01(Mathf.Abs(vF) / 5f) * Mathf.Sign(vF == 0f ? 1f : vF) * (1f - 0.4f * Mathf.Clamp01(Mathf.Abs(vF) / Mathf.Max(1f, Spec.maxSpeed)));
            else yr = steer * Spec.turnRate * (1f - 0.35f * Mathf.Clamp01(Mathf.Abs(vF) / Mathf.Max(1f, Spec.maxSpeed)));
            yawRate = Mathf.MoveTowards(yawRate, yr, Spec.turnRate * (walker ? 3f : 4f) * dt);
        }
        else yawRate *= Mathf.Exp(-1f * dt);
        yaw += yawRate * dt;
        velH = f * vF + r * vS;

        // Move, unless the way is shut.
        Vector3 next = pos + velH * dt;
        if (velH.sqrMagnitude > 0.01f)
        {
            Vector3 lead = next + velH.normalized * (Mathf.Max(Spec.size.z, Spec.size.x) * 0.45f);
            if (!CanStand(lead) && CanStand(pos))
            {
                if (velH.magnitude > 5f && VehicleCamera.BoundVehicle == this) VehicleCamera.Shake(0.25f);
                velH = -velH * 0.15f;
                next = pos;
            }
        }

        // Vertical: gravity, jump jets, ground following.
        float g = VehicleWorld.GroundY(next.x, next.z);
        vel.y -= VehicleWorld.G * dt;
        if (jets)
        {
            vel.y += 23f * dt;
            if (grounded) vel.y = Mathf.Max(vel.y, 5f);
            jumpFuel = Mathf.Max(0f, jumpFuel - dt / 2.4f);
            fxTimer += dt;
            if (fxTimer > 0.04f)
            {
                fxTimer = 0f;
                for (int s = -1; s <= 1; s += 2)
                    VehicleFx.Emit(FxKind.Fire, transform.TransformPoint(s * 0.45f, 5.6f, -1.5f), Vector3.down * 12f + vel * 0.5f, 0.9f, 0.25f, new Color(0.5f, 0.8f, 1f, 1f), 1, 0.1f, 1f);
            }
        }
        else if (grounded) jumpFuel = Mathf.Min(1f, jumpFuel + dt / 4f);
        // Stomp (mech): Ctrl.
        if (Spec.mover == VehicleMover.Biped && c.vertical < -0.5f && !Disabled)
        {
            if (!grounded && !slamming) { slamming = true; vel.y = -26f; }
            else if (grounded && stompCd <= 0f) Stomp(false);
        }
        float y = pos.y + vel.y * dt;
        float snap = walker ? 0.6f : wheeled ? 0.12f : 0.3f;
        if (y <= g || (grounded && !jets && y - g < snap && vel.y <= 1.5f))
        {
            float impact = -vel.y;
            if (!grounded) Land(impact);
            vel.y = Mathf.Clamp((g - prevGround) / Mathf.Max(dt, 1e-3f), -30f, 30f);
            y = g; grounded = true;
        }
        else grounded = false;
        prevGround = g;
        vel = new Vector3(velH.x, vel.y, velH.z);
        pos = new Vector3(next.x, y, next.z);

        // Orientation.
        Vector3 nUp;
        if (grounded)
        {
            if (Spec.mover == VehicleMover.Biped) nUp = Vector3.Slerp(Vector3.up, VehicleWorld.Normal(pos.x, pos.z, 2f), 0.2f);
            else
            {
                float L = Spec.size.z * 0.5f, W = Spec.size.x * 0.5f;
                Vector3 pf = pos + f * L, pb = pos - f * L, pr = pos + r * W, pl = pos - r * W;
                float hf = VehicleWorld.GroundY(pf.x, pf.z), hb = VehicleWorld.GroundY(pb.x, pb.z), hr = VehicleWorld.GroundY(pr.x, pr.z), hl = VehicleWorld.GroundY(pl.x, pl.z);
                Vector3 along = f * (2f * L) + Vector3.up * (hf - hb), across = r * (2f * W) + Vector3.up * (hr - hl);
                nUp = Vector3.Cross(along, across).normalized;
                if (nUp.y < 0f) nUp = -nUp;
            }
        }
        else nUp = Vector3.up;
        smoothN = Vector3.Slerp(smoothN, nUp, 1f - Mathf.Exp(-(grounded ? 10f : 1.5f) * dt)).normalized;
        float aF = (vF - prevVF) / Mathf.Max(dt, 1e-3f); prevVF = vF;
        float apWant = Mathf.Clamp(-aF * (walker ? 0.2f : 0.5f), -5f, 5f);
        accelPitch = Mathf.Lerp(accelPitch, apWant, 1f - Mathf.Exp(-5f * dt));
        float airPitch = grounded ? 0f : -Mathf.Atan2(vel.y, Mathf.Max(2f, Mathf.Abs(vF))) * Mathf.Rad2Deg * 0.35f;
        float roll = Mathf.Clamp(yawRate * Mathf.Deg2Rad * vF * (walker ? 0.15f : 0.5f), -6f, 6f);
        Quaternion baseRot = Quaternion.LookRotation(Vector3.ProjectOnPlane(f, smoothN).normalized, smoothN);
        transform.SetPositionAndRotation(pos, baseRot * Quaternion.Euler(accelPitch + rock + airPitch, 0f, roll));

        float spin = Mathf.Abs(vF) > 0.3f ? vF : Mathf.Abs(yawRate) * Mathf.Deg2Rad * 1.5f;
        Rig.speed = Spec.mover == VehicleMover.Spider ? Mathf.Abs(vF) + Mathf.Abs(yawRate) * 0.04f : spin;
        steerVis = Mathf.MoveTowards(steerVis, steer * 28f, 120f * dt);

        // Dust behind wheels and tracks.
        if (grounded && Mathf.Abs(vF) > 6f && depth < 0.3f)
        {
            fxTimer += dt;
            if (fxTimer > 0.08f)
            {
                fxTimer = 0f;
                VehicleFx.Emit(FxKind.Dust, pos - f * Spec.size.z * 0.5f + Vector3.up * 0.4f, -velH * 0.15f + Vector3.up, 1.6f + Mathf.Abs(vF) * 0.06f, 1.6f, new Color(0.52f, 0.45f, 0.36f, 0.5f), 1, 0.6f, 0.8f);
            }
        }
        else if (grounded && depth > 0.3f && Mathf.Abs(vF) > 2f)
        {
            fxTimer += dt;
            if (fxTimer > 0.07f) { fxTimer = 0f; VehicleFx.Emit(FxKind.Spray, pos + f * Spec.size.z * 0.5f + Vector3.up * depth, Vector3.up * 2.5f + f * vF * 0.3f, 1.2f, 1f, new Color(0.9f, 0.95f, 1f, 0.7f), 2, 0.8f, 1.5f); }
        }
    }

    void Land(float impact)
    {
        if (impact < 4f) { slamming = false; return; }
        if (VehicleCamera.BoundVehicle == this) VehicleCamera.Shake(Mathf.Clamp(impact / 20f, 0.1f, 0.9f));
        VehicleFx.Emit(FxKind.Dust, transform.position, Vector3.up * 1.5f, 2f + impact * 0.1f, 1.8f, new Color(0.52f, 0.45f, 0.36f, 0.6f), 4 + (int)impact / 3, Radius * 0.4f, 2.5f);
        if (slamming) { slamming = false; Stomp(true); return; }
        if (impact > 14f && Spec.mover != VehicleMover.Biped) Hurt((impact - 14f) * Spec.hp * 0.02f);
        else if (impact > 22f) Hurt((impact - 22f) * Spec.hp * 0.015f);
    }

    void Stomp(bool slam)
    {
        stompCd = slam ? 2f : 5f;
        float r = slam ? 14f : 9f, dmg = slam ? 320f : 160f;
        bool k = false;
        float dealt = VehicleProjectiles.Blast(transform.position + Vector3.up, r, dmg, 0.2f, Team, this, this, ref k);
        if (dealt > 0f) OnShotHit(dealt, k);
        CombatEvents.Raise(new CombatHit { point = transform.position, normal = Vector3.up, damage = dmg, armourPierce = 0.2f, team = Team, explosive = true, radius = r });
        VehicleFx.Ring(transform.position + Vector3.up * 0.3f, r, 0.5f, new Color(1f, 0.85f, 0.6f, 0.9f));
        VehicleFx.Emit(FxKind.Dust, transform.position, Vector3.up * 2f, 3f, 2f, new Color(0.52f, 0.45f, 0.36f, 0.7f), 14, r * 0.4f, r * 0.6f);
        if (VehicleCamera.BoundVehicle == this) VehicleCamera.Shake(slam ? 1f : 0.6f);
        Say(slam ? "Slam!" : "Stomp", 1f);
    }

    // ---- hover ------------------------------------------------------------------------------------

    void StepHover(float dt, in DriveInput c, bool piloted)
    {
        bool tank = Spec.kind == VehicleKind.HoverTank;
        Vector3 pos = transform.position;
        var seat0 = SeatList[0];
        if (tank)
        {
            if (piloted && seat0.hasAim)
            {
                Vector3 to = seat0.aim - pos; to.y = 0f;
                if (to.sqrMagnitude > 4f) yaw = Mathf.MoveTowardsAngle(yaw, Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg, Spec.turnRate * dt);
            }
        }
        else
        {
            yawRate = Mathf.MoveTowards(yawRate, Mathf.Clamp(c.move.x, -1f, 1f) * Spec.turnRate, Spec.turnRate * 3f * dt);
            yaw += yawRate * dt;
        }
        Vector3 f = Flat(yaw), r = Vector3.Cross(Vector3.up, f);
        bool boost = c.boost && c.move.y > 0.1f;
        float max = Spec.maxSpeed * (boost ? Spec.boost : 1f);
        float fwdIn = Mathf.Clamp(c.move.y, -1f, 1f), sideIn = tank ? Mathf.Clamp(c.move.x, -1f, 1f) : 0f;
        Vector3 desired = f * (fwdIn >= 0f ? fwdIn * max : fwdIn * Spec.reverseSpeed) + r * sideIn * max * 0.8f;
        if (c.brake) desired = Vector3.zero;
        Vector3 velH = new Vector3(vel.x, 0f, vel.z);
        Vector3 diff = desired - velH;
        float df = Vector3.Dot(diff, f), dr = Vector3.Dot(diff, r);
        float acc = Spec.accel * (boost ? 1.3f : 1f);
        velH += f * Mathf.Clamp(df, -acc * dt, acc * dt) + r * Mathf.Clamp(dr, -acc * Spec.grip * dt, acc * Spec.grip * dt);
        float wy = VehicleWorld.WaterY(pos.x, pos.z);
        bool overWater = !float.IsNaN(wy) && wy > VehicleWorld.GroundY(pos.x, pos.z) + 0.2f;
        if (!overWater)
        {
            Vector3 n = VehicleWorld.Normal(pos.x, pos.z);
            velH += new Vector3(n.x, 0f, n.z) * VehicleWorld.G * 0.7f * dt;
        }
        Vector3 next = pos + velH * dt;
        if (velH.sqrMagnitude > 0.01f)
        {
            Vector3 lead = next + velH.normalized * Spec.size.z * 0.45f;
            bool ok = VehicleWorld.InField(lead, 4f) && !VehicleWorld.Structure(lead.x, lead.z)
                      && (VehicleWorld.WaterDepth(lead.x, lead.z) > 0.3f || VehicleWorld.Slope(lead.x, lead.z) <= Spec.maxSlope);
            if (!ok) { velH = -velH * 0.2f; next = pos; if (VehicleCamera.BoundVehicle == this) VehicleCamera.Shake(0.2f); }
        }
        float surf = VehicleWorld.SurfaceY(next.x, next.z);
        float target = surf + Spec.hoverHeight;
        float a = pos.y > target + 1.5f ? -VehicleWorld.G : (target - pos.y) * 30f - vel.y * 8f;
        vel.y += a * dt;
        float y = pos.y + vel.y * dt;
        if (y < surf + 0.15f) { y = surf + 0.15f; vel.y = Mathf.Max(0f, vel.y); }
        grounded = y - target < 0.6f;
        vel = new Vector3(velH.x, vel.y, velH.z);
        pos = new Vector3(next.x, y, next.z);

        Vector3 nUp = overWater ? Vector3.up : VehicleWorld.Normal(pos.x, pos.z, Spec.size.z * 0.4f);
        smoothN = Vector3.Slerp(smoothN, nUp, 1f - Mathf.Exp(-4f * dt)).normalized;
        float pitch = Mathf.Clamp(-df * 0.15f, -4f, 4f), roll = Mathf.Clamp(dr * 0.3f + (tank ? 0f : -yawRate * 0.05f), -6f, 6f);
        accelPitch = Mathf.Lerp(accelPitch, pitch, 1f - Mathf.Exp(-4f * dt));
        Quaternion baseRot = Quaternion.LookRotation(Vector3.ProjectOnPlane(f, smoothN).normalized, smoothN);
        transform.SetPositionAndRotation(pos, baseRot * Quaternion.Euler(accelPitch + rock, 0f, roll));
        Rig.speed = velH.magnitude;

        fxTimer += dt;
        if (fxTimer > 0.06f && velH.magnitude > 2f)
        {
            fxTimer = 0f;
            Vector3 back = pos - f * Spec.size.z * 0.45f;
            if (overWater)
            {
                VehicleFx.Emit(FxKind.Spray, back, -velH * 0.2f + Vector3.up * 2f, 1.8f, 1.2f, new Color(0.9f, 0.95f, 1f, 0.75f), 2, Spec.size.x * 0.4f, 1.5f);
                VehicleFx.Emit(FxKind.Foam, new Vector3(back.x, wy + 0.1f, back.z), -velH * 0.05f, 2.5f, 3f, new Color(0.95f, 0.97f, 1f, 0.6f), 1, Spec.size.x * 0.3f, 0.3f);
            }
            else VehicleFx.Emit(FxKind.Dust, back, -velH * 0.15f + Vector3.up, 1.8f, 1.5f, new Color(0.52f, 0.45f, 0.36f, 0.5f), 1, Spec.size.x * 0.4f, 1f);
        }
    }

    // ---- helicopters, dropship, drone -----------------------------------------------------------------

    void StepHeli(float dt, in DriveInput c, bool piloted)
    {
        Vector3 pos = transform.position;
        var seat0 = SeatList[0];
        bool crewed = piloted || seat0.Taken;
        if (crewed && seat0.hasAim)
        {
            Vector3 to = seat0.aim - pos; to.y = 0f;
            if (to.sqrMagnitude > 9f) yaw = Mathf.MoveTowardsAngle(yaw, Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg, Spec.turnRate * dt);
        }
        Vector3 f = Flat(yaw), r = Vector3.Cross(Vector3.up, f);
        bool boost = c.boost && c.move.y > 0.1f;
        float max = Spec.maxSpeed * (boost ? Spec.boost : 1f);
        Vector3 velH = new Vector3(vel.x, 0f, vel.z);
        Vector3 desired = Vector3.zero;
        float vyT = -2.5f;
        if (piloted)
        {
            desired = f * (c.move.y >= 0f ? c.move.y * max : c.move.y * Spec.reverseSpeed) + r * c.move.x * Spec.reverseSpeed;
            if (c.brake) desired = Vector3.zero;
            vyT = Mathf.Clamp(c.vertical, -1f, 1f) * Spec.climbRate;
        }
        Vector3 before = velH;
        velH = Vector3.MoveTowards(velH, desired, Spec.accel * (boost ? 1.3f : 1f) * dt);
        Vector3 acc = (velH - before) / Mathf.Max(dt, 1e-3f);
        vel.y = Mathf.MoveTowards(vel.y, vyT, Spec.climbRate * 1.5f * dt);
        Vector3 next = pos + velH * dt + Vector3.up * vel.y * dt;
        if (!VehicleWorld.InField(next, 20f)) { next = VehicleWorld.ClampToField(next, 20f); velH *= 0.5f; }
        float ceil = VehicleWorld.BaseY + Spec.ceiling;
        if (next.y > ceil) { next.y = ceil; vel.y = Mathf.Min(0f, vel.y); }
        float surf = VehicleWorld.SurfaceY(next.x, next.z);
        bool overWater = VehicleWorld.WaterDepth(next.x, next.z) > 0.3f;
        if (next.y - surf < 5f && VehicleWorld.Structure(next.x, next.z)) { next = new Vector3(pos.x, next.y, pos.z); velH = -velH * 0.3f; }
        if (next.y <= surf)
        {
            float impact = -vel.y + velH.magnitude * 0.25f;
            if (!grounded && impact > 9f)
            {
                Hurt((impact - 9f) * Spec.hp * 0.05f);
                if (VehicleCamera.BoundVehicle == this) VehicleCamera.Shake(0.8f);
                VehicleFx.Explosion(next, 1.5f);
            }
            next.y = surf; vel.y = Mathf.Max(0f, vel.y);
            velH *= Mathf.Exp(-3f * dt);
            if (overWater && velH.magnitude > 3f) Hurt(Spec.hp * 0.05f * dt);
            grounded = true;
        }
        else grounded = next.y - surf < 0.3f;
        vel = new Vector3(velH.x, vel.y, velH.z);
        float maxS = Mathf.Max(1f, Spec.maxSpeed);
        float pitch = Mathf.Clamp(Vector3.Dot(velH, f) / maxS * 14f + Vector3.Dot(acc, f) * 0.6f, -22f, 22f);
        float roll = Mathf.Clamp(-Vector3.Dot(velH, r) / maxS * 22f - Vector3.Dot(acc, r) * 0.8f, -28f, 28f);
        if (grounded) { pitch = 0f; roll = 0f; }
        airRot = Quaternion.Slerp(airRot, Quaternion.Euler(pitch, yaw, roll), 1f - Mathf.Exp(-4f * dt));
        transform.SetPositionAndRotation(next, airRot);
        float sp = velH.magnitude / maxS;
        Rig.engineTilt = Spec.kind == VehicleKind.Dropship ? Mathf.Lerp(90f, 15f, sp) : Mathf.Lerp(0f, 70f, sp);
        Rig.speed = 0f;

        // Down-wash: dust or spray under the rotors.
        float alt = next.y - surf;
        if (crewed && alt < 16f)
        {
            fxTimer += dt;
            if (fxTimer > 0.05f)
            {
                fxTimer = 0f;
                float k = 1f - alt / 16f;
                Vector3 at = new Vector3(next.x, surf + 0.2f, next.z);
                Vector3 outDir = Random.insideUnitSphere; outDir.y = 0f;
                if (outDir.sqrMagnitude < 0.01f) outDir = Vector3.forward;
                outDir.Normalize();
                if (overWater) VehicleFx.Emit(FxKind.Spray, at + outDir * Radius * 0.6f, outDir * 10f * k + Vector3.up * 1.5f, 1.6f + Radius * 0.15f, 1.2f, new Color(0.9f, 0.95f, 1f, 0.6f * k), 2, 0.5f, 1f);
                else VehicleFx.Emit(FxKind.Dust, at + outDir * Radius * 0.6f, outDir * 9f * k + Vector3.up * 0.8f, 2f + Radius * 0.2f, 1.6f, new Color(0.52f, 0.45f, 0.36f, 0.55f * k), 2, 0.5f, 1f);
            }
        }
    }

    // ---- jets ---------------------------------------------------------------------------------------

    void StepJet(float dt, in DriveInput c, bool piloted)
    {
        Vector3 pos = transform.position;
        var seat0 = SeatList[0];
        const float stall = 40f;
        if (piloted) throttleSet = Mathf.Clamp01(throttleSet + c.move.y * 0.5f * dt);
        bool burner = piloted && c.boost;
        float targetSpeed = Mathf.Lerp(stall * 1.15f, Spec.maxSpeed, throttleSet) * (burner ? Spec.boost : 1f);
        if (piloted && c.brake) targetSpeed *= 0.55f;
        jetSpeed = Mathf.MoveTowards(jetSpeed, targetSpeed, Spec.accel * (burner ? 1.4f : 1f) * dt);
        Vector3 fwd = airRot * Vector3.forward;
        jetSpeed -= Vector3.Dot(fwd, Vector3.up) * VehicleWorld.G * 0.6f * dt;
        jetSpeed = Mathf.Max(10f, jetSpeed);

        // Where to go: the aim (mouse-aim), or back into the field, or level flight.
        Vector3 wantDir;
        bool outOfField = !VehicleWorld.InField(pos, 60f);
        float ceil = VehicleWorld.BaseY + Spec.ceiling;
        if (outOfField) { Vector3 toC = VehicleWorld.Centre + Vector3.up * (pos.y - VehicleWorld.BaseY) - pos; toC.y = 0f; wantDir = (toC.normalized + Vector3.up * 0.1f).normalized; Say("Leaving the battle: turning back", 1f); }
        else if ((piloted || seat0.Taken) && seat0.hasAim) wantDir = (seat0.aim - pos).normalized;
        else { wantDir = fwd; wantDir.y = 0f; wantDir = wantDir.sqrMagnitude > 0.01f ? wantDir.normalized : Vector3.forward; }
        if (pos.y > ceil && wantDir.y > -0.1f) wantDir.y = -0.25f;
        float alt = pos.y - VehicleWorld.SurfaceY(pos.x, pos.z);
        if (alt < 25f && wantDir.y < 0.2f && !(piloted && seat0.hasAim && alt > 8f)) wantDir.y = Mathf.Max(wantDir.y, 0.25f);   // ground avoidance for the AI / no pilot

        Vector3 d = Quaternion.Inverse(airRot) * wantDir;
        float pitchIn = Mathf.Clamp(d.y * 4f, -1f, 1f), yawIn = Mathf.Clamp(d.x * 4f, -1f, 1f);
        if (d.z < 0f) pitchIn = d.y >= 0f ? 1f : -1f;
        Vector3 rgt = airRot * Vector3.right;
        float bank = Mathf.Asin(Mathf.Clamp(rgt.y, -1f, 1f)) * Mathf.Rad2Deg;
        float wantBank = -Mathf.Clamp(d.x * 3f, -1f, 1f) * 70f;
        float rollIn = Mathf.Clamp((wantBank - bank) / 25f, -1f, 1f);
        if (piloted && Mathf.Abs(c.move.x) > 0.1f) rollIn = -c.move.x;
        float auth = Mathf.Clamp01((jetSpeed - stall * 0.6f) / stall);   // control authority falls off near the stall
        pitchRate = Mathf.MoveTowards(pitchRate, pitchIn * Spec.turnRate * auth, 240f * dt);
        rollRate = Mathf.MoveTowards(rollRate, rollIn * 200f * Mathf.Max(0.3f, auth), 700f * dt);
        airRot = airRot * Quaternion.Euler(-pitchRate * dt, yawIn * 20f * auth * dt, rollRate * dt);
        if (jetSpeed < stall)
        {
            // Stall: the nose falls.
            Vector3 nf = airRot * Vector3.forward;
            Quaternion down = Quaternion.LookRotation(Vector3.Lerp(nf, Vector3.down, 0.6f), airRot * Vector3.up);
            airRot = Quaternion.RotateTowards(airRot, down, 30f * dt * (1f - jetSpeed / stall + 0.2f));
            if (piloted) Say("STALL", 0.5f);
        }
        airRot = Quaternion.Normalize(airRot);
        fwd = airRot * Vector3.forward;
        float sink = jetSpeed < stall ? (stall - jetSpeed) * 0.4f : 0f;
        vel = fwd * jetSpeed + Vector3.down * sink;
        pos += vel * dt;
        transform.SetPositionAndRotation(pos, airRot);
        yaw = airRot.eulerAngles.y;
        grounded = false;
        Rig.speed = 0f;

        float surf = VehicleWorld.SurfaceY(pos.x, pos.z);
        if (pos.y - surf < 1.2f)
        {
            Say("Crashed", 3f);
            vel = Vector3.zero;
            Hurt(Spec.hp * 3f);
            return;
        }
        if (burner)
        {
            fxTimer += dt;
            if (fxTimer > 0.03f)
            {
                fxTimer = 0f;
                for (int s = -1; s <= 1; s += 2)
                    VehicleFx.Emit(FxKind.Fire, transform.TransformPoint(s * 0.5f, -0.05f, -5.6f), vel * 0.8f - fwd * 30f, 1.3f, 0.12f, new Color(1f, 0.6f, 0.3f, 1f));
            }
        }
    }

    // ---- boats --------------------------------------------------------------------------------------

    void StepBoat(float dt, in DriveInput c)
    {
        Vector3 pos = transform.position;
        float wy = VehicleWorld.WaterY(pos.x, pos.z);
        Vector3 f = Flat(yaw), r = Vector3.Cross(Vector3.up, f);
        Vector3 velH = new Vector3(vel.x, 0f, vel.z);
        float vF = Vector3.Dot(velH, f), vS = Vector3.Dot(velH, r);
        if (float.IsNaN(wy))
        {
            // High and dry.
            vel = Vector3.zero;
            pos.y = VehicleWorld.GroundY(pos.x, pos.z);
            transform.position = pos;
            return;
        }
        float throttle = Disabled ? 0f : Mathf.Clamp(c.move.y, -1f, 1f), steer = Disabled ? 0f : Mathf.Clamp(c.move.x, -1f, 1f);
        bool boost = c.boost && throttle > 0.1f;
        float max = Spec.maxSpeed * (boost ? Spec.boost : 1f);
        float plane = Mathf.Clamp01((Mathf.Abs(vF) - 0.35f * Spec.maxSpeed) / (0.3f * Spec.maxSpeed));
        float target = throttle >= 0f ? throttle * max : throttle * Spec.reverseSpeed;
        float a = Spec.accel * (Mathf.Abs(throttle) < 0.05f ? 0.5f : 1f) * (1f + plane * 0.3f);
        if (c.brake) { target = 0f; a = Spec.accel * 1.5f; }
        vF = Mathf.MoveTowards(vF, target, a * dt);
        vS = Mathf.MoveTowards(vS, 0f, Spec.grip * (1f + plane) * dt);
        float yr = steer * Spec.turnRate * Mathf.Clamp01(0.2f + Mathf.Abs(vF) / 6f) * (vF < -0.5f ? -1f : 1f);
        yawRate = Mathf.MoveTowards(yawRate, yr, Spec.turnRate * 2f * dt);
        yaw += yawRate * dt;
        velH = f * vF + r * vS;
        Vector3 next = pos + velH * dt;
        bool landing = Spec.kind == VehicleKind.LandingCraft;
        float minDepth = landing ? 0.25f : Spec.draft + 0.2f;
        beached = false;
        if (velH.sqrMagnitude > 0.01f)
        {
            Vector3 lead = next + velH.normalized * Spec.size.z * 0.48f;
            if (!VehicleWorld.InField(lead, 4f) || VehicleWorld.WaterDepth(lead.x, lead.z) < minDepth || VehicleWorld.Structure(lead.x, lead.z))
            {
                if (landing && vF > 0f) beached = true;
                if (Mathf.Abs(vF) > 4f && !landing) { Hurt(Mathf.Abs(vF) * 6f); if (VehicleCamera.BoundVehicle == this) VehicleCamera.Shake(0.5f); }
                velH = landing ? Vector3.zero : -velH * 0.2f;
                next = pos;
            }
        }
        if (landing && !beached)
        {
            Vector3 bow = pos + f * Spec.size.z * 0.5f;
            beached = VehicleWorld.WaterDepth(bow.x, bow.z) < 0.6f;
        }
        float wNext = VehicleWorld.WaterY(next.x, next.z);
        if (float.IsNaN(wNext)) { next = pos; wNext = wy; velH = Vector3.zero; }
        float y = Mathf.Lerp(pos.y, wNext + plane * 0.35f, 1f - Mathf.Exp(-6f * dt));
        vel = new Vector3(velH.x, (y - pos.y) / Mathf.Max(dt, 1e-3f), velH.z);
        pos = new Vector3(next.x, y, next.z);

        // Pitch and roll on the water; bow up when planing; lean into turns.
        float L = Spec.size.z * 0.45f, W = Spec.size.x * 0.45f;
        float hb = WaterOr(pos + f * L, wNext), hs = WaterOr(pos - f * L, wNext), hr = WaterOr(pos + r * W, wNext), hl = WaterOr(pos - r * W, wNext);
        Vector3 nUp = Vector3.Cross(f * (2f * L) + Vector3.up * (hb - hs), r * (2f * W) + Vector3.up * (hr - hl)).normalized;
        if (nUp.y < 0f) nUp = -nUp;
        smoothN = Vector3.Slerp(smoothN, nUp, 1f - Mathf.Exp(-5f * dt)).normalized;
        float pitch = -plane * 5f + Mathf.Clamp(-(vF - prevVF) / Mathf.Max(dt, 1e-3f) * 0.4f, -3f, 3f);
        prevVF = vF;
        float roll = Mathf.Clamp(-yawRate * 0.12f * Mathf.Clamp01(Mathf.Abs(vF) / Mathf.Max(1f, Spec.maxSpeed) + 0.2f), -10f, 10f);
        accelPitch = Mathf.Lerp(accelPitch, pitch, 1f - Mathf.Exp(-3f * dt));
        Quaternion baseRot = Quaternion.LookRotation(Vector3.ProjectOnPlane(f, smoothN).normalized, smoothN);
        transform.SetPositionAndRotation(pos, baseRot * Quaternion.Euler(accelPitch + rock, 0f, roll));
        grounded = true;
        Rig.speed = vF;

        fxTimer += dt;
        if (fxTimer > 0.05f && Mathf.Abs(vF) > 1.5f)
        {
            fxTimer = 0f;
            Vector3 stern = pos - f * Spec.size.z * 0.5f; stern.y = wNext + 0.1f;
            VehicleFx.Emit(FxKind.Foam, stern, -f * 1.5f + r * Random.Range(-1f, 1f), 2.2f + Mathf.Abs(vF) * 0.08f, 4f, new Color(0.95f, 0.97f, 1f, 0.65f), 1, Spec.size.x * 0.3f, 0.2f);
            if (plane > 0.2f)
                for (int s = -1; s <= 1; s += 2)
                {
                    Vector3 bow = pos + f * Spec.size.z * 0.3f + r * s * Spec.size.x * 0.5f; bow.y = wNext + 0.3f;
                    VehicleFx.Emit(FxKind.Spray, bow, r * s * (3f + vF * 0.2f) + Vector3.up * (2f + plane * 3f), 1.2f + plane, 0.9f, new Color(0.9f, 0.95f, 1f, 0.75f), 1, 0.3f, 1f);
                }
        }
    }

    static float WaterOr(Vector3 p, float fallback)
    {
        float w = VehicleWorld.WaterY(p.x, p.z);
        return float.IsNaN(w) ? fallback : w;
    }

    // ---- submarines -------------------------------------------------------------------------------

    void StepSub(float dt, in DriveInput c)
    {
        Vector3 pos = transform.position;
        float wy = VehicleWorld.WaterY(pos.x, pos.z);
        if (float.IsNaN(wy)) { vel = Vector3.zero; return; }
        Vector3 f = Flat(yaw), r = Vector3.Cross(Vector3.up, f);
        Vector3 velH = new Vector3(vel.x, 0f, vel.z);
        float vF = Vector3.Dot(velH, f), vS = Vector3.Dot(velH, r);
        float throttle = Disabled ? 0f : Mathf.Clamp(c.move.y, -1f, 1f), steer = Disabled ? 0f : Mathf.Clamp(c.move.x, -1f, 1f);
        bool boost = c.boost && throttle > 0.1f;
        float max = Spec.maxSpeed * (boost ? Spec.boost : 1f);
        float target = throttle >= 0f ? throttle * max : throttle * Spec.reverseSpeed;
        float a = Spec.accel * (Mathf.Abs(throttle) < 0.05f ? 0.5f : 1f);
        if (c.brake) { target = 0f; a = Spec.accel * 1.5f; }
        vF = Mathf.MoveTowards(vF, target, a * dt);
        vS = Mathf.MoveTowards(vS, 0f, Spec.grip * dt);
        float yr = steer * Spec.turnRate * Mathf.Clamp01(0.3f + Mathf.Abs(vF) / 4f) * (vF < -0.5f ? -1f : 1f);
        yawRate = Mathf.MoveTowards(yawRate, yr, Spec.turnRate * 1.5f * dt);
        yaw += yawRate * dt;
        // Ballast: slow to answer.
        float vyT = Disabled ? -1f : Mathf.Clamp(c.vertical, -1f, 1f) * Spec.climbRate;
        vel.y = Mathf.MoveTowards(vel.y, vyT, Spec.climbRate * 0.5f * dt);
        velH = f * vF + r * vS;
        Vector3 next = pos + velH * dt + Vector3.up * vel.y * dt;
        float half = Spec.size.y * 0.5f;
        if (!VehicleWorld.InField(next, 6f)) { next = new Vector3(pos.x, next.y, pos.z); velH = -velH * 0.2f; }
        float wNext = VehicleWorld.WaterY(next.x, next.z);
        float g = VehicleWorld.GroundY(next.x, next.z);
        if (float.IsNaN(wNext) || wNext - g < Spec.size.y + 0.4f)
        {
            // Too shallow to go on.
            if (Mathf.Abs(vF) > 3f) { Hurt(Mathf.Abs(vF) * 8f); if (VehicleCamera.BoundVehicle == this) VehicleCamera.Shake(0.5f); }
            next = new Vector3(pos.x, next.y, pos.z); velH = -velH * 0.2f;
            wNext = wy; g = VehicleWorld.GroundY(pos.x, pos.z);
        }
        float top = wNext - half * 0.5f;          // surfaced: the sail and deck above the water
        if (next.y > top) { next.y = top; vel.y = Mathf.Min(0f, vel.y); }
        float floor = g + half + 0.3f;
        if (next.y < floor)
        {
            if (vel.y < -2f || Mathf.Abs(vF) > 5f) { Hurt(20f); VehicleFx.Emit(FxKind.Dust, new Vector3(next.x, g, next.z), Vector3.up, 2f, 2f, new Color(0.4f, 0.38f, 0.32f, 0.6f), 4, 1f, 1f); }
            next.y = floor; vel.y = Mathf.Max(0f, vel.y);
        }
        grounded = next.y <= floor + 0.05f;
        vel = new Vector3(velH.x, vel.y, velH.z);
        pos = next;
        float depth = wNext - pos.y;
        if (depth > Spec.crushDepth)
        {
            Hurt(((depth - Spec.crushDepth) * 3f + 15f) * dt);
            if (VehicleCamera.BoundVehicle == this) VehicleCamera.Shake(0.15f);
            Say($"CRUSH DEPTH: hull failing ({depth:F0} m / {Spec.crushDepth:F0} m)", 0.5f);
        }
        float pitch = -Mathf.Clamp(vel.y / Mathf.Max(1f, Spec.climbRate), -1f, 1f) * 12f;
        float roll = Mathf.Clamp(-yawRate * 0.15f, -8f, 8f);
        accelPitch = Mathf.Lerp(accelPitch, pitch, 1f - Mathf.Exp(-2f * dt));
        transform.SetPositionAndRotation(pos, Quaternion.Euler(accelPitch, yaw, roll));
        Rig.speed = vF;

        fxTimer += dt;
        if (fxTimer > 0.08f && Mathf.Abs(vF) > 1f)
        {
            fxTimer = 0f;
            Vector3 screw = pos - f * Spec.size.z * 0.5f;
            if (depth > 1.5f) VehicleFx.Emit(FxKind.Bubbles, screw, -f * 2f + Vector3.up, 0.35f + Spec.size.x * 0.05f, 2.2f, new Color(0.6f, 0.85f, 1f, 0.6f), 2, Spec.size.x * 0.2f, 0.6f);
            else VehicleFx.Emit(FxKind.Foam, new Vector3(screw.x, wNext + 0.1f, screw.z), -f, 2f, 3.5f, new Color(0.95f, 0.97f, 1f, 0.6f), 1, Spec.size.x * 0.3f, 0.2f);
        }
    }

    // ---- vehicle vs vehicle -----------------------------------------------------------------------

    void PushApart()
    {
        Vector3 p = transform.position;
        Vector3 c1 = Centre;
        float r1 = (Spec.size.x + Spec.size.z) * 0.25f;
        bool moved = false;
        for (int i = 0; i < Live.Count; i++)
        {
            var o = Live[i];
            if (o == this || o == null || o.Spec == null || o.Spec.mover == VehicleMover.Jet || !o.isActiveAndEnabled) continue;
            Vector3 c2 = o.Centre;
            if (Mathf.Abs(c1.y - c2.y) > (Spec.size.y + o.Spec.size.y) * 0.5f) continue;
            Vector3 d = c1 - c2; d.y = 0f;
            float r2 = (o.Spec.size.x + o.Spec.size.z) * 0.25f;
            float min = r1 + r2, dist = d.magnitude;
            if (dist >= min || dist < 1e-3f) continue;
            Vector3 nrm = d / dist;
            float share = o.Dead ? 1f : o.Spec.mass / (o.Spec.mass + Spec.mass);
            p += nrm * (min - dist) * share;
            moved = true;
            // Closing speed in the horizontal only: a boat's wave bob (vel.y) is not a ram.
            Vector3 dvel = vel - o.vel; dvel.y = 0f;
            float rel = Vector3.Dot(dvel, -nrm);
            if (rel > 0f)
            {
                vel += nrm * rel * 0.8f;
                if (rel > 7f && !o.Dead)
                {
                    o.Hurt(rel * rel * Spec.mass * 1.2f);
                    Hurt(rel * rel * o.Spec.mass * 0.6f);
                    VehicleFx.Emit(FxKind.Spark, (c1 + c2) * 0.5f, Vector3.up * 3f, 0.4f, 0.5f, new Color(1f, 0.8f, 0.4f, 1f), 8, 0.5f, 6f);
                    if (VehicleCamera.BoundVehicle == this || VehicleCamera.BoundVehicle == o) VehicleCamera.Shake(0.6f);
                }
            }
        }
        if (moved) transform.position = p;
    }

    // ---- statics: artillery outriggers, front-wheel steering --------------------------------------

    void PoseStatics(float dt)
    {
        if (Spec.kind == VehicleKind.Artillery && statics.Length > 0)
        {
            deployK = Mathf.MoveTowards(deployK, Deployed ? 1f : 0f, dt);
            for (int i = 0; i < statics.Length; i++)
                if (statics[i] != null) statics[i].localRotation = Quaternion.Slerp(staticRest[i], Quaternion.identity, deployK);
        }
        if (Spec.mover == VehicleMover.Wheeled && Mathf.Abs(steerVis) > 0.1f)
        {
            for (int i = 0; i < 2; i++)
            {
                var w = Rig.Part(PartRole.Wheel, i);
                if (w != null) w.localRotation = Quaternion.Euler(0f, steerVis, 0f) * w.localRotation;
            }
        }
    }
    float deployK;

    // ---- the mech's legs: step-and-plant gait with two-bone IK -------------------------------------

    // Walker model (VehicleModels.Walker): pelvis at 4.4 m; hip (+-0.85, -0.1, 0) under it; knee (0, -1.9, 0.5)
    // under the hip; ankle (0, -1.95, -0.5) under the knee; the sole 0.45 m under the ankle.
    static readonly float L1 = Mathf.Sqrt(1.9f * 1.9f + 0.5f * 0.5f), L2 = Mathf.Sqrt(1.95f * 1.95f + 0.5f * 0.5f);
    static readonly float RestThigh = Mathf.Atan2(0.5f, 1.9f), RestShin = Mathf.Atan2(-0.5f, 1.95f);
    const float Sole = 0.45f;
    Transform[] hips = new Transform[2], knees = new Transform[2];
    Quaternion[] hipRest = new Quaternion[2], kneeRest = new Quaternion[2];
    Vector3[] hipLocal = new Vector3[2];
    readonly Vector3[] footPlant = new Vector3[2], footFrom = new Vector3[2], footTo = new Vector3[2];
    readonly float[] stepT = { -1f, -1f };
    bool legsReady;

    void InitLegs()
    {
        for (int i = 0; i < 2; i++)
        {
            hips[i] = Rig.Part(PartRole.Hip, i);
            knees[i] = Rig.Part(PartRole.Knee, i);
            if (hips[i] == null || knees[i] == null) return;
            hipRest[i] = hips[i].localRotation; kneeRest[i] = knees[i].localRotation; hipLocal[i] = hips[i].localPosition;
        }
        legsReady = bodyPart != null;
        for (int i = 0; i < 2; i++) { footPlant[i] = IdealFoot(i, Vector3.zero); stepT[i] = -1f; }
    }

    Vector3 IdealFoot(int i, Vector3 lead)
    {
        float s = i == 0 ? -1f : 1f;
        Vector3 p = transform.position + Flat(yaw) * 0f + Vector3.Cross(Vector3.up, Flat(yaw)) * (s * 0.85f) + lead;
        p.y = VehicleWorld.GroundY(p.x, p.z);
        return p;
    }

    void LegsIK(float dt)
    {
        if (!legsReady) return;
        Vector3 velH = new Vector3(vel.x, 0f, vel.z);
        float spd = velH.magnitude + Mathf.Abs(yawRate) * 0.03f;
        float stepDur = Mathf.Clamp(0.62f - spd * 0.03f, 0.32f, 0.62f);
        float lowest = float.MaxValue;
        for (int i = 0; i < 2; i++)
        {
            int o = 1 - i;
            if (!grounded)
            {
                // In the air: the feet hang under the hips.
                footPlant[i] = transform.TransformPoint((i == 0 ? -0.85f : 0.85f), 0.2f, 0.3f);
                stepT[i] = -1f;
            }
            else if (stepT[i] < 0f)
            {
                Vector3 ideal = IdealFoot(i, velH * 0.3f);
                float d = new Vector2(ideal.x - footPlant[i].x, ideal.z - footPlant[i].z).magnitude;
                bool otherDown = stepT[o] < 0f || stepT[o] > 0.85f;
                if (otherDown && (d > 1.5f || (d > 0.45f && spd < 0.3f && Mathf.Abs(yawRate) < 1f && stepT[o] < 0f) || Mathf.Abs(footPlant[i].y - ideal.y) > 1.2f))
                {
                    footFrom[i] = footPlant[i];
                    footTo[i] = IdealFoot(i, velH * (0.3f + stepDur * 0.6f));
                    stepT[i] = 0f;
                }
            }
            if (stepT[i] >= 0f)
            {
                stepT[i] += dt / stepDur;
                float k = Mathf.Clamp01(stepT[i]);
                float e = k * k * (3f - 2f * k);
                Vector3 p = Vector3.Lerp(footFrom[i], footTo[i], e);
                p.y += Mathf.Sin(k * Mathf.PI) * 0.7f;
                footPlant[i] = p;
                if (stepT[i] >= 1f)
                {
                    stepT[i] = -1f;
                    footPlant[i] = footTo[i];
                    if (VehicleCamera.BoundVehicle == this) VehicleCamera.Shake(0.12f);
                    VehicleFx.Emit(FxKind.Dust, footTo[i] + Vector3.up * 0.2f, Vector3.up * 0.6f, 1.6f, 1.3f, new Color(0.52f, 0.45f, 0.36f, 0.55f), 3, 0.5f, 1.2f);
                }
            }
            lowest = Mathf.Min(lowest, footPlant[i].y);
        }
        // Pelvis: sink to reach the lower foot, and bob with the stride.
        float drop = grounded ? Mathf.Clamp(transform.position.y - lowest, 0f, 1.3f) : 0f;
        float bob = 0f;
        for (int i = 0; i < 2; i++) if (stepT[i] >= 0f) bob = Mathf.Max(bob, Mathf.Sin(Mathf.Clamp01(stepT[i]) * Mathf.PI) * 0.18f);
        bodyPart.localPosition = bodyRestPos - Vector3.up * (drop + 0.12f - bob);
        for (int i = 0; i < 2; i++) SolveLeg(i, footPlant[i] + Vector3.up * Sole);
    }

    void SolveLeg(int i, Vector3 ankleWorld)
    {
        var pelvis = hips[i].parent;
        Vector3 local = pelvis.InverseTransformPoint(ankleWorld) - hipLocal[i];
        float dy = local.y, dz = local.z;
        float D = Mathf.Clamp(Mathf.Sqrt(dy * dy + dz * dz), 0.5f, L1 + L2 - 0.02f);
        float phi = Mathf.Atan2(dz, -dy);
        float cosA = Mathf.Clamp((L1 * L1 + D * D - L2 * L2) / (2f * L1 * D), -1f, 1f);
        float thigh = phi + Mathf.Acos(cosA);
        float ky = -L1 * Mathf.Cos(thigh), kz = L1 * Mathf.Sin(thigh);
        // Rescale the target onto the reachable circle, then aim the shin at it.
        float scale = D / Mathf.Max(1e-3f, Mathf.Sqrt(dy * dy + dz * dz));
        float ty = dy * scale, tz = dz * scale;
        float shin = Mathf.Atan2(tz - kz, -(ty - ky));
        float dh = thigh - RestThigh;
        float dk = shin - (RestShin + dh);
        hips[i].localRotation = hipRest[i] * Quaternion.Euler(-dh * Mathf.Rad2Deg, 0f, 0f);
        knees[i].localRotation = kneeRest[i] * Quaternion.Euler(-dk * Mathf.Rad2Deg, 0f, 0f);
    }
}
