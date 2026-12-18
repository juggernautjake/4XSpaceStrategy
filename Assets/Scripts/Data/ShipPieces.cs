using UnityEngine;

// ============================================================================================
// SHIP PIECES (2026-12-14, designer pieces pass; plan dev-requests/planning/2026-12-14-designer-3d-plan.md)
//
// What each lattice piece IS, for the designer palette and the piece meshes (Visual/ShipModelGen/ShipPieceKit):
//
//   * PaletteCategory — the designer's palette tabs (Hull/Structure, Wings & Fins, Weapons, Defence,
//     Propulsion, Power, Sensors, Bays & Utility, Control). Read from the ComponentDef, never stored, so a
//     category change never touches a save.
//   * PieceArch — the piece's visual archetype (which mini-mesh it gets): a kinetic barrel is not a beam
//     lens is not a missile pod; a chemical bell is not an ion grid. From the component id first (every
//     shipped id is named here), then its kind / family, so a block added later still gets a sensible look.
//   * Rotation helpers for ShipDesignPart.rot (yaw bits 0-1 clockwise seen from above, pitch bits 2-3 nose-up,
//     bit 4 the keel reflection flag): the piece's forward vector, how much of a drive's push goes along the
//     keel, and the rot of a MIRRORED copy (a true mirror image: MirrorRot / MirrorPieceRot).
//   * Hull plate SHAPES for the 3D lattice (ShipDesignPart.shape 17..20: slope, half, corner, inner corner;
//     21..45 since the 2026-12-14 hull shapes pass), appended after the v3 plan-shape codes 1..16
//     (docs/ship-design-v3.md §2.1), which keep their meaning. Their geometry lives in ShipShapes.
//
// Pure data and math: safe from any thread once ShipComponents has been built on the main thread.
// ============================================================================================
public enum PaletteCategory { Hull, Wings, Weapons, Defence, Propulsion, Power, Sensors, Bays, Control }

public enum PieceArch
{
    // structure
    Frame, Plate, Strut, Spine, Bulkhead, Wing, DeltaWing, Fin,
    // guns
    Autocannon, Gauss, Coilgun, Railgun, Bombard, Laser, Ion, Plasma, Resonance, IceLaser, Xeno,
    Missile, Swarm, SeedPod, Torpedo, AmTorpedo, Hangar, HeavyDeck, Brood, SpinalRail, SpinalLance, Cracker,
    // point defence
    PdTracking, PdLaser, Flak, Pdc,
    // drives
    EngineChem, EngineNuclear, EngineElectro, EngineIon, EnginePlasma, EngineAntimatter, EngineGrav, EngineSail,
    // power
    ReactorFission, ReactorFusion, ReactorAntimatter, ReactorZpe, ReactorMagma, ReactorSupercool,
    // defence systems
    ShieldGen, ShieldCap, ShieldLumen, ShieldPhased, ShieldFilm, Cloak,
    // sensors
    SensorMast, SensorDeep, SensorArray, SensorSonar, SensorLens, Scope, DroneBay,
    // bays
    CargoBay, ContainerHold, ConstructionBay, MiningBay, CoreDrill, FactoryBay,
    // control
    ControlRoom, Bridge, CommandNet, Nexus, Cic,
    // FTL
    FtlHyper, FtlJump, FtlWarp, FtlLegacy,
    Generic
}

public static class ShipPieces
{
    // ---- 3D hull plate shapes (ShipDesignPart.shape) ----
    /// Codes 1..16 are the v3 PLAN shapes (triangle / quarter-round / 2:1 wedge, extruded through the cell).
    /// 17..20 are the lattice shapes added 2026-12-14; their orientation is the part's rot.
    public const byte ShapeCube = 0, ShapeSlope = 17, ShapeHalf = 18, ShapeCorner = 19, ShapeInnerCorner = 20;
    /// The plan triangle (v3 code 1, solid corner stern-port) offered as the "Prism" plate.
    public const byte ShapePrism = 1;
    /// The quarter-round (v3 code 5) offered as the "Round" plate.
    public const byte ShapeRound = 5;

