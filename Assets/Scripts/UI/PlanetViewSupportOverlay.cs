using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

// ============================================================================================
// SUPPORT-BUILDING AREAS IN PLACEMENT MODE (2026-12-09, SupportBuildings.cs)
//
// "Show the building highlights when viewing placement mode for similar type buildings. Color
// appropriate to index but lighter, and tracing outline like the regular highlights but with a thin
// gray outline."
//
// While a SUPPORT (Refinery, Power Distribution, Irrigation Hub) or one of its TARGETS (Mine, a power
// plant, Farmland) is in hand on the Build tab, every standing support of that family shows its area:
//   * fill  — the family's index colour (Mineral orange, Fertile green; energy yellow for plants)
//             lightened 40% toward white, at low alpha, so the ground and its index stay readable;
//   * edge  — a thin grey (#9AA0A6) line tracing the area's tile edges, stair-stepping round the square
//             like the index overlays' band outlines (one texel at SupportSub texels per tile), inner
//             corners included. Longitude wraps (an area over the date line is one patch); the poles clip.
// Holding a SUPPORT also draws ITS OWN prospective area at the cursor — or around the shape being
// painted, plus the building it extends — in the same style, on a small texture of its own.
//
// COST: the map-sized texture is rebuilt only when what it shows changes (the family, the reach tier, or
// the supports of that family standing here — SupportKey, checked four times a second or at once when
// the piece in hand changes family). The ghost texture is the bounding box of one area and is rebuilt
// only when the cursor cell, rotation, painted shape (BuildPlacement.Version) or tier changes.
//
// Layers: "SupportAreas" and "SupportAreaGhost" are created lazily directly under the Pieces layer (so
// above the city limits and the power grid, below the buildings), and the map texture is copied onto a
// child of the wrap mirror's root, also under its pieces — the mirror shows every other ground overlay,
// so this one must not stop at the seam either. The ghost, like the piece in hand, is not mirrored.
// Created here rather than in BuildMap/BuildWrapMirror so this feature lives in one file.
// ============================================================================================
public partial class PlanetViewWindow
{
    RawImage supportImage, supportGhostImage, supportMirrorImage;
    RectTransform supportMirrorRoot;               // the mirror root our copy hangs off
    Texture2D supportTex, supportGhostTex;
    Color32[] supportPx, supportGhostPx;
    long supportKey = long.MinValue, supportGhostKey = long.MinValue;
    float supportCheckIn;
    SupportBuildings.Family supportFamShown;
    CelestialBody supportBodyShown;
    readonly HashSet<Vector2Int> supportCells = new HashSet<Vector2Int>();
    readonly HashSet<Vector2Int> supportGhostCells = new HashSet<Vector2Int>();
    readonly List<Vector2Int> supportGhostFoot = new List<Vector2Int>();

    static readonly Color32 SupportEdge = new Color32(0x9A, 0xA0, 0xA6, 255);   // thin grey line
    const float SupportLighten = 0.4f;                                           // toward white
    const byte SupportFillAlpha = 72;                                            // ~28%

    /// Texels per tile: 8 on small and medium worlds so the one-texel line stays thin, 4 on big ones.
    static int SupportSub(int w, int h) => (long)w * h <= 8000 ? 8 : 4;

    static Color32 SupportFill(SupportBuildings.Family fam)
    {
        Color c = Color.Lerp(SupportBuildings.Tint(fam), Color.white, SupportLighten);
        return new Color32((byte)(c.r * 255f), (byte)(c.g * 255f), (byte)(c.b * 255f), SupportFillAlpha);
    }

