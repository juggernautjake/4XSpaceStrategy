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

/// Every STAT and ACTION the player reads a symbol for: ship combat numbers, weapon kinds, readouts that
/// recur (time, rank, satisfaction) and the orders a ship can be given. Same sprite asset and same rules
/// as ResourceKind (ResourceIcons.Tag(StatIcon) is `<sprite name="attack">`). Colour families: offense
/// reds/oranges, defence blues/teals, mobility greens, actions pale cyan/white.
public enum StatIcon
{
    // ship stats
    Attack, Hull, Armor, Shield, Speed, Evasion, Reach, WeaponRange, Accuracy, Sensors,
    // weapon kinds
    PointDefense, Laser, Plasma, Kinetic, Missile, Torpedo, Fighter, Bombard, PlanetBuster,
    // other readouts
    Supply, Time, Rank, Satisfaction,
    // orders and actions
    Move, Survey, Colonize, Claim, Terraform, Home, Stop, Pause, Play, Hold, Info, Refit, SelfDestruct, Scrap,
    // status effects (2026-12-09; appended so every earlier name and atlas slot is unchanged)
    Ion,
    // the three energy indexes' own symbols (2026-12-14; appended, same reason): the per-tile index
    // numbers carry their index's symbol, and Mineral / Water / Fertility already have theirs (metal,
    // water, food) while these three would otherwise all be the same energy bolt. See IndexTag.
    Geothermal, Wind, Solar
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
// grey crystal cluster always means metal (minerals) and a yellow bolt always means energy.
//
// STAT AND ACTION SYMBOLS (StatIcon): the same machinery carries a second set — ship stats (attack,
// hull, armour, shields, speed...), weapon kinds (laser, kinetic, missile, torpedo, fighters...), common
// readouts (time, rank, satisfaction) and orders (move, survey, colonize, stop...). They live in the same
// arrays and atlas AFTER the resources (index Count + StatIcon), so every ResourceKind name/tag is
// unchanged. `For(WeaponClass)` / `For(ComponentDef)` / `OrderTag(OrderKind)` pick the right one, and
// `With(icon, "Label")` caches "[icon]Label" for constant labels returned from per-frame bindings.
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
    public const int Count = 13;          // resource icons (ResourceKind)
    public const int StatCount = 41;     // stat / action icons (StatIcon), stored after the resources
    const int Total = Count + StatCount;
    public const int Size = 32;          // texels per icon side
    const int GridSide = 16;             // the authored grid; doubled to Size
    const int Cell = 40;                 // atlas cell: the icon plus 4 texels of padding round it
    const int Pad = 4;
    const int AtlasCols = 8;

    static readonly string[] names =
    {
        "metal", "energy", "water", "food", "research", "industry", "labor", "storage", "population",
        "powerdraw", "physics", "society", "engineering",
        // StatIcon, in enum order
        "attack", "hull", "armor", "shield", "speed", "evasion", "reach", "weaponrange", "accuracy", "sensors",
        "pointdefense", "laser", "plasma", "kinetic", "missile", "torpedo", "fighter", "bombard", "planetbuster",
        "supply", "time", "rank", "satisfaction",
        "move", "survey", "colonize", "claim", "terraform", "home", "stop", "pause", "play", "hold", "info",
        "refit", "selfdestruct", "scrap",
        "ion",
        "geothermal", "wind", "solar"
    };

