using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// SPACE BATTLE TYPES — modes, crafts, hulls, weapons and subsystems of the space battle sandbox (2026-12-18)
//
// Jacob: "I want it so that we can do little test battles and stuff in the different settings and
// contexts. I want to be able to have space battles and space station takeovers and underwater battles and
// land battles... fully drivable controllable ... flying vehicles..."
//
// Feel target: arcade starfighter dogfights and capital-ship assaults (our own designs and names). Every
// number a craft flies or fights with lives here, in one table, so balance is one file:
//   SbHullSpec    flight (speeds, turn rates, drift grip), hull, shield, ammo, collision size
//   SbWeaponSpec  damage (vs shield / hull / subsystem), speed, range, rate, heat, lock-on, homing, look
//   SbSubKind     what a capital part does when it is shot off (shield generators, engines, turrets, hangar,
//                 bridge, reactor, point defence)
// Blue names / red names are our own: Kestrel / Shrike starfighters, Anvil / Grudge bombers, Needle / Wisp
// interceptors, Warden / Brute gunboats, the Vanguard-class cruiser Resolute / the Dominus-class Iron Verdict.
// ============================================================================================
public enum SpaceBattleMode { Dogfight, Fleet, Escort, Asteroids, Siege }
public enum SpaceCraft { Starfighter, Bomber, Interceptor, Gunboat, Capital, BoardingCraft }
public enum SbHull { Fighter, Bomber, Interceptor, Gunboat, Capital, Frigate, Freighter, Station, MiningRig, BoardingCraft }
public enum SbWeaponKind { Laser, Ion, Cannon, Missile, Torpedo, Flak, PointDefence, Battery, Lance }
public enum SbSubKind { ShieldGen, Engine, Turret, Hangar, Bridge, Reactor, PointDefence }
public enum SbOrder { Free, AttackMyTarget, CoverMe, Regroup, Subsystems }

/// The player's controls for one step (or an AI's).
public struct SbControl
{
    public float pitch, yaw, roll;      // -1..1 (pitch + = nose up, yaw + = right, roll + = right wing down)
    public float throttle;              // 0..1 target
    public bool boost, drift;
    public bool fire1, fire2, fire2Down, flare;
    public Vector3 aimPoint;            // capital: where the batteries aim (world); zero = forward
    public bool hasAim;
}

public sealed class SbWeaponSpec
{
    public string name;
    public SbWeaponKind kind;
    public float damage, shieldMult = 1f, hullMult = 1f, subMult = 1f;
    public float speed, range, interval;    // m/s, metres, seconds between shots (all mounts together)
    public float heat;                      // per shot; 0 = no heat
    public int ammo = -1;                   // -1 = endless
    public float lockTime, lockCone = 14f;  // seconds to lock, cone degrees
    public float turnRate;                  // deg/s (homing rounds)
    public float splash;                    // metres
    public float spread;                    // degrees
    public float arc = 180f;                // turret traverse half-angle about its side (deg)
    public Color colour = Color.white;
    public float size = 1f, length = 8f;    // look: glow size, streak length (m)
    public bool Homing => turnRate > 0f;
    public bool Guided => lockTime > 0f;
}

public sealed class SbHullSpec
{
    public SbHull hull;
    public string blueName, redName, role;
    public float length, radius;            // metres; radius = collision / shield bubble for small craft
    public float maxSpeed, boostSpeed, minSpeed, accel;
    public float pitchRate, yawRate, rollRate, grip;
    public float hp, shield, shieldRegen, shieldDelay;
    public float boostSeconds = 4f;
    public int flares;
    public bool capital;
    public float spinal;                    // spinal lance damage (0 = none)
    public string Name(int team) => team == 0 ? blueName : redName;
}

public static class SbSpecs
{
    static Dictionary<SbHull, SbHullSpec> hulls;

    public static SbHullSpec Hull(SbHull h)
    {
        if (hulls == null) Build();
        return hulls[h];
    }

    public static SbHull HullOf(SpaceCraft c)
    {
        switch (c)
        {
            case SpaceCraft.Bomber: return SbHull.Bomber;
            case SpaceCraft.Interceptor: return SbHull.Interceptor;
            case SpaceCraft.Gunboat: return SbHull.Gunboat;
            case SpaceCraft.Capital: return SbHull.Capital;
            case SpaceCraft.BoardingCraft: return SbHull.BoardingCraft;
            default: return SbHull.Fighter;
        }
    }

    // ---- weapons ----------------------------------------------------------------------------------
    static readonly Color Red = new Color(1.6f, 0.25f, 0.18f), Green = new Color(0.35f, 1.6f, 0.45f), Blue = new Color(0.4f, 0.8f, 2f);
    public static Color BoltColour(int team) => team == 0 ? Green : Red;

