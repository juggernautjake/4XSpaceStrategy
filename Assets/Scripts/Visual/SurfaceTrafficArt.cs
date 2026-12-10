using UnityEngine;

// ============================================================================================
// SURFACE TRAFFIC ART — the little craft, one atlas (2026-12-10)
//
// Every vehicle the surface traffic draws (Visual/SurfaceTraffic.cs) is a 16x16 character grid below,
// painted in its race's palette, upscaled 2x into a 32px cell of ONE 256x128 atlas — so the whole
// traffic layer is one texture and one draw. Grids face UP (row 0 is the nose; the renderer rotates the
// quad to the heading). tools/surface-traffic-preview.mjs parses these exact strings and palettes, so the
// preview sheets show the same pixels Unity does: edit here, re-run the preview.
//
// Palette characters:  k outline   b body   d body shade   h highlight   a race accent   g glass/canopy
//                      e engine / glow   c cargo bed (the cargo overlay sits on it)   w lamp white
//                      . transparent
//
// Cells: race*4 + craft (Hauler, Lifter, Shuttle, Crawler), races in BuildingArt order (0 Terran,
// 1 Aquarii, 2 Pyrothian, 3 Cryithn, 4 Sylvan); then the shared effect cells below.
//
//   Terran     boxy haulers, four-fan VTOL lifters, delta VTOL shuttles, orange dozers.
//   Aquarii    pearl hover-barges, manta skimmers, teardrop skimmers, pincer dredgers — coral accents.
//   Pyrothian  heavy armoured tracked crawlers with lava seams, angular basalt lifters, obsidian
//              arrowheads, drill crawlers.
//   Cryithn    crystal sledges, wide crystal gliders, shard gliders, hexagonal builders.
//   Sylvan     seed-pods under a leaf sail, four-leaf maple-key lifters, leaf-wing flyers, beetle walkers.
// ============================================================================================
public static class SurfaceTrafficArt
{
    public const int Cell = 32, Cols = 8, Rows = 4;
    public const int AtlasW = Cell * Cols, AtlasH = Cell * Rows;

    // Shared effect cells.
    public const int CellDot = 20, CellRing = 21, CellCargo = 22, CellSolid = 23, CellGlint = 24,
                     CellLeaf = 25, CellGirder = 26, CellStreak = 27;

    public static int VehicleCell(int race, int craft) => Mathf.Clamp(race, 0, 4) * 4 + Mathf.Clamp(craft, 0, 3);

    // ---- Palettes: k b d h a g e c w ------------------------------------------------------------
    public static readonly string[][] Palettes =
    {
        //            k          b          d          h          a          g          e          c          w
        new[] { "#1b1f24", "#d3d7dd", "#6b7380", "#f4f6f8", "#f0a020", "#5ab4f0", "#ffd27a", "#4f5661", "#fff4c0" }, // Terran
        new[] { "#0e2a33", "#e6f2ef", "#5f9aa3", "#ffffff", "#ff7f6a", "#49e0d0", "#7ff5e8", "#3f7f88", "#c8fff6" }, // Aquarii
        new[] { "#120a08", "#463a34", "#231b18", "#76655a", "#ff8a2a", "#ffb347", "#ff5a1a", "#382c27", "#ffd28a" }, // Pyrothian
        new[] { "#2a2140", "#dcd6f7", "#9a90c8", "#ffffff", "#8fe4ff", "#b48cff", "#c6f4ff", "#8f86b8", "#f0f8ff" }, // Cryithn
        new[] { "#1f1a0e", "#a8733f", "#5e4026", "#e0f59a", "#8cc43c", "#ffd34a", "#fff07a", "#7a5a34", "#fffbe0" }, // Sylvan
    };
    public const string PaletteKeys = "kbdhagecw";

