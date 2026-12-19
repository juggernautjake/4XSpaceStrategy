using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// VEHICLE BASE — one drivable vehicle: seats, health and armour by facing, damage states, weapons and
// handling (2026-12-18)
//
// Jacob: "we need fully drivable controlable mechs and tanks and flying vehicles and boats and underwater
// ships and stuff like that." Feel target: the vehicle play of the big shooters — our own designs.
//
// ONE component for every kind (VehicleCatalog.Spawn adds it to a GroundUnitModels-spawned model); the
// VehicleSpec picks the mover and the numbers. Split over partial files:
//   VehicleBase.cs          IDrivable (seats, enter / exit, camera), health, armour by facing, damage states
//                           (smoke < 50 %, fire < 25 %, DISABLED < 15 % then burns down, destroyed: blast,
//                           wreck, tank turret thrown, aircraft fall and crash, boats and subs sink), the
//                           specials (smoke, hop, dash, jump jets, deploy, flares, sonar, ramp, troop drop,
//                           self-destruct).
//   VehicleBase.Weapons.cs  firing, muzzles, turret and barrel slewing, lock-on, the beam, reloads, recoil.
//   VehicleBase.Motion.cs   the movers: tracked / wheeled / walker (mech IK gait) / spider / hover / heli /
//                           jet / boat / sub. Kinematic, sampling the battlefield's heights and water.
//
// DRIVING: whoever sits in a seat calls Drive(input) every frame (the player through VehiclePlayer or the
// on-foot soldier's controller, the AI through VehicleAI). Seat 0 drives; every seat fires its own weapons
// (LMB primary, RMB secondary, or RMB zoom on one-weapon gunner seats). When the shared VehicleCamera is
// bound to a seat (Cam(seat)), that seat aims where the camera looks.
// The rig (GroundUnitRig) still animates wheels, treads, fans, hover bob, legs, ramps and engine pods from
// `speed`; turrets, barrels, the mech's legs and the artillery outriggers are posed here in LateUpdate.
// ============================================================================================
[DefaultExecutionOrder(50)]
public partial class VehicleBase : MonoBehaviour, IDrivable
{
    /// Every spawned vehicle (wrecks included until they are removed).
    public static readonly List<VehicleBase> Live = new List<VehicleBase>();
    /// A transport put its troops down: (vehicle, where, how many). The soldier code can spawn real squads.
    public static System.Action<VehicleBase, Vector3, int> TroopsDeployed;
    /// An occupant was thrown out (vehicle destroyed): (vehicle, occupant, where).
    public static System.Action<VehicleBase, GameObject, Vector3> OccupantEjected;

    public sealed class Seat
    {
        public SeatSpec spec;
        public GameObject occupant;
        public bool ai;
        public Weapon[] weapons;
        public Vector3 aim;
        public bool hasAim;
        public float turretYaw, barrelPitch, recoil;
        public bool zoomed;
        public Transform anchor;
        public bool Taken => occupant != null || ai;
    }

    public VehicleSpec Spec { get; private set; }
    public int Team { get; private set; }
    public Color Tint { get; private set; }
    public GroundUnitRig Rig { get; private set; }
    public Seat[] SeatList { get; private set; }
    public float Hp { get; private set; }
    public bool Dead { get; private set; }
    public bool Disabled { get; private set; }
    public bool Deployed { get; private set; }
    public bool RampOpen { get; private set; }
    public bool Grounded => grounded;
    public Vector3 Velocity => vel;
    public float Speed => vel.magnitude;
    public float ForwardSpeed => Vector3.Dot(vel, transform.forward);
    public Vector3 Centre => transform.TransformPoint(0f, Spec.centreY, 0f);
    public float Radius { get; private set; }
    public bool Flaring => VehicleTime.Now < flareUntil;
    public bool Smoked => VehicleTime.Now < smokeUntil;
    public bool Revealed => VehicleTime.Now < revealedUntil;
    public float SpecialCooldown => Mathf.Max(0f, specialCd);
    public float JumpFuel => jumpFuel;
    public float Throttle => throttleSet;
    public float DepthBelowSurface { get { float w = VehicleWorld.WaterY(transform.position); return float.IsNaN(w) ? 0f : w - Centre.y; } }
    public float AltitudeAboveSurface => transform.position.y - VehicleWorld.SurfaceY(transform.position.x, transform.position.z);
    public bool Crashing => Dead && falling;
    /// No damage while in grace: a fresh spawn's few seconds. 2026-12-18: the range's patrol
    /// boat was lost within a second of spawning (before any shot of its own).
    /// Counted down by Step (so synchronous simulations age it too).
    float graceLeft;
    public bool InGrace => graceLeft > 0f;
    public void GraceFor(float seconds) { graceLeft = Mathf.Max(graceLeft, seconds); }

