// ============================================================================================
// HABITABLE ZONES — EditMode tests (2026-12-15)
//
// "I really want you to think about what the habitable zones should be for each race depending on each
// kind of star(s) at the center of the systems." docs/habitable-zones.md is the design; these hold it:
//
//   * ClimateScale is one monotonic curve, and its inverse is exact;
//   * the five zones are where the design puts them — Pyrothians close in, Cryithn far out past the
//     frost line, Terrans across Earth's orbit, Sylvans the widest;
//   * a zone is the same multiple of R around every star, so a red dwarf's is close and narrow and an
//     A star's far and wide, and an O/B giant has one for every race while a black hole has none;
//   * the bands are clean: the hot band never gets temperate starlight and the cold band never warm;
//   * the classifier never puts an ice or ocean world in the hot band, ice in the zone without a
//     captured orbit, or a volcanic world in the cold band without a giant's tides.
// ============================================================================================
#if UNITY_INCLUDE_TESTS
using NUnit.Framework;
using UnityEngine;

public class HabitableZoneTests
{
    static Species Named(string name)
    {
        foreach (var s in SpeciesDatabase.All) if (s.name == name) return s;
        Assert.Fail($"no species called {name}");
        return null;
    }

    [Test]
    public void ClimateScaleIsMonotonicAndInvertible()
    {
        float prev = float.MinValue;
        for (float t = 0f; t <= 1f; t += 0.01f)
        {
            float c = ClimateScale.ToCelsius(t);
            Assert.Greater(c, prev, $"the scale fell at {t:0.00}");
            Assert.AreEqual(t, ClimateScale.ToUnit(c), 0.0005f, $"inverse at {t:0.00}");
            prev = c;
        }
        Assert.AreEqual(22f, ClimateScale.ToCelsius(0.5f), 0.01f, "0.5 is Earth-normal");
    }

    [Test]
    public void ZonesSitWhereTheDesignPutsThem()
    {
        Habitability.ZoneRel(Named("Terrans"), out float tIn, out float tOut);
        Habitability.ZoneRel(Named("Aquarii"), out float aIn, out float aOut);
        Habitability.ZoneRel(Named("Pyrothians"), out float pIn, out float pOut);
        Habitability.ZoneRel(Named("Cryithn"), out float cIn, out float cOut);
        Habitability.ZoneRel(Named("Sylvans"), out float sIn, out float sOut);

        Assert.That(tIn <= 1f && tOut >= 1f, $"Terrans {tIn:0.00}-{tOut:0.00} should span Earth's orbit (1.0R)");
        Assert.LessOrEqual(pOut, tIn + 0.02f, "Pyrothians sit inside the Terrans");
        Assert.Less(pIn, 0.6f, "Pyrothians are close in");
        Assert.GreaterOrEqual(cIn, WorldClassifier.FrostLineRel, "Cryithn sit past the frost line");
        Assert.GreaterOrEqual(aIn, tIn, "Aquarii (cooler seas) sit a little further out than the Terrans");

        float Ratio(float i, float o) => o / Mathf.Max(0.0001f, i);
        float sylvans = Ratio(sIn, sOut);
        foreach (var r in new[] { Ratio(tIn, tOut), Ratio(aIn, aOut), Ratio(pIn, pOut), Ratio(cIn, cOut) })
            Assert.GreaterOrEqual(sylvans, r - 0.001f, "Sylvans should have the widest zone");
    }

    [Test]
    public void ZonesScaleWithTheStar()
    {
        var terrans = Named("Terrans");
        var m = StarDatabase.Get(StarType.M);
        var a = StarDatabase.Get(StarType.A);
        Assert.IsTrue(Habitability.GetZone(m, terrans, out float mIn, out float mOut));
        Assert.IsTrue(Habitability.GetZone(a, terrans, out float aIn, out float aOut));
        Assert.Less(mOut, aIn, "a red dwarf's zone is closer in than an A star's");
        Assert.Less(mOut - mIn, aOut - aIn, "...and narrower");

        var b = StarDatabase.Get(StarType.B);
        Assert.IsFalse(b.hasHabitableZone, "a B giant has no liquid-water zone");
        Assert.IsTrue(Habitability.GetZone(b, Named("Cryithn"), out _, out _), "...but a Cryithn band all the same");
    }

    [Test]
    public void TheBandsAreClean()
    {
        // Every heat RollHeat can give an orbit lands in that orbit's band, never another.
        for (float rel = 0.2f; rel <= 6f; rel += 0.01f)
        {
            InsolationRules.HeatBand(rel, out float lo, out float hi);
            var want = rel < StarDatabase.HzInnerRel ? InsolationRules.ClimateBand.Hot
                     : rel > StarDatabase.HzOuterRel ? InsolationRules.ClimateBand.Cold
                     : InsolationRules.ClimateBand.Temperate;
            Assert.AreEqual(want, InsolationRules.BandOf(rel, lo), $"low heat at rel {rel:0.00}");
            Assert.AreEqual(want, InsolationRules.BandOf(rel, hi), $"high heat at rel {rel:0.00}");
        }
        // A world lit by almost nothing (a black hole's) is cold wherever it orbits.
        Assert.AreEqual(InsolationRules.ClimateBand.Cold, InsolationRules.BandOf(0.3f, PlanetTemperature.HeatForKelvin(40f)));
    }

    [Test]
    public void TheClassifierKeepsKindsInTheirBands()
    {
        var star = StarDatabase.Get(StarType.G);
        float r = StarDatabase.ReferenceDistance(star);
        foreach (float rel in new[] { 0.36f, 0.52f, 0.7f, 0.95f, 1.3f, 1.8f, 2.55f, 3.6f })
            foreach (float water in new[] { 0.05f, 0.5f, 0.95f })
                foreach (bool plates in new[] { false, true })
                    foreach (float atm in new[] { 0f, 1f, 3f })
                    {
                        var b = new CelestialBody(CelestialBodyType.RockyPlanet)
                        {
                            hostStar = star, distanceFromStar = rel * r, mass = 1.5f,
                            hasTectonics = plates, atmospheres = atm, eccentricity = 0.05f,
                        };
                        var p = b.terrainParams;
                        p.seaLevel = water;
                        InsolationRules.HeatBand(rel, out float lo, out float hi);
                        p.heat = (lo + hi) * 0.5f;
                        b.terrainParams = p;
                        b.type = WorldClassifier.Physics(b, rel, false, out _);
                        Assert.IsNull(WorldOddity.BandViolation(b),
                            $"rel {rel}, water {water}, plates {plates}, {atm} atm -> {b.type}: {WorldOddity.BandViolation(b)}");
                    }
    }
}
#endif
