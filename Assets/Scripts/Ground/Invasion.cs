using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// TROOP BAYS, RAISING, EMBARKING AND THE INVADE ORDER (2026-12-18, ground warfare stage G1)
//
// "Troop transports are a ship role. Cargo and Construction hulls get a Troop Bay component, which holds
//  formations by size. Bigger hulls carry more. ... Orbit first. A fleet with transports arrives at an
//  enemy world. Landing needs orbital control: no armed enemy ships or stations in orbit." [design §2.1]
//
// TROOP CAPACITY (bay slots) of a ship:
//   a designed ship: its Troop Bays (ComponentDef.troops, 2 slots a tile; ShipDesignStats.troops) —
//                    the designer only lets them onto Cargo and Construction hulls (ShipComponents.AllowedOn);
//   a catalogue Transport: 4 slots (so invasions can be tested before anyone designs a troop ship);
//   anything else: none.
//   Divisions take 1 (Militia), 2 (Infantry) or 3 (Armoured) slots.
//
// RAISING: at one of your settled worlds, for metal + energy (CostKind.Ship, paid through PlayerEconomy)
//   and people taken off the world's population (it must keep at least MinPeopleLeft). The division
//   stands at the world as part of its defence until it embarks. Rivals don't raise divisions in G1:
//   their worlds' garrisons scale with population and AIDifficulty instead (Garrison.cs).
// EMBARK: a division at a world boards a ship of its owner's docked there with free slots.
//   DISEMBARK: back onto one of the owner's worlds the ship is docked at.
//
// ORBITAL CONTROL (the only thing that can stop a landing in G1; planetary shields come in G2): no
//   unit hostile to the invader (CombatManager.AreHostile's rule, applied to factions) that is armed
//   (EffectiveAttack > 0) and alive, docked at the world (Unit.location) or in open space within
//   OrbitRadius of it — the same "who is near" CombatManager's locality grouping works from.
//
// INVADE: the invader's loaded ships docked at the world land everything they carry, plus any of its
//   divisions already holding ground on that world, in ONE region. One battle per world at a time.
//   The region: the one the player picks from the list (FleetMovementController's right-click menu), or by
//   default the defender-held region nearest the capital (the capital itself if it is still the defender's).
// ============================================================================================

public static class Invasion
{
    public const float CatalogueTransportSlots = 4f;
    public const int MinPeopleLeft = 5;
    /// Open-space hostiles this close to a world (world units) contest its orbit.
    public const float OrbitRadius = 15f;

    // ---- capacity ----

    public static int Capacity(Unit u)
    {
        if (u == null || u.IsDestroyed || u.Info == null || u.Info.isStation) return 0;
        if (u.FromDesign)
        {
            var s = u.BuiltStats;
            return s != null ? Mathf.FloorToInt(s.troops + 0.001f) : 0;
        }
        return u.type == UnitType.Transport ? Mathf.RoundToInt(CatalogueTransportSlots) : 0;
    }

    public static int Used(Unit u)
    {
        int n = 0;
        if (u?.troops != null) foreach (var d in u.troops) if (d != null) n += d.size;
        return n;
    }

    public static int Free(Unit u) => Mathf.Max(0, Capacity(u) - Used(u));

    // ---- who fights whom ----

    /// The rule CombatManager.AreHostile uses for ships, for two factions. A null faction (an unclaimed
    /// world) is not at war with anyone: there is nothing on it to invade.
    public static bool AtWar(Faction a, Faction b)
    {
        if (a == null || b == null || a == b) return false;
        bool aPlayerSide = a.relation == FactionRelation.Player || a.relation == FactionRelation.Ally;
        bool bPlayerSide = b.relation == FactionRelation.Player || b.relation == FactionRelation.Ally;
        return (aPlayerSide && b.relation == FactionRelation.Enemy) || (a.relation == FactionRelation.Enemy && bPlayerSide);
    }

    static bool HostileTo(Unit v, Faction invader)
    {
        if (v == null || v.owner == invader) return false;
        if (v.owner == null) return true;   // ancient hulls hate everyone
        return AtWar(v.owner, invader);
    }

    /// Does `invader` hold the orbit of `b`? `why` names the first armed hostile in the way.
    public static bool HasOrbitalControl(CelestialBody b, Faction invader, out string why)
    {
        why = null;
        var um = UnitManager.Instance;
        if (b == null || um == null) return false;
        Vector3 at = um.WorldPos(b);
        foreach (var v in um.Units)
        {
            if (v == null || v.IsDestroyed || v.EffectiveAttack <= 0 || !HostileTo(v, invader)) continue;
            bool near = v.location == b;
            if (!near && v.location == null)
            {
                Vector3 p = CombatManager.PosOf(v);
                near = (p - at).sqrMagnitude <= OrbitRadius * OrbitRadius;
            }
            if (near) { why = $"{v.name} ({FactionManager.OwnerName(v.owner)}) still holds the orbit"; return false; }
        }
        return true;
    }

    // ---- raising and boarding ----

    public static bool CanRaise(CelestialBody b, DivisionKind k, out string why) => CanRaise(b, k, true, out why);

