using System.Collections.Generic;
using UnityEngine;

public class GameManager : MonoBehaviour
{
    public static GameManager Instance;

    [Header("Generation")]
    public SolarSystemGenerator solarSystemGenerator;

    [Header("Visualization")]
    public SystemVisualizer systemVisualizer;

    [Header("Scene Setup")]
    public Transform systemParent;

    public bool isEditMode = false;

    public Galaxy Galaxy { get; private set; }
    public StarSystemData FocusedSystem { get; private set; }

    static readonly List<CelestialBody> _empty = new List<CelestialBody>();

    // Back-compat views onto the currently-focused system.
    public List<CelestialBody> CurrentBodies => FocusedSystem != null ? FocusedSystem.bodies : _empty;
    public StarData CurrentStar => FocusedSystem != null ? FocusedSystem.combinedStar : null;
    public List<StarData> Stars => FocusedSystem != null ? FocusedSystem.stars : new List<StarData>();
    public bool IsBlackHole => FocusedSystem != null && FocusedSystem.isBlackHole;

    void Awake() { Instance = this; }

    void Start()
    {
        // Launch into the main menu instead of auto-generating a galaxy.
        if (StartMenu.Instance != null) StartMenu.Instance.Open();
        else GenerateStartingSystem();
    }

    // Default new game — a small galaxy (fallback / used by the R debug key).
    public void GenerateStartingSystem() => GenerateGalaxy(5);

    /// Generate a galaxy with a loading screen, a system at a time.
    ///
    /// Same work as GenerateGalaxy, spread across frames so the bar can actually repaint. Every value it
    /// reports is a step that really completed — the generator is phased (Begin / AddSystem / Finish) for
    /// exactly this reason, rather than the screen guessing against a timer.
    ///
    /// Systems are ~70% of the budget because they are ~70% of the work: each one rolls a star, lays out
    /// its worlds, and generates a full terrain grid for every one of them.
    bool generating;

    /// A galaxy is being built right now. Read by anything that must not act on a half-built game —
    /// the pause menu, above all, whose Save button would otherwise capture the galaxy mid-cinematic.
    public bool IsGenerating => generating;

    public void GenerateGalaxyAsync(int systemCount, System.Action onDone = null)
    {
        // One at a time. SolarSystemGenerator keeps its working state on the component itself —
        // _idCounter, stars, currentStar, currentSystemName, isBlackHole — and Finalise reads several of
        // those AFTER the per-body yields. Before generation was stepped a system was built atomically
        // inside one frame, so two overlapping runs could not interleave; now they can, and the result is
        // corruption rather than a clean failure: bodies typed against another system's star, colliding
        // ids, and systems finalised with the wrong name. Nothing enforced this before — the menu merely
        // made a second click hard to reach, which is not the same thing.
        if (generating) return;
        generating = true;
        // A skip belongs to the load that was on screen when it was pressed. Cleared HERE rather than
        // when the sequence starts, because the Skip button is live throughout generation and a request
        // made during it has to survive until the sequence exists to honour it.
        GenesisSequence.ClearSkip();
        StartCoroutine(GenerateGalaxyRoutine(systemCount, onDone));
    }

