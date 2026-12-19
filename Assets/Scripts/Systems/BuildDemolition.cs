using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// DEMOLITION MODE — Placement Mode's opposite number
//
// Deliberately the same shape as BuildPlacement, because it is the same interaction run backwards: you
// enter a mode, you paint tiles, a panel appears under what you painted, and nothing happens until you
// confirm. A player who has learned one has learned the other, and the alternative — a Demolish button
// on a list somewhere that tears down a whole twenty-tile farm — is not the same verb at all.
//
// ---- WHAT IS DIFFERENT, and why ----
//
//   NO ADJACENCY RULE. Painting a building needs one because the result has to be a legal shape.
//   Un-painting does not: any set of built tiles is a legal thing to want gone, including four corners
//   of four different buildings at once. Forcing connectivity here would be a rule with nothing behind
//   it.
//
//   NO RESOURCE CAP, obviously — this pays out rather than in.
//
//   ONLY TILES WITH SOMETHING ON THEM. Painting bare ground in demolition mode is not an error worth a
//   red label; it is a miss, and it is silently ignored the way dragging across empty space in any
//   paint tool is.
//
//   A SECOND CONFIRMATION when the removal would SPLIT a building into disconnected pieces. That is the
//   one outcome the player cannot read off the tiles they clicked: take the waist out of an hourglass
//   farm and you have two farms, with two efficiency figures, two entries in every list, and a merge
//   rule that will not put them back together because they no longer touch. See
//   SurfaceBuildManager.WouldSplitInto — the count in the warning is the count you get, because both
//   come from the same flood fill.
// ============================================================================================
public static class BuildDemolition
{
    public static bool Active { get; private set; }
    public static CelestialBody Body { get; private set; }

    static readonly HashSet<Vector2Int> cells = new HashSet<Vector2Int>();

    public static IReadOnlyCollection<Vector2Int> Cells => cells;
    public static int Tiles => cells.Count;
    public static bool HasCell(Vector2Int c) => cells.Contains(c);

    /// Bumped on every change to the selection or the split question, so the Planet View can redraw the
    /// selection and re-run the (flood-filling) split summary only when something actually changed
    /// rather than every frame the mode is open.
    public static int Version { get; private set; }

    /// The player has confirmed once and is being asked about a split. Nothing is torn down until this
    /// is confirmed in turn, and cancelling here returns to the painted selection rather than clearing
    /// it — the whole point of the second question is that "no, not like that" is a likely answer, and
    /// it should not cost the work of re-selecting.
    public static bool AwaitingSplitConfirm { get; private set; }

    public static bool IsFor(CelestialBody b) => Active && Body == b;

    public static void Begin(CelestialBody b)
    {
        Active = true;
        Body = b;
        AwaitingSplitConfirm = false;
        cells.Clear();
        Version++;
    }

    public static void Cancel()
    {
        Active = false;
        Body = null;
        AwaitingSplitConfirm = false;
        cells.Clear();
        Version++;
    }

    /// Drop the selection but stay in the mode.
    public static void ClearShape()
    {
        cells.Clear();
        AwaitingSplitConfirm = false;
        Version++;
    }

    // ---- Painting ----

