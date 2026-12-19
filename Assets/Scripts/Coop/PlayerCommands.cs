using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// PLAYER COMMANDS — the UI's side of the command bus (co-op step 1, 2026-12-19)
//
// Thin wrappers with the same shape as the calls the UI used to make, so a button changes from
// `UnitManager.Instance?.IssueMove(group, body, queue)` to `PlayerCommands.IssueMove(group, body, queue)`
// and nothing else. Each one turns its arguments into ids (EntityIds), builds a GameCommand stamped with
// the LocalPlayer, and hands it to CommandBus.Issue. Return values the UI relied on (a queued job, a
// refusal message) come back through CommandResult.local / message.
//
// NEW PLAYER ACTIONS GO HERE: add a CommandType, a Validate + Execute case in CommandBus, and a wrapper.
// ============================================================================================
public static class PlayerCommands
{
    static GameCommand New(CommandType t) => CommandBus.New(t);
    static CommandResult Go(GameCommand c) => CommandBus.Issue(c);

    static GameCommand Ships(CommandType t, IEnumerable<Unit> group)
    {
        var c = New(t);
        c.units = EntityIds.UnitIds(group);
        return c;
    }

    static GameCommand Ship(CommandType t, Unit u) => Ships(t, u != null ? new[] { u } : null);

    // A command that names no ship at all was a no-op before (an empty selection); skip it rather than
    // logging a refusal for every click on an empty selection.
    static bool Empty(GameCommand c) => c.units == null || c.units.Length == 0;

    // ---------------- Ship orders ----------------
    public static void IssueMove(IEnumerable<Unit> group, CelestialBody target, bool queue)
    {
        var c = Ships(CommandType.UnitMove, group); if (Empty(c)) return;
        c.body = EntityIds.BodyKey(target); c.flag = queue; Go(c);
    }

    public static void IssueMovePoint(IEnumerable<Unit> group, Vector3 pt, bool queue, bool dock = false)
    {
        var c = Ships(CommandType.UnitMovePoint, group); if (Empty(c)) return;
        c.point = pt; c.flag = queue; c.a = dock ? 1 : 0; Go(c);
    }

    public static void IssueAction(IEnumerable<Unit> group, OrderKind kind, CelestialBody target, bool queue)
    {
        var c = Ships(CommandType.UnitAction, group); if (Empty(c)) return;
        c.a = (int)kind; c.body = EntityIds.BodyKey(target); c.flag = queue; Go(c);
    }

    public static void IssueMoveVia(IEnumerable<Unit> group, CelestialBody target, FtlMethod method)
    {
        var c = Ships(CommandType.UnitMoveVia, group); if (Empty(c)) return;
        c.body = EntityIds.BodyKey(target); c.a = (int)method; Go(c);
    }

    public static void IssueMovePointVia(IEnumerable<Unit> group, Vector3 pt, bool dock, FtlMethod method)
    {
        var c = Ships(CommandType.UnitMovePointVia, group); if (Empty(c)) return;
        c.point = pt; c.flag = dock; c.a = (int)method; Go(c);
    }

    public static void SendUnitsHome(IEnumerable<Unit> group)
    {
        var c = Ships(CommandType.UnitSendHome, group); if (Empty(c)) return;
        Go(c);
    }

    public static void StopAll(Unit u) { var c = Ship(CommandType.UnitStopAll, u); if (!Empty(c)) Go(c); }
    public static void StopAll(IEnumerable<Unit> group) { var c = Ships(CommandType.UnitStopAll, group); if (!Empty(c)) Go(c); }

    public static void SetPaused(Unit u, bool paused) { var c = Ship(CommandType.UnitSetPaused, u); if (Empty(c)) return; c.flag = paused; Go(c); }
    public static void SetPaused(IEnumerable<Unit> group, bool paused) { var c = Ships(CommandType.UnitSetPaused, group); if (Empty(c)) return; c.flag = paused; Go(c); }

    public static void RemoveOrder(Unit u, int index) { var c = Ship(CommandType.UnitRemoveOrder, u); if (Empty(c)) return; c.a = index; Go(c); }

    public static void DestroyUnit(Unit u, bool scrap) { var c = Ship(CommandType.UnitDestroy, u); if (Empty(c)) return; c.flag = scrap; Go(c); }

