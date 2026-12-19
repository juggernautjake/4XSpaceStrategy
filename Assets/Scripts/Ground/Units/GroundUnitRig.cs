using UnityEngine;

// ============================================================================================
// GROUND UNIT RIG — cheap procedural animation for the A2 unit models (2026-12-18, battle-theatres §6 A2)
//
// "Please keep working on the assets and stuff for the space game. Think through the space battles and
//  ground battles..." [Jacob, 2026-12-18]
//
// One component per spawned unit (GroundUnitModels.Spawn adds it). It never moves the unit itself — the
// battle does that — it only animates what the unit's PARTS do, from a few inputs:
//
//   speed      m/s of the walk / drive cycle (0 = standing still). Drives:
//                infantry      flip-book WalkA, Stand, WalkB, Stand (4 frames per stride);
//                wheels        spin at speed / radius;
//                treads        top run scrolls forward and bottom run back, modulo the link pitch;
//                walker legs   IK-free sine gait (hip swing + knee lift on the forward swing, body bob);
//                spider legs   alternating tripods (yaw swing + lift), slight body bob.
//   SetTarget  a world point: the Turret yaws toward it at turnRate, the Barrel (or walker arm guns)
//              pitch to it (artillery keeps at least its resting elevation); infantry raise to Aim.
//   prone      infantry lie down.     rampOpen   ramps lower / raise.     engineTilt  dropship pods.
//   always     hover bodies bob and roll; lift fans and radar dishes spin.
//   demo       the gallery's cycle: walk a few seconds, stop and aim, stand, with a per-unit offset.
//
// Unscaled time, so it animates while the galaxy is paused (the gallery is a dev tool; the G4 battle can
// set useUnscaledTime = false).
// ============================================================================================
public class GroundUnitRig : MonoBehaviour
{
    public GroundUnitModel Model { get; private set; }
    public Renderer[] Lod0Renderers { get; private set; }
    public Renderer Lod1Renderer { get; private set; }

    [Header("Inputs")]
    public float speed;
    public bool prone;
    public bool rampOpen = true;
    public float engineTilt;
    public float turnRate = 70f;
    public bool demo;
    public bool idleScan = true;
    public bool useUnscaledTime = true;

    Transform[] parts;
    Vector3[] restPos;
    Quaternion[] restRot;
    MeshFilter bodyFilter;
    InfantryPose shownPose = InfantryPose.Stand;
    bool hasTarget;
    Vector3 target;
    float travelled, t, turretYaw, barrelPitch, rampAngle;
    float timeOffset;

    public bool HasTarget => hasTarget;
    public InfantryPose ShownPose => shownPose;

    public void Init(GroundUnitModel m, Transform[] partTransforms, MeshFilter infantryBody, Renderer[] lod0, Renderer lod1)
    {
        Model = m;
        parts = partTransforms;
        bodyFilter = infantryBody;
        Lod0Renderers = lod0;
        Lod1Renderer = lod1;
        restPos = new Vector3[parts.Length];
        restRot = new Quaternion[parts.Length];
        for (int i = 0; i < parts.Length; i++) { restPos[i] = parts[i].localPosition; restRot[i] = parts[i].localRotation; }
        timeOffset = (Mathf.Abs(GetInstanceID()) % 997) * 0.0137f;
        rampAngle = m.rampOpenDeg;
        barrelPitch = m.restElevation;
    }

    /// The transform of the n-th part with this role (null if none): animation and effects hook here
    /// (muzzle flashes at the Barrel, dust at the Wheels ...).
    public Transform Part(PartRole role, int n = 0)
    {
        if (Model == null) return null;
        for (int i = 0; i < Model.parts.Count; i++)
            if (Model.parts[i].role == role && n-- == 0) return parts[i];
        return null;
    }

    public void SetTarget(Vector3? worldPoint)
    {
        hasTarget = worldPoint.HasValue;
        if (hasTarget) target = worldPoint.Value;
    }

    /// Show one infantry pose directly (the gallery's pose row).
    public void ShowPose(InfantryPose p)
    {
        if (bodyFilter == null || Model?.poses == null) return;
        var mesh = Model.poses[(int)p];
        if (mesh != null) bodyFilter.sharedMesh = mesh;
        shownPose = p;
    }

