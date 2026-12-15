using UnityEngine;

// ============================================================================================
// INSOLATION — how hot a world is because of WHERE IT ORBITS, anchored on the habitable zone
//
// "There is a reason a habitable zone is just that: it is the only place in orbit of a star that a
// world can sustain liquid water. Planets between the habitable zone and the sun(s) should be MUCH
// MUCH hotter, and it should definitely not be cool enough for planets to generate water. Planets on
// the opposite side should have the opposite problem, being too cold for liquid water, and any
// existing water should be frozen. It needs to influence planet temperature."
//
// ---- WHAT WAS THERE ----------------------------------------------------------------------------
//
// BiasHeat set heat = R / d, clamped to 0.45..1.85, and PlanetTemperature reads 288 K x sqrt(heat).
// The law itself is right — it IS the equilibrium-temperature law, T ~ d^-1/2 — and the clamp was the
// whole problem: at 1.85 the hottest a world could be from its star was 119 °C, and a world one ring
// inside the zone's edge sat at heat 1.43, which is 71 °C, which is liquid water. That is the reported
// "scorched planet barely 140 °C" and the "archipelago world at 55 °C between the suns and the zone".
//
// ---- WHAT IS HERE ------------------------------------------------------------------------------
//
// Three regimes, split at the star's own zone edges (StarDatabase.HzInnerRel / HzOuterRel — the same
// numbers the green rings are drawn from, so the picture and the physics cannot disagree):
//
//   INSIDE THE ZONE      the CARBONATE-SILICATE THERMOSTAT (2026-12-15, see below). 28 °C at the
//                        inner edge, -10 °C at the outer, plus up to 45 °C of greenhouse — the
//                        liquid-water window across the whole green band, which is what makes the
//                        zone the zone. Earth-normal (15 °C) at R, exactly as before.
//
//   INSIDE THE INNER EDGE   a RUNAWAY GREENHOUSE. The real mechanism at the real place: past the
//                        moist-greenhouse limit water vapour feeds back on itself and the surface goes
//                        to Venus. Modelled as the law's own gradient steepened by RunawayGain, with a
//                        floor of InnerFloorC so that no world inside the edge can hold liquid water
//                        whatever its air — 120 °C base is over the 100 °C boiling point of a thin-aired
//                        world and, with the greenhouse a thick-aired one carries, over the 144 °C of a
//                        four-atmosphere one. The step at the edge is deliberate: a runaway IS a step.
//                        Ring 1 lands near 440 °C, ring 2 near 240 °C, ring 3 at the 120 °C floor.
//
//   BEYOND THE OUTER EDGE   a SNOWBALL. The gradient steepened by SnowballGain and capped at
//                        OuterCeilingC, which is cold enough that the warmest tile on the warmest
//                        thick-aired world out there (+45 greenhouse, +15 equator, +6 weather) is still
//                        under freezing. Ring 6 is around -60 °C, ring 9 around -190 °C.
//
// ---- THE THERMOSTAT (2026-12-15) ---------------------------------------------------------------
//
// "We probably shouldn't have ice planets or big water planets next to the sun(s)."
//
// Under the plain law the zone ran 49 °C at its inner edge to -42 °C at its outer, so a one-atmosphere
// world was frozen across the whole outer third of the green band — the band the player reads as "water
// is liquid here" was full of ice worlds, and a species' liquid-water zone was a sliver around R.
//
// Real habitable zones are as wide as they are because of a feedback, not because of the bare flux law:
// rock weathering pulls carbon dioxide out of the air faster on a warm world and slower on a cool one,
// so a cool world's sky thickens until it warms and a warm world's thins until it cools (Walker, Hays &
// Kasting 1981). Inside the zone the climate therefore follows the flux much more gently than the
// inverse-square law: T = 288 K × rel^-0.2 instead of rel^-0.5. It is the same law at R (15 °C, heat 1)
// and it still falls outward everywhere — the two feedbacks either side are where the thermostat fails:
// inside the inner edge it runs away, beyond the outer edge the CO2 freezes out and the world snowballs.
//
// The RESULT is the heat parameter every other system already reads (terrain, atmosphere loss,
// PlanetTemperature, the classifier), converted through PlanetTemperature's own inverse so the
// Kelvin figure decided here is the Kelvin figure the readout shows. Nothing downstream changed.
// ============================================================================================
public static class InsolationRules
{
    /// How much steeper than the plain law the climb is, inside the zone's inner edge.
    public const float RunawayGain = 2.5f;
    /// The coolest a world inside the inner edge can be from its star alone, °C. Above every boiling
    /// point in the game once the world's own greenhouse is added.
    public const float InnerFloorC = 120f;
    /// How much steeper than the plain law the fall is, beyond the zone's outer edge.
    public const float SnowballGain = 1.5f;
    /// The warmest a world beyond the outer edge can be from its star alone, °C. Its warmest tile
    /// under the thickest air is still frozen.
    public const float OuterCeilingC = -66f;

