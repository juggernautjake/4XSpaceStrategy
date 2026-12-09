using System.Collections.Generic;
using System.Text;
using UnityEngine;

// ============================================================================================
// SHIP DESIGNS (2026-12-08 outline §8)
//
// A design = hull type + role + size + components placed on a grid. The grid follows the planet-surface
// convention (x across, y down, one component per cell). Its size comes from the hull SIZE, so "editable
// size" in the designer really does give more room — and costs more, and is slower.
//
// THE GRID RULES (Star Ruler 2 style), all in Validate/Stats:
//   - A weapon must be EXPOSED: on the hull edge, or joined to the edge through cells of the SAME weapon
//     (a cluster reaching outward counts, the way SR2 lets a gun bank sit behind its own muzzle).
//   - Adjacent cells of the same weapon form a CLUSTER. Every extra member adds +10% damage and +3%
//     accuracy to the whole cluster (cap +50% / +15%). Many small guns or a few big banks both work.
//   - A SPINAL weapon sits on the bow edge (rightmost column), one per design; its damage grows with the
//     hull's size, so it is the big-ship weapon. Hulls under size 6 cannot mount one.
//   - Mixed weapon, thruster and power types are allowed.
//   - Component LIMIT: hull base, scaled by the chosen size, plus Fleet Logistics. Armour plates are
//     light — two plates fill one slot — but they DO count (2026-12-09 review: free plates let a day-one
//     corvette fill its grid with armour that no early weapon could get through).
// ============================================================================================
[System.Serializable]
public class ShipDesignPart { public int x, y; public string id; }

public class ShipDesign
{
    public string name = "New Design";
    public string hull = "Corvette";
    public string role = "";
    public int size = 2;
    public bool isDefault;           // generated or saved as the hull's default (sandbox)
    public List<ShipDesignPart> parts = new List<ShipDesignPart>();

    public HullBalance Hull => DesignBalance.Hull(hull);
    public RoleBalance Role => DesignBalance.Role(role);

    // ---- Grid geometry ----
    /// Cells for a given size: 6 + 3 per size point — a fighter has 9, a titan ~96.
    public static void GridFor(int size, out int w, out int h)
    {
        int cells = 6 + 3 * Mathf.Max(1, size);
        w = Mathf.CeilToInt(Mathf.Sqrt(cells * 1.6f));
        h = Mathf.CeilToInt(cells / (float)w);
        if (h < 2) h = 2;
    }

