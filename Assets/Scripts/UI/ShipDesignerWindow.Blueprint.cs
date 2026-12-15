using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

// ============================================================================================
// SHIP DESIGNER — 3D BUILD VIEW AIDS (2026-12-14, P4 of the 3D lattice designer; MASTER-OUTLINE §9; plan
// dev-requests/planning/2026-12-14-designer-3d-plan.md §6–7)
//
// BLUEPRINT BOX. The lattice's bounding box carries, on each of its six inner faces, a white orthographic
// outline of the placed parts (top + bottom = the plan, port + starboard = the profile, bow + stern = the
// cross-section), drawn as DOUBLE edge lines like a draughtsman's blueprint. It is rebuilt only when the set
// of placed cells changes (place / move / delete), never on hover.
//
// LATTICE. The slice's grid lines (toggle "Lattice" on the slice bar, on by default) fade to a whisper when
// you are idle and come back while you work; while you are placing, small dots mark every point on the
// slice where the selected component can go (PaintVerdict).
//
// SNAP. "Snap" cycles Off / Weak / Strong: when the pointer is over a point the brush can't use, it is pulled
// to the nearest valid point within 1 (weak) or 2 (strong) cells on the slice. Only while hovering / pressing,
// never in the middle of a stroke (a drag would jump). Remembered in PlayerPrefs.
//
// FORWARD ARROW. A gold arrow ahead of the bow, ships only, follows the tool row's forward-arrow toggle
// (default on).
//
// FIRING ARCS. A weapon's arc as a flat translucent fan at its mount's layer, in the weapon's colour — the
// hovered system's, or every weapon's with "Arcs" on (same rule as the Plan board's wedges).
// ============================================================================================
public partial class ShipDesignerWindow
{
    const string SnapPrefKey = "ShipDesigner.Snap";
    bool l3LatticeOn = true;
    int l3Snap = 1;                      // 0 off, 1 weak (1 cell), 2 strong (2 cells)
    float l3LastActive;                  // Time.unscaledTime of the last pointer / camera activity
    float l3GridAlpha = 0.16f;
    UnityEngine.UI.Button l3LatticeButton, l3SnapButton;

    GameObject l3Box, l3Dots, l3Arcs, l3Arrow;
    Mesh l3BoxMesh, l3DotsMesh, l3ArcsMesh, l3ArrowMesh;
    Material l3BoxMat, l3DotsMat, l3ArcsMat, l3ArrowMat;
    int l3BoxSig = int.MinValue;
    readonly HashSet<int> l3Valid = new HashSet<int>();   // valid brush points on the slice (CellKey)
    string l3ValidKey;                   // what l3Valid was computed for
    int l3ArcsSig = int.MinValue;

    // ---- setup / teardown ---------------------------------------------------------------------------
    void L4Ensure()
    {
        if (l3Box != null || l3Stage == null) return;
        try { l3Snap = Mathf.Clamp(PlayerPrefs.GetInt(SnapPrefKey, 1), 0, 2); } catch { l3Snap = 1; }
        l3Box = L3MeshObject("BlueprintBox", out l3BoxMesh);
        l3BoxMat = L3Transparent(new Color(1f, 1f, 1f, 0.55f));
        l3Box.GetComponent<MeshRenderer>().sharedMaterial = l3BoxMat;
        l3Dots = L3MeshObject("ValidDots", out l3DotsMesh);
        l3DotsMat = L3Transparent(new Color(0.45f, 1f, 0.55f, 0.75f));
        l3Dots.GetComponent<MeshRenderer>().sharedMaterial = l3DotsMat;
        l3Arcs = L3MeshObject("Arcs", out l3ArcsMesh);
        l3ArcsMat = new Material(SpaceMaterials.SpriteShader());   // vertex-coloured, alpha-blended, no culling
        l3Arcs.GetComponent<MeshRenderer>().sharedMaterial = l3ArcsMat;
        l3Arrow = L3MeshObject("ForwardArrow", out l3ArrowMesh);
        l3ArrowMat = L3Transparent(new Color(1f, 0.8f, 0.3f, 0.8f));
        l3Arrow.GetComponent<MeshRenderer>().sharedMaterial = l3ArrowMat;
        L4BuildArrow();
        L3RefreshBar();
    }

