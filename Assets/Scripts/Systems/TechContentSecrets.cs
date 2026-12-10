using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// SECRET TECHNOLOGIES (tech tree v2 phase A5, 2026-12-10 — docs/tech-tree-v2.md "Secret techs v2: discovery")
//
// The owner: "secret techs should have question marks or something, or they should only appear once the
// player has discovered them in the unique way they are meant to be discovered" and "maybe the discovery
// of the tech would give clues as to what the tech does and what is required to unlock it".
//
// So every secret is DISCOVERED IN STAGES (TechDiscovery keeps the state, per faction):
//   Unknown    — nothing shown.
//   Rumour     — a "?" node (SecretMode.Mystery only) with a cryptic line, and a hint where to look next.
//   Fragment   — still a "?", now with the KIND of technology (its glyph as the "?"'s badge) and ONE of
//                the things it still needs.
//   Understood — the real node. A Research secret is then revealed and researched like any tech (its
//                prerequisites are ordinary techs, so it hangs off the normal tree); an Instant secret is
//                granted on the spot — it is standalone, the discovery WAS the research.
// SecretMode.Hidden secrets skip the "?" entirely: nothing shows (and nothing is announced) until Understood.
//
// Discovery points come from CLUES. A clue is an event key (fired by a game system — "ruins:synod",
// "derelict:BlackHole", "deep:IcePlanet", "kill:species:3" — or a polled state — "tech:PH_SENS3",
// "species:3", "contact:3", "colony:VolcanicPlanet"); TechDiscovery lists the whole vocabulary. Each clue
// gives `points`, up to `times` times. Rumour at 1 point, Fragment at fragmentAt, Understood at understoodAt
// AND every STEP met (a step = any one of its clue keys completed, i.e. landed `times` times). The NATIVE
// species of a secret earns double points and usually has a shortcut through a step (its own "species:N"
// clue), so a race can understand in two finds what another race reaches only by a harder road.
//
// Nothing here depends on ores (OreGenerator.Enabled is false): every step has at least one ore-free key,
// and every step can be met by every species (the audit checks both). Civ-tech clues ("tech:CR_MEMORY")
// name the A4 species techs by their planned ids; until those exist the clue simply never lands, and the
// secret is still reachable through its other keys.
//
// Append-only rules: ids are saved (researched / revealed sets and the discovery state, keyed by id and
// clue KEY), so never rename an id or a clue key; adding clues or steps is safe for old saves.
// ============================================================================================
public enum SecretUnlock { Research, Instant }
public enum SecretStage { Unknown, Rumour, Fragment, Understood }

public sealed class SecretClue
{
    public string key;
    public int points, times;
    public string found;     // the journal line when it lands ("The ruins hum when the tide is in.")
    public string hint;      // the cryptic pointer shown before it lands (null = never hinted)
    // Parsed once (TechDiscovery.Parse): what kind of key, and its argument.
    public int kind = -1;
    public string arg;
    public int argInt;
}

public sealed class SecretStep
{
    public string label;
    public string[] anyOf;
}

public sealed class SecretDef
{
    public string id;
    public SecretUnlock unlock;
    public SecretMode show;          // Mystery = "?" at Rumour / Fragment; Hidden = nothing until Understood
    public int fragmentAt, understoodAt;
    public int native = -1;          // the species that learns it at double points (and rivals of it study it)
    public int ring = 3;             // layout depth on the tree when it has no visible prerequisite
    public string kind;              // Fragment: "a sensor technology"
    public string rumour;            // Rumour: the cryptic line
    public string nativeRumour;      // the native species' Rumour line (null = rumour)
    public string lore;              // Understood: the flavour that announces it
    public string insightId;         // once researched / granted: this much insight into another tech
    public float insightAmount;
    public readonly List<SecretClue> clues = new List<SecretClue>();
    public readonly List<SecretStep> steps = new List<SecretStep>();
    readonly Dictionary<string, int> index = new Dictionary<string, int>();

    public SecretDef Clue(string key, int points, int times, string found, string hint = null)
    {
        if (string.IsNullOrEmpty(key) || index.ContainsKey(key)) return this;
        index[key] = clues.Count;
        clues.Add(new SecretClue { key = key, points = Mathf.Max(0, points), times = Mathf.Max(1, times), found = found, hint = hint });
        return this;
    }

    public SecretDef Step(string label, params string[] anyOf)
    {
        steps.Add(new SecretStep { label = label, anyOf = anyOf ?? new string[0] });
        return this;
    }

    public SecretDef Insight(string techId, float amount) { insightId = techId; insightAmount = amount; return this; }
    public SecretDef Ring(int r) { ring = Mathf.Max(1, r); return this; }

    /// The clue with this key (-1 = none).
    public int IndexOf(string key) => key != null && index.TryGetValue(key, out int i) ? i : -1;
}

public static class TechContentSecrets
{
    static List<SecretDef> defs;
    static Dictionary<string, SecretDef> byId;

    public static IReadOnlyList<SecretDef> Defs { get { Ensure(); return defs; } }
    public static SecretDef Get(string id) { Ensure(); return id != null && byId.TryGetValue(id, out var d) ? d : null; }

    static void Ensure()
    {
        if (defs != null) return;
        defs = new List<SecretDef>();
        byId = new Dictionary<string, SecretDef>();
        BuildDefs();
        foreach (var d in defs) { byId[d.id] = d; foreach (var c in d.clues) TechDiscovery.Parse(c); }
    }