    public int Width { get { GridFor(size, out int w, out _); return w; } }
    public int Height { get { GridFor(size, out _, out int h); return h; } }
    public bool InGrid(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height;
    public bool OnEdge(int x, int y) => x == 0 || y == 0 || x == Width - 1 || y == Height - 1;
    public bool OnBow(int x) => x == Width - 1;

    public ShipDesignPart At(int x, int y)
    {
        foreach (var p in parts) if (p.x == x && p.y == y) return p;
        return null;
    }

    public ShipDesign Clone()
    {
        var d = new ShipDesign { name = name, hull = hull, role = role, size = size, isDefault = false };
        foreach (var p in parts) d.parts.Add(new ShipDesignPart { x = p.x, y = p.y, id = p.id });
        return d;
    }

    /// A compact copy of the layout, stored on every ship built to it (Unit.designLayout):
    /// "hull|role|size|id@x,y;id@x,y;...". Ids never contain '|', '@', ',' or ';'.
    public string LayoutSnapshot()
    {
        var sb = new StringBuilder();
        sb.Append(hull).Append('|').Append(role ?? "").Append('|').Append(size).Append('|');
        for (int i = 0; i < parts.Count; i++)
        {
            if (i > 0) sb.Append(';');
            sb.Append(parts[i].id).Append('@').Append(parts[i].x).Append(',').Append(parts[i].y);
        }
        return sb.ToString();
    }

    /// Rebuild a design from LayoutSnapshot's text (null if it can't be read).
    public static ShipDesign FromLayout(string text, string name)
    {
        if (string.IsNullOrEmpty(text)) return null;
        var f = text.Split('|');
        if (f.Length < 4 || !int.TryParse(f[2], out int sz)) return null;
        var d = new ShipDesign { name = name ?? "", hull = f[0], role = f[1], size = sz };
        if (f[3].Length > 0)
            foreach (var item in f[3].Split(';'))
            {
                int at = item.IndexOf('@'); if (at <= 0) continue;
                var xy = item.Substring(at + 1).Split(',');
                if (xy.Length == 2 && int.TryParse(xy[0], out int x) && int.TryParse(xy[1], out int y))
                    d.parts.Add(new ShipDesignPart { id = item.Substring(0, at), x = x, y = y });
            }
        return d;
    }

    /// Drop parts that fell outside the grid after a size change.
    public void Trim() => parts.RemoveAll(p => !InGrid(p.x, p.y) || ShipComponents.Get(p.id) == null);

    // ---- Limits ----
    public int ComponentLimit
    {
        get
        {
            var h = Hull; if (h == null) return 0;
            float scale = h.size > 0 ? size / (float)h.size : 1f;
            return Mathf.Max(1, Mathf.RoundToInt(h.baseComponents * scale))
                 + TechEffects.FleetLogisticsLevel * DesignBalance.Current.componentLimitPerTech;
        }
    }

    public int CountedComponents => CountWith(null, -1, -1);

    /// Slots used if `id` were placed at (x, y) (null = as the design stands): every non-armour part is
    /// one slot, armour plates half a slot each (rounded up).
    public int CountWith(string id, int x, int y)
    {
        int n = 0, plates = 0;
        foreach (var p in parts)
        {
            if (id != null && p.x == x && p.y == y) continue;   // the cell being replaced
            var c = ShipComponents.Get(p.id); if (c == null) continue;
            if (c.kind == ComponentKind.Armor) plates++; else n++;
        }
        if (id != null)
        {
            var nc = ShipComponents.Get(id);
            if (nc != null) { if (nc.kind == ComponentKind.Armor) plates++; else n++; }
        }
        return n + (plates + 1) / 2;
    }

    // ---- Placement ----
    public bool CanPlace(string id, int x, int y, out string why)
    {
        why = null;
        var c = ShipComponents.Get(id);
        var h = Hull;
        if (c == null || h == null) { why = "unknown component"; return false; }
        if (!InGrid(x, y)) { why = "outside the hull"; return false; }
        if (!ShipComponents.Unlocked(c)) { why = $"not researched"; return false; }
        if (!ShipComponents.AllowedOn(c, h, out why)) return false;
        // The DESIGN's size, not the hull's nominal one: a size-5 destroyer is too small for a spinal mount.
        if (c.spinal && size < 6) { why = "a spinal mount needs a hull of size 6 or more"; return false; }
        var existing = At(x, y);
        if (c.spinal)
        {
            if (!OnBow(x)) { why = "spinal weapons sit on the bow edge (right-hand column)"; return false; }
            foreach (var p in parts)
            {
                var pc = ShipComponents.Get(p.id);
                if (pc != null && pc.spinal && p != existing) { why = "one spinal weapon per design"; return false; }
            }
        }
        int after = CountWith(id, x, y);
        if (after > ComponentLimit && after > CountedComponents)
        { why = $"component limit {ComponentLimit} reached (two armour plates fill one slot; Fleet Logistics raises it)"; return false; }
        return true;
    }

    public bool Place(string id, int x, int y, out string why)
    {
        if (!CanPlace(id, x, y, out why)) return false;
        parts.RemoveAll(p => p.x == x && p.y == y);
        parts.Add(new ShipDesignPart { x = x, y = y, id = id });
        return true;
    }

    public void Remove(int x, int y) => parts.RemoveAll(p => p.x == x && p.y == y);

    /// Is this weapon cell exposed: on the edge, or joined to the edge through the same weapon?
    public bool Exposed(int x, int y)
    {
        var start = At(x, y); if (start == null) return false;
        var seen = new HashSet<int>();
        var q = new Queue<Vector2Int>();
        q.Enqueue(new Vector2Int(x, y)); seen.Add(x * 1000 + y);
        while (q.Count > 0)
        {
            var c = q.Dequeue();
            if (OnEdge(c.x, c.y)) return true;
            foreach (var d in Dirs)
            {
                int nx = c.x + d.x, ny = c.y + d.y;
                if (!InGrid(nx, ny) || !seen.Add(nx * 1000 + ny)) continue;
                var p = At(nx, ny);
                if (p != null && p.id == start.id) q.Enqueue(new Vector2Int(nx, ny));
            }
        }
        return false;
    }

    static readonly Vector2Int[] Dirs = { new Vector2Int(1, 0), new Vector2Int(-1, 0), new Vector2Int(0, 1), new Vector2Int(0, -1) };

    /// Same-weapon clusters (4-neighbour connected cells of one weapon id).
    public List<List<ShipDesignPart>> Clusters()
    {
        var result = new List<List<ShipDesignPart>>();
        var done = new HashSet<ShipDesignPart>();
        foreach (var p in parts)
        {
            var c = ShipComponents.Get(p.id);
            if (c == null || !c.IsWeapon || done.Contains(p)) continue;
            var cluster = new List<ShipDesignPart>();
            var q = new Queue<ShipDesignPart>(); q.Enqueue(p); done.Add(p);
            while (q.Count > 0)
            {
                var cur = q.Dequeue(); cluster.Add(cur);
                foreach (var d in Dirs)
                {
                    var n = At(cur.x + d.x, cur.y + d.y);
                    if (n != null && n.id == p.id && done.Add(n)) q.Enqueue(n);
                }
            }
            result.Add(cluster);
        }
        return result;
    }

    /// Every problem with the design as it stands; empty = savable.
    public List<string> Problems()
    {
        var list = new List<string>();
        var h = Hull;
        if (h == null) { list.Add("unknown hull"); return list; }
        if (string.IsNullOrWhiteSpace(name)) list.Add("needs a name");
        if (size < h.minSize || size > h.maxSize) list.Add($"size must be {h.minSize}–{h.maxSize}");
        var role0 = Role;
        if (role0 == null || role0.hull != hull) list.Add("pick a role");
        if (CountedComponents > ComponentLimit) list.Add($"{CountedComponents} components, limit {ComponentLimit}");
        foreach (var p in parts)
        {
            var c = ShipComponents.Get(p.id);
            if (c == null) continue;
            if (c.IsWeapon && !c.spinal && !Exposed(p.x, p.y)) list.Add($"{c.name} at {p.x + 1},{p.y + 1} is not exposed to the hull edge");
            if (c.spinal && !OnBow(p.x)) list.Add($"{c.name} must be on the bow edge");
            if (c.spinal && size < 6) list.Add($"{c.name} needs a hull of size 6 or more");
            if (!ShipComponents.AllowedOn(c, h, out string why)) list.Add($"{c.name}: {why}");
        }
        var s = ShipDesignStats.Of(this);
        if (s.powerUse > s.powerGen + 0.01f) list.Add($"underpowered: needs {s.powerUse:0.#}, makes {s.powerGen:0.#} (weapons and shields run at {s.powerFactor * 100f:0}%)");
        return list;
    }

    // ---- Random names ----
    static readonly string[] NameA = { "Valiant", "Iron", "Silent", "Crimson", "Distant", "Bright", "Grim", "Swift", "Ardent", "Pale",
        "Stellar", "Hollow", "Vigilant", "Unbroken", "Restless", "Northern", "Solar", "Ember", "Frost", "Storm" };
    static readonly string[] NameB = { "Lance", "Warden", "Herald", "Spear", "Comet", "Anvil", "Talon", "Aegis", "Vanguard", "Corsair",
        "Sentinel", "Harrier", "Bastion", "Tempest", "Pilgrim", "Reaver", "Halberd", "Kestrel", "Dirge", "Monarch" };

    public static string RandomName(System.Random rng = null)
    {
        int a = rng != null ? rng.Next(NameA.Length) : Random.Range(0, NameA.Length);
        int b = rng != null ? rng.Next(NameB.Length) : Random.Range(0, NameB.Length);
        return NameA[a] + " " + NameB[b];
    }
}

// ============================================================================================
// LIVE STATS — everything the designer's stats panel shows, from hull + role + components.
// ============================================================================================
public class WeaponClusterStats
{
    public string id, name;
    public WeaponFamily family;
    public int count;
    public float damage, fireRate, accuracy, tracking, range, perDay;   // perDay = expected damage per day vs evasion 0
    public bool exposed;
}

public class ShipDesignStats
{
    public float powerUse, powerGen, powerFactor = 1f;
    public float sensor, hp, armor, shield, shieldRegen, speed, evasion, supply;
    public float pdTracking, pdFlak, pdPdc;
    public float labor, survey, anomaly, mining, hangar, command, stealth;
    public float vsKinetic = 1f, vsEnergy = 1f, vsExplosive = 1f;
    public int metal, energy;
    public float damagePerDay;
    public List<WeaponClusterStats> weapons = new List<WeaponClusterStats>();
    public List<string> roleBonuses = new List<string>();

