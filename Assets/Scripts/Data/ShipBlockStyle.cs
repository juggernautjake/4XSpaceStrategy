using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// SHIP BLOCK STYLE — the single source of truth for how each ship-designer block LOOKS (2026-12-10)
//
// One entry per component id: its family silhouette (BlockMotif), its sub-motif (BlockVariant: which
// gun, which reactor, which plating), its colours, its level and its suggested 3D module height. Read by
//   * UI/ShipBlockArt.cs — the designer's connected 24 px tile art (and the palette icons);
//   * UI/ShipComponentArt.Colour — the system's identity colour in the designer's text and arcs;
//   * the generated 3D models (Visual/ShipModelGen) — the same motif, variant and colours, so a block
//     looks like the same machine in the grid and on the ship.
//
// Colours. `hue` is the identity colour (what the old ShipComponentArt.Colour gave; a system reads at a
// glance by it). Machines are drawn on a CASING of steel tinted 40% toward the hue (`baseCol`), with the
// hue itself saved for their working parts (`accent`: barrels, bells, domes) and a glow (`emissive`:
// lenses, cores, exhaust, screens). So a ship is one hull with coloured systems, not a patchwork.
// Skins (Hull Frame, armour, conduit) use their own grey-ish hue as the base. Every colour has a 3-tone
// ramp (highlight / base / shade, plus `dark` for seams); light comes from the top left.
//
// Levels: 0 = deck (Hull Frame, conduit), 1 = everything else. A raised block casts a shadow on the
// deck below and right of it (ShipBlockArt's casing pass).
//
// Unknown ids (blocks added after this file, e.g. the planned radiator / conduit / targeting computer /
// magazine) are styled from the id text and the ComponentDef's kind — never dropped. Thread safety:
// lookups lock, so the model generator may read from a worker thread once a style exists; the first
// For(id) of an id reads ShipComponents, so warm them on the main thread (For(def) needs no lookup).
//
// Tier and civ (2026-12-10, docs/tech-tree-v2.md §2.8, phase B2). `level` is DECK HEIGHT, not a tech level;
// the tech level is `tier` (1..5) = the block's `mark` + its owner's researched in-place `upgrades`, and
// `civ` is the race whose look to draw (-1 = none known: draw the neutral, current look). For(def) / For(id)
// give the BASE style (tier = mark, civ = the block's own species or -1) exactly as before. ForOwner(def,
// owner) reads the owner's research and species, so call it on the MAIN thread and hand the result (or its
// tier / civ ints) to the art and model builders; WithTier(upgrades, civ) is the thread-safe part (a cached
// immutable copy). A copy shares its base's `index` (the colours), so caches keyed by index must add tier
// and civ.
// ============================================================================================
public enum BlockMotif
{
    Generic, Deck, Conduit, Plates, Barrels, MissileCells, Torpedo, HangarDoor, Spinal, BallTurret, NozzleBell,
    RingCore, DomeArc, Dish, Crosshair, CrateGrid, Drill, Gear, Pods, Hatch, Magazine, ConsoleStrip, Fins, Lens, Scope,
    WarpCore    // FTL drives (append new motifs here; never reorder)
}

public enum BlockVariant
{
    None,
    // guns
    Twin, Rail, Mortar, Laser, Ion, Xeno, SpinalRail, SpinalLance, Cracker,
    // point defence
    Tracking, Flak, Pdc,
    // reactors
    Fission, Fusion, Antimatter, Zpe, ZpeLink,
    // plating
    Composite, Reactive, Ablative, Spaced, Crystal, Living, Monolith, Neutronium,
    // sensors, bays, command
    Mast, Deep, Cargo, Factory, Bridge, ControlRoom, FleetNet,
    // drives (the exhaust colour)
    Chem, Hot, Blue, Exotic,
    // FTL drives
    Warp, WarpCompact,
    // tech tree v2 blocks (2026-12-10, docs/tech-tree-v2.md §2.8; art until B3/B4 falls back to the motif's default)
    Gauss, Coil, Plasma, Resonance, IceLaser, Swarm, SeedPod, AmWarhead, HeavyDeck, Brood,
    Adaptive, Modular, Hydraulic, Slag, Carapace, Bark, Phased, Film, LaserPd, Magma, Supercool, Sail,
    PhasedArray, Sonar, CrystalLens, Drones, CoreDrill, Container, Nexus, Cic
}

