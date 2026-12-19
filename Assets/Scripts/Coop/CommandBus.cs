using System.Collections.Generic;
using System.Text;
using UnityEngine;

// ============================================================================================
// COMMAND BUS — the one door every player action goes through (co-op step 1, 2026-12-19)
//
// Issue(cmd) validates the command against the current state and runs it on the local simulation. In
// co-op (docs/coop-plan.md stage 2) a client's Issue will send the command to the host instead, and the
// host runs the same Validate + Execute. Because the UI already calls PlayerCommands (which builds a
// GameCommand and calls Issue), that change is made in one place.
//
// BEHAVIOUR IS UNCHANGED. Execute calls exactly the method the button used to call, with the objects
// resolved back from their ids. Validation is deliberately lenient today: it refuses only what cannot be
// resolved (a ship that no longer exists, a world id that names nothing). Ownership is CHECKED but not
// ENFORCED (StrictOwnership = false) so Dev Mode's "command anything" keeps working; mismatches are
// counted in Report(). A host receiving commands from a client turns StrictOwnership on.
//
// Dev tools (call from a console / pipeline eval):
//   CommandBus.Report()     counts per command type this session, refusals, and every UI path that
//                           changed the simulation WITHOUT the bus (NoteDirect instrumentation).
//   CommandBus.Replay()     re-runs VALIDATION (never execution) of every logged command against the
//                           current state, and round-trips each through JSON, to catch commands that
//                           cannot be resolved from ids alone.
//   CommandBus.Loopback     when true, every command is serialised to JSON and back before it runs —
//                           the no-network test that a command carries no live references.
// ============================================================================================
public static class CommandBus
{
    public static bool StrictOwnership = false;
    public static bool Loopback = false;

    /// > 0 while a command is executing, so NoteDirect can tell a routed call from a bypass.
    static int executing;
    public static bool Executing => executing > 0;

    /// Raised after a command ran (ok or not). A network host will broadcast from here.
    public static event System.Action<GameCommand, CommandResult> OnExecuted;

    // ---- Log (ring buffer) and counters ----
    public const int LogSize = 256;
    static readonly GameCommand[] log = new GameCommand[LogSize];
    static int logCount, logNext, seq;
    static readonly Dictionary<CommandType, int> issued = new Dictionary<CommandType, int>();
    static readonly Dictionary<CommandType, int> refused = new Dictionary<CommandType, int>();
    static readonly Dictionary<string, int> bypass = new Dictionary<string, int>();
    static int ownershipMismatches;

    // =====================================================================================
    // Issue
    // =====================================================================================
    public static CommandResult Issue(GameCommand cmd)
    {
        if (cmd == null) return CommandResult.Fail("no command");
        cmd.seq = ++seq;
        cmd.day = GameCalendar.TotalDays;

        if (Loopback)
        {
            string json = JsonUtility.ToJson(cmd);
            cmd = JsonUtility.FromJson<GameCommand>(json);
        }

        Record(cmd);
        Bump(issued, cmd.type);

        if (!Validate(cmd, out string why))
        {
            Bump(refused, cmd.type);
            if (GameMode.DevMode) Debug.LogWarning($"CommandBus: refused {cmd}: {why}");
            var fail = CommandResult.Fail(why);
            OnExecuted?.Invoke(cmd, fail);
            return fail;
        }

        CommandResult r;
        executing++;
        try { r = Execute(cmd); }
        finally { executing--; }
        OnExecuted?.Invoke(cmd, r);
        return r;
    }

    /// A command stamped with the local player and faction.
    public static GameCommand New(CommandType t)
        => new GameCommand(t) { player = LocalPlayer.Id, faction = LocalPlayer.FactionId };

    static void Record(GameCommand cmd)
    {
        log[logNext] = cmd;
        logNext = (logNext + 1) % LogSize;
        if (logCount < LogSize) logCount++;
    }

    static void Bump<T>(Dictionary<T, int> d, T k) { d.TryGetValue(k, out int n); d[k] = n + 1; }

    /// The logged commands, oldest first.
    public static List<GameCommand> Log()
    {
        var list = new List<GameCommand>(logCount);
        int start = (logNext - logCount + LogSize) % LogSize;
        for (int i = 0; i < logCount; i++) list.Add(log[(start + i) % LogSize]);
        return list;
    }

