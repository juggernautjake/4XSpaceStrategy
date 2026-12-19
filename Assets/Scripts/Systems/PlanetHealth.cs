using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// CELESTIAL BODY RESOURCES AND HIT POINTS (2026-12-08 outline §5)
//
// Every major body (anything but an asteroid) has:
//   World Material — linked to mass: mass x DesignBalance.materialPerMass. The stuff the world IS.
//   Water          — the share of its surface under water x mass x waterPerFraction, plus whatever has
//                    been shipped in or out (Water Convoy, PlanetProfile.TransferWater).
//   Biomass        — only with a living biosphere: mass x biomassPerMass, scaled by how much of it is fertile.
//   Hit Points     — derived from mass: mass x hpPerMass.
//
// THE RULES
//   - Only PLANET-BUSTER weapons meaningfully damage HP / World Material (full damage).
//   - BOMBARDMENT damages cities and buildings on the surface and passes only bombardHpFactor (2%) to the
//     planet's HP — not cost-effective as a way to crack a world.
//   - Every other weapon does nothing to a planet.
//   - SEVERE LOSS: losing severeLossThreshold (20%) of max HP within one engagement permanently removes
//     severeMaterialLoss (2%) of the World Material — once per crossing, the counter resets afterwards.
//   - HP REGENERATES outside combat: hpRegenPerDay (1%) of max per day, after two quiet days.
//   - DEEP CORE MINING (the Deep Core Mine building) is the only way to harvest World Material on purpose:
//     each mine lifts deepCoreMinePerDay x its output multiplier per day, paid as metal (x MetalPerMaterial),
//     and the world loses that material for good.
//
// State is kept OFF CelestialBody (a side table keyed by the body) so the body record and its DTO are
// untouched; it saves in CoreSystemsDTO keyed by (system index, body id) — body ids are per-system.
// Nothing is stored for an untouched world: every number above is derived until something happens to it.
// ============================================================================================
public class BodyHealthState
{
    public float hpLost;            // absolute HP currently missing
    public float materialLostFrac;  // permanent World Material lost to severe damage, 0..1 of the original
    public float materialMined;     // World Material lifted by deep core mines (absolute)
    public float waterDelta;        // water shipped in (+) or out (-) (absolute)
    public float fightLossFrac;     // HP fraction lost in the current engagement (for the severe rule)
    public double lastHitDay = -999;
}

public static class PlanetHealth
{
    public const float MetalPerMaterial = 5f;
    const double QuietDays = 2.0;

    static readonly Dictionary<CelestialBody, BodyHealthState> states = new Dictionary<CelestialBody, BodyHealthState>();
    // Keyed with the surface it was measured on: terraforming regenerates surfaces, and a new grid is a new answer.
    static readonly Dictionary<CelestialBody, (PlanetSurface surface, float frac)> waterFracMemo = new Dictionary<CelestialBody, (PlanetSurface, float)>();

    public static void Reset() { states.Clear(); waterFracMemo.Clear(); }

    public static bool IsMajor(CelestialBody b) => b != null && b.type != CelestialBodyType.Asteroid;

    static BodyHealthState Peek(CelestialBody b) => b != null && states.TryGetValue(b, out var s) ? s : null;
    static BodyHealthState For(CelestialBody b)
    {
        if (!states.TryGetValue(b, out var s)) { s = new BodyHealthState(); states[b] = s; }
        return s;
    }

    static float Mass(CelestialBody b) => Mathf.Max(0.01f, b.mass);

    public static float MaxHP(CelestialBody b) => IsMajor(b) ? Mass(b) * DesignBalance.Current.hpPerMass : 0f;
    public static float HP(CelestialBody b) { var s = Peek(b); return Mathf.Max(0f, MaxHP(b) - (s != null ? s.hpLost : 0f)); }
    public static float HP01(CelestialBody b) { float m = MaxHP(b); return m > 0f ? HP(b) / m : 0f; }
    /// Game days since this world was last struck (a large number if never). Population reads it: births
    /// stop and people flee for a few days after a bombardment (PopulationRules.BombardShockDays).
    public static float DaysSinceHit(CelestialBody b)
    {
        var s = Peek(b);
        return s == null ? 9999f : (float)(GameCalendar.TotalDays - s.lastHitDay);
    }