    /// The real backstop, and it has to be OUT HERE to be one.
    ///
    /// The genesis sequence conceals the entire galaxy and relies on something giving it back. Putting
    /// that "something" at the end of the generation coroutine looked like a safety net and was not: the
    /// loading finale is driven by `while (fin.MoveNext())` on this same stack, so an exception anywhere
    /// inside it propagates out, Unity stops the coroutine at the throw, and every line after it —
    /// including the reveal — is simply never reached. The result would be a galaxy the player can never
    /// see AND a latched `generating` flag, so New Game silently does nothing forever after.
    ///
    /// `yield return` inside a try/finally is legal in a C# iterator (only a `catch` is not), and Unity
    /// disposes the enumerator when it stops a coroutine — so this runs on the normal path, on an
    /// exception, and on a StopCoroutine alike.
    System.Collections.IEnumerator GenerateGalaxyRoutine(int systemCount, System.Action onDone)
    {
        var inner = GenerateGalaxyBody(systemCount, onDone);
        try
        {
            while (inner.MoveNext()) yield return inner.Current;
        }
        finally
        {
            // EVERY WAY OUT ENDS WITH A PLAYABLE GAME.
            //
            // The sequence is driven inline on this stack, so anything it throws propagates here — and
            // three of the things it owns are things the player cannot recover from on their own: a
            // loading panel that never closes, a galaxy with no orbit lines, and a camera the sequence
            // is still holding. Add a homeworld that somehow does not exist, or a home visual that was
            // never built, and none of those get undone by the happy path.
            //
            // All idempotent, all cheap, and each one is the difference between a bug in a cinematic and
            // a game that cannot be played.
            GenesisReveal.Finish();
            OrbitController.SetRevealAlpha(1f);
            if (GenesisCamera.Active) GenesisCamera.Instance?.Release(null);
            LoadingScreen.Instance?.Close();
            // The world must be running. The sequence starts the clock itself, but not if it never ran.
            if (TimeControl.IsPaused) TimeControl.Set(1f);
            generating = false;
            // ...and the opening must start, or a throw mid-intro leaves a game with no world and no way
            // to get one. BeginNewGame is the body's last line; this only fires if that was never reached.
            if (HomeworldOnboarding.Step == OnboardingStep.None && Galaxy != null && Galaxy.Home != null
                && FindOwnedHome() == null)
                HomeworldOnboarding.BeginNewGame(Galaxy.Home);
        }
    }

    CelestialBody FindOwnedHome()
    {
        if (Galaxy == null || Galaxy.Home == null) return null;
        foreach (var b in Galaxy.Home.AllBodies()) if (b.owner == FactionManager.Player) return b;
        return null;
    }

