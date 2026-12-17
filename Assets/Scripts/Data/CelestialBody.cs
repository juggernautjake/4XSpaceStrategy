using System.Collections.Generic;
using UnityEngine;

public class CelestialBody
{
    public int id;                 // stable id for save/load and parent references
    public string name;
    public CelestialBodyType type;
    public ResourceDeposit resources;

    // MASS VALUE, IN EARTHS — 1 is one Earth, and that is the anchor the whole scale hangs off.
    // Terrestrial worlds run 0.6 to 4 to one decimal place; gas giants run 10 to 40 in multiples of five;
    // anything at or below 0.5 that is not orbiting a planet is an asteroid. Set at generation from
    // MassRules; surfaceSize below is DERIVED from it (MassRules.SurfaceSize = mass x 6). This is what
    // the info windows show as the world's size.
    //
    // The DEFAULT only applies to a body nothing has rolled a mass for — a hand-constructed one, or an
    // older save that predates Mass entirely. One Earth: the most ordinary thing a world can be, and the
    // value every threshold in the game is calibrated against.
    public float mass = 1f;

    // Grid/visual size — still the number the whole engine sizes maps, orbits and atmosphere from, but now
    // a function of `mass` (MassRules.SurfaceSize) rather than an independent roll. Kept as its own field so
    // none of the mechanical readers (MapMetrics, OrbitSafety, AtmosphereRules …) had to change.
    public int surfaceSize;
    public PlanetSurface surface;  // low-res grid (the "general" viewer + gameplay)
    public List<CelestialBody> moons = new List<CelestialBody>();

    // Terrain field identity. Both the low-res grid and the high-res detailed map are sampled from
    // this same seed/frequency/params, so the two views ALWAYS match (including live edits).
    public float terrainSeed = 0f;

    // The terrain seed the world was GENERATED with, captured once at generation and never touched
    // after. terrainSeed itself can be rerolled live in the Dev Mode terrain sandbox (Randomize), so
    // this is the only record of the world you started with — it's what "Reset to default" restores.
    public float naturalSeed = 0f;

    // The climate nature gave this world, before any terraforming moved it. Terraforming lerps
    // terrainParams from HERE toward what the species would build for itself (TerraformVisuals), so this
    // has to be the untouched original — once terrainParams starts moving, the origin is gone otherwise.
    public PlanetTerrainGenerator.NoiseParams naturalParams = PlanetTerrainGenerator.NoiseParams.Default;

    // Habitability the last time the surface was actually rebuilt. Regenerating is ~12,000 cells of
    // noise, so it happens per RegenStep of progress rather than per frame.
    [System.NonSerialized] public float lastTerraformRenderHab = -999f;
    public float continentFrequency = 4f;
    public PlanetTerrainGenerator.NoiseParams terrainParams = PlanetTerrainGenerator.NoiseParams.Default;

    // --- Directed remodelling transition (transient render state) ---
    // While a Planetary Remodelling project runs, the surface is dithered from the world's CURRENT type
    // toward remodelToType as remodelT (0..1) rises — so the new world (lava, ocean, ice…) spreads across
    // the old one on the map rather than snapping at completion. NonSerialized: rebuilt from the resumed
    // job on load (the job is saved), and cleared when the project finishes (the world then simply IS the
    // new type, so no dithering is needed).
    [System.NonSerialized] public int remodelToType = -1;   // (CelestialBodyType) ordinal; -1 = no transition
    [System.NonSerialized] public float remodelT = 0f;      // 0..1 transition progress

    public List<PointOfInterest> pointsOfInterest = new List<PointOfInterest>();

    // --- Orbit parameters (authoritative data; the OrbitController reads these) ---
    public float orbitRadius = 10f;     // for planets: distance from star; for moons: distance from planet

    // The orbit radius this body GENERATED with — captured once at generation and never moved by the Dev
    // orbit slider or by terraforming, so Dev Mode's "Reset orbit" (one planet) and "Reset system" (a star)
    // can put it back. 0 = never captured (an old save, or an unusual generation path); reset then leaves
    // the orbit where it is. Persisted, with a load-time backfill from the current radius (see DevReset /
    // GameStateSerializer).
    public float naturalOrbitRadius = 0f;
    public float orbitSpeed = 20f;
    public float orbitPhase = 0f;       // starting angle in degrees
    public int orbitDirection = 1;      // +1 counter-clockwise, -1 clockwise
    public float inclination = 0f;      // orbital tilt in degrees
    public float eccentricity = 0f;     // 0 = circle, up to ~0.6 = ellipse
    public float verticalOffset = 0f;   // lifts the orbit plane up/down
    public float spinSpeed = 0f;        // axial rotation RATE, degrees per second — always positive

