using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// DRIVABLE VEHICLES — the catalogue: every kind, its handling, armour, seats and weapons (2026-12-18)
//
// Jacob: "we need fully drivable controlable mechs and tanks and flying vehicles and boats and underwater
// ships and stuff like that." Feel target: the vehicle play of the big shooters (weighty tanks, bouncy
// buggies, hovering gunships, arcade jets, planing boats, subs on sonar) in our own designs and names.
//
// This file is the one table: VehicleKind -> VehicleSpec (mover, speeds, armour by facing, seats, and
// each seat's weapons). VehicleBase reads it; VehicleKindModels draws each kind (reusing the A2
// VehicleModels where one exists); VehicleCatalog.Spawn puts one on the field and DrivableRegistry.Factory
// spawns any kind by name. Units: metres, seconds, m/s, degrees. Armour is the fraction of damage a face
// stops (0..0.9) before the round's armour-pierce is taken off it (VehicleBase.TakeDamage).
// ============================================================================================

public enum VehicleKind
{
    Tank, Buggy, Apc, HoverTank, Mech, Spider, Artillery,       // land
    Gunship, Jet, Dropship, Drone,                              // air
    PatrolBoat, Hovercraft, LandingCraft,                       // sea
    AttackSub, MiniSub, Crawler,                                // under water
}

public enum VehicleMover { Tracked, Wheeled, Hover, Biped, Spider, Heli, Jet, Boat, Sub }
public enum VehicleSpecial { None, Smoke, Hop, Dash, JumpJets, Deploy, Flares, Sonar, Ramp, SelfDestruct, TroopDrop }
public enum WeaponKind { Cannon, MachineGun, Autocannon, Rockets, Missile, Torpedo, DepthCharge, Beam, Shell }
/// Where a weapon fires from: along a Barrel part (turret lag matters), straight ahead from the hull, or
/// from a point on the hull straight at the aim point (pintle guns, launch tubes).
public enum WeaponMount { Barrel, Body, Free }

public sealed class WeaponSpec
{
    public string name;
    public WeaponKind kind;
    public float damage;          // per hit (Beam: per second)
    public float ap;              // armour pierce, 0..1
    public float splash;          // blast radius, metres (0 = none)
    public float speed;           // muzzle speed
    public float gravity = 1f;    // x 9.81
    public float interval;        // between shots
    public int magazine = 1;
    public float reload;          // to refill the magazine
    public float spread;          // degrees (cone half-angle)
    public float range = 1000f;
    public float life = 5f;
    public float lockTime;        // > 0: locks a target and homes on it
    public float homing;          // degrees per second of turn while homing
    public float shake;           // camera kick
    public float recoil;          // barrel kick (metres)
    public bool needsWater;       // torpedoes: must be in the water to fire
    public bool waterOk;          // keeps going under water (no drag)
    public float maxLaunchDepth = 9999f;   // sub missiles launch from shallow water only
    public WeaponSpec Clone() => (WeaponSpec)MemberwiseClone();
}

public sealed class SeatWeapon
{
    public WeaponSpec spec;
    public WeaponMount mount;
    /// Which Barrel part (0..), or -1 to alternate over every Barrel part.
    public int barrel;
    /// Muzzle offset in the mount's local space (Barrel part, or the hull for Body / Free).
    public Vector3 offset;
    /// Alternate the offset's x sign each shot (left / right pods).
    public bool mirror;
    public SeatWeapon(WeaponSpec s, WeaponMount m, Vector3 off, int barrel = 0, bool mirror = false) { spec = s; mount = m; offset = off; this.barrel = barrel; this.mirror = mirror; }
}

public sealed class SeatSpec
{
    public string name;
    public SeatWeapon[] weapons = new SeatWeapon[0];
    /// Turret part this seat turns (-1 none).
    public int turret = -1;
    public bool passenger;
    /// Gunner zoom on the right mouse button (seats with one weapon).
    public bool zoom;
    public Vector3 anchor;
}

public sealed class VehicleSpec
{
    public VehicleKind kind;
    public string name, role;
    public VehicleMover mover;
    public VehicleSpecial special;
    public float hp = 1000f;
    public float armFront, armSide, armRear, armTop;
    public Vector3 size = new Vector3(3f, 2.5f, 6f);   // width, height, length (collider)
    public float centreY = 1.25f;                       // collider centre above the root
    public float maxSpeed = 15f, reverseSpeed = 6f, accel = 6f, turnRate = 45f, boost = 1.3f, grip = 20f;
    public float maxSlope = 32f, fordDepth = 1.2f, hoverHeight, climbRate = 10f, ceiling = 400f, crushDepth = 9999f, draft = 0.8f;
    public float mass = 1f;                             // ramming and landing weight
    public float turretRate = 60f, minPitch = -8f, maxPitch = 20f, yawLimit = 180f;
    public bool amphibious;                             // works on the seabed (crawler)
    public float camDist = 12f, camHeight = 3f;
    public SeatSpec[] seats;