    // HUD feedback.
    public string Notice { get; private set; } = "";
    public float NoticeUntil { get; private set; }
    public float LastHitTime { get; private set; } = -99f;
    public Vector3 LastHitFrom { get; private set; }
    public float HitMarkerTime { get; private set; } = -99f;
    public float KillMarkerTime { get; private set; } = -99f;
    public int Kills { get; private set; }
    public float DamageDealt { get; private set; }

    // Parts (from the rig).
    Transform[] turrets, barrels, statics;
    Quaternion[] turretRest, barrelRest, staticRest;
    Vector3[] barrelRestPos;
    int[] barrelTurret;      // the turret each barrel hangs under (-1 none)
    Transform bodyPart;
    Vector3 bodyRestPos;

    float flareUntil = -99f, smokeUntil = -99f, revealedUntil = -99f, specialCd, burnTick, fxTick, deathT;
    bool specialPrev;
    bool falling;            // a dead aircraft on its way down
    Vector3 turretFlyVel, turretSpin;
    Transform flyingTurret;
    float troopCd;

    public string DisplayName => Spec != null ? Spec.name : name;
    public Transform Root => transform;
    public int Seats => SeatList != null ? SeatList.Length : 0;
    public float Health01 => Spec != null ? Mathf.Clamp01(Hp / Spec.hp) : 0f;

    // ---- setup -----------------------------------------------------------------------------------

    public void Init(VehicleSpec spec, GroundUnitRig rig, int team, Color tint)
    {
        Spec = spec; Rig = rig; Team = team; Tint = tint;
        Hp = spec.hp;
        Radius = 0.5f * Mathf.Sqrt(spec.size.x * spec.size.x + spec.size.y * spec.size.y + spec.size.z * spec.size.z);
        yaw = transform.eulerAngles.y;
        airRot = transform.rotation;
        smoothN = Vector3.up;
        jetSpeed = spec.maxSpeed * 0.6f; throttleSet = 0.55f;
        prevGround = VehicleWorld.GroundY(transform.position);

        var col = gameObject.AddComponent<BoxCollider>();
        col.size = spec.size; col.center = new Vector3(0f, spec.centreY, 0f);
        var rb = gameObject.AddComponent<Rigidbody>();
        rb.isKinematic = true; rb.useGravity = false;

        CollectParts();

        SeatList = new Seat[spec.seats.Length];
        for (int i = 0; i < SeatList.Length; i++)
        {
            var ss = spec.seats[i];
            var s = new Seat { spec = ss, weapons = new Weapon[ss.weapons.Length] };
            for (int k = 0; k < ss.weapons.Length; k++) s.weapons[k] = new Weapon(ss.weapons[k]);
            var a = new GameObject($"Seat {i}").transform;
            a.SetParent(transform, false);
            a.localPosition = ss.anchor;
            s.anchor = a;
            s.aim = transform.position + transform.forward * 100f;
            if (spec.minPitch > 0f) s.barrelPitch = spec.minPitch;
            SeatList[i] = s;
        }
        Live.Add(this);
        DrivableRegistry.Register(this);
    }

