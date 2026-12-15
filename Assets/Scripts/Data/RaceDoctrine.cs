using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// RACE DOCTRINE (2026-12-14) — how each race makes war
//
// "Make the enemies' tactics vary by race: more or less stealthy, tactical, brash, aggressive,
// defensive … it should affect their ships' flight patterns and fighting styles, in tandem with the techs
// they have and how that shapes their play style and development."
//
// One doctrine per race, read from the race's own nature (Species descriptions + its civ techs):
//
//   TERRANS     "Combined Arms" — curious tool-makers, the tactical race. Hold at their weapons' best
//               range, FOCUS FIRE on the most dangerous hull, pull wounded ships out to repair (35%), and
//               only start wars they expect to win. Research leans sensors, point defence, shields and
//               fleet doctrine; balanced hulls.
//   AQUARII     "The Shoal" — fast-breeding and fluid. Many small hulls, ENCIRCLE the enemy and come in
//               from every side, spread fire to pick off the weakest, never retreat (there are always
//               more), raid often. Research leans missiles, swarms, hangars and thrusters.
//   PYROTHIANS  "The Forge-Host" — silicate-bodied and brash. CHARGE straight in to brawling range, go
//               for the biggest hull on the field, fight to 10%, raid whenever they can. Research leans
//               armour, plasma, torpedoes and drives. Big hulls.
//   CRYITHN     "The Long Watch" — ancient, patient, stealthy. Keep their distance and KITE at the edge of
//               their reach, open fire only when the enemy is committed (an AMBUSH once they have cloaks),
//               value each long life (withdraw at 50%), rarely raid. Research leans sensors, lasers,
//               railguns and cloaking. Few, heavy, long-ranged hulls.
//   SYLVANS     "The Rooted Grove" — patient and territorial. HOLD their ground at their own worlds, punish
//               whoever attacks them, regrow, almost never raid. Research leans shields, point defence,
//               carriers and their own living tech.
//
// The doctrine is a LEANING; the techs decide what it can actually do (Tactic): a Cryithn fleet without
// long-ranged guns cannot kite, so it waits in ambush instead; Pyrothian thrusters make the charge reach
// further; Aquarii hangars and broods grow the shoal; Terran sensors sharpen their focus fire.
//
// Flight style (Weave*) is cosmetic-plus: it changes the SHAPE of a ship's evasive flying per race but keeps
// radius × rate constant, so evasion — crossing speed — is the same for every race and the look is free.
// Nothing here is saved: a doctrine is derived from the faction's race (FactionAI.SpeciesOf) on demand.
// ============================================================================================
public enum RaceStance { Hold, Engage, Charge, Kite, Encircle, Ambush }

public enum TargetHabit { Threat, Biggest, Weakest, Nearest }

public class RaceDoctrine
{
    public int species;
    public string title, motto, summary;

    // ---- strategy ----
    public AIPersonality personality;
    public string[] roles;               // preferred ship roles, first most likely
    public string[] techLean;            // tech id prefixes this race favours (research score x TechLeanMult)
    public float garrisonMult = 1f;      // how many warships it keeps per world, vs the default
    public int hullBias;                 // -1 many small hulls, 0 a fair mix, +1 the biggest it can build
    public float raidDrive;              // 0..1: how readily it sends war-bands at an enemy
    public bool raidsOnlyWhenStronger;   // the calculating races only pick fights they expect to win
    public float pursueRange;            // how far (world units) its ships will chase from where they were

    // ---- tactics ----
    public RaceStance stance;            // what it WANTS to do; Tactic() returns what its techs let it
    public float rangeFrac;              // preferred engagement range, as a share of its longest gun
    public float retreatAt;              // hull fraction at which a ship withdraws (0 = never)
    public TargetHabit habit;
    public float focus;                  // +: pile onto a target allies already shoot; -: spread out
    public float sensorMult = 1f;        // how far it notices a hostile, vs SquadronAI.SensorRange

