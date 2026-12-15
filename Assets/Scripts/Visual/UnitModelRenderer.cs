using System.Collections.Generic;
using UnityEngine;

// Which unit classes have a real 3D model instead of a flat billboard token, where that model lives,
// and how it should behave once it's in the world.
//
// Everything is optional-with-fallback (the same pattern as AssetIntegration's CC0 detail maps): if a
// model isn't importable or simply isn't there, Resources.Load returns null and that class quietly
// keeps its billboard token. Art is never load-bearing.
public static class UnitModelLibrary
{
    // How a model carries itself once placed.
    public enum Motion
    {
        OrbitHost,   // a station: circles whatever it's deployed at, and turns on its own axis
        Freeflying   // a ship: faces where it's going, with a gentle idle roll
    }

    public class Entry
    {
        public string path;        // Resources path, no extension
        public float size;         // largest dimension, in world units, after normalisation
        public Motion motion;
        public float spin;         // degrees/sec of idle axial rotation
        // A fixed orientation correction applied AFTER the ship is pointed along its course, in the model's
        // own local frame — so an imported hull that faces the wrong way sits right relative to travel.
        //
        // Left at identity here means "work it out": either the artist has written a line in
        // ship-meshes.txt, or the bounds heuristic will guess. See UnitModelLibrary.Resolve.
        public Quaternion modelRotation = Quaternion.identity;

        /// Has Resolve() already settled this entry's rotation, scale and spin? Guards the lazy pass so
        /// the bounds heuristic runs once per entry rather than once per unit per frame.
        [System.NonSerialized] public bool oriented;

        // What Build() authored, before the manifest was applied on top. Kept so a reload starts from
        // the original values rather than compounding the manifest's scale on every pass.
        [System.NonSerialized] public bool baseCaptured;
        [System.NonSerialized] public float baseSize;
        [System.NonSerialized] public float baseSpin;
        [System.NonSerialized] public Quaternion baseRotation;
    }

    // Sizes are measured against the worlds these things sit next to. SystemVisualizer scales a planet
    // to surfaceSize * 0.08 (min 0.6) and a moon to * 0.05 (min 0.35), so a world is only ~0.6-2.2 units
    // across. Anything here has to be a few TENTHS of a unit or it dwarfs the planet it's orbiting.
    static readonly Dictionary<UnitType, Entry> map = new Dictionary<UnitType, Entry>();
    static bool built;

    static void Build()
    {
        built = true;

        // ============================================================================================
        // HOW BIG EVERYTHING IS DRAWN
        //
        // The scale these numbers live on is set by the worlds they sit next to: OrbitSafety draws a
        // MOON at surfaceSize * 0.05 with a floor of 0.35, and a PLANET at * 0.08 with a floor of 0.6.
        // So a world is 0.35 to 2.2 units across, and anything here has to be a few tenths or it
        // dwarfs the thing it is orbiting.
        //
        // Ship sizes are COMPRESSED, deliberately and heavily. A fighter really is about a
        // thousandth of a battleship's length, and a fighter drawn to that scale beside one is a
        // sub-pixel smudge that no player could see, let alone click. What the sizes preserve instead
        // is the ORDER and the sense of class: a fighter is unmistakably small, a dreadnought is the
        // biggest thing under way, and the gap between them is legible at system zoom.
        //
        // THE STATIONS USED TO BE COMPUTED FROM stationLevel, and it produced a straightforward lie:
        // only the Mega-Station carries level 3, so every other station came out at the level-1 size
        // of 0.23 — and the Mega-Station itself landed at 0.37, SMALLER THAN THE DREADNOUGHT at 0.40.
        // A thing whose own description is "an orbital city the size of a small moon", and which costs
        // two and a half times what a battleship costs, was being drawn as the smaller of the two.
        //
        // They are per-class now. The Mega-Station is 0.52, which really is a small moon on this scale
        // (a moon of middling surfaceSize draws at about 0.5), and it is comfortably the largest thing
        // any civilization fields.
        void Station(UnitType t, float size)
        {
            map[t] = new Entry
            {
                path = "SpaceAssets/Stations/LP Space Station",
                size = size,
                motion = Motion.OrbitHost,
                spin = 14f
            };
        }

        Station(UnitType.RelayStation, 0.24f);      // a mast and a dish
        Station(UnitType.SupplyStation, 0.26f);     // tanks and drums round a spine
        Station(UnitType.ResearchStation, 0.28f);
        Station(UnitType.BattleStation, 0.30f);
        Station(UnitType.DeepSpaceStation, 0.30f);
        Station(UnitType.TerraformStation, 0.36f);  // a processor ring, and they are not small
        Station(UnitType.MultiStation, 0.38f);
        Station(UnitType.HyperRelay, 0.44f);        // a gate a fleet flies through
        Station(UnitType.MegaStation, 0.52f);       // the little moon its description promises

        // Anything flagged isStation that the list above missed still gets drawn rather than skipped —
        // a new station class should appear at a sane size on the day it is added, not vanish until
        // somebody remembers this table.
        foreach (var info in UnitDatabase.All)
            if (info != null && info.isStation && !info.proceduralModel && !map.ContainsKey(info.type))   // gates/beacons: OrbitalStructureVisuals
                Station(info.type, 0.30f);

        // The colony ship — the one hull big and characterful enough to be worth a mesh. It's also the
        // ship you watch most closely, since it's what founds a world.
        map[UnitType.ColonyShip] = new Entry
        {
            path = "SpaceAssets/Ships/LP Colony Ship",
            size = 0.33f,
            motion = Motion.Freeflying,
            spin = 0f,      // it points where it's going; a spinning colony ship would look broken
            // Pitch the hull up 90° about its lateral axis so it sits the right way up.
            modelRotation = Quaternion.Euler(-90f, 0f, 0f)
        };

        // The whole research line shares the science hull. They're the same silhouette conceptually —
        // a mobile laboratory — and each tier is visibly bigger than the last, which is the cheapest
        // honest way to show that a Mk III is a more serious ship than a Mk I.
        const string sciencePath = "SpaceAssets/Ships/LP Science Ship";
        // Yaw the science hull 90° about its up axis so it faces the right way.
        var sciRot = Quaternion.Euler(0f, 90f, 0f);
        map[UnitType.ResearchShip] = new Entry { path = sciencePath, size = 0.20f, motion = Motion.Freeflying, modelRotation = sciRot };
        map[UnitType.ResearchShipII] = new Entry { path = sciencePath, size = 0.23f, motion = Motion.Freeflying, modelRotation = sciRot };
        map[UnitType.ResearchShipIII] = new Entry { path = sciencePath, size = 0.26f, motion = Motion.Freeflying, modelRotation = sciRot };
        // The Science Vessel is the top of that line — a dedicated deep-survey laboratory, and the
        // largest of them.
        map[UnitType.ScienceVessel] = new Entry { path = sciencePath, size = 0.30f, motion = Motion.Freeflying, modelRotation = sciRot };

        // ============================================================================================
        // EVERY OTHER HULL, ON A BORROWED MESH
        //
        // There are three meshes in the project and twenty-odd classes. Until each has art of its own,
        // a hull is better served by a real ship at the wrong silhouette than by a flat billboard: it
        // sits in space properly, it turns to face its course, it catches the star's light, and it reads
        // as a VESSEL next to the stations and colony ships that already do.
        //
        // WHAT MAKES THEM TELLABLE APART IS THE BADGE, not the mesh (see UnitModelRenderer's class
        // marker). Three shared hulls with no marking would be worse than billboards — this is the trade
        // only because every modelled ship now carries its class symbol above it.
        //
        // Sized by role rather than by tier alone: a scout is small and a dreadnought is the largest
        // thing under way, so the fleet reads at a glance even before the badges resolve.
        void Ship(UnitType t, float size, string path, Quaternion rot)
            => map[t] = new Entry { path = path, size = size, motion = Motion.Freeflying, modelRotation = rot };

        const string colonyPath = "SpaceAssets/Ships/LP Colony Ship";
        var colRot = Quaternion.Euler(-90f, 0f, 0f);

        // Fast, light hulls — the science frame is the slimmer of the two.
        Ship(UnitType.Scout, 0.12f, sciencePath, sciRot);
        Ship(UnitType.ScoutII, 0.14f, sciencePath, sciRot);
        Ship(UnitType.ScoutIII, 0.16f, sciencePath, sciRot);
        Ship(UnitType.Explorer, 0.22f, sciencePath, sciRot);
        Ship(UnitType.Probe, 0.07f, sciencePath, sciRot);

        // Combat, escalating. Nothing here is a fighter-shaped mesh yet; size is doing the work.
        Ship(UnitType.Fighter, 0.11f, sciencePath, sciRot);
        Ship(UnitType.FighterII, 0.13f, sciencePath, sciRot);
        Ship(UnitType.FighterIII, 0.15f, sciencePath, sciRot);
        Ship(UnitType.Bomber, 0.12f, sciencePath, sciRot);   // designed bomber squadron (2026-12-09); civ art = the fighter's (ArtType)
        Ship(UnitType.Frigate, 0.19f, colonyPath, colRot);
        Ship(UnitType.Cruiser, 0.27f, colonyPath, colRot);
        Ship(UnitType.Carrier, 0.34f, colonyPath, colRot);
        Ship(UnitType.Dreadnought, 0.38f, colonyPath, colRot);

        // Bulk hulls — the colony frame is the heavier one, which suits them.
        Ship(UnitType.Miner, 0.21f, colonyPath, colRot);
        Ship(UnitType.ConstructionShip, 0.21f, colonyPath, colRot);   // designed work ship (2026-12-09); civ art = the miner's (ArtType)
        Ship(UnitType.Transport, 0.25f, colonyPath, colRot);
        Ship(UnitType.Terraformer, 0.31f, colonyPath, colRot);
    }

    // ============================================================================================
    // WHICH CIVILIZATION'S ART A SHIP FLIES IN
    //
    // Every hull now has art per civilization — an Aquarii scout is a shrimp, a Terran one is a
    // spyplane — so the mesh a unit uses depends on WHO OWNS IT, not just what class it is.
    //
    // Units carry a Faction, and species is a separate, global thing (SpeciesManager.Current is the
    // species the PLAYER picked). There is no per-unit species field and this does not invent one:
    //
    //   * the player's ships fly the species the player chose, which is the whole point of choosing;
    //   * every other faction is mapped to a species by its id, so a given empire always looks like
    //     itself from one session to the next rather than shuffling.
    //
    // FALLBACK IS THE POINT. Resources.Load returns null for art that is not there yet, and this then
    // hands back the shared mesh the class used before. A civilization whose fleet has not been
    // generated still flies — on borrowed hulls, exactly as it did — so the art can land one
    // civilization at a time without a broken build in between.
    // ============================================================================================

    /// Folder names under SpaceAssets, in SpeciesDatabase order.
    static readonly string[] CivFolders = { "Terran", "Aquarii", "Pyrothian", "Cryithn", "Sylvan" };

    /// Which civilization's folder this unit's art comes from. Public so RaceVfx can ask the SAME
    /// question for the effects — a second rule that disagreed would put one race's plumes on
    /// another race's hull.
    public static string CivFolder(Unit u) => CivFolderFor(u);

    static string CivFolderFor(Unit u)
    {
        int idx;
        // A design drawn "as" another race (Dev Mode "Design as", ShipDesign.species, carried in the ship's
        // built layout) flies that race's style — mesh, thumbnail and race effects alike.
        int designed = DesignSpecies(u);
        if (designed >= 0) idx = designed;
        else if (u?.owner == null || u.owner == FactionManager.Player) idx = SpeciesManager.CurrentIndex;
        else
        {
            // A rival empire flies its OWN race (FactionAI's profile, which is saved), so its ships match
            // its worlds; the id rule is only the fallback for a faction with no profile.
            var prof = FactionAI.ProfileFor(u.owner);
            idx = prof != null ? prof.speciesIndex : Mathf.Abs(u.owner.id) % CivFolders.Length;
        }
        return CivFolders[Mathf.Clamp(idx, 0, CivFolders.Length - 1)];
    }

    /// The species a designed ship was drawn "as" (ShipDesign.species of the design it was BUILT to), or -1
    /// = its owner's. Cheap: Unit.BuiltDesign is parsed once per layout and cached on the ship.
    public static int DesignSpecies(Unit u)
    {
        if (u == null || !u.FromDesign) return -1;
        var d = u.BuiltDesign;
        return d != null && d.species >= 0 && d.species < CivFolders.Length ? d.species : -1;
    }

    /// How many civilizations have fleet art of their own (SpeciesDatabase order). ShipThumbnails.
    public static int CivCount => CivFolders.Length;

    /// The civilization index (SpeciesDatabase order) whose art this unit flies — the same rule as
    /// CivFolder, so a thumbnail always shows the hull the map draws.
    public static int CivIndex(Unit u)
    {
        string f = CivFolderFor(u);
        for (int i = 0; i < CivFolders.Length; i++) if (CivFolders[i] == f) return i;
        return 0;
    }

