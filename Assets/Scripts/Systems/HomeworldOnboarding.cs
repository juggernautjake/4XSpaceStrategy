using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// THE OPENING — choose a world, name it, found it (2026-10-09)
//
// A new game used to hand the player a finished capital: an owned, settled world with a capitol, a
// shipyard, a laboratory and a power station already standing. Now it opens on the home system with
// nothing claimed, and the first minutes are the player's own decisions, in order:
//
//   ChooseWorld   — the home system is framed with the species' habitable zone on, and only the
//                   starting OPTIONS are ringed: the CRADLE (at the difficulty's floor — Easy 95+,
//                   Medium 80+, Hard 70+) plus, on Easy/Medium, sometimes a second world (Options).
//                   The game is paused. A click opens the world's surface view with a confirmation
//                   card as its side panel (PlanetViewChooseWorld.cs) — "Settle here" opens the naming
//                   window, "Keep looking" goes back to the system — so the player sees the ground first.
//   PlaceCapitol  — the world is claimed and fully surveyed (level 2, every index), and its Surface Map
//                   opens with the Planetary Capitol in hand. The capitol is never in the build menu; it
//                   is placed here, free, and placing it is what settles the world.
//   Farm → Combustion → Mine → Housing ×2 → Shipyard (a new game has no ships; the yard builds them)
//                 — one at a time. A flashing yellow "!" sits on the Build category tab holding the next
//                   structure and on that structure's card. A step counts as soon as the job is on the
//                   build queue, so the player is not left waiting on construction to be told what next.
//
// THE 3D SURFACE VIEW (2026-12-18): the banner's button, the notifications and the claim itself go
// through OpenStep — the camera lands on the world (SurfaceCamera) and the left panel opens on Build,
// on the category holding the step's structure, its card flagged and framed (SurfaceToolsUI.OpenBuildFor).
// Placing there puts the job on the same SurfaceBuildQueue, so Tick sees it exactly as before. The classic
// 2D window is the fallback (the legacy switch, a world with no surface).
//
// RUNTIME-ONLY, like ColonyLanding. Saving is refused until the capitol is down (SaveLoadMenu asks
// BlocksSaving): a save of an unclaimed home system is a state the loader has no answer for, since it
// treats the first player world in the home system as the capital. After the capitol the remaining
// steps are only advice, and losing them to a save/load costs nothing.
// ============================================================================================
// Water (2026-12-09) sits after Farm: a species that drinks (WaterSupply) is asked for its first collector;
// for every other species the step is skipped at once (Tick). Runtime-only, so inserting it is save-safe.
public enum OnboardingStep { None, ChooseWorld, PlaceCapitol, Farm, Water, Combustion, Mine, Housing, Shipyard, Done }

public static class HomeworldOnboarding
{
    /// How many housing TILES the opening asks for ("at least 2 city buildings"). Tiles, not buildings:
    /// housing is painted, and four tiles painted in one stroke are ONE PlacedBuilding (see Have).
    public const int HousingWanted = 2;

    /// The world the generator built for the species. Set by GalaxyGenerator.ForceHomeWorld.
    public static CelestialBody Cradle;

    /// Every world the player may start on: the cradle, plus the second option the start can roll
    /// (GalaxyGenerator.AddSecondOption — another planet or a gas giant's sizable moon, never the cradle's moon). Only these can be chosen, and only these get a green ring
    /// while choosing — a moon of a habitable world is not ringed unless it is one of them.
    public static readonly HashSet<CelestialBody> Options = new HashSet<CelestialBody>();

    public static bool IsOption(CelestialBody b) => b != null && Options.Contains(b);

    /// Drop the last galaxy's cradle and options.
    public static void ForgetWorlds() { Cradle = null; Options.Clear(); }

    public static OnboardingStep Step { get; private set; } = OnboardingStep.None;

    /// The world being founded, once chosen.
    public static CelestialBody World { get; private set; }

    public static System.Action OnChanged;

    public static bool Choosing => Step == OnboardingStep.ChooseWorld;
    public static bool BlocksSaving => Step == OnboardingStep.ChooseWorld || Step == OnboardingStep.PlaceCapitol;
    public static bool AwaitingCapitol(CelestialBody b) => b != null && Step == OnboardingStep.PlaceCapitol && World == b;

