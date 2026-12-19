using UnityEngine;

// ============================================================================================
// GAME COMMAND — one thing a player did, as plain data (co-op step 1, 2026-12-19)
//
// A command names everything by id (EntityIds), never by object reference, so it can be written to bytes,
// sent to the host and run there exactly as a local click runs here. CommandBus.Loopback proves it: with
// the switch on, every command is turned into JSON and back before it runs.
//
// One generic payload rather than a class per command: JsonUtility serialises it as-is, a later network
// layer needs one message type, and the per-type meaning of the fields is written next to each factory
// in PlayerCommands. CommandType is SERIALISED BY NUMBER — append only, never reorder.
// ============================================================================================
public enum CommandType
{
    None = 0,

    // ---- Ship orders (UnitManager) ----
    UnitMove = 1,            // units, body, flag = queue
    UnitMovePoint = 2,       // units, point, flag = queue, a = dock (0/1)
    UnitAction = 3,          // units, body, a = OrderKind, flag = queue
    UnitMoveVia = 4,         // units, body, a = FtlMethod
    UnitMovePointVia = 5,    // units, point, flag = dock, a = FtlMethod
    UnitSendHome = 6,        // units
    UnitStopAll = 7,         // units
    UnitSetPaused = 8,       // units, flag = paused
    UnitRemoveOrder = 9,     // units[0], a = order index
    UnitDestroy = 10,        // units[0], flag = scrap
    UnitRefit = 11,          // units[0], s = design name, a = design index hint

    // ---- Combat orders (CombatOrders) ----
    FocusShips = 20,         // units = shooters, b = target unit id
    FocusSquadron = 21,      // a = squadron, b = target unit id
    FocusFleet = 22,         // a = fleet, b = target unit id
    ReleaseFocus = 23,       // units
    SetHold = 24,            // units, flag = hold
    Withdraw = 25,           // units

    // ---- Squadrons and fleets ----
    SquadronFormation = 30,  // a = squadron, b = FleetFormationKind
    SquadronProtocol = 31,   // a = squadron, b = SquadronProtocol
    SquadronPatrol = 32,     // a = squadron, points, b = PatrolMode
    SquadronClearPatrol = 33,// a = squadron
    SquadronPatrolMode = 34, // a = squadron, b = PatrolMode
    SquadronRally = 35,      // a = squadron, point
    SquadronClearRally = 36, // a = squadron
    SquadronRename = 37,     // a = squadron, s = name
    FleetRename = 38,        // a = fleet, s = name
    StanceFleet = 39,        // a = fleet, b = CombatStance
    StanceShips = 40,        // units, b = CombatStance
    PromptFleet = 41,        // a = fleet, b = BattlePromptMode, c = size
    PromptShips = 42,        // units, b = BattlePromptMode, c = size
    PromptGlobalCycle = 43,  // (host rule)
    ShipReinforce = 44,      // a = squadron (0 = off)
    SquadronAssign = 45,     // a = squadron, units (may be empty: clears it) â€” Ctrl+N
    SquadronAddTo = 46,      // a = squadron, units â€” Shift+Ctrl+N
    SquadronDetach = 47,     // units
    SquadronSplit = 48,      // units -> local = the new squadron number
    SquadronDisband = 49,    // a = squadron

    // ---- Research (TechManager) ----
    ResearchEnqueue = 50,    // s = tech id
    ResearchRemove = 52,     // s = tech id
    ResearchMove = 53,       // a = from, b = to
    ResearchPauseAll = 54,   // flag = paused
    ResearchPauseOrder = 55, // s = tech id, flag = paused
    ResearchPlan = 56,       // s = tech id
    ResearchUnplan = 57,     // s = tech id
    ResearchMovePlanned = 58,// a = from, b = to

    // ---- Shipyards (UnitManager build queue) ----
    ShipQueueType = 60,      // a = UnitType, body = yard (-1 = any)
    ShipQueueDesign = 61,    // s = design name, a = design index hint, body = yard (-1 = any)
    ShipCancel = 62,         // a = BuildOrder.id
    ShipPause = 63,          // a = BuildOrder.id, flag = paused
    ShipMove = 64,           // a = from index, b = to index (drag-to-reorder)

    // ---- Surface building ----
    SurfaceEnqueue = 70,     // body, a = SurfaceBuildingType, cells, b/c = merge-into building origin (b = -1 none)
    SurfaceEnqueueFixed = 71,// body, a = type, b = x, c = y, d = rotation
    SurfacePlace = 72,       // body, a = type, b = x, c = y, d = rotation (instant: colony landing, founding capitol)
    SurfaceCancelJob = 73,   // body, b/c = job anchor cell
    SurfacePauseJob = 74,    // body, b/c = job anchor cell, flag = paused
    SurfaceReorderJob = 75,  // body, b/c = job anchor cell, a = delta
    SurfaceDemolish = 76,    // body, cells
    SurfaceUpgrade = 77,     // body, b/c = building origin
    SurfaceUpgradeLevel = 78,// body, b/c = building origin
    SurfaceRepair = 79,      // body, b/c = building origin
    SurfaceRepairAll = 80,   // body

    // ---- Terraforming ----
    TerraformBegin = 90,     // body, a = TerraformProjectType
    TerraformCancel = 91,    // body, a = type
    TerraformPause = 92,     // body, a = type, flag = paused

    // ---- Battles and the clock ----
    BattleChoice = 100,      // flag = take command (false = auto-resolve)
    TimeSet = 101,           // f = speed (host only)
    TimeTogglePause = 102,   // (host only)
}

[System.Serializable]
public class GameCommand
{
    public CommandType type;
    /// Who issued it (LocalPlayer.Id) and for which faction (LocalPlayer.FactionId).
    public int player;
    public int faction;
    /// Set by CommandBus: issue order this session, and the game day it was issued on.
    public int seq;
    public double day;

    // ---- Payload: ids and plain values only ----
    public int[] units;          // Unit ids
    public int body = EntityIds.None;   // EntityIds.BodyKey
    public int a, b, c, d;
    public bool flag;
    public float f;
    public string s;
    /// World-space points. NOTE: today these are this machine's render space; a networked version must send
    /// them relative to their star system (ShipRoster.SystemAt) so a floating origin can't shift them.
    public Vector3 point;
    public Vector3[] points;
    public int[] cells;          // EntityIds.PackCells: x0, y0, x1, y1...

    public GameCommand() { }
    public GameCommand(CommandType t) { type = t; }

    public override string ToString()
    {
        var sb = new System.Text.StringBuilder();
        sb.Append('#').Append(seq).Append(' ').Append(type).Append(" p").Append(player).Append(" f").Append(faction);
        if (units != null && units.Length > 0) sb.Append(" units[").Append(units.Length).Append(']');
        if (body >= 0) sb.Append(" body ").Append(body >> 16).Append(':').Append(body & 0xFFFF);
        if (a != 0 || b != 0 || c != 0 || d != 0) sb.Append($" ({a},{b},{c},{d})");
        if (flag) sb.Append(" flag");
        if (!string.IsNullOrEmpty(s)) sb.Append(" \"").Append(s).Append('"');
        return sb.ToString();
    }
}

/// What a command did, for the local caller. `local` carries the object a direct call used to return (the
/// queued SurfaceBuildJob, a count...) — it never crosses the network; a remote client reads events instead.
public struct CommandResult
{
    public bool ok;
    public string message;
    public object local;

    public static CommandResult Ok(object local = null, string message = null) => new CommandResult { ok = true, local = local, message = message };
    public static CommandResult Fail(string why) => new CommandResult { ok = false, message = why };
}
