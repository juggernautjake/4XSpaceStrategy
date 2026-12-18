using System.Collections.Generic;

// ============================================================================================
// GROUND WAR SAVE DATA (2026-12-18, ground warfare stage G1)
//
// One block on SaveGame (SaveGame.ground). An older save has none: JsonUtility leaves the default
// (an empty GroundWarDTO, present == false), the game loads with no divisions, every world's garrison and
// militia are computed fresh at full strength the first time they are needed, and regions are cut then.
//
// Bodies are saved as (id, system index + 1) like UnitDTO's references: body ids restart in every system.
// Flat lists only (JsonUtility; see BodyDTO's note on nested containers).
// ============================================================================================

[System.Serializable]
public class GroundWarDTO
{
    public bool present;
    public int nextDivisionId = 1;
    public List<DivisionDTO> divisions = new List<DivisionDTO>();
    public List<WorldGroundDTO> worlds = new List<WorldGroundDTO>();
    public List<GroundBattleDTO> battles = new List<GroundBattleDTO>();
    public List<OccupationDTO> occupations = new List<OccupationDTO>();
    /// Divisions raised per faction id (numbering: "3rd Terran Infantry Division"), as parallel lists.
    public List<int> serialFaction = new List<int>();
    public List<int> serialCount = new List<int>();
}

[System.Serializable]
public class DivisionDTO
{
    public int id, kind, species, ownerId = -1;
    public string name;
    public float strength, maxStrength, attack, defence, supply;
    public int size;
    public int carrierUnitId = -1;      // aboard this ship, or -1
    public int bodyId = -1, bodySys1;   // on the ground at this world, or -1
    public int region = -1;
}

[System.Serializable]
public class WorldGroundDTO
{
    public int bodyId, bodySys1;
    public float garrison, militia;
    // One entry per region, in region order (0 = the capital).
    public List<int> seedX = new List<int>(), seedY = new List<int>(), kind = new List<int>();
    public List<string> names = new List<string>();
    public List<int> holderId = new List<int>();     // faction id, -1 = none
    public List<int> contested = new List<int>();    // 0 / 1
}

[System.Serializable]
public class GroundBattleDTO
{
    public int bodyId, bodySys1, region, attackerId, defenderId;
    public float days, attackStart, defendStart, defenders, supplyDays, dryDays, bombard;
    public List<int> divisionIds = new List<int>();
    public List<int> fromCarrier = new List<int>();   // parallel to divisionIds: unit id or -1
}

[System.Serializable]
public class OccupationDTO
{
    public int bodyId, bodySys1;
    public double start;
    public float days;
}