    public static ShipDesignStats Of(ShipDesign d)
    {
        var s = new ShipDesignStats();
        var h = d.Hull; if (h == null) return s;
        var r = d.Role ?? new RoleBalance();
        int size = Mathf.Max(1, d.size);

        s.metal = h.metalPerSize * size; s.energy = h.energyPerSize * size;
        s.hp = h.baseHp + h.hpPerSize * size; s.armor = h.armorPerSize * size;
        s.sensor = 25f + 2f * size;
        float thrust = 0f, evasionAdd = 0f, armorWeight = 0f, vsK = 0f, vsE = 0f, vsX = 0f;

        foreach (var p in d.parts)
        {
            var c = ShipComponents.Get(p.id); if (c == null) continue;
            s.metal += c.metal; s.energy += c.energy;
            if (c.power > 0f) s.powerUse += c.power; else s.powerGen -= c.power;
            s.supply += c.supply;
            s.hp += c.hp; s.armor += c.armor; s.shield += c.shield; s.shieldRegen += c.shieldRegen;
            thrust += c.thrust; evasionAdd += c.evasion; s.sensor += c.sensor;
            s.labor += c.labor; s.survey += c.survey; s.anomaly += c.anomaly; s.mining += c.mining;
            s.hangar += c.hangar; s.command += c.command; s.stealth += c.stealth;
            if (c.pd == PdType.Tracking) s.pdTracking += c.pdValue;
            else if (c.pd == PdType.Flak) s.pdFlak += c.pdValue;
            else if (c.pd == PdType.Pdc) s.pdPdc += c.pdValue;
            if (c.kind == ComponentKind.Armor) { armorWeight += c.armor; vsK += c.armor * c.vsKinetic; vsE += c.armor * c.vsEnergy; vsX += c.armor * c.vsExplosive; }
        }
        if (armorWeight > 0f) { s.vsKinetic = vsK / armorWeight; s.vsEnergy = vsE / armorWeight; s.vsExplosive = vsX / armorWeight; }

        // An underpowered ship runs its weapons, shields and drives at the share it can feed.
        s.powerFactor = s.powerUse <= 0.01f ? 1f : Mathf.Clamp01(s.powerGen / s.powerUse);

        s.hp *= 1f + r.hp;
        s.armor *= 1f + r.armor;
        s.shield *= (1f + r.shields) * s.powerFactor;
        s.shieldRegen *= (1f + r.shieldRegen) * s.powerFactor;
        // NOT x TechEffects.SensorRangeMult: the fog (Visibility.PlayerSensorsSee) applies the Sensors techs
        // to every ship at run time, so baking them in here counted them twice for a designed ship.
        s.sensor *= 1f + r.sensors;
        // Speed: thrust against mass (size). Diminishing, so stacking thrusters helps but never doubles twice.
        s.speed = h.baseSpeed * (1f + Mathf.Sqrt(thrust * s.powerFactor / (size * 1.5f))) * (1f + r.speed);
        s.evasion = Mathf.Clamp((h.baseEvasion + evasionAdd / Mathf.Sqrt(size)) * (1f + r.evasion), 0f, 0.75f);
        s.hangar *= 1f + r.hangar;
        s.command *= 1f + r.command;
        float pdMult = 1f + r.pointDefense;
        s.pdTracking *= pdMult; s.pdFlak *= pdMult; s.pdPdc *= pdMult;

        foreach (var cl in d.Clusters())
        {
            var c = ShipComponents.Get(cl[0].id);
            int n = cl.Count;
            float clusterDmg = Mathf.Min(0.5f, 0.10f * (n - 1));
            float clusterAcc = Mathf.Min(0.15f, 0.03f * (n - 1));
            float dmg = c.damage * (1f + clusterDmg) * (1f + r.damage) * FamilyTechMult(c.family);
            if (c.spinal) dmg *= 0.5f + size / 12f;   // big hulls, big spinal mounts
            float rate = c.fireRate * (1f + r.fireRate) * s.powerFactor;
            float acc = Mathf.Min(0.98f, c.accuracy * (1f + clusterAcc) * (1f + r.accuracy));
            if (c.family == WeaponFamily.Energy) acc = Mathf.Min(acc, 0.98f);   // very high, never perfect
            bool exposed = c.spinal ? d.OnBow(cl[0].x) : d.Exposed(cl[0].x, cl[0].y);
            var w = new WeaponClusterStats
            {
                id = c.id, name = c.name, family = c.family, count = n, damage = dmg, fireRate = rate,
                accuracy = acc, tracking = Mathf.Clamp01(c.tracking + r.tracking), range = c.range * (1f + r.range),
                exposed = exposed
            };
            // Planet weapons are not ship guns: a Planetcracker and a Bombardment Battery hit worlds
            // (Bombardment), not hulls, so neither adds to the ship's attack. (The battery used to count, and
            // out-gunned the railgun slot for slot.)
            bool shipGun = c.family != WeaponFamily.PlanetBuster && c.family != WeaponFamily.Bombard;
            w.perDay = exposed && shipGun ? dmg * rate * n * acc : 0f;
            s.weapons.Add(w);
            s.damagePerDay += w.perDay;
        }

        AddBonus(s, "damage", r.damage); AddBonus(s, "accuracy", r.accuracy); AddBonus(s, "evasion", r.evasion);
        AddBonus(s, "speed", r.speed); AddBonus(s, "sensors", r.sensors); AddBonus(s, "hull", r.hp);
        AddBonus(s, "armour", r.armor); AddBonus(s, "shields", r.shields); AddBonus(s, "shield regen", r.shieldRegen);
        AddBonus(s, "point defense", r.pointDefense); AddBonus(s, "range", r.range); AddBonus(s, "fire rate", r.fireRate);
        AddBonus(s, "tracking", r.tracking); AddBonus(s, "hangar output", r.hangar); AddBonus(s, "command", r.command);
        AddBonus(s, "damage vs smaller ships", r.damageVsSmall); AddBonus(s, "damage vs larger ships", r.damageVsLarge);
        AddBonus(s, "accuracy vs small craft", r.accuracyVsSmall); AddBonus(s, "fleet aura", r.fleetAura);
        return s;
    }

