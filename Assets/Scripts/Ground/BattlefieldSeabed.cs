using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// THE SEABED: PROPS, PLANTS AND SEABED STRUCTURES (2026-12-18, docs/battle-theatres.md §5, stage A3).
///
/// Jacob: "...and maybe even under water battles", and earlier "Please really work on how water is
/// rendered at every level of play". Design §5: "The battlefield is the G3 builder's region with the ocean
/// cells turned inside out: the seabed is the terrain mesh ... Buildings on ocean cells become seabed
/// structures: domes, pens, kelp farms, cable runs." BattlefieldBuilder now gives ocean cells real depth;
/// this file furnishes the floor it makes:
///
///   SEA LOOK    SeaColour: the water's own colour and clarity from the world (warm seas turquoise and
///               clear, cold seas green-grey and murky; methane, ammonia, sulphur and under-ice seas are
///               ALIEN: amber, violet, yellow-green, with glowing life). Shaders read it as globals.
///   PROPS       by depth band (Scatter): sea grass, kelp (or coral in warm water) and rocks in the
///               shallows; kelp, coral, boulders on the shelf; bare rock, boulders and hydrothermal vents
///               (with a shimmering plume) in the deep; coral heads and reef shelves on Reef cells; one or
///               two wrecks (a sunk ship, or a crashed starship on alien worlds). Alien worlds get glowing
///               fronds for kelp and crystal reefs for coral.
///   PLANTS      kelp, sea grass and fronds sway with a current in the vertex shader
///               (Battlefield/Sealife), instanced by this file's Layer, batched by colour like the props.
///   STRUCTURES  every building on an open-sea cell (TakeSeaPlots lifts it out of BattlefieldStructures'
///               plan): pressure domes with lit windows joined by tube corridors and a sonar mast (most
///               buildings), a kelp-farm grid (farms), fish pens (other agriculture), a power hub
///               (electrical); power and data cables run along the seabed from each to the nearest coast
///               and between groups, with lit junction boxes. A dev option (StampDemo) stamps a colony on
///               a sea with no buildings so the look can be judged.
///
/// Static parts go through the field's BattlefieldInstancer (BattlefieldProps' drawer); Emit is the model
/// swap point for seabed props, the Site* methods for seabed structures.
///
/// UNDERWATER PLANTS PASS (2026-12-18, Jacob: "Work on under water plants…" and "Different kinds of rocks and
/// plants"). The plants and corals are now VegetationLibrary meshes with their own vertex colours, all
/// swaying (or barely, for stony corals) in Battlefield/Sealife: giant KELP (a stipe with blades up its
/// length, gas floats, a trailing canopy; three to six stipes a holdfast, so cold shallows become kelp
/// forests), SEA-GRASS meadows (several tufts a spot), CORAL gardens mixing branching staghorn, brain
/// heads, table corals, swaying sea fans, anemones and sponges (barrels, tube clusters, vases), sponges
/// and anemones on shelf rocks, and on alien seas feathery GLOWING FRONDS. Placement by depth is unchanged.
public static class BattlefieldSeabed
{
    public enum Kind { Kelp, Grass, Coral, ReefShelf, Rock, Boulder, Vent, GlowFrond, CrystalReef, Wreck }
    public enum SiteKind { Domes, KelpFarm, FishPens, PowerHub }

    /// A seabed structure on one cell.
    public sealed class SeaSite
    {
        public BattlefieldCell cell;
        public SiteKind kind;
        public bool anchor;     // the group's main cell: the big dome, the sonar mast, the cable to shore
        public int group;       // cells of one building (or one stamped colony) share a group
    }

    public static bool IsOpenSea(TerrainType t) => t == TerrainType.Ocean || t == TerrainType.Reef;

    // ============================================================================================
    // SEA LOOK
    // ============================================================================================

    /// When set, overrides the world's own answer (dev: see alien life on any sea).
    public static bool? ForceAlien;

    /// The water's colour (what the fog turns to under water), whether the sea is alien, and how clear.
    public static Color SeaColour(BattlefieldData d, out bool alien, out float clarity)
    {
        var b = d.body;
        float celsius = 15f;
        var centre = d.CellAt(new Vector2Int(d.cx, d.cy));
        if (centre != null) celsius = centre.celsius;
        bool exoticType = b.type == CelestialBodyType.VolcanicPlanet || b.type == CelestialBodyType.IcePlanet
                       || b.type == CelestialBodyType.BarrenPlanet || b.type == CelestialBodyType.Moon
                       || b.type == CelestialBodyType.Asteroid || b.type == CelestialBodyType.GasGiant;
        bool crystals = false;
        foreach (var c in d.cells.Values)
            if (c.tile != null && (c.tile.type == TerrainType.CrystalField || c.tile.type == TerrainType.MetallicCrust)) { crystals = true; break; }
        alien = ForceAlien ?? (exoticType || celsius < -40f || celsius > 90f || crystals);

        Color sea;
        if (!alien)
        {
            if (celsius > 22f) { sea = new Color(0.05f, 0.40f, 0.46f); clarity = 1.15f; }        // tropical: clear turquoise
            else if (celsius > 6f) { sea = new Color(0.04f, 0.27f, 0.38f); clarity = 0.8f; }     // temperate blue
            else { sea = new Color(0.06f, 0.24f, 0.25f); clarity = 0.55f; }                      // cold: green-grey, plankton
        }
        else if (celsius < -40f) { sea = new Color(0.42f, 0.28f, 0.07f); clarity = 0.45f; }       // methane / ethane: amber
        else if (celsius > 60f || b.type == CelestialBodyType.VolcanicPlanet) { sea = new Color(0.24f, 0.33f, 0.07f); clarity = 0.4f; }  // sulphur
        else { sea = new Color(0.18f, 0.09f, 0.36f); clarity = 0.65f; }                          // ammonia / exotic: violet
        if (b.hostStar != null)
        {
            var s = b.hostStar.color;
            float m = Mathf.Max(0.001f, Mathf.Max(s.r, Mathf.Max(s.g, s.b)));
            sea = Color.Lerp(sea, new Color(s.r / m, s.g / m, s.b / m) * sea.maxColorComponent, 0.15f);
        }
        sea.a = 1f;
        return sea;
    }

    static readonly int IdSea = Shader.PropertyToID("_BattlefieldSea");
    static readonly int IdWaterY = Shader.PropertyToID("_BattlefieldWaterY");
    static readonly int IdSeaColor = Shader.PropertyToID("_BattlefieldSeaColor");

    /// Globals the terrain, sea-life and water shaders read (caustics below the water line).
    public static void ApplyGlobals(BattlefieldData d)
    {
        Shader.SetGlobalFloat(IdSea, d.hasSea ? 1f : 0f);
        Shader.SetGlobalFloat(IdWaterY, d.origin.y);
        Shader.SetGlobalColor(IdSeaColor, d.seaColor);
        Shader.SetGlobalFloat("_BattlefieldAbsorb", 40f * d.seaClarity + 10f);   // metres for light to fall to 1/e
        Shader.SetGlobalFloat("_BattlefieldCamDepth", 0f);
    }

    public static void ClearGlobals() => Shader.SetGlobalFloat(IdSea, 0f);

    // ============================================================================================
    // SITES: which cells hold seabed structures
    // ============================================================================================