    /// Which way the body turns on its axis: +1 prograde (the default and by far the commonest), -1
    /// retrograde. Kept APART from spinSpeed rather than folded into its sign, because everything except
    /// the renderer cares about the rate and not the direction — the dynamo that gives a world its
    /// magnetic field (see RotationRules) is driven by how fast the core is stirred, and a retrograde
    /// world stirs its core exactly as hard as a prograde one. A signed spinSpeed would have made
    /// "turns backwards" and "has no magnetosphere" the same fact, which they are not.
    ///
    /// Distinct from `orbitDirection`, which is which way the body goes AROUND its parent. Venus orbits
    /// prograde and rotates retrograde; they are independent, and the Dev orbit panel exposes both.
    public int rotationDirection = 1;

    /// Which asteroid BELT this body belongs to, or 0 for none.
    ///
    /// A belt is a set of bodies sharing one orbital lane: the same radius and — critically — the same
    /// orbital speed, so they hold their relative positions forever and can never drift into each other
    /// however long the game runs. That is why they may share a lane at all, and it is why OrbitSafety
    /// has to know about this: its whole guarantee is built on giving every body a radius band nobody
    /// else occupies, and a belt is the one case where sharing is correct rather than a collision
    /// waiting to happen.
    public int beltId = 0;

    // NOTE: `showRing` is the ORBIT LINE, not a planetary ring. The planetary ring is `ring` below.
    public bool showRing = true;

    /// This planet's RING (2026-12-17), or null for none. Rolled by RingRules, saved on BodyDTO, drawn by
    /// RingVisual (far) and DebrisRenderer (near), and solid in combat through RockField. Planets only:
    /// moons and belt rocks never carry one.
    public PlanetRing ring;

    // ---- The planet's zoom field (ZoomField.cs) ----
    /// Multiplier on the derived radius, from the Dev window. 1 = a little past the outermost moon.
    public float zoomFieldScale = 1f;
    /// Dev-chosen tint (alpha included); only used once `zoomFieldColorSet`, so a save that predates it
    /// keeps the default rather than loading as transparent black.
    public Color zoomFieldColor = new Color(0.85f, 0.87f, 0.90f, 0.5f);
    public bool zoomFieldColorSet;
    /// Index into ZoomFieldRules.GridNames.
    public int zoomFieldGrid;
    /// The Orbit tab's "show orbital field" toggle. A view setting, not saved.
    [System.NonSerialized] public bool showZoomField;

    // --- Habitability (relative to this body's host star) ---
    public float distanceFromStar = 0f; // absolute distance from the star, in orbit units
    public float habitability = 0f;     // 0..100
    public bool isHabitable = false;    // true if physically inside the Goldilocks zone
    public bool habitabilityLocked = false; // home world's difficulty-set rating won't be recomputed
    /// Why this world is allowed to break the habitable-zone rule (a liquid climate outside the zone,
    /// from its greenhouse or internal heat), or why it is far hotter than its starlight (a runaway
    /// greenhouse inside the zone's inner edge), as WorldConsistency recorded it at generation. Null for
    /// the ordinary case. Runtime only, not saved.
    [System.NonSerialized] public string climateException;

    // --- Concealment (see Visibility.cs) ---
    // WHY the world is not drawn, not merely THAT it isn't. Dev / Cloaked / Undiscovered render
    // identically today; they exist apart so a cloaking tech and an exploration discovery can each undo
    // only their own concealment later without also un-hiding what a developer tucked away.
    //
    // Concealed is not absent: the world keeps orbiting, keeps being ticked, keeps its colony and its
    // units. Only its renderers, colliders and lights are switched off. Never drive this field directly
    // — VisibilityService owns it, because it also has to reach the orbit ring, which lives on a
    // different GameObject.
    public HideReason hideReason = HideReason.None;

    /// The orbit LINE, concealed on its own. Independent of the world so a dev can strip the rings out
    /// of a busy system without hiding anything in it; hiding the world conceals its line as well
    /// (VisibilityService.ReasonForOrbitLine), since a ring drawn around nothing announces what is there.
    public HideReason ringHideReason = HideReason.None;