    public static bool QueueRefit(Unit u, ShipDesign d)
    {
        var c = Ship(CommandType.UnitRefit, u); if (Empty(c) || d == null) return false;
        c.s = d.name; c.a = EntityIds.DesignIndex(d);
        return Go(c).ok;
    }

    // ---------------- Combat orders ----------------
    public static void FocusSelection(IReadOnlyList<Unit> sel, Unit target)
    {
        var c = Ships(CommandType.FocusShips, sel); if (Empty(c) || target == null) return;
        c.b = target.id; Go(c);
    }

    public static void FocusSquadron(int g, Unit target)
    {
        if (target == null) return;
        var c = New(CommandType.FocusSquadron); c.a = g; c.b = target.id; Go(c);
    }

    public static void FocusFleet(int f, Unit target)
    {
        if (target == null) return;
        var c = New(CommandType.FocusFleet); c.a = f; c.b = target.id; Go(c);
    }

    public static void ReleaseSelection(IReadOnlyList<Unit> sel) { var c = Ships(CommandType.ReleaseFocus, sel); if (!Empty(c)) Go(c); }

    public static void SetHold(IReadOnlyList<Unit> sel, bool hold) { var c = Ships(CommandType.SetHold, sel); if (Empty(c)) return; c.flag = hold; Go(c); }

    /// Ships sent away (CombatOrders.Withdraw's count).
    public static int Withdraw(IReadOnlyList<Unit> sel)
    {
        var c = Ships(CommandType.Withdraw, sel); if (Empty(c)) return 0;
        var r = Go(c);
        return r.local is int n ? n : 0;
    }

    // ---------------- Squadrons and fleets ----------------
    static void Squad(CommandType t, int g, int b = 0) { var c = New(t); c.a = g; c.b = b; Go(c); }

    public static void SetFormation(int g, FleetFormationKind f) => Squad(CommandType.SquadronFormation, g, (int)f);
    public static void SetProtocol(int g, SquadronProtocol p) => Squad(CommandType.SquadronProtocol, g, (int)p);
    public static void ClearPatrol(int g) => Squad(CommandType.SquadronClearPatrol, g);
    public static void SetPatrolMode(int g, PatrolMode mode) => Squad(CommandType.SquadronPatrolMode, g, (int)mode);
    public static void ClearRally(int g) => Squad(CommandType.SquadronClearRally, g);

    public static void SetPatrol(int g, List<Vector3> route, PatrolMode mode)
    {
        var c = New(CommandType.SquadronPatrol); c.a = g; c.b = (int)mode;
        c.points = route != null ? route.ToArray() : new Vector3[0]; Go(c);
    }

    public static void SetRally(int g, Vector3 pos) { var c = New(CommandType.SquadronRally); c.a = g; c.point = pos; Go(c); }

    public static void RenameSquadron(int g, string name) { var c = New(CommandType.SquadronRename); c.a = g; c.s = name ?? ""; Go(c); }
    public static void RenameFleet(int f, string name) { var c = New(CommandType.FleetRename); c.a = f; c.s = name ?? ""; Go(c); }

    public static void SetFleetStance(int fleet, CombatStance s) { var c = New(CommandType.StanceFleet); c.a = fleet; c.b = (int)s; Go(c); }
    public static void SetShipsStance(IReadOnlyList<Unit> ships, CombatStance s) { var c = Ships(CommandType.StanceShips, ships); if (Empty(c)) return; c.b = (int)s; Go(c); }

    public static void SetFleetPrompt(int fleet, BattlePromptMode m, int size) { var c = New(CommandType.PromptFleet); c.a = fleet; c.b = (int)m; c.c = size; Go(c); }
    public static void SetShipsPrompt(IReadOnlyList<Unit> ships, BattlePromptMode m, int size) { var c = Ships(CommandType.PromptShips, ships); if (Empty(c)) return; c.b = (int)m; c.c = size; Go(c); }

    public static void CycleGlobalPrompt() => Go(New(CommandType.PromptGlobalCycle));

    public static void SetReinforceSquadron(int g) { var c = New(CommandType.ShipReinforce); c.a = g; Go(c); }