    static SecretDef Def(string id, SecretUnlock unlock, SecretMode show, int fragmentAt, int understoodAt, int native,
                         string kind, string rumour, string nativeRumour, string lore)
    {
        var d = new SecretDef
        {
            id = id, unlock = unlock, show = show, fragmentAt = Mathf.Max(1, fragmentAt), understoodAt = Mathf.Max(1, understoodAt),
            native = native, kind = kind, rumour = rumour, nativeRumour = nativeRumour, lore = lore,
        };
        defs.Add(d);
        // A secret a rival people studies (its native species) can reach the player second-hand: a rumour
        // once you have met them (rival:), and salvage from their wrecks once they know it (salvage:).
        if (native >= 0)
        {
            d.Clue("rival:" + id, 1, 1, "Your envoys overheard a rival people boasting of it.",
                   "Another people may learn it before you do — listen to them.");
            d.Clue("salvage:" + id, 1, 2, "Wreckage of a rival who knew it carried a working piece of it.",
                   "Ships of those who know it carry it into battle.");
        }
        return d;
    }

    // ---------------------------------------------------------------------------------------------
    // THE TECH NODES. Same N(...) shape as TechContent, so tools/tech-icons-preview.mjs and the audit read them.
    // ---------------------------------------------------------------------------------------------
    static Tech N(string id, string name, TechBranch br, int tier, int cost, string[] pre, string desc, string unlock = null)
    {
        var t = new Tech(id, name, br, tier, cost, Mathf.Max(1, tier), pre, desc);
        t.unlockNote = unlock;
        return t;
    }

    static Tech InPool(this Tech t, ResearchPool p) { t.poolOverride = (int)p; return t; }

    static Tech Secret(this Tech t, SecretMode mode, string anchor)
    {
        t.hiddenMode = mode;
        t.discoveryKey = "secret:" + t.id;
        t.anchor = anchor;
        var d = Get(t.id);
        if (d != null) t.mysteryHint = d.rumour;
        return t;
    }

