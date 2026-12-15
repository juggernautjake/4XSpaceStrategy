using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// ============================================================================================
// SHIP DESIGNER — PIECES (2026-12-14, designer pieces pass)
//
// The build view draws every cell as its real piece (ShipPieceKit: the same meshes the generated in-game
// model uses), in the bench design's race form language, instead of one pastel cube per cell:
//   * One unlit material for the whole design. Its texture is a 64 × 64 colour table (point-filtered,
//     append-only: colour -> texel), and each vertex's uv picks its colour. That colour is the piece's slot
//     colour (race hull / accent through PieceRaceColours, the component's mark and glow colours, gunmetal)
//     × a baked light shade × the cell's state tint (hovered system lighter, an unexposed system red, a
//     detached piece amber, cells off the active slice dimmed).
//   * A see-through PREVIEW of the selected piece under the cursor, and of each mirror copy in its mirrored
//     orientation (MirrorRot / MirrorShape / MirrorFacing), rebuilt only when what it shows changes.
//   * The BRUSH: R / Shift+R turn it (yaw / pitch) when the cursor is not over a piece that turns; a plate
//     shape picker for armour-class blocks. New cells take the brush's rot, shape and (guns) facing; their
//     mirror copies take the mirrored ones.
//   * The palette: category tabs (All + ShipPieces.Categories), every component listed, the ones still
//     locked greyed with the research that unlocks them.
//   * OpenShowcase(species): a bench design with one of every piece, for screenshots.
// ============================================================================================
public partial class ShipDesignerWindow
{
    byte brushRot, brushShape;
    int paletteTab = -1;                 // -1 = All, else (int)PaletteCategory

    const int L3PalSize = 64;
    Texture2D l3PalTex;
    Color32[] l3PalPix;
    readonly Dictionary<int, int> l3PalIdx = new Dictionary<int, int>();
    bool l3PalDirty;
    Material l3PieceMat, l3PreviewMat;
    GameObject l3Preview;
    Mesh l3PreviewMesh;
    long l3PreviewKey = long.MinValue;

    // Reused between rebuilds (rebuilds happen on edits, not per frame).
    readonly List<int> l3Starts = new List<int>();
    readonly List<Color> l3Tints = new List<Color>();
    readonly List<float> l3Muls = new List<float>();
    readonly List<Vector2> l3Uvs = new List<Vector2>();
    readonly List<int> l3AllTris = new List<int>();

    static readonly Color Gunmetal = new Color(0.24f, 0.25f, 0.27f);
    static readonly Vector3 L3Light = new Vector3(0.42f, 0.80f, 0.43f).normalized;

    // ---- the ONE race-colour read -------------------------------------------------------------------
    /// A race's hull / accent / glow colours for the build view's piece meshes.
    /// TODO-merge 2026-12-14: when race-identity-2026-12-14 lands, read RacePalette.For(species) here instead
    /// (Data/RacePalette.cs: RaceColours.hull / .accent / .emissive). This is the only place to change.
    static void PieceRaceColours(int species, out Color hull, out Color accent, out Color emissive)
    {
        var st = CivShipStyle.For(species);
        hull = st.hull; accent = st.accent; emissive = st.emissive;
    }

    // ---- materials ------------------------------------------------------------------------------------
    void L3EnsurePieceMats()
    {
        if (l3PalTex == null)
        {
            l3PalTex = new Texture2D(L3PalSize, L3PalSize, TextureFormat.RGBA32, false)
            { name = "ShipDesignerPieceColours", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };
            l3PalPix = new Color32[L3PalSize * L3PalSize];
            l3PalIdx.Clear();
            l3PalDirty = true;
        }
        if (l3PieceMat == null)
        {
            l3PieceMat = SpaceMaterials.Unlit(Color.white);
            L3SetTexture(l3PieceMat, l3PalTex);
        }
        if (l3PreviewMat == null)
        {
            l3PreviewMat = SpaceMaterials.Unlit(new Color(1f, 1f, 1f, 0.55f), fadeable: true);
            L3SetTexture(l3PreviewMat, l3PalTex);
        }
    }

    static void L3SetTexture(Material m, Texture t)
    {
        if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", t);
        if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", t);
        if (m.HasProperty("_Cull")) m.SetFloat("_Cull", 0f);   // thin wings and open bells are seen from both sides
    }