    public static void ClearLog()
    {
        System.Array.Clear(log, 0, LogSize);
        logCount = logNext = 0;
        issued.Clear(); refused.Clear(); bypass.Clear(); ownershipMismatches = 0;
    }

    // =====================================================================================
    // Bypass instrumentation
    // =====================================================================================
    /// Called from simulation entry points that only a PLAYER action should reach. If the bus is not
    /// executing, some UI path called the simulation directly: counted, and warned about in Dev Mode.
    public static void NoteDirect(string site)
    {
        if (executing > 0) return;
        bypass.TryGetValue(site, out int n);
        bypass[site] = n + 1;
        if (n == 0 && GameMode.DevMode)
            Debug.LogWarning($"CommandBus: '{site}' was called directly, not through CommandBus (co-op clients would not reach it).\n{System.Environment.StackTrace}");
    }

    // =====================================================================================
    // Validation — ids resolve, host-only rules, ownership (soft)
    // =====================================================================================
    public static bool Validate(GameCommand c, out string why)
    {
        why = null;
        if (c == null) { why = "no command"; return false; }
        if (FactionManager.Get(c.faction) == null) { why = $"unknown faction {c.faction}"; return false; }

        switch (c.type)
        {
            case CommandType.None: why = "empty command"; return false;

            // Ship orders: at least one named ship must still exist.
            case CommandType.UnitMove: case CommandType.UnitAction: case CommandType.UnitMoveVia:
                if (!NeedBody(c, out why)) return false;
                return NeedUnits(c, out why);
            case CommandType.UnitMovePoint: case CommandType.UnitMovePointVia:
            case CommandType.UnitSendHome: case CommandType.UnitStopAll: case CommandType.UnitSetPaused:
            case CommandType.UnitRemoveOrder: case CommandType.UnitDestroy:
            case CommandType.ReleaseFocus: case CommandType.SetHold: case CommandType.Withdraw:
            case CommandType.StanceShips: case CommandType.PromptShips:
                return NeedUnits(c, out why);
            case CommandType.UnitRefit:
                if (EntityIds.Design(c.s, c.a) == null) { why = $"no design \"{c.s}\""; return false; }
                return NeedUnits(c, out why);
            case CommandType.FocusShips:
                if (EntityIds.Unit(c.b) == null) { why = "the target no longer exists"; return false; }
                return NeedUnits(c, out why);
            case CommandType.FocusSquadron:
                if (EntityIds.Unit(c.b) == null) { why = "the target no longer exists"; return false; }
                return NeedSquadron(c.a, out why);
            case CommandType.FocusFleet:
                if (EntityIds.Unit(c.b) == null) { why = "the target no longer exists"; return false; }
                return NeedFleet(c.a, out why);

            case CommandType.SquadronFormation: case CommandType.SquadronProtocol: case CommandType.SquadronPatrol:
            case CommandType.SquadronClearPatrol: case CommandType.SquadronPatrolMode: case CommandType.SquadronRally:
            case CommandType.SquadronClearRally: case CommandType.SquadronRename:
                return NeedSquadron(c.a, out why);
            case CommandType.FleetRename: case CommandType.StanceFleet: case CommandType.PromptFleet:
                return NeedFleet(c.a, out why);
            case CommandType.ShipReinforce:
                if (c.a != 0 && !Squadrons.Valid(c.a)) { why = $"no squadron {c.a}"; return false; }
                return true;
            case CommandType.SquadronAssign: case CommandType.SquadronDisband:
                return NeedSquadron(c.a, out why);   // Assign with no ships empties the squadron
            case CommandType.SquadronAddTo:
                if (!NeedSquadron(c.a, out why)) return false;
                return NeedUnits(c, out why);
            case CommandType.SquadronDetach: case CommandType.SquadronSplit:
                return NeedUnits(c, out why);
            case CommandType.PromptGlobalCycle:
                return NeedHost(c, out why);

            case CommandType.ResearchEnqueue: case CommandType.ResearchPlan:
                if (TechDatabase.Get(c.s) == null) { why = $"unknown tech \"{c.s}\""; return false; }
                return true;
            case CommandType.ResearchRemove: case CommandType.ResearchPauseOrder:
                if (TechManager.Find(c.s) == null) { why = $"\"{c.s}\" is not being researched"; return false; }
                return true;
            case CommandType.ResearchUnplan: case CommandType.ResearchMove: case CommandType.ResearchMovePlanned:
            case CommandType.ResearchPauseAll:
                return true;

            case CommandType.ShipQueueType:
                if (c.body >= 0 && EntityIds.Body(c.body) == null) { why = "the shipyard's world no longer exists"; return false; }
                return true;
            case CommandType.ShipQueueDesign:
                if (EntityIds.Design(c.s, c.a) == null) { why = $"no design \"{c.s}\""; return false; }
                if (c.body >= 0 && EntityIds.Body(c.body) == null) { why = "the shipyard's world no longer exists"; return false; }
                return true;
            case CommandType.ShipCancel: case CommandType.ShipPause:
                if (EntityIds.ShipOrder(c.a) == null) { why = $"no ship order {c.a}"; return false; }
                return true;
            case CommandType.ShipMove:
                return true;

            case CommandType.SurfaceEnqueue: case CommandType.SurfaceEnqueueFixed: case CommandType.SurfacePlace:
            case CommandType.SurfaceDemolish: case CommandType.SurfaceRepairAll: case CommandType.TerraformBegin:
                return NeedBody(c, out why);
            case CommandType.SurfaceCancelJob: case CommandType.SurfacePauseJob: case CommandType.SurfaceReorderJob:
                if (!NeedBody(c, out why)) return false;
                if (EntityIds.Job(EntityIds.Body(c.body), c.b, c.c) == null) { why = "that construction site is gone"; return false; }
                return true;
            case CommandType.SurfaceUpgrade: case CommandType.SurfaceUpgradeLevel: case CommandType.SurfaceRepair:
                if (!NeedBody(c, out why)) return false;
                if (EntityIds.Building(EntityIds.Body(c.body), c.b, c.c) == null) { why = "that building is gone"; return false; }
                return true;
            case CommandType.TerraformCancel: case CommandType.TerraformPause:
                if (!NeedBody(c, out why)) return false;
                if (EntityIds.Terraform(EntityIds.Body(c.body), c.a) == null) { why = "that terraforming project is gone"; return false; }
                return true;

            case CommandType.BattleChoice:
                return true;
            case CommandType.TimeSet: case CommandType.TimeTogglePause:
                return NeedHost(c, out why);
        }
        why = $"no route for {c.type}";
        return false;
    }

