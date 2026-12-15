using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// ============================================================================================
// SHIP DESIGNER — HULL SHAPES (2026-12-14, hull shapes pass; geometry in Data/ShipShapes.cs)
//
// Jacob: "many more hull and ship geometries so that we can have sloped and angled pieces ... Please make the
// editor and building intuitive as much as you possibly can." This partial is the building side:
//   * The SHAPE PALETTE (shown while an armour / frame block is selected): every shape as a little shaded icon,
//     grouped Blocks / Slopes / Corners / Curves / Details, each with a tooltip (what it is for, its volume, its
//     armour). Icons are ray-marched once from ShipShapes.Contains (the same geometry the mesh is cut from) and
//     cached for the session.
//   * AUTO-ORIENT (on by default, K toggles, remembered): a new shaped plate turns itself to fit where it goes —
//     full faces against its neighbours (flush with shaped ones), its cut face toward open space, then toward
//     the side of the cell the cursor leans to (ShipShapes.AutoOrient). The see-through preview shows the result
//     before the click. R / Shift+R / Alt+R over an empty cell take over for THAT cell (the preview turns from
//     the auto orientation); move to another cell and auto-orient picks up again. Mirror twins take the
//     mirrored orientation of the original (ShipPieces.MirrorPieceRot), never their own guess.
//   * BEVEL EDGES: one button turns every exposed armour / frame cube on an outer edge into the selected edge
//     shape (slope, bevel or curved slope) and every outer corner into its matching corner (corner, bevel tip,
//     dome), oriented to meet flush. One undo step.
//   * KEYS (only free ones; the camera keys belong to the camera): [ / ] previous / next shape, K auto-orient on
//     / off, Alt+R roll (quarter turn about the piece's own forward axis). R / Shift+R as before.
// ============================================================================================
public partial class ShipDesignerWindow
{
    const string AutoOrientPref = "ShipDesigner.AutoOrient";
    int autoOrientState = -1;   // read from PlayerPrefs on first use (not allowed in a MonoBehaviour field initializer)
    bool autoOrient
    {
        get { if (autoOrientState < 0) autoOrientState = PlayerPrefs.GetInt(AutoOrientPref, 1) != 0 ? 1 : 0; return autoOrientState == 1; }
        set { autoOrientState = value ? 1 : 0; }
    }
    bool shapesOpen = true;
    /// The cell where R / Shift+R / Alt+R took over from auto-orient (NoCell-like when none).
    Vector3Int l5ManualCell = new Vector3Int(-1, -1, 0);
    /// The rot the last ApplyBrush gave the stroke's own cell (its mirror twins reflect it).
    byte l5LastRot;
    // auto-orient cache for the preview (per frame it only re-scores when something it reads changed)
    Dictionary<int, ShipDesignPart> l5At;
    string l5AtSig;
    long l5AutoKey = long.MinValue;
    byte l5AutoRot;

    static readonly Dictionary<byte, Texture2D> shapeIcons = new Dictionary<byte, Texture2D>();

    // ---- auto-orient --------------------------------------------------------------------------------
    /// Does auto-orient decide the rot of a new piece of `c` (a shaped plate, auto-orient on)?
    bool AutoApplies(ComponentDef c) => autoOrient && c != null && BrushShapeFor(c) != 0 && ShipShapes.Known(BrushShapeFor(c));

