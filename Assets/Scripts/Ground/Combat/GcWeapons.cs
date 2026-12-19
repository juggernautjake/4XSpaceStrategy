using System;
using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// GROUND WEAPONS — the one table: weapon -> stats + model generator + effects (2026-12-18, G6)
//
// Jacob: "Please work on the models for the ground units. Like, work on the weapons and controls and all
// of that. Should feel like helldivers or halo or call of duty or battle field or battlefront." and later
// "...different types of guns and grenades and medkits and ordinance".
//
// Every gun, launcher, beam, blade, grenade and mounted gun of the ground fight is one WeaponDef row in
// GcWeapons.Table. A row holds:
//   STATS    damage, headshot multiplier, pellets, rate (rpm), fire mode (auto / semi / burst / pump /
//            bolt / beam / launcher / melee / throw), magazine + reserve and reload times (tactical:
//            a round still chambered, faster; empty: slower), or HEAT (energy weapons: heat per shot,
//            cooling per second, a lock-out when overheated), spread (hip / aimed) + bloom per shot,
//            recoil (up / side kick and how fast it recovers), aim-down-sights zoom and time, damage
//            falloff (start, end, floor), projectile speed (0 = hitscan; slow rounds fly, drop and take
//            time), splash, armour penetration, suppression, lock-on (launchers on vehicles).
//   MODEL    which WeaponModels generator draws it (receiver, barrel, stock, magazine, optic, rails).
//   FX       tracer colour and cadence, muzzle flash size, sound, camera shake.
// Attachments (optic / muzzle / magazine / underbarrel) modify a COPY of the row when a loadout is made
// (WeaponDef.With), never per frame.
//
// Names and looks are our own (Kestrel, Halberd, Wasp ...); only the feel follows the shooters Jacob named.
// ============================================================================================
public enum WeaponId
{
    None,
    AssaultRifle, BattleRifle, Smg, Shotgun, Dmr, Sniper, Lmg, RocketLauncher, GrenadeLauncher,
    PlasmaRifle, BeamLance, Sidearm, MachinePistol, Knife,
    FragGrenade, SmokeGrenade, EmpGrenade, IncendiaryGrenade, ImpactGrenade,
    TurretMg, TurretFlak, TurretArtillery, SentryMg, SentryRocket, SentryFlak, UnderbarrelGl,
    OrbitalShell, ArtilleryShell, ClusterBomblet, OrbitalLaser, Mine, Explosion,
}

public enum GcFireMode { Auto, Semi, Burst, Pump, Bolt, Beam, Launcher, Melee, Throw }
public enum GcSlot { Primary, Secondary, Heavy, Melee, Throwable, Mounted }
public enum GcSound { Rifle, Carbine, Smg, Shotgun, Sniper, Lmg, Pistol, Rocket, Thump, Plasma, Beam, HeavyMg, Flak, Cannon, Melee, Throw }
public enum GcModel { None, Rifle, BattleRifle, Smg, Shotgun, Dmr, Sniper, Lmg, Rocket, Thumper, Plasma, Beam, Pistol, MachinePistol, Knife, Grenade }

public enum OpticKind { Iron, RedDot, Holo, Scope4x, Scope8x }
public enum MuzzleKind { Standard, Suppressor, Compensator, LongBarrel }
public enum MagKind { Standard, Extended, FastMag }
public enum UnderKind { None, Grip, Laser, Bipod, Launcher }

[Serializable]
public struct GcAttachments
{
    public OpticKind optic;
    public MuzzleKind muzzle;
    public MagKind mag;
    public UnderKind under;
    public override string ToString() => $"{optic}/{muzzle}/{mag}/{under}";
}

public sealed class WeaponDef
{
    public WeaponId id;
    public string name, blurb;
    public GcSlot slot;
    public GcFireMode mode;
    public GcModel model;
    public GcDamage damageKind = GcDamage.Bullet;

    // damage
    public float damage, headMult = 2f, armourPen, suppression = 0.1f;
    public int pellets = 1;
    public float falloffStart = 40f, falloffEnd = 100f, falloffMin = 0.6f, range = 400f;
    public float splashRadius, splashDamage;
    public float shieldMult = 1f;        // energy weapons strip shields faster

    // rate and ammunition
    public float rpm = 600f;
    public int burst = 3;
    public float burstGap = 0.3f;        // seconds between bursts
    public int mag = 30, reserve = 120;
    public float reloadTactical = 2f, reloadEmpty = 2.6f;
    public bool shellReload;             // shotguns, revolver launchers: one round at a time
    public float heatPerShot, coolRate = 0.5f, overheatLock = 2f;   // heatPerShot > 0: no magazine