    /// Per-world weather variance on the figure, as a fraction of Kelvin. Applied and then the regime's
    /// floor or ceiling re-imposed, so the roll can never carry a world across a guarantee.
    public const float Jitter = 0.05f;

    /// What a world orbiting a BLACK HOLE gets instead of starlight, in Kelvin: the faint glow of its
    /// accretion disc, the same at every orbit (-233 °C). See RollHeat.
    public const float BlackHoleKelvin = 40f;

    /// The plain equilibrium law: Earth-normal at the reference distance, falling as the inverse
    /// square root.
    static float PlainKelvin(float rel) => PlanetTemperature.ReferenceKelvin / Mathf.Sqrt(Mathf.Max(0.01f, rel));

    /// How steeply temperature falls with distance INSIDE the zone, as a power of rel — 0.5 would be the
    /// bare flux law; the carbonate-silicate thermostat flattens it. See the header. (2026-12-15)
    public const float ThermostatExponent = 0.2f;

    static float ThermostatKelvin(float rel)
        => PlanetTemperature.ReferenceKelvin * Mathf.Pow(Mathf.Max(0.01f, rel), -ThermostatExponent);

    /// Surface temperature from starlight alone, in Kelvin, for a body at `rel` = distance / the star's
    /// reference distance. No greenhouse, no type, no internal heat — those are the body's business.
    public static float KelvinAt(float rel)
    {
        float xi = StarDatabase.HzInnerRel, xo = StarDatabase.HzOuterRel;
        if (rel < xi)
        {
            float k = PlainKelvin(xi) + (PlainKelvin(rel) - PlainKelvin(xi)) * RunawayGain;
            return Mathf.Max(k, InnerFloorC + 273.15f);
        }
        if (rel > xo)
        {
            float k = PlainKelvin(xo) + (PlainKelvin(rel) - PlainKelvin(xo)) * SnowballGain;
            return Mathf.Min(k, OuterCeilingC + 273.15f);
        }
        return ThermostatKelvin(rel);
    }

    public static float KelvinAt(StarData star, float distance) => KelvinAt(RelOf(star, distance));

    /// Shift a world's starlight after its ORBIT changes, from `oldDistance` to where it is now.
    ///
    /// The habitability rating reads the world's climate, and the climate is set from the orbit only at
    /// generation — so moving a world used to leave it exactly as warm as it was, and the most expensive
    /// project in the game changed nothing a colonist would feel.
    ///
    /// RELATIVE, NOT RESET. A world's heat is very often not the bare orbit law: a homeworld's is solved
    /// for its species' ideal climate, a desert's or a tundra's is pushed by AmplifyBiome, a remodelled
    /// world's is its new type's, and every world carries its generation jitter. So this applies only the
    /// DIFFERENCE the move makes — the law at the new distance minus the law at the old one — to both the
    /// natural and the current heat. No move, no change; a cradle nudged and nudged back is the cradle it was.
    public static void ApplyOrbitalHeat(CelestialBody b, StarData star, float oldDistance)
    {
        if (b == null || star == null || star.isBlackHole) return;
        if (Mathf.Abs(b.distanceFromStar - oldDistance) < 0.0001f) return;
        float delta = PlanetTemperature.HeatForKelvin(KelvinAt(star, b.distanceFromStar))
                    - PlanetTemperature.HeatForKelvin(KelvinAt(star, oldDistance));
        b.naturalParams.heat = Mathf.Max(0.01f, b.naturalParams.heat + delta);
        b.terrainParams.heat = Mathf.Max(0.01f, b.terrainParams.heat + delta);
    }