    void CollectParts()
    {
        var m = Rig.Model;
        var t = new List<Transform>(); var b = new List<Transform>(); var st = new List<Transform>();
        for (int i = 0; i < m.parts.Count; i++)
        {
            var role = m.parts[i].role;
            if (role == PartRole.Turret) t.Add(null);
            else if (role == PartRole.Barrel) b.Add(null);
            else if (role == PartRole.Static) st.Add(null);
        }
        turrets = new Transform[t.Count]; turretRest = new Quaternion[t.Count];
        barrels = new Transform[b.Count]; barrelRest = new Quaternion[b.Count]; barrelRestPos = new Vector3[b.Count]; barrelTurret = new int[b.Count];
        statics = new Transform[st.Count]; staticRest = new Quaternion[st.Count];
        for (int i = 0; i < turrets.Length; i++) { turrets[i] = Rig.Part(PartRole.Turret, i); turretRest[i] = turrets[i].localRotation; }
        for (int i = 0; i < barrels.Length; i++)
        {
            barrels[i] = Rig.Part(PartRole.Barrel, i); barrelRest[i] = barrels[i].localRotation; barrelRestPos[i] = barrels[i].localPosition;
            barrelTurret[i] = -1;
            for (int k = 0; k < turrets.Length; k++) if (barrels[i].parent == turrets[k]) barrelTurret[i] = k;
        }
        for (int i = 0; i < statics.Length; i++) { statics[i] = Rig.Part(PartRole.Static, i); staticRest[i] = statics[i].localRotation; }
        bodyPart = Rig.Part(PartRole.Body);
        if (bodyPart != null) bodyRestPos = bodyPart.localPosition;
        if (Spec.mover == VehicleMover.Biped) InitLegs();
    }

    /// Take this vehicle out of the live lists NOW (its GameObject is about to be destroyed, which only
    /// happens at the end of the frame). A range or battle restarted in the same frame — every scripted test
    /// does Stop + Start back to back — otherwise had the old range's hulls still in Live: invisible
    /// obstacles that the new vehicles rammed (PushApart's crash damage), shot and were shot by.
    public void Retire()
    {
        Live.Remove(this);
        DrivableRegistry.Unregister(this);
        if (VehicleCamera.BoundVehicle == this) VehicleCamera.Unbind();
        enabled = false;
        var ai = GetComponent<VehicleAI>(); if (ai != null) ai.enabled = false;
    }

    /// Retire every vehicle under `root` (see Retire).
    public static void RetireAll(Transform root)
    {
        if (root == null) return;
        foreach (var v in root.GetComponentsInChildren<VehicleBase>(true)) v.Retire();
    }

    void OnDestroy()
    {
        Live.Remove(this);
        DrivableRegistry.Unregister(this);
        if (VehicleCamera.BoundVehicle == this) VehicleCamera.Unbind();
        if (SeatList != null)
            foreach (var s in SeatList) foreach (var w in s.weapons) if (w.beam != null) Destroy(w.beam.gameObject);
    }

    // ---- IDrivable ----------------------------------------------------------------------------------

    public bool CanEnter(Vector3 fromPos)
    {
        if (Dead || SeatList == null) return false;
        if ((fromPos - Centre).sqrMagnitude > (Radius + 4f) * (Radius + 4f)) return false;
        return FreeSeat(0) >= 0;
    }

    /// The first free seat from `from` on (wrapping), or -1.
    public int FreeSeat(int from)
    {
        for (int k = 0; k < SeatList.Length; k++)
        {
            int i = (from + k) % SeatList.Length;
            if (!SeatList[i].Taken) return i;
        }
        return -1;
    }

    public int SeatOf(GameObject occupant)
    {
        if (occupant == null || SeatList == null) return -1;
        for (int i = 0; i < SeatList.Length; i++) if (SeatList[i].occupant == occupant) return i;
        return -1;
    }

    public Transform SeatAnchor(int seat) => SeatList != null && seat >= 0 && seat < SeatList.Length ? SeatList[seat].anchor : transform;

