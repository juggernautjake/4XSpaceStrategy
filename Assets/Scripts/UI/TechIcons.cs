using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// TECH ICONS (2026-12-09) — one procedurally drawn emblem per technology, plus the tree's UI art.
//
// Nothing is hand-drawn per tech: every icon is DERIVED from the tech's data, so a technology added to
// TechContent tomorrow gets a fitting icon with no art work. The grammar:
//
//   * THEME GLYPH — the tech's name is matched against keyword Rules (first hit wins; then the branch's
//     Fallback). Weapons, shields, armour, hulls, thrusters, FTL kinds, reactors, sensors, labs, chips,
//     mining, gears, docks, roads, crates, trade, civic, planets, water, life, stellar works, doctrines,
//     precursor runes, rare crystals, FTL fields, species emblems, Sigil, "?"… ~66 glyphs, ONE colour each (Hex).
//   * FRAME = the pool and the tier: the emblem's plate and lit rim take the POOL colour (Physics blue,
//     Society green, Engineering orange); its shape is the TIER — circle (1), hexagon (2), octagon (3).
//     Deep techs (depth >= 4 / >= 7 in the prerequisite graph) gain one / two inner frame rings.
//   * CHAIN LEVEL — "Sensors I..IV" (a Roman suffix) or a run of same-glyph prerequisites (Corvette ->
//     ... -> Titan hulls) gives level L. Every level past 1 adds a diamond pip on the rim (up to 6), L>=2
//     a halo behind the glyph, L>=3 a ring of rays (longer at L>=5), and the glyph grows a little — so a
//     chain visibly shares its glyph and escalates.
//   * ECHO BADGE — a child whose first differently-themed prerequisite exists wears that parent's glyph
//     in a small top-right badge (Nuclear Thermal Rockets = thruster + reactor badge; War Doctrine =
//     banner + armour badge). Without one, a keyword modifier may supply it (antimatter, fusion, xeno…).
//
// Drawing: signed-distance shapes (circles, capsules, rounded boxes, polygons, arcs, ellipse rings) with
// add / cut / clip CSG, rasterised analytically anti-aliased — a dark outline, a vertical gradient with a
// bevel, a pale accent layer, then the rim lit from the upper left. 64x64, mip-mapped, cached forever.
//
// Cost: a few hundred microseconds per icon, made LAZILY — Get() queues, Pump(ms) draws within a time
// budget per frame (the research window pumps ~3 ms/frame while icons are missing).
//
// KEEP IN STEP WITH tools/tech-icons-preview.mjs: it is a line-for-line JS mirror used to render a
// preview sheet of every tech without Unity (`node tools/tech-icons-preview.mjs out.png`).
// ============================================================================================
public static class TechIcons
{
    public const int Size = 64;

    public enum Glyph
    {
        Kinetic, Missile, Beam, PlanetCrack, Shield, Armor, Reticle, Hull, Fleet, Hangar, Thruster, Warp, Jump,
        Wormhole, Fling, Lane, Reactor, Pylon, Flame, Sensor, Drone, Atom, Flask, Chip, Collider, Burst, Pickaxe,
        Ingot, Gear, Dock, Station, Wrench, Reach, Chevrons, Network, Road, Crate, Trade, Civic, City, Planet,
        Droplet, Leaf, Thermometer, Sun, Magnet, Rotation, Moon, Strata, Comet, Shell, Mirror, Desert, Helix,
        Banner, Rune, Cloak, Crystal,
        // 2026-12-10 (tech tree v2, phase A6): the FTL-tier field, the species emblems (Terran Sol, Aquarii
        // Wave, Pyrothian Magma, Cryithn Snowflake, Sylvan Tree), the mystery "?" and the precursor Sigil.
        Ftl, Wave, Magma, Snowflake, Tree, Sol, Question, Sigil,
        None
    }

    // One signature colour per glyph, in enum order.
    static readonly string[] Hex =
    {
        "F2C14E", "FF6B4A", "FF5C9A", "FF7A4A", "4DE3FF", "B8C9DA", "FFD84A", "9CD3FF", "9CD3FF", "9CD3FF", "FF9B3D",
        "B58CFF", "B58CFF", "B58CFF", "B58CFF", "B58CFF", "FFE04A", "F2C23A", "FF7F3A", "5CE6C8", "5CE6C8", "C9A2FF",
        "C9A2FF", "7FE3FF", "C9A2FF", "FFB04A", "D7A46A", "C8D2DC", "FF9A4A", "FFB86A", "9CD3FF", "D0DAE4", "FFC35A",
        "FFC35A", "6EE29A", "9EDB7A", "D3A066", "FFD27A", "FFA6CF", "FFA6CF", "74DB5A", "52B8FF", "7EE05A", "FF8A6A",
        "FFD24A", "7FB8FF", "8FD8FF", "D8DEE8", "D2A070", "9FE8FF", "A8C8FF", "FFE58A", "E8B070", "8AF0B0", "FF6A6A",
        "EACB6E", "B07CFF", "D98CFF",
        "B58CFF", "3FD8E8", "FF6A2E", "CFEFFF", "4FCB6A", "FFC94A", "E8E0FF", "FFE9A8",
        "FFFFFF"
    };

    // Keyword -> glyph, matched against the lower-case NAME in this order (first hit wins).
    // 2026-12-10 (phase A6): FTL and precursor rules now come BEFORE " drive" (Jump / Warp Drive and Precursor
    // Drives are no longer rocket nozzles), and rules for the v2 techs, the planned civ techs (§2.4, A4) and
    // secret techs (§2.3, A5) are in place, so those get the right icon the moment they are added.
    static readonly (string k, Glyph g)[] Rules =
    {
        ("leviathan", Glyph.Hangar), ("flight-deck", Glyph.Hangar), ("hangar", Glyph.Hangar), ("fleet logistics", Glyph.Fleet),
        ("grown hull", Glyph.Tree), ("self-sufficient", Glyph.Leaf), ("lumen", Glyph.Shield),
        ("armor", Glyph.Armor), ("armour", Glyph.Armor), ("plating", Glyph.Armor), ("carapace", Glyph.Armor),
        ("point-defen", Glyph.Reticle), ("point defen", Glyph.Reticle), ("flak", Glyph.Reticle), ("tracking", Glyph.Reticle),
        ("shield", Glyph.Shield), ("deflector", Glyph.Shield), ("barrier", Glyph.Shield),
        ("planetcracker", Glyph.PlanetCrack), ("bombard", Glyph.PlanetCrack),
        ("missile", Glyph.Missile), ("torpedo", Glyph.Missile), ("warhead", Glyph.Missile), ("seed-pod", Glyph.Missile),
        ("laser", Glyph.Beam), ("ion cannon", Glyph.Beam), ("plasma cannon", Glyph.Beam), ("resonance cannon", Glyph.Beam),
        ("xeno-derived", Glyph.Beam),
        ("gauss", Glyph.Kinetic), ("coilgun", Glyph.Kinetic), ("autocannon", Glyph.Kinetic), ("ballistic", Glyph.Kinetic),
        ("railgun", Glyph.Kinetic), ("penetrator", Glyph.Kinetic), ("depleted", Glyph.Kinetic),
        ("hull", Glyph.Hull),
        ("thruster", Glyph.Thruster), ("rocket", Glyph.Thruster), ("photon sail", Glyph.Thruster),
        ("ftl", Glyph.Ftl), ("warp field", Glyph.Ftl), ("miniaturis", Glyph.Ftl), ("jump coil", Glyph.Ftl), ("threshold", Glyph.Ftl),
        ("jump", Glyph.Jump), ("wormhole", Glyph.Wormhole), ("event horizon", Glyph.Wormhole), ("fling", Glyph.Fling),
        ("hyperlane", Glyph.Lane), ("long dark", Glyph.Lane), ("warp", Glyph.Warp),
        ("precursor", Glyph.Rune),
        (" drive", Glyph.Thruster),
        ("heart of the vael", Glyph.Sigil), ("vael glass", Glyph.Sensor), ("silent running", Glyph.Cloak),
        ("sunken choir", Glyph.Wave), ("tidal", Glyph.Wave), ("ashen court", Glyph.Magma), ("forge rite", Glyph.Magma),
        ("pale synod", Glyph.Snowflake), ("lattice", Glyph.Crystal), ("automata", Glyph.Gear), ("toolkit", Glyph.Wrench),
        ("monolith resonance", Glyph.Rune), ("signal", Glyph.Sensor), ("bloom", Glyph.Leaf), ("seismic", Glyph.Strata),
        ("buried architecture", Glyph.Gear),
        ("canopy", Glyph.Tree), ("root network", Glyph.Network), ("spore", Glyph.Leaf), ("gaian", Glyph.Planet),
        ("kelp", Glyph.Leaf), ("echo-location", Glyph.Sensor), ("pelagic", Glyph.Droplet), ("brood", Glyph.Helix),
        ("reclamation", Glyph.Droplet), ("dome", Glyph.Shell), ("scientific method", Glyph.Flask), ("vertical cit", Glyph.City),
        ("command", Glyph.Fleet), ("directorate", Glyph.Civic), ("vent mining", Glyph.Flame), ("habitat", Glyph.Planet),
        ("crystal lens", Glyph.Sensor), ("lens", Glyph.Sensor), ("burrow", Glyph.Strata), ("memory", Glyph.Civic),
        ("long count", Glyph.Chip), ("elder lore", Glyph.Rune), ("superconduct", Glyph.Reactor),
        ("census", Glyph.City), ("broadcast", Glyph.Sensor), ("freight", Glyph.Trade), ("containment", Glyph.Reactor),
        ("cartograph", Glyph.Sensor), ("science module", Glyph.Sensor),
        ("transmission", Glyph.Pylon), ("switchyard", Glyph.Pylon),
        ("reactor", Glyph.Reactor), ("fission", Glyph.Reactor), ("fusion", Glyph.Reactor), ("zero point", Glyph.Reactor),
        ("survey drone", Glyph.Drone), ("sensor", Glyph.Sensor), ("scanner", Glyph.Sensor), ("array", Glyph.Sensor),
        ("geothermal", Glyph.Flame), ("support reach", Glyph.Reach), ("support efficiency", Glyph.Chevrons),
        ("irrigation", Glyph.Droplet), ("hydrosphere", Glyph.Droplet), ("comet", Glyph.Comet), ("desiccation", Glyph.Desert),
        ("climate", Glyph.Thermometer), ("ecopoiesis", Glyph.Leaf), ("ecoforming", Glyph.Leaf), ("life support", Glyph.Leaf),
        ("xeno-adapt", Glyph.Helix), ("cargo", Glyph.Trade), ("trade", Glyph.Trade), ("stellar", Glyph.Sun), ("solar", Glyph.Mirror),
        ("magnetospher", Glyph.Magnet), ("rotational", Glyph.Rotation), ("moon", Glyph.Moon), ("crust", Glyph.Strata),
        ("deep core", Glyph.Strata), ("shellworld", Glyph.Shell), ("atmospher", Glyph.Planet), ("remodel", Glyph.Planet),
        ("worldshaping", Glyph.Banner),
        ("doctrine", Glyph.Banner), ("mobilization", Glyph.Banner), ("unified theory", Glyph.Banner), ("frontier", Glyph.Banner),
        ("post-scarcity", Glyph.Banner),
        ("xenoarch", Glyph.Rune), ("cloak", Glyph.Cloak),
        ("accelerator", Glyph.Collider), ("proving", Glyph.Burst),
        ("computing", Glyph.Chip), ("cognition", Glyph.Chip), ("think-tank", Glyph.Chip),
        ("exotic", Glyph.Atom), ("laborator", Glyph.Flask), ("research", Glyph.Flask), ("science", Glyph.Flask),
        ("mining", Glyph.Pickaxe), ("materials", Glyph.Ingot), ("refiner", Glyph.Ingot),
        ("damage control", Glyph.Wrench), ("repair", Glyph.Wrench),
        ("orbital construction", Glyph.Station), ("shipyard", Glyph.Dock), ("slipway", Glyph.Dock), ("drydock", Glyph.Dock),
        ("foundry", Glyph.Dock),
        ("construction", Glyph.Gear), ("factory", Glyph.Gear), ("fabricat", Glyph.Gear), ("assembly", Glyph.Gear),
        ("road", Glyph.Road), ("storage", Glyph.Crate),
        ("logistics", Glyph.Network), ("administration", Glyph.Civic), ("institute", Glyph.Civic), ("charter", Glyph.City),
        ("urban", Glyph.City),
        ("crystal", Glyph.Crystal), ("xeno", Glyph.Helix),
    };

