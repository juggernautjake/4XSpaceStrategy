using UnityEngine;

// ============================================================================================
// THE RARE WORLDS THAT BREAK THE RULES — and say why (2026-12-15)
//
// "We probably shouldn't have ice planets or big water planets next to the sun(s) of the system unless
// there is some really weird special condition that is met."
//
// The spawn rules are strict (InsolationRules.BandOf, WorldClassifier.Physics): volcanic and scorched
// worlds in the HOT band, rocky and ocean worlds in the TEMPERATE band, ice beyond the zone in the COLD
// band, gas giants past the frost line. A handful of real mechanisms put a world somewhere its kind
// does not belong, and each is allowed only when its mechanism is present — and then it is NAMED, in the
// world's description (WorldExplanation.Basic), so the player reads a cause rather than a bug.
//
//   RULE-BREAKERS (the probe counts these as the only legal exceptions)
//     Migrated giant      a gas giant inside the frost line. It formed past it and spiralled inward
//                         through the disc — a hot Jupiter if it ended up in the hot band. Rolled at
//                         WorldClassifier.HotGiantChance per lane inside the line.
//     Captured ice body   an ice world in the temperate band, on an orbit far more eccentric than any
//                         world forms on (>= CapturedEccentricity). Captured from the outer system; it
//                         spends most of its year far out, so its ice survives. CapturedIceChance of
//                         temperate terrestrial lanes (never the guaranteed habitable ring).
//     Tidally heated moon a volcanic moon of a gas giant outside the hot band, on a forced eccentric
//                         orbit (>= TidalHeatEccentricity) — Io. The giant's tides knead it hot.
//                         TidalHeatChance of a giant's world-sized moons.
//     Greenhouse ocean    a rocky or ocean world beyond the zone's outer edge that is liquid anyway,
//                         under a thick greenhouse sky or over strong internal heat. The generator never
//                         rolls one; it is what a starting option or a world built by other systems
//                         can legitimately be, and WorldConsistency already records its reason.
//
//   CURIOSITIES (legal where they are, named because they are worth knowing)
//     Eyeball world       a tidally locked water world in the temperate band: open sea under its sun,
//                         an ice cap over its night side.
//     Subsurface ocean    an ice world in the cold band kept liquid underneath by tides or plates —
//                         Europa, Enceladus.
//
// DERIVED, NEVER STORED. Every test reads state that is already saved (type, eccentricity, tidal lock,
// tectonics, the parent's type, the orbit and the natural starlight), so a loaded game names exactly
// what a new one did, and the save format did not change. The ORBIT is the marker for the two rolled
// rule-breakers: ordinary planets form on 0..OrdinaryEccentricityMax and ordinary moons on 0..0.2, so an
// eccentricity past the thresholds below only ever comes from these rolls, and the classifier can
// re-derive a moved world into the same special case (WorldClassifier.Physics reads it too).
// ============================================================================================
public enum WorldOddityKind { None, MigratedGiant, CapturedIceBody, TidallyHeatedMoon, EyeballWorld, SubsurfaceOcean, GreenhouseOcean }

public static class WorldOddity
{
    /// The most eccentric orbit an ordinary planet forms on (SolarSystemGenerator rolls 0..this).
    public const float OrdinaryEccentricityMax = 0.14f;
    /// At or past this a PLANET's orbit is a capture's, not a formation's.
    public const float CapturedEccentricity = 0.3f;
    /// At or past this a gas giant's MOON is being tidally kneaded (ordinary moons roll 0..0.2).
    public const float TidalHeatEccentricity = 0.25f;

    /// How often a temperate terrestrial lane holds a captured ice body instead of a native world.
    public const float CapturedIceChance = 0.03f;
    /// How often a gas giant's world-sized moon (over the asteroid line) is a tidally heated one.
    public const float TidalHeatChance = 0.15f;

    /// The eccentricities the two rolls give, so the marker is never on the threshold itself.
    public const float CapturedEccentricityMin = 0.32f, CapturedEccentricityMax = 0.5f;
    public const float TidalHeatEccentricityMin = 0.26f, TidalHeatEccentricityMax = 0.4f;