    static bool NeedHost(GameCommand c, out string why)
    {
        why = c.player == LocalPlayer.HostId ? null : "only the host can do that";
        return why == null;
    }

    static bool NeedBody(GameCommand c, out string why)
    {
        why = EntityIds.Body(c.body) != null ? null : $"no world {c.body >> 16}:{c.body & 0xFFFF}";
        return why == null;
    }

    static bool NeedSquadron(int g, out string why) { why = Squadrons.Valid(g) ? null : $"no squadron {g}"; return why == null; }
    static bool NeedFleet(int f, out string why) { why = Fleets.Valid(f) ? null : $"no fleet {f}"; return why == null; }

    static bool NeedUnits(GameCommand c, out string why)
    {
        why = null;
        if (c.units == null || c.units.Length == 0) { why = "no ships named"; return false; }
        int found = 0, foreign = 0;
        foreach (int id in c.units)
        {
            var u = EntityIds.Unit(id);
            if (u == null) continue;
            found++;
            if (u.owner == null || u.owner.id != c.faction) foreign++;
        }
        if (found == 0) { why = "none of those ships exist any more"; return false; }
        if (foreign > 0)
        {
            ownershipMismatches += foreign;
            if (StrictOwnership) { why = "those ships are not yours"; return false; }
        }
        return true;
    }

    // Ships named by the command, with the ones the issuer may not command dropped under StrictOwnership.
    static List<Unit> Ships(GameCommand c)
    {
        var list = EntityIds.Units(c.units, out _);
        if (StrictOwnership) list.RemoveAll(u => u.owner == null || u.owner.id != c.faction);
        return list;
    }