    public void Enter(int seat, GameObject occupant)
    {
        if (Dead || SeatList == null || occupant == null) return;
        int old = SeatOf(occupant);
        if (old >= 0) SeatList[old].occupant = null;
        if (seat < 0 || seat >= SeatList.Length || SeatList[seat].Taken) seat = FreeSeat(Mathf.Max(0, seat));
        if (seat < 0) { if (old >= 0) SeatList[old].occupant = occupant; return; }
        SeatList[seat].occupant = occupant;
        if (VehicleCamera.BoundVehicle == this && old >= 0 && VehicleCamera.BoundSeat == old) VehicleCamera.Bind(this, seat);
    }

    public void Exit(int seat, out Vector3 exitPos)
    {
        exitPos = ExitPoint();
        if (SeatList == null || seat < 0 || seat >= SeatList.Length) return;
        SeatList[seat].occupant = null;
        if (VehicleCamera.BoundVehicle == this && VehicleCamera.BoundSeat == seat) VehicleCamera.Unbind();
        if (seat == 0) { ctl = default; ctlFrame = -10; }
        StopBeams(SeatList[seat]);
    }

    public Vector3 ExitPoint()
    {
        Vector3 p = transform.position + transform.right * (Spec.size.x * 0.5f + 1.6f);
        p.y = VehicleWorld.SurfaceY(p.x, p.z) + 0.1f;
        return p;
    }

    public void Drive(in DriveInput input, float dt)
    {
        if (Dead || SeatList == null) return;
        int s = Mathf.Clamp(input.seat, 0, SeatList.Length - 1);
        var seat = SeatList[s];
        if (VehicleCamera.IsBound(this, s))
        {
            VehicleCamera.Look(input.look);
            seat.aim = VehicleCamera.AimPoint;
            seat.hasAim = true;
        }
        if (s == 0)
        {
            ctl = input; ctlFrame = Time.frameCount;
            HandleSpecial(input);
        }
        ApplyPose();
        seat.zoomed = seat.spec.zoom && seat.weapons.Length < 2 && input.fire2;
        if (seat.weapons.Length > 0) Trigger(seat, seat.weapons[0], input.fire1, dt);
        if (seat.weapons.Length > 1) Trigger(seat, seat.weapons[1], input.fire2, dt);
    }

    public Camera Cam(int seat)
    {
        VehicleCamera.Bind(this, Mathf.Clamp(seat, 0, Mathf.Max(0, Seats - 1)));
        return VehicleCamera.Camera;
    }

    public void TakeDamage(in CombatHit hit) => TakeDamageFrom(hit, null);

    /// Set where a seat aims (the AI; the player's seats aim with the camera).
    public void SetAim(int seat, Vector3 worldPoint)
    {
        if (SeatList == null || seat < 0 || seat >= SeatList.Length) return;
        SeatList[seat].aim = worldPoint; SeatList[seat].hasAim = true;
    }

    /// Mark seats as AI-crewed (they count as taken; VehicleAI drives them).
    public void SetAiCrew(bool on)
    {
        if (SeatList == null) return;
        foreach (var s in SeatList) if (!s.spec.passenger) s.ai = on;
    }

    void Say(string msg, float secs = 2f) { Notice = msg; NoticeUntil = VehicleTime.Now + secs; }

    // ---- damage ------------------------------------------------------------------------------------