    // ---- The craft ------------------------------------------------------------------------------
    // [race][craft] = 16 rows of 16.
    public static readonly string[][][] Grids =
    {
        new[] // ---- 0 TERRAN ----
        {
            new[] { // Hauler: cab with a windscreen, flat cargo bed
                "................",
                "....kkkkkkkk....",
                "...kwggggggwk...",
                "...kbggggggbk...",
                "...kbbbbbbbbk...",
                "...kaaaaaaaak...",
                "..kkkkkkkkkkkk..",
                "..kdccccccccdk..",
                "..kdccccccccdk..",
                "..kdccccccccdk..",
                "..kdccccccccdk..",
                "..kdccccccccdk..",
                "..kdccccccccdk..",
                "..kddddddddddk..",
                "..kekkkkkkkkek..",
                "................" },
            new[] { // Lifter: four ducted fans round a cargo pod
                "................",
                ".kkkk......kkkk.",
                "kdhhdk....kdhhdk",
                "kdhhdkkkkkkdhhdk",
                ".kkkkbggggbkkkk.",
                "....kbbbbbbk....",
                "....kaaaaaak....",
                "....kbccccbk....",
                "....kbccccbk....",
                "....kbccccbk....",
                ".kkkkbbbbbbkkkk.",
                "kdhhdkkkkkkdhhdk",
                "kdhhdk....kdhhdk",
                ".kkkk......kkkk.",
                "......keek......",
                "................" },
            new[] { // Shuttle: delta VTOL
                ".......kk.......",
                "......kggk......",
                "......kggk......",
                ".....kbggbk.....",
                ".....kbbbbk.....",
                "....kbbhhbbk....",
                "....kbbhhbbk....",
                "...kbbbbbbbbk...",
                "..kbbabbbbabbk..",
                ".kbbaabbbbaabbk.",
                "kbbbaabbbbaabbbk",
                "kwbbbbbbbbbbbbwk",
                "kkkkkbbbbbbkkkkk",
                "....kdeeeedk....",
                ".....kkkkkk.....",
                "................" },
            new[] { // Crawler: tracked dozer with a blade
                "................",
                "..kkkkkkkkkkkk..",
                "..kddddddddddk..",
                "..kkkkkkkkkkkk..",
                "...k.k....k.k...",
                ".kkkkkkkkkkkkkk.",
                ".kdkaaaaaaaakdk.",
                ".kdkaggggggakdk.",
                ".kdkaggggggakdk.",
                ".kdkaaaaaaaakdk.",
                ".kdkahhhhhhakdk.",
                ".kdkaaaaaaaakdk.",
                ".kdkaaaaaaaakdk.",
                ".kdkkkkkkkkkkdk.",
                ".kkkk.keek.kkkk.",
                "................" },
        },
        new[] // ---- 1 AQUARII ----
        {
            new[] { // Hauler: hover-barge
                "................",
                "......kkkk......",
                "....kkggggkk....",
                "...kbggggggbk...",
                "..kbbbbbbbbbbk..",
                "..kaaaaaaaaaak..",
                ".kbccccccccccbk.",
                ".kbccccccccccbk.",
                ".kbccccccccccbk.",
                ".kbccccccccccbk.",
                ".kbccccccccccbk.",
                "..kbbbbbbbbbbk..",
                "..khbbbbbbbbhk..",
                "...kkeekkeekk...",
                "................",
                "................" },
            new[] { // Lifter: manta skimmer
                "................",
                ".......kk.......",
                "......kggk......",
                ".....kbggbk.....",
                "...kkbbbbbbkk...",
                ".kkhbbaaaabbhkk.",
                "khbbbbccccbbbbhk",
                "kbbbbbccccbbbbbk",
                ".kbbbbccccbbbbk.",
                "..kkbbbbbbbbkk..",
                "....kbbbbbbk....",
                ".....kbaabk.....",
                "......kbbk......",
                "......kaak......",
                ".......kk.......",
                "................" },
            new[] { // Shuttle: teardrop skimmer
                "................",
                ".......kk.......",
                "......kggk......",
                ".....kggggk.....",
                ".....kbggbk.....",
                "....kbbbbbbk....",
                "....khbbbbhk....",
                "...kbbaaaabbk...",
                "...kbbbbbbbbk...",
                "..kbbbbbbbbbbk..",
                "..kbbaabbaabbk..",
                "..kbbbbbbbbbbk..",
                "...kbbbbbbbbk...",
                "....kkeeeekk....",
                "......kkkk......",
                "................" },
            new[] { // Crawler: pincer dredger
                "................",
                "..kk........kk..",
                ".kak........kak.",
                ".kak.kkkkkk.kak.",
                "..kakbggggbkak..",
                "...kaaaaaaaak...",
                "..kbbbbbbbbbbk..",
                ".kbbhbbbbbbhbbk.",
                ".kbbbaaaaaabbbk.",
                ".kbbbaggggabbbk.",
                ".kbbbaaaaaabbbk.",
                ".kbbhbbbbbbhbbk.",
                "..kbbbbbbbbbbk..",
                "...kkeekkeekk...",
                "................",
                "................" },
        },
        new[] // ---- 2 PYROTHIAN ----
        {
            new[] { // Hauler: heavy armoured tracked crawler, lava seams
                "................",
                "..kkkkkkkkkkkk..",
                ".kddkbbbbbbkddk.",
                ".kddkbggggbkddk.",
                ".kddkbbbbbbkddk.",
                ".kddkaeeeeakddk.",
                ".kddkcccccckddk.",
                ".kddkcccccckddk.",
                ".kddkcccccckddk.",
                ".kddkcccccckddk.",
                ".kddkcccccckddk.",
                ".kddkbbbbbbkddk.",
                ".kddkbebbebkddk.",
                ".kddkkkkkkkkddk.",
                "..kkk.keek.kkk..",
                "................" },
            new[] { // Lifter: angular basalt lifter
                "................",
                ".......kk.......",
                "......kbbk......",
                ".....kbggbk.....",
                "....kbbggbbk....",
                "k..kbbbbbbbbk..k",
                "kkkbbeaaaaebbkkk",
                "kdbbbbccccbbbbdk",
                "kdbbbbccccbbbbdk",
                "kkkbbbccccbbbkkk",
                "k..kbbbbbbbbk..k",
                "....kbeeeebk....",
                ".....kbeebk.....",
                "......kkkk......",
                "................",
                "................" },
            new[] { // Shuttle: obsidian arrowhead
                ".......kk.......",
                "......kbbk......",
                "......kggk......",
                ".....kbggbk.....",
                ".....kbbbbk.....",
                "....kbbeebbk....",
                "....kbbbbbbk....",
                "...kbbbeebbbk...",
                "...kbbbbbbbbk...",
                "..kbbebbbbebbk..",
                "..kbbbbbbbbbbk..",
                ".kbbekkkkkkebbk.",
                ".kbbk......kbbk.",
                "kbbk........kbbk",
                "kkk..........kkk",
                "................" },
            new[] { // Crawler: drill crawler
                ".......kk.......",
                "......kddk......",
                ".....kdhhdk.....",
                ".....kddddk.....",
                "....kdhhhhdk....",
                "..kkkkkkkkkkkk..",
                ".kddkaaaaaakddk.",
                ".kddkaggggakddk.",
                ".kddkaaaaaakddk.",
                ".kddkbeeeebkddk.",
                ".kddkbbbbbbkddk.",
                ".kddkbeeeebkddk.",
                ".kddkbbbbbbkddk.",
                ".kddkkkkkkkkddk.",
                "..kkk.keek.kkk..",
                "................" },
        },
        new[] // ---- 3 CRYITHN ----
        {
            new[] { // Hauler: crystal sledge
                "................",
                ".......kk.......",
                "......khhk......",
                ".....khbbhk.....",
                "....khbggbhk....",
                "...khbbggbbhk...",
                "..khbbccccbbhk..",
                ".khbbbccccbbbhk.",
                ".kabbbccccbbbak.",
                "..kabbccccbbak..",
                "...kabbbbbbak...",
                "....kabbbbak....",
                ".....kaeeak.....",
                "......kkkk......",
                "................",
                "................" },
            new[] { // Lifter: wide crystal glider
                "................",
                ".......kk.......",
                "......kggk......",
                "......kbbk......",
                "k....kbhhbk....k",
                "kk...kbbbbk...kk",
                "khk.kbbccbbk.khk",
                "khhkbbbccbbbkhhk",
                ".khhbbbccbbbhhk.",
                "..khhaabbaahhk..",
                "...khhbbbbhhk...",
                "....kkabbakk....",
                "......kaak......",
                "......keek......",
                ".......kk.......",
                "................" },
            new[] { // Shuttle: shard glider
                ".......kk.......",
                "......khhk......",
                "......khbk......",
                ".....khggbk.....",
                ".....khggbk.....",
                ".....khbbbk.....",
                "....khbbbbbk....",
                "....khbaabbk....",
                "...khbbaabbbk...",
                "..khbbbbbbbbbk..",
                ".khbbbabbabbbbk.",
                "kkkkkbbbbbbkkkkk",
                ".....kbeebk.....",
                "......keek......",
                ".......kk.......",
                "................" },
            new[] { // Crawler: hexagonal builder
                "................",
                ".....kkkkkk.....",
                "....khhhhhhk....",
                "...khbbbbbbhk...",
                "..khbaaaaaabhk..",
                ".khbbaggggabbhk.",
                ".kbbbaggggabbbk.",
                ".kbbbaaaaaabbbk.",
                ".kbbbbbhhbbbbbk.",
                ".kbbbbhhhhbbbbk.",
                "..kbbbbbbbbbbk..",
                "...kbbbbbbbbk...",
                "....kbeeeebk....",
                ".....kkkkkk.....",
                "................",
                "................" },
        },
        new[] // ---- 4 SYLVAN ----
        {
            new[] { // Hauler: seed-pod under a leaf sail
                "................",
                ".....kkkkkk.....",
                "...kkaahhaakk...",
                "..kaahhaahhaak..",
                "..kaaaakkaaaak..",
                "...kkkbggbkkk...",
                "....kbbbbbbk....",
                "...kbccccccbk...",
                "...kbccccccbk...",
                "...kbccccccbk...",
                "...kbccccccbk...",
                "....kbbbbbbk....",
                ".....kbddbk.....",
                "......keek......",
                ".......kk.......",
                "................" },
            new[] { // Lifter: four-leaf maple key
                "................",
                ".kkk........kkk.",
                "kahhk......khhak",
                "kaahhk....khhaak",
                ".kaaahk..khaaak.",
                "..kkaakbbkaakk..",
                "....kbggggbk....",
                "....kbccccbk....",
                "....kbccccbk....",
                "..kkaakbbkaakk..",
                ".kaaahk..khaaak.",
                "kaahhk....khhaak",
                "kahhk......khhak",
                ".kkk........kkk.",
                "................",
                "................" },
            new[] { // Shuttle: leaf-wing flyer
                ".......kk.......",
                "......kaak......",
                ".....kahhak.....",
                "....kaahhaak....",
                "...kaaahhaaak...",
                "..kaaaahhaaaak..",
                "..kaaahgghaaak..",
                ".kaaaahbbhaaaak.",
                ".kaahaabbaahaak.",
                ".kahaaabbaaahak.",
                "..kaaaabbaaaak..",
                "...kaaabbaaak...",
                "....kkkbbkkk....",
                "......kbbk......",
                ".......kk.......",
                "................" },
            new[] { // Crawler: beetle walker
                "................",
                "....k......k....",
                ".....k....k.....",
                "......kkkk......",
                ".....kddddk.....",
                "k..kkbggggbkk..k",
                ".kkbbbbbbbbbbkk.",
                "...kahhaahhak...",
                "kkkaaaahhaaaakkk",
                "...kaaahhaaak...",
                "kkkaahaaaahaakkk",
                "...kaaaaaaaak...",
                "....kaaaaaak....",
                ".k...kkkkkk...k.",
                "k..............k",
                "................" },
        },
    };