    public static void AddTo(List<Tech> all)
    {
        Tech t;
        // ---- The Vael (AncientClues): a chain of three ----
        t = N("SEC_VAEL_GLASS", "Vael Glass Optics", TechBranch.Hidden, 2, 220, new[] { "PH_SENS2" },
            "Lenses of a glass that is not glass: it focuses light that has not arrived yet.",
            "+1 Sensors step (sensor range) and +10% survey speed.").InPool(ResearchPool.Physics).Secret(SecretMode.Mystery, TechConstellation.SensorsScience);
        t.sensorRange = 0.2f; t.surveySpeed = 0.10f; all.Add(t);
        t = N("SEC_THRESHOLD", "The Threshold Engine", TechBranch.Hidden, 3, 420, new[] { "PH_FTL_JUMP" },
            "The Vael's door, built as a drive: a charge that opens onto the far side before it has finished opening.",
            "-15% FTL charge time and +10% ship range.").InPool(ResearchPool.Physics).Secret(SecretMode.Mystery, TechConstellation.Ftl);
        t.ftlChargeCut = 0.15f; t.rangeMult = 0.10f; all.Add(t);
        t = N("SEC_VAEL_HEART", "Heart of the Vael", TechBranch.Hidden, 3, 480, null,
            "What the Vael carried at the centre of every ship: not an engine, a way of arranging a crew around one.",
            "+1 Fleet Logistics level (support capacity and designer interior space).").InPool(ResearchPool.Physics).Secret(SecretMode.Hidden, TechConstellation.AncientsSecrets);
        t.fleetLogistics = 1; all.Add(t);

        // ---- Derelicts: where they died says what they knew ----
        t = N("SEC_HORIZON", "Event Horizon Mechanics", TechBranch.Hidden, 3, 360, new[] { "E3" },
            "Clocks that run slow near a black hole agree with each other. Learn why, and a drive can borrow the slope.",
            "+8% ship range. Once researched: 50% of Gravitic Drive already understood.").InPool(ResearchPool.Physics).Secret(SecretMode.Mystery, TechConstellation.Propulsion);
        t.rangeMult = 0.08f; all.Add(t);
        t = N("SEC_CORONA", "Corona Shielding", TechBranch.Hidden, 3, 300, new[] { "PH_SHIELD1" },
            "A hull that lived inside a star's corona for ten thousand years, and the trick of turning that heat into power.",
            "Solar Arrays produce 25% more.").InPool(ResearchPool.Physics).Secret(SecretMode.Mystery, TechConstellation.EnergyShields);
        t.buildingBoost = (SurfaceBuildingType.SolarArray, 1.25f); all.Add(t);
        t = N("SEC_SILENCE", "Silent Running", TechBranch.Hidden, 2, 280, new[] { "PH_SENS2" },
            "How the dead ship drank every ping aimed at it — and how a fleet can run quiet and far.",
            "+5% ship range. Once researched: 50% of Phase Cloaking already understood (and revealed).").InPool(ResearchPool.Physics).Secret(SecretMode.Mystery, TechConstellation.SensorsScience);
        t.rangeMult = 0.05f; all.Add(t);
        t = N("SEC_LONGDARK", "Long Dark Navigation", TechBranch.Hidden, 2, 200, null,
            "Charts of the space between stars, kept by something that had stopped needing stars to steer by.",
            "+10% ship range and +5% survey speed.").InPool(ResearchPool.Physics).Secret(SecretMode.Hidden, TechConstellation.Propulsion);
        t.rangeMult = 0.10f; t.surveySpeed = 0.05f; all.Add(t);

        // ---- The precursor ruins: each civilisation whispers to the people most like it ----
        t = N("SEC_CHOIR", "Songs of the Sunken Choir", TechBranch.Hidden, 2, 240, new[] { "S2" },
            "An ocean people who navigated by song. Their surveys were sung, and the songs still carry.",
            "+15% survey speed. Tidal Generators produce 25% more.").InPool(ResearchPool.Society).Secret(SecretMode.Mystery, TechConstellation.SensorsScience);
        t.surveySpeed = 0.15f; t.buildingBoost = (SurfaceBuildingType.TidalGenerator, 1.25f); all.Add(t);
        t = N("SEC_ASHEN", "Furnaces of the Ashen Court", TechBranch.Hidden, 2, 260, new[] { "I2" },
            "The furnace aristocracy's slag patterns: refining that leaves almost nothing behind.",
            "+8% ore yield. Magma Forges produce 25% more.").InPool(ResearchPool.Engineering).Secret(SecretMode.Mystery, TechConstellation.IndustryYards);
        t.oreYield = 0.08f; t.buildingBoost = (SurfaceBuildingType.MagmaForge, 1.25f); all.Add(t);
        t = N("SEC_SYNOD", "Pale Synod Cryostasis", TechBranch.Hidden, 2, 260, new[] { "SO_INSTITUTE" },
            "The cold archivists slept for millennia between questions. Their stasis cells keep a mind — or a laboratory — exactly where it was.",
            "+1 research capacity per research centre. Deep Archives produce 25% more.").InPool(ResearchPool.Society).Secret(SecretMode.Mystery, TechConstellation.CitiesAdmin);
        t.researchCap = 1; t.buildingBoost = (SurfaceBuildingType.DeepArchive, 1.25f); all.Add(t);
        t = N("SEC_LATTICE", "Lattice Kings' Geometry", TechBranch.Hidden, 3, 340, new[] { "HID_CRYSTAL" },
            "Crystal minds that built by growing: the geometry wastes nothing and needs no scaffolding.",
            "-4% build cost and -4% build time.").InPool(ResearchPool.Physics).Secret(SecretMode.Hidden, TechConstellation.IndustryYards);
        t.buildCostCut = 0.04f; t.buildTimeCut = 0.04f; all.Add(t);
        t = N("SEC_IRON", "Iron Prophets' Automata", TechBranch.Hidden, 3, 300, new[] { "I3" },
            "The machine cult's builders never stopped working. Teach one to work a slipway and it never will either.",
            "+1 build power on every shipyard.").InPool(ResearchPool.Engineering).Secret(SecretMode.Mystery, TechConstellation.IndustryYards);
        t.shipyardPower = 1; all.Add(t);
        t = N("SEC_BUILDERS", "First Builders' Toolkit", TechBranch.Hidden, 3, 380, new[] { "X2" },
            "The oldest tools in the galaxy, and they still work: survey stakes, a world-plane, a level that reads gravity.",
            "+6 terraform ceiling, +15% terraform speed. Arcologies produce 20% more.").InPool(ResearchPool.Society).Secret(SecretMode.Mystery, TechConstellation.Terraforming);
        t.terraCeiling = 6f; t.terraSpeed = 0.15f; t.buildingBoost = (SurfaceBuildingType.Arcology, 1.20f); all.Add(t);

        // ---- Anomalies ----
        t = N("SEC_MONOLITH", "Monolith Resonance", TechBranch.Hidden, 2, 260, null,
            "Two monoliths, light-years apart, answer each other. Put a receiver between them and it hears everything.",
            "+1 Sensors step (sensor range) and +5% survey speed.").InPool(ResearchPool.Physics).Secret(SecretMode.Mystery, TechConstellation.SensorsScience);
        t.sensorRange = 0.2f; t.surveySpeed = 0.05f; all.Add(t);
        t = N("SEC_SIGNAL", "The Signal", TechBranch.Hidden, 3, 300, new[] { "PH_SENS2" },
            "A repeating pattern, decoded: a way of talking that loses nothing over distance.",
            "Connected cities share 5% more, and +1 Sensors step (sensor range).").InPool(ResearchPool.Physics).Secret(SecretMode.Mystery, TechConstellation.Logistics);
        t.shareBonus = 0.05f; t.sensorRange = 0.2f; all.Add(t);
        t = N("SEC_BLOOM", "Bloom Biology", TechBranch.Hidden, 2, 240, new[] { "AG_IRRIGATION" },
            "The glowing bloom's chemistry: it grows on bare rock and makes the rock want to grow things.",
            "+6% population growth. Once researched: 50% of Living Armor already understood (and revealed).").InPool(ResearchPool.Society).Secret(SecretMode.Mystery, TechConstellation.ExpansionLife);
        t.popGrowth = 0.06f; all.Add(t);
        t = N("SEC_COMET", "Cometary Chemistry", TechBranch.Hidden, 2, 200, null,
            "What the comets carried from the edge of the system: ices that seed an atmosphere, and clean water.",
            "+10% terraform speed and -10% drinking-water need.").InPool(ResearchPool.Society).Secret(SecretMode.Hidden, TechConstellation.Terraforming);
        t.terraSpeed = 0.10f; t.waterNeedCut = 0.10f; all.Add(t);
        t = N("SEC_QUAKE", "Seismic Forecasting", TechBranch.Hidden, 2, 160, null,
            "Your seismographs learned the warning signs. Crews evacuate and brace before the ground moves.",
            "Earthquakes do half the damage on your worlds.").InPool(ResearchPool.Society).Secret(SecretMode.Hidden, TechConstellation.CitiesAdmin);
        t.quakeDamageCut = 0.5f; all.Add(t);
        t = N("SEC_BURIED", "Buried Architecture", TechBranch.Hidden, 2, 220, null,
            "Foundations under foundations: re-surveys keep finding the same buried plan, and it builds faster than yours.",
            "-5% build time.").InPool(ResearchPool.Engineering).Secret(SecretMode.Hidden, TechConstellation.IndustryYards);
        t.buildTimeCut = 0.05f; all.Add(t);
    }