    /// Called once a frame from Update.
    void TickSupportOverlay()
    {
        SupportBuildings.Family fam = null;
        if (IsOpen && tab == Tab.Build && body != null && body.surface != null && selected.HasValue)
            fam = SupportBuildings.Related(selected.Value);
        if (fam == null)
        {
            HideSupportOverlay();
            supportFamShown = null;
            return;
        }
        EnsureSupportLayers();
        if (supportImage == null) return;

        int w = body.surface.width, h = body.surface.height;
        int tier = SupportBuildings.ReachTier(body);

        // ---- The standing supports of this family ----
        bool now = fam != supportFamShown || body != supportBodyShown;
        supportCheckIn -= Time.unscaledDeltaTime;
        if (now || supportCheckIn <= 0f)
        {
            supportCheckIn = 0.25f;
            supportFamShown = fam;
            supportBodyShown = body;
            long key = SupportKey(fam, tier, w, h);
            if (key != supportKey)
            {
                supportKey = key;
                RebuildSupportTexture(fam, tier, w, h);
            }
        }
        bool showMap = supportImage.texture != null;
        if (supportImage.gameObject.activeSelf != showMap) supportImage.gameObject.SetActive(showMap);
        SyncSupportMirror(showMap);

        // ---- The support in hand: its own prospective area ----
        bool holdingSupport = fam.support == selected.Value;
        long gk = holdingSupport ? GhostKey(tier) : long.MinValue;
        if (gk != supportGhostKey)
        {
            supportGhostKey = gk;
            if (holdingSupport) RebuildSupportGhost(fam, tier, w, h);
            else supportGhostImage.texture = null;
        }
        bool showGhost = holdingSupport && supportGhostImage.texture != null;
        if (supportGhostImage.gameObject.activeSelf != showGhost) supportGhostImage.gameObject.SetActive(showGhost);
    }

    void HideSupportOverlay()
    {
        if (supportImage != null && supportImage.gameObject.activeSelf) supportImage.gameObject.SetActive(false);
        if (supportGhostImage != null && supportGhostImage.gameObject.activeSelf) supportGhostImage.gameObject.SetActive(false);
        if (supportMirrorImage != null && supportMirrorImage.gameObject.activeSelf) supportMirrorImage.gameObject.SetActive(false);
    }

    /// The two layers on the real map, directly under the pieces. Recreated if the map was rebuilt.
    void EnsureSupportLayers()
    {
        if (mapRT == null || pieceLayer == null) return;
        if (supportImage != null && supportGhostImage != null) return;
        if (supportImage != null) Destroy(supportImage.gameObject);
        if (supportGhostImage != null) Destroy(supportGhostImage.gameObject);
        supportImage = NewSupportImage(mapRT, "SupportAreas");
        UIFactory.Stretch(supportImage.rectTransform);
        supportImage.transform.SetSiblingIndex(pieceLayer.GetSiblingIndex());
        supportGhostImage = NewSupportImage(mapRT, "SupportAreaGhost");
        supportGhostImage.transform.SetSiblingIndex(pieceLayer.GetSiblingIndex());
        supportKey = long.MinValue;          // a new layer has no texture yet: rebuild
        supportGhostKey = long.MinValue;
        supportFamShown = null;
    }

    static RawImage NewSupportImage(Transform parent, string name)
    {
        var go = UIFactory.NewUI(parent, name);
        var img = go.AddComponent<RawImage>();
        img.raycastTarget = false;
        go.SetActive(false);
        return img;
    }

    /// The map texture's copy on the wrap mirror, under the mirror's own pieces.
    void SyncSupportMirror(bool show)
    {
        if (mirrors.Count == 0) return;
        var m = mirrors[0];
        if (m == null || m.root == null || m.pieces == null) return;
        if (supportMirrorImage == null || supportMirrorRoot != m.root)
        {
            if (supportMirrorImage != null) Destroy(supportMirrorImage.gameObject);
            supportMirrorImage = NewSupportImage(m.root, "SupportAreas");
            UIFactory.Stretch(supportMirrorImage.rectTransform);
            supportMirrorImage.transform.SetSiblingIndex(m.pieces.GetSiblingIndex());
            supportMirrorRoot = m.root;
        }
        bool on = show && WrapEnabled;
        if (supportMirrorImage.texture != supportImage.texture) supportMirrorImage.texture = supportImage.texture;
        if (supportMirrorImage.gameObject.activeSelf != on) supportMirrorImage.gameObject.SetActive(on);
    }

    static long SupportMix(long h, long v) { unchecked { return (h ^ v) * 1099511628211L; } }

    /// Everything the map texture depends on, without allocating.
    long SupportKey(SupportBuildings.Family fam, int tier, int w, int h)
    {
        long k = 1469598103934665603L;
        k = SupportMix(k, System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(body));
        k = SupportMix(k, (int)fam.support); k = SupportMix(k, tier); k = SupportMix(k, w); k = SupportMix(k, h);
        var all = SurfaceBuildManager.On(body);
        for (int i = 0; i < all.Count; i++)
        {
            var p = all[i];
            if (p == null || p.Type != fam.support) continue;
            k = SupportMix(k, p.x); k = SupportMix(k, p.y); k = SupportMix(k, p.rotation);
            if (p.HasDrawnShape)
            {
                k = SupportMix(k, p.cellsX.Count);
                for (int c = 0; c < p.cellsX.Count; c++) k = SupportMix(k, p.cellsX[c] * 73856093L ^ p.cellsY[c] * 19349663L);
            }
        }
        return k;
    }