    void CloseBlueprint()
    {
        if (l3BoxMesh != null) { Destroy(l3BoxMesh); l3BoxMesh = null; }
        if (l3DotsMesh != null) { Destroy(l3DotsMesh); l3DotsMesh = null; }
        if (l3ArcsMesh != null) { Destroy(l3ArcsMesh); l3ArcsMesh = null; }
        if (l3ArrowMesh != null) { Destroy(l3ArrowMesh); l3ArrowMesh = null; }
        if (l3BoxMat != null) { Destroy(l3BoxMat); l3BoxMat = null; }
        if (l3DotsMat != null) { Destroy(l3DotsMat); l3DotsMat = null; }
        if (l3ArcsMat != null) { Destroy(l3ArcsMat); l3ArcsMat = null; }
        if (l3ArrowMat != null) { Destroy(l3ArrowMat); l3ArrowMat = null; }
        l3Box = l3Dots = l3Arcs = l3Arrow = null;   // the objects go with the stage
        l3BoxSig = l3ArcsSig = int.MinValue;
        l3ValidKey = null;
    }

    /// The slice bar's extra buttons (called from L3BuildUi).
    void L4BarButtons(Transform bar)
    {
        Spacer(bar, 10f);
        l3LatticeButton = Btn(bar, "Lattice", L4ToggleLattice, 54f);
        UIFactory.Tooltip(l3LatticeButton.gameObject, "The slice's grid lines (they fade while you're idle) and, while you place, dots on every point the selected component can go.");
        l3SnapButton = Btn(bar, "Snap", L4CycleSnap, 78f);
        UIFactory.Tooltip(l3SnapButton.gameObject, "Magnetic snap: Off / Weak (1 cell) / Strong (2 cells). Over a point the brush can't use, the cursor is pulled to the nearest one it can.");
    }

    void L4RefreshBar()
    {
        if (l3LatticeButton != null) l3LatticeButton.GetComponent<Image>().color = l3LatticeOn ? UITheme.ButtonActive : UITheme.ButtonBg;
        if (l3SnapButton != null)
        {
            l3SnapButton.GetComponent<Image>().color = l3Snap > 0 ? UITheme.ButtonActive : UITheme.ButtonBg;
            var t = l3SnapButton.GetComponentInChildren<TMP_Text>();
            if (t != null) t.text = l3Snap == 0 ? "Snap off" : l3Snap == 1 ? "Snap weak" : "Snap strong";
        }
    }

    void L4ToggleLattice()
    {
        l3LatticeOn = !l3LatticeOn;
        l3LastActive = Time.unscaledTime;
        L3RefreshBar();
        SetStatus(l3LatticeOn ? "Lattice on." : "Lattice off.", true);
    }

    void L4CycleSnap()
    {
        l3Snap = (l3Snap + 1) % 3;
        try { PlayerPrefs.SetInt(SnapPrefKey, l3Snap); PlayerPrefs.Save(); } catch { }
        L3RefreshBar();
        SetStatus(l3Snap == 0 ? "Snap off." : l3Snap == 1 ? "Snap weak: the cursor jumps up to 1 cell to a valid point." : "Snap strong: the cursor jumps up to 2 cells to a valid point.", true);
    }

    // ---- per frame ----------------------------------------------------------------------------------
    /// From TickLattice, before rendering: the box (when the cells changed), arcs, dots, grid fade, arrow.
    void L4Tick()
    {
        L4Ensure();
        if (l3Box == null || working == null) return;
        int sig = CellSignature();
        if (sig != l3BoxSig) { l3BoxSig = sig; L4BuildBox(); }

        var hp = IsCell(hover) ? working.At(hover.x, hover.y, hover.z) : null;
        int arcSig = sig * 31 + (hp != null ? hp.group : -1) * 7 + (showAllArcs ? 1 : 0);
        foreach (var p in working.parts) if (p.primary) arcSig = arcSig * 17 + p.facing;
        if (arcSig != l3ArcsSig) { l3ArcsSig = arcSig; L4BuildArcs(hp != null ? hp.group : -1); }

        bool placing = paintMode && l3PointerIn && stroke != Stroke.MovePrimary;
        if (l3PointerIn || stroke != Stroke.None || l3Orbiting) l3LastActive = Time.unscaledTime;
        bool active = Time.unscaledTime - l3LastActive < 1.5f;
        float target = !l3LatticeOn ? 0f : placing ? 0.08f : active ? 0.18f : 0.035f;
        l3GridAlpha = Mathf.MoveTowards(l3GridAlpha, target, Time.unscaledDeltaTime * 0.5f);
        if (l3Grid != null)
        {
            l3Grid.SetActive(l3GridAlpha > 0.004f);
            SpaceMaterials.ApplyColor(l3GridMat, new Color(0.70f, 0.82f, 1f, l3GridAlpha));
        }
        bool dots = l3LatticeOn && placing && stroke == Stroke.None;
        if (dots) L4RefreshValid(sig);
        l3Dots.SetActive(dots && l3Valid.Count > 0);

        bool arrow = showForward && IsShipHull(working.hull);
        l3Arrow.SetActive(arrow);
        if (arrow)
        {
            float bowZ = L3CX;   // ahead of the bow, or of the lattice when the design is empty
            if (working.Bounds(out _, out _, out int x1, out _)) bowZ = x1 + 1 - L3CX;
            l3Arrow.transform.localPosition = new Vector3(0f, sliceAxis == SliceAxis.Z ? layerZ : 0f, bowZ + 1.5f);
        }
    }