    // handling
    public float hipSpread = 2.5f, adsSpread = 0.4f, bloomPerShot = 0.3f, bloomMax = 3f, bloomRecover = 6f;
    public float recoilUp = 0.5f, recoilSide = 0.2f, recoilRecover = 8f, kick = 0.3f;
    public float adsZoom = 0.8f, adsTime = 0.22f, moveMult = 1f, swapTime = 0.45f;
    public bool scoped;

    // projectile (speed 0 = hitscan)
    public float speed, gravity, fuse;
    public bool bounce, lockOn;
    public float lockTime = 1.2f, turnRate = 90f;

    // fx
    public Color tracer = new Color(1f, 0.78f, 0.45f);
    public int tracerEvery = 3;
    public float flash = 1f, shake = 0.1f, loud = 1f;
    public GcSound sound;

    // attachments
    public bool attachable = true;
    public GcAttachments att;
    public OpticKind defaultOptic = OpticKind.Iron;

    public float ShotInterval => 60f / Mathf.Max(1f, rpm);
    public bool UsesHeat => heatPerShot > 0f;
    public bool Projectile => speed > 0f;
    public bool IsThrowable => mode == GcFireMode.Throw;

    public WeaponDef Clone() => (WeaponDef)MemberwiseClone();

    /// A copy with attachments applied (only when the weapon takes them).
    public WeaponDef With(GcAttachments a)
    {
        var w = Clone();
        if (!attachable) return w;
        w.att = a;
        switch (a.optic)
        {
            case OpticKind.Iron: w.adsZoom = 0.85f; w.scoped = false; break;
            case OpticKind.RedDot: w.adsZoom = 0.78f; w.scoped = false; break;
            case OpticKind.Holo: w.adsZoom = 0.72f; w.scoped = false; w.adsTime *= 1.05f; break;
            case OpticKind.Scope4x: w.adsZoom = 0.3f; w.scoped = true; w.adsTime *= 1.35f; w.adsSpread *= 0.7f; break;
            case OpticKind.Scope8x: w.adsZoom = 0.15f; w.scoped = true; w.adsTime *= 1.6f; w.adsSpread *= 0.5f; break;
        }
        switch (a.muzzle)
        {
            case MuzzleKind.Suppressor: w.loud = 0.35f; w.flash = 0.25f; w.falloffEnd *= 0.85f; w.tracerEvery = 999; break;
            case MuzzleKind.Compensator: w.recoilUp *= 0.75f; w.recoilSide *= 0.7f; w.flash *= 1.3f; break;
            case MuzzleKind.LongBarrel: w.falloffStart *= 1.3f; w.falloffEnd *= 1.3f; w.adsSpread *= 0.8f; w.adsTime *= 1.15f; if (w.speed > 0f) w.speed *= 1.2f; break;
        }
        if (!w.UsesHeat)
            switch (a.mag)
            {
                case MagKind.Extended: w.mag = Mathf.RoundToInt(w.mag * 1.5f); w.reloadTactical *= 1.15f; w.reloadEmpty *= 1.15f; w.adsTime *= 1.05f; break;
                case MagKind.FastMag: w.reloadTactical *= 0.72f; w.reloadEmpty *= 0.75f; break;
            }
        switch (a.under)
        {
            case UnderKind.Grip: w.recoilSide *= 0.6f; w.recoilUp *= 0.9f; w.bloomPerShot *= 0.85f; break;
            case UnderKind.Laser: w.hipSpread *= 0.65f; break;
            case UnderKind.Bipod: break;   // applied when prone / crouched (GcWeaponState.RecoilScale)
            case UnderKind.Launcher: w.adsTime *= 1.1f; w.moveMult *= 0.97f; break;
        }
        return w;
    }

    /// Damage multiplier at a distance (falloff).
    public float Falloff(float dist)
    {
        if (dist <= falloffStart) return 1f;
        if (dist >= falloffEnd) return falloffMin;
        return Mathf.Lerp(1f, falloffMin, (dist - falloffStart) / Mathf.Max(0.01f, falloffEnd - falloffStart));
    }
}

public static class GcWeapons
{
    static Dictionary<WeaponId, WeaponDef> table;

    public static IEnumerable<WeaponDef> All { get { Ensure(); return table.Values; } }

