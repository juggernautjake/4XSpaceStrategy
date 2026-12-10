using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using TMPro;

/// Every resource the player reads a number for. One icon and ONE signature colour each, used everywhere
/// (ResourceIcons). Physics / Society / Engineering are the three research pools (ResearchPool).
public enum ResourceKind
{
    Metal, Energy, Water, Food, Research, Industry, Labor, Storage, Population, PowerDraw,
    Physics, Society, Engineering
}

// ============================================================================================
// THE RESOURCE SYMBOLS (2026-12-09)
//
// One canonical icon per resource, drawn in code like PixelIcons (no import settings, no .meta to write
// on a machine without Unity): a 16x16 character grid, doubled to 32x32, with a 1px near-black outline
// added round every opaque pixel so the symbol reads on terrain, on dark panels and on light ones alike.
//
// Each resource has ONE colour (ColorOf / HexOf) and the icon is always drawn in it — the stats strip's
// headers, the HUD, the tray cards, the map markers and the index buttons all use the same table, so a
// grey ingot always means metal and a yellow bolt always means energy.
//
// INLINE IN TEXT: `Tag(kind)` is `<sprite name="metal">`. UIFactory.Text gives every text a runtime
// TMP_SpriteAsset built from an atlas of these icons (SpriteAsset), so the tag works in any runtime-built
// TMP text, tooltips included. Sprites are not tinted by the text colour (TMP's tint is off unless
// `tint=1`), so an icon inside a red "<color>" run stays in its own colour.
//
// TMP NOTE — why the sprite asset is built the way it is (verified against the TMP 3.2 / ugui 2.0 source):
//   * TMP_SpriteAsset.UpdateLookupTables() and Awake() call UpgradeSpriteAsset() when `material != null`
//     and the asset's version string is empty. That upgrade CLEARS the glyph/character tables and rebuilds
//     them from the legacy `spriteInfoList` — which is null on a runtime asset, so it would throw. The
//     version setter is internal, so it is written through the serializer (FromJsonOverwrite on the
//     [SerializeField] m_Version), with reflection as the fallback, BEFORE the material is assigned; the
//     tables are built while the material is still null; the asset is abandoned if the version did not take.
//   * faceInfo is left default (pointSize 0): TMP then sizes the sprite to the CURRENT FONT's ascent line,
//     so an icon scales with whatever size the surrounding text is (including <size=10> runs).
//   * Characters use unicode 0xFFFE (TMP's "no unicode"), so the icons are reachable only by name and can
//     never replace a real character.
// ============================================================================================
public static class ResourceIcons
{
    public const int Count = 13;
    public const int Size = 32;          // texels per icon side
    const int GridSide = 16;             // the authored grid; doubled to Size
    const int Cell = 40;                 // atlas cell: the icon plus 4 texels of padding round it
    const int Pad = 4;
    const int AtlasCols = 4;

    static readonly string[] names =
    {
        "metal", "energy", "water", "food", "research", "industry", "labor", "storage", "population",
        "powerdraw", "physics", "society", "engineering"
    };

    static readonly string[] labels =
    {
        "Metal", "Energy", "Water", "Food", "Research", "Industry", "Labor", "Storage", "Population",
        "Power draw", "Physics", "Society", "Engineering"
    };

    /// The signature colours. Physics/Society/Engineering match GameHUD.PoolHex.
    static readonly Color32[] colours =
    {
        new Color32(184, 198, 212, 255),   // Metal      — steel grey       B8C6D4
        new Color32(255, 210,  63, 255),   // Energy     — yellow           FFD23F
        new Color32( 79, 179, 255, 255),   // Water      — blue             4FB3FF
        new Color32(114, 217,  74, 255),   // Food       — green            72D94A
        new Color32(194, 155, 255, 255),   // Research   — lavender         C29BFF
        new Color32(255, 138,  61, 255),   // Industry   — orange           FF8A3D
        new Color32(232, 181, 126, 255),   // Labor      — tan              E8B57E
        new Color32(199, 154,  94, 255),   // Storage    — crate brown      C79A5E
        new Color32(255, 159, 198, 255),   // Population — rose             FF9FC6
        new Color32(233, 193,  58, 255),   // PowerDraw  — amber (energy)   E9C13A
        new Color32( 90, 180, 255, 255),   // Physics    — pool blue        5AB4FF
        new Color32( 90, 216, 140, 255),   // Society    — pool green       5AD88C
        new Color32(255, 170,  77, 255),   // Engineering— pool orange      FFAA4D
    };