    public static readonly SbWeaponSpec Laser = new SbWeaponSpec { name = "Twin lasers", kind = SbWeaponKind.Laser, damage = 9f, speed = 950f, range = 1300f, interval = 0.11f, heat = 0.045f, spread = 0.35f, size = 1.4f, length = 14f };
    public static readonly SbWeaponSpec RapidLaser = new SbWeaponSpec { name = "Rapid lasers", kind = SbWeaponKind.Laser, damage = 6f, speed = 1050f, range = 1200f, interval = 0.07f, heat = 0.035f, spread = 0.5f, size = 1.1f, length = 11f };
    public static readonly SbWeaponSpec HeavyLaser = new SbWeaponSpec { name = "Heavy cannon", kind = SbWeaponKind.Cannon, damage = 26f, hullMult = 1.3f, subMult = 1.4f, speed = 800f, range = 1500f, interval = 0.32f, heat = 0.09f, spread = 0.25f, size = 2.6f, length = 20f };
    public static readonly SbWeaponSpec Ion = new SbWeaponSpec { name = "Ion cannon", kind = SbWeaponKind.Ion, damage = 22f, shieldMult = 3.2f, hullMult = 0.25f, subMult = 0.8f, speed = 700f, range = 1400f, interval = 0.55f, heat = 0.12f, spread = 0.3f, size = 3f, length = 10f, colour = new Color(0.5f, 1.2f, 2.4f) };
    public static readonly SbWeaponSpec Missile = new SbWeaponSpec { name = "Seeker missiles", kind = SbWeaponKind.Missile, damage = 70f, speed = 420f, range = 2200f, interval = 0.8f, ammo = 6, lockTime = 1.4f, lockCone = 16f, turnRate = 120f, splash = 14f, size = 2.2f, length = 6f, colour = new Color(2f, 1.4f, 0.7f) };
    public static readonly SbWeaponSpec Torpedo = new SbWeaponSpec { name = "Breacher torpedoes", kind = SbWeaponKind.Torpedo, damage = 260f, shieldMult = 0.5f, hullMult = 1.4f, subMult = 2.2f, speed = 260f, range = 2600f, interval = 1.6f, ammo = 8, lockTime = 2.0f, lockCone = 12f, turnRate = 35f, splash = 30f, size = 4.5f, length = 9f, colour = new Color(2.4f, 0.8f, 2f) };
    public static readonly SbWeaponSpec Rockets = new SbWeaponSpec { name = "Rocket pods", kind = SbWeaponKind.Missile, damage = 34f, speed = 520f, range = 1600f, interval = 0.25f, ammo = 16, turnRate = 0f, splash = 10f, spread = 1.2f, size = 1.8f, length = 5f, colour = new Color(2f, 1.2f, 0.5f) };
    // capital fittings
    public static readonly SbWeaponSpec Battery = new SbWeaponSpec { name = "Broadside battery", kind = SbWeaponKind.Battery, damage = 60f, hullMult = 1.2f, subMult = 1.5f, speed = 1100f, range = 3600f, interval = 1.1f, spread = 0.35f, arc = 95f, size = 5f, length = 40f, colour = new Color(2.2f, 1.6f, 0.6f) };
    public static readonly SbWeaponSpec PointDefence = new SbWeaponSpec { name = "Point defence", kind = SbWeaponKind.PointDefence, damage = 4f, speed = 1600f, range = 700f, interval = 0.09f, spread = 2.5f, arc = 180f, size = 0.8f, length = 9f, colour = new Color(2.2f, 1.9f, 1f) };
    public static readonly SbWeaponSpec Flak = new SbWeaponSpec { name = "Flak battery", kind = SbWeaponKind.Flak, damage = 16f, speed = 700f, range = 1300f, interval = 0.4f, splash = 40f, spread = 2f, arc = 180f, size = 1.5f, length = 8f, colour = new Color(2.2f, 1.3f, 0.5f) };
    public static readonly SbWeaponSpec Lance = new SbWeaponSpec { name = "Spinal lance", kind = SbWeaponKind.Lance, damage = 1400f, shieldMult = 1f, hullMult = 1f, subMult = 1.6f, speed = 0f, range = 5000f, interval = 9f, size = 14f, colour = new Color(1.2f, 1.8f, 3.2f) };

