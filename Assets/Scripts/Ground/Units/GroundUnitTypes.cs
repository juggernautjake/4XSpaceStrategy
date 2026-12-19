using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// GROUND UNIT KINDS, BODY PLANS AND MODEL PARTS (2026-12-18, docs/battle-theatres.md §2 and §6 A2)
//
// "Please keep working on the assets and stuff for the space game. Think through the space battles and
//  ground battles..." [Jacob, 2026-12-18]
//
// battle-theatres §2 lists the ground assets still missing: "Infantry by kit (light, medium, heavy,
// sealed, powered armour) and by species silhouette. Vehicles by chassis: wheeled, tracked, hover,
// walker/mech, spider legs. Artillery, AA, transports, drop pods, dropships. Squad banners in faction
// colour for the far LOD." This file names all of them; GroundUnitModels builds them.
//
// A model is a list of PARTS (hull, turret, barrel, wheels, treads, legs ...), each its own mesh with a
// pivot, so GroundUnitRig can turn a turret or swing a leg. Infantry are one mesh per POSE (stand, walk A
// and B, aim, prone) that the rig flip-books. Every model also has a single-mesh low-poly LOD1 and a squad
// banner for the far LOD. None of this is saved.
// ============================================================================================

/// Every ground unit model the game draws. Appending is safe; nothing is serialized.
public enum GroundUnitKind
{
    Infantry,
    ScoutCar,        // wheeled, 4 wheels, light gun
    Apc,             // wheeled, 6 wheels, small turret
    Tank,            // tracked, turret + barrel
    HoverTank,       // skirt and lift fans
    Walker,          // two-legged mech, arm guns
    Spider,          // six-legged walker
    Artillery,       // towed field gun on a split trail
    AntiAir,         // tracked, quad cannon + radar
    TroopTransport,  // eight-wheeled armoured truck with a rear ramp
    DropPod,         // closed, as it falls
    DropPodOpen,     // landed, petals open
    Dropship,        // landed, tilting engine pods, rear ramp
}

/// Infantry armour (ground-warfare-design §9: "armour (light, medium, heavy, sealed, powered)").
public enum InfantryKit { Light, Medium, Heavy, Sealed, Powered }

/// What the soldier carries.
public enum InfantryWeapon { Rifle, HeavyGun, Launcher, None }   // None (G6): arms in the rifle hold, no gun drawn (a separate weapon model is held)

/// The flip-book frames.
public enum InfantryPose { Stand, WalkA, WalkB, Aim, Prone }

/// Species silhouettes. Each species maps to one (BodyPlans.For).
public enum BodyPlan { Humanoid, Insectoid, Avian, Reptilian, Aquatic, Fallback }

/// What a part does, so the rig knows how to move it.
public enum PartRole { Body, Turret, Barrel, Wheel, TreadTop, TreadBottom, Fan, HoverBody, Hip, Knee, Arm, Radar, Engine, Ramp, Petal, Static }

public static class BodyPlans
{
    /// The silhouette of a SpeciesDatabase index. Terrans humanoid; Aquarii finned swimmers (Species.aquatic,
    /// they cross deep water: BattlefieldTerrainRules.AquaticSwimCost); Pyrothians heavy-tailed and crystal-
    /// backed; Cryithn burrowing six-limbed insectoids; Sylvans tall, long-legged and leaf-crested.
    /// Any other index (a future species) gets the fallback.
    public static BodyPlan For(int species)
    {
        var all = SpeciesDatabase.All;
        if (species >= 0 && species < all.Count && all[species].aquatic) return BodyPlan.Aquatic;
        switch (species)
        {
            case 0: return BodyPlan.Humanoid;
            case 2: return BodyPlan.Reptilian;
            case 3: return BodyPlan.Insectoid;
            case 4: return BodyPlan.Avian;
            default: return BodyPlan.Fallback;
        }
    }

    public static bool MultiLegged(BodyPlan p) => p == BodyPlan.Insectoid;

    public static readonly InfantryKit[] Kits = { InfantryKit.Light, InfantryKit.Medium, InfantryKit.Heavy, InfantryKit.Sealed, InfantryKit.Powered };
    public static readonly InfantryPose[] Poses = { InfantryPose.Stand, InfantryPose.WalkA, InfantryPose.WalkB, InfantryPose.Aim, InfantryPose.Prone };
}

/// One piece of a model: its own mesh, hung under `parent` (index into parts, -1 = the model root) at a
/// rest position / rotation. `side` is -1 / +1 for left / right pieces (wheels, legs), `index` orders them.
public sealed class UnitPart
{
    public string name;
    public PartRole role;
    public int parent = -1;
    public Vector3 pos;
    public Quaternion rot = Quaternion.identity;
    public Mesh mesh;
    public int side;
    public int index;
}

/// A finished, cached model. Shared: never edit its meshes.
public sealed class GroundUnitModel
{
    public string key;
    public string label;
    public GroundUnitKind kind;
    public readonly List<UnitPart> parts = new List<UnitPart>();
    /// Infantry only: one full mesh per InfantryPose (index = (int)pose). parts then holds a single Body part
    /// whose mesh is poses[Stand].
    public Mesh[] poses;
    /// The low-poly LOD1, all parts in their rest pose in one mesh.
    public Mesh lod1;
    /// The far-LOD squad banner for this unit's class.
    public Mesh banner;
    /// Size, for spacing and labels: footprint radius and height (metres).
    public float radius, height;
    /// Rig tuning: wheel radius, tread link pitch, stride length (metres), hover height.
    public float wheelRadius = 0.5f, treadPitch = 0.4f, stride = 1.4f, hoverHeight = 0f;
    /// Ramp hinge angles (degrees about X; the plate runs back along -Z), the barrel's resting elevation
    /// (artillery stands raised), and the engines' resting tilt (dropship).
    public float rampOpenDeg, rampClosedDeg, restElevation, engineRestTilt;
    /// Infantry only (G6 direct control): per pose, the frame of the held weapon (origin = trigger grip,
    /// +Z along the barrel), of the head, and of the left shoulder, in model space (scale included).
    public Matrix4x4[] weaponFrames, headFrames, shoulderFrames;

    public UnitPart Find(PartRole role)
    {
        foreach (var p in parts) if (p.role == role) return p;
        return null;
    }
}