    static readonly string[] hexes = new string[Count];
    static readonly string[] tags = new string[Count];

    static ResourceIcons()
    {
        for (int i = 0; i < Count; i++)
        {
            hexes[i] = ColorUtility.ToHtmlStringRGB(colours[i]);
            tags[i] = "<sprite name=\"" + names[i] + "\">";
        }
    }

    static int Idx(ResourceKind k)
    {
        int i = (int)k;
        return i < 0 || i >= Count ? 0 : i;
    }

    // ---- Names, colours and tags -------------------------------------------------------------

    /// The sprite name used in `<sprite name="...">`: lower case ("metal", "powerdraw", ...).
    public static string SpriteName(ResourceKind k) => names[Idx(k)];
    /// Display name ("Metal", "Power draw", ...).
    public static string Label(ResourceKind k) => labels[Idx(k)];
    /// The resource's signature colour.
    public static Color ColorOf(ResourceKind k) => colours[Idx(k)];
    /// The signature colour as "RRGGBB" (no '#'), for rich-text <color=#...>.
    public static string HexOf(ResourceKind k) => hexes[Idx(k)];
    /// The inline icon: `<sprite name="metal">`. Cached — no allocation.
    public static string Tag(ResourceKind k) => tags[Idx(k)];

    public static ResourceKind Of(ResourceType t)
        => t == ResourceType.Energy ? ResourceKind.Energy : t == ResourceType.Water ? ResourceKind.Water : ResourceKind.Metal;

    public static ResourceKind Of(ResearchPool p)
        => p == ResearchPool.Physics ? ResourceKind.Physics : p == ResearchPool.Society ? ResourceKind.Society : ResourceKind.Engineering;

    /// Which resource a survey index finds. Geothermal, wind and solar are all energy sources.
    public static bool ForIndex(SurfaceIndexKind k, out ResourceKind r)
    {
        switch (k)
        {
            case SurfaceIndexKind.Mineral: r = ResourceKind.Metal; return true;
            case SurfaceIndexKind.Water: r = ResourceKind.Water; return true;
            case SurfaceIndexKind.Fertile: r = ResourceKind.Food; return true;
            case SurfaceIndexKind.Geothermal:
            case SurfaceIndexKind.Wind:
            case SurfaceIndexKind.Solar: r = ResourceKind.Energy; return true;
            default: r = ResourceKind.Metal; return false;
        }
    }

    // ---- Readout helpers (icon first, then the number) ------------------------------------------
    //
    // These allocate a string like any interpolation; use them in readouts that are already rebuilt on a
    // throttle or on change, never in a per-frame path.

    /// "[icon]40"
    public static string Amount(ResourceKind k, int v) => Tag(k) + v.ToString();
    /// "[icon]1.25" in the given format.
    public static string Amount(ResourceKind k, float v, string fmt) => Tag(k) + v.ToString(fmt);

    /// A price: "[metal]40 [energy]30".
    public static string Price(int metal, int energy) => $"{Tag(ResourceKind.Metal)}{metal} {Tag(ResourceKind.Energy)}{energy}";

    /// A price with water, which is left out when zero: "[metal]40 [energy]30 [water]10".
    public static string Price(int metal, int energy, int water)
        => water > 0 ? $"{Price(metal, energy)} {Tag(ResourceKind.Water)}{water}" : Price(metal, energy);

    /// Money coming back: "[metal]+34 [energy]+26".
    public static string Refund(int metal, int energy) => $"{Tag(ResourceKind.Metal)}+{metal} {Tag(ResourceKind.Energy)}+{energy}";

    /// A gain, the number green: "[energy]+1.2".
    public static string Gain(ResourceKind k, float v, string fmt = "0.##") => $"{Tag(k)}<color=#4DFF6E>+{v.ToString(fmt)}</color>";