    /// A planet on a captured body's orbit.
    public static bool IsCapturedOrbit(CelestialBody b)
        => b != null && b.parentBody == null && b.eccentricity >= CapturedEccentricity;

    /// A gas giant's moon on a tidally kneaded orbit.
    public static bool IsTidallyHeatedOrbit(CelestialBody b)
        => b != null && b.parentBody != null && b.parentBody.type == CelestialBodyType.GasGiant
           && b.eccentricity >= TidalHeatEccentricity;

    static float Water(CelestialBody b)
        => PlanetTerrainGenerator.WaterLevelFromSeaLevel(b.terrainParams.SeaLevelOrNeutral);

    static StarData StarOf(CelestialBody b)
        => b == null ? null : b.hostStar != null ? b.hostStar : b.system != null ? b.system.combinedStar : null;

    /// What, if anything, is special about this world. Pure.
    public static WorldOddityKind Of(CelestialBody b)
    {
        if (b == null) return WorldOddityKind.None;
        var star = StarOf(b);
        if (star == null) return WorldOddityKind.None;
        var band = InsolationRules.BandOf(b);
        float rel = InsolationRules.RelOf(star, b.distanceFromStar);

        switch (b.type)
        {
            case CelestialBodyType.GasGiant:
                if (!star.isBlackHole && b.parentBody == null && rel < WorldClassifier.FrostLineRel)
                    return WorldOddityKind.MigratedGiant;
                break;

            case CelestialBodyType.IcePlanet:
                if (band != InsolationRules.ClimateBand.Cold && IsCapturedOrbit(b)) return WorldOddityKind.CapturedIceBody;
                if (band == InsolationRules.ClimateBand.Cold &&
                    (b.hasTectonics || (b.parentBody != null && b.parentBody.type == CelestialBodyType.GasGiant)))
                    return WorldOddityKind.SubsurfaceOcean;
                break;

            case CelestialBodyType.VolcanicPlanet:
                if (band != InsolationRules.ClimateBand.Hot && IsTidallyHeatedOrbit(b)) return WorldOddityKind.TidallyHeatedMoon;
                break;

            case CelestialBodyType.OceanPlanet:
            case CelestialBodyType.RockyPlanet:
                if (band == InsolationRules.ClimateBand.Cold && BiosphereRules.HasLiquidWaterClimate(b))
                    return WorldOddityKind.GreenhouseOcean;
                if (b.tidallyLocked && band == InsolationRules.ClimateBand.Temperate &&
                    (b.type == CelestialBodyType.OceanPlanet || Water(b) >= WorldClassifier.LandWater))
                    return WorldOddityKind.EyeballWorld;
                break;
        }
        return WorldOddityKind.None;
    }

    /// Is this a world whose kind would be illegal in its band without its mechanism?
    public static bool BreaksBandRule(WorldOddityKind k)
        => k == WorldOddityKind.MigratedGiant || k == WorldOddityKind.CapturedIceBody ||
           k == WorldOddityKind.TidallyHeatedMoon || k == WorldOddityKind.GreenhouseOcean;

    /// The short name the description leads with.
    public static string Title(CelestialBody b, WorldOddityKind k)
    {
        switch (k)
        {
            case WorldOddityKind.MigratedGiant:
                return InsolationRules.BandOf(b) == InsolationRules.ClimateBand.Hot ? "Hot Jupiter" : "Migrated giant";
            case WorldOddityKind.CapturedIceBody: return "Captured ice body";
            case WorldOddityKind.TidallyHeatedMoon: return "Tidally heated moon";
            case WorldOddityKind.EyeballWorld: return "Eyeball world";
            case WorldOddityKind.SubsurfaceOcean: return "Subsurface ocean";
            case WorldOddityKind.GreenhouseOcean: return "Greenhouse ocean";
            default: return "";
        }
    }