    /// Apply a hit; returns the damage that got through the armour. Same-team hits do nothing.
    public float TakeDamageFrom(in CombatHit h, VehicleBase attacker)
    {
        if (Dead || Spec == null) return 0f;
        if (InGrace && h.kind != GcDamage.Repair) return 0f;
        if (attacker != null && attacker != this && attacker.Team == Team) return 0f;
        if (attacker == null && h.team == Team) return 0f;   // a same-team round from the soldier side: no friendly fire
        Vector3 c = Centre;
        Vector3 local = transform.InverseTransformDirection(h.point - c);
        Vector3 e = Spec.size * 0.5f;
        float ax = Mathf.Abs(local.x) / Mathf.Max(0.1f, e.x), ay = local.y / Mathf.Max(0.1f, e.y), az = Mathf.Abs(local.z) / Mathf.Max(0.1f, e.z);
        float arm;
        if (ay > 0.75f && ay >= ax && ay >= az) arm = Spec.armTop;
        else if (az >= ax) arm = local.z >= 0f ? Spec.armFront : Spec.armRear;
        else arm = Spec.armSide;
        float eff = h.damage * Mathf.Clamp(1f - Mathf.Max(0f, arm - h.armourPierce), 0.1f, 1f);
        Hp -= eff;
        LastHitTime = VehicleTime.Now;
        LastHitFrom = h.point;
        if (VehicleCamera.BoundVehicle == this) VehicleCamera.Shake(Mathf.Clamp(eff / 250f, 0.05f, 1f));
        if (Hp <= 0f) Kill(attacker);
        else if (!Disabled && Hp < Spec.hp * 0.15f && !Spec.Air)
        {
            Disabled = true;
            Say("DISABLED: mobility lost, burning down", 4f);
        }
        return eff;
    }

    /// Damage that ignores armour (crush depth, crashes, burning down).
    public void Hurt(float dmg)
    {
        if (Dead) return;
        if (dmg > 0f && InGrace) return;
        Hp -= dmg;
        if (Hp <= 0f) Kill(null);
    }

    public void OnShotHit(float dealt, bool killed)
    {
        DamageDealt += dealt;
        HitMarkerTime = VehicleTime.Now;
        if (killed) { KillMarkerTime = VehicleTime.Now; Kills++; }
    }

    void Kill(VehicleBase by)
    {
        if (Dead) return;
        Dead = true; Hp = 0f; deathT = VehicleTime.Now;
        DrivableRegistry.Unregister(this);
        if (by != null && by != this) { /* the killer's OnShotHit gets killed=true from the projectile code */ }
        foreach (var s in SeatList) StopBeams(s);
        VehicleFx.Marker(null, 0f, Color.clear);
        // Throw the crew out.
        for (int i = 0; i < SeatList.Length; i++)
        {
            var occ = SeatList[i].occupant;
            if (occ == null) continue;
            OccupantEjected?.Invoke(this, occ, ExitPoint());
        }
        bool airborne = Spec.Air && AltitudeAboveSurface > 2f;
        if (airborne) { falling = true; VehicleFx.Explosion(Centre, Radius * 0.35f); }
        else Blowup();
        // Char the paint.
        var dark = new Color(0.08f, 0.08f, 0.08f);
        if (Rig.Lod0Renderers != null) foreach (var r in Rig.Lod0Renderers) GroundUnitModels.SetTint(r, dark);
        GroundUnitModels.SetTint(Rig.Lod1Renderer, dark);
        Rig.speed = 0f;
    }

    void Blowup()
    {
        Vector3 c = Centre;
        VehicleFx.Explosion(c, Mathf.Clamp(Radius * 0.6f, 2f, 9f));
        bool killedAny = false;
        VehicleProjectiles.Blast(c, Mathf.Clamp(Radius * 1.4f, 5f, 16f), 160f, 0.2f, -1, null, this, ref killedAny);
        CombatEvents.Raise(new CombatHit { point = c, normal = Vector3.up, damage = 160f, armourPierce = 0.2f, team = -1, explosive = true, radius = Mathf.Clamp(Radius * 1.4f, 5f, 16f) });
        if (VehicleCamera.BoundVehicle == this) VehicleCamera.Shake(1f);
        // A tank's turret goes up.
        if ((Spec.kind == VehicleKind.Tank || Spec.kind == VehicleKind.Artillery || Spec.kind == VehicleKind.HoverTank) && turrets.Length > 0 && turrets[0] != null)
        {
            flyingTurret = turrets[0];
            flyingTurret.SetParent(transform.parent, true);
            turretFlyVel = Vector3.up * Random.Range(9f, 14f) + Random.insideUnitSphere * 3f;
            turretSpin = Random.insideUnitSphere * 220f;
        }
    }