    /// An upkeep, the number red: "[energy]-0.4".
    public static string Cost(ResourceKind k, float v, string fmt = "0.##") => $"{Tag(k)}<color=#FF6659>-{v.ToString(fmt)}</color>";

    /// A coloured header word with its icon: "[icon] <b><color=#hex>METAL</color></b>".
    public static string Header(ResourceKind k, string word) => $"{Tag(k)} <b><color=#{HexOf(k)}>{word}</color></b>";

    // ---- Textures and sprites ----------------------------------------------------------------

    static Texture2D[] textures;
    static Sprite[] sprites;
    static Color32[][] pixels;
    static Texture2D atlas;

    /// The 32x32 icon texture (bilinear, mipmapped, outlined).
    public static Texture2D TextureOf(ResourceKind k)
    {
        EnsureTextures();
        return textures[Idx(k)];
    }

    /// The icon as a UI Sprite (for Image components).
    public static Sprite SpriteOf(ResourceKind k)
    {
        EnsureTextures();
        int i = Idx(k);
        if (sprites[i] == null && textures[i] != null)
        {
            sprites[i] = Sprite.Create(textures[i], new Rect(0, 0, Size, Size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect);
            sprites[i].name = "ResourceIcon_" + names[i];
            sprites[i].hideFlags = HideFlags.DontSave;
        }
        return sprites[i];
    }

    static void EnsureTextures()
    {
        if (textures == null) textures = new Texture2D[Count];
        if (sprites == null) sprites = new Sprite[Count];
        if (pixels == null) pixels = new Color32[Count][];
        for (int i = 0; i < Count; i++)
        {
            if (textures[i] != null) continue;
            if (pixels[i] == null) pixels[i] = Draw((ResourceKind)i);
            var t = new Texture2D(Size, Size, TextureFormat.RGBA32, true)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                name = "ResourceIcon_" + names[i],
                hideFlags = HideFlags.DontSave
            };
            t.SetPixels32(pixels[i]);
            t.Apply(true, true);
            textures[i] = t;
            sprites[i] = null;   // a sprite made over a destroyed texture is rebuilt with it
        }
    }

    static Texture2D Atlas()
    {
        if (atlas != null) return atlas;
        EnsureTextures();
        int rows = (Count + AtlasCols - 1) / AtlasCols;
        int aw = AtlasCols * Cell, ah = rows * Cell;
        var px = new Color32[aw * ah];   // transparent by default
        for (int i = 0; i < Count; i++)
        {
            var src = pixels[i];
            if (src == null) continue;
            int ox = (i % AtlasCols) * Cell + Pad, oy = (i / AtlasCols) * Cell + Pad;
            for (int y = 0; y < Size; y++)
                for (int x = 0; x < Size; x++)
                    px[(oy + y) * aw + ox + x] = src[y * Size + x];
        }
        atlas = new Texture2D(aw, ah, TextureFormat.RGBA32, true)
        {
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
            name = "ResourceIcons_Atlas",
            hideFlags = HideFlags.DontSave
        };
        atlas.SetPixels32(px);
        atlas.Apply(true, true);
        return atlas;
    }

    // ---- The TMP sprite asset ------------------------------------------------------------------

    static TMP_SpriteAsset spriteAsset;
    static bool spriteAssetFailed;

    /// The runtime sprite asset behind `<sprite name="...">`, or null if it could not be built (then the
    /// tags fall through to TMP's default sprite asset and render as nothing useful — logged once).
    public static TMP_SpriteAsset SpriteAsset
    {
        get
        {
            if (spriteAsset != null) return spriteAsset;
            if (spriteAssetFailed) return null;
            spriteAsset = BuildSpriteAsset();
            if (spriteAsset == null) spriteAssetFailed = true;
            return spriteAsset;
        }
    }

    /// Give a text the resource icons. UIFactory.Text does this for every text it makes.
    public static void Apply(TMP_Text t)
    {
        if (t == null) return;
        var a = SpriteAsset;
        if (a != null && t.spriteAsset != a) t.spriteAsset = a;
    }