    /// The rot a new piece of `c` gets at `cell`: auto-orient's choice there, unless R / Alt+R took over at that
    /// cell (or auto-orient is off), then the brush's.
    byte BrushRotAt(ComponentDef c, Vector3Int cell)
    {
        // 2026-12-14 rotate any part: an upright system brush stands on the hull's open face (ShipDesignerWindow.Orient.cs).
        if (working != null && cell != l5ManualCell && SysAutoApplies(c)) return SystemRotAt(c, cell);
        if (!AutoApplies(c) || cell == l5ManualCell || working == null) return BrushRotFor(c);
        byte shape = BrushShapeFor(c);
        Vector3 hint = cell == hover ? L5CursorLean() : Vector3.zero;
        // The preview asks every frame: re-score only when the design, cell, lean, shape or brush changed.
        L5Cells();
        int hx = Mathf.RoundToInt(hint.x * 2f) + 1, hy = Mathf.RoundToInt(hint.y * 2f) + 1, hz = Mathf.RoundToInt(hint.z * 2f) + 1;
        long key = cell.x + 64L * (cell.y + 64L * (cell.z + 32L));
        key = (key * 27 + hx * 9 + hy * 3 + hz) * 256 + shape;
        key = key * 256 + brushRot;
        if (key == l5AutoKey) return l5AutoRot;
        l5AutoKey = key;
        l5AutoRot = ShipShapes.AutoOrient(shape, l5At, cell.x, cell.y, cell.z, hint, ShipShapes.Canonical(shape, brushRot));
        return l5AutoRot;
    }

    /// Where the pointer leans inside the hovered cell, in lattice axes (each component -0.5..0.5 on the slice's
    /// two in-plane axes, 0 when near the middle): a slope placed near a cell's bow edge faces the bow.
    Vector3 L5CursorLean()
    {
        if (!l3On || l3Cam == null || l3Image == null || l3Stage == null) return Vector3.zero;
        if (!L3MouseUv(out Vector2 uv, out _)) return Vector3.zero;
        if (uv.x < 0f || uv.x > 1f || uv.y < 0f || uv.y > 1f) return Vector3.zero;
        Ray ray = l3Cam.ViewportPointToRay(new Vector3(uv.x, uv.y, 0f));
        Vector3 o = l3Stage.position;
        Plane plane;
        if (sliceAxis == SliceAxis.Z) plane = new Plane(Vector3.up, o + Vector3.up * layerZ);
        else if (sliceAxis == SliceAxis.X) plane = new Plane(Vector3.forward, o + Vector3.forward * (sliceX + 0.5f - L3CX));
        else plane = new Plane(Vector3.right, o + Vector3.right * (sliceY + 0.5f - L3CY));
        if (!plane.Raycast(ray, out float enter) || enter <= 0f) return Vector3.zero;
        Vector3 p = ray.GetPoint(enter) - o;
        float fx = p.z + L3CX - Mathf.Floor(p.z + L3CX) - 0.5f;
        float fy = p.x + L3CY - Mathf.Floor(p.x + L3CY) - 0.5f;
        float fz = p.y - Mathf.Round(p.y);
        if (sliceAxis == SliceAxis.Z) fz = 0f; else if (sliceAxis == SliceAxis.X) fx = 0f; else fy = 0f;
        var lean = new Vector3(Mathf.Abs(fx) > 0.18f ? fx : 0f, Mathf.Abs(fy) > 0.18f ? fy : 0f, Mathf.Abs(fz) > 0.18f ? fz : 0f);
        return lean;
    }

    // ---- keys ([ ] shape, K auto-orient, Alt+R roll) ------------------------------------------------------
    /// From L3Keys every frame (designer focused, no stroke). Alt+R is read here because L3Keys stops at Alt.
    void L5ShapeKeys()
    {
        bool ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
        bool alt = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
        if (ctrl) return;
        if (alt)
        {
            if (Input.GetKeyDown(KeyCode.R)) RollAtCursor();
            return;
        }
        if (Input.GetKeyDown(KeyCode.LeftBracket)) CycleShape(-1);
        else if (Input.GetKeyDown(KeyCode.RightBracket)) CycleShape(1);
        if (Input.GetKeyDown(KeyCode.K)) SetAutoOrient(!autoOrient);
        if (Input.GetKeyDown(KeyCode.M)) FlipAtCursor();   // 2026-12-14 rotate any part: flip (ShipDesignerWindow.Orient.cs)
    }