    /// The reason, in a sentence or two, for the player.
    public static string Lore(CelestialBody b, WorldOddityKind k)
    {
        switch (k)
        {
            case WorldOddityKind.MigratedGiant:
                return InsolationRules.BandOf(b) == InsolationRules.ClimateBand.Hot
                    ? "Giants can only gather their gas out past the frost line. This one did, then spiralled inward through its young star's disc and parked a few days' orbit from the sun, its cloud tops roasting."
                    : "Giants can only gather their gas out past the frost line. This one did, then drifted inward through its young star's disc to where it orbits now.";
            case WorldOddityKind.CapturedIceBody:
                return $"An ice world from the outer dark, captured onto a long, stretched orbit (eccentricity {b.eccentricity:0.00}). It spends most of its year far from its star, so its ice survives the brief summers close in — but it is slowly boiling away, and will not last for ever.";
            case WorldOddityKind.TidallyHeatedMoon:
                return $"Out here starlight is weak, but its orbit around {(b.parentBody != null ? b.parentBody.name : "its giant")} is forced eccentric (eccentricity {b.eccentricity:0.00}), and the giant's tides squeeze and release it every orbit. That kneading melts its interior and keeps it erupting, like Io.";
            case WorldOddityKind.EyeballWorld:
                return "Tidally locked to its star: one face is always day and holds an open sea under the sun, the far face is always night and frozen into an ice cap. Seen from space it looks like an eye.";
            case WorldOddityKind.SubsurfaceOcean:
                return b.parentBody != null
                    ? $"Frozen on top, but the tides of {b.parentBody.name} flex it enough to keep an ocean liquid under the ice — the likeliest place for life this far from a star."
                    : "Frozen on top, but heat from its moving plates keeps an ocean liquid deep under the ice.";
            case WorldOddityKind.GreenhouseOcean:
                return PlanetTemperature.InternalCelsius(b) >= PlanetTemperature.GreenhouseCelsius(b)
                    ? $"Beyond the zone's outer edge its starlight could not keep water liquid, but heat from inside — {PlanetTemperature.InternalCelsius(b):0} °C of it — does."
                    : $"Beyond the zone's outer edge its starlight could not keep water liquid, but a {b.atmospheres:0.#}-atmosphere sky traps {PlanetTemperature.GreenhouseCelsius(b):0} °C of greenhouse warmth, and its seas stay open.";
            default: return "";
        }
    }

    /// One rich-text line for the world's description, or "" for an ordinary world.
    public static string Line(CelestialBody b)
    {
        var k = Of(b);
        if (k == WorldOddityKind.None) return "";
        string tag = BreaksBandRule(k) ? "Rare" : "Notable";
        return $"<b>{tag}: {Title(b, k)}.</b> {Lore(b, k)}";
    }

    /// Why this world's KIND does not belong in its band, when no special case explains it — null when it
    /// does belong. The spawn rules as a check: what WorldConsistency repairs and HabZoneProbe counts.
    public static string BandViolation(CelestialBody b)
    {
        if (b == null) return null;
        var star = StarOf(b);
        if (star == null) return null;
        var band = InsolationRules.BandOf(b);
        var k = Of(b);
        if (BreaksBandRule(k)) return null;

        switch (band)
        {
            case InsolationRules.ClimateBand.Hot:
                if (b.type == CelestialBodyType.IcePlanet) return "an ice world in the hot band, inside the zone's inner edge";
                if (b.type == CelestialBodyType.OceanPlanet) return "an ocean world in the hot band, inside the zone's inner edge";
                if (b.type == CelestialBodyType.RockyPlanet) return "a temperate rocky world in the hot band, inside the zone's inner edge";
                break;
            case InsolationRules.ClimateBand.Temperate:
                if (b.type == CelestialBodyType.IcePlanet) return "an ice world inside the liquid-water zone";
                if (b.type == CelestialBodyType.VolcanicPlanet) return "a volcanic world in the temperate band with nothing heating it";
                break;
            case InsolationRules.ClimateBand.Cold:
                if (b.type == CelestialBodyType.VolcanicPlanet) return "a volcanic world in the cold band with nothing heating it";
                if (b.type == CelestialBodyType.OceanPlanet) return "an ocean world beyond the zone's outer edge";
                if (b.type == CelestialBodyType.RockyPlanet) return "a temperate rocky world beyond the zone's outer edge";
                break;
        }
        // A gas giant inside the frost line is never a violation: Of() names every one a migrated giant.
        return null;
    }
}
