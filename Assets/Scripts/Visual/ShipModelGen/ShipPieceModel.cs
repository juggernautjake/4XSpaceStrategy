using UnityEngine;

// ============================================================================================
// SHIP PIECE MODEL (2026-12-14, designer pieces pass) — the in-game model of a LATTICE design, built from the
// same per-piece meshes the designer's 3D build view shows (ShipPieceKit), with real Z layers: every cell
// sits at its own height, wings and struts stick out where they were placed, drives point where they were
// turned. Replaces the plan projection (ShipDesign.PlanView) those designs were meshed from before.
//
// Which designs: ShipBlueprint.From sets bp.usePieces for a design that uses the lattice (a tile off layer 0
// or any rot), a lattice plate shape (codes 17+) or a structure piece (strut / spine / wing / fin) — none
// of which the hull-shell generator can show — or for every design when the player turns on
// "Graphics.DesignedShipPieces" (UsePiecesForAll). A plain flat design keeps the hull-shell generator
// (smoothed hull, merged modules), so existing ships look exactly as before.
//
// Output: the same ShipGenResult as ShipModelGen.BuildData (hi / mid / lo, hardpoints for the combat FX:
// gun muzzles, nozzles, reactors, shields, hangar doors). No moving parts (parts empty = use hi).
// Pure (runs on the designer's worker thread too).
// ============================================================================================
public static class ShipPieceModel
{
    const string PrefKey = "Graphics.DesignedShipPieces";
    static int pref = -1;

    /// Every designed ship drawn from its pieces (true), or only lattice designs (false, the default).
    public static bool UsePiecesForAll
    {
        get { if (pref < 0) pref = PlayerPrefs.GetInt(PrefKey, 0) != 0 ? 1 : 0; return pref == 1; }
    }

    public static void SetUsePiecesForAll(bool on)
    {
        if (UsePiecesForAll == on) return;
        pref = on ? 1 : 0;
        PlayerPrefs.SetInt(PrefKey, pref);
        PlayerPrefs.Save();
        var r = UnitModelRenderer.Instance;
        if (r != null) r.RebuildAll();
    }

    /// Does this design need the piece mesher (main thread)? See the header.
    public static bool Wants(ShipDesign d)
    {
        if (d == null) return false;
        if (UsePiecesForAll) return true;
        foreach (var p in d.parts)
        {
            if (p.z != 0 || p.rot != 0 || p.shape > 16) return true;
            var c = ShipComponents.Get(p.id);
            if (c != null && c.structure) return true;
        }
        return false;
    }

    /// The model (any thread). Null when there is nothing to draw.
    public static ShipGenResult Build(ShipBlueprint bp, CivShipStyle st)
    {
        if (bp == null || bp.pieces == null || bp.pieces.Length == 0) return null;
        ShipModelGen.Budget(bp.hull, out int bh, out int bm, out int bl);
        var pf = ShipPieceKit.ProfileOf(bp.civ);

        var o = new ShipGenOut();
        var hi = new GenMesh();
        ShipPieceKit.EmitAll(hi, bp.pieces, pf, 0, o);
        if (hi.TriCount > bh)
        {
            o = new ShipGenOut();
            hi = new GenMesh();
            ShipPieceKit.EmitAll(hi, bp.pieces, pf, 1, o);
        }
        var mid = new GenMesh();
        ShipPieceKit.EmitAll(mid, bp.pieces, pf, 1, null);
        if (mid.TriCount > bm) { mid = new GenMesh(); ShipPieceKit.EmitAll(mid, bp.pieces, pf, 2, null); }
        var lo = new GenMesh();
        ShipPieceKit.EmitAll(lo, bp.pieces, pf, 2, null);
        if (hi.v.Count == 0) return null;

        Vector3 mn = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue), mx = -mn;
        foreach (var p in hi.v) { mn = Vector3.Min(mn, p); mx = Vector3.Max(mx, p); }
        Vector3 centre = (mn + mx) * 0.5f;
        for (int i = 0; i < o.nozzleP.Count; i++) o.nozzleP[i] -= centre;
        for (int i = 0; i < o.gunP.Count; i++) o.gunP[i] -= centre;
        for (int i = 0; i < o.reactorP.Count; i++) o.reactorP[i] -= centre;
        for (int i = 0; i < o.shieldP.Count; i++) o.shieldP[i] -= centre;
        for (int i = 0; i < o.hangarP.Count; i++) o.hangarP[i] -= centre;

        return new ShipGenResult
        {
            hi = ShipModelGen.Pack(hi, centre), mid = ShipModelGen.Pack(mid, centre), lo = ShipModelGen.Pack(lo, centre),
            hiBody = null, parts = new System.Collections.Generic.List<GenPartOut>(),
            hardpoints = o, tiles = bp.tiles, hull = bp.hull,
        };
    }
}
