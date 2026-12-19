using System;
using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// TEST BATTLE SETUP — what a test battle is made of, the one-click presets, and the saved last setup
// (2026-12-18)
//
// Jacob: "I want it so that we can do little test battles and stuff in the different settings and
// contexts... space battles and space station takeovers and underwater battles and land battles...
// different kinds of units that are good at different kinds of things and have different weapons...
// customize our character and have a loadout... fully drivable controllable mechs and tanks and flying
// vehicles and boats and underwater ships... turrets and different types of guns and grenades and medkits
// and ordinance."
//
// A TbSetup is plain data (JsonUtility): the THEATRE (land, coast / beach landing, sea surface, underwater,
// urban; space, station and asteroid are stubs another agent fills), the WORLD, time of day and sea state,
// each SIDE (squads, the class mix, vehicles by kind, static turrets, AI skill), the PLAYER (on foot with
// the class from the loadout screen, or starting in a vehicle) and the MODE (conquest, team deathmatch,
// assault, survival waves, sandbox). TbPresets are our own named starting points. The last setup launched
// is kept in test-battle-setup.json next to the ground loadouts (Application.persistentDataPath).
// ============================================================================================
public enum TbTheatre { Land, Coast, Sea, Underwater, Urban, Space, Station, Asteroid }
public enum TbMode { Conquest, TeamDeathmatch, Assault, Survival, Sandbox }
public enum TbMix { Balanced, Riflemen, Assault, AntiArmour, Recon, Support }

[Serializable]
public sealed class TbSide
{
    public int squads = 2;
    public TbMix mix = TbMix.Balanced;
    public int[] vehicles = new int[TbSetup.KindCount];   // how many of each VehicleKind
    public bool turrets = true;
    public int difficulty = 1;                             // 0 green, 1 regular, 2 veteran, 3 elite

    public int VehicleCount(VehicleKind k) { Fix(); return vehicles[(int)k]; }
    public void SetVehicles(VehicleKind k, int n) { Fix(); vehicles[(int)k] = Mathf.Clamp(n, 0, 6); }
    public int TotalVehicles { get { Fix(); int n = 0; foreach (var v in vehicles) n += v; return n; } }
    public void ClearVehicles() { vehicles = new int[TbSetup.KindCount]; }
    public void Fix() { if (vehicles == null || vehicles.Length != TbSetup.KindCount) { var old = vehicles; vehicles = new int[TbSetup.KindCount]; if (old != null) Array.Copy(old, vehicles, Mathf.Min(old.Length, vehicles.Length)); } }
    public TbSide Copy() { Fix(); var c = (TbSide)MemberwiseClone(); c.vehicles = (int[])vehicles.Clone(); return c; }
}

[Serializable]
public sealed class TbSetup
{
    public static readonly int KindCount = Enum.GetValues(typeof(VehicleKind)).Length;

    public string name = "Custom";
    public TbTheatre theatre = TbTheatre.Land;
    public string world = "";            // a world's name ("" = the selected world, else any with a surface)
    public float hour = 14f;             // 0..24
    public float seaState = -1f;         // 0 calm .. 1 storm; < 0 the world's own
    public TbMode mode = TbMode.Conquest;
    public int killLimit = 40;
    public int waves = 5;
    public float timeLimit = 600f;       // assault: the defenders win when it runs out
    public TbSide blue = new TbSide();
    public TbSide red = new TbSide();
    public bool playerOnFoot = true;
    public int playerClass = (int)SoldierClass.Rifleman;
    public int playerVehicle = (int)VehicleKind.Tank;

    public TbSide Side(int team) => team == 0 ? blue : red;
    public SoldierClass PlayerClass => (SoldierClass)Mathf.Clamp(playerClass, 0, GcClasses.AllClasses.Length - 1);
    public VehicleKind PlayerVehicle => (VehicleKind)Mathf.Clamp(playerVehicle, 0, KindCount - 1);

    public TbSetup Copy()
    {
        var c = (TbSetup)MemberwiseClone();
        c.blue = (blue ?? new TbSide()).Copy(); c.red = (red ?? new TbSide()).Copy();
        return c;
    }

    public TbSetup Fixed()
    {
        if (blue == null) blue = new TbSide();
        if (red == null) red = new TbSide();
        blue.Fix(); red.Fix();
        hour = Mathf.Repeat(hour, 24f);
        killLimit = Mathf.Clamp(killLimit, 5, 500);
        waves = Mathf.Clamp(waves, 1, 30);
        timeLimit = Mathf.Clamp(timeLimit, 60f, 3600f);
        return this;
    }