public sealed class ShipBlockStyle
{
    public string id;
    /// Small per-session number (1+) for cache keys; 0 = none.
    public int index;
    public BlockMotif motif;
    public BlockVariant variant;
    public Color32 hue;                                  // identity colour (UI text, arcs)
    public Color32 baseCol, shade, dark, highlight;      // the casing ramp
    public Color32 accent, accentShade, accentHighlight; // working parts
    public Color32 emissive, emissiveCore;               // glows; core = toward white
    /// 0 = deck level (frame, conduit), 1 = raised (armour and every machine).
    public int level = 1;
    /// Hull skin (frame, conduit, armour): joins by component id, not by system.
    public bool skin;
    /// Suggested 3D top height of the module (tile units), docs/ship-building-v2.md §7.2 stage 2.
    public float height3D = 0.7f;
    /// The block's tier in its family (ComponentDef.mark, 1..4).
    public int mark = 1;
    /// In-place upgrades the owner has researched for the block's upgradeFamily (0 on a base style).
    public int upgrades;
    /// The tier to DRAW, 1..ShipComponents.MaxTier (5): mark + upgrades, clamped. Not `level` (deck height).
    public int tier = 1;
    /// The race whose look to draw: SpeciesDatabase index 0..4, or -1 = no owner known (neutral look).
    public int civ = -1;

    public bool IsDeck => skin && level == 0;

    // ---- colour helpers (shared with ShipBlockArt) -----------------------------------------------
    public static Color32 Rgb(int r, int g, int b) => new Color32((byte)Mathf.Clamp(r, 0, 255), (byte)Mathf.Clamp(g, 0, 255), (byte)Mathf.Clamp(b, 0, 255), 255);
    /// The colour at brightness f (0 black .. 1 itself .. >1 brighter, clamped).
    public static Color32 Scale(Color32 c, float f)
        => Rgb(Mathf.FloorToInt(c.r * f + 0.5f), Mathf.FloorToInt(c.g * f + 0.5f), Mathf.FloorToInt(c.b * f + 0.5f));
    /// a → b by t.
    public static Color32 Mix(Color32 a, Color32 b, float t)
        => Rgb(Mathf.FloorToInt(a.r + (b.r - a.r) * t + 0.5f), Mathf.FloorToInt(a.g + (b.g - a.g) * t + 0.5f), Mathf.FloorToInt(a.b + (b.b - a.b) * t + 0.5f));

    static readonly Color32 White = new Color32(255, 255, 255, 255);
    static readonly Color32 Steel = new Color32(60, 67, 80, 255);

    // Identity hues (the old ShipComponentArt.Colour values).
    static readonly Color32 HueKinetic = Rgb(255, 199, 77), HueEnergy = Rgb(255, 107, 209), HueExplosive = Rgb(255, 107, 89),
        HueHangar = Rgb(115, 224, 194), HueBuster = Rgb(235, 56, 102), HueBombard = Rgb(242, 153, 64), HuePd = Rgb(255, 176, 112),
        HuePower = Rgb(255, 232, 115), HueThruster = Rgb(255, 143, 61), HueShield = Rgb(102, 199, 255), HueSensor = Rgb(115, 242, 178),
        HueBay = Rgb(199, 153, 102), HueCommand = Rgb(199, 153, 255), HueSpecial = Rgb(148, 133, 235), HueFrame = Rgb(84, 92, 106),
        HueScope = Rgb(104, 206, 214);

    static ShipBlockStyle Make(string id, BlockMotif m, BlockVariant v, Color32 hue, Color32 emissive, bool skin = false, int level = 1, float height = 0.7f)
    {
        var s = new ShipBlockStyle { id = id, motif = m, variant = v, hue = hue, skin = skin, level = level, height3D = height };
        s.baseCol = skin ? hue : Mix(Steel, hue, 0.40f);
        s.shade = Scale(s.baseCol, 0.74f);
        s.dark = Scale(s.baseCol, 0.52f);
        s.highlight = Mix(s.baseCol, White, 0.26f);
        s.SetAccent(hue);
        s.emissive = emissive;
        s.emissiveCore = Mix(emissive, White, 0.62f);
        return s;
    }

    void SetAccent(Color32 a)
    {
        accent = a;
        accentShade = Scale(a, 0.66f);
        accentHighlight = Mix(a, White, 0.45f);
    }

