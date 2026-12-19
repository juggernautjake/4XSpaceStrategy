using System.Collections.Generic;
using UnityEngine;

// Structures placed ON a planet's surface grid, as opposed to the abstract colony buildings.
// IMPORTANT: append only — the ordinal is serialized.
public enum SurfaceBuildingType
{
    // The comments below mark the order these were ADDED in, which is the only thing this enum's order is
    // allowed to mean — the ordinals are serialized, so nothing here may ever be reordered to match how
    // the build menu groups things. For what a structure is FOR, read its SurfaceBuildingCategory; the
    // two deliberately do not line up, and chasing them into agreement would corrupt every save.
    Mine, Farm, GeothermalPlant, SolarArray, WindFarm,
    Habitat, Factory, ResearchOutpost, Spaceport, Refinery,
    ColonyShipBase, PlanetCapitol,
    StorageDepot, PowerDistribution,
    SurfaceShipyard,
    HydroPlant,
    // Grown by the population itself, never placed (see CityGrowth)
    Settlement, Town, City,
    // The power grid (see PowerGrid.cs)
    PowerNode, Capacitor, CombustionPlant, SteamTurbine, FissionReactor, FusionReactor,
    // The proper laboratory, above the Research Lab — which is the ResearchOutpost member above. The
    // display name and the member name deliberately differ: the member's ORDINAL is in every save, so
    // renaming the type to match a caption would be a save-format change for the sake of a word.
    // Appended, like everything else here, for the same reason.
    ResearchCenter,
    // 2026-12-08 core-systems outline. Road is painted from the toolbox only (toolboxOnly); the Storage
    // Facility is the 1x1 storage tile; the Logistics Hub extends the city limits; the Deep Core Mine
    // harvests World Material; the last three are the limited (one per empire) high-tier buildings.
    Road, StorageFacility, LogisticsHub, DeepCoreMine, PlanetaryAdministration, OrbitalFoundry, DeepSpaceArray,
    // 2026-12-09: the specialised research buildings, one per research field (see researchMix).
    ParticleAccelerator, ProvingGrounds, CulturalInstitute,
    // 2026-12-09: the developed-world housing that replaces the Habitat once a world's seat is a Planet
    // Capitol (the Habitat stays as frontier housing under a Colony Ship Base), and the City Center — a
    // placeable secondary seat (its tech), which is also what a player-founded Town upgrades into.
    CityBlock, CityCenter,
    // 2026-12-09: drinking water (WaterSupply). The Desalination Plant stands on a coast and draws from
    // the open sea; the Hydro Pump stands by a lake or river. Both read the Hydro Index for their output.
    DesalinationPlant, HydroPump,
    // 2026-12-09: the farm's support building (SupportBuildings), beside the Refinery (mines) and Power
    // Distribution (plants).
    IrrigationHub,
    // 2026-12-09: SPECIES-UNIQUE buildings (SurfaceBuildingInfo.requiredSpecies) — each race's own
    // architecture, offered in the tray only to that species. Terrans: Arcology. Aquarii: Tidal Generator,
    // Spawning Reef. Pyrothians: Magma Forge, Resonance Spire. Cryithn: Deep Archive, Cryo Vault. Sylvans:
    // Sun Grove, Mother Tree. Appended (ordinals are in saves) like everything above.
    Arcology, TidalGenerator, SpawningReef, MagmaForge, ResonanceSpire, DeepArchive, CryoVault, SunGrove, MotherTree,
    // 2026-12-14 (transport plan, outline §3 "150% interstate highways"): the fast road. Painted from the
    // toolbox like Road (toolboxOnly), counts as road everywhere a road counts (CityFreight.IsRoad).
    Interstate
}

// What a structure is FOR. The build menu is a row of coloured tabs over this, so a long catalogue stays
// navigable and you can find "the thing that makes power" without reading every card.
//
// SAFE TO REORDER AND RENAME, unlike SurfaceBuildingType next door. A category is a property of the
// DATABASE, not of a placed building: saves store a building's `type` ordinal and look its category up
// on load, so moving a structure between categories changes a menu and nothing else. (SurfaceBuildingType
// itself must never be reordered — those ordinals ARE in every save.)
//
// The set is the spec's five, plus Industry. Industry earns its place because Mine, Factory and Refinery
// have no honest home in the other five: filing a mine under Agriculture would make the tab mean
// "resources" while saying "agriculture", and a category whose name lies is worse than one more tab.
public enum SurfaceBuildingCategory { Civil, Electrical, Agriculture, Science, Industry, Military }

// The colour each category is drawn in — its tab, and the rule under its heading.
//
// This is the one place the mapping lives, so the tab, the card and anything that grows later can never
// drift apart. Chosen to stay legible on the dark panel background (UITheme.RowBg) and, as far as five
// hues allow, to stay distinguishable to the most common forms of colour blindness: the red/green pair
// that deuteranopia collapses (Military/Agriculture) is separated hard by BRIGHTNESS as well as hue, and
// no category is identified by colour alone — every tab carries its name.
public static class SurfaceBuildingCategoryStyle
{
    public static Color Of(SurfaceBuildingCategory c)
    {
        switch (c)
        {
            case SurfaceBuildingCategory.Civil:       return new Color(0.95f, 0.60f, 0.22f);  // orange
            case SurfaceBuildingCategory.Electrical:  return new Color(0.97f, 0.85f, 0.30f);  // yellow
            case SurfaceBuildingCategory.Agriculture: return new Color(0.45f, 0.82f, 0.40f);  // green
            case SurfaceBuildingCategory.Science:     return new Color(0.38f, 0.55f, 0.92f);  // dark blue, lifted
                                                                                              // enough to read on dark
            case SurfaceBuildingCategory.Industry:    return new Color(0.68f, 0.72f, 0.78f);  // steel
            case SurfaceBuildingCategory.Military:    return new Color(0.90f, 0.35f, 0.35f);  // red
            default:                                  return new Color(0.80f, 0.80f, 0.80f);
        }
    }

    /// The tab label. Held here beside the colour rather than in the UI, so adding a category means
    /// editing one file.
    public static string Name(SurfaceBuildingCategory c)
    {
        switch (c)
        {
            case SurfaceBuildingCategory.Civil:       return "CIVIL";
            case SurfaceBuildingCategory.Electrical:  return "ELECTRICAL";
            case SurfaceBuildingCategory.Agriculture: return "AGRICULTURE";
            case SurfaceBuildingCategory.Science:     return "SCIENCE";
            case SurfaceBuildingCategory.Industry:    return "INDUSTRY";
            case SurfaceBuildingCategory.Military:    return "MILITARY";
            default:                                  return c.ToString().ToUpper();
        }
    }

    /// One line on what belongs here, shown under the tab row so an empty or unfamiliar category still
    /// explains itself rather than reading as a bug.
    public static string Blurb(SurfaceBuildingCategory c)
    {
        switch (c)
        {
            case SurfaceBuildingCategory.Civil:       return "Where people live, govern and store what they have.";
            case SurfaceBuildingCategory.Electrical:  return "Everything that makes power, and everything that carries it.";
            case SurfaceBuildingCategory.Agriculture: return "Food and drinking water for the people on the ground you have made liveable.";
            case SurfaceBuildingCategory.Science:     return "Study of the world itself.";
            case SurfaceBuildingCategory.Industry:    return "Digging things up and turning them into other things.";
            case SurfaceBuildingCategory.Military:    return "Defence, and the yards that put ships into the sky.";
            default:                                  return "";
        }
    }
}

// One surface structure: its footprint SHAPE, what index makes it efficient, and what it produces.
//
// Footprints are tetromino-like so that developing a world is a packing puzzle: an L-shaped mine can be
// rotated to tuck around a 2x2 geothermal plant, and a dense city is one you fitted together well.
public class SurfaceBuildingInfo
{
    public SurfaceBuildingType type;
    public SurfaceBuildingCategory category;

    // NAME AND DESCRIPTION ARE SPECIES-AWARE (2026-12-10, Systems/SpeciesEconomy.cs): the player's race's
    // profile may rename a type and put a line in front of its description — for a Sylvan player a type reads in their words (Planet Capitol -> "Mother Tree", Town -> "Great Seedling",
    // Mine -> "Root Tap" ...) everywhere the UI reads `name`, with a line of Sylvan flavour in front of
    // the description. The authored words are BaseName / BaseDescription. No allocation per read: the
    // Sylvan names are literals and the flavoured description is cached.
    string baseName, baseDescription, sylvanDescription, sylvanDescriptionOf;
    // 2026-12-14: the blurb the cached description was built with. With only the Sylvans having blurbs the
    // cache never saw two different ones; now four more races do, so a species switch (SpeciesManager.Select,
    // a load) must rebuild it rather than keep the last race's line in front.
    string sylvanBlurbOf;
    public string name
    {
        get
        {
            var s = SpeciesEconomy.NameOf(type);
            return s ?? baseName;
        }
        set { baseName = value; }
    }
    public string description
    {
        get
        {
            var blurb = SpeciesEconomy.BlurbOf(type);
            if (blurb == null) return baseDescription;
            if (sylvanDescription == null || !ReferenceEquals(sylvanDescriptionOf, baseDescription)
                || !string.Equals(sylvanBlurbOf, blurb))
            {
                sylvanDescription = blurb + baseDescription;
                sylvanDescriptionOf = baseDescription;
                sylvanBlurbOf = blurb;
            }
            return sylvanDescription;
        }
        set { baseDescription = value; }
    }
    public string BaseName => baseName;
    public string BaseDescription => baseDescription;

    // Footprint cells, relative to the building's origin, before rotation.
    //
    // Still authored for EVERY class, including the ones the player now draws freely. It is the shape a
    // Fixed building is, the shape CityGrowth places programmatically, the thumbnail the build tray
    // draws, and the fallback footprint for every building saved before drawing existed. What it stopped
    // being is the only footprint a player can have.
    public Vector2Int[] shape;

    // ---- How this class is drawn ----
    //
    // The fewest tiles it can be built with, and what family of shape it has to be. See BuildShapeRules,
    // which is where both are enforced; these are just the authored numbers.
    //
    // The default is a 1-tile Free building, which is the permissive case, so anything added later that
    // forgets to set them is buildable rather than silently impossible to place.
    public int minTiles = 1;
    public BuildDrawMode drawMode = BuildDrawMode.Free;

    // One per world (a capitol, a shipyard). Upgrades replace rather than stack.
    //
    // This is now the ONLY cap on how many of a class a world may hold. Its counterpart `allowMultiple`
    // is gone with the blanket one-of-each rule it opted out of (see SurfaceBuildManager) — with no cap
    // to escape, a flag saying "this one may be built more than once" described the default and read as
    // though the classes without it were still limited.
    public bool uniquePerWorld = false;

    // ---- Power ----
    // How far this structure LIGHTS GROUND, in tiles, measured from any cell of its own footprint.
    // 0 = it doesn't project a grid at all. See PowerGrid.cs: overlapping light is what makes two
    // projectors one grid, so this number is the whole topology of a world's electricity.
    public float powerRange = 0f;

    // What this structure DEMANDS to run at full output. A building on a grid that can't meet its draw
    // browns out; one no grid reaches at all falls back to PowerGrid.UnpoweredFactor.
    public float powerDraw = 0f;

    // Capacitor buffer: how much energy this can bank for its grid. Surplus charges it, a deficit drains
    // it. This is what lets an intermittent grid (solar, wind) carry a load it can't instantaneously meet.
    public float powerStorage = 0f;

    // The tech that unlocks this structure, or null for the ones you start with. Mirrors
    // TerraformProjectInfo.requiredTech — same field name, same null-means-free rule, checked in CanPlace.
    public string requiredTech = null;

    // The type this upgrades INTO, if any. A Colony Ship Base becomes a Planet Capitol in place —
    // same footprint, so the upgrade never has to find new room for itself.
    public SurfaceBuildingType? upgradesTo = null;
    public int upgradeMetal, upgradeEnergy;

    // Storage: how much this adds to the empire's stockpile ceiling, per resource.
    public float storageCapacity = 0f;

    // Power distribution: fractional output boost given to ENERGY producers whose footprint touches
    // this one. The reason to pack a grid tightly rather than sprawl.
    public float adjacencyPowerBonus = 0f;

    // The survey index that decides how well this building performs where you put it. None = the
    // building doesn't care about terrain (a habitat is a habitat anywhere).
    public SurfaceIndexKind index = SurfaceIndexKind.None;