    // Named badges (2026-12-10, phase A6): checked after Tech.badge and BEFORE the species emblem and the
    // prerequisite echo, so twins that would otherwise look alike differ, and each doctrine wears its own
    // emblem (War = shells, Science = flask, Exploration = sensor, Expansion = planet, Prosperity = trade).
    static readonly (string k, Glyph g)[] BadgeRules =
    {
        ("war doctrine", Glyph.Kinetic), ("total-war", Glyph.Kinetic), ("science doctrine", Glyph.Flask),
        ("unified theory", Glyph.Flask), ("exploration doctrine", Glyph.Sensor), ("boundless frontier", Glyph.Sensor),
        ("expansion doctrine", Glyph.Planet), ("worldshaping", Glyph.Planet), ("prosperity doctrine", Glyph.Trade),
        ("post-scarcity", Glyph.Trade),
        ("railgun", Glyph.Magnet), ("gauss", Glyph.Magnet), ("penetrator", Glyph.Armor), ("depleted", Glyph.Atom),
        ("swarm missile", Glyph.Fleet), ("assembly swarm", Glyph.Drone), ("nanofab", Glyph.Chip),
        ("flak", Glyph.Burst), ("defense cannon", Glyph.Kinetic),
        ("ion cannon", Glyph.Reactor), ("x-ray", Glyph.Atom), ("plasma", Glyph.Flame), ("xeno-derived", Glyph.Rune),
        ("hardened plating", Glyph.Ingot), ("phased sensor", Glyph.Chip), ("deep space array", Glyph.Planet),
        ("nuclear thermal", Glyph.Atom), ("long-haul", Glyph.Comet), ("self-sufficient", Glyph.Hull),
        ("stellar cartograph", Glyph.Sun), ("containment", Glyph.Magnet), ("science module", Glyph.Flask),
        ("research wing", Glyph.Civic), ("institute", Glyph.Flask), ("administration", Glyph.Planet),
        ("census", Glyph.Chip), ("broadcast", Glyph.City),
        ("precursor alloy", Glyph.Ingot), ("precursor drive", Glyph.Thruster), ("precursor ecoforming", Glyph.Leaf),
        ("ascendancy", Glyph.Sigil),
        ("crystal lens", Glyph.Crystal), ("resonance cannon", Glyph.Crystal), ("photon sail", Glyph.Sun), ("seed-pod", Glyph.Leaf),
        ("heart of the vael", Glyph.Reactor), ("vael", Glyph.Sigil), ("threshold", Glyph.Sigil), ("sunken choir", Glyph.Sigil),
        ("ashen court", Glyph.Sigil), ("pale synod", Glyph.Sigil), ("lattice kings", Glyph.Sigil), ("iron prophets", Glyph.Sigil),
        ("first builders", Glyph.Sigil), ("event horizon", Glyph.Moon), ("corona", Glyph.Sun), ("silent running", Glyph.Hull),
        ("long dark", Glyph.Moon), ("signal", Glyph.Planet), ("bloom", Glyph.Helix), ("cometary chem", Glyph.Flask),
        ("seismic", Glyph.Sensor), ("buried architecture", Glyph.Strata),
    };

    /// The species emblem a civ tech (Tech.species, §2.4) wears as its badge: SpeciesDatabase order.
    public static Glyph SpeciesGlyph(int species)
    {
        switch (species)
        {
            case 0: return Glyph.Sol;
            case 1: return Glyph.Wave;
            case 2: return Glyph.Magma;
            case 3: return Glyph.Snowflake;
            case 4: return Glyph.Tree;
            default: return Glyph.None;
        }
    }

    /// Tech.icon / Tech.badge: a Glyph name (case-insensitive). Unknown or empty = no override.
    static bool TryGlyph(string name, out Glyph g)
    {
        g = Glyph.None;
        if (string.IsNullOrEmpty(name)) return false;
        return System.Enum.TryParse(name, true, out g) && System.Enum.IsDefined(typeof(Glyph), g);
    }

    /// Node-data helper: `.WithIcon("Magma")`, `.WithIcon("Beam", "Rune")`, `.WithIcon(null, "None")` (no badge).
    public static Tech WithIcon(this Tech t, string glyph, string badge = null)
    {
        if (t == null) return t;
        t.icon = glyph; t.badge = badge;
        return t;
    }

    // Badge modifiers, used when no differently-themed prerequisite supplies a badge.
    static readonly (string k, Glyph g)[] Modifiers =
    {
        ("antimatter", Glyph.Atom), ("fusion", Glyph.Sun), ("zero point", Glyph.Wormhole), ("zpe", Glyph.Wormhole),
        ("plasma", Glyph.Flame), ("quantum", Glyph.Atom), ("nano", Glyph.Chip), ("robotic", Glyph.Chip),
        ("crystal", Glyph.Crystal), ("living", Glyph.Leaf), ("lumen", Glyph.Sun), ("monolith", Glyph.Strata),
        ("xeno", Glyph.Helix), ("gravit", Glyph.Moon), ("reactive", Glyph.Burst), ("ablative", Glyph.Flame),
        ("spaced", Glyph.Strata), ("shaped", Glyph.Burst), ("focused", Glyph.Reticle), ("harmonic", Glyph.Sensor),
        ("parallel", Glyph.Fleet), ("distributed", Glyph.Network), ("modular", Glyph.Chip), ("autonomous", Glyph.Chip),
        ("electro", Glyph.Reactor), ("nuclear", Glyph.Atom), (" ion", Glyph.Beam), ("self-sufficient", Glyph.Leaf),
        ("long-range", Glyph.Sensor), ("improved", Glyph.Chevrons),
    };