    static TMP_SpriteAsset BuildSpriteAsset()
    {
        var sheet = Atlas();
        if (sheet == null) return null;

        Shader shader = Shader.Find("TextMeshPro/Sprite");
        if (shader == null)
        {
            // In a player build Shader.Find only sees shaders something references; the default sprite
            // asset (EmojiOne, in Resources) uses this one, so borrow it from there.
            var def = TMP_Settings.defaultSpriteAsset;
            if (def != null && def.material != null) shader = def.material.shader;
        }
        if (shader == null)
        {
            Debug.LogWarning("[ResourceIcons] TextMeshPro/Sprite shader not found — inline resource icons disabled.");
            return null;
        }

        var asset = ScriptableObject.CreateInstance<TMP_SpriteAsset>();
        asset.name = "ResourceIcons";
        asset.hideFlags = HideFlags.DontSave;
        asset.spriteSheet = sheet;

        if (!MarkCurrentVersion(asset))
        {
            Debug.LogWarning("[ResourceIcons] Could not set the sprite asset's version — inline resource icons disabled.");
            Object.Destroy(asset);
            return null;
        }

        // Built while material is still null (see the TMP note at the top).
        var glyphs = asset.spriteGlyphTable;
        var chars = asset.spriteCharacterTable;
        for (int i = 0; i < Count; i++)
        {
            int gx = (i % AtlasCols) * Cell + Pad, gy = (i / AtlasCols) * Cell + Pad;
            // Width/height = the icon; bearingY puts ~16% of it under the baseline so it sits centred on
            // lower-case/number height; advance leaves a hair of space after it.
            var metrics = new UnityEngine.TextCore.GlyphMetrics(Size, Size, 0f, Size * 0.84f, Size * 1.08f);
            var rect = new UnityEngine.TextCore.GlyphRect(gx, gy, Size, Size);
            var glyph = new TMP_SpriteGlyph((uint)i, metrics, rect, 1f, 0);
            glyphs.Add(glyph);
            var ch = new TMP_SpriteCharacter(0xFFFE, glyph);
            ch.name = names[i];
            chars.Add(ch);
        }
        asset.UpdateLookupTables();

        var mat = new Material(shader) { name = "ResourceIcons_SpriteMaterial", hideFlags = HideFlags.DontSave };
        mat.SetTexture("_MainTex", sheet);
        asset.material = mat;
        return asset;
    }

    /// Write the asset's (internally-settable) version so TMP never runs its legacy upgrade on it.
    static bool MarkCurrentVersion(TMP_SpriteAsset asset)
    {
        try { JsonUtility.FromJsonOverwrite("{\"m_Version\":\"1.1.0\"}", asset); }
        catch (System.Exception) { }
        if (!string.IsNullOrEmpty(asset.version)) return true;

        var f = typeof(TMP_Asset).GetField("m_Version", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        if (f != null)
        {
            try { f.SetValue(asset, "1.1.0"); }
            catch (System.Exception) { }
        }
        return !string.IsNullOrEmpty(asset.version);
    }

    // ---- Drawing -------------------------------------------------------------------------------
    //
    // Grid characters: '.' clear, '#' the signature colour, 'h' highlight, 'l' pale (glass, pages),
    // 's' shade, 'd' deep shade, 'w' white, 'g' neutral grey. The outline is added automatically.

    static readonly Color32 OutlineCol = new Color32(12, 15, 22, 255);

    static Color32[] Draw(ResourceKind k)
    {
        string[] rows = Rows(k);
        Color32 c = colours[Idx(k)];
        var white = new Color32(255, 255, 255, 255);
        var black = new Color32(0, 0, 0, 255);
        Color32 hi = Color32.Lerp(c, white, 0.45f), pale = Color32.Lerp(c, white, 0.75f);
        Color32 sh = Color32.Lerp(c, black, 0.32f), deep = Color32.Lerp(c, black, 0.55f);
        var grey = new Color32(150, 156, 166, 255);
        var wh = new Color32(245, 248, 255, 255);

        var px = new Color32[Size * Size];
        for (int y = 0; y < Size; y++)
        {
            int gy = y / 2;   // grid row, top first
            string row = gy < rows.Length ? rows[gy] : "";
            for (int x = 0; x < Size; x++)
            {
                int gx = x / 2;
                char ch = gx < row.Length ? row[gx] : '.';
                Color32 col;
                switch (ch)
                {
                    case '#': col = c; break;
                    case 'h': col = hi; break;
                    case 'l': col = pale; break;
                    case 's': col = sh; break;
                    case 'd': col = deep; break;
                    case 'w': col = wh; break;
                    case 'g': col = grey; break;
                    default: col = new Color32(0, 0, 0, 0); break;
                }
                // Texture rows run bottom-up; the grids are written top-down.
                px[(Size - 1 - y) * Size + x] = col;
            }
        }

        // 1px outline round everything opaque (8-neighbour), so the symbol reads on any background.
        var src = (Color32[])px.Clone();
        for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                if (src[y * Size + x].a != 0) continue;
                bool edge = false;
                for (int dy = -1; dy <= 1 && !edge; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int nx = x + dx, ny = y + dy;
                        if (nx < 0 || ny < 0 || nx >= Size || ny >= Size) continue;
                        if (src[ny * Size + nx].a != 0) { edge = true; break; }
                    }
                if (edge) px[y * Size + x] = OutlineCol;
            }
        return px;
    }

