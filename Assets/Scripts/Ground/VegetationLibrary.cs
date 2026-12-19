using System.Collections.Generic;
using UnityEngine;

/// THE VEGETATION AND ROCK LIBRARY (2026-12-18, docs/ground-warfare-design.md §3.3, stage G3 look pass).
///
/// Jacob: "really work on trees and stuff too, and grass and different terrains. Work on under water
/// plants…", then "Different kinds of rocks and plants and trees and grass and terrain." Every tree,
/// plant, grass clump, rock and seabed creature on a battlefield is generated here from code (MeshKit),
/// once per (species, variant, LOD), and cached for the session: no model or texture assets.
///
/// SPECIES (several variants each; per-instance scale, yaw, lean and colour jitter come from the drawer):
///   Trees      broadleaf (oak, round maple, columnar poplar, spreading beech), birch (white trunks),
///              pine (umbrella crown; windswept), spruce (narrow drooping tiers), fir (broad blue tiers),
///              palm (coconut, date, fan), jungle giant (buttress roots, flat canopy, lianas), acacia
///              (flat-topped umbrella), weeping willow, bamboo clump, blossom trees (pink cherry, white
///              pear, purple jacaranda), dead trees and snags, burnt trees and stumps.
///   Shrubs     round bush, berry bush, spiky shrub, tundra dwarf birch and creeping willow, dry scrub and
///              sagebrush, heather, gorse, tumbleweed.
///   Desert     saguaro (two forms), barrel cactus, prickly pear, agave, aloe.
///   Floor      ferns (lady fern, bracken), tree fern, elephant-ear plant, wildflowers (yellow, white,
///              purple, red, blue), mushrooms (fly agaric, boletes, pale clusters), moss cushions and
///              lichen mats, reeds, cattails, lily pads.
///   Grass      lawn, meadow (seed heads), savanna (tall, golden), tussock/bunchgrass, marsh sedge, alpine
///              tuft, alien (twisted, glowing tips).
///   Alien      giant glowing fungus trees, tube plants with glowing rims, crystal spires, bulb trees;
///              broadleaf and conifer shapes also come in the alien palettes (violet, crimson, teal, gold).
///   Rocks      granite (lichen), mossy rocks, sandstone (red/ochre strata), mesas, hoodoos, basalt
///              columns, limestone (pale, pitted), slate and shale plates, scree and pebbles, river
///              stones, obsidian shards (glossy), lava rock (and glowing), ice boulders, seracs, crystal
///              clusters, dark regolith boulders, alien arches and spires, metallic nodules.
///   Sea        giant kelp (stipe, blades, floats), sea-grass tufts, branching staghorn coral, brain coral,
///              table coral, sea fans, anemones, sponges (barrels, vase), alien glowing fronds.
/// See BattlefieldVegetation for how they are placed and drawn, Battlefield/Foliage for how they move.
public static class VegetationLibrary
{
    public enum Species
    {
        // trees
        Broadleaf, Birch, Pine, Spruce, Fir, Palm, JungleGiant, Acacia, Willow, Bamboo, Blossom, DeadTree, BurntTree,
        // shrubs and plants
        Bush, TundraShrub, DryScrub, Heather, Gorse, Tumbleweed, Saguaro, BarrelCactus, PricklyPear, Agave,
        Fern, TreeFern, BigLeafPlant, Wildflowers, Mushrooms, Moss, Reeds, Cattails, LilyPads,
        // alien
        FungusTree, TubePlant, CrystalSpire, BulbTree,
        // grass
        GrassLawn, GrassMeadow, GrassSavanna, GrassTussock, GrassSedge, GrassAlpine, GrassAlien,
        // rocks
        Granite, MossyRock, Sandstone, Mesa, Hoodoo, Basalt, Limestone, Slate, Scree, RiverStones, Obsidian, LavaRock,
        IceBoulder, Serac, CrystalCluster, DarkBoulder, AlienArch, AlienSpire, MetalNodules,
        // sea (Battlefield/Sealife: unit height for the swaying ones)
        SeaKelp, SeaGrass, CoralBranching, CoralBrain, CoralTable, SeaFan, Anemone, Sponge, GlowFrond,
    }

    /// How a species is drawn: material, shadows, culling distance, far LOD.
    public enum Cat { Tree, Plant, Grass, Rock, BigRock, Sea }

    public sealed class Entry
    {
        public Species species; public int variant;
        public Mesh near, far;
        public Cat cat;
        public float height;
        public int tris;
    }

    public static Cat CategoryOf(Species s)
    {
        if (s >= Species.SeaKelp) return Cat.Sea;
        if (s >= Species.Granite) return s == Species.Mesa || s == Species.Hoodoo || s == Species.AlienArch || s == Species.AlienSpire || s == Species.Serac ? Cat.BigRock : Cat.Rock;
        if (s >= Species.GrassLawn) return Cat.Grass;
        if (s >= Species.FungusTree) return s == Species.TubePlant ? Cat.Plant : Cat.Tree;
        if (s >= Species.Bush) return s == Species.Saguaro ? Cat.Tree : Cat.Plant;
        return Cat.Tree;
    }

    public static int Variants(Species s)
    {
        switch (s)
        {
            case Species.Broadleaf: return 4;
            case Species.Palm: case Species.Blossom: case Species.Bush: case Species.Granite: case Species.Mushrooms: return 3;
            case Species.Wildflowers: return 5;
            case Species.Willow: case Species.BarrelCactus: case Species.PricklyPear: case Species.Tumbleweed: case Species.Heather:
            case Species.Gorse: case Species.TreeFern: case Species.BigLeafPlant: case Species.Reeds: case Species.Cattails:
            case Species.LilyPads: case Species.BulbTree: case Species.Mesa: case Species.RiverStones: case Species.Serac:
            case Species.AlienArch: case Species.AlienSpire: case Species.MetalNodules: case Species.CoralTable:
                return 1;
            case Species.Sponge: return 3;
            default: return 2;
        }
    }

    static readonly Dictionary<int, Entry> cache = new Dictionary<int, Entry>();
    public static int BuiltCount => cache.Count;
    public static double BuildMs { get; private set; }

    public static Entry Get(Species s, int variant)
    {
        variant = Mathf.Abs(variant) % Variants(s);
        int key = (int)s * 16 + variant;
        if (cache.TryGetValue(key, out var e) && e.near != null) return e;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        e = new Entry { species = s, variant = variant, cat = CategoryOf(s) };
        int seed = 7919 * ((int)s + 1) + 104729 * (variant + 1);
        var kit = new MeshKit(seed);
        Build(kit, s, variant);
        e.height = 0f; foreach (var p in kit.v) e.height = Mathf.Max(e.height, p.y);
        bool rigid = e.cat == Cat.Rock || e.cat == Cat.BigRock || s == Species.LilyPads || s == Species.Mushrooms || s == Species.CrystalSpire
                  || s == Species.Moss || s == Species.Tumbleweed;
        e.tris = kit.t.Count / 3;
        e.near = kit.ToMesh($"Veg_{s}_{variant}", rigid, e.cat == Cat.Grass ? 1.3f : 1.6f);
        if (e.cat == Cat.Tree || e.cat == Cat.BigRock || e.cat == Cat.Rock)
        {
            var far = new MeshKit(seed, true);
            Build(far, s, variant);
            e.far = far.ToMesh($"Veg_{s}_{variant}_far", rigid, 1.6f);
        }
        else e.far = e.near;
        cache[key] = e;
        BuildMs += sw.Elapsed.TotalMilliseconds;
        return e;
    }

    // ============================================================================================
    // colours
    // ============================================================================================

    static Color G(float g) => new Color(g, g, g, 1f);
    /// Leaf grey with a baked hue bias (the palette multiplies it): >0.5 channels push that way.
    static Color LG(float r, float g, float b) => new Color(r, g, b, 1f);
    static readonly Color Bark = new Color(0.30f, 0.23f, 0.17f);
    static Color Jit(Color c, float r, float amt = 0.12f) { float k = 1f + (r - 0.5f) * 2f * amt; return new Color(c.r * k, c.g * k, c.b * k, 1f); }

    static void Build(MeshKit k, Species s, int v)
    {
        switch (s)
        {
            case Species.Broadleaf: Broadleaf(k, v); break;
            case Species.Birch: Birch(k, v); break;
            case Species.Pine: Pine(k, v); break;
            case Species.Spruce: Spruce(k, v, false); break;
            case Species.Fir: Spruce(k, v, true); break;
            case Species.Palm: Palm(k, v); break;
            case Species.JungleGiant: JungleGiant(k, v); break;
            case Species.Acacia: Acacia(k, v); break;
            case Species.Willow: Willow(k); break;
            case Species.Bamboo: Bamboo(k, v); break;
            case Species.Blossom: Blossom(k, v); break;
            case Species.DeadTree: DeadTree(k, v, false); break;
            case Species.BurntTree: DeadTree(k, v, true); break;
            case Species.Bush: Bush(k, v); break;
            case Species.TundraShrub: TundraShrub(k, v); break;
            case Species.DryScrub: DryScrub(k, v); break;
            case Species.Heather: Heather(k); break;
            case Species.Gorse: Gorse(k); break;
            case Species.Tumbleweed: Tumbleweed(k); break;
            case Species.Saguaro: Saguaro(k, v); break;
            case Species.BarrelCactus: BarrelCactus(k); break;
            case Species.PricklyPear: PricklyPear(k); break;
            case Species.Agave: Agave(k, v); break;
            case Species.Fern: Fern(k, v); break;
            case Species.TreeFern: TreeFern(k); break;
            case Species.BigLeafPlant: BigLeaf(k); break;
            case Species.Wildflowers: Wildflowers(k, v); break;
            case Species.Mushrooms: Mushrooms(k, v); break;
            case Species.Moss: Moss(k, v); break;
            case Species.Reeds: Reeds(k); break;
            case Species.Cattails: Cattails(k); break;
            case Species.LilyPads: LilyPads(k); break;
            case Species.FungusTree: FungusTree(k, v); break;
            case Species.TubePlant: TubePlant(k, v); break;
            case Species.CrystalSpire: CrystalSpire(k, v, false); break;
            case Species.BulbTree: BulbTree(k); break;
            case Species.GrassLawn: case Species.GrassMeadow: case Species.GrassSavanna: case Species.GrassTussock:
            case Species.GrassSedge: case Species.GrassAlpine: case Species.GrassAlien:
                Grass(k, s, v); break;
            case Species.Granite: Granite(k, v, false); break;
            case Species.MossyRock: Granite(k, v, true); break;
            case Species.Sandstone: Sandstone(k, v); break;
            case Species.Mesa: Mesa(k); break;
            case Species.Hoodoo: Hoodoo(k, v); break;
            case Species.Basalt: Basalt(k, v); break;
            case Species.Limestone: Limestone(k, v); break;
            case Species.Slate: Slate(k, v); break;
            case Species.Scree: Scree(k, v); break;
            case Species.RiverStones: RiverStones(k); break;
            case Species.Obsidian: Obsidian(k, v); break;
            case Species.LavaRock: LavaRock(k, v); break;
            case Species.IceBoulder: IceBoulder(k, v); break;
            case Species.Serac: Serac(k); break;
            case Species.CrystalCluster: CrystalSpire(k, v, true); break;
            case Species.DarkBoulder: DarkBoulder(k, v); break;
            case Species.AlienArch: AlienArch(k); break;
            case Species.AlienSpire: AlienSpire(k); break;
            case Species.MetalNodules: MetalNodules(k); break;
            case Species.SeaKelp: SeaKelp(k, v); break;
            case Species.SeaGrass: SeaGrass(k, v); break;
            case Species.CoralBranching: CoralBranching(k, v); break;
            case Species.CoralBrain: CoralBrain(k, v); break;
            case Species.CoralTable: CoralTable(k); break;
            case Species.SeaFan: SeaFan(k, v); break;
            case Species.Anemone: Anemone(k, v); break;
            case Species.Sponge: Sponge(k, v); break;
            case Species.GlowFrond: GlowFrond(k, v); break;
        }
    }