    System.Collections.IEnumerator GenerateGalaxyBody(int systemCount, System.Action onDone)
    {
        if (solarSystemGenerator == null)
        {
            Debug.LogError("Assign SolarSystemGenerator in Inspector!");
            // Clear the guard on the way out, or one bad-config attempt latches it and every later
            // Start Game silently does nothing.
            generating = false;
            onDone?.Invoke();
            yield break;
        }

        var screen = LoadingScreen.Instance;
        screen?.Open("Generating the universe");
        // One frame before any work, so the screen is actually on-screen before the main thread is busy.
        yield return null;

        ResearchManager.NewGame();
        EmpireTech.Reset();
        TechManager.Reset();
        CoreSystems.NewGame();   // starting techs + the empire-creation choices, designs, debris, planet HP (2026-12-08)
        AncientLore.Reset();
        AncientClues.Reset();
        GameCalendar.Reset();   // a new game starts on Year 0001, Month 01, Day 01
        // ...and whatever opening the last galaxy was in the middle of. The generator sets a fresh cradle.
        HomeworldOnboarding.Reset();
        HomeworldOnboarding.ForgetWorlds();

        // Every derived-per-world cache is keyed on a CelestialBody REFERENCE, so a galaxy that is being
        // replaced would otherwise keep every one of its worlds alive in a static dictionary for the rest
        // of the session — and, worse, a fresh body that happened to reuse an old id could read the dead
        // world's plate layout. Cleared together because they are one family: the survey bands, the plate
        // geometry and the geothermal field are all derived from the same worlds.
        SurfaceIndex.InvalidateAll();
        TectonicsMap.InvalidateAll();
        EarthquakeManager.ResetAll();   // ...and the quake clock, which is keyed on bodies too
        CombatManager.ResetAll();       // ...and every ship's firing state, plus whatever is in the air
        IndexToggles.ResetAll();        // ...and which index overlays were up, which is keyed on bodies

        int count = GalaxyGenerator.ClampSystems(systemCount);
        var galaxy = GalaxyGenerator.Begin(solarSystemGenerator);
        screen?.Report(0.03f, "Seeding " + galaxy.name);
        yield return null;

        // The systems' share of the bar. The load is still split roughly in half — the systems being
        // generated, then the homeworld being filmed — but nothing here stages a preview any more: the
        // first half is the bar and the starfield, and the second is GenesisSequence on the real camera.
        const float SystemsShare = 0.47f;

        // A floor on how long the first half lasts, in wall-clock seconds.
        //
        // The bar is split evenly by PROGRESS, but progress and time are not the same thing: a small
        // galaxy can generate every system in a second or two, and the whole first half of the load —
        // including the one caption that names the player's home star — would flash past unread. Padding
        // to a floor makes the two halves feel even as well as measure even.
        const float MinStarPhase = 6f;
        float starPhaseBegan = Time.unscaledTime;
        for (int i = 0; i < count; i++)
        {
            // Announce it BEFORE the work, so the caption describes what is about to be built rather than
            // what has just finished — during a long step it would otherwise name the previous system.
            screen?.Report(0.03f + SystemsShare * (i / (float)count),
                           $"Forming star system  {i + 1} / {count}");
            yield return null;

            // Stepped: this yields once per WORLD, not once per system, so a system with six planets and
            // their moons renders a dozen frames instead of one. That is what lets the bar move and the
            // dots animate during the part of the load that actually takes the time.
            // Wrapped in the profiler so a stall names itself. An unyielded span IS one MoveNext, so
            // this measures exactly the thing the loading screen can only report the total of — see
            // GenProfiler. Silent on a healthy load.
            var step = GenProfiler.Watch($"system {i + 1}/{count}",
                                         GalaxyGenerator.AddSystemStepped(galaxy, solarSystemGenerator, i, count));
            while (step.MoveNext()) yield return step.Current;

            // The home system's star gets NAMED on screen. Passing it as the stage string rather than
            // writing the caption from anywhere else is deliberate: Report always sets the caption, so a
            // caption written elsewhere is overwritten by the very next report — which is exactly what
            // happened the first time this was wired up, and the name never appeared at all.
            string caption = (i == 0 && galaxy.systems.Count > 0)
                ? $"{galaxy.systems[0].name} — your home star"
                : $"Forming star system  {i + 1} / {count}";

            screen?.Report(0.03f + SystemsShare * ((i + 1) / (float)count), caption);
            // Give the screen a couple of frames to actually animate in.
            //
            // One `yield return null` per system means one rendered frame per system, and a bar cannot
            // look smooth when it is only drawn eight times across the whole load — the fade on the dots
            // and the easing on the fill both need frames to happen in. A handful of idle frames costs a
            // few milliseconds against work measured in hundreds.
            yield return null;
            yield return null;

            // Hold on the home star long enough to actually read its name.
            //
            // Without this it survives about two frames: the next iteration reports "Forming star
            // system 2" before its own yield, so on a twelve-system galaxy the one caption the player is
            // meant to remember is on screen for ~30ms. A beat here is the difference between naming
            // their home star and technically having displayed it.
            if (i == 0 && count > 1) yield return new WaitForSecondsRealtime(1.1f);
        }

        // Let the first half run its full time before handing over, so its captions are actually read
        // rather than glimpsed. Costs nothing on a large galaxy, where generation already outlasts it.
        while (Time.unscaledTime - starPhaseBegan < MinStarPhase)
        {
            screen?.Report(0.03f + SystemsShare, "The system settles");
            yield return null;
        }

        // ---- Second half: the homeworld ----
        screen?.Report(0.50f, "Settling the home world");
        yield return null;
        GalaxyGenerator.Finish(galaxy, SpeciesManager.Current, count);

        Galaxy = galaxy;
        FocusedSystem = Galaxy.Home;

        // The remaining engine work FIRST, so the reveal that follows is uninterrupted.
        //
        // Visualize and the economy setup are quick but not free, and a frame that stalls partway through
        // the tile reveal is exactly the kind of hitch the reveal exists to avoid. Getting them out of the
        // way means the whole second half of the bar is nothing but the planet forming.
        // Orbit rings OFF before anything is drawn. They are built eagerly inside Visualize, so without
        // this they would already be on screen at full brightness the instant the loading panel
        // dissolves — and the finale saves them for its last beat, where their arrival is what tells the
        // player they have control. Restored by the finale itself.
        OrbitController.SetRevealAlpha(0f);

        // ---- THE GALAXY'S VISUALS, SPREAD OVER FRAMES ----
        //
        // This is where the load actually spent its time, and it used to spend all of it inside a single
        // frame: a prefab per body and per moon across every system, an ellipse per orbit, and a texture
        // built for every world drawn as itself. The bar sat on whatever it had last reported — 0.50,
        // easing toward the next figure — for the whole of it, and then the next report landed and it
        // appeared to leap. Time-sliced, the bar walks 0.50 to 0.60 through the real work.
        if (systemVisualizer != null)
        {
            systemVisualizer.solarSystemGenerator = solarSystemGenerator;
            var vis = systemVisualizer.VisualizeGalaxyStepped(Galaxy,
                (f, what) => screen?.Report(Mathf.Lerp(0.50f, 0.60f, f), what));
            while (vis.MoveNext()) yield return vis.Current;
        }
        else Visualize();

        var homePlanet = FindHomePlanet();
        PlayerEconomy.NewGame(homePlanet, SpeciesManager.Current);
        UnitManager.Instance?.NewGame(homePlanet);
        FactionAI.NewGame(Galaxy);

        // AND NOW HIDE ALMOST ALL OF IT.
        //
        // The galaxy is fully generated and fully running from this line onward — orbits turning,
        // economy ticking, factions thinking — but only the home system's sun(s) are drawn. The
        // homeworld joins them when the camera takes over, and the rest of the galaxy arrives at the
        // very end, after the orbit lines.
        //
        // AFTER FactionAI.NewGame, and that ordering is load-bearing rather than tidy. FactionAI won't
        // plant a capital on a concealed world (a rival empire nobody can see or attack), so conceal the
        // galaxy first and it finds NO candidate anywhere — the game generates with no rival
        // civilisations at all. Everything that chooses worlds has to have chosen them before the lights
        // go out.
        GenesisReveal.Begin();

        // A new galaxy replaces whatever Dev Mode was holding a baseline for — see DevCheats. After
        // PlayerEconomy.NewGame, so the starting resources are what leaving Dev Mode restores.
        DevCheats.OnGameReplaced();
        // ...and whatever was in the object bin belonged to the PREVIOUS galaxy. Restoring one of those
        // would splice a system out of a dead galaxy into this one.
        GalaxyTrash.OnGameReplaced();
        // ...and every build job belonged to a world in the galaxy that just went away.
        // Refund first — the queue is not persisted yet, so dropping it would take the materials too.

        SurfaceBuildQueue.RefundAll();

        SurfaceBuildQueue.Clear();
        // ...and the "this world used to have a shipyard" record, which is keyed on CelestialBody
        // references that no longer belong to any galaxy. See SurfaceBuildManager.SyncFacilityTiers.
        SurfaceBuildManager.ForgetFacilityHistory();
        yield return null;

        // ============================================================================================
        // THE SCREEN BECOMES THE GAME'S OWN CAMERA
        //
        // Everything from here is filmed live. The preview stage — a sphere on a private stage rendered
        // to a texture — has done its job: until Visualize ran a moment ago there was no real galaxy to
        // point a camera at, and now there is.
        //
        // What this buys, and it is the whole reason for the change: the planet that forms IS the
        // homeworld, not a stand-in matched to it afterwards. The moons ARE the moons, on the radii,
        // speeds and phases they will still be on when the player takes control — so they are in the
        // orbital arrangement the game hands over, by construction rather than by a last-second snap.
        // And the world is lit by its own star, so it has a real TERMINATOR sweeping across it, which is
        // the only honest cue that a planet the camera is tracking is moving at all.
        //
        // The bar stays up over the live view and goes on reporting real work.
        // ============================================================================================
        if (homePlanet != null && GenesisSequence.Instance != null && GenesisCamera.Instance != null)
        {
            screen?.SwitchToLiveView();
            GenesisSequence.Instance.FrameHomeStar(Galaxy.Home);

            // The home SYSTEM: no world is the player's yet — they choose one when the intro ends.
            string homeCaption = $"{Galaxy.Home.name} — your home system";
            screen?.Report(0.62f, homeCaption);

            // The bar is walked across the remaining span by the sequence's own clock, so what the
            // player watches fill IS the world being built rather than a number racing ahead of it.
            var play = GenesisSequence.Instance.Play(homePlanet, () => screen?.Report(1f, ""));

            float total = GenesisSequence.TotalSeconds(homePlanet);
            float elapsed = 0f;
            while (play.MoveNext())
            {
                // UNCLAMPED, and deliberately back to that after a spell of being capped.
                //
                // This is the sequence's OWN clock: every beat in Play is a Wait on unscaled time, so
                // summing unscaled delta here tracks the beats exactly and the bar arrives at 0.99 as the
                // last one ends. Capping the delta desynchronises the two — the bar falls behind the
                // cinematic it is describing and then jumps when completion fires, which is the very
                // artefact the cap was added to prevent.
                //
                // It was added on the theory that a long frame was making the bar leap. It was not: the
                // stall was Visualize running unsliced, with the bar parked on its creep ceiling. That is
                // fixed where it happens, above, rather than papered over here.
                elapsed += Time.unscaledDeltaTime;
                // Once the bar is full the caption stops being reported too — otherwise the next
                // iteration writes it straight back over the blank the completion just set, and the
                // world's name sits under a finished bar for the whole travel-to-centre beat.
                if (elapsed < total)
                    screen?.Report(Mathf.Lerp(0.62f, 0.99f, total > 0f ? elapsed / total : 1f),
                                   homeCaption);
                yield return play.Current;
            }
        }
        else if (homePlanet != null)
        {
            // No sequence available (an unusual scene, or the bootstrap did not run). Hand the player a
            // finished, visible galaxy rather than a half-built cinematic.
            GenesisReveal.Finish();
            OrbitController.SetRevealAlpha(1f);
            SnapCameraToHome(homePlanet, 0f);
            screen?.Close();
        }

        // (There is no separate handoff step any more. The old one existed to cross-fade a preview image
        // into the real game — two pictures of two different objects, matched as closely as possible and
        // dissolved between. GenesisSequence films the real world throughout, so there is nothing to
        // cross-fade FROM: it simply stops holding the camera and gives it back. See
        // GenesisCamera.Release, which hands over at the same framing the last beat composed.)

        // (The reveal backstop and the `generating` reset both live in GenerateGalaxyRoutine's finally —
        // see the note there for why they cannot live here.)

        // THE OPENING: frame the home system with the species' zone on and ask for a starting world.
        HomeworldOnboarding.BeginNewGame(Galaxy.Home);
        onDone?.Invoke();
    }

