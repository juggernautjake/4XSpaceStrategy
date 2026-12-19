using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

// ============================================================================================
// RACE RESOURCES — which ground, which ores and which worlds are worth more to which race (2026-12-14)
//
// "Determine how the presence of different resources affects play styles between the different races ...
// some resources would be more useful to some races than others." (Jacob)
//
// THREE LAYERS, ONE TABLE. Each race has a multiplier per RaceResource (1 = neutral), numbers in DesignBalance
// "Race resources". RaceWays already says how good a race is with a MACHINE (Pyrothian mines +20%); this says
// how good a race is with a kind of GROUND, a kind of ORE and a kind of WORLD, and so it never repeats a
// RaceWays number:
//
//   GROUND (live yield)  Every producing building — mine, plant, farm, lab, water works — is scaled by the
//                        race's take on the TERRAIN under its footprint: the average, over its tiles, of the
//                        race's multiplier for each tile's family (volcanic, icy, wet, living soil, arid, bare
//                        rock, metal crust, crystal). A Pyrothian plant on a lava field runs +20%, the same plant
//                        on a glacier -15%; a Cryithn one the other way round. It reads the tile's TYPE (the
//                        cover: a building on sea ice stands on ice). Applied in SurfaceOutput.Metal / Water /
//                        Research / Energy and Carrying's farm food — never to growth, housing or storage.
//                        Cached per building (ConditionalWeakTable, re-scanned only when SurfaceIndex.DataVersion
//                        or the building moves / changes / the player's race changes), so the economy tick pays
//                        one table lookup per building.
//   ORES (live research) Ores map to the same families (Pyronium = volcanic, Cryonite = icy, Quantite = crystal,
//                        Aurelium = rare elements, Ferralite = metal). A race studies its prized ores cheaper and
//                        its poor ones dearer (StudyCost, read by ResearchManager and the Ore Codex). Ore seams on
//                        tiles are switched off (OreGenerator.Enabled) — when they return, a seam under a mine is
//                        the natural next reader of OreKey.
//   WORLDS (decisions)   Appraise(b, species) scores a whole world for a race from its terrain make-up (one
//                        strided scan per world, cached), its world modifiers and its ground indexes (through the
//                        race's RaceWays numbers for the buildings that read each index). FactionAI adds it to its
//                        colonisation and homeworld scoring, and the Inspector shows it ("Prized for Pyrothians").
//
// RESEARCH. Each race has one civ tech that deepens its ground (ResourceTech): Terran Water Reclamation, Aquarii
// Pelagic Colonisation, Pyrothian Vent Mining, Cryithn Burrow Cities, Sylvan Root Networks. Once known, every
// POSITIVE affinity of the race grows by raceResourceTechGrowth (0.5: +20% -> +30%). Penalties stay.
//
// Nothing here is saved; every number comes from DesignBalance and the world as it is, so an old save simply
// starts producing at its race's ground rates. Species indices are TechContentSpecies' constants.
// ============================================================================================
public enum RaceResource { Water, Ice, Heat, Soil, Dry, Rock, Metal, Crystal, Rare }

public readonly struct WorldAppraisal
{
    public readonly float total;      // ~-0.3 .. +0.5; 0 = an ordinary world for this race
    public readonly string why;       // "+ volcanic ground · + Geothermal ground · - icy ground" (strongest first, no tags); ""
    public WorldAppraisal(float total, string why) { this.total = total; this.why = why ?? ""; }
}

public static class RaceResources
{
    public const int KeyCount = 9;   // RaceResource members

    // ---- The table (rebuilt when DesignBalance changes) --------------------------------------------------
    static float[,] table;           // [species, key]
    static float[,] indexMult;       // [species, SurfaceIndexKind] — IndexMult, NaN until first asked
    static DesignBalanceData builtFrom;
    static readonly Dictionary<long, string> indexTagCache = new Dictionary<long, string>();

    static RaceResources()
    {
        DesignBalance.OnChanged += Invalidate;
        SpeciesManager.OnSpeciesChanged += () => indexTagCache.Clear();
    }

    public static void Invalidate() { builtFrom = null; indexTagCache.Clear(); }

