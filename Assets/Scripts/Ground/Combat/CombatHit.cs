using UnityEngine;

// ============================================================================================
// COMBAT HIT — the one damage record of the ground fight (2026-12-18, G6 direct control)
//
// Jacob: "Please work on the models for the ground units. Like, work on the weapons and controls and all
// of that. Should feel like helldivers or halo or call of duty or battle field or battlefront."
//
// Every bullet, pellet, beam tick, blast, fire tick, EMP pulse, knife and repair is one CombatHit handed
// to whatever it struck: a soldier (Combatant.TakeHit), a deployable, a static turret or any IDrivable
// (TakeDamage). Armour is applied by the receiver: effective armour = armour x (1 - armourPen).
// MERGED with the vehicle work's CombatHit (point, normal, damage, armourPierce, team, explosive, radius):
// one struct; armourPen is an alias of armourPierce (0..1 on both sides). Vehicles raise their impacts
// through CombatEvents.Hit (VehicleWorld.cs); GcWorld turns those into soldier / deployable damage.
// ============================================================================================
public enum GcDamage { Bullet, Explosive, Energy, Fire, Emp, Melee, Crush, Repair, Heal }

/// What a round struck, for the impact effect and sound.
public enum GcSurface { None, Dirt, Rock, Sand, Snow, Vegetation, Water, Metal, Concrete, Flesh, Shield, Lava }

public struct CombatHit
{
    public float damage;          // health points (for Repair / Heal: points restored)
    public GcDamage kind;
    public float armourPierce;    // 0..1: share of the target's armour ignored (vehicle armour is 0..1 too)
    public float armourPen { get => armourPierce; set => armourPierce = value; }
    public bool explosive;        // a blast (vehicles: splash); set for GcDamage.Explosive too
    public float radius;          // blast radius in metres (0 = a direct hit)
    public Vector3 point, normal, dir;
    public int team;              // the attacker's side (-1 = nobody: the world)
    public Combatant source;      // may be null (turrets, call-ins, hazards)
    public WeaponId weapon;
    public bool headshot;         // also "weak point" on a drivable
    public float emp;             // seconds of EMP stun
    public float suppression;     // 0..1 of fear the hit adds
    public float force;           // m/s of shove (deaths: how hard the body is thrown)
    public float distance;        // metres the round travelled (falloff already applied)

    public static CombatHit Make(float damage, GcDamage kind, Vector3 point, Vector3 dir, int team, Combatant src, WeaponId w)
        => new CombatHit { damage = damage, kind = kind, point = point, dir = dir, normal = -dir, team = team, source = src, weapon = w };
}
