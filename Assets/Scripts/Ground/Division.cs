using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// DIVISIONS — the 4X unit of ground troops (2026-12-18, ground warfare stage G1)
//
// "I want you to start working on the ground warfare too. How would that work? ... How would it play
//  differently between invading forces and defending forces?" [Jacob, 2026-12-18, docs/ground-warfare-design.md]
//
// Design §9: "A DIVISION is the 4X unit that rides in a transport bay. It is a template of companies.
// Starter templates per race let G1–G4 work before the designers exist." So until the infantry-kit and
// vehicle designers (G5) exist, a division is one of three fixed TEMPLATES, tuned per race from the
// Species stats it already has (design §3.4 "Species on the ground"):
//
//   Militia Division    cheap, light, short on supply; 1 bay slot
//   Infantry Division   the line division; 2 bay slots
//   Armoured Division   tanks and walkers: hits hardest, burns supply fastest; 3 bay slots
//
//   durability   -> strength (Pyrothians, durability 10, are the heavy shock troops: x1.25)
//   adaptability -> how little a hostile climate or air hurts them (Sylvans, 9, barely notice)
//   Terrans      -> the best vehicle crews: Armoured attack +15%
//   Pyrothians   -> Infantry attack +15%, but slow to supply (x0.9 supply)
//   Aquarii      -> amphibious: no water penalty, +15% where a region is mostly water
//   Cryithn      -> burrowers: an attack ignores half of the defender's terrain bonus
//   Sylvans      -> forest fighters: +20% in forest / jungle / taiga regions
//
// A division is RAISED at an owned world (costs metal, energy and people), sits there as part of its
// garrison until it EMBARKS onto a ship with a Troop Bay (Unit.troops), and LANDS in an invasion
// (Invasion.cs). Strength is its hit points; it heals and resupplies while garrisoned at one of its
// owner's worlds. Saved through GroundWarDTO (GroundWarSave.cs): an older save has none.
// ============================================================================================

/// The starter templates. SERIALIZED as int (DivisionDTO.kind): append only.
public enum DivisionKind { Militia = 0, Infantry = 1, Armoured = 2 }

public class Division
{
    public int id;
    public string name;
    public DivisionKind kind;
    public int species;            // SpeciesDatabase index of the race that raised it
    public Faction owner;

    public float strength;         // current hit points (men and machines still fighting)
    public float maxStrength;
    public float attack, defence;  // per point of strength
    public float supply;           // days of fighting it can sustain once landed
    public int size;               // Troop Bay slots it takes

    // ---- where it is: exactly one of these is set ----
    /// Carried in this ship's Troop Bay (it is also in carrier.troops).
    public Unit carrier;
    /// On the ground at this world: its owner's own world (garrisoned) or an invaded one (holding `region`).
    public CelestialBody world;
    /// The region it holds on an invaded world (-1 = none / garrisoned at home).
    public int region = -1;
    /// Fighting in this battle right now (runtime; a battle saves its division ids).
    [System.NonSerialized] public GroundBattle battle;

    public float StrengthFraction => maxStrength > 0f ? Mathf.Clamp01(strength / maxStrength) : 0f;
    public Species Race => SpeciesDatabase.Get(species);
    public bool Carried => carrier != null;

    public string Describe()
        => $"{name} — {strength:0}/{maxStrength:0} str, atk {attack:0.#}, def {defence:0.#}, {size} slot{(size == 1 ? "" : "s")}";
}

/// The race-tuned starter templates and their prices.
public static class DivisionTemplates
{
    public struct Template
    {
        public DivisionKind kind;
        public string label;
        public float strength, attack, defence, supply;
        public int size;
        public int metal, energy, people;   // price to raise
    }

    // Base numbers (a Terran, durability 5). See GroundAutoResolve for what they are worth in a fight.
    static Template Base(DivisionKind k)
    {
        switch (k)
        {
            case DivisionKind.Militia:
                return new Template { kind = k, label = "Militia Division", strength = 40f, attack = 4f, defence = 6f, supply = 8f, size = 1, metal = 15, energy = 0, people = 3 };
            case DivisionKind.Armoured:
                return new Template { kind = k, label = "Armoured Division", strength = 150f, attack = 18f, defence = 14f, supply = 14f, size = 3, metal = 140, energy = 50, people = 4 };
            default:
                return new Template { kind = DivisionKind.Infantry, label = "Infantry Division", strength = 100f, attack = 10f, defence = 10f, supply = 20f, size = 2, metal = 50, energy = 15, people = 5 };
        }
    }

    /// The template as `speciesIndex` fields it.
    public static Template For(DivisionKind k, int speciesIndex)
    {
        var t = Base(k);
        var sp = SpeciesDatabase.Get(speciesIndex);
        if (sp == null) return t;
        t.strength *= 0.75f + sp.durability * 0.05f;   // durability 5 -> x1.0, 10 -> x1.25, 4 -> x0.95
        switch (speciesIndex)
        {
            case 0: if (k == DivisionKind.Armoured) t.attack *= 1.15f; break;            // Terrans: vehicle crews
            case 2: if (k == DivisionKind.Infantry) t.attack *= 1.15f; t.supply *= 0.9f; break;   // Pyrothians
        }
        t.strength = Mathf.Round(t.strength);
        t.label = $"{sp.name} {t.label}";
        return t;
    }

    public static readonly DivisionKind[] All = { DivisionKind.Militia, DivisionKind.Infantry, DivisionKind.Armoured };

    static readonly string[] Ordinals = { "th", "st", "nd", "rd", "th", "th", "th", "th", "th", "th" };
    public static string Ordinal(int n)
        => n + ((n % 100) >= 11 && (n % 100) <= 13 ? "th" : Ordinals[n % 10]);

    /// A fresh division of this template, owned by `owner`, numbered `serial` ("3rd Terran Infantry Division").
    public static Division Make(DivisionKind k, int speciesIndex, Faction owner, int id, int serial)
    {
        var t = For(k, speciesIndex);
        return new Division
        {
            id = id, kind = k, species = speciesIndex, owner = owner,
            name = $"{Ordinal(serial)} {t.label}",
            strength = t.strength, maxStrength = t.strength, attack = t.attack, defence = t.defence,
            supply = t.supply, size = t.size,
        };
    }

    // ---- race traits the fight reads (GroundAutoResolve) ----
    public static bool Amphibious(int speciesIndex) => SpeciesDatabase.Get(speciesIndex)?.aquatic ?? false;
    public static bool Burrowers(int speciesIndex) => speciesIndex == 3;
    public static bool ForestFighters(int speciesIndex) => speciesIndex == 4;

    /// How much of an environment penalty this race actually feels (adaptability 5 -> 1.0, 9 -> 0.68).
    public static float PenaltyScale(int speciesIndex)
    {
        var sp = SpeciesDatabase.Get(speciesIndex);
        return sp == null ? 1f : Mathf.Clamp(1.4f - sp.adaptability * 0.08f, 0.4f, 1.2f);
    }
}
