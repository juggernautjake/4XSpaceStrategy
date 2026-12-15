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
//   stage 1  ShipHullLevels          exact per-cell deck / keel heights, steps, bevel widths (v3)
//            ShipSilhouette          → ShipField: TopAt / BotAt / DistAt for the module kit
//   stage 2  ShipHullMesher          hard-surface hull: flat decks, bevel bands, creased corners,
//                                    walls, plan-cut corners; + windows and running lights (hi)
//            ShipHullShell           the same levels for Smooth / Organic / Faceted: smoothed outlines
//                                    (fillets, 45° cuts, Organic wobble), coved steps, rounded edges
//   stage 3  ShipModuleKit           system-merged modules, conduits, island struts (+ hardpoints)
//   stage 4  (in the blueprint)      mirror symmetry: mirrored designs get mirrored decoration
//   stage 5  ShipModuleKit.Decorate  civ decoration (+ ShipGreebleKit) on bare hull, rim and keel only
//   stage 6  BuildData               LODs against the triangle budget, pivot at the visual centre
//   stage 7  ToMesh / materials      main thread: Mesh upload (UInt32 past 65k verts), 5 material slots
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
// ShipBlockStyle accent — the 2D grid's colours — not glowing), 4 dark (gunmetal: engine bells,
// greeble machinery; v3). See HullMaterials.PrepareGenerated (it retints slots 0 and 1 only).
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
    /// Running lights (v3 hull detail): the last three texels, never a block style.
    public const int NavRed = 253, NavGreen = 254, NavWhite = 255;
    public static readonly Color WarpBlue = new Color(0.45f, 0.72f, 1f);
    static readonly Color NavRedC = new Color(1f, 0.12f, 0.08f), NavGreenC = new Color(0.1f, 1f, 0.25f), NavWhiteC = new Color(1f, 1f, 0.95f);

    /// Palette index of a block style (any thread: ShipBlockStyle locks).
    public static int Of(ShipBlockStyle st)
    {
        if (st == null || st.index <= 0) return Race;
        int i = st.index + 1;
        return i < NavRed ? i : Race;
    }

    /// The colour at palette index i for a civ: the MARK (painted) or the glow version.
    public static Color At(int i, CivShipStyle civ, bool glow)
    {
        if (i == Race) return glow ? civ.emissive : civ.accent;
        if (i == Warp) return glow ? WarpBlue : Color.Lerp(WarpBlue, Color.white, 0.3f);
        if (i == NavRed) return glow ? NavRedC : NavRedC * 0.8f;
        if (i == NavGreen) return glow ? NavGreenC : NavGreenC * 0.8f;
        if (i == NavWhite) return glow ? NavWhiteC : NavWhiteC * 0.9f;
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
    public const string RulesVersion = "4";
    const string PrefKey = "Graphics.DesignedShipLooks";
    /// Set once the old preference has been reset to on: a "class art" choice saved while the generator
    /// was new (testing the fallback) must not keep every built ship on class art for good. Bumped to
    /// .v3 with the v3 hard-surface hull (2026-12-10), so everyone sees the new ships once.
    const string PrefMigratedKey = "Graphics.DesignedShipLooks.v3";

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
        // 2026-12-14 designer pieces: lattice designs are drawn piece by piece in 3D (ShipPieceModel).
        if (bp.usePieces) return ShipPieceModel.Build(bp, st);
        Budget(bp.hull, out int bh, out int bm, out int bl);

        // Hull detail levels (ShipHullLevels): 0 full bevels, 1 one segment, 2 stepped blocks, 3 flat slab.
        var fields = new ShipField[4];
        var hulls = new GenMesh[4];
        ShipField Fd(int dl) => fields[dl] ?? (fields[dl] = ShipSilhouette.Build(bp, st, dl));
        GenMesh HullOf(int dl)
        {
            if (hulls[dl] != null) return hulls[dl];
            var hm = new GenMesh();
            ShipHullMesher.MeshHull(bp, Fd(dl), hm);
            return hulls[dl] = hm;
        }

        // hi: the modules simplify first (detail 0..3), the hull keeps its bevels as long as it can.
        GenMesh hi = null, hiBody = null;
        ShipGenOut outHp = null;
        for (int step = 0; step < 5; step++)
        {
            int detail = Mathf.Min(step, 3), hd = step < 3 ? 0 : step - 2;
            var F = Fd(hd);
            var m = new GenMesh();
            m.Append(HullOf(hd));
            ShipHullMesher.HullDetail(bp, F, m);
            // wantParts: turret heads/barrels, dishes and hangar doors go into meshes of their own
            // (ShipParts.cs); `merged` puts them back for the one-mesh hi and the budget check.
            var o = new ShipGenOut { wantParts = true };
            var th = new float[bp.systems.Count];
            ShipModuleKit.EmitModules(bp, F, st, m, o, 0, detail, th);
            ShipModuleKit.PowerLinks(bp, F, m, th, 0);
            ShipModuleKit.Struts(bp, F, m, 0);
            if (detail == 0) ShipModuleKit.Decorate(bp, F, st, m);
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

        // mid: one-segment bevels when they fit in half the budget, else stepped blocks; then the plainest.
        GenMesh mid = null;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            int hd = attempt == 0 ? (HullOf(1).TriCount <= bm * 0.5f ? 1 : 2) : attempt == 1 ? 2 : 3;
            var Fm = Fd(hd);
            var mm = new GenMesh();
            mm.Append(HullOf(hd));
            ShipModuleKit.EmitModules(bp, Fm, st, mm, new ShipGenOut(), attempt == 2 ? 2 : 1, 3, new float[bp.systems.Count]);
            ShipModuleKit.Struts(bp, Fm, mm, 1);
            mid = mm;
            if (mm.TriCount <= bm) break;
        }

        // lo: the stepped block hull when it fits, else one flat slab per cell; engine glow discs.
        var lo = new GenMesh();
        lo.Append(HullOf(HullOf(2).TriCount <= bl * 0.8f ? 2 : 3));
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

    /// Recentre, resolve uvs (explicit hull uvs kept; palette verts → their palette texel; the rest box-
    /// projected at 0.25 per tile).
    internal static GenMeshData Pack(GenMesh m, Vector3 centre)
    {
        int n = m.v.Count;
        var d = new GenMeshData { v = new Vector3[n], n = new Vector3[n], uv = new Vector2[n], tris = new int[GenMesh.Slots][] };
        for (int i = 0; i < n; i++)
        {
            Vector3 p = m.v[i] - centre, nr = m.n[i];
            d.v[i] = p; d.n[i] = nr;
            Vector2 u = m.uv[i];
            byte kind = i < m.uvKind.Count ? m.uvKind[i] : GenMesh.UvBox;
            if (kind == GenMesh.UvPalette) d.uv[i] = new Vector2((u.y + 0.5f) / ShipBlockPalette.Width, 0.5f);
            else if (kind == GenMesh.UvExplicit) d.uv[i] = u;
            else
            {
                float ax = Mathf.Abs(nr.x), ay = Mathf.Abs(nr.y), az = Mathf.Abs(nr.z);
                if (ay >= ax && ay >= az) d.uv[i] = new Vector2(p.x, p.z) * 0.25f;
                else if (ax >= az) d.uv[i] = new Vector2(p.z, p.y) * 0.25f;
                else d.uv[i] = new Vector2(p.x, p.y) * 0.25f;
            }
        }
        for (int k = 0; k < GenMesh.Slots; k++) d.tris[k] = m.tris[k].ToArray();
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
        mesh.subMeshCount = d.tris.Length;
        for (int k = 0; k < d.tris.Length; k++) mesh.SetTriangles(d.tris[k], k, false);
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

    /// The five shared base materials of a civ (hull, accent, glow, marks, dark gunmetal). Never destroyed:
    /// five civs × five materials, made once. HullMaterials.PrepareGenerated makes the tinted / liveried copies.
    public static Material[] BaseMaterials(int civ)
    {
        civ = Mathf.Clamp(civ, 0, 4);
        if (civMats == null) { civMats = new Material[5][]; panelTex = new Texture2D[5]; markTex = new Texture2D[5]; glowTex = new Texture2D[5]; }
        var have = civMats[civ];
        if (have != null && have.Length == GenMesh.Slots && have[0] != null && have[1] != null && have[2] != null && have[3] != null && have[4] != null)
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
        var darkM = Make(sh, "GenDark_" + st.name, DarkMetal, null, 0.55f, 0.7f);
        civMats[civ] = new[] { hullM, accM, glowM, markM, darkM };
        paletteStyles = -1;
        RefreshPalettes();
        return civMats[civ];
    }

    static int paletteStyles = -1;
    static readonly Color DarkMetal = new Color(0.17f, 0.18f, 0.20f);

    /// Repaint the palette textures when block styles have been added since they were drawn.
    static void RefreshPalettes()
    {
        int count = 0;
        while (count < ShipBlockPalette.NavRed - 2 && ShipBlockStyle.ByIndex(count + 1) != null) count++;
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

    /// A 256² panel pattern per civ covering 4 × 4 tiles (values 0.6–1, multiplied into the hull colour;
    /// see PanelValue): 0 Terran plating, 1 Aquarii plates, 2 Pyrothian slabs, 3 Cryithn facets, 4 Sylvan grain.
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

    /// One texel of the civ panel pattern (0.6–1, × the hull colour). v3: the 256² texture covers 4 × 4 tiles
    /// (hull uvs are grid-aligned at 0.25 per tile), so plate seams fall on cell edges: 0 Terran 1-tile
    /// plates, staggered rows, every third split, rivet rows; 1 Aquarii long soft plates, faint scales;
    /// 2 Pyrothian heavy half-tile slabs, deep seams, rivets, slag cracks; 3 Cryithn diamond facets on a
    /// faint grid; 4 Sylvan grain over faint 2-tile plates. Every plate gets its own tone.
    static float PanelValue(int pattern, float u, float v)
    {
        float U = u * 4f, V = v * 4f;
        float n1 = ShipGenHash.ValueNoise(0x51u, u * 32f, v * 32f) * 0.5f + 0.5f;
        float val;
        switch (pattern)
        {
            case 1:
            {
                Plates(U, V, 1f, 2f, 0.5f, 0f, out float d, out float hs, out _, out _);
                float su = U * 3f, fu = su - Mathf.Floor(su) - 0.5f;
                float fv = V * 3f + (Mathf.FloorToInt(su) % 2) * 0.5f, gv = fv - Mathf.Floor(fv) - 0.5f;
                float sc = Mathf.Max(0f, 1f - Mathf.Sqrt(fu * fu + gv * gv) * 1.8f);
                val = 0.9f + (hs - 0.5f) * 0.04f + sc * 0.04f + n1 * 0.03f;
                val *= 1f - 0.12f * (1f - SStep(0f, 0.05f, d));
                break;
            }
            case 2:
            {
                Plates(U, V, 0.5f, 1f, 0.5f, 0.25f, out float d, out float hs, out _, out float ey);
                val = 0.86f + (hs - 0.5f) * 0.09f + n1 * 0.06f;
                val *= 1f - 0.36f * (1f - SStep(0.012f, 0.035f, d));
                float ru = U * 8f - Mathf.Floor(U * 8f);
                if (ey > 0.05f && ey < 0.085f && Mathf.Abs(ru - 0.5f) < 0.12f) val *= 0.86f;
                if (Mathf.Abs(ShipGenHash.ValueNoise(0x77u, u * 10f, v * 10f)) < 0.03f) val *= 0.85f;
                break;
            }
            case 3:
            {
                float a1 = (U + V) * 2f, a2 = (U - V) * 2f;
                float d1 = Mathf.Abs(a1 - Mathf.Round(a1)), d2 = Mathf.Abs(a2 - Mathf.Round(a2));
                Plates(U, V, 1f, 1f, 0f, 0f, out float d, out _, out _, out _);
                val = 0.93f + n1 * 0.04f + (Mathf.FloorToInt(a1) % 2 == 0 ? 0.02f : -0.01f);
                if (Mathf.Min(d1, d2) < 0.02f) val *= 0.9f;
                val *= 1f - 0.08f * (1f - SStep(0f, 0.03f, d));
                break;
            }
            case 4:
            {
                float g = Mathf.Sin((V * 10f + ShipGenHash.ValueNoise(0x99u, u * 4f, v * 2f) * 3f) * Mathf.PI);
                Plates(U, V, 1f, 2f, 0.5f, 0f, out float d, out float hs, out _, out _);
                val = 0.88f + g * 0.05f + n1 * 0.05f + (hs - 0.5f) * 0.04f;
                val *= 1f - 0.1f * (1f - SStep(0f, 0.04f, d));
                break;
            }
            default:
            {
                Plates(U, V, 1f, 1f, 0.5f, 0.33f, out float d, out float hs, out _, out float ey);
                val = 0.9f + (hs - 0.5f) * 0.07f + n1 * 0.05f;
                val *= 1f - 0.28f * (1f - SStep(0.006f, 0.026f, d));
                float ru = U * 8f - Mathf.Floor(U * 8f);
                if (ey > 0.045f && ey < 0.07f && Mathf.Abs(ru - 0.5f) < 0.09f) val *= 0.9f;      // rivet rows
                break;
            }
        }
        return Mathf.Clamp(val, 0.6f, 1f);
    }

    static float SStep(float a, float b, float x)
    {
        float t = Mathf.Clamp01((x - a) / (b - a));
        return t * t * (3f - 2f * t);
    }

    /// Plate layout in tile coords (U, V in 0..4): rows `rowH` tall, plates `plateW` long, odd rows shifted
    /// by `stagger` plates, a plate whose hash is below `split` cut in two. The column hash wraps at the
    /// texture's period, so the pattern tiles. d = distance to the nearest seam, hs = the plate's tone 0..1,
    /// ex / ey = distance to the nearest vertical / horizontal seam.
    static void Plates(float U, float V, float rowH, float plateW, float stagger, float split, out float d, out float hs, out float ex, out float ey)
    {
        int r = Mathf.FloorToInt(V / rowH);
        float X = U / plateW + (((r % 2) + 2) % 2) * stagger;
        int c = Mathf.FloorToInt(X);
        float fx = X - c;
        int P = Mathf.Max(1, Mathf.RoundToInt(4f / plateW)), cm = ((c % P) + P) % P;
        hs = (ShipGenHash.Hash3(0x9Au, cm, r & 7) & 0xFFFF) / 65535f;
        ex = Mathf.Min(fx, 1f - fx) * plateW;
        if (hs < split)
        {
            int half = fx < 0.5f ? 0 : 1;
            ex = Mathf.Min(ex, Mathf.Abs(fx - 0.5f) * plateW);
            hs = (ShipGenHash.Hash3(0x9Bu, cm * 2 + half, r & 7) & 0xFFFF) / 65535f;
        }
        float fy = V / rowH - r;
        ey = Mathf.Min(fy, 1f - fy) * rowH;
        d = Mathf.Min(ex, ey);
    }

    // ---- placement --------------------------------------------------------------------------------
    /// The UnitModelLibrary entry a generated hull flies with: the class's motion, a size scaled by how
    /// many tiles the design fills against its hull's interior, identity rotation (generated bow is +Z).
    public static UnitModelLibrary.Entry EntryFrom(UnitModelLibrary.Entry classEntry, string hullId, int tiles, string key)
    {
        var hb = DesignBalance.Hull(hullId);
        float refTiles = hb != null ? Mathf.Max(1, DesignBalance.InteriorOf(hb)) : 40f;
        float scale = Mathf.Clamp(Mathf.Sqrt(Mathf.Max(1, tiles) / refTiles), 0.85f, 1.2f);
        // 2026-12-14: the hull's weighted size (DesignBalance.WeightedSize), so the Master Outline's bigger numbers don't grow the fallback.
        float baseSize = classEntry != null ? classEntry.size : 0.05f + 0.012f * (hb != null ? DesignBalance.WeightedSize(hb, hb.size) : 4f);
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
