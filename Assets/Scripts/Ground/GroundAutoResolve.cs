using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// AUTO-RESOLVED GROUND BATTLES (2026-12-18, ground warfare stage G1)
//
// "Would there be objectives for who would win the battles, or would it just be who could kill all of or
//  a certain percentage of the enemy's units?" [Jacob, 2026-12-18]
// "Auto-resolve uses the same factors: strength, supply, terrain, fortifications, power, species fit and
//  objectives. The result is the same kind of BattleResult." [docs/ground-warfare-design.md §6]
//
// There is no battle scene yet (G4), so every ground battle is resolved here, in the 4X world, over game
// DAYS rather than instantly. Each day both sides deal damage, Lanchester-style:
//
//   attacker power = Σ division strength x attack x species fit (temperature + air at the region) x
//                    terrain for the attacker (water, forest fighters) x supply (x0.3 when out) x
//                    (1 + orbital bombardment support, up to +50%)
//   defender power = defenders in the region x their attack (garrison 12, militia 5, mixed by their
//                    shares; defence 12 / 7) x the defender's species fit
//   damage to defenders a day = K x attacker power / (defender defence x terrain defence)
//   damage to attackers a day = K x defender power / attacker defence,   K = 0.07
//
// TERRAIN DEFENCE (the region's dominant terrain; design §3.2 cover column):
//   open (plains, desert, tundra, ice...) x1.0 · forest, taiga, swamp, dunes, hills, badlands, crater,
//   crystal x1.2 · jungle, highlands x1.3 · mountains, canyon, glacier, volcanic vents x1.5 ·
//   an URBAN region (city buildings in it) +0.3 on top · fortifications: later (G2 bunkers).
//   Cryithn attackers (burrowers) ignore half the bonus.
// SPECIES FIT: off the race's comfortable band (ClimateScale) at the region's seed cell
//   (PlanetTemperature.CelsiusAt), -25% per band-width outside it, and off its air band
//   (Species.AtmosphereSuitability) up to -40%; both scaled by adaptability (DivisionTemplates.PenaltyScale);
//   at least x0.35.
// WHO WINS (design §6): a side BREAKS below 30% of the strength it started with; the attacker also loses
//   when its SUPPLY runs out (it landed with the divisions' average supply in days; the defender draws on
//   the world and never runs dry). The loser routs: half of what it has left is captured or scattered.
// RESULT (GroundBattleResult): losses, the region changes hands (attacker won) or becomes CONTESTED (the
//   defender won but lost over half its strength), buildings in the region damaged (PlacedBuilding.health,
//   never below 10%), population lost (more in a city, more under bombardment). GroundWar applies it.
// ============================================================================================

public class GroundBattle
{
    public CelestialBody body;
    public int region;
    public Faction attacker, defender;
    public readonly List<Division> divisions = new List<Division>();
    /// Where each landed division came from, so survivors of a failed landing re-embark (unit id, -1 = ground).
    public readonly Dictionary<Division, int> fromCarrier = new Dictionary<Division, int>();
    public float days;
    public float attackStart, defendStart, defenders;   // strength points
    public float supplyDays;
    /// Days fought since the supply ran out (the landing gives up after OutOfSupplyGrace of them).
    public float dryDays;
    /// Orbital bombardment support this battle has: the fleet's Bombard damage per day at the start.
    public float bombard;
    public bool asked;   // BattlePrompt.ShouldAsk was consulted (logged once)

    public float AttackNow
    {
        get { float s = 0f; foreach (var d in divisions) if (d != null) s += Mathf.Max(0f, d.strength); return s; }
    }
}

public class GroundBattleResult
{
    public CelestialBody body;
    public int region;
    public string regionName;
    public Faction attacker, defender;
    public bool attackerWon;
    public bool contested;
    public bool outOfSupply;
    public float days;
    public float attackerLosses, defenderLosses;
    public int buildingsDamaged, populationLost;
    public bool conquered;

    public string Summary()
    {
        string who = attackerWon ? $"{FactionManager.OwnerName(attacker)} took {regionName}"
                   : contested ? $"{regionName} is contested" : $"{FactionManager.OwnerName(defender)} held {regionName}";
        return $"{who} on {(body != null ? body.name : "?")} after {days:0.#} days. Losses: attacker {attackerLosses:0}, " +
               $"defender {defenderLosses:0}. {buildingsDamaged} buildings damaged, {populationLost} people lost" +
               (outOfSupply ? " (the landing ran out of supply)" : "") + (conquered ? ". The world has surrendered." : ".");
    }
}

public static class GroundAutoResolve
{
    public const float K = 0.07f;
    public const float BreakPoint = 0.30f;
    public const float RoutLoss = 0.5f;
    public const float OutOfSupplyMult = 0.3f, OutOfSupplyGrace = 2f;
    public const float GarrisonAttack = 12f, GarrisonDefence = 12f, MilitiaAttack = 5f, MilitiaDefence = 7f;
    public const float MinBuildingHealth = 0.1f;