    // ---- Shared overlays (white, tinted by the vertex colour) --------------------------------------
    // 'w' full white, 'h' 85%, 'b' 70%, 'd' 50%, 'k' 25% grey; alpha 1 everywhere but '.'.
    public static readonly string[] CargoGrid = {   // a heaped load, sits on the cargo bed
        "................",
        "................",
        "................",
        "................",
        "......kkkk......",
        ".....kbhhbk.....",
        "....kbhwwhbk....",
        "....kbhwhhbk....",
        "....kdbhhbdk....",
        "....kdbbhbdk....",
        "....kddbbddk....",
        ".....kddddk.....",
        "......kkkk......",
        "................",
        "................",
        "................" };

    public static readonly string[] LeafGrid = {
        "................",
        "................",
        "................",
        "........kk......",
        ".......kbbk.....",
        "......kbhbk.....",
        ".....kbhwbk.....",
        ".....kbwhbk.....",
        "....kbhwbk......",
        "....kbwhbk......",
        "....kbhbk.......",
        ".....kbk........",
        "....kk..........",
        "...k............",
        "................",
        "................" };

    public static readonly string[] GirderGrid = {   // a truss section hanging from a lifter's cable
        "................",
        "................",
        "................",
        "................",
        "................",
        "kkkkkkkkkkkkkkkk",
        "khhhhhhhhhhhhhhk",
        "kbkbkbkbkbkbkbbk",
        "kbbkbkbkbkbkbkbk",
        "khhhhhhhhhhhhhhk",
        "kkkkkkkkkkkkkkkk",
        "................",
        "................",
        "................",
        "................",
        "................" };