    /// The brush shapes the designer offers for armour-class plates, in button order (2026-12-14 hull shapes:
    /// the full ShipShapes palette, grouped Blocks / Slopes / Corners / Curves / Details).
    public static readonly byte[] BrushShapes = AllBrushShapes();

    static byte[] AllBrushShapes()
    {
        var l = new System.Collections.Generic.List<byte>();
        foreach (var g in ShipShapes.Palette) l.AddRange(g);
        return l.ToArray();
    }

    /// The shape's name (ShipShapes catalogue; codes 1..16 "Prism" / "Round" / "Wedge").
    public static string ShapeName(byte s) => ShipShapes.Name(s);

    /// How much of the cube a shape fills. 2026-12-14 hull shapes: armour-class plates now weigh, cost and give
    /// hull points by it (ShipDesignStats.Of), and armour by ShipShapes.ArmourFactor.
    public static float ShapeVolume(byte s) => ShipShapes.Volume(s);

    /// A FULL cube (hides the face of the neighbour it touches).
    public static bool IsFullCube(byte s) => s == ShapeCube;

    /// The plan shape mirrored (v3 §2.1 MirrorShape): codes 1..16 come in groups of four corners c0..c3
    /// (stern-port, bow-port, bow-starboard, stern-starboard). mask bit 1 = fore-aft, 2 = port-starboard.
    /// The lattice shapes (17+) mirror through rot instead (MirrorRot), so they are returned unchanged.
    public static byte MirrorShape(byte s, int mask)
    {
        if (s < 1 || s > 16) return s;
        int baseCode = ((s - 1) / 4) * 4 + 1, c = (s - 1) % 4;
        if ((mask & 2) != 0) c = 3 - c;                       // c0 <-> c3, c1 <-> c2
        if ((mask & 1) != 0) c = c == 0 ? 1 : c == 1 ? 0 : c == 2 ? 3 : 2;   // c0 <-> c1, c2 <-> c3
        return (byte)(baseCode + c);
    }

    // ---- rotation ----
    /// The piece's forward in lattice axes (x bow, y starboard, z up): pitch first (nose-up quarter turns),
    /// then yaw (clockwise seen from above).
    public static Vector3Int Forward(int rot)
    {
        int yaw = ShipDesign.RotYaw(rot), pitch = ShipDesign.RotPitch(rot);
        int fx = 0, fz = 0;
        switch (pitch) { case 0: fx = 1; break; case 1: fz = 1; break; case 2: fx = -1; break; default: fz = -1; break; }
        int x = fx, y = 0;
        for (int i = 0; i < yaw; i++) { int nx = -y, ny = x; x = nx; y = ny; }   // bow -> starboard -> astern -> port
        return new Vector3Int(x, y, fz);
    }

    /// The piece's up in lattice axes (perpendicular to Forward): nose-up pitch tilts it toward the stern.
    /// 2026-12-14 hull shapes: then ROLL (ShipDesign.RotRoll) turns it about Forward, a quarter turn toward the
    /// piece's right each step.
    public static Vector3Int Up(int rot)
    {
        int roll = ShipDesign.RotRoll(rot);
        if (roll != 0)
        {
            Vector3Int f = Forward(rot), u = Up(rot & 15);
            for (int i = 0; i < roll; i++) u = Cross(u, f);   // up -> right (right = up × forward) -> down -> left
            return u;
        }
        int yaw = ShipDesign.RotYaw(rot), pitch = ShipDesign.RotPitch(rot);
        int ux = 0, uz = 0;
        switch (pitch) { case 0: uz = 1; break; case 1: ux = -1; break; case 2: uz = -1; break; default: ux = 1; break; }
        int x = ux, y = 0;
        for (int i = 0; i < yaw; i++) { int nx = -y, ny = x; x = nx; y = ny; }
        return new Vector3Int(x, y, uz);
    }

    static Vector3Int Cross(Vector3Int a, Vector3Int b)
        => new Vector3Int(a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x);