    static void Ensure()
    {
        var bal = DesignBalance.Current;
        if (table != null && ReferenceEquals(builtFrom, bal)) return;
        builtFrom = bal;
        int n = Mathf.Max(5, SpeciesDatabase.All.Count);
        table = new float[n, KeyCount];
        for (int s = 0; s < n; s++) for (int k = 0; k < KeyCount; k++) table[s, k] = 1f;
        int kinds = System.Enum.GetValues(typeof(SurfaceIndexKind)).Length;
        indexMult = new float[n, kinds];
        for (int s = 0; s < n; s++) for (int k = 0; k < kinds; k++) indexMult[s, k] = float.NaN;
        indexTagCache.Clear();
        if (bal == null) return;

        Set(TechContentSpecies.Terrans, RaceResource.Water, bal.terranWaterGround);
        Set(TechContentSpecies.Terrans, RaceResource.Soil, bal.terranSoilGround);
        Set(TechContentSpecies.Terrans, RaceResource.Rare, bal.terranRareElements);

        Set(TechContentSpecies.Aquarii, RaceResource.Water, bal.aquariiWaterGround);
        Set(TechContentSpecies.Aquarii, RaceResource.Ice, bal.aquariiIceGround);
        Set(TechContentSpecies.Aquarii, RaceResource.Dry, bal.aquariiDryGround);
        Set(TechContentSpecies.Aquarii, RaceResource.Heat, bal.aquariiHeatGround);

        Set(TechContentSpecies.Pyrothians, RaceResource.Heat, bal.pyroHeatGround);
        Set(TechContentSpecies.Pyrothians, RaceResource.Metal, bal.pyroMetalGround);
        Set(TechContentSpecies.Pyrothians, RaceResource.Ice, bal.pyroIceGround);
        Set(TechContentSpecies.Pyrothians, RaceResource.Water, bal.pyroWaterGround);

        Set(TechContentSpecies.Cryithn, RaceResource.Ice, bal.cryithnIceGround);
        Set(TechContentSpecies.Cryithn, RaceResource.Crystal, bal.cryithnCrystalGround);
        Set(TechContentSpecies.Cryithn, RaceResource.Rock, bal.cryithnRockGround);
        Set(TechContentSpecies.Cryithn, RaceResource.Heat, bal.cryithnHeatGround);

        Set(TechContentSpecies.Sylvans, RaceResource.Soil, bal.sylvanSoilGround);
        Set(TechContentSpecies.Sylvans, RaceResource.Rock, bal.sylvanRockGround);
        Set(TechContentSpecies.Sylvans, RaceResource.Dry, bal.sylvanDryGround);
        Set(TechContentSpecies.Sylvans, RaceResource.Heat, bal.sylvanHeatGround);
    }

    static void Set(int species, RaceResource key, float mult)
    {
        if (species < 0 || species >= table.GetLength(0)) return;
        table[species, (int)key] = Mathf.Clamp(mult, 0.25f, 3f);
    }

    /// The race's base multiplier for a resource (1 = neutral), before its resource tech.
    public static float Base(int species, RaceResource key)
    {
        Ensure();
        if (species < 0 || species >= table.GetLength(0)) return 1f;
        return table[species, (int)key];
    }

    /// The race's multiplier, with its resource tech's growth on the positive ones when `withTech`.
    public static float Affinity(int species, RaceResource key, bool withTech)
    {
        float m = Base(species, key);
        if (withTech && m > 1f) m = 1f + (m - 1f) * (1f + Mathf.Max(0f, DesignBalance.Current.raceResourceTechGrowth));
        return m;
    }

    // ---- The research tie ----------------------------------------------------------------------------

    /// The civ tech that deepens a race's ground (TechContentSpecies), or null.
    public static string ResourceTech(int species)
    {
        switch (species)
        {
            case TechContentSpecies.Terrans: return "TR_RECLAIM";
            case TechContentSpecies.Aquarii: return "AQ_PELAGIC";
            case TechContentSpecies.Pyrothians: return "PY_VENT";
            case TechContentSpecies.Cryithn: return "CR_BURROW";
            case TechContentSpecies.Sylvans: return "SY_ROOTS";
            default: return null;
        }
    }

    /// That tech's name, without building the tech database (the New Game screen asks before a game exists).
    public static string ResourceTechName(int species)
    {
        switch (species)
        {
            case TechContentSpecies.Terrans: return "Water Reclamation";
            case TechContentSpecies.Aquarii: return "Pelagic Colonisation";
            case TechContentSpecies.Pyrothians: return "Vent Mining";
            case TechContentSpecies.Cryithn: return "Burrow Cities";
            case TechContentSpecies.Sylvans: return "Root Networks";
            default: return null;
        }
    }

    /// Does this faction (null / the player = the player's research) know its race's resource tech?
    public static bool HasResourceTech(Faction f, int species)
    {
        string id = ResourceTech(species);
        if (id == null) return false;
        if (f == null || f == FactionManager.Player) return TechManager.IsResearched(id);
        return FactionResearch.Has(f, id);
    }

