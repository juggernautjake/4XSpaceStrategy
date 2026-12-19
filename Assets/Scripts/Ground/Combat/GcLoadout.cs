using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

// ============================================================================================
// CLASSES, SPECIES TRAITS AND LOADOUTS (2026-12-18, G6 direct control; ground-warfare-design.md §9)
//
// Jacob: "we need different kinds of units that are good at different kinds of things and have different
// weapons. we need to be able to customize our character and have a loadout and stuff that we can
// customize."
//
// CLASSES (each good at something, each with a default loadout):
//   Rifleman   all-rounder: assault rifle, ammo pack, extra medkit
//   Assault    close quarters: SMG / shotgun, stim, extra grenades, light and fast
//   Heavy      LMG + rocket launcher, shield wall; slower, heavy armour
//   Engineer   sentry turrets, anti-vehicle mines, repair tool (vehicles and turrets)
//   Medic      heals (medkit pack), revives fast (and is the only one who revives at full speed), 3 medkits
//   Recon      marksman / sniper, sensor drone, spots for longer, harder for the enemy to notice
//   Pilot      crew: compact guns, repairs vehicles twice as fast, gets in and out quickly
// SPECIES TRAITS (design §3.4 "different worlds play differently"): Terran reload faster, Aquarii swim at
// twice the speed, Pyrothians shrug off fire and are tougher, Cryithn are quick and low, Sylvans jump high,
// see far and heal slowly on their own.
// LOADOUT: class, species, armour kit, colours (primary / secondary / visor), helmet variant, emblem,
// primary and secondary weapons with attachments, two gadgets, grenade type, four ordnance (call-in) slots
// and the vehicle the vehicle drop brings. Saved as JSON in Application.persistentDataPath
// (ground-loadouts.json): one edited loadout per class plus the last class played.
// ============================================================================================
public enum SoldierClass { Rifleman, Assault, Heavy, Engineer, Medic, Recon, Pilot }

public enum GadgetKind { None, MedkitPack, AmmoPack, SentryMg, SentryRocket, SentryFlak, ShieldWall, ApMine, AtMine, SensorDrone, RepairTool, Stim }

public enum CallInKind { OrbitalStrike, OrbitalLaser, Artillery, ClusterBomb, SmokeScreen, SupplyDrop, Reinforcement, SentryDrop, VehicleDrop }

public sealed class ClassDef
{
    public SoldierClass cls;
    public string name, blurb;
    public InfantryKit kit;
    public float hpMult = 1f, speedMult = 1f, reviveTime = 5f, repairMult = 1f, spotTime = 6f, stealth = 1f, enterTime = 1f;
    public int grenades = 3, medkits = 1;
    public WeaponId[] primaries, secondaries;
    public GadgetKind[] gadgets;
    public GcLoadout defaults;
}

public struct SpeciesTrait
{
    public string name, text;
    public float hpMult, speedMult, swimMult, jumpMult, reloadMult, fireResist, regen, sightMult;
}

[Serializable]
public sealed class GcLoadout
{
    public SoldierClass cls;
    public int species;
    public InfantryKit kit;
    public Color primary = new Color(0.25f, 0.45f, 0.9f), secondary = new Color(0.85f, 0.85f, 0.8f), visor = new Color(1f, 0.7f, 0.2f);
    public int helmet, emblem = 1;
    public WeaponId primaryWeapon = WeaponId.AssaultRifle, secondaryWeapon = WeaponId.Sidearm;
    public GcAttachments primaryAtt, secondaryAtt;
    public GadgetKind gadget1 = GadgetKind.AmmoPack, gadget2 = GadgetKind.None;
    public WeaponId grenade = WeaponId.FragGrenade;
    public CallInKind[] ordnance = { CallInKind.OrbitalStrike, CallInKind.SupplyDrop, CallInKind.Reinforcement, CallInKind.SentryDrop };
    public string vehicleKind = "Tank";

    public GcLoadout Copy()
    {
        var c = (GcLoadout)MemberwiseClone();
        c.ordnance = (CallInKind[])ordnance.Clone();
        return c;
    }

