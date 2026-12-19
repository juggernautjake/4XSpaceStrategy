using System.Collections.Generic;
using UnityEngine;

// Builds a whole galaxy of static star systems arranged around a central supermassive object.
// Guarantees the home system has a planet that is >=85% habitable for the player's species (the
// starting home world), owned by the player along with its 1-3 moons. Everything else starts owned
// by NPC factions or unclaimed.
public static class GalaxyGenerator
{
    /// Generate a whole galaxy in one call. Unchanged behaviour — it is now expressed as the three
    /// phases below so a loading screen can drive the same work a step at a time and report real
    /// progress. Anything that does not need progress should keep calling this.
    public static Galaxy Generate(SolarSystemGenerator gen, int systemCount, Species homeSpecies)
    {
        int count = ClampSystems(systemCount);
        var galaxy = Begin(gen);
        for (int i = 0; i < count; i++) AddSystem(galaxy, gen, i, count);
        Finish(galaxy, homeSpecies, count);
        return galaxy;
    }

    public static int ClampSystems(int systemCount) => Mathf.Clamp(systemCount, 1, 12);

    /// Phase 1 — the empty galaxy: its name, its seed, its core.
    ///
    /// NO LONGER TAKES A PLANET COUNT. It used to set the system generator's min/max body count from the
    /// New Game menu's "average planets per system" slider. Both are gone: a system's size now falls out
    /// of the Solar System Mass allowance its star or stars fund (see SolarSystemGenerator), and a
    /// slider that demanded four planets from a red dwarf that could only afford two would either be
    /// ignored or would break the ceiling — and either way one of the two rules would be a lie.
    public static Galaxy Begin(SolarSystemGenerator gen)
    {
        NameGenerator.Reset();   // fresh unique-name registry for this galaxy

        var galaxy = new Galaxy();
        galaxy.name = NameGenerator.GalaxyName();
        galaxy.visualSeed = Random.Range(1, 1000000);
        galaxy.center = StarDatabase.BlackHole();
        galaxy.center.visualScale = 6f;
        // The core is named FOR its galaxy — "The Aureth Veil Core" — so the widest zoom reads as one
        // named place rather than a generic black hole floating in a generic galaxy.
        galaxy.center.name = $"{galaxy.name} Core";
        galaxy.centerPosition = Vector3.zero;

        // The home cluster, rolled here so the loading screen can show the real sun(s) while the galaxy
        // builds. Almost always one star; occasionally a bound binary or (rarer still) a trinary.
        galaxy.homeStars = RollHomeCluster();
        return galaxy;
    }

    // Almost always a single sun; occasionally a binary, rarely a trinary — same low rate shape as an
    // ordinary system's cluster roll (RollStarSystem/RollClusterStarType), but every home sun stays a
    // pleasant G or K. That restriction is what keeps the difficulty's habitability guarantee (below,
    // ForceHomeWorld) holding for 2 or 3 suns exactly as it does for 1: StarDatabase.Combine takes the
    // zone from the HOTTEST sun, and a G or K primary always has one, so the cradle never needs to be
    // capped back down to binary.
    //
    // THE PRIMARY IS G FOR TERRANS, ALWAYS. "Terran Home Star should be a G type, same as our Sol in
    // real life" — and that is the same reasoning as the mass-1 cradle a few dozen lines down. The
    // Terran start is the game's Earth-and-Sun reference point, and a reference point that came out a K
    // dwarf half the time would not be one. Every other species keeps the coin flip, so their cradles
    // still vary between an orange and a yellow sun.
    //
    // Only the PRIMARY is pinned. A Terran binary's second sun is rolled as before, so the rare
    // multiple-star home still reads as two different suns rather than two identical ones.
    //
    // EACH SPECIES ITS OWN KIND OF SUN (2026-12-15). The species' zone is the same interval of R around
    // every star (Habitability.ZoneRel), so any star with light can host any cradle — which makes the
    // home star a statement about the species rather than a constraint on it. Species.homeStarTypes:
    // Pyrothians under a bright F or G, Sylvans under a G or F (photosynthesis wants light), Aquarii under a
    // G or K, Cryithn under a long-lived K or M (ancient minds, a dim sun that outlives every other), and
    // Terrans a G primary as before. Same one draw per sun as the old G/K coin flip.
    static readonly StarType[] DefaultHomeStars = { StarType.G, StarType.K };

    static List<StarData> RollHomeCluster()
    {
        float c = Random.value;
        int count = c < 0.04f ? 3 : (c < 0.14f ? 2 : 1);   // ~4% trinary, ~10% binary, ~86% single
        var species = SpeciesManager.Current;
        bool solLike = species != null && species.solHomeStar;
        var pool = species != null && species.homeStarTypes != null && species.homeStarTypes.Length > 0
            ? species.homeStarTypes : DefaultHomeStars;

        var list = new List<StarData>(count);
        for (int i = 0; i < count; i++)
        {
            bool pinned = solLike && i == 0;
            list.Add(StarDatabase.Get(pinned ? StarType.G : pool[Random.Range(0, pool.Length)]));
        }
        return list;
    }

    /// Phase 2 — one star system, with all its worlds. This is the expensive part and the reason the
    /// loading bar exists: it is called once per system so the caller can yield between them.
    public static void AddSystem(Galaxy galaxy, SolarSystemGenerator gen, int i, int systemCount)
    {
        var it = AddSystemStepped(galaxy, gen, i, systemCount);
        while (it.MoveNext()) { }
    }

    /// The same, yielding after each world so a loading screen gets frames to animate in. One
    /// implementation: AddSystem above just drains this.
    public static System.Collections.IEnumerator AddSystemStepped(
        Galaxy galaxy, SolarSystemGenerator gen, int i, int systemCount)
    {
        // System 0 is the home system (Finish), and it is built around the home sun(s) rolled in Begin —
        // not around a star of its own that ForceHomeWorld would later swap out from under every world
        // already placed and climatised against it. See SolarSystemGenerator.forcedStars.
        gen.forcedStars = i == 0 ? galaxy.homeStars : null;
        var inner = gen.GenerateSystemStepped();
        while (inner.MoveNext()) yield return inner.Current;
        gen.forcedStars = null;
        Finalise(galaxy, gen, gen.lastSystem, i, systemCount);
    }

    static void Finalise(Galaxy galaxy, SolarSystemGenerator gen, List<CelestialBody> bodies,
                         int i, int systemCount)
    {
        var sys = new StarSystemData
        {
            name = gen.currentSystemName,
            stars = new List<StarData>(gen.stars),
            isBlackHole = gen.isBlackHole,
            combinedStar = gen.currentStar,
            bodies = bodies,
            galaxyPosition = PositionOf(galaxy, i, systemCount)
        };
        LinkBodies(sys);
        galaxy.systems.Add(sys);
    }

    /// Phase 3 — everything that can only be done once every system exists: the home world, ownership,
    /// habitability, and the things scattered across the finished galaxy.
    public static void Finish(Galaxy galaxy, Species homeSpecies, int systemCount)
    {
        FinishHome(galaxy, homeSpecies, systemCount);
        FinishRest(galaxy, homeSpecies);
    }

    /// Phase 3a — the home system made final, the moment system 0 exists and BEFORE any other system is
    /// generated. The loading screen shows the home system forming while the rest of the galaxy is built
    /// behind it (GameManager), so the cradle has to be forced first: forcing it later would re-type and
    /// re-orbit worlds the player has already watched appear.
    ///
    /// Moving ForceHomeWorld ahead of systems 1..N shifts where it sits in the shared Random stream, so a
    /// given seed now produces a different (still deterministic) galaxy than it did before 2026-12-13.
    public static void FinishHome(Galaxy galaxy, Species homeSpecies, int systemCount)
    {
        galaxy.homeIndex = 0;
        var home = galaxy.systems[0];
        home.isHome = true;
        home.galaxyPosition = PositionOf(galaxy, 0, systemCount);

        ForceHomeWorld(home, homeSpecies, galaxy.homeStars);
        // The home system's ratings now, so the worlds shown forming already carry their real numbers.
        // Recompute below runs again over the whole galaxy; it is idempotent.
        RecomputeSystem(home);
        // ...and repaired now, for the same reason: a repair re-derives climate, which changes the face a
        // world is drawn with. FinishRest's galaxy-wide pass finds nothing left to fix here.
        WorldConsistency.Enforce(home, homeSpecies);
    }