    // --- Ownership ---
    // TWO STAGES, and they are genuinely different things. See Claim.cs.
    //
    //   CLAIMED  (owner != null)  — the world is legally yours. You surveyed it, you have a ship there,
    //                               and you planted a beacon. It does NOT mean anyone lives there. A
    //                               claim is what lets you terraform a world and keep rivals off it
    //                               while you make it liveable.
    //   SETTLED  (settled)        — people actually live here. Needs the world to be habitable FIRST,
    //                               which for most worlds means terraforming a claim you already hold.
    //
    // `owner` has always meant "claimed" — but nothing recorded the second half, so "is this world
    // colonised" was inferred from side effects like `cities > 0` or a City in `buildings`. Those are
    // consequences of settling, not the fact of it, and inferring a fact from its consequences is how a
    // moon ended up with a free city (see ColonyManager.TickColony).
    public Faction owner;               // null == unclaimed

    /// People live here. Set by settling; never by owning.
    public bool settled = false;

    // Claimed purely by BIRTHRIGHT rather than by going and doing it — THE CRADLE, and only the cradle.
    // Skips the claim CONDITIONS entirely; grants no settlement of its own.
    //
    // The cradle's MOONS used to carry this too, and they no longer do: a species that has just worked
    // out interplanetary flight owns the planet it evolved on, not the rocks above it. Handing those
    // over free made the first real decision in the game — where to go and what it costs — into a thing
    // that had already happened. They are `cradleMoon` instead: fully surveyed, reachable from turn one,
    // and yours the moment you actually go and take them.
    public bool birthrightClaim = false;

    // A moon of the cradle. NOT a claim — see above — but it does carry the one guarantee the birthright
    // used to smuggle in alongside ownership: the world is guaranteed TERRAFORMABLE to livability
    // (GalaxyGenerator.Recompute) (and, while claiming was a player action, needed no tech to claim).
    //
    // Those two are why this flag exists rather than the moons simply losing `birthrightClaim`. Without
    // them a player would look up at their own moons, find one that no amount of terraforming can make
    // liveable and another that wants tech level 5 to plant a beacon on, and the first move in the game
    // would be to leave. The moons stop being free. They do not stop being the obvious first step.
    public bool cradleMoon = false;

    // Shipyard tier on this world (0 = none, 1-5). Building a Shipyard sets it to 1; it can be upgraded
    // to 2 (unlocks Mk II ships) and 3 (unlocks the Terraformer). Higher tiers build ships faster and,
    // above all, grant more BUILD POWER — how many ships this yard can work on at once (see BuildPower).
    public int shipyardLevel = 0;

    // Research centre tier on this world (0 = none, 1-5). Building a Research Centre sets it to 1.
    // Higher tiers grant more RESEARCH CAPACITY — how many technologies can be studied at once, or how
    // big a single project can be (see ResearchCapacity).
    public int researchCenterLevel = 0;

    // --- Exploration / colonization ---
    public bool visited = false;             // a friendly ship has arrived here at least once
    public float explorationProgress = 0f;   // 0..1 survey completion

    // Reveal stages:
    //  * Visited  (a ship has arrived) -> the low-res mini map becomes viewable.
    //  * Surveyed (survey complete)    -> the detailed map, points of interest and full info unlock.
    public bool Visited  => GameMode.DevMode || visited || owner == FactionManager.Player;
    public bool Surveyed => GameMode.DevMode || explorationProgress >= 1f || owner == FactionManager.Player;

    public float claimProgress = 0f;         // 0..1 colonization toward full claim
    public Faction claimingFaction;          // who is colonizing (null if nobody)
    // Population in UNITS of 100,000 people (see Population). A homeworld starts around 10 — a million.
    public int population = 0;

    // Fractional people waiting to become a whole unit. Growth is far slower than one unit per tick, so
    // without this the remainder is discarded every frame and a colony never grows at all — or, as the
    // original code did, is rounded up to a whole unit and grows 100,000 people a second.
    [System.NonSerialized] public float popAccum = 0f;
    public int cities = 0;

    // --- Colony ---
    public List<int> buildings = new List<int>();   // BuildingType ids constructed on this world