    /// A hash of every placed cell (position + component), the box's rebuild key.
    int CellSignature()
    {
        unchecked
        {
            int h = working.parts.Count * 92821;
            foreach (var p in working.parts)
                h = h * 31 + ShipDesign.CellKey(p.x, p.y, p.z) * 7 + (p.id != null ? p.id.GetHashCode() : 0);
            return h;
        }
    }

    // ---- blueprint box ------------------------------------------------------------------------------
    void L4BuildBox()
    {
        var verts = new List<Vector3>();
        var tris = new List<int>();
        float xLo = -L3CY, xHi = L3CY, yLo = ShipDesign.LayerMin - 0.5f, yHi = ShipDesign.LayerMax + 0.5f, zLo = -L3CX, zHi = L3CX;
        // Three projections of the placed cells. Keys are 2D (a * 1000 + b), a/b shifted to be non-negative.
        var plan = new HashSet<int>();      // (x, y)   — seen from above / below
        var profile = new HashSet<int>();   // (x, z)   — seen from port / starboard
        var section = new HashSet<int>();   // (y, z)   — seen from bow / stern
        const int ZO = 100;
        foreach (var p in working.parts)
        {
            plan.Add(p.x * 1000 + p.y);
            profile.Add(p.x * 1000 + p.z + ZO);
            section.Add(p.y * 1000 + p.z + ZO);
        }
        // Plan → top (stage y = yHi) and bottom (yLo) faces; 2D (a = x → stage z, b = y → stage x).
        foreach (float fy in new[] { yHi - 0.01f, yLo + 0.01f })
            OutlineProjection(plan, verts, tris, (a, b) => new Vector3(b - L3CY, fy, a - L3CX), Vector3.up);
        // Profile → starboard (stage x = xHi) and port (xLo); (a = x → stage z, b = z+ZO → stage y).
        foreach (float fx in new[] { xHi - 0.01f, xLo + 0.01f })
            OutlineProjection(profile, verts, tris, (a, b) => new Vector3(fx, b - ZO - 0.5f, a - L3CX), Vector3.right);
        // Section → bow (stage z = zHi) and stern (zLo); (a = y → stage x, b = z+ZO → stage y).
        foreach (float fz in new[] { zHi - 0.01f, zLo + 0.01f })
            OutlineProjection(section, verts, tris, (a, b) => new Vector3(a - L3CY, b - ZO - 0.5f, fz), Vector3.forward);
        // The box frame itself (single thin lines).
        Vector3[] c =
        {
            new Vector3(xLo, yLo, zLo), new Vector3(xHi, yLo, zLo), new Vector3(xHi, yLo, zHi), new Vector3(xLo, yLo, zHi),
            new Vector3(xLo, yHi, zLo), new Vector3(xHi, yHi, zLo), new Vector3(xHi, yHi, zHi), new Vector3(xLo, yHi, zHi),
        };
        int[,] e = { { 0, 1 }, { 1, 2 }, { 2, 3 }, { 3, 0 }, { 4, 5 }, { 5, 6 }, { 6, 7 }, { 7, 4 }, { 0, 4 }, { 1, 5 }, { 2, 6 }, { 3, 7 } };
        for (int i = 0; i < e.GetLength(0); i++)
        {
            Vector3 a = c[e[i, 0]], b = c[e[i, 1]];
            Vector3 n = Mathf.Abs(a.y - b.y) > 0.1f ? Vector3.forward : Vector3.up;
            AddLine(verts, tris, a, b, n, 0.04f);
        }
        l3BoxMesh.Clear();
        l3BoxMesh.indexFormat = verts.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
        l3BoxMesh.SetVertices(verts);
        l3BoxMesh.SetTriangles(tris, 0);
        l3BoxMesh.RecalculateBounds();
    }