    void SetAutoOrient(bool on)
    {
        autoOrient = on;
        PlayerPrefs.SetInt(AutoOrientPref, on ? 1 : 0);
        PlayerPrefs.Save();
        l5ManualCell = NoCell;
        l3PreviewKey = long.MinValue;
        SetStatus(on ? "Auto-orient ON: new shaped plates turn to fit their neighbours (K turns it off; R / Shift+R / Alt+R override one cell)."
                     : "Auto-orient OFF: new shaped plates keep the brush's turn (R yaw, Shift+R pitch, Alt+R roll; K turns it back on).", true);
        if (paletteHolder != null && working != null) BuildPalette();
    }

    void CycleShape(int step)
    {
        var c = ShipComponents.Get(selectedComponent);
        if (c == null || !ShipDesign.IsArmour(c) || c.structure) { SetStatus("[ / ] pick a plate shape: select an armour or frame block first.", false); return; }
        var all = ShipPieces.BrushShapes;
        int i = System.Array.IndexOf(all, brushShape);
        i = ((i < 0 ? 0 : i + step) % all.Length + all.Length) % all.Length;
        PickShape(all[i]);
    }

    void PickShape(byte sh)
    {
        brushShape = sh;
        l5ManualCell = NoCell;
        l3PreviewKey = long.MinValue;
        var info = ShipShapes.Info(sh);
        string what = info != null ? info.blurb : "";
        SetStatus($"Shape: {ShipPieces.ShapeName(sh)} ({ShipPieces.ShapeVolume(sh) * 100f:0}% of a cube). {what} " +
                  (autoOrient ? "Auto-orient turns it to fit; R / Shift+R / Alt+R override." : "R yaw · Shift+R pitch · Alt+R roll."), true);
        BuildPalette();
    }

    /// Alt+R: roll the piece under the cursor a quarter turn about its own forward axis (its mirror twins with
    /// it), else roll the brush (taking over from auto-orient at this cell).
    void RollAtCursor()
    {
        var p = IsCell(hover) ? working.At(hover.x, hover.y, hover.z) : null;
        var c = p != null ? ShipComponents.Get(p.id) : null;
        if (p != null && c != null && ShipDesign.IsDirectional(c, p))
        {
            PushUndo();
            p.rot = ShipDesign.WithRoll(p.rot, ShipDesign.RotRoll(p.rot) + 1);
            if (p.shape > 16 && ShipShapes.Known(p.shape) && !c.structure) p.rot = ShipShapes.Canonical(p.shape, p.rot);
            if (AnyMirror)
                foreach (var kv in MirrorCopies(hover))
                {
                    var tw = working.At(kv.Value.x, kv.Value.y, kv.Value.z);
                    if (tw != null && tw.id == p.id && ShipDesign.IsDirectional(c, tw)) tw.rot = ShipPieces.MirrorPieceRot(c, tw.shape, p.rot, kv.Key);
                }
            SetStatus($"{c.name}: {PartOrientText(c, p.rot, FacingAt(p))}.", true);
            RefreshEdit();
            return;
        }
        if (p != null && c != null) { SetStatus($"{c.name} does not turn (a plain cube or a spinal mount).", false); return; }
        TakeBrushFromAuto();
        brushRot = ShipDesign.WithRoll(brushRot, ShipDesign.RotRoll(brushRot) + 1);
        l3PreviewKey = long.MinValue;
        var bc = ShipComponents.Get(selectedComponent);
        SetStatus($"Brush rolled: new parts {PartOrientText(bc, brushRot, ShipDesign.RotYaw(brushRot) * 90)}.", true);
    }

    /// Before R / Shift+R / Alt+R turn the brush over an empty cell: start from what auto-orient shows there, and
    /// keep it manual for this cell.
    void TakeBrushFromAuto()
    {
        var c = ShipComponents.Get(selectedComponent);
        if (!(AutoApplies(c) || SysAutoApplies(c)) || !IsCell(hover) || working.At(hover.x, hover.y, hover.z) != null) return;
        if (hover != l5ManualCell) brushRot = BrushRotAt(c, hover);
        l5ManualCell = hover;
    }

