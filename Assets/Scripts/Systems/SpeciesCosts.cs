using UnityEngine;

// ============================================================================================
// SPECIES COSTS + THE FOOD STOCKPILE (2026-12-10)
//
// "Have most buildings and ships cost food and energy to build ... some mineral requirements for things
// being built, and a higher mineral requirement for ships or large buildings." (the Sylvans)
//
// ONE CONVERSION. Every price in the game is authored as (metal, energy). SpeciesCosts.For turns that into
// what THIS species actually pays, from its SpeciesEconomy profile: the energy stays, the profile's metal
// share of the metal stays, and the rest of the metal becomes FOOD at the profile's foodPerMetal. The share
// depends on what is being bought (CostKind): an ordinary building, a large one (profile.largeTiles+ tiles)
// or a ship / space structure / yard tier. A race without a profile (every race but the Sylvans today)
// keeps a share of 1 — its costs are exactly what they always were.
//
// PlayerEconomy.CanAfford / Spend / Refund call this, so every existing call site converts by itself; the
// sites that buy something large or something that flies pass their CostKind. Refunds convert the same way
// as the purchase, so a refund can never turn food into metal. Display: Words / Tags / Shortfall.
//
// FOOD STOCKPILE: FoodStock.Tick banks each world's food SURPLUS into ResourceType.Food once a colony tick.
// ============================================================================================
public enum CostKind { Building, LargeBuilding, Ship }

public struct SpeciesCost
{
    public int metal, energy, food;
}

public static class SpeciesCosts
{
    /// Does this species (SpeciesDatabase index) pay in food?
    public static bool UsesFood(int species) => SpeciesEconomy.For(species).PaysInFood;

    /// Does the PLAYER's species pay in food? (Every PlayerEconomy price is the player's.)
    public static bool PlayerUsesFood => SpeciesEconomy.Player.PaysInFood;

    /// The share of the authored metal a species still pays for this kind of purchase.
    public static float MetalShare(SpeciesEconomyProfile p, CostKind kind)
    {
        switch (kind)
        {
            case CostKind.LargeBuilding: return Mathf.Clamp01(p.largeMetalShare);
            case CostKind.Ship:          return Mathf.Clamp01(p.shipMetalShare);
            default:                     return Mathf.Clamp01(p.metalShare);
        }
    }

    /// What `species` pays for something authored at (metal, energy).
    public static SpeciesCost For(int metal, int energy, CostKind kind, int species)
    {
        // 2026-12-15 race military: a SHIP costs the race's ship-cost multiple (RaceMilitary.cost — the Shoal's
        // cheap hulls, the Long Watch's dear ones), before the food conversion so both shares move together.
        if (kind == CostKind.Ship)
        {
            float rc = RaceMilitary.ForSpecies(species).cost;
            metal = Mathf.RoundToInt(metal * rc); energy = Mathf.RoundToInt(energy * rc);
        }
        var c = new SpeciesCost { metal = metal, energy = energy, food = 0 };
        var p = SpeciesEconomy.For(species);
        if (!p.PaysInFood || metal <= 0) return c;
        int keep = Mathf.RoundToInt(metal * MetalShare(p, kind));
        c.metal = keep;
        c.food = Mathf.Max(0, Mathf.RoundToInt((metal - keep) * p.foodPerMetal));
        return c;
    }

    /// What the player pays.
    public static SpeciesCost ForPlayer(int metal, int energy, CostKind kind)
        => For(metal, energy, kind, SpeciesManager.CurrentIndex);

    /// The same split for fractional amounts (refunds of part of a price).
    public static void SplitForPlayer(float metal, float energy, CostKind kind, out float m, out float e, out float f)
    {
        if (kind == CostKind.Ship) { float rc = RaceMilitary.Player.cost; metal *= rc; energy *= rc; }   // 2026-12-15, as For
        m = metal; e = energy; f = 0f;
        var p = SpeciesEconomy.Player;
        if (!p.PaysInFood || metal <= 0f) return;
        // Floored: Spend ROUNDS the kept metal, so an unfloored refund could hand back up to half a unit
        // more metal than was paid (and less food) on every buy-and-cancel. Never more metal than paid.
        m = Mathf.Floor(metal * MetalShare(p, kind));
        f = (metal - m) * p.foodPerMetal;
    }

    /// Large or ordinary, by the number of tiles a building covers (the player's race's threshold).
    public static CostKind KindForTiles(int tiles)
        => tiles >= Mathf.Max(1, SpeciesEconomy.Player.largeTiles) ? CostKind.LargeBuilding : CostKind.Building;

