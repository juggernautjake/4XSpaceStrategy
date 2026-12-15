using UnityEngine;

// ============================================================================================
// RACE MILITARY (2026-12-15) — what each race's ships and crews are good and bad at
//
// Jacob: "It might make sense that some races would be better at certain things than others. Maybe a race
// has really good pilots, but their ships are not as durable ... maybe some have relatively cheap building
// costs and can produce more ships, but their pilots aren't as good ... there needs to be overall balance."
//
// RaceDoctrine says HOW a race fights (stance, targets, retreat). ShipSynergy says how its LAYOUTS reward
// it. This sheet says what its ships and crews ARE: a handful of multipliers, every race with real
// strengths paid for by real weaknesses, read from who the race is (Species attributes and descriptions):
//
//   TERRANS     "Ace Crews"        IQ 9, fragile bodies: the best-trained pilots and gunners (tight fire
//                                  cones, hard to hit, veterans faster), in lighter hulls that cost a little more.
//   AQUARII     "The Shoal"        fertility 9, frail: cheap ships built fast, so MORE of them, and quick —
//                                  but thin hulls, lighter guns and sloppier gunnery.
//   PYROTHIANS  "Living Anvils"    durability 10, sluggish: the toughest hulls and plate in the galaxy, but
//                                  clumsy gunners, easy to hit, slow, and costly and slow to forge.
//   CRYITHN     "Ancient Gunners"  longevity 10, barely reproduce: centuries-old marksmen who hit hard and
//                                  rarely miss and become veterans quickly — in fewer, dearer, slow-built ships.
//   SYLVANS     "Grown Fleets"     adaptability 9, delicate: grown ships with the strongest shields, slow to
//                                  mature, and weak in the punch.
//
// TUNING NOTE (2026-12-15 sims): hit rates already run 60-70%, so a tighter fire cone buys little, while ship
// COST counts twice (more hulls, each fighting longer) — the first sheet's dear Cryithn lost all 8 of their
// round-robin fights and the cheap, heavily-shielded Sylvans won all 8. Cost moves are kept small now.
// FIREPOWER is the strongest lever of all: +20% made the same Cryithn win all 8 by ~50% (second pass).
// GUNNERY counts most for races whose guns are unguided slug-throwers (the Cryithn's railgun lines hit ~79% at
// a x0.75 cone and still won all 8 at +8% firepower, third pass); beams and missiles ignore the cone.
// FINAL (passes 4-6): a single fight swings ~+-25 strength points, so the sheet is tuned to the average of the
// last passes with exact equal budgets (fractional hulls): every race within ~+-80 over its 8 fights. Play-test next.
//
// BALANCE RULE: at EQUAL SPENDING a race's fleet should be as strong as anyone's. A Lanchester estimate
// (fleet strength ~ hits landed x damage x toughness / cost^2) prices each sheet near 1; the agent battle
// sims (AgentScripts/RaceSim.cs, equal-budget round robins) are what tuned it — see TEST-PLAN.
//
// WHERE IT APPLIES (one place each, every ship of the race, the player's own included):
//   hull        Unit.EffectiveHealth         armour   Unit.Armor             shields  Shields.MaxFor
//   firepower   CombatManager.ResolveHit     gunnery  CombatManager.FireOne (the shooter's fire cone)
//   evasion     CombatManager.FireOne (the cone fired AT this race's ships; guided rounds and beams don't care)
//   speed       Unit.Speed (travel)          veterancy Unit.AddExperience
//   cost        SpeciesCosts.For (CostKind.Ship) for the player; RivalFleets' garrison size for a rival
//   build time  UnitManager's ship orders for the player; RivalFleets' build clock for a rival
// Nothing is saved: it is derived from the owner's race every time. A faction with no race (pirates, monsters)
// reads Neutral (all 1).
// ============================================================================================
public sealed class RaceMilitary
{
    public string title, motto;
    public float hull = 1f, armour = 1f, shields = 1f, firepower = 1f;
    /// Multiplies the fire cone of this race's guns (below 1 = better gunners).
    public float gunnery = 1f;
    /// Multiplies the fire cone of guns aimed AT this race's ships (above 1 = harder to hit: better pilots).
    public float evasion = 1f;
    public float speed = 1f, veterancy = 1f, cost = 1f, buildTime = 1f;

    public static readonly RaceMilitary Neutral = new RaceMilitary { title = "", motto = "" };

    /// Agent tests only (A/B): false makes every race read Neutral. Nothing in the game clears it.
    public static bool Enabled = true;