    /// Put the camera on the real homeworld at PLANETARY zoom, instantly, so the player begins where
    /// the loading screen left them — and can immediately zoom out through the system to the galaxy.
    static void SnapCameraToHome(CelestialBody home, float screenFraction)
    {
        if (home?.visualObject == null) return;

        // The homeworld and its moons come out of hiding HERE — the moment the camera is framed on
        // them and while the panel still covers everything. The brief's requirement is that the world
        // is unhidden by the time the camera brings it into view, and this is that instant: any later
        // and the dissolve would reveal an empty frame, any earlier is invisible anyway.
        GenesisReveal.RevealHomeworld(home);

        CameraController.Instance?.SnapFocus(home.visualObject.transform, true, screenFraction);

        // START THE CLOCK HERE, not when the loading screen finally closes.
        //
        // Generation runs with timeScale at 0, and orbits advance on scaled time — so with the clock
        // still stopped the planet would arrive at the centre of the screen frozen in place, sitting
        // dead in its system while the welcome message played over it. Resuming at the moment the camera
        // takes over means that by the time the panel dissolves the system is genuinely running: the
        // homeworld is orbiting its star, its moons are orbiting it, and zooming out shows a live system
        // rather than a still. The player still cannot CLICK anything until the panel goes — it blocks
        // raycasts to the end — so this starts the world moving without handing over control early.
        //
        // SnapFocus was given follow:true for the same reason: the planet is now moving, and a camera
        // that merely pointed at where it used to be would drift off it within a second.
        // Set(1f), NOT Resume(). TimeControl.last is a process-wide static that survives a new game, so
        // Resume would restore whatever speed the player left the LAST session on — start a new galaxy
        // after playing at 5x and the remaining few seconds of finale would run twenty simulation
        // seconds of economy and faction AI before the player could touch anything. A new game starts
        // at normal speed.
        TimeControl.Set(1f);
    }