    /// The class whose civilization art a class borrows: the design-only Construction Ship (2026-12-09)
    /// has no meshes of its own yet and flies the mining barge's, its nearest relative; the design-only
    /// Bomber (2026-12-09) flies the Fighter's.
    public static UnitType ArtType(UnitType t)
        => t == UnitType.ConstructionShip ? UnitType.Miner : t == UnitType.Bomber ? UnitType.Fighter : t;

    /// The civ-specific Resources path for a class and civilization, or null if that art does not
    /// exist. CivPath without a Unit — for menus that list a class rather than a ship (ShipThumbnails).
    public static string CivPathFor(UnitType t, int civ)
    {
        if (civ < 0 || civ >= CivFolders.Length) return null;
        string c = CivFolders[civ];
        var info = UnitDatabase.Get(t);
        string folder = (info != null && info.isStation) ? "Stations" : "Ships";
        string path = $"SpaceAssets/{folder}/{c}/{c}_{ArtType(t)}";
        return Prefab(path, true) != null ? path : null;
    }

    /// The civ-specific Resources path for this unit, or null if that art does not exist.
    ///
    /// Stations live under Stations/ and hulls under Ships/, matching where the importer writes them;
    /// both are tried because `isStation` is the only thing that distinguishes them and it is cheap to
    /// ask. The result is cached by Prefab(), so the miss on a civ with no art costs one failed
    /// Resources.Load per class, once.
    public static string CivPath(Unit u)
    {
        if (u == null) return null;
        string civ = CivFolderFor(u);
        string file = $"{civ}_{ArtType(u.type)}";
        var info = UnitDatabase.Get(u.type);
        string folder = (info != null && info.isStation) ? "Stations" : "Ships";
        string path = $"SpaceAssets/{folder}/{civ}/{file}";
        return Prefab(path) != null ? path : null;
    }

    public static Entry For(UnitType t)
    {
        if (!built) Build();
        if (!map.TryGetValue(t, out var e) || e == null) return null;
        Resolve(e);
        return e;
    }

    // ============================================================================================
    // ORIENTATION IS RESOLVED ONCE, LAZILY, AND FROM DATA
    //
    // The `modelRotation` values written into Build() above are hand-found constants for the three
    // meshes that shipped with the project. They are still honoured — a hand-found value is a correct
    // value — but they are no longer the only way to get one, and they cannot be the way when there are
    // a hundred and forty-five meshes to import.
    //
    // The order of authority, most trusted first:
    //
    //   1. `ship-meshes.txt`. An artist wrote it, while looking at the ship, without a recompile. If it
    //      says a hull is rotated ninety degrees, it is.
    //   2. A non-identity `modelRotation` in Build(). The hand-found legacy constants.
    //   3. The bounds heuristic (ShipMeshManifest.AutoOrient), which is right for most conventional
    //      hulls and says out loud what it decided so a wrong guess is one pasted line from fixed.
    //
    // Resolved once per entry and cached, because AutoOrient walks every renderer on the prefab and the
    // answer cannot change while the prefab is loaded.
    /// The class's entry, re-pointed at a civilization-specific mesh and re-oriented for it.
    ///
    /// Size, motion and spin come from the CLASS — a dreadnought is drawn large and a probe small
    /// whoever built it, and that scale ladder is how the fleet reads at a glance. Only the mesh and
    /// its orientation are per-civilization, because a shrimp and the borrowed hull it replaces do not
    /// point the same way and must not share a rotation.
    ///
    /// Cached per path so the manifest lookup and the bounds heuristic run once per civ+class rather
    /// than once per ship — a fleet of forty scouts resolves one entry between them.
    static readonly Dictionary<string, Entry> civEntries = new Dictionary<string, Entry>();

    public static Entry EntryForPath(Entry classEntry, string path)
    {
        if (string.IsNullOrEmpty(path)) return classEntry;
        if (civEntries.TryGetValue(path, out var cached)) return cached;

        var e = new Entry
        {
            path = path,
            size = classEntry.size,
            motion = classEntry.motion,
            spin = classEntry.spin,
            // Identity, NOT the class's rotation: the class value was hand-found for the borrowed
            // mesh, and carrying it over would tell Resolve the new hull is already correct and skip
            // the manifest and the heuristic entirely.
            modelRotation = Quaternion.identity,
        };
        Resolve(e);
        civEntries[path] = e;
        return e;
    }

    static void Resolve(Entry e)
    {
        if (e.oriented) return;
        e.oriented = true;

        // The FIRST resolve records what Build() authored, and every later one starts from that record
        // rather than from the current values. Without this, ReloadOrientations would re-apply the
        // manifest's scale multiplier to an already-multiplied size and a ship would grow by 15% every
        // time the artist reloaded to check their work — which is exactly the kind of bug that looks
        // like the manifest is broken when the manifest is fine.
        if (!e.baseCaptured)
        {
            e.baseSize = e.size;
            e.baseSpin = e.spin;
            e.baseRotation = e.modelRotation;
            e.baseCaptured = true;
        }
        e.size = e.baseSize;
        e.spin = e.baseSpin;
        e.modelRotation = e.baseRotation;

        var authored = ShipMeshManifest.Authored(e.path);
        if (authored != null)
        {
            e.modelRotation = authored.rotation;
            e.size = e.baseSize * authored.scale;
            if (authored.forceSpin && e.spin <= 0f) e.spin = 12f;
            if (authored.forceNoSpin) e.spin = 0f;
            return;
        }

        // A hand-found constant from Build() counts as authored — do not second-guess it.
        if (e.modelRotation != Quaternion.identity) return;

        var prefab = Prefab(e.path);
        if (prefab == null) return;                 // no art; the class falls back to its billboard
        e.modelRotation = ShipMeshManifest.AutoOrient(prefab, ShipMeshManifest.LeafName(e.path), out _);
    }

    /// Re-read the orientation manifest and re-resolve every entry. For the Dev reload: fix a sideways
    /// ship in a text file, hit reload, see it corrected — which is the entire reason the manifest is a
    /// file rather than a table in this class.
    public static void ReloadOrientations()
    {
        ShipMeshManifest.Reload();
        // The per-civilization entries are cached by path and hold their own resolved rotation, so
        // clearing them is what actually makes F10 re-read the manifest for the generated fleet.
        // Leaving them would reload the file and change nothing visible — the failure mode that makes
        // an artist think the manifest is broken when it is fine.
        civEntries.Clear();
        if (!built) { Build(); return; }
        foreach (var e in map.Values) if (e != null) e.oriented = false;
    }

    // ---- Prefab cache ----
    static readonly Dictionary<string, GameObject> prefabs = new Dictionary<string, GameObject>();

    /// `quiet` suppresses the "no model here" line, for lookups where absence is an ordinary answer
    /// rather than a problem — the LOD siblings, which are optional by design (see ShipLOD).
    public static GameObject Prefab(string path, bool quiet = false)
    {
        if (prefabs.TryGetValue(path, out var p)) return p;
        p = Resources.Load<GameObject>(path);
        if (p == null && !quiet)
            Debug.Log($"[UnitModel] No model at Resources/{path} — that class will use its billboard token. " +
                      "Drop an .fbx there to enable it (a .blend only imports if Blender is installed on this machine).");
        prefabs[path] = p;
        return p;
    }

    /// Does this unit render as a mesh? False whenever the art is missing, which is what keeps the
    /// game running on a checkout with no models.
    /// Is this unit drawn as a mesh, or as a flat billboard token?
    ///
    /// ASKS ABOUT THE UNIT'S OWN CIVILIZATION FIRST. Checking only the class entry was correct while
    /// every class shared one of three meshes, and became a latent bug the moment art went per-civ: a
    /// class whose shared fallback was missing would report "no model" and draw a token even though
    /// this particular ship's civilization had art sitting right there. It happens to be harmless
    /// today only because all three legacy meshes still exist — which is a coincidence, not a design.
    public static bool HasModel(Unit u)
    {
        if (u == null) return false;
        // A designed ship is drawn from its own layout (ShipModelGen) whether or not its class has art.
        if (ShipModelGen.Generated && u.FromDesign) return true;
        if (CivPath(u) != null) return true;
        var e = For(u.type);
        return e != null && Prefab(e.path) != null;
    }
}

// BEFORE the camera (2026-12-10). Both used LateUpdate at the default order, which Unity leaves
// undefined, so the camera following a ship often placed itself on the hull's PREVIOUS-frame position:
// a one-frame lag that varies with the frame time — the ship shivered on screen, worse the faster it
// flew. The hulls now move first, then the camera, then the markers (1000) and status icons (1001).
[DefaultExecutionOrder(-50)]
public class UnitModelRenderer : MonoBehaviour
{
    public static UnitModelRenderer Instance;

    // One unit's model plus the motion state that drives it.
    class Model
    {
        public GameObject go;
        public UnitModelLibrary.Entry entry;
        public float radius;    // orbit distance from the host body's centre
        public float speed;     // orbital degrees/sec
        public float phase;     // current orbital angle
        public float height;    // vertical offset of the orbital ring
        // (No idle bob any more — 2026-12-09: ships hold a level height; see MOVEMENT LIFE.)
        public bool animated;   // the FBX brought its own clip, so don't add procedural motion
        public ShipLights lights;   // running lights, engines and muzzle flash; cached, not searched for
        // What the model was built FROM (2026-12-10), so Rebuild can tell when a ship's look changed under
        // the same Unit: a design rolled out onto a freshly created hull, a refit, the looks setting, a
        // legacy (layout-less) ship whose library design changed. `source` is the inspector's debug line.
        public bool lookGen;
        public string lookLayout;
        public int lookCiv, lookLib;
        public string source;
        /// The hull's visual centre in the root's local space. Positions are applied to the CENTRE
        /// (root = pos − TransformVector(pivotLocal)), so a mesh authored off-centre turns, banks and
        /// spins about itself instead of swinging round its pivot (2026-12-09, no bobbing).
        public Vector3 pivotLocal;
        public float bank;      // current roll into a turn, eased rather than tracked exactly

        /// How far this hull has stood off its station to keep clear of its neighbours, carried
        /// between frames so the correction eases in and out rather than snapping. See Separate().
        public Vector3 sep;

        // ---- Momentum. See ShipPhysics. -----------------------------------------------------------
        /// Where the hull actually IS, as opposed to where the simulation says its marker is. The two
        /// differ through a turn and converge out of it.
        public Vector3 flightPos;
        /// Which way it is going and how fast, in world units per second.
        public Vector3 flightVel;
        /// False until the first frame has somewhere to start from.
        public bool flightReady;

        /// How far round its anchorage a parked ship has walked, in degrees. Separate from `phase`,
        /// which stations use and which is seeded randomly per unit — the anchorage ring must advance
        /// UNIFORMLY or the spacing it was given decays into a pile-up.
        public float parkPhase;

        // ---- evasive flying, for a ship in a fight — see CombatWeave ----
        //
        // `weaveBlend` eases the whole thing in and out so entering and leaving an engagement is not a
        // teleport. `evadeVel` is the weave's own velocity, reported by VelocityOf so the gunnery model
        // charges a jinking ship the crossing speed it is actually making.
        public float weavePhase;
        public float weaveBlend;
        public Vector3 evadeVel;

        // ---- moving between ways of being somewhere — see MOVEMENT LIFE ----
        /// Which branch drew the hull last frame: 0 under way, 1 docked at a world, 2 parked inside a
        /// world's gravity well, 3 parked in open space, 4 (ModePiloted) flown by CombatFlight in a fight.
        /// A change is what starts a settle.
        public int mode = -1;
        /// The hull's offset from where its new mode wants it, eased away over SettleSeconds so it FLIES
        /// into orbit (or onto its parking spot) instead of jumping there.
        public Vector3 settleOffset;
        public float settleT = 1f;
        /// The settle offset's own velocity: a critically damped spring seeded with the hull's arrival
        /// speed, so it flies INTO orbit instead of stopping dead first (UnitMotionSmoother, 2026-12-10).
        public Vector3 settleVel;

        /// Parked inside a world's field: the world, and where the ship sat relative to it when it
        /// parked. Keyed on the park position so a new parking order re-reads it.
        public CelestialBody parkHost;
        public Vector3 parkRel;
        public Vector3 parkKey;
        public bool parkKeySet;

        /// The cached low-orbit radius for the world it is docked at (ZoomFieldRules walks the moons).
        public CelestialBody orbitFor;
        public float orbitRadius;

        /// The anchorage slot it is drawn at, in polar form (degrees round the world, distance out),
        /// eased toward the slot FleetFormation assigns — so a ship joining or leaving reshuffles the
        /// ring smoothly instead of every hull jumping to its new slot. Reset per world.
        public CelestialBody slotFor;
        public float slotAng, slotR;

        /// Parked inside a well without docking: its own angle round the world, integrated per frame
        /// (rate × dt) rather than recomputed from the global clock, so a rate change never jumps it.
        public float wellAngle;
        public bool wellAngleSet;

