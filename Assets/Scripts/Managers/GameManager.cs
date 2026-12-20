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
    public void GenerateStartingSystem() => GenerateGalaxy(AIDifficulty.RecommendedSystems(AIDifficulty.EmpireCount));   // 2026-12-19: room for every rival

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
        // Paused from this call, not from the coroutine's first frame: the menus that start a game close
        // through EscapeMenu.Close, which resumes the last session's speed for a frame otherwise.
        TimeControl.Pause();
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
            // The sequence's own flags, if it was cut off mid-load (an exception, a StopCoroutine).
            if (GenesisSequence.Running) GenesisSequence.Instance?.Abort();
            // ...and the title theme must not outlive the menu that started this load (2026-12-14). The
            // sequence's own End cue hands the music to the game; this covers a load with no sequence.
            if (MusicDirector.Context == MusicContext.Menu) MusicDirector.SetContext(MusicContext.Gameplay);
            // Time is deliberately NOT restarted here (2026-12-13): a new game stays paused until the
            // player chooses a cradle world, and HomeworldOnboarding.Claim is what starts the clock.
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

        SandboxMode.Set(false);   // a generated galaxy is an ordinary game (2026-12-18)
        ResearchManager.NewGame();
        EmpireTech.Reset();
        TechManager.Reset();
        CoreSystems.NewGame();   // starting techs + the empire-creation choices, designs, debris, planet HP (2026-12-08)
        AncientLore.Reset();
        AncientClues.Reset();
        GameCalendar.Reset();   // a new game starts on Year 0001, Month 01, Day 01
        VictoryConfig.NewGame();   // 2026-12-20: clear "already won" flags; the wizard owns the chosen set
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
        GroundWar.Reset();              // 2026-12-18 ground warfare G1: divisions, garrisons, regions, battles
        ShipRepair.Reset();             // 2026-12-14: ...and the repair cache keyed on the old ships
        IndexToggles.ResetAll();        // ...and which index overlays were up, which is keyed on bodies

        // Every rival needs a system of its own beside the player's (2026-12-19 rival audit: the default 5
        // systems with 5 rivals left two empires homeless). The wizard already asks for enough; this is the floor.
        int count = GalaxyGenerator.ClampSystems(Mathf.Max(systemCount, AIDifficulty.MinSystems(AIDifficulty.EmpireCount)));

        // PAUSED FOR THE WHOLE LOAD, and until the player has chosen a cradle (2026-12-13). The start menu
        // pauses on open, but New Game can also be started from a running game's Escape menu.
        TimeControl.Pause();
        // Belt and braces with ProjectSettings' Run In Background: an alt-tab during the load must not
        // stop the player loop (that was the 41 s / 95 s "single frame" in the 2026-12-13 log).
        Application.runInBackground = true;

        // The last game's ships go now, not after the galaxy is built: the live view starts at 0%, and
        // they would otherwise be filmed parked where the new home system forms. NewGame(home) below
        // sets the real home planet.
        UnitManager.Instance?.NewGame(null);

        var vis = systemVisualizer;
        var seq = GenesisSequence.Instance;
        if (vis == null || seq == null || GenesisCamera.Instance == null)
        {
            // An unusual scene with no visualizer or no sequence: build everything, show it, hand it over.
            var g = GalaxyGenerator.Begin(solarSystemGenerator);
            for (int i = 0; i < count; i++)
            {
                var st = GalaxyGenerator.AddSystemStepped(g, solarSystemGenerator, i, count);
                while (st.MoveNext()) yield return st.Current;
                screen?.Report((i + 1) / (float)count * 0.9f, $"Forming star system  {i + 1} / {count}");
            }
            GalaxyGenerator.Finish(g, SpeciesManager.Current, count);
            Galaxy = g;
            FocusedSystem = Galaxy.Home;
            Visualize();
            var hp = FindHomePlanet();
            PlayerEconomy.NewGame(hp, SpeciesManager.Current);
            UnitManager.Instance?.NewGame(hp);
            FactionAI.NewGame(Galaxy);
            ResetForNewGalaxy();
            if (hp != null) SnapCameraToHome(hp, 0f);
            TimeControl.Pause();   // SnapCameraToHome starts the clock; the cradle choice starts it here
            screen?.Close();
            HomeworldOnboarding.BeginNewGame(Galaxy.Home);
            onDone?.Invoke();
            yield break;
        }

        // ============================================================================================
        // THE LOAD, REBUILT (2026-12-13)
        //
        //   0%   The home star appears and grows. The home cluster is rolled in Begin, before any world,
        //        so it can be on screen from the first frame while the home system is generated.
        //   18%  The home system exists: the camera pulls back to it and its planets appear one by one,
        //        most massive first, then the moons and asteroids together, then the orbit lines. 100%.
        //
        // Every other system is generated UNDERNEATH that, a few milliseconds per frame, and the bar can
        // never run ahead of it: GenesisSequence.Tick takes a cap derived from how much of the galaxy
        // exists. Nothing in this loop does more than one slice of work per frame, so the bar and the
        // animation keep moving the whole way — which is what the old 63% freeze was not doing.
        //
        // The old stall itself (41 s and 95 s "single frames") was the window losing focus with Run In
        // Background off: Unity stops the player loop, and the next frame's unscaled delta carries the
        // whole gap. Run In Background is on now (ProjectSettings), and nothing below integrates an
        // uncapped delta — Tick is handed at most a tenth of a second per frame.
        // ============================================================================================
        var galaxy = GalaxyGenerator.Begin(solarSystemGenerator);
        screen?.Report(0f, "Seeding " + galaxy.name);

        // Orbit rings OFF before anything is drawn; the last beat gives them back.
        OrbitController.SetRevealAlpha(0f);

        vis.solarSystemGenerator = solarSystemGenerator;
        vis.BeginGalaxy(galaxy);
        GenesisReveal.BeginForming();   // hides the galactic core until the end
        screen?.SwitchToLiveView();

        Vector3 homePos = GalaxyGenerator.PositionOf(galaxy, 0, count);
        var homeStar = galaxy.homeStars != null && galaxy.homeStars.Count > 0 ? galaxy.homeStars[0] : null;
        var forming = vis.CreateFormingStar(homeStar, homePos);
        seq.BeginStar(forming, homeStar);

        // One frame of work at a time, never more than ~8 ms of generation per frame.
        const double SliceMs = 8.0;
        var sw = new System.Diagnostics.Stopwatch();

        float Dt() => Mathf.Min(Time.unscaledDeltaTime, 0.1f);
        string Line(int n) => count > 1 ? $"{seq.Caption}   ·   galaxy {n} / {count}" : seq.Caption;

        // ---- 0% → 18%: the home system's data, while its star grows -------------------------------
        {
            var step = GenProfiler.Watch($"system 1/{count}",
                                         GalaxyGenerator.AddSystemStepped(galaxy, solarSystemGenerator, 0, count));
            int steps = 0;
            bool more = true;
            while (more)
            {
                sw.Restart();
                while (more && sw.Elapsed.TotalMilliseconds < SliceMs) { more = step.MoveNext(); steps++; }
                // How far through the home system we are is not knowable in advance (its size falls out
                // of its star's mass), so the cap approaches the star beat's end and never reaches it.
                float est = 1f - Mathf.Exp(-steps / 120f);
                screen?.Report(seq.Tick(Dt(), GenesisSequence.StarEnd * 0.95f * est), Line(0));
                yield return null;
            }
        }
        GalaxyGenerator.FinishHome(galaxy, SpeciesManager.Current, count);
        Galaxy = galaxy;
        FocusedSystem = galaxy.Home;

        // Let the star finish growing before the real one replaces it, so the swap is never a jump.
        while (!seq.StarFormed)
        {
            screen?.Report(seq.Tick(Dt(), GenesisSequence.StarEnd * 0.97f), Line(1));
            yield return null;
        }

        // ---- The real home system replaces the forming star ---------------------------------------
        var home = galaxy.Home;
        if (forming != null) DestroyImmediate(forming);   // before AddSystem: the real star keeps visualObject
        vis.AddSystem(home);
        GenesisReveal.ConcealHomeWorlds(home);
        vis.BuildFocusZone(galaxy);
        if (SystemContext.Zone != null) SystemContext.Zone.SetVisible(false);   // HomeworldOnboarding shows it
        // Faces, one world per frame: these are the subject of the shot, and each is a full texture build.
        {
            var homeBodies = new List<CelestialBody>(home.AllBodies());
            var faces = vis.FacesStepped(homeBodies, null, 1);
            sw.Restart();
            while (faces.MoveNext())
            {
                if (sw.Elapsed.TotalMilliseconds < SliceMs) continue;
                screen?.Report(seq.Tick(Dt(), GenesisSequence.StarEnd), Line(1));
                yield return null;
                sw.Restart();
            }
        }
        seq.SetSystem(home);

        // ---- 18% → 100%: the home system forms while the galaxy is built behind it ----------------
        int built = 1;
        float CapFor(float f) => GenesisSequence.StarEnd
            + (GenesisSequence.SmallEnd - 0.01f - GenesisSequence.StarEnd) * Mathf.Clamp01(f);

        for (int i = 1; i < count; i++)
        {
            var step = GenProfiler.Watch($"system {i + 1}/{count}",
                                         GalaxyGenerator.AddSystemStepped(galaxy, solarSystemGenerator, i, count));
            int steps = 0;
            bool more = true;
            while (more)
            {
                sw.Restart();
                while (more && sw.Elapsed.TotalMilliseconds < SliceMs) { more = step.MoveNext(); steps++; }
                float inSystem = 0.9f * (1f - Mathf.Exp(-steps / 120f));
                float restFrac = (i - 1 + inSystem) / Mathf.Max(1, count - 1);
                screen?.Report(seq.Tick(Dt(), CapFor(restFrac)), Line(built));
                yield return null;
            }
            built = i + 1;
        }

        // ---- Everything that needs the whole galaxy ------------------------------------------------
        GalaxyGenerator.FinishRest(galaxy, SpeciesManager.Current);
        screen?.Report(seq.Tick(Dt(), CapFor(1f)), Line(built));
        yield return null;

        // The other systems' objects, one system per frame, concealed as they are built. See
        // GenesisReveal.ConcealSystemVisuals for why only the VISUALS are hidden here.
        var rest = new List<CelestialBody>();
        for (int i = 0; i < galaxy.systems.Count; i++)
        {
            var sys = galaxy.systems[i];
            if (sys == home) continue;
            vis.AddSystem(sys);
            GenesisReveal.ConcealSystemVisuals(sys);
            foreach (var b in sys.AllBodies()) if (b != null) rest.Add(b);
            screen?.Report(seq.Tick(Dt(), CapFor(1f)), Line(built));
            yield return null;
        }

        var homePlanet = FindHomePlanet();
        PlayerEconomy.NewGame(homePlanet, SpeciesManager.Current);
        UnitManager.Instance?.NewGame(homePlanet);
        // After every system's visuals exist (the seeded worlds get owner rings) and BEFORE any system is
        // concealed by data — FactionAI will not plant a capital on a hidden world.
        FactionAI.NewGame(Galaxy);
        GenesisReveal.ConcealOthers(galaxy);

        {
            var faces = vis.FacesStepped(rest, null, 4);
            sw.Restart();
            while (faces.MoveNext())
            {
                if (sw.Elapsed.TotalMilliseconds < SliceMs) continue;
                screen?.Report(seq.Tick(Dt(), CapFor(1f)), Line(built));
                yield return null;
                sw.Restart();
            }
        }
        VisibilityService.ApplyAll();
        // Caches keyed on the galaxy REFERENCE were built when it held no systems (BeginGalaxy), and the
        // reference has not changed since — so they have to be told. Same calls RebuildVisuals makes.
        GalaxyLOD.RebuildNow();
        DerelictRenderer.RebuildNow();
        CometManager.RebuildNow();
        ResetForNewGalaxy();

        // ---- The last beats run free: moons and asteroids, then the orbit lines, then 100% ---------
        while (!seq.Done)
        {
            screen?.Report(seq.Tick(Dt(), 1f), seq.Caption);
            yield return null;
        }
        screen?.Report(1f, "");

        // Titles over the finished system; the galaxy arrives; the camera goes back to the player.
        var fin = seq.Finish(home);
        while (fin.MoveNext()) yield return fin.Current;

        // THE OPENING: frame the home system with the species' zone on and ask for a starting world.
        // Time stays paused until the player has chosen (HomeworldOnboarding.Claim starts it).
        HomeworldOnboarding.BeginNewGame(Galaxy.Home);
        onDone?.Invoke();
    }

    /// Everything that belonged to the previous galaxy and has to go once the new one exists.
    void ResetForNewGalaxy()
    {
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

        SandboxMode.Set(false);   // a generated galaxy is an ordinary game (2026-12-18)
        ResetGameState();
        // A system per rival beside the player's (2026-12-19 rival audit; AIDifficulty.MinSystems).
        systemCount = Mathf.Max(systemCount, AIDifficulty.MinSystems(AIDifficulty.EmpireCount));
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

    /// The per-game state a new game starts from (GenerateGalaxy and GenerateSandbox).
    void ResetGameState()
    {
        ResearchManager.NewGame();
        EmpireTech.Reset();
        TechManager.Reset();
        CoreSystems.NewGame();   // starting techs + the empire-creation choices, designs, debris, planet HP (2026-12-08)
        AncientLore.Reset();
        AncientClues.Reset();
        // AncientClues.Reset above re-scatters the ten Vael fragments (SeedGalaxy, in Generate).
        GameCalendar.Reset();   // a new game starts on Year 0001, Month 01, Day 01
        VictoryConfig.NewGame();   // 2026-12-20: clear "already won" flags (sandbox overrides to none below)

        // Every derived-per-world cache is keyed on a CelestialBody REFERENCE, so a galaxy that is being
        // replaced would otherwise keep every one of its worlds alive in a static dictionary for the rest
        // of the session — and, worse, a fresh body that happened to reuse an old id could read the dead
        // world's plate layout. Cleared together because they are one family: the survey bands, the plate
        // geometry and the geothermal field are all derived from the same worlds.
        SurfaceIndex.InvalidateAll();
        TectonicsMap.InvalidateAll();
        EarthquakeManager.ResetAll();   // ...and the quake clock, which is keyed on bodies too
        CombatManager.ResetAll();       // ...and every ship's firing state, plus whatever is in the air
        GroundWar.Reset();              // 2026-12-18 ground warfare G1: divisions, garrisons, regions, battles
        ShipRepair.Reset();             // 2026-12-14: ...and the repair cache keyed on the old ships
        IndexToggles.ResetAll();        // ...and which index overlays were up, which is keyed on bodies
        HomeworldOnboarding.Reset();
        HomeworldOnboarding.ForgetWorlds();
    }

    // ============================================================================================
    // SANDBOX START (2026-12-18, decisions item "Sandbox Mode start"): "Just load into a basic star system
    // with no planets." One system, its star(s) rolled like a home cluster, every generated world thrown
    // away; the player's empire owns the system but no world (no capital, so no opening tutorial and
    // nothing blocks saving). The rivals get their races (FactionAI.NewGame) but find nowhere to settle.
    // Everything is unlocked (SandboxMode). The Sandbox window adds planets, systems and ships.
    // ============================================================================================
    public void GenerateSandbox()
    {
        if (solarSystemGenerator == null) { Debug.LogError("Assign SolarSystemGenerator in Inspector!"); return; }
        if (generating) return;
        ResetGameState();
        VictoryConfig.DisableAll();      // 2026-12-20: sandbox is endless — no victory conditions
        AIDifficulty.ResetToNormal();   // 2026-12-18b: the wizard sets the sliders; the sandbox skips the wizard
        UnitManager.Instance?.NewGame(null);

        var g = GalaxyGenerator.Begin(solarSystemGenerator);
        GalaxyGenerator.AddSystem(g, solarSystemGenerator, 0, 1);
        var home = g.systems[0];
        home.bodies.Clear();          // a star and nothing else
        home.isHome = true;
        home.owner = FactionManager.Player;
        home.visited = true;
        g.homeIndex = 0;
        Galaxy = g;
        FocusedSystem = home;
        Visualize();
        GalaxyLOD.RebuildNow();       // the camera's system framing reads it (ViewSystem below)

        PlayerEconomy.NewGame(null, SpeciesManager.Current);
        FactionAI.NewGame(Galaxy, dropHomeless: false);   // the Sandbox window gives the races their worlds
        ResetForNewGalaxy();
        SandboxMode.Set(true);        // after ResetForNewGalaxy: the grant is this game's real tech set
        if (MusicDirector.Context == MusicContext.Menu) MusicDirector.SetContext(MusicContext.Gameplay);
        CameraController.Instance?.ViewSystem();
        TimeControl.Set(1f);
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