    /// Phase 3b — everything that needs every system: ownership, ratings, modifiers, the scattered extras.
    public static void FinishRest(Galaxy galaxy, Species homeSpecies)
    {
        AssignOwnership(galaxy);
        Recompute(galaxy);
        // Every world against its own orbit, the starting options against the zone. Repairs what it
        // can and logs the rest in development builds. See WorldConsistency.
        WorldConsistency.Enforce(galaxy, homeSpecies);

        // Record every body's generated orbit so Dev Mode can reset a planet (or a whole system) back to
        // where it started after the orbit editor moves it. Done last, once every orbit is final — the home
        // world is re-homed by ForceHomeWorld, and EnforceSystem may nudge radii before this point.
        foreach (var sys in galaxy.systems)
            foreach (var b in sys.AllBodies())
                b.naturalOrbitRadius = b.orbitRadius;

        // WORLD MODIFIERS, once every surface exists — Fertile World judges the finished climate, and the
        // home world has been forced by now so it is judged as what it actually is. Inside the shared
        // generation stream, like every roll here.
        foreach (var sys in galaxy.systems)
            foreach (var b in sys.AllBodies())
                WorldModifiers.Roll(b);

        // EVERY STARTING WORLD CAN BUILD (2026-10-10): "make sure there are always enough minerals on the
        // starting planet for whatever race". Mines and combustion plants both run on the Mineral Index,
        // and a world the dice gave thin mineral ground could not fund a shipyard. So whichever option the
        // player picks has Vast Mineral Deposits — plenty of mine-worthy ground — on top of whatever it
        // rolled.
        foreach (var opt in HomeworldOnboarding.Options)
        {
            WorldModifiers.Grant(opt, WorldModifier.VastMineralDeposits);
            SurfaceIndex.InvalidateStats(opt);
        }

        // A very occasional world nobody has found yet.
        SeedUndiscoveredWorlds(galaxy);

        // Hide ancient derelict stations at odd orbits, THEN scatter the ten Vael fragments across worlds
        // AND those derelicts (so some fragments drift out at a black hole or in dead space, not just on a moon).
        DerelictGen.Populate(galaxy);
        AncientClues.SeedGalaxy(galaxy);
    }

    // How often a generated world starts UNDISCOVERED — out there, orbiting, ticking, and not drawn.
    //
    // Deliberately tiny. The point of a hidden world is that finding one is a surprise, and at anything
    // above a percent or two every game has three of them and the surprise is a chore instead. On a
    // twelve-system galaxy of ~50 planets this is roughly a one-in-two chance of a single hidden world
    // existing at all, which is about the rate the request asked for ("very rarely").
    const float UndiscoveredChance = 0.012f;

    // Concealed at generation, with the reason recorded as Undiscovered rather than Dev — so a later
    // exploration event can reveal exactly these and nothing a developer hid by hand, and a cloak-breaking
    // tech can leave them alone. Today all three reasons render identically; the distinction is the whole
    // reason the enum exists.
    //
    // Uses UnityEngine.Random like the rest of generation does, on purpose: this draw sits INSIDE the
    // shared generation stream, and pulling it out to a private System.Random would shift every draw made
    // after it and change every galaxy the same seed used to produce.
    static void SeedUndiscoveredWorlds(Galaxy galaxy)
    {
        foreach (var sys in galaxy.systems)
        {
            // Never the cradle. A home system with an invisible planet in it is not a mystery, it is a
            // bug report — and ForceHomeWorld has already promised the player a legible starting system.
            if (sys.isHome) continue;

            foreach (var b in sys.bodies)
            {
                // Planets only, and only unclaimed ones. A world somebody already lives on is not
                // undiscovered by definition, and a hidden moon reads as a rendering fault rather than as
                // something to find, because its planet is right there next to it.
                if (b.owner != null) continue;
                if (Random.value >= UndiscoveredChance) continue;

                b.hideReason = HideReason.Undiscovered;
                // Its orbit line goes too — a ring drawn around empty space is a signpost, which is the
                // opposite of undiscovered. (VisibilityService couples these anyway; set explicitly so
                // revealing the world later doesn't leave the line behind.)
                b.ringHideReason = HideReason.Undiscovered;
            }
        }
    }

    // Golden-angle spiral so systems spread out and don't overlap.
    //
    // Distances are DELIBERATELY large — the inner ring starts 900 units out and each system adds 260.
    // The old layout put the home system 170 units from the galactic core and stepped 95 per system,
    // which packed twelve systems into a disc barely a thousand units across. Two things went wrong with
    // that. Interstellar space did not read as empty: at galaxy view the systems sat almost shoulder to
    // shoulder, so pulling back gained you nothing and the map felt like one crowded cluster rather than
    // a galaxy. And the central black hole, which has to be drawn large enough to read as the thing the
    // whole galaxy turns around, had no room to be drawn at all without swallowing the nearest systems.
    //
    // Everything downstream is derived from GalaxyRadius() rather than hardcoded — the camera's framing
    // height, the render-tier boundaries, the proxy sizes and the zoom ceiling — so widening the layout
    // rescales the entire zoom ladder with it and no constant elsewhere needs touching.
    const float InnerRadius = 1400f;
    const float RadiusStep = 420f;

    // ============================================================================================
    // GALAXY SHAPES (2026-12-13)
    //
    // Disc is the original golden-angle layout, untouched, so an existing preference keeps the galaxy it
    // always had. The others are sampled: candidates drawn from the shape's density, rejected if they land
    // closer than MinSeparation to a system already placed.
    //
    // A PRIVATE System.Random, seeded from the galaxy's visual seed, never UnityEngine.Random. Positions
    // are chosen inside the shared generation stream (Finalise), and drawing a variable number of
    // rejection samples from it would shift every roll after it by a different amount for every shape.
    //
    // All positions are computed ONCE per galaxy, on the first request, so the home system's position is
    // fixed before system 1 exists and does not depend on how many systems come after it beyond the
    // count the galaxy was started with.
    // ============================================================================================
    public enum Shape { Disc, Spiral, Elliptical, Ring }

    /// Chosen in the New Game menu. Read once per galaxy, when its first position is asked for.
    public static Shape CurrentShape = Shape.Disc;

    public static string ShapeName(Shape s) => s switch
    {
        Shape.Spiral => "Spiral arms",
        Shape.Elliptical => "Elliptical",
        Shape.Ring => "Ring",
        _ => "Disc",
    };

    const float MinSeparation = 1100f;

    static Galaxy layoutFor;
    static List<Vector3> layout;

    public static Vector3 PositionOf(Galaxy galaxy, int i, int count)
    {
        if (CurrentShape == Shape.Disc) return SpiralPosition(i, count);
        if (layoutFor != galaxy || layout == null || layout.Count < count)
        {
            layoutFor = galaxy;
            layout = BuildLayout(CurrentShape, count, galaxy != null ? galaxy.visualSeed : 1);
        }
        return i >= 0 && i < layout.Count ? layout[i] : SpiralPosition(i, count);
    }

    static List<Vector3> BuildLayout(Shape shape, int count, int seed)
    {
        var rng = new System.Random(seed * 7919 + count * 31 + (int)shape);
        var pts = new List<Vector3>(count);

        // The disc of space the galaxy needs: enough area for every system at the separation, outside the
        // core's halo. Grows with sqrt(count), so a 300-system galaxy is ~5x wider than a 12, not 25x.
        float area = count * MinSeparation * MinSeparation * 1.6f;
        float outer = Mathf.Sqrt(InnerRadius * InnerRadius + area / Mathf.PI);
        int arms = count < 8 ? 2 : (count < 40 ? 3 : 4);
        float sep = MinSeparation;

        for (int i = 0; i < count; i++)
        {
            Vector3 best = Vector3.zero;
            bool placed = false;
            for (int attempt = 0; attempt < 600 && !placed; attempt++)
            {
                // Relax slowly if the shape is crowded, rather than failing: a dense ring of 12 is still
                // a ring with slightly closer neighbours.
                if (attempt > 0 && attempt % 150 == 0) sep *= 0.9f;
                var p = Sample(shape, rng, outer, arms);
                if (FarEnough(pts, p, sep)) { best = p; placed = true; }
            }
            if (!placed) best = SpiralPosition(i, count);
            pts.Add(best);
        }
        return pts;
    }