    // ---- Siting requirements ----
    // The hard floor on `index` below which this thing cannot be built AT ALL — a geothermal plant on
    // cold rock isn't inefficient, it's pointless. This is an ABSOLUTE threshold, deliberately: a
    // frozen world genuinely may not have a single viable geothermal site, and pretending otherwise by
    // grading on a curve would be a lie. The "best 10% here" highlight is separate and relative, so you
    // can always see where a world's best sites ARE even when none of them qualify.
    public float minIndex = 0f;

    // Must sit on (or off) water. Hydro plants need it; nothing else may touch it.
    public bool requiresWater = false;

    /// Why this class needs the ground it needs — shown on the card so a refusal is never a mystery.
    public string siteRequirement;

    public int costMetal, costEnergy;
    public float buildTime;

    // Output at 100% efficiency, per second. Efficiency is the average of `index` across the footprint,
    // so WHERE you put it matters as much as whether you built it.
    public float metalPerSec, energyPerSec, waterPerSec, researchPerSec, popGrowthPerSec;

    public bool allowsWater = false;   // most structures need dry ground

    /// May an AQUATIC species (Species.aquatic — the Aquarii) build this on water tiles? Set for the
    /// structures that are about people, administration and machinery rather than the ground under them:
    /// the capitol and the landed colony hull, housing and grown settlements, depots, labs, factories,
    /// the spaceport and shipyard, the grid's relays, banks and reactors, steam turbines and seafloor
    /// geothermal vents, and farms (kelp beds — SurfaceIndex reads open water as fertile for them). NOT
    /// set for what must stand on land: a mine or a combustion plant needs mineral ground, panels and
    /// turbines need air and sun, a dam needs relief. Other species still need dry ground for all of it
    /// (SurfaceBuildManager.WaterAllowed). `allowsWater` stays the everyone-may flag.
    public bool aquaticWater = false;

    // Hit points at level 1. Bigger, heavier structures are tougher.
    public int baseHealth = 100;

    /// WHICH research fields this building's research goes to, as weights (x Physics, y Society,
    /// z Engineering; normalised when used). ZERO means GENERAL research, shared out by the empire's focus
    /// sliders — what the Research Lab, Research Centre and cities make, i.e. "some of each". The
    /// specialised buildings (Particle Accelerator, Proving Grounds, Cultural Institute) set it, so where
    /// a player builds them decides which field grows. See SurfaceOutput.ResearchSplit.
    public Vector3 researchMix = Vector3.zero;

    /// Placed from the surface toolbox, never from the Build tray (roads — outline §1: "placed from a
    /// dedicated toolbox button, not civic buildings").
    public bool toolboxOnly = false;
    /// No longer built (2026-12-09: the Storage Depot, replaced by the Storage Facility). The ordinal
    /// stays because saves hold it; old ones are converted on load (MigrateRetired) and the type is
    /// never offered in the Build tray.
    public bool retired = false;
    /// Limited: one per EMPIRE, not per world (the outline's high-tier research buildings).
    public bool empireUnique = false;

    /// SPECIES-UNIQUE (2026-12-09): the SpeciesDatabase index of the only species that may build this, or
    /// -1 for everyone. The builder is always the player (SpeciesManager.Current); the tray hides the card
    /// for every other species (SurfaceBuildManager.OfferedOn) and CanPlaceType refuses it. A standing one
    /// keeps working whoever owns the world later — the gate is on building, not on running.
    public int requiredSpecies = -1;

    /// PRE-SPACE AGE ONLY (2026-12-18, decisions-2026-12-18b "Power"): the most primitive plants (Combustion
    /// Plant, Steam Turbine) are built only by civilisations that have not reached space (Faction.era ==
    /// CivEra.PreSpaceAge — AI empires that may be added later). The player and every space-age rival never
    /// build new ones (SurfaceBuildingDatabase.EraAllows: OfferedOn / CanPlaceType). Standing ones in a save keep
    /// working: the gate is on building, not on running — like requiredSpecies and retired.
    public bool preSpaceAgeOnly = false;

    public Color color;                // how it reads on the map

    public SurfaceBuildingInfo(SurfaceBuildingType t, SurfaceBuildingCategory cat, string n, string d,
                               Vector2Int[] shape, SurfaceIndexKind index, int cm, int ce, float bt, Color color)
    {
        type = t; category = cat; name = n; description = d; this.shape = shape; this.index = index;
        costMetal = cm; costEnergy = ce; buildTime = bt; this.color = color;
        // Toughness follows footprint: a nine-tile spaceport is a far harder thing to knock down than
        // a three-tile mine. Individual entries can override this after construction.
        baseHealth = 60 + shape.Length * 25;
    }

    public int Cells => shape.Length;
}

// A structure actually standing on a world.
[System.Serializable]
public class PlacedBuilding
{
    public int type;          // SurfaceBuildingType
    public int x, y;          // origin cell
    public int rotation;      // 0..3, in 90° steps
    public float efficiency;  // 0..1: the footprint's average index score, set at placement and re-read when terraforming
                              // changes the ground (2026-12-14 Index 2.0, Index2.Recheck); OutputMult turns it into x0.75..x1.25

    // Tech level, 1..MaxLevel. Upgrading raises output and toughness — the same "a tier buys you more"
    // ladder the shipyard and research centre already use.
    public int level = 1;

    // Condition, 0..1 of this building's maximum. Earthquakes on tectonically-active worlds now damage
    // structures near fault lines (see EarthquakeManager), lowering this; a structure driven to 0 is
    // demolished. It scales OutputMult below, so a damaged building really does produce less until it's
    // rebuilt. Round-trips through save/load, so damage persists.
    public float health = 1f;

    // Energy banked in this structure, if it's a capacitor. Held per BUILDING rather than per grid
    // because a grid is derived and has no identity that could survive a save — or a merge. Charge
    // living in the capacitor means a grid's reserve is exactly the capacitors standing on it, so when
    // two grids join, their banks join too, with nothing to reconcile.
    public float stored = 0f;

    // ============================================================================================
    // THE FOOTPRINT THE PLAYER DREW
    //
    // Buildings are no longer fixed tetrominoes: you pick a type and paint the tiles it occupies, and
    // everything about the building — cost, build time, upkeep, output, the Labor it ties up — scales
    // with how many you painted (see BuildScaling).
    //
    // So the shape has to live on the BUILDING rather than on its type. Stored as two flat int lists
    // rather than a List<Vector2Int>: BodyDTO holds PlacedBuilding directly and JsonUtility walks the
    // TYPE graph, so nested container types are exactly the shape that tripped the serialization depth
    // limit on moons (see BodyDTO.parentId). Flat lists have no such graph.
    //
    // EMPTY MEANS "USE THE AUTHORED SHAPE". That is what makes every world built before drawing existed
    // load unchanged, and what lets CityGrowth keep placing settlements programmatically without
    // inventing a footprint for them.
    public List<int> cellsX = new List<int>();
    public List<int> cellsY = new List<int>();

    // A TOWN THE PLAYER FOUNDED (2026-12-09), as opposed to one CityGrowth grew out of a settlement. Same
    // type and footprint; only a founded Town anchors its own build range (CapitalRange.AnchorRange), is
    // left alone by organic promotion, and may be upgraded into a City Center. False in every older save,
    // which is exactly right: every Town in one was grown.
    public bool founded = false;

    public bool HasDrawnShape => cellsX != null && cellsY != null
                              && cellsX.Count > 0 && cellsX.Count == cellsY.Count;

    /// How many tiles this building occupies — the number every scaled figure is derived from.
    public int TileCount => HasDrawnShape ? cellsX.Count
                          : (SurfaceBuildingDatabase.Get(Type)?.shape?.Length ?? 1);

    /// Output multiplier from SIZE, on top of efficiency, condition and level.
    ///
    /// This is what makes a big building worth drawing. Without it a ten-tile farm cost twelve times as
    /// much, took twelve times as long, tied up ten Labor — and grew exactly as much food as a one-tile
    /// farm. Strictly worse in every dimension, which would have made the whole drawing mechanic a way
    /// to waste resources.
    ///
    /// 1 for anything not drawn, so every authored footprint and every settlement CityGrowth places
    /// behaves exactly as it always did.
    public float SizeMult => HasDrawnShape ? BuildScaling.OutputMultiplier(TileCount) : 1f;

    public void SetDrawnShape(List<Vector2Int> cells)
    {
        cellsX.Clear(); cellsY.Clear();
        if (cells == null) return;
        foreach (var c in cells) { cellsX.Add(c.x); cellsY.Add(c.y); }
        // The origin stays meaningful — overlays, hover and the power grid all ask "where is this
        // building" — so it is the first painted cell rather than something invented.
        if (cells.Count > 0) { x = cells[0].x; y = cells[0].y; }
    }

    public const int MaxLevel = 3;

    public SurfaceBuildingType Type => (SurfaceBuildingType)type;
    public SurfaceBuildingInfo Info => SurfaceBuildingDatabase.Get(Type);

    /// Output multiplier from tech level: 1.0 / 1.35 / 1.75.
    public float LevelMult => 1f + (Mathf.Clamp(level, 1, MaxLevel) - 1) * 0.375f;

    public int MaxHealth => Mathf.RoundToInt(Info.baseHealth * (1f + (Mathf.Clamp(level, 1, MaxLevel) - 1) * 0.5f));
    public int CurrentHealth => Mathf.RoundToInt(Mathf.Clamp01(health) * MaxHealth);
    public bool CanUpgrade => level < MaxLevel;

    /// Everything that scales a building's production: where you sited it, how good it is, and its
    /// condition — earthquake-damaged structures produce proportionally less until repaired/rebuilt.
    /// SizeMult folded in HERE rather than at each consumer, because there are six of them —
    /// TickOutput, ResearchPerSec, PopGrowthPerSec, PowerGrid's generation and draw, and storage — and
    /// one missed call site is a building that scales its cost but not its yield. Unchanged (x1) for
    /// anything that was not drawn.
    /// x the building's tech boost (Tech.buildingBoost -> TechEffects.BuildingTechMult, tech tree v2 A3; 1 = none).
    ///
    /// 2026-12-14 Index 2.0: the siting factor is no longer the raw 0..1 efficiency but base x multiplier
    /// (Index2.SitingYield: x0.75 .. x1.25 in 0.05 steps, x1.00 = the index's base output). `efficiency`
    /// itself still stores the footprint's average index score, so saves are unchanged. For a building that
    /// reads no index it is 1, exactly as before.
    public float OutputMult => Index2.SitingYield(Info != null ? Info.index : SurfaceIndexKind.None, efficiency) * LevelMult * Mathf.Clamp01(health) * SizeMult * TechEffects.BuildingTechMult(Type);

    /// Repair the record after a load. JsonUtility fills MISSING fields with 0, so a save written
    /// before levels/health existed comes back as level 0 / health 0 — a dead, non-existent tier.
    public void NormalizeAfterLoad()
    {
        if (level < 1) level = 1;
        if (level > MaxLevel) level = MaxLevel;
        if (health <= 0f) health = 1f;
        health = Mathf.Clamp01(health);

        // An empty capacitor is a legitimate state, so unlike level/health there's nothing to repair
        // here — 0 means 0. Only guard against a negative, and against a save written when this thing
        // held more than the current tier allows.
        //
        // The bounds check guards the line below it: `Info` indexes the database by this ordinal, so a
        // record from a LATER build would throw rather than be normalized. The loader drops such records
        // before it gets here (GameStateSerializer), so this is the belt to that braces — it keeps this
        // method safe to call on a record from anywhere, not only from a load that already screened it.
        if (stored < 0f) stored = 0f;
        if (type < 0 || type >= SurfaceBuildingDatabase.All.Length) return;
        float cap = Info.powerStorage * LevelMult;
        if (stored > cap) stored = cap;
    }
}

public static class SurfaceBuildingDatabase
{
    static SurfaceBuildingInfo[] _all;

    public static SurfaceBuildingInfo[] All { get { if (_all == null) Build(); return _all; } }
    public static SurfaceBuildingInfo Get(SurfaceBuildingType t) { if (_all == null) Build(); return _all[(int)t]; }

    static Vector2Int[] S(params int[] xy)
    {
        var list = new Vector2Int[xy.Length / 2];
        for (int i = 0; i < list.Length; i++) list[i] = new Vector2Int(xy[i * 2], xy[i * 2 + 1]);
        return list;
    }

