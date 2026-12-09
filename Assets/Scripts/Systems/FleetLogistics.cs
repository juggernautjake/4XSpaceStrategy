using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// FLEET LOGISTICS IN PLAY (2026-12-08 outline §6/§8)
//
// "Fleet Logistics technologies increase support fleet capacity." A FLEET (Fleets, the named bag of
// squadrons) has:
//   FLAGSHIPS — ships whose hull is a flagship hull (a designed Cruiser/Battleship/Dreadnought/Titan, or
//               the catalogue Cruiser, Carrier, Dreadnought), each leading
//               ShipDesignLibrary.SupportCapacity(design) support ships (base + Fleet Logistics +
//               command components).
//   SUPPORT   — every other armed ship in it.
// Within capacity a fleet fights at full strength. Past it, every ship's attack falls to
// capacity / support (never below 60%) — the supply trains and staff simply aren't there. A Titan's
// Siege/Command role adds its fleet aura (+5%) to every ship in the fleet.
// Ships in no fleet are unaffected. Recomputed once a second; Unit.EffectiveAttack reads the factor.
// ============================================================================================
public static class FleetLogistics
{
    public struct Command { public int flagships, support, capacity; public float aura; public float factor; }

    static readonly Command[] fleets = new Command[Fleets.Count + 1];
    static readonly Dictionary<Unit, float> factor = new Dictionary<Unit, float>();
    static float computedAt = -10f;

    static bool IsFlagshipClass(UnitType t) => t == UnitType.Cruiser || t == UnitType.Carrier || t == UnitType.Dreadnought;

    static void Recompute()
    {
        if (Time.unscaledTime - computedAt < 1f) return;
        computedAt = Time.unscaledTime;
        factor.Clear();
        for (int f = 1; f <= Fleets.Count; f++)
        {
            var c = new Command { factor = 1f };
            var ships = Fleets.Ships(f);
            foreach (var u in ships)
            {
                if (u == null || u.IsDestroyed || u.BaseAttack <= 0) continue;
                var d = u.FromDesign ? ShipDesignLibrary.Find(u.designName) : null;
                bool flag = d != null ? d.Hull != null && d.Hull.flagship : IsFlagshipClass(u.type);
                if (flag)
                {
                    c.flagships++;
                    c.capacity += ShipDesignLibrary.SupportCapacity(d);
                    var r = d?.Role;
                    if (r != null && r.fleetAura > c.aura) c.aura = r.fleetAura;
                }
                else c.support++;
            }
            // A fleet with no flagship is a loose group, not an over-stretched command: no penalty.
            if (c.flagships > 0 && c.support > c.capacity) c.factor = Mathf.Max(0.6f, c.capacity / (float)Mathf.Max(1, c.support));
            c.factor *= 1f + c.aura;
            fleets[f] = c;
            if (Mathf.Abs(c.factor - 1f) > 0.001f)
                foreach (var u in ships) if (u != null) factor[u] = c.factor;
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
        string over = c.flagships > 0 && c.support > c.capacity
            ? $" <color=#FF8A7A>over capacity: attack {c.factor * 100f:0}%</color>"
            : (c.aura > 0f ? $" <color=#4DFF6E>command aura +{c.aura * 100f:0}%</color>" : "");
        return $"Command: {c.flagships} flagship(s) leading {c.support}/{c.capacity} support ships.{over} " +
               "<color=#9FB4C8>Fleet Logistics raises capacity.</color>";
    }
}
