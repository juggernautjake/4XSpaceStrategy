using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// COMBAT SPACE — what the ground shooter fights IN: a battlefield heightfield, a station's decks, an
// asteroid's surface (2026-12-18, station takeover / docs/battle-theatres.md §3 and §4)
//
// Jacob: "I want it so that we can do little test battles and stuff in the different settings and
// contexts. I want to be able to have space battles and space station takeovers and underwater battles and
// land battles..."
//
// The ground shooter (GcWorld, GcAI, GcPlayer) was written for an open battlefield: a heightfield with
// structures on tiles. A station interior has floors, WALLS AND CEILINGS, doors that lock, rooms with failed
// gravity plating and sections open to vacuum. Rather than rewrite the shooter, a space is an ADAPTER:
//
//   * Every space still hands GcWorld a BattlefieldData (an interior bakes one: floor heights, walls as
//     structure tiles whose tops are the ceiling, props as low structures), so all the existing grids —
//     cover, blocking, the coarse A* — keep working unchanged.
//   * GcWorld.space (null = the plain battlefield, exactly as before) answers the few things a heightfield
//     cannot: traces that stop at ceilings and closed doors (OwnsTraces), gravity per place (low-g rooms,
//     asteroids), a ceiling / tether height, doors that close (Passable), room-aware paths (FindPath) and
//     formation slots that stay inside the anchor's room (Snap).
//
// The hooks in GcWorld / GcAI are one-liners marked "[ICombatSpace 2026-12-18]" so merges stay easy.
// BattlefieldSpace is the same interface over a plain BattlefieldData, for code (tests, tools) that wants
// to ask any space the same questions; GcWorld never needs it (null means battlefield).
// ============================================================================================
public interface ICombatSpace
{
    /// Display name for logs and HUDs ("Halcyon Station, deck 1", "battlefield").
    string SpaceName { get; }
    /// The baked heightfield the shooter's grids are built from.
    BattlefieldData Data { get; }
    /// Floor height (world y) under a world point.
    float HeightAt(Vector3 world);
    /// Ceiling (world y) over a world point, or +Infinity where open (a tether height on an asteroid).
    float CeilingY(Vector3 world);
    /// Gravity multiplier at a world point (1 = normal, ~0.2 = failed plating / asteroid).
    float GravityScale(Vector3 world);
    /// Vacuum (no air) at a world point: unsealed soldiers suffocate, fires go out.
    bool Vacuum(Vector3 world);
    /// Can a body stand / move here right now (walls, CLOSED doors)? Feet height is given for low props.
    bool Walkable(Vector3 world, float feetY, float stepUp);
    /// When true, GcWorld.TraceTerrain defers to Raycast (walls, floors, ceilings, closed doors).
    bool OwnsTraces { get; }
    /// The world geometry along a ray (no actors). Same contract as GcWorld.TraceTerrain.
    bool Raycast(Vector3 from, Vector3 dir, float maxDist, out float dist, out Vector3 normal, out GcSurface surf);
    /// A path of world waypoints (goal last). False = no special knowledge: the caller uses its own A*.
    bool FindPath(Vector3 from, Vector3 to, List<Vector3> outPath);
    /// A formation slot `slot` kept reachable from `anchor` (same room, not in a wall).
    Vector3 Snap(Vector3 slot, Vector3 anchor);
}

/// The ICombatSpace view of a plain battlefield (what GcWorld does when its `space` is null).
public sealed class BattlefieldSpace : ICombatSpace
{
    readonly BattlefieldData d;
    readonly GcWorld w;
    public BattlefieldSpace(BattlefieldData data, GcWorld world = null) { d = data; w = world; }

    public string SpaceName => d != null && d.body != null ? d.body.name + " battlefield" : "battlefield";
    public BattlefieldData Data => d;
    public float HeightAt(Vector3 world) => d.origin.y + d.HeightAt(world.x - d.origin.x, world.z - d.origin.z);
    public float CeilingY(Vector3 world) => float.PositiveInfinity;
    public float GravityScale(Vector3 world) => 1f;
    public bool Vacuum(Vector3 world) => false;
    public bool Walkable(Vector3 world, float feetY, float stepUp) => w == null || w.Walkable(world, feetY, stepUp);
    public bool OwnsTraces => false;
    public bool Raycast(Vector3 from, Vector3 dir, float maxDist, out float dist, out Vector3 normal, out GcSurface surf)
    {
        if (w != null) return w.TraceTerrain(from, dir, maxDist, out dist, out normal, out surf);
        dist = maxDist; normal = Vector3.up; surf = GcSurface.None;
        return false;
    }
    public bool FindPath(Vector3 from, Vector3 to, List<Vector3> outPath) => false;
    public Vector3 Snap(Vector3 slot, Vector3 anchor) => slot;
}