    // Squadron membership (ControlGroups). Assign with no ships is allowed: it empties the slot, as before.
    public static void AssignSquadron(int g, IReadOnlyList<Unit> units) { var c = Ships(CommandType.SquadronAssign, units); c.a = g; Go(c); }
    public static void AddToSquadron(int g, IReadOnlyList<Unit> units) { var c = Ships(CommandType.SquadronAddTo, units); if (Empty(c)) return; c.a = g; Go(c); }
    public static void DetachFromSquadrons(IReadOnlyList<Unit> units) { var c = Ships(CommandType.SquadronDetach, units); if (!Empty(c)) Go(c); }
    public static void DisbandSquadron(int g) { var c = New(CommandType.SquadronDisband); c.a = g; Go(c); }

    /// The new squadron's number, or 0 (ControlGroups.Split).
    public static int SplitSquadron(IReadOnlyList<Unit> units)
    {
        var c = Ships(CommandType.SquadronSplit, units); if (Empty(c)) return 0;
        var r = Go(c);
        return r.local is int n ? n : 0;
    }

    // ---------------- Research ----------------
    public static bool ResearchEnqueue(string techId) { var c = New(CommandType.ResearchEnqueue); c.s = techId; return Go(c).ok; }

    public static void ResearchRemoveAt(int index)
    {
        var q = TechManager.Queue;
        if (index < 0 || index >= q.Count) return;
        ResearchRemove(q[index]);
    }

    public static void ResearchRemove(ResearchOrder o) { if (o == null) return; var c = New(CommandType.ResearchRemove); c.s = o.id; Go(c); }
    public static void ResearchMove(int from, int to) { var c = New(CommandType.ResearchMove); c.a = from; c.b = to; Go(c); }
    public static void ResearchPauseAll(bool paused) { var c = New(CommandType.ResearchPauseAll); c.flag = paused; Go(c); }
    public static void ResearchPauseOrder(ResearchOrder o, bool paused) { if (o == null) return; var c = New(CommandType.ResearchPauseOrder); c.s = o.id; c.flag = paused; Go(c); }

    public static bool ResearchPlan(string techId, out string message) => Msg(CommandType.ResearchPlan, techId, 0, 0, out message);
    public static bool ResearchUnplan(string techId, out string message) => Msg(CommandType.ResearchUnplan, techId, 0, 0, out message);
    public static bool ResearchMovePlanned(int from, int to, out string message) => Msg(CommandType.ResearchMovePlanned, null, from, to, out message);

    static bool Msg(CommandType t, string s, int a, int b, out string message)
    {
        var c = New(t); c.s = s; c.a = a; c.b = b;
        var r = Go(c);
        message = r.message;
        return r.ok;
    }

    // ---------------- Shipyards ----------------
    public static bool QueueBuild(UnitType type, CelestialBody at = null)
    {
        var c = New(CommandType.ShipQueueType); c.a = (int)type; c.body = EntityIds.BodyKey(at);
        return Go(c).ok;
    }

    public static bool QueueDesign(ShipDesign d, CelestialBody at = null)
    {
        if (d == null) return false;
        var c = New(CommandType.ShipQueueDesign); c.s = d.name; c.a = EntityIds.DesignIndex(d); c.body = EntityIds.BodyKey(at);
        return Go(c).ok;
    }

    public static void CancelShipOrder(BuildOrder o) { if (o == null) return; var c = New(CommandType.ShipCancel); c.a = o.id; Go(c); }
    public static void MoveShipOrder(int from, int to) { var c = New(CommandType.ShipMove); c.a = from; c.b = to; Go(c); }
    public static void SetShipOrderPaused(BuildOrder o, bool paused) { if (o == null) return; var c = New(CommandType.ShipPause); c.a = o.id; c.flag = paused; Go(c); }

    // ---------------- Surface building ----------------
    public static SurfaceBuildJob Enqueue(CelestialBody b, SurfaceBuildingType t, List<Vector2Int> cells, out string why)
        => Enqueue(b, t, cells, null, out why);

    public static SurfaceBuildJob Enqueue(CelestialBody b, SurfaceBuildingType t, List<Vector2Int> cells, PlacedBuilding mergeInto, out string why)
    {
        var c = New(CommandType.SurfaceEnqueue);
        c.body = EntityIds.BodyKey(b); c.a = (int)t; c.cells = EntityIds.PackCells(cells);
        c.b = mergeInto != null ? mergeInto.x : -1; c.c = mergeInto != null ? mergeInto.y : -1;
        var r = Go(c);
        why = r.message;   // exactly what the direct call reported (null on a plain success)
        return r.local as SurfaceBuildJob;
    }