    /// The vehicle kinds that make sense in a theatre (the launcher only offers these).
    public static VehicleKind[] KindsFor(TbTheatre t)
    {
        switch (t)
        {
            case TbTheatre.Coast:
                return new[] { VehicleKind.Tank, VehicleKind.Buggy, VehicleKind.Apc, VehicleKind.HoverTank, VehicleKind.Mech, VehicleKind.Spider, VehicleKind.Artillery,
                               VehicleKind.Gunship, VehicleKind.Jet, VehicleKind.Dropship, VehicleKind.Drone, VehicleKind.PatrolBoat, VehicleKind.Hovercraft, VehicleKind.LandingCraft };
            case TbTheatre.Sea:
                return new[] { VehicleKind.PatrolBoat, VehicleKind.Hovercraft, VehicleKind.LandingCraft, VehicleKind.Gunship, VehicleKind.Jet, VehicleKind.Drone, VehicleKind.AttackSub, VehicleKind.MiniSub };
            case TbTheatre.Underwater:
                return new[] { VehicleKind.AttackSub, VehicleKind.MiniSub, VehicleKind.Crawler, VehicleKind.PatrolBoat };
            case TbTheatre.Land: case TbTheatre.Urban:
                return new[] { VehicleKind.Tank, VehicleKind.Buggy, VehicleKind.Apc, VehicleKind.HoverTank, VehicleKind.Mech, VehicleKind.Spider, VehicleKind.Artillery,
                               VehicleKind.Gunship, VehicleKind.Jet, VehicleKind.Dropship, VehicleKind.Drone };
            default: return new VehicleKind[0];
        }
    }

    public static bool NeedsSea(TbTheatre t) => t == TbTheatre.Coast || t == TbTheatre.Sea || t == TbTheatre.Underwater;
    public static bool IsStub(TbTheatre t) => t == TbTheatre.Space || t == TbTheatre.Station || t == TbTheatre.Asteroid;

    /// Drop vehicles the theatre cannot use and make the player's vehicle one it can.
    public void FitToTheatre()
    {
        Fixed();
        var ok = new HashSet<VehicleKind>(KindsFor(theatre));
        foreach (var s in new[] { blue, red })
            for (int i = 0; i < KindCount; i++) if (!ok.Contains((VehicleKind)i)) s.vehicles[i] = 0;
        if (!ok.Contains(PlayerVehicle) && ok.Count > 0) playerVehicle = (int)KindsFor(theatre)[0];
        if (theatre == TbTheatre.Sea || theatre == TbTheatre.Underwater) playerOnFoot = false;   // nowhere to stand
    }

    public static SoldierClass[] Classes(TbMix mix, int i)
    {
        switch (mix)
        {
            case TbMix.Riflemen: return new[] { SoldierClass.Rifleman, SoldierClass.Rifleman, SoldierClass.Rifleman, SoldierClass.Medic, SoldierClass.Rifleman };
            case TbMix.Assault: return new[] { SoldierClass.Assault, SoldierClass.Assault, SoldierClass.Assault, SoldierClass.Medic, SoldierClass.Rifleman };
            case TbMix.AntiArmour: return new[] { SoldierClass.Heavy, SoldierClass.Engineer, SoldierClass.Heavy, SoldierClass.Rifleman, SoldierClass.Engineer };
            case TbMix.Recon: return new[] { SoldierClass.Recon, SoldierClass.Recon, SoldierClass.Rifleman, SoldierClass.Medic, SoldierClass.Recon };
            case TbMix.Support: return new[] { SoldierClass.Medic, SoldierClass.Engineer, SoldierClass.Heavy, SoldierClass.Medic, SoldierClass.Rifleman };
            default:
                return (i % 2 == 0)
                    ? new[] { SoldierClass.Rifleman, SoldierClass.Assault, SoldierClass.Heavy, SoldierClass.Medic, SoldierClass.Recon }
                    : new[] { SoldierClass.Rifleman, SoldierClass.Engineer, SoldierClass.Assault, SoldierClass.Medic, SoldierClass.Rifleman };
        }
    }