    public bool Air => mover == VehicleMover.Heli || mover == VehicleMover.Jet;
    public bool Naval => mover == VehicleMover.Boat || mover == VehicleMover.Sub || kind == VehicleKind.Hovercraft || kind == VehicleKind.Crawler;
    public bool Underwater => mover == VehicleMover.Sub || kind == VehicleKind.Crawler;
}

public static class VehicleCatalog
{
    public static readonly VehicleKind[] All = (VehicleKind[])System.Enum.GetValues(typeof(VehicleKind));
    static readonly Dictionary<VehicleKind, VehicleSpec> specs = new Dictionary<VehicleKind, VehicleSpec>();

    public static VehicleSpec Spec(VehicleKind k)
    {
        if (specs.Count == 0) Build();
        return specs[k];
    }

    // ---- weapons ------------------------------------------------------------------------------

    public static readonly WeaponSpec Cannon = new WeaponSpec { name = "120 mm cannon", kind = WeaponKind.Cannon, damage = 420, ap = 0.6f, splash = 3.5f, speed = 260, gravity = 1f, magazine = 1, reload = 3.2f, spread = 0.12f, range = 1600, life = 7, shake = 0.7f, recoil = 0.5f };
    public static readonly WeaponSpec RailCannon = new WeaponSpec { name = "Twin rail cannon", kind = WeaponKind.Cannon, damage = 300, ap = 0.7f, splash = 1.6f, speed = 520, gravity = 0.15f, interval = 0.35f, magazine = 2, reload = 3f, spread = 0.08f, range = 1800, life = 5, shake = 0.45f, recoil = 0.35f };
    public static readonly WeaponSpec TwinCannon = new WeaponSpec { name = "Twin 60 mm guns", kind = WeaponKind.Cannon, damage = 190, ap = 0.45f, splash = 2.5f, speed = 300, gravity = 0.8f, interval = 0.45f, magazine = 4, reload = 4f, spread = 0.3f, range = 1200, life = 6, shake = 0.35f, recoil = 0.3f };
    public static readonly WeaponSpec Harpoon = new WeaponSpec { name = "Harpoon cannon", kind = WeaponKind.Cannon, damage = 380, ap = 0.55f, splash = 2.5f, speed = 160, gravity = 0.3f, magazine = 1, reload = 3.5f, spread = 0.2f, range = 600, life = 6, shake = 0.5f, recoil = 0.4f, waterOk = true };
    public static readonly WeaponSpec MachineGun = new WeaponSpec { name = "Machine gun", kind = WeaponKind.MachineGun, damage = 14, ap = 0.05f, speed = 420, gravity = 0.5f, interval = 0.075f, magazine = 150, reload = 3.5f, spread = 0.7f, range = 700, life = 2.5f, shake = 0.04f };
    public static readonly WeaponSpec DartGun = new WeaponSpec { name = "Dart gun", kind = WeaponKind.MachineGun, damage = 30, ap = 0.15f, speed = 110, gravity = 0f, interval = 0.15f, magazine = 40, reload = 4f, spread = 0.6f, range = 250, life = 3f, shake = 0.05f, waterOk = true };
    public static readonly WeaponSpec Autocannon = new WeaponSpec { name = "30 mm autocannon", kind = WeaponKind.Autocannon, damage = 48, ap = 0.25f, splash = 1.5f, speed = 340, gravity = 0.6f, interval = 0.2f, magazine = 30, reload = 4f, spread = 0.35f, range = 1000, life = 4, shake = 0.14f, recoil = 0.12f };
    public static readonly WeaponSpec ArmGuns = new WeaponSpec { name = "Arm autocannons", kind = WeaponKind.Autocannon, damage = 60, ap = 0.3f, splash = 1.8f, speed = 320, gravity = 0.6f, interval = 0.16f, magazine = 40, reload = 4.5f, spread = 0.4f, range = 1000, life = 4, shake = 0.18f, recoil = 0.25f };
    public static readonly WeaponSpec NoseCannon = new WeaponSpec { name = "Nose cannon", kind = WeaponKind.Autocannon, damage = 40, ap = 0.25f, splash = 1.2f, speed = 650, gravity = 0.3f, interval = 0.06f, magazine = 120, reload = 6f, spread = 0.45f, range = 1200, life = 2.5f, shake = 0.06f };
    public static readonly WeaponSpec DroneGun = new WeaponSpec { name = "Drone gun", kind = WeaponKind.Autocannon, damage = 22, ap = 0.15f, splash = 0.8f, speed = 380, gravity = 0.5f, interval = 0.12f, magazine = 50, reload = 4f, spread = 0.5f, range = 700, life = 3, shake = 0.05f };
    public static readonly WeaponSpec Rockets = new WeaponSpec { name = "Rocket pods", kind = WeaponKind.Rockets, damage = 110, ap = 0.2f, splash = 4.5f, speed = 130, gravity = 0.2f, interval = 0.14f, magazine = 14, reload = 7f, spread = 1.3f, range = 900, life = 7, shake = 0.12f };
    public static readonly WeaponSpec Missile = new WeaponSpec { name = "Guided missiles", kind = WeaponKind.Missile, damage = 520, ap = 0.55f, splash = 4f, speed = 95, gravity = 0f, interval = 0.8f, magazine = 2, reload = 9f, range = 1400, life = 12, lockTime = 1.4f, homing = 70, shake = 0.2f };
    public static readonly WeaponSpec AirMissile = new WeaponSpec { name = "Air-to-air missiles", kind = WeaponKind.Missile, damage = 450, ap = 0.4f, splash = 5f, speed = 150, gravity = 0f, interval = 0.6f, magazine = 4, reload = 12f, range = 1800, life = 10, lockTime = 1.2f, homing = 120, shake = 0.15f };
    public static readonly WeaponSpec SubMissile = new WeaponSpec { name = "Tube-launched missiles", kind = WeaponKind.Missile, damage = 600, ap = 0.5f, splash = 6f, speed = 70, gravity = 0f, interval = 1.5f, magazine = 2, reload = 15f, range = 1800, life = 16, lockTime = 1.5f, homing = 60, shake = 0.25f, waterOk = true, maxLaunchDepth = 25f };
    public static readonly WeaponSpec Torpedo = new WeaponSpec { name = "Torpedoes", kind = WeaponKind.Torpedo, damage = 800, ap = 0.5f, splash = 7f, speed = 28, gravity = 0f, interval = 2.5f, magazine = 4, reload = 12f, range = 900, life = 34, lockTime = 2f, homing = 25, shake = 0.3f, needsWater = true, waterOk = true };
    public static readonly WeaponSpec MiniTorpedo = new WeaponSpec { name = "Mini torpedoes", kind = WeaponKind.Torpedo, damage = 320, ap = 0.4f, splash = 4f, speed = 30, gravity = 0f, interval = 1.2f, magazine = 2, reload = 8f, range = 500, life = 18, lockTime = 1.5f, homing = 35, shake = 0.15f, needsWater = true, waterOk = true };
    public static readonly WeaponSpec DepthCharge = new WeaponSpec { name = "Depth charges", kind = WeaponKind.DepthCharge, damage = 700, ap = 0.3f, splash = 14f, speed = 6, gravity = 0f, interval = 1f, magazine = 6, reload = 14f, range = 200, life = 25, shake = 0.1f, waterOk = true };
    public static readonly WeaponSpec Beam = new WeaponSpec { name = "Cutting beam", kind = WeaponKind.Beam, damage = 260, ap = 0.45f, range = 350, magazine = 0, reload = 2f, shake = 0.02f };
    public static readonly WeaponSpec Shell = new WeaponSpec { name = "155 mm howitzer", kind = WeaponKind.Shell, damage = 650, ap = 0.3f, splash = 15f, speed = 160, gravity = 1f, magazine = 1, reload = 5.5f, spread = 0.25f, range = 2500, life = 40, shake = 0.9f, recoil = 0.9f };