    static void Build()
    {
        _all = new SurfaceBuildingInfo[System.Enum.GetValues(typeof(SurfaceBuildingType)).Length];

        // ================= GOVERNMENT =================
        // The colony ship doesn't vanish when it settles — it lands and becomes the colony's first
        // administration, and stays that until you can afford to build a real capitol around it.
        var shipBase = new SurfaceBuildingInfo(SurfaceBuildingType.ColonyShipBase, SurfaceBuildingCategory.Civil,
            "Colony Ship Base",
            "The grounded hull of the colony ship that settled this world, pressed into service as its first seat of government. Cramped and improvised — upgrade it to a Planet Capitol when the colony can afford one.",
            S(0, 0, 1, 0, 0, 1, 1, 1), SurfaceIndexKind.None, 0, 0, 0f, new Color(0.70f, 0.72f, 0.60f));
        shipBase.uniquePerWorld = true;
        shipBase.upgradesTo = SurfaceBuildingType.PlanetCapitol;
        shipBase.upgradeMetal = 180; shipBase.upgradeEnergy = 140;
        shipBase.popGrowthPerSec = 0.4f;
        shipBase.storageCapacity = 400f;   // the ship's own holds
        _all[(int)SurfaceBuildingType.ColonyShipBase] = shipBase;

        var capitol = new SurfaceBuildingInfo(SurfaceBuildingType.PlanetCapitol, SurfaceBuildingCategory.Civil,
            "Planet Capitol",
            "The seat of this world's government. Administers the colony properly: faster growth, real warehousing, and somewhere for the population to take its grievances.",
            S(0, 0, 1, 0, 0, 1, 1, 1), SurfaceIndexKind.None, 180, 140, 26f, new Color(0.95f, 0.85f, 0.45f));
        capitol.uniquePerWorld = true;
        capitol.popGrowthPerSec = 1.4f;
        capitol.storageCapacity = 1200f;
        _all[(int)SurfaceBuildingType.PlanetCapitol] = capitol;

        // ================= HARVESTING =================
        // L-tromino — tucks into the corner left by a square plant.
        _all[(int)SurfaceBuildingType.Mine] = new SurfaceBuildingInfo(SurfaceBuildingType.Mine, SurfaceBuildingCategory.Industry, "Mine",
            "Digs metal out of the ground. Put it on a rich seam: its yield is set by the Mineral Index under its footprint, and never changes once built.",
            S(0, 0, 0, 1, 1, 0), SurfaceIndexKind.Mineral, 60, 30, 16f, new Color(0.62f, 0.42f, 0.20f))
        { metalPerSec = 1.6f };

        // 2x3 block — farms want a lot of contiguous ground.
        _all[(int)SurfaceBuildingType.Farm] = new SurfaceBuildingInfo(SurfaceBuildingType.Farm, SurfaceBuildingCategory.Agriculture, "Farmland",
            "Feeds the colony and grows its population. Wants the greenest ground you can find — check the Fertile Index. Irrigation and processing need a modest amount of power, so keep it in reach of the grid.",
            S(0, 0, 1, 0, 0, 1, 1, 1, 0, 2, 1, 2), SurfaceIndexKind.Fertile, 45, 25, 14f, new Color(0.35f, 0.80f, 0.30f))
        { popGrowthPerSec = 1.8f };
        // NO WATER since 2026-12-09. Farmland used to "make" 0.3 water/s, and it was the only water income
        // in the game. Water is now drunk (WaterSupply) and collected by the Desalination Plant and the Hydro
        // Pump; a field that also filled the reservoirs would have made both of them optional.

        // O-tetromino — a compact 2x2 plant.
        _all[(int)SurfaceBuildingType.GeothermalPlant] = new SurfaceBuildingInfo(SurfaceBuildingType.GeothermalPlant, SurfaceBuildingCategory.Electrical, "Geothermal Plant",
            "Taps the pressure under the crust. On a vent, a hotspot or an active plate line it is the best power in the game; on quiet rock it is a waste of metal. Check the Geothermal Index.",
            S(0, 0, 1, 0, 0, 1, 1, 1), SurfaceIndexKind.Geothermal, 90, 40, 20f, new Color(1.00f, 0.45f, 0.15f))
        { energyPerSec = 2.6f, requiredTech = "EN_GEOTHERMAL" };   // early Engineering tech (2026-12-09)

        // I-tetromino — a long array of panels.
        _all[(int)SurfaceBuildingType.SolarArray] = new SurfaceBuildingInfo(SurfaceBuildingType.SolarArray, SurfaceBuildingCategory.Electrical, "Solar Array",
            "A run of panels. Thin air and long polar days beat equatorial noon, and dry ground is cloudless ground. Output falls a quarter for every atmosphere above Earth-normal and reaches nothing at five, so a thick-skied world cannot use them at all. Check the Solar Index.",
            S(0, 0, 1, 0, 2, 0, 3, 0), SurfaceIndexKind.Solar, 55, 20, 12f, new Color(0.95f, 0.90f, 0.45f))
        { energyPerSec = 1.5f };

        // T-tetromino.
        _all[(int)SurfaceBuildingType.WindFarm] = new SurfaceBuildingInfo(SurfaceBuildingType.WindFarm, SurfaceBuildingCategory.Electrical, "Wind Farm",
            "Turbines, which need AIR to turn: an airless world has no weather at all and a thick-aired one is a gale everywhere. Within that, wants exposure — ridgelines, coasts and open steppe. Check the Weather Index.",
            S(0, 0, 1, 0, 2, 0, 1, 1), SurfaceIndexKind.Wind, 50, 25, 12f, new Color(0.70f, 0.90f, 1.00f))
        { energyPerSec = 1.3f };

        // S-tetromino — awkward on purpose; it's the piece that forces you to plan.
        //
        // FRONTIER housing since 2026-12-09: offered only while the world's seat is still the landed Colony
        // Ship Base. Once the base becomes a Planet Capitol the tray offers the City block instead
        // (SurfaceBuildManager.OfferedOn); habitats already standing keep working.
        _all[(int)SurfaceBuildingType.Habitat] = new SurfaceBuildingInfo(SurfaceBuildingType.Habitat, SurfaceBuildingCategory.Civil, "Habitat",
            "Frontier housing for a young colony. Doesn't care what it sits on — put it wherever the awkward gaps are. Once this world's Colony Ship Base becomes a Planet Capitol, City blocks replace it in the tray.",
            S(0, 0, 1, 0, 1, 1, 2, 1), SurfaceIndexKind.None, 40, 30, 12f, new Color(0.55f, 0.70f, 0.95f))
        { popGrowthPerSec = 1.2f };

        // 3x2 block.
        _all[(int)SurfaceBuildingType.Factory] = new SurfaceBuildingInfo(SurfaceBuildingType.Factory, SurfaceBuildingCategory.Industry, "Factory",
            "Manufacturing. Turns metal and power into INDUSTRY, which speeds up every construction project on this world (+15% per point, up to double speed). Eats metal only while something is being built. Runs best fed by an adjacent Refinery, Storage Facility and housing. Indifferent to terrain.",
            S(0, 0, 1, 0, 2, 0, 0, 1, 1, 1, 2, 1), SurfaceIndexKind.None, 110, 70, 24f, new Color(0.75f, 0.55f, 0.85f));
        // No metalPerSec since 2026-10-11: a factory's product is Industry (see Industry.cs), not metal.

        // J-tetromino.
        //
        // NAMED "Research Lab" rather than "Research Outpost". The enum member keeps its old name because
        // its ORDINAL is in every save and renaming the type would be a save-format change for a caption;
        // the two are allowed to differ, and the displayed name is the one the player ever sees.
        //
        // This is also what a freshly-founded capital starts with — see SurfaceBuildManager's founding
        // pass. A colony a day old having a full research campus standing on it was the wrong opening
        // note: the campus is something you commit a world to, not something it wakes up owning.
        _all[(int)SurfaceBuildingType.ResearchOutpost] = new SurfaceBuildingInfo(SurfaceBuildingType.ResearchOutpost, SurfaceBuildingCategory.Science, "Research Lab",
            "A working laboratory feeding research to the empire — the building a young colony starts with and the cheapest way to put a new world on the science map. Terrain-agnostic.",
            S(0, 0, 0, 1, 0, 2, 1, 2), SurfaceIndexKind.None, 80, 70, 20f, new Color(0.45f, 0.85f, 1.00f))
        { researchPerSec = 0.6f };

        // The real laboratory. The Research Lab above it is a field station — this is the building you
        // put down when a world is meant to be a science world, and it is drawn rather than fixed so
        // that a world CAN be committed to research the way another is committed to farming.
        //
        // Sited on nothing in particular (SurfaceIndexKind.None): unlike a mine or a farm, what a lab
        // needs is people and power, not ground. Its draw is the highest of any non-military building
        // for exactly that reason.
        var lab = new SurfaceBuildingInfo(SurfaceBuildingType.ResearchCenter, SurfaceBuildingCategory.Science,
            "Research Centre",
            "A full research campus — laboratories, test halls and the people to staff them. Produces far more than a Research Lab and scales with every tile you give it, but it is hungry for power and takes real time to build. Terrain-agnostic: what a laboratory needs is electricity and a population, not good ground.",
            S(0, 0, 1, 0, 2, 0, 0, 1, 1, 1, 2, 1), SurfaceIndexKind.None, 160, 130, 28f,
            new Color(0.55f, 0.90f, 1.00f))
        { researchPerSec = 1.8f };
        _all[(int)SurfaceBuildingType.ResearchCenter] = lab;

        // Big square — needs real space cleared for it.
        _all[(int)SurfaceBuildingType.Spaceport] = new SurfaceBuildingInfo(SurfaceBuildingType.Spaceport, SurfaceBuildingCategory.Military, "Spaceport",
            "Ground-to-orbit traffic. Draws 1.5 power from the grid — keep it in reach of a plant.",
            // 2x2 since 2026-10-09 (was 3x3), and a CONSUMER only: it used to generate 0.4 energy while
            // drawing 1.5, which made it a power plant and a load at once. It draws (see Draw below) and
            // generates nothing.
            S(0, 0, 1, 0, 0, 1, 1, 1), SurfaceIndexKind.None, 180, 140, 32f,
            new Color(0.85f, 0.85f, 0.90f))
        { metalPerSec = 0.4f };

        // ================= INDUSTRY =================
        // RETIRED 2026-12-09. The drawn Storage Depot and the 1x1 Storage Facility were two buildings for
        // one job; the Facility won (it is what the storage, Labor and import rules were written around)
        // and inherited the depot's warehouse art. The entry stays so the ordinal still resolves, and so
        // MigrateRetired can read an old depot's footprint; it is never offered in the tray.
        var depot = new SurfaceBuildingInfo(SurfaceBuildingType.StorageDepot, SurfaceBuildingCategory.Civil,
            "Storage Depot (retired)",
            "Replaced by the Storage Facility. Depots in older saves become one Storage Facility per tile when the game is loaded.",
            S(0, 0, 1, 0, 2, 0, 0, 1, 1, 1, 2, 1), SurfaceIndexKind.None, 70, 40, 16f, new Color(0.60f, 0.62f, 0.70f));
        depot.storageCapacity = 2500f;
        depot.retired = true;
        _all[(int)SurfaceBuildingType.StorageDepot] = depot;

        // T-tetromino. The payoff for packing tightly rather than sprawling.
        var grid = new SurfaceBuildingInfo(SurfaceBuildingType.PowerDistribution, SurfaceBuildingCategory.Electrical,
            "Power Distribution",
            "A switchyard and transmission hub, and the power plants' SUPPORT building: every power plant whose footprint lies in its area runs +20% (Support Efficiency research raises it). The area starts as a square 1 tile all round (3x3 round a one-tile building) and each Support Reach research adds a tile, up to six tiles all round. Supports of one kind do not stack — a plant takes the strongest hub in reach.",
            S(0, 0, 1, 0, 2, 0, 1, 1), SurfaceIndexKind.None, 85, 55, 18f, new Color(0.95f, 0.95f, 0.55f));
        // Its boost is SupportBuildings' now (2026-12-09); this field is no longer read by the economy.
        grid.adjacencyPowerBonus = 0.30f;
        grid.requiredTech = "PH_GRIDDIST";
        _all[(int)SurfaceBuildingType.PowerDistribution] = grid;

        // ================= MILITARY =================
        // Placing this is what gives a world a shipyard at all — it sets the world's shipyard tier,
        // which is then upgraded from the Inspector like any other. One per world.
        var yard = new SurfaceBuildingInfo(SurfaceBuildingType.SurfaceShipyard, SurfaceBuildingCategory.Military,
            "Shipyard",
            "Ground-based slipways and their orbital tether. Placing one gives this world a level-1 shipyard, adding its build power to your empire's pool; upgrade its tier from the world's Production tab. One per world.",
            // A FULL 3x3. This was a 3x3 with one corner missing (8 tiles), which made it the one
            // "big square" building that wasn't square. Now it matches the spaceport it sits beside and
            // the Fixed shape rule that says it is nine tiles.
            //
            // NOTE FOR EXISTING SAVES: a shipyard standing in a save written before this occupies the
            // old 8 tiles, and loading it will claim the ninth. Nothing re-validates footprints on load,
            // so if something was already built on that corner the two will overlap visually until one
            // is demolished. Only affects worlds that had a shipyard AND had built into that exact cell.
            S(0, 0, 1, 0, 2, 0, 0, 1, 1, 1, 2, 1, 0, 2, 1, 2, 2, 2), SurfaceIndexKind.None, 140, 100, 28f,
            new Color(0.65f, 0.80f, 1.00f));
        yard.uniquePerWorld = true;
        _all[(int)SurfaceBuildingType.SurfaceShipyard] = yard;

        // Z-tetromino.
        _all[(int)SurfaceBuildingType.Refinery] = new SurfaceBuildingInfo(SurfaceBuildingType.Refinery, SurfaceBuildingCategory.Industry, "Refinery",
            "The mines' SUPPORT building: smelts their ore on site, so every Mine whose footprint lies in its area runs +20% (Support Efficiency research raises it). The area starts as a square 1 tile all round (3x3 round a one-tile building) and each Support Reach research adds a tile, up to six tiles all round. Refineries do not stack — a mine takes the strongest one in reach — and every adjacent Mine feeds the refinery +25% in turn. Needs no ore under it: build it among your mines, not on the seam.",
            // Reads NO index since 2026-10-11 (was Mineral): a smelter needs ore NEXT to it, and making it
            // compete with the mine for scarce seam tiles was the reason nobody built one.
            S(1, 0, 2, 0, 0, 1, 1, 1), SurfaceIndexKind.None, 95, 60, 22f, new Color(0.80f, 0.65f, 0.35f))
        { metalPerSec = 0.4f, requiredTech = "I2" };   // "Refineries" — the tech of that name, id kept

        // Hydro — the one thing that WANTS water, and needs relief to drop it through.
        var hydro = new SurfaceBuildingInfo(SurfaceBuildingType.HydroPlant, SurfaceBuildingCategory.Electrical,
            "Hydro Plant",
            "A dam and turbine hall. Wants a lot of water within reach and some relief to drop it through — check the Hydro Index. A big lake or sea supplies the land around it for a long way inland, so this does not have to sit on the waterline.",
            S(0, 0, 1, 0, 2, 0, 2, 1), SurfaceIndexKind.Water, 80, 35, 18f, new Color(0.35f, 0.75f, 1.00f));
        hydro.energyPerSec = 2.1f;
        _all[(int)SurfaceBuildingType.HydroPlant] = hydro;

        // ---- Grown, not placed ----
        // The population houses itself (CityGrowth). You never build these; they appear near what's
        // already there and thicken over time. They occupy real tiles and compete for the ground you
        // wanted to mine, which is the point — a living world costs you something.
        var settlement = new SurfaceBuildingInfo(SurfaceBuildingType.Settlement, SurfaceBuildingCategory.Civil,
            "Settlement",
            "A handful of homes that grew up on their own as the colony spread out. Given people and time it will become a town.",
            S(0, 0, 1, 0), SurfaceIndexKind.None, 0, 0, 0f, new Color(0.62f, 0.66f, 0.78f));
        settlement.popGrowthPerSec = 0.25f;
        settlement.storageCapacity = 120f;
        _all[(int)SurfaceBuildingType.Settlement] = settlement;

        // 2026-12-09: ALSO PLACEABLE — the way to start a new city on a world that already has one. A Town
        // built from the tray is a small seat of its own (PlacedBuilding.founded): it anchors
        // DesignBalance.townRange tiles of build range wherever it stands (it may be founded outside the
        // capital's range — that is the point of it), lights that ground, and upgrades into a City Center
        // once the world's population reaches DesignBalance.townUpgradePop. Grown towns are the same type
        // and keep their old behaviour (a 1-tile extender, promoted by CityGrowth). Same 2x2 footprint as
        // ever, so every saved town loads unchanged.
        var town = new SurfaceBuildingInfo(SurfaceBuildingType.Town, SurfaceBuildingCategory.Civil,
            "Town",
            $"The start of a new city. Needs a Planet Capitol, City Center or City already on this world, and may be founded anywhere on it — even outside your Power Infrastructure. Carries its own Power Infrastructure of {DesignBalance.Current.townRange} tiles (power reach and room to build), stores and grows a little. Upgrade it into a City Center once the world reaches {Population.Short(DesignBalance.Current.townUpgradePop)} people. (Towns that grew from settlements house people and help a little, but found nothing.)",
            S(0, 0, 1, 0, 0, 1, 1, 1), SurfaceIndexKind.None, 320, 220, 40f, new Color(0.74f, 0.78f, 0.90f));
        town.popGrowthPerSec = 0.7f;
        town.metalPerSec = 0.15f;
        town.researchPerSec = 0.05f;
        town.storageCapacity = 600f;
        town.upgradesTo = SurfaceBuildingType.CityCenter;
        town.upgradeMetal = 300; town.upgradeEnergy = 240;
        _all[(int)SurfaceBuildingType.Town] = town;

        var city = new SurfaceBuildingInfo(SurfaceBuildingType.City, SurfaceBuildingCategory.Civil,
            "City",
            "A full city. Only a genuinely habitable world grows these — and a world that grows enough of them becomes one continuous city.",
            S(0, 0, 1, 0, 2, 0, 0, 1, 1, 1, 2, 1, 1, 2), SurfaceIndexKind.None, 0, 0, 0f, new Color(0.88f, 0.92f, 1.00f));
        city.popGrowthPerSec = 1.1f;
        city.metalPerSec = 0.3f;
        city.energyPerSec = 0.2f;
        city.researchPerSec = 0.15f;
        city.storageCapacity = 700f;
        _all[(int)SurfaceBuildingType.City] = city;

        // ================= ELECTRICAL =================
        // The power grid (PowerGrid.cs). Two kinds of thing live here: what MAKES power, and what MOVES
        // or BANKS it. Everything in this category may be built in quantity — a grid built out of
        // relays you're allowed one of is not a grid.

        // The relay. No output of its own; its entire job is REACH — of power AND of the city limits
        // (2026-12-13: "Capitol Build Range needs to BE the Power Grid"). A linked node carries a small
        // circle of limits (DesignBalance.powerNodeRange, 4) that merges with the capitol's.
        //
        // IT MUST BE PLANTED NEAR POWER: within DesignBalance.nodeLinkReach (6) tiles of a building that
        // makes power, or of another linked node (CapitalRange.NodeReachable). It no longer has to stand
        // INSIDE the limits — reaching past them is what it is for.
        var node = new SurfaceBuildingInfo(SurfaceBuildingType.PowerNode, SurfaceBuildingCategory.Electrical,
            "Power Node",
            $"A relay pylon. Makes no power at all — it CARRIES it, and extends your Power Infrastructure with it: {DesignBalance.Current.powerNodeRange} tiles in every direction (more with Logistics Hubs), and you may build anywhere inside. Must be planted within {DesignBalance.Current.nodeLinkReach} tiles of something that makes power (the capitol counts) or of another linked node. Chain them out and the city follows; lose one in the middle of the chain and everything past it goes dark.",
            S(0, 0), SurfaceIndexKind.None, 30, 20, 8f, new Color(0.30f, 0.75f, 1.00f));
        node.powerRange = DesignBalance.Current.powerNodeRange;
        _all[(int)SurfaceBuildingType.PowerNode] = node;

        // The bank. Turns an intermittent grid into a grid you can actually build on.
        var cap = new SurfaceBuildingInfo(SurfaceBuildingType.Capacitor, SurfaceBuildingCategory.Electrical,
            "Capacitor Bank",
            "Stores power for the grid it stands on. Surplus charges it; a shortfall drains it. This is what lets a grid running on sun and wind carry a load it cannot meet at every instant — without one, the moment demand passes generation everything on the grid browns out together.",
            S(0, 0, 1, 0, 2, 0), SurfaceIndexKind.None, 60, 40, 12f, new Color(0.45f, 0.90f, 0.95f));
        cap.powerStorage = 240f;
        _all[(int)SurfaceBuildingType.Capacitor] = cap;

        // L-tromino, same corner piece as the mine — it's the same industry, really.
        var comb = new SurfaceBuildingInfo(SurfaceBuildingType.CombustionPlant, SurfaceBuildingCategory.Electrical,
            "Combustion Plant",
            "Burns whatever is under it — coal, peat, timber. Primitive, dirty and cheap, and it will light a young colony's first grid on ground that could never support a reactor. Wants something worth burning: it reads the Mineral Index.",
            S(0, 0, 0, 1, 1, 0), SurfaceIndexKind.Mineral, 40, 10, 10f, new Color(0.75f, 0.45f, 0.25f));
        comb.energyPerSec = 1.2f;   // was 1.0 — raised with size-scaled draw so the opening grid balances
        comb.preSpaceAgeOnly = true;   // 2026-12-18: the power ladder starts at sun, wind, water and heat for a space-age empire
        _all[(int)SurfaceBuildingType.CombustionPlant] = comb;

        // Domino.
        var steam = new SurfaceBuildingInfo(SurfaceBuildingType.SteamTurbine, SurfaceBuildingCategory.Electrical,
            "Steam Turbine",
            "A boiler hall and turbine. Needs water within reach to raise steam with — check the Hydro Index, which now carries inland from every lake and sea rather than stopping at the shore. Solid, unglamorous, moderate power anywhere the water reaches.",
            S(0, 0, 0, 1), SurfaceIndexKind.Water, 70, 30, 16f, new Color(0.80f, 0.82f, 0.86f));
        steam.energyPerSec = 1.8f;
        // 2026-12-18: a near-duplicate of the Hydro Plant (same Hydro Index, less power) and of the Combustion
        // Plant's boiler: Pre-Space Age only, like it. Standing turbines keep running.
        steam.preSpaceAgeOnly = true;
        _all[(int)SurfaceBuildingType.SteamTurbine] = steam;

        // Z-tetromino.
        var fission = new SurfaceBuildingInfo(SurfaceBuildingType.FissionReactor, SurfaceBuildingCategory.Electrical,
            "Fission Reactor",
            "A pressurised-water pile. Doesn't care what it sits on and doesn't care about the weather — the first generator that makes a grid genuinely reliable rather than merely present.",
            S(0, 1, 1, 1, 1, 0, 2, 0), SurfaceIndexKind.None, 120, 80, 22f, new Color(0.55f, 0.95f, 0.45f));
        fission.energyPerSec = 2.4f;
        // 2026-12-18 (decisions-2026-12-18b "Tech consolidation"): the same discovery as the ship's Fission Reactor
        // block. Was "F1" (Applied Materials). PH_PWR_FISSION is a starting tech, so every space-age empire has it.
        fission.requiredTech = "PH_PWR_FISSION";
        _all[(int)SurfaceBuildingType.FissionReactor] = fission;

        // O-tetromino.
        var fusion = new SurfaceBuildingInfo(SurfaceBuildingType.FusionReactor, SurfaceBuildingCategory.Electrical,
            "Fusion Reactor",
            "The real thing. Terrain-independent, weather-independent, and worth more than any two other plants on this list put together. Expensive enough that where you put it — and what you wire it to — matters.",
            S(0, 0, 1, 0, 0, 1, 1, 1), SurfaceIndexKind.None, 200, 150, 30f, new Color(0.60f, 0.85f, 1.00f));
        fusion.energyPerSec = 4.0f;
        fusion.requiredTech = "PH_PWR_FUSION";   // was "F2" Fusion Power, merged into Fusion Reactors 2026-12-10 (tech tree v2)
        _all[(int)SurfaceBuildingType.FusionReactor] = fusion;

        // ---- What an aquatic species may build on water (see SurfaceBuildingInfo.aquaticWater) ----
        foreach (var t in new[]
        {
            SurfaceBuildingType.PlanetCapitol, SurfaceBuildingType.ColonyShipBase,
            SurfaceBuildingType.Habitat, SurfaceBuildingType.Settlement, SurfaceBuildingType.Town, SurfaceBuildingType.City,
            SurfaceBuildingType.StorageDepot, SurfaceBuildingType.ResearchOutpost, SurfaceBuildingType.ResearchCenter,
            SurfaceBuildingType.Factory, SurfaceBuildingType.Refinery,
            SurfaceBuildingType.Spaceport, SurfaceBuildingType.SurfaceShipyard,
            SurfaceBuildingType.PowerNode, SurfaceBuildingType.Capacitor, SurfaceBuildingType.PowerDistribution,
            SurfaceBuildingType.FissionReactor, SurfaceBuildingType.FusionReactor,
            SurfaceBuildingType.SteamTurbine, SurfaceBuildingType.GeothermalPlant,
            SurfaceBuildingType.Farm,
        })
            if (_all[(int)t] != null) _all[(int)t].aquaticWater = true;

        // ============================================================================================
        // POWER: WHO MAKES IT, WHO MOVES IT, WHO EATS IT
        //
        // ONLY GENERATORS PROJECT A GRID beyond their own footprint (PowerGrid.Projects), so powerRange
        // on anything that does not generate is now meaningless — a capacitor lights its own tiles
        // because it is ON the grid, not because of a number here. The one exception is the Power Node,
        // whose whole job is to relay.
        //
        // GENERATOR REACH, and why it went up. It was a flat 1.5 for every plant, which reaches the
        // eight surrounding tiles and nothing else — so a reactor powered the ring it was standing in
        // and every single connection past that was a pylon. That made the node chain not a tool but a
        // tax: you could not put a plant near your industry and have it work, you had to wire it.
        //
        // Now it scales with what kind of plant it is, and the ordering is the plant's own scale rather
        // than its output: a combustion shed serves a village, a reactor serves a district. Tier
        // multiplies it further (PowerGrid.CoverageOf applies LevelMult), so a level-3 fusion plant
        // reaches about seven tiles and genuinely is the thing you build a city around.
        //
        // INVARIANT: everything with energyPerSec > 0 must also have powerRange > 0, or its output would
        // have no grid to land in. Enforced below rather than left to whoever adds the next plant.
        Project(SurfaceBuildingType.CombustionPlant, 2f);      // a shed with a chimney
        Project(SurfaceBuildingType.SteamTurbine, 2.5f);
        Project(SurfaceBuildingType.WindFarm, 2.5f);
        Project(SurfaceBuildingType.SolarArray, 2.5f);
        Project(SurfaceBuildingType.GeothermalPlant, 3f);
        Project(SurfaceBuildingType.HydroPlant, 3f);           // a dam is a piece of regional infrastructure
        Project(SurfaceBuildingType.FissionReactor, 3.5f);
        Project(SurfaceBuildingType.FusionReactor, 4f);        // the one you plan a continent around

        // The switchyard is NOT a generator and no longer projects at all. It kept a 3-tile relay from
        // when everything with a range projected, and that made it a cheap node you could chain — which
        // is not what it is for. Its job is the adjacency bonus: pack your plants against it and they
        // all run better. It still conducts, like every other building on the grid.
        Project(SurfaceBuildingType.PowerDistribution, 0f);

        // THE SEATS OF GOVERNMENT GENERATE, BUT THEY LIGHT ONLY THEIR OWN DOORSTEP.
        //
        // Both the landed colony ship and the capitol it upgrades into carry a reactor — a settled world
        // is never entirely dark — but each reaches exactly one tile.
        //
        // These used to project a fourteen-tile colony-scale disc, on the reasoning that a new colony
        // must be able to make a first move. In practice it meant a developed world never had a reason
        // to build a power plant at all: the capitol powered everything that mattered, forever, and the
        // whole grid system was decoration on the world you cared most about. One tile makes them
        // buildings that need connecting like any other, and makes the first power plant a real
        // decision rather than a formality.
        //
        // They MATCH each other deliberately. While the base was wide and the capitol narrow, upgrading
        // the base collapsed a colony's grid from fourteen tiles to one and blacked out everything built
        // inside the old radius — a trap laid for the player by their own progress.
        //
        // 2026-12-08: THE CORE-SYSTEMS OUTLINE REVERSES THIS. "Capitals define a build radius and power
        // supply range" — and since 2026-12-09 the two are ONE circle, the city limits: the capital lights
        // exactly the ground that may be built on (PowerGrid.AddReach -> CapitalRange.CircleOf, live, so
        // Power Transmission research and the sandbox move it; this powerRange is only the value for anything
        // that asks the database directly, e.g. an unbuilt ghost's preview). What keeps plants worth building is OUTPUT: the capitol still makes only 0.8-1.2/s,
        // so it lights the ground and a real plant is still what feeds an industrial district. Both seats
        // still match, for the reason above.
        Reactor(SurfaceBuildingType.ColonyShipBase, 0.8f, DesignBalance.Current.capitalPowerRange);
        Reactor(SurfaceBuildingType.PlanetCapitol, 1.2f, DesignBalance.Current.capitalPowerRange);

        // Cities carry their own generation and light their own ground, so an inhabited world grows a
        // grid whether you planned one or not — and that grid is usually the one you end up hanging
        // your industry off.
        Project(SurfaceBuildingType.City, 1.5f);
        // A town carries a small plant too (2026-12-09). A FOUNDED town lights its own city limits
        // (townRange), a grown one a 2-tile substation circle (CapitalRange) — this 2 is the database value.
        Reactor(SurfaceBuildingType.Town, 0.4f, 2f);
        // The Spaceport no longer projects: it is a consumer, not a supply (2026-10-09).

        // ---- CONSUMERS: industry, and farmland ----
        //
        // HOUSING and the grown settlements draw NOTHING, which is a decision rather than an oversight.
        // Power is a new axis on a game that already has colonies in it; hanging it on POPULATION would
        // mean every world that existed before this system did — and every world whose people live
        // somewhere other than next to a reactor — quietly loses most of its growth, with the cause
        // invisible and the fix unavailable. It would also feed back on itself, since it's population
        // that builds the plants that would fix it. The spec's own line is that city blocks still work
        // as housing without power; they just don't do the extra.
        //
        // FARMLAND now draws, which this note previously called out as the one thing the rule got wrong
        // ("a world where farms don't care about electricity"). Irrigation, lighting and processing are
        // exactly the sort of thing a farm spends power on, and a farm is a DELIBERATE PLACEMENT with a
        // grid overlay in front of the player while they site it — so the cost is visible at the moment
        // the decision is made, which is the thing an invisible population tax could never be.
        //
        // It is set deliberately LOW — below a Mine, the cheapest industrial draw — and PowerFactor
        // floors a starved building rather than zeroing it, so an off-grid farm is a poor farm and never
        // a dead one. That keeps the feedback loop the paragraph above worries about from closing: a
        // colony whose grid collapses grows slowly, and can still grow its way back out.
        //
        // Storage (the Facility now; the retired Depot before it) is left out for a different reason: its only output is storageCapacity, which
        // PlayerEconomy sums straight off the building and PowerFactor never touches. Giving it a draw
        // would be a tax with no mechanism behind it — an unpowered depot would still hold exactly as
        // much, so the only thing the player could observe is the bill.
        // PER TILE for the drawn classes since 2026-10-11: PowerGrid.DrawOf scales these by BuildScaling's
        // cost curve, so a 6-tile mine draws 6.75x the figure below. They were cut when that landed
        // (Mine 0.8, Factory 1.6, Refinery 1.4, Lab 1.2, Centre 2.2, Farm 0.4, Shipyard 2.0 before) — the
        // old numbers were per BUILDING whatever its size, which is why power never constrained anything.
        Draw(SurfaceBuildingType.SurfaceShipyard, 1.5f);   // fixed 3x3: whole structure
        Draw(SurfaceBuildingType.Factory, 0.8f);
        Draw(SurfaceBuildingType.Spaceport, 1.5f);         // fixed 2x2: whole structure
        Draw(SurfaceBuildingType.Refinery, 0.6f);
        Draw(SurfaceBuildingType.ResearchOutpost, 0.5f);
        Draw(SurfaceBuildingType.ResearchCenter, 1.0f);    // the hungriest thing on a science world
        Draw(SurfaceBuildingType.Mine, 0.4f);
        Draw(SurfaceBuildingType.Farm, 0.15f);

        // ---- Siting requirements ----
        // The floor below which a site is not merely poor but POINTLESS. Absolute, not graded on a
        // curve: a world genuinely may have no viable geothermal site, and the honest answer is to say
        // so. The "best here" highlight is relative and separate, so you can always see where a world's
        // best sites are even when none of them clear the bar.
        Require(SurfaceBuildingType.GeothermalPlant, 0.35f,
            "Needs real heat in the crust — a volcano, magma field or geyser field. Cold rock yields nothing at all.");
        Require(SurfaceBuildingType.Farm, 0.22f,
            "Needs ground that is warm, wet and flat enough to plough. Rock, ice and desert cannot be farmed.");
        Require(SurfaceBuildingType.Mine, 0.18f,
            "Needs rock with something in it. Deep soil and open water have no seams to work.");
        Require(SurfaceBuildingType.SolarArray, 0.25f,
            "Needs clear, well-lit ground. Permanent cloud or a distant, dim star make panels worthless.");
        Require(SurfaceBuildingType.WindFarm, 0.25f,
            "Needs exposure — ridgelines, coasts, open steppe. Sheltered forest and canyon floors are still.");
        Require(SurfaceBuildingType.HydroPlant, 0.3f,
            "Needs real water within reach — a substantial lake or sea, not a puddle. It does not have to stand on the shore.");
        Require(SurfaceBuildingType.CombustionPlant, 0.12f,
            "Needs something under it worth burning. Bare ice and open ocean have no fuel in them.");
        Require(SurfaceBuildingType.SteamTurbine, 0.15f,
            "Needs water within reach to raise steam with. A desert has nothing to boil — but a coast supplies a long way inland, so this need not be crammed onto the beach.");

        // ============================================================================================
        // HOW EACH CLASS IS DRAWN
        //
        // The whole shape spec, in one table, because that is how it will be re-tuned: by reading down
        // the list and asking "is a 4-tile minimum right for a farm", not by opening twenty constructors.
        // BuildShapeRules enforces every line of it; this is only the data.
        //
        // The rule of thumb behind the minimums: the number is the smallest footprint at which the thing
        // is recognisably itself. A 3-tile mine is a working; a 1-tile mine is a hole. A 5-tile factory
        // is a factory floor. They rise with how much plant the real building implies, which is why the
        // reactors and the hydro dam sit at 4 and a turbine hall sits at 2.
        // ============================================================================================

        // ---- Free-drawn: paint as many tiles as you can afford ----
        //
        // These are the resource generators, and they are the reason the mechanic exists: a farm that
        // is not feeding the colony gets more tiles painted onto its edge, and stays ONE farm.
        //
        // NO MINIMUM SIZE (2026-10-09): "remove the building minimum grid placements". Every free-drawn
        // class starts at a single tile; the per-tile art (BuildingArt) makes a lone tile read as a
        // complete small building, and a bigger footprint as a bigger one.
        Drawn(SurfaceBuildingType.Farm, BuildDrawMode.Free, 1);
        Drawn(SurfaceBuildingType.Mine, BuildDrawMode.Free, 1);
        Drawn(SurfaceBuildingType.Factory, BuildDrawMode.Free, 1);
        Drawn(SurfaceBuildingType.Refinery, BuildDrawMode.Free, 1);

        Drawn(SurfaceBuildingType.Capacitor, BuildDrawMode.Free, 1);
        Drawn(SurfaceBuildingType.PowerDistribution, BuildDrawMode.Free, 1);
        Drawn(SurfaceBuildingType.CombustionPlant, BuildDrawMode.Free, 1);
        Drawn(SurfaceBuildingType.HydroPlant, BuildDrawMode.Free, 1);
        Drawn(SurfaceBuildingType.WindFarm, BuildDrawMode.Free, 1);
        Drawn(SurfaceBuildingType.SteamTurbine, BuildDrawMode.Free, 1);
        Drawn(SurfaceBuildingType.SolarArray, BuildDrawMode.Free, 1);
        Drawn(SurfaceBuildingType.FissionReactor, BuildDrawMode.Free, 1);
        Drawn(SurfaceBuildingType.Habitat, BuildDrawMode.Free, 1);
        Drawn(SurfaceBuildingType.ResearchOutpost, BuildDrawMode.Free, 1);
        Drawn(SurfaceBuildingType.ResearchCenter, BuildDrawMode.Free, 1);

        // ---- Square: drag a corner, the far corner follows as a square ----
        Drawn(SurfaceBuildingType.FusionReactor, BuildDrawMode.Square, 4);   // 2x2 at minimum
        // A plant is a 2x2 at the least (2026-10-09), like the fusion reactor — its art is a 32x32 site.
        Drawn(SurfaceBuildingType.GeothermalPlant, BuildDrawMode.Square, 4);

        // ---- Rectangle, at least 2 wide in both directions ----
        // 2x8 and 10x2 are both fine; 1x9 is not. See BuildShapeRules.Rectangle.
        Drawn(SurfaceBuildingType.StorageDepot, BuildDrawMode.Rectangle, 4);

        // ---- Fixed: the authored footprint, and no drawing at all ----
        Drawn(SurfaceBuildingType.Spaceport, BuildDrawMode.Fixed, 4);        // 2x2 (was 3x3)
        Drawn(SurfaceBuildingType.SurfaceShipyard, BuildDrawMode.Fixed, 9);  // 3x3
        Drawn(SurfaceBuildingType.PlanetCapitol, BuildDrawMode.Fixed, 4);    // 2x2
        Drawn(SurfaceBuildingType.ColonyShipBase, BuildDrawMode.Fixed, 4);   // 2x2

        // ---- The relay, which has its own control entirely ----
        // One tile per pylon; a DRAG lays a spaced chain of them. See BuildShapeRules.NodeChain.
        Drawn(SurfaceBuildingType.PowerNode, BuildDrawMode.NodeChain, 1);

        // A Town is placeable since 2026-12-09 (a new city's start): a fixed 2x2, like the seats.
        Drawn(SurfaceBuildingType.Town, BuildDrawMode.Fixed, 4);

        // The other grown settlements (Settlement / City) are deliberately absent. CityGrowth places
        // them programmatically at their authored shapes and the player never draws one, so a minimum
        // would be a rule with nothing to enforce it against — and a harmful one, since CityGrowth's
        // 2-tile settlement would fail a check it never asked to take.

        BuildCoreSystems();

        // Fixed footprints must actually BE their authored footprint, or the shape rule and the shape
        // disagree and every placement of that class fails validation the player cannot fix. Data error,
        // so it fails loudly at startup like the power invariant below.
        foreach (var info in _all)
            if (info != null && info.drawMode == BuildDrawMode.Fixed
                && info.shape != null && info.shape.Length != info.minTiles)
                Debug.LogError($"SurfaceBuildingDatabase: {info.name} is Fixed with minTiles={info.minTiles} " +
                               $"but its authored shape is {info.shape.Length} tiles. They must match.");

        // The invariant from the power block above, enforced rather than trusted: a plant that made
        // power but lit no ground would pour its output into a grid that doesn't exist, and the loss
        // would be silent. Fail loudly at startup instead — this is a data error, not a game state.
        foreach (var info in _all)
            if (info != null && info.energyPerSec > 0f && info.powerRange <= 0f)
                Debug.LogError($"SurfaceBuildingDatabase: {info.name} generates {info.energyPerSec}/s but has no " +
                               $"powerRange, so its output has no grid to land in. Give it Project(...).");
    }