    public void GenerateGalaxy(int systemCount)
    {
        if (solarSystemGenerator == null)
        {
            Debug.LogError("Assign SolarSystemGenerator in Inspector!");
            return;
        }

        ResearchManager.NewGame();
        EmpireTech.Reset();
        TechManager.Reset();
        CoreSystems.NewGame();   // starting techs + the empire-creation choices, designs, debris, planet HP (2026-12-08)
        AncientLore.Reset();
        AncientClues.Reset();
        // AncientClues.Reset above re-scatters the ten Vael fragments (SeedGalaxy, in Generate).
        GameCalendar.Reset();   // a new game starts on Year 0001, Month 01, Day 01

        // Every derived-per-world cache is keyed on a CelestialBody REFERENCE, so a galaxy that is being
        // replaced would otherwise keep every one of its worlds alive in a static dictionary for the rest
        // of the session — and, worse, a fresh body that happened to reuse an old id could read the dead
        // world's plate layout. Cleared together because they are one family: the survey bands, the plate
        // geometry and the geothermal field are all derived from the same worlds.
        SurfaceIndex.InvalidateAll();
        TectonicsMap.InvalidateAll();
        EarthquakeManager.ResetAll();   // ...and the quake clock, which is keyed on bodies too
        CombatManager.ResetAll();       // ...and every ship's firing state, plus whatever is in the air
        IndexToggles.ResetAll();        // ...and which index overlays were up, which is keyed on bodies
        HomeworldOnboarding.Reset();
        HomeworldOnboarding.ForgetWorlds();
        Galaxy = GalaxyGenerator.Generate(solarSystemGenerator, systemCount, SpeciesManager.Current);
        FocusedSystem = Galaxy.Home;

        // (Silenced to keep the console clean — this was a one-time generation confirmation.)
        // Debug.Log($"Generated galaxy: {Galaxy.systems.Count} systems; home = {(Galaxy.Home != null ? Galaxy.Home.name : "?")}.");
        Visualize();

        // Player economy + starting fleet (home planet is rendered by Visualize above).
        var homePlanet = FindHomePlanet();
        PlayerEconomy.NewGame(homePlanet, SpeciesManager.Current);
        UnitManager.Instance?.NewGame(homePlanet);

        // Seed the rival civilisations: give each non-player faction a race + personality and a homeworld,
        // from which it grows and expands on its own. After Visualize() so the seeded worlds' visuals exist.
        FactionAI.NewGame(Galaxy);
        HomeworldOnboarding.BeginNewGame(Galaxy.Home);
    }