    static void AddBonus(ShipDesignStats s, string what, float v)
    { if (Mathf.Abs(v) > 0.0001f) s.roleBonuses.Add($"{(v > 0 ? "+" : "")}{v * 100f:0}% {what}"); }

    /// Upgrade techs that keep a starting weapon family viable (+15% each).
    public static float FamilyTechMult(WeaponFamily f)
    {
        switch (f)
        {
            case WeaponFamily.Kinetic: return TechManager.IsResearched("EN_KINETIC2") ? 1.15f : 1f;
            case WeaponFamily.Energy: return (TechManager.IsResearched("PH_LASER2") ? 1.15f : 1f) * (TechManager.IsResearched("HID_LUMEN") ? 1.10f : 1f);
            case WeaponFamily.Explosive: return TechManager.IsResearched("EN_WARHEAD2") ? 1.15f : 1f;
            default: return 1f;
        }
    }

    /// The outline's accuracy rule: energy barely cares about evasion, kinetic takes all of it, and
    /// explosives' tracking cancels part of it.
    public static float HitChance(WeaponClusterStats w, float targetEvasion)
    {
        targetEvasion = Mathf.Clamp01(targetEvasion);
        switch (w.family)
        {
            case WeaponFamily.Energy: return w.accuracy * (1f - targetEvasion * 0.3f);
            case WeaponFamily.Kinetic:
            case WeaponFamily.Bombard: return w.accuracy * (1f - targetEvasion);
            default: return w.accuracy * (1f - targetEvasion * (1f - w.tracking));
        }
    }