    // ============================================================================================
    // shared tree parts
    // ============================================================================================

    static Vector3 Dir(float yawDeg, float up, float outR = 1f)
    {
        float a = yawDeg * Mathf.Deg2Rad;
        return new Vector3(Mathf.Cos(a) * outR, up, Mathf.Sin(a) * outR).normalized;
    }

    static float[] Taper(int n, float r0, float r1, float flare = 0f)
    {
        var r = new float[n];
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)(n - 1);
            r[i] = Mathf.Lerp(r0, r1, t) * (1f + flare * Mathf.Max(0f, 1f - t * 4f));
        }
        return r;
    }

    /// A trunk from the ground; returns its points. `lean` horizontal offset at the top.
    static List<Vector3> Trunk(MeshKit k, float h, float r0, float r1, Vector3 lean, Color bark, int sides = 7, float flare = 0.5f,
                               System.Func<float, float, Color> colourAt = null, float ribs = 0f)
    {
        var pts = MeshKit.Curve(Vector3.down * 0.4f, (Vector3.up + lean * 0.6f).normalized, h + 0.4f, (Vector3.up + lean * 0.15f).normalized, 0.35f, 5);
        k.Tube(pts, Taper(pts.Count, r0, r1, flare), sides, bark, 0f, 0f, colourAt ?? ((t, s) => Jit(bark, MeshKit.Noise(new Vector3(t * 6f, s * 5f, 3f)), 0.15f)), true, 0f, 0f, ribs);
        return pts;
    }

    /// A branch from `from` going `dir`, curving up; returns the tip.
    static Vector3 Branch(MeshKit k, Vector3 from, Vector3 dir, float len, float r, Color bark, float upPull = 0.4f, int sides = 5)
    {
        var pts = MeshKit.Curve(from, dir, len, Vector3.up, upPull, 3);
        k.Tube(pts, Taper(pts.Count, r, r * 0.35f), sides, bark);
        return pts[pts.Count - 1];
    }

    static void Lobe(MeshKit k, Vector3 c, Vector3 r, Color leaf, float rough = 0.35f, int subdiv = 1)
        => k.Blob(c, r, subdiv, rough, k.rng.Next(1000), leaf, 1f);

    // ============================================================================================
    // trees
    // ============================================================================================

    static void Broadleaf(MeshKit k, int v)
    {
        // 0 oak (broad, gnarled), 1 round maple, 2 columnar poplar, 3 spreading beech/elm
        float H = v == 2 ? 14f : v == 3 ? 10f : 9f + k.R(0f, 2f);
        float trunkH = H * (v == 2 ? 0.22f : v == 3 ? 0.32f : 0.4f);
        var lean = new Vector3(k.R(-0.2f, 0.2f), 0f, k.R(-0.2f, 0.2f));
        float r = v == 0 ? 0.36f : 0.28f;
        var bark = v == 3 ? new Color(0.42f, 0.40f, 0.37f) : Bark;
        var tp = Trunk(k, trunkH, r, r * 0.7f, lean, bark, 7, 0.6f);
        var top = tp[tp.Count - 1];
        var leaf = v == 1 ? LG(0.54f, 0.5f, 0.44f) : v == 2 ? LG(0.47f, 0.52f, 0.46f) : G(0.48f);
        if (v == 2)
        {
            var sp = MeshKit.Curve(top, Vector3.up, H - trunkH - 1f, Vector3.up, 0f, 3);
            k.Tube(sp, Taper(sp.Count, r * 0.7f, 0.06f), 5, bark);
            int n = k.lod ? 3 : 5;
            for (int i = 0; i < n; i++)
            {
                float y = Mathf.Lerp(trunkH + 1.5f, H - 1.6f, i / (float)(n - 1));
                float w = 1.6f * Mathf.Sin(Mathf.Lerp(0.35f, 0.95f, 1f - i / (float)n) * Mathf.PI);
                Lobe(k, new Vector3(k.R(-0.4f, 0.4f), y, k.R(-0.4f, 0.4f)), new Vector3(w + 0.4f, 1.9f, w + 0.4f), leaf);
            }
            return;
        }
        int nb = k.lod ? 3 : (v == 0 ? 6 : 5);
        float spread = v == 3 ? 0.55f : v == 1 ? 0.9f : 0.75f;
        float a0 = k.R(0f, 360f);
        for (int i = 0; i < nb; i++)
        {
            float a = a0 + i * 360f / nb + k.R(-20f, 20f);
            var from = Vector3.Lerp(tp[tp.Count - 2], top, k.R(0.2f, 1f));
            var dir = Dir(a, spread * k.R(0.8f, 1.3f));
            float len = H * (v == 3 ? 0.42f : 0.3f) * k.R(0.8f, 1.15f);
            var tip = Branch(k, from, dir, len, r * 0.55f, bark, v == 3 ? 0.15f : 0.45f);
            var lr = v == 3 ? new Vector3(2.8f, 1.5f, 2.8f) : v == 1 ? new Vector3(2.3f, 2.1f, 2.3f) : new Vector3(2.3f, 1.8f, 2.3f);
            Lobe(k, tip + Vector3.up * 0.5f, lr * k.R(0.8f, 1.15f), leaf);
        }
        Lobe(k, new Vector3(top.x, H - (v == 3 ? 1.6f : 2.2f), top.z), v == 3 ? new Vector3(3.2f, 1.7f, 3.2f) : new Vector3(2.7f, 2.3f, 2.7f), leaf);
        if (!k.lod)
            for (int i = 0; i < 4; i++)
            {
                float a = k.R(0f, 360f);
                var p = new Vector3(top.x, Mathf.Lerp(trunkH + 1f, H - 1f, k.R()), top.z) + Dir(a, 0f) * (v == 3 ? 3.4f : 2.6f);
                Lobe(k, p, Vector3.one * k.R(0.9f, 1.3f), leaf, 0.4f, 0);
            }
    }

    static void Birch(MeshKit k, int v)
    {
        float H = v == 0 ? 12f : 9f;
        var lean = new Vector3(k.R(-0.35f, 0.35f), 0f, k.R(-0.35f, 0.35f));
        var white = new Color(0.86f, 0.85f, 0.80f);
        Color Bands(float t, float s)
        {
            float n = MeshKit.Noise(new Vector3(t * 38f, s * 3f, v * 5f));
            if (t < 0.08f) return new Color(0.25f, 0.22f, 0.2f);
            return n > 0.72f ? new Color(0.13f, 0.12f, 0.12f) : Jit(white, n, 0.06f);
        }
        int stems = v == 1 ? 3 : 1;
        var leaf = LG(0.6f, 0.58f, 0.42f);
        for (int st = 0; st < stems; st++)
        {
            var off = stems > 1 ? Dir(st * 120f + k.R(0f, 40f), 0f) * 0.35f : Vector3.zero;
            var ln = lean + off * 0.6f;
            var pts = MeshKit.Curve(off + Vector3.down * 0.3f, (Vector3.up + ln * 0.5f).normalized, H * k.R(0.85f, 1.05f), Vector3.up, 0.25f, 6);
            k.Tube(pts, Taper(pts.Count, 0.17f, 0.05f, 0.2f), 6, white, 0f, 0f, Bands, true);
            int n = k.lod ? 3 : 6;
            for (int i = 0; i < n; i++)
            {
                float t = Mathf.Lerp(0.45f, 0.95f, i / (float)(n - 1));
                var p = pts[Mathf.Min(pts.Count - 1, Mathf.RoundToInt(t * (pts.Count - 1)))];
                var d = Dir(k.R(0f, 360f), 0.5f);
                var tip = Branch(k, p, d, k.R(0.8f, 1.6f), 0.04f, white * 0.6f, 0.2f, 3);
                Lobe(k, tip, new Vector3(1.1f, 1.5f, 1.1f) * k.R(0.8f, 1.2f) * (1.15f - t * 0.4f), leaf, 0.45f);
            }
        }
    }

    static void Pine(MeshKit k, int v)
    {
        float H = v == 0 ? 16f : 11f;
        var lean = v == 1 ? new Vector3(0.9f, 0f, 0.2f) : new Vector3(k.R(-0.1f, 0.1f), 0f, k.R(-0.1f, 0.1f));
        Color PineBark(float t, float s) => Color.Lerp(new Color(0.27f, 0.22f, 0.19f), new Color(0.62f, 0.38f, 0.22f), Mathf.Clamp01((t - 0.45f) * 2.5f)) * (0.9f + 0.2f * MeshKit.Noise(new Vector3(t * 20f, s * 6f, 1f)));
        var pts = MeshKit.Curve(Vector3.down * 0.3f, (Vector3.up + lean * 0.5f).normalized, H, v == 1 ? (Vector3.up + new Vector3(-0.3f, 0f, 0f)).normalized : Vector3.up, 0.5f, 6);
        k.Tube(pts, Taper(pts.Count, 0.32f, 0.1f, 0.3f), 7, Bark, 0f, 0f, PineBark);
        var leaf = LG(0.42f, 0.45f, 0.44f);
        int n = k.lod ? 3 : 6;
        var top = pts[pts.Count - 1];
        for (int i = 0; i < n; i++)
        {
            float t = Mathf.Lerp(0.6f, 1f, i / (float)(n - 1));
            var p = pts[Mathf.Clamp(Mathf.RoundToInt(t * (pts.Count - 1)), 0, pts.Count - 1)];
            var d = Dir(i * 137f + k.R(0f, 40f), v == 1 ? 0.15f : 0.35f);
            if (v == 1) d = (d + new Vector3(0.9f, 0f, 0.1f)).normalized;   // windswept: crown streams one way
            var tip = Branch(k, p, d, k.R(1.4f, 2.6f) * (1.2f - t * 0.4f), 0.09f, new Color(0.45f, 0.3f, 0.2f), 0.25f, 4);
            Lobe(k, tip + Vector3.up * 0.3f, new Vector3(1.9f, 0.85f, 1.9f) * k.R(0.85f, 1.2f), leaf, 0.4f);
        }
        Lobe(k, top + Vector3.up * 0.4f, new Vector3(1.6f, 0.9f, 1.6f), leaf, 0.4f);
    }

    static void Spruce(MeshKit k, int v, bool fir)
    {
        float H = fir ? (v == 0 ? 13f : 10f) : (v == 0 ? 17f : 12f);
        var pts = MeshKit.Curve(Vector3.down * 0.3f, Vector3.up, H, Vector3.up, 0f, 3);
        k.Tube(pts, Taper(pts.Count, fir ? 0.3f : 0.26f, 0.05f, 0.3f), 6, new Color(0.26f, 0.19f, 0.15f));
        int n = k.lod ? 5 : (fir ? 7 : 10);
        float baseR = fir ? 3.4f : 2.7f;
        var rim = fir ? LG(0.40f, 0.45f, 0.52f) : LG(0.35f, 0.38f, 0.37f);
        var topC = fir ? LG(0.47f, 0.52f, 0.56f) : LG(0.42f, 0.46f, 0.43f);
        float start = H * (fir ? 0.14f : 0.1f);
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)n;
            float y = Mathf.Lerp(start, H * 0.92f, t);
            float rr = Mathf.Lerp(baseR, 0.35f, Mathf.Pow(t, fir ? 0.8f : 1f)) * k.R(0.9f, 1.08f);
            float h = (H - start) / n * (fir ? 1.9f : 2.1f);
            k.Tier(new Vector3(0f, y, 0f), rr, rr * 0.12f, h, fir ? 10 : 9, fir ? 0.08f : 0.2f, rim, topC, 1f, 0f, rr * (fir ? 0.12f : 0.3f), k.rng.Next(100));
        }
        k.Prism(new Vector3(0f, H * 0.9f, 0f), Vector3.up, 4, 0.12f, H * 0.08f, topC, 0f, 0.6f, 0f, 0f, null, 1f);
    }

    static void Palm(MeshKit k, int v)
    {
        // 0 coconut (tall, curved), 1 date (straight, rough, stiff crown), 2 fan palm (short, bushy)
        float H = v == 0 ? 11f : v == 1 ? 12f : 3.2f;
        float a = k.R(0f, 360f);
        var lean = v == 0 ? Dir(a, 0f) * 0.9f : Dir(a, 0f) * 0.1f;
        var trunkC = v == 1 ? new Color(0.42f, 0.34f, 0.24f) : new Color(0.50f, 0.42f, 0.32f);
        var pts = MeshKit.Curve(Vector3.down * 0.3f, (Vector3.up + lean).normalized, H, Vector3.up, v == 0 ? 0.7f : 0.1f, 7);
        Color Rings(float t, float s) => trunkC * (Mathf.Repeat(t * (v == 1 ? 40f : 26f), 1f) < 0.35f ? 0.78f : 1f);
        k.Tube(pts, Taper(pts.Count, v == 2 ? 0.22f : 0.3f, v == 2 ? 0.2f : 0.2f, 0.4f), 6, trunkC, 0f, 0f, Rings, true, 0f, 0f, v == 1 ? 0.12f : 0f);
        var top = pts[pts.Count - 1];
        int n = k.lod ? 6 : (v == 1 ? 15 : v == 2 ? 14 : 10);
        var c0 = LG(0.45f, 0.48f, 0.4f); var c1 = LG(0.55f, 0.56f, 0.44f);
        for (int i = 0; i < n; i++)
        {
            float ang = i * 360f / n + k.R(-10f, 10f);
            var head = Dir(ang, 0f);
            if (v == 2) k.Frond(top, head, k.R(1.6f, 2.2f), 0.9f, 1.2f, 0.5f, 5, c0, c1, 1f);
            else k.Frond(top, head, k.R(4f, 5.2f), v == 1 ? 0.55f : 0.75f, v == 1 ? 0.9f : 0.6f, v == 1 ? 0.8f : 1.35f, 8, c0, c1, 1f);
        }
        if (v == 0 && !k.lod)
            for (int i = 0; i < 4; i++)
                k.Blob(top + Dir(i * 90f + 20f, -0.8f) * 0.45f, Vector3.one * 0.2f, 0, 0.1f, i, new Color(0.35f, 0.32f, 0.12f), 0f);
        if (v == 1 && !k.lod)
            for (int i = 0; i < 3; i++)
                k.Blob(top + Dir(i * 120f, -1.2f) * 0.6f, new Vector3(0.25f, 0.5f, 0.25f), 0, 0.3f, i, new Color(0.75f, 0.45f, 0.12f), 2f);
    }

    static void JungleGiant(MeshKit k, int v)
    {
        float H = v == 0 ? 26f : 22f;
        var bark = new Color(0.46f, 0.42f, 0.35f);
        Color Mossy(float t, float s)
        {
            float n = MeshKit.Noise(new Vector3(t * 9f, s * 7f, 2f + v));
            return n > 0.6f ? new Color(0.22f, 0.32f, 0.14f) : Jit(bark, n, 0.15f);
        }
        var pts = Trunk(k, H * 0.8f, 0.75f, 0.4f, new Vector3(k.R(-0.1f, 0.1f), 0f, k.R(-0.1f, 0.1f)), bark, 8, 0.3f, Mossy);
        // buttress roots: thin fins
        int fins = k.lod ? 3 : 5;
        for (int i = 0; i < fins; i++)
        {
            var d = Dir(i * 360f / fins + k.R(-15f, 15f), 0f);
            var side = Vector3.Cross(Vector3.up, d).normalized;
            float reach = k.R(2.2f, 3.2f), up = k.R(2.6f, 4f);
            int a = k.Vert(d * 0.5f + Vector3.up * up, side, bark, 0f);
            int b = k.Vert(d * reach + Vector3.down * 0.3f, side, bark * 0.9f, 0f);
            int c = k.Vert(d * 0.5f + Vector3.down * 0.3f, side, bark * 0.8f, 0f);
            int e = k.Vert(d * (reach * 0.45f) + Vector3.up * up * 0.45f, side, bark, 0f);
            k.Tri(a, e, c); k.Tri(e, b, c);
        }
        var top = pts[pts.Count - 1];
        var leaf = LG(0.44f, 0.5f, 0.42f);
        int nb = k.lod ? 4 : (v == 0 ? 6 : 5);
        var lobes = new List<Vector3>();
        for (int i = 0; i < nb; i++)
        {
            var from = Vector3.Lerp(pts[pts.Count - 2], top, k.R(0f, 1f));
            var tip = Branch(k, from, Dir(i * 360f / nb + k.R(-20f, 20f), v == 0 ? 0.35f : 0.2f), k.R(5f, 7f), 0.3f, bark, 0.3f, 5);
            var lr = v == 0 ? new Vector3(4.2f, 1.8f, 4.2f) : new Vector3(5f, 1.4f, 5f);
            Lobe(k, tip + Vector3.up * 0.6f, lr * k.R(0.85f, 1.15f), leaf, 0.35f);
            lobes.Add(tip);
        }
        Lobe(k, top + Vector3.up * 1.5f, new Vector3(4.5f, 2f, 4.5f), leaf, 0.35f);
        if (k.lod) return;
        // lianas hanging from the canopy
        foreach (var l in lobes)
            for (int j = 0; j < 2; j++)
            {
                var start = l + Dir(k.R(0f, 360f), 0f) * k.R(0.5f, 3f) + Vector3.down * 0.8f;
                k.Strand(start, k.R(5f, 11f), 0.12f, Dir(k.R(0f, 360f), 0f) * 0.6f, 6, new Color(0.25f, 0.3f, 0.15f), new Color(0.2f, 0.36f, 0.14f), 2f);
            }
    }

    static void Acacia(MeshKit k, int v)
    {
        float H = v == 0 ? 7f : 5.5f;
        var bark = new Color(0.36f, 0.28f, 0.22f);
        var pts = Trunk(k, 2.2f, 0.3f, 0.24f, new Vector3(k.R(-0.3f, 0.3f), 0f, k.R(-0.3f, 0.3f)), bark, 6, 0.4f);
        var top = pts[pts.Count - 1];
        var leaf = LG(0.52f, 0.5f, 0.36f);
        int limbs = v == 0 ? 3 : 2;
        for (int i = 0; i < limbs; i++)
        {
            var dir = Dir(i * 360f / limbs + k.R(-25f, 25f), 1.1f);
            var tip = Branch(k, top, dir, H - 2f, 0.18f, bark, 0.25f, 5);
            k.Blob(tip + Vector3.up * 0.3f, new Vector3(2.9f, 0.55f, 2.9f) * k.R(0.85f, 1.15f), 1, 0.3f, k.rng.Next(1000), leaf, 1f, 0f, 0f, true, null, null, -0.4f);
        }
        k.Blob(new Vector3(top.x, H + 0.1f, top.z), new Vector3(3.6f, 0.6f, 3.6f), 1, 0.3f, k.rng.Next(1000), leaf, 1f, 0f, 0f, true, null, null, -0.4f);
    }

    static void Willow(MeshKit k)
    {
        var bark = new Color(0.33f, 0.28f, 0.22f);
        var pts = Trunk(k, 4f, 0.55f, 0.35f, new Vector3(k.R(-0.3f, 0.3f), 0f, 0f), bark, 7, 0.5f);
        var top = pts[pts.Count - 1];
        var leaf = LG(0.52f, 0.56f, 0.42f);
        for (int i = 0; i < 4; i++)
        {
            var tip = Branch(k, top, Dir(i * 90f + 20f, 0.9f), 3f, 0.25f, bark, 0.3f);
            Lobe(k, tip, new Vector3(2.4f, 1.6f, 2.4f), leaf, 0.35f);
        }
        Lobe(k, top + Vector3.up * 3f, new Vector3(3f, 2f, 3f), leaf, 0.35f);
        int strands = k.lod ? 14 : 44;
        for (int i = 0; i < strands; i++)
        {
            float a = i * 137.5f;
            float rr = k.R(1.8f, 4.2f);
            var start = top + Dir(a, 0f) * rr + Vector3.up * k.R(1.5f, 3.5f);
            k.Strand(start, k.R(3.5f, 5.5f), 0.4f, Dir(a, 0f) * 0.3f, 5, leaf, leaf * 1.08f, 1f);
        }
    }

    static void Bamboo(MeshKit k, int v)
    {
        int culms = k.lod ? 6 : (v == 0 ? 14 : 9);
        var green = v == 0 ? new Color(0.45f, 0.55f, 0.24f) : new Color(0.62f, 0.58f, 0.28f);
        for (int i = 0; i < culms; i++)
        {
            var root = Dir(i * 137.5f, 0f) * k.R(0f, 1.1f);
            float h = k.R(7f, 11f) * (v == 0 ? 1f : 0.8f);
            var pts = MeshKit.Curve(root + Vector3.down * 0.2f, (Vector3.up + root * 0.08f).normalized, h, (Vector3.up + root * 0.3f).normalized, 0.3f, 6);
            Color Joints(float t, float s) => Mathf.Repeat(t * h / 0.45f, 1f) < 0.12f ? green * 0.7f : green;
            k.Tube(pts, Taper(pts.Count, 0.07f, 0.035f), 5, green, 0f, 0.3f, Joints);
            if (k.lod) { k.Blob(pts[pts.Count - 1], new Vector3(0.8f, 1.4f, 0.8f), 0, 0.4f, i, LG(0.5f, 0.55f, 0.42f), 1f); continue; }
            for (int j = 2; j < pts.Count; j++)
                for (int q = 0; q < 3; q++)
                {
                    var d = (Dir(k.R(0f, 360f), -0.5f) + Vector3.down * 0.3f).normalized;
                    k.Leaf(pts[j], d, Vector3.up, k.R(0.35f, 0.5f), 0.08f, LG(0.5f, 0.56f, 0.42f), 1f);
                }
        }
    }

    static void Blossom(MeshKit k, int v)
    {
        // 0 pink cherry, 1 white pear/apple, 2 purple jacaranda
        var petal = v == 0 ? new Color(0.96f, 0.68f, 0.80f) : v == 1 ? new Color(0.96f, 0.95f, 0.92f) : new Color(0.60f, 0.48f, 0.88f);
        var leafy = new Color(0.30f, 0.46f, 0.20f);
        var bark = new Color(0.28f, 0.20f, 0.18f);
        float H = 7f;
        var tp = Trunk(k, 2.6f, 0.26f, 0.2f, new Vector3(k.R(-0.4f, 0.4f), 0f, k.R(-0.4f, 0.4f)), bark, 6, 0.4f);
        var top = tp[tp.Count - 1];
        int nb = k.lod ? 3 : 5;
        System.Func<Vector3, Vector3, Color> shade = (d, p) =>
        {
            float n = MeshKit.Noise(d * 3f + p);
            var c = n < 0.22f ? leafy : petal;
            return Jit(c, MeshKit.Noise(d * 7f + p * 2f), 0.1f);
        };
        for (int i = 0; i < nb; i++)
        {
            var tip = Branch(k, top, Dir(i * 360f / nb + k.R(-20f, 20f), 0.9f), 3f, 0.14f, bark, 0.3f, 4);
            k.Blob(tip + Vector3.up * 0.3f, new Vector3(1.9f, 1.4f, 1.9f) * k.R(0.85f, 1.15f), 1, 0.4f, k.rng.Next(1000), petal, 2f, 0f, 0f, true, null, shade);
        }
        k.Blob(new Vector3(top.x, H - 1.5f, top.z), new Vector3(2.2f, 1.6f, 2.2f), 1, 0.4f, k.rng.Next(1000), petal, 2f, 0f, 0f, true, null, shade);
        if (!k.lod) k.Disc(new Vector3(top.x * 0.5f, 0.04f, top.z * 0.5f), Vector3.up, 3.2f, 10, petal * 0.9f, 0f, 0f, 0f, 0f, petal * 0.75f);
    }

    static void DeadTree(MeshKit k, int v, bool burnt)
    {
        var bark = burnt ? new Color(0.07f, 0.06f, 0.06f) : new Color(0.44f, 0.41f, 0.37f);
        if (v == 1)
        {
            // a snag / stump: broken trunk, a few stubs
            float h = burnt ? 2.2f : 5f;
            var sp = Trunk(k, h, 0.4f, 0.3f, new Vector3(k.R(-0.2f, 0.2f), 0f, k.R(-0.2f, 0.2f)), bark, 7, 0.6f,
                           burnt ? (System.Func<float, float, Color>)((t, s) => t > 0.85f ? new Color(0.25f, 0.12f, 0.06f) : bark * (0.8f + 0.4f * MeshKit.Noise(new Vector3(t * 9f, s * 9f, 1f)))) : null);
            for (int i = 0; i < 3; i++)
                Branch(k, sp[Mathf.Clamp(2 + i, 0, sp.Count - 1)], Dir(k.R(0f, 360f), 0.4f), k.R(0.6f, 1.4f), 0.08f, bark, 0.2f, 4);
            return;
        }
        float H = burnt ? 8f : 8.5f;
        var tp = Trunk(k, H * 0.6f, 0.34f, 0.16f, new Vector3(k.R(-0.5f, 0.5f), 0f, k.R(-0.5f, 0.5f)), bark, 6, 0.5f);
        int n = k.lod ? 3 : 6;
        for (int i = 0; i < n; i++)
        {
            var from = tp[Mathf.Clamp(tp.Count - 1 - (i % 3), 1, tp.Count - 1)];
            var tip = Branch(k, from, Dir(i * 75f + k.R(0f, 40f), k.R(0.3f, 1.2f)), k.R(1.8f, 3.4f), 0.1f, bark, 0.15f, 4);
            if (!k.lod && !burnt)
                for (int j = 0; j < 2; j++) Branch(k, tip, Dir(k.R(0f, 360f), k.R(0.2f, 1f)), k.R(0.6f, 1.3f), 0.04f, bark, 0.1f, 3);
        }
    }

    // ============================================================================================
    // shrubs and plants
    // ============================================================================================

    static void Bush(MeshKit k, int v)
    {
        var leaf = v == 2 ? LG(0.44f, 0.5f, 0.44f) : G(0.46f);
        if (v == 2)
        {
            k.Blob(new Vector3(0f, 0.35f, 0f), new Vector3(0.5f, 0.4f, 0.5f), 0, 0.3f, 3, leaf, 1f);
            int n = k.lod ? 8 : 26;
            for (int i = 0; i < n; i++)
                k.Blade(Vector3.zero, Dir(i * 137.5f, 0f), k.R(0.8f, 1.4f), 0.09f, k.R(0.3f, 0.7f), 3, leaf * 0.85f, leaf * 1.1f, 1f);
            return;
        }
        int lobes = k.lod ? 2 : 4;
        for (int i = 0; i < lobes; i++)
        {
            var p = Dir(i * 360f / lobes + k.R(-30f, 30f), 0f) * k.R(0.3f, 0.6f) + Vector3.up * k.R(0.45f, 0.7f);
            k.Blob(p, new Vector3(0.85f, 0.7f, 0.85f) * k.R(0.8f, 1.2f), 1, 0.4f, k.rng.Next(1000), leaf, 1f);
        }
        if (v == 1 && !k.lod)
            for (int i = 0; i < 18; i++)
            {
                var d = Dir(k.R(0f, 360f), k.R(-0.2f, 0.8f));
                k.Blob(new Vector3(0f, 0.6f, 0f) + d * k.R(0.9f, 1.15f), Vector3.one * 0.07f, 0, 0f, i, i % 3 == 0 ? new Color(0.2f, 0.15f, 0.45f) : new Color(0.75f, 0.1f, 0.1f), 2f, 0f, 0.5f);
            }
    }

    static void TundraShrub(MeshKit k, int v)
    {
        if (v == 0)
        {
            // dwarf birch: crawling red-brown twigs, tiny leaves in autumn reds and olive
            var twig = new Color(0.35f, 0.18f, 0.12f);
            for (int i = 0; i < 7; i++)
            {
                var tip = Branch(k, Vector3.zero, Dir(i * 51f + k.R(0f, 30f), 0.35f), k.R(0.6f, 1.1f), 0.025f, twig, 0.15f, 3);
                var c = i % 3 == 0 ? new Color(0.62f, 0.22f, 0.12f) : i % 3 == 1 ? new Color(0.48f, 0.42f, 0.18f) : new Color(0.36f, 0.40f, 0.18f);
                k.Blob(tip, new Vector3(0.28f, 0.18f, 0.28f), 0, 0.4f, i, c, 2f);
                k.Blob(Vector3.Lerp(Vector3.zero, tip, 0.5f) + Vector3.up * 0.1f, new Vector3(0.22f, 0.14f, 0.22f), 0, 0.4f, i + 9, c * 0.9f, 2f);
            }
            return;
        }
        // creeping willow / juniper mat: low flattened lumps
        for (int i = 0; i < 4; i++)
            k.Blob(Dir(i * 90f + k.R(0f, 60f), 0f) * k.R(0.3f, 0.7f) + Vector3.up * 0.12f, new Vector3(0.7f, 0.28f, 0.7f), 1, 0.4f, k.rng.Next(1000), LG(0.42f, 0.47f, 0.44f), 1f, 0f, 0f, true, null, null, -0.3f);
    }

    static void DryScrub(MeshKit k, int v)
    {
        var twig = new Color(0.40f, 0.33f, 0.26f);
        if (v == 1)
        {
            // sagebrush: a silver-grey mound
            for (int i = 0; i < 5; i++)
                k.Blob(Dir(i * 72f + k.R(0f, 40f), 0f) * k.R(0.2f, 0.45f) + Vector3.up * k.R(0.35f, 0.55f), new Vector3(0.5f, 0.4f, 0.5f), 0, 0.45f, k.rng.Next(1000),
                       new Color(0.55f, 0.6f, 0.52f), 2f, 0f, 0f, true, null, (d, p) => Jit(new Color(0.55f, 0.6f, 0.52f), MeshKit.Noise(d * 4f + p), 0.12f));
            k.Tube(new List<Vector3> { Vector3.down * 0.1f, Vector3.up * 0.4f }, new[] { 0.06f, 0.04f }, 4, twig);
            return;
        }
        int n = k.lod ? 4 : 8;
        for (int i = 0; i < n; i++)
        {
            var tip = Branch(k, Vector3.zero, Dir(i * 360f / n + k.R(-20f, 20f), k.R(0.8f, 1.6f)), k.R(0.6f, 1.1f), 0.03f, twig, 0.2f, 3);
            Branch(k, tip, Dir(k.R(0f, 360f), 1f), k.R(0.2f, 0.4f), 0.015f, twig, 0.1f, 3);
            if (i % 2 == 0) k.Blob(tip, Vector3.one * k.R(0.18f, 0.26f), 0, 0.4f, i, LG(0.52f, 0.52f, 0.46f), 1f);
        }
    }

    static void Heather(MeshKit k)
    {
        for (int i = 0; i < 9; i++)
        {
            var p = Dir(i * 137.5f, 0f) * k.R(0f, 0.6f) + Vector3.up * k.R(0.15f, 0.3f);
            k.Blob(p, new Vector3(0.32f, 0.22f, 0.32f), 0, 0.45f, i, new Color(0.6f, 0.36f, 0.56f), 2f, 0f, 0f, true, null,
                   (d, q) => d.y > -0.1f ? Jit(MeshKit.Noise(d * 5f + q) > 0.5f ? new Color(0.70f, 0.42f, 0.64f) : new Color(0.55f, 0.30f, 0.52f), MeshKit.Noise(d * 9f), 0.1f) : new Color(0.22f, 0.28f, 0.14f));
        }
    }

    static void Gorse(MeshKit k)
    {
        k.Blob(new Vector3(0f, 0.45f, 0f), new Vector3(0.7f, 0.5f, 0.7f), 1, 0.4f, 5, new Color(0.18f, 0.27f, 0.11f), 2f, 0f, 0f, true, null,
               (d, q) => MeshKit.Noise(d * 4f + q) > 0.58f ? new Color(0.95f, 0.78f, 0.12f) : Jit(new Color(0.18f, 0.27f, 0.11f), MeshKit.Noise(d * 8f), 0.15f));
        if (k.lod) return;
        for (int i = 0; i < 20; i++)
            k.Blade(Dir(i * 137.5f, 0f) * 0.4f + Vector3.up * 0.2f, Dir(i * 137.5f, 0f), k.R(0.4f, 0.7f), 0.05f, 0.5f, 2, new Color(0.18f, 0.27f, 0.11f), new Color(0.24f, 0.33f, 0.13f), 2f);
    }

    static void Tumbleweed(MeshKit k)
    {
        var c = new Color(0.62f, 0.52f, 0.36f);
        var ctr = new Vector3(0f, 0.42f, 0f);
        int n = k.lod ? 16 : 54;
        for (int i = 0; i < n; i++)
        {
            var d = new Vector3(k.R(-1f, 1f), k.R(-1f, 1f), k.R(-1f, 1f)).normalized;
            var p = ctr + d * k.R(0.15f, 0.42f);
            var dir = Vector3.Cross(d, new Vector3(k.R(-1f, 1f), k.R(-1f, 1f), k.R(-1f, 1f))).normalized;
            k.Leaf(p - dir * 0.25f, dir, d, k.R(0.4f, 0.6f), 0.035f, Jit(c, k.R(), 0.15f), 0f);
        }
    }

    static void Saguaro(MeshKit k, int v)
    {
        var green = new Color(0.30f, 0.44f, 0.25f);
        float H = v == 0 ? 7f : 5.5f;
        Color Ribbed(float t, float s) => green * (0.92f + 0.12f * MeshKit.Noise(new Vector3(t * 8f, s * 2f, 1f)));
        var main = MeshKit.Curve(Vector3.down * 0.3f, Vector3.up, H, Vector3.up, 0f, 5);
        k.Tube(main, Taper(main.Count, 0.36f, 0.3f), 12, green, 0f, 0.1f, Ribbed, true, 0f, 0f, 0.1f);
        int arms = v == 0 ? 2 : 4;
        for (int i = 0; i < arms; i++)
        {
            float y = k.R(2f, H * 0.6f);
            var d = Dir(i * 360f / arms + k.R(-25f, 25f), 0f);
            var pts = MeshKit.Curve(new Vector3(0f, y, 0f) + d * 0.2f, d, k.R(2.4f, 3.6f), Vector3.up, 2.2f, 6);
            k.Tube(pts, Taper(pts.Count, 0.24f, 0.2f), 10, green, 0f, 0.1f, Ribbed, true, 0f, 0f, 0.1f);
            if (!k.lod) k.Blob(pts[pts.Count - 1] + Vector3.up * 0.12f, Vector3.one * 0.09f, 0, 0f, i, new Color(0.95f, 0.92f, 0.82f), 2f);
        }
    }

    static void BarrelCactus(MeshKit k)
    {
        for (int b = 0; b < 3; b++)
        {
            var at = b == 0 ? Vector3.zero : Dir(b * 140f, 0f) * 0.7f;
            float s = b == 0 ? 1f : 0.6f;
            var pts = new List<Vector3> { at + Vector3.down * 0.1f, at + Vector3.up * 0.25f * s, at + Vector3.up * 0.6f * s, at + Vector3.up * 0.85f * s, at + Vector3.up * 0.95f * s };
            k.Tube(pts, new[] { 0.36f * s, 0.48f * s, 0.46f * s, 0.32f * s, 0.12f * s }, 14, new Color(0.32f, 0.46f, 0.24f), 0f, 0.1f, null, true, 0f, 0f, 0.14f);
            if (!k.lod)
                for (int i = 0; i < 6; i++)
                    k.Blob(at + Vector3.up * 0.95f * s + Dir(i * 60f, 0f) * 0.12f * s, Vector3.one * 0.06f, 0, 0f, i, new Color(0.95f, 0.75f, 0.12f), 2f);
        }
    }

    static void PricklyPear(MeshKit k)
    {
        var green = new Color(0.36f, 0.50f, 0.26f);
        var pads = new List<(Vector3 p, Vector3 up)>();
        void Pad(Vector3 p, Vector3 up, int depth)
        {
            var rot = Quaternion.LookRotation(Vector3.Cross(up, Vector3.right).normalized, up);
            k.Blob(p + up * 0.32f, new Vector3(0.3f, 0.38f, 0.07f), 1, 0.08f, k.rng.Next(1000), green, 0f, 0f, 0.15f, true, Quaternion.FromToRotation(Vector3.up, up) * Quaternion.Euler(0f, k.R(0f, 180f), 0f));
            if (depth >= 2) { if (!k.lod) k.Blob(p + up * 0.72f, Vector3.one * 0.06f, 0, 0f, depth, new Color(0.7f, 0.1f, 0.3f), 2f); return; }
            for (int i = 0; i < 2; i++)
                Pad(p + up * 0.6f, (up + Dir(k.R(0f, 360f), 0f) * 0.8f).normalized, depth + 1);
        }
        Pad(Vector3.zero, Vector3.up, 0);
    }

    static void Agave(MeshKit k, int v)
    {
        int n = k.lod ? 8 : (v == 0 ? 20 : 13);
        var c0 = v == 0 ? new Color(0.36f, 0.48f, 0.44f) : new Color(0.32f, 0.44f, 0.24f);
        var c1 = v == 0 ? new Color(0.52f, 0.60f, 0.52f) : new Color(0.52f, 0.52f, 0.28f);
        for (int i = 0; i < n; i++)
        {
            float h = v == 0 ? k.R(0.9f, 1.4f) : k.R(0.35f, 0.55f);
            k.Blade(Vector3.zero, Dir(i * 137.5f, 0f), h, v == 0 ? 0.24f : 0.12f, k.R(0.35f, 0.8f), 3, c0, c1, 0f, 0f, 0f, 0.15f);
        }
        if (v == 1 && !k.lod)
        {
            var spike = MeshKit.Curve(Vector3.zero, Vector3.up, 1.3f, Vector3.up, 0f, 3);
            k.Tube(spike, Taper(spike.Count, 0.025f, 0.015f), 4, new Color(0.35f, 0.4f, 0.2f));
            for (int i = 0; i < 6; i++) k.Blob(new Vector3(0f, 1f + i * 0.06f, 0f) + Dir(i * 60f, 0f) * 0.05f, new Vector3(0.03f, 0.07f, 0.03f), 0, 0f, i, new Color(0.95f, 0.45f, 0.12f), 2f);
        }
    }

    static void Fern(MeshKit k, int v)
    {
        int n = k.lod ? 5 : (v == 0 ? 10 : 7);
        var c0 = LG(0.42f, 0.48f, 0.4f); var c1 = LG(0.55f, 0.6f, 0.46f);
        for (int i = 0; i < n; i++)
        {
            var head = Dir(i * 137.5f, 0f);
            if (v == 0) k.Frond(Vector3.up * 0.05f, head, k.R(0.9f, 1.3f), 0.22f, 1.3f, 1.4f, 6, c0, c1, 1f);
            else k.Frond(Vector3.up * 0.05f, head, k.R(1.1f, 1.6f), 0.3f, 1.9f, 0.9f, 6, c0 * 1.05f, LG(0.6f, 0.58f, 0.42f), 1f);
        }
    }

    static void TreeFern(MeshKit k)
    {
        var trunk = MeshKit.Curve(Vector3.down * 0.2f, (Vector3.up + new Vector3(k.R(-0.2f, 0.2f), 0f, 0.1f)).normalized, 4.2f, Vector3.up, 0.2f, 4);
        k.Tube(trunk, Taper(trunk.Count, 0.24f, 0.2f), 7, new Color(0.24f, 0.18f, 0.13f), 0f, 0f, (t, s) => new Color(0.24f, 0.18f, 0.13f) * (0.8f + 0.4f * MeshKit.Noise(new Vector3(t * 30f, s * 12f, 1f))), true, 0f, 0f, 0.1f);
        var top = trunk[trunk.Count - 1];
        int n = k.lod ? 6 : 12;
        for (int i = 0; i < n; i++)
            k.Frond(top, Dir(i * 360f / n, 0f), k.R(2.2f, 2.8f), 0.45f, 0.9f, 1.3f, 7, LG(0.44f, 0.5f, 0.4f), LG(0.56f, 0.6f, 0.44f), 1f);
    }

    static void BigLeaf(MeshKit k)
    {
        int n = k.lod ? 4 : 8;
        for (int i = 0; i < n; i++)
        {
            var d = Dir(i * 137.5f, 1.2f);
            var stem = MeshKit.Curve(Vector3.zero, d, k.R(0.8f, 1.5f), Vector3.up, 0.2f, 3);
            k.Tube(stem, Taper(stem.Count, 0.03f, 0.02f), 4, new Color(0.3f, 0.42f, 0.2f));
            var tip = stem[stem.Count - 1];
            var out_ = new Vector3(d.x, -0.4f, d.z).normalized;
            k.Leaf(tip, out_, (Vector3.up + out_ * 0.3f).normalized, k.R(0.8f, 1.1f), k.R(0.55f, 0.75f), LG(0.46f, 0.52f, 0.42f), 1f);
        }
    }

    static readonly Color[] FlowerC =
    {
        new Color(0.98f, 0.84f, 0.18f), new Color(0.96f, 0.96f, 0.93f), new Color(0.58f, 0.38f, 0.86f), new Color(0.90f, 0.16f, 0.12f), new Color(0.34f, 0.50f, 0.96f),
    };

    static void Wildflowers(MeshKit k, int v)
    {
        var petal = FlowerC[v % FlowerC.Length];
        int n = k.lod ? 5 : 12;
        for (int i = 0; i < 4; i++)
            k.Blade(Vector3.zero, Dir(i * 90f + 30f, 0f), 0.2f, 0.07f, 0.8f, 2, LG(0.42f, 0.48f, 0.4f), LG(0.5f, 0.55f, 0.44f), 1f);
        for (int i = 0; i < n; i++)
        {
            var root = Dir(i * 137.5f, 0f) * k.R(0.05f, 0.45f);
            float h = k.R(0.25f, 0.55f);
            k.Blade(root, Dir(k.R(0f, 360f), 0f), h, 0.018f, 0.15f, 2, LG(0.42f, 0.5f, 0.4f), LG(0.48f, 0.54f, 0.42f), 1f);
            var head = root + Vector3.up * h * 0.97f;
            var face = (Vector3.up + Dir(k.R(0f, 360f), 0f) * 0.4f).normalized;
            k.Disc(head, face, v == 3 ? 0.07f : 0.055f, 6, Jit(petal, k.R(), 0.08f), 2f, 0f, 0f, v == 3 ? 0.4f : 0.1f);
            if (v == 0 || v == 1) k.Disc(head + face * 0.008f, face, 0.018f, 5, v == 0 ? new Color(0.6f, 0.35f, 0.08f) : new Color(0.95f, 0.8f, 0.15f), 2f);
        }
    }

    static void Mushrooms(MeshKit k, int v)
    {
        int n = v == 2 ? 10 : 4;
        for (int i = 0; i < n; i++)
        {
            var at = Dir(i * 137.5f, 0f) * k.R(0f, v == 2 ? 0.3f : 0.4f);
            float s = v == 2 ? k.R(0.4f, 0.8f) : k.R(0.6f, 1.2f);
            float h = (v == 1 ? 0.13f : 0.2f) * s;
            k.Tube(new List<Vector3> { at + Vector3.down * 0.02f, at + Vector3.up * h }, new[] { (v == 1 ? 0.05f : 0.025f) * s, (v == 1 ? 0.04f : 0.02f) * s }, 6, new Color(0.9f, 0.88f, 0.8f), 0f, 0f, null, false);
            var cap = v == 0 ? new Color(0.82f, 0.10f, 0.08f) : v == 1 ? new Color(0.45f, 0.30f, 0.17f) : new Color(0.82f, 0.74f, 0.58f);
            float cr = (v == 1 ? 0.12f : v == 2 ? 0.06f : 0.11f) * s;
            k.Blob(at + Vector3.up * h, new Vector3(cr, cr * 0.55f, cr), 1, 0.08f, i, cap, 0f, 0f, 0.25f, false, null,
                   v == 0 ? (System.Func<Vector3, Vector3, Color>)((d, p) => d.y > 0.2f && MeshKit.Noise(d * 9f) > 0.68f ? new Color(0.96f, 0.95f, 0.9f) : cap) : null, -0.1f);
        }
    }

    static void Moss(MeshKit k, int v)
    {
        var c = v == 0 ? new Color(0.30f, 0.46f, 0.14f) : new Color(0.52f, 0.46f, 0.28f);
        for (int i = 0; i < 3; i++)
            k.Blob(Dir(i * 120f, 0f) * k.R(0.1f, 0.4f), new Vector3(0.55f, 0.22f, 0.55f) * k.R(0.7f, 1.1f), 1, 0.35f, i + v * 7, c, 2f, 0f, 0f, true, null,
                   (d, p) => Jit(v == 1 && MeshKit.Noise(d * 6f + p) > 0.65f ? new Color(0.62f, 0.32f, 0.18f) : c, MeshKit.Noise(d * 7f + p * 3f), 0.14f), -0.1f);
    }

    static void Reeds(MeshKit k)
    {
        int n = k.lod ? 8 : 24;
        for (int i = 0; i < n; i++)
        {
            var root = Dir(i * 137.5f, 0f) * k.R(0f, 0.5f);
            float h = k.R(1.3f, 2.4f);
            k.Blade(root, Dir(k.R(0f, 360f), 0f), h, 0.045f, k.R(0.1f, 0.4f), 3, LG(0.44f, 0.46f, 0.38f), LG(0.62f, 0.58f, 0.42f), 1f);
            if (i % 5 == 0 && !k.lod) k.Blob(root + Vector3.up * h * 0.96f, new Vector3(0.05f, 0.14f, 0.05f), 0, 0.3f, i, new Color(0.45f, 0.36f, 0.26f), 2f);
        }
    }

    static void Cattails(MeshKit k)
    {
        int n = k.lod ? 6 : 14;
        for (int i = 0; i < n; i++)
        {
            var root = Dir(i * 137.5f, 0f) * k.R(0f, 0.45f);
            k.Blade(root, Dir(k.R(0f, 360f), 0f), k.R(1.2f, 1.9f), 0.06f, k.R(0.3f, 0.7f), 3, LG(0.42f, 0.48f, 0.38f), LG(0.52f, 0.56f, 0.42f), 1f);
            if (i % 2 == 0)
            {
                float h = k.R(1.4f, 2f);
                k.Tube(new List<Vector3> { root, root + Vector3.up * h }, new[] { 0.012f, 0.008f }, 3, new Color(0.35f, 0.42f, 0.2f), 0f, 0f, null, false);
                k.Tube(new List<Vector3> { root + Vector3.up * (h - 0.32f), root + Vector3.up * (h - 0.08f) }, new[] { 0.035f, 0.035f }, 6, new Color(0.36f, 0.22f, 0.12f));
            }
        }
    }

    static void LilyPads(MeshKit k)
    {
        var c0 = new Color(0.22f, 0.40f, 0.15f);
        for (int i = 0; i < 6; i++)
        {
            var p = Dir(i * 137.5f, 0f) * k.R(0.2f, 1.4f) + Vector3.up * k.R(0f, 0.015f);
            k.Disc(p, Vector3.up, k.R(0.2f, 0.45f), 10, Jit(c0, k.R(), 0.15f), 0f, 0.05f, 0f, 0f, c0 * 0.8f);
        }
        for (int i = 0; i < 6; i++)
            k.Leaf(new Vector3(0.3f, 0.03f, 0.2f), Dir(i * 60f, 1.2f), Vector3.up, 0.13f, 0.06f, i % 2 == 0 ? new Color(0.98f, 0.82f, 0.88f) : new Color(0.98f, 0.95f, 0.95f), 2f);
    }

    // ============================================================================================
    // alien
    // ============================================================================================

    static void FungusTree(MeshKit k, int v)
    {
        var stalkC = new Color(0.78f, 0.74f, 0.66f);
        var capC = v == 0 ? new Color(0.62f, 0.18f, 0.52f) : new Color(0.14f, 0.50f, 0.52f);
        var gill = v == 0 ? new Color(0.45f, 1f, 0.85f) : new Color(1f, 0.55f, 0.9f);
        void Shroom(Vector3 at, float h, float cr, Vector3 lean)
        {
            var pts = MeshKit.Curve(at + Vector3.down * 0.3f, (Vector3.up + lean).normalized, h, Vector3.up, 0.4f, 5);
            k.Tube(pts, Taper(pts.Count, 0.42f * cr / 3.5f + 0.1f, 0.25f * cr / 3.5f + 0.06f, 0.5f), 7, stalkC);
            var top = pts[pts.Count - 1];
            k.Blob(top + Vector3.up * cr * 0.12f, new Vector3(cr, cr * 0.38f, cr), 1, 0.2f, k.rng.Next(1000), capC, 2f, 0.05f, 0.2f, true, null,
                   (d, p) => d.y < -0.1f ? gill : MeshKit.Noise(d * 6f) > 0.7f ? Color.Lerp(capC, Color.white, 0.6f) : Jit(capC, MeshKit.Noise(d * 9f), 0.1f), -0.15f);
            k.Disc(top + Vector3.down * cr * 0.02f, Vector3.down, cr * 0.92f, 12, gill, 2f, 0f, 1f);
            if (!k.lod)
                for (int i = 0; i < 4; i++)
                    k.Strand(top + Dir(i * 90f + 45f, 0f) * cr * 0.7f, k.R(1f, 2.5f) * cr / 3.5f, 0.06f, Vector3.zero, 3, gill, gill, 2f, 1f);
        }
        Shroom(Vector3.zero, v == 0 ? 8f : 6f, v == 0 ? 3.6f : 4.2f, new Vector3(k.R(-0.3f, 0.3f), 0f, k.R(-0.3f, 0.3f)));
        Shroom(Dir(k.R(0f, 360f), 0f) * 2.6f, 3.2f, 1.5f, Dir(k.R(0f, 360f), 0f) * 0.4f);
        if (!k.lod) Shroom(Dir(k.R(0f, 360f), 0f) * 2.2f, 1.6f, 0.8f, Dir(k.R(0f, 360f), 0f) * 0.3f);
    }

    static void TubePlant(MeshKit k, int v)
    {
        var body = v == 0 ? new Color(0.50f, 0.25f, 0.46f) : new Color(0.24f, 0.40f, 0.56f);
        var rim = v == 0 ? new Color(1f, 0.6f, 0.3f) : new Color(0.4f, 1f, 0.8f);
        int n = k.lod ? 4 : 8;
        for (int i = 0; i < n; i++)
        {
            var at = Dir(i * 137.5f, 0f) * k.R(0f, 0.9f);
            float h = k.R(1.2f, 3.6f);
            k.Tier(at + Vector3.down * 0.1f, k.R(0.18f, 0.28f), k.R(0.28f, 0.4f), h, 8, 0f, body * 0.8f, body, 2f);
            k.Tier(at + Vector3.up * (h - 0.12f), 0.36f, 0.4f, 0.12f, 8, 0f, rim, rim, 2f, 1f);
        }
    }

    static void CrystalSpire(MeshKit k, int v, bool small)
    {
        var c = v == 0 ? new Color(0.58f, 0.38f, 0.95f) : new Color(0.36f, 0.82f, 0.92f);
        int n = k.lod ? 3 : (small ? 6 : 7);
        float scale = small ? 0.35f : 1f;
        for (int i = 0; i < n; i++)
        {
            var d = i == 0 ? Vector3.up : (Vector3.up * 2.2f + Dir(i * 360f / n + k.R(-20f, 20f), 0f) * k.R(0.6f, 1.4f)).normalized;
            float h = (i == 0 ? 9f : k.R(3f, 6.5f)) * scale;
            float r = (i == 0 ? 0.8f : k.R(0.35f, 0.6f)) * scale;
            k.Prism(Dir(i * 360f / n, 0f) * (i == 0 ? 0f : 0.5f * scale) + Vector3.down * 0.4f * scale, d, 6, r, h, Jit(c, k.R(), 0.12f), k.R(0f, 1f), r * 1.6f, 0.9f, 0.55f, Color.Lerp(c, Color.white, 0.4f));
        }
    }

    static void BulbTree(MeshKit k)
    {
        var stalk = new Color(0.38f, 0.30f, 0.40f);
        var bulb = new Color(0.95f, 0.55f, 0.18f);
        var main = MeshKit.Curve(Vector3.down * 0.2f, Vector3.up, 4.5f, Vector3.up, 0f, 4);
        k.Tube(main, Taper(main.Count, 0.22f, 0.1f, 0.4f), 6, stalk);
        int n = k.lod ? 3 : 6;
        for (int i = 0; i < n; i++)
        {
            var from = main[Mathf.Clamp(2 + i % 3, 0, main.Count - 1)];
            var tip = Branch(k, from, Dir(i * 360f / n + k.R(-15f, 15f), 0.7f), k.R(1.2f, 2.4f), 0.06f, stalk, 0.6f, 4);
            k.Blob(tip + Vector3.up * 0.4f, new Vector3(0.5f, 0.65f, 0.5f) * k.R(0.8f, 1.2f), 1, 0.05f, i, Jit(bulb, k.R(), 0.15f), 2f, 0.75f, 0.4f, false);
        }
    }

    // ============================================================================================
    // grass
    // ============================================================================================

    static void Grass(MeshKit k, Species s, int v)
    {
        Color root = G(0.36f), tip = G(0.6f);
        switch (s)
        {
            case Species.GrassLawn:
                for (int i = 0; i < 16; i++)
                    k.Blade(Dir(i * 137.5f, 0f) * k.R(0f, 0.3f), Dir(k.R(0f, 360f), 0f), k.R(0.16f, 0.3f), 0.035f, k.R(0.2f, 0.5f), 2, root, tip, 1f);
                break;
            case Species.GrassMeadow:
                for (int i = 0; i < 13; i++)
                    k.Blade(Dir(i * 137.5f, 0f) * k.R(0f, 0.3f), Dir(k.R(0f, 360f), 0f), k.R(0.45f, 0.8f), 0.04f, k.R(0.3f, 0.7f), 3, root, tip, 1f);
                for (int i = 0; i < (v == 0 ? 3 : 2); i++)
                {
                    var at = Dir(i * 120f, 0f) * 0.15f;
                    float h = k.R(0.8f, 1.05f);
                    k.Blade(at, Dir(k.R(0f, 360f), 0f), h, 0.012f, 0.2f, 2, root, tip, 1f);
                    k.Leaf(at + Vector3.up * h * 0.93f, Vector3.up, Dir(k.R(0f, 360f), 0f), 0.1f, 0.035f, LG(0.66f, 0.6f, 0.5f), 1f);
                }
                break;
            case Species.GrassSavanna:
                for (int i = 0; i < 12; i++)
                    k.Blade(Dir(i * 137.5f, 0f) * k.R(0f, 0.25f), Dir(k.R(0f, 360f), 0f), k.R(0.9f, 1.5f), 0.035f, k.R(0.4f, 0.8f), 3, G(0.42f), G(0.66f), 1f);
                for (int i = 0; i < 4; i++)
                {
                    var at = Dir(i * 90f, 0f) * 0.1f;
                    float h = k.R(1.4f, 1.8f);
                    k.Blade(at, Dir(k.R(0f, 360f), 0f), h, 0.012f, 0.3f, 2, G(0.5f), G(0.6f), 1f);
                    k.Leaf(at + Vector3.up * h * 0.9f, Vector3.up, Dir(k.R(0f, 360f), 0f), 0.16f, 0.04f, LG(0.68f, 0.62f, 0.5f), 1f);
                }
                break;
            case Species.GrassTussock:
                for (int i = 0; i < 22; i++)
                    k.Blade(Dir(i * 137.5f, 0f) * k.R(0f, 0.08f), Dir(i * 137.5f, 0f), k.R(0.35f, 0.6f), 0.03f, k.R(0.7f, 1.0f), 3, G(0.38f), LG(0.66f, 0.62f, 0.52f), 1f);
                break;
            case Species.GrassSedge:
                for (int i = 0; i < 11; i++)
                    k.Blade(Dir(i * 137.5f, 0f) * k.R(0f, 0.2f), Dir(k.R(0f, 360f), 0f), k.R(0.6f, 0.95f), 0.03f, k.R(0.05f, 0.25f), 2, G(0.36f), G(0.52f), 1f);
                for (int i = 0; i < 2; i++)
                    k.Blob(Dir(i * 180f, 0f) * 0.08f + Vector3.up * 0.85f, new Vector3(0.025f, 0.07f, 0.025f), 0, 0.2f, i, new Color(0.25f, 0.18f, 0.12f), 2f);
                break;
            case Species.GrassAlpine:
                k.Blob(Vector3.up * 0.02f, new Vector3(0.18f, 0.07f, 0.18f), 0, 0.3f, v, G(0.42f), 1f);
                for (int i = 0; i < 9; i++)
                    k.Blade(Dir(i * 137.5f, 0f) * k.R(0f, 0.15f), Dir(k.R(0f, 360f), 0f), k.R(0.1f, 0.22f), 0.03f, k.R(0.3f, 0.6f), 2, root, LG(0.62f, 0.6f, 0.5f), 1f);
                break;
            case Species.GrassAlien:
                for (int i = 0; i < 10; i++)
                    k.Blade(Dir(i * 137.5f, 0f) * k.R(0f, 0.25f), Dir(k.R(0f, 360f), 0f), k.R(0.5f, 0.95f), 0.03f, k.R(0.5f, 0.9f), 4, root, tip, 1f, 0f, 1f, 0f, k.R(120f, 260f));
                break;
        }
    }

    // ============================================================================================
    // rocks
    // ============================================================================================

    static Color Strata(float y, float n, Color a, Color b, Color c)
    {
        float band = Mathf.Repeat(y * 2.2f + n * 0.8f, 3f);
        var col = band < 1f ? a : band < 2f ? b : c;
        return Jit(col, n, 0.08f);
    }

    static void Granite(MeshKit k, int v, bool mossy)
    {
        var stone = v == 2 ? new Color(0.56f, 0.52f, 0.48f) : new Color(0.50f, 0.49f, 0.47f);
        var lichen = v == 1 ? new Color(0.72f, 0.56f, 0.26f) : new Color(0.62f, 0.64f, 0.48f);
        var moss = new Color(0.24f, 0.36f, 0.12f);
        int seed = k.rng.Next(1000);
        System.Func<Vector3, Vector3, Color> shade = (d, p) =>
        {
            float n = MeshKit.Noise(d * 3.2f + Vector3.one * seed);
            if (mossy && d.y + (n - 0.5f) * 0.6f > 0.25f) return Jit(MeshKit.Noise(d * 8f) > 0.5f ? moss : moss * 1.25f, n, 0.12f);
            if (!mossy && n > 0.66f) return Jit(lichen, MeshKit.Noise(d * 9f), 0.1f);
            var c = Jit(stone, MeshKit.Noise(d * 7f + Vector3.one * seed), 0.1f);
            return d.y < -0.2f ? c * 0.8f : c;
        };
        k.Blob(new Vector3(0f, 0.45f, 0f), new Vector3(1.3f, 0.95f, 1.1f), 1, 0.24f, seed, stone, 0f, 0f, 0.05f, true, Quaternion.Euler(0f, k.R(0f, 360f), k.R(-8f, 8f)), shade, -0.5f);
        if (v == 2 || mossy)
        {
            k.Blob(new Vector3(1.2f, 0.2f, 0.5f), new Vector3(0.7f, 0.5f, 0.6f), 1, 0.25f, seed + 3, stone, 0f, 0f, 0.05f, true, null, shade, -0.5f);
            if (!k.lod) k.Blob(new Vector3(-0.9f, 0.1f, -0.8f), new Vector3(0.45f, 0.3f, 0.4f), 0, 0.25f, seed + 5, stone, 0f, 0f, 0.05f, true, null, shade, -0.5f);
        }
    }

    static void Sandstone(MeshKit k, int v)
    {
        Color a = new Color(0.66f, 0.38f, 0.25f), b = new Color(0.74f, 0.54f, 0.33f), c = new Color(0.80f, 0.68f, 0.52f);
        int seed = k.rng.Next(1000);
        var r = v == 0 ? new Vector3(1.6f, 1.1f, 1.3f) : new Vector3(1.1f, 1.6f, 1f);
        k.Blob(new Vector3(0f, r.y * 0.45f, 0f), r, 1, 0.22f, seed, b, 0f, 0f, 0f, true, Quaternion.Euler(0f, k.R(0f, 360f), 0f),
               (d, p) => Strata(p.y, MeshKit.Noise(d * 3f), a, b, c), -0.5f, 0f, 0.6f, 0.28f, 0.75f);
    }

    static void Mesa(MeshKit k)
    {
        Color a = new Color(0.62f, 0.34f, 0.22f), b = new Color(0.72f, 0.50f, 0.30f), c = new Color(0.80f, 0.66f, 0.48f);
        int seed = k.rng.Next(1000);
        k.Blob(new Vector3(0f, 4f, 0f), new Vector3(13f, 9f, 11f), 2, 0.32f, seed, b, 0f, 0f, 0f, true, null,
               (d, p) => d.y > 0.55f ? Jit(new Color(0.58f, 0.44f, 0.30f), MeshKit.Noise(d * 5f), 0.1f) : Strata(p.y * 0.35f, MeshKit.Noise(d * 2f), a, b, c), -0.45f, 0f, 0.7f, 1.6f, 0.62f);
    }

    static void Hoodoo(MeshKit k, int v)
    {
        Color a = new Color(0.72f, 0.42f, 0.28f), b = new Color(0.80f, 0.60f, 0.40f), c = new Color(0.86f, 0.74f, 0.58f);
        int n = v == 0 ? 4 : 5;
        float y = 0f;
        for (int i = 0; i < n; i++)
        {
            float r = Mathf.Lerp(1.1f, 0.55f, i / (float)(n - 1)) * k.R(0.85f, 1.1f);
            float h = k.R(1.1f, 1.6f);
            k.Blob(new Vector3(k.R(-0.15f, 0.15f), y + h * 0.5f, k.R(-0.15f, 0.15f)), new Vector3(r, h * 0.65f, r), 1, 0.2f, k.rng.Next(1000), b, 0f, 0f, 0f, true, null,
                   (d, p) => Strata((y + p.y), MeshKit.Noise(d * 3f), a, b, c), -2f, 0f, 0.5f, 0.25f);
            y += h * 0.85f;
        }
        k.Blob(new Vector3(0f, y + 0.25f, 0f), new Vector3(1.05f, 0.4f, 0.95f), 1, 0.25f, k.rng.Next(1000), new Color(0.40f, 0.32f, 0.28f), 0f);
    }

    static void Basalt(MeshKit k, int v)
    {
        var c = new Color(0.22f, 0.22f, 0.23f);
        float r = 0.42f;
        int rings = v == 0 ? 2 : 1;
        var cells = new List<Vector2> { Vector2.zero };
        for (int ring = 1; ring <= rings; ring++)
            for (int s = 0; s < 6 * ring; s++)
            {
                float a = s / (6f * ring) * Mathf.PI * 2f;
                cells.Add(new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * ring * r * 1.75f);
            }
        foreach (var cl in cells)
        {
            if (k.lod && k.R() < 0.4f) continue;
            float dist = cl.magnitude / (rings * r * 1.75f + 0.01f);
            float h = (v == 0 ? Mathf.Lerp(3.2f, 0.6f, dist) : k.R(3f, 6.5f)) * k.R(0.75f, 1.2f);
            k.Prism(new Vector3(cl.x, -0.4f, cl.y), Vector3.up, 6, r, h, Jit(c, k.R(), 0.12f), 0f, 0f, 0.1f, 0f, new Color(0.30f, 0.30f, 0.29f), 0f, k.R(-0.15f, 0.15f));
        }
    }

    static void Limestone(MeshKit k, int v)
    {
        var c = new Color(0.78f, 0.76f, 0.70f);
        int seed = k.rng.Next(1000);
        System.Func<Vector3, Vector3, Color> shade = (d, p) => MeshKit.Noise(d * 9f + Vector3.one * seed) > 0.68f ? new Color(0.52f, 0.50f, 0.46f) : Jit(c, MeshKit.Noise(d * 4f), 0.08f);
        if (v == 0)
            k.Blob(new Vector3(0f, 0.4f, 0f), new Vector3(1.4f, 0.9f, 1.2f), 1, 0.32f, seed, c, 0f, 0f, 0f, true, Quaternion.Euler(0f, k.R(0f, 360f), 0f), shade, -0.5f);
        else
            for (int i = 0; i < 3; i++)
                k.Blob(new Vector3(k.R(-0.3f, 0.3f), 0.1f + i * 0.38f, k.R(-0.3f, 0.3f)), new Vector3(1.4f - i * 0.3f, 0.22f, 1.1f - i * 0.2f), 1, 0.2f, seed + i, c, 0f, 0f, 0f, true, Quaternion.Euler(0f, k.R(0f, 360f), 0f), shade);
    }

    static void Slate(MeshKit k, int v)
    {
        var c = v == 0 ? new Color(0.33f, 0.35f, 0.38f) : new Color(0.40f, 0.37f, 0.33f);
        int n = k.lod ? 3 : (v == 0 ? 5 : 8);
        for (int i = 0; i < n; i++)
        {
            var rot = Quaternion.Euler(k.R(-30f, 30f), k.R(0f, 360f), k.R(10f, 35f));
            var p = Dir(k.R(0f, 360f), 0f) * k.R(0f, 0.9f) + Vector3.up * k.R(0f, 0.4f);
            float s = v == 0 ? 1f : 0.6f;
            k.Blob(p, new Vector3(0.9f, 0.07f, 0.6f) * s * k.R(0.7f, 1.2f), 0, 0.15f, i, Jit(c, k.R(), 0.12f), 0f, 0f, 0.15f, true, rot);
        }
    }

    static void Scree(MeshKit k, int v)
    {
        int n = k.lod ? 8 : (v == 0 ? 28 : 40);
        var a = new Color(0.48f, 0.46f, 0.43f); var b = new Color(0.40f, 0.36f, 0.32f);
        for (int i = 0; i < n; i++)
        {
            float rr = v == 0 ? k.R(0.1f, 0.32f) : k.R(0.05f, 0.13f);
            var p = Dir(i * 137.5f, 0f) * Mathf.Sqrt(k.R()) * 2.2f + Vector3.up * rr * 0.2f;
            k.Blob(p, new Vector3(rr, rr * 0.6f, rr * 0.85f), 0, 0.25f, i, Jit(k.R() < 0.5f ? a : b, k.R(), 0.15f), 0f, 0f, 0f, true, Quaternion.Euler(0f, k.R(0f, 360f), 0f));
        }
    }

    static void RiverStones(MeshKit k)
    {
        Color[] cs = { new Color(0.45f, 0.44f, 0.42f), new Color(0.50f, 0.40f, 0.32f), new Color(0.55f, 0.36f, 0.26f), new Color(0.66f, 0.64f, 0.60f), new Color(0.30f, 0.30f, 0.31f) };
        for (int i = 0; i < 9; i++)
        {
            float rr = k.R(0.18f, 0.55f);
            var p = Dir(i * 137.5f, 0f) * k.R(0f, 1.6f) + Vector3.up * rr * 0.15f;
            k.Blob(p, new Vector3(rr, rr * 0.42f, rr * 0.75f), 1, 0.05f, i, cs[i % cs.Length], 0f, 0f, 0.35f, false, Quaternion.Euler(0f, k.R(0f, 360f), 0f));
        }
    }

    static void Obsidian(MeshKit k, int v)
    {
        var c = new Color(0.05f, 0.05f, 0.06f);
        int n = k.lod ? 3 : (v == 0 ? 6 : 4);
        for (int i = 0; i < n; i++)
        {
            var d = (Vector3.up * 1.6f + Dir(k.R(0f, 360f), 0f) * k.R(0.3f, 1.3f)).normalized;
            k.Prism(Dir(i * 137.5f, 0f) * k.R(0f, 0.7f) + Vector3.down * 0.3f, d, k.R() < 0.5f ? 3 : 4, k.R(0.15f, 0.35f), k.R(0.6f, 1.8f) * (v == 0 ? 1f : 0.6f), c, k.R(0f, 6f), k.R(0.2f, 0.5f), 1f, 0f, new Color(0.08f, 0.07f, 0.1f));
        }
        k.Blob(new Vector3(0f, 0.2f, 0f), new Vector3(0.8f, 0.5f, 0.7f), 0, 0.45f, v, c, 0f, 0f, 1f, true, null, null, -0.4f);
    }

    static void LavaRock(MeshKit k, int v)
    {
        var c = new Color(0.22f, 0.14f, 0.11f);
        int seed = k.rng.Next(1000);
        bool hot = v == 1;
        k.Blob(new Vector3(0f, 0.4f, 0f), new Vector3(1.3f, 0.85f, 1.1f), 1, 0.42f, seed, c, 0f, 0f, 0.05f, true, Quaternion.Euler(0f, k.R(0f, 360f), 0f),
               (d, p) =>
               {
                   float n = MeshKit.Noise(d * 7f + Vector3.one * seed);
                   if (hot && n > 0.7f && d.y < 0.4f) return new Color(1f, 0.42f, 0.08f);
                   return n < 0.3f ? new Color(0.10f, 0.07f, 0.06f) : Jit(c, n, 0.15f);
               }, -0.5f);
        if (hot)
        {
            // glow: re-flag the orange faces as emissive
            for (int i = 0; i < k.c.Count; i++) if (k.c[i].r > 0.9f) { var u = k.uv[i]; u.y = 0.9f; k.uv[i] = u; }
        }
    }

    static void IceBoulder(MeshKit k, int v)
    {
        var c = new Color(0.72f, 0.84f, 0.95f);
        k.Blob(new Vector3(0f, 0.5f, 0f), v == 0 ? new Vector3(1.4f, 1f, 1.2f) : new Vector3(1f, 1.5f, 0.9f), 1, 0.35f, k.rng.Next(1000), c, 0f, 0f, 0.85f, true,
               Quaternion.Euler(k.R(-10f, 10f), k.R(0f, 360f), 0f), (d, p) => Jit(d.y > 0.4f ? new Color(0.92f, 0.95f, 0.98f) : c, MeshKit.Noise(d * 5f), 0.08f), -0.5f);
    }

    static void Serac(MeshKit k)
    {
        var c = new Color(0.70f, 0.83f, 0.95f);
        int n = k.lod ? 2 : 4;
        for (int i = 0; i < n; i++)
        {
            var d = (Vector3.up * 3f + Dir(k.R(0f, 360f), 0f)).normalized;
            k.Prism(Dir(i * 100f, 0f) * k.R(0.5f, 1.6f) + Vector3.down * 0.5f, d, k.R() < 0.5f ? 4 : 5, k.R(0.8f, 1.5f), k.R(3.5f, 8f), Jit(c, k.R(), 0.08f), k.R(0f, 6f), k.R(0.5f, 1.8f), 0.85f, 0f, new Color(0.92f, 0.96f, 1f), 0f, k.R(-0.6f, 0.6f));
        }
    }

    static void DarkBoulder(MeshKit k, int v)
    {
        var c = v == 0 ? new Color(0.34f, 0.33f, 0.32f) : new Color(0.42f, 0.38f, 0.34f);
        int seed = k.rng.Next(1000);
        k.Blob(new Vector3(0f, 0.4f, 0f), new Vector3(1.3f, 0.9f, 1.2f), 1, 0.36f, seed, c, 0f, 0f, 0f, true, Quaternion.Euler(0f, k.R(0f, 360f), 0f),
               (d, p) => Jit(d.y > 0.45f ? c * 1.25f : c, MeshKit.Noise(d * 6f + Vector3.one * seed), 0.12f), -0.5f);
    }

    static void AlienArch(MeshKit k)
    {
        var a = new Color(0.46f, 0.34f, 0.52f); var b = new Color(0.62f, 0.44f, 0.40f);
        int n = k.lod ? 7 : 13;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)(n - 1);
            float ang = t * Mathf.PI;
            var p = new Vector3(Mathf.Cos(ang) * 7f, Mathf.Sin(ang) * 8f, 0f);
            float r = Mathf.Lerp(2.2f, 1.1f, Mathf.Sin(ang));
            k.Blob(p, new Vector3(r, r * 1.1f, r * 0.9f), 1, 0.25f, i, a, 0f, 0f, 0.1f, true, null, (d, q) => Strata((p + q).y * 0.6f, MeshKit.Noise(d * 3f), a, b, a * 1.2f));
        }
    }

    static void AlienSpire(MeshKit k)
    {
        var a = new Color(0.32f, 0.28f, 0.40f); var b = new Color(0.58f, 0.44f, 0.34f);
        int n = k.lod ? 4 : 8;
        float y = 0f;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)n;
            float r = Mathf.Lerp(1.8f, 0.35f, t);
            var p = new Vector3(Mathf.Cos(t * 7f) * 0.8f * (1f - t), y + r * 0.6f, Mathf.Sin(t * 7f) * 0.8f * (1f - t));
            k.Blob(p, new Vector3(r, r * 1.3f, r), 1, 0.3f, i, a, 0f, 0f, 0.15f, true, null, (d, q) => Jit(i % 2 == 0 ? a : b, MeshKit.Noise(d * 4f), 0.12f));
            y += r * 1.5f;
        }
        k.Blob(new Vector3(0f, y + 0.3f, 0f), Vector3.one * 0.4f, 1, 0f, 3, new Color(0.4f, 1f, 0.8f), 0f, 1f, 0.6f, false);
    }

    static void MetalNodules(MeshKit k)
    {
        Color[] cs = { new Color(0.55f, 0.56f, 0.60f), new Color(0.48f, 0.40f, 0.32f), new Color(0.62f, 0.52f, 0.36f) };
        for (int i = 0; i < 7; i++)
        {
            float rr = k.R(0.3f, 0.9f);
            k.Blob(Dir(i * 137.5f, 0f) * k.R(0f, 1.5f) + Vector3.up * rr * 0.2f, new Vector3(rr, rr * 0.8f, rr), 1, 0.08f, i, cs[i % cs.Length], 0f, 0f, 1f, false);
        }
    }

    // ============================================================================================
    // sea (Battlefield/Sealife reads colour as a tint; swaying ones are 1 unit tall)
    // ============================================================================================

    static void SeaKelp(MeshKit k, int v)
    {
        // a giant-kelp stipe: a thin strip to the top with blades every ~6% up it, each with a float at its
        // base, and a few long blades trailing at the top (the canopy). 1 unit tall, ~0.5 wide.
        int stipes = v == 0 ? 1 : 2;
        for (int s = 0; s < stipes; s++)
        {
            var root = s == 0 ? Vector3.zero : new Vector3(0.12f, 0f, 0.05f);
            float h = s == 0 ? 1f : 0.82f;
            k.Blade(root, Vector3.right, h, 0.025f, 0.05f, 10, G(0.8f), G(0.95f), 2f);
            int n = k.lod ? 6 : 15;
            for (int i = 1; i < n; i++)
            {
                float y = i / (float)n * h;
                var side = Dir(i * 137.5f + s * 50f, 0f);
                var at = root + Vector3.up * y;
                var dir = (side * 0.5f + Vector3.up).normalized;
                k.Leaf(at, dir, Vector3.Cross(side, Vector3.up), 0.07f + 0.02f * Mathf.Sin(y * 3f), 0.11f, G(Mathf.Lerp(0.9f, 1.1f, y)), 2f);
                if (!k.lod) k.Blob(at, new Vector3(0.012f, 0.008f, 0.012f), 0, 0f, i, G(1.15f), 2f);
            }
            for (int i = 0; i < 3; i++)
                k.Leaf(root + Vector3.up * h * 0.98f, (Dir(i * 120f, 0f) + Vector3.up * 0.2f).normalized, Vector3.up, 0.16f, 0.08f, G(1.1f), 2f);
        }
    }

    static void SeaGrass(MeshKit k, int v)
    {
        int n = v == 0 ? 12 : 18;
        for (int i = 0; i < n; i++)
            k.Blade(Dir(i * 137.5f, 0f) * k.R(0f, 0.25f), Dir(k.R(0f, 360f), 0f), k.R(0.6f, 1f), 0.05f, k.R(0.1f, 0.4f), 3, G(0.75f), G(1.15f), 2f);
    }

    static readonly Color[] CoralA = { new Color(0.88f, 0.55f, 0.35f), new Color(0.62f, 0.36f, 0.72f) };
    static readonly Color[] CoralB = { new Color(0.98f, 0.82f, 0.62f), new Color(0.88f, 0.64f, 0.95f) };

    static void CoralBranching(MeshKit k, int v)
    {
        Color a = CoralA[v], b = CoralB[v];
        void Grow(Vector3 from, Vector3 dir, float len, float r, int depth)
        {
            var pts = MeshKit.Curve(from, dir, len, Vector3.up, 0.5f, 3);
            k.Tube(pts, Taper(pts.Count, r, r * 0.7f), 5, a, 0f, 0f, (t, s) => Color.Lerp(a, b, depth / 3f + t * 0.33f));
            if (depth >= (k.lod ? 1 : 3)) return;
            var tip = pts[pts.Count - 1];
            for (int i = 0; i < 2; i++)
                Grow(tip, (dir + Dir(k.R(0f, 360f), 0f) * 0.7f).normalized, len * 0.7f, r * 0.7f, depth + 1);
        }
        int n = 5;
        for (int i = 0; i < n; i++) Grow(Vector3.down * 0.05f, Dir(i * 72f + k.R(0f, 30f), 1.1f), 0.32f, 0.05f, 0);
    }

    static void CoralBrain(MeshKit k, int v)
    {
        var a = v == 0 ? new Color(0.78f, 0.72f, 0.42f) : new Color(0.88f, 0.52f, 0.46f);
        k.Blob(new Vector3(0f, 0.12f, 0f), new Vector3(0.6f, 0.45f, 0.6f), 2, 0.08f, v, a, 0f, 0f, 0.1f, false, null,
               (d, p) => Mathf.Sin(d.x * 22f + MeshKit.Noise(d * 4f) * 9f + d.z * 11f) > 0.35f ? a * 0.68f : a, -0.3f);
    }

    static void CoralTable(MeshKit k)
    {
        var a = new Color(0.55f, 0.62f, 0.52f);
        k.Tube(new List<Vector3> { Vector3.down * 0.05f, Vector3.up * 0.5f }, new[] { 0.12f, 0.07f }, 6, a * 0.8f);
        k.Disc(Vector3.up * 0.52f, Vector3.up, 0.95f, 14, a, 0f, 0f, 0f, 0.12f, new Color(0.72f, 0.82f, 0.86f));
        k.Disc(Vector3.up * 0.5f, Vector3.down, 0.9f, 14, a * 0.6f, 0f);
    }

    static void SeaFan(MeshKit k, int v)
    {
        var c = v == 0 ? new Color(0.62f, 0.22f, 0.52f) : new Color(0.92f, 0.38f, 0.20f);
        // a flat fan in the XY plane: a short trunk, branches fanning, each splitting
        void Fan(Vector3 from, float ang, float len, float r, int depth)
        {
            var dir = new Vector3(Mathf.Sin(ang), Mathf.Cos(ang), 0f);
            var to = from + dir * len;
            k.Tube(new List<Vector3> { from, to }, new[] { r, r * 0.75f }, 3, Jit(c, k.R(), 0.1f), 0f, 0f, null, false);
            if (depth >= (k.lod ? 2 : 4)) return;
            Fan(to, ang - 0.32f, len * 0.78f, r * 0.75f, depth + 1);
            Fan(to, ang + 0.32f, len * 0.78f, r * 0.75f, depth + 1);
        }
        k.Tube(new List<Vector3> { Vector3.down * 0.05f, Vector3.up * 0.12f }, new[] { 0.04f, 0.03f }, 4, c * 0.7f);
        for (int i = -1; i <= 1; i++) Fan(Vector3.up * 0.12f, i * 0.45f, 0.28f, 0.018f, 0);
    }

    static void Anemone(MeshKit k, int v)
    {
        var body = v == 0 ? new Color(0.72f, 0.35f, 0.42f) : new Color(0.42f, 0.62f, 0.35f);
        var tip = v == 0 ? new Color(0.98f, 0.62f, 0.88f) : new Color(0.98f, 0.70f, 0.35f);
        k.Tube(new List<Vector3> { Vector3.down * 0.05f, Vector3.up * 0.18f }, new[] { 0.14f, 0.16f }, 8, body);
        int n = k.lod ? 10 : 26;
        for (int i = 0; i < n; i++)
        {
            var d = Dir(i * 137.5f, 0f);
            k.Blade(Vector3.up * 0.18f + d * k.R(0.02f, 0.13f), d, k.R(0.35f, 0.55f), 0.022f, k.R(0.5f, 0.9f), 4, body, tip, 2f);
        }
    }

    static void Sponge(MeshKit k, int v)
    {
        // 0 orange barrels, 1 yellow tube cluster, 2 a purple vase
        var c = v == 0 ? new Color(0.95f, 0.55f, 0.18f) : v == 1 ? new Color(0.92f, 0.84f, 0.30f) : new Color(0.52f, 0.26f, 0.62f);
        if (v == 2) { k.Tier(Vector3.down * 0.05f, 0.18f, 0.48f, 0.95f, 12, 0.03f, c * 0.8f, c, 0f); return; }
        int n = v == 0 ? 3 : 6;
        for (int i = 0; i < n; i++)
        {
            var at = Dir(i * 137.5f, 0f) * (i == 0 ? 0f : k.R(0.15f, 0.35f));
            float h = (v == 0 ? 0.8f : 0.6f) * k.R(0.6f, 1.1f);
            float r = v == 0 ? k.R(0.14f, 0.22f) : k.R(0.06f, 0.1f);
            k.Tier(at + Vector3.down * 0.05f, r, r * 1.15f, h, 9, 0.04f, c * 0.75f, c, 0f);
            k.Disc(at + Vector3.up * (h * 0.85f), Vector3.up, r * 0.95f, 9, c * 0.3f, 0f);
        }
    }

    static void GlowFrond(MeshKit k, int v)
    {
        // a feathery luminous frond: a central spine with leaflets up both sides
        k.Blade(Vector3.zero, Vector3.right, 1f, 0.02f, 0.1f, 8, G(0.7f), G(1f), 2f);
        int n = k.lod ? 6 : 16;
        for (int i = 1; i < n; i++)
        {
            float y = i / (float)n;
            for (int s = -1; s <= 1; s += 2)
            {
                var side = Quaternion.Euler(0f, v * 40f + i * 23f, 0f) * new Vector3(s, 0f, 0f);
                k.Leaf(Vector3.up * y, (side + Vector3.up * 1.2f).normalized, Vector3.forward, 0.12f * (1.1f - y * 0.6f), 0.035f, G(Mathf.Lerp(0.8f, 1.1f, y)), 2f);
            }
        }
    }
}