    static readonly string[] labels =
    {
        "Metal", "Energy", "Water", "Food", "Research", "Industry", "Labor", "Storage", "Population",
        "Power draw", "Physics", "Society", "Engineering",
        "Attack", "Hull", "Armour", "Shields", "Speed", "Evasion", "Travel range", "Weapon range", "Accuracy", "Sensors",
        "Point defence", "Energy weapon", "Plasma", "Kinetic", "Missile", "Torpedo", "Fighters", "Bombardment", "Planet buster",
        "Supply upkeep", "Time", "Rank", "Satisfaction",
        "Move", "Survey", "Colonize", "Claim", "Terraform", "Return home", "Stop", "Pause", "Resume", "Hold position", "Info",
        "Refit", "Self-destruct", "Scrap",
        "Ionized",
        "Geothermal", "Wind", "Solar"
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

        // ---- StatIcon. Offense reds/oranges, defence blues/teals, mobility greens, actions pale. ----
        new Color32(242,  90,  74, 255),   // Attack       — red             F25A4A
        new Color32(255,  84, 104, 255),   // Hull         — heart red       FF5468
        new Color32(134, 169, 214, 255),   // Armor        — steel blue      86A9D6
        new Color32( 79, 227, 255, 255),   // Shield       — cyan            4FE3FF
        new Color32(125, 232,  90, 255),   // Speed        — green           7DE85A
        new Color32(181, 238, 122, 255),   // Evasion      — light green     B5EE7A
        new Color32( 79, 214, 164, 255),   // Reach        — sea green       4FD6A4
        new Color32(255, 165,  74, 255),   // WeaponRange  — orange          FFA54A
        new Color32(255, 122,  69, 255),   // Accuracy     — red-orange      FF7A45
        new Color32(111, 227, 210, 255),   // Sensors      — aqua            6FE3D2
        new Color32( 95, 207, 216, 255),   // PointDefense — teal            5FCFD8
        new Color32(255,  92, 214, 255),   // Laser        — magenta         FF5CD6
        new Color32(184, 255,  74, 255),   // Plasma       — acid green      B8FF4A
        new Color32(221, 166,  69, 255),   // Kinetic      — brass           DDA645
        new Color32(255, 140,  66, 255),   // Missile      — orange          FF8C42
        new Color32(232, 100,  60, 255),   // Torpedo      — rust            E8643C
        new Color32(255, 192,  90, 255),   // Fighter      — amber           FFC05A
        new Color32(210, 122,  68, 255),   // Bombard      — clay            D27A44
        new Color32(224,  68, 140, 255),   // PlanetBuster — crimson pink    E0448C
        new Color32(201, 194,  90, 255),   // Supply       — olive           C9C25A
        new Color32(221, 230, 240, 255),   // Time         — pale            DDE6F0
        new Color32(255, 201,  77, 255),   // Rank         — gold            FFC94D
        new Color32(255, 224, 102, 255),   // Satisfaction — sunny yellow    FFE066
        new Color32(143, 216, 255, 255),   // Move         — pale cyan       8FD8FF
        new Color32(143, 208, 255, 255),   // Survey       — pale cyan       8FD0FF
        new Color32(143, 233, 192, 255),   // Colonize     — mint            8FE9C0
        new Color32(200, 230, 255, 255),   // Claim        — ice white       C8E6FF
        new Color32(111, 217, 143, 255),   // Terraform    — leaf green      6FD98F
        new Color32(200, 216, 232, 255),   // Home         — pale grey-blue  C8D8E8
        new Color32(255, 122, 106, 255),   // Stop         — soft red        FF7A6A
        new Color32(221, 230, 240, 255),   // Pause        — pale            DDE6F0
        new Color32(159, 232, 160, 255),   // Play         — pale green      9FE8A0
        new Color32(255, 191,  77, 255),   // Hold         — amber           FFBF4D
        new Color32(143, 208, 255, 255),   // Info         — pale cyan       8FD0FF
        new Color32(127, 216, 255, 255),   // Refit        — cyan            7FD8FF
        new Color32(255, 106,  61, 255),   // SelfDestruct — fire orange     FF6A3D
        new Color32(180, 188, 200, 255),   // Scrap        — grey            B4BCC8
        new Color32(158, 203, 255, 255),   // Ion          — electric blue   9ECBFF
        new Color32(240, 104,  64, 255),   // Geothermal   — magma red       F06840
        new Color32(150, 222, 236, 255),   // Wind         — pale sky teal   96DEEC
        new Color32(255, 178,  46, 255),   // Solar        — sun orange      FFB22E
    };

    static readonly string[] hexes = new string[Total];
    static readonly string[] tags = new string[Total];