    public static bool CanRaise(CelestialBody b, DivisionKind k, bool checkCost, out string why)
    {
        why = null;
        if (b == null || b.owner == null || !b.settled) { why = "not a settled world"; return false; }
        if (GroundWar.BattleAt(b)) { why = "a battle is being fought here"; return false; }
        var t = DivisionTemplates.For(k, Garrison.SpeciesIndexOf(b.owner));
        if (b.population - t.people < MinPeopleLeft) { why = $"needs {t.people} people and {MinPeopleLeft} left behind"; return false; }
        if (checkCost && b.owner == FactionManager.Player && !GameMode.DevMode && !PlayerEconomy.CanAfford(t.metal, t.energy, CostKind.Ship))
        { why = $"needs {t.metal} metal, {t.energy} energy"; return false; }
        return true;
    }

    /// Raise a division at `b` for its owner. `free` skips the price (Dev / tests). Null on failure.
    public static Division Raise(CelestialBody b, DivisionKind k, bool free, out string why)
    {
        if (!CanRaise(b, k, !free, out why)) return null;
        var t = DivisionTemplates.For(k, Garrison.SpeciesIndexOf(b.owner));
        if (!free && b.owner == FactionManager.Player && !GameMode.DevMode && !PlayerEconomy.Spend(t.metal, t.energy, CostKind.Ship))
        { why = "can't afford it"; return null; }
        b.population -= t.people;
        var d = GroundWar.NewDivision(k, Garrison.SpeciesIndexOf(b.owner), b.owner);
        d.world = b; d.region = -1;
        return d;
    }

    public static bool Embark(Division d, Unit ship, out string why)
    {
        why = null;
        if (d == null || ship == null) { why = "nothing to embark"; return false; }
        if (d.battle != null) { why = "it is fighting"; return false; }
        if (d.owner != ship.owner) { why = "not the same owner"; return false; }
        if (d.carrier == ship) return true;
        if (d.carrier != null) { why = "already aboard another ship"; return false; }
        if (d.world == null || ship.location != d.world) { why = "the ship must be docked where the division is"; return false; }
        if (Free(ship) < d.size) { why = $"{ship.name} has {Free(ship)} free slots, the division needs {d.size}"; return false; }
        d.world = null; d.region = -1; d.carrier = ship;
        if (ship.troops == null) ship.troops = new List<Division>();
        ship.troops.Add(d);
        return true;
    }

    /// Put a carried division down on one of its owner's worlds the ship is docked at.
    public static bool Disembark(Division d, out string why)
    {
        why = null;
        var ship = d?.carrier;
        if (ship == null) { why = "not aboard a ship"; return false; }
        var b = ship.location;
        if (b == null || b.owner != d.owner) { why = "the ship isn't docked at one of your worlds"; return false; }
        ship.troops.Remove(d);
        d.carrier = null; d.world = b; d.region = -1;
        return true;
    }

    // ---- the order ----

    /// The ships in `group` docked at `b` that carry troops for `invader`.
    public static List<Unit> LoadedAt(IReadOnlyList<Unit> group, CelestialBody b)
    {
        var list = new List<Unit>();
        if (group == null) return list;
        foreach (var u in group)
            if (u != null && !u.IsDestroyed && u.location == b && u.troops != null && u.troops.Count > 0) list.Add(u);
        return list;
    }

    public static bool CanInvade(IReadOnlyList<Unit> group, CelestialBody b, out Faction invader, out string why)
    {
        invader = null; why = null;
        if (b == null || b.owner == null || !b.settled) { why = "nothing here to invade"; return false; }
        var loaded = LoadedAt(group, b);
        foreach (var u in loaded) { invader = u.owner; break; }
        if (invader == null)
            foreach (var d in GroundWar.DivisionsOn(b)) if (d.owner != b.owner) { invader = d.owner; break; }
        if (invader == null) { why = "no troops aboard ships docked here"; return false; }
        if (!AtWar(invader, b.owner)) { why = $"not at war with {FactionManager.OwnerName(b.owner)}"; return false; }
        if (GroundWar.BattleAt(b)) { why = "a ground battle is already being fought here"; return false; }
        if (loaded.Count > 0 && !HasOrbitalControl(b, invader, out why)) return false;
        return true;
    }

    /// The default target: the defender-held region nearest the capital (the capital if it still stands).
    public static int DefaultRegion(WorldGround g)
    {
        if (g == null || g.regions.Count == 0) return -1;
        var owner = g.body.owner;
        int best = -1; float bestD = float.MaxValue;
        for (int i = 0; i < g.regions.Count; i++)
        {
            var r = g.regions[i];
            if (r.holder != owner && !r.contested) continue;
            float d = GroundRegions.Distance(g.body, g.regions[0], r);
            if (d < bestD) { bestD = d; best = i; }
        }
        return best;
    }

    /// The regions worth offering in the Invade list: the capital, then the nearest defender-held ones.
    public static List<int> Targets(WorldGround g, int max)
    {
        var list = new List<int>();
        if (g == null) return list;
        var owner = g.body.owner;
        for (int i = 0; i < g.regions.Count; i++)
            if (g.regions[i].holder == owner || g.regions[i].contested) list.Add(i);
        var cap = g.regions[0];
        list.Sort((a, c) => GroundRegions.Distance(g.body, cap, g.regions[a]).CompareTo(GroundRegions.Distance(g.body, cap, g.regions[c])));
        if (list.Count > max) list.RemoveRange(max, list.Count - max);
        return list;
    }
}
