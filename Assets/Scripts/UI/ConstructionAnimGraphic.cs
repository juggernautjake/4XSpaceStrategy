using UnityEngine;
using UnityEngine.UI;

// ================================================================================================
// THE CONSTRUCTION OVERLAY — every building site's animation as ONE mesh (2026-12-10)
//
// ConstructionAnim fills a quad list each frame (girders, cranes, sparks, crates, lights...) in GRID
// units; this draws it. One Graphic for the whole map rather than a GameObject per piece, so a world with
// thirty sites going up costs one mesh rebuild, not thirty hundred RectTransforms.
//
//   * Positions are in cell units and placed against the rect at mesh time (like RangeOutlineGraphic), so
//     the layer stays stretched over the map and a zoom simply re-lays the same quads.
//   * `minPx` is a floor in canvas pixels on a quad's thickness, so a girder or a spark never vanishes
//     between pixels when zoomed out.
//   * One atlas texture of eight procedural sprites (solid, soft dot, ring, disc, triangle, diamond, leaf,
//     streak), made once. Colour is per vertex.
//   * The wrap twin (`ShareFrom`) draws the SAME quad list shifted one world across the seam: no copy.
//   * VertexHelper keeps its lists between rebuilds, so a frame allocates nothing.
// ================================================================================================
[RequireComponent(typeof(CanvasRenderer))]
public class ConstructionAnimGraphic : MaskableGraphic
{
    public struct Quad
    {
        public float x, y, w, h, rot, minPx;   // centre (or start, pivotLeft), size in cells, radians CCW, px floor
        public byte spr;
        public bool pivotLeft;
        public Color32 col;
    }

    public const int Solid = 0, SoftDot = 1, Ring = 2, Disc = 3, Tri = 4, Diamond = 5, Leaf = 6, Streak = 7;
    const int Cells = 8, CellPx = 32;

    public const int MaxQuads = 6000;
    Quad[] quads;
    int count;
    int gridW = 1, gridH = 1;

    // Twin: draw the source's list, shifted across the seam.
    ConstructionAnimGraphic source;
    int seamSide;   // -1 / +1 = the whole list one world left / right; 0 = each quad toward the far side

    static Texture2D atlas;

    /// `ownBuffer` false for the seam twin, which only ever draws its source's list.
    public static ConstructionAnimGraphic Create(Transform parent, string name, bool ownBuffer = true)
    {
        var go = UIFactory.NewUI(parent, name);
        if (go.GetComponent<CanvasRenderer>() == null) go.AddComponent<CanvasRenderer>();
        var g = go.AddComponent<ConstructionAnimGraphic>();
        g.raycastTarget = false;
        if (ownBuffer) g.quads = new Quad[MaxQuads];
        UIFactory.Stretch(g.rectTransform);
        return g;
    }

    public override Texture mainTexture => Atlas();

    public Quad[] Buffer => quads;
    public int Count => count;

    /// The owner has refilled the buffer: rebuild the mesh. False (and no rebuild) when it was empty and
    /// still is — a frame with every site off screen costs nothing.
    public bool Commit(int n, int w, int h)
    {
        n = Mathf.Clamp(n, 0, MaxQuads);
        w = Mathf.Max(1, w); h = Mathf.Max(1, h);
        if (n == 0 && count == 0 && w == gridW && h == gridH) return false;
        count = n;
        gridW = w;
        gridH = h;
        SetVerticesDirty();
        return true;
    }

    /// The wrap twin: the source's list, `side` worlds over (0 = each quad toward the far side).
    public void ShareFrom(ConstructionAnimGraphic src, int side)
    {
        source = src;
        seamSide = side;
        SetVerticesDirty();
    }

    // ---- The atlas ---------------------------------------------------------------------------------

