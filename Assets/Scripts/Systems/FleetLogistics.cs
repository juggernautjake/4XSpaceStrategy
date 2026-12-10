using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// FLEET LOGISTICS IN PLAY (2026-12-08 outline §6/§8; rule reworked 2026-12-09)
//
// "Fleet Logistics technologies increase support fleet capacity." A FLEET (Fleets, the named bag of
// squadrons) is COMMANDED by its largest flagship hull (a designed Cruiser/Battleship/Dreadnought/Titan,
// or the catalogue Cruiser, Carrier, Dreadnought). Every other armed ship is SUPPORT.
//   - Capacity: a fleet with no flagship is a loose group that can coordinate DesignBalance.
//     looseGroupCapacity (5) ships. A commander raises that to ShipDesignLibrary.SupportCapacity(design)
//     (6 + 2 per Fleet Logistics tech + command components). So adding a flagship always HELPS (the old
//     rule penalised only fleets that had one: eight destroyers fought at 100%, add a cruiser and all
//     nine fell to 60%).
//   - Past capacity, every ship's attack falls to capacity / support (never below 60%).
//   - A second flagship hull in the same fleet serves as SUPPORT if its hull may (Fleet Logistics II lets
//     Cruisers, III Battleships — ShipDesignLibrary.CanSupport). If not, it is a redundant commander with
//     no place in the chain and fights at 75%.
//   - A Titan's Siege/Command role adds its fleet aura (+5%) to every ship in the fleet, and so does the
//     commander's Fleet Coordination Net (+5% per tile: its tracking, ShipDesignStats.fleetTracking).
// Ships in no fleet are unaffected. Recomputed once a second; Unit.EffectiveAttack reads the factor.
// Flagship status and command components come from the design the ship was BUILT to (Unit.BuiltDesign).
// ============================================================================================
public static class FleetLogistics
{
    public struct Command { public int flagships, support, capacity, redundant; public float aura; public float factor; public string commander; }

    const float RedundantFactor = 0.75f;

    static readonly Command[] fleets = new Command[Fleets.Count + 1];
    static readonly Dictionary<Unit, float> factor = new Dictionary<Unit, float>();
    static float computedAt = -10f;

    /// The design hull a catalogue flagship class stands for (for size and the escort rule).
    static string CatalogueHull(UnitType t)
    {
        switch (t)
        {
            case UnitType.Cruiser: return "Cruiser";
            case UnitType.Carrier: return "Battleship";
            case UnitType.Dreadnought: return "Dreadnought";
            default: return null;
        }
    }

    /// The flagship hull this ship has, or null if it is not a flagship.
    static HullBalance FlagshipHull(Unit u, out ShipDesign d)
    {
        d = u.FromDesign ? u.BuiltDesign : null;
        var h = d != null ? d.Hull : DesignBalance.Hull(CatalogueHull(u.type) ?? "");
        if (d == null && u.FromDesign) h = null;   // a designed ship whose layout can't be read: treat as support
        return h != null && h.flagship ? h : null;
    }

    static void Recompute()
    {
        if (Time.unscaledTime - computedAt < 1f) return;
        computedAt = Time.unscaledTime;
        factor.Clear();
        var bal = DesignBalance.Current;
        for (int f = 1; f <= Fleets.Count; f++)
        {
            var c = new Command { factor = 1f };
            var ships = Fleets.Ships(f);
            // 1. The commander: the biggest flagship hull in the fleet.
            Unit lead = null; ShipDesign leadDesign = null; HullBalance leadHull = null;
            foreach (var u in ships)
            {
                if (u == null || u.IsDestroyed || u.BaseAttack <= 0) continue;
                var h = FlagshipHull(u, out var d);
                if (h != null && (leadHull == null || h.size > leadHull.size)) { lead = u; leadDesign = d; leadHull = h; }
            }
            c.capacity = lead != null ? ShipDesignLibrary.SupportCapacity(leadDesign) : bal.looseGroupCapacity;
            if (lead != null)
            {
                c.flagships = 1;
                c.commander = lead.name;
                var r = leadDesign?.Role;
                if (r != null) c.aura = r.fleetAura;
                // Fleet Coordination Net (EN_FLEET2's command_net, tracking +0.05): the commander's non-weapon
                // command blocks add their tracking to the fleet aura (2026-12-10; it was summed by nothing).
                var leadStats = lead.BuiltStats;
                if (leadStats != null) c.aura += leadStats.fleetTracking;
                // Spare control capacity on the commander (2026-12-10): +1% per unused point, at most +5%.
                c.aura += ShipPerformance.CommandAura(lead);
            }
            // 2. Everyone else: support, or a flagship that can't serve as one yet.
            var redundant = new List<Unit>();
            foreach (var u in ships)
            {
                if (u == null || u.IsDestroyed || u.BaseAttack <= 0 || u == lead) continue;
                var h = FlagshipHull(u, out _);
                if (h != null)
                {
                    c.flagships++;
                    if (!ShipDesignLibrary.CanSupport(h)) { c.redundant++; redundant.Add(u); continue; }
                }
                c.support++;
            }
            if (c.support > c.capacity) c.factor = Mathf.Max(0.6f, c.capacity / (float)Mathf.Max(1, c.support));
            c.factor *= 1f + c.aura;
            fleets[f] = c;
            if (Mathf.Abs(c.factor - 1f) > 0.001f)
                foreach (var u in ships) if (u != null) factor[u] = c.factor;
            foreach (var u in redundant) factor[u] = Mathf.Min(c.factor, RedundantFactor);
        }
    }

    public static float AttackFactor(Unit u)
    {
        if (u == null) return 1f;
        Recompute();
        return factor.TryGetValue(u, out float f) ? f : 1f;
    }

    public static Command Of(int fleet)
    {
        Recompute();
        return fleet >= 1 && fleet <= Fleets.Count ? fleets[fleet] : new Command { factor = 1f };
    }

    public static string Readout(int fleet)
    {
        var c = Of(fleet);
        if (c.flagships == 0 && c.support == 0) return "Command: no warships.";
        string lead = c.commander != null ? $"{c.commander} commands" : "No flagship: a loose group coordinates";
        string over = c.support > c.capacity
            ? $" <color=#FF8A7A>over capacity: attack {c.factor * 100f:0}%</color>"
            : (c.aura > 0f ? $" <color=#4DFF6E>command aura +{c.aura * 100f:0}%</color>" : "");
        string extra = c.redundant > 0
            ? $" <color=#FF8A7A>{c.redundant} more flagship(s) can't serve as escorts yet (Fleet Logistics II/III): attack 75%.</color>"
            : "";
        return $"Command: {lead} {c.support}/{c.capacity} support ships.{over}{extra} " +
               "<color=#9FB4C8>A flagship and Fleet Logistics raise capacity.</color>";
    }
}