    public bool frozenPose;

    void Update()
    {
        if (Model == null) return;
        float dt = Mathf.Min(useUnscaledTime ? Time.unscaledDeltaTime : Time.deltaTime, 0.1f);
        t += dt;
        float T = t + timeOffset * 10f;

        float spd = speed;
        bool aimNow = hasTarget;
        if (demo)
        {
            // 0-5 s walk, 5-8 s aim, 8-10 s stand.
            float cyc = Mathf.Repeat(T, 10f);
            spd = cyc < 5f ? (Model.kind == GroundUnitKind.Infantry ? 1.4f : Model.kind == GroundUnitKind.Walker ? 2.4f : 3f) : 0f;
            aimNow = cyc >= 5f && cyc < 8f;
            if (!hasTarget) target = transform.position + transform.forward * 60f + Vector3.up * (Model.kind == GroundUnitKind.AntiAir ? 50f : 1.2f);
        }
        travelled += spd * dt;
        float stride = Mathf.Max(0.2f, Model.stride);
        float phase = travelled / stride * Mathf.PI * 2f;

        // ---- infantry flip-book ----
        if (Model.kind == GroundUnitKind.Infantry)
        {
            if (frozenPose) return;
            InfantryPose want;
            if (prone) want = InfantryPose.Prone;
            else if (spd > 0.05f)
            {
                int f = Mathf.FloorToInt(Mathf.Repeat(phase / (Mathf.PI * 2f), 1f) * 4f);
                want = f == 0 ? InfantryPose.WalkA : f == 2 ? InfantryPose.WalkB : InfantryPose.Stand;
            }
            else want = aimNow ? InfantryPose.Aim : InfantryPose.Stand;
            if (want != shownPose) ShowPose(want);
            if (aimNow && spd <= 0.05f && hasTarget) FaceTarget(dt);
            return;
        }

        // ---- turret aim ----
        float wantYaw = turretYaw, wantPitch = Model.restElevation;
        Transform turret = Part(PartRole.Turret);
        if (turret != null)
        {
            if (aimNow)
            {
                Vector3 local = turret.parent.InverseTransformPoint(target) - turret.localPosition;
                wantYaw = Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg;
                Vector3 bl = Quaternion.Inverse(Quaternion.Euler(0, wantYaw, 0)) * local;
                wantPitch = Mathf.Atan2(bl.y, Mathf.Max(0.1f, new Vector2(bl.x, bl.z).magnitude)) * Mathf.Rad2Deg;
            }
            else if (idleScan) wantYaw = Mathf.Sin(T * 0.35f) * 25f;
            turretYaw = Mathf.MoveTowardsAngle(turretYaw, wantYaw, turnRate * dt);
        }
        float minE = Model.kind == GroundUnitKind.Artillery ? Model.restElevation : -8f;
        float maxE = Model.kind == GroundUnitKind.AntiAir ? 80f : Model.kind == GroundUnitKind.Artillery ? 60f : 25f;
        wantPitch = Mathf.Clamp(Mathf.Max(wantPitch, Model.restElevation * (aimNow ? 0f : 1f)), minE, maxE);
        barrelPitch = Mathf.MoveTowards(barrelPitch, wantPitch, turnRate * 0.5f * dt);

        // ---- ramps ----
        rampAngle = Mathf.MoveTowards(rampAngle, rampOpen ? Model.rampOpenDeg : Model.rampClosedDeg, 60f * dt);

        float bob = 0f;
        for (int i = 0; i < parts.Length; i++)
        {
            var p = Model.parts[i];
            var tr = parts[i];
            switch (p.role)
            {
                case PartRole.Turret:
                    tr.localRotation = restRot[i] * Quaternion.Euler(0f, turretYaw, 0f);
                    break;
                case PartRole.Barrel:
                    tr.localRotation = restRot[i] * Quaternion.Euler(-barrelPitch, 0f, 0f);
                    break;
                case PartRole.Wheel:
                    tr.localRotation = restRot[i] * Quaternion.Euler(travelled / Mathf.Max(0.05f, Model.wheelRadius) * Mathf.Rad2Deg, 0f, 0f);
                    break;
                case PartRole.TreadTop:
                    tr.localPosition = restPos[i] + Vector3.forward * Mathf.Repeat(travelled, Model.treadPitch);
                    break;
                case PartRole.TreadBottom:
                    tr.localPosition = restPos[i] - Vector3.forward * Mathf.Repeat(travelled, Model.treadPitch);
                    break;
                case PartRole.Fan:
                    tr.localRotation = restRot[i] * Quaternion.Euler(0f, T * 900f * p.side, 0f);
                    break;
                case PartRole.Radar:
                    tr.localRotation = restRot[i] * Quaternion.Euler(0f, T * 120f, 0f);
                    break;
                case PartRole.HoverBody:
                    tr.localPosition = restPos[i] + Vector3.up * (Mathf.Sin(T * 1.6f) * 0.08f);
                    tr.localRotation = restRot[i] * Quaternion.Euler(Mathf.Sin(T * 1.1f) * 1.2f - spd * 0.6f, 0f, Mathf.Sin(T * 1.3f) * 1.5f);
                    break;
                case PartRole.Ramp:
                    tr.localRotation = Quaternion.Euler(rampAngle, 0f, 0f);
                    break;
                case PartRole.Engine:
                    tr.localRotation = restRot[i] * Quaternion.Euler(Model.engineRestTilt + engineTilt, 0f, 0f);
                    break;
                case PartRole.Hip:
                case PartRole.Knee:
                    bob = Mathf.Max(bob, Legs(i, p, tr, phase, spd));
                    break;
            }
        }
        // Walkers bob as they stride (the first Body part carries the legs).
        if (Model.kind == GroundUnitKind.Walker || Model.kind == GroundUnitKind.Spider)
            for (int i = 0; i < parts.Length; i++)
                if (Model.parts[i].role == PartRole.Body) { parts[i].localPosition = restPos[i] - Vector3.up * bob; break; }
    }