    // ---- Phase 1: choosing ----------------------------------------------------------------------

    /// Called once a new galaxy is generated and the intro has handed the camera back.
    public static void BeginNewGame(StarSystemData home)
    {
        ClosePreview();   // a surface view still open from the last game shows a world that is gone
        World = null;
        Step = OnboardingStep.ChooseWorld;

        // Every world in the home system is surveyed to level 1 — the player is choosing between them,
        // and a choice made blind is not a choice. Ratings for the current species are refreshed too.
        if (home != null)
            foreach (var b in home.AllBodies())
            {
                if (b == null) continue;
                b.visited = true;
                b.surveyRows = null;   // re-seeded from the progress below rather than left at 0
                b.explorationProgress = Mathf.Max(b.explorationProgress, 1f);
                if (!b.habitabilityLocked && b.hostStar != null && SpeciesManager.Current != null)
                    b.habitability = Habitability.Rate(b.hostStar, SpeciesManager.Current, b);
            }

        // The camera and the zone wait for the intro to let go of the camera — see FrameIfPending.
        needsFraming = true;
        OnChanged?.Invoke();
    }

    static bool needsFraming;

    /// Close the surface view if it is open (PlanetViewWindow.ClosePreview: drops the selection with it).
    static void ClosePreview()
    {
        var pv = PlanetViewWindow.Instance;
        if (pv != null && pv.IsOpen) pv.ClosePreview();
    }

    /// Frame the home system and switch the species band on, once the genesis sequence has handed the
    /// camera back. Polled by the onboarding UI; does nothing after the first time.
    public static void FrameIfPending()
    {
        if (!needsFraming || GenesisSequence.Running || GenesisCamera.Active) return;
        needsFraming = false;
        if (Step != OnboardingStep.ChooseWorld) return;
        var zone = SystemContext.Zone;
        if (zone != null) { zone.SetSpeciesMode(true); zone.SetVisible(true); }
        CameraController.Instance?.ViewSystem();
        // Paused while choosing: rivals should not expand, and the starting colony ship should not be
        // flown off to settle a world, before the player has a world at all. Claim resumes.
        TimeControl.Pause();
    }

    /// Can this body be a starting world? Any planet or moon of the home system with a surface.
    public static bool Eligible(CelestialBody b, out string why)
    {
        why = null;
        var home = SystemContext.Galaxy != null ? SystemContext.Galaxy.Home : null;
        if (b == null) { why = "nothing there"; return false; }
        if (home == null || b.system != home) { why = "choose a world in your home system"; return false; }
        if (b.type == CelestialBodyType.GasGiant) { why = "a gas giant has no surface to build on"; return false; }
        if (b.type == CelestialBodyType.Asteroid) { why = "an asteroid is too small to found a civilisation on"; return false; }
        // The start decides how many worlds are on offer (GameConfig.SecondOptionChance); the rest of
        // the system is for later.
        if (Options.Count > 0 && !Options.Contains(b))
        { why = "your people can't live there — choose a world with a green ring"; return false; }
        // There has to be ground the capitol fits on, or the opening could never get past it. FindSpot
        // asks CellBuildable, which is SPECIES-AWARE: an aquatic species may put the capitol on water
        // (SurfaceBuildManager.WaterAllowed), so for the Aquarii an ocean world qualifies and for everyone
        // else it still takes dry land.
        //
        // FindSpot also asks the WATER rule (WaterSupply, 2026-12-09): a Terran capitol must stand within
        // reach of a lake or coast. The cradle is exempt when it has no such ground at all (CanPlace lets the
        // founding capitol stand there too), so the species' own world can never refuse its capital.
        if (!SurfaceBuildManager.FindSpot(b, SurfaceBuildingType.PlanetCapitol, out _, out _))
        {
            bool groundOnly = SurfaceBuildManager.FindSpot(b, SurfaceBuildingType.PlanetCapitol, out _, out _,
                                                           SurfaceBuildManager.SpotRule.Ground);
            if (groundOnly && b == Cradle && !WaterSupply.AnySeatSite(b)) return true;
            why = groundOnly ? WaterSupply.SeatRefusal(b)
                : SurfaceBuildManager.AquaticBuilder(b)
                    ? "there is no open ground or water big enough for a capitol"
                    : "there is no dry ground big enough for a capitol";
            return false;
        }
        return true;
    }

