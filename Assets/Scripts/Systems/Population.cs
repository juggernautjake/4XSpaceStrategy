using UnityEngine;

// ============================================================================================
// POPULATION
//
// ONE POPULATION UNIT = 100,000 PEOPLE. `CelestialBody.population` is in units, so a homeworld that
// starts at 10 is a city of a million. Everything here converts, scales or grows that number; nothing
// else should invent its own idea of what a "population" is.
//
// Growth is a BIRTH RATE, not a fill bar. It is the product of four things, any of which can stall it:
//   * the housing you've built  — nobody is born in a colony with nowhere to live
//   * satisfaction              — a miserable population stops having children (this is the big one)
//   * habitability              — a barely-livable world is a hard place to raise anyone
//   * crowding                  — growth tails off as a world approaches what it can hold
// Multiplied, not added, so a colony that is desperately unhappy does not grow because it happens to
// have a lot of farms. That's the intent behind "if satisfaction is low, birth rates are low".
//
// 2026-12-18b (docs/population.md): the numbers moved to PopulationRules; births also stop for a few days
// after a bombardment; DeclineRate gathers every way a world loses people (starvation, thirst, bombardment,
// a hostile world, overcrowding); NetPerDay adds migration (Migration.cs) for the growth arrow; OfCity
// shares a world's people across its cities by housing; Explain is the growth tooltip.
// ============================================================================================
public static class Population
{
    /// People represented by one unit of `CelestialBody.population`.
    public const int PerUnit = 100_000;

    // ---- Presentation ----
    /// "1.0 million", "12.4 million", "1.24 billion" — units are an implementation detail; the player
    /// should only ever see people.
    public static string Format(int units)
    {
        double people = (double)units * PerUnit;
        if (people >= 1_000_000_000d) return $"{people / 1_000_000_000d:0.##} billion";
        if (people >= 1_000_000d) return $"{people / 1_000_000d:0.#} million";
        if (people >= 1_000d) return $"{people / 1_000d:0.#} thousand";
        return people <= 0d ? "uninhabited" : $"{people:0}";
    }

    /// Compact form for tight rows: "1.0M", "1.24B".
    public static string Short(int units)
    {
        double people = (double)units * PerUnit;
        if (people >= 1_000_000_000d) return $"{people / 1_000_000_000d:0.##}B";
        if (people >= 1_000_000d) return $"{people / 1_000_000d:0.#}M";
        if (people >= 1_000d) return $"{people / 1_000d:0.#}K";
        return people <= 0d ? "0" : $"{people:0}";
    }

    /// Short() for a fractional number of units (workers, jobs, a day's growth): "30K", "1.2M".
    public static string ShortF(float units)
    {
        double people = (double)units * PerUnit;
        if (people >= 1_000_000_000d) return $"{people / 1_000_000_000d:0.##}B";
        if (people >= 1_000_000d) return $"{people / 1_000_000d:0.#}M";
        if (people >= 1_000d) return $"{people / 1_000d:0.#}K";
        return people <= 0.5d ? "0" : $"{people:0}";
    }

    // ---- Species ----
    // Fertility (1..10) is the species' whole relationship with reproduction, so it drives both how
    // many they arrive with and how fast they add more.

    /// 0.7 .. 1.45, from the sluggish to the explosive.
    public static float FertilityFactor(Species s)
        => s == null ? 1f : Mathf.Lerp(0.7f, 1.45f, Mathf.InverseLerp(1f, 10f, s.fertility));

    /// Long-lived species accumulate people: fewer die, so the same birth rate supports a larger
    /// standing population. 0.85 .. 1.3.
    public static float LongevityFactor(Species s)
        => s == null ? 1f : Mathf.Lerp(0.85f, 1.3f, Mathf.InverseLerp(1f, 10f, s.longevity));

    /// The homeworld's starting population, in units.
    ///
    /// The baseline is 10 units — one million people — for an average species, scaled by fertility and
    /// a little by longevity. So the fast-breeding Aquarii (fertility 9) open with a noticeably bigger
    /// cradle than the slow, silicate Pyrothians (fertility 3), and the Cryithn's extreme longevity
    /// (10) partly compensates for their poor fertility: they breed rarely but almost never die.
    public const int HomeBaseline = PopulationRules.HomeBaseline;   // 1,000,000 people

    public static int HomeStart(Species s)
    {
        float f = HomeBaseline * FertilityFactor(s) * Mathf.Lerp(1f, LongevityFactor(s), 0.5f);
        return Mathf.Max(3, Mathf.RoundToInt(f));
    }