    /// Lift every plot on an open-sea cell out of the land plan (so BattlefieldStructures does not stand a
    /// land building on the sea floor) and return it as a seabed site.
    public static List<SeaSite> TakeSeaPlots(BattlefieldData d, BattlefieldStructures.Plan plan)
    {
        var sites = new List<SeaSite>();
        var take = new List<int>();
        var groups = new Dictionary<PlacedBuilding, int>();
        foreach (var kv in plan.plots)
        {
            var pl = kv.Value;
            if (pl == null || pl.cell == null || pl.cell.tile == null || !IsOpenSea(pl.cell.tile.type)) continue;
            take.Add(kv.Key);
            int g;
            if (pl.building == null || !groups.TryGetValue(pl.building, out g))
            {
                g = groups.Count + 1;
                if (pl.building != null) groups[pl.building] = g;
            }
            SiteKind kind = SiteKind.Domes;
            SurfaceBuildingInfo info = null;
            try { info = SurfaceBuildingDatabase.Get(pl.type); } catch { }
            if (pl.type == SurfaceBuildingType.Farm) kind = SiteKind.KelpFarm;
            else if (info != null && info.category == SurfaceBuildingCategory.Agriculture) kind = (pl.index & 1) == 0 ? SiteKind.FishPens : SiteKind.KelpFarm;
            else if (info != null && info.category == SurfaceBuildingCategory.Electrical) kind = SiteKind.PowerHub;
            sites.Add(new SeaSite { cell = pl.cell, kind = kind, anchor = pl.anchor, group = g });
        }
        foreach (int k in take) plan.plots.Remove(k);
        return sites;
    }

    /// Dev: a demo colony on the region's sea: a three-cell dome cluster, a kelp farm, fish pens and a power
    /// hub, on open-sea cells (preferring cells with sea all round), spread out from the centre.
    public static List<SeaSite> StampDemo(BattlefieldData d)
    {
        var sites = new List<SeaSite>();
        var cand = new List<BattlefieldCell>();
        var nb = new List<Vector2Int>(8);
        foreach (var c in d.cells.Values)
        {
            if (!c.inRegion || c.tile == null || c.tile.type != TerrainType.Ocean) continue;
            if (Mathf.Abs(c.centre.x) > d.radius - 1 || Mathf.Abs(c.centre.y) > d.radius - 1) continue;
            cand.Add(c);
        }
        if (cand.Count == 0) return sites;
        int Open(BattlefieldCell c)
        {
            SphereGrid.Neighbours8(d.gridW, d.gridH, c.cell.x, c.cell.y, nb);
            int n = 0;
            foreach (var q in nb) { var t = d.body.surface.tiles[q.x, q.y]; if (t != null && t.type == TerrainType.Ocean) n++; }
            return n;
        }
        cand.Sort((a, b) =>
        {
            int oa = Open(a) >= 8 ? 0 : 1, ob = Open(b) >= 8 ? 0 : 1;
            if (oa != ob) return oa.CompareTo(ob);
            return a.centre.sqrMagnitude.CompareTo(b.centre.sqrMagnitude);
        });
        var used = new List<Vector2>();
        SiteKind[] order = { SiteKind.Domes, SiteKind.KelpFarm, SiteKind.FishPens, SiteKind.PowerHub };
        int g = 1;
        foreach (var c in cand)
        {
            if (g > order.Length) break;
            bool far = true;
            foreach (var u in used) if ((u - c.centre).sqrMagnitude < 9f) { far = false; break; }
            if (!far) continue;
            var kind = order[g - 1];
            sites.Add(new SeaSite { cell = c, kind = kind, anchor = true, group = g });
            used.Add(c.centre);
            if (kind == SiteKind.Domes)
            {
                // Two more cells of the cluster: open-sea neighbours (cube-sphere steps).
                SphereGrid.Neighbours8(d.gridW, d.gridH, c.cell.x, c.cell.y, nb);
                int added = 0;
                foreach (var q in nb)
                {
                    if (added >= 2) break;
                    var bc = d.CellAt(q);
                    if (bc == null || !bc.inRegion || bc.tile == null || bc.tile.type != TerrainType.Ocean) continue;
                    if ((q.x + q.y + added) % 2 == 1 && added == 0) continue;   // spread them, not side by side
                    sites.Add(new SeaSite { cell = bc, kind = SiteKind.Domes, anchor = false, group = g });
                    used.Add(bc.centre);
                    added++;
                }
            }
            g++;
        }
        return sites;
    }

    // ============================================================================================
    // GENERATE
    // ============================================================================================

    static float Hash01(int x, int y, int salt)
    {
        unchecked
        {
            uint h = (uint)(x * 73856093) ^ (uint)(y * 19349663) ^ (uint)(salt * 83492791);
            h ^= h >> 13; h *= 0x5bd1e995; h ^= h >> 15;
            return (h & 0xffffff) / 16777216f;
        }
    }