    /// A drive's push along the keel: 1 when its forward is the bow (exhaust astern, every drive before the
    /// lattice), 0 for a sideways / vertical / reversed drive. See LateralDrive.
    public static float AxialThrust(int rot) => Forward(rot).x > 0 ? 1f : 0f;

    /// A drive turned sideways or vertical is a MANOEUVRING thruster: it pushes nothing along the keel, but
    /// its evasion counts half again (ShipDesignStats.Of). A reversed drive (retro) only keeps its evasion.
    public static bool LateralDrive(int rot) => Forward(rot).x == 0;
    public const float LateralEvasionMult = 1.5f;

    /// The rot of a piece reflected across the designer's mirror planes (mask bit 1 X fore-aft, 2 Y
    /// port-starboard, 4 Z dorsal-ventral).
    /// 2026-12-14 designer mirror (Jacob: "it does not actually mirror the parts on the other side, but duplicates
    /// them with the same orientation"): the old rule assumed every piece is symmetric across its own keel plane,
    /// so a reflection could be written as a rotation. That is false for a corner plate (cut normal (1,1,1)) or a
    /// delta wing, and its Z rule was wrong for a piece turned to port / starboard. Now it is exact for ANY piece:
    /// with K the piece's keel reflection (local x -> -x) and S the mirror, S·R·P = (S·R·K)·(K·P). S·R·K is the
    /// rotation whose forward is S·Forward and whose up is S·Up (found among the 16 yaw/pitch codes: a reflection
    /// keeps an axis horizontal or vertical, so it is always there; rolled pieces search the roll codes too), and K·P toggles the reflection flag once per
    /// plane. Use MirrorPieceRot to also drop the flag where it changes nothing (keel-symmetric pieces).
    public static byte MirrorRot(int rot, int mask)
    {
        Vector3Int f = Forward(rot), u = Up(rot);
        bool flip = ShipDesign.RotFlip(rot);
        for (int b = 1; b <= 4; b <<= 1)
        {
            if ((mask & b) == 0) continue;
            if (b == 1) { f.x = -f.x; u.x = -u.x; }
            else if (b == 2) { f.y = -f.y; u.y = -u.y; }
            else { f.z = -f.z; u.z = -u.z; }
            flip = !flip;
        }
        for (int roll = 0; roll < 4; roll++)
            for (int c = 0; c < 16; c++)
            {
                int code = c | (roll << ShipDesign.RotRollShift);
                if (Forward(code) == f && Up(code) == u) return (byte)(code | (flip ? ShipDesign.RotFlipBit : 0));
            }
        return (byte)(rot & 15);   // unreachable: the 64 yaw / pitch / roll codes hold all 24 orientations
    }

    /// Is this piece its own mirror image across its keel plane (so the reflection flag changes nothing)? Cubes,
    /// slopes, half plates, drives (round bells), straight wings, fins and spines are; corner and inner-corner
    /// plates, delta wings and struts (the Sylvan strut branches to one side) are not. Plan shapes 1..16 mirror
    /// through their shape code (MirrorShape), so they never carry the flag.
    public static bool KeelSymmetric(ComponentDef c, byte shape)
    {
        if (c == null) return true;
        if (c.structure)
        {
            var a = ArchOf(c);
            return a != PieceArch.DeltaWing && a != PieceArch.Strut;
        }
        if (c.kind == ComponentKind.Thruster) return true;
        if (shape >= 1 && shape <= 16) return true;
        return shape == ShapeCube || shape == ShapeSlope || shape == ShapeHalf;
    }

    // (2026-12-14 hull shapes: shaped plates 17+ go through ShipShapes.Canonical in MirrorPieceRot instead: every
    // shape in the catalogue is its own mirror image under SOME rotation, so its twin needs no flag at all.)