        /// Idle in open space: the heading it came to rest on, swayed around rather than overwritten.
        public Quaternion idleRot;
        public bool idleRotSet;
    }

    /// How fast a parked fleet walks its anchorage. Six degrees a second is a full circuit a minute —
    /// clearly alive, and slow enough that clicking a ship is never a moving-target problem.
    const float ParkedOrbitDegPerSec = 6f;

    readonly Dictionary<Unit, Model> models = new Dictionary<Unit, Model>();

    /// F10 — re-read ship-meshes.txt and rebuild every model in place.
    ///
    /// This key is the reason the manifest is a text file at all. The import loop it exists for is:
    /// generate a mesh, drop it in, look at it flying sideways, type one line, press F10, watch it snap
    /// upright. Without a way to trigger a reload the file's promise — fix it without a recompile — is
    /// not true, and an artist would be restarting the game a hundred and forty-five times.
    const KeyCode ReloadOrientationsKey = KeyCode.F10;

    public static void Create()
    {
        if (Instance != null) return;
        var go = new GameObject("UnitModelRenderer");
        go.AddComponent<UnitModelRenderer>();
        // De-render the hulls once the camera pulls back to the galaxy overview. Visuals only — the ships
        // carry on with whatever they were doing. See MapTierVisibility.
        go.AddComponent<MapTierVisibility>();
    }

    void Awake() { Instance = this; }
    void OnEnable()
    {
        if (UnitManager.Instance != null) UnitManager.Instance.OnUnitsChanged += Rebuild;
        ShipDesignLibrary.OnChanged += Rebuild;   // a layout-less (pre-2026-12-09) ship follows its live design
    }
    void OnDisable()
    {
        if (UnitManager.Instance != null) UnitManager.Instance.OnUnitsChanged -= Rebuild;
        ShipDesignLibrary.OnChanged -= Rebuild;
    }

    /// Dev Mode debug line for the unit inspector: "Model: generated from <design> (layout hash …)" or
    /// "Model: class art because …" (or a token). Null when the renderer isn't up.
    public static string ModelSourceLine(Unit u)
    {
        if (u == null || Instance == null) return null;
        if (Instance.models.TryGetValue(u, out var m))
            return m != null && m.source != null ? m.source : "Model: none (no art and no generated model)";
        return "Model: token (no 3D model for this class)";
    }

    /// Does the model built for `u` still show what `u` should look like now?
    static bool LookChanged(Unit u, Model m)
    {
        if (m == null) return false;
        bool gen = ShipModelGen.Generated && u.FromDesign;
        if (gen != m.lookGen) return true;
        if (!gen) return false;
        string layout = u.designLayout ?? "";
        if (!ReferenceEquals(layout, m.lookLayout) && layout != m.lookLayout) return true;
        if (layout.Length == 0 && m.lookLib != ShipDesignLibrary.Version) return true;
        return UnitModelLibrary.CivIndex(u) != m.lookCiv;
    }
    void Start() { Rebuild(); }

    /// The token renderer asks this so it never double-renders something that has a mesh.
    public static bool UsesModel(Unit u) => UnitModelLibrary.HasModel(u);

    /// Where this unit is drawn, or null if it isn't drawn here. See UnitVisuals.TransformOf — a ship is
    /// rendered by EITHER this or UnitTokenRenderer, so neither can answer the question alone.
    public Transform TransformOf(Unit u)
        => u != null && models.TryGetValue(u, out var m) && m != null && m.go != null ? m.go.transform : null;

    /// The hull's visual CENTRE this frame (root + its pivot offset), which is what the camera and the
    /// status icons track — the root circles an off-centre hull as it turns (UnitMotionSmoother.DrawnCentre).
    /// 2026-12-14 flight model (play-test fix): the hull's centre ONLY once a branch of TickShip has actually
    /// placed it (mode >= 0). A model built this frame still sits where it was instantiated — for every ship
    /// docked at a world, the same point — and CombatSpace.PosOf used to read that as two ships 0 apart.
    public bool TryPlacedCentre(Unit u, out Vector3 centre)
    {
        centre = Vector3.zero;
        if (u == null || !models.TryGetValue(u, out var m) || m == null || m.go == null || m.mode < 0) return false;
        var t = m.go.transform;
        centre = t.position + t.TransformVector(m.pivotLocal);
        return true;
    }

    public bool TryCentre(Unit u, out Vector3 centre)
    {
        centre = Vector3.zero;
        if (u == null || !models.TryGetValue(u, out var m) || m == null || m.go == null) return false;
        var t = m.go.transform;
        centre = t.position + t.TransformVector(m.pivotLocal);
        return true;
    }

    /// This unit's light rig, or null if it is drawn as a token rather than a mesh. Used by the
    /// projectile renderer to flash a muzzle on the frame a round is created — see ShipLights.
    public ShipLights LightsOf(Unit u)
        => u != null && models.TryGetValue(u, out var m) && m != null ? m.lights : null;

    // ============================================================================================
    // HOW FAST A SHIP IS ACTUALLY MOVING, AND WHY ANYTHING OUTSIDE THIS FILE CARES
    //
    // Gunnery. Every unguided round in the game is aimed at where its target WILL BE, which needs a
    // velocity, and the only place a truthful one exists is here — `flightVel` is the drawn hull's
    // real velocity, produced by Steer under the momentum model, and it is not the same thing as the
    // simulation's marker velocity. A ship halfway through a reversal is still moving the OLD way
    // while its icon has already turned, and leading the icon would put every shot in the wrong place
    // at precisely the moment a ship is most worth shooting at.
    //
    // Zero is the honest answer for a parked hull, a station, or one drawn as a token rather than a
    // mesh: none of them are going anywhere the gunner has to lead. The slow parked orbit is
    // deliberately NOT reported — it is a couple of degrees a second of decoration, and leading it
    // would make every shot at a docked ship miss by a hull width for no reason anyone could see.
    // ============================================================================================

    /// This unit's drawn velocity in world units per second, or zero if it is not flying under the
    /// momentum model.
    public static Vector3 VelocityOf(Unit u)
    {
        // 2026-12-14 flight model: a ship CombatFlight is flying moves exactly as its pilot flies it — the jinks
        // and breaks the old weave stood for are part of that velocity, drawn or not (tokens and undrawn hulls
        // now report it too, where they used to report zero).
        if (CombatFlight.TryVel(u, out Vector3 flown)) return flown;
        if (u == null || Instance == null) return Vector3.zero;
        if (!Instance.models.TryGetValue(u, out var m) || m == null) return Vector3.zero;

        // Under way: the momentum model's own velocity, PLUS whatever the weave is adding.
        //
        // The weave is normally zero here, because it fades out as a hull builds speed — but during an
        // arrival under fire the two overlap by design, and reporting only the flight half would
        // under-charge a braking ship for a dodge it is visibly making. They are added rather than
        // maxed because the hull is genuinely doing both at once: the offset is applied on top of the
        // flight position, so the drawn motion is the sum.
        if (u.status == UnitStatus.Traveling)
            return (m.flightReady ? m.flightVel : Vector3.zero) + m.evadeVel;

        // ---- STOPPED, BUT NOT NECESSARILY STILL ----
        //
        // A ship in a fight jinks around its station (see CombatWeave), and that weave has a real
        // velocity that a gunner has to lead. Reporting zero here — which is what this did — is what
        // made two fleets meeting at a world stop moving and then shoot each other with perfect
        // accuracy: the dodge was drawn and then not charged for, so it was decoration.
        //
        // The slow parked ORBIT is still deliberately not reported. It is a couple of degrees a second
        // of decoration on a ship nobody is shooting at, and leading it would put every shot at a
        // docked hull a hull-width wide for no reason the player could ever see.
        return m.evadeVel;
    }

    /// Throw away every ship model and build them again (the Sandbox's ship-looks switch).
    public void RebuildAll()
    {
        foreach (var kv in models) if (kv.Value?.go != null) Destroy(kv.Value.go);
        models.Clear();
        Rebuild();
    }

    public void Rebuild()
    {
        var live = new HashSet<Unit>();
        if (UnitManager.Instance != null)
            foreach (var u in UnitManager.Instance.Units) if (UsesModel(u)) live.Add(u);

        var stale = new List<Unit>();
        foreach (var kv in models) if (!live.Contains(kv.Key)) stale.Add(kv.Key);
        foreach (var u in stale) { if (models[u]?.go != null) Destroy(models[u].go); models.Remove(u); }

        // A ship whose look changed under the same Unit (a design applied after CreateUnit already drew the
        // bare hull, a refit, a legacy ship's live design edited) is rebuilt in place.
        foreach (var u in live)
            if (models.TryGetValue(u, out var had) && LookChanged(u, had))
            {
                if (had.go != null) Destroy(had.go);
                models.Remove(u);
            }
        foreach (var u in live) if (!models.ContainsKey(u)) models[u] = Build(u);

        // Re-assert concealment on the freshly built meshes — see the matching note in
        // UnitTokenRenderer.Rebuild.
        foreach (var kv in models) VisibilityService.Apply(kv.Key);
    }

    /// How far above the hull the badge floats, as a multiple of the hull's own size, and how big it is
    /// relative to the hull. Both in the model's own space so a dreadnought's badge sits proportionally
    /// where a scout's does.
    const float BadgeLift = 1.15f, BadgeScale = 1.35f;

    /// Whether a modelled ship carries its class icon on a stick above it.
    ///
    /// OFF for the shipping game: the badges were a stand-in for silhouettes that did not exist yet,
    /// and now that each hull has its own art they are clutter between the camera and the model.
    /// Turn it on to tell apart hulls that are still sharing a borrowed mesh.
    public static bool ShowClassBadges = false;

    /// The badges, kept so LateUpdate can turn them to face the camera without a GetComponentInChildren
    /// per ship per frame.
    readonly List<Transform> badges = new List<Transform>();

    void BuildBadge(GameObject host, Unit u, float size)
    {
        // A holder that is NOT scaled by the hull's fit, so the badge keeps its size whatever the mesh
        // was authored at — and so billboarding it cannot inherit a squashed scale from the model.
        var holder = new GameObject("ClassBadge");
        holder.transform.SetParent(host.transform, false);
        holder.transform.localPosition = Vector3.up * (BadgeLift);
        // Undo the host's normalisation so the badge is sized in WORLD terms, not in hull terms.
        float lossy = Mathf.Max(0.0001f, host.transform.lossyScale.x);
        holder.transform.localScale = Vector3.one * (size * BadgeScale / lossy);

        // Owner colour behind, class shape in front — the same two-layer reading a token gives.
        Quad(holder.transform, UnitIconRenderer.Get(u.type), Color.white, Vector3.zero, 1f);

        badges.Add(holder.transform);
    }

    static GameObject Quad(Transform parent, Texture2D tex, Color tint, Vector3 localPos, float scale)
    {
        var q = GameObject.CreatePrimitive(PrimitiveType.Quad);
        var col = q.GetComponent<Collider>();
        if (col != null) Destroy(col);          // the hull owns the click; the badge must not steal it
        q.transform.SetParent(parent, false);
        q.transform.localPosition = localPos;
        q.transform.localScale = Vector3.one * scale;
        var mr = q.GetComponent<MeshRenderer>();
        mr.material = new Material(Shader.Find("Sprites/Default")) { mainTexture = tex, color = tint };
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;
        return q;
    }

    /// Turn every badge to face the camera. Done here rather than with a per-badge Billboard component
    /// because it is one transform write per ship and a component would be an Update call per ship.
    void TickBadges()
    {
        // Nothing is built when the flag is off, so the list is empty and this is a wasted Camera.main
        // every frame. Cheap, but Camera.main is a lookup and this runs in LateUpdate.
        if (badges.Count == 0) return;

        var cam = Camera.main;
        if (cam == null) return;

        var rot = cam.transform.rotation;
        for (int i = badges.Count - 1; i >= 0; i--)
        {
            if (badges[i] == null) { badges.RemoveAt(i); continue; }   // its ship was destroyed
            badges[i].rotation = rot;
        }
    }