    /// The stats a built ship carries, on the catalogue's scale (Fighter HP 80 / attack 10, Cruiser 340 /
    /// 48, Dreadnought 950 / 92; speed 3-15). Re-tuned 2026-12-09 against the generated defaults: a
    /// standard Destroyer / Cruiser / Dreadnought now comes out near the Frigate / Cruiser / Dreadnought
    /// it replaces in cost, hull and attack (it was ~40% of their attack at 2-3x the metal). Speed is the
    /// designer's map speed scaled into the catalogue's band.
    public const float HealthToUnit = 0.5f, ArmorToUnit = 0.5f, AttackToUnit = 0.45f, SpeedToUnit = 0.75f;

    public void ToUnit(out int health, out int armorOut, out int attack, out int speedOut, out int sensorOut)
    {
        health = Mathf.Max(10, Mathf.RoundToInt(hp * HealthToUnit));
        armorOut = Mathf.Max(1, Mathf.RoundToInt(armor * ArmorToUnit));
        attack = Mathf.Max(0, Mathf.RoundToInt(damagePerDay * AttackToUnit));
        speedOut = Mathf.Clamp(Mathf.RoundToInt(speed * SpeedToUnit), 2, 15);
        sensorOut = Mathf.RoundToInt(sensor * 1.5f);   // a sensor suite lifts a hull past the fleet default (74)
    }