    static SeatWeapon W(WeaponSpec s, WeaponMount m, float x, float y, float z, int barrel = 0, bool mirror = false) => new SeatWeapon(s, m, new Vector3(x, y, z), barrel, mirror);
    static SeatSpec Seat(string name, int turret, bool zoom, Vector3 anchor, params SeatWeapon[] w) => new SeatSpec { name = name, turret = turret, zoom = zoom, anchor = anchor, weapons = w };
    static SeatSpec Passenger(int n, Vector3 anchor) => new SeatSpec { name = $"Passenger {n}", passenger = true, anchor = anchor };

    static void Add(VehicleSpec s) => specs[s.kind] = s;

    static void Build()
    {
        // ---- land ----
        Add(new VehicleSpec
        {
            kind = VehicleKind.Tank, name = "Warden heavy tank", role = "Main battle tank", mover = VehicleMover.Tracked, special = VehicleSpecial.Smoke,
            hp = 1600, armFront = 0.7f, armSide = 0.45f, armRear = 0.25f, armTop = 0.3f, size = new Vector3(3.4f, 2.8f, 6.8f), centreY = 1.4f,
            maxSpeed = 14, reverseSpeed = 6, accel = 5, turnRate = 40, boost = 1.25f, grip = 30, maxSlope = 35, fordDepth = 1.6f, mass = 6f,
            turretRate = 38, minPitch = -8, maxPitch = 20, camDist = 13, camHeight = 3.6f,
            seats = new[]
            {
                Seat("Driver / gunner", 0, false, new Vector3(-0.6f, 1.6f, 2.2f), W(Cannon, WeaponMount.Barrel, 0, 0, 4.0f), W(MachineGun, WeaponMount.Barrel, 0.28f, 0.1f, 0.9f)),
                Seat("Commander (roof gun)", -1, true, new Vector3(0.5f, 2.6f, -0.5f), W(MachineGun, WeaponMount.Free, 0.5f, 2.95f, -0.3f)),
            },
        });
        Add(new VehicleSpec
        {
            kind = VehicleKind.Buggy, name = "Jackrabbit buggy", role = "Light scout buggy", mover = VehicleMover.Wheeled, special = VehicleSpecial.Hop,
            hp = 420, armFront = 0.1f, armSide = 0.08f, armRear = 0.05f, armTop = 0.05f, size = new Vector3(2.0f, 2.0f, 4.4f), centreY = 1.0f,
            maxSpeed = 32, reverseSpeed = 9, accel = 14, turnRate = 95, boost = 1.3f, grip = 14, maxSlope = 34, fordDepth = 0.8f, mass = 1f,
            turretRate = 170, minPitch = -12, maxPitch = 40, camDist = 9, camHeight = 2.6f,
            seats = new[]
            {
                Seat("Driver", -1, false, new Vector3(-0.45f, 1.2f, -0.1f)),
                Seat("Gunner", 0, true, new Vector3(0f, 1.7f, -1.1f), W(MachineGun, WeaponMount.Barrel, 0, 0.02f, 1.25f)),
                Passenger(1, new Vector3(0.45f, 1.2f, -0.1f)),
            },
        });
        Add(new VehicleSpec
        {
            kind = VehicleKind.Apc, name = "Mule APC", role = "Armoured troop carrier", mover = VehicleMover.Wheeled, special = VehicleSpecial.TroopDrop,
            hp = 1100, armFront = 0.45f, armSide = 0.3f, armRear = 0.2f, armTop = 0.2f, size = new Vector3(2.7f, 2.6f, 6.4f), centreY = 1.4f,
            maxSpeed = 20, reverseSpeed = 7, accel = 7, turnRate = 55, grip = 20, maxSlope = 32, fordDepth = 1.4f, mass = 4f,
            turretRate = 70, minPitch = -8, maxPitch = 35, camDist = 12, camHeight = 3.4f,
            seats = new[]
            {
                Seat("Driver", -1, false, new Vector3(-0.7f, 1.8f, 1.4f)),
                Seat("Gunner", 0, false, new Vector3(0f, 2.4f, 0.5f), W(Autocannon, WeaponMount.Barrel, 0, 0, 2.0f), W(Missile, WeaponMount.Free, 0.75f, 2.75f, 0.4f)),
                Passenger(1, new Vector3(-0.6f, 1.5f, -1.5f)), Passenger(2, new Vector3(0.6f, 1.5f, -1.5f)),
                Passenger(3, new Vector3(-0.6f, 1.5f, -2.4f)), Passenger(4, new Vector3(0.6f, 1.5f, -2.4f)),
            },
        });
        Add(new VehicleSpec
        {
            kind = VehicleKind.HoverTank, name = "Skate hover tank", role = "Hover tank (strafes, crosses water)", mover = VehicleMover.Hover, special = VehicleSpecial.Dash,
            hp = 1000, armFront = 0.45f, armSide = 0.3f, armRear = 0.2f, armTop = 0.25f, size = new Vector3(3.2f, 2.0f, 6.4f), centreY = 1.1f,
            maxSpeed = 22, reverseSpeed = 12, accel = 9, turnRate = 55, boost = 1.35f, grip = 1.1f, maxSlope = 30, fordDepth = 9999f, hoverHeight = 0.5f, mass = 3f,
            turretRate = 85, minPitch = -10, maxPitch = 25, camDist = 12, camHeight = 3.2f,
            seats = new[]
            {
                Seat("Pilot / gunner", 0, false, new Vector3(0, 1.5f, 1.0f), W(RailCannon, WeaponMount.Barrel, 0.22f, 0, 2.6f, 0, true), W(Rockets, WeaponMount.Free, 0, 1.9f, -0.6f)),
            },
        });
        Add(new VehicleSpec
        {
            kind = VehicleKind.Mech, name = "Ironstride mech", role = "Bipedal mech (jump jets, stomp)", mover = VehicleMover.Biped, special = VehicleSpecial.JumpJets,
            hp = 1800, armFront = 0.5f, armSide = 0.4f, armRear = 0.3f, armTop = 0.3f, size = new Vector3(3.2f, 7.0f, 2.6f), centreY = 3.5f,
            maxSpeed = 9, reverseSpeed = 4, accel = 4, turnRate = 45, boost = 1.35f, grip = 40, maxSlope = 40, fordDepth = 3.2f, mass = 8f,
            turretRate = 95, minPitch = -25, maxPitch = 35, yawLimit = 110, camDist = 16, camHeight = 7.5f,
            seats = new[]
            {
                Seat("Pilot", 0, false, new Vector3(0, 5.6f, 1.0f), W(ArmGuns, WeaponMount.Barrel, 0, -0.35f, 2.25f, -1), W(Rockets, WeaponMount.Free, 0, 6.5f, -1.2f, 0, true)),
            },
        });
        Add(new VehicleSpec
        {
            kind = VehicleKind.Spider, name = "Harvestman walker", role = "Six-legged walker (climbs steep slopes)", mover = VehicleMover.Spider, special = VehicleSpecial.Smoke,
            hp = 1300, armFront = 0.4f, armSide = 0.35f, armRear = 0.3f, armTop = 0.3f, size = new Vector3(5.0f, 3.0f, 5.0f), centreY = 1.6f,
            maxSpeed = 11, reverseSpeed = 6, accel = 6, turnRate = 70, boost = 1.3f, grip = 40, maxSlope = 62, fordDepth = 2.0f, mass = 5f,
            turretRate = 80, minPitch = -30, maxPitch = 35, camDist = 13, camHeight = 4f,
            seats = new[]
            {
                Seat("Pilot", 0, false, new Vector3(0, 2.2f, 0.4f), W(Beam, WeaponMount.Barrel, 0, 0, 1.9f), W(TwinCannon, WeaponMount.Barrel, 0.22f, 0, 1.85f, 0, true)),
            },
        });
        Add(new VehicleSpec
        {
            kind = VehicleKind.Artillery, name = "Longbow SP gun", role = "Self-propelled artillery (deploy, indirect fire)", mover = VehicleMover.Wheeled, special = VehicleSpecial.Deploy,
            hp = 900, armFront = 0.3f, armSide = 0.2f, armRear = 0.15f, armTop = 0.15f, size = new Vector3(2.8f, 3.0f, 7.6f), centreY = 1.5f,
            maxSpeed = 16, reverseSpeed = 6, accel = 6, turnRate = 45, grip = 22, maxSlope = 30, fordDepth = 1.2f, mass = 5f,
            turretRate = 30, minPitch = 0, maxPitch = 70, camDist = 15, camHeight = 4f,
            seats = new[]
            {
                Seat("Gunner", 0, false, new Vector3(-0.6f, 2.2f, 2.6f), W(Shell, WeaponMount.Barrel, 0, 0, 6.2f), W(MachineGun, WeaponMount.Free, 0.7f, 2.9f, 2.2f)),
            },
        });

        // ---- air ----
        Add(new VehicleSpec
        {
            kind = VehicleKind.Gunship, name = "Hornet gunship", role = "VTOL gunship (hover, strafe)", mover = VehicleMover.Heli, special = VehicleSpecial.Flares,
            hp = 1000, armFront = 0.3f, armSide = 0.25f, armRear = 0.2f, armTop = 0.2f, size = new Vector3(3.0f, 2.6f, 10.5f), centreY = 1.6f,
            maxSpeed = 45, reverseSpeed = 20, accel = 14, turnRate = 75, boost = 1.35f, climbRate = 14, ceiling = 380, mass = 3f,
            turretRate = 140, minPitch = -80, maxPitch = 12, camDist = 18, camHeight = 4.5f,
            seats = new[]
            {
                Seat("Pilot", -1, false, new Vector3(0, 2.2f, 2.6f), W(Rockets, WeaponMount.Body, 2.3f, 1.35f, 1.2f, 0, true), W(Missile, WeaponMount.Body, 2.3f, 1.05f, 0.4f, 0, true)),
                Seat("Gunner (chin gun)", 0, true, new Vector3(0, 1.6f, 3.6f), W(Autocannon, WeaponMount.Barrel, 0, 0, 1.4f)),
                Passenger(1, new Vector3(-0.5f, 1.6f, -0.6f)), Passenger(2, new Vector3(0.5f, 1.6f, -0.6f)),
            },
        });
        Add(new VehicleSpec
        {
            kind = VehicleKind.Jet, name = "Swiftlance fighter", role = "Jet fighter (mouse-aim arcade flight)", mover = VehicleMover.Jet, special = VehicleSpecial.Flares,
            hp = 600, armFront = 0.15f, armSide = 0.1f, armRear = 0.1f, armTop = 0.1f, size = new Vector3(9.0f, 2.4f, 13.5f), centreY = 0f,
            maxSpeed = 140, reverseSpeed = 45, accel = 28, turnRate = 75, boost = 1.45f, climbRate = 0, ceiling = 650, mass = 2f,
            camDist = 24, camHeight = 5f,
            seats = new[]
            {
                Seat("Pilot", -1, false, new Vector3(0, 0.6f, 2.8f), W(NoseCannon, WeaponMount.Body, 0.45f, -0.1f, 7.2f, 0, true), W(AirMissile, WeaponMount.Body, 2.6f, -0.55f, 0.5f, 0, true)),
            },
        });
        Add(new VehicleSpec
        {
            kind = VehicleKind.Dropship, name = "Heron dropship", role = "Transport dropship (carries a squad)", mover = VehicleMover.Heli, special = VehicleSpecial.TroopDrop,
            hp = 1600, armFront = 0.35f, armSide = 0.3f, armRear = 0.25f, armTop = 0.25f, size = new Vector3(4.0f, 3.2f, 14.5f), centreY = 3.2f,
            maxSpeed = 38, reverseSpeed = 15, accel = 9, turnRate = 45, boost = 1.3f, climbRate = 10, ceiling = 350, mass = 6f,
            camDist = 26, camHeight = 7f,
            seats = new[]
            {
                Seat("Pilot", -1, false, new Vector3(0, 4.0f, 6.0f)),
                Seat("Door gunner", -1, true, new Vector3(1.6f, 3.4f, 1.5f), W(MachineGun, WeaponMount.Free, 2.1f, 3.4f, 1.5f)),
                Passenger(1, new Vector3(-0.7f, 2.6f, 0f)), Passenger(2, new Vector3(0.7f, 2.6f, 0f)), Passenger(3, new Vector3(-0.7f, 2.6f, -1.5f)),
                Passenger(4, new Vector3(0.7f, 2.6f, -1.5f)), Passenger(5, new Vector3(-0.7f, 2.6f, -3f)), Passenger(6, new Vector3(0.7f, 2.6f, -3f)),
            },
        });
        Add(new VehicleSpec
        {
            kind = VehicleKind.Drone, name = "Gnat attack drone", role = "Attack drone (fast, fragile, self-destruct)", mover = VehicleMover.Heli, special = VehicleSpecial.SelfDestruct,
            hp = 220, armFront = 0.05f, armSide = 0.05f, armRear = 0.05f, armTop = 0.05f, size = new Vector3(2.0f, 0.7f, 2.0f), centreY = 0.35f,
            maxSpeed = 34, reverseSpeed = 20, accel = 22, turnRate = 160, boost = 1.35f, climbRate = 16, ceiling = 300, mass = 0.3f,
            turretRate = 200, minPitch = -80, maxPitch = 20, camDist = 6.5f, camHeight = 1.6f,
            seats = new[]
            {
                Seat("Operator", 0, false, new Vector3(0, 0.3f, 0), W(DroneGun, WeaponMount.Barrel, 0, 0, 0.6f), W(Rockets, WeaponMount.Body, 0.6f, 0.1f, 0.4f, 0, true)),
            },
        });

        // ---- sea ----
        Add(new VehicleSpec
        {
            kind = VehicleKind.PatrolBoat, name = "Marlin patrol boat", role = "Patrol boat (planing hull)", mover = VehicleMover.Boat, special = VehicleSpecial.Smoke,
            hp = 900, armFront = 0.2f, armSide = 0.15f, armRear = 0.1f, armTop = 0.15f, size = new Vector3(3.4f, 3.0f, 12f), centreY = 0.8f,
            maxSpeed = 26, reverseSpeed = 6, accel = 7, turnRate = 45, boost = 1.3f, grip = 3f, draft = 0.9f, mass = 3f,
            turretRate = 120, minPitch = -10, maxPitch = 45, camDist = 17, camHeight = 4.5f,
            seats = new[]
            {
                Seat("Helm", -1, false, new Vector3(0, 2.4f, 0.4f), W(Missile, WeaponMount.Free, 0, 3.0f, -1.2f, 0, true), W(DepthCharge, WeaponMount.Free, 0, 0.6f, -6.2f)),
                Seat("Bow gunner", 0, true, new Vector3(0, 1.8f, 3.6f), W(MachineGun, WeaponMount.Barrel, 0, 0.02f, 1.25f)),
                Seat("Stern gunner", 1, true, new Vector3(0, 1.8f, -4.2f), W(MachineGun, WeaponMount.Barrel, 0, 0.02f, 1.25f, 1)),
            },
        });
        Add(new VehicleSpec
        {
            kind = VehicleKind.Hovercraft, name = "Skimcat hovercraft", role = "Hovercraft (land and sea)", mover = VehicleMover.Hover, special = VehicleSpecial.Smoke,
            hp = 800, armFront = 0.2f, armSide = 0.15f, armRear = 0.1f, armTop = 0.1f, size = new Vector3(5.0f, 2.6f, 9.0f), centreY = 1.3f,
            maxSpeed = 30, reverseSpeed = 8, accel = 9, turnRate = 55, boost = 1.3f, grip = 0.55f, maxSlope = 22, fordDepth = 9999f, hoverHeight = 0.6f, mass = 3f,
            turretRate = 120, minPitch = -10, maxPitch = 40, camDist = 15, camHeight = 4f,
            seats = new[]
            {
                Seat("Driver", -1, false, new Vector3(0, 2.2f, 1.6f), W(Rockets, WeaponMount.Free, 1.5f, 2.0f, 1.2f, 0, true)),
                Seat("Gunner", 0, true, new Vector3(0, 2.6f, 0.2f), W(MachineGun, WeaponMount.Barrel, 0, 0.02f, 1.25f)),
                Passenger(1, new Vector3(-1f, 1.6f, -1f)), Passenger(2, new Vector3(1f, 1.6f, -1f)),
            },
        });
        Add(new VehicleSpec
        {
            kind = VehicleKind.LandingCraft, name = "Beachmaster landing craft", role = "Landing craft (beach, ramp, troops)", mover = VehicleMover.Boat, special = VehicleSpecial.Ramp,
            hp = 1000, armFront = 0.3f, armSide = 0.25f, armRear = 0.2f, armTop = 0.2f, size = new Vector3(5.0f, 3.0f, 13f), centreY = 1.0f,
            maxSpeed = 12, reverseSpeed = 4, accel = 3, turnRate = 30, boost = 1.25f, grip = 2.5f, draft = 0.6f, mass = 5f,
            turretRate = 110, minPitch = -10, maxPitch = 45, camDist = 18, camHeight = 5f,
            seats = new[]
            {
                Seat("Coxswain", -1, false, new Vector3(0, 3.2f, -4.6f)),
                Seat("Gunner", 0, true, new Vector3(0, 4.0f, -4.6f), W(MachineGun, WeaponMount.Barrel, 0, 0.02f, 1.25f)),
                Passenger(1, new Vector3(-1.2f, 1.0f, 2f)), Passenger(2, new Vector3(1.2f, 1.0f, 2f)), Passenger(3, new Vector3(-1.2f, 1.0f, 0f)),
                Passenger(4, new Vector3(1.2f, 1.0f, 0f)), Passenger(5, new Vector3(-1.2f, 1.0f, -2f)), Passenger(6, new Vector3(1.2f, 1.0f, -2f)),
            },
        });

        // ---- under water ----
        Add(new VehicleSpec
        {
            kind = VehicleKind.AttackSub, name = "Barracuda attack sub", role = "Attack submarine (ballast, sonar, torpedoes)", mover = VehicleMover.Sub, special = VehicleSpecial.Sonar,
            hp = 1500, armFront = 0.35f, armSide = 0.3f, armRear = 0.25f, armTop = 0.3f, size = new Vector3(3.6f, 3.6f, 22f), centreY = 0f,
            maxSpeed = 14, reverseSpeed = 5, accel = 2.5f, turnRate = 18, boost = 1.3f, grip = 6f, climbRate = 4, crushDepth = 260, draft = 1.2f, mass = 10f,
            camDist = 30, camHeight = 6f,
            seats = new[]
            {
                Seat("Captain", -1, false, new Vector3(0, 2.4f, 2f), W(Torpedo, WeaponMount.Body, 0.8f, -0.4f, 10.8f, 0, true), W(SubMissile, WeaponMount.Body, 0, 2.9f, 1.5f)),
                Passenger(1, new Vector3(0, 0.5f, -2f)),
            },
        });
        Add(new VehicleSpec
        {
            kind = VehicleKind.MiniSub, name = "Remora mini-sub", role = "Mini-sub / diver scooter", mover = VehicleMover.Sub, special = VehicleSpecial.Sonar,
            hp = 500, armFront = 0.2f, armSide = 0.15f, armRear = 0.1f, armTop = 0.15f, size = new Vector3(2.6f, 1.8f, 4.6f), centreY = 0f,
            maxSpeed = 12, reverseSpeed = 5, accel = 6, turnRate = 70, boost = 1.35f, grip = 8f, climbRate = 6, crushDepth = 90, draft = 0.5f, mass = 1f,
            camDist = 8, camHeight = 2f,
            seats = new[]
            {
                Seat("Pilot", -1, false, new Vector3(0, 0.3f, 0.8f), W(MiniTorpedo, WeaponMount.Body, 1.1f, -0.3f, 1.6f, 0, true), W(DartGun, WeaponMount.Body, 0, -0.6f, 2.3f)),
                Passenger(1, new Vector3(0, 0.3f, -0.6f)),
            },
        });
        Add(new VehicleSpec
        {
            kind = VehicleKind.Crawler, name = "Hermit seabed crawler", role = "Seabed crawler (tracks on the sea floor)", mover = VehicleMover.Tracked, special = VehicleSpecial.Sonar,
            hp = 1400, armFront = 0.5f, armSide = 0.4f, armRear = 0.3f, armTop = 0.35f, size = new Vector3(3.6f, 3.2f, 6.0f), centreY = 1.5f,
            maxSpeed = 7, reverseSpeed = 4, accel = 3, turnRate = 35, boost = 1.25f, grip = 30, maxSlope = 45, fordDepth = 99999f, amphibious = true, crushDepth = 2000, mass = 6f,
            turretRate = 50, minPitch = -15, maxPitch = 50, camDist = 12, camHeight = 4f,
            seats = new[]
            {
                Seat("Driver / gunner", 0, false, new Vector3(0, 2.2f, 1f), W(Harpoon, WeaponMount.Barrel, 0, 0, 2.6f), W(Torpedo, WeaponMount.Free, 0, 2.6f, 1.2f)),
            },
        });
    }