    Model Build(Unit u)
    {
        var entry = UnitModelLibrary.For(u.type);

        // This unit's OWN civilization's art, if it has been generated; otherwise the shared mesh the
        // class has always used. See UnitModelLibrary.CivPath — a civ with no art yet still flies.
        //
        // The orientation is resolved against whichever mesh actually loaded, not against the class
        // entry, because a shrimp and the borrowed hull it falls back to do not point the same way.
        string civPath = UnitModelLibrary.CivPath(u);

        // GENERATED LOOKS (ShipModelGen; Settings "Designed ship looks", default on): a designed ship is
        // drawn from its OWN layout in its civ's style. Falls back to the class mesh if the design is gone,
        // empty, or generation fails. `civPath` becomes the cache key, which is how ShipLights finds the
        // generated nozzles and guns (ShipHardpoints.Register).
        GameObject go = null;
        bool wantGen = ShipModelGen.Generated && u.FromDesign;
        bool procedural = wantGen;
        int styleCiv = UnitModelLibrary.CivIndex(u);   // the owner's race, or the design's "Design as" race
        string source;
        if (!ShipModelGen.Generated) source = u.FromDesign ? "Model: class art because Settings > Designed ship looks is off" : "Model: class art (catalogue hull, no design)";
        else source = "Model: class art (catalogue hull, no design)";
        if (procedural)
        {
            var design = u.BuiltDesign;
            if (design == null || design.parts.Count == 0)
            {
                procedural = false;
                source = design == null ? $"Model: class art because design \"{u.designName}\" has no layout on the ship and is not in the library"
                                        : $"Model: class art because design \"{u.designName}\" is empty";
            }
            else
            {
                var gen = ShipModelCache.Acquire(design, string.IsNullOrEmpty(u.designLayout) ? null : u.designLayout, styleCiv);
                if (gen != null)
                {
                    go = ShipModelCache.Instantiate(gen, transform, "Generated");
                    entry = ShipModelGen.EntryFrom(entry, gen.hull, gen.tiles, gen.Key);
                    civPath = gen.Key;
                    source = $"Model: generated from {u.designName} ({gen.Key}, {(string.IsNullOrEmpty(u.designLayout) ? "live library design" : "built layout")}, {ShipThumbnails.CivName(styleCiv)} style)";
                }
                else
                {
                    procedural = false;
                    source = $"Model: class art because generating \"{u.designName}\" failed (see the console)";
                }
            }
        }
        if (!procedural)
        {
            var prefab = UnitModelLibrary.Prefab(civPath ?? entry.path);
            if (civPath != null) entry = UnitModelLibrary.EntryForPath(entry, civPath);
            if (prefab == null) return null;
            go = Instantiate(prefab, transform);
        }
        go.name = "Model_" + u.name;

        // Apply the hull's orientation correction up front, facing forward by default. Without this a
        // ship that hasn't yet travelled or parked (just spawned, or idling with no course and no dock)
        // keeps the raw import rotation instead — TickShip only re-applies modelRotation once it has a
        // real heading to combine it with.
        // Seeded from combat's simulated heading when it has one (CombatManager.TrySimHeading), so a
        // model rebuilt mid-fight (F10, a refit, the procedural-looks switch) keeps facing the way its
        // firing arcs were already measured, rather than snapping to +Z and losing its broadside.
        if (entry.motion == UnitModelLibrary.Motion.Freeflying)
            go.transform.rotation = (CombatManager.TrySimHeading(u, out Vector3 seedBow)
                ? Quaternion.LookRotation(seedBow, Vector3.up) : Quaternion.identity) * entry.modelRotation;

        // Normalise whatever scale the artist authored at, so a model never has to be built to a
        // particular size to look right here.
        FitTo(go, entry.size);

        // The player's chosen livery, painted onto the accent surfaces the art was generated with.
        // Player ships only: the other empires wear the colours their art shipped in, and a galaxy in
        // which every fleet had been recoloured to somebody's taste would lose the thing the accents
        // are for. Silent no-op until the player actually chooses. See CivLivery.
        //
        // Tint toward the owner's colour so allegiance reads at a glance, matching the token emblem.
        //
        // Both now go through HullMaterials, for two reasons. It knows glTFast's property names as well
        // as URP/Lit's — asking only for `_BaseColor`/`_BaseMap` found nothing on the generated .glb
        // hulls, so neither the tint nor the livery had ever touched one. And it shares one tinted copy
        // per (material, owner, livery) instead of cloning every material on every ship via
        // `renderer.materials`, which made forty identical copies for forty scouts and never freed them.
        var tint = FactionManager.OwnerColor(u.owner);
        // A generated hull has its own four slots (hull, accent, glow, marks): HullMaterials.PrepareGenerated.
        int liveryCiv = u.owner == FactionManager.Player ? SpeciesManager.CurrentIndex : -1;
        if (procedural) HullMaterials.PrepareGenerated(go, tint, liveryCiv);
        else HullMaterials.Prepare(go, tint, liveryCiv);

        // ---- and now the other two levels of detail -------------------------------------------
        //
        // AFTER the livery and the faction tint, deliberately. Those iterate every renderer under the
        // hull, and running them with the LOD levels already attached would recolour the same textures
        // three times over — the livery is a hue-keyed repaint of the base map, and applying it three
        // times is three times the shift. Attaching last means they run once, on the base's materials,
        // and ShipLOD then hands those finished materials to the other levels.
        //
        // Also after FitTo, because the levels are parented at identity under an already-scaled root.
        // (A generated hull already carries its three levels: ShipModelCache.Instantiate.)
        if (!procedural) ShipLOD.Attach(go, civPath ?? entry.path);

        // If the FBX shipped with its own animation, let it play and don't fight it with procedural
        // motion. These models don't appear to have clips, but this costs nothing and means dropping in
        // an animated replacement Just Works.
        bool animated = false;
        var animator = go.GetComponentInChildren<Animator>();
        if (animator != null && animator.runtimeAnimatorController != null) animated = true;
        var legacy = go.GetComponentInChildren<Animation>();
        if (legacy != null && legacy.clip != null) { legacy.wrapMode = WrapMode.Loop; legacy.Play(); animated = true; }

        // Clickable, exactly like a token.
        var bounds = WorldBounds(go);
        Vector3 pivotLocal = go.transform.InverseTransformPoint(bounds.center);
        var box = go.AddComponent<BoxCollider>();
        box.center = go.transform.InverseTransformPoint(bounds.center);
        box.size = bounds.size / Mathf.Max(0.0001f, go.transform.lossyScale.x);

        // FLOORED, the same way a body's pick sphere is (SystemVisualizer.EnsureClickCollider).
        //
        // FitTo has already normalised the hull to 0.16-0.34 world units, so its true bounds give a pick
        // box a few PIXELS across at system zoom — against a body's pick sphere that never drops below
        // 1.5 units and grows to 13. Without a floor, a meshed ship docked at a world is essentially
        // unhittable, which is the exact case ClickPriority exists to rescue: it can only hand the click
        // over if the ray pierces this box in the first place.
        const float MinPickWorld = 0.8f;
        float lossy = Mathf.Max(0.0001f, go.transform.lossyScale.x);
        box.size = Vector3.Max(box.size, Vector3.one * (MinPickWorld / lossy));

        go.AddComponent<UnitModelClick>().Init(u);

        // ============================================================================================
        // THE CLASS BADGE — OFF, now that hulls have their own art
        //
        // The badge existed for one reason: there were three meshes and twenty-odd classes, so the
        // silhouette could not tell you what you were looking at and every modelled ship had to wear
        // its class icon on a stick to be identifiable at all.
        //
        // That reason is going away. Each civilization and hull now gets art of its own — a scout is a
        // shrimp and a dreadnought is a leviathan — and a silhouette that identifies itself makes the
        // floating symbol pure clutter sitting between the camera and the ship you paid for.
        //
        // Kept behind a flag rather than deleted, because the fallback is still real: any hull with no
        // art yet is still drawn on a borrowed mesh, and switching this back on is how you tell those
        // apart while the fleet is being finished. Unmodelled units are unaffected either way — they
        // are drawn by UnitTokenRenderer, whose whole job is the icon.
        if (ShowClassBadges) BuildBadge(go, u, entry.size);

        // ============================================================================================
        // RUNNING LIGHTS AND ENGINES
        //
        // Placed from the hull's own bounds rather than authored per model — there are a hundred and
        // forty of these and no rig could be hand-placed on each. ShipLights needs `modelRotation` to
        // recover ship space (bow +Z) from the root, which is already carrying that correction; see
        // its header for why that matters and what goes wrong without it.
        // The mesh path is how the baked engine and gun hardpoints are found (ShipHardpoints).
        var lights = go.AddComponent<ShipLights>();
        lights.Init(u, entry.modelRotation, tint, civPath ?? entry.path);
        // 2026-12-14 synergy: power conduits / shield web / brood line between the generated hull's anchors
        // (ShipSynergyVisuals). Last, so sizing, tint, LOD and the rig never see its renderer. Built once.
        if (procedural) ShipSynergyVisuals.Attach(go, u);

        // Seeded from the unit id so an orbit is stable across frames and reloads, and two stations at
        // one world never share a ring.
        var rng = new System.Random(u.id * 7919);
        return new Model
        {
            lookGen = wantGen,
            lookLayout = u.designLayout ?? "",
            lookCiv = styleCiv,
            lookLib = ShipDesignLibrary.Version,
            source = source,
            go = go,
            entry = entry,
            speed = 10f + (float)rng.NextDouble() * 14f,
            phase = (float)rng.NextDouble() * 360f,
            height = ((float)rng.NextDouble() - 0.5f) * 0.5f,
            animated = animated,
            lights = lights,
            pivotLocal = pivotLocal
        };
    }