    public static float MaterialMax(CelestialBody b) => IsMajor(b) ? Mass(b) * DesignBalance.Current.materialPerMass : 0f;
    public static float Material(CelestialBody b)
    {
        var s = Peek(b);
        float m = MaterialMax(b);
        if (s == null) return m;
        return Mathf.Max(0f, m * (1f - s.materialLostFrac) - s.materialMined);
    }

    /// Share of the surface under water (0..1), cached — it walks the grid.
    public static float WaterFraction(CelestialBody b)
    {
        if (b == null || b.surface == null || b.surface.tiles == null) return 0f;
        if (waterFracMemo.TryGetValue(b, out var entry) && ReferenceEquals(entry.surface, b.surface)) return entry.frac;
        int wet = 0, all = 0;
        for (int x = 0; x < b.surface.width; x++)
            for (int y = 0; y < b.surface.height; y++)
            {
                var t = b.surface.tiles[x, y];
                if (t == null) continue;
                all++;
                if (PlanetTerrainGenerator.IsWater(t.type)) wet++;
            }
        float f = all > 0 ? wet / (float)all : 0f;
        waterFracMemo[b] = (b.surface, f);
        return f;
    }

    /// Terrain changed (terraforming): forget the cached water share.
    public static void InvalidateWater(CelestialBody b) { if (b != null) waterFracMemo.Remove(b); }

    public static float Water(CelestialBody b)
    {
        if (!IsMajor(b)) return 0f;
        var s = Peek(b);
        return Mathf.Max(0f, WaterFraction(b) * Mass(b) * DesignBalance.Current.waterPerFraction + (s != null ? s.waterDelta : 0f));
    }

    public static bool HasBiomass(CelestialBody b) => IsMajor(b) && b.biosphereActive;

    public static float Biomass(CelestialBody b)
        => HasBiomass(b) ? Mass(b) * DesignBalance.Current.biomassPerMass * Mathf.Clamp01(0.3f + b.habitability / 140f) : 0f;

    /// Move water between worlds (the Water Convoy). Returns what actually moved.
    public static float TransferWater(CelestialBody from, CelestialBody to, float amount)
    {
        if (from == null || to == null || amount <= 0f) return 0f;
        float moved = Mathf.Min(amount, Water(from));
        if (moved <= 0f) return 0f;
        For(from).waterDelta -= moved;
        For(to).waterDelta += moved;
        return moved;
    }

    // ---- damage ----
    /// Apply weapon damage to a world. Returns HP actually removed.
    public static float Damage(CelestialBody b, float amount, WeaponFamily family)
    {
        if (!IsMajor(b) || amount <= 0f) return 0f;
        float toHp;
        switch (family)
        {
            case WeaponFamily.PlanetBuster: toHp = amount; break;
            case WeaponFamily.Bombard:
                toHp = amount * DesignBalance.Current.bombardHpFactor;
                DamageSurface(b, amount);
                break;
            default: return 0f;   // ship weapons do not dent a planet
        }
        var s = For(b);
        float max = MaxHP(b);
        toHp = Mathf.Min(toHp, max - s.hpLost);
        if (toHp <= 0f) return 0f;
        s.hpLost += toHp;
        s.lastHitDay = GameCalendar.TotalDays;
        s.fightLossFrac += toHp / max;
        var bal = DesignBalance.Current;
        if (s.fightLossFrac >= bal.severeLossThreshold)
        {
            s.fightLossFrac -= bal.severeLossThreshold;
            s.materialLostFrac = Mathf.Min(0.95f, s.materialLostFrac + bal.severeMaterialLoss);
            NotificationManager.Instance?.Push($"{b.name}: permanent damage",
                $"Severe bombardment has cost {b.name} {bal.severeMaterialLoss * 100f:0}% of its World Material for good.", null, NotifKind.Danger);
        }
        return toHp;
    }

    /// Bombardment wrecks what stands on the surface: spread the damage over a few random buildings.
    static void DamageSurface(CelestialBody b, float amount)
    {
        var list = SurfaceBuildManager.On(b);
        if (list.Count == 0) return;
        int hits = Mathf.Clamp(Mathf.CeilToInt(amount / 60f), 1, 6);
        for (int i = 0; i < hits && list.Count > 0; i++)
        {
            var p = list[Random.Range(0, list.Count)];
            if (p == null) continue;
            p.health = Mathf.Clamp01(p.health - (amount / hits) / Mathf.Max(1f, p.MaxHealth));
        }
        if (b.population > 0) b.population = Mathf.Max(0, b.population - Mathf.CeilToInt(amount / 200f));
    }