    void RebuildSupportTexture(SupportBuildings.Family fam, int tier, int w, int h)
    {
        supportCells.Clear();
        foreach (var p in SurfaceBuildManager.On(body))
            if (p != null && p.Type == fam.support)
                SupportBuildings.AddArea(w, h, SurfaceBuildingDatabase.Footprint(p), tier, true, supportCells);
        if (supportCells.Count == 0) { supportImage.texture = null; return; }

        int sub = SupportSub(w, h);
        int tw = w * sub, th = h * sub;
        if (supportPx == null || supportPx.Length != tw * th) supportPx = new Color32[tw * th];
        else System.Array.Clear(supportPx, 0, supportPx.Length);
        PaintSupportCells(supportCells, supportPx, tw, sub, 0, 0, w, true, SupportFill(fam), h);

        if (supportTex == null || supportTex.width != tw || supportTex.height != th)
        {
            if (supportTex != null) Destroy(supportTex);
            supportTex = new Texture2D(tw, th, TextureFormat.RGBA32, false)
            { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, name = "SupportAreas" };
        }
        supportTex.SetPixels32(supportPx);
        supportTex.Apply(false);
        supportImage.texture = supportTex;
    }

    /// Fill every cell, and draw a one-texel edge wherever the area ends — on each open side, and at an
    /// inner corner (both sides closed, the diagonal open) so the stair-step line never has a gap.
    /// `ox, oy` = the cell at texel (0, 0); `wrapW` > 0 with `wrap` makes longitude wrap. With the grid's
    /// height `gridH` given and the grid a cube-sphere atlas (`wrapW` x `gridH`), each side's neighbour is
    /// the TRUE one across a face seam (SphereGrid.Offset), so an area carrying on over a seam has no line
    /// there and two cells merely side by side in the atlas picture do not merge.
    static void PaintSupportCells(HashSet<Vector2Int> cells, Color32[] px, int tw, int sub, int ox, int oy,
                                  int wrapW, bool wrap, Color32 fill, int gridH = 0)
    {
        bool cube = gridH > 0 && SphereGrid.IsCube(wrapW, gridH);
        foreach (var c in cells)
        {
            bool l, r, d, u, dl, dr, ul, ur;
            if (cube)
            {
                l = Has(-1, 0); r = Has(1, 0); d = Has(0, -1); u = Has(0, 1);
                dl = Has(-1, -1); dr = Has(1, -1); ul = Has(-1, 1); ur = Has(1, 1);
            }
            else
            {
                int xl = c.x - 1, xr = c.x + 1;
                if (wrap && wrapW > 0) { xl = (xl + wrapW) % wrapW; xr = xr % wrapW; }
                l = cells.Contains(new Vector2Int(xl, c.y)); r = cells.Contains(new Vector2Int(xr, c.y));
                d = cells.Contains(new Vector2Int(c.x, c.y - 1)); u = cells.Contains(new Vector2Int(c.x, c.y + 1));
                dl = cells.Contains(new Vector2Int(xl, c.y - 1)); dr = cells.Contains(new Vector2Int(xr, c.y - 1));
                ul = cells.Contains(new Vector2Int(xl, c.y + 1)); ur = cells.Contains(new Vector2Int(xr, c.y + 1));
            }
            bool Has(int dx, int dy)
                => SphereGrid.Offset(wrapW, gridH, c.x, c.y, dx, dy, out int nx, out int ny) && cells.Contains(new Vector2Int(nx, ny));
            int bx = (c.x - ox) * sub, by = (c.y - oy) * sub;
            for (int sy = 0; sy < sub; sy++)
                for (int sx = 0; sx < sub; sx++)
                {
                    bool left = sx == 0, right = sx == sub - 1, bottom = sy == 0, top = sy == sub - 1;
                    bool edge = (left && !l) || (right && !r) || (bottom && !d) || (top && !u)
                             || (left && bottom && l && d && !dl) || (right && bottom && r && d && !dr)
                             || (left && top && l && u && !ul) || (right && top && r && u && !ur);
                    px[(by + sy) * tw + bx + sx] = edge ? SupportEdge : fill;
                }
        }
    }