    /// The colour table's uv for a colour (6 bits a channel), adding it when new.
    Vector2 L3PalUv(Color c)
    {
        int r = Mathf.Clamp(Mathf.RoundToInt(c.r * 63f), 0, 63), g = Mathf.Clamp(Mathf.RoundToInt(c.g * 63f), 0, 63), b = Mathf.Clamp(Mathf.RoundToInt(c.b * 63f), 0, 63);
        int key = (r << 12) | (g << 6) | b;
        if (!l3PalIdx.TryGetValue(key, out int i))
        {
            i = l3PalIdx.Count;
            if (i >= L3PalSize * L3PalSize) i = 0;   // full (L3PalReset normally prevents it): reuse texel 0
            else
            {
                l3PalIdx[key] = i;
                l3PalPix[i] = new Color32((byte)(r * 255 / 63), (byte)(g * 255 / 63), (byte)(b * 255 / 63), 255);
                l3PalDirty = true;
            }
        }
        return new Vector2((i % L3PalSize + 0.5f) / L3PalSize, (i / L3PalSize + 0.5f) / L3PalSize);
    }

    /// Before a full rebuild: start the table afresh once it is mostly used (the preview is rebuilt after).
    void L3PalReset()
    {
        if (l3PalIdx.Count < L3PalSize * L3PalSize - 600) return;
        l3PalIdx.Clear();
        l3PreviewKey = long.MinValue;
    }

    void L3PalApply()
    {
        if (!l3PalDirty || l3PalTex == null) return;
        l3PalTex.SetPixels32(l3PalPix);
        l3PalTex.Apply(false);
        l3PalDirty = false;
    }

    void ClosePieces()
    {
        if (l3PieceMat != null) { Destroy(l3PieceMat); l3PieceMat = null; }
        if (l3PreviewMat != null) { Destroy(l3PreviewMat); l3PreviewMat = null; }
        if (l3PalTex != null) { Destroy(l3PalTex); l3PalTex = null; }
        if (l3PreviewMesh != null) { Destroy(l3PreviewMesh); l3PreviewMesh = null; }
        l3Preview = null;
        l3GeoGm = null; l3GeoSig = null;
        l3PalIdx.Clear();
    }

    // ---- colouring a piece mesh ----------------------------------------------------------------------
    /// Upload `gm` into `mesh` with colour-table uvs. Cells are the vertex ranges l3Starts[i]..l3Starts[i+1]
    /// with a state tint l3Tints[i] (alpha = how much) and a brightness l3Muls[i].
    void L3Upload(Mesh mesh, GenMesh gm, int civ)
    {
        PieceRaceColours(civ, out Color hull, out Color accent, out Color emis);
        var cs = CivShipStyle.For(civ);
        int n = gm.v.Count;
        var slotOf = new byte[n];
        for (int k = 0; k < GenMesh.Slots; k++)
        {
            var t = gm.tris[k];
            for (int q = 0; q < t.Count; q++) slotOf[t[q]] = (byte)k;
        }
        l3Uvs.Clear();
        int cell = 0;
        for (int i = 0; i < n; i++)
        {
            while (cell + 1 < l3Starts.Count && i >= l3Starts[cell + 1]) cell++;
            int slot = slotOf[i];
            int pal = gm.uvKind[i] == GenMesh.UvPalette ? Mathf.RoundToInt(gm.uv[i].y) : ShipBlockPalette.Race;
            Color c;
            switch (slot)
            {
                case GenMesh.Accent: c = accent; break;
                case GenMesh.Emis: c = pal == ShipBlockPalette.Race ? emis : ShipBlockPalette.At(pal, cs, true); break;
                case GenMesh.Mark: c = pal == ShipBlockPalette.Race ? accent : ShipBlockPalette.At(pal, cs, false); break;
                case GenMesh.Dark: c = Gunmetal; break;
                default: c = hull; break;
            }
            if (slot != GenMesh.Emis)
            {
                float lam = Vector3.Dot(gm.n[i], L3Light);
                float shade = 0.40f + 0.62f * Mathf.Max(0f, lam) + 0.10f * Mathf.Max(0f, -lam);
                c *= Mathf.Round(shade * 14f) / 14f;
            }
            if (cell < l3Tints.Count)
            {
                var tint = l3Tints[cell];
                if (tint.a > 0f) c = Color.Lerp(c, new Color(tint.r, tint.g, tint.b), tint.a);
                c *= l3Muls[cell];
            }
            l3Uvs.Add(L3PalUv(c));
        }
        l3AllTris.Clear();
        for (int k = 0; k < GenMesh.Slots; k++) l3AllTris.AddRange(gm.tris[k]);
        mesh.Clear();
        mesh.indexFormat = n > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
        mesh.SetVertices(gm.v);
        mesh.SetNormals(gm.n);
        mesh.SetUVs(0, l3Uvs);
        mesh.subMeshCount = 1;
        mesh.SetTriangles(l3AllTris, 0);
        mesh.RecalculateBounds();
        L3PalApply();
    }