    /// The rot of a mirror twin of a piece of `c` with this shape (MirrorRot, the reflection flag cleared where
    /// the piece is keel-symmetric so saves stay clean).
    public static byte MirrorPieceRot(ComponentDef c, byte shape, int rot, int mask)
    {
        // 2026-12-14 rotate any part: an UNTURNED system's twin stays unturned (its fitting mounts by the auto rule
        // and its arc mirrors through MirrorFacing), exactly as before systems could turn. A turned one mirrors
        // exactly, flag kept (a fitting need not be symmetric).
        if (c != null && !c.structure && c.kind != ComponentKind.Thruster && !ShipDesign.IsArmour(c))
            return rot == 0 ? (byte)0 : MirrorRot(rot, mask);
        byte r = MirrorRot(rot, mask);
        if (shape > 16 && ShipShapes.Known(shape) && (c == null || !c.structure)) return ShipShapes.Canonical(shape, r);
        if (KeelSymmetric(c, shape)) r = (byte)(r & ~ShipDesign.RotFlipBit);
        return r;
    }

    /// A weapon facing (ShipDesignPart.facing 0 auto / 1..8) reflected: Y mirrors the bearing (b -> -b), X
    /// turns it about the beam (b -> 180 - b); Z leaves a horizontal bearing alone. 0 (auto) stays auto.
    public static int MirrorFacing(int facing, int mask)
    {
        if (facing < 1 || facing > 8) return facing;
        int deg = (facing - 1) * 45;
        if ((mask & 2) != 0) deg = -deg;
        if ((mask & 1) != 0) deg = 180 - deg;
        deg = ((deg % 360) + 360) % 360;
        return deg / 45 + 1;
    }

    // ---- palette categories ----
    public static readonly PaletteCategory[] Categories =
    {
        PaletteCategory.Hull, PaletteCategory.Wings, PaletteCategory.Weapons, PaletteCategory.Defence, PaletteCategory.Propulsion,
        PaletteCategory.Power, PaletteCategory.Sensors, PaletteCategory.Bays, PaletteCategory.Control
    };

    public static string CategoryName(PaletteCategory c)
    {
        switch (c)
        {
            case PaletteCategory.Hull: return "Hull & Structure";
            case PaletteCategory.Wings: return "Wings & Fins";
            case PaletteCategory.Weapons: return "Weapons";
            case PaletteCategory.Defence: return "Defence";
            case PaletteCategory.Propulsion: return "Propulsion";
            case PaletteCategory.Power: return "Power";
            case PaletteCategory.Sensors: return "Sensors";
            case PaletteCategory.Bays: return "Bays & Utility";
            default: return "Control";
        }
    }

    public static string CategoryShort(PaletteCategory c)
    {
        switch (c)
        {
            case PaletteCategory.Hull: return "Hull";
            case PaletteCategory.Wings: return "Wings";
            case PaletteCategory.Weapons: return "Guns";
            case PaletteCategory.Defence: return "Defence";
            case PaletteCategory.Propulsion: return "Drives";
            case PaletteCategory.Power: return "Power";
            case PaletteCategory.Sensors: return "Sensors";
            case PaletteCategory.Bays: return "Bays";
            default: return "Control";
        }
    }

    public static PaletteCategory CategoryOf(ComponentDef c)
    {
        if (c == null) return PaletteCategory.Bays;
        if (c.structure)
        {
            var a = ArchOf(c);
            return a == PieceArch.Wing || a == PieceArch.DeltaWing || a == PieceArch.Fin ? PaletteCategory.Wings : PaletteCategory.Hull;
        }
        switch (c.kind)
        {
            case ComponentKind.Weapon: return PaletteCategory.Weapons;
            case ComponentKind.PointDefense: return PaletteCategory.Defence;
            case ComponentKind.Shield: return PaletteCategory.Defence;
            case ComponentKind.Armor: return c.id == ShipDesign.FrameId || c.armor <= 0f ? PaletteCategory.Hull : PaletteCategory.Defence;
            case ComponentKind.Thruster: return PaletteCategory.Propulsion;
            case ComponentKind.Power: return PaletteCategory.Power;
            case ComponentKind.Sensor: return PaletteCategory.Sensors;
            case ComponentKind.Bay: return PaletteCategory.Bays;
            case ComponentKind.Command: return PaletteCategory.Control;
            case ComponentKind.Special:
                if (c.ftlDrive > 0f) return PaletteCategory.Propulsion;
                if (c.stealth > 0f) return PaletteCategory.Defence;
                return PaletteCategory.Bays;
            default: return PaletteCategory.Bays;
        }
    }