    /// What the ghost's area depends on: the cursor cell, rotation, the painted shape and the tier.
    long GhostKey(int tier)
    {
        long k = 1469598103934665603L;
        k = SupportMix(k, (int)selected.Value); k = SupportMix(k, tier); k = SupportMix(k, rotation);
        k = SupportMix(k, System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(body));
        bool painting = BuildPlacement.IsFor(body) && BuildPlacement.Type == selected.Value
                        && (BuildPlacement.Tiles > 0 || BuildPlacement.Expanding != null);
        if (painting)
        {
            k = SupportMix(k, 1); k = SupportMix(k, BuildPlacement.Version); k = SupportMix(k, BuildPlacement.Tiles);
        }
        else if (HasHoverCell) { k = SupportMix(k, 2); k = SupportMix(k, hoverCell.x); k = SupportMix(k, hoverCell.y); }
        else k = SupportMix(k, 3);
        return k;
    }

    void RebuildSupportGhost(SupportBuildings.Family fam, int tier, int w, int h)
    {
        supportGhostImage.texture = null;
        supportGhostFoot.Clear();
        var info = SurfaceBuildingDatabase.Get(selected.Value);
        bool painting = BuildPlacement.IsFor(body) && BuildPlacement.Type == selected.Value
                        && (BuildPlacement.Tiles > 0 || BuildPlacement.Expanding != null);
        if (painting)
        {
            var cells = BuildPlacement.Cells;
            for (int i = 0; i < cells.Count; i++) supportGhostFoot.Add(cells[i]);
            if (BuildPlacement.Expanding != null) supportGhostFoot.AddRange(SurfaceBuildingDatabase.Footprint(BuildPlacement.Expanding));
        }
        else if (HasHoverCell)
        {
            // A drawn class is picked up as a one-tile brush; a fixed one rides the cursor whole.
            if (info != null && info.drawMode == BuildDrawMode.Fixed)
                supportGhostFoot.AddRange(SurfaceBuildingDatabase.Footprint(selected.Value, hoverCell.x, hoverCell.y, rotation));
            else supportGhostFoot.Add(hoverCell);
        }
        if (supportGhostFoot.Count == 0) return;

        // Unwrap round the first cell, so a shape over the date line is one contiguous patch. A cube-sphere
        // atlas does not wrap: its cells stay where they are and the area is the standing supports' rule.
        bool cube = SphereGrid.IsCube(w, h);
        int x0 = supportGhostFoot[0].x;
        for (int i = 0; i < supportGhostFoot.Count && !cube; i++)
        {
            int dx = supportGhostFoot[i].x - x0;
            if (w > 0)
            {
                dx = ((dx % w) + w) % w;
                if (dx > w / 2) dx -= w;
            }
            supportGhostFoot[i] = new Vector2Int(x0 + dx, supportGhostFoot[i].y);
        }
        supportGhostCells.Clear();
        SupportBuildings.AddArea(w, h, supportGhostFoot, tier, cube, supportGhostCells);
        if (supportGhostCells.Count == 0) return;

        int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;
        foreach (var c in supportGhostCells)
        {
            if (c.x < minX) minX = c.x; if (c.x > maxX) maxX = c.x;
            if (c.y < minY) minY = c.y; if (c.y > maxY) maxY = c.y;
        }
        int sub = SupportSub(w, h);
        int bw = maxX - minX + 1, bh = maxY - minY + 1;
        int tw = bw * sub, th = bh * sub;
        if (supportGhostPx == null || supportGhostPx.Length != tw * th) supportGhostPx = new Color32[tw * th];
        else System.Array.Clear(supportGhostPx, 0, supportGhostPx.Length);
        PaintSupportCells(supportGhostCells, supportGhostPx, tw, sub, minX, minY, w, false, SupportFill(fam), h);

        if (supportGhostTex == null || supportGhostTex.width != tw || supportGhostTex.height != th)
        {
            if (supportGhostTex != null) Destroy(supportGhostTex);
            supportGhostTex = new Texture2D(tw, th, TextureFormat.RGBA32, false)
            { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, name = "SupportAreaGhost" };
        }
        supportGhostTex.SetPixels32(supportGhostPx);
        supportGhostTex.Apply(false);

        // Placed in the map's normalised space, so it pans and zooms with the terrain.
        var rt = supportGhostImage.rectTransform;
        rt.anchorMin = new Vector2(minX / (float)w, minY / (float)h);
        rt.anchorMax = new Vector2((maxX + 1) / (float)w, (maxY + 1) / (float)h);
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
        supportGhostImage.texture = supportGhostTex;
    }
}
