using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// SHIP DESIGNER — TURN, ROLL, FLIP ANY PART; SURFACE-AWARE MOUNTING (2026-12-14)
//
// Jacob: "We should be able to rotate and flip building parts in the ship editor so we can place them in
// different parts and places on the different geometries of the ship."
//   * Every placeable part turns now (ShipDesign.IsDirectional): drives, structure and shaped plates as before,
//     and every SYSTEM except a spinal mount. A system's rot says which face of its cell its fitting stands on
//     (its up) and which way the fitting points (its forward; a gun's barrel follows its firing facing instead),
//     rolled (ShipDesign.RotRoll) and flipped (the reflection flag) as set. Unturned systems (rot 0) keep the old
//     automatic mounting, so every old ship looks and plays the same.
//   * Keys: R yaw, Shift+R pitch, Alt+R roll, M flip (mirror image) — over a placed part they turn THAT part (and
//     its mirror twins), over empty space they turn the brush. Tool-row buttons Roll / Flip / Upright do the
//     same; Upright puts the brush back to "auto".
//   * SURFACE-AWARE (auto-orient on, brush upright): a new system stands on the face of its cell that looks out of
//     the local hull surface (ShipShapes.MountDir: away from the surrounding mass and along neighbouring slopes'
//     cut faces, snapped to an axis, only faces with nothing against them) — a sensor on the side of a sloped
//     prow, a turret under the belly. A gun mounted on a side wall faces out of that wall by default.
//     LIMIT (documented): firing arcs stay horizontal (facing 1..8, 45° steps: combat is resolved in the plane),
//     so a belly or dorsal gun's arc is its horizontal facing; only the model stands on the chosen face.
//   * The placement preview carries an orientation gizmo: a gold arrow forward, a cyan arrow up and a short
//     magenta arrow to the part's own right (it swaps sides when flipped).
// ============================================================================================
public partial class ShipDesignerWindow
{
    UnityEngine.UI.Button rollButton, flipButton;

    /// Systems (not spinal) whose brush is upright (a gun's may carry its facing in the yaw) take their mount
    /// from the surface under auto-orient.
    bool SysAutoApplies(ComponentDef c)
        => autoOrient && c != null && !ShipDesign.IsArmour(c) && !c.structure && c.kind != ComponentKind.Thruster && !c.spinal
           && (brushRot & ~3) == 0 && (brushRot == 0 || (ShipDesign.HasArc(c) && !c.spinal));

    /// The design's cells by ShipDesign.CellKey, cached until the design changes (shared with auto-orient).
    Dictionary<int, ShipDesignPart> L5Cells()
    {
        if (l5At == null || !ReferenceEquals(l5AtSig, l3GeoSig) || stroke != Stroke.None)
        {
            l5At = new Dictionary<int, ShipDesignPart>(working.parts.Count);
            foreach (var p in working.parts) l5At[ShipDesign.CellKey(p.x, p.y, p.z)] = p;
            l5AtSig = stroke != Stroke.None ? null : l3GeoSig;
            l5AutoKey = long.MinValue;
        }
        return l5At;
    }

    /// Surface-aware: the rot that stands a new system at `cell` on the face looking out of the hull there (keeping
    /// a gun's brush yaw as its forward where it can). Upright (the brush's own) on an open top or when buried.
    byte SystemRotAt(ComponentDef c, Vector3Int cell)
    {
        var at = L5Cells();
        int d = ShipShapes.MountDir(at, cell.x, cell.y, cell.z);
        int yaw = ShipDesign.RotYaw(brushRot);
        byte upright = ShipDesign.MakeRot(yaw, 0);
        if (d <= 0) return upright;
        return ShipShapes.RotWithUp(d, ShipPieces.Forward(upright));
    }

    /// Degrees clockwise from the bow of a horizontal lattice direction.
    static int DegOfDir(Vector3Int v) => v.x > 0 ? 0 : v.y > 0 ? 90 : v.x < 0 ? 180 : 270;

    /// The face a rot stands a system on, in words ("on top", "on the starboard side", "under the belly").
    static string MountText(int rot)
    {
        var u = ShipPieces.Up(rot);
        if (u.z > 0) return "on top";
        if (u.z < 0) return "under the belly";
        if (u.x > 0) return "on the bow face";
        if (u.x < 0) return "on the stern face";
        return u.y > 0 ? "on the starboard side" : "on the port side";
    }

    /// "Laser: stands on the starboard side, faces ahead, rolled 90°, flipped".
    string PartOrientText(ComponentDef c, int rot, int facingDeg)
    {
        if (c == null) return OrientText(rot);
        if (ShipDesign.IsArmour(c) || c.structure || c.kind == ComponentKind.Thruster) return OrientText(rot);
        var sb = new System.Text.StringBuilder();
        sb.Append(rot == 0 ? "stands where there is room (auto)" : "stands " + MountText(rot));
        if (ShipDesign.HasArc(c) && !c.spinal) sb.Append(", fires ").Append(ShipDesign.FacingName(facingDeg));
        else if (rot != 0) sb.Append(", points ").Append(DirName(ShipPieces.Forward(rot)));
        int roll = ShipDesign.RotRoll(rot);
        if (roll != 0) sb.Append($", rolled {roll * 90}°");
        if (ShipDesign.RotFlip(rot)) sb.Append(", flipped");
        return sb.ToString();
    }