    /// The player's tech state for the player's race (the UI's figures).
    public static bool PlayerHasTech => HasResourceTech(null, SpeciesManager.CurrentIndex);

    // ---- Families ------------------------------------------------------------------------------------

    /// Which resource family a terrain belongs to, or -1 for none (gas, storm, neutral ground).
    public static int TerrainKey(TerrainType t)
    {
        switch (t)
        {
            case TerrainType.Ocean: case TerrainType.Lake: case TerrainType.River: case TerrainType.Reef:
            case TerrainType.Swamp: case TerrainType.Beach: case TerrainType.Island:
                return (int)RaceResource.Water;
            case TerrainType.Ice: case TerrainType.Snow: case TerrainType.Glacier: case TerrainType.FrozenSea:
            case TerrainType.Tundra: case TerrainType.CryoVolcano:
                return (int)RaceResource.Ice;
            case TerrainType.Volcano: case TerrainType.MagmaField: case TerrainType.LavaRock: case TerrainType.ObsidianFlat:
            case TerrainType.AshWaste: case TerrainType.GeyserField: case TerrainType.CrackedGround: case TerrainType.MoltenRock:
                return (int)RaceResource.Heat;
            case TerrainType.Plains: case TerrainType.Forest: case TerrainType.Grassland: case TerrainType.Jungle:
            case TerrainType.Savanna: case TerrainType.Steppe: case TerrainType.Taiga:
                return (int)RaceResource.Soil;
            case TerrainType.Desert: case TerrainType.Dunes: case TerrainType.SaltFlat: case TerrainType.Badlands:
            case TerrainType.Wasteland:
                return (int)RaceResource.Dry;
            case TerrainType.Mountains: case TerrainType.Hills: case TerrainType.Highlands: case TerrainType.Crater:
            case TerrainType.Barren: case TerrainType.Regolith: case TerrainType.Canyon:
                return (int)RaceResource.Rock;
            case TerrainType.MetallicCrust:
                return (int)RaceResource.Metal;
            case TerrainType.CrystalField:
                return (int)RaceResource.Crystal;
            default:
                return -1;
        }
    }

    /// Which resource family an ore belongs to.
    public static RaceResource OreKey(OreType ore)
    {
        switch (ore)
        {
            case OreType.Pyronium: case OreType.Uranite: return RaceResource.Heat;
            case OreType.Cryonite: case OreType.Helium3: return RaceResource.Ice;
            case OreType.Luminite: case OreType.Quantite: return RaceResource.Crystal;
            case OreType.Aurelium: case OreType.Argenite: case OreType.Platinode:
            case OreType.Neutronium: case OreType.Xenocryst: return RaceResource.Rare;
            default: return RaceResource.Metal;   // Ferralite, Cuprion, Titanex, Adamantine
        }
    }

    /// The player-facing word for a family ("volcanic ground").
    public static string KeyName(RaceResource k)
    {
        switch (k)
        {
            case RaceResource.Water: return "wet ground";
            case RaceResource.Ice: return "icy ground";
            case RaceResource.Heat: return "volcanic ground";
            case RaceResource.Soil: return "living soil";
            case RaceResource.Dry: return "arid ground";
            case RaceResource.Rock: return "bare rock";
            case RaceResource.Metal: return "metal crust";
            case RaceResource.Crystal: return "crystal fields";
            case RaceResource.Rare: return "rare elements";
            default: return k.ToString();
        }
    }

    // ---- GROUND: the live yield ----------------------------------------------------------------------

    class GroundEntry
    {
        public int species = -999, version = -1, type = -1, x, y, rotation, tiles;
        public float pos, neg;   // footprint-average positive / negative deviations (base, before tech)
        public float at = -999f; // when it was scanned (unscaled seconds)
    }

    /// A terrain change only ever comes with an index re-bake (SurfaceIndex.DataVersion, which any world's bake
    /// bumps), so a building is re-scanned on a new version — but at most this often, so a busy galaxy of bakes
    /// never turns into a footprint scan per building per frame.
    const float GroundRescanSeconds = 2f;

    static readonly ConditionalWeakTable<PlacedBuilding, GroundEntry> groundCache = new ConditionalWeakTable<PlacedBuilding, GroundEntry>();