    /// A colony founded by a colony ship: a beachhead, not a city. Roughly a tenth of a homeworld,
    /// scaled the same way, with a nod to how big the world is.
    public static int ColonyStart(CelestialBody b, Species s)
    {
        float f = PopulationRules.ColonyShipPeople * FertilityFactor(s)
                + (b != null ? b.surfaceSize * PopulationRules.ColonySizeBonus : 0f);
        return Mathf.Max(1, Mathf.RoundToInt(f));
    }

    // ---- Capacity ----
    /// How many units a world can hold. Delegates to Carrying, which is the single authority on the
    /// three ceilings (land, housing, food) and on which of them is binding.
    ///
    /// This used to ADD land and housing together, which had two problems. It meant housing could lift a
    /// world above what its land could support — you could out-build a planet's own habitability — and
    /// it left food out of the ceiling entirely, so a world could grow forever on a single farm. A
    /// ceiling is the smallest of the things that bound you, not the sum of them.
    public static int Capacity(CelestialBody b) => Carrying.Limit(b);

    /// 0..1 from "just barely colonisable" to "paradise". Below the threshold, nothing lives here
    /// unaided. Shared with CityGrowth so the two never disagree about what a good world is.
    public static float Liveability(CelestialBody b) => b == null ? 0f : LiveabilityOf(b.habitability);

    /// Liveability for a bare rating.
    public static float LiveabilityOf(float hab)
        => Mathf.Clamp01((hab - Colony.FoundThreshold) / (100f - Colony.FoundThreshold));

    // ---- Growth ----
    /// Population units per second. Zero means the colony is not growing at all, and the UI says why.
    ///
    /// `infrastructure` is the summed popGrowthPerSec of everything built here — farms, habitats,
    /// cities. Without it a colony has no capacity to raise anyone and simply doesn't.
    public static float BirthRate(CelestialBody b, float infrastructure)
    {
        if (b == null || infrastructure <= 0f) return 0f;

        float live = Liveability(b);
        if (live <= 0f) return 0f;                       // below the threshold: nobody is born here

        // Satisfaction is the dominant term, and it can zero the whole thing out. A colony that hates
        // living here does not have children no matter how many farms it has.
        float happy = Satisfaction.GrowthMultiplier(b);
        if (happy <= 0f) return 0f;

        // Bombardment (2026-12-18b): nobody is planning a family while the sky is falling.
        if (UnderBombardment(b)) return 0f;

        // Habitability, continuous rather than a gate: a 46% world crawls where a 99% one races.
        float habFactor = HabGrowthFactor(b);

        // Food, as a brake before it's a crisis. Birth rates fall off as the surplus thins, so a colony
        // slows down BEFORE it starves rather than sailing on and falling off a cliff — which is how
        // real populations behave, and it gives you a chance to notice and plant more farms.
        float ratio = Carrying.FoodRatio(b);
        if (ratio < 1f) return 0f;                       // already short: nobody is planning a family
        // Water, the same way (2026-12-09): a world whose people drink (WaterSupply — Terrans) has no
        // births at all while the empire's reservoirs cannot cover what it drinks.
        if (WaterSupply.Thirst(b) > 0.001f) return 0f;
        float foodFactor = FoodGrowthFactor(ratio);

        // Crowding: growth tails off smoothly as the world fills, rather than slamming into a wall.
        int cap = Capacity(b);
        float room = cap > 0 ? Mathf.Clamp01(1f - (float)b.population / cap) : 0f;
        room = Mathf.Pow(room, PopulationRules.CrowdingExponent);   // stays healthy until genuinely near the top

        // x the player's population-growth research (Colonial Census, civ/secret techs: TechEffects.PopGrowthMult).
        float techGrowth = b.owner == FactionManager.Player ? TechEffects.PopGrowthMult : 1f;
        return infrastructure * happy * habFactor * foodFactor * room
               * FertilityFactor(SpeciesManager.Current) * GrowthScale * techGrowth;
    }

    // Tuning knob for the whole curve. At 0.02, a content, habitable colony with a couple of farms
    // (infrastructure ~2.5) grows roughly 0.05 units/sec — about 5,000 people a second, so a million
    // people is a few minutes of a well-run world rather than an instant.
    public const float GrowthScale = PopulationRules.GrowthScale;

    /// Habitability's term in the birth rate: 0.2 at the founding threshold .. 1.4 at paradise.
    public static float HabGrowthFactor(CelestialBody b) => HabGrowthFactorFor(b != null ? b.habitability : 0f);

    public static float HabGrowthFactorFor(float hab)
        => Mathf.Lerp(PopulationRules.HabGrowthMin, PopulationRules.HabGrowthMax, LiveabilityOf(hab));