    static RaceMilitary[] all;

    public static RaceMilitary ForSpecies(int species)
    {
        if (!Enabled) return Neutral;
        if (all == null) Build();
        return species >= 0 && species < all.Length ? all[species] : Neutral;
    }

    /// The sheet of a faction's race: the player's chosen species, a rival's profile, else Neutral.
    public static RaceMilitary Of(Faction f)
    {
        if (f == null) return Neutral;
        return ForSpecies(ShipComponents.SpeciesIndexOf(f));
    }

    public static RaceMilitary Of(Unit u) => u != null ? Of(u.owner) : Neutral;

    /// The player's own sheet (prices and build times quoted in the shipyard).
    public static RaceMilitary Player => ForSpecies(SpeciesManager.CurrentIndex);

    // ============================================================================================
    // READOUT
    // ============================================================================================

    /// "+30% hull, +25% armour · -20% gunnery, easier to hit, -15% speed, +15% cost" for the codex.
    public string Line()
    {
        var sb = new System.Text.StringBuilder();
        void P(string what, float m, bool lowerIsBetter = false)
        {
            if (Mathf.Abs(m - 1f) < 0.005f) return;
            bool good = lowerIsBetter ? m < 1f : m > 1f;
            float pct = (m - 1f) * 100f;
            if (sb.Length > 0) sb.Append(", ");
            sb.Append(good ? "<color=#7DFF9A>" : "<color=#FF9C7D>").Append(pct > 0 ? "+" : "").Append(pct.ToString("0")).Append("% ").Append(what).Append("</color>");
        }
        P("hull", hull); P("armour", armour); P("shields", shields); P("firepower", firepower);
        // Gunnery and evasion are cone multipliers; shown as the skill they stand for.
        if (Mathf.Abs(gunnery - 1f) > 0.005f) { if (sb.Length > 0) sb.Append(", "); sb.Append(gunnery < 1f ? "<color=#7DFF9A>sharp gunners" : "<color=#FF9C7D>poor gunners").Append($" (fire cone x{gunnery:0.##})</color>"); }
        if (Mathf.Abs(evasion - 1f) > 0.005f) { if (sb.Length > 0) sb.Append(", "); sb.Append(evasion > 1f ? "<color=#7DFF9A>hard to hit" : "<color=#FF9C7D>easy to hit").Append($" (enemy cone x{evasion:0.##})</color>"); }
        P("speed", speed); P("veterancy", veterancy);
        P("ship cost", cost, true); P("build time", buildTime, true);
        return sb.ToString();
    }

    // ============================================================================================
    // THE FIVE
    // ============================================================================================
    static void Build()
    {
        all = new RaceMilitary[5];
        all[TechContentSpecies.Terrans] = new RaceMilitary
        {
            title = "Ace Crews", motto = "the best-trained pilots and gunners, in lighter, pricier hulls",
            hull = 0.88f, armour = 0.9f, gunnery = 0.8f, evasion = 1.15f, veterancy = 1.25f, cost = 1.1f,
        };
        all[TechContentSpecies.Aquarii] = new RaceMilitary
        {
            title = "The Shoal", motto = "cheap ships, built fast and in numbers, thin-skinned and loosely aimed",
            hull = 0.85f, armour = 0.85f, firepower = 0.92f, gunnery = 1.15f, speed = 1.15f, cost = 0.78f, buildTime = 0.75f,
        };
        all[TechContentSpecies.Pyrothians] = new RaceMilitary
        {
            title = "Living Anvils", motto = "the toughest hulls in the galaxy, clumsy gunners, slow and costly to forge",
            hull = 1.3f, armour = 1.25f, gunnery = 1.1f, evasion = 0.85f, speed = 0.85f, cost = 1.1f, buildTime = 1.2f,
        };
        all[TechContentSpecies.Cryithn] = new RaceMilitary
        {
            title = "Ancient Gunners", motto = "centuries-old marksmen who hit hard, in fewer, dearer, slow-built ships",
            hull = 0.95f, firepower = 1.05f, gunnery = 0.88f, speed = 0.9f, veterancy = 1.5f, cost = 1.15f, buildTime = 1.3f,
        };
        all[TechContentSpecies.Sylvans] = new RaceMilitary
        {
            title = "Grown Fleets", motto = "grown ships with the strongest shields, slow to mature and light on punch",
            shields = 1.15f, firepower = 0.85f, gunnery = 1.05f, speed = 0.9f, buildTime = 1.15f,
        };
    }
}