    // ---- per frame ------------------------------------------------------------------------------------

    void Update()
    {
        if (Spec == null) return;
        float dt = VehicleTime.Dt;
        if (Dead) { WreckUpdate(dt); return; }
        bool fresh = Time.frameCount - ctlFrame <= 1;
        Step(dt, fresh ? ctl : default, fresh);
        TickWeapons(dt);
        DamageStates(dt);
        if (specialCd > 0f) specialCd -= dt;
        if (troopCd > 0f) troopCd -= dt;
    }

    void LateUpdate()
    {
        if (Spec == null || Dead) return;
        float dt = VehicleTime.Dt;
        SlewTurrets(dt);
        ApplyPose();
        PoseStatics(dt);
        if (Spec.mover == VehicleMover.Biped) LegsIK(dt);
        if (Spec.kind == VehicleKind.Artillery && VehicleCamera.IsBound(this, 0)) ArtilleryMarker();
    }

    void DamageStates(float dt)
    {
        float h = Health01;
        if (Disabled)
        {
            burnTick += dt;
            Hurt(Spec.hp * 0.012f * dt);   // burns down over ~12 s
        }
        if (h >= 0.5f) return;
        fxTick += dt;
        float every = h < 0.25f ? 0.06f : 0.12f;
        if (fxTick < every) return;
        fxTick = 0f;
        if (Spec.Underwater && DepthBelowSurface > 1f)
        {
            VehicleFx.Emit(FxKind.Bubbles, Centre + Vector3.up * Spec.size.y * 0.4f, Vector3.up * 2f, 0.5f, 2f, new Color(0.6f, 0.85f, 1f, 0.6f), 2, 0.6f, 0.5f);
            return;
        }
        Vector3 top = transform.TransformPoint(0f, Spec.centreY + Spec.size.y * 0.45f, -Spec.size.z * 0.2f);
        VehicleFx.Burning(top, Mathf.Clamp(Radius * 0.35f, 0.8f, 3f), h < 0.25f, -vel * 0.3f);
    }

    void WreckUpdate(float dt)
    {
        float t = VehicleTime.Now - deathT;
        Vector3 p = transform.position;
        if (falling)
        {
            vel.y -= VehicleWorld.G * dt;
            p += vel * dt;
            transform.position = p;
            transform.rotation = transform.rotation * Quaternion.Euler(20f * dt, 160f * dt, 35f * dt);
            fxTick += dt;
            if (fxTick > 0.05f) { fxTick = 0f; VehicleFx.Burning(Centre, 1.6f, true, -vel * 0.2f); }
            float s = VehicleWorld.SurfaceY(p.x, p.z);
            if (p.y <= s)
            {
                falling = false;
                p.y = s; transform.position = p;
                vel = Vector3.zero;
                Blowup();
                if (!float.IsNaN(VehicleWorld.WaterY(p.x, p.z)) && VehicleWorld.WaterDepth(p.x, p.z) > 1.5f) sinking = true;
            }
            return;
        }
        if (flyingTurret != null)
        {
            turretFlyVel.y -= VehicleWorld.G * dt;
            Vector3 tp = flyingTurret.position + turretFlyVel * dt;
            float g = VehicleWorld.GroundY(tp.x, tp.z);
            if (tp.y <= g) { tp.y = g; turretFlyVel = Vector3.zero; turretSpin = Vector3.zero; }
            flyingTurret.position = tp;
            flyingTurret.rotation = flyingTurret.rotation * Quaternion.Euler(turretSpin * dt);
        }
        bool wet = !float.IsNaN(VehicleWorld.WaterY(p.x, p.z)) && VehicleWorld.WaterDepth(p.x, p.z) > 1f;
        if (Spec.mover == VehicleMover.Boat || Spec.mover == VehicleMover.Sub || sinking || (wet && Spec.kind == VehicleKind.Hovercraft))
        {
            float g = VehicleWorld.GroundY(p.x, p.z) + (Spec.mover == VehicleMover.Sub ? Spec.size.y * 0.5f : 0f);
            if (p.y > g)
            {
                p.y = Mathf.Max(g, p.y - (Spec.mover == VehicleMover.Sub ? 2.5f : 0.7f) * dt);
                transform.position = p;
                transform.rotation = transform.rotation * Quaternion.Euler(1.5f * dt, 0f, 3f * dt);
                fxTick += dt;
                if (fxTick > 0.1f) { fxTick = 0f; VehicleFx.Emit(FxKind.Bubbles, Centre, Vector3.up * 3f, 0.6f, 2.5f, new Color(0.6f, 0.85f, 1f, 0.6f), 3, Radius * 0.3f, 1f); }
            }
        }
        else if (t < 25f)
        {
            fxTick += dt;
            if (fxTick > (t < 8f ? 0.08f : 0.2f)) { fxTick = 0f; VehicleFx.Burning(Centre + Vector3.up * Spec.size.y * 0.4f, Mathf.Clamp(Radius * 0.35f, 1f, 3f), t < 12f, Vector3.zero); }
        }
        if (t > 90f) Destroy(gameObject);
    }