    static void Build()
    {
        hulls = new Dictionary<SbHull, SbHullSpec>();
        Add(new SbHullSpec { hull = SbHull.Fighter, blueName = "Kestrel starfighter", redName = "Shrike starfighter", role = "all-round dogfighter",
            length = 11f, radius = 6f, maxSpeed = 165f, boostSpeed = 300f, minSpeed = 25f, accel = 95f, pitchRate = 95f, yawRate = 70f, rollRate = 220f, grip = 3.2f,
            hp = 120f, shield = 80f, shieldRegen = 18f, shieldDelay = 3f, flares = 4, boostSeconds = 4f });
        Add(new SbHullSpec { hull = SbHull.Bomber, blueName = "Anvil bomber", redName = "Grudge bomber", role = "torpedoes vs capital ships",
            length = 17f, radius = 8.5f, maxSpeed = 120f, boostSpeed = 210f, minSpeed = 20f, accel = 60f, pitchRate = 55f, yawRate = 42f, rollRate = 120f, grip = 2.4f,
            hp = 260f, shield = 160f, shieldRegen = 14f, shieldDelay = 4f, flares = 6, boostSeconds = 3f });
        Add(new SbHullSpec { hull = SbHull.Interceptor, blueName = "Needle interceptor", redName = "Wisp interceptor", role = "fast, fragile hunter",
            length = 8f, radius = 4.5f, maxSpeed = 205f, boostSpeed = 360f, minSpeed = 35f, accel = 140f, pitchRate = 125f, yawRate = 95f, rollRate = 300f, grip = 3.6f,
            hp = 80f, shield = 40f, shieldRegen = 22f, shieldDelay = 2.5f, flares = 3, boostSeconds = 5f });
        Add(new SbHullSpec { hull = SbHull.Gunboat, blueName = "Warden gunboat", redName = "Brute gunboat", role = "heavy guns and ion vs shields",
            length = 24f, radius = 12f, maxSpeed = 105f, boostSpeed = 170f, minSpeed = 10f, accel = 45f, pitchRate = 42f, yawRate = 34f, rollRate = 80f, grip = 2f,
            hp = 520f, shield = 320f, shieldRegen = 20f, shieldDelay = 4f, flares = 8, boostSeconds = 3f });
        Add(new SbHullSpec { hull = SbHull.BoardingCraft, blueName = "Breacher pod", redName = "Breacher pod", role = "armoured boarding craft",
            length = 15f, radius = 7.5f, maxSpeed = 140f, boostSpeed = 240f, minSpeed = 0f, accel = 70f, pitchRate = 65f, yawRate = 50f, rollRate = 140f, grip = 3f,
            hp = 600f, shield = 200f, shieldRegen = 12f, shieldDelay = 4f, flares = 8, boostSeconds = 5f });
        Add(new SbHullSpec { hull = SbHull.Capital, blueName = "Vanguard-class cruiser", redName = "Dominus-class cruiser", role = "broadsides, point defence, spinal lance, hangar",
            length = 420f, radius = 38f, maxSpeed = 32f, boostSpeed = 48f, minSpeed = 0f, accel = 6f, pitchRate = 4f, yawRate = 6f, rollRate = 5f, grip = 1.5f,
            hp = 16000f, shield = 9000f, shieldRegen = 90f, shieldDelay = 6f, capital = true, spinal = 1400f });
        Add(new SbHullSpec { hull = SbHull.Frigate, blueName = "Lantern-class frigate", redName = "Fang-class frigate", role = "escort: flak and point defence",
            length = 180f, radius = 22f, maxSpeed = 45f, boostSpeed = 60f, minSpeed = 0f, accel = 9f, pitchRate = 8f, yawRate = 11f, rollRate = 9f, grip = 1.5f,
            hp = 5200f, shield = 2600f, shieldRegen = 50f, shieldDelay = 6f, capital = true });
        Add(new SbHullSpec { hull = SbHull.Freighter, blueName = "Tallow hauler", redName = "Tallow hauler", role = "convoy freighter",
            length = 95f, radius = 16f, maxSpeed = 42f, boostSpeed = 42f, minSpeed = 0f, accel = 5f, pitchRate = 6f, yawRate = 7f, rollRate = 5f, grip = 1.5f,
            hp = 2600f, shield = 900f, shieldRegen = 15f, shieldDelay = 8f, capital = true });
        Add(new SbHullSpec { hull = SbHull.Station, blueName = "Halcyon Station", redName = "Bastion Kor", role = "fortress: shields, batteries, hangars",
            length = 640f, radius = 120f, maxSpeed = 0f, boostSpeed = 0f, minSpeed = 0f, accel = 0f, pitchRate = 0f, yawRate = 0f, rollRate = 0f, grip = 1f,
            hp = 60000f, shield = 20000f, shieldRegen = 120f, shieldDelay = 8f, capital = true });
        Add(new SbHullSpec { hull = SbHull.MiningRig, blueName = "Deepcut Rig", redName = "Deepcut Rig", role = "mining station in the field",
            length = 260f, radius = 60f, maxSpeed = 0f, boostSpeed = 0f, minSpeed = 0f, accel = 0f, pitchRate = 0f, yawRate = 0f, rollRate = 0f, grip = 1f,
            hp = 12000f, shield = 5000f, shieldRegen = 60f, shieldDelay = 8f, capital = true });
    }

    static void Add(SbHullSpec s) => hulls[s.hull] = s;
}