    /// The player confirmed the world and its name. Claims it, surveys it fully, and opens its surface
    /// map with the capitol in hand.
    public static void Claim(CelestialBody b, string name)
    {
        if (!Eligible(b, out _)) return;
        string oldName = b.name;
        if (!string.IsNullOrWhiteSpace(name)) b.name = name.Trim();
        // Moons named off the world ("Old-a") follow the new name.
        if (b.moons != null && oldName != b.name)
            foreach (var m in b.moons)
                if (m != null && m.name != null && m.name.StartsWith(oldName + "-"))
                    m.name = b.name + m.name.Substring(oldName.Length);

        b.owner = FactionManager.Player;
        b.birthrightClaim = true;
        MusicDirector.Stinger(MusicStinger.HomeworldFounded);   // a warm flourish over the music (2026-12-14)
        b.claimingFaction = null;
        // LEVEL 2: "give the player access to level 2 survey status on this world, so they can see all
        // the Index information" — before they choose where the capitol goes.
        // Survey.Grant rather than the three fields by hand: the hand version left every site on the
        // homeworld uncharted, and a site must be charted before it can be commissioned — while a deep
        // survey of a world already at 100% could never chart them. Ores go into the Codex as a real
        // deep survey would put them.
        Survey.Grant(b, 2, true);

        // THE HOME MOONS ARE THE CHOSEN WORLD'S. `cradleMoon` (claimable at tech 1, guaranteed
        // terraformable) was stamped on the cradle's moons at generation; it belongs to whatever the
        // player actually founds on. A moon capital's neighbourhood is its planet's other moons.
        var hood = b.parentBody != null ? b.parentBody : b;
        if (b.system != null)
            foreach (var o in b.system.AllBodies())
            {
                if (o == null) continue;
                o.cradleMoon = o.parentBody == hood && o != b;
                // ...and the guarantee that rides with the flag, re-applied for the new home moons the
                // way GalaxyGenerator.Recompute applied it at generation.
                if (o.cradleMoon)
                    o.terraformability = Mathf.Max(o.terraformability, UnitManager.ColonizeMinHabitability + 20f);
            }

        World = b;
        Step = OnboardingStep.PlaceCapitol;

        // The species band was for choosing; from here the band is the star's again.
        var zone = SystemContext.Zone;
        if (zone != null) zone.SetSpeciesMode(false);

        // The starting stock and the starting fleet belong to the chosen world.
        PlayerEconomy.NewGame(b, SpeciesManager.Current);
        UnitManager.Instance?.SetHomePlanet(b, true);
        UnitManager.Instance?.RefreshOwnerRingOf(b);

        TimeControl.Set(1f);
        OnChanged?.Invoke();
        // The choosing preview was the classic window; when the globe takes over it has to go, or it
        // would sit over the surface view.
        if (!SurfaceToolsUI.UseLegacyWindow && SurfaceCamera.CanLand(b)) ClosePreview();
        OpenStep();
    }

    /// Take the player to where the current step is done: the world's 3D surface view, Build tab, on the
    /// category holding the step's structure with its card flagged (the capitol already in hand) — or the
    /// classic window's Build tab when the 3D view can't take it.
    public static void OpenStep()
    {
        var w = World;
        if (w == null) return;
        var focus = Step >= OnboardingStep.PlaceCapitol && Step < OnboardingStep.Done ? Target : null;
        // While siting the capitol, land the surface camera facing where the world's resources cluster, so
        // the player sees good ground straight away (CapitalSiting). Only on the capitol step — later steps
        // keep wherever the player left the camera.
        Vector3? towards = Step == OnboardingStep.PlaceCapitol ? CapitalSiting.ResourceFacing(w) : null;
        if (SurfaceToolsUI.OpenBuildFor(w, focus, towards)) return;
        PlanetViewWindow.Instance?.ShowFor(w, PlanetViewWindow.Tab.Build);
    }

    /// Is the player looking at the world right now — its surface view, or the classic window on it?
    public static bool ViewingWorld
    {
        get
        {
            var w = World;
            if (w == null) return false;
            if (SurfaceCamera.Active && SurfaceCamera.Body == w) return true;
            var pv = PlanetViewWindow.Instance;
            return pv != null && pv.IsOpen && pv.Body == w;
        }
    }