    public static WeaponDef Get(WeaponId id)
    {
        Ensure();
        return table.TryGetValue(id, out var w) ? w : table[WeaponId.AssaultRifle];
    }

    /// Hand weapons a loadout may pick for a slot.
    public static readonly WeaponId[] Primaries =
    {
        WeaponId.AssaultRifle, WeaponId.BattleRifle, WeaponId.Smg, WeaponId.Shotgun, WeaponId.Dmr, WeaponId.Sniper,
        WeaponId.Lmg, WeaponId.PlasmaRifle, WeaponId.BeamLance,
    };
    public static readonly WeaponId[] Secondaries =
    {
        WeaponId.Sidearm, WeaponId.MachinePistol, WeaponId.RocketLauncher, WeaponId.GrenadeLauncher, WeaponId.Smg,
    };

    static void Add(WeaponDef w) => table[w.id] = w;

    static void Ensure()
    {
        if (table != null) return;
        table = new Dictionary<WeaponId, WeaponDef>();
        var bullet = new Color(1f, 0.78f, 0.45f);

        Add(new WeaponDef { id = WeaponId.AssaultRifle, name = "Kestrel AR-7", blurb = "Assault rifle. Steady full-auto all-rounder.", slot = GcSlot.Primary, mode = GcFireMode.Auto, model = GcModel.Rifle, sound = GcSound.Rifle,
            damage = 24, headMult = 2f, armourPen = 0.25f, rpm = 680, mag = 30, reserve = 150, reloadTactical = 1.9f, reloadEmpty = 2.5f,
            hipSpread = 2.6f, adsSpread = 0.35f, bloomPerShot = 0.32f, bloomMax = 3.5f, bloomRecover = 7f, recoilUp = 0.55f, recoilSide = 0.25f, recoilRecover = 9f, kick = 0.35f,
            adsZoom = 0.8f, adsTime = 0.22f, falloffStart = 30, falloffEnd = 85, falloffMin = 0.65f, suppression = 0.12f, moveMult = 0.95f, tracer = bullet, shake = 0.12f, defaultOptic = OpticKind.RedDot });
        Add(new WeaponDef { id = WeaponId.BattleRifle, name = "Halberd BR-3", blurb = "Battle rifle. Three-round bursts that reach.", slot = GcSlot.Primary, mode = GcFireMode.Burst, model = GcModel.BattleRifle, sound = GcSound.Carbine,
            damage = 31, headMult = 2.2f, armourPen = 0.35f, rpm = 950, burst = 3, burstGap = 0.3f, mag = 36, reserve = 144, reloadTactical = 2.1f, reloadEmpty = 2.7f,
            hipSpread = 2.4f, adsSpread = 0.22f, bloomPerShot = 0.25f, bloomMax = 2.5f, bloomRecover = 8f, recoilUp = 0.7f, recoilSide = 0.18f, recoilRecover = 10f, kick = 0.45f,
            adsZoom = 0.7f, adsTime = 0.25f, falloffStart = 50, falloffEnd = 120, falloffMin = 0.7f, suppression = 0.14f, moveMult = 0.93f, tracer = bullet, shake = 0.15f, defaultOptic = OpticKind.Holo });
        Add(new WeaponDef { id = WeaponId.Smg, name = "Wasp SMG-9", blurb = "Submachine gun. Fast, light, close range.", slot = GcSlot.Primary, mode = GcFireMode.Auto, model = GcModel.Smg, sound = GcSound.Smg,
            damage = 17, headMult = 1.6f, armourPen = 0.1f, rpm = 920, mag = 40, reserve = 200, reloadTactical = 1.6f, reloadEmpty = 2.0f,
            hipSpread = 2.0f, adsSpread = 0.7f, bloomPerShot = 0.22f, bloomMax = 3f, bloomRecover = 9f, recoilUp = 0.35f, recoilSide = 0.3f, recoilRecover = 12f, kick = 0.2f,
            adsZoom = 0.85f, adsTime = 0.15f, falloffStart = 12, falloffEnd = 40, falloffMin = 0.5f, suppression = 0.08f, moveMult = 1.06f, swapTime = 0.35f, tracer = bullet, tracerEvery = 4, shake = 0.08f });
        Add(new WeaponDef { id = WeaponId.Shotgun, name = "Breacher SG-12", blurb = "Pump shotgun. Nine pellets; loads a shell at a time.", slot = GcSlot.Primary, mode = GcFireMode.Pump, model = GcModel.Shotgun, sound = GcSound.Shotgun,
            damage = 15, pellets = 9, headMult = 1.4f, armourPen = 0.05f, rpm = 72, mag = 7, reserve = 35, reloadTactical = 0.5f, reloadEmpty = 0.9f, shellReload = true,
            hipSpread = 4.2f, adsSpread = 3.2f, bloomPerShot = 0f, bloomMax = 0f, recoilUp = 3.2f, recoilSide = 0.6f, recoilRecover = 10f, kick = 1.2f,
            adsZoom = 0.88f, adsTime = 0.2f, falloffStart = 8, falloffEnd = 28, falloffMin = 0.25f, suppression = 0.2f, moveMult = 1f, tracer = bullet, tracerEvery = 3, flash = 1.6f, shake = 0.35f });
        Add(new WeaponDef { id = WeaponId.Dmr, name = "Longreach DMR-5", blurb = "Marksman rifle. Semi-auto, scoped, punishing headshots.", slot = GcSlot.Primary, mode = GcFireMode.Semi, model = GcModel.Dmr, sound = GcSound.Rifle,
            damage = 52, headMult = 2.2f, armourPen = 0.45f, rpm = 260, mag = 15, reserve = 75, reloadTactical = 2.2f, reloadEmpty = 2.8f,
            hipSpread = 3.5f, adsSpread = 0.08f, bloomPerShot = 0.9f, bloomMax = 3f, bloomRecover = 5f, recoilUp = 1.6f, recoilSide = 0.35f, recoilRecover = 8f, kick = 0.7f,
            adsZoom = 0.3f, adsTime = 0.3f, scoped = true, falloffStart = 90, falloffEnd = 220, falloffMin = 0.75f, suppression = 0.2f, moveMult = 0.93f, tracer = bullet, tracerEvery = 1, shake = 0.18f, defaultOptic = OpticKind.Scope4x });
        Add(new WeaponDef { id = WeaponId.Sniper, name = "Farsight SR-50", blurb = "Bolt sniper. Heavy round with travel time and drop. Hold Shift to steady.", slot = GcSlot.Primary, mode = GcFireMode.Bolt, model = GcModel.Sniper, sound = GcSound.Sniper,
            damage = 115, headMult = 2.6f, armourPen = 0.7f, rpm = 48, mag = 5, reserve = 30, reloadTactical = 2.8f, reloadEmpty = 3.4f,
            hipSpread = 6f, adsSpread = 0.02f, bloomPerShot = 0f, recoilUp = 4f, recoilSide = 0.8f, recoilRecover = 6f, kick = 1.6f,
            adsZoom = 0.15f, adsTime = 0.42f, scoped = true, falloffStart = 300, falloffEnd = 600, falloffMin = 0.85f, range = 900, suppression = 0.4f, moveMult = 0.9f,
            speed = 820f, gravity = 9.8f, tracer = new Color(1f, 0.9f, 0.7f), tracerEvery = 1, flash = 1.5f, shake = 0.3f, defaultOptic = OpticKind.Scope8x });
        Add(new WeaponDef { id = WeaponId.Lmg, name = "Anvil LMG-80", blurb = "Light machine gun. A hundred-round box; brace it (bipod, prone) to tame it.", slot = GcSlot.Primary, mode = GcFireMode.Auto, model = GcModel.Lmg, sound = GcSound.Lmg,
            damage = 26, headMult = 1.8f, armourPen = 0.35f, rpm = 760, mag = 100, reserve = 300, reloadTactical = 4.6f, reloadEmpty = 5.4f,
            hipSpread = 3.8f, adsSpread = 0.6f, bloomPerShot = 0.18f, bloomMax = 4.5f, bloomRecover = 4f, recoilUp = 0.6f, recoilSide = 0.4f, recoilRecover = 7f, kick = 0.4f,
            adsZoom = 0.75f, adsTime = 0.38f, falloffStart = 40, falloffEnd = 110, falloffMin = 0.7f, suppression = 0.28f, moveMult = 0.84f, swapTime = 0.7f, tracer = bullet, tracerEvery = 2, flash = 1.2f, shake = 0.14f });
        Add(new WeaponDef { id = WeaponId.RocketLauncher, name = "Hammerhead RL", blurb = "Rocket launcher. Dumb-fire from the hip; aim at a vehicle to lock on and it guides.", slot = GcSlot.Heavy, mode = GcFireMode.Launcher, model = GcModel.Rocket, sound = GcSound.Rocket, damageKind = GcDamage.Explosive,
            damage = 90, headMult = 1.5f, armourPen = 0.85f, rpm = 60, mag = 1, reserve = 5, reloadTactical = 3.2f, reloadEmpty = 3.2f, splashRadius = 4.5f, splashDamage = 140,
            hipSpread = 1.5f, adsSpread = 0.2f, bloomPerShot = 0f, recoilUp = 3f, recoilSide = 0.6f, recoilRecover = 5f, kick = 1.4f,
            adsZoom = 0.6f, adsTime = 0.4f, speed = 75f, gravity = 0.6f, lockOn = true, lockTime = 1.2f, turnRate = 70f, range = 500, suppression = 0.6f, moveMult = 0.86f, swapTime = 0.8f,
            attachable = false, tracer = new Color(1f, 0.6f, 0.25f), tracerEvery = 999, flash = 2.2f, shake = 0.5f });
        Add(new WeaponDef { id = WeaponId.GrenadeLauncher, name = "Thumper GL-40", blurb = "Six-shot grenade launcher. Lobbed rounds, bounce once, then burst.", slot = GcSlot.Heavy, mode = GcFireMode.Semi, model = GcModel.Thumper, sound = GcSound.Thump, damageKind = GcDamage.Explosive,
            damage = 60, armourPen = 0.5f, rpm = 110, mag = 6, reserve = 18, reloadTactical = 0.6f, reloadEmpty = 0.9f, shellReload = true, splashRadius = 4f, splashDamage = 95,
            hipSpread = 1.2f, adsSpread = 0.4f, recoilUp = 2f, recoilSide = 0.4f, recoilRecover = 6f, kick = 0.9f,
            adsZoom = 0.8f, adsTime = 0.25f, speed = 42f, gravity = 9.8f, fuse = 2.5f, range = 200, suppression = 0.4f, moveMult = 0.92f, attachable = false, tracerEvery = 999, flash = 1.1f, shake = 0.25f });
        Add(new WeaponDef { id = WeaponId.PlasmaRifle, name = "Sunspot PR-2", blurb = "Plasma rifle. No magazine: it heats up, strips shields, and locks out when it overheats.", slot = GcSlot.Primary, mode = GcFireMode.Auto, model = GcModel.Plasma, sound = GcSound.Plasma, damageKind = GcDamage.Energy,
            damage = 21, headMult = 1.6f, armourPen = 0.45f, shieldMult = 1.8f, rpm = 520, mag = 1, reserve = 0, heatPerShot = 0.06f, coolRate = 0.5f, overheatLock = 2.2f,
            hipSpread = 2.2f, adsSpread = 0.5f, bloomPerShot = 0.2f, bloomMax = 2.5f, bloomRecover = 6f, recoilUp = 0.3f, recoilSide = 0.15f, recoilRecover = 10f, kick = 0.25f,
            adsZoom = 0.8f, adsTime = 0.22f, speed = 140f, falloffStart = 40, falloffEnd = 90, falloffMin = 0.7f, range = 300, suppression = 0.14f, moveMult = 0.97f,
            attachable = true, tracer = new Color(0.4f, 1.6f, 2.4f), tracerEvery = 1, flash = 1f, shake = 0.08f });
        Add(new WeaponDef { id = WeaponId.BeamLance, name = "Lancet beam", blurb = "Continuous beam. Melts what it touches up close; heat builds while held.", slot = GcSlot.Primary, mode = GcFireMode.Beam, model = GcModel.Beam, sound = GcSound.Beam, damageKind = GcDamage.Energy,
            damage = 120, headMult = 1.3f, armourPen = 0.55f, shieldMult = 1.5f, rpm = 600, mag = 1, reserve = 0, heatPerShot = 0.32f, coolRate = 0.4f, overheatLock = 2.6f,   // beam: damage and heat are PER SECOND
            hipSpread = 0.6f, adsSpread = 0.15f, recoilUp = 0f, recoilSide = 0f, kick = 0.05f, adsZoom = 0.82f, adsTime = 0.24f,
            falloffStart = 25, falloffEnd = 60, falloffMin = 0.4f, range = 70, suppression = 0.3f, moveMult = 0.92f, attachable = false, tracer = new Color(2.4f, 0.6f, 2.2f), flash = 0.6f, shake = 0.04f });
        Add(new WeaponDef { id = WeaponId.Sidearm, name = "Warden P-10", blurb = "Sidearm. Quick to draw, reliable.", slot = GcSlot.Secondary, mode = GcFireMode.Semi, model = GcModel.Pistol, sound = GcSound.Pistol,
            damage = 30, headMult = 2f, armourPen = 0.15f, rpm = 420, mag = 12, reserve = 72, reloadTactical = 1.25f, reloadEmpty = 1.6f,
            hipSpread = 1.8f, adsSpread = 0.4f, bloomPerShot = 0.5f, bloomMax = 3f, bloomRecover = 8f, recoilUp = 1.1f, recoilSide = 0.3f, recoilRecover = 12f, kick = 0.4f,
            adsZoom = 0.88f, adsTime = 0.14f, falloffStart = 15, falloffEnd = 45, falloffMin = 0.55f, suppression = 0.06f, moveMult = 1.08f, swapTime = 0.3f, tracerEvery = 999, shake = 0.08f });
        Add(new WeaponDef { id = WeaponId.MachinePistol, name = "Hornet MP-4", blurb = "Machine pistol. A sidearm that empties itself in two seconds.", slot = GcSlot.Secondary, mode = GcFireMode.Auto, model = GcModel.MachinePistol, sound = GcSound.Smg,
            damage = 14, headMult = 1.6f, armourPen = 0.05f, rpm = 1050, mag = 22, reserve = 110, reloadTactical = 1.4f, reloadEmpty = 1.7f,
            hipSpread = 2.6f, adsSpread = 1f, bloomPerShot = 0.25f, bloomMax = 3.5f, bloomRecover = 9f, recoilUp = 0.45f, recoilSide = 0.45f, recoilRecover = 12f, kick = 0.2f,
            adsZoom = 0.88f, adsTime = 0.14f, falloffStart = 10, falloffEnd = 30, falloffMin = 0.5f, suppression = 0.06f, moveMult = 1.08f, swapTime = 0.3f, tracerEvery = 999, shake = 0.06f, attachable = false });
        Add(new WeaponDef { id = WeaponId.Knife, name = "Cutlass blade", blurb = "Melee. A quick slash; from behind, a takedown.", slot = GcSlot.Melee, mode = GcFireMode.Melee, model = GcModel.Knife, sound = GcSound.Melee, damageKind = GcDamage.Melee,
            damage = 75, headMult = 1f, armourPen = 0.5f, rpm = 110, range = 2.4f, attachable = false, shake = 0.15f });

        // Throwables (count lives in the loadout; damage on the blast).
        Add(new WeaponDef { id = WeaponId.FragGrenade, name = "Frag grenade", blurb = "Cook it (hold), throw it, 6 m of shrapnel.", slot = GcSlot.Throwable, mode = GcFireMode.Throw, model = GcModel.Grenade, sound = GcSound.Throw, damageKind = GcDamage.Explosive,
            damage = 0, splashRadius = 7f, splashDamage = 170, armourPen = 0.4f, speed = 19f, gravity = 9.8f, fuse = 3.2f, bounce = true, attachable = false, suppression = 0.7f, shake = 0.6f });
        Add(new WeaponDef { id = WeaponId.SmokeGrenade, name = "Smoke grenade", blurb = "A wall of smoke for 25 s: blocks sight (AI can't see through).", slot = GcSlot.Throwable, mode = GcFireMode.Throw, model = GcModel.Grenade, sound = GcSound.Throw,
            damage = 0, splashRadius = 7f, speed = 19f, gravity = 9.8f, fuse = 1.5f, bounce = true, attachable = false });
        Add(new WeaponDef { id = WeaponId.EmpGrenade, name = "EMP grenade", blurb = "Strips shields and stuns vehicles, turrets and drones for 6 s.", slot = GcSlot.Throwable, mode = GcFireMode.Throw, model = GcModel.Grenade, sound = GcSound.Throw, damageKind = GcDamage.Emp,
            damage = 0, splashRadius = 8f, splashDamage = 12, speed = 19f, gravity = 9.8f, fuse = 1.8f, bounce = true, attachable = false, shake = 0.2f });
        Add(new WeaponDef { id = WeaponId.IncendiaryGrenade, name = "Incendiary grenade", blurb = "Burns a 4 m patch for 10 s. Denies ground.", slot = GcSlot.Throwable, mode = GcFireMode.Throw, model = GcModel.Grenade, sound = GcSound.Throw, damageKind = GcDamage.Fire,
            damage = 0, splashRadius = 4.5f, splashDamage = 28, speed = 19f, gravity = 9.8f, fuse = 2f, bounce = true, attachable = false });
        Add(new WeaponDef { id = WeaponId.ImpactGrenade, name = "Impact grenade", blurb = "Bursts on contact. Smaller blast, no waiting.", slot = GcSlot.Throwable, mode = GcFireMode.Throw, model = GcModel.Grenade, sound = GcSound.Throw, damageKind = GcDamage.Explosive,
            damage = 0, splashRadius = 4.5f, splashDamage = 130, armourPen = 0.4f, speed = 22f, gravity = 9.8f, fuse = 0f, attachable = false, suppression = 0.6f, shake = 0.5f });

        // Mounted guns (static turrets, sentries) and ordnance.
        Add(new WeaponDef { id = WeaponId.TurretMg, name = "Bastion HMG", slot = GcSlot.Mounted, mode = GcFireMode.Auto, model = GcModel.Lmg, sound = GcSound.HeavyMg,
            damage = 34, headMult = 1.6f, armourPen = 0.5f, rpm = 620, mag = 1, heatPerShot = 0.012f, coolRate = 0.35f, overheatLock = 3f, hipSpread = 0.9f, adsSpread = 0.5f, bloomPerShot = 0.08f, bloomMax = 2f, bloomRecover = 3f,
            recoilUp = 0.25f, recoilSide = 0.2f, recoilRecover = 8f, kick = 0.4f, falloffStart = 80, falloffEnd = 200, falloffMin = 0.7f, range = 500, suppression = 0.4f, tracerEvery = 2, flash = 1.6f, shake = 0.18f, attachable = false });
        Add(new WeaponDef { id = WeaponId.TurretFlak, name = "Skyrake flak", slot = GcSlot.Mounted, mode = GcFireMode.Auto, model = GcModel.Lmg, sound = GcSound.Flak, damageKind = GcDamage.Explosive,
            damage = 40, armourPen = 0.5f, rpm = 300, mag = 1, heatPerShot = 0.02f, coolRate = 0.3f, overheatLock = 3f, hipSpread = 0.8f, adsSpread = 0.6f, splashRadius = 3.5f, splashDamage = 45,
            recoilUp = 0.3f, recoilSide = 0.2f, kick = 0.5f, speed = 420f, fuse = 1.6f, range = 700, suppression = 0.5f, tracer = new Color(1f, 0.85f, 0.4f), tracerEvery = 1, flash = 1.8f, shake = 0.2f, attachable = false });
        Add(new WeaponDef { id = WeaponId.TurretArtillery, name = "Longbow howitzer", slot = GcSlot.Mounted, mode = GcFireMode.Launcher, model = GcModel.Rocket, sound = GcSound.Cannon, damageKind = GcDamage.Explosive,
            damage = 120, armourPen = 0.8f, rpm = 10, mag = 1, heatPerShot = 0.34f, coolRate = 0.12f, overheatLock = 4f, hipSpread = 0.5f, adsSpread = 0.5f, splashRadius = 9f, splashDamage = 260,
            recoilUp = 2f, kick = 2f, speed = 95f, gravity = 9.8f, range = 900, suppression = 1f, flash = 3f, shake = 0.8f, attachable = false });
        Add(new WeaponDef { id = WeaponId.SentryMg, name = "Picket sentry MG", slot = GcSlot.Mounted, mode = GcFireMode.Auto, model = GcModel.Lmg, sound = GcSound.Lmg,
            damage = 18, armourPen = 0.25f, rpm = 520, mag = 150, reserve = 0, reloadTactical = 3f, reloadEmpty = 3f, hipSpread = 1.4f, adsSpread = 1.4f, range = 70, falloffStart = 40, falloffEnd = 70, suppression = 0.25f, tracerEvery = 2, attachable = false });
        Add(new WeaponDef { id = WeaponId.SentryRocket, name = "Picket sentry launcher", slot = GcSlot.Mounted, mode = GcFireMode.Launcher, model = GcModel.Rocket, sound = GcSound.Rocket, damageKind = GcDamage.Explosive,
            damage = 70, armourPen = 0.85f, rpm = 20, mag = 8, reserve = 0, splashRadius = 3.5f, splashDamage = 100, hipSpread = 0.6f, adsSpread = 0.6f, speed = 65f, gravity = 0.4f, lockOn = true, turnRate = 60f, range = 120, attachable = false, tracerEvery = 999, flash = 2f });
        Add(new WeaponDef { id = WeaponId.SentryFlak, name = "Picket sentry flak", slot = GcSlot.Mounted, mode = GcFireMode.Auto, model = GcModel.Lmg, sound = GcSound.Flak, damageKind = GcDamage.Explosive,
            damage = 25, armourPen = 0.4f, rpm = 240, mag = 60, reserve = 0, splashRadius = 3f, splashDamage = 30, hipSpread = 1f, adsSpread = 1f, speed = 380f, fuse = 0.6f, range = 220, tracer = new Color(1f, 0.85f, 0.4f), tracerEvery = 1, attachable = false });
        Add(new WeaponDef { id = WeaponId.UnderbarrelGl, name = "Underbarrel launcher", slot = GcSlot.Heavy, mode = GcFireMode.Semi, model = GcModel.None, sound = GcSound.Thump, damageKind = GcDamage.Explosive,
            damage = 50, armourPen = 0.5f, mag = 1, reserve = 3, splashRadius = 3.5f, splashDamage = 85, speed = 38f, gravity = 9.8f, fuse = 2.5f, attachable = false, tracerEvery = 999, shake = 0.25f });
        Add(new WeaponDef { id = WeaponId.OrbitalShell, name = "Orbital strike", slot = GcSlot.Mounted, mode = GcFireMode.Launcher, damageKind = GcDamage.Explosive, damage = 600, armourPen = 1f, splashRadius = 16f, splashDamage = 900, speed = 300f, attachable = false, shake = 1.4f });
        Add(new WeaponDef { id = WeaponId.ArtilleryShell, name = "Artillery barrage", slot = GcSlot.Mounted, mode = GcFireMode.Launcher, damageKind = GcDamage.Explosive, damage = 150, armourPen = 0.8f, splashRadius = 7f, splashDamage = 220, speed = 160f, attachable = false, shake = 0.6f });
        Add(new WeaponDef { id = WeaponId.ClusterBomblet, name = "Cluster bomb", slot = GcSlot.Mounted, mode = GcFireMode.Launcher, damageKind = GcDamage.Explosive, damage = 70, armourPen = 0.6f, splashRadius = 5f, splashDamage = 140, speed = 60f, attachable = false, shake = 0.4f });
        Add(new WeaponDef { id = WeaponId.OrbitalLaser, name = "Orbital lance", slot = GcSlot.Mounted, mode = GcFireMode.Beam, damageKind = GcDamage.Energy, damage = 380, armourPen = 1f, splashRadius = 4f, attachable = false });
        Add(new WeaponDef { id = WeaponId.Mine, name = "Mine", slot = GcSlot.Mounted, mode = GcFireMode.Launcher, damageKind = GcDamage.Explosive, damage = 0, armourPen = 0.9f, splashRadius = 4f, splashDamage = 200, attachable = false, shake = 0.5f });
        Add(new WeaponDef { id = WeaponId.Explosion, name = "Explosion", slot = GcSlot.Mounted, mode = GcFireMode.Launcher, damageKind = GcDamage.Explosive, attachable = false });
    }