    // Structures physically placed on the surface GRID (see SurfaceBuildManager) — mines, farms,
    // geothermal plants and so on, each occupying a tetromino-like footprint of tiles. Distinct from
    // `buildings` above, which are the abstract colony-wide facilities.
    public List<PlacedBuilding> placedBuildings = new List<PlacedBuilding>();

    // A DEEP survey (a research ship actually studying the world, not just mapping it from orbit) is
    // what unlocks the Heat, Fertile and Weather indexes. Minerals you can see from orbit; knowing
    // where the geothermal vents are takes someone on the ground.
    // ============================================================================================
    // HOW WELL THIS WORLD IS KNOWN — 0 surveyed only, up to 3
    //
    // A basic survey maps a world from orbit. Beyond that come three tiers of DEEP RESEARCH, each run
    // once, each unlocking a different set of answers:
    //
    //   0  Surveyed        Mineral index. You can see the seams from orbit.
    //   1  Deep Research I  Heat + Fertile — where the geothermal plant and the farm go.
    //   2  Deep Research II Wind + Solar — how you power it. Plus exact ore richness, what the ruins
    //                       hold, the terraform ceiling, the fault lines.
    //   3  Deep Research III Water. Plus Vael fragments, anomalies, post-terraform projections.
    //
    // WHY IT IS A LADDER AND NOT A BOOLEAN. There are six survey indexes and the old single
    // `deepSurveyed` flag unlocked five of them at once — so one ship order gave away everything a world
    // had to tell you and there was nothing left to earn. Spreading them 1-2-2-1 across tiers is most of
    // what makes a research ship worth building late rather than a formality early.
    public int researchLevel = 0;

    /// Back-compatible view of the ladder's first rung. Kept because "has this world been studied on the
    /// ground at all" is still a fair question and fifteen call sites ask it; the SETTER exists so the
    /// save loader can restore an old file that only knew the boolean.
    public bool deepSurveyed
    {
        get => researchLevel >= 1;
        set { if (value) researchLevel = Mathf.Max(researchLevel, 1); else researchLevel = 0; }
    }

    /// The next tier this world could reach, or 0 if it is fully studied.
    public int NextResearchLevel => researchLevel >= MaxResearchLevel ? 0 : researchLevel + 1;

    public const int MaxResearchLevel = 3;

    // ============================================================================================
    // THE LEVEL-2 SURVEY, AS A CONTINUOUS THING
    //
    // 0..1 across EVERY index and every band of every index — six indexes of three passes, eighteen
    // sweeps of the map in the order SurfaceIndex.All lists them. See Survey.cs for the whole model.
    //
    // A single float rather than a per-index array on purpose. The passes are strictly sequential — an
    // index is not started until the one before it is finished — so the running order plus one number
    // says exactly as much as eighteen numbers would, costs one field in the save, and cannot get into
    // a state where index four is done and index two is not.
    //
    // `researchLevel` above is what this replaced as the gate on the overlays. It is still written and
    // still read: it carries old saves, and Deep Research still exists as a thing a research ship does
    // for its OTHER rewards. What it no longer decides is whether you may look at an index.
    public float deepProgress = 0f;

    // ============================================================================================
    // THE LEVEL-1 SURVEY, ROW BY ROW
    //
    // How far along each GRID ROW the ground survey has been swept, 0..1, indexed by y. This is what
    // lets several ships work a world at once and be SEEN doing it: each takes the next unfinished row
    // and advances its own, so three ships are three fronts crossing three different latitudes rather
    // than one front moving three times faster.
    //
    // `explorationProgress` above stays the authority on "is this world surveyed" and is kept as the
    // average of this — every reader of it (Claim, the colony objectives, the inspector's bar) goes on
    // working unchanged, and there is exactly one number that decides when the survey is done.
    //
    // NonSerialized and lazily sized: the grid height comes from the body's mass, and a sandbox resize
    // has to re-seed rather than index off the end of a stale array. Survey.Rows owns that. The SAVE
    // carries it as a packed string on BodyDTO — see Survey.PackRows.
    [System.NonSerialized] public float[] surveyRows;

    // Which fragment of the Vael's message this world hides (0..9), or -1 for none. Exactly ten worlds carry
    // one (AncientClues.SeedGalaxy); it's revealed when the world is surveyed AND deeply studied.
    public int clueIndex = -1;

    // Seconds accumulated toward this world's next organic settlement (see CityGrowth). Per-body so a
    // paradise and a marginal world grow on their own clocks.
    public float cityGrowthTimer = 0f;

