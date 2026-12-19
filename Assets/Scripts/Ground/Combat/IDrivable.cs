using System;
using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// DRIVABLES — the contract between the soldier (G6 direct control) and anything a soldier can get into
// (2026-12-18, docs/ground-warfare-design.md §8 "Direct control: possess one unit ... a tank, mech or
// artillery spotter")
//
// Jacob: "we need fully drivable controlable mechs and tanks and flying vehicles and boats and underwater
// ships... We need turrets and different types of guns and grenades and medkits and ordinance"
//
// Vehicles (mechs, tanks, hover, flyers, boats, subs) are built by another agent against THIS interface;
// the static turrets on the map (Combat/GcStaticTurret) are simple IDrivables too. The soldier controller
// (GcPlayerController) presses E within reach of one (DrivableRegistry.Nearest), calls Enter, calls Drive
// every frame for the seat it holds, and calls Exit on E. Weapons route their damage into TakeDamage
// (GcWorld finds a drivable by its colliders or, failing that, by the bounds of Root's renderers).
//
// REPAIR: an engineer's repair tool calls TakeDamage with hit.kind == GcDamage.Repair and a POSITIVE
// hit.damage = health points to restore. A drivable that cannot be repaired may ignore it.
// EMP: hit.kind == GcDamage.Emp, hit.emp = seconds the vehicle should be stunned (engines and weapons off).
//
// VEHICLE DROP: the ordnance call-in asks DrivableRegistry.Factory(kind, worldPos) for a vehicle; the
// vehicle agent sets Factory. Kinds the loadout offers: GcCallIns.VehicleKinds ("tank", "mech", ...).
// ============================================================================================
public interface IDrivable
{
    string DisplayName { get; }
    Transform Root { get; }
    int Seats { get; }                              // 0 = driver; others gunner/passenger
    bool CanEnter(Vector3 fromPos);                 // within ~4 m of a hatch
    Transform SeatAnchor(int seat);
    void Enter(int seat, GameObject occupant);      // occupant = the soldier root, hidden while inside
    void Exit(int seat, out Vector3 exitPos);
    void Drive(in DriveInput input, float dt);      // called each frame by your controller for the seat the player holds
    Camera Cam(int seat);                           // may return null: then you keep your camera but follow Root
    float Health01 { get; }
    void TakeDamage(in CombatHit hit);              // your shared hit struct; put it in Combat/CombatHit.cs
}

public struct DriveInput { public Vector2 move; public float vertical; public Vector2 look; public bool fire1, fire2, boost, brake, special, exit; public int seat; }

/// Every drivable on the field. Vehicles Register when spawned and Unregister when destroyed.
public static class DrivableRegistry
{
    public static readonly List<IDrivable> All = new List<IDrivable>();

    /// Set by the vehicle agent: build a vehicle of `kind` ("tank", "mech", "hover", "flyer", "boat",
    /// "sub" ...) at a world position, register it and return it (null if the kind is unknown).
    public static Func<string, Vector3, IDrivable> Factory;

    public static void Register(IDrivable d) { if (d != null && !All.Contains(d)) All.Add(d); }
    public static void Unregister(IDrivable d) { if (d != null) All.Remove(d); }

    /// Drop destroyed (Unity-null) entries.
    public static void Prune()
    {
        for (int i = All.Count - 1; i >= 0; i--)
        {
            var d = All[i];
            if (d == null || (d is UnityEngine.Object o && o == null) || d.Root == null) All.RemoveAt(i);
        }
    }

    /// The nearest drivable whose Root is within `radius` of pos (and which says it can be entered from there).
    public static IDrivable Nearest(Vector3 pos, float radius)
    {
        IDrivable best = null;
        float bestD = radius * radius;
        for (int i = 0; i < All.Count; i++)
        {
            var d = All[i];
            if (d == null || (d is UnityEngine.Object o && o == null) || d.Root == null) continue;
            float dd = (d.Root.position - pos).sqrMagnitude;
            if (dd > bestD) continue;
            if (!d.CanEnter(pos)) continue;
            bestD = dd; best = d;
        }
        return best;
    }

    /// The drivable a transform belongs to (a collider's), or null.
    public static IDrivable Owning(Transform t)
    {
        if (t == null) return null;
        for (int i = 0; i < All.Count; i++)
        {
            var d = All[i];
            if (d != null && d.Root != null && (t == d.Root || t.IsChildOf(d.Root))) return d;
        }
        return null;
    }
}