    // =====================================================================================
    // Execution — exactly the call the UI used to make
    // =====================================================================================
    static CommandResult Execute(GameCommand c)
    {
        var um = UnitManager.Instance;
        var body = c.body >= 0 ? EntityIds.Body(c.body) : null;
        string msg;

        switch (c.type)
        {
            // ---- Ship orders ----
            case CommandType.UnitMove: um?.IssueMove(Ships(c), body, c.flag); return CommandResult.Ok();
            case CommandType.UnitMovePoint: um?.IssueMovePoint(Ships(c), c.point, c.flag, c.a != 0); return CommandResult.Ok();
            case CommandType.UnitAction: um?.IssueAction(Ships(c), (OrderKind)c.a, body, c.flag); return CommandResult.Ok();
            case CommandType.UnitMoveVia: um?.IssueMoveVia(Ships(c), body, (FtlMethod)c.a); return CommandResult.Ok();
            case CommandType.UnitMovePointVia: um?.IssueMovePointVia(Ships(c), c.point, c.flag, (FtlMethod)c.a); return CommandResult.Ok();
            case CommandType.UnitSendHome: um?.SendUnitsHome(Ships(c)); return CommandResult.Ok();
            case CommandType.UnitStopAll: foreach (var u in Ships(c)) um?.StopAll(u); return CommandResult.Ok();
            case CommandType.UnitSetPaused: foreach (var u in Ships(c)) um?.SetPaused(u, c.flag); return CommandResult.Ok();
            case CommandType.UnitRemoveOrder: foreach (var u in Ships(c)) um?.RemoveOrder(u, c.a); return CommandResult.Ok();
            case CommandType.UnitDestroy: foreach (var u in Ships(c)) um?.DestroyUnit(u, c.flag); return CommandResult.Ok();
            case CommandType.UnitRefit:
            {
                bool ok = false;
                var d = EntityIds.Design(c.s, c.a);
                foreach (var u in Ships(c)) ok |= um != null && um.QueueRefit(u, d);
                return ok ? CommandResult.Ok(true) : CommandResult.Fail("refit refused");
            }

            // ---- Combat orders ----
            case CommandType.FocusShips: CombatOrders.FocusSelection(Ships(c), EntityIds.Unit(c.b)); return CommandResult.Ok();
            case CommandType.FocusSquadron: CombatOrders.FocusSquadron(c.a, EntityIds.Unit(c.b)); return CommandResult.Ok();
            case CommandType.FocusFleet: CombatOrders.FocusFleet(c.a, EntityIds.Unit(c.b)); return CommandResult.Ok();
            case CommandType.ReleaseFocus: CombatOrders.ReleaseSelection(Ships(c)); return CommandResult.Ok();
            case CommandType.SetHold: CombatOrders.SetHold(Ships(c), c.flag); return CommandResult.Ok();
            case CommandType.Withdraw: return CommandResult.Ok(CombatOrders.Withdraw(Ships(c)));

            // ---- Squadrons and fleets ----
            case CommandType.SquadronFormation: Squadrons.SetFormation(c.a, (FleetFormationKind)c.b); return CommandResult.Ok();
            case CommandType.SquadronProtocol: Squadrons.SetProtocol(c.a, (SquadronProtocol)c.b); return CommandResult.Ok();
            case CommandType.SquadronPatrol:
                Squadrons.SetPatrol(c.a, new List<Vector3>(c.points ?? new Vector3[0]), (PatrolMode)c.b); return CommandResult.Ok();
            case CommandType.SquadronClearPatrol: Squadrons.ClearPatrol(c.a); return CommandResult.Ok();
            case CommandType.SquadronPatrolMode: Squadrons.SetPatrolMode(c.a, (PatrolMode)c.b); return CommandResult.Ok();
            case CommandType.SquadronRally: Squadrons.SetRally(c.a, c.point); return CommandResult.Ok();
            case CommandType.SquadronClearRally: Squadrons.ClearRally(c.a); return CommandResult.Ok();
            case CommandType.SquadronRename: Squadrons.Rename(c.a, c.s); return CommandResult.Ok();
            case CommandType.FleetRename: Fleets.Rename(c.a, c.s); return CommandResult.Ok();
            case CommandType.StanceFleet: FleetStance.SetFleet(c.a, (CombatStance)c.b); return CommandResult.Ok();
            case CommandType.StanceShips: FleetStance.SetShips(Ships(c), (CombatStance)c.b); return CommandResult.Ok();
            case CommandType.PromptFleet: BattlePrompt.SetFleet(c.a, (BattlePromptMode)c.b, c.c); return CommandResult.Ok();
            case CommandType.PromptShips: BattlePrompt.SetShips(Ships(c), (BattlePromptMode)c.b, c.c); return CommandResult.Ok();
            case CommandType.PromptGlobalCycle: BattlePrompt.CycleGlobal(); return CommandResult.Ok();
            case CommandType.ShipReinforce: um?.SetReinforceSquadron(c.a); return CommandResult.Ok();
            case CommandType.SquadronAssign: ControlGroups.Assign(c.a, Ships(c)); return CommandResult.Ok();
            case CommandType.SquadronAddTo: ControlGroups.AddTo(c.a, Ships(c)); return CommandResult.Ok();
            case CommandType.SquadronDetach: ControlGroups.Detach(Ships(c)); return CommandResult.Ok();
            case CommandType.SquadronSplit: return CommandResult.Ok(ControlGroups.Split(Ships(c)));
            case CommandType.SquadronDisband: ControlGroups.Disband(c.a); return CommandResult.Ok();

            // ---- Research ----
            case CommandType.ResearchEnqueue: return TechManager.Enqueue(c.s) ? CommandResult.Ok(true) : CommandResult.Fail("cannot queue that");
            case CommandType.ResearchRemove: TechManager.RemoveFromQueue(TechManager.QueuePosition(c.s)); return CommandResult.Ok();
            case CommandType.ResearchMove: TechManager.MoveOrder(c.a, c.b); return CommandResult.Ok();
            case CommandType.ResearchPauseAll: TechManager.SetPaused(c.flag); return CommandResult.Ok();
            case CommandType.ResearchPauseOrder: TechManager.SetOrderPaused(TechManager.Find(c.s), c.flag); return CommandResult.Ok();
            case CommandType.ResearchPlan: return Res(TechManager.PlanTech(c.s, out msg), msg);
            case CommandType.ResearchUnplan: return Res(TechManager.RemovePlanned(c.s, out msg), msg);
            case CommandType.ResearchMovePlanned: return Res(TechManager.MovePlanned(c.a, c.b, out msg), msg);

            // ---- Shipyards ----
            case CommandType.ShipQueueType: return um != null && um.QueueBuild((UnitType)c.a, body) ? CommandResult.Ok(true) : CommandResult.Fail("cannot build that");
            case CommandType.ShipQueueDesign: return um != null && um.QueueDesign(EntityIds.Design(c.s, c.a), body) ? CommandResult.Ok(true) : CommandResult.Fail("cannot build that");
            case CommandType.ShipCancel: um?.CancelOrder(EntityIds.ShipOrder(c.a)); return CommandResult.Ok();
            case CommandType.ShipPause: um?.SetOrderPaused(EntityIds.ShipOrder(c.a), c.flag); return CommandResult.Ok();
            case CommandType.ShipMove: um?.MoveOrder(c.a, c.b); return CommandResult.Ok();

            // ---- Surface building ----
            case CommandType.SurfaceEnqueue:
            {
                var merge = c.b >= 0 ? EntityIds.Building(body, c.b, c.c) : null;
                var job = SurfaceBuildQueue.Enqueue(body, (SurfaceBuildingType)c.a, EntityIds.UnpackCells(c.cells), merge, out msg);
                return job != null ? CommandResult.Ok(job, msg) : new CommandResult { ok = false, message = msg };
            }
            case CommandType.SurfaceEnqueueFixed:
            {
                var job = SurfaceBuildQueue.EnqueueFixed(body, (SurfaceBuildingType)c.a, c.b, c.c, c.d, out msg);
                return job != null ? CommandResult.Ok(job, msg) : new CommandResult { ok = false, message = msg };
            }
            case CommandType.SurfacePlace:
                return SurfaceBuildManager.Place(body, (SurfaceBuildingType)c.a, c.b, c.c, c.d) ? CommandResult.Ok(true) : CommandResult.Fail("cannot place that");
            case CommandType.SurfaceCancelJob: SurfaceBuildQueue.Cancel(body, EntityIds.Job(body, c.b, c.c)); return CommandResult.Ok();
            case CommandType.SurfacePauseJob: SurfaceBuildQueue.SetPaused(body, EntityIds.Job(body, c.b, c.c), c.flag); return CommandResult.Ok();
            case CommandType.SurfaceReorderJob: SurfaceBuildQueue.Reorder(body, EntityIds.Job(body, c.b, c.c), c.a); return CommandResult.Ok();
            case CommandType.SurfaceDemolish: return Res(BuildDemolition.Execute(body, EntityIds.UnpackCells(c.cells), out msg), msg);
            case CommandType.SurfaceUpgrade: return Res(SurfaceBuildManager.Upgrade(body, EntityIds.Building(body, c.b, c.c)), null);
            case CommandType.SurfaceUpgradeLevel: return Res(SurfaceBuildManager.UpgradeLevel(body, EntityIds.Building(body, c.b, c.c)), null);
            case CommandType.SurfaceRepair: return Res(SurfaceBuildManager.Repair(body, EntityIds.Building(body, c.b, c.c)), null);
            case CommandType.SurfaceRepairAll: return CommandResult.Ok(SurfaceBuildManager.RepairAll(body));

            // ---- Terraforming ----
            case CommandType.TerraformBegin:
                return TerraformManager.Instance != null && TerraformManager.Instance.Begin(body, (TerraformProjectType)c.a)
                    ? CommandResult.Ok(true) : CommandResult.Fail("cannot start that project");
            case CommandType.TerraformCancel: TerraformManager.Instance?.Cancel(EntityIds.Terraform(body, c.a)); return CommandResult.Ok();
            case CommandType.TerraformPause: TerraformManager.Instance?.SetPaused(EntityIds.Terraform(body, c.a), c.flag); return CommandResult.Ok();

            // ---- Battles and the clock ----
            case CommandType.BattleChoice: return CommandResult.Ok(null, StrategicBattle.Choose(c.flag));
            case CommandType.TimeSet: TimeControl.Set(c.f); return CommandResult.Ok();
            case CommandType.TimeTogglePause: TimeControl.TogglePause(); return CommandResult.Ok();
        }
        return CommandResult.Fail($"no route for {c.type}");
    }

