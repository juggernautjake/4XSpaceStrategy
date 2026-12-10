using UnityEngine;

// ============================================================================================
// EMPIRE CREATION CHOICES (2026-12-08 outline §6, "Early-game / Empire Creation")
//
// Two choices on the New Game screen, each granting a starting technology:
//   Starting weapon — Energy (Lasers), Ballistic (Autocannons) or Launcher (Missiles).
//   Starting FTL    — Hyperlanes, Jump Drive, Wormhole Generators or Fling Beacons (each +15% range for
//                     now; see TechContent — the distinct travel models are still to be designed).
// The other weapon families and FTL methods stay researchable; the choice is a head start, and the
// upgrade techs (Hardened Penetrators, Focused Lasers, Shaped Warheads) keep the first weapon viable.
//
// Every game also gets the outline's "basic" list — corvette hull, roads, storage, sensors I, chemical
// thrusters, fission reactors, composite armour — as the techs marked `starting` (TechContent).
// Both values are saved (CoreSystemsDTO), and Apply runs after TechManager.Reset on every new game.
// ============================================================================================
public enum StartingWeapon { Energy, Ballistic, Launcher }
public enum StartingFtl { Hyperlane, JumpDrive, WormholeGenerators, FlingBeacons }

public static class EmpireStart
{
    public static StartingWeapon Weapon = StartingWeapon.Energy;
    public static StartingFtl Ftl = StartingFtl.Hyperlane;

    public static string WeaponTech(StartingWeapon w)
        => w == StartingWeapon.Energy ? "PH_LASER" : w == StartingWeapon.Ballistic ? "EN_AUTOCANNON" : "EN_MISSILE";

    public static string FtlTech(StartingFtl f)
    {
        switch (f)
        {
            case StartingFtl.JumpDrive: return "PH_FTL_JUMP";
            case StartingFtl.WormholeGenerators: return "PH_FTL_WORM";
            case StartingFtl.FlingBeacons: return "PH_FTL_FLING";
            default: return "PH_FTL_LANE";
        }
    }

    public static string WeaponName(StartingWeapon w)
        => w == StartingWeapon.Energy ? "Energy (Lasers)" : w == StartingWeapon.Ballistic ? "Ballistic (Autocannons)" : "Launcher (Missiles)";

    public static string FtlName(StartingFtl f)
    {
        switch (f)
        {
            case StartingFtl.JumpDrive: return "Jump Drive";
            case StartingFtl.WormholeGenerators: return "Wormhole Generators";
            case StartingFtl.FlingBeacons: return "Fling Beacons";
            default: return "Hyperlanes";
        }
    }

    /// Grant the basic list and the two chosen techs. Safe to call twice (Grant skips what's known).
    public static void Apply()
    {
        foreach (var t in TechDatabase.All)
            if (t.starting) TechManager.Grant(t.id);
        TechManager.Grant(WeaponTech(Weapon));
        TechManager.Grant(FtlTech(Ftl));
        // Ship Design v3 R1: the player's race-styled standard set first (Data/SpeciesRecipes.cs); EnsureDefaults
        // then fills only hulls still without a design (a sandbox defaults file still wins for its hulls).
        RaceDesigns.SeedStandard();
        ShipDesignLibrary.EnsureDefaults();
    }
}