    /// Add one built cell to the selection. Silently ignores bare ground — see the header.
    public static bool Paint(Vector2Int cell)
    {
        if (!Active || Body?.surface == null) return false;
        if (cells.Contains(cell)) return false;
        var hit = SurfaceBuildManager.At(Body, cell.x, cell.y);
        if (hit == null)
        {
            // NOT FULLY BUILT YET (2026-12-09): a construction site is a queue job, not a building. It is
            // selected whole — a half-built farm has no smaller version — and demolishing it cancels the
            // job for a FULL refund of what was paid (SurfaceBuildQueue.Cancel).
            var job = SurfaceBuildQueue.JobAt(Body, cell.x, cell.y);
            if (job?.cells == null) return false;
            AwaitingSplitConfirm = false;
            Version++;
            foreach (var c in job.cells) cells.Add(c);
            return true;
        }

        // A change to what is selected invalidates a split question that was asked about the old
        // selection. Without this, painting one more tile while the second confirm was up would leave
        // the panel asking about a split that the new selection might not even cause.
        AwaitingSplitConfirm = false;
        Version++;

        // A FIXED STRUCTURE COMES DOWN WHOLE. A spaceport, a shipyard or a capitol has no smaller version
        // of itself — its cost and output are authored for the whole footprint — and a partial teardown
        // used to leave three tiles of capitol behind as a drawn shape, which then picked up the drawn
        // size multiplier and produced MORE than the intact building had.
        if (ComesDownWhole(hit))
        {
            foreach (var c in SurfaceBuildingDatabase.Footprint(hit)) cells.Add(c);
            return true;
        }

        cells.Add(cell);
        return true;
    }

    /// Does this building only ever come down as a whole? True for the fixed-footprint classes.
    public static bool ComesDownWhole(PlacedBuilding p)
        => p != null && p.Info != null && p.Info.drawMode == BuildDrawMode.Fixed;

    /// Take one cell back out of the selection — the eraser, for a drag that went one tile too far.
    public static bool Unpaint(Vector2Int cell)
    {
        if (!Active || !cells.Contains(cell)) return false;

        // The eraser's half of the rule above: un-selecting part of a fixed structure un-selects all of it,
        // or the selection could still end up holding a piece of one.
        var hit = SurfaceBuildManager.At(Body, cell.x, cell.y);
        var site = hit == null ? SurfaceBuildQueue.JobAt(Body, cell.x, cell.y) : null;
        if (ComesDownWhole(hit))
            foreach (var c in SurfaceBuildingDatabase.Footprint(hit)) cells.Remove(c);
        else if (site?.cells != null)
            foreach (var c in site.cells) cells.Remove(c);
        else cells.Remove(cell);

        AwaitingSplitConfirm = false;
        Version++;
        return true;
    }

    /// Select an entire building at once. The common case by far: most demolition is "remove that".
    public static void PaintWhole(PlacedBuilding p)
    {
        if (!Active || p == null) return;
        AwaitingSplitConfirm = false;
        Version++;
        foreach (var c in SurfaceBuildingDatabase.Footprint(p)) cells.Add(c);
    }

    // ---- What would happen ----

    /// Every building the current selection touches.
    public static List<PlacedBuilding> Affected()
    {
        var list = new List<PlacedBuilding>();
        if (!Active || Body == null) return list;

        foreach (var p in SurfaceBuildManager.On(Body))
            foreach (var c in SurfaceBuildingDatabase.Footprint(p))
                if (cells.Contains(c)) { list.Add(p); break; }
        return list;
    }

    /// Every construction site (queued job, not yet fully built) the selection touches. These are
    /// cancelled whole on Confirm, refunding everything paid.
    public static List<SurfaceBuildJob> AffectedJobs()
    {
        var list = new List<SurfaceBuildJob>();
        if (!Active || Body == null) return list;
        var queue = SurfaceBuildQueue.Peek(Body);
        if (queue == null) return list;
        foreach (var job in queue)
        {
            if (job?.cells == null) continue;
            foreach (var c in job.cells)
                if (cells.Contains(c)) { list.Add(job); break; }
        }
        return list;
    }

    /// How many buildings would be left in pieces, and how many pieces in total.
    ///
    /// Counted across every affected building, because one selection can split two of them at once — a
    /// line drawn across a field of farmland is exactly that gesture.
    public static void SplitSummary(out int buildingsSplit, out int extraPieces)
    {
        buildingsSplit = 0;
        extraPieces = 0;
        if (!Active) return;

        foreach (var p in Affected())
        {
            int pieces = SurfaceBuildManager.WouldSplitInto(p, cells);
            if (pieces <= 1) continue;      // 0 = destroyed outright, 1 = still one building
            buildingsSplit++;
            extraPieces += pieces - 1;
        }
    }