    /// The design's armament, for Weaponry.For(unit): every exposed, ship-to-ship weapon cluster as
    /// "id:damagePerDay", and the point-defence mounts as "pd:N". Planet weapons are not ship guns.
    public string WeaponsSnapshot()
    {
        var sb = new StringBuilder();
        foreach (var w in weapons)
        {
            if (!w.exposed || w.family == WeaponFamily.PlanetBuster || w.perDay <= 0f) continue;
            if (sb.Length > 0) sb.Append(';');
            sb.Append(w.id).Append(':').Append(w.perDay.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture));
        }
        int pd = Mathf.Clamp(Mathf.RoundToInt((pdTracking + pdFlak + pdPdc) / 7f), 0, 3);
        if (pd > 0) { if (sb.Length > 0) sb.Append(';'); sb.Append("pd:").Append(pd); }
        return sb.ToString();
    }

    /// Shield points on the catalogue's scale. -1 = the design has no shield generator: the ship gets
    /// none (Shields.MaxFor), rather than the class's default share — a designer choice must count.
    public int ShieldToUnit() => shield > 0.5f ? Mathf.Max(1, Mathf.RoundToInt(shield * HealthToUnit)) : -1;

    /// One-paragraph readout, used for tooltips and the shipyard catalogue.
    public string Summary()
    {
        var sb = new StringBuilder();
        sb.Append($"HP {hp:0} · Armour {armor:0} · Shields {shield:0} (+{shieldRegen:0.#}/day) · Speed {speed:0.#} · Evasion {evasion * 100f:0}%");
        sb.Append($" · Sensors {sensor:0} · {damagePerDay:0} dmg/day · Power {powerUse:0.#}/{powerGen:0.#}");
        return sb.ToString();
    }
}

// ============================================================================================
// THE DESIGN LIBRARY — every design the empire has, saved with the game.
//
// "At least one design must always remain per hull type; the last design cannot be deleted." Defaults
// exist for every hull: generated here, or saved from the sandbox (persistentDataPath/ship-defaults.json),
// which EnsureDefaults prefers when present.
// ============================================================================================
[System.Serializable]
public class ShipDesignDTO
{
    public string name, hull, role;
    public int size;
    public bool isDefault;
    public List<ShipDesignPart> parts = new List<ShipDesignPart>();
}

[System.Serializable]
public class ShipDesignListDTO { public List<ShipDesignDTO> designs = new List<ShipDesignDTO>(); }

public static class ShipDesignLibrary
{
    public const string DefaultsFile = "ship-defaults.json";
    static readonly List<ShipDesign> designs = new List<ShipDesign>();
    public static event System.Action OnChanged;
    /// Bumped on every change, for signatures that need to notice an in-place edit.
    public static int Version { get; private set; }
    static void Changed() { Version++; OnChanged?.Invoke(); }

    public static IReadOnlyList<ShipDesign> All => designs;

    public static IEnumerable<ShipDesign> ForHull(string hull)
    { foreach (var d in designs) if (d.hull == hull) yield return d; }

    public static bool Contains(ShipDesign d) => d != null && designs.Contains(d);

    public static ShipDesign Find(string name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        foreach (var d in designs) if (d.name == name) return d;
        return null;
    }

    public static int CountFor(string hull) { int n = 0; foreach (var d in designs) if (d.hull == hull) n++; return n; }

    public static bool HullUnlocked(HullBalance h)
        => h != null && (string.IsNullOrEmpty(h.unlockTech) || TechManager.IsResearched(h.unlockTech) || GameMode.DevMode);

    /// May a ship of this hull join a fleet as SUPPORT? Cruisers and battleships learn it from Fleet Logistics.
    public static bool CanSupport(HullBalance h)
        => h != null && (h.support || (!string.IsNullOrEmpty(h.supportTech) && TechManager.IsResearched(h.supportTech)));

    /// Support ships one flagship may lead (Fleet Logistics + command components).
    public static int SupportCapacity(ShipDesign flagship)
    {
        var b = DesignBalance.Current;
        int cap = b.supportCapacityBase + TechEffects.FleetLogisticsLevel * b.supportCapacityPerTech;
        if (flagship != null) cap += Mathf.RoundToInt(ShipDesignStats.Of(flagship).command);
        return cap;
    }

    public static bool Save(ShipDesign d, out string why)
    {
        why = null;
        var problems = d.Problems();
        // Underpowered is a warning, not a refusal: a ship that fires at 80% is a legitimate choice.
        problems.RemoveAll(p => p.StartsWith("underpowered"));
        if (problems.Count > 0) { why = problems[0]; return false; }
        // Ships remember their design by NAME, so two designs may not share one.
        foreach (var other in designs)
            if (other != d && other.name == d.name) { why = $"another design is already called \"{d.name}\""; return false; }
        if (!designs.Contains(d)) designs.Add(d);
        Changed();
        return true;
    }