    // ---- the table ------------------------------------------------------------------------------
    static readonly object gate = new object();
    static readonly Dictionary<string, ShipBlockStyle> byId = new Dictionary<string, ShipBlockStyle>();
    static readonly List<ShipBlockStyle> byIndex = new List<ShipBlockStyle> { null };
    static ShipBlockStyle unknown;

    /// The style of a component (null → a neutral generic block).
    public static ShipBlockStyle For(ComponentDef c) => c == null ? Unknown : Lookup(c.id, c);

    /// The style of a component id, known or not (the id text decides for an id with no ComponentDef).
    public static ShipBlockStyle For(string id) => string.IsNullOrEmpty(id) ? Unknown : Lookup(id, null);

    /// The style as this owner's ship draws it: tier from the block's mark + the owner's in-place upgrade research
    /// (player: TechContent; rival: FactionResearch), civ = the owner's species. owner null = the player.
    /// MAIN THREAD ONLY (reads research); pass the result, or its tier / civ, into worker-thread builders.
    public static ShipBlockStyle ForOwner(ComponentDef c, Faction owner)
    {
        var b = For(c);
        if (c == null) return b;
        int sp = ShipComponents.SpeciesIndexOf(owner);
        return b.WithTier(ShipComponents.UpgradesFor(c, owner), sp >= 0 ? sp : b.civ);
    }

    /// ForOwner by component id (an id with no ComponentDef = its base style). Main thread only.
    public static ShipBlockStyle ForOwner(string id, Faction owner)
    {
        var c = ShipComponents.Get(id);
        return c != null ? ForOwner(c, owner) : For(id);
    }

    static readonly Dictionary<long, ShipBlockStyle> variants = new Dictionary<long, ShipBlockStyle>();

    /// This style with `upgrades` researched in-place upgrades and race `civ` (tier = mark + upgrades, clamped).
    /// Thread-safe and cached: the same arguments return the same immutable copy; the base itself when nothing
    /// changes. Call it on the base (For / ByIndex) — on a copy it re-bases from the copy's mark.
    public ShipBlockStyle WithTier(int upgrades, int civ)
    {
        upgrades = Mathf.Clamp(upgrades, 0, 15);
        civ = Mathf.Clamp(civ, -1, 15);
        if (upgrades == this.upgrades && civ == this.civ) return this;
        long key = ((long)index << 16) | ((long)upgrades << 8) | (long)(civ + 1);
        lock (gate)
        {
            if (index > 0 && variants.TryGetValue(key, out var have)) return have;
            var v = (ShipBlockStyle)MemberwiseClone();
            v.upgrades = upgrades;
            v.civ = civ;
            v.tier = ShipComponents.DrawnTier(mark, upgrades);
            if (index > 0) variants[key] = v;
            return v;
        }
    }

    /// The style numbered i by an earlier For (null if none).
    public static ShipBlockStyle ByIndex(int i)
    {
        lock (gate) return i > 0 && i < byIndex.Count ? byIndex[i] : null;
    }

    public static ShipBlockStyle Unknown
    {
        get
        {
            lock (gate)
            {
                if (unknown == null) unknown = Register(Make("", BlockMotif.Generic, BlockVariant.None, HueSpecial, Rgb(200, 170, 255)));
                return unknown;
            }
        }
    }

    static ShipBlockStyle Lookup(string id, ComponentDef c)
    {
        lock (gate)
        {
            if (byId.TryGetValue(id, out var found)) return found;
        }
        var def = c != null ? c : ShipComponents.Get(id);
        var made = Resolve(id, def);
        if (def != null)
        {
            made.mark = Mathf.Clamp(def.mark, 1, ShipComponents.MaxTier);
            made.tier = made.mark;
            made.civ = def.species >= 0 ? def.species : -1;
        }
        lock (gate)
        {
            if (byId.TryGetValue(id, out var raced)) return raced;
            byId[id] = made;
            return Register(made);
        }
    }

    static ShipBlockStyle Register(ShipBlockStyle s)
    {
        s.index = byIndex.Count;
        byIndex.Add(s);
        return s;
    }