    /// Does this building make something the ground can scale (metal, water, research, power or a farm's food)?
    public static bool Produces(SurfaceBuildingInfo info)
        => info != null && (info.metalPerSec > 0f || info.waterPerSec > 0f || info.researchPerSec > 0f
                            || info.energyPerSec > 0f || info.type == SurfaceBuildingType.Farm);

    /// The owner race's take on the ground under this building (1 = neutral). Cheap: cached per building.
    public static float GroundMult(CelestialBody b, PlacedBuilding p)
    {
        if (b?.surface == null || p == null) return 1f;
        int sp = SpeciesEconomy.SpeciesOfWorld(b);
        var e = groundCache.GetOrCreateValue(p);
        int ver = SurfaceIndex.DataVersion;
        float now = Time.unscaledTime;
        bool moved = e.species != sp || e.type != p.type || e.x != p.x || e.y != p.y
                     || e.rotation != p.rotation || e.tiles != p.TileCount;
        if (moved || (e.version != ver && now - e.at >= GroundRescanSeconds))
        {
            e.species = sp; e.version = ver; e.at = now; e.type = p.type; e.x = p.x; e.y = p.y; e.rotation = p.rotation; e.tiles = p.TileCount;
            Deviations(b, sp, SurfaceBuildingDatabase.Footprint(p), out e.pos, out e.neg);
        }
        if (e.pos == 0f && e.neg == 0f) return 1f;
        return Combine(e.pos, e.neg, HasResourceTech(b.owner, sp));
    }

    /// The same figure for a footprint not yet built (placement preview), for the player's race.
    public static float GroundMultAt(CelestialBody b, IEnumerable<Vector2Int> cells)
    {
        if (b?.surface == null || cells == null) return 1f;
        int sp = SpeciesManager.CurrentIndex;
        Deviations(b, sp, cells, out float pos, out float neg);
        if (pos == 0f && neg == 0f) return 1f;
        return Combine(pos, neg, PlayerHasTech);
    }

    static float Combine(float pos, float neg, bool tech)
    {
        var bal = DesignBalance.Current;
        if (tech) pos *= 1f + Mathf.Max(0f, bal.raceResourceTechGrowth);
        float cap = Mathf.Clamp(bal.raceGroundCap, 0f, 0.9f);
        return 1f + Mathf.Clamp(pos + neg, -cap, cap);
    }

    static void Deviations(CelestialBody b, int sp, IEnumerable<Vector2Int> cells, out float pos, out float neg)
    {
        pos = 0f; neg = 0f;
        var s = b.surface;
        int n = 0;
        foreach (var c in cells)
        {
            n++;
            if (c.x < 0 || c.y < 0 || c.x >= s.width || c.y >= s.height) continue;
            var t = s.tiles[c.x, c.y];
            if (t == null) continue;
            int k = TerrainKey(t.type);
            if (k < 0) continue;
            float d = Base(sp, (RaceResource)k) - 1f;
            if (d > 0f) pos += d; else neg += d;
        }
        if (n > 0) { pos /= n; neg /= n; }
    }

    // ---- ORES: the research tie ----------------------------------------------------------------------

    /// What studying this ore costs the PLAYER's race: cheaper for its prized families, dearer for its poor.
    public static int StudyCost(OreType ore)
    {
        var info = OreDatabase.Get(ore);
        if (info == null) return 0;
        float w = Mathf.Max(0f, DesignBalance.Current.raceOreStudyWeight);
        float aff = Affinity(SpeciesManager.CurrentIndex, OreKey(ore), PlayerHasTech);
        float mult = Mathf.Clamp(1f - (aff - 1f) * w, 0.6f, 1.4f);
        return Mathf.Max(1, Mathf.RoundToInt(info.researchCost * mult));
    }

    /// "Pyrothians: prized (volcanic ground +20%) — study -20%" for the Ore Codex, or "" when neutral.
    public static string OreTag(OreType ore)
    {
        int sp = SpeciesManager.CurrentIndex;
        float aff = Affinity(sp, OreKey(ore), PlayerHasTech);
        int pct = Mathf.RoundToInt((aff - 1f) * 100f);
        if (pct == 0) return "";
        var info = OreDatabase.Get(ore);
        int cost = StudyCost(ore);
        int delta = info != null && info.researchCost > 0 ? Mathf.RoundToInt((cost / (float)info.researchCost - 1f) * 100f) : 0;
        string hex = pct > 0 ? "5AD88C" : "FF7A6E";
        return $"<color=#{RacePalette.UiHex(sp)}>{SpeciesDatabase.Get(sp).name}:</color> <color=#{hex}>" +
               (pct > 0 ? "prized" : "poor fit") + $" ({KeyName(OreKey(ore))} {Pct(aff)})</color>" +
               (delta != 0 ? $" — study {(delta > 0 ? "+" : "")}{delta}%" : "");
    }