    /// One leg part; returns how much the body should sink this frame.
    float Legs(int i, UnitPart p, Transform tr, float phase, float spd)
    {
        float moving = Mathf.Clamp01(spd / 0.5f);
        if (Model.kind == GroundUnitKind.Walker)
        {
            float ph = phase + (p.side > 0 ? Mathf.PI : 0f);
            if (p.role == PartRole.Hip)
            {
                tr.localRotation = restRot[i] * Quaternion.Euler(-Mathf.Sin(ph) * 24f * moving, 0f, 0f);
                return Mathf.Abs(Mathf.Sin(ph)) * 0.18f * moving;
            }
            tr.localRotation = restRot[i] * Quaternion.Euler(Mathf.Max(0f, Mathf.Cos(ph)) * 38f * moving, 0f, 0f);
            return 0f;
        }
        // Spider: diagonal tripods (front and back of one side with the middle of the other).
        int group = (p.index + (p.side > 0 ? 1 : 0)) % 2;
        float phs = phase + group * Mathf.PI;
        float lift = Mathf.Max(0f, Mathf.Cos(phs)) * 18f * moving;
        if (p.role == PartRole.Hip)
        {
            float swing = -p.side * Mathf.Sin(phs) * 14f * moving;
            tr.localRotation = Quaternion.Euler(0f, swing, 0f) * restRot[i] * Quaternion.Euler(-lift, 0f, 0f);
            return Mathf.Abs(Mathf.Sin(phs * 2f)) * 0.05f * moving;
        }
        tr.localRotation = restRot[i] * Quaternion.Euler(lift * 0.6f, 0f, 0f);
        return 0f;
    }

    void FaceTarget(float dt)
    {
        Vector3 to = target - transform.position;
        to.y = 0f;
        if (to.sqrMagnitude < 0.01f) return;
        var want = Quaternion.LookRotation(to.normalized, Vector3.up);
        transform.rotation = Quaternion.RotateTowards(transform.rotation, want, turnRate * 2f * dt);
    }
}