    /// The heat parameter a body at this distance is born with — the law above, jittered, with the
    /// regime's guarantee re-imposed after the jitter. Draws from UnityEngine.Random like the rest of
    /// generation, so it belongs in the generation stream and nowhere else.
    public static float RollHeat(StarData star, float distance)
    {
        // A BLACK HOLE GIVES NO STARLIGHT (2026-10-11). It used to fall through to the law below with a
        // luminosity of zero — which FluxScale floors to a red dwarf's — so its worlds were warmed as if
        // by a dim sun and temperate, even living, worlds orbited something that emits no light at all.
        // Its worlds now get only the faint glow of the accretion disc, wherever they orbit.
        if (star != null && star.isBlackHole)
            return PlanetTemperature.HeatForKelvin(BlackHoleKelvin * Random.Range(1f - Jitter, 1f + Jitter));
        float rel = RelOf(star, distance);
        float k = KelvinAt(rel) * Random.Range(1f - Jitter, 1f + Jitter);
        if (rel < StarDatabase.HzInnerRel) k = Mathf.Max(k, InnerFloorC + 273.15f);
        else if (rel > StarDatabase.HzOuterRel) k = Mathf.Min(k, OuterCeilingC + 273.15f);
        return PlanetTemperature.HeatForKelvin(k);
    }

    /// Distance as a multiple of the star's Earth-warmth distance — the `rel` every rule here reads.
    /// The same expression RollHeat and KelvinAt(star, d) have always used, named once.
    public static float RelOf(StarData star, float distance)
        => Mathf.Max(1f, distance) / Mathf.Max(0.5f, StarDatabase.ReferenceDistance(star));

    // ============================================================================================
    // THE ORBIT'S HEAT BAND — what starlight ALLOWS at a distance, not just what it rolls
    //
    // "Mirfak II, despite being very near to the sun, has an average surface temperature of 35 C."
    //
    // Every heat a world is generated with has to be one its orbit could have given it: the law above,
    // anywhere inside its own ±Jitter, with the regime's floor or ceiling re-imposed. That is the band
    // below, and it is the test the generator and the consistency check (WorldConsistency) share. A
    // world chosen FOR its climate — the species' cradle, a second starting world — no longer has its
    // heat assigned; it is solved for and then CLAMPED into this band, and the orbit it is placed on is
    // chosen so the clamp has nothing to do (PlacementRings.RingForHeat).
    // ============================================================================================

    /// The lowest and highest heat RollHeat can produce at `rel`. Pure.
    public static void HeatBand(float rel, out float lo, out float hi)
    {
        float k = KelvinAt(rel);
        float kLo = k * (1f - Jitter), kHi = k * (1f + Jitter);
        if (rel < StarDatabase.HzInnerRel)
        {
            float floor = InnerFloorC + 273.15f;
            kLo = Mathf.Max(kLo, floor);
            kHi = Mathf.Max(kHi, floor);
        }
        else if (rel > StarDatabase.HzOuterRel)
        {
            float ceiling = OuterCeilingC + 273.15f;
            kHi = Mathf.Min(kHi, ceiling);
            kLo = Mathf.Min(kLo, kHi);
        }
        lo = PlanetTemperature.HeatForKelvin(kLo);
        hi = PlanetTemperature.HeatForKelvin(kHi);
    }