    static Glyph Fallback(TechBranch b)
    {
        switch (b)
        {
            case TechBranch.Foundations: return Glyph.Ingot;
            case TechBranch.Warfare: return Glyph.Kinetic;
            case TechBranch.Science: return Glyph.Atom;
            case TechBranch.Expansion: return Glyph.Planet;
            case TechBranch.Exploration: return Glyph.Sensor;
            case TechBranch.Industry: return Glyph.Gear;
            case TechBranch.Doctrine: return Glyph.Banner;
            case TechBranch.Ancients: return Glyph.Rune;
            case TechBranch.Logistics: return Glyph.Network;
            case TechBranch.Hulls: return Glyph.Hull;
            case TechBranch.Weapons: return Glyph.Kinetic;
            case TechBranch.Defense: return Glyph.Armor;
            case TechBranch.Propulsion: return Glyph.Thruster;
            case TechBranch.Power: return Glyph.Reactor;
            case TechBranch.Sensors: return Glyph.Sensor;
            case TechBranch.Hidden: return Glyph.Crystal;
            default: return Glyph.Atom;
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Facts derived from the tree (memoised by id; the tech list never changes after TechDatabase builds)
    // ---------------------------------------------------------------------------------------------
    static readonly Dictionary<string, Glyph> glyphMemo = new Dictionary<string, Glyph>();
    static readonly Dictionary<string, int> levelMemo = new Dictionary<string, int>();
    static readonly Dictionary<string, int> depthMemo = new Dictionary<string, int>();

    public static Glyph GlyphOf(Tech t)
    {
        if (t == null) return Glyph.None;
        if (glyphMemo.TryGetValue(t.id, out var known)) return known;
        Glyph found;
        if (!TryGlyph(t.icon, out found) || found == Glyph.None)
        {
            string n = (t.name ?? "").ToLowerInvariant();
            found = Fallback(t.branch);
            foreach (var r in Rules)
                if (n.Contains(r.k)) { found = r.g; break; }
        }
        glyphMemo[t.id] = found;
        return found;
    }

    public static Color ColorOf(Glyph g)
    {
        int i = Mathf.Clamp((int)g, 0, Hex.Length - 1);
        return ColorUtility.TryParseHtmlString("#" + Hex[i], out var c) ? c : Color.white;
    }

    public static Color ColorOf(Tech t) => ColorOf(GlyphOf(t));

    static int RomanSuffix(string name)
    {
        if (string.IsNullOrEmpty(name)) return 0;
        if (name.EndsWith(" VI")) return 6;
        if (name.EndsWith(" IV")) return 4;
        if (name.EndsWith(" V")) return 5;
        if (name.EndsWith(" III")) return 3;
        if (name.EndsWith(" II")) return 2;
        if (name.EndsWith(" I")) return 1;
        return 0;
    }

    /// Position in its chain: Tech.level if set (FTL II..V), else a Roman suffix, else 1 + the deepest
    /// same-glyph prerequisite's level.
    public static int LevelOf(Tech t) => LevelOf(t, 0);

    static int LevelOf(Tech t, int guard)
    {
        if (t == null) return 1;
        if (levelMemo.TryGetValue(t.id, out var known)) return known;
        int lv = t.level > 0 ? t.level : RomanSuffix(t.name);
        if (lv == 0)
        {
            lv = 1;
            var g = GlyphOf(t);
            if (guard < 40 && t.prereqs != null)
                foreach (var p in t.prereqs)
                {
                    var pt = TechDatabase.Get(p);
                    if (pt != null && GlyphOf(pt) == g) lv = Mathf.Max(lv, LevelOf(pt, guard + 1) + 1);
                }
        }
        levelMemo[t.id] = lv;
        return lv;
    }

    /// 1 + the longest prerequisite chain under it (every prerequisite, visible or not).
    public static int DepthOf(Tech t) => DepthOf(t, 0);

    static int DepthOf(Tech t, int guard)
    {
        if (t == null) return 1;
        if (depthMemo.TryGetValue(t.id, out var known)) return known;
        int d = 1;
        if (guard < 40 && t.prereqs != null)
            foreach (var p in t.prereqs)
            {
                var pt = TechDatabase.Get(p);
                if (pt != null) d = Mathf.Max(d, DepthOf(pt, guard + 1) + 1);
            }
        depthMemo[t.id] = d;
        return d;
    }

    /// The small top-right badge. In order: Tech.badge ("None" = no badge), a named BadgeRule, the species
    /// emblem of a civ tech, the first differently-themed prerequisite's glyph, else a keyword modifier.
    public static Glyph BadgeOf(Tech t)
    {
        if (t == null) return Glyph.None;
        var g = GlyphOf(t);
        if (TryGlyph(t.badge, out var forced)) return forced == g ? Glyph.None : forced;
        string low = (t.name ?? "").ToLowerInvariant();
        foreach (var br in BadgeRules)
            if (br.g != g && low.Contains(br.k)) return br.g;
        var sp = SpeciesGlyph(t.species);
        if (sp != Glyph.None && sp != g) return sp;
        if (t.prereqs != null)
            foreach (var p in t.prereqs)
            {
                var pt = TechDatabase.Get(p);
                if (pt != null && GlyphOf(pt) != g) return GlyphOf(pt);
            }
        string n = " " + (t.name ?? "").ToLowerInvariant();
        foreach (var m in Modifiers)
            if (m.g != g && n.Contains(m.k)) return m.g;
        return Glyph.None;
    }

    // ---------------------------------------------------------------------------------------------
    // Cache + lazy, budgeted generation
    // ---------------------------------------------------------------------------------------------
    static readonly Dictionary<string, Sprite> cache = new Dictionary<string, Sprite>();
    static readonly List<Tech> pending = new List<Tech>();
    static readonly HashSet<string> pendingIds = new HashSet<string>();

    /// The icon if it has been drawn; otherwise null, and it is queued for Pump.
    public static Sprite Get(Tech t)
    {
        if (t == null) return null;
        if (cache.TryGetValue(t.id, out var sp) && sp != null) return sp;
        if (pendingIds.Add(t.id)) pending.Add(t);
        return null;
    }

    /// The icon, drawn now if it has to be (a side-panel card wants it this frame).
    public static Sprite GetNow(Tech t)
    {
        if (t == null) return null;
        if (cache.TryGetValue(t.id, out var sp) && sp != null) return sp;
        var made = Make(t);
        cache[t.id] = made;
        return made;
    }

    public static bool HasPending => pending.Count > 0;

    /// Draw queued icons until `budgetMs` has been spent (always at least one). Returns how many.
    public static int Pump(float budgetMs)
    {
        if (pending.Count == 0) return 0;
        float start = Time.realtimeSinceStartup;
        int made = 0;
        while (pending.Count > 0)
        {
            var t = pending[pending.Count - 1];
            pending.RemoveAt(pending.Count - 1);
            pendingIds.Remove(t.id);
            if (!cache.TryGetValue(t.id, out var sp) || sp == null) cache[t.id] = Make(t);
            made++;
            if ((Time.realtimeSinceStartup - start) * 1000f >= budgetMs) break;
        }
        return made;
    }

    // ---------------------------------------------------------------------------------------------
    // SDF shapes
    // ---------------------------------------------------------------------------------------------
    const byte OpCircle = 0, OpSeg = 1, OpBox = 2, OpPoly = 3, OpArc = 4, OpEllipse = 5;
    const byte ModeAdd = 0, ModeCut = 1, ModeClip = 2;

    struct Op
    {
        public byte type, mode;
        public float a, b, c, d, e, f, sw;
        public int p0, pn;   // polygon points: pts[p0 .. p0 + 2*pn)
    }

    sealed class Shape
    {
        public readonly List<Op> ops = new List<Op>();
        public readonly List<float> pts = new List<float>();
        float ox, oy, sc = 1f, cs = 1f, sn = 0f;
        byte mode;

        public bool Empty => ops.Count == 0;

        public Shape At(float x, float y, float scale, float rotDeg = 0f)
        {
            ox = x; oy = y; sc = scale;
            float r = rotDeg * Mathf.Deg2Rad;
            cs = Mathf.Cos(r); sn = Mathf.Sin(r);
            return this;
        }

        float X(float x, float y) => ox + (x * cs - y * sn) * sc;
        float Y(float x, float y) => oy + (x * sn + y * cs) * sc;
        float RotRad => Mathf.Atan2(sn, cs);

        public Shape Add() { mode = ModeAdd; return this; }
        public Shape Cut() { mode = ModeCut; return this; }
        public Shape Clip() { mode = ModeClip; return this; }

        void Push(Op o) { o.mode = mode; ops.Add(o); }

        public Shape Circle(float x, float y, float r, float sw = 0f)
        { Push(new Op { type = OpCircle, a = X(x, y), b = Y(x, y), c = r * sc, sw = sw * sc }); return this; }

        public Shape Seg(float x0, float y0, float x1, float y1, float w)
        { Push(new Op { type = OpSeg, a = X(x0, y0), b = Y(x0, y0), c = X(x1, y1), d = Y(x1, y1), e = w * 0.5f * sc }); return this; }

        public Shape Box(float x, float y, float hw, float hh, float rotDeg = 0f, float rad = 0f, float sw = 0f)
        {
            Push(new Op { type = OpBox, a = X(x, y), b = Y(x, y), c = hw * sc, d = hh * sc, e = rotDeg * Mathf.Deg2Rad + RotRad, f = rad * sc, sw = sw * sc });
            return this;
        }

        public Shape Poly(params float[] p) => PolyS(0f, p);

        public Shape PolyS(float sw, params float[] p)
        {
            int start = pts.Count;
            for (int i = 0; i + 1 < p.Length; i += 2) { pts.Add(X(p[i], p[i + 1])); pts.Add(Y(p[i], p[i + 1])); }
            Push(new Op { type = OpPoly, p0 = start, pn = p.Length / 2, sw = sw * sc });
            return this;
        }

        public Shape Ngon(float x, float y, float r, int n, float rotDeg = 0f, float sw = 0f)
        {
            var p = new float[n * 2];
            for (int i = 0; i < n; i++)
            {
                float a = (rotDeg + 90f + i * 360f / n) * Mathf.Deg2Rad;
                p[i * 2] = x + Mathf.Cos(a) * r; p[i * 2 + 1] = y + Mathf.Sin(a) * r;
            }
            return PolyS(sw, p);
        }

        /// A stroked arc from a0 to a1 degrees (counter-clockwise).
        public Shape Arc(float x, float y, float r, float a0, float a1, float w)
        {
            float rr = RotRad * Mathf.Rad2Deg;
            Push(new Op { type = OpArc, a = X(x, y), b = Y(x, y), c = r * sc, d = (a0 + rr) * Mathf.Deg2Rad, e = (a1 + rr) * Mathf.Deg2Rad, f = w * 0.5f * sc });
            return this;
        }

        /// An ellipse RING (stroke width w).
        public Shape Ellipse(float x, float y, float ra, float rb, float rotDeg, float w)
        {
            Push(new Op { type = OpEllipse, a = X(x, y), b = Y(x, y), c = ra * sc, d = rb * sc, e = rotDeg * Mathf.Deg2Rad + RotRad, f = w * 0.5f * sc });
            return this;
        }

        public Shape ArrowHead(float x, float y, float dirDeg, float size)
        {
            float a = dirDeg * Mathf.Deg2Rad, cx = Mathf.Cos(a), sy = Mathf.Sin(a);
            return Poly(x + cx * size, y + sy * size,
                        x - cx * size * 0.6f - sy * size * 0.8f, y - sy * size * 0.6f + cx * size * 0.8f,
                        x - cx * size * 0.6f + sy * size * 0.8f, y - sy * size * 0.6f - cx * size * 0.8f);
        }

        public float Sd(float px, float py)
        {
            float d = 1e9f;
            for (int i = 0; i < ops.Count; i++)
            {
                var o = ops[i];
                float di = SdOp(ref o, pts, px, py);
                if (o.mode == ModeAdd) d = Mathf.Min(d, di);
                else if (o.mode == ModeCut) d = Mathf.Max(d, -di);
                else d = Mathf.Max(d, di);
            }
            return d;
        }
    }

    static float SdOp(ref Op o, List<float> pts, float px, float py)
    {
        float d;
        switch (o.type)
        {
            case OpCircle:
                d = Len(px - o.a, py - o.b) - o.c;
                break;
            case OpSeg:
            {
                float bax = o.c - o.a, bay = o.d - o.b, pax = px - o.a, pay = py - o.b;
                float h = Mathf.Clamp01((pax * bax + pay * bay) / Mathf.Max(1e-6f, bax * bax + bay * bay));
                d = Len(pax - bax * h, pay - bay * h) - o.e;
                break;
            }
            case OpBox:
            {
                float bc = Mathf.Cos(-o.e), bs = Mathf.Sin(-o.e);
                float lx = (px - o.a) * bc - (py - o.b) * bs, ly = (px - o.a) * bs + (py - o.b) * bc;
                float qx = Mathf.Abs(lx) - o.c + o.f, qy = Mathf.Abs(ly) - o.d + o.f;
                d = Len(Mathf.Max(qx, 0f), Mathf.Max(qy, 0f)) + Mathf.Min(Mathf.Max(qx, qy), 0f) - o.f;
                break;
            }
            case OpPoly:
            {
                int n = o.pn, b0 = o.p0;
                float dd = Sq(px - pts[b0]) + Sq(py - pts[b0 + 1]);
                float sgn = 1f;
                for (int i = 0, j = n - 1; i < n; j = i, i++)
                {
                    float vix = pts[b0 + i * 2], viy = pts[b0 + i * 2 + 1];
                    float ex = pts[b0 + j * 2] - vix, ey = pts[b0 + j * 2 + 1] - viy;
                    float wx = px - vix, wy = py - viy;
                    float h = Mathf.Clamp01((wx * ex + wy * ey) / Mathf.Max(1e-9f, ex * ex + ey * ey));
                    float bx = wx - ex * h, by = wy - ey * h;
                    dd = Mathf.Min(dd, bx * bx + by * by);
                    bool c1 = py >= viy, c2 = py < pts[b0 + j * 2 + 1], c3 = ex * wy > ey * wx;
                    if ((c1 && c2 && c3) || (!c1 && !c2 && !c3)) sgn = -sgn;
                }
                d = sgn * Mathf.Sqrt(dd);
                break;
            }
            case OpArc:
            {
                float dx = px - o.a, dy = py - o.b;
                float ang = Mathf.Atan2(dy, dx);
                float span = o.e - o.d;
                float rel = ang - o.d;
                rel -= Mathf.Floor(rel / (2f * Mathf.PI)) * 2f * Mathf.PI;
                if (rel <= span) d = Mathf.Abs(Len(dx, dy) - o.c) - o.f;
                else
                {
                    float e0x = o.a + Mathf.Cos(o.d) * o.c, e0y = o.b + Mathf.Sin(o.d) * o.c;
                    float e1x = o.a + Mathf.Cos(o.e) * o.c, e1y = o.b + Mathf.Sin(o.e) * o.c;
                    d = Mathf.Min(Len(px - e0x, py - e0y), Len(px - e1x, py - e1y)) - o.f;
                }
                break;
            }
            case OpEllipse:
            {
                float ec = Mathf.Cos(-o.e), es = Mathf.Sin(-o.e);
                float lx = (px - o.a) * ec - (py - o.b) * es, ly = (px - o.a) * es + (py - o.b) * ec;
                float k0 = Len(lx / o.c, ly / o.d), k1 = Len(lx / (o.c * o.c), ly / (o.d * o.d));
                d = Mathf.Abs(k1 > 1e-6f ? k0 * (k0 - 1f) / k1 : -Mathf.Min(o.c, o.d)) - o.f;
                break;
            }
            default: d = 1e9f; break;
        }
        if (o.sw > 0f) d = Mathf.Abs(d) - o.sw * 0.5f;
        return d;
    }

    static float Len(float x, float y) => Mathf.Sqrt(x * x + y * y);
    static float Sq(float x) => x * x;

    // ---------------------------------------------------------------------------------------------
    // Glyphs — glyph-local box -1..1, y up. W is the one stroke weight, so every icon reads alike.
    // ---------------------------------------------------------------------------------------------
    const float W = 0.17f;

    static void DrawGlyph(Glyph g, Shape s, Shape acc, int level, Glyph emblem = Glyph.None)
    {
        switch (g)
        {
            case Glyph.Kinetic:
            {
                for (int k = 0; k < 2; k++)
                {
                    float sx = k == 0 ? -0.32f : 0.32f;
                    s.Poly(sx - 0.2f, -0.7f, sx + 0.2f, -0.7f, sx + 0.2f, 0.2f, sx + 0.1f, 0.5f, sx, 0.68f, sx - 0.1f, 0.5f, sx - 0.2f, 0.2f);
                    s.Cut().Box(sx, -0.42f, 0.3f, 0.045f).Add();
                }
                break;
            }
            case Glyph.Missile:
                s.Poly(-0.17f, -0.45f, 0.17f, -0.45f, 0.17f, 0.4f, 0f, 0.82f, -0.17f, 0.4f);
                s.Poly(-0.17f, -0.05f, -0.45f, -0.5f, -0.45f, -0.68f, -0.17f, -0.45f);
                s.Poly(0.17f, -0.05f, 0.45f, -0.5f, 0.45f, -0.68f, 0.17f, -0.45f);
                acc.Poly(-0.12f, -0.55f, 0.12f, -0.55f, 0f, -0.95f);
                break;
            case Glyph.Beam:
                s.Circle(-0.52f, -0.52f, 0.3f);
                s.Cut().Circle(-0.52f, -0.52f, 0.13f).Add();
                acc.Seg(-0.35f, -0.35f, 0.62f, 0.62f, 0.16f);
                acc.Seg(0.62f, 0.3f, 0.62f, 0.94f, 0.09f); acc.Seg(0.3f, 0.62f, 0.94f, 0.62f, 0.09f);
                break;
            case Glyph.PlanetCrack:
                s.Circle(0f, -0.05f, 0.72f);
                s.Cut().Poly(-0.1f, 0.75f, 0.12f, 0.3f, -0.08f, 0.05f, 0.18f, -0.3f, 0.02f, -0.8f, 0f, -0.3f, -0.22f, -0.02f, -0.02f, 0.3f).Add();
                acc.Seg(0.45f, 0.75f, 0.85f, 0.95f, 0.1f); acc.Seg(0.62f, 0.55f, 0.95f, 0.6f, 0.1f);
                break;
            case Glyph.Shield:
                s.Arc(0f, -0.35f, 0.95f, 15f, 165f, W);
                s.Arc(0f, -0.35f, 0.6f, 20f, 160f, W);
                acc.Arc(0f, -0.35f, 0.26f, 0f, 180f, W);
                s.Seg(-0.85f, -0.45f, 0.85f, -0.45f, W);
                break;
            case Glyph.Armor:
            {
                float[] outer = { -0.68f, 0.72f, 0f, 0.88f, 0.68f, 0.72f, 0.62f, 0f, 0f, -0.85f, -0.62f, 0f };
                var inner = new float[outer.Length];
                for (int i = 0; i < outer.Length; i++) inner[i] = outer[i] * 0.68f + (i % 2 == 1 ? 0.02f : 0f);
                s.Poly(outer);
                s.Cut().PolyS(0.09f, inner).Add();
                acc.Poly(-0.3f, 0.32f, 0f, 0.12f, 0.3f, 0.32f, 0.3f, 0.12f, 0f, -0.1f, -0.3f, 0.12f);
                break;
            }
            case Glyph.Reticle:
                s.Circle(0f, 0f, 0.62f, W);
                for (int i = 0; i < 4; i++)
                {
                    float a = i * Mathf.PI / 2f;
                    s.Seg(Mathf.Cos(a) * 0.35f, Mathf.Sin(a) * 0.35f, Mathf.Cos(a) * 0.95f, Mathf.Sin(a) * 0.95f, W);
                }
                acc.Circle(0f, 0f, 0.14f);
                break;
            case Glyph.Hull:
            {
                float k = 1f + Mathf.Min(level - 1, 6) * 0.04f;
                s.Poly(0f, 0.9f * k, 0.3f, 0.1f, 0.7f, -0.38f, 0.7f, -0.62f, 0.22f, -0.48f, 0f, -0.75f, -0.22f, -0.48f, -0.7f, -0.62f, -0.7f, -0.38f, -0.3f, 0.1f);
                acc.Poly(0f, 0.5f, 0.11f, 0.18f, 0f, 0.08f, -0.11f, 0.18f);
                if (level >= 4) { s.Seg(-0.45f, -0.3f, -0.45f, 0.15f, 0.09f); s.Seg(0.45f, -0.3f, 0.45f, 0.15f, 0.09f); }
                break;
            }
            case Glyph.Fleet:
                MiniShip(s, 0f, 0.35f, 1.05f); MiniShip(s, -0.55f, -0.35f, 0.85f); MiniShip(s, 0.55f, -0.35f, 0.85f);
                break;
            case Glyph.Hangar:
                s.Box(0f, -0.25f, 0.8f, 0.5f, 0f, 0.12f, W);
                s.Cut().Box(0f, 0.25f, 0.48f, 0.3f).Add();
                acc.Poly(0f, 0.8f, 0.26f, 0.2f, 0f, 0.32f, -0.26f, 0.2f);
                s.Seg(-0.45f, -0.45f, 0.45f, -0.45f, 0.09f);
                break;
            case Glyph.Thruster:
                s.Box(0f, 0.64f, 0.24f, 0.2f, 0f, 0.05f);
                s.Poly(-0.15f, 0.46f, 0.15f, 0.46f, 0.52f, -0.06f, -0.52f, -0.06f);
                acc.Poly(-0.42f, -0.16f, 0.42f, -0.16f, 0.34f, -0.5f, 0.16f, -0.42f, 0f, -0.96f, -0.16f, -0.42f, -0.34f, -0.5f);
                break;
            case Glyph.Warp:
            {
                float a = 40f * Mathf.Deg2Rad;
                s.Arc(0f, 0f, 0.75f, 40f, 320f, W);
                s.Arc(0f, 0f, 0.42f, 220f, 500f, W);
                s.ArrowHead(Mathf.Cos(a) * 0.75f, Mathf.Sin(a) * 0.75f, 130f, 0.26f);
                acc.Circle(0f, 0f, 0.14f);
                break;
            }
            case Glyph.Jump:
            {
                float a = 15f * Mathf.Deg2Rad;
                s.Arc(0f, -0.35f, 0.68f, 15f, 165f, W);
                s.ArrowHead(Mathf.Cos(a) * 0.68f, -0.35f + Mathf.Sin(a) * 0.68f, -80f, 0.26f);
                acc.Circle(-0.68f, -0.55f, 0.17f); acc.Circle(0.68f, -0.72f, 0.1f);
                s.Seg(-0.95f, -0.85f, 0.95f, -0.85f, 0.08f);
                break;
            }
            case Glyph.Wormhole:
                s.Circle(0f, 0f, 0.82f, W * 0.8f);
                s.Circle(0.08f, 0.04f, 0.55f, W * 0.8f);
                s.Circle(0.15f, 0.08f, 0.3f, W * 0.8f);
                acc.Circle(0.2f, 0.1f, 0.1f);
                break;
            case Glyph.Fling:
                acc.Circle(-0.55f, -0.55f, 0.22f);
                s.Arc(0.25f, -0.75f, 0.8f, 95f, 175f, W);
                s.Arc(-0.75f, 0.25f, 0.8f, -85f, -5f, W);
                s.ArrowHead(0.62f, 0.62f, 45f, 0.3f);
                break;
            case Glyph.Lane:
                s.Arc(-1.4f, -0.1f, 1.3f, -40f, 40f, W);
                s.Arc(-1.9f, -0.1f, 1.3f, -38f, 38f, W * 0.7f);
                acc.Circle(-0.1f, -0.1f, 0.16f); acc.Circle(-0.38f, 0.62f, 0.11f); acc.Circle(-0.38f, -0.82f, 0.11f);
                s.ArrowHead(0.55f, -0.1f, 0f, 0.28f);
                break;
            case Glyph.Reactor:
                s.Ngon(0f, 0f, 0.82f, 6, 0f, W);
                acc.Poly(0.12f, 0.62f, -0.32f, -0.05f, -0.04f, -0.05f, -0.14f, -0.62f, 0.32f, 0.08f, 0.04f, 0.08f);
                break;
            case Glyph.Pylon:
                s.Seg(-0.38f, -0.85f, 0f, 0.8f, W); s.Seg(0.38f, -0.85f, 0f, 0.8f, W);
                s.Seg(-0.68f, 0.38f, 0.68f, 0.38f, W); s.Seg(-0.42f, -0.05f, 0.42f, -0.05f, W * 0.8f);
                acc.Circle(-0.68f, 0.26f, 0.09f); acc.Circle(0.68f, 0.26f, 0.09f);
                break;
            case Glyph.Flame:
                s.Poly(0f, 0.85f, 0.35f, 0.3f, 0.45f, -0.1f, 0.32f, -0.42f, 0f, -0.55f, -0.32f, -0.42f, -0.45f, -0.1f, -0.3f, 0.2f, -0.12f, 0.05f, -0.1f, 0.45f);
                acc.Poly(0.02f, 0.25f, 0.18f, -0.08f, 0.12f, -0.32f, 0f, -0.4f, -0.12f, -0.32f, -0.16f, -0.1f);
                s.Seg(-0.85f, -0.78f, 0.85f, -0.78f, W);
                break;
            case Glyph.Sensor:
                acc.Circle(-0.6f, -0.6f, 0.16f);
                s.Arc(-0.6f, -0.6f, 0.55f, 0f, 90f, W);
                s.Arc(-0.6f, -0.6f, 0.95f, 0f, 90f, W);
                s.Arc(-0.6f, -0.6f, 1.35f, 5f, 85f, W);
                break;
            case Glyph.Drone:
                s.Box(0f, 0f, 0.22f, 0.22f, 45f, 0.05f);
                for (int i = 0; i < 4; i++)
                {
                    float rx = (i % 2 == 0) ? -0.55f : 0.55f, ry = i < 2 ? 0.55f : -0.55f;
                    s.Seg(0f, 0f, rx, ry, 0.1f); s.Circle(rx, ry, 0.26f, 0.09f);
                }
                acc.Circle(0f, 0f, 0.08f);
                break;
            case Glyph.Atom:
                acc.Circle(0f, 0f, 0.17f);
                s.Ellipse(0f, 0f, 0.88f, 0.32f, 0f, W * 0.75f);
                s.Ellipse(0f, 0f, 0.88f, 0.32f, 60f, W * 0.75f);
                s.Ellipse(0f, 0f, 0.88f, 0.32f, 120f, W * 0.75f);
                break;
            case Glyph.Flask:
                s.PolyS(W * 0.85f, -0.17f, 0.62f, 0.17f, 0.62f, 0.17f, 0.22f, 0.62f, -0.68f, -0.62f, -0.68f, -0.17f, 0.22f);
                s.Seg(-0.3f, 0.72f, 0.3f, 0.72f, W);
                acc.Poly(-0.42f, -0.3f, 0.42f, -0.3f, 0.55f, -0.58f, -0.55f, -0.58f);
                break;
            case Glyph.Chip:
                s.Box(0f, 0f, 0.5f, 0.5f, 0f, 0.08f);
                s.Cut().Box(0f, 0f, 0.28f, 0.28f, 0f, 0.04f, 0.08f).Add();
                for (int i = -1; i <= 1; i++)
                {
                    float o = i * 0.28f;
                    s.Seg(o, 0.5f, o, 0.85f, 0.1f); s.Seg(o, -0.5f, o, -0.85f, 0.1f);
                    s.Seg(0.5f, o, 0.85f, o, 0.1f); s.Seg(-0.5f, o, -0.85f, o, 0.1f);
                }
                acc.Box(0f, 0f, 0.12f, 0.12f);
                break;
            case Glyph.Collider:
                s.Circle(0f, 0f, 0.68f, W);
                acc.Circle(0.68f * Mathf.Cos(0.6f), 0.68f * Mathf.Sin(0.6f), 0.16f);
                acc.Circle(-0.68f * Mathf.Cos(0.6f), -0.68f * Mathf.Sin(0.6f), 0.16f);
                s.Seg(-0.95f, -0.2f, -0.45f, -0.2f, 0.09f); s.Seg(0.45f, 0.2f, 0.95f, 0.2f, 0.09f);
                acc.Circle(0f, 0f, 0.1f);
                break;
            case Glyph.Burst:
            {
                var p = new float[32];
                for (int i = 0; i < 16; i++)
                {
                    float a = i * Mathf.PI / 8f + 0.2f, r = i % 2 == 1 ? 0.42f : 0.9f;
                    p[i * 2] = Mathf.Cos(a) * r; p[i * 2 + 1] = Mathf.Sin(a) * r;
                }
                s.Poly(p);
                s.Cut().Circle(0f, 0f, 0.26f).Add();
                acc.Circle(0f, 0f, 0.16f);
                break;
            }
            case Glyph.Pickaxe:
                s.Seg(-0.6f, -0.75f, 0.4f, 0.45f, W);
                s.Poly(-0.55f, 0.38f, -0.1f, 0.72f, 0.35f, 0.78f, 0.82f, 0.6f, 1.0f, 0.12f, 0.75f, 0.46f, 0.35f, 0.56f, -0.08f, 0.52f);
                acc.Circle(0.4f, 0.45f, 0.12f);
                break;
            case Glyph.Ingot:
                IngotBar(s, -0.45f, -0.55f); IngotBar(s, 0.45f, -0.55f); IngotBar(s, 0f, -0.08f);
                acc.Poly(-0.3f, 0.42f, 0.3f, 0.42f, 0.22f, 0.68f, -0.22f, 0.68f);
                break;
            case Glyph.Gear:
                s.Circle(0f, 0f, 0.55f);
                for (int i = 0; i < 8; i++)
                {
                    float deg = i * 45f, r = deg * Mathf.Deg2Rad;
                    s.Box(Mathf.Cos(r) * 0.66f, Mathf.Sin(r) * 0.66f, 0.16f, 0.13f, deg, 0.03f);
                }
                s.Cut().Circle(0f, 0f, 0.24f).Add();
                acc.Circle(0f, 0f, 0.11f);
                break;
            case Glyph.Dock:
                s.Seg(-0.78f, 0.7f, -0.78f, -0.65f, W); s.Seg(-0.78f, -0.65f, 0.78f, -0.65f, W); s.Seg(0.78f, -0.65f, 0.78f, 0.7f, W);
                s.Seg(-0.95f, 0.7f, -0.45f, 0.7f, W * 0.8f); s.Seg(0.95f, 0.7f, 0.45f, 0.7f, W * 0.8f);
                acc.Poly(0f, 0.55f, 0.3f, -0.05f, 0.3f, -0.4f, 0f, -0.28f, -0.3f, -0.4f, -0.3f, -0.05f);
                break;
            case Glyph.Station:
                s.Circle(0f, 0f, 0.72f, W);
                for (int i = 0; i < 4; i++)
                {
                    float a = i * Mathf.PI / 2f + Mathf.PI / 4f;
                    s.Seg(Mathf.Cos(a) * 0.2f, Mathf.Sin(a) * 0.2f, Mathf.Cos(a) * 0.72f, Mathf.Sin(a) * 0.72f, 0.1f);
                }
                acc.Circle(0f, 0f, 0.24f);
                for (int i = 0; i < 4; i++)
                {
                    float a = i * Mathf.PI / 2f;
                    s.Box(Mathf.Cos(a) * 0.72f, Mathf.Sin(a) * 0.72f, 0.13f, 0.13f, i * 90f + 45f, 0.02f);
                }
                break;
            case Glyph.Wrench:
                s.Seg(-0.68f, -0.68f, 0.2f, 0.2f, 0.27f);
                s.Circle(0.38f, 0.38f, 0.44f);
                s.Cut().Box(0.64f, 0.64f, 0.16f, 0.4f, 45f).Add();
                acc.Circle(-0.6f, -0.6f, 0.08f);
                break;
            case Glyph.Reach:
                acc.Box(0f, 0f, 0.18f, 0.18f, 0f, 0.03f);
                s.Box(0f, 0f, 0.5f, 0.5f, 0f, 0.05f, 0.11f);
                s.Box(0f, 0f, 0.84f, 0.84f, 0f, 0.08f, 0.09f);
                s.Cut().Box(0f, 0f, 0.12f, 1f).Box(0f, 0f, 1f, 0.12f).Add();
                break;
            case Glyph.Chevrons:
                for (int i = 0; i < 3; i++)
                {
                    float y = -0.62f + i * 0.5f;
                    (i == 2 ? acc : s).Poly(-0.7f, y - 0.12f, 0f, y + 0.45f, 0.7f, y - 0.12f, 0.7f, y - 0.4f, 0f, y + 0.15f, -0.7f, y - 0.4f);
                }
                break;
            case Glyph.Network:
            {
                float[] nx = { 0f, -0.66f, 0.66f }, ny = { 0.68f, -0.5f, -0.5f };
                for (int i = 0; i < 3; i++) s.Seg(nx[i], ny[i], nx[(i + 1) % 3], ny[(i + 1) % 3], 0.11f);
                for (int i = 0; i < 3; i++) s.Circle(nx[i], ny[i], 0.25f);
                acc.Circle(0f, -0.1f, 0.17f);
                s.Seg(0f, -0.1f, 0f, 0.68f, 0.08f);
                break;
            }
            case Glyph.Road:
                s.Poly(-0.85f, -0.85f, -0.42f, -0.85f, -0.08f, 0.85f, -0.2f, 0.85f);
                s.Poly(0.85f, -0.85f, 0.42f, -0.85f, 0.08f, 0.85f, 0.2f, 0.85f);
                acc.Box(0f, -0.6f, 0.06f, 0.16f); acc.Box(0f, -0.08f, 0.05f, 0.12f); acc.Box(0f, 0.36f, 0.04f, 0.08f);
                break;
            case Glyph.Crate:
                s.Box(0f, -0.05f, 0.72f, 0.68f, 0f, 0.06f);
                s.Cut().Box(0f, -0.05f, 0.5f, 0.46f, 0f, 0.02f).Add();
                acc.Seg(-0.4f, -0.42f, 0.4f, 0.32f, 0.13f); acc.Seg(-0.4f, 0.32f, 0.4f, -0.42f, 0.13f);
                break;
            case Glyph.Trade:
                s.Seg(-0.75f, 0.32f, 0.42f, 0.32f, W); s.ArrowHead(0.6f, 0.32f, 0f, 0.3f);
                acc.Seg(0.75f, -0.32f, -0.42f, -0.32f, W); acc.ArrowHead(-0.6f, -0.32f, 180f, 0.3f);
                break;
            case Glyph.Civic:
                s.Poly(-0.88f, 0.3f, 0.88f, 0.3f, 0f, 0.85f);
                s.Box(0f, -0.75f, 0.88f, 0.1f);
                for (int sd = -1; sd <= 1; sd += 2) { s.Box(sd * 0.25f, -0.22f, 0.09f, 0.43f); s.Box(sd * 0.62f, -0.22f, 0.09f, 0.43f); }
                acc.Circle(0f, 0.5f, 0.1f);
                break;
            case Glyph.City:
                s.Box(-0.55f, -0.35f, 0.22f, 0.5f); s.Box(0f, -0.1f, 0.22f, 0.75f); s.Box(0.55f, -0.45f, 0.22f, 0.4f);
                s.Seg(0f, 0.65f, 0f, 0.95f, 0.07f);
                s.Seg(-0.95f, -0.85f, 0.95f, -0.85f, 0.1f);
                acc.Box(0f, 0.3f, 0.08f, 0.06f); acc.Box(0f, 0f, 0.08f, 0.06f); acc.Box(0f, -0.3f, 0.08f, 0.06f);
                break;
            case Glyph.Planet:
                s.Circle(0f, 0.02f, 0.6f);
                s.Cut().Box(0.15f, 0.26f, 0.6f, 0.05f, -18f).Add();
                s.Cut().Ellipse(0f, 0f, 0.98f, 0.28f, -18f, 0.24f).Add();
                acc.Ellipse(0f, 0f, 0.98f, 0.28f, -18f, 0.09f);
                break;
            case Glyph.Droplet:
                s.Circle(0f, -0.25f, 0.52f);
                s.Poly(-0.45f, -0.02f, 0.45f, -0.02f, 0f, 0.88f);
                acc.Arc(0f, -0.25f, 0.32f, 200f, 260f, 0.1f);
                break;
            case Glyph.Leaf:
            {
                float lc = Mathf.Cos(Mathf.PI / 4f), ls = Mathf.Sin(Mathf.PI / 4f);
                s.Add().Circle(-0.42f * lc, 0.42f * ls, 0.85f);
                s.Clip().Circle(0.42f * lc, -0.42f * ls, 0.85f).Add();
                s.Seg(-0.55f, -0.55f, -0.85f, -0.85f, 0.12f);
                acc.Seg(-0.45f, -0.45f, 0.45f, 0.45f, 0.08f);
                break;
            }
            case Glyph.Helix:
                for (int i = 0; i < 8; i++)
                {
                    float y0 = -0.85f + i * 0.2125f, y1 = y0 + 0.2125f;
                    float x0 = Mathf.Sin(y0 * 3.3f) * 0.42f, x1 = Mathf.Sin(y1 * 3.3f) * 0.42f;
                    s.Seg(x0, y0, x1, y1, 0.14f); s.Seg(-x0, y0, -x1, y1, 0.14f);
                    if (i % 2 == 1) acc.Seg(-x1 * 0.8f, y1, x1 * 0.8f, y1, 0.08f);
                }
                break;
            case Glyph.Thermometer:
                s.Seg(0f, -0.4f, 0f, 0.72f, 0.36f);
                s.Circle(0f, -0.55f, 0.34f);
                s.Cut().Seg(0f, -0.4f, 0f, 0.72f, 0.16f).Add();
                acc.Circle(0f, -0.55f, 0.2f); acc.Seg(0f, -0.5f, 0f, 0.25f, 0.12f);
                s.Seg(0.28f, 0.55f, 0.5f, 0.55f, 0.07f); s.Seg(0.28f, 0.3f, 0.5f, 0.3f, 0.07f); s.Seg(0.28f, 0.05f, 0.5f, 0.05f, 0.07f);
                break;
            case Glyph.Sun:
                acc.Circle(0f, 0f, 0.4f);
                for (int i = 0; i < 8; i++)
                {
                    float a = i * Mathf.PI / 4f;
                    s.Seg(Mathf.Cos(a) * 0.58f, Mathf.Sin(a) * 0.58f, Mathf.Cos(a) * 0.9f, Mathf.Sin(a) * 0.9f, W * 0.9f);
                }
                break;
            case Glyph.Magnet:
                acc.Circle(0f, 0f, 0.3f);
                s.Arc(0f, 0f, 0.62f, -55f, 55f, W * 0.8f); s.Arc(0f, 0f, 0.62f, 125f, 235f, W * 0.8f);
                s.Arc(0f, 0f, 0.9f, -40f, 40f, W * 0.8f); s.Arc(0f, 0f, 0.9f, 140f, 220f, W * 0.8f);
                break;
            case Glyph.Rotation:
            {
                float a = 60f * Mathf.Deg2Rad;
                s.Arc(0f, 0f, 0.68f, 60f, 330f, W);
                s.ArrowHead(Mathf.Cos(a) * 0.68f, Mathf.Sin(a) * 0.68f, 150f, 0.3f);
                acc.Circle(0f, 0f, 0.22f);
                break;
            }
            case Glyph.Moon:
                s.Circle(0f, 0f, 0.75f);
                s.Cut().Circle(0.38f, 0.25f, 0.62f).Add();
                acc.Circle(0.5f, 0.42f, 0.12f);
                break;
            case Glyph.Strata:
                s.Box(0f, 0.5f, 0.85f, 0.12f, 0f, 0.04f); s.Box(0f, 0.05f, 0.85f, 0.12f, 0f, 0.04f); s.Box(0f, -0.4f, 0.85f, 0.12f, 0f, 0.04f);
                acc.Poly(-0.1f, 0.95f, 0.1f, 0.95f, 0.1f, -0.45f, 0f, -0.85f, -0.1f, -0.45f);
                break;
            case Glyph.Shell:
                acc.Circle(0f, 0f, 0.32f);
                s.Ngon(0f, 0f, 0.82f, 6, 0f, W * 0.8f);
                for (int i = 0; i < 6; i++)
                {
                    float a = (90f + i * 60f) * Mathf.Deg2Rad;
                    s.Seg(Mathf.Cos(a) * 0.4f, Mathf.Sin(a) * 0.4f, Mathf.Cos(a) * 0.75f, Mathf.Sin(a) * 0.75f, 0.08f);
                }
                break;
            case Glyph.Comet:
                acc.Circle(0.42f, 0.42f, 0.28f);
                s.Poly(0.25f, 0.65f, 0.65f, 0.25f, -0.85f, -0.85f);
                s.Cut().Seg(0.1f, 0.1f, -0.6f, -0.6f, 0.06f).Add();
                break;
            case Glyph.Mirror:
                acc.Circle(-0.5f, 0.5f, 0.26f);
                s.Box(0.25f, -0.25f, 0.55f, 0.12f, 45f, 0.03f);
                s.Seg(0.25f, -0.25f, 0.65f, -0.65f, 0.1f);
                s.Seg(-0.2f, 0.2f, -0.05f, 0.05f, 0.06f);
                break;
            case Glyph.Desert:
                acc.Circle(0.45f, 0.5f, 0.26f);
                s.Box(0f, -0.45f, 0.85f, 0.32f, 0f, 0.06f);
                s.Cut().Poly(-0.5f, -0.13f, -0.38f, -0.13f, -0.2f, -0.45f, -0.32f, -0.77f, -0.44f, -0.77f, -0.32f, -0.45f)
                       .Poly(0.25f, -0.13f, 0.37f, -0.13f, 0.5f, -0.5f, 0.35f, -0.77f, 0.23f, -0.77f, 0.38f, -0.5f).Add();
                break;
            case Glyph.Banner:
                s.Seg(-0.6f, -0.9f, -0.6f, 0.85f, 0.12f);
                s.Poly(-0.55f, 0.8f, 0.8f, 0.8f, 0.5f, 0.35f, 0.8f, -0.1f, -0.55f, -0.1f);
                if (emblem == Glyph.None) acc.Ngon(0.06f, 0.35f, 0.22f, 5, 0f);   // else Make paints the emblem there
                break;
            case Glyph.Rune:
                s.PolyS(W * 0.8f, 0f, 0.85f, 0.85f, -0.68f, -0.85f, -0.68f);
                acc.Ellipse(0f, -0.12f, 0.38f, 0.2f, 0f, 0.09f);
                acc.Circle(0f, -0.12f, 0.1f);
                break;
            case Glyph.Cloak:
                s.Ellipse(0f, 0f, 0.8f, 0.42f, 0f, W * 0.8f);
                acc.Circle(0f, 0f, 0.2f);
                s.Cut().Seg(-0.8f, -0.8f, 0.8f, 0.8f, 0.22f).Add();
                s.Seg(-0.75f, -0.75f, 0.75f, 0.75f, 0.09f);
                break;
            case Glyph.Crystal:
                s.Poly(0f, 0.9f, 0.5f, 0.35f, 0.32f, -0.7f, 0f, -0.9f, -0.32f, -0.7f, -0.5f, 0.35f);
                acc.Poly(0f, 0.9f, 0.18f, 0.3f, 0f, -0.9f, -0.18f, 0.3f);
                break;
            case Glyph.Ftl:
            {
                // A ship inside its drive-field bubble, with speed streaks behind it (the FTL tiers).
                s.Ellipse(0.22f, 0f, 0.7f, 0.52f, 0f, W * 0.8f);
                acc.Poly(0.62f, 0f, -0.02f, 0.3f, 0.1f, 0f, -0.02f, -0.3f);
                s.Seg(-0.98f, 0.3f, -0.62f, 0.3f, 0.09f); s.Seg(-1.0f, 0f, -0.56f, 0f, 0.09f); s.Seg(-0.98f, -0.3f, -0.62f, -0.3f, 0.09f);
                break;
            }
            case Glyph.Wave:
            {
                for (int row = 0; row < 3; row++)
                {
                    float wy = 0.48f - row * 0.48f, amp = row == 0 ? 0.17f : 0.13f;
                    for (int j = 0; j < 12; j++)
                    {
                        float wx0 = -0.85f + j * (1.7f / 12f), wx1 = wx0 + 1.7f / 12f;
                        (row == 1 ? acc : s).Seg(wx0, wy + Mathf.Sin(wx0 * 4.6f) * amp, wx1, wy + Mathf.Sin(wx1 * 4.6f) * amp, row == 1 ? 0.12f : W * 0.9f);
                    }
                }
                break;
            }
            case Glyph.Magma:
                s.Poly(-0.92f, -0.82f, 0.92f, -0.82f, 0.34f, 0.3f, 0.14f, 0.2f, -0.1f, 0.32f, -0.34f, 0.3f);
                acc.Poly(-0.12f, 0.28f, 0.12f, 0.24f, 0.2f, -0.1f, 0.06f, -0.42f, 0.14f, -0.82f, -0.14f, -0.82f, -0.08f, -0.4f, -0.18f, -0.05f);
                acc.Circle(0.02f, 0.6f, 0.12f); acc.Circle(-0.32f, 0.78f, 0.08f); acc.Circle(0.36f, 0.76f, 0.08f);
                break;
            case Glyph.Snowflake:
            {
                for (int arm = 0; arm < 6; arm++)
                {
                    float sa = (90f + arm * 60f) * Mathf.Deg2Rad;
                    float bxp = Mathf.Cos(sa) * 0.5f, byp = Mathf.Sin(sa) * 0.5f;
                    s.Seg(0f, 0f, Mathf.Cos(sa) * 0.9f, Mathf.Sin(sa) * 0.9f, 0.13f);
                    s.Seg(bxp, byp, bxp + Mathf.Cos(sa + 0.75f) * 0.3f, byp + Mathf.Sin(sa + 0.75f) * 0.3f, 0.1f);
                    s.Seg(bxp, byp, bxp + Mathf.Cos(sa - 0.75f) * 0.3f, byp + Mathf.Sin(sa - 0.75f) * 0.3f, 0.1f);
                }
                acc.Circle(0f, 0f, 0.17f);
                break;
            }
            case Glyph.Tree:
                s.Box(0f, -0.55f, 0.11f, 0.33f);
                s.Seg(-0.4f, -0.88f, 0.4f, -0.88f, 0.1f);
                s.Circle(0f, 0.3f, 0.44f); s.Circle(-0.4f, 0.02f, 0.32f); s.Circle(0.4f, 0.02f, 0.32f);
                acc.Seg(0f, -0.25f, 0f, 0.42f, 0.09f); acc.Seg(0f, 0.04f, -0.3f, 0.2f, 0.07f); acc.Seg(0f, 0.16f, 0.28f, 0.32f, 0.07f);
                break;
            case Glyph.Sol:
            {
                // The sun sign (a ring and its centre) in a laurel: Terran.
                s.Circle(0f, 0.12f, 0.4f, W);
                acc.Circle(0f, 0.12f, 0.15f);
                s.Arc(0f, 0.12f, 0.76f, 200f, 340f, W * 0.7f);
                for (int lf = 0; lf < 3; lf++)
                {
                    float la = (205f + lf * 22f) * Mathf.Deg2Rad, ra = (335f - lf * 22f) * Mathf.Deg2Rad;
                    s.Box(Mathf.Cos(la) * 0.76f, 0.12f + Mathf.Sin(la) * 0.76f, 0.15f, 0.06f, 205f + lf * 22f + 60f, 0.05f);
                    s.Box(Mathf.Cos(ra) * 0.76f, 0.12f + Mathf.Sin(ra) * 0.76f, 0.15f, 0.06f, 335f - lf * 22f - 60f, 0.05f);
                }
                for (int ry = 0; ry < 3; ry++)
                {
                    float ya = (60f + ry * 30f) * Mathf.Deg2Rad;
                    acc.Seg(Mathf.Cos(ya) * 0.6f, 0.12f + Mathf.Sin(ya) * 0.6f, Mathf.Cos(ya) * 0.84f, 0.12f + Mathf.Sin(ya) * 0.84f, 0.09f);
                }
                break;
            }
            case Glyph.Question:
            {
                float qa = -60f * Mathf.Deg2Rad;
                s.Arc(0f, 0.36f, 0.4f, -60f, 180f, W * 1.15f);
                s.Seg(Mathf.Cos(qa) * 0.4f, 0.36f + Mathf.Sin(qa) * 0.4f, 0f, -0.25f, W * 1.15f);
                acc.Circle(0f, -0.66f, 0.15f);
                break;
            }
            case Glyph.Sigil:
                // The Vael sigil: a ring open at top and bottom, a stave through it, a crossbar, a cup and a lit eye.
                s.Arc(0f, 0f, 0.8f, 115f, 245f, W * 0.8f); s.Arc(0f, 0f, 0.8f, -65f, 65f, W * 0.8f);
                s.Seg(0f, -0.95f, 0f, 0.95f, W * 0.8f);
                s.Seg(-0.36f, 0.56f, 0.36f, 0.56f, 0.11f);
                s.Seg(-0.42f, -0.18f, 0f, -0.58f, 0.11f); s.Seg(0.42f, -0.18f, 0f, -0.58f, 0.11f);
                acc.Ngon(0f, 0.12f, 0.24f, 4, 0f);
                break;
            default:
                s.Circle(0f, 0f, 0.5f);
                break;
        }
    }

    static void MiniShip(Shape s, float x, float y, float k)
        => s.Poly(x, y + 0.42f * k, x + 0.3f * k, y - 0.3f * k, x, y - 0.15f * k, x - 0.3f * k, y - 0.3f * k);

    static void IngotBar(Shape s, float x, float y)
        => s.Poly(x - 0.42f, y - 0.18f, x + 0.42f, y - 0.18f, x + 0.3f, y + 0.18f, x - 0.3f, y + 0.18f);

    // ---------------------------------------------------------------------------------------------
    // Compositing
    // ---------------------------------------------------------------------------------------------
    static float[] buf;
    static Color32[] px32;

    static Shape FrameShape(int tier, float r, float sw)
    {
        var s = new Shape();
        if (tier <= 1) s.Circle(0f, 0f, r, sw);
        else s.Ngon(0f, 0f, r, tier == 2 ? 6 : 8, tier == 2 ? 0f : 22.5f, sw);
        return s;
    }

    static void Over(int i, Color c, float a)
    {
        if (a <= 0f) return;
        if (a > 1f) a = 1f;
        float da = buf[i + 3], oa = a + da * (1f - a);
        if (oa <= 0f) return;
        float k = da * (1f - a);
        buf[i] = (c.r * a + buf[i] * k) / oa;
        buf[i + 1] = (c.g * a + buf[i + 1] * k) / oa;
        buf[i + 2] = (c.b * a + buf[i + 2] * k) / oa;
        buf[i + 3] = oa;
    }

    static Color PoolColor(ResearchPool p)
        => ColorUtility.TryParseHtmlString("#" + GameHUD.PoolHex(p), out var c) ? c : Color.white;

    static Sprite Make(Tech t)
    {
        const int size = Size;
        float px = 2f / size;
        if (buf == null) buf = new float[size * size * 4];
        if (px32 == null) px32 = new Color32[size * size];
        System.Array.Clear(buf, 0, buf.Length);

        var glyph = GlyphOf(t);
        var badge = BadgeOf(t);
        // A doctrine (Banner) carries its badge as the EMBLEM on its flag instead (2026-12-10, phase A6), so the
        // nine doctrines read apart at a glance; the corner badge is then dropped.
        var emblem = glyph == Glyph.Banner ? badge : Glyph.None;
        if (emblem != Glyph.None) badge = Glyph.None;
        int tier = Mathf.Clamp(t.tier, 1, 3);
        int lvl = Mathf.Max(1, LevelOf(t));
        int depth = DepthOf(t);
        Color pool = PoolColor(t.Pool);
        Color gc = ColorOf(glyph);

        var plate = FrameShape(tier, 0.9f, 0f);
        var rim = FrameShape(tier, 0.9f, 0.075f);
        var inner = FrameShape(tier, 0.76f, 0.03f);
        var inner2 = FrameShape(tier, 0.7f, 0.025f);

        var main = new Shape(); var acc = new Shape();
        float gs = 0.56f * (1f + Mathf.Min(lvl - 1, 5) * 0.012f);
        main.At(0f, 0.02f, gs); acc.At(0f, 0.02f, gs);
        DrawGlyph(glyph, main, acc, lvl, emblem);
        Shape emb = null;
        if (emblem != Glyph.None)
        {
            emb = new Shape().At(0.1f * gs, 0.02f + 0.36f * gs, 0.4f * gs);
            DrawGlyph(emblem, emb, emb, 1);
        }

        var pipShape = new Shape();
        int pips = Mathf.Min(lvl - 1, 6);
        for (int i = 0; i < pips; i++)
        {
            float a = (-90f + (i - (pips - 1) * 0.5f) * 16f) * Mathf.Deg2Rad;
            pipShape.Ngon(Mathf.Cos(a) * 0.88f, Mathf.Sin(a) * 0.88f, 0.11f, 4, 0f);
        }
        var rays = new Shape();
        if (lvl >= 3)
        {
            float rOut = lvl >= 5 ? 0.7f : 0.62f;
            for (int i = 0; i < 12; i++)
            {
                float a = i * Mathf.PI / 6f + Mathf.PI / 12f;
                rays.Seg(Mathf.Cos(a) * 0.5f, Mathf.Sin(a) * 0.5f, Mathf.Cos(a) * rOut, Mathf.Sin(a) * rOut, 0.035f);
            }
        }

        Shape badgeDisc = null, badgeMain = null, badgeAcc = null;
        Color bc = Color.white;
        if (badge != Glyph.None)
        {
            badgeDisc = new Shape().Circle(0.62f, 0.62f, 0.3f);
            badgeMain = new Shape().At(0.62f, 0.62f, 0.19f);
            badgeAcc = new Shape().At(0.62f, 0.62f, 0.19f);
            DrawGlyph(badge, badgeMain, badgeAcc, 1);
            bc = ColorOf(badge);
        }

        Color dark = new Color(0.02f, 0.03f, 0.06f);
        Color plateTop = Color.Lerp(dark, pool, 0.30f), plateBot = Color.Lerp(dark, pool, 0.08f);
        Color rimTop = Color.Lerp(pool, Color.white, 0.45f), rimBot = Color.Lerp(pool, dark, 0.35f);
        Color gTop = Color.Lerp(gc, Color.white, 0.35f), gBot = Color.Lerp(gc, dark, 0.3f);
        Color aCol = Color.Lerp(gc, Color.white, 0.62f);
        Color pipCol = Color.Lerp(gc, Color.white, 0.5f);
        Color bDisc = Color.Lerp(dark, bc, 0.22f), bAcc = Color.Lerp(bc, Color.white, 0.6f);
        float haloA = 0.10f + 0.03f * Mathf.Min(lvl, 6);

        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float u = (x + 0.5f) * px - 1f, v = (y + 0.5f) * px - 1f;   // row 0 = bottom in a Texture2D
            int i = (y * size + x) * 4;
            float vy = (v + 1f) * 0.5f;

            float dPlate = plate.Sd(u, v);
            float dShadow = plate.Sd(u + 0.03f, v + 0.05f);
            Over(i, Color.black, 0.5f * Mathf.Clamp01(0.5f - (dShadow - 0.02f) / (px * 3f)));
            bool inBadge = badgeDisc != null && Sq(u - 0.62f) + Sq(v - 0.62f) < 0.13f;
            if (dPlate > 0.08f && !inBadge && !(pips > 0 && v < -0.6f)) continue;   // outside the emblem: only its shadow lands here
            float rc = Len(u, v);
            float rr = Len(u, v - 0.25f);
            Over(i, Color.Lerp(plateBot, plateTop, Mathf.Clamp01(vy * 0.7f + (1f - rr) * 0.35f)), AA(dPlate, px));
            if (depth >= 4) Over(i, pool, 0.45f * AA(inner.Sd(u, v), px));
            if (depth >= 7) Over(i, pool, 0.35f * AA(inner2.Sd(u, v), px));
            if (lvl >= 2) Over(i, gc, haloA * Mathf.Clamp01(1f - rc / 0.7f));
            if (lvl >= 3 && rc > 0.44f && rc < 0.76f) Over(i, gc, 0.55f * AA(rays.Sd(u, v), px));

            // Culled outside the glyph's reach (its box is +-1 at scale ~0.57, plus the outline).
            float dm = rc < 0.82f ? main.Sd(u, v) : 1f, da = rc < 0.82f ? acc.Sd(u, v) : 1f;
            Over(i, dark, 0.9f * AA(Mathf.Min(dm, da) - 0.065f, px));
            float bevel = Mathf.Clamp01(-dm / 0.07f);
            Over(i, Color.Lerp(gBot, gTop, vy) * (0.78f + 0.22f * bevel), AA(dm, px));
            Over(i, aCol, AA(da, px));
            if (emb != null && rc < 0.82f) Over(i, Color.Lerp(dark, gc, 0.12f), 0.92f * AA(emb.Sd(u, v), px));   // engraved

            float lit = Mathf.Clamp01((v - u * 0.25f + 0.6f) / 1.4f);
            lit = lit * lit * (3f - 2f * lit);
            Over(i, Color.Lerp(rimBot, rimTop, lit), AA(rim.Sd(u, v), px));

            if (pips > 0 && v < -0.6f)
            {
                float dp = pipShape.Sd(u, v);
                Over(i, dark, AA(dp - 0.04f, px));
                Over(i, pipCol, AA(dp, px));
            }
            if (inBadge)
            {
                float db = badgeDisc.Sd(u, v);
                Over(i, dark, AA(db - 0.04f, px));
                Over(i, bDisc, AA(db, px));
                Over(i, bc, AA(Mathf.Abs(db + 0.02f) - 0.022f, px));
                Over(i, bc, AA(badgeMain.Sd(u, v), px));
                Over(i, bAcc, AA(badgeAcc.Sd(u, v), px));
            }
        }

        for (int p = 0; p < size * size; p++)
        {
            int i = p * 4;
            px32[p] = new Color32((byte)(Mathf.Clamp01(buf[i]) * 255f), (byte)(Mathf.Clamp01(buf[i + 1]) * 255f),
                                  (byte)(Mathf.Clamp01(buf[i + 2]) * 255f), (byte)(Mathf.Clamp01(buf[i + 3]) * 255f));
        }
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, true)
        { name = "TechIcon_" + t.id, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
        tex.SetPixels32(px32);
        tex.Apply(true, false);
        return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect);
    }