    static void FitTo(GameObject go, float target)
    {
        var b = WorldBounds(go);
        float largest = Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z));
        if (largest <= 0.0001f) return;
        go.transform.localScale *= target / largest;
    }

    static Bounds WorldBounds(GameObject go)
    {
        var rends = go.GetComponentsInChildren<Renderer>();
        if (rends.Length == 0) return new Bounds(go.transform.position, Vector3.one);
        var b = rends[0].bounds;
        for (int i = 1; i < rends.Length; i++) b.Encapsulate(rends[i].bounds);
        return b;
    }

    void Update()
    {
        // F10 — re-read the orientation manifest and rebuild. See ReloadOrientationsKey.
        if (Input.GetKeyDown(ReloadOrientationsKey))
        {
            UnitModelLibrary.ReloadOrientations();
            // The race effects ride the same key, so tuning a plume colour in race-vfx.json is the
            // same edit-F10-look loop as fixing a sideways hull. ShipLights reads its profile when a
            // model is built, so the rebuild below is what puts the new values on screen.
            RaceVfx.Reload();
            // Drop every built model so the next Rebuild picks the new rotations up. Cheap: there are
            // tens of these, not thousands, and this only happens when a key is pressed.
            foreach (var kv in models) if (kv.Value?.go != null) Destroy(kv.Value.go);
            models.Clear();
            badges.Clear();
            Rebuild();
            NotificationManager.Instance?.Push("Ship orientations reloaded",
                "Re-read ship-meshes.txt and race-vfx.json and rebuilt every model.", null, NotifKind.Info);
        }
    }

    static readonly PerfSection PerfLateUpdate = PerfProbe.Section("UnitModelRenderer.LateUpdate");   // PerfOverlay / Unity Profiler
    void LateUpdate()
    {
        using var perf = PerfLateUpdate.Measure();
        var um = UnitManager.Instance;
        if (um == null) return;

        // Scaled deltaTime, so models speed up and slow down with the game clock exactly like the
        // planets' own orbits do.
        float dt = Time.deltaTime;
        OrbitClock += dt;

        foreach (var kv in models)
        {
            var u = kv.Key; var m = kv.Value;
            if (m?.go == null) continue;

            if (m.entry.motion == UnitModelLibrary.Motion.OrbitHost) TickStation(um, u, m, dt);
            else TickShip(um, u, m, dt);
        }

        // ...and then everybody gets out of everybody else's way. Runs AFTER the tick loop because it
        // needs every hull's station for this frame before it can tell who is standing on whom.
        Separate(dt);

        // AFTER the hulls have moved and turned, so a badge is never a frame behind the ship it belongs
        // to — at system zoom a badge lagging its hull reads as two separate objects.
        TickBadges();
    }

    // A station: orbits whatever it's deployed at, exactly as that world orbits its star.
    // ============================================================================================
    // KEEPING CLEAR — the last few tenths of a unit, which no formation can plan for
    //
    // Formations and the anchorage ring hand every ship a station and those stations do not overlap.
    // That settles the plan and not the reality, because a fleet is never only its plan: ships arrive
    // from different courses, a squadron sits down on top of one already parked, a station orbits
    // through where a freighter is loading, and a fleet mid-turn is briefly nowhere near its wedge.
    // Whenever two hulls end a frame in the same place, the thing on screen is one confused shape.
    //
    // So this is a LOCAL correction on top of the plan, and it is deliberately soft:
    //
    //   * it only acts inside the sum of two hulls' radii — ships are left alone the instant they are
    //     clear, rather than being held apart by an invisible cushion
    //   * the correction is CARRIED and eased, not applied outright. A hard push computed per frame
    //     jitters, because the push that fixes the overlap removes the reason for the push
    //   * it is CAPPED at roughly a hull's width. A ship that would have to abandon its station to be
    //     clear stays on station and overlaps a little instead. Brief overlap is a much smaller lie
    //     than a fleet with no formation at all
    //   * the CHEAPER hull yields. A scout gets out of a dreadnought's way and not the reverse, which
    //     is both what an admiral would order and what makes the capital ships read as the anchor of
    //     the formation
    //   * when nothing is near, the offset decays back to zero, so ships return to station rather than
    //     wandering off wherever the last shove left them
    //
    // O(n^2) over DRAWN models, which is tens — the map's hundreds of units are drawn as tokens, not
    // meshes, and never reach this. If that ever stops being true this wants a grid, not a rewrite.
    //
    // ---- AND THE HALF THAT WAS MISSING: LOOKING AHEAD --------------------------------------------
    //
    // Everything above is REACTIVE. It measures the gap between two hulls right now and shoves them
    // apart if that gap has already closed, which handles the common case — a squadron settling onto
    // an anchorage — and handles the interesting case not at all.
    //
    // The interesting case is two ships on a collision course. There, the vector between them is very
    // nearly parallel to the way they are both travelling, so the positional push is almost entirely
    // ALONG TRACK: it tells the ship in front to hurry up and the one behind to slow down, and does
    // essentially nothing to move either of them out of the other's path. The two hulls converge,
    // interpenetrate, and are shoved apart only once they are already occupying the same pixels — at
    // which point the correction is large, sudden, and looks exactly like what it is, which is a
    // collision resolved after the fact.
    //
    // So there is a second term, and it asks a different question: not "are we touching" but "at the
    // rate we are both going, when are we closest, and how close is that". If two hulls are going to
    // be inside each other in the next second or so, they start easing APART NOW — perpendicular to
    // their closing velocity, which is the direction that actually buys clearance — and they do it
    // gently, early, and over the whole second rather than violently at the end of it.
    //
    // The two terms are complementary and both are wanted. Prediction alone lets a ship that is
    // already overlapping sit there, because two stationary hulls have no closing velocity to predict
    // with. Reaction alone produces the shuffle described above. Together they read as ships that
    // see each other coming.
    // ============================================================================================

    /// How much of a hull's drawn size counts as its personal space.
    const float ClearanceRadius = 0.55f;

    /// How fast a ship slides off station to keep clear, and how fast it drifts back when clear.
    const float YieldSpeed = 1.6f, ReturnSpeed = 0.9f;

    /// The furthest a ship will ever stand off its station, as a multiple of its own drawn size.
    const float MaxStandoff = 1.1f;

    /// How far ahead the predictive term looks, in seconds. A second is about how long a ship takes to
    /// ease a hull's width sideways under YieldSpeed, so looking further would ask for a correction it
    /// could start but not finish, and looking less far is indistinguishable from not looking.
    const float LookAheadSeconds = 1.1f;

    /// How hard the predictive term pulls, relative to the reactive one. Swept in
    /// tools/separation-check.mjs: a head-on pass clears 0.47 -> 0.71 -> 0.84 of the wanted gap at
    /// weights of 0.75, 1.0 and 1.4 respectively, and
    /// then flattens out. Past this it buys almost nothing and starts to read as a fleet swerving around
    /// itself. A squadron already flying clear moves 0.03 units under it, which is nothing at all —
    /// the term only ever fires on hulls genuinely converging.
    const float PredictWeight = 1.4f;

    // Reused between frames — this runs every LateUpdate and must not allocate.
    static readonly List<Model> separating = new List<Model>();
    static readonly List<Unit> sepUnits = new List<Unit>();
    static readonly List<Vector3> stations = new List<Vector3>();
    static readonly List<Vector3> pushes = new List<Vector3>();
    static readonly List<Vector3> vels = new List<Vector3>();

    /// A direction for two hulls that have nothing to work with — dead centre on each other, or dead
    /// head-on. Derived from the pair's identities rather than from Random, so it is the SAME
    /// direction every frame for as long as the pair exists. A fresh random one each frame would have
    /// the two of them shoving each other a different way sixty times a second, which is a vibration
    /// rather than an avoidance.
    static Vector3 ScatterDirection(Model a, Model b)
    {
        int seed = a.go.GetInstanceID() ^ b.go.GetInstanceID();
        float ang = (seed & 1023) / 1023f * Mathf.PI * 2f;
        return new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang));
    }

    void Separate(float dt)
    {
        separating.Clear(); sepUnits.Clear(); stations.Clear(); pushes.Clear(); vels.Clear();

        foreach (var kv in models)
        {
            var m = kv.Value;
            if (m?.go == null) continue;
            separating.Add(m);
            sepUnits.Add(kv.Key);
            // The tick loop has just written each hull's station into its transform, and `sep` is last
            // frame's correction — so the station is the transform MINUS that correction.
            stations.Add(m.go.transform.position - m.sep);
            pushes.Add(Vector3.zero);
            // A parked hull, a station, or one drawn before its flight model has initialised is not
            // going anywhere worth predicting. Zero is the honest answer and it makes the predictive
            // term fall out of the arithmetic on its own rather than needing a special case.
            vels.Add(m.flightReady ? m.flightVel : Vector3.zero);
        }

        int n = separating.Count;
        for (int i = 0; i < n; i++)
        {
            var mi = separating[i];
            float ri = Mathf.Max(0.02f, mi.entry.size * ClearanceRadius);

            for (int j = i + 1; j < n; j++)
            {
                var mj = separating[j];
                float rj = Mathf.Max(0.02f, mj.entry.size * ClearanceRadius);
                float want = ri + rj;

                // Compare where they are ACTUALLY drawn, not where their stations are — two ships
                // already eased apart are not overlapping and should not be pushed again.
                Vector3 d = (stations[j] + mj.sep) - (stations[i] + mi.sep);
                float sq = d.sqrMagnitude;

                // The cheaper ship does most of the moving. A scout gets out of a dreadnought's way
                // and not the reverse, which is both what an admiral would order and what makes the
                // capital ships read as the anchor of the formation. Both values zero (two identical
                // hulls, or two with no info) falls back to sharing it evenly. Hoisted above the
                // range test because the predictive term needs it too.
                float vi = FleetFormation.ProtectionValue(sepUnits[i]);
                float vj = FleetFormation.ProtectionValue(sepUnits[j]);
                float total = vi + vj;
                float shareI = total > 0.001f ? vj / total : 0.5f;

                // ---- reactive: are we touching RIGHT NOW ----
                if (sq < want * want)
                {
                    // Dead centre on each other: pick a repeatable direction from the pair rather than
                    // a random one, or the two of them jitter against each other forever.
                    Vector3 dir;
                    if (sq < 1e-8f) dir = ScatterDirection(mi, mj);
                    else            dir = d / Mathf.Sqrt(sq);

                    float overlap = want - Mathf.Sqrt(Mathf.Max(0f, sq));
                    pushes[i] -= dir * (overlap * shareI);
                    pushes[j] += dir * (overlap * (1f - shareI));
                }

                // ---- predictive: are we GOING to be ----
                //
                // Time of closest approach for two bodies holding their present velocities:
                //
                //     t = -(d . vrel) / (vrel . vrel)
                //
                // Negative means the closest approach is behind us and the pair is already opening —
                // nothing to do. Beyond the look-ahead means it is somebody else's problem for now.
                Vector3 vrel = vels[j] - vels[i];
                float vrelSq = vrel.sqrMagnitude;
                if (vrelSq < 1e-6f) continue;                 // parallel or both stationary

                float tca = -Vector3.Dot(d, vrel) / vrelSq;
                if (tca <= 0f || tca > LookAheadSeconds) continue;

                Vector3 atClosest = d + vrel * tca;           // the gap we are heading for
                float missSq = atClosest.sqrMagnitude;
                if (missSq >= want * want) continue;          // we will pass clear; leave them alone

                // Perpendicular to the closing velocity, because that is the only direction that
                // actually buys clearance — pushing along the closing line just changes when the two
                // meet, not whether. `atClosest` IS that perpendicular: it is what is left of the
                // separation once the closing component has been used up.
                //
                // Very nearly head-on leaves nothing to work with, and that is precisely the case the
                // reactive term cannot solve either. Break the tie deterministically off the pair, so
                // both hulls agree on which way they are going round each other and neither dithers.
                Vector3 lateral = missSq > 1e-6f
                    ? atClosest / Mathf.Sqrt(missSq)
                    : ScatterDirection(mi, mj);

                // Urgency: full weight at the moment of closest approach, tailing off the further
                // away in time it is. So a ship eases over well before it needs to and is already
                // clear by the time it matters, rather than jinking at the last instant.
                float urgency = 1f - tca / LookAheadSeconds;
                float depth = want - Mathf.Sqrt(missSq);
                float strength = depth * urgency * PredictWeight;

                pushes[i] -= lateral * (strength * shareI);
                pushes[j] += lateral * (strength * (1f - shareI));
            }
        }

        for (int i = 0; i < n; i++)
        {
            var m = separating[i];
            Vector3 want = pushes[i];
            // Keep-clear moves are HORIZONTAL (2026-12-09). Two hulls at slightly different heights used
            // to shove each other up and down as they passed — a bob. Height belongs to the flight model.
            want.y = 0f;

            float cap = Mathf.Max(0.05f, m.entry.size * MaxStandoff);
            if (want.sqrMagnitude > cap * cap) want = want.normalized * cap;

            // Off station quickly, back to station gently: getting clear is urgent and returning is not.
            float rate = want.sqrMagnitude > m.sep.sqrMagnitude ? YieldSpeed : ReturnSpeed;
            m.sep = Vector3.MoveTowards(m.sep, want, rate * dt);

            m.go.transform.position = stations[i] + m.sep;
        }
    }

    /// Stations turn on their own axis at this share of their class spin: a slow, stately turn, never a
    /// carousel. And they circle their world far slower than a parked ship walks its anchorage.
    const float StationSpinScale = 0.5f, StationOrbitScale = 0.3f;

    void TickStation(UnitManager um, Unit u, Model m, float dt)
    {
        Vector3 pos;
        int mode;
        if (u.status == UnitStatus.Traveling)
        {
            pos = um.UnitPos(u) + Vector3.up * 0.6f;
            mode = 0;
        }
        else if (u.location != null && u.location.visualObject != null)
        {
            var host = u.location.visualObject.transform;
            float bodyRadius = host.lossyScale.x * 0.5f;
            m.radius = bodyRadius + 0.28f + m.entry.size * 0.5f;

            m.phase += m.speed * StationOrbitScale * dt;
            if (m.phase > 360f) m.phase -= 360f;

            float rad = m.phase * Mathf.Deg2Rad;
            pos = host.position + new Vector3(Mathf.Cos(rad) * m.radius, m.height, Mathf.Sin(rad) * m.radius);
            mode = 1;
        }
        else
        {
            pos = um.UnitPos(u);   // parked in open space
            mode = 3;
        }

        // Arriving on station eases in, like a ship settling into orbit (see Settle).
        pos = Settle(m, mode, pos, dt);
        m.go.transform.position = pos;

        if (!m.animated && m.entry.spin > 0f)
            m.go.transform.Rotate(Vector3.up, m.entry.spin * StationSpinScale * dt, Space.World);
        // Spin about the station's CENTRE, not its mesh pivot (see pivotLocal).
        m.go.transform.position = pos - m.go.transform.TransformVector(m.pivotLocal);
    }

    // ============================================================================================
    // MOVEMENT LIFE — orbiting, settling, drifting
    //
    // DOCKED: a ship at a world flies a LOW ORBIT inside that world's gravity well (ZoomFieldRules): clear
    // of the surface, a fifth of the way out into the well, never past half of it. The whole anchorage
    // turns on ONE clock per world (OrbitClock), so the spacing FleetFormation worked out holds however
    // long they sit there, and the rate falls off with radius (Kepler's ω ∝ r^-1.5), so a ship in a
    // wide orbit round a giant walks it slower than one skimming a moon. Nose along the orbit, banked
    // into the curve.
    //
    // PARKED INSIDE A WELL (a point move that ended near a world, an AI or a Dev fleet): the simulation
    // holds a fixed point while the world moves on, so the DRAWN hull keeps the offset it parked at and
    // circles the world with it. Drawing only; combat reads drawn positions (CombatManager.PosOf), and
    // box-select and the markers read the drawn transform.
    //
    // PARKED IN OPEN SPACE: a slow horizontal drift round its spot, its nose swaying a degree or two.
    // NO BOB anywhere (2026-12-09): the hull's height never oscillates.
    //
    // ARRIVING anywhere: the hull keeps its offset from where its new mode wants it and eases it away
    // over SettleSeconds — it flies into orbit rather than appearing there. DEPARTING: the momentum
    // model starts from where the hull is DRAWN (flightPos follows it while parked), not from the
    // world's centre, which is where the simulation's marker sets off from.
    // ============================================================================================

    const float SettleSeconds = 1.4f;

    /// How far above its world's centre a docked hull orbits — and the height a ship bound for a world
    /// cruises at, so arriving and leaving never step the height.
    const float DockLift = 0.35f;

    /// How quickly a ship under way eases to its cruise height (per second, exponential: no overshoot).
    const float HeightEaseRate = 1.6f;
    const float OrbitBankDeg = 9f;

    /// Scaled game seconds — drives the open-space drift and sway. DOUBLE, not float: a float clock
    /// hours into a session (at 5x) has a resolution of hundredths of a second, and anything multiplied
    /// off it steps visibly instead of moving.
    static double OrbitClock;

    // ---- ONE ANGLE PER WORLD (2026-12-09) ----
    //
    // The anchorage used to be placed at `OrbitClock * rate`: one clock for everyone, which kept the
    // spacing, but (a) a float clock loses precision as it grows, so after a long session the ring
    // advanced in visible steps, and (b) the rate depends on the world's drawn radius, so any change to
    // it multiplied by a large clock threw the whole ring round in one frame. Now each world keeps its
    // own angle, advanced ONCE per frame by rate × dt and wrapped — still one clock per world (spacing
    // holds), always continuous, and exact however long the game runs.
    class WorldSpin { public float angle; public int frame = -1; }
    static readonly Dictionary<CelestialBody, WorldSpin> worldSpin = new Dictionary<CelestialBody, WorldSpin>();

    static float WorldAngle(CelestialBody b, float degPerSec, float dt)
    {
        if (b == null) return 0f;
        if (!worldSpin.TryGetValue(b, out WorldSpin s))
        {
            s = new WorldSpin { angle = WorldPhase(b) };
            worldSpin[b] = s;
        }
        if (s.frame != Time.frameCount)
        {
            s.frame = Time.frameCount;
            s.angle = Mathf.Repeat(s.angle + degPerSec * dt, 360f);
        }
        return s.angle;
    }

    /// How quickly a reshuffled anchorage slot glides to its new place (per second, exponential).
    const float SlotEaseRate = 2.2f;

    /// Ease a mode change: record the jump, then let it decay.
    static Vector3 Settle(Model m, int mode, Vector3 pos, float dt)
    {
        if (m.mode >= 0 && mode != m.mode && mode != 0 && m.go != null)
        {
            Vector3 off = (m.go.transform.position + m.go.transform.TransformVector(m.pivotLocal) - m.sep) - pos;
            // A hull that was nowhere near (built in place, or an F10 rebuild) does not fly in from afar.
            bool near = off.sqrMagnitude < UnitMotionSmoother.TeleportDistance * UnitMotionSmoother.TeleportDistance;
            m.settleOffset = near ? off : Vector3.zero;
            // 2026-12-10: seeded with the hull's own arrival speed (flightVel is the flight it just finished;
            // zero when it was already at rest), so it does not stop dead on the frame it arrives.
            m.settleVel = near ? UnitMotionSmoother.SettleStartVelocity(m.flightVel, off) : Vector3.zero;
            m.settleT = 0f;
        }
        m.mode = mode;
        if (mode == 0) { m.settleT = 1f; m.settleVel = Vector3.zero; return pos; }
        if (m.settleT < 1f)
        {
            // A critically damped spring rather than a SmoothStep (whose velocity starts at zero — the
            // stop-start hitch at every orbit insertion). Runs until the gap is gone, with a generous cap.
            m.settleT = Mathf.Min(1f, m.settleT + dt / (SettleSeconds * 3f));
            UnitMotionSmoother.SpringToZero(ref m.settleOffset, ref m.settleVel, UnitMotionSmoother.SettleOmega, dt);
            if (m.settleT >= 1f || (m.settleOffset.sqrMagnitude < 1e-8f && m.settleVel.sqrMagnitude < 1e-6f))
            { m.settleT = 1f; m.settleOffset = Vector3.zero; m.settleVel = Vector3.zero; }
            pos += m.settleOffset;
        }
        return pos;
    }

    /// The low-orbit radius round a world, cached per model and world.
    float OrbitRadiusFor(Model m, CelestialBody b, float planetR)
    {
        if (m.orbitFor == b && m.orbitRadius > 0f) return m.orbitRadius;
        float field = ZoomFieldRules.IsHost(b) ? ZoomFieldRules.Radius(b) : planetR * 3f;
        float r = planetR + Mathf.Clamp((field - planetR) * 0.2f, 0.4f, 1.6f);
        r = Mathf.Min(r, Mathf.Max(planetR + 0.4f, field * 0.5f));
        m.orbitFor = b;
        m.orbitRadius = r;
        return r;
    }

    /// Degrees per second for an orbit of radius r round a world of radius planetR.
    static float OrbitRate(float planetR, float r)
    {
        float k = Mathf.Pow((planetR + 0.4f) / Mathf.Max(0.05f, r), 1.5f);
        return Mathf.Clamp(ParkedOrbitDegPerSec * k, 2f, 8f);
    }

    /// A stable per-world phase offset, so two worlds' anchorages do not turn in lockstep.
    static float WorldPhase(CelestialBody b) => b == null ? 0f : (Mathf.Abs(b.id) % 360);

    /// Is this ship parked (not docked) inside a world's gravity well? Read once per parking spot: the
    /// world, and the ship's offset from it at that moment, which the drawn hull then keeps.
    static bool ParkedInWell(Unit u, Model m, out CelestialBody host)
    {
        host = null;
        if (u.location != null || !u.inSpace) return false;
        if (!m.parkKeySet || (m.parkKey - u.parkPosition).sqrMagnitude > 1e-6f)
        {
            m.parkKeySet = true;
            m.parkKey = u.parkPosition;
            m.parkHost = ZoomFieldRules.HostAt(u.parkPosition);
            m.wellAngleSet = false;   // a new parking spot: start the circle where the ship parked
            if (m.parkHost != null && m.parkHost.visualObject != null)
                m.parkRel = u.parkPosition - m.parkHost.visualObject.transform.position;
            else m.parkHost = null;
        }
        host = m.parkHost;
        return host != null && host.visualObject != null;
    }

    // ============================================================================================
    // CHASING THE MARKER — the momentum integrator
    //
    // `marker` is where UnitManager says this ship is: authoritative, on schedule, and the thing every
    // other system reads. This returns where a hull WITH MASS would be while trying to get there.
    //
    // Three rules, and between them they produce a turn nobody had to script:
    //
    //   1. the hull may only rotate its velocity at ShipPhysics.TurnRateAt, which FALLS as it goes
    //      faster — so the quicker it is moving the wider the arc it can hold;
    //   2. it only holds thrust while it is roughly pointing where it wants to go, and brakes when it
    //      is more than a right angle out;
    //   3. it eases off as it closes, so it settles onto the marker instead of oscillating past it.
    //
    // THE LAG IS CAPPED. A ship may trail its own marker through a turn — that IS the turn — but never
    // by more than a few hull lengths, because a ship separated from the icon the player is tracking
    // has stopped being that ship. When the cap bites, the hull is pulled in and keeps its velocity, so
    // the correction never shows as a jump in heading.
    // ============================================================================================

    // ---- The leash ----------------------------------------------------------------------------
    //
    // The first version scaled this off the HULL'S SIZE, which sounded reasonable and was useless: a
    // dreadnought is 0.40 units across, so seven hull lengths is 2.8 units — and the simulated reversal
    // it is meant to allow swings 24.7 units wide. The leash would have dominated the flight model
    // completely and the momentum nobody could see would have been momentum that was not there.
    //
    // A ship's arc is set by its SPEED, not by how big it is, so the leash is now a couple of seconds
    // of travel. That is a deliberate compromise rather than a physical quantity: the pure model would
    // let a mega-station wander fifty units from its own icon, and a ship that far from the marker the
    // player is tracking has stopped being that ship. Sixteen units is about as far as a hull can stray
    // and still read as the thing the icon belongs to.
    const float LagSeconds = 1.5f, MinLagUnits = 3f, MaxLagUnits = 16f;

    /// The longest single integration step Steer takes; a longer frame is split (see TickShip).
    const float SteerStep = 1f / 30f;

    Vector3 Steer(Unit u, Model m, Vector3 marker, float dt)
    {
        // Paused: hold where the hull IS. Returning the marker here snapped a turning ship onto its icon
        // on pause and back out to its flight path on unpause (2026-12-09).
        if (dt <= 0f) return m.flightReady ? m.flightPos : marker;

        if (!m.flightReady)
        {
            m.flightPos = marker;
            m.flightVel = Vector3.zero;
            m.flightReady = true;
            return marker;
        }

        Vector3 toMarker = marker - m.flightPos;
        float distance = toMarker.magnitude;

        // The pace the simulation is actually moving the marker at. Taking the top speed from this
        // rather than from the class's raw `speed` stat keeps the hull honest about the ETA: a fleet
        // limited by its slowest ship has every hull in it flying at the fleet's pace, not its own.
        float sim = u.travelDuration > 0.01f
            ? Vector3.Distance(u.travelFrom, u.travelTo) / u.travelDuration
            : Mathf.Max(1, u.Info.speed);
        float topSpeed = Mathf.Max(0.5f, sim * 1.6f);   // headroom to catch up after a turn

        float accel = ShipPhysics.Acceleration(u, topSpeed);
        float speed = m.flightVel.magnitude;

        Vector3 want = distance > 0.0001f ? toMarker / distance : Vector3.zero;
        Vector3 heading = speed > 0.0001f ? m.flightVel / speed : want;
        if (want == Vector3.zero) want = heading;

        // ---- rule 1: turn, at a rate this hull and this speed allow ----
        float turn = ShipPhysics.TurnRateAt(u, speed) * Mathf.Deg2Rad * dt;
        heading = Vector3.RotateTowards(heading, want, turn, 0f);
        if (heading.sqrMagnitude < 0.0001f) heading = want;
        heading.Normalize();

        // ---- rule 2: thrust only while roughly aimed, brake when badly aimed ----
        float off = Vector3.Angle(heading, want);
        float throttle = ShipPhysics.ThrottleFor(off);

        // ---- rule 3: never go faster than it can still stop from ----
        float target = Mathf.Min(topSpeed * throttle, ShipPhysics.ApproachSpeed(accel, distance));

        speed = target > speed
            ? Mathf.MoveTowards(speed, target, accel * dt)
            : Mathf.MoveTowards(speed, target, accel * ShipPhysics.BrakeFactor * dt);

        m.flightVel = heading * speed;
        m.flightPos += m.flightVel * dt;

        // ---- the leash ----
        float cap = Mathf.Clamp(topSpeed * LagSeconds, MinLagUnits, MaxLagUnits);
        Vector3 lag = m.flightPos - marker;
        if (lag.sqrMagnitude > cap * cap)
        {
            // Position only. Keeping the velocity means the pull-in never shows up as the nose
            // snapping round — the ship is still flying the way it was, just not as far out.
            m.flightPos = marker + lag.normalized * cap;
        }

        return m.flightPos;
    }

    // ============================================================================================
    // JINKING — a ship under fire does not hold still
    //
    // Every gun in the game now solves a firing solution and throws a dispersion cone at it, and the
    // largest term in that cone is the target's CROSSING speed (see Ballistics.DispersionDegrees). A
    // ship moving sideways relative to a shooter is genuinely harder to hit; a stationary one is a
    // gift.
    //
    // Which meant the ballistics rework had quietly created a hole. A ship in transit weaves all over
    // the shooter's solution and is hard to hit; the moment it arrives and parks, its crossing speed
    // drops to ZERO and it takes the full accuracy of everything in range. Two fleets meeting at a
    // world both stopped moving and then shot each other with perfect precision, which is neither what
    // the model was for nor what anybody would call a battle.
    //
    // So a ship that is being shot at, or shooting, flies a small evasive weave around wherever it
    // would otherwise be sitting.
    //
    // ---- AGILITY DECIDES HOW MUCH, AND THAT IS THE WHOLE POINT ---------------------------------
    //
    // Off ShipPhysics.BaseTurnRate, so it is the same number that decides how wide a hull turns under
    // way — a fighter jinks hard, a dreadnought leans, a mega-station does not move at all. Nobody has
    // to author a per-class evasion stat, and a hull that is buffed to be nimbler becomes harder to hit
    // as well as quicker to turn, which is the right coupling.
    //
    // ---- WHY IT IS SMALL --------------------------------------------------------------------------
    //
    // A fighter peaks at a couple of world units of travel and under three units per second, which is
    // well below the ten to sixteen it makes in transit. That ordering is deliberate: manoeuvring on
    // the spot should help and RUNNING should help more. It also keeps the hull clickable, which the
    // parked-orbit note is right about — a ship you cannot reliably click is worse than a ship that
    // does not move.
    //
    // ---- DRAWING, NOT SIMULATION ------------------------------------------------------------------
    //
    // Like everything else in this file. It moves the drawn hull, and combat reads drawn positions
    // (CombatManager.PosOf), so the dodge is real — but no arrival time, no order and nothing in the
    // save is touched by it.
    // ============================================================================================

    /// The widest a hull will stray from its station while evading, at maximum agility, in world units.
    ///
    /// Started at 1.35 and came down, because tools/flight-model-check.mjs prints what it costs at both
    /// ends. At 1.35 a scout peaked at 7.7 u/s and wandered nearly three units from its station — most
    /// of a planet's width at system zoom, which is a ship you cannot reliably click, and the parked-
    /// orbit note is right that this is worse than one that does not move. At 0.75 it still roughly
    /// DOUBLES the dispersion a shooter has to overcome and stays inside two or three hull lengths.
    const float MaxWeaveRadius = 0.75f;

    /// How fast the weave cycles, in radians per second, at minimum and maximum agility.
    const float WeaveSlow = 0.55f, WeaveFast = 1.9f;

    /// How quickly the weave eases in when a fight starts and out when it ends. A hull that snapped
    /// into evasive flight the instant a hostile came into range would read as teleporting.
    const float WeaveBlendRate = 1.4f;

    // ---- THE HANDOVER, IN WORLD UNITS PER SECOND -------------------------------------------------
    //
    // Below the first figure the hull is supplying no crossing of its own and the weave runs at full
    // amplitude; above the second it is crossing plenty under its own power and the weave is off.
    // Between them they cross-fade.
    //
    // This replaced a BINARY test on `status == Traveling`, which had a cliff in it. A ship arriving
    // under fire brakes from 10-16 u/s to zero, and its crossing speed — the largest term in every
    // firing solution against it — went to zero with it, while the weave took most of a second to
    // ramp in behind. For that moment the hull was the sitting duck this whole mechanism exists to
    // abolish, and it happened at the exact instant a fleet arrived in a fight.
    //
    // The numbers are chosen so the total never DIPS through the handover. A scout's weave peaks near
    // 4.3 u/s, so fading out by 6 means the hull is always making at least about 5.7 of crossing
    // somewhere in the middle of the transition — more than it makes parked, never less. Anything
    // above 6 for the ceiling and the two sources would overlap and double-count; anything below the
    // weave's own peak and there would be a hole between them. tools/flight-model-check.mjs asserts
    // both ends of that.
    const float WeaveCrossFadeLow = 1.5f, WeaveCrossFadeHigh = 6f;

    Vector3 CombatWeave(Unit u, Model m, float dt)
    {
        bool fighting = CombatManager.InCombat(u) && u.Info != null && !u.Info.isStation;

        // A ship under way is already crossing; adding a full weave on top would double-count the one
        // thing this exists to provide, and fight the momentum model for control of the same position.
        // So the weave is scaled by how much crossing the hull is NOT already making for itself.
        float own = (u.status == UnitStatus.Traveling && m.flightReady) ? m.flightVel.magnitude : 0f;
        float want = fighting
            ? 1f - Mathf.InverseLerp(WeaveCrossFadeLow, WeaveCrossFadeHigh, own)
            : 0f;

        m.weaveBlend = Mathf.MoveTowards(m.weaveBlend, want, WeaveBlendRate * dt);
        if (m.weaveBlend <= 0.001f) { m.evadeVel = Vector3.zero; return Vector3.zero; }

        // BaseTurnRate is clamped 7..190 across the roster: a mega-station sits at the floor and a
        // scout near the ceiling. Mapping 7..60 spreads the hulls anyone actually fights with across
        // the whole range instead of bunching them all near zero.
        float agility = Mathf.InverseLerp(7f, 60f, ShipPhysics.BaseTurnRate(u));
        float radius = Mathf.Lerp(0f, MaxWeaveRadius, agility) * m.weaveBlend;
        if (radius <= 0.001f) { m.evadeVel = Vector3.zero; return Vector3.zero; }

        float omega = Mathf.Lerp(WeaveSlow, WeaveFast, agility);

        // EACH RACE FLIES ITS OWN WAY (RaceDoctrine, 2026-12-14): the Shoal circles wide and slow with a
        // swimmer's rise and fall, the Forge-Host shudders short and hard, the Long Watch glides a slow
        // figure-eight, the Grove sways. Radius x rate is held at 1 by every doctrine, so the crossing speed
        // the gunnery model charges a shooter — the evasion — is the same for every race; only the shape is.
        float ra = 2f, rb = 3f, vert = 0f;
        var style = RaceDoctrine.FlightOf(u);
        if (style != null)
        {
            radius *= style.weaveRadius; omega *= style.weaveRate;
            ra = style.weaveA; rb = style.weaveB; vert = style.weaveVertical;
            // Keep the peak crossing speed equal: a faster ratio would otherwise cross faster.
            float norm = Mathf.Sqrt(13f) / Mathf.Sqrt(ra * ra + rb * rb);
            omega *= norm;
        }
        m.weavePhase += omega * dt;

        // A LISSAJOUS rather than a circle. A circle is periodic in a way a gunner — and a player —
        // reads immediately, and a target on a predictable circle is a target you simply lead. The
        // 2:3 ratio never closes on itself over any span the eye follows, so the path stays a genuine
        // wander while remaining perfectly bounded. (A race's 1:1 is a circle on purpose — see above.)
        float t = m.weavePhase + m.phase;      // per-ship offset, so a squadron does not weave in unison
        Vector3 offset = new Vector3(Mathf.Sin(t * ra), Mathf.Sin(t * 1.5f) * vert, Mathf.Sin(t * rb + 1.3f)) * radius;

        // The VELOCITY is the part that matters — it is what the dispersion cone is computed against.
        // Differentiated analytically rather than from the frame-to-frame delta, which would be noisy
        // at low frame rates and would make evasion quietly better on a slower machine.
        m.evadeVel = new Vector3(Mathf.Cos(t * ra) * ra, Mathf.Cos(t * 1.5f) * 1.5f * vert, Mathf.Cos(t * rb + 1.3f) * rb) * (radius * omega);

        return offset;
    }

    /// Exponential smoothing factor: the share of the remaining gap closed in `dt` at `rate` per second.
    /// Replaces a bare `rate * dt` slerp factor, which is frame-rate dependent and reaches 1 (a hard snap
    /// every frame, read as jitter) at fast-forward; this approaches 1 smoothly instead.
    static float Damp(float rate, float dt) => 1f - Mathf.Exp(-rate * Mathf.Max(0f, dt));

    // A ship: sits where the unit is, points along its course, and idles in orbit or with a slow
    // horizontal drift so it reads as alive rather than as a prop (no vertical bob since 2026-12-09).
    /// The hull is being flown by CombatFlight (see TickPiloted).
    const int ModePiloted = 4;

    // ============================================================================================
    // IN A FIGHT, A PILOT FLIES IT (2026-12-14 flight model)
    //
    // While CombatFlight has the ship, it owns the hull's centre, attitude (yaw, pitch, bank) and velocity,
    // and this only draws them — eased a touch so a frame-rate hitch never shows as a twitch. The momentum,
    // weave and parking branches stand aside. Handing back is the ordinary machinery: the mode change from
    // ModePiloted starts a Settle seeded with the pilot's velocity (flightVel), so the hull FLIES back into
    // its orbit slot or parking spot; under way, Steer simply carries on from flightPos / flightVel.
    // ============================================================================================
    bool TickPiloted(Unit u, Model m, float dt)
    {
        if (!CombatFlight.TryPose(u, out Vector3 pos, out Quaternion rot, out Vector3 vel)) return false;
        if (m.mode != ModePiloted) { m.settleT = 1f; m.settleOffset = Vector3.zero; m.settleVel = Vector3.zero; }
        m.mode = ModePiloted;
        m.flightPos = pos; m.flightVel = vel; m.flightReady = true;
        m.idleRotSet = false; m.slotFor = null; m.wellAngleSet = false;
        m.weaveBlend = 0f; m.evadeVel = Vector3.zero;
        m.bank = 0f;
        m.go.transform.rotation = Quaternion.Slerp(m.go.transform.rotation, rot * m.entry.modelRotation, Damp(14f, dt));
        m.go.transform.position = pos - m.go.transform.TransformVector(m.pivotLocal);
        if (m.lights != null) CombatFlight.DriveLights(u, m.lights, dt);
        return true;
    }

    void TickShip(UnitManager um, Unit u, Model m, float dt)
    {
        if (TickPiloted(u, m, dt)) return;
        if (m.lights != null) m.lights.SetPiloted(false);
        Vector3 pos = um.UnitPos(u);

        if (u.status == UnitStatus.Traveling)
        {
            // ============================================================================================
            // FLYING, RATHER THAN SLIDING
            //
            // A ship used to snap toward its heading at a flat rate and hold a dead-level attitude the
            // whole way. Two things were missing and both are what the eye reads as "piloted":
            //
            // BANK INTO THE TURN. Anything that changes heading rolls into it — aircraft because they
            // have to, spacecraft in fiction because we expect it. The roll is taken from how far the
            // hull still has to turn, so it leans hardest at the start of a course change and levels
            // out as it settles. Without it a ship pivots like a compass needle: the nose comes round
            // and the body never acknowledges it.
            //
            // TURN HARDER WHEN THE TURN IS BIGGER. A fixed slerp rate takes the same time to correct a
            // two-degree drift as to swing through ninety, so departures looked sluggish and tiny
            // corrections looked twitchy. Rate now scales with the angle left to cover.
            //
            // Position easing lives in UnitManager.FlightEase — burn, coast, brake — so the ship is
            // already accelerating out and braking in. This is the attitude half of the same idea.
            // The course's own direction AT the ship: a hyperlane leg curves (FtlTravel.TravelPoint), and
            // the chord between its ends would set the formation sideways to the lane (2026-12-10).
            Vector3 dir = UnitMotionSmoother.CourseDir(u);

            // Stand off the fleet's shared course line, so a flight of eight reads as eight ships
            // rather than as one that got heavier. Drawing only — see FleetFormation.
            pos += FleetFormation.Offset(u, dir, u.TravelProgress);

            // Leaving orbit or a parking spot: the hull starts where it was drawn (flightPos), but the
            // simulation's marker sets off from the world's CENTRE, so without a nudge the first thing
            // the hull would do is turn in toward the planet. Point it at where it is going instead.
            // 2026-12-14 flight model: a hull CombatFlight has just handed over (a real trip ordered mid-fight)
            // keeps the velocity it has, but its gap to the marker — up to a pilot's tether — eases out over the
            // burn like any departure, or the leash below would snap it across in one frame.
            if (m.mode == ModePiloted) UnitMotionSmoother.BeginDeparture(u, m.flightPos - pos);
            else if (m.mode > 0)
            {
                Vector3 outward = u.travelTo - m.flightPos;
                outward.y = 0f;
                if (outward.sqrMagnitude > 1e-4f) m.flightVel = outward.normalized * 0.6f;
                // ...and carry the gap between the hull and the marker, eased out over the burn, so the
                // hull sets off from its slot instead of first chasing the world's centre (2026-12-10).
                UnitMotionSmoother.BeginDeparture(u, m.flightPos - pos);
            }
            pos += UnitMotionSmoother.DepartureOffset(u);

            // ---- LEVEL FLIGHT (2026-12-09: no bobbing) ----
            //
            // The momentum model used to chase the marker in 3D. The marker runs between world CENTRES
            // while a docked hull sits DockLift above its world, so every trip began with the hull
            // dropping and ended with it climbing, and the chase (with braking) could dip past the
            // height it wanted and come back — read as the ship bobbing in flight. Now the steering is
            // PLANAR (the marker is flattened to the hull's own height, velocity is horizontal) and the
            // height eases separately, exponentially, toward cruise height: the marker's height plus
            // the dock lift when bound for a world. Exponential easing cannot overshoot, and it is the
            // same at any frame rate or game speed.
            float cruiseY = pos.y + (u.travelTarget != null ? DockLift : 0f);
            m.flightVel.y = 0f;
            Vector3 flatMarker = new Vector3(pos.x, m.flightReady ? m.flightPos.y : cruiseY, pos.z);

            // MOMENTUM. The marker is where the simulation says the ship is; this is where a thing with
            // mass would actually be, chasing that marker under a turn rate and an acceleration it
            // cannot exceed. Order a reversal and the hull carries on the old way while it hauls its
            // nose round, swings wide, and only builds speed again once it is pointing somewhere useful.
            // See ShipPhysics. Returns the marker itself for anything with no meaningful momentum.
            //
            // SUB-STEPPED (2026-12-09). At 5x, or on a slow frame, one step of the integrator can carry
            // the hull past its marker and back again the next frame — a shiver on arrival. Short fixed
            // steps keep the flight smooth at any game speed and frame rate.
            int steerSteps = Mathf.Clamp(Mathf.CeilToInt(dt / SteerStep), 1, 8);
            float steerDt = dt / steerSteps;
            Vector3 steered = pos;
            // Each sub-step chases the marker where it was at THAT point of the frame (2026-12-10), not the
            // end-of-frame marker every time — a staircase target the hull used to lurch after.
            for (int si = 0; si < steerSteps; si++)
                steered = Steer(u, m, UnitMotionSmoother.SubMarker(u, flatMarker, si, steerSteps), steerDt);
            m.flightVel.y = 0f;
            m.flightPos = new Vector3(steered.x, Mathf.Lerp(steered.y, cruiseY, Damp(HeightEaseRate, dt)), steered.z);
            pos = m.flightPos;

            // The hull points where it is GOING, not down the straight line between its endpoints —
            // through a turn those are different directions, and the difference is the turn.
            if (m.flightVel.sqrMagnitude > 0.0004f) dir = m.flightVel;
            dir.y = 0f;   // level attitude: the nose never pitches up and down with the course

            if (dir.sqrMagnitude > 0.0001f)
            {
                Quaternion want = Quaternion.LookRotation(dir.normalized, Vector3.up);

                // How far off course the hull still is, measured BEFORE the correction is applied and
                // in the game's frame — so the hull's own orientation offset does not pollute it.
                Quaternion current = m.go.transform.rotation * Quaternion.Inverse(m.entry.modelRotation);
                // YAW only (2026-12-10): Quaternion.Angle counted the hull's own roll as "off course".
                float off = UnitMotionSmoother.YawOff(current, want);

                // Roll INTO the turn, in proportion to how fast the heading is turning, through a damped
                // spring (2026-12-10). It used to follow the angle still to turn — roll included, with a
                // sign that flipped with noise near zero (a shimmer on every straight run) and leaned
                // OUT of the turn. See UnitMotionSmoother.Bank.
                m.bank = UnitMotionSmoother.Bank(u, dir, m.flightVel.magnitude, dt);

                Quaternion target = want * Quaternion.AngleAxis(m.bank, Vector3.forward) * m.entry.modelRotation;
                float rate = Mathf.Lerp(1.6f, 6f, Mathf.Clamp01(off / 90f));
                m.go.transform.rotation = Quaternion.Slerp(m.go.transform.rotation, target, Damp(rate, dt));
            }
        }
        else if (u.location != null && u.location.visualObject != null)
        {
            // Parked at a world: a low orbit inside its gravity well (see MOVEMENT LIFE).
            var host = u.location.visualObject.transform;
            float planetR = host.lossyScale.x * 0.5f;
            float standoff = OrbitRadiusFor(m, u.location, planetR);
            int idx = u.location.units != null ? Mathf.Max(0, u.location.units.IndexOf(u)) : 0;
            int count = u.location.units != null ? Mathf.Max(1, u.location.units.Count) : 1;

            // The anchorage GROWS with the number of ships in it — see FleetFormation.AnchorOffset.
            // A fixed-radius ring divided by the count packs twenty ships a tenth of a unit apart, and
            // hulls are up to 0.40 across, so a well-defended world drew as one solid ring of
            // interpenetrating geometry instead of as a fleet standing off it.
            Vector3 slot = FleetFormation.AnchorOffset(idx, count, standoff, 0.34f);

            // GLIDE TO A NEW SLOT (2026-12-09). When a ship joins or leaves, AnchorOffset re-deals every
            // slot and the hulls used to jump to theirs in one frame. The drawn slot is kept in polar form
            // and eased toward the assigned one (frame-rate independent), round the ring rather than
            // through the world. A new world starts exactly on its slot; Settle flies it in.
            float slotAng = Mathf.Atan2(slot.z, slot.x) * Mathf.Rad2Deg;
            float slotR = new Vector2(slot.x, slot.z).magnitude;
            if (m.slotFor != u.location) { m.slotFor = u.location; m.slotAng = slotAng; m.slotR = slotR; }
            else
            {
                float k = Damp(SlotEaseRate, dt);
                m.slotAng += Mathf.DeltaAngle(m.slotAng, slotAng) * k;
                m.slotR = Mathf.Lerp(m.slotR, slotR, k);
            }
            float sa = m.slotAng * Mathf.Deg2Rad;
            Vector3 anchor = new Vector3(Mathf.Cos(sa) * m.slotR, 0f, Mathf.Sin(sa) * m.slotR);

            // ============================================================================================
            // PARKED SHIPS ORBIT — slowly, and on purpose
            //
            // A ship at a world used to sit on a fixed point of a ring, which reads as parked in the
            // car-park sense rather than as being in orbit. It now walks the ring.
            //
            // THE WHOLE RING TURNS AT ONE RATE rather than each ship carrying its own phase, and that
            // matters: the spacing FleetFormation worked out stays exactly as worked out, so ships never
            // drift into one another however long they sit there. Per-ship rates would have them slowly
            // bunch and pass through each other, which is the very thing the anchorage exists to prevent.
            //
            // The rate is deliberately tiny. At a typical standoff a full circuit takes about a minute —
            // under a tenth of a world unit per second, which is visible as motion and far too slow to
            // make a hull hard to click. A ship you cannot reliably click is worse than a ship that does
            // not move.
            //
            // ONE ANGLE PER WORLD (WorldAngle), not a phase per ship: a phase that each ship started
            // counting when IT arrived would put every later arrival at a different angle round the same
            // ring, and the spacing would be lost the moment a second ship docked. Integrated per frame,
            // so it is continuous at any game speed and however long the session has run.
            m.parkPhase = WorldAngle(u.location, OrbitRate(planetR, standoff), dt);
            anchor = Quaternion.Euler(0f, m.parkPhase, 0f) * anchor;

            pos = host.position + Vector3.up * DockLift + anchor;
            pos = Settle(m, 1, pos, dt);

            // Nose ALONG the orbit rather than at the world, banked into the curve (the world is to
            // starboard, since the ring turns clockwise seen from above).
            Vector3 along = Vector3.Cross(Vector3.up,
                anchor.sqrMagnitude > 0.0001f ? anchor.normalized : Vector3.right);
            if (along.sqrMagnitude > 0.0001f)
            {
                m.go.transform.rotation = Quaternion.Slerp(m.go.transform.rotation,
                    Quaternion.LookRotation(along.normalized, Vector3.up)
                    * Quaternion.AngleAxis(-OrbitBankDeg, Vector3.forward) * m.entry.modelRotation, Damp(2f, dt));
            }
            else m.go.transform.rotation = Quaternion.Slerp(m.go.transform.rotation,
                Quaternion.LookRotation((host.position - pos).normalized, Vector3.up) * m.entry.modelRotation, Damp(2f, dt));
            m.idleRotSet = false;
        }
        else if (ParkedInWell(u, m, out var wellHost))
        {
            // Parked inside a world's gravity well without docking: circle the world at the offset it
            // parked at, on the same clock as the world's anchorage.
            var host = wellHost.visualObject.transform;
            float planetR = host.lossyScale.x * 0.5f;
            Vector3 flat = new Vector3(m.parkRel.x, 0f, m.parkRel.z);
            float field = ZoomFieldRules.Radius(wellHost);
            float r = Mathf.Clamp(flat.magnitude, planetR + 0.4f, Mathf.Max(planetR + 0.4f, field * 0.85f));
            // Clockwise from above, like the anchorage: the angle DEcreases in atan2's frame. Its own
            // angle, starting exactly where it parked and integrated per frame (no clock product, so no
            // jump on parking and no stepping late in a session).
            if (!m.wellAngleSet) { m.wellAngleSet = true; m.wellAngle = Mathf.Atan2(flat.z, flat.x) * Mathf.Rad2Deg; }
            m.wellAngle = Mathf.Repeat(m.wellAngle - OrbitRate(planetR, r) * dt, 360f);
            float ang = m.wellAngle * Mathf.Deg2Rad;
            Vector3 radial = new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang));
            pos = host.position + radial * r + Vector3.up * m.parkRel.y;
            pos = Settle(m, 2, pos, dt);

            Vector3 along = Vector3.Cross(Vector3.up, radial);
            if (along.sqrMagnitude > 0.0001f)
                m.go.transform.rotation = Quaternion.Slerp(m.go.transform.rotation,
                    Quaternion.LookRotation(along.normalized, Vector3.up)
                    * Quaternion.AngleAxis(-OrbitBankDeg, Vector3.forward) * m.entry.modelRotation, Damp(2f, dt));
            m.idleRotSet = false;
        }
        else
        {
            // Parked in open space: a slow drift round its spot and a nose that sways a little, so a
            // ship waiting in the dark reads as crewed rather than as a prop.
            pos = Settle(m, 3, pos, dt);
            float t = (float)(OrbitClock * 0.18);
            float seed = (u.id % 97) * 1.37f;
            pos += new Vector3(Mathf.PerlinNoise(t, seed) - 0.5f, 0f, Mathf.PerlinNoise(seed, t) - 0.5f) * 0.16f;

            if (!m.idleRotSet) { m.idleRot = m.go.transform.rotation * Quaternion.Inverse(m.entry.modelRotation); m.idleRotSet = true; }
            // Firing arcs (2026-12-09): in a fight, a ship whose heaviest narrow battery cannot bear
            // swings its rest heading round until it does. Slowly — a hull, not a turret — and only
            // here, where nothing else owns the heading (docked and travelling ships keep theirs).
            if (CombatManager.WantsHeading(u, out Vector3 arcBow) && arcBow.sqrMagnitude > 1e-6f)
                m.idleRot = Quaternion.RotateTowards(m.idleRot, Quaternion.LookRotation(arcBow, Vector3.up),
                                                     DesignBalance.Current.arcTurnDegPerDay * dt);
            float yaw = (Mathf.PerlinNoise(t * 0.7f, seed + 3.1f) - 0.5f) * 6f;
            // No ROLL sway any more (2026-12-09): a rocking roll lifts and drops a long hull's flanks,
            // which reads as bobbing. Only the heading drifts, which keeps every part of it level.
            Quaternion sway = Quaternion.Euler(0f, yaw, 0f);
            m.go.transform.rotation = Quaternion.Slerp(m.go.transform.rotation, m.idleRot * sway * m.entry.modelRotation, Damp(1.5f, dt));
        }

        if (u.status != UnitStatus.Traveling)
        {
            // The next departure starts from where the hull is DRAWN, at rest — not from the world's
            // centre, which is where the simulation's marker sets off from (see MOVEMENT LIFE).
            m.flightPos = pos;
            m.flightVel = Vector3.zero;
            m.flightReady = true;
        }
        else
        {
            m.idleRotSet = false;
            m.slotFor = null;          // a re-dock starts on its slot (Settle flies it in)
            m.wellAngleSet = false;
            Settle(m, 0, pos, dt);
        }

        // ---- and if somebody is shooting at it, it does not sit still ----
        pos += CombatWeave(u, m, dt);

        // NO IDLE BOB (2026-12-09, owner's request). A sine on the height read as the hull bouncing
        // up and down while it orbited; a ship in orbit or under way now holds a level height and all
        // its life comes from motion along the orbit, the bank and the open-space drift (horizontal).
        //
        // PIVOT-CENTRED: `pos` is where the hull's CENTRE belongs. An imported mesh whose pivot is off
        // its centre used to swing round the pivot as it turned and banked — a docked ship turns a full
        // circle per orbit, so the hull traced a little loop that read as bobbing. See pivotLocal.
        m.go.transform.position = pos - m.go.transform.TransformVector(m.pivotLocal);

        // ---- how hard the engines are burning -------------------------------------------------
        //
        // Two things decide it. WHAT CLASS THIS IS — a Scout Mk III at speed 15 should visibly out-burn
        // a colony ship at 3, which is what "brighter the faster it goes" means when the sim moves
        // everything on a straight lerp — and WHERE IT IS IN THE TRIP.
        //
        // The trip ramp is what stops the plumes being a boolean. Engines light over the first tenth of
        // the journey and back off over the last fifth, so a departure looks like a departure and an
        // arrival looks like braking. Parked hulls keep a dim station-keeping glow rather than going
        // fully dark, because a completely unlit engine bell reads as a dead ship.
        if (m.lights != null)
        {
            const float Idle = 0.06f;
            float throttle = Idle;

            if (u.status == UnitStatus.Traveling)
            {
                // Info.speed spans roughly 3..15 across the whole roster (UnitDatabase).
                float classK = Mathf.InverseLerp(3f, 15f, u.Info.speed);
                float p = u.TravelProgress;
                float spool = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(p / 0.10f));
                float brake = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((1f - p) / 0.20f));
                throttle = Mathf.Lerp(0.35f, 1f, classK) * Mathf.Min(spool, brake);
            }

            m.lights.SetThrottle(Mathf.Max(Idle, throttle));
        }
    }
}

// Click a model to select its unit, matching how ship tokens behave.
public class UnitModelClick : MonoBehaviour
{
    Unit unit;
    public void Init(Unit u) { unit = u; }

    /// The ship this hull stands for, so a raycast can identify what it hit (see ClickPriority).
    public Unit Unit => unit;

    void OnMouseDown() { if (!BoxSelectController.SwallowsClick) HandleClick(); }   // Ctrl = box-select

    /// See UnitToken.HandleClick — a docked ship loses the nearest-hit test to its world's oversized
    /// pick sphere, so the body's handler forwards the click here.
    /// Returns whether the click was actually consumed — see ClickPriority.
    public bool HandleClick()
    {
        if (unit == null) return false;
        if (UnityEngine.EventSystems.EventSystem.current != null &&
            UnityEngine.EventSystems.EventSystem.current.IsPointerOverGameObject()) return false;
        if (FleetMovementController.Instance != null && FleetMovementController.Instance.IsTargeting) return false;

        // Same path as a token and a marker — see ShipSelect.
        return ShipSelect.Click(unit);
    }
}