    // ---- the clock ----
    /// Regeneration and deep core mining. `dtDays` = game days since the last call.
    public static void Tick(float dtDays)
    {
        if (dtDays <= 0f) return;
        double now = GameCalendar.TotalDays;
        var bal = DesignBalance.Current;
        foreach (var kv in states)
        {
            var s = kv.Value;
            if (now - s.lastHitDay < QuietDays) continue;
            s.fightLossFrac = 0f;
            if (s.hpLost > 0f) s.hpLost = Mathf.Max(0f, s.hpLost - MaxHP(kv.Key) * bal.hpRegenPerDay * dtDays);
        }

        if (SystemContext.Galaxy == null) return;
        foreach (var b in SystemContext.AllBodies())
        {
            if (b == null || b.owner != FactionManager.Player || b.placedBuildings == null) continue;
            foreach (var p in b.placedBuildings)
            {
                if (p == null || p.Type != SurfaceBuildingType.DeepCoreMine) continue;
                float lift = bal.deepCoreMinePerDay * SurfaceOutput.Run(b, p) * SpeciesEconomy.OutputMult(b, p) * dtDays;
                lift = Mathf.Min(lift, Material(b));
                if (lift <= 0f) continue;
                For(b).materialMined += lift;
                PlayerEconomy.AddFrom(b, p, ResourceType.Metal, lift * MetalPerMaterial);   // 2026-12-14: into its own city
            }
        }
    }

    public static string Readout(CelestialBody b)
    {
        if (!IsMajor(b)) return "<color=#9FB4C8>Too small to have world-scale resources.</color>";
        string hp = $"{HP(b):0} / {MaxHP(b):0}";
        float hp01 = HP01(b);
        string hpHex = hp01 > 0.8f ? "4DFF6E" : hp01 > 0.4f ? "FFC251" : "FF6659";
        var s = Peek(b);
        string lost = s != null && s.materialLostFrac > 0f ? $" <color=#FF8A7A>(-{s.materialLostFrac * 100f:0.#}% permanently)</color>" : "";
        string mined = s != null && s.materialMined > 0f ? $" <color=#9FB4C8>({s.materialMined:0} mined)</color>" : "";
        return $"<color=#9FB4C8>Hit points:</color> <color=#{hpHex}>{hp}</color>\n" +
               $"<color=#9FB4C8>World Material:</color> {Material(b):0}{lost}{mined}\n" +
               $"<color=#9FB4C8>Water:</color> {Water(b):0}" + (s != null && Mathf.Abs(s.waterDelta) > 0.5f ? $" <color=#9FB4C8>({(s.waterDelta > 0 ? "+" : "")}{s.waterDelta:0} shipped)</color>" : "") + "\n" +
               $"<color=#9FB4C8>Biomass:</color> {(HasBiomass(b) ? Biomass(b).ToString("0") : "none (no biosphere)")}\n" +
               "<color=#9FB4C8>Only planet-busting weapons really hurt a world; bombardment wrecks its cities. Deep Core Mines harvest World Material.</color>";
    }

    // ---- save / load ----
    public static List<BodyHealthDTO> Export()
    {
        var list = new List<BodyHealthDTO>();
        var g = SystemContext.Galaxy;
        if (g == null) return list;
        for (int si = 0; si < g.systems.Count; si++)
        {
            var sys = g.systems[si];
            if (sys == null) continue;
            foreach (var b in sys.AllBodies())
            {
                if (b == null || !states.TryGetValue(b, out var s)) continue;
                list.Add(new BodyHealthDTO
                {
                    system = si, body = b.id, hpLost = s.hpLost, materialLostFrac = s.materialLostFrac,
                    materialMined = s.materialMined, waterDelta = s.waterDelta
                });
            }
        }
        return list;
    }

    public static void Import(List<BodyHealthDTO> list)
    {
        Reset();
        var g = SystemContext.Galaxy;
        if (list == null || g == null) return;
        foreach (var d in list)
        {
            if (d.system < 0 || d.system >= g.systems.Count || g.systems[d.system] == null) continue;
            foreach (var b in g.systems[d.system].AllBodies())
                if (b != null && b.id == d.body)
                {
                    states[b] = new BodyHealthState
                    {
                        hpLost = d.hpLost, materialLostFrac = d.materialLostFrac,
                        materialMined = d.materialMined, waterDelta = d.waterDelta
                    };
                    break;
                }
        }
    }
}

