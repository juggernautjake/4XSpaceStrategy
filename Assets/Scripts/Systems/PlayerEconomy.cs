using System;
using System.Collections.Generic;
using UnityEngine;

// The player's resource stockpile (Metal / Energy / Water / Food), used to build ships. Starting resources
// are set from the home planet type, the chosen species, and the difficulty level.
//
// 2026-12-14 (outline §3/§10, transport plan): THE STOCK LIVES IN CITIES. This class keeps its API but
// is now a facade over CityStock's per-city ledgers: Get is the SUM of every city's stock (so the top bar
// and every CanAfford keep their meaning), income lands in a city (the building's district, or the
// capital when no site is given) and a spend draws from cities in CityStock.DrawOrder. The located
// overloads (Add / SpendAt / RefundAt with a world and cell) are what make a build at a city draw from
// that city first; CityFreight ships whatever it had to take from the world's OTHER cities.
public static class PlayerEconomy
{
    public static event Action OnChanged;

    public static float Get(ResourceType t) => CityStock.Total(t);

    /// Raise OnChanged after CityStock / CityFreight moved stock directly (a shipment unloading).
    public static void NotifyChanged() => OnChanged?.Invoke();

    // How much of each resource the empire can hold at once. Storage Facilities (and a world's capitol)
    // raise this; income above the ceiling is thrown away. That's what makes warehousing a real
    // decision rather than decoration — you cannot bank for a mega-station without somewhere to put it.
    //
    // Memoized per frame: it walks every owned world, and the economy tick asks for it constantly.
    public const float BaseCapacity = 3000f;
    static float capCache = -1f; static int capFrame = -1;

    public static float Capacity(ResourceType t)
    {
        // No Dev Mode exception. The two modes share one economy now — same stockpile, same ceiling,
        // same costs — which is what makes Dev Mode usable for testing anything economic at all. Dev
        // Mode's grant controls bypass this ceiling directly via SetStock rather than removing it.
        if (capFrame == Time.frameCount && capCache >= 0f) return capCache;
        // 2026-12-08 (outline §2/§7): STORAGE LIVES IN CITIES. The ceiling is the sum of every city's
        // storage (CityLogistics.WorldStorage): a capital holds at least 5,000, each Storage Facility and
        // depot adds to its city, and road-connected cities share a percentage. Before any capitol stands
        // the empire gets DesignBalance.unsettledStorage, so the opening is never capped at zero.
        float cap = 0f;
        if (SystemContext.Galaxy != null)
            foreach (var b in SystemContext.AllBodies())
            {
                if (b == null || b.owner != FactionManager.Player || b.placedBuildings == null) continue;
                cap += CityLogistics.WorldStorage(b);
            }
        cap = Mathf.Max(cap, DesignBalance.Current.unsettledStorage);
        capCache = cap; capFrame = Time.frameCount;
        return cap;
    }

    public static bool AtCapacity(ResourceType t) => Get(t) >= Capacity(t) - 0.01f;

    public static void Add(ResourceType t, float amount) => Add(t, amount, null, null);

    /// Income (positive) or a charge (negative) at a world, optionally a cell on it (2026-12-14).
    ///
    /// INCOME is capped per CITY now (CityStock.Deposit: its storage, then its road network's spare room),
    /// and still never pulls stock DOWN: a city over its ceiling (a lost depot, an older save) keeps what it
    /// holds. A charge draws from CityStock.DrawOrder — this world's cities nearest the cell first.
    public static void Add(ResourceType t, float amount, CelestialBody where, Vector2Int? at = null)
    {
        if (amount > 0f) CityStock.Deposit(CityStock.IncomeLedger(where, at), t, amount, true);
        else if (amount < 0f) CityStock.Withdraw(t, -amount, where, at, null);
        else return;
        OnChanged?.Invoke();
    }

    /// A surface building's output: into its own district's city (CityStock.LedgerFor), capped.
    public static void AddFrom(CelestialBody b, PlacedBuilding p, ResourceType t, float amount)
    {
        if (amount <= 0f) return;
        CityStock.Deposit(CityStock.LedgerFor(b, p), t, amount, true);
        OnChanged?.Invoke();
    }

    // PRICES ARE AUTHORED IN (metal, energy) AND PAID IN THE PLAYER'S SPECIES' TERMS (2026-12-10,
    // SpeciesCosts): identical for every species but the Sylvans, who pay most of the metal in Food. The
    // two-argument forms are an ordinary building's price; ships, stations, yards and large buildings pass
    // their CostKind. A REFUND goes back through the same conversion (Refund), never as raw metal - or a
    // Sylvan could buy in food and cancel for metal.
    public static bool CanAfford(int metal, int energy) => CanAfford(metal, energy, CostKind.Building);

