using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.Rendering;

// ============================================================================================
// SHIP MODEL GENERATOR — design-driven ship models (docs/ship-building-v2.md §7, phases M1–M3)
//
// A designed ship (Unit.FromDesign) is drawn from its OWN layout, in its civilization's style:
//
//   stage 0  ShipBlueprint.From      design → plain arrays (main thread: reads ShipDesign/ShipComponents)
//   stage 1  ShipSilhouette          supersampled occupancy field, civ smoothing/jag/wobble
//   stage 2  ShipHullMesher          marching-squares deck + keel + walls over the height field
//   stage 3  ShipModuleKit           system-merged modules, conduits, island struts (+ hardpoints)
//   stage 4  (in the blueprint)      mirror symmetry: mirrored designs get mirrored decoration
//   stage 5  ShipModuleKit.Decorate  civ decoration on bare hull, rim and keel only
//   stage 6  BuildData               LODs against the triangle budget, pivot at the visual centre
//   stage 7  ToMesh / materials      main thread: Mesh upload (UInt32 past 65k verts), 4 material slots
//
// Stages 1–6 are pure C# over arrays (BuildData), so the designer's View 3D runs them on a worker
// thread and M4 can move the map's builds there too. ShipModelCache keeps the finished meshes per
// (layout, civ, rules version), shared by every ship flying that layout, destroyed when evicted.
//
// SETTINGS: "Designed ship looks: Generated / Class art" (PlayerPrefs Graphics.DesignedShipLooks,
// default Generated). Class art = the civ's class mesh, exactly as before. Any failure (an empty
// design, an exception) also falls back to the class art for that ship.
//
// MATERIAL SLOTS (submesh order): 0 hull (civ hull colour × a code-drawn panel texture, owner tint),
// 1 accent (livery primary on the player's ships, else the civ accent leaned toward the owner), 2 glow
// (each block's ShipBlockStyle glow leaned toward the civ glow, emissive), 3 marks (each block's
// ShipBlockStyle accent — the 2D grid's colours — not glowing). See HullMaterials.PrepareGenerated.
// ============================================================================================

/// The colours the generated models share with the 2D designer grid. Every component's style
/// (Data/ShipBlockStyle: its hue, working-part accent and glow) gets a palette index = style.index + 1;
/// the MARK slot draws the style's accent, the glow slot its emissive leaned 25% toward the civ's own
/// glow. 0 = the civ itself (engine glow, windows; the civ accent on the MARK slot), 1 = the FTL drive's
/// warp blue. The palette textures are ShipBlockPalette.Width texels wide and are extended on the main
/// thread whenever a new style appears (ShipModelGen.BaseMaterials).
public static class ShipBlockPalette
{
    public const int Race = 0, Warp = 1, Width = 256;
    public static readonly Color WarpBlue = new Color(0.45f, 0.72f, 1f);

    /// Palette index of a block style (any thread: ShipBlockStyle locks).
    public static int Of(ShipBlockStyle st)
    {
        if (st == null || st.index <= 0) return Race;
        int i = st.index + 1;
        return i < Width ? i : Race;
    }

    /// The colour at palette index i for a civ: the MARK (painted) or the glow version.
    public static Color At(int i, CivShipStyle civ, bool glow)
    {
        if (i == Race) return glow ? civ.emissive : civ.accent;
        if (i == Warp) return glow ? WarpBlue : Color.Lerp(WarpBlue, Color.white, 0.3f);
        var st = ShipBlockStyle.ByIndex(i - 1);
        if (st == null) return glow ? civ.emissive : civ.accent;
        return glow ? Color.Lerp((Color)st.emissive, civ.emissive, 0.25f) : (Color)st.accent;
    }
}

/// One LOD's finished arrays (pure; uploaded by ShipModelGen.ToMesh).
public sealed class GenMeshData
{
    public Vector3[] v, n;
    public Vector2[] uv;
    public int[][] tris;
    public int TriCount;
}

/// Everything BuildData makes for one (layout, civ).
public sealed class ShipGenResult
{
    public GenMeshData hi, mid, lo;
    /// The hi hull WITHOUT the moving parts, and the parts themselves (ShipParts.cs). `hi` stays the
    /// fully merged hull for anything that wants one mesh (designer View 3D). Empty parts = use `hi`.
    public GenMeshData hiBody;
    public List<GenPartOut> parts;
    public ShipGenOut hardpoints;
    public int tiles;
    public string hull;
}