    // ---- the design's pieces (L3Rebuild) ---------------------------------------------------------------
    /// The visible (not ghosted) cells as piece meshes into l3SolidMesh; ghosted cells as see-through cube
    /// faces into ghostVerts / ghostTris (as before).
    void L3BuildPieces(Dictionary<int, ShipDesignPart> cells3, Dictionary<int, bool> exposed, int hoverGroup, bool split,
                       HashSet<int> mainPiece, List<Vector3> ghostVerts, List<int> ghostTris)
    {
        L3EnsurePieceMats();
        int civ = DesignCiv;
        // Geometry is rebuilt only when the design, the slice or the race changed; a hover change (the hovered
        // system lights up) only recolours the cached mesh.
        string sig = working.LayoutSnapshot() + "|" + (int)sliceAxis + "," + layerZ + "," + sliceX + "," + sliceY + "," + l3CutSide + "," + civ;
        if (sig != l3GeoSig || l3GeoGm == null)
        {
            l3GeoSig = sig;
            L3PalReset();
            var pf = ShipPieceKit.ProfileOf(civ);
            var pcs = ShipPieceKit.Cells(working);
            var gm = new GenMesh();
            l3Starts.Clear(); l3GeoCells.Clear(); l3GhostV.Clear(); l3GhostT.Clear();
            for (int i = 0; i < working.parts.Count && i < pcs.Length; i++)
            {
                var p = working.parts[i];
                Vector3 centre = CellCentre(p.x, p.y, p.z);
                if (Ghosted(p.x, p.y, p.z))
                {
                    for (int f = 0; f < 6; f++)
                    {
                        var d = L3Faces[f];
                        if (cells3.TryGetValue(ShipDesign.CellKey(p.x + d.x, p.y + d.y, p.z + d.z), out var gn) && Ghosted(gn.x, gn.y, gn.z)) continue;
                        AddFace(l3GhostV, l3GhostT, centre, StageDir(d), 0.5f);
                    }
                    continue;
                }
                var pc = pcs[i];
                for (int fv = 0; fv < 6; fv++)
                {
                    var dv = L3Faces[fv];
                    bool seeThrough = cells3.TryGetValue(ShipDesign.CellKey(p.x + dv.x, p.y + dv.y, p.z + dv.z), out var vn) && Ghosted(vn.x, vn.y, vn.z);
                    if (seeThrough) pc = ShipPieceKit.Unsolid(pc, fv);
                }
                l3Starts.Add(gm.v.Count);
                l3GeoCells.Add(i);
                ShipPieceKit.EmitCell(gm, pc, centre, pf, 0, null);
            }
            l3Starts.Add(gm.v.Count);
            l3GeoGm = gm;
            l3GeoStarts.Clear(); l3GeoStarts.AddRange(l3Starts);
            l3PreviewKey = long.MinValue;   // the preview's neighbours may have changed
        }
        else { l3Starts.Clear(); l3Starts.AddRange(l3GeoStarts); }
        ghostVerts.AddRange(l3GhostV);
        ghostTris.AddRange(l3GhostT);

        l3Tints.Clear(); l3Muls.Clear();
        foreach (int i in l3GeoCells)
        {
            var p = working.parts[i];
            Color tint = Color.clear;
            if (exposed.TryGetValue(p.group, out bool ok) && !ok) tint = new Color(1f, 0.2f, 0.2f, 0.6f);
            else if (split && !mainPiece.Contains(ShipDesign.CellKey(p.x, p.y, p.z))) tint = new Color(1f, 0.8f, 0.35f, 0.55f);
            if (p.group == hoverGroup) tint = tint.a > 0f ? Color.Lerp(tint, new Color(1f, 1f, 1f, tint.a), 0.4f) : new Color(1f, 1f, 1f, 0.28f);
            l3Tints.Add(tint);
            l3Muls.Add(OnSlice(p.x, p.y, p.z) ? 1f : 0.55f);
        }
        L3Upload(l3SolidMesh, l3GeoGm, civ);
        var mr = l3Solid.GetComponent<MeshRenderer>();
        if (mr.sharedMaterial != l3PieceMat || mr.sharedMaterials.Length != 1) mr.sharedMaterials = new[] { l3PieceMat };
    }

