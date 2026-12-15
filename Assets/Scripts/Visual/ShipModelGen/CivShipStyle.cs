using UnityEngine;

// ============================================================================================
// CIV SHIP STYLE — how each of the 5 civilizations turns the same layout into its own hull (§7.2)
//
// Data, not code: the generator reads these numbers and nothing per-civ is hard-wired elsewhere except
// stage 5's decoration recipes (picked by `decoration`). Optional overrides in
// Resources/ship-styles.json, keyed by civ folder name, only the named fields change (same
// FromJsonOverwrite pattern as RaceVfx):
//
//     { "Pyrothian": { "jag": 0.7, "greebleDensity": 0.9 } }
//
// v3 hard-surface hull (docs/ship-design-v3.md §1, 2026-12-10): `step` = how much each superstructure
// level rises toward the middle (ShipHullLevels), `finish` = the bevel profile (HullFinish: 1 Angular,
// 2 Smooth, 3 Plated, 4 Faceted, 5 Organic), greebleDensity = ShipGreebleKit's chance per bare cell.
// LEGACY (the v2 swell hull, unused since v3, kept so old ship-styles.json overrides still parse):
// profile, steps, blur, jag, wobble, bias, bulk, falloff, keelRatio, rim, heightScale, flat.
// ============================================================================================
[System.Serializable]
public class CivShipStyle
{
    public string name = "Terran";
    public int decoration;               // 0 Terran, 1 Aquarii, 2 Pyrothian, 3 Cryithn, 4 Sylvan
    public int profile = 0, steps = 3;
    public int blur = 0;
    public float jag = 0f, wobble = 0f, bias = 0f;
    public float bulk = 0.6f, falloff = 1.3f, keelRatio = 0.55f, rim = 0.2f, heightScale = 0.85f;
    public bool flat = false;
    public float step = 0.22f;           // v3: height of one superstructure level
    public int finish = 1;               // v3: HullFinish id
    public float greebleDensity = 0.5f;
    public int segments = 10;
    public float armourLift = 1f;
    public int panel = 0;                // panel texture pattern
    public Color hull = new Color(0.66f, 0.68f, 0.72f);
    public Color accent = new Color(0.16f, 0.40f, 0.86f);
    public Color emissive = new Color(0.55f, 0.80f, 1f);
    public float smoothness = 0.45f, metallic = 0.35f;

    [System.Serializable]
    class Table { public CivShipStyle Terran, Aquarii, Pyrothian, Cryithn, Sylvan; }

    static CivShipStyle[] styles;

    /// Main thread (Resources). Index as UnitModelLibrary.CivIndex: 0 Terran … 4 Sylvan.
    public static CivShipStyle For(int civ)
    {
        if (styles == null) Reload();
        return styles[Mathf.Clamp(civ, 0, styles.Length - 1)];
    }

    public static void Reload()
    {
        var t = Defaults();
        var asset = Resources.Load<TextAsset>("ship-styles");
        if (asset != null)
        {
            try { JsonUtility.FromJsonOverwrite(asset.text, t); }
            catch (System.Exception e)
            {
                Debug.LogWarning("[CivShipStyle] Could not read Resources/ship-styles.json (" + e.Message + "). Using the built-in styles.");
                t = Defaults();
            }
            Resources.UnloadAsset(asset);
        }
        var d = Defaults();
        styles = new[] { t.Terran ?? d.Terran, t.Aquarii ?? d.Aquarii, t.Pyrothian ?? d.Pyrothian, t.Cryithn ?? d.Cryithn, t.Sylvan ?? d.Sylvan };
        for (int i = 0; i < styles.Length; i++) styles[i].decoration = i;
    }

    // Colours (2026-12-14): hull / accent / emissive come from RacePalette (Data/RacePalette.cs), the one per-race
    // colour table the stations, the HUD and the codex read too. Terran, Aquarii and Pyrothian values are the
    // ones written here before; the Cryithn hull is icier and the Sylvan livery bark instead of violet.
    static Table Defaults() => new Table
    {
        // Clean engineering: terraced decks, bevelled edges, box greebles, a cobalt dorsal stripe.
        Terran = new CivShipStyle
        {
            name = "Terran", profile = 1, steps = 3, blur = 0, bias = 0f, bulk = 0.6f, falloff = 1.3f, keelRatio = 0.55f,
            rim = 0.22f, heightScale = 0.85f, flat = false, greebleDensity = 1f, step = 0.22f, finish = HullFinish.Angular, segments = 10, armourLift = 1f, panel = 0,
            hull = RacePalette.For(0).hull, accent = RacePalette.For(0).accent, emissive = RacePalette.For(0).emissive,
            smoothness = 0.45f, metallic = 0.4f,
        },
        // Living hulls: a smoothed, swelling whale-body, dorsal and ventral fins, droplet domes.
        Aquarii = new CivShipStyle
        {
            name = "Aquarii", profile = 0, steps = 0, blur = 2, wobble = 0.12f, bias = -0.15f, bulk = 0.95f, falloff = 1.6f,
            keelRatio = 0.85f, rim = 0.10f, heightScale = 0.7f, flat = false, greebleDensity = 0.25f, step = 0.15f, finish = HullFinish.Smooth, segments = 12,
            armourLift = 0.6f, panel = 1,
            hull = RacePalette.For(1).hull, accent = RacePalette.For(1).accent, emissive = RacePalette.For(1).emissive,
            smoothness = 0.7f, metallic = 0.1f,
        },
        // Lava: a jagged, dark, stepped hull with spikes on the rim and glowing seams.
        Pyrothian = new CivShipStyle
        {
            name = "Pyrothian", profile = 1, steps = 2, blur = 0, jag = 0.55f, bias = 0.05f, bulk = 0.7f, falloff = 1.1f,
            keelRatio = 0.5f, rim = 0.18f, heightScale = 0.95f, flat = true, greebleDensity = 0.8f, step = 0.24f, finish = HullFinish.Plated, segments = 7,
            armourLift = 1f, panel = 2,
            hull = RacePalette.For(2).hull, accent = RacePalette.For(2).accent, emissive = RacePalette.For(2).emissive,
            smoothness = 0.2f, metallic = 0.2f,
        },
        // Crystal: a faceted ridge down the medial axis, shards along the rim, a glowing spine crystal.
        Cryithn = new CivShipStyle
        {
            name = "Cryithn", profile = 2, steps = 0, blur = 0, bias = 0f, bulk = 1.0f, falloff = 2.6f, keelRatio = 0.75f,
            rim = 0.10f, heightScale = 0.75f, flat = true, greebleDensity = 0.35f, step = 0.26f, finish = HullFinish.Faceted, segments = 6, armourLift = 0.9f, panel = 3,
            hull = RacePalette.For(3).hull, accent = RacePalette.For(3).accent, emissive = RacePalette.For(3).emissive,
            smoothness = 0.8f, metallic = 0.25f,
        },
        // Grown: a smooth wobbling hull, rib arches over the deck, leaf fins at the stern.
        Sylvan = new CivShipStyle
        {
            name = "Sylvan", profile = 0, steps = 0, blur = 2, wobble = 0.30f, bias = -0.1f, bulk = 0.75f, falloff = 2.0f,
            keelRatio = 0.7f, rim = 0.14f, heightScale = 0.8f, flat = false, greebleDensity = 0.2f, step = 0.16f, finish = HullFinish.Organic, segments = 10,
            armourLift = 0.7f, panel = 4,
            hull = RacePalette.For(4).hull, accent = RacePalette.For(4).accent, emissive = RacePalette.For(4).emissive,
            smoothness = 0.35f, metallic = 0f,
        },
    };
}
