using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

// ================================================================================================
// THE CITY-LIMITS OUTLINE — the boundary of the buildable TILES, as one mesh (2026-12-09)
//
// "Capitol build range has a circle line around it but what I meant was to outline the grids in range
// with outlines that have a pulsing outline for the highlighted section."
//
// PlanetViewWindow.RefreshRangeOverlay works out WHICH tile edges separate a buildable tile from an
// unbuildable one (or from the top/bottom of the map) and merges them into straight runs; this draws
// those runs. Same idea as OutlineFootprint/AddEdgeQuad (an edge drawn INSIDE the in-range tile, its
// thickness in canvas pixels so it reads at every zoom), but as ONE graphic rather than a GameObject
// per edge, because a city's perimeter is hundreds of edges.
//
//   * Positions are in CELL units and placed against the rect at mesh time, so the layer stays
//     stretched over the map and a zoom (the rect resizing) simply re-lays the same runs.
//   * The thickness is LinePx canvas pixels, held below half a tile so zoomed fully out the two sides
//     of a one-tile neck do not fill it solid.
//   * The PULSE is CanvasRenderer.SetColor (SetTint) — a tint over the mesh, which does NOT rebuild the
//     vertices. Setting Graphic.color would rebuild the whole mesh every frame.
//   * The wrap mirror SHARES the run list (ShareFrom) and copies the tint, so it costs nothing extra.
// ================================================================================================
[RequireComponent(typeof(CanvasRenderer))]
public class RangeOutlineGraphic : MaskableGraphic
{
    /// One straight piece of outline along a grid line, in cell units (cell (x, y) spans x..x+1, y..y+1,
    /// y = 0 at the bottom). `inX`/`inY` point from the line INTO the buildable tile — the side the line
    /// is drawn on. `adj0`/`adj1` adjust the start/end along the run by one line thickness: +1 pulls
    /// it in (an outer corner, where the crossing run already covers that square), -1 pushes it out (an
    /// inner corner, which would otherwise be left as a notch).
    public struct Run
    {
        public float x0, y0, x1, y1;
        public sbyte inX, inY, adj0, adj1;
    }

    /// Thickness in canvas pixels.
    public const float LinePx = 2.5f;

    List<Run> runs;
    int gridW, gridH;
    int version;
    Color tint = Color.white;

    public static RangeOutlineGraphic Create(Transform parent, string name)
    {
        var go = UIFactory.NewUI(parent, name);
        if (go.GetComponent<CanvasRenderer>() == null) go.AddComponent<CanvasRenderer>();
        var g = go.AddComponent<RangeOutlineGraphic>();
        g.raycastTarget = false;
        return g;
    }

    /// Is there anything to draw?
    public bool HasOutline => runs != null && runs.Count > 0 && gridW > 0 && gridH > 0;

    /// Take a new set of runs (the list is kept by reference — the caller owns it and must call this
    /// again after changing it).
    public void SetRuns(List<Run> src, int w, int h)
    {
        runs = src;
        gridW = w;
        gridH = h;
        version++;
        SetVerticesDirty();
    }

    /// The wrap mirror: draw exactly what `src` draws. Cheap to call every frame — it only re-lays the
    /// mesh when the source's runs have changed.
    public void ShareFrom(RangeOutlineGraphic src)
    {
        if (src == null) return;
        if (src.version != version || src.runs != runs || src.gridW != gridW || src.gridH != gridH)
        {
            runs = src.runs;
            gridW = src.gridW;
            gridH = src.gridH;
            version = src.version;
            SetVerticesDirty();
        }
        SetTint(src.tint);
    }

    /// The pulse: a tint over the whole mesh, no vertex rebuild.
    public void SetTint(Color c)
    {
        tint = c;
        canvasRenderer.SetColor(c);
    }

    protected override void OnEnable()
    {
        base.OnEnable();
        canvasRenderer.SetColor(tint);
    }

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        if (!HasOutline) return;

        Rect r = rectTransform.rect;
        float sx = r.width / gridW, sy = r.height / gridH;
        if (sx <= 0f || sy <= 0f) return;
        float t = Mathf.Min(LinePx, Mathf.Max(1f, 0.45f * Mathf.Min(sx, sy)));
        Color32 c = color;

        for (int i = 0; i < runs.Count; i++)
        {
            var run = runs[i];
            float ax = r.xMin + run.x0 * sx, ay = r.yMin + run.y0 * sy;
            float bx = r.xMin + run.x1 * sx, by = r.yMin + run.y1 * sy;
            float qx0, qy0, qx1, qy1;
            if (run.inY != 0)
            {
                // Horizontal: x along the run, the band above (inY > 0) or below the line.
                qx0 = ax + run.adj0 * t;
                qx1 = bx - run.adj1 * t;
                qy0 = ay;
                qy1 = ay + run.inY * t;
            }
            else
            {
                // Vertical: y along the run, the band right (inX > 0) or left of the line.
                qy0 = ay + run.adj0 * t;
                qy1 = by - run.adj1 * t;
                qx0 = ax;
                qx1 = ax + run.inX * t;
            }
            AddQuad(vh, Mathf.Min(qx0, qx1), Mathf.Min(qy0, qy1), Mathf.Max(qx0, qx1), Mathf.Max(qy0, qy1), c);
        }
    }

    static void AddQuad(VertexHelper vh, float x0, float y0, float x1, float y1, Color32 c)
    {
        if (x1 - x0 <= 0f || y1 - y0 <= 0f) return;
        int start = vh.currentVertCount;
        var v = UIVertex.simpleVert;
        v.color = c;
        v.position = new Vector3(x0, y0, 0f); vh.AddVert(v);
        v.position = new Vector3(x0, y1, 0f); vh.AddVert(v);
        v.position = new Vector3(x1, y1, 0f); vh.AddVert(v);
        v.position = new Vector3(x1, y0, 0f); vh.AddVert(v);
        vh.AddTriangle(start, start + 1, start + 2);
        vh.AddTriangle(start, start + 2, start + 3);
    }
}