    // ---- The atlas -----------------------------------------------------------------------------------

    static Texture2D atlas;
    static readonly Rect[] uv = new Rect[Cols * Rows];

    public static Texture2D Atlas { get { if (atlas == null) Build(); return atlas; } }

    /// The UV rectangle of a cell, inset half a texel so bilinear sampling never bleeds a neighbour in.
    public static Rect Uv(int cell) { if (atlas == null) Build(); return uv[Mathf.Clamp(cell, 0, uv.Length - 1)]; }

    static Color32 Hex(string s)
    {
        Color c;
        return ColorUtility.TryParseHtmlString(s, out c) ? (Color32)c : new Color32(255, 0, 255, 255);
    }

    static void Build()
    {
        var px = new Color32[AtlasW * AtlasH];
        for (int r = 0; r < Grids.Length; r++)
        {
            var pal = new Color32[PaletteKeys.Length];
            for (int i = 0; i < pal.Length; i++) pal[i] = Hex(Palettes[r][i]);
            for (int c = 0; c < Grids[r].Length; c++) PaintGrid(px, VehicleCell(r, c), Grids[r][c], pal);
        }
        var grey = new Color32[PaletteKeys.Length];
        for (int i = 0; i < grey.Length; i++) grey[i] = new Color32(255, 255, 255, 255);
        grey[0] = new Color32(64, 64, 64, 255);      // k
        grey[1] = new Color32(178, 178, 178, 255);   // b
        grey[2] = new Color32(128, 128, 128, 255);   // d
        grey[3] = new Color32(217, 217, 217, 255);   // h
        PaintGrid(px, CellCargo, CargoGrid, grey);
        PaintGrid(px, CellLeaf, LeafGrid, grey);
        PaintGrid(px, CellGirder, GirderGrid, grey);

        // Procedural cells, at the full 32px resolution.
        for (int y = 0; y < Cell; y++)
            for (int x = 0; x < Cell; x++)
            {
                float dx = (x + 0.5f) / Cell * 2f - 1f, dy = (y + 0.5f) / Cell * 2f - 1f;
                float d = Mathf.Sqrt(dx * dx + dy * dy);
                float dot = Mathf.Clamp01(1f - d); dot *= dot;
                Set(px, CellDot, x, y, dot);
                Set(px, CellRing, x, y, Mathf.Clamp01(1f - Mathf.Abs(d - 0.8f) / 0.14f));
                Set(px, CellSolid, x, y, (x > 0 && y > 0 && x < Cell - 1 && y < Cell - 1) ? 1f : 0f);
                float gl = Mathf.Clamp01(1f - Mathf.Abs(dx) * 7f) * Mathf.Clamp01(1f - Mathf.Abs(dy))
                         + Mathf.Clamp01(1f - Mathf.Abs(dy) * 7f) * Mathf.Clamp01(1f - Mathf.Abs(dx));
                Set(px, CellGlint, x, y, Mathf.Clamp01(gl + dot * 0.6f));
                float ex = dx, ey = dy * 3.2f;                       // a soft streak, long across x
                float s = Mathf.Clamp01(1f - Mathf.Sqrt(ex * ex + ey * ey)); s *= s;
                Set(px, CellStreak, x, y, s);
            }

        atlas = new Texture2D(AtlasW, AtlasH, TextureFormat.RGBA32, false)
        {
            name = "SurfaceTrafficAtlas", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear
        };
        atlas.SetPixels32(px);
        atlas.Apply(false, true);

        for (int i = 0; i < uv.Length; i++)
        {
            int cx = i % Cols, cy = Rows - 1 - i / Cols;            // cell 0 at the top-left of the atlas
            uv[i] = new Rect((cx * Cell + 0.5f) / AtlasW, (cy * Cell + 0.5f) / AtlasH,
                             (Cell - 1f) / AtlasW, (Cell - 1f) / AtlasH);
        }
    }