    static string[] Rows(ResourceKind k)
    {
        switch (k)
        {
            case ResourceKind.Metal: return MetalRows;
            case ResourceKind.Energy: return EnergyRows;
            case ResourceKind.Water: return WaterRows;
            case ResourceKind.Food: return FoodRows;
            case ResourceKind.Research: return ResearchRows;
            case ResourceKind.Industry: return IndustryRows;
            case ResourceKind.Labor: return LaborRows;
            case ResourceKind.Storage: return StorageRows;
            case ResourceKind.Population: return PopulationRows;
            case ResourceKind.PowerDraw: return PowerDrawRows;
            case ResourceKind.Physics: return PhysicsRows;
            case ResourceKind.Society: return SocietyRows;
            case ResourceKind.Engineering: return EngineeringRows;
            default: return MetalRows;
        }
    }

    /// An ingot in three-quarter view: pale top face, steel front, shaded ends.
    static readonly string[] MetalRows =
    {
        "................",
        "................",
        "................",
        ".....llllll.....",
        "....lwwlllll....",
        "...llllllllll...",
        "...s########s...",
        "..s##########s..",
        "..s##########s..",
        ".s####h#######s.",
        ".s############s.",
        "s##############s",
        "ssssssssssssssss",
        "................",
        "................",
        "................",
    };

    /// A lightning bolt.
    static readonly string[] EnergyRows =
    {
        "................",
        ".........hhhh...",
        "........h###....",
        ".......h###.....",
        "......h###......",
        ".....h###.......",
        "....h########...",
        "...h########....",
        "......s###......",
        ".....s###.......",
        "....s###........",
        "....s##.........",
        "...s##..........",
        "...s#...........",
        "..s.............",
        "................",
    };

    /// A water droplet with a highlight.
    static readonly string[] WaterRows =
    {
        "................",
        ".......##.......",
        ".......##.......",
        "......####......",
        "......####......",
        ".....######.....",
        "....########....",
        "...##########...",
        "...#ww#######...",
        "..##wh########..",
        "..##h#########..",
        "..############..",
        "...##########...",
        "...s########s...",
        ".....ssssss.....",
        "................",
    };

    /// An ear of wheat: three pairs of grains on a stalk.
    static readonly string[] FoodRows =
    {
        ".......h#.......",
        ".......##.......",
        "....hh.##.hh....",
        "...h##s##h##s...",
        "....##s##s##....",
        ".....s.##.s.....",
        "....hh.##.hh....",
        "...h##s##h##s...",
        "....##s##s##....",
        ".....s.##.s.....",
        "....hh.##.hh....",
        "...h##s##h##s...",
        "....##s##s##....",
        ".......ss.......",
        ".......ss.......",
        "................",
    };

    /// A laboratory flask, half full.
    static readonly string[] ResearchRows =
    {
        "................",
        ".....######.....",
        "......#ll#......",
        "......#ll#......",
        "......#ll#......",
        ".....#llll#.....",
        "....#llllll#....",
        "...#llllllll#...",
        "...#hhhhhhhh#...",
        "..#hhwhhhhhhh#..",
        "..#hhhhhhwhhh#..",
        ".#hhhhhhhhhhhh#.",
        ".#hhhhhhhhhhhh#.",
        ".##############.",
        "................",
        "................",
    };