    // ============================================================================================
    // THE 2026-12-08 CORE-SYSTEMS BUILDINGS
    //
    // All FIXED footprints, so they go through the existing fixed-structure path (click, confirm, queue,
    // Labor) with nothing new to learn. The 1x1 ones (Road, Storage Facility) are also what the toolbox
    // brush paints — one queued job per cell (PlanetViewToolbox).
    // ============================================================================================
    static void BuildCoreSystems()
    {
        var bal = DesignBalance.Current;

        var road = new SurfaceBuildingInfo(SurfaceBuildingType.Road, SurfaceBuildingCategory.Civil, "Road",
            "Graded road. Construction vehicles haul materials four times faster along it. Cities joined by an unbroken road build faster and earn a bonus for every specialised city on the network. Painted from the toolbox; roads may run anywhere on the map, outside your Power Infrastructure too.",
            S(0, 0), SurfaceIndexKind.None, 2, 0, 1.5f, new Color(0.55f, 0.52f, 0.46f));
        road.requiredTech = "SO_ROADS"; road.toolboxOnly = true; road.baseHealth = 40;
        _all[(int)SurfaceBuildingType.Road] = road;

        // 2026-12-14: the Interstate Highway — a road that freight runs half again as fast on (CityFreight).
        var interstate = new SurfaceBuildingInfo(SurfaceBuildingType.Interstate, SurfaceBuildingCategory.Civil, "Interstate Highway",
            "A divided, graded highway. Freight between cities runs at 150% speed along it (100% on an ordinary road, 50% overland), and it joins road networks exactly as a road does. Painted from the toolbox; may run anywhere on the map.",
            S(0, 0), SurfaceIndexKind.None, 6, 1, 3f, new Color(0.42f, 0.42f, 0.44f));
        interstate.requiredTech = "SO_INTERSTATE"; interstate.toolboxOnly = true; interstate.baseHealth = 60;
        _all[(int)SurfaceBuildingType.Interstate] = interstate;

        var store = new SurfaceBuildingInfo(SurfaceBuildingType.StorageFacility, SurfaceBuildingCategory.Civil, "Storage Facility",
            $"A single yard of containers. +{bal.storageFacilityStorage:0} storage for this city and +{bal.storageFacilityLabor:0} Labor. Paint many at once with the toolbox brush.",
            S(0, 0), SurfaceIndexKind.None, 25, 5, 4f, new Color(0.66f, 0.64f, 0.58f));
        store.requiredTech = "SO_STORAGE"; store.storageCapacity = bal.storageFacilityStorage; store.aquaticWater = true;
        _all[(int)SurfaceBuildingType.StorageFacility] = store;

        var hub = new SurfaceBuildingInfo(SurfaceBuildingType.LogisticsHub, SurfaceBuildingCategory.Civil, "Logistics Hub",
            $"A depot and transmission office with its own crews. Each one extends the capitol's Power Infrastructure, and every linked Power Node's, by {bal.logisticsRangePerHub} tile (up to +{bal.logisticsMaxBonus} in all). Must itself be inside your Power Infrastructure.",
            S(0, 0, 1, 0, 0, 1, 1, 1), SurfaceIndexKind.None, 90, 40, 14f, new Color(0.80f, 0.70f, 0.40f));
        hub.requiredTech = "SO_HUB"; hub.powerDraw = 0.3f; hub.powerRange = 0f;   // no reach of its own since 2026-12-13: it widens the seat's and nodes' (CapitalRange.HubBonus)
        hub.storageCapacity = 500f; hub.aquaticWater = true;
        _all[(int)SurfaceBuildingType.LogisticsHub] = hub;

        var core = new SurfaceBuildingInfo(SurfaceBuildingType.DeepCoreMine, SurfaceBuildingCategory.Industry, "Deep Core Mine",
            "Drills through the crust into the world itself. Turns World Material into metal — the only way to harvest it on purpose. The world loses that material for good.",
            S(0, 0, 1, 0, 0, 1, 1, 1), SurfaceIndexKind.None, 260, 160, 40f, new Color(0.55f, 0.35f, 0.28f));
        core.requiredTech = "EN_DEEPCORE"; core.powerDraw = 2.0f;
        _all[(int)SurfaceBuildingType.DeepCoreMine] = core;

        var admin = new SurfaceBuildingInfo(SurfaceBuildingType.PlanetaryAdministration, SurfaceBuildingCategory.Civil, "Planetary Administration",
            "A seat of government for the whole world. Extends Power Infrastructure by +3 tiles on this world. Limited: one per empire — and a target worth defending.",
            S(0, 0, 1, 0, 0, 1, 1, 1), SurfaceIndexKind.None, 400, 260, 60f, new Color(0.95f, 0.85f, 0.55f));
        admin.requiredTech = "SO_ADMIN"; admin.powerDraw = 1.0f; admin.empireUnique = true; admin.aquaticWater = true;
        _all[(int)SurfaceBuildingType.PlanetaryAdministration] = admin;

        var foundry = new SurfaceBuildingInfo(SurfaceBuildingType.OrbitalFoundry, SurfaceBuildingCategory.Military, "Orbital Foundry",
            "Feeds every slipway in the empire. +2 build power at every shipyard you own. Limited: one per empire.",
            S(0, 0, 1, 0, 2, 0, 0, 1, 1, 1, 2, 1, 0, 2, 1, 2, 2, 2), SurfaceIndexKind.None, 520, 300, 80f, new Color(0.85f, 0.55f, 0.35f));
        foundry.requiredTech = "EN_FOUNDRY"; foundry.powerDraw = 1.5f; foundry.empireUnique = true;
        _all[(int)SurfaceBuildingType.OrbitalFoundry] = foundry;

        var array = new SurfaceBuildingInfo(SurfaceBuildingType.DeepSpaceArray, SurfaceBuildingCategory.Science, "Deep Space Array",
            "A planet-sized ear. +50% sensor range across the empire, pushing back the fog of war. Limited: one per empire.",
            S(0, 0, 1, 0, 0, 1, 1, 1), SurfaceIndexKind.None, 420, 380, 60f, new Color(0.45f, 0.75f, 1.00f));
        array.requiredTech = "PH_SENS_ARRAY";   // was PH_DEEPARRAY, merged into Phased Sensor Arrays 2026-12-18 array.powerDraw = 1.5f; array.empireUnique = true; array.aquaticWater = true;
        _all[(int)SurfaceBuildingType.DeepSpaceArray] = array;

        // ---- The specialised research buildings (2026-12-09) ----
        // Fixed 2x2s: a facility you site, not a district you paint. Each makes MORE research than a
        // Research Lab, but most of it in one field (researchMix) rather than shared by focus.
        var accel = new SurfaceBuildingInfo(SurfaceBuildingType.ParticleAccelerator, SurfaceBuildingCategory.Science, "Particle Accelerator",
            "A collider ring. Makes Physics research, with a little Engineering from the hardware it wears out. Power-hungry.",
            S(0, 0, 1, 0, 0, 1, 1, 1), SurfaceIndexKind.None, 220, 200, 32f, new Color(0.40f, 0.65f, 1.00f))
        { researchPerSec = 1.6f };
        accel.researchMix = new Vector3(0.8f, 0f, 0.2f);
        accel.requiredTech = "PH_ACCEL"; accel.powerDraw = 2.0f; accel.aquaticWater = true;
        _all[(int)SurfaceBuildingType.ParticleAccelerator] = accel;

        var proving = new SurfaceBuildingInfo(SurfaceBuildingType.ProvingGrounds, SurfaceBuildingCategory.Science, "Proving Grounds",
            "Test ranges and crash halls. Makes Engineering research, with a little Physics from the instruments.",
            S(0, 0, 1, 0, 0, 1, 1, 1), SurfaceIndexKind.None, 220, 160, 32f, new Color(1.00f, 0.62f, 0.25f))
        { researchPerSec = 1.6f };
        proving.researchMix = new Vector3(0.2f, 0f, 0.8f);
        proving.requiredTech = "EN_PROVING"; proving.powerDraw = 1.5f;
        _all[(int)SurfaceBuildingType.ProvingGrounds] = proving;

        var institute = new SurfaceBuildingInfo(SurfaceBuildingType.CulturalInstitute, SurfaceBuildingCategory.Science, "Cultural Institute",
            "Archives, lecture halls and think-tanks. Makes Society research. Light on power; it runs on people.",
            S(0, 0, 1, 0, 0, 1, 1, 1), SurfaceIndexKind.None, 180, 140, 28f, new Color(0.40f, 0.85f, 0.45f))
        { researchPerSec = 1.4f };
        institute.researchMix = new Vector3(0f, 1f, 0f);
        institute.requiredTech = "SO_INSTITUTE"; institute.powerDraw = 0.8f; institute.aquaticWater = true;
        _all[(int)SurfaceBuildingType.CulturalInstitute] = institute;

        Drawn(SurfaceBuildingType.ParticleAccelerator, BuildDrawMode.Fixed, 4);
        Drawn(SurfaceBuildingType.ProvingGrounds, BuildDrawMode.Fixed, 4);
        Drawn(SurfaceBuildingType.CulturalInstitute, BuildDrawMode.Fixed, 4);

        BuildCities(bal);
        BuildWater(bal);
        BuildIrrigation();
        BuildSpeciesUnique(bal);

        Drawn(SurfaceBuildingType.Road, BuildDrawMode.Fixed, 1);
        Drawn(SurfaceBuildingType.Interstate, BuildDrawMode.Fixed, 1);
        Drawn(SurfaceBuildingType.StorageFacility, BuildDrawMode.Fixed, 1);
        Drawn(SurfaceBuildingType.LogisticsHub, BuildDrawMode.Fixed, 4);
        Drawn(SurfaceBuildingType.DeepCoreMine, BuildDrawMode.Fixed, 4);
        Drawn(SurfaceBuildingType.PlanetaryAdministration, BuildDrawMode.Fixed, 4);
        Drawn(SurfaceBuildingType.OrbitalFoundry, BuildDrawMode.Fixed, 9);
        Drawn(SurfaceBuildingType.DeepSpaceArray, BuildDrawMode.Fixed, 4);
    }

