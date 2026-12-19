using UnityEngine;

// ============================================================================================
// VEHICLE CAMERA — the shared third-person camera for every drivable (2026-12-18)
//
// Jacob: "we need fully drivable controlable mechs and tanks and flying vehicles and boats and underwater
// ships and stuff like that." The camera is the feel: an orbit behind the vehicle that the mouse swings
// (and that is the aim: whatever the screen centre covers is where the seat's guns point), a closer
// over-the-turret view for gunner seats with a right-mouse ZOOM, a high look-down for deployed artillery,
// a wider FOV when boosting, and shake on every shot, hit, landing and footfall.
//
// IDrivable.Cam(seat) binds it to a seat and returns Camera.main; Exit (or Unbind) lets it go. While bound
// it owns the camera: BattlefieldViewer.CameraOwner is set so the dev viewer keeps drawing the field but
// stops moving the camera. It runs before the viewer's and the underwater layer's LateUpdate (order 9990),
// so the depth fog follows this camera. AimPoint is where the screen centre meets the ground or a hull
// (ground sampled by VehicleWorld.RayGround; hulls by VehicleProjectiles.SegmentHit), skipping the bound
// vehicle itself.
//
// On foot (no vehicle; the vehicle test range's stand-in pilot) BindFoot(transform) orbits that instead.
// ============================================================================================
[DefaultExecutionOrder(9990)]
public class VehicleCamera : MonoBehaviour
{
    static VehicleCamera inst;
    public static VehicleBase BoundVehicle { get; private set; }
    public static int BoundSeat { get; private set; }
    public static Transform BoundFoot { get; private set; }
    public static Vector3 AimPoint { get; private set; }
    public static bool AimOnHull { get; private set; }
    public static VehicleBase AimHull { get; private set; }
    public static Camera Camera => inst != null ? inst.cam : Camera.main;
    public static bool Zoomed { get; private set; }
    public static float Yaw => inst != null ? inst.yaw : 0f;

    Camera cam;
    float yaw, pitch = 12f, fov = 60f, shake, savedFov, savedNear, savedFar;
    float sensitivity = 2.2f;
    Vector3 smoothPivot;
    bool snap = true;

    static VehicleCamera Ensure()
    {
        if (inst != null) return inst;
        var go = new GameObject("VehicleCamera");
        inst = go.AddComponent<VehicleCamera>();
        inst.cam = Camera.main;
        return inst;
    }

    public static bool IsBound(VehicleBase v, int seat) => v != null && BoundVehicle == v && BoundSeat == seat;

    public static void Bind(VehicleBase v, int seat)
    {
        var c = Ensure();
        if (c.cam == null) c.cam = Camera.main;
        if (BoundVehicle == null && BoundFoot == null && c.cam != null) { c.savedFov = c.cam.fieldOfView; c.savedNear = c.cam.nearClipPlane; c.savedFar = c.cam.farClipPlane; }
        if (BoundVehicle != v) { c.yaw = v.transform.eulerAngles.y; c.pitch = v.Spec.mover == VehicleMover.Jet ? 4f : 12f; c.snap = true; }
        BoundVehicle = v; BoundSeat = seat; BoundFoot = null;
        BattlefieldViewer.CameraOwner = c;
        AimPoint = v.transform.position + v.transform.forward * 100f;
    }

    public static void BindFoot(Transform t)
    {
        var c = Ensure();
        if (c.cam == null) c.cam = Camera.main;
        if (BoundVehicle == null && BoundFoot == null && c.cam != null) { c.savedFov = c.cam.fieldOfView; c.savedNear = c.cam.nearClipPlane; c.savedFar = c.cam.farClipPlane; }
        BoundVehicle = null; BoundFoot = t; c.snap = true;
        BattlefieldViewer.CameraOwner = c;
    }

    /// Let the camera go (the viewer takes it back).
    public static void Unbind()
    {
        if (inst != null && inst.cam != null && (BoundVehicle != null || BoundFoot != null || ReferenceEquals(BattlefieldViewer.CameraOwner, inst)))
        {
            inst.cam.fieldOfView = inst.savedFov > 1f ? inst.savedFov : 60f;
            if (inst.savedFar > 0f) { inst.cam.nearClipPlane = inst.savedNear; inst.cam.farClipPlane = inst.savedFar; }
        }
        BoundVehicle = null; BoundFoot = null;
        if (inst != null && ReferenceEquals(BattlefieldViewer.CameraOwner, inst)) BattlefieldViewer.CameraOwner = null;
    }

    /// Mouse look (degrees-ish per unit of axis).
    public static void Look(Vector2 delta)
    {
        var c = Ensure();
        float k = c.sensitivity * (Zoomed ? 0.35f : 1f);
        c.yaw += delta.x * k;
        c.pitch = Mathf.Clamp(c.pitch - delta.y * k, -70f, 80f);
    }

    public static void Shake(float amount) { var c = Ensure(); c.shake = Mathf.Min(1.2f, c.shake + amount); }