    // ---- flight (look only; radius x rate stays 1, see above) ----
    public float weaveRadius = 1f, weaveRate = 1f;
    public float weaveA = 2f, weaveB = 3f;       // the Lissajous ratio: 1:1 a circle, 2:3 the default wander
    public float weaveVertical;                  // some races also bob (Aquarii swim, Sylvans sway)

    public const float TechLeanMult = 1.6f;

    static RaceDoctrine[] all;

    public static RaceDoctrine ForSpecies(int species)
    {
        if (all == null) Build();
        return species >= 0 && species < all.Length ? all[species] : null;
    }

    /// The doctrine of the race a faction is (null for the player and unprofiled factions).
    public static RaceDoctrine For(Faction f)
    {
        if (f == null || f.relation == FactionRelation.Player) return null;
        var p = FactionAI.ProfileFor(f);
        return p != null ? ForSpecies(p.speciesIndex) : null;
    }

    public static RaceDoctrine For(Unit u) => u != null ? For(u.owner) : null;

    /// The race whose FLIGHT STYLE a ship flies with: its owner's race, the player's own race included.
    public static RaceDoctrine FlightOf(Unit u)
    {
        if (u == null || u.owner == null) return null;
        if (u.owner.relation == FactionRelation.Player) return ForSpecies(SpeciesManager.CurrentIndex);
        return For(u.owner);
    }

    /// Does this race lean toward a tech? (Its own civ techs always count.)
    public bool Leans(string techId)
    {
        if (string.IsNullOrEmpty(techId) || techLean == null) return false;
        foreach (var p in techLean) if (techId.StartsWith(p)) return true;
        return false;
    }

    // ============================================================================================
    // WHAT ITS TECHS LET IT DO
    // ============================================================================================

    /// The stance a faction of this race actually fights with, given what it has researched.
    /// 2026-12-14 flight model: agent tests only (AgentScripts/FlightSim.Ambush) — every doctrine fights with
    /// this stance while set. Null in play; nothing in the game sets it.
    public static RaceStance? ForceStance;

    public RaceStance Tactic(Faction f)
    {
        if (ForceStance.HasValue) return ForceStance.Value;
        switch (stance)
        {
            case RaceStance.Kite:
                // Kiting needs reach: long guns or the sensors to use them. Without them, the patient race
                // waits for the enemy to come to it — an ambush, or with cloaks a true one.
                if (Has(f, "EN_RAILGUN") || Has(f, "PH_LASER3") || Has(f, "CR_ICELASER") || Has(f, "EN_GAUSS")) return RaceStance.Kite;
                return RaceStance.Ambush;
            case RaceStance.Encircle:
                // A shoal needs numbers; until it has hangars or broods it simply swarms straight in.
                return Has(f, "EN_HANGAR") || Has(f, "AQ_BROOD") || Has(f, "EN_SWARM") ? RaceStance.Encircle : RaceStance.Charge;
            default:
                return stance;
        }
    }

    /// Withdraw threshold after techs: plating the race trusts lets it stay in longer.
    public float RetreatAt(Faction f)
    {
        float r = retreatAt;
        if (r <= 0f) return 0f;
        if (Has(f, "PY_CARAPACE") || Has(f, "EN_ARMOR_HARD2")) r *= 0.6f;
        if (Has(f, "SY_BARK")) r *= 0.8f;
        return r;
    }

    /// How far it will chase, after techs: better drives reach further.
    public float PursueRange(Faction f)
    {
        float r = pursueRange;
        if (Has(f, "PH_THR_ION") || Has(f, "PH_THR_PLASMA")) r *= 1.3f;
        if (Has(f, "PH_THR_GRAV") || Has(f, "PH_THR_AM")) r *= 1.2f;
        return r;
    }

    /// Detection reach multiplier, after techs.
    public float SensorMult(Faction f)
    {
        float m = sensorMult;
        if (Has(f, "PH_SENS2") || Has(f, "AQ_SONAR") || Has(f, "CR_LENS")) m *= 1.2f;
        if (Has(f, "PH_SENS_ARRAY") || Has(f, "PH_DEEPARRAY")) m *= 1.15f;
        return m;
    }