    public string Summary() =>
        $"{cls} · {GcClasses.Species(species).name} · {kit} · {GcWeapons.Get(primaryWeapon).name} ({primaryAtt}) + {GcWeapons.Get(secondaryWeapon).name} · " +
        $"{gadget1}/{gadget2} · {GcWeapons.Get(grenade).name} · ordnance {string.Join(",", ordnance)} · vehicle {vehicleKind}";
}

public static class GcClasses
{
    public static readonly SoldierClass[] AllClasses = (SoldierClass[])Enum.GetValues(typeof(SoldierClass));
    public static readonly WeaponId[] Grenades = { WeaponId.FragGrenade, WeaponId.SmokeGrenade, WeaponId.EmpGrenade, WeaponId.IncendiaryGrenade, WeaponId.ImpactGrenade };
    public static readonly string[] Helmets = { "Standard", "Crest", "Antenna", "Fin", "Horns" };
    public static readonly string[] Emblems = { "None", "Chevron", "Star", "Comet", "Trident", "Ring" };

    static Dictionary<SoldierClass, ClassDef> table;

    public static ClassDef Get(SoldierClass c) { Ensure(); return table[c]; }

    static GcLoadout L(SoldierClass c, InfantryKit kit, WeaponId p, WeaponId s, GadgetKind g1, GadgetKind g2, WeaponId gren, OpticKind optic, params CallInKind[] ord)
        => new GcLoadout
        {
            cls = c, kit = kit, primaryWeapon = p, secondaryWeapon = s, gadget1 = g1, gadget2 = g2, grenade = gren,
            primaryAtt = new GcAttachments { optic = optic }, ordnance = ord,
        };