public static class ShipModelGen
{
    /// Bump when the generator's output changes, so cached models are rebuilt.
    public const string RulesVersion = "3";
    const string PrefKey = "Graphics.DesignedShipLooks";
    /// Set once the old preference has been reset to on (2026-12-10): a "class art" choice saved while the
    /// generator was new (testing the fallback) must not keep every built ship on class art for good.
    const string PrefMigratedKey = "Graphics.DesignedShipLooks.v2";

    static int generatedPref = -1;

    /// Designed ships drawn from their own layout (true, the default) or as their class's art.
    public static bool Generated
    {
        get
        {
            if (generatedPref < 0)
            {
                if (PlayerPrefs.GetInt(PrefMigratedKey, 0) == 0)
                {
                    PlayerPrefs.SetInt(PrefKey, 1);
                    PlayerPrefs.SetInt(PrefMigratedKey, 1);
                    PlayerPrefs.Save();
                }
                generatedPref = PlayerPrefs.GetInt(PrefKey, 1) != 0 ? 1 : 0;
            }
            return generatedPref == 1;
        }
    }

    public static void SetGenerated(bool on)
    {
        if (Generated == on) return;
        generatedPref = on ? 1 : 0;
        PlayerPrefs.SetInt(PrefKey, generatedPref);
        PlayerPrefs.Save();
        var r = UnitModelRenderer.Instance;
        if (r != null) r.RebuildAll();
    }

    // ---- budgets (§7.4) ----------------------------------------------------------------------
    public static void Budget(string hull, out int hi, out int mid, out int lo)
    {
        string h = hull ?? "";
        switch (h)
        {
            case "Fighter": case "Bomber": hi = 1500; mid = 600; lo = 150; return;
            case "Scout": hi = 2000; mid = 800; lo = 200; return;
            case "Corvette": hi = 3000; mid = 1200; lo = 250; return;
            case "MissileBoat": case "Gunship": case "Science": case "Construction": case "Cargo": hi = 5000; mid = 2000; lo = 400; return;
            case "Destroyer": hi = 8000; mid = 3000; lo = 600; return;
            case "Cruiser": hi = 12000; mid = 4500; lo = 900; return;
            case "Battleship": hi = 16000; mid = 6000; lo = 1200; return;
            case "Dreadnought": hi = 20000; mid = 8000; lo = 1600; return;
            case "Titan": hi = 24000; mid = 9000; lo = 2200; return;
        }
        if (h.Contains("Fighter") || h.Contains("Bomber")) { hi = 1500; mid = 600; lo = 150; return; }
        hi = 8000; mid = 3000; lo = 600;
    }