    /// "points ahead, rolled 90°" — a rot in words for the status line.
    static string OrientText(int rot)
    {
        var sb = new System.Text.StringBuilder();
        sb.Append("points ").Append(DirName(ShipPieces.Forward(rot)));
        var u = ShipPieces.Up(rot);
        if (u.z <= 0) sb.Append(", top ").Append(DirName(u));
        int roll = ShipDesign.RotRoll(rot);
        if (roll != 0) sb.Append($", rolled {roll * 90}°");
        if (ShipDesign.RotFlip(rot)) sb.Append(", flipped");
        return sb.ToString();
    }

    // ---- palette -------------------------------------------------------------------------------------
    /// The shape palette (replaces the 2026-12-14 one-row picker): a header that folds it, then the icon grid by
    /// group, then Auto-orient and Bevel edges, then the keys.
    void BuildShapePalette()
    {
        var c = ShipComponents.Get(selectedComponent);
        if (c == null || !ShipDesign.IsArmour(c) || c.structure) return;
        var head = UIFactory.Button(paletteHolder, $"{(shapesOpen ? "-" : "+")}  Shape: <b>{ShipPieces.ShapeName(brushShape)}</b>  <color=#9FB4C8>({ShipPieces.ShapeVolume(brushShape) * 100f:0}% of a cube)</color>",
            () => { shapesOpen = !shapesOpen; BuildPalette(); }, 22);
        var ht = head.GetComponentInChildren<TMP_Text>();
        ht.alignment = TextAlignmentOptions.Left; ht.margin = new Vector4(8, 0, 4, 0); ht.fontSize = UITheme.SmallSize;
        head.GetComponent<Image>().color = UITheme.HeaderBg;
        UIFactory.Tooltip(head.gameObject, "The shape new plates of this block are cut to. Hover an icon for what it is for. [ / ] step through them.");
        if (!shapesOpen) return;
        const int PerRow = 7;
        for (int g = 0; g < ShipShapes.Palette.Length; g++)
        {
            var label = UIFactory.Text(paletteHolder, $"<color=#9FB4C8>{ShipShapes.GroupName((ShapeGroup)g)}</color>", UITheme.SmallSize - 2, UITheme.SubText, TextAlignmentOptions.Left);
            UIFactory.AddLayout(label.gameObject, 12f);
            var shapes = ShipShapes.Palette[g];
            for (int i0 = 0; i0 < shapes.Length; i0 += PerRow)
            {
                var row = UIFactory.NewUI(paletteHolder, "ShapeRow");
                var h = row.AddComponent<HorizontalLayoutGroup>();
                h.spacing = 2; h.childControlWidth = true; h.childControlHeight = true; h.childForceExpandWidth = false; h.childForceExpandHeight = true;
                h.childAlignment = TextAnchor.MiddleLeft;
                UIFactory.AddLayout(row, 26f);
                for (int i = i0; i < shapes.Length && i < i0 + PerRow; i++) ShapeButton(row.transform, shapes[i]);
            }
        }
        var tools = UIFactory.NewUI(paletteHolder, "ShapeTools");
        var th = tools.AddComponent<HorizontalLayoutGroup>();
        th.spacing = 2; th.childControlWidth = true; th.childControlHeight = true; th.childForceExpandWidth = true; th.childForceExpandHeight = true;
        UIFactory.AddLayout(tools, 22f);
        var ao = UIFactory.Button(tools.transform, autoOrient ? "Auto-orient: ON" : "Auto-orient: off", () => SetAutoOrient(!autoOrient), 22);
        ao.GetComponent<Image>().color = autoOrient ? UITheme.ButtonActive : UITheme.ButtonBg;
        SmallText(ao);
        UIFactory.Tooltip(ao.gameObject, "Auto-orient (K): a new shaped plate turns itself to fit — full faces against its neighbours and flush with " +
            "shaped ones, its sloped face toward open space and toward the side of the cell your pointer leans to. The see-through " +
            "preview shows the result before you click. R / Shift+R / Alt+R override it for the cell under the pointer.");
        var bv = UIFactory.Button(tools.transform, "Bevel edges", BevelEdges, 22);
        SmallText(bv);
        byte edge = ShipShapes.IsEdgeShape(brushShape) ? brushShape : ShipPieces.ShapeSlope;
        UIFactory.Tooltip(bv.gameObject, $"Bevel the whole hull: every exposed armour / frame cube on an outer edge becomes a {ShipPieces.ShapeName(edge)}, " +
            $"every outer corner a {ShipPieces.ShapeName(ShipShapes.CornerFor(edge))}, turned to meet flush. Uses the selected shape when it is " +
            "Slope, Bevel or Curved slope (else Slope). Cubes on thin walls are left alone. One undo step (Ctrl+Z).");
        var keys = UIFactory.Text(paletteHolder, "<color=#9FB4C8>R yaw · Shift+R pitch · Alt+R roll · [ ] shape · K auto-orient</color>", UITheme.SmallSize - 2, UITheme.SubText, TextAlignmentOptions.Left);
        UIFactory.AddLayout(keys.gameObject, 13f);
    }