    static Vector3 Sample(Shape shape, System.Random rng, float outer, int arms)
    {
        float U() => (float)rng.NextDouble();
        // Box–Muller: the scatter around an arm or a ring wants a bell, not a box.
        float Gauss() => Mathf.Sqrt(-2f * Mathf.Log(Mathf.Max(1e-6f, U()))) * Mathf.Cos(2f * Mathf.PI * U());

        switch (shape)
        {
            case Shape.Spiral:
            {
                // A logarithmic arm: angle grows with ln(r), which is what makes arms sweep rather than
                // spoke. Systems crowd toward the arm's spine and thin out between arms.
                int arm = rng.Next(arms);
                float t = Mathf.Sqrt(U());   // sqrt: even density per AREA, not per radius
                float r = Mathf.Lerp(InnerRadius, outer * 1.15f, t);
                float theta = arm * (2f * Mathf.PI / arms) + 2.2f * Mathf.Log(r / InnerRadius);
                theta += Gauss() * 0.18f;
                r += Gauss() * MinSeparation * 0.35f;
                r = Mathf.Max(InnerRadius, r);
                return new Vector3(Mathf.Cos(theta) * r, 0f, Mathf.Sin(theta) * r);
            }
            case Shape.Elliptical:
            {
                float theta = U() * 2f * Mathf.PI;
                float r = InnerRadius + Mathf.Abs(Gauss()) * (outer - InnerRadius) * 0.75f;
                return new Vector3(Mathf.Cos(theta) * r * 1.25f, 0f, Mathf.Sin(theta) * r * 0.8f);
            }
            case Shape.Ring:
            {
                float mid = Mathf.Max(InnerRadius * 1.6f, outer * 1.1f);
                float theta = U() * 2f * Mathf.PI;
                float r = mid + Gauss() * MinSeparation * 0.6f;
                return new Vector3(Mathf.Cos(theta) * r, 0f, Mathf.Sin(theta) * r);
            }
            default:
                return Vector3.zero;
        }
    }

    static bool FarEnough(List<Vector3> pts, Vector3 p, float sep)
    {
        float s2 = sep * sep;
        for (int k = 0; k < pts.Count; k++)
            if ((pts[k] - p).sqrMagnitude < s2) return false;
        return true;
    }

    static Vector3 SpiralPosition(int i, int count)
    {
        // Home sits on the inner ring like everything else, rather than at a hardcoded offset near the
        // core — that offset is what used to put it inside the black hole's own halo.
        //
        // The inner ring is 1400 units out and the step is 420, which is wide enough that the spacing
        // survives every zoom level rather than only reading well at one. Two things squeeze it: the
        // galactic core's accretion glow, which is drawn large on purpose and grows with the zoom ramp,
        // and the system proxies themselves, which grow to hold a constant on-screen size. At the old
        // 900/260 the innermost systems were inside the core's halo at wide zoom and their proxies were
        // beginning to crowd each other. Pushing the ring out and widening the step keeps clear air in
        // both directions at every height.
        float angle = i * 2.399963f;                     // golden angle (radians)
        float radius = InnerRadius + i * RadiusStep;
        return new Vector3(Mathf.Cos(angle) * radius, 0f, Mathf.Sin(angle) * radius);
    }

    static void LinkBodies(StarSystemData sys)
    {
        foreach (var b in sys.bodies)
        {
            b.hostStar = sys.combinedStar;
            b.system = sys;
            foreach (var m in b.moons) { m.hostStar = sys.combinedStar; m.system = sys; }
        }
    }