    // ---- spawning -----------------------------------------------------------------------------

    public static Color TeamColour(int team)
    {
        if (team == 0) return FactionManager.Player != null ? FactionManager.Player.color : new Color(0.22f, 0.45f, 0.95f);
        if (team == 1) return new Color(0.92f, 0.26f, 0.20f);
        return new Color(0.3f, 0.8f, 0.35f);
    }

    /// Put a vehicle of `kind` on the field at a world position (its root: wheels / keel / hull centre per
    /// kind), facing `yaw`. Team 0 = the player's side, 1 = the enemy.
    public static VehicleBase Spawn(VehicleKind kind, Vector3 pos, float yaw, int team, Transform parent = null, int species = -1)
    {
        var spec = Spec(kind);
        var model = VehicleKindModels.Get(kind, species);
        Color tint = TeamColour(team);
        var rig = GroundUnitModels.Spawn(model, parent, pos, Quaternion.Euler(0f, yaw, 0f), tint, SpawnLod.Standalone);
        rig.useUnscaledTime = true;
        rig.idleScan = false;
        rig.demo = false;
        rig.rampOpen = false;
        rig.gameObject.name = spec.name;
        var v = rig.gameObject.AddComponent<VehicleBase>();
        v.Init(spec, rig, team, tint);
        return v;
    }