    static void SmallText(UnityEngine.UI.Button b)
    {
        var t = b.GetComponentInChildren<TMP_Text>();
        t.enableAutoSizing = true; t.fontSizeMin = 7; t.fontSizeMax = UITheme.SmallSize;
    }

    void ShapeButton(Transform row, byte sh)
    {
        byte s = sh;
        var b = UIFactory.Button(row, "", () => PickShape(s), 26);
        Width(b.gameObject, 26f);
        bool sel = brushShape == s;
        var img = b.GetComponent<Image>();
        img.color = sel ? UITheme.ButtonActive : UITheme.ButtonBg;
        if (sel)
        {
            var o = img.gameObject.AddComponent<Outline>();
            o.effectColor = new Color(1f, 1f, 1f, 0.9f); o.effectDistance = new Vector2(1, -1);
        }
        var icon = UIFactory.NewUI(b.transform, "Icon").AddComponent<RawImage>();
        icon.texture = ShapeIcon(s);
        icon.raycastTarget = false;
        UIFactory.Stretch(icon.rectTransform, 1f, 1f, 1f, 1f);
        UIFactory.Tooltip(b.gameObject, ShapeTip(s));
    }

    static string ShapeTip(byte s)
    {
        var info = ShipShapes.Info(s);
        if (info == null) return ShipPieces.ShapeName(s);
        float vol = info.volume, arm = ShipShapes.ArmourFactor(s);
        string bonus = info.slopeBonus > 0f ? $" (angled faces +{info.slopeBonus * 100f:0}%)" : "";
        string keysLine = s == 0 ? "" : "\n<color=#9FB4C8>R yaw · Shift+R pitch · Alt+R roll · auto-orient (K) turns it to fit</color>";
        return $"<b>{info.name}</b> — {info.blurb}\n{vol * 100f:0}% of a cube: mass, metal and hull ×{vol:0.##} · armour ×{arm:0.##}{bonus}{keysLine}";
    }

    // ---- icons (ray-marched from ShipShapes.Contains, cached) -----------------------------------------
    const int IconPx = 32;

    static Texture2D ShapeIcon(byte s)
    {
        if (shapeIcons.TryGetValue(s, out var t) && t != null) return t;
        t = new Texture2D(IconPx, IconPx, TextureFormat.RGBA32, false)
        { name = "ShapeIcon" + s, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };
        t.SetPixels32(RenderShapeIcon(s));
        t.Apply(false);
        shapeIcons[s] = t;
        return t;
    }