    // Builds the species' cradle (rated at the start's habitability dial, GameConfig.StartHabitability) with
    // 1-3 moons, plus sometimes a second starting option (never one of those moons). Nothing is owned — the player chooses (HomeworldOnboarding).
    static void ForceHomeWorld(StarSystemData home, Species species, List<StarData> homeStars)
    {
        // The cluster (1-3 suns) comes from the plan rolled in Begin, NOT from a fresh roll here — that is
        // what makes the star(s) the loading screen showed and the star(s) the player actually gets the
        // same objects. StarCluster.Layout (the renderer's own geometry) treats stars[0]/[1] as the inner
        // pair for a trinary, so the list order from RollHomeCluster is kept as-is; only the NAMES below
        // are ranked, exactly like every other multi-star system (SolarSystemGenerator.NameStars).
        home.stars = homeStars != null && homeStars.Count > 0
            ? new List<StarData>(homeStars)
            : new List<StarData> { StarDatabase.Get(StarType.G) };

        if (home.stars.Count == 1)
        {
            home.stars[0].name = home.name;
        }
        else
        {
            var byMass = new List<StarData>(home.stars);
            byMass.Sort((a, b) => b.mass.CompareTo(a.mass));   // most massive first
            for (int rank = 0; rank < byMass.Count; rank++)
                byMass[rank].name = $"{home.name} {(char)('A' + rank)}";
        }

        home.isBlackHole = false;
        // Combine handles 1-3 suns identically (it's the same call an ordinary multi-star system makes),
        // so the >=85% guarantee below never has to know whether the home cradle is single, binary or
        // trinary: hasHabitableZone comes back true either way, and the zone/orbit-safety code downstream
        // already reads the combined star rather than any one sun.
        home.combinedStar = StarDatabase.Combine(home.stars);
        home.combinedStar.name = home.name;
        LinkBodies(home);

        if (home.bodies.Count == 0) home.bodies.Add(new CelestialBody(CelestialBodyType.RockyPlanet));
        // The overlap of the species' band and the star's drawn one — see Habitability.PlacementZone —
        // reaching inward to the species' own edge when its climate is hotter than that overlap can give
        // (Habitability.CradleZone: a Pyrothian cradle goes on ring 3, not clamped cold on ring 4).
        Habitability.CradleZone(home.combinedStar, species, out float inner, out float outer);
        float center = (inner + outer) * 0.5f;

        // Promote the planet ALREADY nearest the habitable zone, and convert it where it stands.
        //
        // This used to grab bodies[0] — the innermost planet — and teleport it out to the zone centre,
        // ignoring the spacing the layout had just computed. It landed the home world on top of
        // whatever already orbited there, which is exactly how planets ended up overlapping and their
        // orbit rings crossing. Its habitability is force-set by difficulty below and locked, so it does
        // not actually need to sit at the centre — only to be the right KIND of world.
        //
        // NEAREST THE RING ITS CLIMATE BELONGS ON (2026-10-10), not nearest the centre. The cradle's mass
        // and air are the species' own (below), so the heat its ideal climate needs is known before any
        // world is chosen, and so is the in-zone ring whose starlight band holds that heat
        // (PlacementRings.RingForHeat) — ring 4, the Earth ring, for a Terran. Nearest-the-centre was
        // ring 5 for a Terran, where its sun gives about −20 °C, and the species' climate was then
        // painted on regardless of the orbit.
        float cradleMass = MassRules.QuantizeTerrestrial(species != null ? species.cradleMass : MassRules.TerrestrialDefault);
        float cradleAir = species != null
            ? AtmosphereRules.Quantize(Mathf.Clamp(cradleMass, species.minAtmospheres, species.maxAtmospheres))
            : cradleMass;
        CelestialBodyType cradleType = species != null ? BestTypeFor(species) : CelestialBodyType.RockyPlanet;
        float wantHeat = species != null
            ? CradleHeat(species, Mathf.Clamp01(cradleAir / AtmosphereRules.ThicknessReference), cradleType)
            : 1f;
        var ringR = new float[PlacementRings.Count];
        PlacementRings.Radii(home.combinedStar, ringR);
        int ring = PlacementRings.RingForHeat(home.combinedStar, ringR, inner, outer, wantHeat);
        float want = ring >= 0 ? ringR[ring] : center;

        // NEVER A BELT ROCK. "Nearest" used to consider every body, and a belt lying nearest the zone's
        // centre handed the cradle — an Earth-mass world with moons — to one asteroid in a ring of rubble
        // (Mirfak IV a, 2026-10-10). EnsureHabitableWorld and MoveCradleIntoZone already refuse belts;
        // this was the one place that did not.
        CelestialBody planet = null;
        float bestD = float.MaxValue;
        foreach (var b in home.bodies)
        {
            if (b == null || b.beltId != 0) continue;
            float d = Mathf.Abs(b.distanceFromStar - want);
            if (d < bestD) { bestD = d; planet = b; }
        }
        if (planet == null) planet = home.bodies[0];   // nothing but belts: the old behaviour, no worse

        // NOT ON ITS RING: MOVE IT THERE, the same way an out-of-zone cradle is moved in below.
        if (ring >= 0 && Mathf.Abs(planet.distanceFromStar - want) > 0.5f)
            MoveCradleIntoZone(home, planet, inner, outer, want);

        // ...AND IF "NEAREST" IS STILL OUTSIDE THE ZONE, MOVE IT IN.
        //
        // "The terran homeworld is just before the habitable zone." Nearest-to-centre is not
        // inside-the-zone: when neither in-zone ring was filled, the nearest world was the one on ring
        // 3, just inside the inner edge — and now that the inner edge is where the temperature law
        // runs away (InsolationRules), a cradle parked there would be the one temperate world in a
        // furnace lane. So it goes to the in-zone ring nearest the centre. A free ring if there is one;
        // otherwise it SWAPS lanes with whatever holds the best one, which keeps every body on a legal
        // ring and the system's spacing exactly as the layout left it. The orbit safety pass at the end
        // of this method re-checks the result either way.
        if (planet.distanceFromStar < inner || planet.distanceFromStar > outer)
            MoveCradleIntoZone(home, planet, inner, outer, want);

        planet.beltId = 0;   // the all-belts fallback above may have promoted a rock; it is a world now
        planet.type = cradleType;
        // A home is born on an ordinary orbit (2026-12-15): an eccentric one is the marker of a captured
        // body (WorldOddity), and the cradle may have been a captured world before it was chosen.
        planet.eccentricity = Mathf.Min(planet.eccentricity, WorldOddity.OrdinaryEccentricityMax);

        // THE CRADLE'S MASS IS THE SPECIES' OWN, AND FOR TERRANS IT IS EXACTLY ONE.
        //
        // This used to be solved backwards from the species' breathing range, because atmosphere was one
        // atmosphere per unit of mass and that was the only way to guarantee a Pyrothian cradle held
        // Pyrothian air. It cannot be any more: terrestrial worlds run 0.6 to 4 Earths now, and the
        // Pyrothians want five to nine atmospheres, so no legal terrestrial mass produces their
        // pressure. The derivation would have had to build them a gas giant to stand on.
        //
        // Mass and air are decoupled instead. The mass is stated per species (Species.cradleMass) and
        // the air is granted outright a few lines below — the cradle is the one world in the galaxy that
        // is exactly what its inhabitants need, so defining rather than rolling its pressure is the
        // honest form of that guarantee. "1 Mass would be 1 Earth", and a Terran homeworld IS Earth: it
        // is the anchor the whole scale is calibrated against, and it does not get a variance roll.
        planet.mass = cradleMass;
        planet.surfaceSize = MassRules.SurfaceSize(planet.mass);

        // A cradle has a working dynamo. This is not a convenience: without a field the ceiling halves,
        // and the world could not hold the air its own species evolved to breathe. Life needs the shield
        // for the same reason it needs the air.
        //
        // GRANTED BY SPINNING IT UP, not by setting the flag. A magnetic field is a consequence of
        // rotation now (RotationRules), so writing the flag on its own would leave the Overview reporting
        // a magnetosphere beside a rotation figure far too slow to drive one — the world would be
        // carrying a fact its own numbers contradict. Rolled inside the fast population, so the exact
        // day length still differs from one game to the next.
        planet.spinSpeed = Mathf.Max(RotationRules.MagneticFieldSpin + 2f,
                                     RotationRules.Roll(planet.mass, isMoon: false));
        planet.rotationDirection = planet.orbitDirection == 0 ? 1 : planet.orbitDirection;   // turns the way it orbits
        planet.hasMagneticField = true;
        // The cradle was picked from worlds that already had their tidal-lock roll. Spun up above, so it
        // is not locked — a homeworld with half its surface in permanent night is not the promised start.
        planet.tidallyLocked = false;
        planet.hasTectonics = TectonicsRules.Roll(planet.type, planet.mass);

        // The full ceiling, taken as a definition rather than rolled: one atmosphere per unit of mass,
        // with the field intact and none of the 0.85-1.0 variance every other world gets. A cradle is the
        // one world in the galaxy that is exactly what its inhabitants need.
        //
        // Runs BEFORE CradleHeat below, which reads atmosphereThickness for its greenhouse term. The two
        // are circular — air warms the world, heat boils off air — and the cradle breaks the loop on the
        // AIR side, because a homeworld's pressure is the fixed point and its orbit is what gets chosen
        // to suit it.
        planet.atmospheres = AtmosphereRules.Quantize(
            Mathf.Clamp(planet.mass, species.minAtmospheres, species.maxAtmospheres));
        planet.orbitPhase = Random.Range(0f, 360f);
        SeedTerrain(planet);
        // A volcanic cradle vents what its orbit needs and no more (TameHomeworldVents) — before its
        // heat is solved below, which reads that venting.
        TameHomeworldVents(planet, species, home.combinedStar);
        // The home world's climate matches the species' preferred temperature, so a Pyrothian home
        // reads hot and a Cryithn home reads frozen — the race's biology visibly shapes its cradle.
        //
        // ...AS FAR AS ITS ORBIT ALLOWS (2026-10-10). The ring was chosen so the species' climate lies
        // inside this orbit's starlight band (InsolationRules.HeatBand), so the clamp normally changes
        // nothing. When no in-zone ring can give it — a species whose ideal is far from temperate — the
        // cradle takes the nearest climate its sun can actually give it, not one its orbit contradicts.
        var htp = planet.terrainParams;
        htp.heat = InsolationRules.ClampToOrbit(CradleHeat(species, planet), home.combinedStar, planet.distanceFromStar);
        // AN AQUATIC SPECIES' CRADLE IS A TRUE OCEAN WORLD (2026-10-11). It used to keep TerrainVariance's
        // 36-62% water roll so there was dry land for the capitol, and so read as an "archipelago world" —
        // the wrong home for a people who live in the sea. The Aquarii build on water now
        // (SurfaceBuildManager.WaterAllowed), so the capitol never needs land, and the cradle is 85%+ sea:
        // an ocean world by the classifier (WorldClassifier.OceanWater) and by its explanation. Set here,
        // before CaptureNatural, so the drowned world is its NATURAL state and terraforming does not drift
        // it back. SettleOceanCradle below keeps a scatter of islands for the mines.
        if (species != null && species.aquatic) htp.seaLevel = AquaticCradleWater;
        planet.terrainParams = htp;
        // Re-capture AFTER the override: this is the home world's natural climate, not what SeedTerrain
        // rolled a moment ago. It's already the species' ideal — a cradle needs no terraforming — and
        // recording it as anything else would mean terraforming it "improved" it away from itself.
        TerraformVisuals.CaptureNatural(planet);
        // The home world is generated exactly like any other body as far as its biosphere goes — a
        // species whose ideal cradle is Rocky/Ocean and within the liquid-water band gets one for free,
        // same rule as everywhere else (see BiosphereRules). Set before GenerateSurface so the baked
        // terrain reflects it immediately rather than shipping sterile-looking on turn one.
        planet.biosphereActive = BiosphereRules.GeneratesWithBiosphere(planet);
        planet.surface = PlanetTerrainGenerator.GenerateSurface(planet);
        if (species != null && species.aquatic) SettleOceanCradle(planet);
        OreGenerator.Populate(planet);
        planet.resources = new ResourceDeposit();
        ResourceGenerator.GenerateResources(planet);
        // KEEPS ITS GENERATED NAME. This used to overwrite it with the literal string "Homeworld",
        // which is why the loading screen's reveal caption read "Homeworld — your homeworld" and the
        // welcome message read "Welcome to Homeworld". Every other planet in the galaxy is named by
        // NameGenerator.PlanetName from its system and index; the player's own world is the last one
        // that should be the exception. It is already flagged as home by system.isHome and by being the
        // player's first colony — it does not also need to be called it.
        planet.hostStar = home.combinedStar;
        planet.system = home;

        // Moons: usually 1, sometimes 2, rarely 3.
        int moonCount = Random.value < 0.6f ? 1 : (Random.value < 0.75f ? 2 : 3);
        planet.moons.Clear();

        // Continue the system's id sequence rather than leaving these at the default 0.
        //
        // `id` is not decoration: it is the parent reference in the save file, the cache key for
        // TectonicsMap, part of the (body, kind) key for SurfaceIndex, and now the seed for a body's grid
        // size jitter. Three home moons all sharing id 0 — and colliding with whichever body genuinely
        // holds id 0 — is a real aliasing bug in every one of those, and it has been latent here because
        // ForceHomeWorld builds its moons by hand instead of going through the generator.
        int nextId = 0;
        foreach (var b in home.AllBodies()) nextId = Mathf.Max(nextId, b.id);
        nextId++;
        // The cradle's moon ALLOWANCE — half its own mass, the same rule every other terrestrial world
        // follows (MassRules.MoonBudget). Spent down as each moon is made, so a three-moon cradle gets
        // three genuinely small moons rather than three that each took a full independent cut of the
        // planet. This is also why a mass-1 Terran cradle gets a Luna and not a second Earth: the whole
        // allowance is 0.5.
        float moonPot = MassRules.MoonBudget(planet.mass);

        // Start clear of the home world's own surface rather than at a fixed 2.6, which a large world
        // came close to touching. Through OrbitSafety, which is the one place a body's rendered size is
        // defined — the old inline `surfaceSize * 0.08` was a copy of it, and copies drift.
        float moonR = OrbitSafety.DiscRadius(planet) + 0.3f + 0.9f;
        for (int m = 0; m < moonCount; m++)
        {
            var moon = new CelestialBody(CelestialBodyType.Moon)
            {
                id = nextId++,
                // Named off the world itself — the cradle is no longer necessarily the player's home, and a
                // literal "Homeworld-a" orbiting a planet the player passed over would be a lie.
                name = $"{planet.name}-{(char)('a' + m)}"
            };
            // Out of the cradle's own moon allowance (half its mass for a terrestrial world), spent down
            // as each moon is made — so three home moons share one budget rather than each taking a full
            // cut of the planet, which is how the old per-moon roll could hand a world three near-twins.
            moon.mass = MassRules.RollMoon(moonPot);
            if (moon.mass < MassRules.AsteroidMin) break;
            moonPot -= moon.mass;
            moon.surfaceSize = MassRules.SurfaceSize(moon.mass);
            // Rotation first: the field is a consequence of it now. See RotationRules.
            moon.spinSpeed = RotationRules.Roll(moon.mass, isMoon: true);
            // A home moon goes round the way its world turns, and turns the way it goes round.
            moon.orbitDirection = planet.rotationDirection;
            moon.rotationDirection = moon.orbitDirection;
            moon.hasMagneticField = RotationRules.GeneratesField(moon.type, moon.mass, moon.spinSpeed);
            moon.hasTectonics = TectonicsRules.Roll(moon.type, moon.mass);
            SeedTerrain(moon);
            // ITS STARLIGHT IS ITS PLANET'S. SeedTerrain leaves TerrainVariance's free 0.65-1.45 heat roll
            // in place, which knows nothing about the orbit; every other moon in the galaxy has its heat
            // set from where it orbits (SolarSystemGenerator.BiasHeat), and the cradle's now do too.
            {
                var mtp = moon.terrainParams;
                mtp.heat = InsolationRules.RollHeat(home.combinedStar, planet.distanceFromStar);
                moon.terrainParams = mtp;
                TerraformVisuals.CaptureNatural(moon);
            }
            // AFTER SeedTerrain, which is what sets terrainParams.heat — and heat is what decides how
            // much of the ceiling boils off. Rolling the air first would have been rolling it against a
            // temperature that did not exist yet.
            moon.atmospheres = AtmosphereRules.RollAtmospheres(
                moon.type, moon.mass, moon.hasMagneticField,
                AtmosphereRules.TectonicBonus(moon), moon.terrainParams.heat);
            AtmosphereRules.ApplyWaterLoss(moon);
            // CLASSIFIED LIKE EVERY OTHER MOON (2026-10-11). These kept the Moon type they were built
            // with whatever they rolled, so a heavier one could hold real air while being drawn and named
            // as an airless rock. WorldClassifier names it from what it actually is, at its planet's orbit.
            moon.type = WorldClassifier.Physics(moon, InsolationRules.RelOf(home.combinedStar, planet.distanceFromStar), isMoon: true);
            moon.biosphereActive = BiosphereRules.GeneratesWithBiosphere(moon);
            // BEFORE GenerateSurface. The grid size is capped at half the host's (MapMetrics.SurfW), and
            // that cap reads parentBody — so setting it afterwards meant the moon was BUILT at its
            // uncapped size and then RENDERED and reported at the capped one. Two grids that disagree,
            // which is the exact bug MapMetrics exists to prevent.
            moon.parentBody = planet;
            moon.surface = PlanetTerrainGenerator.GenerateSurface(moon);
            OreGenerator.Populate(moon);
            ResourceGenerator.GenerateResources(moon);
            moon.orbitRadius = moonR;
            moon.orbitSpeed = OrbitalMechanics.MoonAngularSpeed(planet, moonR);
            moon.orbitPhase = Random.Range(0f, 360f);
            moon.distanceFromStar = planet.distanceFromStar;
            moon.hostStar = home.combinedStar;
            moon.system = home;
            // KNOWN, BUT NOT OWNED. These used to be owner=Player from turn one, and that was the whole
            // early game handed over before it started: three claimed worlds, no reason to build a ship,
            // nothing to decide. You can SEE them — a species that got as far as orbit has had telescopes
            // on its own moons for centuries, so they arrive surveyed and fully studied, and they are
            // where the player learns what the survey overlays even are. Taking them is a trip.
            // Survey.Grant, so "fully studied" is TRUE in the model the game now runs on: it used to set
            // only researchLevel, which no longer reveals anything, so these moons showed no index overlays
            // while every order button called them "fully studied" — a deep survey was refused and the
            // indexes could never be read. Grant fills deepProgress and charts the sites as well.
            Survey.Grant(moon, 2, false);
            // ...and the two guarantees that used to ride along with the birthright, kept: guaranteed
            // terraformable, and claimable at tech level 1. See CelestialBody.cradleMoon.
            moon.cradleMoon = true;
            planet.moons.Add(moon);
            moonR += 0.6f + Random.Range(1.6f, 2.6f);   // clear both moons' discs, not just "some gap"
        }

        // ============================================================================================
        // NOTHING IS CLAIMED AND NOTHING IS BUILT (2026-10-09)
        //
        // This used to make the cradle the player's capital outright: owned, settled, a million people, a
        // capitol, a shipyard, a laboratory and a power station already standing. A new game now opens in
        // the home system with no claimed world at all, and the player CHOOSES their starting world —
        // this one or any other planet or moon in the system (HomeworldOnboarding). The cradle is the
        // GUARANTEE: the one world built to suit the chosen species, at 85% or better.
        //
        // Surveyed, because the home system is catalogued (SystemPresence.Known) and the player has to be
        // able to see what they are choosing between. Ownership, the capitol and everything after it
        // happen when the player makes their choice.
        planet.visited = true;
        planet.explorationProgress = 1f;

        // Extra starting resources — the cradle's deposits, worth having if it is chosen. A fixed bonus since
        // the one start (2026-12-18b); the start's habitability is the dial now (HabitabilityYield).
        var keys = new List<ResourceType>(planet.resources.resources.Keys);
        foreach (var k in keys) planet.resources.resources[k] *= GameConfig.HomeResourceBonus;

        // THE RATING IS THE DIFFICULTY (2026-12-18b). "The starting world's habitability for your species
        // is the difficulty level." The cradle is built from the species' own climate, air and mass, so its
        // physical rating is near-perfect; the game's rating is SET to the start's dial
        // (GameConfig.StartHabitability: 100 / 85 / 70 / 55) and locked, so a re-rate on load or a species
        // switch keeps it. It used to be max(real, floor), which made Medium and Easy near-identical.
        // HabitabilityYield turns the rating into the world's production multiplier.
        planet.isHabitable = true;
        planet.habitability = Mathf.Clamp(GameConfig.StartHabitability, 0f, 100f);
        planet.habitabilityLocked = true;
        HomeworldOnboarding.Cradle = planet;
        HomeworldOnboarding.Options.Clear();
        HomeworldOnboarding.Options.Add(planet);

        // A SECOND STARTING OPTION (GameConfig.SecondOptionChance), on every start level since 2026-12-18b;
        // rated below the cradle so it is never the better start.
        if (GameConfig.SecondOptionChance > 0f && Random.value < GameConfig.SecondOptionChance)
            AddSecondOption(home, planet, species, inner, outer);

        // ForceHomeWorld resizes the home world and rebuilds its moon system AFTER the system was laid
        // out, so its band is a different shape than the layout reserved for it. Re-enforce, or a big
        // home world with three moons quietly reaches into its neighbour.
        var moved = new List<CelestialBody>();
        OrbitSafety.EnforceSystem(home.bodies, home.combinedStar, moved);
        // Anything it pushed carries the climate of where it was; re-derive it for where it is. The
        // cradle and the second option keep their type and are clamped (SolarSystemGenerator.Rederive).
        SolarSystemGenerator.RederiveMoved(moved, home.combinedStar);

        if (!OrbitSafety.Validate(home.bodies, out string problem))
            Debug.LogWarning($"[OrbitSafety] home system {home.name}: {problem}");

        // The cradle was re-made above (type, size, moons): roll the home system's rings again and fit
        // them to the final layout. Same per-body hash, so every other world keeps the ring it had.
        RingRules.RollSystem(home.bodies, home.combinedStar);
    }