    // ---- flip ----------------------------------------------------------------------------------------
    /// M / the Flip button: mirror the part under the cursor (its mirror twins with it), else the brush.
    void FlipAtCursor()
    {
        var p = IsCell(hover) ? working.At(hover.x, hover.y, hover.z) : null;
        var c = p != null ? ShipComponents.Get(p.id) : null;
        if (p != null && c != null)
        {
            if (!ShipDesign.IsDirectional(c, p)) { SetStatus($"{c.name} has nothing to flip (a plain cube or a spinal mount).", false); return; }
            PushUndo();
            byte r = (byte)(p.rot ^ ShipDesign.RotFlipBit);
            if (p.shape > 16 && ShipShapes.Known(p.shape) && !c.structure) r = ShipShapes.Canonical(p.shape, r);   // a plate's mirror image is a turn
            p.rot = r;
            if (AnyMirror)
                foreach (var kv in MirrorCopies(hover))
                {
                    var tw = working.At(kv.Value.x, kv.Value.y, kv.Value.z);
                    if (tw != null && tw.id == p.id && ShipDesign.IsDirectional(c, tw)) tw.rot = ShipPieces.MirrorPieceRot(c, tw.shape, p.rot, kv.Key);
                }
            SetStatus($"{c.name} flipped: {PartOrientText(c, p.rot, FacingAt(p))}.", true);
            RefreshEdit();
            return;
        }
        TakeBrushFromAuto();
        brushRot = (byte)(brushRot ^ ShipDesign.RotFlipBit);
        l3PreviewKey = long.MinValue;
        var bc = ShipComponents.Get(selectedComponent);
        SetStatus($"Brush {(ShipDesign.RotFlip(brushRot) ? "flipped (new parts are mirror images)" : "unflipped")}: new parts {PartOrientText(bc, brushRot, ShipDesign.RotYaw(brushRot) * 90)}. M flips back.", true);
    }

    int FacingAt(ShipDesignPart p)
    {
        var sys = working.SystemAt(p.x, p.y, p.z);
        return sys != null ? working.FacingOf(sys) : 0;
    }

    /// Upright: the brush back to its first turn (auto-orient decides again).
    void UprightBrush()
    {
        brushRot = 0;
        l5ManualCell = NoCell;
        l3PreviewKey = long.MinValue;
        SetStatus(autoOrient ? "Brush upright: auto-orient decides how new parts sit (K turns it off)." : "Brush upright: new parts sit upright, facing ahead.", true);
    }

    /// Tool-row buttons (after Mirror): Roll, Flip, Upright.
    void BuildOrientButtons(Transform row)
    {
        rollButton = Btn(row, "Roll", RollAtCursor, 40f);
        UIFactory.Tooltip(rollButton.gameObject, "Roll (Alt+R): a quarter turn about the part's own forward axis — the part under the pointer, " +
            "else the brush. Rolling a system moves its fitting round the cell: top, side, belly, other side. R turns (yaw), Shift+R pitches.");
        flipButton = Btn(row, "Flip", FlipAtCursor, 40f);
        UIFactory.Tooltip(flipButton.gameObject, "Flip (M): make the part its mirror image (left and right swap) — the part under the pointer " +
            "(and its mirror twins), else the brush.");
        var up = Btn(row, "Upright", UprightBrush, 56f);
        UIFactory.Tooltip(up.gameObject, "Put the brush back upright, facing ahead, unflipped: auto-orient (K) places shaped plates and stands " +
            "systems on the open face of the hull again.");
    }

    // ---- the preview gizmo ---------------------------------------------------------------------------
    static readonly Color GizmoFwd = new Color(1f, 0.78f, 0.2f, 1f), GizmoUp = new Color(0.3f, 0.9f, 1f, 1f), GizmoRight = new Color(1f, 0.35f, 0.85f, 1f);

    /// Forward / up / right arrows for a part turned by `rot` at model-space `centre` (a gun's forward is its
    /// firing facing), each its own tinted preview segment. Nothing for parts that do not turn.
    void L5Gizmo(GenMesh gm, ComponentDef c, Vector3 centre, byte rot, int facingDeg)
    {
        if (c == null || c.spinal) return;
        if (ShipDesign.IsArmour(c) && BrushShapeFor(c) == 0) return;
        Vector3 up = ShipPieceKit.ModelDir(ShipPieces.Up(rot));
        Vector3 fwd = ShipPieceKit.ModelDir(ShipPieces.Forward(rot));
        if (ShipDesign.HasArc(c))
        {
            float r = facingDeg * Mathf.Deg2Rad;
            Vector3 fd = new Vector3(Mathf.Sin(r), 0f, Mathf.Cos(r));
            Vector3 pr = fd - up * Vector3.Dot(fd, up);
            fwd = pr.sqrMagnitude > 0.25f ? pr.normalized : fd;
        }
        Vector3 right = Vector3.Cross(up, fwd);
        if (ShipDesign.RotFlip(rot)) right = -right;
        GizmoSeg(gm, GizmoFwd); ShipPieceKit.Arrow(gm, centre, centre + fwd * 0.95f, 0.035f);
        GizmoSeg(gm, GizmoUp); ShipPieceKit.Arrow(gm, centre, centre + up * 0.75f, 0.03f);
        GizmoSeg(gm, GizmoRight); ShipPieceKit.Arrow(gm, centre, centre + right * 0.5f, 0.025f);
    }

    void GizmoSeg(GenMesh gm, Color tint) { l3Starts.Add(gm.v.Count); l3Tints.Add(tint); l3Muls.Add(1.15f); }
}