    string l3GeoSig;
    GenMesh l3GeoGm;
    readonly List<int> l3GeoCells = new List<int>(), l3GeoStarts = new List<int>(), l3GhostT = new List<int>();
    readonly List<Vector3> l3GhostV = new List<Vector3>();

    // ---- preview under the cursor ---------------------------------------------------------------------
    /// The selected piece where the brush would put it (and its mirror copies), see-through. Every frame;
    /// rebuilt only when the cell, piece, brush, mirror planes or the design change.
    void L3UpdatePreview()
    {
        if (l3Stage == null) return;
        if (l3Preview == null)
        {
            L3EnsurePieceMats();
            l3Preview = L3MeshObject("Preview", out l3PreviewMesh);
            l3Preview.GetComponent<MeshRenderer>().sharedMaterial = l3PreviewMat;
        }
        bool show = paintMode && (stroke == Stroke.None || stroke == Stroke.Paint) && IsCell(hover)
                    && working.InGrid(hover.x, hover.y, hover.z) && OnSlice(hover.x, hover.y, hover.z)
                    && ShipComponents.Get(selectedComponent) != null;
        if (l3Preview.activeSelf != show) l3Preview.SetActive(show);
        if (!show) return;
        long key = hover.x + 64L * (hover.y + 64L * (hover.z + 32L));
        key = key * 31 + (selectedComponent ?? "").GetHashCode();
        key = key * 31 + brushRot * 32 + brushShape;
        key = key * 31 + MirrorMask * 4096 + mirrorAxisX2 * 64 + mirrorAxis2;
        key = key * 31 + mirrorAxisZ2 * 1024 + DesignCiv;
        // 2026-12-14 hull shapes: the rot the click would give (auto-orient's choice here) is part of the key.
        var c = ShipComponents.Get(selectedComponent);
        byte rot = BrushRotAt(c, hover), shape = BrushShapeFor(c);
        key = key * 131 + rot;
        if (key == l3PreviewKey) return;
        l3PreviewKey = key;

        int fdeg = BrushFacingDeg(c, hover);
        int civ = DesignCiv;
        var pf = ShipPieceKit.ProfileOf(civ);
        var gm = new GenMesh();
        l3Starts.Clear(); l3Tints.Clear(); l3Muls.Clear();
        // 2026-12-15: a click here that would be refused shows its preview RED (the hint strip under the view says
        // why). Asked only when the preview is rebuilt: the key above changes with the cell / brush, and every
        // edit resets it (the geometry rebuild), so the verdict is never stale.
        var verdictTint = PaintVerdict(hover, out _) ? Color.clear : new Color(1f, 0.22f, 0.18f, 0.7f);
        l3Starts.Add(0); l3Tints.Add(verdictTint); l3Muls.Add(1.1f);
        var pc = ShipPieceKit.CellFor(working, hover.x, hover.y, hover.z, selectedComponent, rot, shape, fdeg, true);
        ShipPieceKit.EmitCell(gm, pc, CellCentre(hover.x, hover.y, hover.z), pf, 0, null);
        if (AnyMirror)
            foreach (var kv in MirrorCopies(hover))
            {
                var m = kv.Value;
                int mf = fdeg;
                if (ShipDesign.HasArc(c) && !c.spinal) mf = (ShipPieces.MirrorFacing(fdeg / 45 + 1, kv.Key) - 1) * 45;
                byte ms = ShipPieces.MirrorShape(shape, kv.Key);   // 2026-12-14 designer mirror: the twin's true mirror image
                var mc = ShipPieceKit.CellFor(working, m.x, m.y, m.z, selectedComponent, ShipPieces.MirrorPieceRot(c, ms, rot, kv.Key), ms, mf, true);
                l3Starts.Add(gm.v.Count); l3Tints.Add(verdictTint); l3Muls.Add(0.9f);
                ShipPieceKit.EmitCell(gm, mc, CellCentre(m.x, m.y, m.z), pf, 0, null);
            }
        L5Gizmo(gm, c, CellCentre(hover.x, hover.y, hover.z), rot, fdeg);   // 2026-12-14 rotate any part: forward / up / right arrows
        l3Starts.Add(gm.v.Count);
        L3Upload(l3PreviewMesh, gm, civ);
    }