    public static bool WouldSplit
    {
        get { SplitSummary(out int n, out _); return n > 0; }
    }

    /// How many buildings the selection would destroy completely.
    public static int WouldDestroy()
    {
        int n = 0;
        foreach (var p in Affected())
            if (SurfaceBuildManager.WouldSplitInto(p, cells) == 0) n++;
        return n;
    }

    /// What Confirm would give back: 85% (rounded up, per resource) of what the fully built structures
    /// cost, plus EVERYTHING paid for the construction sites in the selection.
    public static void Refund(out int metal, out int energy)
    {
        SurfaceBuildManager.DemolishRefundFor(Body, cells, out metal, out energy);
        foreach (var job in AffectedJobs())
        {
            metal += job.metalPaid;
            energy += job.energyPaid;
        }
    }

    /// The selection's refund split by kind, for the readouts: fully built (85%) and under construction (100%).
    public static void RefundParts(out int builtMetal, out int builtEnergy, out int siteMetal, out int siteEnergy, out int sites)
    {
        SurfaceBuildManager.DemolishRefundFor(Body, cells, out builtMetal, out builtEnergy);
        siteMetal = siteEnergy = sites = 0;
        foreach (var job in AffectedJobs())
        {
            siteMetal += job.metalPaid;
            siteEnergy += job.energyPaid;
            sites++;
        }
    }

    public static bool CanConfirm(out string why)
    {
        why = null;
        if (!Active) { why = "not demolishing anything"; return false; }
        if (Body == null || Body.owner != FactionManager.Player) { why = "this world isn't yours"; return false; }
        if (cells.Count == 0) { why = "nothing selected"; return false; }
        return true;
    }

    /// First Confirm. Either does the work, or raises the split question and waits.
    ///
    /// Returns true only when something was actually torn down, so a caller can tell "done" from "asked
    /// you something" without inspecting the state itself.
    public static bool Confirm(out string why)
    {
        if (!CanConfirm(out why)) return false;

        if (!AwaitingSplitConfirm && WouldSplit)
        {
            AwaitingSplitConfirm = true;
            Version++;
            return false;
        }

        return ConfirmSplit(out why);
    }

    /// Second Confirm — or the only one, when there is no split to warn about.
    public static bool ConfirmSplit(out string why)
    {
        if (!CanConfirm(out why)) return false;

        // 2026-12-19 co-op: the selection is this player's (UI state); tearing down is a command (CommandBus).
        bool done = PlayerCommands.Demolish(Body, cells, out why);

        AwaitingSplitConfirm = false;
        cells.Clear();
        Version++;
        return done;
    }

    /// The demolition itself, run by CommandBus (SurfaceDemolish) from the cells alone.
    public static bool Execute(CelestialBody b, List<Vector2Int> cellList, out string why)
    {
        why = null;
        var set = new HashSet<Vector2Int>(cellList);
        AutoRoads.NotePlayerCleared(b, set);   // 2026-12-14 auto-roads: a road the player bulldozes is never rebuilt
        // Construction sites first: cancelled whole, refunding everything paid. Their cells never overlap
        // a standing building's (a site's ground is reserved), so DemolishCells below cannot see them.
        int removed = 0;
        var queue = SurfaceBuildQueue.Peek(b);
        if (queue != null)
            foreach (var job in new List<SurfaceBuildJob>(queue))
            {
                if (job?.cells == null) continue;
                bool hit = false;
                foreach (var c in job.cells) if (set.Contains(c)) { hit = true; break; }
                if (!hit) continue;
                removed += job.Tiles;
                SurfaceBuildQueue.Cancel(b, job);
            }
        removed += SurfaceBuildManager.DemolishCells(b, set);

        if (removed <= 0) { why = "nothing came down"; return false; }
        return true;
    }

    /// Back out of the split question, keeping the selection so it can be adjusted.
    public static void CancelSplitConfirm() { AwaitingSplitConfirm = false; Version++; }
}
