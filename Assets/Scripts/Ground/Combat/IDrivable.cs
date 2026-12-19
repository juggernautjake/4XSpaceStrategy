// Assets/Scripts/Ground/Combat/IDrivable.cs
using UnityEngine;
public interface IDrivable {
    string DisplayName { get; }
    Transform Root { get; }
    int Seats { get; }
    bool CanEnter(Vector3 fromPos);
    Transform SeatAnchor(int seat);
    void Enter(int seat, GameObject occupant);
    void Exit(int seat, out Vector3 exitPos);
    void Drive(in DriveInput input, float dt);
    Camera Cam(int seat);
    float Health01 { get; }
    void TakeDamage(in CombatHit hit);
}
public struct DriveInput { public Vector2 move; public float vertical; public Vector2 look; public bool fire1, fire2, boost, brake, special, exit; public int seat; }

/// Every drivable on the field (2026-12-18). Vehicles register themselves; the soldier finds one to board
/// with Nearest. Factory spawns any kind by name (set by the vehicle code).
public static class DrivableRegistry {
    public static readonly System.Collections.Generic.List<IDrivable> All = new System.Collections.Generic.List<IDrivable>();
    public static System.Func<string, Vector3, IDrivable> Factory;
    public static void Register(IDrivable d) { if (d != null && !All.Contains(d)) All.Add(d); }
    public static void Unregister(IDrivable d) { All.Remove(d); }
    public static IDrivable Nearest(Vector3 pos, float radius) {
        IDrivable best = null; float bestD = radius * radius;
        for (int i = 0; i < All.Count; i++) {
            var d = All[i];
            if (d == null || d.Root == null) continue;
            float dd = (d.Root.position - pos).sqrMagnitude;
            if (dd <= bestD) { bestD = dd; best = d; }
        }
        return best;
    }
}