    public static bool CanDelete(ShipDesign d, out string why)
    {
        why = null;
        if (d == null || !designs.Contains(d)) { why = "not saved"; return false; }
        if (CountFor(d.hull) <= 1) { why = "the last design of a hull type can't be deleted"; return false; }
        return true;
    }

    public static bool Delete(ShipDesign d, out string why)
    {
        if (!CanDelete(d, out why)) return false;
        designs.Remove(d);
        Changed();
        return true;
    }

    public static void Clear() { designs.Clear(); Changed(); }

    /// A saved design was renamed: every ship built from it, and every order for it, follows the name.
    public static void Renamed(string oldName, string newName)
    {
        if (string.IsNullOrEmpty(oldName) || oldName == newName) return;
        var um = UnitManager.Instance;
        if (um == null) return;
        foreach (var u in um.Units) if (u != null && u.designName == oldName) u.designName = newName;
        foreach (var o in um.BuildQueue) if (o != null && o.design == oldName) o.design = newName;
    }

    /// Every hull gets at least one design: the sandbox's saved default if there is one, otherwise a
    /// generated one built from the empire's best starting components.
    public static void EnsureDefaults()
    {
        var saved = LoadDefaultsFile();
        foreach (var h in DesignBalance.Current.hulls)
        {
            if (CountFor(h.id) > 0) continue;
            ShipDesign pick = null;
            // A sandbox default only if its guns are ones this empire can field: a defaults file saved with
            // lasers must not hand a Ballistic empire a standard design its shipyard refuses to build.
            if (saved != null) foreach (var s in saved) if (s.hull == h.id && WeaponsUnlocked(s)) { FitToLimit(s); pick = s; break; }
            designs.Add(pick ?? Generate(h));
        }
        Changed();
    }

    /// A design from before armour counted (2026-12-09) may now be over its component limit: take armour
    /// plates off — the last placed first — until it fits. Returns true if it changed. Non-armour parts
    /// are never touched; a design still over after that is left for the player to fix in the designer.
    public static bool FitToLimit(ShipDesign d)
    {
        if (d == null) return false;
        bool changed = false;
        while (d.CountedComponents > d.ComponentLimit)
        {
            int i = d.parts.FindLastIndex(p => ShipComponents.Get(p.id) is ComponentDef c && c.kind == ComponentKind.Armor);
            if (i < 0) break;
            d.parts.RemoveAt(i);
            changed = true;
        }
        return changed;
    }

    /// Fit every saved design (after a load, once research is restored — Fleet Logistics raises limits).
    public static void FitAllToLimits()
    {
        bool any = false;
        foreach (var d in designs) any |= FitToLimit(d);
        if (any) Changed();
    }

    static bool WeaponsUnlocked(ShipDesign d)
    {
        foreach (var p in d.parts)
        {
            var c = ShipComponents.Get(p.id);
            if (c != null && c.IsWeapon && !ShipComponents.Unlocked(c)) return false;
        }
        return true;
    }