    // ---- specials -----------------------------------------------------------------------------------

    void HandleSpecial(in DriveInput c)
    {
        bool pressed = c.special && !specialPrev;
        specialPrev = c.special;
        if (!pressed) return;
        switch (Spec.special)
        {
            case VehicleSpecial.Smoke:
                if (specialCd > 0f) { Say($"Smoke reloading ({specialCd:F0} s)"); return; }
                VehicleFx.SmokeScreen(Centre, transform.forward, Spec.size.x * 4f);
                VehicleProjectiles.BreakLocks(this);
                smokeUntil = VehicleTime.Now + 10f; specialCd = 20f;
                Say("Smoke screen");
                break;
            case VehicleSpecial.Hop:
                if (specialCd > 0f || !grounded) return;
                vel.y = 7.5f; grounded = false; specialCd = 1.5f;
                VehicleFx.Emit(FxKind.Dust, transform.position, Vector3.up, 2f, 1.5f, new Color(0.52f, 0.45f, 0.36f, 0.7f), 6, 1f, 2f);
                break;
            case VehicleSpecial.Dash:
                if (specialCd > 0f) return;
                {
                    Vector3 d = transform.forward * c.move.y + transform.right * c.move.x;
                    if (d.sqrMagnitude < 0.01f) d = transform.forward;
                    d.y = 0f;
                    vel += d.normalized * 16f;
                    specialCd = 4f;
                    VehicleFx.Emit(FxKind.Flash, Centre - d.normalized * 2f, Vector3.zero, 3f, 0.15f, new Color(0.6f, 0.85f, 1f, 1f));
                    if (VehicleCamera.BoundVehicle == this) VehicleCamera.Shake(0.3f);
                    Say("Dash");
                }
                break;
            case VehicleSpecial.Deploy:
                if (Speed > 1.5f) { Say("Stop to deploy"); return; }
                Deployed = !Deployed;
                Say(Deployed ? "Deployed: howitzer ready (indirect fire)" : "Packed up: free to move", 3f);
                break;
            case VehicleSpecial.Flares:
                if (specialCd > 0f) { Say($"Flares reloading ({specialCd:F0} s)"); return; }
                VehicleFx.Flares(Centre, vel);
                VehicleProjectiles.BreakLocks(this);
                flareUntil = VehicleTime.Now + 3f; specialCd = 12f;
                Say("Flares");
                break;
            case VehicleSpecial.Sonar:
                if (specialCd > 0f) { Say($"Sonar recharging ({specialCd:F0} s)"); return; }
                Ping();
                break;
            case VehicleSpecial.Ramp:
                RampOpen = !RampOpen;
                Rig.rampOpen = RampOpen;
                if (RampOpen && beached) DeployTroops(transform.position + transform.forward * (Spec.size.z * 0.5f + 5f));
                else Say(RampOpen ? (beached ? "Ramp down" : "Ramp down (beach her to land troops)") : "Ramp up");
                break;
            case VehicleSpecial.TroopDrop:
                if (Spec.mover == VehicleMover.Heli)
                {
                    RampOpen = !RampOpen; Rig.rampOpen = RampOpen;
                    if (RampOpen && AltitudeAboveSurface < 4f) DeployTroops(transform.position - transform.forward * (Spec.size.z * 0.5f + 4f));
                    else Say(RampOpen ? "Ramp open (land to drop the squad)" : "Ramp closed");
                }
                else
                {
                    if (Speed > 3f) { Say("Slow down to drop troops"); return; }
                    DeployTroops(transform.position - transform.forward * (Spec.size.z * 0.5f + 4f));
                }
                break;
            case VehicleSpecial.SelfDestruct:
                {
                    Say("Self-destruct");
                    bool k = false;
                    float dealt = VehicleProjectiles.Blast(Centre, 12f, 700f, 0.4f, Team, this, this, ref k);
                    if (dealt > 0f) OnShotHit(dealt, k);
                    Hurt(Spec.hp * 2f);
                }
                break;
        }
    }