    // ---- WORLDS: appraisal -----------------------------------------------------------------------------

    class Composition
    {
        public PlanetSurface surface;
        public CelestialBodyType type;
        public int air = -1;
        public bool bio;
        public readonly float[] frac = new float[KeyCount];
    }

    static readonly ConditionalWeakTable<CelestialBody, Composition> comps = new ConditionalWeakTable<CelestialBody, Composition>();
    const int CompositionSamples = 2048;   // a strided scan: enough to read the make-up of any world

    /// A world's make-up by resource family (fractions 0..1). One strided scan per world, re-taken when its
    /// surface, type, air or biosphere changes (terraforming).
    static Composition CompositionOf(CelestialBody b)
    {
        if (b?.surface == null || b.surface.tiles == null) return null;
        var c = comps.GetOrCreateValue(b);
        int air = Mathf.RoundToInt(b.atmospheres * 2f);
        if (ReferenceEquals(c.surface, b.surface) && c.type == b.type && c.air == air && c.bio == b.biosphereActive) return c;
        c.surface = b.surface; c.type = b.type; c.air = air; c.bio = b.biosphereActive;
        for (int k = 0; k < KeyCount; k++) c.frac[k] = 0f;
        var s = b.surface;
        int w = s.width, h = s.height;
        if (w <= 0 || h <= 0) return c;
        int step = Mathf.Max(1, Mathf.CeilToInt(Mathf.Sqrt(w * h / (float)CompositionSamples)));
        int n = 0;
        for (int y = 0; y < h; y += step)
            for (int x = 0; x < w; x += step)
            {
                var t = s.tiles[x, y];
                if (t == null) continue;
                n++;
                int k = TerrainKey(t.type);
                if (k >= 0) c.frac[k] += 1f;
            }
        if (n > 0) for (int k = 0; k < KeyCount; k++) c.frac[k] /= n;
        return c;
    }

    /// How much a world is worth to a race for its resources: its terrain make-up, its ground indexes (through
    /// the race's RaceWays numbers) and its rare elements. `f` = whose research counts (null = the player's).
    public static WorldAppraisal Appraise(CelestialBody b, int species, Faction f = null)
        => Evaluate(b, species, f, true);

    /// The appraisal's number alone, without the words (the AI asks this of every candidate world; no allocation
    /// once the world's make-up is cached).
    public static float Score(CelestialBody b, int species, Faction f = null)
        => Evaluate(b, species, f, false).total;

    static WorldAppraisal Evaluate(CelestialBody b, int species, Faction f, bool explain)
    {
        if (b == null) return new WorldAppraisal(0f, "");
        bool tech = HasResourceTech(f, species);
        var comp = CompositionOf(b);

        // The three strongest contributions, for the readout. No allocation beyond the final string.
        float total = 0f;
        float c0 = 0f, c1 = 0f, c2 = 0f; string n0 = null, n1 = null, n2 = null;

        if (comp != null)
            for (int k = 0; k < KeyCount; k++)
            {
                if (comp.frac[k] < 0.05f) continue;
                float d = comp.frac[k] * (Affinity(species, (RaceResource)k, tech) - 1f);
                if (d == 0f) continue;
                total += d;
                Keep(ref c0, ref n0, ref c1, ref n1, ref c2, ref n2, d, KeyName((RaceResource)k));
            }

        // Ground indexes, through the race's own machines (RaceWays / SylvanWays) — half weight: a world having
        // the ground is not the same as building on all of it.
        foreach (var k in GroundKinds)
        {
            float m = IndexMult(species, k);
            if (Mathf.Abs(m - 1f) < 0.005f) continue;
            float pres = IndexPresence(b, k, comp);
            if (pres <= 0f) continue;
            float d = 0.5f * pres * (m - 1f);
            total += d;
            Keep(ref c0, ref n0, ref c1, ref n1, ref c2, ref n2, d, SurfaceIndex.ShortName(k) + " ground");
        }

        if (WorldModifiers.Has(b, WorldModifier.HighQualityMinerals))
        {
            float d = 0.6f * (Affinity(species, RaceResource.Rare, tech) - 1f);
            if (d != 0f) { total += d; Keep(ref c0, ref n0, ref c1, ref n1, ref c2, ref n2, d, "rare elements"); }
        }

        if (!explain) return new WorldAppraisal(total, "");
        var sb = new System.Text.StringBuilder();
        Why(sb, n0, c0); Why(sb, n1, c1); Why(sb, n2, c2);
        return new WorldAppraisal(total, sb.ToString());
    }