    // ---- the brush ------------------------------------------------------------------------------------
    /// The rot a new tile of `c` gets: the brush's, for pieces that turn (drives, structure, shaped plates).
    byte BrushRotFor(ComponentDef c)
    {
        if (c == null) return 0;
        // 2026-12-14 rotate any part: every system turns too (not a spinal mount; not a plain cube).
        bool turns = c.kind == ComponentKind.Thruster || c.structure || (ShipDesign.IsArmour(c) ? BrushShapeFor(c) != 0 : !c.spinal);
        return turns ? brushRot : (byte)0;
    }

    /// The shape a new tile of `c` gets: the brush's, for armour-class blocks only (systems need full cells).
    byte BrushShapeFor(ComponentDef c) => c != null && ShipDesign.IsArmour(c) && !c.structure ? brushShape : (byte)0;

    /// A new gun's facing (degrees): auto (out of its open side) at brush yaw 0, else the brush's quarter.
    int BrushFacingDeg(ComponentDef c, Vector3Int cell)
    {
        if (c == null || !ShipDesign.HasArc(c) || c.spinal) return 0;
        int yaw = ShipDesign.RotYaw(brushRot);
        if (yaw != 0) return yaw * 90;
        // 2026-12-14 rotate any part: a gun standing on a side wall fires out of that wall by default.
        var u = ShipPieces.Up(BrushRotAt(c, cell));
        if (u.z == 0) return DegOfDir(u);
        return working.AutoFacing(cell.x, cell.y, cell.z);
    }

    /// After a successful paint: give the tile at `cell` the brush's rot / shape / facing, reflected by `mask`.
    void ApplyBrush(Vector3Int cell, int mask)
    {
        var p = working.At(cell.x, cell.y, cell.z);
        if (p == null || p.id != selectedComponent) return;
        var c = ShipComponents.Get(p.id);
        if (c == null) return;
        byte shape = BrushShapeFor(c);
        if (shape != 0) p.shape = ShipPieces.MirrorShape(shape, mask);
        // 2026-12-14 hull shapes: the stroke's own cell takes auto-orient's choice (BrushRotAt); its mirror twins
        // reflect THAT, so a mirrored hull bevels symmetrically.
        byte rot = mask == 0 ? (l5LastRot = BrushRotAt(c, cell)) : l5LastRot;
        p.rot = ShipDesign.IsDirectional(c, p) ? (mask == 0 ? rot : ShipPieces.MirrorPieceRot(c, p.shape, rot, mask)) : (byte)0;   // 2026-12-14: a true reflection
        int yaw = ShipDesign.RotYaw(brushRot);
        if (p.primary && ShipDesign.HasArc(c) && !c.spinal && yaw != 0)
            p.facing = ShipPieces.MirrorFacing(yaw * 2 + 1, mask);
        else if (p.primary && ShipDesign.HasArc(c) && !c.spinal && p.rot != 0 && ShipPieces.Up(p.rot).z == 0)
            p.facing = DegOfDir(ShipPieces.Up(p.rot)) / 45 + 1;   // 2026-12-14 rotate any part: a side-wall gun fires out of its wall
    }

    void RotateBrush(bool pitch)
    {
        TakeBrushFromAuto();   // 2026-12-14 hull shapes: over an empty cell, turn what auto-orient shows there
        bool flip = ShipDesign.RotFlip(brushRot);   // 2026-12-14 designer mirror: keep the flag (and the roll)
        int roll = ShipDesign.RotRoll(brushRot);
        brushRot = pitch ? ShipDesign.MakeRot(ShipDesign.RotYaw(brushRot), ShipDesign.RotPitch(brushRot) + 1, roll, flip)
                         : ShipDesign.MakeRot(ShipDesign.RotYaw(brushRot) + 1, ShipDesign.RotPitch(brushRot), roll, flip);
        var c = ShipComponents.Get(selectedComponent);
        string what;
        if (c != null && ShipDesign.HasArc(c) && !c.spinal && (brushRot & ~3) == 0)
            what = ShipDesign.RotYaw(brushRot) == 0 ? "new guns face out of their open side (auto)" : $"new guns face {ShipDesign.FacingName(ShipDesign.RotYaw(brushRot) * 90)}";
        else if (c != null && !ShipDesign.IsArmour(c) && !c.structure && c.kind != ComponentKind.Thruster)
            what = $"new parts {PartOrientText(c, brushRot, ShipDesign.RotYaw(brushRot) * 90)}";
        else
            what = $"new pieces {OrientText(brushRot)} (yaw {ShipDesign.RotYaw(brushRot) * 90}°, pitch {ShipDesign.RotPitch(brushRot) * 90}°)";
        SetStatus("Brush turned: " + what + ".", true);
        l3PreviewKey = long.MinValue;
    }