    void Ping()
    {
        specialCd = 6f;
        const float range = 500f;
        int n = 0;
        foreach (var v in Live)
        {
            if (v == this || v.Dead) continue;
            if ((v.Centre - Centre).sqrMagnitude > range * range) continue;
            v.revealedUntil = VehicleTime.Now + 8f;
            if (v.Team != Team) n++;
        }
        revealedUntil = VehicleTime.Now + 4f;   // pinging gives you away
        VehicleFx.Ring(Centre, range * 0.4f, 1.6f, new Color(0.3f, 1f, 0.8f, 0.9f));
        VehicleFx.Ring(Centre, range, 3f, new Color(0.3f, 1f, 0.8f, 0.6f));
        Say($"Sonar ping: {n} contact{(n == 1 ? "" : "s")}", 3f);
    }

    /// Put a squad on the ground next to a transport (a visual squad; TroopsDeployed lets the soldier code
    /// spawn real ones).
    void DeployTroops(Vector3 at)
    {
        if (troopCd > 0f) { Say("Troops already out"); return; }
        troopCd = 10f;
        int n = 0;
        foreach (var s in SeatList) if (s.spec.passenger) n++;
        n = Mathf.Clamp(n, 4, 8);
        at.y = VehicleWorld.GroundY(at);
        if (VehicleWorld.WaterDepth(at.x, at.z) > 1.2f) { Say("Too deep to put troops out here"); return; }
        try
        {
            var model = GroundUnitModels.Get(UnitRequest.Soldier(0, InfantryKit.Medium));
            var members = new List<GroundUnitModels.Member>();
            for (int i = 0; i < n; i++)
                members.Add(new GroundUnitModels.Member(model, new Vector3((i % 4 - 1.5f) * 1.6f, 0f, -(i / 4) * 1.8f)));
            Quaternion facing = Quaternion.LookRotation((at - transform.position).WithY(0f).normalized + Vector3.forward * 1e-4f);
            GroundUnitModels.SpawnSquad(members, transform.parent, at, facing, Tint, BannerIcon.Infantry, "Deployed squad", w => VehicleWorld.GroundY(w));
        }
        catch (System.Exception e) { Debug.LogWarning($"[Vehicles] squad spawn failed: {e.Message}"); }
        TroopsDeployed?.Invoke(this, at, n);
        Say($"{n} troops deployed", 3f);
    }
}

public static class VehicleVecExt
{
    public static Vector3 WithY(this Vector3 v, float y) { v.y = y; return v; }
}