    /// The smallest moon that may be made a starting world (Earth masses, before MakeHabitable).
    public const float MinStartMoonMass = 0.3f;

    /// May this moon be a starting option (2026-12-18b)? "The second habitable world must not be the
    /// homeworld's own moon. A cradle moon is only for sizable moons, such as those around a gas giant."
    /// So: a moon of a GAS GIANT, of at least MinStartMoonMass, and never a moon of the cradle. A rocky
    /// world's whole moon allowance is a quarter of its mass (MassRules.MoonBudget), so its moons fail the
    /// size test anyway; the parent test makes the rule explicit. DifficultyAudit checks it.
    public static bool IsSizableStartMoon(CelestialBody m, CelestialBody cradle)
        => m != null && m.parentBody != null && m.parentBody != cradle
           && m.parentBody.type == CelestialBodyType.GasGiant && m.mass >= MinStartMoonMass;

    /// Make a second world in the home system's habitable zone a real starting option: another planet
    /// if one orbits in the zone (and is not a giant), otherwise a sizable moon of a gas giant in the zone
    /// (IsSizableStartMoon). Never one of the cradle's own moons, and nothing if neither exists. Rated
    /// below the cradle (GameConfig.SecondOptionRating), locked.
    static void AddSecondOption(StarSystemData home, CelestialBody cradle, Species species, float inner, float outer)
    {
        CelestialBody pick = null;

        // Another planet in the zone WHOSE ORBIT CAN GIVE IT THE SPECIES' CLIMATE, best fit first.
        //
        // In the zone is necessary, not sufficient: a Terran climate painted onto the zone's cool outer
        // ring contradicts its orbit as surely as one painted onto a furnace lane, just by less.
        // MakeHabitable clamps the climate to the orbit either way; choosing a world whose starlight band
        // already holds it is what leaves the species' climate intact. A moon shares its planet's orbit,
        // so the same test picks the host for the moon branch below.
        var star = home.combinedStar;
        CelestialBodyType optionType = BestTypeFor(species);
        float best = float.MaxValue;
        CelestialBody inZone = null;
        foreach (var b in home.bodies)
        {
            if (b == null || b == cradle || b.beltId != 0 || b.type == CelestialBodyType.Asteroid) continue;
            // The species band only — it is the band drawn while choosing, and a ring outside the green
            // would contradict it.
            if (b.distanceFromStar < inner || b.distanceFromStar > outer) continue;
            float wantHeat = CradleHeat(species, OptionThickness(b, species), optionType);
            float miss = InsolationRules.OrbitMismatch(wantHeat, InsolationRules.RelOf(star, b.distanceFromStar));
            if (miss > OptionClimateSlack) continue;
            if (miss < best) { best = miss; inZone = b; }
        }

        // 2026-12-18b: the moon branch only takes a sizable moon of a GAS GIANT, and the old last resort
        // (the cradle's own largest moon — "Medium often gives a habitable moon") is gone.
        CelestialBody bigMoon = null;
        if (inZone != null && inZone.moons != null)
            foreach (var m in inZone.moons)
                if (IsSizableStartMoon(m, cradle) && (bigMoon == null || m.mass > bigMoon.mass)) bigMoon = m;

        if (inZone != null && inZone.type != CelestialBodyType.GasGiant && Random.value < 0.6f)
            pick = inZone;
        else if (bigMoon != null)
            pick = bigMoon;
        else if (inZone != null && inZone.type != CelestialBodyType.GasGiant)
            pick = inZone;
        if (pick == null || pick == cradle || pick.parentBody == cradle) return;

        MakeHabitable(pick, species, home);
        pick.isHabitable = true;
        // Below the cradle by 5-15 points (2026-12-18b), whatever its physical rating: the dial is the start.
        pick.habitability = Mathf.Clamp(GameConfig.SecondOptionRating(Random.value), 0f, 100f);
        pick.habitabilityLocked = true;
        pick.visited = true;
        pick.explorationProgress = 1f;
        // Only offered if a capitol fits on it — an option the player cannot actually choose
        // (HomeworldOnboarding.Eligible) would be a green ring that refuses the click.
        if (SurfaceBuildManager.FindSpot(pick, SurfaceBuildingType.PlanetCapitol, out _, out _))
            HomeworldOnboarding.Options.Add(pick);
    }