    public static void HeatBand(StarData star, float distance, out float lo, out float hi)
        => HeatBand(RelOf(star, distance), out lo, out hi);

    /// `heat`, moved the least distance that puts it inside this orbit's band. Pure.
    public static float ClampToOrbit(float heat, float rel)
    {
        HeatBand(rel, out float lo, out float hi);
        return Mathf.Clamp(heat, lo, hi);
    }

    public static float ClampToOrbit(float heat, StarData star, float distance)
        => ClampToOrbit(heat, RelOf(star, distance));

    /// How far `heat` sits outside this orbit's band, as a fraction of the nearer edge — 0 inside it.
    /// The consistency check compares this against a small slack rather than demanding exactly zero,
    /// because OrbitSafety may nudge a world outward a little after its climate was rolled.
    public static float OrbitMismatch(float heat, float rel)
    {
        HeatBand(rel, out float lo, out float hi);
        if (heat < lo) return (lo - heat) / Mathf.Max(0.0001f, lo);
        if (heat > hi) return (heat - hi) / Mathf.Max(0.0001f, hi);
        return 0f;
    }

    // ============================================================================================
    // THE THREE TEMPERATURE BANDS (2026-12-15)
    //
    // Which kinds of world may form where is decided by these, and only these (WorldClassifier.Physics,
    // WorldOddity, WorldConsistency and AgentScripts/HabZoneProbe all ask BandOf):
    //
    //   HOT        inside the zone's inner edge, where starlight runs away past every boiling point.
    //              Volcanic and scorched/greenhouse barren worlds. Never ice, never an ocean.
    //   TEMPERATE  the zone: liquid water is possible. Rocky and ocean worlds; barren if airless or frozen.
    //   COLD       beyond the zone's outer edge (the snow line for surface ice): ice and frozen rock.
    //
    // Read from the orbit AND the starlight the world actually gets, because a black hole's worlds sit at
    // every `rel` yet are lit by nothing: a world inside the inner edge only counts as hot if its starlight
    // really is (RollHeat never gives a hot-band orbit less than the runaway floor), and any world whose
    // starlight is at the snowball ceiling is cold wherever it orbits.
    // ============================================================================================
    public enum ClimateBand { Hot, Temperate, Cold }

    /// The least heat a hot-band world's starlight can have (the runaway floor, less a margin for rounding).
    static float HotHeatMin => PlanetTemperature.HeatForKelvin(InnerFloorC + 273.15f - 10f);
    /// The most heat a cold-band world's starlight can have (the snowball ceiling, plus a margin).
    static float ColdHeatMax => PlanetTemperature.HeatForKelvin(OuterCeilingC + 273.15f + 10f);

    /// The band for an orbit (`rel`) and the starlight heat a world there has. Pure.
    public static ClimateBand BandOf(float rel, float starlightHeat)
    {
        if (rel < StarDatabase.HzInnerRel && starlightHeat >= HotHeatMin) return ClimateBand.Hot;
        if (rel > StarDatabase.HzOuterRel || starlightHeat <= ColdHeatMax) return ClimateBand.Cold;
        return ClimateBand.Temperate;
    }

    /// The band a body sits in: its orbit and the starlight heat it has — the same pair the classifier
    /// read when it decided the body's type (WorldClassifier.Physics), so the two can never disagree.
    /// Temperate when there is no star to measure against.
    public static ClimateBand BandOf(CelestialBody b)
    {
        if (b == null) return ClimateBand.Temperate;
        var star = b.hostStar != null ? b.hostStar : b.system != null ? b.system.combinedStar : null;
        if (star == null) return ClimateBand.Temperate;
        if (star.isBlackHole) return ClimateBand.Cold;
        return BandOf(RelOf(star, b.distanceFromStar), b.terrainParams.heat);
    }
}