    /// A three-quarter view from front, starboard and above (local frame: +x starboard, +y up, +z forward), one
    /// ray per pixel through the unit cube: the shape lit by a top-left light, the rest of its cell a faint ghost
    /// (so its share of the cube reads at a glance).
    static Color32[] RenderShapeIcon(byte s)
    {
        var px = new Color32[IconPx * IconPx];
        Vector3 f = -new Vector3(0.78f, 0.62f, 1f).normalized;
        Vector3 r = Vector3.Cross(Vector3.up, f).normalized;
        Vector3 u = Vector3.Cross(f, r).normalized;
        Vector3 light = new Vector3(-0.35f, 0.85f, 0.4f).normalized;
        Color body = new Color(0.62f, 0.74f, 0.86f), ghost = new Color(0.55f, 0.65f, 0.8f, 0.16f);
        const float span = 1.85f;
        for (int j = 0; j < IconPx; j++)
            for (int i = 0; i < IconPx; i++)
            {
                Vector3 o = -f * 2f + r * ((i + 0.5f) / IconPx - 0.5f) * span + u * ((j + 0.5f) / IconPx - 0.5f) * span;
                Color c = new Color(0f, 0f, 0f, 0f);
                if (RayBox(o, f, out float t0, out float t1))
                {
                    c = ghost;
                    const int Steps = 40;
                    float dt = (t1 - t0) / Steps, prev = t0;
                    for (int k = 0; k <= Steps; k++)
                    {
                        float t = t0 + dt * k;
                        if (!ShipShapes.Contains(s, o + f * t)) { prev = t; continue; }
                        float lo = prev, hi = t;
                        for (int b = 0; b < 6; b++) { float mid = (lo + hi) * 0.5f; if (ShipShapes.Contains(s, o + f * mid)) hi = mid; else lo = mid; }
                        Vector3 n = ShipShapes.NormalAt(s, o + f * hi);
                        float lam = 0.38f + 0.62f * Mathf.Max(0f, Vector3.Dot(n, light)) + 0.08f * Mathf.Max(0f, n.z);
                        c = new Color(body.r * lam, body.g * lam, body.b * lam, 1f);
                        break;
                    }
                }
                px[j * IconPx + i] = c;
            }
        return px;
    }

    /// Ray o + t·d against the unit cube (slab test).
    static bool RayBox(Vector3 o, Vector3 d, out float t0, out float t1)
    {
        t0 = 0f; t1 = 10f;
        for (int a = 0; a < 3; a++)
        {
            float oa = o[a], da = d[a];
            if (Mathf.Abs(da) < 1e-6f) { if (oa < -0.5f || oa > 0.5f) return false; continue; }
            float ta = (-0.5f - oa) / da, tb = (0.5f - oa) / da;
            if (ta > tb) { float x = ta; ta = tb; tb = x; }
            t0 = Mathf.Max(t0, ta); t1 = Mathf.Min(t1, tb);
            if (t0 > t1) return false;
        }
        return true;
    }

    // ---- bevel edges ---------------------------------------------------------------------------------
    void BevelEdges()
    {
        if (working == null) return;
        byte edge = ShipShapes.IsEdgeShape(brushShape) ? brushShape : ShipPieces.ShapeSlope;
        var plan = ShipShapes.BevelPlan(working, edge);
        if (plan.Count == 0) { SetStatus("Nothing to bevel: no armour or frame cube sits on an outer edge or corner.", false); return; }
        PushUndo();
        int corners = 0;
        foreach (var ch in plan)
        {
            ch.part.shape = ch.shape;
            ch.part.rot = ch.rot;
            if (ch.shape != edge) corners++;
        }
        working.Normalize();
        RefreshEdit();
        SetStatus($"Bevelled {plan.Count - corners} edge cubes into {ShipPieces.ShapeName(edge)}s and {corners} corners into {ShipPieces.ShapeName(ShipShapes.CornerFor(edge))}s. Ctrl+Z undoes it.", true);
    }
}