    public static SurfaceBuildJob EnqueueFixed(CelestialBody b, SurfaceBuildingType t, int x, int y, int rotation, out string why)
    {
        var c = New(CommandType.SurfaceEnqueueFixed);
        c.body = EntityIds.BodyKey(b); c.a = (int)t; c.b = x; c.c = y; c.d = rotation;
        var r = Go(c);
        why = r.message;   // exactly what the direct call reported (null on a plain success)
        return r.local as SurfaceBuildJob;
    }

    public static bool Place(CelestialBody b, SurfaceBuildingType t, int x, int y, int rotation)
    {
        var c = New(CommandType.SurfacePlace);
        c.body = EntityIds.BodyKey(b); c.a = (int)t; c.b = x; c.c = y; c.d = rotation;
        return Go(c).ok;
    }

    static GameCommand JobCmd(CommandType t, CelestialBody b, SurfaceBuildJob job)
    {
        var c = New(t); var at = EntityIds.JobAnchor(job);
        c.body = EntityIds.BodyKey(b); c.b = at.x; c.c = at.y;
        return c;
    }

    public static void CancelJob(CelestialBody b, SurfaceBuildJob job) { if (job != null) Go(JobCmd(CommandType.SurfaceCancelJob, b, job)); }
    public static void SetJobPaused(CelestialBody b, SurfaceBuildJob job, bool paused) { if (job == null) return; var c = JobCmd(CommandType.SurfacePauseJob, b, job); c.flag = paused; Go(c); }
    public static void ReorderJob(CelestialBody b, SurfaceBuildJob job, int delta) { if (job == null) return; var c = JobCmd(CommandType.SurfaceReorderJob, b, job); c.a = delta; Go(c); }

    /// Tear down the cells (construction sites cancelled whole, buildings cut) — BuildDemolition.Execute.
    public static bool Demolish(CelestialBody b, IEnumerable<Vector2Int> cells, out string why)
    {
        var c = New(CommandType.SurfaceDemolish); c.body = EntityIds.BodyKey(b); c.cells = EntityIds.PackCells(cells);
        var r = Go(c);
        why = r.message;
        return r.ok;
    }

    static bool BuildingCmd(CommandType t, CelestialBody b, PlacedBuilding p)
    {
        if (p == null) return false;
        var c = New(t); c.body = EntityIds.BodyKey(b); c.b = p.x; c.c = p.y;
        return Go(c).ok;
    }

    public static bool Upgrade(CelestialBody b, PlacedBuilding p) => BuildingCmd(CommandType.SurfaceUpgrade, b, p);
    public static bool UpgradeLevel(CelestialBody b, PlacedBuilding p) => BuildingCmd(CommandType.SurfaceUpgradeLevel, b, p);
    public static bool Repair(CelestialBody b, PlacedBuilding p) => BuildingCmd(CommandType.SurfaceRepair, b, p);

    public static int RepairAll(CelestialBody b)
    {
        var c = New(CommandType.SurfaceRepairAll); c.body = EntityIds.BodyKey(b);
        var r = Go(c);
        return r.local is int n ? n : 0;
    }

    // ---------------- Terraforming ----------------
    public static bool TerraformBegin(CelestialBody b, TerraformProjectType t)
    {
        var c = New(CommandType.TerraformBegin); c.body = EntityIds.BodyKey(b); c.a = (int)t;
        return Go(c).ok;
    }

    public static void TerraformCancel(TerraformJob j)
    {
        if (j == null) return;
        var c = New(CommandType.TerraformCancel); c.body = EntityIds.BodyKey(j.body); c.a = (int)j.type; Go(c);
    }

    public static void TerraformPause(TerraformJob j, bool paused)
    {
        if (j == null) return;
        var c = New(CommandType.TerraformPause); c.body = EntityIds.BodyKey(j.body); c.a = (int)j.type; c.flag = paused; Go(c);
    }

    // ---------------- Battles and the clock ----------------
    /// Take command (true) or auto-resolve (false) for the open battle prompt. StrategicBattle.Choose's text.
    public static string BattleChoice(bool takeCommand)
    {
        var c = New(CommandType.BattleChoice); c.flag = takeCommand;
        return Go(c).message;
    }

    public static void SetSpeed(float v) { var c = New(CommandType.TimeSet); c.f = v; Go(c); }
    public static void TogglePause() => Go(New(CommandType.TimeTogglePause));
}
