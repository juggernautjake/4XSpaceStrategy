using UnityEngine;

// ============================================================================================
// ONE WORLD'S BOOKS — income, upkeep and net, per resource (2026-10-09)
//
// For the production strip along the bottom of the Planet View's Overview. Read straight off the same
// formulas the economy actually runs (SurfaceOutput — which SurfaceBuildManager.TickOutput pays out of —
// PowerGrid and Carrying), so the strip can never quote a number the world is not really earning.
//
//   Metal    — mines and refineries: SurfaceOutput.Metal (siting x size x tech x condition x power x
//              synergy x ore-yield research). Upkeep: the factories' metal while something is building
//              (Industry.MetalDemand), plus terraforming.
//   Water    — the Desalination Plants and Hydro Pumps (SurfaceOutput.Water). Upkeep: what the people
//              drink (WaterSupply.Demand — Terrans, population x waterPerPop), plus terraforming.
//   Energy   — production is every generator's output (switchyard synergy included, as the grid
//              computes it); upkeep is every on-grid consumer's draw (PowerGrid.DrawOf(b, p): size-scaled, transmission loss included).
//   Research — labs, before the empire's research-rate research.
//   Industry — factories' points, and the build speed they buy here (Industry).
//   Food     — how many people the farms can feed, against how many there are (Carrying). A capacity,
//              not a per-second flow, and labelled that way. The SURPLUS also banks into the empire's
//              Food stockpile (foodBanked, FoodStock — 2026-12-10).
// ============================================================================================
public static class WorldEconomy
{
    public struct Books
    {
        public float metal, water, research;
        public float energyMade, energyUsed;
        public float metalUpkeep, waterUpkeep;
        public float waterDrunk;        // the drinking part of waterUpkeep (WaterSupply), for the readouts
        public float foodMade, foodEaten;
        public float foodBanked;        // food/day the surplus adds to the empire's Food stockpile (FoodStock)
        public float industry, buildSpeed;
        public int mines, refineries, factories;
        public float EnergyNet => energyMade - energyUsed;
        public float FoodNet => foodMade - foodEaten;
    }

    public static Books Of(CelestialBody b)
    {
        var k = new Books { buildSpeed = 1f };
        if (b == null) return k;

        foreach (var p in SurfaceBuildManager.On(b))
        {
            var info = p.Info;
            if (info == null) continue;
            k.metal += SurfaceOutput.Metal(b, p);
            k.water += SurfaceOutput.Water(b, p);
            k.research += SurfaceOutput.Research(b, p);
            k.energyMade += SurfaceOutput.Energy(b, p);
            // Only consumers on a grid draw — exactly what PowerGrid adds to a net's load.
            if (info.powerDraw > 0f && PowerGrid.NetOf(b, p) != null) k.energyUsed += PowerGrid.DrawOf(b, p);

            if (p.Type == SurfaceBuildingType.Mine) k.mines++;
            else if (p.Type == SurfaceBuildingType.Refinery) k.refineries++;
            else if (p.Type == SurfaceBuildingType.Factory) k.factories++;
        }

        k.industry = Industry.Points(b);
        k.buildSpeed = Industry.SpeedMult(b);
        k.metalUpkeep += Industry.MetalDemand(b);

        // Terraforming's running cost, per second, mirroring ColonyManager.TickTerraform.
        if (b.terraforming)
        {
            float rate = Mathf.Min(1f + ColonyManager.CountTerraformers(b), 6f) + StationEffects.TerraformAuraAt(b);
            float gain = 1.1f * rate * TerraformProjects.SpeedFactor();
            k.waterUpkeep += gain * 4f;
            k.energyUsed += gain * 3f;
            k.metalUpkeep += gain * 2f;
        }

        // Drinking water (2026-12-09): the people's daily upkeep, part of the water bill like terraforming.
        k.waterDrunk = WaterSupply.Demand(b);
        k.waterUpkeep += k.waterDrunk;

        if (b.settled)
        {
            k.foodMade = Carrying.FoodSupply(b);
            k.foodEaten = Carrying.FoodDemand(b);
            // FoodStock.RateOf's arithmetic on the figures already in hand (2026-12-10).
            k.foodBanked = Mathf.Max(0f, k.foodMade - k.foodEaten) * DesignBalance.Current.foodStockPerSurplus;
        }
        return k;
    }

    // ---- THE EMPIRE = THE SUM OF ITS WORLDS (2026-12-09) ----
    //
    // "Each planet's stats and numbers will be added together to get the Empire's overall stats." The
    // HUD's empire-wide rates are exactly this: Of(b) summed over every world the player owns, so a
    // planet's strip and the HUD can never disagree. Memoized for a second — it walks every owned world
    // and the HUD repaints its status line on every economy tick.
    static Books empireCache;
    static int empireWorlds;
    static float empireAt = -1f;

    /// Every owned world's books, added together. `worlds` = how many owned worlds contributed.
    public static Books Empire(out int worlds)
    {
        if (empireAt >= 0f && Time.unscaledTime < empireAt) { worlds = empireWorlds; return empireCache; }
        var t = new Books { buildSpeed = 1f };
        int n = 0;
        if (SystemContext.Galaxy != null)
            foreach (var b in SystemContext.AllBodies())
            {
                if (b == null || b.owner != FactionManager.Player || b.placedBuildings == null) continue;
                var k = Of(b);
                n++;
                t.metal += k.metal; t.water += k.water; t.research += k.research;
                t.energyMade += k.energyMade; t.energyUsed += k.energyUsed;
                t.metalUpkeep += k.metalUpkeep; t.waterUpkeep += k.waterUpkeep; t.waterDrunk += k.waterDrunk;
                t.foodMade += k.foodMade; t.foodEaten += k.foodEaten; t.foodBanked += k.foodBanked;
                t.industry += k.industry;
                t.mines += k.mines; t.refineries += k.refineries; t.factories += k.factories;
            }
        empireCache = t; empireWorlds = n; empireAt = Time.unscaledTime + 1f;
        worlds = n;
        return t;
    }

    /// This world's stock of `r`, and what it can hold. 2026-12-14: stock really lives in cities now
    /// (CityStock), so this is the sum of this world's cities' own ledgers — the worlds still add up to the
    /// HUD's empire figure (plus the reserve, which only holds anything before a capitol stands).
    public static void Stored(CelestialBody b, ResourceType r, out float held, out float capacity)
    {
        capacity = b != null ? CityLogistics.WorldStorage(b) : 0f;
        held = CityStock.WorldTotal(b, r);
    }

    /// "+1.2" / "-0.4" / "0", coloured green, red or grey.
    public static string Signed(float v, string fmt = "0.0")
    {
        string hex = v > 0.005f ? "4DFF6E" : v < -0.005f ? "FF6659" : "9FB4C8";
        string s = v > 0.005f ? "+" + v.ToString(fmt) : v.ToString(fmt);
        return $"<color=#{hex}>{s}</color>";
    }
}