    static string DirName(Vector3Int f)
    {
        if (f.x > 0) return "ahead";
        if (f.x < 0) return "astern";
        if (f.y > 0) return "to starboard";
        if (f.y < 0) return "to port";
        return f.z > 0 ? "up" : "down";
    }

    /// R over a placed piece that turns: drives / structure / shaped plates 90° (Shift: pitch), a gun's facing
    /// 90° (Shift: the other way). Its mirror twins turn to match. One undo step. False if nothing there turns.
    bool RotatePlacedPiece(Vector3Int cell, bool shift)
    {
        var p = working.At(cell.x, cell.y, cell.z);
        var c = p != null ? ShipComponents.Get(p.id) : null;
        if (c == null) return false;
        if (ShipDesign.HasArc(c) && !c.spinal)
        {
            PushUndo();
            working.RotateFacing(cell.x, cell.y, cell.z, shift ? -2 : 2);
            var sys = working.SystemAt(cell.x, cell.y, cell.z);
            int deg = working.FacingOf(sys);
            int code = deg / 45 + 1;
            if (AnyMirror)
                foreach (var kv in MirrorCopies(cell))
                {
                    var tw = working.At(kv.Value.x, kv.Value.y, kv.Value.z);
                    if (tw == null || tw.id != p.id || tw.group == p.group) continue;
                    var tsys = working.SystemAt(tw.x, tw.y, tw.z);
                    var prim = ShipDesign.PrimaryOf(tsys);
                    if (prim == null) continue;
                    foreach (var m in tsys) m.facing = 0;
                    prim.facing = ShipPieces.MirrorFacing(code, kv.Key);
                }
            SetStatus($"{c.name} faces {ShipDesign.FacingName(deg)} ({deg}°), arc {ShipDesign.ArcOf(c):0}°.", true);
            RefreshEdit();
            return true;
        }
        if (!ShipDesign.IsDirectional(c, p)) return false;
        PushUndo();
        working.RotatePiece(cell.x, cell.y, cell.z, shift);
        int r = working.At(cell.x, cell.y, cell.z).rot;
        if (AnyMirror)
            foreach (var kv in MirrorCopies(cell))
            {
                var tw = working.At(kv.Value.x, kv.Value.y, kv.Value.z);
                if (tw != null && tw.id == p.id && ShipDesign.IsDirectional(c, tw)) tw.rot = ShipPieces.MirrorPieceRot(c, tw.shape, r, kv.Key);   // 2026-12-14: its mirror image, flag and all
            }
        SetStatus($"{c.name}: {OrientText(r)} (yaw {ShipDesign.RotYaw(r) * 90}°, pitch {ShipDesign.RotPitch(r) * 90}°). Alt+R rolls it.", true);
        RefreshEdit();
        return true;
    }

    // ---- palette (category tabs, locked rows, shape picker) ---------------------------------------------
    /// Is `c` listed in the palette at all? Legacy parts never; another race's exclusive only in Dev Mode
    /// (where it is unlocked anyway).
    static bool PaletteLists(ComponentDef c)
    {
        if (c == null || c.legacy) return false;
        if (ShipComponents.Unlocked(c)) return true;
        return c.species < 0 || c.species == ShipComponents.SpeciesIndexOf(null);
    }

    void BuildPaletteTabs()
    {
        for (int row = 0; row < 2; row++)
        {
            var r = UIFactory.NewUI(paletteHolder, "Tabs");
            var h = r.AddComponent<HorizontalLayoutGroup>();
            h.spacing = 2; h.childControlWidth = true; h.childControlHeight = true; h.childForceExpandWidth = true; h.childForceExpandHeight = true;
            UIFactory.AddLayout(r, 22f);
            int from = row == 0 ? -1 : 4, to = row == 0 ? 3 : ShipPieces.Categories.Length - 1;
            for (int k = from; k <= to; k++)
            {
                int tab = k < 0 ? -1 : (int)ShipPieces.Categories[k];
                string label = k < 0 ? "All" : ShipPieces.CategoryShort(ShipPieces.Categories[k]);
                var b = UIFactory.Button(r.transform, label, () => { paletteTab = tab; BuildPalette(); }, 22);
                var t = b.GetComponentInChildren<TMP_Text>();
                t.enableAutoSizing = true; t.fontSizeMin = 8; t.fontSizeMax = UITheme.SmallSize;
                b.GetComponent<Image>().color = paletteTab == tab ? UITheme.ButtonActive : UITheme.ButtonBg;
                if (k >= 0) UIFactory.Tooltip(b.gameObject, ShipPieces.CategoryName(ShipPieces.Categories[k]));
            }
        }
    }