    /// Food's term: 0 at exactly fed, 1 at a 35% surplus.
    public static float FoodGrowthFactor(float foodRatio)
        => Mathf.Clamp01(Mathf.InverseLerp(1f, PopulationRules.FoodRatioForFullGrowth, foodRatio));

    /// The colony's capacity to raise people: every building's popGrowthPerSec (abstract list + surface,
    /// scaled by siting). What ColonyManager feeds to BirthRate; the UI reads the same.
    public static float Infrastructure(CelestialBody b)
    {
        if (b == null) return 0f;
        float g = 0f;
        if (b.buildings != null)
            foreach (int id in b.buildings) g += BuildingDatabase.Get((BuildingType)id).popGrowthPerSec;
        return g + SurfaceBuildManager.PopGrowthPerSec(b);
    }

    /// Struck by bombardment within the last PopulationRules.BombardShockDays.
    public static bool UnderBombardment(CelestialBody b)
        => b != null && PlanetHealth.DaysSinceHit(b) < PopulationRules.BombardShockDays;

    // ---- Decline ----
    /// Every way a world is losing people, in units per day (each >= 0).
    public struct Losses
    {
        public float starving, thirst, bombardment, hostile, overcrowded;
        public float Total => starving + thirst + bombardment + hostile + overcrowded;
    }

    public static Losses DeclineParts(CelestialBody b)
    {
        var l = new Losses();
        if (b == null || b.population <= 0) return l;
        l.starving = Carrying.StarvationRate(b);
        l.thirst = WaterSupply.DehydrationRate(b);
        if (UnderBombardment(b)) l.bombardment = b.population * PopulationRules.BombardFlightPerDay;
        if (b.habitability < Colony.FoundThreshold) l.hostile = b.population * PopulationRules.HostilePerDay;
        int cap = Capacity(b);
        if (b.population > cap) l.overcrowded = (b.population - cap) * PopulationRules.OvercrowdPerDay;
        return l;
    }

    public static float DeclineRate(CelestialBody b) => DeclineParts(b).Total;

    /// Births this world is having right now (0 at or above its ceiling).
    public static float GrowthNow(CelestialBody b)
        => b == null || b.population >= Capacity(b) ? 0f : BirthRate(b, Infrastructure(b));

    /// Net change in units per day: births - losses + migration. The growth arrow.
    public static float NetPerDay(CelestialBody b)
        => b == null ? 0f : GrowthNow(b) - DeclineRate(b) + Migration.NetPerDay(b);

    /// "▲ +5.2K/day" / "▼ -1.1K/day" / "► steady", coloured.
    public static string Arrow(CelestialBody b)
    {
        float n = NetPerDay(b);
        if (n > 0.001f) return $"<color=#4DFF6E>▲ +{ShortF(n)}/day</color>";
        if (n < -0.001f) return $"<color=#FF6659>▼ -{ShortF(-n)}/day</color>";
        return "<color=#9FB4C8>► steady</color>";
    }

    // ---- Cities ----
    /// The people living in one city: the world's population shared across its cities by the housing in
    /// each city's district (its own seat plus the habitats and blocks nearest it). Derived, never stored.
    public static float OfCity(CelestialBody b, CityLogistics.City city)
    {
        if (b == null || city == null || b.population <= 0) return 0f;
        float mine = 0f, all = 0f;
        foreach (var p in SurfaceBuildManager.On(b))
        {
            if (p?.Info == null || !PopulationRules.IsHousing(p.Type)) continue;
            float cap = Carrying.CityCap(p) + Carrying.SpeciesHousing(b, p);
            if (cap <= 0f) continue;
            all += cap;
            var owner = p == city.building ? city : CityLogistics.DistrictOf(b, p);
            if (owner == city) mine += cap;
        }
        if (all <= 0f) return city.isCapital ? b.population : 0f;
        return b.population * mine / all;
    }

    // ---- Old saves ----
    /// A settled world that loaded with nobody on it (a save from before population was kept up, or a
    /// rival world written without one): half its housing, at least a colony's beachhead, at most its ceiling.
    public static int DeriveStart(CelestialBody b)
    {
        if (b == null) return 0;
        int colony = ColonyStart(b, SpeciesManager.Current);
        if (b.owner != FactionManager.Player)
            return Mathf.Max(colony, 6 + 20 * Mathf.Max(0, b.cities - 1));
        int fromHousing = Mathf.RoundToInt((Carrying.HousingCap(b) - Carrying.Landless) * PopulationRules.OldSaveHousingFill);
        return Mathf.Clamp(Mathf.Max(colony, fromHousing), 1, Mathf.Max(colony, Capacity(b)));
    }