    static void Set(Color32[] px, int cell, int x, int y, float a)
    {
        int cx = cell % Cols, cy = Rows - 1 - cell / Cols;
        px[(cy * Cell + y) * AtlasW + cx * Cell + x] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(a) * 255f));
    }

    static void PaintGrid(Color32[] px, int cell, string[] grid, Color32[] pal)
    {
        int cx = cell % Cols, cy = Rows - 1 - cell / Cols;
        for (int row = 0; row < 16 && row < grid.Length; row++)
        {
            string line = grid[row];
            for (int col = 0; col < 16 && col < line.Length; col++)
            {
                int k = PaletteKeys.IndexOf(line[col]);
                if (k < 0) continue;
                var c = pal[k];
                for (int sy = 0; sy < 2; sy++)
                    for (int sx = 0; sx < 2; sx++)
                    {
                        int x = cx * Cell + col * 2 + sx;
                        int y = cy * Cell + (Cell - 1 - (row * 2 + sy));   // row 0 = the nose = the top
                        px[y * AtlasW + x] = c;
                    }
            }
        }
    }

    // ---- Race flavour the renderer reads ----------------------------------------------------------

    /// The exhaust / wake / trail colour of a race's craft.
    public static Color Trail(int race)
    {
        switch (race)
        {
            case 1: return new Color(0.75f, 0.95f, 1f, 0.75f);    // Aquarii water spray
            case 2: return new Color(1f, 0.55f, 0.15f, 0.95f);    // Pyrothian embers
            case 3: return new Color(0.8f, 0.95f, 1f, 0.95f);     // Cryithn frost glints
            case 4: return new Color(0.75f, 0.9f, 0.35f, 0.9f);   // Sylvan spores and leaves
            default: return new Color(0.92f, 0.93f, 0.95f, 0.55f); // Terran exhaust
        }
    }

    /// Ground dust kicked up by a race's crawlers.
    public static Color Dust(int race)
    {
        switch (race)
        {
            case 2: return new Color(0.28f, 0.24f, 0.22f, 0.7f);  // ash
            case 3: return new Color(0.88f, 0.92f, 1f, 0.6f);     // powder snow
            case 4: return new Color(0.55f, 0.48f, 0.3f, 0.6f);   // leaf litter
            default: return new Color(0.66f, 0.55f, 0.4f, 0.6f);
        }
    }
}