    // ============================================================================================
    // DEVELOPED-WORLD HOUSING AND NEW CITY SEATS (2026-12-09)
    //
    // CITY (CityBlock): what the Habitat becomes once a world has a Planet Capitol — painted the same way
    // (Free, 1-tile minimum), more housing and growth per tile, somewhat dearer. SurfaceBuildManager.OfferedOn
    // swaps the two in the tray by the world's seat, so the Colony Ship Base -> Planet Capitol upgrade is
    // what moves a world from habitats to city blocks.
    //
    // CITY CENTER: a placeable secondary seat (SO_CITYCENTER), about 85-90% of a Planet Capitol: same 2x2,
    // the normal hard build range around it (CapitalRange.AnchorRange), its own lit ground, storage and
    // growth. Not THE seat — a world still has one capitol — and never uniquePerWorld: a big world can hold
    // several cities. Also what a founded Town upgrades into.
    // ============================================================================================
    static void BuildCities(DesignBalanceData bal)
    {
        var block = new SurfaceBuildingInfo(SurfaceBuildingType.CityBlock, SurfaceBuildingCategory.Civil, "City",
            "Dense city blocks: housing, shops and services for a developed world. Houses and grows more people per tile than a Habitat, at a higher price. Replaces the Habitat in the tray once this world has a Planet Capitol. Doesn't care what it sits on.",
            S(0, 0, 1, 0, 1, 1, 2, 1), SurfaceIndexKind.None, 60, 45, 14f, new Color(0.70f, 0.80f, 1.00f))
        { popGrowthPerSec = 1.7f };
        block.researchPerSec = 0.05f;
        block.aquaticWater = true;
        _all[(int)SurfaceBuildingType.CityBlock] = block;

        var centre = new SurfaceBuildingInfo(SurfaceBuildingType.CityCenter, SurfaceBuildingCategory.Civil, "City Center",
            "The hall and services of a new city: nearly a Planet Capitol. Carries full Power Infrastructure around itself — power reach and room to build, even founded outside the capitol's — stores and grows. Needs a Planet Capitol (or another city) already on this world. A founded Town upgrades into one.",
            S(0, 0, 1, 0, 0, 1, 1, 1), SurfaceIndexKind.None, 600, 450, 70f, new Color(0.92f, 0.82f, 0.52f));
        centre.popGrowthPerSec = 1.2f;      // capitol 1.4
        centre.storageCapacity = 1050f;     // capitol 1200
        centre.researchPerSec = 0.1f;
        centre.requiredTech = "SO_CITYCENTER";
        centre.aquaticWater = true;
        centre.baseHealth = 140;
        _all[(int)SurfaceBuildingType.CityCenter] = centre;
        // Generates like the seats (capitol 1.2/s), and lights its city limits (CapitalRange.CircleOf); this
        // powerRange is only for anything that asks the database directly.
        Reactor(SurfaceBuildingType.CityCenter, 1.05f, bal.capitalPowerRange);

        Drawn(SurfaceBuildingType.CityBlock, BuildDrawMode.Free, 1);
        Drawn(SurfaceBuildingType.CityCenter, BuildDrawMode.Fixed, 4);
    }