    static void Keep(ref float c0, ref string n0, ref float c1, ref string n1, ref float c2, ref string n2, float d, string name)
    {
        float a = Mathf.Abs(d);
        if (a > Mathf.Abs(c0)) { c2 = c1; n2 = n1; c1 = c0; n1 = n0; c0 = d; n0 = name; }
        else if (a > Mathf.Abs(c1)) { c2 = c1; n2 = n1; c1 = d; n1 = name; }
        else if (a > Mathf.Abs(c2)) { c2 = d; n2 = name; }
    }

    static void Why(System.Text.StringBuilder sb, string name, float d)
    {
        if (name == null || Mathf.Abs(d) < 0.01f) return;
        if (sb.Length > 0) sb.Append(" · ");
        sb.Append(d > 0f ? "+ " : "- ").Append(name);
    }

    /// A word for an appraisal, and its colour.
    public static string Label(float total, out Color colour)
    {
        if (total >= 0.15f) { colour = UITheme.Good; return "Prized"; }
        if (total >= 0.05f) { colour = UITheme.Accent; return "Good fit"; }
        if (total > -0.05f) { colour = UITheme.SubText; return "Ordinary"; }
        if (total > -0.15f) { colour = UITheme.Warn; return "Poor fit"; }
        colour = UITheme.Bad; return "Hostile ground";
    }

    /// The Inspector's line: "Prized for Pyrothians  + volcanic ground · + Geothermal ground". Cached per world.
    public static string AppraisalLine(CelestialBody b)
    {
        if (b == null) return "";
        int sp = SpeciesManager.CurrentIndex;
        var c = lines.GetOrCreateValue(b);
        int frame = Time.frameCount;
        if (c.species == sp && frame - c.frame < 30 && c.text != null) return c.text;
        var a = Appraise(b, sp, null);
        string word = Label(a.total, out var col);
        c.species = sp; c.frame = frame;
        c.text = $"<color=#{ColorUtility.ToHtmlStringRGB(col)}><b>{word}</b></color> <color=#9FB4C8>for {SpeciesDatabase.Get(sp).name}</color>" +
                 (a.why.Length > 0 ? $"  <size=10><color=#9FB4C8>{a.why}</color></size>" : "");
        return c.text;
    }

    class LineCache { public int species = -1, frame = -1000; public string text; }
    static readonly ConditionalWeakTable<CelestialBody, LineCache> lines = new ConditionalWeakTable<CelestialBody, LineCache>();

    static readonly SurfaceIndexKind[] GroundKinds =
    {
        SurfaceIndexKind.Mineral, SurfaceIndexKind.Geothermal, SurfaceIndexKind.Fertile,
        SurfaceIndexKind.Wind, SurfaceIndexKind.Solar, SurfaceIndexKind.Water,
    };

    /// 0..1: how much of a ground index a world offers, from whole-world facts (no index bake — the AI asks this
    /// of every world).
    static float IndexPresence(CelestialBody b, SurfaceIndexKind k, Composition comp)
    {
        switch (k)
        {
            case SurfaceIndexKind.Mineral:
                return Mathf.Clamp01(0.25f + (WorldModifiers.Has(b, WorldModifier.VastMineralDeposits) ? 0.4f : 0f)
                                           + (WorldModifiers.Has(b, WorldModifier.HighQualityMinerals) ? 0.25f : 0f));
            case SurfaceIndexKind.Geothermal:
                return b.type == CelestialBodyType.VolcanicPlanet ? 0.9f : b.hasTectonics ? 0.5f : 0.15f;
            case SurfaceIndexKind.Fertile:
                if (WorldModifiers.Has(b, WorldModifier.FertileWorld)) return 0.9f;
                return Mathf.Max(b.biosphereActive ? 0.5f : 0f, comp != null ? comp.frac[(int)RaceResource.Soil] : 0f);
            case SurfaceIndexKind.Wind:
                return WorldModifiers.Has(b, WorldModifier.ExtremeWeather) ? 0.8f : Mathf.Clamp(b.atmospheres * 0.25f, 0f, 0.5f);
            case SurfaceIndexKind.Solar:
                return SurfaceIndex.SolarSurfaceMax(b) * (b.tidallyLocked ? 0.5f : 1f);
            case SurfaceIndexKind.Water:
                return comp != null ? comp.frac[(int)RaceResource.Water] : (b.type == CelestialBodyType.OceanPlanet ? 0.85f : 0.1f);
            default: return 0f;
        }
    }