    // ---- Phase 2: the capitol -------------------------------------------------------------------

    /// The capitol is standing. The world becomes the capital.
    public static void CapitolPlaced(CelestialBody b)
    {
        if (!AwaitingCapitol(b)) return;
        b.settled = true;
        b.cities = 1;
        b.population = Population.HomeStart(SpeciesManager.Current);
        if (!b.buildings.Contains((int)BuildingType.City)) b.buildings.Add((int)BuildingType.City);
        b.claimProgress = Colony.ClaimProgress(b);
        Step = OnboardingStep.Farm;

        SimpleAudio.Instance?.PlayNotify(NotifKind.Victory);
        NotificationManager.Instance?.Push($"{b.name} is your capital",
            Instruction(), OpenStep, NotifKind.Victory);
        PlanetViewWindow.Instance?.RefreshIfShowing(b);
        OnChanged?.Invoke();
    }

    // ---- Phase 3: the first buildings -----------------------------------------------------------

    /// The structure the current step is asking for, or null.
    public static SurfaceBuildingType? Target
    {
        get
        {
            switch (Step)
            {
                case OnboardingStep.PlaceCapitol: return SurfaceBuildingType.PlanetCapitol;
                case OnboardingStep.Farm: return SurfaceBuildingType.Farm;
                case OnboardingStep.Water: return WaterStepType(World);
                case OnboardingStep.Combustion: return PowerStepType(World);
                case OnboardingStep.Mine: return SurfaceBuildingType.Mine;
                case OnboardingStep.Housing: return HousingType(World);
                case OnboardingStep.Shipyard: return SurfaceBuildingType.SurfaceShipyard;
                default: return null;
            }
        }
    }

    /// The structure to flag on THIS world's Build tab, if any.
    public static SurfaceBuildingType? TargetOn(CelestialBody b)
        => b != null && b == World && Step >= OnboardingStep.PlaceCapitol && Step < OnboardingStep.Done ? Target : null;

    /// The housing the opening asks for on this world: City blocks under a Planet Capitol (the founded
    /// capital always has one), Habitats under a landed colony ship — the tray offers only one of the two
    /// (SurfaceBuildManager.OfferedOn).
    static SurfaceBuildingType HousingType(CelestialBody b)
        => SurfaceBuildManager.HasCapitol(b) ? SurfaceBuildingType.CityBlock : SurfaceBuildingType.Habitat;

    static bool IsHousing(SurfaceBuildingType t)
        => t == SurfaceBuildingType.Habitat || t == SurfaceBuildingType.CityBlock;

    /// The water step asks for a Desalination Plant where the coast allows one, else a Hydro Pump; either
    /// collector satisfies it (Have).
    static SurfaceBuildingType WaterStepType(CelestialBody b)
        => b == null || Possible(b, SurfaceBuildingType.DesalinationPlant) || !Possible(b, SurfaceBuildingType.HydroPump)
            ? SurfaceBuildingType.DesalinationPlant : SurfaceBuildingType.HydroPump;

    /// Built or on the build queue — counted in UNITS: a painted building counts its TILES (four habitat
    /// tiles painted in one go are one PlacedBuilding, and must satisfy "build 2"), a fixed one counts once.
    /// The housing step accepts either kind of housing, so a world that changed seat mid-step still counts.
    static int Have(CelestialBody b, SurfaceBuildingType t)
    {
        bool housing = IsHousing(t);
        bool water = WaterSupply.IsCollector(t);
        int n = 0;
        foreach (var p in SurfaceBuildManager.On(b))
            if (p != null && (p.Type == t || (housing && IsHousing(p.Type)) || (water && WaterSupply.IsCollector(p.Type))))
                n += ColonyFacilities.Units(p);
        var jobs = SurfaceBuildQueue.Peek(b);
        if (jobs != null)
            foreach (var j in jobs)
                if (j != null && (j.type == t || (housing && IsHousing(j.type)) || (water && WaterSupply.IsCollector(j.type))))
                    n += j.fixedFootprint || j.cells == null ? 1 : Mathf.Max(1, j.cells.Count);
        // A world that already HAS a yard (shipyardLevel, from any path) cannot place a second one —
        // SurfaceBuildManager.CanPlaceType refuses it — so without this the Shipyard step could never be
        // met and the opening would sit on it forever.
        if (t == SurfaceBuildingType.SurfaceShipyard && b.shipyardLevel >= 1) n = Mathf.Max(n, 1);
        return n;
    }