    // ============================================================================================
    // DRINKING WATER (2026-12-09, WaterSupply)
    //
    // Two collectors, both FIXED footprints (a plant you site, not a district you paint) so their siting
    // rule — which is about the footprint's NEIGHBOURS, not its own tiles — is checked once, in CanPlace,
    // through WaterSupply.SiteOk. Both read the Hydro Index (absolute: 94-98 on the first tile of shore),
    // so output scales with how close to the water they stand, and both draw power like the comparable
    // Steam Turbine / Farm classes. Unlocked from the start: a new Terran colony has to be able to drink.
    //
    //   DESALINATION PLANT — 2x2, on the COAST: a tile of it must touch the open sea (Ocean or Reef, the
    //                        terrain generator's large connected water bodies). The big one.
    //   HYDRO PUMP         — 1x1, within DesignBalance.pumpLakeReach tiles of a LAKE or RIVER (the
    //                        generator's small enclosed water bodies). Cheaper, smaller output.
    //
    // Neither needs the Hydro Index SURVEYED (SurfaceBuildManager.CellBuildable exempts them): where the
    // sea and the lakes are is plain on the terrain map, and a colony must not die of thirst waiting for
    // a science ship.
    // ============================================================================================
    static void BuildWater(DesignBalanceData bal)
    {
        var desal = new SurfaceBuildingInfo(SurfaceBuildingType.DesalinationPlant, SurfaceBuildingCategory.Agriculture,
            "Desalination Plant",
            "Draws sea water and boils the salt out of it: drinking water for the colony. Must stand on the coast — at least one tile beside the open sea — and its output follows the Hydro Index under it. Needs power to run.",
            S(0, 0, 1, 0, 0, 1, 1, 1), SurfaceIndexKind.Water, 110, 70, 20f, new Color(0.30f, 0.70f, 0.95f));
        desal.waterPerSec = bal.desalWaterPerDay;
        desal.powerDraw = 1.2f;            // whole fixed structure (the Steam Turbine's plant scale)
        desal.siteRequirement = "Must touch the open sea: at least one tile of it beside an ocean tile. No sea here? A Hydro Pump draws from lakes and rivers.";
        _all[(int)SurfaceBuildingType.DesalinationPlant] = desal;

        var pump = new SurfaceBuildingInfo(SurfaceBuildingType.HydroPump, SurfaceBuildingCategory.Agriculture,
            "Hydro Pump",
            $"A pump house and filter beds on a lake or river: a little clean water, cheaply. Must stand within {bal.pumpLakeReach} tiles of a lake or river (not the sea — that needs a Desalination Plant), and its output follows the Hydro Index under it.",
            S(0, 0), SurfaceIndexKind.Water, 45, 20, 10f, new Color(0.45f, 0.80f, 0.90f));
        pump.waterPerSec = bal.pumpWaterPerDay;
        pump.powerDraw = 0.3f;
        pump.siteRequirement = $"Must stand within {bal.pumpLakeReach} tiles of a lake or river. Only the sea nearby? Build a Desalination Plant on the coast.";
        _all[(int)SurfaceBuildingType.HydroPump] = pump;

        Drawn(SurfaceBuildingType.DesalinationPlant, BuildDrawMode.Fixed, 4);
        Drawn(SurfaceBuildingType.HydroPump, BuildDrawMode.Fixed, 1);
    }