    // --- Terraforming ---
    public float terraformability = 0f;      // 0..100 potential to be made livable for the current species

    // Completed TerraformProjectType ids. Each finished project permanently raises this world's
    // habitability CEILING (see TerraformProjects) — melting its ice caps, hanging orbital shades,
    // restarting its core. Terraformers then raise habitability toward that ceiling.
    public List<int> terraformProjects = new List<int>();
    public bool terraforming = false;        // an active terraforming project raising habitability
    public float researchProgress = 0f;      // 0..1 deep-research completion (research ship / centre)

    // Does this world have living plant life at all? Set once at generation time (see
    // BiosphereRules.GeneratesWithBiosphere) for worlds that started out warm and wet enough to sustain
    // one; everything else generates sterile. Meeting the water/temperature conditions LATER through
    // terraforming does not turn this on by itself — a barren world needs Microbial Seeding (or Forest
    // Seeding) to actually take the first step, same as in reality. See BiosphereRules.
    public bool biosphereActive = false;

    // How much air this world has, IN ATMOSPHERES — 1 is Earth-normal, a gas giant runs to ~10. Driven
    // by Mass, halved without a magnetic field, raised by tectonic outgassing and cut by heat; see
    // AtmosphereRules. This is the stored truth and the number shown to the player next to Mass.
    public float atmospheres = 0f;

    // Does this world have a magnetic field? Rolled once at generation from Mass (bodies at 2+ mass
    // usually do, below that rarely), and granted permanently by the Core Ignition and Magnetospheric
    // Shield terraforming projects. Without one, stellar wind strips the upper atmosphere and the
    // world's ceiling is HALVED — which is the whole reason those two projects exist.
    public bool hasMagneticField = false;

    /// 0 (vacuum) .. 1 (saturated) — the normalized form the greenhouse term, the biome classifier and
    /// the survey indexes were all written against.
    ///
    /// DERIVED, not stored. Atmosphere became a real quantity measured in atmospheres, but ~30 call
    /// sites read it as a 0..1 fraction; converting here rather than at each of them keeps one
    /// definition of the conversion. AtmosphereRules.ThicknessReference is calibrated so a default
    /// mass-3 world lands on 0.43, which is where the old size-driven formula put it — so nothing tuned
    /// against the old numbers shifts underneath.
    public float atmosphereThickness => Mathf.Clamp01(atmospheres / AtmosphereRules.ThicknessReference);

    // Does this world have active plate tectonics? Rolled once at generation (see TectonicsRules) —
    // about a fifth of terrestrial worlds at an Earth mass, climbing toward half at the 4-mass ceiling;
    // gas giants and asteroids never; moons only if large enough.
    //
    // THIS ONE BOOL IS THE SEED OF THE WHOLE SURFACE. It decides whether TectonicsMap builds a plate
    // layout for this world, and from that layout come its continents, where its mountains stand, where
    // its rifts drop, what its Geothermal Index reads, and where an earthquake can damage anything. A
    // world with this false is not a world with less detail — it is a different kind of world, shaped by
    // hotspots or by nothing at all.
    //
    // (It used to say the fault overlay, along-fault volcano placement and quakes were unbuilt. All
    // three exist; the note had aged into a falsehood.)
    public bool hasTectonics = false;

    // TIDALLY LOCKED: one face always toward the star, no axial rotation (spinSpeed 0, so no dynamo).
    // Rolled with rotation in the world pipeline — see WorldModifiers.RollTidalLock.
    public bool tidallyLocked = false;

    // The ROLLED world modifiers, as bits of WorldModifier. Read through WorldModifiers.Has, never
    // directly: two of the modifiers are derived from other fields and are not stored here at all.
    public int worldModifierFlags = 0;

    [System.NonSerialized] public StarData hostStar;          // the star this body belongs to
    [System.NonSerialized] public StarSystemData system;      // the system this body belongs to
    [System.NonSerialized] public List<Unit> units = new List<Unit>();  // units currently here

    [System.NonSerialized]
    public GameObject visualObject;

    [System.NonSerialized]
    public CelestialBody parentBody;    // For moons only

    public CelestialBody(CelestialBodyType type)
    {
        this.type = type;
        this.name = type.ToString();
        this.resources = new ResourceDeposit();
        this.orbitRadius = 10f;
        this.orbitSpeed = 20f;
    }
}