    /// Focus-fire bias, after techs: good sensors let a disciplined fleet coordinate better.
    public float Focus(Faction f)
    {
        float k = focus;
        if (k > 0f && (Has(f, "PH_SENS2") || Has(f, "EN_FLEET"))) k *= 1.5f;
        return k;
    }

    /// Hold fire until the target is this close (as a share of reach), unless fired upon. 0 = never hold.
    public float AmbushFrac(Faction f)
    {
        if (Tactic(f) != RaceStance.Ambush) return 0f;
        return Has(f, "HID_STEALTH") ? 0.45f : 0.7f;   // a cloaked fleet lets them come much closer
    }

    /// Garrison size multiplier, after techs.
    public float GarrisonMult(Faction f)
    {
        float m = garrisonMult;
        if (Has(f, "AQ_BROOD")) m += 0.25f;
        if (Has(f, "AQ_LEVIATHAN")) m += 0.25f;
        return m;
    }

    static bool Has(Faction f, string id) => FactionResearch.Has(f, id);

    /// A line for the UI: "The Forge-Host — brash brawlers: charge in, fight to the last."
    public string Line(Faction f)
    {
        var t = Tactic(f);
        string how = t == stance ? "" : t == RaceStance.Ambush ? " (lying in ambush until it has long guns)"
                                    : t == RaceStance.Charge ? " (swarming straight in until it has the numbers to encircle)" : "";
        return $"{title} — {motto}{how}";
    }