    // ---- The tooltip ----
    /// Every growth factor on one world, in plain words, for the income bar's tooltip and the Society tab.
    public static string Explain(CelestialBody b)
    {
        if (b == null) return "";
        var sb = new System.Text.StringBuilder();
        int cap = Carrying.Limit(b, out PopLimit bound);
        sb.AppendLine($"<b>{Format(b.population)}</b> of {Format(cap)} the world can hold  {Arrow(b)}");
        sb.AppendLine($"<color=#9FB4C8>ceiling = the smallest of land {Short(Carrying.LandCap(b))}, housing {Short(Carrying.HousingCap(b))}, food {Short(Carrying.FoodCap(b))}</color>");

        float infra = Infrastructure(b);
        string stall = StallReason(b, infra);
        if (stall != null) sb.AppendLine($"<color=#FF9A5C>Not growing: {stall}.</color>");
        else
        {
            float room = cap > 0 ? Mathf.Pow(Mathf.Clamp01(1f - (float)b.population / cap), PopulationRules.CrowdingExponent) : 0f;
            sb.AppendLine("Births per day = housing x satisfaction x habitability x food x room:");
            sb.AppendLine($"  housing growth {infra:0.0} · satisfaction x{Satisfaction.GrowthMultiplier(b):0.00} · " +
                          $"habitability x{HabGrowthFactor(b):0.00} · food x{FoodGrowthFactor(Carrying.FoodRatio(b)):0.00} · room x{room:0.00}");
            sb.AppendLine($"  = <color=#4DFF6E>+{ShortF(GrowthNow(b))}/day</color>");
        }

        var l = DeclineParts(b);
        if (l.Total > 0.0001f)
        {
            sb.Append("<color=#FF6659>Losing</color>");
            if (l.starving > 0f) sb.Append($" · starving {ShortF(l.starving)}");
            if (l.thirst > 0f) sb.Append($" · thirst {ShortF(l.thirst)}");
            if (l.bombardment > 0f) sb.Append($" · fleeing bombardment {ShortF(l.bombardment)}");
            if (l.hostile > 0f) sb.Append($" · hostile world {ShortF(l.hostile)}");
            if (l.overcrowded > 0f) sb.Append($" · overcrowded {ShortF(l.overcrowded)}");
            sb.AppendLine(" per day");
        }
        float mig = Migration.NetPerDay(b);
        if (Mathf.Abs(mig) > 0.0001f)
            sb.AppendLine(mig > 0f ? $"Settlers arriving from your other worlds: +{ShortF(mig)}/day"
                                   : $"People leaving for better worlds: -{ShortF(-mig)}/day");

        sb.AppendLine($"Workforce: {Workforce.Line(b)}");
        sb.Append($"<color=#9FB4C8><size=10>{Workforce.Explain()}</size></color>");
        return sb.ToString();
    }

    /// Colonial Census (SO_CENSUS, tech tree v2 A3): " · full in 3 months" — how long this world takes to
    /// reach its ceiling at today's birth rate. "" without the tech, for a world not growing, or a full one.
    public static string Forecast(CelestialBody b, float infrastructure)
    {
        if (b == null || b.owner != FactionManager.Player || !TechManager.IsResearched("SO_CENSUS")) return "";
        int cap = Capacity(b);
        float rate = BirthRate(b, infrastructure);
        if (rate <= 0f || b.population >= cap) return "";
        return $" · census: full ({Format(cap)}) in {GameCalendar.Duration((cap - b.population) / rate)}";
    }

    /// Plain-language reason a colony isn't growing, or null if it is.
    public static string StallReason(CelestialBody b, float infrastructure)
    {
        if (b == null) return "no world";
        if (Liveability(b) <= 0f)
            return $"at {b.habitability:F0}% habitability nobody can live here unaided — terraform it past {Colony.FoundThreshold:F0}%";
        if (infrastructure <= 0f)
            return "nowhere to live — build farms or habitats";
        if (UnderBombardment(b))
            return "the world is under bombardment — nobody is born until the strikes stop";
        if (Satisfaction.GrowthMultiplier(b) <= 0f)
            return $"the colony is too unhappy to have children ({Satisfaction.For(b):F0}% satisfaction)";
        if (Carrying.FoodRatio(b) < 1f)
            return $"there isn't enough food — {Carrying.FoodLine(b)}";
        if (WaterSupply.Thirst(b) > 0.001f)
            return $"there isn't enough water — {WaterSupply.Line(b)}";

        int cap = Carrying.Limit(b, out PopLimit bound);
        if (b.population >= cap)
        {
            // Say WHICH ceiling. "At capacity" on its own is a dead end; naming the binding constraint
            // turns it into the next thing to do.
            string advice = Carrying.Advice(bound);
            return advice != null ? $"at capacity — {advice}" : "at capacity";
        }
        return null;
    }
}