    public static float TerrainDefence(TerrainType t)
    {
        switch (t)
        {
            case TerrainType.Forest: case TerrainType.Taiga: case TerrainType.Swamp: case TerrainType.Dunes:
            case TerrainType.Hills: case TerrainType.Badlands: case TerrainType.Crater: case TerrainType.CrystalField:
            case TerrainType.CrackedGround: case TerrainType.MetallicCrust:
                return 1.2f;
            case TerrainType.Jungle: case TerrainType.Highlands:
                return 1.3f;
            case TerrainType.Mountains: case TerrainType.Canyon: case TerrainType.Glacier:
            case TerrainType.Volcano: case TerrainType.GeyserField: case TerrainType.CryoVolcano:
                return 1.5f;
            default: return 1f;
        }
    }

    static bool Forest(TerrainType t) => t == TerrainType.Forest || t == TerrainType.Jungle || t == TerrainType.Taiga;

    /// Full defensive multiplier of a region for a given attacker race.
    public static float RegionDefence(GroundRegion r, int attackerSpecies)
    {
        if (r == null) return 1f;
        float bonus = TerrainDefence(r.terrain) - 1f;
        if (r.urban || (r.kind == RegionKind.Capital && r.cells == 0)) bonus += 0.3f;
        if (DivisionTemplates.Burrowers(attackerSpecies)) bonus *= 0.5f;
        return 1f + bonus;
    }

    /// How well a race fights at this region's temperature and air (0.35..1).
    public static float SpeciesFit(CelestialBody b, GroundRegion r, int speciesIndex)
    {
        var sp = SpeciesDatabase.Get(speciesIndex);
        if (sp == null || b == null) return 1f;
        float penalty = 0f;
        float c = b.surface != null && r != null
            ? PlanetTemperature.CelsiusAt(b, r.seed.x, r.seed.y)
            : PlanetTemperature.BodyAverageCelsius(b);
        float ideal = ClimateScale.IdealCelsius(sp), half = Mathf.Max(1f, ClimateScale.HalfWidthC(sp));
        float off = Mathf.Abs(c - ideal) / half;
        if (off > 1f) penalty += 0.25f * (off - 1f);
        penalty += 0.4f * (1f - sp.AtmosphereSuitability(b.atmospheres));
        penalty *= DivisionTemplates.PenaltyScale(speciesIndex);
        return Mathf.Clamp(1f - penalty, 0.35f, 1f);
    }

    /// The attacker's terrain multiplier (water hurts non-amphibious troops; forests help Sylvans).
    static float AttackerTerrain(GroundRegion r, int speciesIndex)
    {
        if (r == null) return 1f;
        float m = 1f;
        if (r.waterShare > 0.5f) m *= DivisionTemplates.Amphibious(speciesIndex) ? 1.15f : 0.7f;
        if (Forest(r.terrain) && DivisionTemplates.ForestFighters(speciesIndex)) m *= 1.2f;
        return m;
    }