    static CommandResult Res(bool ok, string msg) => new CommandResult { ok = ok, message = msg, local = ok };

    // =====================================================================================
    // Dev checks
    // =====================================================================================
    /// Re-run VALIDATION of every logged command against the current state (nothing is executed twice),
    /// and check each survives a JSON round trip unchanged. "Stale" is normal (the ship has since died);
    /// "no route" or a round-trip difference is a bug in the command layer.
    public static string Replay()
    {
        int ok = 0, stale = 0, noRoute = 0, roundTrip = 0;
        var sb = new StringBuilder();
        foreach (var c in Log())
        {
            if (c == null) continue;
            string a = JsonUtility.ToJson(c);
            string b = JsonUtility.ToJson(JsonUtility.FromJson<GameCommand>(a));
            if (a != b) { roundTrip++; sb.AppendLine($"  round trip differs: {c}"); }

            // Host-only commands validate as the issuer; ownership is not re-counted.
            int before = ownershipMismatches;
            bool valid = Validate(c, out string why);
            ownershipMismatches = before;
            if (valid) ok++;
            else if (why != null && why.StartsWith("no route")) { noRoute++; sb.AppendLine($"  NO ROUTE: {c}"); }
            else stale++;
        }
        string head = $"CommandBus.Replay: {logCount} logged — {ok} still valid, {stale} stale (target gone), {noRoute} without a route, {roundTrip} not round-trippable.";
        string text = head + (sb.Length > 0 ? "\n" + sb : "");
        Debug.Log(text);
        return text;
    }