    /// How far (a fraction of heat) a second option's orbit may fall short of the species' climate. A
    /// sliver: the band is already the full ±5% jitter every natural world gets.
    const float OptionClimateSlack = 0.02f;

    /// The air MakeHabitable would give this body, as a thickness — its greenhouse term once it is made
    /// a home, which is what the orbit test has to be asked against.
    static float OptionThickness(CelestialBody b, Species species)
    {
        bool isMoon = b.parentBody != null;
        float mass = isMoon ? Mathf.Max(Mathf.Round(b.mass * 10f) / 10f, 0.4f)
                            : MassRules.QuantizeTerrestrial(Mathf.Clamp(b.mass, 0.6f, 2.5f));
        float air = AtmosphereRules.Quantize(Mathf.Clamp(mass, species.minAtmospheres, species.maxAtmospheres));
        return Mathf.Clamp01(air / AtmosphereRules.ThicknessReference);
    }

    static CelestialBody Largest(List<CelestialBody> list)
    {
        CelestialBody best = null;
        foreach (var m in list) if (m != null && (best == null || m.mass > best.mass)) best = m;
        return best;
    }

    /// Give a world the species' own climate — the same recipe the cradle gets in ForceHomeWorld, short
    /// of choosing its orbit: a working dynamo, the species' air, its preferred heat, a biosphere if
    /// the climate supports one, and a fresh surface baked from all of that.
    static void MakeHabitable(CelestialBody b, Species species, StarSystemData home)
    {
        bool isMoon = b.parentBody != null;
        b.type = BestTypeFor(species);
        // An ordinary orbit, as the cradle's (2026-12-15) — eccentricity marks a captured body or a
        // tidally heated moon (WorldOddity), and a starting world is neither.
        b.eccentricity = Mathf.Min(b.eccentricity, WorldOddity.OrdinaryEccentricityMax);
        // Big enough to stand on and to hold air: a moon is lifted to at least 0.4, a planet kept in
        // the terrestrial band.
        b.mass = isMoon ? Mathf.Max(Mathf.Round(b.mass * 10f) / 10f, 0.4f)
                        : MassRules.QuantizeTerrestrial(Mathf.Clamp(b.mass, 0.6f, 2.5f));
        b.surfaceSize = MassRules.SurfaceSize(b.mass);
        b.spinSpeed = Mathf.Max(RotationRules.MagneticFieldSpin + 2f, RotationRules.Roll(b.mass, isMoon));
        b.hasMagneticField = true;
        b.tidallyLocked = false;
        b.hasTectonics = TectonicsRules.Roll(b.type, b.mass);
        b.atmospheres = AtmosphereRules.Quantize(Mathf.Clamp(b.mass, species.minAtmospheres, species.maxAtmospheres));
        SeedTerrain(b);
        TameHomeworldVents(b, species, home.combinedStar);   // as the cradle: a volcanic option vents to suit its orbit
        // The species' climate, clamped to what this orbit's starlight can give (InsolationRules) —
        // never a temperate world painted onto an orbit that contradicts it.
        var tp = b.terrainParams;
        tp.heat = InsolationRules.ClampToOrbit(CradleHeat(species, b), home.combinedStar, b.distanceFromStar);
        b.terrainParams = tp;
        TerraformVisuals.CaptureNatural(b);
        b.biosphereActive = BiosphereRules.GeneratesWithBiosphere(b);
        b.surface = PlanetTerrainGenerator.GenerateSurface(b);
        OreGenerator.Populate(b);
        b.resources = new ResourceDeposit();
        ResourceGenerator.GenerateResources(b);
        b.hostStar = home.combinedStar;
        b.system = home;
        // Re-derived from the new type and mass by whatever already caches them.
        GeothermalMap.Invalidate(b);
        TectonicsMap.Invalidate(b);
    }