    /// The kind a STANDING building of `t` refunds at when demolished or cut. A mergeable (drawn) class
    /// may have been bought as small pieces that grew together (2 + 2 tiles -> one 4-tile "large"
    /// building), so it refunds at whichever of the ordinary / large metal shares is LOWER — refunding a
    /// merged building at the large share would turn food into metal.
    public static CostKind StandingRefundKind(SurfaceBuildingType t, int tiles)
    {
        var k = KindForTiles(tiles);
        if (k == CostKind.Building || !SurfaceBuildManager.CanMerge(t)) return k;
        var p = SpeciesEconomy.Player;
        return MetalShare(p, CostKind.Building) <= MetalShare(p, k) ? CostKind.Building : k;
    }

    /// The kind of the SMALLEST legal building of a class (what the tray card quotes): its authored
    /// footprint if fixed, its minimum tile count if drawn.
    public static CostKind KindFor(SurfaceBuildingInfo info)
    {
        if (info == null) return CostKind.Building;
        int tiles = info.drawMode == BuildDrawMode.Fixed
            ? (info.shape != null ? info.shape.Length : 1)
            : Mathf.Max(1, info.minTiles);
        return KindForTiles(tiles);
    }

    /// "120 metal, 80 energy" — or, for a Sylvan, "30 metal, 80 energy, 90 food". For reasons and
    /// notifications ("need ...").
    public static string Words(int metal, int energy, CostKind kind)
    {
        var c = ForPlayer(metal, energy, kind);
        return c.food > 0 ? $"{c.metal} metal, {c.energy} energy, {c.food} food" : $"{c.metal} metal, {c.energy} energy";
    }

    /// The price as resource symbols and numbers (TMP text only): "[m]30 [e]80 [f]90".
    public static string Tags(int metal, int energy, CostKind kind)
    {
        var c = ForPlayer(metal, energy, kind);
        string s = $"{ResourceIcons.Tag(ResourceKind.Metal)}{c.metal} {ResourceIcons.Tag(ResourceKind.Energy)}{c.energy}";
        if (c.food > 0) s += $" {ResourceIcons.Tag(ResourceKind.Food)}{c.food}";
        return s;
    }

    /// "need 30 metal (have 12) and 90 food (have 40)" — only the resources actually short, or null when the
    /// empire can pay. A price above the storage ceiling says so (no amount of waiting reaches it).
    public static string Shortfall(int metal, int energy, CostKind kind)
    {
        if (GameMode.DevMode) return null;
        var c = ForPlayer(metal, energy, kind);
        int hm = Mathf.FloorToInt(PlayerEconomy.Get(ResourceType.Metal));
        int he = Mathf.FloorToInt(PlayerEconomy.Get(ResourceType.Energy));
        int hf = Mathf.FloorToInt(PlayerEconomy.Get(ResourceType.Food));
        bool shortM = c.metal > hm, shortE = c.energy > he, shortF = c.food > hf;
        if (!shortM && !shortE && !shortF) return null;

        var sb = new System.Text.StringBuilder("need ");
        int n = 0;
        void Part(bool on, int need, string what, int have)
        {
            if (!on) return;
            if (n > 0) sb.Append(" and ");
            sb.Append(need).Append(' ').Append(what).Append(" (have ").Append(have).Append(')');
            n++;
        }
        Part(shortM, c.metal, "metal", hm);
        Part(shortE, c.energy, "energy", he);
        Part(shortF, c.food, "food", hf);

        float cap = PlayerEconomy.Capacity(ResourceType.Metal);   // one ceiling for every resource
        int biggest = Mathf.Max(c.metal, Mathf.Max(c.energy, c.food));
        if (biggest > cap)
            sb.Append(" — more than your storage holds (").Append(Mathf.FloorToInt(cap)).Append("); build Storage Facilities first");
        return sb.ToString();
    }
}

/// Banks each owned world's food surplus into the empire's Food stockpile. See the header above.
public static class FoodStock
{
    /// Food per day this world adds to the stockpile right now (0 when it has nothing spare).
    public static float RateOf(CelestialBody b)
    {
        if (b == null || !b.settled) return 0f;
        float surplus = Carrying.FoodSupply(b) - Carrying.FoodDemand(b);
        return surplus <= 0f ? 0f : surplus * DesignBalance.Current.foodStockPerSurplus;
    }

    /// Called from ColonyManager's colony step (player worlds, once a second).
    public static void Tick(CelestialBody b, float dt)
    {
        float r = RateOf(b);
        if (r > 0f && dt > 0f) PlayerEconomy.Add(ResourceType.Food, r * dt, b);   // 2026-12-14: banked in this world's seat
    }
}