    static ShipBlockStyle Resolve(string id, ComponentDef c)
    {
        string s = id.ToLowerInvariant();
        if (s == ShipDesign.FrameId) return Make(id, BlockMotif.Deck, BlockVariant.None, HueFrame, Rgb(255, 220, 90), true, 0, 0.35f);
        if (s.Contains("conduit"))
        {
            var cd = Make(id, BlockMotif.Conduit, BlockVariant.None, HueFrame, Rgb(255, 214, 80), true, 0, 0.35f);
            cd.SetAccent(Rgb(236, 196, 70));
            return cd;
        }
        if (s.Contains("radiator")) return Make(id, BlockMotif.Fins, BlockVariant.None, Rgb(214, 120, 96), Rgb(255, 120, 60), height: 0.8f);
        if (s.Contains("magazine")) return Make(id, BlockMotif.Magazine, BlockVariant.None, Rgb(214, 128, 84), Rgb(255, 90, 60));
        if (s.StartsWith("ftl_drive") || (c != null && c.ftlDrive > 0f))
        {
            // FTL drives: a coil ring round a blue core (not a reactor's yellow, not the cloak's violet).
            bool compact = s.Contains("compact") || (c != null && c.ftlDrive >= 2f);
            var wd = Make(id, BlockMotif.WarpCore, compact ? BlockVariant.WarpCompact : BlockVariant.Warp, Rgb(118, 128, 255), Rgb(140, 230, 255), height: 0.9f);
            wd.SetAccent(Rgb(84, 150, 255));
            return wd;
        }
        if (s.Contains("targeting")) return Make(id, BlockMotif.Crosshair, BlockVariant.None, HueSensor, Rgb(120, 255, 150));
        var v2 = ResolveV2(id, s);
        if (v2 != null) return v2;

        ComponentKind kind;
        if (c != null) kind = c.kind;
        else if (s.StartsWith("arm_")) kind = ComponentKind.Armor;
        else if (s.StartsWith("thr_")) kind = ComponentKind.Thruster;
        else if (s.StartsWith("pwr_")) kind = ComponentKind.Power;
        else if (s.Contains("shield")) kind = ComponentKind.Shield;
        else if (s.Contains("sensor") || s.Contains("scope") || s.Contains("science")) kind = ComponentKind.Sensor;
        else if (s.StartsWith("bay_")) kind = ComponentKind.Bay;
        else if (s.StartsWith("pd_")) kind = ComponentKind.PointDefense;
        else if (s.Contains("control") || s.Contains("bridge")) kind = ComponentKind.Command;
        else return Make(id, BlockMotif.Generic, BlockVariant.None, HueSpecial, Rgb(200, 170, 255));

        switch (kind)
        {
            case ComponentKind.Weapon:
            {
                var fam = c != null ? c.family : WeaponFamily.Kinetic;
                if (c != null && c.spinal)
                {
                    if (fam == WeaponFamily.PlanetBuster) return Make(id, BlockMotif.Spinal, BlockVariant.Cracker, HueBuster, Rgb(255, 80, 90), height: 0.8f);
                    if (fam == WeaponFamily.Energy) return Make(id, BlockMotif.Spinal, BlockVariant.SpinalLance, HueEnergy, Rgb(255, 150, 240), height: 0.8f);
                    return Make(id, BlockMotif.Spinal, BlockVariant.SpinalRail, HueKinetic, Rgb(140, 220, 255), height: 0.8f);
                }
                switch (fam)
                {
                    case WeaponFamily.Energy:
                        if (s.StartsWith("ion")) return Make(id, BlockMotif.Barrels, BlockVariant.Ion, HueEnergy, Rgb(130, 200, 255), height: 0.85f);
                        if (s.Contains("xeno")) return Make(id, BlockMotif.Barrels, BlockVariant.Xeno, HueEnergy, Rgb(140, 255, 120), height: 0.85f);
                        return Make(id, BlockMotif.Barrels, BlockVariant.Laser, HueEnergy, Rgb(255, 120, 220), height: 0.85f);
                    case WeaponFamily.Explosive:
                        if (s.Contains("torpedo")) return Make(id, BlockMotif.Torpedo, BlockVariant.None, HueExplosive, Rgb(255, 170, 90));
                        return Make(id, BlockMotif.MissileCells, BlockVariant.None, HueExplosive, Rgb(255, 80, 60), height: 0.75f);
                    case WeaponFamily.Hangar: return Make(id, BlockMotif.HangarDoor, BlockVariant.None, HueHangar, Rgb(140, 255, 220));
                    case WeaponFamily.PlanetBuster: return Make(id, BlockMotif.Barrels, BlockVariant.Cracker, HueBuster, Rgb(255, 80, 90), height: 0.9f);
                    case WeaponFamily.Bombard: return Make(id, BlockMotif.Barrels, BlockVariant.Mortar, HueBombard, Rgb(255, 180, 90), height: 0.85f);
                    default:
                        if (s.Contains("rail")) return Make(id, BlockMotif.Barrels, BlockVariant.Rail, HueKinetic, Rgb(140, 220, 255), height: 0.85f);
                        return Make(id, BlockMotif.Barrels, BlockVariant.Twin, HueKinetic, Rgb(255, 210, 120), height: 0.85f);
                }
            }
            case ComponentKind.PointDefense:
            {
                var v = c != null && c.pd == PdType.Flak ? BlockVariant.Flak : c != null && c.pd == PdType.Pdc ? BlockVariant.Pdc : BlockVariant.Tracking;
                return Make(id, BlockMotif.BallTurret, v, HuePd, Rgb(255, 200, 120), height: 0.8f);
            }
            case ComponentKind.Power:
                if (s.Contains("fusion")) return Make(id, BlockMotif.RingCore, BlockVariant.Fusion, HuePower, Rgb(255, 196, 110), height: 0.9f);
                if (s.Contains("antimatter")) return Make(id, BlockMotif.RingCore, BlockVariant.Antimatter, HuePower, Rgb(255, 110, 230), height: 0.9f);
                if (s.Contains("zpe_link")) return Make(id, BlockMotif.RingCore, BlockVariant.ZpeLink, HuePower, Rgb(190, 160, 255), height: 0.9f);
                if (s.Contains("zpe")) return Make(id, BlockMotif.RingCore, BlockVariant.Zpe, HuePower, Rgb(200, 175, 255), height: 0.9f);
                return Make(id, BlockMotif.RingCore, BlockVariant.Fission, HuePower, Rgb(200, 255, 110), height: 0.9f);
            case ComponentKind.Thruster:
                if (s == "thr_am") return Make(id, BlockMotif.NozzleBell, BlockVariant.Exotic, HueThruster, Rgb(255, 130, 235));
                if (s == "thr_ion" || s == "thr_plasma" || s == "thr_grav" || s == "thr_elec")
                    return Make(id, BlockMotif.NozzleBell, BlockVariant.Blue, HueThruster, Rgb(120, 200, 255));
                if (s == "thr_ntr") return Make(id, BlockMotif.NozzleBell, BlockVariant.Hot, HueThruster, Rgb(255, 236, 120));
                return Make(id, BlockMotif.NozzleBell, BlockVariant.Chem, HueThruster, Rgb(255, 170, 70));
            case ComponentKind.Armor:
                if (c != null && c.armor <= 0f)   // bare structure under another id: deck
                    return Make(id, BlockMotif.Deck, BlockVariant.None, HueFrame, Rgb(255, 220, 90), true, 0, 0.35f);
                if (s.Contains("reactive")) return Make(id, BlockMotif.Plates, BlockVariant.Reactive, Rgb(132, 138, 104), Rgb(250, 210, 90), true, 1, 0.55f);
                if (s.Contains("ablative")) return Make(id, BlockMotif.Plates, BlockVariant.Ablative, Rgb(168, 158, 140), Rgb(255, 190, 120), true, 1, 0.55f);
                if (s.Contains("spaced")) return Make(id, BlockMotif.Plates, BlockVariant.Spaced, Rgb(112, 130, 150), Rgb(160, 220, 255), true, 1, 0.55f);
                if (s.Contains("crystal")) return Make(id, BlockMotif.Plates, BlockVariant.Crystal, Rgb(92, 168, 188), Rgb(190, 250, 255), true, 1, 0.55f);
                if (s.Contains("living")) return Make(id, BlockMotif.Plates, BlockVariant.Living, Rgb(104, 134, 92), Rgb(190, 255, 150), true, 1, 0.55f);
                if (s.Contains("monolith")) return Make(id, BlockMotif.Plates, BlockVariant.Monolith, Rgb(86, 92, 104), Rgb(200, 210, 230), true, 1, 0.6f);
                if (s.Contains("neutron")) return Make(id, BlockMotif.Plates, BlockVariant.Neutronium, Rgb(58, 52, 76), Rgb(190, 140, 255), true, 1, 0.65f);
                return Make(id, BlockMotif.Plates, BlockVariant.Composite, Rgb(124, 136, 152), Rgb(200, 220, 255), true, 1, 0.55f);
            case ComponentKind.Shield: return Make(id, BlockMotif.DomeArc, BlockVariant.None, HueShield, Rgb(150, 225, 255), height: 0.8f);
            case ComponentKind.Sensor:
                // Survey Scopes (science_lab, moved to Sensors 2026-12-10): receiver dish + telescopes, not a sensor dish.
                if ((c != null && c.sensor <= 0f && (c.survey > 0f || c.anomaly > 0f)) || (c == null && (s.Contains("scope") || s.Contains("science"))))
                    return Make(id, BlockMotif.Scope, BlockVariant.None, HueScope, Rgb(200, 255, 232), height: 0.8f);
                if (c != null && c.sensor >= 50f) return Make(id, BlockMotif.Dish, BlockVariant.Deep, HueSensor, Rgb(150, 255, 200), height: 0.9f);
                return Make(id, BlockMotif.Dish, BlockVariant.Mast, HueSensor, Rgb(150, 255, 200), height: 0.9f);
            case ComponentKind.Bay:
                if (c != null && c.mining > 0f && c.labor > 0f) return Make(id, BlockMotif.Gear, BlockVariant.Factory, HueBay, Rgb(255, 190, 110));
                if ((c != null && c.mining > 0f) || s.Contains("mining")) return Make(id, BlockMotif.Drill, BlockVariant.None, HueBay, Rgb(255, 190, 110));
                if ((c != null && (c.survey > 0f || c.anomaly > 0f)) || s.Contains("lab")) return Make(id, BlockMotif.Pods, BlockVariant.None, HueScope, Rgb(120, 255, 170));
                if ((c != null && c.labor > 0f) || s.Contains("construction")) return Make(id, BlockMotif.Hatch, BlockVariant.None, HueBay, Rgb(255, 200, 90));
                return Make(id, BlockMotif.CrateGrid, BlockVariant.Cargo, HueBay, Rgb(255, 200, 110));
            case ComponentKind.Command:
                if (s.Contains("net")) return Make(id, BlockMotif.ConsoleStrip, BlockVariant.FleetNet, HueCommand, Rgb(200, 170, 255), height: 1.1f);
                if (s.Contains("command") || (c != null && c.flagshipOnly))
                {
                    var br = Make(id, BlockMotif.ConsoleStrip, BlockVariant.Bridge, HueCommand, Rgb(140, 230, 255), height: 1.1f);
                    br.SetAccent(Rgb(236, 196, 96));   // gold trim: the flagship's bridge
                    return br;
                }
                return Make(id, BlockMotif.ConsoleStrip, BlockVariant.ControlRoom, HueCommand, Rgb(140, 230, 255), height: 1.1f);
            case ComponentKind.Special: return Make(id, BlockMotif.Lens, BlockVariant.None, HueSpecial, Rgb(200, 170, 255));
            default: return Make(id, BlockMotif.Generic, BlockVariant.None, HueSpecial, Rgb(200, 170, 255));
        }
    }