    /// The plate shape picker, shown while an armour-class block is selected. 2026-12-14 hull shapes: the grouped
    /// icon palette with auto-orient and Bevel edges (ShipDesignerWindow.Shapes.cs).
    void BuildShapePicker() => BuildShapePalette();

    /// Category header + rows for one palette category (the All tab shows every category in turn).
    void BuildPaletteCategory(PaletteCategory cat, HullBalance hull)
    {
        var list = new List<ComponentDef>();
        foreach (var c in ShipComponents.All)
            if (ShipPieces.CategoryOf(c) == cat && PaletteLists(c)) list.Add(c);
        if (list.Count == 0) return;
        // usable first, then the locked ones
        list.Sort((a, b) => (PaletteUsable(a, hull) ? 0 : 1).CompareTo(PaletteUsable(b, hull) ? 0 : 1));
        int usable = 0;
        foreach (var c in list) if (PaletteUsable(c, hull)) usable++;
        bool open = !collapsedCats.Contains(cat);
        var head = UIFactory.Button(paletteHolder, $"{(open ? "-" : "+")}  {ShipPieces.CategoryName(cat)}  <color=#9FB4C8>({usable}/{list.Count})</color>",
            () => { if (!collapsedCats.Add(cat)) collapsedCats.Remove(cat); BuildPalette(); }, 24);
        var headText = head.GetComponentInChildren<TMP_Text>();
        headText.alignment = TextAlignmentOptions.Left; headText.margin = new Vector4(8, 0, 4, 0);
        headText.fontSize = UITheme.SmallSize; headText.fontStyle = FontStyles.Bold;
        head.GetComponent<Image>().color = UITheme.HeaderBg;
        if (!open) return;
        foreach (var c in list) PaletteRow(c, PaletteLock(c, hull));
    }

    readonly HashSet<PaletteCategory> collapsedCats = new HashSet<PaletteCategory>();

    static bool PaletteUsable(ComponentDef c, HullBalance hull) => ShipComponents.Unlocked(c) && ShipComponents.AllowedOn(c, hull, out _);

    /// Why a palette row can't be picked ("" = it can).
    static string PaletteLock(ComponentDef c, HullBalance hull)
    {
        if (!ShipComponents.Unlocked(c))
        {
            string why = ShipComponents.LockReason(c, null);
            return string.IsNullOrEmpty(why) ? "locked" : why;
        }
        if (!ShipComponents.AllowedOn(c, hull, out string hw)) return "not on this hull: " + hw;
        return "";
    }

    /// A component's palette category and unlock line for its tooltip.
    static string PieceTipExtra(ComponentDef c)
    {
        var sb = new System.Text.StringBuilder();
        sb.Append($"\n<color=#9FB4C8>Category:</color> {ShipPieces.CategoryName(ShipPieces.CategoryOf(c))}");
        if (string.IsNullOrEmpty(c.tech)) sb.Append(" · available from the start");
        else
        {
            var t = TechDatabase.Get(c.tech);
            sb.Append($" · unlocked by <color=#C9A94D>{(t != null ? t.name : c.tech)}</color>");
        }
        if (c.species >= 0)
        {
            var sp = SpeciesDatabase.Get(c.species);
            sb.Append($" · {(sp != null ? sp.name : "race")} only");
        }
        if (c.structure) sb.Append("\nStructure: no interior space; turns with R / Shift+R (wings and fins lift evasion).");
        else if (c.kind == ComponentKind.Thruster) sb.Append("\nR / Shift+R turn the drive: only drives pushing astern add thrust; sideways or vertical ones are manoeuvring thrusters (evasion ×1.5).");
        else if (ShipDesign.IsArmour(c)) sb.Append("\nPick a plate shape above the list (blocks, slopes, corners, curves, details; [ / ] step). Auto-orient (K) turns a new shaped plate to fit; R / Shift+R / Alt+R turn it by hand. Shaped plates weigh and cost by their volume.");
        return sb.ToString();
    }

