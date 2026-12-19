using UnityEngine;

// ============================================================================================
// WEAPON EFFECT FAMILIES — one table from every weapon and part to how it looks (2026-12-18)
//
// Jacob: "Please keep working on the assets and stuff for the space game. Think through the space
// battles..." (docs/battle-theatres.md §1 "Weapon effects per family", stage A5).
//
// Combat flies eight WeaponClass mounts (Weaponry), and the Ship Designer has ~25 weapon and point-defence
// parts that are mapped onto them. The look of a shot is decided in three places — ProjectileRenderer (the
// round in flight), ExplosionRenderer.ImpactByClass (what it does to a hull) and SpaceFx (the extras added
// on 2026-12-18) — and this file is the one table that says which FAMILY a mount or a part belongs to, so a
// new part only needs a row here to look right everywhere.
//
//   family        flight (ProjectileRenderer)                 extras (SpaceFx)                  impact
//   Laser         held beam: white core + coloured glow       HEAT SHIMMER at the muzzle         energy scorch
//   Pulse         short bright bolts, fading ghost trail      —                                  energy scorch
//   Railgun       capacitor glint, needle flash, ion trail;   heavy muzzle flash + recoil (exists) kinetic, through
//                 the heaviest muzzle flash and turret recoil
//   Autocannon    rapid thin tracers in the race's tracer     —                                  kinetic sparks
//   Missile       motor + exhaust trail, weave, boost         LOCK-ON blink: the seeker lamp     fireball
//                                                             strobes red while it has a lock,
//                                                             a bracket blinks on the target
//   Torpedo       big pulsing warhead, thick slow trail       LOCK-ON as missile, bigger         big fireball
//   Plasma        breathing ball of gas, long trail           —                                  molten splash
//   Ion           jagged crackling beam core (IonCore)        ION ARCS crawl over what it hits;  energy + arcs
//                                                             an Ionized hull crackles
//   PointDefence  tracer dashes from the mount to the round   —                                  pop
//   Flak          tracer dashes, then a FLAK BURST: an         (SpaceFx.FlakBurst)               airburst
//                 orange flash in a black puff with fragments
//
// Point defence is one mount (Weaponry.PointDefence); a hull whose screen is mostly Flak Batteries
// (ShipDesignStats.pdFlak) shows its catches as flak bursts (FlakShare).
// ============================================================================================
public enum SpaceFxFamily { Laser, Pulse, Railgun, Autocannon, Missile, Torpedo, Plasma, Ion, PointDefence, Flak }

public static class SpaceFxFamilies
{
    /// Every family, in the order the showcase fires them.
    public static readonly SpaceFxFamily[] All =
    {
        SpaceFxFamily.Laser, SpaceFxFamily.Pulse, SpaceFxFamily.Railgun, SpaceFxFamily.Autocannon, SpaceFxFamily.Missile,
        SpaceFxFamily.Torpedo, SpaceFxFamily.Plasma, SpaceFxFamily.Ion, SpaceFxFamily.PointDefence, SpaceFxFamily.Flak,
    };

    /// The family a combat mount draws as. An Ion Cannon flies the beam mount but crackles (`ionizes`).
    public static SpaceFxFamily Of(WeaponInfo w)
    {
        if (w == null) return SpaceFxFamily.Pulse;
        if (w.ionizes) return SpaceFxFamily.Ion;
        switch (w.cls)
        {
            case WeaponClass.BeamLaser: return SpaceFxFamily.Laser;
            case WeaponClass.PulseLaser: return SpaceFxFamily.Pulse;
            case WeaponClass.Railgun: return SpaceFxFamily.Railgun;
            case WeaponClass.Autocannon: return SpaceFxFamily.Autocannon;
            case WeaponClass.Missile: return SpaceFxFamily.Missile;
            case WeaponClass.Torpedo: return SpaceFxFamily.Torpedo;
            case WeaponClass.PlasmaCannon: return SpaceFxFamily.Plasma;
            case WeaponClass.PointDefence: return SpaceFxFamily.PointDefence;
            default: return w.IsInstant ? SpaceFxFamily.Laser : w.IsGuided ? SpaceFxFamily.Missile : SpaceFxFamily.Pulse;
        }
    }