    // ---- stages 1–6 (pure) ----------------------------------------------------------------------
    /// Runs on any thread. Null for an empty blueprint.
    public static ShipGenResult BuildData(ShipBlueprint bp, CivShipStyle st)
    {
        if (bp == null || st == null || bp.tiles <= 0) return null;
        Budget(bp.hull, out int bh, out int bm, out int bl);

        var F2 = ShipSilhouette.Build(bp, st, 2);
        var hull = new GenMesh();
        ShipHullMesher.MeshHull(bp, F2, st, hull);

        GenMesh hi = null, hiBody = null;
        ShipGenOut outHp = null;
        for (int detail = 0; detail < 4; detail++)
        {
            var m = new GenMesh();
            m.Append(hull);
            // wantParts: turret heads/barrels, dishes and hangar doors go into meshes of their own
            // (ShipParts.cs); `merged` puts them back for the one-mesh hi and the budget check.
            var o = new ShipGenOut { wantParts = true };
            var th = new float[bp.systems.Count];
            ShipModuleKit.EmitModules(bp, F2, st, m, o, 0, detail, th);
            ShipModuleKit.PowerLinks(bp, F2, m, th, 0);
            ShipModuleKit.Struts(bp, F2, m, 0);
            if (detail == 0) ShipModuleKit.Decorate(bp, F2, st, m);
            var merged = m;
            if (o.parts.Count > 0)
            {
                merged = new GenMesh();
                merged.Append(m);
                for (int pi = 0; pi < o.parts.Count; pi++) merged.Append(o.parts[pi].mesh);
            }
            hi = merged; hiBody = m; outHp = o;
            if (merged.TriCount <= bh) break;
        }

        var F1 = ShipSilhouette.Build(bp, st, 1);
        GenMesh mid = null;
        for (int attempt = 0; attempt < 3; attempt++)   // fine hull + simple modules, coarse hull + simple, coarse + plainest
        {
            var mm = new GenMesh();
            bool coarse = attempt > 0 || hull.TriCount > bm * 0.5f;
            var Fm = coarse ? F1 : F2;
            if (coarse) ShipHullMesher.MeshHull(bp, F1, st, mm);
            else mm.Append(hull);
            ShipModuleKit.EmitModules(bp, Fm, st, mm, new ShipGenOut(), attempt == 2 ? 2 : 1, 3, new float[bp.systems.Count]);
            ShipModuleKit.Struts(bp, Fm, mm, 1);
            mid = mm;
            if (mm.TriCount <= bm) break;
        }

        var lo = new GenMesh();
        ShipHullMesher.MeshHull(bp, F1, st, lo, st.rim + 0.25f);
        for (int i = 0; i < outHp.nozzleP.Count; i++)
            GenPrim.Disc(lo, new Xf(outHp.nozzleP[i], new Vector3(0f, 180f, 0f)), outHp.nozzleR[i], 0f, 4, GenMesh.Paint(GenMesh.Emis, GenMesh.Race), 1f);

        // ---- pivot at the visual centre (bounds of the hi mesh) ----
        Vector3 mn = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue), mx = -mn;
        foreach (var p in hi.v) { mn = Vector3.Min(mn, p); mx = Vector3.Max(mx, p); }
        Vector3 centre = hi.v.Count > 0 ? (mn + mx) * 0.5f : Vector3.zero;
        for (int i = 0; i < outHp.nozzleP.Count; i++) outHp.nozzleP[i] -= centre;
        for (int i = 0; i < outHp.gunP.Count; i++) outHp.gunP[i] -= centre;
        for (int i = 0; i < outHp.reactorP.Count; i++) outHp.reactorP[i] -= centre;
        for (int i = 0; i < outHp.shieldP.Count; i++) outHp.shieldP[i] -= centre;
        for (int i = 0; i < outHp.hangarP.Count; i++) outHp.hangarP[i] -= centre;
        // Parts: packed about their own pivot (ship space), then the pivot itself re-centred.
        var partList = new List<GenPartOut>(outHp.parts);
        foreach (var gp in partList)
        {
            gp.data = Pack(gp.mesh, gp.pivot);
            gp.pivot -= centre;
            gp.mesh = null;
        }