    /// Can this structure be built anywhere on this world at all?
    ///
    /// It used to ask only whether some ground cleared the index floor, which said yes to a farm on a
    /// world whose only fertile tiles were under the sea and a mine whose only seam was offshore, and
    /// for a species that cannot build on water the step then waited forever. Now it asks the placement
    /// rule itself (SurfaceBuildManager.CellBuildable: index, water and the aquatic allowance), so an
    /// Aquarii kelp farm on open water counts and a Terran farm on the same water does not.
    ///
    /// Scanning a world is not free (the index is sampled per tile), and the UI asks every frame through
    /// Target, so the answer is cached per world and class for a few seconds.
    static bool Possible(CelestialBody b, SurfaceBuildingType t)
    {
        var info = SurfaceBuildingDatabase.Get(t);
        if (b?.surface == null || info == null) return false;
        if (!SpeciesEconomy.Available(t)) return false;   // a type the player's race never builds (SpeciesEconomy)
        // ...or one the player can't put up at all right now: retired, not offered on this world, or behind a
        // tech (2026-12-18: the power roster is being reshuffled — the Combustion Plant may become a
        // pre-space-age building — and a step asking for something unbuildable would wait forever).
        if (!Offered(b, t)) return false;
        if (info.index != SurfaceIndexKind.None && !GameMode.DevMode &&
            SurfaceIndex.Best(b, info.index) < SurfaceIndex.Floor(info.index)) return false;

        var key = (b, t);
        if (possibleCache.TryGetValue(key, out var hit) && Time.unscaledTime < hit.until) return hit.ok;

        bool ok;
        if (info.drawMode == BuildDrawMode.Fixed)
            ok = SurfaceBuildManager.FindSpot(b, t, out _, out _);
        else
        {
            var taken = SurfaceBuildManager.Occupied(b);
            int need = Mathf.Max(1, info.minTiles), found = 0;
            for (int x = 0; x < b.surface.width && found < need; x++)
                for (int y = 0; y < b.surface.height && found < need; y++)
                    if (!taken.Contains(new Vector2Int(x, y)) && SurfaceBuildManager.CellBuildable(b, info, x, y, out _))
                        found++;
            ok = found >= need;
        }
        possibleCache[key] = (Time.unscaledTime + PossibleCacheSeconds, ok);
        return ok;
    }

    /// Is this class on the player's build list for this world at all (not retired, offered here, its tech
    /// researched)? Read from the data, so a roster change moves the opening along with it.
    static bool Offered(CelestialBody b, SurfaceBuildingType t)
    {
        var info = SurfaceBuildingDatabase.Get(t);
        if (info == null || info.retired) return false;
        if (!SurfaceBuildManager.OfferedOn(b, t)) return false;
        if (!string.IsNullOrEmpty(info.requiredTech) && !GameMode.DevMode && !TechManager.IsResearched(info.requiredTech)) return false;
        return true;
    }

    /// "Agriculture tab" — the Build category the structure is listed under (its data, not a fixed word).
    static string TabOf(SurfaceBuildingType t)
    {
        var info = SurfaceBuildingDatabase.Get(t);
        if (info == null) return "Build tab";
        string n = SurfaceBuildingCategoryStyle.Name(info.category);
        return n.Length > 1 ? char.ToUpper(n[0]) + n.Substring(1).ToLowerInvariant() + " tab" : n + " tab";
    }

    const float PossibleCacheSeconds = 8f;
    static readonly Dictionary<(CelestialBody, SurfaceBuildingType), (float until, bool ok)> possibleCache =
        new Dictionary<(CelestialBody, SurfaceBuildingType), (float, bool)>();