    static void Ensure()
    {
        if (table != null) return;
        table = new Dictionary<SoldierClass, ClassDef>();
        void Add(ClassDef d) => table[d.cls] = d;
        var any2 = new[] { WeaponId.Sidearm, WeaponId.MachinePistol };
        Add(new ClassDef { cls = SoldierClass.Rifleman, name = "Rifleman", blurb = "All-rounder. Rifle, ammo for the squad, two medkits.", kit = InfantryKit.Medium, medkits = 2,
            primaries = new[] { WeaponId.AssaultRifle, WeaponId.BattleRifle, WeaponId.PlasmaRifle, WeaponId.Dmr },
            secondaries = new[] { WeaponId.Sidearm, WeaponId.MachinePistol, WeaponId.GrenadeLauncher },
            gadgets = new[] { GadgetKind.AmmoPack, GadgetKind.ApMine, GadgetKind.SensorDrone, GadgetKind.Stim },
            defaults = L(SoldierClass.Rifleman, InfantryKit.Medium, WeaponId.AssaultRifle, WeaponId.Sidearm, GadgetKind.AmmoPack, GadgetKind.Stim, WeaponId.FragGrenade, OpticKind.RedDot,
                CallInKind.OrbitalStrike, CallInKind.SupplyDrop, CallInKind.Reinforcement, CallInKind.SentryDrop) });
        Add(new ClassDef { cls = SoldierClass.Assault, name = "Assault", blurb = "Close quarters. SMG or shotgun, stims, five grenades. Light and fast.", kit = InfantryKit.Light, speedMult = 1.08f, grenades = 5,
            primaries = new[] { WeaponId.Smg, WeaponId.Shotgun, WeaponId.AssaultRifle, WeaponId.BeamLance },
            secondaries = new[] { WeaponId.MachinePistol, WeaponId.Sidearm, WeaponId.Shotgun },
            gadgets = new[] { GadgetKind.Stim, GadgetKind.ApMine, GadgetKind.ShieldWall, GadgetKind.AmmoPack },
            defaults = L(SoldierClass.Assault, InfantryKit.Light, WeaponId.Smg, WeaponId.MachinePistol, GadgetKind.Stim, GadgetKind.ApMine, WeaponId.ImpactGrenade, OpticKind.Holo,
                CallInKind.ClusterBomb, CallInKind.SmokeScreen, CallInKind.SupplyDrop, CallInKind.Reinforcement) });
        Add(new ClassDef { cls = SoldierClass.Heavy, name = "Heavy", blurb = "LMG and rocket launcher, shield wall. Slow, heavily armoured.", kit = InfantryKit.Heavy, hpMult = 1.25f, speedMult = 0.88f, grenades = 2,
            primaries = new[] { WeaponId.Lmg, WeaponId.AssaultRifle, WeaponId.BeamLance },
            secondaries = new[] { WeaponId.RocketLauncher, WeaponId.GrenadeLauncher, WeaponId.Sidearm },
            gadgets = new[] { GadgetKind.ShieldWall, GadgetKind.AmmoPack, GadgetKind.AtMine },
            defaults = L(SoldierClass.Heavy, InfantryKit.Heavy, WeaponId.Lmg, WeaponId.RocketLauncher, GadgetKind.ShieldWall, GadgetKind.AmmoPack, WeaponId.FragGrenade, OpticKind.Iron,
                CallInKind.OrbitalLaser, CallInKind.Artillery, CallInKind.SupplyDrop, CallInKind.VehicleDrop) });
        Add(new ClassDef { cls = SoldierClass.Engineer, name = "Engineer", blurb = "Sentry turrets, anti-vehicle mines, repairs vehicles and turrets (hold F).", kit = InfantryKit.Medium, repairMult = 1.5f,
            primaries = new[] { WeaponId.Smg, WeaponId.AssaultRifle, WeaponId.Shotgun, WeaponId.PlasmaRifle },
            secondaries = new[] { WeaponId.RocketLauncher, WeaponId.Sidearm, WeaponId.GrenadeLauncher },
            gadgets = new[] { GadgetKind.SentryMg, GadgetKind.SentryRocket, GadgetKind.SentryFlak, GadgetKind.AtMine, GadgetKind.RepairTool, GadgetKind.ApMine },
            defaults = L(SoldierClass.Engineer, InfantryKit.Medium, WeaponId.Smg, WeaponId.RocketLauncher, GadgetKind.SentryMg, GadgetKind.AtMine, WeaponId.EmpGrenade, OpticKind.RedDot,
                CallInKind.SentryDrop, CallInKind.VehicleDrop, CallInKind.SupplyDrop, CallInKind.Artillery) });
        Add(new ClassDef { cls = SoldierClass.Medic, name = "Medic", blurb = "Heals and revives (2 s). Throws medkit packs; three medkits.", kit = InfantryKit.Medium, reviveTime = 2f, medkits = 3,
            primaries = new[] { WeaponId.AssaultRifle, WeaponId.Smg, WeaponId.PlasmaRifle },
            secondaries = new[] { WeaponId.Sidearm, WeaponId.MachinePistol },
            gadgets = new[] { GadgetKind.MedkitPack, GadgetKind.ShieldWall, GadgetKind.Stim },
            defaults = L(SoldierClass.Medic, InfantryKit.Medium, WeaponId.AssaultRifle, WeaponId.Sidearm, GadgetKind.MedkitPack, GadgetKind.ShieldWall, WeaponId.SmokeGrenade, OpticKind.Holo,
                CallInKind.SmokeScreen, CallInKind.SupplyDrop, CallInKind.Reinforcement, CallInKind.OrbitalStrike) });
        Add(new ClassDef { cls = SoldierClass.Recon, name = "Recon", blurb = "Marksman or sniper, sensor drone, long spotting. Hard to notice.", kit = InfantryKit.Light, spotTime = 15f, stealth = 0.6f, grenades = 2,
            primaries = new[] { WeaponId.Sniper, WeaponId.Dmr, WeaponId.BattleRifle },
            secondaries = new[] { WeaponId.Sidearm, WeaponId.MachinePistol, WeaponId.Smg },
            gadgets = new[] { GadgetKind.SensorDrone, GadgetKind.ApMine, GadgetKind.Stim },
            defaults = L(SoldierClass.Recon, InfantryKit.Light, WeaponId.Sniper, WeaponId.Sidearm, GadgetKind.SensorDrone, GadgetKind.ApMine, WeaponId.SmokeGrenade, OpticKind.Scope8x,
                CallInKind.OrbitalLaser, CallInKind.OrbitalStrike, CallInKind.Artillery, CallInKind.SupplyDrop) });
        Add(new ClassDef { cls = SoldierClass.Pilot, name = "Pilot / crew", blurb = "Vehicle crew: compact guns, repairs twice as fast, quick in and out.", kit = InfantryKit.Sealed, repairMult = 2f, enterTime = 0.4f,
            primaries = new[] { WeaponId.Smg, WeaponId.Shotgun, WeaponId.PlasmaRifle },
            secondaries = any2,
            gadgets = new[] { GadgetKind.RepairTool, GadgetKind.AtMine, GadgetKind.SensorDrone },
            defaults = L(SoldierClass.Pilot, InfantryKit.Sealed, WeaponId.Smg, WeaponId.Sidearm, GadgetKind.RepairTool, GadgetKind.SensorDrone, WeaponId.EmpGrenade, OpticKind.RedDot,
                CallInKind.VehicleDrop, CallInKind.SupplyDrop, CallInKind.SmokeScreen, CallInKind.Reinforcement) });
    }