    static float AA(float d, float px) => Mathf.Clamp01(0.5f - d / px);

    // ---------------------------------------------------------------------------------------------
    // The tree's UI art: discs, rings, hex outlines, a glow, a spinner, the flowing-link strip and the
    // starfield. All drawn once, on first use.
    // ---------------------------------------------------------------------------------------------
    static Sprite disc, ring, hexRing, glow, spinner;
    static Texture2D flowTex, starTex;

    /// A filled anti-aliased circle (128px).
    public static Sprite Disc { get { if (disc == null) disc = MakeMask(128, (u, v) => Len(u, v) - 0.94f); return disc; } }

    /// A ring (outer edge at the sprite edge, ~9% thick) — the progress ring (Image.Type.Filled, Radial360).
    public static Sprite Ring { get { if (ring == null) ring = MakeMask(128, (u, v) => Mathf.Abs(Len(u, v) - 0.86f) - 0.085f); return ring; } }

    /// A pointy-topped hexagon outline (128px) — the "locked" node shape.
    public static Sprite HexRing
    {
        get
        {
            if (hexRing == null)
            {
                var hs = new Shape().Ngon(0f, 0f, 0.92f, 6, 0f, 0.07f);
                hexRing = MakeMask(128, (u, v) => hs.Sd(u, v));
            }
            return hexRing;
        }
    }