    static Texture2D Atlas()
    {
        if (atlas != null) return atlas;
        atlas = new Texture2D(Cells * CellPx, CellPx, TextureFormat.RGBA32, false)
        { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = "ConstructionAtlas" };
        var px = new Color32[Cells * CellPx * CellPx];
        for (int s = 0; s < Cells; s++)
            for (int y = 0; y < CellPx; y++)
                for (int x = 0; x < CellPx; x++)
                {
                    // 1 texel of clear border round every cell but the solid one, so bilinear never bleeds
                    float a;
                    if (s != Solid && (x == 0 || y == 0 || x == CellPx - 1 || y == CellPx - 1)) a = 0f;
                    else a = Shape(s, (x + 0.5f) / CellPx, (y + 0.5f) / CellPx);
                    px[y * Cells * CellPx + s * CellPx + x] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(a) * 255f));
                }
        atlas.SetPixels32(px);
        atlas.Apply(false, true);
        return atlas;
    }

    /// The sprite shapes (tools/construction-anim-preview.mjs `sprite`, the same formulas).
    static float Shape(int s, float u, float v)
    {
        float dx = u - 0.5f, dy = v - 0.5f, d = Mathf.Sqrt(dx * dx + dy * dy) / 0.5f;
        switch (s)
        {
            case Solid: return 1f;
            case SoftDot: { float k = Mathf.Clamp01(1f - d); return k * k; }
            case Ring: return Mathf.Clamp01(1f - Mathf.Abs(d - 0.8f) / 0.16f);
            case Disc: return Mathf.Clamp01((1f - d) * 12f);
            case Tri: return v > 0.02f ? Mathf.Clamp01((0.5f * (1f - v) - Mathf.Abs(dx)) * 24f) : 0f;
            case Diamond: return Mathf.Clamp01((0.5f - Mathf.Abs(dx) - Mathf.Abs(dy)) * 20f);
            case Leaf: return Mathf.Clamp01((0.34f * Mathf.Sin(Mathf.PI * Mathf.Clamp01(u)) - Mathf.Abs(dy)) * 20f);
            case Streak: { float k = Mathf.Clamp01(1f - Mathf.Abs(dy) * 2f); return k * k * Mathf.Sqrt(Mathf.Max(0f, Mathf.Sin(Mathf.PI * u))); }
        }
        return 0f;
    }

    // ---- The mesh ---------------------------------------------------------------------------------

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        var src = source != null ? source : this;
        if (src.quads == null || src.count <= 0) return;
        int gw = src.gridW, gh = src.gridH;
        Rect r = rectTransform.rect;
        float sx = r.width / gw, sy = r.height / gh;
        if (sx <= 0f || sy <= 0f) return;
        float inv = 1f / Cells, half = 0.5f / (Cells * CellPx), halfV = 0.5f / CellPx;
        int n = src.count;
        var qs = src.quads;
        for (int i = 0; i < n; i++)
        {
            var q = qs[i];
            float gx = q.x;
            if (source != null) gx += seamSide != 0 ? seamSide * gw : (q.x < gw * 0.5f ? gw : -gw);
            float w = q.w * sx, h = Mathf.Max(q.h * sy, q.minPx);
            if (!q.pivotLeft && q.spr != Solid) w = Mathf.Max(w, q.minPx);
            if (w <= 0.05f || h <= 0.05f) continue;
            float cs = Mathf.Cos(q.rot), sn = Mathf.Sin(q.rot);
            float ox = r.xMin + gx * sx, oy = r.yMin + q.y * sy;
            float u0 = q.pivotLeft ? 0f : -w * 0.5f, u1 = q.pivotLeft ? w : w * 0.5f, v0 = -h * 0.5f, v1 = h * 0.5f;
            float tu0 = q.spr * inv + half, tu1 = (q.spr + 1) * inv - half;
            float tv0 = halfV, tv1 = 1f - halfV;
            if (q.spr == Solid) { tu0 = (q.spr + 0.5f) * inv; tu1 = tu0; tv0 = 0.5f; tv1 = 0.5f; }
            int b = vh.currentVertCount;
            var v = UIVertex.simpleVert;
            v.color = q.col;
            v.position = new Vector3(ox + cs * u0 - sn * v0, oy + sn * u0 + cs * v0, 0f); v.uv0 = new Vector4(tu0, tv0, 0f, 0f); vh.AddVert(v);
            v.position = new Vector3(ox + cs * u1 - sn * v0, oy + sn * u1 + cs * v0, 0f); v.uv0 = new Vector4(tu1, tv0, 0f, 0f); vh.AddVert(v);
            v.position = new Vector3(ox + cs * u1 - sn * v1, oy + sn * u1 + cs * v1, 0f); v.uv0 = new Vector4(tu1, tv1, 0f, 0f); vh.AddVert(v);
            v.position = new Vector3(ox + cs * u0 - sn * v1, oy + sn * u0 + cs * v1, 0f); v.uv0 = new Vector4(tu0, tv1, 0f, 0f); vh.AddVert(v);
            vh.AddTriangle(b, b + 1, b + 2);
            vh.AddTriangle(b, b + 2, b + 3);
        }
    }
}