    /// One line per hand weapon: the report's stat sheet.
    public static string StatSheet()
    {
        var sb = new System.Text.StringBuilder();
        foreach (var w in All)
        {
            if (w.slot == GcSlot.Mounted) continue;
            sb.Append(w.name).Append(" [").Append(w.id).Append("] ").Append(w.mode).Append(": ");
            if (w.mode == GcFireMode.Throw) sb.Append($"blast {w.splashDamage:0} r{w.splashRadius:0.#} m fuse {w.fuse:0.#} s");
            else
            {
                sb.Append(w.pellets > 1 ? $"{w.pellets}x{w.damage:0}" : $"{w.damage:0}").Append(w.mode == GcFireMode.Beam ? "/s" : "");
                sb.Append($" head x{w.headMult:0.#} {w.rpm:0} rpm");
                if (w.UsesHeat) sb.Append($" heat {w.heatPerShot:0.###}/{(w.mode == GcFireMode.Beam ? "s" : "shot")} cool {w.coolRate:0.##}/s");
                else if (w.mode != GcFireMode.Melee) sb.Append($" mag {w.mag}+{w.reserve} reload {w.reloadTactical:0.#}/{w.reloadEmpty:0.#} s");
                if (w.splashRadius > 0) sb.Append($" splash {w.splashDamage:0} r{w.splashRadius:0.#}");
                sb.Append(w.speed > 0 ? $" {w.speed:0} m/s" : " hitscan");
                sb.Append($" falloff {w.falloffStart:0}-{w.falloffEnd:0} m to x{w.falloffMin:0.##} pen {w.armourPen:0.##}");
            }
            sb.Append('\n');
        }
        return sb.ToString();
    }
}