    /// The kind whose enum name or display name matches `name` (case-insensitive; a word of it is enough).
    public static bool TryParse(string name, out VehicleKind kind)
    {
        kind = VehicleKind.Tank;
        if (string.IsNullOrEmpty(name)) return false;
        string n = name.Trim().ToLowerInvariant();
        foreach (var k in All)
            if (k.ToString().ToLowerInvariant() == n) { kind = k; return true; }
        foreach (var k in All)
        {
            var s = Spec(k);
            if (s.name.ToLowerInvariant().Contains(n) || s.role.ToLowerInvariant().Contains(n) || k.ToString().ToLowerInvariant().Contains(n)) { kind = k; return true; }
        }
        return false;
    }

    /// DrivableRegistry.Factory: any kind by name, at a world position, on the player's team, ground- or
    /// water-snapped for its kind (air kinds 30 m up). Parented under the open battlefield if there is one.
    public static IDrivable SpawnByName(string name, Vector3 pos)
    {
        if (!TryParse(name, out var k)) { Debug.LogWarning($"[Vehicles] no vehicle kind called '{name}'."); return null; }
        var parent = BattlefieldViewer.Instance != null ? BattlefieldViewer.Instance.transform : null;
        return Spawn(k, VehicleWorld.SpawnHeight(Spec(k), pos), 0f, 0, parent);
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void InstallFactory()
    {
        DrivableRegistry.Factory = SpawnByName;
    }
}