    /// A sensible default, sized to the component limit (2026-12-09 rework): half the slots for the
    /// empire's starting weapon down the bow and top edges, drives, exactly enough fission reactors to
    /// feed them, a sensor suite if a slot is left on a hull of size 4+, and armour plates (two per slot)
    /// in whatever slots remain. Guns give way before drives, drives before the last gun. Ignores the
    /// tech gates on purpose: the hull itself is what's gated.
    public static ShipDesign Generate(HullBalance h)
    {
        var d = new ShipDesign { hull = h.id, size = h.size, isDefault = true, name = h.name + " (standard)" };
        foreach (var r in DesignBalance.RolesFor(h.id)) { d.role = r.id; break; }
        string weapon = EmpireStart.Weapon == StartingWeapon.Energy ? "laser"
                      : EmpireStart.Weapon == StartingWeapon.Ballistic ? "autocannon" : "missile";
        float Draw(string id) { var c = ShipComponents.Get(id); return c != null ? Mathf.Max(0f, c.power) : 0f; }
        var fission = ShipComponents.Get("pwr_fission");
        float perReactor = fission != null ? Mathf.Max(1f, -fission.power) : 6f;
        int Reactors(int wn, int tn, int sn) => Mathf.CeilToInt((wn * Draw(weapon) + tn * Draw("thr_chem") + sn * Draw("sensor")) / perReactor - 0.001f);

        int limit = d.ComponentLimit;
        int W = Mathf.Max(1, limit / 2), T = Mathf.Max(1, h.size / 6);
        // Guns give way first, then drives (base speed still moves a hull; the 2-slot fighter flies on it).
        while (W + T + Reactors(W, T, 0) > limit && (W > 1 || T > 0)) { if (W > 1) W--; else T--; }
        var sensorDef = ShipComponents.Get("sensor");
        int S = h.size >= 4 && sensorDef != null && ShipComponents.Unlocked(sensorDef)
                && W + T + Reactors(W, T, 1) + 1 <= limit ? 1 : 0;
        int R = Reactors(W, T, S);

        int w = d.Width, ht = d.Height;
        int placed = 0;
        // Weapons down the bow edge, then along the top edge (exposed, and adjacent: one cluster).
        for (int y = 0; y < ht && placed < W; y++) { d.parts.Add(new ShipDesignPart { x = w - 1, y = y, id = weapon }); placed++; }
        for (int x = w - 2; x >= 0 && placed < W; x--) { d.parts.Add(new ShipDesignPart { x = x, y = 0, id = weapon }); placed++; }
        var free = new List<Vector2Int>();
        for (int y = 0; y < ht; y++) for (int x = 0; x < w; x++) if (d.At(x, y) == null) free.Add(new Vector2Int(x, y));
        int fi = 0;
        void Put(string id) { if (fi < free.Count) { d.parts.Add(new ShipDesignPart { x = free[fi].x, y = free[fi].y, id = id }); fi++; } }
        for (int i = 0; i < T; i++) Put("thr_chem");
        for (int i = 0; i < R; i++) Put("pwr_fission");
        if (S > 0) Put("sensor");
        // Armour in the slots left: two plates per slot, never past the limit.
        while (fi < free.Count && d.CountWith("arm_composite", free[fi].x, free[fi].y) <= limit) Put("arm_composite");
        return d;
    }

    // ---- save / load ----
    public static ShipDesignDTO ToDTO(ShipDesign d)
    {
        var dto = new ShipDesignDTO { name = d.name, hull = d.hull, role = d.role, size = d.size, isDefault = d.isDefault };
        foreach (var p in d.parts) dto.parts.Add(new ShipDesignPart { x = p.x, y = p.y, id = p.id });
        return dto;
    }

    public static ShipDesign FromDTO(ShipDesignDTO dto)
    {
        var d = new ShipDesign { name = dto.name, hull = dto.hull, role = dto.role, size = dto.size, isDefault = dto.isDefault };
        if (dto.parts != null) foreach (var p in dto.parts) d.parts.Add(new ShipDesignPart { x = p.x, y = p.y, id = p.id });
        d.Trim();
        return d;
    }

    public static List<ShipDesignDTO> Export()
    {
        var l = new List<ShipDesignDTO>();
        foreach (var d in designs) l.Add(ToDTO(d));
        return l;
    }

    public static void Import(List<ShipDesignDTO> list)
    {
        designs.Clear();
        if (list != null) foreach (var dto in list) if (DesignBalance.Hull(dto.hull) != null) designs.Add(FromDTO(dto));
        EnsureDefaults();
    }

    /// Sandbox: "save these as the hull defaults" — the first design of each hull, written beside the saves.
    public static bool SaveDefaultsFile(out string where)
    {
        where = System.IO.Path.Combine(Application.persistentDataPath, DefaultsFile);
        var dto = new ShipDesignListDTO();
        foreach (var h in DesignBalance.Current.hulls)
            foreach (var d in designs) if (d.hull == h.id) { var x = ToDTO(d); x.isDefault = true; dto.designs.Add(x); break; }
        try { System.IO.File.WriteAllText(where, JsonUtility.ToJson(dto, true)); return true; }
        catch (System.Exception e) { Debug.LogWarning($"[ShipDesignLibrary] could not save defaults: {e.Message}"); return false; }
    }

    static List<ShipDesign> LoadDefaultsFile()
    {
        try
        {
            string path = System.IO.Path.Combine(Application.persistentDataPath, DefaultsFile);
            if (!System.IO.File.Exists(path)) return null;
            var dto = JsonUtility.FromJson<ShipDesignListDTO>(System.IO.File.ReadAllText(path));
            if (dto?.designs == null) return null;
            var l = new List<ShipDesign>();
            foreach (var x in dto.designs) if (DesignBalance.Hull(x.hull) != null) l.Add(FromDTO(x));
            return l;
        }
        catch (System.Exception e) { Debug.LogWarning($"[ShipDesignLibrary] defaults file unreadable: {e.Message}"); return null; }
    }
}