    public static readonly string[] DifficultyNames = { "Green", "Regular", "Veteran", "Elite" };
    /// GcBrain aim-error multiplier per difficulty.
    public static float AimSkill(int d) => d <= 0 ? 1.6f : d == 1 ? 1f : d == 2 ? 0.75f : 0.55f;
}

/// The one-click starting points (our own names; each is a full TbSetup the window can then edit).
public static class TbPresets
{
    public static readonly string[] Names = { "Infantry skirmish", "Tank duel", "Mech brawl", "Combined arms", "Air superiority", "Beach landing", "Sea patrol", "Sub hunt", "Urban siege", "Hold the line", "Sandbox" };

    static TbSetup Base(string name, TbTheatre t, TbMode m)
    {
        var s = new TbSetup { name = name, theatre = t, mode = m };
        s.blue = new TbSide { squads = 2, turrets = true, difficulty = 1 };
        s.red = new TbSide { squads = 2, turrets = true, difficulty = 1 };
        return s;
    }

    public static TbSetup Get(string name)
    {
        string n = (name ?? "").Trim().ToLowerInvariant();
        TbSetup s;
        switch (n)
        {
            case "infantry skirmish": case "infantry": case "skirmish":
                s = Base("Infantry skirmish", TbTheatre.Land, TbMode.Conquest);
                s.blue.squads = 2; s.red.squads = 3; s.blue.turrets = false; s.red.turrets = true;
                s.playerClass = (int)SoldierClass.Rifleman;
                break;
            case "tank duel": case "tanks":
                s = Base("Tank duel", TbTheatre.Land, TbMode.TeamDeathmatch);
                s.blue.squads = 0; s.red.squads = 0; s.blue.turrets = false; s.red.turrets = false; s.killLimit = 5;
                s.blue.SetVehicles(VehicleKind.Tank, 1); s.red.SetVehicles(VehicleKind.Tank, 2);
                s.playerOnFoot = false; s.playerVehicle = (int)VehicleKind.Tank;
                break;
            case "mech brawl": case "mechs":
                s = Base("Mech brawl", TbTheatre.Land, TbMode.TeamDeathmatch);
                s.blue.squads = 1; s.red.squads = 1; s.blue.turrets = false; s.red.turrets = false; s.killLimit = 15;
                s.blue.SetVehicles(VehicleKind.Mech, 1); s.red.SetVehicles(VehicleKind.Mech, 2); s.red.SetVehicles(VehicleKind.Spider, 1);
                s.playerOnFoot = false; s.playerVehicle = (int)VehicleKind.Mech;
                break;
            case "combined arms": case "combined":
                s = Base("Combined arms", TbTheatre.Land, TbMode.Conquest);
                s.blue.squads = 3; s.red.squads = 3;
                s.blue.SetVehicles(VehicleKind.Tank, 1); s.blue.SetVehicles(VehicleKind.Apc, 1); s.blue.SetVehicles(VehicleKind.Gunship, 1);
                s.red.SetVehicles(VehicleKind.Tank, 1); s.red.SetVehicles(VehicleKind.Buggy, 1); s.red.SetVehicles(VehicleKind.Drone, 1); s.red.SetVehicles(VehicleKind.HoverTank, 1);
                s.blue.mix = TbMix.Balanced; s.red.mix = TbMix.AntiArmour;
                s.playerClass = (int)SoldierClass.Engineer;
                break;
            case "air superiority": case "air":
                s = Base("Air superiority", TbTheatre.Land, TbMode.TeamDeathmatch);
                s.blue.squads = 1; s.red.squads = 1; s.killLimit = 12; s.red.turrets = true; s.blue.turrets = true;
                s.blue.SetVehicles(VehicleKind.Gunship, 1); s.blue.SetVehicles(VehicleKind.Jet, 1);
                s.red.SetVehicles(VehicleKind.Jet, 2); s.red.SetVehicles(VehicleKind.Gunship, 1); s.red.SetVehicles(VehicleKind.Drone, 2);
                s.playerOnFoot = false; s.playerVehicle = (int)VehicleKind.Jet;
                break;
            case "beach landing": case "beach": case "landing":
                s = Base("Beach landing", TbTheatre.Coast, TbMode.Assault);
                s.blue.squads = 3; s.red.squads = 2; s.blue.turrets = false; s.red.turrets = true; s.timeLimit = 720f;
                s.blue.SetVehicles(VehicleKind.LandingCraft, 2); s.blue.SetVehicles(VehicleKind.PatrolBoat, 1); s.blue.SetVehicles(VehicleKind.Hovercraft, 1);
                s.red.SetVehicles(VehicleKind.Tank, 1); s.red.SetVehicles(VehicleKind.Artillery, 1);
                s.red.mix = TbMix.AntiArmour;
                s.playerOnFoot = false; s.playerVehicle = (int)VehicleKind.LandingCraft;
                break;
            case "sea patrol": case "sea": case "boats":
                s = Base("Sea patrol", TbTheatre.Sea, TbMode.TeamDeathmatch);
                s.blue.squads = 0; s.red.squads = 0; s.blue.turrets = false; s.red.turrets = false; s.killLimit = 6;
                s.blue.SetVehicles(VehicleKind.PatrolBoat, 2); s.blue.SetVehicles(VehicleKind.Hovercraft, 1);
                s.red.SetVehicles(VehicleKind.PatrolBoat, 2); s.red.SetVehicles(VehicleKind.Gunship, 1); s.red.SetVehicles(VehicleKind.Hovercraft, 1);
                s.playerOnFoot = false; s.playerVehicle = (int)VehicleKind.PatrolBoat;
                break;
            case "sub hunt": case "subs": case "underwater":
                s = Base("Sub hunt", TbTheatre.Underwater, TbMode.TeamDeathmatch);
                s.blue.squads = 0; s.red.squads = 0; s.blue.turrets = false; s.red.turrets = false; s.killLimit = 4;
                s.blue.SetVehicles(VehicleKind.AttackSub, 1); s.blue.SetVehicles(VehicleKind.MiniSub, 1);
                s.red.SetVehicles(VehicleKind.AttackSub, 2); s.red.SetVehicles(VehicleKind.MiniSub, 2); s.red.SetVehicles(VehicleKind.PatrolBoat, 1);
                s.playerOnFoot = false; s.playerVehicle = (int)VehicleKind.AttackSub;
                break;
            case "urban siege": case "urban": case "city":
                s = Base("Urban siege", TbTheatre.Urban, TbMode.Conquest);
                s.blue.squads = 3; s.red.squads = 3; s.red.mix = TbMix.Recon; s.blue.mix = TbMix.Assault;
                s.blue.SetVehicles(VehicleKind.Apc, 1); s.red.SetVehicles(VehicleKind.Spider, 1);
                s.playerClass = (int)SoldierClass.Assault;
                break;
            case "hold the line": case "survival": case "waves":
                s = Base("Hold the line", TbTheatre.Land, TbMode.Survival);
                s.blue.squads = 2; s.red.squads = 2; s.blue.turrets = true; s.red.turrets = false; s.waves = 5;
                s.red.SetVehicles(VehicleKind.Buggy, 1); s.red.SetVehicles(VehicleKind.Tank, 1);
                s.playerClass = (int)SoldierClass.Heavy;
                break;
            case "sandbox": case "free":
                s = Base("Sandbox", TbTheatre.Land, TbMode.Sandbox);
                s.blue.squads = 1; s.red.squads = 2;
                s.blue.SetVehicles(VehicleKind.Tank, 1); s.blue.SetVehicles(VehicleKind.Buggy, 1); s.blue.SetVehicles(VehicleKind.Mech, 1);
                s.red.SetVehicles(VehicleKind.Tank, 1); s.red.SetVehicles(VehicleKind.Drone, 1);
                break;
            default: return null;
        }
        s.FitToTheatre();
        return s;
    }
}

/// The last setup launched, kept next to the loadouts.
public static class TbStore
{
    public static string Path => System.IO.Path.Combine(Application.persistentDataPath, "test-battle-setup.json");

    public static TbSetup Load()
    {
        try
        {
            if (System.IO.File.Exists(Path))
            {
                var s = JsonUtility.FromJson<TbSetup>(System.IO.File.ReadAllText(Path));
                if (s != null) return s.Fixed();
            }
        }
        catch (Exception e) { Debug.LogWarning($"[TestBattle] could not read the last setup: {e.Message}"); }
        return TbPresets.Get("Infantry skirmish");
    }

    public static bool Save(TbSetup s)
    {
        try { System.IO.File.WriteAllText(Path, JsonUtility.ToJson(s, true)); return true; }
        catch (Exception e) { Debug.LogWarning($"[TestBattle] could not save the setup: {e.Message}"); return false; }
    }
}