    // ============================================================================================
    // THE FIVE
    // ============================================================================================
    static void Build()
    {
        all = new RaceDoctrine[5];
        all[TechContentSpecies.Terrans] = new RaceDoctrine
        {
            species = TechContentSpecies.Terrans,
            title = "Combined Arms", motto = "disciplined and tactical: focus fire at their best range, pull the wounded out",
            summary = "Terran fleets fight by the book. They hold at the best range of their guns, concentrate every " +
                      "gun on the most dangerous ship, rotate damaged hulls home for repair, and only start wars " +
                      "they expect to win. Better sensors make their focus fire sharper.",
            personality = AIPersonality.Balanced,
            roles = new[] { "LineCombatant", "Assault", "Screen" },
            techLean = new[] { "PH_SENS", "PH_PD", "PH_SHIELD", "EN_FLEET", "EN_RAILGUN", "EN_HULL" },
            garrisonMult = 1f, raidDrive = 0.45f, raidsOnlyWhenStronger = true, pursueRange = 30f,
            stance = RaceStance.Engage, rangeFrac = 0.75f, retreatAt = 0.35f, habit = TargetHabit.Threat, focus = 0.8f,
            weaveRadius = 1f, weaveRate = 1f, weaveA = 2f, weaveB = 3f,
        };
        all[TechContentSpecies.Aquarii] = new RaceDoctrine
        {
            species = TechContentSpecies.Aquarii,
            title = "The Shoal", motto = "a swarm of small hulls: encircle, pick off the weak, never retreat",
            summary = "Aquarii war is a shoal of small ships. They pour in from every side to surround an enemy, " +
                      "spread their fire to finish the weakest first, never retreat, and raid often. Hangars and " +
                      "brood techs grow the shoal; until then they swarm straight in.",
            personality = AIPersonality.Kinetic,
            roles = new[] { "Saturation", "ScoutRaider", "Hunter" },
            techLean = new[] { "EN_MISSILE", "EN_SWARM", "EN_HANGAR", "EN_TORPEDO", "PH_THR", "AQ_" },
            garrisonMult = 1.5f, hullBias = -1, raidDrive = 0.7f, raidsOnlyWhenStronger = false, pursueRange = 45f,
            stance = RaceStance.Encircle, rangeFrac = 0.5f, retreatAt = 0f, habit = TargetHabit.Weakest, focus = -0.6f,
            sensorMult = 1.1f,
            // A shoal circles: wide, slow loops, with a swimmer's rise and fall.
            weaveRadius = 1.3f, weaveRate = 1f / 1.3f, weaveA = 1f, weaveB = 1f, weaveVertical = 0.25f,
        };
        all[TechContentSpecies.Pyrothians] = new RaceDoctrine
        {
            species = TechContentSpecies.Pyrothians,
            title = "The Forge-Host", motto = "brash brawlers: charge in, hit the biggest ship, fight to the last",
            summary = "Pyrothians fight up close and personal. Their fleets charge straight in to brawling range, go " +
                      "for the biggest ship on the field, and fight on to 10% hull. They raid whenever they can. " +
                      "Better drives let the charge reach further; thermal carapaces keep them in even longer.",
            personality = AIPersonality.Kinetic,
            roles = new[] { "Assault", "Firepower", "LineCombatant" },
            techLean = new[] { "EN_ARMOR", "PH_PLASMA", "EN_TORPEDO", "EN_WARHEAD", "PH_THR", "EN_HULL", "PY_" },
            garrisonMult = 1f, hullBias = 1, raidDrive = 0.9f, raidsOnlyWhenStronger = false, pursueRange = 55f,
            stance = RaceStance.Charge, rangeFrac = 0.35f, retreatAt = 0.1f, habit = TargetHabit.Biggest, focus = 0.3f,
            sensorMult = 0.9f,
            // A short, hard, jagged shudder: no graceful dodging, just violence.
            weaveRadius = 0.6f, weaveRate = 1f / 0.6f, weaveA = 3f, weaveB = 5f,
        };
        all[TechContentSpecies.Cryithn] = new RaceDoctrine
        {
            species = TechContentSpecies.Cryithn,
            title = "The Long Watch", motto = "patient and unseen: strike from the edge of reach, never waste a life",
            summary = "The Cryithn are patient and hard to find. With long-ranged guns they kite at the very edge " +
                      "of their reach; without them they lie in wait and open fire only when the enemy is " +
                      "committed (much closer once they have cloaks). Each long life is precious, so they " +
                      "withdraw at half hull, and they rarely start a fight they haven't already won.",
            personality = AIPersonality.Energy,
            roles = new[] { "Firepower", "Hunter", "LineCombatant" },
            techLean = new[] { "PH_SENS", "PH_LASER", "EN_RAILGUN", "EN_GAUSS", "HID_STEALTH", "PH_SHIELD", "CR_" },
            garrisonMult = 0.75f, hullBias = 1, raidDrive = 0.15f, raidsOnlyWhenStronger = true, pursueRange = 20f,
            stance = RaceStance.Kite, rangeFrac = 0.95f, retreatAt = 0.5f, habit = TargetHabit.Threat, focus = 0.6f,
            sensorMult = 1.25f,
            // A slow, wide figure-eight glide.
            weaveRadius = 1.2f, weaveRate = 1f / 1.2f, weaveA = 1f, weaveB = 2f,
        };
        all[TechContentSpecies.Sylvans] = new RaceDoctrine
        {
            species = TechContentSpecies.Sylvans,
            title = "The Rooted Grove", motto = "territorial and enduring: hold their ground, punish whoever attacks",
            summary = "Sylvans defend; they almost never attack. Their fleets hold their ground at their own worlds, " +
                      "turn on whoever is attacking them, and pull back to regrow at 30% hull. Push into a Sylvan " +
                      "system and you fight the whole grove. Grown hulls let them stay in longer.",
            personality = AIPersonality.Economic,
            roles = new[] { "Carrier", "Screen", "LineCombatant" },
            techLean = new[] { "PH_SHIELD", "PH_PD", "EN_PDC", "EN_HANGAR", "SO_", "SY_" },
            garrisonMult = 1.25f, raidDrive = 0.05f, raidsOnlyWhenStronger = true, pursueRange = 12f,
            stance = RaceStance.Hold, rangeFrac = 0.8f, retreatAt = 0.3f, habit = TargetHabit.Nearest, focus = 0.4f,
            // A small, slow sway, like branches in wind.
            weaveRadius = 0.8f, weaveRate = 1.25f, weaveA = 2f, weaveB = 3f, weaveVertical = 0.15f,
        };
    }
}