    static ResourceIcons()
    {
        for (int i = 0; i < Total; i++)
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

    static int Idx(StatIcon s)
    {
        int i = (int)s;
        return i < 0 || i >= StatCount ? Count : Count + i;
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

    /// The same for a stat or action symbol: `<sprite name="attack">`. Cached — no allocation.
    public static string Tag(StatIcon s) => tags[Idx(s)];
    public static string SpriteName(StatIcon s) => names[Idx(s)];
    public static string Label(StatIcon s) => labels[Idx(s)];
    public static Color ColorOf(StatIcon s) => colours[Idx(s)];
    public static string HexOf(StatIcon s) => hexes[Idx(s)];

    static readonly Dictionary<(int, string), string> withCache = new Dictionary<(int, string), string>();

    /// "[icon]text", built once and cached, so a CONSTANT label can be returned from a per-frame binding
    /// (LiveSet.Button / Text) without allocating. Only for fixed label text: every distinct string is
    /// kept for the life of the game — put the tag inside the interpolation for anything with a number.
    public static string With(StatIcon s, string text) => WithAt(Idx(s), text);
    /// The same for a resource symbol.
    public static string With(ResourceKind k, string text) => WithAt(Idx(k), text);

    static string WithAt(int i, string text)
    {
        if (text == null) text = "";
        var key = (i, text);
        if (!withCache.TryGetValue(key, out string cached))
        {
            cached = tags[i] + text;
            withCache[key] = cached;
        }
        return cached;
    }

    /// The symbol for how a mounted weapon (Weaponry) delivers its damage.
    public static StatIcon For(WeaponClass c)
    {
        switch (c)
        {
            case WeaponClass.PulseLaser:
            case WeaponClass.BeamLaser: return StatIcon.Laser;
            case WeaponClass.PlasmaCannon: return StatIcon.Plasma;
            case WeaponClass.Railgun:
            case WeaponClass.Autocannon: return StatIcon.Kinetic;
            case WeaponClass.Missile: return StatIcon.Missile;
            case WeaponClass.Torpedo: return StatIcon.Torpedo;
            case WeaponClass.PointDefence: return StatIcon.PointDefense;
            default: return StatIcon.Attack;
        }
    }

    /// The symbol for a ship-designer component: its weapon kind, or what the system gives the ship.
    public static StatIcon For(ComponentDef c)
    {
        if (c == null) return StatIcon.Info;
        switch (c.kind)
        {
            case ComponentKind.Weapon:
                switch (c.family)
                {
                    case WeaponFamily.Energy: return StatIcon.Laser;
                    case WeaponFamily.Kinetic: return StatIcon.Kinetic;
                    case WeaponFamily.Explosive: return c.id == "torpedo" ? StatIcon.Torpedo : StatIcon.Missile;
                    case WeaponFamily.Hangar: return StatIcon.Fighter;
                    case WeaponFamily.PlanetBuster: return StatIcon.PlanetBuster;
                    case WeaponFamily.Bombard: return StatIcon.Bombard;
                    default: return StatIcon.Attack;
                }
            case ComponentKind.PointDefense: return StatIcon.PointDefense;
            case ComponentKind.Thruster: return StatIcon.Speed;
            case ComponentKind.Armor: return StatIcon.Armor;
            case ComponentKind.Shield: return StatIcon.Shield;
            case ComponentKind.Sensor: return StatIcon.Sensors;
            case ComponentKind.Bay: return StatIcon.Supply;
            case ComponentKind.Command: return StatIcon.Rank;
            default: return StatIcon.Info;
        }
    }

    /// The symbol for a queued ship order (deep survey is the research flask). Cached tag, no allocation.
    public static string OrderTag(OrderKind k)
    {
        switch (k)
        {
            case OrderKind.Survey: return Tag(StatIcon.Survey);
            case OrderKind.Research: return Tag(ResourceKind.Research);
            case OrderKind.Colonize: return Tag(StatIcon.Colonize);
            case OrderKind.Terraform: return Tag(StatIcon.Terraform);
            default: return Tag(StatIcon.Move);
        }
    }

    /// The symbol for a designer palette category (ComponentKind). Power uses the energy bolt.
    public static string CategoryTag(ComponentKind k)
    {
        switch (k)
        {
            case ComponentKind.Weapon: return Tag(StatIcon.Attack);
            case ComponentKind.PointDefense: return Tag(StatIcon.PointDefense);
            case ComponentKind.Power: return Tag(ResourceKind.Energy);
            case ComponentKind.Thruster: return Tag(StatIcon.Speed);
            case ComponentKind.Armor: return Tag(StatIcon.Armor);
            case ComponentKind.Shield: return Tag(StatIcon.Shield);
            case ComponentKind.Sensor: return Tag(StatIcon.Sensors);
            case ComponentKind.Bay: return Tag(StatIcon.Supply);
            case ComponentKind.Command: return Tag(StatIcon.Rank);
            default: return Tag(StatIcon.Info);
        }
    }

    public static ResourceKind Of(ResourceType t)
        => t == ResourceType.Energy ? ResourceKind.Energy : t == ResourceType.Water ? ResourceKind.Water
         : t == ResourceType.Food ? ResourceKind.Food : ResourceKind.Metal;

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

    /// The inline symbol for a survey INDEX (2026-12-14): `<sprite name="...">`, cached, no allocation.
    ///
    /// Outline: "Symbol left of number; multiples stack vertically." The per-tile index numbers on the
    /// map put this in front of each figure. Mineral, Water and Fertility read as what they find (metal,
    /// water, food — the same symbols as the index buttons' badges); the three energy indexes each get
    /// their own (Geothermal, Wind, Solar), since "energy, energy, energy" would not say which is which.
    /// Inline in the SAME label as the number on purpose: those labels are built per tile, and a sprite
    /// tag costs nothing there, where an Image per line per tile would be hundreds of extra objects.
    public static string IndexTag(SurfaceIndexKind k)
    {
        switch (k)
        {
            case SurfaceIndexKind.Geothermal: return Tag(StatIcon.Geothermal);
            case SurfaceIndexKind.Wind: return Tag(StatIcon.Wind);
            case SurfaceIndexKind.Solar: return Tag(StatIcon.Solar);
            default: return ForIndex(k, out var r) ? Tag(r) : "";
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
    ///
    /// SPECIES-AWARE (2026-12-10): the AUTHORED (metal, energy) price is shown as what the player's species
    /// pays (SpeciesCosts — a Sylvan's "[metal]15 [energy]30 [food]45"). `kind` is what is being bought.
    public static string Price(int metal, int energy) => SpeciesCosts.Tags(metal, energy, CostKind.Building);

    public static string Price(int metal, int energy, CostKind kind) => SpeciesCosts.Tags(metal, energy, kind);

    /// A RAW price with water, which is left out when zero: "[metal]40 [energy]30 [water]10". Not converted
    /// by species: what calls this (terraforming) charges these exact resources.
    public static string Price(int metal, int energy, int water)
    {
        string raw = $"{Tag(ResourceKind.Metal)}{metal} {Tag(ResourceKind.Energy)}{energy}";
        return water > 0 ? $"{raw} {Tag(ResourceKind.Water)}{water}" : raw;
    }

    /// Money coming back: "[metal]+34 [energy]+26" — as the species was charged (PlayerEconomy.Refund).
    public static string Refund(int metal, int energy) => Refund(metal, energy, CostKind.Building);

    public static string Refund(int metal, int energy, CostKind kind)
    {
        var c = SpeciesCosts.ForPlayer(metal, energy, kind);
        string s = $"{Tag(ResourceKind.Metal)}+{c.metal} {Tag(ResourceKind.Energy)}+{c.energy}";
        return c.food > 0 ? $"{s} {Tag(ResourceKind.Food)}+{c.food}" : s;
    }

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

    /// The 32x32 texture of a stat / action symbol.
    public static Texture2D TextureOf(StatIcon s)
    {
        EnsureTextures();
        return textures[Idx(s)];
    }

    /// The icon as a UI Sprite (for Image components).
    public static Sprite SpriteOf(ResourceKind k) => SpriteAt(Idx(k));

    /// A stat / action symbol as a UI Sprite.
    public static Sprite SpriteOf(StatIcon s) => SpriteAt(Idx(s));

    static Sprite SpriteAt(int i)
    {
        EnsureTextures();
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
        if (textures == null) textures = new Texture2D[Total];
        if (sprites == null) sprites = new Sprite[Total];
        if (pixels == null) pixels = new Color32[Total][];
        for (int i = 0; i < Total; i++)
        {
            if (textures[i] != null) continue;
            if (pixels[i] == null) pixels[i] = Draw(i);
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
        int rows = (Total + AtlasCols - 1) / AtlasCols;
        int aw = AtlasCols * Cell, ah = rows * Cell;
        var px = new Color32[aw * ah];   // transparent by default
        for (int i = 0; i < Total; i++)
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
        for (int i = 0; i < Total; i++)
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
    // 's' shade, 'd' deep shade, 'w' white, 'g' neutral grey, 'q' dark grey, 'k' ink (pupils, clock
    // hands), and three fixed accents: 'f' fire orange, 'y' hot yellow, 'r' red. The outline is automatic.

    static readonly Color32 OutlineCol = new Color32(12, 15, 22, 255);

    static Color32[] Draw(int index)
    {
        int ci = index < 0 || index >= Total ? 0 : index;
        string[] rows = ci < Count ? Rows((ResourceKind)ci) : StatRows((StatIcon)(ci - Count));
        Color32 c = colours[ci];
        var white = new Color32(255, 255, 255, 255);
        var black = new Color32(0, 0, 0, 255);
        Color32 hi = Color32.Lerp(c, white, 0.45f), pale = Color32.Lerp(c, white, 0.75f);
        Color32 sh = Color32.Lerp(c, black, 0.32f), deep = Color32.Lerp(c, black, 0.55f);
        var grey = new Color32(150, 156, 166, 255);
        var wh = new Color32(245, 248, 255, 255);
        var darkGrey = new Color32(96, 102, 114, 255);
        var ink = new Color32(40, 44, 54, 255);
        var fire = new Color32(255, 150, 40, 255);
        var hot = new Color32(255, 232, 96, 255);
        var red = new Color32(230, 58, 48, 255);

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
                    case 'q': col = darkGrey; break;
                    case 'k': col = ink; break;
                    case 'f': col = fire; break;
                    case 'y': col = hot; break;
                    case 'r': col = red; break;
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

    /// Minerals: a cluster of faceted crystals on a rock bed (spec 2026-12-16 §7: "a new simple, recognizable
    /// symbol" for the primary building material; it was an ingot). Lit faces left, shaded faces right.
    static readonly string[] MetalRows =
    {
        "................",
        ".......l#.......",
        "......lh#s......",
        ".....lwh##s.....",
        ".....lhh##s.....",
        ".l...lhh##s.....",
        "lhs..lhh##s.....",
        "lhs..lhh##s..#..",
        "lhs..lhh##s.##s.",
        "lhs..lhh##s.##s.",
        "lhs..lhh##s.##s.",
        "lhs..lhh##s.##s.",
        "lhs..lhh##s.##s.",
        ".qqqqqqqqqqqqqq.",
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

    static string[] StatRows(StatIcon s)
    {
        switch (s)
        {
            case StatIcon.Attack: return AttackRows;
            case StatIcon.Hull: return HullRows;
            case StatIcon.Armor: return ArmorRows;
            case StatIcon.Shield: return ShieldRows;
            case StatIcon.Speed: return SpeedRows;
            case StatIcon.Evasion: return EvasionRows;
            case StatIcon.Reach: return ReachRows;
            case StatIcon.WeaponRange: return WeaponRangeRows;
            case StatIcon.Accuracy: return AccuracyRows;
            case StatIcon.Sensors: return SensorsRows;
            case StatIcon.PointDefense: return PointDefenseRows;
            case StatIcon.Laser: return LaserRows;
            case StatIcon.Plasma: return PlasmaRows;
            case StatIcon.Kinetic: return KineticRows;
            case StatIcon.Missile: return MissileRows;
            case StatIcon.Torpedo: return TorpedoRows;
            case StatIcon.Fighter: return FighterRows;
            case StatIcon.Bombard: return BombardRows;
            case StatIcon.PlanetBuster: return PlanetBusterRows;
            case StatIcon.Supply: return SupplyRows;
            case StatIcon.Time: return TimeRows;
            case StatIcon.Rank: return RankRows;
            case StatIcon.Satisfaction: return SatisfactionRows;
            case StatIcon.Move: return MoveRows;
            case StatIcon.Survey: return SurveyRows;
            case StatIcon.Colonize: return ColonizeRows;
            case StatIcon.Claim: return ClaimRows;
            case StatIcon.Terraform: return TerraformRows;
            case StatIcon.Home: return HomeRows;
            case StatIcon.Stop: return StopRows;
            case StatIcon.Pause: return PauseRows;
            case StatIcon.Play: return PlayRows;
            case StatIcon.Hold: return HoldRows;
            case StatIcon.Info: return InfoRows;
            case StatIcon.Refit: return RefitRows;
            case StatIcon.SelfDestruct: return SelfDestructRows;
            case StatIcon.Scrap: return ScrapRows;
            case StatIcon.Ion: return IonRows;
            case StatIcon.Geothermal: return GeothermalRows;
            case StatIcon.Wind: return WindRows;
            case StatIcon.Solar: return SolarRows;
            default: return InfoRows;
        }
    }

    /// A sledge hammer: grey head, wooden handle (the colour is the handle).
    static readonly string[] LaborRows =
    {
        "................",
        "................",
        "........gw......",
        ".......gggw.....",
        "......gggggw....",
        ".......qggggw...",
        "........qggggq..",
        ".......h#qggqq..",
        "......h#s.qqq...",
        ".....h#s...q....",
        "....h#s.........",
        "...h#s..........",
        "..sss...........",
        ".ssd............",
        ".sd.............",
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

    // ---- The stat and action symbols (StatIcon) ---------------------------------------------

    /// Crossed swords.
    static readonly string[] AttackRows =
    {
        "................",
        ".lh..........hl.",
        ".hlh........hlh.",
        "..hlh......hlh..",
        "...hlh....hlh...",
        "....hlh..hlh....",
        ".....hllllh.....",
        "......llll......",
        "......hllh......",
        ".....lh..hl.....",
        "....lh....hl....",
        ".#.lh......hl.#.",
        ".##h........h##.",
        "..##........##..",
        ".s..#......#..s.",
        "ss............ss",
    };

    /// A heart.
    static readonly string[] HullRows =
    {
        "................",
        "...###....###...",
        "..############..",
        ".##ww##########.",
        ".#wh###########.",
        ".#h############.",
        ".############s#.",
        "..##########s#..",
        "...########s#...",
        "....######s#....",
        ".....####s#.....",
        "......####......",
        ".......##.......",
        "................",
        "................",
        "................",
    };

    /// A riveted armour plate.
    static readonly string[] ArmorRows =
    {
        "................",
        "................",
        "..dddddddddddd..",
        ".dhhhhhhhhhhhhd.",
        ".dhw########wsd.",
        ".dh##########sd.",
        ".dh###h######sd.",
        ".dh##h#######sd.",
        ".dh#h########sd.",
        ".dh##########sd.",
        ".dh##########sd.",
        ".dhw########wsd.",
        ".dhsssssssssssd.",
        "..dddddddddddd..",
        "................",
        "................",
    };

    /// A hollow energy shield with a shine.
    static readonly string[] ShieldRows =
    {
        "................",
        "..############..",
        "..#llllllllll#..",
        "..#lw..hlllll#..",
        "..#lw.hl...ll#..",
        "..#l.hl.....l#..",
        "..#lhl......l#..",
        "..#l........l#..",
        "..#l.......l#...",
        "...#l......l#...",
        "...#l.....l#....",
        "....#l...l#.....",
        ".....#l.l#......",
        "......#l#.......",
        ".......#........",
        "................",
    };

    /// Double chevrons.
    static readonly string[] SpeedRows =
    {
        "................",
        "................",
        ".##.....##......",
        ".h##....h##.....",
        "..h##....h##....",
        "...h##....h##...",
        "....h##....h##..",
        ".....h##....h##.",
        ".....s##....s##.",
        "....s##....s##..",
        "...s##....s##...",
        "..s##....s##....",
        ".s##....s##.....",
        ".##.....##......",
        "................",
        "................",
    };

    /// An arc hopping over a shot.
    static readonly string[] EvasionRows =
    {
        "................",
        "................",
        ".....######.....",
        "...##hhhhhh##...",
        "..#hh......hh#..",
        ".#h.........h#..",
        ".#h.......######",
        ".#h........####.",
        ".#h.........##..",
        "................",
        "................",
        "..ffffrrw.......",
        "................",
        "................",
        "................",
        "................",
    };

    /// A map pin at the end of a dotted route.
    static readonly string[] ReachRows =
    {
        "................",
        ".........####...",
        "........#hhhh#..",
        ".......#hhddh##.",
        ".......#hdddd##.",
        ".......#hhdd###.",
        "........######..",
        ".........####...",
        "..........##....",
        "..........#.....",
        "................",
        ".......##.......",
        "....##..........",
        ".##.............",
        "................",
        "................",
    };

    /// A span: two end bars and a double-headed arrow.
    static readonly string[] WeaponRangeRows =
    {
        "................",
        "................",
        "................",
        ".#............#.",
        ".#............#.",
        ".#..#......#..#.",
        ".#.##......##.#.",
        ".############h#.",
        ".############s#.",
        ".#.##......##.#.",
        ".#..#......#..#.",
        ".#............#.",
        ".#............#.",
        "................",
        "................",
        "................",
    };

    /// A crosshair.
    static readonly string[] AccuracyRows =
    {
        ".......##.......",
        ".....######.....",
        "...##..##..##...",
        "..#....##....#..",
        "..#..........#..",
        ".#............#.",
        ".#............#.",
        "###....##....###",
        "###....##....###",
        ".#............#.",
        ".#............#.",
        "..#..........#..",
        "..#....##....#..",
        "...##..##..##...",
        ".....######.....",
        ".......##.......",
    };

    /// An eye.
    static readonly string[] SensorsRows =
    {
        "................",
        "................",
        "................",
        ".....######.....",
        "...##llllll##...",
        "..#lll####lll#..",
        ".#ll##kkkk##ll#.",
        "#ll##kkwkkk##ll#",
        "#ll##kkkkkk##ll#",
        ".#ll##kkkk##ll#.",
        "..#lll####lll#..",
        "...##llllll##...",
        ".....######.....",
        "................",
        "................",
        "................",
    };

    /// A turret throwing a flak burst.
    static readonly string[] PointDefenseRows =
    {
        "...........y....",
        "........y..y..y.",
        ".........yyyyy..",
        "........yyywyyy.",
        ".........yyyyy..",
        "........y..y..y.",
        "...........y....",
        "........hh......",
        ".......hh.......",
        "......hh........",
        ".....####.......",
        "....#hhhh#......",
        "...#hhhhhh#.....",
        "..##########....",
        "..ssssssssss....",
        "................",
    };

    /// An emitter firing a beam.
    static readonly string[] LaserRows =
    {
        "................",
        "..............w.",
        ".............wl.",
        "............wlh.",
        "...........wlh..",
        "..........wlh...",
        ".........wlh....",
        "........wlh.....",
        ".......wlh......",
        "..gg..wlh.......",
        ".ggggwlh........",
        ".gwgggh.........",
        ".gggggg.........",
        ".ssgggs.........",
        "..ssss..........",
        "................",
    };

    /// A plasma bolt with its trail.
    static readonly string[] PlasmaRows =
    {
        "................",
        "................",
        "..........###...",
        ".........#lll#..",
        "........#lwwll#.",
        "......h.#lwwll#.",
        "....hh##.#lll#..",
        "..hh##....###...",
        "...hh...........",
        ".h##............",
        "................",
        "................",
        "................",
        "................",
        "................",
        "................",
    };

    /// A cannon shell.
    static readonly string[] KineticRows =
    {
        "................",
        ".......##.......",
        "......#hh#......",
        "......#h##......",
        ".....#h###s.....",
        ".....#h###s.....",
        ".....gwgggs.....",
        ".....#h###s.....",
        ".....#h###s.....",
        ".....#h###s.....",
        ".....#h###s.....",
        ".....#h###s.....",
        "....dddddddd....",
        "....#h#####s....",
        "....ssssssss....",
        "................",
    };

    /// A missile on its exhaust.
    static readonly string[] MissileRows =
    {
        "................",
        "............ww..",
        "...........w#h..",
        "..........#h#s..",
        ".........#h#s...",
        "....##..#h#s....",
        "....#h##h#s.....",
        ".....##h#s......",
        "......#h#s##....",
        ".....#h#s.#s....",
        "....yfs#..s#....",
        "...yff..........",
        "..yyf...........",
        "..yy............",
        "................",
        "................",
    };

    /// A torpedo with tail fins.
    static readonly string[] TorpedoRows =
    {
        "................",
        "................",
        "................",
        "..##............",
        "..###...........",
        "...###########..",
        ".gg#hhhhhhyhhh#.",
        ".gg#######y####.",
        ".gg#######y###s.",
        "...sssssssssss..",
        "..###...........",
        "..##............",
        "................",
        "................",
        "................",
        "................",
    };

    /// A delta-wing fighter.
    static readonly string[] FighterRows =
    {
        "................",
        ".......##.......",
        ".......##.......",
        "......#hh#......",
        "......#hh#......",
        ".....##hh##.....",
        "....###hh###....",
        "...####hh####...",
        "..#####hh#####..",
        ".######hh######.",
        "#######hh#######",
        "....###hh###....",
        "....###dd###....",
        "...####dd####...",
        "...ff..yy..ff...",
        "................",
    };

    /// A bomb dropping onto the ground.
    static readonly string[] BombardRows =
    {
        "................",
        ".......#........",
        "......###.......",
        ".......#........",
        ".....#####......",
        "....#hh####.....",
        "...#hw#####s....",
        "...#h######s....",
        "...#h######s....",
        "....#######s....",
        ".....#####s.....",
        "......sss.......",
        "..y...f.f...y...",
        ".gggg.yfy.gggg..",
        "gggggggggggggggg",
        "................",
    };

    /// A world split by a glowing crack.
    static readonly string[] PlanetBusterRows =
    {
        "................",
        "..........##.y..",
        ".y...hhhy####...",
        "....wh#yf#####..",
        "...w###yff#####.",
        "..hh####yff####.",
        "..h######y#####s",
        ".hh#####y#####ss",
        ".hh####yf####sss",
        ".hh####yff##sss.",
        "..h#####yffssss.",
        "..hh#####yssss..",
        "...h####yssss...",
        "....hh#yfsss....",
        ".....hhyf....f..",
        "................",
    };

    /// A jerry can.
    static readonly string[] SupplyRows =
    {
        "................",
        "......ggg.......",
        ".....g...g......",
        ".....g...g......",
        "...##########...",
        "..#hhhhhhhhh#s..",
        "..#h##d##d##ss..",
        "..#h#d##d###ss..",
        "..#hd##d####ss..",
        "..#h##d##d##ss..",
        "..#h#d##d###ss..",
        "..#hd##d####ss..",
        "..#h########ss..",
        "...ssssssssss...",
        "................",
        "................",
    };

    /// A clock.
    static readonly string[] TimeRows =
    {
        "................",
        ".....######.....",
        "...##llllll##...",
        "..#llllkllll##..",
        "..#llllkllllls..",
        ".#lllllklllllls.",
        ".#lllllklllllls.",
        ".#lllllkkkkklls.",
        ".#llllllllllls..",
        ".#lllllllllllls.",
        "..#lllllllllls..",
        "..s#lllllllls...",
        "...sss####ss....",
        ".....ssssss.....",
        "................",
        "................",
    };

    /// A star.
    static readonly string[] RankRows =
    {
        "................",
        ".......##.......",
        "......####......",
        "......#hh#......",
        ".....##hh##.....",
        "######hwwh######",
        ".#####hhhh#####.",
        "..####hhhh####..",
        "...###h##h###...",
        "...####hh####...",
        "..####s##s####..",
        "..###s....s###..",
        ".###s......s###.",
        ".##s........s##.",
        "................",
        "................",
    };

    /// A smiling face.
    static readonly string[] SatisfactionRows =
    {
        "................",
        ".....######.....",
        "...##hhhhh###...",
        "..#hhw######s#..",
        "..#hw#######s#..",
        ".#h##kk##kk##s#.",
        ".#h##kk##kk##s#.",
        ".#h##########s#.",
        ".#h#k######k#s#.",
        ".#h##k####k##s#.",
        "..#h##kkkk##s#..",
        "..#hh######ss#..",
        "...##sssssss#...",
        ".....######.....",
        "................",
        "................",
    };

    /// An arrow.
    static readonly string[] MoveRows =
    {
        "................",
        "................",
        "................",
        ".........#......",
        ".........##.....",
        ".........#h#....",
        "..########hh#...",
        "..#hhhhhhhhhw#..",
        "..#hhhhhhhhh#s..",
        "..#########h#s..",
        ".........#h#s...",
        ".........##s....",
        ".........#s.....",
        "................",
        "................",
        "................",
    };

    /// A magnifying glass.
    static readonly string[] SurveyRows =
    {
        "................",
        "....######......",
        "...#lllll##.....",
        "..#lwwllll##....",
        ".#lwllllllll#...",
        ".#llllllllll#...",
        ".#llllllllll#...",
        ".#llllllllll#...",
        "..#llllllll#s...",
        "...#llllll#ss...",
        "....######ssss..",
        "..........ssggg.",
        "...........gggg.",
        "............ggg.",
        "................",
        "................",
    };

    /// A colony dome with its pennant.
    static readonly string[] ColonizeRows =
    {
        "................",
        ".......g........",
        ".......gww......",
        ".......g#ww.....",
        ".......g........",
        ".....######.....",
        "...##llllll##...",
        "..#llwlllllll#..",
        "..#lwlll#llll#..",
        ".#llllll#lllll#.",
        ".#ll#lllllll#l#.",
        ".##############.",
        ".#hhhhhhhhhhhh#.",
        "..ssssssssssss..",
        "................",
        "................",
    };

    /// A flag.
    static readonly string[] ClaimRows =
    {
        "................",
        "...g............",
        "...g#######.....",
        "...g#hhhhh##....",
        "...g#hhhh##.....",
        "...g#hhh##......",
        "...g#hhhh##.....",
        "...g#hhhhh##....",
        "...g#######.....",
        "...g............",
        "...g............",
        "...g............",
        "..ggg...........",
        ".ggggg..........",
        "................",
        "................",
    };

    /// A globe with continents.
    static readonly string[] TerraformRows =
    {
        "................",
        ".....######.....",
        "...##ss##sss##..",
        "..#hw##ss#sss##.",
        "..#h####sssss#..",
        ".#hh#####sss###.",
        ".#h####ssss####.",
        ".#ss###ssss####.",
        ".#sss##sss#####.",
        ".#ssss##ss####s.",
        "..#sss####sss#..",
        "..#ss#####ssss..",
        "...##sssss#ss...",
        ".....######.....",
        "................",
        "................",
    };

    /// A house.
    static readonly string[] HomeRows =
    {
        "................",
        ".......##.......",
        "......####......",
        ".....##hh##.....",
        "....##hhhh##....",
        "...##hhhhhh##...",
        "..##hhhhhhhh##..",
        ".#############s.",
        "...#hhhhhhhh#...",
        "...#hhh##hhh#...",
        "...#hhhddhhh#...",
        "...#hhhddhhh#...",
        "...#hhhddhhh#...",
        "...##########...",
        "................",
        "................",
    };

    /// A stop square.
    static readonly string[] StopRows =
    {
        "................",
        "................",
        "................",
        "...##########...",
        "...#hhhhhhhh#...",
        "...#hw######s...",
        "...#h#######s...",
        "...#h#######s...",
        "...#h#######s...",
        "...#h#######s...",
        "...#h#######s...",
        "...#h#######s...",
        "...#sssssssss...",
        "................",
        "................",
        "................",
    };

    /// Pause bars.
    static readonly string[] PauseRows =
    {
        "................",
        "................",
        "................",
        "....###..###....",
        "....#h#..#h#....",
        "....#hs..#hs....",
        "....#hs..#hs....",
        "....#hs..#hs....",
        "....#hs..#hs....",
        "....#hs..#hs....",
        "....#hs..#hs....",
        "....#hs..#hs....",
        "....sss..sss....",
        "................",
        "................",
        "................",
    };

    /// A play triangle.
    static readonly string[] PlayRows =
    {
        "................",
        "................",
        "................",
        "....##..........",
        "....#h##........",
        "....#hhh##......",
        "....#hhhhh##....",
        "....#hhhhhhh##..",
        "....#hhhhhhss#..",
        "....#hhhhss##...",
        "....#hhss##.....",
        "....#ss##.......",
        "....s##.........",
        "................",
        "................",
        "................",
    };

    /// An anchor.
    static readonly string[] HoldRows =
    {
        "................",
        ".......##.......",
        "......#..#......",
        "......#..#......",
        ".......##.......",
        ".......##.......",
        "....########....",
        ".......##.......",
        ".......##.......",
        ".#.....##.....#.",
        ".##....##....##.",
        "..##...##...##..",
        "...###.##.###...",
        ".....######.....",
        "................",
        "................",
    };

    /// An "i" in a circle.
    static readonly string[] InfoRows =
    {
        "................",
        ".....######.....",
        "...##hhhhhh##...",
        "..#hhhhwwhhhh#..",
        "..#hhhhwwhhhh#..",
        ".#hhhhhhhhhhhh#.",
        ".#hhhhwwwhhhhs#.",
        ".#hhhhhwwhhhhs#.",
        ".#hhhhhwwhhhhs#.",
        ".#hhhhhwwhhhhs#.",
        "..#hhhwwwwhhs#..",
        "..#hhhhhhhhss#..",
        "...##ssssss##...",
        ".....######.....",
        "................",
        "................",
    };

    /// An upgrade arrow.
    static readonly string[] RefitRows =
    {
        "................",
        ".......##.......",
        "......#hh#......",
        ".....#hhhh#.....",
        "....#hhwhhh#....",
        "...#hhhhhhhh#...",
        "..######hh######",
        ".......#hh#s....",
        ".......#hh#s....",
        ".......#hh#s....",
        ".......#hh#s....",
        "................",
        "...##########...",
        "...#hhhhhhhh#s..",
        "...sssssssssss..",
        "................",
    };

    /// An explosion.
    static readonly string[] SelfDestructRows =
    {
        "................",
        ".......#........",
        "..#....#....#...",
        "...#..###..#....",
        "....#######.....",
        "..###ffffff##...",
        "...#ffyyyyf#....",
        ".###fywwwyf###..",
        "...#fyywyyf#....",
        "..##ffyyyff##...",
        "....#ffffff#....",
        "...#.#####.#....",
        "..#....#....#...",
        ".......#........",
        "................",
        "................",
    };

    /// A crackling bolt with sparks: Ionized (Ion Cannon, 2026-12-09).
    static readonly string[] IonRows =
    {
        "................",
        "........##h.....",
        ".......##h......",
        "..w...##h....w..",
        "......#h........",
        ".....##hhhh.....",
        "....#######.....",
        ".......##s......",
        "......##s.......",
        ".l...##s.....l..",
        ".....#s.........",
        "....#s..........",
        "...#s...........",
        "..ws.......w....",
        "................",
        "................",
    };

    // ---- The three energy indexes (2026-12-14) — see IndexTag ----

    /// Fire and steam rising from a crack in the rock: Geothermal.
    static readonly string[] GeothermalRows =
    {
        "................",
        "......l..l......",
        ".....l..l.......",
        "......l..l......",
        ".......ll.......",
        "......yffy......",
        ".....yfyyfy.....",
        ".....fyhhyf.....",
        "......fyyf......",
        "..####.ff.####..",
        ".#hh##s..s##hh#.",
        ".#####s..s#####.",
        ".ssssss..ssssss.",
        "..dddddddddddd..",
        "................",
        "................",
    };

    /// Three gusts with curled ends: Wind.
    static readonly string[] WindRows =
    {
        "................",
        "..........###...",
        ".........#...#..",
        ".............#..",
        "..##########h...",
        "................",
        "............##..",
        ".#############h.",
        "................",
        "...#########h...",
        "............#...",
        "........#..#....",
        ".........##.....",
        "................",
        "................",
        "................",
    };

    /// A sun disc with eight rays: Solar.
    static readonly string[] SolarRows =
    {
        "................",
        ".......##.......",
        "..#....##....#..",
        "...#........#...",
        "......####......",
        ".....#hhhh#.....",
        "....#hhllhh#....",
        ".##.#hllllh#.##.",
        ".##.#hllllh#.##.",
        "....#hhllhh#....",
        ".....#hhhh#.....",
        "......####......",
        "...#........#...",
        "..#....##....#..",
        ".......##.......",
        "................",
    };

    /// A bin.
    static readonly string[] ScrapRows =
    {
        "................",
        "......####......",
        "..############..",
        "..ssssssssssss..",
        "...#h#h##h#h#...",
        "...#h#h##h#h#...",
        "...#h#h##h#h#...",
        "...#h#h##h#h#...",
        "...#h#h##h#h#...",
        "...#h#h##h#h#...",
        "...#h#h##h#h#...",
        "...#h#h##h#h#...",
        "....########....",
        "................",
        "................",
        "................",
    };
}