    // ---- showcase -------------------------------------------------------------------------------------
    /// Open the designer on a showcase bench design for `species` (0 Terrans .. 4 Sylvans): one of EVERY
    /// palette piece (locked ones too), each on its own cell on top of a hull slab (fittings face space),
    /// drives along the stern, wings and fins on the flanks, a spinal mount at the bow, plates in every
    /// shape. Not saved; ignores research, interior space and control (a picture, not a ship).
    public static void OpenShowcase(int species)
    {
        var w = Instance;
        if (w == null) { Debug.LogWarning("[ShipDesigner] OpenShowcase: the designer window does not exist yet."); return; }
        w.Open();
        w.BuildShowcase(species);
    }

    /// The same showcase for each race in turn is just OpenShowcase(0..4); this cycles to the next one.
    public static void ShowcaseNextRace()
    {
        var w = Instance;
        if (w == null || w.working == null) { OpenShowcase(0); return; }
        OpenShowcase((w.DesignCiv + 1) % Mathf.Max(1, ShipThumbnails.CivCount));
    }

    void BuildShowcase(int species)
    {
        NewDesignFor("Titan");
        working.species = Mathf.Clamp(species, 0, Mathf.Max(0, ShipThumbnails.CivCount - 1));
        working.name = "Piece showcase";
        if (nameField != null) nameField.text = working.name;
        const int X0 = 4, X1 = 35, Y0 = 6, Y1 = 21;
        void Put(string id, int cx, int cy, int cz, byte rot = 0, byte shape = 0)
        {
            if (!working.InGrid(cx, cy, cz) || working.At(cx, cy, cz) != null) return;
            working.parts.Add(new ShipDesignPart { x = cx, y = cy, z = cz, id = id, rot = rot, shape = shape });
        }
        // the slab
        for (int x = X0; x <= X1; x++)
            for (int y = Y0; y <= Y1; y++) Put(ShipDesign.FrameId, x, y, 0);
        int sx = X0, sy = Y0;
        int sternY = Y0;
        var wings = new List<ComponentDef>();
        foreach (var c in ShipComponents.All)
        {
            if (c == null || c.legacy) continue;
            if (c.kind == ComponentKind.Thruster)
            {
                // drives in the stern row, exhaust astern
                if (sternY <= Y1) { Put(c.id, X0 - 1, sternY, 0); sternY += 2; }
                continue;
            }
            if (c.spinal) { Put(c.id, X1 + 1, (Y0 + Y1) / 2, 0); continue; }
            if (c.structure)
            {
                var a = ShipPieces.ArchOf(c);
                if (a == PieceArch.Wing || a == PieceArch.DeltaWing || a == PieceArch.Fin) { wings.Add(c); continue; }
            }
            if (c.id == ShipDesign.FrameId) continue;
            Put(c.id, sx, sy, 1);
            sy += 2;
            if (sy > Y1) { sy = Y0; sx += 2; }
            if (sx > X1) { sx = X0 + 1; sy = Y0 + 1; }
        }
        // wings and fins on the flanks (port ones mirrored), and a fin on the dorsal line
        int wx = X0 + 4;
        foreach (var c in wings)
        {
            var a = ShipPieces.ArchOf(c);
            if (a == PieceArch.Fin) { Put(c.id, wx, Y0 - 1, 0); Put(c.id, wx, Y1 + 1, 0); Put(c.id, wx, (Y0 + Y1) / 2 + 1, 1); }
            else
            {
                Put(c.id, wx, Y1 + 1, 0, 0);
                Put(c.id, wx, Y0 - 1, 0, ShipPieces.MirrorPieceRot(c, 0, 0, 2));   // the port twin: a true mirror image
            }
            wx += 4;
        }
        // one plate of every shape, turned to show it, along the bow on the bottom layer
        int px = X0, prow = (Y0 + Y1) / 2 - 2;
        foreach (var s in ShipPieces.BrushShapes)
        {
            Put("arm_composite", px, prow, -1, ShipDesign.MakeRot(px / 2 % 4, 0), s);
            px += 2;
            if (px > X1) { px = X0; prow += 2; }   // 2026-12-14 hull shapes: 32 shapes take two rows
        }
        working.Normalize();
        LatticeOnLoad();
        if (AnyMirror) RecomputeAxis();
        RefreshAll();
        SetStatus($"Showcase: {working.parts.Count} tiles, every piece once, as {SpeciesName(working.species)}. Not saved.", true);
    }

    static string SpeciesName(int species)
    {
        var sp = SpeciesDatabase.Get(species);
        return sp != null ? sp.name : "species " + species;
    }
}