[System.Serializable]
public class BodyHealthDTO
{
    public int system, body;
    public float hpLost, materialLostFrac, materialMined, waterDelta;
}

// ============================================================================================
// BOMBARDMENT (2026-12-08 outline §5) — designed ships with planet weapons attack the world they're at
//
// A player ship built from a design (Unit.designName) that carries Bombardment Batteries or a
// Planetcracker, docked at a world held by an ENEMY faction, fires on it continuously: bombardment
// wrecks buildings and population and chips the planet's HP (PlanetHealth.Damage's 2% rule); a
// planetcracker hits HP and World Material at full strength. Damage per day = the weapons' damage x fire
// rate x count (the designer's numbers, unexposed mounts excluded). One notification per world per
// engagement; the weapons are those of the design the ship was BUILT to (Unit.BuiltDesign), cached
// per second.
// ============================================================================================
public static class Bombardment
{
    static readonly Dictionary<string, (float bombard, float crack)> perDesign = new Dictionary<string, (float, float)>();
    static float cachedAt = -10f;
    static readonly HashSet<CelestialBody> announced = new HashSet<CelestialBody>();
    // Damage is gathered per world and landed once per game day: the tick runs every frame, and the
    // surface rules (population, building hits) are written in whole units per strike.
    static readonly Dictionary<CelestialBody, (float days, float bomb, float crack)> pending =
        new Dictionary<CelestialBody, (float, float, float)>();

    // Public since 2026-12-18: ground battles read a fleet's bombardment support (GroundWar.BombardSupport).
    public static (float bombard, float crack) WeaponsOf(Unit u)
    {
        if (Time.unscaledTime - cachedAt > 1f) { perDesign.Clear(); cachedAt = Time.unscaledTime; }
        string key = string.IsNullOrEmpty(u.designLayout) ? "name:" + u.designName : u.designLayout;
        if (perDesign.TryGetValue(key, out var v)) return v;
        var d = u.BuiltDesign;
        float bomb = 0f, crack = 0f;
        if (d != null)
            foreach (var w in ShipDesignStats.Of(d).weapons)
            {
                if (!w.exposed) continue;
                float perDay = w.damage * w.fireRate * w.count;
                if (w.family == WeaponFamily.Bombard) bomb += perDay;
                else if (w.family == WeaponFamily.PlanetBuster) crack += perDay;
            }
        v = (bomb, crack);
        perDesign[key] = v;
        return v;
    }

    public static void Tick(float dtDays)
    {
        var um = UnitManager.Instance;
        if (um == null || dtDays <= 0f) return;
        var hitThisTick = new HashSet<CelestialBody>();
        foreach (var u in um.Units)
        {
            if (u == null || u.owner != FactionManager.Player || !u.FromDesign || u.IsDestroyed) continue;
            var b = u.location;
            if (b == null || b.owner == null || b.owner.relation != FactionRelation.Enemy) continue;
            var (bomb, crack) = WeaponsOf(u);
            if (bomb <= 0f && crack <= 0f) continue;
            hitThisTick.Add(b);
            pending.TryGetValue(b, out var shipAcc);
            shipAcc.bomb += bomb * dtDays; shipAcc.crack += crack * dtDays;
            pending[b] = shipAcc;
            if (announced.Add(b))
                NotificationManager.Instance?.Push($"Bombarding {b.name}",
                    crack > 0f ? "Planetcracker strikes are breaking the world itself." : "Our batteries are hitting its cities and buildings.",
                    null, NotifKind.Danger);
        }
        // Each world under fire: count the day once (not once per ship), land a day's damage when due.
        foreach (var b in hitThisTick)
        {
            pending.TryGetValue(b, out var acc);
            acc.days += dtDays;
            if (acc.days >= 1f)
            {
                if (acc.bomb > 0f) PlanetHealth.Damage(b, acc.bomb, WeaponFamily.Bombard);
                if (acc.crack > 0f) PlanetHealth.Damage(b, acc.crack, WeaponFamily.PlanetBuster);
                acc = (0f, 0f, 0f);
            }
            pending[b] = acc;
        }
        // A world no longer under fire drops its partial day and can be announced again next time.
        var calm = new List<CelestialBody>();
        foreach (var kv in pending) if (!hitThisTick.Contains(kv.Key)) calm.Add(kv.Key);
        foreach (var b in calm) pending.Remove(b);
        announced.RemoveWhere(x => !hitThisTick.Contains(x));
    }
}