    /// A soft radial glow (white; tint with Image.color).
    public static Sprite Glow
    {
        get
        {
            if (glow == null)
                glow = MakeAlpha(128, (u, v) => { float r = Mathf.Clamp01(1f - Len(u, v)); return r * r * r; });
            return glow;
        }
    }

    /// A comet arc of the progress ring (~80°, fading tail) — rotate it clockwise to show "working".
    public static Sprite Spinner
    {
        get
        {
            if (spinner == null)
                spinner = MakeAlpha(128, (u, v) =>
                {
                    float d = Mathf.Abs(Len(u, v) - 0.86f) - 0.085f;
                    float cov = Mathf.Clamp01(0.5f - d * 64f);
                    float a = Mathf.Atan2(v, u) * Mathf.Rad2Deg;            // -180..180; head at 90 (top)
                    float rel = Mathf.Repeat(a - 90f, 360f);                 // 0 at the head, tail counter-clockwise
                                                                              // (it is spun clockwise)
                    float tail = rel < 80f ? 1f - rel / 80f : 0f;
                    return cov * tail * tail;
                });
            return spinner;
        }
    }

    /// A horizontally repeating streak (bright head on the right, fading tail) for flowing links.
    public static Texture2D FlowTexture
    {
        get
        {
            if (flowTex == null)
            {
                const int w = 64, h = 16;
                var c = new Color32[w * h];
                for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float f = (x + 0.5f) / w;
                    float along = f < 0.7f ? Mathf.Pow(f / 0.7f, 3f) : Mathf.Clamp01(1f - (f - 0.7f) / 0.06f);
                    float dy = (y + 0.5f - h * 0.5f) / (h * 0.22f);
                    float a = along * Mathf.Exp(-dy * dy);
                    c[y * w + x] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(a) * 255f));
                }
                flowTex = new Texture2D(w, h, TextureFormat.RGBA32, false)
                { name = "TechTreeFlow", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Repeat };
                flowTex.SetPixels32(c);
                flowTex.Apply(false, false);
            }
            return flowTex;
        }
    }

    /// A tileable 256px starfield (deterministic).
    public static Texture2D StarTexture
    {
        get
        {
            if (starTex == null)
            {
                const int n = 256;
                var f = new float[n * n * 3];
                var rng = new System.Random(4217);
                for (int s = 0; s < 230; s++)
                {
                    float sx = (float)rng.NextDouble() * n, sy = (float)rng.NextDouble() * n;
                    float bright = Mathf.Pow((float)rng.NextDouble(), 2.2f) * 0.9f + 0.1f;
                    float rad = 0.6f + bright * 1.1f;
                    float tint = (float)rng.NextDouble();
                    float cr = tint < 0.3f ? 0.75f : 1f, cg = 0.9f, cb = tint > 0.7f ? 0.75f : 1f;
                    int r0 = Mathf.CeilToInt(rad * 2f);
                    for (int oy = -r0; oy <= r0; oy++)
                    for (int ox = -r0; ox <= r0; ox++)
                    {
                        int xx = ((int)sx + ox + n) % n, yy = ((int)sy + oy + n) % n;
                        float ddx = (int)sx + ox + 0.5f - sx, ddy = (int)sy + oy + 0.5f - sy;
                        float a = bright * Mathf.Exp(-(ddx * ddx + ddy * ddy) / (rad * rad));
                        int k = (yy * n + xx) * 3;
                        f[k] += a * cr; f[k + 1] += a * cg; f[k + 2] += a * cb;
                    }
                }
                var c = new Color32[n * n];
                for (int p = 0; p < n * n; p++)
                {
                    float r = Mathf.Clamp01(f[p * 3]), g = Mathf.Clamp01(f[p * 3 + 1]), b = Mathf.Clamp01(f[p * 3 + 2]);
                    float a = Mathf.Max(r, Mathf.Max(g, b));
                    c[p] = a > 0.001f
                        ? new Color32((byte)(r / a * 255f), (byte)(g / a * 255f), (byte)(b / a * 255f), (byte)(a * 255f))
                        : new Color32(0, 0, 0, 0);
                }
                starTex = new Texture2D(n, n, TextureFormat.RGBA32, false)
                { name = "TechTreeStars", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Repeat };
                starTex.SetPixels32(c);
                starTex.Apply(false, false);
            }
            return starTex;
        }
    }

    // White sprite whose alpha is the anti-aliased coverage of sdf(u, v) <= 0 over -1..1.
    static Sprite MakeMask(int n, System.Func<float, float, float> sdf)
    {
        float pxs = 2f / n;
        return MakeAlpha(n, (u, v) => Mathf.Clamp01(0.5f - sdf(u, v) / pxs));
    }

    static Sprite MakeAlpha(int n, System.Func<float, float, float> alpha)
    {
        var c = new Color32[n * n];
        for (int y = 0; y < n; y++)
        for (int x = 0; x < n; x++)
        {
            float u = (x + 0.5f) * 2f / n - 1f, v = (y + 0.5f) * 2f / n - 1f;
            c[y * n + x] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(alpha(u, v)) * 255f));
        }
        var tex = new Texture2D(n, n, TextureFormat.RGBA32, true)
        { name = "TechTreeArt", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
        tex.SetPixels32(c);
        tex.Apply(true, false);
        return Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect);
    }
}