    public static bool CanAfford(int metal, int energy, CostKind kind)
    {
        var c = SpeciesCosts.ForPlayer(metal, energy, kind);
        return Get(ResourceType.Metal) >= c.metal && Get(ResourceType.Energy) >= c.energy
            && (c.food <= 0 || Get(ResourceType.Food) >= c.food);
    }

    public static bool Spend(int metal, int energy) => Spend(metal, energy, CostKind.Building);

    public static bool Spend(int metal, int energy, CostKind kind) => SpendAt(metal, energy, kind, null, null, null);

    /// Spend AT a place (2026-12-14): drawn from CityStock.DrawOrder(where, at) — that world's cities
    /// nearest the cell first, then the capital, then everywhere. Affordability is still the EMPIRE's
    /// (CanAfford): an off-planet purchase is paid instantly from wherever the stock is, and a surface
    /// build ships what its own city lacks (CityFreight). `draws`, when given, records each source.
    public static bool SpendAt(int metal, int energy, CostKind kind, CelestialBody where, Vector2Int? at,
                               List<CityStock.Draw> draws)
    {
        if (!CanAfford(metal, energy, kind)) return false;
        var c = SpeciesCosts.ForPlayer(metal, energy, kind);
        CityStock.Withdraw(ResourceType.Metal, c.metal, where, at, draws);
        CityStock.Withdraw(ResourceType.Energy, c.energy, where, at, draws);
        if (c.food > 0) CityStock.Withdraw(ResourceType.Food, c.food, where, at, draws);
        OnChanged?.Invoke();
        return true;
    }

    /// Give back (part of) a price paid through Spend. `metal` / `energy` are in the AUTHORED units the
    /// purchase was priced in (what jobs record as metalPaid / energyPaid), converted exactly as Spend
    /// converted them. Lands at the capital (RefundAt for a place).
    public static void Refund(float metal, float energy, CostKind kind = CostKind.Building)
        => RefundAt(null, null, metal, energy, kind);

    /// A refund that lands in the city nearest (where, at) — uncapped: a refund always lands in full, or
    /// cancelling a build at a full city would quietly destroy it.
    public static void RefundAt(CelestialBody where, Vector2Int? at, float metal, float energy, CostKind kind = CostKind.Building)
    {
        SpeciesCosts.SplitForPlayer(metal, energy, kind, out float m, out float e, out float f);
        var l = CityStock.IncomeLedger(where, at);
        if (m != 0f) CityStock.Deposit(l, ResourceType.Metal, m, false);
        if (e != 0f) CityStock.Deposit(l, ResourceType.Energy, e, false);
        if (f != 0f) CityStock.Deposit(l, ResourceType.Food, f, false);
        OnChanged?.Invoke();
    }

    /// The least any new game starts with — see NewGame.
    public const float StartFloorMetal = 900f, StartFloorEnergy = 650f, StartFloorWater = 300f;