    /// Counts per command type issued this session, refusals, ownership mismatches, and the direct calls
    /// (bypasses) the instrumentation caught.
    public static string Report()
    {
        var sb = new StringBuilder();
        int total = 0;
        foreach (var kv in issued) total += kv.Value;
        sb.AppendLine($"CommandBus.Report: {total} commands this session (log holds the last {logCount}). Loopback {(Loopback ? "ON" : "off")}, strict ownership {(StrictOwnership ? "ON" : "off")}.");
        var types = new List<CommandType>(issued.Keys);
        types.Sort((x, y) => issued[y].CompareTo(issued[x]));
        foreach (var t in types)
        {
            refused.TryGetValue(t, out int r);
            sb.AppendLine($"  {t,-22} {issued[t],5}{(r > 0 ? $"  ({r} refused)" : "")}");
        }
        if (ownershipMismatches > 0) sb.AppendLine($"  Ships commanded that the issuing faction does not own: {ownershipMismatches} (allowed while StrictOwnership is off).");
        if (bypass.Count == 0) sb.AppendLine("  Bypasses: none seen.");
        else
        {
            sb.AppendLine("  BYPASSES (simulation changed without the bus — route these):");
            foreach (var kv in bypass) sb.AppendLine($"    {kv.Key}  x{kv.Value}");
        }
        string text = sb.ToString();
        Debug.Log(text);
        return text;
    }
}