    CelestialBody FindHomePlanet()
    {
        var home = Galaxy != null ? Galaxy.Home : null;
        if (home == null) return null;
        foreach (var b in home.AllBodies()) if (b.owner == FactionManager.Player && b.birthrightClaim) return b;
        foreach (var b in home.bodies) if (b.owner == FactionManager.Player) return b;
        // A new game owns nothing yet (HomeworldOnboarding): the cradle stands in until the player has
        // chosen — the intro films it, and the starting fleet waits in its orbit.
        var cradle = HomeworldOnboarding.Cradle;
        if (cradle != null && cradle.system == home) return cradle;
        return home.bodies.Count > 0 ? home.bodies[0] : null;
    }

    public void LoadGalaxy(Galaxy g)
    {
        Galaxy = g;
        FocusedSystem = g.Home;
        // A loaded game is past its opening (saving is refused until the capitol is down).
        HomeworldOnboarding.Reset();
        HomeworldOnboarding.ForgetWorlds();

        // The bodies moved, so the body-to-system index this galaxy's fog of war reads is about the
        // galaxy that just went away.
        SystemPresence.Invalidate();

        // Rings dark, built dark, then brought in — the same arrival a new game gets from the genesis
        // finale, which a loaded game has no cinematic to hang off. Held at zero across Visualize so the
        // lines are never drawn lit; FadeInRings sets that itself, and it is what turns them back on.
        // Without the fade a load put every orbit line on screen at full brightness while the world was
        // still settling, which reads as the map being finished before the loading is.
        OrbitController.FadeInRings();
        Visualize();
    }