    /// One step of `dt` days. Returns true when the battle is over (result filled).
    public static bool Step(GroundBattle bt, WorldGround g, float dt, out GroundBattleResult result)
    {
        result = null;
        var b = bt.body;
        var reg = bt.region >= 0 && bt.region < g.regions.Count ? g.regions[bt.region] : null;
        int defSp = Garrison.SpeciesIndexOf(bt.defender);

        // ---- attacker power ----
        float supplyMult = bt.supplyDays > 0f ? 1f : OutOfSupplyMult;
        float bombardBonus = Mathf.Min(0.5f, bt.bombard / 200f);
        float aPow = 0f, aStr = 0f, aDefW = 0f;
        foreach (var d in bt.divisions)
        {
            if (d == null || d.strength <= 0f) continue;
            float fit = SpeciesFit(b, reg, d.species) * AttackerTerrain(reg, d.species);
            aPow += d.strength * d.attack * fit;
            aStr += d.strength;
            aDefW += d.strength * d.defence;
        }
        aPow *= supplyMult * (1f + bombardBonus);
        float aDef = aStr > 0f ? aDefW / aStr : 10f;

        // ---- defender power: the region's share of garrison + militia (raised divisions don't fight yet in G1) ----
        float gShare = g.Total > 0f ? g.garrison / g.Total : 1f;
        float defAtk = Mathf.Lerp(MilitiaAttack, GarrisonAttack, gShare);
        float defDef = Mathf.Lerp(MilitiaDefence, GarrisonDefence, gShare);
        float dPow = bt.defenders * defAtk * SpeciesFit(b, reg, defSp);
        int attSp = bt.divisions.Count > 0 && bt.divisions[0] != null ? bt.divisions[0].species : 0;
        float terrain = RegionDefence(reg, attSp);

        float toDef = K * aPow / Mathf.Max(1f, defDef * terrain) * dt;
        float toAtt = K * dPow / Mathf.Max(1f, aDef) * dt;
        // Bombardment also kills defenders directly (5% of its damage, counted up to 100 a day), at a cost in
        // civilians (Collateral).
        toDef += Mathf.Min(bt.bombard, 100f) * 0.05f * dt;

        toDef = Mathf.Min(toDef, bt.defenders);
        bt.defenders -= toDef;
        float lostAtt = 0f;
        if (aStr > 0f)
            foreach (var d in bt.divisions)
            {
                if (d == null || d.strength <= 0f) continue;
                float hit = toAtt * d.strength / aStr;
                hit = Mathf.Min(hit, d.strength);
                d.strength -= hit;
                lostAtt += hit;
            }
        // The region's defenders ARE part of the world's garrison and militia: lose them there too.
        Bleed(g, toDef);

        bt.days += dt;
        if (bt.supplyDays <= 0f) bt.dryDays += dt;
        bt.supplyDays = Mathf.Max(0f, bt.supplyDays - dt);

        float aNow = bt.AttackNow;
        bool attackerBroke = aNow <= bt.attackStart * BreakPoint || aNow <= 0.5f;
        bool defenderBroke = bt.defenders <= bt.defendStart * BreakPoint || bt.defenders <= 0.5f;
        // Out of supply is not instant defeat: the landing fights on at 30% for two more days, then gives up.
        bool outOfSupply = bt.dryDays >= OutOfSupplyGrace && !defenderBroke;
        if (!attackerBroke && !defenderBroke && !outOfSupply) return false;

        result = new GroundBattleResult
        {
            body = b, region = bt.region, regionName = reg != null ? reg.name : "?", attacker = bt.attacker, defender = bt.defender,
            days = bt.days, outOfSupply = outOfSupply && !defenderBroke,
        };
        result.attackerWon = defenderBroke && !attackerBroke;
        if (attackerBroke && defenderBroke) result.attackerWon = aNow / Mathf.Max(1f, bt.attackStart) > bt.defenders / Mathf.Max(1f, bt.defendStart);

        // The loser routs: half of what it has left is captured or scattered.
        if (result.attackerWon)
        {
            float rout = bt.defenders * RoutLoss;
            bt.defenders -= rout;
            Bleed(g, rout);
        }
        else
        {
            foreach (var d in bt.divisions) if (d != null) d.strength *= 1f - RoutLoss;
        }
        result.attackerLosses = Mathf.Max(0f, bt.attackStart - bt.AttackNow);
        result.defenderLosses = Mathf.Max(0f, bt.defendStart - bt.defenders);
        result.contested = !result.attackerWon && bt.defenders < bt.defendStart * 0.5f;
        Collateral(bt, g, reg, result);
        return true;
    }

    /// Take `amount` strength from the world's garrison and militia in proportion.
    public static void Bleed(WorldGround g, float amount)
    {
        if (amount <= 0f || g.Total <= 0f) return;
        float gShare = g.garrison / g.Total;
        g.garrison = Mathf.Max(0f, g.garrison - amount * gShare);
        g.militia = Mathf.Max(0f, g.militia - amount * (1f - gShare));
    }

    /// Buildings in the region damaged and people lost (more in a city, more under bombardment).
    static void Collateral(GroundBattle bt, WorldGround g, GroundRegion reg, GroundBattleResult res)
    {
        var b = bt.body;
        float bombardFactor = Mathf.Clamp01(bt.bombard / 100f);
        float intensity = Mathf.Clamp01((res.attackerLosses + res.defenderLosses) / 300f) * (1f + bombardFactor);
        // Deterministic per battle, so a fast-resolve and a slow one agree.
        var rng = new System.Random(b.id * 7919 + bt.region * 131 + Mathf.RoundToInt(bt.days * 10f));
        if (b.placedBuildings != null && b.surface != null)
        {
            var map = GroundRegions.CellRegions(b, g.regions);
            foreach (var p in b.placedBuildings)
            {
                if (p == null || p.x < 0 || p.y < 0 || p.x >= b.surface.width || p.y >= b.surface.height) continue;
                if (map != null && map[p.y * b.surface.width + p.x] != bt.region) continue;
                float hit = (0.05f + (float)rng.NextDouble() * 0.2f) * (0.5f + intensity);
                float before = p.health;
                p.health = Mathf.Max(MinBuildingHealth, p.health - hit);
                if (p.health < before) res.buildingsDamaged++;
            }
        }
        bool urban = reg != null && (reg.urban || (reg.kind == RegionKind.Capital && reg.cells == 0));
        float share = urban ? 0.03f + 0.04f * bombardFactor : 0.005f;
        int lost = Mathf.Min(b.population, Mathf.RoundToInt(b.population * share * Mathf.Max(0.3f, intensity)));
        b.population -= lost;
        res.populationLost = lost;
    }
}