    // ============================================================================================
    // THE FARM'S SUPPORT BUILDING (2026-12-09, SupportBuildings)
    //
    // The Refinery boosts mines and Power Distribution boosts plants; the Irrigation Hub boosts Farmland
    // in its area (+20% base, Support Reach/Efficiency research for more). Drawn freely like the other
    // two — a bigger hub covers more ground, at the usual scaled price — and draws a little power for
    // its pumps, so like the Refinery it only helps as hard as it is itself running.
    // ============================================================================================
    static void BuildIrrigation()
    {
        var irr = new SurfaceBuildingInfo(SurfaceBuildingType.IrrigationHub, SurfaceBuildingCategory.Agriculture,
            "Irrigation Hub",
            "Pumps, channels and sprinkler mains: Farmland's SUPPORT building. Every farm whose footprint lies in its area runs +20% (Support Efficiency research raises it). The area starts as a square 1 tile all round (3x3 round a one-tile building) and each Support Reach research adds a tile, up to six tiles all round. Hubs do not stack — a farm takes the strongest one in reach. Needs power to pump; indifferent to terrain.",
            S(0, 0), SurfaceIndexKind.None, 70, 45, 16f, new Color(0.40f, 0.78f, 0.62f));
        irr.requiredTech = "AG_IRRIGATION";
        irr.powerDraw = 0.3f;            // per tile (drawn): the Farm's 0.15 doubled — it is the pumps
        irr.aquaticWater = true;         // farms (kelp beds) may stand at sea for an aquatic builder; so may their pumps
        _all[(int)SurfaceBuildingType.IrrigationHub] = irr;
        Drawn(SurfaceBuildingType.IrrigationHub, BuildDrawMode.Free, 1);
    }