    // ---- Ground indexes through RaceWays (derived, never a second number) ------------------------------

    /// The race's strongest leaning among the buildings that read this index (its RaceWays / SylvanWays output
    /// multipliers), e.g. Pyrothian Geothermal 1.25, Sylvan Fertile 1.5; 1 when it has none.
    public static float IndexMult(int species, SurfaceIndexKind k)
    {
        if (k == SurfaceIndexKind.None) return 1f;
        Ensure();
        int ki = (int)k;
        if (species < 0 || species >= indexMult.GetLength(0) || ki >= indexMult.GetLength(1)) return ComputeIndexMult(species, k);
        float v = indexMult[species, ki];
        if (float.IsNaN(v)) indexMult[species, ki] = v = ComputeIndexMult(species, k);
        return v;
    }

    static float ComputeIndexMult(int species, SurfaceIndexKind k)
    {
        var prof = SpeciesEconomy.For(species);
        float best = 1f;
        foreach (var info in SurfaceBuildingDatabase.All)
        {
            if (!ReadsIndex(info, k, species, prof)) continue;
            float m = SpeciesEconomy.OutputMult(prof, info.type);
            if (Mathf.Abs(m - 1f) > Mathf.Abs(best - 1f)) best = m;
        }
        return best;
    }

    static bool ReadsIndex(SurfaceBuildingInfo info, SurfaceIndexKind k, int species, SpeciesEconomyProfile prof)
        => info != null && !info.retired && !info.preSpaceAgeOnly && info.index == k   // 2026-12-18: not the Pre-Space Age plants
           && (info.requiredSpecies < 0 || info.requiredSpecies == species)
           && !prof.unavailable.ContainsKey(info.type) && Produces(info);

    /// "Pyrothian: Heart Vent +25%" — the player's race's leaning on an index, for the overlay legend, the
    /// survey line and the index buttons; "" when it has none. Uses the race's own building names. Cached.
    public static string IndexTag(SurfaceIndexKind k)
    {
        if (k == SurfaceIndexKind.None) return "";
        Ensure();
        int sp = SpeciesManager.CurrentIndex;
        long key = ((long)sp << 8) | (long)k;
        if (indexTagCache.TryGetValue(key, out var cached)) return cached;
        var prof = SpeciesEconomy.For(sp);
        var sb = new System.Text.StringBuilder();
        foreach (var info in SurfaceBuildingDatabase.All)
        {
            if (!ReadsIndex(info, k, sp, prof)) continue;
            float m = SpeciesEconomy.OutputMult(prof, info.type);
            int pct = Mathf.RoundToInt((m - 1f) * 100f);
            if (pct == 0) continue;
            if (sb.Length > 0) sb.Append(" · ");
            sb.Append(info.name).Append(' ').Append($"<color=#{(pct > 0 ? "5AD88C" : "FF7A6E")}>{Pct(m)}</color>");
        }
        string s = sb.Length == 0 ? "" : $"<color=#{RacePalette.UiHex(sp)}>{SpeciesDatabase.Get(sp).name}:</color> {sb}";
        indexTagCache[key] = s;
        return s;
    }

    /// "volcanic ground +20% for Pyrothians" for a terrain under the cursor (the player's race, with its tech), or "".
    public static string TerrainTag(TerrainType t)
    {
        int k = TerrainKey(t);
        if (k < 0) return "";
        int sp = SpeciesManager.CurrentIndex;
        float m = Affinity(sp, (RaceResource)k, PlayerHasTech);
        if (Mathf.Abs(m - 1f) < 0.005f) return "";
        return $"<color=#{(m > 1f ? "5AD88C" : "FF7A6E")}>{KeyName((RaceResource)k)} {Pct(m)}</color> <color=#{RacePalette.UiHex(sp)}>for {SpeciesDatabase.Get(sp).name}</color>";
    }

    /// The placement preview's part: "ground +12% for Pyrothians" for a producing building's footprint, or null.
    public static string PreviewText(CelestialBody b, SurfaceBuildingInfo info, IEnumerable<Vector2Int> cells)
    {
        if (!Produces(info)) return null;
        float m = GroundMultAt(b, cells);
        if (Mathf.Abs(m - 1f) < 0.005f) return null;
        int sp = SpeciesManager.CurrentIndex;
        return $"<color=#{(m > 1f ? "5AD88C" : "FF7A6E")}>ground {Pct(m)}</color> <color=#{RacePalette.UiHex(sp)}>for {SpeciesDatabase.Get(sp).name}</color>";
    }

