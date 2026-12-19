using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// GARRISON AND MILITIA — who defends a world (2026-12-18, ground warfare stage G1)
//
// "Defender: a garrison from barracks, militia raised from the population (more people means more
//  militia; scaled by durability), plus everything already built." [docs/ground-warfare-design.md §5]
//
// Barracks arrive in G2. Until then a settled world's GARRISON comes from its people and its seats:
//
//   garrison max = (15 + 0.5 x population + seats) x (0.8 + 0.04 x durability) x rival difficulty
//       seats: Planet Capitol 60, Planetary Administration 40, City Center 30, Colony Ship Base 25,
//              Spaceport 20, founded Town 15, City 10, grown Town 5. A world with no buildings on its
//              grid (an undeveloped rival world) counts 25 + 8 per city instead (at most 150).
//       rival difficulty (AIDifficulty.GarrisonMult, the owner's economy/aggression average, 2026-12-18b):
//       Very Low x0.6, Low x0.75, Normal x1, High x1.3, Very High x1.6 — "their
//       garrison scales with population and AIDifficulty"; the player's own worlds x1.
//   militia max  = 0.6 x population x (0.6 + 0.08 x durability)     (Terrans x1.0, Pyrothians x1.4)
//
// Both are STRENGTH POINTS, the same unit as a Division's strength (an Infantry Division is 100), and
// they regenerate toward their max — garrison 3% and militia 2% of max a day — but not while a battle is
// being fought on the world, and only at a third of the rate while an enemy holds any region of it.
// Divisions the owner raised and left at the world add to its defence on top (GroundWar.DefendersAt).
//
// WHERE THE DEFENDERS STAND: the world's defenders are spread over the regions its owner still holds —
// half in the capital district, a quarter across the other city districts, the rest over the countryside
// (a contested region counts half). As regions fall the survivors fall back into the rest.
//
// State is per world (WorldGround), created on first need with garrison and militia at full; saved
// (WorldGroundDTO). A world absent from an older save is simply computed fresh.
// ============================================================================================

public class WorldGround
{
    public CelestialBody body;
    public float garrison, militia;
    public List<GroundRegion> regions = new List<GroundRegion>();
    /// GroundRegions.SeatKey when the regions were cut (runtime: a loaded world re-checks).
    [System.NonSerialized] public long seatKey;
    [System.NonSerialized] public bool analysed;

    public GroundRegion Capital => regions.Count > 0 ? regions[0] : null;
    public float Total => garrison + militia;
}

public static class Garrison
{
    public const float GarrisonRegenPerDay = 0.03f, MilitiaRegenPerDay = 0.02f;
    public const float SiegeRegenMult = 1f / 3f;
    /// Defender shares by region kind (renormalised over the regions the owner still holds).
    public const float CapitalShare = 0.5f, CityShare = 0.25f, CountryShare = 0.25f;

    public static Species SpeciesOfOwner(Faction f)
    {
        if (f == null) return null;
        if (f == FactionManager.Player) return SpeciesManager.Current;
        return FactionAI.SpeciesOf(f) ?? SpeciesManager.Current;
    }

    public static int SpeciesIndexOf(Faction f)
    {
        if (f == null || f == FactionManager.Player) return SpeciesManager.CurrentIndex;
        var p = FactionAI.ProfileFor(f);
        return p != null ? p.speciesIndex : SpeciesManager.CurrentIndex;
    }

    static float DifficultyMult(Faction owner)
    {
        if (owner == null || owner == FactionManager.Player) return 1f;
        // 2026-12-18b: the owner empire's own levels (the average of economy and aggression); the old
        // Easy / Hard / Brutal figures are its Low / High / Very High nodes.
        return AIDifficulty.GarrisonMult(owner);
    }