    /// The tech tree v2 blocks (§2.5 / §2.8, ShipComponents B1) by exact id: the family motif plus their own
    /// variant. null = not one of them.
    static ShipBlockStyle ResolveV2(string id, string s)
    {
        switch (s)
        {
            // weapons
            case "gauss": return Make(id, BlockMotif.Barrels, BlockVariant.Gauss, HueKinetic, Rgb(120, 200, 255), height: 0.9f);
            case "rail_tr_coil": return Make(id, BlockMotif.Barrels, BlockVariant.Coil, HueKinetic, Rgb(140, 220, 255), height: 0.85f);
            case "plasma_cannon": return Make(id, BlockMotif.Barrels, BlockVariant.Plasma, HueEnergy, Rgb(200, 150, 255), height: 0.9f);
            case "py_resonance": return Make(id, BlockMotif.Barrels, BlockVariant.Resonance, HueEnergy, Rgb(255, 150, 80), height: 0.9f);
            case "laser_cr_ice": return Make(id, BlockMotif.Barrels, BlockVariant.IceLaser, HueEnergy, Rgb(170, 230, 255), height: 0.85f);
            case "missile_swarm": return Make(id, BlockMotif.MissileCells, BlockVariant.Swarm, HueExplosive, Rgb(255, 120, 70), height: 0.75f);
            case "sy_seedpod": return Make(id, BlockMotif.MissileCells, BlockVariant.SeedPod, HueExplosive, Rgb(180, 255, 120), height: 0.75f);
            case "torpedo_am": return Make(id, BlockMotif.Torpedo, BlockVariant.AmWarhead, HueExplosive, Rgb(255, 90, 220));
            case "hangar_heavy": return Make(id, BlockMotif.HangarDoor, BlockVariant.HeavyDeck, HueHangar, Rgb(140, 255, 220), height: 0.8f);
            case "hangar_aq_brood": return Make(id, BlockMotif.HangarDoor, BlockVariant.Brood, HueHangar, Rgb(120, 240, 255));
            case "pd_laser": return Make(id, BlockMotif.BallTurret, BlockVariant.LaserPd, HuePd, Rgb(255, 130, 210), height: 0.8f);
            // plating (skins, raised)
            case "arm_adaptive": return Make(id, BlockMotif.Plates, BlockVariant.Adaptive, Rgb(118, 132, 150), Rgb(150, 230, 255), true, 1, 0.55f);
            case "arm_tr_modular": return Make(id, BlockMotif.Plates, BlockVariant.Modular, Rgb(128, 138, 150), Rgb(210, 225, 255), true, 1, 0.55f);
            case "arm_aq_hydraulic": return Make(id, BlockMotif.Plates, BlockVariant.Hydraulic, Rgb(96, 140, 150), Rgb(140, 240, 255), true, 1, 0.55f);
            case "arm_py_slag": return Make(id, BlockMotif.Plates, BlockVariant.Slag, Rgb(78, 68, 64), Rgb(255, 130, 60), true, 1, 0.6f);
            case "arm_py_carapace": return Make(id, BlockMotif.Plates, BlockVariant.Carapace, Rgb(92, 72, 62), Rgb(255, 150, 70), true, 1, 0.65f);
            case "arm_sy_bark": return Make(id, BlockMotif.Plates, BlockVariant.Bark, Rgb(110, 96, 72), Rgb(170, 240, 120), true, 1, 0.55f);
            // shields, reactors, drives
            case "shield_phased": return Make(id, BlockMotif.DomeArc, BlockVariant.Phased, HueShield, Rgb(170, 200, 255), height: 0.85f);
            case "shield_aq_film": return Make(id, BlockMotif.DomeArc, BlockVariant.Film, HueShield, Rgb(130, 240, 240), height: 0.8f);
            case "pwr_py_magma": return Make(id, BlockMotif.RingCore, BlockVariant.Magma, HuePower, Rgb(255, 120, 50), height: 0.9f);
            case "pwr_cr_supercool": return Make(id, BlockMotif.RingCore, BlockVariant.Supercool, HuePower, Rgb(150, 220, 255), height: 0.9f);
            case "thr_sy_sail": return Make(id, BlockMotif.NozzleBell, BlockVariant.Sail, HueThruster, Rgb(255, 240, 170));
            // sensors and scopes
            case "sensor_array": return Make(id, BlockMotif.Dish, BlockVariant.PhasedArray, HueSensor, Rgb(150, 255, 200), height: 0.9f);
            case "sensor_aq_sonar": return Make(id, BlockMotif.Dish, BlockVariant.Sonar, HueSensor, Rgb(120, 230, 255), height: 0.9f);
            case "sensor_cr_lens": return Make(id, BlockMotif.Dish, BlockVariant.CrystalLens, HueSensor, Rgb(190, 240, 255), height: 0.9f);
            case "scope_drone": return Make(id, BlockMotif.Scope, BlockVariant.Drones, HueScope, Rgb(200, 255, 232), height: 0.8f);
            // bays
            case "bay_core_drill": return Make(id, BlockMotif.Drill, BlockVariant.CoreDrill, HueBay, Rgb(255, 170, 90));
            case "bay_container": return Make(id, BlockMotif.CrateGrid, BlockVariant.Container, HueBay, Rgb(255, 200, 110));
            // command (gold trim, like the Command Bridge)
            case "command_nexus":
            {
                var nx = Make(id, BlockMotif.ConsoleStrip, BlockVariant.Nexus, HueCommand, Rgb(140, 230, 255), height: 1.2f);
                nx.SetAccent(Rgb(236, 196, 96));
                return nx;
            }
            case "command_tr_cic":
            {
                var ci = Make(id, BlockMotif.ConsoleStrip, BlockVariant.Cic, HueCommand, Rgb(120, 210, 255), height: 1.1f);
                ci.SetAccent(Rgb(236, 196, 96));
                return ci;
            }
            default: return null;
        }
    }
}