    /// The building card's line: "Ground +12% for Pyrothians — the terrain under it suits them (already in these
    /// figures)." Null on neutral ground or for a building that makes nothing the ground scales.
    public static string GroundNote(CelestialBody b, PlacedBuilding p)
    {
        if (p == null || !Produces(p.Info)) return null;
        float m = GroundMult(b, p);
        if (Mathf.Abs(m - 1f) < 0.005f) return null;
        int sp = SpeciesEconomy.SpeciesOfWorld(b);
        return $"<color=#{(m > 1f ? "5AD88C" : "FF7A6E")}>Ground {Pct(m)}</color> <color=#{RacePalette.UiHex(sp)}>for {SpeciesDatabase.Get(sp).name}</color>" +
               $" <color=#9FB4C8>— the terrain under it {(m > 1f ? "suits" : "does not suit")} them (already in these figures).</color>";
    }

    // ---- The codex -------------------------------------------------------------------------------------

    /// "Volcanic ground +20% · metal crust +20% · icy ground -15% · wet ground -10%. Ores: studies volcanic and
    /// metal ores cheaper. Deepened by Vent Mining." — the codex / species card line. Allocates: UI-build time only.
    public static string AffinityLine(int species)
    {
        var sb = new System.Text.StringBuilder();
        for (int k = 0; k < KeyCount; k++)
        {
            if ((RaceResource)k == RaceResource.Rare) continue;   // ores / worlds only: said below
            float m = Base(species, (RaceResource)k);
            int pct = Mathf.RoundToInt((m - 1f) * 100f);
            if (pct == 0) continue;
            if (sb.Length > 0) sb.Append(" · ");
            sb.Append(KeyName((RaceResource)k)).Append(pct > 0 ? " +" : " ").Append(pct).Append('%');
        }
        if (sb.Length > 0) sb.Insert(0, "Ground yields: ").Append('.');

        var prized = new List<string>(); var poor = new List<string>();
        for (int k = 0; k < KeyCount; k++)
        {
            float m = Base(species, (RaceResource)k);
            if (k == (int)RaceResource.Dry || k == (int)RaceResource.Soil || k == (int)RaceResource.Water || k == (int)RaceResource.Rock) continue;   // no ores
            if (m > 1.005f) prized.Add(OreFamilyWord((RaceResource)k));
            else if (m < 0.995f) poor.Add(OreFamilyWord((RaceResource)k));
        }
        if (prized.Count > 0) sb.Append(" Studies ").Append(string.Join(", ", prized)).Append(" cheaper");
        if (poor.Count > 0) sb.Append(prized.Count > 0 ? "; " : " Studies ").Append(string.Join(", ", poor)).Append(" dearer");
        if (prized.Count > 0 || poor.Count > 0) sb.Append('.');

        string tech = ResourceTechName(species);
        if (tech != null) sb.Append(" Deepened by ").Append(tech).Append('.');
        string seeks = Seeks(species);
        if (seeks.Length > 0) sb.Append(" Seeks ").Append(seeks).Append('.');
        return sb.ToString().Trim();
    }

    static string OreFamilyWord(RaceResource k)
    {
        switch (k)
        {
            case RaceResource.Heat: return "fire ores (Pyronium, Uranite)";
            case RaceResource.Ice: return "ice ores (Cryonite, Helium-3)";
            case RaceResource.Crystal: return "crystals (Luminite, Quantite)";
            case RaceResource.Metal: return "metal ores";
            case RaceResource.Rare: return "rare elements";
            default: return KeyName(k);
        }
    }

    /// Where the race settles, in a few words (the design's play-style line).
    public static string Seeks(int species)
    {
        switch (species)
        {
            case TechContentSpecies.Terrans: return "temperate worlds with rivers, seas and rare-element deposits";
            case TechContentSpecies.Aquarii: return "ocean worlds and ice moons with seas beneath";
            case TechContentSpecies.Pyrothians: return "volcanic worlds with live plates and metal crusts";
            case TechContentSpecies.Cryithn: return "cold, rocky and icy worlds with crystal fields";
            case TechContentSpecies.Sylvans: return "bright, living worlds with deep soil";
            default: return "";
        }
    }

    static string Pct(float mult)
    {
        int pct = Mathf.RoundToInt((mult - 1f) * 100f);
        return (pct >= 0 ? "+" : "") + pct + "%";
    }
}