    /// The outline of a 2D cell set (keys a * 1000 + b) on one face: every cell edge with an empty neighbour,
    /// as two parallel lines (the blueprint's double edge). `map(a, b)` gives the stage point of 2D corner (a, b).
    static void OutlineProjection(HashSet<int> set, List<Vector3> verts, List<int> tris, System.Func<float, float, Vector3> map, Vector3 n)
    {
        const float W = 0.035f, GAP = 0.09f;
        foreach (int k in set)
        {
            int a = k / 1000, b = k % 1000;
            // Each edge: its two corners, and the inward direction (towards the filled cell) for the inner line.
            if (!set.Contains((a - 1) * 1000 + b)) Edge(map(a, b), map(a, b + 1), map(a + GAP, b) - map(a, b));
            if (!set.Contains((a + 1) * 1000 + b)) Edge(map(a + 1, b), map(a + 1, b + 1), map(a + 1 - GAP, b) - map(a + 1, b));
            if (!set.Contains(a * 1000 + b - 1)) Edge(map(a, b), map(a + 1, b), map(a, b + GAP) - map(a, b));
            if (!set.Contains(a * 1000 + b + 1)) Edge(map(a, b + 1), map(a + 1, b + 1), map(a, b + 1 - GAP) - map(a, b + 1));
        }

        void Edge(Vector3 p, Vector3 q, Vector3 inward)
        {
            AddLine(verts, tris, p, q, n, W);
            AddLine(verts, tris, p + inward, q + inward, n, W);
        }
    }

    // ---- valid points + snap ------------------------------------------------------------------------
    /// The points on the active slice where the selected component can go, and their dots. Recomputed only
    /// when the cells, the slice or the brush change.
    void L4RefreshValid(int sig)
    {
        if (l3DotsMesh == null) { L4Ensure(); if (l3DotsMesh == null) return; }   // before the first L4Tick
        string key = $"{sig}|{(int)sliceAxis}|{layerZ}|{sliceX}|{sliceY}|{selectedComponent}";
        if (key == l3ValidKey) return;
        l3ValidKey = key;
        l3Valid.Clear();
        var verts = new List<Vector3>();
        var tris = new List<int>();
        Vector3 n = sliceAxis == SliceAxis.Z ? Vector3.up : sliceAxis == SliceAxis.X ? Vector3.forward : Vector3.right;
        foreach (var cell in SliceCells())
        {
            if (!working.InGrid(cell.x, cell.y, cell.z) || !PaintVerdict(cell, out _)) continue;
            l3Valid.Add(ShipDesign.CellKey(cell.x, cell.y, cell.z));
            AddFace(verts, tris, CellCentre(cell.x, cell.y, cell.z) - n * 0.5f, n, 0.09f);   // a dot at the cell centre on the slice plane
        }
        l3DotsMesh.Clear();
        l3DotsMesh.SetVertices(verts);
        l3DotsMesh.SetTriangles(tris, 0);
        l3DotsMesh.RecalculateBounds();
    }

    IEnumerable<Vector3Int> SliceCells()
    {
        if (sliceAxis == SliceAxis.Z)
        {
            for (int x = 0; x < ShipDesign.CanvasW; x++)
                for (int y = 0; y < ShipDesign.CanvasH; y++) yield return new Vector3Int(x, y, layerZ);
        }
        else if (sliceAxis == SliceAxis.X)
        {
            for (int y = 0; y < ShipDesign.CanvasH; y++)
                for (int z = ShipDesign.LayerMin; z <= ShipDesign.LayerMax; z++) yield return new Vector3Int(sliceX, y, z);
        }
        else
        {
            for (int x = 0; x < ShipDesign.CanvasW; x++)
                for (int z = ShipDesign.LayerMin; z <= ShipDesign.LayerMax; z++) yield return new Vector3Int(x, sliceY, z);
        }
    }