    /// Fill the field's sea: sea look on the data, props and plants, structures. Returns the layer the
    /// viewer draws each frame (plants, plumes) and BattlefieldUnderwater reads (vents, pens).
    public static Layer Generate(BattlefieldData d, List<SeaSite> sites, BattlefieldInstancer inst, int seed)
    {
        d.hasSea = true;
        d.seaColor = SeaColour(d, out d.alienSea, out d.seaClarity);
        float maxDepth = 0f;
        for (int i = 0; i < d.height.Length; i++)
        {
            float wy = d.waterY[i];
            if (!float.IsNaN(wy)) maxDepth = Mathf.Max(maxDepth, wy - d.height[i]);
        }
        d.maxSeaDepth = maxDepth;

        var layer = new Layer { sea = d.seaColor, alien = d.alienSea, clarity = d.seaClarity };
        float ang = Hash01(seed, 3, 7) * Mathf.PI * 2f;
        layer.current = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang));
        int before = inst.Count;
        Scatter(d, inst, layer, seed);
        if (sites != null && sites.Count > 0) Structures(d, sites, inst, layer);
        layer.Seal();
        d.seabedParts = inst.Count - before + layer.SwayCount;
        return layer;
    }

    // ---- props --------------------------------------------------------------------------------

    static float Band(float depth, float a, float b) => Mathf.Clamp01(Mathf.InverseLerp(a, b, depth));

    static void Scatter(BattlefieldData d, BattlefieldInstancer inst, Layer layer, int seed)
    {
        float t = BattlefieldScale.TileMetres;
        int V = d.vertsX;
        float celsius = 15f;
        var centre = d.CellAt(new Vector2Int(d.cx, d.cy));
        if (centre != null) celsius = centre.celsius;
        bool warm = celsius > 20f, alien = d.alienSea;
        byte block = (byte)(BattlefieldData.TileFlag.Road | BattlefieldData.TileFlag.Structure | BattlefieldData.TileFlag.Paved);
        var wreckCand = new List<Vector2Int>();
        const int MaxVents = 24;

        for (int tz = 0; tz < d.tilesX; tz++)
            for (int tx = 0; tx < d.tilesX; tx++)
            {
                int i = tz * d.tilesX + tx;
                if (!d.Has(i, BattlefieldData.TileFlag.Water) || (d.tileFlags[i] & block) != 0) continue;
                var type = d.tileType[i];
                if (!IsOpenSea(type)) continue;
                float wy = d.waterY[tz * V + tx];
                if (float.IsNaN(wy)) continue;
                float x = (tx + 0.5f) * t, z = (tz + 0.5f) * t;
                float D = wy - d.HeightAt(x, z);
                if (D < 0.8f) continue;
                if (D > 12f && D < 160f && Hash01(tx, tz, seed + 977) < 0.002f) wreckCand.Add(new Vector2Int(tx, tz));

                // Patchy: meadows, kelp forests and coral gardens come in clumps.
                float patch = Mathf.PerlinNoise(tx / 9f + seed * 0.001f, tz / 9f + 3.3f) * 1.6f + 0.1f;
                float r = Hash01(tx, tz, seed);
                bool reef = type == TerrainType.Reef;
                Kind k; bool any = true;
                float shallow = 1f - Band(D, 14f, 22f), shelf = Band(D, 14f, 22f) * (1f - Band(D, 45f, 60f)), deep = Band(D, 45f, 60f);
                float pGrass, pKelp, pCoral, pShelf = 0f, pRock, pBoulder, pVent;
                if (reef)
                {
                    pCoral = 0.10f * patch; pShelf = 0.03f; pGrass = 0.04f * patch; pKelp = 0f; pRock = 0.004f; pBoulder = 0f; pVent = 0f;
                }
                else
                {
                    pGrass = 0.06f * patch * shallow * (D < 2f ? 0.3f : 1f);
                    pKelp = (warm ? 0f : 0.03f * patch) * (shallow * Band(D, 3f, 7f) + shelf * 0.6f) * (D < 40f ? 1f : 0f);
                    pCoral = (warm ? 0.025f * patch : 0.002f) * (shallow + shelf * 0.4f) * (D < 40f ? 1f : 0f);
                    pRock = 0.006f + 0.003f * shelf;
                    pBoulder = 0.003f * (shelf + deep);
                    pVent = layer.vents.Count < MaxVents && D > 70f ? 0.00015f * (D > 150f ? 2f : 1f) : 0f;
                }
                float acc = pVent;
                if (r < acc) k = Kind.Vent;
                else if (r < (acc += pKelp)) k = alien ? Kind.GlowFrond : Kind.Kelp;
                else if (r < (acc += pCoral)) k = alien ? Kind.CrystalReef : Kind.Coral;
                else if (r < (acc += pShelf)) k = Kind.ReefShelf;
                else if (r < (acc += pGrass)) k = Kind.Grass;
                else if (r < (acc += pBoulder)) k = Kind.Boulder;
                else if (r < (acc += pRock)) k = Kind.Rock;
                else { k = Kind.Rock; any = false; }
                if (!any) continue;
                float jx = Hash01(tx, tz, seed + 7), jz = Hash01(tx, tz, seed + 13);
                float px = (tx + jx) * t, pz = (tz + jz) * t;
                float scale = 0.7f + 0.6f * Hash01(tx, tz, seed + 29);
                float yaw = Hash01(tx, tz, seed + 31) * 360f;
                Emit(inst, layer, k, d.World(px, pz), scale, yaw, Hash01(tx, tz, seed + 41), wy - d.HeightAt(px, pz), d.origin.y + wy);
            }

        // One or two wrecks, far apart, on flattish ground.
        wreckCand.Sort((a, b) => Hash01(a.x, a.y, seed + 99).CompareTo(Hash01(b.x, b.y, seed + 99)));
        int wrecks = 0; Vector2 first = new Vector2(-9999f, -9999f);
        foreach (var w in wreckCand)
        {
            if (wrecks >= 2) break;
            if (d.TileSlope(w.x, w.y) > 12f) continue;
            var m = new Vector2((w.x + 0.5f) * t, (w.y + 0.5f) * t);
            if ((m - first).sqrMagnitude < 150f * 150f) continue;
            Emit(inst, layer, Kind.Wreck, d.World(m.x, m.y), 1f, Hash01(w.x, w.y, seed + 3) * 360f, Hash01(w.x, w.y, seed + 5), d.WaterDepthAt(m.x, m.y), d.origin.y);
            if (wrecks == 0) first = m;
            wrecks++;
        }
    }

    static readonly Color[] KelpC = { new Color(0.34f, 0.30f, 0.10f), new Color(0.27f, 0.33f, 0.12f), new Color(0.40f, 0.34f, 0.14f) };
    static readonly Color[] GrassC = { new Color(0.22f, 0.40f, 0.16f), new Color(0.30f, 0.44f, 0.18f) };
    static readonly Color[] CoralC = { new Color(0.90f, 0.46f, 0.36f), new Color(0.92f, 0.72f, 0.40f), new Color(0.72f, 0.36f, 0.58f), new Color(0.95f, 0.86f, 0.74f), new Color(0.38f, 0.62f, 0.70f) };
    static readonly Color[] SeaStone = { new Color(0.36f, 0.37f, 0.33f), new Color(0.30f, 0.33f, 0.30f), new Color(0.44f, 0.42f, 0.38f) };
    static readonly Color[] FrondC = { new Color(0.20f, 0.95f, 0.85f), new Color(0.85f, 0.35f, 0.95f), new Color(0.45f, 0.95f, 0.40f) };
    static readonly Color[] CrystalC = { new Color(0.45f, 0.85f, 1.00f), new Color(0.70f, 0.45f, 1.00f), new Color(0.35f, 1.00f, 0.75f) };
    static readonly Color AlienGrass = new Color(0.36f, 0.20f, 0.44f);
    static readonly Color Rust = new Color(0.42f, 0.24f, 0.14f), RustDark = new Color(0.26f, 0.17f, 0.12f);

    static Color Pick(Color[] p, float r) => p[Mathf.Min(p.Length - 1, (int)(r * p.Length))];

    /// THE MODEL SWAP POINT for seabed props: the parts each is drawn with. `p` the ground point (world),
    /// `s` size, `r` a 0..1 random, `depth` metres of water over p, `surfaceY` the water surface (world y).
    public static void Emit(BattlefieldInstancer inst, Layer layer, Kind k, Vector3 p, float s, float yaw, float r, float depth, float surfaceY)
    {
        var rot = Quaternion.Euler(0f, yaw, 0f);
        switch (k)
        {
            case Kind.Kelp:
            case Kind.GlowFrond:
            {
                bool glow = k == Kind.GlowFrond;
                int stalks = (glow ? 2 : 3) + (int)(r * 4f);
                float tall = Mathf.Clamp(depth * 0.85f, 3f, 26f);
                for (int i = 0; i < stalks; i++)
                {
                    float a = yaw + i * 137.5f, rr = 0.3f + 1.1f * Hash01(i, (int)(r * 1000f), 11);
                    var off = Quaternion.Euler(0f, a, 0f) * new Vector3(rr, 0f, 0f);
                    float h = tall * (0.55f + 0.45f * Hash01(i, (int)(r * 1000f), 17));
                    float w = (glow ? 1.4f : 1.5f) * s;
                    var c = glow ? Pick(FrondC, r) : Pick(KelpC, Hash01(i, (int)(r * 997f), 5));
                    var mesh = VegetationLibrary.Get(glow ? VegetationLibrary.Species.GlowFrond : VegetationLibrary.Species.SeaKelp, i).near;
                    layer.AddSway(mesh, c, Matrix4x4.TRS(p + off + Vector3.down * 0.2f, Quaternion.Euler(0f, a, 0f), new Vector3(w, h, w)), glow, 1f, true);
                }
                break;
            }
            case Kind.Grass:
            {
                var c = layer.alien ? AlienGrass : Pick(GrassC, r);
                int tufts = 2 + (int)(r * 3f);
                for (int i = 0; i < tufts; i++)
                {
                    var off = Quaternion.Euler(0f, yaw + i * 137.5f, 0f) * new Vector3(0.4f + 0.5f * i, 0f, 0f);
                    float hh = 0.5f + 0.6f * Hash01(i, (int)(r * 1000f), 23);
                    var mesh = VegetationLibrary.Get(VegetationLibrary.Species.SeaGrass, i).near;
                    layer.AddSway(mesh, c, Matrix4x4.TRS(p + off + Vector3.down * 0.05f, Quaternion.Euler(0f, yaw + i * 71f, 0f), new Vector3(1.2f * s, hh * s, 1.2f * s)), false, 0.5f, true);
                }
                break;
            }
            case Kind.Coral:
            {
                // A coral garden: three to five pieces from branching staghorn, brain heads, table corals,
                // sea fans, anemones and sponges, each in its own colours.
                int n = 3 + (int)(r * 3f);
                for (int i = 0; i < n; i++)
                {
                    float q = Hash01(i, (int)(r * 1000f), 29);
                    var off = rot * (Quaternion.Euler(0f, i * 137.5f, 0f) * new Vector3(i == 0 ? 0f : 0.8f + 0.7f * i, 0f, 0f)) * s;
                    Coral(layer, p + off, q, Hash01(i, (int)(r * 1000f), 31), yaw + i * 53f, s);
                }
                break;
            }
            case Kind.CrystalReef:
            {
                var c = Pick(CrystalC, r);
                inst.Cone(p + Vector3.down * 0.3f, 1.2f * s, 4.5f * s, c, true, 10f, yaw);
                inst.Cone(p + rot * new Vector3(0.9f, -0.2f, 0.2f) * s, 0.8f * s, 2.8f * s, c, true, -22f, yaw + 70f);
                inst.Cone(p + rot * new Vector3(-0.7f, -0.2f, -0.5f) * s, 0.7f * s, 2.2f * s, Pick(CrystalC, 1f - r), true, 26f, yaw + 150f);
                break;
            }
            case Kind.ReefShelf:
                inst.Box(p + Vector3.down * 0.3f, new Vector3(5f, 0.7f, 3.6f) * s, yaw, new Color(0.62f, 0.55f, 0.48f), 6f * (r - 0.5f), 8f * (r - 0.5f));
                Coral(layer, p + Vector3.up * 0.35f * s, r, 1f - r, yaw, s);
                Coral(layer, p + rot * new Vector3(1.6f, 0.3f, 0.6f) * s, Mathf.Repeat(r * 3.3f, 1f), r, yaw + 90f, s * 0.8f);
                break;
            case Kind.Rock:
                inst.Sphere(p + Vector3.up * 0.15f * s, new Vector3(1.4f, 0.8f, 1.1f) * s, Pick(SeaStone, r), false, yaw);
                // shelf rocks carry a sponge or an anemone
                if (!layer.alien && depth > 6f && depth < 70f && r < 0.35f)
                {
                    var mesh = VegetationLibrary.Get(r < 0.17f ? VegetationLibrary.Species.Sponge : VegetationLibrary.Species.Anemone, (int)(r * 100f)).near;
                    float ss = (r < 0.17f ? 1.1f : 0.9f) * s;
                    layer.AddSway(mesh, Color.white, Matrix4x4.TRS(p + Vector3.up * 0.55f * s, rot, Vector3.one * ss), false, r < 0.17f ? 0.05f : 0.6f, true);
                }
                break;
            case Kind.Boulder:
                inst.Sphere(p + Vector3.up * 0.8f * s, new Vector3(4.6f, 3.2f, 3.8f) * s, Pick(SeaStone, r), false, yaw);
                inst.Sphere(p + rot * new Vector3(2.0f, 0.3f, 0.8f) * s, new Vector3(2.0f, 1.5f, 1.7f) * s, Pick(SeaStone, 1f - r), false, yaw);
                break;
            case Kind.Vent:
            {
                // A black-smoker chimney: stacked cones of mineral crust, a glowing mouth, a plume above.
                var crust = new Color(0.17f, 0.15f, 0.14f);
                float h = (5f + 4f * r) * s;
                inst.Cone(p + Vector3.down * 0.5f, 5f * s, h * 0.45f, crust, false, 0f, yaw);
                inst.Cone(p + Vector3.up * h * 0.3f, 2.6f * s, h * 0.55f, new Color(0.22f, 0.19f, 0.16f), false, 4f, yaw);
                inst.Cylinder(p + Vector3.up * h * 0.72f, 1.1f * s, h * 0.25f, new Color(0.30f, 0.24f, 0.18f));
                inst.Sphere(p + Vector3.up * h * 0.97f, new Vector3(0.9f, 0.4f, 0.9f) * s, new Color(1f, 0.45f, 0.12f), true);
                layer.AddVent(p + Vector3.up * h * 0.97f, depth);
                break;
            }
            case Kind.Wreck:
                if (layer.alien) CrashedStarship(inst, p, rot, yaw, r);
                else SunkShip(inst, p, rot, yaw, r);
                break;
        }
    }

    /// One coral piece by `q` (0..1 picks the kind), `r` the variant and tint.
    static void Coral(Layer layer, Vector3 p, float q, float r, float yaw, float s)
    {
        VegetationLibrary.Species sp; float scale, sway;
        if (q < 0.26f) { sp = VegetationLibrary.Species.CoralBranching; scale = 1.3f + 0.9f * r; sway = 0.04f; }
        else if (q < 0.44f) { sp = VegetationLibrary.Species.CoralBrain; scale = 1.4f + 1.4f * r; sway = 0f; }
        else if (q < 0.56f) { sp = VegetationLibrary.Species.CoralTable; scale = 1.4f + 1.2f * r; sway = 0.02f; }
        else if (q < 0.72f) { sp = VegetationLibrary.Species.SeaFan; scale = 1.2f + 0.9f * r; sway = 0.35f; }
        else if (q < 0.86f) { sp = VegetationLibrary.Species.Anemone; scale = 0.8f + 0.6f * r; sway = 0.6f; }
        else { sp = VegetationLibrary.Species.Sponge; scale = 1f + 0.8f * r; sway = 0.03f; }
        var mesh = VegetationLibrary.Get(sp, (int)(r * 97f)).near;
        var tint = Color.Lerp(Color.white, Pick(CoralC, Mathf.Repeat(r * 7.3f, 1f)), 0.3f);
        layer.AddSway(mesh, tint, Matrix4x4.TRS(p + Vector3.down * 0.08f, Quaternion.Euler(0f, yaw, 0f), Vector3.one * scale * s), false, sway, true);
    }

    static void SunkShip(BattlefieldInstancer inst, Vector3 p, Quaternion rot, float yaw, float r)
    {
        // Lying on its side a little, bow raised, half in the silt.
        var list = Quaternion.Euler(-4f, yaw, 18f + 10f * r);
        inst.Capsule(p + Vector3.up * 1.2f, list * Quaternion.Euler(90f, 0f, 0f), 7f, 38f, Rust);
        inst.BoxAt(p + list * new Vector3(0f, 3.6f, -3f), list, new Vector3(5.5f, 0.5f, 26f), RustDark);
        inst.BoxAt(p + list * new Vector3(0f, 6f, -8f), list, new Vector3(4f, 4f, 6f), Rust);
        inst.CylinderAt(p + list * new Vector3(0f, 9f, 4f), list * Quaternion.Euler(22f, 0f, 0f), 0.5f, 10f, RustDark);
        inst.CylinderAt(p + list * new Vector3(0.5f, 7f, -13f), list * Quaternion.Euler(-35f, 0f, 0f), 0.4f, 7f, RustDark);
        inst.BoxAt(p + rot * new Vector3(6f, 0.4f, 12f), rot * Quaternion.Euler(0f, 40f, 12f), new Vector3(3f, 0.8f, 5f), RustDark);
    }

    static void CrashedStarship(BattlefieldInstancer inst, Vector3 p, Quaternion rot, float yaw, float r)
    {
        var hullC = new Color(0.34f, 0.36f, 0.40f);
        var tilt = Quaternion.Euler(-9f, yaw, 12f);
        inst.BoxAt(p + Vector3.up * 2f, tilt, new Vector3(9f, 4.5f, 30f), hullC);
        inst.Cone(p + tilt * new Vector3(0f, 2f, 15f), 7f, 10f, hullC, false, 90f - 9f, yaw);
        inst.BoxAt(p + tilt * new Vector3(8f, 1.2f, -4f), tilt * Quaternion.Euler(0f, 0f, -25f), new Vector3(12f, 0.6f, 9f), hullC * 0.8f);
        inst.BoxAt(p + rot * new Vector3(-11f, 0.3f, -2f), rot * Quaternion.Euler(0f, 30f, 35f), new Vector3(9f, 0.6f, 7f), hullC * 0.7f);
        inst.BoxAt(p + tilt * new Vector3(0f, 4.4f, -6f), tilt, new Vector3(4f, 0.5f, 3f), new Color(0.3f, 0.9f, 0.8f), true);
        inst.Cylinder(p + tilt * new Vector3(0f, 0.5f, -16f), 4f, 4f, new Color(0.2f, 0.2f, 0.22f));
    }

    // ---- structures ---------------------------------------------------------------------------

    static readonly Color DomeGlass = new Color(0.50f, 0.66f, 0.72f);
    static readonly Color Hull = new Color(0.58f, 0.60f, 0.62f);
    static readonly Color HullDark = new Color(0.30f, 0.32f, 0.34f);
    static readonly Color Window = new Color(1f, 0.84f, 0.52f);
    static readonly Color Beacon = new Color(1f, 0.25f, 0.15f);
    static readonly Color CableC = new Color(0.12f, 0.12f, 0.13f);
    static readonly Color NetC = new Color(0.22f, 0.24f, 0.22f);
    static readonly Color BuoyC = new Color(1f, 0.75f, 0.2f);

    sealed class Placed { public SeaSite site; public Vector2 m; public Vector3 p; public float yaw; }

    static void Structures(BattlefieldData d, List<SeaSite> sites, BattlefieldInstancer inst, Layer layer)
    {
        var placed = new List<Placed>();
        foreach (var s in sites)
        {
            var m = d.CellPointMetres(s.cell, 0.5f, 0.5f);
            if (!d.InField(m.x, m.y)) continue;
            placed.Add(new Placed { site = s, m = m, p = d.World(m.x, m.y), yaw = BattlefieldData.CellYaw(s.cell) });
        }
        // Each group's anchor (its first anchor cell, else its first cell).
        var anchors = new Dictionary<int, Placed>();
        foreach (var pl in placed)
            if (!anchors.ContainsKey(pl.site.group) || (pl.site.anchor && !anchors[pl.site.group].site.anchor)) anchors[pl.site.group] = pl;

        foreach (var pl in placed)
        {
            var a = anchors[pl.site.group];
            bool main = a == pl;
            switch (pl.site.kind)
            {
                case SiteKind.Domes: DomeCluster(d, inst, pl, main); break;
                case SiteKind.KelpFarm: KelpFarm(d, inst, layer, pl); break;
                case SiteKind.FishPens: FishPens(d, inst, layer, pl); break;
                case SiteKind.PowerHub: PowerHub(d, inst, pl); break;
            }
            // Tube corridors join a group's domes to its anchor; cables join anything else to it.
            if (!main)
            {
                if (pl.site.kind == SiteKind.Domes && a.site.kind == SiteKind.Domes) Tube(d, inst, pl.m, a.m);
                else Cable(d, inst, pl.m, a.m);
            }
        }
        // Cables: each group's anchor to the nearest coast, and to its nearest other group (once a pair).
        var list = new List<Placed>(anchors.Values);
        var joined = new HashSet<long>();
        for (int i = 0; i < list.Count; i++)
        {
            var a = list[i];
            if (NearestLand(d, a.m, out var shore)) Cable(d, inst, a.m, shore);
            int j = NearestIndex(list, i);
            if (j < 0) continue;
            long pair = ((long)Mathf.Min(i, j) << 32) | (uint)Mathf.Max(i, j);
            if (joined.Add(pair)) Cable(d, inst, a.m, list[j].m);
        }
    }

    static int NearestIndex(List<Placed> list, int i)
    {
        int best = -1; float bd = float.MaxValue;
        for (int j = 0; j < list.Count; j++)
        {
            if (j == i) continue;
            float dd = (list[j].m - list[i].m).sqrMagnitude;
            if (dd < bd) { bd = dd; best = j; }
        }
        return best;
    }

    /// A pressure dome half sunk in the floor: glass shell, a steel footing ring, a ring of lit windows,
    /// an airlock, and a beacon on top.
    static void Dome(BattlefieldInstancer inst, Vector3 p, float D, float yaw)
    {
        float H = D * 0.75f;                               // the sphere's full height; half shows
        inst.Sphere(p, new Vector3(D, H, D), DomeGlass, false, yaw);
        inst.Cylinder(p + Vector3.down * 0.6f, D * 1.05f, 1.8f, Hull);
        float wh = H * 0.5f * 0.38f;                       // window band height above the footing
        float wr = D * 0.5f * Mathf.Sqrt(Mathf.Max(0f, 1f - (wh / (H * 0.5f)) * (wh / (H * 0.5f)))) - 0.1f;
        int n = Mathf.Clamp(Mathf.RoundToInt(D * 0.8f), 6, 16);
        for (int i = 0; i < n; i++)
        {
            float a = yaw + i * 360f / n;
            var q = Quaternion.Euler(0f, a, 0f);
            inst.BoxAt(p + Vector3.up * wh + q * new Vector3(0f, 0f, wr), q, new Vector3(D * 0.11f, 0.7f, 0.35f), Window, true);
        }
        var ay = Quaternion.Euler(0f, yaw, 0f);
        inst.Box(p + ay * new Vector3(0f, -0.3f, D * 0.5f + 1.2f), new Vector3(2.6f, 2.8f, 3.2f), yaw, Hull);
        inst.Box(p + ay * new Vector3(0f, 0.6f, D * 0.5f + 2.85f), new Vector3(1.4f, 1.6f, 0.2f), yaw, Window, 0f, 0f, true);
        inst.Sphere(p + Vector3.up * H * 0.5f, new Vector3(0.7f, 0.7f, 0.7f), Beacon, true);
    }

    static void DomeCluster(BattlefieldData d, BattlefieldInstancer inst, Placed pl, bool main)
    {
        float big = main ? 18f : 12f;
        Dome(inst, pl.p, big, pl.yaw);
        var q = Quaternion.Euler(0f, pl.yaw, 0f);
        for (int i = 0; i < 2; i++)
        {
            var off = q * new Vector3(i == 0 ? 12f : -10f, 0f, i == 0 ? -6f : 7f);
            var m = pl.m + new Vector2(off.x, off.z);
            if (!d.InField(m.x, m.y)) continue;
            Dome(inst, d.World(m.x, m.y), 7f, pl.yaw + 30f * i);
            Tube(d, inst, pl.m, m);
        }
        if (main)
        {
            // Sonar / comms mast beside the main dome.
            var mm = pl.m + new Vector2((q * new Vector3(-6f, 0f, -11f)).x, (q * new Vector3(-6f, 0f, -11f)).z);
            var mp = d.World(mm.x, mm.y);
            inst.Cylinder(mp + Vector3.down * 0.5f, 0.8f, 18f, HullDark);
            inst.Sphere(mp + Vector3.up * 12f, new Vector3(3.2f, 0.9f, 3.2f), Hull);
            inst.Sphere(mp + Vector3.up * 17.8f, new Vector3(0.8f, 0.8f, 0.8f), new Color(0.3f, 0.8f, 1f), true);
        }
    }

    /// A tube corridor from a to b (field metres), 2.2 m over the floor on pylons, in ~8 m sections.
    static void Tube(BattlefieldData d, BattlefieldInstancer inst, Vector2 a, Vector2 b)
    {
        float len = (b - a).magnitude;
        if (len < 2f) return;
        int n = Mathf.Max(1, Mathf.CeilToInt(len / 8f));
        Vector3 prev = d.World(a.x, a.y) + Vector3.up * 2.2f;
        for (int i = 1; i <= n; i++)
        {
            var m = Vector2.Lerp(a, b, i / (float)n);
            Vector3 cur = d.World(m.x, m.y) + Vector3.up * 2.2f;
            var dir = cur - prev;
            if (dir.sqrMagnitude > 1e-4f)
            {
                var rot = Quaternion.FromToRotation(Vector3.up, dir.normalized);
                inst.CylinderAt((prev + cur) * 0.5f, rot, 2.4f, dir.magnitude + 0.4f, Hull);
                inst.Sphere(cur, new Vector3(2.8f, 2.8f, 2.8f), HullDark);
                if ((i & 1) == 0) inst.Sphere(cur + Vector3.up * 1.4f, new Vector3(0.35f, 0.35f, 0.35f), Window, true);
                inst.Box(d.World(m.x, m.y) + Vector3.down * 0.4f, new Vector3(0.6f, 1.8f, 0.6f), 0f, HullDark);
            }
            prev = cur;
        }
    }

    /// A power / data cable lying on the floor from a to b, with a lit junction box every ~60 m.
    static void Cable(BattlefieldData d, BattlefieldInstancer inst, Vector2 a, Vector2 b)
    {
        float len = (b - a).magnitude;
        if (len < 2f) return;
        int n = Mathf.Max(1, Mathf.CeilToInt(len / 4f));
        Vector3 prev = d.World(a.x, a.y) + Vector3.up * 0.2f;
        float since = 0f;
        for (int i = 1; i <= n; i++)
        {
            var m = Vector2.Lerp(a, b, i / (float)n);
            // A gentle meander so it doesn't look ruled.
            var side = new Vector2(-(b - a).y, (b - a).x).normalized * Mathf.Sin(i * 0.35f) * 1.2f;
            var mm = m + (i < n ? side : Vector2.zero);
            Vector3 cur = d.World(Mathf.Clamp(mm.x, 0f, d.sizeMetres), Mathf.Clamp(mm.y, 0f, d.sizeMetres)) + Vector3.up * 0.2f;
            var dir = cur - prev;
            if (dir.sqrMagnitude > 1e-4f)
                inst.BoxAt((prev + cur) * 0.5f, Quaternion.LookRotation(dir.normalized, Vector3.up), new Vector3(0.45f, 0.4f, dir.magnitude + 0.1f), CableC);
            since += dir.magnitude;
            if (since > 60f && i < n)
            {
                since = 0f;
                inst.Box(cur + Vector3.down * 0.3f, new Vector3(1.4f, 1f, 1.4f), Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg, HullDark);
                inst.Sphere(cur + Vector3.up * 0.8f, new Vector3(0.3f, 0.3f, 0.3f), new Color(0.3f, 1f, 0.5f), true);
            }
            prev = cur;
        }
    }

    static bool NearestLand(BattlefieldData d, Vector2 m, out Vector2 shore)
    {
        float t = BattlefieldScale.TileMetres;
        int cx = Mathf.Clamp((int)(m.x / t), 0, d.tilesX - 1), cz = Mathf.Clamp((int)(m.y / t), 0, d.tilesX - 1);
        int maxR = Mathf.Min(d.tilesX, 220);
        for (int r = 1; r < maxR; r++)
        {
            float best = float.MaxValue; shore = default; bool found = false;
            for (int dz = -r; dz <= r; dz++)
                for (int dx = -r; dx <= r; dx++)
                {
                    if (Mathf.Abs(dx) != r && Mathf.Abs(dz) != r) continue;   // ring only
                    int x = cx + dx, z = cz + dz;
                    if (x < 0 || z < 0 || x >= d.tilesX || z >= d.tilesX) continue;
                    if (d.Has(z * d.tilesX + x, BattlefieldData.TileFlag.Water)) continue;
                    float dd = dx * dx + dz * dz;
                    if (dd < best) { best = dd; shore = new Vector2((x + 0.5f) * t, (z + 0.5f) * t); found = true; }
                }
            if (found) return true;
        }
        shore = default;
        return false;
    }

    /// A kelp farm: rows of posts with a line along the top and kelp grown along each row, buoys lit.
    static void KelpFarm(BattlefieldData d, BattlefieldInstancer inst, Layer layer, Placed pl)
    {
        var q = Quaternion.Euler(0f, pl.yaw, 0f);
        float half = BattlefieldScale.CellMetres * 0.4f;
        float depth = d.WaterDepthAt(pl.m.x, pl.m.y);
        float postH = Mathf.Clamp(depth * 0.5f, 3f, 9f);
        for (int row = -2; row <= 2; row++)
        {
            Vector3 lineA = Vector3.zero, lineB = Vector3.zero;
            for (int end = 0; end < 2; end++)
            {
                var o = q * new Vector3(row * 5f, 0f, end == 0 ? -half : half);
                var m = pl.m + new Vector2(o.x, o.z);
                var g = d.World(m.x, m.y);
                inst.Cylinder(g + Vector3.down * 0.5f, 0.35f, postH + 0.5f, HullDark);
                inst.Sphere(g + Vector3.up * (postH + 0.3f), new Vector3(0.6f, 0.6f, 0.6f), BuoyC, true);
                if (end == 0) lineA = g + Vector3.up * postH; else lineB = g + Vector3.up * postH;
            }
            var dir = lineB - lineA;
            inst.BoxAt((lineA + lineB) * 0.5f, Quaternion.LookRotation(dir.normalized, Vector3.up), new Vector3(0.12f, 0.12f, dir.magnitude), NetC);
            int n = Mathf.FloorToInt(half * 2f / 1.6f);
            for (int i = 1; i < n; i++)
            {
                var o = q * new Vector3(row * 5f + 0.4f * Mathf.Sin(i * 1.7f), 0f, -half + i * 1.6f);
                var m = pl.m + new Vector2(o.x, o.z);
                var g = d.World(m.x, m.y);
                float h = Mathf.Clamp(postH * (0.8f + 0.3f * Mathf.Sin(i * 2.3f + row)), 2f, depth - 0.8f);
                var c = layer.alien ? FrondC[(i + row + 9) % FrondC.Length] : new Color(0.30f, 0.38f, 0.12f);
                layer.AddSway(Layer.Plant.Kelp, c, Matrix4x4.TRS(g, Quaternion.Euler(0f, pl.yaw + i * 47f, 0f), new Vector3(1.2f, h, 1.2f)), layer.alien);
            }
        }
    }

    /// Fish pens: four net cages (posts, two hoops, netting staves), a feed buoy each. Fish schools gather.
    static void FishPens(BattlefieldData d, BattlefieldInstancer inst, Layer layer, Placed pl)
    {
        var q = Quaternion.Euler(0f, pl.yaw, 0f);
        float depth = d.WaterDepthAt(pl.m.x, pl.m.y);
        float h = Mathf.Clamp(depth * 0.6f, 4f, 10f);
        for (int k = 0; k < 4; k++)
        {
            var o = q * new Vector3((k & 1) == 0 ? -7f : 7f, 0f, (k & 2) == 0 ? -7f : 7f);
            var m = pl.m + new Vector2(o.x, o.z);
            var c = d.World(m.x, m.y);
            const int Seg = 14; const float R = 5.2f;
            for (int i = 0; i < Seg; i++)
            {
                float a0 = i * Mathf.PI * 2f / Seg, a1 = (i + 1) * Mathf.PI * 2f / Seg;
                var p0 = new Vector3(Mathf.Cos(a0) * R, 0f, Mathf.Sin(a0) * R);
                var p1 = new Vector3(Mathf.Cos(a1) * R, 0f, Mathf.Sin(a1) * R);
                var dir = (p1 - p0);
                var rot = Quaternion.LookRotation(dir.normalized, Vector3.up);
                foreach (float y in new[] { 1.0f, h })
                    inst.BoxAt(c + (p0 + p1) * 0.5f + Vector3.up * y, rot, new Vector3(0.18f, 0.18f, dir.magnitude + 0.05f), NetC);
                if ((i & 1) == 0) inst.Box(c + p0 + Vector3.down * 0.3f, new Vector3(0.2f, h + 0.3f, 0.2f), 0f, HullDark);
                else inst.BoxAt(c + p0 + Vector3.up * (h * 0.5f + 0.5f), Quaternion.Euler(0f, -a0 * Mathf.Rad2Deg, 0f), new Vector3(0.05f, h - 1f, 1.9f), NetC);
            }
            inst.Sphere(c + Vector3.up * (h + 0.4f), new Vector3(0.9f, 0.9f, 0.9f), BuoyC, true);
            layer.pens.Add(c + Vector3.up * (h * 0.55f));
        }
    }

    /// A power hub: a squat module with lit panels, a transformer stack and a cable head.
    static void PowerHub(BattlefieldData d, BattlefieldInstancer inst, Placed pl)
    {
        var q = Quaternion.Euler(0f, pl.yaw, 0f);
        inst.Box(pl.p + Vector3.down * 0.6f, new Vector3(9f, 4.6f, 7f), pl.yaw, Hull);
        inst.Box(pl.p + q * new Vector3(0f, 1.6f, 3.56f), new Vector3(6f, 0.8f, 0.15f), pl.yaw, new Color(0.3f, 0.9f, 1f), 0f, 0f, true);
        for (int i = -1; i <= 1; i++)
            inst.Cylinder(pl.p + q * new Vector3(i * 2.6f, 4f, -1f), 1.6f, 2.2f, HullDark);
        inst.Sphere(pl.p + Vector3.up * 6.6f, new Vector3(0.6f, 0.6f, 0.6f), Beacon, true);
    }

    // ============================================================================================
    // THE LAYER: sway-animated plants and vent plumes, drawn each frame
    // ============================================================================================

    static Mesh kelpMesh, grassMesh, fishMesh;

    /// Kelp: a giant-kelp stipe from VegetationLibrary (vertex-coloured), 1 m tall, scaled per instance.
    public static Mesh KelpMesh() => VegetationLibrary.Get(VegetationLibrary.Species.SeaKelp, 0).near;

    /// The old crossed-ribbon kelp (kept for reference / fallback).
    public static Mesh RibbonKelpMesh()
    {
        if (kelpMesh != null) return kelpMesh;
        var v = new List<Vector3>(); var n = new List<Vector3>(); var uv = new List<Vector2>(); var tri = new List<int>();
        const int Segs = 10;
        for (int side = 0; side < 2; side++)
        {
            int b = v.Count;
            for (int i = 0; i <= Segs; i++)
            {
                float y = i / (float)Segs;
                float w = 0.5f * (0.35f + 0.65f * Mathf.Sin(Mathf.Min(1f, y * 1.3f + 0.12f) * Mathf.PI * 0.9f));
                float wob = Mathf.Sin(y * 7f + side) * 0.06f;
                Vector3 across = side == 0 ? new Vector3(w, 0f, 0f) : new Vector3(0f, 0f, w);
                Vector3 c = side == 0 ? new Vector3(0f, y, wob) : new Vector3(wob, y, 0f);
                Vector3 nn = side == 0 ? Vector3.forward : Vector3.right;
                v.Add(c - across); v.Add(c + across);
                n.Add(nn); n.Add(nn);
                uv.Add(new Vector2(0f, y)); uv.Add(new Vector2(1f, y));
            }
            for (int i = 0; i < Segs; i++)
            {
                int a = b + i * 2;
                tri.Add(a); tri.Add(a + 2); tri.Add(a + 1);
                tri.Add(a + 1); tri.Add(a + 2); tri.Add(a + 3);
            }
        }
        kelpMesh = new Mesh { name = "SeabedKelp" };
        kelpMesh.SetVertices(v); kelpMesh.SetNormals(n); kelpMesh.SetUVs(0, uv); kelpMesh.SetTriangles(tri, 0);
        kelpMesh.bounds = new Bounds(new Vector3(0f, 0.5f, 0f), new Vector3(2f, 1.2f, 2f));
        return kelpMesh;
    }

    /// Sea grass: a tuft from VegetationLibrary (vertex-coloured), 1 m tall, scaled per instance.
    public static Mesh GrassMesh() => VegetationLibrary.Get(VegetationLibrary.Species.SeaGrass, 0).near;

    /// The old seven-blade tuft (kept for reference / fallback).
    public static Mesh BladeGrassMesh()
    {
        if (grassMesh != null) return grassMesh;
        var v = new List<Vector3>(); var n = new List<Vector3>(); var uv = new List<Vector2>(); var tri = new List<int>();
        for (int k = 0; k < 7; k++)
        {
            float a = k * 2.4f, lean = 0.15f + 0.1f * (k % 3);
            var dir = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
            var side = new Vector3(-dir.z, 0f, dir.x) * 0.05f;
            var root = dir * 0.12f * (k % 2);
            int b = v.Count;
            for (int i = 0; i <= 3; i++)
            {
                float y = i / 3f, w = 1f - y * 0.85f;
                var c = root + Vector3.up * y * (0.8f + 0.2f * (k % 2)) + dir * lean * y * y;
                v.Add(c - side * w); v.Add(c + side * w);
                n.Add(dir); n.Add(dir);
                uv.Add(new Vector2(0f, y)); uv.Add(new Vector2(1f, y));
            }
            for (int i = 0; i < 3; i++)
            {
                int q = b + i * 2;
                tri.Add(q); tri.Add(q + 2); tri.Add(q + 1);
                tri.Add(q + 1); tri.Add(q + 2); tri.Add(q + 3);
            }
        }
        grassMesh = new Mesh { name = "SeabedGrass" };
        grassMesh.SetVertices(v); grassMesh.SetNormals(n); grassMesh.SetUVs(0, uv); grassMesh.SetTriangles(tri, 0);
        grassMesh.bounds = new Bounds(new Vector3(0f, 0.5f, 0f), new Vector3(1.4f, 1.2f, 1.4f));
        return grassMesh;
    }

    /// A fish: a flattened diamond body along +Z (nose at +0.5) with a forked tail at -0.5, 1 m long.
    public static Mesh FishMesh()
    {
        if (fishMesh != null) return fishMesh;
        var v = new List<Vector3>
        {
            new Vector3(0f, 0f, 0.5f),                                   // 0 nose
            new Vector3(0f, 0.16f, 0.05f), new Vector3(0f, -0.13f, 0.05f), // 1 back, 2 belly
            new Vector3(0.09f, 0f, 0.08f), new Vector3(-0.09f, 0f, 0.08f), // 3 right, 4 left
            new Vector3(0f, 0f, -0.32f),                                 // 5 tail root
            new Vector3(0f, 0.16f, -0.52f), new Vector3(0f, -0.16f, -0.52f), // 6, 7 tail tips
        };
        var tri = new List<int>
        {
            0, 1, 3,  0, 3, 2,  0, 4, 1,  0, 2, 4,      // head
            1, 5, 3,  3, 5, 2,  4, 5, 1,  2, 5, 4,      // body
            5, 6, 7,  5, 7, 6,                          // tail (both faces)
        };
        // Flat-shaded: split vertices per triangle.
        var fv = new List<Vector3>(); var ft = new List<int>(); var fu = new List<Vector2>();
        for (int i = 0; i < tri.Count; i++) { fv.Add(v[tri[i]]); ft.Add(i); fu.Add(new Vector2(0f, v[tri[i]].z + 0.5f)); }
        fishMesh = new Mesh { name = "SeaFish" };
        fishMesh.SetVertices(fv); fishMesh.SetUVs(0, fu); fishMesh.SetTriangles(ft, 0);
        fishMesh.RecalculateNormals();
        fishMesh.bounds = new Bounds(Vector3.zero, new Vector3(1f, 1f, 1.4f));
        return fishMesh;
    }

    static Shader sealifeShader, fxShader;
    public static Shader SealifeShader => sealifeShader != null ? sealifeShader : (sealifeShader = Resources.Load<Shader>("Shaders/BattlefieldSealife"));
    public static Shader FxShader => fxShader != null ? fxShader : (fxShader = Resources.Load<Shader>("Shaders/BattlefieldUnderwaterFx"));

    /// A material for swaying plants, fish or creatures (Battlefield/Sealife; URP Lit if it is missing).
    public static Material SealifeMaterial(Color c, float sway, float wiggle, float wiggleSpeed, float emission, Vector2 current, bool vertexColour = false)
    {
        var sh = SealifeShader;
        var m = new Material(sh != null ? sh : Shader.Find("Universal Render Pipeline/Lit")) { enableInstancing = true, name = "Sealife" };
        m.SetColor("_BaseColor", c);
        m.SetFloat("_Sway", sway);
        m.SetFloat("_Wiggle", wiggle);
        m.SetFloat("_WiggleSpeed", wiggleSpeed);
        m.SetFloat("_Emission", emission);
        m.SetVector("_Current", new Vector4(current.x, current.y, 0f, 0f));
        m.SetFloat("_VertexColor", vertexColour ? 1f : 0f);
        return m;
    }

    /// FX material (Battlefield/UnderwaterFx): mode 0 light shaft, 1 soft speck, 2 bubble, 3 plume.
    public static Material FxMaterial(int mode, Color c)
    {
        var sh = FxShader;
        if (sh == null) return null;
        var m = new Material(sh) { name = "UnderwaterFx" + mode };
        m.SetFloat("_Mode", mode);
        m.SetColor("_Color", c);
        return m;
    }

    public sealed class Layer
    {
        public enum Plant { Kelp, Grass }

        public Color sea;
        public bool alien;
        public float clarity = 1f;
        public Vector2 current = new Vector2(1f, 0f);
        /// Hydrothermal vent mouths (world) and the water over them, for plumes and bubbles.
        public readonly List<Vector3> vents = new List<Vector3>();
        public readonly List<float> ventDepth = new List<float>();
        /// Fish-pen centres (world): BattlefieldUnderwater keeps a school at each.
        public readonly List<Vector3> pens = new List<Vector3>();
        public int SwayCount { get; private set; }

        readonly Dictionary<long, List<Matrix4x4>> lists = new Dictionary<long, List<Matrix4x4>>();
        readonly Dictionary<long, Matrix4x4[]> frozen = new Dictionary<long, Matrix4x4[]>();
        readonly Dictionary<long, Material> mats = new Dictionary<long, Material>();
        readonly Dictionary<long, Mesh> meshOf = new Dictionary<long, Mesh>();
        Mesh plumeMesh;
        Material plumeMat;

        static int ColourKey(Color c) => (Mathf.RoundToInt(Mathf.Clamp01(c.r) * 31) << 10) | (Mathf.RoundToInt(Mathf.Clamp01(c.g) * 31) << 5) | Mathf.RoundToInt(Mathf.Clamp01(c.b) * 31);

        public void AddSway(Plant p, Color c, Matrix4x4 m, bool glow)
            => AddSway(p == Plant.Kelp ? KelpMesh() : GrassMesh(), c, m, glow, p == Plant.Kelp ? 1f : 0.5f, true);

        /// Any swaying (or, sway 0, still) sea-life mesh; `vertexColour` multiplies the mesh's own colours.
        public void AddSway(Mesh mesh, Color c, Matrix4x4 m, bool glow, float sway, bool vertexColour)
        {
            if (mesh == null) return;
            int sw = Mathf.Clamp(Mathf.RoundToInt(sway * 20f), 0, 63);
            long key = ((long)mesh.GetInstanceID() << 24) ^ (((long)sw << 17) | ((glow ? 1L : 0L) << 16) | (uint)ColourKey(c)) ^ (vertexColour ? 1L << 62 : 0L);
            if (!lists.TryGetValue(key, out var l))
            {
                lists[key] = l = new List<Matrix4x4>(256);
                mats[key] = SealifeMaterial(c, sway, 0f, 0f, glow ? 2.2f : 0f, current, vertexColour);
                meshOf[key] = mesh;
            }
            l.Add(m);
            SwayCount++;
        }

        public void AddVent(Vector3 mouth, float depth) { vents.Add(mouth); ventDepth.Add(depth); }

        public void Seal()
        {
            frozen.Clear();
            foreach (var kv in lists) frozen[kv.Key] = kv.Value.ToArray();
            if (vents.Count > 0)
            {
                // Plumes: two crossed quads per vent, 3.5 m wide, rising 16 m (uv.y 0 at the mouth).
                var v = new List<Vector3>(); var uv = new List<Vector2>(); var tri = new List<int>(); var n = new List<Vector3>(); var col = new List<Color>();
                foreach (var p in vents)
                    for (int side = 0; side < 2; side++)
                    {
                        var across = side == 0 ? new Vector3(1.75f, 0f, 0f) : new Vector3(0f, 0f, 1.75f);
                        var nn = side == 0 ? Vector3.forward : Vector3.right;
                        int b = v.Count;
                        v.Add(p - across * 0.4f); v.Add(p + across * 0.4f); v.Add(p - across + Vector3.up * 16f); v.Add(p + across + Vector3.up * 16f);
                        uv.Add(new Vector2(0f, 0f)); uv.Add(new Vector2(1f, 0f)); uv.Add(new Vector2(0f, 1f)); uv.Add(new Vector2(1f, 1f));
                        n.Add(nn); n.Add(nn); n.Add(nn); n.Add(nn);
                        for (int k = 0; k < 4; k++) col.Add(Color.white);
                        tri.Add(b); tri.Add(b + 2); tri.Add(b + 1); tri.Add(b + 1); tri.Add(b + 2); tri.Add(b + 3);
                    }
                plumeMesh = new Mesh { name = "VentPlumes", indexFormat = v.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
                plumeMesh.SetVertices(v); plumeMesh.SetUVs(0, uv); plumeMesh.SetNormals(n); plumeMesh.SetColors(col); plumeMesh.SetTriangles(tri, 0);
                plumeMesh.RecalculateBounds();
                plumeMat = FxMaterial(3, new Color(0.55f, 0.45f, 0.35f, 0.5f));
            }
        }

        public void Draw(Bounds bounds)
        {
            foreach (var kv in frozen)
            {
                var arr = kv.Value;
                if (!meshOf.TryGetValue(kv.Key, out var mesh) || mesh == null) continue;
                var rp = new RenderParams(mats[kv.Key]) { worldBounds = bounds, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = true };
                for (int start = 0; start < arr.Length; start += 1023)
                    Graphics.RenderMeshInstanced(rp, mesh, 0, arr, Mathf.Min(1023, arr.Length - start), start);
            }
            if (plumeMesh != null && plumeMat != null)
                Graphics.RenderMesh(new RenderParams(plumeMat) { worldBounds = bounds, shadowCastingMode = ShadowCastingMode.Off }, plumeMesh, 0, Matrix4x4.identity);
        }

        public void Dispose()
        {
            foreach (var m in mats.Values) if (m != null) Object.Destroy(m);
            mats.Clear(); lists.Clear(); frozen.Clear(); meshOf.Clear();
            if (plumeMesh != null) Object.Destroy(plumeMesh);
            if (plumeMat != null) Object.Destroy(plumeMat);
        }
    }
}