    /// Species traits (index into SpeciesDatabase; anything unknown is plain).
    public static SpeciesTrait Species(int sp)
    {
        var t = new SpeciesTrait { name = "Generic", text = "No special traits.", hpMult = 1, speedMult = 1, swimMult = 1, jumpMult = 1, reloadMult = 1, fireResist = 0, regen = 0, sightMult = 1 };
        var all = SpeciesDatabase.All;
        if (sp >= 0 && sp < all.Count) t.name = all[sp].name;
        bool aquatic = sp >= 0 && sp < all.Count && all[sp].aquatic;
        if (aquatic) { t.swimMult = 2.2f; t.hpMult = 0.95f; t.text = "Swims at twice the speed and fights while swimming."; return t; }
        switch (sp)
        {
            case 0: t.reloadMult = 0.88f; t.text = "Drilled: reloads 12% faster."; break;
            case 2: t.hpMult = 1.2f; t.fireResist = 0.8f; t.speedMult = 0.95f; t.text = "Tough (+20% health), nearly immune to fire, a little slower."; break;
            case 3: t.speedMult = 1.12f; t.hpMult = 0.9f; t.text = "Quick and low (+12% speed), a little frailer."; break;
            case 4: t.jumpMult = 1.5f; t.sightMult = 1.3f; t.regen = 2f; t.text = "Leaps high, sees far, slowly heals by itself."; break;
        }
        return t;
    }

    public static string Describe(GadgetKind g)
    {
        switch (g)
        {
            case GadgetKind.MedkitPack: return "Medkit pack: thrown, heals everyone near it for 12 s.";
            case GadgetKind.AmmoPack: return "Ammo pack: thrown crate, refills magazines and grenades.";
            case GadgetKind.SentryMg: return "MG sentry: auto-turret, 70 m.";
            case GadgetKind.SentryRocket: return "Rocket sentry: guided rockets at vehicles and groups.";
            case GadgetKind.SentryFlak: return "Flak sentry: anti-air bursts (flyers first).";
            case GadgetKind.ShieldWall: return "Shield wall: 6 m barrier that stops fire from the front for 30 s.";
            case GadgetKind.ApMine: return "Anti-personnel mines (3).";
            case GadgetKind.AtMine: return "Anti-vehicle mines (3): only vehicles set them off.";
            case GadgetKind.SensorDrone: return "Sensor drone: hovers and spots enemies within 55 m for 30 s.";
            case GadgetKind.RepairTool: return "Repair tool: hold F at a vehicle or turret to repair it.";
            case GadgetKind.Stim: return "Stim: +40 health and 6 s of faster sprint.";
            default: return "";
        }
    }