    /// The family a Ship Designer part (ShipComponents id) draws as. Same answers Weaponry.TemplateFor gives
    /// the mount, plus the point-defence split (flak vs tracers) the mount itself does not carry.
    public static SpaceFxFamily OfPart(string componentId)
    {
        switch (componentId)
        {
            case "laser": case "xeno_mount": case "laser_cr_ice": return SpaceFxFamily.Pulse;
            case "spinal_lance": case "py_resonance": return SpaceFxFamily.Laser;
            case "ion": return SpaceFxFamily.Ion;
            case "plasma_cannon": return SpaceFxFamily.Plasma;
            case "railgun": case "spinal_rail": case "bombard": case "gauss": case "rail_tr_coil": case "planetcracker": return SpaceFxFamily.Railgun;
            case "autocannon": return SpaceFxFamily.Autocannon;
            case "missile": case "missile_swarm": case "sy_seedpod": case "hangar": case "hangar_heavy": case "hangar_aq_brood": return SpaceFxFamily.Missile;
            case "torpedo": case "torpedo_am": return SpaceFxFamily.Torpedo;
            case "pd_flak": return SpaceFxFamily.Flak;
            case "pd_tracking": case "pd_pdc": case "pd_laser": return SpaceFxFamily.PointDefence;
        }
        var c = ShipComponents.Get(componentId);
        if (c == null) return SpaceFxFamily.Pulse;
        if (c.ionizes) return SpaceFxFamily.Ion;
        if (c.kind == ComponentKind.PointDefense) return c.pd == PdType.Flak ? SpaceFxFamily.Flak : SpaceFxFamily.PointDefence;
        switch (c.family)
        {
            case WeaponFamily.Kinetic: return c.fireRate >= 6f ? SpaceFxFamily.Autocannon : SpaceFxFamily.Railgun;
            case WeaponFamily.Energy: return componentId.Contains("plasma") ? SpaceFxFamily.Plasma : c.fireRate <= 2f ? SpaceFxFamily.Laser : SpaceFxFamily.Pulse;
            case WeaponFamily.Explosive: return c.damage >= 40f ? SpaceFxFamily.Torpedo : SpaceFxFamily.Missile;
            case WeaponFamily.Hangar: return SpaceFxFamily.Missile;
            default: return SpaceFxFamily.Pulse;
        }
    }

    /// The shared combat mount a family fires (the showcase fires these; Ion is the beam mount ionizing).
    public static WeaponInfo Mount(SpaceFxFamily f)
    {
        switch (f)
        {
            case SpaceFxFamily.Laser: return Weaponry.Beam;
            case SpaceFxFamily.Pulse: return Weaponry.Pulse;
            case SpaceFxFamily.Railgun: return Weaponry.Railgun;
            case SpaceFxFamily.Autocannon: return Weaponry.Autocannon;
            case SpaceFxFamily.Missile: return Weaponry.Missiles;
            case SpaceFxFamily.Torpedo: return Weaponry.Torpedo;
            case SpaceFxFamily.Plasma: return Weaponry.Plasma;
            case SpaceFxFamily.Ion: return IonMount;
            default: return Weaponry.PointDefence;
        }
    }

    static WeaponInfo ionMount;
    /// The beam mount as an Ion Cannon flies it (Weaponry.ParseDesignLoadout does the same per design).
    static WeaponInfo IonMount
    {
        get
        {
            if (ionMount != null) return ionMount;
            ionMount = Weaponry.Clone(Weaponry.Beam, 1f);
            ionMount.ionizes = true;
            ionMount.name = "Ion Cannon";
            ionMount.colour = Ionization.IonColour;
            return ionMount;
        }
    }

    /// Share of a hull's point defence that is Flak Batteries (0 for catalogue ships: tracers).
    public static float FlakShare(Unit u)
    {
        if (u == null || !u.FromDesign) return 0f;
        var st = u.BuiltStats;
        if (st == null) return 0f;
        float total = st.pdTracking + st.pdFlak + st.pdPdc;
        return total > 0.01f ? st.pdFlak / total : 0f;
    }
}