    /// Magnetic snap: the nearest valid point within the snap radius, when the pointer's own point isn't valid.
    Vector3Int L4Snap(Vector3Int cell)
    {
        if (l3Snap <= 0 || !paintMode || stroke != Stroke.None || working == null) return cell;
        L4RefreshValid(CellSignature());
        if (l3Valid.Count == 0 || l3Valid.Contains(ShipDesign.CellKey(cell.x, cell.y, cell.z))) return cell;
        var best = cell;
        int bestD = int.MaxValue;
        int r = l3Snap;
        for (int da = -r; da <= r; da++)
            for (int db = -r; db <= r; db++)
            {
                Vector3Int c = sliceAxis == SliceAxis.Z ? new Vector3Int(cell.x + da, cell.y + db, cell.z)
                             : sliceAxis == SliceAxis.X ? new Vector3Int(cell.x, cell.y + da, cell.z + db)
                             : new Vector3Int(cell.x + da, cell.y, cell.z + db);
                if (!l3Valid.Contains(ShipDesign.CellKey(c.x, c.y, c.z))) continue;
                int d = da * da + db * db;
                if (d < bestD) { bestD = d; best = c; }
            }
        return best;
    }

    // ---- firing arcs --------------------------------------------------------------------------------
    void L4BuildArcs(int hoverGroup)
    {
        var verts = new List<Vector3>();
        var cols = new List<Color32>();
        var tris = new List<int>();
        int span = 12;
        if (working.Bounds(out int bx0, out int by0, out int bx1, out int by1)) span = Mathf.Max(6, Mathf.Max(bx1 - bx0 + 1, by1 - by0 + 1));
        float radius = span * 0.7f;
        foreach (var sys in working.Systems())
        {
            var c = ShipComponents.Get(sys[0].id);
            if (!ShipDesign.HasArc(c)) continue;
            bool hovered = sys[0].group == hoverGroup;
            if (!hovered && !showAllArcs) continue;
            var prim = ShipDesign.PrimaryOf(sys);
            if (prim == null) continue;
            float arc = Mathf.Clamp(ShipDesign.ArcOf(c), 1f, 360f), facing = working.FacingOf(sys);
            var col = ShipComponentArt.Colour(c);
            Color32 inner = new Color(col.r, col.g, col.b, hovered ? 0.5f : 0.2f);
            Color32 outer = new Color(col.r, col.g, col.b, 0f);
            Vector3 o = CellCentre(prim.x, prim.y, prim.z);
            int steps = Mathf.Max(2, Mathf.CeilToInt(arc / 6f));
            int b = verts.Count;
            verts.Add(o); cols.Add(inner);
            for (int i = 0; i <= steps; i++)
            {
                // Facing: degrees from the bow (lattice +x) towards starboard (+y); stage (x, z) = (sin, cos).
                float deg = facing - arc * 0.5f + arc * i / steps;
                float rad = deg * Mathf.Deg2Rad;
                verts.Add(o + new Vector3(Mathf.Sin(rad), 0f, Mathf.Cos(rad)) * radius);
                cols.Add(outer);
            }
            for (int i = 0; i < steps; i++) { tris.Add(b); tris.Add(b + 1 + i); tris.Add(b + 2 + i); }
        }
        l3ArcsMesh.Clear();
        l3ArcsMesh.indexFormat = verts.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
        l3ArcsMesh.SetVertices(verts);
        l3ArcsMesh.SetColors(cols);
        l3ArcsMesh.SetTriangles(tris, 0);
        l3ArcsMesh.RecalculateBounds();
        l3Arcs.SetActive(tris.Count > 0);
    }

    // ---- forward arrow ------------------------------------------------------------------------------
    /// A flat arrow pointing to the bow (+stage z), 4 cells long, made once.
    void L4BuildArrow()
    {
        var v = new List<Vector3>
        {
            new Vector3(-0.35f, 0f, 0f), new Vector3(-0.35f, 0f, 2.6f), new Vector3(0.35f, 0f, 2.6f), new Vector3(0.35f, 0f, 0f),
            new Vector3(-1.1f, 0f, 2.6f), new Vector3(0f, 0f, 4f), new Vector3(1.1f, 0f, 2.6f),
        };
        var t = new List<int> { 0, 1, 2, 0, 2, 3, 4, 5, 6 };
        l3ArrowMesh.Clear();
        l3ArrowMesh.SetVertices(v);
        l3ArrowMesh.SetTriangles(t, 0);
        l3ArrowMesh.RecalculateBounds();
    }
}