    // ============================================================================================
    // SPECIES-UNIQUE BUILDINGS (2026-12-09)
    //
    // One or two per race, each built from systems that already exist (housing, growth, research mix,
    // storage, generation, siting) so nothing here needs a rule of its own beyond `requiredSpecies`.
    // Species indices are SpeciesDatabase's order: 0 Terrans, 1 Aquarii, 2 Pyrothians, 3 Cryithn, 4 Sylvans.
    // Art and animation: BuildingArtSpecies.cs (DrawUnique) and BuildingAnimator.cs. AI rivals do not build
    // these (they build from RivalFleets' own list).
    // ============================================================================================
    static void BuildSpeciesUnique(DesignBalanceData bal)
    {
        // ---- Terrans: the Arcology — a city stacked into one tower ----
        var arco = new SurfaceBuildingInfo(SurfaceBuildingType.Arcology, SurfaceBuildingCategory.Civil,
            "Arcology",
            "TERRAN. A self-contained city-tower: apartments, hydroponic floors and a research wing stacked a kilometre high. Houses as many as a City Center, grows the colony and adds a little research and warehousing. Hungry for power.",
            S(0, 0, 1, 0, 0, 1, 1, 1), SurfaceIndexKind.None, 340, 260, 34f, new Color(0.55f, 0.78f, 1.00f));
        arco.requiredSpecies = 0;
        arco.requiredTech = "SO_CITYCENTER";
        arco.popGrowthPerSec = 1.6f; arco.researchPerSec = 0.5f; arco.storageCapacity = 300f;
        arco.powerDraw = 1.4f;
        _all[(int)SurfaceBuildingType.Arcology] = arco;
        Drawn(SurfaceBuildingType.Arcology, BuildDrawMode.Fixed, 4);

        // ---- Aquarii: the Tidal Generator — turbines in the tide race ----
        var tidal = new SurfaceBuildingInfo(SurfaceBuildingType.TidalGenerator, SurfaceBuildingCategory.Electrical,
            "Tidal Generator",
            "AQUARII. Coral-grown turbine vanes slung across a tide race. Must touch the open sea, like a Desalination Plant; its output follows the Hydro Index under it, and it lights the water and shore around it like any plant.",
            S(0, 0, 1, 0, 0, 1, 1, 1), SurfaceIndexKind.Water, 120, 50, 18f, new Color(0.30f, 0.85f, 0.80f));
        tidal.requiredSpecies = 1;
        tidal.energyPerSec = 3.2f; tidal.powerRange = 3f;
        tidal.aquaticWater = true;
        tidal.siteRequirement = "Must touch the open sea: at least one tile of it beside an ocean tile.";
        _all[(int)SurfaceBuildingType.TidalGenerator] = tidal;
        Drawn(SurfaceBuildingType.TidalGenerator, BuildDrawMode.Fixed, 4);

        // ---- Aquarii: the Spawning Reef — painted housing that breeds ----
        var reef = new SurfaceBuildingInfo(SurfaceBuildingType.SpawningReef, SurfaceBuildingCategory.Civil,
            "Spawning Reef",
            "AQUARII. Living coral warrens where the young are raised in the shallows. Painted like housing, on land or sea: houses a little less than a City block per tile but grows the population faster than anything else you can build.",
            S(0, 0), SurfaceIndexKind.None, 50, 30, 12f, new Color(0.95f, 0.55f, 0.75f));
        reef.requiredSpecies = 1;
        reef.popGrowthPerSec = 1.6f;
        reef.aquaticWater = true;
        _all[(int)SurfaceBuildingType.SpawningReef] = reef;
        Drawn(SurfaceBuildingType.SpawningReef, BuildDrawMode.Free, 1);

        // ---- Pyrothians: the Magma Forge — a smelter that drinks the crust's heat ----
        var forge = new SurfaceBuildingInfo(SurfaceBuildingType.MagmaForge, SurfaceBuildingCategory.Industry,
            "Magma Forge",
            "PYROTHIAN. A furnace sunk straight into a magma vent: it melts metal out of the rock around it with the world's own heat, and needs no power at all. Its yield follows the Geothermal Index, so build it where a Geothermal Plant would go.",
            S(0, 0, 1, 0, 0, 1, 1, 1), SurfaceIndexKind.Geothermal, 150, 60, 22f, new Color(1.00f, 0.40f, 0.15f));
        forge.requiredSpecies = 2;
        forge.requiredTech = "I2";
        forge.metalPerSec = 2.4f;
        _all[(int)SurfaceBuildingType.MagmaForge] = forge;
        Drawn(SurfaceBuildingType.MagmaForge, BuildDrawMode.Fixed, 4);

        // ---- Pyrothians: the Resonance Spire — a singing crystal ----
        var spire = new SurfaceBuildingInfo(SurfaceBuildingType.ResonanceSpire, SurfaceBuildingCategory.Science,
            "Resonance Spire",
            "PYROTHIAN. A grown crystal tuned to ring with the world's own tremors. One tile, mostly Physics research with some Engineering. A forest of them is how a Pyrothian world thinks.",
            S(0, 0), SurfaceIndexKind.None, 90, 70, 16f, new Color(1.00f, 0.70f, 0.30f))
        { researchPerSec = 0.9f };
        spire.requiredSpecies = 2;
        spire.requiredTech = "S2";
        spire.researchMix = new Vector3(0.7f, 0f, 0.3f);
        spire.powerDraw = 0.4f;
        _all[(int)SurfaceBuildingType.ResonanceSpire] = spire;
        Drawn(SurfaceBuildingType.ResonanceSpire, BuildDrawMode.Fixed, 1);

        // ---- Cryithn: the Deep Archive — centuries of memory under the ice ----
        var archive = new SurfaceBuildingInfo(SurfaceBuildingType.DeepArchive, SurfaceBuildingCategory.Science,
            "Deep Archive",
            "CRYITHN. Vaults cut deep under the ice where the elders keep everything they have ever learned. Mostly Society research with some Physics, and its cold halls add warehousing.",
            S(0, 0, 1, 0, 0, 1, 1, 1), SurfaceIndexKind.None, 200, 150, 30f, new Color(0.65f, 0.60f, 1.00f))
        { researchPerSec = 1.5f };
        archive.requiredSpecies = 3;
        archive.requiredTech = "SO_INSTITUTE";
        archive.researchMix = new Vector3(0.3f, 0.7f, 0f);
        archive.storageCapacity = 600f; archive.powerDraw = 0.6f;
        _all[(int)SurfaceBuildingType.DeepArchive] = archive;
        Drawn(SurfaceBuildingType.DeepArchive, BuildDrawMode.Fixed, 4);

        // ---- Cryithn: the Cryo Vault — painted cold storage ----
        var vault = new SurfaceBuildingInfo(SurfaceBuildingType.CryoVault, SurfaceBuildingCategory.Civil,
            "Cryo Vault",
            $"CRYITHN. Frozen galleries under the surface. Painted like a field, +{bal.storageFacilityStorage * 1.6f:0} storage per tile — more than a Storage Facility, but it adds no Labor.",
            S(0, 0), SurfaceIndexKind.None, 40, 15, 8f, new Color(0.70f, 0.85f, 1.00f));
        vault.requiredSpecies = 3;
        vault.requiredTech = "SO_STORAGE";
        vault.storageCapacity = bal.storageFacilityStorage * 1.6f; vault.powerDraw = 0.2f;
        _all[(int)SurfaceBuildingType.CryoVault] = vault;
        Drawn(SurfaceBuildingType.CryoVault, BuildDrawMode.Free, 1);

        // ---- Sylvans: the Sun Grove — a forest that is a power plant ----
        var grove = new SurfaceBuildingInfo(SurfaceBuildingType.SunGrove, SurfaceBuildingCategory.Electrical,
            "Sun Grove",
            "SYLVAN. Photosynthetic canopy trees wired into the grid: painted like a Solar Array and read off the Solar Index, a little less power per tile, but the grove also feeds the colony's growth.",
            S(0, 0), SurfaceIndexKind.Solar, 45, 20, 12f, new Color(0.45f, 0.85f, 0.35f));
        grove.requiredSpecies = 4;
        grove.energyPerSec = 1.2f; grove.powerRange = 2f;
        grove.popGrowthPerSec = 0.5f;
        _all[(int)SurfaceBuildingType.SunGrove] = grove;
        Drawn(SurfaceBuildingType.SunGrove, BuildDrawMode.Free, 1);

        // ---- Sylvans: the Elder Tree (the placeable "Mother Tree" until 2026-12-10) ----
        // RETIRED FOR NEW BUILDS (2026-12-10): a Sylvan world's Planet Capitol IS the Mother Tree now
        // (SylvanWays — it carries this building's housing and growth), so this is no longer offered or
        // placeable. The member stays (its ordinal is in saves) and standing ones keep working as before.
        var mother = new SurfaceBuildingInfo(SurfaceBuildingType.MotherTree, SurfaceBuildingCategory.Civil,
            "Elder Tree",
            "SYLVAN. A vast old tree the colony once grew from: housing in its boughs and fast growth. No longer planted — a Sylvan world's Mother Tree is its capitol now — but standing ones keep giving. One per world.",
            S(0, 0, 1, 0, 0, 1, 1, 1), SurfaceIndexKind.None, 160, 90, 24f, new Color(0.40f, 0.75f, 0.30f));
        mother.requiredSpecies = 4;
        mother.uniquePerWorld = true;
        mother.retired = true;
        mother.popGrowthPerSec = 2.2f;
        _all[(int)SurfaceBuildingType.MotherTree] = mother;
        Drawn(SurfaceBuildingType.MotherTree, BuildDrawMode.Fixed, 4);
    }

    /// May a civilisation of this faction's era build this class (SurfaceBuildingInfo.preSpaceAgeOnly)? null
    /// faction = the player. Pre-Space-Age-only plants need a Pre-Space Age civilisation; everything else is
    /// open to every era. Placement only: standing buildings run whoever owns them.
    public static bool EraAllows(SurfaceBuildingInfo info, Faction builder = null)
    {
        if (info == null || !info.preSpaceAgeOnly) return true;
        var f = builder ?? FactionManager.Player;
        return f != null && f.era == CivEra.PreSpaceAge;
    }

    public static bool EraAllows(SurfaceBuildingType t, Faction builder = null) => EraAllows(Get(t), builder);

    /// Is this a species-unique building (SurfaceBuildingInfo.requiredSpecies)?
    public static bool IsSpeciesUnique(SurfaceBuildingType t)
    {
        var info = Get(t);
        return info != null && info.requiredSpecies >= 0;
    }

    /// How this class is drawn, and the fewest tiles it may be built with. See BuildShapeRules.
    static void Drawn(SurfaceBuildingType t, BuildDrawMode mode, int minTiles)
    {
        var info = _all[(int)t];
        if (info == null) return;
        info.drawMode = mode;
        info.minTiles = Mathf.Max(1, minTiles);
    }

    static void Require(SurfaceBuildingType t, float minIndex, string why)
    {
        var info = _all[(int)t];
        if (info == null) return;
        info.minIndex = minIndex;
        info.siteRequirement = why;
    }

    /// This structure lights the ground around it, out to `range` tiles.
    static void Project(SurfaceBuildingType t, float range)
    {
        var info = _all[(int)t];
        if (info != null) info.powerRange = range;
    }

    /// This structure carries its own plant: it generates, and lights its own ground.
    static void Reactor(SurfaceBuildingType t, float energyPerSec, float range)
    {
        var info = _all[(int)t];
        if (info == null) return;
        info.energyPerSec = energyPerSec;
        info.powerRange = range;
    }

    /// This structure needs `mw` of grid power to run at full output.
    static void Draw(SurfaceBuildingType t, float mw)
    {
        var info = _all[(int)t];
        if (info != null) info.powerDraw = mw;
    }

    // ---- Geometry ----
    // Rotate a footprint by 90° steps and re-normalize it so its origin is back at (0,0). Without the
    // normalize, a rotated piece would drift away from the cursor.
    public static Vector2Int[] Rotated(Vector2Int[] shape, int rotation)
    {
        rotation = ((rotation % 4) + 4) % 4;
        var outCells = new Vector2Int[shape.Length];
        for (int i = 0; i < shape.Length; i++)
        {
            int x = shape[i].x, y = shape[i].y;
            for (int r = 0; r < rotation; r++) { int nx = y; int ny = -x; x = nx; y = ny; }
            outCells[i] = new Vector2Int(x, y);
        }
        int minX = int.MaxValue, minY = int.MaxValue;
        foreach (var c in outCells) { minX = Mathf.Min(minX, c.x); minY = Mathf.Min(minY, c.y); }
        for (int i = 0; i < outCells.Length; i++) outCells[i] -= new Vector2Int(minX, minY);
        return outCells;
    }

    public static Vector2Int[] CellsOf(SurfaceBuildingType t, int rotation) => Rotated(Get(t).shape, rotation);

    /// The absolute cells a building would occupy at this origin and rotation.
    public static List<Vector2Int> Footprint(SurfaceBuildingType t, int x, int y, int rotation)
    {
        var list = new List<Vector2Int>();
        foreach (var c in CellsOf(t, rotation)) list.Add(new Vector2Int(x + c.x, y + c.y));
        return list;
    }

    /// Converts structures of a RETIRED type in a loaded world's list. Today that is only the Storage
    /// Depot: each of its tiles becomes a 1x1 Storage Facility on the same cell, keeping its level and
    /// condition, so a save keeps its warehouses (and its occupied tiles) and nothing has to be rebuilt.
    /// The capacity changes to the Facility's per-tile figure, which is the point of the swap.
    public static void MigrateRetired(List<PlacedBuilding> list)
    {
        if (list == null) return;
        for (int i = list.Count - 1; i >= 0; i--)
        {
            var p = list[i];
            if (p == null || p.Type != SurfaceBuildingType.StorageDepot) continue;
            list.RemoveAt(i);
            foreach (var c in Footprint(p))
                list.Add(new PlacedBuilding
                {
                    type = (int)SurfaceBuildingType.StorageFacility, x = c.x, y = c.y, rotation = 0,
                    efficiency = p.efficiency > 0f ? p.efficiency : 1f, level = p.level, health = p.health,
                });
        }
    }

    /// The cells a PLACED building actually occupies.
    ///
    /// A drawn building carries its OWN footprint — the player painted it — so it is read back rather
    /// than re-derived from its type's authored shape. Anything without stored cells falls back to that
    /// shape, which is what keeps every world built before drawing existed standing exactly as it was,
    /// and what lets the grown settlements (placed programmatically by CityGrowth, never drawn) keep
    /// working unchanged.
    public static List<Vector2Int> Footprint(PlacedBuilding p)
    {
        if (p != null && p.HasDrawnShape)
        {
            var drawn = new List<Vector2Int>(p.cellsX.Count);
            for (int i = 0; i < p.cellsX.Count && i < p.cellsY.Count; i++)
                drawn.Add(new Vector2Int(p.cellsX[i], p.cellsY[i]));
            return drawn;
        }
        return Footprint(p.Type, p.x, p.y, p.rotation);
    }
}