    static float SeatPoints(CelestialBody b)
    {
        float pts = 0f;
        bool any = false;
        if (b.placedBuildings != null)
            foreach (var p in b.placedBuildings)
            {
                if (p == null) continue;
                any = true;
                switch (p.Type)
                {
                    case SurfaceBuildingType.PlanetCapitol: pts += 60f; break;
                    case SurfaceBuildingType.PlanetaryAdministration: pts += 40f; break;
                    case SurfaceBuildingType.CityCenter: pts += 30f; break;
                    case SurfaceBuildingType.ColonyShipBase: pts += 25f; break;
                    case SurfaceBuildingType.Spaceport: pts += 20f; break;
                    case SurfaceBuildingType.Town: pts += p.founded ? 15f : 5f; break;
                    case SurfaceBuildingType.City: pts += 10f; break;
                }
            }
        if (!any) pts = Mathf.Min(150f, 25f + 8f * Mathf.Max(0, b.cities));
        return pts;
    }

    public static float MaxGarrison(CelestialBody b)
    {
        if (b == null || b.owner == null || !b.settled) return 0f;
        var sp = SpeciesOfOwner(b.owner);
        float dur = sp != null ? sp.durability : 5f;
        return (15f + 0.5f * Mathf.Max(0, b.population) + SeatPoints(b)) * (0.8f + 0.04f * dur) * DifficultyMult(b.owner);
    }

    public static float MaxMilitia(CelestialBody b)
    {
        if (b == null || b.owner == null || !b.settled) return 0f;
        var sp = SpeciesOfOwner(b.owner);
        float dur = sp != null ? sp.durability : 5f;
        return 0.6f * Mathf.Max(0, b.population) * (0.6f + 0.08f * dur);
    }

    /// Cut (or re-cut) the world's regions when it has none, or when its seats changed while its owner
    /// holds every region (no war on it — re-numbering regions mid-war would scramble the front).
    public static void EnsureRegions(WorldGround g)
    {
        var b = g.body;
        long key = GroundRegions.SeatKey(b);
        bool peaceful = true;
        foreach (var r in g.regions) if (r.holder != b.owner || r.contested) { peaceful = false; break; }
        if (g.regions.Count == 0 || (peaceful && key != g.seatKey && !GroundWar.BattleAt(b)))
        {
            g.regions = GroundRegions.Build(b);
            g.seatKey = key;
            g.analysed = true;
            return;
        }
        if (!g.analysed)
        {
            GroundRegions.Analyse(b, g.regions);
            g.analysed = true;
            g.seatKey = key;
        }
    }

    /// The share of the world's defenders standing in region `r` (0 if the defender doesn't hold it).
    public static float ShareOf(WorldGround g, int r)
    {
        if (g == null || r < 0 || r >= g.regions.Count) return 0f;
        var owner = g.body.owner;
        float capW = 0f, cityW = 0f, countryW = 0f;
        foreach (var reg in g.regions)
        {
            if (reg.holder != owner && !reg.contested) continue;
            float w = reg.contested ? 0.5f : 1f;
            if (reg.kind == RegionKind.Capital) capW += w; else if (reg.kind == RegionKind.City) cityW += w; else countryW += w;
        }
        var me = g.regions[r];
        if (me.holder != owner && !me.contested) return 0f;
        // Shares of kinds with no region left flow to the kinds still held.
        float cap = capW > 0f ? CapitalShare : 0f, city = cityW > 0f ? CityShare : 0f, country = countryW > 0f ? CountryShare : 0f;
        float sum = cap + city + country;
        if (sum <= 0f) return 0f;
        float mine = me.contested ? 0.5f : 1f;
        float kindShare = me.kind == RegionKind.Capital ? cap / capW : me.kind == RegionKind.City ? city / cityW : country / countryW;
        return kindShare * mine / sum;
    }

    /// Daily regeneration for one world.
    public static void Regenerate(WorldGround g, float dtDays)
    {
        var b = g.body;
        if (b == null || b.owner == null || !b.settled || GroundWar.BattleAt(b)) return;
        float mult = 1f;
        foreach (var r in g.regions) if (r.holder != b.owner) { mult = SiegeRegenMult; break; }
        float gm = MaxGarrison(b), mm = MaxMilitia(b);
        g.garrison = Mathf.Min(gm, g.garrison + gm * GarrisonRegenPerDay * mult * dtDays);
        g.militia = Mathf.Min(mm, g.militia + mm * MilitiaRegenPerDay * mult * dtDays);
    }
}
