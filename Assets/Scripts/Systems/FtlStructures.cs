using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// FTL STRUCTURES — the read API the FTL travel rules use (2026-12-10)
//
// Wormhole Gates and Fling Beacons are orbital structures (UnitType.WormholeGate / FlingBeacon) built by
// construction ships at a placed site (OrbitalStructures). A COMPLETED structure is a live Unit of that type,
// not destroyed and not being towed; sites under construction never count.
//
// SYSTEM IDENTITY. This codebase has no system id field: a system is its StarSystemData object (saves use
// its index in Galaxy.systems). The native overloads take the StarSystemData; the `string systemId`
// overloads take the system's NAME (StarSystemData.name — SystemId(sys) / FindSystem(id) convert).
// FACTION = Faction.id (int; 0 = the player), the same id units and stations are owned by (Unit.owner.id).
// A structure's system: its placement's system (OrbitalStructures), else the system whose detection circle
// holds it (ShipRoster.SystemOf).
//
// Every call walks the unit list once; nothing allocates except FindSystem's name lookup (no allocation
// either — a linear scan).
// ============================================================================================
public static class FtlStructures
{
    // ---- Identity helpers --------------------------------------------------------------------------

    /// The string id the string overloads take: the system's name.
    public static string SystemId(StarSystemData sys) => sys != null ? sys.name : null;

    /// The system with this id (name), or null.
    public static StarSystemData FindSystem(string systemId)
    {
        var g = SystemContext.Galaxy;
        if (g == null || string.IsNullOrEmpty(systemId)) return null;
        for (int i = 0; i < g.systems.Count; i++)
            if (g.systems[i] != null && g.systems[i].name == systemId) return g.systems[i];
        return null;
    }

    /// The system a structure stands in.
    public static StarSystemData SystemOf(Unit u)
    {
        var p = OrbitalStructures.PlacementOf(u);
        if (p != null && p.system != null) return p.system;
        return ShipRoster.SystemOf(u);
    }

    /// A completed, working structure of this type owned by this faction?
    static bool Counts(Unit u, UnitType type, int faction)
        => u != null && u.type == type && !u.IsDestroyed && u.owner != null && u.owner.id == faction
           && u.status != UnitStatus.Traveling;

    static int CountIn(StarSystemData sys, int faction, UnitType type)
    {
        var um = UnitManager.Instance;
        if (um == null || sys == null) return 0;
        int n = 0;
        var list = um.Units;
        for (int i = 0; i < list.Count; i++)
            if (Counts(list[i], type, faction) && SystemOf(list[i]) == sys) n++;
        return n;
    }

    /// Position of the structure nearest `near` (or the first one, when near is null), Vector3.zero if none.
    static Vector3 PositionIn(StarSystemData sys, int faction, UnitType type, Vector3? near)
    {
        var um = UnitManager.Instance;
        if (um == null || sys == null) return Vector3.zero;
        Vector3 best = Vector3.zero;
        float bestD = float.MaxValue;
        bool found = false;
        var list = um.Units;
        for (int i = 0; i < list.Count; i++)
        {
            var u = list[i];
            if (!Counts(u, type, faction) || SystemOf(u) != sys) continue;
            Vector3 p = um.UnitPos(u);
            if (!near.HasValue) return p;
            float d = (p - near.Value).sqrMagnitude;
            if (!found || d < bestD) { best = p; bestD = d; found = true; }
        }
        return best;
    }

    // ---- Wormhole Gates ------------------------------------------------------------------------------

    /// Completed Wormhole Gates owned by `faction` in that system.
    public static int GatesIn(StarSystemData sys, int faction) => CountIn(sys, faction, UnitType.WormholeGate);
    public static int GatesIn(string systemId, int faction) => GatesIn(FindSystem(systemId), faction);

    public static bool HasGate(StarSystemData sys, int faction) => GatesIn(sys, faction) > 0;
    public static bool HasGate(string systemId, int faction) => HasGate(FindSystem(systemId), faction);

    /// The first gate's world position (Vector3.zero if none).
    public static Vector3 GatePosition(StarSystemData sys, int faction) => PositionIn(sys, faction, UnitType.WormholeGate, null);
    public static Vector3 GatePosition(string systemId, int faction) => GatePosition(FindSystem(systemId), faction);
    /// The gate nearest a point (a fleet's position) — Vector3.zero if none.
    public static Vector3 GatePosition(StarSystemData sys, int faction, Vector3 near) => PositionIn(sys, faction, UnitType.WormholeGate, near);

    /// Every completed gate of a faction: (system id = name, world position).
    public static void ForEachGate(int faction, System.Action<string, Vector3> visit)
    {
        var um = UnitManager.Instance;
        if (um == null || visit == null) return;
        var list = um.Units;
        for (int i = 0; i < list.Count; i++)
        {
            var u = list[i];
            if (!Counts(u, UnitType.WormholeGate, faction)) continue;
            var sys = SystemOf(u);
            if (sys != null) visit(SystemId(sys), um.UnitPos(u));
        }
    }

    /// Every completed gate of a faction: (system, world position). Named apart from ForEachGate so a
    /// lambda with untyped parameters is never ambiguous between the two.
    public static void ForEachGateSystem(int faction, System.Action<StarSystemData, Vector3> visit)
        => ForEach(faction, UnitType.WormholeGate, visit);

    // ---- Fling Beacons -------------------------------------------------------------------------------

    public static int BeaconsIn(StarSystemData sys, int faction) => CountIn(sys, faction, UnitType.FlingBeacon);
    public static int BeaconsIn(string systemId, int faction) => BeaconsIn(FindSystem(systemId), faction);

    public static bool HasBeacon(StarSystemData sys, int faction) => BeaconsIn(sys, faction) > 0;
    public static bool HasBeacon(string systemId, int faction) => HasBeacon(FindSystem(systemId), faction);

    public static Vector3 BeaconPosition(StarSystemData sys, int faction) => PositionIn(sys, faction, UnitType.FlingBeacon, null);
    public static Vector3 BeaconPosition(string systemId, int faction) => BeaconPosition(FindSystem(systemId), faction);
    public static Vector3 BeaconPosition(StarSystemData sys, int faction, Vector3 near) => PositionIn(sys, faction, UnitType.FlingBeacon, near);

    public static void ForEachBeaconSystem(int faction, System.Action<StarSystemData, Vector3> visit)
        => ForEach(faction, UnitType.FlingBeacon, visit);

    /// Energy a beacon charges to fling `ships` ships `distance` world units: a base charge plus a per-ship
    /// share that grows with distance — the further the throw, the dearer. A suggestion for the FTL rules
    /// (nothing here spends it): 20 per ship + 0.02 per ship per world unit, ~80 per ship to a neighbouring
    /// star (~2,500 apart).
    public const float FlingBaseEnergyPerShip = 20f, FlingEnergyPerShipPerUnit = 0.02f;
    public static int FlingEnergyCost(float distance, int ships)
        => Mathf.CeilToInt(Mathf.Max(1, ships) * (FlingBaseEnergyPerShip + FlingEnergyPerShipPerUnit * Mathf.Max(0f, distance)));

    static void ForEach(int faction, UnitType type, System.Action<StarSystemData, Vector3> visit)
    {
        var um = UnitManager.Instance;
        if (um == null || visit == null) return;
        var list = um.Units;
        for (int i = 0; i < list.Count; i++)
        {
            var u = list[i];
            if (!Counts(u, type, faction)) continue;
            var sys = SystemOf(u);
            if (sys != null) visit(sys, um.UnitPos(u));
        }
    }
}