    /// Put the cradle on the in-zone placement ring nearest `centre` — the ring whose starlight suits the
    /// species (ForceHomeWorld) — an empty one if any is, else by trading lanes with the world that
    /// holds it. Moons follow their hosts, and a world traded out has its climate re-derived for the
    /// orbit it lands on.
    static void MoveCradleIntoZone(StarSystemData home, CelestialBody planet, float inner, float outer, float centre)
    {
        var star = home.combinedStar;
        var rings = new float[PlacementRings.Count];
        int count = PlacementRings.Radii(star, rings);

        float freeR = -1f, freeD = float.MaxValue;
        CelestialBody occupant = null; float occR = -1f, occD = float.MaxValue;
        for (int i = 0; i < count; i++)
        {
            float r = rings[i];
            if (r < inner || r > outer) continue;
            float d = Mathf.Abs(r - centre);

            CelestialBody holder = null;
            foreach (var b in home.bodies)
                if (b != planet && Mathf.Abs(b.distanceFromStar - r) < 0.5f) { holder = b; break; }

            // A belt's lane is neither free nor tradeable: dropping an Earth into a ring of rubble is
            // the one thing OrbitSafety must never be asked to fix (see EnsureHabitableWorld).
            if (holder != null && holder.beltId != 0) continue;

            if (holder == null) { if (d < freeD) { freeD = d; freeR = r; } }
            else if (d < occD) { occD = d; occupant = holder; occR = r; }
        }

        if (freeR > 0f)
        {
            Place(planet, freeR, star);
            return;
        }
        if (occupant == null) return;   // a zone with no ring in it at all — leave the layout alone

        float was = planet.distanceFromStar;
        Place(planet, occR, star);
        Place(occupant, was, star);
        // THE OCCUPANT KEEPS ITS WORLD, NOT ITS WEATHER. It used to arrive in the cradle's old lane
        // still carrying the climate of the lane it left — a temperate world dropped on a furnace orbit.
        // Its climate, and its moons', are re-derived for where it now orbits.
        SolarSystemGenerator.ReconcileClimate(occupant, star);
        foreach (var m in occupant.moons) SolarSystemGenerator.ReconcileClimate(m, star);
    }

    static void Place(CelestialBody b, float radius, StarData star)
    {
        b.distanceFromStar = radius;
        b.orbitRadius = radius;
        b.orbitSpeed = OrbitalMechanics.PlanetAngularSpeed(star, radius);
        foreach (var m in b.moons) m.distanceFromStar = radius;
    }

    // ============================================================================================
    // THE CRADLE'S CLIMATE — SOLVED FOR, NOT ASSIGNED
    //
    // This used to be `heat = Lerp(0.55, 1.7, idealTemp)`, and that produced home worlds that were too
    // hot to be alive. `heat` is calibrated so heat = 1 reads as Earth's ~15°C, but the temperature the
    // rest of the game reads (PlanetTemperature.BaseCelsius) then adds GREENHOUSE WARMING on top —
    // atmosphereThickness x 45°C — and the lerp never knew about it.
    //
    // A home world's atmosphere comes from its size (AtmosphereRules), and its size is rolled from
    // mass 2-4, so the greenhouse term is +15°C, +19°C or +23°C depending on the roll. For a Terran
    // cradle that put the average at 47°C, 51°C or 55°C against a 50°C liquid-water ceiling — so two
    // rolls out of three generated a homeworld too hot for a biosphere, and the third cleared it by
    // less than 3°C. A Sylvan cradle (idealTemp 0.55) never cleared it at all, which is a strange fate
    // for the photosynthetic species. BiosphereRules.GeneratesWithBiosphere then correctly refused,
    // and the world generated sterile.
    //
    // The other three gates were never the problem: sea level generates in 0.36-0.62 against a 0.15
    // floor, atmosphere is 0.33-0.51 against a 0.12 floor, and the type is Rocky or Ocean by
    // construction. Only temperature failed, and it failed silently.
    //
    // So: pick the temperature the cradle should HAVE and solve for the heat that produces it on this
    // particular world, through the same law everything else reads. Bigger home worlds now get a lower
    // heat to offset their thicker air, and all three sizes land on the same comfortable climate.
    // ============================================================================================
    //
    // EVERY SPECIES THE SAME WAY (2026-10-11). The furnace and ice species used to keep the raw
    // `Lerp(0.55, 1.7, idealTemp)` curve — 199 °C plus whatever venting for a Pyrothian, −70 °C for a
    // Cryithn — while Habitability.Rate scored them against 360 and −54. Now every cradle is solved for
    // Habitability.IdealCelsius, the one ideal the rating, the species' band (Habitability.GetZone) and
    // terraforming all read. For liquid-water life that IS CradleTargetCelsius, so their cradles are
    // exactly what they were; the margin argument above is why that target sits inside the band.
    //
    // A volcanic cradle's venting counts: the starlight it is solved for is what is left of the ideal
    // after its type, its air AND its internal heat (PlanetTemperature.HomeworldVentingC, which the
    // cradle is built to carry — TameHomeworldVents).
    static float CradleHeat(Species species, CelestialBody planet)
        => CradleHeat(species, planet.atmosphereThickness, planet.type, PlanetTemperature.InternalCelsius(planet));

    /// The same, from the air and type a world WILL have, so its orbit can be chosen for the climate
    /// before it is converted (ForceHomeWorld, AddSecondOption). Assumes a homeworld's venting for its
    /// type. Public for the consistency tests.
    public static float CradleHeat(Species species, float atmosphereThickness, CelestialBodyType type)
        => CradleHeat(species, atmosphereThickness, type, PlanetTemperature.HomeworldVenting(type));

    public static float CradleHeat(Species species, float atmosphereThickness, CelestialBodyType type, float internalC)
        => PlanetTemperature.HeatForCelsius(Habitability.IdealCelsius(species) - internalC, atmosphereThickness, type);

    // ============================================================================================
    // A VOLCANIC HOMEWORLD VENTS WHAT ITS ORBIT NEEDS (2026-10-11)
    //
    // A volcanic world's internal heat is 0-620 °C from its seed and plates — and with plates, nearly
    // always ~560 (PlanetTemperature.HomeworldVentingC explains). That swing used to land a Pyrothian
    // cradle anywhere from 150 to 800 °C. So the cradle has no plates (a stagnant lid with hotspot
    // volcanism: Io's kind, not Earth's) and its terrain seed — which is all its hotspot intensity
    // depends on — is re-rolled until its venting is what its ORBIT needs: the ideal, less what the
    // middle of the orbit's starlight band, its type and its air already give, within
    // HomeworldVentingSlackC. CradleHeat then solves the starlight for exactly what is left, which lies
    // inside the band by construction. Bounded tries; the closest seed found is kept if none lands.
    //
    // A type with no internal heat (everything but Volcanic) is left alone and draws nothing.
    // ============================================================================================
    const int VentRerolls = 160;