    /// Focus a system — but only one this galaxy actually contains.
    ///
    /// StarOverview.Open focuses whatever system it was handed, and a window can outlive the system it
    /// is showing (delete it from the object panel while its overview is open). Focusing a system that
    /// is no longer in the galaxy leaves the habitable-zone band being built around a pivot that was
    /// destroyed, and the next rebuild framing a system that is not there.
    public void SetFocus(StarSystemData sys)
    {
        if (sys == null) return;
        if (Galaxy != null && !Galaxy.systems.Contains(sys)) return;
        FocusedSystem = sys;
    }

    /// Re-draw the galaxy from the data as it stands now.
    ///
    /// For structural changes the visualizer cannot patch in place — a system deleted out of the galaxy,
    /// or restored back into it (see GalaxyTrash). It is the same full rebuild a save load does, which is
    /// why it is safe: every consumer already has to survive VisualizeGalaxy replacing every GameObject
    /// underneath it, because loading a save does exactly that.
    ///
    /// The focus is re-pointed FIRST. VisualizeGalaxy builds the habitable-zone band around
    /// FocusedSystem, and a system that has just been deleted is still sitting in that field — reading it
    /// would build the band around a system that is no longer in the galaxy.
    public void RebuildVisuals()
    {
        if (Galaxy == null) return;
        if (FocusedSystem == null || !Galaxy.systems.Contains(FocusedSystem)) FocusedSystem = Galaxy.Home;

        // Whatever the camera was locked onto is about to be destroyed and replaced. Remembered as a
        // BODY rather than a Transform, because the body survives the rebuild and its GameObject does
        // not — a follow target left pointing at the old one goes quietly fake-null and the camera stops
        // tracking the planet the player deliberately chose to watch.
        var cam = CameraController.Instance;
        CelestialBody following = null;
        if (cam != null && cam.IsFollowing && cam.followTarget != null)
            foreach (var b in SystemContext.AllBodies())
                if (b.visualObject != null && b.visualObject.transform == cam.followTarget) { following = b; break; }

        Visualize();

        // Three things are parented under SystemParent but built by somebody OTHER than the visualizer,
        // and VisualizeGalaxy destroys every child of it. Each of these only rebuilds when the Galaxy
        // OBJECT changes — which an in-place rebuild is not — so without these calls the galaxy-zoom
        // proxies go stale, every derelict hull in the game disappears for good, and comets stop
        // spawning for the rest of the session.
        GalaxyLOD.RebuildNow();
        DerelictRenderer.RebuildNow();
        CometManager.RebuildNow();

        // Re-point the camera and the floating label at the NEW GameObjects.
        //
        // The FIELD, not FocusAndZoom. FocusAndZoom only skips re-framing when it is already following
        // this exact Transform — and the Transform has just been replaced, so it would fall through to
        // its "frame the whole neighbourhood" branch and throw away whatever zoom the player had set.
        // Deleting an unrelated planet in another system would visibly pull the camera off the world
        // they were watching. Writing the target directly keeps the height exactly where it was;
        // LateUpdate re-centres from there.
        if (following != null && following.visualObject != null)
        {
            cam.followTarget = following.visualObject.transform;
            cam.SetFollow(true);
        }
        else if (cam != null && cam.IsFollowing)
        {
            // The followed world is the one that just left. Release properly rather than leaving
            // `following` true with a destroyed target — which reads as "Follow: on" in the HUD while
            // nothing is being followed, and quietly changes the zoom floor.
            cam.ClearFocus();
        }

        // (Concealment is re-applied by VisualizeGalaxy itself, at the end.)
        var sel = PlanetUI.Selected;
        if (sel != null && sel.visualObject != null) ObjectLabelManager.Instance?.ShowForBody(sel);
        else ObjectLabelManager.Instance?.Hide();
    }

    void Visualize()
    {
        if (systemVisualizer == null) { Debug.LogWarning("SystemVisualizer not assigned!"); return; }
        systemVisualizer.solarSystemGenerator = solarSystemGenerator;
        systemVisualizer.VisualizeGalaxy(Galaxy);
    }
}