    /// Point the camera's yaw (tests and spawns).
    public static void SetYawPitch(float y, float p) { var c = Ensure(); c.yaw = y; c.pitch = p; }

    void LateUpdate()
    {
        if (cam == null) { cam = Camera.main; if (cam == null) return; }
        if (BoundVehicle == null && BoundFoot == null)
        {
            // What we followed was destroyed: give the camera back.
            if (ReferenceEquals(BattlefieldViewer.CameraOwner, this)) Unbind();
            return;
        }
        if ((BoundVehicle != null && BoundVehicle.Spec == null) || (BoundFoot == null && BoundVehicle == null) || !BattlefieldViewer.Active) { Unbind(); return; }
        float dt = VehicleTime.Dt;
        Vector3 pivot; float dist, wantFov = 60f;
        VehicleBase v = BoundVehicle;
        Zoomed = false;
        if (v != null)
        {
            var spec = v.Spec;
            var seat = v.SeatList[Mathf.Clamp(BoundSeat, 0, v.SeatList.Length - 1)];
            bool gunner = BoundSeat > 0 && seat.spec.turret >= 0;
            pivot = v.transform.position + Vector3.up * spec.camHeight;
            if (spec.mover == VehicleMover.Sub || spec.mover == VehicleMover.Jet) pivot = v.Centre + Vector3.up * spec.camHeight * 0.6f;
            dist = spec.camDist;
            if (gunner || (BoundSeat > 0 && !seat.spec.passenger))
            {
                pivot = seat.anchor.position + Vector3.up * 1.4f;
                dist = Mathf.Max(4f, spec.camDist * 0.45f);
            }
            if (seat.zoomed)
            {
                Zoomed = true;
                pivot = seat.anchor.position + Vector3.up * 1.0f;
                dist = 1.5f;
                wantFov = 24f;
            }
            if (v.Deployed) { dist = 70f; pivot = v.transform.position + Vector3.up * 8f; }
            if (!v.Dead && (v.Spec.mover == VehicleMover.Jet ? v.Speed > v.Spec.maxSpeed * 1.05f : (v.Speed > v.Spec.maxSpeed * 0.95f && seat == v.SeatList[0]))) wantFov = 72f;
            if (v.Dead) dist *= 1.6f;
        }
        else
        {
            pivot = BoundFoot.position + Vector3.up * 1.7f;
            dist = 4.5f;
        }

        smoothPivot = snap ? pivot : Vector3.Lerp(smoothPivot, pivot, 1f - Mathf.Exp(-18f * dt));
        snap = false;
        var rot = Quaternion.Euler(pitch, yaw, 0f);
        Vector3 pos = smoothPivot - rot * Vector3.forward * dist;
        // Keep the camera out of the ground (it may go under the water with a sub).
        float g = VehicleWorld.GroundY(pos.x, pos.z) + 0.8f;
        if (pos.y < g) pos.y = g;
        // Shake: a little positional and rotational noise.
        Quaternion look = Quaternion.LookRotation(smoothPivot + rot * Vector3.forward * 30f - pos, Vector3.up);
        if (shake > 0.001f)
        {
            float t = Time.unscaledTime * 32f;
            float s = shake * shake;
            look *= Quaternion.Euler((Mathf.PerlinNoise(t, 0.3f) - 0.5f) * 5f * s, (Mathf.PerlinNoise(0.7f, t) - 0.5f) * 5f * s, (Mathf.PerlinNoise(t, t) - 0.5f) * 3f * s);
            pos += look * new Vector3(Mathf.PerlinNoise(t * 0.7f, 2f) - 0.5f, Mathf.PerlinNoise(3f, t * 0.7f) - 0.5f, 0f) * 0.6f * s;
            shake = Mathf.MoveTowards(shake, 0f, dt * 1.8f);
        }
        cam.transform.SetPositionAndRotation(pos, look);
        fov = Mathf.Lerp(fov, wantFov, 1f - Mathf.Exp(-6f * dt));
        cam.fieldOfView = fov;
        cam.nearClipPlane = Zoomed ? 0.3f : 0.2f;
        cam.farClipPlane = Mathf.Max(cam.farClipPlane, 6000f);

        // The aim: where the screen centre meets a hull or the ground.
        Vector3 dir = look * Vector3.forward;
        const float range = 2500f;
        Vector3 start = pos + dir * Mathf.Max(0f, Vector3.Dot(smoothPivot - pos, dir));   // from beside the vehicle, not behind it
        Vector3 end = start + dir * range;
        Vector3 best = end; AimOnHull = false; AimHull = null;
        if (VehicleWorld.RayGround(start, dir, range, out Vector3 gp, 6f)) best = gp;
        if (VehicleProjectiles.SegmentHit(start, best, v, out var hull, out float th, out _)) { best = start + (best - start) * th; AimOnHull = true; AimHull = hull; }
        AimPoint = best;
    }
}