    // Starting resources: base by home planet type, scaled by difficulty + a species flavour bonus.
    public static void NewGame(CelestialBody home, Species species)
    {
        // 2026-12-14: the opening stock waits in the empire reserve until the capitol is founded, then
        // CityStock.Maintain moves it there.
        CityStock.Clear();
        CityFreight.Clear();   // the old game's trucks
        var stock = new Dictionary<ResourceType, float>();

        float metal = 220, energy = 160, water = 120;
        if (home != null)
        {
            switch (home.type)
            {
                case CelestialBodyType.OceanPlanet:   water += 220; energy += 60; break;
                case CelestialBodyType.VolcanicPlanet: metal += 220; energy += 160; water -= 40; break;
                case CelestialBodyType.IcePlanet:     water += 200; metal += 40; break;
                case CelestialBodyType.RockyPlanet:   metal += 120; energy += 60; water += 60; break;
                case CelestialBodyType.BarrenPlanet:  metal += 160; break;
                default:                              metal += 80; energy += 80; break;
            }
        }

        // Species flavour.
        if (species != null)
        {
            if (species.name == "Pyrothians") { metal += 120; energy += 100; }
            else if (species.name == "Aquarii") { water += 160; }
            else if (species.name == "Cryithn") { water += 120; metal += 40; }
            else if (species.name == "Sylvans") { energy += 100; water += 80; }
            else { metal += 60; energy += 60; }
        }

        float mult = GameConfig.ResourceMult * GameConfig.HomeResourceBonus;
        // A FLOOR EVERY START GETS (2026-10-10): "make sure the starting planet has enough of the necessary
        // materials to actually start decently well". The opening build — farm, combustion plant, mine, two
        // habitats — plus a shipyard, a scout and a colony ship costs about 605 metal and 415 energy, and a
        // Hard start could open on 280 metal: stalled before its first ship. The floor covers that list
        // with room to spare on any difficulty and any species; difficulty and species still add on top.
        stock[ResourceType.Metal] = Mathf.Max(StartFloorMetal, metal * mult);
        stock[ResourceType.Energy] = Mathf.Max(StartFloorEnergy, energy * mult);
        stock[ResourceType.Water] = Mathf.Max(StartFloorWater, water * mult);
        // FOOD (2026-12-10): banked from every world's surplus (FoodStock). A race that BUILDS with it opens
        // with its profile's stockpile (SpeciesEconomy — the Sylvans), so its first builds are affordable.
        stock[ResourceType.Food] = species != null
            ? Mathf.Max(0f, SpeciesEconomy.For(SpeciesDatabase.All.IndexOf(species)).startFood) : 0f;
        foreach (var kv in stock) CityStock.Deposit(CityStock.Reserve, kv.Key, kv.Value, false);
        OnChanged?.Invoke();
    }

    // Shows the ceiling alongside the stock, and warns when a resource is capped out — otherwise
    // "my income stopped counting" would be invisible.
    public static string Summary()
    {
        float cap = Capacity(ResourceType.Metal);
        return $"{One("Metal", ResourceType.Metal, cap)}   {One("Energy", ResourceType.Energy, cap)}   {One("Water", ResourceType.Water, cap)}   {One("Food", ResourceType.Food, cap)}";
    }

    static string One(string label, ResourceType t, float cap)
    {
        float v = Get(t);
        bool full = v >= cap - 0.01f;
        return full
            ? $"<color=#FFBF4D>{label} {v:F0}/{cap:F0} FULL</color>"
            : $"{label} {v:F0}<size=10><color=#7C8CA0>/{cap:F0}</color></size>";
    }

    // Save/load.
    public static void Import(float metal, float energy, float water) => Import(metal, energy, water, 0f);

    //
    // 2026-12-14: a save from before per-city stock (or one without ledgers) puts its one pool in the
    // empire reserve; CityStock.Maintain then splits it across the cities by storage, the capital taking
    // the remainder. A newer save restores its ledgers through CityStock.Import instead.
    public static void Import(float metal, float energy, float water, float food)
    {
        CityStock.Clear();
        CityFreight.Clear();
        var r = CityStock.Reserve;
        if (metal != 0f) r.amt[(int)ResourceType.Metal] = metal;
        if (energy != 0f) r.amt[(int)ResourceType.Energy] = energy;
        if (water != 0f) r.amt[(int)ResourceType.Water] = water;
        r.amt[(int)ResourceType.Food] = Mathf.Max(0f, food);
        CityStock.Recount();
        OnChanged?.Invoke();
    }

    /// Restore per-city ledgers from a save (2026-12-14).
    public static void ImportCities(List<CityStockDTO> cities, Dictionary<int, CelestialBody> byId)
    {
        CityStock.Import(cities, byId);
        OnChanged?.Invoke();
    }

    /// Set one resource outright, ignoring the storage ceiling.
    ///
    /// Add() exists for INCOME and caps at Capacity, which is the rule that makes warehousing a real
    /// decision. This is the deliberate exception for the Dev Mode grant controls: a grant that silently
    /// clipped to the 3,000 ceiling would read as the button being broken. Everything granted is
    /// ordinary stock afterwards — spendable, saved, and kept when Dev Mode is switched back off.
    ///
    /// 2026-12-14: a raise lands at the capital (uncapped), a cut is drawn capital-first, and zero clears
    /// every city.
    public static void SetStock(ResourceType t, float value)
    {
        value = Mathf.Max(0f, value);
        float d = value - Get(t);
        if (value <= 0f) CityStock.Zero(t);
        else if (d > 0f) CityStock.Deposit(CityStock.CapitalLedger(), t, d, false);
        else if (d < 0f) CityStock.Withdraw(t, -d, null, null, null);
        OnChanged?.Invoke();
    }
}