    // ---------------------------------------------------------------------------------------------
    // THE DISCOVERY ROUTES. Species: 0 Terrans, 1 Aquarii, 2 Pyrothians, 3 Cryithn, 4 Sylvans.
    // ---------------------------------------------------------------------------------------------
    static void BuildDefs()
    {
        const SecretUnlock R = SecretUnlock.Research, I = SecretUnlock.Instant;
        const SecretMode M = SecretMode.Mystery, H = SecretMode.Hidden;

        // 1. VAEL GLASS — the first link of the Vael chain. Cryithn grow crystal lenses: they read it unaided.
        Def("SEC_VAEL_GLASS", R, M, 2, 3, 3, "a sensor technology",
            "A shard of something that was not glass.",
            "A shard of something that was not glass — your lens-grinders say it was grown, not cast, the way you grow yours.",
            "The Vael saw through their glass to things that had not happened yet. Now so can you.")
            .Clue("vaelcount:1", 1, 1, "A recovered Vael fragment was written on something that is not glass.",
                  "Listen for the Vael: their voices lie on far worlds and in old derelicts.")
            .Clue("derelict:vael", 1, 1, "The Vael derelict's viewports still focus light that isn't there.",
                  "A Vael derelict still has its windows.")
            .Clue("vaelcount:3", 1, 1, "Three Vael voices now, and each describes the same lens.",
                  "More Vael voices will describe it.")
            .Clue("deep:scope", 1, 1, "A science ship's Survey Scopes, aimed through a shard, saw further than they should.",
                  "Look through it the way your science ships look at worlds.")
            .Clue("tech:CR_LENS", 1, 1, "Your crystal-lens grinders recognised the cut at once.",
                  "A people who grow lenses of crystal would know this cut.")
            .Clue("species:3", 0, 1, "Cryithn eyes read the glass as easily as ice.")
            .Step("Look through it with a science ship's Survey Scopes (a deep survey by a ship carrying them) — the Cryithn need no scopes",
                  "deep:scope", "species:3");

        // 2. THE THRESHOLD — a chain: one particular Vael voice, the glass to see it with, and a door to stand at.
        Def("SEC_THRESHOLD", R, M, 2, 4, -1, "an FTL technology",
            "A door described as if it were a road.", null,
            "The Threshold was never a place. It was a way of arriving. Your drives can open it now.")
            .Clue("vael:6", 2, 1, "The Vael voice called 'The Threshold' describes a door woven into the fabric of things.",
                  "One Vael voice speaks of a door.")
            .Clue("stage:SEC_VAEL_GLASS:3", 1, 1, "Through Vael glass, the door's frame can be seen.",
                  "You would need Vael eyes to see the frame.")
            .Clue("insys:blackhole", 1, 1, "Near the black hole, the fragment's geometry finally makes sense.",
                  "Take a ship where light falls inward.")
            .Clue("gate", 1, 1, "Your wormhole gate hums the fragment's opening note.",
                  "Or open a door of your own.")
            .Clue("tech:PH_FTL_WORM", 1, 1, "Wormhole theory supplies the missing term.")
            .Step("Recover the Vael voice called 'The Threshold'", "vael:6")
            .Step("Understand Vael Glass Optics", "stage:SEC_VAEL_GLASS:3")
            .Step("Stand at a door: a ship in a black-hole system, a wormhole gate of your own, or Wormhole Generators",
                  "insys:blackhole", "gate", "tech:PH_FTL_WORM");

        // 3. HEART OF THE VAEL — hidden; the end of the chain. Granted outright.
        Def("SEC_VAEL_HEART", I, H, 3, 5, -1, "a precursor technology",
            "Something at the centre of every Vael ship.", null,
            "Five voices and a door: together they describe the heart the Vael built every ship around.")
            .Clue("vaelcount:5", 3, 1, "Five Vael voices, and every one of them begins at the same centre.")
            .Clue("stage:SEC_THRESHOLD:3", 1, 1, "Past the Threshold, the heart's purpose is obvious.")
            .Clue("derelict:vael", 1, 1, "The Vael derelict's empty core has the shape of the heart.")
            .Clue("vaelcount:7", 1, 1, "Seven voices; the heart is in all of them.")
            .Step("Recover five Vael voices", "vaelcount:5")
            .Step("Understand the Threshold Engine", "stage:SEC_THRESHOLD:3");

        // 4. EVENT HORIZON — location: a black hole. Galaxies without one go round by gravity wells.
        Def("SEC_HORIZON", R, M, 2, 4, -1, "a propulsion technology",
            "Light bends near the old wreck. So does time.", null,
            "Time runs slow at the edge of a black hole, and the slope can be borrowed.")
            .Insight("PH_THR_GRAV", 0.5f)
            .Clue("derelict:BlackHole", 3, 1, "The black-hole derelict's clocks run slow, and agree with each other.",
                  "A derelict circles where light falls in.")
            .Clue("insys:blackhole", 1, 1, "Your ship's clock lost a day against home, and nobody can say where.",
                  "Send a ship to a black-hole system.")
            .Clue("deep:GasGiant", 1, 3, "A gas giant's deep survey: its gravity well bends the survey grid.",
                  "Gas giants' deep surveys measure gravity.")
            .Clue("tech:PH_FTL_WORM", 1, 1, "Wormhole theory describes the same bending.")
            .Step("Measure gravity that bends light: the black-hole derelict, a black-hole system, Wormhole Generators, or three gas-giant deep surveys",
                  "derelict:BlackHole", "insys:blackhole", "tech:PH_FTL_WORM", "deep:GasGiant");

        // 5. CORONA — the star-hugging derelict; furnace peoples (Pyrothians) already know the trick.
        Def("SEC_CORONA", R, M, 2, 4, 2, "an energy and shield technology",
            "It survived the star. How?",
            "It survived the star. Your people would have, too — but this hull did it with ceramics, not skin.",
            "The hull survived the corona by turning the heat aside — and into power.")
            .Clue("derelict:StarHugging", 3, 1, "The hull that hugs the star is cool to the touch.",
                  "Something old circles very close to a star.")
            .Clue("colony:VolcanicPlanet", 1, 1, "Your volcanic colony's domes hold the same trick, crudely.",
                  "Living on a furnace world teaches heat.")
            .Clue("deep:VolcanicPlanet", 1, 2, "Lava-field index readings show the same shielding pattern.",
                  "Deep-survey volcanic worlds.")
            .Clue("tech:PH_SHIELD2", 1, 1, "Shield Harmonics suggest how the heat was turned.")
            .Clue("tech:SY_SAIL", 1, 1, "Photon sails already ride the light it shields against.",
                  "A people who sail on starlight would see it at once.")
            .Clue("species:2", 0, 1, "Pyrothians have always known heat can be turned aside.")
            .Step("Study heat survived up close: the star-hugging derelict, a volcanic colony, or the instincts of a furnace people",
                  "derelict:StarHugging", "colony:VolcanicPlanet", "species:2");

        // 6. SILENT RUNNING — what hid: the dead-space derelict, the Umbral ruins, or ancient hulls in battle.
        Def("SEC_SILENCE", R, M, 2, 4, -1, "a sensor technology",
            "No one saw it die out here.", null,
            "It drank every ping aimed at it. A fleet that knows how can run quiet, and far.")
            .Insight("HID_STEALTH", 0.5f)
            .Clue("derelict:DeadSpace", 2, 1, "The dead-space derelict still swallows your sensor pings.",
                  "Something lies dead in the space between the stars.")
            .Clue("ruins:umbral", 2, 1, "The Umbral Dynasty built nothing that could be seen from orbit.",
                  "Some ruins were built to be hidden.")
            .Clue("kill:ownerless", 1, 2, "The ancient hull you destroyed vanished from your sensors a moment before it died.",
                  "Ancient hulls still drift, and still fight.")
            .Clue("debris:HID_ALIEN", 1, 1, "Alien wreckage carries the same dampers.")
            .Clue("tech:PH_SENS3", 1, 1, "Sensors III show you exactly what you had been missing.")
            .Step("Find what hid: the dead-space derelict, the Umbral ruins, or an ancient hull destroyed in battle",
                  "derelict:DeadSpace", "ruins:umbral", "kill:ownerless");

        // 7. LONG DARK — hidden; the far-out derelict, or lonely rocks far from any sun.
        Def("SEC_LONGDARK", I, H, 2, 4, -1, "a navigation technology",
            "Charts of the dark between the stars.", null,
            "The far-out derelict's charts steer by nothing at all. Your navigators can now, too.")
            .Clue("derelict:FarOut", 2, 1, "The far-out derelict navigated by stars that have since moved.")
            .Clue("deep:Asteroid", 1, 2, "A lonely asteroid's deep survey: old starlight, kept like a chart.")
            .Clue("deep:BarrenPlanet", 1, 2, "A barren world far from its sun keeps the same chart in its rocks.")
            .Step("Navigate where no star helps: the far-out derelict, or two deep surveys of asteroids",
                  "derelict:FarOut", "deep:Asteroid");

        // 8. SUNKEN CHOIR — Aquarii sing it; others must settle the sea or meet a people who still do.
        Def("SEC_CHOIR", R, M, 2, 4, 1, "a survey technology",
            "The ruins hum when the tide is in.",
            "The ruins hum when the tide is in — in a key your own people still sing to their young.",
            "The Choir surveyed by song. Your ships sing now, and the worlds answer.")
            .Clue("ruins:choir", 2, 1, "The Sunken Choir's ruins hum when the tide is in.",
                  "Ruins hum somewhere near water.")
            .Clue("ruins:choir@OceanPlanet", 1, 1, "On an ocean world the Choir's song carries for kilometres.")
            .Clue("deep:OceanPlanet", 1, 2, "An ocean world's deep index readings repeat in a rhythm.",
                  "Deep-survey ocean worlds, and listen.")
            .Clue("colony:OceanPlanet", 1, 1, "Your ocean colonists hear it in the surf.",
                  "Settle a world of water.")
            .Clue("contact:1", 1, 1, "The Aquarii hum the same melody to their young.",
                  "Another people may know the tune.")
            .Clue("tech:AQ_SONAR", 1, 1, "Your echo-location arrays sing it back.")
            .Clue("species:1", 0, 1, "The Choir's songs are in a key the Aquarii still sing.")
            .Step("Hear the Choir: their ruins, or two ocean worlds' deep surveys", "ruins:choir", "deep:OceanPlanet")
            .Step("Learn to sing it: be Aquarii, meet the Aquarii, or settle an ocean world", "species:1", "contact:1", "colony:OceanPlanet");

        // 9. ASHEN COURT — Pyrothians; real heat is the price of entry for everyone else.
        Def("SEC_ASHEN", R, M, 2, 4, 2, "an industry technology",
            "The slag here is warmer than it should be.",
            "The slag here is warmer than it should be — your smiths know that warmth. It is a forge rite.",
            "The Court's furnaces leave almost nothing behind. Neither will yours.")
            .Clue("ruins:ashen", 2, 1, "The Ashen Court's slag is warmer than it should be.",
                  "Somewhere a ruined court still burns.")
            .Clue("ruins:ashen@VolcanicPlanet", 1, 1, "On a volcanic world the Court's furnaces still draw from the mantle.")
            .Clue("deep:VolcanicPlanet", 1, 2, "Volcanic deep surveys show channels no lava cut.",
                  "Deep-survey volcanic worlds.")
            .Clue("quake:any", 1, 2, "The quake opened a vent; your engineers saw the Court's design in it.",
                  "When your ground shakes, watch what the heat does.")
            .Clue("colony:VolcanicPlanet", 1, 1, "Your volcanic colony's furnaces run hotter for the Court's patterns.")
            .Clue("building:MagmaForge", 1, 1, "Your Magma Forge runs hotter with the Court's slag patterns.")
            .Clue("tech:PY_FORGE", 1, 1, "The Deep Forge Rites are the Court's rites, half-remembered.")
            .Clue("species:2", 0, 1, "Pyrothian smiths recognise a forge rite when they see one.")
            .Step("Find the Ashen Court: their ruins, or two volcanic worlds' deep surveys", "ruins:ashen", "deep:VolcanicPlanet")
            .Step("Work real heat: an earthquake on your world, a Magma Forge, a volcanic colony — or be Pyrothian",
                  "quake:any", "building:MagmaForge", "colony:VolcanicPlanet", "species:2");

        // 10. PALE SYNOD — only a Cryithn understands it at once; others need the Cryithn AND three frozen worlds.
        Def("SEC_SYNOD", R, M, 2, 5, 3, "a science technology",
            "Someone left the lights on. Ten thousand years ago.",
            "Someone left the lights on, ten thousand years ago — and your elders remember sleeping like that.",
            "The Synod slept between questions. Your laboratories can now hold a problem still while you sleep.")
            .Clue("ruins:synod", 2, 1, "The Pale Synod's halls are cold, and the lights still work.",
                  "Someone's ruins are still lit.")
            .Clue("ruins:synod@IcePlanet", 1, 1, "On a frozen world the Synod's stasis cells are still sealed.")
            .Clue("deep:IcePlanet", 1, 3, "Something stirs in the deep index readings of frozen worlds…",
                  "Something stirs in the deep index readings of frozen worlds…")
            .Clue("building:DeepArchive", 2, 1, "Your Deep Archive answers the Synod's records in kind.")
            .Clue("tech:CR_MEMORY", 1, 1, "Ancestral Memory fills the gaps in the Synod's records.")
            .Clue("contact:3", 1, 1, "The Cryithn speak of the Synod as distant kin.",
                  "The Cryithn may know these sleepers.")
            .Clue("kill:species:3", 1, 2, "Cryithn wrecks carry stasis cells built to the Synod's pattern.",
                  "Cryithn ships carry the Synod's stasis cells — in peace, or in wreckage.")
            .Clue("schematics:2", 1, 1, "Two precursor schematics describe the Synod's method.")
            .Clue("species:3", 0, 1, "Cryithn memory reaches back to the Synod's long sleep.")
            .Step("Find the Pale Synod: their ruins, or three frozen worlds' deep surveys", "ruins:synod", "deep:IcePlanet")
            .Step("Learn cryostasis from those who live it: be Cryithn, meet them, take it from their wrecks, or recover two schematics",
                  "species:3", "contact:3", "kill:species:3", "schematics:2")
            .Step("Read three frozen worlds deeply — the Cryithn need not", "species:3", "deep:IcePlanet");

        // 11. LATTICE KINGS — hidden, and it builds on another secret (Crystalline Armor).
        Def("SEC_LATTICE", R, H, 2, 4, -1, "a construction technology",
            "Crystal minds that built by growing.", null,
            "Crystalline Armor was only the Lattice Kings' simplest shape. Their geometry builds anything.")
            .Clue("ruins:lattice", 2, 1, "The Lattice Kings' palaces were grown, not built.")
            .Clue("tech:HID_CRYSTAL", 1, 1, "Crystalline Armor grows in the Lattice Kings' geometry.")
            .Clue("poi:Monolith", 1, 2, "The monolith's surface is a Lattice tiling, too fine to see.")
            .Clue("poi:Unidentified Ore", 1, 1, "The unidentified ore grows in the same lattice.")
            .Clue("building:ResonanceSpire", 1, 1, "Your Resonance Spire rings in the Lattice's key.")
            .Step("Research Crystalline Armor", "tech:HID_CRYSTAL")
            .Step("Find the geometry: the Lattice Kings' ruins, a monolith, or an unidentified ore", "ruins:lattice", "poi:Monolith", "poi:Unidentified Ore");

        // 12. IRON PROPHETS — combat and wrecks: the automata still fight.
        Def("SEC_IRON", R, M, 2, 4, -1, "a shipyard technology",
            "The statues are all facing the same way.", null,
            "The Prophets' automata never stopped working. Now they work your slipways.")
            .Clue("ruins:iron", 2, 1, "The Iron Prophets' statues all face the same way — toward their shipyards.",
                  "Iron statues stand somewhere, facing one way.")
            .Clue("kill:ownerless", 1, 2, "The ancient hull you destroyed fought on without a crew.",
                  "Ancient hulls fight without crews. Destroy one.")
            .Clue("debris:any", 1, 1, "Studied wreckage held a gear train that was trying to repair itself.",
                  "Study the wreckage after a battle.")
            .Clue("tech:EN_FOUNDRY", 1, 1, "Your Orbital Foundry's automation finally keeps up with the statues' designs.")
            .Clue("tech:TR_COMMAND", 1, 1, "Integrated Command speaks the automata's protocol.")
            .Step("Meet the automata: the Iron Prophets' ruins, or two ancient hulls destroyed", "ruins:iron", "kill:ownerless")
            .Step("Put one to work: study battle wreckage, or research the Orbital Foundry Complex", "debris:any", "tech:EN_FOUNDRY");

        // 13. FIRST BUILDERS — Terrans are tool-makers: an Arcology stands in for the second ruin.
        Def("SEC_BUILDERS", R, M, 2, 5, 0, "a terraforming technology",
            "The tools fit no hand you know.",
            "The tools fit no hand you know — but your engineers have already worked out how to hold them.",
            "The First Builders' tools still work. Your terraformers carry them now.")
            .Clue("ruins:builders", 2, 2, "The First Builders' tools fit no hand you know.",
                  "The oldest ruins hold tools.")
            .Clue("terraform", 1, 1, "Your terraformers found First Builder survey stakes already in the ground.",
                  "Reshape a world and see who shaped it first.")
            .Clue("colonies:5", 1, 1, "Five worlds settled, and on each a Builders' cornerstone.",
                  "Settle widely.")
            .Clue("poi:Cache", 1, 2, "The buried cache held tools that fit no hand you know.",
                  "Buried caches hold old tools.")
            .Clue("schematics:1", 1, 1, "A precursor schematic is drawn on a Builders' world-plane.")
            .Clue("building:Arcology", 1, 1, "Your Arcology's foundations match a Builders' plan.")
            .Clue("tech:TR_ARCO", 1, 1, "Vertical Cities are the Builders' cities, stood on end.")
            .Clue("species:0", 0, 1, "Terrans are tool-makers; the toolkit makes sense in their hands.")
            .Step("Recover the tools: two First Builders ruins, two buried caches, or (Terrans) an Arcology to try them in",
                  "ruins:builders", "poi:Cache", "building:Arcology")
            .Step("Reshape a world: run a terraforming project", "terraform");

        // 14. MONOLITH — standalone: two monoliths answer each other. Granted when understood.
        Def("SEC_MONOLITH", I, M, 2, 4, -1, "a sensor technology",
            "It is perfectly smooth, and it is listening.", null,
            "Two monoliths, light-years apart, answer each other. Your receivers sit between them now.")
            .Clue("poi:Monolith", 2, 2, "The black monolith is perfectly smooth, and it is listening.",
                  "Black monoliths stand on some worlds. Study one — then another.")
            .Clue("deep:scope", 1, 1, "Your science ship's scopes caught a monolith answering.")
            .Clue("building:ResonanceSpire", 1, 1, "Your Resonance Spire hums back at the monolith.")
            .Step("Study two monoliths", "poi:Monolith");

        // 15. THE SIGNAL — counting down; someone else must have heard it.
        Def("SEC_SIGNAL", R, M, 2, 4, -1, "a communications technology",
            "A repeating pattern. It is counting down.", null,
            "The pattern was a way of talking that loses nothing over distance. Your cities use it now.")
            .Clue("poi:Signal", 2, 1, "A repeating pattern, traced to one spot. It is counting down.",
                  "A signal repeats somewhere on a surface.")
            .Clue("poi:Probe", 1, 1, "The crashed probe was listening on the same frequency.",
                  "A crashed probe may have heard it too.")
            .Clue("contact:any", 1, 1, "Your first contact sent the same pattern back.",
                  "Meet another people, and see what they answer.")
            .Clue("tech:PH_SENS3", 1, 1, "Sensors III resolve a second layer in it.")
            .Step("Trace it: a repeating signal or a crashed probe", "poi:Signal", "poi:Probe")
            .Step("Hear it answered: meet another people, or research Sensors III", "contact:any", "tech:PH_SENS3");

        // 16. BLOOM — Sylvans take the bloom as kin.
        Def("SEC_BLOOM", R, M, 2, 4, 4, "a biology technology",
            "Something is growing on the rocks.",
            "Something is growing on the rocks — and your groves lean toward it.",
            "The bloom makes bare rock want to grow things. So will your colonies.")
            .Insight("HID_LIVING", 0.5f)
            .Clue("poi:Bloom", 2, 1, "Something glowing is growing on the rocks.",
                  "Something glows on a world's surface.")
            .Clue("poi:Cavern", 1, 2, "A cavern's underground sea glows with the same organisms.",
                  "Under the surface, in the caverns, something glows.")
            .Clue("terraform", 1, 1, "The bloom spreads wherever you terraform.")
            .Clue("tech:X14", 1, 1, "Directed Ecopoiesis gives you the vocabulary for it.")
            .Clue("building:SunGrove", 1, 1, "Your Sun Groves take the bloom as kin.")
            .Clue("tech:SY_CANOPY", 1, 1, "Canopy Engineering already grows the same way.")
            .Clue("species:4", 0, 1, "Sylvans recognise a living thing that feeds on light.")
            .Step("Find it growing: a bioluminescent bloom, or two glowing caverns", "poi:Bloom", "poi:Cavern")
            .Step("Grow something yourself: a terraforming project, Directed Ecopoiesis — or be Sylvan", "terraform", "tech:X14", "species:4");

        // 17. COMETS — hidden; catch them. Aquarii track comets as their ancestors tracked tides.
        Def("SEC_COMET", I, H, 2, 4, 1, "a terraforming technology",
            "The comets carry something from the edge of the system.", null,
            "Cometary ices seed an atmosphere and fill a reservoir. Your terraformers have learned the recipe.")
            .Clue("comet:Technology", 2, 1, "The comet carried lost technology — and a recipe in its ice.")
            .Clue("comet:any", 1, 3, "Another comet caught; its ices match the last.")
            .Clue("tech:X7", 1, 1, "Cometary Redirection puts the ice where you want it.")
            .Step("Catch comets: one carrying technology, or three of any kind", "comet:Technology", "comet:any");

        // 18. QUAKES — hidden; survive them. Pyrothians live on shaking ground.
        Def("SEC_QUAKE", I, H, 2, 3, 2, "a civic technology",
            "The ground has a rhythm.", null,
            "Your seismographs learned the warning signs. Crews brace before the ground moves.")
            .Clue("quake:any", 1, 3, "Your seismographs caught the quake this time.")
            .Clue("quake:Major", 1, 1, "A major quake, measured from its first tremor to its last.")
            .Clue("tech:PY_VENT", 1, 1, "Vent Mining has already mapped your faults.")
            .Clue("species:2", 0, 1, "Pyrothians have always lived on shaking ground.")
            .Step("Survive earthquakes on your worlds: a major one, or three of any size (Pyrothians: fewer)", "quake:Major", "quake:any", "species:2");

        // 19. BURIED ARCHITECTURE — hidden; three re-survey finds (the doc's rule). Cryithn burrowers see it in two.
        Def("SEC_BURIED", I, H, 2, 4, 3, "a construction technology",
            "Foundations under foundations.", null,
            "Re-surveys kept finding the same buried plan. Your builders use it now.")
            .Clue("poi:Re-survey find", 1, 3, "A re-survey found foundations under the foundations.")
            .Clue("poi:Laboratory", 1, 1, "The ruined laboratory was built on the same buried plan.")
            .Clue("tech:CR_BURROW", 1, 1, "Burrow Cities dig straight into the buried plan.")
            .Clue("species:3", 0, 1, "Cryithn burrowers know a buried plan when they dig into one.")
            .Step("Excavate three re-survey finds — the Cryithn see the plan sooner", "poi:Re-survey find", "species:3");

        // ---- The seven older hidden techs (TechContent.Hidden), folded into the same stages. Their old reveal
        // rules still work (the "revealed:" clue follows TechManager.IsRevealed); the clues below add the
        // rumours on the way, and a second, discovery route where the doc asked for one.
        Def("HID_CRYSTAL", R, M, 2, 4, 3, "an armour technology",
            "Ore that grows back.",
            "Ore that grows back — the way your people grow lenses.",
            "Lattice armour grown, not forged.")
            .Clue("poi:Unidentified Ore", 2, 1, "The unidentified ore grows back where it was cut.",
                  "An unidentified ore lies on some world.")
            .Clue("tech:EN_ARMOR3", 1, 1, "Ablative plate scars strangely under shield fire.",
                  "Ablative armour, under fire, behaves oddly.")
            .Clue("tech:PH_SHIELD2", 1, 1, "Shield Harmonics make some plates sing.",
                  "Shield Harmonics might explain it.")
            .Clue("deep:IcePlanet", 1, 1, "Ice-world crystal grows in lattices the deep survey can read.")
            .Clue("revealed:HID_CRYSTAL", 99, 1, "Your scientists put the pieces together.")
            .Clue("species:3", 0, 1, "Cryithn know crystal that grows.");
        Def("HID_LIVING", R, M, 2, 4, 4, "an armour technology",
            "Your ecologists keep visiting the armourers.",
            "Your ecologists keep visiting the armourers — the groves have opinions about hulls.",
            "A hull skin that heals itself.")
            .Clue("tech:X14", 1, 1, "Directed Ecopoiesis grows tissue that seals itself.",
                  "Ecologists may know how a skin heals.")
            .Clue("tech:EN_ARMOR3", 1, 1, "Ablative Armor needs something that grows back.",
                  "Armourers want a plate that grows back.")
            .Clue("stage:SEC_BLOOM:3", 2, 1, "Bloom Biology describes a skin that grows over rock.")
            .Clue("building:MotherTree", 1, 1, "The Mother Tree's bark closes over every wound.")
            .Clue("revealed:HID_LIVING", 99, 1, "Your ecologists and armourers compared notes.");
        Def("HID_LUMEN", R, M, 2, 4, -1, "a shield technology",
            "Light that refuses to leave the hull.", null,
            "Hulls built around their own shield emitters.")
            .Clue("tech:PH_SHIELD1", 1, 1, "Deflector fields hold a little light.", "Shields and energy weapons converge somewhere.")
            .Clue("tech:PH_SHIELD2", 1, 1, "Shield Harmonics hold more.")
            .Clue("tech:PH_LASER2", 1, 1, "Focused Lasers leak into the shield.")
            .Clue("tech:PH_ION", 1, 1, "Ion Cannons charge the hull itself.")
            .Clue("tech:PH_PWR_FUSION", 1, 1, "Fusion Reactors could feed it all.")
            .Clue("revealed:HID_LUMEN", 99, 1, "Your heavy shield and energy research converged.");
        Def("HID_MONOLITH", R, H, 1, 1, -1, "an armour technology",
            "Slab armour fit for a dreadnought.", null,
            "Dreadnought-style slab armour that any capital hull can carry.")
            .Clue("own:Dreadnought", 1, 1, "You built a dreadnought.")
            .Clue("revealed:HID_MONOLITH", 99, 1, "You built a dreadnought.");
        Def("HID_STEALTH", R, M, 2, 4, -1, "a cloaking technology",
            "If they can be seen, they can be unseen.", null,
            "If your sensors can see that far, you can learn not to be seen.")
            .Clue("tech:PH_SENS3", 1, 1, "Sensors III notice how sensors can be fooled.", "Better sensors notice how they can be fooled.")
            .Clue("stage:SEC_SILENCE:3", 3, 1, "Silent Running is half of it.")
            .Clue("revealed:HID_STEALTH", 99, 1, "Your deep sensors noticed how they could be fooled.");
        Def("HID_ZPELINK", R, H, 1, 1, -1, "a power technology",
            "One vacuum well, shared.", null,
            "Reactors that share one vacuum well across a fleet.")
            .Clue("tech:PH_PWR_ZPE", 1, 1, "Zero point research suggested a link.")
            .Clue("revealed:HID_ZPELINK", 99, 1, "Zero point research suggested a link.");
        Def("HID_ALIEN", R, M, 2, 9, -1, "a weapons technology",
            "Their guns are not like ours.", null,
            "Parts reverse-engineered from another species' wreckage.")
            .Clue("kill:alien", 1, 1, "You destroyed a ship of another kind. Its guns were not like ours.",
                  "Study the wreckage of another species' ship.")
            .Clue("debris:any", 1, 1, "Debris studied — a start.")
            .Clue("revealed:HID_ALIEN", 99, 1, "Studied from alien debris.");
    }
}