        return new ShipGenResult
        {
            hi = Pack(hi, centre), mid = Pack(mid, centre), lo = Pack(lo, centre),
            hiBody = partList.Count > 0 ? Pack(hiBody, centre) : null, parts = partList,
            hardpoints = outHp, tiles = bp.tiles, hull = bp.hull,
        };
    }

    /// Recentre, resolve uvs (box projection at 0.25 per tile; palette verts → their palette texel).
    static GenMeshData Pack(GenMesh m, Vector3 centre)
    {
        int n = m.v.Count;
        var d = new GenMeshData { v = new Vector3[n], n = new Vector3[n], uv = new Vector2[n], tris = new int[4][] };
        for (int i = 0; i < n; i++)
        {
            Vector3 p = m.v[i] - centre, nr = m.n[i];
            d.v[i] = p; d.n[i] = nr;
            Vector2 u = m.uv[i];
            if (u.x < 0f) d.uv[i] = new Vector2((u.y + 0.5f) / ShipBlockPalette.Width, 0.5f);
            else
            {
                float ax = Mathf.Abs(nr.x), ay = Mathf.Abs(nr.y), az = Mathf.Abs(nr.z);
                if (ay >= ax && ay >= az) d.uv[i] = new Vector2(p.x, p.z) * 0.25f;
                else if (ax >= az) d.uv[i] = new Vector2(p.z, p.y) * 0.25f;
                else d.uv[i] = new Vector2(p.x, p.y) * 0.25f;
            }
        }
        for (int k = 0; k < 4; k++) d.tris[k] = m.tris[k].ToArray();
        d.TriCount = m.TriCount;
        return d;
    }

    // ---- stage 7 (main thread) ----------------------------------------------------------------
    public static Mesh ToMesh(GenMeshData d, string name)
    {
        if (d == null) return null;
        var mesh = new Mesh { name = name };
        mesh.indexFormat = d.v.Length > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
        mesh.SetVertices(d.v);
        mesh.SetNormals(d.n);
        mesh.SetUVs(0, d.uv);
        mesh.subMeshCount = 4;
        for (int k = 0; k < 4; k++) mesh.SetTriangles(d.tris[k], k, false);
        mesh.RecalculateBounds();
        return mesh;
    }

    /// Stage 0 + 1–6 on the calling (main) thread, for a design. Null for an empty design.
    public static ShipGenResult BuildFor(ShipDesign d, int civ, string layoutKey)
    {
        var bp = ShipBlueprint.From(d, civ, layoutKey);
        if (bp == null || bp.tiles <= 0) return null;
        return BuildData(bp, CivShipStyle.For(civ));
    }

    // ---- materials ------------------------------------------------------------------------------
    static Material[][] civMats;
    static Texture2D[] panelTex, markTex, glowTex;

    static Shader LitShader()
    {
        var s = Shader.Find("Universal Render Pipeline/Lit");
        if (s == null) s = Shader.Find("Universal Render Pipeline/Simple Lit");
        if (s == null) s = Shader.Find("Standard");
        if (s == null) s = SpaceMaterials.UnlitShader();
        return s;
    }

    /// The four shared base materials of a civ (hull, accent, glow, marks). Never destroyed: five civs ×
    /// four materials, made once. HullMaterials.PrepareGenerated makes the tinted / liveried copies.
    public static Material[] BaseMaterials(int civ)
    {
        civ = Mathf.Clamp(civ, 0, 4);
        if (civMats == null) { civMats = new Material[5][]; panelTex = new Texture2D[5]; markTex = new Texture2D[5]; glowTex = new Texture2D[5]; }
        var have = civMats[civ];
        if (have != null && have[0] != null && have[1] != null && have[2] != null && have[3] != null)
        {
            RefreshPalettes();
            return have;
        }

        var st = CivShipStyle.For(civ);
        var sh = LitShader();
        if (panelTex[civ] == null) panelTex[civ] = PanelTexture(st.panel, st.name);
        if (markTex[civ] == null) markTex[civ] = PaletteTexture(st, false);
        if (glowTex[civ] == null) glowTex[civ] = PaletteTexture(st, true);

        var hullM = Make(sh, "GenHull_" + st.name, st.hull, panelTex[civ], st.smoothness, st.metallic);
        var accM = Make(sh, "GenAccent_" + st.name, st.accent, null, Mathf.Min(1f, st.smoothness + 0.1f), st.metallic);
        var glowM = Make(sh, "GenGlow_" + st.name, Color.white, glowTex[civ], 0.6f, 0f);
        int eid = HullMaterials.EmissiveId(glowM);
        if (eid >= 0)
        {
            glowM.SetColor(eid, Color.white * 1.8f);
            if (glowM.HasProperty("_EmissionMap")) glowM.SetTexture("_EmissionMap", glowTex[civ]);
            glowM.EnableKeyword("_EMISSION");
            glowM.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
        }
        var markM = Make(sh, "GenMarks_" + st.name, Color.white, markTex[civ], 0.5f, 0.1f);
        civMats[civ] = new[] { hullM, accM, glowM, markM };
        paletteStyles = -1;
        RefreshPalettes();
        return civMats[civ];
    }

    static int paletteStyles = -1;

    /// Repaint the palette textures when block styles have been added since they were drawn.
    static void RefreshPalettes()
    {
        int count = 0;
        while (count < ShipBlockPalette.Width - 2 && ShipBlockStyle.ByIndex(count + 1) != null) count++;
        if (count == paletteStyles) return;
        paletteStyles = count;
        for (int civ = 0; civ < 5; civ++)
        {
            if (markTex[civ] != null) FillPalette(markTex[civ], CivShipStyle.For(civ), false);
            if (glowTex[civ] != null) FillPalette(glowTex[civ], CivShipStyle.For(civ), true);
        }
    }

    static void FillPalette(Texture2D t, CivShipStyle st, bool glow)
    {
        var px = new Color[ShipBlockPalette.Width];
        for (int i = 0; i < px.Length; i++) px[i] = ShipBlockPalette.At(i, st, glow);
        t.SetPixels(px);
        t.Apply(false, false);
    }

    static Material Make(Shader sh, string name, Color c, Texture tex, float smooth, float metal)
    {
        var m = new Material(sh) { name = name, hideFlags = HideFlags.DontSave };
        int cid = HullMaterials.BaseColorId(m);
        if (cid >= 0) m.SetColor(cid, c);
        int tid = HullMaterials.BaseMapId(m);
        if (tid >= 0 && tex != null) m.SetTexture(tid, tex);
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smooth);
        if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", smooth);
        if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metal);
        return m;
    }

    static Texture2D PaletteTexture(CivShipStyle st, bool glow)
    {
        var t = new Texture2D(ShipBlockPalette.Width, 1, TextureFormat.RGBA32, false)
        { name = (glow ? "GenGlowPal_" : "GenMarkPal_") + st.name, filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };
        FillPalette(t, st, glow);
        return t;
    }

    /// A 256² panel pattern per civ (values 0.72–1, multiplied into the hull colour): 0 Terran plating,
    /// 1 Aquarii scales, 2 Pyrothian cracked slag, 3 Cryithn diamond facets, 4 Sylvan grain.
    static Texture2D PanelTexture(int pattern, string civName) => PanelTexture(pattern, civName, 0);

    /// The panel pattern, optionally BURNT (level 1..3: ShipCombatFx's scorch, via a MaterialPropertyBlock
    /// texture swap — no new materials). Burns are low-frequency tileable noise patches darkened toward
    /// soot with a charred rim; scratches are thin bright gouges. Same 256² layout and tiling as level 0.
    static Texture2D PanelTexture(int pattern, string civName, int burn)
    {
        const int N = 256;
        var t = new Texture2D(N, N, TextureFormat.RGBA32, true)
        { name = (burn > 0 ? "GenPanelBurnt" + burn + "_" : "GenPanel_") + civName, wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear, anisoLevel = 4, hideFlags = HideFlags.DontSave };
        var px = new Color32[N * N];
        float thr = burn >= 3 ? 0.30f : burn == 2 ? 0.42f : 0.55f;
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float u = x / (float)N, v = y / (float)N;
                float val = PanelValue(pattern, u, v);
                if (burn > 0)
                {
                    float n = TileNoise(u, v) * 0.5f + 0.5f;
                    float k = Mathf.Clamp01((n - thr) / 0.14f);
                    float rim = Mathf.Clamp01(1f - Mathf.Abs(n - thr - 0.02f) / 0.03f);
                    val *= 1f - 0.8f * k * k * (3f - 2f * k);
                    val *= 1f - 0.25f * rim;
                    // Scratches: a few thin diagonal gouges, gated by a second noise.
                    float g = Mathf.Abs(Mathf.Sin((u * 5f + v * 13f) * Mathf.PI * 2f));
                    float gate = ShipGenHash.ValueNoise(0x3Bu, u * 6f, v * 6f);
                    if (g < 0.018f * burn && gate > 0.35f) val = Mathf.Min(1f, val * 1.25f + 0.08f);
                }
                byte b = (byte)Mathf.Clamp(Mathf.RoundToInt(val * 255f), 0, 255);
                px[y * N + x] = new Color32(b, b, b, 255);
            }
        t.SetPixels32(px);
        t.Apply(true, true);
        return t;
    }

    /// Tileable value noise over the unit square (blends four shifted copies), fractal (2 octaves).
    static float TileNoise(float u, float v)
    {
        float Oct(float freq, uint sdv, float uu, float vv) => ShipGenHash.ValueNoise(sdv, uu * freq, vv * freq);
        float s = 0f;
        for (int o = 0; o < 2; o++)
        {
            float f = o == 0 ? 3f : 7f;
            uint sd = o == 0 ? 0x5Cu : 0x6Du;
            float a00 = Oct(f, sd, u, v), a10 = Oct(f, sd, u - 1f, v), a01 = Oct(f, sd, u, v - 1f), a11 = Oct(f, sd, u - 1f, v - 1f);
            float top = Mathf.Lerp(a00, a10, u), bot = Mathf.Lerp(a01, a11, u);
            s += Mathf.Lerp(top, bot, v) * (o == 0 ? 0.7f : 0.3f);
        }
        return s;
    }

    static Texture2D[,] burntPanels;

    /// The civ's panel texture burnt to `level` (1..3), made once on first use. Null for level 0.
    public static Texture2D ScorchedPanel(int civ, int level)
    {
        if (level <= 0) return null;
        civ = Mathf.Clamp(civ, 0, 4); level = Mathf.Clamp(level, 1, 3);
        if (burntPanels == null) burntPanels = new Texture2D[5, 4];
        var have = burntPanels[civ, level];
        if (have != null) return have;
        var st = CivShipStyle.For(civ);
        var made = PanelTexture(st.panel, st.name, level);
        burntPanels[civ, level] = made;
        return made;
    }

    /// One texel of the civ panel pattern (0.72–1): 0 Terran plating, 1 Aquarii scales, 2 Pyrothian
    /// cracked slag, 3 Cryithn diamond facets, 4 Sylvan grain.
    static float PanelValue(int pattern, float u, float v)
    {
        float n1 = ShipGenHash.ValueNoise(0x51u, u * 16f, v * 16f) * 0.5f + 0.5f;
        float val;
        switch (pattern)
        {
            case 1:
            {
                float cu = u * 8f, cv = v * 8f + ((int)(u * 8f) % 2) * 0.5f;
                float fu = cu - Mathf.Floor(cu) - 0.5f, fv = cv - Mathf.Floor(cv) - 0.5f;
                float r = Mathf.Sqrt(fu * fu + fv * fv);
                val = 0.84f + 0.14f * Mathf.Clamp01(1f - r * 1.6f) + n1 * 0.04f;
                break;
            }
            case 2:
            {
                float c1 = Mathf.Abs(ShipGenHash.ValueNoise(0x77u, u * 10f, v * 10f));
                val = c1 < 0.05f ? 0.72f : 0.88f + n1 * 0.1f;
                break;
            }
            case 3:
            {
                float a1 = (u + v) * 8f, a2 = (u - v) * 8f;
                float d1 = Mathf.Abs(a1 - Mathf.Round(a1)), d2 = Mathf.Abs(a2 - Mathf.Round(a2));
                val = Mathf.Min(d1, d2) < 0.03f ? 0.8f : 0.94f + n1 * 0.05f;
                break;
            }
            case 4:
            {
                float g = Mathf.Sin((v * 40f + ShipGenHash.ValueNoise(0x99u, u * 4f, v * 2f) * 3f) * Mathf.PI);
                val = 0.86f + g * 0.06f + n1 * 0.05f;
                break;
            }
            default:
            {
                float pu = u * 4f, pv = v * 8f + ((int)(u * 4f) % 2) * 0.5f;
                float eu = Mathf.Abs(pu - Mathf.Round(pu)), ev = Mathf.Abs(pv - Mathf.Round(pv));
                val = Mathf.Min(eu, ev * 0.5f) < 0.012f ? 0.74f : 0.9f + n1 * 0.08f;
                break;
            }
        }
        return val;
    }

    // ---- placement --------------------------------------------------------------------------------
    /// The UnitModelLibrary entry a generated hull flies with: the class's motion, a size scaled by how
    /// many tiles the design fills against its hull's interior, identity rotation (generated bow is +Z).
    public static UnitModelLibrary.Entry EntryFrom(UnitModelLibrary.Entry classEntry, string hullId, int tiles, string key)
    {
        var hb = DesignBalance.Hull(hullId);
        float refTiles = hb != null ? Mathf.Max(1, DesignBalance.InteriorOf(hb)) : 40f;
        float scale = Mathf.Clamp(Mathf.Sqrt(Mathf.Max(1, tiles) / refTiles), 0.85f, 1.2f);
        float baseSize = classEntry != null ? classEntry.size : 0.05f + 0.012f * (hb != null ? hb.size : 4);
        return new UnitModelLibrary.Entry
        {
            path = key,
            size = baseSize * scale,
            motion = classEntry != null ? classEntry.motion : UnitModelLibrary.Motion.Freeflying,
            spin = classEntry != null ? classEntry.spin : 0f,
            modelRotation = Quaternion.identity,
            oriented = true,
        };
    }

    /// Gun mount index (Weaponry's loadout order: design gun entries, then point defence) → the design
    /// system group that mount fires from, or −1. The same matching as FiringArcs.ForMounts, so a
    /// mount's muzzle flashes come from its own battery. Null when the ship can't be accounted for.
    public static int[] MountGroups(Unit u)
    {
        if (u == null || !u.FromDesign || string.IsNullOrEmpty(u.designWeapons)) return null;
        var st = u.BuiltStats;
        if (st == null || st.weapons == null) return null;
        var groups = new List<int>();
        var used = new HashSet<WeaponClusterStats>();
        foreach (var entry in u.designWeapons.Split(';'))
        {
            int colon = entry.IndexOf(':');
            if (colon <= 0) continue;
            string id = entry.Substring(0, colon);
            if (id == "pd") continue;
            if (!float.TryParse(entry.Substring(colon + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out float val) || val <= 0f) continue;
            WeaponClusterStats match = null;
            foreach (var w in st.weapons)
                if (w.id == id && w.exposed && !used.Contains(w)) { match = w; break; }
            if (match != null) used.Add(match);
            groups.Add(match != null ? match.group : -1);
        }
        return groups.ToArray();
    }
}