    /// Uses of a gadget per life.
    public static int Charges(GadgetKind g)
    {
        switch (g)
        {
            case GadgetKind.ApMine: case GadgetKind.AtMine: return 3;
            case GadgetKind.Stim: return 2;
            case GadgetKind.MedkitPack: case GadgetKind.AmmoPack: return 2;
            case GadgetKind.RepairTool: return 99;
            case GadgetKind.None: return 0;
            default: return 1;
        }
    }

    /// Clamp a loadout to what its class allows (an old save or a hand edit cannot cheat).
    public static GcLoadout Validate(GcLoadout l)
    {
        var d = Get(l.cls);
        if (Array.IndexOf(d.primaries, l.primaryWeapon) < 0) l.primaryWeapon = d.defaults.primaryWeapon;
        if (Array.IndexOf(d.secondaries, l.secondaryWeapon) < 0) l.secondaryWeapon = d.defaults.secondaryWeapon;
        if (l.gadget1 != GadgetKind.None && Array.IndexOf(d.gadgets, l.gadget1) < 0) l.gadget1 = d.defaults.gadget1;
        if (l.gadget2 != GadgetKind.None && Array.IndexOf(d.gadgets, l.gadget2) < 0) l.gadget2 = d.defaults.gadget2;
        if (Array.IndexOf(Grenades, l.grenade) < 0) l.grenade = WeaponId.FragGrenade;
        if (l.ordnance == null || l.ordnance.Length != 4) l.ordnance = (CallInKind[])d.defaults.ordnance.Clone();
        l.helmet = Mathf.Clamp(l.helmet, 0, Helmets.Length - 1);
        l.emblem = Mathf.Clamp(l.emblem, 0, Emblems.Length - 1);
        if (string.IsNullOrEmpty(l.vehicleKind)) l.vehicleKind = "Tank";
        return l;
    }

    public static GcLoadout Default(SoldierClass c, int species)
    {
        var l = Get(c).defaults.Copy();
        l.species = species;
        return l;
    }
}

/// The saved loadouts (one per class) and the class last played.
public static class GcLoadoutStore
{
    [Serializable]
    sealed class File { public int lastClass; public List<GcLoadout> loadouts = new List<GcLoadout>(); }

    static File file;
    public static string Path => System.IO.Path.Combine(Application.persistentDataPath, "ground-loadouts.json");

    static void Ensure()
    {
        if (file != null) return;
        file = new File();
        try
        {
            if (System.IO.File.Exists(Path)) file = JsonUtility.FromJson<File>(System.IO.File.ReadAllText(Path)) ?? new File();
        }
        catch (Exception e) { Debug.LogWarning($"[GroundCombat] could not read loadouts: {e.Message}"); file = new File(); }
        if (file.loadouts == null) file.loadouts = new List<GcLoadout>();
    }

    public static SoldierClass LastClass { get { Ensure(); return (SoldierClass)Mathf.Clamp(file.lastClass, 0, GcClasses.AllClasses.Length - 1); } }

    /// The saved loadout for a class (a fresh class default if none saved), as a copy to edit.
    public static GcLoadout For(SoldierClass c, int species)
    {
        Ensure();
        foreach (var l in file.loadouts) if (l != null && l.cls == c) return GcClasses.Validate(l.Copy());
        return GcClasses.Default(c, species);
    }

    public static void Put(GcLoadout l, bool save = true)
    {
        Ensure();
        l = GcClasses.Validate(l.Copy());
        file.loadouts.RemoveAll(x => x == null || x.cls == l.cls);
        file.loadouts.Add(l);
        file.lastClass = (int)l.cls;
        if (save) Save();
    }

    public static bool Save()
    {
        Ensure();
        try { System.IO.File.WriteAllText(Path, JsonUtility.ToJson(file, true)); return true; }
        catch (Exception e) { Debug.LogWarning($"[GroundCombat] could not save loadouts: {e.Message}"); return false; }
    }

    public static string Json(GcLoadout l) => JsonUtility.ToJson(l, true);
    public static GcLoadout FromJson(string json) => GcClasses.Validate(JsonUtility.FromJson<GcLoadout>(json));

    /// Forget the in-memory copy (tests).
    public static void Reload() { file = null; }
}