    /// A gear.
    static readonly string[] IndustryRows =
    {
        "................",
        "......hhhh......",
        "..hh..h###..##..",
        "..h##########s..",
        "...h########s...",
        "...##########...",
        ".hh###....###ss.",
        ".h####....####s.",
        ".h####....####s.",
        ".s###.....###ss.",
        "...##########...",
        "...h########s...",
        "..h##########s..",
        "..ss..###s..ss..",
        "......ssss......",
        "................",
    };

    /// A worker in a hard hat.
    static readonly string[] LaborRows =
    {
        "................",
        "......hhhh......",
        ".....hhhhhh.....",
        "....hhhhhhhh....",
        "......####......",
        "......####......",
        ".......##.......",
        "....########....",
        "...##########...",
        "...##.####.##...",
        "...##.####.##...",
        "...ss.####.ss...",
        "......#..#......",
        "......#..#......",
        ".....ss..ss.....",
        "................",
    };

    /// A wooden crate with a cross brace.
    static readonly string[] StorageRows =
    {
        "................",
        ".ssssssssssssss.",
        ".sh##########hs.",
        ".s#h########h#s.",
        ".s##h######h##s.",
        ".s###h####h###s.",
        ".s####h##h####s.",
        ".s#####hh#####s.",
        ".s#####hh#####s.",
        ".s####h##h####s.",
        ".s###h####h###s.",
        ".s##h######h##s.",
        ".s#h########h#s.",
        ".sh##########hs.",
        ".ssssssssssssss.",
        "................",
    };

    /// Two people, the one behind in shade.
    static readonly string[] PopulationRows =
    {
        "................",
        "..........ss....",
        ".........ssss...",
        ".........ssss...",
        "....##...ssss...",
        "...####...ss....",
        "...####.ssssss..",
        "...####ssssssss.",
        "....##.ssssssss.",
        "..########sssss.",
        ".##########ssss.",
        ".##########ssss.",
        ".##########.....",
        ".##########.....",
        "................",
        "................",
    };

    /// A plug: grey prongs, body, cord.
    static readonly string[] PowerDrawRows =
    {
        "................",
        ".....g....g.....",
        ".....g....g.....",
        ".....g....g.....",
        "...##########...",
        "...#hhhhhhhh#...",
        "...##########...",
        "...##########...",
        "....########....",
        ".....######.....",
        ".......##.......",
        ".......ss.......",
        ".......ss.......",
        "........ss......",
        ".........sss....",
        "................",
    };

    /// An atom: an orbit, a nucleus and two electrons.
    static readonly string[] PhysicsRows =
    {
        "................",
        ".....######.....",
        "...##......##...",
        "..#..........#..",
        "..#.........hh..",
        ".#..........hh#.",
        ".#.....hh.....#.",
        ".#....h###....#.",
        ".#....####....#.",
        ".#.....##.....#.",
        ".#hh..........#.",
        "..hh.........#..",
        "..#..........#..",
        "...##......##...",
        ".....######.....",
        "................",
    };

    /// An open book.
    static readonly string[] SocietyRows =
    {
        "................",
        "................",
        "................",
        ".###........###.",
        ".#ll###..###ll#.",
        ".#lllll##lllll#.",
        ".#lllll##lllll#.",
        ".#lllll##lllll#.",
        ".#lllll##lllll#.",
        ".#lllll##lllll#.",
        ".#lllll##lllll#.",
        ".###lll##lll###.",
        "....###ss###....",
        "................",
        "................",
        "................",
    };

    /// A spanner.
    static readonly string[] EngineeringRows =
    {
        "................",
        "...........hh...",
        "..........hh..#.",
        "..........##..##",
        ".........###.###",
        "........#######.",
        ".......######...",
        "......###s......",
        ".....###s.......",
        "....###s........",
        "...###s.........",
        "..###s..........",
        ".###s...........",
        ".##s............",
        "................",
        "................",
    };
}