    // ---- archetypes ----
    public static PieceArch ArchOf(string id) => ArchOf(ShipComponents.Get(id), id);
    public static PieceArch ArchOf(ComponentDef c) => ArchOf(c, c != null ? c.id : null);

    static PieceArch ArchOf(ComponentDef c, string id)
    {
        switch (id ?? "")
        {
            case ShipDesign.FrameId: return PieceArch.Frame;
            case "hull_strut": return PieceArch.Strut;
            case "hull_spine": return PieceArch.Spine;
            case "hull_bulkhead": case "hull_keel_dread": case "hull_titan_frame": return PieceArch.Bulkhead;
            case "wing_swept": return PieceArch.Wing;
            case "wing_delta": return PieceArch.DeltaWing;
            case "wing_fin": return PieceArch.Fin;
            case "autocannon": return PieceArch.Autocannon;
            case "gauss": return PieceArch.Gauss;
            case "rail_tr_coil": return PieceArch.Coilgun;
            case "railgun": return PieceArch.Railgun;
            case "bombard": return PieceArch.Bombard;
            case "laser": return PieceArch.Laser;
            case "ion": return PieceArch.Ion;
            case "plasma_cannon": return PieceArch.Plasma;
            case "py_resonance": return PieceArch.Resonance;
            case "laser_cr_ice": return PieceArch.IceLaser;
            case "xeno_mount": return PieceArch.Xeno;
            case "missile": return PieceArch.Missile;
            case "missile_swarm": return PieceArch.Swarm;
            case "sy_seedpod": return PieceArch.SeedPod;
            case "torpedo": return PieceArch.Torpedo;
            case "torpedo_am": return PieceArch.AmTorpedo;
            case "hangar": return PieceArch.Hangar;
            case "hangar_heavy": return PieceArch.HeavyDeck;
            case "hangar_aq_brood": return PieceArch.Brood;
            case "spinal_rail": return PieceArch.SpinalRail;
            case "spinal_lance": return PieceArch.SpinalLance;
            case "planetcracker": return PieceArch.Cracker;
            case "pd_tracking": return PieceArch.PdTracking;
            case "pd_laser": return PieceArch.PdLaser;
            case "pd_flak": return PieceArch.Flak;
            case "pd_pdc": return PieceArch.Pdc;
            case "thr_chem": case "thr_rocket": return PieceArch.EngineChem;
            case "thr_ntr": return PieceArch.EngineNuclear;
            case "thr_elec": return PieceArch.EngineElectro;
            case "thr_ion": return PieceArch.EngineIon;
            case "thr_plasma": return PieceArch.EnginePlasma;
            case "thr_am": return PieceArch.EngineAntimatter;
            case "thr_grav": return PieceArch.EngineGrav;
            case "thr_sy_sail": return PieceArch.EngineSail;
            case "pwr_fission": return PieceArch.ReactorFission;
            case "pwr_fusion": return PieceArch.ReactorFusion;
            case "pwr_antimatter": return PieceArch.ReactorAntimatter;
            case "pwr_zpe": case "pwr_zpe_link": return PieceArch.ReactorZpe;
            case "pwr_py_magma": return PieceArch.ReactorMagma;
            case "pwr_cr_supercool": return PieceArch.ReactorSupercool;
            case "shield_gen": return PieceArch.ShieldGen;
            case "shield_cap": return PieceArch.ShieldCap;
            case "shield_lumen": return PieceArch.ShieldLumen;
            case "shield_phased": return PieceArch.ShieldPhased;
            case "shield_aq_film": return PieceArch.ShieldFilm;
            case "phase_cloak": return PieceArch.Cloak;
            case "sensor": return PieceArch.SensorMast;
            case "sensor_deep": return PieceArch.SensorDeep;
            case "sensor_array": return PieceArch.SensorArray;
            case "sensor_aq_sonar": return PieceArch.SensorSonar;
            case "sensor_cr_lens": return PieceArch.SensorLens;
            case "science_lab": return PieceArch.Scope;
            case "scope_drone": return PieceArch.DroneBay;
            case "bay_cargo": return PieceArch.CargoBay;
            case "bay_troop": return PieceArch.CargoBay;   // 2026-12-18 ground warfare G1: a hold full of troops
            case "bay_container": return PieceArch.ContainerHold;
            case "bay_construction": return PieceArch.ConstructionBay;
            case "bay_mining": return PieceArch.MiningBay;
            case "bay_core_drill": return PieceArch.CoreDrill;
            case "bay_factory": return PieceArch.FactoryBay;
            case ShipDesign.ControlRoomId: return PieceArch.ControlRoom;
            case "command_bridge": return PieceArch.Bridge;
            case "command_net": return PieceArch.CommandNet;
            case "command_nexus": return PieceArch.Nexus;
            case "command_tr_cic": return PieceArch.Cic;
        }
        if (c == null) return PieceArch.Generic;
        if (c.ftlDrive > 0f)
            return c.ftlMethod == FtlMethod.Hyperlane ? PieceArch.FtlHyper : c.ftlMethod == FtlMethod.Jump ? PieceArch.FtlJump
                 : c.ftlMethod == FtlMethod.Warp ? PieceArch.FtlWarp : PieceArch.FtlLegacy;
        switch (c.kind)
        {
            case ComponentKind.Armor: return c.armor > 0f ? PieceArch.Plate : c.structure ? PieceArch.Strut : PieceArch.Frame;
            case ComponentKind.Weapon:
                if (c.spinal) return c.family == WeaponFamily.Energy ? PieceArch.SpinalLance : c.family == WeaponFamily.PlanetBuster ? PieceArch.Cracker : PieceArch.SpinalRail;
                switch (c.family)
                {
                    case WeaponFamily.Energy: return PieceArch.Laser;
                    case WeaponFamily.Explosive: return PieceArch.Missile;
                    case WeaponFamily.Hangar: return PieceArch.Hangar;
                    case WeaponFamily.Bombard: return PieceArch.Bombard;
                    case WeaponFamily.PlanetBuster: return PieceArch.Cracker;
                    default: return c.heavyMount ? PieceArch.Railgun : PieceArch.Autocannon;
                }
            case ComponentKind.PointDefense: return c.pd == PdType.Flak ? PieceArch.Flak : c.pd == PdType.Pdc ? PieceArch.Pdc : PieceArch.PdTracking;
            case ComponentKind.Thruster: return PieceArch.EngineChem;
            case ComponentKind.Power: return PieceArch.ReactorFission;
            case ComponentKind.Shield: return PieceArch.ShieldGen;
            case ComponentKind.Sensor: return c.sensor <= 0f ? PieceArch.Scope : PieceArch.SensorMast;
            case ComponentKind.Bay:
                if (c.mining > 0f && c.labor > 0f) return PieceArch.FactoryBay;
                if (c.mining > 0f) return PieceArch.MiningBay;
                if (c.labor > 0f) return PieceArch.ConstructionBay;
                return PieceArch.CargoBay;
            case ComponentKind.Command: return c.flagshipOnly ? PieceArch.Bridge : PieceArch.ControlRoom;
            case ComponentKind.Special: return c.stealth > 0f ? PieceArch.Cloak : PieceArch.Generic;
            default: return PieceArch.Generic;
        }
    }

    /// Is the archetype a gun / launcher / bay that has a turret, a muzzle or a launch door?
    public static bool IsWeaponArch(PieceArch a) => a >= PieceArch.Autocannon && a <= PieceArch.Pdc;
    public static bool IsEngineArch(PieceArch a) => a >= PieceArch.EngineChem && a <= PieceArch.EngineSail;
    public static bool IsHullBlock(PieceArch a) => a == PieceArch.Frame || a == PieceArch.Plate || a == PieceArch.Bulkhead;
    public static bool IsThinStructure(PieceArch a) => a == PieceArch.Strut || a == PieceArch.Spine || a == PieceArch.Wing || a == PieceArch.DeltaWing || a == PieceArch.Fin;
}