    static void TameHomeworldVents(CelestialBody b, Species species, StarData star)
    {
        if (b == null || species == null || PlanetTemperature.HomeworldVenting(b.type) <= 0f) return;
        b.hasTectonics = false;
        TectonicsMap.Invalidate(b);
        GeothermalMap.Invalidate(b);

        InsolationRules.HeatBand(star, b.distanceFromStar, out float lo, out float hi);
        float fromOrbit = PlanetTemperature.BaseCelsius((lo + hi) * 0.5f, b.atmosphereThickness, b.type);
        float want = Mathf.Clamp(Habitability.IdealCelsius(species) - fromOrbit, 0f, PlanetTemperature.InternalMaxC);

        float bestSeed = b.terrainSeed, bestMiss = Mathf.Abs(PlanetTemperature.InternalCelsius(b) - want);
        for (int i = 0; i < VentRerolls && bestMiss > PlanetTemperature.HomeworldVentingSlackC; i++)
        {
            b.terrainSeed = Random.Range(0f, 10000f);
            float miss = Mathf.Abs(PlanetTemperature.InternalCelsius(b) - want);
            if (miss < bestMiss) { bestMiss = miss; bestSeed = b.terrainSeed; }
        }
        b.terrainSeed = bestSeed;
        GeothermalMap.Invalidate(b);
    }

    // ============================================================================================
    // THE OCEAN CRADLE (2026-10-11)
    //
    // An aquatic species' homeworld is an ocean world: its water level starts at AquaticCradleWater, inside
    // the ocean band (WorldClassifier.OceanWater, 85%) and short of the fully drowned end. What the map
    // actually shows also depends on the world's relief, so after the first bake the level is nudged, a
    // couple of points at a time and never out of AquaticCradleWaterMin..Max, until the baked surface is
    // at least 85% sea AND keeps a few percent of islands. The islands are not for the capitol — the
    // Aquarii build that on water — but for what still needs land: a mine and a combustion plant dig
    // mineral ground, and an opening that can always ask for them is the better opening. A world whose
    // relief cannot give both within the band keeps the closest it got; HomeworldOnboarding asks the
    // placement rule what is possible, so no step can wait forever either way.
    // ============================================================================================
    public const float AquaticCradleWater = 0.88f;
    const float AquaticCradleWaterMin = 0.86f, AquaticCradleWaterMax = 0.93f;
    const float AquaticCradleLandMin = 0.03f;
    const float AquaticCradleWaterStep = 0.02f;
    const int AquaticCradleRebakes = 4;

    static void SettleOceanCradle(CelestialBody b)
    {
        if (b?.surface == null) return;
        for (int i = 0; i < AquaticCradleRebakes; i++)
        {
            float land = LandShare(b.surface);
            var p = b.terrainParams;
            float sea = p.SeaLevelOrNeutral, next = sea;
            if (land < AquaticCradleLandMin) next = sea - AquaticCradleWaterStep;                 // no islands
            else if (land > 1f - WorldClassifier.OceanWater) next = sea + AquaticCradleWaterStep;  // not an ocean yet
            next = Mathf.Clamp(next, AquaticCradleWaterMin, AquaticCradleWaterMax);
            if (Mathf.Abs(next - sea) < 0.001f) return;

            p.seaLevel = next;
            b.terrainParams = p;
            TerraformVisuals.CaptureNatural(b);   // still the world's natural state, as at the first bake
            SurfaceIndex.InvalidateStats(b);
            b.biosphereActive = BiosphereRules.GeneratesWithBiosphere(b);
            b.surface = PlanetTerrainGenerator.GenerateSurface(b);
        }
    }

    /// The share of a baked surface that is not water.
    static float LandShare(PlanetSurface s)
    {
        if (s?.tiles == null || s.width <= 0 || s.height <= 0) return 0f;
        int land = 0;
        for (int x = 0; x < s.width; x++)
            for (int y = 0; y < s.height; y++)
                if (s.tiles[x, y] != null && !PlanetTerrainGenerator.IsWater(s.tiles[x, y].type)) land++;
        return land / (float)(s.width * s.height);
    }

    /// Is this species' own cradle one that is MEANT to be alive — a Rocky or Ocean world?
    ///
    /// Gated on the SPECIES, not on the world being judged, and the distinction is load-bearing. A
    /// Pyrothian furnace and a Cryithn ice world never generate with a biosphere whatever their
    /// temperature (BiosphereRules gates on type), so their cradles keep the raw heat curve and their
    /// character. Ask this about the BODY instead and a Cryithn terraforming a rocky world gets pinned
    /// to a Terran's +11°C rather than their own −11°C — the wrong species' answer, on their own world.
    public static bool CradleWantsLife(Species species)
    {
        var t = BestTypeFor(species);
        return t == CelestialBodyType.RockyPlanet || t == CelestialBodyType.OceanPlanet;
    }

    /// The temperature a species' cradle is aimed at, in °C — shared with TerraformVisuals so that
    /// terraforming a world toward this species' ideal converges on the SAME climate the cradle was
    /// built with, rather than on a second, greenhouse-blind one that drifts away from it.
    ///
    /// ClimateScale's, since 2026-12-15 — the one 0..1 -> °C curve, which for liquid-water life is held
    /// inside the same 5..42 °C window this used to lerp across, so every cradle stays alive.
    public static float CradleTargetCelsius(Species species) => ClimateScale.IdealCelsius(species);

    // The body type the species is happiest on (highest affinity).
    /// Public because "what kind of world is this species' cradle" is a question terraforming asks too
    /// (through CradleWantsLife), and two answers to it would drift apart.
    public static CelestialBodyType BestTypeFor(Species s)
    {
        CelestialBodyType[] candidates =
        {
            // Rocky BEFORE Ocean, the order Species.BestType (the remodelling target) walks, so a tie
            // goes the same way in both. It used to list Ocean first, and the Sylvans' 0.9/0.9 tie made
            // their cradle an ocean world while remodelling aimed them at rock (2026-10-11).
            CelestialBodyType.RockyPlanet, CelestialBodyType.OceanPlanet, CelestialBodyType.IcePlanet,
            CelestialBodyType.VolcanicPlanet, CelestialBodyType.BarrenPlanet
        };
        CelestialBodyType best = CelestialBodyType.RockyPlanet;
        float bestA = -1f;
        foreach (var t in candidates)
        {
            float a = s.Affinity(t);
            if (a > bestA) { bestA = a; best = t; }
        }
        return best;
    }

    // For now nobody else claims anything: the player owns only the home planet + its moons.
    static void AssignOwnership(Galaxy galaxy)
    {
        var home = galaxy.Home;
        if (home != null) home.owner = FactionManager.Player;
        // Every other body/system stays unclaimed (null owner) until captured.
    }

    static void Recompute(Galaxy galaxy)
    {
        foreach (var sys in galaxy.systems) RecomputeSystem(sys);
    }

    static void RecomputeSystem(StarSystemData sys)
    {
        var species = SpeciesManager.Current;
            foreach (var b in sys.AllBodies())
            {
                if (b.habitabilityLocked) { b.terraformability = Habitability.Terraformability(b.hostStar, species, b); continue; }
                b.isHabitable = Habitability.IsHabitable(b.hostStar, species, b.type, b.distanceFromStar);
                b.habitability = Habitability.Rate(b.hostStar, species, b);
                b.terraformability = Habitability.Terraformability(b.hostStar, species, b);

                // Home moons are "easier to terraform": guarantee their ceiling reaches livability so
                // you can always make them habitable and settle them. Reads `cradleMoon` as well as the
                // birthright now — the moons no longer carry the birthright (they are not free any
                // more), and gating this on ownership alone would have quietly made the first world the
                // player goes for one they can never finish.
                if (b.birthrightClaim || b.cradleMoon)
                    b.terraformability = Mathf.Max(b.terraformability, UnitManager.ColonizeMinHabitability + 20f);
            }
    }

    static void SeedTerrain(CelestialBody body)
    {
        body.terrainSeed = Random.Range(0f, 10000f);
        body.continentFrequency = Mathf.Clamp(body.surfaceSize * 0.32f, 2.5f, 8f);
        TerrainVariance.Apply(body);
        // TectonicsRules.BoostRidge USED TO RUN HERE, multiplying a tectonic world's ridge amplitude so
        // it folded up more mountains "everywhere". That was the best available stand-in while ridge was
        // an independent noise field and there was no fault GEOMETRY to place ranges along. There is now:
        // ridge is derived from the ground the plates actually raised (PlanetTerrainGenerator.
        // RidgeFromRelief), so a tectonic world gets its mountains AT ITS MARGINS rather than as a
        // world-wide roughness bonus — and applying the old multiplier on top would raise them everywhere
        // else as well, which is the exact artefact the rework removes.
        // The climate nature gave it. Terraforming lerps FROM here (TerraformVisuals), so it has to be
        // captured before anything moves it.
        TerraformVisuals.CaptureNatural(body);
    }
}