    // ---- The power step ----
    //
    // The opening asks for a Combustion Plant because it lights a young grid on almost any ground. Not on
    // a world with no mineral ground to burn, and an ocean world can be one: the Aquarii cradle is open
    // sea with a scatter of islands. Skipping the step there would leave a new player with no power and
    // no word about it, so instead the step asks for the first plant this world CAN take, in the order a
    // new colony would want them: a steam turbine (an aquatic species may moor one at sea), a seafloor or
    // land geothermal plant, then wind, sun and a dam. Only a world that can site none of them skips it.
    // 2026-12-18: the Combustion Plant and Steam Turbine are Pre-Space Age only (SurfaceBuildingInfo.preSpaceAgeOnly),
    // so a space-age player is asked for the first of these instead; the Fission Reactor (a starting tech, any
    // ground) is the last resort.
    static readonly SurfaceBuildingType[] PowerFallbacks =
    {
        SurfaceBuildingType.SteamTurbine, SurfaceBuildingType.GeothermalPlant, SurfaceBuildingType.WindFarm,
        SurfaceBuildingType.SolarArray, SurfaceBuildingType.HydroPlant, SurfaceBuildingType.FissionReactor,
    };

    /// The plant the power step asks for on this world: the Combustion Plant wherever one can stand.
    static SurfaceBuildingType PowerStepType(CelestialBody b)
    {
        // A race that never builds one (SpeciesEconomy: the Sylvans) goes straight to the fallbacks.
        bool combustionOk = SpeciesEconomy.Available(SurfaceBuildingType.CombustionPlant)
                            && SurfaceBuildingDatabase.EraAllows(SurfaceBuildingType.CombustionPlant);
        if (b == null && combustionOk) return SurfaceBuildingType.CombustionPlant;
        if (b != null && combustionOk && Possible(b, SurfaceBuildingType.CombustionPlant)) return SurfaceBuildingType.CombustionPlant;   // Possible asks Offered too
        if (b == null) return SurfaceBuildingType.WindFarm;
        foreach (var t in PowerFallbacks)
            if (SurfaceBuildManager.CanPlaceType(b, t, out _) && Possible(b, t)) return t;
        return SurfaceBuildingType.CombustionPlant;   // nothing fits: Tick skips the step
    }

    static float nextCheck;

    /// Advance when the current step's structure exists. Polled by the onboarding UI, a few times a second.
    public static void Tick()
    {
        if (World == null || Step < OnboardingStep.Farm || Step >= OnboardingStep.Done) return;
        if (Time.unscaledTime < nextCheck) return;
        nextCheck = Time.unscaledTime + 0.3f;

        // A world lost or abandoned mid-tutorial ends the tutorial rather than nagging about it.
        if (World.owner != FactionManager.Player) { Step = OnboardingStep.Done; OnChanged?.Invoke(); return; }

        var before = Step;
        while (Step >= OnboardingStep.Farm && Step < OnboardingStep.Done)
        {
            // A species that does not drink skips the water step outright.
            if (Step == OnboardingStep.Water && !WaterSupply.PlayerNeeds) { Step++; continue; }
            var t = Target;
            if (!t.HasValue) break;
            int want = Step == OnboardingStep.Housing ? HousingWanted : 1;
            // A step this world cannot satisfy (a farm on a world with no fertile ground, a mine with no
            // mineral ground) is skipped, or the opening would sit on it forever.
            if (Have(World, t.Value) < want && Possible(World, t.Value)) break;
            Step++;
        }
        if (Step == before) return;

        SimpleAudio.Instance?.PlayNotify(NotifKind.Info);
        if (Step == OnboardingStep.Done)
            NotificationManager.Instance?.Push("Your capital is under way",
                "That's the foundation: food, power, metal, housing and a shipyard. The rest of the galaxy is yours to find.",
                null, NotifKind.Victory);
        else
            NotificationManager.Instance?.Push("Next", Instruction(), OpenStep, NotifKind.Info);
        PlanetViewWindow.Instance?.RefreshIfShowing(World);
        OnChanged?.Invoke();
    }

    /// One line on what to do now, for the banner and the notifications.
    public static string Instruction()
    {
        string w = World != null ? World.name : "your world";
        switch (Step)
        {
            case OnboardingStep.ChooseWorld:
                return Options.Count > 1
                    ? $"Choose your starting world: click one of the {Options.Count} worlds with a green ring to look it over."
                    : "Your starting world has a green ring: click it to look it over, then settle it.";
            case OnboardingStep.PlaceCapitol:
            {
                string lead = World != null && SurfaceBuildManager.AquaticBuilder(World)
                    ? $"Choose where to place your capital on {w}: click the ground with the Planet Capitol in hand ({TabOf(SurfaceBuildingType.PlanetCapitol)}). " +
                      $"The {SurfaceBuildManager.BuilderName(World)} can build on water, so open sea is fine."
                    : $"Choose where to place your capital on {w}: click the ground with the Planet Capitol in hand ({TabOf(SurfaceBuildingType.PlanetCapitol)}).";
                // Tell the player what this world offers and what's thin, so "where do I build?" has an answer
                // (CapitalSiting). The camera is already pointed at the resource-dense region by OpenStep.
                string read = CapitalSiting.Assess(World);
                return string.IsNullOrEmpty(read) ? lead : lead + "  " + read;
            }
            case OnboardingStep.Farm:
                return World != null && SurfaceBuildManager.AquaticBuilder(World)
                    ? $"Place a Farm ({TabOf(SurfaceBuildingType.Farm)}) — paint as many tiles as you like. On water it is a kelp bed."
                    : $"Place a Farm ({TabOf(SurfaceBuildingType.Farm)}) — paint as many tiles as you like.";
            case OnboardingStep.Water:
                return WaterStepType(World) == SurfaceBuildingType.HydroPump
                    ? $"Your people drink water every day. Place a Hydro Pump ({TabOf(SurfaceBuildingType.HydroPump)}) within {DesignBalance.Current.pumpLakeReach} tiles of a lake or river."
                    : $"Your people drink water every day. Place a Desalination Plant ({TabOf(SurfaceBuildingType.DesalinationPlant)}) on the coast, with a tile beside the sea.";
            case OnboardingStep.Combustion:
            {
                var plant = PowerStepType(World);
                string pn = SurfaceBuildingDatabase.Get(plant).name;
                if (plant == SurfaceBuildingType.CombustionPlant) return $"Place a {pn} ({TabOf(plant)}).";
                // Why not the Combustion Plant: a race that never builds one, a world with no fuel for it — or
                // (no reason given) it simply isn't on the player's list any more.
                string why = !SpeciesEconomy.Available(SurfaceBuildingType.CombustionPlant)
                    ? " — your people grow their power from sun, wind and water"
                    : World != null && Offered(World, SurfaceBuildingType.CombustionPlant)
                        ? " — there is no mineral ground here to fuel a Combustion Plant" : "";
                return $"Place a {pn} ({TabOf(plant)})" + why +
                       (World != null && SurfaceBuildManager.WaterAllowed(World, SurfaceBuildingDatabase.Get(plant))
                           ? $"; the {SurfaceBuildManager.BuilderName(World)} can build it on water." : ".");
            }
            case OnboardingStep.Mine:
                return World != null && SurfaceBuildManager.AquaticBuilder(World)
                    ? $"Place a Mine ({TabOf(SurfaceBuildingType.Mine)}) on bright Mineral ground — mines need land, so look to the islands."
                    : $"Place a Mine ({TabOf(SurfaceBuildingType.Mine)}) on bright Mineral ground.";
            case OnboardingStep.Housing:
            {
                var ht = HousingType(World);
                int have = World != null ? Mathf.Min(HousingWanted, Have(World, ht)) : 0;
                string hn = ht == SurfaceBuildingType.CityBlock ? "City" : "Habitat";
                return $"Paint {HousingWanted} {hn} tiles for your people ({TabOf(ht)}) — in one stroke or several — {have}/{HousingWanted}.";
            }
            case OnboardingStep.Shipyard: return $"Place a Shipyard ({TabOf(SurfaceBuildingType.SurfaceShipyard)}) — your first ships are built there.";
            default: return "";
        }
    }

    /// A new galaxy or a loaded save ends any opening in progress.
    public static void Reset()
    {
        possibleCache.Clear();
        // A surface view left open on a candidate is showing the choosing card; the choice is over.
        if (Step == OnboardingStep.ChooseWorld) ClosePreview();
        Step = OnboardingStep.None;
        World = null;
        needsFraming = false;
        var zone = SystemContext.Zone;
        if (zone != null) zone.SetSpeciesMode(false);
        OnChanged?.Invoke();
    }
}
